using CadMcp.Core.Models;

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
            return DescribeDocument(doc);
        }, ct);

    public Task<OperationResult> AddDrawingViewsAsync(DrawingViewsRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            string fullModel = Path.GetFullPath(request.ModelFilePath);
            if (!File.Exists(fullModel))
                throw new FileNotFoundException($"3D model file not found for drawing views: {fullModel}", fullModel);

            dynamic draft = GetActiveDoc();
            dynamic sheet = draft.ActiveSheet;
            dynamic link = draft.ModelLinks.Add(fullModel);

            sheet.DrawingViews.AddPartView(link, SeConstants.IgFrontView, request.Scale, 0.12, 0.12, SeConstants.SePartDesignedView);
            sheet.DrawingViews.AddPartView(link, SeConstants.IgTopView, request.Scale, 0.12, 0.22, SeConstants.SePartDesignedView);
            sheet.DrawingViews.AddPartView(link, SeConstants.IgRightView, request.Scale, 0.26, 0.12, SeConstants.SePartDesignedView);

            int viewCount = 3;
            if (request.IncludeIsometric)
            {
                sheet.DrawingViews.AddPartView(link, SeConstants.IgTopFrontRightView, request.Scale, 0.26, 0.22, SeConstants.SePartDesignedView);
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
            long bytes = File.Exists(full) ? new FileInfo(full).Length : 0;
            return new ExportResult(full, CadExportFormat.Pdf, bytes, "Exported 2D engineering drawing to PDF.");
        }, ct);
}
