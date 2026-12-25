using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization;
using CadMcp.Core.Abstractions;
using CadMcp.Core.Models;
using ModelContextProtocol.Server;

namespace CadMcp.Server.Tools;

[McpServerToolType]
public sealed class PlasticMoldTools(ICadBackend cad)
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) }
    };

    [McpServerTool(Name = "cad_add_mounting_boss"), Description("Add one or more plastic mounting bosses with optional mounting holes, stiffening ribs, draft, and rounds (Model.MountingBossCollection.Add, Ordered mode).")]
    public async Task<string> AddMountingBossAsync(
        [Description("JSON array of 2D boss center locations in mm, e.g. [{\"x\":20,\"y\":20}].")] string locationsJson,
        [Description("Outer boss diameter in mm (> 0).")] double bossDiameterMm,
        [Description(ToolDescriptions.PlaneWithDatumAndFace)] string plane = "TopXY",
        [Description("Plane offset in mm from the reference plane (default 0; e.g. 25 above a plate).")] double planeOffsetMm = 0.0,
        [Description("Flip boss projection direction (default false = toward -normal / wall below offset plane).")] bool flipSide = false,
        [Description("Enable central mounting hole (default true).")] bool mountingHoleEnabled = true,
        [Description("Optional mounting hole diameter in mm (must be < bossDiameterMm).")] double? mountingHoleDiameterMm = null,
        [Description("Optional mounting hole depth in mm.")] double? mountingHoleDepthMm = null,
        [Description("Enable radial stiffening ribs (default false).")] bool ribsEnabled = false,
        [Description("Number of stiffening ribs (1..64, default 4).")] int numberOfRibs = 4,
        [Description("Optional rib thickness in mm.")] double? ribThicknessMm = null,
        [Description("Optional rib offset from boss top in mm.")] double? ribOffsetMm = null,
        [Description("Optional rib radial extent in mm.")] double? ribExtentMm = null,
        [Description("Rib grade angle in degrees (default 0).")] double ribGradeDeg = 0.0,
        [Description("Rib taper angle in degrees (default 0).")] double ribTaperDeg = 0.0,
        [Description("Enable draft angle on boss wall (default false).")] bool draftEnabled = false,
        [Description("Draft angle in degrees (0, 45) when draftEnabled=true.")] double draftAngleDeg = 0.0,
        [Description("Enable fillet rounds on boss (default false).")] bool roundEnabled = false,
        [Description("Round radius in mm (> 0) when roundEnabled=true.")] double roundRadiusMm = 0.0,
        CancellationToken ct = default)
    {
        var locs = JsonSerializer.Deserialize<List<Point2D>>(locationsJson, JsonOpts)
            ?? throw new ArgumentException("Invalid locationsJson.", nameof(locationsJson));
        var req = new MountingBossRequest(
            locs, bossDiameterMm, PlaneReference.Parse(plane), planeOffsetMm, flipSide,
            mountingHoleEnabled, mountingHoleDiameterMm, mountingHoleDepthMm,
            ribsEnabled, numberOfRibs, ribThicknessMm, ribOffsetMm, ribExtentMm, ribGradeDeg, ribTaperDeg,
            draftEnabled, draftAngleDeg, roundEnabled, roundRadiusMm);
        var res = await cad.AddMountingBossAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_add_vent"), Description("Create a plastic enclosure vent cutout with optional ribs, spars, draft, and rounds (Model.Vents, Ordered mode).")]
    public async Task<string> AddVentAsync(
        [Description("Vent boundary shape: Circle, Rectangle, or Polygon.")] string boundaryShape,
        [Description(ToolDescriptions.PlaneWithDatumAndFace)] string plane = "TopXY",
        [Description("Plane offset in mm (default 0).")] double planeOffsetMm = 0.0,
        [Description("Extent type: ThroughAll (default), Finite, or ThroughNext.")] string extentType = "ThroughAll",
        [Description("Cutout depth in mm (required when extentType=Finite).")] double? extentDepthMm = null,
        [Description("Reverse cut direction (default false = -normal into wall below plane).")] bool reverseDirection = false,
        [Description("Boundary center X in mm (for Circle/Rectangle).")] double centerXMm = 0.0,
        [Description("Boundary center Y in mm (for Circle/Rectangle).")] double centerYMm = 0.0,
        [Description("Circle boundary diameter in mm.")] double? diameterMm = null,
        [Description("Rectangle boundary width in mm.")] double? widthMm = null,
        [Description("Rectangle boundary depth in mm.")] double? depthMm = null,
        [Description("JSON array of 2D polygon boundary points in mm (for Polygon).")] string? polygonPointsJson = null,
        [Description("Optional JSON array of rib line segments, e.g. [{\"startMm\":{\"x\":-25,\"y\":0},\"endMm\":{\"x\":25,\"y\":0}}].")] string? ribsJson = null,
        [Description("Rib thickness in mm (required when ribsJson is provided).")] double? ribThicknessMm = null,
        [Description("Rib offset in mm (default 0).")] double ribOffsetMm = 0.0,
        [Description("Rib depth in mm (required when ribsJson is provided).")] double? ribDepthMm = null,
        [Description("Rib extension in mm (default 0).")] double ribExtensionMm = 0.0,
        [Description("Optional JSON array of circular spars, e.g. [{\"centerXMm\":0,\"centerYMm\":0,\"diameterMm\":24}].")] string? sparCirclesJson = null,
        [Description("Optional JSON array of linear spar segments.")] string? sparLinesJson = null,
        [Description("Spar thickness in mm (required when spars are provided).")] double? sparThicknessMm = null,
        [Description("Spar offset in mm (default 0).")] double sparOffsetMm = 0.0,
        [Description("Spar depth in mm (required when spars are provided).")] double? sparDepthMm = null,
        [Description("Spar extension in mm (default 0).")] double sparExtensionMm = 0.0,
        [Description("Enable draft on vent walls (default false).")] bool draftEnabled = false,
        [Description("Draft angle in degrees (0, 45) when draftEnabled=true.")] double draftAngleDeg = 0.0,
        [Description("Draft from outside edges (default true).")] bool draftFromOutsideEdges = true,
        [Description("Draft side outward instead of inward (default false).")] bool draftOutward = false,
        [Description("Enable fillet rounds on vent edges (default false).")] bool roundEnabled = false,
        [Description("Round radius in mm (> 0) when roundEnabled=true.")] double roundRadiusMm = 0.0,
        CancellationToken ct = default)
    {
        IReadOnlyList<Point2D>? poly = string.IsNullOrWhiteSpace(polygonPointsJson)
            ? null
            : JsonSerializer.Deserialize<List<Point2D>>(polygonPointsJson, JsonOpts)
                ?? throw new ArgumentException("Invalid polygonPointsJson.", nameof(polygonPointsJson));
        IReadOnlyList<LineSegment2D>? ribs = string.IsNullOrWhiteSpace(ribsJson)
            ? null
            : JsonSerializer.Deserialize<List<LineSegment2D>>(ribsJson, JsonOpts)
                ?? throw new ArgumentException("Invalid ribsJson.", nameof(ribsJson));
        IReadOnlyList<Circle2D>? sparCircles = string.IsNullOrWhiteSpace(sparCirclesJson)
            ? null
            : JsonSerializer.Deserialize<List<Circle2D>>(sparCirclesJson, JsonOpts)
                ?? throw new ArgumentException("Invalid sparCirclesJson.", nameof(sparCirclesJson));
        IReadOnlyList<LineSegment2D>? sparLines = string.IsNullOrWhiteSpace(sparLinesJson)
            ? null
            : JsonSerializer.Deserialize<List<LineSegment2D>>(sparLinesJson, JsonOpts)
                ?? throw new ArgumentException("Invalid sparLinesJson.", nameof(sparLinesJson));

        var req = new VentRequest(
            boundaryShape, PlaneReference.Parse(plane), planeOffsetMm,
            EnumParser.ParseStrict<VentExtentType>(extentType, nameof(extentType)),
            extentDepthMm, reverseDirection, centerXMm, centerYMm, diameterMm, widthMm, depthMm, poly,
            ribs, ribThicknessMm, ribOffsetMm, ribDepthMm, ribExtensionMm,
            sparCircles, sparLines, sparThicknessMm, sparOffsetMm, sparDepthMm, sparExtensionMm,
            draftEnabled, draftAngleDeg, draftFromOutsideEdges, draftOutward, roundEnabled, roundRadiusMm);
        var res = await cad.AddVentAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_add_lip"), Description("Add a mating plastic lip or groove along thin-walled enclosure rim edges (Model.Lips.Add, Ordered mode).")]
    public async Task<string> AddLipAsync(
        [Description("JSON array of 1-based rim edge indices from cad_query_edges.")] string edgeIndicesJson,
        [Description("1-based side wall face index from cad_query_faces.")] int sideFaceIndex,
        [Description("1-based rim cap face index from cad_query_faces.")] int capFaceIndex,
        [Description("Lip or groove width in mm (> 0).")] double widthMm,
        [Description("Lip or groove height/depth in mm (> 0).")] double heightMm,
        [Description("Feature type: Lip (default) or Groove.")] string lipType = "Lip",
        CancellationToken ct = default)
    {
        var edges = JsonSerializer.Deserialize<List<int>>(edgeIndicesJson, JsonOpts)
            ?? throw new ArgumentException("Invalid edgeIndicesJson.", nameof(edgeIndicesJson));
        var req = new LipRequest(
            edges, sideFaceIndex, capFaceIndex, widthMm, heightMm,
            EnumParser.ParseStrict<LipFeatureType>(lipType, nameof(lipType)));
        var res = await cad.AddLipAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_add_emboss"), Description("Emboss a target body using one or more intersecting punch tool bodies (Model.EmbossFeatures.Add, Ordered mode).")]
    public async Task<string> AddEmbossAsync(
        [Description("Target body name or 1-based index from cad_list_bodies.")] string targetBody,
        [Description("JSON array of punch tool body names or 1-based indices, e.g. [\"2\"].")] string toolBodiesJson,
        [Description("Thicken the embossed region (default true).")] bool thicken = true,
        [Description("Flip emboss side (default false).")] bool flipSide = false,
        [Description("Clearance between tool and die in mm (>= 0, default 0).")] double clearanceMm = 0.0,
        [Description("Emboss wall thickness in mm (> 0, default 2.0).")] double thicknessMm = 2.0,
        [Description("Add die-side rounding (default false).")] bool addDieRounding = false,
        [Description("Die rounding radius in mm (> 0 when addDieRounding=true).")] double dieRadiusMm = 0.0,
        [Description("Add punch corner rounding (default false).")] bool addPunchCornerRounding = false,
        [Description("Punch corner rounding radius in mm (> 0 when addPunchCornerRounding=true).")] double punchSideRadiusMm = 0.0,
        CancellationToken ct = default)
    {
        var tools = JsonSerializer.Deserialize<List<string>>(toolBodiesJson, JsonOpts)
            ?? throw new ArgumentException("Invalid toolBodiesJson.", nameof(toolBodiesJson));
        var req = new EmbossRequest(
            targetBody, tools, thicken, flipSide, clearanceMm, thicknessMm,
            addDieRounding, dieRadiusMm, addPunchCornerRounding, punchSideRadiusMm);
        var res = await cad.AddEmbossAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_add_enclosure"), Description("Create a simplified box or cylindrical enclosure body around selected faces or the active body (Models.AddLocalSimplifyEnclosure, Ordered mode).")]
    public async Task<string> AddEnclosureAsync(
        [Description("Enclosure shape: Box (default), InsideCylinder, or OutsideCylinder.")] string shapeType = "Box",
        [Description("Orientation reference plane: " + ToolDescriptions.PlaneWithDatumAndFace)] string orientationPlane = "TopXY",
        [Description("Offset from orientation plane in mm (default 0).")] double planeOffsetMm = 0.0,
        [Description("Optional JSON array of 1-based face indices (omit to enclose all faces of the active body).")] string? faceIndicesJson = null,
        [Description("Name for the created enclosure design body (default Enclosure).")] string bodyName = "Enclosure",
        CancellationToken ct = default)
    {
        IReadOnlyList<int>? faceIndices = string.IsNullOrWhiteSpace(faceIndicesJson)
            ? null
            : JsonSerializer.Deserialize<List<int>>(faceIndicesJson, JsonOpts)
                ?? throw new ArgumentException("Invalid faceIndicesJson.", nameof(faceIndicesJson));
        var req = new EnclosureRequest(
            EnumParser.ParseStrict<EnclosureShapeType>(shapeType, nameof(shapeType)),
            PlaneReference.Parse(orientationPlane),
            planeOffsetMm,
            faceIndices,
            bodyName);
        var res = await cad.AddEnclosureAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_add_parting_surface"), Description("Create a mold parting construction surface extruded from model parting edges relative to a reference plane (Constructions.PartingSurfaces.Add, Ordered mode).")]
    public async Task<string> AddPartingSurfaceAsync(
        [Description("JSON array of 1-based parting edge indices from cad_query_edges.")] string edgeIndicesJson,
        [Description("Reference plane for parting surface pull direction: " + ToolDescriptions.PlaneWithDatumAndFace)] string referencePlane = "TopXY",
        [Description("Parting surface extension distance in mm (> 0, default 10).")] double distanceMm = 10.0,
        [Description("Flip parting surface extension side (default false = Right, true = Left).")] bool flipSide = false,
        CancellationToken ct = default)
    {
        var edges = JsonSerializer.Deserialize<List<int>>(edgeIndicesJson, JsonOpts)
            ?? throw new ArgumentException("Invalid edgeIndicesJson.", nameof(edgeIndicesJson));
        var req = new PartingSurfaceRequest(edges, PlaneReference.Parse(referencePlane), distanceMm, flipSide);
        var res = await cad.AddPartingSurfaceAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_add_parting_split"), Description("Split curved solid faces along mold silhouette parting curves relative to a parting plane (Model.PartingSplits.AddPartingSplit, Ordered mode).")]
    public async Task<string> AddPartingSplitAsync(
        [Description("JSON array of 1-based face indices from cad_query_faces to split.")] string faceIndicesJson,
        [Description("Parting plane: " + ToolDescriptions.PlaneWithDatumAndFace)] string partingPlane = "TopXY",
        [Description("Parting plane offset in mm (default 0).")] double planeOffsetMm = 0.0,
        CancellationToken ct = default)
    {
        var faces = JsonSerializer.Deserialize<List<int>>(faceIndicesJson, JsonOpts)
            ?? throw new ArgumentException("Invalid faceIndicesJson.", nameof(faceIndicesJson));
        var req = new PartingSplitRequest(faces, PlaneReference.Parse(partingPlane), planeOffsetMm);
        var res = await cad.AddPartingSplitAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }
}
