using System.Reflection;
using CadMcp.Core.Models;
using CadMcp.Server.Tools;
using CadMcp.SolidEdge;
using ModelContextProtocol.Server;
using Xunit;

namespace CadMcp.Tests;

[Collection("SolidEdgeLive")]
public sealed class Tier3Tests
{
    // === Unit tests (always run) ===

    [Fact]
    public void ServerAssembly_ExposesAllExpectedTier3Tools()
    {
        var toolNames = typeof(AssemblyTools).Assembly
            .GetTypes()
            .Where(t => t.GetCustomAttribute<McpServerToolTypeAttribute>() is not null)
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
            .Select(m => m.GetCustomAttribute<McpServerToolAttribute>()?.Name)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .ToHashSet(StringComparer.Ordinal);

        string[] expectedTier3 =
        [
            // Assembly
            "cad_add_axial_mate", "cad_pattern_occurrence", "cad_auto_explode_assembly",
            "cad_manage_assembly_configuration", "cad_set_occurrence_grounded",
            // Surfaces & Faces
            "cad_create_revolved_surface", "cad_create_copy_surface",
            "cad_list_construction_surfaces", "cad_delete_faces",
            // Sheet Metal
            "cad_add_normal_cutout", "cad_add_sheet_metal_dimple", "cad_add_sheet_metal_louver",
            "cad_unbend_sheet_metal", "cad_rebend_sheet_metal",
            // Draft
            "cad_list_draft_sheets", "cad_manage_draft_sheet",
            "cad_add_detail_view", "cad_add_section_view"
        ];

        foreach (string name in expectedTier3)
            Assert.Contains(name, toolNames);

        Assert.True(toolNames.Count >= 118);
    }

    [Theory]
    [InlineData("Linear", OccurrencePatternMode.Linear)]
    [InlineData("circular", OccurrencePatternMode.Circular)]
    public void EnumParser_OccurrencePatternMode_Valid(string raw, OccurrencePatternMode expected)
    {
        Assert.Equal(expected, EnumParser.ParseStrict<OccurrencePatternMode>(raw, "mode"));
    }

    [Theory]
    [InlineData("List", AssemblyConfigAction.List)]
    [InlineData("add", AssemblyConfigAction.Add)]
    [InlineData("APPLY", AssemblyConfigAction.Apply)]
    public void EnumParser_AssemblyConfigAction_Valid(string raw, AssemblyConfigAction expected)
    {
        Assert.Equal(expected, EnumParser.ParseStrict<AssemblyConfigAction>(raw, "action"));
    }

    [Theory]
    [InlineData("Add", DraftSheetAction.Add)]
    [InlineData("activate", DraftSheetAction.Activate)]
    [InlineData("Rename", DraftSheetAction.Rename)]
    [InlineData("DELETE", DraftSheetAction.Delete)]
    public void EnumParser_DraftSheetAction_Valid(string raw, DraftSheetAction expected)
    {
        Assert.Equal(expected, EnumParser.ParseStrict<DraftSheetAction>(raw, "action"));
    }

    [Fact]
    public void EnumParser_Tier3_RejectsInvalidValues()
    {
        Assert.Throws<ArgumentException>(() => EnumParser.ParseStrict<OccurrencePatternMode>("Spiral", "mode"));
        Assert.Throws<ArgumentException>(() => EnumParser.ParseStrict<AssemblyConfigAction>("Delete", "action"));
        Assert.Throws<ArgumentException>(() => EnumParser.ParseStrict<DraftSheetAction>("Clone", "action"));
    }

