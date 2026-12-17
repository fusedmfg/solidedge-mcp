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
        CancellationToken ct = default)
    {
        var pts = JsonSerializer.Deserialize<List<Point2D>>(pathPointsJson, JsonOpts)
            ?? throw new ArgumentException("Invalid pathPointsJson.", nameof(pathPointsJson));
        var req = new ContourFlangeRequest(pts, widthMm, bendRadiusMm, PlaneReference.Parse(plane), flipThicknessSide, flipProjectionSide);
        var res = await cad.AddContourFlangeAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }
}
