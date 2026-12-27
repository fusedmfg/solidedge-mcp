using System.Reflection;
using System.Text.Json;
using CadMcp.Core;
using CadMcp.Server.Tools;
using CadMcp.Tests.ModelLibrary;
using ModelContextProtocol.Server;
using Xunit;

namespace CadMcp.Tests;

[Collection("SolidEdgeLive")]
public sealed class Issue103CloseDocumentTests
{
    private static bool IsLiveEnabled =>
        string.Equals(Environment.GetEnvironmentVariable("SOLIDEDGE_LIVE_TESTS"), "1", StringComparison.Ordinal);

    // =========================================================================
    // Headless Unit Tests (always run)
    // =========================================================================

    [Theory]
    [InlineData(false, null, false, false, false, false)]
    [InlineData(false, "", false, false, false, false)]
    [InlineData(false, @"C:\temp\a.par", false, false, false, false)]
    [InlineData(false, @"C:\temp\a.par", false, true, false, false)]
    [InlineData(false, "", false, true, false, false)]
    [InlineData(false, "", true, false, false, false)]
    [InlineData(false, @"C:\temp\a.par", true, false, false, false)]
    [InlineData(true, "", false, true, true, false)]
    [InlineData(true, @"C:\temp\a.par", false, true, true, false)]
    [InlineData(true, @"C:\temp\a.par", true, false, true, true)]
    [InlineData(true, @"C:\temp\a.par", true, true, true, true)]
    [InlineData(null, "", false, true, true, false)]
    [InlineData(null, @"C:\temp\a.par", false, true, true, false)]
    [InlineData(null, @"C:\temp\a.par", true, false, true, true)]
    [InlineData(null, @"C:\temp\a.par", true, true, true, true)]
    public void CloseDocumentPolicy_AllowsExpectedCombinations(
        bool? isDirty,
        string? documentPath,
        bool saveChanges,
        bool forceDiscard,
        bool expectedWasDirty,
        bool expectedShouldSave)
    {
        var decision = CloseDocumentPolicy.Evaluate("Part1.par", isDirty, documentPath, saveChanges, forceDiscard);
        Assert.Equal(expectedWasDirty, decision.WasDirty);
        Assert.Equal(expectedShouldSave, decision.ShouldSave);
    }

