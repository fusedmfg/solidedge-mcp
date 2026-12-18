using System.ComponentModel;
using System.Reflection;
using System.Text.Json;
using CadMcp.Server.Diagnostics;
using CadMcp.SolidEdge;
using ModelContextProtocol.Server;

namespace CadMcp.Server.Tools;

[McpServerToolType]
public sealed class DiagnosticsTools(SolidEdgeSession session, RollingFileLoggerProvider? fileLogger = null)
{
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    [McpServerTool(Name = "cad_get_diagnostics"), Description("Returns server version, rolling diagnostic log file path, and recent Solid Edge STA/COM operation timings and errors for debugging.")]
    public string GetDiagnostics(
        [Description("Maximum number of recent operations to return (default 30)")] int maxEntries = 30)
    {
        var version = Assembly.GetExecutingAssembly()
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? Assembly.GetExecutingAssembly().GetName().Version?.ToString()
            ?? "0.1.0-preview.2";

        var payload = new
        {
            ServerVersion = version,
            OsDescription = System.Runtime.InteropServices.RuntimeInformation.OSDescription,
            DotNetVersion = Environment.Version.ToString(),
            LogFilePath = fileLogger?.CurrentLogFilePath,
            RecentOperations = session.Diagnostics.Snapshot(Math.Clamp(maxEntries, 1, 200))
        };

        return JsonSerializer.Serialize(payload, JsonOpts);
    }
}
