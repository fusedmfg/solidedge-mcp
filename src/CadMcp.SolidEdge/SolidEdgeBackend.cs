using System.Diagnostics;
using CadMcp.Core;
using CadMcp.Core.Abstractions;
using CadMcp.Core.Models;
using CadMcp.SolidEdge.Diagnostics;
using CadMcp.SolidEdge.Interop;
using CadMcp.SolidEdge.Resolution;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace CadMcp.SolidEdge;

/// <summary>
/// Solid Edge 2026 COM backend implementing ICadBackend.
/// Modularized by domain across partial files (PartModeling, Engineering, Variables, Interop, Assembly, SheetMetal, Draft),
/// delegating shared concerns to ComInterop, SketchProfileBuilder, ReferenceResolver, and TopologyQueryService.
/// </summary>
public sealed partial class SolidEdgeBackend : ICadBackend
{
    private readonly SolidEdgeSession _session;
    private readonly ILogger<SolidEdgeBackend> _logger;
    private readonly HashSet<string> _pendingNewBodyDocs = new(StringComparer.OrdinalIgnoreCase);
    private object? _currentDocument;
    private readonly List<object> _ownedDocuments = [];
    private bool _hasOwnedDocumentHistory;

    public SolidEdgeBackend(SolidEdgeSession? session = null, ILogger<SolidEdgeBackend>? logger = null)
    {
        _session = session ?? new SolidEdgeSession();
        _logger = logger ?? NullLogger<SolidEdgeBackend>.Instance;
        if (logger is not null)
            ReferenceResolver.DiagnosticsLogger = logger;
    }

    public IReadOnlyList<DiagnosticEntry> GetRecentDiagnostics(int maxEntries = 50) =>
        _session.Diagnostics.Snapshot(maxEntries);

    public Task<CadSessionStatus> ConnectAsync(bool launchIfNotRunning = true, bool visible = true, CancellationToken ct = default) =>
        ConnectAsync(launchIfNotRunning, visible, isolatedInstance: false, ct);

    public Task<CadSessionStatus> ConnectAsync(bool launchIfNotRunning, bool visible, bool isolatedInstance, CancellationToken ct = default) =>
        _session.RunOnStaAsync<CadSessionStatus>(() =>
        {
            object? prevApp = _session.TryGetCachedApplicationOnSta();
            bool wasRunning = prevApp is not null;
            dynamic app = _session.ConnectOnSta(launchIfNotRunning, visible, isolatedInstance);
            if (!ReferenceEquals(prevApp, (object)app))
            {
                _currentDocument = null;
                _ownedDocuments.Clear();
                _hasOwnedDocumentHistory = false;
                _pendingNewBodyDocs.Clear();
            }
            var status = BuildStatus(app, _session.LaunchedBySession, _currentDocument, _logger);
            SolidEdgeLog.Connected(_logger, status.BackendVersion, wasRunning, status.OpenDocumentCount);
            return status;
        }, ct);

    public Task<CadSessionStatus> GetStatusAsync(CancellationToken ct = default) =>
        _session.RunOnStaAsync<CadSessionStatus>(() =>
        {
            dynamic? app = _session.TryGetCachedApplicationOnSta();
            if (app is null)
            {
                return new CadSessionStatus(
                    Connected: false,
                    BackendName: "Solid Edge 2026",
                    BackendVersion: "Not connected",
                    KernelName: "Siemens Parasolid",
                    KernelVersion: DetectInstalledParasolidVersion(),
                    ActiveDocumentName: null,
                    ActiveDocumentPath: null,
                    OpenDocumentCount: 0);
            }
            return BuildStatus(app, _session.LaunchedBySession, _currentDocument, _logger);
        }, ct);

    public Task<DocumentInfo> CreateNewPartAsync(string? templatePath = null, CancellationToken ct = default) =>
        _session.RunOnStaAsync<DocumentInfo>(() =>
        {
            dynamic app = _session.GetApplicationOnSta();
            dynamic doc = string.IsNullOrWhiteSpace(templatePath)
                ? app.Documents.Add(SeConstants.ProgIdPartDocument)
                : app.Documents.Add(SeConstants.ProgIdPartDocument, templatePath);

            ReferenceResolver.EnsureOrderedMode(doc);
            ClearPendingNewBody(doc);
            TrackOwnedDocument(doc);
            return DescribeDocument(doc);
        }, ct);

