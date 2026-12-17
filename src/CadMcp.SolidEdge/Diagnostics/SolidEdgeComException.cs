using System.Runtime.InteropServices;

namespace CadMcp.SolidEdge.Diagnostics;

/// <summary>
/// Enriched exception for Solid Edge COM automation failures, preserving the exact HRESULT
/// and attaching actionable troubleshooting hints.
/// </summary>
public sealed class SolidEdgeComException : Exception
{
    public string Operation { get; }
    public int ComHResult { get; }
    public string HResultHex => $"0x{ComHResult:X8}";
    public string? Hint { get; }

    public SolidEdgeComException(string operation, Exception inner)
        : base(BuildMessage(operation, inner, out int hr, out string? hint), inner)
    {
        Operation = operation;
        ComHResult = hr;
        Hint = hint;
    }

    private static string BuildMessage(string operation, Exception inner, out int hr, out string? hint)
    {
        hr = inner is COMException comEx ? comEx.HResult : inner.HResult;
        hint = unchecked((uint)hr) switch
        {
            0x80020005 => "COM type mismatch (DISP_E_TYPEMISMATCH): check SAFEARRAY(VT_DISPATCH) or optional parameter marshaling.",
            0x80004003 => "COM null/invalid pointer (E_POINTER): verify target topology entity (face/edge) is valid for this feature.",
            0x8001010A => "Solid Edge is busy (RPC_E_SERVERCALL_RETRYLATER): a modal dialog may be open in Solid Edge.",
            0x80004005 => "Solid Edge rejected the geometry/feature parameters (E_FAIL): check profile closure, feature side, or geometric constraints.",
            _ => null
        };

        string suffix = hint is not null ? $" Hint: {hint}" : string.Empty;
        return $"Solid Edge COM call '{operation}' failed (0x{hr:X8}): {inner.Message}{suffix}";
    }
}
