using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using CadMcp.SolidEdge.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace CadMcp.SolidEdge;

public sealed record TargetDocumentRequest(string? DocumentName, string? DocumentPath);

/// <summary>
/// Manages a dedicated STA thread for all Solid Edge 2026 COM Automation calls.
/// MCP server requests arrive on MTA ThreadPool threads; marshaling through a single STA thread
/// eliminates COM RPC_E_WRONG_THREAD and message-filter deadlocks.
/// </summary>
public sealed class SolidEdgeSession : IAsyncDisposable
{
    private readonly BlockingCollection<Action> _queue = new();
    private readonly SemaphoreSlim _callGate = new(1, 1);
    private readonly CancellationTokenSource _disposeCts = new();
    private readonly Thread _staThread;
    private readonly ILogger<SolidEdgeSession> _logger;
    private dynamic? _application;
    private bool _launchedBySession;
    private bool _isolatedInstance;
    private bool _preferIsolatedInstance;
    private int _disposed;
    private long _serializedCallCount;
    private long _contendedWaitCount;
    private static readonly AsyncLocal<DiagnosticEntry?[]?> CallFailureSlot = new();
    private static readonly AsyncLocal<TargetDocumentRequest?> TargetDocumentSlot = new();
    private TargetDocumentRequest? _activeTargetDocumentOnSta;

    public DiagnosticRingBuffer Diagnostics { get; }
    public bool LaunchedBySession => _launchedBySession;
    public bool IsolatedInstance => _isolatedInstance;
    public TargetDocumentRequest? ActiveTargetDocumentOnSta => _activeTargetDocumentOnSta;

    /// <summary>
    /// Scopes an explicit target document (<paramref name="documentName"/> and/or <paramref name="documentPath"/>)
    /// for the current async execution flow (#44). Captured on <see cref="RunOnStaAsync{T}"/> entry and applied
    /// inside the single-flight STA COM lock.
    /// </summary>
    public static IDisposable BeginTargetDocumentScope(string? documentName, string? documentPath)
    {
        var previous = TargetDocumentSlot.Value;
        TargetDocumentSlot.Value = string.IsNullOrWhiteSpace(documentName) && string.IsNullOrWhiteSpace(documentPath)
            ? null
            : new TargetDocumentRequest(documentName?.Trim(), documentPath?.Trim());
        return new TargetDocumentScopeReset(previous);
    }

    private sealed class TargetDocumentScopeReset(TargetDocumentRequest? previous) : IDisposable
    {
        public void Dispose() => TargetDocumentSlot.Value = previous;
    }

    /// <summary>
    /// Allocates an async-flow-scoped failure capture slot for the current MCP tool invocation
    /// so CallToolFilters only attaches diagnostics produced by this exact tool call.
    /// </summary>
    public static IDisposable BeginCallFailureScope(out Func<DiagnosticEntry?> readFailure)
    {
        var box = new DiagnosticEntry?[1];
        var previous = CallFailureSlot.Value;
        CallFailureSlot.Value = box;
        readFailure = () => box[0];
        return new ScopeReset(previous);
    }

    private sealed class ScopeReset(DiagnosticEntry?[]? previous) : IDisposable
    {
        public void Dispose() => CallFailureSlot.Value = previous;
    }
    public long SerializedCallCount => Interlocked.Read(ref _serializedCallCount);
    public long ContendedWaitCount => Interlocked.Read(ref _contendedWaitCount);
    private bool IsDisposed => Volatile.Read(ref _disposed) != 0;

    public SolidEdgeSession(ILogger<SolidEdgeSession>? logger = null, DiagnosticRingBuffer? diagnostics = null)
    {
        _logger = logger ?? NullLogger<SolidEdgeSession>.Instance;
        Diagnostics = diagnostics ?? new DiagnosticRingBuffer();
        _staThread = new Thread(StaLoop)
        {
            Name = "SolidEdge-COM-STA",
            IsBackground = true
        };
        if (OperatingSystem.IsWindows())
        {
            _staThread.SetApartmentState(ApartmentState.STA);
        }
        _staThread.Start();
    }

    private void StaLoop()
    {
        bool filterRegistered = false;
        IOleMessageFilter? priorFilter = null;
        if (OperatingSystem.IsWindows())
        {
            try
            {
                int hr = CoRegisterMessageFilter(new ComMessageFilter(), out priorFilter);
                filterRegistered = hr == 0;
                if (hr != 0)
                    _logger.LogDebug("CoRegisterMessageFilter returned HRESULT 0x{Hr:X8} on STA thread.", hr);
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Could not register COM IOleMessageFilter on STA thread.");
            }
        }

        try
        {
            foreach (var work in _queue.GetConsumingEnumerable())
            {
                work();
            }
        }
        finally
        {
            if (filterRegistered && OperatingSystem.IsWindows())
            {
                try { CoRegisterMessageFilter(priorFilter, out _); }
                catch (Exception ex) { _logger.LogDebug(ex, "Could not restore prior COM IOleMessageFilter on STA thread."); }
            }
        }
    }

