using Microsoft.Extensions.Logging;

namespace CadMcp.SolidEdge.Diagnostics;

/// <summary>
/// High-performance source-generated structured log messages for Solid Edge COM automation.
/// </summary>
internal static partial class SolidEdgeLog
{
    [LoggerMessage(EventId = 1001, Level = LogLevel.Information, Message = "Connected to Solid Edge {Version} (running={WasRunning}, documents={DocumentCount})")]
    public static partial void Connected(ILogger logger, string version, bool wasRunning, int documentCount);

    [LoggerMessage(EventId = 1002, Level = LogLevel.Information, Message = "Launched new Solid Edge instance (visible={Visible})")]
    public static partial void Launched(ILogger logger, bool visible);

    [LoggerMessage(EventId = 1003, Level = LogLevel.Debug, Message = "STA operation '{Operation}' completed in {ElapsedMs:F1} ms")]
    public static partial void StaOperationCompleted(ILogger logger, string operation, double elapsedMs);

    [LoggerMessage(EventId = 1004, Level = LogLevel.Error, Message = "STA operation '{Operation}' failed after {ElapsedMs:F1} ms: {ErrorMessage}")]
    public static partial void StaOperationFailed(ILogger logger, string operation, double elapsedMs, string errorMessage, Exception exception);

    [LoggerMessage(EventId = 1005, Level = LogLevel.Debug, Message = "COM invoke {MethodName}({ArgCount} args) succeeded in {ElapsedMs:F1} ms")]
    public static partial void ComInvokeSucceeded(ILogger logger, string methodName, int argCount, double elapsedMs);

    [LoggerMessage(EventId = 1006, Level = LogLevel.Warning, Message = "COM invoke {MethodName}({ArgCount} args) failed (HRESULT={HResultHex}): {Message}")]
    public static partial void ComInvokeFailed(ILogger logger, string methodName, int argCount, string hResultHex, string message);

    [LoggerMessage(EventId = 1007, Level = LogLevel.Debug, Message = "Profile '{Context}' validated with status {Status} (segments={SegmentCount})")]
    public static partial void ProfileValidated(ILogger logger, string context, int status, int segmentCount);
}
