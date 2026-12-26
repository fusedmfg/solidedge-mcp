using System.Reflection;
using CadMcp.Core.Models;
using CadMcp.Server.Tools;
using CadMcp.SolidEdge;
using CadMcp.Tests.ModelLibrary;
using ModelContextProtocol.Server;
using Xunit;

namespace CadMcp.Tests;

[Collection("SolidEdgeLive")]
public sealed class Tier8Issue9Tests
{
    private static bool IsLiveEnabled =>
        string.Equals(Environment.GetEnvironmentVariable("SOLIDEDGE_LIVE_TESTS"), "1", StringComparison.Ordinal);

    // =========================================================================
    // Headless Unit Tests (always run)
    // =========================================================================

    [Fact]
    public void ServerAssembly_ExposesAllExpectedTier8Issue9Tools()
    {
        var toolNames = typeof(AssemblyArchitectureTools).Assembly
            .GetTypes()
            .Where(t => t.GetCustomAttribute<McpServerToolTypeAttribute>() is not null)
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
            .Select(m => m.GetCustomAttribute<McpServerToolAttribute>()?.Name)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .ToHashSet(StringComparer.Ordinal);

        string[] expected =
        [
            "cad_manage_adjustable_occurrence",
            "cad_manage_fastener_systems",
            "cad_manage_virtual_component",
            "cad_manage_internal_component",
            "cad_manage_assembly_zone",
            "cad_manage_assembly_group",
            "cad_manage_simplified_assembly",
            "cad_manage_assembly_query",
            "cad_manage_item_numbers",
            "cad_manage_assembly_copy"
        ];

        foreach (string name in expected)
            Assert.Contains(name, toolNames);

        Assert.True(toolNames.Count >= 283, $"Expected at least 283 MCP tools, found {toolNames.Count}.");
    }

    [Theory]
    [InlineData("Get", AdjustableOccurrenceAction.Get)]
    [InlineData("makeadjustable", AdjustableOccurrenceAction.MakeAdjustable)]
    [InlineData("SetVariables", AdjustableOccurrenceAction.SetVariables)]
    [InlineData("Remove", AdjustableOccurrenceAction.Remove)]
    public void EnumParser_AdjustableOccurrenceAction_Valid(string raw, AdjustableOccurrenceAction expected) =>
        Assert.Equal(expected, EnumParser.ParseStrict<AdjustableOccurrenceAction>(raw, "action"));

    [Theory]
    [InlineData("List", FastenerSystemAction.List)]
    [InlineData("show", FastenerSystemAction.Show)]
    [InlineData("AddSuppressionVariable", FastenerSystemAction.AddSuppressionVariable)]
    public void EnumParser_FastenerSystemAction_Valid(string raw, FastenerSystemAction expected) =>
        Assert.Equal(expected, EnumParser.ParseStrict<FastenerSystemAction>(raw, "action"));

    [Theory]
    [InlineData("Part", VirtualComponentKind.Part)]
    [InlineData("sheetmetal", VirtualComponentKind.SheetMetal)]
    [InlineData("Assembly", VirtualComponentKind.Assembly)]
    public void EnumParser_VirtualComponentKind_Valid(string raw, VirtualComponentKind expected) =>
        Assert.Equal(expected, EnumParser.ParseStrict<VirtualComponentKind>(raw, "componentType"));

    [Theory]
    [InlineData("Add", AssemblyZoneAction.Add)]
    [InlineData("showonlyparts", AssemblyZoneAction.ShowOnlyParts)]
    [InlineData("SelectParts", AssemblyZoneAction.SelectParts)]
    public void EnumParser_AssemblyZoneAction_Valid(string raw, AssemblyZoneAction expected) =>
        Assert.Equal(expected, EnumParser.ParseStrict<AssemblyZoneAction>(raw, "action"));

    [Theory]
    [InlineData("CreateModeled", SimplifiedAssemblyAction.CreateModeled)]
    [InlineData("setoccurrenceusesimplified", SimplifiedAssemblyAction.SetOccurrenceUseSimplified)]
    public void EnumParser_SimplifiedAssemblyAction_Valid(string raw, SimplifiedAssemblyAction expected) =>
        Assert.Equal(expected, EnumParser.ParseStrict<SimplifiedAssemblyAction>(raw, "action"));

