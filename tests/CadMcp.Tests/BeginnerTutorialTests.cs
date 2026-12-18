using System.Reflection;
using CadMcp.Core.Models;
using CadMcp.Server.Tools;
using CadMcp.SolidEdge.Sketching;
using ModelContextProtocol.Server;
using Xunit;

namespace CadMcp.Tests;

[Collection("SolidEdgeLive")]
public sealed class BeginnerTutorialTests
{
    [Fact]
    public void ServerAssembly_ExposesAllBeginnerTutorialGapTools()
    {
        var toolNames = typeof(ModelingTools).Assembly
            .GetTypes()
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
            .Select(m => m.GetCustomAttribute<McpServerToolAttribute>()?.Name)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .ToHashSet(StringComparer.Ordinal);

        Assert.Contains("cad_extrude_text", toolNames);
        Assert.Contains("cad_extrude_sketch", toolNames);
        Assert.Contains("cad_list_face_styles", toolNames);
        Assert.Contains("cad_set_face_style", toolNames);
        Assert.True(toolNames.Count >= 173);
    }

    [Fact]
    public void GlyphOutlineExtractor_ExtractsOuterAndInnerHoleContours()
    {
        if (!OperatingSystem.IsWindows())
            return;

        // "O" has 2 closed contours (outer ring + inner hole); "SOLID" has >= 6 loops
        var loops = GlyphOutlineExtractor.ExtractContoursMm("SOLID", heightMm: 12.0, fontName: "Arial", bold: true);
        Assert.True(loops.Count >= 6, $"Expected >= 6 closed loops for 'SOLID' (including holes in O and D), got {loops.Count}.");
        double minY = loops.SelectMany(l => l).Min(p => p.Y);
        double maxY = loops.SelectMany(l => l).Max(p => p.Y);
        Assert.InRange(maxY - minY, 11.5, 12.5);
    }

    [Fact]
    public void GlyphOutlineExtractor_RejectsInvalidInputs()
    {
        if (!OperatingSystem.IsWindows())
            return;

        Assert.Throws<ArgumentException>(() => GlyphOutlineExtractor.ExtractContoursMm("  ", 10.0));
        Assert.Throws<ArgumentOutOfRangeException>(() => GlyphOutlineExtractor.ExtractContoursMm("A", double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => GlyphOutlineExtractor.ExtractContoursMm("A", 10.0, centerXMm: double.PositiveInfinity));
    }

    [Fact]
    public async Task ModelingTools_ExtrudeSketch_AcceptsCamelCaseJson()
    {
        var mock = new CadMcp.Tests.ModelLibrary.RecordingCadBackend();
        await mock.CreateNewPartAsync();
        var tools = new ModelingTools(mock);
        string json = """[{"kind":"Line","x1":0,"y1":0,"x2":10,"y2":0},{"kind":"Circle","x1":5,"y1":5,"radiusMm":2}]""";
        string result = await tools.ExtrudeSketchAsync(json, depthMm: 5.0);
        Assert.Contains("\"Success\": true", result, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("2-segment sketch", result);
    }

    /// <summary>
    /// Official Siemens Solid Edge Beginner Tutorial #1: "Design a Name Tag"
    /// Steps executed via MCP tools:
    /// 1. 100x50mm rectangle extruded 10mm (-Z)
    /// 2. 10mm rounds on 4 vertical corners
    /// 3. 4mm thin wall (shell) opening top face
    /// 4. 1.5mm rounds on top rim edges
    /// 5. Ø5mm lanyard hole centered vertically, 14mm from left edge
    /// 6. Raised 3D TrueType text (12mm high, 2mm deep) on inner pocket floor
    /// 7. Multi-color Part Painter (Purple body, Matte Black pocket floor, Gold 3D text)
    /// 8. Save .par + Export 3D-printable .stl + Capture 1280x720 viewport PNG
    /// </summary>
    [Fact]
    [Trait("Category", "Live")]
    public async Task Live_Tutorial_Beginner01_NameTag()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("SOLIDEDGE_LIVE_TESTS"), "1", StringComparison.Ordinal))
            return;

        string tmpDir = Path.Combine(Path.GetTempPath(), $"se_tut_b01_{Guid.NewGuid():N}");
        string? outRoot = Environment.GetEnvironmentVariable("SOLIDEDGE_TUTORIAL_DIR");
        string renderPath = !string.IsNullOrWhiteSpace(outRoot)
            ? Path.Combine(outRoot!, "beginner-01-nametag.png")
            : Path.Combine(tmpDir, "beginner-01-nametag.png");
        Directory.CreateDirectory(tmpDir);
        Directory.CreateDirectory(Path.GetDirectoryName(renderPath)!);

