using System.Reflection;
using CadMcp.Core.Models;
using CadMcp.Server.Tools;
using CadMcp.Tests.ModelLibrary;
using ModelContextProtocol.Server;
using Xunit;

namespace CadMcp.Tests;

[Collection("SolidEdgeLive")]
public sealed class Tier7Issue5Tests
{
    private static bool IsLiveEnabled =>
        string.Equals(Environment.GetEnvironmentVariable("SOLIDEDGE_LIVE_TESTS"), "1", StringComparison.Ordinal);

    // =========================================================================
    // Headless Unit Tests (always run)
    // =========================================================================

    [Fact]
    public void ServerAssembly_ExposesAllExpectedTier7Issue5Tools()
    {
        var toolNames = typeof(SheetMetalAdvancedTools).Assembly
            .GetTypes()
            .Where(t => t.GetCustomAttribute<McpServerToolTypeAttribute>() is not null)
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
            .Select(m => m.GetCustomAttribute<McpServerToolAttribute>()?.Name)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .ToHashSet(StringComparer.Ordinal);

        string[] expected =
        [
            "cad_add_lofted_flange",
            "cad_add_multi_edge_flange",
            "cad_add_sheet_metal_drawn_cutout",
            "cad_add_break_corner",
            "cad_add_sheet_metal_bend",
            "cad_change_bend_angle",
            "cad_add_bend_bulge_relief",
            "cad_add_tab_and_slot",
            "cad_match_flange_face",
            "cad_delete_sheet_metal_faces",
            "cad_add_rip_edges",
            "cad_convert_to_sheet_metal",
            "cad_manage_flat_pattern"
        ];

        foreach (string name in expected)
            Assert.Contains(name, toolNames);

        Assert.True(toolNames.Count >= 229, $"Expected at least 229 MCP tools, found {toolNames.Count}.");
    }

    [Theory]
    [InlineData("OpenPolyline", LoftedFlangeSectionShape.OpenPolyline)]
    [InlineData("openarc", LoftedFlangeSectionShape.OpenArc)]
    [InlineData("OpenRectangle", LoftedFlangeSectionShape.OpenRectangle)]
    public void EnumParser_LoftedFlangeSectionShape_Valid(string raw, LoftedFlangeSectionShape expected) =>
        Assert.Equal(expected, EnumParser.ParseStrict<LoftedFlangeSectionShape>(raw, "shape"));

    [Theory]
    [InlineData("FullEdge", MultiEdgeFlangeWidthType.FullEdge)]
    [InlineData("centerofedge", MultiEdgeFlangeWidthType.CenterOfEdge)]
    [InlineData("StartOnEndEdge", MultiEdgeFlangeWidthType.StartOnEndEdge)]
    [InlineData("EndOnEndEdge", MultiEdgeFlangeWidthType.EndOnEndEdge)]
    [InlineData("FromBothEndsOfEdge", MultiEdgeFlangeWidthType.FromBothEndsOfEdge)]
    public void EnumParser_MultiEdgeFlangeWidthType_Valid(string raw, MultiEdgeFlangeWidthType expected) =>
        Assert.Equal(expected, EnumParser.ParseStrict<MultiEdgeFlangeWidthType>(raw, "widthType"));

    [Theory]
    [InlineData("Square", SheetMetalBendReliefType.Square)]
    [InlineData("round", SheetMetalBendReliefType.Round)]
    [InlineData("None", SheetMetalBendReliefType.None)]
    public void EnumParser_SheetMetalBendReliefType_Valid(string raw, SheetMetalBendReliefType expected) =>
        Assert.Equal(expected, EnumParser.ParseStrict<SheetMetalBendReliefType>(raw, "bendReliefType"));

    [Theory]
    [InlineData("Chamfer", BreakCornerType.Chamfer)]
    [InlineData("round", BreakCornerType.Round)]
    public void EnumParser_BreakCornerType_Valid(string raw, BreakCornerType expected) =>
        Assert.Equal(expected, EnumParser.ParseStrict<BreakCornerType>(raw, "cornerType"));

    [Theory]
    [InlineData("Symmetric", SheetMetalBendLocation.Symmetric)]
    [InlineData("inside", SheetMetalBendLocation.Inside)]
    [InlineData("Outside", SheetMetalBendLocation.Outside)]
    [InlineData("Left", SheetMetalBendLocation.Left)]
    [InlineData("Right", SheetMetalBendLocation.Right)]
    public void EnumParser_SheetMetalBendLocation_Valid(string raw, SheetMetalBendLocation expected) =>
        Assert.Equal(expected, EnumParser.ParseStrict<SheetMetalBendLocation>(raw, "bendLocation"));

    [Theory]
    [InlineData("Circular", BendBulgeReliefShape.Circular)]
    [InlineData("ushaped", BendBulgeReliefShape.UShaped)]
    [InlineData("VShaped", BendBulgeReliefShape.VShaped)]
    public void EnumParser_BendBulgeReliefShape_Valid(string raw, BendBulgeReliefShape expected) =>
        Assert.Equal(expected, EnumParser.ParseStrict<BendBulgeReliefShape>(raw, "shape"));

    [Theory]
    [InlineData("Fit", TabAndSlotPatternType.Fit)]
    [InlineData("fill", TabAndSlotPatternType.Fill)]
    public void EnumParser_TabAndSlotPatternType_Valid(string raw, TabAndSlotPatternType expected) =>
        Assert.Equal(expected, EnumParser.ParseStrict<TabAndSlotPatternType>(raw, "patternType"));

    [Theory]
    [InlineData("Single", TabAndSlotGapType.Single)]
    [InlineData("multiple", TabAndSlotGapType.Multiple)]
    public void EnumParser_TabAndSlotGapType_Valid(string raw, TabAndSlotGapType expected) =>
        Assert.Equal(expected, EnumParser.ParseStrict<TabAndSlotGapType>(raw, "gapType"));