    [Theory]
    [InlineData(true, "", false, false, "forceDiscard=true")]
    [InlineData(true, @"C:\temp\a.par", false, false, "forceDiscard=true")]
    [InlineData(null, "", false, false, "forceDiscard=true")]
    [InlineData(null, @"C:\temp\a.par", false, false, "forceDiscard=true")]
    [InlineData(true, "", true, false, "cad_save_document")]
    [InlineData(true, "   ", true, true, "cad_save_document")]
    [InlineData(null, "", true, false, "cad_save_document")]
    [InlineData(null, null, true, true, "cad_save_document")]
    public void CloseDocumentPolicy_RefusesUnsafeCombinationsWithActionableError(
        bool? isDirty,
        string? documentPath,
        bool saveChanges,
        bool forceDiscard,
        string expectedHint)
    {
        var ex = Assert.Throws<InvalidOperationException>(() =>
            CloseDocumentPolicy.Evaluate("Bracket.par", isDirty, documentPath, saveChanges, forceDiscard));

        Assert.Contains("Bracket.par", ex.Message, StringComparison.Ordinal);
        Assert.Contains(expectedHint, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void CloseDocumentPolicy_BlankDocumentName_NormalizesToUntitled()
    {
        var ex = Assert.Throws<InvalidOperationException>(() =>
            CloseDocumentPolicy.Evaluate("   ", isDirty: true, documentPath: "", saveChanges: false, forceDiscard: false));

        Assert.Contains("Untitled", ex.Message, StringComparison.Ordinal);
        Assert.Contains("forceDiscard=true", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void SessionTools_CloseDocument_ExposesExpectedMcpContract()
    {
        var method = typeof(SessionTools).GetMethod(nameof(SessionTools.CloseDocumentAsync));
        Assert.NotNull(method);

        var toolAttr = method!.GetCustomAttribute<McpServerToolAttribute>();
        Assert.NotNull(toolAttr);
        Assert.Equal("cad_close_document", toolAttr!.Name);

        var parameters = method.GetParameters();
        var saveParam = Assert.Single(parameters, p => p.Name == "saveChanges");
        Assert.Equal(typeof(bool), saveParam.ParameterType);
        Assert.True(saveParam.HasDefaultValue);
        Assert.Equal(false, saveParam.DefaultValue);

        var forceParam = Assert.Single(parameters, p => p.Name == "forceDiscard");
        Assert.Equal(typeof(bool), forceParam.ParameterType);
        Assert.True(forceParam.HasDefaultValue);
        Assert.Equal(false, forceParam.DefaultValue);
    }

    [Fact]
    public async Task SessionTools_CloseDocument_SerializesStructuredFlagsAndEnforcesDirtyGuard()
    {
        await using var backend = new RecordingCadBackend();
        var tools = new SessionTools(backend);

        // 1. Clean unsaved doc closes cleanly with saveChanges=false
        await backend.CreateNewPartAsync();
        using (var cleanDoc = JsonDocument.Parse(await tools.CloseDocumentAsync()))
        {
            Assert.True(cleanDoc.RootElement.GetProperty("Success").GetBoolean());
            Assert.False(cleanDoc.RootElement.GetProperty("WasDirty").GetBoolean());
            Assert.False(cleanDoc.RootElement.GetProperty("Saved").GetBoolean());
            Assert.False(string.IsNullOrWhiteSpace(cleanDoc.RootElement.GetProperty("Message").GetString()));
        }
        Assert.Empty(await backend.ListOpenDocumentsAsync());

        // 2. Dirty unsaved doc refuses close without forceDiscard and stays open
        await backend.CreateNewPartAsync();
        await backend.ExtrudeBoxAsync(new(20, 20, 10));
        var refuseEx = await Assert.ThrowsAsync<InvalidOperationException>(() => tools.CloseDocumentAsync(saveChanges: false));
        Assert.Contains("forceDiscard=true", refuseEx.Message, StringComparison.Ordinal);
        Assert.Single(await backend.ListOpenDocumentsAsync());

        // 2b. Dirty unsaved doc refuses saveChanges=true (no file path) and stays open
        var refuseSaveEx = await Assert.ThrowsAsync<InvalidOperationException>(() => tools.CloseDocumentAsync(saveChanges: true));
        Assert.Contains("cad_save_document", refuseSaveEx.Message, StringComparison.Ordinal);
        Assert.Single(await backend.ListOpenDocumentsAsync());

        // 3. forceDiscard=true closes dirty unsaved doc with WasDirty=true, Saved=false
        using (var discardDoc = JsonDocument.Parse(await tools.CloseDocumentAsync(saveChanges: false, forceDiscard: true)))
        {
            Assert.True(discardDoc.RootElement.GetProperty("Success").GetBoolean());
            Assert.True(discardDoc.RootElement.GetProperty("WasDirty").GetBoolean());
            Assert.False(discardDoc.RootElement.GetProperty("Saved").GetBoolean());
        }
        Assert.Empty(await backend.ListOpenDocumentsAsync());

        // 4. Saved clean doc closes with WasDirty=false, Saved=false
        await backend.CreateNewPartAsync();
        await backend.ExtrudeBoxAsync(new(10, 10, 10));
        await backend.SaveDocumentAsync(@"C:\temp\issue103.par");
        using (var savedCleanDoc = JsonDocument.Parse(await tools.CloseDocumentAsync(saveChanges: false)))
        {
            Assert.True(savedCleanDoc.RootElement.GetProperty("Success").GetBoolean());
            Assert.False(savedCleanDoc.RootElement.GetProperty("WasDirty").GetBoolean());
            Assert.False(savedCleanDoc.RootElement.GetProperty("Saved").GetBoolean());
        }
        Assert.Empty(await backend.ListOpenDocumentsAsync());

        // 5. Reopened + edited saved doc closes with saveChanges=true -> WasDirty=true, Saved=true
        await backend.OpenDocumentAsync(@"C:\temp\issue103.par");
        await backend.AddVariableAsync("Issue103Var", "42 mm");
        await Assert.ThrowsAsync<InvalidOperationException>(() => tools.CloseDocumentAsync(saveChanges: false));
        using (var savedDirtyDoc = JsonDocument.Parse(await tools.CloseDocumentAsync(saveChanges: true)))
        {
            Assert.True(savedDirtyDoc.RootElement.GetProperty("Success").GetBoolean());
            Assert.True(savedDirtyDoc.RootElement.GetProperty("WasDirty").GetBoolean());
            Assert.True(savedDirtyDoc.RootElement.GetProperty("Saved").GetBoolean());
        }
        Assert.Empty(await backend.ListOpenDocumentsAsync());
    }

    // =========================================================================
    // Live Solid Edge Tests (isolated instance only — never touches user Edge)
    // =========================================================================

    [Fact]
    public async Task Live_CloseDocument_GuardsDirtyAndSavesAcrossDocTypes()
    {
        if (!IsLiveEnabled)
            return;

        string tmpDir = Path.Combine(Path.GetTempPath(), $"se_issue103_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);
        string partPath = Path.Combine(tmpDir, "Issue103Part.par");

        await using var backend = LiveTestBackendFactory.Create();
        try
        {
            await backend.ConnectAsync(launchIfNotRunning: true, visible: false, isolatedInstance: true);

            // 1. Fresh clean Part closes with saveChanges=false
            await backend.CreateNewPartAsync();
            var freshClose = await backend.CloseDocumentAsync(saveChanges: false);
            Assert.True(freshClose.Success, freshClose.Message);
            Assert.False(freshClose.WasDirty);
            Assert.False(freshClose.Saved);
            Assert.Empty(await backend.ListOpenDocumentsAsync());

            // 2. Dirty unsaved Part refuses saveChanges=false and remains open & tracked
            await backend.CreateNewPartAsync();
            Assert.True((await backend.ExtrudeBoxAsync(new(30, 20, 10))).Success);
            var unsavedCloseEx = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                backend.CloseDocumentAsync(saveChanges: false));
            Assert.Contains("forceDiscard=true", unsavedCloseEx.Message, StringComparison.Ordinal);
            Assert.Single(await backend.ListOpenDocumentsAsync());
            var bboxStillAlive = await backend.GetBoundingBoxAsync();
            Assert.InRange(bboxStillAlive.SizeXMm, 29.5, 30.5);

            // 3. Same dirty unsaved Part refuses saveChanges=true (no file path) and remains open & tracked
            var unsavedSaveEx = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                backend.CloseDocumentAsync(saveChanges: true));
            Assert.Contains("cad_save_document", unsavedSaveEx.Message, StringComparison.Ordinal);
            Assert.Single(await backend.ListOpenDocumentsAsync());

            // 4. forceDiscard=true closes the dirty unsaved Part cleanly
            var forceClose = await backend.CloseDocumentAsync(saveChanges: false, forceDiscard: true);
            Assert.True(forceClose.Success, forceClose.Message);
            Assert.True(forceClose.WasDirty);
            Assert.False(forceClose.Saved);
            Assert.Empty(await backend.ListOpenDocumentsAsync());

            // 5. Saved clean Part closes with saveChanges=false
            await backend.CreateNewPartAsync();
            Assert.True((await backend.ExtrudeBoxAsync(new(25, 15, 10))).Success);
            Assert.True((await backend.SaveDocumentAsync(partPath)).Success);
            var savedCleanClose = await backend.CloseDocumentAsync(saveChanges: false);
            Assert.True(savedCleanClose.Success, savedCleanClose.Message);
            Assert.False(savedCleanClose.WasDirty);
            Assert.False(savedCleanClose.Saved);
            Assert.Empty(await backend.ListOpenDocumentsAsync());

            // 6. Reopened saved Part + edit refuses discard, then saves on close with saveChanges=true
            await backend.OpenDocumentAsync(partPath);
            Assert.True((await backend.AddVariableAsync("Issue103Var", "42 mm")).Success);
            var dirtyReopenedEx = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                backend.CloseDocumentAsync(saveChanges: false));
            Assert.Contains("forceDiscard=true", dirtyReopenedEx.Message, StringComparison.Ordinal);
            Assert.Single(await backend.ListOpenDocumentsAsync());

            var saveAndClose = await backend.CloseDocumentAsync(saveChanges: true);
            Assert.True(saveAndClose.Success, saveAndClose.Message);
            Assert.True(saveAndClose.WasDirty);
            Assert.True(saveAndClose.Saved);
            Assert.Empty(await backend.ListOpenDocumentsAsync());

            await backend.OpenDocumentAsync(partPath);
            var vars = await backend.ListVariablesAsync();
            var persisted = Assert.Single(vars, v => string.Equals(v.DisplayName, "Issue103Var", StringComparison.OrdinalIgnoreCase)
                || string.Equals(v.Name, "Issue103Var", StringComparison.OrdinalIgnoreCase));
            Assert.InRange(persisted.ValueMillimetersOrRaw, 41.9, 42.1);
            var reopenCleanClose = await backend.CloseDocumentAsync(saveChanges: false);
            Assert.True(reopenCleanClose.Success, reopenCleanClose.Message);
            Assert.False(reopenCleanClose.WasDirty);
            Assert.False(reopenCleanClose.Saved);
            Assert.Empty(await backend.ListOpenDocumentsAsync());

            // 7a. Assembly (clean -> closes cleanly)
            await backend.CreateNewAssemblyAsync();
            var asmClose = await backend.CloseDocumentAsync(saveChanges: false);
            Assert.True(asmClose.Success, asmClose.Message);
            Assert.False(asmClose.WasDirty);
            Assert.False(asmClose.Saved);
            Assert.Empty(await backend.ListOpenDocumentsAsync());

            // 7b. Draft (clean -> closes cleanly)
            await backend.CreateNewDraftAsync();
            var dftClose = await backend.CloseDocumentAsync(saveChanges: false);
            Assert.True(dftClose.Success, dftClose.Message);
            Assert.False(dftClose.WasDirty);
            Assert.False(dftClose.Saved);
            Assert.Empty(await backend.ListOpenDocumentsAsync());

            // 7c. SheetMetal (dirty after SetGlobalParameter -> refuses without forceDiscard, closes with forceDiscard=true)
            await backend.CreateNewSheetMetalAsync();
            var smRefuseEx = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                backend.CloseDocumentAsync(saveChanges: false));
            Assert.Contains("forceDiscard=true", smRefuseEx.Message, StringComparison.Ordinal);
            Assert.Single(await backend.ListOpenDocumentsAsync());
            var smClose = await backend.CloseDocumentAsync(saveChanges: false, forceDiscard: true);
            Assert.True(smClose.Success, smClose.Message);
            Assert.True(smClose.WasDirty);
            Assert.False(smClose.Saved);
            Assert.Empty(await backend.ListOpenDocumentsAsync());
        }
        finally
        {
            await LiveTestCleanup.CloseAllDocumentsBestEffortAsync(backend);
            LiveTestCleanup.DeleteDirectoryBestEffort(tmpDir);
        }
    }
}