    public async Task<T> RunOnStaAsync<T>(Func<T> func, CancellationToken ct = default, [CallerMemberName] string operation = "")
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);

        // Single-flight serialization gate (#38): guarantees concurrent parallel MCP tool calls
        // wait in strict FIFO order and never race on Solid Edge STA dispatch or ActiveDocument state.
        bool acquiredImmediately = _callGate.Wait(0);
        if (!acquiredImmediately)
        {
            Interlocked.Increment(ref _contendedWaitCount);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, _disposeCts.Token);
            try
            {
                await _callGate.WaitAsync(linked.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (_disposeCts.IsCancellationRequested && !ct.IsCancellationRequested)
            {
                throw new ObjectDisposedException(nameof(SolidEdgeSession));
            }
        }

        Interlocked.Increment(ref _serializedCallCount);
        TargetDocumentRequest? targetDocument = TargetDocumentSlot.Value;
        try
        {
            ObjectDisposedException.ThrowIf(IsDisposed, this);
            var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);

            try
            {
                _queue.Add(() =>
                {
                    if (ct.IsCancellationRequested)
                    {
                        tcs.TrySetCanceled(ct);
                        return;
                    }

                    long startTs = Stopwatch.GetTimestamp();
                    _activeTargetDocumentOnSta = targetDocument;
                    try
                    {
                        T result = func();
                        double elapsedMs = Stopwatch.GetElapsedTime(startTs).TotalMilliseconds;
                        Diagnostics.Record(operation, elapsedMs, success: true);
                        SolidEdgeLog.StaOperationCompleted(_logger, operation, elapsedMs);
                        _activeTargetDocumentOnSta = null;
                        tcs.TrySetResult(result);
                    }
                    catch (Exception ex)
                    {
                        double elapsedMs = Stopwatch.GetElapsedTime(startTs).TotalMilliseconds;
                        string errText = $"{ex.GetType().Name}: {ex.Message}";
                        Diagnostics.Record(operation, elapsedMs, success: false, errText);
                        SolidEdgeLog.StaOperationFailed(_logger, operation, elapsedMs, ex.Message, ex);
                        _activeTargetDocumentOnSta = null;
                        tcs.TrySetException(ex);
                    }
                    finally
                    {
                        _activeTargetDocumentOnSta = null;
                    }
                }, ct);
            }
            catch (InvalidOperationException)
            {
                throw new ObjectDisposedException(nameof(SolidEdgeSession));
            }

            try
            {
                return await tcs.Task.ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                var slot = CallFailureSlot.Value;
                if (slot is not null)
                    slot[0] = new DiagnosticEntry(DateTimeOffset.UtcNow, operation, 0, false, $"{ex.GetType().Name}: {ex.Message}");
                throw;
            }
        }
        finally
        {
            _callGate.Release();
        }
    }

    public Task RunOnStaAsync(Action action, CancellationToken ct = default, [CallerMemberName] string operation = "") =>
        RunOnStaAsync<object?>(() =>
        {
            action();
            return null;
        }, ct, operation);

    /// <summary>
    /// Attaches to an active Solid Edge 2026 instance, or launches one if requested.
    /// Must be called on the STA thread.
    /// </summary>
    public dynamic ConnectOnSta(bool launchIfNotRunning, bool visible, bool isolatedInstance = false)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException(
                "Solid Edge 2026 COM automation requires Windows. Pure engineering calculation tools (ISO/ANSI threads and gears) work cross-platform.");
        }

        bool useIsolated = isolatedInstance || _preferIsolatedInstance ||
            string.Equals(Environment.GetEnvironmentVariable("SOLIDEDGE_MCP_ISOLATED_INSTANCE"), "1", StringComparison.Ordinal);
        if (isolatedInstance)
            _preferIsolatedInstance = true;

        // Reuse existing reference if still alive (unless caller explicitly requests a fresh isolated instance while attached to a shared one)
        if (_application is not null && (!useIsolated || _isolatedInstance))
        {
            try
            {
                _ = (string)_application.Version;
                return _application;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Cached SolidEdge.Application reference is stale; reconnecting.");
                _application = null;
                _launchedBySession = false;
                _isolatedInstance = false;
            }
        }

        // 1. Try attaching to an already-running Solid Edge instance via Running Object Table (skipped when isolatedInstance=true)
        if (!useIsolated && TryGetActiveObject(SeConstants.ProgIdApplication, out object? activeObj) && activeObj is not null)
        {
            _application = activeObj;
            _launchedBySession = false;
            _isolatedInstance = false;
            try
            {
                _application.DisplayAlerts = false;
            }
            catch (Exception ex) { _logger.LogDebug(ex, "Could not set DisplayAlerts=false on attached Solid Edge instance."); }
            return _application;
        }

        if (!useIsolated && !launchIfNotRunning)
        {
            throw new InvalidOperationException("Solid Edge 2026 is not currently running and launchIfNotRunning=false.");
        }

        // 2. Launch a new Solid Edge 2026 instance
        Type? seType = Type.GetTypeFromProgID(SeConstants.ProgIdApplication);
        if (seType is null)
        {
            throw new InvalidOperationException(
                $"COM ProgID '{SeConstants.ProgIdApplication}' is not registered. Verify Solid Edge 2026 is installed.");
        }

        _application = Activator.CreateInstance(seType)
            ?? throw new InvalidOperationException("Failed to create SolidEdge.Application COM instance.");

        _launchedBySession = true;
        _isolatedInstance = useIsolated;
        _application.Visible = visible;
        _application.DisplayAlerts = false;
        return _application;
    }

    public dynamic GetApplicationOnSta()
    {
        if (_application is null)
        {
            return ConnectOnSta(launchIfNotRunning: true, visible: true, isolatedInstance: _preferIsolatedInstance);
        }

        try
        {
            _ = (string)_application.Version;
            return _application;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Cached SolidEdge.Application reference failed health check; reconnecting.");
            _application = null;
            _launchedBySession = false;
            _isolatedInstance = false;
            return ConnectOnSta(launchIfNotRunning: true, visible: true, isolatedInstance: _preferIsolatedInstance);
        }
    }

    public dynamic? TryGetCachedApplicationOnSta()
    {
        if (_application is null) return null;
        try
        {
            _ = (string)_application.Version;
            return _application;
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "TryGetCachedApplicationOnSta health check failed; clearing cached reference.");
            _application = null;
            _launchedBySession = false;
            _isolatedInstance = false;
            return null;
        }
    }

    private static bool TryGetActiveObject(string progId, out object? result)
    {
        result = null;
        if (!OperatingSystem.IsWindows()) return false;

        int hrClsid = CLSIDFromProgID(progId, out Guid clsid);
        if (hrClsid < 0) return false;

        int hrObj = GetActiveObject(ref clsid, IntPtr.Zero, out object obj);
        if (hrObj < 0) return false;

        result = obj;
        return true;
    }

    [DllImport("ole32.dll", CharSet = CharSet.Unicode)]
    private static extern int CLSIDFromProgID(string lpszProgID, out Guid pclsid);

    [DllImport("oleaut32.dll")]
    private static extern int GetActiveObject(ref Guid rclsid, IntPtr pvReserved, [MarshalAs(UnmanagedType.IUnknown)] out object ppunk);

    [DllImport("ole32.dll")]
    private static extern int CoRegisterMessageFilter(IOleMessageFilter? newFilter, out IOleMessageFilter? oldFilter);

    [ComImport, Guid("00000016-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IOleMessageFilter
    {
        [PreserveSig]
        int HandleInComingCall(int dwCallType, IntPtr hTaskCaller, int dwTickCount, IntPtr lpInterfaceInfo);

        [PreserveSig]
        int RetryRejectedCall(IntPtr hTaskCallee, int dwTickCount, int dwRejectType);

        [PreserveSig]
        int MessagePending(IntPtr hTaskCallee, int dwTickCount, int dwPendingType);
    }

    private sealed class ComMessageFilter : IOleMessageFilter
    {
        private const int ServerCallIsHandled = 0;
        private const int ServerCallRetryLater = 2;
        private const int PendingMsgWaitDefProcess = 2;
        private const int MaxRetryDurationMs = 30_000;

        public int HandleInComingCall(int dwCallType, IntPtr hTaskCaller, int dwTickCount, IntPtr lpInterfaceInfo) =>
            ServerCallIsHandled;

        public int RetryRejectedCall(IntPtr hTaskCallee, int dwTickCount, int dwRejectType) =>
            dwRejectType == ServerCallRetryLater && dwTickCount >= 0 && dwTickCount < MaxRetryDurationMs ? 100 : -1;

        public int MessagePending(IntPtr hTaskCallee, int dwTickCount, int dwPendingType) =>
            PendingMsgWaitDefProcess;
    }

    public ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return ValueTask.CompletedTask;
        try { _disposeCts.Cancel(); } catch (ObjectDisposedException) { }
        // Always queue the isolated-instance Quit() check onto the STA thread before CompleteAdding()
        // so it executes strictly after any in-flight ConnectOnSta completes (no cross-thread race).
        try
        {
            _queue.Add(() =>
            {
                if (_isolatedInstance && _launchedBySession && _application is not null)
                {
                    try { _application.Quit(); }
                    catch (Exception ex) { _logger.LogDebug(ex, "Best-effort Quit() on isolated Solid Edge instance failed."); }
                    _application = null;
                    _isolatedInstance = false;
                    _launchedBySession = false;
                }
            });
        }
        catch (InvalidOperationException) { }
        _queue.CompleteAdding();
        bool exited = !_staThread.IsAlive || _staThread.Join(TimeSpan.FromSeconds(4));
        if (exited)
        {
            _queue.Dispose();
        }
        // Intentionally do not dispose _callGate (no unmanaged handle unless AvailableWaitHandle is touched)
        // so in-flight STA continuations can cleanly release without racing against disposal.
        return ValueTask.CompletedTask;
    }
}
