using System.Diagnostics;
using System.Reflection;
using System.Text;
using CadMcp.Proxy;

string currentDir = Environment.GetEnvironmentVariable("SOLIDEDGE_MCP_CURRENT_DIR")
    ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SolidEdgeMcp", "current");
string exeName = "solidedge-mcp.exe";
int pollMs = 2000;
var passthroughArgs = new List<string>();

for (int i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--version" or "-v":
            string proxyVer = Assembly.GetExecutingAssembly()
                .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.1.0";
            string resolved = McpHotSwapProxy.ResolveTargetDirectory(currentDir);
            Console.WriteLine($"solidedge-mcp-proxy {proxyVer} -> {resolved}");
            string targetExe = Path.Combine(resolved, exeName);
            if (File.Exists(targetExe))
            {
                using var p = Process.Start(new ProcessStartInfo(targetExe, "--version") { UseShellExecute = false });
                p?.WaitForExit(5000);
            }
            return 0;

        case "--target-dir" when i + 1 < args.Length:
            currentDir = args[++i];
            break;

        case "--exe-name" when i + 1 < args.Length:
            exeName = args[++i];
            break;

        case "--poll-ms" when i + 1 < args.Length && int.TryParse(args[++i], out int parsedPoll) && parsedPoll >= 0:
            pollMs = parsedPoll;
            break;

        default:
            passthroughArgs.Add(args[i]);
            break;
    }
}

// Enforce UTF-8 without BOM on stdio for strict MCP JSON-RPC framing
Console.InputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cts.Cancel();
};

string logFilePath = Environment.GetEnvironmentVariable("SOLIDEDGE_MCP_PROXY_LOG_FILE")
    ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SolidEdgeMcp", "logs", "solidedge-mcp-proxy.log");
using var teeLog = new TeeLogWriter(Console.Error, logFilePath);

await using var proxy = new McpHotSwapProxy(
    currentDir: currentDir,
    exeName: exeName,
    childArgs: [.. passthroughArgs],
    pollInterval: TimeSpan.FromMilliseconds(pollMs),
    log: teeLog);

await proxy.RunAsync(cts.Token);
return 0;

/// <summary>
/// Thread-safe best-effort tee writer that mirrors proxy diagnostics to stderr and a local log file.
/// Never throws and never touches stdout.
/// </summary>
file sealed class TeeLogWriter : TextWriter
{
    private readonly TextWriter _primary;
    private readonly StreamWriter? _file;
    private readonly object _lock = new();

    public override Encoding Encoding => new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    public TeeLogWriter(TextWriter primary, string logFilePath)
    {
        _primary = primary;
        try
        {
            string full = Path.GetFullPath(logFilePath);
            string? dir = Path.GetDirectoryName(full);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            var stream = new FileStream(full, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
            _file = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)) { AutoFlush = true };
        }
        catch
        {
            _file = null;
        }
    }

    public override void WriteLine(string? value)
    {
        lock (_lock)
        {
            try { _primary.WriteLine(value); _primary.Flush(); } catch { }
            if (_file is not null)
            {
                try { _file.WriteLine($"{DateTimeOffset.Now:O} {value}"); } catch { }
            }
        }
    }

    public override void Write(char value)
    {
        lock (_lock)
        {
            try { _primary.Write(value); } catch { }
        }
    }

    public override void Flush()
    {
        lock (_lock)
        {
            try { _primary.Flush(); } catch { }
            try { _file?.Flush(); } catch { }
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            lock (_lock)
            {
                try { _file?.Dispose(); } catch { }
            }
        }
        base.Dispose(disposing);
    }
}
