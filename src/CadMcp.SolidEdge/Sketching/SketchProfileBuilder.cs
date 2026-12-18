using CadMcp.Core.Models;
using CadMcp.SolidEdge.Diagnostics;
using Microsoft.Extensions.Logging;

namespace CadMcp.SolidEdge.Sketching;

/// <summary>
/// Result of a validated Solid Edge 2D profile, carrying the COM profile object,
/// an exact on-curve origin point (in meters) for Loft/Sweep alignment, and optional revolution axis.
/// </summary>
internal sealed record BuiltProfile(dynamic Profile, double[] OriginOnCurveM, dynamic? RefAxis = null, object? FirstCurve = null)
{
    public void Hide()
    {
        try { Profile.Visible = false; } catch { /* ignore */ }
    }
}

/// <summary>
/// Unified fluent 2D sketch/profile builder for Solid Edge.
/// Guarantees CCW polygon winding (so ProfileSide=igLeft is consistently interior),
/// automatic Relations2d.AddKeypoint endpoint chaining, on-curve origin tracking,
/// and strict Profile.End validation across all sketch primitives.
/// </summary>
internal sealed class SketchProfileBuilder
{
    private readonly dynamic _profile;
    private readonly ILogger? _logger;
    private double[] _originM = [0.0, 0.0];
    private dynamic? _refAxis;
    private object? _firstCurve;
    private int _segmentCount;

    private SketchProfileBuilder(dynamic profile, ILogger? logger)
    {
        _profile = profile;
        _logger = logger;
    }

    public static SketchProfileBuilder Begin(object docObj, object refPlaneObj, ILogger? logger = null)
    {
        dynamic doc = docObj;
        dynamic profile = doc.ProfileSets.Add().Profiles.Add(refPlaneObj);
        return new SketchProfileBuilder(profile, logger);
    }

    /// <summary>
    /// Creates a profile inside a persistent <c>doc.Sketches</c> feature (required when downstream
    /// reference planes such as <c>RefPlanes.AddNormalToCurve</c> parent to a curve in this profile).
    /// </summary>
    public static SketchProfileBuilder BeginInSketch(object docObj, object refPlaneObj, ILogger? logger = null)
    {
        dynamic doc = docObj;
        dynamic profile = doc.Sketches.Add().Profiles.Add(refPlaneObj);
        return new SketchProfileBuilder(profile, logger);
    }

    public SketchProfileBuilder AddCircle(double centerXMm, double centerYMm, double diameterMm)
    {
        double rMm = diameterMm / 2.0;
        double cxM = SeConstants.MmToM(centerXMm);
        double cyM = SeConstants.MmToM(centerYMm);
        double rM = SeConstants.MmToM(rMm);

        _profile.Circles2d.AddByCenterRadius(cxM, cyM, rM);
        _originM = [cxM + rM, cyM];
        _segmentCount++;
        return this;
    }

    public SketchProfileBuilder AddEllipse(double centerXMm, double centerYMm, double widthMm, double depthMm)
    {
        if (!double.IsFinite(centerXMm) || !double.IsFinite(centerYMm))
            throw new ArgumentOutOfRangeException(nameof(centerXMm), "Ellipse center coordinates must be finite.");
        if (!double.IsFinite(widthMm) || widthMm <= 0 || !double.IsFinite(depthMm) || depthMm <= 0)
            throw new ArgumentOutOfRangeException(nameof(widthMm), "Ellipse width and depth must be finite positive numbers.");

        double rxM = SeConstants.MmToM(widthMm / 2.0);
        double ryM = SeConstants.MmToM(depthMm / 2.0);
        double cxM = SeConstants.MmToM(centerXMm);
        double cyM = SeConstants.MmToM(centerYMm);

        double majorX, majorY, ratio;
        if (rxM >= ryM)
        {
            majorX = cxM + rxM;
            majorY = cyM;
            ratio = ryM / rxM;
        }
        else
        {
            majorX = cxM;
            majorY = cyM + ryM;
            ratio = rxM / ryM;
        }

        _profile.Ellipses2d.AddByCenter(cxM, cyM, majorX, majorY, ratio, SeConstants.IgGeom2dOrientCounterClockwise);
        _originM = [majorX, majorY];
        _segmentCount++;
        return this;
    }

    public SketchProfileBuilder AddRectangle(double centerXMm, double centerYMm, double widthMm, double depthMm)
    {
        double hw = widthMm / 2.0;
        double hd = depthMm / 2.0;
        return AddClosedPolygon(
        [
            new(centerXMm - hw, centerYMm - hd),
            new(centerXMm + hw, centerYMm - hd),
            new(centerXMm + hw, centerYMm + hd),
            new(centerXMm - hw, centerYMm + hd)
        ]);
    }

