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

    [McpServerTool(Name = "cad_list_draft_annotations"), Description("Summarize the count of drawing views, dimensions, balloons/callouts, parts lists, GD&T feature control frames, datum frames, and surface finish symbols on the active Draft (.dft) sheet.")]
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

    [McpServerTool(Name = "cad_add_auxiliary_view"), Description("Add an auxiliary projected drawing view folded from an existing parent drawing view along a 2D fold line on the active Draft (.dft) sheet.")]
    public async Task<string> AddAuxiliaryViewAsync(
        [Description("1-based parent drawing view index (from cad_list_drawing_views).")] int sourceViewIndex,
        [Description("Fold line start X on sheet (mm).")] double foldStartXMm,
        [Description("Fold line start Y on sheet (mm).")] double foldStartYMm,
        [Description("Fold line end X on sheet (mm).")] double foldEndXMm,
        [Description("Fold line end Y on sheet (mm).")] double foldEndYMm,
        [Description("Target auxiliary view placement X on sheet (mm).")] double targetXMm,
        [Description("Target auxiliary view placement Y on sheet (mm).")] double targetYMm,
        CancellationToken ct = default)
    {
        var req = new AuxiliaryViewRequest(sourceViewIndex, foldStartXMm, foldStartYMm, foldEndXMm, foldEndYMm, targetXMm, targetYMm);
        var res = await cad.AddAuxiliaryViewAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_add_center_mark"), Description("Place a 2D center mark annotation at (xMm, yMm) on the active sheet of a Draft (.dft) document.")]
    public async Task<string> AddCenterMarkAsync(
        [Description("Sheet X coordinate (mm).")] double xMm,
        [Description("Sheet Y coordinate (mm).")] double yMm,
        CancellationToken ct = default)
    {
        var res = await cad.AddCenterMarkAsync(xMm, yMm, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_add_center_line"), Description("Place a 2D center line annotation between (startXMm, startYMm) and (endXMm, endYMm) on the active sheet of a Draft (.dft) document.")]
    public async Task<string> AddCenterLineAsync(
        [Description("Center line start X on sheet (mm).")] double startXMm,
        [Description("Center line start Y on sheet (mm).")] double startYMm,
        [Description("Center line end X on sheet (mm).")] double endXMm,
        [Description("Center line end Y on sheet (mm).")] double endYMm,
        CancellationToken ct = default)
    {
        var res = await cad.AddCenterLineAsync(startXMm, startYMm, endXMm, endYMm, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_add_draft_table"), Description("Add a general 2D drawing table (e.g. revision block, inspection table, tolerance schedule) to the active Draft (.dft) document.")]
    public async Task<string> AddDraftTableAsync(
        [Description("JSON array of column header strings, e.g. [\"Rev\",\"Date\",\"Description\"].")] string columnHeadersJson,
        [Description("Optional JSON 2D array of row cell values, e.g. [[\"A\",\"2026-12-17\",\"Initial release\"]].")] string? rowsJson = null,
        [Description("Optional table title banner.")] string? title = null,
        [Description("Table anchor X on sheet (mm, default 50).")] double originXMm = 50.0,
        [Description("Table anchor Y on sheet (mm, default 250).")] double originYMm = 250.0,
        [Description("Uniform column width (mm, default 40).")] double columnWidthMm = 40.0,
        CancellationToken ct = default)
    {
        var headers = JsonSerializer.Deserialize<List<string>>(columnHeadersJson, JsonOpts)
            ?? throw new ArgumentException("Invalid columnHeadersJson.", nameof(columnHeadersJson));
        IReadOnlyList<IReadOnlyList<string>>? rows = string.IsNullOrWhiteSpace(rowsJson)
            ? null
            : JsonSerializer.Deserialize<List<List<string>>>(rowsJson, JsonOpts)
                ?? throw new ArgumentException("Invalid rowsJson.", nameof(rowsJson));
        var req = new DraftTableRequest(headers, rows, title, originXMm, originYMm, columnWidthMm);
        var res = await cad.AddDraftTableAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_add_broken_out_section"), Description("Add a broken-out section cut on a 2D drawing view defined by a closed polygon boundary in sheet mm and cut depth in mm.")]
    public async Task<string> AddBrokenOutSectionAsync(
        [Description("1-based target drawing view index from cad_list_drawing_views.")] int targetViewIndex,
        [Description("JSON array of at least 3 {X, Y} boundary points in sheet coordinates (mm) forming a closed loop over the view.")] string boundaryPointsJson,
        [Description("Broken-out section cut depth into the view in mm (> 0).")] double depthMm,
        CancellationToken ct = default)
    {
        var pts = JsonSerializer.Deserialize<List<Point2D>>(boundaryPointsJson, JsonOpts)
            ?? throw new ArgumentException("Invalid boundaryPointsJson.", nameof(boundaryPointsJson));
        var res = await cad.AddBrokenOutSectionAsync(new BrokenOutSectionRequest(targetViewIndex, pts, depthMm), ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_add_feature_control_frame"), Description("Add a GD&T Feature Control Frame annotation (e.g. flatness, perpendicularity, position) to the active draft sheet.")]
    public async Task<string> AddFeatureControlFrameAsync(
        [Description("Primary frame text using Solid Edge GD&T codes or plain text, e.g. '%PL|0.05|A|B'.")] string primaryFrame,
        [Description("Annotation X position on sheet (mm).")] double originXMm,
        [Description("Annotation Y position on sheet (mm).")] double originYMm,
        [Description("Optional secondary composite frame text.")] string? secondaryFrame = null,
        [Description("Optional leader target X on sheet (mm); provide together with leaderTargetYMm.")] double? leaderTargetXMm = null,
        [Description("Optional leader target Y on sheet (mm); provide together with leaderTargetXMm.")] double? leaderTargetYMm = null,
        CancellationToken ct = default)
    {
        var res = await cad.AddFeatureControlFrameAsync(
            new FeatureControlFrameRequest(primaryFrame, originXMm, originYMm, secondaryFrame, leaderTargetXMm, leaderTargetYMm), ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_add_datum_frame"), Description("Add a GD&T Datum Frame identifier (e.g. 'A', 'B', 'C') to the active draft sheet.")]
    public async Task<string> AddDatumFrameAsync(
        [Description("Datum identifier text, e.g. 'A'.")] string datumText,
        [Description("Annotation X position on sheet (mm).")] double originXMm,
        [Description("Annotation Y position on sheet (mm).")] double originYMm,
        [Description("Optional leader target X on sheet (mm); provide together with leaderTargetYMm.")] double? leaderTargetXMm = null,
        [Description("Optional leader target Y on sheet (mm); provide together with leaderTargetXMm.")] double? leaderTargetYMm = null,
        CancellationToken ct = default)
    {
        var res = await cad.AddDatumFrameAsync(
            new DatumFrameRequest(datumText, originXMm, originYMm, leaderTargetXMm, leaderTargetYMm), ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_add_surface_finish_symbol"), Description("Add a surface finish / roughness texture symbol (Basic, Machined, or NoMaterialRemoval) to the active draft sheet.")]
    public async Task<string> AddSurfaceFinishSymbolAsync(
        [Description("Roughness specification string, e.g. 'Ra 1.6' or '3.2'.")] string roughnessValue,
        [Description("Symbol X position on sheet (mm).")] double originXMm,
        [Description("Symbol Y position on sheet (mm).")] double originYMm,
        [Description("Symbol type: Machined (default), Basic, or NoMaterialRemoval.")] string symbolType = "Machined",
        [Description("Optional production method text, e.g. 'Milled' or 'Ground'.")] string? productionMethod = null,
        [Description("Surface lay symbol: None (default), Perpendicular, Parallel, Crossed, Circular, Radial, Particulate, or Multi.")] string laySymbol = "None",
        [Description("Whether to display the all-around indicator (default false).")] bool allAround = false,
        CancellationToken ct = default)
    {
        var st = EnumParser.ParseStrict<SurfaceFinishType>(symbolType, nameof(symbolType));
        var lay = EnumParser.ParseStrict<SurfaceLayType>(laySymbol, nameof(laySymbol));
        var res = await cad.AddSurfaceFinishSymbolAsync(
            new SurfaceFinishSymbolRequest(roughnessValue, originXMm, originYMm, st, productionMethod, lay, allAround), ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    // === Tier 6 (#3): Engineering Symbols & Specialized Tables ===

    [McpServerTool(Name = "cad_add_weld_symbol"), Description("Add an AWS/ISO Weld Symbol annotation (Fillet, VGroove, Bevel, Spot, Seam, etc.) with size notes, tail process note, all-around, and field-weld flags to the active Draft sheet.")]
    public async Task<string> AddWeldSymbolAsync(
        [Description("Symbol X position on sheet (mm).")] double originXMm,
        [Description("Symbol Y position on sheet (mm).")] double originYMm,
        [Description("Top (other-side) weld type: Fillet (default), None, Spot, Seam, Bevel, VGroove, Slot, Square, UGroove, FlangeEdge, FlangeCorner, Backing, JGroove, FlareV, or FlareBevel.")] string topType = "Fillet",
        [Description("Bottom (arrow-side) weld type (default None).")] string bottomType = "None",
        [Description("Optional top-side size/length note, e.g. '6'.")] string? topNote = null,
        [Description("Optional bottom-side size/length note.")] string? bottomNote = null,
        [Description("Optional weld process tail note, e.g. 'GMAW' or 'TIG'.")] string? tailNote = null,
        [Description("Display all-around weld circle (default false).")] bool weldAllAround = false,
        [Description("Display field-weld flag (default false).")] bool weldInField = false,
        CancellationToken ct = default)
    {
        var req = new WeldSymbolRequest(
            originXMm, originYMm,
            EnumParser.ParseStrict<WeldSymbolType>(topType, nameof(topType)),
            EnumParser.ParseStrict<WeldSymbolType>(bottomType, nameof(bottomType)),
            topNote, bottomNote, tailNote, weldAllAround, weldInField);
        var res = await cad.AddWeldSymbolAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_add_datum_target"), Description("Add a GD&T Datum Target symbol (e.g. 'A1', area diameter '10') to the active Draft sheet.")]
    public async Task<string> AddDatumTargetAsync(
        [Description("Datum letter reference, e.g. 'A'.")] string datumReference,
        [Description("Symbol X position on sheet (mm).")] double originXMm,
        [Description("Symbol Y position on sheet (mm).")] double originYMm,
        [Description("Optional datum target number, e.g. '1'.")] string? datumNumber = null,
        [Description("Optional target area size string, e.g. '10' or 'Ø10'.")] string? datumAreaSize = null,
        [Description("Target type: Regular (default), Movable, or AlignedMovable.")] string targetType = "Regular",
        CancellationToken ct = default)
    {
        var req = new DatumTargetRequest(
            datumReference, originXMm, originYMm, datumNumber, datumAreaSize,
            EnumParser.ParseStrict<DatumTargetType>(targetType, nameof(targetType)));
        var res = await cad.AddDatumTargetAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_add_edge_condition_symbol"), Description("Add an ISO 13715 Edge Condition (Corner Annotation) symbol specifying burr/undercut tolerances on the active Draft sheet.")]
    public async Task<string> AddEdgeConditionSymbolAsync(
        [Description("Symbol X position on sheet (mm).")] double originXMm,
        [Description("Symbol Y position on sheet (mm).")] double originYMm,
        [Description("Optional upper tolerance text, e.g. '+0.3'.")] string? upperTolerance = null,
        [Description("Optional lower tolerance text, e.g. '-0.1'.")] string? lowerTolerance = null,
        [Description("Optional direction 1 tolerance text.")] string? direction1Tolerance = null,
        [Description("Optional direction 2 tolerance text.")] string? direction2Tolerance = null,
        CancellationToken ct = default)
    {
        var res = await cad.AddEdgeConditionSymbolAsync(
            new EdgeConditionSymbolRequest(originXMm, originYMm, upperTolerance, lowerTolerance, direction1Tolerance, direction2Tolerance), ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_add_draft_bend_table"), Description("Add a Sheet Metal Bend Table (DraftBendTables.Add) linked to a 2D Sheet Metal drawing view on the active Draft document.")]
    public async Task<string> AddDraftBendTableAsync(
        [Description("1-based drawing view index of a Sheet Metal (.psm) view (default 1).")] int sourceViewIndex = 1,
        [Description("Optional saved bend-table settings template name (default empty).")] string savedSettings = "",
        [Description("Automatically place bend balloons on the drawing view (default true).")] bool autoBalloon = true,
        CancellationToken ct = default)
    {
        var res = await cad.AddDraftBendTableAsync(new DraftBendTableRequest(sourceViewIndex, savedSettings, autoBalloon), ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }
}
