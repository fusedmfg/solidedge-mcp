using System.Reflection;
using CadMcp.Core.Models;
using CadMcp.Server.Tools;
using ModelContextProtocol.Server;
using Xunit;

namespace CadMcp.Tests;

[Collection("SolidEdgeLive")]
public sealed class AdvancedTutorialTests
{
    [Fact]
    public void ServerAssembly_ExposesAllAdvancedTutorialGapTools()
    {
        var toolNames = typeof(ModelingTools).Assembly
            .GetTypes()
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
            .Select(m => m.GetCustomAttribute<McpServerToolAttribute>()?.Name)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .ToHashSet(StringComparer.Ordinal);

        Assert.Contains("cad_set_assembly_relation_range", toolNames);
        Assert.Contains("cad_move_to_synchronous", toolNames);
        Assert.Contains("cad_sync_move_faces", toolNames);
        Assert.Contains("cad_sync_rotate_faces", toolNames);
        Assert.Contains("cad_sync_radiate_faces", toolNames);
        Assert.True(toolNames.Count >= 180, $"Expected >= 180 MCP tools, got {toolNames.Count}.");
    }

    [Fact]
    public async Task AssemblyTools_RangeLimits_RouteThroughBackend()
    {
        var mock = new CadMcp.Tests.ModelLibrary.RecordingCadBackend();
        await mock.CreateNewAssemblyAsync();
        var tools = new AssemblyTools(mock);

        string mateJson = await tools.AddAngularMateAsync("Base", "Jaw", 15.0, rangeLowDeg: 0.0, rangeHighDeg: 45.0);
        Assert.Contains("\"Success\": true", mateJson, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(mock.CallLog, e => e.Contains("AddAngularMate(Base,Jaw,deg=15,range=[0,45])", StringComparison.Ordinal));

        string rangeJson = await tools.SetAssemblyRelationRangeAsync(1, 5.0, 35.0, enabled: true);
        Assert.Contains("\"Success\": true", rangeJson, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(mock.CallLog, e => e.Contains("SetRelationRange(#1,[5,35],en=True)", StringComparison.Ordinal));

        string disableJson = await tools.SetAssemblyRelationRangeAsync(1, 5.0, 35.0, enabled: false);
        Assert.Contains("\"Success\": true", disableJson, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(mock.CallLog, e => e.Contains("SetRelationRange(#1,[5,35],en=False)", StringComparison.Ordinal));
    }

    [Fact]
    public async Task SynchronousTools_InvalidBehaviorEnum_ThrowsArgumentException()
    {
        var mock = new CadMcp.Tests.ModelLibrary.RecordingCadBackend();
        await mock.CreateNewPartAsync();
        var tools = new SynchronousTools(mock);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            tools.SyncMoveFacesAsync("[1]", 0, 0, 1, 10.0, "InvalidBehavior"));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            tools.SyncRotateFacesAsync("[1]", 0, 0, 0, 1, 0, 0, 15.0, "NotABehavior"));
    }

    [Fact]
    public async Task SynchronousTools_MoveRotateRadiate_RouteThroughBackend()
    {
        var mock = new CadMcp.Tests.ModelLibrary.RecordingCadBackend();
        await mock.CreateNewPartAsync();
        var tools = new SynchronousTools(mock);

        string conv = await tools.MoveToSynchronousAsync();
        Assert.Contains("\"Success\": true", conv, StringComparison.OrdinalIgnoreCase);

        string move = await tools.SyncMoveFacesAsync("[1]", 0, 0, 1, 15.0, "ExtendTrim");
        Assert.Contains("\"Success\": true", move, StringComparison.OrdinalIgnoreCase);

        string rot = await tools.SyncRotateFacesAsync("[1]", 0, 0, 45, 10, 0, 45, 12.0, "Tip");
        Assert.Contains("\"Success\": true", rot, StringComparison.OrdinalIgnoreCase);

        string rad = await tools.SyncRadiateFacesAsync("[2]", 2.5, radiateAllCoaxialFaces: true);
        Assert.Contains("\"Success\": true", rad, StringComparison.OrdinalIgnoreCase);

        Assert.Contains(mock.CallLog, e => e.Contains("MoveToSynchronous", StringComparison.Ordinal));
        Assert.Contains(mock.CallLog, e => e.Contains("SyncMoveFaces(1faces,d=15)", StringComparison.Ordinal));
        Assert.Contains(mock.CallLog, e => e.Contains("SyncRotateFaces(1faces,deg=12)", StringComparison.Ordinal));
        Assert.Contains(mock.CallLog, e => e.Contains("SyncRadiateFaces(1faces,dr=2.5)", StringComparison.Ordinal));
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

    private static string? ResolveAnimFramesDir(string subFolder)
    {
        string? animRoot = Environment.GetEnvironmentVariable("SOLIDEDGE_ANIM_DIR");
        if (string.IsNullOrWhiteSpace(animRoot))
            return null;
        string dir = Path.Combine(animRoot!, subFolder);
        Directory.CreateDirectory(dir);
        return dir;
    }

    /// <summary>
    /// Generates a closed CCW NACA-style symmetric/cambered airfoil spline contour
    /// rotated by twistDeg around its quarter-chord aerodynamic center.
    /// </summary>
    private static List<Point2D> BuildAirfoilSection(double chordMm, double thicknessRatio, double twistDeg, double offsetXMm = 0, double offsetYMm = 0, int halfSamples = 14)
    {
        double rad = twistDeg * Math.PI / 180.0;
        double cos = Math.Cos(rad);
        double sin = Math.Sin(rad);
        double pivotX = 0.25 * chordMm; // quarter-chord pitch axis

        var pts = new List<Point2D>(halfSamples * 2);
        // Upper surface from trailing edge (x=c) to leading edge (x=0) for CCW winding
        for (int i = 0; i <= halfSamples; i++)
        {
            double beta = Math.PI * i / halfSamples;
            double xc = 0.5 * (1.0 + Math.Cos(beta)); // 1 -> 0
            double yt = 5.0 * thicknessRatio * chordMm * (
                0.2969 * Math.Sqrt(Math.Max(xc, 0.0))
                - 0.1260 * xc
                - 0.3516 * xc * xc
                + 0.2843 * xc * xc * xc
                - 0.1015 * xc * xc * xc * xc);
            double yc = 0.03 * chordMm * Math.Sin(Math.PI * xc); // mild 3% camber
            double lx = xc * chordMm - pivotX;
            double ly = yc + yt;
            pts.Add(new Point2D(
                Math.Round(lx * cos - ly * sin + offsetXMm, 4),
                Math.Round(lx * sin + ly * cos + offsetYMm, 4)));
        }
        // Lower surface from leading edge (skipping x=0) back toward trailing edge (skipping duplicate x=c)
        for (int i = 1; i < halfSamples; i++)
        {
            double beta = Math.PI * i / halfSamples;
            double xc = 0.5 * (1.0 - Math.Cos(beta)); // 0 -> 1
            double yt = 5.0 * thicknessRatio * chordMm * (
                0.2969 * Math.Sqrt(Math.Max(xc, 0.0))
                - 0.1260 * xc
                - 0.3516 * xc * xc
                + 0.2843 * xc * xc * xc
                - 0.1015 * xc * xc * xc * xc);
            double yc = 0.03 * chordMm * Math.Sin(Math.PI * xc);
            double lx = xc * chordMm - pivotX;
            double ly = yc - yt;
            pts.Add(new Point2D(
                Math.Round(lx * cos - ly * sin + offsetXMm, 4),
                Math.Round(lx * sin + ly * cos + offsetYMm, 4)));
        }
        return pts;
    }

    /// <summary>
    /// Authentic Tutorial 11: VEX Robot Claw (docs/tutorials/11-robot-claw.md)
    /// Part 1: Models exact official CLAW_LINKAGE.par (50 mm C-to-C obround 59x9x9.5 mm, stepped Ø9x12.5 mm boss,
    /// 5x Ø4.25 mm through-holes, 4 mm blind lightening pockets mirrored across Top XY, ABS Plastic high impact).
    /// Part 2: Assembles twin aluminum VEX_Bracket plates, VEX 2-Wire Motor 393, LONG_PIN_ASSEMBLY.asm,
    /// phase-clocked 18T:18T counter-rotating VEX gear linkages with serrated jaws, 1:1 Gear Mate,
    /// [0..28] deg ranged Angular Mate (G9), and zero-interference coupled kinematic sweep.
    /// </summary>
    [Fact]
    [Trait("Category", "Live")]
    public async Task Live_Tutorial_Advanced01_RobotClaw()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("SOLIDEDGE_LIVE_TESTS"), "1", StringComparison.Ordinal))
            return;

