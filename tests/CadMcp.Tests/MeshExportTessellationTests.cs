using System.Globalization;
using System.IO.Compression;
using System.Xml.Linq;
using CadMcp.Core.Models;
using CadMcp.SolidEdge;
using CadMcp.SolidEdge.Interop;
using Xunit;

namespace CadMcp.Tests;

[Collection("SolidEdgeLive")]
public sealed class MeshExportTessellationTests
{
    private static bool IsLiveEnabled =>
        string.Equals(Environment.GetEnvironmentVariable("SOLIDEDGE_LIVE_TESTS"), "1", StringComparison.Ordinal);

    // =========================================================================
    // Headless Unit Tests (always run)
    // =========================================================================

    [Theory]
    [InlineData(0.01, 5.0, 2.05, 0.00195)]   // angle-limited small bore: 2.05*(1-cos(2.5 deg)) ≈ 0.00195 mm
    [InlineData(0.01, 5.0, 10.0, 0.00952)]   // 10*(1-cos(2.5 deg)) ≈ 0.00952 mm < 0.01 mm
    [InlineData(0.01, 5.0, 25.0, 0.01)]      // chord-limited large cylinder
    [InlineData(0.01, 30.0, 10.0, 0.01)]     // chord wins over coarse 30 deg angle
    [InlineData(0.50, 30.0, 10.0, 0.34074)]  // angle wins over coarse 0.50 mm chord
    [InlineData(0.01, 5.0, null, 0.00476)]   // fallback refRadius=5 mm -> 5*(1-cos(2.5 deg)) ≈ 0.00476 mm
    [InlineData(0.0001, 1.0, 2.0, 0.001)]    // clamped to MinChordToleranceMm = 0.001 mm
    public void ComputeEffectiveChordToleranceMm_ReturnsExpectedTolerance(
        double chordMm, double angleDeg, double? minRadiusMm, double expectedMm)
    {
        double actual = FacetMeshExporter.ComputeEffectiveChordToleranceMm(chordMm, angleDeg, minRadiusMm);
        Assert.InRange(actual, expectedMm - 0.0002, expectedMm + 0.0002);
    }

