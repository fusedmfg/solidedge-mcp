using CadMcp.Core.Models;
using CadMcp.SolidEdge.Interop;
using CadMcp.SolidEdge.Resolution;
using CadMcp.SolidEdge.Sketching;
using Microsoft.Extensions.Logging;

namespace CadMcp.SolidEdge;

public sealed partial class SolidEdgeBackend
{
    public Task<DocumentInfo> CreateNewSheetMetalAsync(double thicknessMm = 1.5, double bendRadiusMm = 1.5, double kFactor = 0.33, CancellationToken ct = default) =>
        _session.RunOnStaAsync<DocumentInfo>(() =>
        {
            if (!double.IsFinite(thicknessMm) || thicknessMm <= 0)
                throw new ArgumentOutOfRangeException(nameof(thicknessMm), "Sheet metal thickness must be a finite positive number.");
            if (!double.IsFinite(bendRadiusMm) || bendRadiusMm <= 0)
                throw new ArgumentOutOfRangeException(nameof(bendRadiusMm), "Bend radius must be a finite positive number.");
            if (!double.IsFinite(kFactor) || kFactor <= 0 || kFactor > 1.0)
                throw new ArgumentOutOfRangeException(nameof(kFactor), "K-factor must be a finite number in (0, 1].");

            dynamic app = _session.GetApplicationOnSta();
            dynamic doc = app.Documents.Add(SeConstants.ProgIdSheetMetalDocument);
            doc.ModelingMode = SeConstants.SeModelingModeSynchronous;
            doc.SetGlobalParameter(SeConstants.SeSheetMetalGlobalMaterialThickness, SeConstants.MmToM(thicknessMm));
            doc.SetGlobalParameter(SeConstants.SeSheetMetalGlobalBendRadius, SeConstants.MmToM(bendRadiusMm));
            doc.SetGlobalParameter(SeConstants.SeSheetMetalGlobalNeutralFactor, kFactor);
            ClearPendingNewBody(doc);
            TrackOwnedDocument(doc);
            return DescribeDocument(doc);
        }, ct);

