using CadMcp.Core.Models;
using CadMcp.SolidEdge.Interop;
using CadMcp.SolidEdge.Resolution;
using CadMcp.SolidEdge.Topology;
using Microsoft.Extensions.Logging;

namespace CadMcp.SolidEdge;

public sealed partial class SolidEdgeBackend
{
    public Task<OperationResult> MoveToSynchronousAsync(
        string? featureName = null,
        bool extendSelection = true,
        bool ignoreWarnings = true,
        CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (string.IsNullOrWhiteSpace(featureName) && !extendSelection)
                throw new ArgumentException("When featureName is omitted to move the full ordered history, extendSelection must be true.", nameof(extendSelection));

            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "MoveToSynchronous",
                SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument,
                SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);

            dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: false);
            int mode = Convert.ToInt32(doc.ModelingMode);

            dynamic? targetFeature = null;
            string resolvedFeatureName = "";
            if (!string.IsNullOrWhiteSpace(featureName))
            {
                targetFeature = FindModelFeatureByName(model, featureName);
                resolvedFeatureName = ComInterop.TryGetName(targetFeature, featureName);
            }
            else
            {
                int featCount = (int)model.Features.Count;
                for (int i = featCount; i >= 1; i--)
                {
                    dynamic f = model.Features.Item(i);
                    bool isSync = false;
                    try { isSync = Convert.ToInt32(f.ModelingMode) == SeConstants.SeModelingModeSynchronous; }
                    catch (Exception ex) { _logger.LogDebug(ex, "Could not read ModelingMode on feature #{Index}.", i); }
                    bool isSuppressed = false;
                    try { isSuppressed = Convert.ToBoolean(f.Suppress); }
                    catch (Exception ex) { _logger.LogDebug(ex, "Could not read Suppress on feature #{Index}.", i); }
                    if (!isSync && !isSuppressed)
                    {
                        targetFeature = f;
                        resolvedFeatureName = ComInterop.TryGetName(f, $"Feature_{i}");
                        break;
                    }
                }

                if (targetFeature is null)
                {
                    if (mode == SeConstants.SeModelingModeSynchronous)
                    {
                        return new OperationResult(
                            true,
                            "Document is already in Synchronous modeling mode with no remaining ordered features.",
                            null,
                            new { ModelingMode = "Synchronous", NumberOfErrors = 0, NumberOfWarnings = 0, VolumeDifference = 0.0, Warnings = Array.Empty<string>() });
                    }
                    throw new InvalidOperationException("Model contains no active ordered features to move to Synchronous.");
                }
            }

            object?[] callArgs =
            [
                (object)targetFeature,
                ignoreWarnings,
                extendSelection,
                0,
                Array.Empty<string>(),
                0,
                Array.Empty<string>(),
                0.0
            ];

            ComInterop.InvokeByRef((object)doc, "MoveToSynchronous", [3, 4, 5, 6, 7], _logger, callArgs);

            int numErrors = Convert.ToInt32(callArgs[3] ?? 0);
            string[] errors = ExtractSanitizedMessages(callArgs[4]);
            int numWarnings = Convert.ToInt32(callArgs[5] ?? 0);
            string[] warnings = ExtractSanitizedMessages(callArgs[6]);
            double volDiff = Convert.ToDouble(callArgs[7] ?? 0.0);

            if (numErrors > 0)
            {
                string detail = errors.Length > 0 ? $": {string.Join("; ", errors)}" : "";
                throw new InvalidOperationException($"MoveToSynchronous failed with {numErrors} error(s) on feature '{resolvedFeatureName}'{detail}.");
            }
            if (!ignoreWarnings && numWarnings > 0)
            {
                string detail = warnings.Length > 0 ? $": {string.Join("; ", warnings)}" : "";
                throw new InvalidOperationException($"MoveToSynchronous aborted with {numWarnings} warning(s) on feature '{resolvedFeatureName}' (ignoreWarnings=false){detail}.");
            }

            doc.ModelingMode = SeConstants.SeModelingModeSynchronous;
            int verifiedMode = Convert.ToInt32(doc.ModelingMode);
            if (verifiedMode != SeConstants.SeModelingModeSynchronous)
                throw new InvalidOperationException($"Document did not switch to Synchronous mode (ModelingMode={verifiedMode}).");

            return new OperationResult(
                true,
                $"Moved '{resolvedFeatureName}' (extendSelection={extendSelection}) to Synchronous modeling mode ({numWarnings} warning(s), volDiff={volDiff:G4}).",
                resolvedFeatureName,
                new { ModelingMode = "Synchronous", NumberOfErrors = numErrors, NumberOfWarnings = numWarnings, VolumeDifference = volDiff, Warnings = warnings });
        }, ct);

    public Task<OperationResult> SyncMoveFacesAsync(SyncMoveFacesRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            ArgumentNullException.ThrowIfNull(request);
            if (request.FaceIndices is null || request.FaceIndices.Count == 0)
                throw new ArgumentException("At least one 1-based face index is required.", nameof(request));
            if (!double.IsFinite(request.DirectionX) || !double.IsFinite(request.DirectionY) || !double.IsFinite(request.DirectionZ))
                throw new ArgumentOutOfRangeException(nameof(request), "Direction vector components must be finite.");
            if (!double.IsFinite(request.DistanceMm) || Math.Abs(request.DistanceMm) < 1e-6)
                throw new ArgumentOutOfRangeException(nameof(request), "DistanceMm must be a finite non-zero distance.");
            if (!Enum.IsDefined(request.ConnectedFaceBehavior))
                throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported ConnectedFaceBehavior '{request.ConnectedFaceBehavior}'.");

            double dirLen = Math.Sqrt(request.DirectionX * request.DirectionX + request.DirectionY * request.DirectionY + request.DirectionZ * request.DirectionZ);
            if (dirLen < 1e-9)
                throw new ArgumentException("Direction vector cannot be zero-length.", nameof(request));

            double dx = request.DirectionX / dirLen;
            double dy = request.DirectionY / dirLen;
            double dz = request.DirectionZ / dirLen;

            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "SyncMoveFaces",
                SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument,
                SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            RequireSynchronousMode(doc, "SyncMoveFaces");
            dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);

            object[] faces = ResolveFaceObjects(model, request.FaceIndices);
            var before = CaptureSyncGeometrySnapshot(doc, model);

            object?[] callArgs =
            [
                faces.Length,
                ComInterop.ToDispatchArray(faces),
                MapConnectedFaceBehavior(request.ConnectedFaceBehavior),
                SeConstants.IgSelectSetMovePrecedence,
                ComInterop.NullDispatch,
                0.0, 0.0, 0.0,
                dx, dy, dz,
                ComInterop.NullDispatch,
                SeConstants.MmToM(request.DistanceMm),
                request.Copy,
                request.Detach
            ];

            ComInterop.InvokeByRef((object)model, "SyncLinearMove", [1], _logger, callArgs);
            var after = CaptureSyncGeometrySnapshot(doc, model);
            VerifySyncEditChangedGeometry("SyncLinearMove", before, after, request.Copy || request.Detach);
            ReferenceResolver.FitActiveView(doc);

            return new OperationResult(
                true,
                $"Moved {faces.Length} synchronous face(s) by {request.DistanceMm:F2} mm along ({dx:F3}, {dy:F3}, {dz:F3}); volume {before.VolumeMm3:F1} -> {after.VolumeMm3:F1} mm³.",
                "SyncLinearMove",
                new { FaceCount = faces.Length, DistanceMm = request.DistanceMm, BeforeVolumeMm3 = Math.Round(before.VolumeMm3, 2), AfterVolumeMm3 = Math.Round(after.VolumeMm3, 2) });
        }, ct);

    public Task<OperationResult> SyncRotateFacesAsync(SyncRotateFacesRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            ArgumentNullException.ThrowIfNull(request);
            ArgumentNullException.ThrowIfNull(request.AxisStartMm);
            ArgumentNullException.ThrowIfNull(request.AxisEndMm);
            if (request.FaceIndices is null || request.FaceIndices.Count == 0)
                throw new ArgumentException("At least one 1-based face index is required.", nameof(request));
            if (!double.IsFinite(request.AngleDeg) || Math.Abs(request.AngleDeg) < 1e-6)
                throw new ArgumentOutOfRangeException(nameof(request), "AngleDeg must be a finite non-zero angle.");
            if (!Enum.IsDefined(request.ConnectedFaceBehavior))
                throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported ConnectedFaceBehavior '{request.ConnectedFaceBehavior}'.");

            double ax = request.AxisEndMm.X - request.AxisStartMm.X;
            double ay = request.AxisEndMm.Y - request.AxisStartMm.Y;
            double az = request.AxisEndMm.Z - request.AxisStartMm.Z;
            if (!double.IsFinite(request.AxisStartMm.X) || !double.IsFinite(request.AxisStartMm.Y) || !double.IsFinite(request.AxisStartMm.Z)
                || !double.IsFinite(request.AxisEndMm.X) || !double.IsFinite(request.AxisEndMm.Y) || !double.IsFinite(request.AxisEndMm.Z)
                || Math.Sqrt(ax * ax + ay * ay + az * az) < 1e-6)
                throw new ArgumentException("AxisStartMm and AxisEndMm must define a finite non-zero axis.", nameof(request));

            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "SyncRotateFaces",
                SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument,
                SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            RequireSynchronousMode(doc, "SyncRotateFaces");
            dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);

            object[] faces = ResolveFaceObjects(model, request.FaceIndices);
            var before = CaptureSyncGeometrySnapshot(doc, model);

            object?[] callArgs =
            [
                faces.Length,
                ComInterop.ToDispatchArray(faces),
                MapConnectedFaceBehavior(request.ConnectedFaceBehavior),
                SeConstants.IgSelectSetMovePrecedence,
                ComInterop.NullDispatch,
                SeConstants.MmToM(request.AxisStartMm.X),
                SeConstants.MmToM(request.AxisStartMm.Y),
                SeConstants.MmToM(request.AxisStartMm.Z),
                ComInterop.NullDispatch,
                SeConstants.MmToM(request.AxisEndMm.X),
                SeConstants.MmToM(request.AxisEndMm.Y),
                SeConstants.MmToM(request.AxisEndMm.Z),
                SeConstants.DegToRad(request.AngleDeg),
                request.Copy,
                request.Detach
            ];

            ComInterop.InvokeByRef((object)model, "SyncRotate", [1], _logger, callArgs);
            var after = CaptureSyncGeometrySnapshot(doc, model);
            VerifySyncEditChangedGeometry("SyncRotate", before, after, request.Copy || request.Detach);
            ReferenceResolver.FitActiveView(doc);

            return new OperationResult(
                true,
                $"Rotated {faces.Length} synchronous face(s) by {request.AngleDeg:F2} deg; volume {before.VolumeMm3:F1} -> {after.VolumeMm3:F1} mm³.",
                "SyncRotate",
                new { FaceCount = faces.Length, AngleDeg = request.AngleDeg, BeforeVolumeMm3 = Math.Round(before.VolumeMm3, 2), AfterVolumeMm3 = Math.Round(after.VolumeMm3, 2) });
        }, ct);

    public Task<OperationResult> SyncRadiateFacesAsync(SyncRadiateFacesRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            ArgumentNullException.ThrowIfNull(request);
            if (request.FaceIndices is null || request.FaceIndices.Count == 0)
                throw new ArgumentException("At least one 1-based cylindrical/conical face index is required.", nameof(request));
            if (!double.IsFinite(request.DeltaRadiusMm) || Math.Abs(request.DeltaRadiusMm) < 1e-6)
                throw new ArgumentOutOfRangeException(nameof(request), "DeltaRadiusMm must be a finite non-zero radial offset.");

            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "SyncRadiateFaces",
                SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument,
                SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            RequireSynchronousMode(doc, "SyncRadiateFaces");
            dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);

            object[] faces = ResolveFaceObjects(model, request.FaceIndices);
            for (int i = 0; i < faces.Length; i++)
            {
                string form = TopologyQueryService.DescribeTopologyGeometry(faces[i]);
                if (string.Equals(form, "Planar", StringComparison.OrdinalIgnoreCase))
                    throw new ArgumentException($"Face index {request.FaceIndices[i]} is Planar; SyncRadiate requires cylindrical, conical, or curved radial faces.", nameof(request));
            }

            var before = CaptureSyncGeometrySnapshot(doc, model);

            object?[] callArgs =
            [
                faces.Length,
                ComInterop.ToDispatchArray(faces),
                SeConstants.MmToM(request.DeltaRadiusMm),
                request.RadiateAllCoaxialFaces,
                0,
                Array.Empty<double>(),
                Array.Empty<int>(),
                ComInterop.EmptyDispatchArray
            ];

            ComInterop.InvokeByRef((object)model, "SyncRadiate", [1, 4, 5, 6, 7], _logger, callArgs);
            var after = CaptureSyncGeometrySnapshot(doc, model);
            VerifySyncEditChangedGeometry("SyncRadiate", before, after, allowCopyOrDetach: false);
            ReferenceResolver.FitActiveView(doc);

            return new OperationResult(
                true,
                $"Radiated {faces.Length} synchronous cylindrical face(s) by {request.DeltaRadiusMm:+0.00;-0.00} mm; volume {before.VolumeMm3:F1} -> {after.VolumeMm3:F1} mm³.",
                "SyncRadiate",
                new { FaceCount = faces.Length, DeltaRadiusMm = request.DeltaRadiusMm, BeforeVolumeMm3 = Math.Round(before.VolumeMm3, 2), AfterVolumeMm3 = Math.Round(after.VolumeMm3, 2) });
        }, ct);

    private static int MapConnectedFaceBehavior(SyncConnectedFaceBehavior behavior) => behavior switch
    {
        SyncConnectedFaceBehavior.ExtendTrim => SeConstants.SeMoveConnectedFaceTypeExtendTrim,
        SyncConnectedFaceBehavior.Tip => SeConstants.SeMoveConnectedFaceTypeTip,
        SyncConnectedFaceBehavior.Lift => SeConstants.SeMoveConnectedFaceTypeLift,
        _ => throw new ArgumentOutOfRangeException(nameof(behavior), $"Unsupported SyncConnectedFaceBehavior '{behavior}'.")
    };

    private static void RequireSynchronousMode(dynamic doc, string operation)
    {
        int mode = Convert.ToInt32(doc.ModelingMode);
        if (mode != SeConstants.SeModelingModeSynchronous)
            throw new InvalidOperationException($"{operation} requires Synchronous modeling mode (current ModelingMode={mode}). Call cad_move_to_synchronous first.");
    }

    private dynamic FindModelFeatureByName(dynamic model, string featureName)
    {
        int count = (int)model.Features.Count;
        for (int i = 1; i <= count; i++)
        {
            dynamic f = model.Features.Item(i);
            string n = ComInterop.TryGetName(f, "");
            if (string.Equals(n, featureName, StringComparison.OrdinalIgnoreCase))
                return f;
            try
            {
                string edgebar = ComInterop.SanitizeBstr((object?)f.EdgebarName);
                if (string.Equals(edgebar, featureName, StringComparison.OrdinalIgnoreCase))
                    return f;
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Could not read EdgebarName for feature #{Index}.", i);
            }
        }
        throw new KeyNotFoundException($"Feature '{featureName}' not found in active model ({count} feature(s)).");
    }

    private static object[] ResolveFaceObjects(dynamic model, IReadOnlyList<int> faceIndices)
    {
        dynamic allFaces = model.Body.Faces(SeConstants.IgQueryAll);
        int faceCount = (int)allFaces.Count;
        var seen = new HashSet<int>();
        var resolved = new List<object>(faceIndices.Count);
        foreach (int idx in faceIndices)
        {
            if (idx < 1 || idx > faceCount)
                throw new ArgumentOutOfRangeException(nameof(faceIndices), $"Face index {idx} is out of range (1..{faceCount}).");
            if (!seen.Add(idx))
                throw new ArgumentException($"Duplicate face index {idx} in faceIndices.", nameof(faceIndices));
            resolved.Add((object)allFaces.Item(idx));
        }
        return resolved.ToArray();
    }

    private static string[] ExtractSanitizedMessages(object? rawArray)
    {
        if (rawArray is not Array arr || arr.Length == 0)
            return [];
        var list = new List<string>(arr.Length);
        foreach (object? item in arr)
        {
            string s = ComInterop.SanitizeBstr(item);
            if (!string.IsNullOrWhiteSpace(s))
                list.Add(s);
        }
        return list.ToArray();
    }

    private readonly record struct SyncGeometrySnapshot(double VolumeMm3, int FaceCount, int ConstructionCount, double[] MinM, double[] MaxM, double[] SurfaceMomentM3, bool SurfaceMomentValid);

    private SyncGeometrySnapshot CaptureSyncGeometrySnapshot(dynamic doc, dynamic model)
    {
        double volMm3 = Convert.ToDouble(model.Body.Volume) * 1e9;
        dynamic allFaces = model.Body.Faces(SeConstants.IgQueryAll);
        int faceCount = (int)allFaces.Count;
        int constCount = 0;
        try { constCount = (int)doc.Constructions.Count; }
        catch (Exception ex) { _logger.LogDebug(ex, "Could not read Constructions.Count for sync edit snapshot."); }

        double[] minM = new double[3];
        double[] maxM = new double[3];
        Array minArr = minM;
        Array maxArr = maxM;
        model.Body.GetRange(ref minArr, ref maxArr);
        if (minArr is double[] mi && mi.Length >= 3) minM = mi;
        if (maxArr is double[] ma && ma.Length >= 3) maxM = ma;

        // Order-independent area-weighted surface centroid moment (sum of Area * Midpoint across all faces):
        // invariant to B-rep face renumbering, uses fresh COM handles, and detects volume-preserving interior hole moves.
        double[] moment = new double[3];
        bool momentValid = faceCount > 0;
        for (int k = 1; k <= faceCount; k++)
        {
            try
            {
                dynamic f = allFaces.Item(k);
                double area = Convert.ToDouble(f.Area);
                Array fMin = Array.CreateInstance(typeof(double), 3);
                Array fMax = Array.CreateInstance(typeof(double), 3);
                f.GetExactRange(ref fMin, ref fMax);
                for (int i = 0; i < 3; i++)
                    moment[i] += area * 0.5 * (Convert.ToDouble(fMin.GetValue(i)) + Convert.ToDouble(fMax.GetValue(i)));
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Could not read Area/GetExactRange for face #{Index} during sync edit snapshot.", k);
                momentValid = false;
                break;
            }
        }
        return new SyncGeometrySnapshot(volMm3, faceCount, constCount, minM, maxM, moment, momentValid);
    }

    private static void VerifySyncEditChangedGeometry(string opName, SyncGeometrySnapshot before, SyncGeometrySnapshot after, bool allowCopyOrDetach)
    {
        bool volChanged = Math.Abs(after.VolumeMm3 - before.VolumeMm3) > 1e-3;
        bool facesChanged = after.FaceCount != before.FaceCount;
        bool constChanged = after.ConstructionCount != before.ConstructionCount;
        bool rangeChanged = false;
        for (int i = 0; i < 3; i++)
        {
            if (Math.Abs(after.MinM[i] - before.MinM[i]) > 1e-7 || Math.Abs(after.MaxM[i] - before.MaxM[i]) > 1e-7)
            {
                rangeChanged = true;
                break;
            }
        }

        bool momentChanged = false;
        if (before.SurfaceMomentValid && after.SurfaceMomentValid)
        {
            for (int i = 0; i < 3; i++)
            {
                if (Math.Abs(after.SurfaceMomentM3[i] - before.SurfaceMomentM3[i]) > 1e-11)
                {
                    momentChanged = true;
                    break;
                }
            }
        }

        if (allowCopyOrDetach)
        {
            if (!volChanged && !facesChanged && !constChanged && !rangeChanged && !momentChanged)
                throw new InvalidOperationException($"Solid Edge {opName} (Copy/Detach) completed without modifying geometry, face count, surface moment, or construction bodies.");
            return;
        }

        if (!volChanged && !facesChanged && !rangeChanged && !momentChanged)
            throw new InvalidOperationException($"Solid Edge {opName} completed as a silent no-op (volume remained {after.VolumeMm3:F2} mm³, bounding box, face count, and surface moment unchanged). Verify the selected face is unconstrained and valid for this edit.");
    }
}
