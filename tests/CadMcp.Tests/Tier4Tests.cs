using System.Reflection;
using CadMcp.Core.Models;
using CadMcp.Server.Tools;
using CadMcp.SolidEdge;
using ModelContextProtocol.Server;
using Xunit;

namespace CadMcp.Tests;

[Collection("SolidEdgeLive")]
public sealed class Tier4Tests
{
    // === Unit tests (always run) ===

    [Fact]
    public void ServerAssembly_ExposesAllExpectedTier4Tools()
    {
        var toolNames = typeof(SurfaceTools).Assembly
            .GetTypes()
            .Where(t => t.GetCustomAttribute<McpServerToolTypeAttribute>() is not null)
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
            .Select(m => m.GetCustomAttribute<McpServerToolAttribute>()?.Name)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .ToHashSet(StringComparer.Ordinal);

        string[] expectedTier4 =
        [
            // Surfacing
            "cad_create_lofted_surface", "cad_create_swept_surface",
            "cad_stitch_surfaces", "cad_trim_surface",
            // Sheet Metal
            "cad_add_sheet_metal_gusset", "cad_add_sheet_metal_close_corner", "cad_add_sheet_metal_etch",
            // Draft
            "cad_add_auxiliary_view", "cad_add_center_mark",
            "cad_add_center_line", "cad_add_draft_table"
        ];

        foreach (string name in expectedTier4)
            Assert.Contains(name, toolNames);

        Assert.True(toolNames.Count >= 129);
    }

    [Theory]
    [InlineData("Left", TrimSurfaceSide.Left)]
    [InlineData("right", TrimSurfaceSide.Right)]
    public void EnumParser_TrimSurfaceSide_Valid(string raw, TrimSurfaceSide expected)
    {
        Assert.Equal(expected, EnumParser.ParseStrict<TrimSurfaceSide>(raw, "areaSide"));
    }

    [Theory]
    [InlineData("CloseFaces", CloseCornerClosureType.CloseFaces)]
    [InlineData("overlapfaces", CloseCornerClosureType.OverlapFaces)]
    public void EnumParser_CloseCornerClosureType_Valid(string raw, CloseCornerClosureType expected)
    {
        Assert.Equal(expected, EnumParser.ParseStrict<CloseCornerClosureType>(raw, "closureType"));
    }

    [Theory]
    [InlineData("Off", CloseCornerTreatmentType.Off)]
    [InlineData("Intersect", CloseCornerTreatmentType.Intersect)]
    [InlineData("CircularCutout", CloseCornerTreatmentType.CircularCutout)]
    [InlineData("UCutout", CloseCornerTreatmentType.UCutout)]
    [InlineData("VCutout", CloseCornerTreatmentType.VCutout)]
    [InlineData("SquareCutout", CloseCornerTreatmentType.SquareCutout)]
    [InlineData("miter", CloseCornerTreatmentType.Miter)]
    public void EnumParser_CloseCornerTreatmentType_Valid(string raw, CloseCornerTreatmentType expected)
    {
        Assert.Equal(expected, EnumParser.ParseStrict<CloseCornerTreatmentType>(raw, "treatmentType"));
    }

    [Fact]
    public void EnumParser_Tier4_RejectsInvalidValues()
    {
        Assert.Throws<ArgumentException>(() => EnumParser.ParseStrict<TrimSurfaceSide>("Top", "areaSide"));
        Assert.Throws<ArgumentException>(() => EnumParser.ParseStrict<CloseCornerClosureType>("Butt", "closureType"));
        Assert.Throws<ArgumentException>(() => EnumParser.ParseStrict<CloseCornerTreatmentType>("Bevel", "treatmentType"));
    }