    [Theory]
    [InlineData("None", TabAndSlotTreatmentType.None)]
    [InlineData("round", TabAndSlotTreatmentType.Round)]
    [InlineData("Chamfer", TabAndSlotTreatmentType.Chamfer)]
    public void EnumParser_TabAndSlotTreatmentType_Valid(string raw, TabAndSlotTreatmentType expected) =>
        Assert.Equal(expected, EnumParser.ParseStrict<TabAndSlotTreatmentType>(raw, "treatment"));

    [Theory]
    [InlineData("ZeroBendRadius", DeleteSheetMetalFaceType.ZeroBendRadius)]
    [InlineData("systemrelief", DeleteSheetMetalFaceType.SystemRelief)]
    [InlineData("Both", DeleteSheetMetalFaceType.Both)]
    public void EnumParser_DeleteSheetMetalFaceType_Valid(string raw, DeleteSheetMetalFaceType expected) =>
        Assert.Equal(expected, EnumParser.ParseStrict<DeleteSheetMetalFaceType>(raw, "deleteType"));

    [Theory]
    [InlineData("Rectangular", ConvertToSheetMetalBendReliefType.Rectangular)]
    [InlineData("fillet", ConvertToSheetMetalBendReliefType.Fillet)]
    [InlineData("Rip", ConvertToSheetMetalBendReliefType.Rip)]
    public void EnumParser_ConvertToSheetMetalBendReliefType_Valid(string raw, ConvertToSheetMetalBendReliefType expected) =>
        Assert.Equal(expected, EnumParser.ParseStrict<ConvertToSheetMetalBendReliefType>(raw, "bendReliefType"));

    [Theory]
    [InlineData("Get", FlatPatternAction.Get)]
    [InlineData("create", FlatPatternAction.Create)]
    [InlineData("Update", FlatPatternAction.Update)]
    [InlineData("SetCutSizeLimits", FlatPatternAction.SetCutSizeLimits)]
    [InlineData("ActivateFlat", FlatPatternAction.ActivateFlat)]
    [InlineData("ActivateFormed", FlatPatternAction.ActivateFormed)]
    [InlineData("Delete", FlatPatternAction.Delete)]
    public void EnumParser_FlatPatternAction_Valid(string raw, FlatPatternAction expected) =>
        Assert.Equal(expected, EnumParser.ParseStrict<FlatPatternAction>(raw, "action"));

    [Theory]
    [InlineData("Developable", FlatPatternModelType.Developable)]
    [InlineData("nondevelopable", FlatPatternModelType.NonDevelopable)]
    [InlineData("FlattenAnything", FlatPatternModelType.FlattenAnything)]
    public void EnumParser_FlatPatternModelType_Valid(string raw, FlatPatternModelType expected) =>
        Assert.Equal(expected, EnumParser.ParseStrict<FlatPatternModelType>(raw, "modelType"));

    [Fact]
    public void EnumParser_Tier7Issue5_RejectsInvalidValues()
    {
        Assert.Throws<ArgumentException>(() => EnumParser.ParseStrict<LoftedFlangeSectionShape>("Circle", "shape"));
        Assert.Throws<ArgumentException>(() => EnumParser.ParseStrict<MultiEdgeFlangeWidthType>("HalfEdge", "widthType"));
        Assert.Throws<ArgumentException>(() => EnumParser.ParseStrict<SheetMetalBendReliefType>("Rip", "bendReliefType"));
        Assert.Throws<ArgumentException>(() => EnumParser.ParseStrict<BreakCornerType>("Bevel", "cornerType"));
        Assert.Throws<ArgumentException>(() => EnumParser.ParseStrict<SheetMetalBendLocation>("Center", "bendLocation"));
        Assert.Throws<ArgumentException>(() => EnumParser.ParseStrict<BendBulgeReliefShape>("Square", "shape"));
        Assert.Throws<ArgumentException>(() => EnumParser.ParseStrict<TabAndSlotPatternType>("Fixed", "patternType"));
        Assert.Throws<ArgumentException>(() => EnumParser.ParseStrict<TabAndSlotGapType>("None", "gapType"));
        Assert.Throws<ArgumentException>(() => EnumParser.ParseStrict<TabAndSlotTreatmentType>("Fillet", "treatment"));
        Assert.Throws<ArgumentException>(() => EnumParser.ParseStrict<DeleteSheetMetalFaceType>("All", "deleteType"));
        Assert.Throws<ArgumentException>(() => EnumParser.ParseStrict<ConvertToSheetMetalBendReliefType>("None", "bendReliefType"));
        Assert.Throws<ArgumentException>(() => EnumParser.ParseStrict<FlatPatternAction>("Export", "action"));
        Assert.Throws<ArgumentException>(() => EnumParser.ParseStrict<FlatPatternModelType>("Automatic", "modelType"));
    }

