using System.Text.Json;
using CadMcp.Core.Models;
using CadMcp.SolidEdge.Interop;
using CadMcp.SolidEdge.Resolution;
using CadMcp.SolidEdge.Sketching;
using Microsoft.Extensions.Logging;

namespace CadMcp.SolidEdge;

public sealed partial class SolidEdgeBackend
{
    private (string SketchName, int LoopCount, int TotalPoints) CreateStandaloneSketchOnSta(
        object docObj,
        PlaneReference plane,
        double planeOffsetMm,
        IReadOnlyList<Point2D>? pointsMm,
        IReadOnlyList<IReadOnlyList<Point2D>>? loopsMm,
        IReadOnlyList<IReadOnlyList<Point2D>>? holeLoopsMm,
        bool smoothSpline,
        double? fitToleranceMm,
        string? name,
        bool visible,
        string label)
    {
        dynamic doc = docObj;
        if (!double.IsFinite(planeOffsetMm))
            throw new ArgumentOutOfRangeException(nameof(planeOffsetMm), "PlaneOffsetMm must be finite.");
        if (fitToleranceMm.HasValue && (!double.IsFinite(fitToleranceMm.Value) || fitToleranceMm.Value < 0))
            throw new ArgumentOutOfRangeException(nameof(fitToleranceMm), "FitToleranceMm must be a finite non-negative number.");

        var rawLoops = SketchProfileBuilder.ResolveClosedLoops(pointsMm, loopsMm, holeLoopsMm);
        var preparedPolys = new List<IReadOnlyList<Point2D>>(rawLoops.Count);
        int totalPts = 0;

        // Pre-validate every loop before mutating Solid Edge document state
        if (smoothSpline)
        {
            foreach (var loop in rawLoops)
            {
                double[] coords = SketchProfileBuilder.PrepareClosedBSplineCoordsM(loop, fitToleranceMm, allowTriangleSubdivide: true);
                totalPts += coords.Length / 2;
                preparedPolys.Add(loop);
            }
        }
        else
        {
            foreach (var loop in rawLoops)
            {
                var poly = SketchProfileBuilder.PrepareClosedPolygonMm(loop, fitToleranceMm);
                totalPts += poly.Count;
                preparedPolys.Add(poly);
            }
        }

        dynamic refPlane = ReferenceResolver.ResolveRefPlane(doc, plane, planeOffsetMm);
        dynamic sketch = doc.Sketches.Add();
        try
        {
            dynamic profile = sketch.Profiles.Add(refPlane);
            var builder = SketchProfileBuilder.FromProfile((object)profile, _logger);
            if (smoothSpline)
            {
                foreach (var loop in preparedPolys)
                    builder.AddClosedBSpline(loop, order: 3, fitToleranceMm: fitToleranceMm, allowTriangleSubdivide: true);
            }
            else
            {
                foreach (var poly in preparedPolys)
                    builder.AddClosedPolygon(poly);
            }

            builder.CompleteClosed(label, allowNested: preparedPolys.Count > 1);

            if (!string.IsNullOrWhiteSpace(name))
            {
                string requestedName = name.Trim();
                sketch.Name = requestedName;
                string readBack = ComInterop.TryGetName(sketch, "");
                if (!string.Equals(readBack, requestedName, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException($"Solid Edge rejected naming standalone sketch '{requestedName}' (actual name: '{readBack}').");
            }

            try { profile.Visible = visible; }
            catch (Exception ex) { _logger.LogDebug(ex, "Could not set Profile.Visible on sketch '{Label}'.", label); }

            string actualName = ComInterop.TryGetName(sketch, string.IsNullOrWhiteSpace(name) ? label : name.Trim());
            return (actualName, preparedPolys.Count, totalPts);
        }
        catch
        {
            try { sketch.Delete(); } catch { /* rollback */ }
            throw;
        }
    }

    public Task<OperationResult> CreateSketchAsync(CreateSketchRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            ArgumentNullException.ThrowIfNull(request);
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "CreateSketch",
                SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument,
                SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            ReferenceResolver.EnsureOrderedMode(doc);

            var (sketchName, loopCount, totalPts) = CreateStandaloneSketchOnSta(
                (object)doc,
                request.Plane,
                request.PlaneOffsetMm,
                request.PointsMm,
                request.LoopsMm,
                request.HoleLoopsMm,
                request.SmoothSpline,
                request.FitToleranceMm,
                request.Name,
                request.Visible,
                string.IsNullOrWhiteSpace(request.Name) ? "Sketch" : request.Name.Trim());

            ReferenceResolver.FitActiveView(doc);
            int totalSketches = (int)doc.Sketches.Count;

            return new OperationResult(
                true,
                $"Created standalone {(request.SmoothSpline ? "spline" : "polygon")} sketch '{sketchName}' ({loopCount} loop(s), {totalPts} pts, visible={request.Visible}).",
                sketchName,
                new
                {
                    SketchName = sketchName,
                    LoopCount = loopCount,
                    TotalPoints = totalPts,
                    SmoothSpline = request.SmoothSpline,
                    Visible = request.Visible,
                    TotalSketches = totalSketches
                });
        }, ct);

    public Task<OperationResult> BatchCreateSketchesAsync(BatchCreateSketchesRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            ArgumentNullException.ThrowIfNull(request);
            if (!string.IsNullOrWhiteSpace(request.SketchesFilePath) && request.Sketches is { Count: > 0 })
                throw new ArgumentException("Specify either SketchesFilePath or Sketches, not both.", nameof(request));
            IReadOnlyList<BatchSketchItem>? items = request.Sketches;
            if (!string.IsNullOrWhiteSpace(request.SketchesFilePath))
            {
                string fullPath = Path.GetFullPath(request.SketchesFilePath);
                if (!File.Exists(fullPath))
                    throw new FileNotFoundException($"Sketches JSON file not found: {fullPath}", fullPath);
                string json = File.ReadAllText(fullPath);
                items = JsonSerializer.Deserialize<List<BatchSketchItem>>(json, BatchSliceJsonOptions);
            }
            if (items is null || items.Count == 0)
                throw new ArgumentException("BatchCreateSketches requires at least one sketch (via SketchesFilePath or Sketches).", nameof(request));

            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "BatchCreateSketches",
                SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument,
                SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            ReferenceResolver.EnsureOrderedMode(doc);

            dynamic app = _session.GetApplicationOnSta();
            bool prevScreenUpdating = true;
            try { prevScreenUpdating = (bool)app.ScreenUpdating; } catch { /* best effort */ }

            var createdNames = new List<string>(items.Count);
            var failedIndices = new List<int>();
            var errors = new List<string>();

            try
            {
                try { app.ScreenUpdating = false; } catch { /* best effort */ }

                for (int i = 0; i < items.Count; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    var item = items[i];
                    try
                    {
                        if (item is null)
                            throw new ArgumentException($"Sketch item #{i} is null.");

                        var planeRef = PlaneReference.Parse(string.IsNullOrWhiteSpace(item.Plane) ? "TopXY" : item.Plane);
                        var pts = item.PointsMm ?? item.PolygonPointsMm;
                        var (skName, _, _) = CreateStandaloneSketchOnSta(
                            (object)doc,
                            planeRef,
                            item.PlaneOffsetMm,
                            pts,
                            item.LoopsMm,
                            item.HoleLoopsMm,
                            item.SmoothSpline,
                            item.FitToleranceMm,
                            item.Name,
                            item.Visible,
                            string.IsNullOrWhiteSpace(item.Name) ? $"BatchSketch_{i}" : item.Name.Trim());
                        createdNames.Add(skName);
                    }
                    catch (Exception ex) when (request.ContinueOnError)
                    {
                        failedIndices.Add(i);
                        errors.Add($"Sketch[{i}]: {ex.Message}");
                        _logger.LogWarning(ex, "BatchCreateSketches item {Index} failed (continuing).", i);
                    }
                }
            }
            finally
            {
                try { app.ScreenUpdating = prevScreenUpdating; } catch { /* best effort */ }
            }

            ReferenceResolver.FitActiveView(doc);
            int totalSketches = (int)doc.Sketches.Count;

            return new OperationResult(
                createdNames.Count > 0 && failedIndices.Count == 0,
                $"Batch created {createdNames.Count}/{items.Count} standalone sketch(es) in a single STA transaction (failed: {failedIndices.Count}, total sketches: {totalSketches}).",
                createdNames.LastOrDefault(),
                new
                {
                    RequestedCount = items.Count,
                    CreatedCount = createdNames.Count,
                    FailedCount = failedIndices.Count,
                    FailedIndices = failedIndices,
                    Errors = errors,
                    CreatedSketchNames = createdNames,
                    TotalSketches = totalSketches
                });
        }, ct);

