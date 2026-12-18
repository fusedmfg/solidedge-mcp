using System.Reflection;
using System.Text.Json;
using CadMcp.Core.Models;
using CadMcp.Server.Tools;
using CadMcp.SolidEdge;
using CadMcp.Tests.ModelLibrary;
using ModelContextProtocol.Server;
using Xunit;

namespace CadMcp.Tests;

[Collection("SolidEdgeLive")]
public sealed class Tier1Tests
{
    // === Unit tests (always run) ===

    [Theory]
    [InlineData("Unite", BooleanOperation.Unite)]
    [InlineData("subtract", BooleanOperation.Subtract)]
    [InlineData("INTERSECT", BooleanOperation.Intersect)]
    public void EnumParser_BooleanOperation_ValidValues(string raw, BooleanOperation expected)
    {
        Assert.Equal(expected, EnumParser.ParseStrict<BooleanOperation>(raw, "operation"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("1")]
    [InlineData("Merge")]
    public void EnumParser_BooleanOperation_RejectsInvalidValues(string raw)
    {
        Assert.Throws<ArgumentException>(() => EnumParser.ParseStrict<BooleanOperation>(raw, "operation"));
    }

    [Fact]
    public void ServerAssembly_ExposesAllExpectedTier1Tools()
    {
        var toolNames = typeof(FeatureLifecycleTools).Assembly
            .GetTypes()
            .Where(t => t.GetCustomAttribute<McpServerToolTypeAttribute>() is not null)
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
            .Select(m => m.GetCustomAttribute<McpServerToolAttribute>()?.Name)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .ToHashSet(StringComparer.Ordinal);

        string[] expectedTier1 =
        [
            "cad_set_feature_suppressed", "cad_rename_feature", "cad_reorder_feature", "cad_delete_feature",
            "cad_list_bodies", "cad_add_body", "cad_activate_body", "cad_boolean_bodies",
            "cad_list_materials", "cad_get_material", "cad_set_material",
            "cad_list_properties", "cad_set_property", "cad_delete_custom_property",
            "cad_check_body_geometry", "cad_heal_and_optimize_body",
            "cad_create_coordinate_system", "cad_list_coordinate_systems",
            "cad_create_3d_sketch_lines", "cad_create_3d_sketch_spline",
            "cad_get_pmi_summary", "cad_set_pmi_visibility", "cad_create_pmi_model_view"
        ];

        foreach (string name in expectedTier1)
            Assert.Contains(name, toolNames);

        Assert.True(toolNames.Count >= 80, $"Expected at least 80 tools, found {toolNames.Count}.");
    }

    [Fact]
    public async Task MultiBodyTools_RejectsInvalidOperationString()
    {
        await using var backend = new RecordingCadBackend();
        await backend.CreateNewPartAsync();
        var tools = new MultiBodyTools(backend);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            tools.BooleanBodiesAsync("1", "[\"2\"]", "InvalidOp"));
    }

    [Fact]
    public async Task ReferenceGeometryTools_Deserializes3DSegmentsAndSplinePoints()
    {
        await using var backend = new RecordingCadBackend();
        await backend.CreateNewPartAsync();
        var tools = new ReferenceGeometryTools(backend);

        string lineRes = await tools.Create3DSketchLinesAsync(
            """[{"startMm":{"x":0,"y":0,"z":0},"endMm":{"x":50,"y":25,"z":30}}]""",
            "RouteLines");
        using (var doc = JsonDocument.Parse(lineRes))
            Assert.True(doc.RootElement.GetProperty("Success").GetBoolean());
        Assert.Contains("Create3DSketchLines(1)", backend.CallLog);

        string splineRes = await tools.Create3DSketchSplineAsync(
            """[{"x":0,"y":0,"z":0},{"x":20,"y":10,"z":15},{"x":50,"y":25,"z":30}]""",
            closed: true,
            name: "RouteSpline");
        using (var doc = JsonDocument.Parse(splineRes))
            Assert.True(doc.RootElement.GetProperty("Success").GetBoolean());
        Assert.Contains("Create3DSketchSpline(3,closed=True)", backend.CallLog);
    }

    [Fact]
    public async Task SolidEdgeBackend_Tier1_RejectsInvalidBoundaryInputsBeforeCom()
    {
        await using var backend = LiveTestBackendFactory.Create();

        // BodyCheck & Heal guards
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.CheckBodyGeometryAsync(sliverToleranceMm: 0));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.CheckBodyGeometryAsync(shortEdgeToleranceMm: double.NaN));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.CheckBodyGeometryAsync(smallFaceRadiusMm: double.PositiveInfinity));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.HealAndOptimizeBodyAsync(heal: false, optimize: false));

        // CSYS & 3D Sketch NaN/null/degenerate guards
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.CreateCoordinateSystemAsync(xMm: double.NaN));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.Create3DSketchLinesAsync([null!]));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.Create3DSketchLinesAsync([new LineSegment3D(new Point3D(1, 2, 3), new Point3D(1, 2, 3))]));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.Create3DSketchLinesAsync([new LineSegment3D(new Point3D(0, 0, 0), new Point3D(double.NaN, 0, 0))]));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.Create3DSketchSplineAsync([new Point3D(0, 0, 0), null!]));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.Create3DSketchSplineAsync([new Point3D(0, 0, 0), new Point3D(0, 0, 0)]));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.Create3DSketchSplineAsync([new Point3D(0, 0, 0), new Point3D(double.PositiveInfinity, 1, 1)]));

        // PMI guards
        await Assert.ThrowsAsync<ArgumentException>(() => backend.SetPmiVisibilityAsync(null, null, null));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.CreatePmiModelViewAsync(""));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.CreatePmiModelViewAsync("View1", renderMode: -1));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.CreatePmiModelViewAsync("View1", renderMode: 5));
    }

    // === Live Solid Edge 2026 Integration Tests (opt-in via SOLIDEDGE_LIVE_TESTS=1) ===

    [Fact]
    public async Task LiveSolidEdge_Tier1_FeatureLifecycle_SuppressRenameReorderDelete()
    {
        if (!IsLiveEnabled()) return;

        await using var backend = LiveTestBackendFactory.Create();
        await backend.ConnectAsync(launchIfNotRunning: true, visible: true);
        await backend.CreateNewPartAsync();
        try
        {
            await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(40, 20));
            double fullVol = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;

            var cut1 = await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(10, 20, IsCutout: true));
            var cut2 = await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(4, 20, CenterXMm: 12, IsCutout: true));
            double cutVol = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
            Assert.True(cutVol < fullVol - 1500.0, $"Expected cutouts to remove > 1500 mm³, got {fullVol - cutVol:F1}.");

            await backend.RenameFeatureAsync(cut1.FeatureName!, "CenterBore");
            await backend.RenameFeatureAsync(cut2.FeatureName!, "SideHole");

            await backend.SetFeatureSuppressedAsync("CenterBore", true);
            double suppVol = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
            Assert.InRange(suppVol - cutVol, 1500.0, 1650.0); // π * 5² * 20 ≈ 1570.8 mm³

            await backend.SetFeatureSuppressedAsync("CenterBore", false);
            double unsuppVol = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
            Assert.InRange(Math.Abs(unsuppVol - cutVol), 0.0, 1.0);

            await backend.ReorderFeatureAsync("SideHole", "CenterBore", insertBefore: true);
            var feats = await backend.ListFeaturesAsync();
            int sideIdx = feats.First(f => f.Name == "SideHole").Index;
            int centerIdx = feats.First(f => f.Name == "CenterBore").Index;
            Assert.True(sideIdx < centerIdx, $"Expected SideHole ({sideIdx}) before CenterBore ({centerIdx}).");

            await backend.DeleteFeatureAsync("CenterBore");
            await backend.DeleteFeatureAsync("SideHole");
            double restoredVol = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
            Assert.InRange(Math.Abs(restoredVol - fullVol), 0.0, 1.0);
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
        }
    }

    [Fact]
    public async Task LiveSolidEdge_Tier1_MultiBody_Activate_AndAllBooleans()
    {
        if (!IsLiveEnabled()) return;

        await using var backend = LiveTestBackendFactory.Create();
        await backend.ConnectAsync(launchIfNotRunning: true, visible: true);
        await backend.CreateNewPartAsync();
        try
        {
            await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(40, 20));
            await backend.AddBodyAsync("ToolBody");
            await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(20, 20, CenterXMm: 15));

            var bodies = await backend.ListBodiesAsync();
            Assert.Equal(2, bodies.Count);
            Assert.All(bodies, b =>
            {
                Assert.True(b.IsSolid);
                Assert.True(b.Valid);
                Assert.True(b.VolumeCubicMm > 5000.0);
            });

            // Verify ActivateBody + active-body ListFeaturesAsync
            await backend.ActivateBodyAsync("ToolBody");
            var toolFeats = await backend.ListFeaturesAsync();
            Assert.Single(toolFeats);
            await backend.ActivateBodyAsync("1");

            double v1 = bodies[0].VolumeCubicMm; // ~25132.7
            double v2 = bodies[1].VolumeCubicMm; // ~6283.2

            // Unite
            var uniteRes = await backend.BooleanBodiesAsync("1", ["ToolBody"], BooleanOperation.Unite);
            double vUnite = (await backend.ListBodiesAsync())[0].VolumeCubicMm;
            Assert.True(vUnite > v1 && vUnite < v1 + v2, $"Expected Unite volume between {v1:F1} and {v1 + v2:F1}, got {vUnite:F1}.");
            await backend.DeleteFeatureAsync(uniteRes.FeatureName!);

            // Intersect
            var interRes = await backend.BooleanBodiesAsync("1", ["ToolBody"], BooleanOperation.Intersect);
            double vInter = (await backend.ListBodiesAsync())[0].VolumeCubicMm;
            Assert.InRange(vInter, 4500.0, 5100.0); // ~4785.1 mm³
            await backend.DeleteFeatureAsync(interRes.FeatureName!);

            // Subtract (exact conservation: v1 - vInter ≈ vSub)
            var subRes = await backend.BooleanBodiesAsync("1", ["ToolBody"], BooleanOperation.Subtract);
            Assert.True(subRes.Success);
            double vSub = (await backend.ListBodiesAsync())[0].VolumeCubicMm;
            Assert.InRange(Math.Abs((v1 - vInter) - vSub), 0.0, 2.0);
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
        }
    }

    [Fact]
    public async Task LiveSolidEdge_Tier1_Materials_Properties_AndBodyCheck()
    {
        if (!IsLiveEnabled()) return;

        await using var backend = LiveTestBackendFactory.Create();
        await backend.ConnectAsync(launchIfNotRunning: true, visible: true);
        await backend.CreateNewPartAsync();
        try
        {
            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(40, 30, 20));

            // Materials
            var matList = await backend.ListMaterialsAsync();
            Assert.NotEmpty(matList.AvailableLibraries);
            Assert.NotEmpty(matList.Materials);

            string targetMat = matList.Materials.First(m => m.Contains("Steel", StringComparison.OrdinalIgnoreCase));
            await backend.SetMaterialAsync(targetMat, matList.LibraryName);
            var matInfo = await backend.GetMaterialAsync();
            Assert.Equal(targetMat, matInfo.Name, ignoreCase: true);
            Assert.True(matInfo.DensityKgPerM3 is > 1000.0, $"Expected positive SI density, got {matInfo.DensityKgPerM3}.");

            // Properties (standard + custom + delete tombstone filter)
            await backend.SetPropertyAsync("Title", "Tier1VerificationPart", "SummaryInformation");
            var summaryProps = await backend.ListPropertiesAsync("SummaryInformation");
            Assert.Contains(summaryProps, p => p.Name == "Title" && p.Value == "Tier1VerificationPart");

            await backend.SetPropertyAsync("PartNumber", "SE-T1-001", "Custom");
            await backend.SetPropertyAsync("TempRev", "A", "Custom");
            await backend.DeleteCustomPropertyAsync("TempRev");

            var customProps = await backend.ListPropertiesAsync("Custom");
            Assert.Contains(customProps, p => p.Name == "PartNumber" && p.Value == "SE-T1-001");
            Assert.DoesNotContain(customProps, p => p.Name == "TempRev");
            Assert.All(customProps, p => Assert.False(string.IsNullOrWhiteSpace(p.Name)));

            // BodyCheck & Heal
            var check = await backend.CheckBodyGeometryAsync();
            Assert.True(check.Valid);
            Assert.True(check.IsSolid);
            Assert.InRange(check.VolumeCubicMm, 23999.0, 24001.0);
            Assert.Equal(0, check.PrimaryFaultCount);
            Assert.Equal(0, check.SecondaryFaultCount);

            var healRes = await backend.HealAndOptimizeBodyAsync(heal: true, optimize: true);
            Assert.True(healRes.Success);
            var postHeal = await backend.CheckBodyGeometryAsync();
            Assert.True(postHeal.Valid && postHeal.IsSolid);
            Assert.InRange(postHeal.VolumeCubicMm, 23999.0, 24001.0);
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
        }
    }

    [Fact]
    public async Task LiveSolidEdge_Tier1_CoordinateSystems_3DSketches_AndPmi()
    {
        if (!IsLiveEnabled()) return;

        await using var backend = LiveTestBackendFactory.Create();
        await backend.ConnectAsync(launchIfNotRunning: true, visible: true);
        await backend.CreateNewPartAsync();
        try
        {
            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(40, 30, 20));

            // Coordinate System
            var csRes = await backend.CreateCoordinateSystemAsync(10, 20, 30, 0, 0, 45, "FixtureCSYS");
            Assert.True(csRes.Success);
            Assert.Equal("FixtureCSYS", csRes.FeatureName);
            var csysList = await backend.ListCoordinateSystemsAsync();
            var fixture = Assert.Single(csysList, c => c.Name == "FixtureCSYS");
            Assert.InRange(fixture.OriginMm.X, 9.99, 10.01);
            Assert.InRange(fixture.OriginMm.Y, 19.99, 20.01);
            Assert.InRange(fixture.OriginMm.Z, 29.99, 30.01);
            Assert.InRange(fixture.RotZDeg, 44.99, 45.01);

            // 3D Sketches (lines + open spline + closed spline)
            var linesRes = await backend.Create3DSketchLinesAsync(
                [
                    new LineSegment3D(new Point3D(0, 0, 0), new Point3D(40, 0, 20)),
                    new LineSegment3D(new Point3D(40, 0, 20), new Point3D(40, 30, 35))
                ],
                "RouteLines");
            Assert.True(linesRes.Success);
            Assert.Equal("RouteLines", linesRes.FeatureName);

            var splineRes = await backend.Create3DSketchSplineAsync(
                [new Point3D(0, 0, 0), new Point3D(20, 10, 15), new Point3D(50, 25, 30)],
                closed: false,
                name: "RouteSpline");
            Assert.True(splineRes.Success);
            Assert.Equal("RouteSpline", splineRes.FeatureName);

            var closedSplineRes = await backend.Create3DSketchSplineAsync(
                [new Point3D(0, 0, 25), new Point3D(20, 0, 30), new Point3D(20, 20, 25), new Point3D(0, 20, 30)],
                closed: true,
                name: "ClosedLoop3D");
            Assert.True(closedSplineRes.Success);
            Assert.Equal("ClosedLoop3D", closedSplineRes.FeatureName);

            // PMI (note: PMI.Show reads back false when 0 PMI dimensions/annotations exist; toggle ShowDimensions & ShowAnnotations)
            await backend.SetPmiVisibilityAsync(showDimensions: false, showAnnotations: false);
            var pmiHidden = await backend.GetPmiSummaryAsync();
            Assert.False(pmiHidden.ShowDimensions);
            Assert.False(pmiHidden.ShowAnnotations);

            await backend.SetPmiVisibilityAsync(show: true, showDimensions: true, showAnnotations: true);
            await backend.CreatePmiModelViewAsync("IsoInspection");
            var pmi = await backend.GetPmiSummaryAsync();
            Assert.True(pmi.ShowDimensions);
            Assert.True(pmi.ShowAnnotations);
            Assert.Contains("IsoInspection", pmi.ModelViews);
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
        }
    }

    private static bool IsLiveEnabled() =>
        string.Equals(Environment.GetEnvironmentVariable("SOLIDEDGE_LIVE_TESTS"), "1", StringComparison.Ordinal);
}
