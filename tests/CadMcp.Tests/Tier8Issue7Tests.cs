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
public sealed class Tier8Issue7Tests
{
    private static bool IsLiveEnabled =>
        string.Equals(Environment.GetEnvironmentVariable("SOLIDEDGE_LIVE_TESTS"), "1", StringComparison.Ordinal);

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true
    };

    // =========================================================================
    // Headless Unit Tests (always run)
    // =========================================================================

    [Fact]
    public void ServerAssembly_ExposesAllExpectedTier8Issue7Tools()
    {
        var toolNames = typeof(AssemblyFeatureTools).Assembly
            .GetTypes()
            .Where(t => t.GetCustomAttribute<McpServerToolTypeAttribute>() is not null)
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
            .Select(m => m.GetCustomAttribute<McpServerToolAttribute>()?.Name)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .ToHashSet(StringComparer.Ordinal);

        string[] expected =
        [
            "cad_add_assembly_extruded_cutout",
            "cad_add_assembly_hole",
            "cad_add_assembly_revolved_cutout",
            "cad_add_assembly_extruded_protrusion",
            "cad_add_assembly_revolved_protrusion",
            "cad_pattern_assembly_feature",
            "cad_mirror_assembly_feature",
            "cad_list_assembly_features",
            "cad_manage_assembly_feature",
            "cad_manage_assembly_body"
        ];

        foreach (string name in expected)
            Assert.Contains(name, toolNames);

        Assert.True(toolNames.Count >= 266, $"Expected at least 266 MCP tools, found {toolNames.Count}.");
    }

    [Theory]
    [InlineData("Circle", AssemblyProfileShape.Circle)]
    [InlineData("rectangle", AssemblyProfileShape.Rectangle)]
    [InlineData("Polygon", AssemblyProfileShape.Polygon)]
    public void EnumParser_AssemblyProfileShape_Valid(string raw, AssemblyProfileShape expected) =>
        Assert.Equal(expected, EnumParser.ParseStrict<AssemblyProfileShape>(raw, "shape"));

    [Theory]
    [InlineData("Finite", AssemblyCutoutExtentType.Finite)]
    [InlineData("throughall", AssemblyCutoutExtentType.ThroughAll)]
    public void EnumParser_AssemblyCutoutExtentType_Valid(string raw, AssemblyCutoutExtentType expected) =>
        Assert.Equal(expected, EnumParser.ParseStrict<AssemblyCutoutExtentType>(raw, "extentType"));

    [Theory]
    [InlineData("Rectangular", AssemblyFeaturePatternMode.Rectangular)]
    [InlineData("circular", AssemblyFeaturePatternMode.Circular)]
    public void EnumParser_AssemblyFeaturePatternMode_Valid(string raw, AssemblyFeaturePatternMode expected) =>
        Assert.Equal(expected, EnumParser.ParseStrict<AssemblyFeaturePatternMode>(raw, "mode"));

    [Theory]
    [InlineData("Suppress", AssemblyFeatureAction.Suppress)]
    [InlineData("unsuppress", AssemblyFeatureAction.Unsuppress)]
    [InlineData("Delete", AssemblyFeatureAction.Delete)]
    [InlineData("Recompute", AssemblyFeatureAction.Recompute)]
    public void EnumParser_AssemblyFeatureAction_Valid(string raw, AssemblyFeatureAction expected) =>
        Assert.Equal(expected, EnumParser.ParseStrict<AssemblyFeatureAction>(raw, "action"));

    [Theory]
    [InlineData("List", AssemblyBodyAction.List)]
    [InlineData("setvisible", AssemblyBodyAction.SetVisible)]
    [InlineData("Mirror", AssemblyBodyAction.Mirror)]
    public void EnumParser_AssemblyBodyAction_Valid(string raw, AssemblyBodyAction expected) =>
        Assert.Equal(expected, EnumParser.ParseStrict<AssemblyBodyAction>(raw, "action"));

    [Theory]
    [InlineData("Regular", AssemblyHoleType.Regular)]
    [InlineData("counterbore", AssemblyHoleType.Counterbore)]
    [InlineData("Tapped", AssemblyHoleType.Tapped)]
    public void EnumParser_AssemblyHoleType_Valid(string raw, AssemblyHoleType expected) =>
        Assert.Equal(expected, EnumParser.ParseStrict<AssemblyHoleType>(raw, "holeType"));

    [Fact]
    public void EnumParser_RejectsInvalidAndNumericValues()
    {
        Assert.Throws<ArgumentException>(() => EnumParser.ParseStrict<AssemblyProfileShape>("0", "shape"));
        Assert.Throws<ArgumentException>(() => EnumParser.ParseStrict<AssemblyProfileShape>("Slot", "shape"));
        Assert.Throws<ArgumentException>(() => EnumParser.ParseStrict<AssemblyCutoutExtentType>("1", "extentType"));
        Assert.Throws<ArgumentException>(() => EnumParser.ParseStrict<AssemblyFeaturePatternMode>("Curve", "mode"));
        Assert.Throws<ArgumentException>(() => EnumParser.ParseStrict<AssemblyFeatureAction>("2", "action"));
        Assert.Throws<ArgumentException>(() => EnumParser.ParseStrict<AssemblyBodyAction>("Delete", "action"));
        Assert.Throws<ArgumentException>(() => EnumParser.ParseStrict<AssemblyHoleType>("3", "holeType"));
        Assert.Throws<ArgumentException>(() => EnumParser.ParseStrict<AssemblyHoleType>("Countersink", "holeType"));
    }

    [Theory]
    [InlineData(-1746885455, "AssemblyExtrudedCutout")]
    [InlineData(1541369857, "AssemblyExtrudedProtrusion")]
    [InlineData(1532784456, "AssemblyHole")]
    [InlineData(45018492, "AssemblyMirror")]
    [InlineData(-869608965, "AssemblyPattern")]
    [InlineData(339062508, "AssemblyRevolvedCutout")]
    [InlineData(2079590812, "AssemblyRevolvedProtrusion")]
    [InlineData(144813157, "AssemblySweptProtrusion")]
    [InlineData(483231468, "AssemblyThread")]
    public void SeConstants_FormatsAllAssemblyFeatureTypes(int code, string expected) =>
        Assert.Equal(expected, SeConstants.FormatFeatureType(code));

    [Fact]
    public async Task SolidEdgeBackend_ValidatesAllTier8Issue7InputsBeforeSta()
    {
        await using var backend = LiveTestBackendFactory.Create();
        Point2D[] tri = [new(10, 0), new(20, 0), new(15, 10)];

        // AddAssemblyExtrudedCutout
        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.AddAssemblyExtrudedCutoutAsync(null!));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddAssemblyExtrudedCutoutAsync(new AssemblyExtrudedCutoutRequest(Plane: (StandardPlane)99, DiameterMm: 10, DepthMm: 10)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddAssemblyExtrudedCutoutAsync(new AssemblyExtrudedCutoutRequest(PlaneOffsetMm: double.NaN, DiameterMm: 10, DepthMm: 10)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddAssemblyExtrudedCutoutAsync(new AssemblyExtrudedCutoutRequest(Shape: (AssemblyProfileShape)99, DiameterMm: 10, DepthMm: 10)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddAssemblyExtrudedCutoutAsync(new AssemblyExtrudedCutoutRequest(ExtentType: (AssemblyCutoutExtentType)99, DiameterMm: 10, DepthMm: 10)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddAssemblyExtrudedCutoutAsync(new AssemblyExtrudedCutoutRequest(Direction: (ExtrudeDirection)99, DiameterMm: 10, DepthMm: 10)));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddAssemblyExtrudedCutoutAsync(new AssemblyExtrudedCutoutRequest(Shape: AssemblyProfileShape.Circle, DiameterMm: null, DepthMm: 10)));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddAssemblyExtrudedCutoutAsync(new AssemblyExtrudedCutoutRequest(Shape: AssemblyProfileShape.Rectangle, WidthMm: 10, HeightMm: null, DepthMm: 10)));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddAssemblyExtrudedCutoutAsync(new AssemblyExtrudedCutoutRequest(Shape: AssemblyProfileShape.Polygon, PolygonPointsMm: [new(0, 0), new(1, 0)], DepthMm: 10)));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddAssemblyExtrudedCutoutAsync(new AssemblyExtrudedCutoutRequest(Shape: AssemblyProfileShape.Polygon, PolygonPointsMm: [new(0, 0), null!, new(1, 1)], DepthMm: 10)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddAssemblyExtrudedCutoutAsync(new AssemblyExtrudedCutoutRequest(DiameterMm: 10, ExtentType: AssemblyCutoutExtentType.Finite, DepthMm: 0)));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddAssemblyExtrudedCutoutAsync(new AssemblyExtrudedCutoutRequest(DiameterMm: 10, ExtentType: AssemblyCutoutExtentType.ThroughAll, ScopeOccurrences: [" "])));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddAssemblyExtrudedCutoutAsync(new AssemblyExtrudedCutoutRequest(DiameterMm: 10, ExtentType: AssemblyCutoutExtentType.ThroughAll, ScopeOccurrences: ["A", "a"])));

        // AddAssemblyHole
        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.AddAssemblyHoleAsync(null!));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddAssemblyHoleAsync(new AssemblyHoleRequest(0)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddAssemblyHoleAsync(new AssemblyHoleRequest(8, Plane: (StandardPlane)99)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddAssemblyHoleAsync(new AssemblyHoleRequest(8, HoleType: (AssemblyHoleType)99)));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddAssemblyHoleAsync(new AssemblyHoleRequest(8, Direction: ExtrudeDirection.Symmetric)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddAssemblyHoleAsync(new AssemblyHoleRequest(8, ThroughAll: false, DepthMm: 0)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddAssemblyHoleAsync(new AssemblyHoleRequest(8, HoleCentersMm: [new(double.NaN, 0)])));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddAssemblyHoleAsync(new AssemblyHoleRequest(8, HoleCentersMm: [new(0, 0), null!])));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddAssemblyHoleAsync(new AssemblyHoleRequest(8, HoleCentersMm: [new(10, 0), new(10, 0)])));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddAssemblyHoleAsync(new AssemblyHoleRequest(8, HoleType: AssemblyHoleType.Counterbore, CounterboreDiameterMm: 8, CounterboreDepthMm: 4)));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddAssemblyHoleAsync(new AssemblyHoleRequest(8, HoleType: AssemblyHoleType.Counterbore, CounterboreDiameterMm: 12, CounterboreDepthMm: 0)));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddAssemblyHoleAsync(new AssemblyHoleRequest(8, HoleType: AssemblyHoleType.Tapped)));

        // AddAssemblyRevolvedCutout
        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.AddAssemblyRevolvedCutoutAsync(null!));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddAssemblyRevolvedCutoutAsync(new AssemblyRevolvedCutoutRequest([new(0, 0), new(1, 0)], new(0, 0), new(0, 10))));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddAssemblyRevolvedCutoutAsync(new AssemblyRevolvedCutoutRequest([new(0, 0), null!, new(1, 1)], new(0, 0), new(0, 10))));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddAssemblyRevolvedCutoutAsync(new AssemblyRevolvedCutoutRequest(tri, null!, new(0, 10))));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddAssemblyRevolvedCutoutAsync(new AssemblyRevolvedCutoutRequest(tri, new(0, 0), new(0, 0))));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddAssemblyRevolvedCutoutAsync(new AssemblyRevolvedCutoutRequest(tri, new(0, 0), new(0, 10), AngleDeg: 0)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddAssemblyRevolvedCutoutAsync(new AssemblyRevolvedCutoutRequest(tri, new(0, 0), new(0, 10), AngleDeg: 361)));

        // AddAssemblyExtrudedProtrusion
        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.AddAssemblyExtrudedProtrusionAsync(null!));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddAssemblyExtrudedProtrusionAsync(new AssemblyExtrudedProtrusionRequest(0, DiameterMm: 10)));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddAssemblyExtrudedProtrusionAsync(new AssemblyExtrudedProtrusionRequest(10, Shape: AssemblyProfileShape.Circle, DiameterMm: -1)));

        // AddAssemblyRevolvedProtrusion
        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.AddAssemblyRevolvedProtrusionAsync(null!));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddAssemblyRevolvedProtrusionAsync(new AssemblyRevolvedProtrusionRequest(tri, new(0, 0), new(0, 0))));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddAssemblyRevolvedProtrusionAsync(new AssemblyRevolvedProtrusionRequest(tri, new(0, 0), new(0, 10), AngleDeg: -10)));

        // PatternAssemblyFeature
        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.PatternAssemblyFeatureAsync(null!));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.PatternAssemblyFeatureAsync(new AssemblyFeaturePatternRequest([])));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.PatternAssemblyFeatureAsync(new AssemblyFeaturePatternRequest([" "])));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.PatternAssemblyFeatureAsync(new AssemblyFeaturePatternRequest(["Hole 1", "hole 1"])));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.PatternAssemblyFeatureAsync(new AssemblyFeaturePatternRequest(["Hole 1"], CountX: 1, CountY: 1)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.PatternAssemblyFeatureAsync(new AssemblyFeaturePatternRequest(["Hole 1"], CountX: 2, SpacingXMm: 0)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.PatternAssemblyFeatureAsync(new AssemblyFeaturePatternRequest(["Hole 1"], Mode: AssemblyFeaturePatternMode.Circular, CircularCount: 1)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.PatternAssemblyFeatureAsync(new AssemblyFeaturePatternRequest(["Hole 1"], Mode: AssemblyFeaturePatternMode.Circular, RadiusMm: 0)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.PatternAssemblyFeatureAsync(new AssemblyFeaturePatternRequest(["Hole 1"], Mode: AssemblyFeaturePatternMode.Circular, TotalAngleDeg: 361)));

        // MirrorAssemblyFeature
        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.MirrorAssemblyFeatureAsync(null!));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.MirrorAssemblyFeatureAsync(new AssemblyFeatureMirrorRequest([])));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.MirrorAssemblyFeatureAsync(new AssemblyFeatureMirrorRequest(["Hole 1", "hole 1"])));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.MirrorAssemblyFeatureAsync(new AssemblyFeatureMirrorRequest(["Hole 1"], MirrorPlane: (StandardPlane)99)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.MirrorAssemblyFeatureAsync(new AssemblyFeatureMirrorRequest(["Hole 1"], PlaneOffsetMm: double.PositiveInfinity)));

        // ManageAssemblyFeature
        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.ManageAssemblyFeatureAsync(null!));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.ManageAssemblyFeatureAsync(new ManageAssemblyFeatureRequest((AssemblyFeatureAction)99)));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.ManageAssemblyFeatureAsync(new ManageAssemblyFeatureRequest(AssemblyFeatureAction.Suppress)));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.ManageAssemblyFeatureAsync(new ManageAssemblyFeatureRequest(AssemblyFeatureAction.Delete, "  ")));

        // ManageAssemblyBody
        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.ManageAssemblyBodyAsync(null!));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.ManageAssemblyBodyAsync(new ManageAssemblyBodyRequest((AssemblyBodyAction)99)));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.ManageAssemblyBodyAsync(new ManageAssemblyBodyRequest(AssemblyBodyAction.SetVisible, null, true)));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.ManageAssemblyBodyAsync(new ManageAssemblyBodyRequest(AssemblyBodyAction.SetVisible, "1", null)));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.ManageAssemblyBodyAsync(new ManageAssemblyBodyRequest(AssemblyBodyAction.Mirror, "1", MirrorPlane: null)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.ManageAssemblyBodyAsync(new ManageAssemblyBodyRequest(AssemblyBodyAction.Mirror, "1", MirrorPlane: StandardPlane.RightYZ, MirrorPlaneOffsetMm: double.NaN)));

        // AssemblyFeatureTools JSON edge cases
        var tools = new AssemblyFeatureTools(backend);
        await Assert.ThrowsAsync<ArgumentException>(() => tools.AddAssemblyRevolvedCutoutAsync("", 0, 0, 0, 10));
        await Assert.ThrowsAsync<ArgumentException>(() => tools.AddAssemblyRevolvedCutoutAsync("null", 0, 0, 0, 10));
        await Assert.ThrowsAsync<ArgumentException>(() => tools.AddAssemblyRevolvedProtrusionAsync("   ", 0, 0, 0, 10));
        await Assert.ThrowsAsync<ArgumentException>(() => tools.PatternAssemblyFeatureAsync(""));
        await Assert.ThrowsAsync<ArgumentException>(() => tools.MirrorAssemblyFeatureAsync("null"));
        await Assert.ThrowsAsync<ArgumentException>(() => tools.AddAssemblyExtrudedCutoutAsync(shape: "Polygon", polygonPointsJson: "[null,null,null]", depthMm: 10));
        await Assert.ThrowsAsync<JsonException>(() => tools.PatternAssemblyFeatureAsync("{not-json"));
    }

    // =========================================================================
    // Live Solid Edge 2026 Integration Tests (opt-in: SOLIDEDGE_LIVE_TESTS=1)
    // =========================================================================

    private static async Task<(string BlockAPath, string BlockBPath, string OccAName, string OccBName, double BlockVolMm3)> CreateTwoBlockAssemblyAsync(
        SolidEdgeBackend backend,
        string tmpDir,
        double widthMm = 80,
        double depthMm = 80,
        double heightMm = 20,
        bool stackZ = true)
    {
        string pathA = Path.Combine(tmpDir, "BlockA.par");
        string pathB = Path.Combine(tmpDir, "BlockB.par");

        await backend.CreateNewPartAsync();
        await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(widthMm, depthMm, heightMm));
        double volA = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
        await backend.SaveDocumentAsync(pathA);

        await backend.CreateNewPartAsync();
        await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(widthMm, depthMm, heightMm));
        await backend.SaveDocumentAsync(pathB);

        await backend.CreateNewAssemblyAsync();
        var occA = await backend.AddAssemblyOccurrenceAsync(pathA, 0, 0, 0);
        var occB = stackZ
            ? await backend.AddAssemblyOccurrenceAsync(pathB, 0, 0, heightMm)
            : await backend.AddAssemblyOccurrenceAsync(pathB, widthMm + 40, 0, 0);
        await backend.SaveDocumentAsync(Path.Combine(tmpDir, "Assy.asm"));

        return (pathA, pathB, occA.Name, occB.Name, volA);
    }

    [Fact]
    public async Task LiveSolidEdge_AssemblyExtrudedCutout_ExactVolumeDelta_AndPartsUnmodified()
    {
        if (!IsLiveEnabled) return;
        string tmpDir = Path.Combine(Path.GetTempPath(), $"se_t8_i7_cut_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);
        await using var backend = LiveTestBackendFactory.Create();

        try
        {
            await backend.ConnectAsync(launchIfNotRunning: true, visible: true);
            var (pathA, _, occAName, occBName, partVol0) = await CreateTwoBlockAssemblyAsync(backend, tmpDir, 80, 80, 20, stackZ: true);

            double v0 = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
            Assert.InRange(v0, partVol0 * 2.0 - 1.0, partVol0 * 2.0 + 1.0);

            // 1. Finite Ø10 mm circular cutout through both stacked 20 mm plates (40 mm deep)
            var circRes = await backend.AddAssemblyExtrudedCutoutAsync(new AssemblyExtrudedCutoutRequest(
                Plane: StandardPlane.TopXY,
                Shape: AssemblyProfileShape.Circle,
                DiameterMm: 10.0,
                ExtentType: AssemblyCutoutExtentType.Finite,
                DepthMm: 40.0,
                Direction: ExtrudeDirection.Positive,
                ScopeOccurrences: [occAName, occBName]));
            Assert.True(circRes.Success);
            double v1 = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
            double expectedCircCut = Math.PI * 5.0 * 5.0 * 40.0; // 3141.59 mm3
            Assert.InRange(v0 - v1, expectedCircCut * 0.99, expectedCircCut * 1.01);

            // 2. ThroughAll 10x10 mm polygon cutout scoped only to occA (20 mm thick -> 2000 mm3, occB untouched)
            var polyRes = await backend.AddAssemblyExtrudedCutoutAsync(new AssemblyExtrudedCutoutRequest(
                Plane: StandardPlane.TopXY,
                Shape: AssemblyProfileShape.Polygon,
                PolygonPointsMm: [new(15, -5), new(25, -5), new(25, 5), new(15, 5)],
                ExtentType: AssemblyCutoutExtentType.ThroughAll,
                Direction: ExtrudeDirection.Positive,
                ScopeOccurrences: [occAName]));
            Assert.True(polyRes.Success);
            double v2 = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
            Assert.InRange(v1 - v2, 2000.0 * 0.99, 2000.0 * 1.01);

            var feats = await backend.ListAssemblyFeaturesAsync();
            Assert.Equal(2, feats.Single(f => f.Name == circRes.FeatureName).ScopePartCount);
            Assert.Equal(1, feats.Single(f => f.Name == polyRes.FeatureName).ScopePartCount);

            // 3. Verify underlying .par file on disk is completely unmodified
            await backend.OpenDocumentAsync(pathA);
            double partVolAfter = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
            Assert.InRange(partVolAfter, partVol0 - 1.0, partVol0 + 1.0);
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
            LiveTestCleanup.DeleteDirectoryBestEffort(tmpDir);
        }
    }

    [Fact]
    public async Task LiveSolidEdge_AssemblyHoles_RegularCounterboreTapped_AndMultiCenter()
    {
        if (!IsLiveEnabled) return;
        string tmpDir = Path.Combine(Path.GetTempPath(), $"se_t8_i7_hole_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);
        await using var backend = LiveTestBackendFactory.Create();

        try
        {
            await backend.ConnectAsync(launchIfNotRunning: true, visible: true);
            var (_, _, occAName, _, _) = await CreateTwoBlockAssemblyAsync(backend, tmpDir, 100, 100, 25, stackZ: false);
            double v0 = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;

            // 1. Multi-point Regular Ø8 mm through-all holes at 2 locations in occA (25 mm thick)
            var regRes = await backend.AddAssemblyHoleAsync(new AssemblyHoleRequest(
                DiameterMm: 8.0,
                HoleCentersMm: [new(-30, -30), new(-30, 30)],
                HoleType: AssemblyHoleType.Regular,
                ThroughAll: true,
                ScopeOccurrences: [occAName]));
            Assert.True(regRes.Success);
            double v1 = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
            double expReg = 2.0 * Math.PI * 4.0 * 4.0 * 25.0; // 2513.27 mm3
            Assert.InRange(v0 - v1, expReg * 0.99, expReg * 1.01);

            // 2. Finite Counterbore hole Ø6, CB Ø12, depth 15 mm
            // Verified SE 2026 quirk: AssemblyFeaturesHoles ignores HoleData.CounterboreDepth and cuts CB at 12.7 mm (0.5 in)
            // -> pi * (3^2 * 15 + (6^2 - 3^2) * 12.7) = 1501.37 mm3
            var cbFinRes = await backend.AddAssemblyHoleAsync(new AssemblyHoleRequest(
                DiameterMm: 6.0,
                CenterXMm: 0, CenterYMm: -30,
                HoleType: AssemblyHoleType.Counterbore,
                ThroughAll: false,
                DepthMm: 15.0,
                CounterboreDiameterMm: 12.0,
                CounterboreDepthMm: 5.0,
                ScopeOccurrences: [occAName]));
            Assert.True(cbFinRes.Success);
            Assert.Contains("12.7 mm", cbFinRes.Message);
            double v2 = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
            double expCbFin = Math.PI * (3.0 * 3.0 * 15.0 + (6.0 * 6.0 - 3.0 * 3.0) * 12.7); // 1501.37 mm3
            Assert.InRange(v1 - v2, expCbFin * 0.99, expCbFin * 1.01);

            // 3. ThroughAll Counterbore hole Ø6, CB Ø12 in 25 mm plate
            // -> pi * (3^2 * 25 + (6^2 - 3^2) * 12.7) = 1784.11 mm3
            var cbThruRes = await backend.AddAssemblyHoleAsync(new AssemblyHoleRequest(
                DiameterMm: 6.0,
                CenterXMm: 0, CenterYMm: 30,
                HoleType: AssemblyHoleType.Counterbore,
                ThroughAll: true,
                CounterboreDiameterMm: 12.0,
                CounterboreDepthMm: 5.0,
                ScopeOccurrences: [occAName]));
            Assert.True(cbThruRes.Success);
            double v3 = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
            double expCbThru = Math.PI * (3.0 * 3.0 * 25.0 + (6.0 * 6.0 - 3.0 * 3.0) * 12.7); // 1784.11 mm3
            Assert.InRange(v2 - v3, expCbThru * 0.99, expCbThru * 1.01);

            // 4. Tapped M8x1.25 through-all hole in occA
            // Verified SE 2026 hole-table behavior: ThreadDataByDescription="M8" resolves to HoleType=36,
            // HoleDiameter=8.4 mm (clearance) with default top treatment (+433.86 mm3):
            //   ThroughAll(25mm) = pi*4.2^2*25 + 433.86 = 1819.30 mm3
            //   Finite(15mm)     = pi*4.2^2*15 + 433.86 = 1265.12 mm3
            //   Delta (10mm)     = pi*4.2^2*10          =  554.18 mm3
            var tapThruRes = await backend.AddAssemblyHoleAsync(new AssemblyHoleRequest(
                DiameterMm: 8.0,
                CenterXMm: 30, CenterYMm: 0,
                HoleType: AssemblyHoleType.Tapped,
                ThroughAll: true,
                ThreadDesignation: "M8x1.25",
                ScopeOccurrences: [occAName]));
            Assert.True(tapThruRes.Success);
            double v4 = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
            double dTapThru = v3 - v4;
            Assert.InRange(dTapThru, 1819.30 * 0.99, 1819.30 * 1.01);

            // 5. Finite Tapped M8x1.25 hole (depth 15 mm) in occA
            var tapFinRes = await backend.AddAssemblyHoleAsync(new AssemblyHoleRequest(
                DiameterMm: 8.0,
                CenterXMm: 30, CenterYMm: -30,
                HoleType: AssemblyHoleType.Tapped,
                ThroughAll: false,
                DepthMm: 15.0,
                ThreadDesignation: "M8x1.25",
                ScopeOccurrences: [occAName]));
            Assert.True(tapFinRes.Success);
            double v5 = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
            double dTapFin = v4 - v5;
            Assert.InRange(dTapFin, 1265.12 * 0.99, 1265.12 * 1.01);
            double expTenMmDiff = Math.PI * 4.2 * 4.2 * 10.0; // 554.18 mm3
            Assert.InRange(dTapThru - dTapFin, expTenMmDiff * 0.99, expTenMmDiff * 1.01);
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
            LiveTestCleanup.DeleteDirectoryBestEffort(tmpDir);
        }
    }

    [Fact]
    public async Task LiveSolidEdge_AssemblyRevolvedCutout_ExactAnalyticalVolumeDelta()
    {
        if (!IsLiveEnabled) return;
        string tmpDir = Path.Combine(Path.GetTempPath(), $"se_t8_i7_revcut_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);
        await using var backend = LiveTestBackendFactory.Create();

        try
        {
            await backend.ConnectAsync(launchIfNotRunning: true, visible: true);
            var (_, _, occAName, _, _) = await CreateTwoBlockAssemblyAsync(backend, tmpDir, 80, 80, 30, stackZ: false);
            double v0 = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;

            // 10x10 mm square at R=10..20 mm, Z=10..20 mm, revolved 180° around Z axis -> pi * (20^2 - 10^2) * 10 / 2 = 4712.39 mm3
            var res = await backend.AddAssemblyRevolvedCutoutAsync(new AssemblyRevolvedCutoutRequest(
                PolygonPointsMm: [new(10, 10), new(20, 10), new(20, 20), new(10, 20)],
                AxisStartMm: new(0, 0),
                AxisEndMm: new(0, 30),
                Plane: StandardPlane.FrontXZ,
                AngleDeg: 180.0,
                Direction: ExtrudeDirection.Positive,
                ScopeOccurrences: [occAName]));
            Assert.True(res.Success);

            double v1 = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
            double expected = Math.PI * (20.0 * 20.0 - 10.0 * 10.0) * 10.0 / 2.0; // 4712.39 mm3
            Assert.InRange(v0 - v1, expected * 0.99, expected * 1.01);
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
            LiveTestCleanup.DeleteDirectoryBestEffort(tmpDir);
        }
    }

    [Fact]
    public async Task LiveSolidEdge_AssemblyProtrusions_AndAssemblyBodies_ListVisibleMirror()
    {
        if (!IsLiveEnabled) return;
        string tmpDir = Path.Combine(Path.GetTempPath(), $"se_t8_i7_prot_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);
        await using var backend = LiveTestBackendFactory.Create();

        try
        {
            await backend.ConnectAsync(launchIfNotRunning: true, visible: true);
            await CreateTwoBlockAssemblyAsync(backend, tmpDir, 60, 60, 20, stackZ: false);

            // 1. Extruded cylinder protrusion: Ø20 × 25 mm -> 7853.98 mm3
            var epRes = await backend.AddAssemblyExtrudedProtrusionAsync(new AssemblyExtrudedProtrusionRequest(
                DepthMm: 25.0,
                Plane: StandardPlane.TopXY,
                Shape: AssemblyProfileShape.Circle,
                CenterXMm: -60.0, CenterYMm: 0.0,
                DiameterMm: 20.0));
            Assert.True(epRes.Success);

            // 2. Revolved ring protrusion: 10×10 mm at R=10..20 mm around X=-110 (axis X=-110, rect X=-100..-90, Y=0..10), 360° -> 2*pi*15*100 = 9424.78 mm3
            var rpRes = await backend.AddAssemblyRevolvedProtrusionAsync(new AssemblyRevolvedProtrusionRequest(
                PolygonPointsMm: [new(-100, 0), new(-90, 0), new(-90, 10), new(-100, 10)],
                AxisStartMm: new(-110, 0),
                AxisEndMm: new(-110, 20),
                Plane: StandardPlane.FrontXZ,
                AngleDeg: 360.0));
            Assert.True(rpRes.Success);

            var listRes = await backend.ManageAssemblyBodyAsync(new ManageAssemblyBodyRequest(AssemblyBodyAction.List));
            Assert.Equal(2, listRes.Count);
            Assert.Contains(listRes.Bodies, b => b.VolumeCubicMm is >= 7800 and <= 7900 && b.BodyType == "GenericAssemblyBody");
            Assert.Contains(listRes.Bodies, b => b.VolumeCubicMm is >= 9350 and <= 9500 && b.BodyType == "GenericAssemblyBody");

            // 3. Toggle visibility off & back on
            string bodyName = listRes.Bodies[0].Name;
            var hideRes = await backend.ManageAssemblyBodyAsync(new ManageAssemblyBodyRequest(AssemblyBodyAction.SetVisible, bodyName, Visible: false));
            Assert.False(hideRes.Bodies.Single(b => b.Name == bodyName).Visible);
            var showRes = await backend.ManageAssemblyBodyAsync(new ManageAssemblyBodyRequest(AssemblyBodyAction.SetVisible, bodyName, Visible: true));
            Assert.True(showRes.Bodies.Single(b => b.Name == bodyName).Visible);

            // 4. Mirror body across RightYZ -> creates a 3rd AssemblyBody matching the mirrored cylinder volume
            var mirrorRes = await backend.ManageAssemblyBodyAsync(new ManageAssemblyBodyRequest(
                AssemblyBodyAction.Mirror,
                bodyName,
                MirrorPlane: StandardPlane.RightYZ));
            Assert.Equal(3, mirrorRes.Count);
            Assert.Equal(2, mirrorRes.Bodies.Count(b => b.VolumeCubicMm is >= 7800 and <= 7900));
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
            LiveTestCleanup.DeleteDirectoryBestEffort(tmpDir);
        }
    }

    [Fact]
    public async Task LiveSolidEdge_AssemblyFeaturePattern_RectangularAndCircular_ExactVolumeDeltas()
    {
        if (!IsLiveEnabled) return;
        string tmpDir = Path.Combine(Path.GetTempPath(), $"se_t8_i7_pat_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);
        await using var backend = LiveTestBackendFactory.Create();

        try
        {
            await backend.ConnectAsync(launchIfNotRunning: true, visible: true);
            var (_, _, occAName, _, _) = await CreateTwoBlockAssemblyAsync(backend, tmpDir, 100, 100, 30, stackZ: false);
            double v0 = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;

            // Rectangular 2x2 pattern of Ø6 mm through hole (30 mm deep -> 848.23 mm3 each, 3 extras = 2544.69 mm3)
            var h1 = await backend.AddAssemblyHoleAsync(new AssemblyHoleRequest(
                DiameterMm: 6.0,
                CenterXMm: -35, CenterYMm: -35,
                ThroughAll: true,
                ScopeOccurrences: [occAName]));
            double vAfterH1 = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
            double singleH1 = v0 - vAfterH1;

            var rectPat = await backend.PatternAssemblyFeatureAsync(new AssemblyFeaturePatternRequest(
                FeatureNames: [h1.FeatureName!],
                Mode: AssemblyFeaturePatternMode.Rectangular,
                Plane: StandardPlane.TopXY,
                CountX: 2, CountY: 2,
                SpacingXMm: 20.0, SpacingYMm: 20.0));
            Assert.True(rectPat.Success);
            double vAfterRect = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
            Assert.InRange(vAfterH1 - vAfterRect, singleH1 * 3.0 * 0.99, singleH1 * 3.0 * 1.01);

            // Circular 4x pattern of Ø4 mm through hole at R=28 mm (30 mm deep -> 376.99 mm3 each, 3 extras = 1130.97 mm3)
            var h2 = await backend.AddAssemblyHoleAsync(new AssemblyHoleRequest(
                DiameterMm: 4.0,
                CenterXMm: 28, CenterYMm: 0,
                ThroughAll: true,
                ScopeOccurrences: [occAName]));
            double vAfterH2 = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
            double singleH2 = vAfterRect - vAfterH2;

            var circPat = await backend.PatternAssemblyFeatureAsync(new AssemblyFeaturePatternRequest(
                FeatureNames: [h2.FeatureName!],
                Mode: AssemblyFeaturePatternMode.Circular,
                Plane: StandardPlane.TopXY,
                CircularCount: 4,
                CenterXMm: 0, CenterYMm: 0,
                RadiusMm: 28.0,
                StartAngleDeg: 0.0,
                TotalAngleDeg: 360.0));
            Assert.True(circPat.Success);
            double vAfterCirc = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
            Assert.InRange(vAfterH2 - vAfterCirc, singleH2 * 3.0 * 0.99, singleH2 * 3.0 * 1.01);
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
            LiveTestCleanup.DeleteDirectoryBestEffort(tmpDir);
        }
    }

    [Fact]
    public async Task LiveSolidEdge_AssemblyFeatureMirror_AndLifecycle_SuppressUnsuppressRecomputeDelete()
    {
        if (!IsLiveEnabled) return;
        string tmpDir = Path.Combine(Path.GetTempPath(), $"se_t8_i7_life_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);
        await using var backend = LiveTestBackendFactory.Create();

        try
        {
            await backend.ConnectAsync(launchIfNotRunning: true, visible: true);
            var (_, _, occAName, _, _) = await CreateTwoBlockAssemblyAsync(backend, tmpDir, 80, 80, 20, stackZ: false);
            double v0 = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;

            // Ø8 mm through hole at (+20, 0) in 20 mm plate -> 1005.31 mm3
            var h = await backend.AddAssemblyHoleAsync(new AssemblyHoleRequest(
                DiameterMm: 8.0,
                CenterXMm: 20, CenterYMm: 0,
                ThroughAll: true,
                ScopeOccurrences: [occAName]));
            double vAfterHole = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
            double singleHoleVol = v0 - vAfterHole;

            // Mirror across RightYZ -> adds mirrored hole at (-20, 0)
            var mir = await backend.MirrorAssemblyFeatureAsync(new AssemblyFeatureMirrorRequest(
                FeatureNames: [h.FeatureName!],
                MirrorPlane: StandardPlane.RightYZ));
            Assert.True(mir.Success);
            double vAfterMirror = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
            Assert.InRange(vAfterHole - vAfterMirror, singleHoleVol * 0.99, singleHoleVol * 1.01);

            var listed = await backend.ListAssemblyFeaturesAsync();
            Assert.Equal(2, listed.Count);
            Assert.All(listed, f => Assert.False(f.IsFailed));

            // Suppress mirror -> volume returns to vAfterHole and Suppressed=true in listing
            var supRes = await backend.ManageAssemblyFeatureAsync(new ManageAssemblyFeatureRequest(AssemblyFeatureAction.Suppress, mir.FeatureName));
            Assert.True(supRes.Success);
            Assert.True((await backend.ListAssemblyFeaturesAsync()).Single(f => f.Name == mir.FeatureName).Suppressed);
            double vSup = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
            Assert.InRange(vSup, vAfterHole - 2.0, vAfterHole + 2.0);

            // Unsuppress mirror -> volume drops back to vAfterMirror
            var unsupRes = await backend.ManageAssemblyFeatureAsync(new ManageAssemblyFeatureRequest(AssemblyFeatureAction.Unsuppress, mir.FeatureName));
            Assert.True(unsupRes.Success);
            Assert.False((await backend.ListAssemblyFeaturesAsync()).Single(f => f.Name == mir.FeatureName).Suppressed);
            double vUnsup = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
            Assert.InRange(vUnsup, vAfterMirror - 2.0, vAfterMirror + 2.0);

            // Recompute
            var recRes = await backend.ManageAssemblyFeatureAsync(new ManageAssemblyFeatureRequest(AssemblyFeatureAction.Recompute));
            Assert.True(recRes.Success);

            // Delete mirror -> count drops to 1 and volume returns to vAfterHole
            var delRes = await backend.ManageAssemblyFeatureAsync(new ManageAssemblyFeatureRequest(AssemblyFeatureAction.Delete, mir.FeatureName));
            Assert.True(delRes.Success);
            Assert.Single(await backend.ListAssemblyFeaturesAsync());
            double vAfterDel = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
            Assert.InRange(vAfterDel, vAfterHole - 2.0, vAfterHole + 2.0);
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
            LiveTestCleanup.DeleteDirectoryBestEffort(tmpDir);
        }
    }

    [Fact]
    public async Task LiveSolidEdge_AssemblyFeatureTools_EndToEndViaMcpToolLayer()
    {
        if (!IsLiveEnabled) return;
        string tmpDir = Path.Combine(Path.GetTempPath(), $"se_t8_i7_mcp_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);
        await using var backend = LiveTestBackendFactory.Create();

        try
        {
            await backend.ConnectAsync(launchIfNotRunning: true, visible: true);
            var (_, _, occAName, _, _) = await CreateTwoBlockAssemblyAsync(backend, tmpDir, 60, 60, 20, stackZ: false);
            var tools = new AssemblyFeatureTools(backend);

            string cutJson = await tools.AddAssemblyExtrudedCutoutAsync(
                plane: "TopXY", shape: "Rectangle", widthMm: 10, heightMm: 10,
                extentType: "ThroughAll",
                scopeOccurrencesJson: JsonSerializer.Serialize(new[] { occAName }));
            var cutRes = JsonSerializer.Deserialize<OperationResult>(cutJson, JsonOpts)!;
            Assert.True(cutRes.Success);

            string protJson = await tools.AddAssemblyExtrudedProtrusionAsync(
                depthMm: 15, plane: "TopXY", shape: "Circle", centerXMm: -50, diameterMm: 12);
            var protRes = JsonSerializer.Deserialize<OperationResult>(protJson, JsonOpts)!;
            Assert.True(protRes.Success);

            string listJson = await tools.ListAssemblyFeaturesAsync();
            var feats = JsonSerializer.Deserialize<List<AssemblyFeatureInfo>>(listJson, JsonOpts)!;
            Assert.Equal(2, feats.Count);

            string bodyJson = await tools.ManageAssemblyBodyAsync(action: "List");
            var bodies = JsonSerializer.Deserialize<AssemblyBodyResult>(bodyJson, JsonOpts)!;
            Assert.Equal(1, bodies.Count);
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
            LiveTestCleanup.DeleteDirectoryBestEffort(tmpDir);
        }
    }
}
