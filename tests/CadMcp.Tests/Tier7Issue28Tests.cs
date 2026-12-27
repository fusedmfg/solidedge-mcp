using System.Reflection;
using CadMcp.Core.Models;
using CadMcp.Server.Tools;
using CadMcp.Tests.ModelLibrary;
using ModelContextProtocol.Server;
using Xunit;

namespace CadMcp.Tests;

[Collection("SolidEdgeLive")]
public sealed class Tier7Issue28Tests
{
    private static bool IsLiveEnabled =>
        string.Equals(Environment.GetEnvironmentVariable("SOLIDEDGE_LIVE_TESTS"), "1", StringComparison.Ordinal);

    // =========================================================================
    // Headless Unit Tests (always run)
    // =========================================================================

    [Fact]
    public void ServerAssembly_ExposesAllExpectedTier7Issue28Tools()
    {
        var toolNames = typeof(LayoutAndBlockTools).Assembly
            .GetTypes()
            .Where(t => t.GetCustomAttribute<McpServerToolTypeAttribute>() is not null)
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
            .Select(m => m.GetCustomAttribute<McpServerToolAttribute>()?.Name)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .ToHashSet(StringComparer.Ordinal);

        string[] expected =
        [
            "cad_create_assembly_layout",
            "cad_list_assembly_layouts",
            "cad_manage_assembly_layout",
            "cad_manage_component_sketch",
            "cad_create_sketch_block",
            "cad_list_sketch_blocks",
            "cad_manage_sketch_block",
            "cad_add_sketch_block_label",
            "cad_place_sketch_block",
            "cad_manage_sketch_block_occurrence"
        ];

        foreach (string name in expected)
            Assert.Contains(name, toolNames);

        Assert.True(toolNames.Count >= 256, $"Expected at least 256 MCP tools, found {toolNames.Count}.");
    }

    [Theory]
    [InlineData("Delete", AssemblyLayoutAction.Delete)]
    [InlineData("setvisible", AssemblyLayoutAction.SetVisible)]
    [InlineData("Rename", AssemblyLayoutAction.Rename)]
    public void EnumParser_AssemblyLayoutAction_Valid(string raw, AssemblyLayoutAction expected) =>
        Assert.Equal(expected, EnumParser.ParseStrict<AssemblyLayoutAction>(raw, "action"));

    [Theory]
    [InlineData("List", ComponentSketchAction.List)]
    [InlineData("add", ComponentSketchAction.Add)]
    [InlineData("Delete", ComponentSketchAction.Delete)]
    public void EnumParser_ComponentSketchAction_Valid(string raw, ComponentSketchAction expected) =>
        Assert.Equal(expected, EnumParser.ParseStrict<ComponentSketchAction>(raw, "action"));

    [Theory]
    [InlineData("Rename", SketchBlockAction.Rename)]
    [InlineData("delete", SketchBlockAction.Delete)]
    [InlineData("Copy", SketchBlockAction.Copy)]
    [InlineData("AddView", SketchBlockAction.AddView)]
    [InlineData("DeleteView", SketchBlockAction.DeleteView)]
    public void EnumParser_SketchBlockAction_Valid(string raw, SketchBlockAction expected) =>
        Assert.Equal(expected, EnumParser.ParseStrict<SketchBlockAction>(raw, "action"));

    [Theory]
    [InlineData("List", SketchBlockOccurrenceAction.List)]
    [InlineData("move", SketchBlockOccurrenceAction.Move)]
    [InlineData("Transform", SketchBlockOccurrenceAction.Transform)]
    [InlineData("SetLabel", SketchBlockOccurrenceAction.SetLabel)]
    [InlineData("Unblock", SketchBlockOccurrenceAction.Unblock)]
    [InlineData("Delete", SketchBlockOccurrenceAction.Delete)]
    public void EnumParser_SketchBlockOccurrenceAction_Valid(string raw, SketchBlockOccurrenceAction expected) =>
        Assert.Equal(expected, EnumParser.ParseStrict<SketchBlockOccurrenceAction>(raw, "action"));

