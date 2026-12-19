using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using CadMcp.Proxy;
using Xunit;

namespace CadMcp.Tests;

public sealed class HotSwapProxyTests
{
    [Fact]
    public async Task Proxy_HotSwapsRealMcpServerOnJunctionFlip_ReplaysInitAndEmitsListChanged()
    {
        if (!OperatingSystem.IsWindows())
            return;

        // Locate the built CadMcp.Server output directory containing solidedge-mcp.exe
        string serverOutDir = Path.GetDirectoryName(typeof(CadMcp.Server.DocumentTargetingFilter).Assembly.Location)!;
        string serverExe = Path.Combine(serverOutDir, "solidedge-mcp.exe");
        Assert.True(File.Exists(serverExe), $"Expected solidedge-mcp.exe at '{serverExe}'.");

        string tmpRoot = Path.Combine(Path.GetTempPath(), $"se_proxy_test_{Guid.NewGuid():N}");
        string v1Dir = Path.Combine(tmpRoot, "versions", "v1");
        string v2Dir = Path.Combine(tmpRoot, "versions", "v2");
        string currentLink = Path.Combine(tmpRoot, "current");

        try
        {
            CopyDirectory(serverOutDir, v1Dir);
            CopyDirectory(serverOutDir, v2Dir);
            CreateJunction(currentLink, v1Dir);

            using var hostToProxy = new AnonymousPipeServerStream(PipeDirection.Out);
            using var proxyInStream = new AnonymousPipeClientStream(PipeDirection.In, hostToProxy.GetClientHandleAsString());
            using var proxyToHost = new AnonymousPipeServerStream(PipeDirection.Out);
            using var hostReadStream = new AnonymousPipeClientStream(PipeDirection.In, proxyToHost.GetClientHandleAsString());

            using var hostWriter = new StreamWriter(hostToProxy, new UTF8Encoding(false)) { AutoFlush = true };
            using var proxyReader = new StreamReader(proxyInStream, new UTF8Encoding(false));
            using var proxyWriter = new StreamWriter(proxyToHost, new UTF8Encoding(false)) { AutoFlush = true };
            using var hostReader = new StreamReader(hostReadStream, new UTF8Encoding(false));
            var logWriter = new StringWriter();

            await using var proxy = new McpHotSwapProxy(
                currentDir: currentLink,
                exeName: "solidedge-mcp.exe",
                pollInterval: TimeSpan.FromMilliseconds(150),
                hostIn: proxyReader,
                hostOut: proxyWriter,
                log: logWriter);

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            Task runTask = proxy.RunAsync(cts.Token);

            // 1. Send initialize handshake
            await hostWriter.WriteLineAsync("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2024-11-05","capabilities":{},"clientInfo":{"name":"test","version":"1.0"}}}""");
            string? initResp = await ReadLineWithTimeoutAsync(hostReader, TimeSpan.FromSeconds(15));
            Assert.NotNull(initResp);
            using (var doc = JsonDocument.Parse(initResp!))
            {
                Assert.Equal(1, doc.RootElement.GetProperty("id").GetInt32());
                Assert.Equal("solidedge-mcp", doc.RootElement.GetProperty("result").GetProperty("serverInfo").GetProperty("name").GetString());
            }

            await hostWriter.WriteLineAsync("""{"jsonrpc":"2.0","method":"notifications/initialized"}""");

            // 2. Verify tools/list works on v1 and includes #44 documentName/documentPath
            await hostWriter.WriteLineAsync("""{"jsonrpc":"2.0","id":2,"method":"tools/list","params":{}}""");
            string? toolsResp1 = await ReadLineWithTimeoutAsync(hostReader, TimeSpan.FromSeconds(15));
            Assert.NotNull(toolsResp1);
            Assert.Contains("\"documentName\"", toolsResp1);
            Assert.Equal(Path.GetFullPath(v1Dir), proxy.ActiveTargetDir, StringComparer.OrdinalIgnoreCase);
            Assert.Equal(0, proxy.SwapCount);

            // 3. Flip the NTFS junction from v1 -> v2 while proxy is running!
            Directory.Delete(currentLink);
            CreateJunction(currentLink, v2Dir);

            // 4. Proxy idle poller should detect the flip, hot-swap, replay initialize, and emit tools/list_changed
            string? notif = await ReadLineWithTimeoutAsync(hostReader, TimeSpan.FromSeconds(15));
            Assert.NotNull(notif);
            using (var notifDoc = JsonDocument.Parse(notif!))
            {
                Assert.Equal("notifications/tools/list_changed", notifDoc.RootElement.GetProperty("method").GetString());
            }
            Assert.Equal(1, proxy.SwapCount);
            Assert.Equal(Path.GetFullPath(v2Dir), proxy.ActiveTargetDir, StringComparer.OrdinalIgnoreCase);

            // 5. Subsequent tools/list request succeeds cleanly on v2 with zero host reconnect!
            await hostWriter.WriteLineAsync("""{"jsonrpc":"2.0","id":3,"method":"tools/list","params":{}}""");
            string? toolsResp2 = await ReadLineWithTimeoutAsync(hostReader, TimeSpan.FromSeconds(15));
            Assert.NotNull(toolsResp2);
            using (var doc2 = JsonDocument.Parse(toolsResp2!))
            {
                Assert.Equal(3, doc2.RootElement.GetProperty("id").GetInt32());
                Assert.True(doc2.RootElement.GetProperty("result").GetProperty("tools").GetArrayLength() > 100);
            }

            // Close host stdin so proxy exits cleanly
            hostWriter.Dispose();
            hostToProxy.Dispose();
            await runTask.WaitAsync(TimeSpan.FromSeconds(10));
        }
        finally
        {
            try
            {
                if (Directory.Exists(currentLink))
                    Directory.Delete(currentLink);
            }
            catch { }
            try
            {
                if (Directory.Exists(tmpRoot))
                    Directory.Delete(tmpRoot, recursive: true);
            }
            catch { }
        }
    }

    private static async Task<string?> ReadLineWithTimeoutAsync(StreamReader reader, TimeSpan timeout)
    {
        using var cts = new CancellationTokenSource(timeout);
        return await reader.ReadLineAsync(cts.Token);
    }

    private static void CreateJunction(string linkPath, string targetDir)
    {
        using var p = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{linkPath}\" \"{targetDir}\"")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        })!;
        p.WaitForExit(5000);
        if (p.ExitCode != 0)
            throw new InvalidOperationException($"mklink /J failed: {p.StandardError.ReadToEnd()}");
    }

    private static void CopyDirectory(string sourceDir, string destDir)
    {
        Directory.CreateDirectory(destDir);
        foreach (string file in Directory.GetFiles(sourceDir))
        {
            File.Copy(file, Path.Combine(destDir, Path.GetFileName(file)), overwrite: true);
        }
    }
}
