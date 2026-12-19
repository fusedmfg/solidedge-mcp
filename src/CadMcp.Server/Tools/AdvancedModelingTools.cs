using System.ComponentModel;
using System.Text.Json;
using CadMcp.Core.Abstractions;
using CadMcp.Core.Models;
using ModelContextProtocol.Server;

namespace CadMcp.Server.Tools;

[McpServerToolType]
public sealed class AdvancedModelingTools(ICadBackend cad)
{
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };

    // === P0: TOPOLOGY QUERY & SELECTIVE EDGE FINISHING ===

    [McpServerTool(Name = "cad_query_faces"), Description("Query faces on the active solid body with 1-based indices, geometry form, area (mm²), and bounding box/center so AI agents can target specific faces for shelling or draft.")]
    public async Task<string> QueryFacesAsync(
        [Description("Optional geometry filter substring (e.g. 'Planar', 'Cylindrical', 'Conical').")] string? geometryFilter = null,
        CancellationToken ct = default)
    {
        var faces = await cad.QueryFacesAsync(geometryFilter, ct);
        return JsonSerializer.Serialize(faces, JsonOpts);
    }

    [McpServerTool(Name = "cad_query_edges"), Description("Query edges on the active solid body with 1-based indices, geometry form, approximate length (mm), endpoints, and midpoint so AI agents can selectively fillet, chamfer, or flange specific edges.")]
    public async Task<string> QueryEdgesAsync(
        [Description("Optional geometry filter substring (e.g. 'Line', 'Circle', 'BSpline').")] string? geometryFilter = null,
        [Description("Optional minimum edge length filter (mm).")] double? minLengthMm = null,
        [Description("Optional maximum edge length filter (mm).")] double? maxLengthMm = null,
        CancellationToken ct = default)
    {
        var edges = await cad.QueryEdgesAsync(geometryFilter, minLengthMm, maxLengthMm, ct);
        return JsonSerializer.Serialize(edges, JsonOpts);
    }

    [McpServerTool(Name = "cad_fillet_edges"), Description("Apply a fillet (round) radius in mm to specific 1-based edge indices returned by cad_query_edges.")]
    public async Task<string> FilletEdgesAsync(
        [Description("JSON array of 1-based edge indices, e.g. [1, 4, 7].")] string edgeIndicesJson,
        [Description("Fillet radius in millimeters.")] double radiusMm,
        CancellationToken ct = default)
    {
        var indices = JsonSerializer.Deserialize<List<int>>(edgeIndicesJson) ?? throw new ArgumentException("Invalid edgeIndicesJson.");
        var res = await cad.FilletEdgesAsync(indices, radiusMm, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_chamfer_edges"), Description("Apply an equal-setback (45°) or unequal 2-setback chamfer in mm to specific 1-based edge indices returned by cad_query_edges. For unequal chamfers, supply both setback2Mm and referenceFaceIndex (the face along which setbackMm is measured).")]
    public async Task<string> ChamferEdgesAsync(
        [Description("JSON array of 1-based edge indices, e.g. [2, 5].")] string edgeIndicesJson,
        [Description("Primary chamfer setback distance in millimeters (measured along referenceFaceIndex for unequal chamfers).")] double setbackMm,
        [Description("Optional second setback distance in millimeters for an unequal 2-setback chamfer (requires referenceFaceIndex).")] double? setback2Mm = null,
        [Description("Optional 1-based reference face index from cad_query_faces along which setbackMm is measured (required when setback2Mm is provided).")] int? referenceFaceIndex = null,
        CancellationToken ct = default)
    {
        var indices = JsonSerializer.Deserialize<List<int>>(edgeIndicesJson) ?? throw new ArgumentException("Invalid edgeIndicesJson.");
        var res = await cad.ChamferEdgesAsync(indices, setbackMm, setback2Mm, referenceFaceIndex, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    // === P0: RICH SKETCH PRIMITIVES ===

    [McpServerTool(Name = "cad_extrude_slot"), Description("Sketch an exact obround slot (2 parallel lines + 2 tangent semicircular arcs) and cut or extrude it.")]
    public async Task<string> ExtrudeSlotAsync(
        [Description("Start arc center X (mm).")] double startXMm,
        [Description("Start arc center Y (mm).")] double startYMm,
        [Description("End arc center X (mm).")] double endXMm,
        [Description("End arc center Y (mm).")] double endYMm,
        [Description("Slot width / diameter (mm).")] double slotWidthMm,
        [Description("Extrusion/cut depth (mm).")] double depthMm,
        [Description("Reference plane: TopXY, FrontXZ, RightYZ, Datum:<name-or-index>, or Face:<1-based-index>.")] string plane = "TopXY",
        [Description("Sketch plane offset (mm).")] double planeOffsetMm = 0,
        [Description("Direction: Positive, Negative, or Symmetric.")] string direction = "Positive",
        [Description("Set true for slot cutout (default), false for boss protrusion.")] bool isCutout = true,
        CancellationToken ct = default)
    {
        var req = new ExtrudeSlotRequest(
            new Point2D(startXMm, startYMm), new Point2D(endXMm, endYMm),
            slotWidthMm, depthMm,
            PlaneReference.Parse(plane), planeOffsetMm,
            EnumParser.ParseStrict<ExtrudeDirection>(direction, nameof(direction)), isCutout);
        var res = await cad.ExtrudeSlotAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_extrude_spline"), Description("Sketch a smooth closed B-spline curve through 2D fit points (e.g. airfoils, cams, organic profiles) and extrude or cut it.")]
    public async Task<string> ExtrudeSplineAsync(
        [Description("JSON array of 2D fit points in mm, e.g. [{\"x\":0,\"y\":0},{\"x\":15,\"y\":4},{\"x\":30,\"y\":0},{\"x\":15,\"y\":-3}].")] string fitPointsJson,
        [Description("Extrusion depth (mm).")] double depthMm,
        [Description("B-spline order (3 to 6, default 3).")] int order = 3,
        [Description("Reference plane: TopXY, FrontXZ, RightYZ, Datum:<name-or-index>, or Face:<1-based-index>.")] string plane = "TopXY",
        [Description("Sketch plane offset (mm).")] double planeOffsetMm = 0,
        [Description("Direction: Positive, Negative, or Symmetric.")] string direction = "Positive",
        [Description("Set true for cutout.")] bool isCutout = false,
        CancellationToken ct = default)
    {
        var pts = JsonSerializer.Deserialize<List<Point2D>>(fitPointsJson, JsonOpts) ?? throw new ArgumentException("Invalid fitPointsJson.");
        var req = new ExtrudeSplineRequest(
            pts, depthMm, order,
            PlaneReference.Parse(plane), planeOffsetMm,
            EnumParser.ParseStrict<ExtrudeDirection>(direction, nameof(direction)), isCutout);
        var res = await cad.ExtrudeSplineAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    // === P0: PATTERNS & MIRROR ===

    [McpServerTool(Name = "cad_circular_pattern"), Description("Create a circular pattern of one or more existing features around a center axis.")]
    public async Task<string> CircularPatternAsync(
        [Description("JSON array of feature names from cad_list_features, e.g. [\"Hole_1\"].")] string featureNamesJson,
        [Description("Total number of pattern instances.")] int count,
        [Description("Total angular span in degrees (default 360).")] double totalAngleDeg = 360.0,
        [Description("Pattern axis center X (mm).")] double centerXMm = 0,
        [Description("Pattern axis center Y (mm).")] double centerYMm = 0,
        [Description("Reference plane: TopXY, FrontXZ, RightYZ, Datum:<name-or-index>, or Face:<1-based-index>.")] string plane = "TopXY",
        CancellationToken ct = default)
    {
        var names = JsonSerializer.Deserialize<List<string>>(featureNamesJson) ?? throw new ArgumentException("Invalid featureNamesJson.");
        var req = new CircularPatternRequest(names, count, totalAngleDeg, new Point2D(centerXMm, centerYMm), PlaneReference.Parse(plane));
        var res = await cad.CircularPatternAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_linear_pattern"), Description("Create a 1D or 2D rectangular/linear pattern of one or more existing features.")]
    public async Task<string> LinearPatternAsync(
        [Description("JSON array of feature names from cad_list_features.")] string featureNamesJson,
        [Description("Number of instances along X.")] int countX,
        [Description("Spacing along X (mm).")] double spacingXMm,
        [Description("Number of instances along Y (default 1).")] int countY = 1,
        [Description("Spacing along Y (mm).")] double spacingYMm = 0,
        [Description("Reference plane: TopXY, FrontXZ, RightYZ, Datum:<name-or-index>, or Face:<1-based-index>.")] string plane = "TopXY",
        CancellationToken ct = default)
    {
        var names = JsonSerializer.Deserialize<List<string>>(featureNamesJson) ?? throw new ArgumentException("Invalid featureNamesJson.");
        var req = new LinearPatternRequest(names, countX, spacingXMm, countY, spacingYMm, PlaneReference.Parse(plane));
        var res = await cad.LinearPatternAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_mirror_features"), Description("Mirror one or more existing features across a reference plane.")]
    public async Task<string> MirrorFeaturesAsync(
        [Description("JSON array of feature names from cad_list_features.")] string featureNamesJson,
        [Description("Mirror plane: TopXY, FrontXZ, RightYZ, Datum:<name-or-index>, or Face:<1-based-index>.")] string mirrorPlane = "RightYZ",
        [Description("Optional plane offset (mm).")] double planeOffsetMm = 0,
        CancellationToken ct = default)
    {
        var names = JsonSerializer.Deserialize<List<string>>(featureNamesJson) ?? throw new ArgumentException("Invalid featureNamesJson.");
        var req = new MirrorFeaturesRequest(names, PlaneReference.Parse(mirrorPlane), planeOffsetMm);
        var res = await cad.MirrorFeaturesAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    // === P1: LOFT, SWEEP, SHELL, DRAFT, RIB, DATUM PLANES ===

    [McpServerTool(Name = "cad_loft_profiles"), Description("Loft smoothly through 2 or more cross-sections (Circle, Rectangle, Polygon, Ellipse, or Spline) on parallel offset planes (e.g. round-to-square duct, boat hull, aerodynamic fuselage).")]
    public async Task<string> LoftProfilesAsync(
        [Description("JSON array of LoftSection objects: [{\"planeOffsetMm\":0,\"shapeType\":\"Rectangle\",\"widthMm\":60,\"depthMm\":60},{\"planeOffsetMm\":80,\"shapeType\":\"Circle\",\"diameterMm\":40}].")] string sectionsJson,
        [Description("Base reference plane: TopXY, FrontXZ, RightYZ, Datum:<name-or-index>, or Face:<1-based-index>.")] string basePlane = "TopXY",
        [Description("Set true for lofted cutout.")] bool isCutout = false,
        CancellationToken ct = default)
    {
        var sections = JsonSerializer.Deserialize<List<LoftSection>>(sectionsJson, JsonOpts) ?? throw new ArgumentException("Invalid sectionsJson.");
        var req = new LoftRequest(PlaneReference.Parse(basePlane), sections, isCutout);
        var res = await cad.LoftProfilesAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_sweep_profile"), Description("Sweep a circular cross-section along a multi-point path (e.g. bent tubing, handles, O-ring grooves).")]
    public async Task<string> SweepProfileAsync(
        [Description("JSON array of 2D path points in mm, e.g. [{\"x\":0,\"y\":0},{\"x\":40,\"y\":0},{\"x\":60,\"y\":25}].")] string pathPointsJson,
        [Description("Cross-section diameter in millimeters.")] double sectionDiameterMm,
        [Description("Path plane: TopXY, FrontXZ, RightYZ, Datum:<name-or-index>, or Face:<1-based-index>.")] string pathPlane = "FrontXZ",
        [Description("Set true for swept cutout.")] bool isCutout = false,
        CancellationToken ct = default)
    {
        var pts = JsonSerializer.Deserialize<List<Point2D>>(pathPointsJson, JsonOpts) ?? throw new ArgumentException("Invalid pathPointsJson.");
        var req = new SweepProfileRequest(PlaneReference.Parse(pathPlane), pts, sectionDiameterMm, isCutout);
        var res = await cad.SweepProfileAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_shell_body"), Description("Hollow out the active solid body into a uniform thin-walled shell, optionally removing specified 1-based open face indices from cad_query_faces.")]
    public async Task<string> ShellBodyAsync(
        [Description("Uniform wall thickness in millimeters.")] double wallThicknessMm,
        [Description("Optional JSON array of 1-based face indices to open/remove, e.g. [6].")] string? openFaceIndicesJson = null,
        [Description("Set true to thicken outward instead of hollowing inward.")] bool outward = false,
        CancellationToken ct = default)
    {
        IReadOnlyList<int>? openFaces = string.IsNullOrWhiteSpace(openFaceIndicesJson)
            ? null
            : JsonSerializer.Deserialize<List<int>>(openFaceIndicesJson);
        var res = await cad.ShellBodyAsync(wallThicknessMm, openFaces, outward, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_add_draft"), Description("Apply a mold/casting draft angle in degrees to specific 1-based face indices relative to a draft pull plane.")]
    public async Task<string> AddDraftAsync(
        [Description("JSON array of 1-based face indices from cad_query_faces.")] string faceIndicesJson,
        [Description("Draft angle in degrees (e.g. 2.0).")] double angleDegrees,
        [Description("Draft pull reference plane: TopXY, FrontXZ, RightYZ, Datum:<name-or-index>, or Face:<1-based-index>.")] string draftPlane = "TopXY",
        CancellationToken ct = default)
    {
        var faces = JsonSerializer.Deserialize<List<int>>(faceIndicesJson) ?? throw new ArgumentException("Invalid faceIndicesJson.");
        var res = await cad.AddDraftAsync(PlaneReference.Parse(draftPlane), faces, angleDegrees, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_add_rib"), Description("Add a structural stiffening rib (web network) along a 2D line path.")]
    public async Task<string> AddRibAsync(
        [Description("JSON array of 2D path points in mm.")] string pathPointsJson,
        [Description("Rib wall thickness in millimeters.")] double thicknessMm,
        [Description("Sketch plane: FrontXZ, TopXY, RightYZ, Datum:<name-or-index>, or Face:<1-based-index>.")] string plane = "FrontXZ",
        [Description("Plane offset (mm).")] double planeOffsetMm = 0,
        [Description("Optional finite rib depth (mm); omit to extend to next solid face.")] double? finiteDepthMm = null,
        CancellationToken ct = default)
    {
        var pts = JsonSerializer.Deserialize<List<Point2D>>(pathPointsJson, JsonOpts) ?? throw new ArgumentException("Invalid pathPointsJson.");
        var req = new RibRequest(pts, thicknessMm, PlaneReference.Parse(plane), planeOffsetMm, finiteDepthMm);
        var res = await cad.AddRibAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_create_datum_plane"), Description("Create a custom parallel-offset or angled reference datum plane (referenceable via 'Datum:<name>').")]
    public async Task<string> CreateDatumPlaneAsync(
        [Description("Base plane: TopXY, FrontXZ, RightYZ, Datum:<name-or-index>, or Face:<1-based-index>.")] string basePlane = "TopXY",
        [Description("Parallel offset distance in millimeters.")] double offsetMm = 20.0,
        [Description("Optional angle in degrees to create an angled datum plane instead of parallel.")] double? angleDegrees = null,
        [Description("Optional custom name for the datum plane (e.g. 'FlangeMount').")] string? name = null,
        CancellationToken ct = default)
    {
        var res = await cad.CreateDatumPlaneAsync(PlaneReference.Parse(basePlane), offsetMm, angleDegrees, name, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }
}
