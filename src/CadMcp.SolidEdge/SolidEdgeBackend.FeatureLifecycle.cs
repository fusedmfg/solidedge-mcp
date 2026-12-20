using CadMcp.Core.Models;
using CadMcp.SolidEdge.Interop;
using CadMcp.SolidEdge.Resolution;
using Microsoft.Extensions.Logging;

namespace CadMcp.SolidEdge;

public sealed partial class SolidEdgeBackend
{
    public Task<OperationResult> SetFeatureSuppressedAsync(string featureName, bool suppressed, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (string.IsNullOrWhiteSpace(featureName))
                throw new ArgumentException("Feature name cannot be empty.", nameof(featureName));
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "SetFeatureSuppressed", SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument, SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            EnsureNoPendingNewBody(doc, nameof(SetFeatureSuppressedAsync));
            dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: false);
            dynamic feature = ReferenceResolver.ResolveFeatureByName(model, featureName);
            string resolvedName = ComInterop.TryGetName(feature, featureName);

            feature.Suppress = suppressed;
            bool actual = (bool)feature.Suppress;
            if (actual != suppressed)
                throw new InvalidOperationException($"Solid Edge did not update Suppress state for feature '{resolvedName}' (expected {suppressed}, got {actual}).");

            if (!suppressed)
                ReferenceResolver.ValidateFeatureStatus(feature, $"Unsuppress({resolvedName})");

