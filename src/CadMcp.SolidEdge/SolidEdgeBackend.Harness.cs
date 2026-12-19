using CadMcp.Core.Models;
using CadMcp.SolidEdge.Interop;
using CadMcp.SolidEdge.Resolution;
using Microsoft.Extensions.Logging;

namespace CadMcp.SolidEdge;

public sealed partial class SolidEdgeBackend
{
    // === Electrical Wire Harness & 3D Route Paths (#32 / Tier 9 #12) ===

    public Task<OperationResult> AddWireHarnessConductorAsync(WireHarnessConductorRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.WaypointsMm is null || request.WaypointsMm.Count < 2)
            throw new ArgumentException("Wire harness conductor requires at least 2 3D waypoints.", nameof(request));
        if (!double.IsFinite(request.OuterDiameterMm) || request.OuterDiameterMm <= 0)
            throw new ArgumentOutOfRangeException(nameof(request), "OuterDiameterMm must be a finite positive number.");
        if (!double.IsFinite(request.AddedLengthMm) || request.AddedLengthMm < 0)
            throw new ArgumentOutOfRangeException(nameof(request), "AddedLengthMm must be a finite non-negative number.");

        for (int i = 0; i < request.WaypointsMm.Count; i++)
        {
            var p = request.WaypointsMm[i] ?? throw new ArgumentException($"Waypoint at index {i} cannot be null.", nameof(request));
            if (!double.IsFinite(p.X) || !double.IsFinite(p.Y) || !double.IsFinite(p.Z))
                throw new ArgumentOutOfRangeException(nameof(request), $"Waypoint at index {i} contains non-finite coordinates.");
            if (i > 0)
            {
                var prev = request.WaypointsMm[i - 1];
                double dist = Math.Sqrt(
                    (p.X - prev.X) * (p.X - prev.X) +
                    (p.Y - prev.Y) * (p.Y - prev.Y) +
                    (p.Z - prev.Z) * (p.Z - prev.Z));
                if (dist < 1e-4)
                    throw new ArgumentException($"Consecutive waypoints {i - 1} and {i} are coincident.", nameof(request));
            }
        }

        bool hasRgb = request.Red.HasValue || request.Green.HasValue || request.Blue.HasValue;
        if (hasRgb)
        {
            if (!request.Red.HasValue || !request.Green.HasValue || !request.Blue.HasValue ||
                !double.IsFinite(request.Red.Value) || !double.IsFinite(request.Green.Value) || !double.IsFinite(request.Blue.Value) ||
                request.Red.Value is < 0 or > 1 || request.Green.Value is < 0 or > 1 || request.Blue.Value is < 0 or > 1)
            {
                throw new ArgumentOutOfRangeException(nameof(request), "Red, Green, and Blue must all be finite values in [0.0, 1.0].");
            }
        }

