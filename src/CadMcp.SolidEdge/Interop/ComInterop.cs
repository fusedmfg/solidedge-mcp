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

    public static object NullUnknown => new UnknownWrapper(null);

    public static DispatchWrapper[] EmptyDispatchArray => Array.Empty<DispatchWrapper>();

    public static UnknownWrapper[] EmptyUnknownArray => Array.Empty<UnknownWrapper>();

    public static DispatchWrapper[] NullDispatchArray(int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        var arr = new DispatchWrapper[count];
        for (int i = 0; i < count; i++) arr[i] = new DispatchWrapper(null);
        return arr;
    }

    public static DispatchWrapper[] ToDispatchArray(params object[] items) =>
        Array.ConvertAll(items, static o => new DispatchWrapper(o));

    public static UnknownWrapper[] ToUnknownArray(params object[] items) =>
        Array.ConvertAll(items, static o => new UnknownWrapper(o));
#pragma warning restore CA1416

    public static object? Invoke(object target, string methodName, ILogger? logger, params object?[] args) =>
        InvokeInternal(target, methodName, byRefIndices: null, logger, args);

    public static object? Invoke(object target, string methodName, params object?[] args) =>
        InvokeInternal(target, methodName, byRefIndices: null, logger: null, args);

    public static object? InvokeByRef(object target, string methodName, int[] byRefIndices, ILogger? logger, params object?[] args) =>
        InvokeInternal(target, methodName, byRefIndices, logger, args);

    public static object? InvokeByRef(object target, string methodName, int[] byRefIndices, params object?[] args) =>
        InvokeInternal(target, methodName, byRefIndices, logger: null, args);

    public static object? GetPropertyByRef(object target, string propertyName, int[] byRefIndices, params object?[] args)
    {
        var pm = new ParameterModifier(args.Length);
        foreach (int idx in byRefIndices) pm[idx] = true;
        return target.GetType().InvokeMember(
            propertyName, BindingFlags.GetProperty, null, target, args, [pm], null, null);
    }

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
            string? n = SanitizeBstr((object?)comObj.Name);
            return string.IsNullOrWhiteSpace(n) ? fallback : n;
        }
        catch
        {
            return fallback;
        }
    }

    /// <summary>
    /// Strips embedded NUL (<c>'\0'</c>) and other non-printable control characters from COM BSTR
    /// out-parameters and trims surrounding whitespace. In .NET, <see cref="char.IsWhiteSpace(char)"/>
    /// returns <c>false</c> for <c>'\0'</c>, so unsanitized BSTRs can bypass <see cref="string.IsNullOrWhiteSpace"/>.
    /// </summary>
    public static string SanitizeBstr(object? raw)
    {
        string? s = raw?.ToString();
        if (string.IsNullOrEmpty(s))
            return string.Empty;

        int nulIdx = s.IndexOf('\0');
        if (nulIdx >= 0)
            s = s[..nulIdx];

        bool hasControl = false;
        foreach (char c in s)
        {
            if (char.IsControl(c)) { hasControl = true; break; }
        }
        if (hasControl)
        {
            var sb = new System.Text.StringBuilder(s.Length);
            foreach (char c in s)
            {
                if (c is '\r' or '\n' or '\t')
                    sb.Append(' ');
                else if (!char.IsControl(c))
                    sb.Append(c);
            }
            s = sb.ToString();
        }

        return s.Trim();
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
