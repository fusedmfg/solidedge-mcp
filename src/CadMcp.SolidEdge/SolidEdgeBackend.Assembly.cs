using CadMcp.Core.Models;
using CadMcp.SolidEdge.Interop;
using CadMcp.SolidEdge.Resolution;
using Microsoft.Extensions.Logging;

namespace CadMcp.SolidEdge;

public sealed partial class SolidEdgeBackend
{
    public Task<DocumentInfo> CreateNewAssemblyAsync(string? templatePath = null, CancellationToken ct = default) =>
        _session.RunOnStaAsync<DocumentInfo>(() =>
        {
            dynamic app = _session.GetApplicationOnSta();
            try { app.DelayCompute = false; } catch { }
            dynamic doc = string.IsNullOrWhiteSpace(templatePath)
                ? app.Documents.Add(SeConstants.ProgIdAssemblyDocument)
                : app.Documents.Add(SeConstants.ProgIdAssemblyDocument, templatePath);
            ClearPendingNewBody(doc);
            TrackOwnedDocument(doc);
            return DescribeDocument(doc);
        }, ct);

    public Task<AssemblyOccurrenceInfo> AddAssemblyOccurrenceAsync(string filePath, double xMm = 0, double yMm = 0, double zMm = 0, CancellationToken ct = default) =>
        _session.RunOnStaAsync<AssemblyOccurrenceInfo>(() =>
        {
            if (!double.IsFinite(xMm) || !double.IsFinite(yMm) || !double.IsFinite(zMm))
                throw new ArgumentOutOfRangeException(nameof(xMm), "Occurrence coordinates must be finite numbers.");
            string full = Path.GetFullPath(filePath);
            if (!File.Exists(full))
                throw new FileNotFoundException($"Part/sub-assembly file not found: {full}", full);

            dynamic assy = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(assy, "AddAssemblyOccurrence", SeConstants.IgAssemblyDocument, SeConstants.IgSyncAssemblyDocument);
            int beforeCount = (int)assy.Occurrences.Count;
            dynamic? occ = assy.Occurrences.AddByFilename(full);
            int idx = (int)assy.Occurrences.Count;
            if (occ is null || idx <= beforeCount)
                throw new InvalidOperationException($"Solid Edge failed to add occurrence '{Path.GetFileName(full)}' (Occurrences.Count remained {idx}).");

            if (Math.Abs(xMm) > 1e-6 || Math.Abs(yMm) > 1e-6 || Math.Abs(zMm) > 1e-6)
            {
                occ.PutOrigin(SeConstants.MmToM(xMm), SeConstants.MmToM(yMm), SeConstants.MmToM(zMm));
                double ax = 0, ay = 0, az = 0;
                occ.GetOrigin(ref ax, ref ay, ref az);
                double actualX = SeConstants.MToMm(ax), actualY = SeConstants.MToMm(ay), actualZ = SeConstants.MToMm(az);
                if (Math.Abs(actualX - xMm) > 0.05 || Math.Abs(actualY - yMm) > 0.05 || Math.Abs(actualZ - zMm) > 0.05)
                    throw new InvalidOperationException($"PutOrigin on newly added occurrence '{Path.GetFileName(full)}' did not persist ({xMm:F2}, {yMm:F2}, {zMm:F2}) mm (read back ({actualX:F2}, {actualY:F2}, {actualZ:F2}) mm).");
                return new AssemblyOccurrenceInfo(idx, ComInterop.TryGetName(occ, $"Occurrence_{idx}"), full,
                    new Point3D(Math.Round(actualX, 4), Math.Round(actualY, 4), Math.Round(actualZ, 4)));
            }

            return new AssemblyOccurrenceInfo(idx, ComInterop.TryGetName(occ, $"Occurrence_{idx}"), full, new Point3D(xMm, yMm, zMm));
        }, ct);

    public Task<IReadOnlyList<AssemblyOccurrenceInfo>> ListAssemblyOccurrencesAsync(CancellationToken ct = default) =>
        _session.RunOnStaAsync<IReadOnlyList<AssemblyOccurrenceInfo>>(() =>
        {
            dynamic assy = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(assy, "ListAssemblyOccurrences", SeConstants.IgAssemblyDocument, SeConstants.IgSyncAssemblyDocument);
            int count = (int)assy.Occurrences.Count;
            var list = new List<AssemblyOccurrenceInfo>(count);

            for (int i = 1; i <= count; i++)
            {
                dynamic occ = assy.Occurrences.Item(i);
                string name = ComInterop.TryGetName(occ, $"Occurrence_{i}");
                string path = "";
                try { path = ComInterop.SanitizeBstr((object?)occ.OccurrenceFileName); }
                catch (Exception ex) { _logger.LogWarning(ex, "Could not read OccurrenceFileName for occurrence '{Name}'.", name); }
                double ox = 0, oy = 0, oz = 0;
                try { occ.GetOrigin(ref ox, ref oy, ref oz); }
                catch (Exception ex) { _logger.LogWarning(ex, "Could not read origin for occurrence '{Name}'.", name); }
                list.Add(new AssemblyOccurrenceInfo(i, name, path,
                    new Point3D(Math.Round(SeConstants.MToMm(ox), 4), Math.Round(SeConstants.MToMm(oy), 4), Math.Round(SeConstants.MToMm(oz), 4))));
            }
            return list;
        }, ct);

