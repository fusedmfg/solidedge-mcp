using System.Collections;
using CadMcp.Core.Models;
using CadMcp.SolidEdge.Interop;
using CadMcp.SolidEdge.Resolution;
using Microsoft.Extensions.Logging;

namespace CadMcp.SolidEdge;

public sealed partial class SolidEdgeBackend
{
    // === Tier 6 (#1): Complete Assembly 3D Mates, Relation Lifecycle & Kinematic Articulation ===

    public Task<OperationResult> AddGearMateAsync(GearMateRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            ArgumentNullException.ThrowIfNull(request);
            if (string.IsNullOrWhiteSpace(request.Occurrence1Name))
                throw new ArgumentException("Occurrence1Name cannot be empty.", nameof(request));
            if (string.IsNullOrWhiteSpace(request.Occurrence2Name))
                throw new ArgumentException("Occurrence2Name cannot be empty.", nameof(request));
            if (!Enum.IsDefined(request.GearType))
                throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported GearMateType '{request.GearType}'.");
            if (!Enum.IsDefined(request.RatioType))
                throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported GearRatioType '{request.RatioType}'.");
            if (!double.IsFinite(request.Ratio1) || request.Ratio1 <= 0)
                throw new ArgumentOutOfRangeException(nameof(request), "Ratio1 must be a finite positive number.");
            if (!double.IsFinite(request.Ratio2) || request.Ratio2 <= 0)
                throw new ArgumentOutOfRangeException(nameof(request), "Ratio2 must be a finite positive number.");
            if (request.Face1Index < 0 || request.Face2Index < 0)
                throw new ArgumentOutOfRangeException(nameof(request), "Face indices must be 0 (auto-detect) or positive 1-based indices.");

            dynamic assy = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(assy, "AddGearMate", SeConstants.IgAssemblyDocument, SeConstants.IgSyncAssemblyDocument);
            dynamic occ1 = ReferenceResolver.FindOccurrence(assy, request.Occurrence1Name);
            dynamic occ2 = ReferenceResolver.FindOccurrence(assy, request.Occurrence2Name);
            string name1 = ComInterop.TryGetName(occ1, request.Occurrence1Name);
            string name2 = ComInterop.TryGetName(occ2, request.Occurrence2Name);
            if (string.Equals(name1, name2, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException($"Cannot create a gear mate between an occurrence and itself ('{name1}').", nameof(request));

            var (face1, idx1) = ResolveAxialFace((object)occ1, name1, request.Face1Index);
            var (face2, idx2) = ResolveAxialFace((object)occ2, name2, request.Face2Index);

            dynamic ref1 = assy.CreateReference(occ1, face1);
            dynamic ref2 = assy.CreateReference(occ2, face2);

            int unlockedCount = 0;
            if (request.UnlockAxialRotation)
            {
                unlockedCount += UnlockAxialRotation(occ1, _logger);
                unlockedCount += UnlockAxialRotation(occ2, _logger);
            }

            int gearTypeConst = request.GearType switch
            {
                GearMateType.RotaryRotary => SeConstants.IgRelation3dGearTypeRotaryRotary,
                GearMateType.RotaryLinear => SeConstants.IgRelation3dGearTypeRotaryLinear,
                GearMateType.LinearLinear => SeConstants.IgRelation3dGearTypeLinearLinear,
                _ => throw new ArgumentOutOfRangeException(nameof(request))
            };
            int ratioTypeConst = request.RatioType switch
            {
                GearRatioType.NumberOfTeeth => SeConstants.IgRelation3dGearRatioTypeNumberOfTeeth,
                GearRatioType.NumberOfTurns => SeConstants.IgRelation3dGearRatioTypeNumberOfTurns,
                _ => throw new ArgumentOutOfRangeException(nameof(request))
            };

            dynamic? rel = assy.Relations3d.AddGear(ref1, ref2, gearTypeConst, ratioTypeConst, request.Ratio1, request.Ratio2, request.Flip);
            if (rel is null)
                throw new InvalidOperationException($"Solid Edge failed to create Gear mate between '{name1}' and '{name2}'.");

            ValidateOrDeleteRelation(rel, "GearMate");
            double actualR1 = Convert.ToDouble(rel.RatioValue1);
            double actualR2 = Convert.ToDouble(rel.RatioValue2);
            return new OperationResult(
                true,
                $"Added Gear mate ({request.GearType}, {actualR1:G}:{actualR2:G}, Flip={request.Flip}) between '{name1}' (face #{idx1}) and '{name2}' (face #{idx2}).",
                ComInterop.TryGetName(rel, "GearMate"),
                new { Face1Index = idx1, Face2Index = idx2, Ratio1 = actualR1, Ratio2 = actualR2, Flip = request.Flip, UnlockedAxialRelations = unlockedCount });
        }, ct);

    public Task<OperationResult> AddAxialWithParallelOffsetMateAsync(AxialOffsetMateRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            ArgumentNullException.ThrowIfNull(request);
            if (string.IsNullOrWhiteSpace(request.Occurrence1Name))
                throw new ArgumentException("Occurrence1Name cannot be empty.", nameof(request));
            if (string.IsNullOrWhiteSpace(request.Occurrence2Name))
                throw new ArgumentException("Occurrence2Name cannot be empty.", nameof(request));
            if (!double.IsFinite(request.OffsetMm) || request.OffsetMm < 0)
                throw new ArgumentOutOfRangeException(nameof(request), "OffsetMm must be a finite non-negative number.");
            if (request.Face1Index < 0 || request.Face2Index < 0)
                throw new ArgumentOutOfRangeException(nameof(request), "Face indices must be 0 (auto-detect) or positive 1-based indices.");

            dynamic assy = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(assy, "AddAxialWithParallelOffsetMate", SeConstants.IgAssemblyDocument, SeConstants.IgSyncAssemblyDocument);
            dynamic occ1 = ReferenceResolver.FindOccurrence(assy, request.Occurrence1Name);
            dynamic occ2 = ReferenceResolver.FindOccurrence(assy, request.Occurrence2Name);
            string name1 = ComInterop.TryGetName(occ1, request.Occurrence1Name);
            string name2 = ComInterop.TryGetName(occ2, request.Occurrence2Name);
            if (string.Equals(name1, name2, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException($"Cannot create an axial parallel-offset mate between an occurrence and itself ('{name1}').", nameof(request));

            var (face1, idx1) = ResolveAxialFace((object)occ1, name1, request.Face1Index);
            var (face2, idx2) = ResolveAxialFace((object)occ2, name2, request.Face2Index);

            dynamic ref1 = assy.CreateReference(occ1, face1);
            dynamic ref2 = assy.CreateReference(occ2, face2);

            if (request.UngroundSecond)
                RemoveGroundRelations(occ2, _logger);

            dynamic? rel = assy.Relations3d.AddAxialWithParallelOffset(ref2, ref1, request.FixedOffset, SeConstants.MmToM(request.OffsetMm));
            if (rel is null)
                throw new InvalidOperationException($"Solid Edge failed to create AxialWithParallelOffset mate between '{name1}' and '{name2}'.");

            try
            {
                rel.FixedRotate = request.FixedRotate;
                ReferenceResolver.ValidateRelationStatus(rel, "AxialWithParallelOffset");
            }
            catch
            {
                TryDeleteRelation(rel, "AxialWithParallelOffset");
                throw;
            }
            double actualOffsetMm = Math.Round(SeConstants.MToMm(Convert.ToDouble(rel.Offset)), 4);
            ReferenceResolver.FitActiveView(assy);
            return new OperationResult(
                true,
                $"Added Axial parallel-offset mate ({actualOffsetMm:F2} mm, FixedRotate={request.FixedRotate}) between '{name1}' and '{name2}'.",
                ComInterop.TryGetName(rel, "AxialOffsetMate"),
                new { Face1Index = idx1, Face2Index = idx2, OffsetMm = actualOffsetMm, FixedRotate = request.FixedRotate });
        }, ct);

    public Task<OperationResult> AddAngularMateAsync(AngularMateRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            ArgumentNullException.ThrowIfNull(request);
            if (string.IsNullOrWhiteSpace(request.Occurrence1Name))
                throw new ArgumentException("Occurrence1Name cannot be empty.", nameof(request));
            if (string.IsNullOrWhiteSpace(request.Occurrence2Name))
                throw new ArgumentException("Occurrence2Name cannot be empty.", nameof(request));
            if (!double.IsFinite(request.AngleDeg))
                throw new ArgumentOutOfRangeException(nameof(request), "AngleDeg must be a finite number.");
            if (request.RangeLowDeg.HasValue != request.RangeHighDeg.HasValue)
                throw new ArgumentException("Both RangeLowDeg and RangeHighDeg must be provided together when configuring an angular range limit.", nameof(request));
            if (request.RangeLowDeg.HasValue && request.RangeHighDeg.HasValue)
            {
                if (!double.IsFinite(request.RangeLowDeg.Value) || !double.IsFinite(request.RangeHighDeg.Value))
                    throw new ArgumentOutOfRangeException(nameof(request), "RangeLowDeg and RangeHighDeg must be finite numbers.");
                if (request.RangeLowDeg.Value > request.RangeHighDeg.Value)
                    throw new ArgumentOutOfRangeException(nameof(request), $"RangeLowDeg ({request.RangeLowDeg.Value}) cannot exceed RangeHighDeg ({request.RangeHighDeg.Value}).");
            }

            dynamic assy = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(assy, "AddAngularMate", SeConstants.IgAssemblyDocument, SeConstants.IgSyncAssemblyDocument);
            dynamic occ1 = ReferenceResolver.FindOccurrence(assy, request.Occurrence1Name);
            dynamic occ2 = ReferenceResolver.FindOccurrence(assy, request.Occurrence2Name);
            string name1 = ComInterop.TryGetName(occ1, request.Occurrence1Name);
            string name2 = ComInterop.TryGetName(occ2, request.Occurrence2Name);
            if (string.Equals(name1, name2, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException($"Cannot create an angular mate between an occurrence and itself ('{name1}').", nameof(request));

            dynamic rp1Coll = occ1.OccurrenceDocument.RefPlanes;
            dynamic rp2Coll = occ2.OccurrenceDocument.RefPlanes;
            int rp1Count = (int)rp1Coll.Count;
            int rp2Count = (int)rp2Coll.Count;
            if (request.ReferencePlane1Index < 1 || request.ReferencePlane1Index > rp1Count)
                throw new ArgumentOutOfRangeException(nameof(request), $"ReferencePlane1Index {request.ReferencePlane1Index} out of range (1..{rp1Count}).");
            if (request.ReferencePlane2Index < 1 || request.ReferencePlane2Index > rp2Count)
                throw new ArgumentOutOfRangeException(nameof(request), $"ReferencePlane2Index {request.ReferencePlane2Index} out of range (1..{rp2Count}).");
            if (request.MeasurePlane1Index < 1 || request.MeasurePlane1Index > rp1Count)
                throw new ArgumentOutOfRangeException(nameof(request), $"MeasurePlane1Index {request.MeasurePlane1Index} out of range (1..{rp1Count}).");

            dynamic ref1 = assy.CreateReference(occ1, rp1Coll.Item(request.ReferencePlane1Index));
            dynamic ref2 = assy.CreateReference(occ2, rp2Coll.Item(request.ReferencePlane2Index));
            dynamic refMeasure1 = assy.CreateReference(occ1, rp1Coll.Item(request.MeasurePlane1Index));

            if (request.UngroundSecond)
                RemoveGroundRelations(occ2, _logger);

            object? relObj = ComInterop.Invoke(
                (object)assy.Relations3d,
                "AddAngular",
                _logger,
                (object)ref2,
                (object)ref1,
                request.ReverseElement2,
                request.ReverseElement1,
                (object)refMeasure1,
                ComInterop.NullDispatch,
                SeConstants.DegToRad(request.AngleDeg),
                request.MeasureToPositiveSide,
                request.MeasureFromPositiveSide,
                request.MeasureCcw);
            if (relObj is null)
                throw new InvalidOperationException($"Solid Edge failed to create Angular mate between '{name1}' and '{name2}'.");

            dynamic rel = relObj;
            if (request.RangeLowDeg.HasValue && request.RangeHighDeg.HasValue)
            {
                try
                {
                    ApplyRelationRange((object)rel, true, request.RangeLowDeg.Value, request.RangeHighDeg.Value, true);
                }
                catch
                {
                    TryDeleteRelation(rel, "AngularMate");
                    throw;
                }
            }
            ValidateOrDeleteRelation(rel, "AngularMate");
            double actualDeg = Math.Round(SeConstants.RadToDeg(Convert.ToDouble(rel.Angle)), 4);
            double? actualLowDeg = request.RangeLowDeg.HasValue ? Math.Round(SeConstants.RadToDeg(Convert.ToDouble(rel.RangeLow)), 4) : null;
            double? actualHighDeg = request.RangeHighDeg.HasValue ? Math.Round(SeConstants.RadToDeg(Convert.ToDouble(rel.RangeHigh)), 4) : null;
            ReferenceResolver.FitActiveView(assy);
            string rangeNote = actualLowDeg.HasValue ? $", range [{actualLowDeg:F2}, {actualHighDeg:F2}] deg" : "";
            return new OperationResult(
                true,
                $"Added Angular mate ({actualDeg:F2} deg{rangeNote}) between '{name1}' and '{name2}'.",
                ComInterop.TryGetName(rel, "AngularMate"),
                new { AngleDeg = actualDeg, RangeLowDeg = actualLowDeg, RangeHighDeg = actualHighDeg });
        }, ct);

    public Task<OperationResult> SetAssemblyRelationRangeAsync(int relationIndex, double rangeLow, double rangeHigh, bool enabled = true, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (relationIndex < 1)
                throw new ArgumentOutOfRangeException(nameof(relationIndex), "relationIndex must be >= 1.");
            if (!double.IsFinite(rangeLow) || !double.IsFinite(rangeHigh))
                throw new ArgumentOutOfRangeException(nameof(rangeLow), "rangeLow and rangeHigh must be finite numbers.");
            if (enabled && rangeLow > rangeHigh)
                throw new ArgumentOutOfRangeException(nameof(rangeLow), $"rangeLow ({rangeLow}) cannot exceed rangeHigh ({rangeHigh}).");

            dynamic assy = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(assy, "SetAssemblyRelationRange", SeConstants.IgAssemblyDocument, SeConstants.IgSyncAssemblyDocument);
            dynamic rels = assy.Relations3d;
            int count = (int)rels.Count;
            if (relationIndex > count)
                throw new ArgumentOutOfRangeException(nameof(relationIndex), $"relationIndex {relationIndex} is out of range (1..{count}).");

            dynamic rel = rels.Item(relationIndex);
            int typeCode = Convert.ToInt32(rel.Type);
            bool isAngular = typeCode == SeConstants.IgAngularRelation3d;
            bool isPlanar = typeCode == SeConstants.IgPlanarRelation3d;
            if (!isAngular && !isPlanar)
                throw new NotSupportedException($"Relation #{relationIndex} ({DescribeRelationType(typeCode)}) does not support range limits. Only Angular and Planar relations support range limits.");

            bool priorEnabled = isAngular ? (bool)rel.RangedAngle : (bool)rel.RangedOffset;
            double? priorLow = priorEnabled ? Convert.ToDouble(rel.RangeLow) : null;
            double? priorHigh = priorEnabled ? Convert.ToDouble(rel.RangeHigh) : null;

            try
            {
                ApplyRelationRange((object)rel, isAngular, rangeLow, rangeHigh, enabled);
                ReferenceResolver.ValidateRelationStatus(rel, isAngular ? "AngularRange" : "PlanarRange");
            }
            catch
            {
                try
                {
                    if (isAngular) rel.RangedAngle = priorEnabled;
                    else rel.RangedOffset = priorEnabled;
                    if (priorEnabled && priorLow.HasValue && priorHigh.HasValue)
                    {
                        double curHigh = Convert.ToDouble(rel.RangeHigh);
                        if (priorLow.Value > curHigh) { rel.RangeHigh = priorHigh.Value; rel.RangeLow = priorLow.Value; }
                        else { rel.RangeLow = priorLow.Value; rel.RangeHigh = priorHigh.Value; }
                    }
                }
                catch (Exception rollbackEx)
                {
                    _logger.LogDebug(rollbackEx, "Best-effort rollback of relation #{Index} range state failed.", relationIndex);
                }
                throw;
            }

            double? actualLow = enabled
                ? (isAngular ? Math.Round(SeConstants.RadToDeg(Convert.ToDouble(rel.RangeLow)), 4) : Math.Round(SeConstants.MToMm(Convert.ToDouble(rel.RangeLow)), 4))
                : null;
            double? actualHigh = enabled
                ? (isAngular ? Math.Round(SeConstants.RadToDeg(Convert.ToDouble(rel.RangeHigh)), 4) : Math.Round(SeConstants.MToMm(Convert.ToDouble(rel.RangeHigh)), 4))
                : null;
            string unit = isAngular ? "deg" : "mm";
            return new OperationResult(
                true,
                enabled
                    ? $"Set {(isAngular ? "Angular" : "Planar")} relation #{relationIndex} range limit to [{actualLow:F2}, {actualHigh:F2}] {unit}."
                    : $"Disabled range limit on {(isAngular ? "Angular" : "Planar")} relation #{relationIndex}.",
                ComInterop.TryGetName(rel, $"Relation_{relationIndex}"),
                new { RelationIndex = relationIndex, Enabled = enabled, RangeLow = actualLow, RangeHigh = actualHigh, Units = unit });
        }, ct);

    private static void ApplyRelationRange(dynamic rel, bool isAngular, double rangeLow, double rangeHigh, bool enabled)
    {
        if (isAngular)
            rel.RangedAngle = enabled;
        else
            rel.RangedOffset = enabled;

        bool actualEnabled = isAngular ? (bool)rel.RangedAngle : (bool)rel.RangedOffset;
        if (actualEnabled != enabled)
            throw new InvalidOperationException($"Solid Edge did not update {(isAngular ? "RangedAngle" : "RangedOffset")} to {enabled}.");

        if (!enabled)
            return;

        double lowSi = isAngular ? SeConstants.DegToRad(rangeLow) : SeConstants.MmToM(rangeLow);
        double highSi = isAngular ? SeConstants.DegToRad(rangeHigh) : SeConstants.MmToM(rangeHigh);

        // Solid Edge silently clamps RangeLow if assigned above the current RangeHigh (which defaults to 0).
        // Set whichever bound expands the interval first so neither assignment is clamped.
        double currentHigh = Convert.ToDouble(rel.RangeHigh);
        if (lowSi > currentHigh)
        {
            rel.RangeHigh = highSi;
            rel.RangeLow = lowSi;
        }
        else
        {
            rel.RangeLow = lowSi;
            rel.RangeHigh = highSi;
        }

        double readLow = Convert.ToDouble(rel.RangeLow);
        double readHigh = Convert.ToDouble(rel.RangeHigh);
        double tol = isAngular ? 1e-3 : 1e-5;
        if (Math.Abs(readLow - lowSi) > tol || Math.Abs(readHigh - highSi) > tol)
        {
            string unit = isAngular ? "deg" : "mm";
            double gotLow = isAngular ? SeConstants.RadToDeg(readLow) : SeConstants.MToMm(readLow);
            double gotHigh = isAngular ? SeConstants.RadToDeg(readHigh) : SeConstants.MToMm(readHigh);
            throw new InvalidOperationException(
                $"Solid Edge did not persist range [{rangeLow:F2}, {rangeHigh:F2}] {unit} (read back [{gotLow:F2}, {gotHigh:F2}] {unit}). Ensure the current mate value lies within the range.");
        }
    }

    public Task<OperationResult> AddTangentMateAsync(TangentMateRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            ArgumentNullException.ThrowIfNull(request);
            if (string.IsNullOrWhiteSpace(request.Occurrence1Name))
                throw new ArgumentException("Occurrence1Name cannot be empty.", nameof(request));
            if (string.IsNullOrWhiteSpace(request.Occurrence2Name))
                throw new ArgumentException("Occurrence2Name cannot be empty.", nameof(request));
            if (!double.IsFinite(request.OffsetMm))
                throw new ArgumentOutOfRangeException(nameof(request), "OffsetMm must be a finite number.");
            if (request.Face1Index < 0 || request.Face2Index < 0)
                throw new ArgumentOutOfRangeException(nameof(request), "Face indices must be 0 (auto-detect) or positive 1-based indices.");

            dynamic assy = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(assy, "AddTangentMate", SeConstants.IgAssemblyDocument, SeConstants.IgSyncAssemblyDocument);
            dynamic occ1 = ReferenceResolver.FindOccurrence(assy, request.Occurrence1Name);
            dynamic occ2 = ReferenceResolver.FindOccurrence(assy, request.Occurrence2Name);
            string name1 = ComInterop.TryGetName(occ1, request.Occurrence1Name);
            string name2 = ComInterop.TryGetName(occ2, request.Occurrence2Name);
            if (string.Equals(name1, name2, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException($"Cannot create a tangent mate between an occurrence and itself ('{name1}').", nameof(request));

            var (face1, idx1) = ResolveOccurrenceFace((object)occ1, name1, request.Face1Index, preferCylindrical: true);
            var (face2, idx2) = ResolveOccurrenceFace((object)occ2, name2, request.Face2Index, preferCylindrical: false);

            dynamic ref1 = assy.CreateReference(occ1, face1);
            dynamic ref2 = assy.CreateReference(occ2, face2);

            if (request.UngroundSecond)
                RemoveGroundRelations(occ2, _logger);

            Array pt1 = new double[] { 0, 0, 0 };
            Array pt2 = new double[] { 0, 0, 0 };
            dynamic? rel = assy.Relations3d.AddTangent(ref2, ref1, ref pt1, ref pt2, SeConstants.MmToM(request.OffsetMm), request.HalfSpacePositive);
            if (rel is null)
                throw new InvalidOperationException($"Solid Edge failed to create Tangent mate between '{name1}' and '{name2}'.");

            ValidateOrDeleteRelation(rel, "TangentMate");
            double actualOffsetMm = Math.Round(SeConstants.MToMm(Convert.ToDouble(rel.Offset)), 4);
            ReferenceResolver.FitActiveView(assy);
            return new OperationResult(
                true,
                $"Added Tangent mate (offset {actualOffsetMm:F2} mm) between '{name1}' (face #{idx1}) and '{name2}' (face #{idx2}).",
                ComInterop.TryGetName(rel, "TangentMate"),
                new { Face1Index = idx1, Face2Index = idx2, OffsetMm = actualOffsetMm });
        }, ct);

    public Task<OperationResult> AddPointMateAsync(PointMateRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            ArgumentNullException.ThrowIfNull(request);
            if (string.IsNullOrWhiteSpace(request.Occurrence1Name))
                throw new ArgumentException("Occurrence1Name cannot be empty.", nameof(request));
            if (string.IsNullOrWhiteSpace(request.Occurrence2Name))
                throw new ArgumentException("Occurrence2Name cannot be empty.", nameof(request));
            if (request.Edge1Index < 1 || request.Edge2Index < 1)
                throw new ArgumentOutOfRangeException(nameof(request), "Edge indices must be >= 1.");
            if (!Enum.IsDefined(request.KeyPoint1) || !Enum.IsDefined(request.KeyPoint2))
                throw new ArgumentOutOfRangeException(nameof(request), "Unsupported PointMateKeyPoint value.");

            dynamic assy = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(assy, "AddPointMate", SeConstants.IgAssemblyDocument, SeConstants.IgSyncAssemblyDocument);
            dynamic occ1 = ReferenceResolver.FindOccurrence(assy, request.Occurrence1Name);
            dynamic occ2 = ReferenceResolver.FindOccurrence(assy, request.Occurrence2Name);
            string name1 = ComInterop.TryGetName(occ1, request.Occurrence1Name);
            string name2 = ComInterop.TryGetName(occ2, request.Occurrence2Name);
            if (string.Equals(name1, name2, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException($"Cannot create a point mate between an occurrence and itself ('{name1}').", nameof(request));

            dynamic edge1 = ResolveOccurrenceEdge((object)occ1, name1, request.Edge1Index);
            dynamic edge2 = ResolveOccurrenceEdge((object)occ2, name2, request.Edge2Index);
            dynamic ref1 = assy.CreateReference(occ1, edge1);
            dynamic ref2 = assy.CreateReference(occ2, edge2);

            if (request.UngroundSecond)
                RemoveGroundRelations(occ2, _logger);

            int kp1 = MapKeyPoint(request.KeyPoint1);
            int kp2 = MapKeyPoint(request.KeyPoint2);
            dynamic? rel = assy.Relations3d.AddPoint(ref2, kp2, ref1, kp1);
            if (rel is null)
                throw new InvalidOperationException($"Solid Edge failed to create Point mate between '{name1}' and '{name2}'.");

            ValidateOrDeleteRelation(rel, "PointMate");
            ReferenceResolver.FitActiveView(assy);
            return new OperationResult(
                true,
                $"Added Point mate ({request.KeyPoint1} on '{name1}' edge #{request.Edge1Index} to {request.KeyPoint2} on '{name2}' edge #{request.Edge2Index}).",
                ComInterop.TryGetName(rel, "PointMate"));
        }, ct);

    public Task<OperationResult> AddCenterPlaneMateAsync(CenterPlaneMateRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            ArgumentNullException.ThrowIfNull(request);
            if (string.IsNullOrWhiteSpace(request.PlacementOccurrenceName))
                throw new ArgumentException("PlacementOccurrenceName cannot be empty.", nameof(request));
            if (string.IsNullOrWhiteSpace(request.TargetOccurrenceName))
                throw new ArgumentException("TargetOccurrenceName cannot be empty.", nameof(request));
            if (request.PlacementFace1Index < 1 || request.PlacementFace2Index < 1 || request.PlacementFace1Index == request.PlacementFace2Index)
                throw new ArgumentOutOfRangeException(nameof(request), "PlacementFace1Index and PlacementFace2Index must be distinct 1-based indices.");
            if (request.TargetFace1Index < 1 || request.TargetFace2Index < 1 || request.TargetFace1Index == request.TargetFace2Index)
                throw new ArgumentOutOfRangeException(nameof(request), "TargetFace1Index and TargetFace2Index must be distinct 1-based indices.");

            dynamic assy = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(assy, "AddCenterPlaneMate", SeConstants.IgAssemblyDocument, SeConstants.IgSyncAssemblyDocument);
            dynamic occPlace = ReferenceResolver.FindOccurrence(assy, request.PlacementOccurrenceName);
            dynamic occTarget = ReferenceResolver.FindOccurrence(assy, request.TargetOccurrenceName);
            string placeName = ComInterop.TryGetName(occPlace, request.PlacementOccurrenceName);
            string targetName = ComInterop.TryGetName(occTarget, request.TargetOccurrenceName);
            if (string.Equals(placeName, targetName, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException($"Cannot create a center-plane mate between an occurrence and itself ('{placeName}').", nameof(request));

            var (pf1, _) = ResolveOccurrenceFace((object)occPlace, placeName, request.PlacementFace1Index, preferCylindrical: false);
            var (pf2, _) = ResolveOccurrenceFace((object)occPlace, placeName, request.PlacementFace2Index, preferCylindrical: false);
            var (tf1, _) = ResolveOccurrenceFace((object)occTarget, targetName, request.TargetFace1Index, preferCylindrical: false);
            var (tf2, _) = ResolveOccurrenceFace((object)occTarget, targetName, request.TargetFace2Index, preferCylindrical: false);

            dynamic r1a = assy.CreateReference(occPlace, pf1);
            dynamic r1b = assy.CreateReference(occPlace, pf2);
            dynamic r2a = assy.CreateReference(occTarget, tf1);
            dynamic r2b = assy.CreateReference(occTarget, tf2);

            if (request.UngroundPlacement)
                RemoveGroundRelations(occPlace, _logger);

            Array p1 = new double[] { 0, 0, 0 };
            Array p2 = new double[] { 0, 0, 0 };
            Array p3 = new double[] { 0, 0, 0 };
            Array p4 = new double[] { 0, 0, 0 };
            dynamic? rel = assy.Relations3d.AddCenterPlane(r1a, r1b, r2a, r2b, ref p1, ref p2, ref p3, ref p4);
            if (rel is null)
                throw new InvalidOperationException($"Solid Edge failed to create CenterPlane mate between '{placeName}' and '{targetName}'.");

            ValidateOrDeleteRelation(rel, "CenterPlaneMate");
            ReferenceResolver.FitActiveView(assy);
            return new OperationResult(
                true,
                $"Added CenterPlane mate centering '{placeName}' (faces #{request.PlacementFace1Index}/#{request.PlacementFace2Index}) on '{targetName}' (faces #{request.TargetFace1Index}/#{request.TargetFace2Index}).",
                ComInterop.TryGetName(rel, "CenterPlaneMate"));
        }, ct);

    public Task<IReadOnlyList<FaceTopologyInfo>> QueryOccurrenceFacesAsync(
        string occurrenceName,
        string? geometryFilter = null,
        CancellationToken ct = default) =>
        _session.RunOnStaAsync<IReadOnlyList<FaceTopologyInfo>>(() =>
        {
            if (string.IsNullOrWhiteSpace(occurrenceName))
                throw new ArgumentException("OccurrenceName cannot be empty.", nameof(occurrenceName));

            dynamic assy = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(assy, "QueryOccurrenceFaces", SeConstants.IgAssemblyDocument, SeConstants.IgSyncAssemblyDocument);
            dynamic occ = ReferenceResolver.FindOccurrence(assy, occurrenceName);
            dynamic? occDoc = occ.OccurrenceDocument;
            if (occDoc is null)
                throw new InvalidOperationException($"Occurrence '{occurrenceName}' has no loaded document (it may be suppressed or unloaded).");
            ReferenceResolver.RequireDocumentType(occDoc, "QueryOccurrenceFaces",
                SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument,
                SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            return Topology.TopologyQueryService.QueryFaces(occDoc, geometryFilter);
        }, ct);

    public Task<OperationResult> AddPlanarFaceMateAsync(PlanarFaceMateRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            ArgumentNullException.ThrowIfNull(request);
            if (string.IsNullOrWhiteSpace(request.Occurrence1Name))
                throw new ArgumentException("Occurrence1Name cannot be empty.", nameof(request));
            if (string.IsNullOrWhiteSpace(request.Occurrence2Name))
                throw new ArgumentException("Occurrence2Name cannot be empty.", nameof(request));
            if (request.Face1Index < 0 || request.Face2Index < 0)
                throw new ArgumentOutOfRangeException(nameof(request), "Face indices must be >= 0 (0 = auto-detect first planar face).");
            if (!double.IsFinite(request.OffsetMm))
                throw new ArgumentOutOfRangeException(nameof(request), "OffsetMm must be finite.");
            if (!request.FixedOffset && Math.Abs(request.OffsetMm) > 1e-6)
                throw new ArgumentException("Non-zero OffsetMm cannot be combined with FixedOffset=false (floating offset).", nameof(request));

            dynamic assy = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(assy, "AddPlanarFaceMate", SeConstants.IgAssemblyDocument, SeConstants.IgSyncAssemblyDocument);
            dynamic occ1 = ReferenceResolver.FindOccurrence(assy, request.Occurrence1Name);
            dynamic occ2 = ReferenceResolver.FindOccurrence(assy, request.Occurrence2Name);
            string name1 = ComInterop.TryGetName(occ1, request.Occurrence1Name);
            string name2 = ComInterop.TryGetName(occ2, request.Occurrence2Name);
            if (string.Equals(name1, name2, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException($"Cannot create a planar face mate between an occurrence and itself ('{name1}').", nameof(request));

            var (face1, idx1) = ResolveOccurrenceFace((object)occ1, name1, request.Face1Index, preferCylindrical: false);
            var (face2, idx2) = ResolveOccurrenceFace((object)occ2, name2, request.Face2Index, preferCylindrical: false);
            if (request.Face1Index > 0 && !string.Equals(Topology.TopologyQueryService.DescribeTopologyGeometry(face1), "Planar", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException($"Face index {idx1} on '{name1}' is not Planar.", nameof(request));
            if (request.Face2Index > 0 && !string.Equals(Topology.TopologyQueryService.DescribeTopologyGeometry(face2), "Planar", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException($"Face index {idx2} on '{name2}' is not Planar.", nameof(request));

            dynamic ref1 = assy.CreateReference(occ1, face1);
            dynamic ref2 = assy.CreateReference(occ2, face2);

            if (request.UngroundSecond)
                RemoveGroundRelations(occ2, _logger);

            Array pt1 = new double[] { 0, 0, 0 };
            Array pt2 = new double[] { 0, 0, 0 };
            // Element1 = moving placement occurrence (occ2), Element2 = stationary target occurrence (occ1)
            dynamic? rel = assy.Relations3d.AddPlanar(ref2, ref1, request.AlignNormals, ref pt2, ref pt1);
            if (rel is null)
                throw new InvalidOperationException($"Solid Edge failed to create Planar face mate between '{name1}' and '{name2}'.");

            try
            {
                rel.NormalsAligned = request.AlignNormals;
                rel.FixedOffset = request.FixedOffset;
                if (request.FixedOffset)
                    rel.Offset = SeConstants.MmToM(request.OffsetMm);
            }
            catch
            {
                TryDeleteRelation(rel, "PlanarFaceMate");
                throw;
            }

            ValidateOrDeleteRelation(rel, "PlanarFaceMate");
            bool actualAligned = Convert.ToBoolean(rel.NormalsAligned);
            bool actualFixed = Convert.ToBoolean(rel.FixedOffset);
            double actualOffsetMm = Math.Round(SeConstants.MToMm(Convert.ToDouble(rel.Offset)), 4);
            if (actualAligned != request.AlignNormals || actualFixed != request.FixedOffset ||
                (request.FixedOffset && Math.Abs(actualOffsetMm - request.OffsetMm) > 1e-2))
            {
                TryDeleteRelation(rel, "PlanarFaceMate");
                throw new InvalidOperationException(
                    $"Solid Edge PlanarFaceMate did not honor requested parameters (requested AlignNormals={request.AlignNormals}, FixedOffset={request.FixedOffset}, OffsetMm={request.OffsetMm:F2}; actual AlignNormals={actualAligned}, FixedOffset={actualFixed}, OffsetMm={actualOffsetMm:F2}).");
            }

            ReferenceResolver.FitActiveView(assy);
            string modeLabel = actualAligned ? "Planar Align" : "Planar Mate";
            return new OperationResult(
                true,
                $"Added {modeLabel} (offset {actualOffsetMm:F2} mm, fixed={actualFixed}) between '{name1}' (face #{idx1}) and '{name2}' (face #{idx2}).",
                ComInterop.TryGetName(rel, "PlanarFaceMate"),
                new { Face1Index = idx1, Face2Index = idx2, NormalsAligned = actualAligned, FixedOffset = actualFixed, OffsetMm = actualOffsetMm });
        }, ct);

    public Task<OperationResult> AddCoordinateSystemMateAsync(CoordinateSystemMateRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            ArgumentNullException.ThrowIfNull(request);
            if (string.IsNullOrWhiteSpace(request.Occurrence1Name))
                throw new ArgumentException("Occurrence1Name cannot be empty.", nameof(request));
            if (string.IsNullOrWhiteSpace(request.Occurrence2Name))
                throw new ArgumentException("Occurrence2Name cannot be empty.", nameof(request));
            if (request.CoordSys1Index < 1 || request.CoordSys2Index < 1)
                throw new ArgumentOutOfRangeException(nameof(request), "Coordinate system indices must be >= 1.");

            dynamic assy = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(assy, "AddCoordinateSystemMate", SeConstants.IgAssemblyDocument, SeConstants.IgSyncAssemblyDocument);
            dynamic occ1 = ReferenceResolver.FindOccurrence(assy, request.Occurrence1Name);
            dynamic occ2 = ReferenceResolver.FindOccurrence(assy, request.Occurrence2Name);
            string name1 = ComInterop.TryGetName(occ1, request.Occurrence1Name);
            string name2 = ComInterop.TryGetName(occ2, request.Occurrence2Name);
            if (string.Equals(name1, name2, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException($"Cannot create a coordinate-system mate between an occurrence and itself ('{name1}').", nameof(request));

            dynamic csColl1 = occ1.OccurrenceDocument.CoordinateSystems;
            dynamic csColl2 = occ2.OccurrenceDocument.CoordinateSystems;
            int count1 = (int)csColl1.Count;
            int count2 = (int)csColl2.Count;
            if (request.CoordSys1Index > count1)
                throw new ArgumentOutOfRangeException(nameof(request), $"CoordSys1Index {request.CoordSys1Index} out of range (1..{count1}) on '{name1}'.");
            if (request.CoordSys2Index > count2)
                throw new ArgumentOutOfRangeException(nameof(request), $"CoordSys2Index {request.CoordSys2Index} out of range (1..{count2}) on '{name2}'.");

            dynamic ref1 = assy.CreateReference(occ1, csColl1.Item(request.CoordSys1Index));
            dynamic ref2 = assy.CreateReference(occ2, csColl2.Item(request.CoordSys2Index));

            if (request.UngroundSecond)
                RemoveGroundRelations(occ2, _logger);

            dynamic? rel = assy.Relations3d.AddCoordinateSystem(ref2, ref1);
            if (rel is null)
                throw new InvalidOperationException($"Solid Edge failed to create CoordinateSystem mate between '{name1}' and '{name2}'.");

            ValidateOrDeleteRelation(rel, "CoordinateSystemMate");
            ReferenceResolver.FitActiveView(assy);
            return new OperationResult(
                true,
                $"Added CoordinateSystem mate between '{name1}' (CS #{request.CoordSys1Index}) and '{name2}' (CS #{request.CoordSys2Index}).",
                ComInterop.TryGetName(rel, "CoordinateSystemMate"));
        }, ct);

    public Task<OperationResult> AddRigidSetAsync(IReadOnlyList<string> occurrenceNames, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (occurrenceNames is null || occurrenceNames.Count < 2)
                throw new ArgumentException("AddRigidSet requires at least 2 occurrence names.", nameof(occurrenceNames));
            if (occurrenceNames.Any(string.IsNullOrWhiteSpace))
                throw new ArgumentException("Occurrence names cannot be null or empty.", nameof(occurrenceNames));

            dynamic assy = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(assy, "AddRigidSet", SeConstants.IgAssemblyDocument, SeConstants.IgSyncAssemblyDocument);

            var occs = new List<object>(occurrenceNames.Count);
            var resolvedNames = new List<string>(occurrenceNames.Count);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string rawName in occurrenceNames)
            {
                dynamic occ = ReferenceResolver.FindOccurrence(assy, rawName);
                string resolved = ComInterop.TryGetName(occ, rawName);
                if (!seen.Add(resolved))
                    throw new ArgumentException($"Duplicate occurrence '{resolved}' in RigidSet.", nameof(occurrenceNames));
                occs.Add((object)occ);
                resolvedNames.Add(resolved);
            }

            object? relObj = ComInterop.InvokeByRef(
                (object)assy.Relations3d,
                "AddRigidSet",
                [1],
                _logger,
                occs.Count,
                ComInterop.ToUnknownArray(occs.ToArray()));
            if (relObj is null)
                throw new InvalidOperationException("Solid Edge failed to create RigidSet relation.");

            dynamic rel = relObj;
            ValidateOrDeleteRelation(rel, "RigidSet");
            int actualCount = Convert.ToInt32(rel.OccurrenceCount);
            return new OperationResult(
                true,
                $"Added RigidSet binding {actualCount} occurrence(s): {string.Join(", ", resolvedNames)}.",
                ComInterop.TryGetName(rel, "RigidSet"),
                new { OccurrenceCount = actualCount, Occurrences = resolvedNames });
        }, ct);

    public Task<IReadOnlyList<AssemblyRelationInfo>> ListAssemblyRelationsAsync(CancellationToken ct = default) =>
        _session.RunOnStaAsync<IReadOnlyList<AssemblyRelationInfo>>(() =>
        {
            dynamic assy = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(assy, "ListAssemblyRelations", SeConstants.IgAssemblyDocument, SeConstants.IgSyncAssemblyDocument);

            dynamic rels = assy.Relations3d;
            int count = (int)rels.Count;
            var list = new List<AssemblyRelationInfo>(count);

            for (int i = 1; i <= count; i++)
            {
                dynamic r = rels.Item(i);
                int typeCode = 0;
                try { typeCode = Convert.ToInt32(r.Type); }
                catch (Exception ex) { _logger.LogDebug(ex, "Could not read Relation3d.Type for relation #{Index}.", i); }
                string typeName = DescribeRelationType(typeCode);
                bool solved = false;
                try { solved = Convert.ToInt32(r.Status) == SeConstants.IgRelation3dStatusSolved; }
                catch (Exception ex) { _logger.LogDebug(ex, "Could not read Relation3d.Status for relation #{Index}.", i); }
                bool suppressed = false;
                try { suppressed = (bool)r.Suppress; }
                catch (Exception ex) { _logger.LogDebug(ex, "Could not read Relation3d.Suppress for relation #{Index}.", i); }

                string? occ1Name = TryGetRelationOccurrenceName(r, "Occurrence1");
                string? occ2Name = TryGetRelationOccurrenceName(r, "Occurrence2");
                double? offsetMm = null;
                double? angleDeg = null;
                double? ratio1 = null;
                double? ratio2 = null;
                bool? fixedRotate = null;

                if (typeCode is SeConstants.IgPlanarRelation3d or SeConstants.IgAxialRelation3d or SeConstants.IgTangentRelation3d)
                {
                    try { offsetMm = Math.Round(SeConstants.MToMm(Convert.ToDouble(r.Offset)), 4); }
                    catch (Exception ex) { _logger.LogDebug(ex, "Could not read Offset for {Type} relation #{Index}.", typeName, i); }
                }
                if (typeCode == SeConstants.IgAxialRelation3d)
                {
                    try { fixedRotate = (bool)r.FixedRotate; }
                    catch (Exception ex) { _logger.LogDebug(ex, "Could not read FixedRotate for Axial relation #{Index}.", i); }
                }
                if (typeCode == SeConstants.IgAngularRelation3d)
                {
                    try { angleDeg = Math.Round(SeConstants.RadToDeg(Convert.ToDouble(r.Angle)), 4); }
                    catch (Exception ex) { _logger.LogDebug(ex, "Could not read Angle for Angular relation #{Index}.", i); }
                }
                if (typeCode == SeConstants.IgGearRelation3d)
                {
                    try { ratio1 = Convert.ToDouble(r.RatioValue1); ratio2 = Convert.ToDouble(r.RatioValue2); }
                    catch (Exception ex) { _logger.LogDebug(ex, "Could not read RatioValue1/2 for Gear relation #{Index}.", i); }
                }

                list.Add(new AssemblyRelationInfo(
                    i,
                    ComInterop.TryGetName(r, $"{typeName}_{i}"),
                    typeName,
                    solved,
                    suppressed,
                    occ1Name,
                    occ2Name,
                    offsetMm,
                    angleDeg,
                    ratio1,
                    ratio2,
                    fixedRotate));
            }

            return list;
        }, ct);

    public Task<OperationResult> ManageAssemblyRelationAsync(
        int relationIndex,
        AssemblyRelationAction action,
        double? value = null,
        bool? flag = null,
        CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (relationIndex < 1)
                throw new ArgumentOutOfRangeException(nameof(relationIndex), "relationIndex must be >= 1.");
            if (!Enum.IsDefined(action))
                throw new ArgumentOutOfRangeException(nameof(action), $"Unsupported AssemblyRelationAction '{action}'.");
            if ((action == AssemblyRelationAction.SetOffset || action == AssemblyRelationAction.SetAngle) && (!value.HasValue || !double.IsFinite(value.Value)))
                throw new ArgumentException($"A finite numeric value is required for action '{action}'.", nameof(value));
            if (action == AssemblyRelationAction.SetFixedRotate && !flag.HasValue)
                throw new ArgumentException("A boolean flag is required for action 'SetFixedRotate'.", nameof(flag));

            dynamic assy = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(assy, "ManageAssemblyRelation", SeConstants.IgAssemblyDocument, SeConstants.IgSyncAssemblyDocument);
            dynamic rels = assy.Relations3d;
            int count = (int)rels.Count;
            if (relationIndex > count)
                throw new ArgumentOutOfRangeException(nameof(relationIndex), $"relationIndex {relationIndex} is out of range (1..{count}).");

            dynamic rel = rels.Item(relationIndex);
            int typeCode = 0;
            try { typeCode = Convert.ToInt32(rel.Type); }
            catch (Exception ex) { _logger.LogDebug(ex, "Could not read Relation3d.Type for relation #{Index}.", relationIndex); }
            string typeName = DescribeRelationType(typeCode);
            string relName = ComInterop.TryGetName(rel, $"{typeName}_{relationIndex}");

            switch (action)
            {
                case AssemblyRelationAction.Suppress:
                    rel.Suppress = true;
                    if (!(bool)rel.Suppress)
                        throw new InvalidOperationException($"Solid Edge did not suppress relation #{relationIndex} ('{relName}').");
                    return new OperationResult(true, $"Suppressed relation #{relationIndex} ('{relName}', {typeName}).", relName);

                case AssemblyRelationAction.Unsuppress:
                    rel.Suppress = false;
                    if ((bool)rel.Suppress)
                        throw new InvalidOperationException($"Solid Edge did not unsuppress relation #{relationIndex} ('{relName}').");
                    ReferenceResolver.ValidateRelationStatus(rel, $"{typeName}Unsuppress");
                    return new OperationResult(true, $"Unsuppressed relation #{relationIndex} ('{relName}', {typeName}).", relName);

                case AssemblyRelationAction.Delete:
                    rel.Delete();
                    int afterCount = (int)rels.Count;
                    if (afterCount >= count)
                        throw new InvalidOperationException($"Solid Edge did not delete relation #{relationIndex} ('{relName}').");
                    return new OperationResult(true, $"Deleted relation #{relationIndex} ('{relName}', {typeName}).", relName, new { RemainingRelations = afterCount });

                case AssemblyRelationAction.SetOffset:
                    if (typeCode is not (SeConstants.IgPlanarRelation3d or SeConstants.IgAxialRelation3d or SeConstants.IgTangentRelation3d))
                        throw new InvalidOperationException($"SetOffset is only supported on Planar, Axial, or Tangent relations (relation #{relationIndex} is '{typeName}').");
                    rel.Offset = SeConstants.MmToM(value!.Value);
                    ReferenceResolver.ValidateRelationStatus(rel, $"{typeName}SetOffset");
                    double readOffsetMm = Math.Round(SeConstants.MToMm(Convert.ToDouble(rel.Offset)), 4);
                    if (Math.Abs(readOffsetMm - value.Value) > 0.05)
                        throw new InvalidOperationException($"Offset read-back mismatch on '{relName}': requested {value.Value:F3} mm, read back {readOffsetMm:F3} mm.");
                    return new OperationResult(true, $"Updated offset on '{relName}' to {readOffsetMm:F3} mm.", relName, new { OffsetMm = readOffsetMm });

                case AssemblyRelationAction.SetAngle:
                    if (typeCode != SeConstants.IgAngularRelation3d)
                        throw new InvalidOperationException($"SetAngle is only supported on Angular relations (relation #{relationIndex} is '{typeName}').");
                    rel.Angle = SeConstants.DegToRad(value!.Value);
                    ReferenceResolver.ValidateRelationStatus(rel, "AngularSetAngle");
                    double readAngleDeg = Math.Round(SeConstants.RadToDeg(Convert.ToDouble(rel.Angle)), 4);
                    if (Math.Abs(NormalizeAngleDeltaDeg(readAngleDeg - value.Value)) > 0.1)
                        throw new InvalidOperationException($"Angle read-back mismatch on '{relName}': requested {value.Value:F3} deg, read back {readAngleDeg:F3} deg.");
                    return new OperationResult(true, $"Updated angle on '{relName}' to {readAngleDeg:F3} deg.", relName, new { AngleDeg = readAngleDeg });

                case AssemblyRelationAction.SetFixedRotate:
                    if (typeCode != SeConstants.IgAxialRelation3d)
                        throw new InvalidOperationException($"SetFixedRotate is only supported on Axial relations (relation #{relationIndex} is '{typeName}').");
                    rel.FixedRotate = flag!.Value;
                    bool actualFixed = (bool)rel.FixedRotate;
                    if (actualFixed != flag.Value)
                        throw new InvalidOperationException($"Solid Edge did not update FixedRotate on '{relName}' to {flag.Value}.");
                    ReferenceResolver.ValidateRelationStatus(rel, "AxialSetFixedRotate");
                    return new OperationResult(true, $"Set FixedRotate={actualFixed} on Axial relation '{relName}'.", relName, new { FixedRotate = actualFixed });

                case AssemblyRelationAction.Flip:
                    rel.Flip();
                    ReferenceResolver.ValidateRelationStatus(rel, $"{typeName}Flip");
                    return new OperationResult(true, $"Flipped relation #{relationIndex} ('{relName}', {typeName}).", relName);

                default:
                    throw new ArgumentOutOfRangeException(nameof(action));
            }
        }, ct);

    public Task<DragComponentResult> DragComponentAsync(DragComponentRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync<DragComponentResult>(() =>
        {
            ValidateDragRequest(request);
            dynamic assy = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(assy, "DragComponent", SeConstants.IgAssemblyDocument, SeConstants.IgSyncAssemblyDocument);
            dynamic occ = ReferenceResolver.FindOccurrence(assy, request.OccurrenceName);
            return ExecuteDragOnSta(assy, occ, request);
        }, ct);

    public Task<KinematicSweepResult> KinematicSweepAsync(KinematicSweepRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync<KinematicSweepResult>(() =>
        {
            ArgumentNullException.ThrowIfNull(request);
            if (string.IsNullOrWhiteSpace(request.OccurrenceName))
                throw new ArgumentException("OccurrenceName cannot be empty.", nameof(request));
            if (!Enum.IsDefined(request.Mode))
                throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported DragComponentMode '{request.Mode}'.");
            if (!double.IsFinite(request.TotalAmount) || Math.Abs(request.TotalAmount) < 1e-9)
                throw new ArgumentOutOfRangeException(nameof(request), "TotalAmount must be a finite non-zero number.");
            if (request.Steps < 1 || request.Steps > 360)
                throw new ArgumentOutOfRangeException(nameof(request), "Steps must be between 1 and 360.");
            double dirLen = Math.Sqrt(request.DirectionX * request.DirectionX + request.DirectionY * request.DirectionY + request.DirectionZ * request.DirectionZ);
            if (!double.IsFinite(dirLen) || dirLen < 1e-9)
                throw new ArgumentOutOfRangeException(nameof(request), "Direction vector must be finite and non-zero.");
            if (request.CaptureFramesDirectory is not null && (request.FrameWidth < 64 || request.FrameHeight < 64))
                throw new ArgumentOutOfRangeException(nameof(request), "FrameWidth and FrameHeight must be >= 64 when capturing frames.");

            dynamic assy = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(assy, "KinematicSweep", SeConstants.IgAssemblyDocument, SeConstants.IgSyncAssemblyDocument);
            dynamic driveOcc = ReferenceResolver.FindOccurrence(assy, request.OccurrenceName);
            string driveName = ComInterop.TryGetName(driveOcc, request.OccurrenceName);

            // Resolve tracked occurrences
            var tracked = new List<(object Occ, string Name)>();
            if (request.TrackedOccurrences is { Count: > 0 })
            {
                foreach (string tName in request.TrackedOccurrences)
                {
                    dynamic tOcc = ReferenceResolver.FindOccurrence(assy, tName);
                    tracked.Add(((object)tOcc, ComInterop.TryGetName(tOcc, tName)));
                }
            }
            else
            {
                int totalOccs = (int)assy.Occurrences.Count;
                for (int i = 1; i <= totalOccs; i++)
                {
                    dynamic o = assy.Occurrences.Item(i);
                    tracked.Add(((object)o, ComInterop.TryGetName(o, $"Occurrence_{i}")));
                }
            }

            string? framesDir = null;
            if (!string.IsNullOrWhiteSpace(request.CaptureFramesDirectory))
            {
                framesDir = Path.GetFullPath(request.CaptureFramesDirectory);
                Directory.CreateDirectory(framesDir);
            }

            double stepAmount = request.TotalAmount / request.Steps;
            var steps = new List<KinematicSweepStep>(request.Steps);
            bool anyInterference = false;
            int? firstCollisionStep = null;

            for (int s = 1; s <= request.Steps; s++)
            {
                var stepReq = new DragComponentRequest(
                    driveName,
                    request.Mode,
                    stepAmount,
                    request.DirectionX,
                    request.DirectionY,
                    request.DirectionZ,
                    DetectCollisions: request.DetectInterference || request.StopOnCollision,
                    AllPartsCollision: true,
                    ConsiderMovingParts: true,
                    ConsiderInactiveParts: false,
                    MoveGroundedParts: false,
                    SensitivityMm: 1.0);

                var dragRes = ExecuteDragOnSta(assy, driveOcc, stepReq);

                var transforms = new List<OccurrenceTransformInfo>(tracked.Count);
                foreach (var (tOcc, tName) in tracked)
                    transforms.Add(ReadOccurrenceTransform(tOcc, tName));

                var intStatus = InterferenceStatus.NoInterference;
                int intCount = 0;
                if (request.DetectInterference)
                {
                    var intRes = RunAllPairsInterferenceOnSta(assy);
                    intStatus = intRes.Status;
                    intCount = intRes.InterferenceCount;
                    if (intStatus is InterferenceStatus.IncompleteAnalysis or InterferenceStatus.Unknown)
                        _logger.LogWarning("KinematicSweep step #{Step} interference analysis returned {Status}.", s, intStatus);
                }

                bool collided = dragRes.CollisionFound || intCount > 0 ||
                    intStatus is InterferenceStatus.ConfirmedInterference or InterferenceStatus.ConfirmedAndProbable;
                if (collided)
                {
                    anyInterference = true;
                    firstCollisionStep ??= s;
                }

                string? framePath = null;
                if (framesDir is not null)
                {
                    framePath = Path.Combine(framesDir, $"frame_{s:D3}.png");
                    CaptureViewportFrameOnSta(framePath, request.FrameWidth, request.FrameHeight);
                }

                steps.Add(new KinematicSweepStep(
                    s,
                    Math.Round(stepAmount * s, 4),
                    transforms,
                    intStatus,
                    intCount,
                    dragRes.CollisionFound,
                    framePath));

                if (request.StopOnCollision && collided)
                    break;
            }

            string msg = anyInterference
                ? $"Kinematic sweep ({request.Mode}) completed {steps.Count}/{request.Steps} step(s) on '{driveName}'; interference/collision first detected at step #{firstCollisionStep}."
                : $"Kinematic sweep ({request.Mode}) completed {steps.Count}/{request.Steps} step(s) on '{driveName}' with no interference.";

            return new KinematicSweepResult(
                driveName,
                request.Mode,
                steps.Count,
                request.Steps,
                anyInterference,
                firstCollisionStep,
                steps,
                msg);
        }, ct);

    private DragComponentResult ExecuteDragOnSta(dynamic assy, dynamic occ, DragComponentRequest request)
    {
        string resolvedName = ComInterop.TryGetName(occ, request.OccurrenceName);
        OccurrenceTransformInfo before = ReadOccurrenceTransform(occ, resolvedName);

        double len = Math.Sqrt(request.DirectionX * request.DirectionX + request.DirectionY * request.DirectionY + request.DirectionZ * request.DirectionZ);
        double dx = request.DirectionX / len;
        double dy = request.DirectionY / len;
        double dz = request.DirectionZ / len;

        int analysisOpt = request.DetectCollisions ? SeConstants.SeDragDetectCollisions : SeConstants.SeDragNoAnalysis;
        int collOpt = request.AllPartsCollision ? SeConstants.SeDragCollisionsAllParts : SeConstants.SeDragCollisionsSelectedOnly;
        double comAmount = request.Mode == DragComponentMode.Rotation
            ? SeConstants.DegToRad(request.Amount)
            : SeConstants.MmToM(request.Amount);
        string methodName = request.Mode == DragComponentMode.Rotation
            ? "DragComponentRotation"
            : "DragComponentTranslation";

        object?[] callArgs =
        [
            (object)occ,
            analysisOpt,
            collOpt,
            comAmount,
            request.ConsiderMovingParts,
            request.ConsiderInactiveParts,
            request.MoveGroundedParts,
            dx,
            dy,
            dz,
            SeConstants.MmToM(request.SensitivityMm),
            ComInterop.NullDispatch,
            false,
            ComInterop.EmptyDispatchArray
        ];

        try
        {
            ComInterop.InvokeByRef((object)assy, methodName, [12, 13], _logger, callArgs);
        }
        finally
        {
            try
            {
                dynamic app = _session.GetApplicationOnSta();
                app.DelayCompute = false;
                try { app.StartCommand(SeConstants.SeAssemblyToolsSelect); }
                catch (Exception cmdEx) { _logger.LogDebug(cmdEx, "StartCommand(SeAssemblyToolsSelect) failed after drag."); }
                app.DoIdle();
            }
            catch (Exception ex) { _logger.LogDebug(ex, "Post-drag cleanup failed."); }
        }

        bool collisionFound = callArgs[12] is bool b && b;
        var collidingNames = new List<string>();
        if (callArgs[13] is IEnumerable arr)
        {
            foreach (object? item in arr)
            {
                if (item is not null)
                    collidingNames.Add(ComInterop.TryGetName(item, "CollidingPart"));
            }
        }

        OccurrenceTransformInfo after = ReadOccurrenceTransform(occ, resolvedName);
        var deltaOrigin = new Point3D(
            Math.Round(after.OriginMm.X - before.OriginMm.X, 4),
            Math.Round(after.OriginMm.Y - before.OriginMm.Y, 4),
            Math.Round(after.OriginMm.Z - before.OriginMm.Z, 4));
        var deltaRot = new Point3D(
            Math.Round(NormalizeAngleDeltaDeg(after.RotXDeg - before.RotXDeg), 4),
            Math.Round(NormalizeAngleDeltaDeg(after.RotYDeg - before.RotYDeg), 4),
            Math.Round(NormalizeAngleDeltaDeg(after.RotZDeg - before.RotZDeg), 4));

        string units = request.Mode == DragComponentMode.Rotation ? "deg" : "mm";
        string msg = $"Dragged '{resolvedName}' ({request.Mode} {request.Amount:F2} {units}); Δorigin=({deltaOrigin.X:F2},{deltaOrigin.Y:F2},{deltaOrigin.Z:F2}) mm, Δrot=({deltaRot.X:F2},{deltaRot.Y:F2},{deltaRot.Z:F2}) deg, collision={collisionFound}.";

        return new DragComponentResult(
            resolvedName,
            request.Mode,
            request.Amount,
            before,
            after,
            deltaOrigin,
            deltaRot,
            collisionFound,
            collidingNames,
            msg);
    }

    private InterferenceCheckResult RunAllPairsInterferenceOnSta(dynamic assy)
    {
        int totalOccs = (int)assy.Occurrences.Count;
        if (totalOccs < 2)
            return new InterferenceCheckResult(InterferenceStatus.NoInterference, 0, totalOccs, InterferenceComparisonMode.Set1VsItself, "Fewer than 2 occurrences.");

        var set1Objs = new object[totalOccs];
        for (int i = 1; i <= totalOccs; i++)
            set1Objs[i - 1] = (object)assy.Occurrences.Item(i);

        object?[] callArgs =
        [
            set1Objs.Length,
            ComInterop.ToDispatchArray(set1Objs),
            0,
            SeConstants.SeInterferenceComparisonSet1VsItself,
            Type.Missing,
            Type.Missing,
            false,
            Type.Missing,
            Type.Missing,
            0,
            null,
            null,
            null,
            null
        ];
        ComInterop.InvokeByRef((object)assy, "CheckInterference2", [1, 2, 9, 10, 11, 12, 13], _logger, callArgs);
        int rawStatus = callArgs[2] is not null ? Convert.ToInt32(callArgs[2]) : 0;
        int numInt = callArgs[9] is not null ? Convert.ToInt32(callArgs[9]) : 0;
        var status = rawStatus switch
        {
            SeConstants.SeInterferenceStatusNoInterference => InterferenceStatus.NoInterference,
            SeConstants.SeInterferenceStatusConfirmedInterference => InterferenceStatus.ConfirmedInterference,
            SeConstants.SeInterferenceStatusProbableInterference => InterferenceStatus.ProbableInterference,
            SeConstants.SeInterferenceStatusConfirmedAndProbable => InterferenceStatus.ConfirmedAndProbable,
            SeConstants.SeInterferenceStatusIncompleteAnalysis => InterferenceStatus.IncompleteAnalysis,
            _ => InterferenceStatus.Unknown
        };
        return new InterferenceCheckResult(status, numInt, totalOccs, InterferenceComparisonMode.Set1VsItself, $"{status} ({numInt})");
    }

    private void CaptureViewportFrameOnSta(string outputPath, int width, int height)
    {
        if (File.Exists(outputPath))
            File.Delete(outputPath);

        dynamic app = _session.GetApplicationOnSta();
        WithActiveWindow((object)app, win =>
        {
            dynamic w = win;
            dynamic view = w.View;
            view.Update();
            try { app.DoIdle(); }
            catch (Exception ex) { _logger.LogDebug(ex, "DoIdle threw before SaveAsImage."); }
            view.SaveAsImage(outputPath, width, height, Type.Missing, 1.0, 24, SeConstants.SeImageQualityHigh, false);
            return true;
        });
        if (!File.Exists(outputPath) || new FileInfo(outputPath).Length < 1024)
            throw new InvalidOperationException($"Viewport frame capture failed or produced an empty image at '{outputPath}'.");
    }

    private void ValidateOrDeleteRelation(dynamic rel, string contextLabel)
    {
        try
        {
            ReferenceResolver.ValidateRelationStatus(rel, contextLabel);
        }
        catch
        {
            TryDeleteRelation(rel, contextLabel);
            throw;
        }
    }

    private void TryDeleteRelation(dynamic rel, string contextLabel)
    {
        try { rel.Delete(); }
        catch (Exception delEx) { _logger.LogWarning(delEx, "Could not delete unsolved {Context} relation after failure.", contextLabel); }
    }

    private static double NormalizeAngleDeltaDeg(double delta)
    {
        while (delta > 180.0) delta -= 360.0;
        while (delta <= -180.0) delta += 360.0;
        return delta;
    }

    private static void ValidateDragRequest(DragComponentRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.OccurrenceName))
            throw new ArgumentException("OccurrenceName cannot be empty.", nameof(request));
        if (!Enum.IsDefined(request.Mode))
            throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported DragComponentMode '{request.Mode}'.");
        if (!double.IsFinite(request.Amount) || Math.Abs(request.Amount) < 1e-9)
            throw new ArgumentOutOfRangeException(nameof(request), "Amount must be a finite non-zero number.");
        double dirLen = Math.Sqrt(request.DirectionX * request.DirectionX + request.DirectionY * request.DirectionY + request.DirectionZ * request.DirectionZ);
        if (!double.IsFinite(dirLen) || dirLen < 1e-9)
            throw new ArgumentOutOfRangeException(nameof(request), "Direction vector must be finite and non-zero.");
        if (!double.IsFinite(request.SensitivityMm) || request.SensitivityMm <= 0)
            throw new ArgumentOutOfRangeException(nameof(request), "SensitivityMm must be a finite positive number.");
    }

    private static int UnlockAxialRotation(dynamic occ, ILogger logger)
    {
        int unlocked = 0;
        try
        {
            dynamic rels = occ.Relations3d;
            int count = (int)rels.Count;
            for (int i = 1; i <= count; i++)
            {
                dynamic r = rels.Item(i);
                int t = 0;
                try { t = Convert.ToInt32(r.Type); } catch { continue; }
                if (t == SeConstants.IgAxialRelation3d)
                {
                    if ((bool)r.FixedRotate)
                    {
                        r.FixedRotate = false;
                        unlocked++;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Could not unlock AxialRelation3d.FixedRotate on occurrence.");
        }
        return unlocked;
    }

    private static (object Face, int FaceIndex) ResolveOccurrenceFace(object occObj, string occName, int requestedFaceIndex, bool preferCylindrical)
    {
        dynamic occ = occObj;
        dynamic? partDoc = occ.OccurrenceDocument;
        if (partDoc is null)
            throw new InvalidOperationException($"Occurrence '{occName}' has no loaded document (it may be suppressed or unloaded).");
        ReferenceResolver.RequireDocumentType(partDoc, "ResolveOccurrenceFace",
            SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument,
            SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
        dynamic model = ReferenceResolver.GetPrimaryModel(partDoc, requireBody: true);
        dynamic faces = model.Body.Faces(SeConstants.IgQueryAll);
        int faceCount = (int)faces.Count;

        if (requestedFaceIndex > 0)
        {
            if (requestedFaceIndex > faceCount)
                throw new ArgumentOutOfRangeException(nameof(requestedFaceIndex),
                    $"Face index {requestedFaceIndex} is out of range (1..{faceCount}) on occurrence '{occName}'.");
            return (faces.Item(requestedFaceIndex), requestedFaceIndex);
        }

        for (int i = 1; i <= faceCount; i++)
        {
            dynamic f = faces.Item(i);
            int gType = Convert.ToInt32(f.Geometry.Type);
            if (preferCylindrical && (gType == SeConstants.GntCylinder || gType == SeConstants.GntCone))
                return (f, i);
            if (!preferCylindrical && gType == SeConstants.IgPlanarFace)
                return (f, i);
        }

        throw new InvalidOperationException(
            $"No {(preferCylindrical ? "cylindrical/conical" : "planar")} B-rep face was found on occurrence '{occName}'.");
    }

    private static object ResolveOccurrenceEdge(object occObj, string occName, int edgeIndex)
    {
        dynamic occ = occObj;
        dynamic partDoc = occ.OccurrenceDocument;
        dynamic model = ReferenceResolver.GetPrimaryModel(partDoc, requireBody: true);
        dynamic edges = model.Body.Edges(SeConstants.IgQueryAll);
        int edgeCount = (int)edges.Count;
        if (edgeIndex < 1 || edgeIndex > edgeCount)
            throw new ArgumentOutOfRangeException(nameof(edgeIndex), $"Edge index {edgeIndex} is out of range (1..{edgeCount}) on occurrence '{occName}'.");
        return edges.Item(edgeIndex);
    }

    private static int MapKeyPoint(PointMateKeyPoint kp) => kp switch
    {
        PointMateKeyPoint.StartPoint => SeConstants.IgRelation3dStartPoint,
        PointMateKeyPoint.MidPoint => SeConstants.IgRelation3dMidPoint,
        PointMateKeyPoint.EndPoint => SeConstants.IgRelation3dEndPoint,
        PointMateKeyPoint.CenterPoint => SeConstants.IgRelation3dCenterPoint,
        _ => throw new ArgumentOutOfRangeException(nameof(kp))
    };

    private static string DescribeRelationType(int typeCode) => typeCode switch
    {
        SeConstants.IgPlanarRelation3d => "Planar",
        SeConstants.IgAxialRelation3d => "Axial",
        SeConstants.IgAngularRelation3d => "Angular",
        SeConstants.IgTangentRelation3d => "Tangent",
        SeConstants.IgPointRelation3d => "Point",
        SeConstants.IgCenterPlaneRelation3d => "CenterPlane",
        SeConstants.IgCoordinateSystemRelation3d => "CoordinateSystem",
        SeConstants.IgGearRelation3d => "Gear",
        SeConstants.IgRigidSetRelation3d => "RigidSet",
        SeConstants.IgGroundRelation3d => "Ground",
        SeConstants.IgCamFollowerRelation3d => "CamFollower",
        SeConstants.IgPathRelation3d => "Path",
        _ => $"Relation({typeCode})"
    };

    private static string? TryGetRelationOccurrenceName(dynamic rel, string propName)
    {
        try
        {
            object? occObj = rel.GetType().InvokeMember(propName, System.Reflection.BindingFlags.GetProperty, null, rel, null);
            if (occObj is null) return null;
            string n = ComInterop.TryGetName(occObj, "");
            return string.IsNullOrWhiteSpace(n) ? null : n;
        }
        catch
        {
            return null;
        }
    }
}
