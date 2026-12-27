namespace CadMcp.Core;

public readonly record struct CloseDocumentDecision(bool ShouldSave, bool WasDirty);

/// <summary>
/// Pure decision policy for closing a CAD document safely without silently discarding unsaved work
/// or invoking <c>Close(true)</c> on an unsaved pathless document (which throws <c>E_ABORT</c> in Solid Edge).
/// </summary>
public static class CloseDocumentPolicy
{
    public static CloseDocumentDecision Evaluate(
        string documentName,
        bool? isDirty,
        string? documentPath,
        bool saveChanges,
        bool forceDiscard)
    {
        string name = string.IsNullOrWhiteSpace(documentName) ? "Untitled" : documentName;

        if (!saveChanges)
        {
            if (isDirty is null)
            {
                if (!forceDiscard)
                {
                    throw new InvalidOperationException(
                        $"Could not determine unsaved state (Document.Dirty) for '{name}'; save first or pass forceDiscard=true.");
                }

                return new CloseDocumentDecision(ShouldSave: false, WasDirty: true);
            }

            if (isDirty.Value && !forceDiscard)
            {
                throw new InvalidOperationException(
                    $"Document '{name}' has unsaved changes; save first or pass forceDiscard=true.");
            }

            return new CloseDocumentDecision(ShouldSave: false, WasDirty: isDirty.Value);
        }

        bool wasDirty = isDirty ?? true;
        if (!wasDirty)
        {
            return new CloseDocumentDecision(ShouldSave: false, WasDirty: false);
        }

        if (string.IsNullOrWhiteSpace(documentPath))
        {
            throw new InvalidOperationException(
                $"Cannot save unsaved document '{name}' on close because it has no file path; call cad_save_document with a filePath first, or close with saveChanges=false and forceDiscard=true.");
        }

        return new CloseDocumentDecision(ShouldSave: true, WasDirty: true);
    }
}
