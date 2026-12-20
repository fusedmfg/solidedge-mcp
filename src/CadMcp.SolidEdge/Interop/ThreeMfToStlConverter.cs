using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;

namespace CadMcp.SolidEdge.Interop;

/// <summary>
/// Pure-.NET converter from 3MF (.3mf ZIP/XML, including Production Extension p:path external sub-models)
/// into binary STL for Solid Edge 2026 import.
/// Solid Edge 2026 ships a 3MF export translator (SE3MF.INI) but no registered 3MF import COM class;
/// converting .3mf -> binary .stl in Solid Edge's configured SESTL.ini unit preserves exact millimeter
/// dimensions, multi-object builds, and 3MF affine component/item transforms without COMException.
/// </summary>
internal static class ThreeMfToStlConverter
{
    internal sealed record ConversionResult(
        string StlPath,
        string SourceUnit,
        double SourceMmPerUnit,
        int TriangleCount,
        int ObjectCount);

    private readonly record struct Vec3(double X, double Y, double Z);

    private readonly record struct Mat4x3(
        double M00, double M01, double M02,
        double M10, double M11, double M12,
        double M20, double M21, double M22,
        double M30, double M31, double M32)
    {
        public static readonly Mat4x3 Identity = new(
            1, 0, 0,
            0, 1, 0,
            0, 0, 1,
            0, 0, 0);

        public Vec3 Transform(Vec3 v) => new(
            v.X * M00 + v.Y * M10 + v.Z * M20 + M30,
            v.X * M01 + v.Y * M11 + v.Z * M21 + M31,
            v.X * M02 + v.Y * M12 + v.Z * M22 + M32);

        public double Determinant3x3() =>
            M00 * (M11 * M22 - M12 * M21)
            - M01 * (M10 * M22 - M12 * M20)
            + M02 * (M10 * M21 - M11 * M20);

        /// <summary>Row-vector multiplication: v * (A * B) == (v * A) * B.</summary>
        public static Mat4x3 Multiply(Mat4x3 a, Mat4x3 b) => new(
            a.M00 * b.M00 + a.M01 * b.M10 + a.M02 * b.M20,
            a.M00 * b.M01 + a.M01 * b.M11 + a.M02 * b.M21,
            a.M00 * b.M02 + a.M01 * b.M12 + a.M02 * b.M22,

            a.M10 * b.M00 + a.M11 * b.M10 + a.M12 * b.M20,
            a.M10 * b.M01 + a.M11 * b.M11 + a.M12 * b.M21,
            a.M10 * b.M02 + a.M11 * b.M12 + a.M12 * b.M22,

            a.M20 * b.M00 + a.M21 * b.M10 + a.M22 * b.M20,
            a.M20 * b.M01 + a.M21 * b.M11 + a.M22 * b.M21,
            a.M20 * b.M02 + a.M21 * b.M12 + a.M22 * b.M22,

            a.M30 * b.M00 + a.M31 * b.M10 + a.M32 * b.M20 + b.M30,
            a.M30 * b.M01 + a.M31 * b.M11 + a.M32 * b.M21 + b.M31,
            a.M30 * b.M02 + a.M31 * b.M12 + a.M32 * b.M22 + b.M32);

        public static Mat4x3 Parse(string? text, double translationScale = 1.0)
        {
            if (string.IsNullOrWhiteSpace(text))
                return Identity;

            string[] parts = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 12)
                throw new InvalidDataException($"Invalid 3MF transform attribute (expected 12 numbers, got {parts.Length}): '{text}'.");

            double[] v = new double[12];
            for (int i = 0; i < 12; i++)
            {
                if (!double.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out v[i]) || !double.IsFinite(v[i]))
                    throw new InvalidDataException($"Invalid numeric entry in 3MF transform attribute: '{parts[i]}'.");
            }

