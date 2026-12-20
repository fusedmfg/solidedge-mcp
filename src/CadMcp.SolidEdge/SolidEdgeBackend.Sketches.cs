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
        string label,
        string? shapeType = null,
        double? diameterMm = null,
        double? widthMm = null,
        double? depthMm = null,
        double centerXMm = 0,
        double centerYMm = 0)
    {
        dynamic doc = docObj;
        if (!double.IsFinite(planeOffsetMm))
            throw new ArgumentOutOfRangeException(nameof(planeOffsetMm), "PlaneOffsetMm must be finite.");
        if (!double.IsFinite(centerXMm) || !double.IsFinite(centerYMm))
            throw new ArgumentOutOfRangeException(nameof(centerXMm), "Center coordinates must be finite.");
        if (fitToleranceMm.HasValue && (!double.IsFinite(fitToleranceMm.Value) || fitToleranceMm.Value < 0))
            throw new ArgumentOutOfRangeException(nameof(fitToleranceMm), "FitToleranceMm must be a finite non-negative number.");

        bool isCircle = string.Equals(shapeType?.Trim(), "Circle", StringComparison.OrdinalIgnoreCase);
        bool isEllipse = string.Equals(shapeType?.Trim(), "Ellipse", StringComparison.OrdinalIgnoreCase);
        bool isRect = string.Equals(shapeType?.Trim(), "Rectangle", StringComparison.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(shapeType) &&
            !isCircle && !isEllipse && !isRect &&
            !string.Equals(shapeType.Trim(), "Polygon", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(shapeType.Trim(), "Spline", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException($"Unsupported ShapeType '{shapeType}'. Expected Polygon, Spline, Circle, Ellipse, or Rectangle.", nameof(shapeType));
        }

        if (isCircle && (!diameterMm.HasValue || !double.IsFinite(diameterMm.Value) || diameterMm.Value <= 0))
            throw new ArgumentOutOfRangeException(nameof(diameterMm), "Circle sketch requires a finite positive DiameterMm.");
        if ((isEllipse || isRect) &&
            (!widthMm.HasValue || !double.IsFinite(widthMm.Value) || widthMm.Value <= 0 ||
             !depthMm.HasValue || !double.IsFinite(depthMm.Value) || depthMm.Value <= 0))
            throw new ArgumentOutOfRangeException(nameof(widthMm), $"{shapeType} sketch requires finite positive WidthMm and DepthMm.");

        bool useAnalytic = isCircle || isEllipse || isRect;
        var preparedPolys = new List<IReadOnlyList<Point2D>>();
        int totalPts = 0;
        bool useSpline = smoothSpline || string.Equals(shapeType?.Trim(), "Spline", StringComparison.OrdinalIgnoreCase);

        // Pre-validate every loop before mutating Solid Edge document state
        if (!useAnalytic)
        {
            var rawLoops = SketchProfileBuilder.ResolveClosedLoops(pointsMm, loopsMm, holeLoopsMm);
            if (useSpline)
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
        }

        dynamic refPlane = ReferenceResolver.ResolveRefPlane(doc, plane, planeOffsetMm);
        dynamic sketch = doc.Sketches.Add();
        try
        {
            dynamic profile = sketch.Profiles.Add(refPlane);
            var builder = SketchProfileBuilder.FromProfile((object)profile, _logger);
            if (isCircle)
            {
                builder.AddCircle(centerXMm, centerYMm, diameterMm!.Value);
                totalPts = 1;
            }
            else if (isEllipse)
            {
                builder.AddEllipse(centerXMm, centerYMm, widthMm!.Value, depthMm!.Value);
                totalPts = 1;
            }
            else if (isRect)
            {
                builder.AddRectangle(centerXMm, centerYMm, widthMm!.Value, depthMm!.Value);
                totalPts = 4;
            }
            else if (useSpline)
            {
                foreach (var loop in preparedPolys)
                    builder.AddClosedBSpline(loop, order: 3, fitToleranceMm: fitToleranceMm, allowTriangleSubdivide: true);
            }
            else
            {
                foreach (var poly in preparedPolys)
                    builder.AddClosedPolygon(poly);
            }

            int loopCount = useAnalytic ? 1 : preparedPolys.Count;
            builder.CompleteClosed(label, allowNested: loopCount > 1);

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
            return (actualName, loopCount, totalPts);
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
                string.IsNullOrWhiteSpace(request.Name) ? "Sketch" : request.Name.Trim(),
                request.ShapeType,
                request.DiameterMm,
                request.WidthMm,
                request.DepthMm,
                request.CenterXMm,
                request.CenterYMm);

            ReferenceResolver.FitActiveView(doc);
            int totalSketches = (int)doc.Sketches.Count;
            string effectiveShape = !string.IsNullOrWhiteSpace(request.ShapeType)
                ? request.ShapeType.Trim()
                : (request.SmoothSpline ? "Spline" : "Polygon");

            return new OperationResult(
                true,
                $"Created standalone {effectiveShape.ToLowerInvariant()} sketch '{sketchName}' ({loopCount} loop(s), {totalPts} pts, visible={request.Visible}).",
                sketchName,
                new
                {
                    SketchName = sketchName,
                    ShapeType = effectiveShape,
                    LoopCount = loopCount,
                    TotalPoints = totalPts,
                    SmoothSpline = request.SmoothSpline || effectiveShape.Equals("Spline", StringComparison.OrdinalIgnoreCase),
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

    public Task<OperationResult> SetSketchVisibleAsync(SetSketchVisibleRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            ArgumentNullException.ThrowIfNull(request);
            bool hasSingle = !string.IsNullOrWhiteSpace(request.SketchNameOrIndex);
            bool hasList = request.SketchNamesOrIndices is { Count: > 0 };
            int modeCount = (request.All ? 1 : 0) + (hasSingle ? 1 : 0) + (hasList ? 1 : 0);
            if (modeCount != 1)
                throw new ArgumentException("SetSketchVisible requires exactly one of All=true, SketchNameOrIndex, or SketchNamesOrIndices.", nameof(request));

            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "SetSketchVisible",
                SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument,
                SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);

            var updatedNames = new List<string>();
            if (request.All)
            {
                dynamic sketches = doc.Sketches;
                int count = (int)sketches.Count;
                for (int i = 1; i <= count; i++)
                {
                    dynamic sk = sketches.Item(i);
                    string skName = ComInterop.TryGetName(sk, $"Sketch_{i}");
                    if (SetAllProfilesVisibleOnSketch((object)sk, skName, request.Visible) > 0)
                        updatedNames.Add(skName);
                }
            }
            else
            {
                var targets = hasList ? request.SketchNamesOrIndices! : [request.SketchNameOrIndex!];
                var seenIndices = new HashSet<int>();
                foreach (string target in targets)
                {
                    if (string.IsNullOrWhiteSpace(target))
                        throw new ArgumentException("SketchNamesOrIndices cannot contain empty or whitespace entries.", nameof(request));
                    var (skIdx, skObj, _, skName) = ResolveStandaloneSketch((object)doc, target.Trim());
                    if (!seenIndices.Add(skIdx)) continue;
                    SetAllProfilesVisibleOnSketch(skObj, skName, request.Visible);
                    updatedNames.Add(skName);
                }
            }

            return new OperationResult(
                true,
                $"{(request.Visible ? "Shown" : "Hidden")} {updatedNames.Count} standalone sketch(es).",
                updatedNames.LastOrDefault(),
                new { request.Visible, UpdatedCount = updatedNames.Count, Sketches = updatedNames });
        }, ct);

    private static int SetAllProfilesVisibleOnSketch(object skObj, string skName, bool visible)
    {
        dynamic sk = skObj;
        int profCount = (int)sk.Profiles.Count;
        for (int p = 1; p <= profCount; p++)
        {
            dynamic prof = sk.Profiles.Item(p);
            prof.Visible = visible;
            bool actual = Convert.ToBoolean(prof.Visible);
            if (actual != visible)
                throw new InvalidOperationException($"Solid Edge did not update Visible state on sketch '{skName}' profile #{p} (expected {visible}, got {actual}).");
        }
        return profCount;
    }

    public Task<OperationResult> RenameSketchAsync(string sketchNameOrIndex, string newName, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (string.IsNullOrWhiteSpace(sketchNameOrIndex))
                throw new ArgumentException("Sketch name or 1-based index cannot be empty.", nameof(sketchNameOrIndex));
            if (string.IsNullOrWhiteSpace(newName))
                throw new ArgumentException("New sketch name cannot be empty.", nameof(newName));

            string trimmedNew = newName.Trim();
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "RenameSketch",
                SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument,
                SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);

            var (_, skObj, _, oldName) = ResolveStandaloneSketch((object)doc, sketchNameOrIndex);
            dynamic sk = skObj;
            sk.Name = trimmedNew;
            string actual = ComInterop.TryGetName(sk, "");
            if (!string.Equals(actual, trimmedNew, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"Solid Edge rejected renaming sketch '{oldName}' to '{trimmedNew}' (actual name: '{actual}').");

            return new OperationResult(true, $"Renamed standalone sketch '{oldName}' to '{actual}'.", actual);
        }, ct);

    public Task<OperationResult> DeleteSketchAsync(string sketchNameOrIndex, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (string.IsNullOrWhiteSpace(sketchNameOrIndex))
                throw new ArgumentException("Sketch name or 1-based index cannot be empty.", nameof(sketchNameOrIndex));

            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "DeleteSketch",
                SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument,
                SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);

            int beforeCount = (int)doc.Sketches.Count;
            var (_, skObj, _, resolvedName) = ResolveStandaloneSketch((object)doc, sketchNameOrIndex);
            dynamic sk = skObj;
            sk.Delete();

            int afterCount = (int)doc.Sketches.Count;
            if (afterCount >= beforeCount)
                throw new InvalidOperationException($"Solid Edge did not delete standalone sketch '{resolvedName}' (count remained {afterCount}).");

            ReferenceResolver.FitActiveView(doc);
            return new OperationResult(
                true,
                $"Deleted standalone sketch '{resolvedName}' ({beforeCount} -> {afterCount} sketches).",
                resolvedName);
        }, ct);

    public Task<OperationResult> BlueSurfFromSketchesAsync(BlueSurfFromSketchesRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            ArgumentNullException.ThrowIfNull(request);
            if (request.SketchNamesOrIndices is null || request.SketchNamesOrIndices.Count < 2)
                throw new ArgumentException("BlueSurfFromSketches requires at least 2 sketch names or indices.", nameof(request));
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

            // Upfront validation of optional 3D guide curves before mutating document state
            if (request.GuideCurves is { Count: > 0 })
            {
                for (int gi = 0; gi < request.GuideCurves.Count; gi++)
                {
                    var gc = request.GuideCurves[gi] ?? throw new ArgumentException($"BlueSurf guide curve #{gi + 1} cannot be null.", nameof(request));
                    string curveType = string.IsNullOrWhiteSpace(gc.CurveType) ? "Spline" : gc.CurveType.Trim();
                    if (!curveType.Equals("Spline", StringComparison.OrdinalIgnoreCase) &&
                        !curveType.Equals("Polyline", StringComparison.OrdinalIgnoreCase))
                        throw new ArgumentException($"Unsupported BlueSurf guide curve #{gi + 1} CurveType '{gc.CurveType}'. Expected 'Spline' or 'Polyline'.", nameof(request));
                    if (gc.PointsMm is null || gc.PointsMm.Count < 2)
                        throw new ArgumentException($"BlueSurf guide curve #{gi + 1} requires at least 2 3D points.", nameof(request));
                    for (int pi = 0; pi < gc.PointsMm.Count; pi++)
                    {
                        var pt = gc.PointsMm[pi] ?? throw new ArgumentException($"BlueSurf guide curve #{gi + 1} point #{pi + 1} cannot be null.", nameof(request));
                        if (!double.IsFinite(pt.X) || !double.IsFinite(pt.Y) || !double.IsFinite(pt.Z))
                            throw new ArgumentOutOfRangeException(nameof(request), $"BlueSurf guide curve #{gi + 1} point #{pi + 1} has non-finite coordinates.");
                        if (pi > 0)
                        {
                            var prev = gc.PointsMm[pi - 1];
                            double dx = pt.X - prev.X, dy = pt.Y - prev.Y, dz = pt.Z - prev.Z;
                            if (Math.Sqrt(dx * dx + dy * dy + dz * dz) < 1e-6)
                                throw new ArgumentException($"BlueSurf guide curve #{gi + 1} has coincident consecutive points at indices {pi - 1} and {pi}.", nameof(request));
                        }
                    }
                }
            }

            int startTan = ResolveLoftContinuityConstant(request.StartContinuity, isBlueSurf: true);
            int endTan = ResolveLoftContinuityConstant(request.EndContinuity, isBlueSurf: true);
            int guideStartTan = SeConstants.IgNatural;
            int guideEndTan = SeConstants.IgNatural;

            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "BlueSurfFromSketches",
                SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument,
                SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            ReferenceResolver.EnsureOrderedMode(doc);

            int n = request.SketchNamesOrIndices.Count;
            var sectionObjs = new object[n];
            var prevVisible = new bool?[n];
            var resolvedNames = new List<string>(n);
            var seenResolvedIndices = new HashSet<int>();
            for (int i = 0; i < n; i++)
            {
                var (skIdx, _, profileObj, skName) = ResolveStandaloneSketch((object)doc, request.SketchNamesOrIndices[i]);
                if (!seenResolvedIndices.Add(skIdx))
                    throw new ArgumentException($"SketchNamesOrIndices resolves to duplicate sketch '{skName}' (#{skIdx}).", nameof(request));
                sectionObjs[i] = profileObj;
                resolvedNames.Add(skName);
                try
                {
                    dynamic prof = profileObj;
                    bool wasVis = Convert.ToBoolean(prof.Visible);
                    prevVisible[i] = wasVis;
                    if (!wasVis) prof.Visible = true;
                }
                catch (Exception ex)
                {
                    _logger.LogDebug(ex, "Could not read/toggle visibility on sketch '{SketchName}' prior to BlueSurfs.Add.", skName);
                }
            }

            var createdGuideFeatures = new List<object>();
            var guideEdgeObjs = new List<object>();
            dynamic? createdSurf = null;
            bool succeeded = false;
            try
            {
                if (request.GuideCurves is { Count: > 0 })
                {
                    foreach (var gc in request.GuideCurves)
                    {
                        var (kpcFeat, curveEdge) = Build3DKeyPointGuideCurve((object)doc, gc, _logger);
                        createdGuideFeatures.Add(kpcFeat);
                        guideEdgeObjs.Add(curveEdge);
                    }
                }

                int beforeCount = (int)doc.Constructions.BlueSurfs.Count;
                object guideDispArr = guideEdgeObjs.Count > 0
                    ? ComInterop.ToDispatchArray(guideEdgeObjs.ToArray())
                    : ComInterop.EmptyDispatchArray;

                dynamic? surf = ComInterop.InvokeByRef(
                    (object)doc.Constructions.BlueSurfs,
                    "Add",
                    [1, 2, 8],
                    _logger,
                    n,
                    ComInterop.ToDispatchArray(sectionObjs),
                    ComInterop.NullDispatchArray(n),
                    startTan,
                    request.StartContinuityMagnitude,
                    endTan,
                    request.EndContinuityMagnitude,
                    guideEdgeObjs.Count,
                    guideDispArr,
                    guideStartTan,
                    1.0,
                    guideEndTan,
                    1.0,
                    request.WantEndCaps,
                    request.Periodic);

                if (surf is null)
                    throw new InvalidOperationException("Solid Edge BlueSurfs.Add returned null.");
                createdSurf = surf;

                ReferenceResolver.ValidateFeatureStatus(surf, "BlueSurfFromSketches");
                int afterCount = (int)doc.Constructions.BlueSurfs.Count;
                if (afterCount <= beforeCount)
                    throw new InvalidOperationException($"BlueSurfs.Add did not add a surface (count remained {afterCount}).");

                int faceCount = 0;
                try { faceCount = (int)surf.Faces(SeConstants.IgQueryAll).Count; }
                catch (Exception ex) { _logger.LogDebug(ex, "Could not read BlueSurf face count."); }
                if (faceCount == 0)
                    throw new InvalidOperationException("BlueSurfs.Add succeeded without creating any surface faces.");

                succeeded = true;
                ReferenceResolver.FitActiveView(doc);
                string surfName = ComInterop.TryGetName(surf, $"BlueSurf_{afterCount}");
                return new OperationResult(
                    true,
                    $"Created BlueSurf '{surfName}' from {n} standalone sketch(es) [{string.Join(" -> ", resolvedNames)}] with {guideEdgeObjs.Count} 3D guide rail(s) ({faceCount} face(s)).",
                    surfName,
                    new
                    {
                        SurfaceIndex = afterCount,
                        Collection = "BlueSurfs",
                        ConstructionIndex = (int)doc.Constructions.Count,
                        SectionCount = n,
                        Sketches = resolvedNames,
                        GuideCurveCount = guideEdgeObjs.Count,
                        FaceCount = faceCount,
                        request.StartContinuity,
                        request.EndContinuity,
                        request.WantEndCaps,
                        request.Periodic
                    });
            }
            catch
            {
                if (createdSurf is not null)
                {
                    try { createdSurf.Delete(); } catch { /* rollback */ }
                }
                for (int g = createdGuideFeatures.Count - 1; g >= 0; g--)
                {
                    try { ((dynamic)createdGuideFeatures[g]).Delete(); } catch { /* rollback */ }
                }
                throw;
            }
            finally
            {
                for (int i = 0; i < n; i++)
                {
                    bool? targetVis = (succeeded && request.HideSketchesAfter) ? false : prevVisible[i];
                    if (targetVis.HasValue)
                    {
                        try { ((dynamic)sectionObjs[i]).Visible = targetVis.Value; }
                        catch (Exception ex) { _logger.LogDebug(ex, "Could not restore visibility on sketch '{SketchName}'.", resolvedNames[i]); }
                    }
                }
            }
        }, ct);
}
