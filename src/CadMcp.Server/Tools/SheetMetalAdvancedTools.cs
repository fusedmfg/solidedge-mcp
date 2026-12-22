using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization;
using CadMcp.Core.Abstractions;
using CadMcp.Core.Models;
using ModelContextProtocol.Server;

namespace CadMcp.Server.Tools;

[McpServerToolType]
public sealed class SheetMetalAdvancedTools(ICadBackend cad)
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) }
    };

    [McpServerTool(Name = "cad_add_lofted_flange"), Description("Create a base or secondary sheet metal lofted flange transitioning between 2 open cross-section profiles (OpenPolyline, OpenArc, or OpenRectangle with seam gap — e.g. U-channel or square-to-round hopper).")]
    public async Task<string> AddLoftedFlangeAsync(
        [Description("JSON array of exactly 2 LoftedFlangeSection objects, e.g. [{\"shape\":\"OpenRectangle\",\"planeOffsetMm\":0,\"widthMm\":80,\"depthMm\":80,\"gapMm\":1},{\"shape\":\"OpenArc\",\"planeOffsetMm\":80,\"radiusMm\":25,\"startAngleDeg\":-89,\"sweepAngleDeg\":358}].")] string sectionsJson,
        [Description(ToolDescriptions.PlaneWithDatum)] string basePlane = "TopXY",
        [Description("Inside bend radius (mm, default 1.5).")] double bendRadiusMm = 1.5,
        [Description("Neutral K-factor in (0, 1] (default 0.33).")] double neutralFactor = 0.33,
        [Description("Flip material thickness side (default false).")] bool flipThicknessSide = false,
        CancellationToken ct = default)
    {
        var sections = JsonSerializer.Deserialize<List<LoftedFlangeSection>>(sectionsJson, JsonOpts)
            ?? throw new ArgumentException("Invalid sectionsJson.", nameof(sectionsJson));
        var req = new LoftedFlangeRequest(sections, PlaneReference.Parse(basePlane), bendRadiusMm, neutralFactor, flipThicknessSide);
        var res = await cad.AddLoftedFlangeAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_add_multi_edge_flange"), Description("Add a simultaneous sheet metal multi-edge flange with automatic corner mitering, optional partial width control, and bend relief across one or more 1-based thickness-boundary edges.")]
    public async Task<string> AddMultiEdgeFlangeAsync(
        [Description("JSON array of 1-based edge indices from cad_query_edges, e.g. [5, 7].")] string edgeIndicesJson,
        [Description("Flange length (mm).")] double lengthMm,
        [Description("Bend angle in (0, 180) degrees (default 90).")] double bendAngleDeg = 90.0,
        [Description("Optional inside bend radius (mm).")] double? insideRadiusMm = null,
        [Description("Flip flange bend side (default false).")] bool flipSide = false,
        [Description("Automatically miter colliding adjacent flange corners (default true).")] bool applyMiter = true,
        [Description("Width mode: FullEdge (default), CenterOfEdge, StartOnEndEdge, EndOnEndEdge, or FromBothEndsOfEdge.")] string widthType = "FullEdge",
        [Description("Width or first offset (mm) for CenterOfEdge/StartOnEndEdge/EndOnEndEdge/FromBothEndsOfEdge.")] double? widthOrOffset1Mm = null,
        [Description("Second offset (mm) for FromBothEndsOfEdge.")] double? widthOrOffset2Mm = null,
        [Description("Optional bend relief type: Square, Round, or None.")] string? bendReliefType = null,
        [Description("Optional bend relief width (mm).")] double? bendReliefWidthMm = null,
        [Description("Optional bend relief depth (mm).")] double? bendReliefDepthMm = null,
        CancellationToken ct = default)
    {
        var indices = JsonSerializer.Deserialize<List<int>>(edgeIndicesJson, JsonOpts)
            ?? throw new ArgumentException("Invalid edgeIndicesJson.", nameof(edgeIndicesJson));
        var parsedWidth = EnumParser.ParseStrict<MultiEdgeFlangeWidthType>(widthType, nameof(widthType));
        SheetMetalBendReliefType? parsedRelief = string.IsNullOrWhiteSpace(bendReliefType)
            ? null
            : EnumParser.ParseStrict<SheetMetalBendReliefType>(bendReliefType, nameof(bendReliefType));
        var req = new MultiEdgeFlangeRequest(
            indices, lengthMm, bendAngleDeg, insideRadiusMm, flipSide, applyMiter,
            parsedWidth, widthOrOffset1Mm, widthOrOffset2Mm, parsedRelief, bendReliefWidthMm, bendReliefDepthMm);
        var res = await cad.AddMultiEdgeFlangeAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_add_sheet_metal_drawn_cutout"), Description("Add a formed sheet metal drawn cutout (open-bottom stamped pocket) using a Circle, Rectangle, or Polygon profile.")]
    public async Task<string> AddSheetMetalDrawnCutoutAsync(
        [Description("Profile shape: Circle, Rectangle, or Polygon.")] string shapeType,
        [Description("Drawn cutout depth (mm).")] double depthMm,
        [Description("Center X in mm (for Circle/Rectangle).")] double centerXMm = 0,
        [Description("Center Y in mm (for Circle/Rectangle).")] double centerYMm = 0,
        [Description("Circle diameter in mm (when shapeType=Circle).")] double? diameterMm = null,
        [Description("Rectangle width in mm (when shapeType=Rectangle).")] double? widthMm = null,
        [Description("Rectangle depth/height in mm (when shapeType=Rectangle).")] double? profileDepthMm = null,
        [Description("JSON array of 2D points in mm (when shapeType=Polygon).")] string? polygonPointsJson = null,
        [Description("Optional die radius (mm, default 1.5).")] double? dieRadiusMm = null,
        [Description("Sidewall taper angle in degrees [0, 89), default 0.")] double taperAngleDeg = 0,
        [Description("Optional profile corner radius (mm).")] double? profileCornerRadiusMm = null,
        [Description("Round cutout die edges (default true).")] bool roundEdges = true,
        [Description("Round vertical profile corners (default false).")] bool roundCorners = false,
        [Description("Place material outside the profile instead of inside (default false).")] bool materialOutside = false,
        [Description(ToolDescriptions.PlaneWithDatumAndFace)] string plane = "TopXY",
        [Description("Optional plane offset (mm).")] double planeOffsetMm = 0,
        [Description("Flip cutout depth direction (default false).")] bool flipDepthSide = false,
        CancellationToken ct = default)
    {
        IReadOnlyList<Point2D>? poly = string.IsNullOrWhiteSpace(polygonPointsJson)
            ? null
            : JsonSerializer.Deserialize<List<Point2D>>(polygonPointsJson, JsonOpts)
                ?? throw new ArgumentException("Invalid polygonPointsJson.", nameof(polygonPointsJson));
        var req = new SheetMetalDrawnCutoutRequest(
            shapeType, depthMm, centerXMm, centerYMm, diameterMm, widthMm, profileDepthMm, poly,
            dieRadiusMm, taperAngleDeg, profileCornerRadiusMm, roundEdges, roundCorners, materialOutside,
            PlaneReference.Parse(plane), planeOffsetMm, flipDepthSide);
        var res = await cad.AddSheetMetalDrawnCutoutAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_add_break_corner"), Description("Chamfer or round sheet metal thickness corner edges (BreakCorner). Omit edgeIndicesJson to auto-select all thickness edges up to maxAutoEdgeLengthMm.")]
    public async Task<string> AddBreakCornerAsync(
        [Description("Optional JSON array of 1-based corner edge indices from cad_query_edges (omit to auto-select thickness edges).")] string? edgeIndicesJson = null,
        [Description("Corner break type: Chamfer (default) or Round.")] string cornerType = "Chamfer",
        [Description("Chamfer setback or fillet radius (mm, default 3.0).")] double setbackOrRadiusMm = 3.0,
        [Description("Max edge length (mm) for auto-selecting thickness corner edges when edgeIndicesJson is omitted (default 10.0).")] double maxAutoEdgeLengthMm = 10.0,
        CancellationToken ct = default)
    {
        IReadOnlyList<int>? indices = string.IsNullOrWhiteSpace(edgeIndicesJson)
            ? null
            : JsonSerializer.Deserialize<List<int>>(edgeIndicesJson, JsonOpts)
                ?? throw new ArgumentException("Invalid edgeIndicesJson.", nameof(edgeIndicesJson));
        var parsedType = EnumParser.ParseStrict<BreakCornerType>(cornerType, nameof(cornerType));
        var req = new BreakCornerRequest(indices, parsedType, setbackOrRadiusMm, maxAutoEdgeLengthMm);
        var res = await cad.AddBreakCornerAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_add_sheet_metal_bend"), Description("Insert a sheet metal bend along an open 2D bend line on the specified plane or face.")]
    public async Task<string> AddSheetMetalBendAsync(
        [Description("Bend line start X (mm).")] double startXMm,
        [Description("Bend line start Y (mm).")] double startYMm,
        [Description("Bend line end X (mm).")] double endXMm,
        [Description("Bend line end Y (mm).")] double endYMm,
        [Description("Bend angle in (0, 180) degrees (default 90).")] double bendAngleDeg = 90.0,
        [Description(ToolDescriptions.PlaneWithDatumAndFace)] string plane = "TopXY",
        [Description("Optional plane offset (mm).")] double planeOffsetMm = 0,
        [Description("Optional inside bend radius (mm).")] double? bendRadiusMm = null,
        [Description("Bend plastic-zone location: Symmetric (default), Inside, Outside, Left, or Right.")] string bendLocation = "Symmetric",
        [Description("Move the left side of the bend line instead of the right (default false).")] bool moveLeft = false,
        [Description("Reverse bend normal direction (default false).")] bool reverseNormal = false,
        CancellationToken ct = default)
    {
        var parsedLoc = EnumParser.ParseStrict<SheetMetalBendLocation>(bendLocation, nameof(bendLocation));
        var req = new SheetMetalBendRequest(
            new Point2D(startXMm, startYMm), new Point2D(endXMm, endYMm), bendAngleDeg,
            PlaneReference.Parse(plane), planeOffsetMm, bendRadiusMm, parsedLoc, moveLeft, reverseNormal);
        var res = await cad.AddSheetMetalBendAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_change_bend_angle"), Description("Modify the included angle of an existing cylindrical sheet metal bend relative to a stationary planar reference face.")]
    public async Task<string> ChangeBendAngleAsync(
        [Description("Target included angle between flanges in (0, 180) degrees.")] double includedAngleDeg,
        [Description("Optional 1-based cylindrical bend face index (omit to auto-select first cylindrical bend).")] int? bendFaceIndex = null,
        [Description("Optional 1-based planar reference face index (omit to auto-select largest planar face).")] int? referenceFaceIndex = null,
        CancellationToken ct = default)
    {
        var req = new ChangeBendAngleRequest(includedAngleDeg, bendFaceIndex, referenceFaceIndex);
        var res = await cad.ChangeBendAngleAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_add_bend_bulge_relief"), Description("Add a Circular, UShaped, or VShaped bend bulge relief cutout at the end of a cylindrical sheet metal bend to prevent cracking/bulging in thicker sheet metal.")]
    public async Task<string> AddBendBulgeReliefAsync(
        [Description("Relief shape: UShaped (default), Circular, or VShaped.")] string shape = "UShaped",
        [Description("Relief radius (mm, default 1.5).")] double radiusMm = 1.5,
        [Description("Relief width (mm, default 3.0).")] double widthMm = 3.0,
        [Description("Relief depth (mm, default 2.0).")] double depthMm = 2.0,
        [Description("Optional 1-based outer cylindrical bend face index (omit to auto-select largest cylindrical bend).")] int? bendFaceIndex = null,
        [Description("Optional 1-based edge index on the bend face whose StartVertex defines the relief end (omit to auto-probe).")] int? endVertexIndex = null,
        CancellationToken ct = default)
    {
        var parsedShape = EnumParser.ParseStrict<BendBulgeReliefShape>(shape, nameof(shape));
        var req = new BendBulgeReliefRequest(parsedShape, radiusMm, widthMm, depthMm, bendFaceIndex, endVertexIndex);
        var res = await cad.AddBendBulgeReliefAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_add_tab_and_slot"), Description("Create a self-fixturing sheet metal Tab and Slot feature between a tab body edge and a mating planar slot face (supports multi-body sheet metal parts).")]
    public async Task<string> AddTabAndSlotAsync(
        [Description("1-based edge index on the tab body where tabs are generated.")] int tabEdgeIndex,
        [Description("1-based planar face index on the slot body where mating slots are cut.")] int slotFaceIndex,
        [Description("Number of tabs (default 3).")] int numberOfTabs = 3,
        [Description("Length of each tab (mm, default 10).")] double tabLengthMm = 10.0,
        [Description("Spacing between tabs (mm, default 20).")] double tabSpacingMm = 20.0,
        [Description("Start offset from edge start (mm, default 8).")] double startOffsetMm = 8.0,
        [Description("End offset from edge end (mm, default 8).")] double endOffsetMm = 8.0,
        [Description("Tab extrusion height / slot depth (mm, default 2).")] double tabHeightMm = 2.0,
        [Description("Pattern distribution: Fit (default) or Fill.")] string patternType = "Fit",
        [Description("Slot clearance gap mode: Single (default) or Multiple.")] string gapType = "Single",
        [Description("Slot length clearance gap (mm, default 0.25).")] double slotLengthGapMm = 0.25,
        [Description("Slot width clearance gap (mm, default 0.25).")] double slotWidthGapMm = 0.25,
        [Description("Slot depth clearance gap (mm, default 0.25).")] double slotDepthGapMm = 0.25,
        [Description("Tab corner treatment: None (default), Round, or Chamfer.")] string tabTreatment = "None",
        [Description("Tab corner treatment size (mm, default 0).")] double tabTreatmentSizeMm = 0.0,
        [Description("Slot corner treatment: None (default), Round, or Chamfer.")] string slotTreatment = "None",
        [Description("Slot corner treatment size (mm, default 0).")] double slotTreatmentSizeMm = 0.0,
        [Description("Optional tab body name or 1-based index (defaults to active body).")] string? tabBodyNameOrIndex = null,
        [Description("Optional slot body name or 1-based index (defaults to body 1 in multi-body parts).")] string? slotBodyNameOrIndex = null,
        [Description("Use the edge EndVertex instead of StartVertex as pattern origin (default false).")] bool reverseStartVertex = false,
        CancellationToken ct = default)
    {
        var req = new TabAndSlotRequest(
            tabEdgeIndex, slotFaceIndex, numberOfTabs, tabLengthMm, tabSpacingMm,
            startOffsetMm, endOffsetMm, tabHeightMm,
            EnumParser.ParseStrict<TabAndSlotPatternType>(patternType, nameof(patternType)),
            EnumParser.ParseStrict<TabAndSlotGapType>(gapType, nameof(gapType)),
            slotLengthGapMm, slotWidthGapMm, slotDepthGapMm,
            EnumParser.ParseStrict<TabAndSlotTreatmentType>(tabTreatment, nameof(tabTreatment)),
            tabTreatmentSizeMm,
            EnumParser.ParseStrict<TabAndSlotTreatmentType>(slotTreatment, nameof(slotTreatment)),
            slotTreatmentSizeMm,
            tabBodyNameOrIndex, slotBodyNameOrIndex, reverseStartVertex);
        var res = await cad.AddTabAndSlotAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_match_flange_face"), Description("Extend or trim a planar sheet metal flange face to match a target reference plane or datum plane with optional offset.")]
    public async Task<string> MatchFlangeFaceAsync(
        [Description("1-based planar flange face index from cad_query_faces.")] int flangeFaceIndex,
        [Description(ToolDescriptions.PlaneWithDatumAndFace)] string targetPlane = "RightYZ",
        [Description("Offset of the target plane (mm, default 0).")] double targetPlaneOffsetMm = 0,
        [Description("Optional match offset distance from target plane (mm, default 0).")] double offsetMm = 0,
        [Description("Flip match offset side (default false).")] bool flipOffsetSide = false,
        CancellationToken ct = default)
    {
        var req = new MatchFlangeFaceRequest(flangeFaceIndex, PlaneReference.Parse(targetPlane), targetPlaneOffsetMm, offsetMm, flipOffsetSide);
        var res = await cad.MatchFlangeFaceAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_delete_sheet_metal_faces"), Description("Remove system-generated sheet metal relief faces or zero-radius bend faces (DelSMFaces).")]
    public async Task<string> DeleteSheetMetalFacesAsync(
        [Description("Face type to delete: ZeroBendRadius, SystemRelief, or Both (default).")] string deleteType = "Both",
        CancellationToken ct = default)
    {
        var parsedType = EnumParser.ParseStrict<DeleteSheetMetalFaceType>(deleteType, nameof(deleteType));
        var res = await cad.DeleteSheetMetalFacesAsync(parsedType, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_add_rip_edges"), Description("Rip sharp corner edges on a thin-walled solid model (.psm or .par) as a preparation step before cad_convert_to_sheet_metal.")]
    public async Task<string> AddRipEdgesAsync(
        [Description("JSON array of 1-based corner edge indices to rip, e.g. [1, 2, 3, 4].")] string edgeIndicesJson,
        CancellationToken ct = default)
    {
        var indices = JsonSerializer.Deserialize<List<int>>(edgeIndicesJson, JsonOpts)
            ?? throw new ArgumentException("Invalid edgeIndicesJson.", nameof(edgeIndicesJson));
        var res = await cad.AddRipEdgesAsync(new RipEdgesRequest(indices), ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_convert_to_sheet_metal"), Description("Convert a thin-walled solid body in a Sheet Metal (.psm) document into a native parametric sheet metal model with bends (ConvToSMs). Rip closed corners first with cad_add_rip_edges.")]
    public async Task<string> ConvertToSheetMetalAsync(
        [Description("Optional 1-based planar stationary reference face index (omit to auto-select largest planar face).")] int? referenceFaceIndex = null,
        [Description("Optional JSON array of 1-based bend edge indices (omit to convert all eligible sharp edges).")] string? bendEdgeIndicesJson = null,
        [Description("Bend relief type: Rectangular (default), Fillet, or Rip.")] string bendReliefType = "Rectangular",
        [Description("Bend relief width (mm, default 2.0).")] double bendReliefWidthMm = 2.0,
        [Description("Bend relief length (mm, default 2.0).")] double bendReliefLengthMm = 2.0,
        CancellationToken ct = default)
    {
        IReadOnlyList<int>? bendEdges = string.IsNullOrWhiteSpace(bendEdgeIndicesJson)
            ? null
            : JsonSerializer.Deserialize<List<int>>(bendEdgeIndicesJson, JsonOpts)
                ?? throw new ArgumentException("Invalid bendEdgeIndicesJson.", nameof(bendEdgeIndicesJson));
        var parsedRelief = EnumParser.ParseStrict<ConvertToSheetMetalBendReliefType>(bendReliefType, nameof(bendReliefType));
        var req = new ConvertToSheetMetalRequest(referenceFaceIndex, bendEdges, parsedRelief, bendReliefWidthMm, bendReliefLengthMm);
        var res = await cad.ConvertToSheetMetalAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_manage_flat_pattern"), Description("Manage the in-document Sheet Metal FlatPatternModel (Get, Create, Update, SetCutSizeLimits, ActivateFlat, ActivateFormed, or Delete) and inspect unfolded cut-size dimensions and violation status.")]
    public async Task<string> ManageFlatPatternAsync(
        [Description("Action: Get (default), Create, Update, SetCutSizeLimits, ActivateFlat, ActivateFormed, or Delete.")] string action = "Get",
        [Description("Optional 1-based planar stationary reference face index for Create.")] int? referenceFaceIndex = null,
        [Description("Optional 1-based reference edge index for Create.")] int? referenceEdgeIndex = null,
        [Description("Flattening model type for Create: Developable (default), NonDevelopable, or FlattenAnything.")] string modelType = "Developable",
        [Description("Optional maximum X cut size limit (mm; required with maxCutSizeYMm for SetCutSizeLimits).")] double? maxCutSizeXMm = null,
        [Description("Optional maximum Y cut size limit (mm; required with maxCutSizeXMm for SetCutSizeLimits).")] double? maxCutSizeYMm = null,
        [Description("Show flat pattern cut-size range box (default false).")] bool showRangeBox = false,
        [Description("Trigger cut-size violation alarm on X limit (default false).")] bool alarmOnX = false,
        [Description("Trigger cut-size violation alarm on Y limit (default false).")] bool alarmOnY = false,
        CancellationToken ct = default)
    {
        var req = new FlatPatternRequest(
            EnumParser.ParseStrict<FlatPatternAction>(action, nameof(action)),
            referenceFaceIndex,
            referenceEdgeIndex,
            EnumParser.ParseStrict<FlatPatternModelType>(modelType, nameof(modelType)),
            maxCutSizeXMm,
            maxCutSizeYMm,
            showRangeBox,
            alarmOnX,
            alarmOnY);
        var res = await cad.ManageFlatPatternAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }
}
