using System.Reflection;
using CadMcp.Core.Models;
using CadMcp.Server.Tools;
using CadMcp.Tests.ModelLibrary;
using ModelContextProtocol.Server;
using Xunit;

namespace CadMcp.Tests;

[Collection("SolidEdgeLive")]
public sealed class Tier7Issue4Tests
{
    private static bool IsLiveEnabled =>
        string.Equals(Environment.GetEnvironmentVariable("SOLIDEDGE_LIVE_TESTS"), "1", StringComparison.Ordinal);

    // =========================================================================
    // Headless Unit Tests (always run)
    // =========================================================================

    [Fact]
    public void ServerAssembly_ExposesAllExpectedTier7Issue4Tools()
    {
        var toolNames = typeof(PartFamilyTools).Assembly
            .GetTypes()
            .Where(t => t.GetCustomAttribute<McpServerToolTypeAttribute>() is not null)
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
            .Select(m => m.GetCustomAttribute<McpServerToolAttribute>()?.Name)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .ToHashSet(StringComparer.Ordinal);

        string[] expected =
        [
            "cad_manage_part_family",
            "cad_manage_part_configuration",
            "cad_get_adjustable_part",
            "cad_set_adjustable_part",
            "cad_manage_divided_part",
            "cad_save_mirror_part",
            "cad_insert_copied_part",
            "cad_list_copied_parts",
            "cad_manage_copied_part",
            "cad_pattern_part"
        ];

        foreach (string name in expected)
            Assert.Contains(name, toolNames);

        Assert.True(toolNames.Count >= 216, $"Expected at least 216 MCP tools, found {toolNames.Count}.");
    }

    [Theory]
    [InlineData("List", PartFamilyAction.List)]
    [InlineData("add", PartFamilyAction.Add)]
    [InlineData("Copy", PartFamilyAction.Copy)]
    [InlineData("apply", PartFamilyAction.Apply)]
    [InlineData("Populate", PartFamilyAction.Populate)]
    [InlineData("rename", PartFamilyAction.Rename)]
    [InlineData("DELETE", PartFamilyAction.Delete)]
    [InlineData("AddFamilyVariable", PartFamilyAction.AddFamilyVariable)]
    [InlineData("RemoveFamilyVariable", PartFamilyAction.RemoveFamilyVariable)]
    [InlineData("SetVariableOverride", PartFamilyAction.SetVariableOverride)]
    [InlineData("SuppressFeature", PartFamilyAction.SuppressFeature)]
    [InlineData("UnsuppressFeature", PartFamilyAction.UnsuppressFeature)]
    [InlineData("SetMaterial", PartFamilyAction.SetMaterial)]
    public void EnumParser_PartFamilyAction_Valid(string raw, PartFamilyAction expected) =>
        Assert.Equal(expected, EnumParser.ParseStrict<PartFamilyAction>(raw, "action"));

    [Theory]
    [InlineData("List", PartConfigAction.List)]
    [InlineData("add", PartConfigAction.Add)]
    [InlineData("Apply", PartConfigAction.Apply)]
    [InlineData("update", PartConfigAction.Update)]
    [InlineData("Rename", PartConfigAction.Rename)]
    [InlineData("Delete", PartConfigAction.Delete)]
    [InlineData("TakeSnapshot", PartConfigAction.TakeSnapshot)]
    [InlineData("RestoreSnapshot", PartConfigAction.RestoreSnapshot)]
    public void EnumParser_PartConfigAction_Valid(string raw, PartConfigAction expected) =>
        Assert.Equal(expected, EnumParser.ParseStrict<PartConfigAction>(raw, "action"));

    [Theory]
    [InlineData("List", DividedPartAction.List)]
    [InlineData("Add", DividedPartAction.Add)]
    [InlineData("Populate", DividedPartAction.Populate)]
    [InlineData("PopulateAll", DividedPartAction.PopulateAll)]
    [InlineData("Delete", DividedPartAction.Delete)]
    public void EnumParser_DividedPartAction_Valid(string raw, DividedPartAction expected) =>
        Assert.Equal(expected, EnumParser.ParseStrict<DividedPartAction>(raw, "action"));

    [Theory]
    [InlineData("Update", CopiedPartAction.Update)]
    [InlineData("SetScale", CopiedPartAction.SetScale)]
    [InlineData("BreakLinks", CopiedPartAction.BreakLinks)]
    [InlineData("Delete", CopiedPartAction.Delete)]
    public void EnumParser_CopiedPartAction_Valid(string raw, CopiedPartAction expected) =>
        Assert.Equal(expected, EnumParser.ParseStrict<CopiedPartAction>(raw, "action"));

    [Theory]
    [InlineData("Rectangular", PatternPartMode.Rectangular)]
    [InlineData("circular", PatternPartMode.Circular)]
    public void EnumParser_PatternPartMode_Valid(string raw, PatternPartMode expected) =>
        Assert.Equal(expected, EnumParser.ParseStrict<PatternPartMode>(raw, "mode"));

