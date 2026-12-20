using System.ComponentModel;
using System.Text.Json;
using CadMcp.Core.Abstractions;
using ModelContextProtocol.Server;

namespace CadMcp.Server.Tools;

[McpServerToolType]
public sealed class FeatureLifecycleTools(ICadBackend cad)
{
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };

    [McpServerTool(Name = "cad_set_feature_suppressed"), Description("Suppress or unsuppress an existing feature by name (from cad_list_features).")]
    public async Task<string> SetFeatureSuppressedAsync(
        [Description("Exact feature name from cad_list_features (case-insensitive).")] string featureName,
        [Description("True to suppress the feature, false to unsuppress it.")] bool suppressed,
        CancellationToken ct = default)
    {
        var res = await cad.SetFeatureSuppressedAsync(featureName, suppressed, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_rename_feature"), Description("Rename an existing feature in the active model's feature tree.")]
    public async Task<string> RenameFeatureAsync(
        [Description("Current feature name from cad_list_features.")] string featureName,
        [Description("New display/edgebar name for the feature.")] string newName,
        CancellationToken ct = default)
    {
        var res = await cad.RenameFeatureAsync(featureName, newName, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_reorder_feature"), Description("Reorder a feature before or after a target feature in the ordered feature tree.")]
    public async Task<string> ReorderFeatureAsync(
        [Description("Name of the feature to move.")] string featureName,
        [Description("Name of the target feature to position relative to.")] string targetFeatureName,
        [Description("True to insert before targetFeatureName (default), false to insert after.")] bool insertBefore = true,
        CancellationToken ct = default)
    {
        var res = await cad.ReorderFeatureAsync(featureName, targetFeatureName, insertBefore, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_delete_feature"), Description("Delete an existing feature by name from the active model's feature tree.")]
    public async Task<string> DeleteFeatureAsync(
        [Description("Feature name from cad_list_features to delete.")] string featureName,
        CancellationToken ct = default)
    {
        var res = await cad.DeleteFeatureAsync(featureName, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_group_features"), Description("Group a named list or 1-based index range of ordered features into a named PathFinder feature group/folder (Model.FeatureGroups).")]
    public async Task<string> GroupFeaturesAsync(
        [Description("Display name for the PathFinder feature group (e.g. 'Nose_Slices', 'Internal_Ribs').")] string groupName,
        [Description("Optional JSON array of feature names from cad_list_features to group (e.g. [\"Protrusion 1\",\"Protrusion 2\"]). Mutually exclusive with startIndex/endIndex.")] string? featureNamesJson = null,
        [Description("Optional 1-based start feature index (inclusive, from cad_list_features) for range grouping.")] int? startIndex = null,
        [Description("Optional 1-based end feature index (inclusive, from cad_list_features) for range grouping.")] int? endIndex = null,
        CancellationToken ct = default)
    {
        List<string>? names = string.IsNullOrWhiteSpace(featureNamesJson) || string.Equals(featureNamesJson.Trim(), "null", StringComparison.OrdinalIgnoreCase)
            ? null
            : JsonSerializer.Deserialize<List<string>>(featureNamesJson, JsonOpts)
                ?? throw new ArgumentException("Invalid featureNamesJson array.", nameof(featureNamesJson));
        var res = await cad.GroupFeaturesAsync(new CadMcp.Core.Models.GroupFeaturesRequest(groupName, names, startIndex, endIndex), ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_cleanup_failed_features"), Description("Identify and optionally delete all failed (red-X, igFeatureFailed) features from the active model's feature tree.")]
    public async Task<string> CleanupFailedFeaturesAsync(
        [Description("Set true to only report failed features without deleting them (default false).")] bool dryRun = false,
        CancellationToken ct = default)
    {
        var res = await cad.CleanupFailedFeaturesAsync(dryRun, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }
}
