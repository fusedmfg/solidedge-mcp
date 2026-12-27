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
    public async Task AssemblyTools_AddWireHarnessConductor_SupportsNameAndAddedLengthMm()
    {
        var mock = new CadMcp.Tests.ModelLibrary.RecordingCadBackend();
        await mock.CreateNewAssemblyAsync();
        var tools = new AssemblyTools(mock);
        string json = """[{"x":0,"y":0,"z":0},{"x":60,"y":20,"z":15}]""";
        string result = await tools.AddWireHarnessConductorAsync(
            json,
            outerDiameterMm: 3.2,
            description: "12AWG_Stranded_Red",
            red: 0.9, green: 0.1, blue: 0.1,
            name: "Arm Motor Pos",
            addedLengthMm: 500.0);
        Assert.Contains("\"Success\": true", result, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Arm Motor Pos", result);
        Assert.Contains(mock.CallLog, e => e.Contains("+500mm", StringComparison.Ordinal));

        string listJson = await tools.ListWireHarnessAsync();
        Assert.Contains("\"Name\": \"Arm Motor Pos\"", listJson);
        Assert.Contains("\"CutLengthMm\": 620", listJson);
    }

    [Theory]
    [InlineData(-10.0)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public async Task SolidEdgeBackend_AddWireHarnessConductor_RejectsInvalidAddedLength(double invalidAddedLengthMm)
    {
        await using var backend = LiveTestBackendFactory.Create();
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            backend.AddWireHarnessConductorAsync(new WireHarnessConductorRequest(
                [new(0, 0, 0), new(50, 0, 0)],
                OuterDiameterMm: 3.0,
                AddedLengthMm: invalidAddedLengthMm)));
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

    [Fact]
    public async Task AdvancedModelingTools_ChamferEdges_AcceptsUnequalSetbacks()
    {
        var mock = new CadMcp.Tests.ModelLibrary.RecordingCadBackend();
        await mock.CreateNewPartAsync();
        var tools = new AdvancedModelingTools(mock);
        string result = await tools.ChamferEdgesAsync("[1]", setbackMm: 838.0, setback2Mm: 550.0, referenceFaceIndex: 2);
        Assert.Contains("\"Success\": true", result, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(mock.CallLog, entry => entry.Contains("C1=838", StringComparison.Ordinal) && entry.Contains("C2=550", StringComparison.Ordinal) && entry.Contains("refFace=2", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(0.0, null, null)]
    [InlineData(-5.0, null, null)]
    [InlineData(double.NaN, null, null)]
    [InlineData(10.0, 5.0, null)]
    [InlineData(10.0, null, 2)]
    [InlineData(10.0, 0.0, 2)]
    [InlineData(10.0, 5.0, 0)]
    public void SolidEdgeBackend_ValidateChamferArguments_RejectsInvalidInputs(double setback1, double? setback2, int? refFace)
    {
        Assert.ThrowsAny<ArgumentException>(() =>
            CadMcp.SolidEdge.SolidEdgeBackend.ValidateChamferArguments([1], setback1, setback2, refFace));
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
    /// Tutorial 07 (Batch 3): Front Loader Machine — docs/tutorials/07-front-loader.md
    /// Authentic ST7 Getting Started workflow: Bucket.par modeled from scratch (910x1980x650mm base,
    /// G12 unequal 2-setback chamfer 838x550mm, 30mm corner rounds, 25mm thin-wall shell, 2x2 patterned
    /// Ø25mm mounting holes on 380x200mm, symmetric cutting wear-blade with 2nd unequal chamfer 14x88mm),
    /// 4-level hierarchical Front_Loader.asm (Main_Body, 2x Wheel_Axle, 2x Piston_Rod, Arm_Skid_Plate,
    /// Cage_Seat, Bucket, Right/Left Fairings), EXPLODED configuration + 2D BOM Draft PDF.
    /// </summary>
    [Fact]
    [Trait("Category", "Live")]
    public async Task Live_Tutorial_Intermediate03_FrontLoader()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("SOLIDEDGE_LIVE_TESTS"), "1", StringComparison.Ordinal))
            return;

        string tmpDir = Path.Combine(Path.GetTempPath(), $"se_tut_07_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);
        string renderPath = ResolveRenderPath(tmpDir, "intermediate-03-front-loader.png");

        await using var backend = LiveTestBackendFactory.Create();
        await backend.ConnectAsync(launchIfNotRunning: true, visible: true);

        try
        {
            // 1. Bucket.par (Activity 1 — modeled from scratch with G12 unequal 2-setback chamfers)
            string bucketPath = Path.Combine(tmpDir, "Bucket.par");
            await backend.CreateNewPartAsync();
            Assert.True((await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(910.0, 1980.0, 650.0, Direction: ExtrudeDirection.Positive))).Success);
            double volBeforeChamfer = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;

            // Step 2: Unequal 2-setback chamfer (838mm along top face, 550mm down front face)
            var topFace = (await backend.QueryFacesAsync("Planar")).OrderByDescending(f => f.CenterMm.Z).First();
            var frontTopEdge = (await backend.QueryEdgesAsync("Line"))
                .Where(e => e.ApproxLengthMm > 1900.0 && e.MidpointMm.X > 400.0 && e.MidpointMm.Z > 600.0)
                .First();
            var unequalChamfer = await backend.ChamferEdgesAsync([frontTopEdge.Index], setbackMm: 838.0, setback2Mm: 550.0, referenceFaceIndex: topFace.Index);
            Assert.True(unequalChamfer.Success, $"Bucket unequal chamfer failed: {unequalChamfer.Message}");
            double volAfterChamfer = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
            double removedMm3 = volBeforeChamfer - volAfterChamfer;
            Assert.InRange(removedMm3, 440_000_000.0, 470_000_000.0); // exact = 0.5 * 838 * 550 * 1980 = 456,291,000 mm³

            // Step 5: 30mm rounds on back-top and back-bottom horizontal edges
            var backHorizEdges = (await backend.QueryEdgesAsync("Line"))
                .Where(e => e.ApproxLengthMm > 1900.0 && e.MidpointMm.X < -400.0)
                .Select(e => e.Index)
                .ToList();
            Assert.Equal(2, backHorizEdges.Count);
            Assert.True((await backend.FilletEdgesAsync(backHorizEdges, 30.0)).Success);

            // Step 6: 25mm thin-wall shell opening the top and angled front mouth faces
            var planarFaces = await backend.QueryFacesAsync("Planar");
            var mouthTop = planarFaces.OrderByDescending(f => f.CenterMm.Z).First();
            var mouthSlope = planarFaces
                .Where(f => f.Index != mouthTop.Index && f.CenterMm.X > -50.0 && f.CenterMm.Z > 200.0)
                .OrderByDescending(f => f.AreaSquareMm)
                .First();
            Assert.True((await backend.ShellBodyAsync(25.0, [mouthTop.Index, mouthSlope.Index])).Success);

            // Step 7 & 8: Ø25mm mounting hole on back wall + 2x2 rectangular pattern (380 x 200 mm)
            var holeRes = await backend.CreateHoleAsync(new HoleRequest(
                -190.0, 220.0, 25.0, 60.0, ThroughAll: false,
                Plane: PlaneReference.RightYZ, PlaneOffsetMm: -455.0, Direction: ExtrudeDirection.Positive));
            Assert.True(holeRes.Success);
            Assert.True((await backend.LinearPatternAsync(new LinearPatternRequest(
                [holeRes.FeatureName!], CountX: 2, CountY: 2, SpacingXMm: 380.0, SpacingYMm: 200.0,
                Plane: PlaneReference.RightYZ))).Success);

            // Step 9 & 10: Cutting wear-blade + 2nd unequal 2-setback chamfer (14 x 88 mm)
            Assert.True((await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(
                95.0, 1980.0, 25.0, CenterXMm: 500.0, CenterYMm: 0.0,
                Plane: PlaneReference.TopXY, PlaneOffsetMm: 0.0, Direction: ExtrudeDirection.Positive))).Success);
            var bladeTop = (await backend.QueryFacesAsync("Planar"))
                .Where(f => f.CenterMm.X > 460.0 && Math.Abs(f.CenterMm.Z - 25.0) < 2.0)
                .OrderByDescending(f => f.AreaSquareMm)
                .First();
            var bladeFrontEdge = (await backend.QueryEdgesAsync("Line"))
                .Where(e => e.ApproxLengthMm > 1900.0 && e.MidpointMm.X > 540.0 && Math.Abs(e.MidpointMm.Z - 25.0) < 2.0)
                .First();
            Assert.True((await backend.ChamferEdgesAsync([bladeFrontEdge.Index], setbackMm: 88.0, setback2Mm: 14.0, referenceFaceIndex: bladeTop.Index)).Success);

            Assert.Equal(0, (await backend.CheckBodyGeometryAsync()).PrimaryFaultCount);
            await backend.SetFaceStyleAsync(new FaceStyleRequest("BucketBlack", FaceStyleTarget.Body, Red: 0.14, Green: 0.15, Blue: 0.17));
            await backend.SaveDocumentAsync(bucketPath);
            await backend.CloseDocumentAsync(false);

            // 2. Main_Body.par (2466 x 1286 x 1342 mm Caterpillar Yellow loader chassis)
            string mainBodyPath = Path.Combine(tmpDir, "Main_Body.par");
            await backend.CreateNewPartAsync();
            var bodySide = new List<Point2D>
            {
                new(-100.0, 140.0), new(2365.0, 140.0), new(2365.0, 620.0),
                new(1650.0, 720.0), new(920.0, 720.0), new(820.0, 1320.0),
                new(120.0, 1340.0), new(-100.0, 1080.0)
            };
            Assert.True((await backend.ExtrudePolygonAsync(new SketchPolygonRequest(PlaneReference.FrontXZ, 0.0, bodySide), 1240.0, ExtrudeDirection.Symmetric)).Success);
            // Front & rear axle bores (X = 625, 2100, Z = 215)
            Assert.True((await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(70.0, 1300.0, CenterXMm: 625.0, CenterYMm: 215.0, Plane: PlaneReference.FrontXZ, Direction: ExtrudeDirection.Symmetric, IsCutout: true))).Success);
            Assert.True((await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(70.0, 1300.0, CenterXMm: 2100.0, CenterYMm: 215.0, Plane: PlaneReference.FrontXZ, Direction: ExtrudeDirection.Symmetric, IsCutout: true))).Success);
            await backend.SetFaceStyleAsync(new FaceStyleRequest("LoaderYellow", FaceStyleTarget.Body, Red: 0.94, Green: 0.72, Blue: 0.05));
            await backend.SaveDocumentAsync(mainBodyPath);
            await backend.CloseDocumentAsync(false);

            // 3. Axle.par (Ø65 x 1590), Rim.par (Ø435 x 370), Tire.par (Ø823.5 x 410) -> Wheel.asm -> Wheel_Axle.asm
            string axlePath = Path.Combine(tmpDir, "Axle.par");
            await backend.CreateNewPartAsync();
            Assert.True((await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(65.0, 1590.0, Plane: PlaneReference.FrontXZ, Direction: ExtrudeDirection.Symmetric))).Success);
            await backend.SetFaceStyleAsync(new FaceStyleRequest("AxleSteel", FaceStyleTarget.Body, Red: 0.42, Green: 0.45, Blue: 0.48));
            await backend.SaveDocumentAsync(axlePath);
            await backend.CloseDocumentAsync(false);

            string rimPath = Path.Combine(tmpDir, "Rim.par");
            await backend.CreateNewPartAsync();
            Assert.True((await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(435.0, 370.0, Plane: PlaneReference.FrontXZ, Direction: ExtrudeDirection.Symmetric))).Success);
            Assert.True((await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(66.0, 400.0, Plane: PlaneReference.FrontXZ, Direction: ExtrudeDirection.Symmetric, IsCutout: true))).Success);
            await backend.SetFaceStyleAsync(new FaceStyleRequest("RimYellow", FaceStyleTarget.Body, Red: 0.94, Green: 0.72, Blue: 0.05));
            await backend.SaveDocumentAsync(rimPath);
            await backend.CloseDocumentAsync(false);

            string tirePath = Path.Combine(tmpDir, "Tire.par");
            await backend.CreateNewPartAsync();
            Assert.True((await backend.ExtrudeSketchAsync(new ExtrudeSketchRequest(
                [new("Circle", 0, 0, RadiusMm: 411.7), new("Circle", 0, 0, RadiusMm: 217.5)],
                DepthMm: 410.0, Plane: PlaneReference.FrontXZ, Direction: ExtrudeDirection.Symmetric))).Success);
            Assert.True((await backend.AddChamferAllEdgesAsync(35.0)).Success);
            await backend.SetFaceStyleAsync(new FaceStyleRequest("TireRubber", FaceStyleTarget.Body, Red: 0.13, Green: 0.13, Blue: 0.14));
            await backend.SaveDocumentAsync(tirePath);
            await backend.CloseDocumentAsync(false);

            string wheelAsmPath = Path.Combine(tmpDir, "Wheel.asm");
            await backend.CreateNewAssemblyAsync();
            await backend.AddAssemblyOccurrenceAsync(rimPath, 0, 0, 0);
            await backend.AddAssemblyOccurrenceAsync(tirePath, 0, 0, 0);
            await backend.SaveDocumentAsync(wheelAsmPath);
            await backend.CloseDocumentAsync(false);

            string wheelAxleAsmPath = Path.Combine(tmpDir, "Wheel_Axle.asm");
            await backend.CreateNewAssemblyAsync();
            await backend.AddAssemblyOccurrenceAsync(axlePath, 0, 0, 0);
            await backend.AddAssemblyOccurrenceAsync(wheelAsmPath, 0, -762.5, 0);
            await backend.AddAssemblyOccurrenceAsync(wheelAsmPath, 0, 762.5, 0);
            await backend.SaveDocumentAsync(wheelAxleAsmPath);
            await backend.CloseDocumentAsync(false);

            // 4. Piston_Rod.asm (Ø80x1270 barrel + Ø40x1400 chrome rod)
            string pistonPath = Path.Combine(tmpDir, "Piston.par");
            await backend.CreateNewPartAsync();
            Assert.True((await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(80.0, 1270.0, Plane: PlaneReference.RightYZ, Direction: ExtrudeDirection.Positive))).Success);
            await backend.SetFaceStyleAsync(new FaceStyleRequest("CylinderBlack", FaceStyleTarget.Body, Red: 0.16, Green: 0.17, Blue: 0.19));
            await backend.SaveDocumentAsync(pistonPath);
            await backend.CloseDocumentAsync(false);

            string rodPath = Path.Combine(tmpDir, "Rod.par");
            await backend.CreateNewPartAsync();
            Assert.True((await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(40.0, 1400.0, Plane: PlaneReference.RightYZ, Direction: ExtrudeDirection.Positive))).Success);
            await backend.SetFaceStyleAsync(new FaceStyleRequest("RodChrome", FaceStyleTarget.Body, Red: 0.80, Green: 0.83, Blue: 0.87));
            await backend.SaveDocumentAsync(rodPath);
            await backend.CloseDocumentAsync(false);

            string pistonRodAsmPath = Path.Combine(tmpDir, "Piston_Rod.asm");
            await backend.CreateNewAssemblyAsync();
            await backend.AddAssemblyOccurrenceAsync(pistonPath, 0, 0, 0);
            await backend.AddAssemblyOccurrenceAsync(rodPath, 312.6, 0, 0);
            await backend.SaveDocumentAsync(pistonRodAsmPath);
            await backend.CloseDocumentAsync(false);

            // 5. Arm_Skid_Plate.asm (twin-boom Arm 2955x1266x772 + Skid Plate 170x1312x475)
            string armPath = Path.Combine(tmpDir, "Arm.par");
            await backend.CreateNewPartAsync();
            // Cross torque tube first so left & right mirrored booms form a single connected solid body
            Assert.True((await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(110.0, 1180.0, CenterXMm: 2250.0, CenterYMm: -360.0, Plane: PlaneReference.FrontXZ, Direction: ExtrudeDirection.Symmetric))).Success);
            var boomProfile = new List<Point2D>
            {
                new(0.0, 50.0), new(1850.0, 50.0), new(2890.0, -680.0),
                new(2750.0, -710.0), new(1760.0, -110.0), new(0.0, -110.0)
            };
            var leftBoom = await backend.ExtrudePolygonAsync(new SketchPolygonRequest(PlaneReference.FrontXZ, 550.0, boomProfile), 85.0, ExtrudeDirection.Positive);
            Assert.True(leftBoom.Success);
            Assert.True((await backend.MirrorFeaturesAsync(new MirrorFeaturesRequest([leftBoom.FeatureName!], PlaneReference.FrontXZ))).Success);
            await backend.SetFaceStyleAsync(new FaceStyleRequest("BoomYellow", FaceStyleTarget.Body, Red: 0.92, Green: 0.68, Blue: 0.04));
            await backend.SaveDocumentAsync(armPath);
            await backend.CloseDocumentAsync(false);

            string skidPlatePath = Path.Combine(tmpDir, "Skid_Plate.par");
            await backend.CreateNewPartAsync();
            Assert.True((await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(170.0, 1312.0, 475.0, CenterXMm: 85.0, Plane: PlaneReference.TopXY, Direction: ExtrudeDirection.Positive))).Success);
            await backend.SetFaceStyleAsync(new FaceStyleRequest("SkidGray", FaceStyleTarget.Body, Red: 0.28, Green: 0.30, Blue: 0.33));
            await backend.SaveDocumentAsync(skidPlatePath);
            await backend.CloseDocumentAsync(false);

            string armSkidAsmPath = Path.Combine(tmpDir, "Arm_Skid_Plate.asm");
            await backend.CreateNewAssemblyAsync();
            await backend.AddAssemblyOccurrenceAsync(armPath, 0, 0, 0);
            await backend.AddAssemblyOccurrenceAsync(skidPlatePath, 2750.0, 0, -900.0);
            await backend.SaveDocumentAsync(armSkidAsmPath);
            await backend.CloseDocumentAsync(false);

            // 6. Cage_Seat.asm (ROPS Cage 1122x900x1050 + Operator Seat 639x550x798)
            string cagePath = Path.Combine(tmpDir, "Cage.par");
            await backend.CreateNewPartAsync();
            Assert.True((await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(1122.0, 900.0, 1050.0, Direction: ExtrudeDirection.Positive))).Success);
            Assert.True((await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(920.0, 740.0, 900.0, Plane: PlaneReference.TopXY, PlaneOffsetMm: 0.0, Direction: ExtrudeDirection.Positive, IsCutout: true))).Success);
            Assert.True((await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(920.0, 720.0, 960.0, CenterXMm: 0.0, CenterYMm: 560.0, Plane: PlaneReference.FrontXZ, Direction: ExtrudeDirection.Symmetric, IsCutout: true))).Success);
            Assert.True((await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(740.0, 720.0, 1200.0, CenterXMm: 0.0, CenterYMm: 560.0, Plane: PlaneReference.RightYZ, Direction: ExtrudeDirection.Symmetric, IsCutout: true))).Success);
            await backend.SetFaceStyleAsync(new FaceStyleRequest("ROPSCharcoal", FaceStyleTarget.Body, Red: 0.18, Green: 0.20, Blue: 0.22));
            await backend.SaveDocumentAsync(cagePath);
            await backend.CloseDocumentAsync(false);

            string seatPath = Path.Combine(tmpDir, "Seat.par");
            await backend.CreateNewPartAsync();
            var seatProfile = new List<Point2D> { new(0, 0), new(500, 0), new(500, 140), new(150, 140), new(110, 790), new(-40, 770) };
            Assert.True((await backend.ExtrudePolygonAsync(new SketchPolygonRequest(PlaneReference.FrontXZ, 0.0, seatProfile), 520.0, ExtrudeDirection.Symmetric)).Success);
            await backend.SetFaceStyleAsync(new FaceStyleRequest("SeatSlate", FaceStyleTarget.Body, Red: 0.22, Green: 0.24, Blue: 0.27));
            await backend.SaveDocumentAsync(seatPath);
            await backend.CloseDocumentAsync(false);

            string cageSeatAsmPath = Path.Combine(tmpDir, "Cage_Seat.asm");
            await backend.CreateNewAssemblyAsync();
            await backend.AddAssemblyOccurrenceAsync(cagePath, 0, 0, 0);
            await backend.AddAssemblyOccurrenceAsync(seatPath, -120.0, 0, 20.0);
            await backend.SaveDocumentAsync(cageSeatAsmPath);
            await backend.CloseDocumentAsync(false);

            // 7. Right & Left Fairings (778 x 28 x 1127 mm)
            string fairingPath = Path.Combine(tmpDir, "Side_Fairing.par");
            await backend.CreateNewPartAsync();
            Assert.True((await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(778.0, 28.0, 780.0, Direction: ExtrudeDirection.Positive))).Success);
            Assert.True((await backend.AddFilletAllEdgesAsync(10.0)).Success);
            await backend.SetFaceStyleAsync(new FaceStyleRequest("FairingYellow", FaceStyleTarget.Body, Red: 0.94, Green: 0.72, Blue: 0.05));
            await backend.SaveDocumentAsync(fairingPath);
            await backend.CloseDocumentAsync(false);

            // 8. Top-Level Assembly: Front_Loader.asm (10 occurrences, EXPLODED configuration)
            string asmPath = Path.Combine(tmpDir, "Front_Loader.asm");
            await backend.CreateNewAssemblyAsync();
            await backend.AddAssemblyOccurrenceAsync(mainBodyPath, 0, 0, 0);
            await backend.AddAssemblyOccurrenceAsync(wheelAxleAsmPath, 625.0, 0, 215.0);
            await backend.AddAssemblyOccurrenceAsync(wheelAxleAsmPath, 2100.0, 0, 215.0);
            var p1 = await backend.AddAssemblyOccurrenceAsync(pistonRodAsmPath, 328.4, -592.8, 751.8);
            await backend.SetOccurrenceTransformAsync(p1.Name, 328.4, -592.8, 751.8, 0, -12, 0);
            var p2 = await backend.AddAssemblyOccurrenceAsync(pistonRodAsmPath, 328.6, 592.8, 751.3);
            await backend.SetOccurrenceTransformAsync(p2.Name, 328.6, 592.8, 751.3, 0, -12, 0);
            await backend.AddAssemblyOccurrenceAsync(armSkidAsmPath, 440.7, 0, 1192.4);
            await backend.AddAssemblyOccurrenceAsync(cageSeatAsmPath, 1380.0, 0, 720.0);
            await backend.AddAssemblyOccurrenceAsync(bucketPath, 3810.0, 0, 160.0);
            await backend.AddAssemblyOccurrenceAsync(fairingPath, 440.7, -645.0, 480.0);
            await backend.AddAssemblyOccurrenceAsync(fairingPath, 440.7, 645.0, 480.0);

            var occs = await backend.ListAssemblyOccurrencesAsync();
            Assert.Equal(10, occs.Count);

            await backend.SaveDocumentAsync(asmPath);
            await backend.SetCameraViewAsync(CameraPreset.Isometric);
            var shot = await backend.CaptureViewportAsync(renderPath, 1280, 720);
            Assert.True(shot.FileSizeBytes > 8000);

            // Step 6: Automatic Explode & save EXPLODED configuration
            var explodeRes = await backend.AutoExplodeAssemblyAsync(spreadDistanceMm: 220.0);
            Assert.True(explodeRes.Success, $"AutoExplode failed: {explodeRes.Message}");
            var cfgRes = await backend.ManageAssemblyConfigurationAsync(AssemblyConfigAction.Add, "EXPLODED");
            Assert.Contains("EXPLODED", cfgRes.Configurations, StringComparer.OrdinalIgnoreCase);
            await backend.CloseDocumentAsync(saveChanges: false, forceDiscard: true);

            // Step 7: 2D Production Drawing (.dft -> .pdf) with Parts List (BOM) & Auto-Balloons
            await backend.CreateNewDraftAsync();
            var viewRes = await backend.AddDrawingViewsAsync(new DrawingViewsRequest(
                asmPath, Scale: 0.04, IncludeIsometric: true, ShadedWithEdges: true));
            Assert.True(viewRes.Success);
            var plRes = await backend.AddPartsListAsync(viewIndex: 1, autoBalloon: true);
            Assert.True(plRes.RowCount >= 6, $"Expected >= 6 BOM rows for Front Loader, got {plRes.RowCount}");
            var pdfRes = await backend.ExportDrawingPdfAsync(Path.Combine(tmpDir, "Front_Loader_BOM.pdf"));
            Assert.True(pdfRes.FileSizeBytes > 8000);
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
            LiveTestCleanup.DeleteDirectoryBestEffort(tmpDir);
        }
    }

    /// <summary>
    /// Tutorial 08 (Batch 3): Rocket &amp; Sheet-Metal Cradle — docs/tutorials/08-rocket.md
    /// Authentic 5-component CAAP Rocket tutorial: Rocket-1001-Body-A (Ø30x100, M20 &amp; M12 tapped holes,
    /// revolved Ø17 internal relief, 0.5x45° chamfers, White ABS), Rocket-1002-Head-A (revolved Ø40x40 20° cone,
    /// 2x45° chamfer, Blue ABS), Rocket-1003-Tail-A (revolved 83mm thruster, M20 stud, internal 20° cone),
    /// Rocket-1004-Front Piece-A (revolved 66mm nose spike, M10 stud), Rocket-2001-Base-A.psm (1mm Steel
    /// Z-bent contour flange, Ø55 &amp; Ø44 cutouts, flat pattern DXF), coaxial/planar Assembly + Draft BOM PDF.
    /// </summary>
    [Fact]
    [Trait("Category", "Live")]
    public async Task Live_Tutorial_Intermediate04_Rocket()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("SOLIDEDGE_LIVE_TESTS"), "1", StringComparison.Ordinal))
            return;

        string tmpDir = Path.Combine(Path.GetTempPath(), $"se_tut_08_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);
        string renderPath = ResolveRenderPath(tmpDir, "intermediate-04-rocket.png");

        await using var backend = LiveTestBackendFactory.Create();
        await backend.ConnectAsync(launchIfNotRunning: true, visible: true);

        try
        {
            // 1. Rocket-1001-Body-A.par (Ø30 x 100mm, M20x30 bottom tap, M12x19.5 top tap, internal Ø17 revolved relief, 0.5mm chamfers)
            string bodyPath = Path.Combine(tmpDir, "Rocket-1001-Body-A.par");
            await backend.CreateNewPartAsync();
            Assert.True((await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(30.0, 100.0, Plane: PlaneReference.TopXY, Direction: ExtrudeDirection.Positive))).Success);
            // Bottom M20x30 tapped hole (at Z=0 going +Z) and Top M12x19.5 tapped hole (at Z=100 going -Z)
            Assert.True((await backend.CreateHoleAsync(new HoleRequest(0.0, 0.0, 17.5, 30.0, ThroughAll: false, Plane: PlaneReference.TopXY, PlaneOffsetMm: 0.0, Direction: ExtrudeDirection.Positive, ThreadDesignation: "M20"))).Success);
            Assert.True((await backend.CreateHoleAsync(new HoleRequest(0.0, 0.0, 10.2, 19.5, ThroughAll: false, Plane: PlaneReference.TopXY, PlaneOffsetMm: 100.0, Direction: ExtrudeDirection.Negative, ThreadDesignation: "M12"))).Success);
            // Internal revolved relief chamber: Ø17mm from Z=30 to Z=78.5, tapering 30° over 2mm to Ø10.2 at Z=80.5
            var reliefPts = new List<Point2D>
            {
                new(0.0, 29.0), new(8.5, 29.0), new(8.5, 78.5), new(5.1, 80.5), new(0.0, 80.5)
            };
            Assert.True((await backend.RevolveProfileAsync(new RevolveProfileRequest(reliefPts, new Point2D(0, 0), new Point2D(0, 100), 360.0, PlaneReference.FrontXZ, IsCutout: true))).Success);
            // 0.5 x 45° outer end chamfers
            var outerEndCircles = (await backend.QueryEdgesAsync("Circle"))
                .Where(e => e.ApproxLengthMm > 90.0 && e.ApproxLengthMm < 98.0) // π*30 = 94.25mm
                .Select(e => e.Index)
                .ToList();
            Assert.Equal(2, outerEndCircles.Count);
            Assert.True((await backend.ChamferEdgesAsync(outerEndCircles, 0.5)).Success);
            Assert.Equal(0, (await backend.CheckBodyGeometryAsync()).PrimaryFaultCount);
            await backend.SetFaceStyleAsync(new FaceStyleRequest("RocketWhite", FaceStyleTarget.Body, Red: 0.95, Green: 0.96, Blue: 0.98));
            Assert.True((await backend.SetPropertyAsync("Title", "Body", "SummaryInformation")).Success);
            Assert.True((await backend.SetPropertyAsync("Document Number", "1001", "ProjectInformation")).Success);
            Assert.True((await backend.SetPropertyAsync("Revision", "A", "ProjectInformation")).Success);
            Assert.True((await backend.SetPropertyAsync("Project Name", "Rocket", "ProjectInformation")).Success);
            await backend.SaveDocumentAsync(bodyPath);
            await backend.CloseDocumentAsync(false);

            // 2. Rocket-1002-Head-A.par (revolved Ø40x40mm conical nose collar, 20° taper, Ø30x8 counterbore, Ø10.1 bore, 2x45° rear chamfer, Blue clear)
            string headPath = Path.Combine(tmpDir, "Rocket-1002-Head-A.par");
            await backend.CreateNewPartAsync();
            var headPts = new List<Point2D>
            {
                new(15.0, 0.0), new(20.0, 0.0), new(20.0, 5.0),
                new(7.26, 40.0), new(5.05, 40.0), new(5.05, 8.0), new(15.0, 8.0)
            };
            Assert.True((await backend.RevolveProfileAsync(new RevolveProfileRequest(headPts, new Point2D(0, 0), new Point2D(0, 40), 360.0, PlaneReference.FrontXZ))).Success);
            var headRearOuter = (await backend.QueryEdgesAsync("Circle"))
                .Where(e => e.ApproxLengthMm > 120.0 && e.MidpointMm.Z < 1.0) // π*40 = 125.66mm
                .Select(e => e.Index)
                .ToList();
            Assert.NotEmpty(headRearOuter);
            Assert.True((await backend.ChamferEdgesAsync(headRearOuter, 2.0)).Success);
            await backend.SetFaceStyleAsync(new FaceStyleRequest("RocketBlue", FaceStyleTarget.Body, Red: 0.12, Green: 0.36, Blue: 0.82));
            await backend.SetPropertyAsync("Title", "Head", "SummaryInformation");
            await backend.SetPropertyAsync("Document Number", "1002", "ProjectInformation");
            await backend.SaveDocumentAsync(headPath);
            await backend.CloseDocumentAsync(false);

            // 3. Rocket-1003-Tail-A.par (revolved 83mm thruster: Ø44x10 base, Ø54x10 collar, 20° cone to Ø30 at Z=46, Ø17 neck, Ø20x29.5 M20 stud, internal cone + Ø10.1 bore)
            string tailPath = Path.Combine(tmpDir, "Rocket-1003-Tail-A.par");
            await backend.CreateNewPartAsync();
            var tailPts = new List<Point2D>
            {
                new(14.15, 0.0), new(22.0, 0.0), new(22.0, 10.0),
                new(27.0, 10.0), new(27.0, 20.0), new(15.0, 46.0),
                new(8.5, 46.0), new(8.5, 53.5), new(10.0, 53.5),
                new(10.0, 83.0), new(5.05, 83.0), new(5.05, 25.0)
            };
            Assert.True((await backend.RevolveProfileAsync(new RevolveProfileRequest(tailPts, new Point2D(0, 0), new Point2D(0, 83), 360.0, PlaneReference.FrontXZ))).Success);
            await backend.SetFaceStyleAsync(new FaceStyleRequest("RocketRed", FaceStyleTarget.Body, Red: 0.84, Green: 0.16, Blue: 0.14));
            await backend.SetPropertyAsync("Title", "Tail", "SummaryInformation");
            await backend.SetPropertyAsync("Document Number", "1003", "ProjectInformation");
            await backend.SaveDocumentAsync(tailPath);
            await backend.CloseDocumentAsync(false);

            // 4. Rocket-1004-Front Piece-A.par (revolved 66mm nose spike: Ø10x19 stud, Ø9.8 shaft, 20° cone from Ø14.5 to rounded tip)
            string frontPiecePath = Path.Combine(tmpDir, "Rocket-1004-Front Piece-A.par");
            await backend.CreateNewPartAsync();
            var frontPts = new List<Point2D>
            {
                new(0.0, 0.0), new(5.0, 0.0), new(5.0, 19.0),
                new(4.9, 19.0), new(4.9, 46.0), new(7.25, 46.0),
                new(1.5, 64.5), new(0.0, 66.0)
            };
            Assert.True((await backend.RevolveProfileAsync(new RevolveProfileRequest(frontPts, new Point2D(0, 0), new Point2D(0, 66), 360.0, PlaneReference.FrontXZ))).Success);
            await backend.SetFaceStyleAsync(new FaceStyleRequest("NoseSilver", FaceStyleTarget.Body, Red: 0.78, Green: 0.82, Blue: 0.88));
            await backend.SetPropertyAsync("Title", "Front Piece", "SummaryInformation");
            await backend.SetPropertyAsync("Document Number", "1004", "ProjectInformation");
            await backend.SaveDocumentAsync(frontPiecePath);
            await backend.CloseDocumentAsync(false);

            // 5. Rocket-2001-Base-A.psm (1.0mm Steel Z-bent contour flange: 100mm wide, 90mm tall, Ø55 upper clearance & Ø44 bottom tail seat + flat pattern DXF)
            string basePath = Path.Combine(tmpDir, "Rocket-2001-Base-A.psm");
            await backend.CreateNewSheetMetalAsync(thicknessMm: 1.0, bendRadiusMm: 1.5, kFactor: 0.33);
            var baseFlange = await backend.AddContourFlangeAsync(new ContourFlangeRequest(
                [new Point2D(50, 0), new Point2D(-40, 0), new Point2D(40, 90), new Point2D(-50, 90)],
                WidthMm: 100.0, BendRadiusMm: 1.5, Plane: PlaneReference.FrontXZ, Symmetric: true));
            Assert.True(baseFlange.Success, $"Rocket Base Z-contour flange failed: {baseFlange.Message}");
            // Ø55mm clearance hole through top flange & diagonal web, Ø44mm tail-seat hole through bottom flange
            Assert.True((await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(55.0, 80.0, CenterXMm: 0.0, CenterYMm: 0.0, Plane: PlaneReference.TopXY, PlaneOffsetMm: 15.0, Direction: ExtrudeDirection.Positive, IsCutout: true))).Success);
            Assert.True((await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(44.0, 20.0, CenterXMm: 0.0, CenterYMm: 0.0, Plane: PlaneReference.TopXY, PlaneOffsetMm: -5.0, Direction: ExtrudeDirection.Positive, IsCutout: true))).Success);
            await backend.SetFaceStyleAsync(new FaceStyleRequest("BaseSteel", FaceStyleTarget.Body, Red: 0.56, Green: 0.60, Blue: 0.65));
            await backend.SetPropertyAsync("Title", "Base", "SummaryInformation");
            await backend.SetPropertyAsync("Document Number", "2001", "ProjectInformation");
            await backend.SaveDocumentAsync(basePath);
            var dxf = await backend.ExportFlatPatternDxfAsync(Path.Combine(tmpDir, "Rocket-2001-Base-A_Flat.dxf"));
            Assert.True(dxf.FileSizeBytes > 500);
            await backend.CloseDocumentAsync(false);

            // 6. Rocket-3001-Assembly-A.asm (5 components coaxially & planarly mated upright in the Z-bent cradle)
            string asmPath = Path.Combine(tmpDir, "Rocket-3001-Assembly-A.asm");
            await backend.CreateNewAssemblyAsync();
            var baseOcc = await backend.AddAssemblyOccurrenceAsync(basePath, 0, 0, 0);
            var tailOcc = await backend.AddAssemblyOccurrenceAsync(tailPath, 0, 0, 0);
            var bodyOcc = await backend.AddAssemblyOccurrenceAsync(bodyPath, 0, 0, 53.5);
            var headOcc = await backend.AddAssemblyOccurrenceAsync(headPath, 0, 0, 145.5);
            var frontOcc = await backend.AddAssemblyOccurrenceAsync(frontPiecePath, 0, 0, 139.5);

            // Verify coaxial alignment between Tail and Body via AddAxialMateAsync
            Assert.True((await backend.SetOccurrenceGroundedAsync(bodyOcc.Name, false)).Success);
            var tailCyl = (await backend.QueryOccurrenceFacesAsync(tailOcc.Name, "Cylindrical")).First();
            var bodyCyl = (await backend.QueryOccurrenceFacesAsync(bodyOcc.Name, "Cylindrical")).First();
            Assert.True((await backend.AddAxialMateAsync(new AxialMateRequest(tailOcc.Name, bodyOcc.Name, tailCyl.Index, bodyCyl.Index, FixedRotate: true))).Success);

            var occs = await backend.ListAssemblyOccurrencesAsync();
            Assert.Equal(5, occs.Count);

            await backend.SaveDocumentAsync(asmPath);
            await backend.SetCameraViewAsync(CameraPreset.Isometric);
            var shot = await backend.CaptureViewportAsync(renderPath, 1280, 720);
            Assert.True(shot.FileSizeBytes > 8000);
            await backend.CloseDocumentAsync(saveChanges: false, forceDiscard: true);

            // 7. Rocket-3001-Assembly-A.dft -> PDF with Parts List (BOM) & Auto-Balloons
            await backend.CreateNewDraftAsync();
            var dv = await backend.AddDrawingViewsAsync(new DrawingViewsRequest(asmPath, Scale: 0.5, IncludeIsometric: true, ShadedWithEdges: true));
            Assert.True(dv.Success);
            var bom = await backend.AddPartsListAsync(viewIndex: 1, autoBalloon: true);
            Assert.True(bom.RowCount >= 5, $"Expected >= 5 BOM rows for Rocket Assembly, got {bom.RowCount}");
            var pdf = await backend.ExportDrawingPdfAsync(Path.Combine(tmpDir, "Rocket-3001-Assembly-A.pdf"));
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
    /// Tutorial 09 (Batch 3): FIRST KitBot Chassis Assembly (AndyMark AM14U4) — docs/tutorials/09-first-kitbot-chassis.md
    /// Authentic 6-wheel belt-driven tank drive: Aluminum 1060 flanged End Plates (685.8mm), Outside Plates (812.8mm),
    /// Inside Plates (812.8mm), hex Churro standoffs (3.375" &amp; 18.250"), 2x Dual-CIM ToughBox Mini housings with
    /// phase-clocked 18T:54T (1:3) involute spur gear train mated via AddGearMateAsync &amp; verified 0-interference
    /// 4-step KinematicSweepAsync, 6x 6-inch HTD pulley wheels (Outside + dual-pulley Inside), and 4x 800-5M-15 timing belts.
    /// </summary>
    [Fact]
    [Trait("Category", "Live")]
    public async Task Live_Tutorial_Intermediate06_KitBotChassis()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("SOLIDEDGE_LIVE_TESTS"), "1", StringComparison.Ordinal))
            return;

        string tmpDir = Path.Combine(Path.GetTempPath(), $"se_tut_09_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);
        string renderPath = ResolveRenderPath(tmpDir, "intermediate-06-kitbot-chassis.png");

        await using var backend = LiveTestBackendFactory.Create();
        await backend.ConnectAsync(launchIfNotRunning: true, visible: true);

        try
        {
            // 1. Frame Plates: am-3920 End Plate Long (685.8 x 54 x 84.6), am-3921 Outside Plate (812.8 x 22.2 x 77.7), am-3922 Inside Plate (812.8 x 38.1 x 116.3)
            string endPlatePath = Path.Combine(tmpDir, "End_Plate_Long.psm");
            await backend.CreateNewSheetMetalAsync(thicknessMm: 3.18, bendRadiusMm: 3.18, kFactor: 0.33);
            Assert.True((await backend.AddContourFlangeAsync(new ContourFlangeRequest(
                [new Point2D(0, 0), new Point2D(50.8, 0), new Point2D(50.8, 84.6), new Point2D(0, 84.6)],
                WidthMm: 685.8, BendRadiusMm: 3.18, Plane: PlaneReference.FrontXZ, Symmetric: true))).Success);
            await backend.SetFaceStyleAsync(new FaceStyleRequest("Alum1060", FaceStyleTarget.Body, Red: 0.78, Green: 0.81, Blue: 0.84));
            await backend.SaveDocumentAsync(endPlatePath);
            await backend.CloseDocumentAsync(false);

            string outsidePlatePath = Path.Combine(tmpDir, "Outside_Plate.par");
            await backend.CreateNewPartAsync();
            Assert.True((await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(812.8, 22.2, 77.7, Direction: ExtrudeDirection.Positive))).Success);
            Assert.True((await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(812.8, 19.0, 71.3, CenterXMm: 0, CenterYMm: -1.6, Plane: PlaneReference.TopXY, PlaneOffsetMm: 3.2, Direction: ExtrudeDirection.Positive, IsCutout: true))).Success);
            await backend.SetFaceStyleAsync(new FaceStyleRequest("OutsideAlum", FaceStyleTarget.Body, Red: 0.75, Green: 0.78, Blue: 0.82));
            await backend.SaveDocumentAsync(outsidePlatePath);
            await backend.CloseDocumentAsync(false);

            string insidePlatePath = Path.Combine(tmpDir, "Inside_Plate.par");
            await backend.CreateNewPartAsync();
            Assert.True((await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(812.8, 28.0, 116.3, Direction: ExtrudeDirection.Positive))).Success);
            Assert.True((await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(812.8, 24.8, 109.9, CenterXMm: 0, CenterYMm: 1.6, Plane: PlaneReference.TopXY, PlaneOffsetMm: 3.2, Direction: ExtrudeDirection.Positive, IsCutout: true))).Success);
            await backend.SetFaceStyleAsync(new FaceStyleRequest("InsideAlum", FaceStyleTarget.Body, Red: 0.72, Green: 0.76, Blue: 0.80));
            await backend.SaveDocumentAsync(insidePlatePath);
            await backend.CloseDocumentAsync(false);

            // 2. Hex Churro Standoffs (12.7mm hex x 85.7mm & 463.6mm)
            string churroShortPath = Path.Combine(tmpDir, "Churro_3375.par");
            await backend.CreateNewPartAsync();
            var hexPts = Enumerable.Range(0, 6).Select(i =>
            {
                double a = i * Math.PI / 3.0;
                return new Point2D(7.33 * Math.Cos(a), 7.33 * Math.Sin(a));
            }).ToList();
            Assert.True((await backend.ExtrudePolygonAsync(new SketchPolygonRequest(PlaneReference.FrontXZ, 0.0, hexPts), 70.0, ExtrudeDirection.Symmetric)).Success);
            await backend.SetFaceStyleAsync(new FaceStyleRequest("ChurroAlum", FaceStyleTarget.Body, Red: 0.68, Green: 0.71, Blue: 0.75));
            await backend.SaveDocumentAsync(churroShortPath);
            await backend.CloseDocumentAsync(false);

            string churroLongPath = Path.Combine(tmpDir, "Churro_18250.par");
            await backend.CreateNewPartAsync();
            Assert.True((await backend.ExtrudePolygonAsync(new SketchPolygonRequest(PlaneReference.FrontXZ, 0.0, hexPts), 440.0, ExtrudeDirection.Symmetric)).Success);
            await backend.SetFaceStyleAsync(new FaceStyleRequest("ChurroLongAlum", FaceStyleTarget.Body, Red: 0.68, Green: 0.71, Blue: 0.75));
            await backend.SaveDocumentAsync(churroLongPath);
            await backend.CloseDocumentAsync(false);

            // 3. Dual-CIM ToughBox Mini Gearbox (TM_Housing 139.9x118.4x41.5, 2x CIM Ø64x154.9, 18T:54T 1:3 meshing gear train)
            string housingPath = Path.Combine(tmpDir, "TM_Housing.par");
            await backend.CreateNewPartAsync();
            Assert.True((await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(139.9, 40.0, 118.4, Direction: ExtrudeDirection.Positive))).Success);
            Assert.True((await backend.AddFilletAllEdgesAsync(4.0)).Success);
            await backend.SetFaceStyleAsync(new FaceStyleRequest("ToughBoxGray", FaceStyleTarget.Body, Red: 0.34, Green: 0.37, Blue: 0.41));
            await backend.SaveDocumentAsync(housingPath);
            await backend.CloseDocumentAsync(false);

            string cimPath = Path.Combine(tmpDir, "CIM_Motor.par");
            await backend.CreateNewPartAsync();
            Assert.True((await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(64.0, 130.0, Plane: PlaneReference.FrontXZ, Direction: ExtrudeDirection.Symmetric))).Success);
            await backend.SetFaceStyleAsync(new FaceStyleRequest("CIMBlack", FaceStyleTarget.Body, Red: 0.14, Green: 0.15, Blue: 0.17));
            await backend.SaveDocumentAsync(cimPath);
            await backend.CloseDocumentAsync(false);

            // Meshing 1:3 Spur Gear Stage (ISO m=1.5, 18T Pinion + 54T Output Gear, center distance = 54.0mm, half-tooth clocked, 0.10mm backlash)
            string g18Path = Path.Combine(tmpDir, "Gear_18T.par");
            await backend.CreateNewPartAsync();
            Assert.True((await backend.CreateGearFeatureAsync(new GearFeatureRequest("ISO", 18, 1.5, 12.7, BacklashMm: 0.10, BoreDiameterMm: 9.5, Plane: PlaneReference.TopXY))).Success);
            await backend.SetFaceStyleAsync(new FaceStyleRequest("PinionSteel", FaceStyleTarget.Body, Red: 0.74, Green: 0.77, Blue: 0.81));
            await backend.SaveDocumentAsync(g18Path);
            await backend.CloseDocumentAsync(false);

            string g54Path = Path.Combine(tmpDir, "Gear_54T.par");
            await backend.CreateNewPartAsync();
            Assert.True((await backend.CreateGearFeatureAsync(new GearFeatureRequest("ISO", 54, 1.5, 10.2, BacklashMm: 0.10, BoreDiameterMm: 12.7, Plane: PlaneReference.TopXY, RotationOffsetDeg: 180.0 / 54.0))).Success);
            await backend.SetFaceStyleAsync(new FaceStyleRequest("GearBronze", FaceStyleTarget.Body, Red: 0.80, Green: 0.54, Blue: 0.20));
            await backend.SaveDocumentAsync(g54Path);
            await backend.CloseDocumentAsync(false);

            string shaftPath = Path.Combine(tmpDir, "GearboxShaft.par");
            await backend.CreateNewPartAsync();
            Assert.True((await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(8.6, 22.0, Direction: ExtrudeDirection.Positive))).Success);
            await backend.SetFaceStyleAsync(new FaceStyleRequest("ShaftSteel", FaceStyleTarget.Body, Red: 0.56, Green: 0.59, Blue: 0.64));
            await backend.SaveDocumentAsync(shaftPath);
            await backend.CloseDocumentAsync(false);

            // 4. 6-inch Drive Wheel (Ø152.4x25.4 tread + Ø132.1x25.4 hub), 42T HTD Pulley (Ø74.2x12), and 800-5M-15 Belt (368.2x12x85, clear of Ø74.2 pulleys)
            string wheelPath = Path.Combine(tmpDir, "Wheel_6in.par");
            await backend.CreateNewPartAsync();
            Assert.True((await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(152.4, 25.4, Plane: PlaneReference.FrontXZ, Direction: ExtrudeDirection.Symmetric))).Success);
            var hubRes = await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(132.1, 27.0, Plane: PlaneReference.FrontXZ, Direction: ExtrudeDirection.Symmetric));
            Assert.True(hubRes.Success);
            await backend.SetFaceStyleAsync(new FaceStyleRequest("WheelTread", FaceStyleTarget.Body, Red: 0.14, Green: 0.14, Blue: 0.16));
            await backend.SetFaceStyleAsync(new FaceStyleRequest("AMGreenHub", FaceStyleTarget.Feature, FeatureName: hubRes.FeatureName, Red: 0.14, Green: 0.62, Blue: 0.28));
            await backend.SaveDocumentAsync(wheelPath);
            await backend.CloseDocumentAsync(false);

            string pulleyPath = Path.Combine(tmpDir, "HTD_Pulley_42T.par");
            await backend.CreateNewPartAsync();
            Assert.True((await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(74.2, 12.0, Plane: PlaneReference.FrontXZ, Direction: ExtrudeDirection.Symmetric))).Success);
            await backend.SetFaceStyleAsync(new FaceStyleRequest("PulleyBlue", FaceStyleTarget.Body, Red: 0.15, Green: 0.38, Blue: 0.78));
            await backend.SaveDocumentAsync(pulleyPath);
            await backend.CloseDocumentAsync(false);

            string beltPath = Path.Combine(tmpDir, "Belt_800_5M_15.par");
            await backend.CreateNewPartAsync();
            Assert.True((await backend.ExtrudeSlotAsync(new ExtrudeSlotRequest(new Point2D(0, 0), new Point2D(295.0, 0), 85.0, 12.0, Plane: PlaneReference.FrontXZ, Direction: ExtrudeDirection.Symmetric, IsCutout: false))).Success);
            Assert.True((await backend.ExtrudeSlotAsync(new ExtrudeSlotRequest(new Point2D(0, 0), new Point2D(295.0, 0), 75.4, 16.0, Plane: PlaneReference.FrontXZ, Direction: ExtrudeDirection.Symmetric, IsCutout: true))).Success);
            await backend.SetFaceStyleAsync(new FaceStyleRequest("HTDBeltBlack", FaceStyleTarget.Body, Red: 0.10, Green: 0.10, Blue: 0.11));
            await backend.SaveDocumentAsync(beltPath);
            await backend.CloseDocumentAsync(false);

            // 5. Full Mirrored 6-Wheel AM14U4 KitBot Chassis Assembly + Solver-Driven 1:3 Gearbox Kinematic Sweep
            string asmPath = Path.Combine(tmpDir, "KitBot_Chassis.asm");
            await backend.CreateNewAssemblyAsync();

            // Front & Rear End Plates (X = ±412mm, clean clearance outside ±406.4mm side rails)
            var frontEnd = await backend.AddAssemblyOccurrenceAsync(endPlatePath, 412.0, 0, 0);
            var rearEnd = await backend.AddAssemblyOccurrenceAsync(endPlatePath, -412.0, 0, 0);
            await backend.SetOccurrenceTransformAsync(rearEnd.Name, -412.0, 0, 0, 0, 0, 180.0);

            // Left & Right Outside Plates (Y = ±334mm) and Inside Plates (Y = ±236mm)
            await backend.AddAssemblyOccurrenceAsync(outsidePlatePath, 0, 334.0, 0);
            await backend.AddAssemblyOccurrenceAsync(outsidePlatePath, 0, -334.0, 0);
            await backend.AddAssemblyOccurrenceAsync(insidePlatePath, 0, 236.0, 0);
            await backend.AddAssemblyOccurrenceAsync(insidePlatePath, 0, -236.0, 0);

            // Cross-churros & rail standoffs (clear of Inside/Outside Plates)
            await backend.AddAssemblyOccurrenceAsync(churroLongPath, -140.0, 0, 40.0);
            await backend.AddAssemblyOccurrenceAsync(churroLongPath, 140.0, 0, 40.0);
            foreach (double side in new[] { -1.0, 1.0 })
            {
                await backend.AddAssemblyOccurrenceAsync(churroShortPath, -390.0, side * 285.0, 40.0);
                await backend.AddAssemblyOccurrenceAsync(churroShortPath, 390.0, side * 285.0, 40.0);

                // Dual-CIM ToughBox Mini Gearbox mounted inside Inside Plate
                await backend.AddAssemblyOccurrenceAsync(housingPath, 0, side * 195.0, 10.0);
                await backend.AddAssemblyOccurrenceAsync(cimPath, -36.0, side * 105.0, 68.0);
                await backend.AddAssemblyOccurrenceAsync(cimPath, 36.0, side * 105.0, 68.0);

                // 3 Wheels per side (Front X=+295, Center X=0, Rear X=-295) + HTD Pulleys + 2x 800-5M-15 Timing Belts
                foreach (double wx in new[] { -295.0, 0.0, 295.0 })
                {
                    await backend.AddAssemblyOccurrenceAsync(wheelPath, wx, side * 285.0, 38.0);
                    await backend.AddAssemblyOccurrenceAsync(pulleyPath, wx, side * 264.0, 38.0);
                }
                await backend.AddAssemblyOccurrenceAsync(pulleyPath, 0.0, side * 306.0, 38.0);
                await backend.AddAssemblyOccurrenceAsync(beltPath, -295.0, side * 264.0, 38.0);
                await backend.AddAssemblyOccurrenceAsync(beltPath, 0.0, side * 306.0, 38.0);
            }

            // Live-meshing 18T:54T (1:3) ToughBox Spur Gear Stage mounted above center cross-bay for unobstructed verification
            var shaft1 = await backend.AddAssemblyOccurrenceAsync(shaftPath, -27.0, 0, 110.0);
            var shaft2 = await backend.AddAssemblyOccurrenceAsync(shaftPath, 27.0, 0, 110.0);
            var g18 = await backend.AddAssemblyOccurrenceAsync(g18Path, -27.0, 0, 114.0);
            var g54 = await backend.AddAssemblyOccurrenceAsync(g54Path, 27.0, 0, 114.0);

            var preCheck = await backend.CheckInterferenceAsync([g18.Name], [g54.Name], InterferenceComparisonMode.Set1VsSet2);
            Assert.Equal(0, preCheck.InterferenceCount);

            Assert.True((await backend.AddAxialMateAsync(new AxialMateRequest(shaft1.Name, g18.Name, 0, 0, false, UngroundSecond: true, FixedRotate: false))).Success);
            Assert.True((await backend.AddAxialMateAsync(new AxialMateRequest(shaft2.Name, g54.Name, 0, 0, false, UngroundSecond: true, FixedRotate: false))).Success);
            Assert.True((await backend.AddGearMateAsync(new GearMateRequest(g18.Name, g54.Name, Ratio1: 18.0, Ratio2: 54.0, Flip: true, UnlockAxialRotation: true))).Success);

            await backend.SaveDocumentAsync(asmPath);

            var before18 = await backend.GetOccurrenceTransformAsync(g18.Name);
            var before54 = await backend.GetOccurrenceTransformAsync(g54.Name);

            // Drive 18T pinion 36° in 4 steps -> verify 1:3 counter-rotation (12° on 54T) & ZERO interference
            var sweep = await backend.KinematicSweepAsync(new KinematicSweepRequest(
                g18.Name, DragComponentMode.Rotation, TotalAmount: 36.0, Steps: 4,
                DirectionX: 0, DirectionY: 0, DirectionZ: 1,
                TrackedOccurrences: [g18.Name, g54.Name],
                DetectInterference: true, StopOnCollision: false));
            Assert.Equal(4, sweep.CompletedSteps);
            Assert.False(sweep.AnyInterferenceDetected,
                $"Expected zero interference across the ToughBox 1:3 gear sweep. Steps with interference: {string.Join("; ", sweep.Steps.Where(s => s.InterferenceCount > 0).Select(s => $"step {s.StepIndex}: {s.InterferenceCount}"))}");

            var after18 = await backend.GetOccurrenceTransformAsync(g18.Name);
            var after54 = await backend.GetOccurrenceTransformAsync(g54.Name);
            double d18 = after18.RotZDeg - before18.RotZDeg;
            double d54 = after54.RotZDeg - before54.RotZDeg;
            Assert.InRange(Math.Abs(d18), 32.0, 40.0);
            Assert.InRange(Math.Abs(d54), 10.0, 14.0);
            Assert.True(d18 * d54 < 0, $"Expected counter-rotation between 18T and 54T gears (d18={d18:F2}°, d54={d54:F2}°).");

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
    /// Authentic Tutorial 10: Introduction to Wiring your FIRST Robot (Team 3339 BumbleB, docs/tutorials/10-first-robot-wiring.md)
    /// Models the BumbleB electrical deck, PDP, Motor Controllers (MC-9, MC-10), Connector Stack,
    /// Arm/Elevator/Drive Motors, and 5mm Zip-Tie routing clips; routes 12-AWG color-coded physical
    /// conductors (White/Green MC wires + Red/Black motor wires through trunk bundle) with G13 custom
    /// names &amp; +500.0 mm vertical-lift added cut length on Arm Motor wires, verifies the harness cut-list
    /// report, creates Wiring / Left Side Wiring assembly configurations, and renders 1280x720.
    /// </summary>
    [Fact]
    [Trait("Category", "Live")]
    public async Task Live_Tutorial_Intermediate07_FirstRobotWiring()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("SOLIDEDGE_LIVE_TESTS"), "1", StringComparison.Ordinal))
            return;

        string tmpDir = Path.Combine(Path.GetTempPath(), $"se_tut_i07_{Guid.NewGuid():N}");
        await using var backend = LiveTestBackendFactory.Create();

        try
        {
            Directory.CreateDirectory(tmpDir);
            string renderPath = ResolveRenderPath(tmpDir, "intermediate-07-robot-wiring.png");
            await backend.ConnectAsync(launchIfNotRunning: true, visible: true);

            // Part 1: Polycarbonate Control Board Deck (260 x 180 x 5 mm with mounting slots)
            string deckPath = Path.Combine(tmpDir, "Control_Board_Deck.par");
            await backend.CreateNewPartAsync();
            Assert.True((await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(260.0, 180.0, 5.0, Direction: ExtrudeDirection.Negative))).Success);
            Assert.True((await backend.ExtrudeSlotAsync(new ExtrudeSlotRequest(
                new Point2D(-20, -68), new Point2D(20, -68), SlotWidthMm: 8.0, DepthMm: 8.0,
                Plane: PlaneReference.TopXY, PlaneOffsetMm: 1.0, Direction: ExtrudeDirection.Negative, IsCutout: true))).Success);
            Assert.True((await backend.AddChamferAllEdgesAsync(1.2)).Success);
            await backend.SetMaterialAsync("Aluminum, 6061-T6");
            await backend.SetFaceStyleAsync(new FaceStyleRequest("BumbleB_Deck_Slate", FaceStyleTarget.Body, Red: 0.24, Green: 0.27, Blue: 0.32));
            Assert.True((await backend.SaveDocumentAsync(deckPath)).Success);
            await backend.CloseDocumentAsync(false);

            // Part 2: Power Distribution Panel (PDP) with main busbar lugs
            string pdpPath = Path.Combine(tmpDir, "PDP.par");
            await backend.CreateNewPartAsync();
            Assert.True((await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(80.0, 56.0, 22.0, Direction: ExtrudeDirection.Positive))).Success);
            Assert.True((await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(8.0, 6.0, CenterXMm: 26, CenterYMm: -14, Plane: PlaneReference.TopXY, PlaneOffsetMm: 22.0, Direction: ExtrudeDirection.Positive))).Success);
            Assert.True((await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(8.0, 6.0, CenterXMm: 26, CenterYMm: 14, Plane: PlaneReference.TopXY, PlaneOffsetMm: 22.0, Direction: ExtrudeDirection.Positive))).Success);
            await backend.SetFaceStyleAsync(new FaceStyleRequest("BumbleB_PDP_Charcoal", FaceStyleTarget.Body, Red: 0.18, Green: 0.20, Blue: 0.23));
            Assert.True((await backend.SaveDocumentAsync(pdpPath)).Success);
            await backend.CloseDocumentAsync(false);

            // Part 3: Motor Controller (MC-9 / MC-10 Talon/Victor style with dual terminal posts)
            string mcPath = Path.Combine(tmpDir, "Motor_Controller.par");
            await backend.CreateNewPartAsync();
            Assert.True((await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(42.0, 26.0, 14.0, Direction: ExtrudeDirection.Positive))).Success);
            Assert.True((await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(4.5, 4.0, CenterXMm: 14, CenterYMm: -6, Plane: PlaneReference.TopXY, PlaneOffsetMm: 14.0, Direction: ExtrudeDirection.Positive))).Success);
            Assert.True((await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(4.5, 4.0, CenterXMm: 14, CenterYMm: 6, Plane: PlaneReference.TopXY, PlaneOffsetMm: 14.0, Direction: ExtrudeDirection.Positive))).Success);
            await backend.SetFaceStyleAsync(new FaceStyleRequest("BumbleB_MC_Orange", FaceStyleTarget.Body, Red: 0.88, Green: 0.36, Blue: 0.08));
            Assert.True((await backend.SaveDocumentAsync(mcPath)).Success);
            await backend.CloseDocumentAsync(false);

            // Part 4: Anderson PowerPole Connector Stack
            string connPath = Path.Combine(tmpDir, "Connector_Stack.par");
            await backend.CreateNewPartAsync();
            Assert.True((await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(24.0, 76.0, 16.0, Direction: ExtrudeDirection.Positive))).Success);
            await backend.SetFaceStyleAsync(new FaceStyleRequest("BumbleB_Connector_Blue", FaceStyleTarget.Body, Red: 0.14, Green: 0.42, Blue: 0.78));
            Assert.True((await backend.SaveDocumentAsync(connPath)).Success);
            await backend.CloseDocumentAsync(false);

            // Part 5: FRC Motor Unit (Arm / Elevator / Drive Motor with output shaft & terminal cap)
            string motorPath = Path.Combine(tmpDir, "Robot_Motor.par");
            await backend.CreateNewPartAsync();
            Assert.True((await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(36.0, 56.0, Direction: ExtrudeDirection.Positive))).Success);
            Assert.True((await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(8.0, 14.0, Plane: PlaneReference.TopXY, PlaneOffsetMm: 56.0, Direction: ExtrudeDirection.Positive))).Success);
            await backend.SetMaterialAsync("Stainless Steel, 316");
            await backend.SetFaceStyleAsync(new FaceStyleRequest("BumbleB_Motor_Gunmetal", FaceStyleTarget.Body, Red: 0.34, Green: 0.36, Blue: 0.40));
            Assert.True((await backend.SaveDocumentAsync(motorPath)).Success);
            await backend.CloseDocumentAsync(false);

            // Part 6: 5mm Zip-Tie Routing Clip
            string zipPath = Path.Combine(tmpDir, "Zip_Tie_5mm.par");
            await backend.CreateNewPartAsync();
            Assert.True((await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(18.0, 5.0, Direction: ExtrudeDirection.Positive))).Success);
            Assert.True((await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(12.0, 7.0, Plane: PlaneReference.TopXY, PlaneOffsetMm: -1.0, Direction: ExtrudeDirection.Positive, IsCutout: true))).Success);
            await backend.SetFaceStyleAsync(new FaceStyleRequest("BumbleB_ZipTie_Black", FaceStyleTarget.Body, Red: 0.10, Green: 0.10, Blue: 0.12));
            Assert.True((await backend.SaveDocumentAsync(zipPath)).Success);
            await backend.CloseDocumentAsync(false);

            // Assembly: Team 3339 BumbleB Electrical Routing Layout (save before routing harness!)
            string asmPath = Path.Combine(tmpDir, "Robot_Assembly_With_Wires.asm");
            await backend.CreateNewAssemblyAsync();
            await backend.AddAssemblyOccurrenceAsync(deckPath, 0, 0, 0);
            await backend.AddAssemblyOccurrenceAsync(pdpPath, -78, 42, 0);
            await backend.AddAssemblyOccurrenceAsync(mcPath, -86, -16, 0); // MC-9
            await backend.AddAssemblyOccurrenceAsync(mcPath, -86, -54, 0); // MC-10
            await backend.AddAssemblyOccurrenceAsync(connPath, -20, -34, 0); // Connector Stack
            await backend.AddAssemblyOccurrenceAsync(motorPath, 88, 52, 0);  // Arm Motor (BumbleB0227)
            await backend.AddAssemblyOccurrenceAsync(motorPath, 88, 0, 0);   // Left Front Elevator Motor
            await backend.AddAssemblyOccurrenceAsync(motorPath, 88, -52, 0); // Left Upper Drive Motor
            // Zip-Tie routing clips forming Left Motors Bundle corridor
            var z1 = await backend.AddAssemblyOccurrenceAsync(zipPath, 34, 18, 16);
            await backend.SetOccurrenceTransformAsync(z1.Name, 34, 18, 16, rotXDeg: 90, rotYDeg: 0, rotZDeg: 90);
            var z2 = await backend.AddAssemblyOccurrenceAsync(zipPath, 34, -22, 16);
            await backend.SetOccurrenceTransformAsync(z2.Name, 34, -22, 16, rotXDeg: 90, rotYDeg: 0, rotZDeg: 90);
            Assert.True((await backend.SaveDocumentAsync(asmPath)).Success);

            // Video #1: 4x 12-AWG Motor Controller wires (MC-9 / MC-10 White Neg + Green Pos)
            Assert.True((await backend.AddWireHarnessConductorAsync(new WireHarnessConductorRequest(
                [new(-72, -10, 18), new(-46, -10, 26), new(-26, -12, 16)],
                OuterDiameterMm: 3.2, Description: "12AWG_Stranded_Copper_White",
                Red: 0.94, Green: 0.94, Blue: 0.96, Name: "Wire-MC-9 Neg"))).Success);
            Assert.True((await backend.AddWireHarnessConductorAsync(new WireHarnessConductorRequest(
                [new(-72, -22, 18), new(-46, -22, 26), new(-26, -22, 16)],
                OuterDiameterMm: 3.2, Description: "12AWG_Stranded_Copper_Green",
                Red: 0.12, Green: 0.72, Blue: 0.24, Name: "Wire-MC-9 Pos"))).Success);
            Assert.True((await backend.AddWireHarnessConductorAsync(new WireHarnessConductorRequest(
                [new(-72, -48, 18), new(-46, -48, 26), new(-26, -46, 16)],
                OuterDiameterMm: 3.2, Description: "12AWG_Stranded_Copper_White",
                Red: 0.94, Green: 0.94, Blue: 0.96, Name: "Wire-MC-10 Neg"))).Success);
            Assert.True((await backend.AddWireHarnessConductorAsync(new WireHarnessConductorRequest(
                [new(-72, -60, 18), new(-46, -60, 26), new(-26, -56, 16)],
                OuterDiameterMm: 3.2, Description: "12AWG_Stranded_Copper_Green",
                Red: 0.12, Green: 0.72, Blue: 0.24, Name: "Wire-MC-10 Pos"))).Success);

            // Video #2-#7: Arm Motor Pos & Neg (12-AWG Red/Black) routed through Zip-Tie bundle
            // with G13 +500.0 mm added length for vertical elevator lift travel!
            Assert.True((await backend.AddWireHarnessConductorAsync(new WireHarnessConductorRequest(
                [new(82, 52, 56), new(56, 42, 40), new(34, 18, 22), new(34, -22, 22), new(-12, -16, 16)],
                OuterDiameterMm: 3.2, Description: "12AWG_Stranded_Copper_Red",
                Red: 0.88, Green: 0.12, Blue: 0.12, Name: "Arm Motor Pos", AddedLengthMm: 500.0))).Success);
            Assert.True((await backend.AddWireHarnessConductorAsync(new WireHarnessConductorRequest(
                [new(94, 52, 56), new(62, 38, 38), new(36, 18, 18), new(36, -22, 18), new(-12, -24, 16)],
                OuterDiameterMm: 3.2, Description: "12AWG_Stranded_Copper_Black",
                Red: 0.10, Green: 0.10, Blue: 0.12, Name: "Arm Motor Neg", AddedLengthMm: 500.0))).Success);

            // Left Front Elevator Motor & Left Upper Drive Motor Pos/Neg through shared Left Motors Bundle
            Assert.True((await backend.AddWireHarnessConductorAsync(new WireHarnessConductorRequest(
                [new(84, 0, 56), new(56, 4, 34), new(32, -22, 20), new(-12, -34, 16)],
                OuterDiameterMm: 3.2, Description: "12AWG_Stranded_Copper_Red",
                Red: 0.88, Green: 0.12, Blue: 0.12, Name: "Left Front Elevator Motor Pos"))).Success);
            Assert.True((await backend.AddWireHarnessConductorAsync(new WireHarnessConductorRequest(
                [new(84, -52, 56), new(58, -42, 34), new(34, -24, 16), new(-12, -46, 16)],
                OuterDiameterMm: 3.2, Description: "12AWG_Stranded_Copper_Red",
                Red: 0.88, Green: 0.12, Blue: 0.12, Name: "Left Upper Drive Motor Pos"))).Success);
            Assert.True((await backend.AddWireHarnessConductorAsync(new WireHarnessConductorRequest(
                [new(94, -52, 56), new(62, -46, 30), new(36, -26, 14), new(-12, -56, 16)],
                OuterDiameterMm: 3.2, Description: "12AWG_Stranded_Copper_Black",
                Red: 0.10, Green: 0.10, Blue: 0.12, Name: "Left Upper Drive Motor Neg"))).Success);

            // Video #7: Harness Cut-List Report verification (assert +500 mm added length on Arm Motor wires!)
            var summary = await backend.ListWireHarnessAsync();
            Assert.Equal(9, summary.PathCount);
            Assert.True(summary.HarnessCount >= 1);
            Assert.Equal(9, summary.Conductors.Count);
            Assert.All(summary.Conductors, c =>
            {
                Assert.True(c.TrueLengthMm > 30.0, $"Expected positive conductor length for {c.Name}");
                Assert.True(c.OuterDiameterMm >= 3.0, $"Expected 12-AWG outer diameter for {c.Name}");
                Assert.False(string.IsNullOrWhiteSpace(c.Description));
            });
            var armPos = Assert.Single(summary.Conductors, c => c.Name == "Arm Motor Pos");
            var armNeg = Assert.Single(summary.Conductors, c => c.Name == "Arm Motor Neg");
            Assert.InRange(armPos.CutLengthMm - armPos.TrueLengthMm, 499.0, 501.0);
            Assert.InRange(armNeg.CutLengthMm - armNeg.TrueLengthMm, 499.0, 501.0);
            var mc9Neg = Assert.Single(summary.Conductors, c => c.Name == "Wire-MC-9 Neg" && c.Description == "12AWG_Stranded_Copper_White");
            Assert.True(mc9Neg.CutLengthMm < mc9Neg.TrueLengthMm + 50.0,
                $"Expected non-adder Wire-MC-9 Neg not to receive +500 mm adder (True={mc9Neg.TrueLengthMm:F1}, Cut={mc9Neg.CutLengthMm:F1}).");
            Assert.Contains(summary.Conductors, c => c.Name == "Wire-MC-10 Pos" && c.Description == "12AWG_Stranded_Copper_Green");

            // Video #7-#8: Save Wiring & Left Side Wiring assembly configurations
            var cfgWiring = await backend.ManageAssemblyConfigurationAsync(AssemblyConfigAction.Add, "Wiring");
            Assert.Contains("Wiring", cfgWiring.Configurations);
            var cfgLeft = await backend.ManageAssemblyConfigurationAsync(AssemblyConfigAction.Add, "Left Side Wiring");
            Assert.Contains("Left Side Wiring", cfgLeft.Configurations);

            Assert.True((await backend.SaveDocumentAsync(asmPath)).Success);
            await backend.SetCameraViewAsync(CameraPreset.Isometric);
            var shot = await backend.CaptureViewportAsync(renderPath, 1280, 720);
            Assert.True(File.Exists(shot.OutputPath));
            Assert.True(shot.FileSizeBytes > 8000, $"Robot Wiring render unexpectedly small ({shot.FileSizeBytes} bytes).");
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
            LiveTestCleanup.DeleteDirectoryBestEffort(tmpDir);
        }
    }
}