    internal static bool IsForeignCadImportExtension(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            return false;
        string ext = Path.GetExtension(filePath);
        return string.Equals(ext, ".step", StringComparison.OrdinalIgnoreCase)
            || string.Equals(ext, ".stp", StringComparison.OrdinalIgnoreCase)
            || string.Equals(ext, ".iges", StringComparison.OrdinalIgnoreCase)
            || string.Equals(ext, ".igs", StringComparison.OrdinalIgnoreCase)
            || string.Equals(ext, ".x_t", StringComparison.OrdinalIgnoreCase)
            || string.Equals(ext, ".x_b", StringComparison.OrdinalIgnoreCase)
            || string.Equals(ext, ".sat", StringComparison.OrdinalIgnoreCase);
    }

    public Task<DocumentInfo> OpenDocumentAsync(string filePath, CancellationToken ct = default) =>
        _session.RunOnStaAsync<DocumentInfo>(() =>
        {
            if (string.IsNullOrWhiteSpace(filePath))
                throw new ArgumentException("File path cannot be empty.", nameof(filePath));
            string full = Path.GetFullPath(filePath);
            if (!File.Exists(full))
                throw new FileNotFoundException($"CAD file not found: {full}", full);

            dynamic app = _session.GetApplicationOnSta();
            dynamic doc;
            if (IsForeignCadImportExtension(full))
            {
                // Solid Edge's Documents.Open() throws COMException on neutral formats (.step/.stp/.igs/.x_t)
                // when DisplayAlerts=false suppresses the template picker dialog (#47).
                // Auto-translate into a new Part document via Models.AddBodyFeature, with rollback on failure.
                doc = app.Documents.Add(SeConstants.ProgIdPartDocument);
                try
                {
                    ReferenceResolver.EnsureOrderedMode(doc);
                    dynamic model = doc.Models.AddBodyFeature(full);
                    ReferenceResolver.ValidateBaseModel(model, "ImportedBody");
                    ReferenceResolver.FitActiveView(doc);
                }
                catch
                {
                    try { doc.Close(false); }
                    catch (Exception closeEx) { _logger.LogDebug(closeEx, "Could not close temporary part after failed foreign CAD open for '{Path}'.", full); }
                    throw;
                }
            }
            else
            {
                doc = app.Documents.Open(full);
            }

            ClearPendingNewBody(doc);
            TrackOwnedDocument(doc);
            return DescribeDocument(doc);
        }, ct);

    public Task<DocumentInfo> SelectDocumentAsync(string documentNameOrPath, CancellationToken ct = default) =>
        _session.RunOnStaAsync<DocumentInfo>(() =>
        {
            if (string.IsNullOrWhiteSpace(documentNameOrPath))
                throw new ArgumentException("Document name or path cannot be empty.", nameof(documentNameOrPath));

            string target = documentNameOrPath.Trim();
            dynamic app = _session.GetApplicationOnSta();
            dynamic matched = FindOpenDocumentOnSta(app, documentName: target, documentPath: null);

            try { matched.Activate(); }
            catch (Exception ex) { _logger.LogDebug(ex, "Could not Activate selected document '{Target}'.", target); }
            TrackOwnedDocument(matched);
            return DescribeDocument(matched);
        }, ct);