    [Fact]
    public async Task SolidEdgeBackend_Tier4_RejectsInvalidBoundaryInputsBeforeCom()
    {
        await using var backend = LiveTestBackendFactory.Create();

        // Surfacing guards
        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.CreateLoftedSurfaceAsync(null!));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.CreateLoftedSurfaceAsync(
            new LoftedSurfaceRequest([new LoftSection(0, "Circle", DiameterMm: 20)])));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.CreateLoftedSurfaceAsync(
            new LoftedSurfaceRequest([
                new LoftSection(0, null!, DiameterMm: 20),
                new LoftSection(20, "Circle", DiameterMm: 10)
            ])));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.CreateLoftedSurfaceAsync(
            new LoftedSurfaceRequest([
                new LoftSection(10, "Circle", DiameterMm: 20),
                new LoftSection(10, "Circle", DiameterMm: 10)
            ])));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.CreateLoftedSurfaceAsync(
            new LoftedSurfaceRequest([
                new LoftSection(0, "Polygon", PolygonPointsMm: [new Point2D(0, 0), new Point2D(0, 0), new Point2D(10, 10)]),
                new LoftSection(20, "Circle", DiameterMm: 10)
            ])));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.CreateLoftedSurfaceAsync(
            new LoftedSurfaceRequest([
                new LoftSection(0, "Circle", DiameterMm: -5),
                new LoftSection(20, "Circle", DiameterMm: 10)
            ])));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.CreateLoftedSurfaceAsync(
            new LoftedSurfaceRequest([
                new LoftSection(0, "Star", DiameterMm: 20),
                new LoftSection(20, "Circle", DiameterMm: 10)
            ])));
        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.CreateSweptSurfaceAsync(null!));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.CreateSweptSurfaceAsync(
            new SweptSurfaceRequest([new Point2D(0, 0)], 10)));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.CreateSweptSurfaceAsync(
            new SweptSurfaceRequest([new Point2D(0, 0), null!], 10)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.CreateSweptSurfaceAsync(
            new SweptSurfaceRequest([new Point2D(0, 0), new Point2D(0, 50)], 0)));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.CreateSweptSurfaceAsync(
            new SweptSurfaceRequest([new Point2D(0, 0), new Point2D(0, 0)], 10)));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.StitchSurfacesAsync([new SurfaceReference("Extruded", 1)]));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.StitchSurfacesAsync(
            [new SurfaceReference("Extruded", 1), new SurfaceReference("extrudedsurfaces", 1)]));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.StitchSurfacesAsync(
            [new SurfaceReference("Extruded", 1), new SurfaceReference("Extruded", 2)], toleranceMm: 0));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.StitchSurfacesAsync(
            [new SurfaceReference("InvalidCollection", 1), new SurfaceReference("Extruded", 2)]));
        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.TrimSurfaceAsync(null!));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.TrimSurfaceAsync(
            new TrimSurfaceRequest(0)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.TrimSurfaceAsync(
            new TrimSurfaceRequest(1, PlaneOffsetMm: double.NaN)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.TrimSurfaceAsync(
            new TrimSurfaceRequest(1, AreaSide: (TrimSurfaceSide)999)));

        // Sheet Metal guards
        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.AddSheetMetalGussetAsync(null!));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddSheetMetalGussetAsync(
            new SheetMetalGussetRequest(BendFaceIndex: 0)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddSheetMetalGussetAsync(
            new SheetMetalGussetRequest(DepthMm: 0)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddSheetMetalGussetAsync(
            new SheetMetalGussetRequest(WidthMm: -2)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddSheetMetalGussetAsync(
            new SheetMetalGussetRequest(TaperAngleDeg: 90)));
        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.AddSheetMetalCloseCornerAsync(null!));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddSheetMetalCloseCornerAsync(
            new SheetMetalCloseCornerRequest(EdgeIndex: 0)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddSheetMetalCloseCornerAsync(
            new SheetMetalCloseCornerRequest(ClosureType: (CloseCornerClosureType)99)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddSheetMetalCloseCornerAsync(
            new SheetMetalCloseCornerRequest(TreatmentType: (CloseCornerTreatmentType)99)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddSheetMetalCloseCornerAsync(
            new SheetMetalCloseCornerRequest(TreatmentType: CloseCornerTreatmentType.CircularCutout, TreatmentDiameterMm: 0)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddSheetMetalCloseCornerAsync(
            new SheetMetalCloseCornerRequest(CornerGapMm: -1)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddSheetMetalCloseCornerAsync(
            new SheetMetalCloseCornerRequest(OverlapRatio: 1.5)));
        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.AddSheetMetalEtchAsync(null!));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddSheetMetalEtchAsync(
            new SheetMetalEtchRequest([new Point2D(0, 0)])));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddSheetMetalEtchAsync(
            new SheetMetalEtchRequest([new Point2D(0, 0), null!])));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddSheetMetalEtchAsync(
            new SheetMetalEtchRequest([new Point2D(0, 0), new Point2D(10, 0)], ClosedProfile: true)));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddSheetMetalEtchAsync(
            new SheetMetalEtchRequest([new Point2D(5, 5), new Point2D(5, 5)])));

        // Draft guards
        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.AddAuxiliaryViewAsync(null!));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddAuxiliaryViewAsync(
            new AuxiliaryViewRequest(0, 0, 0, 10, 10, 50, 50)));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddAuxiliaryViewAsync(
            new AuxiliaryViewRequest(1, 10, 10, 10, 10, 50, 50)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddCenterMarkAsync(double.NaN, 10));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddCenterMarkAsync(10, double.NegativeInfinity));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddCenterLineAsync(0, 0, double.PositiveInfinity, 10));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddCenterLineAsync(10, 10, 10, 10));
        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.AddDraftTableAsync(null!));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddDraftTableAsync(new DraftTableRequest([])));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddDraftTableAsync(
            new DraftTableRequest(["Col1"], Rows: [null!])));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddDraftTableAsync(
            new DraftTableRequest(["Col1"], Rows: [["A", "B"]])));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddDraftTableAsync(
            new DraftTableRequest(["Col1"], ColumnWidthMm: 0)));
    }

    // === Live Solid Edge 2026 integration tests (gated on SOLIDEDGE_LIVE_TESTS=1) ===

    private static bool IsLiveEnabled() =>
        string.Equals(Environment.GetEnvironmentVariable("SOLIDEDGE_LIVE_TESTS"), "1", StringComparison.Ordinal);

    [Fact]
    public async Task Live_Surfaces_LoftSweepStitchTrim()
    {
        if (!IsLiveEnabled()) return;

        await using var backend = LiveTestBackendFactory.Create();
        await backend.ConnectAsync(launchIfNotRunning: true, visible: true);
        await backend.CreateNewPartAsync();
        try
        {
            // 1. Lofted surface between two circles (Z=0 D=50, Z=50 D=30)
            var loftRes = await backend.CreateLoftedSurfaceAsync(new LoftedSurfaceRequest(
            [
                new LoftSection(0, "Circle", DiameterMm: 50),
                new LoftSection(50, "Circle", DiameterMm: 30)
            ]));
            Assert.True(loftRes.Success, loftRes.Message);

            // 2. Swept surface along FrontXZ vertical line
            var sweptRes = await backend.CreateSweptSurfaceAsync(new SweptSurfaceRequest(
                [new Point2D(0, 0), new Point2D(0, 60)],
                SectionDiameterMm: 20,
                PathPlane: PlaneReference.FromStandard(StandardPlane.FrontXZ)));
            Assert.True(sweptRes.Success, sweptRes.Message);

            // 3. Two adjacent extruded surfaces -> Stitch into 2-face stitched surface
            var es1 = await backend.CreateExtrudedSurfaceAsync([new Point2D(50, 0), new Point2D(80, 0)], depthMm: 30);
            var es2 = await backend.CreateExtrudedSurfaceAsync([new Point2D(80, 0), new Point2D(80, 30)], depthMm: 30);
            Assert.True(es1.Success && es2.Success);

            var stitchRes = await backend.StitchSurfacesAsync(
                [new SurfaceReference("Extruded", 1), new SurfaceReference("Extruded", 2)],
                heal: true, toleranceMm: 0.1);
            Assert.True(stitchRes.Success, stitchRes.Message);

            // Verify all construction surfaces are listed with positive face counts
            var allSurfs = await backend.ListConstructionSurfacesAsync();
            Assert.Contains(allSurfs, s => s.Collection == "LoftedSurfaces" && s.FaceCount >= 1);
            Assert.Contains(allSurfs, s => s.Collection == "SweptSurfaces" && s.FaceCount >= 1);
            Assert.Contains(allSurfs, s => s.Collection == "StitchSurfaces" && s.FaceCount == 2);

            // 4. Trim an extruded surface (40x40 mm = 1600 mm²) with an offset RightYZ plane at X=140 mm -> ~800 mm²
            var es3 = await backend.CreateExtrudedSurfaceAsync([new Point2D(120, 0), new Point2D(160, 0)], depthMm: 40);
            Assert.True(es3.Success);
            int es3ConstructionIndex = (int)es3.Details!.GetType().GetProperty("ConstructionIndex")!.GetValue(es3.Details)!;
            var trimRes = await backend.TrimSurfaceAsync(new TrimSurfaceRequest(
                ConstructionIndex: es3ConstructionIndex,
                CuttingPlane: PlaneReference.FromStandard(StandardPlane.RightYZ),
                PlaneOffsetMm: 140.0,
                AreaSide: TrimSurfaceSide.Left));
            Assert.True(trimRes.Success, trimRes.Message);
            int trimCount = (int)trimRes.Details!.GetType().GetProperty("TrimCount")!.GetValue(trimRes.Details)!;
            double areaBefore = (double)trimRes.Details.GetType().GetProperty("AreaBeforeMm2")!.GetValue(trimRes.Details)!;
            double areaAfter = (double)trimRes.Details.GetType().GetProperty("AreaAfterMm2")!.GetValue(trimRes.Details)!;
            Assert.Equal(1, trimCount);
            Assert.True(areaBefore > 0, $"Expected positive construction surface area before trim, got {areaBefore}.");
            Assert.True(areaAfter > 0 && areaAfter < areaBefore * 0.75, $"Expected trimmed surface area to drop from ~{areaBefore:F1} mm² to ~half, got {areaAfter:F1} mm².");

            // 5. Surface-first ThickenSurface on LoftedSurface (Models.Count == 0 — no dummy base solid!)
            var loftSurfInfo = allSurfs.First(s => s.Collection == "LoftedSurfaces");
            var thickenRes = await backend.ThickenSurfaceAsync(loftSurfInfo.Index, 2.0, ExtrudeDirection.Positive, surfaceCollection: "Lofted");
            Assert.True(thickenRes.Success, thickenRes.Message);
            var mass = await backend.GetMassPropertiesAsync();
            Assert.True(mass.VolumeCubicMm > 1000.0, $"Expected surface-first thickened loft volume > 1000 mm³, got {mass.VolumeCubicMm}.");
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
        }
    }

    [Fact]
    public async Task Live_SheetMetal_GussetCloseCornerEtch()
    {
        if (!IsLiveEnabled()) return;

        await using var backend = LiveTestBackendFactory.Create();
        await backend.ConnectAsync(launchIfNotRunning: true, visible: true);
        await backend.CreateNewSheetMetalAsync(thicknessMm: 1.5, bendRadiusMm: 1.5, kFactor: 0.33);
        try
        {
            var tab = await backend.AddSheetMetalTabAsync(100, 80, 1.5);
            Assert.True(tab.Success, tab.Message);
            double tabVolMm3 = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;

            // Add 2 adjacent flanges along X=+50 and Y=+40
            var edges1 = await backend.QueryEdgesAsync("Line");
            var edgeX = edges1.First(e =>
                Math.Abs(e.StartMm.X - 50.0) < 0.2 && Math.Abs(e.EndMm.X - 50.0) < 0.2 &&
                Math.Abs(e.ApproxLengthMm - 80.0) < 1.0 && Math.Abs(e.StartMm.Z - 1.5) < 0.2);
            var fl1 = await backend.AddSheetMetalFlangeAsync(new SheetMetalFlangeRequest(edgeX.Index, 25.0, 90.0));
            Assert.True(fl1.Success, fl1.Message);

            var edges2 = await backend.QueryEdgesAsync("Line");
            var edgeY = edges2.First(e =>
                Math.Abs(e.StartMm.Y - 40.0) < 0.2 && Math.Abs(e.EndMm.Y - 40.0) < 0.2 &&
                e.ApproxLengthMm > 80.0 && Math.Abs(e.StartMm.Z - 1.5) < 0.2);
            var fl2 = await backend.AddSheetMetalFlangeAsync(new SheetMetalFlangeRequest(edgeY.Index, 25.0, 90.0));
            Assert.True(fl2.Success, fl2.Message);

            // 1. Etch path on TopXY (switches doc to Ordered mode)
            var etchRes = await backend.AddSheetMetalEtchAsync(new SheetMetalEtchRequest(
                [new Point2D(-20, 0), new Point2D(20, 0)]));
            Assert.True(etchRes.Success, etchRes.Message);
            Assert.Equal(1, (int)etchRes.Details!.GetType().GetProperty("EtchCount")!.GetValue(etchRes.Details)!);

            // 1b. Verify AddSheetMetalFlangeAsync works AFTER Ordered mode was activated (Critical #2 regression check)
            double volBeforeFlange3 = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
            var edgesAfterEtch = await backend.QueryEdgesAsync("Line");
            var edgeNegX = edgesAfterEtch.First(e =>
                Math.Abs(e.StartMm.X - (-50.0)) < 0.2 && Math.Abs(e.EndMm.X - (-50.0)) < 0.2 &&
                e.ApproxLengthMm > 70.0 && Math.Abs(e.StartMm.Z - 1.5) < 0.2);
            var fl3 = await backend.AddSheetMetalFlangeAsync(new SheetMetalFlangeRequest(edgeNegX.Index, 20.0, 90.0));
            Assert.True(fl3.Success, fl3.Message);
            double volAfterFlange3 = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
            Assert.True(volAfterFlange3 > volBeforeFlange3 + 1000.0,
                $"Expected flange added after Ordered Etch to increase volume ({volBeforeFlange3:F1} -> {volAfterFlange3:F1} mm³).");

            // 2. Gusset across first cylindrical bend
            var gussetRes = await backend.AddSheetMetalGussetAsync(new SheetMetalGussetRequest(
                DistanceFromEdgeMm: 30.0, DepthMm: 6.0, WidthMm: 6.0));
            Assert.True(gussetRes.Success, gussetRes.Message);
            Assert.Equal(1, (int)gussetRes.Details!.GetType().GetProperty("GussetCount")!.GetValue(gussetRes.Details)!);

            // 3. Close 2-bend corner where Flange 1 & Flange 2 meet
            var closeRes = await backend.AddSheetMetalCloseCornerAsync(new SheetMetalCloseCornerRequest(
                ClosureType: CloseCornerClosureType.CloseFaces,
                TreatmentType: CloseCornerTreatmentType.Off,
                CornerGapMm: 0.5));
            Assert.True(closeRes.Success, closeRes.Message);
            Assert.Equal(1, (int)closeRes.Details!.GetType().GetProperty("CloseCornerCount")!.GetValue(closeRes.Details)!);

            var features = await backend.ListFeaturesAsync();
            Assert.Contains("Etch", etchRes.FeatureName ?? "", StringComparison.OrdinalIgnoreCase);
            Assert.Contains(features, f => f.Name.Contains("Gusset", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(features, f => f.Name.Contains("Close", StringComparison.OrdinalIgnoreCase));

            var mass = await backend.GetMassPropertiesAsync();
            Assert.True(mass.VolumeCubicMm > tabVolMm3 + 4000.0,
                $"Expected flanges + gusset + close corner volume ({mass.VolumeCubicMm:F1}) to significantly exceed base tab ({tabVolMm3:F1}).");
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
        }
    }

    [Fact]
    public async Task Live_Draft_AuxiliaryViewCenterMarksCenterLinesTable()
    {
        if (!IsLiveEnabled()) return;

        string tmpDir = Path.Combine(Path.GetTempPath(), "SolidEdgeMcp_Tier4_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tmpDir);
        string partPath = Path.Combine(tmpDir, "cylinder.par");
        string pdfPath = Path.Combine(tmpDir, "tier4_drawing.pdf");

        await using var backend = LiveTestBackendFactory.Create();
        await backend.ConnectAsync(launchIfNotRunning: true, visible: true);
        try
        {
            // Create & save a simple 3D cylinder part
            await backend.CreateNewPartAsync();
            var cyl = await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(60, 40));
            Assert.True(cyl.Success, cyl.Message);
            await backend.SaveDocumentAsync(partPath);
            await backend.CloseDocumentAsync(saveChanges: false);

            // Create Draft document and place views
            await backend.CreateNewDraftAsync();
            var viewsRes = await backend.AddDrawingViewsAsync(new DrawingViewsRequest(partPath, Scale: 1.0, IncludeIsometric: false));
            Assert.True(viewsRes.Success, viewsRes.Message);

            var viewsBefore = await backend.ListDrawingViewsAsync();
            Assert.True(viewsBefore.Count >= 1);
            var sourceView = viewsBefore[0];

            // 1. Auxiliary view folded from queried source view
            var auxRes = await backend.AddAuxiliaryViewAsync(new AuxiliaryViewRequest(
                SourceViewIndex: sourceView.Index,
                FoldStartXMm: 90, FoldStartYMm: 90,
                FoldEndXMm: 150, FoldEndYMm: 150,
                TargetXMm: 220, TargetYMm: 90));
            Assert.True(auxRes.Success, auxRes.Message);

            var viewsAfter = await backend.ListDrawingViewsAsync();
            Assert.Equal(viewsBefore.Count + 1, viewsAfter.Count);
            var auxViewInfo = viewsAfter[^1];
            Assert.True(auxViewInfo.LineCount + auxViewInfo.CircleCount + auxViewInfo.ArcCount > 0,
                "Expected auxiliary drawing view to contain projected 2D geometry.");

            // 2. Center Mark
            var cmRes = await backend.AddCenterMarkAsync(120, 120);
            Assert.True(cmRes.Success, cmRes.Message);
            Assert.Equal(1, (int)cmRes.Details!.GetType().GetProperty("CenterMarkCount")!.GetValue(cmRes.Details)!);

            // 3. Center Line
            var clRes = await backend.AddCenterLineAsync(95, 120, 145, 120);
            Assert.True(clRes.Success, clRes.Message);
            Assert.Equal(1, (int)clRes.Details!.GetType().GetProperty("CenterLineCount")!.GetValue(clRes.Details)!);

            // 4. General Drawing Table
            var tblRes = await backend.AddDraftTableAsync(new DraftTableRequest(
                ColumnHeaders: ["Rev", "Date", "Description"],
                Rows:
                [
                    ["A", "2026-12-17", "Initial release"],
                    ["B", "2026-12-18", "Added auxiliary view"]
                ],
                Title: "Revision History",
                OriginXMm: 40,
                OriginYMm: 260,
                ColumnWidthMm: 45));
            Assert.True(tblRes.Success, tblRes.Message);
            Assert.Equal(3, (int)tblRes.Details!.GetType().GetProperty("ColumnCount")!.GetValue(tblRes.Details)!);
            Assert.Equal(2, (int)tblRes.Details!.GetType().GetProperty("RowCount")!.GetValue(tblRes.Details)!);

            // 5. Export PDF and verify non-empty
            var pdfRes = await backend.ExportDrawingPdfAsync(pdfPath);
            Assert.True(pdfRes.FileSizeBytes > 5000, $"Expected PDF > 5000 bytes, got {pdfRes.FileSizeBytes}.");
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
            LiveTestCleanup.DeleteDirectoryBestEffort(tmpDir);
        }
    }
}
