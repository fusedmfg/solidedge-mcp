using System.Reflection;
using CadMcp.Core.Models;
using CadMcp.Server.Tools;
using CadMcp.SolidEdge;
using ModelContextProtocol.Server;
using Xunit;

namespace CadMcp.Tests;

[Collection("SolidEdgeLive")]
public sealed class Tier5Tests
{
    // === Unit tests (always run) ===

    [Fact]
    public void ServerAssembly_ExposesAllExpectedTier5Tools()
    {
        var toolNames = typeof(SurfaceTools).Assembly
            .GetTypes()
            .Where(t => t.GetCustomAttribute<McpServerToolTypeAttribute>() is not null)
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
            .Select(m => m.GetCustomAttribute<McpServerToolAttribute>()?.Name)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .ToHashSet(StringComparer.Ordinal);

        string[] expectedTier5 =
        [
            // Surfacing
            "cad_create_ruled_surface", "cad_create_bounded_surface",
            "cad_create_blue_surf", "cad_create_mid_surface",
            // Draft
            "cad_add_broken_out_section", "cad_add_feature_control_frame",
            "cad_add_datum_frame", "cad_add_surface_finish_symbol",
            // Assembly
            "cad_set_subassembly_adjustable", "cad_create_assembly_family",
            "cad_manage_assembly_family_member"
        ];

        foreach (string name in expectedTier5)
            Assert.Contains(name, toolNames);

        Assert.True(toolNames.Count >= 140);
    }

    [Theory]
    [InlineData("Natural", RuledSurfaceType.Natural)]
    [InlineData("tangentcontinuous", RuledSurfaceType.TangentContinuous)]
    [InlineData("NormalToPlane", RuledSurfaceType.NormalToPlane)]
    [InlineData("taperedtoplane", RuledSurfaceType.TaperedToPlane)]
    public void EnumParser_RuledSurfaceType_Valid(string raw, RuledSurfaceType expected)
    {
        Assert.Equal(expected, EnumParser.ParseStrict<RuledSurfaceType>(raw, "ruledType"));
    }

    [Theory]
    [InlineData("Basic", SurfaceFinishType.Basic)]
    [InlineData("machined", SurfaceFinishType.Machined)]
    [InlineData("NoMaterialRemoval", SurfaceFinishType.NoMaterialRemoval)]
    public void EnumParser_SurfaceFinishType_Valid(string raw, SurfaceFinishType expected)
    {
        Assert.Equal(expected, EnumParser.ParseStrict<SurfaceFinishType>(raw, "symbolType"));
    }

    [Theory]
    [InlineData("None", SurfaceLayType.None)]
    [InlineData("Perpendicular", SurfaceLayType.Perpendicular)]
    [InlineData("parallel", SurfaceLayType.Parallel)]
    [InlineData("Crossed", SurfaceLayType.Crossed)]
    [InlineData("Circular", SurfaceLayType.Circular)]
    [InlineData("Radial", SurfaceLayType.Radial)]
    [InlineData("Particulate", SurfaceLayType.Particulate)]
    [InlineData("Multi", SurfaceLayType.Multi)]
    public void EnumParser_SurfaceLayType_Valid(string raw, SurfaceLayType expected)
    {
        Assert.Equal(expected, EnumParser.ParseStrict<SurfaceLayType>(raw, "laySymbol"));
    }

    [Theory]
    [InlineData("List", AssemblyFamilyMemberAction.List)]
    [InlineData("add", AssemblyFamilyMemberAction.Add)]
    [InlineData("Activate", AssemblyFamilyMemberAction.Activate)]
    [InlineData("rename", AssemblyFamilyMemberAction.Rename)]
    [InlineData("DELETE", AssemblyFamilyMemberAction.Delete)]
    public void EnumParser_AssemblyFamilyMemberAction_Valid(string raw, AssemblyFamilyMemberAction expected)
    {
        Assert.Equal(expected, EnumParser.ParseStrict<AssemblyFamilyMemberAction>(raw, "action"));
    }

