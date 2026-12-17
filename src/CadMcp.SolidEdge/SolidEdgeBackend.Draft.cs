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
            _pendingNewBody = false;
            return DescribeDocument(doc);
        }, ct);

    public Task<OperationResult> AddDrawingViewsAsync(DrawingViewsRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (request.Scale <= 0)
                throw new ArgumentOutOfRangeException(nameof(request), "Drawing view scale must be positive.");

            string fullModel = Path.GetFullPath(request.ModelFilePath);
            if (!File.Exists(fullModel))
                throw new FileNotFoundException($"3D model file not found for drawing views: {fullModel}", fullModel);

            dynamic draft = GetActiveDoc();
            dynamic sheet = draft.ActiveSheet;
            dynamic link = draft.ModelLinks.Add(fullModel);
            bool isAssembly = Path.GetExtension(fullModel).Equals(".asm", StringComparison.OrdinalIgnoreCase);

            void PlaceView(int orientation, double x, double y)
            {
                if (isAssembly)
                    sheet.DrawingViews.AddAssemblyView(link, orientation, request.Scale, x, y, SeConstants.SeAssemblyDesignedView);
                else
                    sheet.DrawingViews.AddPartView(link, orientation, request.Scale, x, y, SeConstants.SePartDesignedView);
            }

            PlaceView(SeConstants.IgFrontView, 0.12, 0.12);
            PlaceView(SeConstants.IgTopView, 0.12, 0.22);
            PlaceView(SeConstants.IgRightView, 0.26, 0.12);

            int viewCount = 3;
            if (request.IncludeIsometric)
            {
                PlaceView(SeConstants.IgTopFrontRightView, 0.26, 0.22);
                viewCount = 4;
            }
            return new OperationResult(true, $"Placed {viewCount} drawing views for '{Path.GetFileName(fullModel)}' at scale {request.Scale}:1.");
        }, ct);

    public Task<ExportResult> ExportDrawingPdfAsync(string outputPath, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            dynamic draft = GetActiveDoc();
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
            dynamic views = draft.ActiveSheet.DrawingViews;
            int count = (int)views.Count;
            var list = new List<DrawingViewInfo>(count);

            for (int i = 1; i <= count; i++)
            {
                dynamic dv = views.Item(i);
                try { dv.Update(); } catch (Exception ex) { _logger.LogDebug(ex, "Could not update DrawingView #{Index}.", i); }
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
            dynamic draft = GetActiveDoc();
            dynamic sheet = draft.ActiveSheet;
            dynamic views = sheet.DrawingViews;
            int viewCount = (int)views.Count;
            if (viewIndex < 1 || viewIndex > viewCount)
                throw new ArgumentOutOfRangeException(nameof(viewIndex), $"View index {viewIndex} is out of range (1..{viewCount}).");

            dynamic dv = views.Item(viewIndex);
            dv.Update();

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
            dynamic views = draft.ActiveSheet.DrawingViews;
            int viewCount = (int)views.Count;
            if (viewIndex < 1 || viewIndex > viewCount)
                throw new ArgumentOutOfRangeException(nameof(viewIndex), $"View index {viewIndex} is out of range (1..{viewCount}).");

            dynamic dv = views.Item(viewIndex);
            dv.Update();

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
            dynamic sheet = draft.ActiveSheet;
            int views = (int)sheet.DrawingViews.Count;
            int dims = (int)sheet.Dimensions.Count;
            int balloons = (int)sheet.Balloons.Count;
            int partsLists = (int)draft.PartsLists.Count;
            return new DraftAnnotationsSummary(views, dims, balloons, partsLists);
        }, ct);
}
