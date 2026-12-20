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
        [Description(ToolDescriptions.PlaneWithDatumAndFace)] string plane = "TopXY",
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
        [Description(ToolDescriptions.PlaneWithDatumAndFace)] string plane = "TopXY",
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

    [McpServerTool(Name = "cad_extrude_polygon"), Description("Sketch an arbitrary closed 2D polygon (or multi-loop/multi-island/outer+hole sketch via loopsJson/holeLoopsJson) and extrude or cut it.")]
    public async Task<string> ExtrudePolygonAsync(
        [Description("JSON array of 2D points in mm, e.g. [{\"x\":0,\"y\":0},{\"x\":20,\"y\":0},{\"x\":10,\"y\":15}]. Optional when loopsJson is supplied.")] string? pointsJson = null,
        [Description("Extrusion depth (mm).")] double depthMm = 10.0,
        [Description(ToolDescriptions.PlaneWithDatumAndFace)] string plane = "TopXY",
        [Description("Offset of sketch plane from origin (mm).")] double planeOffsetMm = 0,
        [Description("Direction: Positive, Negative, or Symmetric.")] string direction = "Positive",
        [Description("Set true to cut material instead of adding.")] bool isCutout = false,
        [Description("Optional JSON array of closed 2D loops for multi-island or nested outer+inner sketches, e.g. [[{\"x\":0,\"y\":0},...],[{\"x\":50,\"y\":0},...]].")] string? loopsJson = null,
        [Description("Optional JSON array of inner hole loops (voids) subtracted inside the outer loop, e.g. [[{\"x\":5,\"y\":5},...]].")] string? holeLoopsJson = null,
        CancellationToken ct = default)
    {
        var pts = string.IsNullOrWhiteSpace(pointsJson) || string.Equals(pointsJson.Trim(), "null", StringComparison.OrdinalIgnoreCase)
            ? new List<Point2D>()
            : JsonSerializer.Deserialize<List<Point2D>>(pointsJson, CaseInsensitiveJsonOpts)
                ?? throw new ArgumentException("Invalid pointsJson array.");
        List<List<Point2D>>? loops = string.IsNullOrWhiteSpace(loopsJson) || string.Equals(loopsJson.Trim(), "null", StringComparison.OrdinalIgnoreCase)
            ? null
            : JsonSerializer.Deserialize<List<List<Point2D>>>(loopsJson, CaseInsensitiveJsonOpts)
                ?? throw new ArgumentException("Invalid loopsJson array.");
        List<List<Point2D>>? holeLoops = string.IsNullOrWhiteSpace(holeLoopsJson) || string.Equals(holeLoopsJson.Trim(), "null", StringComparison.OrdinalIgnoreCase)
            ? null
            : JsonSerializer.Deserialize<List<List<Point2D>>>(holeLoopsJson, CaseInsensitiveJsonOpts)
                ?? throw new ArgumentException("Invalid holeLoopsJson array.");

        var sketch = new SketchPolygonRequest(
            PlaneReference.Parse(plane),
            planeOffsetMm,
            pts,
            Closed: true,
            LoopsMm: loops?.Select(l => (IReadOnlyList<Point2D>)l).ToList(),
            HoleLoopsMm: holeLoops?.Select(l => (IReadOnlyList<Point2D>)l).ToList());
        var res = await cad.ExtrudePolygonAsync(sketch, depthMm, EnumParser.ParseStrict<ExtrudeDirection>(direction, nameof(direction)), isCutout, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_batch_extrude_polygons"), Description("Batch-extrude dozens or hundreds of 2D polygon/multi-loop slices from a JSON file (slicesFilePath) or inline JSON inside a single Solid Edge STA COM lock for high-throughput slice reconstruction.")]
    public async Task<string> BatchExtrudePolygonsAsync(
        [Description("Path to a JSON file containing an array of slice objects ({plane, planeOffsetMm, thicknessMm, direction, isCutout, polygonPointsMm, loopsMm, holeLoopsMm}).")] string? slicesFilePath = null,
        [Description("Optional inline JSON array of slice objects (used when slicesFilePath is omitted).")] string? slicesJson = null,
        [Description("Continue processing remaining slices if an individual slice fails (default false).")] bool continueOnError = false,
        [Description("Attempt boolean union if multiple separate design bodies result (default false).")] bool booleanUnion = false,
        [Description("Automatically delete failed (red-X) features and their sketches if a slice fails (default false).")] bool deleteFailedFeatures = false,
        CancellationToken ct = default)
    {
        List<BatchSliceItem>? slices = null;
        if (!string.IsNullOrWhiteSpace(slicesJson) && !string.Equals(slicesJson.Trim(), "null", StringComparison.OrdinalIgnoreCase))
        {
            var opts = new JsonSerializerOptions(CaseInsensitiveJsonOpts) { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };
            slices = JsonSerializer.Deserialize<List<BatchSliceItem>>(slicesJson, opts)
                ?? throw new ArgumentException("Invalid slicesJson array.");
        }
        var req = new BatchExtrudePolygonsRequest(slicesFilePath, slices, continueOnError, booleanUnion, deleteFailedFeatures);
        var res = await cad.BatchExtrudePolygonsAsync(req, ct);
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
        [Description(ToolDescriptions.PlaneWithDatumAndFace)] string plane = "FrontXZ",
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
        [Description(ToolDescriptions.PlaneWithDatumAndFace)] string plane = "TopXY",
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

    [McpServerTool(Name = "cad_list_features"), Description("List all parametric features (with health status, IsFailed flag, and human-readable FeatureType) in the active or specified body's feature tree.")]
    public async Task<string> ListFeaturesAsync(
        [Description("Optional target body name or 1-based index for multi-body parts (defaults to active primary body).")] string? bodyNameOrIndex = null,
        CancellationToken ct = default)
    {
        var feats = await cad.ListFeaturesAsync(bodyNameOrIndex, ct);
        return JsonSerializer.Serialize(feats, JsonOpts);
    }

    [McpServerTool(Name = "cad_extrude_text"), Description("Extrude or engrave 3D TrueType/OpenType text onto any datum plane or planar face as a single parametric Solid Edge protrusion or cutout feature.")]
    public async Task<string> ExtrudeTextAsync(
        [Description("Text string to extrude or engrave (e.g. 'SOLID EDGE').")] string text,
        [Description("Text height in millimeters (e.g. 12.0).")] double heightMm,
        [Description("Extrusion or engraving depth in millimeters (e.g. 2.0).")] double depthMm,
        [Description("Installed Windows TrueType/OpenType font name (default 'Arial'; e.g. 'Impact', 'Segoe UI', 'Consolas').")] string fontName = "Arial",
        [Description("Bold weight (default true).")] bool bold = true,
        [Description("Italic style (default false).")] bool italic = false,
        [Description("Text center X on the sketch plane (mm, default 0).")] double centerXMm = 0,
        [Description("Text center Y on the sketch plane (mm, default 0).")] double centerYMm = 0,
        [Description("Text rotation angle on the sketch plane (degrees, default 0).")] double rotationDeg = 0,
        [Description("True to engrave (cutout), false to emboss (protrusion, default).")] bool isCutout = false,
        [Description(ToolDescriptions.PlaneWithDatumAndFace)] string plane = "TopXY",
        [Description("Offset from reference plane in millimeters (default 0).")] double planeOffsetMm = 0,
        [Description("Extrusion direction: Positive, Negative, or Symmetric (default Positive).")] string direction = "Positive",
        CancellationToken ct = default)
    {
        var req = new ExtrudeTextRequest(
            text, heightMm, depthMm, fontName, bold, italic,
            centerXMm, centerYMm, rotationDeg, isCutout,
            PlaneReference.Parse(plane), planeOffsetMm,
            EnumParser.ParseStrict<ExtrudeDirection>(direction, nameof(direction)));
        var res = await cad.ExtrudeTextAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_extrude_sketch"), Description("Extrude or cut a general closed 2D composite sketch composed of Line, ArcCenter, Arc3Pt, and Circle segments on any datum plane or planar face.")]
    public async Task<string> ExtrudeSketchAsync(
        [Description("JSON array of 2D sketch segments in mm: [{\"Kind\":\"Line\",\"X1\":0,\"Y1\":0,\"X2\":10,\"Y2\":0}, {\"Kind\":\"ArcCenter\",\"X1\":cx,\"Y1\":cy,\"X2\":sx,\"Y2\":sy,\"X3\":ex,\"Y3\":ey}, {\"Kind\":\"Arc3Pt\",\"X1\":sx,\"Y1\":sy,\"X2\":ax,\"Y2\":ay,\"X3\":ex,\"Y3\":ey}, {\"Kind\":\"Circle\",\"X1\":cx,\"Y1\":cy,\"RadiusMm\":r}].")] string segmentsJson,
        [Description("Extrusion or cut depth in millimeters.")] double depthMm,
        [Description("True to cut, false to protrude (default false).")] bool isCutout = false,
        [Description(ToolDescriptions.PlaneWithDatumAndFace)] string plane = "TopXY",
        [Description("Offset from reference plane in millimeters (default 0).")] double planeOffsetMm = 0,
        [Description("Extrusion direction: Positive, Negative, or Symmetric (default Positive).")] string direction = "Positive",
        [Description("Profile cut/extrusion side: Auto (computes interior side from loop winding, default), Left (igLeft), or Right (igRight).")] string profileSide = "Auto",
        CancellationToken ct = default)
    {
        var segs = JsonSerializer.Deserialize<List<SketchSegment2D>>(segmentsJson, CaseInsensitiveJsonOpts)
            ?? throw new ArgumentException("Invalid segmentsJson.", nameof(segmentsJson));
        var req = new ExtrudeSketchRequest(
            segs, depthMm, isCutout,
            PlaneReference.Parse(plane), planeOffsetMm,
            EnumParser.ParseStrict<ExtrudeDirection>(direction, nameof(direction)),
            EnumParser.ParseStrict<SketchProfileSide>(profileSide, nameof(profileSide)));
        var res = await cad.ExtrudeSketchAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }
}
