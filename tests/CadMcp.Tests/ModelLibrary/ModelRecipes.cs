using System.Text.Json;
using CadMcp.Core.Abstractions;
using CadMcp.Core.Models;
using CadMcp.Server.Tools;

namespace CadMcp.Tests.ModelLibrary;

public sealed record ModelRecipeDefinition(
    string Id,
    string Domain,
    string Name,
    string Description,
    Func<McpToolRig, string, CancellationToken, Task> ExecuteAsync);

public sealed class McpToolRig(ICadBackend backend)
{
    public SessionTools Session { get; } = new(backend);
    public ModelingTools Modeling { get; } = new(backend);
    public EngineeringTools Engineering { get; } = new(backend);
    public VariableTools Variables { get; } = new(backend);
    public InteropTools Interop { get; } = new(backend);
    public AdvancedModelingTools Advanced { get; } = new(backend);
    public MultiDocTools MultiDoc { get; } = new(backend);
}

/// <summary>
/// Multi-domain library of 12 complex CAD models constructed strictly through the MCP tool surface.
/// Exercises ISO/ANSI gears, physical 3D threads, turned shafts, brackets, enclosures, flanges,
/// manifolds, parametric variables, mass properties, screenshots, and Parasolid .x_t exports.
/// </summary>
public static class ModelRecipes
{
    public static IReadOnlyList<ModelRecipeDefinition> All { get; } =
    [
        // === DOMAIN 1: POWER TRANSMISSION & GEARING ===
        new("01_iso_spur_gear", "Power Transmission", "ISO 53 Spur Gear with DIN 6885 Keyway",
            "24-tooth, module 2.0 mm, 20° PA spur gear with Ø16 mm bore and DIN 6885 keyway.",
            async (rig, outDir, ct) =>
            {
                await rig.Session.NewPartAsync(ct: ct);
                EngineeringTools.CalculateGear("ISO", 24, 2.0, 16.0, 20.0, boreDiameterMm: 16.0, includeKeyway: true);
                await rig.Engineering.CreateGearAsync("ISO", 24, 2.0, 16.0, 20.0, boreDiameterMm: 16.0, includeKeyway: true, ct: ct);
                await rig.Interop.GetMassPropertiesAsync(7.85, ct);
                await rig.Interop.GetBoundingBoxAsync(ct);
                await rig.Interop.ExportParasolidAsync(Path.Combine(outDir, "01_iso_spur_gear.x_t"), false, ct);
                await rig.Session.SaveDocumentAsync(Path.Combine(outDir, "01_iso_spur_gear.par"), ct);
                await rig.Interop.SetCameraAsync("Isometric", ct);
                await rig.Interop.CaptureViewportAsync(Path.Combine(outDir, "01_iso_spur_gear.png"), ct: ct);
            }),

        new("02_ansi_helical_pinion", "Power Transmission", "ANSI / AGMA 2001 Helical Pinion Gear",
            "18-tooth, 12 DP, 20° PA, 15° RH helical pinion with Ø10 mm bore.",
            async (rig, outDir, ct) =>
            {
                await rig.Session.NewPartAsync(ct: ct);
                await rig.Engineering.CreateGearAsync("ANSI", 18, 12.0, 22.0, 20.0, helixAngleDeg: 15.0, boreDiameterMm: 10.0, ct: ct);
                await rig.Interop.GetBoundingBoxAsync(ct);
                await rig.Interop.ExportParasolidAsync(Path.Combine(outDir, "02_ansi_helical_pinion.x_t"), false, ct);
            }),

        new("03_gear_reduction_plate", "Power Transmission", "Matched 2:1 Gear Reduction Mounting Plate",
            "Computes exact center distance for 16T & 32T m=2.5 gears and builds precision bearing plate.",
            async (rig, outDir, ct) =>
            {
                string calcJson = EngineeringTools.CalculateGear("ISO", 16, 2.5, 15.0, matingGearTeeth: 32);
                using var doc = JsonDocument.Parse(calcJson);
                double centerDist = doc.RootElement.GetProperty("MatingCenterDistanceMm").GetDouble(); // 60.0 mm

                await rig.Session.NewPartAsync(ct: ct);
                await rig.Variables.AddVariableAsync("CenterDistance", $"{centerDist} mm", "mm", ct);
                await rig.Modeling.ExtrudeBoxAsync(centerDist + 50.0, 60.0, 10.0, ct: ct);
                await rig.Modeling.CreateHoleAsync(-centerDist / 2.0, 0, diameterMm: 22.0, throughAll: true, ct: ct);
                await rig.Modeling.CreateHoleAsync(centerDist / 2.0, 0, diameterMm: 28.0, throughAll: true, ct: ct);
                // 4 corner M6 mounting holes
                foreach (double sx in new[] { -1.0, 1.0 })
                foreach (double sy in new[] { -1.0, 1.0 })
                    await rig.Modeling.CreateHoleAsync(sx * (centerDist / 2.0 + 18.0), sy * 22.0, throughAll: true, threadDesignation: "M6", ct: ct);
                await rig.Interop.ExportParasolidAsync(Path.Combine(outDir, "03_gear_reduction_plate.x_t"), false, ct);
                await rig.Session.SaveDocumentAsync(Path.Combine(outDir, "03_gear_reduction_plate.par"), ct);
            }),

        // === DOMAIN 2: FASTENERS, THREADS & TURNED SHAFTS ===
        new("04_iso_m12_hex_bolt", "Fasteners & Threads", "ISO M12x1.75 Hex-Head Machine Bolt",
            "Hexagonal head (19 mm AF) + Ø12 mm shank + true 3D helical M12x1.75 external thread.",
            async (rig, outDir, ct) =>
            {
                await rig.Session.NewPartAsync(ct: ct);
                // 19 mm across flats -> circumradius R = (19/2) / cos(30°) = 10.9697 mm
                var hexPts = RegularPolygon(6, 19.0 / (2.0 * Math.Cos(Math.PI / 6.0)));
                await rig.Modeling.ExtrudePolygonAsync(JsonSerializer.Serialize(hexPts), depthMm: 7.5, ct: ct);
                await rig.Modeling.ExtrudeCylinderAsync(diameterMm: 12.0, heightMm: 35.0, planeOffsetMm: 7.5, ct: ct);
                await rig.Engineering.CreateThreadAsync("M12x1.75", lengthMm: 25.0, isInternal: false, physical3DThread: true, startOffsetMm: 17.5, createBaseCylinderIfEmpty: false, ct: ct);
                await rig.Interop.ExportParasolidAsync(Path.Combine(outDir, "04_iso_m12_hex_bolt.x_t"), false, ct);
            }),

        new("05_ansi_quarter20_nut", "Fasteners & Threads", "ANSI 1/4-20 UNC Hex Nut (3D Internal Thread)",
            "Standard 7/16\" AF hex nut with true 3D physical internal 1/4-20 UNC helical thread.",
            async (rig, outDir, ct) =>
            {
                await rig.Session.NewPartAsync(ct: ct);
                var specJson = EngineeringTools.CalculateThread("1/4-20 UNC");
                using var doc = JsonDocument.Parse(specJson);
                double minorDia = doc.RootElement.GetProperty("InternalMinorDiameterMm").GetDouble();

                double afMm = 0.4375 * 25.4; // 11.1125 mm
                var hexPts = RegularPolygon(6, afMm / (2.0 * Math.Cos(Math.PI / 6.0)));
                await rig.Modeling.ExtrudePolygonAsync(JsonSerializer.Serialize(hexPts), depthMm: 5.56, ct: ct);
                await rig.Modeling.ExtrudeCylinderAsync(diameterMm: minorDia, heightMm: 5.56, isCutout: true, ct: ct);
                await rig.Engineering.CreateThreadAsync("1/4-20 UNC", lengthMm: 5.56, isInternal: true, physical3DThread: true, createBaseCylinderIfEmpty: false, ct: ct);
                await rig.Interop.ExportParasolidAsync(Path.Combine(outDir, "05_ansi_quarter20_nut.x_t"), false, ct);
            }),

        new("06_stepped_drive_shaft", "Fasteners & Threads", "Stepped Turned Drive Shaft with M10x1.25 Fine End",
            "Revolved multi-diameter shaft with shoulder + M10x1.25 ISO fine external thread.",
            async (rig, outDir, ct) =>
            {
                await rig.Session.NewPartAsync(ct: ct);
                // Half-profile in (R, Z) on FrontXZ plane
                var profile = new List<Point2D>
                {
                    new(0, 0), new(5, 0), new(5, 18), new(8, 18), new(8, 45),
                    new(12, 45), new(12, 55), new(8, 55), new(8, 80), new(0, 80)
                };
                await rig.Modeling.RevolveProfileAsync(JsonSerializer.Serialize(profile), 0, 0, 0, 80, 360.0, "FrontXZ", ct: ct);
                await rig.Engineering.CreateThreadAsync("M10x1.25", lengthMm: 16.0, isInternal: false, physical3DThread: true, startOffsetMm: 0.0, createBaseCylinderIfEmpty: false, ct: ct);
                await rig.Interop.GetMassPropertiesAsync(7.85, ct);
                await rig.Interop.ExportParasolidAsync(Path.Combine(outDir, "06_stepped_drive_shaft.x_t"), false, ct);
            }),

        // === DOMAIN 3: STRUCTURAL BRACKETS, PLATES & ENCLOSURES ===
        new("07_nema17_mount_plate", "Brackets & Enclosures", "NEMA-17 Stepper Motor Mounting Plate",
            "42x42x6 mm plate, Ø22 mm pilot bore, 4x M3 counterbored holes on 31 mm square, R2 fillets.",
            async (rig, outDir, ct) =>
            {
                await rig.Session.NewPartAsync(ct: ct);
                await rig.Variables.AddVariableAsync("PlateSize", "42 mm", "mm", ct);
                await rig.Variables.AddVariableAsync("PlateThickness", "6 mm", "mm", ct);
                await rig.Modeling.ExtrudeBoxAsync(42.0, 42.0, 6.0, ct: ct);
                await rig.Modeling.CreateHoleAsync(0, 0, diameterMm: 22.0, throughAll: true, ct: ct);
                foreach (double sx in new[] { -15.5, 15.5 })
                foreach (double sy in new[] { -15.5, 15.5 })
                    await rig.Modeling.CreateHoleAsync(sx, sy, diameterMm: 3.4, throughAll: true, counterboreDiameterMm: 6.0, counterboreDepthMm: 3.2, ct: ct);
                await rig.Modeling.FilletAllEdgesAsync(1.0, ct);
                await rig.Interop.ExportModelAsync(Path.Combine(outDir, "07_nema17_mount_plate.stp"), "Step", ct);
                await rig.Interop.ExportParasolidAsync(Path.Combine(outDir, "07_nema17_mount_plate.x_t"), false, ct);
            }),

        new("08_gusseted_l_bracket", "Brackets & Enclosures", "L-Bracket with Tapped & Clearance Holes",
            "60x50 mm L-profile extruded 40 mm wide with M6 tapped mounting holes and chamfers.",
            async (rig, outDir, ct) =>
            {
                await rig.Session.NewPartAsync(ct: ct);
                var lPts = new List<Point2D>
                {
                    new(0, 0), new(60, 0), new(60, 8), new(8, 8), new(8, 50), new(0, 50)
                };
                await rig.Modeling.ExtrudePolygonAsync(JsonSerializer.Serialize(lPts), depthMm: 40.0, plane: "FrontXZ", ct: ct);
                await rig.Modeling.CreateHoleAsync(35.0, -12.0, throughAll: true, threadDesignation: "M6", ct: ct);
                await rig.Modeling.CreateHoleAsync(35.0, -28.0, throughAll: true, threadDesignation: "M6", ct: ct);
                string bracketEdges = await rig.Advanced.QueryEdgesAsync("Line", minLengthMm: 50.0, ct: ct);
                var outerEdges = ExtractIndices(bracketEdges, maxCount: 2, fallback: [1, 2]);
                await rig.Advanced.ChamferEdgesAsync(JsonSerializer.Serialize(outerEdges), 1.0, ct);
                await rig.Interop.ExportParasolidAsync(Path.Combine(outDir, "08_gusseted_l_bracket.x_t"), false, ct);
            }),

        new("09_electronics_enclosure", "Brackets & Enclosures", "Electronics Enclosure Base with Standoffs",
            "100x70x35 mm enclosure with 3 mm wall cavity, 4 PCB standoffs, and M20 cable gland port.",
            async (rig, outDir, ct) =>
            {
                await rig.Session.NewPartAsync(ct: ct);
                await rig.Modeling.ExtrudeBoxAsync(100.0, 70.0, 35.0, ct: ct);
                await rig.Modeling.ExtrudeBoxAsync(94.0, 64.0, 32.0, planeOffsetMm: 3.0, isCutout: true, ct: ct);
                // 4 internal PCB standoffs
                foreach (double sx in new[] { -40.0, 40.0 })
                foreach (double sy in new[] { -25.0, 25.0 })
                    await rig.Modeling.ExtrudeCylinderAsync(diameterMm: 7.0, heightMm: 8.0, centerXMm: sx, centerYMm: sy, planeOffsetMm: 3.0, ct: ct);
                // Side cable gland port
                await rig.Modeling.ExtrudeCylinderAsync(diameterMm: 20.5, heightMm: 10.0, plane: "FrontXZ", centerXMm: 0, centerYMm: 18.0, planeOffsetMm: 30.0, isCutout: true, ct: ct);
                await rig.Interop.ExportModelAsync(Path.Combine(outDir, "09_electronics_enclosure.3mf"), "ThreeMf", ct);
            }),

        // === DOMAIN 4: FLUID, PIPE & AEROSPACE FLANGES ===
        new("10_six_bolt_pipe_flange", "Fluid & Aerospace", "6-Bolt Raised-Face Pipe Flange",
            "Revolved flange with Ø40 mm bore, raised face, and 6x Ø11 mm holes on Ø90 mm bolt circle.",
            async (rig, outDir, ct) =>
            {
                await rig.Session.NewPartAsync(ct: ct);
                var flangeProfile = new List<Point2D>
                {
                    new(20, 0), new(60, 0), new(60, 14), new(32, 14), new(32, 32), new(20, 32)
                };
                await rig.Modeling.RevolveProfileAsync(JsonSerializer.Serialize(flangeProfile), 0, 0, 0, 35, 360.0, "FrontXZ", ct: ct);
                for (int i = 0; i < 6; i++)
                {
                    double a = i * Math.PI / 3.0;
                    await rig.Modeling.CreateHoleAsync(45.0 * Math.Cos(a), 45.0 * Math.Sin(a), diameterMm: 11.0, throughAll: true, ct: ct);
                }
                await rig.Interop.ExportParasolidAsync(Path.Combine(outDir, "10_six_bolt_pipe_flange.x_t"), false, ct);
            }),

        new("11_manifold_block", "Fluid & Aerospace", "Cross-Drilled Hydraulic Manifold Block",
            "80x50x40 mm aluminum manifold with intersecting orthogonal bores and 3/8-16 UNC mounting taps.",
            async (rig, outDir, ct) =>
            {
                await rig.Session.NewPartAsync(ct: ct);
                await rig.Modeling.ExtrudeBoxAsync(80.0, 50.0, 40.0, ct: ct);
                // Main longitudinal gallery along FrontXZ
                await rig.Modeling.ExtrudeCylinderAsync(diameterMm: 12.0, heightMm: 70.0, plane: "RightYZ", centerXMm: 0, centerYMm: 20.0, planeOffsetMm: -35.0, isCutout: true, ct: ct);
                // 3 vertical drop ports on TopXY (top face at Z=40 drilling downward)
                foreach (double x in new[] { -22.0, 0.0, 22.0 })
                    await rig.Modeling.CreateHoleAsync(x, 0, diameterMm: 8.0, depthMm: 22.0, planeOffsetMm: 40.0, direction: "Negative", ct: ct);
                // ANSI 3/8-16 UNC mounting taps
                await rig.Modeling.CreateHoleAsync(-30.0, 18.0, depthMm: 15.0, threadDesignation: "3/8-16 UNC", ct: ct);
                await rig.Modeling.CreateHoleAsync(30.0, -18.0, depthMm: 15.0, threadDesignation: "3/8-16 UNC", ct: ct);
                await rig.Interop.GetMassPropertiesAsync(2.70, ct); // 6061-T6 aluminum
                await rig.Interop.ExportParasolidAsync(Path.Combine(outDir, "11_manifold_block.x_t"), false, ct);
            }),

        // === DOMAIN 5: PRECISION MECHANICAL SUB-ASSEMBLIES ===
        new("12_bearing_pillow_block", "Mechanical Housings", "Parametric 608 Bearing Pillow Block",
            "Parametric base + cylindrical bearing housing + Ø22 mm 608 bearing bore + M5 grease tap + mounting holes.",
            async (rig, outDir, ct) =>
            {
                await rig.Session.NewPartAsync(ct: ct);
                await rig.Variables.AddVariableAsync("BearingOD", "22 mm", "mm", ct);
                await rig.Variables.AddVariableAsync("CenterHeight", "24 mm", "mm", ct);
                // Mounting base
                await rig.Modeling.ExtrudeBoxAsync(76.0, 28.0, 10.0, ct: ct);
                // Cylindrical housing boss
                await rig.Modeling.ExtrudeCylinderAsync(diameterMm: 38.0, heightMm: 24.0, plane: "FrontXZ", centerXMm: 0, centerYMm: 24.0, direction: "Symmetric", ct: ct);
                // Ø22 mm bearing bore
                await rig.Modeling.ExtrudeCylinderAsync(diameterMm: 22.0, heightMm: 28.0, plane: "FrontXZ", centerXMm: 0, centerYMm: 24.0, direction: "Symmetric", isCutout: true, ct: ct);
                // Base mounting holes
                await rig.Modeling.CreateHoleAsync(-28.0, 0, diameterMm: 6.6, throughAll: true, ct: ct);
                await rig.Modeling.CreateHoleAsync(28.0, 0, diameterMm: 6.6, throughAll: true, ct: ct);
                // Top grease-fitting boss + M5 grease tap (8 mm deep into the 9 mm top wall above the Ø22 bore)
                await rig.Modeling.ExtrudeCylinderAsync(diameterMm: 10.0, heightMm: 6.0, plane: "TopXY", centerXMm: 0, centerYMm: 0, planeOffsetMm: 38.0, ct: ct);
                await rig.Modeling.CreateHoleAsync(0, 0, depthMm: 8.0, planeOffsetMm: 44.0, threadDesignation: "M5", direction: "Negative", ct: ct);
                await rig.Modeling.ListFeaturesAsync(ct);
                await rig.Interop.ExportParasolidAsync(Path.Combine(outDir, "12_bearing_pillow_block.x_t"), false, ct);
            }),

        // === DOMAIN 6: FREEFORM, LOFT, SWEEP & INJECTION MOLDING (P0/P1) ===
        new("13_lofted_transition_duct", "Aerospace & HVAC", "Round-to-Square Lofted Transition Duct",
            "Lofts 60x60 mm square base to Ø40 mm circular outlet across 80 mm, then shells to 2 mm wall.",
            async (rig, outDir, ct) =>
            {
                await rig.Session.NewPartAsync(ct: ct);
                var sections = new[]
                {
                    new LoftSection(0, "Rectangle", WidthMm: 60, DepthMm: 60),
                    new LoftSection(80, "Circle", DiameterMm: 40)
                };
                await rig.Advanced.LoftProfilesAsync(JsonSerializer.Serialize(sections), "TopXY", ct: ct);
                string facesJson = await rig.Advanced.QueryFacesAsync("Planar", ct);
                var openCaps = ExtractIndices(facesJson, maxCount: 2, fallback: [1, 2]);
                await rig.Advanced.ShellBodyAsync(2.0, JsonSerializer.Serialize(openCaps), ct: ct);
                await rig.Interop.ExportParasolidAsync(Path.Combine(outDir, "13_lofted_transition_duct.x_t"), false, ct);
            }),

        new("14_swept_hydraulic_tube", "Fluid & Aerospace", "Bent Hydraulic Tube via 3D Sweep",
            "Sweeps a Ø10 mm circular profile along a 3-segment bent routing path with selective end chamfers.",
            async (rig, outDir, ct) =>
            {
                await rig.Session.NewPartAsync(ct: ct);
                var path = new List<Point2D> { new(0, 0), new(40, 0), new(65, 25), new(65, 60) };
                await rig.Advanced.SweepProfileAsync(JsonSerializer.Serialize(path), 10.0, "FrontXZ", ct: ct);
                string edgesJson = await rig.Advanced.QueryEdgesAsync("Circle", ct: ct);
                var endEdges = ExtractIndices(edgesJson, maxCount: 1, fallback: [1]);
                await rig.Advanced.ChamferEdgesAsync(JsonSerializer.Serialize(endEdges), 0.5, ct);
                await rig.Interop.ExportParasolidAsync(Path.Combine(outDir, "14_swept_hydraulic_tube.x_t"), false, ct);
            }),

        new("15_molded_housing_draft_ribs", "Injection Molding", "Drafted & Shelled Housing with Stiffening Ribs & Mounting Slots",
            "Box housing with 2° mold draft, 2.5 mm thin-wall shell, internal stiffening rib, obround slots, and selective fillets.",
            async (rig, outDir, ct) =>
            {
                await rig.Session.NewPartAsync(ct: ct);
                await rig.Modeling.ExtrudeBoxAsync(90.0, 60.0, 30.0, ct: ct);
                string facesJson = await rig.Advanced.QueryFacesAsync("Planar", ct);
                var sideFaces = ExtractFacesByNormalZ(facesJson, minAbsZ: 0.0, maxAbsZ: 0.2, maxCount: 1, fallback: [2]);
                await rig.Advanced.AddDraftAsync(JsonSerializer.Serialize(sideFaces), 2.0, "TopXY", ct);
                string postDraftFaces = await rig.Advanced.QueryFacesAsync("Planar", ct);
                var topFaces = ExtractFacesByNormalZ(postDraftFaces, minAbsZ: 0.9, maxAbsZ: 1.1, maxCount: 1, fallback: [6], preferMaxZ: true);
                await rig.Advanced.ShellBodyAsync(2.5, JsonSerializer.Serialize(topFaces), ct: ct);
                var ribPath = new List<Point2D> { new(-35, 3), new(35, 3) };
                await rig.Advanced.AddRibAsync(JsonSerializer.Serialize(ribPath), 2.0, "FrontXZ", 0, 12.0, ct);
                await rig.Advanced.ExtrudeSlotAsync(-30, -20, -18, -20, 4.5, 5.0, ct: ct);
                string edgesJson = await rig.Advanced.QueryEdgesAsync("Line", minLengthMm: 20.0, ct: ct);
                var longEdges = ExtractIndices(edgesJson, maxCount: 2, fallback: [1, 2]);
                await rig.Advanced.FilletEdgesAsync(JsonSerializer.Serialize(longEdges), 0.5, ct);
                await rig.Interop.ExportParasolidAsync(Path.Combine(outDir, "15_molded_housing_draft_ribs.x_t"), false, ct);
            }),

        new("16_spline_cam_pattern_mirror", "Aerospace & HVAC", "B-Spline Cam Profile with Circular Pattern, Mirror & Angled Datum",
            "Smooth closed B-spline cam lobe with circular hole pattern, mirrored feature, and 30° datum plane.",
            async (rig, outDir, ct) =>
            {
                await rig.Session.NewPartAsync(ct: ct);
                var splinePts = new List<Point2D>
                {
                    new(25, 0), new(18, 16), new(0, 22), new(-20, 14),
                    new(-32, 0), new(-20, -14), new(0, -22), new(18, -16)
                };
                await rig.Advanced.ExtrudeSplineAsync(JsonSerializer.Serialize(splinePts), 12.0, 3, ct: ct);
                string holeJson = await rig.Modeling.CreateHoleAsync(12.0, 0, diameterMm: 5.0, throughAll: true, ct: ct);
                string holeName = ExtractFeatureName(holeJson, "Hole_2");
                string holeArrJson = JsonSerializer.Serialize(new[] { holeName });
                await rig.Advanced.CircularPatternAsync(holeArrJson, 5, 360.0, 0, 0, "TopXY", ct);
                await rig.Advanced.MirrorFeaturesAsync(holeArrJson, "RightYZ", 0, ct);
                await rig.Advanced.CreateDatumPlaneAsync("TopXY", 0, 30.0, ct: ct);
                await rig.Interop.ExportParasolidAsync(Path.Combine(outDir, "16_spline_cam_pattern_mirror.x_t"), false, ct);
            }),

        // === DOMAIN 7: SHEET METAL & MULTI-DOCUMENT ASSEMBLIES / DRAWINGS (P2) ===
        new("17_sheet_metal_chassis", "Sheet Metal", "Bent Sheet Metal Chassis with Flat Pattern DXF",
            "1.5 mm sheet metal base tab with two 90° flanges and laser-ready unfolded flat pattern DXF.",
            async (rig, outDir, ct) =>
            {
                await rig.MultiDoc.NewSheetMetalAsync(1.5, 1.5, 0.33, ct);
                await rig.MultiDoc.AddSheetMetalTabAsync(120.0, 80.0, 1.5, "TopXY", ct);
                string smEdgesJson = await rig.Advanced.QueryEdgesAsync("Line", minLengthMm: 110.0, ct: ct);
                int firstEdge = ExtractEdgeByMidpointY(smEdgesJson, negativeY: true, fallback: 5);
                await rig.MultiDoc.AddSheetMetalFlangeAsync(firstEdge, 25.0, 90.0, 1.5, false, ct);
                string smEdgesAfter = await rig.Advanced.QueryEdgesAsync("Line", minLengthMm: 110.0, ct: ct);
                int secondEdge = ExtractEdgeByMidpointY(smEdgesAfter, negativeY: false, fallback: 11);
                await rig.MultiDoc.AddSheetMetalFlangeAsync(secondEdge, 25.0, 90.0, 1.5, false, ct);
                await rig.MultiDoc.ExportFlatPatternDxfAsync(Path.Combine(outDir, "17_sheet_metal_chassis_flat.dxf"), ct);
            }),

        new("18_gearbox_assembly_and_draft", "Assemblies & Drawings", "Multi-Part Gearbox Assembly & 2D Engineering Drawing PDF",
            "Assembles bearing plate + spur gear with Axial/Planar mates, then generates third-angle 2D drawing PDF.",
            async (rig, outDir, ct) =>
            {
                await rig.MultiDoc.NewAssemblyAsync(ct: ct);
                await rig.MultiDoc.AddOccurrenceAsync(Path.Combine(outDir, "03_gear_reduction_plate.par"), 0, 0, 0, ct);
                await rig.MultiDoc.AddOccurrenceAsync(Path.Combine(outDir, "01_iso_spur_gear.par"), -30, 0, 10, ct);
                await rig.MultiDoc.AddMateAsync("03_gear_reduction_plate", "01_iso_spur_gear", "Axial", 1, 1, false, ct);
                await rig.MultiDoc.AddMateAsync("03_gear_reduction_plate", "01_iso_spur_gear", "Planar", 1, 1, false, ct);
                await rig.Session.CloseDocumentAsync(saveChanges: false, ct);

                await rig.MultiDoc.NewDraftAsync(ct: ct);
                await rig.MultiDoc.AddDrawingViewsAsync(Path.Combine(outDir, "01_iso_spur_gear.par"), 1.0, true, ct);
                await rig.MultiDoc.ExportDrawingPdfAsync(Path.Combine(outDir, "18_gearbox_drawing.pdf"), ct);
            })
    ];

