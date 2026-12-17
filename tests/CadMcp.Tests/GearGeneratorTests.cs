using System.Reflection;
using CadMcp.Core.Engineering;
using CadMcp.Core.Models;
using CadMcp.Server.Tools;
using ModelContextProtocol.Server;
using Xunit;

namespace CadMcp.Tests;

public sealed class GearGeneratorTests
{
    [Fact]
    public void IsoMetric_SpurGear_20T_Mod2_MatchesIso53()
    {
        var req = new GearFeatureRequest(
            Standard: "ISO",
            Teeth: 20,
            ModuleOrDP: 2.0,
            FaceWidthMm: 15.0,
            PressureAngleDeg: 20.0,
            BoreDiameterMm: 12.0,
            IncludeKeyway: true);

        var spec = GearGenerator.Calculate(req);

        Assert.Equal(GearStandard.IsoMetricModule, spec.Standard);
        Assert.Equal(40.0, spec.PitchDiameterMm, 3);
        Assert.Equal(44.0, spec.TipDiameterMm, 3);
        Assert.Equal(35.0, spec.RootDiameterMm, 3);
        Assert.Equal(37.5877, spec.BaseDiameterMm, 3);
        Assert.Equal(2.0, spec.AddendumMm, 3);
        Assert.Equal(2.5, spec.DedendumMm, 3);
        Assert.Null(spec.HelicalLeadMm);
        Assert.Equal(4.0, spec.KeywayWidthMm); // DIN 6885 for 12mm bore
    }

    [Fact]
    public void AnsiAgma_SpurGear_24T_DP12_MatchesAgma2001()
    {
        var req = new GearFeatureRequest(
            Standard: "ANSI",
            Teeth: 24,
            ModuleOrDP: 12.0,
            FaceWidthMm: 12.7,
            PressureAngleDeg: 14.5);

        var spec = GearGenerator.Calculate(req);

        Assert.Equal(GearStandard.AnsiAgmaDiametralPitch, spec.Standard);
        // 24 teeth / 12 DP = 2.000 inches = 50.8 mm pitch diameter
        Assert.Equal(50.8, spec.PitchDiameterMm, 3);
        Assert.Equal(12.0, spec.DiametralPitch, 3);
    }

    [Fact]
    public void HelicalGear_ComputesTransverseModuleAndLead()
    {
        var req = new GearFeatureRequest(
            Standard: "ISO",
            Teeth: 24,
            ModuleOrDP: 2.0,
            FaceWidthMm: 20.0,
            PressureAngleDeg: 20.0,
            HelixAngleDeg: 20.0);

        var spec = GearGenerator.Calculate(req);
        double expectedMt = 2.0 / Math.Cos(20.0 * Math.PI / 180.0);
        double expectedPitch = 24 * expectedMt;
        double expectedLead = Math.PI * expectedPitch / Math.Tan(20.0 * Math.PI / 180.0);

        Assert.Equal(expectedMt, spec.TransverseModuleMm, 3);
        Assert.Equal(expectedPitch, spec.PitchDiameterMm, tolerance: 1e-3);
        Assert.NotNull(spec.HelicalLeadMm);
        Assert.Equal(expectedLead, spec.HelicalLeadMm!.Value, 2);
    }

    [Fact]
    public void InvoluteProfile_AllPointsWithinRootAndTipCircles()
    {
        var spec = GearGenerator.Calculate(new GearFeatureRequest("ISO", 18, 2.5, 12.0));
        var pts = GearGenerator.GenerateInvoluteProfileMm(spec, pointsPerFlank: 8);

        Assert.True(pts.Count > 18 * 16);
        double rRoot = spec.RootDiameterMm / 2.0 - 1e-3;
        double rTip = spec.TipDiameterMm / 2.0 + 1e-3;

        foreach (var p in pts)
        {
            double r = double.Hypot(p.X, p.Y);
            Assert.InRange(r, rRoot, rTip);
        }
    }

    [Fact]
    public void McpServerAssembly_ExposesExpectedToolCount()
    {
        var toolMethods = typeof(EngineeringTools).Assembly
            .GetTypes()
            .Where(t => t.GetCustomAttribute<McpServerToolTypeAttribute>() is not null)
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
            .Where(m => m.GetCustomAttribute<McpServerToolAttribute>() is not null)
            .ToList();

        Assert.True(toolMethods.Count >= 55, $"Expected at least 55 MCP tools, found {toolMethods.Count}.");
    }
}
