using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;
using CadMcp.SolidEdge.Resolution;
using Microsoft.Extensions.Logging;

namespace CadMcp.SolidEdge.Interop;

internal sealed record FacetMeshBody(
    string Name,
    IReadOnlyList<(double X, double Y, double Z)> VerticesMm,
    IReadOnlyList<(int V0, int V1, int V2)> Triangles);

internal sealed record MeshExportSummary(
    int BodyCount,
    int VertexCount,
    int TriangleCount,
    double EffectiveChordToleranceMm);

/// <summary>
/// Extracts Parasolid-native watertight triangular facets directly via <c>Body.GetFacetData</c>
/// and writes standards-compliant millimeter <c>.3mf</c>, binary <c>.stl</c>, and <c>.obj</c> files.
/// Bypasses Solid Edge 2026's read-only Program Files translator INIs (1.25 mm / 30° / Inch STL).
/// </summary>
internal static class FacetMeshExporter
{
    public const double DefaultChordToleranceMm = 0.01;
    public const double DefaultAngleToleranceDeg = 5.0;
    public const double MinChordToleranceMm = 0.001;
    public const double MaxChordToleranceMm = 10.0;
    public const double MaxAngleToleranceDeg = 90.0;
    private const int MaxAssemblyRecursionDepth = 16;

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    internal static void ValidateToleranceParameters(double? chordToleranceMm, double? angleToleranceDeg)
    {
        if (chordToleranceMm.HasValue)
        {
            double c = chordToleranceMm.Value;
            if (!double.IsFinite(c) || c <= 0.0 || c > MaxChordToleranceMm)
                throw new ArgumentOutOfRangeException(
                    nameof(chordToleranceMm),
                    $"chordToleranceMm must be a finite value in (0, {MaxChordToleranceMm}]. Got {c}.");
        }

        if (angleToleranceDeg.HasValue)
        {
            double a = angleToleranceDeg.Value;
            if (!double.IsFinite(a) || a <= 0.0 || a > MaxAngleToleranceDeg)
                throw new ArgumentOutOfRangeException(
                    nameof(angleToleranceDeg),
                    $"angleToleranceDeg must be a finite value in (0, {MaxAngleToleranceDeg}]. Got {a}.");
        }
    }

    internal static double ComputeEffectiveChordToleranceMm(
        double chordToleranceMm,
        double angleToleranceDeg,
        double? minCurvedRadiusMm)
    {
        ValidateToleranceParameters(chordToleranceMm, angleToleranceDeg);

        double refRadiusMm = Math.Clamp(minCurvedRadiusMm ?? 5.0, 2.0, 25.0);
        double halfRad = angleToleranceDeg * Math.PI / 360.0;
        double angleImpliedChordMm = refRadiusMm * (1.0 - Math.Cos(halfRad));
        return Math.Clamp(Math.Min(chordToleranceMm, angleImpliedChordMm), MinChordToleranceMm, MaxChordToleranceMm);
    }

