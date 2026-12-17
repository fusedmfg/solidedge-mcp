using CadMcp.SolidEdge;
using Xunit;

namespace CadMcp.Tests.ModelLibrary;

[Collection("SolidEdgeLive")]
public sealed class ModelLibraryTests
{
    public static IEnumerable<object[]> AllRecipeIds() =>
        ModelRecipes.All.Select(r => new object[] { r.Id });

    [Theory]
    [MemberData(nameof(AllRecipeIds))]
    public async Task Recipe_ExecutesCleanly_ThroughMcpTools(string recipeId)
    {
        var recipe = ModelRecipes.All.Single(r => r.Id == recipeId);
        await using var backend = new RecordingCadBackend();
        var rig = new McpToolRig(backend);

        string tempDir = Path.Combine(Path.GetTempPath(), "solidedge-mcp-dryrun");
        await recipe.ExecuteAsync(rig, tempDir, CancellationToken.None);

        Assert.NotEmpty(backend.Features);
        Assert.NotEmpty(backend.CallLog);
        Assert.Contains(backend.CallLog, c => c.StartsWith("Export(", StringComparison.Ordinal));
    }

    [Fact]
    public void ModelLibrary_CoversAllSevenEngineeringDomains()
    {
        var domains = ModelRecipes.All.Select(r => r.Domain).Distinct().ToList();
        Assert.True(domains.Count >= 7, $"Expected at least 7 domains, found: {string.Join(", ", domains)}");
        Assert.Equal(18, ModelRecipes.All.Count);
    }

    /// <summary>
    /// Opt-in live integration runner against a real Solid Edge 2026 installation.
    /// Enable by setting environment variable: SOLIDEDGE_LIVE_TESTS=1
    /// Generates real .x_t, .stp, .3mf, and .png artifacts under output/models/.
    /// </summary>
    [Fact]
    public async Task LiveSolidEdge_RunFullModelLibrary_WhenEnabled()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("SOLIDEDGE_LIVE_TESTS"), "1", StringComparison.Ordinal))
            return; // Opt-in only so CI / default `dotnet test` stays fast and headless

        string outDir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "output", "models"));
        Directory.CreateDirectory(outDir);

        await using var backend = new SolidEdgeBackend();
        await backend.ConnectAsync(launchIfNotRunning: true, visible: true);
        var rig = new McpToolRig(backend);

        var failures = new List<string>();
        var passed = new List<string>();

        foreach (var recipe in ModelRecipes.All)
        {
            try
            {
                await recipe.ExecuteAsync(rig, outDir, CancellationToken.None);
                passed.Add(recipe.Id);
            }
            catch (Exception ex)
            {
                failures.Add($"[{recipe.Id}] {ex}");
            }
            finally
            {
                try { await rig.Session.CloseDocumentAsync(saveChanges: false); } catch { /* ignore cleanup errors */ }
            }
        }

        if (failures.Count > 0)
        {
            Assert.Fail($"Live Solid Edge benchmark: {passed.Count}/{ModelRecipes.All.Count} passed, {failures.Count} failed.\n\nPassed: {string.Join(", ", passed)}\n\nFailures:\n" + string.Join("\n\n---\n\n", failures));
        }
    }
}