    [Theory]
    [InlineData("Toplevel", ItemNumberMode.Toplevel)]
    [InlineData("levelbased", ItemNumberMode.LevelBased)]
    [InlineData("Atomic", ItemNumberMode.Atomic)]
    public void EnumParser_ItemNumberMode_Valid(string raw, ItemNumberMode expected) =>
        Assert.Equal(expected, EnumParser.ParseStrict<ItemNumberMode>(raw, "mode"));

    [Theory]
    [InlineData("IncludeAll", AssemblyCopyComponentSelection.IncludeAll)]
    [InlineData("excludeall", AssemblyCopyComponentSelection.ExcludeAll)]
    public void EnumParser_AssemblyCopyComponentSelection_Valid(string raw, AssemblyCopyComponentSelection expected) =>
        Assert.Equal(expected, EnumParser.ParseStrict<AssemblyCopyComponentSelection>(raw, "componentSelection"));

    [Fact]
    public void EnumParser_RejectsInvalidAndIntegerStrings()
    {
        Assert.Throws<ArgumentException>(() => EnumParser.ParseStrict<AdjustableOccurrenceAction>("99", "action"));
        Assert.Throws<ArgumentException>(() => EnumParser.ParseStrict<AssemblyZoneAction>("Bogus", "action"));
        Assert.Throws<ArgumentException>(() => EnumParser.ParseStrict<ItemNumberMode>("0", "mode"));
        Assert.Throws<ArgumentException>(() => EnumParser.ParseStrict<AssemblyCopyAction>("Delete", "action"));
    }