    [Theory]
    [InlineData(0.0, 5.0)]
    [InlineData(-0.01, 5.0)]
    [InlineData(10.01, 5.0)]
    [InlineData(double.NaN, 5.0)]
    [InlineData(double.PositiveInfinity, 5.0)]
    [InlineData(0.01, 0.0)]
    [InlineData(0.01, -5.0)]
    [InlineData(0.01, 90.01)]
    [InlineData(0.01, double.NaN)]
    [InlineData(double.NegativeInfinity, 5.0)]
    [InlineData(0.01, double.NegativeInfinity)]
    public void ValidateToleranceParameters_RejectsInvalidValues(double chordMm, double angleDeg)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            FacetMeshExporter.ValidateToleranceParameters(chordMm, angleDeg));
    }

    [Fact]
    public void BuildWeldedBody_WeldsVertices_RemovesDegenerates_AndFlipsWindingOnMirror()
    {
        // One valid right triangle in XY (m) + one degenerate triangle with repeated vertex
        double[] pts =
        [
            0.0, 0.0, 0.0,   0.01, 0.0, 0.0,   0.0, 0.01, 0.0,
            0.0, 0.0, 0.0,   0.0, 0.0, 0.0,    0.01, 0.0, 0.0
        ];

        // Identity with +30 mm X translation
        double[] translate =
        [
            1, 0, 0, 0,
            0, 1, 0, 0,
            0, 0, 1, 0,
            0.03, 0, 0, 1
        ];
        var translated = FacetMeshExporter.BuildWeldedBody("TransBody", pts, 2, translate);
        Assert.Equal(3, translated.VerticesMm.Count);
        Assert.Single(translated.Triangles);
        Assert.Equal((0, 1, 2), translated.Triangles[0]);
        Assert.Equal(30.0, translated.VerticesMm[0].X, 5);
        Assert.Equal(40.0, translated.VerticesMm[1].X, 5);

        // Mirror across YZ plane (det = -1) must flip triangle winding (i1 <-> i2)
        double[] mirror =
        [
            -1, 0, 0, 0,
            0, 1, 0, 0,
            0, 0, 1, 0,
            0, 0, 0, 1
        ];
        var mirrored = FacetMeshExporter.BuildWeldedBody("MirrorBody", pts, 2, mirror);
        Assert.Equal(3, mirrored.VerticesMm.Count);
        Assert.Single(mirrored.Triangles);
        Assert.Equal((0, 2, 1), mirrored.Triangles[0]);
        Assert.Equal(-10.0, mirrored.VerticesMm[1].X, 5);

        // Singular matrix (det = 0) and truncated point array must throw
        double[] singular = new double[16];
        Assert.Throws<InvalidOperationException>(() => FacetMeshExporter.BuildWeldedBody("Singular", pts, 1, singular));
        Assert.Throws<InvalidOperationException>(() => FacetMeshExporter.BuildWeldedBody("Truncated", pts[..6], 1));
    }

    [Fact]
    public void WriteThreeMf_Stl_Obj_ProduceValidFilesAndRoundTripThrough3mfConverter()
    {
        string tmp = Path.Combine(Path.GetTempPath(), $"se_mesh_unit_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmp);
        try
        {
            // Unit 10 mm cube
            var verts = new List<(double X, double Y, double Z)>
            {
                (0, 0, 0), (10, 0, 0), (10, 10, 0), (0, 10, 0),
                (0, 0, 10), (10, 0, 10), (10, 10, 10), (0, 10, 10)
            };
            var tris = new List<(int, int, int)>
            {
                (0, 2, 1), (0, 3, 2), // bottom (-Z)
                (4, 5, 6), (4, 6, 7), // top (+Z)
                (0, 1, 5), (0, 5, 4), // front (-Y)
                (2, 3, 7), (2, 7, 6), // back (+Y)
                (0, 4, 7), (0, 7, 3), // left (-X)
                (1, 2, 6), (1, 6, 5)  // right (+X)
            };
            var body1 = new FacetMeshBody("Cube & A", verts, tris);
            var body2 = new FacetMeshBody("Cube B", verts.Select(v => (v.X + 20.0, v.Y, v.Z)).ToList(), tris);

            string p3mf = Path.Combine(tmp, "out.3mf");
            var s3mf = FacetMeshExporter.WriteThreeMf(p3mf, [body1, body2], 0.01);
            Assert.Equal(2, s3mf.BodyCount);
            Assert.Equal(16, s3mf.VertexCount);
            Assert.Equal(24, s3mf.TriangleCount);

            // Round-trip via ThreeMfToStlConverter to guarantee 3MF spec compliance and verify XML-escaped object name
            using (var zip = ZipFile.OpenRead(p3mf))
            using (var s = zip.GetEntry("3D/3dmodel.model")!.Open())
            {
                var xdoc = XDocument.Load(s);
                XNamespace ns = "http://schemas.microsoft.com/3dmanufacturing/core/2015/02";
                string firstName = xdoc.Descendants(ns + "object").First().Attribute("name")!.Value;
                Assert.Equal("Cube & A", firstName);
            }
            string rtStl = Path.Combine(tmp, "rt.stl");
            var conv = ThreeMfToStlConverter.ConvertToBinaryStl(p3mf, rtStl, targetStlMmPerUnit: 1.0);
            Assert.Equal(2, conv.ObjectCount);
            Assert.Equal(24, conv.TriangleCount);
            Assert.Equal("millimeter", conv.SourceUnit);

            // Verify binary STL writer format & exact byte size
            string pStl = Path.Combine(tmp, "out.stl");
            FacetMeshExporter.WriteBinaryStl(pStl, [body1, body2], 0.01);
            byte[] stlBytes = File.ReadAllBytes(pStl);
            Assert.Equal(84 + 24 * 50, stlBytes.Length);
            Assert.False(System.Text.Encoding.ASCII.GetString(stlBytes, 0, 6) == "solid ");
            Assert.Equal(24u, BitConverter.ToUInt32(stlBytes, 80));

            // Verify OBJ writer global 1-based vertex offsets across multiple bodies
            string pObj = Path.Combine(tmp, "out.obj");
            FacetMeshExporter.WriteObj(pObj, [body1, body2], 0.01);
            string[] objLines = File.ReadAllLines(pObj);
            Assert.Equal(2, objLines.Count(l => l.StartsWith("o ", StringComparison.Ordinal)));
            Assert.Equal(16, objLines.Count(l => l.StartsWith("v ", StringComparison.Ordinal)));
            Assert.Equal(24, objLines.Count(l => l.StartsWith("f ", StringComparison.Ordinal)));
            // Every second-body face vertex index must lie strictly in [9, 16]
            var objFaceLines = objLines.Where(l => l.StartsWith("f ", StringComparison.Ordinal)).ToList();
            foreach (string fLine in objFaceLines.Skip(12))
            {
                foreach (string tok in fLine.Split(' ').Skip(1))
                {
                    int idx = int.Parse(tok, CultureInfo.InvariantCulture);
                    Assert.InRange(idx, 9, 16);
                }
            }
        }
        finally
        {
            LiveTestCleanup.DeleteDirectoryBestEffort(tmp);
        }
    }

    [Theory]
    [InlineData("Obj", ".obj")]
    [InlineData(".obj", ".obj")]
    [InlineData("OBJ", ".obj")]
    [InlineData("ThreeMf", ".3mf")]
    [InlineData("Stl", ".stl")]
    public void ResolveSplitBodyExportExtension_AcceptsObjAndMeshFormats(string format, string expectedExt)
    {
        Assert.Equal(expectedExt, SolidEdgeBackend.ResolveSplitBodyExportExtension(format));
    }

    // =========================================================================
    // Live Solid Edge 2026 Tests (SOLIDEDGE_LIVE_TESTS=1)
    // =========================================================================

    [Fact]
    public async Task Live_ExportThreeMf_Stl_Obj_CalliasCylinderBore_FineWatertightMillimeters()
    {
        if (!IsLiveEnabled) return;
        string tmp = Path.Combine(Path.GetTempPath(), $"se_i98_cyl_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmp);
        await using var backend = LiveTestBackendFactory.Create();

        try
        {
            await backend.ConnectAsync(launchIfNotRunning: true, visible: true);
            await backend.CreateNewPartAsync();
            await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(
                DiameterMm: 20.0,
                HeightMm: 6.0,
                Plane: PlaneReference.TopXY,
                CenterXMm: 0,
                CenterYMm: 0));
            await backend.CreateHoleAsync(new HoleRequest(
                CenterXMm: 0,
                CenterYMm: 0,
                DiameterMm: 4.1,
                DepthMm: 6.0,
                Plane: PlaneReference.TopXY,
                ThroughAll: true));

            double exactVolMm3 = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;

            string f3mf = Path.Combine(tmp, "cyl_fine.3mf");
            string fStl = Path.Combine(tmp, "cyl_fine.stl");
            string fObj = Path.Combine(tmp, "cyl_fine.obj");
            string f3mfCoarse = Path.Combine(tmp, "cyl_coarse.3mf");

            var r3mf = await backend.ExportAsync(f3mf, CadExportFormat.ThreeMf);
            var rStl = await backend.ExportAsync(fStl, CadExportFormat.Stl);
            var rObj = await backend.ExportAsync(fObj, CadExportFormat.Obj);
            var rCoarse = await backend.ExportAsync(f3mfCoarse, CadExportFormat.ThreeMf, chordToleranceMm: 0.25, angleToleranceDeg: 30.0);

            Assert.True(r3mf.FileSizeBytes > 0);
            Assert.True(rStl.FileSizeBytes > 0);
            Assert.True(rObj.FileSizeBytes > 0);
            Assert.True(rCoarse.FileSizeBytes > 0);
            Assert.Contains("Body.GetFacetData", r3mf.Notes);
            Assert.Contains("effectiveChordTolMm=", r3mf.Notes);
            Assert.Contains("Body.GetFacetData", rStl.Notes);

            var fineStats = InspectThreeMf(f3mf, outerRadiusMm: 10.0, innerRadiusMm: 2.05);
            Assert.Equal("millimeter", fineStats.Unit);
            Assert.Equal(0, fineStats.OpenEdges);
            Assert.Equal(0, fineStats.NonManifoldEdges);
            Assert.True(fineStats.SignedVolumeMm3 > 0, $"Expected positive outward-wound signed volume, got {fineStats.SignedVolumeMm3:F2} mm³.");
            Assert.True(fineStats.OuterRingSides >= 64, $"Expected >= 64 outer sides on Ø20 cylinder, got {fineStats.OuterRingSides}.");
            Assert.True(fineStats.InnerRingSides >= 48, $"Expected >= 48 inner sides on Ø4.1 bore, got {fineStats.InnerRingSides}.");
            Assert.True(fineStats.InscribedBoreDiameterMm >= 4.085, $"Expected inscribed bore ID >= 4.085 mm, got {fineStats.InscribedBoreDiameterMm:F4} mm.");
            double volErrPct = Math.Abs(fineStats.SignedVolumeMm3 - exactVolMm3) / exactVolMm3 * 100.0;
            Assert.True(volErrPct <= 0.15, $"Expected mesh volume within 0.15% of B-Rep ({exactVolMm3:F2} mm³), got {fineStats.SignedVolumeMm3:F2} mm³ ({volErrPct:F3}%).");

            var coarseStats = InspectThreeMf(f3mfCoarse, outerRadiusMm: 10.0, innerRadiusMm: 2.05);
            Assert.True(coarseStats.TriangleCount < fineStats.TriangleCount,
                $"Expected coarse override ({coarseStats.TriangleCount} tris) < fine default ({fineStats.TriangleCount} tris).");

            // Binary STL must be in millimeters (X in [-10, 10] mm, Z in [0, 6] mm — NOT inch!)
            byte[] stlBytes = File.ReadAllBytes(fStl);
            uint stlTris = BitConverter.ToUInt32(stlBytes, 80);
            Assert.Equal(84L + stlTris * 50L, stlBytes.Length);
            Assert.Equal((uint)fineStats.TriangleCount, stlTris);
            float maxX = 0f, minZStl = float.PositiveInfinity, maxZStl = float.NegativeInfinity;
            for (int i = 0; i < stlTris; i++)
            {
                int off = 84 + i * 50 + 12;
                for (int k = 0; k < 3; k++)
                {
                    float x = BitConverter.ToSingle(stlBytes, off + k * 12);
                    float z = BitConverter.ToSingle(stlBytes, off + k * 12 + 8);
                    if (Math.Abs(x) > maxX) maxX = Math.Abs(x);
                    if (z < minZStl) minZStl = z;
                    if (z > maxZStl) maxZStl = z;
                }
            }
            Assert.InRange(maxX, 9.95f, 10.05f);
            Assert.InRange(minZStl, -0.05f, 0.05f);
            Assert.InRange(maxZStl, 5.95f, 6.05f);

            // OBJ must be in millimeters with matching triangle count and Z extent [0, 6] mm
            string[] objLines = File.ReadAllLines(fObj);
            int objTris = objLines.Count(l => l.StartsWith("f ", StringComparison.Ordinal));
            Assert.Equal(fineStats.TriangleCount, objTris);
            var objVerts = objLines.Where(l => l.StartsWith("v ", StringComparison.Ordinal)).Select(l => l.Split(' ')).ToList();
            double objMaxX = objVerts.Select(p => Math.Abs(double.Parse(p[1], CultureInfo.InvariantCulture))).Max();
            double objMinZ = objVerts.Select(p => double.Parse(p[3], CultureInfo.InvariantCulture)).Min();
            double objMaxZ = objVerts.Select(p => double.Parse(p[3], CultureInfo.InvariantCulture)).Max();
            Assert.InRange(objMaxX, 9.95, 10.05);
            Assert.InRange(objMinZ, -0.05, 0.05);
            Assert.InRange(objMaxZ, 5.95, 6.05);
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
            LiveTestCleanup.DeleteDirectoryBestEffort(tmp);
        }
    }

    [Fact]
    public async Task Live_SplitBody_ExportThreeMfAndStl_FineTessellation()
    {
        if (!IsLiveEnabled) return;
        string tmp = Path.Combine(Path.GetTempPath(), $"se_i98_split_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmp);
        await using var backend = LiveTestBackendFactory.Create();

        try
        {
            await backend.ConnectAsync(launchIfNotRunning: true, visible: true);
            await backend.CreateNewPartAsync();
            await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(
                DiameterMm: 20.0,
                HeightMm: 20.0,
                Plane: PlaneReference.TopXY));
            double fullVolMm3 = Math.PI * 10.0 * 10.0 * 20.0;

            var res = await backend.SplitBodyAsync(
                bodyNameOrIndex: "1",
                splitPlane: PlaneReference.TopXY,
                planeOffsetMm: 10.0,
                exportDirectory: tmp,
                exportPrefix: "Half",
                exportFormat: "ThreeMf");
            Assert.True(res.Success);

            string p1 = Path.Combine(tmp, "Half_part1.3mf");
            string p2 = Path.Combine(tmp, "Half_part2.3mf");
            Assert.True(File.Exists(p1));
            Assert.True(File.Exists(p2));

            var s1 = InspectThreeMf(p1, outerRadiusMm: 10.0, innerRadiusMm: null);
            var s2 = InspectThreeMf(p2, outerRadiusMm: 10.0, innerRadiusMm: null);
            Assert.Equal(0, s1.OpenEdges);
            Assert.Equal(0, s2.OpenEdges);
            Assert.True(s1.SignedVolumeMm3 > 0);
            Assert.True(s2.SignedVolumeMm3 > 0);
            Assert.True(s1.OuterRingSides >= 64, $"Expected >= 64 outer sides on split half 1, got {s1.OuterRingSides}.");
            Assert.True(s2.OuterRingSides >= 64, $"Expected >= 64 outer sides on split half 2, got {s2.OuterRingSides}.");
            double sumVol = s1.SignedVolumeMm3 + s2.SignedVolumeMm3;
            double errPct = Math.Abs(sumVol - fullVolMm3) / fullVolMm3 * 100.0;
            Assert.True(errPct <= 0.20, $"Expected split halves volume sum ({sumVol:F2}) within 0.20% of full ({fullVolMm3:F2}).");

            // Also verify STL split export path in millimeters on a fresh Ø20×20 cylinder
            await backend.CloseDocumentAsync(saveChanges: false, forceDiscard: true);
            await backend.CreateNewPartAsync();
            await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(
                DiameterMm: 20.0,
                HeightMm: 20.0,
                Plane: PlaneReference.TopXY));
            var stlRes = await backend.SplitBodyAsync(
                bodyNameOrIndex: "1",
                splitPlane: PlaneReference.TopXY,
                planeOffsetMm: 10.0,
                exportDirectory: tmp,
                exportPrefix: "HalfStl",
                exportFormat: "Stl");
            Assert.True(stlRes.Success);
            foreach (string sp in new[] { Path.Combine(tmp, "HalfStl_part1.stl"), Path.Combine(tmp, "HalfStl_part2.stl") })
            {
                Assert.True(File.Exists(sp));
                byte[] bytes = File.ReadAllBytes(sp);
                uint tris = BitConverter.ToUInt32(bytes, 80);
                Assert.Equal(84L + tris * 50L, bytes.Length);
                Assert.True(tris >= 200, $"Expected fine STL tessellation (>= 200 tris), got {tris} for '{sp}'.");
                float maxX = 0f;
                for (int i = 0; i < tris; i++)
                {
                    int off = 84 + i * 50 + 12;
                    for (int k = 0; k < 3; k++)
                    {
                        float x = BitConverter.ToSingle(bytes, off + k * 12);
                        if (Math.Abs(x) > maxX) maxX = Math.Abs(x);
                    }
                }
                Assert.InRange(maxX, 9.95f, 10.05f);
            }
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
            LiveTestCleanup.DeleteDirectoryBestEffort(tmp);
        }
    }

    [Fact]
    public async Task Live_Assembly_ExportThreeMf_MultiOccurrenceAndAssemblyCutout()
    {
        if (!IsLiveEnabled) return;
        string tmp = Path.Combine(Path.GetTempPath(), $"se_i98_asm_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmp);
        await using var backend = LiveTestBackendFactory.Create();

        try
        {
            await backend.ConnectAsync(launchIfNotRunning: true, visible: true);
            string cylPath = Path.Combine(tmp, "cyl.par");
            await backend.CreateNewPartAsync();
            await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(
                DiameterMm: 16.0,
                HeightMm: 10.0,
                Plane: PlaneReference.TopXY));
            await backend.SaveDocumentAsync(cylPath);
            await backend.CloseDocumentAsync(false);

            await backend.CreateNewAssemblyAsync();
            var occ1 = await backend.AddAssemblyOccurrenceAsync(cylPath, xMm: 0, yMm: 0, zMm: 0);
            var occ2 = await backend.AddAssemblyOccurrenceAsync(cylPath, xMm: 30, yMm: 0, zMm: 0);
            // Rotate occ2 by 90° around Y so its axis lies along +X (spanning X ∈ [30, 40] mm)
            await backend.SetOccurrenceTransformAsync(occ2.Name, xMm: 30, yMm: 0, zMm: 0, rotXDeg: 0, rotYDeg: 90, rotZDeg: 0);

            // Apply an assembly-level cutout to occ1 to exercise HasBodyOverride path!
            var cutRes = await backend.AddAssemblyExtrudedCutoutAsync(new AssemblyExtrudedCutoutRequest(
                Plane: StandardPlane.TopXY,
                Shape: AssemblyProfileShape.Circle,
                DiameterMm: 6.0,
                ExtentType: AssemblyCutoutExtentType.ThroughAll,
                ScopeOccurrences: [occ1.Name]));
            Assert.True(cutRes.Success);

            double expectedVolMm3 = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;

            string f3mf = Path.Combine(tmp, "asm.3mf");
            var exp = await backend.ExportAsync(f3mf, CadExportFormat.ThreeMf);
            Assert.True(exp.FileSizeBytes > 0);

            var stats = InspectThreeMf(f3mf, outerRadiusMm: null, innerRadiusMm: null);
            Assert.Equal("millimeter", stats.Unit);
            Assert.Equal(2, stats.ObjectCount);
            Assert.Equal(0, stats.OpenEdges);
            Assert.Equal(0, stats.NonManifoldEdges);
            Assert.True(stats.SignedVolumeMm3 > 0, $"Expected positive outward-wound signed volume, got {stats.SignedVolumeMm3:F2} mm³.");
            Assert.InRange(stats.MinX, -8.05, -7.95);
            Assert.InRange(stats.MaxX, 39.95, 40.05);
            double volErrPct = Math.Abs(stats.SignedVolumeMm3 - expectedVolMm3) / expectedVolMm3 * 100.0;
            Assert.True(volErrPct <= 0.25, $"Expected assembly 3MF volume ({stats.SignedVolumeMm3:F2}) within 0.25% of B-Rep ({expectedVolMm3:F2}), err={volErrPct:F3}%.");
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
            LiveTestCleanup.DeleteDirectoryBestEffort(tmp);
        }
    }

    private sealed record ThreeMfStats(
        string Unit,
        int ObjectCount,
        int VertexCount,
        int TriangleCount,
        int OpenEdges,
        int NonManifoldEdges,
        int OuterRingSides,
        int InnerRingSides,
        double InscribedBoreDiameterMm,
        double SignedVolumeMm3,
        double MinX,
        double MaxX);

    private static ThreeMfStats InspectThreeMf(string path, double? outerRadiusMm, double? innerRadiusMm)
    {
        using var zip = ZipFile.OpenRead(path);
        var modelEntry = zip.GetEntry("3D/3dmodel.model")!;
        XDocument xdoc;
        using (var s = modelEntry.Open())
            xdoc = XDocument.Load(s);

        XNamespace ns = "http://schemas.microsoft.com/3dmanufacturing/core/2015/02";
        var modelEl = xdoc.Root!;
        string unit = modelEl.Attribute("unit")?.Value ?? "";
        var objects = modelEl.Descendants(ns + "object").ToList();

        int totalVerts = 0;
        int totalTris = 0;
        int openEdges = 0;
        int nonManifoldEdges = 0;
        double signedVol6 = 0;
        double minX = double.PositiveInfinity;
        double maxX = double.NegativeInfinity;
        double minZ = double.PositiveInfinity;
        var allVerts = new List<(double X, double Y, double Z)>();

        foreach (var obj in objects)
        {
            var verts = obj.Descendants(ns + "vertex")
                .Select(v => (
                    X: double.Parse(v.Attribute("x")!.Value, CultureInfo.InvariantCulture),
                    Y: double.Parse(v.Attribute("y")!.Value, CultureInfo.InvariantCulture),
                    Z: double.Parse(v.Attribute("z")!.Value, CultureInfo.InvariantCulture)))
                .ToList();
            var tris = obj.Descendants(ns + "triangle")
                .Select(t => (
                    V0: int.Parse(t.Attribute("v1")!.Value, CultureInfo.InvariantCulture),
                    V1: int.Parse(t.Attribute("v2")!.Value, CultureInfo.InvariantCulture),
                    V2: int.Parse(t.Attribute("v3")!.Value, CultureInfo.InvariantCulture)))
                .ToList();

            totalVerts += verts.Count;
            totalTris += tris.Count;
            foreach (var v in verts)
            {
                if (v.X < minX) minX = v.X;
                if (v.X > maxX) maxX = v.X;
                if (v.Z < minZ) minZ = v.Z;
                allVerts.Add(v);
            }

            var halfEdges = new Dictionary<(int, int), int>();
            foreach (var (v0, v1, v2) in tris)
            {
                var p0 = verts[v0];
                var p1 = verts[v1];
                var p2 = verts[v2];
                signedVol6 += p0.X * (p1.Y * p2.Z - p1.Z * p2.Y)
                            + p0.Y * (p1.Z * p2.X - p1.X * p2.Z)
                            + p0.Z * (p1.X * p2.Y - p1.Y * p2.X);

                void Add(int a, int b) => halfEdges[(a, b)] = halfEdges.TryGetValue((a, b), out int c) ? c + 1 : 1;
                Add(v0, v1);
                Add(v1, v2);
                Add(v2, v0);
            }

            foreach (var kv in halfEdges)
            {
                if (kv.Value != 1) nonManifoldEdges++;
                if (!halfEdges.TryGetValue((kv.Key.Item2, kv.Key.Item1), out int opp) || opp != 1)
                    openEdges++;
            }
        }

        int outerCount = 0;
        var innerRingPts = new List<(double X, double Y)>();
        foreach (var v in allVerts)
        {
            if (Math.Abs(v.Z - minZ) < 0.01)
            {
                double r = Math.Sqrt(v.X * v.X + v.Y * v.Y);
                if (outerRadiusMm.HasValue && Math.Abs(r - outerRadiusMm.Value) < 0.15)
                    outerCount++;
                if (innerRadiusMm.HasValue && Math.Abs(r - innerRadiusMm.Value) < 0.15)
                    innerRingPts.Add((v.X, v.Y));
            }
        }

        double inscribedBoreId = 0;
        if (innerRingPts.Count >= 3)
        {
            var sorted = innerRingPts
                .OrderBy(p => Math.Atan2(p.Y, p.X))
                .ToList();
            double minMidDist = double.PositiveInfinity;
            for (int i = 0; i < sorted.Count; i++)
            {
                var a = sorted[i];
                var b = sorted[(i + 1) % sorted.Count];
                double mx = (a.X + b.X) * 0.5;
                double my = (a.Y + b.Y) * 0.5;
                double d = Math.Sqrt(mx * mx + my * my);
                if (d < minMidDist) minMidDist = d;
            }
            inscribedBoreId = minMidDist * 2.0;
        }

        return new ThreeMfStats(
            unit,
            objects.Count,
            totalVerts,
            totalTris,
            openEdges,
            nonManifoldEdges,
            outerCount,
            innerRingPts.Count,
            inscribedBoreId,
            signedVol6 / 6.0,
            minX,
            maxX);
    }
}