    [Theory]
    [InlineData("TopLeft", BlockLabelOriginLocation.TopLeft)]
    [InlineData("middlecenter", BlockLabelOriginLocation.MiddleCenter)]
    [InlineData("UnderRight", BlockLabelOriginLocation.UnderRight)]
    public void EnumParser_BlockLabelOriginLocation_Valid(string raw, BlockLabelOriginLocation expected) =>
        Assert.Equal(expected, EnumParser.ParseStrict<BlockLabelOriginLocation>(raw, "originLocation"));

    [Fact]
    public void EnumParser_RejectsInvalidAndNumericValues()
    {
        Assert.Throws<ArgumentException>(() => EnumParser.ParseStrict<AssemblyLayoutAction>("0", "action"));
        Assert.Throws<ArgumentException>(() => EnumParser.ParseStrict<ComponentSketchAction>("Hide", "action"));
        Assert.Throws<ArgumentException>(() => EnumParser.ParseStrict<SketchBlockAction>("2", "action"));
        Assert.Throws<ArgumentException>(() => EnumParser.ParseStrict<SketchBlockOccurrenceAction>("Explode", "action"));
        Assert.Throws<ArgumentException>(() => EnumParser.ParseStrict<BlockLabelOriginLocation>("4", "originLocation"));
    }