    public Task<OperationResult> AddSheetMetalTabAsync(double widthMm, double depthMm, double thicknessMm = 1.5, PlaneReference plane = default, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (!double.IsFinite(widthMm) || widthMm <= 0)
                throw new ArgumentOutOfRangeException(nameof(widthMm), "Sheet metal tab width must be a finite positive number.");
            if (!double.IsFinite(depthMm) || depthMm <= 0)
                throw new ArgumentOutOfRangeException(nameof(depthMm), "Sheet metal tab depth must be a finite positive number.");
            if (!double.IsFinite(thicknessMm) || thicknessMm <= 0)
                throw new ArgumentOutOfRangeException(nameof(thicknessMm), "Sheet metal thickness must be a finite positive number.");

            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "AddSheetMetalTab", SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            if ((int)doc.Models.Count > 0 && !IsPendingNewBody(doc))
                throw new InvalidOperationException("A base sheet metal body already exists in the active document. Call cad_add_body first to create a second sheet metal body.");

            doc.ModelingMode = SeConstants.SeModelingModeSynchronous;
            doc.SetGlobalParameter(SeConstants.SeSheetMetalGlobalMaterialThickness, SeConstants.MmToM(thicknessMm));

            dynamic refPlane = ReferenceResolver.ResolveRefPlane(doc, plane, 0);

            var built = SketchProfileBuilder.Begin(doc, refPlane, _logger)
                .AddRectangle(0, 0, widthMm, depthMm)
                .CompleteClosed("SheetMetalBaseTab");

            dynamic model = doc.Models.AddBaseTab(built.Profile, SeConstants.IgRight);
            ReferenceResolver.ValidateBaseModel(model, "BaseTab");
            ClearPendingNewBody(doc);
            built.Hide();
            ReferenceResolver.FitActiveView(doc);
            return new OperationResult(true, $"Created {widthMm:F2} × {depthMm:F2} × {thicknessMm:F2} mm sheet metal base tab.", ComInterop.TryGetName(model, "BaseTab"));
        }, ct);

    public Task<OperationResult> AddSheetMetalFlangeAsync(SheetMetalFlangeRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (request is null)
                throw new ArgumentNullException(nameof(request));
            if (request.EdgeIndex < 1)
                throw new ArgumentOutOfRangeException(nameof(request), "EdgeIndex must be a 1-based positive integer.");
            if (!double.IsFinite(request.LengthMm) || request.LengthMm <= 0)
                throw new ArgumentOutOfRangeException(nameof(request), "Flange LengthMm must be a finite positive number.");
            if (!double.IsFinite(request.BendAngleDeg) || request.BendAngleDeg <= 0 || request.BendAngleDeg >= 180.0)
                throw new ArgumentOutOfRangeException(nameof(request), "Flange BendAngleDeg must be in (0, 180) degrees.");
            if (!double.IsFinite(request.InsideRadiusMm) || request.InsideRadiusMm < 0)
                throw new ArgumentOutOfRangeException(nameof(request), "Flange InsideRadiusMm must be a finite non-negative number.");

            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "AddSheetMetalFlange", SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            EnsureNoPendingNewBody(doc, nameof(AddSheetMetalFlangeAsync));

            int previousMode = SeConstants.SeModelingModeSynchronous;
            try { previousMode = Convert.ToInt32(doc.ModelingMode); }
            catch (Exception ex) { _logger.LogDebug(ex, "Could not read ModelingMode before AddSheetMetalFlange."); }

            dynamic initialModel = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);
            double volBeforeM3 = Convert.ToDouble(initialModel.Body.Volume);
            dynamic initialEdges = initialModel.Body.Edges(SeConstants.IgQueryAll);
            int initialEdgeCount = (int)initialEdges.Count;
            if (request.EdgeIndex > initialEdgeCount)
                throw new ArgumentOutOfRangeException(nameof(request), $"Edge index {request.EdgeIndex} is out of range (1..{initialEdgeCount}).");

            // Capture 3D endpoints of the requested edge before any ModelingMode switch (indices can shift between Ordered and Sync)
            double[]? targetStart = null, targetEnd = null;
            if (previousMode != SeConstants.SeModelingModeSynchronous)
            {
                try
                {
                    dynamic origEdge = initialEdges.Item(request.EdgeIndex);
                    Array sPt = new double[3], ePt = new double[3];
                    origEdge.StartVertex.GetPointData(ref sPt);
                    origEdge.EndVertex.GetPointData(ref ePt);
                    targetStart = [(double)sPt.GetValue(0)!, (double)sPt.GetValue(1)!, (double)sPt.GetValue(2)!];
                    targetEnd = [(double)ePt.GetValue(0)!, (double)ePt.GetValue(1)!, (double)ePt.GetValue(2)!];
                }
                catch (Exception ex) { _logger.LogDebug(ex, "Could not snapshot 3D endpoints of edge #{EdgeIndex} before mode switch.", request.EdgeIndex); }
            }

            bool switchedMode = false;
            dynamic? flange = null;
            try
            {
                // Solid Edge Flanges.AddSync works in Synchronous mode even on hybrid Sync+Ordered sheet metal parts
                // (e.g. after Ordered Etch/Hem/Jog/Gusset/Unbend). Temporarily switch to Synchronous if currently Ordered,
                // re-resolve the edge by 3D endpoints so index shifts don't pick the wrong edge, and restore previousMode in finally.
                if (previousMode != SeConstants.SeModelingModeSynchronous)
                {
                    doc.ModelingMode = SeConstants.SeModelingModeSynchronous;
                    switchedMode = true;
                }

                dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);
                dynamic allEdges = model.Body.Edges(SeConstants.IgQueryAll);
                int edgeCount = (int)allEdges.Count;
                dynamic edge = ResolveMatchingEdgeAfterModeSwitch(allEdges, edgeCount, request.EdgeIndex, targetStart, targetEnd);

                double signedLenM = SeConstants.MmToM(request.FlipSide ? -request.LengthMm : request.LengthMm);
                object insideRadiusArg = request.InsideRadiusMm > 0 ? SeConstants.MmToM(request.InsideRadiusMm) : Type.Missing;
                try
                {
                    flange = ComInterop.Invoke((object)model.Flanges, "AddSync", _logger,
                        (object)edge,
                        signedLenM,
                        Type.Missing,
                        insideRadiusArg,
                        Type.Missing, Type.Missing, Type.Missing, Type.Missing, Type.Missing, Type.Missing, Type.Missing,
                        SeConstants.DegToRad(request.BendAngleDeg));
                }
                catch (Exception syncEx)
                {
                    // Fallback for pure-Ordered sheet metal models (e.g. BaseContourFlange without Synchronous faces):
                    // switch back to Ordered and attempt Flanges.Add with an active window.
                    _logger.LogDebug(syncEx, "Flanges.AddSync failed on edge #{EdgeIndex}; attempting Ordered Flanges.Add fallback.", request.EdgeIndex);
                    if (switchedMode)
                    {
                        doc.ModelingMode = previousMode;
                        switchedMode = false;
                    }
                    else
                    {
                        doc.ModelingMode = SeConstants.SeModelingModeOrdered;
                        switchedMode = true;
                    }

                    dynamic app = _session.GetApplicationOnSta();
                    dynamic ordModel = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);
                    dynamic ordEdges = ordModel.Body.Edges(SeConstants.IgQueryAll);
                    if (request.EdgeIndex > (int)ordEdges.Count)
                        throw new ArgumentOutOfRangeException(nameof(request), $"Edge index {request.EdgeIndex} is out of range (1..{(int)ordEdges.Count}).");
                    dynamic ordEdge = ordEdges.Item(request.EdgeIndex);
                    int flangeSide = request.FlipSide ? SeConstants.IgLeft : SeConstants.IgRight;
                    flange = WithActiveWindow((object)app, _ =>
                        ComInterop.Invoke((object)ordModel.Flanges, "Add", _logger,
                            (object)ordEdge, flangeSide, SeConstants.MmToM(request.LengthMm)));
                    if (flange is not null)
                    {
                        if (request.InsideRadiusMm > 0)
                        {
                            ComInterop.TrySetProperty((object)flange, "UseGlobalBendRadius", false);
                            ComInterop.TrySetProperty((object)flange, "BendRadius", SeConstants.MmToM(request.InsideRadiusMm));
                        }
                        if (Math.Abs(request.BendAngleDeg - 90.0) > 1e-4)
                            ComInterop.TrySetProperty((object)flange, "BendAngle", SeConstants.DegToRad(request.BendAngleDeg));
                    }
                }

                if (flange is null)
                    throw new InvalidOperationException($"Solid Edge could not create a flange on edge #{request.EdgeIndex} (select a sheet-metal thickness-boundary bend edge).");

                try
                {
                    ReferenceResolver.ValidateFeatureStatus(flange, "Flange");
                }
                catch
                {
                    try { flange.Delete(); } catch (Exception delEx) { _logger.LogWarning(delEx, "Could not delete failed Flange on edge #{EdgeIndex}.", request.EdgeIndex); }
                    throw;
                }
            }
            finally
            {
                if (switchedMode)
                {
                    try { doc.ModelingMode = previousMode; }
                    catch (Exception ex) { _logger.LogWarning(ex, "Could not restore ModelingMode={Mode} after AddSheetMetalFlange.", previousMode); }
                    try { doc.Recompute(); }
                    catch (Exception ex) { _logger.LogDebug(ex, "doc.Recompute() after restoring ModelingMode threw."); }
                }
            }

            dynamic refreshedModel = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);
            double volAfterM3 = Convert.ToDouble(refreshedModel.Body.Volume);
            if (volAfterM3 <= volBeforeM3 + 1e-12)
                throw new InvalidOperationException($"Flange on edge #{request.EdgeIndex} did not add solid material (volume remained {volAfterM3 * 1e9:F2} mm³).");

            ReferenceResolver.FitActiveView(doc);
            return new OperationResult(true, $"Added {request.LengthMm:F2} mm ({request.BendAngleDeg:F1}°) flange on edge #{request.EdgeIndex}.", ComInterop.TryGetName(flange, "Flange"));
        }, ct);

    private static dynamic ResolveMatchingEdgeAfterModeSwitch(
        dynamic edges, int edgeCount, int fallbackIndex, double[]? targetStart, double[]? targetEnd)
    {
        if (targetStart is not null && targetEnd is not null)
        {
            static bool PointsMatch(double[] a, double[] b) =>
                Math.Abs(a[0] - b[0]) < 1e-4 && Math.Abs(a[1] - b[1]) < 1e-4 && Math.Abs(a[2] - b[2]) < 1e-4;

            for (int i = 1; i <= edgeCount; i++)
            {
                try
                {
                    dynamic cand = edges.Item(i);
                    Array sPt = new double[3], ePt = new double[3];
                    cand.StartVertex.GetPointData(ref sPt);
                    cand.EndVertex.GetPointData(ref ePt);
                    double[] cs = [(double)sPt.GetValue(0)!, (double)sPt.GetValue(1)!, (double)sPt.GetValue(2)!];
                    double[] ce = [(double)ePt.GetValue(0)!, (double)ePt.GetValue(1)!, (double)ePt.GetValue(2)!];
                    if ((PointsMatch(cs, targetStart) && PointsMatch(ce, targetEnd)) ||
                        (PointsMatch(cs, targetEnd) && PointsMatch(ce, targetStart)))
                    {
                        return cand;
                    }
                }
                catch (Exception ex) { ReferenceResolver.DiagnosticsLogger?.LogDebug(ex, "Could not read endpoints of candidate edge #{Index} during mode-switch resolution.", i); }
            }
        }

        if (fallbackIndex < 1 || fallbackIndex > edgeCount)
            throw new ArgumentOutOfRangeException(nameof(fallbackIndex), $"Edge index {fallbackIndex} is out of range (1..{edgeCount}).");
        return edges.Item(fallbackIndex);
    }

    public Task<ExportResult> ExportFlatPatternDxfAsync(string outputPath, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "ExportFlatPatternDxf", SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            EnsureNoPendingNewBody(doc, nameof(ExportFlatPatternDxfAsync));
            string full = Path.GetFullPath(outputPath);
            if (!full.EndsWith(".dxf", StringComparison.OrdinalIgnoreCase))
                full = Path.ChangeExtension(full, ".dxf");
            string dir = Path.GetDirectoryName(full)!;
            Directory.CreateDirectory(dir);
            string tempDxfPath = Path.Combine(dir, $"{Path.GetFileNameWithoutExtension(full)}._se_export_{Guid.NewGuid():N}.dxf");
            long bytes;
            DxfEntitiesSummary summary;
            try
            {
                ComInterop.Invoke((object)doc.Models, "SaveAsFlatDXFEx", _logger, tempDxfPath, ComInterop.NullDispatch, ComInterop.NullDispatch, ComInterop.NullDispatch, true);
                ReferenceResolver.EnsureNonEmptyFile(tempDxfPath, "ExportFlatPatternDxf");
                summary = DxfFaceExporter.InspectEntitiesFile(tempDxfPath);
                if (summary.TotalEntities == 0)
                    throw new InvalidOperationException($"Exported flat pattern DXF '{full}' has an empty ENTITIES section (0 geometric entities).");
                File.Move(tempDxfPath, full, overwrite: true);
                bytes = ReferenceResolver.EnsureNonEmptyFile(full, "ExportFlatPatternDxf");
            }
            finally
            {
                if (File.Exists(tempDxfPath))
                {
                    try { File.Delete(tempDxfPath); }
                    catch (Exception delEx) { _logger.LogDebug(delEx, "Best-effort cleanup of temp flat pattern DXF '{Path}' failed.", tempDxfPath); }
                }
            }
            return new ExportResult(
                full,
                CadExportFormat.Dxf,
                bytes,
                $"Exported sheet metal flat pattern DXF ({summary.TotalEntities} entities: {summary.Lines} LINE, {summary.Circles} CIRCLE, {summary.Arcs} ARC, {summary.OtherEntities} other).");
        }, ct);

    public Task<SheetMetalBendTableResult> GetSheetMetalBendTableAsync(CancellationToken ct = default) =>
        _session.RunOnStaAsync<SheetMetalBendTableResult>(() =>
        {
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "GetSheetMetalBendTable", SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            return ReadSheetMetalBendTable(doc);
        }, ct);

    public Task<SheetMetalBendTableResult> SetSheetMetalGlobalsAsync(
        double? thicknessMm = null,
        double? bendRadiusMm = null,
        double? reliefWidthMm = null,
        double? reliefLengthMm = null,
        double? kFactor = null,
        CancellationToken ct = default) =>
        _session.RunOnStaAsync<SheetMetalBendTableResult>(() =>
        {
            if (thicknessMm is null && bendRadiusMm is null && reliefWidthMm is null && reliefLengthMm is null && kFactor is null)
                throw new ArgumentException("Specify at least one sheet metal global parameter to update.");
            if (thicknessMm.HasValue && (!double.IsFinite(thicknessMm.Value) || thicknessMm.Value <= 0))
                throw new ArgumentOutOfRangeException(nameof(thicknessMm), "Sheet metal thickness must be a finite positive number.");
            if (bendRadiusMm.HasValue && (!double.IsFinite(bendRadiusMm.Value) || bendRadiusMm.Value <= 0))
                throw new ArgumentOutOfRangeException(nameof(bendRadiusMm), "Bend radius must be a finite positive number.");
            if (reliefWidthMm.HasValue && (!double.IsFinite(reliefWidthMm.Value) || reliefWidthMm.Value <= 0))
                throw new ArgumentOutOfRangeException(nameof(reliefWidthMm), "Relief width must be a finite positive number.");
            if (reliefLengthMm.HasValue && (!double.IsFinite(reliefLengthMm.Value) || reliefLengthMm.Value <= 0))
                throw new ArgumentOutOfRangeException(nameof(reliefLengthMm), "Relief length must be a finite positive number.");
            if (kFactor.HasValue && (!double.IsFinite(kFactor.Value) || kFactor.Value <= 0 || kFactor.Value > 1))
                throw new ArgumentOutOfRangeException(nameof(kFactor), "K-factor must be a finite number in the range (0, 1].");

            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "SetSheetMetalGlobals", SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            if (thicknessMm.HasValue)
                doc.SetGlobalParameter(SeConstants.SeSheetMetalGlobalMaterialThickness, SeConstants.MmToM(thicknessMm.Value));
            if (bendRadiusMm.HasValue)
                doc.SetGlobalParameter(SeConstants.SeSheetMetalGlobalBendRadius, SeConstants.MmToM(bendRadiusMm.Value));
            if (reliefWidthMm.HasValue)
                doc.SetGlobalParameter(SeConstants.SeSheetMetalGlobalReliefWidth, SeConstants.MmToM(reliefWidthMm.Value));
            if (reliefLengthMm.HasValue)
                doc.SetGlobalParameter(SeConstants.SeSheetMetalGlobalReliefLength, SeConstants.MmToM(reliefLengthMm.Value));
            if (kFactor.HasValue)
                doc.SetGlobalParameter(SeConstants.SeSheetMetalGlobalNeutralFactor, kFactor.Value);

            return ReadSheetMetalBendTable(doc);
        }, ct);

    public Task<OperationResult> AddSheetMetalHemAsync(SheetMetalHemRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (!double.IsFinite(request.BendRadiusMm) || request.BendRadiusMm <= 0)
                throw new ArgumentOutOfRangeException(nameof(request), "Hem bend radius must be a finite positive number.");
            if (!double.IsFinite(request.FlangeLengthMm) || request.FlangeLengthMm <= 0)
                throw new ArgumentOutOfRangeException(nameof(request), "Hem flange length must be a finite positive number.");

            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "AddSheetMetalHem", SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            EnsureNoPendingNewBody(doc, nameof(AddSheetMetalHemAsync));
            ReferenceResolver.EnsureOrderedMode(doc);
            dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);
            dynamic allEdges = model.Body.Edges(SeConstants.IgQueryAll);
            int edgeCount = (int)allEdges.Count;
            if (request.EdgeIndex < 1 || request.EdgeIndex > edgeCount)
                throw new ArgumentOutOfRangeException(nameof(request), $"Edge index {request.EdgeIndex} is out of range (1..{edgeCount}).");

            dynamic edge = allEdges.Item(request.EdgeIndex);
            int hemTypeConst = request.HemType switch
            {
                SheetMetalHemType.Closed => SeConstants.SeHemTypeClosed,
                SheetMetalHemType.Open => SeConstants.SeHemTypeOpen,
                SheetMetalHemType.SFlange => SeConstants.SeHemTypeSFlange,
                SheetMetalHemType.Curl => SeConstants.SeHemTypeCurl,
                SheetMetalHemType.OpenLoop => SeConstants.SeHemTypeOpenLoop,
                SheetMetalHemType.ClosedLoop => SeConstants.SeHemTypeClosedLoop,
                SheetMetalHemType.CenteredLoop => SeConstants.SeHemTypeCenteredLoop,
                _ => throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported hem type: {request.HemType}.")
            };
            int sideConst = request.FlipBendSide ? SeConstants.SeHemSideMaterialOutside : SeConstants.SeHemSideMaterialInside;

            dynamic? hem = ComInterop.Invoke(
                (object)model.Hems, "Add", _logger,
                (object)edge,
                hemTypeConst,
                SeConstants.MmToM(request.BendRadiusMm),
                SeConstants.MmToM(request.FlangeLengthMm),
                sideConst);
            if (hem is null)
                throw new InvalidOperationException($"Solid Edge could not create a {request.HemType} hem on edge #{request.EdgeIndex}.");

            ReferenceResolver.ValidateFeatureStatus(hem, "Hem");
            ReferenceResolver.FitActiveView(doc);
            return new OperationResult(
                true,
                $"Added {request.HemType} hem (R={request.BendRadiusMm:F2} mm, L={request.FlangeLengthMm:F2} mm) on edge #{request.EdgeIndex}.",
                ComInterop.TryGetName(hem, "Hem"));
        }, ct);

    public Task<OperationResult> AddSheetMetalJogAsync(SheetMetalJogRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (request.LineStartMm is null || request.LineEndMm is null)
                throw new ArgumentException("Jog bend line start and end points cannot be null.", nameof(request));
            if (!double.IsFinite(request.LineStartMm.X) || !double.IsFinite(request.LineStartMm.Y)
                || !double.IsFinite(request.LineEndMm.X) || !double.IsFinite(request.LineEndMm.Y))
                throw new ArgumentOutOfRangeException(nameof(request), "Jog bend line coordinates must be finite numbers.");
            if (!double.IsFinite(request.OffsetMm) || request.OffsetMm <= 0)
                throw new ArgumentOutOfRangeException(nameof(request), "Jog offset must be a finite positive number.");
            if (request.BendRadiusMm.HasValue && (!double.IsFinite(request.BendRadiusMm.Value) || request.BendRadiusMm.Value <= 0))
                throw new ArgumentOutOfRangeException(nameof(request), "Jog bend radius must be a finite positive number when specified.");
            double dx = request.LineEndMm.X - request.LineStartMm.X;
            double dy = request.LineEndMm.Y - request.LineStartMm.Y;
            if (double.Hypot(dx, dy) < 1e-4)
                throw new ArgumentException("Jog bend line endpoints must be distinct.", nameof(request));

            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "AddSheetMetalJog", SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            EnsureNoPendingNewBody(doc, nameof(AddSheetMetalJogAsync));
            ReferenceResolver.EnsureOrderedMode(doc);
            dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);
            dynamic refPlane = ReferenceResolver.ResolveRefPlane(doc, request.Plane, 0);

            dynamic profileSet = doc.ProfileSets.Add();
            dynamic profile = profileSet.Profiles.Add(refPlane);
            profile.Lines2d.AddBy2Points(
                SeConstants.MmToM(request.LineStartMm.X), SeConstants.MmToM(request.LineStartMm.Y),
                SeConstants.MmToM(request.LineEndMm.X), SeConstants.MmToM(request.LineEndMm.Y));
            int endStatus = (int)profile.End(SeConstants.IgProfileOpen);
            if (endStatus != 0)
                _logger.LogDebug("Jog open profile.End returned status {Status}.", endStatus);

            int moveSide = request.MoveLeft ? SeConstants.SeJogMoveLeft : SeConstants.SeJogMoveRight;
            int jogDir = request.ReverseNormal ? SeConstants.SeJogReverseNormal : SeConstants.SeJogNormal;

            dynamic? jog = request.BendRadiusMm.HasValue
                ? ComInterop.Invoke((object)model.Jogs, "AddFinite", _logger,
                    (object)profile, SeConstants.MmToM(request.OffsetMm), SeConstants.SeJogMaterialInside, moveSide, jogDir, SeConstants.MmToM(request.BendRadiusMm.Value))
                : ComInterop.Invoke((object)model.Jogs, "AddFinite", _logger,
                    (object)profile, SeConstants.MmToM(request.OffsetMm), SeConstants.SeJogMaterialInside, moveSide, jogDir);
            if (jog is null)
                throw new InvalidOperationException("Solid Edge could not create the sheet metal jog feature.");

            ReferenceResolver.ValidateFeatureStatus(jog, "Jog");
            SketchProfileBuilder.HideProfileSet((object)profile, _logger);
            ReferenceResolver.FitActiveView(doc);
            return new OperationResult(
                true,
                $"Added {request.OffsetMm:F2} mm sheet metal jog.",
                ComInterop.TryGetName(jog, "Jog"));
        }, ct);

    public Task<OperationResult> AddContourFlangeAsync(ContourFlangeRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            ArgumentNullException.ThrowIfNull(request);
            if (request.PathPointsMm is null || request.PathPointsMm.Count < 2)
                throw new ArgumentException("Contour flange requires at least 2 path points.", nameof(request));
            if (!double.IsFinite(request.WidthMm) || request.WidthMm <= 0)
                throw new ArgumentOutOfRangeException(nameof(request), "Contour flange width must be a finite positive number.");
            if (!double.IsFinite(request.BendRadiusMm) || request.BendRadiusMm <= 0)
                throw new ArgumentOutOfRangeException(nameof(request), "Contour flange bend radius must be a finite positive number.");

            // Pre-validate all points and segment lengths before mutating document state
            for (int i = 0; i < request.PathPointsMm.Count; i++)
            {
                var pt = request.PathPointsMm[i];
                if (pt is null)
                    throw new ArgumentException($"Contour flange path point at index {i} cannot be null.", nameof(request));
                if (!double.IsFinite(pt.X) || !double.IsFinite(pt.Y))
                    throw new ArgumentOutOfRangeException(nameof(request), $"Contour flange path point at index {i} must have finite coordinates.");
            }
            for (int i = 0; i < request.PathPointsMm.Count - 1; i++)
            {
                var p1 = request.PathPointsMm[i];
                var p2 = request.PathPointsMm[i + 1];
                if (double.Hypot(p2.X - p1.X, p2.Y - p1.Y) < 1e-4)
                    throw new ArgumentException($"Contour flange segment {i} has zero length.", nameof(request));
            }

            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "AddContourFlange", SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            if ((int)doc.Models.Count > 0 && !IsPendingNewBody(doc))
                throw new InvalidOperationException("A base sheet metal body already exists in the active document. Call cad_add_body first to create a second sheet metal body.");
            ReferenceResolver.EnsureOrderedMode(doc);
            dynamic refPlane = ReferenceResolver.ResolveRefPlane(doc, request.Plane, 0);

            dynamic profileSet = doc.ProfileSets.Add();
            dynamic profile = profileSet.Profiles.Add(refPlane);
            dynamic? prevLine = null;
            for (int i = 0; i < request.PathPointsMm.Count - 1; i++)
            {
                var p1 = request.PathPointsMm[i];
                var p2 = request.PathPointsMm[i + 1];
                dynamic line = profile.Lines2d.AddBy2Points(
                    SeConstants.MmToM(p1.X), SeConstants.MmToM(p1.Y),
                    SeConstants.MmToM(p2.X), SeConstants.MmToM(p2.Y));
                if (prevLine is not null)
                    profile.Relations2d.AddKeypoint(prevLine, SeConstants.IgLineEnd, line, SeConstants.IgLineStart);
                prevLine = line;
            }
            int endStatus = (int)profile.End(SeConstants.IgProfileOpen);
            if (endStatus != 0)
                _logger.LogDebug("ContourFlange open profile.End returned status {Status}.", endStatus);

            int thickSide = request.FlipThicknessSide ? SeConstants.IgLeft : SeConstants.IgRight;
            int projSide = request.Symmetric
                ? SeConstants.IgSymmetric
                : (request.FlipProjectionSide ? SeConstants.IgLeft : SeConstants.IgRight);

            dynamic model = doc.Models.AddBaseContourFlange(
                profile,
                thickSide,
                SeConstants.IgFinite,
                projSide,
                SeConstants.MmToM(request.WidthMm),
                SeConstants.MmToM(request.BendRadiusMm));

            ReferenceResolver.ValidateBaseModel(model, "BaseContourFlange");
            ClearPendingNewBody(doc);
            SketchProfileBuilder.HideProfileSet((object)profile, _logger);
            ReferenceResolver.FitActiveView(doc);

            int bendCount = 0;
            try { bendCount = (int)doc.BendTable.BendCount; }
            catch (Exception ex) { _logger.LogDebug(ex, "Could not read BendTable.BendCount after BaseContourFlange."); }
            return new OperationResult(
                true,
                $"Created base contour flange ({request.PathPointsMm.Count - 1} segments, width {request.WidthMm:F2} mm, {bendCount} bend(s)).",
                ComInterop.TryGetName(model, "BaseContourFlange"),
                new { BendCount = bendCount });
        }, ct);

    private static SheetMetalBendTableResult ReadSheetMetalBendTable(dynamic doc)
    {
        double ReadGlobal(int paramConst, bool convertToMm)
        {
            object? val = null;
            doc.GetGlobalParameter(paramConst, ref val);
            double d = val is not null ? Convert.ToDouble(val) : 0.0;
            return Math.Round(convertToMm ? SeConstants.MToMm(d) : d, 4);
        }

        double thickness = ReadGlobal(SeConstants.SeSheetMetalGlobalMaterialThickness, true);
        double bendRadius = ReadGlobal(SeConstants.SeSheetMetalGlobalBendRadius, true);
        double reliefW = ReadGlobal(SeConstants.SeSheetMetalGlobalReliefWidth, true);
        double reliefL = ReadGlobal(SeConstants.SeSheetMetalGlobalReliefLength, true);
        double kFactor = ReadGlobal(SeConstants.SeSheetMetalGlobalNeutralFactor, false);

        var bends = new List<SheetMetalBendInfo>();
        if ((int)doc.Models.Count > 0)
        {
            dynamic bt = doc.BendTable;
            int bendCount = (int)bt.BendCount;
            for (int i = 1; i <= bendCount; i++)
            {
                string featName = "";
                double rM = 0, angleRad = 0, incAngleRad = 0;
                int dirConst = 0;
                bt.GetBendDataEx(i, ref featName, ref rM, ref angleRad, ref dirConst, ref incAngleRad);
                featName = ComInterop.SanitizeBstr(featName);
                string dir = dirConst switch
                {
                    SeConstants.SeBendDirectionUp => "Up",
                    SeConstants.SeBendDirectionDown => "Down",
                    _ => "Unknown"
                };
                bends.Add(new SheetMetalBendInfo(
                    i,
                    featName,
                    Math.Round(SeConstants.MToMm(rM), 4),
                    Math.Round(SeConstants.RadToDeg(angleRad), 4),
                    Math.Round(SeConstants.RadToDeg(incAngleRad), 4),
                    dir));
            }
        }

        return new SheetMetalBendTableResult(thickness, bendRadius, reliefW, reliefL, kFactor, bends.Count, bends);
    }

    // === Tier 3: Normal Cutouts, Dimples, Louvers, Unbend & Rebend ===

    public Task<OperationResult> AddSheetMetalNormalCutoutAsync(SheetMetalNormalCutoutRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (request.CutDepthMm.HasValue && (!double.IsFinite(request.CutDepthMm.Value) || request.CutDepthMm.Value <= 0))
                throw new ArgumentOutOfRangeException(nameof(request), "CutDepthMm must be a finite positive number when specified.");
            if (!double.IsFinite(request.PlaneOffsetMm))
                throw new ArgumentOutOfRangeException(nameof(request), "PlaneOffsetMm must be finite.");
            ValidateClosedProfileShape(request.ShapeType, request.CenterXMm, request.CenterYMm, request.DiameterMm, request.WidthMm, request.DepthMm, request.PolygonPointsMm);

            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "AddSheetMetalNormalCutout", SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            EnsureNoPendingNewBody(doc, nameof(AddSheetMetalNormalCutoutAsync));
            ReferenceResolver.EnsureOrderedMode(doc);
            dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);
            dynamic refPlane = ReferenceResolver.ResolveRefPlane(doc, request.Plane, request.PlaneOffsetMm);

            var built = BuildClosedSheetMetalProfile(doc, refPlane, request.ShapeType, request.CenterXMm, request.CenterYMm,
                request.DiameterMm, request.WidthMm, request.DepthMm, request.PolygonPointsMm, "NormalCutout");

            int sideConst = request.FlipSide ? SeConstants.IgLeft : SeConstants.IgRight;
            dynamic? feat;
            if (request.CutDepthMm.HasValue)
            {
                object?[] callArgs =
                [
                    1,
                    ComInterop.ToDispatchArray((object)built.Profile),
                    sideConst,
                    SeConstants.MmToM(request.CutDepthMm.Value),
                    SeConstants.IgSMMidPlaneCutout
                ];
                feat = ComInterop.InvokeByRef((object)model.NormalCutouts, "AddFiniteMulti", [1], _logger, callArgs);
            }
            else
            {
                object?[] callArgs =
                [
                    1,
                    ComInterop.ToDispatchArray((object)built.Profile),
                    sideConst,
                    SeConstants.IgSMMidPlaneCutout
                ];
                feat = ComInterop.InvokeByRef((object)model.NormalCutouts, "AddThroughAllMulti", [1], _logger, callArgs);
            }

            if (feat is null)
                throw new InvalidOperationException("Solid Edge failed to create the sheet metal normal cutout.");

            ReferenceResolver.ValidateFeatureStatus(feat, "NormalCutout");
            built.Hide();
            ReferenceResolver.FitActiveView(doc);

            string depthDesc = request.CutDepthMm.HasValue ? $"depth {request.CutDepthMm.Value:F2} mm" : "through-all";
            return new OperationResult(
                true,
                $"Added sheet metal {request.ShapeType} normal cutout ({depthDesc}).",
                ComInterop.TryGetName(feat, "NormalCutout"),
                new { NormalCutoutCount = (int)model.NormalCutouts.Count });
        }, ct);

    public Task<OperationResult> AddSheetMetalDimpleAsync(SheetMetalDimpleRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (!double.IsFinite(request.DepthMm) || request.DepthMm <= 0)
                throw new ArgumentOutOfRangeException(nameof(request), "Dimple DepthMm must be a finite positive number.");
            if (request.PunchRadiusMm.HasValue && (!double.IsFinite(request.PunchRadiusMm.Value) || request.PunchRadiusMm.Value <= 0))
                throw new ArgumentOutOfRangeException(nameof(request), "PunchRadiusMm must be a finite positive number when specified.");
            if (request.DieRadiusMm.HasValue && (!double.IsFinite(request.DieRadiusMm.Value) || request.DieRadiusMm.Value <= 0))
                throw new ArgumentOutOfRangeException(nameof(request), "DieRadiusMm must be a finite positive number when specified.");
            if (!double.IsFinite(request.TaperAngleDeg) || request.TaperAngleDeg < 0 || request.TaperAngleDeg >= 89.0)
                throw new ArgumentOutOfRangeException(nameof(request), "TaperAngleDeg must be in [0, 89) degrees.");
            if (!double.IsFinite(request.PlaneOffsetMm))
                throw new ArgumentOutOfRangeException(nameof(request), "PlaneOffsetMm must be finite.");
            ValidateClosedProfileShape(request.ShapeType, request.CenterXMm, request.CenterYMm, request.DiameterMm, request.WidthMm, request.ProfileDepthMm, request.PolygonPointsMm);

            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "AddSheetMetalDimple", SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            EnsureNoPendingNewBody(doc, nameof(AddSheetMetalDimpleAsync));
            ReferenceResolver.EnsureOrderedMode(doc);
            dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);
            dynamic refPlane = ReferenceResolver.ResolveRefPlane(doc, request.Plane, request.PlaneOffsetMm);

            var built = BuildClosedSheetMetalProfile(doc, refPlane, request.ShapeType, request.CenterXMm, request.CenterYMm,
                request.DiameterMm, request.WidthMm, request.ProfileDepthMm, request.PolygonPointsMm, "Dimple");

            int depthSide = request.FlipDepthSide ? SeConstants.SeDimpleDepthRight : SeConstants.SeDimpleDepthLeft;
            object punchArg = request.PunchRadiusMm.HasValue ? SeConstants.MmToM(request.PunchRadiusMm.Value) : Type.Missing;
            object dieArg = request.DieRadiusMm.HasValue ? SeConstants.MmToM(request.DieRadiusMm.Value) : Type.Missing;
            object taperArg = request.TaperAngleDeg > 0 ? SeConstants.DegToRad(request.TaperAngleDeg) : Type.Missing;

            dynamic? feat = ComInterop.Invoke((object)model.Dimples, "Add", _logger,
                (object)built.Profile,
                SeConstants.MmToM(request.DepthMm),
                SeConstants.SeDimpleProfileLeft,
                depthSide,
                punchArg,
                dieArg,
                taperArg);
            if (feat is null)
                throw new InvalidOperationException("Solid Edge failed to create the sheet metal dimple.");

            ReferenceResolver.ValidateFeatureStatus(feat, "Dimple");
            built.Hide();
            ReferenceResolver.FitActiveView(doc);

            return new OperationResult(
                true,
                $"Added sheet metal {request.ShapeType} dimple (depth {request.DepthMm:F2} mm).",
                ComInterop.TryGetName(feat, "Dimple"),
                new { DimpleCount = (int)model.Dimples.Count });
        }, ct);

    public Task<OperationResult> AddSheetMetalLouverAsync(SheetMetalLouverRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (request.LineStartMm is null || request.LineEndMm is null)
                throw new ArgumentNullException(nameof(request), "Louver LineStartMm and LineEndMm are required.");
            if (!double.IsFinite(request.LineStartMm.X) || !double.IsFinite(request.LineStartMm.Y) ||
                !double.IsFinite(request.LineEndMm.X) || !double.IsFinite(request.LineEndMm.Y))
                throw new ArgumentOutOfRangeException(nameof(request), "Louver line coordinates must be finite.");
            if (double.Hypot(request.LineEndMm.X - request.LineStartMm.X, request.LineEndMm.Y - request.LineStartMm.Y) < 1e-3)
                throw new ArgumentException("Louver line start and end points must be distinct.", nameof(request));
            if (!double.IsFinite(request.DepthMm) || request.DepthMm <= 0)
                throw new ArgumentOutOfRangeException(nameof(request), "Louver DepthMm must be a finite positive number.");
            if (!double.IsFinite(request.HeightMm) || request.HeightMm <= 0)
                throw new ArgumentOutOfRangeException(nameof(request), "Louver HeightMm must be a finite positive number.");
            if (request.DieRadiusMm.HasValue && (!double.IsFinite(request.DieRadiusMm.Value) || request.DieRadiusMm.Value <= 0))
                throw new ArgumentOutOfRangeException(nameof(request), "DieRadiusMm must be a finite positive number when specified.");
            if (!double.IsFinite(request.PlaneOffsetMm))
                throw new ArgumentOutOfRangeException(nameof(request), "PlaneOffsetMm must be finite.");

            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "AddSheetMetalLouver", SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            EnsureNoPendingNewBody(doc, nameof(AddSheetMetalLouverAsync));
            ReferenceResolver.EnsureOrderedMode(doc);
            dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);

            // Solid Edge Louvers.Add requires the sketch plane to be coincident with a planar sheet face.
            // When TopXY (offset 0) is requested, select the largest Z-normal (horizontal) planar face so orientation matches TopXY.
            dynamic refPlane;
            if (request.Plane.Kind == PlaneReferenceKind.Standard && request.Plane.Standard == StandardPlane.TopXY && Math.Abs(request.PlaneOffsetMm) < 1e-6)
            {
                dynamic faces = model.Body.Faces(SeConstants.IgQueryAll);
                int fc = (int)faces.Count;
                dynamic? bestZNormalFace = null;
                double maxArea = -1.0;
                for (int i = 1; i <= fc; i++)
                {
                    dynamic f = faces.Item(i);
                    if (Convert.ToInt32(f.Geometry.Type) != SeConstants.GntPlane)
                        continue;
                    Array minPt = new double[3];
                    Array maxPt = new double[3];
                    try { f.GetRange(ref minPt, ref maxPt); }
                    catch (Exception ex) { _logger.LogDebug(ex, "Could not read range of face #{Index}.", i); continue; }
                    double dz = Math.Abs((double)maxPt.GetValue(2)! - (double)minPt.GetValue(2)!);
                    if (dz > 1e-5)
                        continue; // Not parallel to TopXY (Z-normal)
                    double a = Convert.ToDouble(f.Area);
                    if (a > maxArea) { maxArea = a; bestZNormalFace = f; }
                }
                refPlane = bestZNormalFace is not null
                    ? doc.RefPlanes.AddParallelByDistance(bestZNormalFace, 0.0, SeConstants.IgRight)
                    : ReferenceResolver.ResolveRefPlane(doc, request.Plane, request.PlaneOffsetMm);
            }
            else
            {
                refPlane = ReferenceResolver.ResolveRefPlane(doc, request.Plane, request.PlaneOffsetMm);
            }

            dynamic profileSet = doc.ProfileSets.Add();
            dynamic profile = profileSet.Profiles.Add(refPlane);
            profile.Lines2d.AddBy2Points(
                SeConstants.MmToM(request.LineStartMm.X), SeConstants.MmToM(request.LineStartMm.Y),
                SeConstants.MmToM(request.LineEndMm.X), SeConstants.MmToM(request.LineEndMm.Y));
            int louverEndStatus = (int)profile.End(SeConstants.IgProfileOpen);
            if (louverEndStatus != 0)
                _logger.LogDebug("Louver open profile.End returned status {Status}.", louverEndStatus);

            int depthDir = request.FlipDepthDirection ? SeConstants.SeLouverDepthDirectionRight : SeConstants.SeLouverDepthDirectionLeft;
            int heightDir = request.FlipHeightDirection ? SeConstants.SeLouverHeightReverseNormal : SeConstants.SeLouverHeightNormal;
            int endType = request.FormedEnd ? SeConstants.SeLouverFormedEnd : SeConstants.SeLouverLancedEnd;

            dynamic? feat = request.DieRadiusMm.HasValue
                ? ComInterop.Invoke((object)model.Louvers, "Add", _logger,
                    (object)profile,
                    SeConstants.MmToM(request.DepthMm),
                    depthDir,
                    SeConstants.MmToM(request.HeightMm),
                    heightDir,
                    endType,
                    SeConstants.SeLouverRound,
                    SeConstants.MmToM(request.DieRadiusMm.Value))
                : ComInterop.Invoke((object)model.Louvers, "Add", _logger,
                    (object)profile,
                    SeConstants.MmToM(request.DepthMm),
                    depthDir,
                    SeConstants.MmToM(request.HeightMm),
                    heightDir,
                    endType,
                    SeConstants.SeLouverNoRound);
            if (feat is null)
                throw new InvalidOperationException("Solid Edge failed to create the sheet metal louver.");

            ReferenceResolver.ValidateFeatureStatus(feat, "Louver");
            SketchProfileBuilder.HideProfileSet((object)profile, _logger);
            ReferenceResolver.FitActiveView(doc);

            return new OperationResult(
                true,
                $"Added sheet metal louver (depth {request.DepthMm:F2} mm, height {request.HeightMm:F2} mm, {(request.FormedEnd ? "formed" : "lanced")} end).",
                ComInterop.TryGetName(feat, "Louver"),
                new { LouverCount = (int)model.Louvers.Count });
        }, ct);

    public Task<OperationResult> UnbendSheetMetalAsync(int? referenceFaceIndex = null, int? bendFaceIndex = null, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (referenceFaceIndex.HasValue && referenceFaceIndex.Value < 1)
                throw new ArgumentOutOfRangeException(nameof(referenceFaceIndex), "referenceFaceIndex must be a 1-based face index.");
            if (bendFaceIndex.HasValue && bendFaceIndex.Value < 1)
                throw new ArgumentOutOfRangeException(nameof(bendFaceIndex), "bendFaceIndex must be a 1-based face index.");
            if (referenceFaceIndex.HasValue && bendFaceIndex.HasValue && referenceFaceIndex.Value == bendFaceIndex.Value)
                throw new ArgumentException("referenceFaceIndex and bendFaceIndex cannot refer to the same face.", nameof(bendFaceIndex));

            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "UnbendSheetMetal", SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            EnsureNoPendingNewBody(doc, nameof(UnbendSheetMetalAsync));
            ReferenceResolver.EnsureOrderedMode(doc);
            dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);
            dynamic faces = model.Body.Faces(SeConstants.IgQueryAll);
            int faceCount = (int)faces.Count;

            dynamic? refFace = null;
            int resolvedRefIdx = 0;
            if (referenceFaceIndex.HasValue)
            {
                if (referenceFaceIndex.Value > faceCount)
                    throw new ArgumentOutOfRangeException(nameof(referenceFaceIndex), $"referenceFaceIndex {referenceFaceIndex.Value} is out of range (1..{faceCount}).");
                refFace = faces.Item(referenceFaceIndex.Value);
                if (Convert.ToInt32(refFace.Geometry.Type) != SeConstants.GntPlane)
                    throw new ArgumentException($"Reference face #{referenceFaceIndex.Value} is not planar.", nameof(referenceFaceIndex));
                resolvedRefIdx = referenceFaceIndex.Value;
            }
            else
            {
                double maxArea = -1.0;
                for (int i = 1; i <= faceCount; i++)
                {
                    dynamic f = faces.Item(i);
                    if (Convert.ToInt32(f.Geometry.Type) == SeConstants.GntPlane)
                    {
                        double a = Convert.ToDouble(f.Area);
                        if (a > maxArea) { maxArea = a; refFace = f; resolvedRefIdx = i; }
                    }
                }
            }
            if (refFace is null)
                throw new InvalidOperationException("No planar stationary reference face found on the sheet metal body.");

            dynamic? bendFace = null;
            int resolvedBendIdx = 0;
            if (bendFaceIndex.HasValue)
            {
                if (bendFaceIndex.Value > faceCount)
                    throw new ArgumentOutOfRangeException(nameof(bendFaceIndex), $"bendFaceIndex {bendFaceIndex.Value} is out of range (1..{faceCount}).");
                bendFace = faces.Item(bendFaceIndex.Value);
                if (Convert.ToInt32(bendFace.Geometry.Type) != SeConstants.GntCylinder)
                    throw new ArgumentException($"Bend face #{bendFaceIndex.Value} is not cylindrical.", nameof(bendFaceIndex));
                resolvedBendIdx = bendFaceIndex.Value;
            }
            else
            {
                for (int i = 1; i <= faceCount; i++)
                {
                    dynamic f = faces.Item(i);
                    if (Convert.ToInt32(f.Geometry.Type) == SeConstants.GntCylinder)
                    {
                        bendFace = f;
                        resolvedBendIdx = i;
                        break;
                    }
                }
            }
            if (bendFace is null)
                throw new InvalidOperationException("No cylindrical bend face found on the sheet metal body to unbend.");

            int beforeCount = (int)model.Unbends.Count;
            dynamic? feat = model.Unbends.Add(refFace, bendFace);
            if (feat is null)
                throw new InvalidOperationException($"Solid Edge failed to unbend bend face #{resolvedBendIdx} relative to reference face #{resolvedRefIdx}.");

            ReferenceResolver.ValidateFeatureStatus(feat, "Unbend");
            int afterCount = (int)model.Unbends.Count;
            if (afterCount <= beforeCount)
                throw new InvalidOperationException($"Unbend did not add a feature (Unbends.Count remained {afterCount}).");

            ReferenceResolver.FitActiveView(doc);
            return new OperationResult(
                true,
                $"Unbent bend face #{resolvedBendIdx} relative to planar reference face #{resolvedRefIdx}.",
                ComInterop.TryGetName(feat, $"Unbend_{afterCount}"),
                new { ReferenceFaceIndex = resolvedRefIdx, BendFaceIndex = resolvedBendIdx, UnbendCount = afterCount });
        }, ct);

    public Task<OperationResult> RebendSheetMetalAsync(int? unbentFaceIndex = null, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (unbentFaceIndex.HasValue && unbentFaceIndex.Value < 1)
                throw new ArgumentOutOfRangeException(nameof(unbentFaceIndex), "unbentFaceIndex must be a 1-based face index.");

            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "RebendSheetMetal", SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            EnsureNoPendingNewBody(doc, nameof(RebendSheetMetalAsync));
            ReferenceResolver.EnsureOrderedMode(doc);
            dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);

            int beforeCount = (int)model.Rebends.Count;
            dynamic? feat = null;
            int resolvedFaceIdx = unbentFaceIndex ?? 0;

            if (unbentFaceIndex.HasValue)
            {
                dynamic faces = model.Body.Faces(SeConstants.IgQueryAll);
                int faceCount = (int)faces.Count;
                if (unbentFaceIndex.Value > faceCount)
                    throw new ArgumentOutOfRangeException(nameof(unbentFaceIndex), $"unbentFaceIndex {unbentFaceIndex.Value} is out of range (1..{faceCount}).");
                feat = model.Rebends.Add(faces.Item(unbentFaceIndex.Value));
            }
            else
            {
                int unbendCount = (int)model.Unbends.Count;
                if (unbendCount == 0)
                    throw new InvalidOperationException("No Unbend features exist on the active sheet metal model to rebend.");
                Exception? lastEx = null;
                int totalCheckedFaces = 0;
                for (int ubIdx = unbendCount; ubIdx >= 1 && feat is null; ubIdx--)
                {
                    dynamic unbendFeat = model.Unbends.Item(ubIdx);
                    int ubFaceCount = (int)unbendFeat.Faces(SeConstants.IgQueryAll).Count;
                    for (int i = 1; i <= ubFaceCount; i++)
                    {
                        dynamic currentUbFaces = unbendFeat.Faces(SeConstants.IgQueryAll);
                        if (i > (int)currentUbFaces.Count)
                            break;
                        totalCheckedFaces++;
                        int iterBefore = (int)model.Rebends.Count;
                        try
                        {
                            dynamic? candidate = model.Rebends.Add(currentUbFaces.Item(i));
                            if ((int)model.Rebends.Count > iterBefore && candidate is not null)
                            {
                                try
                                {
                                    ReferenceResolver.ValidateFeatureStatus(candidate, "Rebend");
                                    feat = candidate;
                                    resolvedFaceIdx = i;
                                    break;
                                }
                                catch (Exception valEx)
                                {
                                    lastEx = valEx;
                                    _logger.LogDebug(valEx, "Candidate Rebend on Unbend #{Unbend} face #{Index} failed status check; deleting.", ubIdx, i);
                                    try { candidate.Delete(); } catch (Exception delEx) { _logger.LogWarning(delEx, "Could not delete failed Rebend candidate."); }
                                }
                            }
                        }
                        catch (Exception ex)
                        {
                            lastEx = ex;
                            _logger.LogDebug(ex, "Unbend #{Unbend} face #{Index} is not a rebendable bend zone.", ubIdx, i);
                        }
                    }
                }

                if (feat is null && lastEx is not null)
                    _logger.LogWarning(lastEx, "Auto-resolve Rebend exhausted {Count} face(s) across {Unbends} Unbend feature(s).", totalCheckedFaces, unbendCount);
            }

            int afterCount = (int)model.Rebends.Count;
            if (feat is null || afterCount <= beforeCount)
                throw new InvalidOperationException("Solid Edge could not rebend any unbent bend face (verify the face belongs to a prior Unbend feature).");

            try
            {
                ReferenceResolver.ValidateFeatureStatus(feat, "Rebend");
            }
            catch
            {
                try { feat.Delete(); } catch (Exception delEx) { _logger.LogWarning(delEx, "Could not delete failed Rebend feature."); }
                throw;
            }
            ReferenceResolver.FitActiveView(doc);
            string indexLabel = unbentFaceIndex.HasValue ? $"body face #{resolvedFaceIdx}" : $"unbend-feature face #{resolvedFaceIdx}";
            return new OperationResult(
                true,
                $"Rebent sheet metal unbent bend ({indexLabel}).",
                ComInterop.TryGetName(feat, $"Rebend_{afterCount}"),
                new { ResolvedFaceIndex = resolvedFaceIdx, ResolvedFromUnbendFeature = !unbentFaceIndex.HasValue, RebendCount = afterCount });
        }, ct);

    // === Tier 4: Sheet Metal Forming II (Gussets, Close Corners, Etches) ===

    public Task<OperationResult> AddSheetMetalGussetAsync(SheetMetalGussetRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (request is null)
                throw new ArgumentNullException(nameof(request));
            if (request.BendFaceIndex.HasValue && request.BendFaceIndex.Value < 1)
                throw new ArgumentOutOfRangeException(nameof(request), "BendFaceIndex must be a 1-based positive integer.");
            if (request.BendEdgeIndex.HasValue && request.BendEdgeIndex.Value < 1)
                throw new ArgumentOutOfRangeException(nameof(request), "BendEdgeIndex must be a 1-based positive integer.");
            if (!double.IsFinite(request.DistanceFromEdgeMm) || request.DistanceFromEdgeMm < 0)
                throw new ArgumentOutOfRangeException(nameof(request), "DistanceFromEdgeMm must be a finite non-negative number.");
            if (!double.IsFinite(request.DepthMm) || request.DepthMm <= 0)
                throw new ArgumentOutOfRangeException(nameof(request), "DepthMm must be a finite positive number.");
            if (!double.IsFinite(request.WidthMm) || request.WidthMm <= 0)
                throw new ArgumentOutOfRangeException(nameof(request), "WidthMm must be a finite positive number.");
            if (!double.IsFinite(request.TaperAngleDeg) || request.TaperAngleDeg < 0 || request.TaperAngleDeg >= 89.0)
                throw new ArgumentOutOfRangeException(nameof(request), "TaperAngleDeg must be in [0, 89) degrees.");
            if (!double.IsFinite(request.FormedRadiusMm) || request.FormedRadiusMm <= 0)
                throw new ArgumentOutOfRangeException(nameof(request), "FormedRadiusMm must be a finite positive number.");
            if (request.IncludeRounding)
            {
                if (!double.IsFinite(request.PunchRadiusMm) || request.PunchRadiusMm <= 0)
                    throw new ArgumentOutOfRangeException(nameof(request), "PunchRadiusMm must be a finite positive number when IncludeRounding is true.");
                if (!double.IsFinite(request.DieRadiusMm) || request.DieRadiusMm <= 0)
                    throw new ArgumentOutOfRangeException(nameof(request), "DieRadiusMm must be a finite positive number when IncludeRounding is true.");
            }
            else
            {
                if (!double.IsFinite(request.PunchRadiusMm) || request.PunchRadiusMm < 0)
                    throw new ArgumentOutOfRangeException(nameof(request), "PunchRadiusMm must be a finite non-negative number.");
                if (!double.IsFinite(request.DieRadiusMm) || request.DieRadiusMm < 0)
                    throw new ArgumentOutOfRangeException(nameof(request), "DieRadiusMm must be a finite non-negative number.");
            }

            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "AddSheetMetalGusset", SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            EnsureNoPendingNewBody(doc, nameof(AddSheetMetalGussetAsync));
            ReferenceResolver.EnsureOrderedMode(doc);
            dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);
            dynamic faces = model.Body.Faces(SeConstants.IgQueryAll);
            int faceCount = (int)faces.Count;

            int shapeConst = request.RoundShape ? SeConstants.IgRoundShape : SeConstants.IgSquareShape;
            int roundConst = request.IncludeRounding ? SeConstants.IgIncludeRounding : SeConstants.IgGussetNone;

            dynamic? feat = null;
            int resolvedFaceIdx = 0;
            int resolvedEdgeIdx = 0;

            if (request.BendFaceIndex.HasValue)
            {
                if (request.BendFaceIndex.Value > faceCount)
                    throw new ArgumentOutOfRangeException(nameof(request), $"BendFaceIndex {request.BendFaceIndex.Value} is out of range (1..{faceCount}).");
                dynamic bendFace = faces.Item(request.BendFaceIndex.Value);
                if (Convert.ToInt32(bendFace.Geometry.Type) != SeConstants.GntCylinder)
                    throw new ArgumentException($"Face #{request.BendFaceIndex.Value} is not a cylindrical bend face.", nameof(request));
                resolvedFaceIdx = request.BendFaceIndex.Value;

                dynamic bendEdges = bendFace.Edges;
                int bendEdgeCount = (int)bendEdges.Count;
                if (bendEdgeCount == 0)
                    throw new InvalidOperationException($"Cylindrical bend face #{resolvedFaceIdx} has no edges.");

                if (request.BendEdgeIndex.HasValue)
                {
                    if (request.BendEdgeIndex.Value > bendEdgeCount)
                        throw new ArgumentOutOfRangeException(nameof(request), $"BendEdgeIndex {request.BendEdgeIndex.Value} is out of range (1..{bendEdgeCount}) on bend face #{resolvedFaceIdx}.");
                    int iterBefore = (int)model.Gussets.Count;
                    dynamic edge = bendEdges.Item(request.BendEdgeIndex.Value);
                    feat = model.Gussets.AddByBend(
                        bendFace, edge,
                        SeConstants.MmToM(request.DistanceFromEdgeMm),
                        SeConstants.MmToM(request.DepthMm),
                        SeConstants.MmToM(request.WidthMm),
                        SeConstants.DegToRad(request.TaperAngleDeg),
                        shapeConst,
                        SeConstants.MmToM(request.FormedRadiusMm),
                        roundConst,
                        SeConstants.MmToM(request.PunchRadiusMm),
                        SeConstants.MmToM(request.DieRadiusMm),
                        SeConstants.IgGussetNone, 1, 0.0);
                    if ((int)model.Gussets.Count <= iterBefore)
                        feat = null;
                    resolvedEdgeIdx = request.BendEdgeIndex.Value;
                }
                else
                {
                    feat = TryAddGussetOnBendFaceEdges(model, bendFace, resolvedFaceIdx, request, shapeConst, roundConst, out resolvedEdgeIdx);
                }
            }
            else
            {
                // Auto-resolve across ALL cylindrical faces (so an earlier circular hole does not block a downstream bend face)
                var cylIndices = new List<int>();
                for (int i = 1; i <= faceCount; i++)
                {
                    dynamic f = faces.Item(i);
                    if (Convert.ToInt32(f.Geometry.Type) == SeConstants.GntCylinder)
                        cylIndices.Add(i);
                }
                if (cylIndices.Count == 0)
                    throw new InvalidOperationException("No cylindrical bend face found on the active sheet metal body.");

                foreach (int fi in cylIndices)
                {
                    dynamic bendFace = model.Body.Faces(SeConstants.IgQueryAll).Item(fi);
                    feat = TryAddGussetOnBendFaceEdges(model, bendFace, fi, request, shapeConst, roundConst, out int ei);
                    if (feat is not null)
                    {
                        resolvedFaceIdx = fi;
                        resolvedEdgeIdx = ei;
                        break;
                    }
                }
            }

            if (feat is null)
                throw new InvalidOperationException($"Solid Edge failed to create a sheet metal gusset on any cylindrical bend face (last checked #{resolvedFaceIdx}).");

            try
            {
                ReferenceResolver.ValidateFeatureStatus(feat, "Gusset");
            }
            catch
            {
                try { feat.Delete(); } catch (Exception delEx) { _logger.LogWarning(delEx, "Could not delete failed Gusset feature."); }
                throw;
            }
            ReferenceResolver.FitActiveView(doc);
            int afterCount = (int)model.Gussets.Count;
            return new OperationResult(
                true,
                $"Added {(request.RoundShape ? "round" : "square")} sheet metal gusset (depth {request.DepthMm:F2} mm, width {request.WidthMm:F2} mm) on bend face #{resolvedFaceIdx}.",
                ComInterop.TryGetName(feat, $"Gusset_{afterCount}"),
                new { BendFaceIndex = resolvedFaceIdx, BendEdgeIndex = resolvedEdgeIdx, GussetCount = afterCount });
        }, ct);

    private dynamic? TryAddGussetOnBendFaceEdges(
        dynamic model,
        dynamic bendFace,
        int faceIndex,
        SheetMetalGussetRequest request,
        int shapeConst,
        int roundConst,
        out int resolvedEdgeIdx)
    {
        resolvedEdgeIdx = 0;
        dynamic bendEdges = bendFace.Edges;
        int bendEdgeCount = (int)bendEdges.Count;
        for (int ei = 1; ei <= bendEdgeCount; ei++)
        {
            int iterBefore = (int)model.Gussets.Count;
            try
            {
                dynamic edge = bendFace.Edges.Item(ei);
                dynamic? candidate = model.Gussets.AddByBend(
                    bendFace, edge,
                    SeConstants.MmToM(request.DistanceFromEdgeMm),
                    SeConstants.MmToM(request.DepthMm),
                    SeConstants.MmToM(request.WidthMm),
                    SeConstants.DegToRad(request.TaperAngleDeg),
                    shapeConst,
                    SeConstants.MmToM(request.FormedRadiusMm),
                    roundConst,
                    SeConstants.MmToM(request.PunchRadiusMm),
                    SeConstants.MmToM(request.DieRadiusMm),
                    SeConstants.IgGussetNone, 1, 0.0);
                if (candidate is not null && (int)model.Gussets.Count > iterBefore)
                {
                    try
                    {
                        ReferenceResolver.ValidateFeatureStatus(candidate, "Gusset");
                        resolvedEdgeIdx = ei;
                        return candidate;
                    }
                    catch (Exception valEx)
                    {
                        _logger.LogDebug(valEx, "Candidate Gusset on bend face #{Face} edge #{Edge} failed status check; deleting.", faceIndex, ei);
                        try { candidate.Delete(); }
                        catch (Exception delEx) { _logger.LogWarning(delEx, "Could not delete failed Gusset candidate on face #{Face} edge #{Edge}.", faceIndex, ei); }
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Gusset candidate on bend face #{Face} edge #{Edge} threw.", faceIndex, ei);
            }
        }
        return null;
    }

    public Task<OperationResult> AddSheetMetalCloseCornerAsync(SheetMetalCloseCornerRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (request is null)
                throw new ArgumentNullException(nameof(request));
            if (request.EdgeIndex.HasValue && request.EdgeIndex.Value < 1)
                throw new ArgumentOutOfRangeException(nameof(request), "EdgeIndex must be a 1-based positive integer.");
            if (!Enum.IsDefined(request.ClosureType))
                throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported CloseCornerClosureType: {request.ClosureType}.");
            if (!Enum.IsDefined(request.TreatmentType))
                throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported CloseCornerTreatmentType: {request.TreatmentType}.");
            bool requiresDiameter = request.TreatmentType is CloseCornerTreatmentType.CircularCutout
                or CloseCornerTreatmentType.UCutout
                or CloseCornerTreatmentType.VCutout
                or CloseCornerTreatmentType.SquareCutout;
            if (requiresDiameter && (!double.IsFinite(request.TreatmentDiameterMm) || request.TreatmentDiameterMm <= 0))
                throw new ArgumentOutOfRangeException(nameof(request), "TreatmentDiameterMm must be a finite positive number for cutout treatments.");
            if (!requiresDiameter && (!double.IsFinite(request.TreatmentDiameterMm) || request.TreatmentDiameterMm < 0))
                throw new ArgumentOutOfRangeException(nameof(request), "TreatmentDiameterMm must be a finite non-negative number.");
            if (!double.IsFinite(request.CornerGapMm) || request.CornerGapMm < 0)
                throw new ArgumentOutOfRangeException(nameof(request), "CornerGapMm must be a finite non-negative number.");
            if (!double.IsFinite(request.OverlapRatio) || request.OverlapRatio < 0 || request.OverlapRatio > 1.0)
                throw new ArgumentOutOfRangeException(nameof(request), "OverlapRatio must be in [0, 1].");

            int closureConst = request.ClosureType == CloseCornerClosureType.OverlapFaces
                ? SeConstants.SeCloseCornerOverlapFaces
                : SeConstants.SeCloseCornerCloseFaces;
            int treatmentConst = request.TreatmentType switch
            {
                CloseCornerTreatmentType.Off => SeConstants.SeCloseCornerTreatmentOff,
                CloseCornerTreatmentType.Intersect => SeConstants.SeCloseCornerTreatmentIntersect,
                CloseCornerTreatmentType.CircularCutout => SeConstants.SeCloseCornerTreatmentCircularCutout,
                CloseCornerTreatmentType.UCutout => SeConstants.SeCloseCornerTreatmentUCutout,
                CloseCornerTreatmentType.VCutout => SeConstants.SeCloseCornerTreatmentVCutout,
                CloseCornerTreatmentType.SquareCutout => SeConstants.SeCloseCornerTreatmentSquareCutout,
                CloseCornerTreatmentType.Miter => SeConstants.SeCloseCornerTreatmentMiter,
                _ => throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported CloseCornerTreatmentType: {request.TreatmentType}.")
            };

            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "AddSheetMetalCloseCorner", SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            EnsureNoPendingNewBody(doc, nameof(AddSheetMetalCloseCornerAsync));
            ReferenceResolver.EnsureOrderedMode(doc);
            dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);
            int beforeCount = (int)model.CloseCorners.Count;

            dynamic? feat = null;
            int resolvedEdgeIdx = 0;

            if (request.EdgeIndex.HasValue)
            {
                dynamic allEdges = model.Body.Edges(SeConstants.IgQueryAll);
                int edgeCount = (int)allEdges.Count;
                if (request.EdgeIndex.Value > edgeCount)
                    throw new ArgumentOutOfRangeException(nameof(request), $"EdgeIndex {request.EdgeIndex.Value} is out of range (1..{edgeCount}).");
                dynamic edge = allEdges.Item(request.EdgeIndex.Value);
                feat = ComInterop.Invoke(
                    (object)model.CloseCorners, "Add", _logger,
                    (object)edge,
                    closureConst,
                    treatmentConst,
                    SeConstants.MmToM(request.TreatmentDiameterMm),
                    SeConstants.MmToM(request.CornerGapMm),
                    request.OverlapRatio);
                if ((int)model.CloseCorners.Count <= beforeCount)
                    feat = null;
                resolvedEdgeIdx = request.EdgeIndex.Value;
            }
            else
            {
                // Auto-resolve a valid 2-bend corner edge (re-fetching Edges & Count each iteration in case candidate deletion mutates topology)
                int initialEdgeCount = (int)model.Body.Edges(SeConstants.IgQueryAll).Count;
                Exception? lastEx = null;
                for (int ei = 1; ei <= initialEdgeCount; ei++)
                {
                    dynamic currentEdges = model.Body.Edges(SeConstants.IgQueryAll);
                    if (ei > (int)currentEdges.Count)
                        break;
                    int iterBefore = (int)model.CloseCorners.Count;
                    try
                    {
                        dynamic edge = currentEdges.Item(ei);
                        dynamic? candidate = ComInterop.Invoke(
                            (object)model.CloseCorners, "Add", _logger,
                            (object)edge,
                            closureConst,
                            treatmentConst,
                            SeConstants.MmToM(request.TreatmentDiameterMm),
                            SeConstants.MmToM(request.CornerGapMm),
                            request.OverlapRatio);
                        if (candidate is not null && (int)model.CloseCorners.Count > iterBefore)
                        {
                            try
                            {
                                ReferenceResolver.ValidateFeatureStatus(candidate, "CloseCorner");
                                feat = candidate;
                                resolvedEdgeIdx = ei;
                                break;
                            }
                            catch (Exception valEx)
                            {
                                lastEx = valEx;
                                _logger.LogDebug(valEx, "Candidate CloseCorner on edge #{Edge} failed status check; deleting.", ei);
                                try { candidate.Delete(); }
                                catch (Exception delEx) { _logger.LogWarning(delEx, "Could not delete failed CloseCorner candidate on edge #{Edge}.", ei); }
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        lastEx = ex;
                        _logger.LogDebug(ex, "CloseCorner candidate on edge #{Edge} threw.", ei);
                    }
                }
                if (feat is null && lastEx is not null)
                    _logger.LogWarning(lastEx, "Auto-resolve CloseCorner exhausted {Count} body edges.", initialEdgeCount);
            }

            if (feat is null)
                throw new InvalidOperationException("Solid Edge could not create a Close 2-Bend Corner feature (verify the sheet metal part has two adjacent flanges meeting at a corner).");

            try
            {
                ReferenceResolver.ValidateFeatureStatus(feat, "CloseCorner");
            }
            catch
            {
                try { feat.Delete(); } catch (Exception delEx) { _logger.LogWarning(delEx, "Could not delete failed CloseCorner feature."); }
                throw;
            }
            ReferenceResolver.FitActiveView(doc);
            int afterCount = (int)model.CloseCorners.Count;
            return new OperationResult(
                true,
                $"Closed 2-bend corner on edge #{resolvedEdgeIdx} ({request.ClosureType}, treatment {request.TreatmentType}, gap {request.CornerGapMm:F2} mm).",
                ComInterop.TryGetName(feat, $"CloseCorner_{afterCount}"),
                new { EdgeIndex = resolvedEdgeIdx, CloseCornerCount = afterCount });
        }, ct);

    public Task<OperationResult> AddSheetMetalEtchAsync(SheetMetalEtchRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (request is null)
                throw new ArgumentNullException(nameof(request));
            int minPts = request.ClosedProfile ? 3 : 2;
            if (request.PathPointsMm is null || request.PathPointsMm.Count < minPts)
                throw new ArgumentException($"Sheet metal etch requires at least {minPts} points.", nameof(request));
            if (!double.IsFinite(request.PlaneOffsetMm))
                throw new ArgumentOutOfRangeException(nameof(request), "PlaneOffsetMm must be finite.");

            for (int i = 0; i < request.PathPointsMm.Count; i++)
            {
                var pt = request.PathPointsMm[i];
                if (pt is null)
                    throw new ArgumentException($"Etch point at index {i} cannot be null.", nameof(request));
                if (!double.IsFinite(pt.X) || !double.IsFinite(pt.Y))
                    throw new ArgumentOutOfRangeException(nameof(request), $"Etch point at index {i} must have finite coordinates.");
            }
            int segCount = request.ClosedProfile ? request.PathPointsMm.Count : request.PathPointsMm.Count - 1;
            for (int i = 0; i < segCount; i++)
            {
                var p1 = request.PathPointsMm[i];
                var p2 = request.PathPointsMm[(i + 1) % request.PathPointsMm.Count];
                if (double.Hypot(p2.X - p1.X, p2.Y - p1.Y) < 1e-4)
                    throw new ArgumentException($"Etch path segment {i} has zero length.", nameof(request));
            }

            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "AddSheetMetalEtch", SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            EnsureNoPendingNewBody(doc, nameof(AddSheetMetalEtchAsync));
            ReferenceResolver.EnsureOrderedMode(doc);
            dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);
            dynamic refPlane = ReferenceResolver.ResolveRefPlane(doc, request.Plane, request.PlaneOffsetMm);

            var builder = SketchProfileBuilder.Begin((object)doc, (object)refPlane, _logger);
            BuiltProfile built = request.ClosedProfile
                ? builder.AddClosedPolygon(request.PathPointsMm).CompleteClosed("SheetMetalEtch")
                : builder.AddOpenPolyline(request.PathPointsMm).CompleteOpen("SheetMetalEtch");

            int beforeCount = (int)model.Etches.Count;
            dynamic? feat = ComInterop.Invoke((object)model.Etches, "Add", _logger, (object)built.Profile);
            if (feat is null)
                throw new InvalidOperationException("Solid Edge failed to create the sheet metal etch feature.");

            ReferenceResolver.ValidateFeatureStatus(feat, "Etch");
            int afterCount = (int)model.Etches.Count;
            if (afterCount <= beforeCount)
                throw new InvalidOperationException($"Etches.Add did not add a feature (count remained {afterCount}).");

            built.Hide();
            ReferenceResolver.FitActiveView(doc);
            return new OperationResult(
                true,
                $"Added sheet metal etch ({segCount} segment(s), {(request.ClosedProfile ? "closed" : "open")}).",
                ComInterop.TryGetName(feat, $"Etch_{afterCount}"),
                new { EtchCount = afterCount, SegmentCount = segCount });
        }, ct);

    private static void ValidateClosedProfileShape(
        string shapeType, double cx, double cy, double? dia, double? width, double? depth, IReadOnlyList<Point2D>? poly)
    {
        if (string.IsNullOrWhiteSpace(shapeType))
            throw new ArgumentException("ShapeType is required (Circle, Rectangle, or Polygon).", nameof(shapeType));
        if (!double.IsFinite(cx) || !double.IsFinite(cy))
            throw new ArgumentOutOfRangeException(nameof(cx), "Profile center coordinates must be finite.");

        if (shapeType.Equals("Circle", StringComparison.OrdinalIgnoreCase))
        {
            if (!dia.HasValue || !double.IsFinite(dia.Value) || dia.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(dia), "Circle profile requires a finite positive DiameterMm.");
        }
        else if (shapeType.Equals("Rectangle", StringComparison.OrdinalIgnoreCase))
        {
            if (!width.HasValue || !double.IsFinite(width.Value) || width.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(width), "Rectangle profile requires a finite positive WidthMm.");
            if (!depth.HasValue || !double.IsFinite(depth.Value) || depth.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(depth), "Rectangle profile requires a finite positive DepthMm.");
        }
        else if (shapeType.Equals("Polygon", StringComparison.OrdinalIgnoreCase))
        {
            if (poly is null || poly.Count < 3)
                throw new ArgumentException("Polygon profile requires at least 3 points.", nameof(poly));
            foreach (var p in poly)
            {
                if (p is null || !double.IsFinite(p.X) || !double.IsFinite(p.Y))
                    throw new ArgumentOutOfRangeException(nameof(poly), "All polygon points must be non-null with finite coordinates.");
            }
            for (int i = 0; i < poly.Count; i++)
            {
                var p1 = poly[i];
                var p2 = poly[(i + 1) % poly.Count];
                if (double.Hypot(p2.X - p1.X, p2.Y - p1.Y) < 1e-4)
                    throw new ArgumentException($"Polygon segment {i} has zero length.", nameof(poly));
            }
        }
        else
        {
            throw new ArgumentException($"Unsupported ShapeType '{shapeType}'. Expected 'Circle', 'Rectangle', or 'Polygon'.", nameof(shapeType));
        }
    }

    private BuiltProfile BuildClosedSheetMetalProfile(
        dynamic doc, dynamic refPlane, string shapeType, double cx, double cy, double? dia, double? width, double? depth, IReadOnlyList<Point2D>? poly, string label)
    {
        var builder = SketchProfileBuilder.Begin((object)doc, (object)refPlane, _logger);
        if (shapeType.Equals("Circle", StringComparison.OrdinalIgnoreCase))
            builder.AddCircle(cx, cy, dia!.Value);
        else if (shapeType.Equals("Rectangle", StringComparison.OrdinalIgnoreCase))
            builder.AddRectangle(cx, cy, width!.Value, depth!.Value);
        else
            builder.AddClosedPolygon(poly!);

        return builder.CompleteClosed(label);
    }
}
