using System.Globalization;
using System.Text;
using CadMcp.Core.Models;
using CadMcp.SolidEdge.Resolution;
using CadMcp.SolidEdge.Topology;
using Microsoft.Extensions.Logging;

namespace CadMcp.SolidEdge.Interop;

internal sealed record DxfEntitiesSummary(int TotalEntities, int Lines, int Circles, int Arcs, int OtherEntities);

internal abstract record DxfEntity2D;

internal sealed record DxfLine2D(double X1, double Y1, double X2, double Y2) : DxfEntity2D;

internal sealed record DxfCircle2D(double Cx, double Cy, double Radius) : DxfEntity2D;

internal sealed record DxfArc2D(double Cx, double Cy, double Radius, double StartAngleDeg, double EndAngleDeg) : DxfEntity2D;

internal readonly record struct PlanarBasis(Point3D OriginM, Point3D U, Point3D V, Point3D Normal);

/// <summary>
/// Exports a Solid Edge Part (.par) primary planar face to a lossless 1:1 2D DXF in millimeters
/// (with a right-handed basis matching the outward face normal) and strictly validates DXF ENTITIES
/// sections (never matching keywords inside CLASSES/TABLES/BLOCKS/OBJECTS).
/// </summary>
internal static class DxfFaceExporter
{
    private const int GntLine = 167551109;
    private const int GntCircle = 167551105;

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private static readonly HashSet<string> StructuralMarkers = new(StringComparer.OrdinalIgnoreCase)
    {
        "VERTEX", "SEQEND", "ENDBLK", "ENDTAB", "TABLE", "BLOCK"
    };

