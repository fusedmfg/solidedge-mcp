using System.ComponentModel;
using System.Text.Json;
using CadMcp.Core.Abstractions;
using CadMcp.Core.Models;
using ModelContextProtocol.Server;

namespace CadMcp.Server.Tools;

[McpServerToolType]
public sealed class ReferenceGeometryTools(ICadBackend cad)
{
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };

    [McpServerTool(Name = "cad_create_coordinate_system"), Description("Create a user-defined 3D coordinate system (CSYS) in the active part document by origin offset (mm) and Euler rotations (degrees).")]
    public async Task<string> CreateCoordinateSystemAsync(
        [Description("X origin offset in mm (default 0).")] double xMm = 0,
        [Description("Y origin offset in mm (default 0).")] double yMm = 0,
        [Description("Z origin offset in mm (default 0).")] double zMm = 0,
        [Description("Rotation around X axis in degrees (default 0).")] double rotXDeg = 0,
        [Description("Rotation around Y axis in degrees (default 0).")] double rotYDeg = 0,
        [Description("Rotation around Z axis in degrees (default 0).")] double rotZDeg = 0,
        [Description("Optional name for the coordinate system.")] string? name = null,
        CancellationToken ct = default)
    {
        var res = await cad.CreateCoordinateSystemAsync(xMm, yMm, zMm, rotXDeg, rotYDeg, rotZDeg, name, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_list_coordinate_systems"), Description("List all coordinate systems in the active part document with 1-based index, name, origin (mm), and rotations (degrees).")]
    public async Task<string> ListCoordinateSystemsAsync(CancellationToken ct = default)
    {
        var list = await cad.ListCoordinateSystemsAsync(ct);
        return JsonSerializer.Serialize(list, JsonOpts);
    }

    [McpServerTool(Name = "cad_create_3d_sketch_lines"), Description("Create a 3D sketch containing one or more 3D line segments (e.g. piping/routing centerlines, space frames).")]
    public async Task<string> Create3DSketchLinesAsync(
        [Description("JSON array of 3D line segments in mm, e.g. [{\"startMm\":{\"x\":0,\"y\":0,\"z\":0},\"endMm\":{\"x\":50,\"y\":25,\"z\":30}}].")] string segmentsJson,
        [Description("Optional name for the 3D sketch.")] string? name = null,
        CancellationToken ct = default)
    {
        var segments = JsonSerializer.Deserialize<List<LineSegment3D>>(segmentsJson, JsonOpts)
            ?? throw new ArgumentException("Invalid segmentsJson.", nameof(segmentsJson));
        var res = await cad.Create3DSketchLinesAsync(segments, name, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_create_3d_sketch_spline"), Description("Create a 3D sketch containing a smooth 3D B-spline curve through 3D fit points in mm.")]
    public async Task<string> Create3DSketchSplineAsync(
        [Description("JSON array of 3D points in mm, e.g. [{\"x\":0,\"y\":0,\"z\":0},{\"x\":20,\"y\":10,\"z\":15},{\"x\":50,\"y\":25,\"z\":30}].")] string pointsJson,
        [Description("True to create a closed periodic 3D spline (requires >= 3 points), false for open (default).")] bool closed = false,
        [Description("Optional name for the 3D sketch.")] string? name = null,
        CancellationToken ct = default)
    {
        var pts = JsonSerializer.Deserialize<List<Point3D>>(pointsJson, JsonOpts)
            ?? throw new ArgumentException("Invalid pointsJson.", nameof(pointsJson));
        var res = await cad.Create3DSketchSplineAsync(pts, closed, name, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_get_pmi_summary"), Description("Query Product Manufacturing Information (PMI) visibility flags, dimension count, and PMI model view names on the active document.")]
    public async Task<string> GetPmiSummaryAsync(CancellationToken ct = default)
    {
        var res = await cad.GetPmiSummaryAsync(ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_set_pmi_visibility"), Description("Toggle PMI master visibility, dimension visibility, and/or annotation visibility on the active document.")]
    public async Task<string> SetPmiVisibilityAsync(
        [Description("Optional master PMI visibility flag.")] bool? show = null,
        [Description("Optional PMI dimensions visibility flag.")] bool? showDimensions = null,
        [Description("Optional PMI annotations visibility flag.")] bool? showAnnotations = null,
        CancellationToken ct = default)
    {
        var res = await cad.SetPmiVisibilityAsync(show, showDimensions, showAnnotations, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_create_pmi_model_view"), Description("Create a named PMI Model View (MBD view) in the active part document.")]
    public async Task<string> CreatePmiModelViewAsync(
        [Description("Name for the PMI model view (e.g. 'IsoInspection').")] string name,
        [Description("Optional PMIRenderModeConstants integer value (default 1).")] int renderMode = 1,
        CancellationToken ct = default)
    {
        var res = await cad.CreatePmiModelViewAsync(name, renderMode, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    // === Tier 6 (#27): 3D PMI & Model-Based Definition (MBD) Authoring ===

    [McpServerTool(Name = "cad_add_pmi_dimension"), Description("Add a 3D PMI linear dimension measuring a 1-based solid body edge on the specified PMI plane (Part/SheetMetal).")]
    public async Task<string> AddPmiLinearDimensionAsync(
        [Description("1-based solid body edge index from cad_query_edges.")] int edgeIndex,
        [Description("PMI annotation plane: " + ToolDescriptions.BuiltInPlanes + ", Datum:<name>, or Face:<index>.")] string plane = "TopXY",
        [Description("Optional plane offset in mm (default 0).")] double planeOffsetMm = 0.0,
        CancellationToken ct = default)
    {
        var res = await cad.AddPmiLinearDimensionAsync(new PmiLinearDimensionRequest(edgeIndex, PlaneReference.Parse(plane), planeOffsetMm), ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_add_pmi_feature_control_frame"), Description("Add a 3D PMI GD&T Feature Control Frame anchored to a 1-based solid body edge.")]
    public async Task<string> AddPmiFeatureControlFrameAsync(
        [Description("1-based solid body edge index from cad_query_edges.")] int edgeIndex,
        [Description("Primary GD&T frame text, e.g. '%FL|0.05' or '%PL|0.02|A'.")] string primaryFrame,
        [Description("Optional secondary composite frame text.")] string? secondaryFrame = null,
        [Description("PMI annotation plane: " + ToolDescriptions.BuiltInPlanes + ", Datum:<name>, or Face:<index>.")] string plane = "TopXY",
        [Description("Optional plane offset in mm (default 0).")] double planeOffsetMm = 0.0,
        CancellationToken ct = default)
    {
        var res = await cad.AddPmiFeatureControlFrameAsync(new PmiFeatureControlFrameRequest(edgeIndex, primaryFrame, secondaryFrame, PlaneReference.Parse(plane), planeOffsetMm), ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_add_pmi_datum_frame"), Description("Add a 3D PMI GD&T Datum Frame (e.g. 'A', 'B', 'C') anchored to a 1-based solid body edge.")]
    public async Task<string> AddPmiDatumFrameAsync(
        [Description("1-based solid body edge index from cad_query_edges.")] int edgeIndex,
        [Description("Datum identifier text, e.g. 'A'.")] string datumText,
        [Description("PMI annotation plane: " + ToolDescriptions.BuiltInPlanes + ", Datum:<name>, or Face:<index>.")] string plane = "TopXY",
        [Description("Optional plane offset in mm (default 0).")] double planeOffsetMm = 0.0,
        CancellationToken ct = default)
    {
        var res = await cad.AddPmiDatumFrameAsync(new PmiDatumFrameRequest(edgeIndex, datumText, PlaneReference.Parse(plane), planeOffsetMm), ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_add_pmi_callout"), Description("Add a 3D PMI Callout or Balloon note anchored to a 1-based solid body edge.")]
    public async Task<string> AddPmiCalloutAsync(
        [Description("1-based solid body edge index from cad_query_edges.")] int edgeIndex,
        [Description("Note/callout text, e.g. 'BREAK ALL EDGES 0.5MM'.")] string text,
        [Description("True for callout style (default), false for circular balloon.")] bool isCallout = true,
        [Description("PMI annotation plane: " + ToolDescriptions.BuiltInPlanes + ", Datum:<name>, or Face:<index>.")] string plane = "TopXY",
        [Description("Optional plane offset in mm (default 0).")] double planeOffsetMm = 0.0,
        CancellationToken ct = default)
    {
        var res = await cad.AddPmiCalloutAsync(new PmiCalloutRequest(edgeIndex, text, isCallout, PlaneReference.Parse(plane), planeOffsetMm), ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_add_pmi_surface_finish"), Description("Add a 3D PMI Surface Finish / roughness texture symbol anchored to a 1-based solid body edge.")]
    public async Task<string> AddPmiSurfaceFinishAsync(
        [Description("1-based solid body edge index from cad_query_edges.")] int edgeIndex,
        [Description("Roughness specification string, e.g. 'Ra 1.6'.")] string roughnessValue,
        [Description("Symbol type: Machined (default), Basic, or NoMaterialRemoval.")] string symbolType = "Machined",
        [Description("Optional production method text, e.g. 'Ground'.")] string? productionMethod = null,
        [Description("Surface lay symbol: None (default), Perpendicular, Parallel, Crossed, Circular, Radial, Particulate, or Multi.")] string laySymbol = "None",
        [Description("PMI annotation plane: " + ToolDescriptions.BuiltInPlanes + ", Datum:<name>, or Face:<index>.")] string plane = "TopXY",
        [Description("Optional plane offset in mm (default 0).")] double planeOffsetMm = 0.0,
        CancellationToken ct = default)
    {
        var st = EnumParser.ParseStrict<SurfaceFinishType>(symbolType, nameof(symbolType));
        var lay = EnumParser.ParseStrict<SurfaceLayType>(laySymbol, nameof(laySymbol));
        var res = await cad.AddPmiSurfaceFinishAsync(new PmiSurfaceFinishRequest(edgeIndex, roughnessValue, st, productionMethod, lay, PlaneReference.Parse(plane), planeOffsetMm), ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_add_pmi_weld_symbol"), Description("Add a 3D PMI AWS/ISO Weld Symbol anchored to a 1-based solid body edge.")]
    public async Task<string> AddPmiWeldSymbolAsync(
        [Description("1-based solid body edge index from cad_query_edges.")] int edgeIndex,
        [Description("Top weld type: Fillet (default), None, Spot, Seam, Bevel, VGroove, Slot, Square, UGroove, FlangeEdge, FlangeCorner, Backing, JGroove, FlareV, or FlareBevel.")] string topType = "Fillet",
        [Description("Bottom weld type (default None).")] string bottomType = "None",
        [Description("Optional top-side size note, e.g. '5'.")] string? topNote = null,
        [Description("Optional bottom-side size note.")] string? bottomNote = null,
        [Description("Optional weld process tail note, e.g. 'GMAW'.")] string? tailNote = null,
        [Description("Display all-around weld circle (default false).")] bool weldAllAround = false,
        [Description("Display field-weld flag (default false).")] bool weldInField = false,
        [Description("PMI annotation plane: " + ToolDescriptions.BuiltInPlanes + ", Datum:<name>, or Face:<index>.")] string plane = "TopXY",
        [Description("Optional plane offset in mm (default 0).")] double planeOffsetMm = 0.0,
        CancellationToken ct = default)
    {
        var req = new PmiWeldSymbolRequest(
            edgeIndex,
            EnumParser.ParseStrict<WeldSymbolType>(topType, nameof(topType)),
            EnumParser.ParseStrict<WeldSymbolType>(bottomType, nameof(bottomType)),
            topNote, bottomNote, tailNote, weldAllAround, weldInField,
            PlaneReference.Parse(plane), planeOffsetMm);
        var res = await cad.AddPmiWeldSymbolAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }
}
