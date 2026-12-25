using System.Text.Json;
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
            if (!double.IsFinite(depthMm) || depthMm <= 0)
                throw new ArgumentOutOfRangeException(nameof(depthMm), "Extrusion depth must be a finite positive number.");
            if (!double.IsFinite(sketch.PlaneOffsetMm))
                throw new ArgumentOutOfRangeException(nameof(sketch), "PlaneOffsetMm must be a finite number.");

            var loops = SketchProfileBuilder.ResolveClosedLoops(sketch.PointsMm, sketch.LoopsMm, sketch.HoleLoopsMm);
            // Pre-validate every loop before mutating Solid Edge document state
            var preparedLoops = new List<IReadOnlyList<Point2D>>(loops.Count);
            foreach (var loop in loops)
                preparedLoops.Add(SketchProfileBuilder.PrepareClosedPolygonMm(loop));

            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "ExtrudePolygon", SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument, SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            ReferenceResolver.EnsureOrderedMode(doc);
            dynamic refPlane = ReferenceResolver.ResolveRefPlane(doc, sketch.Plane, sketch.PlaneOffsetMm);

            var builder = SketchProfileBuilder.Begin(doc, refPlane, _logger);
            foreach (var loop in preparedLoops)
                builder.AddClosedPolygon(loop);

            var built = builder.CompleteClosed("Polygon", allowNested: preparedLoops.Count > 1);
            string featName = ExtrudeProfileInternal(doc, built.Profile, depthMm, direction, isCutout);
            built.Hide();
            ReferenceResolver.FitActiveView(doc);

            int totalPts = preparedLoops.Sum(l => l.Count);
            string desc = preparedLoops.Count == 1
                ? $"{(isCutout ? "Cut" : "Extruded")} {totalPts}-point polygon by {depthMm:F2} mm."
                : $"{(isCutout ? "Cut" : "Extruded")} {preparedLoops.Count}-loop ({totalPts} total pts) polygon sketch by {depthMm:F2} mm.";
            return new OperationResult(true, desc, featName, new { LoopCount = preparedLoops.Count, TotalPoints = totalPts });
        }, ct);

    private static readonly JsonSerializerOptions BatchSliceJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() }
    };

    public Task<OperationResult> BatchExtrudePolygonsAsync(BatchExtrudePolygonsRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            ArgumentNullException.ThrowIfNull(request);
            IReadOnlyList<BatchSliceItem>? slices = request.Slices;
            if (!string.IsNullOrWhiteSpace(request.SlicesFilePath))
            {
                string fullPath = Path.GetFullPath(request.SlicesFilePath);
                if (!File.Exists(fullPath))
                    throw new FileNotFoundException($"Slices JSON file not found: {fullPath}", fullPath);
                string json = File.ReadAllText(fullPath);
                slices = JsonSerializer.Deserialize<List<BatchSliceItem>>(json, BatchSliceJsonOptions);
            }
            if (slices is null || slices.Count == 0)
                throw new ArgumentException("BatchExtrudePolygons requires at least one slice (via SlicesFilePath or Slices).", nameof(request));

            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "BatchExtrudePolygons", SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument, SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            ReferenceResolver.EnsureOrderedMode(doc);

            dynamic app = _session.GetApplicationOnSta();
            bool prevScreenUpdating = true;
            try { prevScreenUpdating = (bool)app.ScreenUpdating; } catch { /* best effort */ }

            int createdCount = 0;
            var failedIndices = new List<int>();
            var errors = new List<string>();
            var createdFeatureNames = new List<string>(slices.Count);

            try
            {
                try { app.ScreenUpdating = false; } catch { /* best effort */ }

                for (int i = 0; i < slices.Count; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    var slice = slices[i];
                    try
                    {
                        if (slice is null)
                            throw new ArgumentException($"Slice #{i} is null.");
                        if (!double.IsFinite(slice.ThicknessMm) || slice.ThicknessMm <= 0)
                            throw new ArgumentOutOfRangeException(nameof(slice.ThicknessMm), $"Slice #{i} ThicknessMm must be finite and > 0.");
                        if (!double.IsFinite(slice.PlaneOffsetMm))
                            throw new ArgumentOutOfRangeException(nameof(slice.PlaneOffsetMm), $"Slice #{i} PlaneOffsetMm must be finite.");

                        var loops = SketchProfileBuilder.ResolveClosedLoops(slice.PolygonPointsMm, slice.LoopsMm, slice.HoleLoopsMm);
                        var preparedLoops = new List<IReadOnlyList<Point2D>>(loops.Count);
                        foreach (var loop in loops)
                            preparedLoops.Add(SketchProfileBuilder.PrepareClosedPolygonMm(loop));

                        var planeRef = PlaneReference.Parse(string.IsNullOrWhiteSpace(slice.Plane) ? "TopXY" : slice.Plane);
                        dynamic refPlane = ReferenceResolver.ResolveRefPlane(doc, planeRef, slice.PlaneOffsetMm);

                        var builder = SketchProfileBuilder.Begin(doc, refPlane, _logger);
                        foreach (var loop in preparedLoops)
                            builder.AddClosedPolygon(loop);

                        var built = builder.CompleteClosed($"BatchSlice_{i}", allowNested: preparedLoops.Count > 1);
                        int beforeModelCount = (int)doc.Models.Count;
                        int beforeFeatCount = beforeModelCount > 0 ? (int)ReferenceResolver.GetPrimaryModel(doc, requireBody: false).Features.Count : 0;
                        try
                        {
                            string featName = ExtrudeProfileInternal(doc, built.Profile, slice.ThicknessMm, slice.Direction, slice.IsCutout);
                            built.Hide();
                            createdFeatureNames.Add(featName);
                            createdCount++;
                        }
                        catch
                        {
                            if (request.DeleteFailedFeatures)
                            {
                                try
                                {
                                    if ((int)doc.Models.Count > 0)
                                    {
                                        dynamic mod = ReferenceResolver.GetPrimaryModel(doc, requireBody: false);
                                        dynamic feats = mod.Features;
                                        for (int fi = (int)feats.Count; fi > beforeFeatCount; fi--)
                                        {
                                            if ((int)doc.Models.Count == 0)
                                            {
                                                ClearPendingNewBody(doc);
                                                break;
                                            }
                                            int liveCount = (int)feats.Count;
                                            if (fi > liveCount) fi = liveCount;
                                            if (fi <= beforeFeatCount) break;
                                            dynamic cand = feats.Item(fi);
                                            if (ReferenceResolver.TryReadFeatureStatus((object)cand, out int st, out _, _logger) &&
                                                st == SeConstants.IgFeatureFailed)
                                            {
                                                try { cand.Delete(); } catch { /* best effort */ }
                                            }
                                        }
                                        if ((int)doc.Models.Count < beforeModelCount)
                                            ClearPendingNewBody(doc);
                                    }
                                }
                                catch { /* best effort */ }
                            }
                            try { built.Hide(); } catch { /* rollback */ }
                            try { ((dynamic)built.Profile).Parent.Delete(); } catch { /* rollback */ }
                            throw;
                        }
                    }
                    catch (Exception ex) when (request.ContinueOnError)
                    {
                        failedIndices.Add(i);
                        errors.Add($"Slice[{i}]: {ex.Message}");
                        _logger.LogWarning(ex, "BatchExtrudePolygons slice {Index} failed (continuing).", i);
                    }
                }

                // Optional boolean union if multiple separate design bodies were created
                if (request.BooleanUnion && (int)doc.Models.Count > 1)
                {
                    dynamic targetModel = doc.Models.Item(1);
                    int bodyCount = (int)doc.Models.Count;
                    var toolBodies = new List<object>(bodyCount - 1);
                    for (int m = 2; m <= bodyCount; m++)
                    {
                        dynamic tm = doc.Models.Item(m);
                        if (tm.Body is not null)
                            toolBodies.Add((object)tm.Body);
                    }
                    if (toolBodies.Count > 0)
                    {
                        dynamic? unionFeat = ComInterop.InvokeByRef(
                            (object)targetModel.BooleanFeatures,
                            "Add",
                            [1],
                            _logger,
                            toolBodies.Count,
                            ComInterop.ToDispatchArray(toolBodies.ToArray()),
                            SeConstants.SeBooleanUnite);
                        if (unionFeat is null)
                            throw new InvalidOperationException("Solid Edge BooleanFeatures.Add returned null during BatchExtrudePolygons BooleanUnion.");
                        ReferenceResolver.ValidateFeatureStatus(unionFeat, "BatchBooleanUnion");
                    }
                }
            }
            finally
            {
                try { app.ScreenUpdating = prevScreenUpdating; } catch { /* best effort */ }
            }

            double totalVolumeMm3 = 0;
            int modelCount = (int)doc.Models.Count;
            for (int m = 1; m <= modelCount; m++)
            {
                try
                {
                    dynamic mod = doc.Models.Item(m);
                    if (mod.Body is not null)
                        totalVolumeMm3 += Convert.ToDouble(mod.Body.Volume) * 1e9;
                }
                catch { /* best effort */ }
            }
            totalVolumeMm3 = Math.Round(totalVolumeMm3, 4);
            ReferenceResolver.FitActiveView(doc);

            return new OperationResult(
                createdCount > 0 && failedIndices.Count == 0,
                $"Batch extruded {createdCount}/{slices.Count} slice(s) in a single STA transaction (failed: {failedIndices.Count}, volume: {totalVolumeMm3:F2} mm³).",
                createdFeatureNames.LastOrDefault(),
                new
                {
                    TotalSlices = slices.Count,
                    CreatedFeatureCount = createdCount,
                    FailedSliceIndices = failedIndices,
                    Errors = errors,
                    BodyCount = modelCount,
                    VolumeCubicMm = totalVolumeMm3
                });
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
        ListFeaturesAsync(bodyNameOrIndex: null, ct);

    public Task<IReadOnlyList<FeatureInfo>> ListFeaturesAsync(string? bodyNameOrIndex, CancellationToken ct = default) =>
        _session.RunOnStaAsync<IReadOnlyList<FeatureInfo>>(() =>
        {
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "ListFeatures",
                SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument,
                SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            var list = new List<FeatureInfo>();
            if ((int)doc.Models.Count == 0 && string.IsNullOrWhiteSpace(bodyNameOrIndex)) return list;

            dynamic targetModel = string.IsNullOrWhiteSpace(bodyNameOrIndex)
                ? ReferenceResolver.GetPrimaryModel(doc, requireBody: false)
                : ReferenceResolver.ResolveModelByNameOrIndex((object)doc, bodyNameOrIndex, requireBody: false).Model;
            dynamic features = targetModel.Features;
            int count = (int)features.Count;
            for (int i = 1; i <= count; i++)
            {
                dynamic f = features.Item(i);
                string name = ComInterop.TryGetName(f, $"Feature_{i}");
                string ftype = "";
                bool suppressed = false;
                try
                {
                    object? rawType = f.Type;
                    if (rawType is not null)
                    {
                        ftype = int.TryParse(rawType.ToString(), out int typeCode)
                            ? SeConstants.FormatFeatureType(typeCode)
                            : rawType.ToString() ?? "";
                    }
                }
                catch (Exception ex) { _logger.LogDebug(ex, "Could not read Feature[{Index}].Type.", i); }
                try { suppressed = Convert.ToBoolean(f.Suppress); }
                catch (Exception ex) { _logger.LogDebug(ex, "Could not read Feature[{Index}].Suppress.", i); }

                string? statusLabel = null;
                bool isFailed = false;
                string? statusDesc = null;
                if (ReferenceResolver.TryReadFeatureStatus((object)f, out int statusCode, out string desc, _logger))
                {
                    statusLabel = SeConstants.FormatFeatureStatus(statusCode);
                    isFailed = statusCode == SeConstants.IgFeatureFailed;
                    statusDesc = string.IsNullOrWhiteSpace(desc) ? null : desc;
                }
                else if (suppressed)
                {
                    statusLabel = "Suppressed";
                }

                list.Add(new FeatureInfo(i, name, ftype, suppressed, statusLabel, isFailed, statusDesc));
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

    public Task<OperationResult> VariableFilletEdgesAsync(VariableFilletRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            ArgumentNullException.ThrowIfNull(request);
            if (request.EdgeIndex < 1)
                throw new ArgumentOutOfRangeException(nameof(request), "EdgeIndex must be >= 1.");
            if (!double.IsFinite(request.StartRadiusMm) || request.StartRadiusMm <= 0 ||
                !double.IsFinite(request.EndRadiusMm) || request.EndRadiusMm <= 0)
                throw new ArgumentOutOfRangeException(nameof(request), "StartRadiusMm and EndRadiusMm must be finite positive values in mm.");

            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "VariableFilletEdges", SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument, SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            EnsureNoPendingNewBody(doc, nameof(VariableFilletEdgesAsync));
            ReferenceResolver.EnsureOrderedMode(doc);
            dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);
            dynamic allEdges = model.Body.Edges(SeConstants.IgQueryAll);
            int edgeCount = (int)allEdges.Count;
            if (request.EdgeIndex > edgeCount)
                throw new ArgumentOutOfRangeException(nameof(request), $"Edge index {request.EdgeIndex} is out of range (1..{edgeCount}).");

            dynamic edge = allEdges.Item(request.EdgeIndex);
            dynamic? startVertex = null;
            dynamic? endVertex = null;
            try { startVertex = edge.StartVertex; } catch { /* handled below */ }
            try { endVertex = edge.EndVertex; } catch { /* handled below */ }
            if (startVertex is null || endVertex is null)
                throw new InvalidOperationException($"Edge #{request.EdgeIndex} does not have distinct StartVertex/EndVertex (closed periodic edges require splitting or constant-radius fillet).");

            int rollOpt = request.RollAcrossTangentEdges ? 66 : 67; // igRndRollAcrossTangentEdgesOn=66 / Off=67
            dynamic? round = ComInterop.InvokeByRef(
                (object)model.Rounds,
                "AddVariable",
                [1, 3, 4],
                _logger,
                1,
                ComInterop.ToDispatchArray((object)edge),
                2,
                ComInterop.ToDispatchArray((object)startVertex, (object)endVertex),
                new[] { SeConstants.MmToM(request.StartRadiusMm), SeConstants.MmToM(request.EndRadiusMm) },
                rollOpt);
            if (round is null)
                throw new InvalidOperationException($"Solid Edge failed to create variable fillet on edge #{request.EdgeIndex}.");

            ReferenceResolver.ValidateFeatureStatus(round, "VariableRound");
            ReferenceResolver.FitActiveView(doc);
            return new OperationResult(
                true,
                $"Applied variable-radius fillet R{request.StartRadiusMm:F2} -> R{request.EndRadiusMm:F2} mm on edge #{request.EdgeIndex}.",
                ComInterop.TryGetName(round, "VariableRound"),
                new { request.EdgeIndex, request.StartRadiusMm, request.EndRadiusMm });
        }, ct);

    public Task<OperationResult> FaceBlendAsync(FaceBlendRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            ArgumentNullException.ThrowIfNull(request);
            if (request.Face1Index < 1 || request.Face2Index < 1)
                throw new ArgumentOutOfRangeException(nameof(request), "Face1Index and Face2Index must be >= 1.");
            if (request.Face1Index == request.Face2Index)
                throw new ArgumentException("Face1Index and Face2Index must be distinct faces.", nameof(request));
            if (!double.IsFinite(request.RadiusMm) || request.RadiusMm <= 0)
                throw new ArgumentOutOfRangeException(nameof(request), "RadiusMm must be a finite positive value in mm.");

            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "FaceBlend", SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument, SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            EnsureNoPendingNewBody(doc, nameof(FaceBlendAsync));
            ReferenceResolver.EnsureOrderedMode(doc);
            dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);
            dynamic allFaces = model.Body.Faces(SeConstants.IgQueryAll);
            int faceCount = (int)allFaces.Count;
            if (request.Face1Index > faceCount)
                throw new ArgumentOutOfRangeException(nameof(request), $"Face1Index {request.Face1Index} is out of range (1..{faceCount}).");
            if (request.Face2Index > faceCount)
                throw new ArgumentOutOfRangeException(nameof(request), $"Face2Index {request.Face2Index} is out of range (1..{faceCount}).");

            dynamic f1 = allFaces.Item(request.Face1Index);
            dynamic f2 = allFaces.Item(request.Face2Index);

            // When both faces belong to the solid body and share boundary edge(s) with TrimInput+TrimOutput,
            // fillet the shared face-to-face edge(s) directly on the solid body so the watertight solid is preserved
            // (AddSurfaceBlend detaches solid faces into an open sheet on convex solid corners).
            if (request.TrimInput && request.TrimOutput)
            {
                List<object> sharedEdges = FindSharedEdgesBetweenFaces((object)f1, (object)f2, _logger);
                if (sharedEdges.Count > 0)
                {
                    var radii = Enumerable.Repeat(SeConstants.MmToM(request.RadiusMm), sharedEdges.Count).ToArray();
                    dynamic? solidBlend = model.Rounds.Add(sharedEdges.Count, sharedEdges.ToArray(), radii);
                    if (solidBlend is null)
                        throw new InvalidOperationException($"Solid Edge Rounds.Add returned null for face blend between faces #{request.Face1Index} and #{request.Face2Index}.");
                    ReferenceResolver.ValidateFeatureStatus(solidBlend, "FaceBlend");
                    ReferenceResolver.FitActiveView(doc);
                    return new OperationResult(
                        true,
                        $"Applied R{request.RadiusMm:F2} mm solid face-to-face blend between face #{request.Face1Index} and face #{request.Face2Index} ({sharedEdges.Count} shared edge(s)).",
                        ComInterop.TryGetName(solidBlend, "FaceBlend"),
                        new { request.Face1Index, request.Face2Index, request.RadiusMm, SharedEdgeCount = sharedEdges.Count });
                }
            }

            int side1 = request.ReverseFace1Side ? SeConstants.IgRight : SeConstants.IgLeft;
            int side2 = request.ReverseFace2Side ? SeConstants.IgRight : SeConstants.IgLeft;

            dynamic? blend = model.Rounds.AddSurfaceBlend(
                (object)f1, side1,
                (object)f2, side2,
                SeConstants.MmToM(request.RadiusMm),
                request.TrimInput,
                request.TrimOutput);
            if (blend is null)
                throw new InvalidOperationException($"Solid Edge failed to create face blend between faces #{request.Face1Index} and #{request.Face2Index}.");

            ReferenceResolver.ValidateFeatureStatus(blend, "FaceBlend");
            ReferenceResolver.FitActiveView(doc);
            return new OperationResult(
                true,
                $"Applied R{request.RadiusMm:F2} mm face-to-face blend between face #{request.Face1Index} and face #{request.Face2Index}.",
                ComInterop.TryGetName(blend, "FaceBlend"),
                new { request.Face1Index, request.Face2Index, request.RadiusMm });
        }, ct);

    private static List<object> FindSharedEdgesBetweenFaces(object f1Obj, object f2Obj, ILogger logger)
    {
        dynamic f1 = f1Obj;
        dynamic f2 = f2Obj;
        var shared = new List<object>();
        try
        {
            dynamic e1Coll = f1.Edges;
            dynamic e2Coll = f2.Edges;
            int c1 = (int)e1Coll.Count;
            int c2 = (int)e2Coll.Count;
            var ids1 = new HashSet<int>();
            for (int i = 1; i <= c1; i++)
            {
                try { ids1.Add(Convert.ToInt32(e1Coll.Item(i).ID)); }
                catch (Exception ex) { logger.LogDebug(ex, "Could not read Face1 Edge[{Idx}].ID.", i); }
            }
            for (int j = 1; j <= c2; j++)
            {
                dynamic e2 = e2Coll.Item(j);
                try
                {
                    if (ids1.Contains(Convert.ToInt32(e2.ID)))
                        shared.Add((object)e2);
                }
                catch (Exception ex) { logger.LogDebug(ex, "Could not read Face2 Edge[{Idx}].ID.", j); }
            }
        }
        catch (Exception ex) { logger.LogDebug(ex, "Shared-edge detection failed; falling back to AddSurfaceBlend."); }
        return shared;
    }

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

    internal static int ResolveLoftContinuityConstant(string? continuity, bool isBlueSurf)
    {
        if (string.IsNullOrWhiteSpace(continuity))
            return isBlueSurf ? SeConstants.IgNatural : SeConstants.IgNone;

        return continuity.Trim().ToUpperInvariant() switch
        {
            "NATURAL" or "NONE" => isBlueSurf ? SeConstants.IgNatural : SeConstants.IgNone,
            "NORMAL" or "NORMALTOSECTION" or "NORMALTOPLANE" => SeConstants.IgNormal,
            "TANGENT" or "G1" => SeConstants.IgTangent,
            "CURVATURE" or "CURVATURECONTINUOUS" or "G2" => SeConstants.IgCurvatureContinuous,
            _ => throw new ArgumentException(
                $"Unsupported continuity '{continuity}'. Expected Natural, NormalToSection (NormalToPlane), Tangent (G1), or Curvature (G2).",
                nameof(continuity))
        };
    }

    internal static bool IsPlanarGuideCurve(IReadOnlyList<Point3D> pts)
    {
        const double planarTol = 1e-4;
        return pts.All(p => Math.Abs(p.X - pts[0].X) <= planarTol) ||
               pts.All(p => Math.Abs(p.Y - pts[0].Y) <= planarTol) ||
               pts.All(p => Math.Abs(p.Z - pts[0].Z) <= planarTol);
    }

    internal static (object KpcFeature, object CurveEdge) Build3DKeyPointGuideCurve(object docObj, LoftGuideCurve gc, ILogger logger)
    {
        dynamic doc = docObj;
        int n = gc.PointsMm.Count;
        double[] coordsM = new double[n * 3];
        int[] ptTypes = new int[n];
        int[] kpTypes = new int[n];
        for (int i = 0; i < n; i++)
        {
            coordsM[i * 3] = SeConstants.MmToM(gc.PointsMm[i].X);
            coordsM[i * 3 + 1] = SeConstants.MmToM(gc.PointsMm[i].Y);
            coordsM[i * 3 + 2] = SeConstants.MmToM(gc.PointsMm[i].Z);
            ptTypes[i] = SeConstants.IgSpacePoint;
            kpTypes[i] = 0;
        }

        int beforeConstCount = (int)doc.Constructions.Count;
        dynamic? kpc = ComInterop.InvokeByRef(
            (object)doc.Constructions.KeyPointCurves,
            "AddEx",
            [1, 2, 3, 4],
            logger,
            n,
            ptTypes,
            ComInterop.NullDispatchArray(n),
            kpTypes,
            coordsM,
            SeConstants.SeKeypointEndConditionNatural,
            SeConstants.SeKeypointEndConditionNatural);
        if (kpc is null)
            throw new InvalidOperationException("Solid Edge KeyPointCurves.AddEx returned null for 3D guide curve.");

        ReferenceResolver.ValidateFeatureStatus(kpc, "KeyPointCurve3DGuide");
        int afterConstCount = (int)doc.Constructions.Count;
        if (afterConstCount <= beforeConstCount)
            throw new InvalidOperationException("KeyPointCurves.AddEx did not create a construction curve body.");

        dynamic cm = doc.Constructions.Item(afterConstCount);
        dynamic edges = cm.Body.Edges(SeConstants.IgQueryAll);
        if ((int)edges.Count < 1)
            throw new InvalidOperationException("KeyPointCurves.AddEx created a construction body with 0 edges.");

        return ((object)kpc, (object)edges.Item(1));
    }

    public Task<OperationResult> LoftProfilesAsync(LoftRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            ArgumentNullException.ThrowIfNull(request);
            if (request.Sections is null || request.Sections.Count < 2)
                throw new ArgumentException("Loft requires at least 2 cross-sections.", nameof(request));
            if (request.FitToleranceMm.HasValue && (!double.IsFinite(request.FitToleranceMm.Value) || request.FitToleranceMm.Value < 0))
                throw new ArgumentOutOfRangeException(nameof(request), "FitToleranceMm must be a finite non-negative number.");
            if (!double.IsFinite(request.StartContinuityMagnitude) || request.StartContinuityMagnitude < 0 ||
                !double.IsFinite(request.EndContinuityMagnitude) || request.EndContinuityMagnitude < 0)
                throw new ArgumentOutOfRangeException(nameof(request), "Continuity magnitudes must be finite non-negative numbers.");

            int startTanType = ResolveLoftContinuityConstant(request.StartContinuity, isBlueSurf: false);
            int endTanType = ResolveLoftContinuityConstant(request.EndContinuity, isBlueSurf: false);
            double startTanMag = startTanType == SeConstants.IgNone ? 0.0 : request.StartContinuityMagnitude;
            double endTanMag = endTanType == SeConstants.IgNone ? 0.0 : request.EndContinuityMagnitude;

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
                else if (s.ShapeType.Equals("Spline", StringComparison.OrdinalIgnoreCase) ||
                         (s.ShapeType.Equals("Polygon", StringComparison.OrdinalIgnoreCase) && request.SmoothSpline))
                {
                    var loops = SketchProfileBuilder.ResolveClosedLoops(s.PolygonPointsMm, s.LoopsMm, s.HoleLoopsMm);
                    foreach (var loop in loops)
                        _ = SketchProfileBuilder.PrepareClosedBSplineCoordsM(loop, request.FitToleranceMm, allowTriangleSubdivide: request.SmoothSpline);
                }
                else if (s.ShapeType.Equals("Polygon", StringComparison.OrdinalIgnoreCase))
                {
                    var loops = SketchProfileBuilder.ResolveClosedLoops(s.PolygonPointsMm, s.LoopsMm, s.HoleLoopsMm);
                    foreach (var loop in loops)
                        _ = SketchProfileBuilder.PrepareClosedPolygonMm(loop, request.FitToleranceMm);
                }
                else
                {
                    throw new ArgumentException($"Unsupported loft section ShapeType '{s.ShapeType}'. Expected Circle, Rectangle, Polygon, Ellipse, or Spline.", nameof(request));
                }
            }

            // Pre-validate optional 3D guide curves before mutating document state (#46, #51)
            bool hasNonPlanarGuide = false;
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

                    if (!IsPlanarGuideCurve(gc.PointsMm))
                        hasNonPlanarGuide = true;
                }
            }

            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "LoftProfiles", SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument, SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            ReferenceResolver.EnsureOrderedMode(doc);

            // When non-planar 3D guide rails are provided (#51), route through native 3D KeyPointCurves + capped BlueSurf
            // (Solid Edge AddLoftedProtrusion only accepts planar Profile guides, whereas BlueSurfs.Add natively consumes
            // 3D KeyPointCurve construction edges + G1/G2 continuity + WantEndCaps).
            if (hasNonPlanarGuide)
            {
                if (request.IsCutout)
                    throw new ArgumentException("Non-planar 3D guide curves are supported for protrusion/surface lofts (IsCutout=false); use planar guide curves or Boolean subtract for cutouts.", nameof(request));

                for (int i = 0; i < request.Sections.Count; i++)
                {
                    for (int prev = 0; prev < i; prev++)
                    {
                        if (Math.Abs(request.Sections[i].PlaneOffsetMm - request.Sections[prev].PlaneOffsetMm) < 1e-4)
                            throw new ArgumentException($"Loft sections #{prev + 1} and #{i + 1} lie on coincident planes (PlaneOffsetMm={request.Sections[i].PlaneOffsetMm}).", nameof(request));
                    }
                }

                var bsRes = CreateBlueSurfOnSta((object)doc, new BlueSurfRequest(
                    Sections: request.Sections,
                    BasePlane: request.BasePlane,
                    WantEndCaps: true,
                    Periodic: false,
                    GuideCurves: request.GuideCurves,
                    StartContinuity: request.StartContinuity,
                    StartContinuityMagnitude: request.StartContinuityMagnitude,
                    EndContinuity: request.EndContinuity,
                    EndContinuityMagnitude: request.EndContinuityMagnitude,
                    SmoothSpline: request.SmoothSpline,
                    FitToleranceMm: request.FitToleranceMm,
                    AlignStartVertices: request.AlignStartVertices));
                return bsRes with
                {
                    Message = $"{bsRes.Message} (Non-planar 3D guide rails routed via capped BlueSurf construction body; use cad_stitch_surfaces to convert to a solid design body if needed.)"
                };
            }

            // When planar guide curves are provided (#46), build open planar guide Profiles and pass them to
            // Solid Edge's Models.AddLoftedProtrusion / LoftedProtrusions.AddSimple with full rollback on error.
            if (request.GuideCurves is { Count: > 0 })
            {
                return LoftProfilesWithGuideCurvesOnSta((object)doc, request, startTanType, startTanMag, endTanType, endTanMag);
            }

            var sections = new object[request.Sections.Count];
            var sectionTypes = new object[request.Sections.Count];
            var origins = new object[request.Sections.Count];
            var segMaps = new object[request.Sections.Count];
            var builtSections = new List<BuiltProfile>(request.Sections.Count);
            Point2D? prevStartMm = null;

            try
            {
                for (int i = 0; i < request.Sections.Count; i++)
                {
                    var s = request.Sections[i];
                    dynamic rp = ReferenceResolver.ResolveRefPlane(doc, request.BasePlane, s.PlaneOffsetMm);
                    var built = BuildLoftSectionProfile(doc, rp, s, i + 1, request.SmoothSpline, request.FitToleranceMm, request.AlignStartVertices ? prevStartMm : null, out Point2D? sectionStartMm);
                    if (sectionStartMm is not null)
                        prevStartMm = sectionStartMm;

                    built.Hide();
                    builtSections.Add(built);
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
                        startTanType, startTanMag,
                        endTanType, endTanMag)!;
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
                        startTanType,
                        endTanType)!;
                    ReferenceResolver.ValidateFeatureStatus(feat, request.IsCutout ? "LoftedCutout" : "LoftedProtrusion");
                    featName = ComInterop.TryGetName(feat, request.IsCutout ? "LoftedCutout" : "LoftedProtrusion");
                }

                ReferenceResolver.FitActiveView(doc);
                return new OperationResult(
                    true,
                    $"Created {request.Sections.Count}-section lofted {(request.IsCutout ? "cutout" : "protrusion")} (smoothSpline={request.SmoothSpline}, start={request.StartContinuity}, end={request.EndContinuity}).",
                    featName,
                    new { SectionCount = request.Sections.Count, request.SmoothSpline, request.StartContinuity, request.EndContinuity });
            }
            catch
            {
                for (int k = builtSections.Count - 1; k >= 0; k--)
                {
                    try { ((dynamic)builtSections[k].Profile).Parent.Delete(); }
                    catch (Exception delEx) { _logger.LogDebug(delEx, "Could not delete orphaned loft section profile set during rollback."); }
                }
                throw;
            }
        }, ct);

    private BuiltProfile BuildLoftSectionProfile(
        dynamic doc,
        dynamic rp,
        LoftSection s,
        int sectionNumber,
        bool smoothSpline,
        double? fitToleranceMm,
        Point2D? alignToStartMm,
        out Point2D? resolvedStartMm)
    {
        resolvedStartMm = null;
        var builder = SketchProfileBuilder.Begin(doc, rp, _logger);
        bool allowNested = false;

        if (s.ShapeType.Equals("Circle", StringComparison.OrdinalIgnoreCase))
        {
            builder.AddCircle(s.CenterXMm, s.CenterYMm, s.DiameterMm!.Value);
            resolvedStartMm = new Point2D(s.CenterXMm + s.DiameterMm.Value / 2.0, s.CenterYMm);
        }
        else if (s.ShapeType.Equals("Rectangle", StringComparison.OrdinalIgnoreCase))
        {
            builder.AddRectangle(s.CenterXMm, s.CenterYMm, s.WidthMm!.Value, s.DepthMm!.Value);
            resolvedStartMm = new Point2D(s.CenterXMm - s.WidthMm.Value / 2.0, s.CenterYMm - s.DepthMm.Value / 2.0);
        }
        else if (s.ShapeType.Equals("Ellipse", StringComparison.OrdinalIgnoreCase))
        {
            builder.AddEllipse(s.CenterXMm, s.CenterYMm, s.WidthMm!.Value, s.DepthMm!.Value);
            resolvedStartMm = new Point2D(s.CenterXMm + s.WidthMm.Value / 2.0, s.CenterYMm);
        }
        else if (s.ShapeType.Equals("Spline", StringComparison.OrdinalIgnoreCase) ||
                 (s.ShapeType.Equals("Polygon", StringComparison.OrdinalIgnoreCase) && smoothSpline))
        {
            var loops = SketchProfileBuilder.ResolveClosedLoops(s.PolygonPointsMm, s.LoopsMm, s.HoleLoopsMm);
            allowNested = loops.Count > 1;
            for (int li = 0; li < loops.Count; li++)
            {
                builder.AddClosedBSpline(
                    loops[li],
                    order: 3,
                    fitToleranceMm: fitToleranceMm,
                    alignToStartMm: li == 0 ? alignToStartMm : null,
                    allowTriangleSubdivide: smoothSpline);
            }
        }
        else
        {
            var loops = SketchProfileBuilder.ResolveClosedLoops(s.PolygonPointsMm, s.LoopsMm, s.HoleLoopsMm);
            allowNested = loops.Count > 1;
            for (int li = 0; li < loops.Count; li++)
            {
                var prepared = SketchProfileBuilder.PrepareClosedPolygonMm(loops[li], fitToleranceMm, li == 0 ? alignToStartMm : null);
                if (li == 0)
                    resolvedStartMm = prepared[0];
                builder.AddClosedPolygon(prepared);
            }
        }

        var completed = builder.CompleteClosed($"LoftSection_{sectionNumber}", allowNested: allowNested);
        resolvedStartMm ??= new Point2D(SeConstants.MToMm(completed.OriginOnCurveM[0]), SeConstants.MToMm(completed.OriginOnCurveM[1]));
        return completed;
    }

    private OperationResult LoftProfilesWithGuideCurvesOnSta(object docObj, LoftRequest request, int startTanType, double startTanMag, int endTanType, double endTanMag)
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
            var sections = new object[n];
            var sectionTypes = new object[n];
            var origins = new object[n];
            var segMaps = new object[n];
            Point2D? prevStartMm = null;

            for (int i = 0; i < n; i++)
            {
                var s = request.Sections[i];
                dynamic rp = ReferenceResolver.ResolveRefPlane(doc, request.BasePlane, s.PlaneOffsetMm);
                var built = BuildLoftSectionProfile(doc, rp, s, i + 1, request.SmoothSpline, request.FitToleranceMm, request.AlignStartVertices ? prevStartMm : null, out Point2D? sectionStartMm);
                if (sectionStartMm is not null)
                    prevStartMm = sectionStartMm;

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
                    startTanType, startTanMag,
                    endTanType, endTanMag,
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
                    startTanType,
                    endTanType,
                    guideCurveObjs.Count, guideArr)!;
                ReferenceResolver.ValidateFeatureStatus(feat, request.IsCutout ? "GuidedLoftedCutout" : "GuidedLoftedProtrusion");
                featName = ComInterop.TryGetName(feat, request.IsCutout ? "LoftedCutout" : "LoftedProtrusion");
            }

            foreach (var p in createdProfiles)
                SketchProfileBuilder.HideProfileSet((object)p, _logger);

            ReferenceResolver.FitActiveView(doc);
            return new OperationResult(
                true,
                $"Created {n}-section guided loft {(request.IsCutout ? "cutout" : "protrusion")} with {request.GuideCurves!.Count} guide curve(s).",
                featName,
                new { SectionCount = n, GuideCurveCount = request.GuideCurves!.Count, request.SmoothSpline, request.StartContinuity, request.EndContinuity });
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
        IReadOnlyList<UniqueFaceThickness>? uniqueFaceThicknesses = null,
        CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (!double.IsFinite(wallThicknessMm) || wallThicknessMm <= 0)
                throw new ArgumentOutOfRangeException(nameof(wallThicknessMm), "Wall thickness must be a finite positive number.");

            if (uniqueFaceThicknesses is { Count: > 0 })
            {
                for (int i = 0; i < uniqueFaceThicknesses.Count; i++)
                {
                    var u = uniqueFaceThicknesses[i] ?? throw new ArgumentException($"UniqueFaceThickness entry #{i + 1} cannot be null.", nameof(uniqueFaceThicknesses));
                    if (u.FaceIndex < 1)
                        throw new ArgumentOutOfRangeException(nameof(uniqueFaceThicknesses), $"UniqueFaceThickness entry #{i + 1} FaceIndex must be >= 1.");
                    if (!double.IsFinite(u.ThicknessMm) || u.ThicknessMm <= 0)
                        throw new ArgumentOutOfRangeException(nameof(uniqueFaceThicknesses), $"UniqueFaceThickness entry #{i + 1} ThicknessMm must be finite and > 0.");
                }
            }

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

            var resolvedUniqueFaces = new List<(int FaceIndex, object FaceObj, double ThicknessM)>();
            if (uniqueFaceThicknesses is { Count: > 0 })
            {
                var seenUnique = new HashSet<int>();
                foreach (var u in uniqueFaceThicknesses)
                {
                    if (u.FaceIndex > faceCount)
                        throw new ArgumentOutOfRangeException(nameof(uniqueFaceThicknesses), $"Unique thickness face index {u.FaceIndex} is out of range (1..{faceCount}).");
                    if (seen.Contains(u.FaceIndex))
                        throw new ArgumentException($"Face index {u.FaceIndex} cannot be both an open face and a unique-thickness face.", nameof(uniqueFaceThicknesses));
                    if (!seenUnique.Add(u.FaceIndex))
                        throw new ArgumentException($"Duplicate unique thickness face index {u.FaceIndex}.", nameof(uniqueFaceThicknesses));
                    resolvedUniqueFaces.Add((u.FaceIndex, (object)allFaces.Item(u.FaceIndex), SeConstants.MmToM(u.ThicknessMm)));
                }
            }

            int side = outward ? SeConstants.IgOutside : SeConstants.IgInside;
            dynamic? thinWall = null;
            try
            {
                var openArr = new object[resolvedIndices.Count];
                for (int i = 0; i < resolvedIndices.Count; i++)
                    openArr[i] = allFaces.Item(resolvedIndices[i]);

                if (resolvedUniqueFaces.Count > 0)
                {
                    var uniqueThickArr = resolvedUniqueFaces.Select(u => u.ThicknessM).ToArray();
                    var uniqueFaceArr = resolvedUniqueFaces.Select(u => u.FaceObj).ToArray();
                    thinWall = model.Thinwalls.Add(
                        side,
                        SeConstants.MmToM(wallThicknessMm),
                        openArr,
                        resolvedUniqueFaces.Count,
                        uniqueThickArr,
                        uniqueFaceArr);
                }
                else if (resolvedIndices.Count > 0)
                {
                    thinWall = model.Thinwalls.Add(side, SeConstants.MmToM(wallThicknessMm), openArr);
                }
                else
                {
                    thinWall = model.Thinwalls.Add(side, SeConstants.MmToM(wallThicknessMm));
                }

                ReferenceResolver.ValidateFeatureStatus(thinWall, "ThinWall");
            }
            catch (Exception ex)
            {
                // Clean up failed ThinWall feature before running diagnostic topology inspection
                if (thinWall is not null)
                {
                    try { thinWall.Delete(); } catch { /* best effort */ }
                }
                string diagSummary;
                try
                {
                    dynamic diagFaces = model.Body.Faces(SeConstants.IgQueryAll);
                    int diagFaceCount = (int)diagFaces.Count;
                    diagSummary = BuildThinWallFailureDiagnostics(model, diagFaces, diagFaceCount, wallThicknessMm);
                }
                catch (Exception diagEx)
                {
                    _logger.LogDebug(diagEx, "Could not run post-failure ThinWall diagnostics.");
                    diagSummary = "Diagnostics unavailable (body topology could not be re-queried after failure).";
                }
                throw new InvalidOperationException(
                    $"ThinWall (wallThickness={wallThicknessMm:F2} mm, outward={outward}) failed: {ex.Message}. {diagSummary}",
                    ex);
            }

            string selectorNote = string.IsNullOrWhiteSpace(openFaceSelector) ? "" : $", selector='{openFaceSelector}'";
            string uniqueNote = resolvedUniqueFaces.Count > 0 ? $", {resolvedUniqueFaces.Count} unique-thickness face(s)" : "";
            return new OperationResult(
                true,
                $"Shelled body to {wallThicknessMm:F2} mm wall thickness ({resolvedIndices.Count} open face(s){selectorNote}{uniqueNote}).",
                ComInterop.TryGetName(thinWall, "ThinWall"),
                new
                {
                    WallThicknessMm = wallThicknessMm,
                    Outward = outward,
                    OpenFaceIndices = resolvedIndices,
                    OpenFaceSelector = openFaceSelector,
                    UniqueFaceThicknessCount = resolvedUniqueFaces.Count
                });
        }, ct);

    private string BuildThinWallFailureDiagnostics(dynamic model, dynamic allFaces, int faceCount, double wallThicknessMm)
    {
        var hints = new List<string>();
        double minCurvedRadiusMm = double.MaxValue;
        var tightCurvatureFaces = new List<string>();
        var tinyFaces = new List<string>();

        for (int i = 1; i <= faceCount; i++)
        {
            try
            {
                dynamic f = allFaces.Item(i);
                double areaMm2 = Convert.ToDouble(f.Area) * 1e6;
                if (areaMm2 < wallThicknessMm * wallThicknessMm * 0.5)
                    tinyFaces.Add($"Face#{i}(area={areaMm2:F2}mm²)");

                dynamic geom = f.Geometry;
                int gType = Convert.ToInt32(geom.Type);
                if (gType == SeConstants.GntCylinder)
                {
                    double rMm = double.NaN;
                    try { rMm = Convert.ToDouble(geom.Radius) * 1000.0; }
                    catch
                    {
                        try
                        {
                            Array rootPt = Array.CreateInstance(typeof(double), 3);
                            Array axisVec = Array.CreateInstance(typeof(double), 3);
                            double radM = 0;
                            geom.GetCylinderData(ref rootPt, ref axisVec, ref radM);
                            rMm = radM * 1000.0;
                        }
                        catch { /* best effort */ }
                    }
                    if (double.IsFinite(rMm) && rMm > 0)
                    {
                        if (rMm < minCurvedRadiusMm) minCurvedRadiusMm = rMm;
                        if (rMm <= wallThicknessMm * 1.05)
                            tightCurvatureFaces.Add($"Face#{i}(cyl R={rMm:F2}mm)");
                    }
                }
            }
            catch { /* best effort */ }
        }

        // Also scan short edges whose length <= wallThicknessMm
        var shortEdges = new List<string>();
        try
        {
            dynamic allEdges = model.Body.Edges(SeConstants.IgQueryAll);
            int eCount = (int)allEdges.Count;
            for (int i = 1; i <= eCount; i++)
            {
                try
                {
                    dynamic e = allEdges.Item(i);
                    double lenMm;
                    if (TopologyQueryService.TryGetExactEdgeLengthMm((object)e, out double exactLenMm))
                    {
                        lenMm = exactLenMm;
                    }
                    else
                    {
                        Array minPt = Array.CreateInstance(typeof(double), 3);
                        Array maxPt = Array.CreateInstance(typeof(double), 3);
                        e.GetExactRange(ref minPt, ref maxPt);
                        var a = TopologyQueryService.ToPoint3DMm(minPt);
                        var b = TopologyQueryService.ToPoint3DMm(maxPt);
                        Array sPt = Array.CreateInstance(typeof(double), 3);
                        Array ePt = Array.CreateInstance(typeof(double), 3);
                        e.GetEndPoints(ref sPt, ref ePt);
                        lenMm = TopologyQueryService.ComputeEdgeLengthMm(
                            null,
                            TopologyQueryService.ToPoint3DMm(sPt),
                            TopologyQueryService.ToPoint3DMm(ePt),
                            a, b);
                    }
                    if (lenMm <= wallThicknessMm)
                        shortEdges.Add($"Edge#{i}(len={lenMm:F2}mm)");
                }
                catch (Exception ex) { _logger.LogDebug(ex, "Could not inspect Edge[{Index}] length in ThinWall diagnostics.", i); }
            }
        }
        catch { /* best effort */ }

        if (tightCurvatureFaces.Count > 0)
            hints.Add($"Tight-radius faces (R <= {wallThicknessMm:F2} mm): [{string.Join(", ", tightCurvatureFaces.Take(10))}]");
        if (minCurvedRadiusMm < double.MaxValue)
            hints.Add($"Min analytic curved radius: {minCurvedRadiusMm:F2} mm");
        if (tinyFaces.Count > 0)
            hints.Add($"Small/sliver candidate faces: [{string.Join(", ", tinyFaces.Take(10))}]");
        if (shortEdges.Count > 0)
            hints.Add($"Short edges (span <= {wallThicknessMm:F2} mm): [{string.Join(", ", shortEdges.Take(10))}]");

        return hints.Count > 0
            ? $"Diagnostics: {string.Join("; ", hints)}."
            : $"Diagnostics: inspected {faceCount} face(s); try reducing wallThicknessMm or opening/overriding high-curvature faces.";
    }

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
