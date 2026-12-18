using CadMcp.Core.Models;
using CadMcp.SolidEdge.Interop;
using CadMcp.SolidEdge.Resolution;
using Microsoft.Extensions.Logging;

namespace CadMcp.SolidEdge;

public sealed partial class SolidEdgeBackend
{
    public Task<OperationResult> CreateCoordinateSystemAsync(
        double xMm = 0,
        double yMm = 0,
        double zMm = 0,
        double rotXDeg = 0,
        double rotYDeg = 0,
        double rotZDeg = 0,
        string? name = null,
        CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            ValidateFinite(xMm, nameof(xMm));
            ValidateFinite(yMm, nameof(yMm));
            ValidateFinite(zMm, nameof(zMm));
            ValidateFinite(rotXDeg, nameof(rotXDeg));
            ValidateFinite(rotYDeg, nameof(rotYDeg));
            ValidateFinite(rotZDeg, nameof(rotZDeg));

            dynamic doc = GetActiveDoc();
            dynamic csys = ComInterop.Invoke(
                (object)doc.CoordinateSystems, "Add", _logger,
                SeConstants.MmToM(xMm),
                SeConstants.MmToM(yMm),
                SeConstants.MmToM(zMm),
                SeConstants.DegToRad(rotXDeg),
                SeConstants.DegToRad(rotYDeg),
                SeConstants.DegToRad(rotZDeg))!;

            try
            {
                if (!string.IsNullOrWhiteSpace(name))
                {
                    string trimmed = name.Trim();
                    csys.Name = trimmed;
                    string actual = ComInterop.TryGetName(csys, "");
                    if (!string.Equals(actual, trimmed, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException($"Solid Edge rejected coordinate system name '{trimmed}' (actual: '{actual}').");
                }
            }
            catch
            {
                try { csys.Delete(); } catch { }
                throw;
            }

            string resolvedName = ComInterop.TryGetName(csys, "CoordinateSystem");
            return new OperationResult(
                true,
                $"Created coordinate system '{resolvedName}' at ({xMm:F2}, {yMm:F2}, {zMm:F2}) mm, rot ({rotXDeg:F1}°, {rotYDeg:F1}°, {rotZDeg:F1}°).",
                resolvedName);
        }, ct);

    public Task<IReadOnlyList<CoordinateSystemInfo>> ListCoordinateSystemsAsync(CancellationToken ct = default) =>
        _session.RunOnStaAsync<IReadOnlyList<CoordinateSystemInfo>>(() =>
        {
            dynamic doc = GetActiveDoc();
            dynamic collection = doc.CoordinateSystems;
            int count = (int)collection.Count;
            var list = new List<CoordinateSystemInfo>(count);

            for (int i = 1; i <= count; i++)
            {
                dynamic cs = collection.Item(i);
                string csName = ComInterop.TryGetName(cs, $"CoordinateSystem_{i}");
                double ox = 0, oy = 0, oz = 0, rx = 0, ry = 0, rz = 0;
                try
                {
                    object?[] args = [0.0, 0.0, 0.0, 0.0, 0.0, 0.0];
                    ComInterop.InvokeByRef((object)cs, "GetOrientation", [0, 1, 2, 3, 4, 5], _logger, args);
                    ox = SeConstants.MToMm(Convert.ToDouble(args[0]));
                    oy = SeConstants.MToMm(Convert.ToDouble(args[1]));
                    oz = SeConstants.MToMm(Convert.ToDouble(args[2]));
                    rx = SeConstants.RadToDeg(Convert.ToDouble(args[3]));
                    ry = SeConstants.RadToDeg(Convert.ToDouble(args[4]));
                    rz = SeConstants.RadToDeg(Convert.ToDouble(args[5]));
                }
                catch (Exception ex) { _logger.LogDebug(ex, "Could not read origin/orientation for CoordinateSystem '{Name}' (normal for Base CS).", csName); }

                list.Add(new CoordinateSystemInfo(
                    i,
                    csName,
                    new Point3D(Math.Round(ox, 4), Math.Round(oy, 4), Math.Round(oz, 4)),
                    Math.Round(rx, 4),
                    Math.Round(ry, 4),
                    Math.Round(rz, 4)));
            }
            return list;
        }, ct);

    public Task<OperationResult> Create3DSketchLinesAsync(
        IReadOnlyList<LineSegment3D> segments,
        string? name = null,
        CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (segments is null || segments.Count == 0)
                throw new ArgumentException("At least one 3D line segment is required.", nameof(segments));

            for (int i = 0; i < segments.Count; i++)
            {
                var seg = segments[i];
                if (seg is null || seg.StartMm is null || seg.EndMm is null)
                    throw new ArgumentException($"3D line segment at index {i} has a null segment, startMm, or endMm.", nameof(segments));

                ValidatePoint3DFinite(seg.StartMm, $"segments[{i}].StartMm");
                ValidatePoint3DFinite(seg.EndMm, $"segments[{i}].EndMm");

                double dx = seg.EndMm.X - seg.StartMm.X;
                double dy = seg.EndMm.Y - seg.StartMm.Y;
                double dz = seg.EndMm.Z - seg.StartMm.Z;
                if (Math.Sqrt(dx * dx + dy * dy + dz * dz) < 1e-6)
                    throw new ArgumentException($"3D line segment at index {i} has identical start and end points.", nameof(segments));
            }

            dynamic doc = GetActiveDoc();
            dynamic sketch3D = doc.Sketches3D.Add();
            int createdCount;
            try
            {
                if (!string.IsNullOrWhiteSpace(name))
                {
                    string trimmed = name.Trim();
                    sketch3D.Name = trimmed;
                    string actual = ComInterop.TryGetName(sketch3D, "");
                    if (!string.Equals(actual, trimmed, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException($"Solid Edge rejected 3D sketch name '{trimmed}' (actual: '{actual}').");
                }

                dynamic lines3D = sketch3D.Lines3D;
                foreach (var seg in segments)
                {
                    lines3D.Add(
                        SeConstants.MmToM(seg.StartMm.X),
                        SeConstants.MmToM(seg.StartMm.Y),
                        SeConstants.MmToM(seg.StartMm.Z),
                        SeConstants.MmToM(seg.EndMm.X),
                        SeConstants.MmToM(seg.EndMm.Y),
                        SeConstants.MmToM(seg.EndMm.Z));
                }

                createdCount = (int)lines3D.Count;
                if (createdCount < segments.Count)
                    throw new InvalidOperationException($"Expected {segments.Count} 3D lines in sketch, but Solid Edge created {createdCount}.");
            }
            catch
            {
                try { sketch3D.Delete(); } catch { }
                throw;
            }

            string resolvedName = ComInterop.TryGetName(sketch3D, "Sketch3D");
            ReferenceResolver.FitActiveView(doc);
            return new OperationResult(
                true,
                $"Created 3D sketch '{resolvedName}' with {createdCount} line segment(s).",
                resolvedName,
                new { LineCount = createdCount });
        }, ct);

    public Task<OperationResult> Create3DSketchSplineAsync(
        IReadOnlyList<Point3D> pointsMm,
        bool closed = false,
        string? name = null,
        CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            int minPoints = closed ? 3 : 2;
            if (pointsMm is null || pointsMm.Count < minPoints)
                throw new ArgumentException($"A {(closed ? "closed" : "open")} 3D B-spline requires at least {minPoints} points.", nameof(pointsMm));

            double[] flatCoordsM = new double[pointsMm.Count * 3];
            for (int i = 0; i < pointsMm.Count; i++)
            {
                var pt = pointsMm[i] ?? throw new ArgumentException($"3D spline point at index {i} cannot be null.", nameof(pointsMm));
                ValidatePoint3DFinite(pt, $"pointsMm[{i}]");

                if (i > 0)
                {
                    var prev = pointsMm[i - 1];
                    double dx = pt.X - prev.X, dy = pt.Y - prev.Y, dz = pt.Z - prev.Z;
                    if (Math.Sqrt(dx * dx + dy * dy + dz * dz) < 1e-6)
                        throw new ArgumentException($"Consecutive 3D spline points at indices {i - 1} and {i} cannot be coincident.", nameof(pointsMm));
                }

                flatCoordsM[i * 3] = SeConstants.MmToM(pt.X);
                flatCoordsM[i * 3 + 1] = SeConstants.MmToM(pt.Y);
                flatCoordsM[i * 3 + 2] = SeConstants.MmToM(pt.Z);
            }

            dynamic doc = GetActiveDoc();
            dynamic sketch3D = doc.Sketches3D.Add();
            try
            {
                if (!string.IsNullOrWhiteSpace(name))
                {
                    string trimmed = name.Trim();
                    sketch3D.Name = trimmed;
                    string actual = ComInterop.TryGetName(sketch3D, "");
                    if (!string.Equals(actual, trimmed, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException($"Solid Edge rejected 3D sketch name '{trimmed}' (actual: '{actual}').");
                }

                // Verified SE 2026 invariant: BSplineCurves3D.AddByPoints(ArraySize, ref double[] xyzFlat, closed)
                // takes the NUMBER OF 3D POINTS as ArraySize (not flatCoordsM.Length).
                object?[] args = [pointsMm.Count, flatCoordsM, closed];
                ComInterop.InvokeByRef((object)sketch3D.BSplineCurves3D, "AddByPoints", [1], _logger, args);

                int createdCount = (int)sketch3D.BSplineCurves3D.Count;
                if (createdCount < 1)
                    throw new InvalidOperationException("Solid Edge did not create a 3D B-spline curve.");
            }
            catch
            {
                try { sketch3D.Delete(); } catch { }
                throw;
            }

            string resolvedName = ComInterop.TryGetName(sketch3D, "Sketch3D");
            ReferenceResolver.FitActiveView(doc);
            return new OperationResult(
                true,
                $"Created 3D sketch '{resolvedName}' with a {(closed ? "closed" : "open")} {pointsMm.Count}-point 3D B-spline.",
                resolvedName,
                new { PointCount = pointsMm.Count, Closed = closed });
        }, ct);

    public Task<PmiSummaryResult> GetPmiSummaryAsync(CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActiveDoc();
            dynamic pmi = doc.PMI;

            bool show = (bool)pmi.Show;
            bool showDims = (bool)pmi.ShowDimensions;
            bool showAnnots = (bool)pmi.ShowAnnotations;
            int dimCount = (int)pmi.Dimensions.Count;

            dynamic views = pmi.PMIModelViews;
            int viewCount = (int)views.Count;
            var viewNames = new List<string>(viewCount);
            for (int i = 1; i <= viewCount; i++)
            {
                dynamic v = views.Item(i);
                viewNames.Add(ComInterop.TryGetName(v, $"ModelView_{i}"));
            }

            int fcfCount = 0, dfCount = 0, blCount = 0, sfsCount = 0, wsCount = 0;
            try { fcfCount = (int)pmi.FeatureControlFrames.Count; } catch (Exception ex) { _logger.LogDebug(ex, "Could not read PMI.FeatureControlFrames.Count."); }
            try { dfCount = (int)pmi.DatumFrames.Count; } catch (Exception ex) { _logger.LogDebug(ex, "Could not read PMI.DatumFrames.Count."); }
            try { blCount = (int)pmi.Balloons.Count; } catch (Exception ex) { _logger.LogDebug(ex, "Could not read PMI.Balloons.Count."); }
            try { sfsCount = (int)pmi.SurfaceFinishSymbols.Count; } catch (Exception ex) { _logger.LogDebug(ex, "Could not read PMI.SurfaceFinishSymbols.Count."); }
            try { wsCount = (int)pmi.WeldSymbols.Count; } catch (Exception ex) { _logger.LogDebug(ex, "Could not read PMI.WeldSymbols.Count."); }

            return new PmiSummaryResult(show, showDims, showAnnots, dimCount, viewNames, fcfCount, dfCount, blCount, sfsCount, wsCount);
        }, ct);

    public Task<OperationResult> SetPmiVisibilityAsync(
        bool? show = null,
        bool? showDimensions = null,
        bool? showAnnotations = null,
        CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (show is null && showDimensions is null && showAnnotations is null)
                throw new ArgumentException("At least one of show, showDimensions, or showAnnotations must be provided.");

            dynamic doc = GetActiveDoc();
            dynamic pmi = doc.PMI;
            if (show.HasValue) pmi.Show = show.Value;
            if (showDimensions.HasValue) pmi.ShowDimensions = showDimensions.Value;
            if (showAnnotations.HasValue) pmi.ShowAnnotations = showAnnotations.Value;

            bool actualShow = (bool)pmi.Show;
            bool actualDims = (bool)pmi.ShowDimensions;
            bool actualAnnots = (bool)pmi.ShowAnnotations;
            int pmiDimCount = 0;
            try { pmiDimCount = (int)pmi.Dimensions.Count; }
            catch (Exception ex) { _logger.LogDebug(ex, "Could not read PMI.Dimensions.Count in SetPmiVisibility."); }
            // Solid Edge keeps PMI.Show == false when the document has 0 PMI dimensions/annotations;
            // enforce read-back strictly for Show=false or when PMI dimensions exist, and always for ShowDimensions/ShowAnnotations.
            if (show.HasValue && actualShow != show.Value && (!show.Value || pmiDimCount > 0))
                throw new InvalidOperationException($"Solid Edge did not persist PMI.Show={show.Value} (read back {actualShow}).");
            if (showDimensions.HasValue && actualDims != showDimensions.Value)
                throw new InvalidOperationException($"Solid Edge did not persist PMI.ShowDimensions={showDimensions.Value} (read back {actualDims}).");
            if (showAnnotations.HasValue && actualAnnots != showAnnotations.Value)
                throw new InvalidOperationException($"Solid Edge did not persist PMI.ShowAnnotations={showAnnotations.Value} (read back {actualAnnots}).");

            return new OperationResult(
                true,
                $"Updated PMI visibility: Show={actualShow}, ShowDimensions={actualDims}, ShowAnnotations={actualAnnots}.",
                Details: new
                {
                    Show = actualShow,
                    ShowDimensions = actualDims,
                    ShowAnnotations = actualAnnots
                });
        }, ct);

    public Task<OperationResult> CreatePmiModelViewAsync(string name, int renderMode = 1, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("PMI model view name cannot be empty.", nameof(name));
            if (renderMode is < 0 or > 4)
                throw new ArgumentOutOfRangeException(nameof(renderMode), "Render mode must be a valid PMIRenderModeConstants value between 0 and 4.");

            string trimmed = name.Trim();
            dynamic app = _session.GetApplicationOnSta();
            dynamic doc = GetActiveDoc();
            dynamic pmi = doc.PMI;
            int beforeCount = (int)pmi.PMIModelViews.Count;

            dynamic? mv = WithActiveWindow((object)app, _ => (object?)pmi.PMIModelViews.Add(trimmed, renderMode));
            if (mv is null)
                throw new InvalidOperationException($"Solid Edge returned null when creating PMI model view '{trimmed}'.");

            int afterCount = (int)pmi.PMIModelViews.Count;
            if (afterCount <= beforeCount)
                throw new InvalidOperationException($"PMIModelViews.Add did not add model view '{trimmed}' (count remained {afterCount}).");

            string actual = ComInterop.TryGetName(mv, "");
            if (string.IsNullOrWhiteSpace(actual))
                throw new InvalidOperationException($"Solid Edge created PMI model view '{trimmed}' with an empty name.");

            return new OperationResult(
                true,
                $"Created PMI model view '{actual}'.",
                actual,
                new { ModelViewCount = afterCount });
        }, ct);

    private static void ValidateFinite(double value, string paramName)
    {
        if (!double.IsFinite(value))
            throw new ArgumentOutOfRangeException(paramName, $"Parameter '{paramName}' must be a finite number (got {value}).");
    }

    private static void ValidatePoint3DFinite(Point3D pt, string paramName)
    {
        if (!double.IsFinite(pt.X) || !double.IsFinite(pt.Y) || !double.IsFinite(pt.Z))
            throw new ArgumentOutOfRangeException(paramName, $"Point '{paramName}' contains non-finite coordinates ({pt.X}, {pt.Y}, {pt.Z}).");
    }
}
