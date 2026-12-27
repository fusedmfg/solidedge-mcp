using System.Globalization;
using CadMcp.Core.Models;
using CadMcp.SolidEdge;
using CadMcp.SolidEdge.Interop;
using CadMcp.SolidEdge.Sketching;
using CadMcp.SolidEdge.Topology;
using Xunit;

namespace CadMcp.Tests;

[Collection("SolidEdgeLive")]
public sealed class Issues87To90Tests
{
    private static bool IsLiveEnabled =>
        string.Equals(Environment.GetEnvironmentVariable("SOLIDEDGE_LIVE_TESTS"), "1", StringComparison.Ordinal);

    // =========================================================================
    // Headless Unit Tests (always run)
    // =========================================================================

    [Theory]
    [InlineData("X")]
    [InlineData("Y")]
    [InlineData("O")]
    [InlineData("A")]
    [InlineData("T-FL")]
    [InlineData("26.2")]
    public void Issue90_GlyphOutlineExtractor_AllReturnedLoopsAreCcw(string text)
    {
        if (!OperatingSystem.IsWindows())
            return;

        var loops = GlyphOutlineExtractor.ExtractContoursMm(text, heightMm: 6.0, fontName: "Arial", bold: true);
        Assert.NotEmpty(loops);
        foreach (var loop in loops)
        {
            double signedArea = GlyphOutlineExtractor.ComputeSignedArea(loop);
            Assert.True(signedArea > 0.0, $"Expected CCW contour (signedArea > 0) for '{text}', got {signedArea:F6}.");
        }
    }

    [Fact]
    public void Issue88_TopologyQueryService_ComputeEdgeLengthMm_PrefersExactArcLengthOverChord()
    {
        // Open ~340 deg arc on Ø26.4 cylinder interrupted by a 4.5 mm slot
        var start = new Point3D(13.0069, -2.25, 74.0);
        var end = new Point3D(13.0069, 2.25, 74.0);
        var min = new Point3D(-13.2, -13.2, 74.0);
        var max = new Point3D(13.0069, 13.2, 74.0);

        double arcLen = TopologyQueryService.ComputeEdgeLengthMm(exactLengthMm: 78.4162, start, end, min, max);
        Assert.Equal(78.4162, arcLen, 4);

        // Fallback when exact length is unavailable or invalid (negative/NaN/Infinity): straight line uses chord
        double lineFallback = TopologyQueryService.ComputeEdgeLengthMm(
            exactLengthMm: null,
            new Point3D(0, 0, 0), new Point3D(0, 0, 74.0),
            new Point3D(0, 0, 0), new Point3D(0, 0, 74.0));
        Assert.Equal(74.0, lineFallback, 4);

        Assert.Equal(74.0, TopologyQueryService.ComputeEdgeLengthMm(-5.0, new(0, 0, 0), new(0, 0, 74), new(0, 0, 0), new(0, 0, 74)), 4);
        Assert.Equal(74.0, TopologyQueryService.ComputeEdgeLengthMm(double.NaN, new(0, 0, 0), new(0, 0, 74), new(0, 0, 0), new(0, 0, 74)), 4);
        Assert.Equal(74.0, TopologyQueryService.ComputeEdgeLengthMm(double.PositiveInfinity, new(0, 0, 0), new(0, 0, 74), new(0, 0, 0), new(0, 0, 74)), 4);

        // Fallback when exact length is unavailable: closed circle uses pi * max span
        double circleFallback = TopologyQueryService.ComputeEdgeLengthMm(
            exactLengthMm: null,
            new Point3D(13.2, 0, 0), new Point3D(13.2, 0, 0),
            new Point3D(-13.2, -13.2, 0), new Point3D(13.2, 13.2, 0));
        Assert.InRange(circleFallback, Math.PI * 26.4 - 0.01, Math.PI * 26.4 + 0.01);
    }