    private static readonly HashSet<string> KnownOtherEntityTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "ELLIPSE", "SPLINE", "POLYLINE", "LWPOLYLINE", "POINT", "INSERT",
        "SOLID", "3DFACE", "HATCH", "TEXT", "MTEXT", "RAY", "XLINE",
        "LEADER", "MLEADER", "DIMENSION", "TRACE", "SHAPE", "ATTDEF", "ATTRIB",
        "VIEWPORT", "REGION", "3DSOLID", "BODY", "IMAGE", "WIPEOUT"
    };

    public static DxfEntitiesSummary InspectEntitiesFile(string path)
    {
        string content = File.ReadAllText(path);
        return InspectEntitiesSection(content);
    }

    public static DxfEntitiesSummary InspectEntitiesSection(string dxfContent)
    {
        if (string.IsNullOrEmpty(dxfContent))
            return new DxfEntitiesSummary(0, 0, 0, 0, 0);

        using var reader = new StringReader(dxfContent);
        bool inSectionHeader = false;
        bool inEntities = false;
        int lines = 0, circles = 0, arcs = 0, other = 0;

        while (true)
        {
            string? codeLine = reader.ReadLine();
            if (codeLine is null) break;
            string? valLine = reader.ReadLine();
            if (valLine is null) break;

            string code = codeLine.Trim();
            string val = valLine.Trim();

            if (code == "0")
            {
                if (val.Equals("EOF", StringComparison.OrdinalIgnoreCase))
                    break;
                if (val.Equals("SECTION", StringComparison.OrdinalIgnoreCase))
                {
                    inSectionHeader = true;
                    inEntities = false;
                    continue;
                }
                if (val.Equals("ENDSEC", StringComparison.OrdinalIgnoreCase))
                {
                    inSectionHeader = false;
                    if (inEntities)
                        break;
                    continue;
                }

                inSectionHeader = false;
                if (!inEntities)
                    continue;

                if (StructuralMarkers.Contains(val))
                    continue;

                if (val.Equals("LINE", StringComparison.OrdinalIgnoreCase))
                    lines++;
                else if (val.Equals("CIRCLE", StringComparison.OrdinalIgnoreCase))
                    circles++;
                else if (val.Equals("ARC", StringComparison.OrdinalIgnoreCase))
                    arcs++;
                else if (KnownOtherEntityTypes.Contains(val))
                    other++;
            }
            else if (inSectionHeader && code == "2")
            {
                inEntities = val.Equals("ENTITIES", StringComparison.OrdinalIgnoreCase);
                inSectionHeader = false;
            }
        }

        return new DxfEntitiesSummary(lines + circles + arcs + other, lines, circles, arcs, other);
    }

    /// <summary>
    /// Builds a strictly right-handed orthonormal 2D basis (<c>U × V == Normal</c>) on the face plane
    /// so asymmetric contours viewed from outside the solid are never mirrored.
    /// Axis-aligned faces use cardinal axes to keep exact 1:1 world coordinates.
    /// </summary>
    public static PlanarBasis BuildPlanarBasis(Point3D planePointM, Point3D unitNormal)
    {
        double len = Math.Sqrt(unitNormal.X * unitNormal.X + unitNormal.Y * unitNormal.Y + unitNormal.Z * unitNormal.Z);
        if (!double.IsFinite(len) || len < 1e-9)
            throw new ArgumentException("Plane normal must be a finite non-zero vector.", nameof(unitNormal));

        var n = new Point3D(unitNormal.X / len, unitNormal.Y / len, unitNormal.Z / len);

        if (Math.Abs(n.Z) > 0.9999)
        {
            return n.Z >= 0
                ? new PlanarBasis(new Point3D(0.0, 0.0, planePointM.Z), new Point3D(1.0, 0.0, 0.0), new Point3D(0.0, 1.0, 0.0), new Point3D(0.0, 0.0, 1.0))
                : new PlanarBasis(new Point3D(0.0, 0.0, planePointM.Z), new Point3D(1.0, 0.0, 0.0), new Point3D(0.0, -1.0, 0.0), new Point3D(0.0, 0.0, -1.0));
        }
        if (Math.Abs(n.Y) > 0.9999)
        {
            return n.Y >= 0
                ? new PlanarBasis(new Point3D(0.0, planePointM.Y, 0.0), new Point3D(-1.0, 0.0, 0.0), new Point3D(0.0, 0.0, 1.0), new Point3D(0.0, 1.0, 0.0))
                : new PlanarBasis(new Point3D(0.0, planePointM.Y, 0.0), new Point3D(1.0, 0.0, 0.0), new Point3D(0.0, 0.0, 1.0), new Point3D(0.0, -1.0, 0.0));
        }
        if (Math.Abs(n.X) > 0.9999)
        {
            return n.X >= 0
                ? new PlanarBasis(new Point3D(planePointM.X, 0.0, 0.0), new Point3D(0.0, 1.0, 0.0), new Point3D(0.0, 0.0, 1.0), new Point3D(1.0, 0.0, 0.0))
                : new PlanarBasis(new Point3D(planePointM.X, 0.0, 0.0), new Point3D(0.0, -1.0, 0.0), new Point3D(0.0, 0.0, 1.0), new Point3D(-1.0, 0.0, 0.0));
        }

        // General tilted planar face: right-handed orthonormal (U, V) with Origin = planePointM
        var up = Math.Abs(n.Z) > 0.9 ? new Point3D(1.0, 0.0, 0.0) : new Point3D(0.0, 0.0, 1.0);
        var uRaw = Cross(up, n);
        double uLen = Math.Sqrt(uRaw.X * uRaw.X + uRaw.Y * uRaw.Y + uRaw.Z * uRaw.Z);
        var u = new Point3D(uRaw.X / uLen, uRaw.Y / uLen, uRaw.Z / uLen);
        var v = Cross(n, u);
        return new PlanarBasis(planePointM, u, v, n);
    }

    public static (double StartAngleDeg, double EndAngleDeg) ComputeCcwArcAnglesDeg(
        double cx, double cy,
        double sx, double sy,
        double ex, double ey,
        double mx, double my)
    {
        if (!double.IsFinite(cx) || !double.IsFinite(cy) ||
            !double.IsFinite(sx) || !double.IsFinite(sy) ||
            !double.IsFinite(ex) || !double.IsFinite(ey) ||
            !double.IsFinite(mx) || !double.IsFinite(my))
            throw new ArgumentException("Arc coordinates must be finite numbers.");

        if (double.Hypot(sx - cx, sy - cy) < 1e-9 ||
            double.Hypot(ex - cx, ey - cy) < 1e-9 ||
            double.Hypot(mx - cx, my - cy) < 1e-9)
            throw new ArgumentException("Arc start, end, and midpoint must not coincide with the arc center.");

        if (double.Hypot(ex - sx, ey - sy) < 1e-9)
            throw new ArgumentException("Arc start and end points are coincident (use CIRCLE for closed curves).");

        static double NormDeg(double deg) => ((deg % 360.0) + 360.0) % 360.0;

        double aStart = NormDeg(Math.Atan2(sy - cy, sx - cx) * (180.0 / Math.PI));
        double aEnd = NormDeg(Math.Atan2(ey - cy, ex - cx) * (180.0 / Math.PI));
        double aMid = NormDeg(Math.Atan2(my - cy, mx - cx) * (180.0 / Math.PI));

        double sweepStartToEnd = NormDeg(aEnd - aStart);
        double sweepStartToMid = NormDeg(aMid - aStart);

        return sweepStartToMid < sweepStartToEnd
            ? (aStart, aEnd)
            : (aEnd, aStart);
    }

    public static string BuildR12DxfMm(IReadOnlyList<DxfEntity2D> entities)
    {
        if (entities is null || entities.Count == 0)
            throw new InvalidOperationException("Cannot build DXF with zero geometric entities.");

        double minX = double.PositiveInfinity, maxX = double.NegativeInfinity;
        double minY = double.PositiveInfinity, maxY = double.NegativeInfinity;

        void Expand(double x, double y)
        {
            if (!double.IsFinite(x) || !double.IsFinite(y))
                throw new InvalidOperationException($"Cannot write non-finite DXF coordinate ({x}, {y}).");
            if (x < minX) minX = x;
            if (x > maxX) maxX = x;
            if (y < minY) minY = y;
            if (y > maxY) maxY = y;
        }

        void ExpandArc(DxfArc2D a)
        {
            if (!double.IsFinite(a.Cx) || !double.IsFinite(a.Cy) || !double.IsFinite(a.Radius) || a.Radius <= 0 ||
                !double.IsFinite(a.StartAngleDeg) || !double.IsFinite(a.EndAngleDeg))
                throw new InvalidOperationException($"Cannot write invalid DXF arc ({a}).");

            static double NormDeg(double d) => ((d % 360.0) + 360.0) % 360.0;
            double s = NormDeg(a.StartAngleDeg);
            double e = NormDeg(a.EndAngleDeg);
            double sweep = NormDeg(e - s);

            double sRad = s * (Math.PI / 180.0);
            double eRad = e * (Math.PI / 180.0);
            Expand(a.Cx + a.Radius * Math.Cos(sRad), a.Cy + a.Radius * Math.Sin(sRad));
            Expand(a.Cx + a.Radius * Math.Cos(eRad), a.Cy + a.Radius * Math.Sin(eRad));

            foreach (double cardinal in (double[])[0.0, 90.0, 180.0, 270.0])
            {
                double delta = NormDeg(cardinal - s);
                if (delta > 1e-9 && delta < sweep - 1e-9)
                {
                    double rad = cardinal * (Math.PI / 180.0);
                    Expand(a.Cx + a.Radius * Math.Cos(rad), a.Cy + a.Radius * Math.Sin(rad));
                }
            }
        }

        foreach (var e in entities)
        {
            switch (e)
            {
                case DxfLine2D l:
                    Expand(l.X1, l.Y1);
                    Expand(l.X2, l.Y2);
                    break;
                case DxfCircle2D c:
                    if (!double.IsFinite(c.Radius) || c.Radius <= 0)
                        throw new InvalidOperationException($"Cannot write invalid DXF circle ({c}).");
                    Expand(c.Cx - c.Radius, c.Cy - c.Radius);
                    Expand(c.Cx + c.Radius, c.Cy + c.Radius);
                    break;
                case DxfArc2D a:
                    ExpandArc(a);
                    break;
            }
        }

        static string Fmt(double v) => v.ToString("F6", CultureInfo.InvariantCulture);

        // Compatibility hybrid header: R12 AC1009 structure (widely accepted by CAM/CAD importers)
        // plus $INSUNITS=4 (mm) and $MEASUREMENT=1 (metric) for unit-aware readers.
        var sb = new StringBuilder(entities.Count * 128 + 512);
        sb.AppendLine("0");
        sb.AppendLine("SECTION");
        sb.AppendLine("2");
        sb.AppendLine("HEADER");
        sb.AppendLine("9");
        sb.AppendLine("$ACADVER");
        sb.AppendLine("1");
        sb.AppendLine("AC1009");
        sb.AppendLine("9");
        sb.AppendLine("$INSUNITS");
        sb.AppendLine("70");
        sb.AppendLine("4");
        sb.AppendLine("9");
        sb.AppendLine("$MEASUREMENT");
        sb.AppendLine("70");
        sb.AppendLine("1");
        sb.AppendLine("9");
        sb.AppendLine("$EXTMIN");
        sb.AppendLine("10");
        sb.AppendLine(Fmt(minX));
        sb.AppendLine("20");
        sb.AppendLine(Fmt(minY));
        sb.AppendLine("30");
        sb.AppendLine("0.000000");
        sb.AppendLine("9");
        sb.AppendLine("$EXTMAX");
        sb.AppendLine("10");
        sb.AppendLine(Fmt(maxX));
        sb.AppendLine("20");
        sb.AppendLine(Fmt(maxY));
        sb.AppendLine("30");
        sb.AppendLine("0.000000");
        sb.AppendLine("0");
        sb.AppendLine("ENDSEC");

        sb.AppendLine("0");
        sb.AppendLine("SECTION");
        sb.AppendLine("2");
        sb.AppendLine("TABLES");
        sb.AppendLine("0");
        sb.AppendLine("TABLE");
        sb.AppendLine("2");
        sb.AppendLine("LAYER");
        sb.AppendLine("70");
        sb.AppendLine("1");
        sb.AppendLine("0");
        sb.AppendLine("LAYER");
        sb.AppendLine("2");
        sb.AppendLine("0");
        sb.AppendLine("70");
        sb.AppendLine("0");
        sb.AppendLine("62");
        sb.AppendLine("7");
        sb.AppendLine("6");
        sb.AppendLine("CONTINUOUS");
        sb.AppendLine("0");
        sb.AppendLine("ENDTAB");
        sb.AppendLine("0");
        sb.AppendLine("ENDSEC");

        sb.AppendLine("0");
        sb.AppendLine("SECTION");
        sb.AppendLine("2");
        sb.AppendLine("ENTITIES");

        foreach (var e in entities)
        {
            switch (e)
            {
                case DxfLine2D l:
                    sb.AppendLine("0");
                    sb.AppendLine("LINE");
                    sb.AppendLine("8");
                    sb.AppendLine("0");
                    sb.AppendLine("10");
                    sb.AppendLine(Fmt(l.X1));
                    sb.AppendLine("20");
                    sb.AppendLine(Fmt(l.Y1));
                    sb.AppendLine("30");
                    sb.AppendLine("0.000000");
                    sb.AppendLine("11");
                    sb.AppendLine(Fmt(l.X2));
                    sb.AppendLine("21");
                    sb.AppendLine(Fmt(l.Y2));
                    sb.AppendLine("31");
                    sb.AppendLine("0.000000");
                    break;

                case DxfCircle2D c:
                    sb.AppendLine("0");
                    sb.AppendLine("CIRCLE");
                    sb.AppendLine("8");
                    sb.AppendLine("0");
                    sb.AppendLine("10");
                    sb.AppendLine(Fmt(c.Cx));
                    sb.AppendLine("20");
                    sb.AppendLine(Fmt(c.Cy));
                    sb.AppendLine("30");
                    sb.AppendLine("0.000000");
                    sb.AppendLine("40");
                    sb.AppendLine(Fmt(c.Radius));
                    break;

                case DxfArc2D a:
                    sb.AppendLine("0");
                    sb.AppendLine("ARC");
                    sb.AppendLine("8");
                    sb.AppendLine("0");
                    sb.AppendLine("10");
                    sb.AppendLine(Fmt(a.Cx));
                    sb.AppendLine("20");
                    sb.AppendLine(Fmt(a.Cy));
                    sb.AppendLine("30");
                    sb.AppendLine("0.000000");
                    sb.AppendLine("40");
                    sb.AppendLine(Fmt(a.Radius));
                    sb.AppendLine("50");
                    sb.AppendLine(Fmt(a.StartAngleDeg));
                    sb.AppendLine("51");
                    sb.AppendLine(Fmt(a.EndAngleDeg));
                    break;
            }
        }

        sb.AppendLine("0");
        sb.AppendLine("ENDSEC");
        sb.AppendLine("0");
        sb.AppendLine("EOF");
        return sb.ToString();
    }

    public static DxfEntitiesSummary ExportPrimaryPlanarFaceDxf(dynamic doc, string outputPath, ILogger logger)
    {
        dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);
        dynamic faces = model.Body.Faces(SeConstants.IgQueryAll);
        int faceCount = (int)faces.Count;

        dynamic? bestFace = null;
        double bestArea = -1.0;
        Point3D bestRootM = new(0, 0, 0);
        Point3D bestNormal = new(0, 0, 1);
        double bestMaxZ = double.NegativeInfinity;

        for (int i = 1; i <= faceCount; i++)
        {
            dynamic face = faces.Item(i);
            int gType;
            try { gType = TopologyQueryService.GetGeometryType(face); }
            catch (Exception ex)
            {
                logger.LogDebug(ex, "Skipping face #{Index} during planar DXF selection (GetGeometryType failed).", i);
                continue;
            }

            if (gType is not (SeConstants.IgPlanarFace or 9))
                continue;

            double area;
            try { area = Convert.ToDouble(face.Area); }
            catch (Exception ex)
            {
                logger.LogDebug(ex, "Skipping planar face #{Index} (Area failed).", i);
                continue;
            }
            if (!double.IsFinite(area) || area <= 0.0)
                continue;

            if (!TryGetPlaneData(face, logger, out Point3D rootM, out Point3D unitNormal, out double maxZM))
                continue;

            bool take = false;
            if (bestFace is null)
            {
                take = true;
            }
            else if (area > bestArea * 1.001)
            {
                take = true;
            }
            else if (Math.Abs(area - bestArea) <= bestArea * 0.001)
            {
                // Tie-break: prefer XY plane (|N.Z|), then +Z top face, then higher MaxZ, then +Y, then +X
                double absZ = Math.Abs(unitNormal.Z);
                double bestAbsZ = Math.Abs(bestNormal.Z);
                if (absZ > bestAbsZ + 1e-4) take = true;
                else if (Math.Abs(absZ - bestAbsZ) <= 1e-4)
                {
                    if (unitNormal.Z > bestNormal.Z + 1e-4) take = true;
                    else if (Math.Abs(unitNormal.Z - bestNormal.Z) <= 1e-4)
                    {
                        if (maxZM > bestMaxZ + 1e-6) take = true;
                        else if (Math.Abs(maxZM - bestMaxZ) <= 1e-6)
                        {
                            if (unitNormal.Y > bestNormal.Y + 1e-4) take = true;
                            else if (Math.Abs(unitNormal.Y - bestNormal.Y) <= 1e-4 && unitNormal.X > bestNormal.X + 1e-4) take = true;
                        }
                    }
                }
            }

            if (take)
            {
                bestFace = face;
                bestArea = area;
                bestRootM = rootM;
                bestNormal = unitNormal;
                bestMaxZ = maxZM;
            }
        }

        if (bestFace is null)
        {
            throw new InvalidOperationException(
                "No planar face exists on the active Part body to project into a 2D DXF. " +
                "Create a 2D Drawing (.dft) or Sheet Metal flat pattern (.psm) before exporting to DXF.");
        }

        PlanarBasis basis = BuildPlanarBasis(bestRootM, bestNormal);
        dynamic faceEdges = bestFace.Edges;
        int edgeCount = (int)faceEdges.Count;
        var entities = new List<DxfEntity2D>(edgeCount);

        for (int i = 1; i <= edgeCount; i++)
        {
            dynamic edge = faceEdges.Item(i);
            int gType;
            try { gType = TopologyQueryService.GetGeometryType(edge); }
            catch (Exception ex)
            {
                throw new InvalidOperationException(
                    $"Failed to read geometry type for edge #{i} of the primary planar face during DXF export (refusing to emit an incomplete contour).",
                    ex);
            }

            if (gType is GntLine or 1)
            {
                Array sPt = Array.CreateInstance(typeof(double), 3);
                Array ePt = Array.CreateInstance(typeof(double), 3);
                edge.GetEndPoints(ref sPt, ref ePt);
                var (x1, y1) = ProjectToMm(basis, ReadPoint3D(sPt));
                var (x2, y2) = ProjectToMm(basis, ReadPoint3D(ePt));
                double lineLen = double.Hypot(x2 - x1, y2 - y1);
                if (double.IsFinite(lineLen) && lineLen >= 1e-5)
                    entities.Add(new DxfLine2D(x1, y1, x2, y2));
            }
            else if (gType is GntCircle or 2)
            {
                dynamic geom = edge.Geometry;
                object?[] cArgs = [new double[3], new double[3], 0.0];
                ComInterop.InvokeByRef((object)geom, "GetCircleData", [0, 1, 2], logger, cArgs);
                var centerM = ReadPoint3D((Array)cArgs[0]!);
                double radiusMm = SeConstants.MToMm(Convert.ToDouble(cArgs[2]));
                if (!double.IsFinite(radiusMm) || radiusMm < 1e-5)
                    continue;

                var (cx, cy) = ProjectToMm(basis, centerM);
                if (!double.IsFinite(cx) || !double.IsFinite(cy))
                    throw new InvalidOperationException($"Circle edge #{i} projected to non-finite center ({cx}, {cy}).");

                bool isClosed = Convert.ToBoolean(edge.IsClosed);
                if (isClosed)
                {
                    entities.Add(new DxfCircle2D(cx, cy, radiusMm));
                }
                else
                {
                    Array sPt = Array.CreateInstance(typeof(double), 3);
                    Array ePt = Array.CreateInstance(typeof(double), 3);
                    edge.GetEndPoints(ref sPt, ref ePt);
                    var (sx, sy) = ProjectToMm(basis, ReadPoint3D(sPt));
                    var (ex, ey) = ProjectToMm(basis, ReadPoint3D(ePt));

                    object?[] uArgs = [0.0, 0.0];
                    ComInterop.InvokeByRef((object)edge, "GetParamExtents", [0, 1], logger, uArgs);
                    double uMin = Convert.ToDouble(uArgs[0]);
                    double uMax = Convert.ToDouble(uArgs[1]);
                    if (!double.IsFinite(uMin) || !double.IsFinite(uMax) || Math.Abs(uMax - uMin) <= 1e-12)
                        throw new InvalidOperationException($"Arc edge #{i} returned invalid parameter extents [{uMin}, {uMax}].");

                    double uMid = 0.5 * (uMin + uMax);
                    object?[] pArgs = [1, new[] { uMid }, new double[3]];
                    ComInterop.InvokeByRef((object)edge, "GetPointAtParam", [1, 2], logger, pArgs);
                    var (mx, my) = ProjectToMm(basis, ReadPoint3D((Array)pArgs[2]!));

                    var (startDeg, endDeg) = ComputeCcwArcAnglesDeg(cx, cy, sx, sy, ex, ey, mx, my);
                    entities.Add(new DxfArc2D(cx, cy, radiusMm, startDeg, endDeg));
                }
            }
            else
            {
                // General curve (ellipse, BSpline, polyline): sample along parameter extents into LINE segments
                object?[] uArgs = [0.0, 0.0];
                ComInterop.InvokeByRef((object)edge, "GetParamExtents", [0, 1], logger, uArgs);
                double uMin = Convert.ToDouble(uArgs[0]);
                double uMax = Convert.ToDouble(uArgs[1]);
                if (!double.IsFinite(uMin) || !double.IsFinite(uMax) || Math.Abs(uMax - uMin) <= 1e-12)
                    throw new InvalidOperationException($"Curve edge #{i} (type={gType}) returned invalid parameter extents [{uMin}, {uMax}].");

                int segments;
                if (TopologyQueryService.TryGetExactEdgeLengthMm((object)edge, out double measuredMm) &&
                    double.IsFinite(measuredMm) && measuredMm > 0.0)
                {
                    segments = (int)Math.Clamp(Math.Ceiling(measuredMm / 0.5), 16.0, 128.0);
                }
                else
                {
                    logger.LogDebug("Could not measure exact length of curve edge #{Index} (type={Type}); sampling with 64 segments.", i, gType);
                    segments = 64;
                }

                var uParams = new double[segments + 1];
                for (int k = 0; k <= segments; k++)
                    uParams[k] = uMin + (uMax - uMin) * k / segments;

                var ptsOut = new double[(segments + 1) * 3];
                object?[] pArgs = [segments + 1, uParams, ptsOut];
                ComInterop.InvokeByRef((object)edge, "GetPointAtParam", [1, 2], logger, pArgs);
                var sampled = (Array)pArgs[2]!;

                for (int k = 0; k < segments; k++)
                {
                    var p1 = new Point3D(
                        Convert.ToDouble(sampled.GetValue(k * 3)),
                        Convert.ToDouble(sampled.GetValue(k * 3 + 1)),
                        Convert.ToDouble(sampled.GetValue(k * 3 + 2)));
                    var p2 = new Point3D(
                        Convert.ToDouble(sampled.GetValue((k + 1) * 3)),
                        Convert.ToDouble(sampled.GetValue((k + 1) * 3 + 1)),
                        Convert.ToDouble(sampled.GetValue((k + 1) * 3 + 2)));
                    var (x1, y1) = ProjectToMm(basis, p1);
                    var (x2, y2) = ProjectToMm(basis, p2);
                    double segLen = double.Hypot(x2 - x1, y2 - y1);
                    if (double.IsFinite(segLen) && segLen >= 1e-5)
                        entities.Add(new DxfLine2D(x1, y1, x2, y2));
                }
            }
        }

        if (entities.Count == 0)
            throw new InvalidOperationException("Primary planar face yielded 0 exportable 2D DXF entities.");

        string dxfText = BuildR12DxfMm(entities);
        File.WriteAllText(outputPath, dxfText, Utf8NoBom);
        return InspectEntitiesFile(outputPath);
    }

    private static bool TryGetPlaneData(dynamic face, ILogger logger, out Point3D rootM, out Point3D unitNormal, out double maxZM)
    {
        rootM = new Point3D(0, 0, 0);
        unitNormal = new Point3D(0, 0, 1);
        maxZM = double.NegativeInfinity;
        bool hasOrigin = false;

        try
        {
            Array minPt = Array.CreateInstance(typeof(double), 3);
            Array maxPt = Array.CreateInstance(typeof(double), 3);
            face.GetExactRange(ref minPt, ref maxPt);
            maxZM = Convert.ToDouble(maxPt.GetValue(2));
            rootM = new Point3D(
                0.5 * (Convert.ToDouble(minPt.GetValue(0)) + Convert.ToDouble(maxPt.GetValue(0))),
                0.5 * (Convert.ToDouble(minPt.GetValue(1)) + Convert.ToDouble(maxPt.GetValue(1))),
                0.5 * (Convert.ToDouble(minPt.GetValue(2)) + Convert.ToDouble(maxPt.GetValue(2))));
            hasOrigin = double.IsFinite(rootM.X) && double.IsFinite(rootM.Y) && double.IsFinite(rootM.Z) && double.IsFinite(maxZM);
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Could not read Face.GetExactRange during planar DXF selection.");
        }

        try
        {
            object?[] planeArgs = [new double[3], new double[3]];
            ComInterop.InvokeByRef((object)face.Geometry, "GetPlaneData", [0, 1], logger, planeArgs);
            var candidateRoot = ReadPoint3D((Array)planeArgs[0]!);
            var n = ReadPoint3D((Array)planeArgs[1]!);
            double nLen = Math.Sqrt(n.X * n.X + n.Y * n.Y + n.Z * n.Z);
            if (double.IsFinite(nLen) && nLen > 1e-9 &&
                double.IsFinite(candidateRoot.X) && double.IsFinite(candidateRoot.Y) && double.IsFinite(candidateRoot.Z))
            {
                rootM = candidateRoot;
                if (!double.IsFinite(maxZM))
                    maxZM = candidateRoot.Z;
                unitNormal = new Point3D(n.X / nLen, n.Y / nLen, n.Z / nLen);
                return true;
            }
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Face.Geometry.GetPlaneData failed; falling back to GetParamRange/GetNormal.");
        }

        if (!hasOrigin)
            return false;

        try
        {
            object?[] rangeArgs = [new double[2], new double[2]];
            ComInterop.InvokeByRef((object)face, "GetParamRange", [0, 1], logger, rangeArgs);
            var minP = (Array)rangeArgs[0]!;
            var maxP = (Array)rangeArgs[1]!;
            double[] midP =
            [
                0.5 * (Convert.ToDouble(minP.GetValue(0)) + Convert.ToDouble(maxP.GetValue(0))),
                0.5 * (Convert.ToDouble(minP.GetValue(1)) + Convert.ToDouble(maxP.GetValue(1)))
            ];
            object?[] normArgs = [1, midP, new double[3]];
            ComInterop.InvokeByRef((object)face, "GetNormal", [1, 2], logger, normArgs);
            var n = ReadPoint3D((Array)normArgs[2]!);
            double nLen = Math.Sqrt(n.X * n.X + n.Y * n.Y + n.Z * n.Z);
            if (double.IsFinite(nLen) && nLen > 1e-9)
            {
                unitNormal = new Point3D(n.X / nLen, n.Y / nLen, n.Z / nLen);
                return true;
            }
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Face GetParamRange/GetNormal fallback failed.");
        }

        return false;
    }

    private static (double XMm, double YMm) ProjectToMm(PlanarBasis basis, Point3D ptM)
    {
        double dx = ptM.X - basis.OriginM.X;
        double dy = ptM.Y - basis.OriginM.Y;
        double dz = ptM.Z - basis.OriginM.Z;
        double uM = dx * basis.U.X + dy * basis.U.Y + dz * basis.U.Z;
        double vM = dx * basis.V.X + dy * basis.V.Y + dz * basis.V.Z;
        return (SeConstants.MToMm(uM), SeConstants.MToMm(vM));
    }

    private static Point3D ReadPoint3D(Array arr) => new(
        Convert.ToDouble(arr.GetValue(0)),
        Convert.ToDouble(arr.GetValue(1)),
        Convert.ToDouble(arr.GetValue(2)));

    private static Point3D Cross(Point3D a, Point3D b) => new(
        a.Y * b.Z - a.Z * b.Y,
        a.Z * b.X - a.X * b.Z,
        a.X * b.Y - a.Y * b.X);
}
