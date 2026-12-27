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

        await using var backend = LiveTestBackendFactory.Create();
        await backend.ConnectAsync(launchIfNotRunning: true, visible: true);
        var rig = new McpToolRig(backend);

        var failures = new List<string>();
        var passed = new List<string>();

        foreach (var recipe in ModelRecipes.All)
        {
            try
            {
                await recipe.ExecuteAsync(rig, outDir, CancellationToken.None);

                // Semantic & physical post-condition oracle (never rely on "no exception thrown" alone)
                if (recipe.Id == "18_gearbox_assembly_and_draft")
                {
                    string pdfPath = Path.Combine(outDir, "18_gearbox_drawing.pdf");
                    Assert.True(File.Exists(pdfPath) && new FileInfo(pdfPath).Length > 1000,
                        $"Expected non-empty drawing PDF at '{pdfPath}'.");
                }
                else
                {
                    var mass = await backend.GetMassPropertiesAsync();
                    var bbox = await backend.GetBoundingBoxAsync();
                    Assert.True(mass.VolumeCubicMm > 0, $"[{recipe.Id}] Expected VolumeCubicMm > 0, got {mass.VolumeCubicMm}.");
                    Assert.True(bbox.SizeXMm > 0 && bbox.SizeYMm > 0 && bbox.SizeZMm > 0,
                        $"[{recipe.Id}] Expected positive 3D bounding box, got {bbox.SizeXMm}x{bbox.SizeYMm}x{bbox.SizeZMm} mm.");

                    if (recipe.Id == "01_iso_spur_gear")
                    {
                        string pngPath = Path.Combine(outDir, "01_iso_spur_gear.png");
                        Assert.True(File.Exists(pngPath) && new FileInfo(pngPath).Length > 8000,
                            $"[{recipe.Id}] Expected rendered PNG > 8000 bytes at '{pngPath}'.");
                    }
                    else if (recipe.Id == "17_sheet_metal_chassis")
                    {
                        Assert.True(bbox.SizeZMm >= 20.0,
                            $"[{recipe.Id}] Expected bent sheet-metal flanges with SizeZMm >= 20 mm, got {bbox.SizeZMm:F2} mm.");
                        string dxfPath = Path.Combine(outDir, "17_sheet_metal_chassis_flat.dxf");
                        Assert.True(File.Exists(dxfPath) && new FileInfo(dxfPath).Length > 1000,
                            $"[{recipe.Id}] Expected non-empty flat pattern DXF at '{dxfPath}'.");
                    }
                }

                passed.Add(recipe.Id);
            }
            catch (Exception ex)
            {
                failures.Add($"[{recipe.Id}] {ex}");
            }
            finally
            {
                try { await rig.Session.CloseDocumentAsync(saveChanges: false, forceDiscard: true); } catch { /* ignore cleanup errors */ }
            }
        }

        if (failures.Count > 0)
        {
            Assert.Fail($"Live Solid Edge benchmark: {passed.Count}/{ModelRecipes.All.Count} passed, {failures.Count} failed.\n\nPassed: {string.Join(", ", passed)}\n\nFailures:\n" + string.Join("\n\n---\n\n", failures));
        }
    }
}
