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
    private readonly HashSet<string> _inFlightIds = new(StringComparer.Ordinal);
    private readonly CancellationTokenSource _disposeCts = new();

    private sealed class ChildState
    {
        public volatile bool IntentionalStop;
    }

    private Process? _child;
    private ChildState? _childState;
    private string? _activeTargetDir;
    private string? _cachedInitializeParamsJson;
    private string? _cachedInitializedNotificationJson;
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

        await _stateGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            bool wasIdle;
            lock (_inFlightLock)
                wasIdle = _inFlightIds.Count == 0;

            bool needsSpawn = _child is null || _child.HasExited;
            bool targetChanged = !needsSpawn && wasIdle && HasTargetChanged();

            if (needsSpawn || targetChanged)
            {
                bool isHotSwap = _activeTargetDir is not null && !string.Equals(method, "initialize", StringComparison.Ordinal);
                await SpawnOrSwapChildLockedAsync(isHotSwap, ct).ConfigureAwait(false);
            }

            if (requestIdKey is not null)
            {
                lock (_inFlightLock)
                    _inFlightIds.Add(requestIdKey);
            }

            if (_child is null || _child.HasExited)
                throw new InvalidOperationException("Child MCP process is not running.");

            await _child.StandardInput.WriteLineAsync(line.AsMemory(), ct).ConfigureAwait(false);
            await _child.StandardInput.FlushAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log($"Error forwarding host message: {ex.Message}");
            if (requestIdKey is not null)
            {
                lock (_inFlightLock)
                    _inFlightIds.Remove(requestIdKey);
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
            await TryHotSwapIfIdleAsync(ct).ConfigureAwait(false);
        }
    }

    private async Task TryHotSwapIfIdleAsync(CancellationToken ct)
    {
        if (_activeTargetDir is null || _cachedInitializeParamsJson is null)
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
        string resolvedDir = ResolveTargetDirectory(_currentDir);
        string exePath = Path.Combine(resolvedDir, _exeName);
        if (!File.Exists(exePath))
            throw new FileNotFoundException($"Target MCP binary not found at '{exePath}'.", exePath);

        // Stop existing child cleanly before starting the replacement
        await StopChildLockedAsync().ConfigureAwait(false);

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

        var proc = Process.Start(psi)
            ?? throw new InvalidOperationException($"Failed to start '{exePath}'.");

        var state = new ChildState();
        _child = proc;
        _childState = state;
        string? previousDir = _activeTargetDir;
        _activeTargetDir = resolvedDir;

        Log(isHotSwap
            ? $"Hot-swapping child: '{previousDir}' -> '{resolvedDir}' (PID {proc.Id})"
            : $"Started child: '{resolvedDir}' (PID {proc.Id})");

        // Forward child stderr immediately so diagnostics stay visible
        _ = Task.Run(() => PumpChildStderrAsync(proc), CancellationToken.None);

        if (isHotSwap && _cachedInitializeParamsJson is not null)
        {
            await ReplayInitializeHandshakeAsync(proc, ct).ConfigureAwait(false);
            Interlocked.Increment(ref _swapCount);
            await WriteHostLineAsync("""{"jsonrpc":"2.0","method":"notifications/tools/list_changed"}""", ct).ConfigureAwait(false);
        }

        _ = Task.Run(() => PumpChildStdoutAsync(proc, state), CancellationToken.None);
    }

    private async Task ReplayInitializeHandshakeAsync(Process proc, CancellationToken ct)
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
                if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                    doc.RootElement.TryGetProperty("id", out var idEl) &&
                    string.Equals(idEl.GetRawText(), synthId, StringComparison.Ordinal))
                {
                    break; // Handshake complete; consume synthetic initialize response
                }
            }
            catch (JsonException) { }

            // Any server notification emitted during init can be forwarded cleanly
            await WriteHostLineAsync(line, ct).ConfigureAwait(false);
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
                await _log.WriteLineAsync(line).ConfigureAwait(false);
                await _log.FlushAsync().ConfigureAwait(false);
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

    private async Task StopChildLockedAsync()
    {
        Process? proc = _child;
        ChildState? state = _childState;
        _child = null;
        _childState = null;
        if (proc is null)
            return;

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
        finally
        {
            proc.Dispose();
        }
    }

    private bool HasTargetChanged()
    {
        if (_activeTargetDir is null)
            return false;
        try
        {
            string resolved = ResolveTargetDirectory(_currentDir);
            return !string.Equals(resolved, _activeTargetDir, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    public static string ResolveTargetDirectory(string currentDir)
    {
        string full = Path.GetFullPath(currentDir);
        try
        {
            var info = new DirectoryInfo(full);
            FileSystemInfo? resolved = info.ResolveLinkTarget(returnFinalTarget: true);
            if (resolved is not null)
                return Path.GetFullPath(resolved.FullName).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
        catch { }
        return full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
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
            _log.WriteLine($"[solidedge-mcp-proxy] {message}");
            _log.Flush();
        }
        catch { }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;
        await _disposeCts.CancelAsync().ConfigureAwait(false);
        await StopChildAsync().ConfigureAwait(false);
        _disposeCts.Dispose();
    }
}
