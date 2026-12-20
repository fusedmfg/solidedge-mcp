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
public sealed class Issues61To63Tests
{
    private static bool IsLiveEnabled =>
        string.Equals(Environment.GetEnvironmentVariable("SOLIDEDGE_LIVE_TESTS"), "1", StringComparison.Ordinal);

    // =========================================================================
    // Headless Unit Tests (always run)
    // =========================================================================

    [Fact]
    public void Issue62_ThreeMfToStlConverter_ResolvesProductionExtensionExternalSubModels()
    {
        string tmpDir = Path.Combine(Path.GetTempPath(), $"cadmcp_3mf_prod_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);
        try
        {
            string mfPath = Path.Combine(tmpDir, "slicer_multi.3mf");
            string stlPath = Path.Combine(tmpDir, "slicer_multi.stl");
            WriteProductionExtension3Mf(mfPath, 10, 10, 10, secondOffsetX: 25);

            var res = ThreeMfToStlConverter.ConvertToBinaryStl(mfPath, stlPath, targetStlMmPerUnit: 1.0);
            Assert.Equal("millimeter", res.SourceUnit);
            Assert.Equal(24, res.TriangleCount); // Two 12-triangle boxes from external sub-model
            Assert.Equal(2, res.ObjectCount);
            Assert.Equal(80 + 4 + 24 * 50, new FileInfo(stlPath).Length);

            using var br = new BinaryReader(File.OpenRead(stlPath));
            br.ReadBytes(80);
            uint triCount = br.ReadUInt32();
            Assert.Equal(24u, triCount);

            float minX = float.PositiveInfinity, maxX = float.NegativeInfinity;
            for (int t = 0; t < triCount; t++)
            {
                br.ReadSingle(); br.ReadSingle(); br.ReadSingle();
                for (int v = 0; v < 3; v++)
                {
                    float x = br.ReadSingle();
                    br.ReadSingle(); br.ReadSingle();
                    minX = Math.Min(minX, x);
                    maxX = Math.Max(maxX, x);
                }
                br.ReadUInt16();
            }
            // Box 1: [0..10], Box 2 translated by +25: [25..35] -> aggregate X span [0..35]
            Assert.InRange(minX, -0.01f, 0.01f);
            Assert.InRange(maxX, 34.99f, 35.01f);
        }
        finally
        {
            if (Directory.Exists(tmpDir)) Directory.Delete(tmpDir, true);
        }
    }

    [Fact]
    public void Issue62_ThreeMfToStlConverter_ThrowsOnMissingProductionExtensionPart()
    {
        string tmpDir = Path.Combine(Path.GetTempPath(), $"cadmcp_3mf_miss_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);
        try
        {
            string mfPath = Path.Combine(tmpDir, "missing_sub.3mf");
            string stlPath = Path.Combine(tmpDir, "missing_sub.stl");
            using (var zip = ZipFile.Open(mfPath, ZipArchiveMode.Create))
            {
                WriteEntry(zip, "_rels/.rels", """
                    <?xml version="1.0" encoding="UTF-8"?>
                    <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                      <Relationship Target="/3D/3dmodel.model" Id="rel0" Type="http://schemas.microsoft.com/3dmanufacturing/2013/01/3dmodel" />
                    </Relationships>
                    """);
                WriteEntry(zip, "3D/3dmodel.model", """
                    <?xml version="1.0" encoding="UTF-8"?>
                    <model unit="millimeter" xmlns="http://schemas.microsoft.com/3dmanufacturing/core/2015/02" xmlns:p="http://schemas.microsoft.com/3dmanufacturing/production/2015/06">
                      <resources />
                      <build>
                        <item objectid="1" p:path="/3D/Objects/does_not_exist.model" />
                      </build>
                    </model>
                    """);
            }

            Assert.Throws<InvalidDataException>(() =>
                ThreeMfToStlConverter.ConvertToBinaryStl(mfPath, stlPath, targetStlMmPerUnit: 1.0));
        }
        finally
        {
            if (Directory.Exists(tmpDir)) Directory.Delete(tmpDir, true);
        }
    }

    [Fact]
    public void Issue62_ChainPolylinesIntoClosedLoopsMm_ChainsUnorderedAndReversedEdges()
    {
        // Square (0,0)-(10,0)-(10,10)-(0,10) given as 4 scrambled edges with 2 reversed
        var edges = new List<IReadOnlyList<Point2D>>
        {
            new Point2D[] { new(10, 0), new(10, 10) },
            new Point2D[] { new(0, 10), new(0, 0) },
            new Point2D[] { new(10, 0), new(0, 0) },   // reversed bottom edge
            new Point2D[] { new(0, 10), new(10, 10) }  // reversed top edge
        };

        var loops = SolidEdgeBackend.ChainPolylinesIntoClosedLoopsMm(edges, stitchToleranceMm: 0.1);
        Assert.Single(loops);
        Assert.Equal(4, loops[0].Count);

        // Open chain (3 segments missing closing edge) must NOT be emitted as a closed loop
        var openEdges = new List<IReadOnlyList<Point2D>>
        {
            new Point2D[] { new(0, 0), new(10, 0) },
            new Point2D[] { new(10, 0), new(10, 10) },
            new Point2D[] { new(10, 10), new(0, 10) }
        };
        var openLoops = SolidEdgeBackend.ChainPolylinesIntoClosedLoopsMm(openEdges, stitchToleranceMm: 0.1);
        Assert.Empty(openLoops);
    }

    [Fact]
    public void Issue62_ThreeMfToStlConverter_MixedUnitProductionExtensionDoesNotDoubleScaleTranslation()
    {
        string tmpDir = Path.Combine(Path.GetTempPath(), $"cadmcp_3mf_mix_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);
        try
        {
            // Root model is millimeter with +25 mm X translation; sub-model is 1x1x1 inch (=25.4 mm cube).
            // Expected X bounds in mm: [25.0 .. 50.4], NOT [25*25.4 .. 26*25.4].
            string mfPath = Path.Combine(tmpDir, "mixed_unit.3mf");
            string stlPath = Path.Combine(tmpDir, "mixed_unit.stl");
            using (var zip = ZipFile.Open(mfPath, ZipArchiveMode.Create))
            {
                WriteEntry(zip, "_rels/.rels", """
                    <?xml version="1.0" encoding="UTF-8"?>
                    <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                      <Relationship Target="/3D/3dmodel.model" Id="rel0" Type="http://schemas.microsoft.com/3dmanufacturing/2013/01/3dmodel" />
                    </Relationships>
                    """);
                WriteEntry(zip, "3D/3dmodel.model", """
                    <?xml version="1.0" encoding="UTF-8"?>
                    <model unit="millimeter" xmlns="http://schemas.microsoft.com/3dmanufacturing/core/2015/02" xmlns:p="http://schemas.microsoft.com/3dmanufacturing/production/2015/06">
                      <resources />
                      <build>
                        <item objectid="1" p:path="/3D/Objects/inch_cube.model" transform="1 0 0 0 1 0 0 0 1 25 0 0" />
                      </build>
                    </model>
                    """);
                WriteEntry(zip, "3D/Objects/inch_cube.model", """
                    <?xml version="1.0" encoding="UTF-8"?>
                    <model unit="inch" xmlns="http://schemas.microsoft.com/3dmanufacturing/core/2015/02">
                      <resources>
                        <object id="1" type="model">
                          <mesh>
                            <vertices>
                              <vertex x="0" y="0" z="0" /><vertex x="1" y="0" z="0" />
                              <vertex x="1" y="1" z="0" /><vertex x="0" y="1" z="0" />
                              <vertex x="0" y="0" z="1" /><vertex x="1" y="0" z="1" />
                              <vertex x="1" y="1" z="1" /><vertex x="0" y="1" z="1" />
                            </vertices>
                            <triangles>
                              <triangle v1="0" v2="2" v3="1" /><triangle v1="0" v2="3" v3="2" />
                              <triangle v1="4" v2="5" v3="6" /><triangle v1="4" v2="6" v3="7" />
                              <triangle v1="0" v2="1" v3="5" /><triangle v1="0" v2="5" v3="4" />
                              <triangle v1="2" v2="3" v3="7" /><triangle v1="2" v2="7" v3="6" />
                              <triangle v1="0" v2="4" v3="7" /><triangle v1="0" v2="7" v3="3" />
                              <triangle v1="1" v2="2" v3="6" /><triangle v1="1" v2="6" v3="5" />
                            </triangles>
                          </mesh>
                        </object>
                      </resources>
                    </model>
                    """);
            }

            var res = ThreeMfToStlConverter.ConvertToBinaryStl(mfPath, stlPath, targetStlMmPerUnit: 1.0);
            Assert.Equal(12, res.TriangleCount);
            using var br = new BinaryReader(File.OpenRead(stlPath));
            br.ReadBytes(80);
            uint triCount = br.ReadUInt32();
            float minX = float.PositiveInfinity, maxX = float.NegativeInfinity;
            for (int t = 0; t < triCount; t++)
            {
                br.ReadSingle(); br.ReadSingle(); br.ReadSingle();
                for (int v = 0; v < 3; v++)
                {
                    float x = br.ReadSingle();
                    br.ReadSingle(); br.ReadSingle();
                    minX = Math.Min(minX, x);
                    maxX = Math.Max(maxX, x);
                }
                br.ReadUInt16();
            }
            Assert.InRange(minX, 24.99f, 25.01f);
            Assert.InRange(maxX, 50.39f, 50.41f);
        }
        finally
        {
            if (Directory.Exists(tmpDir)) Directory.Delete(tmpDir, true);
        }
    }

    [Fact]
    public async Task Issues61To63_McpTools_WireCleanlyThroughRecordingBackend()
    {
        await using var rec = new RecordingCadBackend();
        await rec.CreateNewPartAsync();

        var skTools = new SketchTools(rec);
        string visJson = await skTools.SetSketchVisibleAsync(visible: false, all: true);
        Assert.Contains("SetSketchVisible", visJson);

        string renJson = await skTools.RenameSketchAsync("Sk1", "Sk1_Renamed");
        Assert.Contains("Sk1_Renamed", renJson);

        string delJson = await skTools.DeleteSketchAsync("Sk1_Renamed");
        Assert.Contains("Sk1_Renamed", delJson);

        string bsJson = await skTools.BlueSurfFromSketchesAsync("[\"Sk1\",\"Sk2\"]", wantEndCaps: true);
        Assert.Contains("BlueSurf_1", bsJson);

        var lfTools = new FeatureLifecycleTools(rec);
        string listGrp = await lfTools.ListFeatureGroupsAsync(bodyNameOrIndex: "1");
        Assert.Equal("[]", listGrp.Trim());

        string ungrp = await lfTools.UngroupFeaturesAsync("Group_1", bodyNameOrIndex: "1");
        Assert.Contains("Group_1", ungrp);

        var interopTools = new InteropTools(rec);
        string secJson = await interopTools.ExtractMeshSectionsAsync(
            basePlane: "TopXY", startOffsetMm: 0, endOffsetMm: 20, stepMm: 10,
            samplePolylines: true, createSketches: true, deleteIntersectionCurvesAfter: true);
        Assert.Contains("MeshSections", secJson);
    }

    // =========================================================================
    // Live Solid Edge 2026 Integration Tests (SOLIDEDGE_LIVE_TESTS=1)
    // =========================================================================

    [Fact]
    [Trait("Category", "LiveSolidEdge")]
    public async Task Issue61_Live_SketchLifecycle_And_BlueSurfFromSketches()
    {
        if (!IsLiveEnabled) return;

        await using var backend = new SolidEdgeBackend();
        try
        {
            await backend.ConnectAsync(launchIfNotRunning: true, visible: false);
            await backend.CreateNewPartAsync();

            await backend.CreateSketchAsync(new CreateSketchRequest(
                Plane: PlaneReference.TopXY, PlaneOffsetMm: 0,
                ShapeType: "Circle", DiameterMm: 40, Name: "Sk_0", Visible: true));
            await backend.CreateSketchAsync(new CreateSketchRequest(
                Plane: PlaneReference.TopXY, PlaneOffsetMm: 15,
                ShapeType: "Circle", DiameterMm: 30, Name: "Sk_15", Visible: true));
            await backend.CreateSketchAsync(new CreateSketchRequest(
                Plane: PlaneReference.TopXY, PlaneOffsetMm: 30,
                ShapeType: "Circle", DiameterMm: 20, Name: "Sk_30", Visible: true));
            await backend.CreateSketchAsync(new CreateSketchRequest(
                Plane: PlaneReference.TopXY, PlaneOffsetMm: 45,
                PointsMm: [new(-5, -5), new(5, -5), new(5, 5), new(-5, 5)],
                Name: "Sk_Temp", Visible: true));

            // 1. Hide all sketches, verify read-back
            var hideAll = await backend.SetSketchVisibleAsync(new SetSketchVisibleRequest(Visible: false, All: true));
            Assert.True(hideAll.Success, hideAll.Message);
            var afterHide = await backend.ListSketchesAsync();
            Assert.Equal(4, afterHide.Count);
            Assert.All(afterHide, s => Assert.False(s.Visible));

            // 2. Show just Sk_0
            var showOne = await backend.SetSketchVisibleAsync(new SetSketchVisibleRequest(Visible: true, SketchNameOrIndex: "Sk_0"));
            Assert.True(showOne.Success, showOne.Message);
            var afterShow = await backend.ListSketchesAsync();
            Assert.True(afterShow.Single(s => s.Name == "Sk_0").Visible);
            Assert.False(afterShow.Single(s => s.Name == "Sk_15").Visible);

            // 3. Rename Sk_15 -> Sk_Mid
            var ren = await backend.RenameSketchAsync("Sk_15", "Sk_Mid");
            Assert.True(ren.Success, ren.Message);
            Assert.Equal("Sk_Mid", ren.FeatureName);

            // 4. Delete Sk_Temp -> 4 -> 3 sketches
            var del = await backend.DeleteSketchAsync("Sk_Temp");
            Assert.True(del.Success, del.Message);
            Assert.Equal(3, (await backend.ListSketchesAsync()).Count);

            // 5. BlueSurf from standalone sketches ["Sk_0", "Sk_Mid", "Sk_30"] with a 3D guide rail pinning the seam
            var guideRail = new LoftGuideCurve([new(20, 0, 0), new(15, 0, 15), new(10, 0, 30)]);
            var bs = await backend.BlueSurfFromSketchesAsync(new BlueSurfFromSketchesRequest(
                SketchNamesOrIndices: ["Sk_0", "Sk_Mid", "Sk_30"],
                WantEndCaps: false,
                GuideCurves: [guideRail],
                HideSketchesAfter: true));
            Assert.True(bs.Success, bs.Message);
            using var bsJson = JsonDocument.Parse(JsonSerializer.Serialize(bs.Details));
            Assert.True(bsJson.RootElement.GetProperty("FaceCount").GetInt32() > 0);
            Assert.Equal(3, bsJson.RootElement.GetProperty("SectionCount").GetInt32());
            Assert.Equal(1, bsJson.RootElement.GetProperty("GuideCurveCount").GetInt32());

            // Verify HideSketchesAfter=true actually hid all consumed sketches
            var afterBs = await backend.ListSketchesAsync();
            Assert.All(afterBs, s => Assert.False(s.Visible));
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
        }
    }

    [Fact]
    [Trait("Category", "LiveSolidEdge")]
    public async Task Issue62_Live_Import3MfProductionExtension_And_ExtractMeshSectionsToSketches()
    {
        if (!IsLiveEnabled) return;

        string tmpDir = Path.Combine(Path.GetTempPath(), $"se_i62_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);
        string mfPath = Path.Combine(tmpDir, "prod_box.3mf");
        WriteProductionExtension3Mf(mfPath, 20, 20, 30, secondOffsetX: null);

        await using var backend = new SolidEdgeBackend();
        try
        {
            await backend.ConnectAsync(launchIfNotRunning: true, visible: false);

            // 1. Import 3MF with p:path external sub-model -> exact 20x20x30 mm (12000 mm³)
            var imp = await backend.ImportMeshAsync(new ImportMeshRequest(mfPath));
            Assert.True(imp.Success, imp.Message);
            using var impJson = JsonDocument.Parse(JsonSerializer.Serialize(imp.Details));
            Assert.InRange(impJson.RootElement.GetProperty("VolumeCubicMm").GetDouble(), 11700.0, 12300.0);

            // 2. Extract 3 mesh sections (Z=5, 15, 25 mm) directly into standalone Sketches & sampled polylines
            var sec = await backend.ExtractMeshSectionsAsync(new ExtractMeshSectionsRequest(
                BasePlane: PlaneReference.TopXY,
                StartOffsetMm: 5.0,
                EndOffsetMm: 25.0,
                StepMm: 10.0,
                SamplePolylines: true,
                CreateSketches: true,
                SmoothSpline: false,
                SampleToleranceMm: 0.25,
                SketchNamePrefix: "MeshSec",
                DeleteIntersectionCurvesAfter: true));
            Assert.True(sec.Success, sec.Message);

            using var secJson = JsonDocument.Parse(JsonSerializer.Serialize(sec.Details));
            Assert.Equal(3, secJson.RootElement.GetProperty("ExtractedCount").GetInt32());
            Assert.Equal(3, secJson.RootElement.GetProperty("CreatedSketchCount").GetInt32());
            // Verify sampled 2D loop spans 20x20 mm and DeleteIntersectionCurvesAfter cleared ConstructionIndex
            var firstSec = secJson.RootElement.GetProperty("Sections")[0];
            Assert.Equal(JsonValueKind.Null, firstSec.GetProperty("ConstructionIndex").ValueKind);
            var loop0 = firstSec.GetProperty("LoopsMm")[0];
            double minU = loop0.EnumerateArray().Min(p => p.GetProperty("X").GetDouble());
            double maxU = loop0.EnumerateArray().Max(p => p.GetProperty("X").GetDouble());
            double minV = loop0.EnumerateArray().Min(p => p.GetProperty("Y").GetDouble());
            double maxV = loop0.EnumerateArray().Max(p => p.GetProperty("Y").GetDouble());
            Assert.InRange(maxU - minU, 19.5, 20.5);
            Assert.InRange(maxV - minV, 19.5, 20.5);

            var sketches = await backend.ListSketchesAsync();
            Assert.Equal(3, sketches.Count);
            Assert.All(sketches, s => Assert.True(s.CurveCount >= 4));
            Assert.InRange(sketches[0].OriginMm!.Z, 4.9, 5.1);
            Assert.InRange(sketches[1].OriginMm!.Z, 14.9, 15.1);
            Assert.InRange(sketches[2].OriginMm!.Z, 24.9, 25.1);
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
            LiveTestCleanup.DeleteDirectoryBestEffort(tmpDir);
        }
    }

    [Fact]
    [Trait("Category", "LiveSolidEdge")]
    public async Task Issue63_Live_ListFeatureGroups_Ungroup_And_MultiBodyFeatures()
    {
        if (!IsLiveEnabled) return;

        await using var backend = new SolidEdgeBackend();
        try
        {
            await backend.ConnectAsync(launchIfNotRunning: true, visible: false);
            await backend.CreateNewPartAsync();

            // Body 1: 2 protrusions
            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(30, 30, 10));
            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(15, 15, 10, PlaneOffsetMm: 10));

            // Body 2: 1 protrusion
            await backend.AddBodyAsync("Secondary_Body");
            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(10, 10, 10, CenterXMm: 60));

            // List features on Body 1 and Body 2 explicitly
            var b1Feats = await backend.ListFeaturesAsync(bodyNameOrIndex: "1");
            Assert.Equal(2, b1Feats.Count);
            Assert.All(b1Feats, f => Assert.Equal("OK", f.Status));

            var b2Feats = await backend.ListFeaturesAsync(bodyNameOrIndex: "2");
            Assert.Single(b2Feats);
            Assert.Equal("OK", b2Feats[0].Status);

            // Group features 1..2 on Body 1, list groups, then ungroup
            var grp = await backend.GroupFeaturesAsync(new GroupFeaturesRequest("Body1_Group", StartIndex: 1, EndIndex: 2, BodyNameOrIndex: "1"));
            Assert.True(grp.Success, grp.Message);

            var groups = await backend.ListFeatureGroupsAsync(bodyNameOrIndex: "1");
            Assert.Single(groups);
            Assert.Equal("Body1_Group", groups[0].Name);
            Assert.Equal(2, groups[0].MemberCount);

            var ungrp = await backend.UngroupFeaturesAsync("Body1_Group", bodyNameOrIndex: "1");
            Assert.True(ungrp.Success, ungrp.Message);

            var groupsAfter = await backend.ListFeatureGroupsAsync(bodyNameOrIndex: "1");
            Assert.Empty(groupsAfter);
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
        }
    }

    // =========================================================================
    // Test Helpers
    // =========================================================================

    private static void WriteProductionExtension3Mf(string path, double sx, double sy, double sz, double? secondOffsetX)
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

        string secondItem = secondOffsetX.HasValue
            ? $"\n    <item objectid=\"1\" p:path=\"/3D/Objects/sub_box.model\" transform=\"1 0 0 0 1 0 0 0 1 {secondOffsetX.Value} 0 0\" />"
            : "";

        WriteEntry(zip, "3D/3dmodel.model", $"""
            <?xml version="1.0" encoding="UTF-8"?>
            <model unit="millimeter" xml:lang="en-US"
                   xmlns="http://schemas.microsoft.com/3dmanufacturing/core/2015/02"
                   xmlns:p="http://schemas.microsoft.com/3dmanufacturing/production/2015/06">
              <resources />
              <build>
                <item objectid="1" p:path="/3D/Objects/sub_box.model" />{secondItem}
              </build>
            </model>
            """);

        WriteEntry(zip, "3D/Objects/sub_box.model", $"""
            <?xml version="1.0" encoding="UTF-8"?>
            <model unit="millimeter" xml:lang="en-US" xmlns="http://schemas.microsoft.com/3dmanufacturing/core/2015/02">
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
