using CadMcp.Core.Engineering;
using Xunit;

namespace CadMcp.Tests;

public sealed class ThreadCatalogTests
{
    [Fact]
    public void IsoMetric_M8_Coarse_MatchesIso68_1()
    {
        var spec = ThreadCatalog.Resolve("M8");

        Assert.Equal(ThreadStandard.IsoMetric, spec.Standard);
        Assert.Equal("M8x1.25", spec.Designation);
        Assert.Equal(8.0, spec.MajorDiameterMm, 3);
        Assert.Equal(1.25, spec.PitchMm, 3);
        // ISO 68-1 M8x1.25: d2 = 7.188 mm, D1 = 6.647 mm, d3 = 6.466 mm, Tap drill = 6.75 mm (or 6.8 mm)
        Assert.Equal(7.1881, spec.PitchDiameterMm, 3);
        Assert.Equal(6.6468, spec.InternalMinorDiameterMm, 3);
        Assert.Equal(6.4664, spec.ExternalMinorDiameterMm, 3);
        Assert.Equal(6.75, spec.RecommendedTapDrillMm, 2);
    }

    [Fact]
    public void IsoMetric_M10x1_25_Fine_MatchesIso68_1()
    {
        var spec = ThreadCatalog.Resolve("M10x1.25");

        Assert.Equal("ISO Fine", spec.Series);
        Assert.Equal(10.0, spec.MajorDiameterMm, 3);
        Assert.Equal(1.25, spec.PitchMm, 3);
        Assert.Equal(9.1881, spec.PitchDiameterMm, 3);
        Assert.Equal(8.75, spec.RecommendedTapDrillMm, 2);
    }

    [Fact]
    public void AnsiUnified_Quarter20_UNC_MatchesAsmeB1_1()
    {
        var spec = ThreadCatalog.Resolve("1/4-20 UNC");

        Assert.Equal(ThreadStandard.AnsiUnified, spec.Standard);
        Assert.Equal("UNC", spec.Series);
        Assert.Equal(20.0, spec.ThreadsPerInch);
        Assert.Equal(6.35, spec.MajorDiameterMm, 3);   // 0.250" = 6.35 mm
        Assert.Equal(1.27, spec.PitchMm, 3);           // 25.4 / 20 = 1.27 mm
        // ASME B1.1 1/4-20 pitch diameter = 0.2175" = 5.5245 mm
        Assert.Equal(5.5251, spec.PitchDiameterMm, 2);
    }

    [Fact]
    public void AnsiUnified_Number10_32_UNF_MatchesAsmeB1_1()
    {
        var spec = ThreadCatalog.Resolve("#10-32 UNF");

        Assert.Equal(ThreadStandard.AnsiUnified, spec.Standard);
        Assert.Equal("UNF", spec.Series);
        Assert.Equal(32.0, spec.ThreadsPerInch);
        Assert.Equal(4.826, spec.MajorDiameterMm, 3); // 0.190" = 4.826 mm
    }

    [Theory]
    [InlineData("M10", false)]
    [InlineData("M10", true)]
    [InlineData("1/4-20 UNC", false)]
    [InlineData("3/8-16 UNC", true)]
    public void HelicalCutProfile_IsNonSelfIntersecting_AndBoundedByPitch(string designation, bool isInternal)
    {
        var spec = ThreadCatalog.Resolve(designation);
        var pts = ThreadCatalog.GenerateHelicalCutProfileMm(spec, isInternal, axialStartMm: 0);

        Assert.Equal(4, pts.Count);
        double minZ = pts.Min(p => p.Y);
        double maxZ = pts.Max(p => p.Y);
        Assert.True(maxZ - minZ < spec.PitchMm, "Cutter axial width must be strictly less than pitch to prevent self-intersection.");
        Assert.True(pts.All(p => p.X > 0), "All radial coordinates must stay strictly positive.");
    }
}
