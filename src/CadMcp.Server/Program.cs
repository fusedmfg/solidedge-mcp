using System.Reflection;
using CadMcp.Core.Abstractions;
using CadMcp.Server.Cli;
using CadMcp.Server.Diagnostics;
using CadMcp.SolidEdge;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Server;

// Handle explicit CLI subcommands (--version, doctor, configure, --help)
if (CliCommands.TryHandle(args) is int exitCode)
{
    return exitCode;
}

var minLogLevel = Enum.TryParse<LogLevel>(Environment.GetEnvironmentVariable("SOLIDEDGE_MCP_LOG_LEVEL"), ignoreCase: true, out var parsed)
    ? parsed
    : LogLevel.Information;
string? logPathOverride = Environment.GetEnvironmentVariable("SOLIDEDGE_MCP_LOG_DIR")
    ?? Environment.GetEnvironmentVariable("SOLIDEDGE_MCP_LOG_FILE");
string? logDir = !string.IsNullOrWhiteSpace(logPathOverride) && Path.HasExtension(logPathOverride)
    ? Path.GetDirectoryName(Path.GetFullPath(logPathOverride))
    : logPathOverride;
var fileLoggerProvider = new RollingFileLoggerProvider(logDir, minLogLevel);

var builder = Host.CreateApplicationBuilder(args);

// CRITICAL for stdio MCP servers: route all logs to stderr + rolling file so stdout carries pure JSON-RPC only
builder.Logging.ClearProviders();
builder.Logging.SetMinimumLevel(minLogLevel);
builder.Logging.AddConsole(options =>
{
    options.LogToStandardErrorThreshold = LogLevel.Trace;
});
builder.Logging.AddProvider(fileLoggerProvider);

builder.Services.AddSingleton(fileLoggerProvider);
builder.Services.AddSingleton<SolidEdgeSession>();
builder.Services.AddSingleton<ICadBackend, SolidEdgeBackend>();

string serverVersion = Assembly.GetExecutingAssembly()
    .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
    ?? "0.1.0-preview.2";

builder.Services
    .AddMcpServer(options =>
    {
        options.ServerInfo = new()
        {
            Name = "solidedge-mcp",
            Version = serverVersion
        };
    })
    .WithStdioServerTransport()
    .WithToolsFromAssembly();

var host = builder.Build();
await host.RunAsync();
return 0;
