using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace CadMcp.Server.Cli;

/// <summary>
/// End-user CLI utilities: `--version`, `doctor`, and `configure <client>`.
/// Executed only when explicit CLI arguments are passed; invoking with no arguments starts the MCP stdio server.
/// </summary>
internal static class CliCommands
{
    public static int? TryHandle(string[] args)
    {
        if (args.Length == 0) return null;

        string cmd = args[0].Trim().ToLowerInvariant();
        return cmd switch
        {
            "--version" or "-v" or "version" => PrintVersion(),
            "doctor" => RunDoctor(),
            "configure" => RunConfigure(args.Skip(1).ToArray()),
            "--help" or "-h" or "help" => PrintHelp(),
            _ => PrintUnknownCommand(args[0])
        };
    }

    private static int PrintUnknownCommand(string arg)
    {
        Console.Error.WriteLine($"Unknown argument '{arg}'. Run 'solidedge-mcp --help' for usage, or invoke with no arguments to start the MCP stdio server.");
        return 1;
    }

    private static string GetVersion() =>
        Assembly.GetExecutingAssembly()
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? Assembly.GetExecutingAssembly().GetName().Version?.ToString()
        ?? "0.1.0-preview.2";

    private static int PrintVersion()
    {
        Console.WriteLine($"solidedge-mcp {GetVersion()} (.NET {Environment.Version}, {RuntimeInformation.OSArchitecture})");
        return 0;
    }

    private static int PrintHelp()
    {
        Console.WriteLine(
            $"""
             solidedge-mcp {GetVersion()} — Siemens Solid Edge 2026 MCP Server

             Usage:
               solidedge-mcp                       Start MCP server over stdio (default)
               solidedge-mcp doctor                Verify Windows, Solid Edge COM registration, and log directory
               solidedge-mcp configure <client>    Print MCP config snippet (claude | cursor | vscode | windsurf | codex)
               solidedge-mcp --version             Show version and runtime info

             Environment Variables:
               SOLIDEDGE_MCP_LOG_LEVEL             Trace | Debug | Information (default) | Warning | Error
               SOLIDEDGE_MCP_LOG_DIR               Override rolling log directory path (SOLIDEDGE_MCP_LOG_FILE also accepted)
             """);
        return 0;
    }

    private static int RunDoctor()
    {
        Console.WriteLine($"solidedge-mcp doctor ({GetVersion()})");
        Console.WriteLine(new string('-', 56));
        int failures = 0;

        // 1. OS Check
        if (OperatingSystem.IsWindows())
            Console.WriteLine($"[PASS] OS: {RuntimeInformation.OSDescription}");
        else
        {
            Console.WriteLine($"[FAIL] OS: {RuntimeInformation.OSDescription} (Windows required for Solid Edge COM)");
            failures++;
        }

        // 2. .NET Runtime
        Console.WriteLine($"[PASS] Runtime: .NET {Environment.Version} ({RuntimeInformation.ProcessArchitecture})");

        // 3. Solid Edge COM ProgID registration
        if (OperatingSystem.IsWindows())
        {
            Type? seType = Type.GetTypeFromProgID("SolidEdge.Application");
            if (seType is not null)
                Console.WriteLine($"[PASS] Solid Edge COM ProgID registered: {seType.GUID}");
            else
            {
                Console.WriteLine("[FAIL] Solid Edge COM ProgID 'SolidEdge.Application' is not registered.");
                failures++;
            }

            // 4. Running Solid Edge process
            var procs = Process.GetProcessesByName("Edge");
            if (procs.Length > 0)
                Console.WriteLine($"[PASS] Solid Edge process running (PID {procs[0].Id})");
            else
                Console.WriteLine("[INFO] Solid Edge is not currently running (MCP will auto-launch on cad_connect).");

            // 5. Parasolid kernel check
            const string siemensRoot = @"C:\Program Files\Siemens";
            string? psDll = Directory.Exists(siemensRoot)
                ? Directory.GetDirectories(siemensRoot, "Solid Edge*")
                    .OrderByDescending(d => d, StringComparer.OrdinalIgnoreCase)
                    .Select(d => Path.Combine(d, "Program", "pskernel.dll"))
                    .FirstOrDefault(File.Exists)
                : null;
            if (psDll is not null)
                Console.WriteLine($"[PASS] Parasolid kernel: {FileVersionInfo.GetVersionInfo(psDll).FileVersion} ({psDll})");
            else
                Console.WriteLine("[WARN] Could not locate pskernel.dll under C:\\Program Files\\Siemens\\Solid Edge*");
        }

        // 6. Log directory writability
        string? logPathOverride = Environment.GetEnvironmentVariable("SOLIDEDGE_MCP_LOG_DIR")
            ?? Environment.GetEnvironmentVariable("SOLIDEDGE_MCP_LOG_FILE");
        string logDir = !string.IsNullOrWhiteSpace(logPathOverride)
            ? (Path.HasExtension(logPathOverride) ? Path.GetDirectoryName(Path.GetFullPath(logPathOverride))! : logPathOverride)
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SolidEdgeMcp", "logs");
        try
        {
            Directory.CreateDirectory(logDir);
            string probe = Path.Combine(logDir, ".write-test");
            File.WriteAllText(probe, "ok");
            File.Delete(probe);
            Console.WriteLine($"[PASS] Log directory writable: {logDir}");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[FAIL] Log directory not writable ({logDir}): {ex.Message}");
            failures++;
        }

        Console.WriteLine(new string('-', 56));
        Console.WriteLine(failures == 0 ? "All critical checks passed." : $"{failures} critical check(s) failed.");
        return failures == 0 ? 0 : 1;
    }

    private static int RunConfigure(string[] args)
    {
        string client = args.Length > 0 ? args[0].ToLowerInvariant() : "claude";
        string exePath = Environment.ProcessPath ?? "solidedge-mcp";

        object snippet = client switch
        {
            "vscode" => new
            {
                servers = new Dictionary<string, object>
                {
                    ["solidedge-mcp"] = new { type = "stdio", command = exePath, args = Array.Empty<string>() }
                }
            },
            _ => new
            {
                mcpServers = new Dictionary<string, object>
                {
                    ["solidedge-mcp"] = new { command = exePath, args = Array.Empty<string>() }
                }
            }
        };

        Console.WriteLine($"# MCP configuration snippet for '{client}':");
        Console.WriteLine(JsonSerializer.Serialize(snippet, new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }
}
