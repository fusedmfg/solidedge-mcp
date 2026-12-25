using CadMcp.Core.Models;
using CadMcp.SolidEdge.Diagnostics;
using CadMcp.SolidEdge.Interop;
using CadMcp.SolidEdge.Resolution;
using CadMcp.SolidEdge.Topology;
using Microsoft.Extensions.Logging;

namespace CadMcp.SolidEdge;

public sealed partial class SolidEdgeBackend
{
    private static readonly int[] PartOnlyDocTypes =
    [
        SeConstants.IgPartDocument,
        SeConstants.IgSyncPartDocument
    ];

    private static readonly int[] PartOrAssemblyDocTypes =
    [
        SeConstants.IgPartDocument,
        SeConstants.IgSyncPartDocument,
        SeConstants.IgAssemblyDocument,
        SeConstants.IgSyncAssemblyDocument
    ];

    // === Tier 8 (#8): Assembly & Part Weldments ===

    public Task<WeldmentConfigResult> ConfigureWeldmentAsync(ConfigureWeldmentRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.BeadDensityKgPerM3.HasValue && (!double.IsFinite(request.BeadDensityKgPerM3.Value) || request.BeadDensityKgPerM3.Value <= 0))
            throw new ArgumentOutOfRangeException(nameof(request), "BeadDensityKgPerM3 must be a finite positive number.");
        if (request.BeadMaterial is not null && string.IsNullOrWhiteSpace(request.BeadMaterial))
            throw new ArgumentException("BeadMaterial cannot be empty or whitespace when provided.", nameof(request));
        if (request.Enabled == false && (request.BeadMaterial is not null || request.BeadDensityKgPerM3.HasValue))
            throw new ArgumentException("Cannot specify BeadMaterial or BeadDensityKgPerM3 while disabling WeldmentAssembly (Enabled=false).", nameof(request));

        return _session.RunOnStaAsync(() =>
        {
            dynamic assy = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(assy, "ConfigureWeldment", AssemblyOnlyDocTypes);

            if (request.Enabled == true)
                assy.WeldmentAssembly = true;

            if (request.BeadMaterial is not null)
                assy.WeldmentAssemblyBeadMaterial = request.BeadMaterial.Trim();

            if (request.BeadDensityKgPerM3.HasValue)
                assy.WeldmentAssemblyBeadDensity = request.BeadDensityKgPerM3.Value;

            if (request.Enabled == false)
                assy.WeldmentAssembly = false;

            bool isWeldment = Convert.ToBoolean(assy.WeldmentAssembly);
            string beadMaterial = ComInterop.SanitizeBstr((object?)assy.WeldmentAssemblyBeadMaterial);
            double beadDensity = Convert.ToDouble(assy.WeldmentAssemblyBeadDensity);

            if (request.Enabled.HasValue && isWeldment != request.Enabled.Value)
                throw new InvalidOperationException($"WeldmentAssembly did not update to {request.Enabled.Value} (read back {isWeldment}).");
            if (request.BeadMaterial is not null && !string.Equals(beadMaterial, request.BeadMaterial.Trim(), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"WeldmentAssemblyBeadMaterial did not update to '{request.BeadMaterial.Trim()}' (read back '{beadMaterial}').");
            if (request.BeadDensityKgPerM3.HasValue && Math.Abs(beadDensity - request.BeadDensityKgPerM3.Value) > 1e-2)
                throw new InvalidOperationException($"WeldmentAssemblyBeadDensity did not update to {request.BeadDensityKgPerM3.Value} (read back {beadDensity}).");

            int weldCount = CountAssemblyWelds((object)assy);
            int beadBodyCount = CountWeldBeadAssemblyBodies((object)assy);

            return new WeldmentConfigResult(isWeldment, beadMaterial, beadDensity, weldCount, beadBodyCount);
        }, ct);
    }

    public Task<OperationResult> AddFilletWeldAsync(FilletWeldRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidateFaceTargetList(request.BaseFaces, nameof(request.BaseFaces));
        ValidateFaceTargetList(request.TargetFaces, nameof(request.TargetFaces));
        if (!Enum.IsDefined(request.SetbackType))
            throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported FilletWeldSetbackType '{request.SetbackType}'.");
        if (!double.IsFinite(request.BaseThicknessMm) || request.BaseThicknessMm <= 0)
            throw new ArgumentOutOfRangeException(nameof(request), "BaseThicknessMm must be a finite positive number.");

        double effectiveTargetThicknessMm;
        if (request.SetbackType == FilletWeldSetbackType.UnequalSetback)
        {
            if (!request.TargetThicknessMm.HasValue || !double.IsFinite(request.TargetThicknessMm.Value) || request.TargetThicknessMm.Value <= 0)
                throw new ArgumentException("TargetThicknessMm must be finite and positive when SetbackType is UnequalSetback.", nameof(request));
            effectiveTargetThicknessMm = request.TargetThicknessMm.Value;
        }
        else if (request.TargetThicknessMm.HasValue)
        {
            if (!double.IsFinite(request.TargetThicknessMm.Value) || request.TargetThicknessMm.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(request), "TargetThicknessMm must be a finite positive number when specified.");
            if (request.SetbackType == FilletWeldSetbackType.EqualSetback &&
                Math.Abs(request.TargetThicknessMm.Value - request.BaseThicknessMm) > 1e-6)
            {
                throw new ArgumentException(
                    $"TargetThicknessMm ({request.TargetThicknessMm.Value}) does not match BaseThicknessMm ({request.BaseThicknessMm}) under EqualSetback. Use SetbackType=UnequalSetback for unequal legs.",
                    nameof(request));
            }
            effectiveTargetThicknessMm = request.TargetThicknessMm.Value;
        }
        else
        {
            effectiveTargetThicknessMm = request.BaseThicknessMm;
        }

        ValidateLabelWeldSpec(request.LabelWeld, nameof(request.LabelWeld));

        return _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "AddFilletWeld", PartOrAssemblyDocTypes);
            var labelSpec = request.LabelWeld ?? new LabelWeldSpec(TopType: WeldSymbolType.Fillet);
            int setbackConst = MapFilletSetback(request.SetbackType);

