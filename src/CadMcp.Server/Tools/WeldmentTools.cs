using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization;
using CadMcp.Core.Abstractions;
using CadMcp.Core.Models;
using ModelContextProtocol.Server;

namespace CadMcp.Server.Tools;

[McpServerToolType]
public sealed class WeldmentTools(ICadBackend cad)
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) }
    };

    [McpServerTool(Name = "cad_configure_weldment"), Description("Configure weldment settings on the active Assembly (.asm): enable/disable WeldmentAssembly mode, set weld bead material and density (kg/m³), and report current weld and weld-bead body counts.")]
    public async Task<string> ConfigureWeldmentAsync(
        [Description("Optional: enable (true) or disable (false) WeldmentAssembly mode on the active .asm document.")] bool? enabled = null,
        [Description("Optional weld bead material name (WeldmentAssemblyBeadMaterial).")] string? beadMaterial = null,
        [Description("Optional weld bead density in kg/m³ (> 0, WeldmentAssemblyBeadDensity).")] double? beadDensityKgPerM3 = null,
        CancellationToken ct = default)
    {
        var req = new ConfigureWeldmentRequest(enabled, beadMaterial, beadDensityKgPerM3);
        var res = await cad.ConfigureWeldmentAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_add_fillet_weld"), Description("Add a fillet weld on an ordered Part (.par, creating a new weld bead Model) or an Assembly (.asm, auto-enabling WeldmentAssembly and creating a WeldBead AssemblyBody). For assemblies, each face target must include occurrenceName.")]
    public async Task<string> AddFilletWeldAsync(
        [Description("JSON array of base face targets: [{\"faceIndex\":1}] on .par or [{\"faceIndex\":1,\"occurrenceName\":\"PlateA:1\"}] on .asm.")] string baseFacesJson,
        [Description("JSON array of target face targets: [{\"faceIndex\":2}] on .par or [{\"faceIndex\":2,\"occurrenceName\":\"PlateB:1\"}] on .asm.")] string targetFacesJson,
        [Description("Base leg thickness / setback in mm (> 0).")] double baseThicknessMm,
        [Description("Optional target leg thickness in mm (required when setbackType=UnequalSetback; must match baseThicknessMm if provided for EqualSetback).")] double? targetThicknessMm = null,
        [Description("Setback type: EqualSetback (default), UnequalSetback, or Thickness.")] string setbackType = "EqualSetback",
        [Description("Optional JSON LabelWeldSpec object (e.g. {\"topType\":\"Fillet\",\"topNote1\":\"5\",\"tail\":\"Open\",\"tailNote\":\"GMAW\",\"crossSectionAreaSqMm\":12.5}).")] string? labelWeldJson = null,
        [Description("Optional body name or 1-based index on Part (.par); omitted/null uses the active primary body. Must be omitted on Assembly (.asm).")] string? bodyNameOrIndex = null,
        CancellationToken ct = default)
    {
        var baseFaces = DeserializeRequired<List<WeldFaceTarget>>(baseFacesJson, nameof(baseFacesJson));
        var targetFaces = DeserializeRequired<List<WeldFaceTarget>>(targetFacesJson, nameof(targetFacesJson));
        var labelWeld = DeserializeOptional<LabelWeldSpec>(labelWeldJson, nameof(labelWeldJson));
        var req = new FilletWeldRequest(
            baseFaces,
            targetFaces,
            baseThicknessMm,
            targetThicknessMm,
            EnumParser.ParseStrict<FilletWeldSetbackType>(setbackType, nameof(setbackType)),
            labelWeld,
            bodyNameOrIndex);
        var res = await cad.AddFilletWeldAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_add_groove_weld"), Description("Add a groove weld on an ordered Part (.par, creating a new weld bead Model) between two facing joint faces bounded by their top and bottom edges. (Note: Solid Edge 2026 COM does not expose Add on AssemblyFeatures.GrooveWelds.)")]
    public async Task<string> AddGrooveWeldAsync(
        [Description("1-based base wall face index.")] int baseFaceIndex,
        [Description("1-based target wall face index.")] int targetFaceIndex,
        [Description("1-based base wall top edge index.")] int baseTopEdgeIndex,
        [Description("1-based base wall bottom edge index.")] int baseBottomEdgeIndex,
        [Description("1-based target wall top edge index.")] int targetTopEdgeIndex,
        [Description("1-based target wall bottom edge index.")] int targetBottomEdgeIndex,
        [Description("Top cap method: Project (default), Surface, or SameAsTop.")] string topCap = "Project",
        [Description("Bottom cap method: Project (default), Surface, or SameAsTop.")] string bottomCap = "Project",
        [Description("Start cap method: Project (default), Surface, or SameAsTop.")] string startCap = "Project",
        [Description("End cap method: Project (default), Surface, or SameAsTop.")] string endCap = "Project",
        [Description("Start offset in mm (>= 0, default 0).")] double startOffsetMm = 0.0,
        [Description("End offset in mm (>= 0, default 0).")] double endOffsetMm = 0.0,
        [Description("Optional JSON LabelWeldSpec object (e.g. {\"topType\":\"Square\",\"topNote1\":\"4\"}).")] string? labelWeldJson = null,
        [Description("Optional body name or 1-based index on Part (.par); omitted/null uses the active primary body.")] string? bodyNameOrIndex = null,
        CancellationToken ct = default)
    {
        var labelWeld = DeserializeOptional<LabelWeldSpec>(labelWeldJson, nameof(labelWeldJson));
        var req = new GrooveWeldRequest(
            baseFaceIndex,
            targetFaceIndex,
            baseTopEdgeIndex,
            baseBottomEdgeIndex,
            targetTopEdgeIndex,
            targetBottomEdgeIndex,
            EnumParser.ParseStrict<GrooveWeldCapMethod>(topCap, nameof(topCap)),
            EnumParser.ParseStrict<GrooveWeldCapMethod>(bottomCap, nameof(bottomCap)),
            EnumParser.ParseStrict<GrooveWeldCapMethod>(startCap, nameof(startCap)),
            EnumParser.ParseStrict<GrooveWeldCapMethod>(endCap, nameof(endCap)),
            startOffsetMm,
            endOffsetMm,
            labelWeld,
            bodyNameOrIndex);
        var res = await cad.AddGrooveWeldAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_add_stitch_weld"), Description("Apply a stitch/intermittent weld cut onto an existing Part (.par) weld bead Model created by cad_add_fillet_weld or cad_add_groove_weld (e.g. beadBodyNameOrIndex='2'). (Note: AssemblyFeatures.StitchWelds.Add is not supported in Solid Edge 2026 COM.)")]
    public async Task<string> AddStitchWeldAsync(
        [Description("Weld bead Model name or 1-based index (must be a weld bead model >= 2 created by a part fillet or groove weld).")] string beadBodyNameOrIndex,
        [Description("Individual stitch bead length in mm (> 0 for StitchOnly or StitchPlusOffsets).")] double beadLengthMm = 0.0,
        [Description("Gap length between stitches in mm (> 0 for StitchOnly or StitchPlusOffsets).")] double gapLengthMm = 0.0,
        [Description("Stitch mode: StitchOnly (default), StitchPlusOffsets, or OffsetsOnly.")] string mode = "StitchOnly",
        [Description("Annotation format: LengthPitch (default), NxL, or NxL_E.")] string annotationFormat = "LengthPitch",
        [Description("Start offset in mm (>= 0; must be 0 when mode=StitchOnly).")] double startOffsetMm = 0.0,
        [Description("End offset in mm (>= 0; must be 0 when mode=StitchOnly).")] double endOffsetMm = 0.0,
        [Description("Optional JSON array of 1-based edge indices on the weld bead body (omit to auto-select the longest root edge with a start vertex).")] string? edgeIndicesJson = null,
        [Description("Flip stitch direction along the edge (default false = IgLeft).")] bool flipDirection = false,
        [Description("Optional weld style name (default empty string).")] string styleName = "",
        CancellationToken ct = default)
    {
        var edgeIndices = DeserializeOptional<List<int>>(edgeIndicesJson, nameof(edgeIndicesJson));
        var req = new StitchWeldRequest(
            beadBodyNameOrIndex,
            beadLengthMm,
            gapLengthMm,
            EnumParser.ParseStrict<StitchWeldMode>(mode, nameof(mode)),
            EnumParser.ParseStrict<StitchWeldFormat>(annotationFormat, nameof(annotationFormat)),
            startOffsetMm,
            endOffsetMm,
            edgeIndices,
            flipDirection,
            styleName ?? string.Empty);
        var res = await cad.AddStitchWeldAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_add_label_weld"), Description("Add a label weld annotation on one or more edges of an ordered Part (.par) or Assembly (.asm, auto-enabling WeldmentAssembly). For assemblies, each edge target must include occurrenceName.")]
    public async Task<string> AddLabelWeldAsync(
        [Description("JSON array of edge targets: [{\"edgeIndex\":1}] on .par or [{\"edgeIndex\":1,\"occurrenceName\":\"PlateA:1\"}] on .asm.")] string edgesJson,
        [Description("Optional JSON LabelWeldSpec object (e.g. {\"topType\":\"Fillet\",\"topNote1\":\"6\",\"tail\":\"Closed\",\"tailNote\":\"FCAW\",\"weldAllAround\":true,\"crossSectionAreaSqMm\":18}).")] string? labelWeldJson = null,
        [Description("Optional body name or 1-based index on Part (.par); omitted/null uses the active primary body. Must be omitted on Assembly (.asm).")] string? bodyNameOrIndex = null,
        CancellationToken ct = default)
    {
        var edges = DeserializeRequired<List<WeldEdgeTarget>>(edgesJson, nameof(edgesJson));
        var labelWeld = DeserializeOptional<LabelWeldSpec>(labelWeldJson, nameof(labelWeldJson));
        var req = new LabelWeldRequest(edges, labelWeld, bodyNameOrIndex);
        var res = await cad.AddLabelWeldAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_list_welds"), Description("List all fillet, groove, stitch, and label weld features in the active Part (.par, reading mirrored document-wide weld collections from Model[1]) or Assembly (.asm), including status, suppression, and label weld metadata (plus AssemblyBody visibility, name, and bead volume on assemblies).")]
    public async Task<string> ListWeldsAsync(CancellationToken ct = default)
    {
        var res = await cad.ListWeldsAsync(ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_manage_weld"), Description("Suppress, Unsuppress, Delete, Show, Hide, or Recompute a weld feature by name (omit weldName with Recompute on an Assembly to recompute all assembly features). Show/Hide toggles AssemblyBody.Visible on Assembly (.asm) welds that own a weld bead body; Recompute applies to Assembly (.asm) welds only.")]
    public async Task<string> ManageWeldAsync(
        [Description("Action: Suppress, Unsuppress, Delete, Recompute, Show, or Hide.")] string action,
        [Description("Weld feature name from cad_list_welds (required for all actions except assembly-wide Recompute).")] string? weldName = null,
        CancellationToken ct = default)
    {
        var req = new ManageWeldRequest(
            EnumParser.ParseStrict<WeldManageAction>(action, nameof(action)),
            weldName);
        var res = await cad.ManageWeldAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    private static T DeserializeRequired<T>(string? json, string paramName) where T : class
    {
        if (string.IsNullOrWhiteSpace(json))
            throw new ArgumentException($"{paramName} is required and cannot be empty.", paramName);
        var parsed = JsonSerializer.Deserialize<T>(json, JsonOpts);
        return parsed ?? throw new ArgumentException($"{paramName} cannot deserialize to null.", paramName);
    }

    private static T? DeserializeOptional<T>(string? json, string paramName) where T : class
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;
        return JsonSerializer.Deserialize<T>(json, JsonOpts);
    }
}