    [Fact]
    public async Task SolidEdgeBackend_Tier3_RejectsInvalidBoundaryInputsBeforeCom()
    {
        await using var backend = LiveTestBackendFactory.Create();

        // Assembly guards
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddAxialMateAsync(new AxialMateRequest("", "occ2")));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddAxialMateAsync(new AxialMateRequest("occ1", "occ1")));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddAxialMateAsync(new AxialMateRequest("occ1", "occ2", Face1Index: -1)));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.PatternOccurrenceAsync(new OccurrencePatternRequest("")));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.PatternOccurrenceAsync(new OccurrencePatternRequest("occ1", OccurrencePatternMode.Linear, CountX: 1, CountY: 1)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.PatternOccurrenceAsync(new OccurrencePatternRequest("occ1", OccurrencePatternMode.Linear, CountX: 2, SpacingXMm: 0)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.PatternOccurrenceAsync(new OccurrencePatternRequest("occ1", OccurrencePatternMode.Circular, CircularCount: 1)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.PatternOccurrenceAsync(new OccurrencePatternRequest("occ1", OccurrencePatternMode.Circular, CircularCount: 4, RadiusMm: 0)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AutoExplodeAssemblyAsync(spreadDistanceMm: 0));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AutoExplodeAssemblyAsync(spreadDistanceMm: double.NaN));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.ManageAssemblyConfigurationAsync(AssemblyConfigAction.Add, null));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.ManageAssemblyConfigurationAsync(AssemblyConfigAction.Apply, " "));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.ManageAssemblyConfigurationAsync((AssemblyConfigAction)99));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.SetOccurrenceGroundedAsync("", true));

        // Surface guards
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.CreateCopySurfaceAsync(0));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.ThickenSurfaceAsync(0, 2.0));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.ThickenSurfaceAsync(1, 2.0, surfaceCollection: "UnknownCollection"));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.CreateRevolvedSurfaceAsync(
            [new Point2D(20, 0)], new Point2D(0, 0), new Point2D(0, 50)));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.CreateRevolvedSurfaceAsync(
            [new Point2D(20, 0), new Point2D(25, 40)], new Point2D(0, 0), new Point2D(0, 0)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.CreateRevolvedSurfaceAsync(
            [new Point2D(20, 0), new Point2D(25, 40)], new Point2D(0, 0), new Point2D(0, 50), angleDeg: 0));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.CreateRevolvedSurfaceAsync(
            [new Point2D(20, 0), new Point2D(25, 40)], new Point2D(0, 0), new Point2D(0, 50), angleDeg: 400));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.CreateRevolvedSurfaceAsync(
            [new Point2D(20, 0), new Point2D(25, 40)], new Point2D(0, 0), new Point2D(0, 50), closedProfile: false, wantEndCaps: true));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.DeleteFacesAsync(""));

        // Sheet Metal guards
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddSheetMetalNormalCutoutAsync(
            new SheetMetalNormalCutoutRequest("Circle", DiameterMm: -5)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddSheetMetalNormalCutoutAsync(
            new SheetMetalNormalCutoutRequest("Circle", DiameterMm: 10, CutDepthMm: 0)));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddSheetMetalNormalCutoutAsync(
            new SheetMetalNormalCutoutRequest("Polygon", PolygonPointsMm: [new Point2D(0, 0), new Point2D(0, 0), new Point2D(10, 10)])));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddSheetMetalDimpleAsync(
            new SheetMetalDimpleRequest("Circle", DepthMm: 0, DiameterMm: 10)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddSheetMetalDimpleAsync(
            new SheetMetalDimpleRequest("Circle", DepthMm: 4, DiameterMm: 10, PunchRadiusMm: 0)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddSheetMetalDimpleAsync(
            new SheetMetalDimpleRequest("Circle", DepthMm: 4, DiameterMm: 10, TaperAngleDeg: 90)));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddSheetMetalLouverAsync(
            new SheetMetalLouverRequest(new Point2D(5, 5), new Point2D(5, 5), DepthMm: 8, HeightMm: 3)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddSheetMetalLouverAsync(
            new SheetMetalLouverRequest(new Point2D(0, 0), new Point2D(20, 0), DepthMm: 0, HeightMm: 3)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddSheetMetalLouverAsync(
            new SheetMetalLouverRequest(new Point2D(0, 0), new Point2D(20, 0), DepthMm: 8, HeightMm: 3, DieRadiusMm: 0)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.UnbendSheetMetalAsync(referenceFaceIndex: 0));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.UnbendSheetMetalAsync(referenceFaceIndex: 2, bendFaceIndex: 2));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.RebendSheetMetalAsync(unbentFaceIndex: 0));

        // Draft guards
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.ManageDraftSheetAsync((DraftSheetAction)99));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.ManageDraftSheetAsync(DraftSheetAction.Activate, null));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.ManageDraftSheetAsync(DraftSheetAction.Rename, "1", null));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.ManageDraftSheetAsync(DraftSheetAction.Delete, ""));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddDetailViewAsync(
            new DetailViewRequest(0, 100, 100, 15, 2.0, 200, 100)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddDetailViewAsync(
            new DetailViewRequest(1, 100, 100, 0, 2.0, 200, 100)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddDetailViewAsync(
            new DetailViewRequest(1, 100, 100, 15, double.NaN, 200, 100)));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddSectionViewAsync(
            new SectionViewRequest(1, 100, 100, 100, 100, 200, 100)));
    }

    [Fact]
    public async Task Tier3Tools_ValidateEnumsAndDeserializeInputs()
    {
        var mock = new CadMcp.Tests.ModelLibrary.RecordingCadBackend();
        await mock.CreateNewAssemblyAsync();
        var assyTools = new AssemblyTools(mock);
        await Assert.ThrowsAsync<ArgumentException>(() => assyTools.PatternOccurrenceAsync("occ1", mode: "Spiral"));
        await Assert.ThrowsAsync<ArgumentException>(() => assyTools.ManageAssemblyConfigurationAsync(action: "Purge"));
        string axialJson = await assyTools.AddAxialMateAsync("occ1", "occ2");
        Assert.Contains("AxialMate", axialJson);

        var surfTools = new SurfaceTools(mock);
        string revJson = await surfTools.CreateRevolvedSurfaceAsync("[{\"X\":20,\"Y\":0},{\"X\":25,\"Y\":40}]", 0, 0, 0, 50, 180);
        Assert.Contains("RevolvedSurface", revJson);

        var smTools = new SheetMetalTools(mock);
        string cutJson = await smTools.AddNormalCutoutAsync("Circle", diameterMm: 10);
        Assert.Contains("NormalCutout", cutJson);

        var dftTools = new DraftTools(mock);
        await Assert.ThrowsAsync<ArgumentException>(() => dftTools.ManageDraftSheetAsync(action: "Clone"));
        string detJson = await dftTools.AddDetailViewAsync(1, 100, 100, 15, 2.0, 250, 150);
        Assert.Contains("DetailView", detJson);
    }

    // === Live Solid Edge 2026 Integration Tests ===

    [Fact]
    public async Task LiveSolidEdge_Tier3_AssemblyAxialMatePatternExplodeAndConfigurations()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("SOLIDEDGE_LIVE_TESTS"), "1", StringComparison.Ordinal))
            return;

        string tmpDir = Path.Combine(Path.GetTempPath(), $"se_tier3_assy_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);
        await using var backend = LiveTestBackendFactory.Create();
        try
        {
            await backend.ConnectAsync(launchIfNotRunning: true, visible: true);

            // Create pin part (R=10mm, H=30mm)
            string pinPath = Path.Combine(tmpDir, "pin.par");
            await backend.CreateNewPartAsync();
            await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(20.0, 30.0));
            await backend.SaveDocumentAsync(pinPath);
            await backend.CloseDocumentAsync(saveChanges: false);

            // Create assembly and place two offset pins
            await backend.CreateNewAssemblyAsync();
            var occ1 = await backend.AddAssemblyOccurrenceAsync(pinPath, 0, 0, 0);
            var occ2 = await backend.AddAssemblyOccurrenceAsync(pinPath, 50, 40, 20);

            // Axial mate with auto-detected cylindrical faces + auto-ungrounding of occ2
            var axialRes = await backend.AddAxialMateAsync(new AxialMateRequest(occ1.Name, occ2.Name));
            Assert.True(axialRes.Success);

            var occ2After = await backend.GetOccurrenceTransformAsync(occ2.Name);
            Assert.InRange(Math.Abs(occ2After.OriginMm.X), 0, 0.05);
            Assert.InRange(Math.Abs(occ2After.OriginMm.Y), 0, 0.05);

            // Ground / unground toggle with observable ground-removal check
            var groundRes = await backend.SetOccurrenceGroundedAsync(occ2.Name, true);
            Assert.True(groundRes.Success);
            var ungroundRes = await backend.SetOccurrenceGroundedAsync(occ2.Name, false);
            Assert.True(ungroundRes.Success);
            Assert.Contains("removed 1", ungroundRes.Message, StringComparison.OrdinalIgnoreCase);

            // Linear 2x2 occurrence pattern from occ1 (+3 new instances -> 5 total)
            var linPat = await backend.PatternOccurrenceAsync(new OccurrencePatternRequest(
                occ1.Name, OccurrencePatternMode.Linear, CountX: 2, SpacingXMm: 40, CountY: 2, SpacingYMm: 40));
            Assert.True(linPat.Success);
            var occsAfterLin = await backend.ListAssemblyOccurrencesAsync();
            Assert.Equal(5, occsAfterLin.Count);

            // Circular bolt-circle pattern from occ2 (3 instances at R=60mm, StartAngle=30 deg -> +2 new -> 7 total)
            var circPat = await backend.PatternOccurrenceAsync(new OccurrencePatternRequest(
                occ2.Name, OccurrencePatternMode.Circular, CircularCount: 3, CenterXMm: 100, CenterYMm: 0, RadiusMm: 60, StartAngleDeg: 30));
            Assert.True(circPat.Success);
            var occsAfterCirc = await backend.ListAssemblyOccurrencesAsync();
            Assert.Equal(7, occsAfterCirc.Count);

            // Save assembly, add Collapsed config, AutoExplode, add Exploded config, apply Collapsed
            string assyPath = Path.Combine(tmpDir, "tier3_assy.asm");
            await backend.SaveDocumentAsync(assyPath);

            var cfgCollapsed = await backend.ManageAssemblyConfigurationAsync(AssemblyConfigAction.Add, "Collapsed");
            Assert.Contains("Collapsed", cfgCollapsed.Configurations);

            var explodeRes = await backend.AutoExplodeAssemblyAsync(spreadDistanceMm: 50.0, byIndividualPart: true);
            Assert.True(explodeRes.Success);
            Assert.Contains("displaced", explodeRes.Message, StringComparison.OrdinalIgnoreCase);

            var cfgExploded = await backend.ManageAssemblyConfigurationAsync(AssemblyConfigAction.Add, "Exploded");
            Assert.Contains("Exploded", cfgExploded.Configurations);

            var applied = await backend.ManageAssemblyConfigurationAsync(AssemblyConfigAction.Apply, "Collapsed");
            Assert.Equal("Collapsed", applied.ActiveConfiguration);
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
            LiveTestCleanup.DeleteDirectoryBestEffort(tmpDir);
        }
    }

    [Fact]
    public async Task LiveSolidEdge_Tier3_RevolvedCopySurfacesListAndDeleteFaces()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("SOLIDEDGE_LIVE_TESTS"), "1", StringComparison.Ordinal))
            return;

        await using var backend = LiveTestBackendFactory.Create();
        try
        {
            await backend.ConnectAsync(launchIfNotRunning: true, visible: true);
            await backend.CreateNewPartAsync();

            // 1. Revolved construction surface (180 deg tapered cone)
            var revRes = await backend.CreateRevolvedSurfaceAsync(
                [new Point2D(20, 0), new Point2D(28, 40)],
                new Point2D(0, 0), new Point2D(0, 50),
                angleDeg: 180.0,
                plane: PlaneReference.FrontXZ);
            Assert.True(revRes.Success);

            var surfs = await backend.ListConstructionSurfacesAsync();
            Assert.Contains(surfs, s => s.Collection == "RevolvedSurfaces" && s.FaceCount >= 1);

            // 2. Create base solid box, create zero-offset copy surface, and thicken revolved surface
            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(20, 20, 15));
            double volBefore = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
            Assert.True(volBefore > 5000);

            var boxFaces = await backend.QueryFacesAsync("Planar");
            Assert.NotEmpty(boxFaces);
            var copyRes = await backend.CreateCopySurfaceAsync(boxFaces[0].Index);
            Assert.True(copyRes.Success);
            var surfsAfterCopy = await backend.ListConstructionSurfacesAsync();
            Assert.Contains(surfsAfterCopy, s => s.Collection == "OffsetSurfaces" && s.FaceCount >= 1);
            var revSurfInfo = surfsAfterCopy.First(s => s.Collection == "RevolvedSurfaces");

            var thickRev = await backend.ThickenSurfaceAsync(revSurfInfo.Index, 2.0, ExtrudeDirection.Positive, surfaceCollection: "Revolved");
            Assert.True(thickRev.Success);
            double volAfterThicken = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
            Assert.True(volAfterThicken > volBefore, $"Expected thickening revolved surface to increase solid volume ({volBefore} -> {volAfterThicken}).");

            // 3. Delete a hole feature's faces on a fresh solid body (healed -> restores full solid box volume & 6 faces)
            await backend.CloseDocumentAsync(saveChanges: false, forceDiscard: true);
            await backend.CreateNewPartAsync();
            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(30, 30, 20));
            var holeRes = await backend.CreateHoleAsync(new HoleRequest(0, 0, 8, 20, ThroughAll: true));
            Assert.True(holeRes.Success);
            var facesWithHole = await backend.QueryFacesAsync();
            Assert.Equal(7, facesWithHole.Count);

            var delRes = await backend.DeleteFacesAsync(holeRes.FeatureName!, heal: true);
            Assert.True(delRes.Success);
            var facesAfterHeal = await backend.QueryFacesAsync();
            Assert.Equal(6, facesAfterHeal.Count);
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
        }
    }

    [Fact]
    public async Task LiveSolidEdge_Tier3_SheetMetalNormalCutoutDimpleLouverUnbendRebend()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("SOLIDEDGE_LIVE_TESTS"), "1", StringComparison.Ordinal))
            return;

        await using var backend = LiveTestBackendFactory.Create();
        try
        {
            await backend.ConnectAsync(launchIfNotRunning: true, visible: true);
            await backend.CreateNewSheetMetalAsync(thicknessMm: 1.5, bendRadiusMm: 1.5, kFactor: 0.33);
            await backend.AddSheetMetalTabAsync(120, 80, 1.5);

            double volBase = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
            Assert.True(volBase > 14000);

            // 1. Normal cutout (Ø16 mm through-all) -> reduces volume
            var cutRes = await backend.AddSheetMetalNormalCutoutAsync(new SheetMetalNormalCutoutRequest(
                "Circle", CenterXMm: -35, CenterYMm: 0, DiameterMm: 16));
            Assert.True(cutRes.Success);
            double volAfterCut = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
            Assert.True(volAfterCut < volBase - 200, $"Expected NormalCutout to remove material ({volBase} -> {volAfterCut}).");

            // 2. Dimple (Ø16 mm, depth 4 mm) -> increases Z span
            var dimRes = await backend.AddSheetMetalDimpleAsync(new SheetMetalDimpleRequest(
                "Circle", DepthMm: 4.0, CenterXMm: 0, CenterYMm: 0, DiameterMm: 16));
            Assert.True(dimRes.Success);
            var bbDimple = await backend.GetBoundingBoxAsync();
            Assert.True(bbDimple.SizeZMm > 3.5, $"Expected dimple to increase Z height (got {bbDimple.SizeZMm} mm).");

            // 3. Louver (20 mm line, 8 mm depth, 3 mm height) -> verify face count increases
            int facesBeforeLouver = (await backend.QueryFacesAsync()).Count;
            var louvRes = await backend.AddSheetMetalLouverAsync(new SheetMetalLouverRequest(
                new Point2D(25, -10), new Point2D(45, -10), DepthMm: 8.0, HeightMm: 3.0));
            Assert.True(louvRes.Success);
            int facesAfterLouver = (await backend.QueryFacesAsync()).Count;
            Assert.True(facesAfterLouver > facesBeforeLouver, $"Expected louver to add formed faces ({facesBeforeLouver} -> {facesAfterLouver}).");

            // 4. Fresh bent sheet metal part for clean Unbend -> Rebend verification
            await backend.CloseDocumentAsync(saveChanges: false, forceDiscard: true);
            await backend.CreateNewSheetMetalAsync(thicknessMm: 1.5, bendRadiusMm: 1.5, kFactor: 0.33);
            await backend.AddSheetMetalTabAsync(120, 80, 1.5);

            var edges = await backend.QueryEdgesAsync("Line", minLengthMm: 115, maxLengthMm: 125);
            Assert.NotEmpty(edges);
            var flRes = await backend.AddSheetMetalFlangeAsync(new SheetMetalFlangeRequest(edges[0].Index, 25.0, 90.0, 1.5));
            Assert.True(flRes.Success);

            var bbBent = await backend.GetBoundingBoxAsync();
            double bentZ = bbBent.SizeZMm;
            Assert.True(bentZ > 20.0, $"Expected bent flange height > 20 mm (got {bentZ} mm).");

            // Unbend -> Z height flattens back to ~1.5 mm
            var unbendRes = await backend.UnbendSheetMetalAsync();
            Assert.True(unbendRes.Success);
            var bbFlat = await backend.GetBoundingBoxAsync();
            Assert.True(bbFlat.SizeZMm < 5.0, $"Expected unbent sheet metal Z height < 5 mm (got {bbFlat.SizeZMm} mm).");

            // Rebend -> Z height returns to > 20 mm
            var rebendRes = await backend.RebendSheetMetalAsync();
            Assert.True(rebendRes.Success);
            var bbRebent = await backend.GetBoundingBoxAsync();
            Assert.True(bbRebent.SizeZMm > 20.0, $"Expected rebent sheet metal Z height > 20 mm (got {bbRebent.SizeZMm} mm).");
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
        }
    }

    [Fact]
    public async Task LiveSolidEdge_Tier3_DraftMultiSheetDetailAndSectionViews()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("SOLIDEDGE_LIVE_TESTS"), "1", StringComparison.Ordinal))
            return;

        string tmpDir = Path.Combine(Path.GetTempPath(), $"se_tier3_dft_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);
        await using var backend = LiveTestBackendFactory.Create();
        try
        {
            await backend.ConnectAsync(launchIfNotRunning: true, visible: true);

            // Create part with hole
            string partPath = Path.Combine(tmpDir, "plate.par");
            await backend.CreateNewPartAsync();
            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(60, 40, 15));
            await backend.CreateHoleAsync(new HoleRequest(0, 0, 12, 15, ThroughAll: true));
            await backend.SaveDocumentAsync(partPath);
            await backend.CloseDocumentAsync(saveChanges: false);

            // Create Draft & test multi-sheet management
            await backend.CreateNewDraftAsync();
            var initialSheets = await backend.ListDraftSheetsAsync();
            Assert.Single(initialSheets);

            var addSheet = await backend.ManageDraftSheetAsync(DraftSheetAction.Add, "DetailSheet");
            Assert.True(addSheet.Success);
            // Also test auto-named sheet (sheetNameOrIndex: null) to verify ComInterop.Invoke Type.Missing marshaling
            var addAutoSheet = await backend.ManageDraftSheetAsync(DraftSheetAction.Add, null);
            Assert.True(addAutoSheet.Success);
            Assert.False(string.IsNullOrWhiteSpace(addAutoSheet.FeatureName));
            var afterAdd = await backend.ListDraftSheetsAsync();
            Assert.Equal(3, afterAdd.Count);
            Assert.Contains(afterAdd, s => s.Name == "DetailSheet");

            var delAuto = await backend.ManageDraftSheetAsync(DraftSheetAction.Delete, addAutoSheet.FeatureName!);
            Assert.True(delAuto.Success);

            var renSheet = await backend.ManageDraftSheetAsync(DraftSheetAction.Rename, "DetailSheet", "SheetTwo");
            Assert.True(renSheet.Success);
            var actSheet1 = await backend.ManageDraftSheetAsync(DraftSheetAction.Activate, "1");
            Assert.True(actSheet1.Success);

            // Place standard drawing views on Sheet 1
            await backend.AddDrawingViewsAsync(new DrawingViewsRequest(partPath, Scale: 1.0, IncludeIsometric: false));
            var viewsBefore = await backend.ListDrawingViewsAsync();
            Assert.Equal(3, viewsBefore.Count);

            // Add 2:1 Detail View centered on Top view (View 2) around the Ø12 mm center hole
            var v1 = viewsBefore[0];
            var v2 = viewsBefore[1];
            var detRes = await backend.AddDetailViewAsync(new DetailViewRequest(
                v2.Index, v2.OriginXMm, v2.OriginYMm, RadiusMm: 25.0, Scale: 2.0, TargetXMm: 320.0, TargetYMm: 220.0));
            Assert.True(detRes.Success);
            var viewsAfterDet = await backend.ListDrawingViewsAsync();
            Assert.Equal(4, viewsAfterDet.Count);
            Assert.Equal(2.0, viewsAfterDet[3].ScaleFactor, precision: 2);
            Assert.InRange(viewsAfterDet[3].OriginXMm, 319.0, 321.0);
            Assert.InRange(viewsAfterDet[3].OriginYMm, 219.0, 221.0);

            // Add Section View cutting horizontally across View 1 (orthographically aligned in X with parent View 1)
            var secRes = await backend.AddSectionViewAsync(new SectionViewRequest(
                v1.Index, v1.OriginXMm - 40, v1.OriginYMm, v1.OriginXMm + 40, v1.OriginYMm, TargetXMm: v1.OriginXMm, TargetYMm: 50.0));
            Assert.True(secRes.Success);
            var viewsAfterSec = await backend.ListDrawingViewsAsync();
            Assert.Equal(5, viewsAfterSec.Count);
            Assert.InRange(viewsAfterSec[4].OriginXMm, v1.OriginXMm - 1.0, v1.OriginXMm + 1.0);
            Assert.InRange(viewsAfterSec[4].OriginYMm, 49.0, 51.0);

            // Delete second sheet
            var delSheet = await backend.ManageDraftSheetAsync(DraftSheetAction.Delete, "SheetTwo");
            Assert.True(delSheet.Success);
            var finalSheets = await backend.ListDraftSheetsAsync();
            Assert.Single(finalSheets);
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
            LiveTestCleanup.DeleteDirectoryBestEffort(tmpDir);
        }
    }
}
