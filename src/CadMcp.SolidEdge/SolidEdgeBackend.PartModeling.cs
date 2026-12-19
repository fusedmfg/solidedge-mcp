using CadMcp.Core.Engineering;
using CadMcp.Core.Models;
using CadMcp.SolidEdge.Interop;
using CadMcp.SolidEdge.Resolution;
using CadMcp.SolidEdge.Sketching;
using CadMcp.SolidEdge.Topology;
using Microsoft.Extensions.Logging;

namespace CadMcp.SolidEdge;

public sealed partial class SolidEdgeBackend
{
    public Task<OperationResult> ExtrudeBoxAsync(ExtrudeBoxRequest request, CancellationToken ct = default)
    {
        double hw = request.WidthMm / 2.0;
        double hd = request.DepthMm / 2.0;
        var pts = new List<Point2D>
        {
            new(request.CenterXMm - hw, request.CenterYMm - hd),
            new(request.CenterXMm + hw, request.CenterYMm - hd),
            new(request.CenterXMm + hw, request.CenterYMm + hd),
            new(request.CenterXMm - hw, request.CenterYMm + hd)
        };
        return ExtrudePolygonAsync(
            new SketchPolygonRequest(request.Plane, request.PlaneOffsetMm, pts),
            request.HeightMm, request.Direction, request.IsCutout, ct);
    }

