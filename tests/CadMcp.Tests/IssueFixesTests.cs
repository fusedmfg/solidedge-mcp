using System.Text.Json;
using CadMcp.Core.Models;
using CadMcp.Server;
using CadMcp.Server.Tools;
using CadMcp.SolidEdge;
using ModelContextProtocol.Protocol;
using Xunit;

namespace CadMcp.Tests;

[Collection("SolidEdgeLive")]
public sealed class IssueFixesTests
{
    // === Headless Unit Tests (#35, #37, #38) ===

    [Fact]
    public async Task InteropTools_GetBoundingBox_RoutesIncludeHiddenFlag()
    {
        var mock = new CadMcp.Tests.ModelLibrary.RecordingCadBackend();
        await mock.CreateNewAssemblyAsync();
        var tools = new InteropTools(mock);

        string defaultJson = await tools.GetBoundingBoxAsync();
        Assert.Contains("\"SizeXMm\": 50", defaultJson);
        Assert.Contains("GetBoundingBox()", mock.CallLog);

        string hiddenJson = await tools.GetBoundingBoxAsync(includeHidden: true);
        Assert.Contains("\"SizeXMm\": 50", hiddenJson);
        Assert.Contains("GetBoundingBox(includeHidden=true)", mock.CallLog);
    }

    [Fact]
    public async Task ModelingTools_ExtrudeSketch_ValidatesProfileSideEnum()
    {
        var mock = new CadMcp.Tests.ModelLibrary.RecordingCadBackend();
        await mock.CreateNewPartAsync();
        var tools = new ModelingTools(mock);
        string triJson = """
            [
              {"Kind":"Line","X1":0,"Y1":0,"X2":20,"Y2":0},
              {"Kind":"Line","X1":20,"Y1":0,"X2":0,"Y2":15},
              {"Kind":"Line","X1":0,"Y1":15,"X2":0,"Y2":0}
            ]
            """;

        string autoRes = await tools.ExtrudeSketchAsync(triJson, 10.0, isCutout: true, plane: "RightYZ", profileSide: "Auto");
        Assert.Contains("\"Success\": true", autoRes, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("ExtrudeSketch(3segs,cut=True,side=Auto)", mock.CallLog);

        string rightRes = await tools.ExtrudeSketchAsync(triJson, 10.0, isCutout: true, plane: "RightYZ", profileSide: "Right");
        Assert.Contains("\"Success\": true", rightRes, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("ExtrudeSketch(3segs,cut=True,side=Right)", mock.CallLog);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            tools.ExtrudeSketchAsync(triJson, 10.0, isCutout: true, plane: "RightYZ", profileSide: "Sideways"));
    }

    [Fact]
    public void ExtrudeSketch_ComputeClosedLoopSignedArea_HandlesCurvedArcsAndNestedLoops()
    {
        // 2-segment CCW D-shape: vertical chord (0,10)->(0,-10) + CCW semicircle centered at (0,0) from (0,-10) to (0,10)
        // Expected area = +0.5 * pi * 10^2 = +157.08
        IReadOnlyList<SketchSegment2D> ccwD =
        [
            new("Line", 0, 10, 0, -10),
            new("ArcCenter", 0, 0, 0, -10, 0, 10),
        ];
        double ccwDArea = SolidEdgeBackend.ComputeClosedLoopSignedArea(ccwD);
        Assert.InRange(ccwDArea, 156.5, 157.6);
        Assert.Equal(SeConstants.IgLeft, SolidEdgeBackend.ResolveSketchProfileSide(ccwD, isCutout: true, SketchProfileSide.Auto));

        // 2-segment CW D-shape: chord (0,-10)->(0,10) + Arc3Pt sweeping CW from (0,10) via (10,0) to (0,-10)
        // Expected area = -157.08
        IReadOnlyList<SketchSegment2D> cwD =
        [
            new("Line", 0, -10, 0, 10),
            new("Arc3Pt", 0, 10, 10, 0, 0, -10),
        ];
        double cwDArea = SolidEdgeBackend.ComputeClosedLoopSignedArea(cwD);
        Assert.InRange(cwDArea, -157.6, -156.5);
        Assert.Equal(SeConstants.IgRight, SolidEdgeBackend.ResolveSketchProfileSide(cwD, isCutout: true, SketchProfileSide.Auto));

        // Multi-loop nested sketch: small CCW inner square (area +100) + large CW outer square (area -1600)
        // Must pick the largest-|area| outer loop (-1600 => IgRight)
        IReadOnlyList<SketchSegment2D> nested =
        [
            // Inner CCW 10x10 square
            new("Line", 0, 0, 10, 0), new("Line", 10, 0, 10, 10), new("Line", 10, 10, 0, 10), new("Line", 0, 10, 0, 0),
            // Outer CW 40x40 square
            new("Line", -20, -20, -20, 20), new("Line", -20, 20, 20, 20), new("Line", 20, 20, 20, -20), new("Line", 20, -20, -20, -20),
        ];
        Assert.InRange(SolidEdgeBackend.ComputeClosedLoopSignedArea(nested), -1601, -1599);
        Assert.Equal(SeConstants.IgRight, SolidEdgeBackend.ResolveSketchProfileSide(nested, isCutout: true, SketchProfileSide.Auto));
    }

    [Fact]
    public void ExtrudeSketch_ResolveSketchProfileSide_HandlesCcwAndCwLoopsDeterministically()
    {
        // CCW triangle: (0,0) -> (30,0) -> (0,20) -> (0,0), signed area = +300
        IReadOnlyList<SketchSegment2D> ccwTri =
        [
            new("Line", 0, 0, 30, 0),
            new("Line", 30, 0, 0, 20),
            new("Line", 0, 20, 0, 0),
        ];
        // CW triangle: (0,0) -> (0,20) -> (30,0) -> (0,0), signed area = -300
        IReadOnlyList<SketchSegment2D> cwTri =
        [
            new("Line", 0, 0, 0, 20),
            new("Line", 0, 20, 30, 0),
            new("Line", 30, 0, 0, 0),
        ];

        Assert.InRange(SolidEdgeBackend.ComputeClosedLoopSignedArea(ccwTri), 299.9, 300.1);
        Assert.InRange(SolidEdgeBackend.ComputeClosedLoopSignedArea(cwTri), -300.1, -299.9);

        Assert.Equal(SeConstants.IgLeft, SolidEdgeBackend.ResolveSketchProfileSide(ccwTri, isCutout: true, SketchProfileSide.Auto));
        Assert.Equal(SeConstants.IgRight, SolidEdgeBackend.ResolveSketchProfileSide(cwTri, isCutout: true, SketchProfileSide.Auto));
        Assert.Equal(SeConstants.IgRight, SolidEdgeBackend.ResolveSketchProfileSide(ccwTri, isCutout: true, SketchProfileSide.Right));
        Assert.Equal(SeConstants.IgLeft, SolidEdgeBackend.ResolveSketchProfileSide(cwTri, isCutout: true, SketchProfileSide.Left));
    }

    [Fact]
    public async Task SolidEdgeSession_ParallelRunOnStaAsync_SerializesStrictlyWithoutOverlap()
    {
        await using var session = new SolidEdgeSession();
        int active = 0;
        int maxConcurrent = 0;
        var threadIds = new System.Collections.Concurrent.ConcurrentBag<int>();

        var tasks = Enumerable.Range(0, 24).Select(i =>
            session.RunOnStaAsync(() =>
            {
                int now = Interlocked.Increment(ref active);
                int prevMax;
                do { prevMax = maxConcurrent; } while (now > prevMax && Interlocked.CompareExchange(ref maxConcurrent, now, prevMax) != prevMax);
                threadIds.Add(Environment.CurrentManagedThreadId);
                Thread.Sleep(5);
                Interlocked.Decrement(ref active);
                return i * 2;
            })).ToArray();

        int[] results = await Task.WhenAll(tasks);

        Assert.Equal(24, results.Length);
        Assert.Equal(Enumerable.Range(0, 24).Select(i => i * 2).ToArray(), results);
        Assert.Equal(1, maxConcurrent);
        Assert.Single(threadIds.Distinct());
        Assert.Equal(24, session.SerializedCallCount);
        Assert.True(session.ContendedWaitCount > 0, "Expected parallel tasks to contend on single-flight gate.");
    }

    [Fact]
    public async Task SolidEdgeSession_ReleasesGateOnExceptionAndUnblocksWaitersOnDispose()
    {
        // 1. Gate must release cleanly after an STA exception so subsequent calls succeed
        await using (var session = new SolidEdgeSession())
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                session.RunOnStaAsync<int>(() => throw new InvalidOperationException("boom")));
            int ok = await session.RunOnStaAsync(() => 42);
            Assert.Equal(42, ok);
        }

