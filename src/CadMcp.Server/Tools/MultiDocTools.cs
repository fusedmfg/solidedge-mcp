using System.ComponentModel;
using System.Text.Json;
using CadMcp.Core.Abstractions;
using CadMcp.Core.Models;
using ModelContextProtocol.Server;

namespace CadMcp.Server.Tools;

[McpServerToolType]
public sealed class MultiDocTools(ICadBackend cad)
{
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    // === P2: ASSEMBLY DOCUMENTS & MATES ===

    [McpServerTool(Name = "cad_new_assembly"), Description("Create a new Solid Edge Assembly (.asm) document for multi-part assemblies.")]
    public async Task<string> NewAssemblyAsync(
        [Description("Optional path to a custom .asm template.")] string? templatePath = null,
        CancellationToken ct = default)
    {
        var doc = await cad.CreateNewAssemblyAsync(templatePath, ct);
        return JsonSerializer.Serialize(doc, JsonOpts);
    }

    [McpServerTool(Name = "cad_add_occurrence"), Description("Insert a part (.par) or sub-assembly (.asm) into the active Solid Edge assembly at an optional XYZ position (mm).")]
    public async Task<string> AddOccurrenceAsync(
        [Description("Full path to the .par or .asm file to insert.")] string filePath,
        [Description("Origin X coordinate (mm).")] double xMm = 0,
        [Description("Origin Y coordinate (mm).")] double yMm = 0,
        [Description("Origin Z coordinate (mm).")] double zMm = 0,
        CancellationToken ct = default)
    {
        var occ = await cad.AddAssemblyOccurrenceAsync(filePath, xMm, yMm, zMm, ct);
        return JsonSerializer.Serialize(occ, JsonOpts);
    }

    [McpServerTool(Name = "cad_list_occurrences"), Description("List all component occurrences and their positions in the active Solid Edge assembly.")]
    public async Task<string> ListOccurrencesAsync(CancellationToken ct = default)
    {
        var list = await cad.ListAssemblyOccurrencesAsync(ct);
        return JsonSerializer.Serialize(list, JsonOpts);
    }