    public SketchProfileBuilder AddClosedPolygon(IReadOnlyList<Point2D> pts)
    {
        if (pts.Count < 3)
            throw new ArgumentException("Closed polygon requires at least 3 points.");

        IReadOnlyList<Point2D> ordered = NormalizeToCcw(pts);
        var lines = new List<object>(ordered.Count);

        for (int i = 0; i < ordered.Count; i++)
        {
            var p1 = ordered[i];
            var p2 = ordered[(i + 1) % ordered.Count];
            if (double.Hypot(p2.X - p1.X, p2.Y - p1.Y) < 1e-6) continue;
            object line = _profile.Lines2d.AddBy2Points(
                SeConstants.MmToM(p1.X), SeConstants.MmToM(p1.Y),
                SeConstants.MmToM(p2.X), SeConstants.MmToM(p2.Y));
            lines.Add(line);
        }

        if (lines.Count < 3)
            throw new ArgumentException("Closed polygon collapsed to fewer than 3 non-degenerate edges.");

        dynamic rels = _profile.Relations2d;
        for (int i = 0; i < lines.Count; i++)
        {
            rels.AddKeypoint(lines[i], SeConstants.IgLineEnd, lines[(i + 1) % lines.Count], SeConstants.IgLineStart, true);
        }

        // Vertex origin (required by Solid Edge Loft/Sweep cross-section alignment)
        _originM = [SeConstants.MmToM(ordered[0].X), SeConstants.MmToM(ordered[0].Y)];
        _segmentCount += lines.Count;
        return this;
    }

    public SketchProfileBuilder AddObroundSlot(Point2D startMm, Point2D endMm, double slotWidthMm)
    {
        double dx = endMm.X - startMm.X;
        double dy = endMm.Y - startMm.Y;
        double len = double.Hypot(dx, dy);
        if (len < 1e-4)
            throw new ArgumentException("Slot start and end centers must be distinct.");

        double r = slotWidthMm / 2.0;
        double nx = -dy / len;
        double ny = dx / len;

        var p1a = new Point2D(startMm.X + nx * r, startMm.Y + ny * r);
        var p2a = new Point2D(endMm.X + nx * r, endMm.Y + ny * r);
        var p2b = new Point2D(endMm.X - nx * r, endMm.Y - ny * r);
        var p1b = new Point2D(startMm.X - nx * r, startMm.Y - ny * r);

        // Build strictly counter-clockwise (CCW) so Solid Edge ProfileSide=igLeft is ALWAYS interior:
        // p1b -> p2b (bottom line) -> CCW arc at endMm (p2b -> p2a) -> p2a -> p1a (top line) -> CCW arc at startMm (p1a -> p1b)
        object l1 = _profile.Lines2d.AddBy2Points(SeConstants.MmToM(p1b.X), SeConstants.MmToM(p1b.Y), SeConstants.MmToM(p2b.X), SeConstants.MmToM(p2b.Y));
        object a1 = _profile.Arcs2d.AddByCenterStartEnd(
            SeConstants.MmToM(endMm.X), SeConstants.MmToM(endMm.Y),
            SeConstants.MmToM(p2b.X), SeConstants.MmToM(p2b.Y),
            SeConstants.MmToM(p2a.X), SeConstants.MmToM(p2a.Y));
        object l2 = _profile.Lines2d.AddBy2Points(SeConstants.MmToM(p2a.X), SeConstants.MmToM(p2a.Y), SeConstants.MmToM(p1a.X), SeConstants.MmToM(p1a.Y));
        object a2 = _profile.Arcs2d.AddByCenterStartEnd(
            SeConstants.MmToM(startMm.X), SeConstants.MmToM(startMm.Y),
            SeConstants.MmToM(p1a.X), SeConstants.MmToM(p1a.Y),
            SeConstants.MmToM(p1b.X), SeConstants.MmToM(p1b.Y));

        dynamic rels = _profile.Relations2d;
        rels.AddKeypoint(l1, SeConstants.IgLineEnd, a1, SeConstants.IgArcStart, true);
        rels.AddKeypoint(a1, SeConstants.IgArcEnd, l2, SeConstants.IgLineStart, true);
        rels.AddKeypoint(l2, SeConstants.IgLineEnd, a2, SeConstants.IgArcStart, true);
        rels.AddKeypoint(a2, SeConstants.IgArcEnd, l1, SeConstants.IgLineStart, true);

        _originM = [SeConstants.MmToM(p1b.X), SeConstants.MmToM(p1b.Y)];
        _segmentCount += 4;
        return this;
    }