    [Fact]
    public async Task SolidEdgeBackend_ValidatesAllTier7Issue28InputsBeforeSta()
    {
        await using var backend = LiveTestBackendFactory.Create();

        // CreateAssemblyLayout
        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.CreateAssemblyLayoutAsync(null!));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.CreateAssemblyLayoutAsync(new CreateAssemblyLayoutRequest((StandardPlane)99)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.CreateAssemblyLayoutAsync(new CreateAssemblyLayoutRequest(PlaneOffsetMm: double.NaN)));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.CreateAssemblyLayoutAsync(new CreateAssemblyLayoutRequest(Name: "  ")));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.CreateAssemblyLayoutAsync(new CreateAssemblyLayoutRequest(Geometry: new BlockGeometry2D(LinesMm: [new LineSegment2D(new Point2D(0, 0), new Point2D(0, 0))]))));

        // ManageAssemblyLayout
        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.ManageAssemblyLayoutAsync(null!));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.ManageAssemblyLayoutAsync(new ManageAssemblyLayoutRequest((AssemblyLayoutAction)99, "1")));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.ManageAssemblyLayoutAsync(new ManageAssemblyLayoutRequest(AssemblyLayoutAction.Delete, "  ")));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.ManageAssemblyLayoutAsync(new ManageAssemblyLayoutRequest(AssemblyLayoutAction.Rename, "1")));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.ManageAssemblyLayoutAsync(new ManageAssemblyLayoutRequest(AssemblyLayoutAction.SetVisible, "1")));

        // ManageComponentSketch
        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.ManageComponentSketchAsync(null!));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.ManageComponentSketchAsync(new ComponentSketchRequest((ComponentSketchAction)99)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.ManageComponentSketchAsync(new ComponentSketchRequest(ComponentSketchAction.Add, PlaneOffsetMm: double.PositiveInfinity)));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.ManageComponentSketchAsync(new ComponentSketchRequest(ComponentSketchAction.Delete, NameOrIndex: " ")));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.ManageComponentSketchAsync(new ComponentSketchRequest(ComponentSketchAction.Add, Geometry: new BlockGeometry2D(CirclesMm: [new Circle2D(0, 0, -5)]))));

        // CreateSketchBlock
        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.CreateSketchBlockAsync(null!));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.CreateSketchBlockAsync(new CreateSketchBlockRequest()));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.CreateSketchBlockAsync(new CreateSketchBlockRequest(Name: "A", ImportFilePath: "x.par")));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.CreateSketchBlockAsync(new CreateSketchBlockRequest(Name: "A", OriginXMm: double.NaN)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.CreateSketchBlockAsync(new CreateSketchBlockRequest(Name: "A", OriginYMm: double.PositiveInfinity)));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.CreateSketchBlockAsync(new CreateSketchBlockRequest(ImportFilePath: "x.par", OriginXMm: 5)));
        await Assert.ThrowsAsync<FileNotFoundException>(() => backend.CreateSketchBlockAsync(new CreateSketchBlockRequest(ImportFilePath: Path.Combine(Path.GetTempPath(), $"missing_{Guid.NewGuid():N}.dft"))));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.CreateSketchBlockAsync(new CreateSketchBlockRequest(Name: "A", Geometry: new BlockGeometry2D(PolygonsMm: [[new Point2D(0, 0), new Point2D(10, 0)]]))));

        // ManageSketchBlock
        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.ManageSketchBlockAsync(null!));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.ManageSketchBlockAsync(new ManageSketchBlockRequest((SketchBlockAction)99, "B")));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.ManageSketchBlockAsync(new ManageSketchBlockRequest(SketchBlockAction.Delete, " ")));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.ManageSketchBlockAsync(new ManageSketchBlockRequest(SketchBlockAction.Rename, "B")));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.ManageSketchBlockAsync(new ManageSketchBlockRequest(SketchBlockAction.Copy, "B", NewName: "   ")));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.ManageSketchBlockAsync(new ManageSketchBlockRequest(SketchBlockAction.AddView, "B")));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.ManageSketchBlockAsync(new ManageSketchBlockRequest(SketchBlockAction.DeleteView, "B")));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.ManageSketchBlockAsync(new ManageSketchBlockRequest(SketchBlockAction.AddView, "B", ViewName: "V2", ViewOriginYMm: double.NaN)));

        // AddSketchBlockLabel
        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.AddSketchBlockLabelAsync(null!));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddSketchBlockLabelAsync(new AddSketchBlockLabelRequest("", "L", "V")));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.AddSketchBlockLabelAsync(new AddSketchBlockLabelRequest("B", " ", "V")));
        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.AddSketchBlockLabelAsync(new AddSketchBlockLabelRequest("B", "L", null!)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddSketchBlockLabelAsync(new AddSketchBlockLabelRequest("B", "L", "V", OriginLocation: (BlockLabelOriginLocation)99)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddSketchBlockLabelAsync(new AddSketchBlockLabelRequest("B", "L", "V", AngleDeg: double.NaN)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.AddSketchBlockLabelAsync(new AddSketchBlockLabelRequest("B", "L", "V", OriginYMm: double.NaN)));

        // PlaceSketchBlock
        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.PlaceSketchBlockAsync(null!));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.PlaceSketchBlockAsync(new PlaceSketchBlockRequest(" ")));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.PlaceSketchBlockAsync(new PlaceSketchBlockRequest("B", Scale: 0)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.PlaceSketchBlockAsync(new PlaceSketchBlockRequest("B", RotationDeg: double.PositiveInfinity)));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.PlaceSketchBlockAsync(new PlaceSketchBlockRequest("B", TargetSketchOrLayoutNameOrIndex: "1", CreateSketchPlane: StandardPlane.TopXY)));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.PlaceSketchBlockAsync(new PlaceSketchBlockRequest("B", LabelOverrides: new Dictionary<string, string> { ["  "] = "X" })));

        // ManageSketchBlockOccurrence
        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.ManageSketchBlockOccurrenceAsync(null!));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.ManageSketchBlockOccurrenceAsync(new ManageSketchBlockOccurrenceRequest((SketchBlockOccurrenceAction)99)));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.ManageSketchBlockOccurrenceAsync(new ManageSketchBlockOccurrenceRequest(SketchBlockOccurrenceAction.Move)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.ManageSketchBlockOccurrenceAsync(new ManageSketchBlockOccurrenceRequest(SketchBlockOccurrenceAction.Move, OccurrenceNameOrIndex: "1", OriginXMm: 10)));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.ManageSketchBlockOccurrenceAsync(new ManageSketchBlockOccurrenceRequest(SketchBlockOccurrenceAction.Transform, OccurrenceNameOrIndex: "1")));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.ManageSketchBlockOccurrenceAsync(new ManageSketchBlockOccurrenceRequest(SketchBlockOccurrenceAction.Transform, OccurrenceNameOrIndex: "1", Scale: -2)));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.ManageSketchBlockOccurrenceAsync(new ManageSketchBlockOccurrenceRequest(SketchBlockOccurrenceAction.SetLabel, OccurrenceNameOrIndex: "1")));
        await Assert.ThrowsAsync<ArgumentNullException>(() => backend.ManageSketchBlockOccurrenceAsync(new ManageSketchBlockOccurrenceRequest(SketchBlockOccurrenceAction.SetLabel, OccurrenceNameOrIndex: "1", LabelName: "PartNo")));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.ManageSketchBlockOccurrenceAsync(new ManageSketchBlockOccurrenceRequest(SketchBlockOccurrenceAction.Unblock)));
        await Assert.ThrowsAsync<ArgumentException>(() => backend.ManageSketchBlockOccurrenceAsync(new ManageSketchBlockOccurrenceRequest(SketchBlockOccurrenceAction.Delete)));
    }

    [Fact]
    public async Task RecordingCadBackend_Tier7Issue28_RecordsAllCalls()
    {
        await using var backend = new RecordingCadBackend();
        await backend.CreateNewAssemblyAsync();

        await backend.CreateAssemblyLayoutAsync(new CreateAssemblyLayoutRequest(StandardPlane.TopXY));
        await backend.ListAssemblyLayoutsAsync();
        await backend.ManageAssemblyLayoutAsync(new ManageAssemblyLayoutRequest(AssemblyLayoutAction.Rename, "1", "MasterLayout"));
        await backend.ManageComponentSketchAsync(new ComponentSketchRequest(ComponentSketchAction.Add));
        await backend.CreateSketchBlockAsync(new CreateSketchBlockRequest("Motor"));
        await backend.ListSketchBlocksAsync();
        await backend.ManageSketchBlockAsync(new ManageSketchBlockRequest(SketchBlockAction.AddView, "Motor", ViewName: "Side"));
        await backend.AddSketchBlockLabelAsync(new AddSketchBlockLabelRequest("Motor", "PartNo", "NEMA-17"));
        await backend.PlaceSketchBlockAsync(new PlaceSketchBlockRequest("Motor", Scale: 1.5, RotationDeg: 45));
        await backend.ManageSketchBlockOccurrenceAsync(new ManageSketchBlockOccurrenceRequest(SketchBlockOccurrenceAction.Move, OccurrenceNameOrIndex: "1", OriginXMm: 10, OriginYMm: 20));

        Assert.Contains("CreateAssemblyLayout(TopXY,False)", backend.CallLog);
        Assert.Contains("ListAssemblyLayouts()", backend.CallLog);
        Assert.Contains("ManageAssemblyLayout(Rename,1)", backend.CallLog);
        Assert.Contains("ManageComponentSketch(Add)", backend.CallLog);
        Assert.Contains("CreateSketchBlock(Motor)", backend.CallLog);
        Assert.Contains("ListSketchBlocks()", backend.CallLog);
        Assert.Contains("ManageSketchBlock(AddView,Motor)", backend.CallLog);
        Assert.Contains("AddSketchBlockLabel(Motor,PartNo)", backend.CallLog);
        Assert.Contains("PlaceSketchBlock(Motor,1.5,45)", backend.CallLog);
        Assert.Contains("ManageSketchBlockOccurrence(Move)", backend.CallLog);
    }

    // =========================================================================
    // Live Solid Edge 2026 Integration Tests (SOLIDEDGE_LIVE_TESTS=1)
    // =========================================================================

    [Fact]
    public async Task LiveSolidEdge_Tier7Issue28_PartAndSheetMetal_SketchBlocksViewsLabelsOccurrencesAndComponentSketches()
    {
        if (!IsLiveEnabled) return;

        await using var backend = LiveTestBackendFactory.Create();
        await backend.ConnectAsync(launchIfNotRunning: true, visible: true);
        try
        {
            // 1. PartDocument: SketchBlock + Geometry + Label + Secondary View + Copy/Rename/DeleteView
            await backend.CreateNewPartAsync();
            // Assembly layouts must reject Part documents
            await Assert.ThrowsAsync<InvalidOperationException>(() => backend.CreateAssemblyLayoutAsync(new CreateAssemblyLayoutRequest()));

            var blkGeom = new BlockGeometry2D(
                LinesMm:
                [
                    new LineSegment2D(new Point2D(-20, -20), new Point2D(20, -20)),
                    new LineSegment2D(new Point2D(20, -20), new Point2D(20, 20)),
                    new LineSegment2D(new Point2D(20, 20), new Point2D(-20, 20)),
                    new LineSegment2D(new Point2D(-20, 20), new Point2D(-20, -20))
                ],
                CirclesMm: [new Circle2D(0, 0, 20)]);

            var createBlk = await backend.CreateSketchBlockAsync(new CreateSketchBlockRequest("MotorFootprint", Geometry: blkGeom));
            Assert.True(createBlk.Success);

            var lblRes = await backend.AddSketchBlockLabelAsync(new AddSketchBlockLabelRequest(
                "MotorFootprint", "PartNo", "NEMA-17", "Stepper motor frame", 0, 25));
            Assert.True(lblRes.Success);

            var addViewRes = await backend.ManageSketchBlockAsync(new ManageSketchBlockRequest(
                SketchBlockAction.AddView, "MotorFootprint", ViewName: "SideView",
                ViewGeometry: new BlockGeometry2D(LinesMm:
                [
                    new LineSegment2D(new Point2D(-20, 0), new Point2D(20, 0)),
                    new LineSegment2D(new Point2D(20, 0), new Point2D(20, 40))
                ])));
            Assert.True(addViewRes.Success);

            var blocks = await backend.ListSketchBlocksAsync();
            Assert.Single(blocks);
            Assert.Equal("MotorFootprint", blocks[0].Name);
            Assert.Equal(5, blocks[0].DefaultViewGeometryCount);
            Assert.Equal(1, blocks[0].DefaultViewLabelCount);
            Assert.Equal(2, blocks[0].ViewNames.Count);

            // Place 2 occurrences into a newly created standalone Sketch
            var p1 = await backend.PlaceSketchBlockAsync(new PlaceSketchBlockRequest(
                "MotorFootprint", OriginXMm: 50, OriginYMm: 30, Scale: 1.5, RotationDeg: 45,
                CreateSketchPlane: StandardPlane.TopXY,
                LabelOverrides: new Dictionary<string, string> { ["PartNo"] = "NEMA-23" }));
            Assert.True(p1.Success);
            var p1Info = Assert.IsType<SketchBlockOccurrenceInfo>(p1.Details);
            Assert.True(Math.Abs(p1Info.OriginXMm - 50.0) < 0.1);
            Assert.True(Math.Abs(p1Info.OriginYMm - 30.0) < 0.1);
            Assert.True(Math.Abs(p1Info.ScaleFactor - 1.5) < 0.01);
            Assert.True(Math.Abs(p1Info.RotationDeg - 45.0) < 0.2);

            var p2 = await backend.PlaceSketchBlockAsync(new PlaceSketchBlockRequest(
                "MotorFootprint", OriginXMm: 140, OriginYMm: 30, ViewName: "SideView"));
            Assert.True(p2.Success);
            var p2Info = Assert.IsType<SketchBlockOccurrenceInfo>(p2.Details);
            Assert.Equal("SideView", p2Info.ViewName);

            var occList = await backend.ManageSketchBlockOccurrenceAsync(new ManageSketchBlockOccurrenceRequest(SketchBlockOccurrenceAction.List));
            Assert.Equal(2, occList.Count);
            Assert.Contains(occList.Occurrences[0].Labels, l => l.Name == "PartNo" && l.DisplayedText == "NEMA-23");

            // Move, Transform (including wrap-around > 540°!), and SetLabel on occurrence #1
            var moved = await backend.ManageSketchBlockOccurrenceAsync(new ManageSketchBlockOccurrenceRequest(
                SketchBlockOccurrenceAction.Move, OccurrenceNameOrIndex: "1", OriginXMm: 75, OriginYMm: 45));
            Assert.True(Math.Abs(moved.Occurrences[0].OriginXMm - 75) < 0.1);
            Assert.True(Math.Abs(moved.Occurrences[0].OriginYMm - 45) < 0.1);

            var transformed = await backend.ManageSketchBlockOccurrenceAsync(new ManageSketchBlockOccurrenceRequest(
                SketchBlockOccurrenceAction.Transform, OccurrenceNameOrIndex: "1", Scale: 2.0, RotationDeg: 90));
            Assert.True(Math.Abs(transformed.Occurrences[0].ScaleFactor - 2.0) < 0.01);
            Assert.True(Math.Abs(transformed.Occurrences[0].RotationDeg - 90.0) < 0.2);
            var wrapped = await backend.ManageSketchBlockOccurrenceAsync(new ManageSketchBlockOccurrenceRequest(
                SketchBlockOccurrenceAction.Transform, OccurrenceNameOrIndex: "1", RotationDeg: 720));
            Assert.True(Math.Abs(((wrapped.Occurrences[0].RotationDeg % 360.0) + 360.0) % 360.0) < 0.2);

            var relabeled = await backend.ManageSketchBlockOccurrenceAsync(new ManageSketchBlockOccurrenceRequest(
                SketchBlockOccurrenceAction.SetLabel, OccurrenceNameOrIndex: "1", LabelName: "PartNo", LabelValue: "NEMA-34"));
            Assert.Contains(relabeled.Occurrences[0].Labels, l => l.Name == "PartNo" && l.DisplayedText == "NEMA-34");

            // Unblock occurrence #2 (SideView, 2 lines) & assert geometry released into host profile
            var unblocked = await backend.ManageSketchBlockOccurrenceAsync(new ManageSketchBlockOccurrenceRequest(
                SketchBlockOccurrenceAction.Unblock, OccurrenceNameOrIndex: "2"));
            Assert.Equal(1, unblocked.Count);
            Assert.Contains("geometry 0 -> 2", unblocked.Message);
            var deletedOcc = await backend.ManageSketchBlockOccurrenceAsync(new ManageSketchBlockOccurrenceRequest(
                SketchBlockOccurrenceAction.Delete, OccurrenceNameOrIndex: "1"));
            Assert.Equal(0, deletedOcc.Count);

            // Copy, verify full cloned fidelity (geometry, label, views, ScaleDimAndAnnot), Rename, DeleteView, Delete
            var copied = await backend.ManageSketchBlockAsync(new ManageSketchBlockRequest(
                SketchBlockAction.Copy, "MotorFootprint", NewName: "MotorCopy"));
            Assert.True(copied.Success);
            var renamed = await backend.ManageSketchBlockAsync(new ManageSketchBlockRequest(
                SketchBlockAction.Rename, "MotorCopy", NewName: "MotorRenamed"));
            Assert.True(renamed.Success);
            var afterCopyBlocks = await backend.ListSketchBlocksAsync();
            Assert.Equal(2, afterCopyBlocks.Count);
            var clonedInfo = afterCopyBlocks.Single(b => b.Name == "MotorRenamed");
            Assert.Equal(5, clonedInfo.DefaultViewGeometryCount);
            Assert.Equal(1, clonedInfo.DefaultViewLabelCount);
            Assert.Equal(2, clonedInfo.ViewNames.Count);
            Assert.True(clonedInfo.ScaleDimensionsAndAnnotations);

            await backend.ManageSketchBlockAsync(new ManageSketchBlockRequest(SketchBlockAction.DeleteView, "MotorFootprint", ViewName: "SideView"));
            var origAfterDelView = (await backend.ListSketchBlocksAsync()).Single(b => b.Name == "MotorFootprint");
            Assert.Single(origAfterDelView.ViewNames);
            await backend.ManageSketchBlockAsync(new ManageSketchBlockRequest(SketchBlockAction.Delete, "MotorRenamed"));
            Assert.Single(await backend.ListSketchBlocksAsync());

            // ComponentSketches Add + PlaceBlock + List + Delete on .par
            var csAdd = await backend.ManageComponentSketchAsync(new ComponentSketchRequest(
                ComponentSketchAction.Add, StandardPlane.TopXY,
                Geometry: new BlockGeometry2D(CirclesMm: [new Circle2D(0, 0, 30)])));
            Assert.Equal(1, csAdd.Count);
            Assert.Equal(1, csAdd.Sketches[0].CircleCount);
            var csPlace = await backend.PlaceSketchBlockAsync(new PlaceSketchBlockRequest(
                "MotorFootprint", OriginXMm: 20, OriginYMm: 20, TargetComponentSketch: true));
            Assert.True(csPlace.Success);
            var csList = await backend.ManageComponentSketchAsync(new ComponentSketchRequest(ComponentSketchAction.List));
            Assert.Equal(1, csList.Sketches[0].BlockOccurrenceCount);
            var csDel = await backend.ManageComponentSketchAsync(new ComponentSketchRequest(ComponentSketchAction.Delete, NameOrIndex: "1"));
            Assert.Equal(0, csDel.Count);
            await backend.CloseDocumentAsync(saveChanges: false, forceDiscard: true);

            // 2. SheetMetalDocument: SketchBlock + ComponentSketch
            await backend.CreateNewSheetMetalAsync(thicknessMm: 2.0, bendRadiusMm: 2.0, kFactor: 0.33);
            await backend.CreateSketchBlockAsync(new CreateSketchBlockRequest("PunchSym", Geometry: new BlockGeometry2D(CirclesMm: [new Circle2D(0, 0, 10)])));
            var smCs = await backend.ManageComponentSketchAsync(new ComponentSketchRequest(ComponentSketchAction.Add, StandardPlane.TopXY));
            Assert.Equal(1, smCs.Count);
            var smPlace = await backend.PlaceSketchBlockAsync(new PlaceSketchBlockRequest("PunchSym", OriginXMm: 10, OriginYMm: 10, TargetComponentSketch: true));
            Assert.True(smPlace.Success);
            var smOccs = await backend.ManageSketchBlockOccurrenceAsync(new ManageSketchBlockOccurrenceRequest(SketchBlockOccurrenceAction.List, TargetComponentSketch: true));
            Assert.Equal(1, smOccs.Count);
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
        }
    }

    [Fact]
    public async Task LiveSolidEdge_Tier7Issue28_Assembly_LayoutsComponentLayoutsAndBlocks()
    {
        if (!IsLiveEnabled) return;

        await using var backend = LiveTestBackendFactory.Create();
        await backend.ConnectAsync(launchIfNotRunning: true, visible: true);
        try
        {
            await backend.CreateNewAssemblyAsync();
            // ComponentSketches must reject Assembly documents
            await Assert.ThrowsAsync<InvalidOperationException>(() => backend.ManageComponentSketchAsync(new ComponentSketchRequest(ComponentSketchAction.List)));

            var layGeom = new BlockGeometry2D(
                PolygonsMm: [[new Point2D(-50, -30), new Point2D(50, -30), new Point2D(50, 30), new Point2D(-50, 30)]],
                CirclesMm: [new Circle2D(0, 0, 20)]);
            var lay1 = await backend.CreateAssemblyLayoutAsync(new CreateAssemblyLayoutRequest(StandardPlane.TopXY, Geometry: layGeom));
            Assert.True(lay1.Success);

            var lay2 = await backend.CreateAssemblyLayoutAsync(new CreateAssemblyLayoutRequest(StandardPlane.FrontXZ, IsComponentLayout: true));
            Assert.True(lay2.Success);

            var lay3 = await backend.CreateAssemblyLayoutAsync(new CreateAssemblyLayoutRequest(StandardPlane.TopXY, PlaneOffsetMm: 25.0));
            Assert.True(lay3.Success);

            var layouts = await backend.ListAssemblyLayoutsAsync();
            Assert.Equal(3, layouts.Count);
            Assert.Equal(4, layouts[0].LineCount);
            Assert.Equal(1, layouts[0].CircleCount);

            // Create an Assembly SketchBlock with label, place inside Layout #1, update label & unblock
            await backend.CreateSketchBlockAsync(new CreateSketchBlockRequest("AssyNode", Geometry: new BlockGeometry2D(CirclesMm: [new Circle2D(0, 0, 16)])));
            await backend.AddSketchBlockLabelAsync(new AddSketchBlockLabelRequest("AssyNode", "Tag", "NODE-A"));
            var placed = await backend.PlaceSketchBlockAsync(new PlaceSketchBlockRequest("AssyNode", OriginXMm: 30, OriginYMm: 0, TargetSketchOrLayoutNameOrIndex: "1"));
            Assert.True(placed.Success);

            var occs = await backend.ManageSketchBlockOccurrenceAsync(new ManageSketchBlockOccurrenceRequest(
                SketchBlockOccurrenceAction.SetLabel, TargetSketchOrLayoutNameOrIndex: "1",
                OccurrenceNameOrIndex: "1", LabelName: "Tag", LabelValue: "NODE-B"));
            Assert.Equal(1, occs.Count);
            Assert.Contains(occs.Occurrences[0].Labels, l => l.Name == "Tag" && l.DisplayedText == "NODE-B");

            var unblk = await backend.ManageSketchBlockOccurrenceAsync(new ManageSketchBlockOccurrenceRequest(
                SketchBlockOccurrenceAction.Unblock, TargetSketchOrLayoutNameOrIndex: "1", OccurrenceNameOrIndex: "1"));
            Assert.Equal(0, unblk.Count);
            Assert.Contains("geometry 5 -> 6", unblk.Message);

            // ComponentLayouts enforces one-per-plane: ReturnExisting=true reuses lay2 (FrontXZ) without duplicating
            var reused = await backend.CreateAssemblyLayoutAsync(new CreateAssemblyLayoutRequest(StandardPlane.FrontXZ, IsComponentLayout: true, ReturnExisting: true));
            Assert.True(reused.Success);
            Assert.Contains("ReturnedExistingLayout", reused.Message);
            Assert.Equal(3, (await backend.ListAssemblyLayoutsAsync()).Count);

            // Rename + SetVisible on offset layout
            var renLay = await backend.ManageAssemblyLayoutAsync(new ManageAssemblyLayoutRequest(AssemblyLayoutAction.Rename, "3", NewName: "OffsetPlan"));
            Assert.True(renLay.Success);
            Assert.Contains((await backend.ListAssemblyLayoutsAsync()), l => l.Name == "OffsetPlan");
            var visLay = await backend.ManageAssemblyLayoutAsync(new ManageAssemblyLayoutRequest(AssemblyLayoutAction.SetVisible, "OffsetPlan", Visible: false));
            Assert.True(visLay.Success);

            // Delete offset layout via ManageAssemblyLayout
            var delLay = await backend.ManageAssemblyLayoutAsync(new ManageAssemblyLayoutRequest(AssemblyLayoutAction.Delete, "OffsetPlan"));
            Assert.True(delLay.Success);
            Assert.Equal(2, (await backend.ListAssemblyLayoutsAsync()).Count);
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
        }
    }
}
