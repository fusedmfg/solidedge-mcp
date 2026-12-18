using System.ComponentModel;
using System.Text.Json;
using CadMcp.Core.Abstractions;
using CadMcp.Core.Models;
using ModelContextProtocol.Server;

namespace CadMcp.Server.Tools;

[McpServerToolType]
public sealed class DraftTools(ICadBackend cad)
{
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };

    [McpServerTool(Name = "cad_list_drawing_views"), Description("List all 2D drawing views on the active sheet of a Draft (.dft) document with scale, origin (mm), and 2D entity counts.")]
    public async Task<string> ListDrawingViewsAsync(CancellationToken ct = default)
    {
        var res = await cad.ListDrawingViewsAsync(ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_add_drawing_dimension"), Description("Add a 2D length dimension, diameter dimension, or retrieve model dimensions onto a drawing view in the active Draft (.dft) document.")]
    public async Task<string> AddDrawingDimensionAsync(
        [Description("1-based drawing view index from cad_list_drawing_views.")] int viewIndex,
        [Description("Dimension mode: LineLength, CircleDiameter, or RetrieveModelDimensions.")] string mode = "LineLength",
        [Description("1-based 2D entity index (DVLines2d for LineLength, DVCircles2d for CircleDiameter). Ignored for RetrieveModelDimensions.")] int entityIndex = 1,
        CancellationToken ct = default)
    {
        var parsedMode = EnumParser.ParseStrict<DrawingDimensionMode>(mode, nameof(mode));
        var res = await cad.AddDrawingDimensionAsync(viewIndex, parsedMode, entityIndex, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_add_drawing_callout"), Description("Add a callout note or balloon annotation at (xMm, yMm) on the active sheet of a Draft (.dft) document.")]
    public async Task<string> AddDrawingCalloutAsync(
        [Description("Sheet X coordinate (mm).")] double xMm,
        [Description("Sheet Y coordinate (mm).")] double yMm,
        [Description("Primary callout or balloon text.")] string text,
        [Description("Optional secondary lower text.")] string? lowerText = null,
        [Description("True for callout note (default), false for circular balloon.")] bool isCallout = true,
        CancellationToken ct = default)
    {
        var res = await cad.AddDrawingCalloutAsync(xMm, yMm, text, lowerText, isCallout, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_add_parts_list"), Description("Generate an associative BOM Parts List table linked to an assembly drawing view on the active Draft (.dft) document and return its headers and rows.")]
    public async Task<string> AddPartsListAsync(
        [Description("1-based assembly drawing view index (default 1).")] int viewIndex = 1,
        [Description("Automatically place item balloons on the drawing view (default false).")] bool autoBalloon = false,
        [Description("Link to active assembly configuration (default true).")] bool linkToActive = true,
        CancellationToken ct = default)
    {
        var res = await cad.AddPartsListAsync(viewIndex, autoBalloon, linkToActive, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_list_draft_annotations"), Description("Summarize the count of drawing views, dimensions, balloons/callouts, and parts lists on the active Draft (.dft) sheet.")]
    public async Task<string> ListDraftAnnotationsAsync(CancellationToken ct = default)
    {
        var res = await cad.ListDraftAnnotationsAsync(ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_list_draft_sheets"), Description("List all working sheets in the active Draft (.dft) document, showing index, name, active state, and drawing view count.")]
    public async Task<string> ListDraftSheetsAsync(CancellationToken ct = default)
    {
        var res = await cad.ListDraftSheetsAsync(ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_manage_draft_sheet"), Description("Add, Activate, Rename, or Delete a working sheet in the active Draft (.dft) document.")]
    public async Task<string> ManageDraftSheetAsync(
        [Description("Action: Add, Activate, Rename, or Delete.")] string action,
        [Description("Working sheet name or 1-based index (optional for Add; required for Activate, Rename, Delete).")] string? sheetNameOrIndex = null,
        [Description("New sheet name (required when action is Rename).")] string? newName = null,
        CancellationToken ct = default)
    {
        var parsed = EnumParser.ParseStrict<DraftSheetAction>(action, nameof(action));
        var res = await cad.ManageDraftSheetAsync(parsed, sheetNameOrIndex, newName, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_add_detail_view"), Description("Add a circular magnified detail view from an existing parent drawing view on the active Draft (.dft) sheet.")]
    public async Task<string> AddDetailViewAsync(
        [Description("1-based parent drawing view index (from cad_list_drawing_views).")] int sourceViewIndex,
        [Description("Detail envelope center X on sheet (mm).")] double centerXMm,
        [Description("Detail envelope center Y on sheet (mm).")] double centerYMm,
        [Description("Detail envelope circle radius on sheet (mm).")] double radiusMm,
        [Description("Magnification scale factor (e.g. 2.0 for 2:1).")] double scale,
        [Description("Target detail view center X on sheet (mm).")] double targetXMm,
        [Description("Target detail view center Y on sheet (mm).")] double targetYMm,
        [Description("Create an independent detail view (default false).")] bool independent = false,
        CancellationToken ct = default)
    {
        var req = new DetailViewRequest(sourceViewIndex, centerXMm, centerYMm, radiusMm, scale, targetXMm, targetYMm, independent);
        var res = await cad.AddDetailViewAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_add_section_view"), Description("Add a 2D cross-section view by placing a cutting plane line across a parent drawing view on the active Draft (.dft) sheet.")]
    public async Task<string> AddSectionViewAsync(
        [Description("1-based parent drawing view index (from cad_list_drawing_views).")] int sourceViewIndex,
        [Description("Cutting plane line start X on sheet (mm).")] double lineStartXMm,
        [Description("Cutting plane line start Y on sheet (mm).")] double lineStartYMm,
        [Description("Cutting plane line end X on sheet (mm).")] double lineEndXMm,
        [Description("Cutting plane line end Y on sheet (mm).")] double lineEndYMm,
        [Description("Target section view center X on sheet (mm).")] double targetXMm,
        [Description("Target section view center Y on sheet (mm).")] double targetYMm,
        CancellationToken ct = default)
    {
        var req = new SectionViewRequest(sourceViewIndex, lineStartXMm, lineStartYMm, lineEndXMm, lineEndYMm, targetXMm, targetYMm);
        var res = await cad.AddSectionViewAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }
}
