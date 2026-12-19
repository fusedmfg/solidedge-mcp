using System.ComponentModel;
using System.Text.Json;
using CadMcp.Core.Abstractions;
using CadMcp.Core.Models;
using ModelContextProtocol.Server;

namespace CadMcp.Server.Tools;

[McpServerToolType]
public sealed class AssemblyTools(ICadBackend cad)
{
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };

    [McpServerTool(Name = "cad_check_interference"), Description("Run Solid Edge 3D interference analysis on the active assembly (.asm) across all visible/active occurrences or between specified occurrence sets, returning status, count, checked document name, and colliding occurrence Pairs (OccurrenceA, OccurrenceB, Confirmed).")]
    public async Task<string> CheckInterferenceAsync(
        [Description("Optional JSON array of occurrence names for Set 1 (omit or null to check all visible/active occurrences).")] string? set1OccurrencesJson = null,
        [Description("Optional JSON array of occurrence names for Set 2 (required only when comparisonMode is Set1VsSet2).")] string? set2OccurrencesJson = null,
        [Description("Comparison mode: Set1VsAllOther (default), Set1VsVisible, Set1VsItself, or Set1VsSet2.")] string comparisonMode = "Set1VsAllOther",
        [Description("Include hidden occurrences when set1OccurrencesJson is omitted/null (default false).")] bool includeHidden = false,
        CancellationToken ct = default)
    {
        IReadOnlyList<string>? set1 = ParseOptionalStringListJson(set1OccurrencesJson, nameof(set1OccurrencesJson));
        IReadOnlyList<string>? set2 = ParseOptionalStringListJson(set2OccurrencesJson, nameof(set2OccurrencesJson));

        var mode = EnumParser.ParseStrict<InterferenceComparisonMode>(comparisonMode, nameof(comparisonMode));
        var res = await cad.CheckInterferenceAsync(set1, set2, mode, includeHidden, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    private static IReadOnlyList<string>? ParseOptionalStringListJson(string? json, string paramName)
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;
        string trimmed = json.Trim();
        if (string.Equals(trimmed, "null", StringComparison.OrdinalIgnoreCase))
            return null;
        return JsonSerializer.Deserialize<List<string>>(trimmed, JsonOpts)
            ?? throw new ArgumentException($"Invalid {paramName}.", paramName);
    }

    [McpServerTool(Name = "cad_get_occurrence_transform"), Description("Get the 3D position (mm), Euler rotation angles (deg), visibility, and BOM inclusion state of an assembly occurrence.")]
    public async Task<string> GetOccurrenceTransformAsync(
        [Description("Occurrence name from cad_list_occurrences.")] string occurrenceName,
        CancellationToken ct = default)
    {
        var res = await cad.GetOccurrenceTransformAsync(occurrenceName, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_set_occurrence_transform"), Description("Set the 3D position (mm) and Euler rotation angles (deg) of an assembly occurrence.")]
    public async Task<string> SetOccurrenceTransformAsync(
        [Description("Occurrence name from cad_list_occurrences.")] string occurrenceName,
        [Description("Origin X coordinate (mm).")] double xMm,
        [Description("Origin Y coordinate (mm).")] double yMm,
        [Description("Origin Z coordinate (mm).")] double zMm,
        [Description("Rotation about X axis (degrees).")] double rotXDeg = 0,
        [Description("Rotation about Y axis (degrees).")] double rotYDeg = 0,
        [Description("Rotation about Z axis (degrees).")] double rotZDeg = 0,
        CancellationToken ct = default)
    {
        var res = await cad.SetOccurrenceTransformAsync(occurrenceName, xMm, yMm, zMm, rotXDeg, rotYDeg, rotZDeg, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_update_occurrence"), Description("Update an assembly occurrence's visibility, BOM inclusion flag, or delete it from the assembly.")]
    public async Task<string> UpdateOccurrenceAsync(
        [Description("Occurrence name from cad_list_occurrences.")] string occurrenceName,
        [Description("Optional visibility toggle (true/false).")] bool? visible = null,
        [Description("Optional BOM inclusion toggle (true/false).")] bool? includeInBom = null,
        [Description("Set true to delete the occurrence from the assembly.")] bool delete = false,
        CancellationToken ct = default)
    {
        var res = await cad.UpdateOccurrenceAsync(occurrenceName, visible, includeInBom, delete, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_extract_assembly_bom"), Description("Extract a structured Bill of Materials (BOM) from the active assembly (.asm) with aggregated quantities, file paths, and document metadata.")]
    public async Task<string> ExtractAssemblyBomAsync(
        [Description("Recursively traverse sub-assemblies (default true).")] bool recursive = true,
        [Description("Include occurrences marked IncludeInBom=false (default false).")] bool includeExcluded = false,
        CancellationToken ct = default)
    {
        var res = await cad.ExtractAssemblyBomAsync(recursive, includeExcluded, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_add_axial_mate"), Description("Add a coaxial/concentric cylindrical-face assembly mate (Relations3d.AddAxial) between two occurrences. Pass faceIndex=0 to auto-detect the first cylindrical face.")]
    public async Task<string> AddAxialMateAsync(
        [Description("First (stationary/reference) occurrence name.")] string occurrence1Name,
        [Description("Second (moving) occurrence name.")] string occurrence2Name,
        [Description("1-based cylindrical/conical face index on occurrence 1 (0 = auto-detect first cylindrical face).")] int face1Index = 0,
        [Description("1-based cylindrical/conical face index on occurrence 2 (0 = auto-detect first cylindrical face).")] int face2Index = 0,
        [Description("Flip axial normal alignment (default false).")] bool flipAlignment = false,
        [Description("Automatically remove GroundRelation3d from occurrence 2 before mating so it snaps coaxially (default true).")] bool ungroundSecond = true,
        [Description("Lock rotational DOF around the shared axis (default true; pass false for revolute/gear joints).")] bool fixedRotate = true,
        CancellationToken ct = default)
    {
        var req = new AxialMateRequest(occurrence1Name, occurrence2Name, face1Index, face2Index, flipAlignment, ungroundSecond, fixedRotate);
        var res = await cad.AddAxialMateAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_pattern_occurrence"), Description("Create a Linear (grid) or Circular (bolt-circle) pattern of an assembly occurrence.")]
    public async Task<string> PatternOccurrenceAsync(
        [Description("Source occurrence name to pattern.")] string sourceOccurrenceName,
        [Description("Pattern mode: Linear or Circular.")] string mode = "Linear",
        [Description("Linear count along X (default 2).")] int countX = 2,
        [Description("Linear spacing along X in mm (default 50).")] double spacingXMm = 50.0,
        [Description("Linear count along Y (default 1).")] int countY = 1,
        [Description("Linear spacing along Y in mm (default 50).")] double spacingYMm = 50.0,
        [Description("Circular instance count (default 4).")] int circularCount = 4,
        [Description("Circular pattern center X in mm.")] double centerXMm = 0.0,
        [Description("Circular pattern center Y in mm.")] double centerYMm = 0.0,
        [Description("Circular pattern radius in mm (default 50).")] double radiusMm = 50.0,
        [Description("Circular pattern start angle in degrees (default 0).")] double startAngleDeg = 0.0,
        [Description("Circular pattern total sweep angle in degrees (default 360).")] double totalAngleDeg = 360.0,
        [Description("Rotate each circular instance tangentially with its angle (default true).")] bool rotateWithPattern = true,
        CancellationToken ct = default)
    {
        var parsedMode = EnumParser.ParseStrict<OccurrencePatternMode>(mode, nameof(mode));
        var req = new OccurrencePatternRequest(sourceOccurrenceName, parsedMode, countX, spacingXMm, countY, spacingYMm,
            circularCount, centerXMm, centerYMm, radiusMm, startAngleDeg, totalAngleDeg, rotateWithPattern);
        var res = await cad.PatternOccurrenceAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_auto_explode_assembly"), Description("Auto-explode the active assembly (.asm) with a configurable spread distance (mm).")]
    public async Task<string> AutoExplodeAssemblyAsync(
        [Description("Explode spread distance in mm (default 50).")] double spreadDistanceMm = 50.0,
        [Description("Explode by individual part (true, default) or by subassembly level (false).")] bool byIndividualPart = true,
        [Description("Bind all subassemblies together during explode (default false).")] bool bindAllSubassemblies = false,
        CancellationToken ct = default)
    {
        var res = await cad.AutoExplodeAssemblyAsync(spreadDistanceMm, byIndividualPart, bindAllSubassemblies, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_manage_assembly_configuration"), Description("List, Add, or Apply named assembly display/explode configurations on the active assembly (.asm). Save the assembly before adding a configuration.")]
    public async Task<string> ManageAssemblyConfigurationAsync(
        [Description("Action: List, Add, or Apply.")] string action = "List",
        [Description("Configuration name (required for Add and Apply).")] string? name = null,
        CancellationToken ct = default)
    {
        var parsed = EnumParser.ParseStrict<AssemblyConfigAction>(action, nameof(action));
        var res = await cad.ManageAssemblyConfigurationAsync(parsed, name, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_set_occurrence_grounded"), Description("Ground or unground an assembly occurrence (adds or removes its GroundRelation3d).")]
    public async Task<string> SetOccurrenceGroundedAsync(
        [Description("Occurrence name from cad_list_occurrences.")] string occurrenceName,
        [Description("True to ground the occurrence, false to unground it so mates can move it.")] bool grounded,
        CancellationToken ct = default)
    {
        var res = await cad.SetOccurrenceGroundedAsync(occurrenceName, grounded, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_set_subassembly_adjustable"), Description("Toggle a subassembly occurrence between rigid and adjustable (flexible) mode in the active assembly.")]
    public async Task<string> SetSubassemblyAdjustableAsync(
        [Description("Subassembly occurrence name from cad_list_occurrences.")] string occurrenceName,
        [Description("True to make the subassembly adjustable (flexible), false for rigid.")] bool adjustable,
        CancellationToken ct = default)
    {
        var res = await cad.SetSubassemblyAdjustableAsync(occurrenceName, adjustable, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_create_assembly_family"), Description("Convert the active saved assembly (.asm) into a Family of Assemblies or an Alternate Position Assembly with two initial members.")]
    public async Task<string> CreateAssemblyFamilyAsync(
        [Description("Name of the first assembly family / alternate position member (e.g. 'ConfigA' or 'PosOpen').")] string firstMemberName,
        [Description("Name of the second assembly family / alternate position member (e.g. 'ConfigB' or 'PosClosed').")] string secondMemberName,
        [Description("True to create an Alternate Position Assembly; false (default) to create a Family of Assemblies.")] bool isAlternatePosition = false,
        CancellationToken ct = default)
    {
        var res = await cad.CreateAssemblyFamilyAsync(firstMemberName, secondMemberName, isAlternatePosition, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_manage_assembly_family_member"), Description("List, add, activate, rename, or delete members of a Family of Assemblies or Alternate Position Assembly. Note: Rename saves the assembly to flush pending member storage before renaming.")]
    public async Task<string> ManageAssemblyFamilyMemberAsync(
        [Description("Action: List, Add, Activate, Rename, or Delete.")] string action,
        [Description("Target member name (required for Add, Activate, Rename, Delete).")] string? memberName = null,
        [Description("New member name (required for Rename).")] string? newName = null,
        CancellationToken ct = default)
    {
        var act = EnumParser.ParseStrict<AssemblyFamilyMemberAction>(action, nameof(action));
        var res = await cad.ManageAssemblyFamilyMemberAsync(act, memberName, newName, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    // === Tier 6 (#1): Complete 3D Mates, Relation Lifecycle & Kinematic Articulation ===

    [McpServerTool(Name = "cad_add_gear_mate"), Description("Add a kinematic Gear relationship (Relations3d.AddGear) coupling two occurrences by tooth count or turn ratio. Automatically unlocks Axial FixedRotate by default so DragComponentRotation drives the gear train.")]
    public async Task<string> AddGearMateAsync(
        [Description("First (driving) occurrence name.")] string occurrence1Name,
        [Description("Second (driven) occurrence name.")] string occurrence2Name,
        [Description("Tooth count or turn ratio value for occurrence 1 (default 20).")] double ratio1 = 20.0,
        [Description("Tooth count or turn ratio value for occurrence 2 (default 20).")] double ratio2 = 20.0,
        [Description("Gear coupling type: RotaryRotary (default), RotaryLinear, or LinearLinear.")] string gearType = "RotaryRotary",
        [Description("Ratio interpretation: NumberOfTeeth (default) or NumberOfTurns.")] string ratioType = "NumberOfTeeth",
        [Description("Flip relative rotation direction (default true for external meshing gears).")] bool flip = true,
        [Description("1-based cylindrical face index on occurrence 1 (0 = auto-detect).")] int face1Index = 0,
        [Description("1-based cylindrical face index on occurrence 2 (0 = auto-detect).")] int face2Index = 0,
        [Description("Automatically set FixedRotate=false on existing Axial relations of both occurrences (default true).")] bool unlockAxialRotation = true,
        CancellationToken ct = default)
    {
        var req = new GearMateRequest(
            occurrence1Name, occurrence2Name, face1Index, face2Index,
            EnumParser.ParseStrict<GearMateType>(gearType, nameof(gearType)),
            EnumParser.ParseStrict<GearRatioType>(ratioType, nameof(ratioType)),
            ratio1, ratio2, flip, unlockAxialRotation);
        var res = await cad.AddGearMateAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_add_axial_offset_mate"), Description("Add a parallel-offset Axial mate (Relations3d.AddAxialWithParallelOffset) keeping two cylindrical axes parallel at a specified center-to-center distance (mm).")]
    public async Task<string> AddAxialWithParallelOffsetMateAsync(
        [Description("First (reference) occurrence name.")] string occurrence1Name,
        [Description("Second (moving) occurrence name.")] string occurrence2Name,
        [Description("Center-to-center parallel axis offset in mm.")] double offsetMm,
        [Description("1-based cylindrical face index on occurrence 1 (0 = auto-detect).")] int face1Index = 0,
        [Description("1-based cylindrical face index on occurrence 2 (0 = auto-detect).")] int face2Index = 0,
        [Description("Keep offset fixed (default true).")] bool fixedOffset = true,
        [Description("Lock rotational DOF around the axis (default false for shafts/gears).")] bool fixedRotate = false,
        [Description("Unground occurrence 2 before mating (default true).")] bool ungroundSecond = true,
        CancellationToken ct = default)
    {
        var req = new AxialOffsetMateRequest(occurrence1Name, occurrence2Name, offsetMm, face1Index, face2Index, fixedOffset, fixedRotate, ungroundSecond);
        var res = await cad.AddAxialWithParallelOffsetMateAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_add_angular_mate"), Description("Add an Angular 3D assembly relationship (Relations3d.AddAngular) between reference planes of two occurrences at a specified angle (degrees).")]
    public async Task<string> AddAngularMateAsync(
        [Description("First (reference) occurrence name.")] string occurrence1Name,
        [Description("Second (moving) occurrence name.")] string occurrence2Name,
        [Description("Target angle in degrees.")] double angleDeg,
        [Description("1-based RefPlane index on occurrence 1 (default 2 = Right/YZ).")] int referencePlane1Index = 2,
        [Description("1-based RefPlane index on occurrence 2 (default 2 = Right/YZ).")] int referencePlane2Index = 2,
        [Description("1-based RefPlane index on occurrence 1 defining the angle measurement plane (default 1 = Top/XY).")] int measurePlane1Index = 1,
        [Description("Reverse element 1 direction (default false).")] bool reverseElement1 = false,
        [Description("Reverse element 2 direction (default false).")] bool reverseElement2 = false,
        [Description("Measure to positive side (default true).")] bool measureToPositiveSide = true,
        [Description("Measure from positive side (default true).")] bool measureFromPositiveSide = true,
        [Description("Measure counter-clockwise (default true).")] bool measureCcw = true,
        [Description("Unground occurrence 2 before mating (default true).")] bool ungroundSecond = true,
        [Description("Optional minimum allowed angle in degrees for a ranged angular mate.")] double? rangeLowDeg = null,
        [Description("Optional maximum allowed angle in degrees for a ranged angular mate.")] double? rangeHighDeg = null,
        CancellationToken ct = default)
    {
        var req = new AngularMateRequest(occurrence1Name, occurrence2Name, angleDeg, referencePlane1Index, referencePlane2Index,
            measurePlane1Index, reverseElement1, reverseElement2, measureToPositiveSide, measureFromPositiveSide, measureCcw, ungroundSecond,
            rangeLowDeg, rangeHighDeg);
        var res = await cad.AddAngularMateAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_add_tangent_mate"), Description("Add a Tangent 3D assembly relationship (Relations3d.AddTangent) between a cylindrical/curved face and a planar/curved face with an optional offset (mm).")]
    public async Task<string> AddTangentMateAsync(
        [Description("First (reference) occurrence name.")] string occurrence1Name,
        [Description("Second (moving) occurrence name.")] string occurrence2Name,
        [Description("1-based face index on occurrence 1 (0 = auto-detect cylindrical face).")] int face1Index = 0,
        [Description("1-based face index on occurrence 2 (0 = auto-detect planar face).")] int face2Index = 0,
        [Description("Optional tangent offset in mm (default 0).")] double offsetMm = 0.0,
        [Description("Tangent half-space orientation (default true).")] bool halfSpacePositive = true,
        [Description("Unground occurrence 2 before mating (default true).")] bool ungroundSecond = true,
        CancellationToken ct = default)
    {
        var req = new TangentMateRequest(occurrence1Name, occurrence2Name, face1Index, face2Index, offsetMm, halfSpacePositive, ungroundSecond);
        var res = await cad.AddTangentMateAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_add_point_mate"), Description("Add a Point-to-Point (Connect) 3D assembly relationship (Relations3d.AddPoint) between edge keypoints on two occurrences.")]
    public async Task<string> AddPointMateAsync(
        [Description("First (reference) occurrence name.")] string occurrence1Name,
        [Description("Second (moving) occurrence name.")] string occurrence2Name,
        [Description("1-based edge index on occurrence 1 (default 1).")] int edge1Index = 1,
        [Description("Keypoint on edge 1: StartPoint, MidPoint, EndPoint, or CenterPoint.")] string keyPoint1 = "StartPoint",
        [Description("1-based edge index on occurrence 2 (default 1).")] int edge2Index = 1,
        [Description("Keypoint on edge 2: StartPoint, MidPoint, EndPoint, or CenterPoint.")] string keyPoint2 = "StartPoint",
        [Description("Unground occurrence 2 before mating (default true).")] bool ungroundSecond = true,
        CancellationToken ct = default)
    {
        var req = new PointMateRequest(
            occurrence1Name, occurrence2Name, edge1Index,
            EnumParser.ParseStrict<PointMateKeyPoint>(keyPoint1, nameof(keyPoint1)),
            edge2Index,
            EnumParser.ParseStrict<PointMateKeyPoint>(keyPoint2, nameof(keyPoint2)),
            ungroundSecond);
        var res = await cad.AddPointMateAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_add_center_plane_mate"), Description("Add a CenterPlane 3D assembly relationship (Relations3d.AddCenterPlane) centering two faces of the placement occurrence between two faces of the target occurrence.")]
    public async Task<string> AddCenterPlaneMateAsync(
        [Description("Placement (moving) occurrence name.")] string placementOccurrenceName,
        [Description("1-based first face index on placement occurrence.")] int placementFace1Index,
        [Description("1-based second face index on placement occurrence.")] int placementFace2Index,
        [Description("Target (reference) occurrence name.")] string targetOccurrenceName,
        [Description("1-based first face index on target occurrence.")] int targetFace1Index,
        [Description("1-based second face index on target occurrence.")] int targetFace2Index,
        [Description("Unground placement occurrence before mating (default true).")] bool ungroundPlacement = true,
        CancellationToken ct = default)
    {
        var req = new CenterPlaneMateRequest(placementOccurrenceName, placementFace1Index, placementFace2Index,
            targetOccurrenceName, targetFace1Index, targetFace2Index, ungroundPlacement);
        var res = await cad.AddCenterPlaneMateAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_add_coordinate_system_mate"), Description("Add a CoordinateSystem 3D assembly relationship (Relations3d.AddCoordinateSystem) aligning user coordinate systems of two occurrences.")]
    public async Task<string> AddCoordinateSystemMateAsync(
        [Description("First (reference) occurrence name.")] string occurrence1Name,
        [Description("Second (moving) occurrence name.")] string occurrence2Name,
        [Description("1-based CoordinateSystem index on occurrence 1 (default 1).")] int coordSys1Index = 1,
        [Description("1-based CoordinateSystem index on occurrence 2 (default 1).")] int coordSys2Index = 1,
        [Description("Unground occurrence 2 before mating (default true).")] bool ungroundSecond = true,
        CancellationToken ct = default)
    {
        var req = new CoordinateSystemMateRequest(occurrence1Name, occurrence2Name, coordSys1Index, coordSys2Index, ungroundSecond);
        var res = await cad.AddCoordinateSystemMateAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_add_rigid_set"), Description("Bind two or more occurrences into a RigidSet relationship (Relations3d.AddRigidSet) so they move together as a single rigid body.")]
    public async Task<string> AddRigidSetAsync(
        [Description("JSON array of at least 2 occurrence names to bind rigidly.")] string occurrenceNamesJson,
        CancellationToken ct = default)
    {
        var names = JsonSerializer.Deserialize<List<string>>(occurrenceNamesJson, JsonOpts)
            ?? throw new ArgumentException("Invalid occurrenceNamesJson.", nameof(occurrenceNamesJson));
        var res = await cad.AddRigidSetAsync(names, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_list_assembly_relations"), Description("List all 3D assembly relationships (Planar, Axial, Gear, Angular, Tangent, Point, CenterPlane, CoordinateSystem, RigidSet, Ground) with status, suppression, and parameters.")]
    public async Task<string> ListAssemblyRelationsAsync(CancellationToken ct = default)
    {
        var res = await cad.ListAssemblyRelationsAsync(ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_manage_assembly_relation"), Description("Inspect/modify an assembly relationship by 1-based index: Suppress, Unsuppress, Delete, SetOffset (mm), SetAngle (deg), SetFixedRotate (bool), or Flip.")]
    public async Task<string> ManageAssemblyRelationAsync(
        [Description("1-based relation index from cad_list_assembly_relations.")] int relationIndex,
        [Description("Action: Suppress, Unsuppress, Delete, SetOffset, SetAngle, SetFixedRotate, or Flip.")] string action,
        [Description("Numeric value in mm (for SetOffset) or degrees (for SetAngle).")] double? value = null,
        [Description("Boolean flag (for SetFixedRotate).")] bool? flag = null,
        CancellationToken ct = default)
    {
        var act = EnumParser.ParseStrict<AssemblyRelationAction>(action, nameof(action));
        var res = await cad.ManageAssemblyRelationAsync(relationIndex, act, value, flag, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_set_assembly_relation_range"), Description("Enable, update, or disable mechanical motion range limits on an Angular (degrees) or Planar (mm) assembly relationship by 1-based index.")]
    public async Task<string> SetAssemblyRelationRangeAsync(
        [Description("1-based relation index from cad_list_assembly_relations.")] int relationIndex,
        [Description("Minimum allowed angle (degrees for Angular) or offset (mm for Planar).")] double rangeLow,
        [Description("Maximum allowed angle (degrees for Angular) or offset (mm for Planar).")] double rangeHigh,
        [Description("Enable ranged motion limit (true, default) or disable it (false).")] bool enabled = true,
        CancellationToken ct = default)
    {
        var res = await cad.SetAssemblyRelationRangeAsync(relationIndex, rangeLow, rangeHigh, enabled, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_drag_component"), Description("Articulate an assembly occurrence via Solid Edge DragComponentRotation or DragComponentTranslation while solving coupled mates (gears, joints) and optionally detecting collisions.")]
    public async Task<string> DragComponentAsync(
        [Description("Occurrence name to drag.")] string occurrenceName,
        [Description("Drag mode: Rotation (degrees) or Translation (mm).")] string mode,
        [Description("Rotation angle in degrees (Rotation mode) or translation distance in mm (Translation mode).")] double amount,
        [Description("Axis/direction X component (default 0).")] double directionX = 0.0,
        [Description("Axis/direction Y component (default 0).")] double directionY = 0.0,
        [Description("Axis/direction Z component (default 1).")] double directionZ = 1.0,
        [Description("Enable Solid Edge real-time collision detection during drag (default false).")] bool detectCollisions = false,
        [Description("Check collisions among all parts (true) or selected occurrence only (false, default).")] bool allPartsCollision = false,
        [Description("Allow mated/coupled moving parts to articulate (default true).")] bool considerMovingParts = true,
        [Description("Consider inactive parts during drag (default false).")] bool considerInactiveParts = false,
        [Description("Allow grounded parts to move (default false).")] bool moveGroundedParts = false,
        [Description("Collision sensitivity in mm (default 1.0).")] double sensitivityMm = 1.0,
        CancellationToken ct = default)
    {
        var req = new DragComponentRequest(
            occurrenceName,
            EnumParser.ParseStrict<DragComponentMode>(mode, nameof(mode)),
            amount, directionX, directionY, directionZ,
            detectCollisions, allPartsCollision, considerMovingParts, considerInactiveParts, moveGroundedParts, sensitivityMm);
        var res = await cad.DragComponentAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_kinematic_sweep"), Description("Drive an assembly occurrence through a stepped rotational or translational kinematic sweep, recording tracked transforms, 3D interference checks, and optional viewport PNG frames at every step.")]
    public async Task<string> KinematicSweepAsync(
        [Description("Occurrence name to drive.")] string occurrenceName,
        [Description("Sweep mode: Rotation (degrees) or Translation (mm).")] string mode,
        [Description("Total rotation angle in degrees or total translation distance in mm.")] double totalAmount,
        [Description("Number of sweep steps (1..360, default 6).")] int steps = 6,
        [Description("Axis/direction X component (default 0).")] double directionX = 0.0,
        [Description("Axis/direction Y component (default 0).")] double directionY = 0.0,
        [Description("Axis/direction Z component (default 1).")] double directionZ = 1.0,
        [Description("Optional JSON array of occurrence names to track at each step (omit to track all occurrences).")] string? trackedOccurrencesJson = null,
        [Description("Run 3D CheckInterference2 at every step (default true).")] bool detectInterference = true,
        [Description("Stop sweep immediately on first detected collision/interference (default false).")] bool stopOnCollision = false,
        [Description("Optional directory path to save viewport PNG frames (frame_001.png, ...) at each step.")] string? captureFramesDirectory = null,
        [Description("Captured frame width in pixels (default 1280).")] int frameWidth = 1280,
        [Description("Captured frame height in pixels (default 720).")] int frameHeight = 720,
        CancellationToken ct = default)
    {
        IReadOnlyList<string>? tracked = string.IsNullOrWhiteSpace(trackedOccurrencesJson)
            ? null
            : JsonSerializer.Deserialize<List<string>>(trackedOccurrencesJson, JsonOpts)
                ?? throw new ArgumentException("Invalid trackedOccurrencesJson.", nameof(trackedOccurrencesJson));
        var req = new KinematicSweepRequest(
            occurrenceName,
            EnumParser.ParseStrict<DragComponentMode>(mode, nameof(mode)),
            totalAmount, steps, directionX, directionY, directionZ,
            tracked, detectInterference, stopOnCollision, captureFramesDirectory, frameWidth, frameHeight);
        var res = await cad.KinematicSweepAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_add_wire_harness_conductor"), Description("Route a 3D electrical wire harness conductor (AssemblyDocument.Paths + Harnesses.Wires + CreatePhysicalConductor) through 3D waypoints in a saved Solid Edge assembly.")]
    public async Task<string> AddWireHarnessConductorAsync(
        [Description("JSON array of 3D waypoints in mm: [{\"x\":0,\"y\":0,\"z\":0}, {\"x\":50,\"y\":0,\"z\":20}, ...]. At least 2 points.")] string waypointsJson,
        [Description("Wire outer diameter in mm (default 3.0).")] double outerDiameterMm = 3.0,
        [Description("Conductor description / gauge (e.g. '18AWG_Red', '12AWG_Power').")] string description = "18AWG",
        [Description("Optional RGB red component (0.0..1.0).")] double? red = null,
        [Description("Optional RGB green component (0.0..1.0).")] double? green = null,
        [Description("Optional RGB blue component (0.0..1.0).")] double? blue = null,
        [Description("Generate 3D solid physical conductor geometry along the path (default true).")] bool createPhysicalConductor = true,
        [Description("Optional custom wire name (e.g. 'Wire-MC-9 Neg', 'Arm Motor Pos').")] string? name = null,
        [Description("Optional extra added cut length in mm (e.g. 500.0 for vertical elevator travel slack; overrides global adders when > 0).")] double addedLengthMm = 0.0,
        CancellationToken ct = default)
    {
        var waypoints = JsonSerializer.Deserialize<List<Point3D>>(waypointsJson, JsonOpts)
            ?? throw new ArgumentException("Invalid waypointsJson.", nameof(waypointsJson));
        var req = new WireHarnessConductorRequest(waypoints, outerDiameterMm, description, red, green, blue, createPhysicalConductor, name, addedLengthMm);
        var res = await cad.AddWireHarnessConductorAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_list_wire_harness"), Description("List all 3D route paths and electrical wire harness conductors (wires, cables, bundles) with lengths, diameters, and colors in the active assembly.")]
    public async Task<string> ListWireHarnessAsync(CancellationToken ct = default)
    {
        var res = await cad.ListWireHarnessAsync(ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_query_occurrence_faces"), Description("Query B-rep faces (1-based index, geometry type, area, bounding box, center in part-local mm) of a specific occurrence in the active assembly so face-based mates can target exact planar or cylindrical faces.")]
    public async Task<string> QueryOccurrenceFacesAsync(
        [Description("Occurrence name from cad_list_occurrences.")] string occurrenceName,
        [Description("Optional geometry filter: 'Planar', 'Cylindrical', 'Conical', 'Spherical', 'Toroidal', 'BSpline', or null for all.")] string? geometryFilter = null,
        CancellationToken ct = default)
    {
        var res = await cad.QueryOccurrenceFacesAsync(occurrenceName, geometryFilter, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_add_planar_face_mate"), Description("Add a planar face-to-face Mate (opposing normals) or Planar Align (same normal direction) relationship between two assembly occurrences with an optional fixed offset (mm).")]
    public async Task<string> AddPlanarFaceMateAsync(
        [Description("First (stationary/reference) occurrence name.")] string occurrence1Name,
        [Description("Second (moving) occurrence name.")] string occurrence2Name,
        [Description("1-based planar face index on occurrence 1 (0 = auto-detect first planar face).")] int face1Index = 0,
        [Description("1-based planar face index on occurrence 2 (0 = auto-detect first planar face).")] int face2Index = 0,
        [Description("False for Mate (opposing face normals, default); true for Planar Align (same normal direction).")] bool alignNormals = false,
        [Description("Fixed offset distance in mm (default 0.0 for flush contact; signed for overhang/gap).")] double offsetMm = 0.0,
        [Description("True for fixed offset distance (default); false for floating offset.")] bool fixedOffset = true,
        [Description("Automatically remove GroundRelation3d from occurrence 2 before mating (default true).")] bool ungroundSecond = true,
        CancellationToken ct = default)
    {
        var req = new PlanarFaceMateRequest(occurrence1Name, occurrence2Name, face1Index, face2Index, alignNormals, offsetMm, fixedOffset, ungroundSecond);
        var res = await cad.AddPlanarFaceMateAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }
}
