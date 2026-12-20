using CadMcp.Core.Models;
using CadMcp.SolidEdge.Interop;
using CadMcp.SolidEdge.Resolution;
using CadMcp.SolidEdge.Sketching;
using CadMcp.SolidEdge.Topology;
using Microsoft.Extensions.Logging;

namespace CadMcp.SolidEdge;

public sealed partial class SolidEdgeBackend
{
    private static readonly string[] SupportedMeshExtensions = [".stl", ".3mf", ".obj"];

    private static readonly string[] DefaultPartTemplateCandidates =
    [
        @"C:\Program Files\Siemens\Solid Edge 2026\Template\ISO Metric\iso metric part.par",
        @"C:\Program Files\Siemens\Solid Edge 2026\Template\ANSI Metric\ansi metric part.par",
        @"C:\Program Files\Siemens\Solid Edge 2026\Template\DIN Metric\din metric part.par",
        @"C:\Program Files\Siemens\Solid Edge 2025\Template\ISO Metric\iso metric part.par",
        @"C:\Program Files\Siemens\Solid Edge 2024\Template\ISO Metric\iso metric part.par"
    ];

    internal static bool IsSupportedMeshExtension(string filePath)
    {
        string ext = Path.GetExtension(filePath);
        return SupportedMeshExtensions.Any(e => e.Equals(ext, StringComparison.OrdinalIgnoreCase));
    }

    internal static int ResolveFillHoleType(string? fillHoleType)
    {
        if (string.IsNullOrWhiteSpace(fillHoleType))
            return SeConstants.SeFillHoleTypeLinear;

        return fillHoleType.Trim().ToUpperInvariant() switch
        {
            "LINEAR" => SeConstants.SeFillHoleTypeLinear,
            "REFINED" => SeConstants.SeFillHoleTypeRefined,
            "TANGENT" => SeConstants.SeFillHoleTypeTangent,
            "CURVATURE" => SeConstants.SeFillHoleTypeCurvature,
            _ => throw new ArgumentException($"Unsupported FillHoleType '{fillHoleType}'. Expected Linear, Refined, Tangent, or Curvature.", nameof(fillHoleType))
        };
    }

    private static string ResolvePartTemplatePath(string? requestedTemplatePath)
    {
        if (!string.IsNullOrWhiteSpace(requestedTemplatePath))
        {
            string full = Path.GetFullPath(requestedTemplatePath);
            if (!File.Exists(full))
                throw new FileNotFoundException($"Solid Edge part template not found: {full}", full);
            return full;
        }

        foreach (string candidate in DefaultPartTemplateCandidates)
        {
            if (File.Exists(candidate))
                return candidate;
        }

        throw new FileNotFoundException(
            "Could not locate a Solid Edge metric part template (.par). Supply TemplatePath explicitly.");
    }