        // 2. Disposing while a waiter is blocked on _callGate must throw ObjectDisposedException (never deadlock)
        var s2 = new SolidEdgeSession();
        using var entered = new ManualResetEventSlim(false);
        using var release = new ManualResetEventSlim(false);

        var holder = s2.RunOnStaAsync(() =>
        {
            entered.Set();
            release.Wait(TimeSpan.FromSeconds(5));
            return 1;
        });
        Assert.True(entered.Wait(TimeSpan.FromSeconds(5)));

        var waiter = s2.RunOnStaAsync(() => 2);
        await Task.Delay(30); // let waiter enter _callGate.WaitAsync
        release.Set();
        await s2.DisposeAsync();
        await holder;

        await Assert.ThrowsAnyAsync<ObjectDisposedException>(() => waiter.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    // === Live Solid Edge 2026 Verification Tests (#34-#38) ===

    [Fact]
    [Trait("Category", "Live")]
    public async Task Live_Issue34_SetOccurrenceGrounded_IsIdempotentOnAlreadyGroundedOccurrence()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("SOLIDEDGE_LIVE_TESTS"), "1", StringComparison.Ordinal))
            return;

        string tmpDir = Path.Combine(Path.GetTempPath(), $"se_i34_{Guid.NewGuid():N}");
        await using var backend = LiveTestBackendFactory.Create();

        try
        {
            Directory.CreateDirectory(tmpDir);
            await backend.ConnectAsync(launchIfNotRunning: true, visible: true);

            string partPath = Path.Combine(tmpDir, "Block.par");
            await backend.CreateNewPartAsync();
            Assert.True((await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(20, 20, 20))).Success);
            Assert.True((await backend.SaveDocumentAsync(partPath)).Success);
            await backend.CloseDocumentAsync(false);

            await backend.CreateNewAssemblyAsync();
            var occ = await backend.AddAssemblyOccurrenceAsync(partPath, 0, 0, 0);

            // Newly added occurrence is auto-grounded: grounding again must succeed idempotently!
            var g1 = await backend.SetOccurrenceGroundedAsync(occ.Name, grounded: true);
            Assert.True(g1.Success, g1.Message);
            Assert.Contains("already grounded", g1.Message, StringComparison.OrdinalIgnoreCase);

            // Unground -> Changed = true; unground again -> Changed = false
            var u1 = await backend.SetOccurrenceGroundedAsync(occ.Name, grounded: false);
            Assert.True(u1.Success, u1.Message);
            var u2 = await backend.SetOccurrenceGroundedAsync(occ.Name, grounded: false);
            Assert.True(u2.Success, u2.Message);
            Assert.Contains("already ungrounded", u2.Message, StringComparison.OrdinalIgnoreCase);

            // Re-ground -> succeeds; re-ground again -> idempotent
            var g2 = await backend.SetOccurrenceGroundedAsync(occ.Name, grounded: true);
            Assert.True(g2.Success, g2.Message);
            var g3 = await backend.SetOccurrenceGroundedAsync(occ.Name, grounded: true);
            Assert.True(g3.Success, g3.Message);
            Assert.Contains("already grounded", g3.Message, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
            LiveTestCleanup.DeleteDirectoryBestEffort(tmpDir);
        }
    }

    [Fact]
    [Trait("Category", "Live")]
    public async Task Live_Issue35_GetBoundingBox_SupportsAssemblyDocuments()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("SOLIDEDGE_LIVE_TESTS"), "1", StringComparison.Ordinal))
            return;

        string tmpDir = Path.Combine(Path.GetTempPath(), $"se_i35_{Guid.NewGuid():N}");
        await using var backend = LiveTestBackendFactory.Create();

        try
        {
            Directory.CreateDirectory(tmpDir);
            await backend.ConnectAsync(launchIfNotRunning: true, visible: true);

            // 40 x 20 x 10 mm box centered in XY (X=-20..20, Y=-10..10, Z=0..10)
            string partPath = Path.Combine(tmpDir, "Box40x20x10.par");
            await backend.CreateNewPartAsync();
            Assert.True((await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(40, 20, 10, Direction: ExtrudeDirection.Positive))).Success);
            Assert.True((await backend.SaveDocumentAsync(partPath)).Success);
            await backend.CloseDocumentAsync(false);

            await backend.CreateNewAssemblyAsync();
            await backend.AddAssemblyOccurrenceAsync(partPath, 0, 0, 0);
            await backend.AddAssemblyOccurrenceAsync(partPath, 100, 50, 30);

            // Aggregate world-space box: X=-20..120 (140), Y=-10..60 (70), Z=0..40 (40)
            var bbox = await backend.GetBoundingBoxAsync();
            Assert.InRange(bbox.SizeXMm, 139.0, 141.0);
            Assert.InRange(bbox.SizeYMm, 69.0, 71.0);
            Assert.InRange(bbox.SizeZMm, 39.0, 41.0);
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
            LiveTestCleanup.DeleteDirectoryBestEffort(tmpDir);
        }
    }

    [Fact]
    [Trait("Category", "Live")]
    public async Task Live_Issue36_ExportModel_PreservesStepAndIgesExtensions()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("SOLIDEDGE_LIVE_TESTS"), "1", StringComparison.Ordinal))
            return;

        string tmpDir = Path.Combine(Path.GetTempPath(), $"se_i36_{Guid.NewGuid():N}");
        await using var backend = LiveTestBackendFactory.Create();

        try
        {
            Directory.CreateDirectory(tmpDir);
            await backend.ConnectAsync(launchIfNotRunning: true, visible: true);

            await backend.CreateNewPartAsync();
            Assert.True((await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(30, 20, 10))).Success);

            string stepPath = Path.Combine(tmpDir, "ARA320514.step");
            var stepRes = await backend.ExportAsync(stepPath, CadExportFormat.Step);
            Assert.Equal(Path.GetFullPath(stepPath), stepRes.OutputPath, ignoreCase: true);
            Assert.True(File.Exists(stepPath), $"Expected exact .step file at {stepPath}");
            Assert.True(stepRes.FileSizeBytes > 500);
            Assert.False(File.Exists(Path.ChangeExtension(stepPath, ".stp")), "Should not leave behind a renamed .stp file.");

            string igesPath = Path.Combine(tmpDir, "ARA320514.iges");
            var igesRes = await backend.ExportAsync(igesPath, CadExportFormat.Iges);
            Assert.Equal(Path.GetFullPath(igesPath), igesRes.OutputPath, ignoreCase: true);
            Assert.True(File.Exists(igesPath), $"Expected exact .iges file at {igesPath}");
            Assert.True(igesRes.FileSizeBytes > 500);
            Assert.Empty(Directory.GetFiles(tmpDir, "*._se_export_*"));
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
            LiveTestCleanup.DeleteDirectoryBestEffort(tmpDir);
        }
    }

    [Fact]
    [Trait("Category", "Live")]
    public async Task Live_Issue37_ExtrudeSketch_RightYZ_ExteriorTriangleCutout_CutsInteriorNotBulk()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("SOLIDEDGE_LIVE_TESTS"), "1", StringComparison.Ordinal))
            return;

        await using var backend = LiveTestBackendFactory.Create();

        try
        {
            await backend.ConnectAsync(launchIfNotRunning: true, visible: true);
            await backend.CreateNewPartAsync();
            // 100 (X) x 60 (Y) x 40 (Z) block centered in XY => X=-50..50, Y=-30..30, Z=0..40, Volume = 240,000 mm^3
            Assert.True((await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(100, 60, 40, Direction: ExtrudeDirection.Positive))).Success);
            var massBefore = await backend.GetMassPropertiesAsync();
            Assert.InRange(massBefore.VolumeCubicMm, 239_000, 241_000);

            // CW exterior shoulder triangle on RightYZ (plane coords: u=Y, v=Z) removing front-top corner (Y=0..30, Z=20..40)
            // Area = 0.5 * 30 * 20 = 300 mm^2 * 100 mm = 30,000 mm^3 removed => remaining = 210,000 mm^3
            IReadOnlyList<SketchSegment2D> cwShoulderTri =
            [
                new("Line", 0, 40, 30, 40),
                new("Line", 30, 40, 30, 20),
                new("Line", 30, 20, 0, 40),
            ];
            var cut1 = await backend.ExtrudeSketchAsync(new ExtrudeSketchRequest(
                cwShoulderTri, DepthMm: 120.0, IsCutout: true,
                Plane: PlaneReference.RightYZ, Direction: ExtrudeDirection.Symmetric));
            Assert.True(cut1.Success, cut1.Message);

            var massAfterCw = await backend.GetMassPropertiesAsync();
            Assert.InRange(massAfterCw.VolumeCubicMm, 205_000, 215_000);

            // CCW exterior shoulder triangle on opposite rear-top corner (Y=-30..0, Z=20..40)
            // (-30,20) -> (0,40) -> (-30,40) -> (-30,20): signed area = +300 (true CCW)
            // Removes another 30,000 mm^3 => remaining = 180,000 mm^3
            IReadOnlyList<SketchSegment2D> ccwShoulderTri =
            [
                new("Line", -30, 20, 0, 40),
                new("Line", 0, 40, -30, 40),
                new("Line", -30, 40, -30, 20),
            ];
            var cut2 = await backend.ExtrudeSketchAsync(new ExtrudeSketchRequest(
                ccwShoulderTri, DepthMm: 120.0, IsCutout: true,
                Plane: PlaneReference.RightYZ, Direction: ExtrudeDirection.Symmetric));
            Assert.True(cut2.Success, cut2.Message);

            var massAfterCcw = await backend.GetMassPropertiesAsync();
            Assert.InRange(massAfterCcw.VolumeCubicMm, 175_000, 185_000);
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
        }
    }

    [Fact]
    [Trait("Category", "Live")]
    public async Task Live_Issue38_ParallelMcpRequests_SerializeCleanlyAgainstSolidEdge()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("SOLIDEDGE_LIVE_TESTS"), "1", StringComparison.Ordinal))
            return;

        await using var backend = LiveTestBackendFactory.Create();

        try
        {
            await backend.ConnectAsync(launchIfNotRunning: true, visible: true);
            await backend.CreateNewPartAsync();
            Assert.True((await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(50, 30, 20))).Success);

            // Fire 8 concurrent inspection requests in parallel against the single STA Solid Edge COM session
            var t1 = backend.GetBoundingBoxAsync();
            var t2 = backend.GetMassPropertiesAsync();
            var t3 = backend.ListFeaturesAsync();
            var t4 = backend.QueryFacesAsync();
            var t5 = backend.GetBoundingBoxAsync();
            var t6 = backend.GetMassPropertiesAsync();
            var t7 = backend.ListFeaturesAsync();
            var t8 = backend.QueryFacesAsync();

            await Task.WhenAll(t1, t2, t3, t4, t5, t6, t7, t8);

            Assert.InRange((await t1).SizeXMm, 49.5, 50.5);
            Assert.InRange((await t2).VolumeCubicMm, 29_500, 30_500);
            Assert.NotEmpty(await t3);
            Assert.Equal(6, (await t4).Count);
            Assert.InRange((await t5).SizeXMm, 49.5, 50.5);
            Assert.InRange((await t6).VolumeCubicMm, 29_500, 30_500);
            Assert.NotEmpty(await t7);
            Assert.Equal(6, (await t8).Count);
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
        }
    }

    [Fact]
    public void Issue40_AllPlaneBasedToolSchemas_DocumentBuiltInPlaneNormalsAndAxes()
    {
        var toolMethods = typeof(ModelingTools).Assembly
            .GetTypes()
            .SelectMany(t => t.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static))
            .Where(m => m.GetCustomAttributes(typeof(ModelContextProtocol.Server.McpServerToolAttribute), false).Length > 0)
            .ToList();

        int checkedParams = 0;
        foreach (var method in toolMethods)
        {
            foreach (var param in method.GetParameters())
            {
                var desc = param.GetCustomAttributes(typeof(System.ComponentModel.DescriptionAttribute), false)
                    .OfType<System.ComponentModel.DescriptionAttribute>()
                    .FirstOrDefault()?.Description;
                if (param.ParameterType != typeof(string) || desc is null || !desc.Contains("RightYZ", StringComparison.Ordinal))
                    continue;

                checkedParams++;
                Assert.Contains("TopXY (normal +Z, sketch X=+X, Y=+Y)", desc, StringComparison.Ordinal);
                Assert.Contains("FrontXZ (normal -Y, sketch X=+X, Y=+Z)", desc, StringComparison.Ordinal);
                Assert.Contains("RightYZ (normal +X, sketch X=+Y, Y=+Z)", desc, StringComparison.Ordinal);
            }
        }

        Assert.True(checkedParams >= 25, $"Expected at least 25 plane-parameter tool schemas documenting built-in normals, found {checkedParams}.");
    }

    [Fact]
    [Trait("Category", "Live")]
    public async Task Live_Issue39_CheckInterference_ReturnsCollidingOccurrencePairNames()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("SOLIDEDGE_LIVE_TESTS"), "1", StringComparison.Ordinal))
            return;

        string tmpDir = Path.Combine(Path.GetTempPath(), $"se_i39_{Guid.NewGuid():N}");
        await using var backend = LiveTestBackendFactory.Create();

        try
        {
            Directory.CreateDirectory(tmpDir);
            await backend.ConnectAsync(launchIfNotRunning: true, visible: true);

            string partAPath = Path.Combine(tmpDir, "PartA.par");
            await backend.CreateNewPartAsync();
            Assert.True((await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(40, 40, 20))).Success);
            Assert.True((await backend.SaveDocumentAsync(partAPath)).Success);
            await backend.CloseDocumentAsync(false);

            string partBPath = Path.Combine(tmpDir, "PartB.par");
            await backend.CreateNewPartAsync();
            Assert.True((await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(40, 40, 20))).Success);
            Assert.True((await backend.SaveDocumentAsync(partBPath)).Success);
            await backend.CloseDocumentAsync(false);

            string partCPath = Path.Combine(tmpDir, "PartC_Clear.par");
            await backend.CreateNewPartAsync();
            Assert.True((await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(20, 20, 20))).Success);
            Assert.True((await backend.SaveDocumentAsync(partCPath)).Success);
            await backend.CloseDocumentAsync(false);

            await backend.CreateNewAssemblyAsync();
            var occA = await backend.AddAssemblyOccurrenceAsync(partAPath, 0, 0, 0);
            var occB = await backend.AddAssemblyOccurrenceAsync(partBPath, 15, 0, 0);   // Overlaps PartA by 25 mm!
            var occC = await backend.AddAssemblyOccurrenceAsync(partCPath, 200, 0, 0); // Clearly separated

            var res = await backend.CheckInterferenceAsync();
            Assert.Equal(InterferenceStatus.ConfirmedInterference, res.Status);
            Assert.Equal(1, res.InterferenceCount);
            Assert.NotNull(res.Pairs);
            Assert.True(res.Pairs!.Count == 1, $"Expected 1 pair, got {res.Pairs.Count}. Summary: {res.Summary}");
            var pair = res.Pairs[0];
            var pairNames = new[] { pair.OccurrenceA, pair.OccurrenceB };
            Assert.Contains(occA.Name, pairNames);
            Assert.Contains(occB.Name, pairNames);
            Assert.DoesNotContain(occC.Name, pairNames);
            Assert.True(pair.Confirmed);
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
            LiveTestCleanup.DeleteDirectoryBestEffort(tmpDir);
        }
    }

    [Fact]
    [Trait("Category", "Live")]
    public async Task Live_Issue41_CircularPattern_FrontXZ_PerimeterCutout()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("SOLIDEDGE_LIVE_TESTS"), "1", StringComparison.Ordinal))
            return;

        await using var backend = LiveTestBackendFactory.Create();
        try
        {
            await backend.ConnectAsync(launchIfNotRunning: true, visible: true);
            await backend.CreateNewPartAsync();
            Assert.True((await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(
                16.43, 10.6, Plane: PlaneReference.FrontXZ, Direction: ExtrudeDirection.Symmetric))).Success);
            var massBefore = await backend.GetMassPropertiesAsync();

            var cut = await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(
                1.7, 10.6, CenterXMm: 8.215, CenterYMm: 0.0,
                Plane: PlaneReference.FrontXZ, Direction: ExtrudeDirection.Symmetric, IsCutout: true));
            Assert.True(cut.Success, cut.Message);
            var massAfterOne = await backend.GetMassPropertiesAsync();

            var pat = await backend.CircularPatternAsync(new CircularPatternRequest(
                [cut.FeatureName!], Count: 18, TotalAngleDeg: 360.0,
                Plane: PlaneReference.FrontXZ, AxisCenterMm: new Point2D(0, 0)));
            Assert.True(pat.Success, pat.Message);

            var massAfterPat = await backend.GetMassPropertiesAsync();
            Assert.True(massAfterPat.VolumeCubicMm < massAfterOne.VolumeCubicMm - 100.0,
                $"Expected 18x circular pattern to remove significantly more volume than 1 cutout (before={massBefore.VolumeCubicMm:F1}, 1cut={massAfterOne.VolumeCubicMm:F1}, 18x={massAfterPat.VolumeCubicMm:F1}).");
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
        }
    }

    [Fact]
    [Trait("Category", "Live")]
    public async Task Live_Issue42_ExtrudeCylinder_SymmetricCutout_ExceedsThickness()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("SOLIDEDGE_LIVE_TESTS"), "1", StringComparison.Ordinal))
            return;

        await using var backend = LiveTestBackendFactory.Create();
        try
        {
            await backend.ConnectAsync(launchIfNotRunning: true, visible: true);
            await backend.CreateNewPartAsync();
            // 13 mm wide stepped cylinder on FrontXZ: 10.6 mm core + 1.2 mm flanges on each side
            Assert.True((await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(
                16.0, 10.6, Plane: PlaneReference.FrontXZ, Direction: ExtrudeDirection.Symmetric))).Success);
            Assert.True((await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(
                20.0, 1.2, Plane: PlaneReference.FrontXZ, PlaneOffsetMm: 5.3, Direction: ExtrudeDirection.Positive))).Success);
            Assert.True((await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(
                20.0, 1.2, Plane: PlaneReference.FrontXZ, PlaneOffsetMm: -5.3, Direction: ExtrudeDirection.Negative))).Success);
            var massBefore = await backend.GetMassPropertiesAsync();

            // Symmetric Ø5 mm cutout with heightMm=15 (> 13 mm total thickness)
            var cut = await backend.ExtrudeCylinderAsync(new ExtrudeCylinderRequest(
                5.0, 15.0, Plane: PlaneReference.FrontXZ, Direction: ExtrudeDirection.Symmetric, IsCutout: true));
            Assert.True(cut.Success, cut.Message);

            var massAfter = await backend.GetMassPropertiesAsync();
            double expectedRemoved = Math.PI * 2.5 * 2.5 * 13.0; // ~255.25 mm^3
            Assert.InRange(massBefore.VolumeCubicMm - massAfter.VolumeCubicMm, expectedRemoved - 10.0, expectedRemoved + 10.0);
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
        }
    }

    [Fact]
    public async Task Issue43_SessionTools_RoutesIsolatedInstanceAndSelectDocument()
    {
        var mock = new CadMcp.Tests.ModelLibrary.RecordingCadBackend();
        var tools = new SessionTools(mock);

        string connJson = await tools.ConnectAsync(launchIfNotRunning: true, visible: false, isolatedInstance: true);
        Assert.Contains("\"Connected\": true", connJson, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Connect(launch=True,visible=False,isolated=True)", mock.CallLog);

        string selJson = await tools.SelectDocumentAsync("Part77.par");
        Assert.Contains("Part77.par", selJson);
        Assert.Contains("SelectDocument(Part77.par)", mock.CallLog);
    }

    [Fact]
    [Trait("Category", "Live")]
    public async Task Live_Issue43_SessionScopedDocumentOwnership_PreventsCrossSessionClobbering()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("SOLIDEDGE_LIVE_TESTS"), "1", StringComparison.Ordinal))
            return;

        await using var sessionA = LiveTestBackendFactory.Create();
        await using var sessionB = LiveTestBackendFactory.Create();
        try
        {
            await sessionA.ConnectAsync(launchIfNotRunning: true, visible: true);
            await sessionB.ConnectAsync(launchIfNotRunning: true, visible: true);

            // 1. Session A creates a Part document
            var partA = await sessionA.CreateNewPartAsync();
            Assert.False(string.IsNullOrWhiteSpace(partA.Name));

            // 2. Session B creates an Assembly document in the shared Solid Edge instance (steals ActiveDocument!)
            var assyB = await sessionB.CreateNewAssemblyAsync();
            Assert.False(string.IsNullOrWhiteSpace(assyB.Name));
            Assert.NotEqual(partA.Name, assyB.Name);

            // 3. Session A models on its owned Part — must automatically re-activate PartA and succeed (NOT fail on AssyB!)
            var boxA = await sessionA.ExtrudeBoxAsync(new ExtrudeBoxRequest(30, 20, 10));
            Assert.True(boxA.Success, boxA.Message);
            var bbA = await sessionA.GetBoundingBoxAsync();
            Assert.InRange(bbA.SizeXMm, 29.5, 30.5);

            // 4. Session A closes its owned Part — must NOT close Session B's Assembly!
            var closeA = await sessionA.CloseDocumentAsync(saveChanges: false, forceDiscard: true);
            Assert.True(closeA.Success, closeA.Message);
            Assert.Contains(partA.Name, closeA.Message);

            // 5. Session A now has no owned documents — calling CloseDocumentAsync again must fail instead of closing Session B's Assembly!
            await Assert.ThrowsAsync<InvalidOperationException>(() => sessionA.CloseDocumentAsync(saveChanges: false));

            // 6. Session B's Assembly must still be alive and usable, and cad_select_document works cleanly
            var occsB = await sessionB.ListAssemblyOccurrencesAsync();
            Assert.Empty(occsB);
            var selectedB = await sessionB.SelectDocumentAsync(assyB.Name);
            Assert.Equal(assyB.Name, selectedB.Name);
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(sessionB);
        }
    }

    // === Feature #44 & #45 Headless Unit Tests ===

    [Fact]
    public void Issue44_DocumentTargetingFilter_AugmentsOnlyDocumentScopedToolsAndIsIdempotent()
    {
        var baseSchema = JsonSerializer.SerializeToElement(new
        {
            type = "object",
            properties = new
            {
                widthMm = new { type = "number" }
            },
            required = new[] { "widthMm" }
        });

        var tools = new List<Tool>
        {
            new() { Name = "cad_extrude_box", InputSchema = baseSchema },
            new() { Name = "cad_get_bounding_box", InputSchema = baseSchema },
            new() { Name = "cad_save_document", InputSchema = baseSchema },
            new() { Name = "cad_close_document", InputSchema = baseSchema },
            new() { Name = "cad_capture_viewport", InputSchema = baseSchema },
            new() { Name = "cad_connect", InputSchema = baseSchema },
            new() { Name = "cad_status", InputSchema = baseSchema },
            new() { Name = "cad_list_documents", InputSchema = baseSchema },
            new() { Name = "cad_select_document", InputSchema = baseSchema },
            new() { Name = "cad_new_part", InputSchema = baseSchema },
            new() { Name = "cad_open_document", InputSchema = baseSchema },
            new() { Name = "cad_calculate_thread", InputSchema = baseSchema }
        };

        DocumentTargetingFilter.AugmentTools(tools);
        DocumentTargetingFilter.AugmentTools(tools); // Must be idempotent

        foreach (var tool in tools)
        {
            var props = tool.InputSchema.GetProperty("properties");
            bool expectedScoped = DocumentTargetingFilter.IsDocumentScopedTool(tool.Name);
            Assert.Equal(expectedScoped, props.TryGetProperty("documentName", out var docNameProp));
            Assert.Equal(expectedScoped, props.TryGetProperty("documentPath", out var docPathProp));
            if (expectedScoped)
            {
                Assert.Equal("string", docNameProp.GetProperty("type").GetString());
                Assert.Equal("string", docPathProp.GetProperty("type").GetString());
                Assert.True(props.TryGetProperty("widthMm", out _));
            }
        }
    }

    [Fact]
    public void Issue44_DocumentTargetingFilter_ExtractsAndStripsTargetArgumentsAndRejectsInvalid()
    {
        var args = new Dictionary<string, JsonElement>
        {
            ["widthMm"] = JsonSerializer.SerializeToElement(25.0),
            ["documentName"] = JsonSerializer.SerializeToElement("  Bracket.par  "),
            ["documentPath"] = JsonSerializer.SerializeToElement(@"C:\proj\Bracket.par")
        };
        var req = new CallToolRequestParams { Name = "cad_extrude_box", Arguments = args };

        var filtered = DocumentTargetingFilter.ExtractTargetArguments(req, out string? docName, out string? docPath);
        Assert.Equal("Bracket.par", docName);
        Assert.Equal(@"C:\proj\Bracket.par", docPath);
        Assert.NotNull(filtered?.Arguments);
        Assert.Single(filtered!.Arguments!);
        Assert.True(filtered.Arguments!.ContainsKey("widthMm"));
        Assert.False(filtered.Arguments!.ContainsKey("documentName"));
        Assert.False(filtered.Arguments!.ContainsKey("documentPath"));

        // Whitespace-only or non-string target must fail fast
        var blankReq = new CallToolRequestParams
        {
            Name = "cad_get_bounding_box",
            Arguments = new Dictionary<string, JsonElement>
            {
                ["documentName"] = JsonSerializer.SerializeToElement("   ")
            }
        };
        Assert.Throws<ArgumentException>(() => DocumentTargetingFilter.ExtractTargetArguments(blankReq, out _, out _));

        var badTypeReq = new CallToolRequestParams
        {
            Name = "cad_get_bounding_box",
            Arguments = new Dictionary<string, JsonElement>
            {
                ["documentPath"] = JsonSerializer.SerializeToElement(12345)
            }
        };
        Assert.Throws<ArgumentException>(() => DocumentTargetingFilter.ExtractTargetArguments(badTypeReq, out _, out _));

        // Non-document-scoped tools are untouched
        var nonScoped = new CallToolRequestParams
        {
            Name = "cad_status",
            Arguments = new Dictionary<string, JsonElement>
            {
                ["documentName"] = JsonSerializer.SerializeToElement("Ignored.par")
            }
        };
        var same = DocumentTargetingFilter.ExtractTargetArguments(nonScoped, out string? ignoredName, out string? ignoredPath);
        Assert.Null(ignoredName);
        Assert.Null(ignoredPath);
        Assert.Same(nonScoped, same);
    }

    [Fact]
    public async Task Issue44_SolidEdgeSession_TargetDocumentScope_FlowsIntoStaAndClearsAfterCall()
    {
        await using var session = new SolidEdgeSession();

        Assert.Null(await session.RunOnStaAsync(() => session.ActiveTargetDocumentOnSta));

        using (SolidEdgeSession.BeginTargetDocumentScope("Wheel.par", @"C:\cad\Wheel.par"))
        {
            var observed = await session.RunOnStaAsync(() => session.ActiveTargetDocumentOnSta);
            Assert.NotNull(observed);
            Assert.Equal("Wheel.par", observed!.DocumentName);
            Assert.Equal(@"C:\cad\Wheel.par", observed.DocumentPath);
        }

        // Scope disposed -> cleared on subsequent STA calls
        Assert.Null(await session.RunOnStaAsync(() => session.ActiveTargetDocumentOnSta));

        // Concurrent tasks with distinct scopes contending on _callGate must stay isolated
        var t1 = Task.Run(async () =>
        {
            using (SolidEdgeSession.BeginTargetDocumentScope("DocA.par", null))
            {
                return await session.RunOnStaAsync(() =>
                {
                    Thread.Sleep(10);
                    return session.ActiveTargetDocumentOnSta?.DocumentName;
                });
            }
        });
        var t2 = Task.Run(async () =>
        {
            using (SolidEdgeSession.BeginTargetDocumentScope("DocB.par", null))
            {
                return await session.RunOnStaAsync(() =>
                {
                    Thread.Sleep(10);
                    return session.ActiveTargetDocumentOnSta?.DocumentName;
                });
            }
        });
        var observedNames = await Task.WhenAll(t1, t2);
        Assert.Equal("DocA.par", observedNames[0]);
        Assert.Equal("DocB.par", observedNames[1]);
        Assert.Null(session.ActiveTargetDocumentOnSta);
    }

    [Fact]
    public async Task Issue45_InteropTools_GetBoundingBox_RoutesIncludePerOccurrenceFlag()
    {
        var mock = new CadMcp.Tests.ModelLibrary.RecordingCadBackend();
        await mock.CreateNewAssemblyAsync();
        var tools = new InteropTools(mock);

        string perOccJson = await tools.GetBoundingBoxAsync(includeHidden: false, includePerOccurrence: true);
        Assert.Contains("\"SizeXMm\": 50", perOccJson);
        Assert.Contains("GetBoundingBox(includePerOccurrence=true)", mock.CallLog);

        string bothJson = await tools.GetBoundingBoxAsync(includeHidden: true, includePerOccurrence: true);
        Assert.Contains("\"SizeXMm\": 50", bothJson);
        Assert.Contains("GetBoundingBox(includeHidden=true,includePerOccurrence=true)", mock.CallLog);
    }

    [Fact]
    public void Issue45_AggregateAssemblyBoundingBox_ComputesExtremesAndOptionalPerOccurrence()
    {
        // Simulates a vehicle assembly with a 2.5 mm Y-asymmetry (-158.5 mm vs +156.0 mm) owned by a sub-occurrence
        IReadOnlyList<SolidEdgeBackend.RawOccurrenceBox> boxes =
        [
            new("Chassis.par:1", "Chassis.par:1", -0.200, -0.100, 0.000, 0.250, 0.100, 0.080, Visible: true, IsSubassembly: false),
            new("LeftHub.par:1", "FrontAxle.asm:1 / LeftHub.par:1", -0.050, -0.1585, -0.020, 0.050, -0.120, 0.060, Visible: true, IsSubassembly: false),
            new("RightHub.par:1", "FrontAxle.asm:1 / RightHub.par:1", -0.050, 0.120, -0.015, 0.050, 0.156, 0.120, Visible: true, IsSubassembly: false)
        ];

        var summary = SolidEdgeBackend.AggregateAssemblyBoundingBox(boxes, includePerOccurrence: false);
        Assert.Equal(-200.0, summary.MinMm.X);
        Assert.Equal(-158.5, summary.MinMm.Y);
        Assert.Equal(-20.0, summary.MinMm.Z);
        Assert.Equal(250.0, summary.MaxMm.X);
        Assert.Equal(156.0, summary.MaxMm.Y);
        Assert.Equal(120.0, summary.MaxMm.Z);
        Assert.Null(summary.Occurrences);

        Assert.NotNull(summary.Extremes);
        Assert.Equal("Chassis.par:1", summary.Extremes!.XMin.OccurrencePath);
        Assert.Equal(-200.0, summary.Extremes.XMin.ValueMm);
        Assert.Equal("Chassis.par:1", summary.Extremes.XMax.OccurrencePath);
        Assert.Equal(250.0, summary.Extremes.XMax.ValueMm);
        Assert.Equal("LeftHub.par:1", summary.Extremes.YMin.OccurrenceName);
        Assert.Equal("FrontAxle.asm:1 / LeftHub.par:1", summary.Extremes.YMin.OccurrencePath);
        Assert.Equal(-158.5, summary.Extremes.YMin.ValueMm);
        Assert.Equal("FrontAxle.asm:1 / RightHub.par:1", summary.Extremes.YMax.OccurrencePath);
        Assert.Equal(156.0, summary.Extremes.YMax.ValueMm);
        Assert.Equal("FrontAxle.asm:1 / LeftHub.par:1", summary.Extremes.ZMin.OccurrencePath);
        Assert.Equal("FrontAxle.asm:1 / RightHub.par:1", summary.Extremes.ZMax.OccurrencePath);

        // When includePerOccurrence=false, JSON omits Occurrences
        string summaryJson = JsonSerializer.Serialize(summary);
        Assert.DoesNotContain("\"Occurrences\"", summaryJson);
        Assert.Contains("\"Extremes\"", summaryJson);

        var detailed = SolidEdgeBackend.AggregateAssemblyBoundingBox(boxes, includePerOccurrence: true);
        Assert.NotNull(detailed.Occurrences);
        Assert.Equal(3, detailed.Occurrences!.Count);
        Assert.Equal("FrontAxle.asm:1 / LeftHub.par:1", detailed.Occurrences[1].OccurrencePath);
        Assert.Equal(-158.5, detailed.Occurrences[1].MinMm.Y);

        // Empty input must throw
        Assert.Throws<InvalidOperationException>(() =>
            SolidEdgeBackend.AggregateAssemblyBoundingBox([], includePerOccurrence: false));
    }

    // === Feature #44 & #45 Live Solid Edge Integration Tests ===

    [Fact]
    [Trait("Category", "Live")]
    public async Task Live_Issue44_TargetDocumentScope_TargetsExactOpenDocumentAndFailsFastWhenNotOpen()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("SOLIDEDGE_LIVE_TESTS"), "1", StringComparison.Ordinal))
            return;

        await using var backend = LiveTestBackendFactory.Create();
        string tmpDir = Path.Combine(Path.GetTempPath(), $"se_issue44_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);
        try
        {
            await backend.ConnectAsync(launchIfNotRunning: true, visible: true);

            string partAPath = Path.Combine(tmpDir, "PartA_44.par");
            await backend.CreateNewPartAsync();
            Assert.True((await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(40, 20, 10))).Success);
            Assert.True((await backend.SaveDocumentAsync(partAPath)).Success);

            string partBPath = Path.Combine(tmpDir, "PartB_44.par");
            await backend.CreateNewPartAsync();
            Assert.True((await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(100, 60, 30))).Success);
            Assert.True((await backend.SaveDocumentAsync(partBPath)).Success);

            // Active document is currently PartB_44.par (100x60x30)
            var activeBb = await backend.GetBoundingBoxAsync();
            Assert.InRange(activeBb.SizeXMm, 99.5, 100.5);

            // 1. Explicit documentName targets PartA_44.par (40x20x10) inside STA COM lock
            using (SolidEdgeSession.BeginTargetDocumentScope("PartA_44.par", null))
            {
                var bbA = await backend.GetBoundingBoxAsync();
                Assert.InRange(bbA.SizeXMm, 39.5, 40.5);
                Assert.InRange(bbA.SizeYMm, 19.5, 20.5);
                Assert.InRange(bbA.SizeZMm, 9.5, 10.5);

                string shotPath = Path.Combine(tmpDir, "partA_shot.png");
                var shot = await backend.CaptureViewportAsync(shotPath, 640, 480);
                Assert.True(shot.FileSizeBytes > 0);
            }

            // 2. Immediately after targeting PartA_44.par, default session document must STILL be PartB_44.par (not hijacked!)
            var afterTargetABb = await backend.GetBoundingBoxAsync();
            Assert.InRange(afterTargetABb.SizeXMm, 99.5, 100.5);

            // 3. Explicit documentPath (including forward-slash normalization) targets PartA_44.par and PartB_44.par
            using (SolidEdgeSession.BeginTargetDocumentScope(partAPath.Replace('\\', '/'), null))
            {
                var bbAForwardSlash = await backend.GetBoundingBoxAsync();
                Assert.InRange(bbAForwardSlash.SizeXMm, 39.5, 40.5);
            }

            using (SolidEdgeSession.BeginTargetDocumentScope(null, partBPath))
            {
                var bbB = await backend.GetBoundingBoxAsync();
                Assert.InRange(bbB.SizeXMm, 99.5, 100.5);
            }

            // 4. Non-existent open document fails fast (never silently falls back to ActiveDocument)
            using (SolidEdgeSession.BeginTargetDocumentScope("NotOpen_999.par", null))
            {
                var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => backend.GetBoundingBoxAsync());
                Assert.Contains("NotOpen_999.par", ex.Message);
            }
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
            LiveTestCleanup.DeleteDirectoryBestEffort(tmpDir);
        }
    }

    [Fact]
    [Trait("Category", "Live")]
    public async Task Live_Issue45_AssemblyBoundingBox_ExtremesWithSubassemblyPathAndPerOccurrence()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("SOLIDEDGE_LIVE_TESTS"), "1", StringComparison.Ordinal))
            return;

        await using var backend = LiveTestBackendFactory.Create();
        string tmpDir = Path.Combine(Path.GetTempPath(), $"se_issue45_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);
        try
        {
            await backend.ConnectAsync(launchIfNotRunning: true, visible: true);

            // Create two 20x10x10 blocks centered in X/Y on TopXY (X: -10..+10, Y: -5..+5, Z: 0..10)
            string leftPath = Path.Combine(tmpDir, "LeftBlock_45.par");
            await backend.CreateNewPartAsync();
            Assert.True((await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(20, 10, 10))).Success);
            Assert.True((await backend.SaveDocumentAsync(leftPath)).Success);
            await backend.CloseDocumentAsync(false);

            string rightPath = Path.Combine(tmpDir, "RightBlock_45.par");
            await backend.CreateNewPartAsync();
            Assert.True((await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(20, 10, 10))).Success);
            Assert.True((await backend.SaveDocumentAsync(rightPath)).Success);
            await backend.CloseDocumentAsync(false);

            // Build SubAxle_45.asm with LeftBlock at Y=-60 and RightBlock at Y=+50
            string subAsmPath = Path.Combine(tmpDir, "SubAxle_45.asm");
            await backend.CreateNewAssemblyAsync();
            await backend.AddAssemblyOccurrenceAsync(leftPath, 0, -60, 0);
            await backend.AddAssemblyOccurrenceAsync(rightPath, 0, 50, 0);
            Assert.True((await backend.SaveDocumentAsync(subAsmPath)).Success);
            await backend.CloseDocumentAsync(false);

            // Build Master_45.asm placing SubAxle translated by Y=-10 (world LeftBlock Y=-75..-65, RightBlock Y=+35..+45)
            // plus a top-level RightBlock at (100, 0, 40) (world X=90..110, Y=-5..+5, Z=40..50)
            await backend.CreateNewAssemblyAsync();
            await backend.AddAssemblyOccurrenceAsync(subAsmPath, 0, -10, 0);
            await backend.AddAssemblyOccurrenceAsync(rightPath, 100, 0, 40);

            var summary = await backend.GetBoundingBoxAsync(includeHidden: false, includePerOccurrence: false);
            Assert.InRange(summary.MinMm.X, -10.5, -9.5);
            Assert.InRange(summary.MaxMm.X, 109.5, 110.5);
            Assert.InRange(summary.MinMm.Y, -75.5, -74.5);
            Assert.InRange(summary.MaxMm.Y, 44.5, 45.5);
            Assert.InRange(summary.MinMm.Z, -0.5, 0.5);
            Assert.InRange(summary.MaxMm.Z, 49.5, 50.5);
            Assert.Null(summary.Occurrences);

            Assert.NotNull(summary.Extremes);
            Assert.InRange(summary.Extremes!.YMin.ValueMm, -75.5, -74.5);
            Assert.Contains("SubAxle_45.asm", summary.Extremes.YMin.OccurrencePath, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("LeftBlock_45.par", summary.Extremes.YMin.OccurrencePath, StringComparison.OrdinalIgnoreCase);
            Assert.Contains(" / ", summary.Extremes.YMin.OccurrencePath);

            Assert.InRange(summary.Extremes.YMax.ValueMm, 44.5, 45.5);
            Assert.Contains("SubAxle_45.asm", summary.Extremes.YMax.OccurrencePath, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("RightBlock_45.par", summary.Extremes.YMax.OccurrencePath, StringComparison.OrdinalIgnoreCase);

            Assert.InRange(summary.Extremes.XMax.ValueMm, 109.5, 110.5);
            Assert.Contains("RightBlock_45.par", summary.Extremes.XMax.OccurrencePath, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(" / ", summary.Extremes.XMax.OccurrencePath);

            var detailed = await backend.GetBoundingBoxAsync(includeHidden: false, includePerOccurrence: true);
            Assert.NotNull(detailed.Occurrences);
            Assert.Equal(3, detailed.Occurrences!.Count);
            Assert.Contains(detailed.Occurrences, o =>
                o.OccurrencePath.Contains("LeftBlock_45.par", StringComparison.OrdinalIgnoreCase) &&
                o.MinMm.Y is >= -75.5 and <= -74.5);
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
            LiveTestCleanup.DeleteDirectoryBestEffort(tmpDir);
        }
    }

    // === Headless Unit Tests (#46, #47, #48, #49) ===

    [Fact]
    public void Issue46_ParseGuideCurvesJson_SupportsObjectAndShorthandFormats()
    {
        Assert.Null(AdvancedModelingTools.ParseGuideCurvesJson(null));
        Assert.Null(AdvancedModelingTools.ParseGuideCurvesJson("   "));
        Assert.Null(AdvancedModelingTools.ParseGuideCurvesJson("null"));

        string objJson = """
            [
              {
                "pointsMm": [{"x":0,"y":20,"z":0},{"x":0,"y":25,"z":30},{"x":0,"y":15,"z":60}],
                "curveType": "Spline"
              },
              {
                "pointsMm": [{"x":20,"y":0,"z":0},{"x":15,"y":0,"z":60}],
                "curveType": "Polyline"
              }
            ]
            """;
        var parsedObj = AdvancedModelingTools.ParseGuideCurvesJson(objJson);
        Assert.NotNull(parsedObj);
        Assert.Equal(2, parsedObj!.Count);
        Assert.Equal("Spline", parsedObj[0].CurveType);
        Assert.Equal(3, parsedObj[0].PointsMm.Count);
        Assert.Equal("Polyline", parsedObj[1].CurveType);
        Assert.Equal(2, parsedObj[1].PointsMm.Count);

        string shorthandJson = """
            [
              [{"x":0,"y":10,"z":0},{"x":0,"y":12,"z":50}]
            ]
            """;
        var parsedShort = AdvancedModelingTools.ParseGuideCurvesJson(shorthandJson);
        Assert.NotNull(parsedShort);
        Assert.Single(parsedShort!);
        Assert.Equal("Spline", parsedShort[0].CurveType);
        Assert.Equal(2, parsedShort[0].PointsMm.Count);

        Assert.Throws<ArgumentException>(() => AdvancedModelingTools.ParseGuideCurvesJson("{\"not\":\"array\"}"));
        Assert.Throws<ArgumentException>(() => AdvancedModelingTools.ParseGuideCurvesJson("[42]"));
    }

    [Fact]
    public async Task Issue46_MirrorBody_ToolRoutesToBackend()
    {
        var mock = new CadMcp.Tests.ModelLibrary.RecordingCadBackend();
        await mock.CreateNewPartAsync();
        var tools = new AdvancedModelingTools(mock);

        string res = await tools.MirrorBodyAsync(mirrorPlane: "FrontXZ", planeOffsetMm: 5.0, bodyNameOrIndex: "1", removeOriginal: true);
        Assert.Contains("\"Success\": true", res, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("MirrorBody(plane=FrontXZ,offset=5,body=1,removeOriginal=True)", mock.CallLog);
    }

    [Fact]
    public void Issue47_IsForeignCadImportExtension_RecognizesNeutralFormatsOnly()
    {
        Assert.True(SolidEdgeBackend.IsForeignCadImportExtension(@"C:\parts\gear.step"));
        Assert.True(SolidEdgeBackend.IsForeignCadImportExtension(@"C:\parts\gear.STEP"));
        Assert.True(SolidEdgeBackend.IsForeignCadImportExtension(@"C:\parts\gear.stp"));
        Assert.True(SolidEdgeBackend.IsForeignCadImportExtension(@"C:\parts\gear.iges"));
        Assert.True(SolidEdgeBackend.IsForeignCadImportExtension(@"C:\parts\gear.igs"));
        Assert.True(SolidEdgeBackend.IsForeignCadImportExtension(@"C:\parts\gear.x_t"));
        Assert.True(SolidEdgeBackend.IsForeignCadImportExtension(@"C:\parts\gear.x_b"));
        Assert.True(SolidEdgeBackend.IsForeignCadImportExtension(@"C:\parts\gear.sat"));

        Assert.False(SolidEdgeBackend.IsForeignCadImportExtension(null));
        Assert.False(SolidEdgeBackend.IsForeignCadImportExtension(""));
        Assert.False(SolidEdgeBackend.IsForeignCadImportExtension(@"C:\parts\gear.par"));
        Assert.False(SolidEdgeBackend.IsForeignCadImportExtension(@"C:\parts\gear.asm"));
        Assert.False(SolidEdgeBackend.IsForeignCadImportExtension(@"C:\parts\gear.psm"));
        Assert.False(SolidEdgeBackend.IsForeignCadImportExtension(@"C:\parts\gear.dft"));
    }

    [Fact]
    public async Task Issue48_AssemblyTools_CheckInterference_HandlesNullLiteralAndIncludeHidden()
    {
        var mock = new CadMcp.Tests.ModelLibrary.RecordingCadBackend();
        await mock.CreateNewAssemblyAsync();
        var tools = new AssemblyTools(mock);

        string res1 = await tools.CheckInterferenceAsync(set1OccurrencesJson: "null", comparisonMode: "Set1VsAllOther", includeHidden: false);
        Assert.Contains("\"Status\":", res1);
        Assert.Contains("CheckInterference(Set1VsAllOther,includeHidden=False)", mock.CallLog);

        string res2 = await tools.CheckInterferenceAsync(set1OccurrencesJson: null, comparisonMode: "Set1VsItself", includeHidden: true);
        Assert.Contains("\"Status\":", res2);
        Assert.Contains("CheckInterference(Set1VsItself,includeHidden=True)", mock.CallLog);
    }

    [Fact]
    public void Issue49_ShellBody_DirectionalSelector_SelectsExpectedFacesAndRejectsInvalid()
    {
        // Simulate a 6-face box (X: -30..30, Y: -20..20, Z: 0..10) plus a coplanar split bottom face (#7)
        var faces = new List<SolidEdgeBackend.ShellFaceCandidate>
        {
            new(1, new(-30, -20, 0), new(0, 20, 0), new(-15, 0, 0), 1200, new(0, 0, -1)),   // Bottom left half
            new(2, new(-30, -20, 10), new(30, 20, 10), new(0, 0, 10), 2400, new(0, 0, 1)),  // Top
            new(3, new(-30, -20, 0), new(-30, 20, 10), new(-30, 0, 5), 400, new(-1, 0, 0)), // Left (-X)
            new(4, new(30, -20, 0), new(30, 20, 10), new(30, 0, 5), 400, new(1, 0, 0)),     // Right (+X)
            new(5, new(-30, -20, 0), new(30, -20, 10), new(0, -20, 5), 600, new(0, -1, 0)), // Front (-Y)
            new(6, new(-30, 20, 0), new(30, 20, 10), new(0, 20, 5), 600, new(0, 1, 0)),     // Back (+Y)
            new(7, new(0, -20, 0), new(30, 20, 0), new(15, 0, 0), 1200, new(0, 0, -1)),     // Bottom right half (coplanar Z=0)
        };

        var bottom = SolidEdgeBackend.SelectOpenFaceIndices(faces, SolidEdgeBackend.ParseOpenFaceSelectors("Bottom"));
        Assert.Equal(2, bottom.Count);
        Assert.Contains(1, bottom);
        Assert.Contains(7, bottom);

        var top = SolidEdgeBackend.SelectOpenFaceIndices(faces, SolidEdgeBackend.ParseOpenFaceSelectors("MaxZ"));
        Assert.Equal([2], top);

        var ends = SolidEdgeBackend.SelectOpenFaceIndices(faces, SolidEdgeBackend.ParseOpenFaceSelectors("MinX, MaxX"));
        Assert.Equal([3, 4], ends);

        Assert.Empty(SolidEdgeBackend.ParseOpenFaceSelectors("null"));
        Assert.Throws<ArgumentException>(() => SolidEdgeBackend.ParseOpenFaceSelectors(",,,"));
        Assert.Throws<ArgumentException>(() => SolidEdgeBackend.ParseOpenFaceSelectors("Diagonal"));
    }

    [Fact]
    public void Issue49_SplitBody_ResolveExportExtension_ValidatesFormats()
    {
        Assert.Equal(".par", SolidEdgeBackend.ResolveSplitBodyExportExtension(null));
        Assert.Equal(".par", SolidEdgeBackend.ResolveSplitBodyExportExtension("Par"));
        Assert.Equal(".3mf", SolidEdgeBackend.ResolveSplitBodyExportExtension("ThreeMf"));
        Assert.Equal(".3mf", SolidEdgeBackend.ResolveSplitBodyExportExtension(".3mf"));
        Assert.Equal(".stl", SolidEdgeBackend.ResolveSplitBodyExportExtension("Stl"));
        Assert.Equal(".stp", SolidEdgeBackend.ResolveSplitBodyExportExtension("Step"));
        Assert.Equal(".x_t", SolidEdgeBackend.ResolveSplitBodyExportExtension("ParasolidText"));
        Assert.Equal(".x_b", SolidEdgeBackend.ResolveSplitBodyExportExtension("ParasolidBinary"));
        Assert.Throws<ArgumentException>(() => SolidEdgeBackend.ResolveSplitBodyExportExtension("Pdf"));
    }

    // === Live Solid Edge 2026 Tests (#46, #47, #48, #49) ===

    [Fact]
    [Trait("Category", "Live")]
    public async Task Live_Issue46_LoftWithGuideCurves_AndMirrorBody_ProducesSymmetricSolid()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("SOLIDEDGE_LIVE_TESTS"), "1", StringComparison.Ordinal))
            return;

        await using var backend = LiveTestBackendFactory.Create();
        try
        {
            await backend.ConnectAsync(launchIfNotRunning: true, visible: true);
            await backend.CreateNewPartAsync();

            // Build a 4-station half-hull polygon loft on TopXY (offset along +Z: 0, 30, 60, 90), residing in +Y (>= 0)
            var sections = new List<LoftSection>
            {
                new(0, "Polygon", PolygonPointsMm: [new(-15, 0), new(15, 0), new(15, 20), new(-15, 20)]),
                new(30, "Polygon", PolygonPointsMm: [new(-20, 0), new(20, 0), new(20, 30), new(-20, 30)]),
                new(60, "Polygon", PolygonPointsMm: [new(-18, 0), new(18, 0), new(18, 26), new(-18, 26)]),
                new(90, "Polygon", PolygonPointsMm: [new(-10, 0), new(10, 0), new(10, 15), new(-10, 15)]),
            };
            // Longitudinal 3D spline guide curve passing through the top-outer spine of all 4 sections
            var guides = new List<LoftGuideCurve>
            {
                new([new(0, 20, 0), new(0, 30, 30), new(0, 26, 60), new(0, 15, 90)], "Spline")
            };

            var loftRes = await backend.LoftProfilesAsync(new LoftRequest(PlaneReference.FromStandard(StandardPlane.TopXY), sections, false, guides));
            Assert.True(loftRes.Success, loftRes.Message);

            var halfMass = await backend.GetMassPropertiesAsync();
            Assert.True(halfMass.VolumeCubicMm > 1000, $"Expected positive half-hull volume, got {halfMass.VolumeCubicMm}");

            // Mirror the entire lofted half-body across FrontXZ (Y = 0) to create a 100% symmetric full body
            var mirrorRes = await backend.MirrorBodyAsync(PlaneReference.FromStandard(StandardPlane.FrontXZ));
            Assert.True(mirrorRes.Success, mirrorRes.Message);

            var fullMass = await backend.GetMassPropertiesAsync();
            Assert.InRange(fullMass.VolumeCubicMm, halfMass.VolumeCubicMm * 1.95, halfMass.VolumeCubicMm * 2.05);

            var bbox = await backend.GetBoundingBoxAsync();
            Assert.InRange(bbox.MinMm.Y, -31.0, -29.0);
            Assert.InRange(bbox.MaxMm.Y, 29.0, 31.0);

            // Also verify MirrorParts.AddByBodies path (explicit bodyNameOrIndex + removeOriginal=true)
            await backend.CreateNewPartAsync();
            Assert.True((await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(20, 10, 10, CenterXMm: 20))).Success);
            var mirroredOnly = await backend.MirrorBodyAsync(PlaneReference.FromStandard(StandardPlane.RightYZ), bodyNameOrIndex: "1", removeOriginal: true);
            Assert.True(mirroredOnly.Success, mirroredOnly.Message);
            var mirroredBox = await backend.GetBoundingBoxAsync();
            Assert.InRange(mirroredBox.MinMm.X, -30.5, -29.5);
            Assert.InRange(mirroredBox.MaxMm.X, -10.5, -9.5);
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
        }
    }

    [Fact]
    [Trait("Category", "Live")]
    public async Task Live_Issue47_OpenDocument_AutoTranslatesStepFile()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("SOLIDEDGE_LIVE_TESTS"), "1", StringComparison.Ordinal))
            return;

        await using var backend = LiveTestBackendFactory.Create();
        string tmpDir = Path.Combine(Path.GetTempPath(), $"se_issue47_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);
        try
        {
            await backend.ConnectAsync(launchIfNotRunning: true, visible: true);
            await backend.CreateNewPartAsync();
            Assert.True((await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(40, 25, 15))).Success);

            string stepPath = Path.Combine(tmpDir, "GearBox_47.step");
            var exp = await backend.ExportAsync(stepPath, CadExportFormat.Step);
            Assert.True(exp.FileSizeBytes > 0);
            await backend.CloseDocumentAsync(saveChanges: false, forceDiscard: true);

            // Issue #47: cad_open_document on .step must succeed cleanly instead of throwing COMException
            var opened = await backend.OpenDocumentAsync(stepPath);
            Assert.Equal("1", opened.DocumentType); // igPartDocument

            var bbox = await backend.GetBoundingBoxAsync();
            Assert.InRange(bbox.SizeXMm, 39.5, 40.5);
            Assert.InRange(bbox.SizeYMm, 24.5, 25.5);
            Assert.InRange(bbox.SizeZMm, 14.5, 15.5);
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
            LiveTestCleanup.DeleteDirectoryBestEffort(tmpDir);
        }
    }

    [Fact]
    [Trait("Category", "Live")]
    public async Task Live_Issue48_CheckInterference_NullSet1ChecksAllVisibleActiveOccurrences()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("SOLIDEDGE_LIVE_TESTS"), "1", StringComparison.Ordinal))
            return;

        await using var backend = LiveTestBackendFactory.Create();
        string tmpDir = Path.Combine(Path.GetTempPath(), $"se_issue48_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);
        try
        {
            await backend.ConnectAsync(launchIfNotRunning: true, visible: true);

            string blockPath = Path.Combine(tmpDir, "Block_48.par");
            await backend.CreateNewPartAsync();
            Assert.True((await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(20, 20, 20))).Success);
            Assert.True((await backend.SaveDocumentAsync(blockPath)).Success);
            await backend.CloseDocumentAsync(false);

            await backend.CreateNewAssemblyAsync();
            // Pair 1 (overlapping at X=0 and X=10)
            var occ1 = await backend.AddAssemblyOccurrenceAsync(blockPath, 0, 0, 0);
            var occ2 = await backend.AddAssemblyOccurrenceAsync(blockPath, 10, 0, 0);
            // Pair 2 (overlapping at X=100 and X=110)
            var occ3 = await backend.AddAssemblyOccurrenceAsync(blockPath, 100, 0, 0);
            var occ4 = await backend.AddAssemblyOccurrenceAsync(blockPath, 110, 0, 0);
            // Hidden occurrence far away at X=300
            var occ5 = await backend.AddAssemblyOccurrenceAsync(blockPath, 300, 0, 0);
            await backend.UpdateOccurrenceAsync(occ5.Name, visible: false);

            var defaultRes = await backend.CheckInterferenceAsync();
            Assert.Equal(4, defaultRes.CheckedSet1Count);
            Assert.Equal(2, defaultRes.InterferenceCount);
            Assert.Equal(InterferenceStatus.ConfirmedInterference, defaultRes.Status);
            Assert.False(string.IsNullOrWhiteSpace(defaultRes.DocumentName));

            var withHiddenRes = await backend.CheckInterferenceAsync(includeHidden: true);
            Assert.Equal(5, withHiddenRes.CheckedSet1Count);
            Assert.Equal(2, withHiddenRes.InterferenceCount);
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
            LiveTestCleanup.DeleteDirectoryBestEffort(tmpDir);
        }
    }

    [Fact]
    [Trait("Category", "Live")]
    public async Task Live_Issue49_ShellBodyDirectionalSelector_AndSplitBodyKeepBothExport()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("SOLIDEDGE_LIVE_TESTS"), "1", StringComparison.Ordinal))
            return;

        await using var backend = LiveTestBackendFactory.Create();
        string tmpDir = Path.Combine(Path.GetTempPath(), $"se_issue49_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);
        try
        {
            await backend.ConnectAsync(launchIfNotRunning: true, visible: true);
            await backend.CreateNewPartAsync();
            // 60 x 40 x 30 box (solid volume = 72,000 mm^3)
            Assert.True((await backend.ExtrudeBoxAsync(new ExtrudeBoxRequest(60, 40, 30))).Success);

            // Shell with 2 mm wall opening the Bottom (MinZ) face via directional selector
            // Expected inner cavity: 56 x 36 x 28 = 56,448 mm^3 -> shell volume = 15,552 mm^3
            var shellRes = await backend.ShellBodyAsync(2.0, openFaceIndices: null, outward: false, openFaceSelector: "Bottom");
            Assert.True(shellRes.Success, shellRes.Message);
            var shelledMass = await backend.GetMassPropertiesAsync();
            Assert.InRange(shelledMass.VolumeCubicMm, 15000, 16100);

            // Split the shelled body along RightYZ (X=0), keeping both bodies AND exporting each half to .3mf
            var splitRes = await backend.SplitBodyAsync(
                "1",
                PlaneReference.FromStandard(StandardPlane.RightYZ),
                planeOffsetMm: 0,
                exportDirectory: tmpDir,
                exportPrefix: "shell_half",
                exportFormat: "ThreeMf");
            Assert.True(splitRes.Success, splitRes.Message);

            var bodies = await backend.ListBodiesAsync();
            Assert.Equal(2, bodies.Count);

            string p1 = Path.Combine(tmpDir, "shell_half_part1.3mf");
            string p2 = Path.Combine(tmpDir, "shell_half_part2.3mf");
            Assert.True(File.Exists(p1) && new FileInfo(p1).Length > 0, $"Expected non-empty {p1}");
            Assert.True(File.Exists(p2) && new FileInfo(p2).Length > 0, $"Expected non-empty {p2}");
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
            LiveTestCleanup.DeleteDirectoryBestEffort(tmpDir);
        }
    }
}