            ReferenceResolver.FitActiveView(doc);
            return new OperationResult(
                true,
                $"{(suppressed ? "Suppressed" : "Unsuppressed")} feature '{resolvedName}'.",
                resolvedName);
        }, ct);

    public Task<OperationResult> RenameFeatureAsync(string featureName, string newName, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (string.IsNullOrWhiteSpace(featureName))
                throw new ArgumentException("Feature name cannot be empty.", nameof(featureName));
            if (string.IsNullOrWhiteSpace(newName))
                throw new ArgumentException("New feature name cannot be empty.", nameof(newName));
            string trimmedNew = newName.Trim();
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "RenameFeature", SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument, SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            EnsureNoPendingNewBody(doc, nameof(RenameFeatureAsync));
            dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: false);
            dynamic feature = ReferenceResolver.ResolveFeatureByName(model, featureName);
            string oldName = ComInterop.TryGetName(feature, featureName);

            feature.Name = trimmedNew;
            string actual = ComInterop.TryGetName(feature, "");
            if (!string.Equals(actual, trimmedNew, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"Solid Edge rejected renaming feature '{oldName}' to '{trimmedNew}' (actual name: '{actual}').");

            return new OperationResult(
                true,
                $"Renamed feature '{oldName}' to '{actual}'.",
                actual);
        }, ct);

    public Task<OperationResult> ReorderFeatureAsync(
        string featureName,
        string targetFeatureName,
        bool insertBefore = true,
        CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (string.IsNullOrWhiteSpace(featureName))
                throw new ArgumentException("Feature name cannot be empty.", nameof(featureName));
            if (string.IsNullOrWhiteSpace(targetFeatureName))
                throw new ArgumentException("Target feature name cannot be empty.", nameof(targetFeatureName));
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "ReorderFeature", SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument, SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            EnsureNoPendingNewBody(doc, nameof(ReorderFeatureAsync));
            dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: false);
            dynamic feature = ReferenceResolver.ResolveFeatureByName(model, featureName);
            dynamic targetFeature = ReferenceResolver.ResolveFeatureByName(model, targetFeatureName);

            string resolvedName = ComInterop.TryGetName(feature, featureName);
            string resolvedTarget = ComInterop.TryGetName(targetFeature, targetFeatureName);
            if (string.Equals(resolvedName, resolvedTarget, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException($"Cannot reorder feature '{resolvedName}' relative to itself.", nameof(targetFeatureName));

            feature.Reorder(targetFeature, insertBefore);
            ReferenceResolver.ValidateFeatureStatus(feature, $"Reorder({resolvedName})");

            int newIdx = ReferenceResolver.FindFeatureIndex((object)model, resolvedName);
            int targetIdx = ReferenceResolver.FindFeatureIndex((object)model, resolvedTarget);
            bool orderValid = newIdx > 0 && targetIdx > 0 && (insertBefore ? newIdx < targetIdx : newIdx > targetIdx);
            if (!orderValid)
            {
                throw new InvalidOperationException(
                    $"Solid Edge did not reorder '{resolvedName}' {(insertBefore ? "before" : "after")} '{resolvedTarget}' (resulting indices: {resolvedName}={newIdx}, {resolvedTarget}={targetIdx}; parent-child dependency may prevent this move).");
            }

            ReferenceResolver.FitActiveView(doc);
            return new OperationResult(
                true,
                $"Reordered feature '{resolvedName}' {(insertBefore ? "before" : "after")} '{resolvedTarget}'.",
                resolvedName);
        }, ct);

    public Task<OperationResult> DeleteFeatureAsync(string featureName, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (string.IsNullOrWhiteSpace(featureName))
                throw new ArgumentException("Feature name cannot be empty.", nameof(featureName));
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "DeleteFeature", SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument, SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            EnsureNoPendingNewBody(doc, nameof(DeleteFeatureAsync));
            int beforeModelCount = (int)doc.Models.Count;
            dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: false);
            dynamic feature = ReferenceResolver.ResolveFeatureByName(model, featureName);
            string resolvedName = ComInterop.TryGetName(feature, featureName);

            int beforeCount = (int)model.Features.Count;
            feature.Delete();

            int afterModelCount = (int)doc.Models.Count;
            if (afterModelCount < beforeModelCount)
            {
                ClearPendingNewBody(doc);
                ReferenceResolver.FitActiveView(doc);
                return new OperationResult(
                    true,
                    $"Deleted base feature '{resolvedName}' (removed model; {beforeModelCount} -> {afterModelCount} body/bodies).",
                    resolvedName);
            }

            int afterCount = (int)model.Features.Count;
            if (afterCount >= beforeCount)
                throw new InvalidOperationException($"Solid Edge did not delete feature '{resolvedName}' (feature count remained {afterCount}).");

            ReferenceResolver.FitActiveView(doc);
            return new OperationResult(
                true,
                $"Deleted feature '{resolvedName}' ({beforeCount} -> {afterCount} features).",
                resolvedName);
        }, ct);

    public Task<OperationResult> GroupFeaturesAsync(GroupFeaturesRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            ArgumentNullException.ThrowIfNull(request);
            if (string.IsNullOrWhiteSpace(request.GroupName))
                throw new ArgumentException("GroupName cannot be empty.", nameof(request));

            bool hasNames = request.FeatureNames is { Count: > 0 };
            bool hasRange = request.StartIndex.HasValue || request.EndIndex.HasValue;
            if (!hasNames && !hasRange)
                throw new ArgumentException("GroupFeatures requires either FeatureNames or StartIndex/EndIndex.", nameof(request));
            if (hasNames && hasRange)
                throw new ArgumentException("Specify either FeatureNames or StartIndex/EndIndex, not both.", nameof(request));
            if (hasRange && (!request.StartIndex.HasValue || !request.EndIndex.HasValue))
                throw new ArgumentException("Both StartIndex and EndIndex must be provided when grouping by index range.", nameof(request));
            if (hasRange && (request.StartIndex!.Value < 1 || request.EndIndex!.Value < request.StartIndex.Value))
                throw new ArgumentOutOfRangeException(nameof(request), $"Invalid index range [{request.StartIndex}..{request.EndIndex}]. Expected 1 <= StartIndex <= EndIndex.");

            string trimmedName = request.GroupName.Trim();
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "GroupFeatures",
                SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument,
                SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            EnsureNoPendingNewBody(doc, nameof(GroupFeaturesAsync));
            ReferenceResolver.EnsureOrderedMode(doc);

            dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: false);
            dynamic features = model.Features;
            int totalFeatures = (int)features.Count;
            if (totalFeatures == 0)
                throw new InvalidOperationException("No features exist in the active model to group.");

            dynamic? group;
            int groupedCount;
            if (hasRange)
            {
                int start = request.StartIndex!.Value;
                int end = request.EndIndex!.Value;
                if (end > totalFeatures)
                    throw new ArgumentOutOfRangeException(nameof(request), $"EndIndex {end} exceeds model feature count ({totalFeatures}).");
                dynamic firstFeat = features.Item(start);
                dynamic lastFeat = features.Item(end);
                group = model.FeatureGroups.AddFeatureGroupsByRange(firstFeat, lastFeat);
                groupedCount = end - start + 1;
            }
            else
            {
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var resolved = new List<object>(request.FeatureNames!.Count);
                foreach (string fname in request.FeatureNames)
                {
                    if (string.IsNullOrWhiteSpace(fname))
                        throw new ArgumentException("FeatureNames cannot contain empty entries.", nameof(request));
                    if (!seen.Add(fname.Trim()))
                        throw new ArgumentException($"FeatureNames contains duplicate entry '{fname.Trim()}'.", nameof(request));
                    resolved.Add((object)ReferenceResolver.ResolveFeatureByName(model, fname));
                }
                group = ComInterop.InvokeByRef(
                    (object)model.FeatureGroups,
                    "AddFeatureGroupsBySet",
                    [1],
                    _logger,
                    resolved.Count,
                    ComInterop.ToDispatchArray(resolved.ToArray()));
                groupedCount = resolved.Count;
            }

            if (group is null)
                throw new InvalidOperationException($"Solid Edge FeatureGroups did not create group '{trimmedName}'.");

            group.Name = trimmedName;
            string actualName = ComInterop.TryGetName(group, "");
            if (!string.Equals(actualName, trimmedName, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"Solid Edge rejected naming feature group '{trimmedName}' (actual name: '{actualName}').");

            int actualMemberCount = groupedCount;
            try { actualMemberCount = (int)group.Count; }
            catch (Exception ex) { _logger.LogDebug(ex, "Could not read FeatureGroup.Count for '{GroupName}'.", actualName); }
            int totalGroups = 0;
            try { totalGroups = (int)model.FeatureGroups.Count; }
            catch (Exception ex) { _logger.LogDebug(ex, "Could not read Model.FeatureGroups.Count."); }

            return new OperationResult(
                true,
                $"Grouped {actualMemberCount} feature(s) into PathFinder group '{actualName}' (total groups: {totalGroups}).",
                actualName,
                new
                {
                    GroupName = actualName,
                    MemberCount = actualMemberCount,
                    TotalGroupCount = totalGroups
                });
        }, ct);

    public Task<OperationResult> CleanupFailedFeaturesAsync(bool dryRun = false, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "CleanupFailedFeatures",
                SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument,
                SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            EnsureNoPendingNewBody(doc, nameof(CleanupFailedFeaturesAsync));

            if ((int)doc.Models.Count == 0)
            {
                return new OperationResult(true, "No models or failed features found.", null,
                    new { DryRun = dryRun, FoundCount = 0, DeletedCount = 0, RemainingFailedCount = 0, FailedFeatures = Array.Empty<string>(), DeletedFeatures = Array.Empty<string>() });
            }

            dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: false);
            dynamic features = model.Features;
            int count = (int)features.Count;

            var foundFailed = new List<string>();
            var deleted = new List<string>();
            var failedToDelete = new List<string>();

            // Iterate in reverse so deleting a feature doesn't shift indices of earlier features;
            // re-check Models.Count and Features.Count each step in case deleting a base/parent feature cascades.
            for (int i = count; i >= 1; i--)
            {
                ct.ThrowIfCancellationRequested();
                if ((int)doc.Models.Count == 0)
                {
                    ClearPendingNewBody(doc);
                    break;
                }
                dynamic liveModel = ReferenceResolver.GetPrimaryModel(doc, requireBody: false);
                dynamic liveFeatures = liveModel.Features;
                int liveCount = (int)liveFeatures.Count;
                if (liveCount == 0)
                    break;
                if (i > liveCount)
                    i = liveCount;

                dynamic f = liveFeatures.Item(i);
                if (!ReferenceResolver.TryReadFeatureStatus((object)f, out int statusCode, out _, _logger))
                    continue;
                if (statusCode != SeConstants.IgFeatureFailed)
                    continue;

                string fname = ComInterop.TryGetName(f, $"Feature_{i}");
                foundFailed.Add(fname);

                if (!dryRun)
                {
                    try
                    {
                        f.Delete();
                        deleted.Add(fname);
                        if ((int)doc.Models.Count == 0)
                        {
                            ClearPendingNewBody(doc);
                            break;
                        }
                    }
                    catch (Exception ex)
                    {
                        failedToDelete.Add($"{fname}: {ex.Message}");
                    }
                }
            }

            int remainingFailed = 0;
            if ((int)doc.Models.Count > 0)
            {
                dynamic modAfter = ReferenceResolver.GetPrimaryModel(doc, requireBody: false);
                dynamic featsAfter = modAfter.Features;
                int afterCount = (int)featsAfter.Count;
                for (int i = 1; i <= afterCount; i++)
                {
                    if (ReferenceResolver.TryReadFeatureStatus((object)featsAfter.Item(i), out int st, out _, _logger) &&
                        st == SeConstants.IgFeatureFailed)
                        remainingFailed++;
                }
            }

            if (!dryRun && deleted.Count > 0)
                ReferenceResolver.FitActiveView(doc);

            string summary = dryRun
                ? $"Dry-run: found {foundFailed.Count} failed feature(s)."
                : $"Cleaned up {deleted.Count}/{foundFailed.Count} failed feature(s) (remaining failed: {remainingFailed}).";

            return new OperationResult(
                dryRun || remainingFailed == 0,
                summary,
                null,
                new
                {
                    DryRun = dryRun,
                    FoundCount = foundFailed.Count,
                    DeletedCount = deleted.Count,
                    RemainingFailedCount = remainingFailed,
                    FailedFeatures = foundFailed,
                    DeletedFeatures = deleted,
                    Errors = failedToDelete
                });
        }, ct);
}