        return _session.RunOnStaAsync(() =>
        {

            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "AddWireHarnessConductor", SeConstants.IgAssemblyDocument);

            string fullName = ComInterop.SanitizeBstr((object?)doc.FullName);
            if (string.IsNullOrWhiteSpace(fullName) || !File.Exists(fullName))
                throw new InvalidOperationException("Assembly document must be saved to disk before adding wire harness conductors.");

            int n = request.WaypointsMm.Count;
            var ptTypes = new int[n];
            var kpTypes = new int[n];
            var coords = new double[n * 3];
            for (int i = 0; i < n; i++)
            {
                ptTypes[i] = SeConstants.IgSpacePoint;
                kpTypes[i] = 0;
                coords[i * 3] = SeConstants.MmToM(request.WaypointsMm[i].X);
                coords[i * 3 + 1] = SeConstants.MmToM(request.WaypointsMm[i].Y);
                coords[i * 3 + 2] = SeConstants.MmToM(request.WaypointsMm[i].Z);
            }

            int pathsBefore = (int)doc.Paths.Count;
            dynamic? path = null;
            dynamic? wire = null;
            bool committed = false;

            try
            {
                path = ComInterop.InvokeByRef(
                    (object)doc.Paths,
                    "Add",
                    [1, 2, 3, 4],
                    _logger,
                    n,
                    ptTypes,
                    ComInterop.NullDispatchArray(n),
                    kpTypes,
                    coords,
                    SeConstants.SeKeypointEndConditionNatural,
                    SeConstants.SeKeypointEndConditionNatural);

                if (path is null || (int)doc.Paths.Count <= pathsBefore)
                    throw new InvalidOperationException("Solid Edge Paths.Add did not create a 3D route path.");

                string pathName = ComInterop.TryGetName(path, "Path");

                dynamic harness = (int)doc.Harnesses.Count > 0
                    ? doc.Harnesses.Item(1)
                    : doc.Harnesses.Add();

                int wiresBefore = (int)harness.Wires.Count;
                string description = string.IsNullOrWhiteSpace(request.Description) ? "18AWG" : request.Description.Trim();
                wire = ComInterop.InvokeByRef(
                    (object)harness.Wires,
                    "Add",
                    [1, 2],
                    _logger,
                    1,
                    ComInterop.ToDispatchArray((object)path),
                    new[] { true },
                    description);

                if (wire is null || (int)harness.Wires.Count <= wiresBefore)
                    throw new InvalidOperationException("Solid Edge Harness.Wires.Add did not create a wire conductor.");

                wire.OuterDiameter = SeConstants.MmToM(request.OuterDiameterMm);
                try { wire.Description = description; } catch (Exception ex) { _logger.LogDebug(ex, "Could not set Wire.Description."); }
                if (!string.IsNullOrWhiteSpace(request.Name))
                    wire.Name = request.Name.Trim();

                if (request.AddedLengthMm > 0)
                {
                    wire.UseGlobalAdders = false;
                    wire.SetAdders(0.0, SeConstants.MmToM(request.AddedLengthMm), 0.0, 0.0);
                }

                if (hasRgb)
                {
                    int r = (int)Math.Round(request.Red!.Value * 255.0);
                    int g = (int)Math.Round(request.Green!.Value * 255.0);
                    int b = (int)Math.Round(request.Blue!.Value * 255.0);
                    wire.Color = r | (g << 8) | (b << 16);
                }

                if (request.CreatePhysicalConductor)
                    wire.CreatePhysicalConductor();

                string wireName = ComInterop.TryGetName(wire, "Wire");
                if (!string.IsNullOrWhiteSpace(request.Name) &&
                    !string.Equals(wireName, request.Name.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException(
                        $"Solid Edge did not apply requested wire name '{request.Name.Trim()}' (read back '{wireName}').");
                }

                double trueLenMm = SeConstants.MToMm((double)wire.TrueLength);
                double cutLenMm = SeConstants.MToMm((double)wire.CutLength);
                double odMm = SeConstants.MToMm((double)wire.OuterDiameter);

                if (!double.IsFinite(trueLenMm) || trueLenMm <= 0)
                    throw new InvalidOperationException($"Wire harness conductor '{wireName}' computed invalid true length ({trueLenMm}).");
                if (!double.IsFinite(cutLenMm) || cutLenMm <= 0)
                    throw new InvalidOperationException($"Wire harness conductor '{wireName}' computed invalid cut length ({cutLenMm}).");
                if (!double.IsFinite(odMm) || odMm <= 0)
                    throw new InvalidOperationException($"Wire harness conductor '{wireName}' reported invalid outer diameter ({odMm}).");
                if (request.AddedLengthMm > 0)
                {
                    double tolMm = Math.Min(0.5, request.AddedLengthMm * 0.25);
                    if (cutLenMm < trueLenMm + request.AddedLengthMm - tolMm)
                        throw new InvalidOperationException(
                            $"Wire harness conductor '{wireName}' failed to apply AddedLengthMm ({request.AddedLengthMm:F2} mm): TrueLength={trueLenMm:F2} mm, CutLength={cutLenMm:F2} mm.");
                }

                committed = true;
                ReferenceResolver.FitActiveView(doc);

                return new OperationResult(
                    true,
                    $"Routed wire harness conductor '{wireName}' ({description}, Ø{odMm:F2} mm, true {trueLenMm:F1} mm, cut {cutLenMm:F1} mm) along {pathName}.",
                    wireName,
                    new
                    {
                        WireName = wireName,
                        PathName = pathName,
                        Description = description,
                        TrueLengthMm = Math.Round(trueLenMm, 3),
                        CutLengthMm = Math.Round(cutLenMm, 3),
                        AddedLengthMm = Math.Round(request.AddedLengthMm, 3),
                        OuterDiameterMm = Math.Round(odMm, 3),
                        PhysicalConductorCreated = request.CreatePhysicalConductor
                    });
            }
            finally
            {
                if (!committed)
                {
                    if (wire is not null)
                    {
                        try { wire.Delete(); } catch (Exception ex) { _logger.LogDebug(ex, "Best-effort rollback of failed wire failed."); }
                    }
                    if (path is not null)
                    {
                        try { path.Delete(); } catch (Exception ex) { _logger.LogDebug(ex, "Best-effort rollback of failed route path failed."); }
                    }
                }
            }
        }, ct);
    }

    public Task<WireHarnessSummary> ListWireHarnessAsync(CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "ListWireHarness", SeConstants.IgAssemblyDocument);

            int pathCount = (int)doc.Paths.Count;
            int harnessCount = (int)doc.Harnesses.Count;
            var conductors = new List<WireHarnessConductorInfo>();
            int idx = 1;

            for (int h = 1; h <= harnessCount; h++)
            {
                dynamic harness = doc.Harnesses.Item(h);

                int wireCount = (int)harness.Wires.Count;
                for (int i = 1; i <= wireCount; i++)
                {
                    dynamic w = harness.Wires.Item(i);
                    conductors.Add(ReadConductorInfo(idx++, w, "Wire"));
                }

                int cableCount = (int)harness.Cables.Count;
                for (int i = 1; i <= cableCount; i++)
                {
                    dynamic c = harness.Cables.Item(i);
                    conductors.Add(ReadConductorInfo(idx++, c, "Cable"));
                }

                int bundleCount = (int)harness.Bundles.Count;
                for (int i = 1; i <= bundleCount; i++)
                {
                    dynamic b = harness.Bundles.Item(i);
                    conductors.Add(ReadConductorInfo(idx++, b, "Bundle"));
                }
            }

            return new WireHarnessSummary(pathCount, harnessCount, conductors);
        }, ct);

    private WireHarnessConductorInfo ReadConductorInfo(int index, dynamic conductor, string kind)
    {
        string name = ComInterop.TryGetName(conductor, $"{kind}_{index}");
        string desc = string.Empty;
        double trueLenMm = 0;
        double cutLenMm = 0;
        double odMm = 0;
        int color = 0;

        try { desc = ComInterop.SanitizeBstr((object?)conductor.Description); } catch (Exception ex) { _logger.LogDebug(ex, "Could not read {Kind} Description.", kind); }
        try { trueLenMm = Math.Round(SeConstants.MToMm((double)conductor.TrueLength), 3); } catch (Exception ex) { _logger.LogDebug(ex, "Could not read {Kind} TrueLength.", kind); }
        try { cutLenMm = Math.Round(SeConstants.MToMm((double)conductor.CutLength), 3); } catch (Exception ex) { _logger.LogDebug(ex, "Could not read {Kind} CutLength.", kind); }
        try { odMm = Math.Round(SeConstants.MToMm((double)conductor.OuterDiameter), 3); } catch (Exception ex) { _logger.LogDebug(ex, "Could not read {Kind} OuterDiameter.", kind); }
        try { color = (int)conductor.Color; } catch (Exception ex) { _logger.LogDebug(ex, "Could not read {Kind} Color.", kind); }

        return new WireHarnessConductorInfo(index, name, kind, desc, trueLenMm, cutLenMm, odMm, color);
    }
}
