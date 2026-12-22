using System.ComponentModel;
using System.Text.Json;
using CadMcp.Core.Abstractions;
using CadMcp.Core.Models;
using ModelContextProtocol.Server;

namespace CadMcp.Server.Tools;

[McpServerToolType]
public sealed class PartFamilyTools(ICadBackend cad)
{
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };

    [McpServerTool(Name = "cad_manage_part_family"), Description("Manage Family of Parts / Family of Sheet Metal members on the active .par or .psm document: list, add, copy, apply, populate to disk, rename, delete, add/remove family variables, set variable overrides (display units: mm/deg/etc.), suppress/unsuppress features, or set member material.")]
    public async Task<string> ManagePartFamilyAsync(
        [Description("Action: List, Add, Copy, Apply, Populate, Rename, Delete, AddFamilyVariable, RemoveFamilyVariable, SetVariableOverride, SuppressFeature, UnsuppressFeature, or SetMaterial.")] string action = "List",
        [Description("Family member name (required for Add, Copy, Apply, Populate, Rename, Delete, SetVariableOverride, SuppressFeature, UnsuppressFeature, SetMaterial).")] string? memberName = null,
        [Description("Destination/new member name (required for Copy and Rename).")] string? newMemberName = null,
        [Description("Variable name or display name (required for AddFamilyVariable, RemoveFamilyVariable, SetVariableOverride).")] string? variableName = null,
        [Description("Variable override value in display units (mm, deg, kg, mm², mm³, scalar; required for SetVariableOverride).")] double? variableValue = null,
        [Description("Feature name from cad_list_features (required for SuppressFeature and UnsuppressFeature).")] string? featureName = null,
        [Description("Optional output .par/.psm path for Add or Populate (master document must be saved first before Populate).")] string? outputPath = null,
        [Description("Material name from cad_list_materials (required for SetMaterial; member must be populated to disk first).")] string? materialName = null,
        [Description("Optional description text when adding or copying a member.")] string? description = null,
        CancellationToken ct = default)
    {
        var parsedAction = EnumParser.ParseStrict<PartFamilyAction>(action, nameof(action));
        var req = new PartFamilyRequest(parsedAction, memberName, newMemberName, variableName, variableValue, featureName, outputPath, materialName, description);
        var res = await cad.ManagePartFamilyAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_manage_part_configuration"), Description("Manage named Part/Sheet-Metal configurations (List, Add, Apply, Update, Rename, Delete, TakeSnapshot, RestoreSnapshot) on the active .par or .psm document.")]
    public async Task<string> ManagePartConfigurationAsync(
        [Description("Action: List, Add, Apply, Update, Rename, Delete, TakeSnapshot, or RestoreSnapshot.")] string action = "List",
        [Description("Configuration name (required for Add, Apply, Update, Rename, Delete).")] string? name = null,
        [Description("New configuration name (required for Rename).")] string? newName = null,
        CancellationToken ct = default)
    {
        var parsedAction = EnumParser.ParseStrict<PartConfigAction>(action, nameof(action));
        var res = await cad.ManagePartConfigurationAsync(parsedAction, name, newName, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_get_adjustable_part"), Description("Inspect the Adjustable Part definition (IsAdjustablePart, AdjustToFit, adjustable variables and notes) on the active .par or .psm document.")]
    public async Task<string> GetAdjustablePartAsync(CancellationToken ct = default)
    {
        var res = await cad.GetAdjustablePartAsync(ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_set_adjustable_part"), Description("Configure the Adjustable Part definition on the active .par or .psm document (prerequisite for Adjustable Parts in assemblies). Provide variables JSON, AdjustToFit flag, or clearAll=true.")]
    public async Task<string> SetAdjustablePartAsync(
        [Description("Optional JSON array of adjustable variables, e.g. [{\"variableName\":\"Height\",\"note\":\"Overall height\"}].")] string? variablesJson = null,
        [Description("Optional AdjustToFit boolean flag.")] bool? adjustToFit = null,
        [Description("Set true to remove all adjustable variables and clear IsAdjustablePart.")] bool clearAll = false,
        CancellationToken ct = default)
    {
        IReadOnlyList<AdjustableVariableEntry>? vars = null;
        if (!string.IsNullOrWhiteSpace(variablesJson) && !string.Equals(variablesJson.Trim(), "null", StringComparison.OrdinalIgnoreCase))
        {
            vars = JsonSerializer.Deserialize<List<AdjustableVariableEntry>>(variablesJson.Trim(), JsonOpts)
                ?? throw new ArgumentException("Invalid variablesJson.", nameof(variablesJson));
        }

        var req = new SetAdjustablePartRequest(vars, adjustToFit, clearAll);
        var res = await cad.SetAdjustablePartAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_manage_divided_part"), Description("Manage Divided Parts on the active .par or .psm document: list definitions (including trailing remainder entry), add a cutting-plane split definition targeting a new file, populate one or all divided part files, or delete a definition.")]
    public async Task<string> ManageDividedPartAsync(
        [Description("Action: List, Add, Populate, PopulateAll, or Delete.")] string action = "List",
        [Description("Cutting plane for Add: " + ToolDescriptions.BuiltInPlanes + ", Datum:<name-or-index>, or Face:<1-based-index>.")] string cuttingPlane = "RightYZ",
        [Description("Offset from the cutting plane in mm (default 0).")] double planeOffsetMm = 0,
        [Description("Reverse the divided-part cut normal direction (default false).")] bool reverseCutDirection = false,
        [Description("Target output .par/.psm file path (required for Add).")] string? outputPath = null,
        [Description("If true with Add, immediately save the master document and populate the divided part file (default false).")] bool populate = false,
        [Description("1-based divided part entry index (required for Populate and Delete).")] int? dividedPartIndex = null,
        CancellationToken ct = default)
    {
        var parsedAction = EnumParser.ParseStrict<DividedPartAction>(action, nameof(action));
        var req = new DividedPartRequest(parsedAction, PlaneReference.Parse(cuttingPlane), planeOffsetMm, reverseCutDirection, outputPath, populate, dividedPartIndex);
        var res = await cad.ManageDividedPartAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_save_mirror_part"), Description("Export a mirrored copy of the active part or sheet-metal document across the origin plane parallel to mirrorPlane (note: Solid Edge 2026 SaveAsMirrorPart ignores linear plane offsets), optionally keeping it associatively linked as a Part Copy to the original saved document.")]
    public async Task<string> SaveMirrorPartAsync(
        [Description("Output .par/.psm file path for the mirrored part.")] string outputPath,
        [Description("Mirror plane: " + ToolDescriptions.BuiltInPlanes + ", Datum:<name-or-index>, or Face:<1-based-index>.")] string mirrorPlane = "RightYZ",
        [Description("Optional offset from the mirror plane in mm (default 0).")] double planeOffsetMm = 0,
        [Description("Keep associative link to original saved part (default true; requires active doc to be saved on disk).")] bool linkToOriginal = true,
        CancellationToken ct = default)
    {
        var req = new SaveMirrorPartRequest(outputPath, PlaneReference.Parse(mirrorPlane), planeOffsetMm, linkToOriginal);
        var res = await cad.SaveMirrorPartAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_insert_copied_part"), Description("Insert a linked Part Copy (Models.AddCopiedPart / AddCopiedPartEx) from an external .par/.psm file into the active document, with optional non-uniform scale, mirroring, flattening, Family of Parts member selection, config selection, merge, or void deletion.")]
    public async Task<string> InsertCopiedPartAsync(
        [Description("Full path to the source .par or .psm file on disk.")] string sourceFilePath,
        [Description("X-axis scale factor (default 1.0, must be > 0).")] double scaleX = 1.0,
        [Description("Y-axis scale factor (default 1.0, must be > 0).")] double scaleY = 1.0,
        [Description("Z-axis scale factor (default 1.0, must be > 0).")] double scaleZ = 1.0,
        [Description("Optional mirror/flatten plane: " + ToolDescriptions.BuiltInPlanes + ", Datum:<name-or-index>, or Face:<1-based-index>.")] string? mirrorPlane = null,
        [Description("Optional offset from mirrorPlane in mm (default 0).")] double mirrorPlaneOffsetMm = 0,
        [Description("Flatten the copied sheet-metal part (default false).")] bool flatten = false,
        [Description("Optional Family of Parts member name to copy from the source file.")] string? familyOfPartsMember = null,
        [Description("Merge copied geometry into a single body (default false).")] bool mergeIntoSingleBody = false,
        [Description("Optional PartConfiguration name from the source file.")] string? configName = null,
        [Description("Delete internal voids when copying (default false).")] bool deleteVoids = false,
        CancellationToken ct = default)
    {
        PlaneReference? parsedPlane = string.IsNullOrWhiteSpace(mirrorPlane) || string.Equals(mirrorPlane.Trim(), "null", StringComparison.OrdinalIgnoreCase)
            ? null
            : PlaneReference.Parse(mirrorPlane);
        var req = new InsertCopiedPartRequest(sourceFilePath, scaleX, scaleY, scaleZ, parsedPlane, mirrorPlaneOffsetMm, flatten, familyOfPartsMember, mergeIntoSingleBody, configName, deleteVoids);
        var res = await cad.InsertCopiedPartAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_list_copied_parts"), Description("List all linked/unlinked CopiedPart (Part Copy) features across all design bodies in the active .par or .psm document with source file, member, scale, and link status.")]
    public async Task<string> ListCopiedPartsAsync(CancellationToken ct = default)
    {
        var res = await cad.ListCopiedPartsAsync(ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_manage_copied_part"), Description("Update, rescale, break external links on, or delete an existing CopiedPart (Part Copy) feature in the active .par or .psm document.")]
    public async Task<string> ManageCopiedPartAsync(
        [Description("Action: Update, SetScale, BreakLinks, or Delete.")] string action,
        [Description("CopiedPart name or 1-based index from cad_list_copied_parts.")] string copiedPartNameOrIndex,
        [Description("New X scale factor (required for SetScale, must be > 0).")] double? scaleX = null,
        [Description("New Y scale factor (required for SetScale, must be > 0).")] double? scaleY = null,
        [Description("New Z scale factor (required for SetScale, must be > 0).")] double? scaleZ = null,
        [Description("Optional 1-based design body / model index to scope the lookup.")] int? modelIndex = null,
        CancellationToken ct = default)
    {
        var parsedAction = EnumParser.ParseStrict<CopiedPartAction>(action, nameof(action));
        var req = new ManageCopiedPartRequest(parsedAction, copiedPartNameOrIndex, scaleX, scaleY, scaleZ, modelIndex);
        var res = await cad.ManageCopiedPartAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_pattern_part"), Description("Pattern an entire solid design body using Model.PatternParts (Rectangular grid or Circular bolt-circle pattern) on a reference/datum plane.")]
    public async Task<string> PatternPartAsync(
        [Description("Pattern mode: Rectangular or Circular.")] string mode = "Rectangular",
        [Description("Pattern plane: " + ToolDescriptions.BuiltInPlanes + ", Datum:<name-or-index>, or Face:<1-based-index>.")] string plane = "TopXY",
        [Description("Optional offset from the pattern plane in mm (default 0).")] double planeOffsetMm = 0,
        [Description("Rectangular count along X (default 2).")] int countX = 2,
        [Description("Rectangular count along Y (default 1).")] int countY = 1,
        [Description("Rectangular spacing along X in mm (default 50).")] double spacingXMm = 50.0,
        [Description("Rectangular spacing along Y in mm (default 50).")] double spacingYMm = 50.0,
        [Description("Circular pattern axis center X in mm (default 0).")] double axisCenterXMm = 0.0,
        [Description("Circular pattern axis center Y in mm (default 0).")] double axisCenterYMm = 0.0,
        [Description("Circular pattern radius in mm (default 50).")] double radiusMm = 50.0,
        [Description("Circular pattern instance count (default 4).")] int circularCount = 4,
        [Description("Circular pattern total sweep angle in degrees (default 360).")] double totalAngleDeg = 360.0,
        [Description("Optional target design body name or 1-based index (defaults to active body).")] string? bodyNameOrIndex = null,
        CancellationToken ct = default)
    {
        var parsedMode = EnumParser.ParseStrict<PatternPartMode>(mode, nameof(mode));
        var req = new PatternPartRequest(
            parsedMode,
            PlaneReference.Parse(plane),
            planeOffsetMm,
            countX,
            countY,
            spacingXMm,
            spacingYMm,
            new Point2D(axisCenterXMm, axisCenterYMm),
            radiusMm,
            circularCount,
            totalAngleDeg,
            bodyNameOrIndex);
        var res = await cad.PatternPartAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }
}