    private static List<int> ExtractIndices(string json, int maxCount, int[] fallback)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind == JsonValueKind.Array && doc.RootElement.GetArrayLength() > 0)
            {
                var list = new List<int>();
                foreach (var el in doc.RootElement.EnumerateArray())
                {
                    if (el.TryGetProperty("Index", out var idx))
                        list.Add(idx.GetInt32());
                    if (list.Count >= maxCount) break;
                }
                if (list.Count > 0) return list;
            }
        }
        catch { }
        return [.. fallback];
    }

    private static List<int> ExtractFacesByNormalZ(string json, double minAbsZ, double maxAbsZ, int maxCount, int[] fallback, bool preferMaxZ = false)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind == JsonValueKind.Array)
            {
                var candidates = new List<(int idx, double cz)>();
                foreach (var el in doc.RootElement.EnumerateArray())
                {
                    if (!el.TryGetProperty("Index", out var idxProp)) continue;
                    double minZ = el.TryGetProperty("MinMm", out var minP) && minP.TryGetProperty("Z", out var mz) ? mz.GetDouble() : 0.0;
                    double maxZ = el.TryGetProperty("MaxMm", out var maxP) && maxP.TryGetProperty("Z", out var xz) ? xz.GetDouble() : 0.0;
                    double cz = el.TryGetProperty("CenterMm", out var cen) && cen.TryGetProperty("Z", out var czp) ? czp.GetDouble() : (minZ + maxZ) / 2.0;
                    // Horizontal planar face has dz ~ 0 (|nz| ~ 1.0); vertical/drafted side face has dz > 1 mm (|nz| ~ 0.0)
                    double nz = Math.Abs(maxZ - minZ) < 0.5 ? 1.0 : 0.0;
                    if (nz >= minAbsZ && nz <= maxAbsZ)
                        candidates.Add((idxProp.GetInt32(), cz));
                }
                if (candidates.Count > 0)
                {
                    if (preferMaxZ) candidates.Sort((a, b) => b.cz.CompareTo(a.cz));
                    return candidates.Take(maxCount).Select(c => c.idx).ToList();
                }
            }
        }
        catch { }
        return [.. fallback];
    }

    private static int ExtractEdgeByMidpointY(string json, bool negativeY, int fallback)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind == JsonValueKind.Array)
            {
                foreach (var el in doc.RootElement.EnumerateArray())
                {
                    if (el.TryGetProperty("Index", out var idx) &&
                        el.TryGetProperty("MidpointMm", out var mid) &&
                        mid.TryGetProperty("Y", out var yp) &&
                        mid.TryGetProperty("Z", out var zp))
                    {
                        double y = yp.GetDouble();
                        double z = zp.GetDouble();
                        if (Math.Abs(z) < 0.5 && (negativeY ? y < -10.0 : y > 10.0))
                            return idx.GetInt32();
                    }
                }
            }
        }
        catch { }
        return fallback;
    }

    private static string ExtractFeatureName(string opResultJson, string fallback)
    {
        try
        {
            using var doc = JsonDocument.Parse(opResultJson);
            if (doc.RootElement.TryGetProperty("FeatureName", out var fn) && !string.IsNullOrWhiteSpace(fn.GetString()))
                return fn.GetString()!;
        }
        catch { }
        return fallback;
    }

    private static List<Point2D> RegularPolygon(int sides, double radiusMm)
    {
        var pts = new List<Point2D>(sides);
        for (int i = 0; i < sides; i++)
        {
            double a = i * 2.0 * Math.PI / sides;
            pts.Add(new Point2D(Math.Round(radiusMm * Math.Cos(a), 4), Math.Round(radiusMm * Math.Sin(a), 4)));
        }
        return pts;
    }
}
