using System.ComponentModel;
using System.Text.Json;
using CadMcp.Core.Abstractions;
using ModelContextProtocol.Server;

namespace CadMcp.Server.Tools;

[McpServerToolType]
public sealed class SessionTools(ICadBackend cad)
{
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    [McpServerTool(Name = "cad_connect"), Description("Connect to an active Solid Edge 2026 instance, or launch one if not running.")]
    public async Task<string> ConnectAsync(
        [Description("Launch Solid Edge 2026 automatically if not already running (default true).")] bool launchIfNotRunning = true,
        [Description("Show the Solid Edge UI window (default true).")] bool visible = true,
        CancellationToken ct = default)
    {
        var status = await cad.ConnectAsync(launchIfNotRunning, visible, ct);
        return JsonSerializer.Serialize(status, JsonOpts);
    }

    [McpServerTool(Name = "cad_status"), Description("Return connection status, Solid Edge version, Parasolid kernel version, and active document info.")]
    public async Task<string> GetStatusAsync(CancellationToken ct = default)
    {
        var status = await cad.GetStatusAsync(ct);
        return JsonSerializer.Serialize(status, JsonOpts);
    }

    [McpServerTool(Name = "cad_new_part"), Description("Create a new Solid Edge 2026 Part (.par) document in Ordered parametric mode.")]
    public async Task<string> NewPartAsync(
        [Description("Optional path to a custom .par template file.")] string? templatePath = null,
        CancellationToken ct = default)
    {
        var doc = await cad.CreateNewPartAsync(templatePath, ct);
        return JsonSerializer.Serialize(doc, JsonOpts);
    }

    [McpServerTool(Name = "cad_open_document"), Description("Open an existing CAD document (.par, .asm, .psm, .x_t, .x_b, .stp) in Solid Edge 2026.")]
    public async Task<string> OpenDocumentAsync(
        [Description("Full file path to open.")] string filePath,
        CancellationToken ct = default)
    {
        var doc = await cad.OpenDocumentAsync(filePath, ct);
        return JsonSerializer.Serialize(doc, JsonOpts);
    }

    [McpServerTool(Name = "cad_save_document"), Description("Save the active Solid Edge document (optionally to a new path).")]
    public async Task<string> SaveDocumentAsync(
        [Description("Optional destination path (.par). Omit to save in place.")] string? filePath = null,
        CancellationToken ct = default)
    {
        var res = await cad.SaveDocumentAsync(filePath, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_close_document"), Description("Close the active Solid Edge document.")]
    public async Task<string> CloseDocumentAsync(
        [Description("Save changes before closing (default false).")] bool saveChanges = false,
        CancellationToken ct = default)
    {
        var res = await cad.CloseDocumentAsync(saveChanges, ct);
        return JsonSerializer.Serialize(res, JsonOpts);
    }

    [McpServerTool(Name = "cad_list_documents"), Description("List all currently open documents in Solid Edge 2026.")]
    public async Task<string> ListDocumentsAsync(CancellationToken ct = default)
    {
        var docs = await cad.ListOpenDocumentsAsync(ct);
        return JsonSerializer.Serialize(docs, JsonOpts);
    }
}
