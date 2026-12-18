using CadMcp.SolidEdge;
using Xunit;

namespace CadMcp.Tests;

[CollectionDefinition("SolidEdgeLive", DisableParallelization = true)]
public sealed class SolidEdgeLiveCollectionDefinition
{
}

internal static class LiveTestCleanup
{
    /// <summary>
    /// Best-effort closes all open documents in the singleton Solid Edge session inside a test's
    /// <c>finally</c> block without ever throwing (so cleanup never masks a real assertion/COM failure
    /// and never leaks open documents or file locks into subsequent live tests).
    /// </summary>
    public static async Task CloseAllDocumentsBestEffortAsync(SolidEdgeBackend backend)
    {
        try
        {
            for (int guard = 0; guard < 16; guard++)
            {
                var open = await backend.ListOpenDocumentsAsync();
                if (open.Count == 0)
                    break;
                await backend.CloseDocumentAsync(saveChanges: false);
            }
        }
        catch
        {
            // Intentionally swallowed in test cleanup so real test exceptions are never masked.
        }
    }

    public static void DeleteDirectoryBestEffort(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
            return;
        try { Directory.Delete(path, recursive: true); } catch { }
    }
}
