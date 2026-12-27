using System.Text.Json;
using CadMcp.Core.Models;
using CadMcp.SolidEdge;
using CadMcp.Tests.ModelLibrary;
using Xunit;

namespace CadMcp.Tests;

[Collection("SolidEdgeLive")]
public sealed class PlaneReferenceTests
{
    [Theory]
    [InlineData("TopXY", StandardPlane.TopXY)]
    [InlineData("topxy", StandardPlane.TopXY)]
    [InlineData("RightYZ", StandardPlane.RightYZ)]
    [InlineData("FrontXZ", StandardPlane.FrontXZ)]
    public void Parse_StandardPlanes_Succeeds(string input, StandardPlane expected)
    {
        var parsed = PlaneReference.Parse(input);
        Assert.Equal(PlaneReferenceKind.Standard, parsed.Kind);
        Assert.Equal(expected, parsed.Standard);
        Assert.Equal(expected.ToString(), parsed.ToString());
    }

    [Fact]
    public void Default_PlaneReference_IsTopXY()
    {
        PlaneReference def = default;
        Assert.Equal(PlaneReferenceKind.Standard, def.Kind);
        Assert.Equal(StandardPlane.TopXY, def.Standard);
        Assert.Equal("TopXY", def.ToString());
    }

    [Theory]
    [InlineData("Datum:FlangeMount", "FlangeMount")]
    [InlineData("datum:RefPlane_4", "RefPlane_4")]
    [InlineData("DATUM:4", "4")]
    public void Parse_DatumPlane_Succeeds(string input, string expectedName)
    {
        var parsed = PlaneReference.Parse(input);
        Assert.Equal(PlaneReferenceKind.Datum, parsed.Kind);
        Assert.Equal(expectedName, parsed.DatumName);
        Assert.Equal($"Datum:{expectedName}", parsed.ToString());
    }

