using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using CadMcp.SolidEdge.Diagnostics;
using Microsoft.Extensions.Logging;

namespace CadMcp.SolidEdge.Interop;

/// <summary>
/// Centralized late-bound COM interop layer for Solid Edge Automation.
/// Encapsulates SAFEARRAY(VT_DISPATCH), null IDispatch, ParameterModifier by-ref marshaling,
/// optional-argument handling, timing, and HRESULT-enriched diagnostics.
/// </summary>
internal static class ComInterop
{
#pragma warning disable CA1416 // Solid Edge COM automation is Windows-only (guarded at SolidEdgeSession.ConnectOnSta)
    public static object NullDispatch => new DispatchWrapper(null);

    public static DispatchWrapper[] ToDispatchArray(params object[] items) =>
        Array.ConvertAll(items, static o => new DispatchWrapper(o));
#pragma warning restore CA1416

    public static object? Invoke(object target, string methodName, ILogger? logger, params object?[] args) =>
        InvokeInternal(target, methodName, byRefIndices: null, logger, args);

    public static object? Invoke(object target, string methodName, params object?[] args) =>
        InvokeInternal(target, methodName, byRefIndices: null, logger: null, args);

    public static object? InvokeByRef(object target, string methodName, int[] byRefIndices, ILogger? logger, params object?[] args) =>
        InvokeInternal(target, methodName, byRefIndices, logger, args);

    public static object? InvokeByRef(object target, string methodName, int[] byRefIndices, params object?[] args) =>
        InvokeInternal(target, methodName, byRefIndices, logger: null, args);

    private static object? InvokeInternal(object target, string methodName, int[]? byRefIndices, ILogger? logger, object?[] args)
    {
        long startTs = Stopwatch.GetTimestamp();
        try
        {
            object? result;
            if (byRefIndices is { Length: > 0 })
            {
                var pm = new ParameterModifier(args.Length);
                foreach (int idx in byRefIndices) pm[idx] = true;
                result = target.GetType().InvokeMember(
                    methodName, BindingFlags.InvokeMethod, null, target, args, [pm], null, null);
            }
            else
            {
                result = target.GetType().InvokeMember(
                    methodName, BindingFlags.InvokeMethod, null, target, args);
            }

            if (logger is not null)
                SolidEdgeLog.ComInvokeSucceeded(logger, methodName, args.Length, Stopwatch.GetElapsedTime(startTs).TotalMilliseconds);
            return result;
        }
        catch (TargetInvocationException tie) when (tie.InnerException is not null)
        {
            var wrapped = new SolidEdgeComException(methodName, tie.InnerException);
            if (logger is not null)
                SolidEdgeLog.ComInvokeFailed(logger, methodName, args.Length, wrapped.HResultHex, wrapped.Message);
            throw wrapped;
        }
        catch (COMException comEx)
        {
            var wrapped = new SolidEdgeComException(methodName, comEx);
            if (logger is not null)
                SolidEdgeLog.ComInvokeFailed(logger, methodName, args.Length, wrapped.HResultHex, wrapped.Message);
            throw wrapped;
        }
    }

    public static string TryGetName(dynamic comObj, string fallback)
    {
        try
        {
            string? n = (string?)comObj.Name;
            return string.IsNullOrWhiteSpace(n) ? fallback : n;
        }
        catch
        {
            return fallback;
        }
    }

    public static bool TrySetProperty(object target, string propertyName, object? value)
    {
        try
        {
            target.GetType().InvokeMember(propertyName, BindingFlags.SetProperty, null, target, [value]);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