    [Fact]
    public void EnumParser_Tier7Issue4_RejectsInvalidValues()
    {
        Assert.Throws<ArgumentException>(() => EnumParser.ParseStrict<PartFamilyAction>("Clone", "action"));
        Assert.Throws<ArgumentException>(() => EnumParser.ParseStrict<PartConfigAction>("Save", "action"));
        Assert.Throws<ArgumentException>(() => EnumParser.ParseStrict<DividedPartAction>("Split", "action"));
        Assert.Throws<ArgumentException>(() => EnumParser.ParseStrict<CopiedPartAction>("Mirror", "action"));
        Assert.Throws<ArgumentException>(() => EnumParser.ParseStrict<PatternPartMode>("Curve", "mode"));
    }

    [Fact]
    public async Task SolidEdgeBackend_Tier7Issue4_RejectsInvalidBoundaryInputsBeforeCom()
    {
        await using var backend = LiveTestBackendFactory.Create();

        // Part Family
        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.ManagePartFamilyAsync(null!));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.ManagePartFamilyAsync(new PartFamilyRequest((PartFamilyAction)99)));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.ManagePartFamilyAsync(new PartFamilyRequest(PartFamilyAction.Add, MemberName: "  ")));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.ManagePartFamilyAsync(new PartFamilyRequest(PartFamilyAction.Copy, MemberName: "A", NewMemberName: "a")));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.ManagePartFamilyAsync(new PartFamilyRequest(PartFamilyAction.Rename, MemberName: "A", NewMemberName: "")));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.ManagePartFamilyAsync(new PartFamilyRequest(PartFamilyAction.AddFamilyVariable, VariableName: "")));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.ManagePartFamilyAsync(new PartFamilyRequest(PartFamilyAction.SetVariableOverride, MemberName: "A", VariableName: "L", VariableValue: double.NaN)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.ManagePartFamilyAsync(new PartFamilyRequest(PartFamilyAction.SetVariableOverride, MemberName: "A", VariableName: "L", VariableValue: null)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.ManagePartFamilyAsync(new PartFamilyRequest(PartFamilyAction.SetVariableOverride, MemberName: "A", VariableName: "L", VariableValue: double.PositiveInfinity)));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.ManagePartFamilyAsync(new PartFamilyRequest(PartFamilyAction.SuppressFeature, MemberName: "A", FeatureName: "")));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.ManagePartFamilyAsync(new PartFamilyRequest(PartFamilyAction.SetMaterial, MemberName: "A", MaterialName: "")));

        // Part Configurations
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.ManagePartConfigurationAsync((PartConfigAction)99));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.ManagePartConfigurationAsync(PartConfigAction.Add, name: ""));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.ManagePartConfigurationAsync(PartConfigAction.Rename, name: "C1", newName: "c1"));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.ManagePartConfigurationAsync(PartConfigAction.Rename, name: "C1", newName: " "));

        // Adjustable Part
        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.SetAdjustablePartAsync(null!));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.SetAdjustablePartAsync(new SetAdjustablePartRequest()));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.SetAdjustablePartAsync(new SetAdjustablePartRequest([new AdjustableVariableEntry("")])));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.SetAdjustablePartAsync(new SetAdjustablePartRequest([null!])));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.SetAdjustablePartAsync(new SetAdjustablePartRequest([new AdjustableVariableEntry("H"), new AdjustableVariableEntry("h")])));

        // Divided Parts
        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.ManageDividedPartAsync(null!));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.ManageDividedPartAsync(new DividedPartRequest((DividedPartAction)99)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.ManageDividedPartAsync(new DividedPartRequest(DividedPartAction.List, PlaneOffsetMm: double.PositiveInfinity)));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.ManageDividedPartAsync(new DividedPartRequest(DividedPartAction.Add, OutputPath: "")));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.ManageDividedPartAsync(new DividedPartRequest(DividedPartAction.Populate, DividedPartIndex: 0)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.ManageDividedPartAsync(new DividedPartRequest(DividedPartAction.Delete, DividedPartIndex: null)));

        // Mirror Part
        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.SaveMirrorPartAsync(null!));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.SaveMirrorPartAsync(new SaveMirrorPartRequest("")));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.SaveMirrorPartAsync(new SaveMirrorPartRequest("C:\\tmp\\m.par", PlaneOffsetMm: double.NaN)));

        // Insert / Manage Copied Part
        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.InsertCopiedPartAsync(null!));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.InsertCopiedPartAsync(new InsertCopiedPartRequest("")));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.InsertCopiedPartAsync(new InsertCopiedPartRequest("C:\\tmp\\s.par", ScaleX: 0)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.InsertCopiedPartAsync(new InsertCopiedPartRequest("C:\\tmp\\s.par", ScaleY: double.NaN)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.InsertCopiedPartAsync(new InsertCopiedPartRequest("C:\\tmp\\s.par", MirrorPlaneOffsetMm: double.NegativeInfinity)));
        await Assert.ThrowsAsync<FileNotFoundException>(() => backend.InsertCopiedPartAsync(new InsertCopiedPartRequest(Path.Combine(Path.GetTempPath(), $"does_not_exist_{Guid.NewGuid():N}.par"))));

        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.ManageCopiedPartAsync(null!));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.ManageCopiedPartAsync(new ManageCopiedPartRequest((CopiedPartAction)99, "1")));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.ManageCopiedPartAsync(new ManageCopiedPartRequest(CopiedPartAction.Update, "")));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.ManageCopiedPartAsync(new ManageCopiedPartRequest(CopiedPartAction.Update, "1", ModelIndex: 0)));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.ManageCopiedPartAsync(new ManageCopiedPartRequest(CopiedPartAction.SetScale, "1", ScaleX: 2.0)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.ManageCopiedPartAsync(new ManageCopiedPartRequest(CopiedPartAction.SetScale, "1", 1, -1, 1)));

        // Pattern Part
        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.PatternPartAsync(null!));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.PatternPartAsync(new PatternPartRequest((PatternPartMode)99)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.PatternPartAsync(new PatternPartRequest(PatternPartMode.Rectangular, PlaneOffsetMm: double.NaN)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.PatternPartAsync(new PatternPartRequest(PatternPartMode.Rectangular, CountX: 1, CountY: 1)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.PatternPartAsync(new PatternPartRequest(PatternPartMode.Rectangular, CountX: 2, SpacingXMm: 0)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.PatternPartAsync(new PatternPartRequest(PatternPartMode.Circular, CircularCount: 1)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.PatternPartAsync(new PatternPartRequest(PatternPartMode.Circular, AxisCenterMm: new Point2D(double.NaN, 0))));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.PatternPartAsync(new PatternPartRequest(PatternPartMode.Circular, RadiusMm: 0)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.PatternPartAsync(new PatternPartRequest(PatternPartMode.Circular, TotalAngleDeg: 0)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.PatternPartAsync(new PatternPartRequest(PatternPartMode.Circular, TotalAngleDeg: 400)));
    }

    [Fact]
    public async Task RecordingCadBackend_Tier7Issue4_RecordsAllCalls()
    {
        await using var backend = new RecordingCadBackend();
        await backend.CreateNewPartAsync();

        await backend.ManagePartFamilyAsync(new PartFamilyRequest(PartFamilyAction.Add, MemberName: "Small"));
        await backend.ManagePartConfigurationAsync(PartConfigAction.Add, "ConfigA");
        await backend.GetAdjustablePartAsync();
        await backend.SetAdjustablePartAsync(new SetAdjustablePartRequest([new AdjustableVariableEntry("H", "Height")], AdjustToFit: true));
        await backend.ManageDividedPartAsync(new DividedPartRequest(DividedPartAction.List));
        await backend.SaveMirrorPartAsync(new SaveMirrorPartRequest("mirror.par"));
        await backend.InsertCopiedPartAsync(new InsertCopiedPartRequest("src.par", FamilyOfPartsMember: "Tall"));
        await backend.ListCopiedPartsAsync();
        await backend.ManageCopiedPartAsync(new ManageCopiedPartRequest(CopiedPartAction.BreakLinks, "1"));
        await backend.PatternPartAsync(new PatternPartRequest(PatternPartMode.Rectangular, CountX: 2, CountY: 2));

        Assert.Contains(backend.CallLog, c => c.StartsWith("ManagePartFamily(Add", StringComparison.Ordinal));
        Assert.Contains(backend.CallLog, c => c.StartsWith("ManagePartConfiguration(Add", StringComparison.Ordinal));
        Assert.Contains("GetAdjustablePart()", backend.CallLog);
        Assert.Contains(backend.CallLog, c => c.StartsWith("SetAdjustablePart(", StringComparison.Ordinal));
        Assert.Contains(backend.CallLog, c => c.StartsWith("ManageDividedPart(List", StringComparison.Ordinal));
        Assert.Contains(backend.CallLog, c => c.StartsWith("SaveMirrorPart(", StringComparison.Ordinal));
        Assert.Contains(backend.CallLog, c => c.StartsWith("InsertCopiedPart(", StringComparison.Ordinal));
        Assert.Contains("ListCopiedParts()", backend.CallLog);
        Assert.Contains(backend.CallLog, c => c.StartsWith("ManageCopiedPart(BreakLinks", StringComparison.Ordinal));
        Assert.Contains("PatternPart(Rectangular)", backend.CallLog);
    }

    // =========================================================================
    // Live Solid Edge 2026 Integration Tests (SOLIDEDGE_LIVE_TESTS=1)
    // =========================================================================

    [Fact]
    public async Task LiveSolidEdge_Tier7_PartFamily_VariablesSuppressionApplyPopulateAndDelete()
    {
        if (!IsLiveEnabled) return;

        string tmpDir = Path.Combine(Path.GetTempPath(), $"se_t7_family_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);

        await using var backend = LiveTestBackendFactory.Create();
        await backend.ConnectAsync(launchIfNotRunning: true, visible: true);
        try
        {
            await backend.CreateNewPartAsync();
            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(50, 30, 20));
            var cutRes = await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(10, 25, IsCutout: true));
            Assert.True(cutRes.Success);
            string cutFeature = cutRes.FeatureName!;

            string masterPath = Path.Combine(tmpDir, "FamilyMaster.par");
            await backend.SaveDocumentAsync(masterPath);

            var addedSmall = await backend.ManagePartFamilyAsync(new PartFamilyRequest(PartFamilyAction.Add, MemberName: "Small", Description: "No hole, 20mm"));
            Assert.True(addedSmall.IsMaster);
            var initialSmall = Assert.Single(addedSmall.Members, m => m.Name == "Small");
            Assert.Equal("No hole, 20mm", initialSmall.Description);

            await backend.ManagePartFamilyAsync(new PartFamilyRequest(PartFamilyAction.Add, MemberName: "Large"));
            var copied = await backend.ManagePartFamilyAsync(new PartFamilyRequest(PartFamilyAction.Copy, MemberName: "Large", NewMemberName: "ExtraLarge"));
            Assert.Contains(copied.Members, m => m.Name == "ExtraLarge");

            // Add & remove a temporary family variable
            await backend.AddVariableAsync("TempFamVar", "10 mm");
            var addedVar = await backend.ManagePartFamilyAsync(new PartFamilyRequest(PartFamilyAction.AddFamilyVariable, VariableName: "TempFamVar"));
            Assert.Contains(addedVar.FamilyVariables, v => string.Equals(v, "TempFamVar", StringComparison.OrdinalIgnoreCase));
            var removedVar = await backend.ManagePartFamilyAsync(new PartFamilyRequest(PartFamilyAction.RemoveFamilyVariable, VariableName: "TempFamVar"));
            Assert.DoesNotContain(removedVar.FamilyVariables, v => string.Equals(v, "TempFamVar", StringComparison.OrdinalIgnoreCase));

            // Override extrusion depth dimension variable (DisplayName from Solid Edge)
            const string depthVar = "ExtrudedProtrusion_1_FiniteDepth";
            var ovrSmall = await backend.ManagePartFamilyAsync(new PartFamilyRequest(PartFamilyAction.SetVariableOverride, MemberName: "Small", VariableName: depthVar, VariableValue: 20.0));
            Assert.Contains(ovrSmall.FamilyVariables, v => string.Equals(v, depthVar, StringComparison.OrdinalIgnoreCase));
            await backend.ManagePartFamilyAsync(new PartFamilyRequest(PartFamilyAction.SetVariableOverride, MemberName: "Large", VariableName: depthVar, VariableValue: 40.0));

            // Suppress the cutout on Small only
            var supRes = await backend.ManagePartFamilyAsync(new PartFamilyRequest(PartFamilyAction.SuppressFeature, MemberName: "Small", FeatureName: cutFeature));
            var smallMember = Assert.Single(supRes.Members, m => m.Name == "Small");
            Assert.Contains(smallMember.SuppressedFeatures, f => string.Equals(f, cutFeature, StringComparison.OrdinalIgnoreCase));

            // Apply Small -> 50*30*20 = 30,000 mm³
            await backend.ManagePartFamilyAsync(new PartFamilyRequest(PartFamilyAction.Apply, MemberName: "Small"));
            var smallMass = await backend.GetMassPropertiesAsync();
            Assert.InRange(smallMass.VolumeCubicMm, 29900, 30100);

            // Unsuppress cutout on Small -> volume drops by pi*5^2*20 ≈ 1570.8 mm³, then re-suppress for Populate check
            var unsupRes = await backend.ManagePartFamilyAsync(new PartFamilyRequest(PartFamilyAction.UnsuppressFeature, MemberName: "Small", FeatureName: cutFeature));
            Assert.DoesNotContain(Assert.Single(unsupRes.Members, m => m.Name == "Small").SuppressedFeatures, f => string.Equals(f, cutFeature, StringComparison.OrdinalIgnoreCase));
            await backend.ManagePartFamilyAsync(new PartFamilyRequest(PartFamilyAction.Apply, MemberName: "Small"));
            var unsupMass = await backend.GetMassPropertiesAsync();
            Assert.InRange(unsupMass.VolumeCubicMm, 28300, 28550);
            await backend.ManagePartFamilyAsync(new PartFamilyRequest(PartFamilyAction.SuppressFeature, MemberName: "Small", FeatureName: cutFeature));

            // Apply Large -> 50*30*40 - pi*5^2*25 ≈ 58,036.5 mm³
            await backend.ManagePartFamilyAsync(new PartFamilyRequest(PartFamilyAction.Apply, MemberName: "Large"));
            var largeMass = await backend.GetMassPropertiesAsync();
            Assert.InRange(largeMass.VolumeCubicMm, 57900, 58200);

            // Populate Small to disk and verify output file + volume + post-populate SetMaterial
            string smallPath = Path.Combine(tmpDir, "FamilyMember_Small.par");
            var popRes = await backend.ManagePartFamilyAsync(new PartFamilyRequest(PartFamilyAction.Populate, MemberName: "Small", OutputPath: smallPath));
            Assert.True(File.Exists(smallPath));
            Assert.True(new FileInfo(smallPath).Length > 10_000);
            var popSmall = Assert.Single(popRes.Members, m => m.Name == "Small");
            Assert.Equal("UpToDate", popSmall.Status);

            var matCatalog = await backend.ListMaterialsAsync();
            string? matName = matCatalog.Materials.FirstOrDefault(m => string.Equals(m, "Steel", StringComparison.OrdinalIgnoreCase))
                ?? matCatalog.Materials.FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(matName))
            {
                var matRes = await backend.ManagePartFamilyAsync(new PartFamilyRequest(PartFamilyAction.SetMaterial, MemberName: "Small", MaterialName: matName));
                Assert.Equal(matName, Assert.Single(matRes.Members, m => m.Name == "Small").Material, ignoreCase: true);
            }

            // Rename & Delete ExtraLarge
            var renamed = await backend.ManagePartFamilyAsync(new PartFamilyRequest(PartFamilyAction.Rename, MemberName: "ExtraLarge", NewMemberName: "XL"));
            Assert.Contains(renamed.Members, m => m.Name == "XL");
            Assert.DoesNotContain(renamed.Members, m => m.Name == "ExtraLarge");

            var deleted = await backend.ManagePartFamilyAsync(new PartFamilyRequest(PartFamilyAction.Delete, MemberName: "XL"));
            Assert.DoesNotContain(deleted.Members, m => m.Name == "XL");

            // Open populated member and verify its geometry
            await backend.CloseDocumentAsync(saveChanges: false, forceDiscard: true);
            await backend.OpenDocumentAsync(smallPath);
            var openedSmallMass = await backend.GetMassPropertiesAsync();
            Assert.InRange(openedSmallMass.VolumeCubicMm, 29900, 30100);
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
            LiveTestCleanup.DeleteDirectoryBestEffort(tmpDir);
        }
    }

    [Fact]
    public async Task LiveSolidEdge_Tier7_PartConfigurations_FullLifecycle()
    {
        if (!IsLiveEnabled) return;

        await using var backend = LiveTestBackendFactory.Create();
        await backend.ConnectAsync(launchIfNotRunning: true, visible: true);
        try
        {
            await backend.CreateNewPartAsync();
            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(40, 40, 20));

            var initial = await backend.ManagePartConfigurationAsync(PartConfigAction.List);
            Assert.Contains("Default", initial.Configurations);

            var added = await backend.ManagePartConfigurationAsync(PartConfigAction.Add, "ConfigA");
            Assert.Contains("ConfigA", added.Configurations);
            await backend.ManagePartConfigurationAsync(PartConfigAction.Add, "ConfigB");
            await backend.ManagePartConfigurationAsync(PartConfigAction.Apply, "ConfigA");
            await backend.ManagePartConfigurationAsync(PartConfigAction.Update, "ConfigA");

            var renamed = await backend.ManagePartConfigurationAsync(PartConfigAction.Rename, "ConfigB", "ConfigB2");
            Assert.Contains("ConfigB2", renamed.Configurations);
            Assert.DoesNotContain("ConfigB", renamed.Configurations);

            var snap = await backend.ManagePartConfigurationAsync(PartConfigAction.TakeSnapshot);
            Assert.Contains(snap.Configurations, c => c.Contains("Snapshot", StringComparison.OrdinalIgnoreCase));
            await backend.ManagePartConfigurationAsync(PartConfigAction.RestoreSnapshot);

            var deleted = await backend.ManagePartConfigurationAsync(PartConfigAction.Delete, "ConfigB2");
            Assert.DoesNotContain("ConfigB2", deleted.Configurations);
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
        }
    }

    [Fact]
    public async Task LiveSolidEdge_Tier7_AdjustablePart_SetGetAdjustToFitAndClear()
    {
        if (!IsLiveEnabled) return;

        await using var backend = LiveTestBackendFactory.Create();
        await backend.ConnectAsync(launchIfNotRunning: true, visible: true);
        try
        {
            await backend.CreateNewPartAsync();
            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(40, 20, 15));
            await backend.AddVariableAsync("AdjHeight", "15 mm");
            await backend.AddVariableAsync("AdjWidth", "40 mm");

            var before = await backend.GetAdjustablePartAsync();
            Assert.False(before.IsAdjustablePart);
            Assert.Empty(before.Variables);

            var updated = await backend.SetAdjustablePartAsync(new SetAdjustablePartRequest(
                [
                    new AdjustableVariableEntry("AdjHeight", "Height adjustment"),
                    new AdjustableVariableEntry("AdjWidth", "Width adjustment")
                ],
                AdjustToFit: true));
            Assert.True(updated.IsAdjustablePart);
            Assert.True(updated.AdjustToFit);
            Assert.Equal(2, updated.Variables.Count);
            Assert.Contains(updated.Variables, v => v.DisplayName == "AdjHeight" && v.Note == "Height adjustment");
            Assert.Contains(updated.Variables, v => v.DisplayName == "AdjWidth" && v.Note == "Width adjustment");

            var readBack = await backend.GetAdjustablePartAsync();
            Assert.True(readBack.IsAdjustablePart);
            Assert.True(readBack.AdjustToFit);
            Assert.Equal(2, readBack.Variables.Count);

            var cleared = await backend.SetAdjustablePartAsync(new SetAdjustablePartRequest(ClearAll: true, AdjustToFit: false));
            Assert.False(cleared.IsAdjustablePart);
            Assert.False(cleared.AdjustToFit);
            Assert.Empty(cleared.Variables);
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
        }
    }

    [Fact]
    public async Task LiveSolidEdge_Tier7_DividedParts_AddPopulateAndDelete()
    {
        if (!IsLiveEnabled) return;

        string tmpDir = Path.Combine(Path.GetTempPath(), $"se_t7_divided_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);

        await using var backend = LiveTestBackendFactory.Create();
        await backend.ConnectAsync(launchIfNotRunning: true, visible: true);
        try
        {
            await backend.CreateNewPartAsync();
            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(50, 30, 20)); // 30,000 mm³
            string masterPath = Path.Combine(tmpDir, "DividedMaster.par");
            await backend.SaveDocumentAsync(masterPath);

            string halfA = Path.Combine(tmpDir, "HalfA.par");
            string halfB = Path.Combine(tmpDir, "HalfB.par");

            var add1 = await backend.ManageDividedPartAsync(new DividedPartRequest(
                DividedPartAction.Add,
                PlaneReference.Parse("RightYZ"),
                OutputPath: halfA,
                Populate: true));
            Assert.True(File.Exists(halfA));
            Assert.True(new FileInfo(halfA).Length > 10_000);
            Assert.Contains(add1.Items, i => i.IsRemainder);
            Assert.Contains(add1.Items, i => !i.IsRemainder && i.Status == "UpToDate");

            var add2 = await backend.ManageDividedPartAsync(new DividedPartRequest(
                DividedPartAction.Add,
                PlaneReference.Parse("RightYZ"),
                ReverseCutDirection: true,
                OutputPath: halfB));
            Assert.Equal(3, add2.Items.Count); // 2 explicit + 1 trailing remainder

            var popSingle = await backend.ManageDividedPartAsync(new DividedPartRequest(DividedPartAction.Populate, DividedPartIndex: 2));
            Assert.True(File.Exists(halfB));
            Assert.True(new FileInfo(halfB).Length > 10_000);
            Assert.Equal("UpToDate", Assert.Single(popSingle.Items, i => i.Index == 2).Status);

            var popAll = await backend.ManageDividedPartAsync(new DividedPartRequest(DividedPartAction.PopulateAll));
            Assert.Equal(2, popAll.Items.Count(i => !i.IsRemainder && i.Status == "UpToDate"));

            var deleted = await backend.ManageDividedPartAsync(new DividedPartRequest(DividedPartAction.Delete, DividedPartIndex: 2));
            Assert.Equal(2, deleted.Items.Count);

            await backend.CloseDocumentAsync(saveChanges: false, forceDiscard: true);
            await backend.OpenDocumentAsync(halfA);
            var halfAMass = await backend.GetMassPropertiesAsync();
            Assert.InRange(halfAMass.VolumeCubicMm, 14900, 15100);
            var halfABox = await backend.GetBoundingBoxAsync();
            await backend.CloseDocumentAsync(saveChanges: false);

            await backend.OpenDocumentAsync(halfB);
            var halfBMass = await backend.GetMassPropertiesAsync();
            Assert.InRange(halfBMass.VolumeCubicMm, 14900, 15100);
            var halfBBox = await backend.GetBoundingBoxAsync();
            // Confirm HalfA and HalfB lie on opposite sides of X = 0 (RightYZ plane)
            bool oppositeSides = (halfABox.MaxMm.X <= 0.1 && halfBBox.MinMm.X >= -0.1)
                || (halfBBox.MaxMm.X <= 0.1 && halfABox.MinMm.X >= -0.1);
            Assert.True(oppositeSides, $"Expected HalfA X=[{halfABox.MinMm.X:F2},{halfABox.MaxMm.X:F2}] and HalfB X=[{halfBBox.MinMm.X:F2},{halfBBox.MaxMm.X:F2}] on opposite sides of X=0.");
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
            LiveTestCleanup.DeleteDirectoryBestEffort(tmpDir);
        }
    }

    [Fact]
    public async Task LiveSolidEdge_Tier7_SaveMirrorPart_And_CopiedPartLifecycle()
    {
        if (!IsLiveEnabled) return;

        string tmpDir = Path.Combine(Path.GetTempPath(), $"se_t7_mirror_copy_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);

        await using var backend = LiveTestBackendFactory.Create();
        await backend.ConnectAsync(launchIfNotRunning: true, visible: true);
        try
        {
            // Asymmetric box X=[10, 60] for SaveAsMirrorPart chirality verification (mirrors across X=0 -> [-60, -10])
            await backend.CreateNewPartAsync();
            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(50, 30, 20, CenterXMm: 35));
            string asymPath = Path.Combine(tmpDir, "AsymSource.par");
            await backend.SaveDocumentAsync(asymPath);

            string mirrorPath = Path.Combine(tmpDir, "MirroredPart.par");
            var mirRes = await backend.SaveMirrorPartAsync(new SaveMirrorPartRequest(
                mirrorPath,
                PlaneReference.Parse("RightYZ"),
                LinkToOriginal: true));
            Assert.True(mirRes.Success);
            Assert.True(File.Exists(mirrorPath));
            Assert.True(new FileInfo(mirrorPath).Length > 10_000);
            await backend.CloseDocumentAsync(saveChanges: false, forceDiscard: true);

            // Source part: 50x30x20 box (30,000 mm³) with Family of Parts members Short (10mm) & Tall (40mm)
            await backend.CreateNewPartAsync();
            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(50, 30, 20));
            string srcPath = Path.Combine(tmpDir, "SourcePart.par");
            await backend.SaveDocumentAsync(srcPath);

            // Add Family members to source part before testing CopiedPart member selection
            const string depthVar = "ExtrudedProtrusion_1_FiniteDepth";
            await backend.ManagePartFamilyAsync(new PartFamilyRequest(PartFamilyAction.Add, MemberName: "Short"));
            await backend.ManagePartFamilyAsync(new PartFamilyRequest(PartFamilyAction.Copy, MemberName: "Short", NewMemberName: "Tall"));
            await backend.ManagePartFamilyAsync(new PartFamilyRequest(PartFamilyAction.SetVariableOverride, MemberName: "Short", VariableName: depthVar, VariableValue: 10.0));
            await backend.ManagePartFamilyAsync(new PartFamilyRequest(PartFamilyAction.SetVariableOverride, MemberName: "Tall", VariableName: depthVar, VariableValue: 40.0));
            await backend.SaveDocumentAsync();
            await backend.CloseDocumentAsync(saveChanges: false);

            // Verify mirrored part opens cleanly with embedded linked CopiedPart AND mirrored X chirality [-60, -10]
            await backend.OpenDocumentAsync(mirrorPath);
            var mirMass = await backend.GetMassPropertiesAsync();
            Assert.InRange(mirMass.VolumeCubicMm, 29900, 30100);
            var mirBox = await backend.GetBoundingBoxAsync();
            Assert.InRange(mirBox.MinMm.X, -60.5, -59.5);
            Assert.InRange(mirBox.MaxMm.X, -10.5, -9.5);
            var mirCopies = await backend.ListCopiedPartsAsync();
            Assert.Single(mirCopies);
            Assert.False(mirCopies[0].IsBroken);
            await backend.CloseDocumentAsync(saveChanges: false);

            // Insert scaled CopiedPart from SourcePart (2x X -> 60,000 mm³)
            await backend.CreateNewPartAsync();
            var inserted = await backend.InsertCopiedPartAsync(new InsertCopiedPartRequest(srcPath, ScaleX: 2.0, ScaleY: 1.0, ScaleZ: 1.0));
            Assert.True(inserted.Success);
            var mass2x = await backend.GetMassPropertiesAsync();
            Assert.InRange(mass2x.VolumeCubicMm, 59900, 60100);

            // Rescale to (1.5, 1.5, 1.0) -> 67,500 mm³ and verify ListCopiedPartsAsync read-back
            var rescaled = await backend.ManageCopiedPartAsync(new ManageCopiedPartRequest(CopiedPartAction.SetScale, "1", 1.5, 1.5, 1.0));
            Assert.True(rescaled.Success);
            var scaledList = await backend.ListCopiedPartsAsync();
            var scaledEntry = Assert.Single(scaledList);
            Assert.Equal(1.5, scaledEntry.ScaleX!.Value, 3);
            Assert.Equal(1.5, scaledEntry.ScaleY!.Value, 3);
            Assert.Equal(1.0, scaledEntry.ScaleZ!.Value, 3);
            var massScaled = await backend.GetMassPropertiesAsync();
            Assert.InRange(massScaled.VolumeCubicMm, 67400, 67600);

            // Update active linked copy
            var updRes = await backend.ManageCopiedPartAsync(new ManageCopiedPartRequest(CopiedPartAction.Update, "1"));
            Assert.True(updRes.Success);

            // Break links and verify scale is honestly null
            await backend.ManageCopiedPartAsync(new ManageCopiedPartRequest(CopiedPartAction.BreakLinks, "1"));
            var afterBreak = Assert.Single(await backend.ListCopiedPartsAsync());
            Assert.True(afterBreak.IsBroken);
            Assert.Null(afterBreak.ScaleX);

            // Delete broken copy and verify removal
            var delCopy = await backend.ManageCopiedPartAsync(new ManageCopiedPartRequest(CopiedPartAction.Delete, "1"));
            Assert.True(delCopy.Success);
            Assert.Empty(await backend.ListCopiedPartsAsync());
            await backend.CloseDocumentAsync(saveChanges: false, forceDiscard: true);

            // Insert specific Family of Parts member ("Tall" -> 50*30*40 = 60,000 mm³) via AddCopiedPartEx (MergeIntoSingleBody: true)
            await backend.CreateNewPartAsync();
            var memberCopy = await backend.InsertCopiedPartAsync(new InsertCopiedPartRequest(srcPath, FamilyOfPartsMember: "Tall", MergeIntoSingleBody: true));
            Assert.True(memberCopy.Success);
            var tallCopies = await backend.ListCopiedPartsAsync();
            var tallEntry = Assert.Single(tallCopies);
            Assert.Equal("Tall", tallEntry.FamilyOfPartsMember);
            Assert.True(tallEntry.MergeIntoSingleBody);
            var tallMass = await backend.GetMassPropertiesAsync();
            Assert.InRange(tallMass.VolumeCubicMm, 59900, 60100);
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
            LiveTestCleanup.DeleteDirectoryBestEffort(tmpDir);
        }
    }

    [Fact]
    public async Task LiveSolidEdge_Tier7_PatternPart_RectangularAndCircular()
    {
        if (!IsLiveEnabled) return;

        await using var backend = LiveTestBackendFactory.Create();
        await backend.ConnectAsync(launchIfNotRunning: true, visible: true);
        try
        {
            // Rectangular 3x2 whole-body pattern -> 6 * 30,000 = 180,000 mm³
            await backend.CreateNewPartAsync();
            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(50, 30, 20));
            var rectRes = await backend.PatternPartAsync(new PatternPartRequest(
                PatternPartMode.Rectangular,
                PlaneReference.Parse("TopXY"),
                CountX: 3,
                CountY: 2,
                SpacingXMm: 80.0,
                SpacingYMm: 80.0));
            Assert.True(rectRes.Success);
            var rectMass = await backend.GetMassPropertiesAsync();
            Assert.InRange(rectMass.VolumeCubicMm, 179500, 180500);
            await backend.CloseDocumentAsync(saveChanges: false, forceDiscard: true);

            // Circular 4x whole-body pattern -> 4 * 30,000 = 120,000 mm³
            await backend.CreateNewPartAsync();
            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(50, 30, 20));
            var circRes = await backend.PatternPartAsync(new PatternPartRequest(
                PatternPartMode.Circular,
                PlaneReference.Parse("TopXY"),
                AxisCenterMm: new Point2D(60, 0),
                RadiusMm: 60.0,
                CircularCount: 4,
                TotalAngleDeg: 360.0));
            Assert.True(circRes.Success);
            var circMass = await backend.GetMassPropertiesAsync();
            Assert.InRange(circMass.VolumeCubicMm, 119500, 120500);
            await backend.CloseDocumentAsync(saveChanges: false, forceDiscard: true);

            // 1D Rectangular 2x1 whole-body pattern with non-zero PlaneOffsetMm -> 2 * 30,000 = 60,000 mm³
            await backend.CreateNewPartAsync();
            await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(50, 30, 20));
            var rect1dRes = await backend.PatternPartAsync(new PatternPartRequest(
                PatternPartMode.Rectangular,
                PlaneReference.Parse("TopXY"),
                PlaneOffsetMm: 10.0,
                CountX: 2,
                CountY: 1,
                SpacingXMm: 80.0));
            Assert.True(rect1dRes.Success);
            var rect1dMass = await backend.GetMassPropertiesAsync();
            Assert.InRange(rect1dMass.VolumeCubicMm, 59800, 60200);
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
        }
    }
}
