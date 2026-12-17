using CadMcp.Core.Models;
using CadMcp.SolidEdge.Interop;
using CadMcp.SolidEdge.Resolution;

namespace CadMcp.SolidEdge;

public sealed partial class SolidEdgeBackend
{
    public Task<IReadOnlyList<BodyInfo>> ListBodiesAsync(CancellationToken ct = default) =>
        _session.RunOnStaAsync<IReadOnlyList<BodyInfo>>(() =>
        {
            dynamic doc = GetActiveDoc();
            int count = (int)doc.Models.Count;
            var bodies = new List<BodyInfo>(count);
            for (int i = 1; i <= count; i++)
            {
                dynamic model = doc.Models.Item(i);
                string bodyName = "";
                try { bodyName = (string?)model.BodyName ?? ""; } catch { }
                if (string.IsNullOrWhiteSpace(bodyName))
                    bodyName = ComInterop.TryGetName(model, $"Body_{i}");

                bool isActive = false;
                try { isActive = (bool)model.IsBodyActive; } catch { }

                bool isSolid = false;
                bool valid = false;
                double volMm3 = 0;
                dynamic? body = null;
                try { body = model.Body; } catch { }
                if (body is not null)
                {
                    try { isSolid = (bool)body.IsSolid; } catch { }
                    try { valid = (bool)body.Valid; } catch { }
                    try { volMm3 = Math.Round(Convert.ToDouble(body.Volume) * 1e9, 4); } catch { }
                }

                bodies.Add(new BodyInfo(i, bodyName, isActive, isSolid, valid, volMm3));
            }
            return bodies;
        }, ct);

    public Task<OperationResult> AddBodyAsync(string name, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("Body name cannot be empty.", nameof(name));

            string trimmed = name.Trim();
            dynamic doc = GetActiveDoc();
            ReferenceResolver.EnsureOrderedMode(doc);

            doc.Models.AddBody(SeConstants.IgPartType, trimmed);
            _pendingNewBody = true;

            return new OperationResult(
                true,
                $"Prepared new design body '{trimmed}'. The next base feature (extrude/revolve/loft/sweep) will create this body.",
                trimmed);
        }, ct);

    public Task<OperationResult> ActivateBodyAsync(string bodyNameOrIndex, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActiveDoc();
            var (idx, modelObj) = ReferenceResolver.ResolveModelByNameOrIndex((object)doc, bodyNameOrIndex, requireBody: false);
            dynamic model = modelObj;
            model.ActivateBody();
            _pendingNewBody = false;

            dynamic refreshed = doc.Models.Item(idx);
            bool isActive = false;
            try { isActive = (bool)refreshed.IsBodyActive; } catch { }
            if (!isActive)
                throw new InvalidOperationException($"Solid Edge did not activate design body '{bodyNameOrIndex}' (index {idx}).");

            string bodyName = "";
            try { bodyName = (string?)refreshed.BodyName ?? ""; } catch { }
            if (string.IsNullOrWhiteSpace(bodyName))
                bodyName = ComInterop.TryGetName(refreshed, bodyNameOrIndex);

            return new OperationResult(
                true,
                $"Activated design body '{bodyName}'.",
                bodyName);
        }, ct);

    public Task<OperationResult> BooleanBodiesAsync(
        string targetBody,
        IReadOnlyList<string> toolBodies,
        BooleanOperation operation,
        CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (toolBodies is null || toolBodies.Count == 0)
                throw new ArgumentException("At least one tool body name or index is required.", nameof(toolBodies));

            dynamic doc = GetActiveDoc();
            var (targetIdx, targetModelObj) = ReferenceResolver.ResolveModelByNameOrIndex((object)doc, targetBody, requireBody: true);
            dynamic targetModel = targetModelObj;
            targetModel.ActivateBody();
            _pendingNewBody = false;

            var seenToolIndices = new HashSet<int>();
            var toolBodyObjects = new object[toolBodies.Count];
            for (int i = 0; i < toolBodies.Count; i++)
            {
                var (toolIdx, toolModelObj) = ReferenceResolver.ResolveModelByNameOrIndex((object)doc, toolBodies[i], requireBody: true);
                dynamic toolModel = toolModelObj;
                if (toolIdx == targetIdx)
                    throw new ArgumentException($"Tool body '{toolBodies[i]}' (index {toolIdx}) cannot be the same as target body '{targetBody}'.", nameof(toolBodies));
                if (!seenToolIndices.Add(toolIdx))
                    throw new ArgumentException($"Duplicate tool body '{toolBodies[i]}' (index {toolIdx}) in toolBodies.", nameof(toolBodies));
                toolBodyObjects[i] = (object)toolModel.Body;
            }

            int opConst = operation switch
            {
                BooleanOperation.Unite => SeConstants.SeBooleanUnite,
                BooleanOperation.Subtract => SeConstants.SeBooleanSubtract,
                BooleanOperation.Intersect => SeConstants.SeBooleanIntersect,
                _ => throw new ArgumentOutOfRangeException(nameof(operation), $"Unsupported boolean operation: {operation}.")
            };

            var dispatchTools = ComInterop.ToDispatchArray(toolBodyObjects);
            dynamic feat = ComInterop.Invoke(
                (object)targetModel.BooleanFeatures, "Add", _logger,
                toolBodyObjects.Length, dispatchTools, opConst)!;

            ReferenceResolver.ValidateFeatureStatus(feat, $"Boolean{operation}");

            // Re-fetch target model from doc.Models after boolean mutation (SE COM refs can invalidate)
            dynamic refreshedTarget = doc.Models.Item(targetIdx);
            if (refreshedTarget.Body is null)
                throw new InvalidOperationException($"Boolean {operation} produced a null solid body on target '{targetBody}'.");

            string featName = ComInterop.TryGetName(feat, $"Boolean_{operation}");
            double volMm3 = Math.Round(Convert.ToDouble(refreshedTarget.Body.Volume) * 1e9, 4);
            ReferenceResolver.FitActiveView(doc);

            return new OperationResult(
                true,
                $"Executed Boolean {operation} on '{targetBody}' using {toolBodies.Count} tool body/bodies (resulting volume: {volMm3:F2} mm³).",
                featName,
                new { VolumeCubicMm = volMm3 });
        }, ct);
}
