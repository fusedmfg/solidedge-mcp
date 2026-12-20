using System.Text.Json;
using CadMcp.Core.Models;
using CadMcp.Server.Tools;
using CadMcp.SolidEdge;
using CadMcp.SolidEdge.Sketching;
using CadMcp.Tests.ModelLibrary;
using Xunit;

namespace CadMcp.Tests;

[Collection("SolidEdgeLive")]
public sealed class Issues50To57Tests
{
    private static bool IsLiveEnabled =>
        string.Equals(Environment.GetEnvironmentVariable("SOLIDEDGE_LIVE_TESTS"), "1", StringComparison.Ordinal);

    // =========================================================================
    // Headless Unit Tests (always run)
    // =========================================================================

    [Fact]
    public void Issue57_AlignClosedLoopStartVertex_RotatesToNearestVertex()
    {
        var loop = new List<Point2D>
        {
            new(10, 0), new(0, 10), new(-10, 0), new(0, -10)
        };
        var aligned = SketchProfileBuilder.AlignClosedLoopStartVertex(loop, new Point2D(-9.5, 0.2));
        Assert.Equal(4, aligned.Count);
        Assert.Equal(-10, aligned[0].X);
        Assert.Equal(0, aligned[0].Y);
        Assert.Equal(0, aligned[1].X);
        Assert.Equal(-10, aligned[1].Y);
    }

    [Fact]
    public void Issue57_SimplifyClosedLoop_ReducesDenseCollinearPoints()
    {
        var dense = new List<Point2D>();
        for (int i = 0; i < 10; i++) dense.Add(new Point2D(i * 10, 0));
        for (int i = 0; i < 10; i++) dense.Add(new Point2D(100, i * 10));
        for (int i = 0; i < 10; i++) dense.Add(new Point2D(100 - i * 10, 100));
        for (int i = 0; i < 10; i++) dense.Add(new Point2D(0, 100 - i * 10));

        var simplified = SketchProfileBuilder.SimplifyClosedLoop(dense, toleranceMm: 0.5);
        Assert.True(simplified.Count < dense.Count, $"Expected simplification ({simplified.Count} < {dense.Count}).");
        Assert.True(simplified.Count >= 4);
    }

    [Fact]
    public void Issue57_PrepareClosedBSpline_TriangleSubdividesWhenSmoothSpline()
    {
        var tri = new List<Point2D> { new(0, 0), new(20, 0), new(10, 15) };
        double[] coords = SketchProfileBuilder.PrepareClosedBSplineCoordsM(tri, allowTriangleSubdivide: true);
        // 3 vertices -> 6 subdivided vertices + 1 closing vertex = 7 points = 14 doubles
        Assert.Equal(14, coords.Length);
    }

    [Fact]
    public void Issue54_ResolveClosedLoops_CombinesLoopsAndHoleLoops()
    {
        var outer = new List<Point2D> { new(0, 0), new(100, 0), new(100, 100), new(0, 100) };
        var hole = new List<Point2D> { new(20, 20), new(80, 20), new(80, 80), new(20, 80) };
        var loops = SketchProfileBuilder.ResolveClosedLoops(outer, null, [hole]);
        Assert.Equal(2, loops.Count);
    }

    [Theory]
    [InlineData("Natural", false, 44)]
    [InlineData("Natural", true, 113)]
    [InlineData("NormalToSection", false, 20)]
    [InlineData("NormalToPlane", true, 20)]
    [InlineData("Tangent", false, 50)]
    [InlineData("G1", true, 50)]
    [InlineData("Curvature", false, 171)]
    [InlineData("G2", true, 171)]
    public void Issue51_57_ResolveLoftContinuityConstant_MapsExpectedConstants(string input, bool isBlueSurf, int expected)
    {
        Assert.Equal(expected, SolidEdgeBackend.ResolveLoftContinuityConstant(input, isBlueSurf));
    }

    [Fact]
    public void Issue51_57_ResolveLoftContinuityConstant_RejectsUnknown()
    {
        Assert.Throws<ArgumentException>(() => SolidEdgeBackend.ResolveLoftContinuityConstant("G99", false));
    }

