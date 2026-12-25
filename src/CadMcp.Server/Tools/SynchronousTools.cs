using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization;
using CadMcp.Core.Abstractions;
using CadMcp.Core.Models;
using ModelContextProtocol.Server;

namespace CadMcp.Server.Tools;

[McpServerToolType]
public sealed class SynchronousTools(ICadBackend cad)
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) }
    };

    [McpServerTool(Name = "cad_move_to_synchronous"), Description("Convert ordered features in the active Part/Sheet Metal document to Synchronous modeling mode (PartDocument.MoveToSynchronous) so direct face edits can be performed.")]
    public async Task<string> MoveToSynchronousAsync(
        [Description("Optional ordered feature name to convert (omit to convert starting from the first feature).")] string? featureName = null,
        [Description("Also convert dependent ordered features (default true).")] bool extendSelection = true,
        [Description("Ignore non-fatal conversion warnings (default true).")] bool ignoreWarnings = true,
        CancellationToken ct = default)
    {
        var res = await cad.MoveToSynchronousAsync(featureName, extendSelection, ignoreWarnings, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_sync_move_faces"), Description("Directly translate one or more faces in a Synchronous Part/Sheet Metal model along a direction vector by a distance in mm (Model.SyncLinearMove).")]
    public async Task<string> SyncMoveFacesAsync(
        [Description("JSON array of 1-based face indices from cad_query_faces (e.g. [3] or [3, 5]).")] string faceIndicesJson,
        [Description("Move direction X component.")] double directionX,
        [Description("Move direction Y component.")] double directionY,
        [Description("Move direction Z component.")] double directionZ,
        [Description("Translation distance in mm (non-zero; sign follows direction vector).")] double distanceMm,
        [Description("Connected face behavior: ExtendTrim (default), Tip, or Lift.")] string connectedFaceBehavior = "ExtendTrim",
        [Description("Copy faces instead of moving (default false).")] bool copy = false,
        [Description("Detach faces from adjacent faces (default false).")] bool detach = false,
        CancellationToken ct = default)
    {
        var indices = JsonSerializer.Deserialize<List<int>>(faceIndicesJson, JsonOpts)
            ?? throw new ArgumentException("Invalid faceIndicesJson.", nameof(faceIndicesJson));
        var req = new SyncMoveFacesRequest(
            indices, directionX, directionY, directionZ, distanceMm,
            EnumParser.ParseStrict<SyncConnectedFaceBehavior>(connectedFaceBehavior, nameof(connectedFaceBehavior)),
            copy, detach);
        var res = await cad.SyncMoveFacesAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_sync_rotate_faces"), Description("Directly rotate one or more faces in a Synchronous Part/Sheet Metal model about a 3D axis by an angle in degrees (Model.SyncRotate).")]
    public async Task<string> SyncRotateFacesAsync(
        [Description("JSON array of 1-based face indices from cad_query_faces.")] string faceIndicesJson,
        [Description("Axis start point X in mm.")] double axisStartXMm,
        [Description("Axis start point Y in mm.")] double axisStartYMm,
        [Description("Axis start point Z in mm.")] double axisStartZMm,
        [Description("Axis end point X in mm.")] double axisEndXMm,
        [Description("Axis end point Y in mm.")] double axisEndYMm,
        [Description("Axis end point Z in mm.")] double axisEndZMm,
        [Description("Rotation angle in degrees (non-zero).")] double angleDeg,
        [Description("Connected face behavior: ExtendTrim (default), Tip, or Lift.")] string connectedFaceBehavior = "ExtendTrim",
        [Description("Copy faces instead of rotating (default false).")] bool copy = false,
        [Description("Detach faces from adjacent faces (default false).")] bool detach = false,
        CancellationToken ct = default)
    {
        var indices = JsonSerializer.Deserialize<List<int>>(faceIndicesJson, JsonOpts)
            ?? throw new ArgumentException("Invalid faceIndicesJson.", nameof(faceIndicesJson));
        var req = new SyncRotateFacesRequest(
            indices,
            new Point3D(axisStartXMm, axisStartYMm, axisStartZMm),
            new Point3D(axisEndXMm, axisEndYMm, axisEndZMm),
            angleDeg,
            EnumParser.ParseStrict<SyncConnectedFaceBehavior>(connectedFaceBehavior, nameof(connectedFaceBehavior)),
            copy, detach);
        var res = await cad.SyncRotateFacesAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_sync_radiate_faces"), Description("Directly expand or contract one or more cylindrical/conical faces in a Synchronous Part/Sheet Metal model by a radial delta in mm (Model.SyncRadiate).")]
    public async Task<string> SyncRadiateFacesAsync(
        [Description("JSON array of 1-based cylindrical/conical face indices from cad_query_faces.")] string faceIndicesJson,
        [Description("Radial delta in mm (positive = larger radius, negative = smaller radius).")] double deltaRadiusMm,
        [Description("Also radiate coaxial cylindrical faces (default true).")] bool radiateAllCoaxialFaces = true,
        CancellationToken ct = default)
    {
        var indices = JsonSerializer.Deserialize<List<int>>(faceIndicesJson, JsonOpts)
            ?? throw new ArgumentException("Invalid faceIndicesJson.", nameof(faceIndicesJson));
        var req = new SyncRadiateFacesRequest(indices, deltaRadiusMm, radiateAllCoaxialFaces);
        var res = await cad.SyncRadiateFacesAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_replace_face"), Description("Replace a solid face with a reference plane or construction surface face (Model.ReplaceFaces.Add, Ordered mode).")]
    public async Task<string> ReplaceFaceAsync(
        [Description("1-based face index from cad_query_faces to replace.")] int faceIndex,
        [Description("Optional target reference plane (mutually exclusive with constructionSurfaceIndex): " + ToolDescriptions.PlaneWithDatum)] string? targetPlane = null,
        [Description("Optional offset distance (mm) from targetPlane (default 0).")] double targetPlaneOffsetMm = 0.0,
        [Description("Optional 1-based construction surface index (mutually exclusive with targetPlane). When constructionSurfaceCollection is omitted, indexes flat doc.Constructions; when specified, indexes that typed collection from cad_list_construction_surfaces.")] int? constructionSurfaceIndex = null,
        [Description("1-based face index inside the construction surface body (default 1).")] int constructionFaceIndex = 1,
        [Description("Optional typed construction surface collection name from cad_list_construction_surfaces (e.g. ExtrudedSurfaces, OffsetSurfaces, PartingSurfaces).")] string? constructionSurfaceCollection = null,
        CancellationToken ct = default)
    {
        PlaneReference? parsedPlane = string.IsNullOrWhiteSpace(targetPlane) ? null : PlaneReference.Parse(targetPlane);
        var req = new ReplaceFaceRequest(faceIndex, parsedPlane, targetPlaneOffsetMm, constructionSurfaceIndex, constructionFaceIndex, constructionSurfaceCollection);
        var res = await cad.ReplaceFaceAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_redefine_face"), Description("Redefine one or more solid faces with controlled boundary tangency and patch topology (Model.RedefineFaces.Add, Ordered mode).")]
    public async Task<string> RedefineFaceAsync(
        [Description("JSON array of 1-based face indices from cad_query_faces (e.g. [3]).")] string faceIndicesJson,
        [Description("Optional JSON array of 1-based boundary edge indices from cad_query_edges (omit to auto-collect edges of selected faces).")] string? boundaryEdgeIndicesJson = null,
        [Description("Boundary tangency continuity: Natural (default), TangentContinuous, CurvatureContinuous, or NormalToPlane.")] string tangencyType = "Natural",
        [Description("Patch topology: Minimal, Single (default), or Multiple.")] string patchTopology = "Single",
        [Description("Replace faces directly on the solid body (default true).")] bool replaceFacesOnSolidBody = true,
        CancellationToken ct = default)
    {
        var faceIndices = JsonSerializer.Deserialize<List<int>>(faceIndicesJson, JsonOpts)
            ?? throw new ArgumentException("Invalid faceIndicesJson.", nameof(faceIndicesJson));
        IReadOnlyList<int>? edgeIndices = string.IsNullOrWhiteSpace(boundaryEdgeIndicesJson)
            ? null
            : JsonSerializer.Deserialize<List<int>>(boundaryEdgeIndicesJson, JsonOpts)
                ?? throw new ArgumentException("Invalid boundaryEdgeIndicesJson.", nameof(boundaryEdgeIndicesJson));
        var req = new RedefineFaceRequest(
            faceIndices,
            edgeIndices,
            EnumParser.ParseStrict<RedefineFaceTangencyType>(tangencyType, nameof(tangencyType)),
            EnumParser.ParseStrict<RedefineFacePatchTopology>(patchTopology, nameof(patchTopology)),
            replaceFacesOnSolidBody);
        var res = await cad.RedefineFaceAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_resize_holes"), Description("Resize one or more cylindrical/conical hole faces to a new diameter in mm (Model.ResizeHoles.Add, Ordered mode).")]
    public async Task<string> ResizeHolesAsync(
        [Description("JSON array of 1-based cylindrical/conical hole face indices from cad_query_faces.")] string faceIndicesJson,
        [Description("New hole diameter in mm (> 0).")] double diameterMm,
        [Description("Hole extent type: ThroughAll (default), Finite, or None.")] string extentType = "ThroughAll",
        CancellationToken ct = default)
    {
        var faceIndices = JsonSerializer.Deserialize<List<int>>(faceIndicesJson, JsonOpts)
            ?? throw new ArgumentException("Invalid faceIndicesJson.", nameof(faceIndicesJson));
        var req = new ResizeHolesRequest(
            faceIndices,
            diameterMm,
            EnumParser.ParseStrict<ResizeHoleExtentType>(extentType, nameof(extentType)));
        var res = await cad.ResizeHolesAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_resize_rounds"), Description("Resize one or more round/fillet faces to a new radius in mm (Model.ResizeRounds.Add, Ordered mode).")]
    public async Task<string> ResizeRoundsAsync(
        [Description("JSON array of 1-based round face indices from cad_query_faces.")] string faceIndicesJson,
        [Description("New round radius in mm (> 0).")] double radiusMm,
        CancellationToken ct = default)
    {
        var faceIndices = JsonSerializer.Deserialize<List<int>>(faceIndicesJson, JsonOpts)
            ?? throw new ArgumentException("Invalid faceIndicesJson.", nameof(faceIndicesJson));
        var res = await cad.ResizeRoundsAsync(new ResizeRoundsRequest(faceIndices, radiusMm), ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_resize_bends"), Description("Resize one or more cylindrical sheet metal bend faces to a new radius in mm (Model.ResizeBends.Add, Sheet Metal Ordered mode).")]
    public async Task<string> ResizeBendsAsync(
        [Description("JSON array of 1-based cylindrical bend face indices from cad_query_faces.")] string faceIndicesJson,
        [Description("New bend radius in mm (> 0).")] double radiusMm,
        CancellationToken ct = default)
    {
        var faceIndices = JsonSerializer.Deserialize<List<int>>(faceIndicesJson, JsonOpts)
            ?? throw new ArgumentException("Invalid faceIndicesJson.", nameof(faceIndicesJson));
        var res = await cad.ResizeBendsAsync(new ResizeBendsRequest(faceIndices, radiusMm), ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_delete_holes"), Description("Delete holes either by selecting a specific hole face (AddByFace) or by maximum diameter threshold (Add) in Ordered mode.")]
    public async Task<string> DeleteHolesAsync(
        [Description("Optional 1-based hole face index from cad_query_faces (mutually exclusive with thresholdDiameterMm).")] int? faceIndex = null,
        [Description("Optional threshold diameter in mm — deletes matching holes <= threshold (mutually exclusive with faceIndex).")] double? thresholdDiameterMm = null,
        [Description("Hole type filter for threshold mode: All (default), FeaturesOnly, or CylindersAndConesOnly.")] string holeType = "All",
        CancellationToken ct = default)
    {
        var req = new DeleteHolesRequest(
            faceIndex,
            thresholdDiameterMm,
            EnumParser.ParseStrict<DeleteHoleType>(holeType, nameof(holeType)));
        var res = await cad.DeleteHolesAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_delete_blends"), Description("Remove a round/fillet blend face and heal adjacent faces (Model.DeleteBlends.Add, Ordered mode).")]
    public async Task<string> DeleteBlendAsync(
        [Description("1-based blend/round face index from cad_query_faces.")] int faceIndex,
        CancellationToken ct = default)
    {
        var res = await cad.DeleteBlendAsync(new DeleteBlendRequest(faceIndex), ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_delete_region"), Description("Delete a bounded region (e.g. boss or pocket) using a boundary edge and a side-indicator face (Model.DeleteRegions.Add, Ordered mode).")]
    public async Task<string> DeleteRegionAsync(
        [Description("1-based closed boundary edge index from cad_query_edges (e.g. circular base edge of a boss).")] int boundaryEdgeIndex,
        [Description("1-based face index on the side of the boundary edge to remove.")] int sideIndicatorFaceIndex,
        CancellationToken ct = default)
    {
        var res = await cad.DeleteRegionAsync(new DeleteRegionRequest(boundaryEdgeIndex, sideIndicatorFaceIndex), ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_offset_edge"), Description("Offset a body edge along an adjacent face by a distance in mm (Model.OffsetEdges.Add, Ordered or Synchronous mode).")]
    public async Task<string> OffsetEdgeAsync(
        [Description("1-based edge index from cad_query_edges.")] int edgeIndex,
        [Description("1-based adjacent face index from cad_query_faces.")] int faceIndex,
        [Description("Offset distance in mm (> 0).")] double offsetDistanceMm,
        [Description("Reverse offset direction across the face (default false = Left, true = Right).")] bool reverseDirection = false,
        CancellationToken ct = default)
    {
        var res = await cad.OffsetEdgeAsync(new OffsetEdgeRequest(edgeIndex, faceIndex, offsetDistanceMm, reverseDirection), ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_manage_live_section"), Description("List, add (Synchronous mode required), or delete live cross-sections on the active Part/Sheet Metal model (Model.LiveSections).")]
    public async Task<string> ManageLiveSectionAsync(
        [Description("Action: List (default), Add, or Delete.")] string action = "List",
        [Description("Optional plane for Add (default TopXY): " + ToolDescriptions.PlaneWithDatumAndFace)] string? plane = null,
        [Description("Offset distance (mm) from plane for Add (default 0).")] double planeOffsetMm = 0.0,
        [Description("Live section name or 1-based index (required for Delete).")] string? nameOrIndex = null,
        CancellationToken ct = default)
    {
        PlaneReference? parsedPlane = string.IsNullOrWhiteSpace(plane) ? null : PlaneReference.Parse(plane);
        var req = new LiveSectionRequest(
            EnumParser.ParseStrict<LiveSectionAction>(action, nameof(action)),
            parsedPlane,
            planeOffsetMm,
            nameOrIndex);
        var res = await cad.ManageLiveSectionAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }
}
