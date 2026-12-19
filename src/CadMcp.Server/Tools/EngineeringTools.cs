using System.ComponentModel;
using System.Text.Json;
using CadMcp.Core.Abstractions;
using CadMcp.Core.Engineering;
using CadMcp.Core.Models;
using ModelContextProtocol.Server;

namespace CadMcp.Server.Tools;

[McpServerToolType]
public sealed class EngineeringTools(ICadBackend cad)
{
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    [McpServerTool(Name = "cad_calculate_thread"), Description("Calculate exact ISO 68-1/261 Metric or ANSI/ASME B1.1 Unified thread geometry (major, pitch, minor diameters, tap drill, clearance holes). Runs cross-platform without requiring Solid Edge.")]
    public static string CalculateThread(
        [Description("Thread designation, e.g. 'M8', 'M10x1.25', 'M12', '1/4-20 UNC', '#10-32 UNF', '3/8-16'.")] string designation)
    {
        var spec = ThreadCatalog.Resolve(designation);
        return JsonSerializer.Serialize(spec, JsonOpts);
    }

    [McpServerTool(Name = "cad_list_standard_threads"), Description("List built-in standard ISO Metric and ANSI Unified thread designations.")]
    public static string ListStandardThreads(
        [Description("Optional filter: 'ISO', 'ANSI', or omit for both.")] string? standard = null)
    {
        ThreadStandard? filter = standard?.ToUpperInvariant() switch
        {
            "ISO" or "METRIC" => ThreadStandard.IsoMetric,
            "ANSI" or "ASME" or "UNIFIED" or "INCH" => ThreadStandard.AnsiUnified,
            _ => null
        };
        return JsonSerializer.Serialize(ThreadCatalog.ListStandardDesignations(filter), JsonOpts);
    }