    [Fact]
    public void Issue89_DxfFaceExporter_InspectEntitiesSection_DetectsEmptyEntitiesEvenWithTableKeywords()
    {
        // Mimics Solid Edge PartDocument.SaveAs("*.dxf") boilerplate which contains entity names
        // in CLASSES/TABLES/OBJECTS while ENTITIES itself is empty.
        const string boilerplateDxf = """
              0
            SECTION
              2
            CLASSES
              0
            CLASS
              1
            LWPOLYLINE
              2
            AcDbPolyline
              0
            ENDSEC
              0
            SECTION
              2
            TABLES
              0
            TABLE
              2
            LAYER
              0
            LAYER
              2
            LINE
              0
            ENDTAB
              0
            ENDSEC
              0
            SECTION
              2
            ENTITIES
              0
            ENDSEC
              0
            EOF
            """;

        var summary = DxfFaceExporter.InspectEntitiesSection(boilerplateDxf);
        Assert.Equal(0, summary.TotalEntities);
        Assert.Equal(0, summary.Lines);
        Assert.Equal(0, summary.Circles);
        Assert.Equal(0, summary.Arcs);
        Assert.Equal(0, summary.OtherEntities);
    }

    [Fact]
    public void Issue89_DxfFaceExporter_BuildR12DxfMm_EmitsValidUnitsAndEntities()
    {
        var entities = new DxfEntity2D[]
        {
            new DxfLine2D(0, 0, 100, 0),
            new DxfLine2D(100, 0, 100, 50),
            new DxfLine2D(100, 50, 5, 50),
            new DxfLine2D(0, 45, 0, 0),
            new DxfCircle2D(25, 25, 5),
            new DxfCircle2D(75, 25, 5),
            new DxfArc2D(5, 45, 5, 90, 180)
        };

        string dxf = DxfFaceExporter.BuildR12DxfMm(entities);
        Assert.Contains("$ACADVER\n1\nAC1009", dxf.Replace("\r\n", "\n"));
        Assert.Contains("$INSUNITS", dxf);
        Assert.Contains("\n4\n", dxf.Replace("\r\n", "\n"));
        Assert.Contains("$MEASUREMENT", dxf);
        Assert.Contains("100.000000", dxf);

        var summary = DxfFaceExporter.InspectEntitiesSection(dxf);
        Assert.Equal(7, summary.TotalEntities);
        Assert.Equal(4, summary.Lines);
        Assert.Equal(2, summary.Circles);
        Assert.Equal(1, summary.Arcs);
        Assert.Equal(0, summary.OtherEntities);
    }

    [Fact]
    public void Issue89_DxfFaceExporter_InspectEntitiesSection_IgnoresBlocksAndUnclosedEof()
    {
        const string dxf = """
              0
            SECTION
              2
            BLOCKS
              0
            LINE
              0
            ENDSEC
              0
            SECTION
              2
            ENTITIES
              0
            EOF
            """;

        Assert.Equal(0, DxfFaceExporter.InspectEntitiesSection(dxf).TotalEntities);

        const string otherEntitiesDxf = """
              0
            SECTION
              2
            ENTITIES
              0
            LWPOLYLINE
              0
            SPLINE
              0
            ENDSEC
              0
            EOF
            """;

        var otherSummary = DxfFaceExporter.InspectEntitiesSection(otherEntitiesDxf);
        Assert.Equal(2, otherSummary.TotalEntities);
        Assert.Equal(2, otherSummary.OtherEntities);
    }

    [Fact]
    public void Issue89_DxfFaceExporter_BuildR12DxfMm_UsesExactArcExtents()
    {
        // First-quadrant arc centered at (0,0) with R=10 -> extents should be [0, 10] x [0, 10], NOT [-10, 10] x [-10, 10]
        string dxf = DxfFaceExporter.BuildR12DxfMm([new DxfArc2D(0, 0, 10, 0, 90)]);
        string norm = dxf.Replace("\r\n", "\n");
        Assert.Contains("$EXTMIN\n10\n0.000000\n20\n0.000000", norm);
        Assert.Contains("$EXTMAX\n10\n10.000000\n20\n10.000000", norm);
    }