    public Task<OperationResult> AddAssemblyMateAsync(AssemblyMateRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            bool isPlanar = request.MateType.Equals("Planar", StringComparison.OrdinalIgnoreCase);
            if (request.MateType.Equals("Axial", StringComparison.OrdinalIgnoreCase))
                throw new NotSupportedException("Axial assembly mates require cylindrical/conical B-rep face references rather than RefPlane indices (use 'Planar' with RefPlane indices).");
            if (!isPlanar)
                throw new ArgumentException($"Unsupported assembly mate type '{request.MateType}'. Expected 'Planar'.", nameof(request));

            dynamic assy = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(assy, "AddAssemblyMate", SeConstants.IgAssemblyDocument, SeConstants.IgSyncAssemblyDocument);
            dynamic occ1 = ReferenceResolver.FindOccurrence(assy, request.Occurrence1Name);
            dynamic occ2 = ReferenceResolver.FindOccurrence(assy, request.Occurrence2Name);

            dynamic rp1Coll = occ1.OccurrenceDocument.RefPlanes;
            dynamic rp2Coll = occ2.OccurrenceDocument.RefPlanes;
            int rp1Count = (int)rp1Coll.Count;
            int rp2Count = (int)rp2Coll.Count;
            if (request.ReferencePlane1Index < 1 || request.ReferencePlane1Index > rp1Count)
                throw new ArgumentOutOfRangeException(nameof(request), $"ReferencePlane1Index {request.ReferencePlane1Index} is out of range (1..{rp1Count}).");
            if (request.ReferencePlane2Index < 1 || request.ReferencePlane2Index > rp2Count)
                throw new ArgumentOutOfRangeException(nameof(request), $"ReferencePlane2Index {request.ReferencePlane2Index} is out of range (1..{rp2Count}).");

            dynamic plane1 = assy.CreateReference(occ1, rp1Coll.Item(request.ReferencePlane1Index));
            dynamic plane2 = assy.CreateReference(occ2, rp2Coll.Item(request.ReferencePlane2Index));

            Array pt1 = new double[] { 0, 0, 0 };
            Array pt2 = new double[] { 0, 0, 0 };
            dynamic? rel = assy.Relations3d.AddPlanar(plane1, plane2, !request.FlipAlignment, ref pt1, ref pt2);
            if (rel is null)
                throw new InvalidOperationException($"Solid Edge failed to create Planar mate between '{request.Occurrence1Name}' and '{request.Occurrence2Name}'.");
            ReferenceResolver.ValidateRelationStatus(rel, "PlanarMate");
            return new OperationResult(true, $"Added Planar mate between '{request.Occurrence1Name}' and '{request.Occurrence2Name}'.", ComInterop.TryGetName(rel, "PlanarMate"));
        }, ct);

    public Task<InterferenceCheckResult> CheckInterferenceAsync(
        IReadOnlyList<string>? set1Occurrences = null,
        IReadOnlyList<string>? set2Occurrences = null,
        InterferenceComparisonMode comparisonMode = InterferenceComparisonMode.Set1VsAllOther,
        bool includeHidden = false,
        CancellationToken ct = default) =>
        _session.RunOnStaAsync<InterferenceCheckResult>(() =>
        {
            if (set2Occurrences is { Count: > 0 } && comparisonMode != InterferenceComparisonMode.Set1VsSet2)
                throw new ArgumentException("set2Occurrences is only valid when comparisonMode is Set1VsSet2.", nameof(set2Occurrences));
            if (set1Occurrences is not null && set1Occurrences.Any(string.IsNullOrWhiteSpace))
                throw new ArgumentException("set1Occurrences cannot contain null or empty occurrence names.", nameof(set1Occurrences));
            if (set2Occurrences is not null && set2Occurrences.Any(string.IsNullOrWhiteSpace))
                throw new ArgumentException("set2Occurrences cannot contain null or empty occurrence names.", nameof(set2Occurrences));

            bool defaultAll = set1Occurrences is null || set1Occurrences.Count == 0;
            if (defaultAll && comparisonMode == InterferenceComparisonMode.Set1VsSet2)
                throw new ArgumentException("Set1VsSet2 comparison requires explicit set1Occurrences and set2Occurrences.", nameof(set1Occurrences));
            if (comparisonMode == InterferenceComparisonMode.Set1VsSet2 && (set2Occurrences is null || set2Occurrences.Count == 0))
                throw new ArgumentException("Set1VsSet2 comparison requires non-empty set2Occurrences.", nameof(set2Occurrences));

            dynamic assy = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(assy, "CheckInterference", SeConstants.IgAssemblyDocument, SeConstants.IgSyncAssemblyDocument);
            string docName = ComInterop.TryGetName((object)assy, "Assembly");
            int totalOccs = (int)assy.Occurrences.Count;
            if (totalOccs == 0)
                throw new InvalidOperationException($"Assembly '{docName}' contains no occurrences to check for interference.");

            var set1Pairs = new List<(object Obj, string Name)>();
            if (defaultAll)
            {
                bool filterHidden = !includeHidden || comparisonMode == InterferenceComparisonMode.Set1VsVisible;
                for (int i = 1; i <= totalOccs; i++)
                {
                    dynamic o = assy.Occurrences.Item(i);
                    bool suppressed = false;
                    try { suppressed = (bool)o.Suppressed; }
                    catch (Exception ex) { _logger.LogDebug(ex, "Could not read Suppressed on Occurrence[{Index}] in CheckInterference.", i); }
                    if (suppressed) continue;

                    if (filterHidden)
                    {
                        bool visible = true;
                        try { visible = (bool)o.Visible; }
                        catch (Exception ex) { _logger.LogDebug(ex, "Could not read Visible on Occurrence[{Index}] in CheckInterference.", i); }
                        if (!visible) continue;
                    }

                    set1Pairs.Add(((object)o, ComInterop.TryGetName((object)o, $"Occurrence_{i}")));
                }

                if (set1Pairs.Count == 0)
                    throw new InvalidOperationException(
                        $"Assembly '{docName}' has {totalOccs} occurrence(s), but 0 active{(filterHidden ? " visible" : "")} occurrences to check for interference.");
            }
            else
            {
                foreach (var name in set1Occurrences!)
                {
                    dynamic o = ReferenceResolver.FindOccurrence(assy, name);
                    set1Pairs.Add(((object)o, ComInterop.TryGetName((object)o, name)));
                }
            }
            var set1Objs = set1Pairs.Select(p => p.Obj).ToList();

            // When checking all occurrences with no explicit filter, Set1VsAllOther and Set1VsVisible
            // have an empty complement; use Set1VsItself so all pairs within the selected set are checked.
            var effectiveMode = (defaultAll && comparisonMode is InterferenceComparisonMode.Set1VsAllOther or InterferenceComparisonMode.Set1VsVisible)
                ? InterferenceComparisonMode.Set1VsItself
                : comparisonMode;

            int compConst = effectiveMode switch
            {
                InterferenceComparisonMode.Set1VsSet2 => SeConstants.SeInterferenceComparisonSet1VsSet2,
                InterferenceComparisonMode.Set1VsAllOther => SeConstants.SeInterferenceComparisonSet1VsAllOther,
                InterferenceComparisonMode.Set1VsVisible => SeConstants.SeInterferenceComparisonSet1VsVisible,
                InterferenceComparisonMode.Set1VsItself => SeConstants.SeInterferenceComparisonSet1VsItself,
                _ => throw new ArgumentOutOfRangeException(nameof(comparisonMode), $"Unsupported interference comparison mode: {comparisonMode}.")
            };

            object numSet2Arg = Type.Missing;
            object set2Arg = Type.Missing;
            var set2Pairs = new List<(object Obj, string Name)>();
            if (effectiveMode == InterferenceComparisonMode.Set1VsSet2)
            {
                for (int i = 0; i < set2Occurrences!.Count; i++)
                {
                    dynamic o = ReferenceResolver.FindOccurrence(assy, set2Occurrences[i]);
                    set2Pairs.Add(((object)o, ComInterop.TryGetName((object)o, set2Occurrences[i])));
                }
                numSet2Arg = set2Pairs.Count;
                set2Arg = ComInterop.ToDispatchArray(set2Pairs.Select(p => p.Obj).ToArray());
            }

            object?[] callArgs =
            [
                set1Objs.Count,
                ComInterop.ToDispatchArray(set1Objs.ToArray()),
                0, // [2] out Status
                compConst,
                numSet2Arg,
                set2Arg,
                false, // AddInterferenceAsOccurrence
                Type.Missing, // ReportFilename
                Type.Missing, // ReportType
                0,    // [9] out NumInterferences
                null, // [10] out InterferingPartsSet1
                null, // [11] out InterferingPartsOtherSet
                null, // [12] out ConfirmedInterference
                null  // [13] out InterferenceOccurrence
            ];

            int[] byRef = effectiveMode == InterferenceComparisonMode.Set1VsSet2
                ? [1, 2, 5, 9, 10, 11, 12, 13]
                : [1, 2, 9, 10, 11, 12, 13];

            ComInterop.InvokeByRef((object)assy, "CheckInterference2", byRef, _logger, callArgs);

            int rawStatus = callArgs[2] is not null ? Convert.ToInt32(callArgs[2]) : 0;
            int numInt = callArgs[9] is not null ? Convert.ToInt32(callArgs[9]) : 0;

            var status = MapInterferenceStatus(rawStatus);
            if (status == InterferenceStatus.Unknown)
                _logger.LogWarning("CheckInterference2 returned unrecognized/null status code {RawStatus} (numInterferences={NumInt}).", rawStatus, numInt);

            var pairs = ExtractInterferencePairs(callArgs[10], callArgs[11], callArgs[12], numInt, _logger);
            if (numInt > 0 && pairs.Count == 0)
            {
                pairs = ResolveInterferingPairsByNarrowPhase(assy, set1Pairs, set2Pairs, effectiveMode, _logger);
            }

            string summary = status == InterferenceStatus.NoInterference
                ? $"No interference detected across {set1Objs.Count} checked occurrence(s) in '{docName}' ({effectiveMode})."
                : $"Interference status '{status}' with {numInt} interference pair(s) detected across {set1Objs.Count} checked occurrence(s) in '{docName}' ({effectiveMode}).";

            return new InterferenceCheckResult(status, numInt, set1Objs.Count, effectiveMode, summary, pairs, docName);
        }, ct);

    private static InterferenceStatus MapInterferenceStatus(int rawStatus) =>
        rawStatus switch
        {
            SeConstants.SeInterferenceStatusNoInterference => InterferenceStatus.NoInterference,
            SeConstants.SeInterferenceStatusConfirmedInterference => InterferenceStatus.ConfirmedInterference,
            SeConstants.SeInterferenceStatusProbableInterference => InterferenceStatus.ProbableInterference,
            SeConstants.SeInterferenceStatusConfirmedAndProbable => InterferenceStatus.ConfirmedAndProbable,
            SeConstants.SeInterferenceStatusIncompleteAnalysis => InterferenceStatus.IncompleteAnalysis,
            _ => InterferenceStatus.Unknown
        };

    /// <summary>
    /// Solid Edge's late-bound IDispatch CheckInterference2 leaves optional VARIANT* out-arrays ([10]/[11])
    /// empty when passed VT_EMPTY (and rejects pre-allocated arrays with E_INVALIDARG). When collisions are
    /// reported (numInt > 0), prune candidate pairs by world-space AABB overlap (GetRangeBox) and run exact
    /// Parasolid Set1VsSet2 checks on overlapping pairs to return exact colliding occurrence names (#39).
    /// </summary>
    private static IReadOnlyList<InterferencePairInfo> ResolveInterferingPairsByNarrowPhase(
        dynamic assy,
        IReadOnlyList<(object Obj, string Name)> set1Pairs,
        IReadOnlyList<(object Obj, string Name)> set2Pairs,
        InterferenceComparisonMode mode,
        ILogger logger)
    {
        var candidates = new List<((object Obj, string Name) A, (object Obj, string Name) B)>();

        if (mode == InterferenceComparisonMode.Set1VsItself)
        {
            for (int i = 0; i < set1Pairs.Count; i++)
                for (int j = i + 1; j < set1Pairs.Count; j++)
                    candidates.Add((set1Pairs[i], set1Pairs[j]));
        }
        else if (mode == InterferenceComparisonMode.Set1VsSet2)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var a in set1Pairs)
                foreach (var b in set2Pairs)
                {
                    if (string.Equals(a.Name, b.Name, StringComparison.OrdinalIgnoreCase)) continue;
                    string key = string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase) <= 0
                        ? $"{a.Name}\0{b.Name}" : $"{b.Name}\0{a.Name}";
                    if (seen.Add(key))
                        candidates.Add((a, b));
                }
        }
        else
        {
            var set1Names = new HashSet<string>(set1Pairs.Select(p => p.Name), StringComparer.OrdinalIgnoreCase);
            var others = new List<(object Obj, string Name)>();
            int total = (int)assy.Occurrences.Count;
            for (int i = 1; i <= total; i++)
            {
                dynamic o = assy.Occurrences.Item(i);
                string oName = ComInterop.TryGetName((object)o, $"Occurrence_{i}");
                if (set1Names.Contains(oName)) continue;
                if (mode == InterferenceComparisonMode.Set1VsVisible)
                {
                    bool vis = true;
                    try { vis = (bool)o.Visible; } catch { }
                    if (!vis) continue;
                }
                others.Add(((object)o, oName));
            }
            foreach (var a in set1Pairs)
                foreach (var b in others)
                    candidates.Add((a, b));
        }

        // Broad-phase: cache world-space AABB (meters) per occurrence
        var aabbCache = new Dictionary<string, (double[] Min, double[] Max)?>(StringComparer.OrdinalIgnoreCase);
        (double[] Min, double[] Max)? GetAabb((object Obj, string Name) item)
        {
            if (aabbCache.TryGetValue(item.Name, out var cached))
                return cached;
            try
            {
                object[] rangeArgs = [new double[3], new double[3]];
                ComInterop.InvokeByRef(item.Obj, "GetRangeBox", [0, 1], logger, rangeArgs);
                if (rangeArgs[0] is double[] mn && rangeArgs[1] is double[] mx && mn.Length >= 3 && mx.Length >= 3 &&
                    double.IsFinite(mn[0]) && double.IsFinite(mn[1]) && double.IsFinite(mn[2]) &&
                    double.IsFinite(mx[0]) && double.IsFinite(mx[1]) && double.IsFinite(mx[2]) &&
                    mx[0] >= mn[0] && mx[1] >= mn[1] && mx[2] >= mn[2] &&
                    !(mn[0] == 0 && mn[1] == 0 && mn[2] == 0 && mx[0] == 0 && mx[1] == 0 && mx[2] == 0))
                {
                    var box = (mn, mx);
                    aabbCache[item.Name] = box;
                    return box;
                }
            }
            catch (Exception ex)
            {
                logger.LogDebug(ex, "GetRangeBox failed during interference broad-phase for '{Name}'.", item.Name);
            }
            aabbCache[item.Name] = null;
            return null;
        }

        const double marginM = 0.001; // 1 mm broad-phase safety margin
        var results = new List<InterferencePairInfo>();
        foreach (var (a, b) in candidates)
        {
            var boxA = GetAabb(a);
            var boxB = GetAabb(b);
            if (boxA is not null && boxB is not null)
            {
                bool overlaps =
                    boxA.Value.Min[0] <= boxB.Value.Max[0] + marginM && boxA.Value.Max[0] >= boxB.Value.Min[0] - marginM &&
                    boxA.Value.Min[1] <= boxB.Value.Max[1] + marginM && boxA.Value.Max[1] >= boxB.Value.Min[1] - marginM &&
                    boxA.Value.Min[2] <= boxB.Value.Max[2] + marginM && boxA.Value.Max[2] >= boxB.Value.Min[2] - marginM;
                if (!overlaps)
                    continue;
            }

            object?[] pairArgs =
            [
                1,
                ComInterop.ToDispatchArray(a.Obj),
                0,
                SeConstants.SeInterferenceComparisonSet1VsSet2,
                1,
                ComInterop.ToDispatchArray(b.Obj),
                false,
                Type.Missing,
                Type.Missing,
                0,
                null,
                null,
                null,
                null
            ];
            ComInterop.InvokeByRef((object)assy, "CheckInterference2", [1, 2, 5, 9, 10, 11, 12, 13], logger, pairArgs);
            int pRawStatus = pairArgs[2] is not null ? Convert.ToInt32(pairArgs[2]) : 0;
            int pNumInt = pairArgs[9] is not null ? Convert.ToInt32(pairArgs[9]) : 0;
            var pStatus = MapInterferenceStatus(pRawStatus);
            if (pNumInt > 0 && pStatus != InterferenceStatus.NoInterference)
            {
                bool confirmed = pStatus is InterferenceStatus.ConfirmedInterference or InterferenceStatus.ConfirmedAndProbable;
                results.Add(new InterferencePairInfo(a.Name, b.Name, confirmed));
            }
        }

        return results;
    }

    private static IReadOnlyList<InterferencePairInfo> ExtractInterferencePairs(
        object? set1Out,
        object? set2Out,
        object? confirmedOut,
        int expectedCount,
        ILogger logger)
    {
        if (expectedCount <= 0 || set1Out is not Array arr1 || set2Out is not Array arr2)
            return [];

        int count = Math.Min(expectedCount, Math.Min(arr1.Length, arr2.Length));
        var confirmedArr = confirmedOut as Array;
        int lb1 = arr1.GetLowerBound(0);
        int lb2 = arr2.GetLowerBound(0);
        int lbConf = confirmedArr?.GetLowerBound(0) ?? 0;

        var pairs = new List<InterferencePairInfo>(count);
        for (int i = 0; i < count; i++)
        {
            string nameA = ResolveInterferingOccurrenceName(arr1.GetValue(lb1 + i), i + 1, logger);
            string nameB = ResolveInterferingOccurrenceName(arr2.GetValue(lb2 + i), i + 1, logger);
            bool? confirmed = null;
            if (confirmedArr is not null && i < confirmedArr.Length)
            {
                try
                {
                    object? rawConf = confirmedArr.GetValue(lbConf + i);
                    if (rawConf is not null)
                        confirmed = Convert.ToBoolean(rawConf);
                }
                catch (Exception ex)
                {
                    logger.LogDebug(ex, "Could not read ConfirmedInterference[{Index}].", i);
                }
            }
            pairs.Add(new InterferencePairInfo(nameA, nameB, confirmed));
        }

        return pairs;
    }

    private static string ResolveInterferingOccurrenceName(object? elem, int index, ILogger logger)
    {
        if (elem is null)
            return $"Occurrence_{index}";

        string direct = ComInterop.TryGetName(elem, "");
        if (!string.IsNullOrWhiteSpace(direct))
            return direct;

        try
        {
            dynamic d = elem;
            object? inner = d.Object;
            if (inner is not null)
            {
                string innerName = ComInterop.TryGetName(inner, "");
                if (!string.IsNullOrWhiteSpace(innerName))
                    return innerName;
            }
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Could not unwrap Reference.Object for interfering element #{Index}.", index);
        }

        return $"Occurrence_{index}";
    }

    public Task<OccurrenceTransformInfo> GetOccurrenceTransformAsync(string occurrenceName, CancellationToken ct = default) =>
        _session.RunOnStaAsync<OccurrenceTransformInfo>(() =>
        {
            if (string.IsNullOrWhiteSpace(occurrenceName))
                throw new ArgumentException("Occurrence name cannot be null or empty.", nameof(occurrenceName));

            dynamic assy = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(assy, "GetOccurrenceTransform", SeConstants.IgAssemblyDocument, SeConstants.IgSyncAssemblyDocument);
            dynamic occ = ReferenceResolver.FindOccurrence(assy, occurrenceName);
            return ReadOccurrenceTransform(occ, occurrenceName);
        }, ct);

    public Task<OccurrenceTransformInfo> SetOccurrenceTransformAsync(
        string occurrenceName,
        double xMm, double yMm, double zMm,
        double rotXDeg = 0, double rotYDeg = 0, double rotZDeg = 0,
        CancellationToken ct = default) =>
        _session.RunOnStaAsync<OccurrenceTransformInfo>(() =>
        {
            if (string.IsNullOrWhiteSpace(occurrenceName))
                throw new ArgumentException("Occurrence name cannot be null or empty.", nameof(occurrenceName));
            if (!double.IsFinite(xMm) || !double.IsFinite(yMm) || !double.IsFinite(zMm)
                || !double.IsFinite(rotXDeg) || !double.IsFinite(rotYDeg) || !double.IsFinite(rotZDeg))
                throw new ArgumentException("Occurrence transform coordinates and angles must be finite numbers.");

            dynamic assy = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(assy, "SetOccurrenceTransform", SeConstants.IgAssemblyDocument, SeConstants.IgSyncAssemblyDocument);
            dynamic occ = ReferenceResolver.FindOccurrence(assy, occurrenceName);
            occ.PutTransform(
                SeConstants.MmToM(xMm), SeConstants.MmToM(yMm), SeConstants.MmToM(zMm),
                SeConstants.DegToRad(rotXDeg), SeConstants.DegToRad(rotYDeg), SeConstants.DegToRad(rotZDeg));

            var actual = ReadOccurrenceTransform(occ, occurrenceName);
            if (Math.Abs(actual.OriginMm.X - xMm) > 0.05 ||
                Math.Abs(actual.OriginMm.Y - yMm) > 0.05 ||
                Math.Abs(actual.OriginMm.Z - zMm) > 0.05)
            {
                throw new InvalidOperationException(
                    $"SetOccurrenceTransform on '{occurrenceName}' did not move origin to ({xMm:F2}, {yMm:F2}, {zMm:F2}) mm (read back ({actual.OriginMm.X:F2}, {actual.OriginMm.Y:F2}, {actual.OriginMm.Z:F2}) mm; occurrence may be constrained by assembly mates or grounded).");
            }

            ReferenceResolver.FitActiveView(assy);
            return actual;
        }, ct);

    public Task<OperationResult> UpdateOccurrenceAsync(
        string occurrenceName,
        bool? visible = null,
        bool? includeInBom = null,
        bool delete = false,
        CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (string.IsNullOrWhiteSpace(occurrenceName))
                throw new ArgumentException("Occurrence name cannot be null or empty.", nameof(occurrenceName));
            if (!delete && visible is null && includeInBom is null)
                throw new ArgumentException("Specify at least one of visible, includeInBom, or delete=true.");

            dynamic assy = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(assy, "UpdateOccurrence", SeConstants.IgAssemblyDocument, SeConstants.IgSyncAssemblyDocument);
            dynamic occ = ReferenceResolver.FindOccurrence(assy, occurrenceName);
            string resolvedName = ComInterop.TryGetName(occ, occurrenceName);

            if (delete)
            {
                int before = (int)assy.Occurrences.Count;
                occ.Delete();
                int after = (int)assy.Occurrences.Count;
                if (after >= before)
                    throw new InvalidOperationException($"Solid Edge did not delete occurrence '{resolvedName}' (count remained {after}).");
                return new OperationResult(true, $"Deleted occurrence '{resolvedName}' from assembly.", resolvedName);
            }

            if (visible.HasValue)
                occ.Visible = visible.Value;
            if (includeInBom.HasValue)
                occ.IncludeInBom = includeInBom.Value;

            bool actualVis = (bool)occ.Visible;
            bool actualBom = (bool)occ.IncludeInBom;
            if (visible.HasValue && actualVis != visible.Value)
                throw new InvalidOperationException($"Solid Edge did not apply Visible={visible.Value} on occurrence '{resolvedName}' (remained {actualVis}).");
            if (includeInBom.HasValue && actualBom != includeInBom.Value)
                throw new InvalidOperationException($"Solid Edge did not apply IncludeInBom={includeInBom.Value} on occurrence '{resolvedName}' (remained {actualBom}).");

            return new OperationResult(
                true,
                $"Updated occurrence '{resolvedName}' (Visible={actualVis}, IncludeInBom={actualBom}).",
                resolvedName,
                new { Visible = actualVis, IncludeInBom = actualBom });
        }, ct);

    public Task<AssemblyBomResult> ExtractAssemblyBomAsync(bool recursive = true, bool includeExcluded = false, CancellationToken ct = default) =>
        _session.RunOnStaAsync<AssemblyBomResult>(() =>
        {
            dynamic assy = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(assy, "ExtractAssemblyBom", SeConstants.IgAssemblyDocument, SeConstants.IgSyncAssemblyDocument);
            string assyName = ComInterop.TryGetName(assy, "Assembly");
            var aggregated = new Dictionary<(int Level, string Key), (string PartName, string FilePath, int Qty, bool IsSub, string? DocNum, string? Title)>();
            var order = new List<(int Level, string Key)>();

            void Walk(dynamic occCollection, int level, int parentMultiplier)
            {
                if (level > 20)
                {
                    _logger.LogWarning("BOM recursion depth exceeded 20 at assembly '{AssyName}'; truncating deeper levels.", assyName);
                    return;
                }
                int count = (int)occCollection.Count;
                for (int i = 1; i <= count; i++)
                {
                    dynamic occ = occCollection.Item(i);
                    bool inBom = true;
                    try { inBom = (bool)occ.IncludeInBom; }
                    catch (Exception ex) { _logger.LogDebug(ex, "Could not read IncludeInBom on occurrence #{Index}.", i); }
                    if (!includeExcluded && !inBom)
                        continue;

                    string filePath = "";
                    try { filePath = (string?)occ.OccurrenceFileName ?? ""; }
                    catch (Exception ex) { _logger.LogDebug(ex, "Could not read OccurrenceFileName on occurrence #{Index}.", i); }
                    string partName = !string.IsNullOrWhiteSpace(filePath)
                        ? Path.GetFileNameWithoutExtension(filePath)
                        : ComInterop.TryGetName(occ, $"Occurrence_{i}");
                    bool isSub = false;
                    try { isSub = (bool)occ.Subassembly; }
                    catch (Exception ex) { _logger.LogDebug(ex, "Could not read Subassembly flag on '{PartName}'.", partName); }
                    int localQty = 1;
                    try { localQty = Math.Max(1, (int)occ.Quantity); }
                    catch (Exception ex) { _logger.LogDebug(ex, "Could not read Quantity on '{PartName}'.", partName); }
                    int effectiveQty = localQty * parentMultiplier;

                    string key = (!string.IsNullOrWhiteSpace(filePath) ? filePath : partName).ToUpperInvariant();
                    var mapKey = (level, key);
                    if (aggregated.TryGetValue(mapKey, out var existing))
                    {
                        aggregated[mapKey] = (existing.PartName, existing.FilePath, existing.Qty + effectiveQty, existing.IsSub, existing.DocNum, existing.Title);
                    }
                    else
                    {
                        string? docNum = null;
                        string? title = null;
                        try
                        {
                            dynamic? occDoc = occ.OccurrenceDocument;
                            if (occDoc is not null)
                            {
                                try { docNum = Convert.ToString(occDoc.Properties("ProjectInformation").Item("Document Number").Value); }
                                catch (Exception ex) { _logger.LogDebug(ex, "Could not read Document Number for '{PartName}'.", partName); }
                                try { title = Convert.ToString(occDoc.Properties("SummaryInformation").Item("Title").Value); }
                                catch (Exception ex) { _logger.LogDebug(ex, "Could not read Title for '{PartName}'.", partName); }
                            }
                        }
                        catch (Exception ex)
                        {
                            _logger.LogDebug(ex, "Could not access OccurrenceDocument properties for '{PartName}'.", partName);
                        }

                        aggregated[mapKey] = (partName, filePath, effectiveQty, isSub,
                            string.IsNullOrWhiteSpace(docNum) ? null : docNum,
                            string.IsNullOrWhiteSpace(title) ? null : title);
                        order.Add(mapKey);
                    }

                    if (recursive && isSub)
                    {
                        try
                        {
                            dynamic? subDoc = occ.OccurrenceDocument;
                            if (subDoc is not null)
                                Walk(subDoc.Occurrences, level + 1, effectiveQty);
                        }
                        catch (Exception ex)
                        {
                            _logger.LogWarning(ex, "Could not traverse subassembly '{PartName}' during BOM extraction.", partName);
                        }
                    }
                }
            }

            Walk(assy.Occurrences, 1, 1);

            var items = new List<BomItemInfo>(order.Count);
            int totalQty = 0;
            for (int i = 0; i < order.Count; i++)
            {
                var k = order[i];
                var e = aggregated[k];
                // Avoid double-counting parent subassemblies alongside their expanded children when recursive=true
                if (!recursive || !e.IsSub)
                    totalQty += e.Qty;
                items.Add(new BomItemInfo(i + 1, k.Level, e.PartName, e.FilePath, e.Qty, e.IsSub, e.DocNum, e.Title));
            }

            return new AssemblyBomResult(assyName, items.Count, totalQty, items);
        }, ct);

    private OccurrenceTransformInfo ReadOccurrenceTransform(dynamic occ, string fallbackName)
    {
        double ox = 0, oy = 0, oz = 0, ax = 0, ay = 0, az = 0;
        occ.GetTransform(ref ox, ref oy, ref oz, ref ax, ref ay, ref az);
        bool visible = true;
        bool includeInBom = true;
        bool isSub = false;
        try { visible = (bool)occ.Visible; } catch (Exception ex) { _logger.LogDebug(ex, "Could not read Visible for '{Name}'.", fallbackName); }
        try { includeInBom = (bool)occ.IncludeInBom; } catch (Exception ex) { _logger.LogDebug(ex, "Could not read IncludeInBom for '{Name}'.", fallbackName); }
        try { isSub = (bool)occ.Subassembly; } catch (Exception ex) { _logger.LogDebug(ex, "Could not read Subassembly for '{Name}'.", fallbackName); }

        return new OccurrenceTransformInfo(
            ComInterop.TryGetName(occ, fallbackName),
            new Point3D(Math.Round(SeConstants.MToMm(ox), 4), Math.Round(SeConstants.MToMm(oy), 4), Math.Round(SeConstants.MToMm(oz), 4)),
            Math.Round(SeConstants.RadToDeg(ax), 4),
            Math.Round(SeConstants.RadToDeg(ay), 4),
            Math.Round(SeConstants.RadToDeg(az), 4),
            visible,
            includeInBom,
            isSub);
    }

    // === Tier 3: Axial Mates, Occurrence Patterns, AutoExplode, Configurations & Grounding ===

    public Task<OperationResult> AddAxialMateAsync(AxialMateRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (string.IsNullOrWhiteSpace(request.Occurrence1Name))
                throw new ArgumentException("Occurrence1Name cannot be empty.", nameof(request));
            if (string.IsNullOrWhiteSpace(request.Occurrence2Name))
                throw new ArgumentException("Occurrence2Name cannot be empty.", nameof(request));
            if (string.Equals(request.Occurrence1Name.Trim(), request.Occurrence2Name.Trim(), StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Cannot create an axial mate between an occurrence and itself.", nameof(request));
            if (request.Face1Index < 0)
                throw new ArgumentOutOfRangeException(nameof(request), "Face1Index must be 0 (auto-detect cylindrical face) or a 1-based face index.");
            if (request.Face2Index < 0)
                throw new ArgumentOutOfRangeException(nameof(request), "Face2Index must be 0 (auto-detect cylindrical face) or a 1-based face index.");

            dynamic assy = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(assy, "AddAxialMate", SeConstants.IgAssemblyDocument, SeConstants.IgSyncAssemblyDocument);
            dynamic occ1 = ReferenceResolver.FindOccurrence(assy, request.Occurrence1Name);
            dynamic occ2 = ReferenceResolver.FindOccurrence(assy, request.Occurrence2Name);

            string resolvedName1 = ComInterop.TryGetName(occ1, request.Occurrence1Name);
            string resolvedName2 = ComInterop.TryGetName(occ2, request.Occurrence2Name);
            if (string.Equals(resolvedName1, resolvedName2, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException($"Cannot create an axial mate between an occurrence and itself (both resolved to '{resolvedName1}').", nameof(request));

            var (face1, resolvedIdx1) = ResolveAxialFace((object)occ1, resolvedName1, request.Face1Index);
            var (face2, resolvedIdx2) = ResolveAxialFace((object)occ2, resolvedName2, request.Face2Index);

            // Create both COM references before mutating occ2's ground state
            dynamic ref1 = assy.CreateReference(occ1, face1);
            dynamic ref2 = assy.CreateReference(occ2, face2);

            if (request.UngroundSecond)
                RemoveGroundRelations(occ2, _logger);

            dynamic? rel = assy.Relations3d.AddAxial(ref2, ref1, !request.FlipAlignment);
            if (rel is null)
                throw new InvalidOperationException($"Solid Edge failed to create Axial mate between '{resolvedName1}' and '{resolvedName2}'.");

            bool actualFixedRotate;
            try
            {
                rel.FixedRotate = request.FixedRotate;
                actualFixedRotate = (bool)rel.FixedRotate;
                ReferenceResolver.ValidateRelationStatus(rel, "AxialMate");
            }
            catch
            {
                try { rel.Delete(); }
                catch (Exception delEx) { _logger.LogWarning(delEx, "Could not delete unsolved AxialMate after failure."); }
                throw;
            }
            var transformAfter = ReadOccurrenceTransform(occ2, resolvedName2);
            ReferenceResolver.FitActiveView(assy);

            return new OperationResult(
                true,
                $"Added Axial mate between '{resolvedName1}' (face #{resolvedIdx1}) and '{resolvedName2}' (face #{resolvedIdx2}, FixedRotate={actualFixedRotate}).",
                ComInterop.TryGetName(rel, "AxialMate"),
                new { Face1Index = resolvedIdx1, Face2Index = resolvedIdx2, FixedRotate = actualFixedRotate, Occurrence2OriginMm = transformAfter.OriginMm });
        }, ct);

    public Task<OperationResult> PatternOccurrenceAsync(OccurrencePatternRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            // Hoist all validation before touching COM
            if (string.IsNullOrWhiteSpace(request.SourceOccurrenceName))
                throw new ArgumentException("SourceOccurrenceName cannot be empty.", nameof(request));
            if (!Enum.IsDefined(request.Mode))
                throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported occurrence pattern mode: {request.Mode}.");

            int expectedNew;
            if (request.Mode == OccurrencePatternMode.Linear)
            {
                if (request.CountX < 1 || request.CountY < 1 || (request.CountX == 1 && request.CountY == 1))
                    throw new ArgumentOutOfRangeException(nameof(request), "Linear occurrence pattern requires CountX >= 1, CountY >= 1, and at least 2 total instances.");
                if (!double.IsFinite(request.SpacingXMm) || !double.IsFinite(request.SpacingYMm))
                    throw new ArgumentOutOfRangeException(nameof(request), "Linear pattern spacings must be finite numbers.");
                if (request.CountX > 1 && Math.Abs(request.SpacingXMm) < 1e-4)
                    throw new ArgumentOutOfRangeException(nameof(request), "SpacingXMm must be non-zero when CountX > 1.");
                if (request.CountY > 1 && Math.Abs(request.SpacingYMm) < 1e-4)
                    throw new ArgumentOutOfRangeException(nameof(request), "SpacingYMm must be non-zero when CountY > 1.");
                expectedNew = (request.CountX * request.CountY) - 1;
            }
            else
            {
                if (request.CircularCount < 2)
                    throw new ArgumentOutOfRangeException(nameof(request), "Circular occurrence pattern requires CircularCount >= 2.");
                if (!double.IsFinite(request.RadiusMm) || request.RadiusMm <= 0)
                    throw new ArgumentOutOfRangeException(nameof(request), "Circular pattern RadiusMm must be a finite positive number.");
                if (!double.IsFinite(request.CenterXMm) || !double.IsFinite(request.CenterYMm) || !double.IsFinite(request.StartAngleDeg) || !double.IsFinite(request.TotalAngleDeg) || Math.Abs(request.TotalAngleDeg) < 1e-4)
                    throw new ArgumentOutOfRangeException(nameof(request), "Circular pattern center and angle parameters must be finite (TotalAngleDeg non-zero).");
                expectedNew = request.CircularCount - 1;
            }

            dynamic assy = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(assy, "PatternOccurrence", SeConstants.IgAssemblyDocument, SeConstants.IgSyncAssemblyDocument);
            dynamic srcOcc = ReferenceResolver.FindOccurrence(assy, request.SourceOccurrenceName);
            string filePath = ComInterop.SanitizeBstr((object?)srcOcc.OccurrenceFileName);
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
                throw new FileNotFoundException($"Source occurrence file not found on disk: '{filePath}'.", filePath);

            int beforeCount = (int)assy.Occurrences.Count;
            double ox = 0, oy = 0, oz = 0, ax = 0, ay = 0, az = 0;
            srcOcc.GetTransform(ref ox, ref oy, ref oz, ref ax, ref ay, ref az);

            var created = new List<string>(expectedNew);
            if (request.Mode == OccurrencePatternMode.Linear)
            {
                for (int ix = 0; ix < request.CountX; ix++)
                {
                    for (int iy = 0; iy < request.CountY; iy++)
                    {
                        if (ix == 0 && iy == 0) continue;
                        double nx = ox + SeConstants.MmToM(ix * request.SpacingXMm);
                        double ny = oy + SeConstants.MmToM(iy * request.SpacingYMm);
                        dynamic? occ = assy.Occurrences.AddWithTransform(filePath, nx, ny, oz, ax, ay, az);
                        if (occ is null)
                            throw new InvalidOperationException($"Solid Edge failed to place linear pattern instance ({ix},{iy}).");
                        created.Add(ComInterop.TryGetName(occ, $"Pattern_{ix}_{iy}"));
                    }
                }
            }
            else
            {
                bool fullCircle = Math.Abs(Math.Abs(request.TotalAngleDeg) - 360.0) < 1e-4;
                double stepDeg = fullCircle
                    ? request.TotalAngleDeg / request.CircularCount
                    : request.TotalAngleDeg / (request.CircularCount - 1);

                double cxM = SeConstants.MmToM(request.CenterXMm);
                double cyM = SeConstants.MmToM(request.CenterYMm);
                double rM = SeConstants.MmToM(request.RadiusMm);

                for (int i = 0; i < request.CircularCount; i++)
                {
                    double posRad = SeConstants.DegToRad(request.StartAngleDeg + i * stepDeg);
                    double deltaRotRad = SeConstants.DegToRad(i * stepDeg);
                    double nx = cxM + rM * Math.Cos(posRad);
                    double ny = cyM + rM * Math.Sin(posRad);
                    double naz = request.RotateWithPattern ? az + deltaRotRad : az;
                    if (i == 0)
                    {
                        if (Math.Abs(nx - ox) > 1e-5 || Math.Abs(ny - oy) > 1e-5 || Math.Abs(naz - az) > 1e-5)
                            srcOcc.PutTransform(nx, ny, oz, ax, ay, naz);
                        continue;
                    }
                    dynamic? occ = assy.Occurrences.AddWithTransform(filePath, nx, ny, oz, ax, ay, naz);
                    if (occ is null)
                        throw new InvalidOperationException($"Solid Edge failed to place circular pattern instance #{i}.");
                    created.Add(ComInterop.TryGetName(occ, $"CircPattern_{i}"));
                }
            }

            int afterCount = (int)assy.Occurrences.Count;
            if (afterCount != beforeCount + expectedNew)
                throw new InvalidOperationException($"Expected {beforeCount + expectedNew} occurrences after {request.Mode} pattern, but assembly has {afterCount}.");

            ReferenceResolver.FitActiveView(assy);
            return new OperationResult(
                true,
                $"Created {request.Mode} occurrence pattern from '{request.SourceOccurrenceName}' ({created.Count} new instance(s) added).",
                request.SourceOccurrenceName,
                new { CreatedOccurrences = created, TotalOccurrences = afterCount });
        }, ct);

    public Task<OperationResult> AutoExplodeAssemblyAsync(
        double spreadDistanceMm = 50.0,
        bool byIndividualPart = true,
        bool bindAllSubassemblies = false,
        CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (!double.IsFinite(spreadDistanceMm) || spreadDistanceMm <= 0)
                throw new ArgumentOutOfRangeException(nameof(spreadDistanceMm), "Spread distance must be a finite positive number.");

            dynamic assy = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(assy, "AutoExplodeAssembly", SeConstants.IgAssemblyDocument, SeConstants.IgSyncAssemblyDocument);
            int occCount = (int)assy.Occurrences.Count;
            if (occCount < 2)
                throw new InvalidOperationException("AutoExplode requires at least 2 occurrences in the active assembly.");

            // Snapshot pre-explode origins to verify observable displacement post-condition
            var beforeOrigins = new (double X, double Y, double Z)[occCount];
            for (int i = 1; i <= occCount; i++)
            {
                double ox = 0, oy = 0, oz = 0, ax = 0, ay = 0, az = 0;
                assy.Occurrences.Item(i).GetTransform(ref ox, ref oy, ref oz, ref ax, ref ay, ref az);
                beforeOrigins[i - 1] = (ox, oy, oz);
            }

            dynamic app = _session.GetApplicationOnSta();
            int technique = byIndividualPart ? SeConstants.SeByIndividualPart : SeConstants.SeBySubassemblyLevel;
            object?[] callArgs =
            [
                SeConstants.SeTopLevelAssembly,
                bindAllSubassemblies,
                technique,
                "",
                SeConstants.MmToM(spreadDistanceMm),
                ComInterop.NullDispatch
            ];
            WithActiveWindow((object)app, _ =>
            {
                ComInterop.InvokeByRef((object)assy, "AutoExplode", [3], _logger, callArgs);
                try { app.DoIdle(); }
                catch (Exception ex) { _logger.LogDebug(ex, "app.DoIdle() threw after AutoExplode."); }
                return true;
            });
            string statusMsg = ComInterop.SanitizeBstr(callArgs[3]);

            int movedCount = 0;
            for (int i = 1; i <= occCount; i++)
            {
                double ox = 0, oy = 0, oz = 0, ax = 0, ay = 0, az = 0;
                assy.Occurrences.Item(i).GetTransform(ref ox, ref oy, ref oz, ref ax, ref ay, ref az);
                var prev = beforeOrigins[i - 1];
                if (Math.Abs(ox - prev.X) > 1e-5 || Math.Abs(oy - prev.Y) > 1e-5 || Math.Abs(oz - prev.Z) > 1e-5)
                    movedCount++;
            }

            // Solid Edge AutoExplode updates the ERA/Explode display state and returns a success status string
            // even when design-mode Occurrence.GetTransform coordinates are unchanged.
            bool reportedSuccess = statusMsg.Contains("success", StringComparison.OrdinalIgnoreCase);
            if (!string.IsNullOrEmpty(statusMsg) && !reportedSuccess)
                throw new InvalidOperationException($"Solid Edge AutoExplode reported error: '{statusMsg}'.");
            if (movedCount == 0 && !reportedSuccess)
                throw new InvalidOperationException("Solid Edge AutoExplode did not displace any occurrences and did not report success.");

            ReferenceResolver.FitActiveView(assy);
            return new OperationResult(
                true,
                $"Auto-exploded assembly (spread {spreadDistanceMm:F2} mm, {movedCount} occurrence(s) displaced, technique: {(byIndividualPart ? "ByIndividualPart" : "BySubassemblyLevel")}).",
                null,
                new { Status = statusMsg, SpreadDistanceMm = spreadDistanceMm, DisplacedOccurrences = movedCount });
        }, ct);

    public Task<AssemblyConfigurationResult> ManageAssemblyConfigurationAsync(
        AssemblyConfigAction action,
        string? name = null,
        CancellationToken ct = default) =>
        _session.RunOnStaAsync<AssemblyConfigurationResult>(() =>
        {
            // Hoist all parameter validation before touching COM
            if (!Enum.IsDefined(action))
                throw new ArgumentOutOfRangeException(nameof(action), $"Unsupported assembly configuration action: {action}.");
            if ((action == AssemblyConfigAction.Add || action == AssemblyConfigAction.Apply) && string.IsNullOrWhiteSpace(name))
                throw new ArgumentException($"Configuration name is required when action is {action}.", nameof(name));

            dynamic assy = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(assy, "ManageAssemblyConfiguration", SeConstants.IgAssemblyDocument, SeConstants.IgSyncAssemblyDocument);
            string trimmedName = name?.Trim() ?? "";
            string msg;

            switch (action)
            {
                case AssemblyConfigAction.List:
                    msg = "Listed assembly configurations.";
                    break;
                case AssemblyConfigAction.Add:
                    string docPath = "";
                    try { docPath = (string?)assy.FullName ?? ""; }
                    catch (Exception ex) { _logger.LogDebug(ex, "Could not read AssemblyDocument.FullName."); }
                    if (string.IsNullOrWhiteSpace(docPath) || !File.Exists(docPath))
                        throw new InvalidOperationException("Save the assembly (.asm) to disk before adding a configuration (Solid Edge writes .cfg alongside the saved assembly).");
                    assy.Configurations.Add(trimmedName);
                    msg = $"Added assembly configuration '{trimmedName}'.";
                    break;
                case AssemblyConfigAction.Apply:
                    assy.Configurations.Apply(trimmedName);
                    msg = $"Applied assembly configuration '{trimmedName}'.";
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(action), $"Unsupported assembly configuration action: {action}.");
            }

            dynamic configs = assy.Configurations;
            int count = (int)configs.Count;
            var names = new List<string>(count);
            for (int i = 1; i <= count; i++)
                names.Add(ComInterop.TryGetName(configs.Item(i), $"Config_{i}"));

            string active = "";
            try { active = (string?)assy.ActiveConfiguration ?? ""; }
            catch (Exception ex) { _logger.LogDebug(ex, "Could not read AssemblyDocument.ActiveConfiguration."); }

            if (action == AssemblyConfigAction.Add && !names.Contains(trimmedName, StringComparer.OrdinalIgnoreCase))
                throw new InvalidOperationException($"Solid Edge did not register configuration '{trimmedName}'.");
            if (action == AssemblyConfigAction.Apply && !string.Equals(active, trimmedName, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"Solid Edge did not activate configuration '{trimmedName}' (active is '{active}').");

            return new AssemblyConfigurationResult(active, names, msg);
        }, ct);

    public Task<OperationResult> SetOccurrenceGroundedAsync(string occurrenceName, bool grounded, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (string.IsNullOrWhiteSpace(occurrenceName))
                throw new ArgumentException("Occurrence name cannot be empty.", nameof(occurrenceName));

            dynamic assy = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(assy, "SetOccurrenceGrounded", SeConstants.IgAssemblyDocument, SeConstants.IgSyncAssemblyDocument);
            dynamic occ = ReferenceResolver.FindOccurrence(assy, occurrenceName);

            if (grounded)
            {
                var existingGrounds = FindGroundRelations(occ, _logger);
                dynamic? firstSuppressed = null;
                int activeCount = 0;
                foreach (dynamic gr in existingGrounds)
                {
                    bool isSuppressed = false;
                    try { isSuppressed = (bool)gr.Suppressed; }
                    catch (Exception ex) { _logger.LogDebug(ex, "Could not read GroundRelation.Suppressed."); }
                    if (isSuppressed)
                        firstSuppressed ??= gr;
                    else
                        activeCount++;
                }

                if (activeCount > 0)
                {
                    return new OperationResult(
                        true,
                        $"Occurrence '{occurrenceName}' is already grounded.",
                        occurrenceName,
                        new { Grounded = true, Changed = false, ExistingGroundRelations = activeCount });
                }

                if (firstSuppressed is not null)
                {
                    firstSuppressed.Suppressed = false;
                    ReferenceResolver.ValidateRelationStatus(firstSuppressed, "Ground");
                    return new OperationResult(
                        true,
                        $"Re-enabled suppressed ground relation on occurrence '{occurrenceName}'.",
                        ComInterop.TryGetName(firstSuppressed, "Ground"),
                        new { Grounded = true, Changed = true });
                }

                dynamic? rel = assy.Relations3d.AddGround(occ);
                if (rel is null)
                    throw new InvalidOperationException($"Solid Edge failed to ground occurrence '{occurrenceName}'.");
                ReferenceResolver.ValidateRelationStatus(rel, "Ground");
                return new OperationResult(
                    true,
                    $"Grounded occurrence '{occurrenceName}'.",
                    ComInterop.TryGetName(rel, "Ground"),
                    new { Grounded = true, Changed = true });
            }

            int removed = RemoveGroundRelations(occ, _logger);
            return new OperationResult(
                true,
                removed > 0
                    ? $"Ungrounded occurrence '{occurrenceName}' (removed {removed} ground relation(s))."
                    : $"Occurrence '{occurrenceName}' was already ungrounded.",
                occurrenceName,
                new { Grounded = false, Changed = removed > 0, RemovedGroundRelations = removed });
        }, ct);

    // === Tier 5: Adjustable Subassemblies, Family of Assemblies & Alternate Position Assemblies ===

    public Task<OperationResult> SetSubassemblyAdjustableAsync(string occurrenceName, bool adjustable, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (string.IsNullOrWhiteSpace(occurrenceName))
                throw new ArgumentException("Occurrence name cannot be empty.", nameof(occurrenceName));

            dynamic assy = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(assy, "SetSubassemblyAdjustable", SeConstants.IgAssemblyDocument, SeConstants.IgSyncAssemblyDocument);
            dynamic occ = ReferenceResolver.FindOccurrence(assy, occurrenceName);

            bool isSubassembly = false;
            try { isSubassembly = (bool)occ.Subassembly; }
            catch (Exception ex) { _logger.LogDebug(ex, "Could not read Occurrence.Subassembly for '{Name}'.", occurrenceName); }
            if (!isSubassembly)
                throw new InvalidOperationException($"Occurrence '{occurrenceName}' is not a subassembly; only subassembly occurrences can be made adjustable.");

            dynamic app = _session.GetApplicationOnSta();
            bool actual = WithActiveWindow<bool>((object)app, _ =>
            {
                occ.Adjustable = adjustable;
                try { app.DoIdle(); }
                catch (Exception ex) { _logger.LogDebug(ex, "app.DoIdle() threw after setting Adjustable on '{Name}'.", occurrenceName); }
                bool state = (bool)occ.Adjustable;
                if (state != adjustable)
                {
                    try { assy.UpdateAll(); }
                    catch (Exception ex) { _logger.LogDebug(ex, "assy.UpdateAll() threw while toggling Adjustable on '{Name}'.", occurrenceName); }
                    try { app.DoIdle(); }
                    catch (Exception ex) { _logger.LogDebug(ex, "Second app.DoIdle() threw while toggling Adjustable on '{Name}'.", occurrenceName); }
                    state = (bool)occ.Adjustable;
                }
                return state;
            });
            if (actual != adjustable)
                throw new InvalidOperationException(
                    $"Solid Edge did not change adjustable state of subassembly '{occurrenceName}' to {adjustable} (remains {actual}; ensure the subassembly has ungrounded/mated degrees of freedom).");

            return new OperationResult(
                true,
                $"Set subassembly '{occurrenceName}' adjustable={actual}.",
                occurrenceName,
                new { OccurrenceName = occurrenceName, Adjustable = actual });
        }, ct);

    public Task<AssemblyFamilyResult> CreateAssemblyFamilyAsync(
        string firstMemberName,
        string secondMemberName,
        bool isAlternatePosition = false,
        CancellationToken ct = default) =>
        _session.RunOnStaAsync<AssemblyFamilyResult>(() =>
        {
            if (string.IsNullOrWhiteSpace(firstMemberName))
                throw new ArgumentException("First member name cannot be empty.", nameof(firstMemberName));
            if (string.IsNullOrWhiteSpace(secondMemberName))
                throw new ArgumentException("Second member name cannot be empty.", nameof(secondMemberName));
            string first = firstMemberName.Trim();
            string second = secondMemberName.Trim();
            if (string.Equals(first, second, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("FirstMemberName and SecondMemberName must be distinct.", nameof(secondMemberName));

            dynamic assy = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(assy, "CreateAssemblyFamily", SeConstants.IgAssemblyDocument, SeConstants.IgSyncAssemblyDocument);

            string docPath = "";
            try { docPath = ComInterop.SanitizeBstr((string?)assy.FullName); }
            catch (Exception ex) { _logger.LogDebug(ex, "Could not read AssemblyDocument.FullName."); }
            if (string.IsNullOrWhiteSpace(docPath) || !File.Exists(docPath))
                throw new InvalidOperationException("Save the assembly (.asm) to disk before converting it into a Family of Assemblies or Alternate Position Assembly.");

            AssemblyFamilyResult existing = ReadAssemblyFamilyState((object)assy, _logger);
            if (existing.IsFamilyOfAssemblies || existing.IsAlternatePosition)
                throw new InvalidOperationException("Active assembly is already a Family of Assemblies or Alternate Position Assembly. Use cad_manage_assembly_family_member to manage members.");

            assy.CreateFamilyFile(first, second, isAlternatePosition);

            AssemblyFamilyResult snapshot = ReadAssemblyFamilyState((object)assy, _logger);
            if (isAlternatePosition && !snapshot.IsAlternatePosition)
                throw new InvalidOperationException("Solid Edge CreateFamilyFile did not mark the assembly as an Alternate Position Assembly.");
            if (!isAlternatePosition && !snapshot.IsFamilyOfAssemblies)
                throw new InvalidOperationException("Solid Edge CreateFamilyFile did not mark the assembly as a Family of Assemblies.");
            if (snapshot.Members.Count < 2 ||
                !snapshot.Members.Contains(first, StringComparer.OrdinalIgnoreCase) ||
                !snapshot.Members.Contains(second, StringComparer.OrdinalIgnoreCase))
                throw new InvalidOperationException($"Expected assembly family members '{first}' and '{second}' after creation, found [{string.Join(", ", snapshot.Members)}].");

            string kind = isAlternatePosition ? "Alternate Position Assembly" : "Family of Assemblies";
            return snapshot with { Message = $"Created {kind} with initial members '{first}' and '{second}' (active: '{snapshot.ActiveMember}')." };
        }, ct);

    public Task<AssemblyFamilyResult> ManageAssemblyFamilyMemberAsync(
        AssemblyFamilyMemberAction action,
        string? memberName = null,
        string? newName = null,
        CancellationToken ct = default) =>
        _session.RunOnStaAsync<AssemblyFamilyResult>(() =>
        {
            if (!Enum.IsDefined(action))
                throw new ArgumentOutOfRangeException(nameof(action), $"Unsupported AssemblyFamilyMemberAction '{action}'.");
            if (action != AssemblyFamilyMemberAction.List && string.IsNullOrWhiteSpace(memberName))
                throw new ArgumentException($"Member name is required for action '{action}'.", nameof(memberName));
            if (action == AssemblyFamilyMemberAction.Rename && string.IsNullOrWhiteSpace(newName))
                throw new ArgumentException("New member name is required for action 'Rename'.", nameof(newName));
            if (action == AssemblyFamilyMemberAction.Rename &&
                string.Equals(memberName!.Trim(), newName!.Trim(), StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("New member name must differ from the current member name.", nameof(newName));

            dynamic assy = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(assy, "ManageAssemblyFamilyMember", SeConstants.IgAssemblyDocument, SeConstants.IgSyncAssemblyDocument);

            AssemblyFamilyResult before = ReadAssemblyFamilyState((object)assy, _logger);
            if (!before.IsFamilyOfAssemblies && !before.IsAlternatePosition)
                throw new InvalidOperationException("Active assembly is not a Family of Assemblies or Alternate Position Assembly. Call cad_create_assembly_family first.");

            dynamic fm = assy.AssemblyFamilyMembers;
            string trimmed = memberName?.Trim() ?? "";
            string trimmedNew = newName?.Trim() ?? "";
            string msg;

            switch (action)
            {
                case AssemblyFamilyMemberAction.List:
                    msg = $"Listed {before.Members.Count} assembly family member(s) (active: '{before.ActiveMember}').";
                    return before with { Message = msg };
                case AssemblyFamilyMemberAction.Add:
                    fm.NewMember(trimmed);
                    msg = $"Added assembly family member '{trimmed}'.";
                    break;
                case AssemblyFamilyMemberAction.Activate:
                    fm.ActivateMember(trimmed);
                    msg = $"Activated assembly family member '{trimmed}'.";
                    break;
                case AssemblyFamilyMemberAction.Rename:
                    assy.Save();
                    fm.RenameMember(trimmed, trimmedNew);
                    msg = $"Renamed assembly family member '{trimmed}' to '{trimmedNew}'.";
                    break;
                case AssemblyFamilyMemberAction.Delete:
                    fm.DeleteMember(trimmed);
                    msg = $"Deleted assembly family member '{trimmed}'.";
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(action), $"Unsupported action '{action}'.");
            }

            AssemblyFamilyResult after = ReadAssemblyFamilyState((object)assy, _logger);
            if (action == AssemblyFamilyMemberAction.Add && !after.Members.Contains(trimmed, StringComparer.OrdinalIgnoreCase))
                throw new InvalidOperationException($"Solid Edge did not register new assembly family member '{trimmed}'.");
            if (action == AssemblyFamilyMemberAction.Activate && !string.Equals(after.ActiveMember, trimmed, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"Solid Edge did not activate assembly family member '{trimmed}' (active is '{after.ActiveMember}').");
            if (action == AssemblyFamilyMemberAction.Rename &&
                (!after.Members.Contains(trimmedNew, StringComparer.OrdinalIgnoreCase) ||
                 after.Members.Contains(trimmed, StringComparer.OrdinalIgnoreCase)))
                throw new InvalidOperationException($"Solid Edge did not rename assembly family member '{trimmed}' to '{trimmedNew}' (members: [{string.Join(", ", after.Members)}]).");
            if (action == AssemblyFamilyMemberAction.Delete && after.Members.Contains(trimmed, StringComparer.OrdinalIgnoreCase))
                throw new InvalidOperationException($"Solid Edge did not delete assembly family member '{trimmed}'.");

            return after with { Message = msg };
        }, ct);

    private static AssemblyFamilyResult ReadAssemblyFamilyState(object assyObj, ILogger logger)
    {
        dynamic assy = assyObj;
        bool isFamily = false;
        bool isAltPos = false;
        try { isFamily = (bool)assy.IsFileFamilyByDocument; }
        catch (Exception ex) { logger.LogDebug(ex, "Could not read IsFileFamilyByDocument."); }
        try { isAltPos = (bool)assy.IsFileAlternatePositionByDocument; }
        catch (Exception ex) { logger.LogDebug(ex, "Could not read IsFileAlternatePositionByDocument."); }

        var members = new List<string>();
        string active = "";
        if (isFamily || isAltPos)
        {
            dynamic fm = assy.AssemblyFamilyMembers;
            int count = (int)fm.Count;
            for (int i = 1; i <= count; i++)
            {
                string mName = ComInterop.SanitizeBstr((string?)fm.Item(i).MemberName);
                if (!string.IsNullOrWhiteSpace(mName))
                    members.Add(mName);
            }
            try { active = ComInterop.SanitizeBstr((string?)fm.ActiveMember); }
            catch (Exception ex) { logger.LogDebug(ex, "Could not read AssemblyFamilyMembers.ActiveMember."); }
        }

        return new AssemblyFamilyResult(isFamily, isAltPos, active, members, "");
    }

    private static (object Face, int FaceIndex) ResolveAxialFace(object occObj, string occName, int requestedFaceIndex)
    {
        dynamic occ = occObj;
        dynamic partDoc = occ.OccurrenceDocument;
        dynamic model = ReferenceResolver.GetPrimaryModel(partDoc, requireBody: true);
        dynamic faces = model.Body.Faces(SeConstants.IgQueryAll);
        int faceCount = (int)faces.Count;

        if (requestedFaceIndex > 0)
        {
            if (requestedFaceIndex > faceCount)
                throw new ArgumentOutOfRangeException(nameof(requestedFaceIndex),
                    $"Face index {requestedFaceIndex} is out of range (1..{faceCount}) on occurrence '{occName}'.");
            dynamic f = faces.Item(requestedFaceIndex);
            int gType = Convert.ToInt32(f.Geometry.Type);
            if (gType != SeConstants.GntCylinder && gType != SeConstants.GntCone)
                throw new ArgumentException($"Face #{requestedFaceIndex} on '{occName}' is not cylindrical or conical (cannot be used for an Axial mate).");
            return (f, requestedFaceIndex);
        }

        for (int i = 1; i <= faceCount; i++)
        {
            dynamic f = faces.Item(i);
            int gType = Convert.ToInt32(f.Geometry.Type);
            if (gType == SeConstants.GntCylinder || gType == SeConstants.GntCone)
                return (f, i);
        }

        throw new InvalidOperationException($"No cylindrical or conical B-rep face was found on occurrence '{occName}'.");
    }

    private static List<dynamic> FindGroundRelations(dynamic occ, ILogger logger)
    {
        dynamic rels = occ.Relations3d;
        int count = (int)rels.Count;
        var found = new List<dynamic>();
        for (int i = 1; i <= count; i++)
        {
            dynamic r = rels.Item(i);
            bool hasType = false;
            int objType = 0;
            try { objType = Convert.ToInt32(r.Type); hasType = true; }
            catch (Exception ex) { logger.LogDebug(ex, "Could not read Relation3d.Type on relation #{Index}.", i); }

            if (hasType)
            {
                if (objType == SeConstants.IgGroundRelation3d)
                    found.Add(r);
            }
            else
            {
                string typeName = ComInterop.TryGetName(r, "");
                if (typeName.Contains("Ground", StringComparison.OrdinalIgnoreCase))
                    found.Add(r);
            }
        }
        return found;
    }

    private static int RemoveGroundRelations(dynamic occ, ILogger logger)
    {
        var toDelete = FindGroundRelations(occ, logger);
        foreach (dynamic r in toDelete)
            r.Delete();
        return toDelete.Count;
    }
}
