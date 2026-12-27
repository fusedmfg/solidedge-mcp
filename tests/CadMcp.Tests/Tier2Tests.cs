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
public sealed class Tier2Tests
{
    // === Unit tests (always run) ===

    [Fact]
    public void ServerAssembly_ExposesAllExpectedTier2Tools()
    {
        var toolNames = typeof(AssemblyTools).Assembly
            .GetTypes()
            .Where(t => t.GetCustomAttribute<McpServerToolTypeAttribute>() is not null)
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
            .Select(m => m.GetCustomAttribute<McpServerToolAttribute>()?.Name)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .ToHashSet(StringComparer.Ordinal);

        string[] expectedTier2 =
        [
            // Assembly
            "cad_check_interference", "cad_get_occurrence_transform", "cad_set_occurrence_transform",
            "cad_update_occurrence", "cad_extract_assembly_bom",
            // Draft
            "cad_list_drawing_views", "cad_add_drawing_dimension", "cad_add_drawing_callout",
            "cad_add_parts_list", "cad_list_draft_annotations",
            // Sheet Metal
            "cad_get_sheet_metal_bend_table", "cad_set_sheet_metal_globals",
            "cad_add_sheet_metal_hem", "cad_add_sheet_metal_jog", "cad_add_contour_flange",
            // Scale, Split & Surfaces
            "cad_scale_body", "cad_split_body",
            "cad_create_extruded_surface", "cad_create_offset_surface", "cad_thicken_surface"
        ];

        foreach (string name in expectedTier2)
            Assert.Contains(name, toolNames);

        Assert.True(toolNames.Count >= 100, $"Expected at least 100 MCP tools, found {toolNames.Count}.");
    }

    [Theory]
    [InlineData("Set1VsAllOther", InterferenceComparisonMode.Set1VsAllOther)]
    [InlineData("set1vsvisible", InterferenceComparisonMode.Set1VsVisible)]
    [InlineData("SET1VSITSELF", InterferenceComparisonMode.Set1VsItself)]
    [InlineData("Set1VsSet2", InterferenceComparisonMode.Set1VsSet2)]
    public void EnumParser_InterferenceComparisonMode_Valid(string raw, InterferenceComparisonMode expected)
    {
        Assert.Equal(expected, EnumParser.ParseStrict<InterferenceComparisonMode>(raw, "comparisonMode"));
    }

    [Theory]
    [InlineData("LineLength", DrawingDimensionMode.LineLength)]
    [InlineData("circlediameter", DrawingDimensionMode.CircleDiameter)]
    [InlineData("RetrieveModelDimensions", DrawingDimensionMode.RetrieveModelDimensions)]
    public void EnumParser_DrawingDimensionMode_Valid(string raw, DrawingDimensionMode expected)
    {
        Assert.Equal(expected, EnumParser.ParseStrict<DrawingDimensionMode>(raw, "mode"));
    }

    [Theory]
    [InlineData("Closed", SheetMetalHemType.Closed)]
    [InlineData("open", SheetMetalHemType.Open)]
    [InlineData("SFlange", SheetMetalHemType.SFlange)]
    [InlineData("Curl", SheetMetalHemType.Curl)]
    public void EnumParser_SheetMetalHemType_Valid(string raw, SheetMetalHemType expected)
    {
        Assert.Equal(expected, EnumParser.ParseStrict<SheetMetalHemType>(raw, "hemType"));
    }

    [Fact]
    public async Task Tier2Tools_ValidateEnumsAndDeserializeInputs()
    {
        await using var backend = new RecordingCadBackend();
        await backend.CreateNewPartAsync();

        var assyTools = new AssemblyTools(backend);
        await Assert.ThrowsAsync<ArgumentException>(() => assyTools.CheckInterferenceAsync(comparisonMode: "BogusMode"));

        var draftTools = new DraftTools(backend);
        await Assert.ThrowsAsync<ArgumentException>(() => draftTools.AddDrawingDimensionAsync(1, mode: "InvalidDim"));

        var smTools = new SheetMetalTools(backend);
        await Assert.ThrowsAsync<ArgumentException>(() => smTools.AddSheetMetalHemAsync(1, hemType: "NotAHem"));

        string cfJson = await smTools.AddContourFlangeAsync(
            """[{"x":0,"y":0},{"x":50,"y":0},{"x":50,"y":30}]""",
            widthMm: 80);
        using (var doc = JsonDocument.Parse(cfJson))
            Assert.True(doc.RootElement.GetProperty("Success").GetBoolean());
        Assert.Contains("AddContourFlange(3,80)", backend.CallLog);

        var surfTools = new SurfaceTools(backend);
        string surfJson = await surfTools.CreateExtrudedSurfaceAsync(
            """[{"x":0,"y":0},{"x":40,"y":0}]""",
            depthMm: 25);
        using (var doc = JsonDocument.Parse(surfJson))
            Assert.True(doc.RootElement.GetProperty("Success").GetBoolean());
        Assert.Contains("CreateExtrudedSurface(2,25)", backend.CallLog);
    }