            if (IsAssemblyDoc(doc))
            {
                if (!string.IsNullOrWhiteSpace(request.BodyNameOrIndex))
                    throw new ArgumentException("BodyNameOrIndex is only valid for Part (.par) documents and must be omitted on Assemblies.", nameof(request));

                object[] baseRefs = ResolveAssemblyFaceReferences(doc, request.BaseFaces, "BaseFaces");
                object[] targetRefs = ResolveAssemblyFaceReferences(doc, request.TargetFaces, "TargetFaces");

                bool enabledWeldmentHere = false;
                object? lwd = null;
                dynamic? created = null;
                try
                {
                    if (!Convert.ToBoolean(doc.WeldmentAssembly))
                    {
                        doc.WeldmentAssembly = true;
                        enabledWeldmentHere = true;
                    }

                    lwd = BuildLabelWeldData((object)doc, labelSpec);
                    dynamic coll = doc.AssemblyFeatures.FilletWelds;
                    int countBefore = (int)coll.Count;

                    object?[] args =
                    [
                        baseRefs.Length,
                        ComInterop.ToDispatchArray(baseRefs),
                        targetRefs.Length,
                        ComInterop.ToDispatchArray(targetRefs),
                        lwd,
                        setbackConst,
                        SeConstants.MmToM(request.BaseThicknessMm),
                        SeConstants.MmToM(effectiveTargetThicknessMm)
                    ];
                    created = ComInterop.InvokeByRef((object)coll, "Add", [1, 3], _logger, args);
                    if (created is null)
                        throw new InvalidOperationException("AssemblyFeatures.FilletWelds.Add returned null.");

                    ReferenceResolver.ValidateFeatureStatus(created, "AssemblyFilletWeld");
                    int countAfter = (int)coll.Count;
                    if (countAfter <= countBefore)
                        throw new InvalidOperationException($"AssemblyFeatures.FilletWelds.Count did not increment ({countBefore} -> {countAfter}).");

                    var (bodyName, bodyType, volMm3) = ValidateAssemblyFeatureBody((object)created, "AssemblyFilletWeld");
                    string featName = ComInterop.TryGetName(created, $"Fillet Weld {countAfter}");
                    return new OperationResult(
                        true,
                        $"Created assembly fillet weld '{featName}' ({request.SetbackType}, {request.BaseThicknessMm:F2}×{effectiveTargetThicknessMm:F2} mm, bead volume={volMm3:F2} mm³).",
                        featName,
                        new
                        {
                            Name = featName,
                            DocumentScope = "Assembly",
                            BeadBodyName = bodyName,
                            BeadBodyType = bodyType,
                            BeadVolumeCubicMm = Math.Round(volMm3, 4)
                        });
                }
                catch
                {
                    TryDeleteFeatureBestEffort(created, "AssemblyFilletWeld");
                    TryDeleteFeatureBestEffort(lwd, "LabelWeldData");
                    if (enabledWeldmentHere)
                    {
                        try { doc.WeldmentAssembly = false; }
                        catch (Exception ex) { _logger.LogWarning(ex, "Could not restore WeldmentAssembly=false during rollback."); }
                    }
                    throw;
                }
            }
            else
            {
                RequireOrderedPartMode(doc, "AddFilletWeld");
                var (_, modelObj) = ResolveTargetPartModel((object)doc, request.BodyNameOrIndex);
                dynamic model = modelObj;
                object[] baseFaces = ResolvePartFaces(model, request.BaseFaces, "BaseFaces");
                object[] targetFaces = ResolvePartFaces(model, request.TargetFaces, "TargetFaces");

                object? lwd = null;
                dynamic? created = null;
                try
                {
                    lwd = BuildLabelWeldData((object)doc, labelSpec);
                    dynamic coll = model.PartFilletWelds;
                    int countBefore = (int)coll.Count;
                    int modelCountBefore = (int)doc.Models.Count;
                    object?[] args =
                    [
                        baseFaces.Length,
                        ComInterop.ToDispatchArray(baseFaces),
                        targetFaces.Length,
                        ComInterop.ToDispatchArray(targetFaces),
                        lwd,
                        setbackConst,
                        SeConstants.MmToM(request.BaseThicknessMm),
                        SeConstants.MmToM(effectiveTargetThicknessMm)
                    ];
                    created = ComInterop.InvokeByRef((object)coll, "Add", [1, 3], _logger, args);
                    if (created is null)
                        throw new InvalidOperationException("PartFilletWelds.Add returned null.");

                    ReferenceResolver.ValidateFeatureStatus(created, "PartFilletWeld");
                    int countAfter = (int)coll.Count;
                    if (countAfter <= countBefore)
                        throw new InvalidOperationException($"PartFilletWelds.Count did not increment ({countBefore} -> {countAfter}).");

                    var (beadIdx, beadName, beadVolMm3, beadEdges) = VerifyNewPartWeldBeadModel((object)doc, modelCountBefore, "PartFilletWeld");
                    string featName = ComInterop.TryGetName(created, $"Fillet Weld {countAfter}");
                    return new OperationResult(
                        true,
                        $"Created part fillet weld '{featName}' ({request.SetbackType}, {request.BaseThicknessMm:F2}×{effectiveTargetThicknessMm:F2} mm, bead model #{beadIdx} '{beadName}', volume={beadVolMm3:F2} mm³).",
                        featName,
                        new
                        {
                            Name = featName,
                            DocumentScope = "Part",
                            BeadModelIndex = beadIdx,
                            BeadBodyName = beadName,
                            BeadVolumeCubicMm = Math.Round(beadVolMm3, 4),
                            BeadEdgeCount = beadEdges
                        });
                }
                catch
                {
                    TryDeleteFeatureBestEffort(created, "PartFilletWeld");
                    TryDeleteFeatureBestEffort(lwd, "LabelWeldData");
                    throw;
                }
            }
        }, ct);
    }

    public Task<OperationResult> AddGrooveWeldAsync(GrooveWeldRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.BaseFaceIndex < 1) throw new ArgumentOutOfRangeException(nameof(request), "BaseFaceIndex must be >= 1.");
        if (request.TargetFaceIndex < 1) throw new ArgumentOutOfRangeException(nameof(request), "TargetFaceIndex must be >= 1.");
        if (request.BaseFaceIndex == request.TargetFaceIndex)
            throw new ArgumentException("BaseFaceIndex and TargetFaceIndex must refer to distinct faces.", nameof(request));
        if (request.BaseTopEdgeIndex < 1) throw new ArgumentOutOfRangeException(nameof(request), "BaseTopEdgeIndex must be >= 1.");
        if (request.BaseBottomEdgeIndex < 1) throw new ArgumentOutOfRangeException(nameof(request), "BaseBottomEdgeIndex must be >= 1.");
        if (request.BaseTopEdgeIndex == request.BaseBottomEdgeIndex)
            throw new ArgumentException("BaseTopEdgeIndex and BaseBottomEdgeIndex must refer to distinct edges.", nameof(request));
        if (request.TargetTopEdgeIndex < 1) throw new ArgumentOutOfRangeException(nameof(request), "TargetTopEdgeIndex must be >= 1.");
        if (request.TargetBottomEdgeIndex < 1) throw new ArgumentOutOfRangeException(nameof(request), "TargetBottomEdgeIndex must be >= 1.");
        if (request.TargetTopEdgeIndex == request.TargetBottomEdgeIndex)
            throw new ArgumentException("TargetTopEdgeIndex and TargetBottomEdgeIndex must refer to distinct edges.", nameof(request));
        if (!Enum.IsDefined(request.TopCap)) throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported TopCap '{request.TopCap}'.");
        if (!Enum.IsDefined(request.BottomCap)) throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported BottomCap '{request.BottomCap}'.");
        if (!Enum.IsDefined(request.StartCap)) throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported StartCap '{request.StartCap}'.");
        if (!Enum.IsDefined(request.EndCap)) throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported EndCap '{request.EndCap}'.");
        if (!double.IsFinite(request.StartOffsetMm) || request.StartOffsetMm < 0)
            throw new ArgumentOutOfRangeException(nameof(request), "StartOffsetMm must be finite and >= 0.");
        if (!double.IsFinite(request.EndOffsetMm) || request.EndOffsetMm < 0)
            throw new ArgumentOutOfRangeException(nameof(request), "EndOffsetMm must be finite and >= 0.");
        ValidateLabelWeldSpec(request.LabelWeld, nameof(request.LabelWeld));

        return _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActiveDoc();
            if (TryIsAssemblyDoc(doc))
                throw new NotSupportedException(
                    "Solid Edge 2026 COM does not expose an Add method on AssemblyFeatures.GrooveWelds (AFGrooveWelds is read/manage-only). Create groove welds on a Part (.par) document or use cad_add_fillet_weld / cad_add_label_weld on an Assembly (.asm).");

            ReferenceResolver.RequireDocumentType(doc, "AddGrooveWeld", PartOnlyDocTypes);
            RequireOrderedPartMode(doc, "AddGrooveWeld");

            var (_, modelObj) = ResolveTargetPartModel((object)doc, request.BodyNameOrIndex);
            dynamic model = modelObj;
            object baseFace = ResolveSinglePartFace(model, request.BaseFaceIndex, "BaseFaceIndex");
            object targetFace = ResolveSinglePartFace(model, request.TargetFaceIndex, "TargetFaceIndex");
            object baseTopEdge = ResolveSinglePartEdge(model, request.BaseTopEdgeIndex, "BaseTopEdgeIndex");
            object baseBottomEdge = ResolveSinglePartEdge(model, request.BaseBottomEdgeIndex, "BaseBottomEdgeIndex");
            object targetTopEdge = ResolveSinglePartEdge(model, request.TargetTopEdgeIndex, "TargetTopEdgeIndex");
            object targetBottomEdge = ResolveSinglePartEdge(model, request.TargetBottomEdgeIndex, "TargetBottomEdgeIndex");

            var labelSpec = request.LabelWeld ?? new LabelWeldSpec(TopType: WeldSymbolType.VGroove);
            object? lwd = null;
            dynamic? created = null;
            try
            {
                lwd = BuildLabelWeldData((object)doc, labelSpec);
                dynamic coll = model.PartGrooveWelds;
                int countBefore = (int)coll.Count;
                int modelCountBefore = (int)doc.Models.Count;
                created = ComInterop.Invoke(
                    (object)coll,
                    "Add",
                    _logger,
                    baseFace,
                    targetFace,
                    baseTopEdge,
                    baseBottomEdge,
                    targetTopEdge,
                    targetBottomEdge,
                    ComInterop.NullDispatch,
                    MapGrooveCap(request.TopCap),
                    MapGrooveCap(request.BottomCap),
                    MapGrooveCap(request.StartCap),
                    MapGrooveCap(request.EndCap),
                    SeConstants.MmToM(request.StartOffsetMm),
                    SeConstants.MmToM(request.EndOffsetMm),
                    lwd);
                if (created is null)
                    throw new InvalidOperationException("PartGrooveWelds.Add returned null.");

                ReferenceResolver.ValidateFeatureStatus(created, "PartGrooveWeld");
                int countAfter = (int)coll.Count;
                if (countAfter <= countBefore)
                    throw new InvalidOperationException($"PartGrooveWelds.Count did not increment ({countBefore} -> {countAfter}).");

                var (beadIdx, beadName, beadVolMm3, beadEdges) = VerifyNewPartWeldBeadModel((object)doc, modelCountBefore, "PartGrooveWeld");
                string featName = ComInterop.TryGetName(created, $"Groove Weld {countAfter}");
                return new OperationResult(
                    true,
                    $"Created part groove weld '{featName}' (bead model #{beadIdx} '{beadName}', volume={beadVolMm3:F2} mm³).",
                    featName,
                    new
                    {
                        Name = featName,
                        DocumentScope = "Part",
                        BeadModelIndex = beadIdx,
                        BeadBodyName = beadName,
                        BeadVolumeCubicMm = Math.Round(beadVolMm3, 4),
                        BeadEdgeCount = beadEdges
                    });
            }
            catch
            {
                TryDeleteFeatureBestEffort(created, "PartGrooveWeld");
                TryDeleteFeatureBestEffort(lwd, "LabelWeldData");
                throw;
            }
        }, ct);
    }

    public Task<OperationResult> AddStitchWeldAsync(StitchWeldRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.BeadBodyNameOrIndex))
            throw new ArgumentException("BeadBodyNameOrIndex is required.", nameof(request));
        if (!Enum.IsDefined(request.Mode))
            throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported StitchWeldMode '{request.Mode}'.");
        if (!Enum.IsDefined(request.AnnotationFormat))
            throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported StitchWeldFormat '{request.AnnotationFormat}'.");
        if (!double.IsFinite(request.StartOffsetMm) || request.StartOffsetMm < 0)
            throw new ArgumentOutOfRangeException(nameof(request), "StartOffsetMm must be finite and >= 0.");
        if (!double.IsFinite(request.EndOffsetMm) || request.EndOffsetMm < 0)
            throw new ArgumentOutOfRangeException(nameof(request), "EndOffsetMm must be finite and >= 0.");
        if (!double.IsFinite(request.BeadLengthMm) || request.BeadLengthMm < 0)
            throw new ArgumentOutOfRangeException(nameof(request), "BeadLengthMm must be finite and >= 0.");
        if (!double.IsFinite(request.GapLengthMm) || request.GapLengthMm < 0)
            throw new ArgumentOutOfRangeException(nameof(request), "GapLengthMm must be finite and >= 0.");

        switch (request.Mode)
        {
            case StitchWeldMode.StitchOnly:
                if (request.BeadLengthMm <= 0 || request.GapLengthMm <= 0)
                    throw new ArgumentException("BeadLengthMm and GapLengthMm must both be > 0 for StitchOnly mode.", nameof(request));
                if (request.StartOffsetMm > 0 || request.EndOffsetMm > 0)
                    throw new ArgumentException("Non-zero StartOffsetMm/EndOffsetMm requires Mode=StitchPlusOffsets or OffsetsOnly.", nameof(request));
                break;
            case StitchWeldMode.StitchPlusOffsets:
                if (request.BeadLengthMm <= 0 || request.GapLengthMm <= 0)
                    throw new ArgumentException("BeadLengthMm and GapLengthMm must both be > 0 for StitchPlusOffsets mode.", nameof(request));
                if (request.StartOffsetMm <= 0 && request.EndOffsetMm <= 0)
                    throw new ArgumentException("At least one of StartOffsetMm or EndOffsetMm must be > 0 for StitchPlusOffsets mode (otherwise use StitchOnly).", nameof(request));
                break;
            case StitchWeldMode.OffsetsOnly:
                if (request.StartOffsetMm <= 0 && request.EndOffsetMm <= 0)
                    throw new ArgumentException("At least one of StartOffsetMm or EndOffsetMm must be > 0 for OffsetsOnly mode.", nameof(request));
                if (request.BeadLengthMm > 0 || request.GapLengthMm > 0)
                    throw new ArgumentException("Non-zero BeadLengthMm/GapLengthMm requires Mode=StitchOnly or StitchPlusOffsets.", nameof(request));
                break;
        }

        if (request.EdgeIndices is { Count: > 0 })
        {
            var seen = new HashSet<int>();
            foreach (int idx in request.EdgeIndices)
            {
                if (idx < 1)
                    throw new ArgumentOutOfRangeException(nameof(request), $"EdgeIndex {idx} must be >= 1.");
                if (!seen.Add(idx))
                    throw new ArgumentException($"Duplicate edge index {idx} in EdgeIndices.", nameof(request));
            }
        }

        return _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActiveDoc();
            if (TryIsAssemblyDoc(doc))
                throw new NotSupportedException(
                    "Solid Edge 2026 COM AssemblyFeatures.StitchWelds.Add is not supported via automation (AssemblyBody/FilletWeld edges trigger Solid Edge crash 0x800706BE and occurrence edge references fail with E_FAIL). Create stitch welds on Part (.par) weld bead bodies, or inspect/manage existing assembly stitch welds via cad_list_welds / cad_manage_weld.");

            ReferenceResolver.RequireDocumentType(doc, "AddStitchWeld", PartOnlyDocTypes);
            RequireOrderedPartMode(doc, "AddStitchWeld");

            var (beadModelIndex, beadModelObj) = ReferenceResolver.ResolveModelByNameOrIndex((object)doc, request.BeadBodyNameOrIndex, requireBody: true);
            if (beadModelIndex == 1)
                throw new InvalidOperationException(
                    "PartStitchWelds must be applied to a weld bead Model created by cad_add_fillet_weld or cad_add_groove_weld (e.g. BeadBodyNameOrIndex='2'), not the base Model #1.");

            dynamic beadModel = beadModelObj;
            double volBeforeMm3 = Convert.ToDouble(beadModel.Body.Volume) * 1e9;
            if (!double.IsFinite(volBeforeMm3) || volBeforeMm3 <= 0)
                throw new InvalidOperationException($"Weld bead model #{beadModelIndex} has non-positive volume ({volBeforeMm3:F4} mm³).");

            int dirConst = request.FlipDirection ? SeConstants.IgRight : SeConstants.IgLeft;
            dynamic coll = beadModel.PartStitchWelds;
            int countBefore = (int)coll.Count;
            dynamic? created = null;
            List<int> edgeIndicesUsed;

            try
            {
                if (request.EdgeIndices is { Count: > 0 })
                {
                    var (edgeObjs, startVertices, requestedUsed) = ResolveExplicitStitchEdges((object)beadModel, request.EdgeIndices);
                    edgeIndicesUsed = requestedUsed;
                    created = InvokeStitchWeldAdd(beadModel, edgeObjs, startVertices, dirConst, request);
                    if (created is null)
                        throw new InvalidOperationException("PartStitchWelds.Add returned null.");
                    ReferenceResolver.ValidateFeatureStatus(created, "PartStitchWeld");
                }
                else
                {
                    var candidates = CollectAutoStitchEdgeCandidates((object)beadModel);
                    edgeIndicesUsed = [];
                    Exception? lastFailure = null;
                    var tried = new List<int>();

                    foreach (int candIdx in candidates)
                    {
                        tried.Add(candIdx);
                        dynamic? attempt = null;
                        try
                        {
                            dynamic refreshedModel = doc.Models.Item(beadModelIndex);
                            var (edgeObjs, startVertices, _) = ResolveExplicitStitchEdges((object)refreshedModel, [candIdx]);
                            attempt = InvokeStitchWeldAdd(refreshedModel, edgeObjs, startVertices, dirConst, request);
                            if (attempt is null)
                            {
                                lastFailure = new InvalidOperationException($"PartStitchWelds.Add returned null for candidate edge #{candIdx}.");
                                continue;
                            }

                            ReferenceResolver.ValidateFeatureStatus(attempt, "PartStitchWeld");

                            dynamic checkBeadModel = doc.Models.Item(beadModelIndex);
                            dynamic? checkBody = checkBeadModel.Body;
                            if (checkBody is null)
                                throw new InvalidOperationException($"Candidate edge #{candIdx} collapsed weld bead model #{beadModelIndex} to a null body.");
                            double candVolAfter = Convert.ToDouble(checkBody.Volume) * 1e9;
                            if (!double.IsFinite(candVolAfter) || candVolAfter <= 0 || candVolAfter >= volBeforeMm3 - 1e-3)
                                throw new InvalidOperationException(
                                    $"Candidate edge #{candIdx} did not reduce weld bead volume on model #{beadModelIndex} ({volBeforeMm3:F2} -> {candVolAfter:F2} mm³).");

                            created = attempt;
                            edgeIndicesUsed = [candIdx];
                            break;
                        }
                        catch (Exception ex) when (ex is InvalidOperationException or SolidEdgeComException)
                        {
                            lastFailure = ex;
                            TryDeleteFeatureBestEffort(attempt, "PartStitchWeld");
                        }
                    }

                    if (created is null)
                        throw new InvalidOperationException(
                            $"Auto-selected stitch weld failed on all {tried.Count} longest candidate edge(s) [{string.Join(", ", tried)}] of bead model #{beadModelIndex}. Last error: {lastFailure?.Message}",
                            lastFailure);
                }

                coll = doc.Models.Item(beadModelIndex).PartStitchWelds;
                int countAfter = (int)coll.Count;
                if (countAfter <= countBefore)
                    throw new InvalidOperationException($"PartStitchWelds.Count did not increment ({countBefore} -> {countAfter}).");

                // Re-fetch bead model after stitch modification to avoid stale COM body references.
                dynamic refreshedBeadModel = doc.Models.Item(beadModelIndex);
                dynamic? refreshedBody = refreshedBeadModel.Body;
                if (refreshedBody is null)
                    throw new InvalidOperationException($"Part stitch weld collapsed weld bead model #{beadModelIndex} to a null Parasolid Body.");
                double volAfterMm3 = Convert.ToDouble(refreshedBody.Volume) * 1e9;
                if (!double.IsFinite(volAfterMm3) || volAfterMm3 <= 0 || volAfterMm3 >= volBeforeMm3 - 1e-3)
                    throw new InvalidOperationException(
                        $"Part stitch weld did not reduce weld bead volume on model #{beadModelIndex} ({volBeforeMm3:F2} -> {volAfterMm3:F2} mm³). Verify beadLengthMm, gapLengthMm, offsets, and edge selection.");

                string featName = ComInterop.TryGetName(created, $"Stitch Weld {countAfter}");
                double volRemovedMm3 = volBeforeMm3 - volAfterMm3;
                return new OperationResult(
                    true,
                    $"Created part stitch weld '{featName}' on bead model #{beadModelIndex} ({request.Mode}, bead volume {volBeforeMm3:F2} -> {volAfterMm3:F2} mm³, removed={volRemovedMm3:F2} mm³).",
                    featName,
                    new
                    {
                        Name = featName,
                        BeadModelIndex = beadModelIndex,
                        EdgeIndicesUsed = edgeIndicesUsed,
                        VolumeBeforeCubicMm = Math.Round(volBeforeMm3, 4),
                        VolumeAfterCubicMm = Math.Round(volAfterMm3, 4),
                        VolumeRemovedCubicMm = Math.Round(volRemovedMm3, 4)
                    });
            }
            catch
            {
                TryDeleteFeatureBestEffort(created, "PartStitchWeld");
                throw;
            }
        }, ct);
    }

    public Task<OperationResult> AddLabelWeldAsync(LabelWeldRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidateEdgeTargetList(request.Edges, nameof(request.Edges));
        ValidateLabelWeldSpec(request.LabelWeld, nameof(request.LabelWeld));

        return _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "AddLabelWeld", PartOrAssemblyDocTypes);
            var labelSpec = request.LabelWeld ?? new LabelWeldSpec(TopType: WeldSymbolType.Fillet);

            if (IsAssemblyDoc(doc))
            {
                if (!string.IsNullOrWhiteSpace(request.BodyNameOrIndex))
                    throw new ArgumentException("BodyNameOrIndex is only valid for Part (.par) documents and must be omitted on Assemblies.", nameof(request));

                object[] edgeRefs = ResolveAssemblyEdgeReferences(doc, request.Edges, "Edges");

                bool enabledWeldmentHere = false;
                object? lwd = null;
                dynamic? created = null;
                try
                {
                    if (!Convert.ToBoolean(doc.WeldmentAssembly))
                    {
                        doc.WeldmentAssembly = true;
                        enabledWeldmentHere = true;
                    }

                    lwd = BuildLabelWeldData((object)doc, labelSpec);
                    dynamic coll = doc.AssemblyFeatures.LabelWelds;
                    int countBefore = (int)coll.Count;

                    // Exact 3-arg signature only (never pass a 4th numeric CrossSectionArea arg).
                    object?[] args = [edgeRefs.Length, ComInterop.ToDispatchArray(edgeRefs), lwd];
                    created = ComInterop.InvokeByRef((object)coll, "Add", [1], _logger, args);
                    if (created is null)
                        throw new InvalidOperationException("AssemblyFeatures.LabelWelds.Add returned null.");

                    ReferenceResolver.ValidateFeatureStatus(created, "AssemblyLabelWeld");
                    int countAfter = (int)coll.Count;
                    if (countAfter <= countBefore)
                        throw new InvalidOperationException($"AssemblyFeatures.LabelWelds.Count did not increment ({countBefore} -> {countAfter}).");

                    string featName = ComInterop.TryGetName(created, $"Label Weld {countAfter}");
                    return new OperationResult(
                        true,
                        $"Created assembly label weld '{featName}' on {edgeRefs.Length} edge(s).",
                        featName,
                        new { Name = featName, DocumentScope = "Assembly", EdgeCount = edgeRefs.Length });
                }
                catch
                {
                    TryDeleteFeatureBestEffort(created, "AssemblyLabelWeld");
                    TryDeleteFeatureBestEffort(lwd, "LabelWeldData");
                    if (enabledWeldmentHere)
                    {
                        try { doc.WeldmentAssembly = false; }
                        catch (Exception ex) { _logger.LogWarning(ex, "Could not restore WeldmentAssembly=false during rollback."); }
                    }
                    throw;
                }
            }
            else
            {
                RequireOrderedPartMode(doc, "AddLabelWeld");
                var (_, modelObj) = ResolveTargetPartModel((object)doc, request.BodyNameOrIndex);
                dynamic model = modelObj;
                object[] edges = ResolvePartEdges(model, request.Edges, "Edges");

                object? lwd = null;
                dynamic? created = null;
                try
                {
                    lwd = BuildLabelWeldData((object)doc, labelSpec);
                    dynamic coll = model.PartLabelWelds;
                    int countBefore = (int)coll.Count;

                    // Verified SE 2026 COM invariant: PartLabelWelds.Add takes 3 args only;
                    // passing a 4th CrossSectionArea argument throws E_NOINTERFACE (0x80004002).
                    object?[] args = [edges.Length, ComInterop.ToDispatchArray(edges), lwd];
                    created = ComInterop.InvokeByRef((object)coll, "Add", [1], _logger, args);
                    if (created is null)
                        throw new InvalidOperationException("PartLabelWelds.Add returned null.");

                    ReferenceResolver.ValidateFeatureStatus(created, "PartLabelWeld");
                    int countAfter = (int)coll.Count;
                    if (countAfter <= countBefore)
                        throw new InvalidOperationException($"PartLabelWelds.Count did not increment ({countBefore} -> {countAfter}).");

                    string featName = ComInterop.TryGetName(created, $"Label Weld {countAfter}");
                    return new OperationResult(
                        true,
                        $"Created part label weld '{featName}' on {edges.Length} edge(s).",
                        featName,
                        new { Name = featName, DocumentScope = "Part", EdgeCount = edges.Length });
                }
                catch
                {
                    TryDeleteFeatureBestEffort(created, "PartLabelWeld");
                    TryDeleteFeatureBestEffort(lwd, "LabelWeldData");
                    throw;
                }
            }
        }, ct);
    }

    public Task<IReadOnlyList<WeldFeatureInfo>> ListWeldsAsync(CancellationToken ct = default) =>
        _session.RunOnStaAsync<IReadOnlyList<WeldFeatureInfo>>(() =>
        {
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "ListWelds", PartOrAssemblyDocTypes);
            var results = new List<WeldFeatureInfo>();
            int globalIdx = 0;

            if (IsAssemblyDoc(doc))
            {
                dynamic af = doc.AssemblyFeatures;
                var collections = new (WeldKind Kind, object Collection, bool HasLabelData, bool HasBody)[]
                {
                    (WeldKind.Fillet, (object)af.FilletWelds, true, true),
                    (WeldKind.Groove, (object)af.GrooveWelds, true, true),
                    (WeldKind.Stitch, (object)af.StitchWelds, false, true),
                    (WeldKind.Label, (object)af.LabelWelds, true, false)
                };

                foreach (var (kind, collObj, hasLabelData, hasBody) in collections)
                {
                    dynamic coll = collObj;
                    int count = (int)coll.Count;
                    for (int i = 1; i <= count; i++)
                    {
                        dynamic w = coll.Item(i);
                        globalIdx++;
                        string name = ComInterop.TryGetName(w, $"{kind} Weld {i}");
                        var (statusText, isFailed) = ReadWeldStatus((object)w, name);
                        bool suppressed = ReadBoolProperty((object)w, "Suppress", false, name);
                        string? beadBodyName = null;
                        double? beadVolMm3 = null;
                        bool? visible = null;
                        if (hasBody)
                        {
                            (beadBodyName, beadVolMm3) = TryReadAssemblyWeldBody((object)w, name);
                            dynamic? ab = TryGetProperty(w, "AssemblyBody", name);
                            if (ab is not null)
                                visible = TryReadNullableBoolProperty((object)ab, "Visible", name);
                        }

                        LabelWeldSummary? summary = hasLabelData
                            ? TryReadLabelWeldSummary((object)w, usesProperty: false, name)
                            : null;

                        results.Add(new WeldFeatureInfo(
                            globalIdx, name, kind, "Assembly", null, null,
                            statusText, isFailed, suppressed, visible,
                            beadBodyName, beadVolMm3, summary));
                    }
                }
            }
            else
            {
                // Verified SE 2026 COM invariant: Part weld collections are document-wide and mirrored
                // identically across every Model in doc.Models; enumerate Model[1] only to avoid duplicates.
                int modelCount = (int)doc.Models.Count;
                if (modelCount > 0)
                {
                    dynamic mod = doc.Models.Item(1);
                    string ownerName = ComInterop.TryGetName(mod, "Model_1");

                    var partCollections = new (WeldKind Kind, string PropName, bool HasLabelData, bool UsesLabelProp)[]
                    {
                        (WeldKind.Fillet, "PartFilletWelds", true, true),
                        (WeldKind.Groove, "PartGrooveWelds", true, true),
                        (WeldKind.Stitch, "PartStitchWelds", false, false),
                        (WeldKind.Label, "PartLabelWelds", true, false)
                    };

                    foreach (var (kind, propName, hasLabelData, usesLabelProp) in partCollections)
                    {
                        dynamic? coll = TryGetProperty(mod, propName, ownerName);
                        if (coll is null) continue;
                        int count = (int)coll.Count;
                        for (int i = 1; i <= count; i++)
                        {
                            dynamic w = coll.Item(i);
                            globalIdx++;
                            string name = ComInterop.TryGetName(w, $"{kind} Weld {i}");
                            var (statusText, isFailed) = ReadWeldStatus((object)w, name);
                            bool suppressed = ReadBoolProperty((object)w, "Suppress", false, name);

                            LabelWeldSummary? summary = hasLabelData
                                ? TryReadLabelWeldSummary((object)w, usesProperty: usesLabelProp, name)
                                : null;

                            results.Add(new WeldFeatureInfo(
                                globalIdx, name, kind, "Part", 1, ownerName,
                                statusText, isFailed, suppressed, null,
                                null, null, summary));
                        }
                    }
                }
            }

            return results;
        }, ct);

    public Task<OperationResult> ManageWeldAsync(ManageWeldRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!Enum.IsDefined(request.Action))
            throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported WeldManageAction '{request.Action}'.");
        if (request.Action != WeldManageAction.Recompute && string.IsNullOrWhiteSpace(request.WeldName))
            throw new ArgumentException($"WeldName is required for action '{request.Action}'.", nameof(request));

        return _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "ManageWeld", PartOrAssemblyDocTypes);
            bool isAsm = IsAssemblyDoc(doc);

            if (request.Action == WeldManageAction.Recompute && string.IsNullOrWhiteSpace(request.WeldName))
            {
                if (!isAsm)
                    throw new NotSupportedException(
                        "Per-weld or weld-collection Recompute is only supported on Assembly (.asm) weld features (Part weld COM objects do not expose Recompute). Use Suppress, Unsuppress, or Delete on Part welds.");

                doc.AssemblyFeatures.Recompute(0);
                var failedWelds = CollectFailedAssemblyWeldNames((object)doc);
                if (failedWelds.Count > 0)
                    return new OperationResult(
                        false,
                        $"Recomputed assembly features, but {failedWelds.Count} assembly weld(s) reported Failed status: [{string.Join(", ", failedWelds)}].");
                return new OperationResult(true, "Recomputed all assembly features and welds (0 failed welds).");
            }

            string targetName = request.WeldName!.Trim();
            var (weldObj, collObj, kind) = FindWeldByName((object)doc, isAsm, targetName);
            dynamic weld = weldObj;
            dynamic coll = collObj;
            string actualName = ComInterop.TryGetName(weld, targetName);

            switch (request.Action)
            {
                case WeldManageAction.Suppress:
                case WeldManageAction.Unsuppress:
                {
                    bool targetState = request.Action == WeldManageAction.Suppress;
                    weld.Suppress = targetState;
                    bool actualState = Convert.ToBoolean(weld.Suppress);
                    if (actualState != targetState)
                        throw new InvalidOperationException($"Weld '{actualName}' Suppress did not change to {targetState} (read back {actualState}).");
                    return new OperationResult(true, $"Set Suppress={actualState} on {kind} weld '{actualName}'.", actualName);
                }
                case WeldManageAction.Show:
                case WeldManageAction.Hide:
                {
                    if (!isAsm)
                        throw new NotSupportedException(
                            "Part weld features do not expose a Visible property in Solid Edge COM. Use Suppress/Unsuppress on Part welds or Show/Hide on Assembly welds with an AssemblyBody.");

                    dynamic? ab = TryGetProperty(weld, "AssemblyBody", actualName);
                    if (ab is null)
                        throw new NotSupportedException(
                            $"Assembly {kind} weld '{actualName}' has no active AssemblyBody to toggle visibility (e.g. LabelWeld, or suppressed/failed weld). Use Suppress/Unsuppress instead.");

                    bool targetVisible = request.Action == WeldManageAction.Show;
                    ab.Visible = targetVisible;
                    bool actualVisible = Convert.ToBoolean(ab.Visible);
                    if (actualVisible != targetVisible)
                        throw new InvalidOperationException($"Assembly weld '{actualName}' AssemblyBody.Visible did not change to {targetVisible} (read back {actualVisible}).");
                    return new OperationResult(true, $"Set AssemblyBody.Visible={actualVisible} on assembly {kind} weld '{actualName}'.", actualName);
                }
                case WeldManageAction.Recompute:
                {
                    if (!isAsm)
                        throw new NotSupportedException(
                            "Per-weld or weld-collection Recompute is only supported on Assembly (.asm) weld features (Part weld COM objects do not expose Recompute). Use Suppress, Unsuppress, or Delete on Part welds.");

                    weld.Recompute();
                    ReferenceResolver.ValidateFeatureStatus(weld, $"Assembly{kind}Weld");
                    return new OperationResult(true, $"Recomputed assembly {kind} weld '{actualName}'.", actualName);
                }
                case WeldManageAction.Delete:
                {
                    int countBefore = (int)coll.Count;
                    weld.Delete();
                    int countAfter = (int)coll.Count;
                    if (countAfter >= countBefore)
                        throw new InvalidOperationException($"Weld '{actualName}' Delete did not decrement collection count ({countBefore} -> {countAfter}).");
                    return new OperationResult(true, $"Deleted {kind} weld '{actualName}'.", actualName);
                }
                default:
                    throw new ArgumentOutOfRangeException(nameof(request));
            }
        }, ct);
    }

    // === Validation & Helper Methods ===

    private static void ValidateFaceTargetList(IReadOnlyList<WeldFaceTarget>? targets, string paramName)
    {
        if (targets is null || targets.Count == 0)
            throw new ArgumentException($"{paramName} must contain at least one face target.", paramName);

        var seen = new HashSet<(string Occ, int FaceIndex)>();
        foreach (var t in targets)
        {
            if (t is null)
                throw new ArgumentException($"{paramName} cannot contain null entries.", paramName);
            if (t.FaceIndex < 1)
                throw new ArgumentOutOfRangeException(paramName, $"FaceIndex {t.FaceIndex} must be >= 1.");
            string occKey = (t.OccurrenceName ?? string.Empty).Trim().ToUpperInvariant();
            if (!seen.Add((occKey, t.FaceIndex)))
                throw new ArgumentException($"Duplicate face target (Occurrence='{t.OccurrenceName}', FaceIndex={t.FaceIndex}) in {paramName}.", paramName);
        }
    }

    private static void ValidateEdgeTargetList(IReadOnlyList<WeldEdgeTarget>? targets, string paramName)
    {
        if (targets is null || targets.Count == 0)
            throw new ArgumentException($"{paramName} must contain at least one edge target.", paramName);

        var seen = new HashSet<(string Occ, int EdgeIndex)>();
        foreach (var t in targets)
        {
            if (t is null)
                throw new ArgumentException($"{paramName} cannot contain null entries.", paramName);
            if (t.EdgeIndex < 1)
                throw new ArgumentOutOfRangeException(paramName, $"EdgeIndex {t.EdgeIndex} must be >= 1.");
            string occKey = (t.OccurrenceName ?? string.Empty).Trim().ToUpperInvariant();
            if (!seen.Add((occKey, t.EdgeIndex)))
                throw new ArgumentException($"Duplicate edge target (Occurrence='{t.OccurrenceName}', EdgeIndex={t.EdgeIndex}) in {paramName}.", paramName);
        }
    }

    private static void ValidateLabelWeldSpec(LabelWeldSpec? spec, string paramName)
    {
        if (spec is null) return;
        if (!Enum.IsDefined(spec.TopType))
            throw new ArgumentOutOfRangeException(paramName, $"Unsupported TopType '{spec.TopType}'.");
        if (!Enum.IsDefined(spec.BottomType))
            throw new ArgumentOutOfRangeException(paramName, $"Unsupported BottomType '{spec.BottomType}'.");
        if (!Enum.IsDefined(spec.TopTreatment))
            throw new ArgumentOutOfRangeException(paramName, $"Unsupported TopTreatment '{spec.TopTreatment}'.");
        if (!Enum.IsDefined(spec.BottomTreatment))
            throw new ArgumentOutOfRangeException(paramName, $"Unsupported BottomTreatment '{spec.BottomTreatment}'.");
        if (!Enum.IsDefined(spec.Tail))
            throw new ArgumentOutOfRangeException(paramName, $"Unsupported Tail '{spec.Tail}'.");
        if (!Enum.IsDefined(spec.DashLine))
            throw new ArgumentOutOfRangeException(paramName, $"Unsupported DashLine '{spec.DashLine}'.");
        if (spec.CrossSectionAreaSqMm.HasValue && (!double.IsFinite(spec.CrossSectionAreaSqMm.Value) || spec.CrossSectionAreaSqMm.Value < 0))
            throw new ArgumentOutOfRangeException(paramName, "CrossSectionAreaSqMm must be finite and >= 0.");
    }

    private static bool IsAssemblyDoc(dynamic doc)
    {
        int docType = Convert.ToInt32(doc.Type);
        return docType is SeConstants.IgAssemblyDocument or SeConstants.IgSyncAssemblyDocument;
    }

    private static bool TryIsAssemblyDoc(dynamic doc)
    {
        try { return IsAssemblyDoc(doc); }
        catch { return false; }
    }

    private static void RequireOrderedPartMode(dynamic doc, string operation)
    {
        int mode = Convert.ToInt32(doc.ModelingMode);
        if (mode != SeConstants.SeModelingModeOrdered)
            throw new InvalidOperationException(
                $"{operation} requires Ordered modeling mode on a Part (.par) document (switch ModelingMode to Ordered before creating part welds).");
    }

    private object BuildLabelWeldData(object docObj, LabelWeldSpec spec)
    {
        dynamic doc = docObj;
        dynamic lwd = doc.LabelWeldDataCollection.Add();
        try
        {
            lwd.TopType = MapWeldSymbolType(spec.TopType, isBottom: false);
            lwd.BottomType = MapWeldSymbolType(spec.BottomType, isBottom: true);
            lwd.TopTreatmentType = MapWeldTreatment(spec.TopTreatment);
            lwd.BottomTreatmentType = MapWeldTreatment(spec.BottomTreatment);
            lwd.Tail = MapWeldTail(spec.Tail);
            lwd.DashLine = MapWeldDashLine(spec.DashLine);
            lwd.WeldInField = spec.WeldInField;
            lwd.WeldAllAround = spec.WeldAllAround;
            lwd.Symmetrical = spec.Symmetrical;
            lwd.ZSymbol = spec.ZSymbol;

            if (spec.TopNote1 is not null) lwd.TopNote1 = spec.TopNote1;
            if (spec.TopNote2 is not null) lwd.TopNote2 = spec.TopNote2;
            if (spec.TopNote3 is not null) lwd.TopNote3 = spec.TopNote3;
            if (spec.BottomNote1 is not null) lwd.BottomNote1 = spec.BottomNote1;
            if (spec.BottomNote2 is not null) lwd.BottomNote2 = spec.BottomNote2;
            if (spec.BottomNote3 is not null) lwd.BottomNote3 = spec.BottomNote3;
            if (spec.TailNote is not null) lwd.TailNote = spec.TailNote;
            if (spec.CrossSectionAreaSqMm.HasValue)
                lwd.CrossSectionArea = spec.CrossSectionAreaSqMm.Value * 1e-6;

            return (object)lwd;
        }
        catch
        {
            TryDeleteFeatureBestEffort((object)lwd, "LabelWeldData");
            throw;
        }
    }

    private LabelWeldSummary? TryReadLabelWeldSummary(object weldObj, bool usesProperty, string weldName)
    {
        try
        {
            dynamic? lwd;
            if (usesProperty)
            {
                lwd = ((dynamic)weldObj).LabelWeldData;
            }
            else
            {
                object?[] args = [ComInterop.NullDispatch];
                ComInterop.InvokeByRef(weldObj, "GetLabelWeldData", [0], _logger, args);
                lwd = args[0];
            }
            if (lwd is null) return null;

            double? areaSqMm = null;
            try
            {
                double areaM2 = Convert.ToDouble(lwd.CrossSectionArea);
                if (double.IsFinite(areaM2) && areaM2 >= 0)
                    areaSqMm = Math.Round(areaM2 * 1e6, 6);
            }
            catch (Exception ex) { _logger.LogDebug(ex, "Could not read CrossSectionArea on LabelWeldData for '{Name}'.", weldName); }

            return new LabelWeldSummary(
                FormatWeldSymbolType(Convert.ToInt32(lwd.TopType)),
                FormatWeldSymbolType(Convert.ToInt32(lwd.BottomType)),
                FormatWeldTreatment(Convert.ToInt32(lwd.TopTreatmentType)),
                FormatWeldTreatment(Convert.ToInt32(lwd.BottomTreatmentType)),
                FormatWeldTail(Convert.ToInt32(lwd.Tail)),
                FormatWeldDashLine(Convert.ToInt32(lwd.DashLine)),
                NullIfEmpty(ComInterop.SanitizeBstr((object?)lwd.TopNote1)),
                NullIfEmpty(ComInterop.SanitizeBstr((object?)lwd.TopNote2)),
                NullIfEmpty(ComInterop.SanitizeBstr((object?)lwd.TopNote3)),
                NullIfEmpty(ComInterop.SanitizeBstr((object?)lwd.BottomNote1)),
                NullIfEmpty(ComInterop.SanitizeBstr((object?)lwd.BottomNote2)),
                NullIfEmpty(ComInterop.SanitizeBstr((object?)lwd.BottomNote3)),
                NullIfEmpty(ComInterop.SanitizeBstr((object?)lwd.TailNote)),
                ReadBoolProperty(lwd, "WeldInField", false, weldName),
                ReadBoolProperty(lwd, "WeldAllAround", false, weldName),
                ReadBoolProperty(lwd, "Symmetrical", false, weldName),
                ReadBoolProperty(lwd, "ZSymbol", false, weldName),
                areaSqMm);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Could not read LabelWeldData for weld '{Name}'.", weldName);
            return null;
        }
    }

    private static string? NullIfEmpty(string s) => string.IsNullOrEmpty(s) ? null : s;

    private static (int Index, object Model) ResolveTargetPartModel(object docObj, string? bodyNameOrIndex) =>
        string.IsNullOrWhiteSpace(bodyNameOrIndex)
            ? (1, (object)ReferenceResolver.GetPrimaryModel((dynamic)docObj, requireBody: true))
            : ReferenceResolver.ResolveModelByNameOrIndex(docObj, bodyNameOrIndex, requireBody: true);

    private static object[] ResolvePartFaces(dynamic model, IReadOnlyList<WeldFaceTarget> targets, string paramName)
    {
        dynamic faces = model.Body.Faces(SeConstants.IgQueryAll);
        int count = (int)faces.Count;
        var result = new object[targets.Count];
        for (int i = 0; i < targets.Count; i++)
        {
            var t = targets[i];
            if (!string.IsNullOrWhiteSpace(t.OccurrenceName))
                throw new ArgumentException($"OccurrenceName '{t.OccurrenceName}' in {paramName} is only valid on Assembly (.asm) documents.", paramName);
            if (t.FaceIndex > count)
                throw new ArgumentOutOfRangeException(paramName, $"FaceIndex {t.FaceIndex} exceeds body face count ({count}).");
            result[i] = (object)faces.Item(t.FaceIndex);
        }
        return result;
    }

    private static object ResolveSinglePartFace(dynamic model, int faceIndex, string paramName)
    {
        dynamic faces = model.Body.Faces(SeConstants.IgQueryAll);
        int count = (int)faces.Count;
        if (faceIndex > count)
            throw new ArgumentOutOfRangeException(paramName, $"FaceIndex {faceIndex} exceeds body face count ({count}).");
        return (object)faces.Item(faceIndex);
    }

    private static object[] ResolvePartEdges(dynamic model, IReadOnlyList<WeldEdgeTarget> targets, string paramName)
    {
        dynamic edges = model.Body.Edges(SeConstants.IgQueryAll);
        int count = (int)edges.Count;
        var result = new object[targets.Count];
        for (int i = 0; i < targets.Count; i++)
        {
            var t = targets[i];
            if (!string.IsNullOrWhiteSpace(t.OccurrenceName))
                throw new ArgumentException($"OccurrenceName '{t.OccurrenceName}' in {paramName} is only valid on Assembly (.asm) documents.", paramName);
            if (t.EdgeIndex > count)
                throw new ArgumentOutOfRangeException(paramName, $"EdgeIndex {t.EdgeIndex} exceeds body edge count ({count}).");
            result[i] = (object)edges.Item(t.EdgeIndex);
        }
        return result;
    }

    private static object ResolveSinglePartEdge(dynamic model, int edgeIndex, string paramName)
    {
        dynamic edges = model.Body.Edges(SeConstants.IgQueryAll);
        int count = (int)edges.Count;
        if (edgeIndex > count)
            throw new ArgumentOutOfRangeException(paramName, $"EdgeIndex {edgeIndex} exceeds body edge count ({count}).");
        return (object)edges.Item(edgeIndex);
    }

    private static object[] ResolveAssemblyFaceReferences(dynamic assy, IReadOnlyList<WeldFaceTarget> targets, string paramName)
    {
        var result = new object[targets.Count];
        for (int i = 0; i < targets.Count; i++)
        {
            var t = targets[i];
            if (string.IsNullOrWhiteSpace(t.OccurrenceName))
                throw new ArgumentException($"OccurrenceName is required for every face target in {paramName} on Assembly (.asm) documents.", paramName);

            dynamic occ = ReferenceResolver.FindOccurrence(assy, t.OccurrenceName);
            dynamic? occDoc = occ.OccurrenceDocument;
            if (occDoc is null)
                throw new InvalidOperationException($"Occurrence '{t.OccurrenceName}' has no loaded document.");
            ReferenceResolver.RequireDocumentType(occDoc, "AddFilletWeld",
                SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument,
                SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);

            dynamic model = ReferenceResolver.GetPrimaryModel(occDoc, requireBody: true);
            dynamic faces = model.Body.Faces(SeConstants.IgQueryAll);
            int count = (int)faces.Count;
            if (t.FaceIndex > count)
                throw new ArgumentOutOfRangeException(paramName, $"FaceIndex {t.FaceIndex} exceeds face count ({count}) on occurrence '{t.OccurrenceName}'.");

            result[i] = (object)assy.CreateReference(occ, faces.Item(t.FaceIndex));
        }
        return result;
    }

    private static object[] ResolveAssemblyEdgeReferences(dynamic assy, IReadOnlyList<WeldEdgeTarget> targets, string paramName)
    {
        var result = new object[targets.Count];
        for (int i = 0; i < targets.Count; i++)
        {
            var t = targets[i];
            if (string.IsNullOrWhiteSpace(t.OccurrenceName))
                throw new ArgumentException($"OccurrenceName is required for every edge target in {paramName} on Assembly (.asm) documents.", paramName);

            dynamic occ = ReferenceResolver.FindOccurrence(assy, t.OccurrenceName);
            dynamic? occDoc = occ.OccurrenceDocument;
            if (occDoc is null)
                throw new InvalidOperationException($"Occurrence '{t.OccurrenceName}' has no loaded document.");
            ReferenceResolver.RequireDocumentType(occDoc, "AddLabelWeld",
                SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument,
                SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);

            dynamic model = ReferenceResolver.GetPrimaryModel(occDoc, requireBody: true);
            dynamic edges = model.Body.Edges(SeConstants.IgQueryAll);
            int count = (int)edges.Count;
            if (t.EdgeIndex > count)
                throw new ArgumentOutOfRangeException(paramName, $"EdgeIndex {t.EdgeIndex} exceeds edge count ({count}) on occurrence '{t.OccurrenceName}'.");

            result[i] = (object)assy.CreateReference(occ, edges.Item(t.EdgeIndex));
        }
        return result;
    }

    private dynamic? InvokeStitchWeldAdd(
        dynamic beadModel,
        List<object> edgeObjs,
        List<object> startVertices,
        int dirConst,
        StitchWeldRequest request)
    {
        int[] directions = Enumerable.Repeat(dirConst, edgeObjs.Count).ToArray();
        object?[] args =
        [
            edgeObjs.Count,
            ComInterop.ToDispatchArray(edgeObjs.ToArray()),
            ComInterop.ToDispatchArray(startVertices.ToArray()),
            ComInterop.NullDispatchArray(edgeObjs.Count),
            directions,
            MapStitchMode(request.Mode),
            MapStitchFormat(request.AnnotationFormat),
            SeConstants.MmToM(request.StartOffsetMm),
            SeConstants.MmToM(request.EndOffsetMm),
            SeConstants.MmToM(request.BeadLengthMm),
            SeConstants.MmToM(request.GapLengthMm),
            request.StyleName ?? string.Empty
        ];
        return ComInterop.InvokeByRef((object)beadModel.PartStitchWelds, "Add", [1, 2, 3, 4], _logger, args);
    }

    private static (List<object> Edges, List<object> StartVertices, List<int> IndicesUsed) ResolveExplicitStitchEdges(object beadModelObj, IReadOnlyList<int> requestedIndices)
    {
        dynamic beadModel = beadModelObj;
        dynamic edgesColl = beadModel.Body.Edges(SeConstants.IgQueryAll);
        int edgeCount = (int)edgesColl.Count;
        if (edgeCount == 0)
            throw new InvalidOperationException("Weld bead model has no edges.");

        var edges = new List<object>(requestedIndices.Count);
        var vertices = new List<object>(requestedIndices.Count);
        var indices = new List<int>(requestedIndices.Count);

        foreach (int idx in requestedIndices)
        {
            if (idx > edgeCount)
                throw new ArgumentOutOfRangeException(nameof(requestedIndices), $"EdgeIndex {idx} exceeds weld bead edge count ({edgeCount}).");
            dynamic edge = edgesColl.Item(idx);
            dynamic? sv = edge.StartVertex;
            if (sv is null)
                throw new InvalidOperationException($"Weld bead edge #{idx} has a null StartVertex and cannot be used for a stitch weld.");
            edges.Add((object)edge);
            vertices.Add((object)sv);
            indices.Add(idx);
        }
        return (edges, vertices, indices);
    }

    private static List<int> CollectAutoStitchEdgeCandidates(object beadModelObj)
    {
        dynamic beadModel = beadModelObj;
        dynamic edgesColl = beadModel.Body.Edges(SeConstants.IgQueryAll);
        int edgeCount = (int)edgesColl.Count;
        if (edgeCount == 0)
            throw new InvalidOperationException("Weld bead model has no edges.");

        var measured = new List<(int Index, double LengthMm)>();
        double maxLen = -1.0;

        for (int i = 1; i <= edgeCount; i++)
        {
            dynamic edge = edgesColl.Item(i);
            dynamic? sv;
            try { sv = edge.StartVertex; }
            catch { continue; }
            if (sv is null) continue;

            double lenMm;
            try
            {
                lenMm = MeasureEdgeLengthMm(edge);
            }
            catch
            {
                continue;
            }
            measured.Add((i, lenMm));
            if (lenMm > maxLen)
                maxLen = lenMm;
        }

        if (measured.Count == 0 || maxLen <= 0)
            throw new InvalidOperationException("Could not find any weld bead edge with a valid StartVertex for auto-selection.");

        double threshold = maxLen * 0.99;
        return measured
            .Where(m => m.LengthMm >= threshold)
            .Select(m => m.Index)
            .ToList();
    }

    private static double MeasureEdgeLengthMm(dynamic edge)
    {
        if (TopologyQueryService.TryGetExactEdgeLengthMm((object)edge, out double exactMm))
            return exactMm;

        Array startPt = Array.CreateInstance(typeof(double), 3);
        Array endPt = Array.CreateInstance(typeof(double), 3);
        edge.GetEndPoints(ref startPt, ref endPt);
        var s = TopologyQueryService.ToPoint3DMm(startPt);
        var e = TopologyQueryService.ToPoint3DMm(endPt);

        Array minPt = Array.CreateInstance(typeof(double), 3);
        Array maxPt = Array.CreateInstance(typeof(double), 3);
        try { edge.GetExactRange(ref minPt, ref maxPt); }
        catch { edge.GetRange(ref minPt, ref maxPt); }
        return TopologyQueryService.ComputeEdgeLengthMm(null, s, e, TopologyQueryService.ToPoint3DMm(minPt), TopologyQueryService.ToPoint3DMm(maxPt));
    }

    private static (int BeadModelIndex, string BeadName, double BeadVolumeMm3, int BeadEdgeCount) VerifyNewPartWeldBeadModel(
        object docObj,
        int modelCountBefore,
        string label)
    {
        dynamic doc = docObj;
        int modelCountAfter = (int)doc.Models.Count;
        if (modelCountAfter <= modelCountBefore)
            throw new InvalidOperationException($"{label} did not create a new weld bead Model (Models.Count {modelCountBefore} -> {modelCountAfter}).");

        dynamic beadModel = doc.Models.Item(modelCountAfter);
        dynamic? body = beadModel.Body;
        if (body is null)
            throw new InvalidOperationException($"{label} created weld bead Model #{modelCountAfter} with a null Parasolid Body.");

        double volMm3 = Convert.ToDouble(body.Volume) * 1e9;
        if (!double.IsFinite(volMm3) || volMm3 <= 0)
            throw new InvalidOperationException($"{label} created weld bead Model #{modelCountAfter} with non-positive volume ({volMm3:F4} mm³).");

        string beadName = ComInterop.TryGetName(beadModel, $"Model_{modelCountAfter}");
        int edgeCount = (int)body.Edges(SeConstants.IgQueryAll).Count;
        return (modelCountAfter, beadName, volMm3, edgeCount);
    }

    private (object Weld, object Collection, WeldKind Kind) FindWeldByName(object docObj, bool isAsm, string targetName)
    {
        dynamic doc = docObj;
        var matches = new List<(object Weld, object Collection, WeldKind Kind)>();
        var available = new List<string>();

        if (isAsm)
        {
            dynamic af = doc.AssemblyFeatures;
            var collections = new (WeldKind Kind, object Collection)[]
            {
                (WeldKind.Fillet, (object)af.FilletWelds),
                (WeldKind.Groove, (object)af.GrooveWelds),
                (WeldKind.Stitch, (object)af.StitchWelds),
                (WeldKind.Label, (object)af.LabelWelds)
            };

            foreach (var (kind, collObj) in collections)
            {
                dynamic coll = collObj;
                int count = (int)coll.Count;
                for (int i = 1; i <= count; i++)
                {
                    dynamic w = coll.Item(i);
                    string name = ComInterop.TryGetName(w, string.Empty);
                    if (!string.IsNullOrEmpty(name))
                        available.Add(name);
                    if (string.Equals(name, targetName, StringComparison.OrdinalIgnoreCase))
                        matches.Add(((object)w, collObj, kind));
                }
            }
        }
        else
        {
            // Verified SE 2026 COM invariant: Part weld collections are document-wide and mirrored
            // identically on every Model; search Model[1] only to avoid false ambiguity.
            int modelCount = (int)doc.Models.Count;
            if (modelCount > 0)
            {
                dynamic mod = doc.Models.Item(1);
                string ownerName = ComInterop.TryGetName(mod, "Model_1");
                var propNames = new (WeldKind Kind, string PropName)[]
                {
                    (WeldKind.Fillet, "PartFilletWelds"),
                    (WeldKind.Groove, "PartGrooveWelds"),
                    (WeldKind.Stitch, "PartStitchWelds"),
                    (WeldKind.Label, "PartLabelWelds")
                };

                foreach (var (kind, propName) in propNames)
                {
                    dynamic? coll = TryGetProperty(mod, propName, ownerName);
                    if (coll is null) continue;
                    int count = (int)coll.Count;
                    for (int i = 1; i <= count; i++)
                    {
                        dynamic w = coll.Item(i);
                        string name = ComInterop.TryGetName(w, string.Empty);
                        if (!string.IsNullOrEmpty(name))
                            available.Add(name);
                        if (string.Equals(name, targetName, StringComparison.OrdinalIgnoreCase))
                            matches.Add(((object)w, (object)coll, kind));
                    }
                }
            }
        }

        if (matches.Count > 1)
            throw new InvalidOperationException($"Weld name '{targetName}' is ambiguous ({matches.Count} matches).");
        if (matches.Count == 1)
            return matches[0];

        throw new KeyNotFoundException($"Weld '{targetName}' not found. Available welds: [{string.Join(", ", available)}].");
    }

    private int CountAssemblyWelds(object assyObj)
    {
        dynamic af = ((dynamic)assyObj).AssemblyFeatures;
        return (int)af.FilletWelds.Count
             + (int)af.GrooveWelds.Count
             + (int)af.StitchWelds.Count
             + (int)af.LabelWelds.Count;
    }

    private int CountWeldBeadAssemblyBodies(object assyObj)
    {
        dynamic bodies = ((dynamic)assyObj).AssemblyBodies;
        int total = (int)bodies.Count;
        int weldBeads = 0;
        for (int i = 1; i <= total; i++)
        {
            dynamic ab = bodies.Item(i);
            try
            {
                if (Convert.ToInt32(ab.AssemblyBodyType) == SeConstants.SeAssemblyBodyTypeWeldBead)
                    weldBeads++;
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Could not read AssemblyBodyType for body #{Index}.", i);
            }
        }
        return weldBeads;
    }

    private List<string> CollectFailedAssemblyWeldNames(object assyObj)
    {
        dynamic af = ((dynamic)assyObj).AssemblyFeatures;
        var failed = new List<string>();
        var colls = new (WeldKind Kind, object Collection)[]
        {
            (WeldKind.Fillet, (object)af.FilletWelds),
            (WeldKind.Groove, (object)af.GrooveWelds),
            (WeldKind.Stitch, (object)af.StitchWelds),
            (WeldKind.Label, (object)af.LabelWelds)
        };
        foreach (var (kind, collObj) in colls)
        {
            dynamic coll = collObj;
            int count = (int)coll.Count;
            for (int i = 1; i <= count; i++)
            {
                dynamic w = coll.Item(i);
                string name = ComInterop.TryGetName(w, $"{kind} Weld {i}");
                var (_, isFailed) = ReadWeldStatus((object)w, name);
                if (isFailed)
                    failed.Add(name);
            }
        }
        return failed;
    }

    private (string StatusText, bool IsFailed) ReadWeldStatus(object weldObj, string name)
    {
        dynamic weld = weldObj;
        try
        {
            int statusCode = Convert.ToInt32(weld.Status);
            return (SeConstants.FormatFeatureStatus(statusCode), statusCode == SeConstants.IgFeatureFailed);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not read Status on weld '{Name}'.", name);
            return ("Unknown", false);
        }
    }

    private bool ReadBoolProperty(dynamic obj, string propName, bool fallback, string label)
    {
        try
        {
            object? val = obj.GetType().InvokeMember(propName, System.Reflection.BindingFlags.GetProperty, null, obj, null);
            return val is not null ? Convert.ToBoolean(val) : fallback;
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Could not read {Prop} on '{Label}'.", propName, label);
            return fallback;
        }
    }

    private bool? TryReadNullableBoolProperty(dynamic obj, string propName, string label)
    {
        try
        {
            object? val = obj.GetType().InvokeMember(propName, System.Reflection.BindingFlags.GetProperty, null, obj, null);
            return val is not null ? Convert.ToBoolean(val) : null;
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Could not read {Prop} on '{Label}'.", propName, label);
            return null;
        }
    }

    private dynamic? TryGetProperty(dynamic obj, string propName, string label)
    {
        try
        {
            return obj.GetType().InvokeMember(propName, System.Reflection.BindingFlags.GetProperty, null, obj, null);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Could not read property {Prop} on '{Label}'.", propName, label);
            return null;
        }
    }

    private (string? Name, double? VolumeMm3) TryReadAssemblyWeldBody(object weldObj, string weldName)
    {
        dynamic weld = weldObj;
        try
        {
            dynamic? ab = weld.AssemblyBody;
            if (ab is null) return (null, null);
            string bodyName = ComInterop.TryGetName(ab, string.Empty);
            double? volMm3 = null;
            dynamic? body = ab.Body;
            if (body is not null)
                volMm3 = Math.Round(Convert.ToDouble(body.Volume) * 1e9, 4);
            return (NullIfEmpty(bodyName), volMm3);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Could not read AssemblyBody on weld '{Name}'.", weldName);
            return (null, null);
        }
    }

    private static int MapFilletSetback(FilletWeldSetbackType type) => type switch
    {
        FilletWeldSetbackType.EqualSetback => SeConstants.SeFilletWeldEqualSetback,
        FilletWeldSetbackType.UnequalSetback => SeConstants.SeFilletWeldUnequalSetback,
        FilletWeldSetbackType.Thickness => SeConstants.SeFilletWeldThickness,
        _ => throw new ArgumentOutOfRangeException(nameof(type))
    };

    private static int MapGrooveCap(GrooveWeldCapMethod cap) => cap switch
    {
        GrooveWeldCapMethod.Project => SeConstants.IgWeldGrooveCapProject,
        GrooveWeldCapMethod.Surface => SeConstants.IgWeldGrooveCapSurface,
        GrooveWeldCapMethod.SameAsTop => SeConstants.IgWeldGrooveCapSameAsTop,
        _ => throw new ArgumentOutOfRangeException(nameof(cap))
    };

    private static int MapStitchMode(StitchWeldMode mode) => mode switch
    {
        StitchWeldMode.StitchOnly => SeConstants.SeStitchOnly,
        StitchWeldMode.StitchPlusOffsets => SeConstants.SeStitchPlusOffsets,
        StitchWeldMode.OffsetsOnly => SeConstants.SeOffsetsOnly,
        _ => throw new ArgumentOutOfRangeException(nameof(mode))
    };

    private static int MapStitchFormat(StitchWeldFormat format) => format switch
    {
        StitchWeldFormat.LengthPitch => SeConstants.SeStitchLengthPitch,
        StitchWeldFormat.NxL => SeConstants.SeStitchNxL,
        StitchWeldFormat.NxL_E => SeConstants.SeStitchNxL_E,
        _ => throw new ArgumentOutOfRangeException(nameof(format))
    };

    private static int MapWeldTail(WeldTailType tail) => tail switch
    {
        WeldTailType.None => SeConstants.IgDimWeldTailNone,
        WeldTailType.Open => SeConstants.IgDimWeldTailOpen,
        WeldTailType.Closed => SeConstants.IgDimWeldTailClosed,
        _ => throw new ArgumentOutOfRangeException(nameof(tail))
    };

    private static int MapWeldDashLine(WeldDashLineType dash) => dash switch
    {
        WeldDashLineType.None => SeConstants.IgDimWeldDashLineNone,
        WeldDashLineType.Above => SeConstants.IgDimWeldDashLineAbove,
        WeldDashLineType.Below => SeConstants.IgDimWeldDashLineBelow,
        _ => throw new ArgumentOutOfRangeException(nameof(dash))
    };

    private static int MapWeldTreatment(WeldSurfaceTreatment treatment) => treatment switch
    {
        WeldSurfaceTreatment.None => SeConstants.IgDimWeldTreatmentNone,
        WeldSurfaceTreatment.Flush => SeConstants.IgDimWeldTreatmentFlush,
        WeldSurfaceTreatment.Concave => SeConstants.IgDimWeldTreatmentConcave,
        WeldSurfaceTreatment.Convex => SeConstants.IgDimWeldTreatmentConvex,
        WeldSurfaceTreatment.SmoothBlend => SeConstants.IgDimWeldTreatmentSmoothBlend,
        WeldSurfaceTreatment.PermanentBacking => SeConstants.IgDimWeldTreatmentPermBacking,
        WeldSurfaceTreatment.RemovableBacking => SeConstants.IgDimWeldTreatmentRemBacking,
        _ => throw new ArgumentOutOfRangeException(nameof(treatment))
    };

    private static string FormatWeldSymbolType(int code) => code switch
    {
        SeConstants.IgDimWeldTypeNone => nameof(WeldSymbolType.None),
        SeConstants.IgDimWeldTopFillet or SeConstants.IgDimWeldBottomFillet => nameof(WeldSymbolType.Fillet),
        SeConstants.IgDimWeldTopSpot or SeConstants.IgDimWeldBottomSpot => nameof(WeldSymbolType.Spot),
        SeConstants.IgDimWeldTopSeam or SeConstants.IgDimWeldBottomSeam => nameof(WeldSymbolType.Seam),
        SeConstants.IgDimWeldTopBevel or SeConstants.IgDimWeldBottomBevel => nameof(WeldSymbolType.Bevel),
        SeConstants.IgDimWeldTopVGroove or SeConstants.IgDimWeldBottomVGroove => nameof(WeldSymbolType.VGroove),
        SeConstants.IgDimWeldTopSlot or SeConstants.IgDimWeldBottomSlot => nameof(WeldSymbolType.Slot),
        SeConstants.IgDimWeldTopSquare or SeConstants.IgDimWeldBottomSquare => nameof(WeldSymbolType.Square),
        SeConstants.IgDimWeldTopUGroove or SeConstants.IgDimWeldBottomUGroove => nameof(WeldSymbolType.UGroove),
        SeConstants.IgDimWeldTopFlangeEdge or SeConstants.IgDimWeldBottomFlangeEdge => nameof(WeldSymbolType.FlangeEdge),
        SeConstants.IgDimWeldTopFlangeCorner or SeConstants.IgDimWeldBottomFlangeCorner => nameof(WeldSymbolType.FlangeCorner),
        SeConstants.IgDimWeldTopBacking or SeConstants.IgDimWeldBottomBacking => nameof(WeldSymbolType.Backing),
        SeConstants.IgDimWeldTopJGroove or SeConstants.IgDimWeldBottomJGroove => nameof(WeldSymbolType.JGroove),
        SeConstants.IgDimWeldTopFlareV or SeConstants.IgDimWeldBottomFlareV => nameof(WeldSymbolType.FlareV),
        SeConstants.IgDimWeldTopFlareBevel or SeConstants.IgDimWeldBottomFlareBevel => nameof(WeldSymbolType.FlareBevel),
        _ => $"Unknown({code})"
    };

    private static string FormatWeldTreatment(int code) => code switch
    {
        SeConstants.IgDimWeldTreatmentNone => nameof(WeldSurfaceTreatment.None),
        SeConstants.IgDimWeldTreatmentFlush => nameof(WeldSurfaceTreatment.Flush),
        SeConstants.IgDimWeldTreatmentConcave => nameof(WeldSurfaceTreatment.Concave),
        SeConstants.IgDimWeldTreatmentConvex => nameof(WeldSurfaceTreatment.Convex),
        SeConstants.IgDimWeldTreatmentSmoothBlend => nameof(WeldSurfaceTreatment.SmoothBlend),
        SeConstants.IgDimWeldTreatmentPermBacking => nameof(WeldSurfaceTreatment.PermanentBacking),
        SeConstants.IgDimWeldTreatmentRemBacking => nameof(WeldSurfaceTreatment.RemovableBacking),
        _ => $"Unknown({code})"
    };

    private static string FormatWeldTail(int code) => code switch
    {
        SeConstants.IgDimWeldTailNone => nameof(WeldTailType.None),
        SeConstants.IgDimWeldTailOpen => nameof(WeldTailType.Open),
        SeConstants.IgDimWeldTailClosed => nameof(WeldTailType.Closed),
        _ => $"Unknown({code})"
    };

    private static string FormatWeldDashLine(int code) => code switch
    {
        SeConstants.IgDimWeldDashLineNone => nameof(WeldDashLineType.None),
        SeConstants.IgDimWeldDashLineAbove => nameof(WeldDashLineType.Above),
        SeConstants.IgDimWeldDashLineBelow => nameof(WeldDashLineType.Below),
        _ => $"Unknown({code})"
    };
}