    [Fact]
    public void EnumParser_Tier5_RejectsInvalidValues()
    {
        Assert.Throws<ArgumentException>(() => EnumParser.ParseStrict<RuledSurfaceType>("Swept", "ruledType"));
        Assert.Throws<ArgumentException>(() => EnumParser.ParseStrict<SurfaceFinishType>("Polished", "symbolType"));
        Assert.Throws<ArgumentException>(() => EnumParser.ParseStrict<SurfaceLayType>("Diagonal", "laySymbol"));
        Assert.Throws<ArgumentException>(() => EnumParser.ParseStrict<AssemblyFamilyMemberAction>("Clone", "action"));
    }

    [Fact]
    public async Task SolidEdgeBackend_Tier5_RejectsInvalidBoundaryInputsBeforeCom()
    {
        await using var backend = LiveTestBackendFactory.Create();

        // Surfacing guards
        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.CreateRuledSurfaceAsync(null!));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.CreateRuledSurfaceAsync(new RuledSurfaceRequest([], 10)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.CreateRuledSurfaceAsync(new RuledSurfaceRequest([0], 10)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.CreateRuledSurfaceAsync(new RuledSurfaceRequest([1], 0)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.CreateRuledSurfaceAsync(new RuledSurfaceRequest([1], 10, AngleDeg: 90)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.CreateRuledSurfaceAsync(new RuledSurfaceRequest([1], 10, PlaneOffsetMm: double.NaN)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.CreateRuledSurfaceAsync(new RuledSurfaceRequest([1], 10, RuledType: (RuledSurfaceType)99)));

        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.CreateBoundedSurfaceAsync(null!));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.CreateBoundedSurfaceAsync(new BoundedSurfaceRequest([])));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.CreateBoundedSurfaceAsync(new BoundedSurfaceRequest([0, 1])));

        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.CreateBlueSurfAsync(null!));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.CreateBlueSurfAsync(
            new BlueSurfRequest([new LoftSection(0, "Circle", DiameterMm: 20)])));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.CreateBlueSurfAsync(
            new BlueSurfRequest([
                new LoftSection(0, "Circle", DiameterMm: 20),
                new LoftSection(20, "Circle", DiameterMm: 10)
            ], Periodic: true)));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.CreateBlueSurfAsync(
            new BlueSurfRequest([
                new LoftSection(10, "Circle", DiameterMm: 20),
                new LoftSection(25, "Circle", DiameterMm: 15),
                new LoftSection(10, "Circle", DiameterMm: 10)
            ])));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.CreateBlueSurfAsync(
            new BlueSurfRequest([
                null!,
                new LoftSection(20, "Circle", DiameterMm: 10)
            ])));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.CreateBlueSurfAsync(
            new BlueSurfRequest([
                new LoftSection(0, "Polygon", PolygonPointsMm: [new Point2D(0, 0), null!, new Point2D(10, 10)]),
                new LoftSection(20, "Circle", DiameterMm: 10)
            ])));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.CreateBlueSurfAsync(
            new BlueSurfRequest([
                new LoftSection(0, "Circle", DiameterMm: -5),
                new LoftSection(20, "Circle", DiameterMm: 10)
            ])));

        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.CreateMidSurfaceAsync(null!));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.CreateMidSurfaceAsync(new MidSurfaceRequest(OffsetMm: double.NaN)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.CreateMidSurfaceAsync(new MidSurfaceRequest(ReferenceLayer: -1)));

        // Draft guards
        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.AddBrokenOutSectionAsync(null!));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddBrokenOutSectionAsync(
            new BrokenOutSectionRequest(0, [new Point2D(0, 0), new Point2D(10, 0), new Point2D(5, 10)], 5)));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddBrokenOutSectionAsync(
            new BrokenOutSectionRequest(1, [new Point2D(0, 0), new Point2D(10, 0)], 5)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddBrokenOutSectionAsync(
            new BrokenOutSectionRequest(1, [new Point2D(0, 0), new Point2D(10, 0), new Point2D(5, 10)], 0)));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddBrokenOutSectionAsync(
            new BrokenOutSectionRequest(1, [new Point2D(0, 0), new Point2D(0, 0), new Point2D(5, 10)], 5)));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddBrokenOutSectionAsync(
            new BrokenOutSectionRequest(1, [new Point2D(0, 0), null!, new Point2D(5, 10)], 5)));

        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.AddFeatureControlFrameAsync(null!));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddFeatureControlFrameAsync(new FeatureControlFrameRequest("  ", 10, 10)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddFeatureControlFrameAsync(new FeatureControlFrameRequest("%PL|0.05|A", double.NaN, 10)));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddFeatureControlFrameAsync(new FeatureControlFrameRequest("%PL|0.05|A", 10, 10, LeaderTargetXMm: 5)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddFeatureControlFrameAsync(new FeatureControlFrameRequest("%PL|0.05|A", 10, 10, LeaderTargetXMm: double.PositiveInfinity, LeaderTargetYMm: 5)));

        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.AddDatumFrameAsync(null!));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddDatumFrameAsync(new DatumFrameRequest("", 10, 10)));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddDatumFrameAsync(new DatumFrameRequest("A", 10, 10, LeaderTargetYMm: 5)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddDatumFrameAsync(new DatumFrameRequest("A", 10, 10, LeaderTargetXMm: 5, LeaderTargetYMm: double.NaN)));

        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.AddSurfaceFinishSymbolAsync(null!));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddSurfaceFinishSymbolAsync(new SurfaceFinishSymbolRequest(" ", 10, 10)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddSurfaceFinishSymbolAsync(new SurfaceFinishSymbolRequest("Ra 1.6", 10, 10, SymbolType: (SurfaceFinishType)99)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddSurfaceFinishSymbolAsync(new SurfaceFinishSymbolRequest("Ra 1.6", 10, 10, LaySymbol: (SurfaceLayType)99)));

        // Assembly guards
        await Assert.ThrowsAsync<ArgumentException>(() => backend.SetSubassemblyAdjustableAsync("", true));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.CreateAssemblyFamilyAsync("", "B"));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.CreateAssemblyFamilyAsync("A", " "));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.CreateAssemblyFamilyAsync("ConfigA", "configa"));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.ManageAssemblyFamilyMemberAsync((AssemblyFamilyMemberAction)99));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.ManageAssemblyFamilyMemberAsync(AssemblyFamilyMemberAction.Add, ""));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.ManageAssemblyFamilyMemberAsync(AssemblyFamilyMemberAction.Rename, "A", ""));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.ManageAssemblyFamilyMemberAsync(AssemblyFamilyMemberAction.Rename, "ConfigA", "configa"));
    }

    // === Live Solid Edge 2026 integration tests (gated by SOLIDEDGE_LIVE_TESTS=1) ===

    [Fact]
    public async Task LiveSolidEdge_Tier5_AdvancedSurfacing_RuledBoundedBlueSurfAndMidSurface()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("SOLIDEDGE_LIVE_TESTS"), "1", StringComparison.Ordinal))
            return;

        await using var backend = LiveTestBackendFactory.Create();
        await backend.ConnectAsync(launchIfNotRunning: true, visible: true);
        try
        {
            // Part 1: RuledSurface and BoundedSurface on a solid plate
            await backend.CreateNewPartAsync();
            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(50, 30, 4));

            var edges = await backend.QueryEdgesAsync();
            Assert.True(edges.Count >= 12);

            // Pick top edges (Z == 4 mm)
            var topEdges = edges
                .Where(e => Math.Abs(e.MidpointMm.Z - 4.0) < 0.1)
                .ToList();
            Assert.Equal(4, topEdges.Count);

            var ruledNat = await backend.CreateRuledSurfaceAsync(new RuledSurfaceRequest(
                [topEdges[0].Index], LengthMm: 15.0, RuledType: RuledSurfaceType.Natural));
            Assert.True(ruledNat.Success);

            var ruledTan = await backend.CreateRuledSurfaceAsync(new RuledSurfaceRequest(
                [topEdges[1].Index], LengthMm: 12.0, RuledType: RuledSurfaceType.TangentContinuous));
            Assert.True(ruledTan.Success);

            // Bounded surface across all 4 top edges
            var bounded = await backend.CreateBoundedSurfaceAsync(new BoundedSurfaceRequest(
                topEdges.Select(e => e.Index).ToList()));
            Assert.True(bounded.Success);

            var surfaces = await backend.ListConstructionSurfacesAsync();
            var ruledList = surfaces.Where(s => s.Collection == "RuledSurfaces").ToList();
            Assert.Equal(2, ruledList.Count);
            Assert.All(ruledList, r => Assert.True(r.FaceCount >= 1, $"Expected RuledSurface '{r.Name}' to have >= 1 face."));
            var boundedItem = Assert.Single(surfaces, s => s.Collection == "SurfaceByBoundaries");
            Assert.True(boundedItem.FaceCount >= 1, $"Expected BoundedSurface to have >= 1 face, got {boundedItem.FaceCount}.");

            await backend.CloseDocumentAsync(saveChanges: false, forceDiscard: true);

            // Part 2: MidSurface extraction on a Sheet Metal (.psm) tab
            await backend.CreateNewSheetMetalAsync(thicknessMm: 2.0, bendRadiusMm: 2.0, kFactor: 0.33);
            await backend.AddSheetMetalTabAsync(60, 40, thicknessMm: 2.0);
            var midRes = await backend.CreateMidSurfaceAsync(new MidSurfaceRequest(OffsetMm: 0.0, ReferenceLayer: 0));
            Assert.True(midRes.Success);
            Assert.False(string.IsNullOrWhiteSpace(midRes.FeatureName));
            var smSurfaces = await backend.ListConstructionSurfacesAsync();
            var midItem = Assert.Single(smSurfaces, s => s.Collection == "MidSurfaces");
            Assert.True(midItem.FaceCount >= 1, $"Expected MidSurface to have >= 1 face, got {midItem.FaceCount}.");
            await backend.CloseDocumentAsync(saveChanges: false, forceDiscard: true);

            // Part 3: BlueSurf multi-section smooth surface (Circle + Rectangle/Polygon)
            await backend.CreateNewPartAsync();
            var blueRes = await backend.CreateBlueSurfAsync(new BlueSurfRequest(
                [
                    new LoftSection(0, "Circle", DiameterMm: 40),
                    new LoftSection(25, "Circle", DiameterMm: 26),
                    new LoftSection(50, "Circle", DiameterMm: 16)
                ],
                BasePlane: PlaneReference.TopXY,
                WantEndCaps: false));
            Assert.True(blueRes.Success);
            Assert.False(string.IsNullOrWhiteSpace(blueRes.FeatureName));

            var blueCappedRes = await backend.CreateBlueSurfAsync(new BlueSurfRequest(
                [
                    new LoftSection(0, "Circle", CenterXMm: 80, CenterYMm: 0, DiameterMm: 30),
                    new LoftSection(30, "Circle", CenterXMm: 80, CenterYMm: 0, DiameterMm: 20)
                ],
                BasePlane: PlaneReference.TopXY,
                WantEndCaps: true));
            Assert.True(blueCappedRes.Success);

            var blueSurfaces = await backend.ListConstructionSurfacesAsync();
            var blueItems = blueSurfaces.Where(s => s.Collection == "BlueSurfs").ToList();
            Assert.Equal(2, blueItems.Count);
            Assert.All(blueItems, b => Assert.True(b.FaceCount >= 1, $"Expected BlueSurf '{b.Name}' to have >= 1 face."));
            Assert.True(blueItems[1].FaceCount >= 3, $"Expected capped BlueSurf to have >= 3 faces (side + 2 caps), got {blueItems[1].FaceCount}.");

            await backend.CloseDocumentAsync(saveChanges: false, forceDiscard: true);
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
        }
    }

    [Fact]
    public async Task LiveSolidEdge_Tier5_Draft_BrokenOutSectionAndGdtAnnotations()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("SOLIDEDGE_LIVE_TESTS"), "1", StringComparison.Ordinal))
            return;

        string tmpDir = Path.Combine(Path.GetTempPath(), $"se_tier5_draft_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);

        await using var backend = LiveTestBackendFactory.Create();
        await backend.ConnectAsync(launchIfNotRunning: true, visible: true);
        try
        {
            string partPath = Path.Combine(tmpDir, "gdt_part.par");
            await backend.CreateNewPartAsync();
            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(40, 40, 30));
            await backend.SaveDocumentAsync(partPath);
            await backend.CloseDocumentAsync(saveChanges: false);

            await backend.CreateNewDraftAsync();
            await backend.AddDrawingViewsAsync(new DrawingViewsRequest(partPath, Scale: 1.0, IncludeIsometric: false));

            var views = await backend.ListDrawingViewsAsync();
            Assert.True(views.Count >= 1);
            var frontView = views[0];

            // Broken-out section around front view center
            double cx = frontView.OriginXMm;
            double cy = frontView.OriginYMm;
            var bos = await backend.AddBrokenOutSectionAsync(new BrokenOutSectionRequest(
                frontView.Index,
                [
                    new Point2D(cx - 10, cy - 10),
                    new Point2D(cx + 10, cy - 10),
                    new Point2D(cx + 10, cy + 10),
                    new Point2D(cx - 10, cy + 10)
                ],
                DepthMm: 10.0));
            Assert.True(bos.Success);

            // GD&T Feature Control Frame (with SecondaryFrame + Leader)
            var fcf = await backend.AddFeatureControlFrameAsync(new FeatureControlFrameRequest(
                "%PL|0.05|A|B",
                OriginXMm: cx + 50, OriginYMm: cy + 30,
                SecondaryFrame: "%FL|0.02",
                LeaderTargetXMm: cx + 18, LeaderTargetYMm: cy + 10));
            Assert.True(fcf.Success);

            // GD&T Datum Frame
            var df = await backend.AddDatumFrameAsync(new DatumFrameRequest(
                "A",
                OriginXMm: cx + 50, OriginYMm: cy - 20,
                LeaderTargetXMm: cx + 18, LeaderTargetYMm: cy - 10));
            Assert.True(df.Success);

            // Surface Finish Symbol
            var sfs = await backend.AddSurfaceFinishSymbolAsync(new SurfaceFinishSymbolRequest(
                "Ra 1.6",
                OriginXMm: cx, OriginYMm: cy + 35,
                SymbolType: SurfaceFinishType.Machined,
                ProductionMethod: "Milled",
                LaySymbol: SurfaceLayType.Perpendicular,
                AllAround: true));
            Assert.True(sfs.Success);

            // Verify live sheet annotation counts via ListDraftAnnotationsAsync
            var summary = await backend.ListDraftAnnotationsAsync();
            Assert.Equal(1, summary.FeatureControlFrameCount);
            Assert.Equal(1, summary.DatumFrameCount);
            Assert.Equal(1, summary.SurfaceFinishSymbolCount);

            string pdfPath = Path.Combine(tmpDir, "gdt_drawing.pdf");
            var pdf = await backend.ExportDrawingPdfAsync(pdfPath);
            Assert.True(File.Exists(pdf.OutputPath));
            Assert.True(pdf.FileSizeBytes > 5000, $"Expected non-empty PDF, got {pdf.FileSizeBytes} bytes.");

            await backend.CloseDocumentAsync(saveChanges: false, forceDiscard: true);
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
            LiveTestCleanup.DeleteDirectoryBestEffort(tmpDir);
        }
    }

    [Fact]
    public async Task LiveSolidEdge_Tier5_Assembly_AdjustableSubassemblyFamilyAndAlternatePosition()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("SOLIDEDGE_LIVE_TESTS"), "1", StringComparison.Ordinal))
            return;

        string tmpDir = Path.Combine(Path.GetTempPath(), $"se_tier5_asm_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);

        await using var backend = LiveTestBackendFactory.Create();
        await backend.ConnectAsync(launchIfNotRunning: true, visible: true);
        try
        {
            // 1. Create & save base cylindrical part (so subassembly can use an Axial mate with free DOF)
            string partPath = Path.Combine(tmpDir, "pin.par");
            await backend.CreateNewPartAsync();
            await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(20, 30));
            await backend.SaveDocumentAsync(partPath);
            await backend.CloseDocumentAsync(saveChanges: false);

            // 2. Create & save a 2-part subassembly with an axially mated part (sliding + rotational DOF)
            // Note: Solid Edge requires Element1 of the subassembly's mate to be the grounded occurrence so the subassembly exposes adjustable DOF.
            string subPath = Path.Combine(tmpDir, "sub.asm");
            await backend.CreateNewAssemblyAsync();
            var s1 = await backend.AddAssemblyOccurrenceAsync(partPath, 0, 0, 0);
            var s2 = await backend.AddAssemblyOccurrenceAsync(partPath, 0, 0, 0);
            await backend.SetOccurrenceGroundedAsync(s2.Name, grounded: false);
            await backend.AddAxialMateAsync(new AxialMateRequest(s2.Name, s1.Name, UngroundSecond: false));
            await backend.SaveDocumentAsync(subPath);
            await backend.CloseDocumentAsync(saveChanges: false);

            // 3. Create & save top-level assembly, make subassembly adjustable, then create Family of Assemblies
            string topPath = Path.Combine(tmpDir, "top_family.asm");
            await backend.CreateNewAssemblyAsync();
            var occSub = await backend.AddAssemblyOccurrenceAsync(subPath, 0, 0, 0);
            await backend.SaveDocumentAsync(topPath);

            var adjRes = await backend.SetSubassemblyAdjustableAsync(occSub.Name, adjustable: true);
            Assert.True(adjRes.Success);

            await backend.AddAssemblyOccurrenceAsync(partPath, 80, 0, 0);
            await backend.SaveDocumentAsync();

            var famCreated = await backend.CreateAssemblyFamilyAsync("ConfigA", "ConfigB", isAlternatePosition: false);
            Assert.True(famCreated.IsFamilyOfAssemblies);
            Assert.False(famCreated.IsAlternatePosition);
            Assert.Equal(2, famCreated.Members.Count);

            var famAdded = await backend.ManageAssemblyFamilyMemberAsync(AssemblyFamilyMemberAction.Add, "ConfigC");
            Assert.Equal(3, famAdded.Members.Count);
            Assert.Contains("ConfigC", famAdded.Members, StringComparer.OrdinalIgnoreCase);

            var famActivated = await backend.ManageAssemblyFamilyMemberAsync(AssemblyFamilyMemberAction.Activate, "ConfigB");
            Assert.Equal("ConfigB", famActivated.ActiveMember, ignoreCase: true);

            var famRenamed = await backend.ManageAssemblyFamilyMemberAsync(AssemblyFamilyMemberAction.Rename, "ConfigC", "ConfigC_V2");
            Assert.Contains("ConfigC_V2", famRenamed.Members, StringComparer.OrdinalIgnoreCase);

            var famDeleted = await backend.ManageAssemblyFamilyMemberAsync(AssemblyFamilyMemberAction.Delete, "ConfigC_V2");
            Assert.Equal(2, famDeleted.Members.Count);
            Assert.DoesNotContain("ConfigC_V2", famDeleted.Members, StringComparer.OrdinalIgnoreCase);

            var famListed = await backend.ManageAssemblyFamilyMemberAsync(AssemblyFamilyMemberAction.List);
            Assert.Equal(2, famListed.Members.Count);

            await backend.CloseDocumentAsync(saveChanges: false, forceDiscard: true);

            // 4. Create & save Alternate Position Assembly
            string altPath = Path.Combine(tmpDir, "top_altpos.asm");
            await backend.CreateNewAssemblyAsync();
            await backend.AddAssemblyOccurrenceAsync(partPath, 0, 0, 0);
            await backend.SaveDocumentAsync(altPath);

            var altCreated = await backend.CreateAssemblyFamilyAsync("PosOpen", "PosClosed", isAlternatePosition: true);
            Assert.True(altCreated.IsAlternatePosition);
            Assert.Equal(2, altCreated.Members.Count);

            var altAdded = await backend.ManageAssemblyFamilyMemberAsync(AssemblyFamilyMemberAction.Add, "PosMid");
            Assert.Equal(3, altAdded.Members.Count);

            var altAct = await backend.ManageAssemblyFamilyMemberAsync(AssemblyFamilyMemberAction.Activate, "PosOpen");
            Assert.Equal("PosOpen", altAct.ActiveMember, ignoreCase: true);

            await backend.CloseDocumentAsync(saveChanges: false, forceDiscard: true);
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
            LiveTestCleanup.DeleteDirectoryBestEffort(tmpDir);
        }
    }
}
