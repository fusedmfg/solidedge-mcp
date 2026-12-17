using CadMcp.Core.Engineering;
using CadMcp.Core.Models;
using CadMcp.Tests.ModelLibrary;
using Xunit;

namespace CadMcp.Tests;

public sealed class AuditHardeningTests
{
    [Theory]
    [InlineData("M0x0")]
    [InlineData("M8x0")]
    [InlineData("M2x5")]
    [InlineData("1/0-20")]
    [InlineData("1/4-0")]
    public void ThreadCatalog_RejectsDegenerateOrZeroDimensions(string badDesignation)
    {
        Assert.ThrowsAny<ArgumentException>(() => ThreadCatalog.Resolve(badDesignation));
    }

    [Fact]
    public void GearGenerator_RejectsUnknownStandardAndNegativeBacklash()
    {
        Assert.Throws<ArgumentException>(() =>
            GearGenerator.Calculate(new GearFeatureRequest("ASNI", 20, 2.0, 10.0)));

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            GearGenerator.Calculate(new GearFeatureRequest("ISO", 20, 2.0, 10.0, BacklashMm: -0.1)));

        Assert.Throws<ArgumentException>(() =>
            GearGenerator.Calculate(new GearFeatureRequest("ISO", 20, 2.0, 10.0, BacklashMm: 50.0)));
    }

    [Theory]
    [InlineData("999")]
    [InlineData("-1")]
    [InlineData("")]
    [InlineData("Diagonal")]
    public void EnumParser_ParseStrict_RejectsNumericAndUndefinedValues(string badValue)
    {
        Assert.Throws<ArgumentException>(() => EnumParser.ParseStrict<ExtrudeDirection>(badValue, "direction"));
    }

    [Fact]
    public void EnumParser_ParseStrict_AcceptsValidCaseInsensitiveNames()
    {
        Assert.Equal(ExtrudeDirection.Negative, EnumParser.ParseStrict<ExtrudeDirection>("negative", "direction"));
        Assert.Equal(CadExportFormat.Pdf, EnumParser.ParseStrict<CadExportFormat>("PDF", "format"));
    }

    [Fact]
    public async Task RecordingCadBackend_TopologyQueriesRespectFilters()
    {
        await using var backend = new RecordingCadBackend();
        await backend.CreateNewPartAsync();

        var planarFaces = await backend.QueryFacesAsync("Planar");
        Assert.NotEmpty(planarFaces);
        Assert.All(planarFaces, f => Assert.Equal("Planar", f.GeometryForm));

        var circleEdges = await backend.QueryEdgesAsync("Circle");
        Assert.Single(circleEdges);
        Assert.Equal("Circle", circleEdges[0].GeometryForm);

        var longLines = await backend.QueryEdgesAsync("Line", minLengthMm: 110.0);
        Assert.Equal(2, longLines.Count);
        Assert.All(longLines, e => Assert.True(e.ApproxLengthMm >= 110.0));
    }
}
