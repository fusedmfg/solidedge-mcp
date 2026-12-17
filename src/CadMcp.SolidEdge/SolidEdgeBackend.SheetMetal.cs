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
            if (thicknessMm <= 0)
                throw new ArgumentOutOfRangeException(nameof(thicknessMm), "Sheet metal thickness must be positive.");
            if (bendRadiusMm <= 0)
                throw new ArgumentOutOfRangeException(nameof(bendRadiusMm), "Bend radius must be positive.");

            dynamic app = _session.GetApplicationOnSta();
            dynamic doc = app.Documents.Add(SeConstants.ProgIdSheetMetalDocument);
            doc.ModelingMode = SeConstants.SeModelingModeSynchronous;
            doc.SetGlobalParameter(SeConstants.SeSheetMetalGlobalMaterialThickness, SeConstants.MmToM(thicknessMm));
            doc.SetGlobalParameter(SeConstants.SeSheetMetalGlobalBendRadius, SeConstants.MmToM(bendRadiusMm));
            doc.SetGlobalParameter(SeConstants.SeSheetMetalGlobalNeutralFactor, kFactor);
            _pendingNewBody = false;
            return DescribeDocument(doc);
        }, ct);

    public Task<OperationResult> AddSheetMetalTabAsync(double widthMm, double depthMm, double thicknessMm = 1.5, PlaneReference plane = default, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (thicknessMm <= 0)
                throw new ArgumentOutOfRangeException(nameof(thicknessMm), "Sheet metal thickness must be positive.");

            dynamic doc = GetActiveDoc();
            doc.ModelingMode = SeConstants.SeModelingModeSynchronous;
            doc.SetGlobalParameter(SeConstants.SeSheetMetalGlobalMaterialThickness, SeConstants.MmToM(thicknessMm));

            dynamic refPlane = ReferenceResolver.ResolveRefPlane(doc, plane, 0);

            var built = SketchProfileBuilder.Begin(doc, refPlane, _logger)
                .AddRectangle(0, 0, widthMm, depthMm)
                .CompleteClosed("SheetMetalBaseTab");

            dynamic model = doc.Models.AddBaseTab(built.Profile, SeConstants.IgRight);
            ReferenceResolver.ValidateBaseModel(model, "BaseTab");
            built.Hide();
            ReferenceResolver.FitActiveView(doc);
            return new OperationResult(true, $"Created {widthMm:F2} × {depthMm:F2} × {thicknessMm:F2} mm sheet metal base tab.", ComInterop.TryGetName(model, "BaseTab"));
        }, ct);

    public Task<OperationResult> AddSheetMetalFlangeAsync(SheetMetalFlangeRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActiveDoc();
            dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);
            dynamic allEdges = model.Body.Edges(SeConstants.IgQueryAll);
            int edgeCount = (int)allEdges.Count;
            if (request.EdgeIndex < 1 || request.EdgeIndex > edgeCount)
                throw new ArgumentOutOfRangeException(nameof(request), $"Edge index {request.EdgeIndex} is out of range (1..{edgeCount}).");
            dynamic edge = allEdges.Item(request.EdgeIndex);

            double signedLenM = SeConstants.MmToM(request.FlipSide ? -request.LengthMm : request.LengthMm);
            object insideRadiusArg = request.InsideRadiusMm > 0 ? SeConstants.MmToM(request.InsideRadiusMm) : Type.Missing;
            dynamic? flange = ComInterop.Invoke((object)model.Flanges, "AddSync", _logger,
                (object)edge,
                signedLenM,
                Type.Missing,
                insideRadiusArg,
                Type.Missing, Type.Missing, Type.Missing, Type.Missing, Type.Missing, Type.Missing, Type.Missing,
                SeConstants.DegToRad(request.BendAngleDeg));
            if (flange is null)
                throw new InvalidOperationException($"Solid Edge could not create a flange on edge #{request.EdgeIndex} (select a sheet-metal thickness-boundary bend edge).");

            ReferenceResolver.ValidateFeatureStatus(flange, "Flange");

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
            long bytes = ReferenceResolver.EnsureNonEmptyFile(full, "ExportFlatPatternDxf");
            return new ExportResult(full, CadExportFormat.Dxf, bytes, "Exported sheet metal flat pattern DXF.");
        }, ct);
}