    internal static FacetMeshBody BuildWeldedBody(
        string name,
        double[] pointsMeters,
        int facetCount,
        double[]? transformMatrix16Meters = null)
    {
        if (facetCount <= 0)
            throw new InvalidOperationException($"Facet data for '{name}' returned {facetCount} facets (expected > 0).");
        long requiredLen = (long)facetCount * 9L;
        if (pointsMeters is null || pointsMeters.Length < requiredLen)
            throw new InvalidOperationException(
                $"Facet data point array for '{name}' is truncated (length={pointsMeters?.Length ?? 0}, expected >= {requiredLen}).");

        bool useTransform = false;
        bool flipWinding = false;
        double m00 = 1, m01 = 0, m02 = 0;
        double m10 = 0, m11 = 1, m12 = 0;
        double m20 = 0, m21 = 0, m22 = 1;
        double m30 = 0, m31 = 0, m32 = 0;

        if (transformMatrix16Meters is not null)
        {
            if (transformMatrix16Meters.Length != 16)
                throw new ArgumentException($"Transform matrix must have 16 elements (got {transformMatrix16Meters.Length}).", nameof(transformMatrix16Meters));
            for (int i = 0; i < 16; i++)
            {
                if (!double.IsFinite(transformMatrix16Meters[i]))
                    throw new ArgumentException($"Transform matrix contains non-finite value at index {i}.", nameof(transformMatrix16Meters));
            }

            m00 = transformMatrix16Meters[0]; m01 = transformMatrix16Meters[1]; m02 = transformMatrix16Meters[2];
            m10 = transformMatrix16Meters[4]; m11 = transformMatrix16Meters[5]; m12 = transformMatrix16Meters[6];
            m20 = transformMatrix16Meters[8]; m21 = transformMatrix16Meters[9]; m22 = transformMatrix16Meters[10];
            m30 = transformMatrix16Meters[12]; m31 = transformMatrix16Meters[13]; m32 = transformMatrix16Meters[14];
            useTransform = true;

            double det = m00 * (m11 * m22 - m12 * m21)
                       - m01 * (m10 * m22 - m12 * m20)
                       + m02 * (m10 * m21 - m11 * m20);
            if (Math.Abs(det) < 1e-12)
                throw new InvalidOperationException($"Transform matrix for '{name}' is singular (det={det}).");
            flipWinding = det < 0.0;
        }

        var vertexMap = new Dictionary<(long X, long Y, long Z), int>(facetCount);
        var vertices = new List<(double X, double Y, double Z)>(Math.Max(facetCount / 2, 8));
        var triangles = new List<(int V0, int V1, int V2)>(facetCount);

        int GetOrAddVertex(double pxM, double pyM, double pzM)
        {
            double wxM, wyM, wzM;
            if (useTransform)
            {
                wxM = pxM * m00 + pyM * m10 + pzM * m20 + m30;
                wyM = pxM * m01 + pyM * m11 + pzM * m21 + m31;
                wzM = pxM * m02 + pyM * m12 + pzM * m22 + m32;
            }
            else
            {
                wxM = pxM;
                wyM = pyM;
                wzM = pzM;
            }

            double xMm = wxM * 1000.0;
            double yMm = wyM * 1000.0;
            double zMm = wzM * 1000.0;
            if (!double.IsFinite(xMm) || !double.IsFinite(yMm) || !double.IsFinite(zMm))
                throw new InvalidOperationException($"Facet vertex for '{name}' contains non-finite coordinates.");
            if (Math.Abs(xMm) > 9e13 || Math.Abs(yMm) > 9e13 || Math.Abs(zMm) > 9e13)
                throw new InvalidOperationException($"Facet vertex for '{name}' exceeds welding coordinate range.");

            var key = ((long)Math.Round(xMm * 1e5), (long)Math.Round(yMm * 1e5), (long)Math.Round(zMm * 1e5));
            if (vertexMap.TryGetValue(key, out int existing))
                return existing;

            int idx = vertices.Count;
            vertices.Add((xMm, yMm, zMm));
            vertexMap.Add(key, idx);
            return idx;
        }

        for (int i = 0; i < facetCount; i++)
        {
            int b = i * 9;
            int i0 = GetOrAddVertex(pointsMeters[b], pointsMeters[b + 1], pointsMeters[b + 2]);
            int i1 = GetOrAddVertex(pointsMeters[b + 3], pointsMeters[b + 4], pointsMeters[b + 5]);
            int i2 = GetOrAddVertex(pointsMeters[b + 6], pointsMeters[b + 7], pointsMeters[b + 8]);

            if (i0 == i1 || i1 == i2 || i2 == i0)
                continue;

            triangles.Add(flipWinding ? (i0, i2, i1) : (i0, i1, i2));
        }

        if (triangles.Count == 0)
            throw new InvalidOperationException($"Body '{name}' produced 0 non-degenerate triangles after vertex welding.");

        string safeName = string.IsNullOrWhiteSpace(name) ? "Body" : name.Trim();
        return new FacetMeshBody(safeName, vertices, triangles);
    }

