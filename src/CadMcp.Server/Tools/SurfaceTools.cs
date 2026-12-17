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

    [McpServerTool(Name = "cad_thicken_surface"), Description("Thicken a construction surface (from ExtrudedSurfaces or OffsetSurfaces) into solid geometry.")]
    public async Task<string> ThickenSurfaceAsync(
        [Description("1-based construction surface index.")] int surfaceIndex,
        [Description("Thicken wall thickness (mm).")] double thicknessMm,
        [Description("Thicken direction: Positive, Negative, or Symmetric.")] string direction = "Positive",
        [Description("True to thicken from OffsetSurfaces, false (default) for ExtrudedSurfaces.")] bool fromOffsetSurfaces = false,
        CancellationToken ct = default)
    {
        var dir = EnumParser.ParseStrict<ExtrudeDirection>(direction, nameof(direction));
        var res = await cad.ThickenSurfaceAsync(surfaceIndex, thicknessMm, dir, fromOffsetSurfaces, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }
}
