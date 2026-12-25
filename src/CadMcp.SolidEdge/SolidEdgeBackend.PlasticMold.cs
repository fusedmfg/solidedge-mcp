using System.Runtime.InteropServices;
using CadMcp.Core.Models;
using CadMcp.SolidEdge.Interop;
using CadMcp.SolidEdge.Resolution;
using CadMcp.SolidEdge.Sketching;
using Microsoft.Extensions.Logging;

namespace CadMcp.SolidEdge;

public sealed partial class SolidEdgeBackend
{
    // === Tier 7 (#6): Plastic & Mold Features ===

    public Task<OperationResult> AddMountingBossAsync(MountingBossRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.LocationsMm is null || request.LocationsMm.Count == 0)
            throw new ArgumentException("At least one boss location (LocationsMm) is required.", nameof(request));
        for (int i = 0; i < request.LocationsMm.Count; i++)
        {
            var loc = request.LocationsMm[i] ?? throw new ArgumentException($"LocationsMm[{i}] cannot be null.", nameof(request));
            if (!double.IsFinite(loc.X) || !double.IsFinite(loc.Y))
                throw new ArgumentOutOfRangeException(nameof(request), $"LocationsMm[{i}] must have finite coordinates.");
        }
        if (!double.IsFinite(request.BossDiameterMm) || request.BossDiameterMm <= 0)
            throw new ArgumentOutOfRangeException(nameof(request), "BossDiameterMm must be a finite positive number.");
        if (!double.IsFinite(request.PlaneOffsetMm))
            throw new ArgumentOutOfRangeException(nameof(request), "PlaneOffsetMm must be finite.");
        if (request.MountingHoleEnabled)
        {
            if (request.MountingHoleDiameterMm.HasValue && (!double.IsFinite(request.MountingHoleDiameterMm.Value) || request.MountingHoleDiameterMm.Value <= 0))
                throw new ArgumentOutOfRangeException(nameof(request), "MountingHoleDiameterMm must be finite and positive.");
            if (request.MountingHoleDiameterMm.HasValue && request.MountingHoleDiameterMm.Value >= request.BossDiameterMm)
                throw new ArgumentOutOfRangeException(nameof(request), "MountingHoleDiameterMm must be strictly smaller than BossDiameterMm.");
            if (request.MountingHoleDepthMm.HasValue && (!double.IsFinite(request.MountingHoleDepthMm.Value) || request.MountingHoleDepthMm.Value <= 0))
                throw new ArgumentOutOfRangeException(nameof(request), "MountingHoleDepthMm must be finite and positive.");
        }
        if (request.RibsEnabled)
        {
            if (request.NumberOfRibs < 1 || request.NumberOfRibs > 64)
                throw new ArgumentOutOfRangeException(nameof(request), "NumberOfRibs must be between 1 and 64.");
            if (request.RibThicknessMm.HasValue && (!double.IsFinite(request.RibThicknessMm.Value) || request.RibThicknessMm.Value <= 0))
                throw new ArgumentOutOfRangeException(nameof(request), "RibThicknessMm must be finite and positive.");
            if (request.RibOffsetMm.HasValue && (!double.IsFinite(request.RibOffsetMm.Value) || request.RibOffsetMm.Value < 0))
                throw new ArgumentOutOfRangeException(nameof(request), "RibOffsetMm must be finite and non-negative.");
            if (request.RibExtentMm.HasValue && (!double.IsFinite(request.RibExtentMm.Value) || request.RibExtentMm.Value <= 0))
                throw new ArgumentOutOfRangeException(nameof(request), "RibExtentMm must be finite and positive.");
            if (!double.IsFinite(request.RibGradeDeg) || Math.Abs(request.RibGradeDeg) >= 85.0)
                throw new ArgumentOutOfRangeException(nameof(request), "RibGradeDeg must be in (-85, 85) degrees.");
            if (!double.IsFinite(request.RibTaperDeg) || Math.Abs(request.RibTaperDeg) >= 45.0)
                throw new ArgumentOutOfRangeException(nameof(request), "RibTaperDeg must be in (-45, 45) degrees.");
        }
        if (request.DraftEnabled && (!double.IsFinite(request.DraftAngleDeg) || request.DraftAngleDeg <= 0 || request.DraftAngleDeg >= 45.0))
            throw new ArgumentOutOfRangeException(nameof(request), "DraftAngleDeg must be in (0, 45) degrees when DraftEnabled=true.");
        if (request.RoundEnabled && (!double.IsFinite(request.RoundRadiusMm) || request.RoundRadiusMm <= 0))
            throw new ArgumentOutOfRangeException(nameof(request), "RoundRadiusMm must be finite and positive when RoundEnabled=true.");

