using System.ComponentModel;
using System.Text.Json;
using CadMcp.Core.Abstractions;
using ModelContextProtocol.Server;

namespace CadMcp.Server.Tools;

[McpServerToolType]
public sealed class MetadataTools(ICadBackend cad)
{
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };

    [McpServerTool(Name = "cad_list_materials"), Description("List installed Solid Edge material libraries and materials within a library.")]
    public async Task<string> ListMaterialsAsync(
        [Description("Optional material library name (e.g. 'Materials', 'Materials-DIN'). Defaults to the first installed library.")] string? libraryName = null,
        CancellationToken ct = default)
    {
        var res = await cad.ListMaterialsAsync(libraryName, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_get_material"), Description("Get the currently assigned material name and key SI mechanical properties (density kg/m³, Young's modulus Pa, yield stress Pa) on the active document.")]
    public async Task<string> GetMaterialAsync(CancellationToken ct = default)
    {
        var res = await cad.GetMaterialAsync(ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_set_material"), Description("Assign a Solid Edge material to the active document from installed material libraries.")]
    public async Task<string> SetMaterialAsync(
        [Description("Material name (from cad_list_materials, case-insensitive).")] string materialName,
        [Description("Optional material library name. Searches all installed libraries if omitted.")] string? libraryName = null,
        CancellationToken ct = default)
    {
        var res = await cad.SetMaterialAsync(materialName, libraryName, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_list_properties"), Description("List document file properties across all property sets or a specific property set (e.g. 'SummaryInformation', 'Custom', 'ProjectInformation').")]
    public async Task<string> ListPropertiesAsync(
        [Description("Optional property set name (e.g. 'Custom', 'SummaryInformation'). Lists all sets if omitted.")] string? propertySet = null,
        CancellationToken ct = default)
    {
        var res = await cad.ListPropertiesAsync(propertySet, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_set_property"), Description("Set a standard or custom document property on the active document (adds the property automatically if propertySet is 'Custom').")]
    public async Task<string> SetPropertyAsync(
        [Description("Property name (e.g. 'Title', 'PartNumber', 'Revision').")] string name,
        [Description("Property value string.")] string value,
        [Description("Property set name (default 'Custom'; e.g. 'SummaryInformation', 'ProjectInformation').")] string propertySet = "Custom",
        CancellationToken ct = default)
    {
        var res = await cad.SetPropertyAsync(name, value, propertySet, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_delete_custom_property"), Description("Delete a custom file property by name from the active document's 'Custom' property set.")]
    public async Task<string> DeleteCustomPropertyAsync(
        [Description("Custom property name to delete.")] string name,
        CancellationToken ct = default)
    {
        var res = await cad.DeleteCustomPropertyAsync(name, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_check_body_geometry"), Description("Run Parasolid B-rep geometry validation on the active solid body (validity, faults, sliver faces, short edges, small faces, spike faces).")]
    public async Task<string> CheckBodyGeometryAsync(
        [Description("Sliver face width tolerance in mm (default 0.1).")] double sliverToleranceMm = 0.1,
        [Description("Short edge length tolerance in mm (default 0.1).")] double shortEdgeToleranceMm = 0.1,
        [Description("Small face fit-in radius tolerance in mm (default 0.1).")] double smallFaceRadiusMm = 0.1,
        [Description("Spike face width tolerance in mm (default 0.1).")] double spikeWidthMm = 0.1,
        CancellationToken ct = default)
    {
        var res = await cad.CheckBodyGeometryAsync(sliverToleranceMm, shortEdgeToleranceMm, smallFaceRadiusMm, spikeWidthMm, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_heal_and_optimize_body"), Description("Run Solid Edge's Parasolid body healing and geometry optimization on the active solid body.")]
    public async Task<string> HealAndOptimizeBodyAsync(
        [Description("Run geometry healing (default true).")] bool heal = true,
        [Description("Run B-rep optimization (default true).")] bool optimize = true,
        CancellationToken ct = default)
    {
        var res = await cad.HealAndOptimizeBodyAsync(heal, optimize, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }
}
