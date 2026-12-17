using CadMcp.Core.Models;
using CadMcp.SolidEdge.Interop;
using CadMcp.SolidEdge.Resolution;
using CadMcp.SolidEdge.Sketching;

namespace CadMcp.SolidEdge;

public sealed partial class SolidEdgeBackend
{
    public Task<DocumentInfo> CreateNewSheetMetalAsync(double thicknessMm = 1.5, double bendRadiusMm = 1.5, double kFactor = 0.33, CancellationToken ct = default) =>
        _session.RunOnStaAsync<DocumentInfo>(() =>
        {
            dynamic app = _session.GetApplicationOnSta();
            dynamic doc = app.Documents.Add(SeConstants.ProgIdSheetMetalDocument);
            ReferenceResolver.EnsureOrderedMode(doc);
            try
            {
                doc.Variables.Edit("Material_Thickness", $"{thicknessMm} mm");
                doc.Variables.Edit("Bend_Radius", $"{bendRadiusMm} mm");
                doc.Variables.Edit("Neutral_Factor", kFactor.ToString("G", System.Globalization.CultureInfo.InvariantCulture));
            }
            catch { /* template variable names vary by locale */ }
            return DescribeDocument(doc);
        }, ct);

    public Task<OperationResult> AddSheetMetalTabAsync(double widthMm, double depthMm, double thicknessMm = 1.5, StandardPlane plane = StandardPlane.TopXY, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActiveDoc();
            ReferenceResolver.EnsureOrderedMode(doc);
            dynamic refPlane = ReferenceResolver.ResolveRefPlane(doc, plane, 0);

            var built = SketchProfileBuilder.Begin(doc, refPlane, _logger)
                .AddRectangle(0, 0, widthMm, depthMm)
                .CompleteClosed("SheetMetalBaseTab");

            dynamic model = doc.Models.AddBaseTab(built.Profile, SeConstants.IgRight);
            built.Hide();
            ReferenceResolver.FitActiveView(doc);
            return new OperationResult(true, $"Created {widthMm:F2} × {depthMm:F2} × {thicknessMm:F2} mm sheet metal base tab.", ComInterop.TryGetName(model, "BaseTab"));
        }, ct);

    public Task<OperationResult> AddSheetMetalFlangeAsync(SheetMetalFlangeRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActiveDoc();
            dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);
            dynamic edge = model.Body.Edges(SeConstants.IgQueryAll).Item(request.EdgeIndex);

            int side = request.FlipSide ? SeConstants.IgLeft : SeConstants.IgRight;
            dynamic flange = model.Flanges.Add(edge, side, SeConstants.MmToM(request.LengthMm));
            if (flange is null)
                throw new InvalidOperationException($"Solid Edge could not create a flange on edge #{request.EdgeIndex} (select a sheet-metal thickness-boundary bend edge).");

            if (Math.Abs(request.BendAngleDeg - 90.0) > 1e-4)
                ComInterop.TrySetProperty((object)flange, "BendAngle", SeConstants.DegToRad(request.BendAngleDeg));
            if (request.InsideRadiusMm > 0)
                ComInterop.TrySetProperty((object)flange, "BendRadius", SeConstants.MmToM(request.InsideRadiusMm));

            ReferenceResolver.FitActiveView(doc);
            return new OperationResult(true, $"Added {request.LengthMm:F2} mm ({request.BendAngleDeg:F1}°) flange on edge #{request.EdgeIndex}.", ComInterop.TryGetName(flange, "Flange"));
        }, ct);

    public Task<ExportResult> ExportFlatPatternDxfAsync(string outputPath, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActiveDoc();
            string full = Path.GetFullPath(outputPath);
            if (!full.EndsWith(".dxf", StringComparison.OrdinalIgnoreCase))
                full = Path.ChangeExtension(full, ".dxf");
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);

            ComInterop.Invoke((object)doc.Models, "SaveAsFlatDXFEx", _logger, full, ComInterop.NullDispatch, ComInterop.NullDispatch, ComInterop.NullDispatch, true);
            long bytes = File.Exists(full) ? new FileInfo(full).Length : 0;
            return new ExportResult(full, CadExportFormat.Dxf, bytes, "Exported sheet metal flat pattern DXF.");
        }, ct);
}