    public Task<OperationResult> ExtrudeCylinderAsync(ExtrudeCylinderRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "ExtrudeCylinder", SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument, SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            ReferenceResolver.EnsureOrderedMode(doc);
            dynamic refPlane = ReferenceResolver.ResolveRefPlane(doc, request.Plane, request.PlaneOffsetMm);

            var built = SketchProfileBuilder.Begin(doc, refPlane, _logger)
                .AddCircle(request.CenterXMm, request.CenterYMm, request.DiameterMm)
                .CompleteClosed("Circle");

            string featName = ExtrudeProfileInternal(doc, built.Profile, request.HeightMm, request.Direction, request.IsCutout);
            built.Hide();
            ReferenceResolver.FitActiveView(doc);

            return new OperationResult(
                true,
                $"{(request.IsCutout ? "Cut" : "Extruded")} Ø{request.DiameterMm:F2} mm × {request.HeightMm:F2} mm cylinder.",
                featName);
        }, ct);

    public Task<OperationResult> ExtrudePolygonAsync(
        SketchPolygonRequest sketch,
        double depthMm,
        ExtrudeDirection direction = ExtrudeDirection.Positive,
        bool isCutout = false,
        CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (!sketch.Closed)
                throw new ArgumentException("ExtrudePolygonAsync requires a closed polygon (Closed=true).", nameof(sketch));

            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "ExtrudePolygon", SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument, SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            ReferenceResolver.EnsureOrderedMode(doc);
            dynamic refPlane = ReferenceResolver.ResolveRefPlane(doc, sketch.Plane, sketch.PlaneOffsetMm);

            var built = SketchProfileBuilder.Begin(doc, refPlane, _logger)
                .AddClosedPolygon(sketch.PointsMm)
                .CompleteClosed("Polygon");

            string featName = ExtrudeProfileInternal(doc, built.Profile, depthMm, direction, isCutout);
            built.Hide();
            ReferenceResolver.FitActiveView(doc);

            return new OperationResult(
                true,
                $"{(isCutout ? "Cut" : "Extruded")} {sketch.PointsMm.Count}-point polygon by {depthMm:F2} mm.",
                featName);
        }, ct);

    public Task<OperationResult> RevolveProfileAsync(RevolveProfileRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "RevolveProfile", SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument, SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            ReferenceResolver.EnsureOrderedMode(doc);
            dynamic refPlane = ReferenceResolver.ResolveRefPlane(doc, request.EffectivePlane, 0);

            var built = SketchProfileBuilder.Begin(doc, refPlane, _logger)
                .AddClosedPolygon(request.ProfilePointsMm)
                .AddAxisOfRevolution(request.AxisStartMm, request.AxisEndMm)
                .CompleteClosed("Revolve");

            double angleRad = SeConstants.DegToRad(request.AngleDegrees);
            string featName;
            if ((int)doc.Models.Count == 0 || IsPendingNewBody(doc))
            {
                if (request.IsCutout)
                    throw new InvalidOperationException("Cannot create a revolved cutout on an empty part or pending new body.");
                var profiles = ComInterop.ToDispatchArray((object)built.Profile);
                dynamic model = ComInterop.InvokeByRef((object)doc.Models, "AddFiniteRevolvedProtrusion", [1], _logger,
                    1, profiles, (object)built.RefAxis!, SeConstants.IgRight, angleRad)!;
                ReferenceResolver.ValidateBaseModel(model, "RevolvedProtrusion");
                ClearPendingNewBody(doc);
                featName = ComInterop.TryGetName(model, "RevolvedProtrusion1");
            }
            else
            {
                dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: false);
                dynamic feat = request.IsCutout
                    ? model.RevolvedCutouts.AddFinite(built.Profile, built.RefAxis, SeConstants.IgLeft, SeConstants.IgRight, angleRad)
                    : model.RevolvedProtrusions.AddFinite(built.Profile, built.RefAxis, SeConstants.IgRight, SeConstants.IgRight, angleRad);
                ReferenceResolver.ValidateFeatureStatus(feat, request.IsCutout ? "RevolvedCutout" : "RevolvedProtrusion");
                featName = ComInterop.TryGetName(feat, "RevolvedFeature");
            }

            built.Hide();
            ReferenceResolver.FitActiveView(doc);
            return new OperationResult(true, $"Created {request.AngleDegrees:F1}° revolved {(request.IsCutout ? "cutout" : "protrusion")}.", featName);
        }, ct);

    public Task<OperationResult> CreateHoleAsync(HoleRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            int holeSide = request.Direction switch
            {
                ExtrudeDirection.Positive => SeConstants.IgRight,
                ExtrudeDirection.Negative => SeConstants.IgLeft,
                _ => throw new ArgumentException("Hole direction must be 'Positive' or 'Negative' (Solid Edge holes do not support Symmetric extent).", nameof(request))
            };

            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "CreateHole", SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument, SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            EnsureNoPendingNewBody(doc, nameof(CreateHoleAsync));
            ReferenceResolver.EnsureOrderedMode(doc);
            dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);
            dynamic refPlane = ReferenceResolver.ResolveRefPlane(doc, request.Plane, request.PlaneOffsetMm);

            var built = SketchProfileBuilder.Begin(doc, refPlane, _logger)
                .AddHolePoint(request.CenterXMm, request.CenterYMm)
                .CompleteWithoutEnd();

            int holeType = SeConstants.IgRegularHole;
            double diaMm = request.DiameterMm;
            object cbDia = Type.Missing, cbDepth = Type.Missing;
            object csDia = Type.Missing, csAngle = Type.Missing;
            object threadDesc = Type.Missing, threadMinor = Type.Missing;

            string? seThreadKey = null;
            if (!string.IsNullOrWhiteSpace(request.ThreadDesignation))
            {
                var spec = ThreadCatalog.Resolve(request.ThreadDesignation);
                holeType = SeConstants.IgTappedHole;
                diaMm = spec.MajorDiameterMm;
                threadMinor = SeConstants.MmToM(spec.RecommendedTapDrillMm);
                // Prefer canonical Solid Edge hole-table key (e.g. "M6" for "M6x1.0") so blind tapped holes < M9 resolve.
                seThreadKey = spec.SolidEdgeThreadSize;
                threadDesc = seThreadKey;
            }
            else if (request.CounterboreDiameterMm is > 0 && request.CounterboreDepthMm is > 0)
            {
                holeType = SeConstants.IgCounterboreHole;
                cbDia = SeConstants.MmToM(request.CounterboreDiameterMm.Value);
                cbDepth = SeConstants.MmToM(request.CounterboreDepthMm.Value);
            }
            else if (request.CountersinkDiameterMm is > 0)
            {
                holeType = SeConstants.IgCountersinkHole;
                csDia = SeConstants.MmToM(request.CountersinkDiameterMm.Value);
                csAngle = SeConstants.DegToRad(request.CountersinkAngleDeg ?? 90.0);
            }

            dynamic holeData = ComInterop.Invoke((object)doc.HoleDataCollection, "Add", _logger,
                holeType, SeConstants.MmToM(diaMm), cbDia, cbDepth, csDia, csAngle,
                Type.Missing, Type.Missing, Type.Missing, Type.Missing,
                threadMinor, Type.Missing,
                request.ThroughAll ? Type.Missing : SeConstants.MmToM(request.DepthMm),
                Type.Missing, Type.Missing, Type.Missing, Type.Missing, Type.Missing, Type.Missing,
                threadDesc, true)!;

            if (holeType == SeConstants.IgTappedHole && !string.IsNullOrWhiteSpace(seThreadKey))
            {
                // Populate Solid Edge's internal thread table entry when recognized by the active template's
                // hole table (e.g. "M5" in ISO Metric). If unrecognized (e.g. ANSI thread in a Metric template),
                // Solid Edge zeroes HoleDiameter and corrupts the HoleData record, so recreate cleanly without it.
                ComInterop.TrySetProperty((object)holeData, "ThreadDataByDescription", seThreadKey);
                bool matched = false;
                try { matched = Convert.ToDouble(holeData.HoleDiameter) > 0; }
                catch (Exception ex) { _logger.LogDebug(ex, "Could not read HoleDiameter after setting ThreadDataByDescription='{Key}'.", seThreadKey); }
                if (!matched && !string.Equals(seThreadKey, request.ThreadDesignation!.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    _logger.LogDebug("ThreadDataByDescription='{Key}' did not match hole table; retrying with raw '{Raw}'.", seThreadKey, request.ThreadDesignation.Trim());
                    ComInterop.TrySetProperty((object)holeData, "ThreadDataByDescription", request.ThreadDesignation.Trim());
                    try { matched = Convert.ToDouble(holeData.HoleDiameter) > 0; }
                    catch (Exception ex) { _logger.LogDebug(ex, "Could not read HoleDiameter after raw ThreadDataByDescription='{Raw}'.", request.ThreadDesignation.Trim()); }
                }
                if (!matched)
                {
                    _logger.LogWarning("Thread '{Thread}' not found in Solid Edge hole table; recreating HoleData without ThreadDataByDescription.", request.ThreadDesignation);
                    try { holeData.Delete(); }
                    catch (Exception delEx) { _logger.LogDebug(delEx, "Could not delete unmatched HoleData before recreation."); }
                    holeData = ComInterop.Invoke((object)doc.HoleDataCollection, "Add", _logger,
                        holeType, SeConstants.MmToM(diaMm), cbDia, cbDepth, csDia, csAngle,
                        Type.Missing, Type.Missing, Type.Missing, Type.Missing,
                        threadMinor, Type.Missing,
                        request.ThroughAll ? Type.Missing : SeConstants.MmToM(request.DepthMm),
                        Type.Missing, Type.Missing, Type.Missing, Type.Missing, Type.Missing, Type.Missing,
                        threadDesc, true)!;
                }
            }

            dynamic hole = request.ThroughAll
                ? model.Holes.AddThroughAllEx(built.Profile, holeSide, holeData, request.PhysicalThread)
                : model.Holes.AddFiniteEx(built.Profile, holeSide, SeConstants.MmToM(request.DepthMm), holeData, request.PhysicalThread);

            ReferenceResolver.ValidateFeatureStatus(hole, "Hole");
            built.Hide();
            return new OperationResult(
                true,
                $"Created {(request.ThreadDesignation ?? $"Ø{diaMm:F2}mm")} hole at ({request.CenterXMm:F2}, {request.CenterYMm:F2}) mm.",
                ComInterop.TryGetName(hole, "Hole"));
        }, ct);

    public Task<OperationResult> AddFilletAllEdgesAsync(double radiusMm, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "AddFilletAllEdges", SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument, SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            EnsureNoPendingNewBody(doc, nameof(AddFilletAllEdgesAsync));
            ReferenceResolver.EnsureOrderedMode(doc);
            dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);
            dynamic edges = model.Body.Edges(SeConstants.IgQueryAll);
            int count = (int)edges.Count;
            var edgeArr = new object[count];
            var radArr = new double[count];
            double r = SeConstants.MmToM(radiusMm);
            for (int i = 0; i < count; i++)
            {
                edgeArr[i] = edges.Item(i + 1);
                radArr[i] = r;
            }

            dynamic round = model.Rounds.Add(count, edgeArr, radArr);
            ReferenceResolver.ValidateFeatureStatus(round, "Round");
            return new OperationResult(true, $"Applied R{radiusMm:F2} mm fillet to {count} edges.", ComInterop.TryGetName(round, "Round"));
        }, ct);

    public Task<OperationResult> AddChamferAllEdgesAsync(double setbackMm, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "AddChamferAllEdges", SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument, SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            EnsureNoPendingNewBody(doc, nameof(AddChamferAllEdgesAsync));
            ReferenceResolver.EnsureOrderedMode(doc);
            dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);
            dynamic edges = model.Body.Edges(SeConstants.IgQueryAll);
            int count = (int)edges.Count;
            var edgeArr = new object[count];
            for (int i = 0; i < count; i++)
                edgeArr[i] = edges.Item(i + 1);

            dynamic chamfer = model.Chamfers.AddEqualSetback(count, edgeArr, SeConstants.MmToM(setbackMm));
            ReferenceResolver.ValidateFeatureStatus(chamfer, "Chamfer");
            return new OperationResult(true, $"Applied {setbackMm:F2} mm chamfer to {count} edges.", ComInterop.TryGetName(chamfer, "Chamfer"));
        }, ct);

    public Task<IReadOnlyList<FeatureInfo>> ListFeaturesAsync(CancellationToken ct = default) =>
        _session.RunOnStaAsync<IReadOnlyList<FeatureInfo>>(() =>
        {
            dynamic doc = GetActiveDoc();
            var list = new List<FeatureInfo>();
            if ((int)doc.Models.Count == 0) return list;

            dynamic features = ReferenceResolver.GetPrimaryModel(doc, requireBody: false).Features;
            int count = (int)features.Count;
            for (int i = 1; i <= count; i++)
            {
                dynamic f = features.Item(i);
                string name = ComInterop.TryGetName(f, $"Feature_{i}");
                string ftype = "";
                bool suppressed = false;
                try { ftype = f.Type.ToString(); }
                catch (Exception ex) { _logger.LogDebug(ex, "Could not read Feature[{Index}].Type.", i); }
                try { suppressed = Convert.ToBoolean(f.Suppress); }
                catch (Exception ex) { _logger.LogDebug(ex, "Could not read Feature[{Index}].Suppress.", i); }
                list.Add(new FeatureInfo(i, name, ftype, suppressed));
            }
            return list;
        }, ct);

    // --- Topology Queries & Selective Finishing ---

    public Task<IReadOnlyList<FaceTopologyInfo>> QueryFacesAsync(string? geometryFilter = null, CancellationToken ct = default) =>
        _session.RunOnStaAsync<IReadOnlyList<FaceTopologyInfo>>(() =>
            TopologyQueryService.QueryFaces(GetActiveDoc(), geometryFilter), ct);

    public Task<IReadOnlyList<EdgeTopologyInfo>> QueryEdgesAsync(
        string? geometryFilter = null, double? minLengthMm = null, double? maxLengthMm = null, CancellationToken ct = default) =>
        _session.RunOnStaAsync<IReadOnlyList<EdgeTopologyInfo>>(() =>
            TopologyQueryService.QueryEdges(GetActiveDoc(), geometryFilter, minLengthMm, maxLengthMm), ct);

    public Task<OperationResult> FilletEdgesAsync(IReadOnlyList<int> edgeIndices, double radiusMm, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (edgeIndices.Count == 0) throw new ArgumentException("At least one edge index is required.");
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "FilletEdges", SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument, SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            EnsureNoPendingNewBody(doc, nameof(FilletEdgesAsync));
            ReferenceResolver.EnsureOrderedMode(doc);
            dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);
            dynamic allEdges = model.Body.Edges(SeConstants.IgQueryAll);
            int edgeCount = (int)allEdges.Count;

            var selected = new object[edgeIndices.Count];
            var radii = new double[edgeIndices.Count];
            double r = SeConstants.MmToM(radiusMm);
            for (int i = 0; i < edgeIndices.Count; i++)
            {
                if (edgeIndices[i] < 1 || edgeIndices[i] > edgeCount)
                    throw new ArgumentOutOfRangeException(nameof(edgeIndices), $"Edge index {edgeIndices[i]} is out of range (1..{edgeCount}).");
                selected[i] = allEdges.Item(edgeIndices[i]);
                radii[i] = r;
            }

            dynamic round = model.Rounds.Add(selected.Length, selected, radii);
            ReferenceResolver.ValidateFeatureStatus(round, "Round");
            return new OperationResult(true, $"Applied R{radiusMm:F2} mm fillet to {selected.Length} selected edges.", ComInterop.TryGetName(round, "Round"));
        }, ct);

    public static void ValidateChamferArguments(
        IReadOnlyList<int> edgeIndices,
        double setbackMm,
        double? setback2Mm,
        int? referenceFaceIndex)
    {
        ArgumentNullException.ThrowIfNull(edgeIndices);
        if (edgeIndices.Count == 0) throw new ArgumentException("At least one edge index is required.", nameof(edgeIndices));
        if (!double.IsFinite(setbackMm) || setbackMm <= 0)
            throw new ArgumentOutOfRangeException(nameof(setbackMm), "Chamfer setback must be a finite positive value in mm.");
        if (setback2Mm.HasValue || referenceFaceIndex.HasValue)
        {
            if (!setback2Mm.HasValue || !double.IsFinite(setback2Mm.Value) || setback2Mm.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(setback2Mm), "Unequal chamfer requires a finite positive setback2Mm.");
            if (!referenceFaceIndex.HasValue || referenceFaceIndex.Value < 1)
                throw new ArgumentOutOfRangeException(nameof(referenceFaceIndex), "Unequal chamfer requires a positive 1-based referenceFaceIndex from cad_query_faces.");
        }
    }

    public Task<OperationResult> ChamferEdgesAsync(
        IReadOnlyList<int> edgeIndices,
        double setbackMm,
        double? setback2Mm = null,
        int? referenceFaceIndex = null,
        CancellationToken ct = default)
    {
        ValidateChamferArguments(edgeIndices, setbackMm, setback2Mm, referenceFaceIndex);
        bool isUnequal = setback2Mm.HasValue;
        return _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "ChamferEdges", SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument, SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            EnsureNoPendingNewBody(doc, nameof(ChamferEdgesAsync));
            ReferenceResolver.EnsureOrderedMode(doc);
            dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);
            dynamic allEdges = model.Body.Edges(SeConstants.IgQueryAll);
            int edgeCount = (int)allEdges.Count;

            var selected = new object[edgeIndices.Count];
            for (int i = 0; i < edgeIndices.Count; i++)
            {
                if (edgeIndices[i] < 1 || edgeIndices[i] > edgeCount)
                    throw new ArgumentOutOfRangeException(nameof(edgeIndices), $"Edge index {edgeIndices[i]} is out of range (1..{edgeCount}).");
                selected[i] = allEdges.Item(edgeIndices[i]);
            }

            dynamic chamfer;
            string summary;
            if (isUnequal)
            {
                dynamic allFaces = model.Body.Faces(SeConstants.IgQueryAll);
                int faceCount = (int)allFaces.Count;
                if (referenceFaceIndex!.Value < 1 || referenceFaceIndex.Value > faceCount)
                    throw new ArgumentOutOfRangeException(nameof(referenceFaceIndex), $"Reference face index {referenceFaceIndex.Value} is out of range (1..{faceCount}).");
                dynamic refFace = allFaces.Item(referenceFaceIndex.Value);
                chamfer = model.Chamfers.AddUnequalSetback(
                    refFace,
                    selected.Length,
                    selected,
                    SeConstants.MmToM(setbackMm),
                    SeConstants.MmToM(setback2Mm!.Value));
                summary = $"Applied unequal {setbackMm:F2} × {setback2Mm.Value:F2} mm chamfer (refFace={referenceFaceIndex.Value}) to {selected.Length} selected edges.";
            }
            else
            {
                chamfer = model.Chamfers.AddEqualSetback(selected.Length, selected, SeConstants.MmToM(setbackMm));
                summary = $"Applied {setbackMm:F2} mm chamfer to {selected.Length} selected edges.";
            }

            ReferenceResolver.ValidateFeatureStatus(chamfer, "Chamfer");
            return new OperationResult(true, summary, ComInterop.TryGetName(chamfer, "Chamfer"));
        }, ct);
    }

    // --- Rich Sketches, Patterns & Mirror ---

    public Task<OperationResult> ExtrudeSlotAsync(ExtrudeSlotRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "ExtrudeSlot", SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument, SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            ReferenceResolver.EnsureOrderedMode(doc);
            dynamic refPlane = ReferenceResolver.ResolveRefPlane(doc, request.Plane, request.PlaneOffsetMm);

            var built = SketchProfileBuilder.Begin(doc, refPlane, _logger)
                .AddObroundSlot(request.StartCenterMm, request.EndCenterMm, request.SlotWidthMm)
                .CompleteClosed("Slot");

            string featName = ExtrudeProfileInternal(doc, built.Profile, request.DepthMm, request.Direction, request.IsCutout);
            built.Hide();
            ReferenceResolver.FitActiveView(doc);

            double len = double.Hypot(request.EndCenterMm.X - request.StartCenterMm.X, request.EndCenterMm.Y - request.StartCenterMm.Y);
            return new OperationResult(true, $"Created {request.SlotWidthMm:F2} mm × {len + request.SlotWidthMm:F2} mm obround slot {(request.IsCutout ? "cutout" : "protrusion")}.", featName);
        }, ct);

    public Task<OperationResult> ExtrudeSplineAsync(ExtrudeSplineRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "ExtrudeSpline", SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument, SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            ReferenceResolver.EnsureOrderedMode(doc);
            dynamic refPlane = ReferenceResolver.ResolveRefPlane(doc, request.Plane, request.PlaneOffsetMm);

            var built = SketchProfileBuilder.Begin(doc, refPlane, _logger)
                .AddClosedBSpline(request.FitPointsMm, request.Order)
                .CompleteClosed("Spline");

            string featName = ExtrudeProfileInternal(doc, built.Profile, request.DepthMm, request.Direction, request.IsCutout);
            built.Hide();
            ReferenceResolver.FitActiveView(doc);
            return new OperationResult(true, $"Extruded closed B-spline ({request.FitPointsMm.Count} fit points) by {request.DepthMm:F2} mm.", featName);
        }, ct);

    public Task<OperationResult> CircularPatternAsync(CircularPatternRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "CircularPattern", SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument, SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            EnsureNoPendingNewBody(doc, nameof(CircularPatternAsync));
            ReferenceResolver.EnsureOrderedMode(doc);
            dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);
            var featArray = ComInterop.ToDispatchArray(ReferenceResolver.ResolveFeaturesByName(model, request.FeatureNames));

            dynamic refPlane = ReferenceResolver.ResolveRefPlane(doc, request.Plane, 0);
            var center = request.AxisCenterMm ?? new Point2D(0, 0);
            var built = SketchProfileBuilder.Begin((object)doc, (object)refPlane, _logger)
                .AddCircularPattern(center, radiusMm: 15.0, request.Count, request.TotalAngleDeg)
                .CompleteOpen("CircularPattern");

            dynamic pat = AddPatternWithSmartFallback(model, featArray, (object)built.Profile, "CircularPattern");
            built.Hide();
            return new OperationResult(true, $"Created {request.Count}x circular pattern ({request.TotalAngleDeg:F1}°).", ComInterop.TryGetName(pat, "CircularPattern"));
        }, ct);

    public Task<OperationResult> LinearPatternAsync(LinearPatternRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "LinearPattern", SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument, SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            EnsureNoPendingNewBody(doc, nameof(LinearPatternAsync));
            ReferenceResolver.EnsureOrderedMode(doc);
            dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);
            var featArray = ComInterop.ToDispatchArray(ReferenceResolver.ResolveFeaturesByName(model, request.FeatureNames));

            dynamic refPlane = ReferenceResolver.ResolveRefPlane(doc, request.Plane, 0);
            var built = SketchProfileBuilder.Begin((object)doc, (object)refPlane, _logger)
                .AddRectangularPattern(request.CountX, request.CountY, request.SpacingXMm, request.SpacingYMm)
                .CompleteOpen("LinearPattern");

            dynamic pat = AddPatternWithSmartFallback(model, featArray, (object)built.Profile, "LinearPattern");
            built.Hide();
            return new OperationResult(true, $"Created {request.CountX}x{request.CountY} linear pattern ({request.SpacingXMm}x{request.SpacingYMm} mm).", ComInterop.TryGetName(pat, "LinearPattern"));
        }, ct);

    private dynamic AddPatternWithSmartFallback(dynamic model, System.Runtime.InteropServices.DispatchWrapper[] featArray, object profile, string label)
    {
        dynamic? fastPat = null;
        try
        {
            fastPat = ComInterop.InvokeByRef((object)model.Patterns, "Add", new[] { 1 }, _logger,
                featArray.Length, featArray, profile, SeConstants.SeFastPattern)!;
            ReferenceResolver.ValidateFeatureStatus(fastPat, label);
            return fastPat;
        }
        catch (Exception fastEx)
        {
            _logger.LogWarning(fastEx, "{Label} SeFastPattern failed; retrying with SeSmartPattern.", label);
            if (fastPat is not null)
            {
                try { fastPat.Delete(); }
                catch (Exception delEx) { _logger.LogDebug(delEx, "Best-effort delete of failed fast {Label} failed.", label); }
            }

            dynamic? smartPat = null;
            try
            {
                smartPat = ComInterop.InvokeByRef((object)model.Patterns, "Add", new[] { 1 }, _logger,
                    featArray.Length, featArray, profile, SeConstants.SeSmartPattern)!;
                ReferenceResolver.ValidateFeatureStatus(smartPat, label);
                return smartPat;
            }
            catch (Exception smartEx)
            {
                if (smartPat is not null)
                {
                    try { smartPat.Delete(); }
                    catch (Exception delEx) { _logger.LogDebug(delEx, "Best-effort delete of failed smart {Label} failed.", label); }
                }
                throw new InvalidOperationException(
                    $"{label} failed under both SeFastPattern ({fastEx.Message}) and SeSmartPattern ({smartEx.Message}).",
                    smartEx);
            }
        }
    }

    public Task<OperationResult> MirrorFeaturesAsync(MirrorFeaturesRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "MirrorFeatures", SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument, SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            EnsureNoPendingNewBody(doc, nameof(MirrorFeaturesAsync));
            ReferenceResolver.EnsureOrderedMode(doc);
            dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);
            object[] featArray = ReferenceResolver.ResolveFeaturesByName(model, request.FeatureNames);
            dynamic mirrorPlane = ReferenceResolver.ResolveRefPlane(doc, request.MirrorPlane, request.PlaneOffsetMm);

            dynamic mirror = model.MirrorCopies.Add(mirrorPlane, featArray.Length, featArray);
            ReferenceResolver.ValidateFeatureStatus(mirror, "MirrorCopy");
            return new OperationResult(true, $"Mirrored {featArray.Length} feature(s) across {request.MirrorPlane}.", ComInterop.TryGetName(mirror, "MirrorCopy"));
        }, ct);

    public Task<OperationResult> MirrorBodyAsync(
        PlaneReference mirrorPlane,
        double planeOffsetMm = 0,
        string? bodyNameOrIndex = null,
        bool removeOriginal = false,
        CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (!double.IsFinite(planeOffsetMm))
                throw new ArgumentOutOfRangeException(nameof(planeOffsetMm), "Mirror plane offset must be a finite number.");

            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "MirrorBody", SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument, SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            EnsureNoPendingNewBody(doc, nameof(MirrorBodyAsync));
            ReferenceResolver.EnsureOrderedMode(doc);

            dynamic model;
            string bodyLabel;
            if (string.IsNullOrWhiteSpace(bodyNameOrIndex))
            {
                model = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);
                bodyLabel = ComInterop.TryGetName((object)model, "Body_1");
            }
            else
            {
                var (resolvedIdx, resolvedModel) = ReferenceResolver.ResolveModelByNameOrIndex((object)doc, bodyNameOrIndex, requireBody: true);
                model = resolvedModel;
                model.ActivateBody();
                bodyLabel = ComInterop.TryGetName((object)model, $"Body_{resolvedIdx}");
            }

            double volBeforeMm3 = 0;
            try { volBeforeMm3 = Math.Round((double)model.Body.Volume * 1e9, 4); }
            catch (Exception ex) { _logger.LogDebug(ex, "Could not read body volume before MirrorBody."); }

            dynamic plane = ReferenceResolver.ResolveRefPlane(doc, mirrorPlane, planeOffsetMm);

            dynamic? mirror;
            if (!removeOriginal && string.IsNullOrWhiteSpace(bodyNameOrIndex) && (int)doc.Models.Count == 1)
            {
                mirror = model.MirrorParts.Add(plane);
            }
            else
            {
                object?[] args = [plane, 1, ComInterop.ToDispatchArray((object)model.Body), removeOriginal];
                mirror = ComInterop.InvokeByRef((object)model.MirrorParts, "AddByBodies", [2], _logger, args);
            }

            if (mirror is null)
                throw new InvalidOperationException($"Solid Edge failed to mirror body '{bodyLabel}' across {mirrorPlane}.");

            ReferenceResolver.ValidateFeatureStatus(mirror, "MirrorPart");

            double volAfterMm3;
            try { volAfterMm3 = Math.Round((double)model.Body.Volume * 1e9, 4); }
            catch (Exception ex)
            {
                throw new InvalidOperationException($"MirrorBody could not read resulting body volume for '{bodyLabel}'.", ex);
            }

            if (volAfterMm3 <= 0)
                throw new InvalidOperationException($"MirrorBody produced an invalid/empty body (volume={volAfterMm3:F4} mm³).");

            ReferenceResolver.FitActiveView(doc);
            string featName = ComInterop.TryGetName(mirror, "MirrorPart");
            return new OperationResult(
                true,
                $"Mirrored body '{bodyLabel}' across {mirrorPlane} (offset {planeOffsetMm:F2} mm, removeOriginal={removeOriginal}; volume {volBeforeMm3:F2} -> {volAfterMm3:F2} mm³).",
                featName,
                new { Body = bodyLabel, RemoveOriginal = removeOriginal, VolumeBeforeMm3 = volBeforeMm3, VolumeAfterMm3 = volAfterMm3 });
        }, ct);

    // --- Advanced Solid Features (Loft, Sweep, Shell, Draft, Rib, Datum) ---

    public Task<OperationResult> LoftProfilesAsync(LoftRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            ArgumentNullException.ThrowIfNull(request);
            if (request.Sections is null || request.Sections.Count < 2)
                throw new ArgumentException("Loft requires at least 2 cross-sections.", nameof(request));

            // Pre-validate all sections before mutating document state
            for (int i = 0; i < request.Sections.Count; i++)
            {
                var s = request.Sections[i] ?? throw new ArgumentException($"Loft section #{i + 1} cannot be null.", nameof(request));
                if (string.IsNullOrWhiteSpace(s.ShapeType))
                    throw new ArgumentException($"Loft section #{i + 1} requires a non-empty ShapeType.", nameof(request));
                if (!double.IsFinite(s.PlaneOffsetMm) || !double.IsFinite(s.CenterXMm) || !double.IsFinite(s.CenterYMm))
                    throw new ArgumentOutOfRangeException(nameof(request), $"Loft section #{i + 1} has non-finite offset or center coordinates.");

                if (s.ShapeType.Equals("Circle", StringComparison.OrdinalIgnoreCase))
                {
                    if (!s.DiameterMm.HasValue || !double.IsFinite(s.DiameterMm.Value) || s.DiameterMm.Value <= 0)
                        throw new ArgumentOutOfRangeException(nameof(request), $"Circle loft section #{i + 1} requires a finite positive DiameterMm.");
                }
                else if (s.ShapeType.Equals("Rectangle", StringComparison.OrdinalIgnoreCase) ||
                         s.ShapeType.Equals("Ellipse", StringComparison.OrdinalIgnoreCase))
                {
                    if (!s.WidthMm.HasValue || !double.IsFinite(s.WidthMm.Value) || s.WidthMm.Value <= 0 ||
                        !s.DepthMm.HasValue || !double.IsFinite(s.DepthMm.Value) || s.DepthMm.Value <= 0)
                        throw new ArgumentOutOfRangeException(nameof(request), $"{s.ShapeType} loft section #{i + 1} requires finite positive WidthMm and DepthMm.");
                }
                else if (s.ShapeType.Equals("Spline", StringComparison.OrdinalIgnoreCase))
                {
                    if (s.PolygonPointsMm is null || s.PolygonPointsMm.Count < 4)
                        throw new ArgumentException($"Spline loft section #{i + 1} requires at least 4 PolygonPointsMm fit points.", nameof(request));
                    _ = SketchProfileBuilder.PrepareClosedBSplineCoordsM(s.PolygonPointsMm);
                }
                else if (s.ShapeType.Equals("Polygon", StringComparison.OrdinalIgnoreCase))
                {
                    if (s.PolygonPointsMm is null || s.PolygonPointsMm.Count < 3)
                        throw new ArgumentException($"Polygon loft section #{i + 1} requires at least 3 PolygonPointsMm points.", nameof(request));
                }
                else
                {
                    throw new ArgumentException($"Unsupported loft section ShapeType '{s.ShapeType}'. Expected Circle, Rectangle, Polygon, Ellipse, or Spline.", nameof(request));
                }
            }

            // Pre-validate optional 3D guide curves before mutating document state (#46)
            if (request.GuideCurves is { Count: > 0 })
            {
                for (int gi = 0; gi < request.GuideCurves.Count; gi++)
                {
                    var gc = request.GuideCurves[gi] ?? throw new ArgumentException($"Loft guide curve #{gi + 1} cannot be null.", nameof(request));
                    string curveType = string.IsNullOrWhiteSpace(gc.CurveType) ? "Spline" : gc.CurveType.Trim();
                    if (!curveType.Equals("Spline", StringComparison.OrdinalIgnoreCase) &&
                        !curveType.Equals("Polyline", StringComparison.OrdinalIgnoreCase))
                        throw new ArgumentException($"Unsupported loft guide curve #{gi + 1} CurveType '{gc.CurveType}'. Expected 'Spline' or 'Polyline'.", nameof(request));
                    if (gc.PointsMm is null || gc.PointsMm.Count < 2)
                        throw new ArgumentException($"Loft guide curve #{gi + 1} requires at least 2 3D points.", nameof(request));
                    for (int pi = 0; pi < gc.PointsMm.Count; pi++)
                    {
                        var pt = gc.PointsMm[pi] ?? throw new ArgumentException($"Loft guide curve #{gi + 1} point #{pi + 1} cannot be null.", nameof(request));
                        if (!double.IsFinite(pt.X) || !double.IsFinite(pt.Y) || !double.IsFinite(pt.Z))
                            throw new ArgumentOutOfRangeException(nameof(request), $"Loft guide curve #{gi + 1} point #{pi + 1} has non-finite coordinates.");
                        if (pi > 0)
                        {
                            var prev = gc.PointsMm[pi - 1];
                            double dx = pt.X - prev.X, dy = pt.Y - prev.Y, dz = pt.Z - prev.Z;
                            if (Math.Sqrt(dx * dx + dy * dy + dz * dz) < 1e-6)
                                throw new ArgumentException($"Loft guide curve #{gi + 1} has coincident consecutive points at indices {pi - 1} and {pi}.", nameof(request));
                        }
                    }

                    // Solid Edge AddLoftedProtrusion / LoftedProtrusions.AddSimple accepts open planar Profile guide curves.
                    // Validate coplanarity along a constant-X, constant-Y, or constant-Z plane upfront before mutating the document.
                    const double planarTol = 1e-4;
                    bool isPlanar =
                        gc.PointsMm.All(p => Math.Abs(p.X - gc.PointsMm[0].X) <= planarTol) ||
                        gc.PointsMm.All(p => Math.Abs(p.Y - gc.PointsMm[0].Y) <= planarTol) ||
                        gc.PointsMm.All(p => Math.Abs(p.Z - gc.PointsMm[0].Z) <= planarTol);
                    if (!isPlanar)
                        throw new ArgumentException(
                            $"Loft guide curve #{gi + 1} must lie on a constant-X, constant-Y, or constant-Z plane (e.g. centerline dorsal/ventral keel or side profile rail) for Solid Edge AddLoftedProtrusion.",
                            nameof(request));
                }
            }

            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "LoftProfiles", SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument, SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            ReferenceResolver.EnsureOrderedMode(doc);

            // When guide curves are provided (#46), build open planar guide Profiles and pass them to
            // Solid Edge's Models.AddLoftedProtrusion / LoftedProtrusions.AddSimple with full rollback on error.
            if (request.GuideCurves is { Count: > 0 })
            {
                return LoftProfilesWithGuideCurvesOnSta((object)doc, request);
            }

            var sections = new object[request.Sections.Count];
            var sectionTypes = new object[request.Sections.Count];
            var origins = new object[request.Sections.Count];
            var segMaps = new object[request.Sections.Count];

            for (int i = 0; i < request.Sections.Count; i++)
            {
                var s = request.Sections[i];
                dynamic rp = ReferenceResolver.ResolveRefPlane(doc, request.BasePlane, s.PlaneOffsetMm);
                var builder = SketchProfileBuilder.Begin(doc, rp, _logger);

                if (s.ShapeType.Equals("Circle", StringComparison.OrdinalIgnoreCase))
                    builder.AddCircle(s.CenterXMm, s.CenterYMm, s.DiameterMm!.Value);
                else if (s.ShapeType.Equals("Rectangle", StringComparison.OrdinalIgnoreCase))
                    builder.AddRectangle(s.CenterXMm, s.CenterYMm, s.WidthMm!.Value, s.DepthMm!.Value);
                else if (s.ShapeType.Equals("Ellipse", StringComparison.OrdinalIgnoreCase))
                    builder.AddEllipse(s.CenterXMm, s.CenterYMm, s.WidthMm!.Value, s.DepthMm!.Value);
                else if (s.ShapeType.Equals("Spline", StringComparison.OrdinalIgnoreCase))
                    builder.AddClosedBSpline(s.PolygonPointsMm!);
                else
                    builder.AddClosedPolygon(s.PolygonPointsMm!);

                var built = builder.CompleteClosed($"LoftSection_{i + 1}");
                built.Hide();
                sections[i] = built.Profile;
                sectionTypes[i] = SeConstants.IgProfileBasedCrossSection;
                origins[i] = built.OriginOnCurveM;
                segMaps[i] = 0;
            }

            string featName;
            if ((int)doc.Models.Count == 0 || IsPendingNewBody(doc))
            {
                if (request.IsCutout)
                    throw new InvalidOperationException("Cannot create a lofted cutout on an empty part or pending new body.");

                dynamic model = ComInterop.Invoke((object)doc.Models, "AddLoftedProtrusion", _logger,
                    sections.Length, sections, sectionTypes, origins, segMaps,
                    SeConstants.IgRight,
                    SeConstants.IgNone, 0.0, ComInterop.NullDispatch,
                    SeConstants.IgNone, 0.0, ComInterop.NullDispatch,
                    SeConstants.IgNone, 0.0,
                    SeConstants.IgNone, 0.0)!;
                ReferenceResolver.ValidateBaseModel(model, "LoftedProtrusion");
                ClearPendingNewBody(doc);
                featName = ComInterop.TryGetName(model, "LoftedProtrusion");
            }
            else
            {
                dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: false);
                object targetColl = request.IsCutout ? (object)model.LoftedCutouts : (object)model.LoftedProtrusions;
                int materialSide = request.IsCutout ? SeConstants.IgLeft : SeConstants.IgRight;
                dynamic feat = ComInterop.Invoke(targetColl, "AddSimple", _logger,
                    sections.Length, sections, sectionTypes, origins,
                    materialSide,
                    SeConstants.IgNone,
                    SeConstants.IgNone)!;
                ReferenceResolver.ValidateFeatureStatus(feat, request.IsCutout ? "LoftedCutout" : "LoftedProtrusion");
                featName = ComInterop.TryGetName(feat, request.IsCutout ? "LoftedCutout" : "LoftedProtrusion");
            }

            ReferenceResolver.FitActiveView(doc);
            return new OperationResult(true, $"Created {request.Sections.Count}-section lofted {(request.IsCutout ? "cutout" : "protrusion")}.", featName);
        }, ct);

    private OperationResult LoftProfilesWithGuideCurvesOnSta(object docObj, LoftRequest request)
    {
        dynamic doc = docObj;
        bool hadExistingBody = (int)doc.Models.Count > 0 && !IsPendingNewBody(doc);
        if (request.IsCutout && !hadExistingBody)
            throw new InvalidOperationException("Cannot create a lofted cutout on an empty part or pending new body.");

        dynamic? existingTargetModel = hadExistingBody ? ReferenceResolver.GetPrimaryModel(doc, requireBody: true) : null;

        int n = request.Sections.Count;
        var builtSections = new List<BuiltProfile>(n);
        var createdSketches = new List<dynamic>();
        var createdProfiles = new List<dynamic>();
        var guideCurveObjs = new List<object>();

        try
        {
            // Build sections via SketchProfileBuilder (same path as standard loft) and planar guide profiles
            // so Solid Edge's native Models.AddLoftedProtrusion / LoftedProtrusions.AddSimple handles guide rails directly (#46).
            var sections = new object[n];
            var sectionTypes = new object[n];
            var origins = new object[n];
            var segMaps = new object[n];

            for (int i = 0; i < n; i++)
            {
                var s = request.Sections[i];
                dynamic rp = ReferenceResolver.ResolveRefPlane(doc, request.BasePlane, s.PlaneOffsetMm);
                var builder = SketchProfileBuilder.Begin(doc, rp, _logger);

                if (s.ShapeType.Equals("Circle", StringComparison.OrdinalIgnoreCase))
                    builder.AddCircle(s.CenterXMm, s.CenterYMm, s.DiameterMm!.Value);
                else if (s.ShapeType.Equals("Rectangle", StringComparison.OrdinalIgnoreCase))
                    builder.AddRectangle(s.CenterXMm, s.CenterYMm, s.WidthMm!.Value, s.DepthMm!.Value);
                else if (s.ShapeType.Equals("Ellipse", StringComparison.OrdinalIgnoreCase))
                    builder.AddEllipse(s.CenterXMm, s.CenterYMm, s.WidthMm!.Value, s.DepthMm!.Value);
                else if (s.ShapeType.Equals("Spline", StringComparison.OrdinalIgnoreCase))
                    builder.AddClosedBSpline(s.PolygonPointsMm!);
                else
                    builder.AddClosedPolygon(s.PolygonPointsMm!);

                var built = builder.CompleteClosed($"LoftSection_{i + 1}");
                built.Hide();
                builtSections.Add(built);
                sections[i] = built.Profile;
                sectionTypes[i] = SeConstants.IgProfileBasedCrossSection;
                origins[i] = built.OriginOnCurveM;
                segMaps[i] = 0;
            }

            foreach (var gc in request.GuideCurves!)
            {
                string curveType = string.IsNullOrWhiteSpace(gc.CurveType) ? "Spline" : gc.CurveType.Trim();
                bool usePolyline = curveType.Equals("Polyline", StringComparison.OrdinalIgnoreCase) || gc.PointsMm.Count == 2;
                if (!TryBuildPlanarGuideProfile(doc, gc, usePolyline, out object? guideSk, out object? guideProf))
                    throw new ArgumentException("Loft guide curve must lie on a constant-X, constant-Y, or constant-Z plane.", nameof(request));

                createdSketches.Add(guideSk!);
                createdProfiles.Add(guideProf!);
                guideCurveObjs.Add(guideProf!);
            }

            string featName;
            object guideArr = guideCurveObjs.ToArray();
            if (!hadExistingBody)
            {
                dynamic model = ComInterop.Invoke((object)doc.Models, "AddLoftedProtrusion", _logger,
                    sections.Length, sections, sectionTypes, origins, segMaps,
                    SeConstants.IgRight,
                    SeConstants.IgNone, 0.0, ComInterop.NullDispatch,
                    SeConstants.IgNone, 0.0, ComInterop.NullDispatch,
                    SeConstants.IgNone, 0.0,
                    SeConstants.IgNone, 0.0,
                    guideCurveObjs.Count, guideArr)!;
                ReferenceResolver.ValidateBaseModel(model, "GuidedLoftedProtrusion");
                ClearPendingNewBody(doc);
                featName = ComInterop.TryGetName(model, "LoftedProtrusion");
            }
            else
            {
                object targetColl = request.IsCutout ? (object)existingTargetModel!.LoftedCutouts : (object)existingTargetModel!.LoftedProtrusions;
                int materialSide = request.IsCutout ? SeConstants.IgLeft : SeConstants.IgRight;
                dynamic feat = ComInterop.Invoke(targetColl, "AddSimple", _logger,
                    sections.Length, sections, sectionTypes, origins,
                    materialSide,
                    SeConstants.IgNone,
                    SeConstants.IgNone,
                    guideCurveObjs.Count, guideArr)!;
                ReferenceResolver.ValidateFeatureStatus(feat, request.IsCutout ? "GuidedLoftedCutout" : "GuidedLoftedProtrusion");
                featName = ComInterop.TryGetName(feat, request.IsCutout ? "LoftedCutout" : "LoftedProtrusion");
            }

            foreach (var p in createdProfiles)
            {
                try { p.Visible = false; }
                catch (Exception ex) { _logger.LogDebug(ex, "Could not hide guided loft guide profile."); }
            }

            ReferenceResolver.FitActiveView(doc);
            return new OperationResult(
                true,
                $"Created {n}-section guided loft {(request.IsCutout ? "cutout" : "protrusion")} with {request.GuideCurves!.Count} guide curve(s).",
                featName,
                new { SectionCount = n, GuideCurveCount = request.GuideCurves!.Count });
        }
        catch
        {
            for (int k = createdSketches.Count - 1; k >= 0; k--)
            {
                try { createdSketches[k].Delete(); }
                catch (Exception delEx) { _logger.LogDebug(delEx, "Could not delete orphaned guided loft guide sketch during rollback."); }
            }
            for (int k = builtSections.Count - 1; k >= 0; k--)
            {
                try { ((dynamic)builtSections[k].Profile).Parent.Delete(); }
                catch (Exception delEx) { _logger.LogDebug(delEx, "Could not delete orphaned guided loft section profile set during rollback."); }
            }
            throw;
        }
    }

    private bool TryBuildPlanarGuideProfile(dynamic doc, LoftGuideCurve gc, bool usePolyline, out object? sketchObj, out object? profileObj)
    {
        sketchObj = null;
        profileObj = null;
        var pts = gc.PointsMm;
        const double tol = 1e-4;

        bool constX = pts.All(p => Math.Abs(p.X - pts[0].X) <= tol);
        bool constY = pts.All(p => Math.Abs(p.Y - pts[0].Y) <= tol);
        bool constZ = pts.All(p => Math.Abs(p.Z - pts[0].Z) <= tol);
        if (!constX && !constY && !constZ)
            return false;

        // Map world (X,Y,Z) to Solid Edge's verified RefPlane sketch (u,v) coordinates:
        // TopXY (1): normal +Z, u=+X, v=+Y
        // RightYZ (2): normal +X, u=+Y, v=+Z
        // FrontXZ (3): normal -Y, u=+X, v=+Z (offset along -Y, so offsetMm = -Y)
        PlaneReference planeRef;
        double offsetMm;
        var pts2d = new List<Point2D>(pts.Count);
        if (constX)
        {
            planeRef = PlaneReference.FromStandard(StandardPlane.RightYZ);
            offsetMm = pts[0].X;
            foreach (var p in pts) pts2d.Add(new Point2D(p.Y, p.Z));
        }
        else if (constY)
        {
            planeRef = PlaneReference.FromStandard(StandardPlane.FrontXZ);
            offsetMm = -pts[0].Y;
            foreach (var p in pts) pts2d.Add(new Point2D(p.X, p.Z));
        }
        else
        {
            planeRef = PlaneReference.FromStandard(StandardPlane.TopXY);
            offsetMm = pts[0].Z;
            foreach (var p in pts) pts2d.Add(new Point2D(p.X, p.Y));
        }

        dynamic rp = ReferenceResolver.ResolveRefPlane(doc, planeRef, offsetMm);
        dynamic sketch = doc.Sketches.Add();
        try
        {
            dynamic profile = sketch.Profiles.Add(rp);

            if (usePolyline)
            {
                dynamic? prevLine = null;
                for (int i = 0; i < pts2d.Count - 1; i++)
                {
                    dynamic line = profile.Lines2d.AddBy2Points(
                        SeConstants.MmToM(pts2d[i].X), SeConstants.MmToM(pts2d[i].Y),
                        SeConstants.MmToM(pts2d[i + 1].X), SeConstants.MmToM(pts2d[i + 1].Y));
                    if (prevLine is not null)
                        profile.Relations2d.AddKeypoint(prevLine, SeConstants.IgLineEnd, line, SeConstants.IgLineStart);
                    prevLine = line;
                }
            }
            else
            {
                double[] coordsM = new double[pts2d.Count * 2];
                for (int i = 0; i < pts2d.Count; i++)
                {
                    coordsM[i * 2] = SeConstants.MmToM(pts2d[i].X);
                    coordsM[i * 2 + 1] = SeConstants.MmToM(pts2d[i].Y);
                }
                int order = Math.Min(3, pts2d.Count);
                Array coordArr = coordsM;
                profile.BSplineCurves2d.AddByPoints(order, pts2d.Count, ref coordArr);
            }

            int endStatus = Convert.ToInt32(profile.End(SeConstants.IgProfileOpen));
            if (endStatus != 0)
                _logger.LogDebug("Guided loft open profile.End(IgProfileOpen) returned status {Status}.", endStatus);

            sketchObj = (object)sketch;
            profileObj = (object)profile;
            return true;
        }
        catch
        {
            try { sketch.Delete(); }
            catch (Exception delEx) { _logger.LogDebug(delEx, "Could not delete failed planar guide sketch during rollback."); }
            throw;
        }
    }

    public Task<OperationResult> SweepProfileAsync(SweepProfileRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (request.PathPointsMm.Count < 2)
                throw new ArgumentException("Sweep path requires at least 2 points.");

            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "SweepProfile", SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument, SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            ReferenceResolver.EnsureOrderedMode(doc);

            dynamic pathRefPlane = ReferenceResolver.ResolveRefPlane(doc, request.PathPlane, 0);
            var p0 = request.PathPointsMm[0];
            var p1 = request.PathPointsMm[1];
            bool axisAlignedOnStandard = request.PathPlane.Kind == PlaneReferenceKind.Standard
                && (Math.Abs(p1.X - p0.X) < 1e-4 || Math.Abs(p1.Y - p0.Y) < 1e-4);

            BuiltProfile pathBuilt;
            object secRefPlane;
            double secCenterXMm = 0, secCenterYMm = 0;
            if (axisAlignedOnStandard)
            {
                pathBuilt = SketchProfileBuilder.Begin(doc, pathRefPlane, _logger)
                    .AddOpenPolyline(request.PathPointsMm)
                    .CompleteOpen("SweepPath");
                (secRefPlane, secCenterXMm, secCenterYMm) = ReferenceResolver.ResolveSweepSectionPlane(
                    (object)doc, request.PathPlane.Standard, p0, p1);
            }
            else
            {
                pathBuilt = SketchProfileBuilder.BeginInSketch(doc, pathRefPlane, _logger)
                    .AddOpenPolyline(request.PathPointsMm)
                    .CompleteOpen("SweepPath");
                if (pathBuilt.FirstCurve is null)
                    throw new ArgumentException("Sweep path collapsed to zero non-degenerate segments.");
                secRefPlane = ReferenceResolver.ResolveNormalToCurvePlane(
                    (object)doc, pathBuilt.FirstCurve, (object)pathRefPlane);
            }

            var secBuilt = SketchProfileBuilder.Begin((object)doc, secRefPlane, _logger)
                .AddCircle(secCenterXMm, secCenterYMm, request.SectionDiameterMm)
                .CompleteClosed("SweepSection");

            object[] traceCurves = [pathBuilt.Profile];
            object[] traceTypes = [SeConstants.IgProfileBasedCrossSection];
            object[] crossSections = [secBuilt.Profile];
            object[] crossTypes = [SeConstants.IgProfileBasedCrossSection];
            object[] origins = [secBuilt.OriginOnCurveM];
            object[] segMaps = [0];

            string featName;
            if ((int)doc.Models.Count == 0 || IsPendingNewBody(doc))
            {
                if (request.IsCutout)
                    throw new InvalidOperationException("Cannot create a swept cutout on an empty part or pending new body.");
                dynamic model = ComInterop.Invoke((object)doc.Models, "AddSweptProtrusion", _logger,
                    1, traceCurves, traceTypes, 1, crossSections, crossTypes, origins, segMaps,
                    SeConstants.IgRight, SeConstants.IgNone, 0.0, ComInterop.NullDispatch, SeConstants.IgNone, 0.0, ComInterop.NullDispatch)!;
                ReferenceResolver.ValidateBaseModel(model, "SweptProtrusion");
                ClearPendingNewBody(doc);
                featName = ComInterop.TryGetName(model, "SweptProtrusion");
            }
            else
            {
                dynamic mdl = ReferenceResolver.GetPrimaryModel(doc, requireBody: false);
                object targetColl = request.IsCutout ? (object)mdl.SweptCutouts : (object)mdl.SweptProtrusions;
                dynamic feat = ComInterop.Invoke(targetColl, "Add", _logger,
                    1, traceCurves, traceTypes, 1, crossSections, crossTypes, origins, segMaps,
                    SeConstants.IgRight, SeConstants.IgNone, 0.0, ComInterop.NullDispatch, SeConstants.IgNone, 0.0, ComInterop.NullDispatch)!;
                ReferenceResolver.ValidateFeatureStatus(feat, request.IsCutout ? "SweptCutout" : "SweptProtrusion");
                featName = ComInterop.TryGetName(feat, "SweptFeature");
            }

            pathBuilt.Hide();
            secBuilt.Hide();
            ReferenceResolver.FitActiveView(doc);
            return new OperationResult(true, $"Swept Ø{request.SectionDiameterMm:F2} mm section along {request.PathPointsMm.Count}-point path.", featName);
        }, ct);

    internal readonly record struct ShellFaceCandidate(
        int Index,
        Point3D MinMm,
        Point3D MaxMm,
        Point3D CentroidMm,
        double AreaMm2,
        Point3D? Normal);

    internal static IReadOnlyList<(string Token, double DirX, double DirY, double DirZ)> ParseOpenFaceSelectors(string? openFaceSelector)
    {
        if (string.IsNullOrWhiteSpace(openFaceSelector))
            return [];
        string trimmed = openFaceSelector.Trim();
        if (string.Equals(trimmed, "null", StringComparison.OrdinalIgnoreCase))
            return [];

        string[] tokens = trimmed.Split([',', ';', '|'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (tokens.Length == 0)
            throw new ArgumentException($"openFaceSelector '{openFaceSelector}' contains no valid selector tokens.", nameof(openFaceSelector));

        var result = new List<(string Token, double DirX, double DirY, double DirZ)>(tokens.Length);
        foreach (string raw in tokens)
        {
            string key = raw.Trim().ToUpperInvariant().Replace("_", "").Replace(" ", "");
            (double dx, double dy, double dz) = key switch
            {
                "BOTTOM" or "MINZ" or "-Z" or "NEGZ" => (0.0, 0.0, -1.0),
                "TOP" or "MAXZ" or "+Z" or "POSZ" => (0.0, 0.0, 1.0),
                "LEFT" or "MINX" or "-X" or "NEGX" => (-1.0, 0.0, 0.0),
                "RIGHT" or "MAXX" or "+X" or "POSX" => (1.0, 0.0, 0.0),
                "FRONT" or "MINY" or "-Y" or "NEGY" => (0.0, -1.0, 0.0),
                "BACK" or "MAXY" or "+Y" or "POSY" => (0.0, 1.0, 0.0),
                _ => throw new ArgumentException(
                    $"Unsupported openFaceSelector '{raw}'. Expected Bottom/MinZ/-Z, Top/MaxZ/+Z, Left/MinX/-X, Right/MaxX/+X, Front/MinY/-Y, or Back/MaxY/+Y (comma-separated for multiple).",
                    nameof(openFaceSelector))
            };
            result.Add((raw.Trim(), dx, dy, dz));
        }
        return result;
    }

    internal static IReadOnlyList<int> SelectOpenFaceIndices(
        IReadOnlyList<ShellFaceCandidate> faces,
        IReadOnlyList<(string Token, double DirX, double DirY, double DirZ)> selectors)
    {
        if (faces.Count == 0 || selectors.Count == 0)
            return [];

        var selected = new List<int>();
        var seen = new HashSet<int>();

        static double ExtremumScore(ShellFaceCandidate f, double dx, double dy, double dz)
        {
            if (dx > 0) return f.MaxMm.X;
            if (dx < 0) return -f.MinMm.X;
            if (dy > 0) return f.MaxMm.Y;
            if (dy < 0) return -f.MinMm.Y;
            if (dz > 0) return f.MaxMm.Z;
            return -f.MinMm.Z;
        }

        static double CentroidScore(ShellFaceCandidate f, double dx, double dy, double dz) =>
            f.CentroidMm.X * dx + f.CentroidMm.Y * dy + f.CentroidMm.Z * dz;

        static double NormalDot(ShellFaceCandidate f, double dx, double dy, double dz) =>
            f.Normal is null ? double.NaN : (f.Normal.X * dx + f.Normal.Y * dy + f.Normal.Z * dz);

        foreach (var (_, dx, dy, dz) in selectors)
        {
            // 1. Prefer faces whose outward normal aligns with the selector direction (dot >= 0.7, ~45 deg).
            var aligned = faces.Where(f =>
            {
                double dot = NormalDot(f, dx, dy, dz);
                return double.IsFinite(dot) && dot >= 0.7;
            }).ToList();

            if (aligned.Count > 0)
            {
                double bestExtremum = aligned.Max(f => ExtremumScore(f, dx, dy, dz));
                // Include coplanar/split faces on the exact same extremum plane (within 0.1 mm), e.g. mirrored half-bodies
                var extremumFaces = aligned
                    .Where(f => bestExtremum - ExtremumScore(f, dx, dy, dz) <= 0.1)
                    .OrderByDescending(f => f.AreaMm2)
                    .ToList();
                foreach (var f in extremumFaces)
                {
                    if (seen.Add(f.Index))
                        selected.Add(f.Index);
                }
                continue;
            }

            // 2. Fallback for curved/non-planar faces where no face normal exceeds 0.7:
            // pick the face(s) touching the body extremum (within 0.1 mm of the winning extremum face)
            // ordered by normal alignment, centroid projection, and area.
            double bodyBest = faces.Max(f => ExtremumScore(f, dx, dy, dz));
            var nearExtremum = faces.Where(f => bodyBest - ExtremumScore(f, dx, dy, dz) <= 0.5).ToList();
            ShellFaceCandidate best = nearExtremum
                .OrderByDescending(f =>
                {
                    double dot = NormalDot(f, dx, dy, dz);
                    return double.IsFinite(dot) ? dot : double.NegativeInfinity;
                })
                .ThenByDescending(f => CentroidScore(f, dx, dy, dz))
                .ThenByDescending(f => f.AreaMm2)
                .First();

            double bestScore = ExtremumScore(best, dx, dy, dz);
            foreach (var f in nearExtremum.Where(f => Math.Abs(ExtremumScore(f, dx, dy, dz) - bestScore) <= 0.1))
            {
                if (seen.Add(f.Index))
                    selected.Add(f.Index);
            }
        }

        return selected;
    }

    private Point3D? TryReadFaceUnitNormal(dynamic face)
    {
        try
        {
            object?[] rangeArgs = [new double[2], new double[2]];
            ComInterop.InvokeByRef((object)face, "GetParamRange", [0, 1], _logger, rangeArgs);
            if (rangeArgs[0] is not double[] minP || rangeArgs[1] is not double[] maxP || minP.Length < 2 || maxP.Length < 2)
                return null;

            double[] midP = [(minP[0] + maxP[0]) * 0.5, (minP[1] + maxP[1]) * 0.5];
            object?[] normArgs = [1, midP, new double[3]];
            ComInterop.InvokeByRef((object)face, "GetNormal", [1, 2], _logger, normArgs);
            if (normArgs[2] is not double[] n || n.Length < 3)
                return null;

            double len = Math.Sqrt(n[0] * n[0] + n[1] * n[1] + n[2] * n[2]);
            if (!double.IsFinite(len) || len < 1e-9)
                return null;

            return new Point3D(n[0] / len, n[1] / len, n[2] / len);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Could not read Face.GetNormal during ShellBody openFaceSelector resolution.");
            return null;
        }
    }

    public Task<OperationResult> ShellBodyAsync(
        double wallThicknessMm,
        IReadOnlyList<int>? openFaceIndices = null,
        bool outward = false,
        string? openFaceSelector = null,
        CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (!double.IsFinite(wallThicknessMm) || wallThicknessMm <= 0)
                throw new ArgumentOutOfRangeException(nameof(wallThicknessMm), "Wall thickness must be a finite positive number.");

            var parsedSelectors = ParseOpenFaceSelectors(openFaceSelector);

            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "ShellBody", SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument, SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            EnsureNoPendingNewBody(doc, nameof(ShellBodyAsync));
            ReferenceResolver.EnsureOrderedMode(doc);
            dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);
            dynamic allFaces = model.Body.Faces(SeConstants.IgQueryAll);
            int faceCount = (int)allFaces.Count;

            var resolvedIndices = new List<int>();
            var seen = new HashSet<int>();

            if (openFaceIndices is { Count: > 0 })
            {
                for (int i = 0; i < openFaceIndices.Count; i++)
                {
                    int idx = openFaceIndices[i];
                    if (idx < 1 || idx > faceCount)
                        throw new ArgumentOutOfRangeException(nameof(openFaceIndices), $"Face index {idx} is out of range (1..{faceCount}).");
                    if (seen.Add(idx))
                        resolvedIndices.Add(idx);
                }
            }

            if (parsedSelectors.Count > 0)
            {
                var candidates = new List<ShellFaceCandidate>(faceCount);
                for (int i = 1; i <= faceCount; i++)
                {
                    dynamic face = allFaces.Item(i);
                    double areaMm2 = 0;
                    try { areaMm2 = Math.Round((double)face.Area * 1e6, 4); }
                    catch (Exception ex) { _logger.LogDebug(ex, "Could not read Face[{Index}].Area.", i); }

                    Array minPt = Array.CreateInstance(typeof(double), 3);
                    Array maxPt = Array.CreateInstance(typeof(double), 3);
                    face.GetExactRange(ref minPt, ref maxPt);
                    var min = TopologyQueryService.ToPoint3DMm(minPt);
                    var max = TopologyQueryService.ToPoint3DMm(maxPt);
                    var centroid = new Point3D(
                        Math.Round((min.X + max.X) / 2.0, 4),
                        Math.Round((min.Y + max.Y) / 2.0, 4),
                        Math.Round((min.Z + max.Z) / 2.0, 4));
                    Point3D? normal = TryReadFaceUnitNormal(face);
                    candidates.Add(new ShellFaceCandidate(i, min, max, centroid, areaMm2, normal));
                }

                var selectorMatches = SelectOpenFaceIndices(candidates, parsedSelectors);
                if (selectorMatches.Count == 0)
                    throw new InvalidOperationException($"openFaceSelector '{openFaceSelector}' did not match any faces on the active body ({faceCount} total face(s)).");

                foreach (int idx in selectorMatches)
                {
                    if (seen.Add(idx))
                        resolvedIndices.Add(idx);
                }
            }

            int side = outward ? SeConstants.IgOutside : SeConstants.IgInside;
            dynamic thinWall;
            if (resolvedIndices.Count > 0)
            {
                var openArr = new object[resolvedIndices.Count];
                for (int i = 0; i < resolvedIndices.Count; i++)
                    openArr[i] = allFaces.Item(resolvedIndices[i]);
                thinWall = model.Thinwalls.Add(side, SeConstants.MmToM(wallThicknessMm), openArr);
            }
            else
            {
                thinWall = model.Thinwalls.Add(side, SeConstants.MmToM(wallThicknessMm));
            }
            ReferenceResolver.ValidateFeatureStatus(thinWall, "ThinWall");
            string selectorNote = string.IsNullOrWhiteSpace(openFaceSelector) ? "" : $", selector='{openFaceSelector}'";
            return new OperationResult(
                true,
                $"Shelled body to {wallThicknessMm:F2} mm wall thickness ({resolvedIndices.Count} open face(s){selectorNote}).",
                ComInterop.TryGetName(thinWall, "ThinWall"),
                new { WallThicknessMm = wallThicknessMm, Outward = outward, OpenFaceIndices = resolvedIndices, OpenFaceSelector = openFaceSelector });
        }, ct);

    public Task<OperationResult> AddDraftAsync(PlaneReference draftPlane, IReadOnlyList<int> faceIndices, double angleDegrees, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (faceIndices.Count == 0) throw new ArgumentException("At least one face index is required for draft.");
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "AddDraft", SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument, SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            EnsureNoPendingNewBody(doc, nameof(AddDraftAsync));
            ReferenceResolver.EnsureOrderedMode(doc);
            dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);
            dynamic allFaces = model.Body.Faces(SeConstants.IgQueryAll);
            dynamic plane = ReferenceResolver.ResolveRefPlane(doc, draftPlane, 0);

            int faceCount = (int)allFaces.Count;
            var faceArr = new object[faceIndices.Count];
            var angleArr = new double[faceIndices.Count];
            double rad = SeConstants.DegToRad(angleDegrees);
            for (int i = 0; i < faceIndices.Count; i++)
            {
                if (faceIndices[i] < 1 || faceIndices[i] > faceCount)
                    throw new ArgumentOutOfRangeException(nameof(faceIndices), $"Face index {faceIndices[i]} is out of range (1..{faceCount}).");
                faceArr[i] = allFaces.Item(faceIndices[i]);
                angleArr[i] = rad;
            }

            dynamic draft = model.Drafts.Add(plane, faceArr.Length, faceArr, angleArr, SeConstants.IgInside);
            ReferenceResolver.ValidateFeatureStatus(draft, "Draft");
            return new OperationResult(true, $"Applied {angleDegrees:F2}° draft to {faceArr.Length} face(s).", ComInterop.TryGetName(draft, "Draft"));
        }, ct);

    public Task<OperationResult> AddRibAsync(RibRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "AddRib", SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument, SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            EnsureNoPendingNewBody(doc, nameof(AddRibAsync));
            ReferenceResolver.EnsureOrderedMode(doc);
            dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);
            dynamic refPlane = ReferenceResolver.ResolveRefPlane(doc, request.EffectivePlane, request.PlaneOffsetMm);

            var built = SketchProfileBuilder.Begin(doc, refPlane, _logger)
                .AddOpenPolyline(request.PathPointsMm)
                .CompleteOpen("Rib");

            var profiles = ComInterop.ToDispatchArray((object)built.Profile);
            dynamic web = request.FiniteDepthMm.HasValue
                ? ComInterop.InvokeByRef((object)model.WebNetworks, "Add", [1], _logger,
                    1, profiles, SeConstants.MmToM(request.ThicknessMm),
                    SeConstants.SeWebNormal, SeConstants.SeWebExtendFinite, SeConstants.SeWebProfileExtend, SeConstants.MmToM(request.FiniteDepthMm.Value))!
                : ComInterop.InvokeByRef((object)model.WebNetworks, "Add", [1], _logger,
                    1, profiles, SeConstants.MmToM(request.ThicknessMm),
                    SeConstants.SeWebNormal, SeConstants.SeWebExtendToNext, SeConstants.SeWebProfileExtend)!;
            ReferenceResolver.ValidateFeatureStatus(web, "Rib");
            built.Hide();
            return new OperationResult(true, $"Added {request.ThicknessMm:F2} mm structural rib.", ComInterop.TryGetName(web, "Rib"));
        }, ct);

    public Task<OperationResult> CreateDatumPlaneAsync(PlaneReference basePlane, double offsetMm = 0, double? angleDegrees = null, string? name = null, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "CreateDatumPlane", SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument, SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            dynamic parent = ReferenceResolver.ResolveRefPlane(doc, basePlane, 0);
            dynamic created;

            if (angleDegrees.HasValue && Math.Abs(angleDegrees.Value) > 1e-6)
            {
                dynamic angleParent = Math.Abs(offsetMm) > 1e-6
                    ? ReferenceResolver.ResolveRefPlane(doc, basePlane, offsetMm)
                    : parent;

                int[] candidatePivots = basePlane.Kind == PlaneReferenceKind.Standard && basePlane.Standard == StandardPlane.TopXY
                    ? [(int)StandardPlane.FrontXZ, (int)StandardPlane.RightYZ]
                    : [(int)StandardPlane.TopXY, (int)StandardPlane.FrontXZ, (int)StandardPlane.RightYZ];

                created = null!;
                Exception? lastEx = null;
                foreach (int pivotIdx in candidatePivots)
                {
                    try
                    {
                        dynamic pivotPlane = doc.RefPlanes.Item(pivotIdx);
                        created = doc.RefPlanes.AddAngularByAngle(
                            angleParent, SeConstants.DegToRad(angleDegrees.Value),
                            SeConstants.IgNormalSide, pivotPlane, SeConstants.IgPivotStart, false);
                        lastEx = null;
                        break;
                    }
                    catch (Exception ex)
                    {
                        _logger.LogDebug(ex, "AddAngularByAngle pivot RefPlane #{Pivot} failed; trying next candidate.", pivotIdx);
                        lastEx = ex;
                    }
                }
                if (lastEx is not null || created is null)
                    throw new InvalidOperationException($"Failed to create angled datum plane ({angleDegrees.Value:F2}°) from {basePlane}.", lastEx);

                if (!string.IsNullOrWhiteSpace(name) && !ComInterop.TrySetProperty((object)created, "Name", name.Trim()))
                    throw new InvalidOperationException($"Created angled datum plane, but Solid Edge rejected assigning name '{name.Trim()}'.");
                string datumName = ComInterop.TryGetName(created, $"RefPlane_{(int)doc.RefPlanes.Count}");
                return new OperationResult(true, $"Created datum plane '{datumName}' angled {angleDegrees.Value:F2}° from {basePlane}.", datumName);
            }

            int side = offsetMm >= 0 ? SeConstants.IgNormalSide : SeConstants.IgReverseNormalSide;
            created = ComInterop.Invoke((object)doc.RefPlanes, "AddParallelByDistance", _logger,
                (object)parent, SeConstants.MmToM(Math.Abs(offsetMm)), side, Type.Missing, Type.Missing, false)!;
            if (!string.IsNullOrWhiteSpace(name) && !ComInterop.TrySetProperty((object)created, "Name", name.Trim()))
                throw new InvalidOperationException($"Created datum plane, but Solid Edge rejected assigning name '{name.Trim()}'.");
            string createdName = ComInterop.TryGetName(created, $"RefPlane_{(int)doc.RefPlanes.Count}");
            return new OperationResult(true, $"Created datum plane '{createdName}' offset {offsetMm:F2} mm from {basePlane}.", createdName);
        }, ct);
}
