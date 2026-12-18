using System.ComponentModel;
using System.Text.Json;
using CadMcp.Core.Abstractions;
using CadMcp.Core.Models;
using ModelContextProtocol.Server;

namespace CadMcp.Server.Tools;

[McpServerToolType]
public sealed class SheetMetalTools(ICadBackend cad)
{
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };

    [McpServerTool(Name = "cad_get_sheet_metal_bend_table"), Description("Inspect the active Sheet Metal (.psm) document's global parameters (thickness, bend radius, relief width/length, K-factor) and complete Bend Table.")]
    public async Task<string> GetSheetMetalBendTableAsync(CancellationToken ct = default)
    {
        var res = await cad.GetSheetMetalBendTableAsync(ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_set_sheet_metal_globals"), Description("Update global sheet metal parameters (thickness, bend radius, relief width, relief length, K-factor) on the active .psm document.")]
    public async Task<string> SetSheetMetalGlobalsAsync(
        [Description("Optional material thickness (mm).")] double? thicknessMm = null,
        [Description("Optional default inside bend radius (mm).")] double? bendRadiusMm = null,
        [Description("Optional bend relief width (mm).")] double? reliefWidthMm = null,
        [Description("Optional bend relief length/depth (mm).")] double? reliefLengthMm = null,
        [Description("Optional neutral K-factor (0..1].")] double? kFactor = null,
        CancellationToken ct = default)
    {
        var res = await cad.SetSheetMetalGlobalsAsync(thicknessMm, bendRadiusMm, reliefWidthMm, reliefLengthMm, kFactor, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_add_sheet_metal_hem"), Description("Add a sheet metal hem (Closed, Open, SFlange, Curl, OpenLoop, ClosedLoop, CenteredLoop) along a 1-based edge index from cad_query_edges.")]
    public async Task<string> AddSheetMetalHemAsync(
        [Description("1-based edge index from cad_query_edges.")] int edgeIndex,
        [Description("Hem type: Closed, Open (default), SFlange, Curl, OpenLoop, ClosedLoop, or CenteredLoop.")] string hemType = "Open",
        [Description("Hem inside bend radius (mm, default 1.5).")] double bendRadiusMm = 1.5,
        [Description("Hem flange length (mm, default 10.0).")] double flangeLengthMm = 10.0,
        [Description("Flip bend side (default false).")] bool flipBendSide = false,
        CancellationToken ct = default)
    {
        var parsedType = EnumParser.ParseStrict<SheetMetalHemType>(hemType, nameof(hemType));
        var req = new SheetMetalHemRequest(edgeIndex, parsedType, bendRadiusMm, flangeLengthMm, flipBendSide);
        var res = await cad.AddSheetMetalHemAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_add_sheet_metal_jog"), Description("Add a sheet metal jog (double-bend step offset) along a 2D bend line on the specified plane or face.")]
    public async Task<string> AddSheetMetalJogAsync(
        [Description("Bend line start X (mm).")] double startXMm,
        [Description("Bend line start Y (mm).")] double startYMm,
        [Description("Bend line end X (mm).")] double endXMm,
        [Description("Bend line end Y (mm).")] double endYMm,
        [Description("Jog offset height (mm).")] double offsetMm,
        [Description("Reference plane: TopXY, FrontXZ, RightYZ, Datum:<name-or-index>, or Face:<1-based-index>.")] string plane = "TopXY",
        [Description("Optional inside bend radius (mm).")] double? bendRadiusMm = null,
        [Description("Move the left side of the bend line instead of the right side (default false).")] bool moveLeft = false,
        [Description("Reverse jog normal direction (default false).")] bool reverseNormal = false,
        CancellationToken ct = default)
    {
        var req = new SheetMetalJogRequest(
            new Point2D(startXMm, startYMm),
            new Point2D(endXMm, endYMm),
            offsetMm,
            PlaneReference.Parse(plane),
            bendRadiusMm,
            moveLeft,
            reverseNormal);
        var res = await cad.AddSheetMetalJogAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_add_contour_flange"), Description("Create a base sheet metal contour flange from a multi-segment open 2D polyline profile (e.g. L-channel, U-channel, Z-bracket).")]
    public async Task<string> AddContourFlangeAsync(
        [Description("JSON array of 2D polyline points in mm, e.g. [{\"X\":0,\"Y\":0},{\"X\":50,\"Y\":0},{\"X\":50,\"Y\":30}].")] string pathPointsJson,
        [Description("Extrusion width of the contour flange (mm).")] double widthMm,
        [Description("Inside bend radius (mm, default 1.5).")] double bendRadiusMm = 1.5,
        [Description("Reference plane: TopXY, FrontXZ, RightYZ, or Datum:<name-or-index>.")] string plane = "TopXY",
        [Description("Flip material thickness side (default false).")] bool flipThicknessSide = false,
        [Description("Flip projection width direction (default false).")] bool flipProjectionSide = false,
        [Description("Extrude contour flange symmetrically about the sketch plane (default false).")] bool symmetric = false,
        CancellationToken ct = default)
    {
        var pts = JsonSerializer.Deserialize<List<Point2D>>(pathPointsJson, JsonOpts)
            ?? throw new ArgumentException("Invalid pathPointsJson.", nameof(pathPointsJson));
        var req = new ContourFlangeRequest(pts, widthMm, bendRadiusMm, PlaneReference.Parse(plane), flipThicknessSide, flipProjectionSide, symmetric);
        var res = await cad.AddContourFlangeAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_add_normal_cutout"), Description("Add a sheet metal normal cutout (through-all or finite depth, perpendicular to sheet thickness) using a Circle, Rectangle, or Polygon profile.")]
    public async Task<string> AddNormalCutoutAsync(
        [Description("Profile shape: Circle, Rectangle, or Polygon.")] string shapeType,
        [Description("Center X in mm (for Circle/Rectangle).")] double centerXMm = 0,
        [Description("Center Y in mm (for Circle/Rectangle).")] double centerYMm = 0,
        [Description("Circle diameter in mm (when shapeType=Circle).")] double? diameterMm = null,
        [Description("Rectangle width in mm (when shapeType=Rectangle).")] double? widthMm = null,
        [Description("Rectangle depth/height in mm (when shapeType=Rectangle).")] double? depthMm = null,
        [Description("JSON array of 2D points in mm (when shapeType=Polygon).")] string? polygonPointsJson = null,
        [Description("Optional finite cut depth in mm (omit or null for ThroughAll).")] double? cutDepthMm = null,
        [Description("Reference plane: TopXY, FrontXZ, RightYZ, Datum:<name>, or Face:<index>.")] string plane = "TopXY",
        [Description("Optional plane offset (mm).")] double planeOffsetMm = 0,
        [Description("Flip cut direction side (default false).")] bool flipSide = false,
        CancellationToken ct = default)
    {
        IReadOnlyList<Point2D>? poly = string.IsNullOrWhiteSpace(polygonPointsJson)
            ? null
            : JsonSerializer.Deserialize<List<Point2D>>(polygonPointsJson, JsonOpts)
                ?? throw new ArgumentException("Invalid polygonPointsJson.", nameof(polygonPointsJson));
        var req = new SheetMetalNormalCutoutRequest(shapeType, centerXMm, centerYMm, diameterMm, widthMm, depthMm, poly, cutDepthMm, PlaneReference.Parse(plane), planeOffsetMm, flipSide);
        var res = await cad.AddSheetMetalNormalCutoutAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_add_sheet_metal_dimple"), Description("Add a formed sheet metal dimple using a Circle, Rectangle, or Polygon profile.")]
    public async Task<string> AddSheetMetalDimpleAsync(
        [Description("Profile shape: Circle, Rectangle, or Polygon.")] string shapeType,
        [Description("Dimple forming depth (mm).")] double depthMm,
        [Description("Center X in mm (for Circle/Rectangle).")] double centerXMm = 0,
        [Description("Center Y in mm (for Circle/Rectangle).")] double centerYMm = 0,
        [Description("Circle diameter in mm (when shapeType=Circle).")] double? diameterMm = null,
        [Description("Rectangle width in mm (when shapeType=Rectangle).")] double? widthMm = null,
        [Description("Rectangle depth/height in mm (when shapeType=Rectangle).")] double? profileDepthMm = null,
        [Description("JSON array of 2D points in mm (when shapeType=Polygon).")] string? polygonPointsJson = null,
        [Description("Optional punch radius (mm).")] double? punchRadiusMm = null,
        [Description("Optional die radius (mm).")] double? dieRadiusMm = null,
        [Description("Sidewall taper angle in degrees [0, 89), default 0.")] double taperAngleDeg = 0,
        [Description("Reference plane: TopXY, FrontXZ, RightYZ, Datum:<name>, or Face:<index>.")] string plane = "TopXY",
        [Description("Optional plane offset (mm).")] double planeOffsetMm = 0,
        [Description("Flip dimple forming direction (default false).")] bool flipDepthSide = false,
        CancellationToken ct = default)
    {
        IReadOnlyList<Point2D>? poly = string.IsNullOrWhiteSpace(polygonPointsJson)
            ? null
            : JsonSerializer.Deserialize<List<Point2D>>(polygonPointsJson, JsonOpts)
                ?? throw new ArgumentException("Invalid polygonPointsJson.", nameof(polygonPointsJson));
        var req = new SheetMetalDimpleRequest(shapeType, depthMm, centerXMm, centerYMm, diameterMm, widthMm, profileDepthMm, poly,
            punchRadiusMm, dieRadiusMm, taperAngleDeg, PlaneReference.Parse(plane), planeOffsetMm, flipDepthSide);
        var res = await cad.AddSheetMetalDimpleAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_add_sheet_metal_louver"), Description("Add a sheet metal ventilation louver along a 2D line segment on the active sheet metal document.")]
    public async Task<string> AddSheetMetalLouverAsync(
        [Description("Louver line start X (mm).")] double startXMm,
        [Description("Louver line start Y (mm).")] double startYMm,
        [Description("Louver line end X (mm).")] double endXMm,
        [Description("Louver line end Y (mm).")] double endYMm,
        [Description("Louver depth (mm).")] double depthMm,
        [Description("Louver height (mm).")] double heightMm,
        [Description("True for formed end (default), false for lanced end.")] bool formedEnd = true,
        [Description("Optional die radius (mm).")] double? dieRadiusMm = null,
        [Description("Reference plane: TopXY, FrontXZ, RightYZ, Datum:<name>, or Face:<index>.")] string plane = "TopXY",
        [Description("Optional plane offset (mm).")] double planeOffsetMm = 0,
        [Description("Flip louver depth direction (default false).")] bool flipDepthDirection = false,
        [Description("Flip louver height normal direction (default false).")] bool flipHeightDirection = false,
        CancellationToken ct = default)
    {
        var req = new SheetMetalLouverRequest(
            new Point2D(startXMm, startYMm), new Point2D(endXMm, endYMm), depthMm, heightMm,
            formedEnd, dieRadiusMm, PlaneReference.Parse(plane), planeOffsetMm, flipDepthDirection, flipHeightDirection);
        var res = await cad.AddSheetMetalLouverAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_unbend_sheet_metal"), Description("Unbend (flatten) a cylindrical sheet metal bend relative to a stationary planar reference face. Omit indices to auto-select the largest planar face and first cylindrical bend.")]
    public async Task<string> UnbendSheetMetalAsync(
        [Description("Optional 1-based planar reference face index (omit to auto-select largest planar face).")] int? referenceFaceIndex = null,
        [Description("Optional 1-based cylindrical bend face index (omit to auto-select first cylindrical bend).")] int? bendFaceIndex = null,
        CancellationToken ct = default)
    {
        var res = await cad.UnbendSheetMetalAsync(referenceFaceIndex, bendFaceIndex, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_rebend_sheet_metal"), Description("Rebend a previously unbent sheet metal bend back to its 3D formed state. Omit unbentFaceIndex to auto-resolve from the latest Unbend feature.")]
    public async Task<string> RebendSheetMetalAsync(
        [Description("Optional 1-based face index of an unbent bend zone (omit to auto-resolve from latest Unbend feature).")] int? unbentFaceIndex = null,
        CancellationToken ct = default)
    {
        var res = await cad.RebendSheetMetalAsync(unbentFaceIndex, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_add_sheet_metal_gusset"), Description("Add a stamped stiffening gusset across a cylindrical sheet metal bend. Omit bendFaceIndex/bendEdgeIndex to auto-resolve the first cylindrical bend.")]
    public async Task<string> AddSheetMetalGussetAsync(
        [Description("Optional 1-based cylindrical bend face index (omit to auto-select first cylindrical bend).")] int? bendFaceIndex = null,
        [Description("Optional 1-based edge index on the bend face (omit to auto-resolve).")] int? bendEdgeIndex = null,
        [Description("Distance from bend edge to gusset center (mm, default 20).")] double distanceFromEdgeMm = 20.0,
        [Description("Gusset depth (mm, default 6).")] double depthMm = 6.0,
        [Description("Gusset width (mm, default 6).")] double widthMm = 6.0,
        [Description("Sidewall taper angle in degrees [0, 89), default 0.")] double taperAngleDeg = 0.0,
        [Description("True for round gusset shape (default), false for square.")] bool roundShape = true,
        [Description("Formed radius (mm, default 1.0).")] double formedRadiusMm = 1.0,
        [Description("Include punch/die rounding (default true).")] bool includeRounding = true,
        [Description("Punch radius (mm, default 1.0).")] double punchRadiusMm = 1.0,
        [Description("Die radius (mm, default 1.0).")] double dieRadiusMm = 1.0,
        CancellationToken ct = default)
    {
        var req = new SheetMetalGussetRequest(
            bendFaceIndex, bendEdgeIndex, distanceFromEdgeMm, depthMm, widthMm,
            taperAngleDeg, roundShape, formedRadiusMm, includeRounding, punchRadiusMm, dieRadiusMm);
        var res = await cad.AddSheetMetalGussetAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_add_sheet_metal_close_corner"), Description("Close a 2-bend corner where two adjacent sheet metal flanges meet. Omit edgeIndex to auto-resolve a valid corner edge.")]
    public async Task<string> AddSheetMetalCloseCornerAsync(
        [Description("Optional 1-based corner edge index from cad_query_edges (omit to auto-resolve).")] int? edgeIndex = null,
        [Description("Closure type: CloseFaces (default) or OverlapFaces.")] string closureType = "CloseFaces",
        [Description("Corner treatment: Off (default), Intersect, CircularCutout, UCutout, VCutout, SquareCutout, or Miter.")] string treatmentType = "Off",
        [Description("Treatment cutout diameter in mm (default 2.0).")] double treatmentDiameterMm = 2.0,
        [Description("Corner gap in mm (default 0.5).")] double cornerGapMm = 0.5,
        [Description("Overlap ratio [0, 1] when closureType=OverlapFaces (default 0.0).")] double overlapRatio = 0.0,
        CancellationToken ct = default)
    {
        var parsedClosure = EnumParser.ParseStrict<CloseCornerClosureType>(closureType, nameof(closureType));
        var parsedTreatment = EnumParser.ParseStrict<CloseCornerTreatmentType>(treatmentType, nameof(treatmentType));
        var req = new SheetMetalCloseCornerRequest(edgeIndex, parsedClosure, parsedTreatment, treatmentDiameterMm, cornerGapMm, overlapRatio);
        var res = await cad.AddSheetMetalCloseCornerAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_add_sheet_metal_etch"), Description("Add a sheet metal etch (laser/scribe marking path) from an open or closed 2D polyline profile on the active sheet metal document.")]
    public async Task<string> AddSheetMetalEtchAsync(
        [Description("JSON array of 2D polyline points in mm, e.g. [{\"X\":-20,\"Y\":0},{\"X\":20,\"Y\":0}].")] string pathPointsJson,
        [Description("Close the polyline loop (default false).")] bool closedProfile = false,
        [Description("Reference plane: TopXY (default), FrontXZ, RightYZ, Datum:<name>, or Face:<index>.")] string plane = "TopXY",
        [Description("Optional plane offset (mm).")] double planeOffsetMm = 0,
        CancellationToken ct = default)
    {
        var pts = JsonSerializer.Deserialize<List<Point2D>>(pathPointsJson, JsonOpts)
            ?? throw new ArgumentException("Invalid pathPointsJson.", nameof(pathPointsJson));
        var req = new SheetMetalEtchRequest(pts, closedProfile, PlaneReference.Parse(plane), planeOffsetMm);
        var res = await cad.AddSheetMetalEtchAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }
}