    internal static MeshExportSummary WriteThreeMf(
        string outputPath,
        IReadOnlyList<FacetMeshBody> bodies,
        double effectiveChordMm)
    {
        if (bodies is null || bodies.Count == 0)
            throw new InvalidOperationException("Cannot write 3MF with zero bodies.");

        string full = Path.GetFullPath(outputPath);
        string dir = Path.GetDirectoryName(full)!;
        Directory.CreateDirectory(dir);
        string tempPath = Path.Combine(dir, $"{Path.GetFileNameWithoutExtension(full)}._se_export_{Guid.NewGuid():N}.3mf");

        int totalVerts = 0;
        int totalTris = 0;
        foreach (var b in bodies)
        {
            totalVerts += b.VerticesMm.Count;
            totalTris += b.Triangles.Count;
        }
        if (totalTris == 0)
            throw new InvalidOperationException("Cannot write 3MF with zero triangles.");

        try
        {
            using (var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Create, leaveOpen: false))
            {
                WriteZipEntryUtf8(zip, "[Content_Types].xml",
                    """
                    <?xml version="1.0" encoding="UTF-8"?>
                    <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
                      <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
                      <Default Extension="model" ContentType="application/vnd.ms-package.3dmanufacturing-3dmodel+xml"/>
                    </Types>
                    """);

                WriteZipEntryUtf8(zip, "_rels/.rels",
                    """
                    <?xml version="1.0" encoding="UTF-8"?>
                    <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                      <Relationship Target="/3D/3dmodel.model" Id="rel0" Type="http://schemas.microsoft.com/3dmanufacturing/2013/01/3dmodel"/>
                    </Relationships>
                    """);

                var modelEntry = zip.CreateEntry("3D/3dmodel.model", CompressionLevel.Optimal);
                using var modelStream = modelEntry.Open();
                var xmlSettings = new XmlWriterSettings
                {
                    Encoding = Utf8NoBom,
                    Indent = false,
                    CloseOutput = false
                };
                using (var xw = XmlWriter.Create(modelStream, xmlSettings))
                {
                    const string ns = "http://schemas.microsoft.com/3dmanufacturing/core/2015/02";
                    xw.WriteStartDocument();
                    xw.WriteStartElement("model", ns);
                    xw.WriteAttributeString("unit", "millimeter");
                    xw.WriteAttributeString("xml", "lang", null, "en-US");

                    xw.WriteStartElement("metadata", ns);
                    xw.WriteAttributeString("name", "Application");
                    xw.WriteString("solidedge-mcp");
                    xw.WriteEndElement();

                    xw.WriteStartElement("resources", ns);
                    for (int bi = 0; bi < bodies.Count; bi++)
                    {
                        var body = bodies[bi];
                        string objectId = (bi + 1).ToString(CultureInfo.InvariantCulture);

                        xw.WriteStartElement("object", ns);
                        xw.WriteAttributeString("id", objectId);
                        xw.WriteAttributeString("name", body.Name);
                        xw.WriteAttributeString("type", "model");

                        xw.WriteStartElement("mesh", ns);
                        xw.WriteStartElement("vertices", ns);
                        foreach (var v in body.VerticesMm)
                        {
                            xw.WriteStartElement("vertex", ns);
                            xw.WriteAttributeString("x", v.X.ToString("G10", CultureInfo.InvariantCulture));
                            xw.WriteAttributeString("y", v.Y.ToString("G10", CultureInfo.InvariantCulture));
                            xw.WriteAttributeString("z", v.Z.ToString("G10", CultureInfo.InvariantCulture));
                            xw.WriteEndElement();
                        }
                        xw.WriteEndElement(); // vertices

                        xw.WriteStartElement("triangles", ns);
                        foreach (var t in body.Triangles)
                        {
                            xw.WriteStartElement("triangle", ns);
                            xw.WriteAttributeString("v1", t.V0.ToString(CultureInfo.InvariantCulture));
                            xw.WriteAttributeString("v2", t.V1.ToString(CultureInfo.InvariantCulture));
                            xw.WriteAttributeString("v3", t.V2.ToString(CultureInfo.InvariantCulture));
                            xw.WriteEndElement();
                        }
                        xw.WriteEndElement(); // triangles
                        xw.WriteEndElement(); // mesh
                        xw.WriteEndElement(); // object
                    }
                    xw.WriteEndElement(); // resources

                    xw.WriteStartElement("build", ns);
                    for (int bi = 0; bi < bodies.Count; bi++)
                    {
                        xw.WriteStartElement("item", ns);
                        xw.WriteAttributeString("objectid", (bi + 1).ToString(CultureInfo.InvariantCulture));
                        xw.WriteEndElement();
                    }
                    xw.WriteEndElement(); // build
                    xw.WriteEndElement(); // model
                    xw.WriteEndDocument();
                }
            }

            if (new FileInfo(tempPath).Length == 0)
                throw new InvalidOperationException($"Generated 3MF file '{tempPath}' is empty (0 bytes).");

            File.Move(tempPath, full, overwrite: true);
            return new MeshExportSummary(bodies.Count, totalVerts, totalTris, effectiveChordMm);
        }
        finally
        {
            TryDeleteTemp(tempPath);
        }
    }

    internal static MeshExportSummary WriteBinaryStl(
        string outputPath,
        IReadOnlyList<FacetMeshBody> bodies,
        double effectiveChordMm)
    {
        if (bodies is null || bodies.Count == 0)
            throw new InvalidOperationException("Cannot write STL with zero bodies.");

        long totalTrisLong = 0;
        int totalVerts = 0;
        foreach (var b in bodies)
        {
            totalVerts += b.VerticesMm.Count;
            totalTrisLong += b.Triangles.Count;
        }
        if (totalTrisLong <= 0)
            throw new InvalidOperationException("Cannot write STL with zero triangles.");
        if (totalTrisLong > int.MaxValue)
            throw new InvalidOperationException($"STL triangle count {totalTrisLong} exceeds supported limit ({int.MaxValue}).");

        uint totalTris = (uint)totalTrisLong;
        string full = Path.GetFullPath(outputPath);
        string dir = Path.GetDirectoryName(full)!;
        Directory.CreateDirectory(dir);
        string tempPath = Path.Combine(dir, $"{Path.GetFileNameWithoutExtension(full)}._se_export_{Guid.NewGuid():N}.stl");

        try
        {
            using (var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var bw = new BinaryWriter(fs, Encoding.ASCII, leaveOpen: false))
            {
                byte[] header = new byte[80];
                string headerText = $"solidedge-mcp binary STL (mm) chord={effectiveChordMm.ToString("G4", CultureInfo.InvariantCulture)}mm";
                byte[] textBytes = Encoding.ASCII.GetBytes(headerText);
                Array.Copy(textBytes, header, Math.Min(textBytes.Length, header.Length));
                bw.Write(header);
                bw.Write(totalTris);

                foreach (var body in bodies)
                {
                    var verts = body.VerticesMm;
                    foreach (var (i0, i1, i2) in body.Triangles)
                    {
                        var v0 = verts[i0];
                        var v1 = verts[i1];
                        var v2 = verts[i2];

                        double ux = v1.X - v0.X, uy = v1.Y - v0.Y, uz = v1.Z - v0.Z;
                        double wx = v2.X - v0.X, wy = v2.Y - v0.Y, wz = v2.Z - v0.Z;
                        double nx = uy * wz - uz * wy;
                        double ny = uz * wx - ux * wz;
                        double nz = ux * wy - uy * wx;
                        double len = Math.Sqrt(nx * nx + ny * ny + nz * nz);
                        if (len > 1e-18)
                        {
                            nx /= len;
                            ny /= len;
                            nz /= len;
                        }
                        else
                        {
                            nx = 0; ny = 0; nz = 0;
                        }

                        bw.Write((float)nx); bw.Write((float)ny); bw.Write((float)nz);
                        bw.Write((float)v0.X); bw.Write((float)v0.Y); bw.Write((float)v0.Z);
                        bw.Write((float)v1.X); bw.Write((float)v1.Y); bw.Write((float)v1.Z);
                        bw.Write((float)v2.X); bw.Write((float)v2.Y); bw.Write((float)v2.Z);
                        bw.Write((ushort)0);
                    }
                }
            }

            long expectedSize = 84L + totalTrisLong * 50L;
            long actualSize = new FileInfo(tempPath).Length;
            if (actualSize != expectedSize)
                throw new InvalidOperationException($"Binary STL size mismatch (actual={actualSize}, expected={expectedSize}).");

            File.Move(tempPath, full, overwrite: true);
            return new MeshExportSummary(bodies.Count, totalVerts, (int)totalTris, effectiveChordMm);
        }
        finally
        {
            TryDeleteTemp(tempPath);
        }
    }

    internal static MeshExportSummary WriteObj(
        string outputPath,
        IReadOnlyList<FacetMeshBody> bodies,
        double effectiveChordMm)
    {
        if (bodies is null || bodies.Count == 0)
            throw new InvalidOperationException("Cannot write OBJ with zero bodies.");

        int totalVerts = 0;
        int totalTris = 0;
        foreach (var b in bodies)
        {
            totalVerts += b.VerticesMm.Count;
            totalTris += b.Triangles.Count;
        }
        if (totalTris == 0)
            throw new InvalidOperationException("Cannot write OBJ with zero triangles.");

        string full = Path.GetFullPath(outputPath);
        string dir = Path.GetDirectoryName(full)!;
        Directory.CreateDirectory(dir);
        string tempPath = Path.Combine(dir, $"{Path.GetFileNameWithoutExtension(full)}._se_export_{Guid.NewGuid():N}.obj");

        try
        {
            using (var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var sw = new StreamWriter(fs, Utf8NoBom, leaveOpen: false))
            {
                sw.WriteLine("# Exported by solidedge-mcp (units: mm)");
                sw.WriteLine($"# Effective chord tolerance: {effectiveChordMm.ToString("G6", CultureInfo.InvariantCulture)} mm");

                int vertexOffset = 1;
                foreach (var body in bodies)
                {
                    string objName = SanitizeObjName(body.Name);
                    sw.WriteLine($"o {objName}");
                    foreach (var v in body.VerticesMm)
                    {
                        sw.Write("v ");
                        sw.Write(v.X.ToString("G10", CultureInfo.InvariantCulture));
                        sw.Write(' ');
                        sw.Write(v.Y.ToString("G10", CultureInfo.InvariantCulture));
                        sw.Write(' ');
                        sw.WriteLine(v.Z.ToString("G10", CultureInfo.InvariantCulture));
                    }
                    foreach (var (i0, i1, i2) in body.Triangles)
                    {
                        sw.Write("f ");
                        sw.Write(vertexOffset + i0);
                        sw.Write(' ');
                        sw.Write(vertexOffset + i1);
                        sw.Write(' ');
                        sw.WriteLine(vertexOffset + i2);
                    }
                    vertexOffset += body.VerticesMm.Count;
                }
            }

            if (new FileInfo(tempPath).Length == 0)
                throw new InvalidOperationException($"Generated OBJ file '{tempPath}' is empty (0 bytes).");

            File.Move(tempPath, full, overwrite: true);
            return new MeshExportSummary(bodies.Count, totalVerts, totalTris, effectiveChordMm);
        }
        finally
        {
            TryDeleteTemp(tempPath);
        }
    }

    internal static double? TryFindMinCurvedRadiusMm(object bodyObj, ILogger logger)
    {
        double? minRadiusMm = null;
        try
        {
            dynamic body = bodyObj;
            dynamic faces = body.Faces(SeConstants.IgQueryAll);
            int count = (int)faces.Count;
            for (int i = 1; i <= count; i++)
            {
                try
                {
                    dynamic face = faces.Item(i);
                    object? geomObj = null;
                    try { geomObj = (object?)face.Geometry; }
                    catch (Exception ex) { logger.LogDebug(ex, "Could not read Face[{Index}].Geometry.", i); continue; }
                    if (geomObj is null) continue;

                    double? rM = TryReadCurvedRadiusMeters(geomObj, logger);
                    if (rM.HasValue && double.IsFinite(rM.Value) && rM.Value > 1e-6)
                    {
                        double rMm = rM.Value * 1000.0;
                        if (!minRadiusMm.HasValue || rMm < minRadiusMm.Value)
                            minRadiusMm = rMm;
                    }
                }
                catch (Exception ex)
                {
                    logger.LogDebug(ex, "Skipping Face[{Index}] while scanning curved radii.", i);
                }
            }
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Could not scan faces for curved radii; falling back to default reference radius.");
        }

        return minRadiusMm;
    }

    private static double? TryReadCurvedRadiusMeters(object geomObj, ILogger logger)
    {
        dynamic geom = geomObj;
        // Cylinder / Sphere expose Radius directly in meters.
        try
        {
            double r = Convert.ToDouble(geom.Radius);
            if (double.IsFinite(r) && r > 0) return r;
        }
        catch (Exception ex) { logger.LogTrace(ex, "Geometry object has no Radius property."); }

        // Torus exposes MinorRadius in meters.
        try
        {
            double r = Convert.ToDouble(geom.MinorRadius);
            if (double.IsFinite(r) && r > 0) return r;
        }
        catch (Exception ex) { logger.LogTrace(ex, "Geometry object has no MinorRadius property."); }

        return null;
    }

    private static (double[] PointsMeters, int FacetCount) ReadRawFacetData(
        object bodyObj,
        string bodyName,
        double effectiveChordMm,
        ILogger logger)
    {
        double tolM = SeConstants.MmToM(effectiveChordMm);
        object?[] args =
        [
            tolM,
            0,
            Array.CreateInstance(typeof(double), 0),
            Type.Missing,
            Type.Missing,
            Type.Missing,
            Type.Missing,
            false
        ];
        ComInterop.InvokeByRef(bodyObj, "GetFacetData", [1, 2, 3, 4, 5, 6], logger, args);

        int facetCount = Convert.ToInt32(args[1]);
        if (facetCount <= 0)
            throw new InvalidOperationException($"Solid Edge Body.GetFacetData returned {facetCount} facets for '{bodyName}'.");
        long requiredLen = (long)facetCount * 9L;
        if (args[2] is not double[] pts || pts.Length < requiredLen)
            throw new InvalidOperationException($"Solid Edge Body.GetFacetData returned missing or truncated vertex data for '{bodyName}'.");

        return (pts, facetCount);
    }

    internal static FacetMeshBody ExtractBodyFacets(
        object bodyObj,
        string bodyName,
        double effectiveChordMm,
        double[]? transformMatrix16Meters,
        ILogger logger)
    {
        var (pts, facetCount) = ReadRawFacetData(bodyObj, bodyName, effectiveChordMm, logger);
        return BuildWeldedBody(bodyName, pts, facetCount, transformMatrix16Meters);
    }

    internal static (FacetMeshBody Body, double EffectiveChordMm) ExtractSingleModelFacets(
        object modelObj,
        string bodyName,
        double chordToleranceMm,
        double angleToleranceDeg,
        ILogger logger)
    {
        ValidateToleranceParameters(chordToleranceMm, angleToleranceDeg);
        dynamic model = modelObj;
        object bodyObj = (object)model.Body;
        double? minRadiusMm = TryFindMinCurvedRadiusMm(bodyObj, logger);
        double effectiveChordMm = ComputeEffectiveChordToleranceMm(chordToleranceMm, angleToleranceDeg, minRadiusMm);
        var mesh = ExtractBodyFacets(bodyObj, bodyName, effectiveChordMm, transformMatrix16Meters: null, logger);
        return (mesh, effectiveChordMm);
    }

    private sealed record MeshBodySource(
        object Body,
        string Name,
        double[]? Transform16,
        object? OverrideOwnerOcc = null);

    internal static (IReadOnlyList<FacetMeshBody> Bodies, double MinEffectiveChordMm, double MaxEffectiveChordMm) ExtractDocumentFacets(
        object docObj,
        double chordToleranceMm,
        double angleToleranceDeg,
        ILogger logger)
    {
        ValidateToleranceParameters(chordToleranceMm, angleToleranceDeg);

        dynamic doc = docObj;
        int docType = Convert.ToInt32(doc.Type);
        var sources = new List<MeshBodySource>();

        if (docType is SeConstants.IgAssemblyDocument or SeConstants.IgSyncAssemblyDocument)
        {
            CollectAssemblyBodies((object)doc.Occurrences, parentPath: null, depth: 0, isSubOccurrenceLevel: false, parentVisible: true, sources, logger);
            CollectDocAssemblyBodies((object)doc, namePrefix: null, transform16: null, sources, logger);
        }
        else if (docType is SeConstants.IgPartDocument or SeConstants.IgSyncPartDocument or SeConstants.IgSheetMetalDocument or SeConstants.IgSyncSheetMetalDocument)
        {
            CollectDocumentModelBodies((object)doc, namePrefix: null, transform16: null, sources, logger);
        }
        else
        {
            throw new InvalidOperationException(
                $"Mesh export via GetFacetData is only supported for Part, Sheet Metal, and Assembly documents (got document type {docType}).");
        }

        if (sources.Count == 0)
            throw new InvalidOperationException("Active document contains no visible solid bodies to export.");

        double minEffectiveChordMm = double.PositiveInfinity;
        double maxEffectiveChordMm = double.NegativeInfinity;
        var meshes = new List<FacetMeshBody>(sources.Count);
        foreach (var src in sources)
        {
            // Compute chord tolerance per body so one small fastener does not force ultra-fine tessellation across large parts.
            double? minRadiusMm = TryFindMinCurvedRadiusMm(src.Body, logger);
            double bodyChordMm = ComputeEffectiveChordToleranceMm(chordToleranceMm, angleToleranceDeg, minRadiusMm);
            if (bodyChordMm < minEffectiveChordMm) minEffectiveChordMm = bodyChordMm;
            if (bodyChordMm > maxEffectiveChordMm) maxEffectiveChordMm = bodyChordMm;

            if (src.OverrideOwnerOcc is not null && src.Transform16 is not null)
            {
                var (pts, facetCount) = ReadRawFacetData(src.Body, src.Name, bodyChordMm, logger);
                double[]? chosenTransform = ResolveOverrideBodyTransformFromFacets(src.OverrideOwnerOcc, pts, facetCount, src.Transform16, src.Name, logger);
                meshes.Add(BuildWeldedBody(src.Name, pts, facetCount, chosenTransform));
            }
            else
            {
                meshes.Add(ExtractBodyFacets(src.Body, src.Name, bodyChordMm, src.Transform16, logger));
            }
        }

        return (meshes, minEffectiveChordMm, maxEffectiveChordMm);
    }

    private static void CollectDocumentModelBodies(
        object docObj,
        string? namePrefix,
        double[]? transform16,
        List<MeshBodySource> sources,
        ILogger logger)
    {
        dynamic doc = docObj;
        int count;
        try { count = (int)doc.Models.Count; }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Could not read Models.Count while collecting mesh bodies.");
            return;
        }

        for (int i = 1; i <= count; i++)
        {
            try
            {
                dynamic model = doc.Models.Item(i);
                object? bodyObj = null;
                try { bodyObj = (object?)model.Body; }
                catch (Exception ex)
                {
                    logger.LogDebug(ex, "Could not read Model[{Index}].Body; skipping.", i);
                    continue;
                }
                if (bodyObj is null) continue;

                try
                {
                    double vol = Convert.ToDouble(((dynamic)bodyObj).Volume);
                    if (!double.IsFinite(vol) || vol <= 0.0) continue;
                }
                catch (Exception ex)
                {
                    logger.LogDebug(ex, "Could not read Model[{Index}].Body.Volume; attempting facet extraction anyway.", i);
                }

                string rawName = "";
                try { rawName = ComInterop.SanitizeBstr((object?)model.BodyName); }
                catch (Exception ex) { logger.LogTrace(ex, "Could not read Model[{Index}].BodyName.", i); }
                if (string.IsNullOrWhiteSpace(rawName))
                    rawName = ComInterop.TryGetName((object)model, $"Body_{i}");

                string finalName = string.IsNullOrEmpty(namePrefix) ? rawName : (count == 1 ? namePrefix : $"{namePrefix}_{rawName}");
                sources.Add(new MeshBodySource(bodyObj, finalName, transform16));
            }
            catch (Exception ex)
            {
                logger.LogDebug(ex, "Skipping Model[{Index}] during mesh body collection.", i);
            }
        }
    }

    private static void CollectAssemblyBodies(
        object occsObj,
        string? parentPath,
        int depth,
        bool isSubOccurrenceLevel,
        bool parentVisible,
        List<MeshBodySource> sources,
        ILogger logger)
    {
        if (depth > MaxAssemblyRecursionDepth)
            return;

        dynamic occs = occsObj;
        int count;
        try { count = (int)occs.Count; }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Could not read Occurrences.Count at depth {Depth}.", depth);
            return;
        }

        for (int i = 1; i <= count; i++)
        {
            dynamic occ;
            try { occ = occs.Item(i); }
            catch (Exception ex)
            {
                logger.LogDebug(ex, "Could not access Occurrence[{Index}] at depth {Depth}.", i, depth);
                continue;
            }

            bool suppressed = false;
            try
            {
                suppressed = isSubOccurrenceLevel
                    ? (bool)occ.ThisAsOccurrence.Suppressed
                    : (bool)occ.Suppressed;
            }
            catch (Exception ex)
            {
                logger.LogDebug(ex, "Could not read Suppressed on Occurrence[{Index}] at depth {Depth}.", i, depth);
            }
            if (suppressed) continue;

            bool localVisible = true;
            try { localVisible = (bool)occ.Visible; }
            catch (Exception ex) { logger.LogDebug(ex, "Could not read Occurrence[{Index}].Visible at depth {Depth}.", i, depth); }
            bool effectiveVisible = parentVisible && localVisible;
            if (!effectiveVisible) continue;

            string occName = ComInterop.TryGetName((object)occ, $"Occurrence_{i}");
            string occPath = string.IsNullOrEmpty(parentPath) ? occName : $"{parentPath}_{occName}";

            bool isSub = false;
            try { isSub = (bool)occ.Subassembly; }
            catch (Exception ex) { logger.LogDebug(ex, "Could not read Subassembly flag on '{Path}'.", occPath); }

            double[]? occMatrix = TryReadMatrix16((object)occ, occPath, logger);

            if (isSub && depth < MaxAssemblyRecursionDepth)
            {
                dynamic? subOccs;
                try
                {
                    subOccs = occ.SubOccurrences;
                }
                catch (Exception ex)
                {
                    throw new InvalidOperationException($"Failed to traverse SubOccurrences of subassembly '{occPath}'.", ex);
                }

                // Also collect any assembly-level bodies owned by the subassembly itself using its world transform.
                try
                {
                    object? subDoc = isSubOccurrenceLevel ? (object?)occ.SubOccurrenceDocument : (object?)occ.OccurrenceDocument;
                    if (subDoc is not null)
                    {
                        if (occMatrix is null)
                            logger.LogDebug("Subassembly '{Path}' has no readable matrix; skipping nested AssemblyBodies transform.", occPath);
                        else
                            CollectDocAssemblyBodies(subDoc, occPath, occMatrix, sources, logger);
                    }
                }
                catch (Exception ex)
                {
                    logger.LogDebug(ex, "Could not inspect subassembly document '{Path}' for nested AssemblyBodies.", occPath);
                }

                if (subOccs is not null && (int)subOccs.Count > 0)
                {
                    CollectAssemblyBodies((object)subOccs, occPath, depth + 1, true, effectiveVisible, sources, logger);
                    continue;
                }
                continue;
            }

            bool hasOverride = false;
            try { hasOverride = (bool)occ.HasBodyOverride; }
            catch (Exception ex) { logger.LogDebug(ex, "Could not read HasBodyOverride on '{Path}'.", occPath); }

            if (hasOverride)
            {
                object? overrideBody;
                try
                {
                    overrideBody = (object?)occ.Body;
                }
                catch (Exception ex)
                {
                    throw new InvalidOperationException(
                        $"Occurrence '{occPath}' reports HasBodyOverride=true (assembly-level feature modification), but its override Body could not be read.", ex);
                }
                if (overrideBody is null)
                {
                    throw new InvalidOperationException(
                        $"Occurrence '{occPath}' reports HasBodyOverride=true (assembly-level feature modification), but its override Body was null.");
                }

                sources.Add(new MeshBodySource(overrideBody, occPath, occMatrix, OverrideOwnerOcc: (object)occ));
                continue;
            }

            if (occMatrix is null)
            {
                throw new InvalidOperationException(
                    $"Could not read 4x4 transform matrix for occurrence '{occPath}'.");
            }

            object? occDoc;
            try
            {
                occDoc = isSubOccurrenceLevel ? (object?)occ.SubOccurrenceDocument : (object?)occ.OccurrenceDocument;
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException($"Could not read document for occurrence '{occPath}'.", ex);
            }

            if (occDoc is not null)
            {
                CollectDocumentModelBodies(occDoc, occPath, occMatrix, sources, logger);
            }
        }
    }

    private static bool IsIdentityMatrix16(double[] m)
    {
        double[] id = [1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1];
        for (int i = 0; i < 16; i++)
        {
            if (Math.Abs(m[i] - id[i]) > 1e-9)
                return false;
        }
        return true;
    }

    /// <summary>
    /// Deterministically checks whether an occurrence's override <c>Body</c> facets are already
    /// in assembly world coordinates or in part-local coordinates by comparing the exact tight AABB
    /// of raw facet vertices vs <c>occMatrix</c>-transformed facet vertices (zero rotation inflation)
    /// against <c>occ.GetRangeBox</c>.
    /// </summary>
    private static double[]? ResolveOverrideBodyTransformFromFacets(
        object occObj,
        double[] ptsMeters,
        int facetCount,
        double[] occMatrix,
        string occPath,
        ILogger logger)
    {
        if (IsIdentityMatrix16(occMatrix))
            return null;

        double[]? occMin = new double[3];
        double[]? occMax = new double[3];
        try
        {
            object[] occRangeArgs = [occMin, occMax];
            ComInterop.InvokeByRef(occObj, "GetRangeBox", [0, 1], logger, occRangeArgs);
            occMin = occRangeArgs[0] as double[];
            occMax = occRangeArgs[1] as double[];
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException(
                $"Could not disambiguate override Body coordinate frame for '{occPath}': GetRangeBox failed.", ex);
        }

        if (occMin is not { Length: >= 3 } || occMax is not { Length: >= 3 } ||
            !double.IsFinite(occMin[0]) || !double.IsFinite(occMin[1]) || !double.IsFinite(occMin[2]) ||
            !double.IsFinite(occMax[0]) || !double.IsFinite(occMax[1]) || !double.IsFinite(occMax[2]) ||
            (occMin[0] == 0.0 && occMin[1] == 0.0 && occMin[2] == 0.0 &&
             occMax[0] == 0.0 && occMax[1] == 0.0 && occMax[2] == 0.0))
        {
            throw new InvalidOperationException(
                $"Could not disambiguate override Body coordinate frame for '{occPath}': GetRangeBox returned empty or invalid bounds.");
        }

        double rMinX = double.PositiveInfinity, rMinY = double.PositiveInfinity, rMinZ = double.PositiveInfinity;
        double rMaxX = double.NegativeInfinity, rMaxY = double.NegativeInfinity, rMaxZ = double.NegativeInfinity;
        double tMinX = double.PositiveInfinity, tMinY = double.PositiveInfinity, tMinZ = double.PositiveInfinity;
        double tMaxX = double.NegativeInfinity, tMaxY = double.NegativeInfinity, tMaxZ = double.NegativeInfinity;

        int totalCoords = facetCount * 9;
        for (int i = 0; i < totalCoords; i += 3)
        {
            double px = ptsMeters[i];
            double py = ptsMeters[i + 1];
            double pz = ptsMeters[i + 2];
            if (px < rMinX) rMinX = px; if (px > rMaxX) rMaxX = px;
            if (py < rMinY) rMinY = py; if (py > rMaxY) rMaxY = py;
            if (pz < rMinZ) rMinZ = pz; if (pz > rMaxZ) rMaxZ = pz;

            double wx = px * occMatrix[0] + py * occMatrix[4] + pz * occMatrix[8] + occMatrix[12];
            double wy = px * occMatrix[1] + py * occMatrix[5] + pz * occMatrix[9] + occMatrix[13];
            double wz = px * occMatrix[2] + py * occMatrix[6] + pz * occMatrix[10] + occMatrix[14];
            if (wx < tMinX) tMinX = wx; if (wx > tMaxX) tMaxX = wx;
            if (wy < tMinY) tMinY = wy; if (wy > tMaxY) tMaxY = wy;
            if (wz < tMinZ) tMinZ = wz; if (wz > tMaxZ) tMaxZ = wz;
        }

        double rawErr =
            Math.Abs(rMinX - occMin[0]) + Math.Abs(rMinY - occMin[1]) + Math.Abs(rMinZ - occMin[2]) +
            Math.Abs(rMaxX - occMax[0]) + Math.Abs(rMaxY - occMax[1]) + Math.Abs(rMaxZ - occMax[2]);
        double xformErr =
            Math.Abs(tMinX - occMin[0]) + Math.Abs(tMinY - occMin[1]) + Math.Abs(tMinZ - occMin[2]) +
            Math.Abs(tMaxX - occMax[0]) + Math.Abs(tMaxY - occMax[1]) + Math.Abs(tMaxZ - occMax[2]);

        return rawErr <= xformErr ? null : occMatrix;
    }

    private static void CollectDocAssemblyBodies(
        object docObj,
        string? namePrefix,
        double[]? transform16,
        List<MeshBodySource> sources,
        ILogger logger)
    {
        try
        {
            dynamic asmBodies = ((dynamic)docObj).AssemblyBodies;
            int count = (int)asmBodies.Count;
            for (int i = 1; i <= count; i++)
            {
                try
                {
                    dynamic ab = asmBodies.Item(i);
                    bool visible = true;
                    try { visible = (bool)ab.Visible; }
                    catch (Exception ex) { logger.LogTrace(ex, "Could not read AssemblyBody[{Index}].Visible.", i); }
                    if (!visible) continue;

                    object? bodyObj = (object?)ab.Body;
                    if (bodyObj is null) continue;
                    string rawName = ComInterop.TryGetName((object)ab, $"AssemblyBody_{i}");
                    string finalName = string.IsNullOrEmpty(namePrefix) ? rawName : $"{namePrefix}_{rawName}";
                    sources.Add(new MeshBodySource(bodyObj, finalName, transform16));
                }
                catch (Exception ex)
                {
                    logger.LogDebug(ex, "Skipping AssemblyBody[{Index}] during mesh collection.", i);
                }
            }
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "AssemblyBodies collection unavailable on assembly document.");
        }
    }

    private static double[]? TryReadMatrix16(object occObj, string occPath, ILogger logger)
    {
        try
        {
            Array matArr = Array.CreateInstance(typeof(double), 16);
            object[] args = [matArr];
            ComInterop.InvokeByRef(occObj, "GetMatrix", [0], logger, args);
            if (args[0] is Array res && res.Length >= 16)
            {
                var mat = new double[16];
                for (int i = 0; i < 16; i++)
                {
                    mat[i] = Convert.ToDouble(res.GetValue(i));
                    if (!double.IsFinite(mat[i]))
                        return null;
                }
                return mat;
            }
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "GetMatrix failed for '{Path}'.", occPath);
        }
        return null;
    }

    private static void WriteZipEntryUtf8(ZipArchive zip, string entryName, string content)
    {
        var entry = zip.CreateEntry(entryName, CompressionLevel.Optimal);
        using var stream = entry.Open();
        using var sw = new StreamWriter(stream, Utf8NoBom, leaveOpen: false);
        sw.Write(content);
    }

    private static string SanitizeObjName(string name)
    {
        var sb = new StringBuilder(name.Length);
        foreach (char c in name)
            sb.Append(char.IsWhiteSpace(c) ? '_' : c);
        return sb.Length == 0 ? "Body" : sb.ToString();
    }

    private static void TryDeleteTemp(string path)
    {
        if (File.Exists(path))
        {
            try { File.Delete(path); } catch { }
        }
    }
}
