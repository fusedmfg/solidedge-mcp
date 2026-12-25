using CadMcp.Core.Models;
using CadMcp.SolidEdge.Interop;
using CadMcp.SolidEdge.Resolution;
using Microsoft.Extensions.Logging;

namespace CadMcp.SolidEdge.Topology;

/// <summary>
/// Generalized B-Rep face and edge topology inspection using Solid Edge GNTTypePropertyConstants.
/// </summary>
internal static class TopologyQueryService
{
    public static IReadOnlyList<FaceTopologyInfo> QueryFaces(dynamic doc, string? geometryFilter = null)
    {
        if ((int)doc.Models.Count == 0) return [];
        dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);
        dynamic faces = model.Body.Faces(SeConstants.IgQueryAll);
        int count = (int)faces.Count;
        var results = new List<FaceTopologyInfo>(count);

        for (int i = 1; i <= count; i++)
        {
            dynamic face = faces.Item(i);
            string form = DescribeTopologyGeometry(face);
            if (!string.IsNullOrWhiteSpace(geometryFilter) &&
                !form.Contains(geometryFilter, StringComparison.OrdinalIgnoreCase))
                continue;

            double areaMm2 = 0;
            try { areaMm2 = Math.Round((double)face.Area * 1e6, 4); } catch { }

            Array minPt = Array.CreateInstance(typeof(double), 3);
            Array maxPt = Array.CreateInstance(typeof(double), 3);
            face.GetExactRange(ref minPt, ref maxPt);

            var min = ToPoint3DMm(minPt);
            var max = ToPoint3DMm(maxPt);
            var centroid = new Point3D(
                Math.Round((min.X + max.X) / 2.0, 4),
                Math.Round((min.Y + max.Y) / 2.0, 4),
                Math.Round((min.Z + max.Z) / 2.0, 4));

            results.Add(new FaceTopologyInfo(i, form, areaMm2, min, max, centroid));
        }

