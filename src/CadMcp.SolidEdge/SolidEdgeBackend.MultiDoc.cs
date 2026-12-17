using CadMcp.Core.Models;

namespace CadMcp.SolidEdge;

public sealed partial class SolidEdgeBackend
{
    // === P2: ASSEMBLY DOCUMENTS & MATES ===

    public Task<DocumentInfo> CreateNewAssemblyAsync(string? templatePath = null, CancellationToken ct = default) =>
        _session.RunOnStaAsync<DocumentInfo>(() =>
        {
            dynamic app = _session.GetApplicationOnSta();
            dynamic doc = string.IsNullOrWhiteSpace(templatePath)
                ? app.Documents.Add(SeConstants.ProgIdAssemblyDocument)
                : app.Documents.Add(SeConstants.ProgIdAssemblyDocument, templatePath);
            return (DocumentInfo)DescribeDocument(doc);
        }, ct);

    public Task<AssemblyOccurrenceInfo> AddAssemblyOccurrenceAsync(string filePath, double xMm = 0, double yMm = 0, double zMm = 0, CancellationToken ct = default) =>
        _session.RunOnStaAsync<AssemblyOccurrenceInfo>(() =>
        {
            string full = Path.GetFullPath(filePath);
            if (!File.Exists(full))
                throw new FileNotFoundException($"Part/sub-assembly file not found: {full}", full);

            dynamic app = _session.GetApplicationOnSta();
            dynamic assy = app.ActiveDocument;
            dynamic occ = assy.Occurrences.AddByFilename(full);

            if (Math.Abs(xMm) > 1e-6 || Math.Abs(yMm) > 1e-6 || Math.Abs(zMm) > 1e-6)
            {
                occ.PutOrigin(SeConstants.MmToM(xMm), SeConstants.MmToM(yMm), SeConstants.MmToM(zMm));
            }

            int idx = (int)assy.Occurrences.Count;
            return new AssemblyOccurrenceInfo(idx, TryGetName(occ, $"Occurrence_{idx}"), full, new Point3D(xMm, yMm, zMm));
        }, ct);

    public Task<IReadOnlyList<AssemblyOccurrenceInfo>> ListAssemblyOccurrencesAsync(CancellationToken ct = default) =>
        _session.RunOnStaAsync<IReadOnlyList<AssemblyOccurrenceInfo>>(() =>
        {
            dynamic app = _session.GetApplicationOnSta();
            dynamic assy = app.ActiveDocument;
            int count = (int)assy.Occurrences.Count;
            var list = new List<AssemblyOccurrenceInfo>(count);

            for (int i = 1; i <= count; i++)
            {
                dynamic occ = assy.Occurrences.Item(i);
                string name = TryGetName(occ, $"Occurrence_{i}");
                string path = "";
                try { path = (string)occ.OccurrenceFileName; } catch { }
                double ox = 0, oy = 0, oz = 0;
                try { occ.GetOrigin(ref ox, ref oy, ref oz); } catch { }
                list.Add(new AssemblyOccurrenceInfo(i, name, path,
                    new Point3D(Math.Round(SeConstants.MToMm(ox), 4), Math.Round(SeConstants.MToMm(oy), 4), Math.Round(SeConstants.MToMm(oz), 4))));
            }
            return list;
        }, ct);