    public Task<OperationResult> SaveDocumentAsync(string? filePath = null, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActiveDoc();
            if (!string.IsNullOrWhiteSpace(filePath))
            {
                bool wasPending = IsPendingNewBody(doc);
                string oldKey = GetDocumentIdentityKey(doc);
                string full = Path.GetFullPath(filePath);
                Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                string currentFull = "";
                try { currentFull = ComInterop.SanitizeBstr((object?)doc.FullName); }
                catch (Exception ex) { _logger.LogDebug(ex, "Could not read doc.FullName before SaveAs."); }
                if (File.Exists(full) && !string.Equals(currentFull, full, StringComparison.OrdinalIgnoreCase))
                    File.Delete(full);
                doc.SaveAs(full);
                long savedBytes = ReferenceResolver.EnsureNonEmptyFile(full, "SaveDocument");
                if (wasPending)
                {
                    _pendingNewBodyDocs.Remove(oldKey);
                    MarkPendingNewBody(doc);
                }
                return new OperationResult(true, $"Saved document to '{full}' ({savedBytes} bytes).");
            }
            doc.Save();
            return new OperationResult(true, $"Saved active document '{ComInterop.TryGetName(doc, "Untitled")}'.");
        }, ct);

    public Task<CloseDocumentResult> CloseDocumentAsync(bool saveChanges = false, CancellationToken ct = default) =>
        CloseDocumentAsync(saveChanges, forceDiscard: false, ct);

    public Task<CloseDocumentResult> CloseDocumentAsync(bool saveChanges, bool forceDiscard, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActiveDoc();
            string name = ComInterop.TryGetName(doc, "Untitled");
            string docKey = GetDocumentIdentityKey((object)doc);
            bool? isDirty = TryReadDocumentDirty(doc, name);
            string docPath = "";
            try { docPath = ComInterop.SanitizeBstr((object?)doc.Path); }
            catch (Exception ex) { _logger.LogWarning(ex, "Could not read doc.Path before close for '{Name}'.", name); }

            var decision = CloseDocumentPolicy.Evaluate(name, isDirty, docPath, saveChanges, forceDiscard);
            doc.Close(decision.ShouldSave);

            // Untrack strictly after doc.Close succeeds so a failed close never drops tracking of a live document.
            _pendingNewBodyDocs.Remove(docKey);
            UntrackOwnedDocument((object)doc, docKey);
            ActivateCurrentOwnedDocumentBestEffort();
            string unknownSuffix = isDirty is null ? ", dirtyStateUnknown=true" : "";
            return new CloseDocumentResult(
                Success: true,
                Message: $"Closed document '{name}' (saveChanges={saveChanges}, forceDiscard={forceDiscard}, wasDirty={decision.WasDirty}, saved={decision.ShouldSave}{unknownSuffix}).",
                WasDirty: decision.WasDirty,
                Saved: decision.ShouldSave);
        }, ct);

    private bool? TryReadDocumentDirty(dynamic doc, string name)
    {
        try
        {
            object? raw = doc.Dirty;
            return raw is null ? null : Convert.ToBoolean(raw);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not read Document.Dirty for '{Name}'; treating unsaved state as unknown.", name);
            return null;
        }
    }

    public Task<IReadOnlyList<DocumentInfo>> ListOpenDocumentsAsync(CancellationToken ct = default) =>
        _session.RunOnStaAsync<IReadOnlyList<DocumentInfo>>(() =>
        {
            dynamic app = _session.GetApplicationOnSta();
            int count = (int)app.Documents.Count;
            var list = new List<DocumentInfo>(count);
            for (int i = 1; i <= count; i++)
                list.Add(DescribeDocument(app.Documents.Item(i)));
            return list;
        }, ct);

    public ValueTask DisposeAsync() => _session.DisposeAsync();

    // --- Shared internal helpers ---

    private void TrackOwnedDocument(dynamic doc)
    {
        object obj = (object)doc;
        string key = GetDocumentIdentityKey(obj);
        _currentDocument = obj;
        _hasOwnedDocumentHistory = true;
        _ownedDocuments.RemoveAll(d => ReferenceEquals(d, obj) || !IsDocumentAlive(d) ||
            string.Equals(GetDocumentIdentityKey(d), key, StringComparison.OrdinalIgnoreCase));
        _ownedDocuments.Add(obj);
    }

    private void UntrackOwnedDocument(object doc, string? precomputedKey = null)
    {
        string key = precomputedKey ?? GetDocumentIdentityKey(doc);
        bool matchByKey = !string.Equals(key, "<active>", StringComparison.OrdinalIgnoreCase);
        _ownedDocuments.RemoveAll(d => ReferenceEquals(d, doc) || !IsDocumentAlive(d) ||
            (matchByKey && string.Equals(GetDocumentIdentityKey(d), key, StringComparison.OrdinalIgnoreCase)));
        if (ReferenceEquals(_currentDocument, doc) ||
            (_currentDocument is not null && !IsDocumentAlive(_currentDocument)) ||
            (matchByKey && _currentDocument is not null && string.Equals(GetDocumentIdentityKey(_currentDocument), key, StringComparison.OrdinalIgnoreCase)))
        {
            _currentDocument = _ownedDocuments.Count > 0 ? _ownedDocuments[^1] : null;
        }
    }

    private void ActivateCurrentOwnedDocumentBestEffort()
    {
        if (_currentDocument is not null && IsDocumentAlive(_currentDocument))
        {
            try { ((dynamic)_currentDocument).Activate(); }
            catch (Exception ex) { _logger.LogDebug(ex, "Could not re-activate previous owned document."); }
        }
    }

    private static bool IsDocumentAlive(object? doc)
    {
        if (doc is null) return false;
        try
        {
            _ = Convert.ToInt32(((dynamic)doc).Type);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Resolves the target open document inside the STA COM lock:
    /// 1. If an explicit per-call <c>documentName</c> or <c>documentPath</c> scope is active (#44),
    ///    activates that exact open document and fails fast if it is not open (never falls back to ActiveDocument).
    /// 2. Otherwise resolves this session's owned active document (#43), re-activating it if another
    ///    concurrent session stole focus in a shared Solid Edge instance.
    /// 3. Falls back to Application.ActiveDocument only when this session has no live owned document history.
    /// </summary>
    private dynamic GetActiveDoc()
    {
        dynamic app = _session.GetApplicationOnSta();

        TargetDocumentRequest? explicitTarget = _session.ActiveTargetDocumentOnSta;
        if (explicitTarget is not null &&
            (!string.IsNullOrWhiteSpace(explicitTarget.DocumentName) || !string.IsNullOrWhiteSpace(explicitTarget.DocumentPath)))
        {
            dynamic targetedDoc = FindOpenDocumentOnSta(app, explicitTarget.DocumentName, explicitTarget.DocumentPath);
            EnsureDocumentIsActive(app, (object)targetedDoc, strict: true);
            return targetedDoc;
        }

        if (_currentDocument is not null && IsDocumentAlive(_currentDocument))
        {
            EnsureDocumentIsActive(app, _currentDocument);
            return _currentDocument;
        }

        _ownedDocuments.RemoveAll(d => !IsDocumentAlive(d));
        if (_ownedDocuments.Count > 0)
        {
            _currentDocument = _ownedDocuments[^1];
            EnsureDocumentIsActive(app, _currentDocument);
            return _currentDocument;
        }

        _currentDocument = null;
        if (_hasOwnedDocumentHistory)
        {
            throw new InvalidOperationException(
                "This MCP session has no open owned document. Create a new document (cad_new_part/cad_new_assembly), open one (cad_open_document), or explicitly bind an open document via cad_select_document.");
        }
        return ReferenceResolver.GetActiveDocument(app);
    }

    private dynamic FindOpenDocumentOnSta(dynamic app, string? documentName, string? documentPath)
    {
        string? nameFilter = string.IsNullOrWhiteSpace(documentName) ? null : documentName.Trim();
        string? normalizedNamePathFilter = null;
        if (nameFilter is not null && (nameFilter.Contains('/') || nameFilter.Contains('\\')))
        {
            try { normalizedNamePathFilter = Path.GetFullPath(nameFilter); }
            catch (Exception) { normalizedNamePathFilter = nameFilter; }
        }
        string? pathFilter = string.IsNullOrWhiteSpace(documentPath) ? null : documentPath.Trim();
        string? normalizedPathFilter = null;
        if (pathFilter is not null)
        {
            try { normalizedPathFilter = Path.GetFullPath(pathFilter); }
            catch (Exception) { normalizedPathFilter = pathFilter; }
        }

        int count = (int)app.Documents.Count;
        var matches = new List<(dynamic Doc, string Label)>();

        for (int i = 1; i <= count; i++)
        {
            dynamic d = app.Documents.Item(i);
            string name = ComInterop.TryGetName(d, "");
            string full = "";
            try { full = ComInterop.SanitizeBstr((object?)d.FullName); }
            catch (Exception ex) { _logger.LogDebug(ex, "Could not read Documents[{Index}].FullName.", i); }

            string normalizedFull = full;
            if (!string.IsNullOrWhiteSpace(full))
            {
                try { normalizedFull = Path.GetFullPath(full); }
                catch (Exception) { normalizedFull = full; }
            }

            bool pathMatches = pathFilter is null ||
                string.Equals(full, pathFilter, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(normalizedFull, normalizedPathFilter, StringComparison.OrdinalIgnoreCase);

            bool nameMatches = nameFilter is null ||
                string.Equals(full, nameFilter, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(normalizedFull, nameFilter, StringComparison.OrdinalIgnoreCase) ||
                (normalizedNamePathFilter is not null && string.Equals(normalizedFull, normalizedNamePathFilter, StringComparison.OrdinalIgnoreCase)) ||
                string.Equals(name, nameFilter, StringComparison.OrdinalIgnoreCase) ||
                (!string.IsNullOrEmpty(full) && string.Equals(Path.GetFileName(full), nameFilter, StringComparison.OrdinalIgnoreCase)) ||
                (!string.IsNullOrEmpty(name) && string.Equals(Path.GetFileNameWithoutExtension(name), nameFilter, StringComparison.OrdinalIgnoreCase));

            if (pathMatches && nameMatches)
            {
                string label = !string.IsNullOrWhiteSpace(full) ? full : name;
                matches.Add((d, label));
            }
        }

        if (matches.Count == 0)
        {
            string requested = pathFilter is not null && nameFilter is not null
                ? $"documentName='{nameFilter}' and documentPath='{pathFilter}'"
                : pathFilter is not null
                    ? $"documentPath='{pathFilter}'"
                    : $"documentName='{nameFilter}'";
            throw new InvalidOperationException($"No open Solid Edge document matching {requested} was found ({count} open document(s)).");
        }

        if (matches.Count > 1)
        {
            string candidates = string.Join(", ", matches.Select(m => $"'{m.Label}'"));
            throw new InvalidOperationException(
                $"Multiple open Solid Edge documents match '{nameFilter ?? pathFilter}': [{candidates}]. Pass documentPath to disambiguate.");
        }

        return matches[0].Doc;
    }

    private void EnsureDocumentIsActive(dynamic app, object targetDoc, bool strict = false)
    {
        string targetKey = GetDocumentIdentityKey(targetDoc);
        try
        {
            object? active = (int)app.Documents.Count > 0 ? (object?)app.ActiveDocument : null;
            bool alreadyActive = ReferenceEquals(active, targetDoc) ||
                (active is not null && string.Equals(GetDocumentIdentityKey(active), targetKey, StringComparison.OrdinalIgnoreCase));

            if (!alreadyActive)
            {
                ((dynamic)targetDoc).Activate();

                if (strict)
                {
                    object? after = (int)app.Documents.Count > 0 ? (object?)app.ActiveDocument : null;
                    bool activated = ReferenceEquals(after, targetDoc) ||
                        (after is not null && string.Equals(GetDocumentIdentityKey(after), targetKey, StringComparison.OrdinalIgnoreCase));
                    if (!activated)
                    {
                        string actualKey = after is not null ? GetDocumentIdentityKey(after) : "<none>";
                        throw new InvalidOperationException(
                            $"Failed to activate target document '{targetKey}'; Solid Edge ActiveDocument remained '{actualKey}' (the document may be opened invisibly in memory without a window).");
                    }
                }
            }
        }
        catch (Exception ex)
        {
            if (strict)
            {
                if (ex is InvalidOperationException)
                    throw;
                throw new InvalidOperationException(
                    $"Failed to activate target document '{targetKey}' inside the STA COM lock: {ex.Message}", ex);
            }
            _logger.LogDebug(ex, "Best-effort re-activation of session-owned document failed.");
        }
    }

    private string GetDocumentIdentityKey(dynamic doc)
    {
        try
        {
            string full = ComInterop.SanitizeBstr((object?)doc.FullName);
            if (!string.IsNullOrEmpty(full))
                return full;
        }
        catch (Exception ex) { _logger.LogDebug(ex, "Could not read doc.FullName for document identity key."); }

        string name = ComInterop.TryGetName(doc, "");
        return string.IsNullOrEmpty(name) ? "<active>" : name;
    }

    private bool IsPendingNewBody(dynamic doc) => _pendingNewBodyDocs.Contains(GetDocumentIdentityKey(doc));

    private void MarkPendingNewBody(dynamic doc) => _pendingNewBodyDocs.Add(GetDocumentIdentityKey(doc));

    private void ClearPendingNewBody(dynamic doc) => _pendingNewBodyDocs.Remove(GetDocumentIdentityKey(doc));

    private void EnsureNoPendingNewBody(dynamic doc, string operation)
    {
        if (IsPendingNewBody(doc))
            throw new InvalidOperationException($"Cannot run {operation} while a newly added body is pending its first base feature. Create a base feature (extrude/revolve/loft/sweep/thicken) or call cad_activate_body first.");
    }

    private string ExtrudeProfileInternal(
        dynamic doc,
        dynamic profile,
        double depthMm,
        ExtrudeDirection direction,
        bool isCutout,
        int? profileSideOverride = null)
    {
        int planeSide = direction switch
        {
            ExtrudeDirection.Negative => SeConstants.IgLeft,
            ExtrudeDirection.Symmetric => SeConstants.IgSymmetric,
            _ => SeConstants.IgRight
        };
        double depthM = SeConstants.MmToM(depthMm);

        if ((int)doc.Models.Count == 0 || IsPendingNewBody(doc))
        {
            if (isCutout)
                throw new InvalidOperationException("Cannot create an extruded cutout on an empty part or pending new body.");
            var profiles = ComInterop.ToDispatchArray((object)profile);
            dynamic model = ComInterop.InvokeByRef((object)doc.Models, "AddFiniteExtrudedProtrusion", [1], _logger,
                1, profiles, planeSide, depthM)!;
            ReferenceResolver.ValidateBaseModel(model, "BaseProtrusion");
            ClearPendingNewBody(doc);
            return ComInterop.TryGetName(model, "BaseProtrusion");
        }
        else
        {
            dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: false);
            // For CCW closed profiles (and Circles2d), igLeft = interior of profile; CW profiles need igRight.
            int cutProfileSide = profileSideOverride ?? SeConstants.IgLeft;
            int protProfileSide = profileSideOverride ?? SeConstants.IgRight;
            dynamic feat;
            if (isCutout)
            {
                dynamic? finiteFeat = null;
                try
                {
                    finiteFeat = model.ExtrudedCutouts.AddFinite(profile, cutProfileSide, planeSide, depthM);
                    ReferenceResolver.ValidateFeatureStatus(finiteFeat, "ExtrudedCutout");
                    feat = finiteFeat;
                }
                catch when (direction == ExtrudeDirection.Symmetric && ExceedsBodyMaxExtent(model, depthMm))
                {
                    // #42: Clean up any failed finite cutout before retrying cleanly via AddThroughAll (IgSymmetric)
                    // when depthMm conservatively exceeds 2x the body's maximum extent across all axes.
                    if (finiteFeat is not null)
                    {
                        try { finiteFeat.Delete(); }
                        catch (Exception delEx) { _logger.LogDebug(delEx, "Best-effort delete of failed symmetric finite cutout failed."); }
                    }
                    feat = model.ExtrudedCutouts.AddThroughAll(profile, cutProfileSide, SeConstants.IgSymmetric);
                    ReferenceResolver.ValidateFeatureStatus(feat, "ExtrudedCutout");
                }
            }
            else
            {
                feat = model.ExtrudedProtrusions.AddFinite(profile, protProfileSide, planeSide, depthM);
                ReferenceResolver.ValidateFeatureStatus(feat, "ExtrudedProtrusion");
            }
            return ComInterop.TryGetName(feat, isCutout ? "ExtrudedCutout" : "ExtrudedProtrusion");
        }
    }

    private static bool ExceedsBodyMaxExtent(dynamic model, double depthMm)
    {
        try
        {
            dynamic body = model.Body;
            if (body is null) return false;
            Array minPt = Array.CreateInstance(typeof(double), 3);
            Array maxPt = Array.CreateInstance(typeof(double), 3);
            body.GetExactRange(ref minPt, ref maxPt);
            double dx = SeConstants.MToMm(Convert.ToDouble(maxPt.GetValue(0)) - Convert.ToDouble(minPt.GetValue(0)));
            double dy = SeConstants.MToMm(Convert.ToDouble(maxPt.GetValue(1)) - Convert.ToDouble(minPt.GetValue(1)));
            double dz = SeConstants.MToMm(Convert.ToDouble(maxPt.GetValue(2)) - Convert.ToDouble(minPt.GetValue(2)));
            double maxExtent = Math.Max(dx, Math.Max(dy, dz));
            // Conservative guard: depthMm >= 2 * maxExtent guarantees half-depth clears the body along every axis.
            return double.IsFinite(maxExtent) && maxExtent > 0 && depthMm >= 2.0 * maxExtent;
        }
        catch
        {
            return false;
        }
    }

    private static CadSessionStatus BuildStatus(dynamic app, bool launchedBySession, object? sessionDoc, ILogger logger)
    {
        string version = "";
        int docCount = 0;
        string? activeName = null;
        string? activePath = null;
        try { version = ComInterop.SanitizeBstr((object?)app.Version); }
        catch (Exception ex) { logger.LogDebug(ex, "Could not read app.Version."); }
        try { docCount = (int)app.Documents.Count; }
        catch (Exception ex) { logger.LogDebug(ex, "Could not read app.Documents.Count."); }
        if (docCount > 0)
        {
            try
            {
                dynamic ad = (sessionDoc is not null && IsDocumentAlive(sessionDoc))
                    ? sessionDoc
                    : app.ActiveDocument;
                activeName = ComInterop.TryGetName(ad, "");
                activePath = ComInterop.SanitizeBstr((object?)ad.FullName);
            }
            catch (Exception ex) { logger.LogDebug(ex, "Could not read active document metadata in BuildStatus."); }
        }

        return new CadSessionStatus(
            Connected: true,
            BackendName: "Solid Edge 2026",
            BackendVersion: version,
            KernelName: "Siemens Parasolid",
            KernelVersion: DetectInstalledParasolidVersion(),
            ActiveDocumentName: activeName,
            ActiveDocumentPath: activePath,
            OpenDocumentCount: docCount,
            LaunchedBySession: launchedBySession);
    }

    private DocumentInfo DescribeDocument(dynamic doc)
    {
        string name = ComInterop.TryGetName(doc, "Untitled");
        string? fullPath = null;
        string docType = "Part";
        int featCount = 0;
        int varCount = 0;
        try { fullPath = ComInterop.SanitizeBstr((object?)doc.FullName); }
        catch (Exception ex) { _logger.LogDebug(ex, "Could not read doc.FullName in DescribeDocument."); }
        try { docType = doc.Type.ToString(); }
        catch (Exception ex) { _logger.LogDebug(ex, "Could not read doc.Type in DescribeDocument."); }
        try
        {
            int modelCount = (int)doc.Models.Count;
            for (int i = 1; i <= modelCount; i++)
                featCount += (int)doc.Models.Item(i).Features.Count;
        }
        catch (Exception ex) { _logger.LogDebug(ex, "Could not count features in DescribeDocument (normal for Assembly/Draft)."); }
        try
        {
            dynamic vl = doc.Variables.Query("*", SeConstants.SeVariableNameByBoth, SeConstants.SeVariableVarTypeBoth, false);
            varCount = (int)vl.Count;
        }
        catch (Exception ex) { _logger.LogDebug(ex, "Could not query variables in DescribeDocument."); }

        return new DocumentInfo(name, fullPath, docType, featCount, varCount);
    }

    private static string DetectInstalledParasolidVersion()
    {
        if (!OperatingSystem.IsWindows())
            return "Parasolid (Windows required for Solid Edge COM)";

        const string siemensRoot = @"C:\Program Files\Siemens";
        if (Directory.Exists(siemensRoot))
        {
            var psDll = Directory.GetDirectories(siemensRoot, "Solid Edge*")
                .OrderByDescending(d => d, StringComparer.OrdinalIgnoreCase)
                .Select(d => Path.Combine(d, "Program", "pskernel.dll"))
                .FirstOrDefault(File.Exists);

            if (psDll is not null)
                return FileVersionInfo.GetVersionInfo(psDll).FileVersion ?? "Parasolid";
        }
        return "Parasolid (install path not detected)";
    }
}
