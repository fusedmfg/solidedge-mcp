using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace CadMcp.Proxy;

/// <summary>
/// Thin, zero-downtime hot-swapping stdio JSON-RPC proxy for <c>solidedge-mcp</c>.
/// Keeps the host's stdio pipe permanently connected while transparently swapping the
/// child <c>solidedge-mcp.exe</c> process whenever the <c>current</c> NTFS junction target
/// changes and zero requests are in flight.
/// </summary>
public sealed class McpHotSwapProxy : IAsyncDisposable
{
    private readonly string _currentDir;
    private readonly string _exeName;
    private readonly string[] _childArgs;
    private readonly TimeSpan _pollInterval;
    private readonly TextReader _hostIn;
    private readonly TextWriter _hostOut;
    private readonly TextWriter _log;

    private readonly SemaphoreSlim _stateGate = new(1, 1);
    private readonly SemaphoreSlim _hostWriteGate = new(1, 1);
    private readonly object _inFlightLock = new();
    private readonly object _logLock = new();
    private readonly HashSet<string> _inFlightIds = new(StringComparer.Ordinal);
    private readonly CancellationTokenSource _disposeCts = new();
    private Task? _pollTask;

    private sealed class ChildState
    {
        public volatile bool IntentionalStop;
        public Task? StdoutPumpTask;
        public Task? StderrPumpTask;
    }

    private sealed record ActiveSubscription(string RawIdJson, string RawRequestJson, bool WantsToolsListChanged);

    private readonly Dictionary<string, ActiveSubscription> _activeSubscriptions = new(StringComparer.Ordinal);
    private Process? _child;
    private ChildState? _childState;
    private string? _activeTargetDir;
    private string? _cachedInitializeParamsJson;
    private string? _cachedInitializedNotificationJson;
    private volatile bool _isPerRequestProtocol;
    private int _reinitSeq;
    private int _swapCount;
    private int _disposed;

    public int SwapCount => Volatile.Read(ref _swapCount);
    public string? ActiveTargetDir => Volatile.Read(ref _activeTargetDir);

    public McpHotSwapProxy(
        string currentDir,
        string exeName = "solidedge-mcp.exe",
        string[]? childArgs = null,
        TimeSpan? pollInterval = null,
        TextReader? hostIn = null,
        TextWriter? hostOut = null,
        TextWriter? log = null)
    {
        if (string.IsNullOrWhiteSpace(currentDir))
            throw new ArgumentException("Current directory cannot be empty.", nameof(currentDir));
        if (string.IsNullOrWhiteSpace(exeName))
            throw new ArgumentException("Executable name cannot be empty.", nameof(exeName));

        _currentDir = currentDir;
        _exeName = exeName;
        _childArgs = childArgs ?? [];
        _pollInterval = pollInterval ?? TimeSpan.FromSeconds(2);
        _hostIn = hostIn ?? Console.In;
        _hostOut = hostOut ?? Console.Out;
        _log = log ?? Console.Error;
    }

