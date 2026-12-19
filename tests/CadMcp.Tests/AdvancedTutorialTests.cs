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
    /// Advanced Tutorial #1: Robot Claw
    /// Articulated mechanical gripper with machined baseplate, dual stepped pivot shafts,
    /// phase-clocked meshing 18T:18T spur gears (zero tooth interference, DIN 3967 backlash),
    /// integral opposing pincer claw jaws, Gear Mate, ranged Angular Mate (G9), and live kinematic sweep.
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
            // Pitch diameter for m=2.0, Z=18 is 36.0 mm -> center distance = 36.0 mm -> shafts at X = -18, +18
            const int teeth = 18;
            const double moduleMm = 2.0;
            const double halfCenterMm = 18.0;

            // --- Part 1: Machined Aluminum Chassis Baseplate ---
            string basePath = Path.Combine(tmpDir, "claw_base.par");
            await backend.CreateNewPartAsync();
            Assert.True((await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(116, 68, 10, Direction: ExtrudeDirection.Positive))).Success);
            // Lightening recess pocket on top face
            Assert.True((await backend.ExtrudeSlotAsync(new ExtrudeSlotRequest(
                StartCenterMm: new Point2D(-16, -16), EndCenterMm: new Point2D(16, -16),
                SlotWidthMm: 14, DepthMm: 4,
                Plane: PlaneReference.TopXY, PlaneOffsetMm: 10, Direction: ExtrudeDirection.Negative, IsCutout: true))).Success);
            // Dual raised bearing bosses around gear shafts at X = +-18, Y = 8
            Assert.True((await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(22, 4, CenterXMm: -halfCenterMm, CenterYMm: 8, Plane: PlaneReference.TopXY, PlaneOffsetMm: 10, Direction: ExtrudeDirection.Positive))).Success);
            Assert.True((await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(22, 4, CenterXMm: halfCenterMm, CenterYMm: 8, Plane: PlaneReference.TopXY, PlaneOffsetMm: 10, Direction: ExtrudeDirection.Positive))).Success);
            // Physical mechanical end-stop bumper lugs at X = +-48, Y = 20
            Assert.True((await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(8, 12, 14, CenterXMm: -48, CenterYMm: 20, Plane: PlaneReference.TopXY, PlaneOffsetMm: 10, Direction: ExtrudeDirection.Positive))).Success);
            Assert.True((await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(8, 12, 14, CenterXMm: 48, CenterYMm: 20, Plane: PlaneReference.TopXY, PlaneOffsetMm: 10, Direction: ExtrudeDirection.Positive))).Success);
            // Corner mounting holes
            foreach (var (hx, hy) in new[] { (-48.0, -24.0), (48.0, -24.0), (-48.0, 24.0), (48.0, 24.0) })
                Assert.True((await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(5.0, 12, CenterXMm: hx, CenterYMm: hy, Plane: PlaneReference.TopXY, PlaneOffsetMm: 10, Direction: ExtrudeDirection.Negative, IsCutout: true))).Success);
            await backend.SetMaterialAsync("Aluminum, 6061-T6");
            await backend.SetFaceStyleAsync(new FaceStyleRequest("Claw_Chassis_Slate", FaceStyleTarget.Body, Red: 0.24, Green: 0.27, Blue: 0.31));
            Assert.True((await backend.SaveDocumentAsync(basePath)).Success);
            await backend.CloseDocumentAsync(false);

            // --- Part 2: Stepped Stainless Pivot Shaft ---
            string shaftPath = Path.Combine(tmpDir, "claw_shaft.par");
            await backend.CreateNewPartAsync();
            Assert.True((await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(10.0, 28.0, Direction: ExtrudeDirection.Positive))).Success);
            Assert.True((await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(14.0, 4.0, Plane: PlaneReference.TopXY, PlaneOffsetMm: 0, Direction: ExtrudeDirection.Positive))).Success);
            await backend.SetMaterialAsync("Stainless Steel, 316");
            await backend.SetFaceStyleAsync(new FaceStyleRequest("Claw_Shaft_Chrome", FaceStyleTarget.Body, Red: 0.78, Green: 0.80, Blue: 0.83));
            Assert.True((await backend.SaveDocumentAsync(shaftPath)).Success);
            await backend.CloseDocumentAsync(false);

            // --- Part 3: Left Driven Gear + Integral Curved Pincer Jaw (Phase = 0 deg) ---
            string leftJawPath = Path.Combine(tmpDir, "claw_jaw_left.par");
            await backend.CreateNewPartAsync();
            Assert.True((await backend.CreateGearFeatureAsync(new GearFeatureRequest(
                Standard: "ISO",
                Teeth: teeth,
                ModuleOrDP: moduleMm,
                FaceWidthMm: 10.0,
                PressureAngleDeg: 20.0,
                BoreDiameterMm: 10.2,
                BacklashMm: 0.10,
                RotationOffsetDeg: 0.0))).Success);
            // Curved left pincer finger rising above the gear face (Z = 10..18) so it never collides with meshing teeth
            var leftFinger = new List<Point2D>
            {
                new(-9.0, 0.0),
                new(7.0, 0.0),
                new(7.0, 18.0),
                new(-2.0, 46.0),
                new(14.0, 74.0),
                new(10.0, 82.0),
                new(-14.0, 52.0),
                new(-14.0, 18.0),
            };
            Assert.True((await backend.ExtrudePolygonAsync(
                new SketchPolygonRequest(PlaneReference.TopXY, PlaneOffsetMm: 10.0, leftFinger),
                depthMm: 8.0, direction: ExtrudeDirection.Positive)).Success);
            // Gripping pad jaw tip
            Assert.True((await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(6, 16, 8, CenterXMm: 12, CenterYMm: 72, Plane: PlaneReference.TopXY, PlaneOffsetMm: 10, Direction: ExtrudeDirection.Positive))).Success);
            // Bore through finger hub
            Assert.True((await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(10.2, 22, Plane: PlaneReference.TopXY, PlaneOffsetMm: 20, Direction: ExtrudeDirection.Negative, IsCutout: true))).Success);
            await backend.SetMaterialAsync("Aluminum, 6061-T6");
            await backend.SetFaceStyleAsync(new FaceStyleRequest("Claw_Jaw_Crimson", FaceStyleTarget.Body, Red: 0.78, Green: 0.14, Blue: 0.16));
            Assert.True((await backend.SaveDocumentAsync(leftJawPath)).Success);
            await backend.CloseDocumentAsync(false);

            // --- Part 4: Right Driven Gear + Integral Mirrored Pincer Jaw (Phase = 180/Z = 10 deg for zero overlap) ---
            string rightJawPath = Path.Combine(tmpDir, "claw_jaw_right.par");
            await backend.CreateNewPartAsync();
            Assert.True((await backend.CreateGearFeatureAsync(new GearFeatureRequest(
                Standard: "ISO",
                Teeth: teeth,
                ModuleOrDP: moduleMm,
                FaceWidthMm: 10.0,
                PressureAngleDeg: 20.0,
                BoreDiameterMm: 10.2,
                BacklashMm: 0.10,
                RotationOffsetDeg: 180.0 / teeth))).Success);
            var rightFinger = new List<Point2D>
            {
                new(-7.0, 0.0),
                new(9.0, 0.0),
                new(14.0, 18.0),
                new(14.0, 52.0),
                new(-10.0, 82.0),
                new(-14.0, 74.0),
                new(2.0, 46.0),
                new(-7.0, 18.0),
            };
            Assert.True((await backend.ExtrudePolygonAsync(
                new SketchPolygonRequest(PlaneReference.TopXY, PlaneOffsetMm: 10.0, rightFinger),
                depthMm: 8.0, direction: ExtrudeDirection.Positive)).Success);
            Assert.True((await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(6, 16, 8, CenterXMm: -12, CenterYMm: 72, Plane: PlaneReference.TopXY, PlaneOffsetMm: 10, Direction: ExtrudeDirection.Positive))).Success);
            Assert.True((await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(10.2, 22, Plane: PlaneReference.TopXY, PlaneOffsetMm: 20, Direction: ExtrudeDirection.Negative, IsCutout: true))).Success);
            await backend.SetMaterialAsync("Aluminum, 6061-T6");
            await backend.SetFaceStyleAsync(new FaceStyleRequest("Claw_Jaw_Cobalt", FaceStyleTarget.Body, Red: 0.12, Green: 0.36, Blue: 0.76));
            Assert.True((await backend.SaveDocumentAsync(rightJawPath)).Success);
            await backend.CloseDocumentAsync(false);

            // --- Assemble Robot Claw with Gear Mate + Ranged Angular Limit (G9) ---
            string assyPath = Path.Combine(tmpDir, "robot_claw.asm");
            await backend.CreateNewAssemblyAsync();
            var baseOcc = await backend.AddAssemblyOccurrenceAsync(basePath, 0, 0, 0);
            var shaftL = await backend.AddAssemblyOccurrenceAsync(shaftPath, -halfCenterMm, 8, 10);
            var shaftR = await backend.AddAssemblyOccurrenceAsync(shaftPath, halfCenterMm, 8, 10);
            var jawL = await backend.AddAssemblyOccurrenceAsync(leftJawPath, -halfCenterMm, 8, 14.5);
            var jawR = await backend.AddAssemblyOccurrenceAsync(rightJawPath, halfCenterMm, 8, 14.5);

            // Axially mate both jaws to their grounded shafts with FixedRotate = false so they articulate
            Assert.True((await backend.AddAxialMateAsync(new AxialMateRequest(shaftL.Name, jawL.Name, FixedRotate: false, UngroundSecond: true))).Success);
            Assert.True((await backend.AddAxialMateAsync(new AxialMateRequest(shaftR.Name, jawR.Name, FixedRotate: false, UngroundSecond: true))).Success);

            // Planar-align jaws right-side up (FlipAlignment: true => aligned normals, RotX = 0) at Z = 14.5 mm above baseplate
            Assert.True((await backend.AddAssemblyMateAsync(new AssemblyMateRequest(baseOcc.Name, jawL.Name, "Planar", 1, 1, FlipAlignment: true))).Success);
            Assert.True((await backend.AddAssemblyMateAsync(new AssemblyMateRequest(baseOcc.Name, jawR.Name, "Planar", 1, 1, FlipAlignment: true))).Success);
            var relsBeforeOffset = await backend.ListAssemblyRelationsAsync();
            var planarRels = relsBeforeOffset.Where(r => r.RelationType == "Planar").ToList();
            Assert.True(planarRels.Count >= 2);
            foreach (var pr in planarRels)
                Assert.True((await backend.ManageAssemblyRelationAsync(pr.Index, AssemblyRelationAction.SetOffset, value: 14.5)).Success);

            // Gear Mate (18:18 counter-rotating)
            Assert.True((await backend.AddGearMateAsync(new GearMateRequest(
                jawL.Name, jawR.Name,
                RatioType: GearRatioType.NumberOfTeeth,
                Ratio1: teeth, Ratio2: teeth,
                Flip: true, UnlockAxialRotation: true))).Success);

            // G9: Add mechanical motion range limit on Left Jaw (0..30 deg opening range, resting at 0 deg phase-clocked)
            var angRes = await backend.AddAngularMateAsync(new AngularMateRequest(
                baseOcc.Name, jawL.Name,
                AngleDeg: 0.0,
                ReferencePlane1Index: 2, ReferencePlane2Index: 2, MeasurePlane1Index: 1,
                UngroundSecond: false,
                RangeLowDeg: 0.0, RangeHighDeg: 30.0));
            Assert.True(angRes.Success, angRes.Message);

            // Verify updating the range limit via cad_set_assembly_relation_range (G9)
            var allRels = await backend.ListAssemblyRelationsAsync();
            var angRel = allRels.Last(r => r.RelationType == "Angular");
            var rangeUpdate = await backend.SetAssemblyRelationRangeAsync(angRel.Index, 0.0, 28.0, enabled: true);
            Assert.True(rangeUpdate.Success, rangeUpdate.Message);

            // Verify ZERO tooth interference between the phase-clocked meshing gears at rest!
            var meshCheck = await backend.CheckInterferenceAsync([jawL.Name], [jawR.Name], InterferenceComparisonMode.Set1VsSet2);
            var tl = await backend.GetOccurrenceTransformAsync(jawL.Name);
            var tr = await backend.GetOccurrenceTransformAsync(jawR.Name);
            Assert.True(meshCheck.InterferenceCount == 0,
                $"Expected 0 interference between jawL and jawR: {System.Text.Json.JsonSerializer.Serialize(new { meshCheck, tl, tr })}");

            // Temporarily unlock the ranged Angular mate to drive through [0..24] deg (inside [0, 28] deg),
            // verifying coupled 18:18 gear counter-rotation and zero tooth interference, then re-engage [0, 28] deg range limits!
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
                    await backend.CaptureViewportAsync(Path.Combine(clawAnimDir, $"frame_{fi + 1:D3}.png"), 1280, 720);
                }
            }

            Assert.True((await backend.ManageAssemblyRelationAsync(angRel.Index, AssemblyRelationAction.SetAngle, value: 12.0)).Success);
            var afterJawL = await backend.GetOccurrenceTransformAsync(jawL.Name);
            var afterJawR = await backend.GetOccurrenceTransformAsync(jawR.Name);
            double dL = Math.Abs(afterJawL.RotZDeg - beforeJawL.RotZDeg);
            double dR = Math.Abs(afterJawR.RotZDeg - beforeJawR.RotZDeg);
            Assert.True(dL > 10.0 && dL < 14.0,
                $"Expected jawL to rotate ~12 deg, got delta={dL:F2} deg. beforeL=({beforeJawL.RotXDeg:F1},{beforeJawL.RotYDeg:F1},{beforeJawL.RotZDeg:F1}) afterL=({afterJawL.RotXDeg:F1},{afterJawL.RotYDeg:F1},{afterJawL.RotZDeg:F1}) beforeR=({beforeJawR.RotXDeg:F1},{beforeJawR.RotYDeg:F1},{beforeJawR.RotZDeg:F1}) afterR=({afterJawR.RotXDeg:F1},{afterJawR.RotYDeg:F1},{afterJawR.RotZDeg:F1})");
            Assert.True(dR > 10.0 && dR < 14.0, $"Expected coupled jawR to counter-rotate ~12 deg via Gear mate, got delta={dR:F2} deg.");

            // Verify ZERO tooth interference after coupled gear articulation, then re-engage mechanical range limit!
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
    /// Advanced Tutorial #2: Building a Wind Turbine (Surfacing, Assembly, 3D Printing)
    /// Twisted NACA-airfoil spline-lofted blades (0-fault manifold + STL 3D print export),
    /// revolved aerodynamic spinner hub, streamlined nacelle, tapered tower & bolted baseplate,
    /// assembled with 3x120 deg rotor blades.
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
            // --- Part 1: Twisted Aerodynamic Airfoil Blade (Lofted NACA Spline Sections + 3D Print STL) ---
            string bladePath = Path.Combine(tmpDir, "turbine_blade.par");
            string bladeStlPath = Path.Combine(tmpDir, "turbine_blade.stl");
            await backend.CreateNewPartAsync();
            var bladeSections = new List<LoftSection>
            {
                new(PlaneOffsetMm: 10.0, ShapeType: "Spline", PolygonPointsMm: BuildAirfoilSection(24.0, 0.22, 26.0)),
                new(PlaneOffsetMm: 48.0, ShapeType: "Spline", PolygonPointsMm: BuildAirfoilSection(20.0, 0.17, 16.0)),
                new(PlaneOffsetMm: 95.0, ShapeType: "Spline", PolygonPointsMm: BuildAirfoilSection(14.5, 0.13, 9.0)),
                new(PlaneOffsetMm: 138.0, ShapeType: "Spline", PolygonPointsMm: BuildAirfoilSection(8.5, 0.10, 3.0)),
            };
            Assert.True((await backend.LoftProfilesAsync(new LoftRequest(PlaneReference.TopXY, bladeSections))).Success);
            // Cylindrical blade root shank for hub socket
            Assert.True((await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(11.0, 14.0, Plane: PlaneReference.TopXY, PlaneOffsetMm: 0.0, Direction: ExtrudeDirection.Positive))).Success);
            await backend.SetMaterialAsync("Aluminum, 6061-T6");
            await backend.SetFaceStyleAsync(new FaceStyleRequest("Turbine_Blade_White", FaceStyleTarget.Body, Red: 0.94, Green: 0.95, Blue: 0.97));

            // 3D Printing readiness check: 0 geometry faults + watertight STL export
            var bodyCheck = await backend.CheckBodyGeometryAsync();
            Assert.Equal(0, bodyCheck.PrimaryFaultCount);
            var stl = await backend.ExportAsync(bladeStlPath, CadExportFormat.Stl);
            Assert.True(File.Exists(stl.OutputPath));
            Assert.True(stl.FileSizeBytes > 5000, $"Blade STL unexpectedly small ({stl.FileSizeBytes} bytes).");
            Assert.True((await backend.SaveDocumentAsync(bladePath)).Success);
            await backend.CloseDocumentAsync(false);

            // --- Part 2: Aerodynamic Spinner Nose Cone & Rotor Hub ---
            string hubPath = Path.Combine(tmpDir, "turbine_hub.par");
            await backend.CreateNewPartAsync();
            var coneProfile = new List<Point2D>
            {
                new(0.0, 0.0),
                new(19.0, 0.0),
                new(19.0, 16.0),
                new(16.0, 30.0),
                new(9.5, 42.0),
                new(2.0, 48.0),
                new(0.0, 49.0),
            };
            Assert.True((await backend.RevolveProfileAsync(new RevolveProfileRequest(
                coneProfile,
                AxisStartMm: new Point2D(0, 0),
                AxisEndMm: new Point2D(0, 50),
                AngleDegrees: 360.0,
                Plane: PlaneReference.FrontXZ))).Success);
            // Main shaft socket bore at rear of hub
            Assert.True((await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(10.2, 16.0, Plane: PlaneReference.TopXY, PlaneOffsetMm: 0.0, Direction: ExtrudeDirection.Positive, IsCutout: true))).Success);
            await backend.SetMaterialAsync("Aluminum, 6061-T6");
            await backend.SetFaceStyleAsync(new FaceStyleRequest("Turbine_Hub_Orange", FaceStyleTarget.Body, Red: 0.92, Green: 0.42, Blue: 0.08));
            Assert.True((await backend.SaveDocumentAsync(hubPath)).Success);
            await backend.CloseDocumentAsync(false);

            // --- Part 3: Streamlined Nacelle Housing ---
            string nacellePath = Path.Combine(tmpDir, "turbine_nacelle.par");
            await backend.CreateNewPartAsync();
            Assert.True((await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(38, 86, 36, CenterXMm: 0, CenterYMm: 12, Plane: PlaneReference.TopXY, PlaneOffsetMm: 0, Direction: ExtrudeDirection.Positive))).Success);
            // Front rotor drive shaft boss protruding forward (-Y) out of nacelle front face (Y = -31..-53)
            Assert.True((await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(10.0, 53.0, CenterXMm: 0, CenterYMm: 18, Plane: PlaneReference.FrontXZ, PlaneOffsetMm: 0, Direction: ExtrudeDirection.Positive))).Success);
            // Bottom yaw collar mounting to tower
            Assert.True((await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(24.0, 12.0, CenterXMm: 0, CenterYMm: 0, Plane: PlaneReference.TopXY, PlaneOffsetMm: 0, Direction: ExtrudeDirection.Negative))).Success);
            await backend.SetMaterialAsync("Aluminum, 6061-T6");
            await backend.SetFaceStyleAsync(new FaceStyleRequest("Turbine_Nacelle_Blue", FaceStyleTarget.Body, Red: 0.16, Green: 0.34, Blue: 0.56));
            Assert.True((await backend.SaveDocumentAsync(nacellePath)).Success);
            await backend.CloseDocumentAsync(false);

            // --- Part 4: Tapered Tubular Tower & Bolted Baseplate ---
            string towerPath = Path.Combine(tmpDir, "turbine_tower.par");
            await backend.CreateNewPartAsync();
            var towerSections = new List<LoftSection>
            {
                new(PlaneOffsetMm: 8.0, ShapeType: "Circle", DiameterMm: 30.0),
                new(PlaneOffsetMm: 190.0, ShapeType: "Circle", DiameterMm: 18.0),
            };
            Assert.True((await backend.LoftProfilesAsync(new LoftRequest(PlaneReference.TopXY, towerSections))).Success);
            // Circular base flange + 6 circular-patterned anchor bolt holes
            Assert.True((await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(72.0, 8.0, Direction: ExtrudeDirection.Positive))).Success);
            var boltHole = await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(5.0, 10.0, CenterXMm: 27.0, CenterYMm: 0.0, Plane: PlaneReference.TopXY, PlaneOffsetMm: 8.0, Direction: ExtrudeDirection.Negative, IsCutout: true));
            Assert.True(boltHole.Success);
            Assert.True((await backend.CircularPatternAsync(new CircularPatternRequest([boltHole.FeatureName!], 6, 360.0, Plane: PlaneReference.TopXY))).Success);
            await backend.SetMaterialAsync("Iron, grey cast type 40");
            await backend.SetFaceStyleAsync(new FaceStyleRequest("Turbine_Tower_Steel", FaceStyleTarget.Body, Red: 0.62, Green: 0.66, Blue: 0.70));
            Assert.True((await backend.SaveDocumentAsync(towerPath)).Success);
            await backend.CloseDocumentAsync(false);

            // --- Part 5: Dedicated Grounded Rotor Shaft Pin (clean cylindrical axis for hub Axial mate) ---
            string shaftPath = Path.Combine(tmpDir, "turbine_shaft.par");
            await backend.CreateNewPartAsync();
            Assert.True((await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(10.0, 42.0, Direction: ExtrudeDirection.Positive))).Success);
            await backend.SetMaterialAsync("Stainless Steel, 316");
            await backend.SetFaceStyleAsync(new FaceStyleRequest("Turbine_Shaft_Chrome", FaceStyleTarget.Body, Red: 0.78, Green: 0.80, Blue: 0.83));
            Assert.True((await backend.SaveDocumentAsync(shaftPath)).Success);
            await backend.CloseDocumentAsync(false);

            // --- Assemble Complete 3-Blade Wind Turbine with Solver-Constrained Spinning Rotor ---
            string assyPath = Path.Combine(tmpDir, "wind_turbine.asm");
            await backend.CreateNewAssemblyAsync();
            var towerOcc = await backend.AddAssemblyOccurrenceAsync(towerPath, 0, 0, 0);
            var nacelleOcc = await backend.AddAssemblyOccurrenceAsync(nacellePath, 0, 0, 198);
            var shaftOcc = await backend.AddAssemblyOccurrenceAsync(shaftPath, 0, -30, 216);
            await backend.SetOccurrenceTransformAsync(shaftOcc.Name, 0, -30, 216, rotXDeg: 90, rotYDeg: 0, rotZDeg: 0);

            var hubOcc = await backend.AddAssemblyOccurrenceAsync(hubPath, 0, -45, 216);
            await backend.SetOccurrenceTransformAsync(hubOcc.Name, 0, -45, 216, rotXDeg: 90, rotYDeg: 0, rotZDeg: 0);

            // Place 3 twisted airfoil blades radially at 0°, 120°, 240° around the rotor hub
            var blade1 = await backend.AddAssemblyOccurrenceAsync(bladePath, 0, -54, 216);
            await backend.SetOccurrenceTransformAsync(blade1.Name, 0, -54, 216, rotXDeg: 0, rotYDeg: 0, rotZDeg: 0);
            var blade2 = await backend.AddAssemblyOccurrenceAsync(bladePath, 0, -54, 216);
            await backend.SetOccurrenceTransformAsync(blade2.Name, 0, -54, 216, rotXDeg: 0, rotYDeg: 120, rotZDeg: 0);
            var blade3 = await backend.AddAssemblyOccurrenceAsync(bladePath, 0, -54, 216);
            await backend.SetOccurrenceTransformAsync(blade3.Name, 0, -54, 216, rotXDeg: 0, rotYDeg: 240, rotZDeg: 0);

            // Constrain rotor hub coaxially to the grounded rotor shaft (FixedRotate = false => free spin about Y axis)
            Assert.True((await backend.AddAxialMateAsync(new AxialMateRequest(shaftOcc.Name, hubOcc.Name, FixedRotate: false, UngroundSecond: true))).Success);
            // Lock axial position along Y so rotor spins cleanly in-plane without sliding off the shaft
            Assert.True((await backend.AddAssemblyMateAsync(new AssemblyMateRequest(shaftOcc.Name, hubOcc.Name, "Planar", 1, 1, FlipAlignment: true))).Success);
            var planarRel = (await backend.ListAssemblyRelationsAsync()).Last(r => r.RelationType == "Planar");
            Assert.True((await backend.ManageAssemblyRelationAsync(planarRel.Index, AssemblyRelationAction.SetOffset, value: 15.0)).Success);

            // Unground all 3 blades and bind Hub + 3 Blades into one rigid rotating rotor via RigidSet!
            Assert.True((await backend.SetOccurrenceGroundedAsync(blade1.Name, false)).Success);
            Assert.True((await backend.SetOccurrenceGroundedAsync(blade2.Name, false)).Success);
            Assert.True((await backend.SetOccurrenceGroundedAsync(blade3.Name, false)).Success);
            Assert.True((await backend.AddRigidSetAsync([hubOcc.Name, blade1.Name, blade2.Name, blade3.Name])).Success);

            var occs = await backend.ListAssemblyOccurrencesAsync();
            Assert.Equal(7, occs.Count);

            Assert.True((await backend.SaveDocumentAsync(assyPath)).Success);
            await backend.SetCameraViewAsync(CameraPreset.Isometric);

            // Drive a solver-constrained 120° kinematic rotation sweep (exact 3-blade periodic symmetry!)
            string? turbineAnimDir = ResolveAnimFramesDir("advanced-02-wind-turbine");
            var beforeHub = await backend.GetOccurrenceTransformAsync(hubOcc.Name);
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
            Assert.True(sweep.Steps.Count >= 4);
            // Verify the first step actually rotated the hub+blades via Solid Edge's solver
            var midHub = sweep.Steps[sweep.Steps.Count / 2].TrackedTransforms.First(t => t.Name == hubOcc.Name);
            double midDelta = Math.Abs(midHub.RotXDeg - beforeHub.RotXDeg) + Math.Abs(midHub.RotYDeg - beforeHub.RotYDeg) + Math.Abs(midHub.RotZDeg - beforeHub.RotZDeg);
            Assert.True(midDelta > 20.0, $"Expected solver-constrained rotor to rotate visibly mid-sweep, got total Euler delta={midDelta:F2} deg.");

            var shot = await backend.CaptureViewportAsync(renderPath, 1280, 720);
            Assert.True(File.Exists(shot.OutputPath));
            Assert.True(shot.FileSizeBytes > 8000, $"Wind Turbine render unexpectedly small ({shot.FileSizeBytes} bytes).");
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
            LiveTestCleanup.DeleteDirectoryBestEffort(tmpDir);
        }
    }

    /// <summary>
    /// Advanced Tutorial #3: Edit the Wind Turbine (GeoCAM)
    /// Demonstrates Synchronous Direct Editing (G10: MoveToSynchronous, SyncMoveFaces,
    /// SyncRotateFaces, SyncRadiateFaces) + BlueSurf aerodynamic dorsal cowling on the
    /// Wind Turbine nacelle & hub, asserting exact geometric deltas and rendering the upgraded turbine.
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
            // --- Part 1: Upgraded Nacelle via Synchronous Direct Edits (G10) + BlueSurf Fairing ---
            string nacellePath = Path.Combine(tmpDir, "geocam_nacelle.par");
            await backend.CreateNewPartAsync();
            // Start with Ordered baseline nacelle block (38 x 86 x 36 mm, Y = -31..+55, Z = 0..36)
            Assert.True((await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(38, 86, 36, CenterXMm: 0, CenterYMm: 12, Plane: PlaneReference.TopXY, PlaneOffsetMm: 0, Direction: ExtrudeDirection.Positive))).Success);
            var bbBefore = await backend.GetBoundingBoxAsync();
            Assert.InRange(bbBefore.SizeYMm, 85.5, 86.5);

            // G10 Step 1: Convert Ordered nacelle to Synchronous mode
            var toSync = await backend.MoveToSynchronousAsync();
            Assert.True(toSync.Success, toSync.Message);

            // G10 Step 2: Synchronous Linear Move — stretch rear bulkhead (+Y face) by +22 mm for larger generator
            var rearFace = (await backend.QueryFacesAsync("Planar")).OrderByDescending(f => f.CenterMm.Y).First();
            var moveRes = await backend.SyncMoveFacesAsync(new SyncMoveFacesRequest([rearFace.Index], 0, 1, 0, 22.0));
            Assert.True(moveRes.Success, moveRes.Message);
            var bbAfterMove = await backend.GetBoundingBoxAsync();
            Assert.InRange(bbAfterMove.SizeYMm, 107.5, 108.5); // 86 + 22 = 108 mm exact!

            // G10 Step 3: Synchronous Rotate — tilt top nacelle roof face by 8 deg for aerodynamic wake slope
            var topFace = (await backend.QueryFacesAsync("Planar")).OrderByDescending(f => f.CenterMm.Z).First();
            var rotRes = await backend.SyncRotateFacesAsync(new SyncRotateFacesRequest(
                [topFace.Index],
                AxisStartMm: new Point3D(-19, 23, 36),
                AxisEndMm: new Point3D(19, 23, 36),
                AngleDeg: 8.0));
            Assert.True(rotRes.Success, rotRes.Message);
            var bbAfterRot = await backend.GetBoundingBoxAsync();
            Assert.True(bbAfterRot.MaxMm.Z > 42.0, $"Expected tilted nacelle roof MaxZ > 42 mm, got {bbAfterRot.MaxMm.Z:F2} mm.");

            // Advanced Surfacing: Add smooth BlueSurf aerodynamic dorsal cowling over the upgraded nacelle
            var fairingSections = new List<LoftSection>
            {
                new(PlaneOffsetMm: -20.0, ShapeType: "Ellipse", WidthMm: 22.0, DepthMm: 10.0, CenterXMm: 0, CenterYMm: 44.0),
                new(PlaneOffsetMm: 20.0, ShapeType: "Ellipse", WidthMm: 30.0, DepthMm: 14.0, CenterXMm: 0, CenterYMm: 47.0),
                new(PlaneOffsetMm: 65.0, ShapeType: "Ellipse", WidthMm: 18.0, DepthMm: 8.0, CenterXMm: 0, CenterYMm: 41.0),
            };
            var blueSurf = await backend.CreateBlueSurfAsync(new BlueSurfRequest(fairingSections, PlaneReference.FrontXZ, WantEndCaps: true));
            Assert.True(blueSurf.Success, blueSurf.Message);

            await backend.SetMaterialAsync("Aluminum, 6061-T6");
            await backend.SetFaceStyleAsync(new FaceStyleRequest("GeoCAM_Nacelle_Teal", FaceStyleTarget.Body, Red: 0.06, Green: 0.48, Blue: 0.56));
            Assert.True((await backend.SaveDocumentAsync(nacellePath)).Success);
            await backend.CloseDocumentAsync(false);

            // --- Part 2: Upgraded Rotor Hub via Synchronous Radiate (G10) ---
            string hubPath = Path.Combine(tmpDir, "geocam_hub.par");
            await backend.CreateNewPartAsync();
            Assert.True((await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(36.0, 26.0, Direction: ExtrudeDirection.Positive))).Success);
            Assert.True((await backend.MoveToSynchronousAsync()).Success);

            // G10 Step 4: Synchronous Radiate — expand hub outer cylinder radius by +4.0 mm (Ø36 -> Ø44 mm)
            var cylFace = (await backend.QueryFacesAsync("Cylindrical")).First();
            var radRes = await backend.SyncRadiateFacesAsync(new SyncRadiateFacesRequest([cylFace.Index], DeltaRadiusMm: 4.0));
            Assert.True(radRes.Success, radRes.Message);
            var hubBb = await backend.GetBoundingBoxAsync();
            Assert.InRange(hubBb.SizeXMm, 43.5, 44.5); // Ø36 + 2*4 = Ø44 mm exact!

            await backend.SetMaterialAsync("Stainless Steel, 316");
            await backend.SetFaceStyleAsync(new FaceStyleRequest("GeoCAM_Hub_Gold", FaceStyleTarget.Body, Red: 0.86, Green: 0.64, Blue: 0.14));
            Assert.True((await backend.SaveDocumentAsync(hubPath)).Success);
            await backend.CloseDocumentAsync(false);

            // --- Part 3: Upgraded High-Aspect Twisted Airfoil Blade (155 mm span) ---
            string bladePath = Path.Combine(tmpDir, "geocam_blade.par");
            await backend.CreateNewPartAsync();
            var bladeSections = new List<LoftSection>
            {
                new(PlaneOffsetMm: 10.0, ShapeType: "Spline", PolygonPointsMm: BuildAirfoilSection(26.0, 0.21, 24.0)),
                new(PlaneOffsetMm: 55.0, ShapeType: "Spline", PolygonPointsMm: BuildAirfoilSection(21.0, 0.16, 14.0)),
                new(PlaneOffsetMm: 110.0, ShapeType: "Spline", PolygonPointsMm: BuildAirfoilSection(14.0, 0.12, 7.0)),
                new(PlaneOffsetMm: 155.0, ShapeType: "Spline", PolygonPointsMm: BuildAirfoilSection(7.5, 0.09, 2.0)),
            };
            Assert.True((await backend.LoftProfilesAsync(new LoftRequest(PlaneReference.TopXY, bladeSections))).Success);
            Assert.True((await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(12.0, 14.0, Direction: ExtrudeDirection.Positive))).Success);
            await backend.SetMaterialAsync("Aluminum, 6061-T6");
            await backend.SetFaceStyleAsync(new FaceStyleRequest("GeoCAM_Blade_Ivory", FaceStyleTarget.Body, Red: 0.95, Green: 0.96, Blue: 0.98));
            Assert.True((await backend.SaveDocumentAsync(bladePath)).Success);
            await backend.CloseDocumentAsync(false);

            // --- Part 4: Tower ---
            string towerPath = Path.Combine(tmpDir, "geocam_tower.par");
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
            string shaftPath = Path.Combine(tmpDir, "geocam_shaft.par");
            await backend.CreateNewPartAsync();
            Assert.True((await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(10.0, 42.0, Direction: ExtrudeDirection.Positive))).Success);
            await backend.SetMaterialAsync("Stainless Steel, 316");
            await backend.SetFaceStyleAsync(new FaceStyleRequest("GeoCAM_Shaft_Chrome", FaceStyleTarget.Body, Red: 0.78, Green: 0.80, Blue: 0.83));
            Assert.True((await backend.SaveDocumentAsync(shaftPath)).Success);
            await backend.CloseDocumentAsync(false);

            // --- Assemble Upgraded GeoCAM Wind Turbine with Solver-Constrained Spinning Rotor ---
            string assyPath = Path.Combine(tmpDir, "geocam_wind_turbine.asm");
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

            // Constrain upgraded gold rotor hub coaxially to grounded shaft (FixedRotate = false) + Planar axial lock + RigidSet with 3 blades
            Assert.True((await backend.AddAxialMateAsync(new AxialMateRequest(shaftOcc.Name, hubOcc.Name, FixedRotate: false, UngroundSecond: true))).Success);
            Assert.True((await backend.AddAssemblyMateAsync(new AssemblyMateRequest(shaftOcc.Name, hubOcc.Name, "Planar", 1, 1, FlipAlignment: true))).Success);
            var planarRel = (await backend.ListAssemblyRelationsAsync()).Last(r => r.RelationType == "Planar");
            Assert.True((await backend.ManageAssemblyRelationAsync(planarRel.Index, AssemblyRelationAction.SetOffset, value: 9.0)).Success);

            Assert.True((await backend.SetOccurrenceGroundedAsync(b1.Name, false)).Success);
            Assert.True((await backend.SetOccurrenceGroundedAsync(b2.Name, false)).Success);
            Assert.True((await backend.SetOccurrenceGroundedAsync(b3.Name, false)).Success);
            Assert.True((await backend.AddRigidSetAsync([hubOcc.Name, b1.Name, b2.Name, b3.Name])).Success);

            var occs = await backend.ListAssemblyOccurrencesAsync();
            Assert.Equal(7, occs.Count);

            Assert.True((await backend.SaveDocumentAsync(assyPath)).Success);
            await backend.SetCameraViewAsync(CameraPreset.Isometric);

            // Drive solver-constrained 120° kinematic rotation sweep of upgraded GeoCAM rotor
            string? geocamAnimDir = ResolveAnimFramesDir("advanced-03-geocam-wind-turbine-edit");
            var beforeHub = await backend.GetOccurrenceTransformAsync(hubOcc.Name);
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
            var midHub = sweep.Steps[sweep.Steps.Count / 2].TrackedTransforms.First(t => t.Name == hubOcc.Name);
            double midDelta = Math.Abs(midHub.RotXDeg - beforeHub.RotXDeg) + Math.Abs(midHub.RotYDeg - beforeHub.RotYDeg) + Math.Abs(midHub.RotZDeg - beforeHub.RotZDeg);
            Assert.True(midDelta > 20.0, $"Expected solver-constrained GeoCAM rotor to rotate visibly mid-sweep, got total Euler delta={midDelta:F2} deg.");

            var shot = await backend.CaptureViewportAsync(renderPath, 1280, 720);
            Assert.True(File.Exists(shot.OutputPath));
            Assert.True(shot.FileSizeBytes > 8000, $"GeoCAM Wind Turbine render unexpectedly small ({shot.FileSizeBytes} bytes).");
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
            LiveTestCleanup.DeleteDirectoryBestEffort(tmpDir);
        }
    }
}