    public SketchProfileBuilder AddClosedBSpline(IReadOnlyList<Point2D> fitPointsMm, int order = 3)
    {
        double[] coords = PrepareClosedBSplineCoordsM(fitPointsMm);
        int pointCount = coords.Length / 2;
        Array coordArr = coords;
        _profile.BSplineCurves2d.AddByPoints(Math.Clamp(order, 3, 6), pointCount, ref coordArr);
        _originM = [coords[0], coords[1]];
        _segmentCount++;
        return this;
    }

    internal static double[] PrepareClosedBSplineCoordsM(IReadOnlyList<Point2D> fitPointsMm)
    {
        ArgumentNullException.ThrowIfNull(fitPointsMm);
        if (fitPointsMm.Count < 4)
            throw new ArgumentException("Closed B-spline requires at least 4 fit points.", nameof(fitPointsMm));

        var ring = new List<Point2D>(fitPointsMm.Count);
        for (int i = 0; i < fitPointsMm.Count; i++)
        {
            var pt = fitPointsMm[i] ?? throw new ArgumentException($"Closed B-spline point at index {i} cannot be null.", nameof(fitPointsMm));
            if (!double.IsFinite(pt.X) || !double.IsFinite(pt.Y))
                throw new ArgumentOutOfRangeException(nameof(fitPointsMm), $"Closed B-spline point at index {i} contains non-finite coordinates.");
            ring.Add(pt);
        }

        if (ring.Count > 1 && double.Hypot(ring[^1].X - ring[0].X, ring[^1].Y - ring[0].Y) <= 1e-4)
            ring.RemoveAt(ring.Count - 1);
        if (ring.Count < 3)
            throw new ArgumentException("Closed B-spline requires at least 3 distinct fit points.", nameof(fitPointsMm));

        for (int i = 0; i < ring.Count; i++)
        {
            var a = ring[i];
            var b = ring[(i + 1) % ring.Count];
            if (double.Hypot(b.X - a.X, b.Y - a.Y) < 1e-4)
                throw new ArgumentException($"Closed B-spline consecutive points at index {i} are coincident.", nameof(fitPointsMm));
        }

        var closed = new List<Point2D>(NormalizeToCcw(ring));
        closed.Add(closed[0]);

        double[] coords = new double[closed.Count * 2];
        for (int i = 0; i < closed.Count; i++)
        {
            coords[i * 2] = SeConstants.MmToM(closed[i].X);
            coords[i * 2 + 1] = SeConstants.MmToM(closed[i].Y);
        }
        return coords;
    }

    private static IReadOnlyList<Point2D> NormalizeToCcw(IReadOnlyList<Point2D> pts)
    {
        double signedArea2 = 0;
        for (int i = 0; i < pts.Count; i++)
        {
            var a = pts[i];
            var b = pts[(i + 1) % pts.Count];
            signedArea2 += (a.X * b.Y) - (b.X * a.Y);
        }
        return signedArea2 < 0 ? pts.Reverse().ToList() : pts;
    }

    public SketchProfileBuilder AddOpenPolyline(IReadOnlyList<Point2D> pts)
    {
        if (pts.Count < 2)
            throw new ArgumentException("Open polyline requires at least 2 points.");

        var lines = new List<object>(pts.Count - 1);
        for (int i = 0; i < pts.Count - 1; i++)
        {
            var p1 = pts[i];
            var p2 = pts[i + 1];
            if (double.Hypot(p2.X - p1.X, p2.Y - p1.Y) < 1e-6) continue;
            lines.Add(_profile.Lines2d.AddBy2Points(
                SeConstants.MmToM(p1.X), SeConstants.MmToM(p1.Y),
                SeConstants.MmToM(p2.X), SeConstants.MmToM(p2.Y)));
        }

        if (lines.Count == 0)
            throw new ArgumentException("Open polyline collapsed to zero non-degenerate segments.");

        dynamic rels = _profile.Relations2d;
        for (int i = 0; i < lines.Count - 1; i++)
        {
            rels.AddKeypoint(lines[i], SeConstants.IgLineEnd, lines[i + 1], SeConstants.IgLineStart, true);
        }

        _originM = [SeConstants.MmToM(pts[0].X), SeConstants.MmToM(pts[0].Y)];
        if (lines.Count > 0)
            _firstCurve ??= lines[0];
        _segmentCount += lines.Count;
        return this;
    }

