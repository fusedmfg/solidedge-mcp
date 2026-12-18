using CadMcp.Core.Models;
using CadMcp.SolidEdge.Interop;
using CadMcp.SolidEdge.Resolution;
using Microsoft.Extensions.Logging;

namespace CadMcp.SolidEdge;

public sealed partial class SolidEdgeBackend
{
    // === Tier 6 (#27): 3D PMI & Model-Based Definition (MBD) Authoring ===

    public Task<OperationResult> AddPmiLinearDimensionAsync(PmiLinearDimensionRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (request is null)
                throw new ArgumentNullException(nameof(request));
            if (request.EdgeIndex < 1)
                throw new ArgumentOutOfRangeException(nameof(request), "EdgeIndex must be >= 1.");
            if (!double.IsFinite(request.PlaneOffsetMm))
                throw new ArgumentOutOfRangeException(nameof(request), "PlaneOffsetMm must be a finite number.");

            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "AddPmiLinearDimension",
                SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument,
                SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);

            var (edge, sp, ep, _) = ResolvePrimaryBodyEdgePoints((object)doc, request.EdgeIndex);
            double edgeSpanM = Math.Sqrt(
                (ep[0] - sp[0]) * (ep[0] - sp[0]) +
                (ep[1] - sp[1]) * (ep[1] - sp[1]) +
                (ep[2] - sp[2]) * (ep[2] - sp[2]));
            if (edgeSpanM < 1e-6)
                throw new InvalidOperationException($"Edge #{request.EdgeIndex} has coincident start and end vertices (closed edge) and cannot be measured with a 2-keypoint 3D PMI linear dimension.");
            dynamic refPlane = ReferenceResolver.ResolveRefPlane(doc, request.Plane, request.PlaneOffsetMm);

            dynamic pmi = doc.PMI;
            pmi.Show = true;
            pmi.ShowDimensions = true;
            int beforeCount = (int)pmi.Dimensions.Count;

            dynamic dimData = pmi.Dimensions.DimInitData;
            dimData.ClearCreationData();
            dimData.SetType(SeConstants.IgDimTypeLinear);
            dimData.SetAxisMode(SeConstants.IgDimAxisModeDefault);
            dimData.SetPlane(refPlane);
            dimData.SetNumberOfParents(2);
            dimData.SetParentByIndex(0, edge, true, false, false, false, sp[0], sp[1], sp[2]);
            dimData.SetParentByIndex(1, edge, true, false, false, false, ep[0], ep[1], ep[2]);

            dynamic? dim = pmi.Dimensions.AddDimension(dimData);
            if (dim is null)
                throw new InvalidOperationException($"Solid Edge PMI.Dimensions.AddDimension returned null for edge #{request.EdgeIndex} (ensure edge lies parallel to the PMI plane).");