    public Task<OperationResult> ImportMeshAsync(ImportMeshRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            ArgumentNullException.ThrowIfNull(request);
            if (string.IsNullOrWhiteSpace(request.FilePath))
                throw new ArgumentException("Mesh FilePath cannot be empty.", nameof(request));

            string fullPath = Path.GetFullPath(request.FilePath);
            if (!File.Exists(fullPath))
                throw new FileNotFoundException($"Mesh file not found: {fullPath}", fullPath);
            if (!IsSupportedMeshExtension(fullPath))
                throw new ArgumentException($"Unsupported mesh file extension '{Path.GetExtension(fullPath)}'. Expected .stl, .3mf, or .obj.", nameof(request));

            if (!double.IsFinite(request.ScaleX) || request.ScaleX <= 0 ||
                !double.IsFinite(request.ScaleY) || request.ScaleY <= 0 ||
                !double.IsFinite(request.ScaleZ) || request.ScaleZ <= 0)
                throw new ArgumentOutOfRangeException(nameof(request), "ScaleX, ScaleY, and ScaleZ must be finite positive numbers.");

            string templatePath = ResolvePartTemplatePath(request.TemplatePath);
            dynamic app = _session.GetApplicationOnSta();

            // Verified SE 2026 COM invariant: Documents.OpenWithTemplate(meshPath, metricPartTemplate)
            // imports .stl / .3mf / .obj directly as a native convergent facet body (Model.IsFacetBody = true).
            dynamic doc = app.Documents.OpenWithTemplate(fullPath, templatePath);
            try
            {
                ReferenceResolver.EnsureOrderedMode(doc);

                int modelCount = (int)doc.Models.Count;
                int constCount = (int)doc.Constructions.Count;
                if (modelCount == 0 && constCount == 0)
                    throw new InvalidOperationException($"Solid Edge opened mesh '{fullPath}' but produced 0 design bodies and 0 construction bodies.");

                ClearPendingNewBody(doc);
                TrackOwnedDocument(doc);

            bool isDesignBody = modelCount > 0;
            dynamic targetModel = isDesignBody ? doc.Models.Item(1) : doc.Constructions.Item(1);
            bool isFacetBody = false;
            bool isMixedFacetBody = false;
            try { isFacetBody = (bool)targetModel.IsFacetBody; } catch { /* best effort */ }
            try { isMixedFacetBody = (bool)targetModel.IsMixedFacetBody; } catch { /* best effort */ }

            bool scaled = Math.Abs(request.ScaleX - 1.0) > 1e-6 ||
                          Math.Abs(request.ScaleY - 1.0) > 1e-6 ||
                          Math.Abs(request.ScaleZ - 1.0) > 1e-6;
            if (scaled)
            {
                if (!isDesignBody)
                    throw new InvalidOperationException("Imported mesh landed as an open construction surface; scaling requires a closed design mesh body.");
                dynamic? scaleFeat = ComInterop.InvokeByRef(
                    (object)targetModel.ScaleBodyFeatures,
                    "Add",
                    [1],
                    _logger,
                    1,
                    ComInterop.ToDispatchArray((object)targetModel.Body),
                    request.ScaleX,
                    request.ScaleY,
                    request.ScaleZ,
                    ComInterop.NullDispatch);
                if (scaleFeat is null)
                    throw new InvalidOperationException("Solid Edge ScaleBodyFeatures.Add returned null when scaling imported mesh.");
                ReferenceResolver.ValidateFeatureStatus(scaleFeat, "ScaleImportedMesh");
                targetModel = doc.Models.Item(1);
            }

            dynamic body = targetModel.Body;
            double volMm3 = 0;
            if (isDesignBody)
            {
                try { volMm3 = Math.Round(Convert.ToDouble(body.Volume) * 1e9, 4); }
                catch (Exception ex) { _logger.LogDebug(ex, "Could not read imported mesh volume."); }
            }

            int faceCount = 0;
            try { faceCount = (int)body.Faces(SeConstants.IgQueryAll).Count; }
            catch (Exception ex) { _logger.LogDebug(ex, "Could not read imported mesh face count."); }

            Array minPt = Array.CreateInstance(typeof(double), 3);
            Array maxPt = Array.CreateInstance(typeof(double), 3);
            body.GetExactRange(ref minPt, ref maxPt);
            var minMm = TopologyQueryService.ToPoint3DMm(minPt);
            var maxMm = TopologyQueryService.ToPoint3DMm(maxPt);
            var bbox = new BoundingBoxResult(
                MinMm: minMm,
                MaxMm: maxMm,
                SizeXMm: Math.Round(maxMm.X - minMm.X, 4),
                SizeYMm: Math.Round(maxMm.Y - minMm.Y, 4),
                SizeZMm: Math.Round(maxMm.Z - minMm.Z, 4));

            ReferenceResolver.FitActiveView(doc);
            string docName = ComInterop.TryGetName(doc, Path.GetFileNameWithoutExtension(fullPath));
            string scaleNote = scaled ? $", scaled ({request.ScaleX:F3}, {request.ScaleY:F3}, {request.ScaleZ:F3})" : "";

            return new OperationResult(
                true,
                $"Imported convergent mesh '{Path.GetFileName(fullPath)}' as {(isDesignBody ? "design" : "construction")} body (IsFacetBody={isFacetBody}{scaleNote}, size={bbox.SizeXMm:F1}x{bbox.SizeYMm:F1}x{bbox.SizeZMm:F1} mm, volume={volMm3:F2} mm³).",
                docName,
                new
                {
                    DocumentName = docName,
                    IsDesignBody = isDesignBody,
                    IsFacetBody = isFacetBody,
                    IsMixedFacetBody = isMixedFacetBody,
                    FaceCount = faceCount,
                    VolumeCubicMm = volMm3,
                    BoundingBoxMm = bbox,
                    Scale = new { request.ScaleX, request.ScaleY, request.ScaleZ }
                });
            }
            catch
            {
                try { UntrackOwnedDocument((object)doc); } catch { /* rollback */ }
                try { doc.Close(false); } catch { /* rollback */ }
                throw;
            }
        }, ct);

    public Task<OperationResult> RepairMeshAsync(MeshRepairRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            ArgumentNullException.ThrowIfNull(request);
            int fillHoleConst = ResolveFillHoleType(request.FillHoleType);

            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "RepairMesh",
                SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument,
                SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            EnsureNoPendingNewBody(doc, nameof(RepairMeshAsync));
            ReferenceResolver.EnsureOrderedMode(doc);

            dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);
            double volBeforeMm3 = 0;
            try { volBeforeMm3 = Math.Round(Convert.ToDouble(model.Body.Volume) * 1e9, 4); }
            catch (Exception ex) { _logger.LogDebug(ex, "Could not read body volume before RepairMesh."); }

            model.HealAndOptimizeWithMeshOptions(
                request.Heal,
                request.Optimize,
                request.Clean,
                request.FullBodyOptimize,
                false,
                "",
                request.DeleteFacets,
                request.FillHoles,
                fillHoleConst);

            double volAfterMm3 = 0;
            try { volAfterMm3 = Math.Round(Convert.ToDouble(model.Body.Volume) * 1e9, 4); }
            catch (Exception ex) { _logger.LogDebug(ex, "Could not read body volume after RepairMesh."); }
            ReferenceResolver.FitActiveView(doc);

            return new OperationResult(
                true,
                $"Repaired/optimized mesh body (heal={request.Heal}, optimize={request.Optimize}, clean={request.Clean}, fullBodyOptimize={request.FullBodyOptimize}, deleteFacets={request.DeleteFacets}, fillHoles={request.FillHoles} [{request.FillHoleType}]; volume {volBeforeMm3:F2} -> {volAfterMm3:F2} mm³).",
                ComInterop.TryGetName(model, "MeshBody"),
                new
                {
                    request.Heal,
                    request.Optimize,
                    request.Clean,
                    request.FullBodyOptimize,
                    request.DeleteFacets,
                    request.FillHoles,
                    request.FillHoleType,
                    VolumeBeforeCubicMm = volBeforeMm3,
                    VolumeAfterCubicMm = volAfterMm3
                });
        }, ct);

    public Task<OperationResult> ExtractMeshSectionsAsync(ExtractMeshSectionsRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            ArgumentNullException.ThrowIfNull(request);
            if (!double.IsFinite(request.StartOffsetMm) || !double.IsFinite(request.EndOffsetMm) || !double.IsFinite(request.StepMm) || request.StepMm <= 0)
                throw new ArgumentOutOfRangeException(nameof(request), "StartOffsetMm, EndOffsetMm must be finite and StepMm must be finite > 0.");

            double lo = Math.Min(request.StartOffsetMm, request.EndOffsetMm);
            double hi = Math.Max(request.StartOffsetMm, request.EndOffsetMm);
            int plannedCount = (int)Math.Floor((hi - lo) / request.StepMm) + 1;
            if (plannedCount > 500)
                throw new ArgumentOutOfRangeException(nameof(request), $"Requested {plannedCount} sections exceeds safety limit of 500 per call.");

            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "ExtractMeshSections",
                SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument,
                SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            EnsureNoPendingNewBody(doc, nameof(ExtractMeshSectionsAsync));
            ReferenceResolver.EnsureOrderedMode(doc);

            // Validate BasePlane upfront so invalid datum/face names fail fast instead of being swallowed per-slice
            _ = ReferenceResolver.ResolveRefPlane(doc, request.BasePlane, 0.0);

            dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);
            dynamic targetBody = model.Body;

            var extracted = new List<object>();
            var skippedOffsets = new List<double>();

            for (int k = 0; k < plannedCount; k++)
            {
                ct.ThrowIfCancellationRequested();
                double offsetMm = Math.Round(lo + k * request.StepMm, 6);
                if (offsetMm > hi + 1e-6) break;

                dynamic? ic = null;
                try
                {
                    dynamic cutPlane = ReferenceResolver.ResolveRefPlane(doc, request.BasePlane, offsetMm);
                    int beforeIcConsts = (int)doc.Constructions.Count;

                    // Verified SE 2026 COM invariant: Constructions.IntersectionCurves.Add(entity1, entity2) takes 2 args.
                    ic = doc.Constructions.IntersectionCurves.Add((object)targetBody, (object)cutPlane);
                    if (ic is null)
                    {
                        skippedOffsets.Add(offsetMm);
                        continue;
                    }

                    ReferenceResolver.ValidateFeatureStatus(ic, "MeshSectionCurve");
                    int icConstIdx = (int)doc.Constructions.Count;
                    int edgeCount = 0;
                    if (icConstIdx > beforeIcConsts)
                    {
                        try { edgeCount = (int)doc.Constructions.Item(icConstIdx).Body.Edges(SeConstants.IgQueryAll).Count; }
                        catch (Exception ex) { _logger.LogDebug(ex, "Could not read edge count for section curve at offset {OffsetMm} mm.", offsetMm); }
                    }

                    if (edgeCount > 0)
                    {
                        extracted.Add(new { OffsetMm = offsetMm, ConstructionIndex = icConstIdx, EdgeCount = edgeCount });
                    }
                    else
                    {
                        try { ic.Delete(); } catch { /* cleanup empty intersection */ }
                        skippedOffsets.Add(offsetMm);
                    }
                }
                catch (Exception ex)
                {
                    if (ic is not null) { try { ic.Delete(); } catch { /* cleanup failed intersection */ } }
                    _logger.LogDebug(ex, "ExtractMeshSections skipped non-intersecting or failed plane at offset {OffsetMm} mm.", offsetMm);
                    skippedOffsets.Add(offsetMm);
                }
            }

            ReferenceResolver.FitActiveView(doc);
            return new OperationResult(
                extracted.Count > 0,
                $"Extracted {extracted.Count}/{plannedCount} section curve(s) along {request.BasePlane} ({lo:F1}..{hi:F1} mm, step {request.StepMm:F1} mm).",
                extracted.Count > 0 ? "MeshSections" : null,
                new { ExtractedCount = extracted.Count, SkippedOffsetsMm = skippedOffsets, Sections = extracted });
        }, ct);
}