    public Task<IReadOnlyList<SketchInfo>> ListSketchesAsync(CancellationToken ct = default) =>
        _session.RunOnStaAsync<IReadOnlyList<SketchInfo>>(() =>
        {
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "ListSketches",
                SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument,
                SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);

            var list = new List<SketchInfo>();
            dynamic sketches = doc.Sketches;
            int count = (int)sketches.Count;
            for (int i = 1; i <= count; i++)
            {
                dynamic sk = sketches.Item(i);
                string name = ComInterop.TryGetName(sk, $"Sketch_{i}");
                int profileCount = 0;
                int curveCount = 0;
                bool visible = false;

                try { profileCount = (int)sk.Profiles.Count; }
                catch (Exception ex) { _logger.LogDebug(ex, "Could not read Sketch[{Index}].Profiles.Count.", i); }

                if (profileCount > 0)
                {
                    try
                    {
                        dynamic p = sk.Profiles.Item(1);
                        try { visible = Convert.ToBoolean(p.Visible); } catch { /* best effort */ }
                        curveCount += TryCountCollection(() => (int)p.Lines2d.Count);
                        curveCount += TryCountCollection(() => (int)p.Arcs2d.Count);
                        curveCount += TryCountCollection(() => (int)p.Circles2d.Count);
                        curveCount += TryCountCollection(() => (int)p.Ellipses2d.Count);
                        curveCount += TryCountCollection(() => (int)p.BSplineCurves2d.Count);
                    }
                    catch (Exception ex) { _logger.LogDebug(ex, "Could not inspect Sketch[{Index}].Profiles.Item(1).", i); }
                }

                string? statusLabel = null;
                if (ReferenceResolver.TryReadFeatureStatus((object)sk, out int st, out _, _logger))
                    statusLabel = SeConstants.FormatFeatureStatus(st);

                Point3D? originMm = null;
                Point3D? normal = null;
                try
                {
                    Array mat = Array.CreateInstance(typeof(double), 16);
                    sk.GetMatrix(ref mat);
                    if (mat.Length >= 16)
                    {
                        double ox = Convert.ToDouble(mat.GetValue(12)) * 1000.0;
                        double oy = Convert.ToDouble(mat.GetValue(13)) * 1000.0;
                        double oz = Convert.ToDouble(mat.GetValue(14)) * 1000.0;
                        double nx = Convert.ToDouble(mat.GetValue(8));
                        double ny = Convert.ToDouble(mat.GetValue(9));
                        double nz = Convert.ToDouble(mat.GetValue(10));
                        if (double.IsFinite(ox) && double.IsFinite(oy) && double.IsFinite(oz))
                            originMm = new Point3D(Math.Round(ox, 4), Math.Round(oy, 4), Math.Round(oz, 4));
                        if (double.IsFinite(nx) && double.IsFinite(ny) && double.IsFinite(nz))
                            normal = new Point3D(Math.Round(nx, 6), Math.Round(ny, 6), Math.Round(nz, 6));
                    }
                }
                catch (Exception ex) { _logger.LogDebug(ex, "Could not read Sketch[{Index}].GetMatrix.", i); }

                list.Add(new SketchInfo(i, name, profileCount, curveCount, visible, statusLabel, originMm, normal));
            }
            return list;
        }, ct);

    private static int TryCountCollection(Func<int> getter)
    {
        try { return getter(); }
        catch { return 0; }
    }

    private static (int Index, object Sketch, object Profile, string Name) ResolveStandaloneSketch(object docObj, string nameOrIndex)
    {
        dynamic doc = docObj;
        if (string.IsNullOrWhiteSpace(nameOrIndex))
            throw new ArgumentException("Sketch name or 1-based index cannot be empty.", nameof(nameOrIndex));

        dynamic sketches = doc.Sketches;
        int count = (int)sketches.Count;
        if (count == 0)
            throw new InvalidOperationException("No standalone sketches exist in the active document. Create one with cad_create_sketch first.");

        string trimmed = nameOrIndex.Trim();
        if (int.TryParse(trimmed, out int idx))
        {
            if (idx < 1 || idx > count)
                throw new ArgumentOutOfRangeException(nameof(nameOrIndex), $"Sketch index {idx} is out of range (1..{count}).");
            dynamic sk = sketches.Item(idx);
            return ExtractSketchProfile(idx, (object)sk);
        }

        var available = new List<string>(count);
        for (int i = 1; i <= count; i++)
        {
            dynamic sk = sketches.Item(i);
            string skName = ComInterop.TryGetName(sk, $"Sketch_{i}");
            available.Add($"{i}:{skName}");
            if (string.Equals(skName, trimmed, StringComparison.OrdinalIgnoreCase))
                return ExtractSketchProfile(i, (object)sk);
        }

        throw new KeyNotFoundException(
            $"Standalone sketch '{trimmed}' not found in doc.Sketches. Available sketches: [{string.Join(", ", available)}].");
    }

    private static (int Index, object Sketch, object Profile, string Name) ExtractSketchProfile(int index, object skObj)
    {
        dynamic sk = skObj;
        string skName = ComInterop.TryGetName(sk, $"Sketch_{index}");
        int profCount = (int)sk.Profiles.Count;
        if (profCount == 0)
            throw new InvalidOperationException($"Standalone sketch '{skName}' (#{index}) has 0 profiles.");
        object prof = (object)sk.Profiles.Item(1);
        return (index, skObj, prof, skName);
    }

    private double[] ExtractProfileOriginOnCurveM(dynamic profile)
    {
        // Try each 2D curve collection to extract an exact on-curve 2D point in meters for Loft alignment.
        try
        {
            if ((int)profile.Lines2d.Count > 0)
            {
                dynamic line = profile.Lines2d.Item(1);
                double x = 0, y = 0;
                line.GetStartPoint(out x, out y);
                if (double.IsFinite(x) && double.IsFinite(y))
                    return [x, y];
            }
        }
        catch (Exception ex) { _logger.LogDebug(ex, "ExtractProfileOriginOnCurveM: Lines2d probe failed."); }

        try
        {
            if ((int)profile.BSplineCurves2d.Count > 0)
            {
                dynamic spline = profile.BSplineCurves2d.Item(1);
                double x = 0, y = 0;
                spline.GetNode(1, out x, out y);
                if (double.IsFinite(x) && double.IsFinite(y))
                    return [x, y];
            }
        }
        catch (Exception ex) { _logger.LogDebug(ex, "ExtractProfileOriginOnCurveM: BSplineCurves2d probe failed."); }

        try
        {
            if ((int)profile.Circles2d.Count > 0)
            {
                dynamic circle = profile.Circles2d.Item(1);
                double cx = 0, cy = 0;
                circle.GetCenterPoint(out cx, out cy);
                double r = Convert.ToDouble(circle.Radius);
                if (double.IsFinite(cx) && double.IsFinite(cy) && double.IsFinite(r))
                    return [cx + r, cy];
            }
        }
        catch (Exception ex) { _logger.LogDebug(ex, "ExtractProfileOriginOnCurveM: Circles2d probe failed."); }

        try
        {
            if ((int)profile.Ellipses2d.Count > 0)
            {
                dynamic ellipse = profile.Ellipses2d.Item(1);
                double cx = 0, cy = 0;
                ellipse.GetCenterPoint(out cx, out cy);
                double majR = Convert.ToDouble(ellipse.MajorRadius);
                if (double.IsFinite(cx) && double.IsFinite(cy) && double.IsFinite(majR))
                    return [cx + majR, cy];
            }
        }
        catch (Exception ex) { _logger.LogDebug(ex, "ExtractProfileOriginOnCurveM: Ellipses2d probe failed."); }

        try
        {
            if ((int)profile.Arcs2d.Count > 0)
            {
                dynamic arc = profile.Arcs2d.Item(1);
                double x = 0, y = 0;
                arc.GetStartPoint(out x, out y);
                if (double.IsFinite(x) && double.IsFinite(y))
                    return [x, y];
            }
        }
        catch (Exception ex) { _logger.LogDebug(ex, "ExtractProfileOriginOnCurveM: Arcs2d probe failed."); }

        throw new InvalidOperationException(
            "Could not extract an on-curve 2D origin point from standalone sketch profile (no Lines2d, BSplineCurves2d, Circles2d, Ellipses2d, or Arcs2d returned a finite coordinate).");
    }

    public Task<OperationResult> ExtrudeFromSketchAsync(ExtrudeFromSketchRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            ArgumentNullException.ThrowIfNull(request);
            if (!double.IsFinite(request.DepthMm) || request.DepthMm <= 0)
                throw new ArgumentOutOfRangeException(nameof(request), "DepthMm must be a finite positive number.");

            bool hasSingle = !string.IsNullOrWhiteSpace(request.SketchNameOrIndex);
            bool hasList = request.SketchNamesOrIndices is { Count: > 0 };
            if (hasSingle && hasList)
                throw new ArgumentException("Specify either SketchNameOrIndex or SketchNamesOrIndices, not both.", nameof(request));

            var targets = new List<string>();
            if (hasList)
            {
                foreach (string item in request.SketchNamesOrIndices!)
                {
                    if (string.IsNullOrWhiteSpace(item))
                        throw new ArgumentException("SketchNamesOrIndices cannot contain empty or whitespace entries.", nameof(request));
                    targets.Add(item.Trim());
                }
            }
            else if (hasSingle)
            {
                targets.Add(request.SketchNameOrIndex!.Trim());
            }

            if (targets.Count == 0)
                throw new ArgumentException("ExtrudeFromSketch requires SketchNameOrIndex or SketchNamesOrIndices.", nameof(request));

            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "ExtrudeFromSketch",
                SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument,
                SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            ReferenceResolver.EnsureOrderedMode(doc);

            dynamic app = _session.GetApplicationOnSta();
            bool useBatchScreenLock = targets.Count > 1;
            bool prevScreenUpdating = true;
            if (useBatchScreenLock)
            {
                try { prevScreenUpdating = (bool)app.ScreenUpdating; } catch { /* best effort */ }
            }

            var createdFeatures = new List<string>(targets.Count);
            var failedSketches = new List<string>();
            var errors = new List<string>();

            try
            {
                if (useBatchScreenLock)
                {
                    try { app.ScreenUpdating = false; } catch { /* best effort */ }
                }

                foreach (string target in targets)
                {
                    ct.ThrowIfCancellationRequested();
                    try
                    {
                        var (_, _, profileObj, skName) = ResolveStandaloneSketch((object)doc, target);
                        dynamic profile = profileObj;
                        string featName = ExtrudeProfileInternal(doc, profile, request.DepthMm, request.Direction, request.IsCutout);
                        if (request.HideSketchesAfter)
                        {
                            try { profile.Visible = false; } catch { /* best effort */ }
                        }
                        createdFeatures.Add(featName);
                    }
                    catch (Exception ex) when (request.ContinueOnError && targets.Count > 1)
                    {
                        failedSketches.Add(target);
                        errors.Add($"{target}: {ex.Message}");
                        _logger.LogWarning(ex, "ExtrudeFromSketch failed for sketch '{Sketch}' (continuing).", target);
                    }
                }
            }
            finally
            {
                if (useBatchScreenLock)
                {
                    try { app.ScreenUpdating = prevScreenUpdating; } catch { /* best effort */ }
                }
            }

            ReferenceResolver.FitActiveView(doc);
            string action = request.IsCutout ? "Cut" : "Extruded";
            return new OperationResult(
                createdFeatures.Count > 0 && failedSketches.Count == 0,
                $"{action} {createdFeatures.Count}/{targets.Count} standalone sketch(es) by {request.DepthMm:F2} mm ({request.Direction}).",
                createdFeatures.LastOrDefault(),
                new
                {
                    RequestedCount = targets.Count,
                    CreatedCount = createdFeatures.Count,
                    FailedCount = failedSketches.Count,
                    CreatedFeatureNames = createdFeatures,
                    FailedSketches = failedSketches,
                    Errors = errors
                });
        }, ct);

    public Task<OperationResult> LoftFromSketchesAsync(LoftFromSketchesRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            ArgumentNullException.ThrowIfNull(request);
            if (request.SketchNamesOrIndices is null || request.SketchNamesOrIndices.Count < 2)
                throw new ArgumentException("LoftFromSketches requires at least 2 sketch names or indices.", nameof(request));
            var seenRefs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string skRef in request.SketchNamesOrIndices)
            {
                if (string.IsNullOrWhiteSpace(skRef))
                    throw new ArgumentException("SketchNamesOrIndices cannot contain empty or whitespace entries.", nameof(request));
                if (!seenRefs.Add(skRef.Trim()))
                    throw new ArgumentException($"SketchNamesOrIndices contains duplicate sketch reference '{skRef.Trim()}'.", nameof(request));
            }
            if (!double.IsFinite(request.StartContinuityMagnitude) || request.StartContinuityMagnitude < 0 ||
                !double.IsFinite(request.EndContinuityMagnitude) || request.EndContinuityMagnitude < 0)
                throw new ArgumentOutOfRangeException(nameof(request), "Continuity magnitudes must be finite non-negative numbers.");

            int startTanType = ResolveLoftContinuityConstant(request.StartContinuity, isBlueSurf: false);
            int endTanType = ResolveLoftContinuityConstant(request.EndContinuity, isBlueSurf: false);
            double startTanMag = startTanType == SeConstants.IgNone ? 0.0 : request.StartContinuityMagnitude;
            double endTanMag = endTanType == SeConstants.IgNone ? 0.0 : request.EndContinuityMagnitude;

            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "LoftFromSketches",
                SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument,
                SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            ReferenceResolver.EnsureOrderedMode(doc);

            int n = request.SketchNamesOrIndices.Count;
            var profiles = new object[n];
            var sectionTypes = new object[n];
            var origins = new object[n];
            var segMaps = new object[n];
            var resolvedNames = new List<string>(n);

            for (int i = 0; i < n; i++)
            {
                var (_, _, profileObj, skName) = ResolveStandaloneSketch((object)doc, request.SketchNamesOrIndices[i]);
                profiles[i] = profileObj;
                sectionTypes[i] = SeConstants.IgProfileBasedCrossSection;
                origins[i] = ExtractProfileOriginOnCurveM((dynamic)profileObj);
                segMaps[i] = 0;
                resolvedNames.Add(skName);
            }

            string featName;
            if ((int)doc.Models.Count == 0 || IsPendingNewBody(doc))
            {
                if (request.IsCutout)
                    throw new InvalidOperationException("Cannot create a lofted cutout on an empty part or pending new body.");

                dynamic? baseModel = ComInterop.Invoke(
                    (object)doc.Models,
                    "AddLoftedProtrusion",
                    _logger,
                    n,
                    profiles,
                    sectionTypes,
                    origins,
                    segMaps,
                    SeConstants.IgRight,
                    SeConstants.IgNone, 0.0, ComInterop.NullDispatch,
                    SeConstants.IgNone, 0.0, ComInterop.NullDispatch,
                    startTanType, startTanMag,
                    endTanType, endTanMag);
                if (baseModel is null)
                    throw new InvalidOperationException("Solid Edge Models.AddLoftedProtrusion returned null when lofting standalone sketches.");
                ReferenceResolver.ValidateBaseModel(baseModel, "LoftFromSketches");
                ClearPendingNewBody(doc);
                featName = ComInterop.TryGetName(baseModel, "LoftedProtrusion");
            }
            else
            {
                bool hasCustomStartMag = startTanType != SeConstants.IgNone && Math.Abs(request.StartContinuityMagnitude - 1.0) > 1e-6;
                bool hasCustomEndMag = endTanType != SeConstants.IgNone && Math.Abs(request.EndContinuityMagnitude - 1.0) > 1e-6;
                if (hasCustomStartMag || hasCustomEndMag)
                    throw new ArgumentException("Secondary lofts on an existing body use Solid Edge AddSimple, which does not support custom StartContinuityMagnitude/EndContinuityMagnitude (omit or leave at 1.0).", nameof(request));

                dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: false);
                object loftCollection = request.IsCutout
                    ? (object)model.LoftedCutouts
                    : (object)model.LoftedProtrusions;
                int materialSide = request.IsCutout ? SeConstants.IgLeft : SeConstants.IgRight;

                // Verified SE 2026 COM invariant: secondary lofts use AddSimple to avoid RPC_E_SERVERFAULT on Add.
                dynamic? feat = ComInterop.Invoke(
                    loftCollection,
                    "AddSimple",
                    _logger,
                    n,
                    profiles,
                    sectionTypes,
                    origins,
                    materialSide,
                    startTanType,
                    endTanType);
                if (feat is null)
                    throw new InvalidOperationException($"Solid Edge {(request.IsCutout ? "LoftedCutouts" : "LoftedProtrusions")}.AddSimple returned null.");
                ReferenceResolver.ValidateFeatureStatus(feat, request.IsCutout ? "LoftedCutoutFromSketches" : "LoftedProtrusionFromSketches");
                featName = ComInterop.TryGetName(feat, request.IsCutout ? "LoftedCutout" : "LoftedProtrusion");
            }

            if (request.HideSketchesAfter)
            {
                foreach (object pObj in profiles)
                {
                    try { ((dynamic)pObj).Visible = false; } catch { /* best effort */ }
                }
            }

            ReferenceResolver.FitActiveView(doc);
            return new OperationResult(
                true,
                $"{(request.IsCutout ? "Cut" : "Lofted")} across {n} standalone sketch(es) [{string.Join(" -> ", resolvedNames)}].",
                featName,
                new
                {
                    FeatureName = featName,
                    SectionCount = n,
                    Sketches = resolvedNames,
                    IsCutout = request.IsCutout
                });
        }, ct);
}
