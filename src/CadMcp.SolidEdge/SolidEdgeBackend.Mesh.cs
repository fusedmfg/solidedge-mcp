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

    private static readonly string[] StlIniCandidates =
    [
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Siemens\Solid Edge\Version 226\SESTL.ini"),
        @"C:\Program Files\Siemens\Solid Edge 2026\Preferences\Translators\SESTL.ini",
        @"C:\Program Files\Siemens\Solid Edge 2025\Preferences\Translators\SESTL.ini",
        @"C:\Program Files\Siemens\Solid Edge 2024\Preferences\Translators\SESTL.ini"
    ];

    internal static bool IsSupportedMeshExtension(string filePath)
    {
        string ext = Path.GetExtension(filePath);
        return SupportedMeshExtensions.Any(e => e.Equals(ext, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Resolves caller-requested <c>ImportUnits</c> to mm-per-unit, or <c>null</c> for <c>"native"</c>/<c>"auto"</c>
    /// (meaning keep Solid Edge's SESTL.ini unit without unit-conversion scaling).
    /// </summary>
    internal static double? ResolveImportUnitsMmPerUnit(string? importUnits)
    {
        if (string.IsNullOrWhiteSpace(importUnits))
            return 1.0; // Default to millimeters

        return importUnits.Trim().ToLowerInvariant() switch
        {
            "mm" or "millimeter" or "millimeters" => 1.0,
            "cm" or "centimeter" or "centimeters" => 10.0,
            "m" or "meter" or "meters" => 1000.0,
            "in" or "inch" or "inches" => 25.4,
            "ft" or "foot" or "feet" => 304.8,
            "native" or "auto" => null,
            _ => throw new ArgumentException(
                $"Unsupported ImportUnits '{importUnits}'. Expected mm, inch, cm, m, ft, or native.",
                nameof(importUnits))
        };
    }

    internal static double ParseStlIniImportUnitMmPerUnit(string iniContent)
    {
        foreach (string rawLine in iniContent.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            string line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith(';') || line.StartsWith('#') || line.StartsWith('['))
                continue;
            int eq = line.IndexOf('=');
            if (eq <= 0) continue;
            string key = line[..eq].Trim();
            if (!key.Equals("Import Units", StringComparison.OrdinalIgnoreCase))
                continue;
            string val = line[(eq + 1)..].Trim();
            return val.ToLowerInvariant() switch
            {
                "millimeter" or "millimeters" or "mm" => 1.0,
                "centimeter" or "centimeters" or "cm" => 10.0,
                "meter" or "meters" or "m" => 1000.0,
                "inch" or "inches" or "in" => 25.4,
                _ => 25.4
            };
        }
        return 25.4; // Solid Edge default SESTL.ini ships with Import Units=Inch
    }

    internal static double ReadSolidEdgeStlImportUnitMmPerUnit()
    {
        foreach (string candidate in StlIniCandidates)
        {
            try
            {
                if (File.Exists(candidate))
                    return ParseStlIniImportUnitMmPerUnit(File.ReadAllText(candidate));
            }
            catch
            {
                // Try next candidate
            }
        }
        return 25.4; // Default Solid Edge SESTL.ini setting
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

            string ext = Path.GetExtension(fullPath);
            bool isStl = ext.Equals(".stl", StringComparison.OrdinalIgnoreCase);
            bool is3mf = ext.Equals(".3mf", StringComparison.OrdinalIgnoreCase);
            bool isObj = ext.Equals(".obj", StringComparison.OrdinalIgnoreCase);
            double? requestedUnitMm = isStl ? ResolveImportUnitsMmPerUnit(request.ImportUnits) : null;
            if (isObj && !string.IsNullOrWhiteSpace(request.ImportUnits) &&
                !request.ImportUnits.Trim().Equals("mm", StringComparison.OrdinalIgnoreCase) &&
                !request.ImportUnits.Trim().Equals("native", StringComparison.OrdinalIgnoreCase) &&
                !request.ImportUnits.Trim().Equals("auto", StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException(
                    $"ImportUnits '{request.ImportUnits}' is only supported for unitless .stl files; for .obj files use 'native' (or default) and ScaleX/Y/Z.",
                    nameof(request));
            }

            string templatePath = ResolvePartTemplatePath(request.TemplatePath);
            double seStlUnitMm = ReadSolidEdgeStlImportUnitMmPerUnit();

            string pathToOpen = fullPath;
            string? tempStlPath = null;
            string? source3mfUnit = null;
            int? converted3mfTriangles = null;

            // Solid Edge 2026 ships a 3MF exporter (SE3MF.INI) but no registered 3MF importer COM class.
            // Convert .3mf -> binary .stl in Solid Edge's native SESTL.ini unit so it imports at exact 1:1 mm.
            if (is3mf)
            {
                string safeStem = Path.GetFileNameWithoutExtension(fullPath);
                tempStlPath = Path.Combine(Path.GetTempPath(), $"se_3mf_{safeStem}_{Guid.NewGuid():N}.stl");
                var conv = ThreeMfToStlConverter.ConvertToBinaryStl(fullPath, tempStlPath, seStlUnitMm);
                ReferenceResolver.EnsureNonEmptyFile(conv.StlPath, "Convert3MfToStl");
                pathToOpen = conv.StlPath;
                source3mfUnit = conv.SourceUnit;
                converted3mfTriangles = conv.TriangleCount;
            }

            // For unitless .stl files, compensate for Solid Edge's SESTL.ini default (typically Inch = 25.4x)
            // when the caller requests millimeter (default) or another explicit source unit.
            double unitCorrection = (isStl && requestedUnitMm.HasValue)
                ? requestedUnitMm.Value / seStlUnitMm
                : 1.0;

            double effScaleX = unitCorrection * request.ScaleX;
            double effScaleY = unitCorrection * request.ScaleY;
            double effScaleZ = unitCorrection * request.ScaleZ;
            bool needsScale = Math.Abs(effScaleX - 1.0) > 1e-6 ||
                              Math.Abs(effScaleY - 1.0) > 1e-6 ||
                              Math.Abs(effScaleZ - 1.0) > 1e-6;

            dynamic app = _session.GetApplicationOnSta();
            dynamic? doc = null;
            try
            {
                // Verified SE 2026 COM invariant: Documents.OpenWithTemplate(meshPath, metricPartTemplate)
                // imports .stl / .obj directly as native convergent facet bodies (Model.IsFacetBody = true).
                doc = app.Documents.OpenWithTemplate(pathToOpen, templatePath);

                ReferenceResolver.EnsureOrderedMode(doc);

                int modelCount = (int)doc.Models.Count;
                int constCount = (int)doc.Constructions.Count;
                if (modelCount == 0 && constCount == 0)
                    throw new InvalidOperationException($"Solid Edge opened mesh '{fullPath}' but produced 0 design bodies and 0 construction bodies.");

                ClearPendingNewBody(doc);
                TrackOwnedDocument(doc);

                bool isDesignBody = modelCount > 0;
                int bodyCount = isDesignBody ? modelCount : constCount;
                int scaledBodyCount = 0;

                if (needsScale)
                {
                    if (!isDesignBody)
                        throw new InvalidOperationException("Imported mesh landed as an open construction surface; scaling requires closed design mesh bodies.");

                    // Apply scaling across ALL imported design bodies (multi-shell STLs create Models.Item(1..N)).
                    for (int m = 1; m <= modelCount; m++)
                    {
                        dynamic mod = doc.Models.Item(m);
                        dynamic? scaleFeat = ComInterop.InvokeByRef(
                            (object)mod.ScaleBodyFeatures,
                            "Add",
                            [1],
                            _logger,
                            1,
                            ComInterop.ToDispatchArray((object)mod.Body),
                            effScaleX,
                            effScaleY,
                            effScaleZ,
                            ComInterop.NullDispatch);
                        if (scaleFeat is null)
                            throw new InvalidOperationException($"Solid Edge ScaleBodyFeatures.Add returned null when scaling imported mesh body #{m}.");
                        ReferenceResolver.ValidateFeatureStatus(scaleFeat, $"ScaleImportedMesh_{m}");
                        scaledBodyCount++;
                    }
                }

                bool isFacetBody = true;
                bool isMixedFacetBody = false;
                double totalVolMm3 = 0;
                int totalFaceCount = 0;
                double aggMinX = double.PositiveInfinity, aggMinY = double.PositiveInfinity, aggMinZ = double.PositiveInfinity;
                double aggMaxX = double.NegativeInfinity, aggMaxY = double.NegativeInfinity, aggMaxZ = double.NegativeInfinity;

                for (int i = 1; i <= bodyCount; i++)
                {
                    dynamic item = isDesignBody ? doc.Models.Item(i) : doc.Constructions.Item(i);
                    try { isFacetBody &= (bool)item.IsFacetBody; } catch { isFacetBody = false; }
                    try { isMixedFacetBody |= (bool)item.IsMixedFacetBody; } catch { /* best effort */ }

                    dynamic body = item.Body;
                    if (isDesignBody)
                    {
                        try { totalVolMm3 += Convert.ToDouble(body.Volume) * 1e9; }
                        catch (Exception ex) { _logger.LogDebug(ex, "Could not read imported mesh body #{Index} volume.", i); }
                    }

                    try { totalFaceCount += (int)body.Faces(SeConstants.IgQueryAll).Count; }
                    catch (Exception ex) { _logger.LogDebug(ex, "Could not read imported mesh body #{Index} face count.", i); }

                    Array minPt = Array.CreateInstance(typeof(double), 3);
                    Array maxPt = Array.CreateInstance(typeof(double), 3);
                    body.GetExactRange(ref minPt, ref maxPt);
                    var bMin = TopologyQueryService.ToPoint3DMm(minPt);
                    var bMax = TopologyQueryService.ToPoint3DMm(maxPt);
                    aggMinX = Math.Min(aggMinX, bMin.X);
                    aggMinY = Math.Min(aggMinY, bMin.Y);
                    aggMinZ = Math.Min(aggMinZ, bMin.Z);
                    aggMaxX = Math.Max(aggMaxX, bMax.X);
                    aggMaxY = Math.Max(aggMaxY, bMax.Y);
                    aggMaxZ = Math.Max(aggMaxZ, bMax.Z);
                }

                totalVolMm3 = Math.Round(totalVolMm3, 4);
                var minMm = new Point3D(Math.Round(aggMinX, 4), Math.Round(aggMinY, 4), Math.Round(aggMinZ, 4));
                var maxMm = new Point3D(Math.Round(aggMaxX, 4), Math.Round(aggMaxY, 4), Math.Round(aggMaxZ, 4));
                var bbox = new BoundingBoxResult(
                    MinMm: minMm,
                    MaxMm: maxMm,
                    SizeXMm: Math.Round(maxMm.X - minMm.X, 4),
                    SizeYMm: Math.Round(maxMm.Y - minMm.Y, 4),
                    SizeZMm: Math.Round(maxMm.Z - minMm.Z, 4));

                ReferenceResolver.FitActiveView(doc);
                string docName = ComInterop.TryGetName(doc, Path.GetFileNameWithoutExtension(fullPath));
                string scaleNote = needsScale ? $", scaled {scaledBodyCount}/{bodyCount} bodies ({effScaleX:F4}, {effScaleY:F4}, {effScaleZ:F4})" : "";
                string unitNote = is3mf ? $", 3MF unit={source3mfUnit}" : (isStl ? $", units={request.ImportUnits}" : "");

                return new OperationResult(
                    true,
                    $"Imported convergent mesh '{Path.GetFileName(fullPath)}' as {bodyCount} {(isDesignBody ? "design" : "construction")} body/bodies (IsFacetBody={isFacetBody}{unitNote}{scaleNote}, size={bbox.SizeXMm:F1}x{bbox.SizeYMm:F1}x{bbox.SizeZMm:F1} mm, volume={totalVolMm3:F2} mm³).",
                    docName,
                    new
                    {
                        DocumentName = docName,
                        BodyCount = bodyCount,
                        ScaledBodyCount = scaledBodyCount,
                        IsDesignBody = isDesignBody,
                        IsFacetBody = isFacetBody,
                        IsMixedFacetBody = isMixedFacetBody,
                        FaceCount = totalFaceCount,
                        VolumeCubicMm = totalVolMm3,
                        BoundingBoxMm = bbox,
                        ImportUnits = is3mf ? (source3mfUnit ?? "millimeter") : (isStl ? request.ImportUnits : "native"),
                        Converted3MfTriangles = converted3mfTriangles,
                        RequestedScale = new { request.ScaleX, request.ScaleY, request.ScaleZ },
                        EffectiveScale = new { ScaleX = effScaleX, ScaleY = effScaleY, ScaleZ = effScaleZ }
                    });
            }
            catch
            {
                if (doc is not null)
                {
                    try { UntrackOwnedDocument((object)doc); } catch { /* rollback */ }
                    try { doc.Close(false); } catch { /* rollback */ }
                }
                throw;
            }
            finally
            {
                if (tempStlPath is not null)
                {
                    try { if (File.Exists(tempStlPath)) File.Delete(tempStlPath); } catch { /* best effort */ }
                }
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
