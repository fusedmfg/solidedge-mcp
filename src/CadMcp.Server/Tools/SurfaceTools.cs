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

    [McpServerTool(Name = "cad_thicken_surface"), Description("Thicken a construction surface (from ExtrudedSurfaces, OffsetSurfaces, or RevolvedSurfaces) into solid geometry.")]
    public async Task<string> ThickenSurfaceAsync(
        [Description("1-based construction surface index.")] int surfaceIndex,
        [Description("Thicken wall thickness (mm).")] double thicknessMm,
        [Description("Thicken direction: Positive, Negative, or Symmetric.")] string direction = "Positive",
        [Description("True to thicken from OffsetSurfaces, false (default) for ExtrudedSurfaces (overridden when surfaceCollection is specified).")] bool fromOffsetSurfaces = false,
        [Description("Optional surface collection name: Extruded, Offset, Revolved, Lofted, Swept, Stitch, or Copy.")] string? surfaceCollection = null,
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

    [McpServerTool(Name = "cad_list_construction_surfaces"), Description("List all construction surfaces (Extruded, Offset, Revolved, Lofted, Swept, Stitch, Copy) in the active document with their 1-based indices and face counts.")]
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
}