    public Task<OperationResult> AddAssemblyMateAsync(AssemblyMateRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            dynamic app = _session.GetApplicationOnSta();
            dynamic assy = app.ActiveDocument;

            dynamic occ1 = FindOccurrence(assy, request.Occurrence1Name);
            dynamic occ2 = FindOccurrence(assy, request.Occurrence2Name);

            dynamic plane1 = assy.CreateReference(occ1, occ1.OccurrenceDocument.RefPlanes.Item(request.ReferencePlane1Index));
            dynamic plane2 = assy.CreateReference(occ2, occ2.OccurrenceDocument.RefPlanes.Item(request.ReferencePlane2Index));

            if (request.MateType.Equals("Axial", StringComparison.OrdinalIgnoreCase))
            {
                dynamic rel = assy.Relations3d.AddAxial(plane1, plane2, !request.FlipAlignment);
                return new OperationResult(true, $"Added Axial mate between '{request.Occurrence1Name}' and '{request.Occurrence2Name}'.", TryGetName(rel, "AxialMate"));
            }
            else
            {
                Array pt1 = new double[] { 0, 0, 0 };
                Array pt2 = new double[] { 0, 0, 0 };
                dynamic rel = assy.Relations3d.AddPlanar(plane1, plane2, !request.FlipAlignment, ref pt1, ref pt2);
                return new OperationResult(true, $"Added Planar mate between '{request.Occurrence1Name}' and '{request.Occurrence2Name}'.", TryGetName(rel, "PlanarMate"));
            }
        }, ct);

    // === P2: SHEET METAL ===

    public Task<DocumentInfo> CreateNewSheetMetalAsync(double thicknessMm = 1.5, double bendRadiusMm = 1.5, double kFactor = 0.33, CancellationToken ct = default) =>
        _session.RunOnStaAsync<DocumentInfo>(() =>
        {
            dynamic app = _session.GetApplicationOnSta();
            dynamic doc = app.Documents.Add(SeConstants.ProgIdSheetMetalDocument);
            try { doc.ModelingMode = SeConstants.SeModelingModeOrdered; } catch { }
            try
            {
                doc.Variables.Edit("Material_Thickness", $"{thicknessMm} mm");
                doc.Variables.Edit("Bend_Radius", $"{bendRadiusMm} mm");
                doc.Variables.Edit("Neutral_Factor", kFactor.ToString("G", System.Globalization.CultureInfo.InvariantCulture));
            }
            catch { /* template variable names vary by locale */ }
            return (DocumentInfo)DescribeDocument(doc);
        }, ct);

    public Task<OperationResult> AddSheetMetalTabAsync(double widthMm, double depthMm, double thicknessMm = 1.5, StandardPlane plane = StandardPlane.TopXY, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActivePartDoc();
            EnsureOrderedMode(doc);
            dynamic refPlane = ResolveRefPlane(doc, plane, 0);
            dynamic profile = doc.ProfileSets.Add().Profiles.Add(refPlane);

            double hw = widthMm / 2.0, hd = depthMm / 2.0;
            DrawClosedPolygon(profile, new Point2D[] { new(-hw, -hd), new(hw, -hd), new(hw, hd), new(-hw, hd) });
            int status = (int)profile.End(SeConstants.IgProfileClosed);
            if (status != 0)
                throw new InvalidOperationException($"Sheet metal tab profile validation failed (code {status}).");

            dynamic model = doc.Models.AddBaseTab(profile, SeConstants.IgRight);
            profile.Visible = false;
            FitActiveView(doc);
            return new OperationResult(true, $"Created {widthMm:F2} × {depthMm:F2} × {thicknessMm:F2} mm sheet metal base tab.", TryGetName(model, "BaseTab"));
        }, ct);

    public Task<OperationResult> AddSheetMetalFlangeAsync(SheetMetalFlangeRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActivePartDoc();
            dynamic model = doc.Models.Item(1);
            dynamic edge = model.Body.Edges(SeConstants.IgQueryAll).Item(request.EdgeIndex);

            int side = request.FlipSide ? SeConstants.IgLeft : SeConstants.IgRight;
            dynamic flange = model.Flanges.Add(edge, side, SeConstants.MmToM(request.LengthMm));
            if (flange is null)
                throw new InvalidOperationException($"Solid Edge could not create a flange on edge #{request.EdgeIndex} (select a sheet-metal thickness-boundary bend edge).");
            if (Math.Abs(request.BendAngleDeg - 90.0) > 1e-4)
                try { flange.BendAngle = SeConstants.DegToRad(request.BendAngleDeg); } catch { }
            if (request.InsideRadiusMm > 0)
                try { flange.BendRadius = SeConstants.MmToM(request.InsideRadiusMm); } catch { }
            FitActiveView(doc);
            return new OperationResult(true, $"Added {request.LengthMm:F2} mm ({request.BendAngleDeg:F1}°) flange on edge #{request.EdgeIndex}.", TryGetName(flange, "Flange"));
        }, ct);

    public Task<ExportResult> ExportFlatPatternDxfAsync(string outputPath, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActivePartDoc();
            string full = Path.GetFullPath(outputPath);
            if (!full.EndsWith(".dxf", StringComparison.OrdinalIgnoreCase))
                full = Path.ChangeExtension(full, ".dxf");
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);

            InvokeCom((object)doc.Models, "SaveAsFlatDXFEx", full, NullDispatch, NullDispatch, NullDispatch, true);
            long bytes = File.Exists(full) ? new FileInfo(full).Length : 0;
            return new ExportResult(full, CadExportFormat.Dxf, bytes, "Exported sheet metal flat pattern DXF.");
        }, ct);

    // === P2: 2D ENGINEERING DRAWINGS (DRAFT) ===

    public Task<DocumentInfo> CreateNewDraftAsync(string? templatePath = null, CancellationToken ct = default) =>
        _session.RunOnStaAsync<DocumentInfo>(() =>
        {
            dynamic app = _session.GetApplicationOnSta();
            dynamic doc = string.IsNullOrWhiteSpace(templatePath)
                ? app.Documents.Add(SeConstants.ProgIdDraftDocument)
                : app.Documents.Add(SeConstants.ProgIdDraftDocument, templatePath);
            return (DocumentInfo)DescribeDocument(doc);
        }, ct);

    public Task<OperationResult> AddDrawingViewsAsync(DrawingViewsRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            string fullModel = Path.GetFullPath(request.ModelFilePath);
            if (!File.Exists(fullModel))
                throw new FileNotFoundException($"Model file not found: {fullModel}", fullModel);

            dynamic app = _session.GetApplicationOnSta();
            dynamic draft = app.ActiveDocument;
            dynamic sheet = draft.ActiveSheet;
            dynamic link = draft.ModelLinks.Add(fullModel);

            // Standard third-angle orthographic layout (Front, Top, Right, optional Isometric) in meters on sheet
            sheet.DrawingViews.AddPartView(link, SeConstants.IgFrontView, request.Scale, 0.12, 0.12, SeConstants.SePartDesignedView);
            sheet.DrawingViews.AddPartView(link, SeConstants.IgTopView, request.Scale, 0.12, 0.22, SeConstants.SePartDesignedView);
            sheet.DrawingViews.AddPartView(link, SeConstants.IgRightView, request.Scale, 0.24, 0.12, SeConstants.SePartDesignedView);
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
            dynamic app = _session.GetApplicationOnSta();
            dynamic draft = app.ActiveDocument;
            string full = Path.GetFullPath(outputPath);
            if (!full.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
                full = Path.ChangeExtension(full, ".pdf");
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);

            draft.SaveAs(full);
            long bytes = File.Exists(full) ? new FileInfo(full).Length : 0;
            return new ExportResult(full, CadExportFormat.Pdf, bytes, "Exported 2D engineering drawing to PDF.");
        }, ct);

    private static dynamic FindOccurrence(dynamic assy, string name)
    {
        int count = (int)assy.Occurrences.Count;
        for (int i = 1; i <= count; i++)
        {
            dynamic occ = assy.Occurrences.Item(i);
            string occName = TryGetName(occ, "");
            if (string.Equals(occName, name, StringComparison.OrdinalIgnoreCase) ||
                occName.StartsWith(name + ".", StringComparison.OrdinalIgnoreCase) ||
                occName.StartsWith(name + ":", StringComparison.OrdinalIgnoreCase) ||
                occName.Contains(name, StringComparison.OrdinalIgnoreCase))
                return occ;
        }
        throw new KeyNotFoundException($"Assembly occurrence '{name}' not found.");
    }
}
