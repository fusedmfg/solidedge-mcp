using System.Reflection;
using CadMcp.Core.Models;
using CadMcp.Server.Tools;
using CadMcp.SolidEdge;
using ModelContextProtocol.Server;
using Xunit;

namespace CadMcp.Tests;

[Collection("SolidEdgeLive")]
public sealed class Tier6Tests
{
    // === Unit tests (always run, headless) ===

    [Fact]
    public void ServerAssembly_ExposesAllExpectedTier6Tools()
    {
        var toolNames = typeof(AssemblyTools).Assembly
            .GetTypes()
            .Where(t => t.GetCustomAttribute<McpServerToolTypeAttribute>() is not null)
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
            .Select(m => m.GetCustomAttribute<McpServerToolAttribute>()?.Name)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .ToHashSet(StringComparer.Ordinal);

        string[] expectedTier6 =
        [
            // Issue #1: Assembly Mates & Kinematics
            "cad_add_gear_mate", "cad_add_axial_offset_mate", "cad_add_angular_mate",
            "cad_add_tangent_mate", "cad_add_point_mate", "cad_add_center_plane_mate",
            "cad_add_coordinate_system_mate", "cad_add_rigid_set",
            "cad_list_assembly_relations", "cad_manage_assembly_relation",
            "cad_drag_component", "cad_kinematic_sweep",
            // Issue #2: Surfacing & 3D Curves
            "cad_extend_surface", "cad_intersect_surfaces", "cad_split_curve",
            "cad_create_intersection_curve", "cad_create_derived_curve",
            "cad_create_cross_curve", "cad_create_isocline_curve",
            // Issue #3: Draft Symbols & Bend Table
            "cad_add_weld_symbol", "cad_add_datum_target",
            "cad_add_edge_condition_symbol", "cad_add_draft_bend_table",
            // Issue #27: 3D PMI & MBD Authoring
            "cad_add_pmi_dimension", "cad_add_pmi_feature_control_frame",
            "cad_add_pmi_datum_frame", "cad_add_pmi_callout",
            "cad_add_pmi_surface_finish", "cad_add_pmi_weld_symbol"
        ];

        foreach (string name in expectedTier6)
            Assert.Contains(name, toolNames);

        Assert.True(toolNames.Count >= 169, $"Expected at least 169 MCP tools, found {toolNames.Count}.");
    }

    [Theory]
    [InlineData("RotaryRotary", GearMateType.RotaryRotary)]
    [InlineData("rotarylinear", GearMateType.RotaryLinear)]
    [InlineData("LinearLinear", GearMateType.LinearLinear)]
    public void EnumParser_GearMateType_Valid(string raw, GearMateType expected) =>
        Assert.Equal(expected, EnumParser.ParseStrict<GearMateType>(raw, "gearType"));

    [Theory]
    [InlineData("Linear", ExtendSurfaceType.Linear)]
    [InlineData("natural", ExtendSurfaceType.Natural)]
    [InlineData("ConstantRadiusArc", ExtendSurfaceType.ConstantRadiusArc)]
    public void EnumParser_ExtendSurfaceType_Valid(string raw, ExtendSurfaceType expected) =>
        Assert.Equal(expected, EnumParser.ParseStrict<ExtendSurfaceType>(raw, "extensionType"));

    [Theory]
    [InlineData("Fillet", WeldSymbolType.Fillet)]
    [InlineData("vgroove", WeldSymbolType.VGroove)]
    [InlineData("Bevel", WeldSymbolType.Bevel)]
    public void EnumParser_WeldSymbolType_Valid(string raw, WeldSymbolType expected) =>
        Assert.Equal(expected, EnumParser.ParseStrict<WeldSymbolType>(raw, "topType"));

    [Theory]
    [InlineData("Rotation", DragComponentMode.Rotation)]
    [InlineData("translation", DragComponentMode.Translation)]
    public void EnumParser_DragComponentMode_Valid(string raw, DragComponentMode expected) =>
        Assert.Equal(expected, EnumParser.ParseStrict<DragComponentMode>(raw, "mode"));

    [Theory]
    [InlineData("NumberOfTeeth", GearRatioType.NumberOfTeeth)]
    [InlineData("numberofturns", GearRatioType.NumberOfTurns)]
    public void EnumParser_GearRatioType_Valid(string raw, GearRatioType expected) =>
        Assert.Equal(expected, EnumParser.ParseStrict<GearRatioType>(raw, "ratioType"));

    [Theory]
    [InlineData("StartPoint", PointMateKeyPoint.StartPoint)]
    [InlineData("midpoint", PointMateKeyPoint.MidPoint)]
    [InlineData("EndPoint", PointMateKeyPoint.EndPoint)]
    [InlineData("centerpoint", PointMateKeyPoint.CenterPoint)]
    public void EnumParser_PointMateKeyPoint_Valid(string raw, PointMateKeyPoint expected) =>
        Assert.Equal(expected, EnumParser.ParseStrict<PointMateKeyPoint>(raw, "keyPoint"));

    [Theory]
    [InlineData("Composite", DerivedCurveType.Composite)]
    [InlineData("curve", DerivedCurveType.Curve)]
    public void EnumParser_DerivedCurveType_Valid(string raw, DerivedCurveType expected) =>
        Assert.Equal(expected, EnumParser.ParseStrict<DerivedCurveType>(raw, "curveType"));

    [Theory]
    [InlineData("Left", IsoclineDirection.Left)]
    [InlineData("right", IsoclineDirection.Right)]
    public void EnumParser_IsoclineDirection_Valid(string raw, IsoclineDirection expected) =>
        Assert.Equal(expected, EnumParser.ParseStrict<IsoclineDirection>(raw, "direction"));

