using CadMcp.Core.Models;
using CadMcp.SolidEdge.Interop;
using CadMcp.SolidEdge.Resolution;
using Microsoft.Extensions.Logging;

namespace CadMcp.SolidEdge;

public sealed partial class SolidEdgeBackend
{
    // === Tier 6 (#2): Surface Editing & 3D Construction Curves ===

    public Task<OperationResult> ExtendSurfaceAsync(ExtendSurfaceRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            ArgumentNullException.ThrowIfNull(request);
            if (request.ConstructionIndex < 1)
                throw new ArgumentOutOfRangeException(nameof(request), "ConstructionIndex must be >= 1.");
            if (request.EdgeIndices is null || request.EdgeIndices.Count == 0)
                throw new ArgumentException("ExtendSurface requires at least one 1-based edge index.", nameof(request));
            if (request.EdgeIndices.Any(idx => idx < 1))
                throw new ArgumentOutOfRangeException(nameof(request), "All edge indices must be >= 1.");
            if (request.EdgeIndices.Distinct().Count() != request.EdgeIndices.Count)
                throw new ArgumentException("EdgeIndices must be distinct.", nameof(request));
            if (!double.IsFinite(request.ExtensionDistanceMm) || request.ExtensionDistanceMm <= 0)
                throw new ArgumentOutOfRangeException(nameof(request), "ExtensionDistanceMm must be a finite positive number.");
            if (!Enum.IsDefined(request.ExtensionType))
                throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported ExtendSurfaceType '{request.ExtensionType}'.");

            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "ExtendSurface",
                SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument,
                SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            ReferenceResolver.EnsureOrderedMode(doc);

            dynamic constructions = doc.Constructions;
            int totalC = (int)constructions.Count;
            if (request.ConstructionIndex > totalC)
                throw new ArgumentOutOfRangeException(nameof(request), $"ConstructionIndex {request.ConstructionIndex} is out of range (1..{totalC}).");

            dynamic cm = constructions.Item(request.ConstructionIndex);
            double areaBeforeMm2 = ComputeBodyFaceAreaMm2(cm.Body);

            dynamic bodyEdges = cm.Body.Edges(SeConstants.IgQueryAll);
            int edgeCount = (int)bodyEdges.Count;
            var edges = new object[request.EdgeIndices.Count];
            for (int i = 0; i < request.EdgeIndices.Count; i++)
            {
                int idx = request.EdgeIndices[i];
                if (idx > edgeCount)
                    throw new ArgumentOutOfRangeException(nameof(request), $"Edge index {idx} is out of range (1..{edgeCount}) on construction #{request.ConstructionIndex}.");
                edges[i] = (object)bodyEdges.Item(idx);
            }

            int extTypeConst = request.ExtensionType switch
            {
                ExtendSurfaceType.Natural => SeConstants.IgESNatural,
                ExtendSurfaceType.Linear => SeConstants.IgESLinear,
                ExtendSurfaceType.LinearTangentContinuous => SeConstants.IgESLinearTangentContinuous,
                ExtendSurfaceType.LinearCurvatureContinuous => SeConstants.IgESLinearCurvatureContinuous,
                ExtendSurfaceType.Reflective => SeConstants.IgESReflective,
                ExtendSurfaceType.ConstantRadiusArc => SeConstants.IgESConstantRadiusArc,
                _ => throw new ArgumentOutOfRangeException(nameof(request))
            };

            dynamic extSurfs = cm.ExtendSurfaces;
            int beforeExtCount = Convert.ToInt32(extSurfs.Count);
            dynamic? ext = ComInterop.InvokeByRef(
                (object)extSurfs,
                "AddEx",
                [1],
                _logger,
                edges.Length,
                ComInterop.ToDispatchArray(edges),
                SeConstants.MmToM(request.ExtensionDistanceMm),
                extTypeConst);
            if (ext is null)
                throw new InvalidOperationException("Solid Edge failed to extend the construction surface.");

            ReferenceResolver.ValidateFeatureStatus(ext, "ExtendSurface");
            int afterExtCount = Convert.ToInt32(extSurfs.Count);
            if (afterExtCount <= beforeExtCount)
                throw new InvalidOperationException($"ExtendSurfaces.AddEx did not register a new feature (count remained {afterExtCount}).");

            double areaAfterMm2 = ComputeBodyFaceAreaMm2(cm.Body);
            double areaDeltaMm2 = Math.Round(areaAfterMm2 - areaBeforeMm2, 4);
            if (areaDeltaMm2 <= 0)
                throw new InvalidOperationException($"ExtendSurfaces.AddEx did not increase surface area on construction #{request.ConstructionIndex} (before={areaBeforeMm2:F2} mm², after={areaAfterMm2:F2} mm²).");
            ReferenceResolver.FitActiveView(doc);

            return new OperationResult(
                true,
                $"Extended construction surface #{request.ConstructionIndex} ({edges.Length} edge(s) by {request.ExtensionDistanceMm:F2} mm, {request.ExtensionType}; area +{areaDeltaMm2:F2} mm²).",
                ComInterop.TryGetName(ext, $"ExtendSurface_{afterExtCount}"),
                new { ConstructionIndex = request.ConstructionIndex, AreaBeforeMm2 = Math.Round(areaBeforeMm2, 4), AreaAfterMm2 = Math.Round(areaAfterMm2, 4), AreaDeltaMm2 = areaDeltaMm2 });
        }, ct);

    public Task<OperationResult> IntersectSurfacesAsync(IntersectSurfacesRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            ArgumentNullException.ThrowIfNull(request);
            if (request.ConstructionIndices is null || request.ConstructionIndices.Count < 2)
                throw new ArgumentException("IntersectSurfaces requires at least 2 construction surface indices.", nameof(request));
            if (request.ConstructionIndices.Any(idx => idx < 1))
                throw new ArgumentOutOfRangeException(nameof(request), "All construction indices must be >= 1.");
            if (request.ConstructionIndices.Distinct().Count() != request.ConstructionIndices.Count)
                throw new ArgumentException("ConstructionIndices must be distinct.", nameof(request));
            if (!double.IsFinite(request.StitchToleranceMm) || request.StitchToleranceMm <= 0)
                throw new ArgumentOutOfRangeException(nameof(request), "StitchToleranceMm must be a finite positive number.");

            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "IntersectSurfaces",
                SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument,
                SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            ReferenceResolver.EnsureOrderedMode(doc);

            dynamic constructions = doc.Constructions;
            int totalC = (int)constructions.Count;
            var bodies = new object[request.ConstructionIndices.Count];
            dynamic? primaryCm = null;
            for (int i = 0; i < request.ConstructionIndices.Count; i++)
            {
                int idx = request.ConstructionIndices[i];
                if (idx > totalC)
                    throw new ArgumentOutOfRangeException(nameof(request), $"Construction index {idx} is out of range (1..{totalC}).");
                dynamic cm = constructions.Item(idx);
                primaryCm ??= cm;
                bodies[i] = (object)cm.Body;
            }

            int beforeCount = (int)primaryCm!.IntersectSurfaces.Count;
            dynamic? feat = ComInterop.InvokeByRef(
                (object)primaryCm.IntersectSurfaces,
                "AddByAutoTrim",
                [1],
                _logger,
                bodies.Length,
                ComInterop.ToDispatchArray(bodies),
                request.Invert,
                request.StitchBodies,
                request.HealBodies,
                SeConstants.MmToM(request.StitchToleranceMm));
            if (feat is null)
                throw new InvalidOperationException("Solid Edge failed to intersect construction surfaces.");

            ReferenceResolver.ValidateFeatureStatus(feat, "IntersectSurfaces");
            int afterCount = (int)primaryCm.IntersectSurfaces.Count;
            if (afterCount <= beforeCount)
                throw new InvalidOperationException($"IntersectSurfaces.AddByAutoTrim did not register a feature (count remained {afterCount}).");

            ReferenceResolver.FitActiveView(doc);
            return new OperationResult(
                true,
                $"Intersected {bodies.Length} construction surface(s) (AutoTrim, Stitch={request.StitchBodies}, Heal={request.HealBodies}).",
                ComInterop.TryGetName(feat, $"IntersectSurface_{afterCount}"),
                new { ConstructionIndices = request.ConstructionIndices, IntersectCount = afterCount });
        }, ct);

    public Task<OperationResult> SplitCurveAsync(SplitCurveRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            ArgumentNullException.ThrowIfNull(request);
            if (request.ConstructionIndex < 1)
                throw new ArgumentOutOfRangeException(nameof(request), "ConstructionIndex must be >= 1.");
            if (request.EdgeIndex < 1)
                throw new ArgumentOutOfRangeException(nameof(request), "EdgeIndex must be >= 1.");
            if (!double.IsFinite(request.PlaneOffsetMm))
                throw new ArgumentOutOfRangeException(nameof(request), "PlaneOffsetMm must be a finite number.");

            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "SplitCurve",
                SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument,
                SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            ReferenceResolver.EnsureOrderedMode(doc);

            dynamic constructions = doc.Constructions;
            int totalC = (int)constructions.Count;
            if (request.ConstructionIndex > totalC)
                throw new ArgumentOutOfRangeException(nameof(request), $"ConstructionIndex {request.ConstructionIndex} is out of range (1..{totalC}).");

            dynamic cm = constructions.Item(request.ConstructionIndex);
            dynamic edges = cm.Body.Edges(SeConstants.IgQueryAll);
            int beforeEdges = (int)edges.Count;
            if (request.EdgeIndex > beforeEdges)
                throw new ArgumentOutOfRangeException(nameof(request), $"EdgeIndex {request.EdgeIndex} is out of range (1..{beforeEdges}) on construction #{request.ConstructionIndex}.");

            dynamic targetEdge = edges.Item(request.EdgeIndex);
            dynamic cutPlane = ReferenceResolver.ResolveRefPlane(doc, request.CuttingPlane, request.PlaneOffsetMm);

            int beforeSplitCount = (int)cm.SplitCurves.Count;
            dynamic? feat = ComInterop.InvokeByRef(
                (object)cm.SplitCurves,
                "Add",
                [1, 3],
                _logger,
                1,
                ComInterop.ToDispatchArray((object)targetEdge),
                1,
                ComInterop.ToDispatchArray((object)cutPlane));
            if (feat is null)
                throw new InvalidOperationException("Solid Edge failed to split the construction curve.");

            ReferenceResolver.ValidateFeatureStatus(feat, "SplitCurve");
            int afterSplitCount = (int)cm.SplitCurves.Count;
            int afterEdges = (int)cm.Body.Edges(SeConstants.IgQueryAll).Count;
            if (afterSplitCount <= beforeSplitCount || afterEdges <= beforeEdges)
                throw new InvalidOperationException($"SplitCurves.Add did not split edge #{request.EdgeIndex} (edges remained {afterEdges}; ensure the cutting plane intersects the curve).");

            ReferenceResolver.FitActiveView(doc);
            return new OperationResult(
                true,
                $"Split construction curve #{request.ConstructionIndex} edge #{request.EdgeIndex} ({beforeEdges} -> {afterEdges} edge(s)).",
                ComInterop.TryGetName(feat, $"SplitCurve_{afterSplitCount}"),
                new { ConstructionIndex = request.ConstructionIndex, EdgesBefore = beforeEdges, EdgesAfter = afterEdges });
        }, ct);

    public Task<OperationResult> CreateIntersectionCurveAsync(IntersectionCurveRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            ArgumentNullException.ThrowIfNull(request);
            if (request.Construction1Index < 1 || request.Construction2Index < 1)
                throw new ArgumentOutOfRangeException(nameof(request), "Construction indices must be >= 1.");
            if (request.Face1Index < 1 || request.Face2Index < 1)
                throw new ArgumentOutOfRangeException(nameof(request), "Face indices must be >= 1.");
            if (request.Construction1Index == request.Construction2Index && request.Face1Index == request.Face2Index)
                throw new ArgumentException("Cannot intersect a surface face with itself.", nameof(request));

            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "CreateIntersectionCurve",
                SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument,
                SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            ReferenceResolver.EnsureOrderedMode(doc);

            dynamic constructions = doc.Constructions;
            int totalC = (int)constructions.Count;
            if (request.Construction1Index > totalC)
                throw new ArgumentOutOfRangeException(nameof(request), $"Construction1Index {request.Construction1Index} is out of range (1..{totalC}).");
            if (request.Construction2Index > totalC)
                throw new ArgumentOutOfRangeException(nameof(request), $"Construction2Index {request.Construction2Index} is out of range (1..{totalC}).");

            dynamic f1Coll = constructions.Item(request.Construction1Index).Body.Faces(SeConstants.IgQueryAll);
            dynamic f2Coll = constructions.Item(request.Construction2Index).Body.Faces(SeConstants.IgQueryAll);
            if (request.Face1Index > (int)f1Coll.Count)
                throw new ArgumentOutOfRangeException(nameof(request), $"Face1Index {request.Face1Index} is out of range (1..{(int)f1Coll.Count}).");
            if (request.Face2Index > (int)f2Coll.Count)
                throw new ArgumentOutOfRangeException(nameof(request), $"Face2Index {request.Face2Index} is out of range (1..{(int)f2Coll.Count}).");

            dynamic face1 = f1Coll.Item(request.Face1Index);
            dynamic face2 = f2Coll.Item(request.Face2Index);

            int beforeCount = (int)constructions.IntersectionCurves.Count;
            dynamic? feat = constructions.IntersectionCurves.Add(face1, face2);
            if (feat is null)
                throw new InvalidOperationException("Solid Edge failed to create the 3D intersection curve.");

            ReferenceResolver.ValidateFeatureStatus(feat, "IntersectionCurve");
            int afterCount = (int)constructions.IntersectionCurves.Count;
            if (afterCount <= beforeCount)
                throw new InvalidOperationException($"IntersectionCurves.Add did not add a curve (count remained {afterCount}).");

            int newConstIdx = (int)constructions.Count;
            ReferenceResolver.FitActiveView(doc);
            return new OperationResult(
                true,
                $"Created 3D intersection curve between construction #{request.Construction1Index} face #{request.Face1Index} and construction #{request.Construction2Index} face #{request.Face2Index}.",
                ComInterop.TryGetName(feat, $"IntersectionCurve_{afterCount}"),
                new { CurveIndex = afterCount, ConstructionIndex = newConstIdx });
        }, ct);

    public Task<OperationResult> CreateDerivedCurveAsync(DerivedCurveRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            ArgumentNullException.ThrowIfNull(request);
            if (request.EdgeIndices is null || request.EdgeIndices.Count == 0)
                throw new ArgumentException("CreateDerivedCurve requires at least one 1-based edge index.", nameof(request));
            if (request.EdgeIndices.Any(idx => idx < 1))
                throw new ArgumentOutOfRangeException(nameof(request), "All edge indices must be >= 1.");
            if (request.EdgeIndices.Distinct().Count() != request.EdgeIndices.Count)
                throw new ArgumentException("EdgeIndices must be distinct.", nameof(request));
            if (!Enum.IsDefined(request.CurveType))
                throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported DerivedCurveType '{request.CurveType}'.");
            if (request.ConstructionIndex.HasValue && request.ConstructionIndex.Value < 1)
                throw new ArgumentOutOfRangeException(nameof(request), "ConstructionIndex must be >= 1 when specified.");

            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "CreateDerivedCurve",
                SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument,
                SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            ReferenceResolver.EnsureOrderedMode(doc);

            dynamic sourceBody;
            if (request.ConstructionIndex.HasValue)
            {
                int totalC = (int)doc.Constructions.Count;
                if (request.ConstructionIndex.Value > totalC)
                    throw new ArgumentOutOfRangeException(nameof(request), $"ConstructionIndex {request.ConstructionIndex.Value} is out of range (1..{totalC}).");
                sourceBody = doc.Constructions.Item(request.ConstructionIndex.Value).Body;
            }
            else
            {
                sourceBody = ReferenceResolver.GetPrimaryModel(doc, requireBody: true).Body;
            }

            dynamic allEdges = sourceBody.Edges(SeConstants.IgQueryAll);
            int edgeCount = (int)allEdges.Count;
            var selected = new object[request.EdgeIndices.Count];
            for (int i = 0; i < request.EdgeIndices.Count; i++)
            {
                int idx = request.EdgeIndices[i];
                if (idx > edgeCount)
                    throw new ArgumentOutOfRangeException(nameof(request), $"Edge index {idx} is out of range (1..{edgeCount}).");
                selected[i] = (object)allEdges.Item(idx);
            }

            int typeConst = request.CurveType == DerivedCurveType.Composite
                ? SeConstants.IgDCComposite
                : SeConstants.IgDCCurve;

            int beforeCount = (int)doc.Constructions.DerivedCurves.Count;
            dynamic? feat = ComInterop.InvokeByRef(
                (object)doc.Constructions.DerivedCurves,
                "Add",
                [1],
                _logger,
                selected.Length,
                ComInterop.ToDispatchArray(selected),
                typeConst);
            if (feat is null)
                throw new InvalidOperationException("Solid Edge failed to create the derived 3D curve.");

            ReferenceResolver.ValidateFeatureStatus(feat, "DerivedCurve");
            int afterCount = (int)doc.Constructions.DerivedCurves.Count;
            if (afterCount <= beforeCount)
                throw new InvalidOperationException($"DerivedCurves.Add did not add a curve (count remained {afterCount}).");

            int newConstIdx = (int)doc.Constructions.Count;
            ReferenceResolver.FitActiveView(doc);
            return new OperationResult(
                true,
                $"Created 3D DerivedCurve ({request.CurveType}) from {selected.Length} edge(s).",
                ComInterop.TryGetName(feat, $"DerivedCurve_{afterCount}"),
                new { CurveIndex = afterCount, ConstructionIndex = newConstIdx });
        }, ct);

    public Task<OperationResult> CreateCrossCurveAsync(CrossCurveRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            ArgumentNullException.ThrowIfNull(request);
            ValidateOpenPolyline(request.Profile1PointsMm, nameof(request.Profile1PointsMm));
            ValidateOpenPolyline(request.Profile2PointsMm, nameof(request.Profile2PointsMm));
            if (!double.IsFinite(request.Plane1OffsetMm) || !double.IsFinite(request.Plane2OffsetMm))
                throw new ArgumentOutOfRangeException(nameof(request), "Plane offsets must be finite numbers.");

            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "CreateCrossCurve",
                SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument,
                SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            ReferenceResolver.EnsureOrderedMode(doc);

            dynamic rp1 = ReferenceResolver.ResolveRefPlane(doc, request.Plane1, request.Plane1OffsetMm);
            dynamic rp2 = ReferenceResolver.ResolveRefPlane(doc, request.Plane2, request.Plane2OffsetMm);

            dynamic? sk1 = null;
            dynamic? sk2 = null;
            try
            {
                (sk1, dynamic prof1) = CreateOpenSketchProfile((object)doc, (object)rp1, request.Profile1PointsMm);
                (sk2, dynamic prof2) = CreateOpenSketchProfile((object)doc, (object)rp2, request.Profile2PointsMm);

                int beforeCount = (int)doc.Constructions.CrossCurves.Count;
                dynamic? feat = ComInterop.InvokeByRef(
                    (object)doc.Constructions.CrossCurves,
                    "Add",
                    [1, 3],
                    _logger,
                    1,
                    ComInterop.ToDispatchArray((object)prof1),
                    1,
                    ComInterop.ToDispatchArray((object)prof2));
                if (feat is null)
                    throw new InvalidOperationException("Solid Edge failed to create the 3D cross curve.");

                ReferenceResolver.ValidateFeatureStatus(feat, "CrossCurve");
                int afterCount = (int)doc.Constructions.CrossCurves.Count;
                if (afterCount <= beforeCount)
                    throw new InvalidOperationException($"CrossCurves.Add did not add a curve (count remained {afterCount}).");

                int newConstIdx = (int)doc.Constructions.Count;
                ReferenceResolver.FitActiveView(doc);
                return new OperationResult(
                    true,
                    $"Created 3D CrossCurve intersecting two orthogonal 2D sketch profiles ({request.Profile1PointsMm.Count} & {request.Profile2PointsMm.Count} pts).",
                    ComInterop.TryGetName(feat, $"CrossCurve_{afterCount}"),
                    new { CurveIndex = afterCount, ConstructionIndex = newConstIdx });
            }
            catch
            {
                if (sk2 is not null) try { sk2.Delete(); } catch (Exception ex) { _logger.LogWarning(ex, "Could not delete orphan CrossCurve sketch #2."); }
                if (sk1 is not null) try { sk1.Delete(); } catch (Exception ex) { _logger.LogWarning(ex, "Could not delete orphan CrossCurve sketch #1."); }
                throw;
            }
        }, ct);

    public Task<OperationResult> CreateIsoclineCurveAsync(IsoclineCurveRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            ArgumentNullException.ThrowIfNull(request);
            if (request.FaceIndices is null || request.FaceIndices.Count == 0)
                throw new ArgumentException("CreateIsoclineCurve requires at least one 1-based face index.", nameof(request));
            if (request.FaceIndices.Any(idx => idx < 1))
                throw new ArgumentOutOfRangeException(nameof(request), "All face indices must be >= 1.");
            if (request.FaceIndices.Distinct().Count() != request.FaceIndices.Count)
                throw new ArgumentException("FaceIndices must be distinct.", nameof(request));
            if (!double.IsFinite(request.AngleDeg) || request.AngleDeg <= -90.0 || request.AngleDeg >= 90.0)
                throw new ArgumentOutOfRangeException(nameof(request), "AngleDeg must be finite and strictly between -90 and +90 degrees.");
            if (!double.IsFinite(request.PlaneOffsetMm))
                throw new ArgumentOutOfRangeException(nameof(request), "PlaneOffsetMm must be a finite number.");
            if (!Enum.IsDefined(request.Direction))
                throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported IsoclineDirection '{request.Direction}'.");

            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "CreateIsoclineCurve",
                SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument,
                SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            ReferenceResolver.EnsureOrderedMode(doc);

            dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);
            dynamic allFaces = model.Body.Faces(SeConstants.IgQueryAll);
            int faceCount = (int)allFaces.Count;
            var faces = new object[request.FaceIndices.Count];
            for (int i = 0; i < request.FaceIndices.Count; i++)
            {
                int idx = request.FaceIndices[i];
                if (idx > faceCount)
                    throw new ArgumentOutOfRangeException(nameof(request), $"Face index {idx} is out of range (1..{faceCount}).");
                faces[i] = (object)allFaces.Item(idx);
            }

            dynamic refPlane = ReferenceResolver.ResolveRefPlane(doc, request.ReferencePlane, request.PlaneOffsetMm);
            int dirConst = request.Direction == IsoclineDirection.Left
                ? SeConstants.IgIsoclineLeft
                : SeConstants.IgIsoclineRight;

            int beforeCount = (int)doc.Constructions.IsoclineCurves.Count;
            dynamic? feat = ComInterop.InvokeByRef(
                (object)doc.Constructions.IsoclineCurves,
                "Add",
                [1],
                _logger,
                faces.Length,
                ComInterop.ToDispatchArray(faces),
                (object)refPlane,
                dirConst,
                SeConstants.DegToRad(request.AngleDeg));
            if (feat is null)
                throw new InvalidOperationException("Solid Edge failed to create the 3D isocline curve.");

            ReferenceResolver.ValidateFeatureStatus(feat, "IsoclineCurve");
            int afterCount = (int)doc.Constructions.IsoclineCurves.Count;
            if (afterCount <= beforeCount)
                throw new InvalidOperationException($"IsoclineCurves.Add did not add a curve (count remained {afterCount}).");

            int newConstIdx = (int)doc.Constructions.Count;
            ReferenceResolver.FitActiveView(doc);
            return new OperationResult(
                true,
                $"Created 3D IsoclineCurve at {request.AngleDeg:F2} deg ({request.Direction}) across {faces.Length} face(s).",
                ComInterop.TryGetName(feat, $"IsoclineCurve_{afterCount}"),
                new { CurveIndex = afterCount, ConstructionIndex = newConstIdx });
        }, ct);

    private double ComputeBodyFaceAreaMm2(dynamic body)
    {
        double totalM2 = 0;
        dynamic faces = body.Faces(SeConstants.IgQueryAll);
        int count = (int)faces.Count;
        for (int i = 1; i <= count; i++)
        {
            try { totalM2 += Convert.ToDouble(faces.Item(i).Area); }
            catch (Exception ex) { _logger.LogDebug(ex, "Could not read Face.Area on face #{Index}.", i); }
        }
        return totalM2 * 1_000_000.0;
    }

    private static void ValidateOpenPolyline(IReadOnlyList<Point2D>? pts, string paramName)
    {
        if (pts is null || pts.Count < 2)
            throw new ArgumentException($"{paramName} requires at least 2 points.", paramName);
        for (int i = 0; i < pts.Count; i++)
        {
            if (pts[i] is null || !double.IsFinite(pts[i].X) || !double.IsFinite(pts[i].Y))
                throw new ArgumentOutOfRangeException(paramName, $"Point at index {i} must have finite coordinates.");
        }
        for (int i = 0; i < pts.Count - 1; i++)
        {
            if (double.Hypot(pts[i + 1].X - pts[i].X, pts[i + 1].Y - pts[i].Y) < 1e-4)
                throw new ArgumentException($"Segment {i} in {paramName} has zero length.", paramName);
        }
    }

    private (object Sketch, object Profile) CreateOpenSketchProfile(object docObj, object refPlaneObj, IReadOnlyList<Point2D> pts)
    {
        dynamic doc = docObj;
        dynamic sketch = doc.Sketches.Add();
        dynamic profile = sketch.Profiles.Add(refPlaneObj);
        dynamic? prevLine = null;
        for (int i = 0; i < pts.Count - 1; i++)
        {
            dynamic line = profile.Lines2d.AddBy2Points(
                SeConstants.MmToM(pts[i].X), SeConstants.MmToM(pts[i].Y),
                SeConstants.MmToM(pts[i + 1].X), SeConstants.MmToM(pts[i + 1].Y));
            if (prevLine is not null)
                profile.Relations2d.AddKeypoint(prevLine, SeConstants.IgLineEnd, line, SeConstants.IgLineStart);
            prevLine = line;
        }
        int endStatus = Convert.ToInt32(profile.End(SeConstants.IgProfileOpen));
        if (endStatus != 0)
            _logger.LogDebug("Open sketch profile.End(IgProfileOpen) returned status {Status}.", endStatus);
        return ((object)sketch, (object)profile);
    }
}