        return _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "AddMountingBoss", PartAndSheetMetalDocTypes);
            EnsureNoPendingNewBody(doc, nameof(AddMountingBossAsync));
            ReferenceResolver.EnsureOrderedMode(doc);

            dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);
            var (bossPlaneObj, createdPlane) = ResolvePlaneWithTracking((object)doc, request.Plane, request.PlaneOffsetMm);
            var before = CaptureSyncGeometrySnapshot(doc, model);

            // Verified SE 2026 COM invariant: MountingBossCollection.Add REQUIRES a persistent doc.Sketches profile
            // (doc.ProfileSets silently produces IgFeatureFailed!).
            dynamic sketch = doc.Sketches.Add();
            dynamic? mb = null;
            try
            {
                dynamic profile = sketch.Profiles.Add(bossPlaneObj);
                foreach (var loc in request.LocationsMm)
                    profile.MountingBoss2dCollection.Add(SeConstants.MmToM(loc.X), SeConstants.MmToM(loc.Y));

                int endStatus = (int)profile.End(SeConstants.IgProfileOpen);
                if (endStatus != 0)
                    _logger.LogDebug("MountingBoss open profile.End returned status {Status}.", endStatus);

                int side = request.FlipSide ? SeConstants.IgRight : SeConstants.IgLeft;
                double holeDiaM = SeConstants.MmToM(request.MountingHoleDiameterMm ?? request.BossDiameterMm * 0.4);
                double holeDepthM = SeConstants.MmToM(request.MountingHoleDepthMm ?? Math.Max(request.BossDiameterMm, 5.0));
                double ribThkM = SeConstants.MmToM(request.RibThicknessMm ?? Math.Max(request.BossDiameterMm * 0.15, 1.0));
                double ribOffM = SeConstants.MmToM(request.RibOffsetMm ?? 0.0);
                double ribExtM = SeConstants.MmToM(request.RibExtentMm ?? request.BossDiameterMm * 0.7);

                object?[] args =
                [
                    1,
                    new object[] { (object)profile },
                    side,
                    SeConstants.MmToM(request.BossDiameterMm),
                    request.MountingHoleEnabled,
                    request.MountingHoleEnabled ? holeDiaM : Type.Missing,
                    request.MountingHoleEnabled ? holeDepthM : Type.Missing,
                    request.RibsEnabled,
                    request.RibsEnabled ? request.NumberOfRibs : Type.Missing,
                    request.RibsEnabled ? ribThkM : Type.Missing,
                    request.RibsEnabled ? ribOffM : Type.Missing,
                    request.RibsEnabled ? ribExtM : Type.Missing,
                    request.RibsEnabled ? SeConstants.DegToRad(request.RibGradeDeg) : Type.Missing,
                    request.RibsEnabled ? SeConstants.DegToRad(request.RibTaperDeg) : Type.Missing,
                    request.DraftEnabled,
                    request.DraftEnabled ? SeConstants.DegToRad(request.DraftAngleDeg) : Type.Missing,
                    request.RoundEnabled,
                    request.RoundEnabled ? SeConstants.MmToM(request.RoundRadiusMm) : Type.Missing
                ];

                mb = ComInterop.Invoke((object)model.MountingBossCollection, "Add", _logger, args);
                if (mb is null)
                    throw new InvalidOperationException("Solid Edge MountingBossCollection.Add returned null.");

                ReferenceResolver.ValidateFeatureStatus(mb, "MountingBoss");
                var after = CaptureSyncGeometrySnapshot(doc, model);
                VerifySyncEditChangedGeometry("MountingBoss", before, after, allowCopyOrDetach: false);

                try { sketch.Visible = false; }
                catch (Exception ex) { _logger.LogDebug(ex, "Could not hide MountingBoss sketch."); }

                ReferenceResolver.FitActiveView(doc);
                return new OperationResult(
                    true,
                    $"Added {request.LocationsMm.Count} mounting boss(es) (Ø{request.BossDiameterMm:F2} mm, hole={request.MountingHoleEnabled}, ribs={(request.RibsEnabled ? request.NumberOfRibs : 0)}; volume {before.VolumeMm3:F1} -> {after.VolumeMm3:F1} mm³).",
                    ComInterop.TryGetName(mb, "MountingBoss"),
                    new
                    {
                        LocationCount = request.LocationsMm.Count,
                        BossDiameterMm = request.BossDiameterMm,
                        MountingHoleEnabled = request.MountingHoleEnabled,
                        RibsEnabled = request.RibsEnabled,
                        NumberOfRibs = request.RibsEnabled ? request.NumberOfRibs : 0,
                        BeforeVolumeMm3 = Math.Round(before.VolumeMm3, 2),
                        AfterVolumeMm3 = Math.Round(after.VolumeMm3, 2)
                    });
            }
            catch
            {
                TryDeleteFeatureBestEffort(mb, "MountingBoss");
                TryDeleteFeatureBestEffort(sketch, "MountingBossSketch");
                TryDeleteFeatureBestEffort(createdPlane, "MountingBossPlane");
                throw;
            }
        }, ct);
    }

    public Task<OperationResult> AddVentAsync(VentRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.BoundaryShape))
            throw new ArgumentException("BoundaryShape is required (Circle, Rectangle, or Polygon).", nameof(request));
        string shapeNorm = request.BoundaryShape.Trim();
        bool isCircle = shapeNorm.Equals("Circle", StringComparison.OrdinalIgnoreCase);
        bool isRect = shapeNorm.Equals("Rectangle", StringComparison.OrdinalIgnoreCase);
        bool isPoly = shapeNorm.Equals("Polygon", StringComparison.OrdinalIgnoreCase);
        if (!isCircle && !isRect && !isPoly)
            throw new ArgumentException($"Unsupported BoundaryShape '{request.BoundaryShape}'. Expected Circle, Rectangle, or Polygon.", nameof(request));

        if (!Enum.IsDefined(request.ExtentType))
            throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported VentExtentType '{request.ExtentType}'.");
        if (!double.IsFinite(request.PlaneOffsetMm) || !double.IsFinite(request.CenterXMm) || !double.IsFinite(request.CenterYMm))
            throw new ArgumentOutOfRangeException(nameof(request), "PlaneOffsetMm, CenterXMm, and CenterYMm must be finite.");
        if (request.ExtentType == VentExtentType.Finite && (!request.ExtentDepthMm.HasValue || !double.IsFinite(request.ExtentDepthMm.Value) || request.ExtentDepthMm.Value <= 0))
            throw new ArgumentOutOfRangeException(nameof(request), "ExtentDepthMm must be finite and positive when ExtentType=Finite.");

        if (isCircle && (!request.DiameterMm.HasValue || !double.IsFinite(request.DiameterMm.Value) || request.DiameterMm.Value <= 0))
            throw new ArgumentOutOfRangeException(nameof(request), "DiameterMm must be finite and positive for Circle vent boundary.");
        if (isRect && (!request.WidthMm.HasValue || !double.IsFinite(request.WidthMm.Value) || request.WidthMm.Value <= 0 ||
                       !request.DepthMm.HasValue || !double.IsFinite(request.DepthMm.Value) || request.DepthMm.Value <= 0))
            throw new ArgumentOutOfRangeException(nameof(request), "WidthMm and DepthMm must be finite and positive for Rectangle vent boundary.");
        if (isPoly)
        {
            if (request.PolygonPointsMm is null || request.PolygonPointsMm.Count < 3)
                throw new ArgumentException("Polygon vent boundary requires at least 3 points.", nameof(request));
            SketchProfileBuilder.PrepareClosedPolygonMm(request.PolygonPointsMm);
        }

        bool hasRibs = request.RibsMm is { Count: > 0 };
        if (hasRibs)
        {
            for (int i = 0; i < request.RibsMm!.Count; i++)
                ValidateLineSegment2D(request.RibsMm[i], $"RibsMm[{i}]");
            if (!request.RibThicknessMm.HasValue || !double.IsFinite(request.RibThicknessMm.Value) || request.RibThicknessMm.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(request), "RibThicknessMm must be finite and positive when RibsMm are provided.");
            if (!double.IsFinite(request.RibOffsetMm) || !double.IsFinite(request.RibExtensionMm))
                throw new ArgumentOutOfRangeException(nameof(request), "RibOffsetMm and RibExtensionMm must be finite.");
            if (!request.RibDepthMm.HasValue || !double.IsFinite(request.RibDepthMm.Value) || request.RibDepthMm.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(request), "RibDepthMm must be finite and positive when RibsMm are provided.");
        }

        bool hasSpars = (request.SparCirclesMm is { Count: > 0 }) || (request.SparLinesMm is { Count: > 0 });
        if (hasSpars)
        {
            if (request.SparCirclesMm is not null)
            {
                for (int i = 0; i < request.SparCirclesMm.Count; i++)
                {
                    var c = request.SparCirclesMm[i] ?? throw new ArgumentException($"SparCirclesMm[{i}] cannot be null.", nameof(request));
                    if (!double.IsFinite(c.CenterXMm) || !double.IsFinite(c.CenterYMm) || !double.IsFinite(c.DiameterMm) || c.DiameterMm <= 0)
                        throw new ArgumentOutOfRangeException(nameof(request), $"SparCirclesMm[{i}] must have finite center and positive diameter.");
                }
            }
            if (request.SparLinesMm is not null)
            {
                for (int i = 0; i < request.SparLinesMm.Count; i++)
                    ValidateLineSegment2D(request.SparLinesMm[i], $"SparLinesMm[{i}]");
            }
            if (!request.SparThicknessMm.HasValue || !double.IsFinite(request.SparThicknessMm.Value) || request.SparThicknessMm.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(request), "SparThicknessMm must be finite and positive when spars are provided.");
            if (!double.IsFinite(request.SparOffsetMm) || !double.IsFinite(request.SparExtensionMm))
                throw new ArgumentOutOfRangeException(nameof(request), "SparOffsetMm and SparExtensionMm must be finite.");
            if (!request.SparDepthMm.HasValue || !double.IsFinite(request.SparDepthMm.Value) || request.SparDepthMm.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(request), "SparDepthMm must be finite and positive when spars are provided.");
        }

        if (request.DraftEnabled && (!double.IsFinite(request.DraftAngleDeg) || request.DraftAngleDeg <= 0 || request.DraftAngleDeg >= 45.0))
            throw new ArgumentOutOfRangeException(nameof(request), "DraftAngleDeg must be in (0, 45) degrees when DraftEnabled=true.");
        if (request.RoundEnabled && (!double.IsFinite(request.RoundRadiusMm) || request.RoundRadiusMm <= 0))
            throw new ArgumentOutOfRangeException(nameof(request), "RoundRadiusMm must be finite and positive when RoundEnabled=true.");

        return _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "AddVent", PartAndSheetMetalDocTypes);
            EnsureNoPendingNewBody(doc, nameof(AddVentAsync));
            ReferenceResolver.EnsureOrderedMode(doc);

            dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);
            var (ventPlaneObj, createdPlane) = ResolvePlaneWithTracking((object)doc, request.Plane, request.PlaneOffsetMm);

            var before = CaptureSyncGeometrySnapshot(doc, model);
            var createdSketches = new List<dynamic>();
            dynamic? vent = null;

            try
            {
                // Verified SE 2026 COM invariant: Vents.Add* REQUIRES 3D Curve objects from
                // persistent doc.Sketches profile.CurveBody.Curves (2D elements or Profile throw E_FAIL).
                dynamic skBound = doc.Sketches.Add();
                createdSketches.Add(skBound);
                var boundBuilder = SketchProfileBuilder.FromProfile((object)skBound.Profiles.Add(ventPlaneObj), _logger);
                if (isCircle)
                    boundBuilder.AddCircle(request.CenterXMm, request.CenterYMm, request.DiameterMm!.Value);
                else if (isRect)
                    boundBuilder.AddRectangle(request.CenterXMm, request.CenterYMm, request.WidthMm!.Value, request.DepthMm!.Value);
                else
                    boundBuilder.AddClosedPolygon(request.PolygonPointsMm!);
                var builtBound = boundBuilder.CompleteClosed("VentBoundary");
                object[] boundCurves = ExtractCurveBodyCurves((object)builtBound.Profile, "VentBoundary");

                object[] ribCurves = [];
                if (hasRibs)
                {
                    dynamic skRib = doc.Sketches.Add();
                    createdSketches.Add(skRib);
                    dynamic pRib = skRib.Profiles.Add(ventPlaneObj);
                    foreach (var seg in request.RibsMm!)
                    {
                        pRib.Lines2d.AddBy2Points(
                            SeConstants.MmToM(seg.StartMm.X), SeConstants.MmToM(seg.StartMm.Y),
                            SeConstants.MmToM(seg.EndMm.X), SeConstants.MmToM(seg.EndMm.Y));
                    }
                    int rEnd = (int)pRib.End(SeConstants.IgProfileOpen);
                    if (rEnd != 0)
                        _logger.LogDebug("Vent rib sketch End returned status {Status}.", rEnd);
                    ribCurves = ExtractCurveBodyCurves((object)pRib, "VentRibs");
                }

                object[] sparCurves = [];
                if (hasSpars)
                {
                    dynamic skSpar = doc.Sketches.Add();
                    createdSketches.Add(skSpar);
                    dynamic pSpar = skSpar.Profiles.Add(ventPlaneObj);
                    if (request.SparCirclesMm is not null)
                    {
                        foreach (var c in request.SparCirclesMm)
                            pSpar.Circles2d.AddByCenterRadius(SeConstants.MmToM(c.CenterXMm), SeConstants.MmToM(c.CenterYMm), SeConstants.MmToM(c.DiameterMm / 2.0));
                    }
                    if (request.SparLinesMm is not null)
                    {
                        foreach (var seg in request.SparLinesMm)
                        {
                            pSpar.Lines2d.AddBy2Points(
                                SeConstants.MmToM(seg.StartMm.X), SeConstants.MmToM(seg.StartMm.Y),
                                SeConstants.MmToM(seg.EndMm.X), SeConstants.MmToM(seg.EndMm.Y));
                        }
                    }
                    int sEnd = (int)pSpar.End(SeConstants.IgProfileOpen);
                    if (sEnd != 0)
                        _logger.LogDebug("Vent spar sketch End returned status {Status}.", sEnd);
                    sparCurves = ExtractCurveBodyCurves((object)pSpar, "VentSpars");
                }

                int extentSide = request.ReverseDirection
                    ? SeConstants.SeVentSketchPlaneNormalSide
                    : SeConstants.SeVentReverseSketchPlaneNormalSide;

                string methodName = request.ExtentType switch
                {
                    VentExtentType.ThroughAll => "AddThroughAll",
                    VentExtentType.Finite => "AddFinite",
                    VentExtentType.ThroughNext => "AddThroughNext",
                    _ => throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported VentExtentType '{request.ExtentType}'.")
                };

                var args = new List<object?>
                {
                    boundCurves.Length,
                    ComInterop.ToDispatchArray(boundCurves),
                    extentSide
                };
                if (request.ExtentType == VentExtentType.Finite)
                    args.Add(SeConstants.MmToM(request.ExtentDepthMm!.Value));

                args.Add(hasRibs ? ribCurves.Length : Type.Missing);
                args.Add(hasRibs ? ComInterop.ToDispatchArray(ribCurves) : Type.Missing);
                args.Add(hasRibs ? SeConstants.MmToM(request.RibThicknessMm!.Value) : Type.Missing);
                args.Add(hasRibs ? SeConstants.MmToM(request.RibOffsetMm) : Type.Missing);
                args.Add(hasRibs ? SeConstants.MmToM(request.RibDepthMm!.Value) : Type.Missing);
                args.Add(hasRibs ? SeConstants.MmToM(request.RibExtensionMm) : Type.Missing);

                args.Add(hasSpars ? sparCurves.Length : Type.Missing);
                args.Add(hasSpars ? ComInterop.ToDispatchArray(sparCurves) : Type.Missing);
                args.Add(hasSpars ? SeConstants.MmToM(request.SparThicknessMm!.Value) : Type.Missing);
                args.Add(hasSpars ? SeConstants.MmToM(request.SparOffsetMm) : Type.Missing);
                args.Add(hasSpars ? SeConstants.MmToM(request.SparDepthMm!.Value) : Type.Missing);
                args.Add(hasSpars ? SeConstants.MmToM(request.SparExtensionMm) : Type.Missing);

                args.Add(request.DraftEnabled);
                args.Add(request.DraftEnabled ? SeConstants.DegToRad(request.DraftAngleDeg) : Type.Missing);
                args.Add(request.DraftEnabled ? request.DraftFromOutsideEdges : Type.Missing);
                args.Add(request.DraftEnabled ? (request.DraftOutward ? SeConstants.SeVentDraftSideOutward : SeConstants.SeVentDraftSideInward) : Type.Missing);

                args.Add(request.RoundEnabled);
                args.Add(request.RoundEnabled ? SeConstants.MmToM(request.RoundRadiusMm) : Type.Missing);

                int lastProvided = args.Count - 1;
                while (lastProvided > (request.ExtentType == VentExtentType.Finite ? 3 : 2) && ReferenceEquals(args[lastProvided], Type.Missing))
                    lastProvided--;
                object?[] trimmedArgs = args.Take(lastProvided + 1).ToArray();

                vent = ComInterop.InvokeByRef((object)model.Vents, methodName, [1], _logger, trimmedArgs);
                if (vent is null)
                    throw new InvalidOperationException($"Solid Edge Vents.{methodName} returned null.");

                ReferenceResolver.ValidateFeatureStatus(vent, "Vent");
                var after = CaptureSyncGeometrySnapshot(doc, model);
                if (after.VolumeMm3 >= before.VolumeMm3 - 1e-3)
                    throw new InvalidOperationException($"Vent.{methodName} did not remove solid material (volume {before.VolumeMm3:F2} -> {after.VolumeMm3:F2} mm³). Verify the boundary projects onto the solid body.");

                foreach (dynamic sk in createdSketches)
                {
                    try { sk.Visible = false; }
                    catch (Exception ex) { _logger.LogDebug(ex, "Could not hide Vent helper sketch."); }
                }

                ReferenceResolver.FitActiveView(doc);
                return new OperationResult(
                    true,
                    $"Created {request.ExtentType} {shapeNorm} vent ({ribCurves.Length} rib(s), {sparCurves.Length} spar(s); volume {before.VolumeMm3:F1} -> {after.VolumeMm3:F1} mm³).",
                    ComInterop.TryGetName(vent, "Vent"),
                    new
                    {
                        ExtentType = request.ExtentType.ToString(),
                        BoundaryShape = shapeNorm,
                        RibCurveCount = ribCurves.Length,
                        SparCurveCount = sparCurves.Length,
                        BeforeVolumeMm3 = Math.Round(before.VolumeMm3, 2),
                        AfterVolumeMm3 = Math.Round(after.VolumeMm3, 2)
                    });
            }
            catch
            {
                TryDeleteFeatureBestEffort(vent, "Vent");
                for (int i = createdSketches.Count - 1; i >= 0; i--)
                    TryDeleteFeatureBestEffort(createdSketches[i], "VentSketch");
                TryDeleteFeatureBestEffort(createdPlane, "VentPlane");
                throw;
            }
        }, ct);
    }

    public Task<OperationResult> AddLipAsync(LipRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidateNonEmptyPositiveUniqueIndices(request.EdgeIndices, nameof(request.EdgeIndices));
        if (request.SideFaceIndex < 1)
            throw new ArgumentOutOfRangeException(nameof(request), "SideFaceIndex must be a 1-based positive integer.");
        if (request.CapFaceIndex < 1)
            throw new ArgumentOutOfRangeException(nameof(request), "CapFaceIndex must be a 1-based positive integer.");
        if (request.SideFaceIndex == request.CapFaceIndex)
            throw new ArgumentException("SideFaceIndex and CapFaceIndex must refer to distinct faces.", nameof(request));
        if (!double.IsFinite(request.WidthMm) || request.WidthMm <= 0)
            throw new ArgumentOutOfRangeException(nameof(request), "WidthMm must be a finite positive number.");
        if (!double.IsFinite(request.HeightMm) || request.HeightMm <= 0)
            throw new ArgumentOutOfRangeException(nameof(request), "HeightMm must be a finite positive number.");
        if (!Enum.IsDefined(request.LipType))
            throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported LipFeatureType '{request.LipType}'.");

        return _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "AddLip", PartAndSheetMetalDocTypes);
            EnsureNoPendingNewBody(doc, nameof(AddLipAsync));
            ReferenceResolver.EnsureOrderedMode(doc);

            dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);
            dynamic allEdges = model.Body.Edges(SeConstants.IgQueryAll);
            int edgeCount = (int)allEdges.Count;
            var edgeObjs = new object[request.EdgeIndices.Count];
            for (int i = 0; i < request.EdgeIndices.Count; i++)
            {
                int idx = request.EdgeIndices[i];
                if (idx > edgeCount)
                    throw new ArgumentOutOfRangeException(nameof(request), $"EdgeIndex {idx} is out of range (1..{edgeCount}).");
                edgeObjs[i] = (object)allEdges.Item(idx);
            }

            object sideFaceObj = ResolveFaceObjects(model, new[] { request.SideFaceIndex })[0];
            object capFaceObj = ResolveFaceObjects(model, new[] { request.CapFaceIndex })[0];
            int lipTypeConst = request.LipType == LipFeatureType.Groove ? SeConstants.SeLipTypeGroove : SeConstants.SeLipTypeLip;

            var before = CaptureSyncGeometrySnapshot(doc, model);
            object?[] callArgs =
            [
                edgeObjs.Length,
                ComInterop.ToDispatchArray(edgeObjs),
                sideFaceObj,
                capFaceObj,
                SeConstants.MmToM(request.WidthMm),
                SeConstants.MmToM(request.HeightMm),
                lipTypeConst
            ];

            dynamic? lip = null;
            try
            {
                lip = ComInterop.InvokeByRef((object)model.Lips, "Add", [1], _logger, callArgs);
                if (lip is null)
                    throw new InvalidOperationException("Solid Edge Lips.Add returned null.");

                ReferenceResolver.ValidateFeatureStatus(lip, request.LipType.ToString());
                var after = CaptureSyncGeometrySnapshot(doc, model);
                if (request.LipType == LipFeatureType.Lip && after.VolumeMm3 <= before.VolumeMm3 + 1e-3)
                    throw new InvalidOperationException($"Lip did not add solid volume ({before.VolumeMm3:F2} -> {after.VolumeMm3:F2} mm³).");
                if (request.LipType == LipFeatureType.Groove && after.VolumeMm3 >= before.VolumeMm3 - 1e-3)
                    throw new InvalidOperationException($"Groove did not remove solid volume ({before.VolumeMm3:F2} -> {after.VolumeMm3:F2} mm³).");

                ReferenceResolver.FitActiveView(doc);
                return new OperationResult(
                    true,
                    $"Created {request.LipType} on {edgeObjs.Length} edge(s) ({request.WidthMm:F2} × {request.HeightMm:F2} mm; volume {before.VolumeMm3:F1} -> {after.VolumeMm3:F1} mm³).",
                    ComInterop.TryGetName(lip, request.LipType.ToString()),
                    new
                    {
                        LipType = request.LipType.ToString(),
                        EdgeCount = edgeObjs.Length,
                        WidthMm = request.WidthMm,
                        HeightMm = request.HeightMm,
                        BeforeVolumeMm3 = Math.Round(before.VolumeMm3, 2),
                        AfterVolumeMm3 = Math.Round(after.VolumeMm3, 2)
                    });
            }
            catch
            {
                TryDeleteFeatureBestEffort(lip, request.LipType.ToString());
                throw;
            }
        }, ct);
    }

    public Task<OperationResult> AddEmbossAsync(EmbossRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.TargetBody))
            throw new ArgumentException("TargetBody name or 1-based index is required.", nameof(request));
        if (request.ToolBodies is null || request.ToolBodies.Count == 0)
            throw new ArgumentException("At least one tool body is required in ToolBodies.", nameof(request));
        foreach (string tb in request.ToolBodies)
        {
            if (string.IsNullOrWhiteSpace(tb))
                throw new ArgumentException("ToolBodies cannot contain empty entries.", nameof(request));
        }
        if (!double.IsFinite(request.ClearanceMm) || request.ClearanceMm < 0)
            throw new ArgumentOutOfRangeException(nameof(request), "ClearanceMm must be finite and non-negative.");
        if (!double.IsFinite(request.ThicknessMm) || request.ThicknessMm <= 0)
            throw new ArgumentOutOfRangeException(nameof(request), "ThicknessMm must be finite and positive.");
        if (request.AddDieRounding && (!double.IsFinite(request.DieRadiusMm) || request.DieRadiusMm <= 0))
            throw new ArgumentOutOfRangeException(nameof(request), "DieRadiusMm must be finite and positive when AddDieRounding=true.");
        if (request.AddPunchCornerRounding && (!double.IsFinite(request.PunchSideRadiusMm) || request.PunchSideRadiusMm <= 0))
            throw new ArgumentOutOfRangeException(nameof(request), "PunchSideRadiusMm must be finite and positive when AddPunchCornerRounding=true.");

        return _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "AddEmboss", PartAndSheetMetalDocTypes);
            EnsureNoPendingNewBody(doc, nameof(AddEmbossAsync));
            ReferenceResolver.EnsureOrderedMode(doc);

            // H4: Resolve and validate target + all tool bodies BEFORE mutating active body state
            var (targetIdx, targetModelObj) = ReferenceResolver.ResolveModelByNameOrIndex((object)doc, request.TargetBody, requireBody: true);
            var seenToolIndices = new HashSet<int>();
            var toolBodies = new object[request.ToolBodies.Count];
            for (int i = 0; i < request.ToolBodies.Count; i++)
            {
                var (toolIdx, toolModelObj) = ReferenceResolver.ResolveModelByNameOrIndex((object)doc, request.ToolBodies[i], requireBody: true);
                if (toolIdx == targetIdx)
                    throw new ArgumentException($"Tool body '{request.ToolBodies[i]}' cannot be the same as TargetBody '{request.TargetBody}'.", nameof(request));
                if (!seenToolIndices.Add(toolIdx))
                    throw new ArgumentException($"Duplicate tool body '{request.ToolBodies[i]}' in ToolBodies.", nameof(request));
                dynamic tm = toolModelObj;
                toolBodies[i] = (object)tm.Body;
            }

            dynamic targetModel = targetModelObj;
            targetModel.ActivateBody();
            ClearPendingNewBody(doc);

            var before = CaptureSyncGeometrySnapshot(doc, targetModel);
            int dieOpt = request.AddDieRounding ? SeConstants.IgAddRound : SeConstants.IgNoRound;
            int punchOpt = request.AddPunchCornerRounding ? SeConstants.IgCornerRound : SeConstants.IgNoCornerRound;

            object?[] callArgs =
            [
                (object)targetModel.Body,
                toolBodies.Length,
                ComInterop.ToDispatchArray(toolBodies),
                request.Thicken,
                !request.FlipSide,
                SeConstants.MmToM(request.ClearanceMm),
                SeConstants.MmToM(request.ThicknessMm),
                dieOpt,
                punchOpt,
                request.AddDieRounding ? SeConstants.MmToM(request.DieRadiusMm) : 0.0,
                request.AddPunchCornerRounding ? SeConstants.MmToM(request.PunchSideRadiusMm) : 0.0
            ];

            dynamic? emb = null;
            try
            {
                emb = ComInterop.InvokeByRef((object)targetModel.EmbossFeatures, "Add", [2], _logger, callArgs);
                if (emb is null)
                    throw new InvalidOperationException("Solid Edge EmbossFeatures.Add returned null.");

                ReferenceResolver.ValidateFeatureStatus(emb, "Emboss");
                dynamic refreshedTarget = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);
                var after = CaptureSyncGeometrySnapshot(doc, refreshedTarget);
                VerifySyncEditChangedGeometry("Emboss", before, after, allowCopyOrDetach: false);
                ReferenceResolver.FitActiveView(doc);

                return new OperationResult(
                    true,
                    $"Embossed '{request.TargetBody}' with {toolBodies.Length} tool body/bodies (clearance={request.ClearanceMm:F2} mm, thickness={request.ThicknessMm:F2} mm; volume {before.VolumeMm3:F1} -> {after.VolumeMm3:F1} mm³).",
                    ComInterop.TryGetName(emb, "Emboss"),
                    new
                    {
                        TargetBody = request.TargetBody,
                        ToolCount = toolBodies.Length,
                        ClearanceMm = request.ClearanceMm,
                        ThicknessMm = request.ThicknessMm,
                        BeforeVolumeMm3 = Math.Round(before.VolumeMm3, 2),
                        AfterVolumeMm3 = Math.Round(after.VolumeMm3, 2)
                    });
            }
            catch
            {
                TryDeleteFeatureBestEffort(emb, "Emboss");
                throw;
            }
        }, ct);
    }

    public Task<OperationResult> AddEnclosureAsync(EnclosureRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!Enum.IsDefined(request.ShapeType))
            throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported EnclosureShapeType '{request.ShapeType}'.");
        if (!double.IsFinite(request.PlaneOffsetMm))
            throw new ArgumentOutOfRangeException(nameof(request), "PlaneOffsetMm must be finite.");
        if (string.IsNullOrWhiteSpace(request.BodyName))
            throw new ArgumentException("BodyName cannot be empty.", nameof(request));
        if (request.FaceIndices is not null)
            ValidateNonEmptyPositiveUniqueIndices(request.FaceIndices, nameof(request.FaceIndices));

        return _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "AddEnclosure", PartAndSheetMetalDocTypes);
            EnsureNoPendingNewBody(doc, nameof(AddEnclosureAsync));
            ReferenceResolver.EnsureOrderedMode(doc);

            dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);
            object[] faceObjs;
            if (request.FaceIndices is not null)
            {
                faceObjs = ResolveFaceObjects(model, request.FaceIndices);
            }
            else
            {
                dynamic allFaces = model.Body.Faces(SeConstants.IgQueryAll);
                int fc = (int)allFaces.Count;
                if (fc == 0)
                    throw new InvalidOperationException("Active model has 0 faces to enclose.");
                faceObjs = new object[fc];
                for (int i = 1; i <= fc; i++)
                    faceObjs[i - 1] = (object)allFaces.Item(i);
            }

            var (refPlaneObj, createdPlane) = ResolvePlaneWithTracking((object)doc, request.OrientationPlane, request.PlaneOffsetMm);
            int encType = request.ShapeType switch
            {
                EnclosureShapeType.Box => SeConstants.IgEnclosureTypeBox,
                EnclosureShapeType.InsideCylinder => SeConstants.IgEnclosureTypeInsideCylinder,
                EnclosureShapeType.OutsideCylinder => SeConstants.IgEnclosureTypeOutsideCylinder,
                _ => throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported EnclosureShapeType '{request.ShapeType}'.")
            };

            int modelsBefore = (int)doc.Models.Count;
            string bodyName = request.BodyName.Trim();
            object?[] callArgs =
            [
                faceObjs.Length,
                ComInterop.ToDispatchArray(faceObjs),
                refPlaneObj,
                encType,
                bodyName,
                ComInterop.NullDispatch
            ];

            dynamic? encModel = null;
            try
            {
                ComInterop.InvokeByRef((object)doc.Models, "AddLocalSimplifyEnclosure", [1, 5], _logger, callArgs);
                int modelsAfter = (int)doc.Models.Count;
#pragma warning disable CA1416 // Solid Edge COM automation is Windows-only
                bool outIsNull = callArgs[5] is null || (callArgs[5] is DispatchWrapper dw && dw.WrappedObject is null);
#pragma warning restore CA1416
                if (modelsAfter <= modelsBefore || outIsNull)
                    throw new InvalidOperationException($"AddLocalSimplifyEnclosure did not create a new enclosure body (Models.Count {modelsBefore} -> {modelsAfter}).");

                encModel = doc.Models.Item(modelsAfter);
                if (encModel.Body is null)
                    throw new InvalidOperationException($"Enclosure body '{bodyName}' has a null Body.");
                double encVolMm3 = Convert.ToDouble(encModel.Body.Volume) * 1e9;
                if (encVolMm3 <= 0)
                    throw new InvalidOperationException($"Enclosure body '{bodyName}' produced zero volume.");

                ReferenceResolver.FitActiveView(doc);
                return new OperationResult(
                    true,
                    $"Created {request.ShapeType} enclosure body '{bodyName}' from {faceObjs.Length} face(s) (volume {encVolMm3:F1} mm³; models {modelsBefore} -> {modelsAfter}).",
                    bodyName,
                    new
                    {
                        BodyName = bodyName,
                        ShapeType = request.ShapeType.ToString(),
                        InputFaceCount = faceObjs.Length,
                        EnclosureVolumeMm3 = Math.Round(encVolMm3, 2),
                        ModelCount = modelsAfter
                    });
            }
            catch
            {
                TryDeleteFeatureBestEffort(encModel, "EnclosureBody");
                TryDeleteFeatureBestEffort(createdPlane, "EnclosurePlane");
                throw;
            }
        }, ct);
    }

    public Task<OperationResult> AddPartingSurfaceAsync(PartingSurfaceRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidateNonEmptyPositiveUniqueIndices(request.EdgeIndices, nameof(request.EdgeIndices));
        if (!double.IsFinite(request.DistanceMm) || request.DistanceMm <= 0)
            throw new ArgumentOutOfRangeException(nameof(request), "DistanceMm must be a finite positive number.");

        return _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "AddPartingSurface", PartAndSheetMetalDocTypes);
            EnsureNoPendingNewBody(doc, nameof(AddPartingSurfaceAsync));
            ReferenceResolver.EnsureOrderedMode(doc);

            dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);
            dynamic allEdges = model.Body.Edges(SeConstants.IgQueryAll);
            int edgeCount = (int)allEdges.Count;
            var edgeObjs = new object[request.EdgeIndices.Count];
            for (int i = 0; i < request.EdgeIndices.Count; i++)
            {
                int idx = request.EdgeIndices[i];
                if (idx > edgeCount)
                    throw new ArgumentOutOfRangeException(nameof(request), $"EdgeIndex {idx} is out of range (1..{edgeCount}).");
                edgeObjs[i] = (object)allEdges.Item(idx);
            }

            dynamic refPlane = ReferenceResolver.ResolveRefPlane(doc, request.ReferencePlane, 0);
            int sideType = request.FlipSide ? SeConstants.IgLeft : SeConstants.IgRight;
            int constsBefore = (int)doc.Constructions.Count;

            object?[] callArgs =
            [
                edgeObjs.Length,
                ComInterop.ToDispatchArray(edgeObjs),
                (object)refPlane,
                SeConstants.MmToM(request.DistanceMm),
                sideType
            ];

            dynamic? ps = null;
            try
            {
                ps = ComInterop.InvokeByRef((object)doc.Constructions.PartingSurfaces, "Add", [1], _logger, callArgs);
                if (ps is null)
                    throw new InvalidOperationException("Solid Edge PartingSurfaces.Add returned null.");

                ReferenceResolver.ValidateFeatureStatus(ps, "PartingSurface");
                int constsAfter = (int)doc.Constructions.Count;
                if (constsAfter <= constsBefore)
                    throw new InvalidOperationException($"PartingSurfaces.Add did not increment Constructions.Count (remained {constsAfter}).");

                ReferenceResolver.FitActiveView(doc);
                return new OperationResult(
                    true,
                    $"Created parting surface from {edgeObjs.Length} edge(s) (distance {request.DistanceMm:F2} mm; ConstructionIndex={constsAfter}).",
                    ComInterop.TryGetName(ps, "PartingSurface"),
                    new
                    {
                        EdgeCount = edgeObjs.Length,
                        DistanceMm = request.DistanceMm,
                        ConstructionIndex = constsAfter,
                        FlipSide = request.FlipSide
                    });
            }
            catch
            {
                TryDeleteFeatureBestEffort(ps, "PartingSurface");
                throw;
            }
        }, ct);
    }

    public Task<OperationResult> AddPartingSplitAsync(PartingSplitRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidateNonEmptyPositiveUniqueIndices(request.FaceIndices, nameof(request.FaceIndices));
        if (!double.IsFinite(request.PlaneOffsetMm))
            throw new ArgumentOutOfRangeException(nameof(request), "PlaneOffsetMm must be finite.");

        return _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "AddPartingSplit", PartAndSheetMetalDocTypes);
            EnsureNoPendingNewBody(doc, nameof(AddPartingSplitAsync));
            ReferenceResolver.EnsureOrderedMode(doc);

            dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);
            object[] faces = ResolveFaceObjects(model, request.FaceIndices);
            int facesBefore = (int)model.Body.Faces(SeConstants.IgQueryAll).Count;

            var (partingPlaneObj, createdPlane) = ResolvePlaneWithTracking((object)doc, request.PartingPlane, request.PlaneOffsetMm);

            object?[] callArgs =
            [
                partingPlaneObj,
                faces.Length,
                ComInterop.ToDispatchArray(faces)
            ];

            dynamic? split = null;
            try
            {
                split = ComInterop.InvokeByRef((object)model.PartingSplits, "AddPartingSplit", [2], _logger, callArgs);
                if (split is null)
                    throw new InvalidOperationException("Solid Edge PartingSplits.AddPartingSplit returned null.");

                ReferenceResolver.ValidateFeatureStatus(split, "PartingSplit");
                int facesAfter = (int)model.Body.Faces(SeConstants.IgQueryAll).Count;
                if (facesAfter <= facesBefore)
                    throw new InvalidOperationException($"PartingSplit did not increase body face count (remained {facesAfter}). Ensure the parting plane produces silhouette curves across the selected curved face(s).");

                ReferenceResolver.FitActiveView(doc);
                return new OperationResult(
                    true,
                    $"Split {faces.Length} face(s) along parting plane {request.PartingPlane} (faces {facesBefore} -> {facesAfter}).",
                    ComInterop.TryGetName(split, "PartingSplit"),
                    new
                    {
                        InputFaceCount = faces.Length,
                        FacesBefore = facesBefore,
                        FacesAfter = facesAfter
                    });
            }
            catch
            {
                TryDeleteFeatureBestEffort(split, "PartingSplit");
                TryDeleteFeatureBestEffort(createdPlane, "PartingSplitPlane");
                throw;
            }
        }, ct);
    }

    // === Plastic/Mold Helpers ===

    private static void ValidateLineSegment2D(LineSegment2D? seg, string label)
    {
        if (seg is null || seg.StartMm is null || seg.EndMm is null)
            throw new ArgumentException($"{label} and its endpoints cannot be null.");
        if (!double.IsFinite(seg.StartMm.X) || !double.IsFinite(seg.StartMm.Y) ||
            !double.IsFinite(seg.EndMm.X) || !double.IsFinite(seg.EndMm.Y))
            throw new ArgumentOutOfRangeException(label, $"{label} coordinates must be finite.");
        if (double.Hypot(seg.EndMm.X - seg.StartMm.X, seg.EndMm.Y - seg.StartMm.Y) < 1e-4)
            throw new ArgumentException($"{label} has zero length.");
    }

    private static object[] ExtractCurveBodyCurves(object profileObj, string label)
    {
        dynamic profile = profileObj;
        dynamic curveBody = profile.CurveBody
            ?? throw new InvalidOperationException($"{label} sketch profile has no CurveBody (ensure it resides inside doc.Sketches).");
        dynamic curves = curveBody.Curves;
        int count = (int)curves.Count;
        if (count == 0)
            throw new InvalidOperationException($"{label} sketch profile produced 0 CurveBody curves.");
        var result = new object[count];
        for (int i = 1; i <= count; i++)
            result[i - 1] = (object)curves.Item(i);
        return result;
    }
}