            // Linear 3x3 submatrix is dimensionless; scale translation vector into millimeters using declaring part's unit.
            return new Mat4x3(
                v[0], v[1], v[2],
                v[3], v[4], v[5],
                v[6], v[7], v[8],
                v[9] * translationScale, v[10] * translationScale, v[11] * translationScale);
        }
    }

    private sealed class ThreeMfObject
    {
        public required string Id { get; init; }
        public List<Vec3>? Vertices { get; init; }
        public List<(int V1, int V2, int V3)>? Triangles { get; init; }
        public List<(string TargetModelPath, string ObjectId, Mat4x3 Transform)>? Components { get; init; }
    }

    private sealed class ParsedModelPart
    {
        public required string NormalizedPath { get; init; }
        public required string Unit { get; init; }
        public required double MmPerUnit { get; init; }
        public required Dictionary<string, ThreeMfObject> Objects { get; init; }
        public required List<(string TargetModelPath, string ObjectId, Mat4x3 Transform)> BuildItems { get; init; }
    }

    internal static double Resolve3MfUnitMmPerUnit(string? unitAttr)
    {
        if (string.IsNullOrWhiteSpace(unitAttr))
            return 1.0; // 3MF Core Spec default unit is millimeter

        return unitAttr.Trim().ToLowerInvariant() switch
        {
            "micron" => 0.001,
            "millimeter" or "millimeters" or "mm" => 1.0,
            "centimeter" or "centimeters" or "cm" => 10.0,
            "inch" or "inches" or "in" => 25.4,
            "foot" or "feet" or "ft" => 304.8,
            "meter" or "meters" or "m" => 1000.0,
            _ => throw new InvalidDataException($"Unsupported 3MF model unit '{unitAttr}'.")
        };
    }

    private static string NormalizeZipPath(string path) =>
        path.Trim().TrimStart('/').Replace('\\', '/');

    /// <summary>
    /// Converts a .3mf archive (including Production Extension p:path external sub-models) into a binary STL
    /// whose vertex coordinates are scaled into <paramref name="targetStlMmPerUnit"/> so Solid Edge imports at exact 1:1 mm.
    /// </summary>
    public static ConversionResult ConvertToBinaryStl(string threeMfPath, string outputStlPath, double targetStlMmPerUnit)
    {
        if (!double.IsFinite(targetStlMmPerUnit) || targetStlMmPerUnit <= 0)
            throw new ArgumentOutOfRangeException(nameof(targetStlMmPerUnit), "Target STL mm-per-unit must be finite and positive.");

        using var archive = ZipFile.OpenRead(threeMfPath);
        ZipArchiveEntry rootEntry = FindModelEntry(archive)
            ?? throw new InvalidDataException($"3MF archive '{threeMfPath}' does not contain a 3D model entry (expected 3D/3dmodel.model).");

        var partCache = new Dictionary<string, ParsedModelPart>(StringComparer.OrdinalIgnoreCase);
        string rootPath = NormalizeZipPath(rootEntry.FullName);
        ParsedModelPart rootPart = LoadModelPart(archive, rootPath, partCache, fallbackUnit: "millimeter");

        var buildItems = new List<(string TargetModelPath, string ObjectId, Mat4x3 Transform)>(rootPart.BuildItems);
        if (buildItems.Count == 0)
        {
            foreach (var kvp in rootPart.Objects)
            {
                if (kvp.Value.Triangles is { Count: > 0 })
                    buildItems.Add((rootPath, kvp.Key, Mat4x3.Identity));
            }
        }

        var flatTriangles = new List<(Vec3 A, Vec3 B, Vec3 C)>();
        foreach (var (targetPath, objId, xform) in buildItems)
        {
            var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            CollectTriangles(archive, partCache, targetPath, objId, xform, rootPart.Unit, targetStlMmPerUnit, flatTriangles, visited);
        }

        if (flatTriangles.Count == 0)
            throw new InvalidDataException($"3MF archive '{threeMfPath}' contained 0 triangles.");

        WriteBinaryStl(outputStlPath, flatTriangles, $"Converted from 3MF ({rootPart.Unit}) by solidedge-mcp");
        return new ConversionResult(outputStlPath, rootPart.Unit, rootPart.MmPerUnit, flatTriangles.Count, buildItems.Count);
    }

    private static ParsedModelPart LoadModelPart(
        ZipArchive archive,
        string normalizedPath,
        Dictionary<string, ParsedModelPart> cache,
        string fallbackUnit)
    {
        if (cache.TryGetValue(normalizedPath, out var existing))
            return existing;

        ZipArchiveEntry entry = archive.Entries.FirstOrDefault(e =>
            NormalizeZipPath(e.FullName).Equals(normalizedPath, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidDataException($"3MF Production Extension references missing model part '{normalizedPath}'.");

        XDocument xdoc;
        using (var stream = entry.Open())
            xdoc = XDocument.Load(stream);

        XElement root = xdoc.Root
            ?? throw new InvalidDataException($"3MF model XML '{normalizedPath}' has no root element.");

        string unit = (string?)root.Attribute("unit") ?? fallbackUnit;
        double mmPerUnit = Resolve3MfUnitMmPerUnit(unit);

        var objects = new Dictionary<string, ThreeMfObject>(StringComparer.Ordinal);
        foreach (XElement objEl in root.Descendants().Where(e => e.Name.LocalName == "object"))
        {
            string? id = (string?)objEl.Attribute("id");
            if (string.IsNullOrWhiteSpace(id)) continue;

            XElement? meshEl = objEl.Elements().FirstOrDefault(e => e.Name.LocalName == "mesh");
            List<Vec3>? verts = null;
            List<(int, int, int)>? tris = null;
            if (meshEl is not null)
            {
                verts = new List<Vec3>();
                XElement? vertsEl = meshEl.Elements().FirstOrDefault(e => e.Name.LocalName == "vertices");
                if (vertsEl is not null)
                {
                    foreach (XElement vEl in vertsEl.Elements().Where(e => e.Name.LocalName == "vertex"))
                    {
                        // Normalize all vertex coordinates into millimeters using the declaring part's unit.
                        double x = ParseRequiredDouble(vEl, "x") * mmPerUnit;
                        double y = ParseRequiredDouble(vEl, "y") * mmPerUnit;
                        double z = ParseRequiredDouble(vEl, "z") * mmPerUnit;
                        verts.Add(new Vec3(x, y, z));
                    }
                }

                tris = new List<(int, int, int)>();
                XElement? trisEl = meshEl.Elements().FirstOrDefault(e => e.Name.LocalName == "triangles");
                if (trisEl is not null)
                {
                    foreach (XElement tEl in trisEl.Elements().Where(e => e.Name.LocalName == "triangle"))
                    {
                        int v1 = ParseRequiredInt(tEl, "v1");
                        int v2 = ParseRequiredInt(tEl, "v2");
                        int v3 = ParseRequiredInt(tEl, "v3");
                        if (v1 < 0 || v1 >= verts.Count || v2 < 0 || v2 >= verts.Count || v3 < 0 || v3 >= verts.Count)
                            throw new InvalidDataException($"3MF object '{id}' in '{normalizedPath}' triangle references out-of-range vertex index ({v1}, {v2}, {v3}) with {verts.Count} vertices.");
                        tris.Add((v1, v2, v3));
                    }
                }
            }

            List<(string, string, Mat4x3)>? comps = null;
            XElement? compsEl = objEl.Elements().FirstOrDefault(e => e.Name.LocalName == "components");
            if (compsEl is not null)
            {
                comps = new List<(string, string, Mat4x3)>();
                foreach (XElement cEl in compsEl.Elements().Where(e => e.Name.LocalName == "component"))
                {
                    string? cid = (string?)cEl.Attribute("objectid");
                    if (string.IsNullOrWhiteSpace(cid)) continue;
                    string? extPath = GetProductionPathAttribute(cEl);
                    string targetPath = string.IsNullOrWhiteSpace(extPath) ? normalizedPath : NormalizeZipPath(extPath);
                    comps.Add((targetPath, cid, Mat4x3.Parse((string?)cEl.Attribute("transform"), mmPerUnit)));
                }
            }

            objects[id] = new ThreeMfObject
            {
                Id = id,
                Vertices = verts,
                Triangles = tris,
                Components = comps
            };
        }

        var buildItems = new List<(string, string, Mat4x3)>();
        XElement? buildEl = root.Elements().FirstOrDefault(e => e.Name.LocalName == "build");
        if (buildEl is not null)
        {
            foreach (XElement itemEl in buildEl.Elements().Where(e => e.Name.LocalName == "item"))
            {
                string? oid = (string?)itemEl.Attribute("objectid");
                if (string.IsNullOrWhiteSpace(oid)) continue;
                string? extPath = GetProductionPathAttribute(itemEl);
                string targetPath = string.IsNullOrWhiteSpace(extPath) ? normalizedPath : NormalizeZipPath(extPath);
                buildItems.Add((targetPath, oid, Mat4x3.Parse((string?)itemEl.Attribute("transform"), mmPerUnit)));
            }
        }

        var parsed = new ParsedModelPart
        {
            NormalizedPath = normalizedPath,
            Unit = unit,
            MmPerUnit = mmPerUnit,
            Objects = objects,
            BuildItems = buildItems
        };
        cache[normalizedPath] = parsed;
        return parsed;
    }

    private static string? GetProductionPathAttribute(XElement el) =>
        el.Attributes().FirstOrDefault(a => a.Name.LocalName.Equals("path", StringComparison.OrdinalIgnoreCase))?.Value;

    private static void CollectTriangles(
        ZipArchive archive,
        Dictionary<string, ParsedModelPart> partCache,
        string modelPath,
        string objectId,
        Mat4x3 transform,
        string rootUnit,
        double targetStlMmPerUnit,
        List<(Vec3 A, Vec3 B, Vec3 C)> output,
        HashSet<string> recursionStack)
    {
        ParsedModelPart part = LoadModelPart(archive, modelPath, partCache, fallbackUnit: rootUnit);
        if (!part.Objects.TryGetValue(objectId, out var obj))
            throw new InvalidDataException($"3MF references unknown objectid '{objectId}' in '{modelPath}'.");

        string visitKey = $"{modelPath}#{objectId}";
        if (!recursionStack.Add(visitKey))
            throw new InvalidDataException($"Circular 3MF component reference detected for '{visitKey}'.");

        try
        {
            if (obj.Vertices is not null && obj.Triangles is not null)
            {
                // Vertices and transforms are already normalized to millimeters at parse time;
                // convert final mm coordinates into Solid Edge's target STL unit.
                double coordScale = 1.0 / targetStlMmPerUnit;
                bool flipWinding = transform.Determinant3x3() < 0;
                foreach (var (i1, i2, i3) in obj.Triangles)
                {
                    Vec3 p1 = Scale(transform.Transform(obj.Vertices[i1]), coordScale);
                    Vec3 p2 = Scale(transform.Transform(obj.Vertices[i2]), coordScale);
                    Vec3 p3 = Scale(transform.Transform(obj.Vertices[i3]), coordScale);
                    output.Add(flipWinding ? (p1, p3, p2) : (p1, p2, p3));
                }
            }

            if (obj.Components is not null)
            {
                foreach (var (childModelPath, childId, childXform) in obj.Components)
                {
                    Mat4x3 combined = Mat4x3.Multiply(childXform, transform);
                    CollectTriangles(archive, partCache, childModelPath, childId, combined, rootUnit, targetStlMmPerUnit, output, recursionStack);
                }
            }
        }
        finally
        {
            recursionStack.Remove(visitKey);
        }
    }

    private static Vec3 Scale(Vec3 v, double s) => new(v.X * s, v.Y * s, v.Z * s);

    private static ZipArchiveEntry? FindModelEntry(ZipArchive archive)
    {
        ZipArchiveEntry? relsEntry = archive.Entries.FirstOrDefault(e =>
            NormalizeZipPath(e.FullName).Equals("_rels/.rels", StringComparison.OrdinalIgnoreCase));
        if (relsEntry is not null)
        {
            try
            {
                using var s = relsEntry.Open();
                var relDoc = XDocument.Load(s);
                foreach (XElement rel in relDoc.Descendants().Where(e => e.Name.LocalName == "Relationship"))
                {
                    string? type = (string?)rel.Attribute("Type");
                    string? target = (string?)rel.Attribute("Target");
                    if (!string.IsNullOrWhiteSpace(type) &&
                        type.EndsWith("/3dmodel", StringComparison.OrdinalIgnoreCase) &&
                        !string.IsNullOrWhiteSpace(target))
                    {
                        string normalized = NormalizeZipPath(target);
                        var found = archive.Entries.FirstOrDefault(e =>
                            NormalizeZipPath(e.FullName).Equals(normalized, StringComparison.OrdinalIgnoreCase));
                        if (found is not null)
                            return found;
                    }
                }
            }
            catch
            {
                // Fall back to standard path lookup below
            }
        }

        return archive.Entries.FirstOrDefault(e =>
            NormalizeZipPath(e.FullName).EndsWith(".model", StringComparison.OrdinalIgnoreCase));
    }

    private static void WriteBinaryStl(string path, List<(Vec3 A, Vec3 B, Vec3 C)> triangles, string headerText)
    {
        using var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        using var bw = new BinaryWriter(fs, Encoding.ASCII);

        byte[] header = new byte[80];
        byte[] ascii = Encoding.ASCII.GetBytes(headerText);
        Array.Copy(ascii, header, Math.Min(ascii.Length, 80));
        bw.Write(header);
        bw.Write((uint)triangles.Count);

        foreach (var (a, b, c) in triangles)
        {
            double ux = b.X - a.X, uy = b.Y - a.Y, uz = b.Z - a.Z;
            double vx = c.X - a.X, vy = c.Y - a.Y, vz = c.Z - a.Z;
            double nx = uy * vz - uz * vy;
            double ny = uz * vx - ux * vz;
            double nz = ux * vy - uy * vx;
            double len = Math.Sqrt(nx * nx + ny * ny + nz * nz);
            if (len > 1e-12)
            {
                nx /= len;
                ny /= len;
                nz /= len;
            }
            else
            {
                nx = ny = nz = 0.0;
            }

            bw.Write((float)nx); bw.Write((float)ny); bw.Write((float)nz);
            bw.Write((float)a.X); bw.Write((float)a.Y); bw.Write((float)a.Z);
            bw.Write((float)b.X); bw.Write((float)b.Y); bw.Write((float)b.Z);
            bw.Write((float)c.X); bw.Write((float)c.Y); bw.Write((float)c.Z);
            bw.Write((ushort)0);
        }
    }

    private static double ParseRequiredDouble(XElement el, string attr)
    {
        string? raw = (string?)el.Attribute(attr);
        if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double val) || !double.IsFinite(val))
            throw new InvalidDataException($"Invalid or missing 3MF numeric attribute '{attr}' on <{el.Name.LocalName}>.");
        return val;
    }

    private static int ParseRequiredInt(XElement el, string attr)
    {
        string? raw = (string?)el.Attribute(attr);
        if (!int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int val))
            throw new InvalidDataException($"Invalid or missing 3MF integer attribute '{attr}' on <{el.Name.LocalName}>.");
        return val;
    }
}
