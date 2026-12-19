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

    [McpServerTool(Name = "cad_export_model"), Description("Export the active model to ParasolidText (.x_t), ParasolidBinary (.x_b), Step (.stp), Stl (.stl), ThreeMf (.3mf), Iges (.igs), Obj (.obj), or Dxf (.dxf).")]
    public async Task<string> ExportModelAsync(
        [Description("Destination file path.")] string outputPath,
        [Description("Format: ParasolidText, ParasolidBinary, Step, Stl, ThreeMf, Iges, Obj, or Dxf.")] string format = "ParasolidText",
        CancellationToken ct = default)
    {
        var fmt = EnumParser.ParseStrict<CadExportFormat>(format, nameof(format));
        var res = await cad.ExportAsync(outputPath, fmt, ct);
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

    [McpServerTool(Name = "cad_get_mass_properties"), Description("Compute volume (mm³), surface area (mm²), mass (g), and center of gravity (mm) of the active solid body.")]
    public async Task<string> GetMassPropertiesAsync(
        [Description("Material density in g/cm³ (default 7.85 for steel; 2.70 for aluminum; 1.24 for PLA).")] double densityGramsPerCm3 = 7.85,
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
