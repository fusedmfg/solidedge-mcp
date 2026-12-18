using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using CadMcp.SolidEdge.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace CadMcp.SolidEdge;

/// <summary>
/// Manages a dedicated STA thread for all Solid Edge 2026 COM Automation calls.
/// MCP server requests arrive on MTA ThreadPool threads; marshaling through a single STA thread
/// eliminates COM RPC_E_WRONG_THREAD and message-filter deadlocks.
/// </summary>
public sealed class SolidEdgeSession : IAsyncDisposable
{
    private readonly BlockingCollection<Action> _queue = new();
    private readonly Thread _staThread;
    private readonly ILogger<SolidEdgeSession> _logger;
    private dynamic? _application;
    private bool _launchedBySession;
    private bool _disposed;

    public DiagnosticRingBuffer Diagnostics { get; }
    public bool LaunchedBySession => _launchedBySession;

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
        foreach (var work in _queue.GetConsumingEnumerable())
        {
            work();
        }
    }

    public Task<T> RunOnStaAsync<T>(Func<T> func, CancellationToken ct = default, [CallerMemberName] string operation = "")
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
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
                try
                {
                    T result = func();
                    double elapsedMs = Stopwatch.GetElapsedTime(startTs).TotalMilliseconds;
                    Diagnostics.Record(operation, elapsedMs, success: true);
                    SolidEdgeLog.StaOperationCompleted(_logger, operation, elapsedMs);
                    tcs.TrySetResult(result);
                }
                catch (Exception ex)
                {
                    double elapsedMs = Stopwatch.GetElapsedTime(startTs).TotalMilliseconds;
                    Diagnostics.Record(operation, elapsedMs, success: false, $"{ex.GetType().Name}: {ex.Message}");
                    SolidEdgeLog.StaOperationFailed(_logger, operation, elapsedMs, ex.Message, ex);
                    tcs.TrySetException(ex);
                }
            }, ct);
        }
        catch (OperationCanceledException)
        {
            return Task.FromCanceled<T>(ct);
        }
        catch (InvalidOperationException)
        {
            return Task.FromException<T>(new ObjectDisposedException(nameof(SolidEdgeSession)));
        }

        return tcs.Task;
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
    public dynamic ConnectOnSta(bool launchIfNotRunning, bool visible)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException(
                "Solid Edge 2026 COM automation requires Windows. Pure engineering calculation tools (ISO/ANSI threads and gears) work cross-platform.");
        }

        // Reuse existing reference if still alive
        if (_application is not null)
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
            }
        }

        // 1. Try attaching to an already-running Solid Edge instance via Running Object Table
        if (TryGetActiveObject(SeConstants.ProgIdApplication, out object? activeObj) && activeObj is not null)
        {
            _application = activeObj;
            _launchedBySession = false;
            try
            {
                _application.DisplayAlerts = false;
            }
            catch (Exception ex) { _logger.LogDebug(ex, "Could not set DisplayAlerts=false on attached Solid Edge instance."); }
            return _application;
        }

        if (!launchIfNotRunning)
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
        _application.Visible = visible;
        _application.DisplayAlerts = false;
        return _application;
    }

    public dynamic GetApplicationOnSta()
    {
        if (_application is null)
        {
            return ConnectOnSta(launchIfNotRunning: true, visible: true);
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
            return ConnectOnSta(launchIfNotRunning: true, visible: true);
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

    public ValueTask DisposeAsync()
    {
        if (_disposed) return ValueTask.CompletedTask;
        _disposed = true;
        _queue.CompleteAdding();
        bool exited = !_staThread.IsAlive || _staThread.Join(TimeSpan.FromSeconds(2));
        if (exited)
        {
            _queue.Dispose();
        }
        return ValueTask.CompletedTask;
    }
}