    [Fact]
    public void Issue89_DxfFaceExporter_ComputeCcwArcAnglesDeg_PreservesMinorAndMajorArcSweep()
    {
        // 90 deg minor arc in first quadrant (0 -> 90, midpoint at 45 deg)
        var (s1, e1) = DxfFaceExporter.ComputeCcwArcAnglesDeg(0, 0, 10, 0, 0, 10, 7.071, 7.071);
        Assert.InRange(s1, -0.01, 0.01);
        Assert.InRange(e1, 89.99, 90.01);

        // Same 90 deg minor arc given in reversed endpoint order (90 -> 0, midpoint still at 45 deg)
        var (s2, e2) = DxfFaceExporter.ComputeCcwArcAnglesDeg(0, 0, 0, 10, 10, 0, 7.071, 7.071);
        Assert.InRange(s2, -0.01, 0.01);
        Assert.InRange(e2, 89.99, 90.01);

        // 340 deg major arc (10 -> 350, midpoint at 180 deg)
        double r = 13.2;
        var (s3, e3) = DxfFaceExporter.ComputeCcwArcAnglesDeg(
            0, 0,
            r * Math.Cos(10 * Math.PI / 180.0), r * Math.Sin(10 * Math.PI / 180.0),
            r * Math.Cos(350 * Math.PI / 180.0), r * Math.Sin(350 * Math.PI / 180.0),
            -r, 0);
        Assert.InRange(s3, 9.9, 10.1);
        Assert.InRange(e3, 349.9, 350.1);

        // Same 340 deg major arc with swapped start/end endpoints
        var (s4, e4) = DxfFaceExporter.ComputeCcwArcAnglesDeg(
            0, 0,
            r * Math.Cos(350 * Math.PI / 180.0), r * Math.Sin(350 * Math.PI / 180.0),
            r * Math.Cos(10 * Math.PI / 180.0), r * Math.Sin(10 * Math.PI / 180.0),
            -r, 0);
        Assert.InRange(s4, 9.9, 10.1);
        Assert.InRange(e4, 349.9, 350.1);
    }

