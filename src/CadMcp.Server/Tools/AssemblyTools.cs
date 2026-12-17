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
}
