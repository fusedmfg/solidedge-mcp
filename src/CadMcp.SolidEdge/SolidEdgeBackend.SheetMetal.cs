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
            try { profile.Visible = false; } catch { }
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
                dynamic latestUnbend = model.Unbends.Item(unbendCount);
                dynamic ubFaces = latestUnbend.Faces(SeConstants.IgQueryAll);
                int ubFaceCount = (int)ubFaces.Count;
                Exception? lastEx = null;
                for (int i = 1; i <= ubFaceCount; i++)
                {
                    try
                    {
                        dynamic? candidate = model.Rebends.Add(ubFaces.Item(i));
                        if ((int)model.Rebends.Count > beforeCount && candidate is not null)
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
                                _logger.LogDebug(valEx, "Candidate Rebend on Unbend face #{Index} failed status check; deleting.", i);
                                try { candidate.Delete(); } catch (Exception delEx) { _logger.LogDebug(delEx, "Could not delete failed Rebend candidate."); }
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        lastEx = ex;
                        _logger.LogDebug(ex, "Unbend face #{Index} is not a rebendable bend zone.", i);
                    }
                }

                if (feat is null && lastEx is not null)
                    _logger.LogWarning(lastEx, "Auto-resolve Rebend exhausted {Count} Unbend faces.", ubFaceCount);
            }

            int afterCount = (int)model.Rebends.Count;
            if (feat is null || afterCount <= beforeCount)
                throw new InvalidOperationException("Solid Edge could not rebend any unbent bend face (verify the face belongs to a prior Unbend feature).");

            ReferenceResolver.ValidateFeatureStatus(feat, "Rebend");
            ReferenceResolver.FitActiveView(doc);
            string indexLabel = unbentFaceIndex.HasValue ? $"body face #{resolvedFaceIdx}" : $"unbend-feature face #{resolvedFaceIdx}";
            return new OperationResult(
                true,
                $"Rebent sheet metal unbent bend ({indexLabel}).",
                ComInterop.TryGetName(feat, $"Rebend_{afterCount}"),
                new { ResolvedFaceIndex = resolvedFaceIdx, ResolvedFromUnbendFeature = !unbentFaceIndex.HasValue, RebendCount = afterCount });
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
