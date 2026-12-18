using System.ComponentModel;
using System.Text.Json;
using CadMcp.Core.Abstractions;
using CadMcp.Core.Models;
using ModelContextProtocol.Server;

namespace CadMcp.Server.Tools;

[McpServerToolType]
public sealed class SynchronousTools(ICadBackend cad)
{
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };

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
}
