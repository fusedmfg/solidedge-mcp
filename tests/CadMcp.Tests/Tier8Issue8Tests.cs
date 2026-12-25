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
public sealed class Tier8Issue8Tests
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
    public void ServerAssembly_ExposesAllExpectedTier8Issue8Tools()
    {
        var toolNames = typeof(WeldmentTools).Assembly
            .GetTypes()
            .Where(t => t.GetCustomAttribute<McpServerToolTypeAttribute>() is not null)
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
            .Select(m => m.GetCustomAttribute<McpServerToolAttribute>()?.Name)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .ToHashSet(StringComparer.Ordinal);

        string[] expected =
        [
            "cad_configure_weldment",
            "cad_add_fillet_weld",
            "cad_add_groove_weld",
            "cad_add_stitch_weld",
            "cad_add_label_weld",
            "cad_list_welds",
            "cad_manage_weld"
        ];

        foreach (string name in expected)
            Assert.Contains(name, toolNames);

        Assert.True(toolNames.Count >= 273, $"Expected at least 273 MCP tools, found {toolNames.Count}.");
    }

    [Theory]
    [InlineData("EqualSetback", FilletWeldSetbackType.EqualSetback)]
    [InlineData("unequalsetback", FilletWeldSetbackType.UnequalSetback)]
    [InlineData("Thickness", FilletWeldSetbackType.Thickness)]
    public void EnumParser_FilletWeldSetbackType_Valid(string raw, FilletWeldSetbackType expected) =>
        Assert.Equal(expected, EnumParser.ParseStrict<FilletWeldSetbackType>(raw, "setbackType"));

    [Theory]
    [InlineData("Project", GrooveWeldCapMethod.Project)]
    [InlineData("surface", GrooveWeldCapMethod.Surface)]
    [InlineData("SameAsTop", GrooveWeldCapMethod.SameAsTop)]
    public void EnumParser_GrooveWeldCapMethod_Valid(string raw, GrooveWeldCapMethod expected) =>
        Assert.Equal(expected, EnumParser.ParseStrict<GrooveWeldCapMethod>(raw, "topCap"));

    [Theory]
    [InlineData("StitchOnly", StitchWeldMode.StitchOnly)]
    [InlineData("stitchplusoffsets", StitchWeldMode.StitchPlusOffsets)]
    [InlineData("OffsetsOnly", StitchWeldMode.OffsetsOnly)]
    public void EnumParser_StitchWeldMode_Valid(string raw, StitchWeldMode expected) =>
        Assert.Equal(expected, EnumParser.ParseStrict<StitchWeldMode>(raw, "mode"));

    [Theory]
    [InlineData("LengthPitch", StitchWeldFormat.LengthPitch)]
    [InlineData("nxl", StitchWeldFormat.NxL)]
    [InlineData("NxL_E", StitchWeldFormat.NxL_E)]
    public void EnumParser_StitchWeldFormat_Valid(string raw, StitchWeldFormat expected) =>
        Assert.Equal(expected, EnumParser.ParseStrict<StitchWeldFormat>(raw, "annotationFormat"));

    [Theory]
    [InlineData("None", WeldTailType.None)]
    [InlineData("open", WeldTailType.Open)]
    [InlineData("Closed", WeldTailType.Closed)]
    public void EnumParser_WeldTailType_Valid(string raw, WeldTailType expected) =>
        Assert.Equal(expected, EnumParser.ParseStrict<WeldTailType>(raw, "tail"));

    [Theory]
    [InlineData("None", WeldDashLineType.None)]
    [InlineData("above", WeldDashLineType.Above)]
    [InlineData("Below", WeldDashLineType.Below)]
    public void EnumParser_WeldDashLineType_Valid(string raw, WeldDashLineType expected) =>
        Assert.Equal(expected, EnumParser.ParseStrict<WeldDashLineType>(raw, "dashLine"));

    [Theory]
    [InlineData("None", WeldSurfaceTreatment.None)]
    [InlineData("flush", WeldSurfaceTreatment.Flush)]
    [InlineData("Concave", WeldSurfaceTreatment.Concave)]
    [InlineData("Convex", WeldSurfaceTreatment.Convex)]
    [InlineData("SmoothBlend", WeldSurfaceTreatment.SmoothBlend)]
    [InlineData("PermanentBacking", WeldSurfaceTreatment.PermanentBacking)]
    [InlineData("RemovableBacking", WeldSurfaceTreatment.RemovableBacking)]
    public void EnumParser_WeldSurfaceTreatment_Valid(string raw, WeldSurfaceTreatment expected) =>
        Assert.Equal(expected, EnumParser.ParseStrict<WeldSurfaceTreatment>(raw, "treatment"));

    [Theory]
    [InlineData("Fillet", WeldKind.Fillet)]
    [InlineData("groove", WeldKind.Groove)]
    [InlineData("Stitch", WeldKind.Stitch)]
    [InlineData("Label", WeldKind.Label)]
    public void EnumParser_WeldKind_Valid(string raw, WeldKind expected) =>
        Assert.Equal(expected, EnumParser.ParseStrict<WeldKind>(raw, "kind"));

    [Theory]
    [InlineData("Suppress", WeldManageAction.Suppress)]
    [InlineData("unsuppress", WeldManageAction.Unsuppress)]
    [InlineData("Delete", WeldManageAction.Delete)]
    [InlineData("Recompute", WeldManageAction.Recompute)]
    [InlineData("Show", WeldManageAction.Show)]
    [InlineData("Hide", WeldManageAction.Hide)]
    public void EnumParser_WeldManageAction_Valid(string raw, WeldManageAction expected) =>
        Assert.Equal(expected, EnumParser.ParseStrict<WeldManageAction>(raw, "action"));

    [Fact]
    public void EnumParser_RejectsInvalidAndNumericWeldmentValues()
    {
        Assert.Throws<ArgumentException>(() => EnumParser.ParseStrict<FilletWeldSetbackType>("0", "setbackType"));
        Assert.Throws<ArgumentException>(() => EnumParser.ParseStrict<FilletWeldSetbackType>("Bogus", "setbackType"));
        Assert.Throws<ArgumentException>(() => EnumParser.ParseStrict<GrooveWeldCapMethod>("202", "topCap"));
        Assert.Throws<ArgumentException>(() => EnumParser.ParseStrict<StitchWeldMode>("1", "mode"));
        Assert.Throws<ArgumentException>(() => EnumParser.ParseStrict<StitchWeldFormat>("2", "annotationFormat"));
        Assert.Throws<ArgumentException>(() => EnumParser.ParseStrict<WeldTailType>("1", "tail"));
        Assert.Throws<ArgumentException>(() => EnumParser.ParseStrict<WeldDashLineType>("1", "dashLine"));
        Assert.Throws<ArgumentException>(() => EnumParser.ParseStrict<WeldSurfaceTreatment>("3", "treatment"));
        Assert.Throws<ArgumentException>(() => EnumParser.ParseStrict<WeldKind>("0", "kind"));
        Assert.Throws<ArgumentException>(() => EnumParser.ParseStrict<WeldManageAction>("4", "action"));
    }

    [Theory]
    [InlineData(731482635, "AssemblyFilletWeld")]
    [InlineData(1498218798, "AssemblyGrooveWeld")]
    [InlineData(-489073541, "AssemblyLabelWeld")]
    [InlineData(-266365000, "AssemblyStitchWeld")]
    [InlineData(-461605375, "PartFilletWeld")]
    [InlineData(-1072882524, "PartLabelWeld")]
    public void SeConstants_FormatsAllWeldFeatureTypes(int code, string expected) =>
        Assert.Equal(expected, SeConstants.FormatFeatureType(code));

    [Fact]
    public async Task SolidEdgeBackend_ValidatesAllTier8Issue8InputsBeforeSta()
    {
        await using var backend = LiveTestBackendFactory.Create();
        WeldFaceTarget[] f1 = [new(1)];
        WeldFaceTarget[] f2 = [new(2)];
        WeldEdgeTarget[] e1 = [new(1)];

        // ConfigureWeldment
        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.ConfigureWeldmentAsync(null!));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.ConfigureWeldmentAsync(new ConfigureWeldmentRequest(BeadDensityKgPerM3: 0)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.ConfigureWeldmentAsync(new ConfigureWeldmentRequest(BeadDensityKgPerM3: double.NaN)));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.ConfigureWeldmentAsync(new ConfigureWeldmentRequest(BeadMaterial: "   ")));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.ConfigureWeldmentAsync(new ConfigureWeldmentRequest(Enabled: false, BeadMaterial: "Steel")));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.ConfigureWeldmentAsync(new ConfigureWeldmentRequest(Enabled: false, BeadDensityKgPerM3: 7850)));

        // AddFilletWeld
        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.AddFilletWeldAsync(null!));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddFilletWeldAsync(new FilletWeldRequest([], f2, 5)));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddFilletWeldAsync(new FilletWeldRequest(f1, [], 5)));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddFilletWeldAsync(new FilletWeldRequest([null!], f2, 5)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddFilletWeldAsync(new FilletWeldRequest([new(0)], f2, 5)));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddFilletWeldAsync(new FilletWeldRequest([new(1, "A"), new(1, "a")], f2, 5)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddFilletWeldAsync(new FilletWeldRequest(f1, f2, 5, SetbackType: (FilletWeldSetbackType)99)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddFilletWeldAsync(new FilletWeldRequest(f1, f2, 0)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddFilletWeldAsync(new FilletWeldRequest(f1, f2, double.PositiveInfinity)));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddFilletWeldAsync(new FilletWeldRequest(f1, f2, 5, TargetThicknessMm: null, SetbackType: FilletWeldSetbackType.UnequalSetback)));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddFilletWeldAsync(new FilletWeldRequest(f1, f2, 5, TargetThicknessMm: 8, SetbackType: FilletWeldSetbackType.EqualSetback)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddFilletWeldAsync(new FilletWeldRequest(f1, f2, 5, TargetThicknessMm: -2, SetbackType: FilletWeldSetbackType.Thickness)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddFilletWeldAsync(new FilletWeldRequest(f1, f2, 5, LabelWeld: new LabelWeldSpec(TopType: (WeldSymbolType)99))));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddFilletWeldAsync(new FilletWeldRequest(f1, f2, 5, LabelWeld: new LabelWeldSpec(BottomType: (WeldSymbolType)99))));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddFilletWeldAsync(new FilletWeldRequest(f1, f2, 5, LabelWeld: new LabelWeldSpec(TopTreatment: (WeldSurfaceTreatment)99))));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddFilletWeldAsync(new FilletWeldRequest(f1, f2, 5, LabelWeld: new LabelWeldSpec(BottomTreatment: (WeldSurfaceTreatment)99))));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddFilletWeldAsync(new FilletWeldRequest(f1, f2, 5, LabelWeld: new LabelWeldSpec(DashLine: (WeldDashLineType)99))));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddFilletWeldAsync(new FilletWeldRequest(f1, f2, 5, LabelWeld: new LabelWeldSpec(CrossSectionAreaSqMm: -1))));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddFilletWeldAsync(new FilletWeldRequest(f1, f2, 5, LabelWeld: new LabelWeldSpec(CrossSectionAreaSqMm: double.NaN))));

        // AddGrooveWeld
        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.AddGrooveWeldAsync(null!));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddGrooveWeldAsync(new GrooveWeldRequest(0, 2, 1, 2, 3, 4)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddGrooveWeldAsync(new GrooveWeldRequest(1, 0, 1, 2, 3, 4)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddGrooveWeldAsync(new GrooveWeldRequest(1, 2, 0, 2, 3, 4)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddGrooveWeldAsync(new GrooveWeldRequest(1, 2, 1, 0, 3, 4)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddGrooveWeldAsync(new GrooveWeldRequest(1, 2, 1, 2, 0, 4)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddGrooveWeldAsync(new GrooveWeldRequest(1, 2, 1, 2, 3, 0)));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddGrooveWeldAsync(new GrooveWeldRequest(1, 1, 1, 2, 3, 4)));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddGrooveWeldAsync(new GrooveWeldRequest(1, 2, 3, 3, 4, 5)));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddGrooveWeldAsync(new GrooveWeldRequest(1, 2, 1, 2, 4, 4)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddGrooveWeldAsync(new GrooveWeldRequest(1, 2, 1, 2, 3, 4, TopCap: (GrooveWeldCapMethod)99)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddGrooveWeldAsync(new GrooveWeldRequest(1, 2, 1, 2, 3, 4, BottomCap: (GrooveWeldCapMethod)99)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddGrooveWeldAsync(new GrooveWeldRequest(1, 2, 1, 2, 3, 4, StartCap: (GrooveWeldCapMethod)99)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddGrooveWeldAsync(new GrooveWeldRequest(1, 2, 1, 2, 3, 4, EndCap: (GrooveWeldCapMethod)99)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddGrooveWeldAsync(new GrooveWeldRequest(1, 2, 1, 2, 3, 4, StartOffsetMm: -1)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddGrooveWeldAsync(new GrooveWeldRequest(1, 2, 1, 2, 3, 4, EndOffsetMm: double.NaN)));

        // AddStitchWeld
        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.AddStitchWeldAsync(null!));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddStitchWeldAsync(new StitchWeldRequest(" ", 8, 4)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddStitchWeldAsync(new StitchWeldRequest("2", 8, 4, Mode: (StitchWeldMode)99)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddStitchWeldAsync(new StitchWeldRequest("2", 8, 4, AnnotationFormat: (StitchWeldFormat)99)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddStitchWeldAsync(new StitchWeldRequest("2", -1, 4, StitchWeldMode.StitchOnly)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddStitchWeldAsync(new StitchWeldRequest("2", 8, -1, StitchWeldMode.StitchOnly)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddStitchWeldAsync(new StitchWeldRequest("2", 0, 0, StitchWeldMode.OffsetsOnly, StartOffsetMm: -1)));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddStitchWeldAsync(new StitchWeldRequest("2", 0, 4, StitchWeldMode.StitchOnly)));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddStitchWeldAsync(new StitchWeldRequest("2", 8, 0, StitchWeldMode.StitchOnly)));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddStitchWeldAsync(new StitchWeldRequest("2", 8, 4, StitchWeldMode.StitchOnly, StartOffsetMm: 2)));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddStitchWeldAsync(new StitchWeldRequest("2", 8, 4, StitchWeldMode.StitchPlusOffsets, StartOffsetMm: 0, EndOffsetMm: 0)));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddStitchWeldAsync(new StitchWeldRequest("2", 0, 0, StitchWeldMode.OffsetsOnly, StartOffsetMm: 0, EndOffsetMm: 0)));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddStitchWeldAsync(new StitchWeldRequest("2", 8, 0, StitchWeldMode.OffsetsOnly, StartOffsetMm: 5)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddStitchWeldAsync(new StitchWeldRequest("2", 8, 4, EdgeIndices: [0])));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddStitchWeldAsync(new StitchWeldRequest("2", 8, 4, EdgeIndices: [2, 2])));

        // AddLabelWeld
        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.AddLabelWeldAsync(null!));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddLabelWeldAsync(new LabelWeldRequest([])));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddLabelWeldAsync(new LabelWeldRequest([null!])));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddLabelWeldAsync(new LabelWeldRequest([new(0)])));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddLabelWeldAsync(new LabelWeldRequest([new(1, "P1"), new(1, "p1")])));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddLabelWeldAsync(new LabelWeldRequest(e1, new LabelWeldSpec(Tail: (WeldTailType)99))));

        // ManageWeld
        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.ManageWeldAsync(null!));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.ManageWeldAsync(new ManageWeldRequest((WeldManageAction)99, "W1")));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.ManageWeldAsync(new ManageWeldRequest(WeldManageAction.Suppress)));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.ManageWeldAsync(new ManageWeldRequest(WeldManageAction.Delete, "  ")));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.ManageWeldAsync(new ManageWeldRequest(WeldManageAction.Show)));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.ManageWeldAsync(new ManageWeldRequest(WeldManageAction.Hide)));
    }

    [Fact]
    public async Task WeldmentTools_JsonParsingAndRecordingRoundTrip()
    {
        var rec = new RecordingCadBackend();
        await rec.CreateNewAssemblyAsync();
        var tools = new WeldmentTools(rec);

        string cfgJson = await tools.ConfigureWeldmentAsync(enabled: true, beadMaterial: "Steel", beadDensityKgPerM3: 7850);
        using (var doc = JsonDocument.Parse(cfgJson))
            Assert.True(doc.RootElement.GetProperty("IsWeldmentAssembly").GetBoolean());

        string filletJson = await tools.AddFilletWeldAsync(
            "[{\"faceIndex\":1,\"occurrenceName\":\"PlateA:1\"}]",
            "[{\"faceIndex\":2,\"occurrenceName\":\"PlateB:1\"}]",
            5.0,
            labelWeldJson: "{\"topType\":\"Fillet\",\"tail\":\"Open\",\"topNote1\":\"5\",\"tailNote\":\"GMAW\",\"crossSectionAreaSqMm\":12.5}");
        Assert.Contains("true", filletJson, StringComparison.OrdinalIgnoreCase);

        string grooveJson = await tools.AddGrooveWeldAsync(1, 2, 3, 4, 5, 6);
        Assert.Contains("GrooveWeld", grooveJson);

        string stitchJson = await tools.AddStitchWeldAsync("2", beadLengthMm: 8, gapLengthMm: 4);
        Assert.Contains("StitchWeld", stitchJson);

        string labelJson = await tools.AddLabelWeldAsync(
            "[{\"edgeIndex\":1,\"occurrenceName\":\"PlateA:1\"}]",
            labelWeldJson: "{\"topType\":\"Fillet\",\"bottomType\":\"Fillet\",\"tail\":\"Closed\",\"weldAllAround\":true}");
        Assert.Contains("LabelWeld", labelJson);

        string listJson = await tools.ListWeldsAsync();
        Assert.Contains("Fillet Weld 1", listJson);

        string manageJson = await tools.ManageWeldAsync("Suppress", "Fillet Weld 1");
        Assert.Contains("Suppress", manageJson);

        Assert.Contains("ConfigureWeldment(enabled=True,mat=Steel,density=7850)", rec.CallLog);
        Assert.Contains("AddFilletWeld(base=1,target=1,t=5)", rec.CallLog);
        Assert.Contains("AddGrooveWeld(base=1,target=2)", rec.CallLog);
        Assert.Contains("AddStitchWeld(bead=2,mode=StitchOnly,L=8,G=4)", rec.CallLog);
        Assert.Contains("AddLabelWeld(edges=1,top=Fillet)", rec.CallLog);
        Assert.Contains("ListWelds()", rec.CallLog);
        Assert.Contains("ManageWeld(Suppress,Fillet Weld 1)", rec.CallLog);

        // Reject numeric enum inside labelWeldJson and missing/null required JSON arrays
        await Assert.ThrowsAsync<JsonException>(() =>
            tools.AddLabelWeldAsync("[{\"edgeIndex\":1}]", labelWeldJson: "{\"topType\":1}"));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            tools.AddFilletWeldAsync("", "[{\"faceIndex\":2}]", 5.0));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            tools.AddFilletWeldAsync("null", "[{\"faceIndex\":2}]", 5.0));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            tools.AddLabelWeldAsync("   "));
    }

    // =========================================================================
    // Live Solid Edge 2026 Integration Tests (opt-in: SOLIDEDGE_LIVE_TESTS=1)
    // =========================================================================

    private static async Task CreateLBracketPartAsync(SolidEdgeBackend backend, double legLenMm = 30, double thickMm = 10, double extrudeLenMm = 40)
    {
        await backend.CreateNewPartAsync();
        Point2D[] lProfile =
        [
            new(0, 0),
            new(legLenMm, 0),
            new(legLenMm, thickMm),
            new(thickMm, thickMm),
            new(thickMm, legLenMm),
            new(0, legLenMm)
        ];
        await backend.ExtrudePolygonAsync(new SketchPolygonRequest(StandardPlane.TopXY, 0, lProfile, true), extrudeLenMm);
    }

    private static async Task<(int BaseFaceIdx, int TargetFaceIdx)> FindLBracketInnerCornerFacesAsync(SolidEdgeBackend backend, double thickMm = 10)
    {
        var faces = await backend.QueryFacesAsync("Planar");
        var faceX = faces.First(f =>
            Math.Abs(f.MinMm.X - thickMm) < 0.1 && Math.Abs(f.MaxMm.X - thickMm) < 0.1 &&
            f.MaxMm.Y > thickMm + 1.0);
        var faceY = faces.First(f =>
            Math.Abs(f.MinMm.Y - thickMm) < 0.1 && Math.Abs(f.MaxMm.Y - thickMm) < 0.1 &&
            f.MaxMm.X > thickMm + 1.0);
        return (faceX.Index, faceY.Index);
    }

    [Fact]
    public async Task Live_PartFilletWeld_And_PartStitchWeld_ExactAnalyticalVolumes()
    {
        if (!IsLiveEnabled) return;
        await using var backend = LiveTestBackendFactory.Create();
        try
        {
            await backend.ConnectAsync(launchIfNotRunning: true);
            await CreateLBracketPartAsync(backend, legLenMm: 30, thickMm: 10, extrudeLenMm: 40);
            var (baseIdx, targetIdx) = await FindLBracketInnerCornerFacesAsync(backend, thickMm: 10);

            var filletRes = await backend.AddFilletWeldAsync(new FilletWeldRequest(
                [new WeldFaceTarget(baseIdx)],
                [new WeldFaceTarget(targetIdx)],
                BaseThicknessMm: 5.0,
                SetbackType: FilletWeldSetbackType.EqualSetback,
                LabelWeld: new LabelWeldSpec(
                    TopType: WeldSymbolType.Fillet,
                    TopNote1: "5",
                    Tail: WeldTailType.Open,
                    TailNote: "GMAW")));

            Assert.True(filletRes.Success);
            using var filletData = JsonDocument.Parse(JsonSerializer.Serialize(filletRes.Details, JsonOpts));
            int beadModelIdx = filletData.RootElement.GetProperty("BeadModelIndex").GetInt32();
            double filletVol = filletData.RootElement.GetProperty("BeadVolumeCubicMm").GetDouble();
            Assert.Equal(2, beadModelIdx);
            Assert.InRange(filletVol, 495.0, 505.0);

            // Stitch weld: 8 mm bead / 4 mm gap along 40 mm = 3×8 + 4 = 28 mm × 12.5 mm² = 350 mm³
            var stitchRes = await backend.AddStitchWeldAsync(new StitchWeldRequest(
                BeadBodyNameOrIndex: beadModelIdx.ToString(),
                BeadLengthMm: 8.0,
                GapLengthMm: 4.0,
                Mode: StitchWeldMode.StitchOnly));

            Assert.True(stitchRes.Success);
            using var stitchData = JsonDocument.Parse(JsonSerializer.Serialize(stitchRes.Details, JsonOpts));
            double stitchVolAfter = stitchData.RootElement.GetProperty("VolumeAfterCubicMm").GetDouble();
            Assert.InRange(stitchVolAfter, 340.0, 360.0);

            var welds = await backend.ListWeldsAsync();
            var filletInfo = Assert.Single(welds, w => w.Kind == WeldKind.Fillet);
            var stitchInfo = Assert.Single(welds, w => w.Kind == WeldKind.Stitch);
            Assert.Equal("Part", filletInfo.DocumentScope);
            Assert.Equal(1, filletInfo.OwnerModelIndex);
            Assert.Equal("OK", filletInfo.Status);
            Assert.False(filletInfo.IsFailed);
            Assert.NotNull(filletInfo.LabelWeld);
            Assert.Equal("5", filletInfo.LabelWeld!.TopNote1);
            Assert.Equal("GMAW", filletInfo.LabelWeld.TailNote);
            Assert.Equal("OK", stitchInfo.Status);
            Assert.False(stitchInfo.IsFailed);
            Assert.Equal(1, stitchInfo.OwnerModelIndex);

            // Lifecycle: Suppress / Unsuppress / Delete
            await backend.ManageWeldAsync(new ManageWeldRequest(WeldManageAction.Suppress, stitchInfo.Name));
            Assert.True((await backend.ListWeldsAsync()).Single(w => w.Name == stitchInfo.Name).Suppressed);

            await backend.ManageWeldAsync(new ManageWeldRequest(WeldManageAction.Unsuppress, stitchInfo.Name));
            Assert.False((await backend.ListWeldsAsync()).Single(w => w.Name == stitchInfo.Name).Suppressed);

            await backend.ManageWeldAsync(new ManageWeldRequest(WeldManageAction.Delete, stitchInfo.Name));
            await backend.ManageWeldAsync(new ManageWeldRequest(WeldManageAction.Delete, filletInfo.Name));
            Assert.Empty(await backend.ListWeldsAsync());
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
        }
    }

    [Fact]
    public async Task Live_PartGrooveWeld_ExactAnalyticalVolume()
    {
        if (!IsLiveEnabled) return;
        await using var backend = LiveTestBackendFactory.Create();
        try
        {
            await backend.ConnectAsync(launchIfNotRunning: true);
            await backend.CreateNewPartAsync();
            // U-channel with 4 mm wide × 10 mm deep × 30 mm long groove => 1200.0 mm³
            Point2D[] uProfile =
            [
                new(0, 0),
                new(24, 0),
                new(24, 20),
                new(14, 20),
                new(14, 10),
                new(10, 10),
                new(10, 20),
                new(0, 20)
            ];
            await backend.ExtrudePolygonAsync(new SketchPolygonRequest(StandardPlane.TopXY, 0, uProfile, true), 30.0);

            var faces = await backend.QueryFacesAsync("Planar");
            var baseFace = faces.First(f => Math.Abs(f.MinMm.X - 10) < 0.1 && Math.Abs(f.MaxMm.X - 10) < 0.1 && f.MinMm.Y >= 9.9 && f.MaxMm.Y <= 20.1);
            var targetFace = faces.First(f => Math.Abs(f.MinMm.X - 14) < 0.1 && Math.Abs(f.MaxMm.X - 14) < 0.1 && f.MinMm.Y >= 9.9 && f.MaxMm.Y <= 20.1);

            var edges = await backend.QueryEdgesAsync("Line", minLengthMm: 29.0, maxLengthMm: 31.0);
            var baseTop = edges.First(e => Math.Abs(e.MidpointMm.X - 10) < 0.1 && Math.Abs(e.MidpointMm.Y - 20) < 0.1);
            var baseBot = edges.First(e => Math.Abs(e.MidpointMm.X - 10) < 0.1 && Math.Abs(e.MidpointMm.Y - 10) < 0.1);
            var targetTop = edges.First(e => Math.Abs(e.MidpointMm.X - 14) < 0.1 && Math.Abs(e.MidpointMm.Y - 20) < 0.1);
            var targetBot = edges.First(e => Math.Abs(e.MidpointMm.X - 14) < 0.1 && Math.Abs(e.MidpointMm.Y - 10) < 0.1);

            var grooveRes = await backend.AddGrooveWeldAsync(new GrooveWeldRequest(
                baseFace.Index,
                targetFace.Index,
                baseTop.Index,
                baseBot.Index,
                targetTop.Index,
                targetBot.Index,
                LabelWeld: new LabelWeldSpec(TopType: WeldSymbolType.Square, TopNote1: "4")));

            Assert.True(grooveRes.Success);
            using var data = JsonDocument.Parse(JsonSerializer.Serialize(grooveRes.Details, JsonOpts));
            double grooveVol = data.RootElement.GetProperty("BeadVolumeCubicMm").GetDouble();
            Assert.InRange(grooveVol, 1190.0, 1210.0);

            var weld = Assert.Single(await backend.ListWeldsAsync(), w => w.Kind == WeldKind.Groove);
            Assert.Equal("OK", weld.Status);
            Assert.False(weld.IsFailed);
            Assert.NotNull(weld.LabelWeld);
            Assert.Equal("Square", weld.LabelWeld!.TopType);
            Assert.Equal("4", weld.LabelWeld.TopNote1);
            await backend.ManageWeldAsync(new ManageWeldRequest(WeldManageAction.Suppress, weld.Name));
            Assert.True((await backend.ListWeldsAsync()).Single(w => w.Name == weld.Name).Suppressed);

            await backend.ManageWeldAsync(new ManageWeldRequest(WeldManageAction.Unsuppress, weld.Name));
            Assert.False((await backend.ListWeldsAsync()).Single(w => w.Name == weld.Name).Suppressed);

            await backend.ManageWeldAsync(new ManageWeldRequest(WeldManageAction.Delete, weld.Name));
            Assert.Empty(await backend.ListWeldsAsync());
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
        }
    }

    [Fact]
    public async Task Live_PartLabelWeld_CreatesListsAndDeletes()
    {
        if (!IsLiveEnabled) return;
        await using var backend = LiveTestBackendFactory.Create();
        try
        {
            await backend.ConnectAsync(launchIfNotRunning: true);
            await CreateLBracketPartAsync(backend, legLenMm: 30, thickMm: 10, extrudeLenMm: 40);
            var edges = await backend.QueryEdgesAsync("Line", minLengthMm: 39.0, maxLengthMm: 41.0);
            var cornerEdge = edges.First(e => Math.Abs(e.MidpointMm.X - 10) < 0.1 && Math.Abs(e.MidpointMm.Y - 10) < 0.1);

            var res = await backend.AddLabelWeldAsync(new LabelWeldRequest(
                [new WeldEdgeTarget(cornerEdge.Index)],
                new LabelWeldSpec(
                    TopType: WeldSymbolType.Fillet,
                    TopNote1: "6",
                    BottomType: WeldSymbolType.Fillet,
                    BottomNote1: "6",
                    Tail: WeldTailType.Closed,
                    TailNote: "FCAW",
                    WeldAllAround: true,
                    CrossSectionAreaSqMm: 18.0)));

            Assert.True(res.Success);
            var weld = Assert.Single(await backend.ListWeldsAsync(), w => w.Kind == WeldKind.Label);
            Assert.NotNull(weld.LabelWeld);
            Assert.Equal("Fillet", weld.LabelWeld!.TopType);
            Assert.Equal("Fillet", weld.LabelWeld.BottomType);
            Assert.Equal("6", weld.LabelWeld.TopNote1);
            Assert.Equal("FCAW", weld.LabelWeld.TailNote);
            Assert.True(weld.LabelWeld.WeldAllAround);
            Assert.NotNull(weld.LabelWeld.CrossSectionAreaSqMm);
            Assert.InRange(weld.LabelWeld.CrossSectionAreaSqMm!.Value, 17.5, 18.5);

            await backend.ManageWeldAsync(new ManageWeldRequest(WeldManageAction.Delete, weld.Name));
            Assert.Empty(await backend.ListWeldsAsync());
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
        }
    }

    [Fact]
    public async Task Live_AssemblyWeldment_FilletWeld_LabelWeld_And_Lifecycle()
    {
        if (!IsLiveEnabled) return;
        await using var backend = LiveTestBackendFactory.Create();
        string tmpDir = Path.Combine(Path.GetTempPath(), $"se-t8i8-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);
        try
        {
            await backend.ConnectAsync(launchIfNotRunning: true);

            string plateAPath = Path.Combine(tmpDir, "PlateA.par");
            string plateBPath = Path.Combine(tmpDir, "PlateB.par");

            // PlateA: X∈[0,40], Y∈[0,40], Z∈[0,10] (top face Z=10)
            await backend.CreateNewPartAsync();
            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(40, 40, 10, StandardPlane.TopXY, CenterXMm: 20, CenterYMm: 20));
            await backend.SaveDocumentAsync(plateAPath);

            // PlateB: X∈[0,40], Y∈[0,10], Z∈[0,40] (when placed at z=10, front face Y=10 meets PlateA top face Z=10 along 40 mm)
            await backend.CreateNewPartAsync();
            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(40, 10, 40, StandardPlane.TopXY, CenterXMm: 20, CenterYMm: 5));
            await backend.SaveDocumentAsync(plateBPath);

            await backend.CreateNewAssemblyAsync();
            var occA = await backend.AddAssemblyOccurrenceAsync(plateAPath, 0, 0, 0);
            var occB = await backend.AddAssemblyOccurrenceAsync(plateBPath, 0, 0, 10);

            var cfg = await backend.ConfigureWeldmentAsync(new ConfigureWeldmentRequest(
                Enabled: true,
                BeadMaterial: "Steel",
                BeadDensityKgPerM3: 7850));
            Assert.True(cfg.IsWeldmentAssembly);
            Assert.InRange(cfg.BeadDensityKgPerM3, 7849.0, 7851.0);

            double volBefore = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;

            var facesA = await backend.QueryOccurrenceFacesAsync(occA.Name, "Planar");
            var plateATop = facesA.First(f => Math.Abs(f.MinMm.Z - 10) < 0.1 && Math.Abs(f.MaxMm.Z - 10) < 0.1);
            var facesB = await backend.QueryOccurrenceFacesAsync(occB.Name, "Planar");
            var plateBFront = facesB.First(f => Math.Abs(f.MinMm.Y - 10) < 0.1 && Math.Abs(f.MaxMm.Y - 10) < 0.1);

            var filletRes = await backend.AddFilletWeldAsync(new FilletWeldRequest(
                [new WeldFaceTarget(plateATop.Index, occA.Name)],
                [new WeldFaceTarget(plateBFront.Index, occB.Name)],
                BaseThicknessMm: 5.0,
                SetbackType: FilletWeldSetbackType.EqualSetback,
                LabelWeld: new LabelWeldSpec(TopType: WeldSymbolType.Fillet, TopNote1: "5")));
            Assert.True(filletRes.Success);

            using var data = JsonDocument.Parse(JsonSerializer.Serialize(filletRes.Details, JsonOpts));
            double beadVol = data.RootElement.GetProperty("BeadVolumeCubicMm").GetDouble();
            Assert.InRange(beadVol, 495.0, 505.0);

            double volAfter = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
            Assert.InRange(volAfter - volBefore, 490.0, 510.0);

            var bodies = await backend.ManageAssemblyBodyAsync(new ManageAssemblyBodyRequest(AssemblyBodyAction.List));
            Assert.Contains(bodies.Bodies, b => b.BodyType == "WeldBeadBody" && b.VolumeCubicMm is >= 495.0 and <= 505.0);

            var labelRes = await backend.AddLabelWeldAsync(new LabelWeldRequest(
                [new WeldEdgeTarget(1, occA.Name)],
                new LabelWeldSpec(TopType: WeldSymbolType.Fillet, TopNote1: "5")));
            Assert.True(labelRes.Success);

            var welds = await backend.ListWeldsAsync();
            var asmFillet = Assert.Single(welds, w => w.Kind == WeldKind.Fillet);
            var asmLabel = Assert.Single(welds, w => w.Kind == WeldKind.Label);
            Assert.Equal("Assembly", asmFillet.DocumentScope);
            Assert.Equal("OK", asmFillet.Status);
            Assert.False(asmFillet.IsFailed);
            Assert.True(asmFillet.Visible);
            Assert.False(string.IsNullOrWhiteSpace(asmFillet.BeadBodyName));
            Assert.NotNull(asmFillet.BeadVolumeCubicMm);
            Assert.InRange(asmFillet.BeadVolumeCubicMm!.Value, 495.0, 505.0);
            Assert.NotNull(asmFillet.LabelWeld);
            Assert.Equal("Fillet", asmFillet.LabelWeld!.TopType);
            Assert.Equal("5", asmFillet.LabelWeld.TopNote1);
            Assert.NotNull(asmLabel.LabelWeld);
            Assert.Equal("Fillet", asmLabel.LabelWeld!.TopType);
            Assert.Equal("5", asmLabel.LabelWeld.TopNote1);

            // Unsupported assembly Add operations must throw NotSupportedException
            await Assert.ThrowsAsync<NotSupportedException>(() =>
                backend.AddGrooveWeldAsync(new GrooveWeldRequest(1, 2, 1, 2, 3, 4)));
            await Assert.ThrowsAsync<NotSupportedException>(() =>
                backend.AddStitchWeldAsync(new StitchWeldRequest("2", 8, 4)));

            // Full lifecycle on assembly fillet weld
            await backend.ManageWeldAsync(new ManageWeldRequest(WeldManageAction.Hide, asmFillet.Name));
            Assert.False((await backend.ListWeldsAsync()).Single(w => w.Name == asmFillet.Name).Visible);

            await backend.ManageWeldAsync(new ManageWeldRequest(WeldManageAction.Show, asmFillet.Name));
            Assert.True((await backend.ListWeldsAsync()).Single(w => w.Name == asmFillet.Name).Visible);

            await backend.ManageWeldAsync(new ManageWeldRequest(WeldManageAction.Suppress, asmFillet.Name));
            Assert.True((await backend.ListWeldsAsync()).Single(w => w.Name == asmFillet.Name).Suppressed);

            await backend.ManageWeldAsync(new ManageWeldRequest(WeldManageAction.Unsuppress, asmFillet.Name));
            Assert.False((await backend.ListWeldsAsync()).Single(w => w.Name == asmFillet.Name).Suppressed);

            await backend.ManageWeldAsync(new ManageWeldRequest(WeldManageAction.Recompute, asmFillet.Name));
            await backend.ManageWeldAsync(new ManageWeldRequest(WeldManageAction.Recompute));

            await backend.ManageWeldAsync(new ManageWeldRequest(WeldManageAction.Delete, asmFillet.Name));
            Assert.DoesNotContain(await backend.ListWeldsAsync(), w => w.Name == asmFillet.Name);
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
            LiveTestCleanup.DeleteDirectoryBestEffort(tmpDir);
        }
    }

    [Fact]
    public async Task Live_WeldmentTools_EndToEndViaMcpToolLayer()
    {
        if (!IsLiveEnabled) return;
        await using var backend = LiveTestBackendFactory.Create();
        try
        {
            await backend.ConnectAsync(launchIfNotRunning: true);
            await CreateLBracketPartAsync(backend, legLenMm: 30, thickMm: 10, extrudeLenMm: 40);
            var (baseIdx, targetIdx) = await FindLBracketInnerCornerFacesAsync(backend, thickMm: 10);

            var tools = new WeldmentTools(backend);
            string addJson = await tools.AddFilletWeldAsync(
                JsonSerializer.Serialize(new[] { new { faceIndex = baseIdx } }),
                JsonSerializer.Serialize(new[] { new { faceIndex = targetIdx } }),
                5.0,
                labelWeldJson: "{\"topType\":\"Fillet\",\"topNote1\":\"5\"}");

            using (var doc = JsonDocument.Parse(addJson))
            {
                Assert.True(doc.RootElement.GetProperty("Success").GetBoolean());
                Assert.InRange(doc.RootElement.GetProperty("Details").GetProperty("BeadVolumeCubicMm").GetDouble(), 495.0, 505.0);
            }

            string listJson = await tools.ListWeldsAsync();
            string weldName;
            using (var doc = JsonDocument.Parse(listJson))
            {
                Assert.Equal(1, doc.RootElement.GetArrayLength());
                weldName = doc.RootElement[0].GetProperty("Name").GetString()!;
            }

            string delJson = await tools.ManageWeldAsync("Delete", weldName);
            using (var doc = JsonDocument.Parse(delJson))
                Assert.True(doc.RootElement.GetProperty("Success").GetBoolean());
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
        }
    }
}
