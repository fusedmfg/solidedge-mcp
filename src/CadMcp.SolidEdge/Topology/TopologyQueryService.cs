using CadMcp.Core.Models;
using CadMcp.SolidEdge.Resolution;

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
            edge.GetRange(ref minPt, ref maxPt);
            var min = ToPoint3DMm(minPt);
            var max = ToPoint3DMm(maxPt);

            double chord = Math.Sqrt(
                Math.Pow(end.X - start.X, 2) +
                Math.Pow(end.Y - start.Y, 2) +
                Math.Pow(end.Z - start.Z, 2));
            double approxLen = chord > 1e-4
                ? Math.Round(chord, 4)
                : Math.Round(Math.PI * Math.Max(max.X - min.X, Math.Max(max.Y - min.Y, max.Z - min.Z)), 4);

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
        -114972029 or 10 => "Cylindrical",
        -114972031 => "Conical",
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

    private static Point3D TryGetFaceNormal(dynamic face, Point3D centroidMm)
    {
        try
        {
            Array pts = new double[] { SeConstants.MmToM(centroidMm.X), SeConstants.MmToM(centroidMm.Y), SeConstants.MmToM(centroidMm.Z) };
            Array normals = Array.CreateInstance(typeof(double), 3);
            face.GetNormal(1, ref pts, ref normals);
            return new Point3D(
                Math.Round(Convert.ToDouble(normals.GetValue(0)), 4),
                Math.Round(Convert.ToDouble(normals.GetValue(1)), 4),
                Math.Round(Convert.ToDouble(normals.GetValue(2)), 4));
        }
        catch
        {
            return new Point3D(0, 0, 0);
        }
    }
}
