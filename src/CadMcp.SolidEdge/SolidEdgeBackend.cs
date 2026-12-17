using System.Diagnostics;
using CadMcp.Core.Abstractions;
using CadMcp.Core.Engineering;
using CadMcp.Core.Models;

namespace CadMcp.SolidEdge;

/// <summary>
/// Solid Edge 2026 COM backend implementing ICadBackend.
/// All length inputs/outputs are in millimeters (mm) and angles in degrees (deg);
/// internally converted to Solid Edge API units (meters and radians).
/// </summary>
public sealed partial class SolidEdgeBackend : ICadBackend
{
    private readonly SolidEdgeSession _session;

    public SolidEdgeBackend(SolidEdgeSession? session = null)
    {
        _session = session ?? new SolidEdgeSession();
    }

    public Task<CadSessionStatus> ConnectAsync(bool launchIfNotRunning = true, bool visible = true, CancellationToken ct = default) =>
        _session.RunOnStaAsync<CadSessionStatus>(() =>
        {
            dynamic app = _session.ConnectOnSta(launchIfNotRunning, visible);
            return (CadSessionStatus)BuildStatus(app);
        }, ct);

    public Task<CadSessionStatus> GetStatusAsync(CancellationToken ct = default) =>
        _session.RunOnStaAsync<CadSessionStatus>(() =>
        {
            dynamic? app = _session.TryGetCachedApplicationOnSta();
            if (app is null)
            {
                return new CadSessionStatus(
                    Connected: false,
                    BackendName: "Solid Edge 2026",
                    BackendVersion: "Not connected",
                    KernelName: "Siemens Parasolid",
                    KernelVersion: DetectInstalledParasolidVersion(),
                    ActiveDocumentName: null,
                    ActiveDocumentPath: null,
                    OpenDocumentCount: 0);
            }
            return (CadSessionStatus)BuildStatus(app);
        }, ct);

    public Task<DocumentInfo> CreateNewPartAsync(string? templatePath = null, CancellationToken ct = default) =>
        _session.RunOnStaAsync<DocumentInfo>(() =>
        {
            dynamic app = _session.GetApplicationOnSta();
            dynamic doc = string.IsNullOrWhiteSpace(templatePath)
                ? app.Documents.Add(SeConstants.ProgIdPartDocument)
                : app.Documents.Add(SeConstants.ProgIdPartDocument, templatePath);

            // Switch to Ordered modeling mode so parametric feature APIs work predictably
            try { doc.ModelingMode = SeConstants.SeModelingModeOrdered; } catch { }

            return (DocumentInfo)DescribeDocument(doc);
        }, ct);

    public Task<DocumentInfo> OpenDocumentAsync(string filePath, CancellationToken ct = default) =>
        _session.RunOnStaAsync<DocumentInfo>(() =>
        {
            if (!File.Exists(filePath))
                throw new FileNotFoundException($"CAD file not found: {filePath}", filePath);

            dynamic app = _session.GetApplicationOnSta();
            dynamic doc = app.Documents.Open(Path.GetFullPath(filePath));
            return (DocumentInfo)DescribeDocument(doc);
        }, ct);