    [Fact]
    public void Issue89_DxfFaceExporter_BuildPlanarBasis_PreservesWorldAxesAndArbitraryTiltedNormal()
    {
        static double Dot(Point3D a, Point3D b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
        static double Len(Point3D a) => Math.Sqrt(Dot(a, a));
        static Point3D Cross(Point3D a, Point3D b) => new(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);

        var cases = new[]
        {
            new Point3D(0, 0, 1),
            new Point3D(0, 0, -1),
            new Point3D(0, 1, 0),
            new Point3D(1, 0, 0),
            new Point3D(1, 1, 1)
        };

        foreach (var n in cases)
        {
            var b = DxfFaceExporter.BuildPlanarBasis(new Point3D(0.01, 0.02, 0.03), n);
            Assert.InRange(Len(b.U), 0.999999, 1.000001);
            Assert.InRange(Len(b.V), 0.999999, 1.000001);
            Assert.InRange(Len(b.Normal), 0.999999, 1.000001);
            Assert.InRange(Math.Abs(Dot(b.U, b.V)), 0.0, 1e-6);
            Assert.InRange(Math.Abs(Dot(b.U, b.Normal)), 0.0, 1e-6);
            Assert.InRange(Math.Abs(Dot(b.V, b.Normal)), 0.0, 1e-6);

            // Every basis — axis-aligned or tilted — must be strictly right-handed: U x V == Normal
            var uxv = Cross(b.U, b.V);
            Assert.InRange(Dot(uxv, b.Normal), 0.999999, 1.000001);

            // Axis-aligned normals align with cardinal world axes without mirroring
            if (Math.Abs(b.Normal.Z) > 0.9999)
            {
                Assert.Equal(new Point3D(1, 0, 0), b.U);
                Assert.Equal(new Point3D(0, b.Normal.Z >= 0 ? 1 : -1, 0), b.V);
            }
            else if (Math.Abs(b.Normal.Y) > 0.9999)
            {
                Assert.Equal(new Point3D(b.Normal.Y >= 0 ? -1 : 1, 0, 0), b.U);
                Assert.Equal(new Point3D(0, 0, 1), b.V);
            }
            else if (Math.Abs(b.Normal.X) > 0.9999)
            {
                Assert.Equal(new Point3D(0, b.Normal.X >= 0 ? 1 : -1, 0), b.U);
                Assert.Equal(new Point3D(0, 0, 1), b.V);
            }
        }
    }

    // =========================================================================
    // Live Solid Edge 2026 Integration Tests (SOLIDEDGE_LIVE_TESTS=1)
    // =========================================================================

    [Fact]
    [Trait("Category", "LiveSolidEdge")]
    public async Task Issue90_Live_SingleLoopTextCutout_CutsInsideGlyphWithoutShavingTopFace()
    {
        if (!IsLiveEnabled) return;

        await using var backend = new SolidEdgeBackend();
        await backend.ConnectAsync(launchIfNotRunning: true, visible: false);
        await backend.CreateNewPartAsync();
        try
        {
            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(20.0, 20.0, 6.0, Plane: PlaneReference.TopXY, PlaneOffsetMm: 0.0, Direction: ExtrudeDirection.Positive));
            double v0 = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
            Assert.InRange(v0, 2399.0, 2401.0);

            var cutX = await backend.ExtrudeTextAsync(new ExtrudeTextRequest(
                Text: "X", HeightMm: 3.0, DepthMm: 0.6, FontName: "Arial", Bold: true,
                CenterXMm: 6.0, CenterYMm: 0.0, IsCutout: true,
                Plane: PlaneReference.TopXY, PlaneOffsetMm: 6.0, Direction: ExtrudeDirection.Negative));
            Assert.True(cutX.Success, cutX.Message);

            var cutY = await backend.ExtrudeTextAsync(new ExtrudeTextRequest(
                Text: "Y", HeightMm: 3.0, DepthMm: 0.6, FontName: "Arial", Bold: true,
                CenterXMm: -6.0, CenterYMm: 0.0, IsCutout: true,
                Plane: PlaneReference.TopXY, PlaneOffsetMm: 6.0, Direction: ExtrudeDirection.Negative));
            Assert.True(cutY.Success, cutY.Message);

            var bbox = await backend.GetBoundingBoxAsync();
            Assert.InRange(bbox.SizeZMm, 5.99, 6.01);

            double vAfterXY = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
            double deltaXY = v0 - vAfterXY;
            // Shaving the whole top face would remove 240 mm^3; two 3mm engraved glyphs remove < 15 mm^3
            Assert.InRange(deltaXY, 0.5, 25.0);

            // Also verify nested-hole glyph cutout ("O") preserves inner island (removes less than solid disk)
            int facesBeforeO = (await backend.QueryFacesAsync()).Count;
            var cutO = await backend.ExtrudeTextAsync(new ExtrudeTextRequest(
                Text: "O", HeightMm: 3.0, DepthMm: 0.6, FontName: "Arial", Bold: true,
                CenterXMm: 0.0, CenterYMm: 6.0, IsCutout: true,
                Plane: PlaneReference.TopXY, PlaneOffsetMm: 6.0, Direction: ExtrudeDirection.Negative));
            Assert.True(cutO.Success, cutO.Message);
            double vAfterO = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
            Assert.InRange(vAfterXY - vAfterO, 0.5, 10.0);
            int facesAfterO = (await backend.QueryFacesAsync()).Count;
            // A hollow "O" creates both outer and inner wall rings plus a ring floor (> 80 faces for flattened TrueType curves)
            Assert.True(facesAfterO - facesBeforeO >= 50, $"Expected inner+outer glyph walls for 'O', got +{facesAfterO - facesBeforeO} faces.");

            // Also verify raised emboss ("X", isCutout: false) adds material
            var emboss = await backend.ExtrudeTextAsync(new ExtrudeTextRequest(
                Text: "X", HeightMm: 3.0, DepthMm: 0.6, FontName: "Arial", Bold: true,
                CenterXMm: 0.0, CenterYMm: -6.0, IsCutout: false,
                Plane: PlaneReference.TopXY, PlaneOffsetMm: 6.0, Direction: ExtrudeDirection.Positive));
            Assert.True(emboss.Success, emboss.Message);
            double vAfterEmboss = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
            Assert.InRange(vAfterEmboss - vAfterO, 0.5, 15.0);

            var check = await backend.CheckBodyGeometryAsync();
            Assert.True(check.Valid, check.ToString());
            Assert.Equal(0, check.PrimaryFaultCount);
        }
        finally
        {
            await backend.CloseDocumentAsync(saveChanges: false, forceDiscard: true);
        }
    }

