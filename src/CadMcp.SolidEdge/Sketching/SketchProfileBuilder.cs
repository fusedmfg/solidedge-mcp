using CadMcp.Core.Models;
using CadMcp.SolidEdge.Diagnostics;
using Microsoft.Extensions.Logging;

namespace CadMcp.SolidEdge.Sketching;

/// <summary>
/// Result of a validated Solid Edge 2D profile, carrying the COM profile object,
/// an exact on-curve origin point (in meters) for Loft/Sweep alignment, and optional revolution axis.
/// </summary>
internal sealed record BuiltProfile(dynamic Profile, double[] OriginOnCurveM, dynamic? RefAxis = null, object? FirstCurve = null, ILogger? Logger = null)
{
    public void Hide() => SketchProfileBuilder.HideProfileSet((object)Profile, Logger);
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

    public static SketchProfileBuilder FromProfile(object profileObj, ILogger? logger = null) =>
        new((dynamic)profileObj, logger);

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

    public SketchProfileBuilder AddClosedPolygon(IReadOnlyList<Point2D> pts, double? fitToleranceMm = null, Point2D? alignToStartMm = null)
    {
        IReadOnlyList<Point2D> ordered = PrepareClosedPolygonMm(pts, fitToleranceMm, alignToStartMm);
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
        if (_segmentCount == 0)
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

    public SketchProfileBuilder AddClosedBSpline(
        IReadOnlyList<Point2D> fitPointsMm,
        int order = 3,
        double? fitToleranceMm = null,
        Point2D? alignToStartMm = null,
        bool allowTriangleSubdivide = false)
    {
        double[] coords = PrepareClosedBSplineCoordsM(fitPointsMm, fitToleranceMm, alignToStartMm, allowTriangleSubdivide);
        int pointCount = coords.Length / 2;
        Array coordArr = coords;
        _profile.BSplineCurves2d.AddByPoints(Math.Clamp(order, 3, 6), pointCount, ref coordArr);
        if (_segmentCount == 0)
            _originM = [coords[0], coords[1]];
        _segmentCount++;
        return this;
    }

    internal static IReadOnlyList<Point2D> PrepareClosedPolygonMm(
        IReadOnlyList<Point2D> pts,
        double? fitToleranceMm = null,
        Point2D? alignToStartMm = null)
    {
        ArgumentNullException.ThrowIfNull(pts);
        if (pts.Count < 3)
            throw new ArgumentException("Closed polygon requires at least 3 points.");

        var ring = new List<Point2D>(pts.Count);
        for (int i = 0; i < pts.Count; i++)
        {
            var pt = pts[i] ?? throw new ArgumentException($"Polygon point at index {i} cannot be null.");
            if (!double.IsFinite(pt.X) || !double.IsFinite(pt.Y))
                throw new ArgumentOutOfRangeException(nameof(pts), $"Polygon point at index {i} contains non-finite coordinates.");
            if (ring.Count == 0 || double.Hypot(pt.X - ring[^1].X, pt.Y - ring[^1].Y) >= 1e-4)
                ring.Add(pt);
        }
        if (ring.Count > 1 && double.Hypot(ring[^1].X - ring[0].X, ring[^1].Y - ring[0].Y) < 1e-4)
            ring.RemoveAt(ring.Count - 1);
        if (ring.Count < 3)
            throw new ArgumentException("Closed polygon requires at least 3 distinct points.");

        if (fitToleranceMm.HasValue)
        {
            if (!double.IsFinite(fitToleranceMm.Value) || fitToleranceMm.Value < 0)
                throw new ArgumentOutOfRangeException(nameof(fitToleranceMm), "FitToleranceMm must be a finite non-negative number.");
            if (fitToleranceMm.Value > 0 && ring.Count > 4)
                ring = SimplifyClosedLoop(ring, fitToleranceMm.Value);
        }

        var ccw = NormalizeToCcw(ring);
        return alignToStartMm is not null ? AlignClosedLoopStartVertex(ccw, alignToStartMm) : ccw;
    }

    internal static double[] PrepareClosedBSplineCoordsM(
        IReadOnlyList<Point2D> fitPointsMm,
        double? fitToleranceMm = null,
        Point2D? alignToStartMm = null,
        bool allowTriangleSubdivide = false)
    {
        ArgumentNullException.ThrowIfNull(fitPointsMm);
        int minPts = allowTriangleSubdivide ? 3 : 4;
        if (fitPointsMm.Count < minPts)
            throw new ArgumentException($"Closed B-spline requires at least {minPts} fit points.", nameof(fitPointsMm));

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

        if (fitToleranceMm.HasValue)
        {
            if (!double.IsFinite(fitToleranceMm.Value) || fitToleranceMm.Value < 0)
                throw new ArgumentOutOfRangeException(nameof(fitToleranceMm), "FitToleranceMm must be a finite non-negative number.");
            if (fitToleranceMm.Value > 0 && ring.Count > 6)
                ring = SimplifyClosedLoop(ring, fitToleranceMm.Value);
        }

        // Solid Edge BSplineCurves2d.AddByPoints(order=3) needs >= 4 unique fit points when closed;
        // subdivide 3-point loops at edge midpoints when allowTriangleSubdivide is true.
        if (ring.Count == 3 && allowTriangleSubdivide)
        {
            var subdivided = new List<Point2D>(6);
            for (int i = 0; i < 3; i++)
            {
                var a = ring[i];
                var b = ring[(i + 1) % 3];
                subdivided.Add(a);
                subdivided.Add(new Point2D((a.X + b.X) / 2.0, (a.Y + b.Y) / 2.0));
            }
            ring = subdivided;
        }

        IReadOnlyList<Point2D> ccw = NormalizeToCcw(ring);
        if (alignToStartMm is not null)
            ccw = AlignClosedLoopStartVertex(ccw, alignToStartMm);

        var closed = new List<Point2D>(ccw.Count + 1);
        closed.AddRange(ccw);
        closed.Add(ccw[0]);

        double[] coords = new double[closed.Count * 2];
        for (int i = 0; i < closed.Count; i++)
        {
            coords[i * 2] = SeConstants.MmToM(closed[i].X);
            coords[i * 2 + 1] = SeConstants.MmToM(closed[i].Y);
        }
        return coords;
    }

    /// <summary>
    /// Collects all closed polygon loops from single-loop <paramref name="primaryPointsMm"/>,
    /// multi-loop <paramref name="loopsMm"/>, and optional <paramref name="holeLoopsMm"/>.
    /// </summary>
    internal static IReadOnlyList<IReadOnlyList<Point2D>> ResolveClosedLoops(
        IReadOnlyList<Point2D>? primaryPointsMm,
        IReadOnlyList<IReadOnlyList<Point2D>>? loopsMm,
        IReadOnlyList<IReadOnlyList<Point2D>>? holeLoopsMm)
    {
        var result = new List<IReadOnlyList<Point2D>>();
        if (loopsMm is { Count: > 0 })
        {
            foreach (var loop in loopsMm)
            {
                if (loop is null || loop.Count < 3)
                    throw new ArgumentException("Each loop in LoopsMm must contain at least 3 points.");
                result.Add(loop);
            }
        }
        else if (primaryPointsMm is { Count: > 0 })
        {
            result.Add(primaryPointsMm);
        }

        if (holeLoopsMm is { Count: > 0 })
        {
            foreach (var hole in holeLoopsMm)
            {
                if (hole is null || hole.Count < 3)
                    throw new ArgumentException("Each hole loop in HoleLoopsMm must contain at least 3 points.");
                result.Add(hole);
            }
        }

        if (result.Count == 0)
            throw new ArgumentException("At least one closed polygon loop (PointsMm or LoopsMm) is required.");

        return result;
    }

    internal static IReadOnlyList<Point2D> AlignClosedLoopStartVertex(IReadOnlyList<Point2D> ccwPts, Point2D referenceStart)
    {
        if (ccwPts.Count < 2)
            return ccwPts;

        int bestIdx = 0;
        double bestDistSq = double.MaxValue;
        for (int i = 0; i < ccwPts.Count; i++)
        {
            double dx = ccwPts[i].X - referenceStart.X;
            double dy = ccwPts[i].Y - referenceStart.Y;
            double dSq = dx * dx + dy * dy;
            if (dSq < bestDistSq)
            {
                bestDistSq = dSq;
                bestIdx = i;
            }
        }

        if (bestIdx == 0)
            return ccwPts;

        var rotated = new List<Point2D>(ccwPts.Count);
        for (int i = 0; i < ccwPts.Count; i++)
            rotated.Add(ccwPts[(bestIdx + i) % ccwPts.Count]);
        return rotated;
    }

    internal static List<Point2D> SimplifyClosedLoop(IReadOnlyList<Point2D> ring, double toleranceMm)
    {
        if (ring.Count <= 4 || toleranceMm <= 0)
            return ring.ToList();

        // Find the vertex farthest from vertex 0 to split the closed ring into two open chains for RDP simplification
        int splitIdx = ring.Count / 2;
        double maxDistSq = -1;
        for (int i = 1; i < ring.Count; i++)
        {
            double dx = ring[i].X - ring[0].X;
            double dy = ring[i].Y - ring[0].Y;
            double dSq = dx * dx + dy * dy;
            if (dSq > maxDistSq) { maxDistSq = dSq; splitIdx = i; }
        }

        var chain1 = new List<Point2D>(splitIdx + 1);
        for (int i = 0; i <= splitIdx; i++) chain1.Add(ring[i]);
        var chain2 = new List<Point2D>(ring.Count - splitIdx + 1);
        for (int i = splitIdx; i < ring.Count; i++) chain2.Add(ring[i]);
        chain2.Add(ring[0]);

        var simp1 = RdpSimplifyOpen(chain1, toleranceMm);
        var simp2 = RdpSimplifyOpen(chain2, toleranceMm);

        var merged = new List<Point2D>(simp1.Count + simp2.Count);
        merged.AddRange(simp1);
        for (int i = 1; i < simp2.Count - 1; i++) merged.Add(simp2[i]);

        return merged.Count >= 4 ? merged : ring.ToList();
    }

    private static List<Point2D> RdpSimplifyOpen(IReadOnlyList<Point2D> pts, double epsilon)
    {
        if (pts.Count <= 2) return pts.ToList();
        var keep = new bool[pts.Count];
        keep[0] = true;
        keep[^1] = true;
        var stack = new Stack<(int Start, int End)>();
        stack.Push((0, pts.Count - 1));

        while (stack.Count > 0)
        {
            var (start, end) = stack.Pop();
            if (end <= start + 1) continue;

            var a = pts[start];
            var b = pts[end];
            double dx = b.X - a.X;
            double dy = b.Y - a.Y;
            double segLen = double.Hypot(dx, dy);

            double maxDist = -1;
            int idx = -1;
            for (int i = start + 1; i < end; i++)
            {
                double dist = segLen < 1e-9
                    ? double.Hypot(pts[i].X - a.X, pts[i].Y - a.Y)
                    : Math.Abs(dy * pts[i].X - dx * pts[i].Y + b.X * a.Y - b.Y * a.X) / segLen;
                if (dist > maxDist) { maxDist = dist; idx = i; }
            }

            if (maxDist > epsilon && idx > start && idx < end)
            {
                keep[idx] = true;
                stack.Push((start, idx));
                stack.Push((idx, end));
            }
        }

        var result = new List<Point2D>();
        for (int i = 0; i < pts.Count; i++)
            if (keep[i]) result.Add(pts[i]);
        return result;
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

    /// <summary>
    /// Sets <c>Visible</c> on a Solid Edge profile and on every sibling profile inside its parent
    /// <c>ProfileSet.Profiles</c> collection (Solid Edge splits multi-loop profiles into multiple
    /// <c>Profile</c> items on <c>Profile.End</c>; hiding only item 1 leaves loops 2..N visible in blue).
    /// </summary>
    internal static void SetProfileSetVisible(object profileObj, bool visible, ILogger? logger = null)
    {
        dynamic profile = profileObj;
        try { profile.Visible = visible; }
        catch (Exception ex) { logger?.LogDebug(ex, "Could not set Profile.Visible={Visible}.", visible); }

        try
        {
            dynamic? parent = profile.Parent;
            dynamic? profiles = parent?.Profiles;
            if (profiles is null) return;
            int count = (int)profiles.Count;
            for (int i = 1; i <= count; i++)
            {
                try { profiles.Item(i).Visible = visible; }
                catch (Exception ex) { logger?.LogDebug(ex, "Could not set ProfileSet.Profiles[{Index}].Visible={Visible}.", i, visible); }
            }
        }
        catch (Exception ex) { logger?.LogDebug(ex, "Could not traverse Profile.Parent.Profiles to set Visible={Visible}.", visible); }
    }

    internal static void HideProfileSet(object profileObj, ILogger? logger = null) =>
        SetProfileSetVisible(profileObj, visible: false, logger);

    public BuiltProfile CompleteClosed(string contextLabel, bool allowNested = false)
    {
        int flags = allowNested
            ? (SeConstants.IgProfileClosed | SeConstants.IgProfileAllowNested)
            : SeConstants.IgProfileClosed;
        int status = (int)_profile.End(flags);
        if (_logger is not null)
            SolidEdgeLog.ProfileValidated(_logger, contextLabel, status, _segmentCount);
        if (status != 0)
            throw new InvalidOperationException($"{contextLabel} profile validation failed (code {status}).");

        return new BuiltProfile(_profile, _originM, _refAxis, _firstCurve, _logger);
    }

    public BuiltProfile CompleteOpen(string contextLabel = "OpenProfile")
    {
        int status = (int)_profile.End(0);
        if (_logger is not null)
            SolidEdgeLog.ProfileValidated(_logger, contextLabel, status, _segmentCount);
        return new BuiltProfile(_profile, _originM, _refAxis, _firstCurve, _logger);
    }

    public BuiltProfile CompleteWithoutEnd() => new(_profile, _originM, _refAxis, _firstCurve, _logger);

    internal void DeleteProfileSet()
    {
        try { _profile.Parent.Delete(); }
        catch (Exception ex) { _logger?.LogDebug(ex, "Could not delete profile set during rollback."); }
    }
}