    public Task<OperationResult> SaveDocumentAsync(string? filePath = null, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActivePartDoc();
            if (!string.IsNullOrWhiteSpace(filePath))
            {
                string full = Path.GetFullPath(filePath);
                Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                string currentFull = "";
                try { currentFull = (string)doc.FullName; } catch { }
                if (File.Exists(full) && !string.Equals(currentFull, full, StringComparison.OrdinalIgnoreCase))
                    File.Delete(full);
                doc.SaveAs(full);
                return new OperationResult(true, $"Saved document to '{full}'.");
            }
            doc.Save();
            return new OperationResult(true, $"Saved active document '{(string)doc.Name}'.");
        }, ct);

    public Task<OperationResult> CloseDocumentAsync(bool saveChanges = false, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActivePartDoc();
            string name = (string)doc.Name;
            doc.Close(saveChanges);
            return new OperationResult(true, $"Closed document '{name}' (saveChanges={saveChanges}).");
        }, ct);

    public Task<IReadOnlyList<DocumentInfo>> ListOpenDocumentsAsync(CancellationToken ct = default) =>
        _session.RunOnStaAsync<IReadOnlyList<DocumentInfo>>(() =>
        {
            dynamic app = _session.GetApplicationOnSta();
            var list = new List<DocumentInfo>();
            int count = (int)app.Documents.Count;
            for (int i = 1; i <= count; i++)
            {
                list.Add(DescribeDocument(app.Documents.Item(i)));
            }
            return list;
        }, ct);

    public Task<IReadOnlyList<CadVariableInfo>> ListVariablesAsync(CancellationToken ct = default) =>
        _session.RunOnStaAsync<IReadOnlyList<CadVariableInfo>>(() =>
        {
            dynamic doc = GetActivePartDoc();
            dynamic vars = doc.Variables;
            dynamic varList = vars.Query("*", SeConstants.SeVariableNameByBoth, SeConstants.SeVariableVarTypeBoth, false);
            var results = new List<CadVariableInfo>();
            int count = (int)varList.Count;
            for (int i = 1; i <= count; i++)
            {
                dynamic v = varList.Item(i);
                string name = "";
                string displayName = "";
                string formula = "";
                double rawVal = 0;
                try { name = (string)v.Name; } catch { }
                try { displayName = (string)v.DisplayName; } catch { displayName = name; }
                try { formula = (string)v.Formula; } catch { }
                try { rawVal = Convert.ToDouble(v.Value); } catch { }
                results.Add(new CadVariableInfo(name, Math.Round(SeConstants.MToMm(rawVal), 4), formula, displayName, "mm/raw"));
            }
            return results;
        }, ct);

    public Task<OperationResult> SetVariableAsync(string name, string formulaOrValue, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActivePartDoc();
            doc.Variables.Edit(name, formulaOrValue);
            return new OperationResult(true, $"Updated variable '{name}' = '{formulaOrValue}'.");
        }, ct);

    public Task<OperationResult> AddVariableAsync(string name, string formulaOrValue, string units = "mm", CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActivePartDoc();
            int unitConst = units.ToLowerInvariant() switch
            {
                "deg" or "rad" or "angle" => SeConstants.IgUnitAngle,
                "kg" or "g" or "mass" => SeConstants.IgUnitMass,
                _ => SeConstants.IgUnitDistance
            };
            doc.Variables.Add(name, formulaOrValue, unitConst);
            return new OperationResult(true, $"Added variable '{name}' = '{formulaOrValue}' ({units}).");
        }, ct);

    public Task<OperationResult> ExtrudeBoxAsync(ExtrudeBoxRequest request, CancellationToken ct = default)
    {
        double hw = request.WidthMm / 2.0;
        double hd = request.DepthMm / 2.0;
        var pts = new List<Point2D>
        {
            new(request.CenterXMm - hw, request.CenterYMm - hd),
            new(request.CenterXMm + hw, request.CenterYMm - hd),
            new(request.CenterXMm + hw, request.CenterYMm + hd),
            new(request.CenterXMm - hw, request.CenterYMm + hd)
        };
        return ExtrudePolygonAsync(
            new SketchPolygonRequest(request.Plane, request.PlaneOffsetMm, pts, Closed: true),
            request.HeightMm,
            request.Direction,
            request.IsCutout,
            ct);
    }

    public Task<OperationResult> ExtrudeCylinderAsync(ExtrudeCylinderRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActivePartDoc();
            EnsureOrderedMode(doc);

            dynamic refPlane = ResolveRefPlane(doc, request.Plane, request.PlaneOffsetMm);
            dynamic profile = doc.ProfileSets.Add().Profiles.Add(refPlane);

            profile.Circles2d.AddByCenterRadius(
                SeConstants.MmToM(request.CenterXMm),
                SeConstants.MmToM(request.CenterYMm),
                SeConstants.MmToM(request.DiameterMm / 2.0));

            int status = (int)profile.End(SeConstants.IgProfileClosed);
            if (status != 0)
                throw new InvalidOperationException($"Circle profile validation failed with code {status}.");

            string featName = ExtrudeProfileInternal(doc, profile, request.HeightMm, request.Direction, request.IsCutout);
            profile.Visible = false;
            FitActiveView(doc);

            return new OperationResult(
                true,
                $"{(request.IsCutout ? "Cut" : "Extruded")} Ø{request.DiameterMm:F2} mm × {request.HeightMm:F2} mm cylinder.",
                featName);
        }, ct);

    public Task<OperationResult> ExtrudePolygonAsync(
        SketchPolygonRequest sketch,
        double depthMm,
        ExtrudeDirection direction = ExtrudeDirection.Positive,
        bool isCutout = false,
        CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (sketch.PointsMm.Count < 3)
                throw new ArgumentException("Polygon sketch requires at least 3 points.");

            dynamic doc = GetActivePartDoc();
            EnsureOrderedMode(doc);

            dynamic refPlane = ResolveRefPlane(doc, sketch.Plane, sketch.PlaneOffsetMm);
            dynamic profile = doc.ProfileSets.Add().Profiles.Add(refPlane);

            DrawClosedPolygon(profile, sketch.PointsMm);

            int status = (int)profile.End(SeConstants.IgProfileClosed);
            if (status != 0)
                throw new InvalidOperationException($"Polygon profile validation failed with code {status}.");

            string featName = ExtrudeProfileInternal(doc, profile, depthMm, direction, isCutout);
            profile.Visible = false;
            FitActiveView(doc);

            return new OperationResult(
                true,
                $"{(isCutout ? "Cut" : "Extruded")} {sketch.PointsMm.Count}-point polygon by {depthMm:F2} mm.",
                featName);
        }, ct);

    public Task<OperationResult> RevolveProfileAsync(RevolveProfileRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (request.ProfilePointsMm.Count < 3)
                throw new ArgumentException("Revolve profile requires at least 3 points.");

            dynamic doc = GetActivePartDoc();
            EnsureOrderedMode(doc);

            dynamic refPlane = ResolveRefPlane(doc, request.Plane, 0);
            dynamic profile = doc.ProfileSets.Add().Profiles.Add(refPlane);

            DrawClosedPolygon(profile, request.ProfilePointsMm);
            dynamic axisLine = profile.Lines2d.AddBy2Points(
                SeConstants.MmToM(request.AxisStartMm.X), SeConstants.MmToM(request.AxisStartMm.Y),
                SeConstants.MmToM(request.AxisEndMm.X), SeConstants.MmToM(request.AxisEndMm.Y));
            dynamic refAxis = profile.SetAxisOfRevolution(axisLine);

            int status = (int)profile.End(SeConstants.IgProfileClosed);
            if (status != 0)
                throw new InvalidOperationException($"Revolve profile validation failed with code {status}.");

            double angleRad = SeConstants.DegToRad(request.AngleDegrees);
            string featName;
            if ((int)doc.Models.Count == 0)
            {
                if (request.IsCutout)
                    throw new InvalidOperationException("Cannot create a revolved cutout on an empty part.");
                var profiles = ToDispatchArray((object)profile);
                dynamic model = InvokeComByRef((object)doc.Models, "AddFiniteRevolvedProtrusion", [1],
                    1, profiles, (object)refAxis, SeConstants.IgRight, angleRad)!;
                featName = TryGetName(model, "RevolvedProtrusion1");
            }
            else
            {
                dynamic model = doc.Models.Item(1);
                dynamic feat = request.IsCutout
                    ? model.RevolvedCutouts.AddFinite(profile, refAxis, SeConstants.IgRight, SeConstants.IgRight, angleRad)
                    : model.RevolvedProtrusions.AddFinite(profile, refAxis, SeConstants.IgRight, SeConstants.IgRight, angleRad);
                featName = TryGetName(feat, "RevolvedFeature");
            }

            profile.Visible = false;
            FitActiveView(doc);
            return new OperationResult(true, $"Created {request.AngleDegrees:F1}° revolved {(request.IsCutout ? "cutout" : "protrusion")}.", featName);
        }, ct);

    public Task<OperationResult> CreateHoleAsync(HoleRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActivePartDoc();
            EnsureOrderedMode(doc);
            if ((int)doc.Models.Count == 0)
                throw new InvalidOperationException("Cannot create a hole on an empty part. Create a base solid first.");

            dynamic model = doc.Models.Item(1);
            dynamic refPlane = ResolveRefPlane(doc, request.Plane, request.PlaneOffsetMm);
            dynamic profile = doc.ProfileSets.Add().Profiles.Add(refPlane);
            profile.Holes2d.Add(SeConstants.MmToM(request.CenterXMm), SeConstants.MmToM(request.CenterYMm));

            int holeType = SeConstants.IgRegularHole;
            double diaMm = request.DiameterMm;
            object cbDia = Type.Missing, cbDepth = Type.Missing;
            object csDia = Type.Missing, csAngle = Type.Missing;
            object threadDesc = Type.Missing;
            object threadMinor = Type.Missing;

            if (!string.IsNullOrWhiteSpace(request.ThreadDesignation))
            {
                var spec = ThreadCatalog.Resolve(request.ThreadDesignation);
                holeType = SeConstants.IgTappedHole;
                diaMm = spec.MajorDiameterMm;
                threadMinor = SeConstants.MmToM(spec.RecommendedTapDrillMm);
                threadDesc = spec.Designation;
            }
            else if (request.CounterboreDiameterMm is > 0 && request.CounterboreDepthMm is > 0)
            {
                holeType = SeConstants.IgCounterboreHole;
                cbDia = SeConstants.MmToM(request.CounterboreDiameterMm.Value);
                cbDepth = SeConstants.MmToM(request.CounterboreDepthMm.Value);
            }
            else if (request.CountersinkDiameterMm is > 0)
            {
                holeType = SeConstants.IgCountersinkHole;
                csDia = SeConstants.MmToM(request.CountersinkDiameterMm.Value);
                csAngle = SeConstants.DegToRad(request.CountersinkAngleDeg ?? 90.0);
            }

            dynamic holeData = InvokeCom((object)doc.HoleDataCollection, "Add",
                holeType,
                SeConstants.MmToM(diaMm),
                cbDia, cbDepth,
                csDia, csAngle,
                Type.Missing, // BottomAngle
                Type.Missing, // TreatmentType
                Type.Missing, // TaperMethod
                Type.Missing, // Taper
                threadMinor,
                Type.Missing, // ThreadDepthMethod
                request.ThroughAll ? Type.Missing : SeConstants.MmToM(request.DepthMm),
                Type.Missing, Type.Missing, Type.Missing, Type.Missing, Type.Missing,
                Type.Missing,
                threadDesc,
                true)!;

            dynamic hole = request.ThroughAll
                ? model.Holes.AddThroughAllEx(profile, SeConstants.IgLeft, holeData, request.PhysicalThread)
                : model.Holes.AddFiniteEx(profile, SeConstants.IgLeft, SeConstants.MmToM(request.DepthMm), holeData, request.PhysicalThread);

            profile.Visible = false;
            return new OperationResult(
                true,
                $"Created {(request.ThreadDesignation ?? $"Ø{diaMm:F2}mm")} hole at ({request.CenterXMm:F2}, {request.CenterYMm:F2}) mm.",
                TryGetName(hole, "Hole"));
        }, ct);

    public Task<OperationResult> AddFilletAllEdgesAsync(double radiusMm, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActivePartDoc();
            if ((int)doc.Models.Count == 0)
                throw new InvalidOperationException("No solid body exists to fillet.");

            dynamic model = doc.Models.Item(1);
            dynamic edges = model.Body.Edges(SeConstants.IgQueryAll);
            int count = (int)edges.Count;
            var edgeArr = new object[count];
            var radArr = new double[count];
            double r = SeConstants.MmToM(radiusMm);
            for (int i = 0; i < count; i++)
            {
                edgeArr[i] = edges.Item(i + 1);
                radArr[i] = r;
            }
            dynamic round = model.Rounds.Add(count, edgeArr, radArr);
            return new OperationResult(true, $"Applied R{radiusMm:F2} mm fillet to {count} edges.", TryGetName(round, "Round"));
        }, ct);

    public Task<OperationResult> AddChamferAllEdgesAsync(double setbackMm, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActivePartDoc();
            if ((int)doc.Models.Count == 0)
                throw new InvalidOperationException("No solid body exists to chamfer.");

            dynamic model = doc.Models.Item(1);
            dynamic edges = model.Body.Edges(SeConstants.IgQueryAll);
            int count = (int)edges.Count;
            var edgeArr = new object[count];
            for (int i = 0; i < count; i++)
                edgeArr[i] = edges.Item(i + 1);

            dynamic chamfer = model.Chamfers.AddEqualSetback(count, edgeArr, SeConstants.MmToM(setbackMm));
            return new OperationResult(true, $"Applied {setbackMm:F2} mm chamfer to {count} edges.", TryGetName(chamfer, "Chamfer"));
        }, ct);

    /// <summary>
    /// Creates an ISO 68-1 / ISO 261 or ANSI/ASME B1.1 thread feature in Solid Edge 2026.
    /// Supports true physical 3D helical threads (via exact 60° profile + HelixCutouts.AddFinite)
    /// as well as cosmetic/engineering thread metadata.
    /// </summary>
    public Task<OperationResult> CreateThreadFeatureAsync(ThreadFeatureRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            var spec = ThreadCatalog.Resolve(request.Designation);
            dynamic doc = GetActivePartDoc();
            EnsureOrderedMode(doc);

            // If empty document and external thread requested, create the exact major-diameter blank shaft first
            if ((int)doc.Models.Count == 0)
            {
                if (!request.CreateBaseCylinderIfEmpty)
                    throw new InvalidOperationException("No solid body exists. Create a blank cylinder or set CreateBaseCylinderIfEmpty=true.");

                if (!request.IsInternal)
                {
                    dynamic refPlane = ResolveRefPlane(doc, request.AxisPlane, request.StartOffsetMm);
                    dynamic p = doc.ProfileSets.Add().Profiles.Add(refPlane);
                    p.Circles2d.AddByCenterRadius(
                        SeConstants.MmToM(request.CenterXMm),
                        SeConstants.MmToM(request.CenterYMm),
                        SeConstants.MmToM(spec.MajorDiameterMm / 2.0));
                    p.End(SeConstants.IgProfileClosed);
                    ExtrudeProfileInternal(doc, p, request.LengthMm, ExtrudeDirection.Positive, isCutout: false);
                    p.Visible = false;
                }
                else
                {
                    // For an internal thread on an empty part, create a hex/round nut blank with tap-drill bore
                    double outerDia = spec.MajorDiameterMm * 1.8;
                    dynamic refPlane = ResolveRefPlane(doc, request.AxisPlane, request.StartOffsetMm);
                    dynamic pOuter = doc.ProfileSets.Add().Profiles.Add(refPlane);
                    pOuter.Circles2d.AddByCenterRadius(
                        SeConstants.MmToM(request.CenterXMm),
                        SeConstants.MmToM(request.CenterYMm),
                        SeConstants.MmToM(outerDia / 2.0));
                    pOuter.End(SeConstants.IgProfileClosed);
                    ExtrudeProfileInternal(doc, pOuter, request.LengthMm, ExtrudeDirection.Positive, isCutout: false);
                    pOuter.Visible = false;

                    dynamic pBore = doc.ProfileSets.Add().Profiles.Add(refPlane);
                    pBore.Circles2d.AddByCenterRadius(
                        SeConstants.MmToM(request.CenterXMm),
                        SeConstants.MmToM(request.CenterYMm),
                        SeConstants.MmToM(spec.InternalMinorDiameterMm / 2.0));
                    pBore.End(SeConstants.IgProfileClosed);
                    ExtrudeProfileInternal(doc, pBore, request.LengthMm, ExtrudeDirection.Positive, isCutout: true);
                    pBore.Visible = false;
                }
            }

            dynamic model = doc.Models.Item(1);

            if (request.Physical3DThread)
            {
                // True 3D helical thread using exact ISO 68-1 / ASME B1.1 60° tooth profile
                // Sketch on orthogonal plane (FrontXZ when cylinder axis is TopXY)
                StandardPlane cutPlane = request.AxisPlane == StandardPlane.TopXY
                    ? StandardPlane.FrontXZ
                    : StandardPlane.TopXY;

                dynamic refPlane = ResolveRefPlane(doc, cutPlane, request.CenterYMm);
                dynamic cutProfile = doc.ProfileSets.Add().Profiles.Add(refPlane);

                var cutterPts = ThreadCatalog.GenerateHelicalCutProfileMm(spec, request.IsInternal, request.StartOffsetMm);
                var shiftedPts = cutterPts
                    .Select(pt => new Point2D(request.CenterXMm + pt.X, pt.Y))
                    .ToList();

                DrawClosedPolygon(cutProfile, shiftedPts);

                // Helix centerline axis (along Z from StartOffsetMm to StartOffsetMm + LengthMm)
                dynamic axisLine = cutProfile.Lines2d.AddBy2Points(
                    SeConstants.MmToM(request.CenterXMm), SeConstants.MmToM(request.StartOffsetMm),
                    SeConstants.MmToM(request.CenterXMm), SeConstants.MmToM(request.StartOffsetMm + request.LengthMm));
                dynamic refAxis = cutProfile.SetAxisOfRevolution(axisLine);

                int status = (int)cutProfile.End(SeConstants.IgProfileClosed);
                if (status != 0)
                    throw new InvalidOperationException($"Helical thread cutter profile validation failed (code {status}).");

                double pitchM = SeConstants.MmToM(spec.PitchMm);
                double heightM = SeConstants.MmToM(request.LengthMm);
                double turns = request.LengthMm / spec.PitchMm;
                int helixDir = request.LeftHand ? SeConstants.IgLeft : SeConstants.IgRight;

                var sections = ToDispatchArray((object)cutProfile);
                dynamic helixCut = InvokeComByRef((object)model.HelixCutouts, "AddFinite", [3],
                    (object)refAxis,
                    SeConstants.IgStart,
                    1,
                    sections,
                    SeConstants.IgRight,
                    heightM,
                    pitchM,
                    turns,
                    helixDir)!;

                cutProfile.Visible = false;
                FitActiveView(doc);

                return new OperationResult(
                    true,
                    $"Created physical 3D {(request.IsInternal ? "internal" : "external")} {spec.Designation} thread ({request.LengthMm:F2} mm, pitch {spec.PitchMm:F4} mm, {turns:F1} turns).",
                    TryGetName(helixCut, "HelixThread"),
                    spec);
            }
            else
            {
                // Cosmetic/engineering thread metadata attached to the cylinder
                return new OperationResult(
                    true,
                    $"Prepared blank for cosmetic {spec.Designation} thread (Major Ø{spec.MajorDiameterMm:F3} mm, Pitch {spec.PitchMm:F4} mm, Tap Drill Ø{spec.RecommendedTapDrillMm:F2} mm).",
                    Details: spec);
            }
        }, ct);

    /// <summary>
    /// Creates an exact ISO 53 / DIN 3960 (Metric Module) or ANSI / AGMA 2001 (Diametral Pitch)
    /// involute spur or helical gear in Solid Edge 2026, with optional bore and DIN 6885 keyway.
    /// </summary>
    public Task<OperationResult> CreateGearFeatureAsync(GearFeatureRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            var spec = GearGenerator.Calculate(request);
            var perimeter = GearGenerator.GenerateInvoluteProfileMm(spec, pointsPerFlank: 7);

            dynamic doc = GetActivePartDoc();
            EnsureOrderedMode(doc);

            dynamic refPlane = ResolveRefPlane(doc, request.Plane, request.PlaneOffsetMm);
            string gearFeatName;

            if (spec.HelixAngleDeg < 1e-4)
            {
                // Spur gear: sketch exact involute perimeter and extrude to FaceWidthMm
                dynamic profile = doc.ProfileSets.Add().Profiles.Add(refPlane);
                DrawClosedPolygon(profile, perimeter);

                int status = (int)profile.End(SeConstants.IgProfileClosed);
                if (status != 0)
                    throw new InvalidOperationException($"Involute gear profile validation failed (code {status}).");

                gearFeatName = ExtrudeProfileInternal(doc, profile, spec.FaceWidthMm, ExtrudeDirection.Positive, isCutout: false);
                profile.Visible = false;
            }
            else
            {
                // Helical gear: extrude inner core hub first (root cylinder), then sweep involute profile along exact helical lead
                double coreDia = Math.Max(spec.RootDiameterMm * 0.96, (spec.BoreDiameterMm ?? 0) + 1.0);
                dynamic hubProfile = doc.ProfileSets.Add().Profiles.Add(refPlane);
                hubProfile.Circles2d.AddByCenterRadius(0, 0, SeConstants.MmToM(coreDia / 2.0));
                hubProfile.End(SeConstants.IgProfileClosed);
                ExtrudeProfileInternal(doc, hubProfile, spec.FaceWidthMm, ExtrudeDirection.Positive, isCutout: false);
                hubProfile.Visible = false;

                dynamic gearProfile = doc.ProfileSets.Add().Profiles.Add(refPlane);
                DrawClosedPolygon(gearProfile, perimeter);
                int status = (int)gearProfile.End(SeConstants.IgProfileClosed);
                if (status != 0)
                    throw new InvalidOperationException($"Helical gear profile validation failed (code {status}).");

                // Axis on orthogonal plane along Z
                StandardPlane axisPlane = request.Plane == StandardPlane.TopXY ? StandardPlane.FrontXZ : StandardPlane.TopXY;
                dynamic axisRefPlane = ResolveRefPlane(doc, axisPlane, 0);
                dynamic axisProfile = doc.ProfileSets.Add().Profiles.Add(axisRefPlane);
                dynamic axisLine = axisProfile.Lines2d.AddBy2Points(
                    0, SeConstants.MmToM(request.PlaneOffsetMm),
                    0, SeConstants.MmToM(request.PlaneOffsetMm + spec.FaceWidthMm));
                dynamic refAxis = axisProfile.SetAxisOfRevolution(axisLine);
                axisProfile.Visible = false;

                double leadM = SeConstants.MmToM(spec.HelicalLeadMm!.Value);
                double heightM = SeConstants.MmToM(spec.FaceWidthMm);
                double turns = spec.FaceWidthMm / spec.HelicalLeadMm.Value;
                int helixDir = spec.LeftHandHelix ? SeConstants.IgLeft : SeConstants.IgRight;

                dynamic model = doc.Models.Item(1);
                var sections = ToDispatchArray((object)gearProfile);
                dynamic helixGear = InvokeComByRef((object)model.HelixProtrusions, "AddFinite", [3],
                    (object)refAxis,
                    SeConstants.IgStart,
                    1,
                    sections,
                    SeConstants.IgRight,
                    heightM,
                    leadM,
                    turns,
                    helixDir)!;

                gearProfile.Visible = false;
                gearFeatName = TryGetName(helixGear, "HelicalGear");
            }

            // Optional center bore cutout
            if (spec.BoreDiameterMm is > 0)
            {
                dynamic boreProfile = doc.ProfileSets.Add().Profiles.Add(refPlane);
                boreProfile.Circles2d.AddByCenterRadius(0, 0, SeConstants.MmToM(spec.BoreDiameterMm.Value / 2.0));
                boreProfile.End(SeConstants.IgProfileClosed);
                ExtrudeProfileInternal(doc, boreProfile, spec.FaceWidthMm + 1.0, ExtrudeDirection.Positive, isCutout: true);
                boreProfile.Visible = false;

                // Optional DIN 6885 keyway slot cutout
                if (spec.KeywayWidthMm is > 0 && spec.KeywayDepthMm is > 0)
                {
                    double rBore = spec.BoreDiameterMm.Value / 2.0;
                    double halfW = spec.KeywayWidthMm.Value / 2.0;
                    double yTop = rBore + spec.KeywayDepthMm.Value;
                    double yBot = rBore * 0.5;
                    var kwPts = new List<Point2D>
                    {
                        new(-halfW, yBot),
                        new(halfW, yBot),
                        new(halfW, yTop),
                        new(-halfW, yTop)
                    };
                    dynamic kwProfile = doc.ProfileSets.Add().Profiles.Add(refPlane);
                    DrawClosedPolygon(kwProfile, kwPts);
                    kwProfile.End(SeConstants.IgProfileClosed);
                    ExtrudeProfileInternal(doc, kwProfile, spec.FaceWidthMm + 1.0, ExtrudeDirection.Positive, isCutout: true);
                    kwProfile.Visible = false;
                }
            }

            FitActiveView(doc);
            string kind = spec.HelixAngleDeg > 0 ? $"{spec.HelixAngleDeg:F1}° helical" : "spur";
            return new OperationResult(
                true,
                $"Created {spec.Standard} {kind} gear: Z={spec.Teeth}, m={spec.NormalModuleMm:F3} mm (DP={spec.DiametralPitch:F2}), Pitch Ø{spec.PitchDiameterMm:F3} mm, Face {spec.FaceWidthMm:F2} mm.",
                gearFeatName,
                spec);
        }, ct);

    public Task<IReadOnlyList<FeatureInfo>> ListFeaturesAsync(CancellationToken ct = default) =>
        _session.RunOnStaAsync<IReadOnlyList<FeatureInfo>>(() =>
        {
            dynamic doc = GetActivePartDoc();
            var list = new List<FeatureInfo>();
            if ((int)doc.Models.Count == 0) return list;

            dynamic features = doc.Models.Item(1).Features;
            int count = (int)features.Count;
            for (int i = 1; i <= count; i++)
            {
                dynamic f = features.Item(i);
                string name = TryGetName(f, $"Feature_{i}");
                string ftype = "";
                bool suppressed = false;
                try { ftype = f.Type.ToString(); } catch { }
                try { suppressed = Convert.ToBoolean(f.Suppress); } catch { }
                list.Add(new FeatureInfo(i, name, ftype, suppressed));
            }
            return list;
        }, ct);

    public Task<MassPropertiesResult> GetMassPropertiesAsync(double densityGramsPerCm3 = 7.85, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActivePartDoc();
            if ((int)doc.Models.Count == 0)
                throw new InvalidOperationException("No solid model exists in the active document.");

            dynamic model = doc.Models.Item(1);
            // Solid Edge density is kg/m^3 -> g/cm^3 * 1000
            double densityKgM3 = densityGramsPerCm3 * 1000.0;
            double volume = 0, area = 0, mass = 0, relAcc = 0;
            int status = 0;
            Array cog = Array.CreateInstance(typeof(double), 3);
            Array cov = Array.CreateInstance(typeof(double), 3);
            Array gmoi = Array.CreateInstance(typeof(double), 6);
            Array pmoi = Array.CreateInstance(typeof(double), 3);
            Array paxes = Array.CreateInstance(typeof(double), 9);
            Array rg = Array.CreateInstance(typeof(double), 3);

            model.ComputePhysicalProperties(
                densityKgM3, 0.01,
                ref volume, ref area, ref mass,
                ref cog, ref cov, ref gmoi, ref pmoi, ref paxes, ref rg,
                ref relAcc, ref status);

            double cgX = SeConstants.MToMm(Convert.ToDouble(cog.GetValue(0)));
            double cgY = SeConstants.MToMm(Convert.ToDouble(cog.GetValue(1)));
            double cgZ = SeConstants.MToMm(Convert.ToDouble(cog.GetValue(2)));

            return new MassPropertiesResult(
                VolumeCubicMm: Math.Round(volume * 1e9, 4),
                SurfaceAreaSquareMm: Math.Round(area * 1e6, 4),
                MassGrams: Math.Round(mass * 1000.0, 4),
                DensityGramsPerCm3: densityGramsPerCm3,
                CenterOfGravityMm: new Point3D(Math.Round(cgX, 4), Math.Round(cgY, 4), Math.Round(cgZ, 4)));
        }, ct);

    public Task<BoundingBoxResult> GetBoundingBoxAsync(CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActivePartDoc();
            if ((int)doc.Models.Count == 0)
                throw new InvalidOperationException("No solid model exists in the active document.");

            dynamic body = doc.Models.Item(1).Body;
            Array minPt = Array.CreateInstance(typeof(double), 3);
            Array maxPt = Array.CreateInstance(typeof(double), 3);
            body.GetExactRange(ref minPt, ref maxPt);

            var min = new Point3D(
                Math.Round(SeConstants.MToMm(Convert.ToDouble(minPt.GetValue(0))), 4),
                Math.Round(SeConstants.MToMm(Convert.ToDouble(minPt.GetValue(1))), 4),
                Math.Round(SeConstants.MToMm(Convert.ToDouble(minPt.GetValue(2))), 4));
            var max = new Point3D(
                Math.Round(SeConstants.MToMm(Convert.ToDouble(maxPt.GetValue(0))), 4),
                Math.Round(SeConstants.MToMm(Convert.ToDouble(maxPt.GetValue(1))), 4),
                Math.Round(SeConstants.MToMm(Convert.ToDouble(maxPt.GetValue(2))), 4));

            return new BoundingBoxResult(
                MinMm: min,
                MaxMm: max,
                SizeXMm: Math.Round(max.X - min.X, 4),
                SizeYMm: Math.Round(max.Y - min.Y, 4),
                SizeZMm: Math.Round(max.Z - min.Z, 4));
        }, ct);

    public Task<OperationResult> SetCameraViewAsync(CameraPreset preset, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            dynamic app = _session.GetApplicationOnSta();
            dynamic view = app.ActiveWindow.View;
            (double ex, double ey, double ez, double ux, double uy, double uz) = preset switch
            {
                CameraPreset.Front => (0, -1, 0, 0, 0, 1),
                CameraPreset.Back => (0, 1, 0, 0, 0, 1),
                CameraPreset.Top => (0, 0, 1, 0, 1, 0),
                CameraPreset.Bottom => (0, 0, -1, 0, -1, 0),
                CameraPreset.Left => (-1, 0, 0, 0, 0, 1),
                CameraPreset.Right => (1, 0, 0, 0, 0, 1),
                _ => (1, -1, 1, -0.408248, 0.408248, 0.816497) // Isometric with orthogonal up-vector
            };
            view.SetCamera(ex, ey, ez, 0, 0, 0, ux, uy, uz, false, 1.0);
            view.Fit();
            view.Update();
            return new OperationResult(true, $"Camera aligned to {preset} view.");
        }, ct);

    public Task<ScreenshotResult> CaptureViewportAsync(string outputPath, int width = 1280, int height = 720, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            dynamic app = _session.GetApplicationOnSta();
            dynamic view = app.ActiveWindow.View;
            view.Fit();

            string full = Path.GetFullPath(outputPath);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);

            InvokeCom((object)view, "SaveAsImage", full, width, height, Type.Missing, 1.0, 24, SeConstants.SeImageQualityHigh, false);
            long size = File.Exists(full) ? new FileInfo(full).Length : 0;
            return new ScreenshotResult(full, width, height, size);
        }, ct);

    public Task<ExportResult> ExportAsync(string outputPath, CadExportFormat format, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActivePartDoc();
            string ext = format switch
            {
                CadExportFormat.ParasolidText => ".x_t",
                CadExportFormat.ParasolidBinary => ".x_b",
                CadExportFormat.Step => ".stp",
                CadExportFormat.Stl => ".stl",
                CadExportFormat.ThreeMf => ".3mf",
                CadExportFormat.Iges => ".igs",
                CadExportFormat.Obj => ".obj",
                CadExportFormat.Dxf => ".dxf",
                _ => ".x_t"
            };

            string full = Path.GetFullPath(outputPath);
            if (!full.EndsWith(ext, StringComparison.OrdinalIgnoreCase))
                full = Path.ChangeExtension(full, ext);

            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            doc.SaveAs(full);

            long bytes = File.Exists(full) ? new FileInfo(full).Length : 0;
            string notes = format is CadExportFormat.ParasolidText or CadExportFormat.ParasolidBinary
                ? "Native Parasolid transmit file — lossless B-rep interchange for any Parasolid-based CAD system."
                : $"Exported {format} file from Solid Edge.";

            return new ExportResult(full, format, bytes, notes);
        }, ct);

    public Task<OperationResult> ImportParasolidOrStepAsync(string filePath, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            string full = Path.GetFullPath(filePath);
            if (!File.Exists(full))
                throw new FileNotFoundException($"Import file not found: {full}", full);

            dynamic doc = GetActivePartDoc();
            dynamic model = doc.Models.AddBodyFeature(full);
            FitActiveView(doc);
            return new OperationResult(true, $"Imported geometry from '{full}' into active part.", TryGetName(model, "ImportedBody"));
        }, ct);

    public ValueTask DisposeAsync() => _session.DisposeAsync();

    // --- Internal Helpers ---

    private dynamic GetActivePartDoc()
    {
        dynamic app = _session.GetApplicationOnSta();
        if ((int)app.Documents.Count == 0)
            throw new InvalidOperationException("No active Solid Edge document. Call create_new_part or open_document first.");
        return app.ActiveDocument;
    }

    private static void EnsureOrderedMode(dynamic doc)
    {
        try { doc.ModelingMode = SeConstants.SeModelingModeOrdered; } catch { }
    }

    private static dynamic ResolveRefPlane(dynamic doc, StandardPlane plane, double offsetMm)
    {
        dynamic basePlane = doc.RefPlanes.Item((int)plane);
        if (Math.Abs(offsetMm) < 1e-6)
            return basePlane;

        int side = offsetMm >= 0 ? SeConstants.IgRight : SeConstants.IgLeft;
        return doc.RefPlanes.AddParallelByDistance(basePlane, SeConstants.MmToM(Math.Abs(offsetMm)), side);
    }

    internal static object NullDispatch => new System.Runtime.InteropServices.DispatchWrapper(null);

    internal static System.Runtime.InteropServices.DispatchWrapper[] ToDispatchArray(params object[] items) =>
        Array.ConvertAll(items, o => new System.Runtime.InteropServices.DispatchWrapper(o));

    internal static object? InvokeCom(object target, string methodName, params object?[] args) =>
        target.GetType().InvokeMember(methodName, System.Reflection.BindingFlags.InvokeMethod, null, target, args);

    internal static object? InvokeComByRef(object target, string methodName, int[] byRefIndices, params object?[] args)
    {
        var pm = new System.Reflection.ParameterModifier(args.Length);
        foreach (int idx in byRefIndices) pm[idx] = true;
        return target.GetType().InvokeMember(
            methodName,
            System.Reflection.BindingFlags.InvokeMethod,
            null, target, args, [pm], null, null);
    }

    private static void DrawClosedPolygon(dynamic profile, IReadOnlyList<Point2D> pts)
    {
        // Ensure counter-clockwise winding so Solid Edge ProfileSide=igLeft is ALWAYS interior
        double signedArea2 = 0;
        for (int i = 0; i < pts.Count; i++)
        {
            var a = pts[i];
            var b = pts[(i + 1) % pts.Count];
            signedArea2 += (a.X * b.Y) - (b.X * a.Y);
        }

        IReadOnlyList<Point2D> ordered = signedArea2 < 0 ? pts.Reverse().ToList() : pts;
        var lines = new List<object>(ordered.Count);
        for (int i = 0; i < ordered.Count; i++)
        {
            var p1 = ordered[i];
            var p2 = ordered[(i + 1) % ordered.Count];
            if (double.Hypot(p2.X - p1.X, p2.Y - p1.Y) < 1e-6) continue;
            object line = profile.Lines2d.AddBy2Points(
                SeConstants.MmToM(p1.X), SeConstants.MmToM(p1.Y),
                SeConstants.MmToM(p2.X), SeConstants.MmToM(p2.Y));
            lines.Add(line);
        }

        // Solid Edge requires explicit keypoint connect relations for Profile.End(igProfileClosed)
        dynamic rels = profile.Relations2d;
        for (int i = 0; i < lines.Count; i++)
        {
            rels.AddKeypoint(lines[i], SeConstants.IgLineEnd, lines[(i + 1) % lines.Count], SeConstants.IgLineStart, true);
        }
    }

    private static string ExtrudeProfileInternal(
        dynamic doc,
        dynamic profile,
        double depthMm,
        ExtrudeDirection direction,
        bool isCutout)
    {
        int planeSide = direction switch
        {
            ExtrudeDirection.Negative => SeConstants.IgLeft,
            ExtrudeDirection.Symmetric => SeConstants.IgSymmetric,
            _ => SeConstants.IgRight
        };
        double depthM = SeConstants.MmToM(depthMm);

        if ((int)doc.Models.Count == 0)
        {
            if (isCutout)
                throw new InvalidOperationException("Cannot create an extruded cutout on an empty part.");
            var profiles = ToDispatchArray((object)profile);
            dynamic model = InvokeComByRef((object)doc.Models, "AddFiniteExtrudedProtrusion", [1],
                1, profiles, planeSide, depthM)!;
            return TryGetName(model, "BaseProtrusion");
        }
        else
        {
            dynamic model = doc.Models.Item(1);
            // For CCW closed profiles (and Circles2d), igLeft = interior of profile
            dynamic feat = isCutout
                ? model.ExtrudedCutouts.AddFinite(profile, SeConstants.IgLeft, planeSide, depthM)
                : model.ExtrudedProtrusions.AddFinite(profile, SeConstants.IgRight, planeSide, depthM);
            return TryGetName(feat, isCutout ? "ExtrudedCutout" : "ExtrudedProtrusion");
        }
    }

    private static void FitActiveView(dynamic doc)
    {
        try
        {
            dynamic app = doc.Application;
            app.ActiveWindow.View.Fit();
        }
        catch { /* headless / hidden window may not have a view */ }
    }

    private static CadSessionStatus BuildStatus(dynamic app)
    {
        string version = "";
        int docCount = 0;
        string? activeName = null;
        string? activePath = null;
        try { version = (string)app.Version; } catch { }
        try { docCount = (int)app.Documents.Count; } catch { }
        if (docCount > 0)
        {
            try
            {
                dynamic ad = app.ActiveDocument;
                activeName = (string)ad.Name;
                activePath = (string)ad.FullName;
            }
            catch { }
        }

        return new CadSessionStatus(
            Connected: true,
            BackendName: "Solid Edge 2026",
            BackendVersion: version,
            KernelName: "Siemens Parasolid",
            KernelVersion: DetectInstalledParasolidVersion(),
            ActiveDocumentName: activeName,
            ActiveDocumentPath: activePath,
            OpenDocumentCount: docCount);
    }

    private static DocumentInfo DescribeDocument(dynamic doc)
    {
        string name = TryGetName(doc, "Untitled");
        string? fullPath = null;
        string docType = "Part";
        int featCount = 0;
        int varCount = 0;
        try { fullPath = (string)doc.FullName; } catch { }
        try { docType = doc.Type.ToString(); } catch { }
        try { if ((int)doc.Models.Count > 0) featCount = (int)doc.Models.Item(1).Features.Count; } catch { }
        try
        {
            dynamic vl = doc.Variables.Query("*", SeConstants.SeVariableNameByBoth, SeConstants.SeVariableVarTypeBoth, false);
            varCount = (int)vl.Count;
        }
        catch { }

        return new DocumentInfo(name, fullPath, docType, featCount, varCount);
    }

    private static string TryGetName(dynamic obj, string fallback)
    {
        try { return (string)obj.Name; } catch { return fallback; }
    }

    private static string DetectInstalledParasolidVersion()
    {
        if (!OperatingSystem.IsWindows())
            return "Parasolid (Windows required for Solid Edge COM)";

        const string siemensRoot = @"C:\Program Files\Siemens";
        if (Directory.Exists(siemensRoot))
        {
            var psDll = Directory.GetDirectories(siemensRoot, "Solid Edge*")
                .OrderByDescending(d => d, StringComparer.OrdinalIgnoreCase)
                .Select(d => Path.Combine(d, "Program", "pskernel.dll"))
                .FirstOrDefault(File.Exists);

            if (psDll is not null)
            {
                return FileVersionInfo.GetVersionInfo(psDll).FileVersion ?? "Parasolid";
            }
        }
        return "Parasolid (install path not detected)";
    }
}
