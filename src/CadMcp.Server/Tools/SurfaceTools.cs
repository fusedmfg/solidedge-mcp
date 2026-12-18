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
        [Description("Reference plane: TopXY, FrontXZ, RightYZ, Datum:<name-or-index>, or Face:<1-based-index>.")] string plane = "TopXY",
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
        [Description("Reference plane: TopXY (default), FrontXZ, RightYZ, Datum:<name>, or Face:<index>.")] string plane = "TopXY",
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

    [McpServerTool(Name = "cad_create_lofted_surface"), Description("Create a construction lofted surface smoothly interpolating 2 or more closed cross-sections (Circle, Rectangle, or Polygon) on parallel offset planes.")]
    public async Task<string> CreateLoftedSurfaceAsync(
        [Description("JSON array of LoftSection objects: [{\"PlaneOffsetMm\":0,\"ShapeType\":\"Circle\",\"DiameterMm\":50},{\"PlaneOffsetMm\":50,\"ShapeType\":\"Circle\",\"DiameterMm\":30}].")] string sectionsJson,
        [Description("Base reference plane: TopXY (default), FrontXZ, RightYZ, Datum:<name>, or Face:<index>.")] string basePlane = "TopXY",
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
        [Description("Path reference plane: FrontXZ (default), TopXY, RightYZ, Datum:<name>, or Face:<index>.")] string pathPlane = "FrontXZ",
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
        [Description("Cutting reference plane: RightYZ (default), TopXY, FrontXZ, Datum:<name>, or Face:<index>.")] string cuttingPlane = "RightYZ",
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
        [Description("Reference plane for NormalToPlane/TaperedToPlane: TopXY (default), FrontXZ, RightYZ, Datum:<name>, or Face:<index>.")] string referencePlane = "TopXY",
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

    [McpServerTool(Name = "cad_create_blue_surf"), Description("Create a smooth multi-section BlueSurf construction surface through 2 or more cross-section profiles (Circle, Rectangle, or Polygon) on parallel planes.")]
    public async Task<string> CreateBlueSurfAsync(
        [Description("JSON array of LoftSection objects (ShapeType: Circle|Rectangle|Polygon, PlaneOffsetMm, CenterXMm, CenterYMm, DiameterMm/WidthMm/DepthMm/PolygonPointsMm).")] string sectionsJson,
        [Description("Base reference plane: TopXY (default), FrontXZ, RightYZ, Datum:<name>, or Face:<index>.")] string basePlane = "TopXY",
        [Description("Cap open ends (default false).")] bool wantEndCaps = false,
        [Description("Create a closed periodic surface (requires >= 3 sections, default false).")] bool periodic = false,
        CancellationToken ct = default)
    {
        var sections = JsonSerializer.Deserialize<List<LoftSection>>(sectionsJson, JsonOpts)
            ?? throw new ArgumentException("Invalid sectionsJson.", nameof(sectionsJson));
        var res = await cad.CreateBlueSurfAsync(new BlueSurfRequest(sections, PlaneReference.Parse(basePlane), wantEndCaps, periodic), ct);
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
}
