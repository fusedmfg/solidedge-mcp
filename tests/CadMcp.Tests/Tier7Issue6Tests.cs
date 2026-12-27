using System.Reflection;
using CadMcp.Core.Models;
using CadMcp.Server.Tools;
using CadMcp.Tests.ModelLibrary;
using ModelContextProtocol.Server;
using Xunit;

namespace CadMcp.Tests;

[Collection("SolidEdgeLive")]
public sealed class Tier7Issue6Tests
{
    private static bool IsLiveEnabled =>
        string.Equals(Environment.GetEnvironmentVariable("SOLIDEDGE_LIVE_TESTS"), "1", StringComparison.Ordinal);

    // =========================================================================
    // Headless Unit Tests (always run)
    // =========================================================================

    [Fact]
    public void ServerAssembly_ExposesAllExpectedTier7Issue6Tools()
    {
        var toolNames = typeof(PlasticMoldTools).Assembly
            .GetTypes()
            .Where(t => t.GetCustomAttribute<McpServerToolTypeAttribute>() is not null)
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
            .Select(m => m.GetCustomAttribute<McpServerToolAttribute>()?.Name)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .ToHashSet(StringComparer.Ordinal);

        string[] expected =
        [
            "cad_replace_face",
            "cad_redefine_face",
            "cad_resize_holes",
            "cad_resize_rounds",
            "cad_resize_bends",
            "cad_delete_holes",
            "cad_delete_blends",
            "cad_delete_region",
            "cad_offset_edge",
            "cad_manage_live_section",
            "cad_add_mounting_boss",
            "cad_add_vent",
            "cad_add_lip",
            "cad_add_emboss",
            "cad_add_enclosure",
            "cad_add_parting_surface",
            "cad_add_parting_split"
        ];

        foreach (string name in expected)
            Assert.Contains(name, toolNames);

        Assert.True(toolNames.Count >= 246, $"Expected at least 246 MCP tools, found {toolNames.Count}.");
    }

    [Theory]
    [InlineData("Natural", RedefineFaceTangencyType.Natural)]
    [InlineData("tangentcontinuous", RedefineFaceTangencyType.TangentContinuous)]
    [InlineData("CurvatureContinuous", RedefineFaceTangencyType.CurvatureContinuous)]
    [InlineData("NormalToPlane", RedefineFaceTangencyType.NormalToPlane)]
    public void EnumParser_RedefineFaceTangencyType_Valid(string raw, RedefineFaceTangencyType expected) =>
        Assert.Equal(expected, EnumParser.ParseStrict<RedefineFaceTangencyType>(raw, "tangencyType"));

    [Theory]
    [InlineData("Minimal", RedefineFacePatchTopology.Minimal)]
    [InlineData("single", RedefineFacePatchTopology.Single)]
    [InlineData("Multiple", RedefineFacePatchTopology.Multiple)]
    public void EnumParser_RedefineFacePatchTopology_Valid(string raw, RedefineFacePatchTopology expected) =>
        Assert.Equal(expected, EnumParser.ParseStrict<RedefineFacePatchTopology>(raw, "patchTopology"));

    [Theory]
    [InlineData("ThroughAll", ResizeHoleExtentType.ThroughAll)]
    [InlineData("finite", ResizeHoleExtentType.Finite)]
    [InlineData("None", ResizeHoleExtentType.None)]
    public void EnumParser_ResizeHoleExtentType_Valid(string raw, ResizeHoleExtentType expected) =>
        Assert.Equal(expected, EnumParser.ParseStrict<ResizeHoleExtentType>(raw, "extentType"));

    [Theory]
    [InlineData("FeaturesOnly", DeleteHoleType.FeaturesOnly)]
    [InlineData("cylindersandconesonly", DeleteHoleType.CylindersAndConesOnly)]
    [InlineData("All", DeleteHoleType.All)]
    public void EnumParser_DeleteHoleType_Valid(string raw, DeleteHoleType expected) =>
        Assert.Equal(expected, EnumParser.ParseStrict<DeleteHoleType>(raw, "holeType"));

    [Theory]
    [InlineData("List", LiveSectionAction.List)]
    [InlineData("add", LiveSectionAction.Add)]
    [InlineData("DELETE", LiveSectionAction.Delete)]
    public void EnumParser_LiveSectionAction_Valid(string raw, LiveSectionAction expected) =>
        Assert.Equal(expected, EnumParser.ParseStrict<LiveSectionAction>(raw, "action"));

    [Theory]
    [InlineData("ThroughAll", VentExtentType.ThroughAll)]
    [InlineData("finite", VentExtentType.Finite)]
    [InlineData("ThroughNext", VentExtentType.ThroughNext)]
    public void EnumParser_VentExtentType_Valid(string raw, VentExtentType expected) =>
        Assert.Equal(expected, EnumParser.ParseStrict<VentExtentType>(raw, "extentType"));

    [Theory]
    [InlineData("Lip", LipFeatureType.Lip)]
    [InlineData("groove", LipFeatureType.Groove)]
    public void EnumParser_LipFeatureType_Valid(string raw, LipFeatureType expected) =>
        Assert.Equal(expected, EnumParser.ParseStrict<LipFeatureType>(raw, "lipType"));

    [Theory]
    [InlineData("Box", EnclosureShapeType.Box)]
    [InlineData("insidecylinder", EnclosureShapeType.InsideCylinder)]
    [InlineData("OutsideCylinder", EnclosureShapeType.OutsideCylinder)]
    public void EnumParser_EnclosureShapeType_Valid(string raw, EnclosureShapeType expected) =>
        Assert.Equal(expected, EnumParser.ParseStrict<EnclosureShapeType>(raw, "shapeType"));

