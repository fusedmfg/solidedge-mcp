using System.IO.Compression;
using System.Text;
using System.Text.Json;
using CadMcp.Core.Models;
using CadMcp.Server.Tools;
using CadMcp.SolidEdge;
using CadMcp.SolidEdge.Interop;
using CadMcp.Tests.ModelLibrary;
using Xunit;

namespace CadMcp.Tests;

[Collection("SolidEdgeLive")]
public sealed class Issues58To60Tests
{
    private static bool IsLiveEnabled =>
        string.Equals(Environment.GetEnvironmentVariable("SOLIDEDGE_LIVE_TESTS"), "1", StringComparison.Ordinal);

    // =========================================================================
    // Headless Unit Tests (always run)
    // =========================================================================

    [Theory]
    [InlineData("mm", 1.0)]
    [InlineData("millimeter", 1.0)]
    [InlineData("cm", 10.0)]
    [InlineData("m", 1000.0)]
    [InlineData("inch", 25.4)]
    [InlineData("in", 25.4)]
    [InlineData("ft", 304.8)]
    public void Issue60_ResolveImportUnitsMmPerUnit_MapsKnownUnits(string unit, double expectedMm)
    {
        double? actual = SolidEdgeBackend.ResolveImportUnitsMmPerUnit(unit);
        Assert.NotNull(actual);
        Assert.Equal(expectedMm, actual!.Value, 6);
    }

    [Theory]
    [InlineData("native")]
    [InlineData("auto")]
    public void Issue60_ResolveImportUnitsMmPerUnit_NativeReturnsNull(string unit)
    {
        Assert.Null(SolidEdgeBackend.ResolveImportUnitsMmPerUnit(unit));
    }

    [Fact]
    public void Issue60_ResolveImportUnitsMmPerUnit_RejectsUnknown()
    {
        Assert.Throws<ArgumentException>(() => SolidEdgeBackend.ResolveImportUnitsMmPerUnit("furlongs"));
    }

    [Theory]
    [InlineData("[Options]\nImport Units=Inch\n", 25.4)]
    [InlineData("[Options]\nImport Units=Millimeter\n", 1.0)]
    [InlineData("[Options]\nImport Units=Meter\n", 1000.0)]
    [InlineData("[Options]\n;Import Units=Millimeter\nOther=1\n", 25.4)]
    public void Issue60_ParseStlIniImportUnitMmPerUnit_ReadsSetting(string ini, double expectedMm)
    {
        Assert.Equal(expectedMm, SolidEdgeBackend.ParseStlIniImportUnitMmPerUnit(ini), 6);
    }