    [Theory]
    [InlineData("model.stl", true)]
    [InlineData("scan.3MF", true)]
    [InlineData("mesh.obj", true)]
    [InlineData("part.stp", false)]
    public void Issue56_IsSupportedMeshExtension_ValidatesExtensions(string path, bool expected)
    {
        Assert.Equal(expected, SolidEdgeBackend.IsSupportedMeshExtension(path));
    }

    [Theory]
    [InlineData("Linear", 0)]
    [InlineData("Refined", 1)]
    [InlineData("Tangent", 2)]
    [InlineData("Curvature", 3)]
    public void Issue56_ResolveFillHoleType_MapsConstants(string input, int expected)
    {
        Assert.Equal(expected, SolidEdgeBackend.ResolveFillHoleType(input));
    }

    [Fact]
    public void Issue55_ResolveJsonOrFile_LoadsFromDiskWhenFilePathGiven()
    {
        string tmp = Path.Combine(Path.GetTempPath(), $"se_test_sections_{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(tmp, "[{\"planeOffsetMm\":0,\"shapeType\":\"Circle\",\"diameterMm\":20}]");
            string? loaded = AdvancedModelingTools.ResolveJsonOrFile(null, tmp, "sectionsJson", "sectionsFilePath", required: true);
            Assert.NotNull(loaded);
            Assert.Contains("Circle", loaded);
        }
        finally
        {
            if (File.Exists(tmp)) File.Delete(tmp);
        }
    }

    // =========================================================================
    // Live Solid Edge 2026 Integration Tests (SOLIDEDGE_LIVE_TESTS=1)
    // =========================================================================

    [Fact]
    public async Task Live_Issue53_SplitBody_ParExport_ContainsActiveSolidBodyAndClosesCleanly()
    {
        if (!IsLiveEnabled) return;

        string tmpDir = Path.Combine(Path.GetTempPath(), $"se_i53_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);
        await using var backend = new SolidEdgeBackend();
        try
        {
            await backend.CreateNewPartAsync();
            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(100, 60, 40));
            await backend.ShellBodyAsync(3.0, openFaceSelector: "Bottom");

            var docsBefore = await backend.ListOpenDocumentsAsync();
            var splitRes = await backend.SplitBodyAsync("1", PlaneReference.FromStandard(StandardPlane.RightYZ), 0, tmpDir, "shell_split", "Par");
            Assert.True(splitRes.Success, splitRes.Message);

            // Split .par files must NOT be left open in the Solid Edge session
            var docsAfter = await backend.ListOpenDocumentsAsync();
            Assert.Equal(docsBefore.Count, docsAfter.Count);

            string part1 = Path.Combine(tmpDir, "shell_split_part1.par");
            string part2 = Path.Combine(tmpDir, "shell_split_part2.par");
            Assert.True(File.Exists(part1));
            Assert.True(File.Exists(part2));

            // Open part1 and verify it has an active solid body with computable bounding box & positive volume
            await backend.OpenDocumentAsync(part1);
            var bodies = await backend.ListBodiesAsync();
            Assert.NotEmpty(bodies);
            var bbox = await backend.GetBoundingBoxAsync();
            Assert.True(bbox.SizeXMm > 10 && bbox.SizeYMm > 10 && bbox.SizeZMm > 10);
            var mass = await backend.GetMassPropertiesAsync();
            Assert.True(mass.VolumeCubicMm > 1000, $"Expected positive volume, got {mass.VolumeCubicMm}");
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
            LiveTestCleanup.DeleteDirectoryBestEffort(tmpDir);
        }
    }

    [Fact]
    public async Task Live_Issue54_ExtrudePolygon_OuterHoleAndDisjointIsland_ExactVolume()
    {
        if (!IsLiveEnabled) return;

        await using var backend = new SolidEdgeBackend();
        try
        {
            await backend.CreateNewPartAsync();
            var outer = new List<Point2D> { new(-50, -50), new(50, -50), new(50, 50), new(-50, 50) };
            var hole = new List<Point2D> { new(-20, -20), new(20, -20), new(20, 20), new(-20, 20) };
            var island = new List<Point2D> { new(80, -20), new(120, -20), new(120, 20), new(80, 20) };

            var res = await backend.ExtrudePolygonAsync(
                new SketchPolygonRequest(PlaneReference.FromStandard(StandardPlane.TopXY), 0, [], Closed: true, LoopsMm: [outer, island], HoleLoopsMm: [hole]),
                depthMm: 20.0);
            Assert.True(res.Success, res.Message);

            var mass = await backend.GetMassPropertiesAsync();
            // (100*100 - 40*40 + 40*40) * 20 = 200,000 mm^3
            Assert.InRange(mass.VolumeCubicMm, 199_000, 201_000);
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
        }
    }

    [Fact]
    public async Task Live_Issue55_BatchExtrudePolygons_FromJsonFile_SingleStaTransaction()
    {
        if (!IsLiveEnabled) return;

        string tmpDir = Path.Combine(Path.GetTempPath(), $"se_i55_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);
        string slicesPath = Path.Combine(tmpDir, "slices.json");

        await using var backend = new SolidEdgeBackend();
        try
        {
            var slices = new List<BatchSliceItem>();
            for (int i = 0; i < 20; i++)
            {
                double half = 40.0 - i * 0.5;
                slices.Add(new BatchSliceItem(
                    Plane: "TopXY",
                    PlaneOffsetMm: i * 2.0,
                    ThicknessMm: 2.0,
                    PolygonPointsMm: [new(-half, -half), new(half, -half), new(half, half), new(-half, half)]));
            }
            File.WriteAllText(slicesPath, JsonSerializer.Serialize(slices));

            await backend.CreateNewPartAsync();
            var res = await backend.BatchExtrudePolygonsAsync(new BatchExtrudePolygonsRequest(SlicesFilePath: slicesPath));
            Assert.True(res.Success, res.Message);

            var mass = await backend.GetMassPropertiesAsync();
            Assert.True(mass.VolumeCubicMm > 100_000, $"Expected > 100,000 mm³, got {mass.VolumeCubicMm}");
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
            LiveTestCleanup.DeleteDirectoryBestEffort(tmpDir);
        }
    }

    [Fact]
    public async Task Live_Issue57_SmoothSplineLoft_16Sections_WithVertexAlignmentAndContinuity()
    {
        if (!IsLiveEnabled) return;

        await using var backend = new SolidEdgeBackend();
        try
        {
            await backend.CreateNewPartAsync();
            var sections = new List<LoftSection>();
            for (int s = 0; s < 16; s++)
            {
                double z = s * 10.0;
                double scale = 1.0 + 0.35 * Math.Sin(Math.PI * s / 15.0);
                var pts = new List<Point2D>();
                // Deliberately rotate starting vertex index per section to prove AlignStartVertices prevents twisting
                int nPts = 12;
                int shift = s % nPts;
                for (int k = 0; k < nPts; k++)
                {
                    double ang = 2.0 * Math.PI * ((k + shift) % nPts) / nPts;
                    double rx = 30.0 * scale * (1.0 + 0.1 * Math.Cos(2 * ang));
                    double ry = 20.0 * scale;
                    pts.Add(new Point2D(rx * Math.Cos(ang), ry * Math.Sin(ang)));
                }
                sections.Add(new LoftSection(z, "Polygon", PolygonPointsMm: pts));
            }

            var res = await backend.LoftProfilesAsync(new LoftRequest(
                PlaneReference.FromStandard(StandardPlane.TopXY),
                sections,
                SmoothSpline: true,
                AlignStartVertices: true,
                StartContinuity: "NormalToSection",
                EndContinuity: "NormalToSection"));
            Assert.True(res.Success, res.Message);

            var mass = await backend.GetMassPropertiesAsync();
            Assert.True(mass.VolumeCubicMm > 200_000, $"Expected smooth spline loft volume > 200k mm³, got {mass.VolumeCubicMm}");
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
        }
    }

    [Fact]
    public async Task Live_Issue51_BlueSurf_NonPlanar3DGuideRail_AndContinuity()
    {
        if (!IsLiveEnabled) return;

        await using var backend = new SolidEdgeBackend();
        try
        {
            await backend.CreateNewPartAsync();
            var sections = new List<LoftSection>
            {
                new(0, "Circle", DiameterMm: 60, CenterXMm: 0, CenterYMm: 0),
                new(50, "Circle", DiameterMm: 50, CenterXMm: 10, CenterYMm: 5),
                new(100, "Circle", DiameterMm: 40, CenterXMm: 0, CenterYMm: 0)
            };
            // Non-planar 3D spline rail passing through all 3 circles
            var guide3d = new LoftGuideCurve([
                new Point3D(30, 0, 0),
                new Point3D(35, 5, 50),
                new Point3D(20, 0, 100)
            ]);

            var res = await backend.CreateBlueSurfAsync(new BlueSurfRequest(
                sections,
                PlaneReference.FromStandard(StandardPlane.TopXY),
                WantEndCaps: false,
                GuideCurves: [guide3d],
                StartContinuity: "Natural",
                EndContinuity: "Natural"));
            Assert.True(res.Success, res.Message);
            Assert.Contains("1 3D guide rail", res.Message);
            var surfaces = await backend.ListConstructionSurfacesAsync();
            Assert.Contains(surfaces, s => s.Collection.Equals("BlueSurfs", StringComparison.OrdinalIgnoreCase));

            // Also verify NormalToPlane continuity on BlueSurf
            var resNormal = await backend.CreateBlueSurfAsync(new BlueSurfRequest(
                sections,
                PlaneReference.FromStandard(StandardPlane.TopXY),
                WantEndCaps: false,
                StartContinuity: "NormalToPlane",
                EndContinuity: "NormalToPlane"));
            Assert.True(resNormal.Success, resNormal.Message);
            Assert.Contains("start=NormalToPlane", resNormal.Message);
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
        }
    }

    [Fact]
    public async Task Live_Issue52_VariableFillet_FaceBlend_UniqueShellAndDiagnostics()
    {
        if (!IsLiveEnabled) return;

        await using var backend = new SolidEdgeBackend();
        try
        {
            // 1. Variable-radius fillet
            await backend.CreateNewPartAsync();
            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(100, 60, 40));
            double vBox = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
            var vr = await backend.VariableFilletEdgesAsync(new VariableFilletRequest(1, 2.0, 8.0));
            Assert.True(vr.Success, vr.Message);
            double vAfterVr = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
            Assert.True(vAfterVr < vBox, "Variable fillet should remove material.");

            // 2. Face-to-face blend on fresh box (pick top face + adjacent side face)
            await backend.CreateNewPartAsync();
            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(100, 60, 40));
            double vBox2 = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
            var boxFaces = await backend.QueryFacesAsync("Planar");
            int topIdx = boxFaces.OrderByDescending(f => f.CenterMm.Z).First().Index;
            int rightIdx = boxFaces.OrderByDescending(f => f.CenterMm.X).First().Index;
            var fb = await backend.FaceBlendAsync(new FaceBlendRequest(topIdx, rightIdx, 5.0));
            Assert.True(fb.Success, fb.Message);
            double vAfterFb = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
            Assert.True(vAfterFb < vBox2, $"Face blend should remove material ({vBox2} -> {vAfterFb}).");

            // 3. ThinWall with unique face thickness override
            await backend.CreateNewPartAsync();
            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(100, 60, 40));
            var tw = await backend.ShellBodyAsync(2.0, openFaceIndices: [1], uniqueFaceThicknesses: [new UniqueFaceThickness(2, 8.0)]);
            Assert.True(tw.Success, tw.Message);
            double vShelled = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
            Assert.True(vShelled > 40_000 && vShelled < 200_000);

            // 4. Diagnostic ThinWall failure reporting on tight cylinder
            await backend.CreateNewPartAsync();
            await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(10, 40)); // R=5 mm
            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => backend.ShellBodyAsync(8.0));
            Assert.Contains("Diagnostics:", ex.Message);
            Assert.Contains("Tight-radius faces", ex.Message);
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
        }
    }

    [Fact]
    public async Task Live_Issue50_ProjectCurve_SplitFace_AndConformalOffsetFaceRecess()
    {
        if (!IsLiveEnabled) return;

        await using var backend = new SolidEdgeBackend();
        try
        {
            await backend.CreateNewPartAsync();
            await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(100, 80)); // R=50, H=80
            var faces = await backend.QueryFacesAsync("Cylindrical");
            Assert.NotEmpty(faces);
            int cylFaceIdx = faces[0].Index;

            // Project a circle from FrontXZ (offset 60mm -> Y=-60mm) in ReverseNormal (+Y) onto cylinder face
            var projRes = await backend.ProjectCurveToFaceAsync(new ProjectCurveToFaceRequest(
                PlaneReference.FromStandard(StandardPlane.FrontXZ),
                PlaneOffsetMm: 60.0,
                ShapeType: "Circle",
                TargetFaceIndices: [cylFaceIdx],
                DiameterMm: 24.0,
                CenterXMm: 0,
                CenterYMm: 40.0,
                Direction: "ReverseNormal",
                ProjectionDepthMm: 60.0));
            Assert.True(projRes.Success, projRes.Message);

            // Split the cylindrical face using a horizontal cutting plane at Z=40mm
            var splitRes = await backend.SplitFaceAsync(new SplitFaceRequest(
                TargetFaceIndices: [cylFaceIdx],
                CuttingPlane: PlaneReference.FromStandard(StandardPlane.TopXY),
                PlaneOffsetMm: 40.0));
            Assert.True(splitRes.Success, splitRes.Message);

            // Offset one of the split cylindrical faces inward by -2.0 mm (conformal curved recess!)
            var facesAfterSplit = await backend.QueryFacesAsync("Cylindrical");
            Assert.True(facesAfterSplit.Count >= 2);
            double volBefore = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;

            var offRes = await backend.OffsetFaceAsync(new OffsetFaceRequest([facesAfterSplit[^1].Index], DistanceMm: -2.0));
            Assert.True(offRes.Success, offRes.Message);
            double volAfter = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
            Assert.True(volAfter < volBefore, $"Expected inward conformal recess to reduce volume ({volBefore} -> {volAfter}).");
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
        }
    }

    [Fact]
    public async Task Live_Issue56_ImportMesh_Scale_Repair_HybridCutout_AndSections()
    {
        if (!IsLiveEnabled) return;

        string tmpDir = Path.Combine(Path.GetTempPath(), $"se_i56_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);
        string stlPath = Path.Combine(tmpDir, "test_cyl.stl");

        await using var backend = new SolidEdgeBackend();
        try
        {
            // Create a valid STL fixture from Solid Edge
            await backend.CreateNewPartAsync();
            await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(50, 40));
            await backend.ExportAsync(stlPath, CadExportFormat.Stl);
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);

            // 1. Import STL as convergent facet body with non-uniform scale (2, 1, 1)
            var impRes = await backend.ImportMeshAsync(new ImportMeshRequest(stlPath, ScaleX: 2.0, ScaleY: 1.0, ScaleZ: 1.0));
            Assert.True(impRes.Success, impRes.Message);
            Assert.Contains("IsFacetBody=True", impRes.Message);
            double volScaled = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
            Assert.InRange(volScaled, 140_000, 170_000); // ~pi*25^2*40*2 = 157,080 mm^3

            // 2. Repair / optimize mesh
            var repRes = await backend.RepairMeshAsync(new MeshRepairRequest(Heal: true, Optimize: true, Clean: true, FillHoles: true, FillHoleType: "Linear"));
            Assert.True(repRes.Success, repRes.Message);

            // 3. Hybrid Boolean cutout (B-Rep cylinder bore cut directly through convergent mesh body)
            var cutRes = await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(20, 50, IsCutout: true));
            Assert.True(cutRes.Success, cutRes.Message);
            double volAfterCut = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
            Assert.True(volAfterCut < volScaled - 10_000, $"Expected hybrid cutout to remove ~12,566 mm³ ({volScaled} -> {volAfterCut}).");

            // 4. Extract parallel section curves from the convergent mesh body (assert all 3 planes extracted!)
            var secRes = await backend.ExtractMeshSectionsAsync(new ExtractMeshSectionsRequest(
                PlaneReference.FromStandard(StandardPlane.TopXY),
                StartOffsetMm: 10.0,
                EndOffsetMm: 30.0,
                StepMm: 10.0));
            Assert.True(secRes.Success, secRes.Message);
            Assert.Contains("Extracted 3/3", secRes.Message);
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
            LiveTestCleanup.DeleteDirectoryBestEffort(tmpDir);
        }
    }
}
