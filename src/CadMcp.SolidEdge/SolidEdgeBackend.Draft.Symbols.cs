using CadMcp.Core.Models;
using CadMcp.SolidEdge.Interop;
using CadMcp.SolidEdge.Resolution;
using Microsoft.Extensions.Logging;

namespace CadMcp.SolidEdge;

public sealed partial class SolidEdgeBackend
{
    // === Tier 6 (#3): Draft Engineering Symbols & Specialized Tables ===

    public Task<OperationResult> AddWeldSymbolAsync(WeldSymbolRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (request is null)
                throw new ArgumentNullException(nameof(request));
            if (!double.IsFinite(request.OriginXMm) || !double.IsFinite(request.OriginYMm))
                throw new ArgumentOutOfRangeException(nameof(request), "Origin coordinates must be finite numbers.");
            if (!Enum.IsDefined(request.TopType))
                throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported WeldSymbolType '{request.TopType}'.");
            if (!Enum.IsDefined(request.BottomType))
                throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported WeldSymbolType '{request.BottomType}'.");

            dynamic draft = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(draft, "AddWeldSymbol", SeConstants.IgDraftDocument);
            dynamic sheet = draft.ActiveSheet;
            int beforeCount = (int)sheet.WeldSymbols.Count;

            dynamic? ws = sheet.WeldSymbols.Add(SeConstants.MmToM(request.OriginXMm), SeConstants.MmToM(request.OriginYMm), 0.0);
            if (ws is null)
                throw new InvalidOperationException("Solid Edge WeldSymbols.Add returned null.");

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

                int afterCount = (int)sheet.WeldSymbols.Count;
                if (afterCount <= beforeCount)
                    throw new InvalidOperationException($"WeldSymbols.Add did not add a weld symbol (count remained {afterCount}).");

                string? actualTopNote = !string.IsNullOrWhiteSpace(request.TopNote) ? ComInterop.SanitizeBstr((object?)ws.TopNote1) : null;
                string? actualBottomNote = !string.IsNullOrWhiteSpace(request.BottomNote) ? ComInterop.SanitizeBstr((object?)ws.BottomNote1) : null;
                string? actualTailNote = !string.IsNullOrWhiteSpace(request.TailNote) ? ComInterop.SanitizeBstr((object?)ws.TailNote) : null;
                bool actualAllAround = (bool)ws.WeldAllAround;
                bool actualField = (bool)ws.WeldInField;

                return new OperationResult(
                    true,
                    $"Added weld symbol (Top={request.TopType}, Bottom={request.BottomType}, AllAround={actualAllAround}, Field={actualField}) at ({request.OriginXMm:F1}, {request.OriginYMm:F1}) mm.",
                    $"WeldSymbol_{afterCount}",
                    new
                    {
                        SymbolIndex = afterCount,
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
                try { ws.Delete(); }
                catch (Exception delEx) { _logger.LogWarning(delEx, "Could not delete partial WeldSymbol after failure."); }
                throw;
            }
        }, ct);