    [Fact]
    public void Issue60_ThreeMfToStlConverter_ConvertsMillimeterBoxWithTransform()
    {
        string tmpDir = Path.Combine(Path.GetTempPath(), $"cadmcp_3mf_unit_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);
        try
        {
            string mfPath = Path.Combine(tmpDir, "box.3mf");
            string stlPath = Path.Combine(tmpDir, "box.stl");
            WriteBox3Mf(mfPath, 10, 20, 30, unit: "millimeter", tx: 5, ty: 0, tz: 0);

            // Convert into Inch target (25.4 mm/unit) as Solid Edge SESTL.ini defaults to Inch
            var res = ThreeMfToStlConverter.ConvertToBinaryStl(mfPath, stlPath, targetStlMmPerUnit: 25.4);
            Assert.Equal("millimeter", res.SourceUnit);
            Assert.Equal(1.0, res.SourceMmPerUnit, 6);
            Assert.Equal(12, res.TriangleCount);
            Assert.Equal(1, res.ObjectCount);
            Assert.True(File.Exists(stlPath));

            // Binary STL size = 80 header + 4 count + 12 * 50 = 684 bytes
            Assert.Equal(80 + 4 + 12 * 50, new FileInfo(stlPath).Length);

            using var br = new BinaryReader(File.OpenRead(stlPath));
            br.ReadBytes(80);
            uint triCount = br.ReadUInt32();
            Assert.Equal(12u, triCount);

            float minX = float.PositiveInfinity, maxX = float.NegativeInfinity;
            float minY = float.PositiveInfinity, maxY = float.NegativeInfinity;
            float minZ = float.PositiveInfinity, maxZ = float.NegativeInfinity;
            for (int t = 0; t < triCount; t++)
            {
                br.ReadSingle(); br.ReadSingle(); br.ReadSingle(); // normal
                for (int v = 0; v < 3; v++)
                {
                    float x = br.ReadSingle(), y = br.ReadSingle(), z = br.ReadSingle();
                    minX = Math.Min(minX, x); maxX = Math.Max(maxX, x);
                    minY = Math.Min(minY, y); maxY = Math.Max(maxY, y);
                    minZ = Math.Min(minZ, z); maxZ = Math.Max(maxZ, z);
                }
                br.ReadUInt16();
            }

            // Translated by +5 mm in X: [5..15] mm -> divided by 25.4 for Inch STL
            Assert.InRange(minX * 25.4, 4.99, 5.01);
            Assert.InRange(maxX * 25.4, 14.99, 15.01);
            Assert.InRange((maxY - minY) * 25.4, 19.99, 20.01);
            Assert.InRange((maxZ - minZ) * 25.4, 29.99, 30.01);
        }
        finally
        {
            if (Directory.Exists(tmpDir)) Directory.Delete(tmpDir, true);
        }
    }

    [Fact]
    public void Issue60_ThreeMfToStlConverter_MirroredTransformPreservesOutwardNormals()
    {
        string tmpDir = Path.Combine(Path.GetTempPath(), $"cadmcp_3mf_mir_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);
        try
        {
            string mfPath = Path.Combine(tmpDir, "mirrored.3mf");
            string stlPath = Path.Combine(tmpDir, "mirrored.stl");
            // Mirror across YZ plane (scaleX = -1, det = -1) -> box moves from [0..10] to [-10..0]
            WriteBox3Mf(mfPath, 10, 10, 10, unit: "millimeter", tx: 0, ty: 0, tz: 0, transformOverride: "-1 0 0 0 1 0 0 0 1 0 0 0");

            var res = ThreeMfToStlConverter.ConvertToBinaryStl(mfPath, stlPath, targetStlMmPerUnit: 1.0);
            Assert.Equal(12, res.TriangleCount);

            using var br = new BinaryReader(File.OpenRead(stlPath));
            br.ReadBytes(80);
            uint triCount = br.ReadUInt32();
            int checkedXNeg = 0, checkedXPos = 0;
            for (int t = 0; t < triCount; t++)
            {
                float nx = br.ReadSingle(), ny = br.ReadSingle(), nz = br.ReadSingle();
                float ax = br.ReadSingle(), ay = br.ReadSingle(), az = br.ReadSingle();
                float bx = br.ReadSingle(), by = br.ReadSingle(), bz = br.ReadSingle();
                float cx = br.ReadSingle(), cy = br.ReadSingle(), cz = br.ReadSingle();
                br.ReadUInt16();

                // Face at x = -10 must have outward normal (-1, 0, 0)
                if (Math.Abs(ax + 10) < 0.01 && Math.Abs(bx + 10) < 0.01 && Math.Abs(cx + 10) < 0.01)
                {
                    Assert.InRange(nx, -1.01f, -0.99f);
                    checkedXNeg++;
                }
                // Face at x = 0 must have outward normal (+1, 0, 0)
                if (Math.Abs(ax) < 0.01 && Math.Abs(bx) < 0.01 && Math.Abs(cx) < 0.01)
                {
                    Assert.InRange(nx, 0.99f, 1.01f);
                    checkedXPos++;
                }
            }
            Assert.Equal(2, checkedXNeg);
            Assert.Equal(2, checkedXPos);
        }
        finally
        {
            if (Directory.Exists(tmpDir)) Directory.Delete(tmpDir, true);
        }
    }

    [Theory]
    [InlineData(1216476310, "OK")]
    [InlineData(1216476311, "Failed")]
    [InlineData(1216476312, "Warned")]
    [InlineData(1216476313, "Suppressed")]
    [InlineData(1216476314, "RolledBack")]
    [InlineData(999, "Unknown(999)")]
    public void Issue59_FormatFeatureStatus_MapsConstants(int code, string expected)
    {
        Assert.Equal(expected, SeConstants.FormatFeatureStatus(code));
    }

    [Theory]
    [InlineData(462094706, "ExtrudedProtrusion")]
    [InlineData(462094714, "ExtrudedCutout")]
    [InlineData(462094722, "Hole")]
    [InlineData(462094738, "Round")]
    [InlineData(462094742, "Chamfer")]
    [InlineData(2057842144, "LoftedProtrusion")]
    [InlineData(-1042199833, "FeatureGroup")]
    public void Issue59_FormatFeatureType_MapsConstants(int code, string expected)
    {
        Assert.Equal(expected, SeConstants.FormatFeatureType(code));
    }

    [Fact]
    public async Task Issues58To60_McpTools_WireCleanlyThroughRecordingBackend()
    {
        await using var rec = new RecordingCadBackend();
        await rec.CreateNewPartAsync();

        var sketchTools = new SketchTools(rec);
        string skJson = await sketchTools.CreateSketchAsync(
            plane: "TopXY",
            planeOffsetMm: 0,
            pointsJson: "[{\"x\":0,\"y\":0},{\"x\":20,\"y\":0},{\"x\":20,\"y\":10},{\"x\":0,\"y\":10}]",
            name: "Base_Sk");
        Assert.Contains("Base_Sk", skJson);

        string listJson = await sketchTools.ListSketchesAsync();
        Assert.Equal("[]", listJson.Trim());

        string extJson = await sketchTools.ExtrudeFromSketchAsync(depthMm: 10, sketchNameOrIndex: "Base_Sk");
        Assert.Contains("ExtrudedProtrusion", extJson);

        string loftJson = await sketchTools.LoftFromSketchesAsync("[\"Sk1\",\"Sk2\"]");
        Assert.Contains("LoftedProtrusion", loftJson);

        var lifecycleTools = new FeatureLifecycleTools(rec);
        string grpJson = await lifecycleTools.GroupFeaturesAsync("Slice_Group", startIndex: 1, endIndex: 2);
        Assert.Contains("Slice_Group", grpJson);

        string cleanJson = await lifecycleTools.CleanupFailedFeaturesAsync(dryRun: true);
        Assert.Contains("CleanupFailedFeatures", cleanJson);
    }

    // =========================================================================
    // Live Solid Edge 2026 Integration Tests (SOLIDEDGE_LIVE_TESTS=1)
    // =========================================================================

    [Fact]
    [Trait("Category", "LiveSolidEdge")]
    public async Task Issue60_Live_ImportStlMillimetersAndMultiShellScale()
    {
        if (!IsLiveEnabled) return;

        string tmpDir = Path.Combine(Path.GetTempPath(), $"se_i60_stl_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);
        string stlPath = Path.Combine(tmpDir, "two_shells.stl");
        WriteTwoCubeAsciiStl(stlPath, cubeSize: 10.0, secondOffsetX: 30.0);

        await using var backend = new SolidEdgeBackend();
        try
        {
            await backend.ConnectAsync(launchIfNotRunning: true, visible: false);

            // 1. Default ImportUnits="mm" should import 2 shells at exact mm scale (40x10x10 mm, 2000 mm³), NOT 25.4x!
            var res = await backend.ImportMeshAsync(new ImportMeshRequest(stlPath));
            Assert.True(res.Success, res.Message);
            using var docJson = JsonDocument.Parse(JsonSerializer.Serialize(res.Details));
            var root = docJson.RootElement;
            Assert.Equal(2, root.GetProperty("BodyCount").GetInt32());
            Assert.Equal(2, root.GetProperty("ScaledBodyCount").GetInt32());
            Assert.InRange(root.GetProperty("VolumeCubicMm").GetDouble(), 1950.0, 2050.0);
            var bbox = root.GetProperty("BoundingBoxMm");
            Assert.InRange(bbox.GetProperty("SizeXMm").GetDouble(), 39.5, 40.5);
            Assert.InRange(bbox.GetProperty("SizeYMm").GetDouble(), 9.5, 10.5);
            Assert.InRange(bbox.GetProperty("SizeZMm").GetDouble(), 9.5, 10.5);

            await backend.CloseDocumentAsync(saveChanges: false, forceDiscard: true);

            // 2. Explicit 2x scale across both shells -> 80x20x20 mm, 16000 mm³
            var res2 = await backend.ImportMeshAsync(new ImportMeshRequest(stlPath, ScaleX: 2.0, ScaleY: 2.0, ScaleZ: 2.0, ImportUnits: "mm"));
            Assert.True(res2.Success, res2.Message);
            using var docJson2 = JsonDocument.Parse(JsonSerializer.Serialize(res2.Details));
            var root2 = docJson2.RootElement;
            Assert.Equal(2, root2.GetProperty("BodyCount").GetInt32());
            Assert.Equal(2, root2.GetProperty("ScaledBodyCount").GetInt32());
            Assert.InRange(root2.GetProperty("VolumeCubicMm").GetDouble(), 15600.0, 16400.0);
            var bbox2 = root2.GetProperty("BoundingBoxMm");
            Assert.InRange(bbox2.GetProperty("SizeXMm").GetDouble(), 79.0, 81.0);
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
            LiveTestCleanup.DeleteDirectoryBestEffort(tmpDir);
        }
    }

    [Fact]
    [Trait("Category", "LiveSolidEdge")]
    public async Task Issue60_Live_Import3MfMillimeter()
    {
        if (!IsLiveEnabled) return;

        string tmpDir = Path.Combine(Path.GetTempPath(), $"se_i60_3mf_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);
        string mfPath = Path.Combine(tmpDir, "part.3mf");
        WriteBox3Mf(mfPath, 10, 20, 30, unit: "millimeter", tx: 0, ty: 0, tz: 0);

        await using var backend = new SolidEdgeBackend();
        try
        {
            await backend.ConnectAsync(launchIfNotRunning: true, visible: false);
            var res = await backend.ImportMeshAsync(new ImportMeshRequest(mfPath));
            Assert.True(res.Success, res.Message);

            using var docJson = JsonDocument.Parse(JsonSerializer.Serialize(res.Details));
            var root = docJson.RootElement;
            Assert.Equal(1, root.GetProperty("BodyCount").GetInt32());
            Assert.Equal("millimeter", root.GetProperty("ImportUnits").GetString());
            Assert.InRange(root.GetProperty("VolumeCubicMm").GetDouble(), 5850.0, 6150.0);
            var bbox = root.GetProperty("BoundingBoxMm");
            Assert.InRange(bbox.GetProperty("SizeXMm").GetDouble(), 9.5, 10.5);
            Assert.InRange(bbox.GetProperty("SizeYMm").GetDouble(), 19.5, 20.5);
            Assert.InRange(bbox.GetProperty("SizeZMm").GetDouble(), 29.5, 30.5);
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
            LiveTestCleanup.DeleteDirectoryBestEffort(tmpDir);
        }
    }

    [Fact]
    [Trait("Category", "LiveSolidEdge")]
    public async Task Issue59_Live_FeatureHealthStatus_GroupFeatures_And_CleanupFailed()
    {
        if (!IsLiveEnabled) return;

        await using var backend = new SolidEdgeBackend();
        try
        {
            await backend.ConnectAsync(launchIfNotRunning: true, visible: false);
            await backend.CreateNewPartAsync();

            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(40, 40, 10));
            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(20, 20, 10, PlaneOffsetMm: 10));
            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(10, 10, 10, PlaneOffsetMm: 20));

            // 1. ListFeatures populates Status ("OK"), IsFailed (false), and human-readable FeatureType ("ExtrudedProtrusion")
            var feats = await backend.ListFeaturesAsync();
            Assert.Equal(3, feats.Count);
            foreach (var f in feats)
            {
                Assert.Equal("OK", f.Status);
                Assert.False(f.IsFailed);
                Assert.Equal("ExtrudedProtrusion", f.FeatureType);
            }

            // 2. GroupFeatures by 1-based range (features 1..2)
            var grpRes = await backend.GroupFeaturesAsync(new GroupFeaturesRequest("Base_Slices", StartIndex: 1, EndIndex: 2));
            Assert.True(grpRes.Success, grpRes.Message);
            Assert.Equal("Base_Slices", grpRes.FeatureName);

            // 2b. GroupFeatures by FeatureNames (AddFeatureGroupsBySet COM path)
            var grpSetRes = await backend.GroupFeaturesAsync(new GroupFeaturesRequest("Top_Slice_Set", FeatureNames: [feats[2].Name]));
            Assert.True(grpSetRes.Success, grpSetRes.Message);
            Assert.Equal("Top_Slice_Set", grpSetRes.FeatureName);

            // 3. BatchExtrudePolygons with DeleteFailedFeatures=true and a non-intersecting cutout leaves 0 failed features
            var batchRes = await backend.BatchExtrudePolygonsAsync(new BatchExtrudePolygonsRequest(
                Slices:
                [
                    new BatchSliceItem("TopXY", 30, 5, ExtrudeDirection.Positive, IsCutout: false,
                        PolygonPointsMm: [new(-4, -4), new(4, -4), new(4, 4), new(-4, 4)]),
                    new BatchSliceItem("TopXY", 500, 5, ExtrudeDirection.Positive, IsCutout: true,
                        PolygonPointsMm: [new(200, 200), new(210, 200), new(210, 210), new(200, 210)])
                ],
                ContinueOnError: true,
                DeleteFailedFeatures: true));
            Assert.False(batchRes.Success); // 1 slice failed

            var featsAfterBatch = await backend.ListFeaturesAsync();
            Assert.DoesNotContain(featsAfterBatch, f => f.IsFailed);

            // 4. Create an actual failed feature (DeleteFailedFeatures=false), verify dryRun detects it, then clean it up live
            _ = await backend.BatchExtrudePolygonsAsync(new BatchExtrudePolygonsRequest(
                Slices:
                [
                    new BatchSliceItem("TopXY", 500, 5, ExtrudeDirection.Positive, IsCutout: true,
                        PolygonPointsMm: [new(200, 200), new(210, 200), new(210, 210), new(200, 210)])
                ],
                ContinueOnError: true,
                DeleteFailedFeatures: false));

            var dryRes = await backend.CleanupFailedFeaturesAsync(dryRun: true);
            Assert.True(dryRes.Success, dryRes.Message);
            using (var dryJson = JsonDocument.Parse(JsonSerializer.Serialize(dryRes.Details)))
            {
                Assert.True(dryJson.RootElement.GetProperty("FoundCount").GetInt32() >= 1,
                    $"Expected at least 1 failed feature in dryRun, got: {dryRes.Message}");
            }

            var cleanRes = await backend.CleanupFailedFeaturesAsync(dryRun: false);
            Assert.True(cleanRes.Success, cleanRes.Message);
            using (var cleanJson = JsonDocument.Parse(JsonSerializer.Serialize(cleanRes.Details)))
            {
                Assert.True(cleanJson.RootElement.GetProperty("DeletedCount").GetInt32() >= 1);
                Assert.Equal(0, cleanJson.RootElement.GetProperty("RemainingFailedCount").GetInt32());
            }
            var featsAfterClean = await backend.ListFeaturesAsync();
            Assert.DoesNotContain(featsAfterClean, f => f.IsFailed);
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
        }
    }

    [Fact]
    [Trait("Category", "LiveSolidEdge")]
    public async Task Issue58_Live_StandaloneSketches_BatchCreate_List_ExtrudeAndLoft()
    {
        if (!IsLiveEnabled) return;

        string tmpDir = Path.Combine(Path.GetTempPath(), $"se_i58_sk_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);
        await using var backend = new SolidEdgeBackend();
        try
        {
            await backend.ConnectAsync(launchIfNotRunning: true, visible: false);
            await backend.CreateNewPartAsync();

            // 1. Create single standalone polygon sketch
            var sk1Res = await backend.CreateSketchAsync(new CreateSketchRequest(
                Plane: PlaneReference.TopXY,
                PlaneOffsetMm: 0,
                PointsMm: [new(-20, -15), new(20, -15), new(20, 15), new(-20, 15)],
                Name: "Base_Rect_Sk",
                Visible: true));
            Assert.True(sk1Res.Success, sk1Res.Message);

            // 2. Batch-create 2 more standalone sketches from a JSON file (one smooth spline, one polygon)
            string sketchesFile = Path.Combine(tmpDir, "sketches.json");
            var batchItems = new[]
            {
                new BatchSketchItem("TopXY", 10, PointsMm: [new(-10, -10), new(10, -10), new(10, 10), new(-10, 10)], SmoothSpline: true, Name: "Mid_Spline_Sk", Visible: true),
                new BatchSketchItem("TopXY", 25, PointsMm: [new(-5, -5), new(5, -5), new(5, 5), new(-5, 5)], SmoothSpline: false, Name: "Top_Poly_Sk", Visible: false)
            };
            File.WriteAllText(sketchesFile, JsonSerializer.Serialize(batchItems));

            var batchSkRes = await backend.BatchCreateSketchesAsync(new BatchCreateSketchesRequest(SketchesFilePath: sketchesFile));
            Assert.True(batchSkRes.Success, batchSkRes.Message);

            // 3. ListSketches verifies all 3 standalone sketches including plane origin & normal
            var sketches = await backend.ListSketchesAsync();
            Assert.Equal(3, sketches.Count);
            Assert.Equal("Base_Rect_Sk", sketches[0].Name);
            Assert.True(sketches[0].Visible);
            Assert.True(sketches[0].CurveCount >= 4);
            Assert.NotNull(sketches[0].OriginMm);
            Assert.InRange(sketches[0].OriginMm!.Z, -0.1, 0.1);
            Assert.Equal("Mid_Spline_Sk", sketches[1].Name);
            Assert.NotNull(sketches[1].OriginMm);
            Assert.InRange(sketches[1].OriginMm!.Z, 9.9, 10.1);
            Assert.Equal("Top_Poly_Sk", sketches[2].Name);
            Assert.False(sketches[2].Visible);
            Assert.NotNull(sketches[2].OriginMm);
            Assert.InRange(sketches[2].OriginMm!.Z, 24.9, 25.1);

            // 4. Extrude from standalone sketch "Base_Rect_Sk" with HideSketchesAfter=true -> 40*30*10 = 12000 mm³
            var extRes = await backend.ExtrudeFromSketchAsync(new ExtrudeFromSketchRequest(
                SketchNameOrIndex: "Base_Rect_Sk",
                DepthMm: 10.0,
                Direction: ExtrudeDirection.Positive,
                HideSketchesAfter: true));
            Assert.True(extRes.Success, extRes.Message);
            var mp = await backend.GetMassPropertiesAsync();
            Assert.InRange(mp.VolumeCubicMm, 11800.0, 12200.0);

            // Standalone sketches remain in doc.Sketches and Base_Rect_Sk is now hidden
            var sketchesAfterExt = await backend.ListSketchesAsync();
            Assert.Equal(3, sketchesAfterExt.Count);
            Assert.False(sketchesAfterExt[0].Visible);

            await backend.CloseDocumentAsync(saveChanges: false, forceDiscard: true);

            // 5. Fresh part: create 2 standalone SMOOTH SPLINE sketches and loft across them (tests BSplineCurves2d.GetNode live)
            await backend.CreateNewPartAsync();
            await backend.CreateSketchAsync(new CreateSketchRequest(
                Plane: PlaneReference.TopXY,
                PlaneOffsetMm: 0,
                PointsMm: [new(-20, -20), new(20, -20), new(20, 20), new(-20, 20)],
                SmoothSpline: true,
                Name: "Loft_Sec_0"));
            await backend.CreateSketchAsync(new CreateSketchRequest(
                Plane: PlaneReference.TopXY,
                PlaneOffsetMm: 30,
                PointsMm: [new(-10, -10), new(10, -10), new(10, 10), new(-10, 10)],
                SmoothSpline: true,
                Name: "Loft_Sec_30"));

            var loftRes = await backend.LoftFromSketchesAsync(new LoftFromSketchesRequest(
                SketchNamesOrIndices: ["Loft_Sec_0", "Loft_Sec_30"]));
            Assert.True(loftRes.Success, loftRes.Message);

            var mpLoft = await backend.GetMassPropertiesAsync();
            Assert.True(mpLoft.VolumeCubicMm > 10000.0, $"Expected positive lofted spline volume, got {mpLoft.VolumeCubicMm} mm³.");
            var bboxLoft = await backend.GetBoundingBoxAsync();
            Assert.InRange(bboxLoft.SizeZMm, 29.5, 30.5);
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
            LiveTestCleanup.DeleteDirectoryBestEffort(tmpDir);
        }
    }

    // =========================================================================
    // Test Geometry Helpers
    // =========================================================================

    private static void WriteTwoCubeAsciiStl(string path, double cubeSize, double secondOffsetX)
    {
        var sb = new StringBuilder();
        sb.AppendLine("solid two_cubes");
        AppendCubeTriangles(sb, 0, 0, 0, cubeSize);
        AppendCubeTriangles(sb, secondOffsetX, 0, 0, cubeSize);
        sb.AppendLine("endsolid two_cubes");
        File.WriteAllText(path, sb.ToString(), Encoding.ASCII);
    }

    private static void AppendCubeTriangles(StringBuilder sb, double ox, double oy, double oz, double s)
    {
        double x0 = ox, x1 = ox + s, y0 = oy, y1 = oy + s, z0 = oz, z1 = oz + s;
        void Tri(double nx, double ny, double nz, (double x, double y, double z) a, (double x, double y, double z) b, (double x, double y, double z) c)
        {
            sb.AppendLine($"  facet normal {nx} {ny} {nz}");
            sb.AppendLine("    outer loop");
            sb.AppendLine($"      vertex {a.x} {a.y} {a.z}");
            sb.AppendLine($"      vertex {b.x} {b.y} {b.z}");
            sb.AppendLine($"      vertex {c.x} {c.y} {c.z}");
            sb.AppendLine("    endloop");
            sb.AppendLine("  endfacet");
        }
        Tri(0, 0, -1, (x0, y0, z0), (x0, y1, z0), (x1, y1, z0));
        Tri(0, 0, -1, (x0, y0, z0), (x1, y1, z0), (x1, y0, z0));
        Tri(0, 0, 1, (x0, y0, z1), (x1, y1, z1), (x0, y1, z1));
        Tri(0, 0, 1, (x0, y0, z1), (x1, y0, z1), (x1, y1, z1));
        Tri(0, -1, 0, (x0, y0, z0), (x1, y0, z0), (x1, y0, z1));
        Tri(0, -1, 0, (x0, y0, z0), (x1, y0, z1), (x0, y0, z1));
        Tri(0, 1, 0, (x0, y1, z0), (x1, y1, z1), (x1, y1, z0));
        Tri(0, 1, 0, (x0, y1, z0), (x0, y1, z1), (x1, y1, z1));
        Tri(-1, 0, 0, (x0, y0, z0), (x0, y0, z1), (x0, y1, z1));
        Tri(-1, 0, 0, (x0, y0, z0), (x0, y1, z1), (x0, y1, z0));
        Tri(1, 0, 0, (x1, y0, z0), (x1, y1, z1), (x1, y0, z1));
        Tri(1, 0, 0, (x1, y0, z0), (x1, y1, z0), (x1, y1, z1));
    }

    private static void WriteBox3Mf(string path, double sx, double sy, double sz, string unit, double tx, double ty, double tz, string? transformOverride = null)
    {
        if (File.Exists(path)) File.Delete(path);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        WriteEntry(zip, "[Content_Types].xml", """
            <?xml version="1.0" encoding="UTF-8"?>
            <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
              <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml" />
              <Default Extension="model" ContentType="application/vnd.ms-package.3dmanufacturing-3dmodel+xml" />
            </Types>
            """);
        WriteEntry(zip, "_rels/.rels", """
            <?xml version="1.0" encoding="UTF-8"?>
            <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
              <Relationship Target="/3D/3dmodel.model" Id="rel0" Type="http://schemas.microsoft.com/3dmanufacturing/2013/01/3dmodel" />
            </Relationships>
            """);
        string transformAttr = !string.IsNullOrWhiteSpace(transformOverride)
            ? $" transform=\"{transformOverride}\""
            : ((tx != 0 || ty != 0 || tz != 0)
                ? $" transform=\"1 0 0 0 1 0 0 0 1 {tx} {ty} {tz}\""
                : "");
        WriteEntry(zip, "3D/3dmodel.model", $"""
            <?xml version="1.0" encoding="UTF-8"?>
            <model unit="{unit}" xml:lang="en-US" xmlns="http://schemas.microsoft.com/3dmanufacturing/core/2015/02">
              <resources>
                <object id="1" type="model">
                  <mesh>
                    <vertices>
                      <vertex x="0" y="0" z="0" />
                      <vertex x="{sx}" y="0" z="0" />
                      <vertex x="{sx}" y="{sy}" z="0" />
                      <vertex x="0" y="{sy}" z="0" />
                      <vertex x="0" y="0" z="{sz}" />
                      <vertex x="{sx}" y="0" z="{sz}" />
                      <vertex x="{sx}" y="{sy}" z="{sz}" />
                      <vertex x="0" y="{sy}" z="{sz}" />
                    </vertices>
                    <triangles>
                      <triangle v1="0" v2="2" v3="1" />
                      <triangle v1="0" v2="3" v3="2" />
                      <triangle v1="4" v2="5" v3="6" />
                      <triangle v1="4" v2="6" v3="7" />
                      <triangle v1="0" v2="1" v3="5" />
                      <triangle v1="0" v2="5" v3="4" />
                      <triangle v1="2" v2="3" v3="7" />
                      <triangle v1="2" v2="7" v3="6" />
                      <triangle v1="0" v2="4" v3="7" />
                      <triangle v1="0" v2="7" v3="3" />
                      <triangle v1="1" v2="2" v3="6" />
                      <triangle v1="1" v2="6" v3="5" />
                    </triangles>
                  </mesh>
                </object>
              </resources>
              <build>
                <item objectid="1"{transformAttr} />
              </build>
            </model>
            """);
    }

    private static void WriteEntry(ZipArchive zip, string name, string content)
    {
        var entry = zip.CreateEntry(name);
        using var sw = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        sw.Write(content);
    }
}
