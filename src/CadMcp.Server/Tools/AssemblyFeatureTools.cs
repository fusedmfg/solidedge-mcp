using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization;
using CadMcp.Core.Abstractions;
using CadMcp.Core.Models;
using ModelContextProtocol.Server;

namespace CadMcp.Server.Tools;

[McpServerToolType]
public sealed class AssemblyFeatureTools(ICadBackend cad)
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) }
    };

    [McpServerTool(Name = "cad_add_assembly_extruded_cutout"), Description("Create an assembly-level extruded cutout (AssemblyFeaturesExtrudedCutouts) scoped to one or more occurrences. Cuts assembly representation only without modifying underlying .par files.")]
    public async Task<string> AddAssemblyExtrudedCutoutAsync(
        [Description("Standard assembly plane: " + ToolDescriptions.BuiltInPlanes)] string plane = "TopXY",
        [Description("Plane offset in mm (default 0).")] double planeOffsetMm = 0.0,
        [Description("Profile shape: Circle (default), Rectangle, or Polygon.")] string shape = "Circle",
        [Description("Profile center X in mm (for Circle/Rectangle, default 0).")] double centerXMm = 0.0,
        [Description("Profile center Y in mm (for Circle/Rectangle, default 0).")] double centerYMm = 0.0,
        [Description("Circle diameter in mm (required when shape=Circle).")] double? diameterMm = null,
        [Description("Rectangle width in mm (required when shape=Rectangle).")] double? widthMm = null,
        [Description("Rectangle height in mm (required when shape=Rectangle).")] double? heightMm = null,
        [Description("JSON array of 2D polygon vertices in mm: [{\"x\":0,\"y\":0}, ...] (required when shape=Polygon, >= 3 points).")] string? polygonPointsJson = null,
        [Description("Extent type: Finite (default) or ThroughAll.")] string extentType = "Finite",
        [Description("Cutout depth in mm (required and > 0 when extentType=Finite).")] double depthMm = 0.0,
        [Description("Extrude direction: Positive (default), Negative, or Symmetric.")] string direction = "Positive",
        [Description("Optional JSON array of scoped occurrence names (omit, null, or [] to target all active occurrences).")] string? scopeOccurrencesJson = null,
        CancellationToken ct = default)
    {
        var poly = DeserializeOptional<List<Point2D>>(polygonPointsJson, nameof(polygonPointsJson));
        var scope = DeserializeOptional<List<string>>(scopeOccurrencesJson, nameof(scopeOccurrencesJson));
        var req = new AssemblyExtrudedCutoutRequest(
            EnumParser.ParseStrict<StandardPlane>(plane, nameof(plane)),
            planeOffsetMm,
            EnumParser.ParseStrict<AssemblyProfileShape>(shape, nameof(shape)),
            centerXMm, centerYMm, diameterMm, widthMm, heightMm, poly,
            EnumParser.ParseStrict<AssemblyCutoutExtentType>(extentType, nameof(extentType)),
            depthMm,
            EnumParser.ParseStrict<ExtrudeDirection>(direction, nameof(direction)),
            scope);
        var res = await cad.AddAssemblyExtrudedCutoutAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_add_assembly_hole"), Description("Create an assembly-level hole feature (AssemblyFeaturesHoles) supporting Regular, Counterbore, and Tapped holes across one or more center points and scoped occurrences. (Note: Solid Edge 2026 AssemblyFeaturesHoles ignores HoleData.CounterboreDepth and uses 12.7 mm, and fails on Countersink; use cad_add_assembly_extruded_cutout for custom CB depths or cad_add_assembly_revolved_cutout for countersinks.)")]
    public async Task<string> AddAssemblyHoleAsync(
        [Description("Hole diameter in mm (or nominal major diameter for Tapped).")] double diameterMm,
        [Description("Standard assembly plane: " + ToolDescriptions.BuiltInPlanes)] string plane = "TopXY",
        [Description("Plane offset in mm (default 0).")] double planeOffsetMm = 0.0,
        [Description("Single hole center X in mm (used when holeCentersJson is omitted).")] double centerXMm = 0.0,
        [Description("Single hole center Y in mm (used when holeCentersJson is omitted).")] double centerYMm = 0.0,
        [Description("Optional JSON array of hole center points in mm: [{\"x\":0,\"y\":0}, ...] (omit, null, or [] to use centerXMm/centerYMm).")] string? holeCentersJson = null,
        [Description("Hole type: Regular (default), Counterbore, or Tapped.")] string holeType = "Regular",
        [Description("Finite hole depth in mm (default 10; ignored when throughAll=true).")] double depthMm = 10.0,
        [Description("Drill through all scoped occurrences (default true).")] bool throughAll = true,
        [Description("Hole direction: Positive (default) or Negative (Symmetric is not supported by Solid Edge holes).")] string direction = "Positive",
        [Description("Counterbore diameter in mm (required when holeType=Counterbore).")] double? counterboreDiameterMm = null,
        [Description("Counterbore depth in mm (required when holeType=Counterbore).")] double? counterboreDepthMm = null,
        [Description("Thread designation (e.g. 'M6x1.0', 'M8') required when holeType=Tapped.")] string? threadDesignation = null,
        [Description("Optional JSON array of scoped occurrence names (omit, null, or [] to target all active occurrences).")] string? scopeOccurrencesJson = null,
        CancellationToken ct = default)
    {
        var centers = DeserializeOptional<List<Point2D>>(holeCentersJson, nameof(holeCentersJson));
        var scope = DeserializeOptional<List<string>>(scopeOccurrencesJson, nameof(scopeOccurrencesJson));
        var req = new AssemblyHoleRequest(
            diameterMm,
            EnumParser.ParseStrict<StandardPlane>(plane, nameof(plane)),
            planeOffsetMm, centerXMm, centerYMm, centers,
            EnumParser.ParseStrict<AssemblyHoleType>(holeType, nameof(holeType)),
            depthMm, throughAll,
            EnumParser.ParseStrict<ExtrudeDirection>(direction, nameof(direction)),
            counterboreDiameterMm, counterboreDepthMm,
            threadDesignation, scope);
        var res = await cad.AddAssemblyHoleAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_add_assembly_revolved_cutout"), Description("Create an assembly-level revolved cutout (AssemblyFeaturesRevolvedCutouts) by revolving a closed 2D polygon around an in-plane axis across scoped occurrences.")]
    public async Task<string> AddAssemblyRevolvedCutoutAsync(
        [Description("JSON array of 2D polygon vertices in mm (>= 3 points): [{\"x\":10,\"y\":10}, ...].")] string polygonPointsJson,
        [Description("Revolution axis start X in mm.")] double axisStartXMm,
        [Description("Revolution axis start Y in mm.")] double axisStartYMm,
        [Description("Revolution axis end X in mm.")] double axisEndXMm,
        [Description("Revolution axis end Y in mm.")] double axisEndYMm,
        [Description("Standard assembly plane: " + ToolDescriptions.BuiltInPlanes)] string plane = "FrontXZ",
        [Description("Plane offset in mm (default 0).")] double planeOffsetMm = 0.0,
        [Description("Revolution angle in degrees (0, 360], default 360).")] double angleDeg = 360.0,
        [Description("Revolve direction: Positive (default), Negative, or Symmetric.")] string direction = "Positive",
        [Description("Optional JSON array of scoped occurrence names (omit, null, or [] to target all active occurrences).")] string? scopeOccurrencesJson = null,
        CancellationToken ct = default)
    {
        var poly = DeserializeRequired<List<Point2D>>(polygonPointsJson, nameof(polygonPointsJson));
        var scope = DeserializeOptional<List<string>>(scopeOccurrencesJson, nameof(scopeOccurrencesJson));
        var req = new AssemblyRevolvedCutoutRequest(
            poly,
            new Point2D(axisStartXMm, axisStartYMm),
            new Point2D(axisEndXMm, axisEndYMm),
            EnumParser.ParseStrict<StandardPlane>(plane, nameof(plane)),
            planeOffsetMm, angleDeg,
            EnumParser.ParseStrict<ExtrudeDirection>(direction, nameof(direction)),
            scope);
        var res = await cad.AddAssemblyRevolvedCutoutAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_add_assembly_extruded_protrusion"), Description("Create an assembly-level extruded protrusion (AssemblyFeatures.ExtrudedProtrusions) that generates a new generic AssemblyBody inside the active .asm document.")]
    public async Task<string> AddAssemblyExtrudedProtrusionAsync(
        [Description("Extrusion depth in mm (> 0).")] double depthMm,
        [Description("Standard assembly plane: " + ToolDescriptions.BuiltInPlanes)] string plane = "TopXY",
        [Description("Plane offset in mm (default 0).")] double planeOffsetMm = 0.0,
        [Description("Profile shape: Circle (default), Rectangle, or Polygon.")] string shape = "Circle",
        [Description("Profile center X in mm (for Circle/Rectangle, default 0).")] double centerXMm = 0.0,
        [Description("Profile center Y in mm (for Circle/Rectangle, default 0).")] double centerYMm = 0.0,
        [Description("Circle diameter in mm (required when shape=Circle).")] double? diameterMm = null,
        [Description("Rectangle width in mm (required when shape=Rectangle).")] double? widthMm = null,
        [Description("Rectangle height in mm (required when shape=Rectangle).")] double? heightMm = null,
        [Description("JSON array of 2D polygon vertices in mm (>= 3 points, required when shape=Polygon).")] string? polygonPointsJson = null,
        [Description("Extrude direction: Positive (default), Negative, or Symmetric.")] string direction = "Positive",
        CancellationToken ct = default)
    {
        var poly = DeserializeOptional<List<Point2D>>(polygonPointsJson, nameof(polygonPointsJson));
        var req = new AssemblyExtrudedProtrusionRequest(
            depthMm,
            EnumParser.ParseStrict<StandardPlane>(plane, nameof(plane)),
            planeOffsetMm,
            EnumParser.ParseStrict<AssemblyProfileShape>(shape, nameof(shape)),
            centerXMm, centerYMm, diameterMm, widthMm, heightMm, poly,
            EnumParser.ParseStrict<ExtrudeDirection>(direction, nameof(direction)));
        var res = await cad.AddAssemblyExtrudedProtrusionAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_add_assembly_revolved_protrusion"), Description("Create an assembly-level revolved protrusion (AssemblyFeatures.RevolvedProtrusions) that generates a new generic AssemblyBody inside the active .asm document.")]
    public async Task<string> AddAssemblyRevolvedProtrusionAsync(
        [Description("JSON array of 2D polygon vertices in mm (>= 3 points): [{\"x\":10,\"y\":0}, ...].")] string polygonPointsJson,
        [Description("Revolution axis start X in mm.")] double axisStartXMm,
        [Description("Revolution axis start Y in mm.")] double axisStartYMm,
        [Description("Revolution axis end X in mm.")] double axisEndXMm,
        [Description("Revolution axis end Y in mm.")] double axisEndYMm,
        [Description("Standard assembly plane: " + ToolDescriptions.BuiltInPlanes)] string plane = "FrontXZ",
        [Description("Plane offset in mm (default 0).")] double planeOffsetMm = 0.0,
        [Description("Revolution angle in degrees (0, 360], default 360).")] double angleDeg = 360.0,
        [Description("Revolve direction: Positive (default), Negative, or Symmetric.")] string direction = "Positive",
        CancellationToken ct = default)
    {
        var poly = DeserializeRequired<List<Point2D>>(polygonPointsJson, nameof(polygonPointsJson));
        var req = new AssemblyRevolvedProtrusionRequest(
            poly,
            new Point2D(axisStartXMm, axisStartYMm),
            new Point2D(axisEndXMm, axisEndYMm),
            EnumParser.ParseStrict<StandardPlane>(plane, nameof(plane)),
            planeOffsetMm, angleDeg,
            EnumParser.ParseStrict<ExtrudeDirection>(direction, nameof(direction)));
        var res = await cad.AddAssemblyRevolvedProtrusionAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_pattern_assembly_feature"), Description("Create a Rectangular or Circular pattern of one or more assembly features (AssemblyFeaturesPatterns, always using Smart pattern mode and FixedOffset circular spacing).")]
    public async Task<string> PatternAssemblyFeatureAsync(
        [Description("JSON array of assembly feature names from cad_list_assembly_features.")] string featureNamesJson,
        [Description("Pattern mode: Rectangular (default) or Circular.")] string mode = "Rectangular",
        [Description("Standard assembly plane: " + ToolDescriptions.BuiltInPlanes)] string plane = "TopXY",
        [Description("Plane offset in mm (default 0).")] double planeOffsetMm = 0.0,
        [Description("Rectangular count along X (default 2).")] int countX = 2,
        [Description("Rectangular count along Y (default 1).")] int countY = 1,
        [Description("Rectangular spacing along X in mm (default 20).")] double spacingXMm = 20.0,
        [Description("Rectangular spacing along Y in mm (default 20).")] double spacingYMm = 20.0,
        [Description("Circular pattern total instance count (>= 2, default 4).")] int circularCount = 4,
        [Description("Circular pattern center X in mm (default 0).")] double centerXMm = 0.0,
        [Description("Circular pattern center Y in mm (default 0).")] double centerYMm = 0.0,
        [Description("Circular pattern radius in mm (> 0, default 20).")] double radiusMm = 20.0,
        [Description("Circular pattern start angle in degrees (default 0).")] double startAngleDeg = 0.0,
        [Description("Circular pattern total sweep angle in degrees (0, 360], default 360).")] double totalAngleDeg = 360.0,
        CancellationToken ct = default)
    {
        var names = DeserializeRequired<List<string>>(featureNamesJson, nameof(featureNamesJson));
        var req = new AssemblyFeaturePatternRequest(
            names,
            EnumParser.ParseStrict<AssemblyFeaturePatternMode>(mode, nameof(mode)),
            EnumParser.ParseStrict<StandardPlane>(plane, nameof(plane)),
            planeOffsetMm, countX, countY, spacingXMm, spacingYMm,
            circularCount, centerXMm, centerYMm, radiusMm, startAngleDeg, totalAngleDeg);
        var res = await cad.PatternAssemblyFeatureAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_mirror_assembly_feature"), Description("Mirror one or more assembly features (AssemblyFeaturesMirrors) across a standard assembly reference plane (with optional offset).")]
    public async Task<string> MirrorAssemblyFeatureAsync(
        [Description("JSON array of assembly feature names from cad_list_assembly_features.")] string featureNamesJson,
        [Description("Mirror plane: " + ToolDescriptions.BuiltInPlanes)] string mirrorPlane = "RightYZ",
        [Description("Offset of mirror plane in mm (default 0).")] double planeOffsetMm = 0.0,
        CancellationToken ct = default)
    {
        var names = DeserializeRequired<List<string>>(featureNamesJson, nameof(featureNamesJson));
        var req = new AssemblyFeatureMirrorRequest(
            names,
            EnumParser.ParseStrict<StandardPlane>(mirrorPlane, nameof(mirrorPlane)),
            planeOffsetMm);
        var res = await cad.MirrorAssemblyFeatureAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_list_assembly_features"), Description("List all assembly-level features across AssemblyFeatures and (read-only) AssemblyDrivenPartFeatures collections, including status, suppression, scope part count, and AssemblyBody name.")]
    public async Task<string> ListAssemblyFeaturesAsync(CancellationToken ct = default)
    {
        var res = await cad.ListAssemblyFeaturesAsync(ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_manage_assembly_feature"), Description("Suppress, Unsuppress, Delete an assembly feature by name, or Recompute all assembly features (AssemblyFeatures.Recompute).")]
    public async Task<string> ManageAssemblyFeatureAsync(
        [Description("Action: Suppress, Unsuppress, Delete, or Recompute.")] string action,
        [Description("Assembly feature name from cad_list_assembly_features (required for Suppress, Unsuppress, Delete).")] string? featureName = null,
        CancellationToken ct = default)
    {
        var req = new ManageAssemblyFeatureRequest(
            EnumParser.ParseStrict<AssemblyFeatureAction>(action, nameof(action)),
            featureName);
        var res = await cad.ManageAssemblyFeatureAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_manage_assembly_body"), Description("List, toggle visibility, or mirror AssemblyBodies (AssemblyDocument.AssemblyBodies) created by assembly-level protrusions, weld beads, or harnesses.")]
    public async Task<string> ManageAssemblyBodyAsync(
        [Description("Action: List (default), SetVisible, or Mirror.")] string action = "List",
        [Description("AssemblyBody name or 1-based index (required for SetVisible and Mirror).")] string? nameOrIndex = null,
        [Description("Visibility flag (required for SetVisible).")] bool? visible = null,
        [Description("Mirror plane (required for Mirror): " + ToolDescriptions.BuiltInPlanes)] string? mirrorPlane = null,
        [Description("Offset of mirror plane in mm (for Mirror, default 0).")] double mirrorPlaneOffsetMm = 0.0,
        CancellationToken ct = default)
    {
        StandardPlane? parsedMirrorPlane = string.IsNullOrWhiteSpace(mirrorPlane)
            ? null
            : EnumParser.ParseStrict<StandardPlane>(mirrorPlane, nameof(mirrorPlane));
        var req = new ManageAssemblyBodyRequest(
            EnumParser.ParseStrict<AssemblyBodyAction>(action, nameof(action)),
            nameOrIndex, visible, parsedMirrorPlane, mirrorPlaneOffsetMm);
        var res = await cad.ManageAssemblyBodyAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    private static T DeserializeRequired<T>(string? json, string paramName) where T : class
    {
        if (string.IsNullOrWhiteSpace(json) || string.Equals(json.Trim(), "null", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException($"{paramName} is required and cannot be blank or null.", paramName);
        return JsonSerializer.Deserialize<T>(json.Trim(), JsonOpts)
            ?? throw new ArgumentException($"Invalid {paramName}.", paramName);
    }

    private static T? DeserializeOptional<T>(string? json, string paramName) where T : class
    {
        if (string.IsNullOrWhiteSpace(json) || string.Equals(json.Trim(), "null", StringComparison.OrdinalIgnoreCase))
            return null;
        return JsonSerializer.Deserialize<T>(json.Trim(), JsonOpts)
            ?? throw new ArgumentException($"Invalid {paramName}.", paramName);
    }
}
