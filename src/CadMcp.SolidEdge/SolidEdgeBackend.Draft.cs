using CadMcp.Core.Models;
using CadMcp.SolidEdge.Resolution;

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
}