    public async Task RunAsync(CancellationToken ct = default)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, _disposeCts.Token);
        CancellationToken token = linked.Token;

        Task pollTask = RunIdlePollLoopAsync(token);
        _pollTask = pollTask;
        try
        {
            while (!token.IsCancellationRequested)
            {
                string? line;
                try
                {
                    line = await _hostIn.ReadLineAsync(token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }

                if (line is null)
                    break; // Host closed stdin

                if (string.IsNullOrWhiteSpace(line))
                    continue;

                await HandleHostLineAsync(line, token).ConfigureAwait(false);
            }
        }
        finally
        {
            await _disposeCts.CancelAsync().ConfigureAwait(false);
            try { await pollTask.ConfigureAwait(false); } catch (OperationCanceledException) { }
            await StopChildAsync().ConfigureAwait(false);
        }
    }

    private async Task HandleHostLineAsync(string line, CancellationToken ct)
    {
        string? requestIdKey = null;
        string? method = null;
        string? initializeParamsJson = null;
        string? cancelledRequestIdKey = null;
        bool isSubscriptionListen = false;
        bool wantsToolsListChanged = true;
        bool isPerRequestMsg = false;

        try
        {
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Object)
            {
                if (root.TryGetProperty("method", out var mEl) && mEl.ValueKind == JsonValueKind.String)
                    method = mEl.GetString();

                if (root.TryGetProperty("id", out var idEl) && idEl.ValueKind != JsonValueKind.Null && method is not null)
                    requestIdKey = idEl.GetRawText();

                if (string.Equals(method, "initialize", StringComparison.Ordinal))
                {
                    initializeParamsJson = root.TryGetProperty("params", out var pEl)
                        ? pEl.GetRawText()
                        : "{}";
                }
                else if (string.Equals(method, "server/discover", StringComparison.Ordinal))
                {
                    isPerRequestMsg = true;
                }
                else if (string.Equals(method, "subscriptions/listen", StringComparison.Ordinal))
                {
                    isPerRequestMsg = true;
                    isSubscriptionListen = requestIdKey is not null;
                    if (root.TryGetProperty("params", out var subParams) &&
                        subParams.ValueKind == JsonValueKind.Object &&
                        subParams.TryGetProperty("notifications", out var notifObj) &&
                        notifObj.ValueKind == JsonValueKind.Object &&
                        notifObj.TryGetProperty("toolsListChanged", out var tlcEl) &&
                        tlcEl.ValueKind == JsonValueKind.False)
                    {
                        wantsToolsListChanged = false;
                    }
                }
                else if (string.Equals(method, "notifications/cancelled", StringComparison.Ordinal) &&
                         root.TryGetProperty("params", out var cancelParams) &&
                         cancelParams.ValueKind == JsonValueKind.Object &&
                         cancelParams.TryGetProperty("requestId", out var cancelIdEl) &&
                         cancelIdEl.ValueKind != JsonValueKind.Null)
                {
                    cancelledRequestIdKey = cancelIdEl.GetRawText();
                }

                if (!isPerRequestMsg &&
                    root.TryGetProperty("params", out var paramsEl) &&
                    paramsEl.ValueKind == JsonValueKind.Object &&
                    paramsEl.TryGetProperty("_meta", out var metaEl) &&
                    metaEl.ValueKind == JsonValueKind.Object &&
                    metaEl.TryGetProperty("io.modelcontextprotocol/protocolVersion", out _))
                {
                    isPerRequestMsg = true;
                }
            }
        }
        catch (JsonException ex)
        {
            Log($"Forwarding unparseable host line as-is: {ex.Message}");
        }

        if (initializeParamsJson is not null)
            _cachedInitializeParamsJson = initializeParamsJson;
        if (string.Equals(method, "notifications/initialized", StringComparison.Ordinal))
            _cachedInitializedNotificationJson = line;
        if (isPerRequestMsg)
            _isPerRequestProtocol = true;

        bool trackedAsInFlight = false;
        bool trackedAsSubscription = false;
        ActiveSubscription? previousSubscription = null;
        bool hadPreviousSubscription = false;

        await _stateGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (cancelledRequestIdKey is not null)
            {
                lock (_inFlightLock)
                {
                    _inFlightIds.Remove(cancelledRequestIdKey);
                    _activeSubscriptions.Remove(cancelledRequestIdKey);
                }
            }

            bool wasIdle;
            lock (_inFlightLock)
                wasIdle = _inFlightIds.Count == 0;

            bool needsSpawn = _child is null || _child.HasExited;
            bool targetChanged = !needsSpawn && wasIdle && HasTargetChanged();
            bool swappedOnThisLine = false;

            if (needsSpawn || targetChanged)
            {
                bool hasEstablishedSession = _activeTargetDir is not null && (_cachedInitializeParamsJson is not null || _isPerRequestProtocol);
                bool isHotSwap = hasEstablishedSession && !string.Equals(method, "initialize", StringComparison.Ordinal);
                try
                {
                    await SpawnOrSwapChildLockedAsync(isHotSwap, ct).ConfigureAwait(false);
                    swappedOnThisLine = true;
                }
                catch (Exception swapEx) when (!needsSpawn && _child is not null && !_child.HasExited && swapEx is not OperationCanceledException)
                {
                    Log($"Inline hot-swap failed (keeping previous child alive): {swapEx.Message}");
                }
            }

            // If we just hot-swapped because the last in-flight request was cancelled, the old child is already gone.
            if (swappedOnThisLine && cancelledRequestIdKey is not null)
                return;

            if (isSubscriptionListen && requestIdKey is not null)
            {
                lock (_inFlightLock)
                {
                    hadPreviousSubscription = _activeSubscriptions.TryGetValue(requestIdKey, out previousSubscription);
                    _activeSubscriptions[requestIdKey] = new ActiveSubscription(requestIdKey, line, wantsToolsListChanged);
                }
                trackedAsSubscription = true;
            }
            else if (requestIdKey is not null)
            {
                lock (_inFlightLock)
                    _inFlightIds.Add(requestIdKey);
                trackedAsInFlight = true;
            }

            if (_child is null || _child.HasExited)
                throw new InvalidOperationException("Child MCP process is not running.");

            await _child.StandardInput.WriteLineAsync(line.AsMemory(), ct).ConfigureAwait(false);
            await _child.StandardInput.FlushAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log($"Error forwarding host message: {ex.Message}");
            if (trackedAsInFlight && requestIdKey is not null)
            {
                lock (_inFlightLock)
                    _inFlightIds.Remove(requestIdKey);
            }
            if (trackedAsSubscription && requestIdKey is not null)
            {
                lock (_inFlightLock)
                {
                    if (hadPreviousSubscription && previousSubscription is not null)
                        _activeSubscriptions[requestIdKey] = previousSubscription;
                    else
                        _activeSubscriptions.Remove(requestIdKey);
                }
            }
            if (requestIdKey is not null)
            {
                await SendJsonRpcErrorToHostAsync(requestIdKey, -32603, $"solidedge-mcp-proxy error: {ex.Message}", ct).ConfigureAwait(false);
            }
        }
        finally
        {
            _stateGate.Release();
        }
    }

    private async Task RunIdlePollLoopAsync(CancellationToken ct)
    {
        if (_pollInterval <= TimeSpan.Zero)
            return;

        using var timer = new PeriodicTimer(_pollInterval);
        while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
        {
            try
            {
                await TryHotSwapIfIdleAsync(ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Log($"Idle poll error: {ex.Message}");
            }
        }
    }

    private async Task TryHotSwapIfIdleAsync(CancellationToken ct)
    {
        if (_activeTargetDir is null || (_cachedInitializeParamsJson is null && !_isPerRequestProtocol))
            return;

        lock (_inFlightLock)
        {
            if (_inFlightIds.Count > 0)
                return;
        }

        if (!HasTargetChanged())
            return;

        if (!await _stateGate.WaitAsync(0, ct).ConfigureAwait(false))
            return;

        try
        {
            lock (_inFlightLock)
            {
                if (_inFlightIds.Count > 0)
                    return;
            }

            if (!HasTargetChanged())
                return;

            await SpawnOrSwapChildLockedAsync(isHotSwap: true, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log($"Idle hot-swap failed (keeping previous child if alive): {ex.Message}");
        }
        finally
        {
            _stateGate.Release();
        }
    }

    private async Task SpawnOrSwapChildLockedAsync(bool isHotSwap, CancellationToken ct)
    {
        if (!TryResolveTargetDirectory(_currentDir, out string resolvedDir))
            throw new DirectoryNotFoundException($"Target MCP directory '{_currentDir}' is unavailable.");

        string exePath = Path.Combine(resolvedDir, _exeName);
        if (!File.Exists(exePath))
            throw new FileNotFoundException($"Target MCP binary not found at '{exePath}'.", exePath);

        var psi = new ProcessStartInfo(exePath)
        {
            WorkingDirectory = resolvedDir,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            StandardOutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            StandardErrorEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)
        };
        foreach (string arg in _childArgs)
            psi.ArgumentList.Add(arg);

        // Start and handshake the replacement BEFORE tearing down the working child,
        // so a broken/crashing new build never kills the active session or commits _activeTargetDir.
        var newProc = Process.Start(psi)
            ?? throw new InvalidOperationException($"Failed to start '{exePath}'.");

        var newState = new ChildState();
        string? previousDir = _activeTargetDir;
        Log(isHotSwap
            ? $"Starting replacement child: '{previousDir}' -> '{resolvedDir}' (PID {newProc.Id})"
            : $"Started child: '{resolvedDir}' (PID {newProc.Id})");

        newState.StderrPumpTask = Task.Run(() => PumpChildStderrAsync(newProc), CancellationToken.None);

        var deferredHostLines = new List<string>();
        var rejectedSubIds = new List<string>();
        ActiveSubscription[] replayedSubs = [];

        if (isHotSwap)
        {
            try
            {
                if (_cachedInitializeParamsJson is not null)
                {
                    await ReplayInitializeHandshakeAsync(newProc, deferredHostLines, ct).ConfigureAwait(false);
                }
                else if (_isPerRequestProtocol)
                {
                    lock (_inFlightLock)
                        replayedSubs = [.. _activeSubscriptions.Values];

                    if (replayedSubs.Length > 0)
                        await ReplaySubscriptionsAsync(newProc, replayedSubs, deferredHostLines, rejectedSubIds, ct).ConfigureAwait(false);
                }
            }
            catch
            {
                await StopProcessAndPumpsAsync(newProc, newState).ConfigureAwait(false);
                throw;
            }
        }

        // Replacement is ready — now cleanly stop previous child and commit the swap.
        await StopChildLockedAsync().ConfigureAwait(false);

        _child = newProc;
        _childState = newState;
        _activeTargetDir = resolvedDir;

        if (rejectedSubIds.Count > 0)
        {
            lock (_inFlightLock)
            {
                foreach (string id in rejectedSubIds)
                    _activeSubscriptions.Remove(id);
            }
        }

        if (isHotSwap)
        {
            Interlocked.Increment(ref _swapCount);

            foreach (string deferred in deferredHostLines)
                await WriteHostLineAsync(deferred, ct).ConfigureAwait(false);

            if (_cachedInitializeParamsJson is not null)
            {
                await WriteHostLineAsync("""{"jsonrpc":"2.0","method":"notifications/tools/list_changed"}""", ct).ConfigureAwait(false);
            }
            else if (_isPerRequestProtocol)
            {
                if (replayedSubs.Length == 0)
                {
                    // No active subscriptions at all — emit unscoped notification.
                    await WriteHostLineAsync("""{"jsonrpc":"2.0","method":"notifications/tools/list_changed"}""", ct).ConfigureAwait(false);
                }
                else
                {
                    var rejectedSet = rejectedSubIds.Count > 0
                        ? new HashSet<string>(rejectedSubIds, StringComparer.Ordinal)
                        : null;
                    foreach (var sub in replayedSubs)
                    {
                        if (rejectedSet is not null && rejectedSet.Contains(sub.RawIdJson))
                            continue;
                        if (!sub.WantsToolsListChanged)
                            continue;
                        string notif = $"{{\"jsonrpc\":\"2.0\",\"method\":\"notifications/tools/list_changed\",\"params\":{{\"_meta\":{{\"io.modelcontextprotocol/subscriptionId\":{sub.RawIdJson}}}}}}}";
                        await WriteHostLineAsync(notif, ct).ConfigureAwait(false);
                    }
                }
            }
        }

        newState.StdoutPumpTask = Task.Run(() => PumpChildStdoutAsync(newProc, newState), CancellationToken.None);
    }

    private async Task ReplaySubscriptionsAsync(
        Process proc,
        ActiveSubscription[] subscriptions,
        List<string> deferredHostLines,
        List<string> rejectedSubIds,
        CancellationToken ct)
    {
        foreach (var sub in subscriptions)
        {
            await proc.StandardInput.WriteLineAsync(sub.RawRequestJson.AsMemory(), ct).ConfigureAwait(false);
            await proc.StandardInput.FlushAsync(ct).ConfigureAwait(false);

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(10));

            while (true)
            {
                string? line = await proc.StandardOutput.ReadLineAsync(timeoutCts.Token).ConfigureAwait(false);
                if (line is null)
                    throw new InvalidOperationException($"New child process exited before acknowledging replayed subscription {sub.RawIdJson}.");
                if (string.IsNullOrWhiteSpace(line))
                    continue;

                bool matchedAck = false;
                bool matchedErrorOrResponse = false;
                try
                {
                    using var doc = JsonDocument.Parse(line);
                    var root = doc.RootElement;
                    if (root.ValueKind == JsonValueKind.Object)
                    {
                        if (root.TryGetProperty("method", out var mEl) &&
                            mEl.ValueKind == JsonValueKind.String &&
                            string.Equals(mEl.GetString(), "notifications/subscriptions/acknowledged", StringComparison.Ordinal) &&
                            root.TryGetProperty("params", out var pEl) &&
                            pEl.ValueKind == JsonValueKind.Object &&
                            pEl.TryGetProperty("_meta", out var metaEl) &&
                            metaEl.ValueKind == JsonValueKind.Object &&
                            metaEl.TryGetProperty("io.modelcontextprotocol/subscriptionId", out var subIdEl) &&
                            string.Equals(subIdEl.GetRawText(), sub.RawIdJson, StringComparison.Ordinal))
                        {
                            matchedAck = true;
                        }
                        else if (root.TryGetProperty("id", out var idEl) &&
                                 idEl.ValueKind != JsonValueKind.Null &&
                                 !root.TryGetProperty("method", out _) &&
                                 string.Equals(idEl.GetRawText(), sub.RawIdJson, StringComparison.Ordinal))
                        {
                            matchedErrorOrResponse = true;
                        }
                    }
                }
                catch (JsonException) { }

                if (matchedAck)
                {
                    Log($"Replayed subscription {sub.RawIdJson} acknowledged by new child (suppressed duplicate ack).");
                    break;
                }

                if (matchedErrorOrResponse)
                {
                    rejectedSubIds.Add(sub.RawIdJson);
                    deferredHostLines.Add(line);
                    Log($"Replayed subscription {sub.RawIdJson} was rejected/closed by new child; forwarding response to host.");
                    break;
                }

                deferredHostLines.Add(line);
            }
        }
    }

    private async Task ReplayInitializeHandshakeAsync(
        Process proc,
        List<string> deferredHostLines,
        CancellationToken ct)
    {
        string synthId = $"\"__proxy_reinit_{Interlocked.Increment(ref _reinitSeq)}\"";
        string initMsg = $"{{\"jsonrpc\":\"2.0\",\"id\":{synthId},\"method\":\"initialize\",\"params\":{_cachedInitializeParamsJson}}}";

        await proc.StandardInput.WriteLineAsync(initMsg.AsMemory(), ct).ConfigureAwait(false);
        await proc.StandardInput.FlushAsync(ct).ConfigureAwait(false);

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(15));

        while (true)
        {
            string? line = await proc.StandardOutput.ReadLineAsync(timeoutCts.Token).ConfigureAwait(false);
            if (line is null)
                throw new InvalidOperationException("New child process exited before responding to replayed initialize.");
            if (string.IsNullOrWhiteSpace(line))
                continue;

            try
            {
                using var doc = JsonDocument.Parse(line);
                var root = doc.RootElement;
                if (root.ValueKind == JsonValueKind.Object &&
                    root.TryGetProperty("id", out var idEl) &&
                    string.Equals(idEl.GetRawText(), synthId, StringComparison.Ordinal))
                {
                    if (root.TryGetProperty("error", out var errEl))
                        throw new InvalidOperationException($"Replacement child rejected replayed initialize: {errEl.GetRawText()}");
                    break; // Handshake complete; consume synthetic initialize response
                }
            }
            catch (JsonException) { }

            deferredHostLines.Add(line);
        }

        string initializedNotification = _cachedInitializedNotificationJson
            ?? """{"jsonrpc":"2.0","method":"notifications/initialized"}""";
        await proc.StandardInput.WriteLineAsync(initializedNotification.AsMemory(), ct).ConfigureAwait(false);
        await proc.StandardInput.FlushAsync(ct).ConfigureAwait(false);
    }

    private async Task PumpChildStdoutAsync(Process proc, ChildState state)
    {
        try
        {
            while (true)
            {
                string? line = await proc.StandardOutput.ReadLineAsync().ConfigureAwait(false);
                if (state.IntentionalStop)
                    break;
                if (line is null)
                    break;
                if (string.IsNullOrWhiteSpace(line))
                    continue;

                string? responseIdKey = null;
                try
                {
                    using var doc = JsonDocument.Parse(line);
                    var root = doc.RootElement;
                    if (root.ValueKind == JsonValueKind.Object &&
                        root.TryGetProperty("id", out var idEl) &&
                        idEl.ValueKind != JsonValueKind.Null &&
                        !root.TryGetProperty("method", out _))
                    {
                        responseIdKey = idEl.GetRawText();
                    }
                }
                catch (JsonException) { }

                await WriteHostLineAsync(line, _disposeCts.Token).ConfigureAwait(false);

                bool becameIdle = false;
                if (responseIdKey is not null)
                {
                    lock (_inFlightLock)
                    {
                        _inFlightIds.Remove(responseIdKey);
                        _activeSubscriptions.Remove(responseIdKey);
                        becameIdle = _inFlightIds.Count == 0;
                    }
                }

                if (becameIdle && HasTargetChanged())
                {
                    _ = Task.Run(() => TryHotSwapIfIdleAsync(_disposeCts.Token), CancellationToken.None);
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log($"Child stdout reader ended: {ex.Message}");
        }
        finally
        {
            if (!state.IntentionalStop && !_disposeCts.IsCancellationRequested)
            {
                string[] orphaned;
                lock (_inFlightLock)
                {
                    orphaned = [.. _inFlightIds];
                    _inFlightIds.Clear();
                }

                foreach (string idKey in orphaned)
                {
                    try
                    {
                        await SendJsonRpcErrorToHostAsync(
                            idKey,
                            -32603,
                            "Child solidedge-mcp exited unexpectedly; the next request will respawn it.",
                            CancellationToken.None).ConfigureAwait(false);
                    }
                    catch { }
                }
            }
        }
    }

    private async Task PumpChildStderrAsync(Process proc)
    {
        try
        {
            while (true)
            {
                string? line = await proc.StandardError.ReadLineAsync().ConfigureAwait(false);
                if (line is null) break;
                lock (_logLock)
                {
                    _log.WriteLine(line);
                    _log.Flush();
                }
            }
        }
        catch { }
    }

    private async Task StopChildAsync()
    {
        await _stateGate.WaitAsync().ConfigureAwait(false);
        try
        {
            await StopChildLockedAsync().ConfigureAwait(false);
        }
        finally
        {
            _stateGate.Release();
        }
    }

    private Task StopChildLockedAsync()
    {
        Process? proc = _child;
        ChildState? state = _childState;
        _child = null;
        _childState = null;
        return proc is null ? Task.CompletedTask : StopProcessAndPumpsAsync(proc, state);
    }

    private static async Task StopProcessAndPumpsAsync(Process proc, ChildState? state)
    {
        if (state is not null)
            state.IntentionalStop = true;
        try
        {
            if (!proc.HasExited)
            {
                try { proc.StandardInput.Close(); } catch { }
                using var waitCts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                try { await proc.WaitForExitAsync(waitCts.Token).ConfigureAwait(false); }
                catch (OperationCanceledException)
                {
                    try { proc.Kill(entireProcessTree: true); } catch { }
                }
            }
        }
        catch { }

        if (state is not null)
        {
            var pumps = new List<Task>(2);
            if (state.StdoutPumpTask is not null) pumps.Add(state.StdoutPumpTask);
            if (state.StderrPumpTask is not null) pumps.Add(state.StderrPumpTask);
            if (pumps.Count > 0)
            {
                try
                {
                    await Task.WhenAll(pumps).WaitAsync(TimeSpan.FromMilliseconds(500)).ConfigureAwait(false);
                }
                catch { }
            }
        }

        try { proc.Dispose(); } catch { }
    }

    private bool HasTargetChanged()
    {
        if (_activeTargetDir is null)
            return false;
        try
        {
            if (!TryResolveTargetDirectory(_currentDir, out string resolved))
                return false;
            if (!File.Exists(Path.Combine(resolved, _exeName)))
                return false;
            return !string.Equals(resolved, _activeTargetDir, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    public static bool TryResolveTargetDirectory(string currentDir, out string resolvedDir)
    {
        resolvedDir = string.Empty;
        try
        {
            string full = Path.GetFullPath(currentDir);
            if (!Directory.Exists(full))
                return false;

            var info = new DirectoryInfo(full);
            FileSystemInfo? resolved = info.ResolveLinkTarget(returnFinalTarget: true);
            if (resolved is not null)
            {
                string target = Path.TrimEndingDirectorySeparator(Path.GetFullPath(resolved.FullName));
                if (!Directory.Exists(target))
                    return false;
                resolvedDir = target;
                return true;
            }

            resolvedDir = Path.TrimEndingDirectorySeparator(full);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static string ResolveTargetDirectory(string currentDir)
    {
        if (TryResolveTargetDirectory(currentDir, out string resolved))
            return resolved;
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(currentDir));
    }

    private async Task WriteHostLineAsync(string line, CancellationToken ct)
    {
        await _hostWriteGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await _hostOut.WriteLineAsync(line.AsMemory(), ct).ConfigureAwait(false);
            await _hostOut.FlushAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            _hostWriteGate.Release();
        }
    }

    private Task SendJsonRpcErrorToHostAsync(string rawIdJson, int code, string message, CancellationToken ct)
    {
        string escapedMsg = JsonSerializer.Serialize(message);
        string payload = $"{{\"jsonrpc\":\"2.0\",\"id\":{rawIdJson},\"error\":{{\"code\":{code},\"message\":{escapedMsg}}}}}";
        return WriteHostLineAsync(payload, ct);
    }

    private void Log(string message)
    {
        try
        {
            lock (_logLock)
            {
                _log.WriteLine($"[solidedge-mcp-proxy] {message}");
                _log.Flush();
            }
        }
        catch { }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;
        await _disposeCts.CancelAsync().ConfigureAwait(false);
        if (_pollTask is not null)
        {
            try { await _pollTask.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false); } catch { }
        }
        await StopChildAsync().ConfigureAwait(false);
        _disposeCts.Dispose();
    }
}