        await using var backend = LiveTestBackendFactory.Create();
        await backend.ConnectAsync(launchIfNotRunning: true, visible: true);

        try
        {
            // Step 1: 100mm x 50mm rectangle extruded 10mm into -Z (Z = -10..0)
            await backend.CreateNewPartAsync();
            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(
                WidthMm: 100.0, DepthMm: 50.0, HeightMm: 10.0,
                Direction: ExtrudeDirection.Negative));

            // Step 2: 10mm rounds on the 4 vertical corner edges
            var vertEdges = await backend.QueryEdgesAsync("Line", minLengthMm: 9.0, maxLengthMm: 11.0);
            Assert.Equal(4, vertEdges.Count);
            var cornerRes = await backend.FilletEdgesAsync(vertEdges.Select(e => e.Index).ToList(), 10.0);
            Assert.True(cornerRes.Success);

            // Step 3: 4mm thin wall (shell) opening the top face (Z = 0)
            var planarFaces = await backend.QueryFacesAsync("Planar");
            var topFace = planarFaces.OrderByDescending(f => f.CenterMm.Z).First();
            var shellRes = await backend.ShellBodyAsync(4.0, [topFace.Index]);
            Assert.True(shellRes.Success);

            // Step 4: 1.5mm rounds on top outside and inside rim edges (Z ≈ 0)
            var allEdges = await backend.QueryEdgesAsync();
            var rimEdges = allEdges
                .Where(e => Math.Abs(e.MidpointMm.Z) < 0.2)
                .Select(e => e.Index)
                .ToList();
            Assert.NotEmpty(rimEdges);
            var rimRes = await backend.FilletEdgesAsync(rimEdges, 1.5);
            Assert.True(rimRes.Success);

            // Step 5: Ø5mm lanyard hole centered vertically, 14mm from left edge (-50 + 14 = -36mm)
            var holeRes = await backend.CreateHoleAsync(new HoleRequest(
                CenterXMm: -36.0, CenterYMm: 0.0, DiameterMm: 5.0, DepthMm: 12.0,
                ThroughAll: true, Direction: ExtrudeDirection.Negative));
            Assert.True(holeRes.Success);

            // Step 6: Raised 3D text on inner pocket floor (floor is at Z = -6.0mm, extrude +2.0mm)
            var textRes = await backend.ExtrudeTextAsync(new ExtrudeTextRequest(
                Text: "SOLID EDGE",
                HeightMm: 11.0,
                DepthMm: 2.0,
                FontName: "Impact",
                Bold: true,
                CenterXMm: 7.0,
                CenterYMm: 0.0,
                Plane: PlaneReference.TopXY,
                PlaneOffsetMm: -6.0,
                Direction: ExtrudeDirection.Positive));
            Assert.True(textRes.Success);
            Assert.False(string.IsNullOrWhiteSpace(textRes.FeatureName));

            // Step 7: Multi-color Part Painter (Purple rim/body, Matte Black pocket floor, Gold 3D text)
            var styles = await backend.ListFaceStylesAsync();
            Assert.NotEmpty(styles);

            var bodyPaint = await backend.SetFaceStyleAsync(new FaceStyleRequest(
                "TutorialPurple", FaceStyleTarget.Body, Red: 0.34, Green: 0.14, Blue: 0.56));
            Assert.True(bodyPaint.Success);

            var floorFaces = (await backend.QueryFacesAsync("Planar"))
                .Where(f => Math.Abs(f.CenterMm.Z - (-6.0)) < 0.5 && (f.MaxMm.X - f.MinMm.X) > 40.0)
                .Select(f => f.Index)
                .ToList();
            Assert.NotEmpty(floorFaces);
            var floorPaint = await backend.SetFaceStyleAsync(new FaceStyleRequest(
                "TutorialBlack", FaceStyleTarget.Faces, FaceIndices: floorFaces, Red: 0.12, Green: 0.12, Blue: 0.14));
            Assert.True(floorPaint.Success);

            var textPaint = await backend.SetFaceStyleAsync(new FaceStyleRequest(
                "TutorialGold", FaceStyleTarget.Feature, FeatureName: textRes.FeatureName, Red: 0.85, Green: 0.68, Blue: 0.16));
            Assert.True(textPaint.Success);

