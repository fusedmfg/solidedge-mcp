using System.ComponentModel;
using System.Text.Json;
using CadMcp.Core.Abstractions;
using CadMcp.Core.Models;
using ModelContextProtocol.Server;

namespace CadMcp.Server.Tools;

[McpServerToolType]
public sealed class SketchTools(ICadBackend cad)
{
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };
    private static readonly JsonSerializerOptions CaseInsensitiveJsonOpts = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() }
    };

    [McpServerTool(Name = "cad_create_sketch"), Description("Create a standalone named reusable 2D Sketch node under doc.Sketches on any reference/offset plane (polygon, smooth B-spline, Circle, Ellipse, Rectangle, multi-loop, or outer+hole loops). Can be inspected/edited in PathFinder and later consumed by cad_extrude_from_sketch, cad_loft_from_sketches, or cad_bluesurf_from_sketches.")]
    public async Task<string> CreateSketchAsync(
        [Description(ToolDescriptions.PlaneWithDatumAndFace)] string plane = "TopXY",
        [Description("Offset of sketch plane from origin (mm, default 0).")] double planeOffsetMm = 0,
        [Description("JSON array of 2D points in mm, e.g. [{\"x\":0,\"y\":0},{\"x\":20,\"y\":0},{\"x\":10,\"y\":15}]. Optional when loopsJson or shapeType='Circle'/'Ellipse'/'Rectangle' is supplied.")] string? pointsJson = null,
        [Description("Optional JSON array of closed 2D loops for multi-island or nested outer+inner sketches.")] string? loopsJson = null,
        [Description("Optional JSON array of inner hole loops (voids) inside the outer loop.")] string? holeLoopsJson = null,
        [Description("Fit each closed loop as a smooth cubic B-spline instead of polygon line segments (default false).")] bool smoothSpline = false,
        [Description("Optional simplification tolerance in mm before fitting.")] double? fitToleranceMm = null,
        [Description("Optional PathFinder name for the standalone sketch (e.g. 'Section_X10').")] string? name = null,
        [Description("Whether the standalone sketch is visible in the viewport (default true).")] bool visible = true,
        [Description("Optional analytic shape type: Polygon (default), Spline, Circle (requires diameterMm), Ellipse (requires widthMm & depthMm), or Rectangle (requires widthMm & depthMm).")] string? shapeType = null,
        [Description("Circle diameter in mm when shapeType='Circle'.")] double? diameterMm = null,
        [Description("Width in mm when shapeType='Ellipse' or 'Rectangle'.")] double? widthMm = null,
        [Description("Depth in mm when shapeType='Ellipse' or 'Rectangle'.")] double? depthMm = null,
        [Description("Center X in mm when shapeType='Circle', 'Ellipse', or 'Rectangle' (default 0).")] double centerXMm = 0,
        [Description("Center Y in mm when shapeType='Circle', 'Ellipse', or 'Rectangle' (default 0).")] double centerYMm = 0,
        CancellationToken ct = default)
    {
        var pts = ParseNullableJson<List<Point2D>>(pointsJson, nameof(pointsJson));
        var loops = ParseNullableJson<List<List<Point2D>>>(loopsJson, nameof(loopsJson));
        var holes = ParseNullableJson<List<List<Point2D>>>(holeLoopsJson, nameof(holeLoopsJson));

        var req = new CreateSketchRequest(
            PlaneReference.Parse(plane),
            planeOffsetMm,
            pts,
            loops?.Select(l => (IReadOnlyList<Point2D>)l).ToList(),
            holes?.Select(l => (IReadOnlyList<Point2D>)l).ToList(),
            smoothSpline,
            fitToleranceMm,
            name,
            visible,
            shapeType,
            diameterMm,
            widthMm,
            depthMm,
            centerXMm,
            centerYMm);
        var res = await cad.CreateSketchAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_batch_create_sketches"), Description("Batch-create dozens or hundreds of standalone named reusable Sketches under doc.Sketches from a JSON file (sketchesFilePath) or inline JSON inside a single Solid Edge STA COM lock.")]
    public async Task<string> BatchCreateSketchesAsync(
        [Description("Path to a JSON file containing an array of sketch objects ({name, plane, planeOffsetMm, pointsMm|polygonPointsMm, loopsMm, holeLoopsMm, smoothSpline, fitToleranceMm, visible}).")] string? sketchesFilePath = null,
        [Description("Optional inline JSON array of sketch objects (used when sketchesFilePath is omitted).")] string? sketchesJson = null,
        [Description("Continue creating remaining sketches if an individual item fails (default false).")] bool continueOnError = false,
        CancellationToken ct = default)
    {
        var items = ParseNullableJson<List<BatchSketchItem>>(sketchesJson, nameof(sketchesJson));
        var req = new BatchCreateSketchesRequest(sketchesFilePath, items, continueOnError);
        var res = await cad.BatchCreateSketchesAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_list_sketches"), Description("List all standalone reusable Sketch nodes under doc.Sketches (1-based index, name, profile/curve count, visibility, health status, and plane origin/normal).")]
    public async Task<string> ListSketchesAsync(CancellationToken ct = default)
    {
        var sketches = await cad.ListSketchesAsync(ct);
        return JsonSerializer.Serialize(sketches, JsonOpts);
    }

    [McpServerTool(Name = "cad_extrude_from_sketch"), Description("Create an ExtrudedProtrusion or ExtrudedCutout referencing one or more existing standalone Sketch nodes by name or 1-based index (from cad_list_sketches).")]
    public async Task<string> ExtrudeFromSketchAsync(
        [Description("Extrusion or cut depth in millimeters.")] double depthMm,
        [Description("Name or 1-based index of a single standalone sketch to extrude (e.g. 'Section_X10' or '1').")] string? sketchNameOrIndex = null,
        [Description("Optional JSON array of sketch names or 1-based indices to batch-extrude in a single STA lock (e.g. [\"Section_1\",\"Section_2\"]).")] string? sketchNamesOrIndicesJson = null,
        [Description("Direction: Positive, Negative, or Symmetric (default Positive).")] string direction = "Positive",
        [Description("Set true to cut material instead of adding (default false).")] bool isCutout = false,
        [Description("Hide the consumed sketch(es) after extrusion (default false, keeping standalone sketches visible).")] bool hideSketchesAfter = false,
        [Description("When batch-extruding multiple sketches, continue if an individual sketch fails (default false).")] bool continueOnError = false,
        CancellationToken ct = default)
    {
        var names = ParseNullableJson<List<string>>(sketchNamesOrIndicesJson, nameof(sketchNamesOrIndicesJson));
        var req = new ExtrudeFromSketchRequest(
            sketchNameOrIndex,
            names,
            depthMm,
            EnumParser.ParseStrict<ExtrudeDirection>(direction, nameof(direction)),
            isCutout,
            hideSketchesAfter,
            continueOnError);
        var res = await cad.ExtrudeFromSketchAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_loft_from_sketches"), Description("Create a LoftedProtrusion or LoftedCutout referencing an ordered list of 2+ existing standalone Sketch nodes by name or 1-based index (from cad_list_sketches).")]
    public async Task<string> LoftFromSketchesAsync(
        [Description("Ordered JSON array of 2+ standalone sketch names or 1-based indices to loft across (e.g. [\"Section_0\",\"Section_10\",\"Section_20\"]).")] string sketchNamesOrIndicesJson,
        [Description("Set true to cut material instead of adding (default false).")] bool isCutout = false,
        [Description("Start continuity: None (default), Natural, or NormalToSection.")] string startContinuity = "None",
        [Description("Start tangent magnitude when startContinuity != None (default 1.0).")] double startContinuityMagnitude = 1.0,
        [Description("End continuity: None (default), Natural, or NormalToSection.")] string endContinuity = "None",
        [Description("End tangent magnitude when endContinuity != None (default 1.0).")] double endContinuityMagnitude = 1.0,
        [Description("Hide the consumed sketches after lofting (default false).")] bool hideSketchesAfter = false,
        CancellationToken ct = default)
    {
        var names = ParseNullableJson<List<string>>(sketchNamesOrIndicesJson, nameof(sketchNamesOrIndicesJson))
            ?? throw new ArgumentException("sketchNamesOrIndicesJson must be a non-empty JSON array of sketch names or indices.", nameof(sketchNamesOrIndicesJson));
        var req = new LoftFromSketchesRequest(
            names,
            isCutout,
            startContinuity,
            startContinuityMagnitude,
            endContinuity,
            endContinuityMagnitude,
            hideSketchesAfter);
        var res = await cad.LoftFromSketchesAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_set_sketch_visible"), Description("Show or hide one, several, or all standalone Sketch nodes under doc.Sketches.")]
    public async Task<string> SetSketchVisibleAsync(
        [Description("True to show the sketch(es), false to hide them.")] bool visible,
        [Description("Optional single sketch name or 1-based index (mutually exclusive with sketchNamesOrIndicesJson and all).")] string? sketchNameOrIndex = null,
        [Description("Optional JSON array of sketch names or 1-based indices to update in a single call.")] string? sketchNamesOrIndicesJson = null,
        [Description("Set true to show or hide all standalone sketches in the document (default false).")] bool all = false,
        CancellationToken ct = default)
    {
        var names = ParseNullableJson<List<string>>(sketchNamesOrIndicesJson, nameof(sketchNamesOrIndicesJson));
        var res = await cad.SetSketchVisibleAsync(new SetSketchVisibleRequest(visible, sketchNameOrIndex, names, all), ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_rename_sketch"), Description("Rename an existing standalone Sketch node under doc.Sketches by name or 1-based index.")]
    public async Task<string> RenameSketchAsync(
        [Description("Current standalone sketch name or 1-based index (from cad_list_sketches).")] string sketchNameOrIndex,
        [Description("New PathFinder name for the sketch.")] string newName,
        CancellationToken ct = default)
    {
        var res = await cad.RenameSketchAsync(sketchNameOrIndex, newName, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_delete_sketch"), Description("Delete an existing standalone Sketch node under doc.Sketches by name or 1-based index.")]
    public async Task<string> DeleteSketchAsync(
        [Description("Standalone sketch name or 1-based index (from cad_list_sketches) to delete.")] string sketchNameOrIndex,
        CancellationToken ct = default)
    {
        var res = await cad.DeleteSketchAsync(sketchNameOrIndex, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_bluesurf_from_sketches"), Description("Create a BlueSurf freeform surface (or capped solid via wantEndCaps=true) referencing 2+ existing standalone Sketch nodes, with optional non-planar 3D guide rails and G1/G2 continuity.")]
    public async Task<string> BlueSurfFromSketchesAsync(
        [Description("Ordered JSON array of 2+ standalone sketch names or 1-based indices (from cad_list_sketches).")] string sketchNamesOrIndicesJson,
        [Description("Cap the start and end sections to form a closed surface/solid (default false).")] bool wantEndCaps = false,
        [Description("Create a closed periodic surface looping back to the first section (default false).")] bool periodic = false,
        [Description("Optional JSON array of 3D guide curves ([{\"curveType\":\"Spline\",\"pointsMm\":[{\"x\":...,\"y\":...,\"z\":...},...]}]).")] string? guideCurvesJson = null,
        [Description("Start continuity: Natural (default), NormalToPlane, Tangent/G1, or Curvature/G2.")] string startContinuity = "Natural",
        [Description("Start tangent magnitude (default 1.0).")] double startContinuityMagnitude = 1.0,
        [Description("End continuity: Natural (default), NormalToPlane, Tangent/G1, or Curvature/G2.")] string endContinuity = "Natural",
        [Description("End tangent magnitude (default 1.0).")] double endContinuityMagnitude = 1.0,
        [Description("Hide the consumed sketches after creating the BlueSurf (default false).")] bool hideSketchesAfter = false,
        CancellationToken ct = default)
    {
        var names = ParseNullableJson<List<string>>(sketchNamesOrIndicesJson, nameof(sketchNamesOrIndicesJson))
            ?? throw new ArgumentException("sketchNamesOrIndicesJson must be a non-empty JSON array of sketch names or indices.", nameof(sketchNamesOrIndicesJson));
        var guides = ParseNullableJson<List<LoftGuideCurve>>(guideCurvesJson, nameof(guideCurvesJson));
        var req = new BlueSurfFromSketchesRequest(
            names,
            wantEndCaps,
            periodic,
            guides,
            startContinuity,
            startContinuityMagnitude,
            endContinuity,
            endContinuityMagnitude,
            hideSketchesAfter);
        var res = await cad.BlueSurfFromSketchesAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    private static T? ParseNullableJson<T>(string? json, string paramName) where T : class
    {
        if (string.IsNullOrWhiteSpace(json) || string.Equals(json.Trim(), "null", StringComparison.OrdinalIgnoreCase))
            return null;
        return JsonSerializer.Deserialize<T>(json, CaseInsensitiveJsonOpts)
            ?? throw new ArgumentException($"Invalid {paramName} JSON.", paramName);
    }
}
