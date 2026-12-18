using System.ComponentModel;
using System.Text.Json;
using CadMcp.Core.Abstractions;
using CadMcp.Core.Models;
using ModelContextProtocol.Server;

namespace CadMcp.Server.Tools;

[McpServerToolType]
public sealed class AssemblyTools(ICadBackend cad)
{
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };

    [McpServerTool(Name = "cad_check_interference"), Description("Run Solid Edge 3D interference analysis on the active assembly (.asm) across all occurrences or between specified occurrence sets.")]
    public async Task<string> CheckInterferenceAsync(
        [Description("Optional JSON array of occurrence names for Set 1 (omit or null to check all occurrences).")] string? set1OccurrencesJson = null,
        [Description("Optional JSON array of occurrence names for Set 2 (required only when comparisonMode is Set1VsSet2).")] string? set2OccurrencesJson = null,
        [Description("Comparison mode: Set1VsAllOther (default), Set1VsVisible, Set1VsItself, or Set1VsSet2.")] string comparisonMode = "Set1VsAllOther",
        CancellationToken ct = default)
    {
        IReadOnlyList<string>? set1 = string.IsNullOrWhiteSpace(set1OccurrencesJson)
            ? null
            : JsonSerializer.Deserialize<List<string>>(set1OccurrencesJson, JsonOpts)
                ?? throw new ArgumentException("Invalid set1OccurrencesJson.", nameof(set1OccurrencesJson));
        IReadOnlyList<string>? set2 = string.IsNullOrWhiteSpace(set2OccurrencesJson)
            ? null
            : JsonSerializer.Deserialize<List<string>>(set2OccurrencesJson, JsonOpts)
                ?? throw new ArgumentException("Invalid set2OccurrencesJson.", nameof(set2OccurrencesJson));

        var mode = EnumParser.ParseStrict<InterferenceComparisonMode>(comparisonMode, nameof(comparisonMode));
        var res = await cad.CheckInterferenceAsync(set1, set2, mode, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_get_occurrence_transform"), Description("Get the 3D position (mm), Euler rotation angles (deg), visibility, and BOM inclusion state of an assembly occurrence.")]
    public async Task<string> GetOccurrenceTransformAsync(
        [Description("Occurrence name from cad_list_occurrences.")] string occurrenceName,
        CancellationToken ct = default)
    {
        var res = await cad.GetOccurrenceTransformAsync(occurrenceName, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_set_occurrence_transform"), Description("Set the 3D position (mm) and Euler rotation angles (deg) of an assembly occurrence.")]
    public async Task<string> SetOccurrenceTransformAsync(
        [Description("Occurrence name from cad_list_occurrences.")] string occurrenceName,
        [Description("Origin X coordinate (mm).")] double xMm,
        [Description("Origin Y coordinate (mm).")] double yMm,
        [Description("Origin Z coordinate (mm).")] double zMm,
        [Description("Rotation about X axis (degrees).")] double rotXDeg = 0,
        [Description("Rotation about Y axis (degrees).")] double rotYDeg = 0,
        [Description("Rotation about Z axis (degrees).")] double rotZDeg = 0,
        CancellationToken ct = default)
    {
        var res = await cad.SetOccurrenceTransformAsync(occurrenceName, xMm, yMm, zMm, rotXDeg, rotYDeg, rotZDeg, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_update_occurrence"), Description("Update an assembly occurrence's visibility, BOM inclusion flag, or delete it from the assembly.")]
    public async Task<string> UpdateOccurrenceAsync(
        [Description("Occurrence name from cad_list_occurrences.")] string occurrenceName,
        [Description("Optional visibility toggle (true/false).")] bool? visible = null,
        [Description("Optional BOM inclusion toggle (true/false).")] bool? includeInBom = null,
        [Description("Set true to delete the occurrence from the assembly.")] bool delete = false,
        CancellationToken ct = default)
    {
        var res = await cad.UpdateOccurrenceAsync(occurrenceName, visible, includeInBom, delete, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_extract_assembly_bom"), Description("Extract a structured Bill of Materials (BOM) from the active assembly (.asm) with aggregated quantities, file paths, and document metadata.")]
    public async Task<string> ExtractAssemblyBomAsync(
        [Description("Recursively traverse sub-assemblies (default true).")] bool recursive = true,
        [Description("Include occurrences marked IncludeInBom=false (default false).")] bool includeExcluded = false,
        CancellationToken ct = default)
    {
        var res = await cad.ExtractAssemblyBomAsync(recursive, includeExcluded, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_add_axial_mate"), Description("Add a coaxial/concentric cylindrical-face assembly mate (Relations3d.AddAxial) between two occurrences. Pass faceIndex=0 to auto-detect the first cylindrical face.")]
    public async Task<string> AddAxialMateAsync(
        [Description("First (stationary/reference) occurrence name.")] string occurrence1Name,
        [Description("Second (moving) occurrence name.")] string occurrence2Name,
        [Description("1-based cylindrical/conical face index on occurrence 1 (0 = auto-detect first cylindrical face).")] int face1Index = 0,
        [Description("1-based cylindrical/conical face index on occurrence 2 (0 = auto-detect first cylindrical face).")] int face2Index = 0,
        [Description("Flip axial normal alignment (default false).")] bool flipAlignment = false,
        [Description("Automatically remove GroundRelation3d from occurrence 2 before mating so it snaps coaxially (default true).")] bool ungroundSecond = true,
        CancellationToken ct = default)
    {
        var req = new AxialMateRequest(occurrence1Name, occurrence2Name, face1Index, face2Index, flipAlignment, ungroundSecond);
        var res = await cad.AddAxialMateAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_pattern_occurrence"), Description("Create a Linear (grid) or Circular (bolt-circle) pattern of an assembly occurrence.")]
    public async Task<string> PatternOccurrenceAsync(
        [Description("Source occurrence name to pattern.")] string sourceOccurrenceName,
        [Description("Pattern mode: Linear or Circular.")] string mode = "Linear",
        [Description("Linear count along X (default 2).")] int countX = 2,
        [Description("Linear spacing along X in mm (default 50).")] double spacingXMm = 50.0,
        [Description("Linear count along Y (default 1).")] int countY = 1,
        [Description("Linear spacing along Y in mm (default 50).")] double spacingYMm = 50.0,
        [Description("Circular instance count (default 4).")] int circularCount = 4,
        [Description("Circular pattern center X in mm.")] double centerXMm = 0.0,
        [Description("Circular pattern center Y in mm.")] double centerYMm = 0.0,
        [Description("Circular pattern radius in mm (default 50).")] double radiusMm = 50.0,
        [Description("Circular pattern start angle in degrees (default 0).")] double startAngleDeg = 0.0,
        [Description("Circular pattern total sweep angle in degrees (default 360).")] double totalAngleDeg = 360.0,
        [Description("Rotate each circular instance tangentially with its angle (default true).")] bool rotateWithPattern = true,
        CancellationToken ct = default)
    {
        var parsedMode = EnumParser.ParseStrict<OccurrencePatternMode>(mode, nameof(mode));
        var req = new OccurrencePatternRequest(sourceOccurrenceName, parsedMode, countX, spacingXMm, countY, spacingYMm,
            circularCount, centerXMm, centerYMm, radiusMm, startAngleDeg, totalAngleDeg, rotateWithPattern);
        var res = await cad.PatternOccurrenceAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_auto_explode_assembly"), Description("Auto-explode the active assembly (.asm) with a configurable spread distance (mm).")]
    public async Task<string> AutoExplodeAssemblyAsync(
        [Description("Explode spread distance in mm (default 50).")] double spreadDistanceMm = 50.0,
        [Description("Explode by individual part (true, default) or by subassembly level (false).")] bool byIndividualPart = true,
        [Description("Bind all subassemblies together during explode (default false).")] bool bindAllSubassemblies = false,
        CancellationToken ct = default)
    {
        var res = await cad.AutoExplodeAssemblyAsync(spreadDistanceMm, byIndividualPart, bindAllSubassemblies, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_manage_assembly_configuration"), Description("List, Add, or Apply named assembly display/explode configurations on the active assembly (.asm). Save the assembly before adding a configuration.")]
    public async Task<string> ManageAssemblyConfigurationAsync(
        [Description("Action: List, Add, or Apply.")] string action = "List",
        [Description("Configuration name (required for Add and Apply).")] string? name = null,
        CancellationToken ct = default)
    {
        var parsed = EnumParser.ParseStrict<AssemblyConfigAction>(action, nameof(action));
        var res = await cad.ManageAssemblyConfigurationAsync(parsed, name, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_set_occurrence_grounded"), Description("Ground or unground an assembly occurrence (adds or removes its GroundRelation3d).")]
    public async Task<string> SetOccurrenceGroundedAsync(
        [Description("Occurrence name from cad_list_occurrences.")] string occurrenceName,
        [Description("True to ground the occurrence, false to unground it so mates can move it.")] bool grounded,
        CancellationToken ct = default)
    {
        var res = await cad.SetOccurrenceGroundedAsync(occurrenceName, grounded, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_set_subassembly_adjustable"), Description("Toggle a subassembly occurrence between rigid and adjustable (flexible) mode in the active assembly.")]
    public async Task<string> SetSubassemblyAdjustableAsync(
        [Description("Subassembly occurrence name from cad_list_occurrences.")] string occurrenceName,
        [Description("True to make the subassembly adjustable (flexible), false for rigid.")] bool adjustable,
        CancellationToken ct = default)
    {
        var res = await cad.SetSubassemblyAdjustableAsync(occurrenceName, adjustable, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_create_assembly_family"), Description("Convert the active saved assembly (.asm) into a Family of Assemblies or an Alternate Position Assembly with two initial members.")]
    public async Task<string> CreateAssemblyFamilyAsync(
        [Description("Name of the first assembly family / alternate position member (e.g. 'ConfigA' or 'PosOpen').")] string firstMemberName,
        [Description("Name of the second assembly family / alternate position member (e.g. 'ConfigB' or 'PosClosed').")] string secondMemberName,
        [Description("True to create an Alternate Position Assembly; false (default) to create a Family of Assemblies.")] bool isAlternatePosition = false,
        CancellationToken ct = default)
    {
        var res = await cad.CreateAssemblyFamilyAsync(firstMemberName, secondMemberName, isAlternatePosition, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_manage_assembly_family_member"), Description("List, add, activate, rename, or delete members of a Family of Assemblies or Alternate Position Assembly. Note: Rename saves the assembly to flush pending member storage before renaming.")]
    public async Task<string> ManageAssemblyFamilyMemberAsync(
        [Description("Action: List, Add, Activate, Rename, or Delete.")] string action,
        [Description("Target member name (required for Add, Activate, Rename, Delete).")] string? memberName = null,
        [Description("New member name (required for Rename).")] string? newName = null,
        CancellationToken ct = default)
    {
        var act = EnumParser.ParseStrict<AssemblyFamilyMemberAction>(action, nameof(action));
        var res = await cad.ManageAssemblyFamilyMemberAsync(act, memberName, newName, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }
}