    [Fact]
    public void EnumParser_RejectsInvalidValuesAndNumericStrings()
    {
        Assert.Throws<ArgumentException>(() => EnumParser.ParseStrict<RedefineFaceTangencyType>("BadValue", "tangencyType"));
        Assert.Throws<ArgumentException>(() => EnumParser.ParseStrict<RedefineFacePatchTopology>("99", "patchTopology"));
        Assert.Throws<ArgumentException>(() => EnumParser.ParseStrict<ResizeHoleExtentType>("1", "extentType"));
        Assert.Throws<ArgumentException>(() => EnumParser.ParseStrict<DeleteHoleType>("None", "holeType"));
        Assert.Throws<ArgumentException>(() => EnumParser.ParseStrict<LiveSectionAction>("Rename", "action"));
        Assert.Throws<ArgumentException>(() => EnumParser.ParseStrict<VentExtentType>("2", "extentType"));
        Assert.Throws<ArgumentException>(() => EnumParser.ParseStrict<LipFeatureType>("Snap", "lipType"));
        Assert.Throws<ArgumentException>(() => EnumParser.ParseStrict<EnclosureShapeType>("Sphere", "shapeType"));
    }

    [Fact]
    public async Task SolidEdgeBackend_ValidatesAllTier7Issue6InputsBeforeSta()
    {
        await using var backend = LiveTestBackendFactory.Create();

        // ReplaceFace
        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.ReplaceFaceAsync(null!));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.ReplaceFaceAsync(new ReplaceFaceRequest(0, StandardPlane.TopXY)));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.ReplaceFaceAsync(new ReplaceFaceRequest(1)));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.ReplaceFaceAsync(new ReplaceFaceRequest(1, StandardPlane.TopXY, ConstructionSurfaceIndex: 1)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.ReplaceFaceAsync(new ReplaceFaceRequest(1, StandardPlane.TopXY, double.NaN)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.ReplaceFaceAsync(new ReplaceFaceRequest(1, ConstructionSurfaceIndex: 0)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.ReplaceFaceAsync(new ReplaceFaceRequest(1, ConstructionSurfaceIndex: 1, ConstructionFaceIndex: 0)));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.ReplaceFaceAsync(new ReplaceFaceRequest(1, StandardPlane.TopXY, ConstructionSurfaceCollection: "ExtrudedSurfaces")));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.ReplaceFaceAsync(new ReplaceFaceRequest(1, ConstructionSurfaceIndex: 1, ConstructionSurfaceCollection: "BogusCollection")));

        // RedefineFace
        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.RedefineFaceAsync(null!));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.RedefineFaceAsync(new RedefineFaceRequest([])));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.RedefineFaceAsync(new RedefineFaceRequest([1, 1])));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.RedefineFaceAsync(new RedefineFaceRequest([1], BoundaryEdgeIndices: [])));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.RedefineFaceAsync(new RedefineFaceRequest([1], BoundaryEdgeIndices: [2, 2])));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.RedefineFaceAsync(new RedefineFaceRequest([1], BoundaryEdgeIndices: [0])));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.RedefineFaceAsync(new RedefineFaceRequest([1], TangencyType: (RedefineFaceTangencyType)99)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.RedefineFaceAsync(new RedefineFaceRequest([1], PatchTopology: (RedefineFacePatchTopology)99)));

        // ResizeHoles
        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.ResizeHolesAsync(null!));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.ResizeHolesAsync(new ResizeHolesRequest([], 10)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.ResizeHolesAsync(new ResizeHolesRequest([1], 0)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.ResizeHolesAsync(new ResizeHolesRequest([1], double.PositiveInfinity)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.ResizeHolesAsync(new ResizeHolesRequest([1], 10, (ResizeHoleExtentType)99)));

        // ResizeRounds
        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.ResizeRoundsAsync(null!));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.ResizeRoundsAsync(new ResizeRoundsRequest([], 5)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.ResizeRoundsAsync(new ResizeRoundsRequest([1], -2)));

        // ResizeBends
        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.ResizeBendsAsync(null!));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.ResizeBendsAsync(new ResizeBendsRequest([], 4)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.ResizeBendsAsync(new ResizeBendsRequest([1], double.NaN)));

        // DeleteHoles
        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.DeleteHolesAsync(null!));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.DeleteHolesAsync(new DeleteHolesRequest()));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.DeleteHolesAsync(new DeleteHolesRequest(FaceIndex: 1, ThresholdDiameterMm: 12)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.DeleteHolesAsync(new DeleteHolesRequest(FaceIndex: 0)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.DeleteHolesAsync(new DeleteHolesRequest(ThresholdDiameterMm: -1)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.DeleteHolesAsync(new DeleteHolesRequest(FaceIndex: 1, HoleType: (DeleteHoleType)99)));

        // DeleteBlend
        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.DeleteBlendAsync(null!));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.DeleteBlendAsync(new DeleteBlendRequest(0)));

        // DeleteRegion
        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.DeleteRegionAsync(null!));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.DeleteRegionAsync(new DeleteRegionRequest(0, 1)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.DeleteRegionAsync(new DeleteRegionRequest(1, 0)));

        // OffsetEdge
        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.OffsetEdgeAsync(null!));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.OffsetEdgeAsync(new OffsetEdgeRequest(0, 1, 5)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.OffsetEdgeAsync(new OffsetEdgeRequest(1, 0, 5)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.OffsetEdgeAsync(new OffsetEdgeRequest(1, 1, 0)));

        // ManageLiveSection
        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.ManageLiveSectionAsync(null!));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.ManageLiveSectionAsync(new LiveSectionRequest((LiveSectionAction)99)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.ManageLiveSectionAsync(new LiveSectionRequest(LiveSectionAction.Add, PlaneOffsetMm: double.NaN)));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.ManageLiveSectionAsync(new LiveSectionRequest(LiveSectionAction.Delete)));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.ManageLiveSectionAsync(new LiveSectionRequest(LiveSectionAction.Delete, NameOrIndex: "   ")));

        // AddMountingBoss
        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.AddMountingBossAsync(null!));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddMountingBossAsync(new MountingBossRequest([], 12)));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddMountingBossAsync(new MountingBossRequest([null!], 12)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddMountingBossAsync(new MountingBossRequest([new Point2D(double.NaN, 0)], 12)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddMountingBossAsync(new MountingBossRequest([new Point2D(0, 0)], 0)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddMountingBossAsync(new MountingBossRequest([new Point2D(0, 0)], 12, MountingHoleEnabled: true, MountingHoleDiameterMm: 12)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddMountingBossAsync(new MountingBossRequest([new Point2D(0, 0)], 12, RibsEnabled: true, NumberOfRibs: 0)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddMountingBossAsync(new MountingBossRequest([new Point2D(0, 0)], 12, DraftEnabled: true, DraftAngleDeg: 0)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddMountingBossAsync(new MountingBossRequest([new Point2D(0, 0)], 12, RoundEnabled: true, RoundRadiusMm: -1)));

        // AddVent
        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.AddVentAsync(null!));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddVentAsync(new VentRequest("Triangle", DiameterMm: 30)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddVentAsync(new VentRequest("Circle")));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddVentAsync(new VentRequest("Rectangle", WidthMm: 40)));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddVentAsync(new VentRequest("Polygon", PolygonPointsMm: [new Point2D(0, 0), new Point2D(10, 0)])));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddVentAsync(new VentRequest("Circle", DiameterMm: 40, ExtentType: VentExtentType.Finite)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddVentAsync(new VentRequest("Circle", DiameterMm: 40, RibsMm: [new LineSegment2D(new Point2D(-20, 0), new Point2D(20, 0))])));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddVentAsync(new VentRequest("Circle", DiameterMm: 40, RibsMm: [new LineSegment2D(new Point2D(-20, 0), new Point2D(20, 0))], RibThicknessMm: 2, RibDepthMm: 4, RibOffsetMm: double.NaN)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddVentAsync(new VentRequest("Circle", DiameterMm: 40, RibsMm: [new LineSegment2D(new Point2D(-20, 0), new Point2D(20, 0))], RibThicknessMm: 2, RibDepthMm: 4, RibExtensionMm: double.PositiveInfinity)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddVentAsync(new VentRequest("Circle", DiameterMm: 40, SparCirclesMm: [new Circle2D(0, 0, 20)])));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddVentAsync(new VentRequest("Circle", DiameterMm: 40, SparLinesMm: [new LineSegment2D(new Point2D(0, 0), new Point2D(0, 0))], SparThicknessMm: 2, SparDepthMm: 4)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddVentAsync(new VentRequest("Circle", DiameterMm: 40, DraftEnabled: true, DraftAngleDeg: 50)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddVentAsync(new VentRequest("Circle", DiameterMm: 40, RoundEnabled: true, RoundRadiusMm: 0)));

        // AddLip
        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.AddLipAsync(null!));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddLipAsync(new LipRequest([], 1, 2, 2, 3)));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddLipAsync(new LipRequest([1], 2, 2, 2, 3)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddLipAsync(new LipRequest([1], 1, 2, 0, 3)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddLipAsync(new LipRequest([1], 1, 2, 2, -1)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddLipAsync(new LipRequest([1], 1, 2, 2, 3, (LipFeatureType)99)));

        // AddEmboss
        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.AddEmbossAsync(null!));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddEmbossAsync(new EmbossRequest("", ["2"])));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddEmbossAsync(new EmbossRequest("1", [])));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddEmbossAsync(new EmbossRequest("1", ["  "])));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddEmbossAsync(new EmbossRequest("1", ["2"], ClearanceMm: -0.1)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddEmbossAsync(new EmbossRequest("1", ["2"], ThicknessMm: 0)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddEmbossAsync(new EmbossRequest("1", ["2"], AddDieRounding: true, DieRadiusMm: 0)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddEmbossAsync(new EmbossRequest("1", ["2"], AddPunchCornerRounding: true, PunchSideRadiusMm: -1)));

        // AddEnclosure
        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.AddEnclosureAsync(null!));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddEnclosureAsync(new EnclosureRequest((EnclosureShapeType)99)));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddEnclosureAsync(new EnclosureRequest(BodyName: "  ")));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddEnclosureAsync(new EnclosureRequest(FaceIndices: [])));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddEnclosureAsync(new EnclosureRequest(FaceIndices: [1, 1])));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddEnclosureAsync(new EnclosureRequest(FaceIndices: [0])));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddEnclosureAsync(new EnclosureRequest(PlaneOffsetMm: double.NaN)));

        // AddPartingSurface
        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.AddPartingSurfaceAsync(null!));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddPartingSurfaceAsync(new PartingSurfaceRequest([])));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddPartingSurfaceAsync(new PartingSurfaceRequest([1], DistanceMm: 0)));

        // AddPartingSplit
        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.AddPartingSplitAsync(null!));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddPartingSplitAsync(new PartingSplitRequest([])));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddPartingSplitAsync(new PartingSplitRequest([1], PlaneOffsetMm: double.PositiveInfinity)));
    }

    [Fact]
    public async Task RecordingCadBackend_Tier7Issue6_RecordsAllCalls()
    {
        await using var backend = new RecordingCadBackend();
        await backend.CreateNewPartAsync();

        await backend.ReplaceFaceAsync(new ReplaceFaceRequest(1, StandardPlane.TopXY, 10));
        await backend.RedefineFaceAsync(new RedefineFaceRequest([1]));
        await backend.ResizeHolesAsync(new ResizeHolesRequest([2], 14));
        await backend.ResizeRoundsAsync(new ResizeRoundsRequest([3], 8));
        await backend.ResizeBendsAsync(new ResizeBendsRequest([4], 6));
        await backend.DeleteHolesAsync(new DeleteHolesRequest(FaceIndex: 2));
        await backend.DeleteBlendAsync(new DeleteBlendRequest(3));
        await backend.DeleteRegionAsync(new DeleteRegionRequest(5, 6));
        await backend.OffsetEdgeAsync(new OffsetEdgeRequest(1, 2, 5));
        await backend.ManageLiveSectionAsync(new LiveSectionRequest(LiveSectionAction.Add, StandardPlane.TopXY, 5));
        await backend.AddMountingBossAsync(new MountingBossRequest([new Point2D(0, 0)], 12));
        await backend.AddVentAsync(new VentRequest("Circle", DiameterMm: 40));
        await backend.AddLipAsync(new LipRequest([1, 2], 3, 4, 2, 3, LipFeatureType.Lip));
        await backend.AddEmbossAsync(new EmbossRequest("1", ["2"]));
        await backend.AddEnclosureAsync(new EnclosureRequest(EnclosureShapeType.Box, BodyName: "Enc1"));
        await backend.AddPartingSurfaceAsync(new PartingSurfaceRequest([1, 2], StandardPlane.TopXY, 15));
        await backend.AddPartingSplitAsync(new PartingSplitRequest([1], StandardPlane.TopXY));

        Assert.Contains("ReplaceFace(1)", backend.CallLog);
        Assert.Contains("RedefineFace(1,Natural,Single)", backend.CallLog);
        Assert.Contains("ResizeHoles(1,14)", backend.CallLog);
        Assert.Contains("ResizeRounds(1,8)", backend.CallLog);
        Assert.Contains("ResizeBends(1,6)", backend.CallLog);
        Assert.Contains("DeleteHoles(2)", backend.CallLog);
        Assert.Contains("DeleteBlend(3)", backend.CallLog);
        Assert.Contains("DeleteRegion(5,6)", backend.CallLog);
        Assert.Contains("OffsetEdge(1,2,5)", backend.CallLog);
        Assert.Contains("ManageLiveSection(Add)", backend.CallLog);
        Assert.Contains("AddMountingBoss(1,12)", backend.CallLog);
        Assert.Contains("AddVent(Circle,ThroughAll)", backend.CallLog);
        Assert.Contains("AddLip(Lip,2)", backend.CallLog);
        Assert.Contains("AddEmboss(1,1)", backend.CallLog);
        Assert.Contains("AddEnclosure(Box,Enc1)", backend.CallLog);
        Assert.Contains("AddPartingSurface(2,15)", backend.CallLog);
        Assert.Contains("AddPartingSplit(1)", backend.CallLog);
    }

    // =========================================================================
    // Live Solid Edge 2026 Integration Tests (SOLIDEDGE_LIVE_TESTS=1)
    // =========================================================================

    [Fact]
    public async Task LiveSolidEdge_Tier7Issue6_DirectEditing_ReplaceRedefineResizeDeleteOffsetLiveSection()
    {
        if (!IsLiveEnabled) return;

        await using var backend = LiveTestBackendFactory.Create();
        await backend.ConnectAsync(launchIfNotRunning: true, visible: true);
        try
        {
            // 1. Box 60x40x30 with Ø10 through hole and R4 top edge round
            await backend.CreateNewPartAsync();
            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(60, 40, 30, StandardPlane.TopXY));
            await backend.CreateHoleAsync(new HoleRequest(0, 0, 10, 30, ThroughAll: true));
            var topFrontEdge = (await backend.QueryEdgesAsync(geometryFilter: "Line", minLengthMm: 55.0))
                .First(e => Math.Abs(e.StartMm.Z - 30.0) < 0.2 && Math.Abs(e.EndMm.Z - 30.0) < 0.2 && Math.Abs(e.StartMm.Y - (-20.0)) < 0.2);
            await backend.FilletEdgesAsync([topFrontEdge.Index], 4.0);

            // ResizeHoles Ø10 -> Ø14
            double volBeforeHoleResize = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
            var holeFace = (await backend.QueryFacesAsync("Cylindrical"))
                .First(f => f.MaxMm.Z - f.MinMm.Z > 20.0);
            var resizeHoleRes = await backend.ResizeHolesAsync(new ResizeHolesRequest([holeFace.Index], 14.0));
            Assert.True(resizeHoleRes.Success);
            double volAfterHoleResize = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
            Assert.True(volAfterHoleResize < volBeforeHoleResize - 1000.0, $"Expected hole resize volume drop: {volBeforeHoleResize} -> {volAfterHoleResize}");

            // ResizeRounds R4 -> R8
            double volBeforeRoundResize = volAfterHoleResize;
            var roundFace = (await backend.QueryFacesAsync("Cylindrical"))
                .First(f => f.MaxMm.Z - f.MinMm.Z < 10.0);
            var resizeRoundRes = await backend.ResizeRoundsAsync(new ResizeRoundsRequest([roundFace.Index], 8.0));
            Assert.True(resizeRoundRes.Success);
            double volAfterRoundResize = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
            Assert.True(volAfterRoundResize < volBeforeRoundResize - 200.0, $"Expected round resize volume drop: {volBeforeRoundResize} -> {volAfterRoundResize}");

            // DeleteBlend
            double volBeforeDelBlend = volAfterRoundResize;
            roundFace = (await backend.QueryFacesAsync("Cylindrical"))
                .First(f => f.MaxMm.Z - f.MinMm.Z < 10.0);
            var delBlendRes = await backend.DeleteBlendAsync(new DeleteBlendRequest(roundFace.Index));
            Assert.True(delBlendRes.Success);
            double volAfterDelBlend = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
            Assert.True(volAfterDelBlend > volBeforeDelBlend + 200.0, $"Expected blend deletion volume increase: {volBeforeDelBlend} -> {volAfterDelBlend}");

            // DeleteHoles (by face)
            double volBeforeDelHole = volAfterDelBlend;
            holeFace = (await backend.QueryFacesAsync("Cylindrical"))
                .First(f => f.MaxMm.Z - f.MinMm.Z > 20.0);
            var delHoleRes = await backend.DeleteHolesAsync(new DeleteHolesRequest(FaceIndex: holeFace.Index));
            Assert.True(delHoleRes.Success);
            double volAfterDelHole = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
            Assert.True(volAfterDelHole > volBeforeDelHole + 3000.0, $"Expected hole deletion volume increase: {volBeforeDelHole} -> {volAfterDelHole}");

            // Add another hole and delete by threshold
            await backend.CreateHoleAsync(new HoleRequest(0, 0, 8, 30, ThroughAll: true));
            double volWithSmallHole = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
            var delHoleThresh = await backend.DeleteHolesAsync(new DeleteHolesRequest(ThresholdDiameterMm: 10.0, HoleType: DeleteHoleType.All));
            Assert.True(delHoleThresh.Success);
            double volAfterThresh = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
            Assert.True(volAfterThresh > volWithSmallHole + 1000.0);

            // ReplaceFace with RefPlane offset (+5 mm)
            var topFace = (await backend.QueryFacesAsync("Planar"))
                .First(f => Math.Abs(f.MinMm.Z - 30.0) < 0.2 && Math.Abs(f.MaxMm.Z - 30.0) < 0.2);
            var rfPlaneRes = await backend.ReplaceFaceAsync(new ReplaceFaceRequest(topFace.Index, StandardPlane.TopXY, 35.0));
            Assert.True(rfPlaneRes.Success);
            double volAfterRfPlane = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
            Assert.True(Math.Abs(volAfterRfPlane - 84000.0) < 100.0, $"Expected volume ~84,000 mm³ after ReplaceFace to Z=35, got {volAfterRfPlane}");

            // ReplaceFace with tilted ExtrudedSurface
            await backend.CreateExtrudedSurfaceAsync(
                [new Point2D(-40, 38), new Point2D(40, 42)],
                depthMm: 60.0,
                plane: StandardPlane.FrontXZ,
                planeOffsetMm: -30.0,
                direction: ExtrudeDirection.Positive);
            topFace = (await backend.QueryFacesAsync("Planar"))
                .First(f => Math.Abs(f.MinMm.Z - 35.0) < 0.2 && Math.Abs(f.MaxMm.Z - 35.0) < 0.2);
            var rfSurfRes = await backend.ReplaceFaceAsync(new ReplaceFaceRequest(topFace.Index, ConstructionSurfaceIndex: 1, ConstructionFaceIndex: 1, ConstructionSurfaceCollection: "ExtrudedSurfaces"));
            Assert.True(rfSurfRes.Success);
            double volAfterRfSurf = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
            Assert.True(volAfterRfSurf > volAfterRfPlane + 5000.0, $"Expected volume gain after tilted surface ReplaceFace: {volAfterRfPlane} -> {volAfterRfSurf}");

            // RedefineFace on top face (auto-collect boundary edges)
            int featuresBeforeRedef = (await backend.ListFeaturesAsync()).Count;
            topFace = (await backend.QueryFacesAsync("Planar"))
                .OrderByDescending(f => f.MaxMm.Z)
                .First();
            var redefRes = await backend.RedefineFaceAsync(new RedefineFaceRequest([topFace.Index], TangencyType: RedefineFaceTangencyType.Natural, PatchTopology: RedefineFacePatchTopology.Single));
            Assert.True(redefRes.Success);
            int featuresAfterRedef = (await backend.ListFeaturesAsync()).Count;
            Assert.True(featuresAfterRedef > featuresBeforeRedef, $"Expected feature count to increase after RedefineFace ({featuresBeforeRedef} -> {featuresAfterRedef}).");

            // OffsetEdge on an edge of the bottom face
            var botFace = (await backend.QueryFacesAsync("Planar"))
                .First(f => Math.Abs(f.MinMm.Z) < 0.2 && Math.Abs(f.MaxMm.Z) < 0.2);
            var botEdge = (await backend.QueryEdgesAsync(geometryFilter: "Line", minLengthMm: 55.0))
                .First(e => Math.Abs(e.StartMm.Z) < 0.2 && Math.Abs(e.EndMm.Z) < 0.2);
            var offsetEdgeRes = await backend.OffsetEdgeAsync(new OffsetEdgeRequest(botEdge.Index, botFace.Index, 5.0));
            Assert.True(offsetEdgeRes.Success);
            Assert.Contains("total offset edges: 1", offsetEdgeRes.Message);

            // ResizeBends must reject Part documents
            await Assert.ThrowsAsync<InvalidOperationException>(() => backend.ResizeBendsAsync(new ResizeBendsRequest([1], 5.0)));
            await backend.CloseDocumentAsync(saveChanges: false, forceDiscard: true);

            // 2. DeleteRegion on a cylindrical boss
            await backend.CreateNewPartAsync();
            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(60, 40, 20, StandardPlane.TopXY));
            double volBase = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
            await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(16, 12, Plane: StandardPlane.TopXY, PlaneOffsetMm: 20));
            double volWithBoss = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
            Assert.True(volWithBoss > volBase + 2000.0);
            var bossCylFace = (await backend.QueryFacesAsync("Cylindrical")).First();
            var bossBaseEdge = (await backend.QueryEdgesAsync(geometryFilter: "Circle"))
                .First(e => Math.Abs(e.StartMm.Z - 20.0) < 0.2 && Math.Abs(e.EndMm.Z - 20.0) < 0.2);
            var delRegRes = await backend.DeleteRegionAsync(new DeleteRegionRequest(bossBaseEdge.Index, bossCylFace.Index));
            Assert.True(delRegRes.Success);
            double volAfterDelReg = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
            Assert.True(Math.Abs(volAfterDelReg - volBase) < 50.0, $"Expected DeleteRegion to restore base volume {volBase}, got {volAfterDelReg}");

            // ManageLiveSection(Add) must reject Ordered mode
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                backend.ManageLiveSectionAsync(new LiveSectionRequest(LiveSectionAction.Add, StandardPlane.TopXY, 10.0)));

            // 3. ManageLiveSection (Synchronous mode required) + OffsetEdge in Sync mode with ReverseDirection
            var mvRes = await backend.MoveToSynchronousAsync();
            Assert.True(mvRes.Success);
            var lsAdd = await backend.ManageLiveSectionAsync(new LiveSectionRequest(LiveSectionAction.Add, StandardPlane.TopXY, 10.0));
            Assert.Equal(1, lsAdd.Count);
            var lsList = await backend.ManageLiveSectionAsync(new LiveSectionRequest(LiveSectionAction.List));
            Assert.Equal(1, lsList.Count);
            var lsDel = await backend.ManageLiveSectionAsync(new LiveSectionRequest(LiveSectionAction.Delete, NameOrIndex: lsList.Sections[0].Name));
            Assert.Equal(0, lsDel.Count);
            var syncBotFace = (await backend.QueryFacesAsync("Planar"))
                .First(f => Math.Abs(f.MinMm.Z) < 0.2 && Math.Abs(f.MaxMm.Z) < 0.2);
            var syncBotEdge = (await backend.QueryEdgesAsync(geometryFilter: "Line", minLengthMm: 55.0))
                .First(e => Math.Abs(e.StartMm.Z) < 0.2 && Math.Abs(e.EndMm.Z) < 0.2);
            var syncOffsetRes = await backend.OffsetEdgeAsync(new OffsetEdgeRequest(syncBotEdge.Index, syncBotFace.Index, 3.0, ReverseDirection: true));
            Assert.True(syncOffsetRes.Success);
            Assert.Contains("total offset edges: 1", syncOffsetRes.Message);
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
        }
    }

    [Fact]
    public async Task LiveSolidEdge_Tier7Issue6_ResizeBends_SheetMetal()
    {
        if (!IsLiveEnabled) return;

        await using var backend = LiveTestBackendFactory.Create();
        await backend.ConnectAsync(launchIfNotRunning: true, visible: true);
        try
        {
            await backend.CreateNewSheetMetalAsync(thicknessMm: 2.0, bendRadiusMm: 2.0, kFactor: 0.33);
            await backend.AddSheetMetalTabAsync(80, 60, thicknessMm: 2.0);
            var topEdge = (await backend.QueryEdgesAsync(geometryFilter: "Line", minLengthMm: 70.0))
                .First(e => Math.Abs(e.StartMm.Z - 2.0) < 0.2 && Math.Abs(e.EndMm.Z - 2.0) < 0.2);
            await backend.AddMultiEdgeFlangeAsync(new MultiEdgeFlangeRequest([topEdge.Index], LengthMm: 25.0));

            double volBefore = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
            var bendFace = (await backend.QueryFacesAsync("Cylindrical")).First();
            var rbRes = await backend.ResizeBendsAsync(new ResizeBendsRequest([bendFace.Index], 6.0));
            Assert.True(rbRes.Success);
            Assert.Contains("R6.00", rbRes.Message);
            var rbJson = System.Text.Json.JsonSerializer.Serialize(rbRes.Details);
            Assert.Contains("\"ReadbackVerified\":true", rbJson);
            double volAfter = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
            Assert.True(Math.Abs(volAfter - volBefore) > 20.0, $"Expected bend resize volume delta: {volBefore} -> {volAfter}");
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
        }
    }

    [Fact]
    public async Task LiveSolidEdge_Tier7Issue6_PlasticFeatures_MountingBossVentLipEmboss()
    {
        if (!IsLiveEnabled) return;

        await using var backend = LiveTestBackendFactory.Create();
        await backend.ConnectAsync(launchIfNotRunning: true, visible: true);
        try
        {
            // 1. MountingBoss (hole + 4 ribs + draft + round)
            await backend.CreateNewPartAsync();
            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(80, 80, 5, StandardPlane.TopXY));
            double volPlate = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
            var mbRes = await backend.AddMountingBossAsync(new MountingBossRequest(
                [new Point2D(0, 0)],
                BossDiameterMm: 12.0,
                Plane: StandardPlane.TopXY,
                PlaneOffsetMm: 25.0,
                MountingHoleEnabled: true,
                MountingHoleDiameterMm: 5.0,
                MountingHoleDepthMm: 15.0,
                RibsEnabled: true,
                NumberOfRibs: 4,
                RibThicknessMm: 2.0,
                RibOffsetMm: 2.0,
                RibExtentMm: 8.0,
                DraftEnabled: true,
                DraftAngleDeg: 2.0,
                RoundEnabled: true,
                RoundRadiusMm: 1.0));
            Assert.True(mbRes.Success);
            double volAfterMb = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
            Assert.True(volAfterMb > volPlate + 2000.0, $"Expected MountingBoss volume gain > 2000 mm³: {volPlate} -> {volAfterMb}");
            await backend.CloseDocumentAsync(saveChanges: false, forceDiscard: true);

            // 2a. Vent ThroughAll (Circle + 2 cross ribs + circular spar)
            await backend.CreateNewPartAsync();
            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(80, 80, 4, StandardPlane.TopXY));
            double volVentPlate = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
            var ventThroughRes = await backend.AddVentAsync(new VentRequest(
                "Circle",
                Plane: StandardPlane.TopXY,
                PlaneOffsetMm: 4.0,
                ExtentType: VentExtentType.ThroughAll,
                DiameterMm: 50.0,
                RibsMm:
                [
                    new LineSegment2D(new Point2D(-26, 0), new Point2D(26, 0)),
                    new LineSegment2D(new Point2D(0, -26), new Point2D(0, 26))
                ],
                RibThicknessMm: 2.0,
                RibDepthMm: 4.0,
                SparCirclesMm: [new Circle2D(0, 0, 24.0)],
                SparThicknessMm: 2.0,
                SparDepthMm: 4.0));
            Assert.True(ventThroughRes.Success);
            double volAfterVentThrough = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
            Assert.True(volAfterVentThrough < volVentPlate - 4000.0, $"Expected Vent ThroughAll volume drop: {volVentPlate} -> {volAfterVentThrough}");
            await backend.CloseDocumentAsync(saveChanges: false, forceDiscard: true);

            // 2b. Vent Finite (boundary only on thicker plate)
            await backend.CreateNewPartAsync();
            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(80, 80, 8, StandardPlane.TopXY));
            double volVentFinPlate = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
            var ventFinRes = await backend.AddVentAsync(new VentRequest(
                "Circle",
                Plane: StandardPlane.TopXY,
                PlaneOffsetMm: 8.0,
                ExtentType: VentExtentType.Finite,
                ExtentDepthMm: 4.0,
                DiameterMm: 40.0));
            Assert.True(ventFinRes.Success);
            double volAfterVentFin = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
            Assert.True(volAfterVentFin < volVentFinPlate - 4000.0, $"Expected Vent Finite volume drop: {volVentFinPlate} -> {volAfterVentFin}");
            await backend.CloseDocumentAsync(saveChanges: false, forceDiscard: true);

            // 3a. Lip on shelled box
            await backend.CreateNewPartAsync();
            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(80, 60, 30, StandardPlane.TopXY));
            var shellTop = (await backend.QueryFacesAsync("Planar"))
                .First(f => Math.Abs(f.MinMm.Z - 30.0) < 0.2 && Math.Abs(f.MaxMm.Z - 30.0) < 0.2);
            await backend.ShellBodyAsync(4.0, [shellTop.Index]);
            double volShell = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
            var capFace = (await backend.QueryFacesAsync("Planar"))
                .First(f => Math.Abs(f.MinMm.Z - 30.0) < 0.2 && Math.Abs(f.MaxMm.Z - 30.0) < 0.2);
            var sideFace = (await backend.QueryFacesAsync("Planar"))
                .First(f => Math.Abs(f.MinMm.Y - (-30.0)) < 0.2 && Math.Abs(f.MaxMm.Y - (-30.0)) < 0.2);
            var outerRimEdges = (await backend.QueryEdgesAsync(geometryFilter: "Line", minLengthMm: 55.0))
                .Where(e => Math.Abs(e.StartMm.Z - 30.0) < 0.2 && Math.Abs(e.EndMm.Z - 30.0) < 0.2 &&
                            (Math.Abs(e.StartMm.X - 40.0) < 0.2 || Math.Abs(e.StartMm.X - (-40.0)) < 0.2 ||
                             Math.Abs(e.StartMm.Y - 30.0) < 0.2 || Math.Abs(e.StartMm.Y - (-30.0)) < 0.2))
                .Select(e => e.Index)
                .ToList();
            Assert.Equal(4, outerRimEdges.Count);
            var lipRes = await backend.AddLipAsync(new LipRequest(outerRimEdges, sideFace.Index, capFace.Index, 2.0, 3.0, LipFeatureType.Lip));
            Assert.True(lipRes.Success);
            double volAfterLip = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
            Assert.True(volAfterLip > volShell + 1000.0, $"Expected Lip volume increase: {volShell} -> {volAfterLip}");
            await backend.CloseDocumentAsync(saveChanges: false, forceDiscard: true);

            // 3b. Groove on a fresh shelled box
            await backend.CreateNewPartAsync();
            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(80, 60, 30, StandardPlane.TopXY));
            var shellTopG = (await backend.QueryFacesAsync("Planar"))
                .First(f => Math.Abs(f.MinMm.Z - 30.0) < 0.2 && Math.Abs(f.MaxMm.Z - 30.0) < 0.2);
            await backend.ShellBodyAsync(4.0, [shellTopG.Index]);
            double volShellG = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
            var capFaceG = (await backend.QueryFacesAsync("Planar"))
                .First(f => Math.Abs(f.MinMm.Z - 30.0) < 0.2 && Math.Abs(f.MaxMm.Z - 30.0) < 0.2);
            var sideFaceG = (await backend.QueryFacesAsync("Planar"))
                .First(f => Math.Abs(f.MinMm.Y - (-30.0)) < 0.2 && Math.Abs(f.MaxMm.Y - (-30.0)) < 0.2);
            var outerRimEdgesG = (await backend.QueryEdgesAsync(geometryFilter: "Line", minLengthMm: 55.0))
                .Where(e => Math.Abs(e.StartMm.Z - 30.0) < 0.2 && Math.Abs(e.EndMm.Z - 30.0) < 0.2 &&
                            (Math.Abs(e.StartMm.X - 40.0) < 0.2 || Math.Abs(e.StartMm.X - (-40.0)) < 0.2 ||
                             Math.Abs(e.StartMm.Y - 30.0) < 0.2 || Math.Abs(e.StartMm.Y - (-30.0)) < 0.2))
                .Select(e => e.Index)
                .ToList();
            var grooveRes = await backend.AddLipAsync(new LipRequest(outerRimEdgesG, sideFaceG.Index, capFaceG.Index, 2.0, 3.0, LipFeatureType.Groove));
            Assert.True(grooveRes.Success);
            double volAfterGroove = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
            Assert.True(volAfterGroove < volShellG - 500.0, $"Expected Groove volume reduction: {volShellG} -> {volAfterGroove}");
            await backend.CloseDocumentAsync(saveChanges: false, forceDiscard: true);

            // 4. Emboss (target plate + cylindrical punch tool body)
            await backend.CreateNewPartAsync();
            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(80, 80, 3, StandardPlane.TopXY));
            double volTargetBefore = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
            await backend.AddBodyAsync("PunchTool");
            await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(24, 10, Plane: StandardPlane.TopXY, PlaneOffsetMm: 1.0));
            var embRes = await backend.AddEmbossAsync(new EmbossRequest("1", ["2"], Thicken: true, FlipSide: false, ClearanceMm: 0.5, ThicknessMm: 2.0));
            Assert.True(embRes.Success);
            var bodies = await backend.ListBodiesAsync();
            double volTargetAfter = bodies[0].VolumeCubicMm;
            Assert.True(Math.Abs(volTargetAfter - volTargetBefore) > 50.0, $"Expected Emboss target body volume delta: {volTargetBefore} -> {volTargetAfter}");
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
        }
    }

    [Fact]
    public async Task LiveSolidEdge_Tier7Issue6_MoldAndEnclosure_PartingSurfacePartingSplitEnclosure()
    {
        if (!IsLiveEnabled) return;

        await using var backend = LiveTestBackendFactory.Create();
        await backend.ConnectAsync(launchIfNotRunning: true, visible: true);
        try
        {
            // 1. Box & OutsideCylinder Enclosures + PartingSurface
            await backend.CreateNewPartAsync();
            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(60, 40, 20, StandardPlane.TopXY));
            var topEdges = (await backend.QueryEdgesAsync(geometryFilter: "Line"))
                .Where(e => Math.Abs(e.StartMm.Z - 20.0) < 0.2 && Math.Abs(e.EndMm.Z - 20.0) < 0.2)
                .Select(e => e.Index)
                .ToList();
            Assert.Equal(4, topEdges.Count);
            var psRes = await backend.AddPartingSurfaceAsync(new PartingSurfaceRequest(topEdges, StandardPlane.TopXY, 15.0));
            Assert.True(psRes.Success);
            var surfs = await backend.ListConstructionSurfacesAsync();
            Assert.Contains(surfs, s => s.Collection == "PartingSurfaces" && s.FaceCount > 0);

            var encBox = await backend.AddEnclosureAsync(new EnclosureRequest(EnclosureShapeType.Box, StandardPlane.TopXY, BodyName: "EncBox"));
            Assert.True(encBox.Success);
            await backend.ActivateBodyAsync("1");
            var encCyl = await backend.AddEnclosureAsync(new EnclosureRequest(EnclosureShapeType.OutsideCylinder, StandardPlane.TopXY, BodyName: "EncCyl"));
            Assert.True(encCyl.Success);
            var bodies = await backend.ListBodiesAsync();
            Assert.True(bodies.Count >= 3);
            await backend.CloseDocumentAsync(saveChanges: false, forceDiscard: true);

            // 2. PartingSplit on horizontal cylinder split along TopXY (3 faces -> 4 faces)
            await backend.CreateNewPartAsync();
            await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(40, 60, Plane: StandardPlane.RightYZ));
            var facesBefore = await backend.QueryFacesAsync();
            Assert.Equal(3, facesBefore.Count);
            var cylFace = facesBefore.First(f => f.GeometryForm.Contains("Cylindrical", StringComparison.OrdinalIgnoreCase));
            var splitRes = await backend.AddPartingSplitAsync(new PartingSplitRequest([cylFace.Index], StandardPlane.TopXY));
            Assert.True(splitRes.Success);
            var facesAfter = await backend.QueryFacesAsync();
            Assert.Equal(4, facesAfter.Count);
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
        }
    }
}
