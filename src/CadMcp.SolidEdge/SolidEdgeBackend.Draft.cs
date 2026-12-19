using CadMcp.Core.Models;
using CadMcp.SolidEdge.Interop;
using CadMcp.SolidEdge.Resolution;
using Microsoft.Extensions.Logging;

namespace CadMcp.SolidEdge;

public sealed partial class SolidEdgeBackend
{
    public Task<DocumentInfo> CreateNewDraftAsync(string? templatePath = null, CancellationToken ct = default) =>
        _session.RunOnStaAsync<DocumentInfo>(() =>
        {
            dynamic app = _session.GetApplicationOnSta();
            dynamic doc = string.IsNullOrWhiteSpace(templatePath)
                ? app.Documents.Add(SeConstants.ProgIdDraftDocument)
                : app.Documents.Add(SeConstants.ProgIdDraftDocument, templatePath);
            ClearPendingNewBody(doc);
            TrackOwnedDocument(doc);
            return DescribeDocument(doc);
        }, ct);

    public Task<OperationResult> AddDrawingViewsAsync(DrawingViewsRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            ArgumentNullException.ThrowIfNull(request);
            if (!double.IsFinite(request.Scale) || request.Scale <= 0)
                throw new ArgumentOutOfRangeException(nameof(request), "Drawing view scale must be a finite positive number.");

            string fullModel = Path.GetFullPath(request.ModelFilePath);
            if (!File.Exists(fullModel))
                throw new FileNotFoundException($"3D model file not found for drawing views: {fullModel}", fullModel);

            bool isAssembly = Path.GetExtension(fullModel).Equals(".asm", StringComparison.OrdinalIgnoreCase);
            string? configName = string.IsNullOrWhiteSpace(request.ConfigurationName) ? null : request.ConfigurationName.Trim();
            if (configName is not null && !isAssembly)
                throw new ArgumentException($"ConfigurationName '{configName}' is only supported for assembly (.asm) documents.", nameof(request));

            int primaryOrientation = string.IsNullOrWhiteSpace(request.PrimaryView)
                ? SeConstants.IgFrontView
                : request.PrimaryView.Trim().ToLowerInvariant() switch
                {
                    "front" => SeConstants.IgFrontView,
                    "top" => SeConstants.IgTopView,
                    "right" => SeConstants.IgRightView,
                    "isometric" or "iso" => SeConstants.IgTopFrontRightView,
                    _ => throw new ArgumentException($"Unsupported PrimaryView '{request.PrimaryView}'. Expected Front, Top, Right, or Isometric.", nameof(request))
                };

            dynamic draft = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(draft, "AddDrawingViews", SeConstants.IgDraftDocument);
            dynamic sheet = draft.ActiveSheet;
            int beforeViews = (int)sheet.DrawingViews.Count;
            dynamic link = draft.ModelLinks.Add(fullModel);

            void PlaceView(int orientation, double x, double y, bool shaded)
            {
                dynamic? created = isAssembly
                    ? (configName is not null
                        ? sheet.DrawingViews.AddAssemblyView(link, orientation, request.Scale, x, y, SeConstants.SeAssemblyDesignedView, configName)
                        : sheet.DrawingViews.AddAssemblyView(link, orientation, request.Scale, x, y, SeConstants.SeAssemblyDesignedView))
                    : sheet.DrawingViews.AddPartView(link, orientation, request.Scale, x, y, SeConstants.SePartDesignedView);
                if (created is null)
                    throw new InvalidOperationException($"Solid Edge failed to place drawing view (orientation {orientation}) for '{Path.GetFileName(fullModel)}'.");
                if (shaded)
                {
                    created.Shading = true;
                    created.ShadingShowVisibleEdges = true;
                    TryUpdateDrawingView(created, "AddDrawingViews.Shaded", mandatory: false);
                }
            }

            int viewCount;
            if (request.SingleViewOnly)
            {
                PlaceView(primaryOrientation, 0.19, 0.16, request.ShadedWithEdges);
                viewCount = 1;
            }
            else
            {
                // Deduplicate standard orthographic layout around PrimaryView
                int second = primaryOrientation == SeConstants.IgTopView ? SeConstants.IgFrontView : SeConstants.IgTopView;
                int third = primaryOrientation == SeConstants.IgRightView ? SeConstants.IgFrontView : SeConstants.IgRightView;
                if (primaryOrientation == SeConstants.IgTopFrontRightView)
                {
                    PlaceView(SeConstants.IgFrontView, 0.12, 0.12, shaded: false);
                    PlaceView(SeConstants.IgTopView, 0.12, 0.22, shaded: false);
                    PlaceView(SeConstants.IgRightView, 0.26, 0.12, shaded: false);
                    PlaceView(SeConstants.IgTopFrontRightView, 0.26, 0.22, request.ShadedWithEdges);
                    viewCount = 4;
                }
                else
                {
                    PlaceView(primaryOrientation, 0.12, 0.12, shaded: false);
                    PlaceView(second, 0.12, 0.22, shaded: false);
                    PlaceView(third, 0.26, 0.12, shaded: false);
                    viewCount = 3;
                    if (request.IncludeIsometric)
                    {
                        PlaceView(SeConstants.IgTopFrontRightView, 0.26, 0.22, request.ShadedWithEdges);
                        viewCount = 4;
                    }
                }
            }

            int afterViews = (int)sheet.DrawingViews.Count;
            if (afterViews < beforeViews + viewCount)
                throw new InvalidOperationException($"Expected {viewCount} drawing view(s) to be added, but DrawingViews.Count only grew from {beforeViews} to {afterViews}.");
            try { draft.Application.DoIdle(); }
            catch (Exception ex) { _logger.LogDebug(ex, "draft.Application.DoIdle() threw after AddDrawingViews."); }
            string viewWord = viewCount == 1 ? "view" : "views";
            return new OperationResult(true, $"Placed {viewCount} drawing {viewWord} for '{Path.GetFileName(fullModel)}' at scale {request.Scale}:1.", null, new { ViewCount = afterViews });
        }, ct);

    public Task<ExportResult> ExportDrawingPdfAsync(string outputPath, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            dynamic draft = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(draft, "ExportDrawingPdf", SeConstants.IgDraftDocument);
            string full = Path.GetFullPath(outputPath);
            if (!full.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
                full = Path.ChangeExtension(full, ".pdf");
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);

            draft.SaveAs(full);
            long bytes = ReferenceResolver.EnsureNonEmptyFile(full, "ExportDrawingPdf");
            return new ExportResult(full, CadExportFormat.Pdf, bytes, "Exported 2D engineering drawing to PDF.");
        }, ct);

    public Task<IReadOnlyList<DrawingViewInfo>> ListDrawingViewsAsync(CancellationToken ct = default) =>
        _session.RunOnStaAsync<IReadOnlyList<DrawingViewInfo>>(() =>
        {
            dynamic draft = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(draft, "ListDrawingViews", SeConstants.IgDraftDocument);
            dynamic views = draft.ActiveSheet.DrawingViews;
            int count = (int)views.Count;
            var list = new List<DrawingViewInfo>(count);

            for (int i = 1; i <= count; i++)
            {
                dynamic dv = views.Item(i);
                TryUpdateDrawingView(dv, $"ListDrawingViews[{i}]", mandatory: false);
                double ox = 0, oy = 0;
                try { dv.GetOrigin(ref ox, ref oy); } catch (Exception ex) { _logger.LogDebug(ex, "Could not read origin of DrawingView #{Index}.", i); }
                double scale = 1.0;
                try { scale = Convert.ToDouble(dv.ScaleFactor); } catch (Exception ex) { _logger.LogDebug(ex, "Could not read ScaleFactor of DrawingView #{Index}.", i); }
                int lines = 0, circles = 0, arcs = 0;
                try { lines = (int)dv.DVLines2d.Count; } catch (Exception ex) { _logger.LogDebug(ex, "Could not read DVLines2d.Count on DrawingView #{Index}.", i); }
                try { circles = (int)dv.DVCircles2d.Count; } catch (Exception ex) { _logger.LogDebug(ex, "Could not read DVCircles2d.Count on DrawingView #{Index}.", i); }
                try { arcs = (int)dv.DVArcs2d.Count; } catch (Exception ex) { _logger.LogDebug(ex, "Could not read DVArcs2d.Count on DrawingView #{Index}.", i); }

                list.Add(new DrawingViewInfo(
                    i,
                    ComInterop.TryGetName(dv, $"DrawingView_{i}"),
                    Math.Round(scale, 4),
                    Math.Round(SeConstants.MToMm(ox), 4),
                    Math.Round(SeConstants.MToMm(oy), 4),
                    lines,
                    circles,
                    arcs));
            }
            return list;
        }, ct);

    public Task<OperationResult> AddDrawingDimensionAsync(
        int viewIndex,
        DrawingDimensionMode mode,
        int entityIndex = 1,
        CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (!Enum.IsDefined(mode))
                throw new ArgumentOutOfRangeException(nameof(mode), $"Unsupported drawing dimension mode: {mode}.");
            if (viewIndex < 1)
                throw new ArgumentOutOfRangeException(nameof(viewIndex), "View index must be a 1-based positive integer.");
            if (mode != DrawingDimensionMode.RetrieveModelDimensions && entityIndex < 1)
                throw new ArgumentOutOfRangeException(nameof(entityIndex), "Entity index must be a 1-based positive integer.");

            dynamic draft = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(draft, "AddDrawingDimension", SeConstants.IgDraftDocument);
            dynamic sheet = draft.ActiveSheet;
            dynamic views = sheet.DrawingViews;
            int viewCount = (int)views.Count;
            if (viewIndex > viewCount)
                throw new ArgumentOutOfRangeException(nameof(viewIndex), $"View index {viewIndex} is out of range (1..{viewCount}).");

            dynamic dv = views.Item(viewIndex);
            TryUpdateDrawingView(dv, $"AddDrawingDimension[{viewIndex}]", mandatory: true);

            switch (mode)
            {
                case DrawingDimensionMode.LineLength:
                {
                    dynamic lines = dv.DVLines2d;
                    int lineCount = (int)lines.Count;
                    if (entityIndex < 1 || entityIndex > lineCount)
                        throw new ArgumentOutOfRangeException(nameof(entityIndex), $"Line index {entityIndex} is out of range (1..{lineCount}) in view #{viewIndex}.");
                    dynamic? dim = sheet.Dimensions.AddLength(lines.Item(entityIndex));
                    if (dim is null)
                        throw new InvalidOperationException($"Solid Edge failed to create length dimension on line #{entityIndex} of view #{viewIndex}.");
                    double valMm = Math.Round(SeConstants.MToMm(Convert.ToDouble(dim.Value)), 4);
                    string dimName = ComInterop.TryGetName(dim, "LengthDim");
                    return new OperationResult(true, $"Added length dimension ({valMm:F2} mm) on line #{entityIndex} of view #{viewIndex}.", dimName, new { ValueMm = valMm });
                }
                case DrawingDimensionMode.CircleDiameter:
                {
                    dynamic circles = dv.DVCircles2d;
                    int circleCount = (int)circles.Count;
                    if (entityIndex < 1 || entityIndex > circleCount)
                        throw new ArgumentOutOfRangeException(nameof(entityIndex), $"Circle index {entityIndex} is out of range (1..{circleCount}) in view #{viewIndex}.");
                    dynamic? dim = sheet.Dimensions.AddDiameter(circles.Item(entityIndex));
                    if (dim is null)
                        throw new InvalidOperationException($"Solid Edge failed to create diameter dimension on circle #{entityIndex} of view #{viewIndex}.");
                    double valMm = Math.Round(SeConstants.MToMm(Convert.ToDouble(dim.Value)), 4);
                    string dimName = ComInterop.TryGetName(dim, "DiameterDim");
                    return new OperationResult(true, $"Added diameter dimension ({valMm:F2} mm) on circle #{entityIndex} of view #{viewIndex}.", dimName, new { ValueMm = valMm });
                }
                case DrawingDimensionMode.RetrieveModelDimensions:
                {
                    int before = (int)sheet.Dimensions.Count;
                    dv.RetrieveDimensions(true, "", true, true, true, false, false, false, false, false, false, false, false);
                    int after = (int)sheet.Dimensions.Count;
                    int added = Math.Max(0, after - before);
                    return new OperationResult(true, $"Retrieved {added} model dimension(s) onto view #{viewIndex} (total sheet dimensions: {after}).", null, new { AddedCount = added, TotalDimensions = after });
                }
                default:
                    throw new ArgumentOutOfRangeException(nameof(mode), $"Unsupported drawing dimension mode: {mode}.");
            }
        }, ct);

    public Task<OperationResult> AddDrawingCalloutAsync(
        double xMm,
        double yMm,
        string text,
        string? lowerText = null,
        bool isCallout = true,
        CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (string.IsNullOrWhiteSpace(text))
                throw new ArgumentException("Callout/balloon text cannot be empty.", nameof(text));
            if (!double.IsFinite(xMm) || !double.IsFinite(yMm))
                throw new ArgumentException("Callout coordinates must be finite numbers.");

            dynamic draft = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(draft, "AddDrawingCallout", SeConstants.IgDraftDocument);
            dynamic sheet = draft.ActiveSheet;
            int before = (int)sheet.Balloons.Count;

            dynamic? bl = sheet.Balloons.Add(SeConstants.MmToM(xMm), SeConstants.MmToM(yMm), 0.0);
            if (bl is null)
                throw new InvalidOperationException("Solid Edge returned null when creating the drawing callout/balloon.");
            bl.Callout = isCallout ? 1 : 0;
            bl.BalloonText = text;
            if (!string.IsNullOrEmpty(lowerText))
                bl.BalloonTextLower = lowerText;

            int after = (int)sheet.Balloons.Count;
            if (after <= before)
                throw new InvalidOperationException("Solid Edge did not add the drawing callout/balloon.");

            string displayed = "";
            try { displayed = (string?)bl.BalloonDisplayedText ?? text; }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Could not read BalloonDisplayedText; falling back to input text.");
                displayed = text;
            }

            return new OperationResult(
                true,
                $"Added {(isCallout ? "callout" : "balloon")} '{displayed}' at ({xMm:F1}, {yMm:F1}) mm.",
                displayed,
                new { DisplayedText = displayed, TotalBalloons = after });
        }, ct);

    public Task<PartsListResult> AddPartsListAsync(
        int viewIndex = 1,
        bool autoBalloon = false,
        bool linkToActive = true,
        CancellationToken ct = default) =>
        _session.RunOnStaAsync<PartsListResult>(() =>
        {
            dynamic draft = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(draft, "AddPartsList", SeConstants.IgDraftDocument);
            dynamic views = draft.ActiveSheet.DrawingViews;
            int viewCount = (int)views.Count;
            if (viewIndex < 1 || viewIndex > viewCount)
                throw new ArgumentOutOfRangeException(nameof(viewIndex), $"View index {viewIndex} is out of range (1..{viewCount}).");

            dynamic dv = views.Item(viewIndex);
            TryUpdateDrawingView(dv, $"AddPartsList[{viewIndex}]", mandatory: true);

            int beforeCount = (int)draft.PartsLists.Count;
            dynamic? pl = draft.PartsLists.AddEx(dv, linkToActive ? 1 : 0, "", autoBalloon ? 1 : 0, 1);
            if (pl is null)
                throw new InvalidOperationException($"Solid Edge returned null when creating Parts List for view #{viewIndex}.");
            int afterCount = (int)draft.PartsLists.Count;
            if (afterCount <= beforeCount)
                throw new InvalidOperationException($"Solid Edge did not add a Parts List for view #{viewIndex} (count remained {afterCount}).");

            int rowCount = (int)pl.Rows.Count;
            int colCount = (int)pl.Columns.Count;

            var headers = new List<string>(colCount);
            for (int c = 1; c <= colCount; c++)
            {
                string hdr = $"Col{c}";
                try
                {
                    dynamic col = pl.Columns.Item(c);
                    string? h = (string?)col.Header;
                    if (!string.IsNullOrWhiteSpace(h))
                        hdr = h;
                }
                catch (Exception ex) { _logger.LogDebug(ex, "Could not read PartsList column #{Col} header.", c); }
                headers.Add(hdr);
            }

            var rows = new List<IReadOnlyList<string>>(rowCount);
            for (int r = 1; r <= rowCount; r++)
            {
                var row = new List<string>(colCount);
                for (int c = 1; c <= colCount; c++)
                {
                    string val = "";
                    try { val = Convert.ToString(pl.Cell(r, c).value) ?? ""; }
                    catch (Exception ex) { _logger.LogDebug(ex, "Could not read PartsList cell ({Row},{Col}).", r, c); }
                    row.Add(val);
                }
                rows.Add(row);
            }

            return new PartsListResult(rowCount, colCount, headers, rows);
        }, ct);

    public Task<DraftAnnotationsSummary> ListDraftAnnotationsAsync(CancellationToken ct = default) =>
        _session.RunOnStaAsync<DraftAnnotationsSummary>(() =>
        {
            dynamic draft = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(draft, "ListDraftAnnotations", SeConstants.IgDraftDocument);
            dynamic sheet = draft.ActiveSheet;
            int views = (int)sheet.DrawingViews.Count;
            int dims = (int)sheet.Dimensions.Count;
            int balloons = (int)sheet.Balloons.Count;
            int partsLists = (int)draft.PartsLists.Count;
            int fcfs = 0, datumFrames = 0, surfaceFinish = 0, welds = 0, datumTargets = 0, edgeConds = 0, bendTables = 0;
            try { fcfs = (int)sheet.FeatureControlFrames.Count; }
            catch (Exception ex) { _logger.LogDebug(ex, "Could not read FeatureControlFrames.Count."); }
            try { datumFrames = (int)sheet.DatumFrames.Count; }
            catch (Exception ex) { _logger.LogDebug(ex, "Could not read DatumFrames.Count."); }
            try { surfaceFinish = (int)sheet.SurfaceFinishSymbols.Count; }
            catch (Exception ex) { _logger.LogDebug(ex, "Could not read SurfaceFinishSymbols.Count."); }
            try { welds = (int)sheet.WeldSymbols.Count; }
            catch (Exception ex) { _logger.LogDebug(ex, "Could not read WeldSymbols.Count."); }
            try { datumTargets = (int)sheet.DatumTargets.Count; }
            catch (Exception ex) { _logger.LogDebug(ex, "Could not read DatumTargets.Count."); }
            try { edgeConds = (int)sheet.CornerAnnotations.Count; }
            catch (Exception ex) { _logger.LogDebug(ex, "Could not read CornerAnnotations.Count."); }
            try { bendTables = (int)draft.DraftBendTables.Count; }
            catch (Exception ex) { _logger.LogDebug(ex, "Could not read DraftBendTables.Count."); }
            return new DraftAnnotationsSummary(views, dims, balloons, partsLists, fcfs, datumFrames, surfaceFinish, welds, datumTargets, edgeConds, bendTables);
        }, ct);

    // === Tier 3: Multi-Sheet Management, Detail Views & Section Views ===

    public Task<IReadOnlyList<DraftSheetInfo>> ListDraftSheetsAsync(CancellationToken ct = default) =>
        _session.RunOnStaAsync<IReadOnlyList<DraftSheetInfo>>(() =>
        {
            dynamic draft = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(draft, "ListDraftSheets", SeConstants.IgDraftDocument);
            return EnumerateWorkingSheets(draft, _logger);
        }, ct);

    public Task<OperationResult> ManageDraftSheetAsync(
        DraftSheetAction action,
        string? sheetNameOrIndex = null,
        string? newName = null,
        CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            // Hoist all parameter validation before touching COM
            if (!Enum.IsDefined(action))
                throw new ArgumentOutOfRangeException(nameof(action), $"Unsupported draft sheet action: {action}.");
            if (action is DraftSheetAction.Activate or DraftSheetAction.Rename or DraftSheetAction.Delete &&
                string.IsNullOrWhiteSpace(sheetNameOrIndex))
                throw new ArgumentException($"sheetNameOrIndex is required when action is {action}.", nameof(sheetNameOrIndex));
            if (action == DraftSheetAction.Rename && string.IsNullOrWhiteSpace(newName))
                throw new ArgumentException("newName is required when action is Rename.", nameof(newName));

            dynamic draft = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(draft, "ManageDraftSheet", SeConstants.IgDraftDocument);
            switch (action)
            {
                case DraftSheetAction.Add:
                {
                    int beforeCount = EnumerateWorkingSheets(draft, _logger).Count;
                    string requestedName = string.IsNullOrWhiteSpace(sheetNameOrIndex) ? "" : sheetNameOrIndex.Trim();
                    object nameArg = string.IsNullOrWhiteSpace(requestedName) ? Type.Missing : requestedName;
                    dynamic? added = ComInterop.Invoke((object)draft.Sheets, "AddSheet", _logger, nameArg, SeConstants.IgWorkingSection);
                    if (added is null)
                        throw new InvalidOperationException("Solid Edge Sheets.AddSheet returned null.");
                    added.Activate();
                    string actualName = ComInterop.TryGetName(added, "");
                    if (string.IsNullOrWhiteSpace(actualName))
                        throw new InvalidOperationException("Sheets.AddSheet created a sheet with an empty name.");
                    if (!string.IsNullOrEmpty(requestedName) && !string.Equals(actualName, requestedName, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException($"Sheets.AddSheet did not apply requested name '{requestedName}' (actual: '{actualName}').");
                    string activeName = ComInterop.TryGetName(draft.ActiveSheet, "");
                    if (!string.Equals(activeName, actualName, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException($"Added draft sheet '{actualName}' was not activated (active is '{activeName}').");
                    var sheets = EnumerateWorkingSheets(draft, _logger);
                    if (sheets.Count <= beforeCount)
                        throw new InvalidOperationException($"AddSheet did not add a working sheet (count remained {sheets.Count}).");
                    return new OperationResult(true, $"Added and activated draft sheet '{actualName}'.", actualName, new { WorkingSheetCount = sheets.Count });
                }
                case DraftSheetAction.Activate:
                {
                    dynamic target = ResolveWorkingSheet(draft, sheetNameOrIndex!, _logger);
                    target.Activate();
                    string actualName = ComInterop.TryGetName(target, sheetNameOrIndex!);
                    string activeName = ComInterop.TryGetName(draft.ActiveSheet, "");
                    if (!string.Equals(activeName, actualName, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException($"Failed to activate draft sheet '{actualName}' (active is '{activeName}').");
                    return new OperationResult(true, $"Activated draft sheet '{actualName}'.", actualName);
                }
                case DraftSheetAction.Rename:
                {
                    dynamic target = ResolveWorkingSheet(draft, sheetNameOrIndex!, _logger);
                    string oldName = ComInterop.TryGetName(target, sheetNameOrIndex!);
                    string desired = newName!.Trim();
                    target.Name = desired;
                    string verified = ComInterop.TryGetName(target, "");
                    if (!string.Equals(verified, desired, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException($"Failed to rename draft sheet '{oldName}' to '{desired}' (remained '{verified}').");
                    return new OperationResult(true, $"Renamed draft sheet '{oldName}' to '{verified}'.", verified);
                }
                case DraftSheetAction.Delete:
                {
                    var working = EnumerateWorkingSheets(draft, _logger);
                    if (working.Count <= 1)
                        throw new InvalidOperationException("Cannot delete the last remaining working sheet in a Draft document.");
                    dynamic target = ResolveWorkingSheet(draft, sheetNameOrIndex!, _logger);
                    string targetName = ComInterop.TryGetName(target, sheetNameOrIndex!);
                    target.Delete();
                    int afterCount = EnumerateWorkingSheets(draft, _logger).Count;
                    if (afterCount >= working.Count)
                        throw new InvalidOperationException($"Failed to delete draft sheet '{targetName}' (working sheet count remained {afterCount}).");
                    return new OperationResult(true, $"Deleted draft sheet '{targetName}'.", targetName, new { WorkingSheetCount = afterCount });
                }
                default:
                    throw new ArgumentOutOfRangeException(nameof(action), $"Unsupported draft sheet action: {action}.");
            }
        }, ct);

    public Task<OperationResult> AddDetailViewAsync(DetailViewRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (request.SourceViewIndex < 1)
                throw new ArgumentOutOfRangeException(nameof(request), "SourceViewIndex must be a 1-based drawing view index.");
            if (!double.IsFinite(request.RadiusMm) || request.RadiusMm <= 0)
                throw new ArgumentOutOfRangeException(nameof(request), "Detail envelope RadiusMm must be a finite positive number.");
            if (!double.IsFinite(request.Scale) || request.Scale <= 0)
                throw new ArgumentOutOfRangeException(nameof(request), "Detail view Scale must be a finite positive number.");
            if (!double.IsFinite(request.CenterXMm) || !double.IsFinite(request.CenterYMm) ||
                !double.IsFinite(request.TargetXMm) || !double.IsFinite(request.TargetYMm))
                throw new ArgumentOutOfRangeException(nameof(request), "Detail view center and target coordinates must be finite.");

            dynamic draft = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(draft, "AddDetailView", SeConstants.IgDraftDocument);
            dynamic sheet = draft.ActiveSheet;
            dynamic views = sheet.DrawingViews;
            int beforeCount = (int)views.Count;
            if (request.SourceViewIndex > beforeCount)
                throw new ArgumentOutOfRangeException(nameof(request), $"SourceViewIndex {request.SourceViewIndex} is out of range (1..{beforeCount}).");

            dynamic parentView = views.Item(request.SourceViewIndex);
            TryUpdateDrawingView(parentView, $"AddDetailView.Parent[{request.SourceViewIndex}]", mandatory: false);

            dynamic? detailView = views.AddDetailView(
                parentView,
                SeConstants.MmToM(request.CenterXMm),
                SeConstants.MmToM(request.CenterYMm),
                SeConstants.MmToM(request.RadiusMm),
                request.Scale,
                SeConstants.MmToM(request.TargetXMm),
                SeConstants.MmToM(request.TargetYMm),
                request.Independent);

            int afterCount = (int)views.Count;
            if (detailView is null || afterCount <= beforeCount)
                throw new InvalidOperationException($"Solid Edge failed to create a detail view from view #{request.SourceViewIndex}.");

            TryUpdateDrawingView(detailView, $"AddDetailView.Created[{afterCount}]", mandatory: false);
            return new OperationResult(
                true,
                $"Created detail view (scale {request.Scale:F2}:1, radius {request.RadiusMm:F1} mm) from view #{request.SourceViewIndex}.",
                ComInterop.TryGetName(detailView, $"DetailView_{afterCount}"),
                new { ViewIndex = afterCount, ViewCount = afterCount });
        }, ct);

    public Task<OperationResult> AddSectionViewAsync(SectionViewRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (request.SourceViewIndex < 1)
                throw new ArgumentOutOfRangeException(nameof(request), "SourceViewIndex must be a 1-based drawing view index.");
            if (!double.IsFinite(request.LineStartXMm) || !double.IsFinite(request.LineStartYMm) ||
                !double.IsFinite(request.LineEndXMm) || !double.IsFinite(request.LineEndYMm) ||
                !double.IsFinite(request.TargetXMm) || !double.IsFinite(request.TargetYMm))
                throw new ArgumentOutOfRangeException(nameof(request), "Section view cutting line and target coordinates must be finite.");
            if (double.Hypot(request.LineEndXMm - request.LineStartXMm, request.LineEndYMm - request.LineStartYMm) < 1e-3)
                throw new ArgumentException("Cutting plane start and end points must be distinct.", nameof(request));

            dynamic draft = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(draft, "AddSectionView", SeConstants.IgDraftDocument);
            dynamic sheet = draft.ActiveSheet;
            dynamic views = sheet.DrawingViews;
            int beforeCount = (int)views.Count;
            if (request.SourceViewIndex > beforeCount)
                throw new ArgumentOutOfRangeException(nameof(request), $"SourceViewIndex {request.SourceViewIndex} is out of range (1..{beforeCount}).");

            dynamic parentView = views.Item(request.SourceViewIndex);
            TryUpdateDrawingView(parentView, $"AddSectionView.Parent[{request.SourceViewIndex}]", mandatory: false);

            dynamic cuttingPlane = parentView.CuttingPlanes.Add();
            dynamic? secView;
            try
            {
                cuttingPlane.Profile.Lines2d.AddBy2Points(
                    SeConstants.MmToM(request.LineStartXMm), SeConstants.MmToM(request.LineStartYMm),
                    SeConstants.MmToM(request.LineEndXMm), SeConstants.MmToM(request.LineEndYMm));

                secView = cuttingPlane.CreateView();
                int afterCountCheck = (int)views.Count;
                if (secView is null || afterCountCheck <= beforeCount)
                    throw new InvalidOperationException($"Solid Edge failed to create a section view from view #{request.SourceViewIndex}.");
            }
            catch
            {
                try { cuttingPlane.Delete(); }
                catch (Exception delEx) { _logger.LogWarning(delEx, "Could not delete orphaned CuttingPlane after section view failure."); }
                throw;
            }
            int afterCount = (int)views.Count;

            secView.SetOrigin(SeConstants.MmToM(request.TargetXMm), SeConstants.MmToM(request.TargetYMm));
            TryUpdateDrawingView(secView, $"AddSectionView.Created[{afterCount}]", mandatory: false);

            return new OperationResult(
                true,
                $"Created section view from view #{request.SourceViewIndex} placed at ({request.TargetXMm:F1}, {request.TargetYMm:F1}) mm.",
                ComInterop.TryGetName(secView, $"SectionView_{afterCount}"),
                new { ViewIndex = afterCount, ViewCount = afterCount });
        }, ct);

    // === Tier 4: Auxiliary Views, Center Marks, Center Lines & General Tables ===

    public Task<OperationResult> AddAuxiliaryViewAsync(AuxiliaryViewRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (request is null)
                throw new ArgumentNullException(nameof(request));
            if (request.SourceViewIndex < 1)
                throw new ArgumentOutOfRangeException(nameof(request), "SourceViewIndex must be a 1-based positive integer.");
            if (!double.IsFinite(request.FoldStartXMm) || !double.IsFinite(request.FoldStartYMm) ||
                !double.IsFinite(request.FoldEndXMm) || !double.IsFinite(request.FoldEndYMm) ||
                !double.IsFinite(request.TargetXMm) || !double.IsFinite(request.TargetYMm))
                throw new ArgumentOutOfRangeException(nameof(request), "Auxiliary view coordinates must be finite numbers.");
            if (double.Hypot(request.FoldEndXMm - request.FoldStartXMm, request.FoldEndYMm - request.FoldStartYMm) < 1e-3)
                throw new ArgumentException("Auxiliary fold line start and end points must be distinct.", nameof(request));

            dynamic draft = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(draft, "AddAuxiliaryView", SeConstants.IgDraftDocument);
            dynamic sheet = draft.ActiveSheet;
            dynamic views = sheet.DrawingViews;
            int beforeCount = (int)views.Count;
            if (request.SourceViewIndex > beforeCount)
                throw new ArgumentOutOfRangeException(nameof(request), $"SourceViewIndex {request.SourceViewIndex} is out of range (1..{beforeCount}).");

            dynamic parentView = views.Item(request.SourceViewIndex);
            TryUpdateDrawingView(parentView, $"AddAuxiliaryView.Parent[{request.SourceViewIndex}]", mandatory: true);

            dynamic? auxView = views.AddByAuxiliaryFold(
                parentView,
                SeConstants.MmToM(request.FoldStartXMm),
                SeConstants.MmToM(request.FoldStartYMm),
                SeConstants.MmToM(request.FoldEndXMm),
                SeConstants.MmToM(request.FoldEndYMm),
                SeConstants.MmToM(request.TargetXMm),
                SeConstants.MmToM(request.TargetYMm));

            if (auxView is null)
                throw new InvalidOperationException($"Solid Edge failed to create auxiliary view from view #{request.SourceViewIndex}.");

            int afterCount = (int)views.Count;
            if (afterCount <= beforeCount)
                throw new InvalidOperationException($"AddByAuxiliaryFold did not add a drawing view (count remained {afterCount}).");

            TryUpdateDrawingView(auxView, $"AddAuxiliaryView.Created[{afterCount}]", mandatory: false);
            string auxName = ComInterop.TryGetName(auxView, $"AuxiliaryView_{afterCount}");
            return new OperationResult(
                true,
                $"Added auxiliary view '{auxName}' from view #{request.SourceViewIndex}.",
                auxName,
                new { ViewIndex = afterCount, TargetXMm = request.TargetXMm, TargetYMm = request.TargetYMm });
        }, ct);

    public Task<OperationResult> AddCenterMarkAsync(double xMm, double yMm, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (!double.IsFinite(xMm))
                throw new ArgumentOutOfRangeException(nameof(xMm), "Center mark X coordinate must be a finite number.");
            if (!double.IsFinite(yMm))
                throw new ArgumentOutOfRangeException(nameof(yMm), "Center mark Y coordinate must be a finite number.");

            dynamic draft = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(draft, "AddCenterMark", SeConstants.IgDraftDocument);
            dynamic sheet = draft.ActiveSheet;
            int beforeCount = (int)sheet.CenterMarks.Count;

            dynamic? cm = sheet.CenterMarks.Add(SeConstants.MmToM(xMm), SeConstants.MmToM(yMm), 0.0);
            if (cm is null)
                throw new InvalidOperationException("Solid Edge returned null when adding center mark.");

            int afterCount = (int)sheet.CenterMarks.Count;
            if (afterCount <= beforeCount)
                throw new InvalidOperationException($"CenterMarks.Add did not add a center mark (count remained {afterCount}).");

            return new OperationResult(
                true,
                $"Added center mark at ({xMm:F1}, {yMm:F1}) mm.",
                $"CenterMark_{afterCount}",
                new { CenterMarkCount = afterCount, XMm = xMm, YMm = yMm });
        }, ct);

    public Task<OperationResult> AddCenterLineAsync(
        double startXMm,
        double startYMm,
        double endXMm,
        double endYMm,
        CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (!double.IsFinite(startXMm))
                throw new ArgumentOutOfRangeException(nameof(startXMm), "Center line startXMm must be a finite number.");
            if (!double.IsFinite(startYMm))
                throw new ArgumentOutOfRangeException(nameof(startYMm), "Center line startYMm must be a finite number.");
            if (!double.IsFinite(endXMm))
                throw new ArgumentOutOfRangeException(nameof(endXMm), "Center line endXMm must be a finite number.");
            if (!double.IsFinite(endYMm))
                throw new ArgumentOutOfRangeException(nameof(endYMm), "Center line endYMm must be a finite number.");
            if (double.Hypot(endXMm - startXMm, endYMm - startYMm) < 1e-3)
                throw new ArgumentException("Center line start and end points must be distinct.", nameof(endXMm));

            dynamic draft = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(draft, "AddCenterLine", SeConstants.IgDraftDocument);
            dynamic sheet = draft.ActiveSheet;
            int beforeCount = (int)sheet.CenterLines.Count;

            dynamic? cl = sheet.CenterLines.Add(
                SeConstants.MmToM(startXMm), SeConstants.MmToM(startYMm), 0.0,
                SeConstants.MmToM(endXMm), SeConstants.MmToM(endYMm), 0.0);
            if (cl is null)
                throw new InvalidOperationException("Solid Edge returned null when adding center line.");

            int afterCount = (int)sheet.CenterLines.Count;
            if (afterCount <= beforeCount)
                throw new InvalidOperationException($"CenterLines.Add did not add a center line (count remained {afterCount}).");

            return new OperationResult(
                true,
                $"Added center line from ({startXMm:F1}, {startYMm:F1}) mm to ({endXMm:F1}, {endYMm:F1}) mm.",
                $"CenterLine_{afterCount}",
                new { CenterLineCount = afterCount });
        }, ct);

    public Task<OperationResult> AddDraftTableAsync(DraftTableRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (request is null)
                throw new ArgumentNullException(nameof(request));
            if (request.ColumnHeaders is null || request.ColumnHeaders.Count == 0)
                throw new ArgumentException("Draft table requires at least 1 column header.", nameof(request));
            if (!double.IsFinite(request.OriginXMm) || !double.IsFinite(request.OriginYMm))
                throw new ArgumentOutOfRangeException(nameof(request), "Table origin coordinates must be finite numbers.");
            if (!double.IsFinite(request.ColumnWidthMm) || request.ColumnWidthMm <= 0)
                throw new ArgumentOutOfRangeException(nameof(request), "ColumnWidthMm must be a finite positive number.");

            int colCount = request.ColumnHeaders.Count;
            int rowCount = request.Rows?.Count ?? 0;
            // Pre-validate all rows before mutating Draft document state
            if (request.Rows is not null)
            {
                for (int r = 0; r < request.Rows.Count; r++)
                {
                    var rowVals = request.Rows[r];
                    if (rowVals is null)
                        throw new ArgumentException($"Draft table row at index {r} cannot be null.", nameof(request));
                    if (rowVals.Count > colCount)
                        throw new ArgumentException($"Draft table row at index {r} has {rowVals.Count} cells, exceeding the {colCount} column header(s).", nameof(request));
                }
            }

            dynamic draft = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(draft, "AddDraftTable", SeConstants.IgDraftDocument);
            int beforeCount = (int)draft.Tables.Count;

            dynamic? tbl = draft.Tables.Add();
            if (tbl is null)
                throw new InvalidOperationException("Solid Edge Tables.Add returned null.");

            try
            {
                if (!string.IsNullOrWhiteSpace(request.Title))
                {
                    dynamic title = tbl.Titles.Add();
                    title.value = request.Title.Trim();
                }

                double colWidthM = SeConstants.MmToM(request.ColumnWidthMm);
                for (int c = 0; c < colCount; c++)
                {
                    dynamic col = c == 0 ? tbl.Columns.Add(1, false) : tbl.Columns.Add(c, true);
                    col.Header = string.IsNullOrWhiteSpace(request.ColumnHeaders[c]) ? $"Col{c + 1}" : request.ColumnHeaders[c];
                    col.Width = colWidthM;
                }

                for (int r = 0; r < rowCount; r++)
                {
                    dynamic row = r == 0 ? tbl.Rows.Add(1, false) : tbl.Rows.Add(r, true);
                    var rowVals = request.Rows![r];
                    for (int c = 0; c < rowVals.Count; c++)
                        tbl.Cell(r + 1, c + 1).value = rowVals[c] ?? "";
                }

                tbl.SetOrigin(SeConstants.MmToM(request.OriginXMm), SeConstants.MmToM(request.OriginYMm));
                tbl.Update();

                int afterCount = (int)draft.Tables.Count;
                if (afterCount <= beforeCount)
                    throw new InvalidOperationException($"Tables.Add did not add a table (count remained {afterCount}).");

                int actualCols = (int)tbl.Columns.Count;
                int actualRows = (int)tbl.Rows.Count;
                if (actualCols != colCount || actualRows != rowCount)
                    throw new InvalidOperationException($"Draft table dimensions mismatch: expected {colCount}x{rowCount}, got {actualCols}x{actualRows}.");

                string tblName = ComInterop.TryGetName(tbl, $"Table_{afterCount}");
                return new OperationResult(
                    true,
                    $"Added draft table '{tblName}' ({actualCols} col(s) × {actualRows} row(s)) at ({request.OriginXMm:F1}, {request.OriginYMm:F1}) mm.",
                    tblName,
                    new { TableIndex = afterCount, ColumnCount = actualCols, RowCount = actualRows });
            }
            catch
            {
                try { tbl.Delete(); }
                catch (Exception delEx) { _logger.LogWarning(delEx, "Could not delete partially populated draft table after failure."); }
                throw;
            }
        }, ct);

    // === Tier 5: Broken-Out Sections & GD&T Annotations (Feature Control Frames, Datum Frames, Surface Finish Symbols) ===

    public Task<OperationResult> AddBrokenOutSectionAsync(BrokenOutSectionRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (request is null)
                throw new ArgumentNullException(nameof(request));
            if (request.TargetViewIndex < 1)
                throw new ArgumentOutOfRangeException(nameof(request), "TargetViewIndex must be >= 1.");
            if (request.BoundaryPointsMm is null || request.BoundaryPointsMm.Count < 3)
                throw new ArgumentException("Broken-out section requires at least 3 boundary points in sheet coordinates (mm).", nameof(request));
            if (!double.IsFinite(request.DepthMm) || request.DepthMm <= 0)
                throw new ArgumentOutOfRangeException(nameof(request), "Broken-out section DepthMm must be finite and positive.");

            for (int i = 0; i < request.BoundaryPointsMm.Count; i++)
            {
                var pt = request.BoundaryPointsMm[i];
                if (pt is null)
                    throw new ArgumentException($"Boundary point at index {i} cannot be null.", nameof(request));
                if (!double.IsFinite(pt.X) || !double.IsFinite(pt.Y))
                    throw new ArgumentOutOfRangeException(nameof(request), $"Boundary point at index {i} has non-finite coordinates.");
            }
            for (int i = 0; i < request.BoundaryPointsMm.Count; i++)
            {
                var p1 = request.BoundaryPointsMm[i];
                var p2 = request.BoundaryPointsMm[(i + 1) % request.BoundaryPointsMm.Count];
                if (double.Hypot(p2.X - p1.X, p2.Y - p1.Y) < 1e-4)
                    throw new ArgumentException($"Boundary segment {i} has zero length.", nameof(request));
            }

            dynamic draft = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(draft, "AddBrokenOutSection", SeConstants.IgDraftDocument);
            dynamic views = draft.ActiveSheet.DrawingViews;
            int viewCount = (int)views.Count;
            if (request.TargetViewIndex > viewCount)
                throw new ArgumentOutOfRangeException(nameof(request), $"TargetViewIndex {request.TargetViewIndex} is out of range (1..{viewCount}).");

            dynamic dv = views.Item(request.TargetViewIndex);
            int beforeCount = (int)dv.BrokenOutSectionProfiles.Count;

            dynamic? bosp = dv.BrokenOutSectionProfiles.Add(dv);
            if (bosp is null)
                throw new InvalidOperationException($"Solid Edge BrokenOutSectionProfiles.Add returned null for view #{request.TargetViewIndex}.");

            try
            {
                dynamic profile = bosp.Profile;
                for (int i = 0; i < request.BoundaryPointsMm.Count; i++)
                {
                    var p1 = request.BoundaryPointsMm[i];
                    var p2 = request.BoundaryPointsMm[(i + 1) % request.BoundaryPointsMm.Count];
                    profile.Lines2d.AddBy2Points(
                        SeConstants.MmToM(p1.X), SeConstants.MmToM(p1.Y),
                        SeConstants.MmToM(p2.X), SeConstants.MmToM(p2.Y));
                }

                bosp.Depth = SeConstants.MmToM(request.DepthMm);
                TryUpdateDrawingView(dv, $"AddBrokenOutSection[{request.TargetViewIndex}]", mandatory: true);

                int afterCount = (int)dv.BrokenOutSectionProfiles.Count;
                if (afterCount <= beforeCount)
                    throw new InvalidOperationException($"BrokenOutSectionProfiles.Add did not add a profile to view #{request.TargetViewIndex} (count remained {afterCount}).");

                bool isTarget = (bool)dv.IsBrokenOutSectionTarget;
                if (!isTarget)
                    throw new InvalidOperationException($"Drawing view #{request.TargetViewIndex} did not register as a broken-out section target after update.");

                double actualDepthMm = SeConstants.MToMm(Convert.ToDouble(bosp.Depth));
                if (!double.IsFinite(actualDepthMm) || actualDepthMm <= 0)
                    throw new InvalidOperationException($"BrokenOutSectionProfile read-back depth is invalid ({actualDepthMm} mm).");

                return new OperationResult(
                    true,
                    $"Added broken-out section on drawing view #{request.TargetViewIndex} ({request.BoundaryPointsMm.Count} boundary points, depth {actualDepthMm:F2} mm).",
                    $"BrokenOutSection_{afterCount}",
                    new { TargetViewIndex = request.TargetViewIndex, ProfileCount = afterCount, IsBrokenOutSectionTarget = isTarget, RequestedDepthMm = request.DepthMm, DepthMm = Math.Round(actualDepthMm, 4) });
            }
            catch
            {
                try { bosp.Delete(); }
                catch (Exception delEx) { _logger.LogWarning(delEx, "Could not delete partial BrokenOutSectionProfile after failure."); }
                throw;
            }
        }, ct);

    public Task<OperationResult> AddFeatureControlFrameAsync(FeatureControlFrameRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (request is null)
                throw new ArgumentNullException(nameof(request));
            if (string.IsNullOrWhiteSpace(request.PrimaryFrame))
                throw new ArgumentException("Feature control frame PrimaryFrame text cannot be empty.", nameof(request));
            if (!double.IsFinite(request.OriginXMm) || !double.IsFinite(request.OriginYMm))
                throw new ArgumentOutOfRangeException(nameof(request), "Origin coordinates must be finite.");
            if (request.LeaderTargetXMm.HasValue != request.LeaderTargetYMm.HasValue)
                throw new ArgumentException("Both LeaderTargetXMm and LeaderTargetYMm must be provided together.", nameof(request));
            if (request.LeaderTargetXMm.HasValue && (!double.IsFinite(request.LeaderTargetXMm.Value) || !double.IsFinite(request.LeaderTargetYMm!.Value)))
                throw new ArgumentOutOfRangeException(nameof(request), "Leader target coordinates must be finite.");

            dynamic draft = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(draft, "AddFeatureControlFrame", SeConstants.IgDraftDocument);
            dynamic sheet = draft.ActiveSheet;
            int beforeCount = (int)sheet.FeatureControlFrames.Count;

            dynamic? fcf = sheet.FeatureControlFrames.Add(
                SeConstants.MmToM(request.OriginXMm),
                SeConstants.MmToM(request.OriginYMm),
                0.0);
            if (fcf is null)
                throw new InvalidOperationException("Solid Edge FeatureControlFrames.Add returned null.");

            try
            {
                string primary = request.PrimaryFrame.Trim();
                fcf.PrimaryFrame = primary;
                if (!string.IsNullOrWhiteSpace(request.SecondaryFrame))
                    fcf.SecondaryFrame = request.SecondaryFrame.Trim();

                if (request.LeaderTargetXMm.HasValue && request.LeaderTargetYMm.HasValue)
                {
                    fcf.Leader = true;
                    fcf.AddVertex(SeConstants.MmToM(request.LeaderTargetXMm.Value), SeConstants.MmToM(request.LeaderTargetYMm.Value), 0.0);
                }

                int afterCount = (int)sheet.FeatureControlFrames.Count;
                if (afterCount <= beforeCount)
                    throw new InvalidOperationException($"FeatureControlFrames.Add did not add a frame (count remained {afterCount}).");

                string actualPrimary = ComInterop.SanitizeBstr((string?)fcf.PrimaryFrame);
                if (string.IsNullOrWhiteSpace(actualPrimary))
                    throw new InvalidOperationException("FeatureControlFrame PrimaryFrame read-back was empty.");

                string? actualSecondary = null;
                if (!string.IsNullOrWhiteSpace(request.SecondaryFrame))
                {
                    actualSecondary = ComInterop.SanitizeBstr((string?)fcf.SecondaryFrame);
                    if (string.IsNullOrWhiteSpace(actualSecondary))
                        throw new InvalidOperationException("FeatureControlFrame SecondaryFrame read-back was empty.");
                }

                string name = ComInterop.TryGetName(fcf, $"FCF_{afterCount}");
                return new OperationResult(
                    true,
                    $"Added GD&T feature control frame '{actualPrimary}' at ({request.OriginXMm:F1}, {request.OriginYMm:F1}) mm.",
                    name,
                    new { FrameIndex = afterCount, PrimaryFrame = actualPrimary, SecondaryFrame = actualSecondary, HasLeader = request.LeaderTargetXMm.HasValue });
            }
            catch
            {
                try { fcf.Delete(); }
                catch (Exception delEx) { _logger.LogWarning(delEx, "Could not delete partial FeatureControlFrame after failure."); }
                throw;
            }
        }, ct);

    public Task<OperationResult> AddDatumFrameAsync(DatumFrameRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (request is null)
                throw new ArgumentNullException(nameof(request));
            if (string.IsNullOrWhiteSpace(request.DatumText))
                throw new ArgumentException("DatumText cannot be empty.", nameof(request));
            if (!double.IsFinite(request.OriginXMm) || !double.IsFinite(request.OriginYMm))
                throw new ArgumentOutOfRangeException(nameof(request), "Origin coordinates must be finite.");
            if (request.LeaderTargetXMm.HasValue != request.LeaderTargetYMm.HasValue)
                throw new ArgumentException("Both LeaderTargetXMm and LeaderTargetYMm must be provided together.", nameof(request));
            if (request.LeaderTargetXMm.HasValue && (!double.IsFinite(request.LeaderTargetXMm.Value) || !double.IsFinite(request.LeaderTargetYMm!.Value)))
                throw new ArgumentOutOfRangeException(nameof(request), "Leader target coordinates must be finite.");

            dynamic draft = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(draft, "AddDatumFrame", SeConstants.IgDraftDocument);
            dynamic sheet = draft.ActiveSheet;
            int beforeCount = (int)sheet.DatumFrames.Count;

            dynamic? df = sheet.DatumFrames.Add(
                SeConstants.MmToM(request.OriginXMm),
                SeConstants.MmToM(request.OriginYMm),
                0.0);
            if (df is null)
                throw new InvalidOperationException("Solid Edge DatumFrames.Add returned null.");

            try
            {
                string datum = request.DatumText.Trim();
                df.Datum = datum;
                if (request.LeaderTargetXMm.HasValue && request.LeaderTargetYMm.HasValue)
                {
                    df.Leader = true;
                    df.AddVertex(SeConstants.MmToM(request.LeaderTargetXMm.Value), SeConstants.MmToM(request.LeaderTargetYMm.Value), 0.0);
                }

                int afterCount = (int)sheet.DatumFrames.Count;
                if (afterCount <= beforeCount)
                    throw new InvalidOperationException($"DatumFrames.Add did not add a datum frame (count remained {afterCount}).");

                string actualDatum = ComInterop.SanitizeBstr((string?)df.Datum);
                if (!string.Equals(actualDatum, datum, StringComparison.Ordinal))
                    throw new InvalidOperationException($"DatumFrame text read-back mismatch: expected '{datum}', got '{actualDatum}'.");

                return new OperationResult(
                    true,
                    $"Added datum frame '{actualDatum}' at ({request.OriginXMm:F1}, {request.OriginYMm:F1}) mm.",
                    $"DatumFrame_{afterCount}",
                    new { DatumFrameIndex = afterCount, Datum = actualDatum, HasLeader = request.LeaderTargetXMm.HasValue });
            }
            catch
            {
                try { df.Delete(); }
                catch (Exception delEx) { _logger.LogWarning(delEx, "Could not delete partial DatumFrame after failure."); }
                throw;
            }
        }, ct);

    public Task<OperationResult> AddSurfaceFinishSymbolAsync(SurfaceFinishSymbolRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (request is null)
                throw new ArgumentNullException(nameof(request));
            if (string.IsNullOrWhiteSpace(request.RoughnessValue))
                throw new ArgumentException("RoughnessValue cannot be empty.", nameof(request));
            if (!double.IsFinite(request.OriginXMm) || !double.IsFinite(request.OriginYMm))
                throw new ArgumentOutOfRangeException(nameof(request), "Origin coordinates must be finite.");
            if (!Enum.IsDefined(request.SymbolType))
                throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported SurfaceFinishType '{request.SymbolType}'.");
            if (!Enum.IsDefined(request.LaySymbol))
                throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported SurfaceLayType '{request.LaySymbol}'.");

            dynamic draft = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(draft, "AddSurfaceFinishSymbol", SeConstants.IgDraftDocument);
            dynamic sheet = draft.ActiveSheet;
            int beforeCount = (int)sheet.SurfaceFinishSymbols.Count;

            double xM = SeConstants.MmToM(request.OriginXMm);
            double yM = SeConstants.MmToM(request.OriginYMm);
            dynamic anchorLine = sheet.Lines2d.AddBy2Points(xM - 0.00025, yM, xM + 0.00025, yM);
            dynamic? sfs = null;

            try
            {
                sfs = sheet.SurfaceFinishSymbols.AddByTerminator(anchorLine, xM, yM, 0.0, false);
                if (sfs is null)
                    throw new InvalidOperationException("Solid Edge SurfaceFinishSymbols.AddByTerminator returned null.");

                int symConst = request.SymbolType switch
                {
                    SurfaceFinishType.Basic => SeConstants.IgDimSurfaceFinishBasic,
                    SurfaceFinishType.Machined => SeConstants.IgDimSurfaceFinishMachined,
                    SurfaceFinishType.NoMaterialRemoval => SeConstants.IgDimSurfaceFinishNoMaterialRemoval,
                    _ => throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported SurfaceFinishType '{request.SymbolType}'.")
                };

                int layConst = request.LaySymbol switch
                {
                    SurfaceLayType.None => SeConstants.IgDimSurfaceFinishLayNone,
                    SurfaceLayType.Perpendicular => SeConstants.IgDimSurfaceFinishLayPerpendicular,
                    SurfaceLayType.Parallel => SeConstants.IgDimSurfaceFinishLayHzParallel,
                    SurfaceLayType.Crossed => SeConstants.IgDimSurfaceFinishLayCrossed,
                    SurfaceLayType.Circular => SeConstants.IgDimSurfaceFinishLayCircular,
                    SurfaceLayType.Radial => SeConstants.IgDimSurfaceFinishLayRadial,
                    SurfaceLayType.Particulate => SeConstants.IgDimSurfaceFinishLayParticulate,
                    SurfaceLayType.Multi => SeConstants.IgDimSurfaceFinishLayMulti,
                    _ => throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported SurfaceLayType '{request.LaySymbol}'.")
                };

                string roughness = request.RoughnessValue.Trim();
                sfs.SurfaceFinishSymbol = symConst;
                sfs.RoughnessValue = roughness;
                sfs.SurfaceLaySymbol = layConst;
                sfs.AllAround = request.AllAround;
                if (!string.IsNullOrWhiteSpace(request.ProductionMethod))
                    sfs.ProductionMethod = request.ProductionMethod.Trim();

                int afterCount = (int)sheet.SurfaceFinishSymbols.Count;
                if (afterCount <= beforeCount)
                    throw new InvalidOperationException($"SurfaceFinishSymbols.AddByTerminator did not add a symbol (count remained {afterCount}).");

                string actualRoughness = ComInterop.SanitizeBstr((string?)sfs.RoughnessValue);
                if (!string.Equals(actualRoughness, roughness, StringComparison.Ordinal))
                    throw new InvalidOperationException($"SurfaceFinishSymbol RoughnessValue read-back mismatch: expected '{roughness}', got '{actualRoughness}'.");

                string? actualMethod = null;
                if (!string.IsNullOrWhiteSpace(request.ProductionMethod))
                    actualMethod = ComInterop.SanitizeBstr((string?)sfs.ProductionMethod);
                bool actualAllAround = (bool)sfs.AllAround;

                return new OperationResult(
                    true,
                    $"Added {request.SymbolType} surface finish symbol ('{actualRoughness}') at ({request.OriginXMm:F1}, {request.OriginYMm:F1}) mm.",
                    $"SurfaceFinish_{afterCount}",
                    new
                    {
                        SymbolIndex = afterCount,
                        SymbolType = request.SymbolType.ToString(),
                        RoughnessValue = actualRoughness,
                        LaySymbol = request.LaySymbol.ToString(),
                        ProductionMethod = actualMethod,
                        AllAround = actualAllAround
                    });
            }
            catch
            {
                if (sfs is not null)
                {
                    try { sfs.Delete(); }
                    catch (Exception delEx) { _logger.LogWarning(delEx, "Could not delete partial SurfaceFinishSymbol after failure."); }
                }
                try { anchorLine.Delete(); }
                catch (Exception delEx) { _logger.LogDebug(delEx, "Could not delete anchor line after SurfaceFinishSymbol failure."); }
                throw;
            }
        }, ct);

    private static List<DraftSheetInfo> EnumerateWorkingSheets(dynamic draft, ILogger logger)
    {
        dynamic sheets = draft.Sheets;
        string activeName = "";
        try { activeName = ComInterop.TryGetName(draft.ActiveSheet, ""); }
        catch (Exception ex) { logger.LogDebug(ex, "Could not read ActiveSheet name."); }

        int total = (int)sheets.Count;
        var list = new List<DraftSheetInfo>();
        int workingIdx = 0;
        for (int i = 1; i <= total; i++)
        {
            dynamic sh = sheets.Item(i);
            int secType = -1;
            try { secType = Convert.ToInt32(sh.SectionType); }
            catch (Exception ex) { logger.LogDebug(ex, "Could not read Sheet.SectionType for sheet #{Index}.", i); }
            if (secType != SeConstants.IgWorkingSection)
                continue;

            workingIdx++;
            string name = ComInterop.TryGetName(sh, $"Sheet{workingIdx}");
            int viewCount = 0;
            try { viewCount = (int)sh.DrawingViews.Count; }
            catch (Exception ex) { logger.LogDebug(ex, "Could not read DrawingViews.Count on sheet '{Name}'.", name); }
            bool isActive = string.Equals(name, activeName, StringComparison.OrdinalIgnoreCase);
            list.Add(new DraftSheetInfo(workingIdx, name, isActive, viewCount));
        }
        return list;
    }

    private static dynamic ResolveWorkingSheet(dynamic draft, string nameOrIndex, ILogger logger)
    {
        dynamic sheets = draft.Sheets;
        int total = (int)sheets.Count;
        var workingSheets = new List<dynamic>();
        for (int i = 1; i <= total; i++)
        {
            dynamic sh = sheets.Item(i);
            int secType = -1;
            try { secType = Convert.ToInt32(sh.SectionType); }
            catch (Exception ex) { logger.LogDebug(ex, "Could not read Sheet.SectionType for sheet #{Index}.", i); }
            if (secType == SeConstants.IgWorkingSection)
                workingSheets.Add(sh);
        }

        string trimmed = nameOrIndex.Trim();
        if (int.TryParse(trimmed, out int idx))
        {
            if (idx < 1 || idx > workingSheets.Count)
                throw new ArgumentOutOfRangeException(nameof(nameOrIndex), $"Working sheet index {idx} is out of range (1..{workingSheets.Count}).");
            return workingSheets[idx - 1];
        }

        foreach (dynamic sh in workingSheets)
        {
            string n = ComInterop.TryGetName(sh, "");
            if (string.Equals(n, trimmed, StringComparison.OrdinalIgnoreCase))
                return sh;
        }

        throw new KeyNotFoundException($"Working draft sheet '{trimmed}' not found.");
    }

    private void TryUpdateDrawingView(dynamic dv, string context, bool mandatory)
    {
        try
        {
            dv.Update();
        }
        catch (Exception ex)
        {
            if (mandatory)
                throw new InvalidOperationException($"Failed to update DrawingView ({context}): {ex.Message}", ex);
            _logger.LogDebug(ex, "Could not update DrawingView ({Context}).", context);
        }
    }
}
