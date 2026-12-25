using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization;
using CadMcp.Core.Abstractions;
using CadMcp.Core.Models;
using ModelContextProtocol.Server;

namespace CadMcp.Server.Tools;

[McpServerToolType]
public sealed class LayoutAndBlockTools(ICadBackend cad)
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) }
    };

    [McpServerTool(Name = "cad_create_assembly_layout"), Description("Create a top-down 2D assembly layout sketch on an assembly reference plane (AssemblyDocument.Layouts.Add or ComponentLayouts.Add).")]
    public async Task<string> CreateAssemblyLayoutAsync(
        [Description("Standard assembly plane: " + ToolDescriptions.BuiltInPlanes)] string plane = "TopXY",
        [Description("Plane offset in mm (default 0).")] double planeOffsetMm = 0.0,
        [Description("Create via ComponentLayouts collection instead of Layouts (default false; both share the same backing collection).")] bool isComponentLayout = false,
        [Description("Return existing layout on that plane instead of failing (default false).")] bool returnExisting = false,
        [Description("Optional JSON BlockGeometry2D object with linesMm, circlesMm, and/or polygonsMm in mm.")] string? geometryJson = null,
        [Description("Optional custom name for the created layout.")] string? name = null,
        CancellationToken ct = default)
    {
        var geom = DeserializeOptional<BlockGeometry2D>(geometryJson, nameof(geometryJson));
        var req = new CreateAssemblyLayoutRequest(
            EnumParser.ParseStrict<StandardPlane>(plane, nameof(plane)),
            planeOffsetMm, isComponentLayout, returnExisting, geom, name);
        var res = await cad.CreateAssemblyLayoutAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_list_assembly_layouts"), Description("List all top-down assembly layouts and their 2D geometry and block occurrence counts on the active .asm document.")]
    public async Task<string> ListAssemblyLayoutsAsync(CancellationToken ct = default)
    {
        var res = await cad.ListAssemblyLayoutsAsync(ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_manage_assembly_layout"), Description("Delete, rename, or toggle visibility of an assembly layout by name or 1-based index.")]
    public async Task<string> ManageAssemblyLayoutAsync(
        [Description("Action: Delete, Rename, or SetVisible.")] string action,
        [Description("Layout name or 1-based index from cad_list_assembly_layouts.")] string nameOrIndex,
        [Description("New name (required for Rename).")] string? newName = null,
        [Description("Visibility flag (required for SetVisible).")] bool? visible = null,
        CancellationToken ct = default)
    {
        var req = new ManageAssemblyLayoutRequest(
            EnumParser.ParseStrict<AssemblyLayoutAction>(action, nameof(action)),
            nameOrIndex, newName, visible);
        var res = await cad.ManageAssemblyLayoutAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_manage_component_sketch"), Description("List, add, or delete Part/Sheet Metal ComponentSketches (doc.ComponentSketches) on the active .par or .psm document.")]
    public async Task<string> ManageComponentSketchAsync(
        [Description("Action: List (default), Add, or Delete.")] string action = "List",
        [Description("Optional plane for Add (default TopXY): " + ToolDescriptions.PlaneWithDatumAndFace)] string? plane = null,
        [Description("Offset in mm from plane for Add (default 0).")] double planeOffsetMm = 0.0,
        [Description("Optional JSON BlockGeometry2D object with linesMm, circlesMm, and/or polygonsMm in mm.")] string? geometryJson = null,
        [Description("Component sketch name or 1-based index (required for Delete).")] string? nameOrIndex = null,
        CancellationToken ct = default)
    {
        PlaneReference? parsedPlane = string.IsNullOrWhiteSpace(plane) ? null : PlaneReference.Parse(plane);
        var geom = DeserializeOptional<BlockGeometry2D>(geometryJson, nameof(geometryJson));
        var req = new ComponentSketchRequest(
            EnumParser.ParseStrict<ComponentSketchAction>(action, nameof(action)),
            parsedPlane, planeOffsetMm, geom, nameOrIndex);
        var res = await cad.ManageComponentSketchAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_create_sketch_block"), Description("Create a reusable Sketch Block definition (doc.Blocks.Add or AddBlockByFile) on the active .par, .psm, or .asm document.")]
    public async Task<string> CreateSketchBlockAsync(
        [Description("Block name (mutually exclusive with importFilePath).")] string? name = null,
        [Description("Block origin X in mm (default 0).")] double originXMm = 0.0,
        [Description("Block origin Y in mm (default 0).")] double originYMm = 0.0,
        [Description("Scale dimensions and annotations when block is scaled (default true).")] bool scaleDimensionsAndAnnotations = true,
        [Description("Optional JSON BlockGeometry2D object to draw into the block DefaultView.")] string? geometryJson = null,
        [Description("Optional external file path for AddBlockByFile (mutually exclusive with name).")] string? importFilePath = null,
        CancellationToken ct = default)
    {
        var geom = DeserializeOptional<BlockGeometry2D>(geometryJson, nameof(geometryJson));
        var req = new CreateSketchBlockRequest(name, originXMm, originYMm, scaleDimensionsAndAnnotations, geom, importFilePath);
        var res = await cad.CreateSketchBlockAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_list_sketch_blocks"), Description("List all Sketch Block definitions, their views, occurrence counts, geometry counts, and label counts on the active .par, .psm, or .asm document.")]
    public async Task<string> ListSketchBlocksAsync(CancellationToken ct = default)
    {
        var res = await cad.ListSketchBlocksAsync(ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_manage_sketch_block"), Description("Rename, delete, copy a Sketch Block definition, or add/delete alternate SketchBlockViews (doc.Blocks / blk.Views).")]
    public async Task<string> ManageSketchBlockAsync(
        [Description("Action: Rename, Delete, Copy, AddView, or DeleteView.")] string action,
        [Description("Block name or 1-based index from cad_list_sketch_blocks.")] string blockNameOrIndex,
        [Description("New name (required for Rename; optional for Copy).")] string? newName = null,
        [Description("View name (required for AddView and DeleteView).")] string? viewName = null,
        [Description("View origin X in mm (for AddView, default 0).")] double viewOriginXMm = 0.0,
        [Description("View origin Y in mm (for AddView, default 0).")] double viewOriginYMm = 0.0,
        [Description("Optional JSON BlockGeometry2D object for AddView.")] string? viewGeometryJson = null,
        CancellationToken ct = default)
    {
        var geom = DeserializeOptional<BlockGeometry2D>(viewGeometryJson, nameof(viewGeometryJson));
        var req = new ManageSketchBlockRequest(
            EnumParser.ParseStrict<SketchBlockAction>(action, nameof(action)),
            blockNameOrIndex, newName, viewName, viewOriginXMm, viewOriginYMm, geom);
        var res = await cad.ManageSketchBlockAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_add_sketch_block_label"), Description("Add an attribute label (SketchBlockLabels.Add) to a Sketch Block view.")]
    public async Task<string> AddSketchBlockLabelAsync(
        [Description("Block name or 1-based index from cad_list_sketch_blocks.")] string blockNameOrIndex,
        [Description("Label name (e.g. PartNo).")] string labelName,
        [Description("Default label text value.")] string value,
        [Description("Optional label description.")] string description = "",
        [Description("Label origin X in mm (default 0).")] double originXMm = 0.0,
        [Description("Label origin Y in mm (default 0).")] double originYMm = 0.0,
        [Description("Origin alignment: TopLeft, TopCenter, TopRight, MiddleLeft, MiddleCenter (default), MiddleRight, BottomLeft, BottomCenter, BottomRight, UnderLeft, UnderCenter, UnderRight.")] string originLocation = "MiddleCenter",
        [Description("Visible in placed block occurrences (default true).")] bool visibleInOccurrence = true,
        [Description("Global label shared across occurrences (default false).")] bool global = false,
        [Description("Prompt user on placement (default false).")] bool prompt = false,
        [Description("Lock label position (default false).")] bool positionLocked = false,
        [Description("Label text rotation angle in degrees (default 0).")] double angleDeg = 0.0,
        [Description("Optional view name (omit to target DefaultView).")] string? viewName = null,
        CancellationToken ct = default)
    {
        var req = new AddSketchBlockLabelRequest(
            blockNameOrIndex, labelName, value, description, originXMm, originYMm,
            EnumParser.ParseStrict<BlockLabelOriginLocation>(originLocation, nameof(originLocation)),
            visibleInOccurrence, global, prompt, positionLocked, angleDeg, viewName);
        var res = await cad.AddSketchBlockLabelAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_place_sketch_block"), Description("Place an occurrence of a Sketch Block (Profile.BlockOccurrences.Add) into an Assembly Layout, Part/Sheet Metal Sketch, or ComponentSketch.")]
    public async Task<string> PlaceSketchBlockAsync(
        [Description("Block name or 1-based index from cad_list_sketch_blocks.")] string blockName,
        [Description("Placement origin X in mm (default 0).")] double originXMm = 0.0,
        [Description("Placement origin Y in mm (default 0).")] double originYMm = 0.0,
        [Description("Optional view name (omit to use DefaultView).")] string? viewName = null,
        [Description("Uniform scale factor (> 0, default 1.0).")] double scale = 1.0,
        [Description("Rotation angle in degrees (default 0).")] double rotationDeg = 0.0,
        [Description("Optional host sketch/component-sketch/layout name or 1-based index (omit for latest).")] string? targetSketchOrLayoutNameOrIndex = null,
        [Description("Set true to target doc.ComponentSketches on .par/.psm (default false).")] bool targetComponentSketch = false,
        [Description("Optional plane to create a new standalone sketch for placement on .par/.psm (mutually exclusive with targetSketchOrLayoutNameOrIndex): " + ToolDescriptions.PlaneWithDatumAndFace)] string? createSketchPlane = null,
        [Description("Offset in mm for createSketchPlane (default 0).")] double createSketchPlaneOffsetMm = 0.0,
        [Description("Optional JSON object of label name->value overrides, e.g. {\"PartNo\":\"NEMA-23\"}.")] string? labelOverridesJson = null,
        CancellationToken ct = default)
    {
        PlaneReference? parsedPlane = string.IsNullOrWhiteSpace(createSketchPlane) ? null : PlaneReference.Parse(createSketchPlane);
        var overrides = DeserializeOptional<Dictionary<string, string>>(labelOverridesJson, nameof(labelOverridesJson));
        var req = new PlaceSketchBlockRequest(
            blockName, originXMm, originYMm, viewName, scale, rotationDeg,
            targetSketchOrLayoutNameOrIndex, targetComponentSketch, parsedPlane, createSketchPlaneOffsetMm, overrides);
        var res = await cad.PlaceSketchBlockAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_manage_sketch_block_occurrence"), Description("List, move, transform (scale/rotate), update labels, unblock (explode), or delete Sketch Block occurrences in a host Sketch, ComponentSketch, or Assembly Layout.")]
    public async Task<string> ManageSketchBlockOccurrenceAsync(
        [Description("Action: List (default), Move, Transform, SetLabel, Unblock, or Delete.")] string action = "List",
        [Description("Optional host sketch/component-sketch/layout name or 1-based index (omit for latest).")] string? targetSketchOrLayoutNameOrIndex = null,
        [Description("Set true to target doc.ComponentSketches on .par/.psm (default false).")] bool targetComponentSketch = false,
        [Description("Occurrence name or 1-based index (required for Move, Transform, SetLabel, Unblock, Delete).")] string? occurrenceNameOrIndex = null,
        [Description("Target origin X in mm (for Move).")] double? originXMm = null,
        [Description("Target origin Y in mm (for Move).")] double? originYMm = null,
        [Description("Target scale factor > 0 (for Transform).")] double? scale = null,
        [Description("Target rotation angle in degrees (for Transform).")] double? rotationDeg = null,
        [Description("Label name (required for SetLabel).")] string? labelName = null,
        [Description("New label value (required for SetLabel).")] string? labelValue = null,
        CancellationToken ct = default)
    {
        var req = new ManageSketchBlockOccurrenceRequest(
            EnumParser.ParseStrict<SketchBlockOccurrenceAction>(action, nameof(action)),
            targetSketchOrLayoutNameOrIndex, targetComponentSketch, occurrenceNameOrIndex,
            originXMm, originYMm, scale, rotationDeg, labelName, labelValue);
        var res = await cad.ManageSketchBlockOccurrenceAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    private static T? DeserializeOptional<T>(string? json, string paramName) where T : class
    {
        if (string.IsNullOrWhiteSpace(json) || string.Equals(json.Trim(), "null", StringComparison.OrdinalIgnoreCase))
            return null;
        return JsonSerializer.Deserialize<T>(json.Trim(), JsonOpts)
            ?? throw new ArgumentException($"Invalid {paramName}.", paramName);
    }
}
