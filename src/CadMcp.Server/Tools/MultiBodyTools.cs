using System.ComponentModel;
using System.Text.Json;
using CadMcp.Core.Abstractions;
using CadMcp.Core.Models;
using ModelContextProtocol.Server;

namespace CadMcp.Server.Tools;

[McpServerToolType]
public sealed class MultiBodyTools(ICadBackend cad)
{
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };

    [McpServerTool(Name = "cad_list_bodies"), Description("List all solid design bodies in the active part document with 1-based index, name, active status, validity, and volume (mm³).")]
    public async Task<string> ListBodiesAsync(CancellationToken ct = default)
    {
        var bodies = await cad.ListBodiesAsync(ct);
        return JsonSerializer.Serialize(bodies, JsonOpts);
    }

    [McpServerTool(Name = "cad_add_body"), Description("Prepare a new multi-body design body in the active part so the next base extrusion (box, cylinder, polygon, slot, spline) creates a separate solid body.")]
    public async Task<string> AddBodyAsync(
        [Description("Name for the new design body (e.g. 'ToolBody', 'Housing').")] string name,
        CancellationToken ct = default)
    {
        var res = await cad.AddBodyAsync(name, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_activate_body"), Description("Activate an existing design body by name or 1-based index so subsequent features operate on it.")]
    public async Task<string> ActivateBodyAsync(
        [Description("Body name (e.g. 'ToolBody') or 1-based index (e.g. '1').")] string bodyNameOrIndex,
        CancellationToken ct = default)
    {
        var res = await cad.ActivateBodyAsync(bodyNameOrIndex, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_boolean_bodies"), Description("Perform a multi-body Boolean operation (Unite, Subtract, or Intersect) on a target body using one or more tool bodies.")]
    public async Task<string> BooleanBodiesAsync(
        [Description("Target body name or 1-based index.")] string targetBody,
        [Description("JSON array of tool body names or 1-based indices, e.g. [\"ToolBody\"] or [\"2\"].")] string toolBodiesJson,
        [Description("Boolean operation: Unite, Subtract, or Intersect.")] string operation,
        CancellationToken ct = default)
    {
        var tools = JsonSerializer.Deserialize<List<string>>(toolBodiesJson, JsonOpts)
            ?? throw new ArgumentException("Invalid toolBodiesJson.", nameof(toolBodiesJson));
        var op = EnumParser.ParseStrict<BooleanOperation>(operation, nameof(operation));
        var res = await cad.BooleanBodiesAsync(targetBody, tools, op, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_scale_body"), Description("Scale a solid design body uniformly or non-uniformly along X, Y, and Z axes.")]
    public async Task<string> ScaleBodyAsync(
        [Description("Target body name or 1-based index (e.g. '1').")] string bodyNameOrIndex,
        [Description("X-axis scale factor (must be > 0).")] double scaleX,
        [Description("Y-axis scale factor (must be > 0).")] double scaleY,
        [Description("Z-axis scale factor (must be > 0).")] double scaleZ,
        CancellationToken ct = default)
    {
        var res = await cad.ScaleBodyAsync(bodyNameOrIndex, scaleX, scaleY, scaleZ, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_split_body"), Description("Split a solid design body into multiple separate design bodies using a reference or datum plane.")]
    public async Task<string> SplitBodyAsync(
        [Description("Target body name or 1-based index (e.g. '1').")] string bodyNameOrIndex,
        [Description("Splitting plane: " + ToolDescriptions.BuiltInPlanes + ", or Datum:<name-or-index>.")] string splitPlane = "TopXY",
        [Description("Optional offset from the splitting plane (mm).")] double planeOffsetMm = 0,
        CancellationToken ct = default)
    {
        var res = await cad.SplitBodyAsync(bodyNameOrIndex, PlaneReference.Parse(splitPlane), planeOffsetMm, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }
}
