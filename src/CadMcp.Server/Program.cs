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
    ?? "0.1.0-preview.4";

builder.Services
    .AddMcpServer(options =>
    {
        options.ServerInfo = new()
        {
            Name = "solidedge-mcp",
            Version = serverVersion
        };
        options.Filters.Request.ListToolsFilters.Add(next => async (context, ct) =>
        {
            var result = await next(context, ct);
            CadMcp.Server.DocumentTargetingFilter.AugmentTools(result?.Tools);
            return result!;
        });
        options.Filters.Request.CallToolFilters.Add(next => async (context, ct) =>
        {
            using var _ = SolidEdgeSession.BeginCallFailureScope(out var readFailure);
            try
            {
                context.Params = CadMcp.Server.DocumentTargetingFilter.ExtractTargetArguments(
                    context.Params,
                    out string? targetDocumentName,
                    out string? targetDocumentPath) ?? context.Params;
                using var targetScope = SolidEdgeSession.BeginTargetDocumentScope(targetDocumentName, targetDocumentPath);
                var result = await next(context, ct);
                if (result?.IsError == true)
                {
                    var failure = readFailure();
                    if (failure is { Success: false } && !string.IsNullOrWhiteSpace(failure.Error))
                    {
                        result.Content ??= [];
                        bool alreadyPresent = result.Content
                            .OfType<ModelContextProtocol.Protocol.TextContentBlock>()
                            .Any(b => b.Text.Contains(failure.Error, StringComparison.Ordinal));
                        if (!alreadyPresent)
                        {
                            result.Content.Add(new ModelContextProtocol.Protocol.TextContentBlock
                            {
                                Text = $"Detail ({failure.Operation}): {failure.Error}"
                            });
                        }
                    }
                }
                return result!;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return new ModelContextProtocol.Protocol.CallToolResult
                {
                    IsError = true,
                    Content =
                    [
                        new ModelContextProtocol.Protocol.TextContentBlock
                        {
                            Text = $"{ex.GetType().Name}: {ex.Message}"
                        }
                    ]
                };
            }
        });
    })
    .WithStdioServerTransport()
    .WithToolsFromAssembly();

var host = builder.Build();
await host.RunAsync();
return 0;