    [Fact]
    public async Task SolidEdgeBackend_Tier2_RejectsInvalidBoundaryInputsBeforeCom()
    {
        await using var backend = LiveTestBackendFactory.Create();

        // Assembly guards
        await Assert.ThrowsAsync<ArgumentException>(() => backend.GetOccurrenceTransformAsync(""));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.SetOccurrenceTransformAsync(" ", 0, 0, 0));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.SetOccurrenceTransformAsync("occ1", double.NaN, 0, 0));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.UpdateOccurrenceAsync("occ1", visible: null, includeInBom: null, delete: false));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.CheckInterferenceAsync(["occ1"], ["occ2"], InterferenceComparisonMode.Set1VsAllOther));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.CheckInterferenceAsync([""], comparisonMode: InterferenceComparisonMode.Set1VsAllOther));

        // Draft guards
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddDrawingCalloutAsync(10, 10, ""));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddDrawingCalloutAsync(double.PositiveInfinity, 10, "NOTE"));

        // Sheet Metal guards (including NaN / Infinity / null elements)
        await Assert.ThrowsAsync<ArgumentException>(() => backend.SetSheetMetalGlobalsAsync());
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.SetSheetMetalGlobalsAsync(thicknessMm: 0));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.SetSheetMetalGlobalsAsync(thicknessMm: double.NaN));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.SetSheetMetalGlobalsAsync(bendRadiusMm: double.PositiveInfinity));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.SetSheetMetalGlobalsAsync(kFactor: 1.5));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddSheetMetalHemAsync(new SheetMetalHemRequest(1, SheetMetalHemType.Open, BendRadiusMm: -1)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddSheetMetalHemAsync(new SheetMetalHemRequest(1, SheetMetalHemType.Open, FlangeLengthMm: double.NaN)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddSheetMetalJogAsync(new SheetMetalJogRequest(new Point2D(0, 0), new Point2D(0, 10), OffsetMm: 0)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddSheetMetalJogAsync(new SheetMetalJogRequest(new Point2D(double.NaN, 0), new Point2D(0, 10), OffsetMm: 10)));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddSheetMetalJogAsync(new SheetMetalJogRequest(null!, new Point2D(0, 10), OffsetMm: 10)));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddSheetMetalJogAsync(new SheetMetalJogRequest(new Point2D(5, 5), new Point2D(5, 5), OffsetMm: 10)));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddContourFlangeAsync(new ContourFlangeRequest([new Point2D(0, 0)], WidthMm: 50)));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddContourFlangeAsync(new ContourFlangeRequest([new Point2D(0, 0), null!], WidthMm: 50)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddContourFlangeAsync(new ContourFlangeRequest([new Point2D(0, 0), new Point2D(double.NaN, 10)], WidthMm: 50)));

        // Scale, Split & Surface guards
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.ScaleBodyAsync("1", 0, 1, 1));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.ScaleBodyAsync("1", 1, double.NaN, 1));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.SplitBodyAsync("1", PlaneReference.TopXY, double.NaN));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.CreateExtrudedSurfaceAsync([new Point2D(0, 0), new Point2D(10, 0)], depthMm: 0));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.CreateExtrudedSurfaceAsync([new Point2D(0, 0), new Point2D(10, 0)], depthMm: 10, closedProfile: false, wantEndCaps: true));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.CreateExtrudedSurfaceAsync([new Point2D(0, 0), null!], depthMm: 10));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.CreateExtrudedSurfaceAsync([new Point2D(0, 0), new Point2D(double.PositiveInfinity, 0)], depthMm: 10));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.CreateOffsetSurfaceAsync(1, offsetMm: -1));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.ThickenSurfaceAsync(1, thicknessMm: 0));
    }

    // === Live Solid Edge 2026 Integration Tests ===

    [Fact]
    public async Task LiveSolidEdge_Tier2_AssemblyInterferenceTransformsAndBom()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("SOLIDEDGE_LIVE_TESTS"), "1", StringComparison.Ordinal))
            return;

        string tmpDir = Path.Combine(Path.GetTempPath(), $"se_tier2_assy_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);
        await using var backend = LiveTestBackendFactory.Create();
        try
        {
            await backend.ConnectAsync();

            // Create and save a 40x40x40 box part
            await backend.CreateNewPartAsync();
            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(40, 40, 40));
            string partPath = Path.Combine(tmpDir, "box40.par");
            await backend.SaveDocumentAsync(partPath);
            await backend.CloseDocumentAsync(saveChanges: false);

            // Create assembly with two occurrences
            await backend.CreateNewAssemblyAsync();
            var occ1 = await backend.AddAssemblyOccurrenceAsync(partPath, 0, 0, 0);
            var occ2 = await backend.AddAssemblyOccurrenceAsync(partPath, 0, 0, 0);

            // Move occ2 to overlap occ1 (X=10mm, rotated 45 deg Z)
            var tx = await backend.SetOccurrenceTransformAsync(occ2.Name, 10, 0, 0, 0, 0, 45);
            Assert.InRange(tx.OriginMm.X, 9.9, 10.1);
            Assert.InRange(tx.RotZDeg, 44.9, 45.1);

            var readTx = await backend.GetOccurrenceTransformAsync(occ2.Name);
            Assert.InRange(readTx.OriginMm.X, 9.9, 10.1);
            Assert.InRange(readTx.RotZDeg, 44.9, 45.1);

            // Check interference -> confirmed
            var intOver = await backend.CheckInterferenceAsync([occ1.Name], comparisonMode: InterferenceComparisonMode.Set1VsAllOther);
            Assert.Equal(InterferenceStatus.ConfirmedInterference, intOver.Status);
            Assert.True(intOver.InterferenceCount >= 1);

            // Separate occ2 -> no interference
            await backend.SetOccurrenceTransformAsync(occ2.Name, 100, 0, 0, 0, 0, 0);
            var intClear = await backend.CheckInterferenceAsync();
            Assert.Equal(InterferenceStatus.NoInterference, intClear.Status);
            Assert.Equal(0, intClear.InterferenceCount);

            // BOM extraction (2 instances of box40)
            var bom = await backend.ExtractAssemblyBomAsync();
            Assert.Equal(1, bom.UniquePartCount);
            Assert.Equal(2, bom.TotalQuantity);
            Assert.Equal("box40", bom.Items[0].PartName, ignoreCase: true);

            // Exclude occ2 from BOM & hide
            var upd = await backend.UpdateOccurrenceAsync(occ2.Name, visible: false, includeInBom: false);
            Assert.True(upd.Success);
            var bomAfterExclude = await backend.ExtractAssemblyBomAsync();
            Assert.Equal(1, bomAfterExclude.TotalQuantity);

            // Delete occ2
            var del = await backend.UpdateOccurrenceAsync(occ2.Name, delete: true);
            Assert.True(del.Success);
            var remaining = await backend.ListAssemblyOccurrencesAsync();
            Assert.Single(remaining);
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
            LiveTestCleanup.DeleteDirectoryBestEffort(tmpDir);
        }
    }

    [Fact]
    public async Task LiveSolidEdge_Tier2_DraftViewsDimensionsCalloutAndPartsList()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("SOLIDEDGE_LIVE_TESTS"), "1", StringComparison.Ordinal))
            return;

        string tmpDir = Path.Combine(Path.GetTempPath(), $"se_tier2_draft_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);
        await using var backend = LiveTestBackendFactory.Create();
        try
        {
            await backend.ConnectAsync();

            await backend.CreateNewPartAsync();
            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(40, 40, 40));
            string partPath = Path.Combine(tmpDir, "block40.par");
            await backend.SaveDocumentAsync(partPath);
            await backend.CloseDocumentAsync(saveChanges: false);

            await backend.CreateNewAssemblyAsync();
            await backend.AddAssemblyOccurrenceAsync(partPath, 0, 0, 0);
            await backend.AddAssemblyOccurrenceAsync(partPath, 100, 0, 0);
            string assyPath = Path.Combine(tmpDir, "blocks.asm");
            await backend.SaveDocumentAsync(assyPath);
            await backend.CloseDocumentAsync(saveChanges: false);

            await backend.CreateNewDraftAsync();
            await backend.AddDrawingViewsAsync(new DrawingViewsRequest(assyPath, Scale: 1.0, IncludeIsometric: true));

            var views = await backend.ListDrawingViewsAsync();
            Assert.Equal(4, views.Count);
            var viewWithLines = views.First(v => v.LineCount > 0);

            var dimRes = await backend.AddDrawingDimensionAsync(viewWithLines.Index, DrawingDimensionMode.LineLength, 1);
            Assert.True(dimRes.Success);
            Assert.Contains("40.00 mm", dimRes.Message);

            var calloutRes = await backend.AddDrawingCalloutAsync(240, 190, "INSPECT CRITICAL", "NOTE 1", isCallout: true);
            Assert.True(calloutRes.Success);
            Assert.Contains("INSPECT CRITICAL", calloutRes.FeatureName ?? "");

            var pl = await backend.AddPartsListAsync(viewIndex: viewWithLines.Index, autoBalloon: false);
            Assert.True(pl.RowCount >= 1, "Expected at least 1 row in assembly Parts List.");
            Assert.True(pl.ColumnCount >= 2);
            Assert.Contains(pl.Rows.SelectMany(r => r), cell => cell.Contains("block40", StringComparison.OrdinalIgnoreCase));

            var summary = await backend.ListDraftAnnotationsAsync();
            Assert.Equal(4, summary.ViewCount);
            Assert.True(summary.DimensionCount >= 1);
            Assert.True(summary.BalloonCount >= 1);
            Assert.Equal(1, summary.PartsListCount);
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
            LiveTestCleanup.DeleteDirectoryBestEffort(tmpDir);
        }
    }

    [Fact]
    public async Task LiveSolidEdge_Tier2_SheetMetalBendTableGlobalsHemJogAndContourFlange()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("SOLIDEDGE_LIVE_TESTS"), "1", StringComparison.Ordinal))
            return;

        await using var backend = LiveTestBackendFactory.Create();
        try
        {
            await backend.ConnectAsync();

            // 1. Globals + Hem + Jog + Bend Table inspection
            await backend.CreateNewSheetMetalAsync(thicknessMm: 1.5, bendRadiusMm: 1.5, kFactor: 0.33);
            var globals = await backend.SetSheetMetalGlobalsAsync(thicknessMm: 2.0, bendRadiusMm: 2.0, reliefWidthMm: 2.5, reliefLengthMm: 3.5, kFactor: 0.35);
            Assert.InRange(globals.ThicknessMm, 1.99, 2.01);
            Assert.InRange(globals.DefaultBendRadiusMm, 1.99, 2.01);
            Assert.InRange(globals.ReliefWidthMm, 2.49, 2.51);
            Assert.InRange(globals.ReliefLengthMm, 3.49, 3.51);
            Assert.InRange(globals.KFactor, 0.34, 0.36);

            await backend.AddSheetMetalTabAsync(100, 60, thicknessMm: 2.0);
            var edges = await backend.QueryEdgesAsync("Line", minLengthMm: 99, maxLengthMm: 101);
            Assert.NotEmpty(edges);

            var hemRes = await backend.AddSheetMetalHemAsync(new SheetMetalHemRequest(edges[0].Index, SheetMetalHemType.Open, BendRadiusMm: 2.0, FlangeLengthMm: 10.0));
            Assert.True(hemRes.Success);

            var jogRes = await backend.AddSheetMetalJogAsync(new SheetMetalJogRequest(new Point2D(0, -30), new Point2D(0, 30), OffsetMm: 15.0));
            Assert.True(jogRes.Success);

            var bendTable = await backend.GetSheetMetalBendTableAsync();
            Assert.Equal(3, bendTable.BendCount); // 1 bend from Hem + 2 bends from Jog
            Assert.All(bendTable.Bends, b => Assert.True(b.BendRadiusMm > 0));
            await backend.CloseDocumentAsync(saveChanges: false, forceDiscard: true);

            // 2. Contour Flange (L-bracket profile -> 1 bend)
            await backend.CreateNewSheetMetalAsync(thicknessMm: 2.0, bendRadiusMm: 2.0, kFactor: 0.33);
            var cfRes = await backend.AddContourFlangeAsync(new ContourFlangeRequest(
                [new Point2D(0, 0), new Point2D(50, 0), new Point2D(50, 30)],
                WidthMm: 80.0,
                BendRadiusMm: 2.0));
            Assert.True(cfRes.Success);
            var cfBends = await backend.GetSheetMetalBendTableAsync();
            Assert.Equal(1, cfBends.BendCount);
            var cfMass = await backend.GetMassPropertiesAsync();
            Assert.True(cfMass.VolumeCubicMm > 10_000, $"Expected contour flange volume > 10,000 mm³, got {cfMass.VolumeCubicMm}.");
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
        }
    }

    [Fact]
    public async Task LiveSolidEdge_Tier2_BodyScaleSplitAndConstructionSurfaces()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("SOLIDEDGE_LIVE_TESTS"), "1", StringComparison.Ordinal))
            return;

        await using var backend = LiveTestBackendFactory.Create();
        try
        {
            await backend.ConnectAsync();

            await backend.CreateNewPartAsync();
            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(40, 40, 40)); // 64,000 mm³

            // Scale 2x along X -> 128,000 mm³
            var scaleRes = await backend.ScaleBodyAsync("1", 2.0, 1.0, 1.0);
            Assert.True(scaleRes.Success);
            var massScaled = await backend.GetMassPropertiesAsync();
            Assert.InRange(massScaled.VolumeCubicMm, 127_900, 128_100);

            // Split horizontally at Z = 20 mm -> 2 design bodies of ~64,000 mm³ each
            var splitRes = await backend.SplitBodyAsync("1", PlaneReference.TopXY, planeOffsetMm: 20.0);
            Assert.True(splitRes.Success);
            var bodies = await backend.ListBodiesAsync();
            Assert.Equal(2, bodies.Count);
            Assert.All(bodies, b => Assert.InRange(b.VolumeCubicMm, 63_900, 64_100));

            // Construction Extruded Surface (40 x 30 mm) + Thicken (5 mm -> +6,000 mm³ solid)
            double volBeforeThicken = (await backend.ListBodiesAsync()).Sum(b => b.VolumeCubicMm);
            var extSurfRes = await backend.CreateExtrudedSurfaceAsync(
                [new Point2D(100, 0), new Point2D(140, 0)],
                depthMm: 30.0);
            Assert.True(extSurfRes.Success);
            int extSurfIdx;
            using (var d = JsonDocument.Parse(JsonSerializer.Serialize(extSurfRes.Details)))
                extSurfIdx = d.RootElement.GetProperty("SurfaceIndex").GetInt32();
            Assert.True(extSurfIdx >= 1);

            var thickenRes = await backend.ThickenSurfaceAsync(extSurfIdx, thicknessMm: 5.0);
            Assert.True(thickenRes.Success);
            double volAfterThicken = (await backend.ListBodiesAsync()).Sum(b => b.VolumeCubicMm);
            Assert.InRange(volAfterThicken - volBeforeThicken, 5_900, 6_100);

            // Construction Offset Surface from queried planar face + Thicken from OffsetSurfaces
            var faces = await backend.QueryFacesAsync("Planar");
            Assert.NotEmpty(faces);
            var offSurfRes = await backend.CreateOffsetSurfaceAsync(faces[0].Index, offsetMm: 5.0);
            Assert.True(offSurfRes.Success);
            int offSurfIdx;
            using (var d = JsonDocument.Parse(JsonSerializer.Serialize(offSurfRes.Details)))
                offSurfIdx = d.RootElement.GetProperty("SurfaceIndex").GetInt32();
            Assert.True(offSurfIdx >= 1);

            var thickenOffsetRes = await backend.ThickenSurfaceAsync(offSurfIdx, thicknessMm: 2.0, fromOffsetSurfaces: true);
            Assert.True(thickenOffsetRes.Success);
            double volAfterOffsetThicken = (await backend.ListBodiesAsync()).Sum(b => b.VolumeCubicMm);
            Assert.True(volAfterOffsetThicken > volAfterThicken + 1_000,
                $"Expected thickening offset surface to add > 1,000 mm³ (delta={volAfterOffsetThicken - volAfterThicken:F2} mm³).");
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
        }
    }
}