    public SketchProfileBuilder AddAxisOfRevolution(Point2D startMm, Point2D endMm)
    {
        dynamic axisLine = _profile.Lines2d.AddBy2Points(
            SeConstants.MmToM(startMm.X), SeConstants.MmToM(startMm.Y),
            SeConstants.MmToM(endMm.X), SeConstants.MmToM(endMm.Y));
        _refAxis = _profile.SetAxisOfRevolution(axisLine);
        return this;
    }

    public SketchProfileBuilder AddHolePoint(double xMm, double yMm)
    {
        _profile.Holes2d.Add(SeConstants.MmToM(xMm), SeConstants.MmToM(yMm));
        _segmentCount++;
        return this;
    }

    public SketchProfileBuilder AddCircularPattern(Point2D centerMm, double radiusMm, int count, double totalAngleDeg)
    {
        double cx = SeConstants.MmToM(centerMm.X);
        double cy = SeConstants.MmToM(centerMm.Y);
        double r = SeConstants.MmToM(radiusMm);
        double angleStepRad = SeConstants.DegToRad(totalAngleDeg / Math.Max(1, count));

        if (Math.Abs(totalAngleDeg - 360.0) < 1e-3)
            _profile.CircularPatterns2d.AddByCircle(cx, cy, cx + r, cy, 1, SeConstants.SePatternFitOffset, count, angleStepRad);
        else
            _profile.CircularPatterns2d.AddByArc(cx, cy, cx + r, cy, SeConstants.DegToRad(totalAngleDeg), 1, SeConstants.SePatternFitOffset, count, angleStepRad);

        _segmentCount++;
        return this;
    }

    public SketchProfileBuilder AddRectangularPattern(int countX, int countY, double spacingXMm, double spacingYMm)
    {
        if (countX < 1 || countY < 1)
            throw new ArgumentOutOfRangeException(nameof(countX), "Rectangular pattern counts must be >= 1.");
        if (countX == 1 && countY == 1)
            throw new ArgumentException("Rectangular pattern requires countX > 1 or countY > 1.");
        if (!double.IsFinite(spacingXMm) || !double.IsFinite(spacingYMm))
            throw new ArgumentOutOfRangeException(nameof(spacingXMm), "Rectangular pattern spacings must be finite.");
        if (countX > 1 && Math.Abs(spacingXMm) < 1e-6)
            throw new ArgumentOutOfRangeException(nameof(spacingXMm), "SpacingXMm must be non-zero when countX > 1.");
        if (countY > 1 && Math.Abs(spacingYMm) < 1e-6)
            throw new ArgumentOutOfRangeException(nameof(spacingYMm), "SpacingYMm must be non-zero when countY > 1.");

        double effXMm = countX == 1 && Math.Abs(spacingXMm) < 1e-6 ? Math.Max(Math.Abs(spacingYMm), 1.0) : spacingXMm;
        double effYMm = countY == 1 && Math.Abs(spacingYMm) < 1e-6 ? Math.Max(Math.Abs(spacingXMm), 1.0) : spacingYMm;
        double spX = SeConstants.MmToM(effXMm);
        double spY = SeConstants.MmToM(effYMm);
        double w = spX * Math.Max(1, countX - 1);
        double h = spY * Math.Max(1, countY - 1);
        _profile.RectangularPatterns2d.Add(0.0, 0.0, w, h, 0.0, SeConstants.SePatternFixedOffset, countX, countY, spX, spY);
        _segmentCount++;
        return this;
    }

    public BuiltProfile CompleteClosed(string contextLabel)
    {
        int status = (int)_profile.End(SeConstants.IgProfileClosed);
        if (_logger is not null)
            SolidEdgeLog.ProfileValidated(_logger, contextLabel, status, _segmentCount);
        if (status != 0)
            throw new InvalidOperationException($"{contextLabel} profile validation failed (code {status}).");

        return new BuiltProfile(_profile, _originM, _refAxis, _firstCurve);
    }

    public BuiltProfile CompleteOpen(string contextLabel = "OpenProfile")
    {
        int status = (int)_profile.End(0);
        if (_logger is not null)
            SolidEdgeLog.ProfileValidated(_logger, contextLabel, status, _segmentCount);
        return new BuiltProfile(_profile, _originM, _refAxis, _firstCurve);
    }

    public BuiltProfile CompleteWithoutEnd() => new(_profile, _originM, _refAxis, _firstCurve);
}
