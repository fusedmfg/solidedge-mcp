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
    public void ServerAssembly_ExposesAllBatch1TutorialTools()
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
        Assert.Contains("cad_query_occurrence_faces", toolNames);
        Assert.Contains("cad_add_planar_face_mate", toolNames);
        Assert.True(toolNames.Count >= 182, $"Expected >= 182 MCP tools, got {toolNames.Count}.");
    }

    [Fact]
    public void GlyphOutlineExtractor_ExtractsOuterAndInnerHoleContours()
    {
        if (!OperatingSystem.IsWindows())
            return;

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

    [Fact]
    public async Task AssemblyTools_G11_PlanarFaceMateAndOccurrenceFaces_Contract()
    {
        var mock = new CadMcp.Tests.ModelLibrary.RecordingCadBackend();
        var tools = new AssemblyTools(mock);

        string facesJson = await tools.QueryOccurrenceFacesAsync("PartA:1", "Planar");
        Assert.Equal("[]", facesJson.Trim());

        string mateJson = await tools.AddPlanarFaceMateAsync("PartA:1", "PartB:1", face1Index: 2, face2Index: 4, alignNormals: true, offsetMm: -7.5, fixedOffset: true, ungroundSecond: false);
        Assert.Contains("\"Success\": true", mateJson, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("PlanarFaceMate", mateJson);
        Assert.Contains("QueryOccurrenceFaces:PartA:1:Planar", mock.CallLog);
        Assert.Contains("AddPlanarFaceMate:PartA:1#2->PartB:1#4:align=True:off=-7.50:fixed=True:unground=False", mock.CallLog);
    }

    /// <summary>
    /// Authentic Tutorial 01: Garden Bird House (docs/tutorials/01-bird-house.md)
    /// 1. Back (300x125x6mm, top roof-slope bevel, Wood Pine, outer/thickness faces Teal)
    /// 2. Front (300x125x6mm, top bevel, 75x100mm cutout @ 40mm + MirrorFeatures across RightYZ, outer/thickness faces Teal)
    /// 3. Side (175W x 125 eave x 175 peak gable pentagon x 6mm, outer face ONLY Teal)
    /// 4. Bottom (288x175x6mm, Wood Pine)
    /// 5. Door (75x100x6mm, Ø40 entry @ Z=65, Ø6 perch @ Z=25, front face ONLY White)
    /// 6. Center Divider (175mm gable pentagon symmetric 6mm, Wood Pine)
    /// 7. Perch (Ø6x50mm pine dowel)
    /// 8. Galvanized steel Sheet Metal Gable Roof (.psm): 315mm symmetric Contour Flange + Flat Pattern DXF
    /// 9. Full 11-component mate-constrained Assembly (Planar face mates incl. 7.5mm roof overhang offset + Axial perch mates) + Exploded view
    /// 10. Synchronous +40mm gable height edit verification on BirdHouseSide.par
    /// </summary>
    [Fact]
    [Trait("Category", "Live")]
    public async Task Live_Tutorial_01_GardenBirdHouse()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("SOLIDEDGE_LIVE_TESTS"), "1", StringComparison.Ordinal))
            return;

        string tmpDir = Path.Combine(Path.GetTempPath(), $"se_tut_01_{Guid.NewGuid():N}");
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
            string asmPath = Path.Combine(tmpDir, "BirdHouse.asm");

            // 1. Bottom Panel: 288 x 175 x 6mm on TopXY (Z=0..6), Wood, Pine
            await backend.CreateNewPartAsync();
            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(288.0, 175.0, 6.0));
            await backend.SetMaterialAsync("Wood, Pine");
            await backend.SaveDocumentAsync(bottomPath);
            await backend.CloseDocumentAsync(false);

            // 2. Side Panel: 175mm gable pentagon (Y=-87.5..+87.5, Z=0..125 eave, Z=175 peak), 6mm thick (X=0..6)
            List<Point2D> gablePts =
            [
                new(-87.5, 0.0), new(87.5, 0.0), new(87.5, 125.0), new(0.0, 175.0), new(-87.5, 125.0)
            ];
            await backend.CreateNewPartAsync();
            await backend.ExtrudePolygonAsync(new SketchPolygonRequest(PlaneReference.RightYZ, 0.0, gablePts), 6.0);
            await backend.SetMaterialAsync("Wood, Pine");
            // Paint ONLY the outward-facing gable face (+X face at X=6mm) Teal; inside face stays natural pine
            var sidePlanar = await backend.QueryFacesAsync("Planar");
            var sideOuterFace = sidePlanar.OrderByDescending(f => f.CenterMm.X).First();
            var sidePaint = await backend.SetFaceStyleAsync(new FaceStyleRequest(
                "BirdHouseTeal", FaceStyleTarget.Faces, FaceIndices: [sideOuterFace.Index], Red: 0.0, Green: 0.42, Blue: 0.45));
            Assert.True(sidePaint.Success);
            await backend.SaveDocumentAsync(sidePath);
            await backend.CloseDocumentAsync(false);

            // Helper slope bevel: roof slope = 50 / 87.5 = 4/7 (~29.7449°); across 6mm panel thickness drop = 6 * 4/7 = 3.4286mm
            double bevelDrop = 6.0 * (50.0 / 87.5);
            // 3. Back Panel: 300 x 125 x 6mm (Y=0..6, inner face at Y=0, outer face at Y=6 beveled flush with roof underside)
            await backend.CreateNewPartAsync();
            await backend.ExtrudePolygonAsync(
                new SketchPolygonRequest(PlaneReference.RightYZ, 0.0,
                [
                    new Point2D(0.0, 0.0),
                    new Point2D(6.0, 0.0),
                    new Point2D(6.0, 125.0 - bevelDrop),
                    new Point2D(0.0, 125.0)
                ]),
                depthMm: 300.0, direction: ExtrudeDirection.Symmetric);
            await backend.SetMaterialAsync("Wood, Pine");
            // Paint outer (+Y) and perimeter thickness faces Teal, leaving inner (-Y at Y=0) natural pine
            var backFaces = await backend.QueryFacesAsync("Planar");
            var backPaintIndices = backFaces.Where(f => !(Math.Abs(f.MinMm.Y) < 0.2 && Math.Abs(f.MaxMm.Y) < 0.2)).Select(f => f.Index).ToList();
            Assert.NotEmpty(backPaintIndices);
            await backend.SetFaceStyleAsync(new FaceStyleRequest("BirdHouseTeal", FaceStyleTarget.Faces, FaceIndices: backPaintIndices, Red: 0.0, Green: 0.42, Blue: 0.45));
            await backend.SaveDocumentAsync(backPath);
            await backend.CloseDocumentAsync(false);

            // 4. Front Panel: 300 x 125 x 6mm (Y=0..6, outer face at Y=0 beveled flush with roof underside, inner face at Y=6) + 1 cutout mirrored across RightYZ!
            await backend.CreateNewPartAsync();
            await backend.ExtrudePolygonAsync(
                new SketchPolygonRequest(PlaneReference.RightYZ, 0.0,
                [
                    new Point2D(0.0, 0.0),
                    new Point2D(6.0, 0.0),
                    new Point2D(6.0, 125.0),
                    new Point2D(0.0, 125.0 - bevelDrop)
                ]),
                depthMm: 300.0, direction: ExtrudeDirection.Symmetric);
            // Cut left doorway (75x100mm, 40mm from left edge -> center X = -150 + 40 + 37.5 = -72.5mm, Z = 50mm)
            var leftCut = await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(
                75.0, 100.0, 20.0, Plane: PlaneReference.FrontXZ, CenterXMm: -72.5, CenterYMm: 50.0, Direction: ExtrudeDirection.Symmetric, IsCutout: true));
            Assert.True(leftCut.Success);
            Assert.False(string.IsNullOrWhiteSpace(leftCut.FeatureName));
            // Mirror doorway cutout across RightYZ plane to create right doorway (Page 4 of Siemens PDF)
            var mirrorRes = await backend.MirrorFeaturesAsync(new MirrorFeaturesRequest([leftCut.FeatureName!], PlaneReference.RightYZ));
            Assert.True(mirrorRes.Success);
            await backend.SetMaterialAsync("Wood, Pine");
            var frontFaces = await backend.QueryFacesAsync("Planar");
            var frontPaintIndices = frontFaces.Where(f => !(Math.Abs(f.MinMm.Y - 6.0) < 0.2 && Math.Abs(f.MaxMm.Y - 6.0) < 0.2)).Select(f => f.Index).ToList();
            Assert.NotEmpty(frontPaintIndices);
            await backend.SetFaceStyleAsync(new FaceStyleRequest("BirdHouseTeal", FaceStyleTarget.Faces, FaceIndices: frontPaintIndices, Red: 0.0, Green: 0.42, Blue: 0.45));
            await backend.SaveDocumentAsync(frontPath);
            await backend.CloseDocumentAsync(false);

            // 5. Door Panel: 75 x 100 x 6mm on FrontXZ (Y=0..6), Ø40mm entry (Z=65) & Ø6mm perch hole (Z=25), front face ONLY White
            await backend.CreateNewPartAsync();
            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(75.0, 100.0, 6.0, Plane: PlaneReference.FrontXZ, CenterXMm: 0.0, CenterYMm: 50.0));
            await backend.CreateHoleAsync(new HoleRequest(0.0, 65.0, 40.0, 10.0, ThroughAll: true, Plane: PlaneReference.FrontXZ, PlaneOffsetMm: -2.0));
            await backend.CreateHoleAsync(new HoleRequest(0.0, 25.0, 6.0, 10.0, ThroughAll: true, Plane: PlaneReference.FrontXZ, PlaneOffsetMm: -2.0));
            await backend.SetMaterialAsync("Wood, Pine");
            var doorFrontFace = (await backend.QueryFacesAsync("Planar")).OrderBy(f => f.CenterMm.Y).First();
            await backend.SetFaceStyleAsync(new FaceStyleRequest("BirdHouseWhite", FaceStyleTarget.Faces, FaceIndices: [doorFrontFace.Index], Red: 0.94, Green: 0.94, Blue: 0.92));
            await backend.SaveDocumentAsync(doorPath);
            await backend.CloseDocumentAsync(false);

            // 6. Center Wall Divider: 175mm gable pentagon extruded symmetrically 6mm (Wood, Pine)
            await backend.CreateNewPartAsync();
            await backend.ExtrudePolygonAsync(new SketchPolygonRequest(PlaneReference.RightYZ, 0.0, gablePts), 6.0, ExtrudeDirection.Symmetric);
            await backend.SetMaterialAsync("Wood, Pine");
            await backend.SaveDocumentAsync(dividerPath);
            await backend.CloseDocumentAsync(false);

            // 7. Perch Dowel: Ø6 x 50mm pine cylinder (extends along -Y from Y=0 to Y=-50mm)
            await backend.CreateNewPartAsync();
            await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(6.0, 50.0, Plane: PlaneReference.FrontXZ, Direction: ExtrudeDirection.Negative));
            await backend.SetMaterialAsync("Wood, Pine");
            await backend.SaveDocumentAsync(perchPath);
            await backend.CloseDocumentAsync(false);

            // 8. Galvanized Steel Sheet Metal Roof (.psm): 1mm sheet, 315mm symmetric gable Contour Flange + Flat Pattern DXF + 50mm front awning flange
            await backend.CreateNewSheetMetalAsync(thicknessMm: 1.0, bendRadiusMm: 1.5);
            // 25mm slope overhang on each side: horizontal delta = 25 * cos(atan(50/87.5)) ≈ 21.706mm
            double slopeAngleRad = Math.Atan2(50.0, 87.5);
            double ohY = 87.5 + 25.0 * Math.Cos(slopeAngleRad);
            double ohZ = 175.0 - ohY * (50.0 / 87.5);
            var roofRes = await backend.AddContourFlangeAsync(new ContourFlangeRequest(
                [new Point2D(-ohY, ohZ), new Point2D(0.0, 175.0), new Point2D(ohY, ohZ)],
                WidthMm: 315.0,
                BendRadiusMm: 1.5,
                Plane: PlaneReference.RightYZ,
                Symmetric: true));
            Assert.True(roofRes.Success);
            await backend.SetMaterialAsync("Galvanized steel");
            var roofBbox = await backend.GetBoundingBoxAsync();
            Assert.InRange(roofBbox.MinMm.X, -158.5, -156.5);
            Assert.InRange(roofBbox.MaxMm.X, 156.5, 158.5);
            await backend.SaveDocumentAsync(roofPath);
            var dxfRes = await backend.ExportFlatPatternDxfAsync(dxfPath);
            Assert.True(File.Exists(dxfPath) && dxfRes.FileSizeBytes > 500);
            await backend.CloseDocumentAsync(false);

            // 9. Assemble Full 11-Component Bird House with real Face-to-Face Mates (G11 + Axial)
            await backend.CreateNewAssemblyAsync();
            var occBottom = await backend.AddAssemblyOccurrenceAsync(bottomPath, 0.0, 0.0, 0.0);
            // Left side: rotate 180° around Z so Teal face (+X local) points outward (-X world)
            var occSideL = await backend.AddAssemblyOccurrenceAsync(sidePath, -144.0, 0.0, 0.0);
            await backend.SetOccurrenceTransformAsync(occSideL.Name, -144.0, 0.0, 0.0, 0.0, 0.0, 180.0);
            var occSideR = await backend.AddAssemblyOccurrenceAsync(sidePath, 144.0, 0.0, 0.0);
            var occDiv = await backend.AddAssemblyOccurrenceAsync(dividerPath, 0.0, 0.0, 0.0);
            var occBack = await backend.AddAssemblyOccurrenceAsync(backPath, 0.0, 87.5, 0.0);
            var occFront = await backend.AddAssemblyOccurrenceAsync(frontPath, 0.0, -93.5, 0.0);
            var occDoorL = await backend.AddAssemblyOccurrenceAsync(doorPath, -72.5, -87.5, 0.0);
            var occDoorR = await backend.AddAssemblyOccurrenceAsync(doorPath, 72.5, -87.5, 0.0);
            var occPerchL = await backend.AddAssemblyOccurrenceAsync(perchPath, -72.5, -87.5, 25.0);
            var occPerchR = await backend.AddAssemblyOccurrenceAsync(perchPath, 72.5, -87.5, 25.0);
            var occRoof = await backend.AddAssemblyOccurrenceAsync(roofPath, 0.0, 0.0, 1.0);

            // Query faces via G11 cad_query_occurrence_faces and add real assembly mates!
            var botFaces = await backend.QueryOccurrenceFacesAsync(occBottom.Name, "Planar");
            int botRightFace = botFaces.OrderByDescending(f => f.CenterMm.X).First().Index;
            int botBottomFace = botFaces.OrderBy(f => f.CenterMm.Z).First().Index;
            int botFrontFace = botFaces.OrderBy(f => f.CenterMm.Y).First().Index;

            var sideRFaces = await backend.QueryOccurrenceFacesAsync(occSideR.Name, "Planar");
            int sideRInnerFace = sideRFaces.OrderBy(f => f.CenterMm.X).First().Index;
            int sideRBottomFace = sideRFaces.OrderBy(f => f.CenterMm.Z).First().Index;
            int sideROuterTealFace = sideRFaces.OrderByDescending(f => f.CenterMm.X).First().Index;

            // Mate Right Side inner face to Bottom short right edge + align bottom faces
            var mSide1 = await backend.AddPlanarFaceMateAsync(new PlanarFaceMateRequest(
                occBottom.Name, occSideR.Name, botRightFace, sideRInnerFace, AlignNormals: false, OffsetMm: 0.0));
            Assert.True(mSide1.Success);
            var mSide2 = await backend.AddPlanarFaceMateAsync(new PlanarFaceMateRequest(
                occBottom.Name, occSideR.Name, botBottomFace, sideRBottomFace, AlignNormals: true, OffsetMm: 0.0, UngroundSecond: false));
            Assert.True(mSide2.Success);

            // Mate Front panel inner face to Bottom front long edge + align bottom faces
            var frontOccFaces = await backend.QueryOccurrenceFacesAsync(occFront.Name, "Planar");
            int frontInnerFace = frontOccFaces.OrderByDescending(f => f.CenterMm.Y).First().Index;
            int frontBottomFace = frontOccFaces.OrderBy(f => f.CenterMm.Z).First().Index;
            var mFront1 = await backend.AddPlanarFaceMateAsync(new PlanarFaceMateRequest(
                occBottom.Name, occFront.Name, botFrontFace, frontInnerFace, AlignNormals: false, OffsetMm: 0.0));
            Assert.True(mFront1.Success);
            var mFront2 = await backend.AddPlanarFaceMateAsync(new PlanarFaceMateRequest(
                occBottom.Name, occFront.Name, botBottomFace, frontBottomFace, AlignNormals: true, OffsetMm: 0.0, UngroundSecond: false));
            Assert.True(mFront2.Success);

            // Roof end overhang alignment (-7.5mm offset from Side outer Teal face, Page 18 of Siemens PDF!)
            var roofEndFaces = await backend.QueryOccurrenceFacesAsync(occRoof.Name, "Planar");
            int roofRightEndFace = roofEndFaces.OrderByDescending(f => f.CenterMm.X).First().Index;
            var mRoofOffset = await backend.AddPlanarFaceMateAsync(new PlanarFaceMateRequest(
                occSideR.Name, occRoof.Name, sideROuterTealFace, roofRightEndFace, AlignNormals: true, OffsetMm: -7.5));
            Assert.True(mRoofOffset.Success);
            var roofTransform = await backend.GetOccurrenceTransformAsync(occRoof.Name);
            Assert.InRange(roofTransform.OriginMm.X, -0.5, 0.5);

            // Axial align + Planar align both Perches to Door Ø6mm holes & inside Door faces (Pages 21-22 of Siemens PDF!)
            var doorCylFaces = await backend.QueryOccurrenceFacesAsync(occDoorL.Name, "Cylindrical");
            int doorPerchHoleFace = doorCylFaces.OrderBy(f => f.AreaSquareMm).First().Index; // Ø6mm hole has smaller area than Ø40mm entry
            var doorPlanarFaces = await backend.QueryOccurrenceFacesAsync(occDoorL.Name, "Planar");
            int doorInsideFace = doorPlanarFaces.OrderByDescending(f => f.CenterMm.Y).First().Index;

            var perchCylFaces = await backend.QueryOccurrenceFacesAsync(occPerchL.Name, "Cylindrical");
            int perchShaftFace = perchCylFaces.First().Index;
            var perchPlanarFaces = await backend.QueryOccurrenceFacesAsync(occPerchL.Name, "Planar");
            int perchInnerEndFace = perchPlanarFaces.OrderByDescending(f => f.CenterMm.Y).First().Index;

            var mPerchLAxial = await backend.AddAxialMateAsync(new AxialMateRequest(occDoorL.Name, occPerchL.Name, doorPerchHoleFace, perchShaftFace));
            Assert.True(mPerchLAxial.Success);
            var mPerchLFlush = await backend.AddPlanarFaceMateAsync(new PlanarFaceMateRequest(
                occDoorL.Name, occPerchL.Name, doorInsideFace, perchInnerEndFace, AlignNormals: true, OffsetMm: 0.0, UngroundSecond: false));
            Assert.True(mPerchLFlush.Success);

            var mPerchRAxial = await backend.AddAxialMateAsync(new AxialMateRequest(occDoorR.Name, occPerchR.Name, doorPerchHoleFace, perchShaftFace));
            Assert.True(mPerchRAxial.Success);
            var mPerchRFlush = await backend.AddPlanarFaceMateAsync(new PlanarFaceMateRequest(
                occDoorR.Name, occPerchR.Name, doorInsideFace, perchInnerEndFace, AlignNormals: true, OffsetMm: 0.0, UngroundSecond: false));
            Assert.True(mPerchRFlush.Success);

            var rels = await backend.ListAssemblyRelationsAsync();
            Assert.True(rels.Count >= 9, $"Expected >= 9 assembly relations, got {rels.Count}.");
            Assert.All(rels, r => Assert.True(r.Solved, $"Relation '{r.Name}' ({r.RelationType}) is not solved."));

            await backend.SaveDocumentAsync(asmPath);
            await backend.SetCameraViewAsync(CameraPreset.Isometric);
            var asmShot = await backend.CaptureViewportAsync(renderAsmPath, width: 1280, height: 720);
            Assert.True(File.Exists(renderAsmPath) && asmShot.FileSizeBytes > 8000);

            // Exploded view render matching Page 23 of Siemens PDF
            foreach (var occ in new[] { occSideL, occSideR, occDiv, occBack, occFront, occDoorL, occDoorR, occPerchL, occPerchR, occRoof })
                await backend.SetOccurrenceGroundedAsync(occ.Name, false);
            var expRes = await backend.AutoExplodeAssemblyAsync(spreadDistanceMm: 60.0);
            Assert.True(expRes.Success);
            await backend.SetCameraViewAsync(CameraPreset.Isometric);
            var expShot = await backend.CaptureViewportAsync(renderExpPath, width: 1280, height: 720);
            Assert.True(File.Exists(renderExpPath) && expShot.FileSizeBytes > 8000);
            await backend.CloseDocumentAsync(saveChanges: false, forceDiscard: true);

            // 10. Synchronous +40mm gable height edit (Page 24 of Siemens PDF)
            await backend.OpenDocumentAsync(sidePath);
            var beforeSync = await backend.GetBoundingBoxAsync();
            var moveRes = await backend.MoveToSynchronousAsync();
            Assert.True(moveRes.Success);
            var roofSlopeFaces = (await backend.QueryFacesAsync("Planar"))
                .Where(f => f.CenterMm.Z > 130.0)
                .Select(f => f.Index)
                .ToList();
            Assert.Equal(2, roofSlopeFaces.Count);
            var liftRes = await backend.SyncMoveFacesAsync(new SyncMoveFacesRequest(roofSlopeFaces, 0.0, 0.0, 1.0, 40.0));
            Assert.True(liftRes.Success);
            var afterSync = await backend.GetBoundingBoxAsync();
            Assert.InRange(afterSync.MaxMm.Z - beforeSync.MaxMm.Z, 39.0, 41.0);
            await backend.CloseDocumentAsync(saveChanges: false, forceDiscard: true);
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
            LiveTestCleanup.DeleteDirectoryBestEffort(tmpDir);
        }
    }

    /// <summary>
    /// Authentic Tutorial 02: Custom Name Tag (docs/tutorials/02-nametag.md)
    /// 1. 100x50mm rectangle extruded 10mm (-Z)
    /// 2. 10mm rounds on 4 vertical corners
    /// 3. 4mm thin wall (shell) opening top face
    /// 4. 1.5mm rounds on outside & inside top rim edges
    /// 5. Ø5mm lanyard hole centered vertically, 14mm from left edge
    /// 6. Raised 3D TrueType text (12mm high, 2mm deep) on inner pocket floor
    /// 7. Multi-color Part Painter (Body + pocket floor + By-Feature 3D text)
    /// 8. Save .par + Export 3D-printable .stl + Capture 1280x720 isometric PNG
    /// 9. Synchronous Technology edits: widen tag +10mm, angle short sides ±10°, move lanyard hole
    /// </summary>
    [Fact]
    [Trait("Category", "Live")]
    public async Task Live_Tutorial_02_NameTag()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("SOLIDEDGE_LIVE_TESTS"), "1", StringComparison.Ordinal))
            return;

        string tmpDir = Path.Combine(Path.GetTempPath(), $"se_tut_02_{Guid.NewGuid():N}");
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

            // Step 6: Raised 3D text (12mm high, 2mm deep) on inner pocket floor (Z = -6.0mm)
            var textRes = await backend.ExtrudeTextAsync(new ExtrudeTextRequest(
                Text: "SOLID EDGE",
                HeightMm: 11.5,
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

            // Step 7: Multi-color Part Painter (Body, pocket floor, By-Feature 3D text)
            var styles = await backend.ListFaceStylesAsync();
            Assert.NotEmpty(styles);
            Assert.True((await backend.SetFaceStyleAsync(new FaceStyleRequest(
                "TutorialPurple", FaceStyleTarget.Body, Red: 0.34, Green: 0.14, Blue: 0.56))).Success);

            var floorFaces = (await backend.QueryFacesAsync("Planar"))
                .Where(f => Math.Abs(f.CenterMm.Z - (-6.0)) < 0.5 && (f.MaxMm.X - f.MinMm.X) > 40.0)
                .Select(f => f.Index)
                .ToList();
            Assert.NotEmpty(floorFaces);
            Assert.True((await backend.SetFaceStyleAsync(new FaceStyleRequest(
                "TutorialBlack", FaceStyleTarget.Faces, FaceIndices: floorFaces, Red: 0.12, Green: 0.12, Blue: 0.14))).Success);

            Assert.True((await backend.SetFaceStyleAsync(new FaceStyleRequest(
                "TutorialGold", FaceStyleTarget.Feature, FeatureName: textRes.FeatureName, Red: 0.85, Green: 0.68, Blue: 0.16))).Success);

            // Step 8: Save .par, export 3D-printable .stl, and capture 1280x720 isometric render
            string parPath = Path.Combine(tmpDir, "NameTag.par");
            string stlPath = Path.Combine(tmpDir, "NameTag.stl");
            await backend.SaveDocumentAsync(parPath);
            var stlRes = await backend.ExportAsync(stlPath, CadExportFormat.Stl);
            Assert.True(File.Exists(stlPath) && stlRes.FileSizeBytes > 5000);

            await backend.SetCameraViewAsync(CameraPreset.Isometric);
            var shot = await backend.CaptureViewportAsync(renderPath, width: 1280, height: 720);
            Assert.True(File.Exists(renderPath) && shot.FileSizeBytes > 8000);

            // Step 9: Synchronous Technology edits from Name Tag Steps Outline.docx
            var bboxBefore = await backend.GetBoundingBoxAsync();
            var syncMoveRes = await backend.MoveToSynchronousAsync();
            Assert.True(syncMoveRes.Success);

            // 9a. Change width of tag (+10mm on right outer end face)
            var rightEndFace = (await backend.QueryFacesAsync("Planar"))
                .OrderByDescending(f => f.CenterMm.X)
                .First();
            var widenRes = await backend.SyncMoveFacesAsync(new SyncMoveFacesRequest([rightEndFace.Index], 1.0, 0.0, 0.0, 10.0));
            Assert.True(widenRes.Success);
            var bboxAfterWiden = await backend.GetBoundingBoxAsync();
            Assert.InRange(bboxAfterWiden.MaxMm.X - bboxBefore.MaxMm.X, 9.0, 11.0);

            // 9b. Move the lanyard hole (+3mm Y) — match all cylindrical hole faces near X < -20, |Y| < 5, span <= 6mm
            var holeCylFaces = (await backend.QueryFacesAsync("Cylindrical"))
                .Where(f => f.CenterMm.X < -20.0 && Math.Abs(f.CenterMm.Y) < 5.0 && Math.Max(f.MaxMm.X - f.MinMm.X, f.MaxMm.Y - f.MinMm.Y) <= 6.0)
                .ToList();
            Assert.NotEmpty(holeCylFaces);
            double origHoleY = holeCylFaces.Average(f => f.CenterMm.Y);
            var moveHoleRes = await backend.SyncMoveFacesAsync(new SyncMoveFacesRequest(holeCylFaces.Select(f => f.Index).ToList(), 0.0, 1.0, 0.0, 3.0));
            Assert.True(moveHoleRes.Success);
            var movedHoleFaces = (await backend.QueryFacesAsync("Cylindrical"))
                .Where(f => f.CenterMm.X < -20.0 && Math.Abs(f.CenterMm.Y) < 8.0 && Math.Max(f.MaxMm.X - f.MinMm.X, f.MaxMm.Y - f.MinMm.Y) <= 6.0)
                .ToList();
            Assert.NotEmpty(movedHoleFaces);
            Assert.InRange(movedHoleFaces.Average(f => f.CenterMm.Y) - origHoleY, 2.5, 3.5);

            // 9c. Angle a short side face by 8° and verify its X-span increases from vertical (~0mm) to tilted (> 1.0mm)
            var rightFaceAfter = (await backend.QueryFacesAsync("Planar"))
                .OrderByDescending(f => f.CenterMm.X)
                .First();
            double origRightSpanX = rightFaceAfter.MaxMm.X - rightFaceAfter.MinMm.X;
            var angleRes = await backend.SyncRotateFacesAsync(new SyncRotateFacesRequest(
                [rightFaceAfter.Index],
                new Point3D(rightFaceAfter.CenterMm.X, 0.0, -10.0),
                new Point3D(rightFaceAfter.CenterMm.X, 0.0, 0.0),
                AngleDeg: 8.0));
            Assert.True(angleRes.Success);
            var rotatedRightFace = (await backend.QueryFacesAsync("Planar"))
                .OrderByDescending(f => f.CenterMm.X)
                .First();
            Assert.True((rotatedRightFace.MaxMm.X - rotatedRightFace.MinMm.X) > origRightSpanX + 1.0,
                $"Expected rotated end face X-span to grow by > 1.0mm (before={origRightSpanX:F2}, after={rotatedRightFace.MaxMm.X - rotatedRightFace.MinMm.X:F2}).");

            var massAfter = await backend.GetMassPropertiesAsync();
            Assert.True(massAfter.VolumeCubicMm > 10000.0);
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
            LiveTestCleanup.DeleteDirectoryBestEffort(tmpDir);
        }
    }

    /// <summary>
    /// Authentic Tutorial 03: 6-Arm Fidget Spinner (docs/tutorials/03-fidget-spinner.md)
    /// 1. 6-arm C1-tangent-arc Fidget Spinner body (R15 lobes at r=34mm, symmetric 7mm) + Ø23mm bore -> SyncRadiate to Ø22.25mm slip fit!
    /// 2. 6x Ø6.5mm fastener holes + 6x through-all lightening windows + 1mm perimeter rounds + ABS Plastic + STL
    /// 3. Authentic Hardware modeled from scratch: 608-2RS Bearing (recessed shields), 1/4-20 Truss Screw (cross-slot + 3D helical thread), 1/4-20 Hex Jam Nut (chamfered)
    /// 4. Mate-constrained 14-part Assembly (Axial + Double Center-Plane for Bearing; Axial + Planar face mates for Screws & Jam Nuts) + EXPLODE config
    /// 5. 2-Sheet Production Drawing (Sheet 1: Top + Shaded Iso + Center Mark + Center Line + Section View + Detail View; Sheet 2: EXPLODE + Parts List BOM) -> PDF
    /// </summary>
    [Fact]
    [Trait("Category", "Live")]
    public async Task Live_Tutorial_03_FidgetSpinner()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("SOLIDEDGE_LIVE_TESTS"), "1", StringComparison.Ordinal))
            return;

        string tmpDir = Path.Combine(Path.GetTempPath(), $"se_tut_03_{Guid.NewGuid():N}");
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
            string bearingPath = Path.Combine(tmpDir, "Bearing.par");
            string screwPath = Path.Combine(tmpDir, "Screw.par");
            string nutPath = Path.Combine(tmpDir, "JamNut.par");
            string asmPath = Path.Combine(tmpDir, "FidgetSpinnerAssembly.asm");
            string stlPath = Path.Combine(tmpDir, "FidgetSpinner.stl");
            string dftPath = Path.Combine(tmpDir, "FidgetSpinner.dft");
            string pdfPath = Path.Combine(tmpDir, "FidgetSpinner.pdf");

            // 1. 6-Arm Fidget Spinner Body via C1-tangent arcs (6 lobes at 60° on R=34mm pitch, R15 lobes, R12 concave valleys, symmetric 7mm)
            await backend.CreateNewPartAsync();
            const int nArms = 6;
            const double D = 34.0;
            const double rOut = 15.0;
            const double rFil = 12.0;
            // For 6 lobes at 60° (half-angle 30°): law of cosines on triangle (origin, lobe_k, valley_k):
            // (rOut + rFil)^2 = D^2 + rVc^2 - 2*D*rVc*cos(30°)
            double cos30 = Math.Cos(Math.PI / 6.0);
            double b = -2.0 * D * cos30;
            double c = D * D - (rOut + rFil) * (rOut + rFil);
            double rVc = (-b + Math.Sqrt(b * b - 4.0 * c)) / 2.0;
            double frac = rOut / (rOut + rFil);

            var lobeCenters = new Point2D[nArms];
            var valleyCenters = new Point2D[nArms];
            for (int k = 0; k < nArms; k++)
            {
                double lobeRad = (90.0 + k * 60.0) * Math.PI / 180.0;
                double valRad = (120.0 + k * 60.0) * Math.PI / 180.0;
                lobeCenters[k] = new Point2D(D * Math.Cos(lobeRad), D * Math.Sin(lobeRad));
                valleyCenters[k] = new Point2D(rVc * Math.Cos(valRad), rVc * Math.Sin(valRad));
            }

            var segments = new List<SketchSegment2D>(nArms * 2);
            for (int k = 0; k < nArms; k++)
            {
                var lk = lobeCenters[k];
                var vPrev = valleyCenters[(k + nArms - 1) % nArms];
                var vNext = valleyCenters[k];
                var tIn = new Point2D(lk.X + frac * (vPrev.X - lk.X), lk.Y + frac * (vPrev.Y - lk.Y));
                var tOut = new Point2D(lk.X + frac * (vNext.X - lk.X), lk.Y + frac * (vNext.Y - lk.Y));
                segments.Add(new SketchSegment2D("ArcCenter", lk.X, lk.Y, tIn.X, tIn.Y, tOut.X, tOut.Y));

                var lNext = lobeCenters[(k + 1) % nArms];
                var tNextIn = new Point2D(lNext.X + frac * (vNext.X - lNext.X), lNext.Y + frac * (vNext.Y - lNext.Y));
                segments.Add(new SketchSegment2D("ArcCenter", vNext.X, vNext.Y, tNextIn.X, tNextIn.Y, tOut.X, tOut.Y));
            }

            var bodyRes = await backend.ExtrudeSketchAsync(new ExtrudeSketchRequest(
                segments, DepthMm: 7.0, IsCutout: false, Plane: PlaneReference.TopXY, Direction: ExtrudeDirection.Symmetric));
            Assert.True(bodyRes.Success);

            // Initial Ø23.0mm center bore (extruded cutout cylinder per Slide 3 so SyncRadiate resizes cleanly without procedural Hole modal) + 6x Ø6.5mm outer fastener holes
            await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(23.0, 12.0, Direction: ExtrudeDirection.Symmetric, IsCutout: true));
            for (int k = 0; k < nArms; k++)
            {
                await backend.CreateHoleAsync(new HoleRequest(
                    Math.Round(lobeCenters[k].X, 4), Math.Round(lobeCenters[k].Y, 4),
                    6.5, 10.0, ThroughAll: true, PlaneOffsetMm: 5.0, Direction: ExtrudeDirection.Negative));
            }

            // 6x through-all lightening windows midway between center bearing and outer lobes (r = 18.5mm at 30°+k*60°)
            for (int k = 0; k < nArms; k++)
            {
                double winRad = (120.0 + k * 60.0) * Math.PI / 180.0;
                double wx = Math.Round(19.5 * Math.Cos(winRad), 4);
                double wy = Math.Round(19.5 * Math.Sin(winRad), 4);
                await backend.CreateHoleAsync(new HoleRequest(wx, wy, 5.5, 10.0, ThroughAll: true, PlaneOffsetMm: 5.0, Direction: ExtrudeDirection.Negative));
            }

            // Synchronous slip-fit adjustment: tighten Ø23.0mm center bore -> Ø22.25mm (-0.375mm delta radius, Slide 15!)
            Assert.True((await backend.MoveToSynchronousAsync()).Success);
            var centerBoreFaces = (await backend.QueryFacesAsync("Cylindrical"))
                .Where(f => Math.Sqrt(f.CenterMm.X * f.CenterMm.X + f.CenterMm.Y * f.CenterMm.Y) < 12.0)
                .ToList();
            Assert.NotEmpty(centerBoreFaces);
            double boreMinX = centerBoreFaces.Min(f => f.MinMm.X);
            double boreMaxX = centerBoreFaces.Max(f => f.MaxMm.X);
            Assert.InRange(boreMaxX - boreMinX, 22.8, 23.2);
            var radiateRes = await backend.SyncRadiateFacesAsync(new SyncRadiateFacesRequest(centerBoreFaces.Select(f => f.Index).ToList(), DeltaRadiusMm: -0.375, RadiateAllCoaxialFaces: false));
            Assert.True(radiateRes.Success);
            var resizedBoreFaces = (await backend.QueryFacesAsync("Cylindrical"))
                .Where(f => Math.Sqrt(f.CenterMm.X * f.CenterMm.X + f.CenterMm.Y * f.CenterMm.Y) < 12.0)
                .ToList();
            Assert.NotEmpty(resizedBoreFaces);
            double newBoreDia = resizedBoreFaces.Max(f => f.MaxMm.X) - resizedBoreFaces.Min(f => f.MinMm.X);
            Assert.InRange(newBoreDia, 22.15, 22.35);

            // 1.0mm perimeter rounds on top face (Z ≈ +3.5mm, excluding center bearing bore)
            var topEdges = (await backend.QueryEdgesAsync())
                .Where(e => Math.Abs(e.MidpointMm.Z - 3.5) < 0.2 && Math.Sqrt(e.MidpointMm.X * e.MidpointMm.X + e.MidpointMm.Y * e.MidpointMm.Y) > 13.0)
                .Select(e => e.Index)
                .ToList();
            Assert.NotEmpty(topEdges);
            Assert.True((await backend.FilletEdgesAsync(topEdges, 1.0)).Success);

            await backend.SetMaterialAsync("ABS Plastic, high impact");
            await backend.SetFaceStyleAsync(new FaceStyleRequest("SpinnerCobalt", FaceStyleTarget.Body, Red: 0.10, Green: 0.38, Blue: 0.78));
            await backend.SaveDocumentAsync(spinnerPath);
            var stlRes = await backend.ExportAsync(stlPath, CadExportFormat.Stl);
            Assert.True(File.Exists(stlPath) && stlRes.FileSizeBytes > 5000);
            await backend.CloseDocumentAsync(false);

            // 2. 608-2RS Skateboard Bearing (Ø22 OD x Ø8 bore x 7mm wide, recessed shield grooves on both faces, Steel)
            await backend.CreateNewPartAsync();
            await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(22.0, 7.0, Direction: ExtrudeDirection.Symmetric));
            await backend.CreateHoleAsync(new HoleRequest(0, 0, 8.0, 10.0, ThroughAll: true, PlaneOffsetMm: 5.0, Direction: ExtrudeDirection.Negative));
            // Recessed shield groove (top & bottom, Ø18.5 OD / Ø11.5 ID, 0.7mm deep) using annulus cuts
            await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(18.5, 0.7, PlaneOffsetMm: 3.5, Direction: ExtrudeDirection.Negative, IsCutout: true));
            await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(11.5, 0.7, PlaneOffsetMm: 2.8, Direction: ExtrudeDirection.Positive));
            await backend.CreateHoleAsync(new HoleRequest(0, 0, 8.0, 2.0, PlaneOffsetMm: 4.0, Direction: ExtrudeDirection.Negative));
            await backend.SetMaterialAsync("Steel");
            var shieldFace = (await backend.QueryFacesAsync("Planar"))
                .Where(f => Math.Abs(f.CenterMm.Z - 2.8) < 0.2)
                .Select(f => f.Index)
                .ToList();
            Assert.NotEmpty(shieldFace);
            Assert.True((await backend.SetFaceStyleAsync(new FaceStyleRequest("BearingShield", FaceStyleTarget.Faces, FaceIndices: shieldFace, Red: 0.16, Green: 0.16, Blue: 0.18))).Success);
            await backend.SaveDocumentAsync(bearingPath);
            await backend.CloseDocumentAsync(false);

            // 3. 1/4-20 x 1/2" Combo Truss Machine Screw (Ø14.2x3.6mm domed head + cross-slot drive + Ø6.35x12.2mm threaded shank)
            await backend.CreateNewPartAsync();
            await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(14.2, 3.6, PlaneOffsetMm: 3.5));
            // Cross-slot drive cutout on top of truss head
            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(8.0, 1.8, 1.4, PlaneOffsetMm: 7.1, Direction: ExtrudeDirection.Negative, IsCutout: true));
            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(1.8, 8.0, 1.4, PlaneOffsetMm: 7.1, Direction: ExtrudeDirection.Negative, IsCutout: true));
            // Ø6.35 x 12.2mm shank + true 3D helical 1/4-20 UNC thread
            await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(6.35, 12.2, PlaneOffsetMm: 3.5, Direction: ExtrudeDirection.Negative));
            await backend.CreateThreadFeatureAsync(new ThreadFeatureRequest(
                "1/4-20 UNC", LengthMm: 10.0, IsInternal: false, Physical3DThread: true,
                StartOffsetMm: -8.5, CreateBaseCylinderIfEmpty: false));
            await backend.SetMaterialAsync("Stainless steel");
            await backend.SaveDocumentAsync(screwPath);
            await backend.CloseDocumentAsync(false);

            // 4. 1/4-20 Hex Jam Nut (11.11mm AF hex -> circumradius 6.415mm, 4.2mm thick, Ø6.35 bore, chamfered edges)
            await backend.CreateNewPartAsync();
            var hexPts = Enumerable.Range(0, 6).Select(i =>
            {
                double a = i * Math.PI / 3.0;
                double r = 6.415;
                return new Point2D(Math.Round(r * Math.Cos(a), 3), Math.Round(r * Math.Sin(a), 3));
            }).ToList();
            await backend.ExtrudePolygonAsync(new SketchPolygonRequest(PlaneReference.TopXY, -7.7, hexPts), 4.2);
            await backend.CreateHoleAsync(new HoleRequest(0, 0, 6.35, 6.0, ThroughAll: true, PlaneOffsetMm: -2.5, Direction: ExtrudeDirection.Negative));
            var nutTopEdges = (await backend.QueryEdgesAsync("Line"))
                .Where(e => Math.Abs(e.MidpointMm.Z - (-3.5)) < 0.2 || Math.Abs(e.MidpointMm.Z - (-7.7)) < 0.2)
                .Select(e => e.Index)
                .ToList();
            Assert.NotEmpty(nutTopEdges);
            Assert.True((await backend.ChamferEdgesAsync(nutTopEdges, 0.4)).Success);
            await backend.SetMaterialAsync("Stainless steel");
            await backend.SaveDocumentAsync(nutPath);
            await backend.CloseDocumentAsync(false);

            // 5. Assemble 14-Component 6-Arm Fidget Spinner with Axial + Double Center-Plane + Planar Face Mates
            await backend.CreateNewAssemblyAsync();
            var spinnerOcc = await backend.AddAssemblyOccurrenceAsync(spinnerPath, 0, 0, 0);
            var bearingOcc = await backend.AddAssemblyOccurrenceAsync(bearingPath, 0, 0, 2.0);
            var explodeOccs = new List<string> { bearingOcc.Name };

            // Constrain Bearing: Axial Align to center bore (FixedRotate=false) + Double Center-Plane mate!
            var spinCyls = await backend.QueryOccurrenceFacesAsync(spinnerOcc.Name, "Cylindrical");
            int spinCenterBore = spinCyls
                .Where(f => Math.Abs(f.CenterMm.X) < 0.5 && Math.Abs(f.CenterMm.Y) < 0.5)
                .OrderByDescending(f => f.MaxMm.X - f.MinMm.X)
                .First().Index;
            var spinPlanars = await backend.QueryOccurrenceFacesAsync(spinnerOcc.Name, "Planar");
            int spinTopFace = spinPlanars.OrderByDescending(f => f.CenterMm.Z).First().Index;
            int spinBotFace = spinPlanars.OrderBy(f => f.CenterMm.Z).First().Index;

            var bearCyls = await backend.QueryOccurrenceFacesAsync(bearingOcc.Name, "Cylindrical");
            int bearOuterCyl = bearCyls.OrderByDescending(f => f.MaxMm.X - f.MinMm.X).First().Index;
            var bearPlanars = await backend.QueryOccurrenceFacesAsync(bearingOcc.Name, "Planar");
            int bearTopFace = bearPlanars.OrderByDescending(f => f.CenterMm.Z).First().Index;
            int bearBotFace = bearPlanars.OrderBy(f => f.CenterMm.Z).First().Index;

            Assert.True((await backend.AddAxialMateAsync(new AxialMateRequest(
                spinnerOcc.Name, bearingOcc.Name, spinCenterBore, bearOuterCyl, FixedRotate: false))).Success);
            Assert.True((await backend.AddCenterPlaneMateAsync(new CenterPlaneMateRequest(
                bearingOcc.Name, bearTopFace, bearBotFace, spinnerOcc.Name, spinTopFace, spinBotFace, UngroundPlacement: false))).Success);
            var bearingTransform = await backend.GetOccurrenceTransformAsync(bearingOcc.Name);
            Assert.InRange(bearingTransform.OriginMm.Z, -0.2, 0.2);

            // Place & mate 6x Screws + 6x Jam Nuts
            for (int k = 0; k < nArms; k++)
            {
                double lx = Math.Round(lobeCenters[k].X, 3);
                double ly = Math.Round(lobeCenters[k].Y, 3);
                var screwOcc = await backend.AddAssemblyOccurrenceAsync(screwPath, lx, ly, 0);
                var nutOcc = await backend.AddAssemblyOccurrenceAsync(nutPath, lx, ly, 0);
                explodeOccs.Add(screwOcc.Name);
                explodeOccs.Add(nutOcc.Name);

                // Mate first arm's screw & nut with real Axial + Planar face mates (Slide 8-9)
                if (k == 0)
                {
                    int armHoleFace = spinCyls
                        .Where(f => Math.Abs(f.CenterMm.X - lx) < 1.0 && Math.Abs(f.CenterMm.Y - ly) < 1.0)
                        .First().Index;
                    var screwCyls = await backend.QueryOccurrenceFacesAsync(screwOcc.Name, "Cylindrical");
                    int screwShank = screwCyls.OrderBy(f => f.MaxMm.X - f.MinMm.X).First().Index;
                    Assert.True((await backend.AddAxialMateAsync(new AxialMateRequest(
                        spinnerOcc.Name, screwOcc.Name, armHoleFace, screwShank))).Success);

                    var nutCyls = await backend.QueryOccurrenceFacesAsync(nutOcc.Name, "Cylindrical");
                    int nutBore = nutCyls.First().Index;
                    var nutPlanars = await backend.QueryOccurrenceFacesAsync(nutOcc.Name, "Planar");
                    int nutTopFace = nutPlanars.OrderByDescending(f => f.CenterMm.Z).First().Index;
                    Assert.True((await backend.AddAxialMateAsync(new AxialMateRequest(
                        spinnerOcc.Name, nutOcc.Name, armHoleFace, nutBore))).Success);
                    Assert.True((await backend.AddPlanarFaceMateAsync(new PlanarFaceMateRequest(
                        spinnerOcc.Name, nutOcc.Name, spinBotFace, nutTopFace, AlignNormals: false, OffsetMm: 0.0, UngroundSecond: false))).Success);
                }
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

            // 6. 2-Sheet Production Drawing (Slides 34-56: Top + Shaded Iso + Center Mark + Section + Detail + Sheet 2 EXPLODE + BOM -> PDF)
            await backend.CreateNewDraftAsync();
            var s1Views = await backend.AddDrawingViewsAsync(new DrawingViewsRequest(
                spinnerPath, Scale: 1.0, IncludeIsometric: true, PrimaryView: "Top", ShadedWithEdges: true));
            Assert.True(s1Views.Success);
            var sheet1List = await backend.ListDrawingViewsAsync();
            Assert.Equal(4, sheet1List.Count);
            var primaryView = sheet1List[0];

            // Center Mark + Center Line + Detail View + Section View on Sheet 1
            Assert.True((await backend.AddCenterMarkAsync(primaryView.OriginXMm, primaryView.OriginYMm)).Success);
            Assert.True((await backend.AddCenterLineAsync(primaryView.OriginXMm - 45.0, primaryView.OriginYMm, primaryView.OriginXMm + 45.0, primaryView.OriginYMm)).Success);
            var detRes = await backend.AddDetailViewAsync(new DetailViewRequest(
                SourceViewIndex: 1,
                CenterXMm: primaryView.OriginXMm,
                CenterYMm: primaryView.OriginYMm + 34.0,
                RadiusMm: 18.0,
                Scale: 2.0,
                TargetXMm: primaryView.OriginXMm + 180.0,
                TargetYMm: primaryView.OriginYMm + 90.0));
            Assert.True(detRes.Success);

            var secRes = await backend.AddSectionViewAsync(new SectionViewRequest(
                SourceViewIndex: 1,
                LineStartXMm: primaryView.OriginXMm,
                LineStartYMm: primaryView.OriginYMm - 55.0,
                LineEndXMm: primaryView.OriginXMm,
                LineEndYMm: primaryView.OriginYMm + 55.0,
                TargetXMm: primaryView.OriginXMm + 180.0,
                TargetYMm: primaryView.OriginYMm - 40.0));
            Assert.True(secRes.Success);

            // Sheet 2: Exploded Assembly (EXPLODE config) + Parts List BOM with auto-balloons
            var addSheet = await backend.ManageDraftSheetAsync(DraftSheetAction.Add, "Exploded");
            Assert.True(addSheet.Success);
            var s2Views = await backend.AddDrawingViewsAsync(new DrawingViewsRequest(
                asmPath, Scale: 1.0, IncludeIsometric: true, ConfigurationName: "EXPLODE",
                PrimaryView: "Isometric", SingleViewOnly: true, ShadedWithEdges: true));
            Assert.True(s2Views.Success);
            Assert.Single(await backend.ListDrawingViewsAsync());

            var bomRes = await backend.AddPartsListAsync(viewIndex: 1, autoBalloon: true);
            Assert.True(bomRes.Rows.Count >= 4, $"Expected >= 4 BOM rows (Spinner, Bearing, Screw, Nut), got {bomRes.Rows.Count}.");

            await backend.SaveDocumentAsync(dftPath);
            var pdfRes = await backend.ExportDrawingPdfAsync(pdfPath);
            Assert.True(File.Exists(pdfPath) && pdfRes.FileSizeBytes > 2000);
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
            LiveTestCleanup.DeleteDirectoryBestEffort(tmpDir);
        }
    }
}
