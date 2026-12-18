using CadMcp.Core.Models;
using CadMcp.SolidEdge.Interop;
using CadMcp.SolidEdge.Resolution;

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
}
