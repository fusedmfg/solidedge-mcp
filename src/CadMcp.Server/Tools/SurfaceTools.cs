using System.ComponentModel;
using System.Text.Json;
using CadMcp.Core.Abstractions;
using CadMcp.Core.Models;
using ModelContextProtocol.Server;

namespace CadMcp.Server.Tools;

[McpServerToolType]
public sealed class SurfaceTools(ICadBackend cad)
{
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };

    [McpServerTool(Name = "cad_create_extruded_surface"), Description("Create a construction extruded surface from an open or closed 2D polyline profile on the specified plane.")]
    public async Task<string> CreateExtrudedSurfaceAsync(
        [Description("JSON array of 2D points in mm, e.g. [{\"X\":0,\"Y\":0},{\"X\":40,\"Y\":0}].")] string pathPointsJson,
        [Description("Extrusion depth (mm).")] double depthMm,
        [Description(ToolDescriptions.PlaneWithDatumAndFace)] string plane = "TopXY",
        [Description("Optional plane offset (mm).")] double planeOffsetMm = 0,
        [Description("Extrude direction: Positive, Negative, or Symmetric.")] string direction = "Positive",
        [Description("Close the polyline loop (default false).")] bool closedProfile = false,
        [Description("Cap the ends of a closed extruded surface (default false).")] bool wantEndCaps = false,
        CancellationToken ct = default)
    {
        var pts = JsonSerializer.Deserialize<List<Point2D>>(pathPointsJson, JsonOpts)
            ?? throw new ArgumentException("Invalid pathPointsJson.", nameof(pathPointsJson));
        var dir = EnumParser.ParseStrict<ExtrudeDirection>(direction, nameof(direction));
        var res = await cad.CreateExtrudedSurfaceAsync(pts, depthMm, PlaneReference.Parse(plane), planeOffsetMm, dir, closedProfile, wantEndCaps, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_create_offset_surface"), Description("Create a construction offset surface from a 1-based solid body face index (from cad_query_faces).")]
    public async Task<string> CreateOffsetSurfaceAsync(
        [Description("1-based face index from cad_query_faces.")] int faceIndex,
        [Description("Offset distance in mm (0 for exact copy surface).")] double offsetMm,
        [Description("Flip offset normal direction (default false).")] bool flipSide = false,
        CancellationToken ct = default)
    {
        var res = await cad.CreateOffsetSurfaceAsync(faceIndex, offsetMm, flipSide, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_thicken_surface"), Description("Thicken a construction surface (from Extruded, Offset, Revolved, Lofted, Swept, Stitch, Copy, Ruled, Bounded, BlueSurf, or MidSurface) into solid geometry.")]
    public async Task<string> ThickenSurfaceAsync(
        [Description("1-based construction surface index.")] int surfaceIndex,
        [Description("Thicken wall thickness (mm).")] double thicknessMm,
        [Description("Thicken direction: Positive, Negative, or Symmetric.")] string direction = "Positive",
        [Description("True to thicken from OffsetSurfaces, false (default) for ExtrudedSurfaces (overridden when surfaceCollection is specified).")] bool fromOffsetSurfaces = false,
        [Description("Optional surface collection name: Extruded, Offset, Revolved, Lofted, Swept, Stitch, Copy, Ruled, Bounded, BlueSurf, or MidSurface.")] string? surfaceCollection = null,
        CancellationToken ct = default)
    {
        var dir = EnumParser.ParseStrict<ExtrudeDirection>(direction, nameof(direction));
        var res = await cad.ThickenSurfaceAsync(surfaceIndex, thicknessMm, dir, fromOffsetSurfaces, surfaceCollection, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_create_revolved_surface"), Description("Create a construction revolved surface from an open or closed 2D polyline profile and a 2D axis of revolution.")]
    public async Task<string> CreateRevolvedSurfaceAsync(
        [Description("JSON array of 2D profile points in mm, e.g. [{\"X\":20,\"Y\":0},{\"X\":25,\"Y\":40}].")] string pathPointsJson,
        [Description("Revolution axis start X (mm).")] double axisStartXMm,
        [Description("Revolution axis start Y (mm).")] double axisStartYMm,
        [Description("Revolution axis end X (mm).")] double axisEndXMm,
        [Description("Revolution axis end Y (mm).")] double axisEndYMm,
        [Description("Revolution sweep angle in degrees (0, 360], default 360.")] double angleDeg = 360.0,
        [Description(ToolDescriptions.PlaneWithDatumAndFace)] string plane = "TopXY",
        [Description("Optional plane offset (mm).")] double planeOffsetMm = 0,
        [Description("Close the profile loop (default false).")] bool closedProfile = false,
        [Description("Cap the ends of a closed revolved surface (default false).")] bool wantEndCaps = false,
        [Description("Flip revolution direction (default false).")] bool flipDirection = false,
        CancellationToken ct = default)
    {
        var pts = JsonSerializer.Deserialize<List<Point2D>>(pathPointsJson, JsonOpts)
            ?? throw new ArgumentException("Invalid pathPointsJson.", nameof(pathPointsJson));
        var res = await cad.CreateRevolvedSurfaceAsync(
            pts, new Point2D(axisStartXMm, axisStartYMm), new Point2D(axisEndXMm, axisEndYMm),
            angleDeg, PlaneReference.Parse(plane), planeOffsetMm, closedProfile, wantEndCaps, flipDirection, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_create_copy_surface"), Description("Create a zero-offset construction copy surface from a 1-based solid body face index (from cad_query_faces).")]
    public async Task<string> CreateCopySurfaceAsync(
        [Description("1-based face index from cad_query_faces.")] int faceIndex,
        CancellationToken ct = default)
    {
        var res = await cad.CreateCopySurfaceAsync(faceIndex, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_list_construction_surfaces"), Description("List all construction surfaces (Extruded, Offset, Revolved, Lofted, Swept, Stitch, Copy, Ruled, Bounded, BlueSurf, MidSurface) in the active document with their 1-based indices and face counts.")]
    public async Task<string> ListConstructionSurfacesAsync(CancellationToken ct = default)
    {
        var res = await cad.ListConstructionSurfacesAsync(ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_delete_faces"), Description("Delete all faces belonging to a named feature (e.g. a hole, fillet, chamfer, or boss) from the active solid body, with optional Parasolid healing.")]
    public async Task<string> DeleteFacesAsync(
        [Description("Exact feature name from cad_list_features whose faces should be deleted (e.g. 'Hole_1', 'Round_1').")] string featureName,
        [Description("True to heal adjacent faces after deletion (default true); false to leave open/unhealed.")] bool heal = true,
        CancellationToken ct = default)
    {
        var res = await cad.DeleteFacesAsync(featureName, heal, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_create_lofted_surface"), Description("Create a construction lofted surface smoothly interpolating 2 or more closed cross-sections (Circle, Rectangle, Polygon, Ellipse, or Spline) on parallel offset planes.")]
    public async Task<string> CreateLoftedSurfaceAsync(
        [Description("JSON array of LoftSection objects: [{\"PlaneOffsetMm\":0,\"ShapeType\":\"Circle\",\"DiameterMm\":50},{\"PlaneOffsetMm\":50,\"ShapeType\":\"Circle\",\"DiameterMm\":30}].")] string sectionsJson,
        [Description("Base reference plane: " + ToolDescriptions.BuiltInPlanes + ", Datum:<name>, or Face:<index>.")] string basePlane = "TopXY",
        [Description("Cap the start and end of the lofted surface (default false).")] bool wantEndCaps = false,
        CancellationToken ct = default)
    {
        var sections = JsonSerializer.Deserialize<List<LoftSection>>(sectionsJson, JsonOpts)
            ?? throw new ArgumentException("Invalid sectionsJson.", nameof(sectionsJson));
        var res = await cad.CreateLoftedSurfaceAsync(new LoftedSurfaceRequest(sections, PlaneReference.Parse(basePlane), wantEndCaps), ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_create_swept_surface"), Description("Create a construction swept surface by sweeping a circular cross-section along an open 2D polyline path.")]
    public async Task<string> CreateSweptSurfaceAsync(
        [Description("JSON array of 2D path points in mm, e.g. [{\"X\":0,\"Y\":0},{\"X\":0,\"Y\":60}].")] string pathPointsJson,
        [Description("Circular cross-section diameter (mm).")] double sectionDiameterMm,
        [Description("Path reference plane: " + ToolDescriptions.BuiltInPlanes + ", Datum:<name>, or Face:<index>.")] string pathPlane = "FrontXZ",
        [Description("Cap the ends of the swept surface (default false).")] bool wantEndCaps = false,
        CancellationToken ct = default)
    {
        var pts = JsonSerializer.Deserialize<List<Point2D>>(pathPointsJson, JsonOpts)
            ?? throw new ArgumentException("Invalid pathPointsJson.", nameof(pathPointsJson));
        var res = await cad.CreateSweptSurfaceAsync(new SweptSurfaceRequest(pts, sectionDiameterMm, PlaneReference.Parse(pathPlane), wantEndCaps), ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_stitch_surfaces"), Description("Stitch 2 or more adjacent construction surfaces into a single stitched surface body.")]
    public async Task<string> StitchSurfacesAsync(
        [Description("JSON array of surface references: [{\"Collection\":\"Extruded\",\"Index\":1},{\"Collection\":\"Extruded\",\"Index\":2}].")] string surfacesJson,
        [Description("Heal small gaps during stitching (default true).")] bool heal = true,
        [Description("Stitching tolerance in mm (default 0.1).")] double toleranceMm = 0.1,
        CancellationToken ct = default)
    {
        var refs = JsonSerializer.Deserialize<List<SurfaceReference>>(surfacesJson, JsonOpts)
            ?? throw new ArgumentException("Invalid surfacesJson.", nameof(surfacesJson));
        var res = await cad.StitchSurfacesAsync(refs, heal, toleranceMm, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_trim_surface"), Description("Trim a construction surface body using a cutting reference plane and removing the specified side (Left or Right).")]
    public async Task<string> TrimSurfaceAsync(
        [Description("1-based construction model index in doc.Constructions (returned as ConstructionIndex when creating surfaces).")] int constructionIndex,
        [Description("Cutting reference plane: " + ToolDescriptions.BuiltInPlanes + ", Datum:<name>, or Face:<index>.")] string cuttingPlane = "RightYZ",
        [Description("Offset of the cutting plane (mm, default 0).")] double planeOffsetMm = 0,
        [Description("Side of the surface to remove: Left (default) or Right.")] string areaSide = "Left",
        CancellationToken ct = default)
    {
        var side = EnumParser.ParseStrict<TrimSurfaceSide>(areaSide, nameof(areaSide));
        var res = await cad.TrimSurfaceAsync(new TrimSurfaceRequest(constructionIndex, PlaneReference.Parse(cuttingPlane), planeOffsetMm, side), ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_create_ruled_surface"), Description("Create a ruled construction surface extending from one or more 1-based B-rep body edges (Natural, TangentContinuous, NormalToPlane, or TaperedToPlane).")]
    public async Task<string> CreateRuledSurfaceAsync(
        [Description("JSON array of 1-based B-rep edge indices from cad_query_edges, e.g. [1, 2].")] string edgeIndicesJson,
        [Description("Ruled surface extension length in mm (> 0).")] double lengthMm,
        [Description("Ruled surface type: Natural (default), TangentContinuous, NormalToPlane, or TaperedToPlane.")] string ruledType = "Natural",
        [Description("Taper angle in degrees (used with TaperedToPlane, default 0).")] double angleDeg = 0.0,
        [Description("Reference plane for NormalToPlane/TaperedToPlane: " + ToolDescriptions.BuiltInPlanes + ", Datum:<name>, or Face:<index>.")] string referencePlane = "TopXY",
        [Description("Reference plane offset in mm (default 0).")] double planeOffsetMm = 0.0,
        [Description("Flip ruled extension direction (default false).")] bool flipDirection = false,
        [Description("Extend toward the inside side instead of outside (default false).")] bool insideSide = false,
        CancellationToken ct = default)
    {
        var indices = JsonSerializer.Deserialize<List<int>>(edgeIndicesJson, JsonOpts)
            ?? throw new ArgumentException("Invalid edgeIndicesJson.", nameof(edgeIndicesJson));
        var rt = EnumParser.ParseStrict<RuledSurfaceType>(ruledType, nameof(ruledType));
        var res = await cad.CreateRuledSurfaceAsync(
            new RuledSurfaceRequest(indices, lengthMm, rt, angleDeg, PlaneReference.Parse(referencePlane), planeOffsetMm, flipDirection, insideSide), ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_create_bounded_surface"), Description("Create a bounded surface patch (SurfaceByBoundaries) filling a closed loop of 1-based B-rep body edges.")]
    public async Task<string> CreateBoundedSurfaceAsync(
        [Description("JSON array of 1-based B-rep edge indices forming a closed loop, e.g. [1, 2, 3, 4].")] string edgeIndicesJson,
        CancellationToken ct = default)
    {
        var indices = JsonSerializer.Deserialize<List<int>>(edgeIndicesJson, JsonOpts)
            ?? throw new ArgumentException("Invalid edgeIndicesJson.", nameof(edgeIndicesJson));
        var res = await cad.CreateBoundedSurfaceAsync(new BoundedSurfaceRequest(indices), ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_create_blue_surf"), Description("Create a smooth multi-section BlueSurf construction surface through 2 or more cross-section profiles on parallel planes, supporting arbitrary non-planar 3D multi-rail guide curves, G1/G2/Normal end continuity, smoothSpline fitting, and file-backed sectionsFilePath/guideCurvesFilePath.")]
    public async Task<string> CreateBlueSurfAsync(
        [Description("JSON array of LoftSection objects (optional if sectionsFilePath is supplied).")] string? sectionsJson = null,
        [Description("Base reference plane: " + ToolDescriptions.BuiltInPlanes + ", Datum:<name>, or Face:<index>.")] string basePlane = "TopXY",
        [Description("Cap open ends (default false).")] bool wantEndCaps = false,
        [Description("Create a closed periodic surface (requires >= 3 sections, default false).")] bool periodic = false,
        [Description("Optional JSON array of arbitrary 3D guide curves (non-planar {x,y,z} rails).")] string? guideCurvesJson = null,
        [Description("Optional path to a JSON file containing the LoftSection array.")] string? sectionsFilePath = null,
        [Description("Optional path to a JSON file containing the 3D guide curves array.")] string? guideCurvesFilePath = null,
        [Description("Start section continuity: Natural (default), NormalToPlane, Tangent (G1), or Curvature (G2).")] string startContinuity = "Natural",
        [Description("Start continuity tangent magnitude (default 1.0).")] double startContinuityMagnitude = 1.0,
        [Description("End section continuity: Natural (default), NormalToPlane, Tangent (G1), or Curvature (G2).")] string endContinuity = "Natural",
        [Description("End continuity tangent magnitude (default 1.0).")] double endContinuityMagnitude = 1.0,
        [Description("Guide rail start continuity: Natural (default), NormalToPlane, Tangent (G1), or Curvature (G2).")] string guideStartContinuity = "Natural",
        [Description("Guide rail end continuity: Natural (default), NormalToPlane, Tangent (G1), or Curvature (G2).")] string guideEndContinuity = "Natural",
        [Description("Fit smooth closed B-splines through Polygon sections (default false).")] bool smoothSpline = false,
        [Description("Optional chord simplification tolerance in mm (default null).")] double? fitToleranceMm = null,
        [Description("Automatically align closed-loop start vertices across sections (default true).")] bool alignStartVertices = true,
        CancellationToken ct = default)
    {
        string resolvedSections = AdvancedModelingTools.ResolveJsonOrFile(sectionsJson, sectionsFilePath, nameof(sectionsJson), nameof(sectionsFilePath), required: true)!;
        var sections = JsonSerializer.Deserialize<List<LoftSection>>(resolvedSections, JsonOpts)
            ?? throw new ArgumentException("Invalid sectionsJson.", nameof(sectionsJson));
        string? resolvedGuides = AdvancedModelingTools.ResolveJsonOrFile(guideCurvesJson, guideCurvesFilePath, nameof(guideCurvesJson), nameof(guideCurvesFilePath), required: false);
        var guides = AdvancedModelingTools.ParseGuideCurvesJson(resolvedGuides);
        var res = await cad.CreateBlueSurfAsync(new BlueSurfRequest(
            sections,
            PlaneReference.Parse(basePlane),
            wantEndCaps,
            periodic,
            guides,
            startContinuity,
            startContinuityMagnitude,
            endContinuity,
            endContinuityMagnitude,
            guideStartContinuity,
            guideEndContinuity,
            smoothSpline,
            fitToleranceMm,
            alignStartVertices), ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    // === Issue #50: Project Curve to Face, Split Face, and Offset/Emboss Face ===

    [McpServerTool(Name = "cad_project_curve_to_face"), Description("Project a 2D sketch (Circle, Rectangle, Polygon, or Spline) from a reference/datum plane along Normal, ReverseNormal, or Both onto one or more target B-Rep faces, creating a 3D projected curve and projection surface for conformal face splitting.")]
    public async Task<string> ProjectCurveToFaceAsync(
        [Description("JSON array of 1-based target solid body face indices from cad_query_faces, e.g. [1].")] string targetFaceIndicesJson,
        [Description("Sketch shape type: Circle, Rectangle, Polygon, or Spline.")] string shapeType,
        [Description("Sketch reference plane: " + ToolDescriptions.BuiltInPlanes + ", Datum:<name>, or Face:<index>.")] string sketchPlane = "FrontXZ",
        [Description("Sketch plane offset in mm (default 0).")] double planeOffsetMm = 0.0,
        [Description("Circle diameter in mm (when shapeType=Circle).")] double? diameterMm = null,
        [Description("Rectangle width in mm (when shapeType=Rectangle).")] double? widthMm = null,
        [Description("Rectangle depth/height in mm (when shapeType=Rectangle).")] double? depthMm = null,
        [Description("Sketch center X in mm (default 0).")] double centerXMm = 0.0,
        [Description("Sketch center Y in mm (default 0).")] double centerYMm = 0.0,
        [Description("Optional JSON array of 2D {x,y} mm points (when shapeType=Polygon or Spline).")] string? polygonPointsJson = null,
        [Description("Projection direction relative to sketch plane normal: Normal (default), ReverseNormal, or Both.")] string direction = "Normal",
        [Description("Projection ray depth in mm (default 500).")] double projectionDepthMm = 500.0,
        CancellationToken ct = default)
    {
        var targets = JsonSerializer.Deserialize<List<int>>(targetFaceIndicesJson, JsonOpts)
            ?? throw new ArgumentException("Invalid targetFaceIndicesJson.", nameof(targetFaceIndicesJson));
        List<Point2D>? pts = string.IsNullOrWhiteSpace(polygonPointsJson) || string.Equals(polygonPointsJson.Trim(), "null", StringComparison.OrdinalIgnoreCase)
            ? null
            : JsonSerializer.Deserialize<List<Point2D>>(polygonPointsJson, JsonOpts);
        var req = new ProjectCurveToFaceRequest(
            PlaneReference.Parse(sketchPlane), planeOffsetMm, shapeType, targets,
            diameterMm, widthMm, depthMm, centerXMm, centerYMm, pts, direction, projectionDepthMm);
        var res = await cad.ProjectCurveToFaceAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_split_face"), Description("Split one or more target B-Rep faces using a cutting reference plane, an existing construction surface/curve index (constructionIndex), or an inline projected 2D sketch (projectedSketchJson). Returns the new 1-based face indices.")]
    public async Task<string> SplitFaceAsync(
        [Description("JSON array of 1-based target solid body face indices, e.g. [1].")] string targetFaceIndicesJson,
        [Description("Optional cutting reference plane: " + ToolDescriptions.BuiltInPlanes + ", Datum:<name>, or Face:<index>.")] string? cuttingPlane = null,
        [Description("Optional cutting plane offset in mm (default 0).")] double planeOffsetMm = 0.0,
        [Description("Optional 1-based construction surface/curve index in doc.Constructions.")] int? constructionIndex = null,
        [Description("Optional JSON ProjectCurveToFaceRequest object to project and split in one step.")] string? projectedSketchJson = null,
        CancellationToken ct = default)
    {
        var targets = JsonSerializer.Deserialize<List<int>>(targetFaceIndicesJson, JsonOpts)
            ?? throw new ArgumentException("Invalid targetFaceIndicesJson.", nameof(targetFaceIndicesJson));
        PlaneReference? planeRef = string.IsNullOrWhiteSpace(cuttingPlane) || string.Equals(cuttingPlane.Trim(), "null", StringComparison.OrdinalIgnoreCase)
            ? null
            : PlaneReference.Parse(cuttingPlane);
        ProjectCurveToFaceRequest? projReq = null;
        if (!string.IsNullOrWhiteSpace(projectedSketchJson) && !string.Equals(projectedSketchJson.Trim(), "null", StringComparison.OrdinalIgnoreCase))
        {
            var dto = JsonSerializer.Deserialize<ProjectedSketchJsonDto>(projectedSketchJson, JsonOpts)
                ?? throw new ArgumentException("Invalid projectedSketchJson object.", nameof(projectedSketchJson));
            projReq = new ProjectCurveToFaceRequest(
                PlaneReference.Parse(string.IsNullOrWhiteSpace(dto.SketchPlane) ? "FrontXZ" : dto.SketchPlane),
                dto.PlaneOffsetMm ?? 0.0,
                string.IsNullOrWhiteSpace(dto.ShapeType) ? "Circle" : dto.ShapeType,
                targets,
                dto.DiameterMm,
                dto.WidthMm,
                dto.DepthMm,
                dto.CenterXMm ?? 0.0,
                dto.CenterYMm ?? 0.0,
                dto.PolygonPointsMm,
                string.IsNullOrWhiteSpace(dto.Direction) ? "Normal" : dto.Direction,
                dto.ProjectionDepthMm ?? 500.0);
        }
        var res = await cad.SplitFaceAsync(new SplitFaceRequest(targets, planeRef, planeOffsetMm, constructionIndex, projReq), ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    private sealed record ProjectedSketchJsonDto(
        string? SketchPlane = null,
        double? PlaneOffsetMm = null,
        string? ShapeType = null,
        double? DiameterMm = null,
        double? WidthMm = null,
        double? DepthMm = null,
        double? CenterXMm = null,
        double? CenterYMm = null,
        List<Point2D>? PolygonPointsMm = null,
        string? Direction = null,
        double? ProjectionDepthMm = null);

    [McpServerTool(Name = "cad_offset_face"), Description("Offset (recess inward when distanceMm < 0, or emboss outward when distanceMm > 0) one or more B-Rep faces along their surface normal (Model.FaceOffsets.Add) for clean conformal curved-surface recesses and embosses.")]
    public async Task<string> OffsetFaceAsync(
        [Description("JSON array of 1-based face indices from cad_query_faces or cad_split_face, e.g. [4].")] string faceIndicesJson,
        [Description("Signed offset distance in mm: negative recesses inward (e.g. -1.0 mm), positive embosses outward (e.g. +1.5 mm).")] double distanceMm,
        [Description("Recreate adjacent blends/fillets when offsetting (default true).")] bool recreateBlends = true,
        CancellationToken ct = default)
    {
        var indices = JsonSerializer.Deserialize<List<int>>(faceIndicesJson, JsonOpts)
            ?? throw new ArgumentException("Invalid faceIndicesJson.", nameof(faceIndicesJson));
        var res = await cad.OffsetFaceAsync(new OffsetFaceRequest(indices, distanceMm, recreateBlends), ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_create_mid_surface"), Description("Extract a mid-surface construction body from the active Sheet Metal (.psm) document.")]
    public async Task<string> CreateMidSurfaceAsync(
        [Description("Optional offset distance in mm from the neutral mid-surface (default 0).")] double offsetMm = 0.0,
        [Description("Reference layer index (default 0 = neutral mid-layer).")] int referenceLayer = 0,
        CancellationToken ct = default)
    {
        var res = await cad.CreateMidSurfaceAsync(new MidSurfaceRequest(offsetMm, referenceLayer), ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    // === Tier 6 (#2): Surface Editing & 3D Construction Curves ===

    [McpServerTool(Name = "cad_extend_surface"), Description("Extend one or more boundary edges of a construction surface by a specified distance (mm) using Natural, Linear, LinearTangentContinuous, LinearCurvatureContinuous, Reflective, or ConstantRadiusArc extension.")]
    public async Task<string> ExtendSurfaceAsync(
        [Description("1-based construction surface index in doc.Constructions.")] int constructionIndex,
        [Description("JSON array of 1-based edge indices on the construction surface body, e.g. [1].")] string edgeIndicesJson,
        [Description("Extension distance in mm (must be > 0).")] double extensionDistanceMm,
        [Description("Extension type: Linear (default), Natural, LinearTangentContinuous, LinearCurvatureContinuous, Reflective, or ConstantRadiusArc.")] string extensionType = "Linear",
        CancellationToken ct = default)
    {
        var edges = JsonSerializer.Deserialize<List<int>>(edgeIndicesJson, JsonOpts)
            ?? throw new ArgumentException("Invalid edgeIndicesJson.", nameof(edgeIndicesJson));
        var extType = EnumParser.ParseStrict<ExtendSurfaceType>(extensionType, nameof(extensionType));
        var res = await cad.ExtendSurfaceAsync(new ExtendSurfaceRequest(constructionIndex, edges, extensionDistanceMm, extType), ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_intersect_surfaces"), Description("Intersect and auto-trim 2 or more crossing construction surfaces (ConstructionModel.IntersectSurfaces.AddByAutoTrim), optionally stitching and healing the result.")]
    public async Task<string> IntersectSurfacesAsync(
        [Description("JSON array of at least 2 distinct 1-based construction surface indices, e.g. [1, 2].")] string constructionIndicesJson,
        [Description("Invert trimmed regions (default false).")] bool invert = false,
        [Description("Stitch resulting surface bodies (default false).")] bool stitchBodies = false,
        [Description("Heal stitched bodies (default false).")] bool healBodies = false,
        [Description("Stitch tolerance in mm (default 0.1).")] double stitchToleranceMm = 0.1,
        CancellationToken ct = default)
    {
        var indices = JsonSerializer.Deserialize<List<int>>(constructionIndicesJson, JsonOpts)
            ?? throw new ArgumentException("Invalid constructionIndicesJson.", nameof(constructionIndicesJson));
        var res = await cad.IntersectSurfacesAsync(new IntersectSurfacesRequest(indices, invert, stitchBodies, healBodies, stitchToleranceMm), ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_split_curve"), Description("Split a 3D construction curve edge at its intersection with a reference plane (ConstructionModel.SplitCurves.Add).")]
    public async Task<string> SplitCurveAsync(
        [Description("1-based construction curve index in doc.Constructions.")] int constructionIndex,
        [Description("1-based edge index on the construction curve body (default 1).")] int edgeIndex = 1,
        [Description("Cutting reference plane: " + ToolDescriptions.BuiltInPlanes + ", Datum:<name>, or Face:<index>.")] string cuttingPlane = "FrontXZ",
        [Description("Optional cutting plane offset in mm (default 0).")] double planeOffsetMm = 0.0,
        CancellationToken ct = default)
    {
        var res = await cad.SplitCurveAsync(new SplitCurveRequest(constructionIndex, edgeIndex, PlaneReference.Parse(cuttingPlane), planeOffsetMm), ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_create_intersection_curve"), Description("Create a 3D wireframe intersection curve along the intersection of two crossing construction surface faces (Constructions.IntersectionCurves.Add).")]
    public async Task<string> CreateIntersectionCurveAsync(
        [Description("1-based first construction surface index.")] int construction1Index,
        [Description("1-based face index on construction 1 (default 1).")] int face1Index = 1,
        [Description("1-based second construction surface index.")] int construction2Index = 2,
        [Description("1-based face index on construction 2 (default 1).")] int face2Index = 1,
        CancellationToken ct = default)
    {
        var res = await cad.CreateIntersectionCurveAsync(new IntersectionCurveRequest(construction1Index, face1Index, construction2Index, face2Index), ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_create_derived_curve"), Description("Create a 3D derived wireframe curve (Composite or Curve) from 1 or more edges on the primary solid body or a construction body.")]
    public async Task<string> CreateDerivedCurveAsync(
        [Description("JSON array of 1-based edge indices, e.g. [1, 2].")] string edgeIndicesJson,
        [Description("Derived curve type: Composite (default) or Curve.")] string curveType = "Composite",
        [Description("Optional 1-based construction index (omit or null to use the primary solid body).")] int? constructionIndex = null,
        CancellationToken ct = default)
    {
        var edges = JsonSerializer.Deserialize<List<int>>(edgeIndicesJson, JsonOpts)
            ?? throw new ArgumentException("Invalid edgeIndicesJson.", nameof(edgeIndicesJson));
        var ctEnum = EnumParser.ParseStrict<DerivedCurveType>(curveType, nameof(curveType));
        var res = await cad.CreateDerivedCurveAsync(new DerivedCurveRequest(edges, ctEnum, constructionIndex), ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_create_cross_curve"), Description("Create a 3D space curve (Constructions.CrossCurves.Add) by intersecting the orthographic projections of two 2D polyline sketches on non-parallel planes.")]
    public async Task<string> CreateCrossCurveAsync(
        [Description("JSON array of 2D points (mm) for profile 1, e.g. [{\"X\":-20,\"Y\":0},{\"X\":20,\"Y\":10}].")] string profile1PointsJson,
        [Description("Reference plane for profile 1: " + ToolDescriptions.BuiltInPlanes + ", Datum:<name>, or Face:<index>.")] string plane1,
        [Description("JSON array of 2D points (mm) for profile 2, e.g. [{\"X\":-20,\"Y\":10},{\"X\":20,\"Y\":30}].")] string profile2PointsJson,
        [Description("Reference plane for profile 2 (must not be parallel to plane1): " + ToolDescriptions.BuiltInPlanes + ", Datum:<name>, or Face:<index>.")] string plane2,
        [Description("Optional offset (mm) for plane 1 (default 0).")] double plane1OffsetMm = 0.0,
        [Description("Optional offset (mm) for plane 2 (default 0).")] double plane2OffsetMm = 0.0,
        CancellationToken ct = default)
    {
        var pts1 = JsonSerializer.Deserialize<List<Point2D>>(profile1PointsJson, JsonOpts)
            ?? throw new ArgumentException("Invalid profile1PointsJson.", nameof(profile1PointsJson));
        var pts2 = JsonSerializer.Deserialize<List<Point2D>>(profile2PointsJson, JsonOpts)
            ?? throw new ArgumentException("Invalid profile2PointsJson.", nameof(profile2PointsJson));
        var res = await cad.CreateCrossCurveAsync(new CrossCurveRequest(pts1, PlaneReference.Parse(plane1), pts2, PlaneReference.Parse(plane2), plane1OffsetMm, plane2OffsetMm), ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_create_isocline_curve"), Description("Create a 3D isocline (constant draft-angle silhouette) curve on 1 or more solid body faces relative to a reference pull-direction plane.")]
    public async Task<string> CreateIsoclineCurveAsync(
        [Description("JSON array of 1-based solid body face indices, e.g. [1].")] string faceIndicesJson,
        [Description("Draft / isocline angle in degrees (strictly between -90 and +90).")] double angleDeg,
        [Description("Pull-direction reference plane: " + ToolDescriptions.BuiltInPlanes + ", Datum:<name>, or Face:<index>.")] string referencePlane = "FrontXZ",
        [Description("Optional plane offset in mm (default 0).")] double planeOffsetMm = 0.0,
        [Description("Isocline direction: Left (default) or Right.")] string direction = "Left",
        CancellationToken ct = default)
    {
        var faces = JsonSerializer.Deserialize<List<int>>(faceIndicesJson, JsonOpts)
            ?? throw new ArgumentException("Invalid faceIndicesJson.", nameof(faceIndicesJson));
        var dir = EnumParser.ParseStrict<IsoclineDirection>(direction, nameof(direction));
        var res = await cad.CreateIsoclineCurveAsync(new IsoclineCurveRequest(faces, angleDeg, PlaneReference.Parse(referencePlane), planeOffsetMm, dir), ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }
}
