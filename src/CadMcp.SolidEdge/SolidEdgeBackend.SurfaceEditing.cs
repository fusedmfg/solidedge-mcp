using CadMcp.Core.Models;
using CadMcp.SolidEdge.Interop;
using CadMcp.SolidEdge.Resolution;
using CadMcp.SolidEdge.Sketching;
using Microsoft.Extensions.Logging;

namespace CadMcp.SolidEdge;

public sealed partial class SolidEdgeBackend
{
    public Task<OperationResult> ProjectCurveToFaceAsync(ProjectCurveToFaceRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            ValidateProjectCurveRequest(request);

            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "ProjectCurveToFace",
                SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument,
                SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            EnsureNoPendingNewBody(doc, nameof(ProjectCurveToFaceAsync));
            ReferenceResolver.EnsureOrderedMode(doc);

            dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);
            dynamic allFaces = model.Body.Faces(SeConstants.IgQueryAll);
            int faceCount = (int)allFaces.Count;

            var targetFaces = new object[request.TargetFaceIndices.Count];
            for (int i = 0; i < request.TargetFaceIndices.Count; i++)
            {
                int idx = request.TargetFaceIndices[i];
                if (idx < 1 || idx > faceCount)
                    throw new ArgumentOutOfRangeException(nameof(request), $"Target face index {idx} is out of range (1..{faceCount}).");
                targetFaces[i] = allFaces.Item(idx);
            }

            var (projSurf, projSurfConstIdx, projProfile) = CreateProjectionSurfaceOnSta((object)doc, request);

