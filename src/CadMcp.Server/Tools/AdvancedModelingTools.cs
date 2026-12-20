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

    [McpServerTool(Name = "cad_variable_fillet_edges"), Description("Apply a variable-radius fillet (startRadiusMm to endRadiusMm) along a specific 1-based edge index returned by cad_query_edges (Model.Rounds.AddVariable).")]
    public async Task<string> VariableFilletEdgesAsync(
        [Description("1-based edge index from cad_query_edges.")] int edgeIndex,
        [Description("Fillet radius at edge start vertex (mm).")] double startRadiusMm,
        [Description("Fillet radius at edge end vertex (mm).")] double endRadiusMm,
        [Description("Roll fillet across tangent-connected edges (default false).")] bool rollAcrossTangentEdges = false,
        CancellationToken ct = default)
    {
        var res = await cad.VariableFilletEdgesAsync(new VariableFilletRequest(edgeIndex, startRadiusMm, endRadiusMm, rollAcrossTangentEdges), ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_face_blend"), Description("Apply a smooth face-to-face surface blend (Model.Rounds.AddSurfaceBlend) of specified radius (mm) between two 1-based face indices returned by cad_query_faces.")]
    public async Task<string> FaceBlendAsync(
        [Description("1-based first face index from cad_query_faces.")] int face1Index,
        [Description("1-based second face index from cad_query_faces.")] int face2Index,
        [Description("Blend radius in millimeters.")] double radiusMm,
        [Description("Reverse side normal of face 1 (default false).")] bool reverseFace1Side = false,
        [Description("Reverse side normal of face 2 (default false).")] bool reverseFace2Side = false,
        [Description("Trim input faces to blend (default true).")] bool trimInput = true,
        [Description("Trim blend output to input faces (default true).")] bool trimOutput = true,
        CancellationToken ct = default)
    {
        var res = await cad.FaceBlendAsync(new FaceBlendRequest(face1Index, face2Index, radiusMm, reverseFace1Side, reverseFace2Side, trimInput, trimOutput), ct);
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
        [Description(ToolDescriptions.PlaneWithDatumAndFace)] string plane = "TopXY",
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
        [Description(ToolDescriptions.PlaneWithDatumAndFace)] string plane = "TopXY",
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
        [Description(ToolDescriptions.PlaneWithDatumAndFace)] string plane = "TopXY",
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
        [Description(ToolDescriptions.PlaneWithDatumAndFace)] string plane = "TopXY",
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
        [Description("Mirror plane: " + ToolDescriptions.BuiltInPlanes + ", Datum:<name-or-index>, or Face:<1-based-index>.")] string mirrorPlane = "RightYZ",
        [Description("Optional plane offset (mm).")] double planeOffsetMm = 0,
        CancellationToken ct = default)
    {
        var names = JsonSerializer.Deserialize<List<string>>(featureNamesJson) ?? throw new ArgumentException("Invalid featureNamesJson.");
        var req = new MirrorFeaturesRequest(names, PlaneReference.Parse(mirrorPlane), planeOffsetMm);
        var res = await cad.MirrorFeaturesAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_mirror_body"), Description("Mirror an entire solid design body across a reference plane (TopXY, FrontXZ, RightYZ, Datum:<name>, or Face:<index>) to form a symmetric full body (or mirror-only when removeOriginal=true). Ideal for lofted aerodynamic hulls/fuselages built as a half-body.")]
    public async Task<string> MirrorBodyAsync(
        [Description("Mirror plane: " + ToolDescriptions.BuiltInPlanes + ", Datum:<name-or-index>, or Face:<1-based-index>.")] string mirrorPlane = "FrontXZ",
        [Description("Optional plane offset (mm).")] double planeOffsetMm = 0,
        [Description("Optional target body name or 1-based index (omit to mirror the active/primary body).")] string? bodyNameOrIndex = null,
        [Description("Set true to remove the original half-body and keep only the mirrored copy (default false, merges both halves).")] bool removeOriginal = false,
        CancellationToken ct = default)
    {
        var res = await cad.MirrorBodyAsync(PlaneReference.Parse(mirrorPlane), planeOffsetMm, bodyNameOrIndex, removeOriginal, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    // === P1: LOFT, SWEEP, SHELL, DRAFT, RIB, DATUM PLANES ===

    [McpServerTool(Name = "cad_loft_profiles"), Description("Loft smoothly through 2 or more cross-sections (Circle, Rectangle, Polygon, Ellipse, or Spline; inline sectionsJson or disk sectionsFilePath), with optional smoothSpline B-spline fitting, automatic start-vertex alignment, G1/G2 continuity, and planar or non-planar 3D multi-rail guide curves.")]
    public async Task<string> LoftProfilesAsync(
        [Description("JSON array of LoftSection objects (optional if sectionsFilePath is supplied).")] string? sectionsJson = null,
        [Description("Base reference plane: " + ToolDescriptions.BuiltInPlanes + ", Datum:<name-or-index>, or Face:<1-based-index>.")] string basePlane = "TopXY",
        [Description("Set true for lofted cutout.")] bool isCutout = false,
        [Description("Optional JSON array of 3D guide curves (planar or non-planar 3D rails).")] string? guideCurvesJson = null,
        [Description("Optional path to a JSON file containing the LoftSection array (avoids inline JSON context bloat).")] string? sectionsFilePath = null,
        [Description("Optional path to a JSON file containing the guide curves array.")] string? guideCurvesFilePath = null,
        [Description("Fit smooth closed B-splines through Polygon sections instead of faceted linear segments (default false).")] bool smoothSpline = false,
        [Description("Optional chord simplification tolerance in mm before fitting sections (default null = no simplification).")] double? fitToleranceMm = null,
        [Description("Automatically align closed-loop start vertices across consecutive sections to prevent twisting (default true).")] bool alignStartVertices = true,
        [Description("Start section continuity: Natural (default), NormalToSection, Tangent (G1), or Curvature (G2).")] string startContinuity = "Natural",
        [Description("Start continuity tangent magnitude (default 1.0).")] double startContinuityMagnitude = 1.0,
        [Description("End section continuity: Natural (default), NormalToSection, Tangent (G1), or Curvature (G2).")] string endContinuity = "Natural",
        [Description("End continuity tangent magnitude (default 1.0).")] double endContinuityMagnitude = 1.0,
        CancellationToken ct = default)
    {
        string resolvedSectionsJson = ResolveJsonOrFile(sectionsJson, sectionsFilePath, nameof(sectionsJson), nameof(sectionsFilePath), required: true)!;
        var sections = JsonSerializer.Deserialize<List<LoftSection>>(resolvedSectionsJson, JsonOpts) ?? throw new ArgumentException("Invalid sectionsJson.");
        string? resolvedGuidesJson = ResolveJsonOrFile(guideCurvesJson, guideCurvesFilePath, nameof(guideCurvesJson), nameof(guideCurvesFilePath), required: false);
        IReadOnlyList<LoftGuideCurve>? guideCurves = ParseGuideCurvesJson(resolvedGuidesJson);
        var req = new LoftRequest(
            PlaneReference.Parse(basePlane),
            sections,
            isCutout,
            guideCurves,
            smoothSpline,
            fitToleranceMm,
            alignStartVertices,
            startContinuity,
            startContinuityMagnitude,
            endContinuity,
            endContinuityMagnitude);
        var res = await cad.LoftProfilesAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    public static string? ResolveJsonOrFile(string? inlineJson, string? filePath, string inlineParam, string fileParam, bool required)
    {
        bool hasFile = !string.IsNullOrWhiteSpace(filePath) && !string.Equals(filePath.Trim(), "null", StringComparison.OrdinalIgnoreCase);
        bool hasInline = !string.IsNullOrWhiteSpace(inlineJson) && !string.Equals(inlineJson.Trim(), "null", StringComparison.OrdinalIgnoreCase);
        if (hasFile)
        {
            string full = Path.GetFullPath(filePath!.Trim());
            if (!File.Exists(full))
                throw new FileNotFoundException($"JSON input file not found for {fileParam}: {full}", full);
            return File.ReadAllText(full);
        }
        if (hasInline)
            return inlineJson;
        if (required)
            throw new ArgumentException($"Either {inlineParam} or {fileParam} must be provided.");
        return null;
    }

    public static IReadOnlyList<LoftGuideCurve>? ParseGuideCurvesJson(string? guideCurvesJson)
    {
        if (string.IsNullOrWhiteSpace(guideCurvesJson))
            return null;
        string trimmed = guideCurvesJson.Trim();
        if (string.Equals(trimmed, "null", StringComparison.OrdinalIgnoreCase))
            return null;

        using var doc = JsonDocument.Parse(trimmed);
        if (doc.RootElement.ValueKind != JsonValueKind.Array)
            throw new ArgumentException("guideCurvesJson must be a JSON array.", nameof(guideCurvesJson));

        var result = new List<LoftGuideCurve>(doc.RootElement.GetArrayLength());
        foreach (var el in doc.RootElement.EnumerateArray())
        {
            if (el.ValueKind == JsonValueKind.Array)
            {
                var pts = JsonSerializer.Deserialize<List<Point3D>>(el.GetRawText(), JsonOpts)
                    ?? throw new ArgumentException("Invalid 3D point array in guideCurvesJson.", nameof(guideCurvesJson));
                result.Add(new LoftGuideCurve(pts, "Spline"));
            }
            else if (el.ValueKind == JsonValueKind.Object)
            {
                var gc = JsonSerializer.Deserialize<LoftGuideCurve>(el.GetRawText(), JsonOpts)
                    ?? throw new ArgumentException("Invalid guide curve object in guideCurvesJson.", nameof(guideCurvesJson));
                string normalizedType = string.IsNullOrWhiteSpace(gc.CurveType) ? "Spline" : gc.CurveType.Trim();
                result.Add(gc with { CurveType = normalizedType });
            }
            else
            {
                throw new ArgumentException("Each entry in guideCurvesJson must be an object {\"pointsMm\":[...]} or an array of 3D points.", nameof(guideCurvesJson));
            }
        }
        return result;
    }

    [McpServerTool(Name = "cad_sweep_profile"), Description("Sweep a circular cross-section along a multi-point path (e.g. bent tubing, handles, O-ring grooves).")]
    public async Task<string> SweepProfileAsync(
        [Description("JSON array of 2D path points in mm, e.g. [{\"x\":0,\"y\":0},{\"x\":40,\"y\":0},{\"x\":60,\"y\":25}].")] string pathPointsJson,
        [Description("Cross-section diameter in millimeters.")] double sectionDiameterMm,
        [Description("Path plane: " + ToolDescriptions.BuiltInPlanes + ", Datum:<name-or-index>, or Face:<1-based-index>.")] string pathPlane = "FrontXZ",
        [Description("Set true for swept cutout.")] bool isCutout = false,
        CancellationToken ct = default)
    {
        var pts = JsonSerializer.Deserialize<List<Point2D>>(pathPointsJson, JsonOpts) ?? throw new ArgumentException("Invalid pathPointsJson.");
        var req = new SweepProfileRequest(PlaneReference.Parse(pathPlane), pts, sectionDiameterMm, isCutout);
        var res = await cad.SweepProfileAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_shell_body"), Description("Hollow out the active solid body into a thin-walled shell with optional open faces (indices or selector), per-face unique thickness overrides (uniqueFaceThicknessesJson), and diagnostic tight-radius/sliver-face/short-edge reporting on failure.")]
    public async Task<string> ShellBodyAsync(
        [Description("Uniform wall thickness in millimeters.")] double wallThicknessMm,
        [Description("Optional JSON array of 1-based face indices to open/remove, e.g. [6].")] string? openFaceIndicesJson = null,
        [Description("Set true to thicken outward instead of hollowing inward.")] bool outward = false,
        [Description("Optional directional/extremum open-face selector(s), e.g. 'Bottom', 'Top', 'MinZ', 'MaxX', or comma-separated 'MinX,MaxX'.")] string? openFaceSelector = null,
        [Description("Optional JSON array of per-face thickness overrides: [{\"faceIndex\":2,\"thicknessMm\":5.0}].")] string? uniqueFaceThicknessesJson = null,
        CancellationToken ct = default)
    {
        IReadOnlyList<int>? openFaces = string.IsNullOrWhiteSpace(openFaceIndicesJson) || string.Equals(openFaceIndicesJson.Trim(), "null", StringComparison.OrdinalIgnoreCase)
            ? null
            : JsonSerializer.Deserialize<List<int>>(openFaceIndicesJson);
        IReadOnlyList<UniqueFaceThickness>? uniqueThicknesses = string.IsNullOrWhiteSpace(uniqueFaceThicknessesJson) || string.Equals(uniqueFaceThicknessesJson.Trim(), "null", StringComparison.OrdinalIgnoreCase)
            ? null
            : JsonSerializer.Deserialize<List<UniqueFaceThickness>>(uniqueFaceThicknessesJson, JsonOpts);
        var res = await cad.ShellBodyAsync(wallThicknessMm, openFaces, outward, openFaceSelector, uniqueThicknesses, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_add_draft"), Description("Apply a mold/casting draft angle in degrees to specific 1-based face indices relative to a draft pull plane.")]
    public async Task<string> AddDraftAsync(
        [Description("JSON array of 1-based face indices from cad_query_faces.")] string faceIndicesJson,
        [Description("Draft angle in degrees (e.g. 2.0).")] double angleDegrees,
        [Description("Draft pull reference plane: " + ToolDescriptions.BuiltInPlanes + ", Datum:<name-or-index>, or Face:<1-based-index>.")] string draftPlane = "TopXY",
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
        [Description("Sketch plane: " + ToolDescriptions.BuiltInPlanes + ", Datum:<name-or-index>, or Face:<1-based-index>.")] string plane = "FrontXZ",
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
        [Description("Base plane: " + ToolDescriptions.BuiltInPlanes + ", Datum:<name-or-index>, or Face:<1-based-index>.")] string basePlane = "TopXY",
        [Description("Parallel offset distance in millimeters.")] double offsetMm = 20.0,
        [Description("Optional angle in degrees to create an angled datum plane instead of parallel.")] double? angleDegrees = null,
        [Description("Optional custom name for the datum plane (e.g. 'FlangeMount').")] string? name = null,
        CancellationToken ct = default)
    {
        var res = await cad.CreateDatumPlaneAsync(PlaneReference.Parse(basePlane), offsetMm, angleDegrees, name, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }
}