    [Theory]
    [InlineData("Face:1", 1)]
    [InlineData("face:6", 6)]
    [InlineData("FACE: 12", 12)]
    public void Parse_FacePlane_Succeeds(string input, int expectedIndex)
    {
        var parsed = PlaneReference.Parse(input);
        Assert.Equal(PlaneReferenceKind.Face, parsed.Kind);
        Assert.Equal(expectedIndex, parsed.FaceIndex);
        Assert.Equal($"Face:{expectedIndex}", parsed.ToString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("InvalidPlane")]
    [InlineData("Datum:")]
    [InlineData("Datum:   ")]
    [InlineData("Face:0")]
    [InlineData("Face:-3")]
    [InlineData("Face:abc")]
    public void Parse_InvalidInput_ThrowsArgumentException(string input)
    {
        Assert.Throws<ArgumentException>(() => PlaneReference.Parse(input));
    }

    [Fact]
    public void ImplicitConversion_FromStandardPlane_Works()
    {
        PlaneReference p = StandardPlane.FrontXZ;
        Assert.Equal(PlaneReferenceKind.Standard, p.Kind);
        Assert.Equal(StandardPlane.FrontXZ, p.Standard);
    }

    /// <summary>
    /// Opt-in live Solid Edge 2026 verification of:
    /// 1. Named Datum plane creation + sketching via "Datum:&lt;name&gt;"
    /// 2. Planar B-rep face sketching via "Face:&lt;index&gt;"
    /// 3. Diagonal sweep via RefPlanes.AddNormalToCurve
    /// 4. Non-blank View.SaveAsImage viewport capture
    /// </summary>
    [Fact]
    public async Task LiveSolidEdge_DatumFacePlanes_DiagonalSweep_And_ViewportCapture()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("SOLIDEDGE_LIVE_TESTS"), "1", StringComparison.Ordinal))
            return;

        await using var backend = new SolidEdgeBackend();
        await backend.ConnectAsync(launchIfNotRunning: true, visible: true);
        var rig = new McpToolRig(backend);

        // 1. Base box + named Datum plane + planar Face boss + non-blank PNG capture
        try
        {
            await rig.Session.NewPartAsync();
            await rig.Modeling.ExtrudeBoxAsync(40, 40, 20, plane: "TopXY");

            // Create a named datum plane 10 mm above TopXY and extrude a boss on it
            await rig.Advanced.CreateDatumPlaneAsync("TopXY", offsetMm: 10.0, name: "MidDatum");
            await rig.Modeling.ExtrudeCylinderAsync(diameterMm: 16, heightMm: 15, plane: "Datum:MidDatum");

            // Query planar faces and find the highest horizontal planar face (top of box or MidDatum boss)
            var bboxBeforeFaceBoss = await backend.GetBoundingBoxAsync();
            string facesJson = await rig.Advanced.QueryFacesAsync("Planar");
            var faces = JsonSerializer.Deserialize<List<FaceTopologyInfo>>(facesJson, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
            var topFace = faces
                .Where(f => Math.Abs(f.MaxMm.Z - f.MinMm.Z) < 0.1)
                .OrderByDescending(f => f.MaxMm.Z)
                .First();

            // Extrude a boss directly on "Face:<index>"
            await rig.Modeling.ExtrudeCylinderAsync(diameterMm: 8, heightMm: 12, plane: $"Face:{topFace.Index}", centerXMm: 0, centerYMm: 0);

            var bbox = await backend.GetBoundingBoxAsync();
            Assert.True(bbox.MaxMm.Z >= bboxBeforeFaceBoss.MaxMm.Z + 11.9,
                $"Expected Z to increase by 12 mm from Face:{topFace.Index} boss (before={bboxBeforeFaceBoss.MaxMm.Z}, after={bbox.MaxMm.Z}).");

            // Capture viewport PNG and verify it is a real rendered image (well above blank 4,345-byte white PNG)
            string pngPath = Path.Combine(Path.GetTempPath(), "solidedge-mcp-live-verify", "datum_face_boss.png");
            await rig.Interop.SetCameraAsync("Isometric");
            var shot = await backend.CaptureViewportAsync(pngPath);
            Assert.True(File.Exists(shot.OutputPath));
            Assert.True(shot.FileSizeBytes > 8000, $"Expected rendered PNG > 8 KB (blank white is ~4.3 KB), got {shot.FileSizeBytes} bytes.");
        }
        finally
        {
            try { await rig.Session.CloseDocumentAsync(saveChanges: false, forceDiscard: true); } catch { }
        }

        // 2. Diagonal sweep path using RefPlanes.AddNormalToCurve
        try
        {
            await rig.Session.NewPartAsync();
            var diagPath = new List<Point2D> { new(0, 0), new(30, 30), new(60, 30) };
            await rig.Advanced.SweepProfileAsync(JsonSerializer.Serialize(diagPath), sectionDiameterMm: 10.0, pathPlane: "FrontXZ");

            var mass = await backend.GetMassPropertiesAsync();
            Assert.True(mass.VolumeCubicMm > 3500, $"Expected positive swept solid volume > 3500 mm³, got {mass.VolumeCubicMm} mm³.");
        }
        finally
        {
            try { await rig.Session.CloseDocumentAsync(saveChanges: false, forceDiscard: true); } catch { }
        }

        // 3. Regression: Obround slot cutout removes ONLY interior (~1,303 mm³), NOT the entire plate!
        try
        {
            await rig.Session.NewPartAsync();
            await rig.Modeling.ExtrudeBoxAsync(100, 60, 10, plane: "TopXY");
            await rig.Advanced.ExtrudeSlotAsync(-5, 0, 5, 0, slotWidthMm: 8, depthMm: 12, plane: "TopXY", planeOffsetMm: 10, direction: "Negative", isCutout: true);

            var mass = await backend.GetMassPropertiesAsync();
            // Plate = 60,000 mm³; slot = (10*8 + pi*4^2)*10 = 1,302.65 mm³ => expected ~58,697 mm³
            Assert.InRange(mass.VolumeCubicMm, 58000, 59200);

            // Regression: non-intersecting cutout must throw igFeatureFailed rather than silently returning Success=true
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                rig.Modeling.ExtrudeCylinderAsync(diameterMm: 10, heightMm: 5, plane: "TopXY", centerXMm: 200, centerYMm: 200, planeOffsetMm: 50, isCutout: true));

            // Regression: CW closed B-spline cutout must normalize to CCW and remove ONLY the interior (~300-450 mm³), not the plate
            var cwSpline = new[]
            {
                new Point2D(25, 10),
                new Point2D(35, 0),
                new Point2D(25, -10),
                new Point2D(15, 0)
            };
            double beforeSplineVol = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
            await rig.Advanced.ExtrudeSplineAsync(JsonSerializer.Serialize(cwSpline), depthMm: 12, plane: "TopXY", planeOffsetMm: 10, direction: "Negative", isCutout: true);
            double afterSplineVol = (await backend.GetMassPropertiesAsync()).VolumeCubicMm;
            double removedSplineVol = beforeSplineVol - afterSplineVol;
            Assert.InRange(removedSplineVol, 1500, 4500);
        }
        finally
        {
            try { await rig.Session.CloseDocumentAsync(saveChanges: false, forceDiscard: true); } catch { }
        }

        // 4. Regression: AddSheetMetalTabAsync applies its thicknessMm override to Material_Thickness
        try
        {
            await backend.CreateNewSheetMetalAsync(thicknessMm: 1.5, bendRadiusMm: 1.5);
            await backend.AddSheetMetalTabAsync(widthMm: 50, depthMm: 40, thicknessMm: 3.0);
            var smBbox = await backend.GetBoundingBoxAsync();
            Assert.InRange(smBbox.SizeZMm, 2.9, 3.1);
        }
        finally
        {
            try { await rig.Session.CloseDocumentAsync(saveChanges: false, forceDiscard: true); } catch { }
        }
    }
}
