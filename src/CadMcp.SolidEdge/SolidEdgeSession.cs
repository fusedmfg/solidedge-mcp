using System.Collections.Concurrent;
using System.Runtime.InteropServices;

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
    private dynamic? _application;
    private bool _disposed;

    public SolidEdgeSession()
    {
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

    public Task<T> RunOnStaAsync<T>(Func<T> func, CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);

        _queue.Add(() =>
        {
            if (ct.IsCancellationRequested)
            {
                tcs.TrySetCanceled(ct);
                return;
            }

            try
            {
                tcs.TrySetResult(func());
            }
            catch (Exception ex)
            {
                tcs.TrySetException(ex);
            }
        }, ct);

        return tcs.Task;
    }

    public Task RunOnStaAsync(Action action, CancellationToken ct = default) =>
        RunOnStaAsync<object?>(() =>
        {
            action();
            return null;
        }, ct);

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
            catch
            {
                _application = null;
            }
        }

        // 1. Try attaching to an already-running Solid Edge instance via Running Object Table
        if (TryGetActiveObject(SeConstants.ProgIdApplication, out object? activeObj) && activeObj is not null)
        {
            _application = activeObj;
            try
            {
                _application.DisplayAlerts = false;
            }
            catch { /* ignore if busy */ }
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
        catch
        {
            _application = null;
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
        catch
        {
            _application = null;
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
        if (_staThread.IsAlive)
        {
            _staThread.Join(TimeSpan.FromSeconds(2));
        }
        _queue.Dispose();
        return ValueTask.CompletedTask;
    }
}