    [Fact]
    [Trait("Category", "LiveSolidEdge")]
    public async Task Issue87_Live_MultiGlyphTextCutout_HidesAllSplitProfilesAndPreservesGeometry()
    {
        if (!IsLiveEnabled) return;

        await using var backend = new SolidEdgeBackend();
        await backend.ConnectAsync(launchIfNotRunning: true, visible: false);
        await backend.CreateNewPartAsync();
        try
        {
            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(40.0, 40.0, 12.0, Plane: PlaneReference.TopXY, PlaneOffsetMm: 0.0, Direction: ExtrudeDirection.Positive));
            double v0 = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;

            // Multi-glyph cutout on TopXY (contains nested loop in "6" and ".")
            var topText = await backend.ExtrudeTextAsync(new ExtrudeTextRequest(
                Text: "26.2", HeightMm: 6.0, DepthMm: 0.8, FontName: "Arial", Bold: true,
                CenterXMm: 0.0, CenterYMm: 8.0, IsCutout: true,
                Plane: PlaneReference.TopXY, PlaneOffsetMm: 12.0, Direction: ExtrudeDirection.Negative));
            Assert.True(topText.Success, topText.Message);
            double vAfterTop = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
            Assert.InRange(v0 - vAfterTop, 5.0, 60.0);

            // Multi-glyph cutout on FrontXZ ("T-FL")
            var frontText = await backend.ExtrudeTextAsync(new ExtrudeTextRequest(
                Text: "T-FL", HeightMm: 6.0, DepthMm: 0.8, FontName: "Arial", Bold: true,
                CenterXMm: 0.0, CenterYMm: 6.0, IsCutout: true,
                Plane: PlaneReference.FrontXZ, PlaneOffsetMm: 20.0, Direction: ExtrudeDirection.Negative));
            Assert.True(frontText.Success, frontText.Message);
            double vAfterFront = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
            Assert.InRange(vAfterTop - vAfterFront, 5.0, 60.0);

            // Sibling multi-loop ExtrudePolygon with a hole loop
            var polyCut = await backend.ExtrudePolygonAsync(new SketchPolygonRequest(
                Plane: PlaneReference.TopXY,
                PlaneOffsetMm: 12.0,
                PointsMm: [new(-10, -15), new(10, -15), new(10, -3), new(-10, -3)],
                HoleLoopsMm: [[new(-4, -12), new(4, -12), new(4, -6), new(-4, -6)]]),
                depthMm: 0.8,
                direction: ExtrudeDirection.Negative,
                isCutout: true);
            Assert.True(polyCut.Success, polyCut.Message);

            int visibleProfiles = await backend.CountVisibleProfilesAsync();
            Assert.Equal(0, visibleProfiles);

            double vAfter = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
            // Exact hollow rectangle cutout: (20*12 - 8*6) * 0.8 = 153.6 mm^3
            Assert.InRange(vAfterFront - vAfter, 152.0, 155.0);

            var check = await backend.CheckBodyGeometryAsync();
            Assert.True(check.Valid, check.ToString());
            Assert.Equal(0, check.PrimaryFaultCount);
        }
        finally
        {
            await backend.CloseDocumentAsync(saveChanges: false, forceDiscard: true);
        }
    }

    [Fact]
    [Trait("Category", "LiveSolidEdge")]
    public async Task Issue88_Live_QueryEdges_ReturnsSlottedCylinderRimArcAndAllowsChamfer()
    {
        if (!IsLiveEnabled) return;

        await using var backend = new SolidEdgeBackend();
        await backend.ConnectAsync(launchIfNotRunning: true, visible: false);
        await backend.CreateNewPartAsync();
        try
        {
            // Ø26.4 x 74.0 mm cylinder
            await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(26.4, 74.0, Plane: PlaneReference.TopXY, Direction: ExtrudeDirection.Positive));

            // Longitudinal slot interrupting the rim (4.5 x 3.6 mm along Z=0..75)
            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(
                WidthMm: 3.6, DepthMm: 4.5, HeightMm: 75.0,
                CenterXMm: 13.2, CenterYMm: 0.0,
                Plane: PlaneReference.TopXY, PlaneOffsetMm: 0.0,
                Direction: ExtrudeDirection.Positive, IsCutout: true));

            // Two Ø6.4 mm cross-bores
            await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(
                6.4, 40.0, CenterXMm: 0.0, CenterYMm: 20.0,
                Plane: PlaneReference.RightYZ, PlaneOffsetMm: 0.0,
                Direction: ExtrudeDirection.Symmetric, IsCutout: true));
            await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(
                6.4, 40.0, CenterXMm: 0.0, CenterYMm: 54.0,
                Plane: PlaneReference.FrontXZ, PlaneOffsetMm: 0.0,
                Direction: ExtrudeDirection.Symmetric, IsCutout: true));

            var longCircles = await backend.QueryEdgesAsync(geometryFilter: "Circle", minLengthMm: 50.0);
            Assert.Equal(2, longCircles.Count);
            Assert.All(longCircles, e => Assert.InRange(e.ApproxLengthMm, 75.0, 81.0));

            var topRim = longCircles.OrderByDescending(e => e.MidpointMm.Z).First();
            Assert.InRange(topRim.StartMm.Z, 73.9, 74.1);

            var chamfer = await backend.ChamferEdgesAsync([topRim.Index], setbackMm: 1.0);
            Assert.True(chamfer.Success, chamfer.Message);

            var check = await backend.CheckBodyGeometryAsync();
            Assert.True(check.Valid, check.ToString());
            Assert.Equal(0, check.PrimaryFaultCount);
        }
        finally
        {
            await backend.CloseDocumentAsync(saveChanges: false, forceDiscard: true);
        }
    }

    [Fact]
    [Trait("Category", "LiveSolidEdge")]
    public async Task Issue89_Live_ExportModelDxf_OnParPlate_WritesExact1To1Entities_AndFailsOnNonPlanar()
    {
        if (!IsLiveEnabled) return;

        string tmpDir = Path.Combine(Path.GetTempPath(), $"cadmcp_issue89_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);

        await using var backend = new SolidEdgeBackend();
        await backend.ConnectAsync(launchIfNotRunning: true, visible: false);
        try
        {
            // 1. 336 x 45 x 6.35 mm plate with 10 through-holes + 1 filleted vertical corner
            await backend.CreateNewPartAsync();
            try
            {
                await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(336.0, 45.0, 6.35, Plane: PlaneReference.TopXY, Direction: ExtrudeDirection.Positive));
                for (int i = 0; i < 10; i++)
                {
                    double x = -135.0 + i * 30.0;
                    await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(
                        DiameterMm: 6.5, HeightMm: 10.0,
                        CenterXMm: x, CenterYMm: 0.0,
                        Plane: PlaneReference.TopXY, PlaneOffsetMm: 0.0,
                        Direction: ExtrudeDirection.Positive, IsCutout: true));
                }

                var vertCorner = (await backend.QueryEdgesAsync("Line", minLengthMm: 6.0, maxLengthMm: 6.7)).First();
                var fillet = await backend.FilletEdgesAsync([vertCorner.Index], radiusMm: 5.0);
                Assert.True(fillet.Success, fillet.Message);

                string dxfPath = Path.Combine(tmpDir, "PLT-DOCK-BAR.dxf");
                var export = await backend.ExportAsync(dxfPath, CadExportFormat.Dxf);
                Assert.True(File.Exists(export.OutputPath));
                Assert.Contains("LINE", export.Notes);
                Assert.Contains("CIRCLE", export.Notes);
                Assert.Contains("ARC", export.Notes);

                var summary = DxfFaceExporter.InspectEntitiesFile(export.OutputPath);
                Assert.Equal(4, summary.Lines);
                Assert.Equal(10, summary.Circles);
                Assert.Equal(1, summary.Arcs);
                Assert.Equal(15, summary.TotalEntities);

                string content = await File.ReadAllTextAsync(export.OutputPath);
                Assert.Contains("$INSUNITS", content);
                Assert.Contains("168.000000", content);
                Assert.Contains("-168.000000", content);
                Assert.Contains("22.500000", content);
                Assert.Contains("-22.500000", content);
            }
            finally
            {
                await backend.CloseDocumentAsync(saveChanges: false, forceDiscard: true);
            }

            // 2. Non-planar body (revolved full sphere): zero planar faces -> fail fast with no leftover file
            await backend.CreateNewPartAsync();
            try
            {
                var semiCirclePts = new List<Point2D>();
                const double r = 10.0;
                for (int k = 0; k <= 16; k++)
                {
                    double theta = -Math.PI / 2.0 + Math.PI * k / 16.0;
                    semiCirclePts.Add(new Point2D(r * Math.Cos(theta), r * Math.Sin(theta)));
                }
                await backend.RevolveProfileAsync(new RevolveProfileRequest(
                    semiCirclePts,
                    new Point2D(0, -15), new Point2D(0, 15),
                    AngleDegrees: 360.0,
                    Plane: PlaneReference.FrontXZ));

                string sphereDxf = Path.Combine(tmpDir, "sphere.dxf");
                await Assert.ThrowsAsync<InvalidOperationException>(() => backend.ExportAsync(sphereDxf, CadExportFormat.Dxf));
                Assert.False(File.Exists(sphereDxf));
            }
            finally
            {
                await backend.CloseDocumentAsync(saveChanges: false, forceDiscard: true);
            }
        }
        finally
        {
            if (Directory.Exists(tmpDir))
            {
                try { Directory.Delete(tmpDir, recursive: true); }
                catch { /* best-effort temp cleanup */ }
            }
        }
    }
}
