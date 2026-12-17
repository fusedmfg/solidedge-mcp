using CadMcp.Core.Models;
using CadMcp.SolidEdge.Interop;
using CadMcp.SolidEdge.Resolution;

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
                try { path = (string)occ.OccurrenceFileName; } catch { }
                double ox = 0, oy = 0, oz = 0;
                try { occ.GetOrigin(ref ox, ref oy, ref oz); } catch { }
                list.Add(new AssemblyOccurrenceInfo(i, name, path,
                    new Point3D(Math.Round(SeConstants.MToMm(ox), 4), Math.Round(SeConstants.MToMm(oy), 4), Math.Round(SeConstants.MToMm(oz), 4))));
            }
            return list;
        }, ct);

    public Task<OperationResult> AddAssemblyMateAsync(AssemblyMateRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            dynamic assy = GetActiveDoc();
            dynamic occ1 = ReferenceResolver.FindOccurrence(assy, request.Occurrence1Name);
            dynamic occ2 = ReferenceResolver.FindOccurrence(assy, request.Occurrence2Name);

            dynamic plane1 = assy.CreateReference(occ1, occ1.OccurrenceDocument.RefPlanes.Item(request.ReferencePlane1Index));
            dynamic plane2 = assy.CreateReference(occ2, occ2.OccurrenceDocument.RefPlanes.Item(request.ReferencePlane2Index));

            if (request.MateType.Equals("Axial", StringComparison.OrdinalIgnoreCase))
            {
                dynamic rel = assy.Relations3d.AddAxial(plane1, plane2, !request.FlipAlignment);
                return new OperationResult(true, $"Added Axial mate between '{request.Occurrence1Name}' and '{request.Occurrence2Name}'.", ComInterop.TryGetName(rel, "AxialMate"));
            }
            else
            {
                Array pt1 = new double[] { 0, 0, 0 };
                Array pt2 = new double[] { 0, 0, 0 };
                dynamic rel = assy.Relations3d.AddPlanar(plane1, plane2, !request.FlipAlignment, ref pt1, ref pt2);
                return new OperationResult(true, $"Added Planar mate between '{request.Occurrence1Name}' and '{request.Occurrence2Name}'.", ComInterop.TryGetName(rel, "PlanarMate"));
            }
        }, ct);
}