    [McpServerTool(Name = "cad_add_mate"), Description("Add an Axial or Planar 3D assembly relationship (mate) between two occurrences in the active assembly.")]
    public async Task<string> AddMateAsync(
        [Description("First occurrence name from cad_list_occurrences.")] string occurrence1Name,
        [Description("Second occurrence name from cad_list_occurrences.")] string occurrence2Name,
        [Description("Mate type: 'Axial' or 'Planar'.")] string mateType = "Planar",
        [Description("1-based reference plane index on first occurrence (1=TopXY, 2=RightYZ, 3=FrontXZ).")] int refPlane1Index = 1,
        [Description("1-based reference plane index on second occurrence.")] int refPlane2Index = 1,
        [Description("Flip normal alignment.")] bool flipAlignment = false,
        CancellationToken ct = default)
    {
        var req = new AssemblyMateRequest(occurrence1Name, occurrence2Name, mateType, refPlane1Index, refPlane2Index, flipAlignment);
        var res = await cad.AddAssemblyMateAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    // === P2: SHEET METAL ===

    [McpServerTool(Name = "cad_new_sheet_metal"), Description("Create a new Solid Edge Sheet Metal (.psm) document with specified material thickness, bend radius, and K-factor.")]
    public async Task<string> NewSheetMetalAsync(
        [Description("Sheet thickness in millimeters (default 1.5).")] double thicknessMm = 1.5,
        [Description("Inside bend radius in millimeters (default 1.5).")] double bendRadiusMm = 1.5,
        [Description("Neutral K-factor (default 0.33).")] double kFactor = 0.33,
        CancellationToken ct = default)
    {
        var doc = await cad.CreateNewSheetMetalAsync(thicknessMm, bendRadiusMm, kFactor, ct);
        return JsonSerializer.Serialize(doc, JsonOpts);
    }

    [McpServerTool(Name = "cad_add_sheet_metal_tab"), Description("Create a rectangular sheet metal base tab in the active .psm document.")]
    public async Task<string> AddSheetMetalTabAsync(
        [Description("Tab width (mm).")] double widthMm,
        [Description("Tab depth (mm).")] double depthMm,
        [Description("Material thickness (mm).")] double thicknessMm = 1.5,
        [Description("Reference plane: TopXY, FrontXZ, RightYZ, Datum:<name-or-index>, or Face:<1-based-index>.")] string plane = "TopXY",
        CancellationToken ct = default)
    {
        var res = await cad.AddSheetMetalTabAsync(widthMm, depthMm, thicknessMm, PlaneReference.Parse(plane), ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_add_sheet_metal_flange"), Description("Add a bent sheet metal flange onto a specific 1-based edge index (from cad_query_edges).")]
    public async Task<string> AddSheetMetalFlangeAsync(
        [Description("1-based edge index from cad_query_edges.")] int edgeIndex,
        [Description("Flange length in millimeters.")] double lengthMm,
        [Description("Bend angle in degrees (default 90).")] double bendAngleDeg = 90.0,
        [Description("Inside bend radius in millimeters (default 1.5).")] double insideRadiusMm = 1.5,
        [Description("Flip bend direction.")] bool flipSide = false,
        CancellationToken ct = default)
    {
        var req = new SheetMetalFlangeRequest(edgeIndex, lengthMm, bendAngleDeg, insideRadiusMm, flipSide);
        var res = await cad.AddSheetMetalFlangeAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_export_flat_pattern_dxf"), Description("Export the unfolded sheet metal flat pattern directly to DXF for laser/waterjet cutting.")]
    public async Task<string> ExportFlatPatternDxfAsync(
        [Description("Destination DXF file path.")] string outputPath,
        CancellationToken ct = default)
    {
        var res = await cad.ExportFlatPatternDxfAsync(outputPath, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    // === P2: 2D ENGINEERING DRAWINGS (DRAFT) ===

    [McpServerTool(Name = "cad_new_draft"), Description("Create a new Solid Edge 2D Engineering Drawing (.dft) document.")]
    public async Task<string> NewDraftAsync(
        [Description("Optional custom .dft template path.")] string? templatePath = null,
        CancellationToken ct = default)
    {
        var doc = await cad.CreateNewDraftAsync(templatePath, ct);
        return JsonSerializer.Serialize(doc, JsonOpts);
    }

    [McpServerTool(Name = "cad_add_drawing_views"), Description("Place standard third-angle orthographic views (or a single configured/shaded view) of a .par/.asm/.psm model onto the active drawing sheet.")]
    public async Task<string> AddDrawingViewsAsync(
        [Description("Full path to the .par, .asm, or .psm model file.")] string modelFilePath,
        [Description("View scale factor (e.g. 1.0 for 1:1, 0.5 for 1:2).")] double scale = 1.0,
        [Description("Include an isometric view when placing standard orthographic views (default true).")] bool includeIsometric = true,
        [Description("Optional named assembly configuration (e.g. 'EXPLODE') when placing an assembly view.")] string? configurationName = null,
        [Description("Optional primary view orientation: Front (default), Top, Right, or Isometric.")] string? primaryView = null,
        [Description("Place only a single primary view centered on the sheet instead of the full orthographic layout (default false).")] bool singleViewOnly = false,
        [Description("Render the isometric view (or single view) as shaded with visible edges (default false).")] bool shadedWithEdges = false,
        CancellationToken ct = default)
    {
        var req = new DrawingViewsRequest(modelFilePath, scale, includeIsometric, configurationName, primaryView, singleViewOnly, shadedWithEdges);
        var res = await cad.AddDrawingViewsAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_export_drawing_pdf"), Description("Export the active 2D engineering drawing (.dft) to PDF.")]
    public async Task<string> ExportDrawingPdfAsync(
        [Description("Destination PDF file path.")] string outputPath,
        CancellationToken ct = default)
    {
        var res = await cad.ExportDrawingPdfAsync(outputPath, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }
}
