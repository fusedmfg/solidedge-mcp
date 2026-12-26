using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization;
using CadMcp.Core.Abstractions;
using CadMcp.Core.Models;
using ModelContextProtocol.Server;

namespace CadMcp.Server.Tools;

[McpServerToolType]
public sealed class AssemblyArchitectureTools(ICadBackend cad)
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) }
    };

    [McpServerTool(Name = "cad_manage_adjustable_occurrence"), Description("Get, make adjustable, map variables, or remove adjustable-part overrides on a Part occurrence in the active Assembly (.asm). Requires the referenced Part to define adjustable variables via cad_set_adjustable_part first. Each mapping entry specifies either assemblyVariableName or a numeric value (in display units, e.g. mm/deg). (For subassemblies, use cad_set_subassembly_adjustable.)")]
    public async Task<string> ManageAdjustableOccurrenceAsync(
        [Description("Action: Get, MakeAdjustable, SetVariables, or Remove.")] string action,
        [Description("Part occurrence name in the active assembly (from cad_list_occurrences).")] string occurrenceName,
        [Description("Optional JSON array of variable mappings: [{\"partVariableName\":\"ExtrudedProtrusion_1_FiniteDepth\",\"assemblyVariableName\":\"TargetLen\"}] or [{\"partVariableName\":\"...\",\"value\":80.0}].")] string? mappingsJson = null,
        [Description("Optional AdjustToFit flag on AdjustablePart.")] bool? adjustToFit = null,
        CancellationToken ct = default)
    {
        var mappings = DeserializeOptional<List<AdjustableOccurrenceMappingEntry>>(mappingsJson, nameof(mappingsJson));
        var req = new ManageAdjustableOccurrenceRequest(
            EnumParser.ParseStrict<AdjustableOccurrenceAction>(action, nameof(action)),
            occurrenceName,
            mappings,
            adjustToFit);
        var res = await cad.ManageAdjustableOccurrenceAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_manage_fastener_systems"), Description("List, Show, Hide, Flip, Delete, or toggle suppression variables on FastenerSystems in the active Assembly (.asm). (Note: Solid Edge 2026 COM returns E_NOTIMPL on FastenerSystems.GetOccurrences/GetOccurrencesEx, so systems are enumerated directly via Count/Item.)")]
    public async Task<string> ManageFastenerSystemsAsync(
        [Description("Action: List, Show, Hide, Flip, Delete, AddSuppressionVariable, or DeleteSuppressionVariable.")] string action,
        [Description("FastenerSystem name or 1-based index (required for all actions except List).")] string? nameOrIndex = null,
        CancellationToken ct = default)
    {
        var req = new ManageFastenerSystemsRequest(
            EnumParser.ParseStrict<FastenerSystemAction>(action, nameof(action)),
            nameOrIndex);
        var res = await cad.ManageFastenerSystemsAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_manage_virtual_component"), Description("List, Add, Position (on an assembly layout), Show, Hide, SetOrigin, or Delete VirtualComponentOccurrences in the active Assembly (.asm). (Note: AddAsPreDefined throws E_POINTER in Solid Edge 2026 COM and is not exposed; IsVisible() may stay true after Hide on unpositioned virtual components; Position persists x/y/angle via SetOrigin/Angle, which resets IsPositioned=false in SE 2026.)")]
    public async Task<string> ManageVirtualComponentAsync(
        [Description("Action: List, Add, Position, Show, Hide, SetOrigin, or Delete.")] string action,
        [Description("Virtual component occurrence name (required for all actions except List).")] string? name = null,
        [Description("Component type for Add: Part (default), Assembly, or SheetMetal.")] string componentType = "Part",
        [Description("Assembly layout name or 1-based index (required for Position).")] string? layoutNameOrIndex = null,
        [Description("Origin X coordinate in mm (required for Position and SetOrigin).")] double? xMm = null,
        [Description("Origin Y coordinate in mm (required for Position and SetOrigin).")] double? yMm = null,
        [Description("Optional rotation angle in degrees for Position (default 0).")] double? angleDeg = null,
        [Description("Optional publish path metadata for Add.")] string? publishPath = null,
        [Description("Optional template name metadata for Add.")] string? templateName = null,
        CancellationToken ct = default)
    {
        var req = new ManageVirtualComponentRequest(
            EnumParser.ParseStrict<VirtualComponentAction>(action, nameof(action)),
            name,
            EnumParser.ParseStrict<VirtualComponentKind>(componentType, nameof(componentType)),
            layoutNameOrIndex,
            xMm,
            yMm,
            angleDeg,
            publishPath,
            templateName);
        var res = await cad.ManageVirtualComponentAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_manage_internal_component"), Description("List, Activate, or Delete InternalComponents in the active Assembly (.asm). (Note: InternalComponents.CreateInternalComponent fails with DISP_E_TYPEMISMATCH over late-bound COM in Solid Edge 2026 and is not exposed.)")]
    public async Task<string> ManageInternalComponentAsync(
        [Description("Action: List, Activate, or Delete.")] string action,
        [Description("Internal component name or 1-based index (required for Activate and Delete).")] string? nameOrIndex = null,
        CancellationToken ct = default)
    {
        var req = new ManageInternalComponentRequest(
            EnumParser.ParseStrict<InternalComponentAction>(action, nameof(action)),
            nameOrIndex);
        var res = await cad.ManageInternalComponentAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_manage_assembly_zone"), Description("List, Add, Update, Delete, Show, Hide, ShowParts, HideParts, ShowOnlyParts, or SelectParts for 3D spatial bounding Zones in the active Assembly (.asm). Coordinates are in millimeters. (Note: Zone.IsVisible() reflects interactive display state and may remain false in headless/unrefreshed views.)")]
    public async Task<string> ManageAssemblyZoneAsync(
        [Description("Action: List, Add, Update, Delete, Show, Hide, ShowParts, HideParts, ShowOnlyParts, or SelectParts.")] string action,
        [Description("Zone name or 1-based index (required for all actions except List).")] string? name = null,
        [Description("Optional new zone name for Update.")] string? newName = null,
        [Description("Minimum X bound in mm (required for Add; provide all 6 bounds or none for Update).")] double? minXMm = null,
        [Description("Minimum Y bound in mm.")] double? minYMm = null,
        [Description("Minimum Z bound in mm.")] double? minZMm = null,
        [Description("Maximum X bound in mm (must be > minXMm).")] double? maxXMm = null,
        [Description("Maximum Y bound in mm (must be > minYMm).")] double? maxYMm = null,
        [Description("Maximum Z bound in mm (must be > minZMm).")] double? maxZMm = null,
        [Description("Optional Overlap flag (include parts partially overlapping the zone box).")] bool? overlap = null,
        CancellationToken ct = default)
    {
        var req = new ManageAssemblyZoneRequest(
            EnumParser.ParseStrict<AssemblyZoneAction>(action, nameof(action)),
            name, newName, minXMm, minYMm, minZMm, maxXMm, maxYMm, maxZMm, overlap);
        var res = await cad.ManageAssemblyZoneAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_manage_assembly_group"), Description("List, Add, AddPacked, AddMembers, RemoveMembers, Rename, Show, Hide, UnGroup, Unpack, or Delete AssemblyGroups in the active Assembly (.asm).")]
    public async Task<string> ManageAssemblyGroupAsync(
        [Description("Action: List, Add, AddPacked, AddMembers, RemoveMembers, Rename, Show, Hide, UnGroup, Unpack, or Delete.")] string action,
        [Description("Group name or 1-based index (optional for Add/AddPacked, required for member/state/lifecycle actions).")] string? groupName = null,
        [Description("New group name (required for Rename).")] string? newName = null,
        [Description("JSON array of occurrence names (required for Add, AddPacked [exactly 1], AddMembers, RemoveMembers).")] string? occurrenceNamesJson = null,
        CancellationToken ct = default)
    {
        var occNames = DeserializeOptional<List<string>>(occurrenceNamesJson, nameof(occurrenceNamesJson));
        var req = new ManageAssemblyGroupRequest(
            EnumParser.ParseStrict<AssemblyGroupAction>(action, nameof(action)),
            groupName, newName, occNames);
        var res = await cad.ManageAssemblyGroupAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_manage_simplified_assembly"), Description("Check status, create a modeled simplified assembly (AddModel), Activate, Deactivate, Update, SaveAs (.par), Delete, or toggle per-occurrence UseSimplified in the active Assembly (.asm). (Note: SimplifiedAssemblies.AddVisible throws E_POINTER in Solid Edge 2026 COM and is not exposed.)")]
    public async Task<string> ManageSimplifiedAssemblyAsync(
        [Description("Action: Status, CreateModeled, Activate, Deactivate, Update, SaveAs, Delete, or SetOccurrenceUseSimplified.")] string action,
        [Description("Output .par path for SaveAs.")] string? filePath = null,
        [Description("Occurrence name for SetOccurrenceUseSimplified.")] string? occurrenceName = null,
        [Description("UseSimplified flag for SetOccurrenceUseSimplified.")] bool? useSimplified = null,
        CancellationToken ct = default)
    {
        var req = new ManageSimplifiedAssemblyRequest(
            EnumParser.ParseStrict<SimplifiedAssemblyAction>(action, nameof(action)),
            filePath, occurrenceName, useSimplified);
        var res = await cad.ManageSimplifiedAssemblyAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_manage_assembly_query"), Description("List, Create, Run, AddCriteria, ClearCriteria, Rename, or Delete saved Queries in the active Assembly (.asm) and report matching occurrence counts.")]
    public async Task<string> ManageAssemblyQueryAsync(
        [Description("Action: List, Create, Run, AddCriteria, ClearCriteria, Rename, or Delete.")] string action,
        [Description("Query name or 1-based index (required for all actions except List).")] string? name = null,
        [Description("New query name (required for Rename).")] string? newName = null,
        [Description("Optional query scope: AllParts, ShownParts, HiddenParts, or SelectedParts.")] string? scope = null,
        [Description("Optional: search subassemblies recursively.")] bool? searchSubassemblies = null,
        [Description("Optional: load unloaded subassemblies during query.")] bool? loadSubassemblies = null,
        [Description("Optional JSON array of criteria objects (e.g. [{\"property\":\"Name\",\"condition\":\"Contains\",\"value\":\"rod\"}]). Custom/CustomOccurrence require customPropertyName.")] string? criteriaJson = null,
        CancellationToken ct = default)
    {
        AssemblyQueryScope? parsedScope = string.IsNullOrWhiteSpace(scope)
            ? null
            : EnumParser.ParseStrict<AssemblyQueryScope>(scope, nameof(scope));
        var criteria = DeserializeOptional<List<AssemblyQueryCriterion>>(criteriaJson, nameof(criteriaJson));
        var req = new ManageAssemblyQueryRequest(
            EnumParser.ParseStrict<AssemblyQueryAction>(action, nameof(action)),
            name, newName, parsedScope, searchSubassemblies, loadSubassemblies, criteria);
        var res = await cad.ManageAssemblyQueryAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_manage_item_numbers"), Description("Get, Configure, Regenerate, RemoveUnused, or CheckInUse for BOM ItemNumbers in the active Assembly (.asm), returning preferences and top-level per-occurrence item numbers.")]
    public async Task<string> ManageItemNumbersAsync(
        [Description("Action: Get, Configure, Regenerate, RemoveUnused, or CheckInUse.")] string action,
        [Description("Optional numbering mode for Configure: None, Toplevel, Atomic, Exploded, or LevelBased.")] string? mode = null,
        [Description("Optional: expand weldment subassemblies for Configure.")] bool? expandWeldmentSubassemblies = null,
        [Description("Optional starting item number (>= 1) for Configure.")] int? startNumber = null,
        [Description("Optional item number increment (>= 1) for Configure.")] int? incrementBy = null,
        [Description("Item number (>= 1) to check when action=CheckInUse.")] int? checkNumber = null,
        CancellationToken ct = default)
    {
        ItemNumberMode? parsedMode = string.IsNullOrWhiteSpace(mode)
            ? null
            : EnumParser.ParseStrict<ItemNumberMode>(mode, nameof(mode));
        var req = new ManageItemNumbersRequest(
            EnumParser.ParseStrict<ItemNumberAction>(action, nameof(action)),
            parsedMode, expandWeldmentSubassemblies, startNumber, incrementBy, checkNumber);
        var res = await cad.ManageItemNumbersAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_manage_assembly_copy"), Description("List, Add (standard or mirrored), Update, Freeze, or Unfreeze AssemblyCopies in the active Assembly (.asm).")]
    public async Task<string> ManageAssemblyCopyAsync(
        [Description("Action: List, Add, Update, Freeze, or Unfreeze.")] string action,
        [Description("Assembly copy name or 1-based index (required for Update, Freeze, Unfreeze).")] string? copyName = null,
        [Description("Source subassembly .asm path (required for Add).")] string? sourceAssemblyPath = null,
        [Description("Component selection for Add: IncludeAll (default) or ExcludeAll. (IncludeSpecified/ExcludeSpecified require explicit component lists and are rejected.)")] string componentSelection = "IncludeAll",
        [Description("Optional mirror plane for mirrored AssemblyCopy. " + ToolDescriptions.PlaneWithDatum)] string? mirrorPlane = null,
        [Description("Optional: include assembly features (default false).")] bool includeAssemblyFeatures = false,
        [Description("Optional: add new components on update (default true).")] bool addNewComponentsOnUpdate = true,
        CancellationToken ct = default)
    {
        var req = new ManageAssemblyCopyRequest(
            EnumParser.ParseStrict<AssemblyCopyAction>(action, nameof(action)),
            copyName,
            sourceAssemblyPath,
            EnumParser.ParseStrict<AssemblyCopyComponentSelection>(componentSelection, nameof(componentSelection)),
            mirrorPlane,
            includeAssemblyFeatures,
            addNewComponentsOnUpdate);
        var res = await cad.ManageAssemblyCopyAsync(req, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    private static T? DeserializeOptional<T>(string? json, string paramName) where T : class
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;
        return JsonSerializer.Deserialize<T>(json, JsonOpts);
    }
}
