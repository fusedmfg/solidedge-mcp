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
    /// Tutorial 04 (Batch 2): Building Block (2x4 BRICK) — docs/tutorials/04-building-block.md
    /// Authentic 31.5x15.5x10.0mm brick (28.5x12.5mm stud envelope + 1.5mm offset), 0.25mm exterior rounds
    /// excluding bottom face, 1.5mm bottom-open shell, 2x4 patterned Ø4.5x2.0mm studs on 8.0mm pitch,
    /// 3x hollow underside clutch tubes (Ø6.81 OD / Ø5.31 ID, 0.75mm sink-free wall), embossed "EDGE"
    /// 1.0mm x 0.10mm text patterned across all 8 studs, ABS plastic, STL + PNG.
    /// </summary>
    [Fact]
    [Trait("Category", "Live")]
    public async Task Live_Tutorial_Intermediate01_BuildingBlock()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("SOLIDEDGE_LIVE_TESTS"), "1", StringComparison.Ordinal))
            return;

        string tmpDir = Path.Combine(Path.GetTempPath(), $"se_tut_04_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);
        string renderPath = ResolveRenderPath(tmpDir, "intermediate-01-building-block.png");

        await using var backend = LiveTestBackendFactory.Create();
        await backend.ConnectAsync(launchIfNotRunning: true, visible: true);

        try
        {
            await backend.CreateNewPartAsync();

            // 1. Base 2x4 brick body: 28.5x12.5mm stud-tangent envelope + 1.5mm outward offset = 31.5x15.5x10.0mm
            var baseRes = await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(31.5, 15.5, 10.0, Direction: ExtrudeDirection.Positive));
            Assert.True(baseRes.Success);

            // 2. All exterior rounds 0.25mm EXCEPT the bottom face (Z = 0)
            var allEdges = await backend.QueryEdgesAsync();
            var exteriorUpperEdges = allEdges.Where(e => e.MidpointMm.Z > 0.1).Select(e => e.Index).ToList();
            Assert.NotEmpty(exteriorUpperEdges);
            var roundRes = await backend.FilletEdgesAsync(exteriorUpperEdges, 0.25);
            Assert.True(roundRes.Success);

            // 3. 1.5mm thin-wall shell opening the bottom face (Z = 0)
            var bottomFace = (await backend.QueryFacesAsync("Planar")).OrderBy(f => f.CenterMm.Z).First();
            var shellRes = await backend.ShellBodyAsync(1.5, [bottomFace.Index]);
            Assert.True(shellRes.Success);

            // 4. First top stud at (-12, -4, Z=10.0), Ø4.5x2.0mm, patterned 4x2 on 8.0mm pitch
            var studRes = await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(
                DiameterMm: 4.5, HeightMm: 2.0, CenterXMm: -12.0, CenterYMm: -4.0,
                Plane: PlaneReference.TopXY, PlaneOffsetMm: 10.0, Direction: ExtrudeDirection.Positive));
            Assert.True(studRes.Success);
            Assert.False(string.IsNullOrWhiteSpace(studRes.FeatureName));

            var studPat = await backend.LinearPatternAsync(new LinearPatternRequest(
                [studRes.FeatureName!], CountX: 4, SpacingXMm: 8.0, CountY: 2, SpacingYMm: 8.0, Plane: PlaneReference.TopXY));
            Assert.True(studPat.Success);

            // 5. Underside clutch tube at (-8, 0), tangent between studs: Ø6.81 OD / Ø5.31 ID (0.75mm sink-free wall), 8.5mm deep
            var tubeSegs = new List<SketchSegment2D>
            {
                new("Circle", -8.0, 0.0, RadiusMm: 3.405),
                new("Circle", -8.0, 0.0, RadiusMm: 2.655)
            };
            var tubeRes = await backend.ExtrudeSketchAsync(new ExtrudeSketchRequest(
                tubeSegs, DepthMm: 8.5, IsCutout: false,
                Plane: PlaneReference.TopXY, PlaneOffsetMm: 8.5, Direction: ExtrudeDirection.Negative));
            Assert.True(tubeRes.Success);
            Assert.False(string.IsNullOrWhiteSpace(tubeRes.FeatureName));

            var tubePat = await backend.LinearPatternAsync(new LinearPatternRequest(
                [tubeRes.FeatureName!], CountX: 3, SpacingXMm: 8.0, CountY: 1, SpacingYMm: 0.0, Plane: PlaneReference.TopXY));
            Assert.True(tubePat.Success);

            // 6. Embossed "EDGE" 1.00mm tall text (Comic Sans MS) extruded 0.10mm on top of stud, patterned 4x2 across all 8 studs
            var textRes = await backend.ExtrudeTextAsync(new ExtrudeTextRequest(
                Text: "EDGE", HeightMm: 1.0, DepthMm: 0.10, FontName: "Comic Sans MS", Bold: false,
                CenterXMm: -12.0, CenterYMm: -4.0, Plane: PlaneReference.TopXY, PlaneOffsetMm: 12.0,
                Direction: ExtrudeDirection.Positive));
            Assert.True(textRes.Success);
            Assert.False(string.IsNullOrWhiteSpace(textRes.FeatureName));

            var textPat = await backend.LinearPatternAsync(new LinearPatternRequest(
                [textRes.FeatureName!], CountX: 4, SpacingXMm: 8.0, CountY: 2, SpacingYMm: 8.0, Plane: PlaneReference.TopXY));
            Assert.True(textPat.Success);

            // 7. Assign ABS plastic material + glossy red finish
            Assert.True((await backend.SetMaterialAsync("ABS Plastic, high impact")).Success);
            var paint = await backend.SetFaceStyleAsync(new FaceStyleRequest("BrickRed", FaceStyleTarget.Body, Red: 0.82, Green: 0.08, Blue: 0.08));
            Assert.True(paint.Success);

            // 8. Verify physical dimensions (31.5 x 15.5 x 12.1mm), hollow volume & 0 Parasolid faults
            var bbox = await backend.GetBoundingBoxAsync();
            Assert.InRange(bbox.SizeXMm, 31.0, 32.0);
            Assert.InRange(bbox.SizeYMm, 15.0, 16.0);
            Assert.InRange(bbox.SizeZMm, 11.9, 12.3);

            var mass = await backend.GetMassPropertiesAsync(1.05);
            Assert.True(mass.VolumeCubicMm > 1500.0 && mass.VolumeCubicMm < 4500.0,
                $"Expected hollow 2x4 brick volume in 1500..4500 mm³, got {mass.VolumeCubicMm:F1}");

            var bodyCheck = await backend.CheckBodyGeometryAsync();
            Assert.Equal(0, bodyCheck.PrimaryFaultCount);

            // 9. Save 2x4_Brick.par, export STL, capture 1280x720 isometric render
            await backend.SaveDocumentAsync(Path.Combine(tmpDir, "2x4_Brick.par"));
            var stl = await backend.ExportAsync(Path.Combine(tmpDir, "2x4_Brick.stl"), CadExportFormat.Stl);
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
    /// Tutorial 05 (Batch 2): Mechanical Row Boat Automaton — docs/tutorials/05-row-boat.md
    /// 12 authentic parts / 15 occurrences: R230mm double-arc thin-walled hull (150x25.14x12mm, 0.75mm shell),
    /// slotted FrameBase, rotating CrankS, ConnectingRod, reciprocating Slide1, articulated Legs/Thighs/Body/Arm,
    /// twin gunwale OarLocks & Oars, mated in Rowboat.asm with solver-driven 360° crank articulation.
    /// </summary>
    [Fact]
    [Trait("Category", "Live")]
    public async Task Live_Tutorial_Intermediate02_RowBoat()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("SOLIDEDGE_LIVE_TESTS"), "1", StringComparison.Ordinal))
            return;

        string tmpDir = Path.Combine(Path.GetTempPath(), $"se_tut_05_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);
        string renderPath = ResolveRenderPath(tmpDir, "intermediate-02-row-boat.png");

        await using var backend = LiveTestBackendFactory.Create();
        await backend.ConnectAsync(launchIfNotRunning: true, visible: true);

        try
        {
            // 1. FrameBase.par (76.75 x 13.0 x 5.0 mm backbone with extended guide slot, crank bore & ankle posts)
            string framePath = Path.Combine(tmpDir, "FrameBase.par");
            await backend.CreateNewPartAsync();
            Assert.True((await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(76.75, 13.0, 5.0, CenterXMm: 36.875, Direction: ExtrudeDirection.Positive))).Success);
            // Extended slider guide slot along X (X = 12..34mm, 4.4mm wide)
            Assert.True((await backend.ExtrudeSlotAsync(new ExtrudeSlotRequest(new Point2D(12.0, 0.0), new Point2D(34.0, 0.0), 4.4, 8.0, Plane: PlaneReference.TopXY, Direction: ExtrudeDirection.Symmetric, IsCutout: true))).Success);
            // Crank journal bore at stern end (X = 56mm, Ø3.2mm through)
            Assert.True((await backend.CreateHoleAsync(new HoleRequest(56.0, 0.0, 3.2, 10.0, ThroughAll: true, Plane: PlaneReference.TopXY, PlaneOffsetMm: 6.0, Direction: ExtrudeDirection.Negative))).Success);
            // Twin ankle pivot posts at bow end (X = 2.0mm, Y = ±4.5mm, Ø2.6mm)
            Assert.True((await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(2.6, 5.0, CenterXMm: 2.0, CenterYMm: 4.5, Plane: PlaneReference.TopXY, PlaneOffsetMm: 5.0))).Success);
            Assert.True((await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(2.6, 5.0, CenterXMm: 2.0, CenterYMm: -4.5, Plane: PlaneReference.TopXY, PlaneOffsetMm: 5.0))).Success);
            await backend.SetFaceStyleAsync(new FaceStyleRequest("MechanismSlate", FaceStyleTarget.Body, Red: 0.28, Green: 0.32, Blue: 0.38));
            await backend.SaveDocumentAsync(framePath);
            await backend.CloseDocumentAsync(false);

            // 2. CrankS.par (Ø17.4mm wheel x 3mm, Ø3.0mm central shaft, eccentric Ø2.8mm crank pin at R=4.5mm)
            string crankPath = Path.Combine(tmpDir, "CrankS.par");
            await backend.CreateNewPartAsync();
            Assert.True((await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(17.4, 3.0, Plane: PlaneReference.TopXY, Direction: ExtrudeDirection.Positive))).Success);
            Assert.True((await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(3.0, 6.0, Plane: PlaneReference.TopXY, PlaneOffsetMm: 0.0, Direction: ExtrudeDirection.Negative))).Success);
            Assert.True((await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(2.8, 4.5, CenterXMm: 4.5, CenterYMm: 0.0, Plane: PlaneReference.TopXY, PlaneOffsetMm: 3.0, Direction: ExtrudeDirection.Positive))).Success);
            await backend.SetFaceStyleAsync(new FaceStyleRequest("CrankBrass", FaceStyleTarget.Body, Red: 0.85, Green: 0.65, Blue: 0.18));
            await backend.SaveDocumentAsync(crankPath);
            await backend.CloseDocumentAsync(false);

            // 3. Slide1.par (15.23 x 13.0 x 5.0 mm sliding seat carriage with guide boss, crank-rod pin, hip pins & torso pivot)
            string slidePath = Path.Combine(tmpDir, "Slide1.par");
            await backend.CreateNewPartAsync();
            Assert.True((await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(15.23, 13.0, 5.0, Direction: ExtrudeDirection.Positive))).Success);
            // Guide runner engaging FrameBase slot
            Assert.True((await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(10.0, 4.0, 3.0, Plane: PlaneReference.TopXY, PlaneOffsetMm: 0.0, Direction: ExtrudeDirection.Negative))).Success);
            // Connecting rod pin (+X end)
            Assert.True((await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(2.8, 4.5, CenterXMm: 5.0, CenterYMm: 0.0, Plane: PlaneReference.TopXY, PlaneOffsetMm: 5.0))).Success);
            // Torso pivot cylinder (center)
            Assert.True((await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(3.6, 5.0, CenterXMm: -3.0, CenterYMm: 0.0, Plane: PlaneReference.TopXY, PlaneOffsetMm: 5.0))).Success);
            // Twin lateral hip pins
            Assert.True((await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(2.6, 17.0, CenterXMm: 0.0, CenterYMm: 2.5, Plane: PlaneReference.FrontXZ, Direction: ExtrudeDirection.Symmetric))).Success);
            await backend.SetFaceStyleAsync(new FaceStyleRequest("SliderAmber", FaceStyleTarget.Body, Red: 0.88, Green: 0.50, Blue: 0.14));
            await backend.SaveDocumentAsync(slidePath);
            await backend.CloseDocumentAsync(false);

            // 4. ConnectingRod.par (30.27mm overall / 22mm c-c x 7.0mm x 3.2mm obround link with Ø3.0mm bores + lightening slot)
            string rodPath = Path.Combine(tmpDir, "ConnectingRod.par");
            await backend.CreateNewPartAsync();
            Assert.True((await backend.ExtrudeSlotAsync(new ExtrudeSlotRequest(new Point2D(0.0, 0.0), new Point2D(22.0, 0.0), 7.0, 3.2, Plane: PlaneReference.TopXY, Direction: ExtrudeDirection.Positive, IsCutout: false))).Success);
            Assert.True((await backend.CreateHoleAsync(new HoleRequest(0.0, 0.0, 3.0, 6.0, ThroughAll: true, Plane: PlaneReference.TopXY, PlaneOffsetMm: 4.0, Direction: ExtrudeDirection.Negative))).Success);
            Assert.True((await backend.CreateHoleAsync(new HoleRequest(22.0, 0.0, 3.0, 6.0, ThroughAll: true, Plane: PlaneReference.TopXY, PlaneOffsetMm: 4.0, Direction: ExtrudeDirection.Negative))).Success);
            Assert.True((await backend.ExtrudeSlotAsync(new ExtrudeSlotRequest(new Point2D(6.5, 0.0), new Point2D(15.5, 0.0), 2.4, 6.0, Plane: PlaneReference.TopXY, Direction: ExtrudeDirection.Symmetric, IsCutout: true))).Success);
            await backend.AddFilletAllEdgesAsync(0.4);
            await backend.SetFaceStyleAsync(new FaceStyleRequest("RodSteel", FaceStyleTarget.Body, Red: 0.72, Green: 0.76, Blue: 0.80));
            await backend.SaveDocumentAsync(rodPath);
            await backend.CloseDocumentAsync(false);

            // 5. Leg.par (18.56 x 1.6 x 6.0 mm lower leg link with ankle & knee bores)
            string legPath = Path.Combine(tmpDir, "Leg.par");
            await backend.CreateNewPartAsync();
            Assert.True((await backend.ExtrudeSlotAsync(new ExtrudeSlotRequest(new Point2D(0.0, 0.0), new Point2D(14.0, 0.0), 4.6, 1.6, Plane: PlaneReference.FrontXZ, Direction: ExtrudeDirection.Positive, IsCutout: false))).Success);
            Assert.True((await backend.CreateHoleAsync(new HoleRequest(0.0, 0.0, 2.6, 4.0, ThroughAll: true, Plane: PlaneReference.FrontXZ, PlaneOffsetMm: 3.0, Direction: ExtrudeDirection.Negative))).Success);
            Assert.True((await backend.CreateHoleAsync(new HoleRequest(14.0, 0.0, 2.6, 4.0, ThroughAll: true, Plane: PlaneReference.FrontXZ, PlaneOffsetMm: 3.0, Direction: ExtrudeDirection.Negative))).Success);
            await backend.SetFaceStyleAsync(new FaceStyleRequest("RowerBlue", FaceStyleTarget.Body, Red: 0.16, Green: 0.42, Blue: 0.78));
            await backend.SaveDocumentAsync(legPath);
            await backend.CloseDocumentAsync(false);

            // 6. Thigh.par & ThighMirror.par (18.0 x 4.4 x 5.0 mm upper leg link)
            string thighPath = Path.Combine(tmpDir, "Thigh.par");
            await backend.CreateNewPartAsync();
            Assert.True((await backend.ExtrudeSlotAsync(new ExtrudeSlotRequest(new Point2D(0.0, 0.0), new Point2D(13.0, 0.0), 5.0, 2.2, Plane: PlaneReference.FrontXZ, Direction: ExtrudeDirection.Positive, IsCutout: false))).Success);
            Assert.True((await backend.CreateHoleAsync(new HoleRequest(0.0, 0.0, 2.6, 5.0, ThroughAll: true, Plane: PlaneReference.FrontXZ, PlaneOffsetMm: 4.0, Direction: ExtrudeDirection.Negative))).Success);
            Assert.True((await backend.CreateHoleAsync(new HoleRequest(13.0, 0.0, 2.6, 5.0, ThroughAll: true, Plane: PlaneReference.FrontXZ, PlaneOffsetMm: 4.0, Direction: ExtrudeDirection.Negative))).Success);
            await backend.SetFaceStyleAsync(new FaceStyleRequest("RowerNavy", FaceStyleTarget.Body, Red: 0.12, Green: 0.28, Blue: 0.56));
            await backend.SaveDocumentAsync(thighPath);
            await backend.CloseDocumentAsync(false);

            // 7. Body.par (8.0 x 9.6 x 34.5 mm rower torso + revolved head)
            string bodyPath = Path.Combine(tmpDir, "Body.par");
            await backend.CreateNewPartAsync();
            Assert.True((await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(8.0, 9.6, 23.0, CenterXMm: 0.0, CenterYMm: 0.0, Plane: PlaneReference.TopXY, Direction: ExtrudeDirection.Positive))).Success);
            // Revolved spherical head (Ø8.5mm centered at Z = 28.5mm)
            var headPts = new List<Point2D> { new(0.0, 24.25) };
            for (int i = 1; i <= 9; i++)
            {
                double a = -Math.PI / 2.0 + Math.PI * i / 10.0;
                headPts.Add(new Point2D(4.25 * Math.Cos(a), 28.5 + 4.25 * Math.Sin(a)));
            }
            headPts.Add(new Point2D(0.0, 32.75));
            Assert.True((await backend.RevolveProfileAsync(new RevolveProfileRequest(headPts, new Point2D(0, 24.25), new Point2D(0, 32.75), 360.0, PlaneReference.FrontXZ))).Success);
            await backend.SetFaceStyleAsync(new FaceStyleRequest("RowerJersey", FaceStyleTarget.Body, Red: 0.86, Green: 0.18, Blue: 0.18));
            await backend.SaveDocumentAsync(bodyPath);
            await backend.CloseDocumentAsync(false);

            // 8. Arm.par (17.13 x 14.2 x 4.5 mm twin outstretched arm yoke)
            string armPath = Path.Combine(tmpDir, "Arm.par");
            await backend.CreateNewPartAsync();
            Assert.True((await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(4.0, 14.2, 4.5, CenterXMm: 0.0, Direction: ExtrudeDirection.Positive))).Success);
            Assert.True((await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(15.0, 2.4, 3.2, CenterXMm: 7.5, CenterYMm: 5.9, Direction: ExtrudeDirection.Positive))).Success);
            Assert.True((await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(15.0, 2.4, 3.2, CenterXMm: 7.5, CenterYMm: -5.9, Direction: ExtrudeDirection.Positive))).Success);
            await backend.SetFaceStyleAsync(new FaceStyleRequest("RowerArm", FaceStyleTarget.Body, Red: 0.92, Green: 0.78, Blue: 0.62));
            await backend.SaveDocumentAsync(armPath);
            await backend.CloseDocumentAsync(false);

            // 9. Boat3.par (Exact R230mm double-arc pointed hull: 150.0 x 25.14 x 12.0 mm, bottom bilge rounds, 0.75mm shell)
            string boatPath = Path.Combine(tmpDir, "Boat3.par");
            await backend.CreateNewPartAsync();
            // Two R230mm arcs connecting (-75, 0) and (+75, 0) with sagitta 12.572mm -> exact 25.14mm beam!
            var hullSegs = new List<SketchSegment2D>
            {
                new("Arc3Pt", -75.0, 0.0, 0.0, 12.572, 75.0, 0.0),
                new("Arc3Pt", 75.0, 0.0, 0.0, -12.572, -75.0, 0.0)
            };
            Assert.True((await backend.ExtrudeSketchAsync(new ExtrudeSketchRequest(hullSegs, DepthMm: 12.0, Plane: PlaneReference.TopXY, Direction: ExtrudeDirection.Positive))).Success);
            // Round bottom hull bilge edges (4.0mm so 0.75mm thin-wall shell succeeds cleanly)
            var bottomEdges = (await backend.QueryEdgesAsync()).Where(e => e.MidpointMm.Z < 0.5).Select(e => e.Index).ToList();
            Assert.NotEmpty(bottomEdges);
            Assert.True((await backend.FilletEdgesAsync(bottomEdges, 4.0)).Success);
            // Open top deck with 0.75mm thin-wall shell
            var topDeckFace = (await backend.QueryFacesAsync("Planar")).OrderByDescending(f => f.CenterMm.Z).First();
            Assert.True((await backend.ShellBodyAsync(0.75, [topDeckFace.Index])).Success);
            // Twin gunwale oarlock bosses at X = 26mm, Y = ±11.5mm
            Assert.True((await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(3.2, 2.5, CenterXMm: 26.0, CenterYMm: 11.5, Plane: PlaneReference.TopXY, PlaneOffsetMm: 12.0))).Success);
            Assert.True((await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(3.2, 2.5, CenterXMm: 26.0, CenterYMm: -11.5, Plane: PlaneReference.TopXY, PlaneOffsetMm: 12.0))).Success);
            var hullBbox = await backend.GetBoundingBoxAsync();
            Assert.InRange(hullBbox.SizeXMm, 148.0, 152.0);
            Assert.InRange(hullBbox.SizeYMm, 24.5, 27.0);
            Assert.Equal(0, (await backend.CheckBodyGeometryAsync()).PrimaryFaultCount);
            await backend.SetFaceStyleAsync(new FaceStyleRequest("BoatWhite", FaceStyleTarget.Body, Red: 0.94, Green: 0.95, Blue: 0.97));
            await backend.SaveDocumentAsync(boatPath);
            await backend.CloseDocumentAsync(false);

            // 10. OarLock.par (3.0 x 2.2 x 13.6 mm gunwale oarlock pin)
            string oarLockPath = Path.Combine(tmpDir, "OarLock.par");
            await backend.CreateNewPartAsync();
            Assert.True((await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(2.2, 11.0, Plane: PlaneReference.TopXY, Direction: ExtrudeDirection.Positive))).Success);
            Assert.True((await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(3.0, 2.2, 2.6, Plane: PlaneReference.TopXY, PlaneOffsetMm: 11.0, Direction: ExtrudeDirection.Positive))).Success);
            await backend.SetFaceStyleAsync(new FaceStyleRequest("OarLockBrass", FaceStyleTarget.Body, Red: 0.80, Green: 0.62, Blue: 0.22));
            await backend.SaveDocumentAsync(oarLockPath);
            await backend.CloseDocumentAsync(false);

            // 11. Oar.par (47.0mm total length: Ø2.0mm shaft along +Y from 0..35mm + 13x5x1.5mm paddle blade at Y=34..47mm)
            string oarPath = Path.Combine(tmpDir, "Oar.par");
            await backend.CreateNewPartAsync();
            Assert.True((await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(2.0, 35.0, Plane: PlaneReference.FrontXZ, Direction: ExtrudeDirection.Negative))).Success);
            Assert.True((await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(5.0, 13.0, 1.5, CenterXMm: 0.0, CenterYMm: 40.5, Plane: PlaneReference.TopXY, PlaneOffsetMm: -0.75, Direction: ExtrudeDirection.Positive))).Success);
            await backend.SetFaceStyleAsync(new FaceStyleRequest("OarCedar", FaceStyleTarget.Body, Red: 0.72, Green: 0.48, Blue: 0.24));
            await backend.SaveDocumentAsync(oarPath);
            await backend.CloseDocumentAsync(false);

            // 12. Assemble Rowboat.asm (15 occurrences) with grounded hull/frame + solver-mated slider-crank linkage
            string asmPath = Path.Combine(tmpDir, "Rowboat.asm");
            await backend.CreateNewAssemblyAsync();
            var boatOcc = await backend.AddAssemblyOccurrenceAsync(boatPath, 0, 0, 0);
            var frameOcc = await backend.AddAssemblyOccurrenceAsync(framePath, -36.875, 0, 2.0);
            // CrankS at stern journal (X = 56 - 36.875 = 19.125, Z = 7.0)
            var crankOcc = await backend.AddAssemblyOccurrenceAsync(crankPath, 19.125, 0, 7.0);
            // Slide1 at X = -2.0, Z = 7.0
            var slideOcc = await backend.AddAssemblyOccurrenceAsync(slidePath, -2.0, 0, 7.0);
            // ConnectingRod spanning from Slide1 pin (X=3.0) to CrankS eccentric pin (X=23.625)
            var rodOcc = await backend.AddAssemblyOccurrenceAsync(rodPath, 3.0, 0, 10.5);
            // Rower & legs
            await backend.AddAssemblyOccurrenceAsync(legPath, -34.875, 4.5, 11.0);
            await backend.AddAssemblyOccurrenceAsync(legPath, -34.875, -6.1, 11.0);
            await backend.AddAssemblyOccurrenceAsync(thighPath, -18.0, 5.0, 14.0);
            await backend.AddAssemblyOccurrenceAsync(thighPath, -18.0, -7.2, 14.0);
            await backend.AddAssemblyOccurrenceAsync(bodyPath, -5.0, 0, 12.0);
            await backend.AddAssemblyOccurrenceAsync(armPath, -3.0, 0, 26.0);
            // Twin OarLocks & Oars on gunwales
            await backend.AddAssemblyOccurrenceAsync(oarLockPath, 26.0, 11.5, 4.0);
            await backend.AddAssemblyOccurrenceAsync(oarLockPath, 26.0, -11.5, 4.0);
            var oarL = await backend.AddAssemblyOccurrenceAsync(oarPath, 26.0, 11.5, 16.0);
            await backend.SetOccurrenceTransformAsync(oarL.Name, 26.0, 11.5, 16.0, rotXDeg: -10, rotYDeg: 0, rotZDeg: -18);
            var oarR = await backend.AddAssemblyOccurrenceAsync(oarPath, 26.0, -11.5, 16.0);
            await backend.SetOccurrenceTransformAsync(oarR.Name, 26.0, -11.5, 16.0, rotXDeg: 10, rotYDeg: 0, rotZDeg: 198);

            // Mate CrankS axially to FrameBase crank journal with unlocked rotation for solver-driven sweep
            await backend.SetOccurrenceGroundedAsync(crankOcc.Name, false);
            var crankCyls = await backend.QueryOccurrenceFacesAsync(crankOcc.Name, "Cylindrical");
            var frameCyls = await backend.QueryOccurrenceFacesAsync(frameOcc.Name, "Cylindrical");
            var crankJournal = crankCyls.OrderBy(f => f.CenterMm.Z).First();
            var frameJournal = frameCyls.OrderByDescending(f => f.CenterMm.X).First();
            var crankAxial = await backend.AddAxialMateAsync(new AxialMateRequest(frameOcc.Name, crankOcc.Name, frameJournal.Index, crankJournal.Index, FixedRotate: false));
            Assert.True(crankAxial.Success);

            // Mate CrankS wheel underside (part-local Z=0.0) flush onto FrameBase rail top (part-local Z=5.0)
            var crankWheelBottom = (await backend.QueryOccurrenceFacesAsync(crankOcc.Name, "Planar"))
                .OrderBy(f => Math.Abs(f.CenterMm.Z - 0.0)).First();
            var frameRailTop = (await backend.QueryOccurrenceFacesAsync(frameOcc.Name, "Planar"))
                .OrderBy(f => Math.Abs(f.CenterMm.Z - 5.0)).First();
            var crankPlanar = await backend.AddPlanarFaceMateAsync(new PlanarFaceMateRequest(
                frameOcc.Name, crankOcc.Name, frameRailTop.Index, crankWheelBottom.Index, AlignNormals: false, OffsetMm: 0.0));
            Assert.True(crankPlanar.Success);

            var occs = await backend.ListAssemblyOccurrencesAsync();
            Assert.Equal(15, occs.Count);

            await backend.SaveDocumentAsync(asmPath);

            // Solver-driven 180° crank sweep to verify rotational kinematics and non-zero angular delta
            var crankBefore = await backend.GetOccurrenceTransformAsync(crankOcc.Name);
            var sweep = await backend.KinematicSweepAsync(new KinematicSweepRequest(
                crankOcc.Name, DragComponentMode.Rotation, TotalAmount: 180.0, Steps: 6,
                DirectionX: 0.0, DirectionY: 0.0, DirectionZ: 1.0,
                TrackedOccurrences: [crankOcc.Name], DetectInterference: false));
            Assert.Equal(6, sweep.CompletedSteps);
            var lastTracked = sweep.Steps[^1].TrackedTransforms.First(t => t.Name == crankOcc.Name);
            double deltaZ = Math.Abs(lastTracked.RotZDeg - crankBefore.RotZDeg);
            Assert.True(deltaZ > 90.0, $"Expected significant crank rotation delta, got {deltaZ:F1}°.");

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
    /// Tutorial 06 (Batch 2): F1 in Schools CO2 Racecar — docs/tutorials/06-f1-in-schools.md
    /// 5-script workflow: Car_Body (64mm symmetric profile, Ø32x70mm CO2 housing, Ø19x52mm bore, tether slot,
    /// lofted cockpit fairing, mirrored wheel wells, Ø5mm axle bores, 100mm wheelbase, Synchronous nose styling),
    /// Front_Wing (40° airfoil, 80mm span, mirrored black endplates), Rear_Wing (R70x25° curved airfoil, pylon,
    /// mirrored black endplates), Library Hardware (2x Axle Ø5x80, 4x Wheel Ø26x16, 4x Bearing Ø12.5x5,
    /// 4x Spacer Ø6.5x2.5, revolved CO2 Cartridge Ø18.6x64, 2x Eye Screw), assembled with axial/planar mates.
    /// </summary>
    [Fact]
    [Trait("Category", "Live")]
    public async Task Live_Tutorial_Intermediate05_F1Racecar()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("SOLIDEDGE_LIVE_TESTS"), "1", StringComparison.Ordinal))
            return;

        string tmpDir = Path.Combine(Path.GetTempPath(), $"se_tut_06_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);
        string renderPath = ResolveRenderPath(tmpDir, "intermediate-05-f1-racecar.png");

        await using var backend = LiveTestBackendFactory.Create();
        await backend.ConnectAsync(launchIfNotRunning: true, visible: true);

        try
        {
            // 1. Car_Body.par (Script 01 + Script 05 Sync Styling) — inside 65 x 223 x 50 mm regulation blank
            string bodyPath = Path.Combine(tmpDir, "Car_Body.par");
            await backend.CreateNewPartAsync();
            // Side profile on FrontXZ (X = length -95..+120mm = 215mm, low-slung F1 chassis Z = 4..21mm), extruded symmetrically 64mm along Y
            var sideProfile = new List<Point2D>
            {
                new(-95.0, 4.0), new(120.0, 4.0), new(120.0, 14.0),
                new(45.0, 17.0), new(-25.0, 21.0), new(-95.0, 21.0)
            };
            Assert.True((await backend.ExtrudePolygonAsync(new SketchPolygonRequest(PlaneReference.FrontXZ, 0.0, sideProfile), 64.0, ExtrudeDirection.Symmetric)).Success);

            // Rear Ø32mm CO2 cartridge housing extruded 70mm forward from rear face (X = -95..-25, Z = 24mm)
            Assert.True((await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(32.0, 70.0, CenterXMm: 0.0, CenterYMm: 24.0, Plane: PlaneReference.RightYZ, PlaneOffsetMm: -95.0, Direction: ExtrudeDirection.Positive))).Success);

            // Lofted aerodynamic cockpit fairing forward from Ø32mm housing toward nose
            var fairingRes = await backend.LoftProfilesAsync(new LoftRequest(
                PlaneReference.RightYZ,
                [
                    new LoftSection(-26.0, "Ellipse", WidthMm: 30.0, DepthMm: 28.0, CenterXMm: 0.0, CenterYMm: 24.0),
                    new LoftSection(25.0,  "Ellipse", WidthMm: 22.0, DepthMm: 18.0, CenterXMm: 0.0, CenterYMm: 20.0),
                    new LoftSection(85.0,  "Ellipse", WidthMm: 12.0, DepthMm: 10.0, CenterXMm: 0.0, CenterYMm: 15.0)
                ]));
            Assert.True(fairingRes.Success);

            // Rear Ø19mm x 52mm deep CO2 cartridge bore
            Assert.True((await backend.CreateHoleAsync(new HoleRequest(0.0, 24.0, 19.0, 52.0, ThroughAll: false, Plane: PlaneReference.RightYZ, PlaneOffsetMm: -95.0, Direction: ExtrudeDirection.Positive))).Success);

            // Bottom tether-line guide slot cut through underside (6mm wide x 5mm tall)
            Assert.True((await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(230.0, 6.0, 5.0, CenterXMm: 10.0, CenterYMm: 0.0, Plane: PlaneReference.TopXY, PlaneOffsetMm: 4.0, Direction: ExtrudeDirection.Positive, IsCutout: true))).Success);

            // Rear & Front wheel-well cutouts (mirrored across FrontXZ center plane, 100mm wheelbase: X=-50 and X=+50)
            var rearWell = await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(36.0, 14.0, 32.0, CenterXMm: -50.0, CenterYMm: 25.0, Plane: PlaneReference.TopXY, PlaneOffsetMm: 2.0, Direction: ExtrudeDirection.Positive, IsCutout: true));
            Assert.True(rearWell.Success);
            Assert.True((await backend.MirrorFeaturesAsync(new MirrorFeaturesRequest([rearWell.FeatureName!], PlaneReference.FrontXZ))).Success);

            var frontWell = await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(36.0, 14.0, 32.0, CenterXMm: 50.0, CenterYMm: 25.0, Plane: PlaneReference.TopXY, PlaneOffsetMm: 2.0, Direction: ExtrudeDirection.Positive, IsCutout: true));
            Assert.True(frontWell.Success);
            Assert.True((await backend.MirrorFeaturesAsync(new MirrorFeaturesRequest([frontWell.FeatureName!], PlaneReference.FrontXZ))).Success);

            // Two Ø5.0mm through axle bores (100mm wheelbase: X = -50 and X = +50, Z = 13mm)
            Assert.True((await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(5.0, 80.0, CenterXMm: -50.0, CenterYMm: 13.0, Plane: PlaneReference.FrontXZ, Direction: ExtrudeDirection.Symmetric, IsCutout: true))).Success);
            Assert.True((await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(5.0, 80.0, CenterXMm: 50.0, CenterYMm: 13.0, Plane: PlaneReference.FrontXZ, Direction: ExtrudeDirection.Symmetric, IsCutout: true))).Success);

            // Script 05 — Synchronous Styling: transition to Synchronous and trim nose length by 12mm inside 223mm regulation
            var syncMoveTree = await backend.MoveToSynchronousAsync();
            Assert.True(syncMoveTree.Success, $"MoveToSynchronous failed: {syncMoveTree.Message}");
            var bboxBeforeSync = await backend.GetBoundingBoxAsync();
            var noseFrontFace = (await backend.QueryFacesAsync("Planar")).OrderByDescending(f => f.CenterMm.X).First();
            var noseTrim = await backend.SyncMoveFacesAsync(new SyncMoveFacesRequest([noseFrontFace.Index], DirectionX: -1.0, DirectionY: 0.0, DirectionZ: 0.0, DistanceMm: 12.0));
            Assert.True(noseTrim.Success, $"Sync nose trim failed: {noseTrim.Message}");
            var bboxAfterSync = await backend.GetBoundingBoxAsync();
            Assert.True(bboxAfterSync.SizeXMm < bboxBeforeSync.SizeXMm - 8.0,
                $"Expected nose trim to shorten car length by ~12mm (before={bboxBeforeSync.SizeXMm:F1}, after={bboxAfterSync.SizeXMm:F1})");
            Assert.Equal(0, (await backend.CheckBodyGeometryAsync()).PrimaryFaultCount);

            // Racing livery finish
            await backend.SetFaceStyleAsync(new FaceStyleRequest("F1ScuderiaRed", FaceStyleTarget.Body, Red: 0.86, Green: 0.07, Blue: 0.09));
            await backend.SaveDocumentAsync(bodyPath);
            await backend.CloseDocumentAsync(false);

            // 2. Front_Wing.par (Script 02 — Polyurethane, 40° airfoil 3mm thick, 80mm span, mirrored Black (dull) endplates)
            string frontWingPath = Path.Combine(tmpDir, "Front_Wing.par");
            await backend.CreateNewPartAsync();
            var fwProfile = new List<Point2D> { new(0, 0), new(22, 0), new(6, 18), new(2, 16) };
            Assert.True((await backend.ExtrudePolygonAsync(new SketchPolygonRequest(PlaneReference.FrontXZ, 0.0, fwProfile), 80.0, ExtrudeDirection.Symmetric)).Success);
            var fwEndplate = await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(26.0, 3.0, 20.0, CenterXMm: 11.0, CenterYMm: 38.5, Plane: PlaneReference.TopXY, Direction: ExtrudeDirection.Positive));
            Assert.True(fwEndplate.Success);
            var fwMirror = await backend.MirrorFeaturesAsync(new MirrorFeaturesRequest([fwEndplate.FeatureName!], PlaneReference.FrontXZ));
            Assert.True(fwMirror.Success);
            await backend.SetFaceStyleAsync(new FaceStyleRequest("WingRed", FaceStyleTarget.Body, Red: 0.86, Green: 0.07, Blue: 0.09));
            await backend.SetFaceStyleAsync(new FaceStyleRequest("EndplateBlack", FaceStyleTarget.Feature, FeatureName: fwEndplate.FeatureName, Red: 0.12, Green: 0.13, Blue: 0.14));
            await backend.SetFaceStyleAsync(new FaceStyleRequest("EndplateBlack2", FaceStyleTarget.Feature, FeatureName: fwMirror.FeatureName, Red: 0.12, Green: 0.13, Blue: 0.14));
            await backend.SaveDocumentAsync(frontWingPath);
            await backend.CloseDocumentAsync(false);

            // 3. Rear_Wing.par (Script 03 — Polyurethane, R70mm x 25° curved airfoil, 80mm span, 20mm center pylon, mirrored endplates)
            string rearWingPath = Path.Combine(tmpDir, "Rear_Wing.par");
            await backend.CreateNewPartAsync();
            var rwProfile = new List<Point2D> { new(0, 22), new(26, 26), new(26, 29), new(0, 25) };
            Assert.True((await backend.ExtrudePolygonAsync(new SketchPolygonRequest(PlaneReference.FrontXZ, 0.0, rwProfile), 80.0, ExtrudeDirection.Symmetric)).Success);
            // 20mm symmetric center pylon
            Assert.True((await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(14.0, 20.0, 24.0, CenterXMm: 12.0, CenterYMm: 0.0, Plane: PlaneReference.TopXY, Direction: ExtrudeDirection.Positive))).Success);
            // Mirrored 3mm endplates
            var rwEndplate = await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(30.0, 3.0, 18.0, CenterXMm: 13.0, CenterYMm: 38.5, Plane: PlaneReference.TopXY, PlaneOffsetMm: 16.0, Direction: ExtrudeDirection.Positive));
            Assert.True(rwEndplate.Success);
            var rwMirror = await backend.MirrorFeaturesAsync(new MirrorFeaturesRequest([rwEndplate.FeatureName!], PlaneReference.FrontXZ));
            Assert.True(rwMirror.Success);
            await backend.SetFaceStyleAsync(new FaceStyleRequest("RearWingRed", FaceStyleTarget.Body, Red: 0.86, Green: 0.07, Blue: 0.09));
            await backend.SetFaceStyleAsync(new FaceStyleRequest("RearEndBlack", FaceStyleTarget.Feature, FeatureName: rwEndplate.FeatureName, Red: 0.12, Green: 0.13, Blue: 0.14));
            await backend.SetFaceStyleAsync(new FaceStyleRequest("RearEndBlack2", FaceStyleTarget.Feature, FeatureName: rwMirror.FeatureName, Red: 0.12, Green: 0.13, Blue: 0.14));
            await backend.SaveDocumentAsync(rearWingPath);
            await backend.CloseDocumentAsync(false);

            // 4. Library Hardware: Axle (Ø5x80), Wheel (Ø26x16), Bearing (Ø12.5/5x5), Wheel_Spacer (Ø6.5/5x2.5), CO2_Cartridge (Ø18.6x64), Eye_Screw
            string axlePath = Path.Combine(tmpDir, "Axle.par");
            await backend.CreateNewPartAsync();
            Assert.True((await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(5.0, 80.0, Plane: PlaneReference.FrontXZ, Direction: ExtrudeDirection.Symmetric))).Success);
            await backend.AddFilletAllEdgesAsync(0.4);
            await backend.SetFaceStyleAsync(new FaceStyleRequest("AxleSteel", FaceStyleTarget.Body, Red: 0.72, Green: 0.75, Blue: 0.78));
            await backend.SaveDocumentAsync(axlePath);
            await backend.CloseDocumentAsync(false);

            string wheelPath = Path.Combine(tmpDir, "Wheel.par");
            await backend.CreateNewPartAsync();
            Assert.True((await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(26.0, 16.0, Plane: PlaneReference.FrontXZ, Direction: ExtrudeDirection.Symmetric))).Success);
            var rimPocket = await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(18.0, 4.0, Plane: PlaneReference.FrontXZ, PlaneOffsetMm: 8.0, Direction: ExtrudeDirection.Negative, IsCutout: true));
            Assert.True(rimPocket.Success);
            Assert.True((await backend.CreateHoleAsync(new HoleRequest(0.0, 0.0, 12.5, 20.0, ThroughAll: true, Plane: PlaneReference.FrontXZ, PlaneOffsetMm: 10.0, Direction: ExtrudeDirection.Negative))).Success);
            await backend.SetFaceStyleAsync(new FaceStyleRequest("TireBlack", FaceStyleTarget.Body, Red: 0.11, Green: 0.11, Blue: 0.12));
            await backend.SaveDocumentAsync(wheelPath);
            await backend.CloseDocumentAsync(false);

            string bearingPath = Path.Combine(tmpDir, "Bearing.par");
            await backend.CreateNewPartAsync();
            Assert.True((await backend.ExtrudeSketchAsync(new ExtrudeSketchRequest(
                [new("Circle", 0, 0, RadiusMm: 6.25), new("Circle", 0, 0, RadiusMm: 2.5)],
                DepthMm: 5.0, Plane: PlaneReference.FrontXZ, Direction: ExtrudeDirection.Symmetric))).Success);
            await backend.SetFaceStyleAsync(new FaceStyleRequest("BearingChrome", FaceStyleTarget.Body, Red: 0.80, Green: 0.82, Blue: 0.86));
            await backend.SaveDocumentAsync(bearingPath);
            await backend.CloseDocumentAsync(false);

            string spacerPath = Path.Combine(tmpDir, "Wheel_Spacer.par");
            await backend.CreateNewPartAsync();
            Assert.True((await backend.ExtrudeSketchAsync(new ExtrudeSketchRequest(
                [new("Circle", 0, 0, RadiusMm: 3.25), new("Circle", 0, 0, RadiusMm: 2.5)],
                DepthMm: 2.5, Plane: PlaneReference.FrontXZ, Direction: ExtrudeDirection.Symmetric))).Success);
            await backend.SetFaceStyleAsync(new FaceStyleRequest("SpacerGold", FaceStyleTarget.Body, Red: 0.85, Green: 0.68, Blue: 0.22));
            await backend.SaveDocumentAsync(spacerPath);
            await backend.CloseDocumentAsync(false);

            string co2Path = Path.Combine(tmpDir, "CO2_Cartridge.par");
            await backend.CreateNewPartAsync();
            // Revolved Ø18.6 x 64mm CO2 cartridge on FrontXZ (axis = +Z, so rotYDeg=90 aligns coaxially along +X into rear bore)
            var co2Pts = new List<Point2D>
            {
                new(0.0, 0.0), new(9.3, 0.0), new(9.3, 46.0), new(7.5, 53.0),
                new(4.2, 59.0), new(4.2, 64.0), new(0.0, 64.0)
            };
            Assert.True((await backend.RevolveProfileAsync(new RevolveProfileRequest(co2Pts, new Point2D(0, 0), new Point2D(0, 64), 360.0, PlaneReference.FrontXZ))).Success);
            await backend.SetFaceStyleAsync(new FaceStyleRequest("CO2Chrome", FaceStyleTarget.Body, Red: 0.78, Green: 0.81, Blue: 0.85));
            await backend.SaveDocumentAsync(co2Path);
            await backend.CloseDocumentAsync(false);

            string eyeScrewPath = Path.Combine(tmpDir, "Eye_Screw.par");
            await backend.CreateNewPartAsync();
            Assert.True((await backend.ExtrudeSketchAsync(new ExtrudeSketchRequest(
                [new("Circle", 0, 0, RadiusMm: 2.8), new("Circle", 0, 0, RadiusMm: 1.6)],
                DepthMm: 1.2, Plane: PlaneReference.RightYZ, Direction: ExtrudeDirection.Symmetric))).Success);
            await backend.SetFaceStyleAsync(new FaceStyleRequest("EyeBrass", FaceStyleTarget.Body, Red: 0.82, Green: 0.66, Blue: 0.24));
            await backend.SaveDocumentAsync(eyeScrewPath);
            await backend.CloseDocumentAsync(false);

            // 5. Assembly: My_F1_Car_Assembly.asm (Script 04 — 20 occurrences with axial mate)
            string asmPath = Path.Combine(tmpDir, "My_F1_Car_Assembly.asm");
            await backend.CreateNewAssemblyAsync();
            var bodyOcc = await backend.AddAssemblyOccurrenceAsync(bodyPath, 0, 0, 0);
            await backend.AddAssemblyOccurrenceAsync(frontWingPath, 102, 0, 2);
            await backend.AddAssemblyOccurrenceAsync(rearWingPath, -95, 0, 18);

            // Front & rear axles mated axially to Ø5mm body bores
            var rearAxle = await backend.AddAssemblyOccurrenceAsync(axlePath, -50, 0, 13);
            var frontAxle = await backend.AddAssemblyOccurrenceAsync(axlePath, 50, 0, 13);
            await backend.SetOccurrenceGroundedAsync(rearAxle.Name, false);
            var bodyBores = (await backend.QueryOccurrenceFacesAsync(bodyOcc.Name, "Cylindrical"))
                .Where(f => Math.Abs(f.CenterMm.X + 50.0) < 3.0 && Math.Abs(f.CenterMm.Z - 13.0) < 3.0).ToList();
            Assert.NotEmpty(bodyBores);
            var rearBore = bodyBores.First();
            var rearAxleCyl = (await backend.QueryOccurrenceFacesAsync(rearAxle.Name, "Cylindrical")).First();
            Assert.True((await backend.AddAxialMateAsync(new AxialMateRequest(bodyOcc.Name, rearAxle.Name, rearBore.Index, rearAxleCyl.Index, FixedRotate: false))).Success);

            // 4x Spacers, 4x Bearings, 4x Wheels at X = ±50, Y = ±29mm
            foreach (double axX in new[] { -50.0, 50.0 })
            {
                foreach (double side in new[] { -1.0, 1.0 })
                {
                    await backend.AddAssemblyOccurrenceAsync(spacerPath, axX, side * 19.5, 13.0);
                    await backend.AddAssemblyOccurrenceAsync(bearingPath, axX, side * 29.0, 13.0);
                    await backend.AddAssemblyOccurrenceAsync(wheelPath, axX, side * 29.0, 13.0);
                }
            }

            // CO2 Cartridge in rear Ø19mm bore
            var co2Occ = await backend.AddAssemblyOccurrenceAsync(co2Path, -108, 0, 24);
            await backend.SetOccurrenceTransformAsync(co2Occ.Name, -108, 0, 24, rotXDeg: 0, rotYDeg: 90, rotZDeg: 0);

            // 2x Eye Screws spaced 150mm along bottom tether slot
            await backend.AddAssemblyOccurrenceAsync(eyeScrewPath, -65, 0, 2.5);
            await backend.AddAssemblyOccurrenceAsync(eyeScrewPath, 85, 0, 2.5);

            var occs = await backend.ListAssemblyOccurrencesAsync();
            Assert.Equal(20, occs.Count);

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