            try
            {
                dynamic surfCm = doc.Constructions.Item(projSurfConstIdx);
                dynamic surfFacesColl = surfCm.Body.Faces(SeConstants.IgQueryAll);
                int sfCount = (int)surfFacesColl.Count;
                if (sfCount < 1)
                    throw new InvalidOperationException("Projection surface produced 0 faces.");

                var surfFaces = new object[sfCount];
                for (int i = 1; i <= sfCount; i++)
                    surfFaces[i - 1] = surfFacesColl.Item(i);

                int beforeIc = (int)doc.Constructions.IntersectionCurves.Count;
                int beforeConsts = (int)doc.Constructions.Count;

                // Verified SE 2026 COM invariant: Constructions.IntersectionCurves.Add(entity1, entity2) takes 2 args.
                var createdCurveIndices = new List<int>();
                var createdIcFeatures = new List<dynamic>();
                dynamic? lastIc = null;
                try
                {
                    foreach (object tf in targetFaces)
                    {
                        foreach (object sf in surfFaces)
                        {
                            int cBefore = (int)doc.Constructions.Count;
                            try
                            {
                                dynamic? ic = doc.Constructions.IntersectionCurves.Add(tf, sf);
                                if (ic is not null)
                                {
                                    ReferenceResolver.ValidateFeatureStatus(ic, "ProjectCurveToFace");
                                    createdIcFeatures.Add(ic);
                                    lastIc = ic;
                                    int cAfter = (int)doc.Constructions.Count;
                                    if (cAfter > cBefore)
                                        createdCurveIndices.Add(cAfter);
                                }
                            }
                            catch (Exception ex)
                            {
                                _logger.LogDebug(ex, "IntersectionCurves.Add did not intersect face pair during ProjectCurveToFace.");
                            }
                        }
                    }

                    if (lastIc is null || createdCurveIndices.Count == 0)
                        throw new InvalidOperationException("ProjectCurveToFace did not produce an intersection curve on the target face(s) (ensure the sketch projects onto the target face(s) in the chosen Direction).");

                    int afterIc = (int)doc.Constructions.IntersectionCurves.Count;
                    int afterConsts = createdCurveIndices[^1];

                    int projectedEdgeCount = 0;
                    foreach (int ci in createdCurveIndices)
                    {
                        try { projectedEdgeCount += (int)doc.Constructions.Item(ci).Body.Edges(SeConstants.IgQueryAll).Count; }
                        catch (Exception ex) { _logger.LogDebug(ex, "Could not read projected curve edge count for construction #{Idx}.", ci); }
                    }
                    if (projectedEdgeCount == 0)
                        throw new InvalidOperationException("ProjectCurveToFace produced a construction curve with 0 edges.");

                    // Hide helper projection profile; keep projection surface available for SplitFace via ProjectionSurfaceConstructionIndex
                    try { projProfile.Visible = false; } catch { /* best effort */ }
                    ReferenceResolver.FitActiveView(doc);

                    return new OperationResult(
                        true,
                        $"Projected {request.ShapeType} curve onto {targetFaces.Length} target face(s) ({projectedEdgeCount} projected edge(s); curve ConstructionIndex={afterConsts}, projection surface ConstructionIndex={projSurfConstIdx}).",
                        ComInterop.TryGetName(lastIc, $"ProjectedCurve_{afterIc}"),
                        new
                        {
                            ProjectedCurveConstructionIndex = afterConsts,
                            ProjectedCurveConstructionIndices = createdCurveIndices,
                            ProjectionSurfaceConstructionIndex = projSurfConstIdx,
                            ProjectedEdgeCount = projectedEdgeCount,
                            TargetFaceIndices = request.TargetFaceIndices
                        });
                }
                catch
                {
                    for (int k = createdIcFeatures.Count - 1; k >= 0; k--)
                    {
                        try { createdIcFeatures[k].Delete(); } catch { /* rollback */ }
                    }
                    throw;
                }
            }
            catch
            {
                try { projSurf.Delete(); } catch { /* rollback */ }
                try { ((dynamic)projProfile).Parent.Delete(); } catch { /* rollback */ }
                throw;
            }
        }, ct);

    public Task<OperationResult> SplitFaceAsync(SplitFaceRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            ArgumentNullException.ThrowIfNull(request);
            if (request.TargetFaceIndices is null || request.TargetFaceIndices.Count == 0)
                throw new ArgumentException("SplitFace requires at least one target face index.", nameof(request));
            if (!double.IsFinite(request.PlaneOffsetMm))
                throw new ArgumentOutOfRangeException(nameof(request), "PlaneOffsetMm must be a finite number.");

            int modeCount = (request.CuttingPlane.HasValue ? 1 : 0) +
                            (request.ConstructionIndex.HasValue ? 1 : 0) +
                            (request.ProjectedSketch is not null ? 1 : 0);
            if (modeCount != 1)
                throw new ArgumentException("SplitFace requires exactly one splitting tool: CuttingPlane, ConstructionIndex, or ProjectedSketch.", nameof(request));

            if (request.ProjectedSketch is not null)
                ValidateProjectCurveRequest(request.ProjectedSketch, requireTargetFaces: false);

            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "SplitFace",
                SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument,
                SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            EnsureNoPendingNewBody(doc, nameof(SplitFaceAsync));
            ReferenceResolver.EnsureOrderedMode(doc);

            dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);
            dynamic allFaces = model.Body.Faces(SeConstants.IgQueryAll);
            int facesBefore = (int)allFaces.Count;

            var targetFaces = new object[request.TargetFaceIndices.Count];
            for (int i = 0; i < request.TargetFaceIndices.Count; i++)
            {
                int idx = request.TargetFaceIndices[i];
                if (idx < 1 || idx > facesBefore)
                    throw new ArgumentOutOfRangeException(nameof(request), $"Target face index {idx} is out of range (1..{facesBefore}).");
                targetFaces[i] = allFaces.Item(idx);
            }

            object toolObj;
            dynamic? tempProjSurf = null;
            dynamic? tempProjProf = null;
            dynamic? createdSplitFace = null;
            try
            {
                if (request.CuttingPlane.HasValue)
                {
                    toolObj = (object)ReferenceResolver.ResolveRefPlane(doc, request.CuttingPlane.Value, request.PlaneOffsetMm);
                }
                else if (request.ConstructionIndex.HasValue)
                {
                    int totalConsts = (int)doc.Constructions.Count;
                    if (request.ConstructionIndex.Value < 1 || request.ConstructionIndex.Value > totalConsts)
                        throw new ArgumentOutOfRangeException(nameof(request), $"ConstructionIndex {request.ConstructionIndex.Value} is out of range (1..{totalConsts}).");
                    dynamic cm = doc.Constructions.Item(request.ConstructionIndex.Value);
                    toolObj = (object)cm.Body;
                }
                else
                {
                    var (ps, _, pp) = CreateProjectionSurfaceOnSta((object)doc, request.ProjectedSketch!);
                    tempProjSurf = ps;
                    tempProjProf = pp;
                    toolObj = (object)ps;
                }

                dynamic? sf = ComInterop.InvokeByRef(
                    (object)model.SplitFaces,
                    "Add",
                    [1, 3],
                    _logger,
                    targetFaces.Length,
                    ComInterop.ToDispatchArray(targetFaces),
                    1,
                    ComInterop.ToDispatchArray(toolObj));
                if (sf is null)
                    throw new InvalidOperationException("Solid Edge SplitFaces.Add returned null.");
                createdSplitFace = sf;

                ReferenceResolver.ValidateFeatureStatus(sf, "SplitFace");
                int facesAfter = (int)model.Body.Faces(SeConstants.IgQueryAll).Count;
                if (facesAfter <= facesBefore)
                    throw new InvalidOperationException($"SplitFace did not increase body face count (remained {facesAfter}; ensure the splitting tool intersects the target face(s)).");

                if (tempProjProf is not null)
                {
                    try { tempProjProf.Visible = false; } catch { /* best effort */ }
                }

                var newFaceIndices = Enumerable.Range(facesBefore + 1, facesAfter - facesBefore).ToList();
                ReferenceResolver.FitActiveView(doc);

                return new OperationResult(
                    true,
                    $"Split {targetFaces.Length} face(s) ({facesBefore} -> {facesAfter} total faces; new face indices: [{string.Join(", ", newFaceIndices)}]).",
                    ComInterop.TryGetName(sf, "SplitFace"),
                    new { FacesBefore = facesBefore, FacesAfter = facesAfter, NewFaceIndices = newFaceIndices });
            }
            catch
            {
                if (createdSplitFace is not null) { try { createdSplitFace.Delete(); } catch { /* rollback */ } }
                if (tempProjSurf is not null) { try { tempProjSurf.Delete(); } catch { /* rollback */ } }
                if (tempProjProf is not null) { try { ((dynamic)tempProjProf).Parent.Delete(); } catch { /* rollback */ } }
                throw;
            }
        }, ct);

    public Task<OperationResult> OffsetFaceAsync(OffsetFaceRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            ArgumentNullException.ThrowIfNull(request);
            if (request.FaceIndices is null || request.FaceIndices.Count == 0)
                throw new ArgumentException("OffsetFace requires at least one face index.", nameof(request));
            if (!double.IsFinite(request.DistanceMm) || Math.Abs(request.DistanceMm) < 1e-6)
                throw new ArgumentOutOfRangeException(nameof(request), "DistanceMm must be a finite non-zero number (negative = inward recess, positive = outward emboss).");

            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "OffsetFace",
                SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument,
                SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            EnsureNoPendingNewBody(doc, nameof(OffsetFaceAsync));
            ReferenceResolver.EnsureOrderedMode(doc);

            dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);
            dynamic allFaces = model.Body.Faces(SeConstants.IgQueryAll);
            int faceCount = (int)allFaces.Count;

            var targetFaces = new List<object>(request.FaceIndices.Count);
            foreach (int idx in request.FaceIndices)
            {
                if (idx < 1 || idx > faceCount)
                    throw new ArgumentOutOfRangeException(nameof(request), $"Face index {idx} is out of range (1..{faceCount}).");
                targetFaces.Add((object)allFaces.Item(idx));
            }

            double volBeforeMm3 = Math.Round(Convert.ToDouble(model.Body.Volume) * 1e9, 4);
            int blendOpt = request.RecreateBlends ? SeConstants.IgRecreateBlends : SeConstants.IgIgnoreBlends;
            int dirOpt = request.DistanceMm < 0 ? SeConstants.IgReverseNormal : SeConstants.IgNormal;
            double distM = SeConstants.MmToM(Math.Abs(request.DistanceMm));

            // Verified SE 2026 COM invariant: FaceOffsets.Add accepts a single Face COM object (or DispatchWrapper[] for multiple)
            object facesArg = targetFaces.Count == 1 ? targetFaces[0] : ComInterop.ToDispatchArray(targetFaces.ToArray());
            dynamic? fo = model.FaceOffsets.Add(
                facesArg,
                blendOpt,
                dirOpt,
                distM,
                ComInterop.NullDispatch,
                ComInterop.NullDispatch,
                0.0,
                SeConstants.IgNormal);
            if (fo is null)
                throw new InvalidOperationException("Solid Edge FaceOffsets.Add returned null.");

            ReferenceResolver.ValidateFeatureStatus(fo, "FaceOffset");
            double volAfterMm3 = Math.Round(Convert.ToDouble(model.Body.Volume) * 1e9, 4);
            double volDeltaMm3 = Math.Round(volAfterMm3 - volBeforeMm3, 4);
            ReferenceResolver.FitActiveView(doc);

            string mode = request.DistanceMm < 0 ? "recessed inward" : "embossed outward";
            return new OperationResult(
                true,
                $"Offset {targetFaces.Count} face(s) ({mode} by {Math.Abs(request.DistanceMm):F2} mm; volume {volBeforeMm3:F2} -> {volAfterMm3:F2} mm³, delta {volDeltaMm3:+0.00;-0.00;0.00} mm³).",
                ComInterop.TryGetName(fo, "FaceOffset"),
                new
                {
                    FaceIndices = request.FaceIndices,
                    DistanceMm = request.DistanceMm,
                    VolumeBeforeCubicMm = volBeforeMm3,
                    VolumeAfterCubicMm = volAfterMm3,
                    VolumeDeltaCubicMm = volDeltaMm3
                });
        }, ct);

    private static int ResolveProjectionSideConstant(string? direction) =>
        (direction ?? "Normal").Trim().ToUpperInvariant() switch
        {
            "NORMAL" or "POSITIVE" => SeConstants.IgRight,
            "REVERSENORMAL" or "REVERSE" or "NEGATIVE" => SeConstants.IgLeft,
            "BOTH" or "SYMMETRIC" => SeConstants.IgSymmetric,
            _ => throw new ArgumentException($"Unsupported projection Direction '{direction}'. Expected Normal, ReverseNormal, or Both.", nameof(direction))
        };

    private static void ValidateProjectCurveRequest(ProjectCurveToFaceRequest request, bool requireTargetFaces = true)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (requireTargetFaces && (request.TargetFaceIndices is null || request.TargetFaceIndices.Count == 0))
            throw new ArgumentException("ProjectCurveToFace requires at least one TargetFaceIndex.", nameof(request));
        if (!double.IsFinite(request.PlaneOffsetMm) || !double.IsFinite(request.CenterXMm) || !double.IsFinite(request.CenterYMm))
            throw new ArgumentOutOfRangeException(nameof(request), "PlaneOffsetMm, CenterXMm, and CenterYMm must be finite.");
        if (!double.IsFinite(request.ProjectionDepthMm) || request.ProjectionDepthMm <= 0)
            throw new ArgumentOutOfRangeException(nameof(request), "ProjectionDepthMm must be finite and > 0.");
        _ = ResolveProjectionSideConstant(request.Direction);
        if (string.IsNullOrWhiteSpace(request.ShapeType))
            throw new ArgumentException("ShapeType is required (Circle, Rectangle, Polygon, or Spline).", nameof(request));

        if (request.ShapeType.Equals("Circle", StringComparison.OrdinalIgnoreCase))
        {
            if (!request.DiameterMm.HasValue || !double.IsFinite(request.DiameterMm.Value) || request.DiameterMm.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(request), "Circle projection requires a finite positive DiameterMm.");
        }
        else if (request.ShapeType.Equals("Rectangle", StringComparison.OrdinalIgnoreCase))
        {
            if (!request.WidthMm.HasValue || !double.IsFinite(request.WidthMm.Value) || request.WidthMm.Value <= 0 ||
                !request.DepthMm.HasValue || !double.IsFinite(request.DepthMm.Value) || request.DepthMm.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(request), "Rectangle projection requires finite positive WidthMm and DepthMm.");
        }
        else if (request.ShapeType.Equals("Polygon", StringComparison.OrdinalIgnoreCase))
        {
            if (request.PolygonPointsMm is null || request.PolygonPointsMm.Count < 3)
                throw new ArgumentException("Polygon projection requires at least 3 PolygonPointsMm.", nameof(request));
            _ = SketchProfileBuilder.PrepareClosedPolygonMm(request.PolygonPointsMm);
        }
        else if (request.ShapeType.Equals("Spline", StringComparison.OrdinalIgnoreCase))
        {
            if (request.PolygonPointsMm is null || request.PolygonPointsMm.Count < 4)
                throw new ArgumentException("Spline projection requires at least 4 PolygonPointsMm.", nameof(request));
            _ = SketchProfileBuilder.PrepareClosedBSplineCoordsM(request.PolygonPointsMm);
        }
        else
        {
            throw new ArgumentException($"Unsupported ShapeType '{request.ShapeType}'. Expected Circle, Rectangle, Polygon, or Spline.", nameof(request));
        }
    }

    private (dynamic ProjSurf, int ConstructionIndex, dynamic Profile) CreateProjectionSurfaceOnSta(object docObj, ProjectCurveToFaceRequest request)
    {
        dynamic doc = docObj;
        int sideConst = ResolveProjectionSideConstant(request.Direction);
        dynamic refPlane = ReferenceResolver.ResolveRefPlane(doc, request.SketchPlane, request.PlaneOffsetMm);
        var builder = SketchProfileBuilder.Begin(doc, refPlane, _logger);

        if (request.ShapeType.Equals("Circle", StringComparison.OrdinalIgnoreCase))
            builder.AddCircle(request.CenterXMm, request.CenterYMm, request.DiameterMm!.Value);
        else if (request.ShapeType.Equals("Rectangle", StringComparison.OrdinalIgnoreCase))
            builder.AddRectangle(request.CenterXMm, request.CenterYMm, request.WidthMm!.Value, request.DepthMm!.Value);
        else if (request.ShapeType.Equals("Spline", StringComparison.OrdinalIgnoreCase))
            builder.AddClosedBSpline(request.PolygonPointsMm!);
        else
            builder.AddClosedPolygon(request.PolygonPointsMm!);

        var built = builder.CompleteClosed("ProjectCurveSketch");
        dynamic? surf = null;
        try
        {
            int beforeConsts = (int)doc.Constructions.Count;
            surf = ComInterop.InvokeByRef(
                (object)doc.Constructions.ExtrudedSurfaces,
                "AddFinite",
                [1],
                _logger,
                1,
                ComInterop.ToDispatchArray((object)built.Profile),
                sideConst,
                SeConstants.MmToM(request.ProjectionDepthMm),
                false);
            if (surf is null)
                throw new InvalidOperationException("Solid Edge ExtrudedSurfaces.AddFinite returned null for projection surface.");

            ReferenceResolver.ValidateFeatureStatus(surf, "ProjectionSurface");
            int afterConsts = (int)doc.Constructions.Count;
            if (afterConsts <= beforeConsts)
                throw new InvalidOperationException("Projection surface did not register in doc.Constructions.");

            return (surf, afterConsts, built.Profile);
        }
        catch
        {
            if (surf is not null) { try { surf.Delete(); } catch { /* rollback */ } }
            try { ((dynamic)built.Profile).Parent.Delete(); } catch { /* rollback */ }
            throw;
        }
    }
}
