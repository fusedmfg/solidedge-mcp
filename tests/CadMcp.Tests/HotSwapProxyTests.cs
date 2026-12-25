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
            CleanupTempRoot(currentLink, tmpRoot);
        }
    }

    [Fact]
    public async Task Proxy_FailedHotSwap_KeepsPreviousChildAlive_AndRetriesWhenTargetFixed()
    {
        if (!OperatingSystem.IsWindows())
            return;

        string tmpRoot = Path.Combine(Path.GetTempPath(), $"se_proxy_fail_{Guid.NewGuid():N}");
        string v1Dir = Path.Combine(tmpRoot, "versions", "v1");
        string v2BadDir = Path.Combine(tmpRoot, "versions", "v2bad");
        string v3GoodDir = Path.Combine(tmpRoot, "versions", "v3good");
        string currentLink = Path.Combine(tmpRoot, "current");

        const string goodPs1 = """
            [Console]::InputEncoding = [System.Text.UTF8Encoding]::new($false)
            [Console]::OutputEncoding = [System.Text.UTF8Encoding]::new($false)
            $ver = "__VER__"
            while ($null -ne ($line = [Console]::ReadLine())) {
                if ([string]::IsNullOrWhiteSpace($line)) { continue }
                if ($line -match '"id":("__proxy_reinit_\d+")') {
                    $rid = $Matches[1]
                    [Console]::WriteLine('{"jsonrpc":"2.0","id":' + $rid + ',"result":{"protocolVersion":"2024-11-05","capabilities":{"tools":{"listChanged":true}},"serverInfo":{"name":"fake","version":"' + $ver + '"}}}')
                    [Console]::Out.Flush()
                } elseif ($line -match '"method":"initialize"') {
                    [Console]::WriteLine('{"jsonrpc":"2.0","id":1,"result":{"protocolVersion":"2024-11-05","capabilities":{"tools":{"listChanged":true}},"serverInfo":{"name":"fake","version":"' + $ver + '"}}}')
                    [Console]::Out.Flush()
                } elseif ($line -match '"method":"ping"' -and $line -match '"id":(\d+)') {
                    [Console]::WriteLine('{"jsonrpc":"2.0","id":' + $Matches[1] + ',"result":{"version":"' + $ver + '"}}')
                    [Console]::Out.Flush()
                }
            }
            """;

        const string badPs1 = """
            [Console]::InputEncoding = [System.Text.UTF8Encoding]::new($false)
            [Console]::OutputEncoding = [System.Text.UTF8Encoding]::new($false)
            while ($null -ne ($line = [Console]::ReadLine())) {
                if ($line -match '"id":("__proxy_reinit_\d+")') {
                    [Console]::WriteLine('{"jsonrpc":"2.0","id":' + $Matches[1] + ',"error":{"code":-32000,"message":"bad init"}}')
                    [Console]::Out.Flush()
                    exit 1
                }
            }
            """;

        try
        {
            Directory.CreateDirectory(v1Dir);
            Directory.CreateDirectory(v2BadDir);
            Directory.CreateDirectory(v3GoodDir);
            foreach (var (dir, script) in new[] { (v1Dir, goodPs1.Replace("__VER__", "1.0")), (v2BadDir, badPs1), (v3GoodDir, goodPs1.Replace("__VER__", "3.0")) })
            {
                File.WriteAllText(Path.Combine(dir, "fake-mcp.ps1"), script, new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(dir, "fake-mcp.cmd"), "@echo off\r\npwsh -NoProfile -ExecutionPolicy Bypass -File \"%~dp0fake-mcp.ps1\"\r\n", Encoding.ASCII);
            }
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
                exeName: "fake-mcp.cmd",
                pollInterval: TimeSpan.FromMilliseconds(150),
                hostIn: proxyReader,
                hostOut: proxyWriter,
                log: logWriter);

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            Task runTask = proxy.RunAsync(cts.Token);

            await hostWriter.WriteLineAsync("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2024-11-05","capabilities":{},"clientInfo":{"name":"test","version":"1.0"}}}""");
            Assert.NotNull(await ReadLineWithTimeoutAsync(hostReader, TimeSpan.FromSeconds(15)));
            await hostWriter.WriteLineAsync("""{"jsonrpc":"2.0","method":"notifications/initialized"}""");

            // Flip to broken v2 — init returns error, swap MUST fail cleanly without killing v1 or committing v2bad!
            Directory.Delete(currentLink);
            CreateJunction(currentLink, v2BadDir);
            await Task.Delay(500);

            Assert.Equal(0, proxy.SwapCount);
            Assert.Equal(Path.GetFullPath(v1Dir), proxy.ActiveTargetDir, StringComparer.OrdinalIgnoreCase);

            // v1 must still answer pings cleanly
            await hostWriter.WriteLineAsync("""{"jsonrpc":"2.0","id":2,"method":"ping","params":{}}""");
            string? ping1 = await ReadLineWithTimeoutAsync(hostReader, TimeSpan.FromSeconds(15));
            Assert.NotNull(ping1);
            Assert.Contains("\"1.0\"", ping1);

            // Flip to working v3 — proxy MUST retry and swap cleanly!
            Directory.Delete(currentLink);
            CreateJunction(currentLink, v3GoodDir);
            string? notif = await ReadLineWithTimeoutAsync(hostReader, TimeSpan.FromSeconds(15));
            Assert.NotNull(notif);
            using (var notifDoc = JsonDocument.Parse(notif!))
                Assert.Equal("notifications/tools/list_changed", notifDoc.RootElement.GetProperty("method").GetString());
            Assert.Equal(1, proxy.SwapCount);
            Assert.Equal(Path.GetFullPath(v3GoodDir), proxy.ActiveTargetDir, StringComparer.OrdinalIgnoreCase);

            await hostWriter.WriteLineAsync("""{"jsonrpc":"2.0","id":3,"method":"ping","params":{}}""");
            string? ping3 = await ReadLineWithTimeoutAsync(hostReader, TimeSpan.FromSeconds(15));
            Assert.NotNull(ping3);
            Assert.Contains("\"3.0\"", ping3);

            hostWriter.Dispose();
            hostToProxy.Dispose();
            await runTask.WaitAsync(TimeSpan.FromSeconds(10));
        }
        finally
        {
            CleanupTempRoot(currentLink, tmpRoot);
        }
    }

    [Fact]
    public async Task Proxy_PerRequestProtocol_RespectsToolsListChangedOptOut_AndForwardsRejectedSubscription()
    {
        if (!OperatingSystem.IsWindows())
            return;

        string tmpRoot = Path.Combine(Path.GetTempPath(), $"se_proxy_subopt_{Guid.NewGuid():N}");
        string v1Dir = Path.Combine(tmpRoot, "versions", "v1");
        string v2Dir = Path.Combine(tmpRoot, "versions", "v2");
        string currentLink = Path.Combine(tmpRoot, "current");

        static string makeScript(bool rejectSub) => """
            [Console]::InputEncoding = [System.Text.UTF8Encoding]::new($false)
            [Console]::OutputEncoding = [System.Text.UTF8Encoding]::new($false)
            while ($null -ne ($line = [Console]::ReadLine())) {
                if ([string]::IsNullOrWhiteSpace($line)) { continue }
                if ($line -match '"method":"server/discover"') {
                    [Console]::WriteLine('{"jsonrpc":"2.0","id":1,"result":{"supportedVersions":["2026-07-28"]}}')
                    [Console]::Out.Flush()
                } elseif ($line -match '"method":"subscriptions/listen"' -and $line -match '"id":(\d+)') {
                    $sid = $Matches[1]
                    if (__REJECT__ -and $sid -eq "3") {
                        [Console]::WriteLine('{"jsonrpc":"2.0","id":' + $sid + ',"error":{"code":-32001,"message":"sub rejected"}}')
                    } else {
                        [Console]::WriteLine('{"method":"notifications/subscriptions/acknowledged","params":{"notifications":{"toolsListChanged":false},"_meta":{"io.modelcontextprotocol/subscriptionId":' + $sid + '}},"jsonrpc":"2.0"}')
                    }
                    [Console]::Out.Flush()
                } elseif ($line -match '"method":"ping"' -and $line -match '"id":(\d+)') {
                    [Console]::WriteLine('{"jsonrpc":"2.0","id":' + $Matches[1] + ',"result":{"ver":"__VER__"}}')
                    [Console]::Out.Flush()
                }
            }
            """
            .Replace("__REJECT__", rejectSub ? "$true" : "$false")
            .Replace("__VER__", rejectSub ? "v2" : "v1");

        try
        {
            Directory.CreateDirectory(v1Dir);
            Directory.CreateDirectory(v2Dir);
            File.WriteAllText(Path.Combine(v1Dir, "fake-mcp.ps1"), makeScript(false), new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(v2Dir, "fake-mcp.ps1"), makeScript(true), new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(v1Dir, "fake-mcp.cmd"), "@echo off\r\npwsh -NoProfile -ExecutionPolicy Bypass -File \"%~dp0fake-mcp.ps1\"\r\n", Encoding.ASCII);
            File.WriteAllText(Path.Combine(v2Dir, "fake-mcp.cmd"), "@echo off\r\npwsh -NoProfile -ExecutionPolicy Bypass -File \"%~dp0fake-mcp.ps1\"\r\n", Encoding.ASCII);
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
                exeName: "fake-mcp.cmd",
                pollInterval: TimeSpan.FromMilliseconds(150),
                hostIn: proxyReader,
                hostOut: proxyWriter,
                log: logWriter);

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            Task runTask = proxy.RunAsync(cts.Token);

            const string meta = """{"io.modelcontextprotocol/protocolVersion":"2026-07-28","io.modelcontextprotocol/clientInfo":{"name":"test","version":"1.0"},"io.modelcontextprotocol/clientCapabilities":{}}""";
            await hostWriter.WriteLineAsync("""{"jsonrpc":"2.0","id":1,"method":"server/discover","params":{"_meta":""" + meta + "}}");
            Assert.NotNull(await ReadLineWithTimeoutAsync(hostReader, TimeSpan.FromSeconds(15)));

            // Subscription id=2 explicitly opts OUT of toolsListChanged
            await hostWriter.WriteLineAsync("""{"jsonrpc":"2.0","id":2,"method":"subscriptions/listen","params":{"_meta":""" + meta + ""","notifications":{"toolsListChanged":false}}}""");
            Assert.NotNull(await ReadLineWithTimeoutAsync(hostReader, TimeSpan.FromSeconds(15)));

            // Subscription id=3 opts OUT too and will be rejected by v2 on replay
            await hostWriter.WriteLineAsync("""{"jsonrpc":"2.0","id":3,"method":"subscriptions/listen","params":{"_meta":""" + meta + ""","notifications":{"toolsListChanged":false}}}""");
            Assert.NotNull(await ReadLineWithTimeoutAsync(hostReader, TimeSpan.FromSeconds(15)));

            // Flip junction v1 -> v2
            Directory.Delete(currentLink);
            CreateJunction(currentLink, v2Dir);

            // H3: Next line from proxy MUST be the forwarded JSON-RPC error for id=3 (NOT swallowed, and NO tools/list_changed!)
            string? errLine = await ReadLineWithTimeoutAsync(hostReader, TimeSpan.FromSeconds(15));
            Assert.NotNull(errLine);
            using (var errDoc = JsonDocument.Parse(errLine!))
            {
                Assert.Equal(3, errDoc.RootElement.GetProperty("id").GetInt32());
                Assert.Equal(-32001, errDoc.RootElement.GetProperty("error").GetProperty("code").GetInt32());
            }
            Assert.Equal(1, proxy.SwapCount);

            // H2: Next line after ping must be ping response (proving NO stray notifications/tools/list_changed was emitted!)
            await hostWriter.WriteLineAsync("""{"jsonrpc":"2.0","id":4,"method":"ping","params":{"_meta":""" + meta + "}}");
            string? pingResp = await ReadLineWithTimeoutAsync(hostReader, TimeSpan.FromSeconds(15));
            Assert.NotNull(pingResp);
            using (var pingDoc = JsonDocument.Parse(pingResp!))
            {
                Assert.Equal(4, pingDoc.RootElement.GetProperty("id").GetInt32());
                Assert.Equal("v2", pingDoc.RootElement.GetProperty("result").GetProperty("ver").GetString());
            }

            hostWriter.Dispose();
            hostToProxy.Dispose();
            await runTask.WaitAsync(TimeSpan.FromSeconds(10));
        }
        finally
        {
            CleanupTempRoot(currentLink, tmpRoot);
        }
    }

    [Fact]
    public async Task Proxy_HotSwapsOnProtocol20260728_WithActiveSubscriptionsListen()
    {
        if (!OperatingSystem.IsWindows())
            return;

        string serverOutDir = Path.GetDirectoryName(typeof(CadMcp.Server.DocumentTargetingFilter).Assembly.Location)!;
        string serverExe = Path.Combine(serverOutDir, "solidedge-mcp.exe");
        Assert.True(File.Exists(serverExe), $"Expected solidedge-mcp.exe at '{serverExe}'.");

        string tmpRoot = Path.Combine(Path.GetTempPath(), $"se_proxy_2026_{Guid.NewGuid():N}");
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

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(45));
            Task runTask = proxy.RunAsync(cts.Token);

            const string meta = """{"io.modelcontextprotocol/protocolVersion":"2026-07-28","io.modelcontextprotocol/clientInfo":{"name":"antigravity-client","version":"1.0.0"},"io.modelcontextprotocol/clientCapabilities":{}}""";

            // 1. Send server/discover (no initialize handshake in 2026-07-28)
            await hostWriter.WriteLineAsync("""{"jsonrpc":"2.0","id":1,"method":"server/discover","params":{"_meta":""" + meta + "}}");
            string? discoverResp = await ReadLineWithTimeoutAsync(hostReader, TimeSpan.FromSeconds(15));
            Assert.NotNull(discoverResp);
            using (var doc = JsonDocument.Parse(discoverResp!))
            {
                Assert.Equal(1, doc.RootElement.GetProperty("id").GetInt32());
                Assert.Equal("2026-07-28", doc.RootElement.GetProperty("result").GetProperty("supportedVersions")[0].GetString());
            }

            // 2. Open long-lived subscriptions/listen (id=2) — server acks with notification and holds request open
            await hostWriter.WriteLineAsync("""{"jsonrpc":"2.0","id":2,"method":"subscriptions/listen","params":{"_meta":""" + meta + ""","notifications":{"toolsListChanged":true}}}""");
            string? ackNotif = await ReadLineWithTimeoutAsync(hostReader, TimeSpan.FromSeconds(15));
            Assert.NotNull(ackNotif);
            using (var ackDoc = JsonDocument.Parse(ackNotif!))
            {
                Assert.Equal("notifications/subscriptions/acknowledged", ackDoc.RootElement.GetProperty("method").GetString());
                Assert.Equal(2, ackDoc.RootElement.GetProperty("params").GetProperty("_meta").GetProperty("io.modelcontextprotocol/subscriptionId").GetInt32());
            }

            // 3. Verify tools/list works on v1 while subscriptions/listen id=2 remains open
            await hostWriter.WriteLineAsync("""{"jsonrpc":"2.0","id":3,"method":"tools/list","params":{"_meta":""" + meta + "}}");
            string? toolsResp1 = await ReadLineWithTimeoutAsync(hostReader, TimeSpan.FromSeconds(15));
            Assert.NotNull(toolsResp1);
            Assert.Contains("\"documentName\"", toolsResp1);
            Assert.Equal(Path.GetFullPath(v1Dir), proxy.ActiveTargetDir, StringComparer.OrdinalIgnoreCase);
            Assert.Equal(0, proxy.SwapCount);

            // 4. Flip the NTFS junction v1 -> v2 while subscriptions/listen id=2 is open!
            Directory.Delete(currentLink);
            CreateJunction(currentLink, v2Dir);

            // 5. Proxy must swap automatically, replay subscriptions/listen silently (suppressing duplicate ack),
            //    NOT leak cancellation errors from old child, and emit tools/list_changed scoped to subscriptionId=2
            string? notif = await ReadLineWithTimeoutAsync(hostReader, TimeSpan.FromSeconds(15));
            Assert.NotNull(notif);
            using (var notifDoc = JsonDocument.Parse(notif!))
            {
                Assert.Equal("notifications/tools/list_changed", notifDoc.RootElement.GetProperty("method").GetString());
                Assert.Equal(
                    2,
                    notifDoc.RootElement.GetProperty("params").GetProperty("_meta").GetProperty("io.modelcontextprotocol/subscriptionId").GetInt32());
            }
            Assert.Equal(1, proxy.SwapCount);
            Assert.Equal(Path.GetFullPath(v2Dir), proxy.ActiveTargetDir, StringComparer.OrdinalIgnoreCase);

            // 6. Subsequent tools/list succeeds on v2 with zero reconnect
            await hostWriter.WriteLineAsync("""{"jsonrpc":"2.0","id":4,"method":"tools/list","params":{"_meta":""" + meta + "}}");
            string? toolsResp2 = await ReadLineWithTimeoutAsync(hostReader, TimeSpan.FromSeconds(15));
            Assert.NotNull(toolsResp2);
            using (var doc2 = JsonDocument.Parse(toolsResp2!))
            {
                Assert.Equal(4, doc2.RootElement.GetProperty("id").GetInt32());
                Assert.True(doc2.RootElement.GetProperty("result").GetProperty("tools").GetArrayLength() > 100);
            }

            hostWriter.Dispose();
            hostToProxy.Dispose();
            await runTask.WaitAsync(TimeSpan.FromSeconds(10));
        }
        finally
        {
            CleanupTempRoot(currentLink, tmpRoot);
        }
    }

    [Fact]
    public async Task Proxy_HotSwapsAfterCancelledRequest_DoesNotLeakInFlightId()
    {
        if (!OperatingSystem.IsWindows())
            return;

        string tmpRoot = Path.Combine(Path.GetTempPath(), $"se_proxy_cancel_{Guid.NewGuid():N}");
        string v1Dir = Path.Combine(tmpRoot, "versions", "v1");
        string v2Dir = Path.Combine(tmpRoot, "versions", "v2");
        string currentLink = Path.Combine(tmpRoot, "current");

        // Minimal fake MCP stdio server in PowerShell that intentionally suppresses response to id=77
        // (matching MCP spec behavior for cancelled requests) and responds to initialize/ping.
        const string fakeServerPs1 = """
            [Console]::InputEncoding = [System.Text.UTF8Encoding]::new($false)
            [Console]::OutputEncoding = [System.Text.UTF8Encoding]::new($false)
            while ($null -ne ($line = [Console]::ReadLine())) {
                if ([string]::IsNullOrWhiteSpace($line)) { continue }
                if ($line -match '"id":("__proxy_reinit_\d+")') {
                    $rid = $Matches[1]
                    [Console]::WriteLine('{"jsonrpc":"2.0","id":' + $rid + ',"result":{"protocolVersion":"2024-11-05","capabilities":{"tools":{"listChanged":true}},"serverInfo":{"name":"fake","version":"2.0"}}}')
                    [Console]::Out.Flush()
                } elseif ($line -match '"method":"initialize"') {
                    [Console]::WriteLine('{"jsonrpc":"2.0","id":1,"result":{"protocolVersion":"2024-11-05","capabilities":{"tools":{"listChanged":true}},"serverInfo":{"name":"fake","version":"1.0"}}}')
                    [Console]::Out.Flush()
                } elseif ($line -match '"method":"tools/call"' -and $line -match '"id":77') {
                    # Intentionally suppress response (simulates cancelled tool call)
                } elseif ($line -match '"method":"ping"' -and $line -match '"id":(\d+)') {
                    $pidVal = $Matches[1]
                    [Console]::WriteLine('{"jsonrpc":"2.0","id":' + $pidVal + ',"result":{}}')
                    [Console]::Out.Flush()
                }
            }
            """;

        try
        {
            Directory.CreateDirectory(v1Dir);
            Directory.CreateDirectory(v2Dir);
            File.WriteAllText(Path.Combine(v1Dir, "fake-mcp.ps1"), fakeServerPs1, new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(v2Dir, "fake-mcp.ps1"), fakeServerPs1, new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(v1Dir, "fake-mcp.cmd"), "@echo off\r\npwsh -NoProfile -ExecutionPolicy Bypass -File \"%~dp0fake-mcp.ps1\"\r\n", Encoding.ASCII);
            File.WriteAllText(Path.Combine(v2Dir, "fake-mcp.cmd"), "@echo off\r\npwsh -NoProfile -ExecutionPolicy Bypass -File \"%~dp0fake-mcp.ps1\"\r\n", Encoding.ASCII);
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
                exeName: "fake-mcp.cmd",
                pollInterval: TimeSpan.FromMilliseconds(150),
                hostIn: proxyReader,
                hostOut: proxyWriter,
                log: logWriter);

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            Task runTask = proxy.RunAsync(cts.Token);

            await hostWriter.WriteLineAsync("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2024-11-05","capabilities":{},"clientInfo":{"name":"test","version":"1.0"}}}""");
            string? initResp = await ReadLineWithTimeoutAsync(hostReader, TimeSpan.FromSeconds(15));
            Assert.NotNull(initResp);
            await hostWriter.WriteLineAsync("""{"jsonrpc":"2.0","method":"notifications/initialized"}""");

            // Send request id=77 that will never receive a response, then cancel it per MCP spec
            await hostWriter.WriteLineAsync("""{"jsonrpc":"2.0","id":77,"method":"tools/call","params":{"name":"slow_tool","arguments":{}}}""");
            await hostWriter.WriteLineAsync("""{"jsonrpc":"2.0","method":"notifications/cancelled","params":{"requestId":77,"reason":"timeout"}}""");

            // Flip junction v1 -> v2; previously id=77 stayed leaked in _inFlightIds forever and blocked hot-swap!
            Directory.Delete(currentLink);
            CreateJunction(currentLink, v2Dir);

            string? notif = await ReadLineWithTimeoutAsync(hostReader, TimeSpan.FromSeconds(15));
            Assert.NotNull(notif);
            using (var notifDoc = JsonDocument.Parse(notif!))
            {
                Assert.Equal("notifications/tools/list_changed", notifDoc.RootElement.GetProperty("method").GetString());
            }
            Assert.Equal(1, proxy.SwapCount);
            Assert.Equal(Path.GetFullPath(v2Dir), proxy.ActiveTargetDir, StringComparer.OrdinalIgnoreCase);

            // Ping after swap succeeds on v2
            await hostWriter.WriteLineAsync("""{"jsonrpc":"2.0","id":88,"method":"ping","params":{}}""");
            string? pingResp = await ReadLineWithTimeoutAsync(hostReader, TimeSpan.FromSeconds(15));
            Assert.NotNull(pingResp);
            using (var pingDoc = JsonDocument.Parse(pingResp!))
            {
                Assert.Equal(88, pingDoc.RootElement.GetProperty("id").GetInt32());
            }

            hostWriter.Dispose();
            hostToProxy.Dispose();
            await runTask.WaitAsync(TimeSpan.FromSeconds(10));
        }
        finally
        {
            CleanupTempRoot(currentLink, tmpRoot);
        }
    }

    [Fact]
    public async Task Proxy_SurvivesTransientMissingJunctionDuringFlip()
    {
        if (!OperatingSystem.IsWindows())
            return;

        string serverOutDir = Path.GetDirectoryName(typeof(CadMcp.Server.DocumentTargetingFilter).Assembly.Location)!;
        string tmpRoot = Path.Combine(Path.GetTempPath(), $"se_proxy_gap_{Guid.NewGuid():N}");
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
                pollInterval: TimeSpan.FromMilliseconds(50),
                hostIn: proxyReader,
                hostOut: proxyWriter,
                log: logWriter);

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            Task runTask = proxy.RunAsync(cts.Token);

            await hostWriter.WriteLineAsync("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2024-11-05","capabilities":{},"clientInfo":{"name":"test","version":"1.0"}}}""");
            string? initResp = await ReadLineWithTimeoutAsync(hostReader, TimeSpan.FromSeconds(15));
            Assert.NotNull(initResp);
            await hostWriter.WriteLineAsync("""{"jsonrpc":"2.0","method":"notifications/initialized"}""");

            // Delete junction and leave a gap longer than several 50ms poll cycles
            Directory.Delete(currentLink);
            Assert.False(McpHotSwapProxy.TryResolveTargetDirectory(currentLink, out _));
            await Task.Delay(300);

            // Proxy must NOT have swapped or died during the gap
            Assert.Equal(0, proxy.SwapCount);
            Assert.Equal(Path.GetFullPath(v1Dir), proxy.ActiveTargetDir, StringComparer.OrdinalIgnoreCase);

            // Recreate junction pointing to v2; proxy should now hot-swap cleanly
            CreateJunction(currentLink, v2Dir);
            string? notif = await ReadLineWithTimeoutAsync(hostReader, TimeSpan.FromSeconds(15));
            Assert.NotNull(notif);
            using (var notifDoc = JsonDocument.Parse(notif!))
            {
                Assert.Equal("notifications/tools/list_changed", notifDoc.RootElement.GetProperty("method").GetString());
            }
            Assert.Equal(1, proxy.SwapCount);
            Assert.Equal(Path.GetFullPath(v2Dir), proxy.ActiveTargetDir, StringComparer.OrdinalIgnoreCase);

            hostWriter.Dispose();
            hostToProxy.Dispose();
            await runTask.WaitAsync(TimeSpan.FromSeconds(10));
        }
        finally
        {
            CleanupTempRoot(currentLink, tmpRoot);
        }
    }

    private static void CleanupTempRoot(string currentLink, string tmpRoot)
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
        if (!p.WaitForExit(5000))
        {
            try { p.Kill(entireProcessTree: true); } catch { }
            throw new TimeoutException($"mklink /J timed out creating junction '{linkPath}' -> '{targetDir}'.");
        }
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