    public Task<OperationResult> AddDatumTargetAsync(DatumTargetRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (request is null)
                throw new ArgumentNullException(nameof(request));
            if (string.IsNullOrWhiteSpace(request.DatumReference))
                throw new ArgumentException("DatumReference cannot be empty.", nameof(request));
            if (!double.IsFinite(request.OriginXMm) || !double.IsFinite(request.OriginYMm))
                throw new ArgumentOutOfRangeException(nameof(request), "Origin coordinates must be finite numbers.");
            if (!Enum.IsDefined(request.TargetType))
                throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported DatumTargetType '{request.TargetType}'.");

            dynamic draft = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(draft, "AddDatumTarget", SeConstants.IgDraftDocument);
            dynamic sheet = draft.ActiveSheet;
            int beforeCount = (int)sheet.DatumTargets.Count;

            dynamic? dt = sheet.DatumTargets.Add(SeConstants.MmToM(request.OriginXMm), SeConstants.MmToM(request.OriginYMm), 0.0);
            if (dt is null)
                throw new InvalidOperationException("Solid Edge DatumTargets.Add returned null.");

            try
            {
                int typeConst = request.TargetType switch
                {
                    DatumTargetType.Regular => SeConstants.IgDimDatumTargetRegular,
                    DatumTargetType.Movable => SeConstants.IgDimDatumTargetMovable,
                    DatumTargetType.AlignedMovable => SeConstants.IgDimDatumTargetAlignedMovable,
                    _ => throw new ArgumentOutOfRangeException(nameof(request))
                };
                string datumRef = request.DatumReference.Trim();
                dt.DatumTargetType = typeConst;
                dt.DatumReference = datumRef;
                if (!string.IsNullOrWhiteSpace(request.DatumNumber))
                    dt.DatumNumber = request.DatumNumber.Trim();
                if (!string.IsNullOrWhiteSpace(request.DatumAreaSize))
                {
                    dt.DatumAreaSize = request.DatumAreaSize.Trim();
                    dt.DatumAreaSizeDisplay = true;
                }

                int afterCount = (int)sheet.DatumTargets.Count;
                if (afterCount <= beforeCount)
                    throw new InvalidOperationException($"DatumTargets.Add did not add a datum target (count remained {afterCount}).");

                string actualRef = ComInterop.SanitizeBstr((string?)dt.DatumReference);
                if (!string.Equals(actualRef, datumRef, StringComparison.Ordinal))
                    throw new InvalidOperationException($"DatumTarget DatumReference read-back mismatch: expected '{datumRef}', got '{actualRef}'.");

                string actualNum = ComInterop.SanitizeBstr((object?)dt.DatumNumber);
                string actualArea = ComInterop.SanitizeBstr((object?)dt.DatumAreaSize);

                return new OperationResult(
                    true,
                    $"Added {request.TargetType} datum target '{actualRef}{actualNum}' at ({request.OriginXMm:F1}, {request.OriginYMm:F1}) mm.",
                    $"DatumTarget_{afterCount}",
                    new { TargetIndex = afterCount, DatumReference = actualRef, DatumNumber = actualNum, DatumAreaSize = actualArea });
            }
            catch
            {
                try { dt.Delete(); }
                catch (Exception delEx) { _logger.LogWarning(delEx, "Could not delete partial DatumTarget after failure."); }
                throw;
            }
        }, ct);

    public Task<OperationResult> AddEdgeConditionSymbolAsync(EdgeConditionSymbolRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (request is null)
                throw new ArgumentNullException(nameof(request));
            if (!double.IsFinite(request.OriginXMm) || !double.IsFinite(request.OriginYMm))
                throw new ArgumentOutOfRangeException(nameof(request), "Origin coordinates must be finite numbers.");

            dynamic draft = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(draft, "AddEdgeConditionSymbol", SeConstants.IgDraftDocument);
            dynamic sheet = draft.ActiveSheet;
            int beforeCount = (int)sheet.CornerAnnotations.Count;

            dynamic? ca = sheet.CornerAnnotations.Add(SeConstants.MmToM(request.OriginXMm), SeConstants.MmToM(request.OriginYMm), 0.0);
            if (ca is null)
                throw new InvalidOperationException("Solid Edge CornerAnnotations.Add returned null.");

            try
            {
                if (!string.IsNullOrWhiteSpace(request.UpperTolerance))
                    ca.UpperToleranceForClassicSymbol = request.UpperTolerance.Trim();
                if (!string.IsNullOrWhiteSpace(request.LowerTolerance))
                    ca.LowerToleranceForClassicSymbol = request.LowerTolerance.Trim();
                if (!string.IsNullOrWhiteSpace(request.Direction1Tolerance))
                    ca.Direction1Tolerance = request.Direction1Tolerance.Trim();
                if (!string.IsNullOrWhiteSpace(request.Direction2Tolerance))
                    ca.Direction2Tolerance = request.Direction2Tolerance.Trim();

                int afterCount = (int)sheet.CornerAnnotations.Count;
                if (afterCount <= beforeCount)
                    throw new InvalidOperationException($"CornerAnnotations.Add did not add an edge condition symbol (count remained {afterCount}).");

                string actualUpper = ComInterop.SanitizeBstr((object?)ca.UpperToleranceForClassicSymbol);
                string actualLower = ComInterop.SanitizeBstr((object?)ca.LowerToleranceForClassicSymbol);
                string actualDir1 = ComInterop.SanitizeBstr((object?)ca.Direction1Tolerance);
                string actualDir2 = ComInterop.SanitizeBstr((object?)ca.Direction2Tolerance);
                if (!string.IsNullOrWhiteSpace(request.UpperTolerance) && string.IsNullOrWhiteSpace(actualUpper))
                    throw new InvalidOperationException("EdgeConditionSymbol UpperTolerance read-back was empty.");
                if (!string.IsNullOrWhiteSpace(request.LowerTolerance) && string.IsNullOrWhiteSpace(actualLower))
                    throw new InvalidOperationException("EdgeConditionSymbol LowerTolerance read-back was empty.");

                return new OperationResult(
                    true,
                    $"Added ISO 13715 edge condition symbol (upper='{actualUpper}', lower='{actualLower}') at ({request.OriginXMm:F1}, {request.OriginYMm:F1}) mm.",
                    $"EdgeCondition_{afterCount}",
                    new { SymbolIndex = afterCount, UpperTolerance = actualUpper, LowerTolerance = actualLower, Direction1Tolerance = actualDir1, Direction2Tolerance = actualDir2 });
            }
            catch
            {
                try { ca.Delete(); }
                catch (Exception delEx) { _logger.LogWarning(delEx, "Could not delete partial CornerAnnotation after failure."); }
                throw;
            }
        }, ct);

    public Task<OperationResult> AddDraftBendTableAsync(DraftBendTableRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (request is null)
                throw new ArgumentNullException(nameof(request));
            if (request.SourceViewIndex < 1)
                throw new ArgumentOutOfRangeException(nameof(request), "SourceViewIndex must be >= 1.");

            dynamic draft = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(draft, "AddDraftBendTable", SeConstants.IgDraftDocument);
            dynamic views = draft.ActiveSheet.DrawingViews;
            int viewCount = (int)views.Count;
            if (request.SourceViewIndex > viewCount)
                throw new ArgumentOutOfRangeException(nameof(request), $"SourceViewIndex {request.SourceViewIndex} is out of range (1..{viewCount}).");

            dynamic dv = views.Item(request.SourceViewIndex);
            TryUpdateDrawingView(dv, $"AddDraftBendTable[{request.SourceViewIndex}]", mandatory: true);

            int beforeCount = (int)draft.DraftBendTables.Count;
            dynamic? bt = draft.DraftBendTables.Add(dv, request.SavedSettings ?? "", request.AutoBalloon ? 1 : 0, 1);
            if (bt is null)
                throw new InvalidOperationException($"Solid Edge DraftBendTables.Add returned null for view #{request.SourceViewIndex} (ensure the view references a Sheet Metal .psm document with bends).");

            int afterCount = (int)draft.DraftBendTables.Count;
            if (afterCount <= beforeCount)
                throw new InvalidOperationException($"DraftBendTables.Add did not add a bend table for view #{request.SourceViewIndex} (count remained {afterCount}).");

            try { bt.Update(); }
            catch (Exception ex) { _logger.LogDebug(ex, "DraftBendTable.Update() threw for view #{ViewIndex}.", request.SourceViewIndex); }

            int rowCount = 0;
            int colCount = 0;
            try { rowCount = (int)bt.Rows.Count; }
            catch (Exception ex) { _logger.LogWarning(ex, "Could not read DraftBendTable.Rows.Count for view #{ViewIndex}.", request.SourceViewIndex); }
            try { colCount = (int)bt.Columns.Count; }
            catch (Exception ex) { _logger.LogWarning(ex, "Could not read DraftBendTable.Columns.Count for view #{ViewIndex}.", request.SourceViewIndex); }
            return new OperationResult(
                true,
                $"Added Sheet Metal Draft Bend Table for drawing view #{request.SourceViewIndex} (AutoBalloon={request.AutoBalloon}, rows={rowCount}, cols={colCount}).",
                $"DraftBendTable_{afterCount}",
                new { TableIndex = afterCount, SourceViewIndex = request.SourceViewIndex, RowCount = rowCount, ColumnCount = colCount });
        }, ct);

    private static int MapWeldSymbolType(WeldSymbolType type, bool isBottom = false) => (type, isBottom) switch
    {
        (WeldSymbolType.None, _) => SeConstants.IgDimWeldTypeNone,
        (WeldSymbolType.Fillet, false) => SeConstants.IgDimWeldTopFillet,
        (WeldSymbolType.Spot, false) => SeConstants.IgDimWeldTopSpot,
        (WeldSymbolType.Seam, false) => SeConstants.IgDimWeldTopSeam,
        (WeldSymbolType.Bevel, false) => SeConstants.IgDimWeldTopBevel,
        (WeldSymbolType.VGroove, false) => SeConstants.IgDimWeldTopVGroove,
        (WeldSymbolType.Slot, false) => SeConstants.IgDimWeldTopSlot,
        (WeldSymbolType.Square, false) => SeConstants.IgDimWeldTopSquare,
        (WeldSymbolType.UGroove, false) => SeConstants.IgDimWeldTopUGroove,
        (WeldSymbolType.FlangeEdge, false) => SeConstants.IgDimWeldTopFlangeEdge,
        (WeldSymbolType.FlangeCorner, false) => SeConstants.IgDimWeldTopFlangeCorner,
        (WeldSymbolType.Backing, false) => SeConstants.IgDimWeldTopBacking,
        (WeldSymbolType.JGroove, false) => SeConstants.IgDimWeldTopJGroove,
        (WeldSymbolType.FlareV, false) => SeConstants.IgDimWeldTopFlareV,
        (WeldSymbolType.FlareBevel, false) => SeConstants.IgDimWeldTopFlareBevel,
        (WeldSymbolType.Fillet, true) => SeConstants.IgDimWeldBottomFillet,
        (WeldSymbolType.Spot, true) => SeConstants.IgDimWeldBottomSpot,
        (WeldSymbolType.Seam, true) => SeConstants.IgDimWeldBottomSeam,
        (WeldSymbolType.Bevel, true) => SeConstants.IgDimWeldBottomBevel,
        (WeldSymbolType.VGroove, true) => SeConstants.IgDimWeldBottomVGroove,
        (WeldSymbolType.Slot, true) => SeConstants.IgDimWeldBottomSlot,
        (WeldSymbolType.Square, true) => SeConstants.IgDimWeldBottomSquare,
        (WeldSymbolType.UGroove, true) => SeConstants.IgDimWeldBottomUGroove,
        (WeldSymbolType.FlangeEdge, true) => SeConstants.IgDimWeldBottomFlangeEdge,
        (WeldSymbolType.FlangeCorner, true) => SeConstants.IgDimWeldBottomFlangeCorner,
        (WeldSymbolType.Backing, true) => SeConstants.IgDimWeldBottomBacking,
        (WeldSymbolType.JGroove, true) => SeConstants.IgDimWeldBottomJGroove,
        (WeldSymbolType.FlareV, true) => SeConstants.IgDimWeldBottomFlareV,
        (WeldSymbolType.FlareBevel, true) => SeConstants.IgDimWeldBottomFlareBevel,
        _ => throw new ArgumentOutOfRangeException(nameof(type))
    };
}
