using System.ComponentModel;
using System.Text.Json;
using CadMcp.Core.Abstractions;
using ModelContextProtocol.Server;

namespace CadMcp.Server.Tools;

[McpServerToolType]
public sealed class VariableTools(ICadBackend cad)
{
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    [McpServerTool(Name = "cad_list_variables"), Description("List all parametric variables and expressions in the active Solid Edge document.")]
    public async Task<string> ListVariablesAsync(CancellationToken ct = default)
    {
        var vars = await cad.ListVariablesAsync(ct);
        return JsonSerializer.Serialize(vars, JsonOpts);
    }

    [McpServerTool(Name = "cad_set_variable"), Description("Update an existing parametric variable's value or formula (e.g. '25 mm' or 'Width * 0.5').")]
    public async Task<string> SetVariableAsync(
        [Description("Exact variable name.")] string name,
        [Description("New value with units or formula expression.")] string formulaOrValue,
        CancellationToken ct = default)
    {
        var res = await cad.SetVariableAsync(name, formulaOrValue, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_add_variable"), Description("Add a new user-defined parametric variable to the active document.")]
    public async Task<string> AddVariableAsync(
        [Description("New variable name.")] string name,
        [Description("Initial value or formula (e.g. '12.5 mm').")] string formulaOrValue,
        [Description("Unit category: 'mm', 'deg', or 'kg'.")] string units = "mm",
        CancellationToken ct = default)
    {
        var res = await cad.AddVariableAsync(name, formulaOrValue, units, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }
}
