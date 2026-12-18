using System.Runtime.InteropServices;
using CadMcp.Core.Models;
using CadMcp.SolidEdge.Interop;
using CadMcp.SolidEdge.Resolution;
using Microsoft.Extensions.Logging;

namespace CadMcp.SolidEdge;

public sealed partial class SolidEdgeBackend
{
    public Task<BodyCheckResult> CheckBodyGeometryAsync(
        double sliverToleranceMm = 0.1,
        double shortEdgeToleranceMm = 0.1,
        double smallFaceRadiusMm = 0.1,
        double spikeWidthMm = 0.1,
        CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            ValidatePositiveFinite(sliverToleranceMm, nameof(sliverToleranceMm));
            ValidatePositiveFinite(shortEdgeToleranceMm, nameof(shortEdgeToleranceMm));
            ValidatePositiveFinite(smallFaceRadiusMm, nameof(smallFaceRadiusMm));
            ValidatePositiveFinite(spikeWidthMm, nameof(spikeWidthMm));
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "CheckBodyGeometry", SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument, SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            EnsureNoPendingNewBody(doc, nameof(CheckBodyGeometryAsync));
            dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);
            dynamic body = model.Body;

            bool valid = (bool)body.Valid;
            bool isSolid = (bool)body.IsSolid;
            double volumeMm3 = Math.Round(Convert.ToDouble(body.Volume) * 1e9, 4);

#pragma warning disable CA1416 // Windows-only Solid Edge COM
            // Solid Edge Model.Get*OfBody methods require exact SafeArraySubType out-params:
            // VT_DISPATCH -> DispatchWrapper[], VT_I4 -> int[], VT_R8 -> double[].
            object?[] faultArgs = [0, Array.Empty<DispatchWrapper>(), 0, Array.Empty<DispatchWrapper>(), Array.Empty<int>(), Array.Empty<double>()];
            ComInterop.InvokeByRef((object)model, "GetFaultsOfBody", [0, 1, 2, 3, 4, 5], _logger, faultArgs);
            int primaryFaults = Convert.ToInt32(faultArgs[0]);
            int secondaryFaults = Convert.ToInt32(faultArgs[2]);

            object?[] sliverArgs = [SeConstants.MmToM(sliverToleranceMm), 0, Array.Empty<DispatchWrapper>(), Array.Empty<double>()];
            ComInterop.InvokeByRef((object)model, "GetSliverFacesOfBody", [1, 2, 3], _logger, sliverArgs);
            int sliverFaces = Convert.ToInt32(sliverArgs[1]);

            object?[] shortEdgeArgs = [SeConstants.MmToM(shortEdgeToleranceMm), 0, Array.Empty<DispatchWrapper>(), Array.Empty<double>()];
            ComInterop.InvokeByRef((object)model, "GetShorterEdgesOfBody", [1, 2, 3], _logger, shortEdgeArgs);
            int shortEdges = Convert.ToInt32(shortEdgeArgs[1]);

            object?[] smallFaceArgs = [SeConstants.MmToM(smallFaceRadiusMm), 0, Array.Empty<DispatchWrapper>(), Array.Empty<double>()];
            ComInterop.InvokeByRef((object)model, "GetSmallFacesOfBody", [1, 2, 3], _logger, smallFaceArgs);
            int smallFaces = Convert.ToInt32(smallFaceArgs[1]);

            object?[] spikeFaceArgs = [SeConstants.MmToM(spikeWidthMm), 0, Array.Empty<DispatchWrapper>(), Array.Empty<double>()];
            ComInterop.InvokeByRef((object)model, "GetSpikeFacesOfBody", [1, 2, 3], _logger, spikeFaceArgs);
            int spikeFaces = Convert.ToInt32(spikeFaceArgs[1]);
#pragma warning restore CA1416

            return new BodyCheckResult(
                Valid: valid,
                IsSolid: isSolid,
                VolumeCubicMm: volumeMm3,
                PrimaryFaultCount: primaryFaults,
                SecondaryFaultCount: secondaryFaults,
                SliverFaceCount: sliverFaces,
                ShortEdgeCount: shortEdges,
                SmallFaceCount: smallFaces,
                SpikeFaceCount: spikeFaces);
        }, ct);

    public Task<OperationResult> HealAndOptimizeBodyAsync(bool heal = true, bool optimize = true, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (!heal && !optimize)
                throw new ArgumentException("At least one of 'heal' or 'optimize' must be true.");
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "HealAndOptimizeBody", SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument, SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            EnsureNoPendingNewBody(doc, nameof(HealAndOptimizeBodyAsync));
            dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);
            model.HealAndOptimizeBody(heal, optimize);

            if (model.Body is null)
                throw new InvalidOperationException("HealAndOptimizeBody resulted in a null body.");

            bool valid = (bool)model.Body.Valid;
            bool isOptimized = false;
            try { isOptimized = (bool)model.IsBodyOptimized; }
            catch (Exception ex) { _logger.LogDebug(ex, "Could not read Model.IsBodyOptimized after HealAndOptimizeBody."); }

            if (heal && !valid)
                throw new InvalidOperationException("Body remains invalid (Body.Valid == false) after HealAndOptimizeBody.");

            return new OperationResult(
                true,
                $"Ran HealAndOptimizeBody (heal={heal}, optimize={optimize}): Valid={valid}, IsBodyOptimized={isOptimized}.",
                Details: new { Valid = valid, IsBodyOptimized = isOptimized });
        }, ct);

    private static void ValidatePositiveFinite(double value, string paramName)
    {
        if (!double.IsFinite(value) || value <= 0)
            throw new ArgumentOutOfRangeException(paramName, $"Parameter '{paramName}' must be a finite positive number (got {value}).");
    }
}