    [Fact]
    public async Task SolidEdgeBackend_Tier7Issue5_RejectsInvalidBoundaryInputsBeforeCom()
    {
        await using var backend = LiveTestBackendFactory.Create();

        var validSec1 = new LoftedFlangeSection(LoftedFlangeSectionShape.OpenRectangle, 0, WidthMm: 80, DepthMm: 80, GapMm: 1);
        var validSec2 = new LoftedFlangeSection(LoftedFlangeSectionShape.OpenArc, 80, RadiusMm: 25, StartAngleDeg: -89, SweepAngleDeg: 358);

        // LoftedFlange
        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.AddLoftedFlangeAsync(null!));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddLoftedFlangeAsync(new LoftedFlangeRequest([validSec1])));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddLoftedFlangeAsync(new LoftedFlangeRequest([validSec1, validSec2], BendRadiusMm: 0)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddLoftedFlangeAsync(new LoftedFlangeRequest([validSec1, validSec2], NeutralFactor: 1.5)));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddLoftedFlangeAsync(new LoftedFlangeRequest([validSec1, validSec2 with { PlaneOffsetMm = 0 }])));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddLoftedFlangeAsync(new LoftedFlangeRequest([validSec1, validSec2 with { SweepAngleDeg = 360 }])));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddLoftedFlangeAsync(new LoftedFlangeRequest([validSec1 with { GapMm = 80 }, validSec2])));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddLoftedFlangeAsync(new LoftedFlangeRequest([new LoftedFlangeSection(LoftedFlangeSectionShape.OpenPolyline, 0, [new Point2D(0, 0)]), validSec2])));

        // MultiEdgeFlange
        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.AddMultiEdgeFlangeAsync(null!));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddMultiEdgeFlangeAsync(new MultiEdgeFlangeRequest([], 20)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddMultiEdgeFlangeAsync(new MultiEdgeFlangeRequest([0], 20)));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddMultiEdgeFlangeAsync(new MultiEdgeFlangeRequest([1, 1], 20)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddMultiEdgeFlangeAsync(new MultiEdgeFlangeRequest([1], 0)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddMultiEdgeFlangeAsync(new MultiEdgeFlangeRequest([1], 20, BendAngleDeg: 180)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddMultiEdgeFlangeAsync(new MultiEdgeFlangeRequest([1], 20, WidthType: MultiEdgeFlangeWidthType.CenterOfEdge, WidthOrOffset1Mm: null)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddMultiEdgeFlangeAsync(new MultiEdgeFlangeRequest([1], 20, WidthType: MultiEdgeFlangeWidthType.FromBothEndsOfEdge, WidthOrOffset1Mm: 5, WidthOrOffset2Mm: null)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddMultiEdgeFlangeAsync(new MultiEdgeFlangeRequest([1], 20, BendReliefType: (SheetMetalBendReliefType)99)));

        // DrawnCutout
        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.AddSheetMetalDrawnCutoutAsync(null!));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddSheetMetalDrawnCutoutAsync(new SheetMetalDrawnCutoutRequest("Circle", 0, DiameterMm: 20)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddSheetMetalDrawnCutoutAsync(new SheetMetalDrawnCutoutRequest("Circle", 5, DiameterMm: 20, TaperAngleDeg: 90)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddSheetMetalDrawnCutoutAsync(new SheetMetalDrawnCutoutRequest("Circle", 5, DiameterMm: -1)));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddSheetMetalDrawnCutoutAsync(new SheetMetalDrawnCutoutRequest("Hexagon", 5)));

        // BreakCorner
        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.AddBreakCornerAsync(null!));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddBreakCornerAsync(new BreakCornerRequest(null, (BreakCornerType)99)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddBreakCornerAsync(new BreakCornerRequest(null, SetbackOrRadiusMm: 0)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddBreakCornerAsync(new BreakCornerRequest(null, MaxAutoEdgeLengthMm: double.NaN)));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddBreakCornerAsync(new BreakCornerRequest([])));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddBreakCornerAsync(new BreakCornerRequest([2, 2])));

        // Insert Bend
        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.AddSheetMetalBendAsync(null!));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddSheetMetalBendAsync(new SheetMetalBendRequest(new Point2D(0, 0), new Point2D(0, 0))));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddSheetMetalBendAsync(new SheetMetalBendRequest(new Point2D(0, -10), new Point2D(0, 10), BendAngleDeg: 185)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddSheetMetalBendAsync(new SheetMetalBendRequest(new Point2D(0, -10), new Point2D(0, 10), BendRadiusMm: -1)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddSheetMetalBendAsync(new SheetMetalBendRequest(new Point2D(0, -10), new Point2D(0, 10), BendLocation: (SheetMetalBendLocation)99)));

        // ChangeBendAngle
        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.ChangeBendAngleAsync(null!));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.ChangeBendAngleAsync(new ChangeBendAngleRequest(0)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.ChangeBendAngleAsync(new ChangeBendAngleRequest(180)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.ChangeBendAngleAsync(new ChangeBendAngleRequest(60, BendFaceIndex: 0)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.ChangeBendAngleAsync(new ChangeBendAngleRequest(60, ReferenceFaceIndex: -1)));

        // BendBulgeRelief
        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.AddBendBulgeReliefAsync(null!));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddBendBulgeReliefAsync(new BendBulgeReliefRequest((BendBulgeReliefShape)99)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddBendBulgeReliefAsync(new BendBulgeReliefRequest(RadiusMm: 0)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddBendBulgeReliefAsync(new BendBulgeReliefRequest(WidthMm: double.PositiveInfinity)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddBendBulgeReliefAsync(new BendBulgeReliefRequest(DepthMm: -1)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddBendBulgeReliefAsync(new BendBulgeReliefRequest(EndVertexIndex: 0)));

        // TabAndSlot
        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.AddTabAndSlotAsync(null!));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddTabAndSlotAsync(new TabAndSlotRequest(0, 1)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddTabAndSlotAsync(new TabAndSlotRequest(1, 0)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddTabAndSlotAsync(new TabAndSlotRequest(1, 1, NumberOfTabs: 0)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddTabAndSlotAsync(new TabAndSlotRequest(1, 1, TabLengthMm: 0)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddTabAndSlotAsync(new TabAndSlotRequest(1, 1, TabHeightMm: -2)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddTabAndSlotAsync(new TabAndSlotRequest(1, 1, TabTreatment: TabAndSlotTreatmentType.Round, TabTreatmentSizeMm: 0)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddTabAndSlotAsync(new TabAndSlotRequest(1, 1, SlotTreatment: TabAndSlotTreatmentType.Chamfer, SlotTreatmentSizeMm: 0)));

        // MatchFlangeFace
        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.MatchFlangeFaceAsync(null!));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.MatchFlangeFaceAsync(new MatchFlangeFaceRequest(0)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.MatchFlangeFaceAsync(new MatchFlangeFaceRequest(1, TargetPlaneOffsetMm: double.NaN)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.MatchFlangeFaceAsync(new MatchFlangeFaceRequest(1, OffsetMm: -1)));

        // DeleteSheetMetalFaces
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.DeleteSheetMetalFacesAsync((DeleteSheetMetalFaceType)99));

        // RipEdges
        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.AddRipEdgesAsync(null!));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddRipEdgesAsync(new RipEdgesRequest([])));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddRipEdgesAsync(new RipEdgesRequest([3, 3])));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddRipEdgesAsync(new RipEdgesRequest([-1])));

        // ConvertToSheetMetal
        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.ConvertToSheetMetalAsync(null!));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.ConvertToSheetMetalAsync(new ConvertToSheetMetalRequest(ReferenceFaceIndex: 0)));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.ConvertToSheetMetalAsync(new ConvertToSheetMetalRequest(BendEdgeIndices: [])));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.ConvertToSheetMetalAsync(new ConvertToSheetMetalRequest(BendReliefType: (ConvertToSheetMetalBendReliefType)99)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.ConvertToSheetMetalAsync(new ConvertToSheetMetalRequest(BendReliefWidthMm: 0)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.ConvertToSheetMetalAsync(new ConvertToSheetMetalRequest(BendReliefLengthMm: double.NaN)));

        // ManageFlatPattern
        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.ManageFlatPatternAsync(null!));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.ManageFlatPatternAsync(new FlatPatternRequest((FlatPatternAction)99)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.ManageFlatPatternAsync(new FlatPatternRequest(ModelType: (FlatPatternModelType)99)));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.ManageFlatPatternAsync(new FlatPatternRequest(FlatPatternAction.SetCutSizeLimits, MaxCutSizeXMm: 200)));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.ManageFlatPatternAsync(new FlatPatternRequest(FlatPatternAction.Create, MaxCutSizeXMm: 200)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.ManageFlatPatternAsync(new FlatPatternRequest(FlatPatternAction.SetCutSizeLimits, MaxCutSizeXMm: -10, MaxCutSizeYMm: 100)));
    }

    [Fact]
    public async Task RecordingCadBackend_Tier7Issue5_RecordsAllCalls()
    {
        await using var backend = new RecordingCadBackend();
        await backend.CreateNewSheetMetalAsync();

        var s1 = new LoftedFlangeSection(LoftedFlangeSectionShape.OpenRectangle, 0, WidthMm: 80, DepthMm: 80, GapMm: 1);
        var s2 = new LoftedFlangeSection(LoftedFlangeSectionShape.OpenArc, 80, RadiusMm: 25, StartAngleDeg: -89, SweepAngleDeg: 358);
        await backend.AddLoftedFlangeAsync(new LoftedFlangeRequest([s1, s2]));
        await backend.AddMultiEdgeFlangeAsync(new MultiEdgeFlangeRequest([1, 2], 25));
        await backend.AddSheetMetalDrawnCutoutAsync(new SheetMetalDrawnCutoutRequest("Circle", 6, DiameterMm: 20));
        await backend.AddBreakCornerAsync(new BreakCornerRequest(null, BreakCornerType.Chamfer, 4));
        await backend.AddSheetMetalBendAsync(new SheetMetalBendRequest(new Point2D(0, -40), new Point2D(0, 40), 90));
        await backend.ChangeBendAngleAsync(new ChangeBendAngleRequest(60));
        await backend.AddBendBulgeReliefAsync(new BendBulgeReliefRequest(BendBulgeReliefShape.UShaped, 1.5, 3, 2));
        await backend.AddTabAndSlotAsync(new TabAndSlotRequest(1, 2, 3));
        await backend.MatchFlangeFaceAsync(new MatchFlangeFaceRequest(3, OffsetMm: 1));
        await backend.DeleteSheetMetalFacesAsync(DeleteSheetMetalFaceType.SystemRelief);
        await backend.AddRipEdgesAsync(new RipEdgesRequest([1, 2, 3, 4]));
        await backend.ConvertToSheetMetalAsync(new ConvertToSheetMetalRequest());
        await backend.ManageFlatPatternAsync(new FlatPatternRequest(FlatPatternAction.Create));

        Assert.Contains("AddLoftedFlange(2)", backend.CallLog);
        Assert.Contains("AddMultiEdgeFlange(2,25)", backend.CallLog);
        Assert.Contains("AddSheetMetalDrawnCutout(Circle,6)", backend.CallLog);
        Assert.Contains("AddBreakCorner(Chamfer,4)", backend.CallLog);
        Assert.Contains("AddSheetMetalBend(90,Symmetric)", backend.CallLog);
        Assert.Contains("ChangeBendAngle(60)", backend.CallLog);
        Assert.Contains("AddBendBulgeRelief(UShaped,1.5)", backend.CallLog);
        Assert.Contains("AddTabAndSlot(1,2,3)", backend.CallLog);
        Assert.Contains("MatchFlangeFace(3,1)", backend.CallLog);
        Assert.Contains("DeleteSheetMetalFaces(SystemRelief)", backend.CallLog);
        Assert.Contains("AddRipEdges(4)", backend.CallLog);
        Assert.Contains("ConvertToSheetMetal(Rectangular)", backend.CallLog);
        Assert.Contains("ManageFlatPattern(Create)", backend.CallLog);
    }

    // =========================================================================
    // Live Solid Edge 2026 Integration Tests (SOLIDEDGE_LIVE_TESTS=1)
    // =========================================================================

    [Fact]
    public async Task LiveSolidEdge_Tier7Issue5_LoftedFlange_UChannelAndSquareToRound()
    {
        if (!IsLiveEnabled) return;

        string tmpDir = Path.Combine(Path.GetTempPath(), $"se_t7_i5_loft_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);

        await using var backend = LiveTestBackendFactory.Create();
        await backend.ConnectAsync(launchIfNotRunning: true, visible: true);
        try
        {
            // 1. Open U-channel lofted flange
            await backend.CreateNewSheetMetalAsync(thicknessMm: 2.0, bendRadiusMm: 2.0, kFactor: 0.33);
            var uRes = await backend.AddLoftedFlangeAsync(new LoftedFlangeRequest(
                [
                    new LoftedFlangeSection(LoftedFlangeSectionShape.OpenPolyline, 0,
                        [new Point2D(-40, -40), new Point2D(40, -40), new Point2D(40, 40), new Point2D(-40, 40)]),
                    new LoftedFlangeSection(LoftedFlangeSectionShape.OpenPolyline, 80,
                        [new Point2D(-20, -20), new Point2D(20, -20), new Point2D(20, 20), new Point2D(-20, 20)])
                ],
                BasePlane: StandardPlane.TopXY,
                BendRadiusMm: 2.0,
                NeutralFactor: 0.33));
            Assert.True(uRes.Success);
            var uMass = await backend.GetMassPropertiesAsync();
            Assert.True(uMass.VolumeCubicMm > 10000, $"Expected U-channel lofted flange volume > 10,000 mm³, got {uMass.VolumeCubicMm}");
            var uBends = await backend.GetSheetMetalBendTableAsync();
            Assert.True(uBends.BendCount >= 2, $"Expected >= 2 bends on U-channel lofted flange, got {uBends.BendCount}");
            await backend.CloseDocumentAsync(saveChanges: false, forceDiscard: true);

            // 2. Square-to-round transition hopper + DXF export
            await backend.CreateNewSheetMetalAsync(thicknessMm: 2.0, bendRadiusMm: 2.0, kFactor: 0.33);
            var sqRes = await backend.AddLoftedFlangeAsync(new LoftedFlangeRequest(
                [
                    new LoftedFlangeSection(LoftedFlangeSectionShape.OpenRectangle, 0, WidthMm: 80, DepthMm: 80, GapMm: 1.0),
                    new LoftedFlangeSection(LoftedFlangeSectionShape.OpenArc, 80, RadiusMm: 25, StartAngleDeg: -89, SweepAngleDeg: 358)
                ],
                BasePlane: StandardPlane.TopXY,
                BendRadiusMm: 2.0,
                NeutralFactor: 0.33));
            Assert.True(sqRes.Success);
            var sqMass = await backend.GetMassPropertiesAsync();
            Assert.True(sqMass.VolumeCubicMm > 20000, $"Expected square-to-round volume > 20,000 mm³, got {sqMass.VolumeCubicMm}");
            var sqBends = await backend.GetSheetMetalBendTableAsync();
            Assert.Equal(4, sqBends.BendCount);

            string dxfPath = Path.Combine(tmpDir, "sq_to_rnd.dxf");
            var dxfRes = await backend.ExportFlatPatternDxfAsync(dxfPath);
            Assert.True(dxfRes.FileSizeBytes > 0);
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
            LiveTestCleanup.DeleteDirectoryBestEffort(tmpDir);
        }
    }

    [Fact]
    public async Task LiveSolidEdge_Tier7Issue5_MultiEdgeFlange_BreakCorner_DrawnCutout_And_DelSMFaces()
    {
        if (!IsLiveEnabled) return;

        await using var backend = LiveTestBackendFactory.Create();
        await backend.ConnectAsync(launchIfNotRunning: true, visible: true);
        try
        {
            await backend.CreateNewSheetMetalAsync(thicknessMm: 2.0, bendRadiusMm: 2.0, kFactor: 0.33);
            await backend.AddSheetMetalTabAsync(100, 100, thicknessMm: 2.0);
            double volTab = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;

            // Multi-edge flange on 2 clean straight long top edges (z == 2 mm) before corner/drawn modifications
            var longEdges = (await backend.QueryEdgesAsync(geometryFilter: "Line", minLengthMm: 60.0))
                .Where(e => Math.Abs(e.StartMm.Z - 2.0) < 0.2 && Math.Abs(e.EndMm.Z - 2.0) < 0.2)
                .ToList();
            Assert.True(longEdges.Count >= 2, $"Expected >= 2 straight long top edges, got {longEdges.Count}");

            var mefRes = await backend.AddMultiEdgeFlangeAsync(new MultiEdgeFlangeRequest(
                [longEdges[0].Index, longEdges[1].Index], LengthMm: 28.0, ApplyMiter: true));
            Assert.True(mefRes.Success);
            double volAfterMef = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
            Assert.True(volAfterMef > volTab + 9000, $"Expected 2-edge flange volume gain > 9000 mm³: {volTab} -> {volAfterMef}");
            var bends = await backend.GetSheetMetalBendTableAsync();
            Assert.Equal(2, bends.BendCount);

            // Fresh tab for BreakCorner (Chamfer & Round) + DrawnCutout
            await backend.CloseDocumentAsync(saveChanges: false, forceDiscard: true);
            await backend.CreateNewSheetMetalAsync(thicknessMm: 2.0, bendRadiusMm: 2.0, kFactor: 0.33);
            await backend.AddSheetMetalTabAsync(100, 100, thicknessMm: 2.0);
            double volTab2 = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;

            var allEdges0 = await backend.QueryEdgesAsync(minLengthMm: 0.5, maxLengthMm: 3.0);
            Assert.True(allEdges0.Count >= 4, $"Expected >= 4 thickness corner edges, got {allEdges0.Count}");

            var chamferRes = await backend.AddBreakCornerAsync(new BreakCornerRequest([allEdges0[0].Index, allEdges0[1].Index], BreakCornerType.Chamfer, 6.0));
            Assert.True(chamferRes.Success);
            double volAfterChamfer = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
            Assert.True(volAfterChamfer < volTab2 - 10, $"Expected chamfer volume reduction: {volTab2} -> {volAfterChamfer}");

            var edgesAfterChamfer = (await backend.QueryEdgesAsync(minLengthMm: 0.5, maxLengthMm: 3.0))
                .Where(e => Math.Abs(e.StartMm.X) > 49.0 && Math.Abs(e.StartMm.Y) > 49.0)
                .ToList();
            Assert.True(edgesAfterChamfer.Count >= 2, $"Expected >= 2 untouched 90° corner edges, got {edgesAfterChamfer.Count}");
            var roundRes = await backend.AddBreakCornerAsync(new BreakCornerRequest([edgesAfterChamfer[0].Index], BreakCornerType.Round, 6.0));
            Assert.True(roundRes.Success);
            double volAfterRound = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
            Assert.True(volAfterRound < volAfterChamfer - 5, $"Expected round volume reduction: {volAfterChamfer} -> {volAfterRound}");

            // DrawnCutout (verify substantial positive forming volume delta & Z extent increase)
            var bbBeforeDc = await backend.GetBoundingBoxAsync();
            var dcRes = await backend.AddSheetMetalDrawnCutoutAsync(new SheetMetalDrawnCutoutRequest(
                "Circle", DepthMm: 10.0, DiameterMm: 30.0, DieRadiusMm: 2.0, RoundEdges: true, RoundCorners: false));
            Assert.True(dcRes.Success);
            double volAfterDc = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
            var bbAfterDc = await backend.GetBoundingBoxAsync();
            Assert.True(Math.Abs(volAfterDc - volAfterRound) > 100, $"Expected drawn cutout volume delta > 100 mm³: {volAfterRound} -> {volAfterDc}");
            Assert.True((bbAfterDc.MaxMm.Z - bbAfterDc.MinMm.Z) > (bbBeforeDc.MaxMm.Z - bbBeforeDc.MinMm.Z) + 5.0,
                $"Expected drawn cutout to increase Z span by > 5 mm: {bbBeforeDc.MaxMm.Z - bbBeforeDc.MinMm.Z} -> {bbAfterDc.MaxMm.Z - bbAfterDc.MinMm.Z}");

            // Fresh tab for partial centered flange + DeleteSheetMetalFaces(SystemRelief)
            await backend.CloseDocumentAsync(saveChanges: false, forceDiscard: true);
            await backend.CreateNewSheetMetalAsync(thicknessMm: 2.0, bendRadiusMm: 2.0, kFactor: 0.33);
            await backend.AddSheetMetalTabAsync(100, 100, thicknessMm: 2.0);
            var topEdge = (await backend.QueryEdgesAsync(minLengthMm: 80.0))
                .First(e => Math.Abs(e.StartMm.Z - 2.0) < 0.2 && Math.Abs(e.EndMm.Z - 2.0) < 0.2);
            var partialRes = await backend.AddMultiEdgeFlangeAsync(new MultiEdgeFlangeRequest(
                [topEdge.Index], LengthMm: 25.0,
                WidthType: MultiEdgeFlangeWidthType.CenterOfEdge, WidthOrOffset1Mm: 40.0,
                BendReliefType: SheetMetalBendReliefType.Square, BendReliefWidthMm: 3.0, BendReliefDepthMm: 3.0));
            Assert.True(partialRes.Success);
            int facesBeforeDel = (await backend.QueryFacesAsync()).Count;
            double volBeforeDel = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;

            var delRes = await backend.DeleteSheetMetalFacesAsync(DeleteSheetMetalFaceType.SystemRelief);
            Assert.True(delRes.Success);
            var delFeatures = await backend.ListFeaturesAsync();
            Assert.Contains(delFeatures, f => f.Name == delRes.FeatureName && !f.IsFailed);
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
        }
    }

    [Fact]
    public async Task LiveSolidEdge_Tier7Issue5_Bend_ChangeBendAngle_BendBulgeRelief_And_MatchFlangeFace()
    {
        if (!IsLiveEnabled) return;

        await using var backend = LiveTestBackendFactory.Create();
        await backend.ConnectAsync(launchIfNotRunning: true, visible: true);
        try
        {
            await backend.CreateNewSheetMetalAsync(thicknessMm: 2.0, bendRadiusMm: 2.0, kFactor: 0.33);
            await backend.AddSheetMetalTabAsync(100, 100, thicknessMm: 2.0);

            var bendRes = await backend.AddSheetMetalBendAsync(new SheetMetalBendRequest(
                new Point2D(0, -50), new Point2D(0, 50), BendAngleDeg: 90.0, BendRadiusMm: 3.0));
            Assert.True(bendRes.Success);
            var bt1 = await backend.GetSheetMetalBendTableAsync();
            Assert.Equal(1, bt1.BendCount);
            Assert.True(Math.Abs(bt1.Bends[0].BendAngleDeg - 90.0) < 0.5, $"Expected BendAngle ~90°, got {bt1.Bends[0].BendAngleDeg}°");
            Assert.True(Math.Abs(bt1.Bends[0].BendRadiusMm - 3.0) < 0.2, $"Expected BendRadius ~3.0 mm, got {bt1.Bends[0].BendRadiusMm} mm");

            var cbaRes = await backend.ChangeBendAngleAsync(new ChangeBendAngleRequest(60.0));
            Assert.True(cbaRes.Success);
            var bt2 = await backend.GetSheetMetalBendTableAsync();
            Assert.Equal(1, bt2.BendCount);
            Assert.True(Math.Abs(bt2.Bends[0].BendAngleDeg - 120.0) < 0.5,
                $"Expected BendAngle ~120° after setting IncludedAngle=60°, got {bt2.Bends[0].BendAngleDeg}° (Included={bt2.Bends[0].IncludedAngleDeg}°)");

            // Fresh 90° bend for MatchFlangeFace
            await backend.CloseDocumentAsync(saveChanges: false, forceDiscard: true);
            await backend.CreateNewSheetMetalAsync(thicknessMm: 2.0, bendRadiusMm: 2.0, kFactor: 0.33);
            await backend.AddSheetMetalTabAsync(100, 100, thicknessMm: 2.0);
            await backend.AddSheetMetalBendAsync(new SheetMetalBendRequest(new Point2D(0, -50), new Point2D(0, 50), 90.0, BendRadiusMm: 3.0));
            var bbBeforeMatch = await backend.GetBoundingBoxAsync();
            double volBeforeMatch = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
            var vertFace = (await backend.QueryFacesAsync("Planar"))
                .First(f => f.AreaSquareMm > 1000 && (f.MaxMm.Z - f.MinMm.Z) > 20.0);
            var matchRes = await backend.MatchFlangeFaceAsync(new MatchFlangeFaceRequest(vertFace.Index, StandardPlane.RightYZ, TargetPlaneOffsetMm: 15.0));
            Assert.True(matchRes.Success);
            var bbAfterMatch = await backend.GetBoundingBoxAsync();
            double volAfterMatch = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
            Assert.True(Math.Abs(volAfterMatch - volBeforeMatch) > 50.0 ||
                        Math.Abs(bbAfterMatch.MaxMm.X - bbBeforeMatch.MaxMm.X) > 0.5 ||
                        Math.Abs(bbAfterMatch.MinMm.X - bbBeforeMatch.MinMm.X) > 0.5,
                $"Expected MatchFlangeFace to alter geometry/volume (vol {volBeforeMatch}->{volAfterMatch}, X=[{bbBeforeMatch.MinMm.X}..{bbBeforeMatch.MaxMm.X}]->[{bbAfterMatch.MinMm.X}..{bbAfterMatch.MaxMm.X}]).");

            // Fresh multi-edge flange for BendBulgeRelief (U-shaped on outer cylindrical bend face)
            await backend.CloseDocumentAsync(saveChanges: false, forceDiscard: true);
            await backend.CreateNewSheetMetalAsync(thicknessMm: 2.0, bendRadiusMm: 2.0, kFactor: 0.33);
            await backend.AddSheetMetalTabAsync(100, 100, thicknessMm: 2.0);
            var topEdge = (await backend.QueryEdgesAsync(minLengthMm: 80.0))
                .First(e => Math.Abs(e.StartMm.Z - 2.0) < 0.2 && Math.Abs(e.EndMm.Z - 2.0) < 0.2);
            await backend.AddMultiEdgeFlangeAsync(new MultiEdgeFlangeRequest([topEdge.Index], LengthMm: 30.0));
            double volBeforeBulge = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;

            var bulgeRes = await backend.AddBendBulgeReliefAsync(new BendBulgeReliefRequest(
                BendBulgeReliefShape.UShaped, RadiusMm: 1.5, WidthMm: 3.0, DepthMm: 2.0));
            Assert.True(bulgeRes.Success);
            double volAfterBulge = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
            Assert.True(volAfterBulge < volBeforeBulge - 1.0, $"Expected bulge relief volume reduction: {volBeforeBulge} -> {volAfterBulge}");
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
        }
    }

    [Fact]
    public async Task LiveSolidEdge_Tier7Issue5_TabAndSlot_MultiBody()
    {
        if (!IsLiveEnabled) return;

        await using var backend = LiveTestBackendFactory.Create();
        await backend.ConnectAsync(launchIfNotRunning: true, visible: true);
        try
        {
            await backend.CreateNewSheetMetalAsync(thicknessMm: 2.0, bendRadiusMm: 2.0, kFactor: 0.33);
            await backend.AddContourFlangeAsync(new ContourFlangeRequest(
                [new Point2D(-50, 0), new Point2D(50, 0)], WidthMm: 100.0, BendRadiusMm: 2.0, Plane: StandardPlane.FrontXZ, Symmetric: true));
            var bb1 = await backend.GetBoundingBoxAsync();
            double plateTopZ = bb1.MaxMm.Z;

            await backend.AddBodyAsync("WallBody");
            await backend.AddContourFlangeAsync(new ContourFlangeRequest(
                [new Point2D(0, plateTopZ), new Point2D(0, plateTopZ + 40.0)], WidthMm: 80.0, BendRadiusMm: 2.0, Plane: StandardPlane.RightYZ, Symmetric: true));
            var tabEdge = (await backend.QueryEdgesAsync(geometryFilter: "Line", minLengthMm: 60.0))
                .First(e => Math.Abs(e.StartMm.Z - plateTopZ) < 0.2 && Math.Abs(e.EndMm.Z - plateTopZ) < 0.2);

            await backend.ActivateBodyAsync("1");
            double slotVolBefore = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
            var slotFace = (await backend.QueryFacesAsync("Planar"))
                .First(f => Math.Abs(f.MinMm.Z - plateTopZ) < 0.2 && Math.Abs(f.MaxMm.Z - plateTopZ) < 0.2 && f.AreaSquareMm > 5000);
            await backend.ActivateBodyAsync("2");
            double tabVolBefore = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;

            var tsRes = await backend.AddTabAndSlotAsync(new TabAndSlotRequest(
                tabEdge.Index, slotFace.Index,
                NumberOfTabs: 3, TabLengthMm: 12.0, TabSpacingMm: 20.0,
                StartOffsetMm: 10.0, EndOffsetMm: 10.0, TabHeightMm: 2.0,
                SlotLengthGapMm: 0.5, SlotWidthGapMm: 0.5, SlotDepthGapMm: 0.5,
                TabBodyNameOrIndex: "2", SlotBodyNameOrIndex: "1"));
            Assert.True(tsRes.Success);
            Assert.Contains("3 tab(s)", tsRes.Message);
            // Analytical multi-body conservation check: GetMassPropertiesAsync reports combined volume:
            //   +3 tabs (12 * 2 * 2 = +144 mm³) - 3 slots (13 * 3 * 2 = -234 mm³) = -90.0 mm³ net!
            double combinedVolAfter = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
            double netDelta = combinedVolAfter - tabVolBefore;
            Assert.True(Math.Abs(netDelta - (-90.0)) < 5.0,
                $"Expected analytical net Tab+Slot volume delta ~-90.0 mm³ (+144 tabs - 234 slots), got {netDelta:F2} mm³ ({tabVolBefore} -> {combinedVolAfter})");
            _ = slotVolBefore;
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
        }
    }

    [Fact]
    public async Task LiveSolidEdge_Tier7Issue5_RipEdges_ConvertToSheetMetal_And_FlatPatternModel()
    {
        if (!IsLiveEnabled) return;

        string tmpDir = Path.Combine(Path.GetTempPath(), $"se_t7_i5_conv_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);

        await using var backend = LiveTestBackendFactory.Create();
        await backend.ConnectAsync(launchIfNotRunning: true, visible: true);
        try
        {
            await backend.CreateNewSheetMetalAsync(thicknessMm: 2.0, bendRadiusMm: 2.0, kFactor: 0.33);
            // Build 80x60x30 hollow open-top box with 2mm uniform wall thickness
            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(80, 60, 30, StandardPlane.TopXY, PlaneOffsetMm: 0));
            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(76, 56, 28, StandardPlane.TopXY, PlaneOffsetMm: 2.0, IsCutout: true));

            // Rip the 4 outer vertical corner edges (dz > 29 mm, dxy < 0.1 mm)
            var vertEdges = (await backend.QueryEdgesAsync(minLengthMm: 29.0))
                .Where(e => Math.Abs(e.EndMm.Z - e.StartMm.Z) > 29.0 &&
                            Math.Abs(e.EndMm.X - e.StartMm.X) < 0.1 &&
                            Math.Abs(e.EndMm.Y - e.StartMm.Y) < 0.1)
                .ToList();
            Assert.Equal(4, vertEdges.Count);

            var ripRes = await backend.AddRipEdgesAsync(new RipEdgesRequest(vertEdges.Select(e => e.Index).ToList()));
            Assert.True(ripRes.Success);

            var botFace = (await backend.QueryFacesAsync("Planar"))
                .First(f => Math.Abs(f.MinMm.Z) < 0.1 && Math.Abs(f.MaxMm.Z) < 0.1);
            var convRes = await backend.ConvertToSheetMetalAsync(new ConvertToSheetMetalRequest(botFace.Index));
            Assert.True(convRes.Success);
            var bends = await backend.GetSheetMetalBendTableAsync();
            Assert.Equal(4, bends.BendCount);

            // ManageFlatPattern full lifecycle
            var created = await backend.ManageFlatPatternAsync(new FlatPatternRequest(FlatPatternAction.Create));
            Assert.True(created.HasFlatPatternModel);
            Assert.Equal(1, created.FlatPatternCount);
            Assert.True(created.CutSizeXMm > 100, $"Expected unfolded cut size X > 100 mm, got {created.CutSizeXMm}");
            Assert.True(created.CutSizeYMm > 80, $"Expected unfolded cut size Y > 80 mm, got {created.CutSizeYMm}");

            var limits = await backend.ManageFlatPatternAsync(new FlatPatternRequest(
                FlatPatternAction.SetCutSizeLimits, MaxCutSizeXMm: 50.0, MaxCutSizeYMm: 50.0, ShowRangeBox: true, AlarmOnX: true, AlarmOnY: true));
            Assert.True(limits.CutSizeViolation);
            Assert.Equal(50.0, limits.MaxCutSizeXMm);
            Assert.Equal(50.0, limits.MaxCutSizeYMm);

            var updated = await backend.ManageFlatPatternAsync(new FlatPatternRequest(FlatPatternAction.Update));
            Assert.True(updated.HasFlatPatternModel);

            var flatView = await backend.ManageFlatPatternAsync(new FlatPatternRequest(FlatPatternAction.ActivateFlat));
            Assert.True(flatView.IsActive);

            var formedView = await backend.ManageFlatPatternAsync(new FlatPatternRequest(FlatPatternAction.ActivateFormed));
            Assert.False(formedView.IsActive);

            string dxfPath = Path.Combine(tmpDir, "converted_box.dxf");
            var dxfRes = await backend.ExportFlatPatternDxfAsync(dxfPath);
            Assert.True(dxfRes.FileSizeBytes > 0);

            var deleted = await backend.ManageFlatPatternAsync(new FlatPatternRequest(FlatPatternAction.Delete));
            Assert.Equal(0, deleted.FlatPatternCount);
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
            LiveTestCleanup.DeleteDirectoryBestEffort(tmpDir);
        }
    }
}