        string tmpDir = Path.Combine(Path.GetTempPath(), $"se_tut_a01_{Guid.NewGuid():N}");
        await using var backend = LiveTestBackendFactory.Create();

        try
        {
            Directory.CreateDirectory(tmpDir);
            string renderPath = ResolveRenderPath(tmpDir, "advanced-01-robot-claw.png");
            await backend.ConnectAsync(launchIfNotRunning: true, visible: true);
            const int teeth = 18;
            const double moduleMm = 2.0;
            const double halfCenterMm = 18.0; // Pitch diameter 36 mm => center distance 36 mm

            // --- Part 1 (Official PDF Part 1): CLAW_LINKAGE.par ---
            string linkagePath = Path.Combine(tmpDir, "CLAW_LINKAGE.par");
            await backend.CreateNewPartAsync();
            // 50 mm C-to-C obround bar, width 9.0 mm (R4.5), extruded symmetrically 9.5 mm (Z = -4.75..+4.75)
            Assert.True((await backend.ExtrudeSlotAsync(new ExtrudeSlotRequest(
                StartCenterMm: new Point2D(-25, 0), EndCenterMm: new Point2D(25, 0),
                SlotWidthMm: 9.0, DepthMm: 9.5,
                Plane: PlaneReference.TopXY, PlaneOffsetMm: 0.0, Direction: ExtrudeDirection.Symmetric, IsCutout: false))).Success);
            // Stepped Ø9.0 mm boss at X = +25 mm extruded symmetrically 12.5 mm (Z = -6.25..+6.25)
            Assert.True((await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(
                9.0, 12.5, CenterXMm: 25.0, CenterYMm: 0.0,
                Plane: PlaneReference.TopXY, PlaneOffsetMm: 0.0, Direction: ExtrudeDirection.Symmetric))).Success);
            // Five Ø4.25 mm through-holes at X = -25, -12, 0, +12, +25
            foreach (double hx in new[] { -25.0, -12.0, 0.0, 12.0, 25.0 })
                Assert.True((await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(
                    4.25, 16.0, CenterXMm: hx, CenterYMm: 0.0,
                    Plane: PlaneReference.TopXY, PlaneOffsetMm: 0.0, Direction: ExtrudeDirection.Symmetric, IsCutout: true))).Success);
            var massBeforePockets = await backend.GetMassPropertiesAsync();
            // Blind 4.0 mm lightening pockets on top face (between holes) mirrored across Top XY to bottom face
            var pocketNames = new List<string>();
            foreach (double px in new[] { -18.5, -6.0, 6.0, 18.5 })
            {
                var pk = await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(
                    5.6, 5.8, 4.0, CenterXMm: px, CenterYMm: 0.0,
                    Plane: PlaneReference.TopXY, PlaneOffsetMm: 4.75, Direction: ExtrudeDirection.Negative, IsCutout: true));
                Assert.True(pk.Success, pk.Message);
                pocketNames.Add(pk.FeatureName!);
            }
            Assert.True((await backend.MirrorFeaturesAsync(new MirrorFeaturesRequest(pocketNames, PlaneReference.TopXY))).Success);
            var linkageBb = await backend.GetBoundingBoxAsync();
            var massAfterPockets = await backend.GetMassPropertiesAsync();
            Assert.InRange(linkageBb.SizeXMm, 58.5, 59.5);  // 50 + 2*4.5 = 59.0 mm exact
            Assert.InRange(linkageBb.SizeYMm, 8.5, 9.5);    // 9.0 mm exact
            Assert.InRange(linkageBb.SizeZMm, 12.0, 13.0);  // 12.5 mm stepped boss exact
            Assert.True(massAfterPockets.VolumeCubicMm < massBeforePockets.VolumeCubicMm * 0.90,
                "Expected mirrored 4 mm lightening pockets to reduce CLAW_LINKAGE volume by >10%.");
            await backend.SetMaterialAsync("ABS Plastic, high impact");
            await backend.SetFaceStyleAsync(new FaceStyleRequest("VEX_Claw_Red", FaceStyleTarget.Body, Red: 0.80, Green: 0.10, Blue: 0.12));
            Assert.True((await backend.SaveDocumentAsync(linkagePath)).Success);
            await backend.CloseDocumentAsync(false);

            // --- Part 2: VEX Twin-Plate Aluminum Gripper Bracket ---
            string basePath = Path.Combine(tmpDir, "VEX_Bracket.par");
            await backend.CreateNewPartAsync();
            Assert.True((await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(108, 66, 6, Direction: ExtrudeDirection.Positive))).Success);
            Assert.True((await backend.ExtrudeSlotAsync(new ExtrudeSlotRequest(
                StartCenterMm: new Point2D(-16, -16), EndCenterMm: new Point2D(16, -16),
                SlotWidthMm: 12, DepthMm: 8,
                Plane: PlaneReference.TopXY, PlaneOffsetMm: 7, Direction: ExtrudeDirection.Negative, IsCutout: true))).Success);
            foreach (var (hx, hy) in new[] { (-44.0, -22.0), (44.0, -22.0), (-44.0, 22.0), (44.0, 22.0) })
                Assert.True((await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(4.5, 8, CenterXMm: hx, CenterYMm: hy, Plane: PlaneReference.TopXY, PlaneOffsetMm: 7, Direction: ExtrudeDirection.Negative, IsCutout: true))).Success);
            await backend.SetMaterialAsync("Aluminum, 6061-T6");
            await backend.SetFaceStyleAsync(new FaceStyleRequest("VEX_Bracket_Silver", FaceStyleTarget.Body, Red: 0.70, Green: 0.73, Blue: 0.76));
            Assert.True((await backend.SaveDocumentAsync(basePath)).Success);
            await backend.CloseDocumentAsync(false);

            // --- Part 3: VEX 2-Wire Motor 393 ---
            string motorPath = Path.Combine(tmpDir, "VEX_Motor_393.par");
            await backend.CreateNewPartAsync();
            Assert.True((await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(42, 34, 24, Direction: ExtrudeDirection.Positive))).Success);
            Assert.True((await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(44, 36, 8, Plane: PlaneReference.TopXY, PlaneOffsetMm: 24, Direction: ExtrudeDirection.Positive))).Success);
            await backend.SetFaceStyleAsync(new FaceStyleRequest("VEX_Motor_Green", FaceStyleTarget.Body, Red: 0.14, Green: 0.64, Blue: 0.24));
            Assert.True((await backend.SaveDocumentAsync(motorPath)).Success);
            await backend.CloseDocumentAsync(false);

            // --- Part 4: Stepped Stainless Pivot Shaft / Long Pin ---
            string shaftPath = Path.Combine(tmpDir, "CLAW_PIN_LONG.par");
            await backend.CreateNewPartAsync();
            Assert.True((await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(10.0, 30.0, Direction: ExtrudeDirection.Positive))).Success);
            Assert.True((await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(14.0, 3.0, Plane: PlaneReference.TopXY, PlaneOffsetMm: 0, Direction: ExtrudeDirection.Positive))).Success);
            await backend.SetMaterialAsync("Stainless Steel, 316");
            await backend.SetFaceStyleAsync(new FaceStyleRequest("Claw_Pin_Steel", FaceStyleTarget.Body, Red: 0.78, Green: 0.80, Blue: 0.83));
            Assert.True((await backend.SaveDocumentAsync(shaftPath)).Success);
            await backend.CloseDocumentAsync(false);

            // --- Part 5: Left VEX Gear Linkage + Serrated Red Clamp Jaw (Phase = 0 deg) ---
            string leftJawPath = Path.Combine(tmpDir, "VEX_CLAW_GEAR_JAW_L.par");
            await backend.CreateNewPartAsync();
            Assert.True((await backend.CreateGearFeatureAsync(new GearFeatureRequest(
                Standard: "ISO", Teeth: teeth, ModuleOrDP: moduleMm, FaceWidthMm: 10.0,
                PressureAngleDeg: 20.0, BoreDiameterMm: 10.2, BacklashMm: 0.10, RotationOffsetDeg: 0.0))).Success);
            var leftFinger = new List<Point2D>
            {
                new(-9.0, 0.0), new(7.0, 0.0), new(7.0, 18.0), new(-2.0, 46.0),
                new(14.0, 76.0), new(10.0, 84.0), new(-14.0, 52.0), new(-14.0, 18.0),
            };
            Assert.True((await backend.ExtrudePolygonAsync(
                new SketchPolygonRequest(PlaneReference.TopXY, PlaneOffsetMm: 10.0, leftFinger),
                depthMm: 8.0, direction: ExtrudeDirection.Positive)).Success);
            // Serrated clamp jaw grip pads merged cleanly along inner jaw tip
            foreach (double sy in new[] { 58.0, 66.0, 74.0 })
                Assert.True((await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(7.0, 4.5, 8.0, CenterXMm: 6.5, CenterYMm: sy, Plane: PlaneReference.TopXY, PlaneOffsetMm: 10.0, Direction: ExtrudeDirection.Positive))).Success);
            Assert.True((await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(10.2, 22, Plane: PlaneReference.TopXY, PlaneOffsetMm: 20, Direction: ExtrudeDirection.Negative, IsCutout: true))).Success);
            await backend.SetMaterialAsync("ABS Plastic, high impact");
            await backend.SetFaceStyleAsync(new FaceStyleRequest("VEX_Jaw_Red_L", FaceStyleTarget.Body, Red: 0.80, Green: 0.10, Blue: 0.12));
            Assert.True((await backend.SaveDocumentAsync(leftJawPath)).Success);
            await backend.CloseDocumentAsync(false);

            // --- Part 6: Right VEX Gear Linkage + Mirrored Serrated Clamp Jaw (Phase = 180/Z = 10 deg) ---
            string rightJawPath = Path.Combine(tmpDir, "VEX_CLAW_GEAR_JAW_R.par");
            await backend.CreateNewPartAsync();
            Assert.True((await backend.CreateGearFeatureAsync(new GearFeatureRequest(
                Standard: "ISO", Teeth: teeth, ModuleOrDP: moduleMm, FaceWidthMm: 10.0,
                PressureAngleDeg: 20.0, BoreDiameterMm: 10.2, BacklashMm: 0.10, RotationOffsetDeg: 180.0 / teeth))).Success);
            var rightFinger = new List<Point2D>
            {
                new(-7.0, 0.0), new(9.0, 0.0), new(14.0, 18.0), new(14.0, 52.0),
                new(-10.0, 84.0), new(-14.0, 76.0), new(2.0, 46.0), new(-7.0, 18.0),
            };
            Assert.True((await backend.ExtrudePolygonAsync(
                new SketchPolygonRequest(PlaneReference.TopXY, PlaneOffsetMm: 10.0, rightFinger),
                depthMm: 8.0, direction: ExtrudeDirection.Positive)).Success);
            foreach (double sy in new[] { 58.0, 66.0, 74.0 })
                Assert.True((await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(7.0, 4.5, 8.0, CenterXMm: -6.5, CenterYMm: sy, Plane: PlaneReference.TopXY, PlaneOffsetMm: 10.0, Direction: ExtrudeDirection.Positive))).Success);
            Assert.True((await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(10.2, 22, Plane: PlaneReference.TopXY, PlaneOffsetMm: 20, Direction: ExtrudeDirection.Negative, IsCutout: true))).Success);
            await backend.SetMaterialAsync("ABS Plastic, high impact");
            await backend.SetFaceStyleAsync(new FaceStyleRequest("VEX_Jaw_Red_R", FaceStyleTarget.Body, Red: 0.72, Green: 0.12, Blue: 0.16));
            Assert.True((await backend.SaveDocumentAsync(rightJawPath)).Success);
            await backend.CloseDocumentAsync(false);

            // --- Assemble VEX Robot Claw (Twin Brackets + VEX 393 Motor + 2x CLAW_LINKAGE + Meshing Gear Jaws) ---
            string assyPath = Path.Combine(tmpDir, "Claw_Assembly.asm");
            await backend.CreateNewAssemblyAsync();
            var baseOcc = await backend.AddAssemblyOccurrenceAsync(basePath, 0, 0, 0);
            await backend.AddAssemblyOccurrenceAsync(basePath, 0, 0, 26); // Upper gripper bracket
            await backend.AddAssemblyOccurrenceAsync(motorPath, 0, -10, 32); // VEX 393 motor on top bracket
            var shaftL = await backend.AddAssemblyOccurrenceAsync(shaftPath, -halfCenterMm, 8, 6);
            var shaftR = await backend.AddAssemblyOccurrenceAsync(shaftPath, halfCenterMm, 8, 6);
            var jawL = await backend.AddAssemblyOccurrenceAsync(leftJawPath, -halfCenterMm, 8, 8.5);
            var jawR = await backend.AddAssemblyOccurrenceAsync(rightJawPath, halfCenterMm, 8, 8.5);
            // Place the two modeled CLAW_LINKAGE.par bars on the outer 4-bar pivot rails
            var linkL = await backend.AddAssemblyOccurrenceAsync(linkagePath, -42, 24, 14);
            await backend.SetOccurrenceTransformAsync(linkL.Name, -42, 24, 14, rotXDeg: 0, rotYDeg: 0, rotZDeg: 78);
            var linkR = await backend.AddAssemblyOccurrenceAsync(linkagePath, 42, 24, 14);
            await backend.SetOccurrenceTransformAsync(linkR.Name, 42, 24, 14, rotXDeg: 0, rotYDeg: 0, rotZDeg: 102);

            // Axially mate both gear jaws to their grounded shafts (FixedRotate = false) + planar height lock
            Assert.True((await backend.AddAxialMateAsync(new AxialMateRequest(shaftL.Name, jawL.Name, FixedRotate: false, UngroundSecond: true))).Success);
            Assert.True((await backend.AddAxialMateAsync(new AxialMateRequest(shaftR.Name, jawR.Name, FixedRotate: false, UngroundSecond: true))).Success);
            Assert.True((await backend.AddAssemblyMateAsync(new AssemblyMateRequest(baseOcc.Name, jawL.Name, "Planar", 1, 1, FlipAlignment: true))).Success);
            Assert.True((await backend.AddAssemblyMateAsync(new AssemblyMateRequest(baseOcc.Name, jawR.Name, "Planar", 1, 1, FlipAlignment: true))).Success);
            var planarRels = (await backend.ListAssemblyRelationsAsync()).Where(r => r.RelationType == "Planar").ToList();
            Assert.True(planarRels.Count >= 2);
            foreach (var pr in planarRels)
                Assert.True((await backend.ManageAssemblyRelationAsync(pr.Index, AssemblyRelationAction.SetOffset, value: 8.5)).Success);

            // 1:1 Counter-Rotating Gear Mate between Left & Right Gear Linkages
            Assert.True((await backend.AddGearMateAsync(new GearMateRequest(
                jawL.Name, jawR.Name,
                RatioType: GearRatioType.NumberOfTeeth,
                Ratio1: teeth, Ratio2: teeth,
                Flip: true, UnlockAxialRotation: true))).Success);

            // G9: Mechanical travel limit on Left Gear Linkage (0..28 deg opening stroke)
            var angRes = await backend.AddAngularMateAsync(new AngularMateRequest(
                baseOcc.Name, jawL.Name,
                AngleDeg: 0.0,
                ReferencePlane1Index: 2, ReferencePlane2Index: 2, MeasurePlane1Index: 1,
                UngroundSecond: false,
                RangeLowDeg: 0.0, RangeHighDeg: 30.0));
            Assert.True(angRes.Success, angRes.Message);

            var allRels = await backend.ListAssemblyRelationsAsync();
            var angRel = allRels.Last(r => r.RelationType == "Angular");
            Assert.True((await backend.SetAssemblyRelationRangeAsync(angRel.Index, 0.0, 28.0, enabled: true)).Success);

            // Verify ZERO tooth interference at rest
            var meshCheck = await backend.CheckInterferenceAsync([jawL.Name], [jawR.Name], InterferenceComparisonMode.Set1VsSet2);
            Assert.Equal(0, meshCheck.InterferenceCount);

            // Drive coupled 1:1 gear opening stroke [0..24 deg], verify symmetric counter-rotation + 0 interference
            var beforeJawL = await backend.GetOccurrenceTransformAsync(jawL.Name);
            var beforeJawR = await backend.GetOccurrenceTransformAsync(jawR.Name);
            Assert.True((await backend.SetAssemblyRelationRangeAsync(angRel.Index, 0.0, 28.0, enabled: false)).Success);

            string? clawAnimDir = ResolveAnimFramesDir("advanced-01-robot-claw");
            if (clawAnimDir is not null)
            {
                await backend.SetCameraViewAsync(CameraPreset.Isometric);
                double[] angles = [0.0, 3.0, 6.0, 9.0, 12.0, 15.0, 18.0, 21.0, 24.0];
                for (int fi = 0; fi < angles.Length; fi++)
                {
                    Assert.True((await backend.ManageAssemblyRelationAsync(angRel.Index, AssemblyRelationAction.SetAngle, value: angles[fi])).Success);
                    var frame = await backend.CaptureViewportAsync(Path.Combine(clawAnimDir, $"frame_{fi + 1:D3}.png"), 1280, 720);
                    Assert.True(frame.FileSizeBytes > 8000, $"Claw animation frame {fi + 1} unexpectedly small ({frame.FileSizeBytes} bytes).");
                }
            }

            Assert.True((await backend.ManageAssemblyRelationAsync(angRel.Index, AssemblyRelationAction.SetAngle, value: 12.0)).Success);
            var afterJawL = await backend.GetOccurrenceTransformAsync(jawL.Name);
            var afterJawR = await backend.GetOccurrenceTransformAsync(jawR.Name);
            double dL = Math.Abs(afterJawL.RotZDeg - beforeJawL.RotZDeg);
            double dR = Math.Abs(afterJawR.RotZDeg - beforeJawR.RotZDeg);
            Assert.True(dL > 10.0 && dL < 14.0, $"Expected jawL to rotate ~12 deg, got {dL:F2} deg.");
            Assert.True(dR > 10.0 && dR < 14.0, $"Expected coupled jawR to counter-rotate ~12 deg via 1:1 Gear mate, got {dR:F2} deg.");

            var postSweepMesh = await backend.CheckInterferenceAsync([jawL.Name], [jawR.Name], InterferenceComparisonMode.Set1VsSet2);
            Assert.Equal(0, postSweepMesh.InterferenceCount);
            Assert.True((await backend.SetAssemblyRelationRangeAsync(angRel.Index, 0.0, 28.0, enabled: true)).Success);

            Assert.True((await backend.SaveDocumentAsync(assyPath)).Success);
            await backend.SetCameraViewAsync(CameraPreset.Isometric);
            var shot = await backend.CaptureViewportAsync(renderPath, 1280, 720);
            Assert.True(File.Exists(shot.OutputPath));
            Assert.True(shot.FileSizeBytes > 8000, $"Robot Claw render unexpectedly small ({shot.FileSizeBytes} bytes).");
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
            LiveTestCleanup.DeleteDirectoryBestEffort(tmpDir);
        }
    }

    /// <summary>
    /// Authentic Tutorial 12: Wind Power — An Introduction (docs/tutorials/12-wind-turbine-intro.md)
    /// Session 7: Sheet Metal curved tube blade (Blade_tube.psm) -> 1:1 flat-pattern DXF + Draft template.
    /// Sessions 8-9: One-piece solid aerofoil blade (Blade_foil_parallel.par: captive ball-end root +
    /// 30 mm chord parallel aerofoil x 115 mm + 2 mm chord pitch angle indicator + 0-fault STL export).
    /// Assembly: 3-blade Turbine_full.asm with split hub/spinner, M6 spindle, nacelle, tower &amp; 120 deg spinning rotor sweep.
    /// </summary>
    [Fact]
    [Trait("Category", "Live")]
    public async Task Live_Tutorial_Advanced02_WindTurbine()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("SOLIDEDGE_LIVE_TESTS"), "1", StringComparison.Ordinal))
            return;

        string tmpDir = Path.Combine(Path.GetTempPath(), $"se_tut_a02_{Guid.NewGuid():N}");
        await using var backend = LiveTestBackendFactory.Create();

        try
        {
            Directory.CreateDirectory(tmpDir);
            string renderPath = ResolveRenderPath(tmpDir, "advanced-02-wind-turbine.png");
            await backend.ConnectAsync(launchIfNotRunning: true, visible: true);

            // --- Session 7: Sheet Metal Curved Tube Blade (Blade_tube.psm) -> Flat DXF + 1:1 Draft Template ---
            string tubePsmPath = Path.Combine(tmpDir, "Blade_tube.psm");
            string tubeFlatDxf = Path.Combine(tmpDir, "Blade_tube_flat.dxf");
            string tubeDftPath = Path.Combine(tmpDir, "Blade_tube_drawing.dft");
            await backend.CreateNewSheetMetalAsync();
            var smGlobals1 = await backend.SetSheetMetalGlobalsAsync(thicknessMm: 1.0, bendRadiusMm: 2.0);
            Assert.InRange(smGlobals1.ThicknessMm, 0.95, 1.05);
            Assert.True((await backend.AddContourFlangeAsync(new ContourFlangeRequest(
                [new Point2D(0, 0), new Point2D(12, 4), new Point2D(24, 0)],
                WidthMm: 115.0, BendRadiusMm: 2.0, Plane: PlaneReference.FrontXZ))).Success);
            Assert.True((await backend.SaveDocumentAsync(tubePsmPath)).Success);
            var flatDxf = await backend.ExportFlatPatternDxfAsync(tubeFlatDxf);
            Assert.True(File.Exists(flatDxf.OutputPath) && flatDxf.FileSizeBytes > 500, "Expected non-empty Blade_tube_flat.dxf.");
            await backend.CloseDocumentAsync(false);

            await backend.CreateNewDraftAsync();
            Assert.True((await backend.AddDrawingViewsAsync(new DrawingViewsRequest(tubePsmPath, Scale: 1.0, IncludeIsometric: false, SingleViewOnly: true))).Success);
            Assert.True((await backend.ListDrawingViewsAsync()).Count >= 1, "Expected at least 1 drawing view in Blade_tube_drawing.dft.");
            Assert.True((await backend.SaveDocumentAsync(tubeDftPath)).Success);
            Assert.True(File.Exists(tubeDftPath) && new FileInfo(tubeDftPath).Length > 0, "Expected non-empty Blade_tube_drawing.dft.");
            await backend.CloseDocumentAsync(false);

            // --- Sessions 8-9: One-Piece Solid Aerofoil Blade (Blade_foil_parallel.par + 0-fault STL) ---
            string bladePath = Path.Combine(tmpDir, "Blade_foil_parallel.par");
            string bladeStlPath = Path.Combine(tmpDir, "Blade_foil_parallel.stl");
            await backend.CreateNewPartAsync();
            // Parallel 30 mm chord aerofoil (115 mm span, Z = 14..129 mm) lofted between identical root & tip sections
            var parallelAirfoil = BuildAirfoilSection(30.0, 0.16, 18.0);
            Assert.True((await backend.LoftProfilesAsync(new LoftRequest(PlaneReference.TopXY,
            [
                new(PlaneOffsetMm: 14.0, ShapeType: "Spline", PolygonPointsMm: parallelAirfoil),
                new(PlaneOffsetMm: 129.0, ShapeType: "Spline", PolygonPointsMm: parallelAirfoil),
            ]))).Success);
            // Captive ball-end safety root shank (Z = 0..16 mm)
            Assert.True((await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(11.0, 16.0, Plane: PlaneReference.TopXY, PlaneOffsetMm: 0.0, Direction: ExtrudeDirection.Positive))).Success);
            // 2 mm triangular chord-aligned pitch angle indicator at blade root (Z = 14..16 mm)
            var pitchArrow = new List<Point2D> { new(-7.5, -2.5), new(18.0, 0.0), new(-7.5, 2.5) };
            Assert.True((await backend.ExtrudePolygonAsync(
                new SketchPolygonRequest(PlaneReference.TopXY, PlaneOffsetMm: 14.0, pitchArrow),
                depthMm: 2.0, direction: ExtrudeDirection.Positive)).Success);
            await backend.SetMaterialAsync("ABS Plastic, high impact");
            await backend.SetFaceStyleAsync(new FaceStyleRequest("Turbine_Blade_Intro_Sky", FaceStyleTarget.Body, Red: 0.36, Green: 0.68, Blue: 0.92));

            // Session 9: 3D Printing readiness check (0 faults + watertight binary STL)
            var bodyCheck = await backend.CheckBodyGeometryAsync();
            Assert.Equal(0, bodyCheck.PrimaryFaultCount);
            var stl = await backend.ExportAsync(bladeStlPath, CadExportFormat.Stl);
            Assert.True(File.Exists(stl.OutputPath));
            Assert.True(stl.FileSizeBytes > 5000, $"Blade_foil_parallel.stl unexpectedly small ({stl.FileSizeBytes} bytes).");
            Assert.True((await backend.SaveDocumentAsync(bladePath)).Success);
            await backend.CloseDocumentAsync(false);

            // --- Part 2: Aerodynamic Spinner Nose Cone & Split Captive-Ball Hub ---
            string hubPath = Path.Combine(tmpDir, "Spinner_Hub.par");
            await backend.CreateNewPartAsync();
            var coneProfile = new List<Point2D>
            {
                new(0.0, 0.0), new(19.0, 0.0), new(19.0, 16.0), new(16.0, 30.0),
                new(9.5, 42.0), new(2.0, 48.0), new(0.0, 49.0),
            };
            Assert.True((await backend.RevolveProfileAsync(new RevolveProfileRequest(
                coneProfile, AxisStartMm: new Point2D(0, 0), AxisEndMm: new Point2D(0, 50),
                AngleDegrees: 360.0, Plane: PlaneReference.FrontXZ))).Success);
            Assert.True((await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(6.4, 18.0, Plane: PlaneReference.TopXY, PlaneOffsetMm: 0.0, Direction: ExtrudeDirection.Positive, IsCutout: true))).Success);
            await backend.SetMaterialAsync("ABS Plastic, high impact");
            await backend.SetFaceStyleAsync(new FaceStyleRequest("Turbine_Spinner_Orange", FaceStyleTarget.Body, Red: 0.92, Green: 0.42, Blue: 0.08));
            Assert.True((await backend.SaveDocumentAsync(hubPath)).Success);
            await backend.CloseDocumentAsync(false);

            // --- Part 3: Nacelle Housing ---
            string nacellePath = Path.Combine(tmpDir, "Turbine_Nacelle.par");
            await backend.CreateNewPartAsync();
            Assert.True((await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(38, 86, 36, CenterXMm: 0, CenterYMm: 12, Plane: PlaneReference.TopXY, PlaneOffsetMm: 0, Direction: ExtrudeDirection.Positive))).Success);
            Assert.True((await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(24.0, 12.0, CenterXMm: 0, CenterYMm: 0, Plane: PlaneReference.TopXY, PlaneOffsetMm: 0, Direction: ExtrudeDirection.Negative))).Success);
            await backend.SetMaterialAsync("Aluminum, 6061-T6");
            await backend.SetFaceStyleAsync(new FaceStyleRequest("Turbine_Nacelle_Blue", FaceStyleTarget.Body, Red: 0.16, Green: 0.34, Blue: 0.56));
            Assert.True((await backend.SaveDocumentAsync(nacellePath)).Success);
            await backend.CloseDocumentAsync(false);

            // --- Part 4: Tapered Tubular Tower & Bolted Baseplate ---
            string towerPath = Path.Combine(tmpDir, "Turbine_Tower.par");
            await backend.CreateNewPartAsync();
            Assert.True((await backend.LoftProfilesAsync(new LoftRequest(PlaneReference.TopXY,
            [
                new(PlaneOffsetMm: 8.0, ShapeType: "Circle", DiameterMm: 30.0),
                new(PlaneOffsetMm: 190.0, ShapeType: "Circle", DiameterMm: 18.0),
            ]))).Success);
            Assert.True((await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(72.0, 8.0, Direction: ExtrudeDirection.Positive))).Success);
            var boltHole = await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(5.0, 10.0, CenterXMm: 27.0, CenterYMm: 0.0, Plane: PlaneReference.TopXY, PlaneOffsetMm: 8.0, Direction: ExtrudeDirection.Negative, IsCutout: true));
            Assert.True(boltHole.Success);
            Assert.True((await backend.CircularPatternAsync(new CircularPatternRequest([boltHole.FeatureName!], 6, 360.0, Plane: PlaneReference.TopXY))).Success);
            await backend.SetMaterialAsync("Iron, grey cast type 40");
            await backend.SetFaceStyleAsync(new FaceStyleRequest("Turbine_Tower_Steel", FaceStyleTarget.Body, Red: 0.62, Green: 0.66, Blue: 0.70));
            Assert.True((await backend.SaveDocumentAsync(towerPath)).Success);
            await backend.CloseDocumentAsync(false);

            // --- Part 5: M6 Threaded Steel Spindle ---
            string shaftPath = Path.Combine(tmpDir, "Spindle_M6.par");
            await backend.CreateNewPartAsync();
            Assert.True((await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(6.0, 48.0, Direction: ExtrudeDirection.Positive))).Success);
            await backend.SetMaterialAsync("Stainless Steel, 316");
            await backend.SetFaceStyleAsync(new FaceStyleRequest("Turbine_Spindle_Chrome", FaceStyleTarget.Body, Red: 0.78, Green: 0.80, Blue: 0.83));
            Assert.True((await backend.SaveDocumentAsync(shaftPath)).Success);
            await backend.CloseDocumentAsync(false);

            // --- Assemble Complete 3-Blade Model Wind Turbine (Turbine_full.asm) ---
            string assyPath = Path.Combine(tmpDir, "Turbine_full.asm");
            await backend.CreateNewAssemblyAsync();
            await backend.AddAssemblyOccurrenceAsync(towerPath, 0, 0, 0);
            await backend.AddAssemblyOccurrenceAsync(nacellePath, 0, 0, 198);
            var shaftOcc = await backend.AddAssemblyOccurrenceAsync(shaftPath, 0, -28, 216);
            await backend.SetOccurrenceTransformAsync(shaftOcc.Name, 0, -28, 216, rotXDeg: 90, rotYDeg: 0, rotZDeg: 0);

            var hubOcc = await backend.AddAssemblyOccurrenceAsync(hubPath, 0, -45, 216);
            await backend.SetOccurrenceTransformAsync(hubOcc.Name, 0, -45, 216, rotXDeg: 90, rotYDeg: 0, rotZDeg: 0);

            var blade1 = await backend.AddAssemblyOccurrenceAsync(bladePath, 0, -54, 216);
            await backend.SetOccurrenceTransformAsync(blade1.Name, 0, -54, 216, rotXDeg: 0, rotYDeg: 0, rotZDeg: 0);
            var blade2 = await backend.AddAssemblyOccurrenceAsync(bladePath, 0, -54, 216);
            await backend.SetOccurrenceTransformAsync(blade2.Name, 0, -54, 216, rotXDeg: 0, rotYDeg: 120, rotZDeg: 0);
            var blade3 = await backend.AddAssemblyOccurrenceAsync(bladePath, 0, -54, 216);
            await backend.SetOccurrenceTransformAsync(blade3.Name, 0, -54, 216, rotXDeg: 0, rotYDeg: 240, rotZDeg: 0);

            Assert.True((await backend.AddAxialMateAsync(new AxialMateRequest(shaftOcc.Name, hubOcc.Name, FixedRotate: false, UngroundSecond: true))).Success);
            Assert.True((await backend.AddAssemblyMateAsync(new AssemblyMateRequest(shaftOcc.Name, hubOcc.Name, "Planar", 1, 1, FlipAlignment: true))).Success);
            var planarRel = (await backend.ListAssemblyRelationsAsync()).Last(r => r.RelationType == "Planar");
            Assert.True((await backend.ManageAssemblyRelationAsync(planarRel.Index, AssemblyRelationAction.SetOffset, value: 17.0)).Success);

            Assert.True((await backend.SetOccurrenceGroundedAsync(blade1.Name, false)).Success);
            Assert.True((await backend.SetOccurrenceGroundedAsync(blade2.Name, false)).Success);
            Assert.True((await backend.SetOccurrenceGroundedAsync(blade3.Name, false)).Success);
            Assert.True((await backend.AddRigidSetAsync([hubOcc.Name, blade1.Name, blade2.Name, blade3.Name])).Success);

            Assert.Equal(7, (await backend.ListAssemblyOccurrencesAsync()).Count);
            Assert.True((await backend.SaveDocumentAsync(assyPath)).Success);
            await backend.SetCameraViewAsync(CameraPreset.Isometric);

            // Solver-constrained 120 deg periodic rotor rotation sweep
            string? turbineAnimDir = ResolveAnimFramesDir("advanced-02-wind-turbine");
            var beforeHub = await backend.GetOccurrenceTransformAsync(hubOcc.Name);
            var beforeBlades = new Dictionary<string, OccurrenceTransformInfo>
            {
                [blade1.Name] = await backend.GetOccurrenceTransformAsync(blade1.Name),
                [blade2.Name] = await backend.GetOccurrenceTransformAsync(blade2.Name),
                [blade3.Name] = await backend.GetOccurrenceTransformAsync(blade3.Name),
            };
            var sweep = await backend.KinematicSweepAsync(new KinematicSweepRequest(
                OccurrenceName: hubOcc.Name,
                Mode: DragComponentMode.Rotation,
                TotalAmount: 120.0,
                Steps: turbineAnimDir is not null ? 12 : 4,
                DirectionX: 0, DirectionY: 1, DirectionZ: 0,
                TrackedOccurrences: [hubOcc.Name, blade1.Name, blade2.Name, blade3.Name],
                DetectInterference: false,
                StopOnCollision: false,
                CaptureFramesDirectory: turbineAnimDir,
                FrameWidth: 1280,
                FrameHeight: 720));
            Assert.True(sweep.CompletedSteps >= 4, $"Expected rotor kinematic sweep to complete, got {sweep.CompletedSteps} steps.");
            var midStep = sweep.Steps[sweep.Steps.Count / 2];
            var midHub = midStep.TrackedTransforms.First(t => t.Name == hubOcc.Name);
            double midDelta = Math.Abs(midHub.RotXDeg - beforeHub.RotXDeg) + Math.Abs(midHub.RotYDeg - beforeHub.RotYDeg) + Math.Abs(midHub.RotZDeg - beforeHub.RotZDeg);
            Assert.True(midDelta > 20.0, $"Expected solver-constrained rotor to rotate visibly mid-sweep, got total Euler delta={midDelta:F2} deg.");
            foreach (var (bName, bBefore) in beforeBlades)
            {
                var bMid = midStep.TrackedTransforms.First(t => t.Name == bName);
                double bDelta = Math.Abs(bMid.RotXDeg - bBefore.RotXDeg) + Math.Abs(bMid.RotYDeg - bBefore.RotYDeg) + Math.Abs(bMid.RotZDeg - bBefore.RotZDeg);
                Assert.True(bDelta > 20.0, $"Expected RigidSet blade '{bName}' to rotate with hub, got Euler delta={bDelta:F2} deg.");
            }

            var shot = await backend.CaptureViewportAsync(renderPath, 1280, 720);
            Assert.True(File.Exists(shot.OutputPath));
            Assert.True(shot.FileSizeBytes > 8000, $"Wind Turbine Intro render unexpectedly small ({shot.FileSizeBytes} bytes).");
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
            LiveTestCleanup.DeleteDirectoryBestEffort(tmpDir);
        }
    }

    /// <summary>
    /// Authentic Tutorial 13: Wind Power — Advanced (docs/tutorials/13-wind-turbine-adv.md)
    /// Folded sheet-metal aerofoil (Blade_sheet.psm -> flat DXF), Clark Y twisted &amp; tapered blade
    /// (Blade_foil_twist_taper.par: 30->20 mm chord, 15 deg apparent-wind twist, parametric Variables,
    /// pitch index, 0-fault STL), Synchronous Direct Editing (G10: Move +22 mm, Rotate 8 deg, Radiate +4 mm)
    /// + BlueSurf dorsal fairing, spinning 3-blade rotor sweep, and Shadow Analysis Front Draft view.
    /// </summary>
    [Fact]
    [Trait("Category", "Live")]
    public async Task Live_Tutorial_Advanced03_GeoCamWindTurbineSyncEdit()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("SOLIDEDGE_LIVE_TESTS"), "1", StringComparison.Ordinal))
            return;

        string tmpDir = Path.Combine(Path.GetTempPath(), $"se_tut_a03_{Guid.NewGuid():N}");
        await using var backend = LiveTestBackendFactory.Create();

        try
        {
            Directory.CreateDirectory(tmpDir);
            string renderPath = ResolveRenderPath(tmpDir, "advanced-03-geocam-wind-turbine-edit.png");
            await backend.ConnectAsync(launchIfNotRunning: true, visible: true);

            // --- Part 0: Folded Sheet-Metal Aerofoil Blade (Blade_sheet.psm -> Flat DXF) ---
            string sheetBladePath = Path.Combine(tmpDir, "Blade_sheet.psm");
            string sheetFlatDxf = Path.Combine(tmpDir, "Blade_sheet_flat.dxf");
            await backend.CreateNewSheetMetalAsync();
            var smGlobals2 = await backend.SetSheetMetalGlobalsAsync(thicknessMm: 0.5, bendRadiusMm: 1.0);
            Assert.InRange(smGlobals2.ThicknessMm, 0.45, 0.55);
            Assert.True((await backend.AddContourFlangeAsync(new ContourFlangeRequest(
                [new Point2D(0, 0), new Point2D(30, 0), new Point2D(10, 6), new Point2D(0, 2)],
                WidthMm: 115.0, BendRadiusMm: 1.0, Plane: PlaneReference.FrontXZ))).Success);
            Assert.True((await backend.SaveDocumentAsync(sheetBladePath)).Success);
            var sheetDxfRes = await backend.ExportFlatPatternDxfAsync(sheetFlatDxf);
            Assert.True(File.Exists(sheetDxfRes.OutputPath) && sheetDxfRes.FileSizeBytes > 500, "Expected non-empty Blade_sheet_flat.dxf.");
            await backend.CloseDocumentAsync(false);

            // --- Part 1: Upgraded Nacelle via Synchronous Direct Edits (G10) + BlueSurf Fairing ---
            string nacellePath = Path.Combine(tmpDir, "Turbine_Nacelle_Opt.par");
            await backend.CreateNewPartAsync();
            Assert.True((await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(38, 86, 36, CenterXMm: 0, CenterYMm: 12, Plane: PlaneReference.TopXY, PlaneOffsetMm: 0, Direction: ExtrudeDirection.Positive))).Success);
            var bbBefore = await backend.GetBoundingBoxAsync();
            Assert.InRange(bbBefore.SizeYMm, 85.5, 86.5);

            var toSync = await backend.MoveToSynchronousAsync();
            Assert.True(toSync.Success, toSync.Message);

            var rearFace = (await backend.QueryFacesAsync("Planar")).OrderByDescending(f => f.CenterMm.Y).First();
            var moveRes = await backend.SyncMoveFacesAsync(new SyncMoveFacesRequest([rearFace.Index], 0, 1, 0, 22.0));
            Assert.True(moveRes.Success, moveRes.Message);
            var bbAfterMove = await backend.GetBoundingBoxAsync();
            Assert.InRange(bbAfterMove.SizeYMm, 107.5, 108.5); // 86 + 22 = 108 mm

            var topFace = (await backend.QueryFacesAsync("Planar")).OrderByDescending(f => f.CenterMm.Z).First();
            var rotRes = await backend.SyncRotateFacesAsync(new SyncRotateFacesRequest(
                [topFace.Index],
                AxisStartMm: new Point3D(-19, 23, 36),
                AxisEndMm: new Point3D(19, 23, 36),
                AngleDeg: 8.0));
            Assert.True(rotRes.Success, rotRes.Message);
            var bbAfterRot = await backend.GetBoundingBoxAsync();
            Assert.True(bbAfterRot.MaxMm.Z > 42.0, $"Expected tilted nacelle roof MaxZ > 42 mm, got {bbAfterRot.MaxMm.Z:F2} mm.");

            var fairingSections = new List<LoftSection>
            {
                new(PlaneOffsetMm: -20.0, ShapeType: "Ellipse", WidthMm: 22.0, DepthMm: 10.0, CenterXMm: 0, CenterYMm: 44.0),
                new(PlaneOffsetMm: 20.0, ShapeType: "Ellipse", WidthMm: 30.0, DepthMm: 14.0, CenterXMm: 0, CenterYMm: 47.0),
                new(PlaneOffsetMm: 65.0, ShapeType: "Ellipse", WidthMm: 18.0, DepthMm: 8.0, CenterXMm: 0, CenterYMm: 41.0),
            };
            var blueSurf = await backend.CreateBlueSurfAsync(new BlueSurfRequest(fairingSections, PlaneReference.FrontXZ, WantEndCaps: true));
            Assert.True(blueSurf.Success, blueSurf.Message);
            Assert.True((await backend.ListConstructionSurfacesAsync()).Count >= 1, "Expected BlueSurf dorsal fairing in construction surfaces.");

            await backend.SetMaterialAsync("Aluminum, 6061-T6");
            await backend.SetFaceStyleAsync(new FaceStyleRequest("GeoCAM_Nacelle_Teal", FaceStyleTarget.Body, Red: 0.06, Green: 0.48, Blue: 0.56));
            Assert.True((await backend.SaveDocumentAsync(nacellePath)).Success);
            await backend.CloseDocumentAsync(false);

            // --- Part 2: Upgraded Rotor Hub via Synchronous Radiate (G10) ---
            string hubPath = Path.Combine(tmpDir, "Turbine_Hub_Opt.par");
            await backend.CreateNewPartAsync();
            Assert.True((await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(36.0, 26.0, Direction: ExtrudeDirection.Positive))).Success);
            Assert.True((await backend.MoveToSynchronousAsync()).Success);

            var cylFace = (await backend.QueryFacesAsync("Cylindrical")).First();
            var radRes = await backend.SyncRadiateFacesAsync(new SyncRadiateFacesRequest([cylFace.Index], DeltaRadiusMm: 4.0));
            Assert.True(radRes.Success, radRes.Message);
            var hubBb = await backend.GetBoundingBoxAsync();
            Assert.InRange(hubBb.SizeXMm, 43.5, 44.5); // Ø36 + 2*4 = Ø44 mm

            await backend.SetMaterialAsync("Stainless Steel, 316");
            await backend.SetFaceStyleAsync(new FaceStyleRequest("GeoCAM_Hub_Gold", FaceStyleTarget.Body, Red: 0.86, Green: 0.64, Blue: 0.14));
            Assert.True((await backend.SaveDocumentAsync(hubPath)).Success);
            await backend.CloseDocumentAsync(false);

            // --- Part 3: Clark Y Twisted & Tapered Aerofoil Blade (30->20 mm chord, 15 deg twist, Variables + STL) ---
            string bladePath = Path.Combine(tmpDir, "Blade_foil_twist_taper.par");
            string bladeStlPath = Path.Combine(tmpDir, "Blade_foil_twist_taper.stl");
            await backend.CreateNewPartAsync();
            var bladeSections = new List<LoftSection>
            {
                new(PlaneOffsetMm: 12.0, ShapeType: "Spline", PolygonPointsMm: BuildAirfoilSection(30.0, 0.16, 22.0)),
                new(PlaneOffsetMm: 58.0, ShapeType: "Spline", PolygonPointsMm: BuildAirfoilSection(26.5, 0.14, 16.0)),
                new(PlaneOffsetMm: 105.0, ShapeType: "Spline", PolygonPointsMm: BuildAirfoilSection(23.0, 0.12, 11.0)),
                new(PlaneOffsetMm: 150.0, ShapeType: "Spline", PolygonPointsMm: BuildAirfoilSection(20.0, 0.10, 7.0)),
            };
            Assert.True((await backend.LoftProfilesAsync(new LoftRequest(PlaneReference.TopXY, bladeSections))).Success);
            Assert.True((await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(12.0, 14.0, Direction: ExtrudeDirection.Positive))).Success);
            // Chord-aligned pitch index arrow at blade root
            Assert.True((await backend.ExtrudePolygonAsync(
                new SketchPolygonRequest(PlaneReference.TopXY, PlaneOffsetMm: 12.0, [new(-7.5, -2.5), new(18.0, 0.0), new(-7.5, 2.5)]),
                depthMm: 2.0, direction: ExtrudeDirection.Positive)).Success);
            Assert.True((await backend.AddVariableAsync("RootChordMm", "30.0")).Success);
            Assert.True((await backend.AddVariableAsync("TipChordMm", "20.0")).Success);
            Assert.True((await backend.AddVariableAsync("BladeTwistDeg", "15.0", "deg")).Success);
            var bladeVars = await backend.ListVariablesAsync();
            Assert.Contains(bladeVars, v => v.DisplayName == "RootChordMm" || v.Name == "RootChordMm");
            Assert.Contains(bladeVars, v => v.DisplayName == "TipChordMm" || v.Name == "TipChordMm");
            Assert.Contains(bladeVars, v => v.DisplayName == "BladeTwistDeg" || v.Name == "BladeTwistDeg");
            await backend.SetMaterialAsync("Aluminum, 6061-T6");
            await backend.SetFaceStyleAsync(new FaceStyleRequest("GeoCAM_Blade_Ivory", FaceStyleTarget.Body, Red: 0.95, Green: 0.96, Blue: 0.98));
            Assert.Equal(0, (await backend.CheckBodyGeometryAsync()).PrimaryFaultCount);
            var advStl = await backend.ExportAsync(bladeStlPath, CadExportFormat.Stl);
            Assert.True(File.Exists(advStl.OutputPath) && advStl.FileSizeBytes > 5000);
            Assert.True((await backend.SaveDocumentAsync(bladePath)).Success);
            await backend.CloseDocumentAsync(false);

            // --- Part 4: Tower ---
            string towerPath = Path.Combine(tmpDir, "Turbine_Tower_Adv.par");
            await backend.CreateNewPartAsync();
            Assert.True((await backend.LoftProfilesAsync(new LoftRequest(PlaneReference.TopXY,
            [
                new(PlaneOffsetMm: 8.0, ShapeType: "Circle", DiameterMm: 34.0),
                new(PlaneOffsetMm: 200.0, ShapeType: "Circle", DiameterMm: 20.0),
            ]))).Success);
            Assert.True((await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(76.0, 8.0, Direction: ExtrudeDirection.Positive))).Success);
            await backend.SetMaterialAsync("Iron, grey cast type 40");
            await backend.SetFaceStyleAsync(new FaceStyleRequest("GeoCAM_Tower_Graphite", FaceStyleTarget.Body, Red: 0.36, Green: 0.39, Blue: 0.43));
            Assert.True((await backend.SaveDocumentAsync(towerPath)).Success);
            await backend.CloseDocumentAsync(false);

            // --- Part 5: Dedicated Grounded Rotor Shaft Pin ---
            string shaftPath = Path.Combine(tmpDir, "Turbine_Shaft_Adv.par");
            await backend.CreateNewPartAsync();
            Assert.True((await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(10.0, 42.0, Direction: ExtrudeDirection.Positive))).Success);
            await backend.SetMaterialAsync("Stainless Steel, 316");
            await backend.SetFaceStyleAsync(new FaceStyleRequest("GeoCAM_Shaft_Chrome", FaceStyleTarget.Body, Red: 0.78, Green: 0.80, Blue: 0.83));
            Assert.True((await backend.SaveDocumentAsync(shaftPath)).Success);
            await backend.CloseDocumentAsync(false);

            // --- Assemble Turbine_aerofoil_taper_twist.asm with Spinning Rotor ---
            string assyPath = Path.Combine(tmpDir, "Turbine_aerofoil_taper_twist.asm");
            await backend.CreateNewAssemblyAsync();
            await backend.AddAssemblyOccurrenceAsync(towerPath, 0, 0, 0);
            await backend.AddAssemblyOccurrenceAsync(nacellePath, 0, 0, 200);
            var shaftOcc = await backend.AddAssemblyOccurrenceAsync(shaftPath, 0, -25, 218);
            await backend.SetOccurrenceTransformAsync(shaftOcc.Name, 0, -25, 218, rotXDeg: 90, rotYDeg: 0, rotZDeg: 0);

            var hubOcc = await backend.AddAssemblyOccurrenceAsync(hubPath, 0, -34, 218);
            await backend.SetOccurrenceTransformAsync(hubOcc.Name, 0, -34, 218, rotXDeg: 90, rotYDeg: 0, rotZDeg: 0);

            var b1 = await backend.AddAssemblyOccurrenceAsync(bladePath, 0, -47, 218);
            await backend.SetOccurrenceTransformAsync(b1.Name, 0, -47, 218, rotXDeg: 0, rotYDeg: 0, rotZDeg: 0);
            var b2 = await backend.AddAssemblyOccurrenceAsync(bladePath, 0, -47, 218);
            await backend.SetOccurrenceTransformAsync(b2.Name, 0, -47, 218, rotXDeg: 0, rotYDeg: 120, rotZDeg: 0);
            var b3 = await backend.AddAssemblyOccurrenceAsync(bladePath, 0, -47, 218);
            await backend.SetOccurrenceTransformAsync(b3.Name, 0, -47, 218, rotXDeg: 0, rotYDeg: 240, rotZDeg: 0);

            Assert.True((await backend.AddAxialMateAsync(new AxialMateRequest(shaftOcc.Name, hubOcc.Name, FixedRotate: false, UngroundSecond: true))).Success);
            Assert.True((await backend.AddAssemblyMateAsync(new AssemblyMateRequest(shaftOcc.Name, hubOcc.Name, "Planar", 1, 1, FlipAlignment: true))).Success);
            var planarRel = (await backend.ListAssemblyRelationsAsync()).Last(r => r.RelationType == "Planar");
            Assert.True((await backend.ManageAssemblyRelationAsync(planarRel.Index, AssemblyRelationAction.SetOffset, value: 9.0)).Success);

            Assert.True((await backend.SetOccurrenceGroundedAsync(b1.Name, false)).Success);
            Assert.True((await backend.SetOccurrenceGroundedAsync(b2.Name, false)).Success);
            Assert.True((await backend.SetOccurrenceGroundedAsync(b3.Name, false)).Success);
            Assert.True((await backend.AddRigidSetAsync([hubOcc.Name, b1.Name, b2.Name, b3.Name])).Success);

            Assert.Equal(7, (await backend.ListAssemblyOccurrencesAsync()).Count);
            Assert.True((await backend.SaveDocumentAsync(assyPath)).Success);
            await backend.SetCameraViewAsync(CameraPreset.Isometric);

            // Drive solver-constrained 120 deg kinematic rotation sweep
            string? geocamAnimDir = ResolveAnimFramesDir("advanced-03-geocam-wind-turbine-edit");
            var beforeHub = await backend.GetOccurrenceTransformAsync(hubOcc.Name);
            var beforeBlades = new Dictionary<string, OccurrenceTransformInfo>
            {
                [b1.Name] = await backend.GetOccurrenceTransformAsync(b1.Name),
                [b2.Name] = await backend.GetOccurrenceTransformAsync(b2.Name),
                [b3.Name] = await backend.GetOccurrenceTransformAsync(b3.Name),
            };
            var sweep = await backend.KinematicSweepAsync(new KinematicSweepRequest(
                OccurrenceName: hubOcc.Name,
                Mode: DragComponentMode.Rotation,
                TotalAmount: 120.0,
                Steps: geocamAnimDir is not null ? 12 : 4,
                DirectionX: 0, DirectionY: 1, DirectionZ: 0,
                TrackedOccurrences: [hubOcc.Name, b1.Name, b2.Name, b3.Name],
                DetectInterference: false,
                StopOnCollision: false,
                CaptureFramesDirectory: geocamAnimDir,
                FrameWidth: 1280,
                FrameHeight: 720));
            Assert.True(sweep.CompletedSteps >= 4, $"Expected GeoCAM rotor sweep to complete, got {sweep.CompletedSteps} steps.");
            var midStep = sweep.Steps[sweep.Steps.Count / 2];
            var midHub = midStep.TrackedTransforms.First(t => t.Name == hubOcc.Name);
            double midDelta = Math.Abs(midHub.RotXDeg - beforeHub.RotXDeg) + Math.Abs(midHub.RotYDeg - beforeHub.RotYDeg) + Math.Abs(midHub.RotZDeg - beforeHub.RotZDeg);
            Assert.True(midDelta > 20.0, $"Expected solver-constrained GeoCAM rotor to rotate visibly mid-sweep, got total Euler delta={midDelta:F2} deg.");
            foreach (var (bName, bBefore) in beforeBlades)
            {
                var bMid = midStep.TrackedTransforms.First(t => t.Name == bName);
                double bDelta = Math.Abs(bMid.RotXDeg - bBefore.RotXDeg) + Math.Abs(bMid.RotYDeg - bBefore.RotYDeg) + Math.Abs(bMid.RotZDeg - bBefore.RotZDeg);
                Assert.True(bDelta > 20.0, $"Expected RigidSet GeoCAM blade '{bName}' to rotate with hub, got Euler delta={bDelta:F2} deg.");
            }

            var shot = await backend.CaptureViewportAsync(renderPath, 1280, 720);
            Assert.True(File.Exists(shot.OutputPath));
            Assert.True(shot.FileSizeBytes > 8000, $"GeoCAM Wind Turbine render unexpectedly small ({shot.FileSizeBytes} bytes).");

            // Shadow Analysis Front Elevation Draft (Turbine_shadow_analysis.dft)
            string shadowDftPath = Path.Combine(tmpDir, "Turbine_shadow_analysis.dft");
            await backend.CreateNewDraftAsync();
            Assert.True((await backend.AddDrawingViewsAsync(new DrawingViewsRequest(assyPath, Scale: 0.25, IncludeIsometric: false, PrimaryView: "Front", SingleViewOnly: true))).Success);
            Assert.True((await backend.ListDrawingViewsAsync()).Count >= 1, "Expected at least 1 Front view in Turbine_shadow_analysis.dft.");
            Assert.True((await backend.SaveDocumentAsync(shadowDftPath)).Success);
            Assert.True(File.Exists(shadowDftPath) && new FileInfo(shadowDftPath).Length > 0, "Expected non-empty Turbine_shadow_analysis.dft.");
            await backend.CloseDocumentAsync(false);
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
            LiveTestCleanup.DeleteDirectoryBestEffort(tmpDir);
        }
    }
}
