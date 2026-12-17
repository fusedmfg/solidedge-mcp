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

    public Task<SheetMetalBendTableResult> GetSheetMetalBendTableAsync(CancellationToken ct = default) =>
        _session.RunOnStaAsync<SheetMetalBendTableResult>(() =>
        {
            dynamic doc = GetActiveDoc();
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
            try { profile.Visible = false; } catch { }
            ReferenceResolver.FitActiveView(doc);
            return new OperationResult(
                true,
                $"Added {request.OffsetMm:F2} mm sheet metal jog.",
                ComInterop.TryGetName(jog, "Jog"));
        }, ct);

    public Task<OperationResult> AddContourFlangeAsync(ContourFlangeRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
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
            int projSide = request.FlipProjectionSide ? SeConstants.IgLeft : SeConstants.IgRight;

            dynamic model = doc.Models.AddBaseContourFlange(
                profile,
                thickSide,
                SeConstants.IgFinite,
                projSide,
                SeConstants.MmToM(request.WidthMm),
                SeConstants.MmToM(request.BendRadiusMm));

            ReferenceResolver.ValidateBaseModel(model, "BaseContourFlange");
            try { profile.Visible = false; } catch { }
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
}
