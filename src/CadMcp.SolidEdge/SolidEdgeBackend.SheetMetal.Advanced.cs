using System.Runtime.InteropServices;
using CadMcp.Core.Models;
using CadMcp.SolidEdge.Interop;
using CadMcp.SolidEdge.Resolution;
using CadMcp.SolidEdge.Sketching;
using CadMcp.SolidEdge.Topology;
using Microsoft.Extensions.Logging;

namespace CadMcp.SolidEdge;

public sealed partial class SolidEdgeBackend
{
    // === Tier 7 (#5): Advanced Sheet Metal Completeness ===

    public Task<OperationResult> AddLoftedFlangeAsync(LoftedFlangeRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Sections is null || request.Sections.Count != 2)
            throw new ArgumentException("Lofted flange requires exactly 2 open cross-section profiles.", nameof(request));
        if (!double.IsFinite(request.BendRadiusMm) || request.BendRadiusMm <= 0)
            throw new ArgumentOutOfRangeException(nameof(request), "BendRadiusMm must be a finite positive number.");
        if (!double.IsFinite(request.NeutralFactor) || request.NeutralFactor <= 0 || request.NeutralFactor > 1.0)
            throw new ArgumentOutOfRangeException(nameof(request), "NeutralFactor must be a finite number in (0, 1].");

        for (int i = 0; i < request.Sections.Count; i++)
            ValidateLoftedFlangeSection(request.Sections[i], i);

        if (Math.Abs(request.Sections[1].PlaneOffsetMm - request.Sections[0].PlaneOffsetMm) < 1e-3)
            throw new ArgumentException("Lofted flange sections must lie on distinct parallel planes (PlaneOffsetMm values must differ).", nameof(request));

        return _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "AddLoftedFlange", SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            ReferenceResolver.EnsureOrderedMode(doc);

            bool isBase = (int)doc.Models.Count == 0 || IsPendingNewBody(doc);
            dynamic basePlane = ReferenceResolver.ResolveRefPlane(doc, request.BasePlane, 0);

