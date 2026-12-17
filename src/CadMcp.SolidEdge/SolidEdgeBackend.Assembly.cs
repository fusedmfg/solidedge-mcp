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
            dynamic doc = string.IsNullOrWhiteSpace(templatePath)
                ? app.Documents.Add(SeConstants.ProgIdAssemblyDocument)
                : app.Documents.Add(SeConstants.ProgIdAssemblyDocument, templatePath);
            _pendingNewBody = false;
            return DescribeDocument(doc);
        }, ct);

    public Task<AssemblyOccurrenceInfo> AddAssemblyOccurrenceAsync(string filePath, double xMm = 0, double yMm = 0, double zMm = 0, CancellationToken ct = default) =>
        _session.RunOnStaAsync<AssemblyOccurrenceInfo>(() =>
        {
            string full = Path.GetFullPath(filePath);
            if (!File.Exists(full))
                throw new FileNotFoundException($"Part/sub-assembly file not found: {full}", full);

            dynamic assy = GetActiveDoc();
            dynamic occ = assy.Occurrences.AddByFilename(full);

            if (Math.Abs(xMm) > 1e-6 || Math.Abs(yMm) > 1e-6 || Math.Abs(zMm) > 1e-6)
                occ.PutOrigin(SeConstants.MmToM(xMm), SeConstants.MmToM(yMm), SeConstants.MmToM(zMm));

            int idx = (int)assy.Occurrences.Count;
            return new AssemblyOccurrenceInfo(idx, ComInterop.TryGetName(occ, $"Occurrence_{idx}"), full, new Point3D(xMm, yMm, zMm));
        }, ct);

    public Task<IReadOnlyList<AssemblyOccurrenceInfo>> ListAssemblyOccurrencesAsync(CancellationToken ct = default) =>
        _session.RunOnStaAsync<IReadOnlyList<AssemblyOccurrenceInfo>>(() =>
        {
            dynamic assy = GetActiveDoc();
            int count = (int)assy.Occurrences.Count;
            var list = new List<AssemblyOccurrenceInfo>(count);

            for (int i = 1; i <= count; i++)
            {
                dynamic occ = assy.Occurrences.Item(i);
                string name = ComInterop.TryGetName(occ, $"Occurrence_{i}");
                string path = "";
                try { path = (string)occ.OccurrenceFileName; }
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
            int totalOccs = (int)assy.Occurrences.Count;
            if (totalOccs == 0)
                throw new InvalidOperationException("Assembly contains no occurrences to check for interference.");

            var set1Objs = new List<object>();
            if (defaultAll)
            {
                for (int i = 1; i <= totalOccs; i++)
                    set1Objs.Add((object)assy.Occurrences.Item(i));
            }
            else
            {
                foreach (var name in set1Occurrences!)
                    set1Objs.Add((object)ReferenceResolver.FindOccurrence(assy, name));
            }

            // When checking all occurrences with no explicit filter, Set1VsAllOther has an empty complement;
            // use Set1VsItself so all pairs within the assembly are checked.
            var effectiveMode = (defaultAll && comparisonMode == InterferenceComparisonMode.Set1VsAllOther)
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
            if (effectiveMode == InterferenceComparisonMode.Set1VsSet2)
            {
                var set2Objs = new object[set2Occurrences!.Count];
                for (int i = 0; i < set2Occurrences.Count; i++)
                    set2Objs[i] = (object)ReferenceResolver.FindOccurrence(assy, set2Occurrences[i]);
                numSet2Arg = set2Objs.Length;
                set2Arg = ComInterop.ToDispatchArray(set2Objs);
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

            var status = rawStatus switch
            {
                SeConstants.SeInterferenceStatusNoInterference => InterferenceStatus.NoInterference,
                SeConstants.SeInterferenceStatusConfirmedInterference => InterferenceStatus.ConfirmedInterference,
                SeConstants.SeInterferenceStatusProbableInterference => InterferenceStatus.ProbableInterference,
                SeConstants.SeInterferenceStatusConfirmedAndProbable => InterferenceStatus.ConfirmedAndProbable,
                SeConstants.SeInterferenceStatusIncompleteAnalysis => InterferenceStatus.IncompleteAnalysis,
                _ => InterferenceStatus.Unknown
            };

            string summary = status == InterferenceStatus.NoInterference
                ? $"No interference detected across {set1Objs.Count} checked occurrence(s) ({effectiveMode})."
                : $"Interference status '{status}' with {numInt} interference pair(s) detected across {set1Objs.Count} checked occurrence(s) ({effectiveMode}).";

            return new InterferenceCheckResult(status, numInt, set1Objs.Count, effectiveMode, summary);
        }, ct);

    public Task<OccurrenceTransformInfo> GetOccurrenceTransformAsync(string occurrenceName, CancellationToken ct = default) =>
        _session.RunOnStaAsync<OccurrenceTransformInfo>(() =>
        {
            if (string.IsNullOrWhiteSpace(occurrenceName))
                throw new ArgumentException("Occurrence name cannot be null or empty.", nameof(occurrenceName));

            dynamic assy = GetActiveDoc();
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
            dynamic occ = ReferenceResolver.FindOccurrence(assy, occurrenceName);
            occ.PutTransform(
                SeConstants.MmToM(xMm), SeConstants.MmToM(yMm), SeConstants.MmToM(zMm),
                SeConstants.DegToRad(rotXDeg), SeConstants.DegToRad(rotYDeg), SeConstants.DegToRad(rotZDeg));

            ReferenceResolver.FitActiveView(assy);
            return ReadOccurrenceTransform(occ, occurrenceName);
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
}