    [Fact]
    public async Task ManageAdjustableOccurrence_ValidatesBeforeSta()
    {
        await using var backend = new SolidEdgeBackend();
        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.ManageAdjustableOccurrenceAsync(null!));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            backend.ManageAdjustableOccurrenceAsync(new((AdjustableOccurrenceAction)99, "occ1")));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            backend.ManageAdjustableOccurrenceAsync(new(AdjustableOccurrenceAction.Get, "   ")));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            backend.ManageAdjustableOccurrenceAsync(new(AdjustableOccurrenceAction.SetVariables, "occ1", [])));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            backend.ManageAdjustableOccurrenceAsync(new(AdjustableOccurrenceAction.SetVariables, "occ1",
                [new("VarA")]))); // neither AssemblyVariableName nor Value
        await Assert.ThrowsAsync<ArgumentException>(() =>
            backend.ManageAdjustableOccurrenceAsync(new(AdjustableOccurrenceAction.SetVariables, "occ1",
                [new("VarA", "AsmVar", 10.0)]))); // both specified
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            backend.ManageAdjustableOccurrenceAsync(new(AdjustableOccurrenceAction.SetVariables, "occ1",
                [new("VarA", Value: double.NaN)])));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            backend.ManageAdjustableOccurrenceAsync(new(AdjustableOccurrenceAction.SetVariables, "occ1",
                [new("VarA", Value: 10.0), new("vara", Value: 20.0)]))); // duplicate
    }

    [Fact]
    public async Task ManageFastenerSystems_ValidatesBeforeSta()
    {
        await using var backend = new SolidEdgeBackend();
        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.ManageFastenerSystemsAsync(null!));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            backend.ManageFastenerSystemsAsync(new((FastenerSystemAction)99)));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            backend.ManageFastenerSystemsAsync(new(FastenerSystemAction.Delete, "")));
    }

    [Fact]
    public async Task ManageVirtualComponent_ValidatesBeforeSta()
    {
        await using var backend = new SolidEdgeBackend();
        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.ManageVirtualComponentAsync(null!));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            backend.ManageVirtualComponentAsync(new((VirtualComponentAction)99)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            backend.ManageVirtualComponentAsync(new(VirtualComponentAction.Add, "vc", (VirtualComponentKind)99)));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            backend.ManageVirtualComponentAsync(new(VirtualComponentAction.Add, "  ")));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            backend.ManageVirtualComponentAsync(new(VirtualComponentAction.Position, "vc", XMm: 10, YMm: 10)));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            backend.ManageVirtualComponentAsync(new(VirtualComponentAction.SetOrigin, "vc", XMm: double.PositiveInfinity, YMm: 0)));
    }

    [Fact]
    public async Task ManageInternalComponent_ValidatesBeforeSta()
    {
        await using var backend = new SolidEdgeBackend();
        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.ManageInternalComponentAsync(null!));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            backend.ManageInternalComponentAsync(new((InternalComponentAction)99)));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            backend.ManageInternalComponentAsync(new(InternalComponentAction.Activate, "")));
    }

    [Fact]
    public async Task ManageAssemblyZone_ValidatesBeforeSta()
    {
        await using var backend = new SolidEdgeBackend();
        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.ManageAssemblyZoneAsync(null!));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            backend.ManageAssemblyZoneAsync(new((AssemblyZoneAction)99)));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            backend.ManageAssemblyZoneAsync(new(AssemblyZoneAction.Add, "")));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            backend.ManageAssemblyZoneAsync(new(AssemblyZoneAction.Add, "Z1", MinXMm: 0, MinYMm: 0, MinZMm: 0)));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            backend.ManageAssemblyZoneAsync(new(AssemblyZoneAction.Add, "Z1", MinXMm: 10, MinYMm: 0, MinZMm: 0, MaxXMm: 10, MaxYMm: 10, MaxZMm: 10)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            backend.ManageAssemblyZoneAsync(new(AssemblyZoneAction.Add, "Z1", MinXMm: 0, MinYMm: 0, MinZMm: 0, MaxXMm: double.NaN, MaxYMm: 10, MaxZMm: 10)));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            backend.ManageAssemblyZoneAsync(new(AssemblyZoneAction.Update, "Z1")));
    }

    [Fact]
    public async Task ManageAssemblyGroup_ValidatesBeforeSta()
    {
        await using var backend = new SolidEdgeBackend();
        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.ManageAssemblyGroupAsync(null!));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            backend.ManageAssemblyGroupAsync(new((AssemblyGroupAction)99)));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            backend.ManageAssemblyGroupAsync(new(AssemblyGroupAction.Add, OccurrenceNames: [])));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            backend.ManageAssemblyGroupAsync(new(AssemblyGroupAction.Add, OccurrenceNames: ["occ1", "OCC1"])));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            backend.ManageAssemblyGroupAsync(new(AssemblyGroupAction.AddPacked, OccurrenceNames: ["occ1", "occ2"])));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            backend.ManageAssemblyGroupAsync(new(AssemblyGroupAction.Rename, GroupName: "g1", NewName: " ")));
    }

    [Fact]
    public async Task ManageSimplifiedAssembly_ValidatesBeforeSta()
    {
        await using var backend = new SolidEdgeBackend();
        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.ManageSimplifiedAssemblyAsync(null!));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            backend.ManageSimplifiedAssemblyAsync(new((SimplifiedAssemblyAction)99)));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            backend.ManageSimplifiedAssemblyAsync(new(SimplifiedAssemblyAction.SaveAs, FilePath: " ")));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            backend.ManageSimplifiedAssemblyAsync(new(SimplifiedAssemblyAction.SetOccurrenceUseSimplified, OccurrenceName: "occ1")));
    }

    [Fact]
    public async Task ManageAssemblyQuery_ValidatesBeforeSta()
    {
        await using var backend = new SolidEdgeBackend();
        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.ManageAssemblyQueryAsync(null!));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            backend.ManageAssemblyQueryAsync(new((AssemblyQueryAction)99)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            backend.ManageAssemblyQueryAsync(new(AssemblyQueryAction.Create, "Q1", Scope: (AssemblyQueryScope)99)));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            backend.ManageAssemblyQueryAsync(new(AssemblyQueryAction.AddCriteria, "Q1", Criteria: [])));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            backend.ManageAssemblyQueryAsync(new(AssemblyQueryAction.Create, "Q1",
                Criteria: [new(AssemblyQueryProperty.Custom, AssemblyQueryCondition.Contains, "abc")])));
    }

    [Fact]
    public async Task ManageItemNumbers_ValidatesBeforeSta()
    {
        await using var backend = new SolidEdgeBackend();
        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.ManageItemNumbersAsync(null!));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            backend.ManageItemNumbersAsync(new((ItemNumberAction)99)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            backend.ManageItemNumbersAsync(new(ItemNumberAction.Configure, Mode: (ItemNumberMode)99)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            backend.ManageItemNumbersAsync(new(ItemNumberAction.Configure, StartNumber: 0)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            backend.ManageItemNumbersAsync(new(ItemNumberAction.Configure, IncrementBy: 0)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            backend.ManageItemNumbersAsync(new(ItemNumberAction.CheckInUse, CheckNumber: 0)));
    }

    [Fact]
    public async Task ManageAssemblyCopy_ValidatesBeforeSta()
    {
        await using var backend = new SolidEdgeBackend();
        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.ManageAssemblyCopyAsync(null!));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            backend.ManageAssemblyCopyAsync(new((AssemblyCopyAction)99)));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            backend.ManageAssemblyCopyAsync(new(AssemblyCopyAction.Add, SourceAssemblyPath: " ")));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            backend.ManageAssemblyCopyAsync(new(AssemblyCopyAction.Add, SourceAssemblyPath: "a.asm",
                ComponentSelection: AssemblyCopyComponentSelection.IncludeSpecified)));
        await Assert.ThrowsAsync<FileNotFoundException>(() =>
            backend.ManageAssemblyCopyAsync(new(AssemblyCopyAction.Add,
                SourceAssemblyPath: Path.Combine(Path.GetTempPath(), $"missing_{Guid.NewGuid():N}.asm"))));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            backend.ManageAssemblyCopyAsync(new(AssemblyCopyAction.Freeze, CopyName: "")));
    }

    // =========================================================================
    // Live Solid Edge 2026 Integration Tests (SOLIDEDGE_LIVE_TESTS=1)
    // =========================================================================

    [Fact]
    public async Task Live_AdjustablePartOccurrence_LifecycleAndVolumeDeltas()
    {
        if (!IsLiveEnabled) return;

        string tmpDir = Path.Combine(Path.GetTempPath(), $"se_t8i9_adj_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);
        string rodPath = Path.Combine(tmpDir, "adj_rod.par");
        string platePath = Path.Combine(tmpDir, "base_plate.par");
        string asmPath = Path.Combine(tmpDir, "adj_asm.asm");

        await using var backend = LiveTestBackendFactory.Create();
        try
        {
            await backend.ConnectAsync(launchIfNotRunning: true, visible: true);

            // 1. Adjustable rod: 20x20x50 mm = 20,000 mm^3
            await backend.CreateNewPartAsync();
            await backend.ExtrudeBoxAsync(new(20, 20, 50, StandardPlane.TopXY, 0, 0, 0, ExtrudeDirection.Positive, false));
            await backend.SetAdjustablePartAsync(new([new("ExtrudedProtrusion_1_FiniteDepth", "Rod Length")]));
            await backend.SaveDocumentAsync(rodPath);
            await backend.CloseDocumentAsync(saveChanges: false);

            // 2. Fixed plate: 40x30x10 mm = 12,000 mm^3
            await backend.CreateNewPartAsync();
            await backend.ExtrudeBoxAsync(new(40, 30, 10, StandardPlane.TopXY, 120, 15, 0, ExtrudeDirection.Positive, false));
            await backend.SaveDocumentAsync(platePath);
            await backend.CloseDocumentAsync(saveChanges: false);

            // 3. Assembly baseline: 20,000 + 12,000 = 32,000 mm^3
            await backend.CreateNewAssemblyAsync();
            var rodOcc = await backend.AddAssemblyOccurrenceAsync(rodPath);
            await backend.AddAssemblyOccurrenceAsync(platePath);
            await backend.SaveDocumentAsync(asmPath);

            var mp0 = await backend.GetMassPropertiesAsync();
            Assert.InRange(mp0.VolumeCubicMm, 31990, 32010);

            // Map to assembly variable TargetLen = 80 mm -> 32,000 + 12,000 = 44,000 mm^3
            await backend.AddVariableAsync("TargetLen", "80 mm", "mm");
            var mapped = await backend.ManageAdjustableOccurrenceAsync(new(
                AdjustableOccurrenceAction.SetVariables,
                rodOcc.Name,
                [new("ExtrudedProtrusion_1_FiniteDepth", AssemblyVariableName: "TargetLen")]));

            Assert.True(mapped.IsAdjustablePart);
            Assert.True(mapped.HasBodyOverride);
            Assert.NotNull(mapped.BodyVolumeCubicMm);
            Assert.InRange(mapped.BodyVolumeCubicMm!.Value, 31990, 32010);
            Assert.Contains(mapped.Mappings, m => string.Equals(m.AssemblyVariableName, "TargetLen", StringComparison.OrdinalIgnoreCase));

            var mp1 = await backend.GetMassPropertiesAsync();
            Assert.InRange(mp1.VolumeCubicMm, 43990, 44010);

            // Direct numeric override: 100 mm -> 40,000 + 12,000 = 52,000 mm^3
            var numeric = await backend.ManageAdjustableOccurrenceAsync(new(
                AdjustableOccurrenceAction.SetVariables,
                rodOcc.Name,
                [new("ExtrudedProtrusion_1_FiniteDepth", Value: 100.0)]));
            Assert.True(numeric.HasBodyOverride);
            Assert.InRange(numeric.BodyVolumeCubicMm!.Value, 39990, 40010);

            var mp2 = await backend.GetMassPropertiesAsync();
            Assert.InRange(mp2.VolumeCubicMm, 51990, 52010);

            // Remove adjustable override -> reverts to 32,000 mm^3
            var removed = await backend.ManageAdjustableOccurrenceAsync(new(AdjustableOccurrenceAction.Remove, rodOcc.Name));
            Assert.False(removed.IsAdjustablePart);
            var mp3 = await backend.GetMassPropertiesAsync();
            Assert.InRange(mp3.VolumeCubicMm, 31990, 32010);
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
            LiveTestCleanup.DeleteDirectoryBestEffort(tmpDir);
        }
    }

    [Fact]
    public async Task Live_Zones_Groups_Queries_And_ItemNumbers()
    {
        if (!IsLiveEnabled) return;

        string tmpDir = Path.Combine(Path.GetTempPath(), $"se_t8i9_org_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);
        string rodPath = Path.Combine(tmpDir, "rod_part.par");
        string platePath = Path.Combine(tmpDir, "plate_part.par");
        string asmPath = Path.Combine(tmpDir, "org_asm.asm");

        await using var backend = LiveTestBackendFactory.Create();
        try
        {
            await backend.ConnectAsync(launchIfNotRunning: true, visible: true);

            await backend.CreateNewPartAsync();
            await backend.ExtrudeBoxAsync(new(20, 20, 50, StandardPlane.TopXY, 0, 0, 0, ExtrudeDirection.Positive, false));
            await backend.SaveDocumentAsync(rodPath);
            await backend.CloseDocumentAsync(saveChanges: false);

            await backend.CreateNewPartAsync();
            await backend.ExtrudeBoxAsync(new(40, 30, 10, StandardPlane.TopXY, 120, 15, 0, ExtrudeDirection.Positive, false));
            await backend.SaveDocumentAsync(platePath);
            await backend.CloseDocumentAsync(saveChanges: false);

            await backend.CreateNewAssemblyAsync();
            var rodOcc = await backend.AddAssemblyOccurrenceAsync(rodPath);
            var plateOcc = await backend.AddAssemblyOccurrenceAsync(platePath);
            await backend.SaveDocumentAsync(asmPath);

            // --- Zones ---
            var zAdd = await backend.ManageAssemblyZoneAsync(new(
                AssemblyZoneAction.Add, "RodZone",
                MinXMm: -15, MinYMm: -15, MinZMm: -5, MaxXMm: 15, MaxYMm: 15, MaxZMm: 55, Overlap: true));
            Assert.Equal(1, zAdd.Count);
            Assert.Contains(zAdd.Zones, z => z.Name == "RodZone" && z.Overlap);

            var zSel = await backend.ManageAssemblyZoneAsync(new(AssemblyZoneAction.SelectParts, "RodZone"));
            Assert.Equal(1, zSel.SelectedOccurrenceCount);

            await backend.ManageAssemblyZoneAsync(new(AssemblyZoneAction.ShowOnlyParts, "RodZone"));
            Assert.True((await backend.GetOccurrenceTransformAsync(rodOcc.Name)).Visible);
            Assert.False((await backend.GetOccurrenceTransformAsync(plateOcc.Name)).Visible);

            // Re-show plate before verifying HideParts only hides occurrences inside the zone.
            await backend.UpdateOccurrenceAsync(plateOcc.Name, visible: true);
            await backend.ManageAssemblyZoneAsync(new(AssemblyZoneAction.HideParts, "RodZone"));
            Assert.False((await backend.GetOccurrenceTransformAsync(rodOcc.Name)).Visible);
            Assert.True((await backend.GetOccurrenceTransformAsync(plateOcc.Name)).Visible);

            await backend.ManageAssemblyZoneAsync(new(AssemblyZoneAction.ShowParts, "RodZone"));
            Assert.True((await backend.GetOccurrenceTransformAsync(rodOcc.Name)).Visible);

            var zUpd = await backend.ManageAssemblyZoneAsync(new(
                AssemblyZoneAction.Update, "RodZone", NewName: "RodZoneV2", Overlap: false));
            Assert.Contains(zUpd.Zones, z => z.Name == "RodZoneV2" && !z.Overlap);

            var zDel = await backend.ManageAssemblyZoneAsync(new(AssemblyZoneAction.Delete, "RodZoneV2"));
            Assert.Equal(0, zDel.Count);

            // --- AssemblyGroups ---
            var gAdd = await backend.ManageAssemblyGroupAsync(new(
                AssemblyGroupAction.Add, GroupName: "FrameGroup", OccurrenceNames: [rodOcc.Name, plateOcc.Name]));
            Assert.Equal(1, gAdd.Count);
            Assert.Equal(2, gAdd.Groups[0].ComponentCount);

            var gRem = await backend.ManageAssemblyGroupAsync(new(
                AssemblyGroupAction.RemoveMembers, GroupName: "FrameGroup", OccurrenceNames: [plateOcc.Name]));
            Assert.Equal(1, gRem.Groups[0].ComponentCount);

            var gMem = await backend.ManageAssemblyGroupAsync(new(
                AssemblyGroupAction.AddMembers, GroupName: "FrameGroup", OccurrenceNames: [plateOcc.Name]));
            Assert.Equal(2, gMem.Groups[0].ComponentCount);

            var gRen = await backend.ManageAssemblyGroupAsync(new(
                AssemblyGroupAction.Rename, GroupName: "FrameGroup", NewName: "MainFrame"));
            Assert.Equal("MainFrame", gRen.Groups[0].Name);

            await backend.ManageAssemblyGroupAsync(new(AssemblyGroupAction.Hide, GroupName: "MainFrame"));
            Assert.False((await backend.GetOccurrenceTransformAsync(rodOcc.Name)).Visible);
            Assert.False((await backend.GetOccurrenceTransformAsync(plateOcc.Name)).Visible);

            await backend.ManageAssemblyGroupAsync(new(AssemblyGroupAction.Show, GroupName: "MainFrame"));
            Assert.True((await backend.GetOccurrenceTransformAsync(rodOcc.Name)).Visible);

            var gUngrp = await backend.ManageAssemblyGroupAsync(new(AssemblyGroupAction.UnGroup, GroupName: "MainFrame"));
            Assert.Equal(0, gUngrp.Count);

            // --- Queries ---
            var qAdd = await backend.ManageAssemblyQueryAsync(new(
                AssemblyQueryAction.Create, "FindRods",
                Scope: AssemblyQueryScope.AllParts,
                SearchSubassemblies: true,
                Criteria: [new(AssemblyQueryProperty.Name, AssemblyQueryCondition.Contains, "rod")]));
            Assert.Equal(1, qAdd.Count);
            Assert.Equal(1, qAdd.Queries[0].MatchesCount);

            var qRen = await backend.ManageAssemblyQueryAsync(new(
                AssemblyQueryAction.Rename, "FindRods", NewName: "FindRodsV2"));
            Assert.Equal("FindRodsV2", qRen.Queries[0].Name);

            var qClr = await backend.ManageAssemblyQueryAsync(new(AssemblyQueryAction.ClearCriteria, "FindRodsV2"));
            Assert.Equal(0, qClr.Queries[0].CriteriaCount);

            var qDel = await backend.ManageAssemblyQueryAsync(new(AssemblyQueryAction.Delete, "FindRodsV2"));
            Assert.Equal(0, qDel.Count);

            // --- ItemNumbers ---
            var inCfg = await backend.ManageItemNumbersAsync(new(
                ItemNumberAction.Configure,
                Mode: ItemNumberMode.Toplevel,
                ExpandWeldmentSubassemblies: false,
                StartNumber: 10,
                IncrementBy: 5));
            Assert.Equal("Toplevel", inCfg.Mode);
            Assert.Equal(10, inCfg.StartNumber);
            Assert.Equal(5, inCfg.IncrementBy);

            var inReg = await backend.ManageItemNumbersAsync(new(ItemNumberAction.Regenerate));
            Assert.Equal(2, inReg.OccurrenceItemNumbers.Count);
            Assert.Equal(10, inReg.OccurrenceItemNumbers[0].ItemNumber);
            Assert.Equal(15, inReg.OccurrenceItemNumbers[1].ItemNumber);
            Assert.Equal(20, inReg.NextAvailableItemNumber);

            var inUse10 = await backend.ManageItemNumbersAsync(new(ItemNumberAction.CheckInUse, CheckNumber: 10));
            Assert.True(inUse10.CheckedNumberInUse);
            var inUse99 = await backend.ManageItemNumbersAsync(new(ItemNumberAction.CheckInUse, CheckNumber: 99));
            Assert.False(inUse99.CheckedNumberInUse);
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
            LiveTestCleanup.DeleteDirectoryBestEffort(tmpDir);
        }
    }

    [Fact]
    public async Task Live_VirtualComponents_Simplified_AssemblyCopy_Fasteners_And_Internals()
    {
        if (!IsLiveEnabled) return;

        string tmpDir = Path.Combine(Path.GetTempPath(), $"se_t8i9_arch_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);
        string platePath = Path.Combine(tmpDir, "sub_plate.par");
        string subAsmPath = Path.Combine(tmpDir, "sub_unit.asm");
        string subAsmMirrorPath = Path.Combine(tmpDir, "sub_unit_mirror.asm");
        string asmPath = Path.Combine(tmpDir, "arch_asm.asm");
        string simpParPath = Path.Combine(tmpDir, "simplified.par");

        await using var backend = LiveTestBackendFactory.Create();
        try
        {
            await backend.ConnectAsync(launchIfNotRunning: true, visible: true);

            await backend.CreateNewPartAsync();
            await backend.ExtrudeBoxAsync(new(30, 20, 10, StandardPlane.TopXY, 30, 0, 0, ExtrudeDirection.Positive, false));
            await backend.SaveDocumentAsync(platePath);
            await backend.CloseDocumentAsync(saveChanges: false);

            await backend.CreateNewAssemblyAsync();
            await backend.AddAssemblyOccurrenceAsync(platePath);
            await backend.SaveDocumentAsync(subAsmPath);
            await backend.SaveDocumentAsync(subAsmMirrorPath);
            await backend.CloseDocumentAsync(saveChanges: false);

            await backend.CreateNewAssemblyAsync();
            await backend.AddAssemblyOccurrenceAsync(platePath);
            await backend.SaveDocumentAsync(asmPath);

            // FastenerSystems & InternalComponents (clean read-only enumeration, no E_NOTIMPL)
            var fs = await backend.ManageFastenerSystemsAsync(new(FastenerSystemAction.List));
            Assert.Equal(0, fs.Count);
            var ic = await backend.ManageInternalComponentAsync(new(InternalComponentAction.List));
            Assert.Equal(0, ic.Count);

            // Virtual Components + Assembly Layout positioning
            var layout = await backend.CreateAssemblyLayoutAsync(new(StandardPlane.TopXY));
            Assert.True(layout.Success);
            string layoutName = layout.FeatureName!;

            var vcAdd = await backend.ManageVirtualComponentAsync(new(
                VirtualComponentAction.Add, "VC_Motor", VirtualComponentKind.Part));
            Assert.Equal(1, vcAdd.Count);
            Assert.Equal("Part", vcAdd.Items[0].ComponentType);

            var vcPos = await backend.ManageVirtualComponentAsync(new(
                VirtualComponentAction.Position, "VC_Motor", LayoutNameOrIndex: layoutName, XMm: 45, YMm: 25, AngleDeg: 15));
            Assert.NotNull(vcPos.Items[0].OriginXMm);
            Assert.InRange(vcPos.Items[0].OriginXMm!.Value, 44.9, 45.1);
            Assert.InRange(vcPos.Items[0].OriginYMm!.Value, 24.9, 25.1);
            Assert.InRange(vcPos.Items[0].AngleDeg, 14.9, 15.1);

            var vcOrg = await backend.ManageVirtualComponentAsync(new(
                VirtualComponentAction.SetOrigin, "VC_Motor", XMm: 60, YMm: 35));
            Assert.NotNull(vcOrg.Items[0].OriginXMm);
            Assert.InRange(vcOrg.Items[0].OriginXMm!.Value, 59.9, 60.1);
            Assert.InRange(vcOrg.Items[0].OriginYMm!.Value, 34.9, 35.1);

            var vcDel = await backend.ManageVirtualComponentAsync(new(VirtualComponentAction.Delete, "VC_Motor"));
            Assert.Equal(0, vcDel.Count);

            // AssemblyCopy (standard + mirrored + freeze/unfreeze/update)
            var acAdd = await backend.ManageAssemblyCopyAsync(new(
                AssemblyCopyAction.Add, SourceAssemblyPath: subAsmPath, ComponentSelection: AssemblyCopyComponentSelection.IncludeAll));
            Assert.Equal(1, acAdd.Count);
            Assert.Equal("OK", acAdd.Copies[0].Status);
            Assert.Equal(1, acAdd.Copies[0].OutputOccurrenceCount);

            var acMirror = await backend.ManageAssemblyCopyAsync(new(
                AssemblyCopyAction.Add, SourceAssemblyPath: subAsmMirrorPath,
                ComponentSelection: AssemblyCopyComponentSelection.IncludeAll,
                MirrorPlane: "RightYZ"));
            Assert.Equal(2, acMirror.Count);
            Assert.Equal("Mirror", acMirror.Copies[1].CopyType);
            Assert.Equal("OK", acMirror.Copies[1].Status);

            var acFreeze = await backend.ManageAssemblyCopyAsync(new(
                AssemblyCopyAction.Freeze, CopyName: acMirror.Copies[1].Name));
            Assert.True(acFreeze.Copies[1].IsFrozen);
            Assert.Equal("Frozen", acFreeze.Copies[1].Status);

            var acUnfreeze = await backend.ManageAssemblyCopyAsync(new(
                AssemblyCopyAction.Unfreeze, CopyName: acMirror.Copies[1].Name));
            Assert.False(acUnfreeze.Copies[1].IsFrozen);

            var acUpd = await backend.ManageAssemblyCopyAsync(new(
                AssemblyCopyAction.Update, CopyName: acMirror.Copies[1].Name));
            Assert.Equal("OK", acUpd.Copies[1].Status);

            // SimplifiedAssembly (AddModel -> Update -> SaveAs -> Deactivate -> Activate -> Delete)
            var saCreate = await backend.ManageSimplifiedAssemblyAsync(new(SimplifiedAssemblyAction.CreateModeled));
            Assert.Equal(1, saCreate.Count);
            Assert.True(saCreate.IsAssemblySimplified);

            await backend.ManageSimplifiedAssemblyAsync(new(SimplifiedAssemblyAction.Update));
            var saveEx = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                backend.ManageSimplifiedAssemblyAsync(new(SimplifiedAssemblyAction.SaveAs, FilePath: simpParPath)));
            Assert.Contains("SimplifiedModel.Body", saveEx.Message);
            Assert.False(File.Exists(simpParPath));

            var saDeact = await backend.ManageSimplifiedAssemblyAsync(new(SimplifiedAssemblyAction.Deactivate));
            Assert.False(saDeact.ActivateSimplifiedAssembly);

            var saAct = await backend.ManageSimplifiedAssemblyAsync(new(SimplifiedAssemblyAction.Activate));
            Assert.True(saAct.ActivateSimplifiedAssembly);

            var saDel = await backend.ManageSimplifiedAssemblyAsync(new(SimplifiedAssemblyAction.Delete));
            Assert.Equal(0, saDel.Count);
            Assert.False(saDel.IsAssemblySimplified);
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
            LiveTestCleanup.DeleteDirectoryBestEffort(tmpDir);
        }
    }
}