            var profiles = new object[2];
            var originGeoms = new object[2];
            double volBeforeM3 = 0.0;
            dynamic? existingModel = null;
            if (!isBase)
            {
                existingModel = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);
                volBeforeM3 = Convert.ToDouble(existingModel.Body.Volume);
            }

            try
            {
                for (int i = 0; i < 2; i++)
                {
                    var sec = request.Sections[i];
                    dynamic secPlane = Math.Abs(sec.PlaneOffsetMm) < 1e-6
                        ? basePlane
                        : ComInterop.Invoke(
                            (object)doc.RefPlanes, "AddParallelByDistance", _logger,
                            (object)basePlane,
                            SeConstants.MmToM(Math.Abs(sec.PlaneOffsetMm)),
                            sec.PlaneOffsetMm >= 0 ? SeConstants.IgRight : SeConstants.IgLeft,
                            Type.Missing, Type.Missing, false)!;

                    dynamic profileSet = doc.ProfileSets.Add();
                    dynamic profile = profileSet.Profiles.Add(secPlane);
                    profiles[i] = (object)profile;
                    object firstGeom = BuildOpenLoftedFlangeSection((object)profile, sec);
                    int endStatus = (int)profile.End(SeConstants.IgProfileOpen);
                    if (endStatus != 0)
                        _logger.LogWarning("LoftedFlange section #{Index} open profile.End returned non-zero status {Status}.", i + 1, endStatus);
                    originGeoms[i] = firstGeom;
                }

                int thickSide = request.FlipThicknessSide ? SeConstants.IgLeft : SeConstants.IgRight;
                object[] secTypes = [SeConstants.IgProfileBasedCrossSection, SeConstants.IgProfileBasedCrossSection];
                object[] origRefs = [SeConstants.IgStart, SeConstants.IgStart];
                double radiusM = SeConstants.MmToM(request.BendRadiusMm);

                dynamic feat;
                dynamic targetModel;
                if (isBase)
                {
                    targetModel = ComInterop.Invoke(
                        (object)doc.Models, "AddLoftedFlange", _logger,
                        2, profiles, secTypes, originGeoms, origRefs,
                        thickSide, radiusM, request.NeutralFactor, SeConstants.IgNFType)!;
                    ReferenceResolver.ValidateBaseModel(targetModel, "LoftedFlange");
                    int lfCount = (int)targetModel.LoftedFlanges.Count;
                    if (lfCount == 0)
                        throw new InvalidOperationException("Models.AddLoftedFlange returned a model without a LoftedFlange feature.");
                    feat = targetModel.LoftedFlanges.Item(lfCount);
                    try
                    {
                        ReferenceResolver.ValidateFeatureStatus(feat, "LoftedFlange");
                    }
                    catch
                    {
                        try { feat.Delete(); } catch (Exception delEx) { _logger.LogWarning(delEx, "Could not delete failed base LoftedFlange feature."); }
                        throw;
                    }
                    ClearPendingNewBody(doc);
                }
                else
                {
                    targetModel = existingModel!;
                    int beforeCount = (int)targetModel.LoftedFlanges.Count;
                    object? globalRelW = null;
                    object? globalRelL = null;
                    doc.GetGlobalParameter(SeConstants.SeSheetMetalGlobalReliefWidth, ref globalRelW);
                    doc.GetGlobalParameter(SeConstants.SeSheetMetalGlobalReliefLength, ref globalRelL);
                    double relW = globalRelW is not null && Convert.ToDouble(globalRelW) > 0 ? Convert.ToDouble(globalRelW) : SeConstants.MmToM(2.0);
                    double relL = globalRelL is not null && Convert.ToDouble(globalRelL) > 0 ? Convert.ToDouble(globalRelL) : SeConstants.MmToM(2.0);

                    feat = ComInterop.Invoke(
                        (object)targetModel.LoftedFlanges, "Add", _logger,
                        2, profiles, secTypes, originGeoms, origRefs,
                        thickSide, radiusM, request.NeutralFactor, SeConstants.IgNFType,
                        SeConstants.IgRectangularBendRelief, relW, relL, SeConstants.IgBendOnlyCornerRelief)!;
                    if (feat is null)
                        throw new InvalidOperationException("Solid Edge failed to create the secondary LoftedFlange feature.");

                    try
                    {
                        ReferenceResolver.ValidateFeatureStatus(feat, "LoftedFlange");
                    }
                    catch
                    {
                        try { feat.Delete(); } catch (Exception delEx) { _logger.LogWarning(delEx, "Could not delete failed LoftedFlange feature."); }
                        throw;
                    }

                    int afterCount = (int)targetModel.LoftedFlanges.Count;
                    if (afterCount <= beforeCount)
                        throw new InvalidOperationException($"LoftedFlanges.Add did not add a feature (count remained {afterCount}).");
                }

                double volAfterM3 = Convert.ToDouble(targetModel.Body.Volume);
                if (volAfterM3 <= 1e-12)
                {
                    try { feat.Delete(); } catch (Exception delEx) { _logger.LogWarning(delEx, "Could not delete zero-volume LoftedFlange feature."); }
                    throw new InvalidOperationException("LoftedFlange did not produce a valid solid body (volume is 0 mm³).");
                }
                if (!isBase && volAfterM3 <= volBeforeM3 + 1e-12)
                {
                    try { feat.Delete(); } catch (Exception delEx) { _logger.LogWarning(delEx, "Could not delete no-op secondary LoftedFlange feature."); }
                    throw new InvalidOperationException($"Secondary LoftedFlange did not add solid material (volume remained {volAfterM3 * 1e9:F2} mm³).");
                }

                int? bendCount = null;
                try { bendCount = (int)doc.BendTable.BendCount; }
                catch (Exception ex) { _logger.LogWarning(ex, "Could not read BendTable.BendCount after LoftedFlange."); }

                ReferenceResolver.FitActiveView(doc);
                string bendLabel = bendCount.HasValue ? $"{bendCount.Value} bend(s)" : "bend count unavailable";
                return new OperationResult(
                    true,
                    $"Created {(isBase ? "base" : "secondary")} lofted flange ({request.Sections[0].Shape} -> {request.Sections[1].Shape}, vol {volAfterM3 * 1e9:F1} mm³, {bendLabel}).",
                    ComInterop.TryGetName(feat, "LoftedFlange"),
                    new { VolumeCubicMm = Math.Round(volAfterM3 * 1e9, 2), BendCount = bendCount, LoftedFlangeCount = (int)targetModel.LoftedFlanges.Count, IsBase = isBase });
            }
            finally
            {
                foreach (object? pObj in profiles)
                {
                    if (pObj is not null)
                        SketchProfileBuilder.HideProfileSet(pObj, _logger);
                }
            }
        }, ct);
    }

    public Task<OperationResult> AddMultiEdgeFlangeAsync(MultiEdgeFlangeRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.EdgeIndices is null || request.EdgeIndices.Count == 0)
            throw new ArgumentException("Multi-edge flange requires at least one 1-based edge index.", nameof(request));
        ValidatePositiveUniqueIndices(request.EdgeIndices, nameof(request.EdgeIndices));
        if (!double.IsFinite(request.LengthMm) || request.LengthMm <= 0)
            throw new ArgumentOutOfRangeException(nameof(request), "LengthMm must be a finite positive number.");
        if (!double.IsFinite(request.BendAngleDeg) || request.BendAngleDeg <= 0 || request.BendAngleDeg >= 180.0)
            throw new ArgumentOutOfRangeException(nameof(request), "BendAngleDeg must be in (0, 180) degrees.");
        if (request.InsideRadiusMm.HasValue && (!double.IsFinite(request.InsideRadiusMm.Value) || request.InsideRadiusMm.Value <= 0))
            throw new ArgumentOutOfRangeException(nameof(request), "InsideRadiusMm must be a finite positive number when specified.");
        if (!Enum.IsDefined(request.WidthType))
            throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported MultiEdgeFlangeWidthType: {request.WidthType}.");
        if (request.BendReliefType.HasValue && !Enum.IsDefined(request.BendReliefType.Value))
            throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported SheetMetalBendReliefType: {request.BendReliefType.Value}.");
        if (request.BendReliefWidthMm.HasValue && (!double.IsFinite(request.BendReliefWidthMm.Value) || request.BendReliefWidthMm.Value <= 0))
            throw new ArgumentOutOfRangeException(nameof(request), "BendReliefWidthMm must be a finite positive number when specified.");
        if (request.BendReliefDepthMm.HasValue && (!double.IsFinite(request.BendReliefDepthMm.Value) || request.BendReliefDepthMm.Value <= 0))
            throw new ArgumentOutOfRangeException(nameof(request), "BendReliefDepthMm must be a finite positive number when specified.");

        switch (request.WidthType)
        {
            case MultiEdgeFlangeWidthType.CenterOfEdge:
            case MultiEdgeFlangeWidthType.StartOnEndEdge:
            case MultiEdgeFlangeWidthType.EndOnEndEdge:
                if (!request.WidthOrOffset1Mm.HasValue || !double.IsFinite(request.WidthOrOffset1Mm.Value) || request.WidthOrOffset1Mm.Value <= 0)
                    throw new ArgumentOutOfRangeException(nameof(request), $"WidthType '{request.WidthType}' requires a finite positive WidthOrOffset1Mm.");
                break;
            case MultiEdgeFlangeWidthType.FromBothEndsOfEdge:
                if (!request.WidthOrOffset1Mm.HasValue || !double.IsFinite(request.WidthOrOffset1Mm.Value) || request.WidthOrOffset1Mm.Value < 0 ||
                    !request.WidthOrOffset2Mm.HasValue || !double.IsFinite(request.WidthOrOffset2Mm.Value) || request.WidthOrOffset2Mm.Value < 0)
                    throw new ArgumentOutOfRangeException(nameof(request), "WidthType 'FromBothEndsOfEdge' requires finite non-negative WidthOrOffset1Mm and WidthOrOffset2Mm.");
                break;
            case MultiEdgeFlangeWidthType.FullEdge:
                if (request.WidthOrOffset1Mm.HasValue && (!double.IsFinite(request.WidthOrOffset1Mm.Value) || request.WidthOrOffset1Mm.Value < 0))
                    throw new ArgumentOutOfRangeException(nameof(request), "WidthOrOffset1Mm must be finite and non-negative when specified.");
                if (request.WidthOrOffset2Mm.HasValue && (!double.IsFinite(request.WidthOrOffset2Mm.Value) || request.WidthOrOffset2Mm.Value < 0))
                    throw new ArgumentOutOfRangeException(nameof(request), "WidthOrOffset2Mm must be finite and non-negative when specified.");
                break;
        }

        return _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "AddMultiEdgeFlange", SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            EnsureNoPendingNewBody(doc, nameof(AddMultiEdgeFlangeAsync));
            ReferenceResolver.EnsureOrderedMode(doc);
            dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);
            double volBeforeM3 = Convert.ToDouble(model.Body.Volume);
            int beforeCount = (int)model.MultiEdgeFlanges.Count;

            dynamic allEdges = model.Body.Edges(SeConstants.IgQueryAll);
            int edgeCount = (int)allEdges.Count;
            var edgeObjs = new object[request.EdgeIndices.Count];
            for (int i = 0; i < request.EdgeIndices.Count; i++)
            {
                int idx = request.EdgeIndices[i];
                if (idx > edgeCount)
                    throw new ArgumentOutOfRangeException(nameof(request), $"Edge index {idx} is out of range (1..{edgeCount}).");
                edgeObjs[i] = (object)allEdges.Item(idx);
            }

            int flangeSide = request.FlipSide ? SeConstants.IgLeft : SeConstants.IgRight;
            double lenM = SeConstants.MmToM(request.LengthMm);

            // Build positional optional arg array up through slot [19] (bApplyMiter)
            var args = new object?[20];
            args[0] = edgeObjs.Length;
            args[1] = ComInterop.ToDispatchArray(edgeObjs);
            args[2] = flangeSide;
            args[3] = lenM;
            for (int s = 4; s < args.Length; s++) args[s] = Type.Missing;

            if (request.InsideRadiusMm.HasValue)
                args[5] = SeConstants.MmToM(request.InsideRadiusMm.Value);
            if (request.BendReliefType.HasValue)
            {
                args[7] = request.BendReliefType.Value switch
                {
                    SheetMetalBendReliefType.Square => SeConstants.SeFlangeBendReliefSquare,
                    SheetMetalBendReliefType.Round => SeConstants.SeFlangeBendReliefRound,
                    SheetMetalBendReliefType.None => SeConstants.SeFlangeBendReliefNone,
                    _ => throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported BendReliefType: {request.BendReliefType.Value}.")
                };
            }
            if (request.BendReliefWidthMm.HasValue)
                args[8] = SeConstants.MmToM(request.BendReliefWidthMm.Value);
            if (request.BendReliefDepthMm.HasValue)
                args[9] = SeConstants.MmToM(request.BendReliefDepthMm.Value);
            if (Math.Abs(request.BendAngleDeg - 90.0) > 1e-4)
                args[15] = SeConstants.DegToRad(request.BendAngleDeg);
            if (request.WidthType != MultiEdgeFlangeWidthType.FullEdge)
            {
                args[16] = request.WidthType switch
                {
                    MultiEdgeFlangeWidthType.CenterOfEdge => SeConstants.IgFlangeCenterOfEdge,
                    MultiEdgeFlangeWidthType.StartOnEndEdge => SeConstants.IgFlangeStartOnEndEdge,
                    MultiEdgeFlangeWidthType.EndOnEndEdge => SeConstants.IgFlangeEndOnEndEdge,
                    MultiEdgeFlangeWidthType.FromBothEndsOfEdge => SeConstants.IgFlangeFromBothEndsOfEdge,
                    _ => SeConstants.IgFlangeFullEdge
                };
                if (request.WidthOrOffset1Mm.HasValue)
                    args[17] = SeConstants.MmToM(request.WidthOrOffset1Mm.Value);
                if (request.WidthType == MultiEdgeFlangeWidthType.FromBothEndsOfEdge && request.WidthOrOffset2Mm.HasValue)
                    args[18] = SeConstants.MmToM(request.WidthOrOffset2Mm.Value);
            }
            if (!request.ApplyMiter)
                args[19] = false;

            // Trim trailing Type.Missing entries only when all higher optional slots are unset
            int effectiveLen = args.Length;
            while (effectiveLen > 4 && ReferenceEquals(args[effectiveLen - 1], Type.Missing))
                effectiveLen--;
            object?[] callArgs = effectiveLen == args.Length ? args : args[..effectiveLen];

            dynamic? feat = ComInterop.InvokeByRef((object)model.MultiEdgeFlanges, "Add", [1], _logger, callArgs);
            if (feat is null)
                throw new InvalidOperationException("Solid Edge could not create the multi-edge flange on the specified edges.");

            try
            {
                ReferenceResolver.ValidateFeatureStatus(feat, "MultiEdgeFlange");
            }
            catch
            {
                try { feat.Delete(); } catch (Exception delEx) { _logger.LogWarning(delEx, "Could not delete failed MultiEdgeFlange."); }
                throw;
            }

            int afterCount = (int)model.MultiEdgeFlanges.Count;
            if (afterCount <= beforeCount)
                throw new InvalidOperationException($"MultiEdgeFlanges.Add did not add a feature (count remained {afterCount}).");

            double volAfterM3 = Convert.ToDouble(model.Body.Volume);
            if (volAfterM3 <= volBeforeM3 + 1e-12)
            {
                try { feat.Delete(); } catch (Exception delEx) { _logger.LogWarning(delEx, "Could not delete no-op MultiEdgeFlange."); }
                throw new InvalidOperationException($"Multi-edge flange did not add solid material (volume remained {volAfterM3 * 1e9:F2} mm³).");
            }

            int? bendCount = null;
            try { bendCount = (int)doc.BendTable.BendCount; }
            catch (Exception ex) { _logger.LogWarning(ex, "Could not read BendTable.BendCount after MultiEdgeFlange."); }

            ReferenceResolver.FitActiveView(doc);
            string bendLabel = bendCount.HasValue ? $"{bendCount.Value} total bend(s)" : "bend count unavailable";
            return new OperationResult(
                true,
                $"Added multi-edge flange on {edgeObjs.Length} edge(s) (L={request.LengthMm:F2} mm, {request.BendAngleDeg:F1}°, width={request.WidthType}, {bendLabel}).",
                ComInterop.TryGetName(feat, $"MultiEdgeFlange_{afterCount}"),
                new { EdgeCount = edgeObjs.Length, MultiEdgeFlangeCount = afterCount, BendCount = bendCount, VolumeCubicMm = Math.Round(volAfterM3 * 1e9, 2) });
        }, ct);
    }

    public Task<OperationResult> AddSheetMetalDrawnCutoutAsync(SheetMetalDrawnCutoutRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!double.IsFinite(request.DepthMm) || request.DepthMm <= 0)
            throw new ArgumentOutOfRangeException(nameof(request), "DepthMm must be a finite positive number.");
        if (request.DieRadiusMm.HasValue && (!double.IsFinite(request.DieRadiusMm.Value) || request.DieRadiusMm.Value <= 0))
            throw new ArgumentOutOfRangeException(nameof(request), "DieRadiusMm must be a finite positive number when specified.");
        if (!double.IsFinite(request.TaperAngleDeg) || request.TaperAngleDeg < 0 || request.TaperAngleDeg >= 89.0)
            throw new ArgumentOutOfRangeException(nameof(request), "TaperAngleDeg must be in [0, 89) degrees.");
        if (request.ProfileCornerRadiusMm.HasValue && (!double.IsFinite(request.ProfileCornerRadiusMm.Value) || request.ProfileCornerRadiusMm.Value <= 0))
            throw new ArgumentOutOfRangeException(nameof(request), "ProfileCornerRadiusMm must be a finite positive number when specified.");
        if (!double.IsFinite(request.PlaneOffsetMm))
            throw new ArgumentOutOfRangeException(nameof(request), "PlaneOffsetMm must be finite.");
        ValidateClosedProfileShape(request.ShapeType, request.CenterXMm, request.CenterYMm, request.DiameterMm, request.WidthMm, request.ProfileDepthMm, request.PolygonPointsMm);

        return _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "AddSheetMetalDrawnCutout", SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            EnsureNoPendingNewBody(doc, nameof(AddSheetMetalDrawnCutoutAsync));
            ReferenceResolver.EnsureOrderedMode(doc);
            dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);
            double volBeforeM3 = Convert.ToDouble(model.Body.Volume);
            dynamic refPlane = ReferenceResolver.ResolveRefPlane(doc, request.Plane, request.PlaneOffsetMm);

            var built = BuildClosedSheetMetalProfile(doc, refPlane, request.ShapeType, request.CenterXMm, request.CenterYMm,
                request.DiameterMm, request.WidthMm, request.ProfileDepthMm, request.PolygonPointsMm, "DrawnCutout");

            try
            {
                int depthSide = request.FlipDepthSide ? SeConstants.SeDrawnCutoutDepthRight : SeConstants.SeDrawnCutoutDepthLeft;
                int materialSide = request.MaterialOutside ? SeConstants.SeDrawnCutoutMaterialOutside : SeConstants.SeDrawnCutoutMaterialInside;
                double dieArg = request.DieRadiusMm.HasValue ? SeConstants.MmToM(request.DieRadiusMm.Value) : SeConstants.MmToM(1.5);
                double taperArg = SeConstants.DegToRad(request.TaperAngleDeg);
                double cornerArg = request.ProfileCornerRadiusMm.HasValue ? SeConstants.MmToM(request.ProfileCornerRadiusMm.Value) : 0.0;
                int roundEdgesConst = request.RoundEdges ? SeConstants.SeDrawnCutoutRoundEdges : SeConstants.SeDrawnCutoutNoRoundEdges;
                int roundCornersConst = request.RoundCorners ? SeConstants.SeDrawnCutoutRoundCorners : SeConstants.SeDrawnCutoutNoRoundCorners;

                int beforeCount = (int)model.DrawnCutouts.Count;
                dynamic? feat = ComInterop.Invoke(
                    (object)model.DrawnCutouts, "Add", _logger,
                    (object)built.Profile,
                    SeConstants.MmToM(request.DepthMm),
                    SeConstants.SeDrawnCutoutProfileLeft,
                    depthSide,
                    materialSide,
                    dieArg,
                    taperArg,
                    cornerArg,
                    roundEdgesConst,
                    roundCornersConst);
                if (feat is null)
                    throw new InvalidOperationException("Solid Edge failed to create the sheet metal drawn cutout.");

                try
                {
                    ReferenceResolver.ValidateFeatureStatus(feat, "DrawnCutout");
                }
                catch
                {
                    try { feat.Delete(); } catch (Exception delEx) { _logger.LogWarning(delEx, "Could not delete failed DrawnCutout."); }
                    throw;
                }

                int afterCount = (int)model.DrawnCutouts.Count;
                if (afterCount <= beforeCount)
                    throw new InvalidOperationException($"DrawnCutouts.Add did not add a feature (count remained {afterCount}).");

                double volAfterM3 = Convert.ToDouble(model.Body.Volume);
                if (Math.Abs(volAfterM3 - volBeforeM3) <= 1e-12)
                {
                    try { feat.Delete(); } catch (Exception delEx) { _logger.LogWarning(delEx, "Could not delete no-op DrawnCutout."); }
                    throw new InvalidOperationException($"Drawn cutout did not modify solid geometry (volume remained {volAfterM3 * 1e9:F2} mm³).");
                }

                ReferenceResolver.FitActiveView(doc);
                return new OperationResult(
                    true,
                    $"Added sheet metal {request.ShapeType} drawn cutout (depth {request.DepthMm:F2} mm, ΔV={(volAfterM3 - volBeforeM3) * 1e9:F2} mm³).",
                    ComInterop.TryGetName(feat, $"DrawnCutout_{afterCount}"),
                    new { DrawnCutoutCount = afterCount, VolumeCubicMm = Math.Round(volAfterM3 * 1e9, 2), VolumeDeltaCubicMm = Math.Round((volAfterM3 - volBeforeM3) * 1e9, 3) });
            }
            finally
            {
                built.Hide();
            }
        }, ct);
    }

    public Task<OperationResult> AddBreakCornerAsync(BreakCornerRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!Enum.IsDefined(request.CornerType))
            throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported BreakCornerType: {request.CornerType}.");
        if (!double.IsFinite(request.SetbackOrRadiusMm) || request.SetbackOrRadiusMm <= 0)
            throw new ArgumentOutOfRangeException(nameof(request), "SetbackOrRadiusMm must be a finite positive number.");
        if (!double.IsFinite(request.MaxAutoEdgeLengthMm) || request.MaxAutoEdgeLengthMm <= 0)
            throw new ArgumentOutOfRangeException(nameof(request), "MaxAutoEdgeLengthMm must be a finite positive number.");
        if (request.EdgeIndices is not null)
        {
            if (request.EdgeIndices.Count == 0)
                throw new ArgumentException("EdgeIndices cannot be empty when explicitly specified; pass null to auto-select thickness corner edges.", nameof(request));
            ValidatePositiveUniqueIndices(request.EdgeIndices, nameof(request.EdgeIndices));
        }

        return _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "AddBreakCorner", SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            EnsureNoPendingNewBody(doc, nameof(AddBreakCornerAsync));
            ReferenceResolver.EnsureOrderedMode(doc);
            dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);
            double volBeforeM3 = Convert.ToDouble(model.Body.Volume);
            int beforeCount = (int)model.BreakCorners.Count;

            dynamic allEdges = model.Body.Edges(SeConstants.IgQueryAll);
            int edgeCount = (int)allEdges.Count;
            var edgeObjs = new List<object>();

            if (request.EdgeIndices is { Count: > 0 })
            {
                foreach (int idx in request.EdgeIndices)
                {
                    if (idx > edgeCount)
                        throw new ArgumentOutOfRangeException(nameof(request), $"Edge index {idx} is out of range (1..{edgeCount}).");
                    edgeObjs.Add((object)allEdges.Item(idx));
                }
            }
            else
            {
                double maxLenM = SeConstants.MmToM(request.MaxAutoEdgeLengthMm);
                for (int i = 1; i <= edgeCount; i++)
                {
                    dynamic e = allEdges.Item(i);
                    try
                    {
                        if (!string.Equals(TopologyQueryService.DescribeTopologyGeometry(e), "Line", StringComparison.OrdinalIgnoreCase))
                            continue;
                        Array sPt = new double[3], ePt = new double[3];
                        e.StartVertex.GetPointData(ref sPt);
                        e.EndVertex.GetPointData(ref ePt);
                        double dx = (double)ePt.GetValue(0)! - (double)sPt.GetValue(0)!;
                        double dy = (double)ePt.GetValue(1)! - (double)sPt.GetValue(1)!;
                        double dz = (double)ePt.GetValue(2)! - (double)sPt.GetValue(2)!;
                        double lenM = Math.Sqrt(dx * dx + dy * dy + dz * dz);
                        if (lenM > 1e-5 && lenM <= maxLenM)
                            edgeObjs.Add((object)e);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogDebug(ex, "Skipping edge #{Index} during BreakCorner auto-selection (could not read endpoints).", i);
                    }
                }
                if (edgeObjs.Count == 0)
                    throw new InvalidOperationException($"No sheet-metal corner edges found with length <= {request.MaxAutoEdgeLengthMm:F2} mm. Specify explicit edgeIndices.");
            }

            int typeConst = request.CornerType == BreakCornerType.Round
                ? SeConstants.IgConstRadiusRound
                : SeConstants.IgChamfer45degSetback;

            dynamic? feat = ComInterop.Invoke(
                (object)model.BreakCorners, "Add", _logger,
                typeConst,
                edgeObjs.Count,
                ComInterop.ToDispatchArray(edgeObjs.ToArray()),
                SeConstants.MmToM(request.SetbackOrRadiusMm));
            if (feat is null)
                throw new InvalidOperationException($"Solid Edge failed to create {request.CornerType} break corner feature.");

            try
            {
                ReferenceResolver.ValidateFeatureStatus(feat, "BreakCorner");
            }
            catch
            {
                try { feat.Delete(); } catch (Exception delEx) { _logger.LogWarning(delEx, "Could not delete failed BreakCorner."); }
                throw;
            }

            int afterCount = (int)model.BreakCorners.Count;
            if (afterCount <= beforeCount)
                throw new InvalidOperationException($"BreakCorners.Add did not add a feature (count remained {afterCount}).");

            double volAfterM3 = Convert.ToDouble(model.Body.Volume);
            if (volAfterM3 >= volBeforeM3 - 1e-12)
            {
                try { feat.Delete(); } catch (Exception delEx) { _logger.LogWarning(delEx, "Could not delete no-op BreakCorner."); }
                throw new InvalidOperationException($"BreakCorner ({request.CornerType}) did not remove corner material (volume remained {volAfterM3 * 1e9:F2} mm³).");
            }

            ReferenceResolver.FitActiveView(doc);
            return new OperationResult(
                true,
                $"Added {request.CornerType} break corner ({request.SetbackOrRadiusMm:F2} mm) on {edgeObjs.Count} edge(s).",
                ComInterop.TryGetName(feat, $"BreakCorner_{afterCount}"),
                new { EdgeCount = edgeObjs.Count, BreakCornerCount = afterCount, VolumeRemovedCubicMm = Math.Round((volBeforeM3 - volAfterM3) * 1e9, 3) });
        }, ct);
    }

    public Task<OperationResult> AddSheetMetalBendAsync(SheetMetalBendRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.LineStartMm is null || request.LineEndMm is null)
            throw new ArgumentException("Bend line start and end points are required.", nameof(request));
        if (!double.IsFinite(request.LineStartMm.X) || !double.IsFinite(request.LineStartMm.Y) ||
            !double.IsFinite(request.LineEndMm.X) || !double.IsFinite(request.LineEndMm.Y))
            throw new ArgumentOutOfRangeException(nameof(request), "Bend line coordinates must be finite.");
        if (double.Hypot(request.LineEndMm.X - request.LineStartMm.X, request.LineEndMm.Y - request.LineStartMm.Y) < 1e-4)
            throw new ArgumentException("Bend line start and end points must be distinct.", nameof(request));
        if (!double.IsFinite(request.BendAngleDeg) || request.BendAngleDeg <= 0 || request.BendAngleDeg >= 180.0)
            throw new ArgumentOutOfRangeException(nameof(request), "BendAngleDeg must be in (0, 180) degrees.");
        if (!double.IsFinite(request.PlaneOffsetMm))
            throw new ArgumentOutOfRangeException(nameof(request), "PlaneOffsetMm must be finite.");
        if (request.BendRadiusMm.HasValue && (!double.IsFinite(request.BendRadiusMm.Value) || request.BendRadiusMm.Value <= 0))
            throw new ArgumentOutOfRangeException(nameof(request), "BendRadiusMm must be a finite positive number when specified.");
        if (!Enum.IsDefined(request.BendLocation))
            throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported SheetMetalBendLocation: {request.BendLocation}.");

        return _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "AddSheetMetalBend", SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            EnsureNoPendingNewBody(doc, nameof(AddSheetMetalBendAsync));
            ReferenceResolver.EnsureOrderedMode(doc);
            dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);
            double volBeforeM3 = Convert.ToDouble(model.Body.Volume);
            dynamic refPlane = ReferenceResolver.ResolveRefPlane(doc, request.Plane, request.PlaneOffsetMm);

            int beforeCount = (int)model.Bends.Count;
            int bendsBefore = 0;
            try { bendsBefore = (int)doc.BendTable.BendCount; }
            catch (Exception ex) { _logger.LogDebug(ex, "Could not read BendTable.BendCount before AddSheetMetalBend."); }

            dynamic profileSet = doc.ProfileSets.Add();
            dynamic profile = profileSet.Profiles.Add(refPlane);
            try
            {
                profile.Lines2d.AddBy2Points(
                    SeConstants.MmToM(request.LineStartMm.X), SeConstants.MmToM(request.LineStartMm.Y),
                    SeConstants.MmToM(request.LineEndMm.X), SeConstants.MmToM(request.LineEndMm.Y));
                int endStatus = (int)profile.End(SeConstants.IgProfileOpen);
                if (endStatus != 0)
                    _logger.LogDebug("SheetMetalBend open profile.End returned status {Status}.", endStatus);

                int pzlConst = request.BendLocation switch
                {
                    SheetMetalBendLocation.Inside => SeConstants.SeBendPZLInside,
                    SheetMetalBendLocation.Outside => SeConstants.SeBendPZLOutside,
                    SheetMetalBendLocation.Left => SeConstants.SeBendPZLLeft,
                    SheetMetalBendLocation.Right => SeConstants.SeBendPZLRight,
                    SheetMetalBendLocation.Symmetric => SeConstants.SeBendPZLSymmetric,
                    _ => throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported BendLocation: {request.BendLocation}.")
                };
                int movingConst = request.MoveLeft ? SeConstants.SeBendMoveLeft : SeConstants.SeBendMoveRight;
                int dirConst = request.ReverseNormal ? SeConstants.SeBendReverseNormal : SeConstants.SeBendNormal;

                dynamic? feat = request.BendRadiusMm.HasValue
                    ? ComInterop.Invoke((object)model.Bends, "Add", _logger,
                        (object)profile, SeConstants.DegToRad(request.BendAngleDeg), pzlConst, movingConst, dirConst, SeConstants.MmToM(request.BendRadiusMm.Value))
                    : ComInterop.Invoke((object)model.Bends, "Add", _logger,
                        (object)profile, SeConstants.DegToRad(request.BendAngleDeg), pzlConst, movingConst, dirConst);
                if (feat is null)
                    throw new InvalidOperationException("Solid Edge failed to insert the sheet metal bend.");

                try
                {
                    ReferenceResolver.ValidateFeatureStatus(feat, "Bend");
                }
                catch
                {
                    try { feat.Delete(); } catch (Exception delEx) { _logger.LogWarning(delEx, "Could not delete failed Bend."); }
                    throw;
                }

                int afterCount = (int)model.Bends.Count;
                if (afterCount <= beforeCount)
                    throw new InvalidOperationException($"Bends.Add did not add a feature (count remained {afterCount}).");

                int? bendsAfter = null;
                try { bendsAfter = (int)doc.BendTable.BendCount; }
                catch (Exception ex) { _logger.LogWarning(ex, "Could not read BendTable.BendCount after AddSheetMetalBend."); }

                if (bendsAfter.HasValue && bendsAfter.Value <= bendsBefore)
                {
                    try { feat.Delete(); } catch (Exception delEx) { _logger.LogWarning(delEx, "Could not delete no-op Bend."); }
                    throw new InvalidOperationException($"Insert bend did not register a bend in BendTable (BendCount remained {bendsAfter.Value}).");
                }

                ReferenceResolver.FitActiveView(doc);
                string bendsLabel = bendsAfter.HasValue ? $"total bends={bendsAfter.Value}" : "bend count unavailable";
                return new OperationResult(
                    true,
                    $"Inserted {request.BendAngleDeg:F1}° sheet metal bend (location={request.BendLocation}, {bendsLabel}).",
                    ComInterop.TryGetName(feat, $"InsertBend_{afterCount}"),
                    new { InsertBendCount = afterCount, BendCount = bendsAfter });
            }
            finally
            {
                SketchProfileBuilder.HideProfileSet((object)profile, _logger);
            }
        }, ct);
    }

    public Task<OperationResult> ChangeBendAngleAsync(ChangeBendAngleRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!double.IsFinite(request.IncludedAngleDeg) || request.IncludedAngleDeg <= 0 || request.IncludedAngleDeg >= 180.0)
            throw new ArgumentOutOfRangeException(nameof(request), "IncludedAngleDeg must be in (0, 180) degrees.");
        if (request.BendFaceIndex.HasValue && request.BendFaceIndex.Value < 1)
            throw new ArgumentOutOfRangeException(nameof(request), "BendFaceIndex must be a 1-based positive integer.");
        if (request.ReferenceFaceIndex.HasValue && request.ReferenceFaceIndex.Value < 1)
            throw new ArgumentOutOfRangeException(nameof(request), "ReferenceFaceIndex must be a 1-based positive integer.");

        return _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "ChangeBendAngle", SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            EnsureNoPendingNewBody(doc, nameof(ChangeBendAngleAsync));
            ReferenceResolver.EnsureOrderedMode(doc);
            dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);
            dynamic faces = model.Body.Faces(SeConstants.IgQueryAll);
            int faceCount = (int)faces.Count;

            dynamic? refFace = null;
            int resolvedRefIdx = 0;
            if (request.ReferenceFaceIndex.HasValue)
            {
                if (request.ReferenceFaceIndex.Value > faceCount)
                    throw new ArgumentOutOfRangeException(nameof(request), $"ReferenceFaceIndex {request.ReferenceFaceIndex.Value} is out of range (1..{faceCount}).");
                refFace = faces.Item(request.ReferenceFaceIndex.Value);
                if (Convert.ToInt32(refFace.Geometry.Type) != SeConstants.GntPlane)
                    throw new ArgumentException($"Reference face #{request.ReferenceFaceIndex.Value} is not planar.", nameof(request));
                resolvedRefIdx = request.ReferenceFaceIndex.Value;
            }
            else
            {
                double maxArea = -1.0;
                for (int i = 1; i <= faceCount; i++)
                {
                    dynamic f = faces.Item(i);
                    if (Convert.ToInt32(f.Geometry.Type) == SeConstants.GntPlane)
                    {
                        double area = Convert.ToDouble(f.Area);
                        if (area > maxArea) { maxArea = area; refFace = f; resolvedRefIdx = i; }
                    }
                }
            }
            if (refFace is null)
                throw new InvalidOperationException("No planar reference face found on the sheet metal body.");

            dynamic? bendFace = null;
            int resolvedBendIdx = 0;
            if (request.BendFaceIndex.HasValue)
            {
                if (request.BendFaceIndex.Value > faceCount)
                    throw new ArgumentOutOfRangeException(nameof(request), $"BendFaceIndex {request.BendFaceIndex.Value} is out of range (1..{faceCount}).");
                bendFace = faces.Item(request.BendFaceIndex.Value);
                if (Convert.ToInt32(bendFace.Geometry.Type) != SeConstants.GntCylinder)
                    throw new ArgumentException($"Bend face #{request.BendFaceIndex.Value} is not cylindrical.", nameof(request));
                resolvedBendIdx = request.BendFaceIndex.Value;
            }
            else
            {
                // Prefer cylindrical faces with straight Line edges (bends) over circular holes/cutouts (0 Line edges).
                int fallbackCylIdx = 0;
                dynamic? fallbackCylFace = null;
                for (int i = 1; i <= faceCount; i++)
                {
                    dynamic f = faces.Item(i);
                    if (Convert.ToInt32(f.Geometry.Type) != SeConstants.GntCylinder) continue;
                    bool hasLineEdge = false;
                    try
                    {
                        dynamic fEdges = f.Edges;
                        int fec = (int)fEdges.Count;
                        for (int ei = 1; ei <= fec; ei++)
                        {
                            if (string.Equals(TopologyQueryService.DescribeTopologyGeometry(fEdges.Item(ei)), "Line", StringComparison.OrdinalIgnoreCase))
                            {
                                hasLineEdge = true;
                                break;
                            }
                        }
                    }
                    catch (Exception ex) { _logger.LogDebug(ex, "Could not inspect edges on cylindrical face #{Index}.", i); }

                    if (hasLineEdge)
                    {
                        bendFace = f;
                        resolvedBendIdx = i;
                        break;
                    }
                    if (fallbackCylFace is null)
                    {
                        fallbackCylFace = f;
                        fallbackCylIdx = i;
                    }
                }
                if (bendFace is null && fallbackCylFace is not null)
                {
                    bendFace = fallbackCylFace;
                    resolvedBendIdx = fallbackCylIdx;
                }
            }
            if (bendFace is null)
                throw new InvalidOperationException("No cylindrical bend face found on the sheet metal body.");

            int beforeCount = (int)model.ChangeBendAngles.Count;
            dynamic? feat = ComInterop.Invoke(
                (object)model.ChangeBendAngles, "Add", _logger,
                (object)bendFace, (object)refFace, SeConstants.DegToRad(request.IncludedAngleDeg));
            if (feat is null)
                throw new InvalidOperationException($"Solid Edge failed to change bend angle on face #{resolvedBendIdx}.");

            try
            {
                ReferenceResolver.ValidateFeatureStatus(feat, "ChangeBendAngle");
            }
            catch
            {
                try { feat.Delete(); } catch (Exception delEx) { _logger.LogWarning(delEx, "Could not delete failed ChangeBendAngle."); }
                throw;
            }

            int afterCount = (int)model.ChangeBendAngles.Count;
            if (afterCount <= beforeCount)
                throw new InvalidOperationException($"ChangeBendAngles.Add did not add a feature (count remained {afterCount}).");

            SheetMetalBendTableResult bendTable = ReadSheetMetalBendTable((object)doc);
            if (bendTable.BendCount > 0)
            {
                double expectedBendDeg = 180.0 - request.IncludedAngleDeg;
                bool matched = bendTable.Bends.Any(b =>
                    Math.Abs(b.IncludedAngleDeg - request.IncludedAngleDeg) <= 1.0 ||
                    Math.Abs(b.BendAngleDeg - expectedBendDeg) <= 1.0);
                if (!matched)
                {
                    try { feat.Delete(); } catch (Exception delEx) { _logger.LogWarning(delEx, "Could not delete ineffective ChangeBendAngle."); }
                    throw new InvalidOperationException($"ChangeBendAngle did not update any bend in BendTable to included angle {request.IncludedAngleDeg:F2}°.");
                }
            }

            ReferenceResolver.FitActiveView(doc);
            return new OperationResult(
                true,
                $"Changed bend face #{resolvedBendIdx} (relative to face #{resolvedRefIdx}) to included angle {request.IncludedAngleDeg:F2}°.",
                ComInterop.TryGetName(feat, $"ChangeBendAngle_{afterCount}"),
                new { BendFaceIndex = resolvedBendIdx, ReferenceFaceIndex = resolvedRefIdx, ChangeBendAngleCount = afterCount, BendTable = bendTable });
        }, ct);
    }

    public Task<OperationResult> AddBendBulgeReliefAsync(BendBulgeReliefRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!Enum.IsDefined(request.Shape))
            throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported BendBulgeReliefShape: {request.Shape}.");
        if (!double.IsFinite(request.RadiusMm) || request.RadiusMm <= 0)
            throw new ArgumentOutOfRangeException(nameof(request), "RadiusMm must be a finite positive number.");
        if (!double.IsFinite(request.WidthMm) || request.WidthMm <= 0)
            throw new ArgumentOutOfRangeException(nameof(request), "WidthMm must be a finite positive number.");
        if (!double.IsFinite(request.DepthMm) || request.DepthMm <= 0)
            throw new ArgumentOutOfRangeException(nameof(request), "DepthMm must be a finite positive number.");
        if (request.BendFaceIndex.HasValue && request.BendFaceIndex.Value < 1)
            throw new ArgumentOutOfRangeException(nameof(request), "BendFaceIndex must be a 1-based positive integer.");
        if (request.EndVertexIndex.HasValue && request.EndVertexIndex.Value < 1)
            throw new ArgumentOutOfRangeException(nameof(request), "EndVertexIndex must be a 1-based positive integer.");

        return _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "AddBendBulgeRelief", SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            EnsureNoPendingNewBody(doc, nameof(AddBendBulgeReliefAsync));
            ReferenceResolver.EnsureOrderedMode(doc);
            dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);
            double volBeforeM3 = Convert.ToDouble(model.Body.Volume);

            int shapeConst = request.Shape switch
            {
                BendBulgeReliefShape.Circular => SeConstants.IgCircular,
                BendBulgeReliefShape.UShaped => SeConstants.IgUShaped,
                BendBulgeReliefShape.VShaped => SeConstants.IgVShaped,
                _ => throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported BendBulgeReliefShape: {request.Shape}.")
            };

            dynamic initialFaces = model.Body.Faces(SeConstants.IgQueryAll);
            int faceCount = (int)initialFaces.Count;
            var candidateFaceIndices = new List<(int Index, double Area)>();

            if (request.BendFaceIndex.HasValue)
            {
                if (request.BendFaceIndex.Value > faceCount)
                    throw new ArgumentOutOfRangeException(nameof(request), $"BendFaceIndex {request.BendFaceIndex.Value} is out of range (1..{faceCount}).");
                dynamic f = initialFaces.Item(request.BendFaceIndex.Value);
                if (Convert.ToInt32(f.Geometry.Type) != SeConstants.GntCylinder)
                    throw new ArgumentException($"Face #{request.BendFaceIndex.Value} is not a cylindrical bend face.", nameof(request));
                candidateFaceIndices.Add((request.BendFaceIndex.Value, Convert.ToDouble(f.Area)));
            }
            else
            {
                for (int i = 1; i <= faceCount; i++)
                {
                    dynamic f = initialFaces.Item(i);
                    if (Convert.ToInt32(f.Geometry.Type) == SeConstants.GntCylinder)
                        candidateFaceIndices.Add((i, Convert.ToDouble(f.Area)));
                }
                // Larger cylindrical bend faces correspond to the outer bend radius, which Solid Edge requires for bulge relief.
                candidateFaceIndices.Sort(static (a, b) => b.Area.CompareTo(a.Area));
            }

            if (candidateFaceIndices.Count == 0)
                throw new InvalidOperationException("No cylindrical bend face found on the active sheet metal body.");

            double rM = SeConstants.MmToM(request.RadiusMm);
            double wM = SeConstants.MmToM(request.WidthMm);
            double dM = SeConstants.MmToM(request.DepthMm);

            dynamic? feat = null;
            int resolvedFaceIdx = 0;
            int resolvedEdgeIdx = 0;
            Exception? lastEx = null;

            foreach (var (fi, _) in candidateFaceIndices)
            {
                dynamic curFaces = model.Body.Faces(SeConstants.IgQueryAll);
                if (fi > (int)curFaces.Count) continue;
                int edgeCount = (int)curFaces.Item(fi).Edges.Count;

                int startEi = request.EndVertexIndex ?? 1;
                int endEi = request.EndVertexIndex ?? edgeCount;
                if (request.EndVertexIndex.HasValue && request.EndVertexIndex.Value > edgeCount)
                {
                    if (request.BendFaceIndex.HasValue)
                        throw new ArgumentOutOfRangeException(nameof(request), $"EndVertexIndex {request.EndVertexIndex.Value} is out of range (1..{edgeCount}) on bend face #{fi}.");
                    continue;
                }

                for (int ei = startEi; ei <= endEi && feat is null; ei++)
                {
                    // Re-fetch face and vertex each attempt because deleting a failed candidate invalidates cached COM refs.
                    dynamic fNow = model.Body.Faces(SeConstants.IgQueryAll).Item(fi);
                    if (ei > (int)fNow.Edges.Count) break;
                    dynamic vtx = fNow.Edges.Item(ei).StartVertex;
                    int iterBefore = (int)model.BendBulgeReliefFeatures.Count;
                    try
                    {
                        dynamic? candidate = ComInterop.InvokeByRef(
                            (object)model.BendBulgeReliefFeatures, "Add", [1, 2], _logger,
                            1,
                            ComInterop.ToDispatchArray((object)fNow),
                            ComInterop.ToDispatchArray((object)vtx),
                            rM, wM, dM, shapeConst);
                        if (candidate is not null && (int)model.BendBulgeReliefFeatures.Count > iterBefore)
                        {
                            try
                            {
                                ReferenceResolver.ValidateFeatureStatus(candidate, "BendBulgeRelief");
                                double volCheckM3 = Convert.ToDouble(model.Body.Volume);
                                if (volCheckM3 < volBeforeM3 - 1e-12)
                                {
                                    feat = candidate;
                                    resolvedFaceIdx = fi;
                                    resolvedEdgeIdx = ei;
                                    break;
                                }
                                _logger.LogDebug("Candidate BendBulgeRelief on face #{Face} edge #{Edge} did not remove volume; deleting.", fi, ei);
                                try { candidate.Delete(); } catch (Exception delEx) { _logger.LogWarning(delEx, "Could not delete zero-effect BendBulgeRelief candidate."); }
                            }
                            catch (Exception valEx)
                            {
                                lastEx = valEx;
                                _logger.LogDebug(valEx, "Candidate BendBulgeRelief on face #{Face} edge #{Edge} failed status check; deleting.", fi, ei);
                                try { candidate.Delete(); } catch (Exception delEx) { _logger.LogWarning(delEx, "Could not delete failed BendBulgeRelief candidate."); }
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        lastEx = ex;
                        _logger.LogDebug(ex, "BendBulgeRelief candidate on face #{Face} edge #{Edge} threw.", fi, ei);
                    }
                }
                if (feat is not null) break;
            }

            if (feat is null)
            {
                string hint = lastEx is null ? "" : $" Last error: {lastEx.Message}";
                throw new InvalidOperationException($"Solid Edge could not create a {request.Shape} bend bulge relief (try larger outer bend face or adjust radius/width/depth).{hint}");
            }

            double volAfterM3 = Convert.ToDouble(model.Body.Volume);
            ReferenceResolver.FitActiveView(doc);
            return new OperationResult(
                true,
                $"Added {request.Shape} bend bulge relief (R={request.RadiusMm:F2} mm, W={request.WidthMm:F2} mm, D={request.DepthMm:F2} mm) on bend face #{resolvedFaceIdx}.",
                ComInterop.TryGetName(feat, $"BulgeRelief_{model.BendBulgeReliefFeatures.Count}"),
                new { BendFaceIndex = resolvedFaceIdx, EdgeVertexIndex = resolvedEdgeIdx, VolumeRemovedCubicMm = Math.Round((volBeforeM3 - volAfterM3) * 1e9, 3), BulgeReliefCount = (int)model.BendBulgeReliefFeatures.Count });
        }, ct);
    }

    public Task<OperationResult> AddTabAndSlotAsync(TabAndSlotRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.TabEdgeIndex < 1)
            throw new ArgumentOutOfRangeException(nameof(request), "TabEdgeIndex must be a 1-based positive integer.");
        if (request.SlotFaceIndex < 1)
            throw new ArgumentOutOfRangeException(nameof(request), "SlotFaceIndex must be a 1-based positive integer.");
        if (request.NumberOfTabs < 1)
            throw new ArgumentOutOfRangeException(nameof(request), "NumberOfTabs must be >= 1.");
        if (!double.IsFinite(request.TabLengthMm) || request.TabLengthMm <= 0)
            throw new ArgumentOutOfRangeException(nameof(request), "TabLengthMm must be a finite positive number.");
        if (!double.IsFinite(request.TabSpacingMm) || request.TabSpacingMm < 0)
            throw new ArgumentOutOfRangeException(nameof(request), "TabSpacingMm must be a finite non-negative number.");
        if (!double.IsFinite(request.StartOffsetMm) || request.StartOffsetMm < 0)
            throw new ArgumentOutOfRangeException(nameof(request), "StartOffsetMm must be a finite non-negative number.");
        if (!double.IsFinite(request.EndOffsetMm) || request.EndOffsetMm < 0)
            throw new ArgumentOutOfRangeException(nameof(request), "EndOffsetMm must be a finite non-negative number.");
        if (!double.IsFinite(request.TabHeightMm) || request.TabHeightMm <= 0)
            throw new ArgumentOutOfRangeException(nameof(request), "TabHeightMm must be a finite positive number.");
        if (!Enum.IsDefined(request.PatternType))
            throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported TabAndSlotPatternType: {request.PatternType}.");
        if (!Enum.IsDefined(request.GapType))
            throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported TabAndSlotGapType: {request.GapType}.");
        if (!double.IsFinite(request.SlotLengthGapMm) || request.SlotLengthGapMm < 0 ||
            !double.IsFinite(request.SlotWidthGapMm) || request.SlotWidthGapMm < 0 ||
            !double.IsFinite(request.SlotDepthGapMm) || request.SlotDepthGapMm < 0)
            throw new ArgumentOutOfRangeException(nameof(request), "Slot gap values must be finite and non-negative.");
        if (!Enum.IsDefined(request.TabTreatment))
            throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported TabAndSlotTreatmentType: {request.TabTreatment}.");
        if (!Enum.IsDefined(request.SlotTreatment))
            throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported TabAndSlotTreatmentType: {request.SlotTreatment}.");
        if (request.TabTreatment != TabAndSlotTreatmentType.None && (!double.IsFinite(request.TabTreatmentSizeMm) || request.TabTreatmentSizeMm <= 0))
            throw new ArgumentOutOfRangeException(nameof(request), "TabTreatmentSizeMm must be a finite positive number when TabTreatment is not None.");
        if (request.SlotTreatment != TabAndSlotTreatmentType.None && (!double.IsFinite(request.SlotTreatmentSizeMm) || request.SlotTreatmentSizeMm <= 0))
            throw new ArgumentOutOfRangeException(nameof(request), "SlotTreatmentSizeMm must be a finite positive number when SlotTreatment is not None.");
        if (!double.IsFinite(request.TabTreatmentSizeMm) || request.TabTreatmentSizeMm < 0 ||
            !double.IsFinite(request.SlotTreatmentSizeMm) || request.SlotTreatmentSizeMm < 0)
            throw new ArgumentOutOfRangeException(nameof(request), "Treatment sizes must be finite and non-negative.");

        return _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "AddTabAndSlot", SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            EnsureNoPendingNewBody(doc, nameof(AddTabAndSlotAsync));
            ReferenceResolver.EnsureOrderedMode(doc);

            int totalModels = (int)doc.Models.Count;
            dynamic tabModel;
            int tabModelIdx;
            if (string.IsNullOrWhiteSpace(request.TabBodyNameOrIndex))
            {
                tabModel = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);
                tabModelIdx = 1;
                for (int i = 1; i <= totalModels; i++)
                {
                    bool active = false;
                    try { active = (bool)doc.Models.Item(i).IsBodyActive; }
                    catch (Exception ex) { _logger.LogDebug(ex, "Could not read Models[{Index}].IsBodyActive.", i); }
                    if (active) { tabModelIdx = i; break; }
                }
            }
            else
            {
                var resolvedTab = ReferenceResolver.ResolveModelByNameOrIndex((object)doc, request.TabBodyNameOrIndex, requireBody: true);
                tabModelIdx = resolvedTab.Index;
                tabModel = resolvedTab.Model;
            }

            dynamic slotModel;
            if (string.IsNullOrWhiteSpace(request.SlotBodyNameOrIndex))
            {
                if (totalModels > 1)
                {
                    dynamic? foundOther = null;
                    for (int i = 1; i <= totalModels; i++)
                    {
                        if (i == tabModelIdx) continue;
                        dynamic cand = doc.Models.Item(i);
                        if (cand.Body is not null) { foundOther = cand; break; }
                    }
                    slotModel = foundOther ?? throw new InvalidOperationException("No secondary solid body found for Tab and Slot. Specify slotBodyNameOrIndex explicitly.");
                }
                else
                {
                    slotModel = tabModel;
                }
            }
            else
            {
                slotModel = ReferenceResolver.ResolveModelByNameOrIndex((object)doc, request.SlotBodyNameOrIndex, requireBody: true).Model;
            }

            bool isMultiBodyDistinct = !ReferenceEquals((object)tabModel, (object)slotModel);
            double tabVolBeforeM3 = Convert.ToDouble(tabModel.Body.Volume);
            double slotVolBeforeM3 = isMultiBodyDistinct ? Convert.ToDouble(slotModel.Body.Volume) : tabVolBeforeM3;

            int prevActiveIdx = -1;
            if (totalModels > 1)
            {
                bool tabActive = false;
                try { tabActive = (bool)tabModel.IsBodyActive; } catch { }
                if (!tabActive)
                {
                    for (int i = 1; i <= totalModels; i++)
                    {
                        try { if ((bool)doc.Models.Item(i).IsBodyActive) { prevActiveIdx = i; break; } } catch { }
                    }
                    try { tabModel.MakeActive(); }
                    catch (Exception ex) { _logger.LogDebug(ex, "Could not activate tab body #{Index} before TabAndSlot.", tabModelIdx); }
                }
            }

            try
            {
                dynamic tabEdges = tabModel.Body.Edges(SeConstants.IgQueryAll);
                int tabEdgeCount = (int)tabEdges.Count;
                if (request.TabEdgeIndex > tabEdgeCount)
                    throw new ArgumentOutOfRangeException(nameof(request), $"TabEdgeIndex {request.TabEdgeIndex} is out of range (1..{tabEdgeCount}).");
                dynamic tabEdge = tabEdges.Item(request.TabEdgeIndex);
                dynamic startVertex = request.ReverseStartVertex ? tabEdge.EndVertex : tabEdge.StartVertex;

                dynamic slotFaces = slotModel.Body.Faces(SeConstants.IgQueryAll);
                int slotFaceCount = (int)slotFaces.Count;
                if (request.SlotFaceIndex > slotFaceCount)
                    throw new ArgumentOutOfRangeException(nameof(request), $"SlotFaceIndex {request.SlotFaceIndex} is out of range (1..{slotFaceCount}).");
                dynamic slotFace = slotFaces.Item(request.SlotFaceIndex);
                if (Convert.ToInt32(slotFace.Geometry.Type) != SeConstants.GntPlane)
                    throw new ArgumentException($"Slot face #{request.SlotFaceIndex} must be planar.", nameof(request));

                int patConst = request.PatternType == TabAndSlotPatternType.Fill ? SeConstants.TabAndSlotPatternFill : SeConstants.TabAndSlotPatternFit;
                int gapConst = request.GapType == TabAndSlotGapType.Multiple ? SeConstants.SlotGapTypeMultiple : SeConstants.SlotGapTypeSingle;
                int tabTreatConst = MapTabAndSlotTreatment(request.TabTreatment);
                int slotTreatConst = MapTabAndSlotTreatment(request.SlotTreatment);
                double tabTreatSizeM = request.TabTreatment == TabAndSlotTreatmentType.None ? 0.0 : SeConstants.MmToM(request.TabTreatmentSizeMm);
                double slotTreatSizeM = request.SlotTreatment == TabAndSlotTreatmentType.None ? 0.0 : SeConstants.MmToM(request.SlotTreatmentSizeMm);

                int beforeCount = (int)tabModel.TabAndSlotFeatures.Count;
                dynamic? feat = ComInterop.InvokeByRef(
                    (object)tabModel.TabAndSlotFeatures, "Add", [1, 4], _logger,
                    1, ComInterop.ToDispatchArray((object)tabEdge), (object)startVertex,
                    1, ComInterop.ToDispatchArray((object)slotFace),
                    request.NumberOfTabs,
                    SeConstants.MmToM(request.TabLengthMm),
                    SeConstants.MmToM(request.TabSpacingMm),
                    SeConstants.MmToM(request.StartOffsetMm),
                    SeConstants.MmToM(request.EndOffsetMm),
                    patConst,
                    gapConst,
                    SeConstants.MmToM(request.SlotLengthGapMm),
                    SeConstants.MmToM(request.SlotWidthGapMm),
                    SeConstants.MmToM(request.SlotDepthGapMm),
                    SeConstants.TabAndSlotExtentFinite,
                    SeConstants.MmToM(request.TabHeightMm),
                    SeConstants.IgTangentNormal,
                    ComInterop.NullDispatch,
                    ComInterop.NullDispatch,
                    SeConstants.SeOffsetNone,
                    0.0,
                    tabTreatConst,
                    tabTreatSizeM,
                    slotTreatConst,
                    slotTreatSizeM);
                if (feat is null)
                    throw new InvalidOperationException("Solid Edge failed to create the Tab and Slot feature.");

                try
                {
                    ReferenceResolver.ValidateFeatureStatus(feat, "TabAndSlot");
                }
                catch
                {
                    try { feat.Delete(); } catch (Exception delEx) { _logger.LogWarning(delEx, "Could not delete failed TabAndSlot."); }
                    throw;
                }

                int afterCount = (int)tabModel.TabAndSlotFeatures.Count;
                if (afterCount <= beforeCount)
                    throw new InvalidOperationException($"TabAndSlotFeatures.Add did not add a feature (count remained {afterCount}).");

                int actualTabs = (int)feat.NumberOfTabs;
                double tabVolAfterM3 = Convert.ToDouble(tabModel.Body.Volume);
                double slotVolAfterM3 = isMultiBodyDistinct ? Convert.ToDouble(slotModel.Body.Volume) : tabVolAfterM3;
                if (actualTabs < 1)
                {
                    try { feat.Delete(); } catch (Exception delEx) { _logger.LogWarning(delEx, "Could not delete zero-tab TabAndSlot."); }
                    throw new InvalidOperationException("Tab and Slot feature created 0 tabs.");
                }
                if (Math.Abs(tabVolAfterM3 - tabVolBeforeM3) <= 1e-12 && (!isMultiBodyDistinct || Math.Abs(slotVolAfterM3 - slotVolBeforeM3) <= 1e-12))
                {
                    try { feat.Delete(); } catch (Exception delEx) { _logger.LogWarning(delEx, "Could not delete no-op TabAndSlot."); }
                    throw new InvalidOperationException("Tab and Slot feature did not modify tab or slot body geometry.");
                }

                ReferenceResolver.FitActiveView(doc);
                return new OperationResult(
                    true,
                    $"Created Tab and Slot feature ({actualTabs} tab(s), L={request.TabLengthMm:F2} mm, H={request.TabHeightMm:F2} mm).",
                    ComInterop.TryGetName(feat, $"TabAndSlot_{afterCount}"),
                    new
                    {
                        TabCount = actualTabs,
                        TabAndSlotCount = afterCount,
                        TabVolumeDeltaCubicMm = Math.Round((tabVolAfterM3 - tabVolBeforeM3) * 1e9, 3),
                        SlotVolumeDeltaCubicMm = isMultiBodyDistinct ? (double?)Math.Round((slotVolAfterM3 - slotVolBeforeM3) * 1e9, 3) : null
                    });
            }
            finally
            {
                if (prevActiveIdx >= 1 && prevActiveIdx <= (int)doc.Models.Count)
                {
                    try { doc.Models.Item(prevActiveIdx).MakeActive(); }
                    catch (Exception ex) { _logger.LogDebug(ex, "Could not restore previously active body #{Index} after TabAndSlot.", prevActiveIdx); }
                }
            }
        }, ct);
    }

    public Task<OperationResult> MatchFlangeFaceAsync(MatchFlangeFaceRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.FlangeFaceIndex < 1)
            throw new ArgumentOutOfRangeException(nameof(request), "FlangeFaceIndex must be a 1-based positive integer.");
        if (!double.IsFinite(request.TargetPlaneOffsetMm))
            throw new ArgumentOutOfRangeException(nameof(request), "TargetPlaneOffsetMm must be finite.");
        if (!double.IsFinite(request.OffsetMm) || request.OffsetMm < 0)
            throw new ArgumentOutOfRangeException(nameof(request), "OffsetMm must be a finite non-negative number.");

        return _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "MatchFlangeFace", SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            EnsureNoPendingNewBody(doc, nameof(MatchFlangeFaceAsync));
            ReferenceResolver.EnsureOrderedMode(doc);
            dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);
            double volBeforeM3 = Convert.ToDouble(model.Body.Volume);
            dynamic faces = model.Body.Faces(SeConstants.IgQueryAll);
            int faceCount = (int)faces.Count;
            if (request.FlangeFaceIndex > faceCount)
                throw new ArgumentOutOfRangeException(nameof(request), $"FlangeFaceIndex {request.FlangeFaceIndex} is out of range (1..{faceCount}).");

            dynamic flangeFace = faces.Item(request.FlangeFaceIndex);
            if (Convert.ToInt32(flangeFace.Geometry.Type) != SeConstants.GntPlane)
                throw new ArgumentException($"Flange face #{request.FlangeFaceIndex} must be planar.", nameof(request));

            dynamic targetPlane = ReferenceResolver.ResolveRefPlane(doc, request.TargetPlane, request.TargetPlaneOffsetMm);
            int beforeCount = (int)model.MatchFlangeFaces.Count;

            dynamic? feat = request.OffsetMm > 1e-9
                ? ComInterop.Invoke((object)model.MatchFlangeFaces, "Add", _logger,
                    (object)flangeFace, (object)targetPlane,
                    request.FlipOffsetSide ? SeConstants.IgLeft : SeConstants.IgRight,
                    SeConstants.MmToM(request.OffsetMm))
                : ComInterop.Invoke((object)model.MatchFlangeFaces, "Add", _logger,
                    (object)flangeFace, (object)targetPlane);
            if (feat is null)
                throw new InvalidOperationException($"Solid Edge failed to match flange face #{request.FlangeFaceIndex} to the target plane.");

            try
            {
                ReferenceResolver.ValidateFeatureStatus(feat, "MatchFlangeFace");
            }
            catch
            {
                try { feat.Delete(); } catch (Exception delEx) { _logger.LogWarning(delEx, "Could not delete failed MatchFlangeFace."); }
                throw;
            }

            int afterCount = (int)model.MatchFlangeFaces.Count;
            if (afterCount <= beforeCount)
                throw new InvalidOperationException($"MatchFlangeFaces.Add did not add a feature (count remained {afterCount}).");

            double volAfterM3 = Convert.ToDouble(model.Body.Volume);
            ReferenceResolver.FitActiveView(doc);
            return new OperationResult(
                true,
                $"Matched flange face #{request.FlangeFaceIndex} to target plane (offset {request.OffsetMm:F2} mm, ΔV={(volAfterM3 - volBeforeM3) * 1e9:F2} mm³).",
                ComInterop.TryGetName(feat, $"MatchFlangeFace_{afterCount}"),
                new { FlangeFaceIndex = request.FlangeFaceIndex, MatchFlangeFaceCount = afterCount, VolumeDeltaCubicMm = Math.Round((volAfterM3 - volBeforeM3) * 1e9, 3) });
        }, ct);
    }

    public Task<OperationResult> DeleteSheetMetalFacesAsync(DeleteSheetMetalFaceType deleteType, CancellationToken ct = default)
    {
        if (!Enum.IsDefined(deleteType))
            throw new ArgumentOutOfRangeException(nameof(deleteType), $"Unsupported DeleteSheetMetalFaceType: {deleteType}.");

        return _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "DeleteSheetMetalFaces", SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            EnsureNoPendingNewBody(doc, nameof(DeleteSheetMetalFacesAsync));
            ReferenceResolver.EnsureOrderedMode(doc);
            dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);
            int faceCountBefore = (int)model.Body.Faces(SeConstants.IgQueryAll).Count;
            double volBeforeM3 = Convert.ToDouble(model.Body.Volume);

            int typeConst = deleteType switch
            {
                DeleteSheetMetalFaceType.ZeroBendRadius => SeConstants.IgDelZeroBendRadius,
                DeleteSheetMetalFaceType.SystemRelief => SeConstants.IgDelSystemRelief,
                DeleteSheetMetalFaceType.Both => SeConstants.IgDelSMFaceBoth,
                _ => throw new ArgumentOutOfRangeException(nameof(deleteType), $"Unsupported DeleteSheetMetalFaceType: {deleteType}.")
            };

            int beforeCount = (int)model.DelSMFaces.Count;
            dynamic? feat = ComInterop.Invoke((object)model.DelSMFaces, "Add", _logger, typeConst);
            if (feat is null)
                throw new InvalidOperationException($"Solid Edge failed to create DeleteSheetMetalFace ({deleteType}).");

            try
            {
                ReferenceResolver.ValidateFeatureStatus(feat, "DelSMFace");
            }
            catch
            {
                try { feat.Delete(); } catch (Exception delEx) { _logger.LogWarning(delEx, "Could not delete failed DelSMFace."); }
                throw;
            }

            int afterCount = (int)model.DelSMFaces.Count;
            if (afterCount <= beforeCount)
                throw new InvalidOperationException($"DelSMFaces.Add did not add a feature (count remained {afterCount}).");

            int faceCountAfter = (int)model.Body.Faces(SeConstants.IgQueryAll).Count;
            double volAfterM3 = Convert.ToDouble(model.Body.Volume);
            double volDeltaMm3 = Math.Round((volAfterM3 - volBeforeM3) * 1e9, 3);
            bool designBodyChanged = faceCountAfter != faceCountBefore || Math.Abs(volAfterM3 - volBeforeM3) > 1e-12;
            string effectNote = designBodyChanged
                ? $"faces {faceCountBefore} -> {faceCountAfter}, ΔV={volDeltaMm3:F2} mm³"
                : $"recorded; design body unchanged at {faceCountAfter} faces (applies only to matching system reliefs/zero-radius bends or flat-pattern simplification)";

            ReferenceResolver.FitActiveView(doc);
            return new OperationResult(
                true,
                $"Applied DeleteSheetMetalFaces ({deleteType}, {effectNote}).",
                ComInterop.TryGetName(feat, $"DelSMFace_{afterCount}"),
                new { DeleteType = deleteType.ToString(), DelSMFaceCount = afterCount, FaceCountBefore = faceCountBefore, FaceCountAfter = faceCountAfter, VolumeDeltaCubicMm = volDeltaMm3, DesignBodyChanged = designBodyChanged });
        }, ct);
    }

    public Task<OperationResult> AddRipEdgesAsync(RipEdgesRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.EdgeIndices is null || request.EdgeIndices.Count == 0)
            throw new ArgumentException("AddRipEdges requires at least one 1-based edge index.", nameof(request));
        ValidatePositiveUniqueIndices(request.EdgeIndices, nameof(request.EdgeIndices));

        return _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "AddRipEdges",
                SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument,
                SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument);
            EnsureNoPendingNewBody(doc, nameof(AddRipEdgesAsync));
            ReferenceResolver.EnsureOrderedMode(doc);
            dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);

            dynamic allEdges = model.Body.Edges(SeConstants.IgQueryAll);
            int edgeCount = (int)allEdges.Count;
            var edgeObjs = new object[request.EdgeIndices.Count];
            for (int i = 0; i < request.EdgeIndices.Count; i++)
            {
                int idx = request.EdgeIndices[i];
                if (idx > edgeCount)
                    throw new ArgumentOutOfRangeException(nameof(request), $"Edge index {idx} is out of range (1..{edgeCount}).");
                edgeObjs[i] = (object)allEdges.Item(idx);
            }

            int beforeCount = (int)model.RipEdges.Count;
            dynamic? feat = ComInterop.InvokeByRef(
                (object)model.RipEdges, "Add", [1], _logger,
                edgeObjs.Length, ComInterop.ToDispatchArray(edgeObjs));
            if (feat is null)
                throw new InvalidOperationException("Solid Edge failed to create the RipEdges feature.");

            try
            {
                ReferenceResolver.ValidateFeatureStatus(feat, "RipEdge");
            }
            catch
            {
                try { feat.Delete(); } catch (Exception delEx) { _logger.LogWarning(delEx, "Could not delete failed RipEdge."); }
                throw;
            }

            int afterCount = (int)model.RipEdges.Count;
            if (afterCount <= beforeCount)
                throw new InvalidOperationException($"RipEdges.Add did not add a feature (count remained {afterCount}).");

            ReferenceResolver.FitActiveView(doc);
            return new OperationResult(
                true,
                $"Ripped {edgeObjs.Length} corner edge(s) for sheet metal conversion.",
                ComInterop.TryGetName(feat, $"Rip_{afterCount}"),
                new { EdgeCount = edgeObjs.Length, RipEdgeCount = afterCount });
        }, ct);
    }

    public Task<OperationResult> ConvertToSheetMetalAsync(ConvertToSheetMetalRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.ReferenceFaceIndex.HasValue && request.ReferenceFaceIndex.Value < 1)
            throw new ArgumentOutOfRangeException(nameof(request), "ReferenceFaceIndex must be a 1-based positive integer.");
        if (request.BendEdgeIndices is not null)
        {
            if (request.BendEdgeIndices.Count == 0)
                throw new ArgumentException("BendEdgeIndices cannot be empty when explicitly specified; pass null to convert all eligible sharp edges.", nameof(request));
            ValidatePositiveUniqueIndices(request.BendEdgeIndices, nameof(request.BendEdgeIndices));
        }
        if (!Enum.IsDefined(request.BendReliefType))
            throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported ConvertToSheetMetalBendReliefType: {request.BendReliefType}.");
        if (!double.IsFinite(request.BendReliefWidthMm) || request.BendReliefWidthMm <= 0)
            throw new ArgumentOutOfRangeException(nameof(request), "BendReliefWidthMm must be a finite positive number.");
        if (!double.IsFinite(request.BendReliefLengthMm) || request.BendReliefLengthMm <= 0)
            throw new ArgumentOutOfRangeException(nameof(request), "BendReliefLengthMm must be a finite positive number.");

        return _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "ConvertToSheetMetal", SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            EnsureNoPendingNewBody(doc, nameof(ConvertToSheetMetalAsync));
            ReferenceResolver.EnsureOrderedMode(doc);
            dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);

            dynamic faces = model.Body.Faces(SeConstants.IgQueryAll);
            int faceCount = (int)faces.Count;
            dynamic? refFace = null;
            int resolvedFaceIdx = 0;

            if (request.ReferenceFaceIndex.HasValue)
            {
                if (request.ReferenceFaceIndex.Value > faceCount)
                    throw new ArgumentOutOfRangeException(nameof(request), $"ReferenceFaceIndex {request.ReferenceFaceIndex.Value} is out of range (1..{faceCount}).");
                refFace = faces.Item(request.ReferenceFaceIndex.Value);
                if (Convert.ToInt32(refFace.Geometry.Type) != SeConstants.GntPlane)
                    throw new ArgumentException($"Reference face #{request.ReferenceFaceIndex.Value} must be planar.", nameof(request));
                resolvedFaceIdx = request.ReferenceFaceIndex.Value;
            }
            else
            {
                double maxArea = -1.0;
                for (int i = 1; i <= faceCount; i++)
                {
                    dynamic f = faces.Item(i);
                    if (Convert.ToInt32(f.Geometry.Type) == SeConstants.GntPlane)
                    {
                        double area = Convert.ToDouble(f.Area);
                        if (area > maxArea) { maxArea = area; refFace = f; resolvedFaceIdx = i; }
                    }
                }
            }
            if (refFace is null)
                throw new InvalidOperationException("No planar reference face found to anchor sheet metal conversion.");

            DispatchWrapper[] bendEdgesArr;
            int bendEdgeCount = 0;
            if (request.BendEdgeIndices is { Count: > 0 })
            {
                dynamic allEdges = model.Body.Edges(SeConstants.IgQueryAll);
                int totalEdges = (int)allEdges.Count;
                var edgeObjs = new object[request.BendEdgeIndices.Count];
                for (int i = 0; i < request.BendEdgeIndices.Count; i++)
                {
                    int idx = request.BendEdgeIndices[i];
                    if (idx > totalEdges)
                        throw new ArgumentOutOfRangeException(nameof(request), $"BendEdgeIndex {idx} is out of range (1..{totalEdges}).");
                    edgeObjs[i] = (object)allEdges.Item(idx);
                }
                bendEdgesArr = ComInterop.ToDispatchArray(edgeObjs);
                bendEdgeCount = edgeObjs.Length;
            }
            else
            {
                bendEdgesArr = ComInterop.EmptyDispatchArray;
            }

            int brTypeConst = request.BendReliefType switch
            {
                ConvertToSheetMetalBendReliefType.Rectangular => SeConstants.IgRectangularBendRelief,
                ConvertToSheetMetalBendReliefType.Fillet => SeConstants.IgFilletBendRelief,
                ConvertToSheetMetalBendReliefType.Rip => SeConstants.IgRipBendRelief,
                _ => throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported BendReliefType: {request.BendReliefType}.")
            };

            int beforeCount = (int)model.ConvToSMs.Count;
            dynamic? feat = ComInterop.InvokeByRef(
                (object)model.ConvToSMs, "Add", [2], _logger,
                (object)refFace,
                bendEdgeCount,
                bendEdgesArr,
                brTypeConst,
                SeConstants.MmToM(request.BendReliefWidthMm),
                SeConstants.MmToM(request.BendReliefLengthMm));
            if (feat is null)
                throw new InvalidOperationException("Solid Edge failed to convert the thin-walled solid to sheet metal (ensure corner edges are ripped first via cad_add_rip_edges).");

            try
            {
                ReferenceResolver.ValidateFeatureStatus(feat, "ConvToSM");
            }
            catch
            {
                try { feat.Delete(); } catch (Exception delEx) { _logger.LogWarning(delEx, "Could not delete failed ConvToSM feature."); }
                throw;
            }

            int afterCount = (int)model.ConvToSMs.Count;
            if (afterCount <= beforeCount)
                throw new InvalidOperationException($"ConvToSMs.Add did not add a feature (count remained {afterCount}).");

            int? bendCount = null;
            try { bendCount = (int)doc.BendTable.BendCount; }
            catch (Exception ex) { _logger.LogWarning(ex, "Could not read BendTable.BendCount after ConvToSM."); }

            ReferenceResolver.FitActiveView(doc);
            string bendLabel = bendCount.HasValue ? $"{bendCount.Value} bend(s)" : "bend count unavailable";
            return new OperationResult(
                true,
                $"Converted solid body to sheet metal anchored on face #{resolvedFaceIdx} ({bendLabel}).",
                ComInterop.TryGetName(feat, $"Transform_{afterCount}"),
                new { ReferenceFaceIndex = resolvedFaceIdx, BendCount = bendCount, ConvToSMCount = afterCount });
        }, ct);
    }

    public Task<FlatPatternResult> ManageFlatPatternAsync(FlatPatternRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!Enum.IsDefined(request.Action))
            throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported FlatPatternAction: {request.Action}.");
        if (!Enum.IsDefined(request.ModelType))
            throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported FlatPatternModelType: {request.ModelType}.");
        if (request.ReferenceFaceIndex.HasValue && request.ReferenceFaceIndex.Value < 1)
            throw new ArgumentOutOfRangeException(nameof(request), "ReferenceFaceIndex must be a 1-based positive integer.");
        if (request.ReferenceEdgeIndex.HasValue && request.ReferenceEdgeIndex.Value < 1)
            throw new ArgumentOutOfRangeException(nameof(request), "ReferenceEdgeIndex must be a 1-based positive integer.");
        if (request.MaxCutSizeXMm.HasValue && (!double.IsFinite(request.MaxCutSizeXMm.Value) || request.MaxCutSizeXMm.Value <= 0))
            throw new ArgumentOutOfRangeException(nameof(request), "MaxCutSizeXMm must be a finite positive number when specified.");
        if (request.MaxCutSizeYMm.HasValue && (!double.IsFinite(request.MaxCutSizeYMm.Value) || request.MaxCutSizeYMm.Value <= 0))
            throw new ArgumentOutOfRangeException(nameof(request), "MaxCutSizeYMm must be a finite positive number when specified.");
        if (request.Action == FlatPatternAction.SetCutSizeLimits && (!request.MaxCutSizeXMm.HasValue || !request.MaxCutSizeYMm.HasValue))
            throw new ArgumentException("SetCutSizeLimits requires both MaxCutSizeXMm and MaxCutSizeYMm.", nameof(request));
        if (request.Action == FlatPatternAction.Create && request.MaxCutSizeXMm.HasValue != request.MaxCutSizeYMm.HasValue)
            throw new ArgumentException("Specify both MaxCutSizeXMm and MaxCutSizeYMm together when setting limits during Create.", nameof(request));

        return _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "ManageFlatPattern", SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            EnsureNoPendingNewBody(doc, nameof(ManageFlatPatternAsync));

            switch (request.Action)
            {
                case FlatPatternAction.Get:
                    return ReadFlatPatternResult((object)doc, "Inspected flat pattern model state.");

                case FlatPatternAction.Create:
                {
                    ReferenceResolver.EnsureOrderedMode(doc);
                    dynamic designModel = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);
                    dynamic fpm = (int)doc.FlatPatternModels.Count > 0
                        ? doc.FlatPatternModels.Item(1)
                        : doc.FlatPatternModels.Add(designModel);

                    bool alreadyExisted = (int)fpm.FlatPatterns.Count > 0;
                    dynamic? createdFp = null;
                    if (!alreadyExisted)
                    {
                        dynamic faces = designModel.Body.Faces(SeConstants.IgQueryAll);
                        int faceCount = (int)faces.Count;
                        dynamic? refFace = null;
                        if (request.ReferenceFaceIndex.HasValue)
                        {
                            if (request.ReferenceFaceIndex.Value > faceCount)
                                throw new ArgumentOutOfRangeException(nameof(request), $"ReferenceFaceIndex {request.ReferenceFaceIndex.Value} is out of range (1..{faceCount}).");
                            refFace = faces.Item(request.ReferenceFaceIndex.Value);
                            if (Convert.ToInt32(refFace.Geometry.Type) != SeConstants.GntPlane)
                                throw new ArgumentException($"Reference face #{request.ReferenceFaceIndex.Value} must be planar.", nameof(request));
                        }
                        else
                        {
                            double maxArea = -1.0;
                            for (int i = 1; i <= faceCount; i++)
                            {
                                dynamic f = faces.Item(i);
                                if (Convert.ToInt32(f.Geometry.Type) == SeConstants.GntPlane)
                                {
                                    double area = Convert.ToDouble(f.Area);
                                    if (area > maxArea) { maxArea = area; refFace = f; }
                                }
                            }
                        }
                        if (refFace is null)
                            throw new InvalidOperationException("No planar reference face found to anchor the flat pattern.");

                        dynamic refEdge;
                        if (request.ReferenceEdgeIndex.HasValue)
                        {
                            dynamic allEdges = designModel.Body.Edges(SeConstants.IgQueryAll);
                            int ec = (int)allEdges.Count;
                            if (request.ReferenceEdgeIndex.Value > ec)
                                throw new ArgumentOutOfRangeException(nameof(request), $"ReferenceEdgeIndex {request.ReferenceEdgeIndex.Value} is out of range (1..{ec}).");
                            refEdge = allEdges.Item(request.ReferenceEdgeIndex.Value);
                        }
                        else
                        {
                            refEdge = refFace.Edges.Item(1);
                        }

                        int modelTypeConst = request.ModelType switch
                        {
                            FlatPatternModelType.NonDevelopable => SeConstants.IgFlattenPatternModelTypeNonDevelopable,
                            FlatPatternModelType.FlattenAnything => SeConstants.IgFlattenPatternModelTypeFlattenAnything,
                            _ => SeConstants.IgFlattenPatternModelTypeDevelopable
                        };

                        createdFp = ComInterop.Invoke(
                            (object)fpm.FlatPatterns, "Add", _logger,
                            (object)refEdge, (object)refFace, (object)refEdge.StartVertex, modelTypeConst);
                        if (createdFp is null)
                            throw new InvalidOperationException("Solid Edge failed to create the FlatPattern feature.");

                        try
                        {
                            ReferenceResolver.ValidateFeatureStatus(createdFp, "FlatPattern");
                        }
                        catch
                        {
                            try { createdFp.Delete(); } catch (Exception delEx) { _logger.LogWarning(delEx, "Could not delete failed FlatPattern feature."); }
                            throw;
                        }
                    }

                    if (request.MaxCutSizeXMm.HasValue && request.MaxCutSizeYMm.HasValue)
                    {
                        dynamic fp = fpm.FlatPatterns.Item(1);
                        fp.SetCutSizeValues(
                            SeConstants.MmToM(request.MaxCutSizeXMm.Value),
                            SeConstants.MmToM(request.MaxCutSizeYMm.Value),
                            request.ShowRangeBox, request.AlarmOnX, request.AlarmOnY, false);
                    }

                    fpm.UpdateCutSize();
                    string msg = alreadyExisted ? "Flat pattern already exists; refreshed cut size." : "Created flat pattern model.";
                    var created = ReadFlatPatternResult((object)doc, msg);
                    if (!created.CutSizeXMm.HasValue || created.CutSizeXMm.Value <= 0 || !created.CutSizeYMm.HasValue || created.CutSizeYMm.Value <= 0)
                    {
                        if (createdFp is not null)
                        {
                            try { createdFp.Delete(); } catch (Exception delEx) { _logger.LogWarning(delEx, "Could not delete zero-cut-size FlatPattern feature."); }
                        }
                        throw new InvalidOperationException("Flat pattern model did not compute positive cut-size dimensions.");
                    }
                    return created;
                }

                case FlatPatternAction.Update:
                {
                    if ((int)doc.FlatPatternModels.Count == 0 || (int)doc.FlatPatternModels.Item(1).FlatPatterns.Count == 0)
                        throw new InvalidOperationException("No FlatPattern feature exists in the active sheet metal document. Call with Action='Create' first.");
                    dynamic fpm = doc.FlatPatternModels.Item(1);
                    fpm.Update();
                    fpm.UpdateCutSize();
                    return ReadFlatPatternResult((object)doc, "Updated flat pattern model and cut size.");
                }

                case FlatPatternAction.SetCutSizeLimits:
                {
                    if ((int)doc.FlatPatternModels.Count == 0 || (int)doc.FlatPatternModels.Item(1).FlatPatterns.Count == 0)
                        throw new InvalidOperationException("No FlatPattern feature exists in the active sheet metal document. Call with Action='Create' first.");
                    dynamic fpm = doc.FlatPatternModels.Item(1);
                    dynamic fp = fpm.FlatPatterns.Item(1);
                    fp.SetCutSizeValues(
                        SeConstants.MmToM(request.MaxCutSizeXMm!.Value),
                        SeConstants.MmToM(request.MaxCutSizeYMm!.Value),
                        request.ShowRangeBox, request.AlarmOnX, request.AlarmOnY, false);
                    fpm.UpdateCutSize();
                    return ReadFlatPatternResult((object)doc, $"Set flat pattern cut-size limits ({request.MaxCutSizeXMm:F1} x {request.MaxCutSizeYMm:F1} mm).");
                }

                case FlatPatternAction.ActivateFlat:
                {
                    if ((int)doc.FlatPatternModels.Count == 0 || (int)doc.FlatPatternModels.Item(1).FlatPatterns.Count == 0)
                        throw new InvalidOperationException("No FlatPattern feature exists in the active sheet metal document. Call with Action='Create' first.");
                    dynamic fpm = doc.FlatPatternModels.Item(1);
                    fpm.MakeActive();
                    ReferenceResolver.FitActiveView(doc);
                    var res = ReadFlatPatternResult((object)doc, "Activated flat pattern model view.");
                    if (!res.IsActive)
                        throw new InvalidOperationException("Solid Edge did not activate the flat pattern model view.");
                    return res;
                }

                case FlatPatternAction.ActivateFormed:
                {
                    dynamic designModel = doc.Models.Count > 0 ? doc.Models.Item(1) : throw new InvalidOperationException("No formed sheet metal design model exists.");
                    designModel.MakeActive();
                    ReferenceResolver.FitActiveView(doc);
                    var res = ReadFlatPatternResult((object)doc, "Activated formed sheet metal model view.");
                    if (res.IsActive)
                        throw new InvalidOperationException("Solid Edge did not return to the formed sheet metal model view.");
                    return res;
                }

                case FlatPatternAction.Delete:
                {
                    if ((int)doc.FlatPatternModels.Count == 0)
                        throw new InvalidOperationException("No FlatPatternModel exists to delete.");
                    dynamic fpm = doc.FlatPatternModels.Item(1);
                    int fpCount = (int)fpm.FlatPatterns.Count;
                    for (int i = fpCount; i >= 1; i--)
                        fpm.FlatPatterns.Item(i).Delete();
                    if ((int)doc.Models.Count > 0)
                        doc.Models.Item(1).MakeActive();
                    return ReadFlatPatternResult((object)doc, $"Deleted {fpCount} flat pattern feature(s) and restored formed model.");
                }

                default:
                    throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported FlatPatternAction: {request.Action}.");
            }
        }, ct);
    }

    // === Private Helpers ===

    private static void ValidateLoftedFlangeSection(LoftedFlangeSection? sec, int index)
    {
        if (sec is null)
            throw new ArgumentException($"Lofted flange section #{index + 1} cannot be null.", nameof(sec));
        if (!Enum.IsDefined(sec.Shape))
            throw new ArgumentOutOfRangeException(nameof(sec), $"Unsupported LoftedFlangeSectionShape at section #{index + 1}: {sec.Shape}.");
        if (!double.IsFinite(sec.PlaneOffsetMm))
            throw new ArgumentOutOfRangeException(nameof(sec), $"Section #{index + 1} PlaneOffsetMm must be finite.");
        if (!double.IsFinite(sec.CenterXMm) || !double.IsFinite(sec.CenterYMm))
            throw new ArgumentOutOfRangeException(nameof(sec), $"Section #{index + 1} center coordinates must be finite.");

        switch (sec.Shape)
        {
            case LoftedFlangeSectionShape.OpenPolyline:
                if (sec.PointsMm is null || sec.PointsMm.Count < 2)
                    throw new ArgumentException($"Section #{index + 1} (OpenPolyline) requires at least 2 points.", nameof(sec));
                for (int i = 0; i < sec.PointsMm.Count; i++)
                {
                    var p = sec.PointsMm[i];
                    if (p is null || !double.IsFinite(p.X) || !double.IsFinite(p.Y))
                        throw new ArgumentOutOfRangeException(nameof(sec), $"Section #{index + 1} point #{i + 1} must have finite coordinates.");
                }
                for (int i = 0; i < sec.PointsMm.Count - 1; i++)
                {
                    var a = sec.PointsMm[i];
                    var b = sec.PointsMm[i + 1];
                    if (double.Hypot(b.X - a.X, b.Y - a.Y) < 1e-4)
                        throw new ArgumentException($"Section #{index + 1} segment #{i + 1} has zero length.", nameof(sec));
                }
                break;

            case LoftedFlangeSectionShape.OpenArc:
                if (!sec.RadiusMm.HasValue || !double.IsFinite(sec.RadiusMm.Value) || sec.RadiusMm.Value <= 0)
                    throw new ArgumentOutOfRangeException(nameof(sec), $"Section #{index + 1} (OpenArc) requires a finite positive RadiusMm.");
                if (!double.IsFinite(sec.StartAngleDeg))
                    throw new ArgumentOutOfRangeException(nameof(sec), $"Section #{index + 1} StartAngleDeg must be finite.");
                if (!double.IsFinite(sec.SweepAngleDeg) || sec.SweepAngleDeg <= 0 || sec.SweepAngleDeg > 359.5)
                    throw new ArgumentOutOfRangeException(nameof(sec), $"Section #{index + 1} SweepAngleDeg must be in (0, 359.5] degrees so the sheet metal seam stays open.");
                break;

            case LoftedFlangeSectionShape.OpenRectangle:
                if (!sec.WidthMm.HasValue || !double.IsFinite(sec.WidthMm.Value) || sec.WidthMm.Value <= 0)
                    throw new ArgumentOutOfRangeException(nameof(sec), $"Section #{index + 1} (OpenRectangle) requires a finite positive WidthMm.");
                if (!sec.DepthMm.HasValue || !double.IsFinite(sec.DepthMm.Value) || sec.DepthMm.Value <= 0)
                    throw new ArgumentOutOfRangeException(nameof(sec), $"Section #{index + 1} (OpenRectangle) requires a finite positive DepthMm.");
                if (!double.IsFinite(sec.GapMm) || sec.GapMm <= 0 || sec.GapMm >= sec.WidthMm.Value - 0.1)
                    throw new ArgumentOutOfRangeException(nameof(sec), $"Section #{index + 1} GapMm must be positive and smaller than WidthMm - 0.1.");
                break;
        }
    }

    private static object BuildOpenLoftedFlangeSection(object profileObj, LoftedFlangeSection sec)
    {
        dynamic profile = profileObj;
        switch (sec.Shape)
        {
            case LoftedFlangeSectionShape.OpenPolyline:
            {
                dynamic? first = null;
                dynamic? prev = null;
                for (int i = 0; i < sec.PointsMm!.Count - 1; i++)
                {
                    var p1 = sec.PointsMm[i];
                    var p2 = sec.PointsMm[i + 1];
                    dynamic ln = profile.Lines2d.AddBy2Points(
                        SeConstants.MmToM(p1.X), SeConstants.MmToM(p1.Y),
                        SeConstants.MmToM(p2.X), SeConstants.MmToM(p2.Y));
                    first ??= ln;
                    if (prev is not null)
                        profile.Relations2d.AddKeypoint(prev, SeConstants.IgLineEnd, ln, SeConstants.IgLineStart);
                    prev = ln;
                }
                return (object)first!;
            }

            case LoftedFlangeSectionShape.OpenRectangle:
            {
                double cx = sec.CenterXMm;
                double cy = sec.CenterYMm;
                double hw = sec.WidthMm!.Value / 2.0;
                double hd = sec.DepthMm!.Value / 2.0;
                double hg = sec.GapMm / 2.0;
                Point2D[] pts =
                [
                    new(cx + hg, cy - hd),
                    new(cx + hw, cy - hd),
                    new(cx + hw, cy + hd),
                    new(cx - hw, cy + hd),
                    new(cx - hw, cy - hd),
                    new(cx - hg, cy - hd)
                ];
                dynamic? first = null;
                dynamic? prev = null;
                for (int i = 0; i < pts.Length - 1; i++)
                {
                    dynamic ln = profile.Lines2d.AddBy2Points(
                        SeConstants.MmToM(pts[i].X), SeConstants.MmToM(pts[i].Y),
                        SeConstants.MmToM(pts[i + 1].X), SeConstants.MmToM(pts[i + 1].Y));
                    first ??= ln;
                    if (prev is not null)
                        profile.Relations2d.AddKeypoint(prev, SeConstants.IgLineEnd, ln, SeConstants.IgLineStart);
                    prev = ln;
                }
                return (object)first!;
            }

            case LoftedFlangeSectionShape.OpenArc:
            {
                double cxM = SeConstants.MmToM(sec.CenterXMm);
                double cyM = SeConstants.MmToM(sec.CenterYMm);
                double rM = SeConstants.MmToM(sec.RadiusMm!.Value);
                double a0 = SeConstants.DegToRad(sec.StartAngleDeg);
                double a1 = SeConstants.DegToRad(sec.StartAngleDeg + sec.SweepAngleDeg);
                dynamic arc = profile.Arcs2d.AddByCenterStartEnd(
                    cxM, cyM,
                    cxM + rM * Math.Cos(a0), cyM + rM * Math.Sin(a0),
                    cxM + rM * Math.Cos(a1), cyM + rM * Math.Sin(a1));
                return (object)arc;
            }

            default:
                throw new ArgumentOutOfRangeException(nameof(sec), $"Unsupported LoftedFlangeSectionShape: {sec.Shape}.");
        }
    }

    private static int MapTabAndSlotTreatment(TabAndSlotTreatmentType type) => type switch
    {
        TabAndSlotTreatmentType.None => SeConstants.TabAndSlotTreatmentNone,
        TabAndSlotTreatmentType.Round => SeConstants.TabAndSlotTreatmentRound,
        TabAndSlotTreatmentType.Chamfer => SeConstants.TabAndSlotTreatmentChamfer,
        _ => throw new ArgumentOutOfRangeException(nameof(type), $"Unsupported TabAndSlotTreatmentType: {type}.")
    };

    private static void ValidatePositiveUniqueIndices(IReadOnlyList<int> indices, string paramName)
    {
        var seen = new HashSet<int>();
        foreach (int idx in indices)
        {
            if (idx < 1)
                throw new ArgumentOutOfRangeException(paramName, $"All indices must be 1-based positive integers (got {idx}).");
            if (!seen.Add(idx))
                throw new ArgumentException($"Duplicate index {idx} in {paramName}.", paramName);
        }
    }

    private FlatPatternResult ReadFlatPatternResult(object docObj, string message)
    {
        dynamic doc = docObj;
        int fpmCount = (int)doc.FlatPatternModels.Count;
        if (fpmCount == 0)
            return new FlatPatternResult(false, 0, null, null, false, false, null, null, false, null, null, message);

        dynamic fpm = doc.FlatPatternModels.Item(1);
        int fpCount = (int)fpm.FlatPatterns.Count;
        bool isActive = false;
        bool isUpToDate = false;
        bool cutViolation = false;
        try { isActive = (bool)fpm.IsModelActive; } catch (Exception ex) { _logger.LogDebug(ex, "Could not read FlatPatternModel.IsModelActive."); }
        try { isUpToDate = (bool)fpm.IsUpToDate; } catch (Exception ex) { _logger.LogDebug(ex, "Could not read FlatPatternModel.IsUpToDate."); }
        try { cutViolation = (bool)fpm.CutSizeViolation; } catch (Exception ex) { _logger.LogDebug(ex, "Could not read FlatPatternModel.CutSizeViolation."); }

        double? cutX = null, cutY = null;
        if (fpCount > 0)
        {
            try
            {
                object?[] csArgs = [0.0, 0.0];
                ComInterop.InvokeByRef((object)fpm, "GetCutSize", [0, 1], _logger, csArgs);
                cutX = Math.Round(SeConstants.MToMm(Convert.ToDouble(csArgs[0])), 4);
                cutY = Math.Round(SeConstants.MToMm(Convert.ToDouble(csArgs[1])), 4);
            }
            catch (Exception ex) { _logger.LogDebug(ex, "Could not read FlatPatternModel.GetCutSize."); }
        }

        string? featName = null;
        string? modelTypeStr = null;
        double? maxX = null, maxY = null;
        if (fpCount > 0)
        {
            dynamic fp = fpm.FlatPatterns.Item(1);
            featName = ComInterop.TryGetName(fp, "Flatten_1");
            try
            {
                int mt = Convert.ToInt32(fp.ModelType);
                modelTypeStr = mt switch
                {
                    SeConstants.IgFlattenPatternModelTypeDevelopable => "Developable",
                    SeConstants.IgFlattenPatternModelTypeNonDevelopable => "NonDevelopable",
                    SeConstants.IgFlattenPatternModelTypeFlattenAnything => "FlattenAnything",
                    _ => mt.ToString()
                };
            }
            catch (Exception ex) { _logger.LogDebug(ex, "Could not read FlatPattern.ModelType."); }

            try
            {
                object?[] limArgs = [0.0, 0.0, false, false, false, false];
                ComInterop.InvokeByRef((object)fp, "GetCutSizeValues", [0, 1, 2, 3, 4, 5], _logger, limArgs);
                double mx = Convert.ToDouble(limArgs[0]);
                double my = Convert.ToDouble(limArgs[1]);
                if (mx > 0) maxX = Math.Round(SeConstants.MToMm(mx), 4);
                if (my > 0) maxY = Math.Round(SeConstants.MToMm(my), 4);
            }
            catch (Exception ex) { _logger.LogDebug(ex, "Could not read FlatPattern.GetCutSizeValues."); }
        }

        return new FlatPatternResult(true, fpCount, featName, modelTypeStr, isActive, isUpToDate, cutX, cutY, cutViolation, maxX, maxY, message);
    }
}
