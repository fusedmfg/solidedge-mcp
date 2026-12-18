using System.Reflection;
using CadMcp.Core.Models;
using CadMcp.Server.Tools;
using ModelContextProtocol.Server;
using Xunit;

namespace CadMcp.Tests;

[Collection("SolidEdgeLive")]
public sealed class IntermediateTutorialTests
{
    [Fact]
    public void ServerAssembly_ExposesAllIntermediateTutorialGapTools()
    {
        var toolNames = typeof(ModelingTools).Assembly
            .GetTypes()
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
            .Select(m => m.GetCustomAttribute<McpServerToolAttribute>()?.Name)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .ToHashSet(StringComparer.Ordinal);

        Assert.Contains("cad_add_wire_harness_conductor", toolNames);
        Assert.Contains("cad_list_wire_harness", toolNames);
        Assert.Contains("cad_loft_profiles", toolNames);
        Assert.Contains("cad_create_gear", toolNames);
        Assert.True(toolNames.Count >= 175, $"Expected at least 175 MCP tools, got {toolNames.Count}.");
    }

    [Fact]
    public async Task AssemblyTools_AddWireHarnessConductor_AcceptsCamelCaseJson()
    {
        var mock = new CadMcp.Tests.ModelLibrary.RecordingCadBackend();
        await mock.CreateNewAssemblyAsync();
        var tools = new AssemblyTools(mock);
        string json = """[{"x":0,"y":0,"z":0},{"x":40,"y":0,"z":20},{"x":80,"y":30,"z":0}]""";
        string result = await tools.AddWireHarnessConductorAsync(json, outerDiameterMm: 4.0, description: "12AWG_Red", red: 0.9, green: 0.1, blue: 0.1);
        Assert.Contains("\"Success\": true", result, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("12AWG_Red", result);

        string listJson = await tools.ListWireHarnessAsync();
        Assert.Contains("\"PathCount\": 1", listJson);
    }

    [Fact]
    public async Task EngineeringTools_CreateGear_AcceptsRotationOffsetDeg()
    {
        var mock = new CadMcp.Tests.ModelLibrary.RecordingCadBackend();
        await mock.CreateNewPartAsync();
        var tools = new EngineeringTools(mock);
        string result = await tools.CreateGearAsync("ISO", teeth: 24, moduleOrDP: 2.0, faceWidthMm: 12.0, rotationOffsetDeg: 7.5);
        Assert.Contains("\"Success\": true", result, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(mock.CallLog, entry => entry.Contains("rot=7.5", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AdvancedModelingTools_LoftProfiles_AcceptsEllipseAndSplineJson()
    {
        var mock = new CadMcp.Tests.ModelLibrary.RecordingCadBackend();
        await mock.CreateNewPartAsync();
        var tools = new AdvancedModelingTools(mock);
        string sectionsJson = """
            [
              {"planeOffsetMm":0,"shapeType":"Ellipse","widthMm":30,"depthMm":16},
              {"planeOffsetMm":50,"shapeType":"Spline","polygonPointsMm":[{"x":0,"y":-15},{"x":20,"y":0},{"x":0,"y":15},{"x":-20,"y":0}]}
            ]
            """;
        string result = await tools.LoftProfilesAsync(sectionsJson, basePlane: "RightYZ");
        Assert.Contains("\"Success\": true", result, StringComparison.OrdinalIgnoreCase);
    }

    private static string ResolveRenderPath(string tmpDir, string fileName)
    {
        string? outRoot = Environment.GetEnvironmentVariable("SOLIDEDGE_TUTORIAL_DIR");
        string path = !string.IsNullOrWhiteSpace(outRoot)
            ? Path.Combine(outRoot!, fileName)
            : Path.Combine(tmpDir, fileName);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        return path;
    }

    /// <summary>
    /// Intermediate Tutorial #1: Building Block (LEGO-style 2x4 interlocking brick)
    /// Precision 31.8x15.8x9.6mm brick, 1.5mm bottom shell, 2x4 patterned top studs (Ø4.8x1.7mm on 8mm pitch),
    /// 3 hollow underside clutch tubes (Ø6.51 OD / Ø4.8 ID) patterned on 8mm pitch, glossy ABS Red + STL + PNG.
    /// </summary>
    [Fact]
    [Trait("Category", "Live")]
    public async Task Live_Tutorial_Intermediate01_BuildingBlock()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("SOLIDEDGE_LIVE_TESTS"), "1", StringComparison.Ordinal))
            return;

        string tmpDir = Path.Combine(Path.GetTempPath(), $"se_tut_i01_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);
        string renderPath = ResolveRenderPath(tmpDir, "intermediate-01-building-block.png");

        await using var backend = LiveTestBackendFactory.Create();
        await backend.ConnectAsync(launchIfNotRunning: true, visible: true);

        try
        {
            await backend.CreateNewPartAsync();

            // 1. Base 2x4 brick body: 31.8 x 15.8 x 9.6 mm (Z = 0..9.6)
            var baseRes = await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(31.8, 15.8, 9.6, Direction: ExtrudeDirection.Positive));
            Assert.True(baseRes.Success);

            // 2. Shell hollow from bottom face (Z = 0) with 1.5 mm walls
            var bottomFace = (await backend.QueryFacesAsync("Planar")).OrderBy(f => f.CenterMm.Z).First();
            var shellRes = await backend.ShellBodyAsync(1.5, [bottomFace.Index]);
            Assert.True(shellRes.Success);

            // 3. First top stud at (-12, -4, Z=9.6), Ø4.8 x 1.7 mm, then 2D 4x2 rectangular pattern (8mm pitch)
            var studRes = await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(
                DiameterMm: 4.8, HeightMm: 1.7, CenterXMm: -12.0, CenterYMm: -4.0,
                Plane: PlaneReference.TopXY, PlaneOffsetMm: 9.6, Direction: ExtrudeDirection.Positive));
            Assert.True(studRes.Success);
            Assert.False(string.IsNullOrWhiteSpace(studRes.FeatureName));

            var studPat = await backend.LinearPatternAsync(new LinearPatternRequest(
                [studRes.FeatureName!], CountX: 4, SpacingXMm: 8.0, CountY: 2, SpacingYMm: 8.0, Plane: PlaneReference.TopXY));
            Assert.True(studPat.Success);

            // 4. First underside hollow clutch tube at (-8, 0), Ø6.51 OD / Ø4.8 ID, from ceiling (Z=8.1) down to Z=0
            var tubeSegs = new List<SketchSegment2D>
            {
                new("Circle", -8.0, 0.0, RadiusMm: 3.255),
                new("Circle", -8.0, 0.0, RadiusMm: 2.40)
            };
            var tubeRes = await backend.ExtrudeSketchAsync(new ExtrudeSketchRequest(
                tubeSegs, DepthMm: 8.1, IsCutout: false,
                Plane: PlaneReference.TopXY, PlaneOffsetMm: 8.1, Direction: ExtrudeDirection.Negative));
            Assert.True(tubeRes.Success);
            Assert.False(string.IsNullOrWhiteSpace(tubeRes.FeatureName));

            var tubePat = await backend.LinearPatternAsync(new LinearPatternRequest(
                [tubeRes.FeatureName!], CountX: 3, SpacingXMm: 8.0, CountY: 1, SpacingYMm: 0.0, Plane: PlaneReference.TopXY));
            Assert.True(tubePat.Success);

            // 5. Glossy ABS Red finish
            var paint = await backend.SetFaceStyleAsync(new FaceStyleRequest("BrickRed", FaceStyleTarget.Body, Red: 0.82, Green: 0.08, Blue: 0.08));
            Assert.True(paint.Success);

            // 6. Verify physical dimensions & volume (total height = 9.6 + 1.7 = 11.3mm)
            var bbox = await backend.GetBoundingBoxAsync();
            Assert.InRange(bbox.SizeXMm, 31.0, 32.5);
            Assert.InRange(bbox.SizeYMm, 15.0, 16.5);
            Assert.InRange(bbox.SizeZMm, 11.0, 11.6);

            var mass = await backend.GetMassPropertiesAsync(1.05); // ABS plastic
            Assert.True(mass.VolumeCubicMm > 1500.0 && mass.VolumeCubicMm < 4500.0,
                $"Expected hollow 2x4 brick volume in 1500..4500 mm³, got {mass.VolumeCubicMm:F1}");

            // 7. Save .par, export .stl, capture render
            await backend.SaveDocumentAsync(Path.Combine(tmpDir, "BuildingBlock_2x4.par"));
            var stl = await backend.ExportAsync(Path.Combine(tmpDir, "BuildingBlock_2x4.stl"), CadExportFormat.Stl);
            Assert.True(stl.FileSizeBytes > 5000);

            await backend.SetCameraViewAsync(CameraPreset.Isometric);
            var shot = await backend.CaptureViewportAsync(renderPath, 1280, 720);
            Assert.True(shot.FileSizeBytes > 8000);
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
            LiveTestCleanup.DeleteDirectoryBestEffort(tmpDir);
        }
    }

    /// <summary>
    /// Intermediate Tutorial #2: Build a Row Boat
    /// Smooth lofted hull using G6 Ellipse sections along length + bottom-to-top shell,
    /// wooden bench thwarts, transom, and two sculpted oars assembled in .asm with marine finishes.
    /// </summary>
    [Fact]
    [Trait("Category", "Live")]
    public async Task Live_Tutorial_Intermediate02_RowBoat()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("SOLIDEDGE_LIVE_TESTS"), "1", StringComparison.Ordinal))
            return;

        string tmpDir = Path.Combine(Path.GetTempPath(), $"se_tut_i02_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);
        string renderPath = ResolveRenderPath(tmpDir, "intermediate-02-row-boat.png");

        await using var backend = LiveTestBackendFactory.Create();
        await backend.ConnectAsync(launchIfNotRunning: true, visible: true);

        try
        {
            // Part 1: Smooth lofted hull (RightYZ sections along X: -110mm stern to +110mm bow)
            string hullPath = Path.Combine(tmpDir, "Hull.par");
            await backend.CreateNewPartAsync();
            var loftRes = await backend.LoftProfilesAsync(new LoftRequest(
                PlaneReference.RightYZ,
                [
                    new LoftSection(-110.0, "Ellipse", WidthMm: 46.0, DepthMm: 28.0, CenterXMm: 0, CenterYMm: 6.0),
                    new LoftSection(-55.0,  "Ellipse", WidthMm: 78.0, DepthMm: 44.0, CenterXMm: 0, CenterYMm: 2.0),
                    new LoftSection(0.0,    "Ellipse", WidthMm: 92.0, DepthMm: 48.0, CenterXMm: 0, CenterYMm: 0.0),
                    new LoftSection(60.0,   "Ellipse", WidthMm: 68.0, DepthMm: 40.0, CenterXMm: 0, CenterYMm: 4.0),
                    new LoftSection(115.0,  "Ellipse", WidthMm: 14.0, DepthMm: 18.0, CenterXMm: 0, CenterYMm: 12.0)
                ]));
            Assert.True(loftRes.Success);

            // Slice off top half (Z > 6 mm) to create an open boat deck, then shell hollow (3.5 mm wall)
            var deckCut = await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(
                WidthMm: 260.0, DepthMm: 120.0, HeightMm: 50.0,
                Plane: PlaneReference.TopXY, PlaneOffsetMm: 6.0,
                Direction: ExtrudeDirection.Positive, IsCutout: true));
            Assert.True(deckCut.Success);

            var topDeckFace = (await backend.QueryFacesAsync("Planar")).OrderByDescending(f => f.CenterMm.Z).First();
            var hullShell = await backend.ShellBodyAsync(3.5, [topDeckFace.Index]);
            Assert.True(hullShell.Success);

            await backend.SetFaceStyleAsync(new FaceStyleRequest("MarineNavy", FaceStyleTarget.Body, Red: 0.10, Green: 0.24, Blue: 0.48));
            await backend.SaveDocumentAsync(hullPath);
            await backend.CloseDocumentAsync(false);

            // Part 2: Wooden bench thwart (seat)
            string seatPath = Path.Combine(tmpDir, "ThwartSeat.par");
            await backend.CreateNewPartAsync();
            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(24.0, 74.0, 4.5, Direction: ExtrudeDirection.Positive));
            await backend.AddChamferAllEdgesAsync(0.8);
            await backend.SetFaceStyleAsync(new FaceStyleRequest("WarmCedar", FaceStyleTarget.Body, Red: 0.64, Green: 0.38, Blue: 0.18));
            await backend.SaveDocumentAsync(seatPath);
            await backend.CloseDocumentAsync(false);

            // Part 3: Sculpted wooden oar (handle + shaft + flattened paddle blade)
            string oarPath = Path.Combine(tmpDir, "Oar.par");
            await backend.CreateNewPartAsync();
            await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(4.5, 115.0, Plane: PlaneReference.RightYZ, Direction: ExtrudeDirection.Positive));
            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(38.0, 14.0, 3.0, CenterXMm: 128.0, CenterYMm: 0.0, Plane: PlaneReference.TopXY, PlaneOffsetMm: -1.5, Direction: ExtrudeDirection.Positive));
            await backend.SetFaceStyleAsync(new FaceStyleRequest("OarOak", FaceStyleTarget.Body, Red: 0.76, Green: 0.54, Blue: 0.28));
            await backend.SaveDocumentAsync(oarPath);
            await backend.CloseDocumentAsync(false);

            // Assembly: Hull + 2 Thwart Seats + 2 Oars
            string asmPath = Path.Combine(tmpDir, "RowBoat.asm");
            await backend.CreateNewAssemblyAsync();
            await backend.AddAssemblyOccurrenceAsync(hullPath, 0, 0, 0);
            await backend.AddAssemblyOccurrenceAsync(seatPath, -22, 0, -2);
            await backend.AddAssemblyOccurrenceAsync(seatPath, 28, 0, -2);
            var oarL = await backend.AddAssemblyOccurrenceAsync(oarPath, -30, 36, 8);
            await backend.SetOccurrenceTransformAsync(oarL.Name, -30, 36, 8, rotXDeg: 0, rotYDeg: 0, rotZDeg: 18);
            var oarR = await backend.AddAssemblyOccurrenceAsync(oarPath, -30, -36, 8);
            await backend.SetOccurrenceTransformAsync(oarR.Name, -30, -36, 8, rotXDeg: 0, rotYDeg: 0, rotZDeg: -18);

            var occs = await backend.ListAssemblyOccurrencesAsync();
            Assert.Equal(5, occs.Count);

            await backend.SaveDocumentAsync(asmPath);
            await backend.SetCameraViewAsync(CameraPreset.Isometric);
            var shot = await backend.CaptureViewportAsync(renderPath, 1280, 720);
            Assert.True(shot.FileSizeBytes > 8000);
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
            LiveTestCleanup.DeleteDirectoryBestEffort(tmpDir);
        }
    }

    /// <summary>
    /// Intermediate Tutorial #3: Front Loader (Skid Loader)
    /// Multi-part chassis/cab, 4 rugged wheels, twin angled lift arms, front scoop bucket,
    /// assembled in .asm + 2D Draft engineering drawing PDF with BOM Parts List & Auto-Balloons.
    /// </summary>
    [Fact]
    [Trait("Category", "Live")]
    public async Task Live_Tutorial_Intermediate03_FrontLoader()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("SOLIDEDGE_LIVE_TESTS"), "1", StringComparison.Ordinal))
            return;

        string tmpDir = Path.Combine(Path.GetTempPath(), $"se_tut_i03_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);
        string renderPath = ResolveRenderPath(tmpDir, "intermediate-03-front-loader.png");

        await using var backend = LiveTestBackendFactory.Create();
        await backend.ConnectAsync(launchIfNotRunning: true, visible: true);

        try
        {
            // Part 1: Skid Loader Chassis + Sloped Engine Hood + ROPS Operator Cab
            string chassisPath = Path.Combine(tmpDir, "LoaderChassis.par");
            await backend.CreateNewPartAsync();
            // Lower tub: 130 x 72 x 34 mm (Z = 0..34)
            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(130.0, 72.0, 34.0, Direction: ExtrudeDirection.Positive));
            // Operator cab block: 62 x 58 x 44 mm on top (Z = 34..78, X = -5)
            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(62.0, 58.0, 44.0, CenterXMm: -5.0, Plane: PlaneReference.TopXY, PlaneOffsetMm: 34.0, Direction: ExtrudeDirection.Positive));
            // Cab side window cutout through Y (FrontXZ)
            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(44.0, 28.0, 70.0, CenterXMm: -5.0, CenterYMm: 56.0, Plane: PlaneReference.FrontXZ, Direction: ExtrudeDirection.Symmetric, IsCutout: true));
            // Rear axle & front axle pivot holes
            await backend.CreateHoleAsync(new HoleRequest(-40.0, 12.0, 12.0, 80.0, ThroughAll: true, Plane: PlaneReference.FrontXZ, PlaneOffsetMm: 40.0, Direction: ExtrudeDirection.Negative));
            await backend.CreateHoleAsync(new HoleRequest(40.0, 12.0, 12.0, 80.0, ThroughAll: true, Plane: PlaneReference.FrontXZ, PlaneOffsetMm: 40.0, Direction: ExtrudeDirection.Negative));
            await backend.SetFaceStyleAsync(new FaceStyleRequest("LoaderYellow", FaceStyleTarget.Body, Red: 0.94, Green: 0.72, Blue: 0.05));
            await backend.SaveDocumentAsync(chassisPath);
            await backend.CloseDocumentAsync(false);

            // Part 2: Heavy-Duty Wheel + Yellow Rim
            string wheelPath = Path.Combine(tmpDir, "LoaderWheel.par");
            await backend.CreateNewPartAsync();
            await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(48.0, 22.0, Plane: PlaneReference.FrontXZ, Direction: ExtrudeDirection.Symmetric));
            await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(28.0, 24.0, Plane: PlaneReference.FrontXZ, Direction: ExtrudeDirection.Symmetric, IsCutout: true));
            var hubRes = await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(28.0, 14.0, Plane: PlaneReference.FrontXZ, Direction: ExtrudeDirection.Symmetric));
            await backend.CreateHoleAsync(new HoleRequest(0, 0, 12.0, 30.0, ThroughAll: true, Plane: PlaneReference.FrontXZ, PlaneOffsetMm: 20.0, Direction: ExtrudeDirection.Negative));
            await backend.SetFaceStyleAsync(new FaceStyleRequest("TireRubber", FaceStyleTarget.Body, Red: 0.14, Green: 0.14, Blue: 0.15));
            await backend.SetFaceStyleAsync(new FaceStyleRequest("RimYellow", FaceStyleTarget.Feature, FeatureName: hubRes.FeatureName, Red: 0.94, Green: 0.72, Blue: 0.05));
            await backend.SaveDocumentAsync(wheelPath);
            await backend.CloseDocumentAsync(false);

            // Part 3: Twin Lift Arm (Boom)
            string armPath = Path.Combine(tmpDir, "LiftArm.par");
            await backend.CreateNewPartAsync();
            await backend.ExtrudeSlotAsync(new ExtrudeSlotRequest(new Point2D(0, 0), new Point2D(105, 0), 16.0, 8.0, Plane: PlaneReference.FrontXZ, Direction: ExtrudeDirection.Symmetric, IsCutout: false));
            await backend.CreateHoleAsync(new HoleRequest(0, 0, 8.0, 16.0, ThroughAll: true, Plane: PlaneReference.FrontXZ, PlaneOffsetMm: 10.0, Direction: ExtrudeDirection.Negative));
            await backend.CreateHoleAsync(new HoleRequest(105, 0, 8.0, 16.0, ThroughAll: true, Plane: PlaneReference.FrontXZ, PlaneOffsetMm: 10.0, Direction: ExtrudeDirection.Negative));
            await backend.SetFaceStyleAsync(new FaceStyleRequest("ArmYellow", FaceStyleTarget.Body, Red: 0.90, Green: 0.66, Blue: 0.04));
            await backend.SaveDocumentAsync(armPath);
            await backend.CloseDocumentAsync(false);

            // Part 4: Front Scoop Bucket
            string bucketPath = Path.Combine(tmpDir, "LoaderBucket.par");
            await backend.CreateNewPartAsync();
            var bucketProfile = new List<Point2D>
            {
                new(0, 0), new(48, 0), new(48, 4), new(8, 4), new(4, 34), new(0, 34)
            };
            await backend.ExtrudePolygonAsync(new SketchPolygonRequest(PlaneReference.FrontXZ, 0.0, bucketProfile), 96.0, ExtrudeDirection.Symmetric);
            // Side walls of bucket
            await backend.ExtrudePolygonAsync(new SketchPolygonRequest(PlaneReference.FrontXZ, 45.0, [new(0, 0), new(48, 0), new(4, 34), new(0, 34)]), 3.0, ExtrudeDirection.Positive);
            await backend.ExtrudePolygonAsync(new SketchPolygonRequest(PlaneReference.FrontXZ, -48.0, [new(0, 0), new(48, 0), new(4, 34), new(0, 34)]), 3.0, ExtrudeDirection.Positive);
            await backend.SetFaceStyleAsync(new FaceStyleRequest("BucketSteel", FaceStyleTarget.Body, Red: 0.22, Green: 0.24, Blue: 0.27));
            await backend.SaveDocumentAsync(bucketPath);
            await backend.CloseDocumentAsync(false);

            // Assembly: Chassis + 4 Wheels + 2 Lift Arms + Bucket
            string asmPath = Path.Combine(tmpDir, "FrontLoader.asm");
            await backend.CreateNewAssemblyAsync();
            await backend.AddAssemblyOccurrenceAsync(chassisPath, 0, 0, 0);
            await backend.AddAssemblyOccurrenceAsync(wheelPath, -40, 48, 12);
            await backend.AddAssemblyOccurrenceAsync(wheelPath, 40, 48, 12);
            await backend.AddAssemblyOccurrenceAsync(wheelPath, -40, -48, 12);
            await backend.AddAssemblyOccurrenceAsync(wheelPath, 40, -48, 12);
            var armL = await backend.AddAssemblyOccurrenceAsync(armPath, -32, 41, 46);
            await backend.SetOccurrenceTransformAsync(armL.Name, -32, 41, 46, rotXDeg: 0, rotYDeg: 18, rotZDeg: 0);
            var armR = await backend.AddAssemblyOccurrenceAsync(armPath, -32, -41, 46);
            await backend.SetOccurrenceTransformAsync(armR.Name, -32, -41, 46, rotXDeg: 0, rotYDeg: 18, rotZDeg: 0);
            await backend.AddAssemblyOccurrenceAsync(bucketPath, 68, 0, 8);

            await backend.SaveDocumentAsync(asmPath);
            await backend.SetCameraViewAsync(CameraPreset.Isometric);
            var shot = await backend.CaptureViewportAsync(renderPath, 1280, 720);
            Assert.True(shot.FileSizeBytes > 8000);
            await backend.CloseDocumentAsync(false);

            // Detailed 2D Engineering Drawing (.dft -> .pdf)
            await backend.CreateNewDraftAsync();
            var viewRes = await backend.AddDrawingViewsAsync(new DrawingViewsRequest(
                asmPath, Scale: 0.5, IncludeIsometric: true, ShadedWithEdges: true));
            Assert.True(viewRes.Success);
            var plRes = await backend.AddPartsListAsync(viewIndex: 1, autoBalloon: true);
            Assert.True(plRes.RowCount >= 4, $"Expected >= 4 BOM rows for Front Loader, got {plRes.RowCount}");
            var pdfRes = await backend.ExportDrawingPdfAsync(Path.Combine(tmpDir, "FrontLoader.pdf"));
            Assert.True(pdfRes.FileSizeBytes > 8000);
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
            LiveTestCleanup.DeleteDirectoryBestEffort(tmpDir);
        }
    }

    /// <summary>
    /// Intermediate Tutorial #4: Create a Rocket (Advanced CAD Design)
    /// Revolved ogive nose cone, cylindrical fuselage with patterned vent holes,
    /// Sheet Metal fin bracket (.psm + flat pattern DXF), De Laval motor nozzle,
    /// assembled in .asm + 2D Draft BOM drawing PDF.
    /// </summary>
    [Fact]
    [Trait("Category", "Live")]
    public async Task Live_Tutorial_Intermediate04_Rocket()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("SOLIDEDGE_LIVE_TESTS"), "1", StringComparison.Ordinal))
            return;

        string tmpDir = Path.Combine(Path.GetTempPath(), $"se_tut_i04_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);
        string renderPath = ResolveRenderPath(tmpDir, "intermediate-04-rocket.png");

        await using var backend = LiveTestBackendFactory.Create();
        await backend.ConnectAsync(launchIfNotRunning: true, visible: true);

        try
        {
            // Part 1: Revolved Tangent-Ogive Nose Cone (Ø44mm base, 75mm tall)
            string nosePath = Path.Combine(tmpDir, "RocketNoseCone.par");
            await backend.CreateNewPartAsync();
            var ogive = new List<Point2D> { new(0.0, 0.0), new(22.0, 0.0) };
            for (int i = 1; i <= 12; i++)
            {
                double t = i / 12.0;
                double y = t * 75.0;
                double r = 22.0 * Math.Pow(1.0 - t * t, 0.65);
                if (r < 0.05) r = 0.0;
                ogive.Add(new Point2D(r, y));
            }
            var noseRes = await backend.RevolveProfileAsync(new RevolveProfileRequest(
                ogive, new Point2D(0, 0), new Point2D(0, 75), 360.0, PlaneReference.FrontXZ));
            Assert.True(noseRes.Success);
            await backend.SetFaceStyleAsync(new FaceStyleRequest("RocketRed", FaceStyleTarget.Body, Red: 0.85, Green: 0.12, Blue: 0.12));
            await backend.SaveDocumentAsync(nosePath);
            await backend.CloseDocumentAsync(false);

            // Part 2: Cylindrical Fuselage Body Tube (Ø44 OD, Ø38 ID, 140mm long) + vent holes
            string bodyPath = Path.Combine(tmpDir, "RocketBodyTube.par");
            await backend.CreateNewPartAsync();
            await backend.ExtrudeSketchAsync(new ExtrudeSketchRequest(
                [new("Circle", 0, 0, RadiusMm: 22.0), new("Circle", 0, 0, RadiusMm: 19.0)],
                DepthMm: 140.0, Plane: PlaneReference.TopXY, Direction: ExtrudeDirection.Positive));
            await backend.CreateHoleAsync(new HoleRequest(0.0, 110.0, 4.0, 50.0, ThroughAll: true, Plane: PlaneReference.FrontXZ, PlaneOffsetMm: 25.0, Direction: ExtrudeDirection.Negative));
            await backend.SetFaceStyleAsync(new FaceStyleRequest("RocketWhite", FaceStyleTarget.Body, Red: 0.95, Green: 0.96, Blue: 0.98));
            await backend.SaveDocumentAsync(bodyPath);
            await backend.CloseDocumentAsync(false);

            // Part 3: Sheet Metal Fin Bracket (.psm + flat pattern DXF)
            string finPath = Path.Combine(tmpDir, "RocketFin.psm");
            await backend.CreateNewSheetMetalAsync(thicknessMm: 2.0, bendRadiusMm: 2.0, kFactor: 0.33);
            var finRes = await backend.AddContourFlangeAsync(new ContourFlangeRequest(
                [new Point2D(0, 0), new Point2D(10, 0), new Point2D(10, 38)],
                WidthMm: 45.0, BendRadiusMm: 2.0, Plane: PlaneReference.TopXY));
            Assert.True(finRes.Success);
            await backend.SetFaceStyleAsync(new FaceStyleRequest("FinRed", FaceStyleTarget.Body, Red: 0.85, Green: 0.12, Blue: 0.12));
            await backend.SaveDocumentAsync(finPath);
            var dxf = await backend.ExportFlatPatternDxfAsync(Path.Combine(tmpDir, "RocketFin_Flat.dxf"));
            Assert.True(dxf.FileSizeBytes > 500);
            await backend.CloseDocumentAsync(false);

            // Part 4: De Laval Motor Nozzle (revolved)
            string nozzlePath = Path.Combine(tmpDir, "RocketNozzle.par");
            await backend.CreateNewPartAsync();
            var nozzlePts = new List<Point2D>
            {
                new(10, 0), new(18, 0), new(14, 14), new(20, 26), new(16, 26), new(10, 14)
            };
            await backend.RevolveProfileAsync(new RevolveProfileRequest(nozzlePts, new Point2D(0, 0), new Point2D(0, 26), 360.0, PlaneReference.FrontXZ));
            await backend.SetFaceStyleAsync(new FaceStyleRequest("NozzleSteel", FaceStyleTarget.Body, Red: 0.30, Green: 0.32, Blue: 0.36));
            await backend.SaveDocumentAsync(nozzlePath);
            await backend.CloseDocumentAsync(false);

            // Assembly: Body + Nose + Nozzle + 4 Radial Sheet Metal Fins
            string asmPath = Path.Combine(tmpDir, "Rocket.asm");
            await backend.CreateNewAssemblyAsync();
            await backend.AddAssemblyOccurrenceAsync(bodyPath, 0, 0, 0);
            await backend.AddAssemblyOccurrenceAsync(nosePath, 0, 0, 140);
            await backend.AddAssemblyOccurrenceAsync(nozzlePath, 0, 0, -26);
            for (int i = 0; i < 4; i++)
            {
                double deg = i * 90.0;
                double rad = deg * Math.PI / 180.0;
                var fin = await backend.AddAssemblyOccurrenceAsync(finPath, 22 * Math.Cos(rad), 22 * Math.Sin(rad), 5);
                await backend.SetOccurrenceTransformAsync(fin.Name, 22 * Math.Cos(rad), 22 * Math.Sin(rad), 5, 0, 0, deg - 90.0);
            }

            await backend.SaveDocumentAsync(asmPath);
            await backend.SetCameraViewAsync(CameraPreset.Isometric);
            var shot = await backend.CaptureViewportAsync(renderPath, 1280, 720);
            Assert.True(shot.FileSizeBytes > 8000);
            await backend.CloseDocumentAsync(false);

            // 2D Engineering Drawing with BOM / Parts List
            await backend.CreateNewDraftAsync();
            var dv = await backend.AddDrawingViewsAsync(new DrawingViewsRequest(asmPath, Scale: 0.5, IncludeIsometric: true, ShadedWithEdges: true));
            Assert.True(dv.Success);
            var bom = await backend.AddPartsListAsync(viewIndex: 1, autoBalloon: true);
            Assert.True(bom.RowCount >= 4);
            var pdf = await backend.ExportDrawingPdfAsync(Path.Combine(tmpDir, "Rocket_BOM.pdf"));
            Assert.True(pdf.FileSizeBytes > 8000);
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
            LiveTestCleanup.DeleteDirectoryBestEffort(tmpDir);
        }
    }

    /// <summary>
    /// Intermediate Tutorial #5: Design an F1 Racecar Model
    /// Smooth lofted aerodynamic monocoque (G6 Ellipse sections), sidepods, cockpit cutout,
    /// front & rear wings, 4 wide racing slicks, and rear differential meshing gear pair
    /// with G8 RotationOffsetDeg half-tooth phase clocking (zero tooth interference!).
    /// </summary>
    [Fact]
    [Trait("Category", "Live")]
    public async Task Live_Tutorial_Intermediate05_F1Racecar()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("SOLIDEDGE_LIVE_TESTS"), "1", StringComparison.Ordinal))
            return;

        string tmpDir = Path.Combine(Path.GetTempPath(), $"se_tut_i05_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);
        string renderPath = ResolveRenderPath(tmpDir, "intermediate-05-f1-racecar.png");

        await using var backend = LiveTestBackendFactory.Create();
        await backend.ConnectAsync(launchIfNotRunning: true, visible: true);

        try
        {
            // Part 1: Aerodynamic F1 Monocoque (lofted Ellipse sections along X) + sidepods + cockpit cutout
            string bodyPath = Path.Combine(tmpDir, "F1Monocoque.par");
            await backend.CreateNewPartAsync();
            var loftRes = await backend.LoftProfilesAsync(new LoftRequest(
                PlaneReference.RightYZ,
                [
                    new LoftSection(-110.0, "Ellipse", WidthMm: 36.0, DepthMm: 22.0, CenterXMm: 0, CenterYMm: 14.0),
                    new LoftSection(-40.0,  "Ellipse", WidthMm: 52.0, DepthMm: 34.0, CenterXMm: 0, CenterYMm: 18.0),
                    new LoftSection(20.0,   "Ellipse", WidthMm: 46.0, DepthMm: 28.0, CenterXMm: 0, CenterYMm: 15.0),
                    new LoftSection(115.0,  "Ellipse", WidthMm: 14.0, DepthMm: 10.0, CenterXMm: 0, CenterYMm: 9.0)
                ]));
            Assert.True(loftRes.Success);
            // Sidepods
            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(80.0, 82.0, 18.0, CenterXMm: -35.0, Plane: PlaneReference.TopXY, PlaneOffsetMm: 4.0, Direction: ExtrudeDirection.Positive));
            // Cockpit cutout
            await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(24.0, 22.0, CenterXMm: 0.0, Plane: PlaneReference.TopXY, PlaneOffsetMm: 20.0, Direction: ExtrudeDirection.Positive, IsCutout: true));
            await backend.SetFaceStyleAsync(new FaceStyleRequest("ScuderiaRed", FaceStyleTarget.Body, Red: 0.86, Green: 0.07, Blue: 0.09));
            await backend.SaveDocumentAsync(bodyPath);
            await backend.CloseDocumentAsync(false);

            // Part 2: Front & Rear Carbon Wings
            string frontWingPath = Path.Combine(tmpDir, "F1FrontWing.par");
            await backend.CreateNewPartAsync();
            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(22.0, 108.0, 4.0, Direction: ExtrudeDirection.Positive));
            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(26.0, 3.0, 14.0, CenterYMm: 54.0, Direction: ExtrudeDirection.Positive));
            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(26.0, 3.0, 14.0, CenterYMm: -54.0, Direction: ExtrudeDirection.Positive));
            await backend.SetFaceStyleAsync(new FaceStyleRequest("CarbonBlack", FaceStyleTarget.Body, Red: 0.12, Green: 0.13, Blue: 0.14));
            await backend.SaveDocumentAsync(frontWingPath);
            await backend.CloseDocumentAsync(false);

            string rearWingPath = Path.Combine(tmpDir, "F1RearWing.par");
            await backend.CreateNewPartAsync();
            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(20.0, 74.0, 4.0, Plane: PlaneReference.TopXY, PlaneOffsetMm: 28.0, Direction: ExtrudeDirection.Positive));
            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(26.0, 3.0, 32.0, CenterYMm: 37.0, Direction: ExtrudeDirection.Positive));
            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(26.0, 3.0, 32.0, CenterYMm: -37.0, Direction: ExtrudeDirection.Positive));
            await backend.SetFaceStyleAsync(new FaceStyleRequest("CarbonBlack", FaceStyleTarget.Body, Red: 0.12, Green: 0.13, Blue: 0.14));
            await backend.SaveDocumentAsync(rearWingPath);
            await backend.CloseDocumentAsync(false);

            // Part 3: Wide Racing Slick Wheel + Gold Rim
            string wheelPath = Path.Combine(tmpDir, "F1Wheel.par");
            await backend.CreateNewPartAsync();
            await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(38.0, 22.0, Plane: PlaneReference.FrontXZ, Direction: ExtrudeDirection.Symmetric));
            var rimRes = await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(22.0, 23.0, Plane: PlaneReference.FrontXZ, Direction: ExtrudeDirection.Symmetric));
            await backend.SetFaceStyleAsync(new FaceStyleRequest("SlickRubber", FaceStyleTarget.Body, Red: 0.11, Green: 0.11, Blue: 0.12));
            await backend.SetFaceStyleAsync(new FaceStyleRequest("WheelGold", FaceStyleTarget.Feature, FeatureName: rimRes.FeatureName, Red: 0.86, Green: 0.70, Blue: 0.20));
            await backend.SaveDocumentAsync(wheelPath);
            await backend.CloseDocumentAsync(false);

            // Part 4 & 5: Phase-clocked rear differential drive gears (M1.5, 16T & 24T, center dist = 30.0mm)
            string pinionPath = Path.Combine(tmpDir, "F1Pinion16T.par");
            await backend.CreateNewPartAsync();
            await backend.CreateGearFeatureAsync(new GearFeatureRequest("ISO", 16, 1.5, 8.0, BoreDiameterMm: 6.0, Plane: PlaneReference.FrontXZ));
            await backend.SetFaceStyleAsync(new FaceStyleRequest("GearSteel", FaceStyleTarget.Body, Red: 0.65, Green: 0.68, Blue: 0.72));
            await backend.SaveDocumentAsync(pinionPath);
            await backend.CloseDocumentAsync(false);

            string crownPath = Path.Combine(tmpDir, "F1AxleGear24T.par");
            await backend.CreateNewPartAsync();
            await backend.CreateGearFeatureAsync(new GearFeatureRequest("ISO", 24, 1.5, 8.0, BoreDiameterMm: 8.0, Plane: PlaneReference.FrontXZ, RotationOffsetDeg: 180.0 / 24.0));
            await backend.SetFaceStyleAsync(new FaceStyleRequest("GearBrass", FaceStyleTarget.Body, Red: 0.80, Green: 0.62, Blue: 0.24));
            await backend.SaveDocumentAsync(crownPath);
            await backend.CloseDocumentAsync(false);

            // Assembly: Monocoque + Wings + 4 Wheels + Meshing Rear Drive Gears
            string asmPath = Path.Combine(tmpDir, "F1Racecar.asm");
            await backend.CreateNewAssemblyAsync();
            await backend.AddAssemblyOccurrenceAsync(bodyPath, 0, 0, 0);
            await backend.AddAssemblyOccurrenceAsync(frontWingPath, 118, 0, 2);
            await backend.AddAssemblyOccurrenceAsync(rearWingPath, -112, 0, 14);
            await backend.AddAssemblyOccurrenceAsync(wheelPath, 72, 52, 16);
            await backend.AddAssemblyOccurrenceAsync(wheelPath, 72, -52, 16);
            await backend.AddAssemblyOccurrenceAsync(wheelPath, -78, 54, 16);
            await backend.AddAssemblyOccurrenceAsync(wheelPath, -78, -54, 16);
            var g1 = await backend.AddAssemblyOccurrenceAsync(pinionPath, -48, 0, 16);
            var g2 = await backend.AddAssemblyOccurrenceAsync(crownPath, -78, 0, 16);

            // Verify zero tooth interference between the phase-clocked gears!
            var ic = await backend.CheckInterferenceAsync([g1.Name], [g2.Name], InterferenceComparisonMode.Set1VsSet2);
            Assert.Equal(0, ic.InterferenceCount);

            await backend.SaveDocumentAsync(asmPath);
            await backend.SetCameraViewAsync(CameraPreset.Isometric);
            var shot = await backend.CaptureViewportAsync(renderPath, 1280, 720);
            Assert.True(shot.FileSizeBytes > 8000);
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
            LiveTestCleanup.DeleteDirectoryBestEffort(tmpDir);
        }
    }

    /// <summary>
    /// Intermediate Tutorial #6: Robot Kit Chassis Assembly (AndyMark KitBot)
    /// Sheet-metal aluminum C-channel side rails, cross-members, 4 drive wheels,
    /// and a 2:1 phase-clocked 18T:36T involute spur gearbox mated with AddGearMateAsync and animated
    /// through a 4-step KinematicSweepAsync verifying synchronized 2:1 counter-rotation and ZERO interference.
    /// </summary>
    [Fact]
    [Trait("Category", "Live")]
    public async Task Live_Tutorial_Intermediate06_KitBotChassis()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("SOLIDEDGE_LIVE_TESTS"), "1", StringComparison.Ordinal))
            return;

        string tmpDir = Path.Combine(Path.GetTempPath(), $"se_tut_i06_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);
        string renderPath = ResolveRenderPath(tmpDir, "intermediate-06-kitbot-chassis.png");

        await using var backend = LiveTestBackendFactory.Create();
        await backend.ConnectAsync(launchIfNotRunning: true, visible: true);

        try
        {
            // Part 1: Aluminum C-Channel Side Rail (.psm) with weight-reduction holes
            string railPath = Path.Combine(tmpDir, "KitBot_CChannel.psm");
            await backend.CreateNewSheetMetalAsync(thicknessMm: 2.5, bendRadiusMm: 2.5, kFactor: 0.33);
            var railRes = await backend.AddContourFlangeAsync(new ContourFlangeRequest(
                [new Point2D(0, 0), new Point2D(22, 0), new Point2D(22, 42), new Point2D(0, 42)],
                WidthMm: 220.0, BendRadiusMm: 2.5, Plane: PlaneReference.RightYZ, Symmetric: true));
            Assert.True(railRes.Success);
            await backend.SetFaceStyleAsync(new FaceStyleRequest("AnodizedAlum", FaceStyleTarget.Body, Red: 0.76, Green: 0.79, Blue: 0.82));
            await backend.SaveDocumentAsync(railPath);
            await backend.CloseDocumentAsync(false);

            // Part 2: Cross-member bar (154mm wide so ends sit cleanly between the 2.5mm C-channel webs at Y=±80)
            string crossPath = Path.Combine(tmpDir, "KitBot_Crossbar.par");
            await backend.CreateNewPartAsync();
            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(24.0, 154.0, 12.0, Direction: ExtrudeDirection.Positive));
            await backend.SetFaceStyleAsync(new FaceStyleRequest("ChassisBlue", FaceStyleTarget.Body, Red: 0.12, Green: 0.36, Blue: 0.72));
            await backend.SaveDocumentAsync(crossPath);
            await backend.CloseDocumentAsync(false);

            // Part 3: Robot Drive Wheel (Ø76mm, 24mm wide)
            string wheelPath = Path.Combine(tmpDir, "KitBot_Wheel.par");
            await backend.CreateNewPartAsync();
            await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(76.0, 24.0, Plane: PlaneReference.FrontXZ, Direction: ExtrudeDirection.Symmetric));
            var hubRes = await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(44.0, 25.0, Plane: PlaneReference.FrontXZ, Direction: ExtrudeDirection.Symmetric));
            await backend.SetFaceStyleAsync(new FaceStyleRequest("WheelTread", FaceStyleTarget.Body, Red: 0.16, Green: 0.16, Blue: 0.18));
            await backend.SetFaceStyleAsync(new FaceStyleRequest("HubGreen", FaceStyleTarget.Feature, FeatureName: hubRes.FeatureName, Red: 0.16, Green: 0.64, Blue: 0.28));
            await backend.SaveDocumentAsync(wheelPath);
            await backend.CloseDocumentAsync(false);

            // Part 4 & 5: 2:1 Gearbox Spur Gears (ISO M1.5, 18T Pinion + 36T Driven, center dist = 40.5mm, non-undercut Z >= 17)
            // Half-tooth phase offset on 36T gear (180/36 = 5.0°) + DIN 3967 operating backlash (0.10mm) guarantees zero tooth overlap!
            string g18Path = Path.Combine(tmpDir, "Gear_18T.par");
            await backend.CreateNewPartAsync();
            await backend.CreateGearFeatureAsync(new GearFeatureRequest("ISO", 18, 1.5, 10.0, BacklashMm: 0.10, BoreDiameterMm: 8.0, Plane: PlaneReference.TopXY));
            await backend.SetFaceStyleAsync(new FaceStyleRequest("PinionSteel", FaceStyleTarget.Body, Red: 0.74, Green: 0.76, Blue: 0.80));
            await backend.SaveDocumentAsync(g18Path);
            await backend.CloseDocumentAsync(false);

            string g36Path = Path.Combine(tmpDir, "Gear_36T.par");
            await backend.CreateNewPartAsync();
            await backend.CreateGearFeatureAsync(new GearFeatureRequest("ISO", 36, 1.5, 10.0, BacklashMm: 0.10, BoreDiameterMm: 10.0, Plane: PlaneReference.TopXY, RotationOffsetDeg: 180.0 / 36.0));
            await backend.SetFaceStyleAsync(new FaceStyleRequest("DrivenBronze", FaceStyleTarget.Body, Red: 0.82, Green: 0.56, Blue: 0.22));
            await backend.SaveDocumentAsync(g36Path);
            await backend.CloseDocumentAsync(false);

            // Part 6: Gearbox Baseplate + dedicated steel gearbox shafts (realistic KitBot shaft mounting)
            string gboxPath = Path.Combine(tmpDir, "GearboxPlate.par");
            await backend.CreateNewPartAsync();
            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(96.0, 68.0, 6.0, CenterXMm: 20.25, Direction: ExtrudeDirection.Negative));
            await backend.SetFaceStyleAsync(new FaceStyleRequest("GearboxGray", FaceStyleTarget.Body, Red: 0.34, Green: 0.36, Blue: 0.40));
            await backend.SaveDocumentAsync(gboxPath);
            await backend.CloseDocumentAsync(false);

            string shaftPath = Path.Combine(tmpDir, "GearboxShaft.par");
            await backend.CreateNewPartAsync();
            await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(7.8, 18.0, Direction: ExtrudeDirection.Positive));
            await backend.SetFaceStyleAsync(new FaceStyleRequest("ShaftSteel", FaceStyleTarget.Body, Red: 0.55, Green: 0.58, Blue: 0.62));
            await backend.SaveDocumentAsync(shaftPath);
            await backend.CloseDocumentAsync(false);

            // Assembly: Chassis + Gearbox + Meshing Gear Train + Kinematic Sweep
            string asmPath = Path.Combine(tmpDir, "KitBotChassis.asm");
            await backend.CreateNewAssemblyAsync();
            await backend.AddAssemblyOccurrenceAsync(gboxPath, -20.25, 0, 12);
            var shaft1 = await backend.AddAssemblyOccurrenceAsync(shaftPath, -20.25, 0, 12.2);
            var shaft2 = await backend.AddAssemblyOccurrenceAsync(shaftPath, 20.25, 0, 12.2);
            await backend.AddAssemblyOccurrenceAsync(railPath, 0, 80, 0);
            await backend.AddAssemblyOccurrenceAsync(railPath, 0, -102, 0);
            await backend.AddAssemblyOccurrenceAsync(crossPath, 96, 0, 0);
            await backend.AddAssemblyOccurrenceAsync(crossPath, -96, 0, 0);
            await backend.AddAssemblyOccurrenceAsync(wheelPath, 75, 118, 18);
            await backend.AddAssemblyOccurrenceAsync(wheelPath, -75, 118, 18);
            await backend.AddAssemblyOccurrenceAsync(wheelPath, 75, -118, 18);
            await backend.AddAssemblyOccurrenceAsync(wheelPath, -75, -118, 18);

            var g18 = await backend.AddAssemblyOccurrenceAsync(g18Path, -20.25, 0, 14);
            var g36 = await backend.AddAssemblyOccurrenceAsync(g36Path, 20.25, 0, 14);

            // Verify zero tooth interference BEFORE mating & driving!
            var preCheck = await backend.CheckInterferenceAsync([g18.Name], [g36.Name], InterferenceComparisonMode.Set1VsSet2);
            Assert.Equal(0, preCheck.InterferenceCount);

            // Mate both gears coaxially to their dedicated shafts (FixedRotate=false) and couple with 18:36 Gear Mate
            var ax1 = await backend.AddAxialMateAsync(new AxialMateRequest(shaft1.Name, g18.Name, 0, 0, false, UngroundSecond: true, FixedRotate: false));
            Assert.True(ax1.Success);
            var ax2 = await backend.AddAxialMateAsync(new AxialMateRequest(shaft2.Name, g36.Name, 0, 0, false, UngroundSecond: true, FixedRotate: false));
            Assert.True(ax2.Success);
            var gm = await backend.AddGearMateAsync(new GearMateRequest(
                g18.Name, g36.Name, Ratio1: 18.0, Ratio2: 36.0, Flip: true, UnlockAxialRotation: true));
            Assert.True(gm.Success);

            await backend.SaveDocumentAsync(asmPath);

            var before18 = await backend.GetOccurrenceTransformAsync(g18.Name);
            var before36 = await backend.GetOccurrenceTransformAsync(g36.Name);

            // Drive 18T pinion 40° in 4 steps and verify synchronized 2:1 counter-rotation & zero interference!
            var sweep = await backend.KinematicSweepAsync(new KinematicSweepRequest(
                g18.Name, DragComponentMode.Rotation, TotalAmount: 40.0, Steps: 4,
                DirectionX: 0, DirectionY: 0, DirectionZ: 1,
                TrackedOccurrences: [g18.Name, g36.Name],
                DetectInterference: true, StopOnCollision: false));
            Assert.Equal(4, sweep.CompletedSteps);
            Assert.False(sweep.AnyInterferenceDetected, "Expected zero interference across the entire KitBot gearbox kinematic sweep.");

            var postCheck = await backend.CheckInterferenceAsync([g18.Name], [g36.Name], InterferenceComparisonMode.Set1VsSet2);
            Assert.Equal(0, postCheck.InterferenceCount);

            var after18 = await backend.GetOccurrenceTransformAsync(g18.Name);
            var after36 = await backend.GetOccurrenceTransformAsync(g36.Name);
            double d18 = Math.Abs(after18.RotZDeg - before18.RotZDeg);
            double d36 = Math.Abs(after36.RotZDeg - before36.RotZDeg);
            Assert.InRange(d18, 35.0, 45.0);
            Assert.InRange(d36, 17.0, 23.0);

            await backend.SetCameraViewAsync(CameraPreset.Isometric);
            var shot = await backend.CaptureViewportAsync(renderPath, 1280, 720);
            Assert.True(shot.FileSizeBytes > 8000);
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
            LiveTestCleanup.DeleteDirectoryBestEffort(tmpDir);
        }
    }

    /// <summary>
    /// Intermediate Tutorial #7: Introduction to Wiring Your FIRST Robot (coordinates with Tier 9 #12)
    /// FRC electrical control board with 12V battery, Power Distribution Panel, roboRIO,
    /// and 2 motor controllers, wired with 5 color-coded 3D physical harness conductors
    /// using G7 cad_add_wire_harness_conductor + cad_list_wire_harness.
    /// </summary>
    [Fact]
    [Trait("Category", "Live")]
    public async Task Live_Tutorial_Intermediate07_FirstRobotWiring()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("SOLIDEDGE_LIVE_TESTS"), "1", StringComparison.Ordinal))
            return;

        string tmpDir = Path.Combine(Path.GetTempPath(), $"se_tut_i07_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);
        string renderPath = ResolveRenderPath(tmpDir, "intermediate-07-robot-wiring.png");

        await using var backend = LiveTestBackendFactory.Create();
        await backend.ConnectAsync(launchIfNotRunning: true, visible: true);

        try
        {
            // Part 1: Polycarbonate Control Board Deck (240 x 160 x 5 mm)
            string deckPath = Path.Combine(tmpDir, "ControlBoardDeck.par");
            await backend.CreateNewPartAsync();
            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(240.0, 160.0, 5.0, Direction: ExtrudeDirection.Negative));
            await backend.AddChamferAllEdgesAsync(1.5);
            await backend.SetFaceStyleAsync(new FaceStyleRequest("BoardSlate", FaceStyleTarget.Body, Red: 0.26, Green: 0.29, Blue: 0.34));
            await backend.SaveDocumentAsync(deckPath);
            await backend.CloseDocumentAsync(false);

            // Part 2: 12V SLA Robot Battery
            string battPath = Path.Combine(tmpDir, "Battery12V.par");
            await backend.CreateNewPartAsync();
            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(68.0, 44.0, 48.0, Direction: ExtrudeDirection.Positive));
            await backend.SetFaceStyleAsync(new FaceStyleRequest("BatteryBlack", FaceStyleTarget.Body, Red: 0.12, Green: 0.12, Blue: 0.13));
            await backend.SaveDocumentAsync(battPath);
            await backend.CloseDocumentAsync(false);

            // Part 3: Power Distribution Panel (PDP)
            string pdpPath = Path.Combine(tmpDir, "PDP.par");
            await backend.CreateNewPartAsync();
            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(76.0, 52.0, 22.0, Direction: ExtrudeDirection.Positive));
            await backend.SetFaceStyleAsync(new FaceStyleRequest("PdpCharcoal", FaceStyleTarget.Body, Red: 0.20, Green: 0.22, Blue: 0.25));
            await backend.SaveDocumentAsync(pdpPath);
            await backend.CloseDocumentAsync(false);

            // Part 4: roboRIO Controller
            string rioPath = Path.Combine(tmpDir, "RoboRIO.par");
            await backend.CreateNewPartAsync();
            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(56.0, 52.0, 24.0, Direction: ExtrudeDirection.Positive));
            await backend.SetFaceStyleAsync(new FaceStyleRequest("RioBlue", FaceStyleTarget.Body, Red: 0.14, Green: 0.42, Blue: 0.78));
            await backend.SaveDocumentAsync(rioPath);
            await backend.CloseDocumentAsync(false);

            // Part 5: Motor Controller
            string mcPath = Path.Combine(tmpDir, "MotorController.par");
            await backend.CreateNewPartAsync();
            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(36.0, 24.0, 14.0, Direction: ExtrudeDirection.Positive));
            await backend.SetFaceStyleAsync(new FaceStyleRequest("McOrange", FaceStyleTarget.Body, Red: 0.88, Green: 0.36, Blue: 0.08));
            await backend.SaveDocumentAsync(mcPath);
            await backend.CloseDocumentAsync(false);

            // Assembly: Place control board components and save before routing wire harness
            string asmPath = Path.Combine(tmpDir, "FirstRobotWiring.asm");
            await backend.CreateNewAssemblyAsync();
            await backend.AddAssemblyOccurrenceAsync(deckPath, 0, 0, 0);
            await backend.AddAssemblyOccurrenceAsync(battPath, -72, -36, 0);
            await backend.AddAssemblyOccurrenceAsync(pdpPath, -66, 36, 0);
            await backend.AddAssemblyOccurrenceAsync(rioPath, 68, 36, 0);
            await backend.AddAssemblyOccurrenceAsync(mcPath, 40, -40, 0);
            await backend.AddAssemblyOccurrenceAsync(mcPath, 88, -40, 0);
            await backend.SaveDocumentAsync(asmPath);

            // Route 5 color-coded 3D physical conductors via G7 cad_add_wire_harness_conductor
            var w1 = await backend.AddWireHarnessConductorAsync(new WireHarnessConductorRequest(
                [new(-52, -14, 48), new(-52, 0, 52), new(-52, 12, 22)],
                OuterDiameterMm: 5.0, Description: "12AWG_MainPos_Red", Red: 0.90, Green: 0.10, Blue: 0.10));
            Assert.True(w1.Success);

            var w2 = await backend.AddWireHarnessConductorAsync(new WireHarnessConductorRequest(
                [new(-86, -14, 48), new(-86, 0, 52), new(-86, 12, 22)],
                OuterDiameterMm: 5.0, Description: "12AWG_MainGnd_Black", Red: 0.10, Green: 0.10, Blue: 0.10));
            Assert.True(w2.Success);

            var w3 = await backend.AddWireHarnessConductorAsync(new WireHarnessConductorRequest(
                [new(-28, 36, 14), new(4, 36, 20), new(40, 36, 16)],
                OuterDiameterMm: 3.5, Description: "16AWG_RioPower_Red", Red: 0.88, Green: 0.16, Blue: 0.16));
            Assert.True(w3.Success);

            var w4 = await backend.AddWireHarnessConductorAsync(new WireHarnessConductorRequest(
                [new(68, 10, 14), new(68, -10, 18), new(40, -28, 14)],
                OuterDiameterMm: 2.8, Description: "18AWG_CAN_Yellow", Red: 0.95, Green: 0.80, Blue: 0.08));
            Assert.True(w4.Success);

            var w5 = await backend.AddWireHarnessConductorAsync(new WireHarnessConductorRequest(
                [new(76, 10, 14), new(88, -10, 18), new(88, -28, 14)],
                OuterDiameterMm: 2.8, Description: "18AWG_CAN_Green", Red: 0.12, Green: 0.72, Blue: 0.24));
            Assert.True(w5.Success);

            var summary = await backend.ListWireHarnessAsync();
            Assert.Equal(5, summary.PathCount);
            Assert.True(summary.HarnessCount >= 1);
            Assert.Equal(5, summary.Conductors.Count);
            Assert.All(summary.Conductors, c =>
            {
                Assert.True(c.TrueLengthMm > 10.0, $"Expected positive conductor length for {c.Name}");
                Assert.True(c.OuterDiameterMm >= 2.5, $"Expected valid outer diameter for {c.Name}");
                Assert.False(string.IsNullOrWhiteSpace(c.Description));
            });
            Assert.Contains(summary.Conductors, c => c.Description == "12AWG_MainPos_Red" && Math.Abs(c.OuterDiameterMm - 5.0) < 0.05 && c.ColorRef > 0);
            Assert.Contains(summary.Conductors, c => c.Description == "18AWG_CAN_Yellow" && Math.Abs(c.OuterDiameterMm - 2.8) < 0.05 && c.ColorRef > 0);

            await backend.SaveDocumentAsync(asmPath);
            await backend.SetCameraViewAsync(CameraPreset.Isometric);
            var shot = await backend.CaptureViewportAsync(renderPath, 1280, 720);
            Assert.True(shot.FileSizeBytes > 8000);
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
            LiveTestCleanup.DeleteDirectoryBestEffort(tmpDir);
        }
    }
}