            try
            {
                int afterCount = (int)pmi.Dimensions.Count;
                if (afterCount <= beforeCount)
                    throw new InvalidOperationException($"PMI.Dimensions.AddDimension did not add a 3D dimension (count remained {afterCount}).");

                double valueMm = Math.Round(SeConstants.MToMm(Convert.ToDouble(dim.Value)), 4);
                if (!double.IsFinite(valueMm) || valueMm <= 0)
                    throw new InvalidOperationException($"3D PMI linear dimension read-back value is invalid ({valueMm} mm).");

                return new OperationResult(
                    true,
                    $"Added 3D PMI linear dimension ({valueMm:F3} mm) on edge #{request.EdgeIndex}.",
                    ComInterop.TryGetName(dim, $"PMIDim_{afterCount}"),
                    new { DimensionIndex = afterCount, EdgeIndex = request.EdgeIndex, ValueMm = valueMm });
            }
            catch
            {
                try { dim.Delete(); }
                catch (Exception delEx) { _logger.LogWarning(delEx, "Could not delete partial 3D PMI dimension after failure."); }
                throw;
            }
        }, ct);

    public Task<OperationResult> AddPmiFeatureControlFrameAsync(PmiFeatureControlFrameRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (request is null)
                throw new ArgumentNullException(nameof(request));
            if (request.EdgeIndex < 1)
                throw new ArgumentOutOfRangeException(nameof(request), "EdgeIndex must be >= 1.");
            if (string.IsNullOrWhiteSpace(request.PrimaryFrame))
                throw new ArgumentException("PrimaryFrame cannot be empty.", nameof(request));
            if (!double.IsFinite(request.PlaneOffsetMm))
                throw new ArgumentOutOfRangeException(nameof(request), "PlaneOffsetMm must be a finite number.");

            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "AddPmiFeatureControlFrame",
                SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument,
                SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);

            var (edge, _, _, mid) = ResolvePrimaryBodyEdgePoints((object)doc, request.EdgeIndex);
            dynamic refPlane = ReferenceResolver.ResolveRefPlane(doc, request.Plane, request.PlaneOffsetMm);

            dynamic pmi = doc.PMI;
            pmi.Show = true;
            pmi.ShowAnnotations = true;
            int beforeCount = (int)pmi.FeatureControlFrames.Count;

            dynamic aid = pmi.FeatureControlFrames.AnnotInitData;
            aid.ClearCreationData();
            aid.SetPlane(refPlane);
            aid.SetTerminatorElementEx(edge, false, mid[0], mid[1], mid[2]);

            dynamic? fcf = pmi.FeatureControlFrames.AddFeatureControlFrame(aid);
            if (fcf is null)
                throw new InvalidOperationException("Solid Edge PMI.FeatureControlFrames.AddFeatureControlFrame returned null.");

            try
            {
                string primary = request.PrimaryFrame.Trim();
                fcf.PrimaryFrame = primary;
                if (!string.IsNullOrWhiteSpace(request.SecondaryFrame))
                    fcf.SecondaryFrame = request.SecondaryFrame.Trim();

                int afterCount = (int)pmi.FeatureControlFrames.Count;
                if (afterCount <= beforeCount)
                    throw new InvalidOperationException($"PMI.FeatureControlFrames did not add a 3D FCF (count remained {afterCount}).");

                string actualPrimary = ComInterop.SanitizeBstr((string?)fcf.PrimaryFrame);
                if (string.IsNullOrWhiteSpace(actualPrimary))
                    throw new InvalidOperationException("3D PMI FeatureControlFrame PrimaryFrame read-back was empty.");

                return new OperationResult(
                    true,
                    $"Added 3D PMI Feature Control Frame '{actualPrimary}' on edge #{request.EdgeIndex}.",
                    $"PMI_FCF_{afterCount}",
                    new { FrameIndex = afterCount, EdgeIndex = request.EdgeIndex, PrimaryFrame = actualPrimary });
            }
            catch
            {
                try { fcf.Delete(); } catch { }
                throw;
            }
        }, ct);

    public Task<OperationResult> AddPmiDatumFrameAsync(PmiDatumFrameRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (request is null)
                throw new ArgumentNullException(nameof(request));
            if (request.EdgeIndex < 1)
                throw new ArgumentOutOfRangeException(nameof(request), "EdgeIndex must be >= 1.");
            if (string.IsNullOrWhiteSpace(request.DatumText))
                throw new ArgumentException("DatumText cannot be empty.", nameof(request));
            if (!double.IsFinite(request.PlaneOffsetMm))
                throw new ArgumentOutOfRangeException(nameof(request), "PlaneOffsetMm must be a finite number.");

            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "AddPmiDatumFrame",
                SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument,
                SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);

            var (edge, _, _, mid) = ResolvePrimaryBodyEdgePoints((object)doc, request.EdgeIndex);
            dynamic refPlane = ReferenceResolver.ResolveRefPlane(doc, request.Plane, request.PlaneOffsetMm);

            dynamic pmi = doc.PMI;
            pmi.Show = true;
            pmi.ShowAnnotations = true;
            int beforeCount = (int)pmi.DatumFrames.Count;

            dynamic aid = pmi.DatumFrames.AnnotInitData;
            aid.ClearCreationData();
            aid.SetPlane(refPlane);
            aid.SetTerminatorElementEx(edge, false, mid[0], mid[1], mid[2]);

            dynamic? df = pmi.DatumFrames.AddDatumFrame(aid);
            if (df is null)
                throw new InvalidOperationException("Solid Edge PMI.DatumFrames.AddDatumFrame returned null.");

            try
            {
                string datum = request.DatumText.Trim();
                df.Datum = datum;

                int afterCount = (int)pmi.DatumFrames.Count;
                if (afterCount <= beforeCount)
                    throw new InvalidOperationException($"PMI.DatumFrames did not add a 3D datum frame (count remained {afterCount}).");

                string actualDatum = ComInterop.SanitizeBstr((string?)df.Datum);
                if (!string.Equals(actualDatum, datum, StringComparison.Ordinal))
                    throw new InvalidOperationException($"3D PMI DatumFrame read-back mismatch: expected '{datum}', got '{actualDatum}'.");

                return new OperationResult(
                    true,
                    $"Added 3D PMI Datum Frame '{actualDatum}' on edge #{request.EdgeIndex}.",
                    $"PMI_Datum_{afterCount}",
                    new { DatumFrameIndex = afterCount, EdgeIndex = request.EdgeIndex, Datum = actualDatum });
            }
            catch
            {
                try { df.Delete(); } catch { }
                throw;
            }
        }, ct);

    public Task<OperationResult> AddPmiCalloutAsync(PmiCalloutRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (request is null)
                throw new ArgumentNullException(nameof(request));
            if (request.EdgeIndex < 1)
                throw new ArgumentOutOfRangeException(nameof(request), "EdgeIndex must be >= 1.");
            if (string.IsNullOrWhiteSpace(request.Text))
                throw new ArgumentException("Callout text cannot be empty.", nameof(request));
            if (!double.IsFinite(request.PlaneOffsetMm))
                throw new ArgumentOutOfRangeException(nameof(request), "PlaneOffsetMm must be a finite number.");

            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "AddPmiCallout",
                SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument,
                SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);

            var (edge, _, _, mid) = ResolvePrimaryBodyEdgePoints((object)doc, request.EdgeIndex);
            dynamic refPlane = ReferenceResolver.ResolveRefPlane(doc, request.Plane, request.PlaneOffsetMm);

            dynamic pmi = doc.PMI;
            pmi.Show = true;
            pmi.ShowAnnotations = true;
            int beforeCount = (int)pmi.Balloons.Count;

            dynamic aid = pmi.Balloons.AnnotInitData;
            aid.ClearCreationData();
            aid.SetPlane(refPlane);
            aid.SetTerminatorElementEx(edge, false, mid[0], mid[1], mid[2]);

            dynamic? bl = pmi.Balloons.AddBalloon(aid);
            if (bl is null)
                throw new InvalidOperationException("Solid Edge PMI.Balloons.AddBalloon returned null.");

            try
            {
                string text = request.Text.Trim();
                bl.Callout = request.IsCallout ? 1 : 0;
                bl.BalloonText = text;

                int afterCount = (int)pmi.Balloons.Count;
                if (afterCount <= beforeCount)
                    throw new InvalidOperationException($"PMI.Balloons did not add a 3D callout (count remained {afterCount}).");

                string actualText = ComInterop.SanitizeBstr((string?)bl.BalloonText);
                if (string.IsNullOrWhiteSpace(actualText))
                    throw new InvalidOperationException("3D PMI Callout text read-back was empty.");

                return new OperationResult(
                    true,
                    $"Added 3D PMI {(request.IsCallout ? "callout" : "balloon")} '{actualText}' on edge #{request.EdgeIndex}.",
                    $"PMI_Callout_{afterCount}",
                    new { CalloutIndex = afterCount, EdgeIndex = request.EdgeIndex, Text = actualText });
            }
            catch
            {
                try { bl.Delete(); } catch { }
                throw;
            }
        }, ct);

    public Task<OperationResult> AddPmiSurfaceFinishAsync(PmiSurfaceFinishRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (request is null)
                throw new ArgumentNullException(nameof(request));
            if (request.EdgeIndex < 1)
                throw new ArgumentOutOfRangeException(nameof(request), "EdgeIndex must be >= 1.");
            if (string.IsNullOrWhiteSpace(request.RoughnessValue))
                throw new ArgumentException("RoughnessValue cannot be empty.", nameof(request));
            if (!Enum.IsDefined(request.SymbolType))
                throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported SurfaceFinishType '{request.SymbolType}'.");
            if (!Enum.IsDefined(request.LaySymbol))
                throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported SurfaceLayType '{request.LaySymbol}'.");
            if (!double.IsFinite(request.PlaneOffsetMm))
                throw new ArgumentOutOfRangeException(nameof(request), "PlaneOffsetMm must be a finite number.");

            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "AddPmiSurfaceFinish",
                SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument,
                SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);

            var (edge, _, _, mid) = ResolvePrimaryBodyEdgePoints((object)doc, request.EdgeIndex);
            dynamic refPlane = ReferenceResolver.ResolveRefPlane(doc, request.Plane, request.PlaneOffsetMm);

            dynamic pmi = doc.PMI;
            pmi.Show = true;
            pmi.ShowAnnotations = true;
            int beforeCount = (int)pmi.SurfaceFinishSymbols.Count;

            dynamic aid = pmi.SurfaceFinishSymbols.AnnotInitData;
            aid.ClearCreationData();
            aid.SetPlane(refPlane);
            aid.SetTerminatorElementEx(edge, false, mid[0], mid[1], mid[2]);

            dynamic? sfs = pmi.SurfaceFinishSymbols.AddSurfaceFinishSymbol(aid);
            if (sfs is null)
                throw new InvalidOperationException("Solid Edge PMI.SurfaceFinishSymbols.AddSurfaceFinishSymbol returned null.");

            try
            {
                string roughness = request.RoughnessValue.Trim();
                sfs.SurfaceFinishSymbol = request.SymbolType switch
                {
                    SurfaceFinishType.Basic => SeConstants.IgDimSurfaceFinishBasic,
                    SurfaceFinishType.Machined => SeConstants.IgDimSurfaceFinishMachined,
                    SurfaceFinishType.NoMaterialRemoval => SeConstants.IgDimSurfaceFinishNoMaterialRemoval,
                    _ => throw new ArgumentOutOfRangeException(nameof(request))
                };
                sfs.RoughnessValue = roughness;
                sfs.SurfaceLaySymbol = request.LaySymbol switch
                {
                    SurfaceLayType.None => SeConstants.IgDimSurfaceFinishLayNone,
                    SurfaceLayType.Perpendicular => SeConstants.IgDimSurfaceFinishLayPerpendicular,
                    SurfaceLayType.Parallel => SeConstants.IgDimSurfaceFinishLayHzParallel,
                    SurfaceLayType.Crossed => SeConstants.IgDimSurfaceFinishLayCrossed,
                    SurfaceLayType.Circular => SeConstants.IgDimSurfaceFinishLayCircular,
                    SurfaceLayType.Radial => SeConstants.IgDimSurfaceFinishLayRadial,
                    SurfaceLayType.Particulate => SeConstants.IgDimSurfaceFinishLayParticulate,
                    SurfaceLayType.Multi => SeConstants.IgDimSurfaceFinishLayMulti,
                    _ => throw new ArgumentOutOfRangeException(nameof(request))
                };
                if (!string.IsNullOrWhiteSpace(request.ProductionMethod))
                    sfs.ProductionMethod = request.ProductionMethod.Trim();

                int afterCount = (int)pmi.SurfaceFinishSymbols.Count;
                if (afterCount <= beforeCount)
                    throw new InvalidOperationException($"PMI.SurfaceFinishSymbols did not add a 3D symbol (count remained {afterCount}).");

                string actualRoughness = ComInterop.SanitizeBstr((string?)sfs.RoughnessValue);
                if (!string.Equals(actualRoughness, roughness, StringComparison.Ordinal))
                    throw new InvalidOperationException($"3D PMI SurfaceFinish RoughnessValue read-back mismatch: expected '{roughness}', got '{actualRoughness}'.");

                return new OperationResult(
                    true,
                    $"Added 3D PMI {request.SymbolType} surface finish ('{actualRoughness}') on edge #{request.EdgeIndex}.",
                    $"PMI_SurfaceFinish_{afterCount}",
                    new { SymbolIndex = afterCount, EdgeIndex = request.EdgeIndex, RoughnessValue = actualRoughness });
            }
            catch
            {
                try { sfs.Delete(); } catch { }
                throw;
            }
        }, ct);

    public Task<OperationResult> AddPmiWeldSymbolAsync(PmiWeldSymbolRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (request is null)
                throw new ArgumentNullException(nameof(request));
            if (request.EdgeIndex < 1)
                throw new ArgumentOutOfRangeException(nameof(request), "EdgeIndex must be >= 1.");
            if (!Enum.IsDefined(request.TopType) || !Enum.IsDefined(request.BottomType))
                throw new ArgumentOutOfRangeException(nameof(request), "Unsupported WeldSymbolType.");
            if (!double.IsFinite(request.PlaneOffsetMm))
                throw new ArgumentOutOfRangeException(nameof(request), "PlaneOffsetMm must be a finite number.");

            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "AddPmiWeldSymbol",
                SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument,
                SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);

            var (edge, _, _, mid) = ResolvePrimaryBodyEdgePoints((object)doc, request.EdgeIndex);
            dynamic refPlane = ReferenceResolver.ResolveRefPlane(doc, request.Plane, request.PlaneOffsetMm);

            dynamic pmi = doc.PMI;
            pmi.Show = true;
            pmi.ShowAnnotations = true;
            int beforeCount = (int)pmi.WeldSymbols.Count;

            dynamic aid = pmi.WeldSymbols.AnnotInitData;
            aid.ClearCreationData();
            aid.SetPlane(refPlane);
            aid.SetTerminatorElementEx(edge, false, mid[0], mid[1], mid[2]);

            dynamic? ws = pmi.WeldSymbols.AddWeldSymbol(aid);
            if (ws is null)
                throw new InvalidOperationException("Solid Edge PMI.WeldSymbols.AddWeldSymbol returned null.");

            try
            {
                int topConst = MapWeldSymbolType(request.TopType, isBottom: false);
                int botConst = MapWeldSymbolType(request.BottomType, isBottom: true);
                ws.TopType = topConst;
                ws.BottomType = botConst;
                if (!string.IsNullOrWhiteSpace(request.TopNote))
                    ws.TopNote1 = request.TopNote.Trim();
                if (!string.IsNullOrWhiteSpace(request.BottomNote))
                    ws.BottomNote1 = request.BottomNote.Trim();
                if (!string.IsNullOrWhiteSpace(request.TailNote))
                    ws.TailNote = request.TailNote.Trim();
                ws.WeldAllAround = request.WeldAllAround;
                ws.WeldInField = request.WeldInField;

                int afterCount = (int)pmi.WeldSymbols.Count;
                if (afterCount <= beforeCount)
                    throw new InvalidOperationException($"PMI.WeldSymbols did not add a 3D weld symbol (count remained {afterCount}).");

                string? actualTopNote = !string.IsNullOrWhiteSpace(request.TopNote) ? ComInterop.SanitizeBstr((object?)ws.TopNote1) : null;
                string? actualBottomNote = !string.IsNullOrWhiteSpace(request.BottomNote) ? ComInterop.SanitizeBstr((object?)ws.BottomNote1) : null;
                string? actualTailNote = !string.IsNullOrWhiteSpace(request.TailNote) ? ComInterop.SanitizeBstr((object?)ws.TailNote) : null;
                bool actualAllAround = (bool)ws.WeldAllAround;
                bool actualField = (bool)ws.WeldInField;
                return new OperationResult(
                    true,
                    $"Added 3D PMI weld symbol (Top={request.TopType}, Bottom={request.BottomType}) on edge #{request.EdgeIndex}.",
                    $"PMI_Weld_{afterCount}",
                    new
                    {
                        SymbolIndex = afterCount,
                        EdgeIndex = request.EdgeIndex,
                        TopType = request.TopType.ToString(),
                        BottomType = request.BottomType.ToString(),
                        TopNote = actualTopNote,
                        BottomNote = actualBottomNote,
                        TailNote = actualTailNote,
                        WeldAllAround = actualAllAround,
                        WeldInField = actualField
                    });
            }
            catch
            {
                try { ws.Delete(); } catch { }
                throw;
            }
        }, ct);

    private static (object Edge, double[] StartM, double[] EndM, double[] MidM) ResolvePrimaryBodyEdgePoints(object docObj, int edgeIndex)
    {
        dynamic doc = docObj;
        dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);
        dynamic edges = model.Body.Edges(SeConstants.IgQueryAll);
        int edgeCount = (int)edges.Count;
        if (edgeIndex < 1 || edgeIndex > edgeCount)
            throw new ArgumentOutOfRangeException(nameof(edgeIndex), $"Edge index {edgeIndex} is out of range (1..{edgeCount}).");

        dynamic edge = edges.Item(edgeIndex);
        dynamic? startV = edge.StartVertex;
        dynamic? endV = edge.EndVertex;
        if (startV is null || endV is null)
            throw new InvalidOperationException($"Edge #{edgeIndex} has no start/end vertices (e.g. a closed periodic curve) and cannot supply 3D PMI endpoint coordinates.");
        Array spArr = new double[3];
        Array epArr = new double[3];
        startV.GetPointData(ref spArr);
        endV.GetPointData(ref epArr);
        double[] sp = [(double)spArr.GetValue(0)!, (double)spArr.GetValue(1)!, (double)spArr.GetValue(2)!];
        double[] ep = [(double)epArr.GetValue(0)!, (double)epArr.GetValue(1)!, (double)epArr.GetValue(2)!];
        double[] mid = [(sp[0] + ep[0]) * 0.5, (sp[1] + ep[1]) * 0.5, (sp[2] + ep[2]) * 0.5];
        return ((object)edge, sp, ep, mid);
    }
}
