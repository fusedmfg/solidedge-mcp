using System.ComponentModel;
using System.Text.Json;
using CadMcp.Core.Abstractions;
using CadMcp.Core.Models;
using ModelContextProtocol.Server;

namespace CadMcp.Server.Tools;

[McpServerToolType]
public sealed class ModelingTools(ICadBackend cad)
{
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };
    private static readonly JsonSerializerOptions CaseInsensitiveJsonOpts = new() { PropertyNameCaseInsensitive = true };

    [McpServerTool(Name = "cad_extrude_box"), Description("Create an extruded rectangular box protrusion or cutout in millimeters.")]
    public async Task<string> ExtrudeBoxAsync(
        [Description("Box width along sketch X (mm).")] double widthMm,
        [Description("Box depth along sketch Y (mm).")] double depthMm,
        [Description("Extrusion height (mm).")] double heightMm,
        [Description("Reference plane: TopXY, FrontXZ, RightYZ, Datum:<name-or-index>, or Face:<1-based-index>.")] string plane = "TopXY",
        [Description("Center X coordinate on sketch plane (mm).")] double centerXMm = 0,
        [Description("Center Y coordinate on sketch plane (mm).")] double centerYMm = 0,
        [Description("Offset of sketch plane from origin (mm).")] double planeOffsetMm = 0,
        [Description("Direction: Positive, Negative, or Symmetric.")] string direction = "Positive",
        [Description("Set true to cut material instead of adding.")] bool isCutout = false,
        CancellationToken ct = default)
    {
        var req = new ExtrudeBoxRequest(
            widthMm, depthMm, heightMm,
            PlaneReference.Parse(plane),
            centerXMm, centerYMm, planeOffsetMm,
            EnumParser.ParseStrict<ExtrudeDirection>(direction, nameof(direction)),
            isCutout);
        var res = await cad.ExtrudeBoxAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_extrude_cylinder"), Description("Create an extruded cylindrical protrusion or cutout in millimeters.")]
    public async Task<string> ExtrudeCylinderAsync(
        [Description("Cylinder diameter (mm).")] double diameterMm,
        [Description("Cylinder height/length (mm).")] double heightMm,
        [Description("Reference plane: TopXY, FrontXZ, RightYZ, Datum:<name-or-index>, or Face:<1-based-index>.")] string plane = "TopXY",
        [Description("Center X coordinate on sketch plane (mm).")] double centerXMm = 0,
        [Description("Center Y coordinate on sketch plane (mm).")] double centerYMm = 0,
        [Description("Offset of sketch plane from origin (mm).")] double planeOffsetMm = 0,
        [Description("Direction: Positive, Negative, or Symmetric.")] string direction = "Positive",
        [Description("Set true to cut material instead of adding.")] bool isCutout = false,
        CancellationToken ct = default)
    {
        var req = new ExtrudeCylinderRequest(
            diameterMm, heightMm,
            PlaneReference.Parse(plane),
            centerXMm, centerYMm, planeOffsetMm,
            EnumParser.ParseStrict<ExtrudeDirection>(direction, nameof(direction)),
            isCutout);
        var res = await cad.ExtrudeCylinderAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_extrude_polygon"), Description("Sketch an arbitrary closed 2D polygon (JSON array of {x,y} mm points) and extrude or cut it.")]
    public async Task<string> ExtrudePolygonAsync(
        [Description("JSON array of 2D points in mm, e.g. [{\"x\":0,\"y\":0},{\"x\":20,\"y\":0},{\"x\":10,\"y\":15}].")] string pointsJson,
        [Description("Extrusion depth (mm).")] double depthMm,
        [Description("Reference plane: TopXY, FrontXZ, RightYZ, Datum:<name-or-index>, or Face:<1-based-index>.")] string plane = "TopXY",
        [Description("Offset of sketch plane from origin (mm).")] double planeOffsetMm = 0,
        [Description("Direction: Positive, Negative, or Symmetric.")] string direction = "Positive",
        [Description("Set true to cut material instead of adding.")] bool isCutout = false,
        CancellationToken ct = default)
    {
        var pts = JsonSerializer.Deserialize<List<Point2D>>(pointsJson, CaseInsensitiveJsonOpts)
            ?? throw new ArgumentException("Invalid pointsJson array.");
        var sketch = new SketchPolygonRequest(PlaneReference.Parse(plane), planeOffsetMm, pts, Closed: true);
        var res = await cad.ExtrudePolygonAsync(sketch, depthMm, EnumParser.ParseStrict<ExtrudeDirection>(direction, nameof(direction)), isCutout, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_revolve_profile"), Description("Revolve a closed 2D polygon profile (mm) around an axis line to create a turned shaft, flange, or cutout.")]
    public async Task<string> RevolveProfileAsync(
        [Description("JSON array of 2D profile points in mm.")] string profilePointsJson,
        [Description("Axis start X (mm).")] double axisStartXMm,
        [Description("Axis start Y (mm).")] double axisStartYMm,
        [Description("Axis end X (mm).")] double axisEndXMm,
        [Description("Axis end Y (mm).")] double axisEndYMm,
        [Description("Revolution angle in degrees (default 360).")] double angleDegrees = 360.0,
        [Description("Reference plane: FrontXZ, TopXY, RightYZ, Datum:<name-or-index>, or Face:<1-based-index>.")] string plane = "FrontXZ",
        [Description("Set true for revolved cutout.")] bool isCutout = false,
        CancellationToken ct = default)
    {
        var pts = JsonSerializer.Deserialize<List<Point2D>>(profilePointsJson, CaseInsensitiveJsonOpts)
            ?? throw new ArgumentException("Invalid profilePointsJson array.");
        var req = new RevolveProfileRequest(
            pts,
            new Point2D(axisStartXMm, axisStartYMm),
            new Point2D(axisEndXMm, axisEndYMm),
            angleDegrees,
            PlaneReference.Parse(plane),
            isCutout);
        var res = await cad.RevolveProfileAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_create_hole"), Description("Create a simple, counterbored, countersunk, or ISO/ANSI tapped hole (optionally with physical 3D threads).")]
    public async Task<string> CreateHoleAsync(
        [Description("Hole center X (mm).")] double centerXMm,
        [Description("Hole center Y (mm).")] double centerYMm,
        [Description("Hole diameter (mm). Ignored if threadDesignation is specified.")] double diameterMm = 6.0,
        [Description("Hole depth (mm) when throughAll=false.")] double depthMm = 15.0,
        [Description("Set true for through-all hole.")] bool throughAll = false,
        [Description("Reference plane: TopXY, FrontXZ, RightYZ, Datum:<name-or-index>, or Face:<1-based-index>.")] string plane = "TopXY",
        [Description("Sketch plane offset (mm).")] double planeOffsetMm = 0,
        [Description("Optional ISO/ANSI thread designation (e.g. 'M8', 'M6x1.0', '1/4-20 UNC') to make a tapped hole.")] string? threadDesignation = null,
        [Description("Set true to model physical 3D threads inside a tapped hole.")] bool physicalThread = false,
        [Description("Optional counterbore diameter (mm).")] double? counterboreDiameterMm = null,
        [Description("Optional counterbore depth (mm).")] double? counterboreDepthMm = null,
        [Description("Optional countersink diameter (mm).")] double? countersinkDiameterMm = null,
        [Description("Optional countersink angle (deg, e.g. 90 or 82).")] double? countersinkAngleDeg = null,
        [Description("Drill direction relative to plane normal: Positive (+normal, default) or Negative (-normal).")] string direction = "Positive",
        CancellationToken ct = default)
    {
        var req = new HoleRequest(
            centerXMm, centerYMm, diameterMm, depthMm, throughAll,
            PlaneReference.Parse(plane),
            planeOffsetMm, threadDesignation, physicalThread,
            counterboreDiameterMm, counterboreDepthMm,
            countersinkDiameterMm, countersinkAngleDeg,
            EnumParser.ParseStrict<ExtrudeDirection>(direction, nameof(direction)));
        var res = await cad.CreateHoleAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_fillet_all_edges"), Description("Apply a uniform fillet (round) radius in mm to all edges of the active solid body.")]
    public async Task<string> FilletAllEdgesAsync(
        [Description("Fillet radius in millimeters.")] double radiusMm,
        CancellationToken ct = default)
    {
        var res = await cad.AddFilletAllEdgesAsync(radiusMm, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_chamfer_all_edges"), Description("Apply a uniform 45° equal-setback chamfer in mm to all edges of the active solid body.")]
    public async Task<string> ChamferAllEdgesAsync(
        [Description("Chamfer setback distance in millimeters.")] double setbackMm,
        CancellationToken ct = default)
    {
        var res = await cad.AddChamferAllEdgesAsync(setbackMm, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_list_features"), Description("List all parametric features in the active Solid Edge Part feature tree.")]
    public async Task<string> ListFeaturesAsync(CancellationToken ct = default)
    {
        var feats = await cad.ListFeaturesAsync(ct);
        return JsonSerializer.Serialize(feats, JsonOpts);
    }
}