    [McpServerTool(Name = "cad_create_thread"), Description("Model an industry-spec ISO 68-1 or ANSI/ASME B1.1 external or internal thread in Solid Edge (supports true 3D helical physical threads ready for 3D printing or Parasolid export).")]
    public async Task<string> CreateThreadAsync(
        [Description("ISO or ANSI designation, e.g. 'M10', 'M12x1.25', '1/4-20 UNC', '3/8-16 UNC', '#10-32 UNF'.")] string designation,
        [Description("Threaded length in millimeters.")] double lengthMm,
        [Description("False for external bolt/shaft thread, true for internal nut/bore thread.")] bool isInternal = false,
        [Description("True to cut true 3D helical geometry; false for cosmetic/blank preparation.")] bool physical3DThread = true,
        [Description("True for left-hand thread, false for standard right-hand thread.")] bool leftHand = false,
        [Description("Center X coordinate (mm).")] double centerXMm = 0,
        [Description("Center Y coordinate (mm).")] double centerYMm = 0,
        [Description("Axial start offset (mm).")] double startOffsetMm = 0,
        [Description("Axis reference plane: TopXY (Z axis) or FrontXZ (Y axis).")] string axisPlane = "TopXY",
        [Description("Automatically create the blank cylinder/nut if the part document is empty.")] bool createBaseCylinderIfEmpty = true,
        CancellationToken ct = default)
    {
        var req = new ThreadFeatureRequest(
            designation, lengthMm, isInternal, physical3DThread, leftHand,
            centerXMm, centerYMm, startOffsetMm,
            EnumParser.ParseStrict<StandardPlane>(axisPlane, nameof(axisPlane)),
            createBaseCylinderIfEmpty);
        var res = await cad.CreateThreadFeatureAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_calculate_gear"), Description("Calculate exact ISO 53 / DIN 3960 (Metric Module) or ANSI / AGMA 2001 (Diametral Pitch) spur or helical involute gear geometry and optional mating center distance. Runs cross-platform.")]
    public static string CalculateGear(
        [Description("Standard: 'ISO' (module in mm) or 'ANSI' (diametral pitch in teeth/inch).")] string standard,
        [Description("Number of teeth (6 to 300).")] int teeth,
        [Description("Normal module in mm (for ISO, e.g. 2.0) OR Diametral Pitch (for ANSI, e.g. 12).")] double moduleOrDP,
        [Description("Face width in millimeters.")] double faceWidthMm = 15.0,
        [Description("Normal pressure angle in degrees (standard: 20, 14.5, or 25).")] double pressureAngleDeg = 20.0,
        [Description("Helix angle in degrees (0 for spur gear; e.g. 15 or 20 for helical gear).")] double helixAngleDeg = 0.0,
        [Description("Profile shift coefficient x (default 0.0).")] double profileShift = 0.0,
        [Description("Circular backlash allowance in mm (default 0.0).")] double backlashMm = 0.0,
        [Description("Optional center bore diameter in mm.")] double? boreDiameterMm = null,
        [Description("Include DIN 6885 keyway sizing if boreDiameterMm is set.")] bool includeKeyway = false,
        [Description("Optional mating gear teeth count to also compute exact center distance (mm).")] int? matingGearTeeth = null)
    {
        var req = new GearFeatureRequest(
            standard, teeth, moduleOrDP, faceWidthMm,
            pressureAngleDeg, helixAngleDeg, false, profileShift, backlashMm,
            boreDiameterMm, includeKeyway);
        var spec = GearGenerator.Calculate(req);

        double? centerDistanceMm = null;
        if (matingGearTeeth is > 0)
        {
            var mateSpec = GearGenerator.Calculate(req with { Teeth = matingGearTeeth.Value, BoreDiameterMm = null, IncludeKeyway = false });
            centerDistanceMm = GearGenerator.CalculateCenterDistanceMm(spec, mateSpec);
        }

        return JsonSerializer.Serialize(new { Gear = spec, MatingCenterDistanceMm = centerDistanceMm }, JsonOpts);
    }

    [McpServerTool(Name = "cad_create_gear"), Description("Model an exact 3D involute spur or helical gear to ISO 53 / DIN 3960 (Module) or ANSI / AGMA 2001 (Diametral Pitch) specs in Solid Edge 2026, with optional bore and DIN 6885 keyway.")]
    public async Task<string> CreateGearAsync(
        [Description("Standard: 'ISO' (module in mm) or 'ANSI' (diametral pitch in teeth/inch).")] string standard,
        [Description("Number of teeth (6 to 300).")] int teeth,
        [Description("Normal module in mm (for ISO, e.g. 2.0) OR Diametral Pitch (for ANSI, e.g. 12).")] double moduleOrDP,
        [Description("Gear face width in millimeters.")] double faceWidthMm,
        [Description("Normal pressure angle in degrees (default 20.0; ANSI also uses 14.5 or 25).")] double pressureAngleDeg = 20.0,
        [Description("Helix angle in degrees (0 for spur gear; >0 for helical gear).")] double helixAngleDeg = 0.0,
        [Description("True for left-hand helix, false for right-hand helix.")] bool leftHandHelix = false,
        [Description("Profile shift coefficient x (default 0.0).")] double profileShift = 0.0,
        [Description("Circular backlash allowance in mm (default 0.0).")] double backlashMm = 0.0,
        [Description("Optional center bore diameter in mm.")] double? boreDiameterMm = null,
        [Description("Cut a standard DIN 6885 keyway in the bore.")] bool includeKeyway = false,
        [Description("Sketch plane: " + ToolDescriptions.BuiltInPlanes + ", Datum:<name-or-index>, or Face:<1-based-index>.")] string plane = "TopXY",
        [Description("Plane offset from origin (mm).")] double planeOffsetMm = 0.0,
        [Description("Optional angular tooth phase offset in degrees (e.g. 180.0 / teeth for half-tooth meshing alignment).")] double rotationOffsetDeg = 0.0,
        CancellationToken ct = default)
    {
        var req = new GearFeatureRequest(
            standard, teeth, moduleOrDP, faceWidthMm,
            pressureAngleDeg, helixAngleDeg, leftHandHelix,
            profileShift, backlashMm, boreDiameterMm, includeKeyway,
            PlaneReference.Parse(plane),
            planeOffsetMm,
            rotationOffsetDeg);
        var res = await cad.CreateGearFeatureAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }
}
