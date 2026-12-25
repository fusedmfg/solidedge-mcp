using System.ComponentModel;
using System.Text.Json;
using CadMcp.Core.Abstractions;
using CadMcp.Core.Models;
using ModelContextProtocol.Server;

namespace CadMcp.Server.Tools;

[McpServerToolType]
public sealed class InteropTools(ICadBackend cad)
{
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    [McpServerTool(Name = "cad_export_parasolid"), Description("Export the active Solid Edge part as a lossless native Parasolid transmit file (.x_t or .x_b) for zero-loss interchange with Parasolid-based CAD applications.")]
    public async Task<string> ExportParasolidAsync(
        [Description("Destination file path (e.g. 'C:\\temp\\gear.x_t').")] string outputPath,
        [Description("Set true for binary Parasolid (.x_b), false for text Parasolid (.x_t, default).")] bool binary = false,
        CancellationToken ct = default)
    {
        var fmt = binary ? CadExportFormat.ParasolidBinary : CadExportFormat.ParasolidText;
        var res = await cad.ExportAsync(outputPath, fmt, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_export_model"), Description("Export the active model to ParasolidText (.x_t), ParasolidBinary (.x_b), Step (.stp), Stl (.stl), ThreeMf (.3mf), Iges (.igs), Obj (.obj), or Dxf (.dxf). Mesh formats (ThreeMf, Stl, Obj) export watertight millimeters directly via Parasolid Body.GetFacetData (defaults: 0.01 mm chord, 5.0° angle). For Part (.par) documents, Dxf projects the primary planar face 1:1 in mm and validates a non-empty ENTITIES section.")]
    public async Task<string> ExportModelAsync(
        [Description("Destination file path.")] string outputPath,
        [Description("Format: ParasolidText, ParasolidBinary, Step, Stl, ThreeMf, Iges, Obj, or Dxf.")] string format = "ParasolidText",
        [Description("Optional chord height tolerance in mm for ThreeMf/Stl/Obj mesh exports (default 0.01 mm; range (0, 10]).")] double? chordToleranceMm = null,
        [Description("Optional surface plane angle tolerance in degrees for ThreeMf/Stl/Obj mesh exports (default 5.0°; range (0, 90]).")] double? angleToleranceDeg = null,
        CancellationToken ct = default)
    {
        var fmt = EnumParser.ParseStrict<CadExportFormat>(format, nameof(format));
        var res = await cad.ExportAsync(outputPath, fmt, chordToleranceMm, angleToleranceDeg, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_import_model"), Description("Import a Parasolid (.x_t/.x_b) or STEP (.stp) file into the active Solid Edge part.")]
    public async Task<string> ImportModelAsync(
        [Description("Full path to the .x_t, .x_b, or .stp file.")] string filePath,
        CancellationToken ct = default)
    {
        var res = await cad.ImportParasolidOrStepAsync(filePath, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_import_mesh"), Description("Import an .stl, .3mf, or .obj mesh file into Solid Edge 2026 as a native convergent facet body (defaults STL units to millimeters, scales all multi-shell bodies uniformly or non-uniformly, and converts .3mf natively with unit/transform preservation).")]
    public async Task<string> ImportMeshAsync(
        [Description("Full path to the .stl, .3mf, or .obj mesh file.")] string filePath,
        [Description("Optional X scale factor (default 1.0). Applied across all imported bodies.")] double scaleX = 1.0,
        [Description("Optional Y scale factor (default 1.0). Applied across all imported bodies.")] double scaleY = 1.0,
        [Description("Optional Z scale factor (default 1.0). Applied across all imported bodies.")] double scaleZ = 1.0,
        [Description("Optional explicit Solid Edge metric part template (.par) path (auto-detected by default).")] string? templatePath = null,
        [Description("Source unit for unitless .stl files: 'mm' (default), 'inch', 'cm', 'm', 'ft', or 'native' (use Solid Edge SESTL.ini default as-is). Ignored for self-describing .3mf files.")] string importUnits = "mm",
        CancellationToken ct = default)
    {
        var res = await cad.ImportMeshAsync(new ImportMeshRequest(filePath, scaleX, scaleY, scaleZ, templatePath, importUnits), ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_repair_mesh"), Description("Clean, heal, optimize, and fill holes on the active convergent mesh or B-Rep body (Model.HealAndOptimizeWithMeshOptions).")]
    public async Task<string> RepairMeshAsync(
        [Description("Heal body topology (default true).")] bool heal = true,
        [Description("Optimize body geometry (default true).")] bool optimize = true,
        [Description("Clean redundant edges/facets (default true).")] bool clean = true,
        [Description("Run full body optimization (default false).")] bool fullBodyOptimize = false,
        [Description("Delete problematic facets during cleanup (default false).")] bool deleteFacets = false,
        [Description("Fill open mesh holes (default true).")] bool fillHoles = true,
        [Description("Hole fill surface style: Linear (default), Refined, Tangent, or Curvature.")] string fillHoleType = "Linear",
        CancellationToken ct = default)
    {
        var res = await cad.RepairMeshAsync(new MeshRepairRequest(heal, optimize, clean, fullBodyOptimize, deleteFacets, fillHoles, fillHoleType), ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_extract_mesh_sections"), Description("Extract parallel cross-section intersection curves from an imported convergent mesh or B-Rep body along a series of offset planes (startOffsetMm..endOffsetMm by stepMm), with optional 2D polyline sampling and direct standalone Sketch creation.")]
    public async Task<string> ExtractMeshSectionsAsync(
        [Description("Base sectioning plane: " + ToolDescriptions.BuiltInPlanes + ", Datum:<name>, or Face:<index>.")] string basePlane = "TopXY",
        [Description("Start plane offset in mm.")] double startOffsetMm = 0.0,
        [Description("End plane offset in mm.")] double endOffsetMm = 100.0,
        [Description("Offset step between sections in mm (must be > 0).")] double stepMm = 10.0,
        [Description("Sample extracted section edges into ordered 2D closed polylines (mm) in the JSON response (default false).")] bool samplePolylines = false,
        [Description("Materialize each extracted section directly as a named standalone doc.Sketches node (default false).")] bool createSketches = false,
        [Description("When createSketches=true, fit each loop as a smooth cubic B-spline instead of polygon lines (default false).")] bool smoothSpline = false,
        [Description("Chord sampling tolerance in mm when samplePolylines or createSketches is true (default 0.25).")] double sampleToleranceMm = 0.25,
        [Description("Name prefix for created standalone sketches when createSketches=true (default 'Section').")] string? sketchNamePrefix = null,
        [Description("Delete temporary construction IntersectionCurve features after sampling/sketch creation (default false).")] bool deleteIntersectionCurvesAfter = false,
        CancellationToken ct = default)
    {
        var res = await cad.ExtractMeshSectionsAsync(new ExtractMeshSectionsRequest(
            PlaneReference.Parse(basePlane),
            startOffsetMm,
            endOffsetMm,
            stepMm,
            samplePolylines,
            createSketches,
            smoothSpline,
            sampleToleranceMm,
            sketchNamePrefix,
            deleteIntersectionCurvesAfter), ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_get_mass_properties"), Description("Compute volume (mm³), surface area (mm², 0 when Solid Edge returns -1 for assemblies), mass (g), and center of gravity (mm) of the active Part, Sheet Metal, or Assembly (.asm) document (reflects AssemblyFeatures and AssemblyBodies on assemblies).")]
    public async Task<string> GetMassPropertiesAsync(
        [Description("Material density in g/cm³ (default 7.85 for steel; 2.70 for aluminum; 1.24 for PLA). On assemblies, used only when occurrences have no assigned material mass (mass == 0).")] double densityGramsPerCm3 = 7.85,
        CancellationToken ct = default)
    {
        var res = await cad.GetMassPropertiesAsync(densityGramsPerCm3, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_get_bounding_box"), Description("Get the exact 3D bounding box (min, max, and extents in mm) of the active Part, Sheet Metal, or Assembly (.asm) document. For Assemblies, also returns Extremes (the occurrence and sub-occurrence path defining each of XMin, XMax, YMin, YMax, ZMin, ZMax) and optionally per-occurrence world-space bounding boxes.")]
    public async Task<string> GetBoundingBoxAsync(
        [Description("For Assembly documents (.asm), include hidden occurrences in the aggregate world-space bounding box (default false).")] bool includeHidden = false,
        [Description("For Assembly documents (.asm), include each included occurrence's world-space min/max bounding box in the Occurrences list (default false).")] bool includePerOccurrence = false,
        CancellationToken ct = default)
    {
        var res = await cad.GetBoundingBoxAsync(includeHidden, includePerOccurrence, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_set_camera"), Description("Align the Solid Edge viewport camera to a standard view preset (Isometric, Front, Back, Top, Bottom, Left, Right).")]
    public async Task<string> SetCameraAsync(
        [Description("Camera preset: Isometric, Front, Back, Top, Bottom, Left, Right.")] string preset = "Isometric",
        CancellationToken ct = default)
    {
        var res = await cad.SetCameraViewAsync(EnumParser.ParseStrict<CameraPreset>(preset, nameof(preset)), ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_capture_viewport"), Description("Capture a PNG/JPG screenshot of the Solid Edge viewport for visual inspection.")]
    public async Task<string> CaptureViewportAsync(
        [Description("Destination image path (e.g. 'C:\\temp\\preview.png').")] string outputPath,
        [Description("Image width in pixels (default 1280).")] int width = 1280,
        [Description("Image height in pixels (default 720).")] int height = 720,
        CancellationToken ct = default)
    {
        var res = await cad.CaptureViewportAsync(outputPath, width, height, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }
}