    [Theory]
    [InlineData("Regular", DatumTargetType.Regular)]
    [InlineData("movable", DatumTargetType.Movable)]
    [InlineData("AlignedMovable", DatumTargetType.AlignedMovable)]
    public void EnumParser_DatumTargetType_Valid(string raw, DatumTargetType expected) =>
        Assert.Equal(expected, EnumParser.ParseStrict<DatumTargetType>(raw, "targetType"));

    [Fact]
    public void EnumParser_Tier6_RejectsInvalidValues()
    {
        Assert.Throws<ArgumentException>(() => EnumParser.ParseStrict<GearMateType>("Helical", "gearType"));
        Assert.Throws<ArgumentException>(() => EnumParser.ParseStrict<ExtendSurfaceType>("Parabolic", "extensionType"));
        Assert.Throws<ArgumentException>(() => EnumParser.ParseStrict<WeldSymbolType>("Laser", "topType"));
        Assert.Throws<ArgumentException>(() => EnumParser.ParseStrict<DragComponentMode>("Shear", "mode"));
        Assert.Throws<ArgumentException>(() => EnumParser.ParseStrict<AssemblyRelationAction>("Explode", "action"));
    }

    // === Live Solid Edge 2026 Integration Tests & Flagship Showcases ===

    [Fact]
    [Trait("Category", "Live")]
    public async Task Live_Showcase_SynchronizedGearTrain_CoupledRotationAndFrames()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("SOLIDEDGE_LIVE_TESTS"), "1", StringComparison.Ordinal))
            return;
        string tmpDir = Path.Combine(Path.GetTempPath(), $"se_t6_geartrain_{Guid.NewGuid():N}");
        string? showcaseRoot = Environment.GetEnvironmentVariable("SOLIDEDGE_SHOWCASE_DIR");
        bool isShowcase = !string.IsNullOrWhiteSpace(showcaseRoot);
        string framesDir = isShowcase ? Path.Combine(showcaseRoot!, "gear-train") : Path.Combine(tmpDir, "frames");
        int frameSteps = isShowcase ? 18 : 6;
        int frameW = isShowcase ? 1280 : 800;
        int frameH = isShowcase ? 720 : 600;
        Directory.CreateDirectory(tmpDir);
        Directory.CreateDirectory(framesDir);
        await using var backend = LiveTestBackendFactory.Create();
        await backend.ConnectAsync(launchIfNotRunning: true, visible: true);

        try
        {
            // 3-Stage Compound Spur Gearbox Assembly (ISO m=2.0):
            //   Gear 1 (24T, D=48mm) at X=-42mm -> Gear 2 (18T, D=36mm) at X=0mm -> Gear 3 (12T, D=24mm) at X=+30mm
            //   Center distances: (48+36)/2 = 42mm, (36+24)/2 = 30mm
            string basePath = Path.Combine(tmpDir, "gearbox_baseplate.par");
            string shaftPath = Path.Combine(tmpDir, "stepped_shaft.par");
            string gear24Path = Path.Combine(tmpDir, "gear_24T_brass.par");
            string gear18Path = Path.Combine(tmpDir, "gear_18T_alum.par");
            string gear12Path = Path.Combine(tmpDir, "gear_12T_steel.par");

            // 1. Machined Cast-Iron Gearbox Baseplate (140x84x10mm + 3 raised bearing bosses + 4 corner M6 bolt holes + shaft bores)
            await backend.CreateNewPartAsync();
            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(WidthMm: 140.0, DepthMm: 84.0, HeightMm: 10.0, CenterXMm: -6.0, CenterYMm: 0.0));
            foreach (double sx in new[] { -42.0, 0.0, 30.0 })
            {
                await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(DiameterMm: 22.0, HeightMm: 6.0, CenterXMm: sx, CenterYMm: 0.0, PlaneOffsetMm: 10.0));
                await backend.CreateHoleAsync(new HoleRequest(CenterXMm: sx, CenterYMm: 0.0, DiameterMm: 10.0, DepthMm: 20.0, ThroughAll: true));
            }
            foreach (var (bx, by) in new[] { (-64.0, -30.0), (-64.0, 30.0), (52.0, -30.0), (52.0, 30.0) })
                await backend.CreateHoleAsync(new HoleRequest(CenterXMm: bx, CenterYMm: by, DiameterMm: 6.6, DepthMm: 12.0, ThroughAll: true));
            await backend.SetMaterialAsync("Iron, grey cast type 40");
            await backend.SaveDocumentAsync(basePath);
            await backend.CloseDocumentAsync(false);

            // 2. Stepped Hardened Steel Shaft (flanged collar + precision Ø10mm journal)
            await backend.CreateNewPartAsync();
            await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(DiameterMm: 16.0, HeightMm: 6.0));
            await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(DiameterMm: 10.0, HeightMm: 34.0, PlaneOffsetMm: 6.0));
            await backend.SetMaterialAsync("Stainless Steel, 316");
            await backend.SaveDocumentAsync(shaftPath);
            await backend.CloseDocumentAsync(false);

            // 3. 24T Input Spur Gear (Yellow Brass, raised hub boss + 6 circularly patterned lightening holes)
            await backend.CreateNewPartAsync();
            await backend.CreateGearFeatureAsync(new GearFeatureRequest("ISO", Teeth: 24, ModuleOrDP: 2.0, FaceWidthMm: 12.0, BoreDiameterMm: 10.0));
            await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(DiameterMm: 20.0, HeightMm: 4.0, PlaneOffsetMm: 12.0));
            await backend.CreateHoleAsync(new HoleRequest(CenterXMm: 0.0, CenterYMm: 0.0, DiameterMm: 10.0, DepthMm: 20.0, ThroughAll: true));
            for (int k = 0; k < 6; k++)
            {
                double rad = k * Math.PI / 3.0;
                await backend.CreateHoleAsync(new HoleRequest(
                    CenterXMm: Math.Round(15.5 * Math.Cos(rad), 3),
                    CenterYMm: Math.Round(15.5 * Math.Sin(rad), 3),
                    DiameterMm: 5.5, DepthMm: 14.0, ThroughAll: true));
            }
            await backend.SetMaterialAsync("Brass, yellow brass");
            await backend.SaveDocumentAsync(gear24Path);
            await backend.CloseDocumentAsync(false);

            // 4. 18T Idler Spur Gear (6061-T6 Aluminum, raised hub boss)
            await backend.CreateNewPartAsync();
            await backend.CreateGearFeatureAsync(new GearFeatureRequest("ISO", Teeth: 18, ModuleOrDP: 2.0, FaceWidthMm: 12.0, BoreDiameterMm: 10.0));
            await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(DiameterMm: 18.0, HeightMm: 4.0, PlaneOffsetMm: 12.0));
            await backend.CreateHoleAsync(new HoleRequest(CenterXMm: 0.0, CenterYMm: 0.0, DiameterMm: 10.0, DepthMm: 20.0, ThroughAll: true));
            await backend.SetMaterialAsync("Aluminum, 6061-T6");
            await backend.SaveDocumentAsync(gear18Path);
            await backend.CloseDocumentAsync(false);

            // 5. 12T Output Spur Pinion (316 Stainless Steel, raised hub boss)
            await backend.CreateNewPartAsync();
            await backend.CreateGearFeatureAsync(new GearFeatureRequest("ISO", Teeth: 12, ModuleOrDP: 2.0, FaceWidthMm: 12.0, BoreDiameterMm: 10.0));
            await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(DiameterMm: 15.0, HeightMm: 4.0, PlaneOffsetMm: 12.0));
            await backend.CreateHoleAsync(new HoleRequest(CenterXMm: 0.0, CenterYMm: 0.0, DiameterMm: 10.0, DepthMm: 20.0, ThroughAll: true));
            await backend.SetMaterialAsync("Stainless Steel, 316");
            await backend.SaveDocumentAsync(gear12Path);
            await backend.CloseDocumentAsync(false);

            // 6. Assemble Gearbox: grounded baseplate + 3 grounded stepped shafts + 3 meshing gears seated at Z=16mm
            await backend.CreateNewAssemblyAsync();
            var basePlate = await backend.AddAssemblyOccurrenceAsync(basePath, 0, 0, 0);
            var shaft1 = await backend.AddAssemblyOccurrenceAsync(shaftPath, -42.0, 0, 4.0);
            var shaft2 = await backend.AddAssemblyOccurrenceAsync(shaftPath, 0.0, 0, 4.0);
            var shaft3 = await backend.AddAssemblyOccurrenceAsync(shaftPath, 30.0, 0, 4.0);
            var g24 = await backend.AddAssemblyOccurrenceAsync(gear24Path, -25.0, 20.0, 16.0);
            var g18 = await backend.AddAssemblyOccurrenceAsync(gear18Path, 15.0, 20.0, 16.0);
            var g12 = await backend.AddAssemblyOccurrenceAsync(gear12Path, 45.0, 20.0, 16.0);

            // Axial mates (FixedRotate=false) onto the 3 stepped shafts + planar Z alignment at Z=16mm
            await backend.AddAxialMateAsync(new AxialMateRequest(shaft1.Name, g24.Name, 0, 0, false, UngroundSecond: true, FixedRotate: false));
            await backend.AddAxialMateAsync(new AxialMateRequest(shaft2.Name, g18.Name, 0, 0, false, UngroundSecond: true, FixedRotate: false));
            await backend.AddAxialMateAsync(new AxialMateRequest(shaft3.Name, g12.Name, 0, 0, false, UngroundSecond: true, FixedRotate: false));

            // Dual coupled gear mates: 24T -> 18T (4:3 counter-rotation) and 18T -> 12T (3:2 counter-rotation => overall 2:1!)
            var gm1 = await backend.AddGearMateAsync(new GearMateRequest(g24.Name, g18.Name, Ratio1: 24.0, Ratio2: 18.0, Flip: true, UnlockAxialRotation: true));
            var gm2 = await backend.AddGearMateAsync(new GearMateRequest(g18.Name, g12.Name, Ratio1: 18.0, Ratio2: 12.0, Flip: true, UnlockAxialRotation: true));
            Assert.True(gm1.Success);
            Assert.True(gm2.Success);

            await backend.SetCameraViewAsync(CameraPreset.Isometric);

            var before24 = await backend.GetOccurrenceTransformAsync(g24.Name);
            var before18 = await backend.GetOccurrenceTransformAsync(g18.Name);
            var before12 = await backend.GetOccurrenceTransformAsync(g12.Name);

            // 7. Drive the 24T brass input gear by 30 deg (18T counter-rotates 40 deg, 12T co-rotates 60 deg = 2:1 overall!)
            var sweep = await backend.KinematicSweepAsync(new KinematicSweepRequest(
                g24.Name,
                DragComponentMode.Rotation,
                TotalAmount: 30.0,
                Steps: frameSteps,
                DirectionX: 0, DirectionY: 0, DirectionZ: 1,
                TrackedOccurrences: [g24.Name, g18.Name, g12.Name],
                DetectInterference: false,
                StopOnCollision: false,
                CaptureFramesDirectory: framesDir,
                FrameWidth: frameW,
                FrameHeight: frameH));

            Assert.Equal(frameSteps, sweep.CompletedSteps);
            Assert.Equal(frameSteps, sweep.Steps.Count);

            foreach (var step in sweep.Steps)
            {
                Assert.False(string.IsNullOrWhiteSpace(step.CapturedFramePath));
                Assert.True(File.Exists(step.CapturedFramePath!));
                Assert.True(new FileInfo(step.CapturedFramePath!).Length > 8000,
                    $"Expected non-blank PNG frame at {step.CapturedFramePath}, got {new FileInfo(step.CapturedFramePath!).Length} bytes.");
            }

            // Verify exact 3-stage compound gear train kinematics:
            //   24T: ~30 deg, 18T: ~40 deg (opposite sign), 12T: ~60 deg (same sign as 24T, 2:1 ratio!)
            var after24 = await backend.GetOccurrenceTransformAsync(g24.Name);
            var after18 = await backend.GetOccurrenceTransformAsync(g18.Name);
            var after12 = await backend.GetOccurrenceTransformAsync(g12.Name);
            double dRot24 = NormalizeAngleDeltaDeg(after24.RotZDeg - before24.RotZDeg);
            double dRot18 = NormalizeAngleDeltaDeg(after18.RotZDeg - before18.RotZDeg);
            double dRot12 = NormalizeAngleDeltaDeg(after12.RotZDeg - before12.RotZDeg);

            Assert.InRange(Math.Abs(dRot24), 25.0, 35.0);
            Assert.InRange(Math.Abs(dRot18), 35.0, 45.0);
            Assert.InRange(Math.Abs(dRot12), 55.0, 65.0);
            Assert.True(dRot24 * dRot18 < 0, $"Expected 24T & 18T counter-rotation, got dRot24={dRot24:F2}, dRot18={dRot18:F2}.");
            Assert.True(dRot18 * dRot12 < 0, $"Expected 18T & 12T counter-rotation, got dRot18={dRot18:F2}, dRot12={dRot12:F2}.");
            Assert.InRange(Math.Abs(dRot12) / Math.Abs(dRot24), 1.90, 2.10);
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
            LiveTestCleanup.DeleteDirectoryBestEffort(tmpDir);
        }
    }

    [Fact]
    [Trait("Category", "Live")]
    public async Task Live_Showcase_ArticulatedRoboticArm_SweepAndCollisionDetection()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("SOLIDEDGE_LIVE_TESTS"), "1", StringComparison.Ordinal))
            return;
        string tmpDir = Path.Combine(Path.GetTempPath(), $"se_t6_robotarm_{Guid.NewGuid():N}");
        string? showcaseRoot = Environment.GetEnvironmentVariable("SOLIDEDGE_SHOWCASE_DIR");
        bool isShowcase = !string.IsNullOrWhiteSpace(showcaseRoot);
        string framesDir = isShowcase ? Path.Combine(showcaseRoot!, "robotic-arm") : Path.Combine(tmpDir, "frames");
        int frameSteps = isShowcase ? 18 : 6;
        int frameW = isShowcase ? 1280 : 800;
        int frameH = isShowcase ? 720 : 600;
        Directory.CreateDirectory(tmpDir);
        Directory.CreateDirectory(framesDir);
        await using var backend = LiveTestBackendFactory.Create();
        await backend.ConnectAsync(launchIfNotRunning: true, visible: true);

        try
        {
            string basePath = Path.Combine(tmpDir, "robot_pedestal.par");
            string lowerArmPath = Path.Combine(tmpDir, "lower_arm_link.par");
            string forearmPath = Path.Combine(tmpDir, "forearm_gripper.par");
            string guardPostPath = Path.Combine(tmpDir, "workcell_guard_post.par");

            // 1. Machined Cast-Iron Robot Pedestal & Turret (Ø96mm 6-bolt base flange + Ø52mm turret + Ø20mm shoulder shaft)
            await backend.CreateNewPartAsync();
            await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(DiameterMm: 96.0, HeightMm: 10.0));
            for (int k = 0; k < 6; k++)
            {
                double rad = k * Math.PI / 3.0;
                await backend.CreateHoleAsync(new HoleRequest(
                    CenterXMm: Math.Round(38.0 * Math.Cos(rad), 3),
                    CenterYMm: Math.Round(38.0 * Math.Sin(rad), 3),
                    DiameterMm: 8.5, DepthMm: 12.0, ThroughAll: true));
            }
            await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(DiameterMm: 52.0, HeightMm: 22.0, PlaneOffsetMm: 10.0));
            await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(DiameterMm: 20.0, HeightMm: 22.0, PlaneOffsetMm: 32.0));
            var pedCyls = await backend.QueryFacesAsync("Cylindrical");
            int pedShaftFaceIdx = pedCyls.First(f => f.MaxMm.Z > 45.0).Index;
            await backend.SetMaterialAsync("Iron, grey cast type 40");
            await backend.SaveDocumentAsync(basePath);
            await backend.CloseDocumentAsync(false);

            // 2. Sculpted Lower Arm Link (Yellow Brass: dog-bone bosses Ø36/Ø32mm, lightening slot, shoulder bore + elbow pivot pin)
            await backend.CreateNewPartAsync();
            await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(DiameterMm: 36.0, HeightMm: 14.0, CenterXMm: 0.0, CenterYMm: 0.0));
            await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(DiameterMm: 32.0, HeightMm: 14.0, CenterXMm: 85.0, CenterYMm: 0.0));
            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(WidthMm: 85.0, DepthMm: 24.0, HeightMm: 14.0, CenterXMm: 42.5, CenterYMm: 0.0));
            await backend.ExtrudeSlotAsync(new ExtrudeSlotRequest(new Point2D(25.5, 0.0), new Point2D(59.5, 0.0), SlotWidthMm: 10.0, DepthMm: 16.0, IsCutout: true));
            await backend.CreateHoleAsync(new HoleRequest(CenterXMm: 0.0, CenterYMm: 0.0, DiameterMm: 20.0, DepthMm: 16.0, ThroughAll: true));
            await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(DiameterMm: 16.0, HeightMm: 20.0, CenterXMm: 85.0, CenterYMm: 0.0, PlaneOffsetMm: 14.0));
            var armCyls = await backend.QueryFacesAsync("Cylindrical");
            int armShoulderBoreFaceIdx = armCyls.First(f =>
                Math.Abs(f.CenterMm.X) < 1.0 &&
                Math.Abs(f.CenterMm.Y) < 1.0 &&
                (f.MaxMm.X - f.MinMm.X) < 25.0).Index;
            await backend.SetMaterialAsync("Brass, yellow brass");
            await backend.SaveDocumentAsync(lowerArmPath);
            await backend.CloseDocumentAsync(false);

            // 3. Sculpted Forearm Link + Integrated 2-Finger Parallel Gripper (6061-T6 Aluminum)
            await backend.CreateNewPartAsync();
            await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(DiameterMm: 28.0, HeightMm: 12.0, CenterXMm: 0.0, CenterYMm: 0.0));
            await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(DiameterMm: 24.0, HeightMm: 12.0, CenterXMm: 65.0, CenterYMm: 0.0));
            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(WidthMm: 65.0, DepthMm: 18.0, HeightMm: 12.0, CenterXMm: 32.5, CenterYMm: 0.0));
            await backend.ExtrudeSlotAsync(new ExtrudeSlotRequest(new Point2D(20.5, 0.0), new Point2D(44.5, 0.0), SlotWidthMm: 7.0, DepthMm: 14.0, IsCutout: true));
            // Parallel 2-finger mechanical gripper jaws at wrist (X = 65..95mm, Y = ±11mm)
            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(WidthMm: 10.0, DepthMm: 32.0, HeightMm: 12.0, CenterXMm: 72.0, CenterYMm: 0.0));
            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(WidthMm: 24.0, DepthMm: 6.0, HeightMm: 10.0, CenterXMm: 88.0, CenterYMm: 11.0, PlaneOffsetMm: 1.0));
            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(WidthMm: 24.0, DepthMm: 6.0, HeightMm: 10.0, CenterXMm: 88.0, CenterYMm: -11.0, PlaneOffsetMm: 1.0));
            await backend.CreateHoleAsync(new HoleRequest(CenterXMm: 0.0, CenterYMm: 0.0, DiameterMm: 16.0, DepthMm: 14.0, ThroughAll: true));
            await backend.SetMaterialAsync("Aluminum, 6061-T6");
            await backend.SaveDocumentAsync(forearmPath);
            await backend.CloseDocumentAsync(false);

            // 4. Flanged Workcell Guard Post (316 Stainless Steel: bolted circular base + Ø22x80mm column)
            await backend.CreateNewPartAsync();
            await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(DiameterMm: 46.0, HeightMm: 8.0));
            for (int k = 0; k < 4; k++)
            {
                double rad = k * Math.PI / 2.0 + Math.PI / 4.0;
                await backend.CreateHoleAsync(new HoleRequest(
                    CenterXMm: Math.Round(17.0 * Math.Cos(rad), 3),
                    CenterYMm: Math.Round(17.0 * Math.Sin(rad), 3),
                    DiameterMm: 5.5, DepthMm: 10.0, ThroughAll: true));
            }
            await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(DiameterMm: 22.0, HeightMm: 72.0, PlaneOffsetMm: 8.0));
            await backend.SetMaterialAsync("Stainless Steel, 316");
            await backend.SaveDocumentAsync(guardPostPath);
            await backend.CloseDocumentAsync(false);

            // 5. Assemble Multi-Joint Articulated Robot Workcell
            await backend.CreateNewAssemblyAsync();
            var pedestal = await backend.AddAssemblyOccurrenceAsync(basePath, 0, 0, 0);
            var lowerArm = await backend.AddAssemblyOccurrenceAsync(lowerArmPath, 25.0, 25.0, 32.0);
            var forearm = await backend.AddAssemblyOccurrenceAsync(forearmPath, 100.0, 25.0, 46.0);

            // Mate lower arm Ø20mm shoulder bore to pedestal Ø20mm turret shaft (revolute Z joint, FixedRotate=false)
            await backend.AddAxialMateAsync(new AxialMateRequest(
                pedestal.Name, lowerArm.Name, pedShaftFaceIdx, armShoulderBoreFaceIdx,
                false, UngroundSecond: true, FixedRotate: false));

            // Unground forearm+gripper, pose it at the lower arm's elbow pivot (X=85mm) with a 35-deg bend, and bind as articulated assembly!
            await backend.SetOccurrenceGroundedAsync(forearm.Name, false);
            var lowerT = await backend.GetOccurrenceTransformAsync(lowerArm.Name);
            double armRad = lowerT.RotZDeg * Math.PI / 180.0;
            double elbowX = lowerT.OriginMm.X + 85.0 * Math.Cos(armRad);
            double elbowY = lowerT.OriginMm.Y + 85.0 * Math.Sin(armRad);
            await backend.SetOccurrenceTransformAsync(forearm.Name, elbowX, elbowY, lowerT.OriginMm.Z + 14.0, 0, 0, lowerT.RotZDeg + 35.0);
            await backend.AddRigidSetAsync([lowerArm.Name, forearm.Name]);

            // Place flanged workcell guard post in the swept path of the forearm + gripper jaws (r = 148mm, +70 deg from start)
            double postRad = (lowerT.RotZDeg + 70.0) * Math.PI / 180.0;
            var guardPost = await backend.AddAssemblyOccurrenceAsync(
                guardPostPath,
                Math.Round(148.0 * Math.Cos(postRad), 3),
                Math.Round(148.0 * Math.Sin(postRad), 3),
                0.0);

            await backend.SetCameraViewAsync(CameraPreset.Isometric);

            // 6. Sweep shoulder joint 90 deg CCW across foreground toward the guard post with live per-step 3D interference detection!
            var sweep = await backend.KinematicSweepAsync(new KinematicSweepRequest(
                lowerArm.Name,
                DragComponentMode.Rotation,
                TotalAmount: -90.0,
                Steps: frameSteps,
                DirectionX: 0, DirectionY: 0, DirectionZ: 1,
                TrackedOccurrences: [lowerArm.Name, forearm.Name, guardPost.Name],
                DetectInterference: true,
                StopOnCollision: false,
                CaptureFramesDirectory: framesDir,
                FrameWidth: frameW,
                FrameHeight: frameH));

            Assert.Equal(frameSteps, sweep.CompletedSteps);
            string diag = string.Join("; ", sweep.Steps.Select(s => $"s{s.StepIndex}:rz={s.TrackedTransforms[0].RotZDeg:F1},int={s.InterferenceStatus}({s.InterferenceCount})"));
            Assert.True(sweep.AnyInterferenceDetected, $"Expected articulated robotic arm sweep to detect collision with guard post. Steps: {diag}");
            Assert.NotNull(sweep.FirstCollisionStep);
            foreach (var step in sweep.Steps)
                Assert.True(File.Exists(step.CapturedFramePath!) && new FileInfo(step.CapturedFramePath!).Length > 8000);
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
            LiveTestCleanup.DeleteDirectoryBestEffort(tmpDir);
        }
    }

    [Fact]
    [Trait("Category", "Live")]
    public async Task Live_AssemblyMates_AllNewMatesAndRelationLifecycle()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("SOLIDEDGE_LIVE_TESTS"), "1", StringComparison.Ordinal))
            return;
        string tmpDir = Path.Combine(Path.GetTempPath(), $"se_t6_mates_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);
        await using var backend = LiveTestBackendFactory.Create();
        await backend.ConnectAsync(launchIfNotRunning: true, visible: true);

        try
        {
            string boxPath = Path.Combine(tmpDir, "box.par");
            string cylPath = Path.Combine(tmpDir, "cyl.par");

            await backend.CreateNewPartAsync();
            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(20, 20, 20));
            await backend.CreateCoordinateSystemAsync(0, 0, 0);
            await backend.SaveDocumentAsync(boxPath);
            await backend.CloseDocumentAsync(false);

            await backend.CreateNewPartAsync();
            await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(20, 20));
            await backend.SaveDocumentAsync(cylPath);
            await backend.CloseDocumentAsync(false);

            await backend.CreateNewAssemblyAsync();
            var b1 = await backend.AddAssemblyOccurrenceAsync(boxPath, 0, 0, 0);
            var b2 = await backend.AddAssemblyOccurrenceAsync(boxPath, 40, 0, 0);
            var b3 = await backend.AddAssemblyOccurrenceAsync(boxPath, 80, 0, 0);
            var c1 = await backend.AddAssemblyOccurrenceAsync(cylPath, 0, 50, 0);
            var c2 = await backend.AddAssemblyOccurrenceAsync(cylPath, 40, 50, 0);

            // 1. Angular mate (45 deg) + live SetAngle lifecycle (before RigidSet locks b2 to b3!)
            var angRes = await backend.AddAngularMateAsync(new AngularMateRequest(b1.Name, b2.Name, 45.0));
            Assert.True(angRes.Success);
            var relsAfterAng = await backend.ListAssemblyRelationsAsync();
            var angRel = relsAfterAng.First(r => r.RelationType == "Angular");
            var setAngRes = await backend.ManageAssemblyRelationAsync(angRel.Index, AssemblyRelationAction.SetAngle, value: 30.0);
            Assert.True(setAngRes.Success);

            // 2. CoordinateSystem mate
            var csRes = await backend.AddCoordinateSystemMateAsync(new CoordinateSystemMateRequest(b1.Name, b3.Name));
            Assert.True(csRes.Success);

            // 3. RigidSet
            var rsRes = await backend.AddRigidSetAsync([b2.Name, b3.Name]);
            Assert.True(rsRes.Success);

            // 4. AxialWithParallelOffset mate (35 mm)
            var axOffRes = await backend.AddAxialWithParallelOffsetMateAsync(new AxialOffsetMateRequest(c1.Name, c2.Name, 35.0));
            Assert.True(axOffRes.Success);

            // 5. Tangent mate (cyl c1 tangent to planar face of b1)
            var c3 = await backend.AddAssemblyOccurrenceAsync(cylPath, 0, -40, 0);
            var tanRes = await backend.AddTangentMateAsync(new TangentMateRequest(c3.Name, b1.Name));
            Assert.True(tanRes.Success);

            // 6. Point mate
            var b4 = await backend.AddAssemblyOccurrenceAsync(boxPath, -40, 0, 0);
            var ptRes = await backend.AddPointMateAsync(new PointMateRequest(b1.Name, b4.Name, 1, PointMateKeyPoint.StartPoint, 1, PointMateKeyPoint.StartPoint));
            Assert.True(ptRes.Success);

            // 7. Relation listing & lifecycle (SetFixedRotate -> Suppress -> Unsuppress -> Delete)
            var rels = await backend.ListAssemblyRelationsAsync();
            Assert.True(rels.Count >= 6);
            var axRel = rels.First(r => r.RelationType == "Axial");
            var setFixRes = await backend.ManageAssemblyRelationAsync(axRel.Index, AssemblyRelationAction.SetFixedRotate, flag: true);
            Assert.True(setFixRes.Success);
            int lastIdx = rels.Count;
            var supRes = await backend.ManageAssemblyRelationAsync(lastIdx, AssemblyRelationAction.Suppress);
            Assert.True(supRes.Success);
            var unsupRes = await backend.ManageAssemblyRelationAsync(lastIdx, AssemblyRelationAction.Unsuppress);
            Assert.True(unsupRes.Success);
            var delRes = await backend.ManageAssemblyRelationAsync(lastIdx, AssemblyRelationAction.Delete);
            Assert.True(delRes.Success);

            // 8. DragComponentTranslation with collision detection
            var b5 = await backend.AddAssemblyOccurrenceAsync(boxPath, 50, 0, 0);
            await backend.SetOccurrenceGroundedAsync(b5.Name, false);
            var dragRes = await backend.DragComponentAsync(new DragComponentRequest(
                b5.Name, DragComponentMode.Translation, Amount: 40.0,
                DirectionX: -1, DirectionY: 0, DirectionZ: 0,
                DetectCollisions: true, AllPartsCollision: false));
            Assert.True(dragRes.CollisionFound);
            Assert.NotEqual(dragRes.Before.OriginMm.X, dragRes.After.OriginMm.X);
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
            LiveTestCleanup.DeleteDirectoryBestEffort(tmpDir);
        }
    }

    [Fact]
    [Trait("Category", "Live")]
    public async Task Live_SurfacingAnd3DCurves_AllOperations()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("SOLIDEDGE_LIVE_TESTS"), "1", StringComparison.Ordinal))
            return;
        await using var backend = LiveTestBackendFactory.Create();
        await backend.ConnectAsync(launchIfNotRunning: true, visible: true);
        try
        {
            await backend.CreateNewPartAsync();

            // Create an open-ended square tube (z=0..30) and two horizontal crossing sheets at z=5 and z=25
            // so all 3 sheets have trimmable overhangs enclosing a finite 3D volume for IntersectSurfaces.AddByAutoTrim!
            await backend.CreateExtrudedSurfaceAsync(
                [new Point2D(-20, -20), new Point2D(20, -20), new Point2D(20, 20), new Point2D(-20, 20)],
                30.0, closedProfile: true, wantEndCaps: false);
            await backend.CreateExtrudedSurfaceAsync([new Point2D(-35, 5), new Point2D(35, 5)], 70.0, plane: PlaneReference.FrontXZ, planeOffsetMm: -35.0);
            await backend.CreateExtrudedSurfaceAsync([new Point2D(-35, 25), new Point2D(35, 25)], 70.0, plane: PlaneReference.FrontXZ, planeOffsetMm: -35.0);

            // 1. ExtendSurface on open sheet construction #2 (assert physical area delta > 0)
            var extRes = await backend.ExtendSurfaceAsync(new ExtendSurfaceRequest(2, [1], 10.0, ExtendSurfaceType.Linear));
            Assert.True(extRes.Success);
            double areaDelta = (double)extRes.Details!.GetType().GetProperty("AreaDeltaMm2")!.GetValue(extRes.Details)!;
            Assert.True(areaDelta > 0, $"Expected ExtendSurface AreaDeltaMm2 > 0, got {areaDelta}.");

            // 2. IntersectionCurve between tube construction #1 face #1 and sheet #2 face #1
            var icRes = await backend.CreateIntersectionCurveAsync(new IntersectionCurveRequest(1, 1, 2, 1));
            Assert.True(icRes.Success);

            // 3. IntersectSurfaces (AutoTrim) across the 3 enclosing open sheets (#1, #2, #3)
            var isRes = await backend.IntersectSurfacesAsync(new IntersectSurfacesRequest([1, 2, 3], StitchBodies: true));
            Assert.True(isRes.Success);

            // Add a solid cylinder for DerivedCurve, SplitCurve, IsoclineCurve
            await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(DiameterMm: 40.0, HeightMm: 40.0, CenterXMm: 80.0, CenterYMm: 0.0));

            // 4. DerivedCurve from cylinder edge #1
            var dcRes = await backend.CreateDerivedCurveAsync(new DerivedCurveRequest([1], DerivedCurveType.Composite));
            Assert.True(dcRes.Success);

            // 5. SplitCurve on the newly created DerivedCurve construction body using FrontXZ plane
            object? dcDetails = dcRes.Details;
            int derivedConstIdx = (int)dcDetails!.GetType().GetProperty("ConstructionIndex")!.GetValue(dcDetails)!;
            var scRes = await backend.SplitCurveAsync(new SplitCurveRequest(derivedConstIdx, 1, PlaneReference.FrontXZ));
            Assert.True(scRes.Success);

            // 6. CrossCurve from two orthogonal open sketches
            var ccRes = await backend.CreateCrossCurveAsync(new CrossCurveRequest(
                [new Point2D(-20, -50), new Point2D(20, -50)], PlaneReference.TopXY,
                [new Point2D(-20, 10), new Point2D(20, 30)], PlaneReference.FrontXZ));
            Assert.True(ccRes.Success);

            // 7. IsoclineCurve on cylindrical face
            var faces = await backend.QueryFacesAsync("Cylindrical");
            Assert.NotEmpty(faces);
            var isoRes = await backend.CreateIsoclineCurveAsync(new IsoclineCurveRequest([faces[0].Index], 30.0, PlaneReference.FrontXZ));
            Assert.True(isoRes.Success);
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
        }
    }

    [Fact]
    [Trait("Category", "Live")]
    public async Task Live_DraftSymbolsAndBendTable_ReadBackAndPdfExport()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("SOLIDEDGE_LIVE_TESTS"), "1", StringComparison.Ordinal))
            return;
        string tmpDir = Path.Combine(Path.GetTempPath(), $"se_t6_draft_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);
        await using var backend = LiveTestBackendFactory.Create();
        await backend.ConnectAsync(launchIfNotRunning: true, visible: true);

        try
        {
            // Create a Sheet Metal bracket with a flange
            string psmPath = Path.Combine(tmpDir, "bracket.psm");
            await backend.CreateNewSheetMetalAsync(thicknessMm: 2.0, bendRadiusMm: 2.0);
            await backend.AddSheetMetalTabAsync(80.0, 50.0, 2.0);
            var edges = await backend.QueryEdgesAsync("Line", minLengthMm: 70.0);
            Assert.NotEmpty(edges);
            await backend.AddSheetMetalFlangeAsync(new SheetMetalFlangeRequest(edges[0].Index, 25.0));
            await backend.SaveDocumentAsync(psmPath);
            await backend.CloseDocumentAsync(false);

            // Create Draft with a drawing view of the sheet metal bracket
            await backend.CreateNewDraftAsync();
            await backend.AddDrawingViewsAsync(new DrawingViewsRequest(psmPath, Scale: 1.0, IncludeIsometric: false));

            var wsRes = await backend.AddWeldSymbolAsync(new WeldSymbolRequest(100, 150, WeldSymbolType.Fillet, WeldSymbolType.VGroove, "6", "4", "GMAW", true, true));
            Assert.True(wsRes.Success);

            var dtRes = await backend.AddDatumTargetAsync(new DatumTargetRequest("A", 140, 150, "1", "10", DatumTargetType.Regular));
            Assert.True(dtRes.Success);

            var ecRes = await backend.AddEdgeConditionSymbolAsync(new EdgeConditionSymbolRequest(180, 150, "+0.3", "-0.1"));
            Assert.True(ecRes.Success);

            var btRes = await backend.AddDraftBendTableAsync(new DraftBendTableRequest(1, "", true));
            Assert.True(btRes.Success);
            int bendCols = (int)btRes.Details!.GetType().GetProperty("ColumnCount")!.GetValue(btRes.Details)!;
            Assert.True(bendCols >= 1, $"Expected DraftBendTable ColumnCount >= 1, got {bendCols}.");

            var summary = await backend.ListDraftAnnotationsAsync();
            Assert.True(summary.WeldSymbolCount >= 1);
            Assert.True(summary.DatumTargetCount >= 1);
            Assert.True(summary.EdgeConditionSymbolCount >= 1);
            Assert.True(summary.DraftBendTableCount >= 1);

            string pdfPath = Path.Combine(tmpDir, "tier6_draft.pdf");
            var pdfRes = await backend.ExportAsync(pdfPath, CadExportFormat.Pdf);
            Assert.True(File.Exists(pdfPath) && pdfRes.FileSizeBytes > 1000);
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
            LiveTestCleanup.DeleteDirectoryBestEffort(tmpDir);
        }
    }

    [Fact]
    [Trait("Category", "Live")]
    public async Task Live_Pmi3DAuthoring_AllSixAnnotationsAndSummary()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("SOLIDEDGE_LIVE_TESTS"), "1", StringComparison.Ordinal))
            return;
        await using var backend = LiveTestBackendFactory.Create();
        await backend.ConnectAsync(launchIfNotRunning: true, visible: true);
        try
        {
            await backend.CreateNewPartAsync();
            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(60, 40, 20));

            // Pick a 60mm horizontal edge lying in XY
            var edges = await backend.QueryEdgesAsync("Line", minLengthMm: 55.0, maxLengthMm: 65.0);
            Assert.NotEmpty(edges);
            int edgeIdx = edges[0].Index;

            var dRes = await backend.AddPmiLinearDimensionAsync(new PmiLinearDimensionRequest(edgeIdx, PlaneReference.TopXY));
            Assert.True(dRes.Success);
            double pmiValMm = (double)dRes.Details!.GetType().GetProperty("ValueMm")!.GetValue(dRes.Details)!;
            Assert.InRange(pmiValMm, 59.5, 60.5);

            var fcfRes = await backend.AddPmiFeatureControlFrameAsync(new PmiFeatureControlFrameRequest(edgeIdx, "%FL|0.05", null, PlaneReference.TopXY));
            Assert.True(fcfRes.Success);

            var dfRes = await backend.AddPmiDatumFrameAsync(new PmiDatumFrameRequest(edgeIdx, "A", PlaneReference.TopXY));
            Assert.True(dfRes.Success);

            var callRes = await backend.AddPmiCalloutAsync(new PmiCalloutRequest(edgeIdx, "BREAK ALL EDGES 0.5MM", true, PlaneReference.TopXY));
            Assert.True(callRes.Success);

            var sfsRes = await backend.AddPmiSurfaceFinishAsync(new PmiSurfaceFinishRequest(edgeIdx, "Ra 1.6", SurfaceFinishType.Machined, "Milled", SurfaceLayType.Parallel, PlaneReference.TopXY));
            Assert.True(sfsRes.Success);

            var wsRes = await backend.AddPmiWeldSymbolAsync(new PmiWeldSymbolRequest(edgeIdx, WeldSymbolType.Fillet, WeldSymbolType.VGroove, "5", "3", "GMAW", true, false, PlaneReference.TopXY));
            Assert.True(wsRes.Success);

            var summary = await backend.GetPmiSummaryAsync();
            Assert.True(summary.DimensionCount >= 1);
            Assert.True(summary.FeatureControlFrameCount >= 1);
            Assert.True(summary.DatumFrameCount >= 1);
            Assert.True(summary.BalloonCount >= 1);
            Assert.True(summary.SurfaceFinishCount >= 1);
            Assert.True(summary.WeldSymbolCount >= 1);
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
        }
    }

    private static double NormalizeAngleDeltaDeg(double delta)
    {
        while (delta > 180.0) delta -= 360.0;
        while (delta < -180.0) delta += 360.0;
        return delta;
    }
}
