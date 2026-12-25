using System.Globalization;
using CadMcp.Core.Models;
using CadMcp.SolidEdge.Interop;
using CadMcp.SolidEdge.Resolution;
using CadMcp.SolidEdge.Topology;
using Microsoft.Extensions.Logging;

namespace CadMcp.SolidEdge;

public sealed partial class SolidEdgeBackend
{
    private static readonly int[] SheetMetalOnlyDocTypes =
    [
        SeConstants.IgSheetMetalDocument,
        SeConstants.IgSyncSheetMetalDocument
    ];

    private static readonly Dictionary<string, string> ConstructionSurfaceCollections = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ExtrudedSurfaces"] = "ExtrudedSurfaces",
        ["OffsetSurfaces"] = "OffsetSurfaces",
        ["RevolvedSurfaces"] = "RevolvedSurfaces",
        ["LoftedSurfaces"] = "LoftedSurfaces",
        ["SweptSurfaces"] = "SweptSurfaces",
        ["StitchSurfaces"] = "StitchSurfaces",
        ["CopySurfaces"] = "CopySurfaces",
        ["RuledSurfaces"] = "RuledSurfaces",
        ["SurfaceByBoundaries"] = "SurfaceByBoundaries",
        ["BlueSurfs"] = "BlueSurfs",
        ["MidSurfaces"] = "MidSurfaces",
        ["PartingSurfaces"] = "PartingSurfaces"
    };

    private static readonly HashSet<string> AllowedHoleFaceForms = new(StringComparer.OrdinalIgnoreCase)
    {
        "Cylindrical", "Conical"
    };

    private static readonly HashSet<string> AllowedBendFaceForms = new(StringComparer.OrdinalIgnoreCase)
    {
        "Cylindrical"
    };

    private static readonly HashSet<string> AllowedRoundFaceForms = new(StringComparer.OrdinalIgnoreCase)
    {
        "Cylindrical", "Toroidal", "Spherical", "Conical", "BSpline", "Blend"
    };

    // === Tier 7 (#6): Direct Editing (Ordered / Sync / Hybrid) ===

    public Task<OperationResult> ReplaceFaceAsync(ReplaceFaceRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.FaceIndex < 1)
            throw new ArgumentOutOfRangeException(nameof(request), "FaceIndex must be a 1-based positive integer.");
        if (!double.IsFinite(request.TargetPlaneOffsetMm))
            throw new ArgumentOutOfRangeException(nameof(request), "TargetPlaneOffsetMm must be finite.");
        bool hasPlane = request.TargetPlane.HasValue;
        bool hasSurf = request.ConstructionSurfaceIndex.HasValue;
        if (hasPlane == hasSurf)
            throw new ArgumentException("ReplaceFace requires exactly one target: TargetPlane or ConstructionSurfaceIndex.", nameof(request));
        if (hasSurf && request.ConstructionSurfaceIndex!.Value < 1)
            throw new ArgumentOutOfRangeException(nameof(request), "ConstructionSurfaceIndex must be a 1-based positive integer.");
        if (hasSurf && request.ConstructionFaceIndex < 1)
            throw new ArgumentOutOfRangeException(nameof(request), "ConstructionFaceIndex must be a 1-based positive integer.");

        string? canonicalCollection = null;
        if (!string.IsNullOrWhiteSpace(request.ConstructionSurfaceCollection))
        {
            if (!hasSurf)
                throw new ArgumentException("ConstructionSurfaceCollection can only be specified together with ConstructionSurfaceIndex.", nameof(request));
            if (!ConstructionSurfaceCollections.TryGetValue(request.ConstructionSurfaceCollection.Trim(), out canonicalCollection))
                throw new ArgumentException(
                    $"Unknown ConstructionSurfaceCollection '{request.ConstructionSurfaceCollection}'. Expected one of: {string.Join(", ", ConstructionSurfaceCollections.Values)}.",
                    nameof(request));
        }

        return _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "ReplaceFace", PartAndSheetMetalDocTypes);
            EnsureNoPendingNewBody(doc, nameof(ReplaceFaceAsync));
            ReferenceResolver.EnsureOrderedMode(doc);

            dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);
            dynamic allFaces = model.Body.Faces(SeConstants.IgQueryAll);
            int faceCount = (int)allFaces.Count;
            if (request.FaceIndex > faceCount)
                throw new ArgumentOutOfRangeException(nameof(request), $"FaceIndex {request.FaceIndex} is out of range (1..{faceCount}).");
            object targetFace = (object)allFaces.Item(request.FaceIndex);

            object replaceSurface;
            string targetDesc;
            dynamic? createdPlane = null;
            if (hasPlane)
            {
                (replaceSurface, createdPlane) = ResolvePlaneWithTracking((object)doc, request.TargetPlane!.Value, request.TargetPlaneOffsetMm);
                targetDesc = $"{request.TargetPlane.Value} (offset {request.TargetPlaneOffsetMm:F2} mm)";
            }
            else if (canonicalCollection is not null)
            {
                dynamic coll = GetPropertyValue((object)doc.Constructions, canonicalCollection)
                    ?? throw new InvalidOperationException($"Construction surface collection '{canonicalCollection}' is unavailable.");
                int collCount = (int)coll.Count;
                int ci = request.ConstructionSurfaceIndex!.Value;
                if (ci > collCount)
                    throw new ArgumentOutOfRangeException(nameof(request), $"{canonicalCollection} index {ci} is out of range (1..{collCount}).");
                dynamic surfFeat = coll.Item(ci);
                dynamic surfFaces = surfFeat.Faces(SeConstants.IgQueryAll)
                    ?? throw new InvalidOperationException($"{canonicalCollection}[{ci}] returned null Faces collection.");
                int sfCount = (int)surfFaces.Count;
                if (request.ConstructionFaceIndex > sfCount)
                    throw new ArgumentOutOfRangeException(nameof(request), $"ConstructionFaceIndex {request.ConstructionFaceIndex} is out of range (1..{sfCount}).");
                replaceSurface = (object)surfFaces.Item(request.ConstructionFaceIndex);
                targetDesc = $"{canonicalCollection}[{ci}].Face[{request.ConstructionFaceIndex}]";
            }
            else
            {
                int constCount = (int)doc.Constructions.Count;
                int ci = request.ConstructionSurfaceIndex!.Value;
                if (ci > constCount)
                    throw new ArgumentOutOfRangeException(nameof(request), $"ConstructionSurfaceIndex {ci} is out of range (1..{constCount}).");
                dynamic cm = doc.Constructions.Item(ci);
                dynamic cmBody = cm.Body
                    ?? throw new InvalidOperationException($"Constructions[{ci}] has a null Body and cannot supply a replacement face.");
                dynamic surfFaces = cmBody.Faces(SeConstants.IgQueryAll);
                int sfCount = (int)surfFaces.Count;
                if (request.ConstructionFaceIndex > sfCount)
                    throw new ArgumentOutOfRangeException(nameof(request), $"ConstructionFaceIndex {request.ConstructionFaceIndex} is out of range (1..{sfCount}).");
                replaceSurface = (object)surfFaces.Item(request.ConstructionFaceIndex);
                targetDesc = $"Constructions[{ci}].Face[{request.ConstructionFaceIndex}]";
            }

            var before = CaptureSyncGeometrySnapshot(doc, model);
            dynamic? rf = null;
            try
            {
                rf = ComInterop.Invoke((object)model.ReplaceFaces, "Add", _logger, targetFace, replaceSurface);
                if (rf is null)
                    throw new InvalidOperationException("Solid Edge ReplaceFaces.Add returned null.");

                ReferenceResolver.ValidateFeatureStatus(rf, "ReplaceFace");
                var after = CaptureSyncGeometrySnapshot(doc, model);
                VerifySyncEditChangedGeometry("ReplaceFace", before, after, allowCopyOrDetach: false);
                ReferenceResolver.FitActiveView(doc);

                return new OperationResult(
                    true,
                    $"Replaced face #{request.FaceIndex} with {targetDesc} (volume {before.VolumeMm3:F1} -> {after.VolumeMm3:F1} mm³).",
                    ComInterop.TryGetName(rf, "ReplaceFace"),
                    new
                    {
                        FaceIndex = request.FaceIndex,
                        Target = targetDesc,
                        BeforeVolumeMm3 = Math.Round(before.VolumeMm3, 2),
                        AfterVolumeMm3 = Math.Round(after.VolumeMm3, 2)
                    });
            }
            catch
            {
                TryDeleteFeatureBestEffort(rf, "ReplaceFace");
                TryDeleteFeatureBestEffort(createdPlane, "ReplaceFacePlane");
                throw;
            }
        }, ct);
    }

    public Task<OperationResult> RedefineFaceAsync(RedefineFaceRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidateNonEmptyPositiveUniqueIndices(request.FaceIndices, nameof(request.FaceIndices));
        if (request.BoundaryEdgeIndices is not null)
            ValidateNonEmptyPositiveUniqueIndices(request.BoundaryEdgeIndices, nameof(request.BoundaryEdgeIndices));
        if (!Enum.IsDefined(request.TangencyType))
            throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported RedefineFaceTangencyType '{request.TangencyType}'.");
        if (!Enum.IsDefined(request.PatchTopology))
            throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported RedefineFacePatchTopology '{request.PatchTopology}'.");

        return _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "RedefineFace", PartAndSheetMetalDocTypes);
            EnsureNoPendingNewBody(doc, nameof(RedefineFaceAsync));
            ReferenceResolver.EnsureOrderedMode(doc);

            dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);
            object[] faces = ResolveFaceObjects(model, request.FaceIndices);

            object[] boundaryEdges;
            if (request.BoundaryEdgeIndices is not null)
            {
                dynamic allEdges = model.Body.Edges(SeConstants.IgQueryAll);
                int edgeCount = (int)allEdges.Count;
                boundaryEdges = new object[request.BoundaryEdgeIndices.Count];
                for (int i = 0; i < request.BoundaryEdgeIndices.Count; i++)
                {
                    int idx = request.BoundaryEdgeIndices[i];
                    if (idx > edgeCount)
                        throw new ArgumentOutOfRangeException(nameof(request), $"BoundaryEdgeIndex {idx} is out of range (1..{edgeCount}).");
                    boundaryEdges[i] = (object)allEdges.Item(idx);
                }
            }
            else
            {
                boundaryEdges = CollectUniqueBoundaryEdges(faces);
            }

            if (boundaryEdges.Length == 0)
                throw new InvalidOperationException("RedefineFaces requires at least one boundary edge, but none were found on the selected face(s).");

            int tangencyConst = request.TangencyType switch
            {
                RedefineFaceTangencyType.Natural => SeConstants.IgRedefineFaceNatural,
                RedefineFaceTangencyType.TangentContinuous => SeConstants.IgRedefineFaceTangentContinuous,
                RedefineFaceTangencyType.CurvatureContinuous => SeConstants.IgRedefineFaceCurvatureContinuous,
                RedefineFaceTangencyType.NormalToPlane => SeConstants.IgRedefineFaceNormalToPlane,
                _ => throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported RedefineFaceTangencyType '{request.TangencyType}'.")
            };

            int mergeConst = request.PatchTopology switch
            {
                RedefineFacePatchTopology.Minimal => SeConstants.IgSurfaceByBoundaryMinimal,
                RedefineFacePatchTopology.Single => SeConstants.IgSurfaceByBoundarySingle,
                RedefineFacePatchTopology.Multiple => SeConstants.IgSurfaceByBoundaryMultiple,
                _ => throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported RedefineFacePatchTopology '{request.PatchTopology}'.")
            };

            var tangencyArr = new int[boundaryEdges.Length];
            Array.Fill(tangencyArr, tangencyConst);

            int featuresBefore = (int)model.Features.Count;
            int constsBefore = (int)doc.Constructions.Count;

            object?[] callArgs =
            [
                faces.Length,
                ComInterop.ToDispatchArray(faces),
                boundaryEdges.Length,
                ComInterop.ToDispatchArray(boundaryEdges),
                tangencyArr,
                mergeConst,
                request.ReplaceFacesOnSolidBody
            ];

            dynamic? rdf = null;
            try
            {
                rdf = ComInterop.InvokeByRef((object)model.RedefineFaces, "Add", [1, 3, 4], _logger, callArgs);
                if (rdf is null)
                    throw new InvalidOperationException("Solid Edge RedefineFaces.Add returned null.");

                ReferenceResolver.ValidateFeatureStatus(rdf, "RedefineFace");
                if (model.Body is null)
                    throw new InvalidOperationException("RedefineFaces left the active model with a null solid body.");

                int featuresAfter = (int)model.Features.Count;
                int constsAfter = (int)doc.Constructions.Count;
                if (request.ReplaceFacesOnSolidBody)
                {
                    if (featuresAfter <= featuresBefore)
                        throw new InvalidOperationException($"RedefineFaces did not add a feature to Model.Features (remained {featuresAfter}).");
                }
                else
                {
                    if (constsAfter <= constsBefore)
                        throw new InvalidOperationException($"RedefineFaces (construction mode) did not add a construction surface (Constructions.Count remained {constsAfter}).");
                }

                ReferenceResolver.FitActiveView(doc);
                return new OperationResult(
                    true,
                    $"Redefined {faces.Length} face(s) across {boundaryEdges.Length} boundary edge(s) (tangency={request.TangencyType}, patch={request.PatchTopology}; features {featuresBefore} -> {featuresAfter}, constructions {constsBefore} -> {constsAfter}).",
                    ComInterop.TryGetName(rdf, "RedefineFace"),
                    new
                    {
                        FaceCount = faces.Length,
                        BoundaryEdgeCount = boundaryEdges.Length,
                        TangencyType = request.TangencyType.ToString(),
                        PatchTopology = request.PatchTopology.ToString(),
                        ReplaceFacesOnSolidBody = request.ReplaceFacesOnSolidBody,
                        FeatureCount = featuresAfter,
                        ConstructionCount = constsAfter
                    });
            }
            catch
            {
                TryDeleteFeatureBestEffort(rdf, "RedefineFace");
                throw;
            }
        }, ct);
    }

    public Task<OperationResult> ResizeHolesAsync(ResizeHolesRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidateNonEmptyPositiveUniqueIndices(request.FaceIndices, nameof(request.FaceIndices));
        if (!double.IsFinite(request.DiameterMm) || request.DiameterMm <= 0)
            throw new ArgumentOutOfRangeException(nameof(request), "DiameterMm must be a finite positive number.");
        if (!Enum.IsDefined(request.ExtentType))
            throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported ResizeHoleExtentType '{request.ExtentType}'.");

        return _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "ResizeHoles", PartAndSheetMetalDocTypes);
            EnsureNoPendingNewBody(doc, nameof(ResizeHolesAsync));
            ReferenceResolver.EnsureOrderedMode(doc);

            dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);
            object[] faces = ResolveFaceObjects(model, request.FaceIndices);
            ValidateAllowedFaceForms(faces, request.FaceIndices, AllowedHoleFaceForms, "ResizeHoles");

            int extConst = request.ExtentType switch
            {
                ResizeHoleExtentType.ThroughAll => SeConstants.IgThroughAll,
                ResizeHoleExtentType.Finite => SeConstants.IgFinite,
                ResizeHoleExtentType.None => SeConstants.IgNone,
                _ => throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported ResizeHoleExtentType '{request.ExtentType}'.")
            };

            double diaM = SeConstants.MmToM(request.DiameterMm);
            var before = CaptureSyncGeometrySnapshot(doc, model);

            // Verified SE 2026 COM invariant: ResizeHoles.Add requires a real HoleData COM object
            // (NullDispatch throws RPC_E_SERVERFAULT; null throws DISP_E_TYPEMISMATCH).
            dynamic? holeData = ComInterop.Invoke((object)doc.HoleDataCollection, "Add", _logger, SeConstants.IgRegularHole, diaM);
            if (holeData is null)
                throw new InvalidOperationException("Solid Edge HoleDataCollection.Add returned null.");

            dynamic? rh = null;
            try
            {
                object?[] callArgs =
                [
                    faces.Length,
                    ComInterop.ToDispatchArray(faces),
                    diaM,
                    extConst,
                    (object)holeData
                ];

                rh = ComInterop.InvokeByRef((object)model.ResizeHoles, "Add", [1], _logger, callArgs);
                if (rh is null)
                    throw new InvalidOperationException("Solid Edge ResizeHoles.Add returned null.");

                ReferenceResolver.ValidateFeatureStatus(rh, "ResizeHoles");
                var after = CaptureSyncGeometrySnapshot(doc, model);
                VerifySyncEditChangedGeometry("ResizeHoles", before, after, allowCopyOrDetach: false);

                double readDiaMm = request.DiameterMm;
                bool readbackVerified = false;
                try
                {
                    readDiaMm = SeConstants.MToMm(Convert.ToDouble(rh.Diameter));
                    readbackVerified = Math.Abs(readDiaMm - request.DiameterMm) <= 0.05;
                    if (!readbackVerified)
                        throw new InvalidOperationException($"ResizeHoles readback diameter {readDiaMm:F3} mm did not match requested {request.DiameterMm:F3} mm.");
                }
                catch (InvalidOperationException) { throw; }
                catch (Exception ex) { _logger.LogWarning(ex, "Could not read back ResizeHole.Diameter."); }

                ReferenceResolver.FitActiveView(doc);
                return new OperationResult(
                    true,
                    $"Resized {faces.Length} hole face(s) to Ø{readDiaMm:F2} mm (volume {before.VolumeMm3:F1} -> {after.VolumeMm3:F1} mm³).",
                    ComInterop.TryGetName(rh, "ResizeHole"),
                    new
                    {
                        FaceCount = faces.Length,
                        DiameterMm = Math.Round(readDiaMm, 4),
                        ReadbackVerified = readbackVerified,
                        ExtentType = request.ExtentType.ToString(),
                        BeforeVolumeMm3 = Math.Round(before.VolumeMm3, 2),
                        AfterVolumeMm3 = Math.Round(after.VolumeMm3, 2)
                    });
            }
            catch
            {
                TryDeleteFeatureBestEffort(rh, "ResizeHoles");
                TryDeleteFeatureBestEffort(holeData, "HoleData");
                throw;
            }
        }, ct);
    }

    public Task<OperationResult> ResizeRoundsAsync(ResizeRoundsRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidateNonEmptyPositiveUniqueIndices(request.FaceIndices, nameof(request.FaceIndices));
        if (!double.IsFinite(request.RadiusMm) || request.RadiusMm <= 0)
            throw new ArgumentOutOfRangeException(nameof(request), "RadiusMm must be a finite positive number.");

        return _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "ResizeRounds", PartAndSheetMetalDocTypes);
            EnsureNoPendingNewBody(doc, nameof(ResizeRoundsAsync));
            ReferenceResolver.EnsureOrderedMode(doc);

            dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);
            object[] faces = ResolveFaceObjects(model, request.FaceIndices);
            ValidateAllowedFaceForms(faces, request.FaceIndices, AllowedRoundFaceForms, "ResizeRounds");

            var before = CaptureSyncGeometrySnapshot(doc, model);
            object?[] callArgs =
            [
                faces.Length,
                ComInterop.ToDispatchArray(faces),
                SeConstants.MmToM(request.RadiusMm)
            ];

            dynamic? rr = null;
            try
            {
                rr = ComInterop.InvokeByRef((object)model.ResizeRounds, "Add", [1], _logger, callArgs);
                if (rr is null)
                    throw new InvalidOperationException("Solid Edge ResizeRounds.Add returned null.");

                ReferenceResolver.ValidateFeatureStatus(rr, "ResizeRounds");
                var after = CaptureSyncGeometrySnapshot(doc, model);
                VerifySyncEditChangedGeometry("ResizeRounds", before, after, allowCopyOrDetach: false);

                double readRadiusMm = request.RadiusMm;
                bool readbackVerified = false;
                try
                {
                    readRadiusMm = SeConstants.MToMm(Convert.ToDouble(rr.Radius));
                    readbackVerified = Math.Abs(readRadiusMm - request.RadiusMm) <= 0.05;
                    if (!readbackVerified)
                        throw new InvalidOperationException($"ResizeRounds readback radius {readRadiusMm:F3} mm did not match requested {request.RadiusMm:F3} mm.");
                }
                catch (InvalidOperationException) { throw; }
                catch (Exception ex) { _logger.LogWarning(ex, "Could not read back ResizeRound.Radius."); }

                ReferenceResolver.FitActiveView(doc);
                return new OperationResult(
                    true,
                    $"Resized {faces.Length} round face(s) to R{readRadiusMm:F2} mm (volume {before.VolumeMm3:F1} -> {after.VolumeMm3:F1} mm³).",
                    ComInterop.TryGetName(rr, "ResizeRound"),
                    new
                    {
                        FaceCount = faces.Length,
                        RadiusMm = Math.Round(readRadiusMm, 4),
                        ReadbackVerified = readbackVerified,
                        BeforeVolumeMm3 = Math.Round(before.VolumeMm3, 2),
                        AfterVolumeMm3 = Math.Round(after.VolumeMm3, 2)
                    });
            }
            catch
            {
                TryDeleteFeatureBestEffort(rr, "ResizeRounds");
                throw;
            }
        }, ct);
    }

    public Task<OperationResult> ResizeBendsAsync(ResizeBendsRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidateNonEmptyPositiveUniqueIndices(request.FaceIndices, nameof(request.FaceIndices));
        if (!double.IsFinite(request.RadiusMm) || request.RadiusMm <= 0)
            throw new ArgumentOutOfRangeException(nameof(request), "RadiusMm must be a finite positive number.");

        return _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "ResizeBends", SheetMetalOnlyDocTypes);
            EnsureNoPendingNewBody(doc, nameof(ResizeBendsAsync));
            ReferenceResolver.EnsureOrderedMode(doc);

            dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);
            object[] faces = ResolveFaceObjects(model, request.FaceIndices);
            ValidateAllowedFaceForms(faces, request.FaceIndices, AllowedBendFaceForms, "ResizeBends");

            var before = CaptureSyncGeometrySnapshot(doc, model);
            object?[] callArgs =
            [
                faces.Length,
                ComInterop.ToDispatchArray(faces),
                SeConstants.MmToM(request.RadiusMm)
            ];

            dynamic? rb = null;
            try
            {
                rb = ComInterop.InvokeByRef((object)model.ResizeBends, "Add", [1], _logger, callArgs);
                if (rb is null)
                    throw new InvalidOperationException("Solid Edge ResizeBends.Add returned null.");

                ReferenceResolver.ValidateFeatureStatus(rb, "ResizeBends");
                var after = CaptureSyncGeometrySnapshot(doc, model);
                VerifySyncEditChangedGeometry("ResizeBends", before, after, allowCopyOrDetach: false);

                double readRadiusMm = request.RadiusMm;
                bool readbackVerified = false;
                try
                {
                    readRadiusMm = SeConstants.MToMm(Convert.ToDouble(rb.Radius));
                    readbackVerified = Math.Abs(readRadiusMm - request.RadiusMm) <= 0.05;
                    if (!readbackVerified)
                        throw new InvalidOperationException($"ResizeBends readback radius {readRadiusMm:F3} mm did not match requested {request.RadiusMm:F3} mm.");
                }
                catch (InvalidOperationException) { throw; }
                catch (Exception ex) { _logger.LogWarning(ex, "Could not read back ResizeBend.Radius."); }

                ReferenceResolver.FitActiveView(doc);
                return new OperationResult(
                    true,
                    $"Resized {faces.Length} sheet metal bend face(s) to R{readRadiusMm:F2} mm (volume {before.VolumeMm3:F1} -> {after.VolumeMm3:F1} mm³).",
                    ComInterop.TryGetName(rb, "ResizeBend"),
                    new
                    {
                        FaceCount = faces.Length,
                        RadiusMm = Math.Round(readRadiusMm, 4),
                        ReadbackVerified = readbackVerified,
                        BeforeVolumeMm3 = Math.Round(before.VolumeMm3, 2),
                        AfterVolumeMm3 = Math.Round(after.VolumeMm3, 2)
                    });
            }
            catch
            {
                TryDeleteFeatureBestEffort(rb, "ResizeBends");
                throw;
            }
        }, ct);
    }

    public Task<OperationResult> DeleteHolesAsync(DeleteHolesRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!Enum.IsDefined(request.HoleType))
            throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported DeleteHoleType '{request.HoleType}'.");
        bool hasFace = request.FaceIndex.HasValue;
        bool hasThreshold = request.ThresholdDiameterMm.HasValue;
        if (hasFace == hasThreshold)
            throw new ArgumentException("DeleteHoles requires exactly one mode: FaceIndex OR ThresholdDiameterMm.", nameof(request));
        if (hasFace && request.FaceIndex!.Value < 1)
            throw new ArgumentOutOfRangeException(nameof(request), "FaceIndex must be a 1-based positive integer.");
        if (hasThreshold && (!double.IsFinite(request.ThresholdDiameterMm!.Value) || request.ThresholdDiameterMm.Value <= 0))
            throw new ArgumentOutOfRangeException(nameof(request), "ThresholdDiameterMm must be a finite positive number.");

        return _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "DeleteHoles", PartAndSheetMetalDocTypes);
            EnsureNoPendingNewBody(doc, nameof(DeleteHolesAsync));
            ReferenceResolver.EnsureOrderedMode(doc);

            dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);
            var before = CaptureSyncGeometrySnapshot(doc, model);

            dynamic? dh = null;
            string modeDesc = "";
            try
            {
                if (hasFace)
                {
                    object faceObj = ResolveFaceObjects(model, new[] { request.FaceIndex!.Value })[0];
                    dh = ComInterop.Invoke((object)model.DeleteHoles, "AddByFace", _logger, faceObj);
                    modeDesc = $"face #{request.FaceIndex.Value}";
                }
                else
                {
                    int typeConst = request.HoleType switch
                    {
                        DeleteHoleType.FeaturesOnly => SeConstants.SeHoleTypeToDeleteFeaturesOnly,
                        DeleteHoleType.CylindersAndConesOnly => SeConstants.SeHoleTypeToDeleteCylindersAndConesOnly,
                        DeleteHoleType.All => SeConstants.SeHoleTypeToDeleteAll,
                        _ => throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported DeleteHoleType '{request.HoleType}'.")
                    };
                    dh = ComInterop.Invoke((object)model.DeleteHoles, "Add", _logger, typeConst, SeConstants.MmToM(request.ThresholdDiameterMm!.Value));
                    modeDesc = $"{request.HoleType} <= Ø{request.ThresholdDiameterMm.Value:F2} mm";
                }

                if (dh is null)
                    throw new InvalidOperationException("Solid Edge DeleteHoles returned null.");

                ReferenceResolver.ValidateFeatureStatus(dh, "DeleteHoles");
                var after = CaptureSyncGeometrySnapshot(doc, model);
                if (after.VolumeMm3 <= before.VolumeMm3 + 1e-3)
                    throw new InvalidOperationException($"DeleteHoles ({modeDesc}) did not increase solid volume ({before.VolumeMm3:F2} -> {after.VolumeMm3:F2} mm³). Verify matching holes exist.");

                ReferenceResolver.FitActiveView(doc);
                return new OperationResult(
                    true,
                    $"Deleted hole(s) ({modeDesc}; volume {before.VolumeMm3:F1} -> {after.VolumeMm3:F1} mm³).",
                    ComInterop.TryGetName(dh, "DeleteHole"),
                    new
                    {
                        Mode = modeDesc,
                        BeforeVolumeMm3 = Math.Round(before.VolumeMm3, 2),
                        AfterVolumeMm3 = Math.Round(after.VolumeMm3, 2)
                    });
            }
            catch
            {
                TryDeleteFeatureBestEffort(dh, "DeleteHoles");
                throw;
            }
        }, ct);
    }

    public Task<OperationResult> DeleteBlendAsync(DeleteBlendRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.FaceIndex < 1)
            throw new ArgumentOutOfRangeException(nameof(request), "FaceIndex must be a 1-based positive integer.");

        return _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "DeleteBlend", PartAndSheetMetalDocTypes);
            EnsureNoPendingNewBody(doc, nameof(DeleteBlendAsync));
            ReferenceResolver.EnsureOrderedMode(doc);

            dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);
            object faceObj = ResolveFaceObjects(model, new[] { request.FaceIndex })[0];
            var before = CaptureSyncGeometrySnapshot(doc, model);

            dynamic? db = null;
            try
            {
                db = ComInterop.Invoke((object)model.DeleteBlends, "Add", _logger, faceObj);
                if (db is null)
                    throw new InvalidOperationException("Solid Edge DeleteBlends.Add returned null.");

                ReferenceResolver.ValidateFeatureStatus(db, "DeleteBlend");
                var after = CaptureSyncGeometrySnapshot(doc, model);
                VerifySyncEditChangedGeometry("DeleteBlend", before, after, allowCopyOrDetach: false);
                ReferenceResolver.FitActiveView(doc);

                return new OperationResult(
                    true,
                    $"Deleted blend face #{request.FaceIndex} (volume {before.VolumeMm3:F1} -> {after.VolumeMm3:F1} mm³).",
                    ComInterop.TryGetName(db, "DeleteBlend"),
                    new
                    {
                        FaceIndex = request.FaceIndex,
                        BeforeVolumeMm3 = Math.Round(before.VolumeMm3, 2),
                        AfterVolumeMm3 = Math.Round(after.VolumeMm3, 2)
                    });
            }
            catch
            {
                TryDeleteFeatureBestEffort(db, "DeleteBlend");
                throw;
            }
        }, ct);
    }

    public Task<OperationResult> DeleteRegionAsync(DeleteRegionRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.BoundaryEdgeIndex < 1)
            throw new ArgumentOutOfRangeException(nameof(request), "BoundaryEdgeIndex must be a 1-based positive integer.");
        if (request.SideIndicatorFaceIndex < 1)
            throw new ArgumentOutOfRangeException(nameof(request), "SideIndicatorFaceIndex must be a 1-based positive integer.");

        return _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "DeleteRegion", PartAndSheetMetalDocTypes);
            EnsureNoPendingNewBody(doc, nameof(DeleteRegionAsync));
            ReferenceResolver.EnsureOrderedMode(doc);

            dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);
            dynamic allEdges = model.Body.Edges(SeConstants.IgQueryAll);
            int edgeCount = (int)allEdges.Count;
            if (request.BoundaryEdgeIndex > edgeCount)
                throw new ArgumentOutOfRangeException(nameof(request), $"BoundaryEdgeIndex {request.BoundaryEdgeIndex} is out of range (1..{edgeCount}).");
            object edgeObj = (object)allEdges.Item(request.BoundaryEdgeIndex);
            object sideFaceObj = ResolveFaceObjects(model, new[] { request.SideIndicatorFaceIndex })[0];

            var before = CaptureSyncGeometrySnapshot(doc, model);
            dynamic? dr = null;
            try
            {
                dr = ComInterop.Invoke((object)model.DeleteRegions, "Add", _logger, edgeObj, sideFaceObj);
                if (dr is null)
                    throw new InvalidOperationException("Solid Edge DeleteRegions.Add returned null.");

                ReferenceResolver.ValidateFeatureStatus(dr, "DeleteRegion");
                var after = CaptureSyncGeometrySnapshot(doc, model);
                VerifySyncEditChangedGeometry("DeleteRegion", before, after, allowCopyOrDetach: false);
                ReferenceResolver.FitActiveView(doc);

                return new OperationResult(
                    true,
                    $"Deleted region bounded by edge #{request.BoundaryEdgeIndex} on side of face #{request.SideIndicatorFaceIndex} (volume {before.VolumeMm3:F1} -> {after.VolumeMm3:F1} mm³).",
                    ComInterop.TryGetName(dr, "DeleteRegion"),
                    new
                    {
                        BoundaryEdgeIndex = request.BoundaryEdgeIndex,
                        SideIndicatorFaceIndex = request.SideIndicatorFaceIndex,
                        BeforeVolumeMm3 = Math.Round(before.VolumeMm3, 2),
                        AfterVolumeMm3 = Math.Round(after.VolumeMm3, 2)
                    });
            }
            catch
            {
                TryDeleteFeatureBestEffort(dr, "DeleteRegion");
                throw;
            }
        }, ct);
    }

    public Task<OperationResult> OffsetEdgeAsync(OffsetEdgeRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.EdgeIndex < 1)
            throw new ArgumentOutOfRangeException(nameof(request), "EdgeIndex must be a 1-based positive integer.");
        if (request.FaceIndex < 1)
            throw new ArgumentOutOfRangeException(nameof(request), "FaceIndex must be a 1-based positive integer.");
        if (!double.IsFinite(request.OffsetDistanceMm) || request.OffsetDistanceMm <= 0)
            throw new ArgumentOutOfRangeException(nameof(request), "OffsetDistanceMm must be a finite positive number.");

        return _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "OffsetEdge", PartAndSheetMetalDocTypes);
            EnsureNoPendingNewBody(doc, nameof(OffsetEdgeAsync));

            // OffsetEdges works in both Ordered and Synchronous modes — preserve current modeling mode.
            dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);
            dynamic allEdges = model.Body.Edges(SeConstants.IgQueryAll);
            int edgeCount = (int)allEdges.Count;
            if (request.EdgeIndex > edgeCount)
                throw new ArgumentOutOfRangeException(nameof(request), $"EdgeIndex {request.EdgeIndex} is out of range (1..{edgeCount}).");
            object edgeObj = (object)allEdges.Item(request.EdgeIndex);
            object faceObj = ResolveFaceObjects(model, new[] { request.FaceIndex })[0];

            int countBefore = (int)model.OffsetEdges.Count;
            int offsetDir = request.ReverseDirection ? SeConstants.IgRight : SeConstants.IgLeft;

            dynamic? oe = null;
            try
            {
                oe = ComInterop.Invoke(
                    (object)model.OffsetEdges, "Add", _logger,
                    edgeObj, faceObj, SeConstants.MmToM(request.OffsetDistanceMm), offsetDir);
                if (oe is null)
                    throw new InvalidOperationException("Solid Edge OffsetEdges.Add returned null.");

                ReferenceResolver.ValidateFeatureStatus(oe, "OffsetEdge");
                int countAfter = (int)model.OffsetEdges.Count;
                if (countAfter <= countBefore)
                    throw new InvalidOperationException($"OffsetEdges.Add did not increment OffsetEdges.Count (remained {countAfter}).");

                ReferenceResolver.FitActiveView(doc);
                return new OperationResult(
                    true,
                    $"Offset edge #{request.EdgeIndex} on face #{request.FaceIndex} by {request.OffsetDistanceMm:F2} mm ({(request.ReverseDirection ? "Right" : "Left")}; total offset edges: {countAfter}).",
                    ComInterop.TryGetName(oe, "OffsetEdge"),
                    new
                    {
                        EdgeIndex = request.EdgeIndex,
                        FaceIndex = request.FaceIndex,
                        OffsetDistanceMm = request.OffsetDistanceMm,
                        ReverseDirection = request.ReverseDirection,
                        OffsetEdgeCount = countAfter
                    });
            }
            catch
            {
                TryDeleteFeatureBestEffort(oe, "OffsetEdge");
                throw;
            }
        }, ct);
    }

    public Task<LiveSectionResult> ManageLiveSectionAsync(LiveSectionRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!Enum.IsDefined(request.Action))
            throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported LiveSectionAction '{request.Action}'.");
        if (!double.IsFinite(request.PlaneOffsetMm))
            throw new ArgumentOutOfRangeException(nameof(request), "PlaneOffsetMm must be finite.");
        if (request.Action == LiveSectionAction.Delete && string.IsNullOrWhiteSpace(request.NameOrIndex))
            throw new ArgumentException("NameOrIndex is required when Action=Delete.", nameof(request));

        return _session.RunOnStaAsync<LiveSectionResult>(() =>
        {
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "ManageLiveSection", PartAndSheetMetalDocTypes);
            dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);
            dynamic liveSections = model.LiveSections;

            string msg;
            switch (request.Action)
            {
                case LiveSectionAction.List:
                    msg = $"Listed {(int)liveSections.Count} live section(s).";
                    break;

                case LiveSectionAction.Add:
                {
                    RequireSynchronousMode(doc, "ManageLiveSection(Add)");
                    PlaneReference planeRef = request.Plane ?? StandardPlane.TopXY;
                    var (refPlane, createdPlane) = ResolvePlaneWithTracking((object)doc, planeRef, request.PlaneOffsetMm);

                    int beforeCount = (int)liveSections.Count;
                    dynamic? ls = null;
                    try
                    {
                        ls = ComInterop.Invoke((object)liveSections, "Add", _logger, refPlane);
                        if (ls is null)
                            throw new InvalidOperationException("Solid Edge LiveSections.Add returned null (verify document is in Synchronous mode).");

                        ReferenceResolver.ValidateFeatureStatus(ls, "LiveSection");
                        int afterCount = (int)liveSections.Count;
                        if (afterCount <= beforeCount)
                            throw new InvalidOperationException($"LiveSections.Add did not increment LiveSections.Count (remained {afterCount}).");

                        msg = $"Created live section '{ComInterop.TryGetName(ls, $"LiveSection_{afterCount}")}' on {planeRef} (offset {request.PlaneOffsetMm:F2} mm).";
                    }
                    catch
                    {
                        TryDeleteFeatureBestEffort(ls, "LiveSection");
                        TryDeleteFeatureBestEffort(createdPlane, "LiveSectionPlane");
                        throw;
                    }
                    break;
                }

                case LiveSectionAction.Delete:
                {
                    int beforeCount = (int)liveSections.Count;
                    dynamic target = ResolveCollectionItemByNameOrIndex(liveSections, request.NameOrIndex!, "LiveSection");
                    string targetName = ComInterop.TryGetName(target, request.NameOrIndex!);
                    target.Delete();
                    int afterCount = (int)liveSections.Count;
                    if (afterCount >= beforeCount)
                        throw new InvalidOperationException($"Deleting live section '{targetName}' did not decrement LiveSections.Count (remained {afterCount}).");

                    msg = $"Deleted live section '{targetName}' ({afterCount} remaining).";
                    break;
                }

                default:
                    throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported LiveSectionAction '{request.Action}'.");
            }

            var infos = ReadLiveSections((object)liveSections);
            return new LiveSectionResult(infos.Count, infos, msg);
        }, ct);
    }

    // === Shared Helpers ===

    private static (object Plane, object? CreatedOffsetPlane) ResolvePlaneWithTracking(object docObj, PlaneReference planeRef, double offsetMm)
    {
        dynamic doc = docObj;
        if (Math.Abs(offsetMm) < 1e-6)
        {
            dynamic p = ReferenceResolver.ResolveRefPlane(doc, planeRef, 0);
            return ((object)p, null);
        }

        if (planeRef.Kind == PlaneReferenceKind.Face)
        {
            // ReferenceResolver.ResolveRefPlane already wraps Face:N once via AddParallelByDistance
            dynamic fp = ReferenceResolver.ResolveRefPlane(doc, planeRef, offsetMm);
            return ((object)fp, (object)fp);
        }

        dynamic basePlane = ReferenceResolver.ResolveRefPlane(doc, planeRef, 0);
        dynamic offsetPlane = (dynamic)ComInterop.Invoke(
            (object)doc.RefPlanes, "AddParallelByDistance",
            (object)basePlane,
            SeConstants.MmToM(Math.Abs(offsetMm)),
            offsetMm >= 0 ? SeConstants.IgNormalSide : SeConstants.IgReverseNormalSide,
            Type.Missing, Type.Missing, false)!;
        return ((object)offsetPlane, (object)offsetPlane);
    }

    private static void ValidateAllowedFaceForms(object[] faces, IReadOnlyList<int> indices, HashSet<string> allowedForms, string operation)
    {
        for (int i = 0; i < faces.Length; i++)
        {
            string form = TopologyQueryService.DescribeTopologyGeometry(faces[i]);
            if (!allowedForms.Contains(form))
            {
                throw new ArgumentException(
                    $"Face index {indices[i]} has geometry form '{form}', which is not valid for {operation} (expected: {string.Join(", ", allowedForms)}).",
                    nameof(indices));
            }
        }
    }

    private static object? GetPropertyValue(object target, string propertyName) =>
        target.GetType().InvokeMember(propertyName, System.Reflection.BindingFlags.GetProperty, null, target, null);

    private static void ValidateNonEmptyPositiveUniqueIndices(IReadOnlyList<int>? indices, string paramName)
    {
        if (indices is null || indices.Count == 0)
            throw new ArgumentException($"At least one 1-based index is required in {paramName}.", paramName);
        ValidatePositiveUniqueIndices(indices, paramName);
    }

    private object[] CollectUniqueBoundaryEdges(object[] faces)
    {
        var counts = new Dictionary<string, (object Edge, int Count)>(StringComparer.Ordinal);
        var order = new List<string>();

        foreach (object fObj in faces)
        {
            dynamic f = fObj;
            dynamic edges = f.Edges;
            int ec = (int)edges.Count;
            for (int i = 1; i <= ec; i++)
            {
                object edge = (object)edges.Item(i);
                string key = ComputeEdgeSignatureKey(edge);
                if (counts.TryGetValue(key, out var existing))
                {
                    counts[key] = (existing.Edge, existing.Count + 1);
                }
                else
                {
                    counts[key] = (edge, 1);
                    order.Add(key);
                }
            }
        }

        // Keep only true outer/inner loop boundary edges (exclude shared interior edges where Count >= 2)
        var boundary = new List<object>(order.Count);
        foreach (string key in order)
        {
            var entry = counts[key];
            if (entry.Count == 1)
                boundary.Add(entry.Edge);
        }
        return boundary.ToArray();
    }

    private string ComputeEdgeSignatureKey(object edgeObj)
    {
        try
        {
            object?[] args = [new double[3], new double[3]];
            ComInterop.InvokeByRef(edgeObj, "GetExactRange", [0, 1], args);
            double[] mn = (double[])args[0]!;
            double[] mx = (double[])args[1]!;
            double len = 0.0;
            try
            {
                object?[] pArgs = [0.0, 0.0];
                ComInterop.InvokeByRef(edgeObj, "GetParamExtents", [0, 1], pArgs);
                double uMin = Convert.ToDouble(pArgs[0]);
                double uMax = Convert.ToDouble(pArgs[1]);
                object?[] lArgs = [Math.Min(uMin, uMax), Math.Max(uMin, uMax), 0.0];
                ComInterop.InvokeByRef(edgeObj, "GetLengthAtParam", [2], lArgs);
                len = Convert.ToDouble(lArgs[2]);
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Could not query exact arc length for edge signature key.");
            }

            return string.Create(CultureInfo.InvariantCulture,
                $"{mn[0]:F6},{mn[1]:F6},{mn[2]:F6}|{mx[0]:F6},{mx[1]:F6},{mx[2]:F6}|{len:F6}");
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not compute exact range signature for edge; treating edge as distinct.");
            return Guid.NewGuid().ToString("N");
        }
    }

    private static dynamic ResolveCollectionItemByNameOrIndex(dynamic collection, string nameOrIndex, string label)
    {
        int count = (int)collection.Count;
        string trimmed = nameOrIndex.Trim();
        if (int.TryParse(trimmed, out int idx))
        {
            if (idx < 1 || idx > count)
                throw new ArgumentOutOfRangeException(nameof(nameOrIndex), $"{label} index {idx} is out of range (1..{count}).");
            return collection.Item(idx);
        }

        var available = new List<string>(count);
        for (int i = 1; i <= count; i++)
        {
            dynamic item = collection.Item(i);
            string n = ComInterop.TryGetName(item, $"{label}_{i}");
            available.Add(n);
            if (string.Equals(n, trimmed, StringComparison.OrdinalIgnoreCase))
                return item;
        }
        throw new KeyNotFoundException($"{label} '{trimmed}' not found. Available: [{string.Join(", ", available)}].");
    }

    private IReadOnlyList<LiveSectionInfo> ReadLiveSections(object liveSectionsObj)
    {
        dynamic liveSections = liveSectionsObj;
        int count = (int)liveSections.Count;
        var list = new List<LiveSectionInfo>(count);
        for (int i = 1; i <= count; i++)
        {
            dynamic ls = liveSections.Item(i);
            string name = ComInterop.TryGetName(ls, $"LiveSection_{i}");
            int edgeCount = 0;
            try { edgeCount = (int)ls.Edges.Count; }
            catch (Exception ex) { _logger.LogDebug(ex, "Could not read Edges.Count for live section #{Index}.", i); }
            bool visible = false;
            try { visible = Convert.ToBoolean(ls.Visible); }
            catch (Exception ex) { _logger.LogDebug(ex, "Could not read Visible for live section #{Index}.", i); }
            string status = "Unknown";
            try { status = SeConstants.FormatFeatureStatus(Convert.ToInt32(ls.Status)); }
            catch (Exception ex) { _logger.LogDebug(ex, "Could not read Status for live section #{Index}.", i); }
            list.Add(new LiveSectionInfo(i, name, edgeCount, visible, status));
        }
        return list;
    }

    private void TryDeleteFeatureBestEffort(dynamic? obj, string label)
    {
        if (obj is null) return;
        try { obj.Delete(); }
        catch (Exception ex) { _logger.LogWarning(ex, "Could not delete failed or orphaned {Label} COM object.", label); }
    }
}