        return results;
    }

    public static IReadOnlyList<EdgeTopologyInfo> QueryEdges(
        dynamic doc,
        string? geometryFilter = null,
        double? minLengthMm = null,
        double? maxLengthMm = null)
    {
        if ((int)doc.Models.Count == 0) return [];
        dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);
        dynamic edges = model.Body.Edges(SeConstants.IgQueryAll);
        int count = (int)edges.Count;
        var results = new List<EdgeTopologyInfo>(count);

        for (int i = 1; i <= count; i++)
        {
            dynamic edge = edges.Item(i);
            string form = DescribeTopologyGeometry(edge);
            if (!string.IsNullOrWhiteSpace(geometryFilter) &&
                !form.Contains(geometryFilter, StringComparison.OrdinalIgnoreCase))
                continue;

            Array startPt = Array.CreateInstance(typeof(double), 3);
            Array endPt = Array.CreateInstance(typeof(double), 3);
            edge.GetEndPoints(ref startPt, ref endPt);
            var start = ToPoint3DMm(startPt);
            var end = ToPoint3DMm(endPt);

            Array minPt = Array.CreateInstance(typeof(double), 3);
            Array maxPt = Array.CreateInstance(typeof(double), 3);
            try { edge.GetExactRange(ref minPt, ref maxPt); }
            catch (Exception ex)
            {
                ReferenceResolver.DiagnosticsLogger?.LogDebug(ex, "Edge[{Index}].GetExactRange failed; falling back to GetRange.", i);
                edge.GetRange(ref minPt, ref maxPt);
            }
            var min = ToPoint3DMm(minPt);
            var max = ToPoint3DMm(maxPt);

            double? exactLenMm = TryGetExactEdgeLengthMm((object)edge, out double measuredMm) ? measuredMm : null;
            double approxLen = ComputeEdgeLengthMm(exactLenMm, start, end, min, max);

            if (minLengthMm.HasValue && approxLen < minLengthMm.Value) continue;
            if (maxLengthMm.HasValue && approxLen > maxLengthMm.Value) continue;

            var mid = new Point3D(
                Math.Round((min.X + max.X) / 2.0, 4),
                Math.Round((min.Y + max.Y) / 2.0, 4),
                Math.Round((min.Z + max.Z) / 2.0, 4));

            results.Add(new EdgeTopologyInfo(i, form, approxLen, start, end, mid));
        }

        return results;
    }

    internal static bool TryGetExactEdgeLengthMm(object edgeObj, out double lengthMm)
    {
        lengthMm = 0.0;
        try
        {
            object?[] uArgs = [0.0, 0.0];
            ComInterop.InvokeByRef(edgeObj, "GetParamExtents", [0, 1], ReferenceResolver.DiagnosticsLogger, uArgs);
            double uMin = Convert.ToDouble(uArgs[0]);
            double uMax = Convert.ToDouble(uArgs[1]);
            if (!double.IsFinite(uMin) || !double.IsFinite(uMax) || Math.Abs(uMax - uMin) <= 1e-12)
                return false;

            double uStart = Math.Min(uMin, uMax);
            double uEnd = Math.Max(uMin, uMax);
            object?[] lArgs = [uStart, uEnd, 0.0];
            ComInterop.InvokeByRef(edgeObj, "GetLengthAtParam", [2], ReferenceResolver.DiagnosticsLogger, lArgs);
            double lenM = Convert.ToDouble(lArgs[2]);
            if (!double.IsFinite(lenM) || lenM <= 1e-9)
                return false;

            lengthMm = Math.Round(SeConstants.MToMm(lenM), 4);
            return true;
        }
        catch (Exception ex)
        {
            ReferenceResolver.DiagnosticsLogger?.LogDebug(ex, "Could not query exact Parasolid edge arc length via GetParamExtents/GetLengthAtParam.");
            return false;
        }
    }

    internal static double ComputeEdgeLengthMm(double? exactLengthMm, Point3D startMm, Point3D endMm, Point3D minMm, Point3D maxMm)
    {
        if (exactLengthMm.HasValue && double.IsFinite(exactLengthMm.Value) && exactLengthMm.Value > 0.0)
            return Math.Round(exactLengthMm.Value, 4);

        double chord = Math.Sqrt(
            Math.Pow(endMm.X - startMm.X, 2) +
            Math.Pow(endMm.Y - startMm.Y, 2) +
            Math.Pow(endMm.Z - startMm.Z, 2));
        return chord > 1e-4
            ? Math.Round(chord, 4)
            : Math.Round(Math.PI * Math.Max(maxMm.X - minMm.X, Math.Max(maxMm.Y - minMm.Y, maxMm.Z - minMm.Z)), 4);
    }

    public static Point3D ToPoint3DMm(Array pt) => new(
        Math.Round(SeConstants.MToMm(Convert.ToDouble(pt.GetValue(0))), 4),
        Math.Round(SeConstants.MToMm(Convert.ToDouble(pt.GetValue(1))), 4),
        Math.Round(SeConstants.MToMm(Convert.ToDouble(pt.GetValue(2))), 4));

    public static int GetGeometryType(dynamic faceOrEdge)
    {
        try
        {
            return Convert.ToInt32(faceOrEdge.Geometry.Type);
        }
        catch
        {
            return Convert.ToInt32(faceOrEdge.GeometryForm);
        }
    }

    public static string DescribeTopologyGeometry(dynamic faceOrEdge) =>
        DescribeGeometryForm(GetGeometryType(faceOrEdge));

    public static string DescribeGeometryForm(int form) => form switch
    {
        SeConstants.IgPlanarFace or 9 => "Planar",
        SeConstants.GntCylinder or 10 => "Cylindrical",
        SeConstants.GntCone => "Conical",
        -114972027 => "Spherical",
        -114972025 => "Toroidal",
        1465959633 => "BSplineSurface",
        167551109 or 1 => "Line",
        167551105 or 2 => "Circle",
        167551107 or 3 => "Ellipse",
        167551103 => "BSplineCurve",
        434530178 => "Polyline",
        -1811952078 => "ParamBSplineCurve",
        _ => $"Form_{form}"
    };
}