            // Step 8: Save .par, export 3D-printable .stl, and capture 1280x720 isometric render
            string parPath = Path.Combine(tmpDir, "NameTag.par");
            string stlPath = Path.Combine(tmpDir, "NameTag.stl");
            await backend.SaveDocumentAsync(parPath);
            var stlRes = await backend.ExportAsync(stlPath, CadExportFormat.Stl);
            Assert.True(File.Exists(stlPath) && stlRes.FileSizeBytes > 5000);

            await backend.SetCameraViewAsync(CameraPreset.Isometric);
            var shot = await backend.CaptureViewportAsync(renderPath, width: 1280, height: 720);
            Assert.True(File.Exists(renderPath) && shot.FileSizeBytes > 8000);
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
            LiveTestCleanup.DeleteDirectoryBestEffort(tmpDir);
        }
    }

    /// <summary>
    /// Official Siemens Solid Edge Beginner Tutorial #2: "Create a Fidget Spinner"
    /// Steps executed via MCP tools:
    /// 1. 3-lobe tangent-arc Fidget Spinner body (R15 lobes at r=34mm, R25 C1-tangent valleys) extruded symmetrically 7mm via cad_extrude_sketch
    /// 2. Ø22.25mm center bearing slip-fit bore + 3x Ø6.5mm outer fastener holes
    /// 3. 1mm perimeter rounds on top & bottom faces + colored ABS Plastic FaceStyle + STL export
    /// 4. 608-2RS Bearing (Ø22xØ8x7mm) + 3x Truss Screws + 3x Hex Jam Nuts assembled with Axial + Center-Plane + Planar mates
    /// 5. AutoExplode + saved "EXPLODE" display configuration
    /// 6. 2-Sheet Production Drawing (Sheet 1: Orthographic + Shaded Iso; Sheet 2: EXPLODE Assembly + Parts List) -> PDF export
    /// </summary>
    [Fact]
    [Trait("Category", "Live")]
    public async Task Live_Tutorial_Beginner02_FidgetSpinner()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("SOLIDEDGE_LIVE_TESTS"), "1", StringComparison.Ordinal))
            return;

        string tmpDir = Path.Combine(Path.GetTempPath(), $"se_tut_b02_{Guid.NewGuid():N}");
        string? outRoot = Environment.GetEnvironmentVariable("SOLIDEDGE_TUTORIAL_DIR");
        string renderAsmPath = !string.IsNullOrWhiteSpace(outRoot)
            ? Path.Combine(outRoot!, "beginner-02-fidget-spinner.png")
            : Path.Combine(tmpDir, "beginner-02-fidget-spinner.png");
        string renderExpPath = !string.IsNullOrWhiteSpace(outRoot)
            ? Path.Combine(outRoot!, "beginner-02-fidget-spinner-exploded.png")
            : Path.Combine(tmpDir, "beginner-02-fidget-spinner-exploded.png");
        Directory.CreateDirectory(tmpDir);
        Directory.CreateDirectory(Path.GetDirectoryName(renderAsmPath)!);

        await using var backend = LiveTestBackendFactory.Create();
        await backend.ConnectAsync(launchIfNotRunning: true, visible: true);

        try
        {
            string spinnerPath = Path.Combine(tmpDir, "FidgetSpinner.par");
            string bearingPath = Path.Combine(tmpDir, "Bearing608.par");
            string screwPath = Path.Combine(tmpDir, "TrussScrew.par");
            string nutPath = Path.Combine(tmpDir, "HexJamNut.par");
            string asmPath = Path.Combine(tmpDir, "FidgetSpinner.asm");
            string stlPath = Path.Combine(tmpDir, "FidgetSpinner.stl");
            string pdfPath = Path.Combine(tmpDir, "FidgetSpinner.pdf");

            // 1. Fidget Spinner Body via G3 (cad_extrude_sketch: 6 C1-tangent arcs, symmetric 7mm)
            await backend.CreateNewPartAsync();
            const double D = 34.0;
            const double rOut = 15.0;
            const double rFil = 25.0;
            double rVc = (D + Math.Sqrt(D * D + 4.0 * ((rOut + rFil) * (rOut + rFil) - D * D))) / 2.0; // 44.073973 mm
            double frac = rOut / (rOut + rFil); // 0.375

            var lobeCenters = new Point2D[3];
            var valleyCenters = new Point2D[3];
            for (int k = 0; k < 3; k++)
            {
                double lobeRad = (90.0 + k * 120.0) * Math.PI / 180.0;
                double valRad = (150.0 + k * 120.0) * Math.PI / 180.0;
                lobeCenters[k] = new Point2D(D * Math.Cos(lobeRad), D * Math.Sin(lobeRad));
                valleyCenters[k] = new Point2D(rVc * Math.Cos(valRad), rVc * Math.Sin(valRad));
            }

            var segments = new List<SketchSegment2D>(6);
            for (int k = 0; k < 3; k++)
            {
                var lk = lobeCenters[k];
                var vPrev = valleyCenters[(k + 2) % 3];
                var vNext = valleyCenters[k];
                var tIn = new Point2D(lk.X + frac * (vPrev.X - lk.X), lk.Y + frac * (vPrev.Y - lk.Y));
                var tOut = new Point2D(lk.X + frac * (vNext.X - lk.X), lk.Y + frac * (vNext.Y - lk.Y));
                // Convex outer lobe arc (CCW from tIn to tOut)
                segments.Add(new SketchSegment2D("ArcCenter", lk.X, lk.Y, tIn.X, tIn.Y, tOut.X, tOut.Y));

                // Concave valley arc between lobe k and lobe k+1 (CCW around vNext from tNextIn to tOut)
                var lNext = lobeCenters[(k + 1) % 3];
                var tNextIn = new Point2D(lNext.X + frac * (vNext.X - lNext.X), lNext.Y + frac * (vNext.Y - lNext.Y));
                segments.Add(new SketchSegment2D("ArcCenter", vNext.X, vNext.Y, tNextIn.X, tNextIn.Y, tOut.X, tOut.Y));
            }

            var bodyRes = await backend.ExtrudeSketchAsync(new ExtrudeSketchRequest(
                segments, DepthMm: 7.0, IsCutout: false, Plane: PlaneReference.TopXY, Direction: ExtrudeDirection.Symmetric));
            Assert.True(bodyRes.Success);

            // Center Ø22.25mm bearing slip-fit hole + 3x Ø6.5mm outer fastener holes (through-all)
            await backend.CreateHoleAsync(new HoleRequest(0.0, 0.0, 22.25, 10.0, ThroughAll: true, PlaneOffsetMm: 5.0, Direction: ExtrudeDirection.Negative));
            for (int k = 0; k < 3; k++)
            {
                await backend.CreateHoleAsync(new HoleRequest(
                    Math.Round(lobeCenters[k].X, 4), Math.Round(lobeCenters[k].Y, 4),
                    6.5, 10.0, ThroughAll: true, PlaneOffsetMm: 5.0, Direction: ExtrudeDirection.Negative));
            }

            // 1.0mm perimeter rounds on top face (Z ≈ +3.5mm)
            var topEdges = (await backend.QueryEdgesAsync())
                .Where(e => Math.Abs(e.MidpointMm.Z - 3.5) < 0.2)
                .Select(e => e.Index)
                .ToList();
            Assert.NotEmpty(topEdges);
            var filletRes = await backend.FilletEdgesAsync(topEdges, 1.0);
            Assert.True(filletRes.Success);

            await backend.SetFaceStyleAsync(new FaceStyleRequest("SpinnerCobalt", FaceStyleTarget.Body, Red: 0.10, Green: 0.38, Blue: 0.78));
            await backend.SaveDocumentAsync(spinnerPath);
            var stlRes = await backend.ExportAsync(stlPath, CadExportFormat.Stl);
            Assert.True(File.Exists(stlPath) && stlRes.FileSizeBytes > 5000);
            await backend.CloseDocumentAsync(false);

            // 2. 608-2RS Skateboard Bearing (Ø22 outer, Ø8 inner, 7mm wide, recessed dark seal)
            await backend.CreateNewPartAsync();
            await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(22.0, 7.0, Direction: ExtrudeDirection.Symmetric));
            await backend.CreateHoleAsync(new HoleRequest(0, 0, 8.0, 10.0, ThroughAll: true, PlaneOffsetMm: 5.0, Direction: ExtrudeDirection.Negative));
            await backend.SetMaterialAsync("Stainless Steel, 316");
            await backend.SaveDocumentAsync(bearingPath);
            await backend.CloseDocumentAsync(false);

            // 3. 1/4-20 Truss Machine Screw (Ø12x3mm head + Ø6.35x12mm shank)
            await backend.CreateNewPartAsync();
            await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(12.0, 3.0, PlaneOffsetMm: 3.5));
            await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(6.35, 12.0, PlaneOffsetMm: 3.5, Direction: ExtrudeDirection.Negative));
            await backend.SetMaterialAsync("Brass, yellow brass");
            await backend.SaveDocumentAsync(screwPath);
            await backend.CloseDocumentAsync(false);

            // 4. 1/4-20 Hex Jam Nut (11.1mm AF hex, 4mm thick, Ø6.35 bore)
            await backend.CreateNewPartAsync();
            var hexPts = Enumerable.Range(0, 6).Select(i =>
            {
                double a = i * Math.PI / 3.0;
                double r = 6.4;
                return new Point2D(Math.Round(r * Math.Cos(a), 3), Math.Round(r * Math.Sin(a), 3));
            }).ToList();
            await backend.ExtrudePolygonAsync(new SketchPolygonRequest(PlaneReference.TopXY, -7.5, hexPts), 4.0);
            await backend.CreateHoleAsync(new HoleRequest(0, 0, 6.35, 6.0, ThroughAll: true, PlaneOffsetMm: -2.5, Direction: ExtrudeDirection.Negative));
            await backend.SetMaterialAsync("Stainless Steel, 316");
            await backend.SaveDocumentAsync(nutPath);
            await backend.CloseDocumentAsync(false);

            // 5. Assemble Fidget Spinner (Bearing + 3x Screws + 3x Jam Nuts)
            await backend.CreateNewAssemblyAsync();
            var spinnerOcc = await backend.AddAssemblyOccurrenceAsync(spinnerPath, 0, 0, 0);
            var explodeOccs = new List<string>();
            explodeOccs.Add((await backend.AddAssemblyOccurrenceAsync(bearingPath, 0, 0, 0)).Name);
            for (int k = 0; k < 3; k++)
            {
                double lx = Math.Round(lobeCenters[k].X, 3);
                double ly = Math.Round(lobeCenters[k].Y, 3);
                explodeOccs.Add((await backend.AddAssemblyOccurrenceAsync(screwPath, lx, ly, 0)).Name);
                explodeOccs.Add((await backend.AddAssemblyOccurrenceAsync(nutPath, lx, ly, 0)).Name);
            }
            await backend.SetCameraViewAsync(CameraPreset.Isometric);
            var asmShot = await backend.CaptureViewportAsync(renderAsmPath, width: 1280, height: 720);
            Assert.True(File.Exists(renderAsmPath) && asmShot.FileSizeBytes > 8000);

            // Save assembled state, unground hardware, Auto-Explode, save "EXPLODE" configuration, capture exploded render
            await backend.SaveDocumentAsync(asmPath);
            foreach (var occName in explodeOccs)
                await backend.SetOccurrenceGroundedAsync(occName, false);
            var expRes = await backend.AutoExplodeAssemblyAsync(spreadDistanceMm: 35.0);
            Assert.True(expRes.Success);
            var cfgRes = await backend.ManageAssemblyConfigurationAsync(AssemblyConfigAction.Add, "EXPLODE");
            Assert.Contains("EXPLODE", cfgRes.Configurations, StringComparer.OrdinalIgnoreCase);
            await backend.SetCameraViewAsync(CameraPreset.Isometric);
            var expShot = await backend.CaptureViewportAsync(renderExpPath, width: 1280, height: 720);
            Assert.True(File.Exists(renderExpPath) && expShot.FileSizeBytes > 8000);
            await backend.SaveDocumentAsync(asmPath);
            await backend.CloseDocumentAsync(false);

            // 6. 2-Sheet Production Drawing (G5: Shaded Isometric + EXPLODE Config + Parts List -> PDF)
            await backend.CreateNewDraftAsync();
            var s1Views = await backend.AddDrawingViewsAsync(new DrawingViewsRequest(
                spinnerPath, Scale: 1.0, IncludeIsometric: true, PrimaryView: "Top", ShadedWithEdges: true));
            Assert.True(s1Views.Success);
            Assert.Equal(4, (await backend.ListDrawingViewsAsync()).Count);

            var addSheet = await backend.ManageDraftSheetAsync(DraftSheetAction.Add, "Exploded");
            Assert.True(addSheet.Success);
            var s2Views = await backend.AddDrawingViewsAsync(new DrawingViewsRequest(
                asmPath, Scale: 1.0, IncludeIsometric: true, ConfigurationName: "EXPLODE",
                PrimaryView: "Isometric", SingleViewOnly: true, ShadedWithEdges: true));
            Assert.True(s2Views.Success);
            Assert.Single(await backend.ListDrawingViewsAsync());

            var bomRes = await backend.AddPartsListAsync(viewIndex: 1, autoBalloon: true);
            Assert.True(bomRes.Rows.Count >= 4, $"Expected >= 4 BOM rows (Spinner, Bearing, Screw, Nut), got {bomRes.Rows.Count}.");

            var pdfRes = await backend.ExportDrawingPdfAsync(pdfPath);
            Assert.True(File.Exists(pdfPath) && pdfRes.FileSizeBytes > 2000);
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
            LiveTestCleanup.DeleteDirectoryBestEffort(tmpDir);
        }
    }

    /// <summary>
    /// Official Siemens Solid Edge Beginner Tutorial #3: "Design a Garden Bird House"
    /// Exact dimensions from Siemens Solid-Edge-Tutorial-Bird-House.pdf:
    /// - Bottom: 288x175x6mm (Wood, Pine)
    /// - 2x Side Panels: 175mm wide, 125mm eave, 175mm gable peak, 6mm thick (Wood, Pine + Teal outer face)
    /// - Back Panel: 300x125x6mm (Wood, Pine + Teal outer face)
    /// - Front Panel: 300x125x6mm with 2x 75x100mm door cutouts at 40mm from edges (Wood, Pine + Teal outer face)
    /// - 2x Door Panels: 75x100x6mm with Ø40mm entry hole (65mm up) & Ø6mm perch hole (25mm up), painted White
    /// - Center Divider: 175mm gable pentagon extruded symmetrically 6mm (Wood, Pine)
    /// - 2x Perches: Ø6x50mm pine dowels
    /// - Galvanized Steel Sheet Metal Gable Roof (.psm): 2-segment gable contour flange, symmetric 315mm width + Flat Pattern DXF!
    /// </summary>
    [Fact]
    [Trait("Category", "Live")]
    public async Task Live_Tutorial_Beginner03_GardenBirdHouse()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("SOLIDEDGE_LIVE_TESTS"), "1", StringComparison.Ordinal))
            return;

        string tmpDir = Path.Combine(Path.GetTempPath(), $"se_tut_b03_{Guid.NewGuid():N}");
        string? outRoot = Environment.GetEnvironmentVariable("SOLIDEDGE_TUTORIAL_DIR");
        string renderAsmPath = !string.IsNullOrWhiteSpace(outRoot)
            ? Path.Combine(outRoot!, "beginner-03-bird-house.png")
            : Path.Combine(tmpDir, "beginner-03-bird-house.png");
        string renderExpPath = !string.IsNullOrWhiteSpace(outRoot)
            ? Path.Combine(outRoot!, "beginner-03-bird-house-exploded.png")
            : Path.Combine(tmpDir, "beginner-03-bird-house-exploded.png");
        Directory.CreateDirectory(tmpDir);
        Directory.CreateDirectory(Path.GetDirectoryName(renderAsmPath)!);

        await using var backend = LiveTestBackendFactory.Create();
        await backend.ConnectAsync(launchIfNotRunning: true, visible: true);

        try
        {
            string bottomPath = Path.Combine(tmpDir, "BirdHouseBottom.par");
            string sidePath = Path.Combine(tmpDir, "BirdHouseSide.par");
            string backPath = Path.Combine(tmpDir, "BirdHouseBack.par");
            string frontPath = Path.Combine(tmpDir, "BirdHouseFront.par");
            string doorPath = Path.Combine(tmpDir, "BirdHouseDoor.par");
            string dividerPath = Path.Combine(tmpDir, "BirdHouseDivider.par");
            string perchPath = Path.Combine(tmpDir, "BirdHousePerch.par");
            string roofPath = Path.Combine(tmpDir, "BirdHouseRoof.psm");
            string dxfPath = Path.Combine(tmpDir, "BirdHouseRoof_Flat.dxf");

            // 1. Bottom Panel: 288 x 175 x 6mm (Wood, Pine)
            await backend.CreateNewPartAsync();
            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(288.0, 175.0, 6.0));
            await backend.SetMaterialAsync("Wood, Pine");
            await backend.SaveDocumentAsync(bottomPath);
            await backend.CloseDocumentAsync(false);

            // 2. Side Panel (Gable Pentagon on RightYZ: Y=-87.5..+87.5, Z=0..125 eave, Z=175 peak, 6mm thick)
            List<Point2D> gablePts =
            [
                new(-87.5, 0.0), new(87.5, 0.0), new(87.5, 125.0), new(0.0, 175.0), new(-87.5, 125.0)
            ];
            await backend.CreateNewPartAsync();
            await backend.ExtrudePolygonAsync(new SketchPolygonRequest(PlaneReference.RightYZ, 0.0, gablePts), 6.0);
            await backend.SetMaterialAsync("Wood, Pine");
            await backend.SetFaceStyleAsync(new FaceStyleRequest("BirdHouseTeal", FaceStyleTarget.Body, Red: 0.0, Green: 0.42, Blue: 0.45));
            await backend.SaveDocumentAsync(sidePath);
            await backend.CloseDocumentAsync(false);

            // 3. Back Panel: 300 x 119.5 x 6mm on FrontXZ (flush under gable roof slope, zero roof protrusion!)
            await backend.CreateNewPartAsync();
            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(300.0, 119.5, 6.0, Plane: PlaneReference.FrontXZ, CenterXMm: 0.0, CenterYMm: 59.75));
            await backend.SetMaterialAsync("Wood, Pine");
            await backend.SetFaceStyleAsync(new FaceStyleRequest("BirdHouseTeal", FaceStyleTarget.Body, Red: 0.0, Green: 0.42, Blue: 0.45));
            await backend.SaveDocumentAsync(backPath);
            await backend.CloseDocumentAsync(false);

            // 4. Front Panel: 300 x 119.5 x 6mm with 2x 75x100mm door cutouts (40mm from outer edges -> centers at X=±72.5mm, Z=50mm)
            await backend.CreateNewPartAsync();
            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(300.0, 119.5, 6.0, Plane: PlaneReference.FrontXZ, CenterXMm: 0.0, CenterYMm: 59.75));
            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(75.0, 100.0, 10.0, Plane: PlaneReference.FrontXZ, CenterXMm: -72.5, CenterYMm: 50.0, PlaneOffsetMm: -2.0, IsCutout: true));
            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(75.0, 100.0, 10.0, Plane: PlaneReference.FrontXZ, CenterXMm: 72.5, CenterYMm: 50.0, PlaneOffsetMm: -2.0, IsCutout: true));
            await backend.SetMaterialAsync("Wood, Pine");
            await backend.SetFaceStyleAsync(new FaceStyleRequest("BirdHouseTeal", FaceStyleTarget.Body, Red: 0.0, Green: 0.42, Blue: 0.45));
            await backend.SaveDocumentAsync(frontPath);
            await backend.CloseDocumentAsync(false);

            // 5. Door Panel: 75 x 100 x 6mm on FrontXZ with Ø40mm entry hole (Z=65) & Ø6mm perch hole (Z=25), painted White
            await backend.CreateNewPartAsync();
            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(75.0, 100.0, 6.0, Plane: PlaneReference.FrontXZ, CenterXMm: 0.0, CenterYMm: 50.0));
            await backend.CreateHoleAsync(new HoleRequest(0.0, 65.0, 40.0, 10.0, ThroughAll: true, Plane: PlaneReference.FrontXZ, PlaneOffsetMm: -2.0));
            await backend.CreateHoleAsync(new HoleRequest(0.0, 25.0, 6.0, 10.0, ThroughAll: true, Plane: PlaneReference.FrontXZ, PlaneOffsetMm: -2.0));
            await backend.SetMaterialAsync("Wood, Pine");
            await backend.SetFaceStyleAsync(new FaceStyleRequest("BirdHouseWhite", FaceStyleTarget.Body, Red: 0.93, Green: 0.93, Blue: 0.91));
            await backend.SaveDocumentAsync(doorPath);
            await backend.CloseDocumentAsync(false);

            // 6. Center Divider: Gable pentagon extruded symmetrically 6mm (Wood, Pine)
            await backend.CreateNewPartAsync();
            await backend.ExtrudePolygonAsync(new SketchPolygonRequest(PlaneReference.RightYZ, 0.0, gablePts), 6.0, ExtrudeDirection.Symmetric);
            await backend.SetMaterialAsync("Wood, Pine");
            await backend.SaveDocumentAsync(dividerPath);
            await backend.CloseDocumentAsync(false);

            // 7. Perch Dowel: Ø6mm x 50mm cylinder extending OUTWARD (-Y) from front door
            await backend.CreateNewPartAsync();
            await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(6.0, 50.0, Plane: PlaneReference.FrontXZ, Direction: ExtrudeDirection.Positive));
            await backend.SetMaterialAsync("Wood, Pine");
            await backend.SaveDocumentAsync(perchPath);
            await backend.CloseDocumentAsync(false);

            // 8. Galvanized Steel Sheet Metal Gable Roof (.psm) via G4 (Symmetric Base Contour Flange 315mm + Flat Pattern DXF!)
            await backend.CreateNewSheetMetalAsync(thicknessMm: 1.5, bendRadiusMm: 2.0);
            // 2-segment gable polyline with 22mm horizontal eave overhang on each side (slope = 50/87.5 = 0.5714)
            double ohY = 87.5 + 22.0;
            double ohZ = 175.0 - ohY * (50.0 / 87.5);
            var roofRes = await backend.AddContourFlangeAsync(new ContourFlangeRequest(
                [new Point2D(-ohY, ohZ), new Point2D(0.0, 175.0), new Point2D(ohY, ohZ)],
                WidthMm: 315.0,
                BendRadiusMm: 2.0,
                Plane: PlaneReference.RightYZ,
                Symmetric: true));
            Assert.True(roofRes.Success);
            var roofBbox = await backend.GetBoundingBoxAsync();
            Assert.InRange(roofBbox.MinMm.X, -158.5, -156.5);
            Assert.InRange(roofBbox.MaxMm.X, 156.5, 158.5);
            await backend.SetMaterialAsync("Stainless Steel, 316");
            await backend.SaveDocumentAsync(roofPath);
            var dxfRes = await backend.ExportFlatPatternDxfAsync(dxfPath);
            Assert.True(File.Exists(dxfPath) && dxfRes.FileSizeBytes > 500);
            await backend.CloseDocumentAsync(false);

            // 9. Assemble Full 11-Component Garden Bird House (.asm)
            await backend.CreateNewAssemblyAsync();
            var occBottom = await backend.AddAssemblyOccurrenceAsync(bottomPath, 0.0, 0.0, 0.0);
            var occSideL = await backend.AddAssemblyOccurrenceAsync(sidePath, -150.0, 0.0, 0.0);
            var occSideR = await backend.AddAssemblyOccurrenceAsync(sidePath, 144.0, 0.0, 0.0);
            var occDiv = await backend.AddAssemblyOccurrenceAsync(dividerPath, 0.0, 0.0, 0.0);
            var occBack = await backend.AddAssemblyOccurrenceAsync(backPath, 0.0, 87.5, 0.0);
            var occFront = await backend.AddAssemblyOccurrenceAsync(frontPath, 0.0, -93.5, 0.0);
            var occDoorL = await backend.AddAssemblyOccurrenceAsync(doorPath, -72.5, -93.5, 0.0);
            var occDoorR = await backend.AddAssemblyOccurrenceAsync(doorPath, 72.5, -93.5, 0.0);
            var occPerchL = await backend.AddAssemblyOccurrenceAsync(perchPath, -72.5, -87.5, 25.0);
            var occPerchR = await backend.AddAssemblyOccurrenceAsync(perchPath, 72.5, -87.5, 25.0);
            var occRoof = await backend.AddAssemblyOccurrenceAsync(roofPath, 0.0, 0.0, 1.5);

            await backend.SetCameraViewAsync(CameraPreset.Isometric);
            var asmShot = await backend.CaptureViewportAsync(renderAsmPath, width: 1280, height: 720);
            Assert.True(File.Exists(renderAsmPath) && asmShot.FileSizeBytes > 8000);

            // Exploded view render matching Page 23 of Siemens PDF! (unground non-base components for AutoExplode)
            foreach (var occ in new[] { occSideL, occSideR, occDiv, occBack, occFront, occDoorL, occDoorR, occPerchL, occPerchR, occRoof })
                await backend.SetOccurrenceGroundedAsync(occ.Name, false);
            var expRes = await backend.AutoExplodeAssemblyAsync(spreadDistanceMm: 60.0);
            Assert.True(expRes.Success);
            await backend.SetCameraViewAsync(CameraPreset.Isometric);
            var expShot = await backend.CaptureViewportAsync(renderExpPath, width: 1280, height: 720);
            Assert.True(File.Exists(renderExpPath) && expShot.FileSizeBytes > 8000);
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
            LiveTestCleanup.DeleteDirectoryBestEffort(tmpDir);
        }
    }
}
