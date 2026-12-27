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
                    try
                    {
                        string docKey = GetDocumentIdentityKey((object)doc);
                        doc.Close(false);
                        _pendingNewBodyDocs.Remove(docKey);
                        UntrackOwnedDocument((object)doc, docKey);
                    }
                    catch (Exception closeEx)
                    {
                        _logger.LogWarning(closeEx, "Could not close temporary imported mesh document during rollback.");
                    }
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

    /// <summary>
    /// Chains unordered 2D open/closed edge polylines (in mm) into closed 2D loops by matching endpoints
    /// within <paramref name="stitchToleranceMm"/>. Pure helper for mesh-section reconstruction.
    /// </summary>
    internal static List<IReadOnlyList<Point2D>> ChainPolylinesIntoClosedLoopsMm(
        IReadOnlyList<IReadOnlyList<Point2D>> edgePolylines,
        double stitchToleranceMm = 0.5)
    {
        var loops = new List<IReadOnlyList<Point2D>>();
        var openSegments = new List<List<Point2D>>();

        static double Dist(Point2D a, Point2D b) => double.Hypot(a.X - b.X, a.Y - b.Y);

        foreach (var raw in edgePolylines)
        {
            if (raw.Count < 2) continue;
            var seg = new List<Point2D>(raw.Count);
            foreach (var pt in raw)
            {
                if (seg.Count == 0 || Dist(seg[^1], pt) > 1e-5)
                    seg.Add(pt);
            }
            if (seg.Count < 2) continue;

            // Already a closed single-edge loop (e.g. a full circle or closed B-spline)
            if (seg.Count >= 4 && Dist(seg[0], seg[^1]) <= stitchToleranceMm)
            {
                seg.RemoveAt(seg.Count - 1);
                if (seg.Count >= 3)
                    loops.Add(seg);
            }
            else
            {
                openSegments.Add(seg);
            }
        }

        while (openSegments.Count > 0)
        {
            var chain = openSegments[0];
            openSegments.RemoveAt(0);

            bool grew = true;
            while (grew && openSegments.Count > 0)
            {
                grew = false;
                if (chain.Count >= 4 && Dist(chain[0], chain[^1]) <= stitchToleranceMm)
                    break;

                int bestIdx = -1;
                bool reverseBest = false;
                bool prependBest = false;
                double bestDist = stitchToleranceMm;

                var head = chain[0];
                var tail = chain[^1];

                for (int i = 0; i < openSegments.Count; i++)
                {
                    var cand = openSegments[i];
                    var cStart = cand[0];
                    var cEnd = cand[^1];

                    double dTailStart = Dist(tail, cStart);
                    if (dTailStart <= bestDist)
                    {
                        bestDist = dTailStart; bestIdx = i; reverseBest = false; prependBest = false;
                    }
                    double dTailEnd = Dist(tail, cEnd);
                    if (dTailEnd <= bestDist)
                    {
                        bestDist = dTailEnd; bestIdx = i; reverseBest = true; prependBest = false;
                    }
                    double dHeadEnd = Dist(head, cEnd);
                    if (dHeadEnd <= bestDist)
                    {
                        bestDist = dHeadEnd; bestIdx = i; reverseBest = false; prependBest = true;
                    }
                    double dHeadStart = Dist(head, cStart);
                    if (dHeadStart <= bestDist)
                    {
                        bestDist = dHeadStart; bestIdx = i; reverseBest = true; prependBest = true;
                    }
                }

                if (bestIdx >= 0)
                {
                    var chosen = openSegments[bestIdx];
                    openSegments.RemoveAt(bestIdx);
                    if (reverseBest) chosen.Reverse();

                    if (prependBest)
                    {
                        // chosen ends at chain[0]
                        if (chosen.Count > 0 && Dist(chosen[^1], chain[0]) <= stitchToleranceMm)
                            chosen.RemoveAt(chosen.Count - 1);
                        chain.InsertRange(0, chosen);
                    }
                    else
                    {
                        // chosen starts at chain[^1]
                        int skip = (chosen.Count > 0 && Dist(chain[^1], chosen[0]) <= stitchToleranceMm) ? 1 : 0;
                        for (int k = skip; k < chosen.Count; k++)
                            chain.Add(chosen[k]);
                    }
                    grew = true;
                }
            }

            if (chain.Count >= 4 && Dist(chain[0], chain[^1]) <= stitchToleranceMm)
            {
                chain.RemoveAt(chain.Count - 1);
                if (chain.Count >= 3)
                    loops.Add(chain);
            }
        }

        return loops;
    }

    private List<IReadOnlyList<Point2D>> SampleConstructionBodyTo2DLoopsMm(
        object docObj,
        object cutPlaneObj,
        object bodyObj,
        double sampleToleranceMm)
    {
        dynamic doc = docObj;
        dynamic body = bodyObj;

        // Obtain Solid Edge's exact 2D sketch coordinate frame (X-axis, Y-axis, Origin) on cutPlane
        // via a temporary Sketch.GetMatrix(ref double[16]) so TopXY/FrontXZ/RightYZ/Datum/Face all match 1:1.
        double[] m = new double[16];
        dynamic probeSketch = doc.Sketches.Add();
        try
        {
            _ = probeSketch.Profiles.Add(cutPlaneObj);
            Array matArr = Array.CreateInstance(typeof(double), 16);
            probeSketch.GetMatrix(ref matArr);
            if (matArr.Length < 16)
                throw new InvalidOperationException($"Sketch.GetMatrix returned {matArr.Length} elements (expected 16).");
            for (int i = 0; i < 16; i++)
            {
                m[i] = Convert.ToDouble(matArr.GetValue(i));
                if (!double.IsFinite(m[i]))
                    throw new InvalidOperationException($"Sketch.GetMatrix returned non-finite element at index {i}.");
            }
        }
        finally
        {
            try { probeSketch.Delete(); } catch { /* cleanup */ }
        }

        double ux = m[0], uy = m[1], uz = m[2];
        double vx = m[4], vy = m[5], vz = m[6];
        double ox = m[12], oy = m[13], oz = m[14];
        double uLen = Math.Sqrt(ux * ux + uy * uy + uz * uz);
        double vLen = Math.Sqrt(vx * vx + vy * vy + vz * vz);
        if (uLen < 1e-6 || vLen < 1e-6)
            throw new InvalidOperationException($"Sketch.GetMatrix returned degenerate basis vectors (|u|={uLen:G4}, |v|={vLen:G4}).");

        dynamic edges = body.Edges(SeConstants.IgQueryAll);
        int edgeCount = (int)edges.Count;
        var polylines = new List<IReadOnlyList<Point2D>>(edgeCount);
        double tolM = SeConstants.MmToM(sampleToleranceMm);

        for (int e = 1; e <= edgeCount; e++)
        {
            dynamic edge = edges.Item(e);
            var pts2d = new List<Point2D>();
            try
            {
                object?[] args = [tolM, 0, Array.CreateInstance(typeof(double), 0), Array.CreateInstance(typeof(double), 0)];
                ComInterop.InvokeByRef((object)edge, "GetStrokeData", [1, 2, 3], _logger, args);
                int strokeCount = Convert.ToInt32(args[1]);
                if (strokeCount >= 2 && args[2] is Array ptArr && ptArr.Length >= strokeCount * 3)
                {
                    for (int p = 0; p < strokeCount; p++)
                    {
                        double dx = Convert.ToDouble(ptArr.GetValue(p * 3)) - ox;
                        double dy = Convert.ToDouble(ptArr.GetValue(p * 3 + 1)) - oy;
                        double dz = Convert.ToDouble(ptArr.GetValue(p * 3 + 2)) - oz;
                        double uMm = Math.Round((dx * ux + dy * uy + dz * uz) * 1000.0, 4);
                        double vMm = Math.Round((dx * vx + dy * vy + dz * vz) * 1000.0, 4);
                        pts2d.Add(new Point2D(uMm, vMm));
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Edge[{Index}].GetStrokeData failed; trying GetEndPoints fallback.", e);
                try
                {
                    Array sPt = Array.CreateInstance(typeof(double), 3);
                    Array ePt = Array.CreateInstance(typeof(double), 3);
                    edge.GetEndPoints(ref sPt, ref ePt);
                    foreach (var pt3 in new[] { sPt, ePt })
                    {
                        double dx = Convert.ToDouble(pt3.GetValue(0)) - ox;
                        double dy = Convert.ToDouble(pt3.GetValue(1)) - oy;
                        double dz = Convert.ToDouble(pt3.GetValue(2)) - oz;
                        double uMm = Math.Round((dx * ux + dy * uy + dz * uz) * 1000.0, 4);
                        double vMm = Math.Round((dx * vx + dy * vy + dz * vz) * 1000.0, 4);
                        pts2d.Add(new Point2D(uMm, vMm));
                    }
                }
                catch (Exception ex2)
                {
                    _logger.LogDebug(ex2, "Edge[{Index}].GetEndPoints fallback failed.", e);
                }
            }

            if (pts2d.Count >= 2)
                polylines.Add(pts2d);
        }

        double stitchTolMm = Math.Max(0.25, sampleToleranceMm * 2.5);
        return ChainPolylinesIntoClosedLoopsMm(polylines, stitchTolMm);
    }

    public Task<OperationResult> ExtractMeshSectionsAsync(ExtractMeshSectionsRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            ArgumentNullException.ThrowIfNull(request);
            if (!double.IsFinite(request.StartOffsetMm) || !double.IsFinite(request.EndOffsetMm) || !double.IsFinite(request.StepMm) || request.StepMm <= 0)
                throw new ArgumentOutOfRangeException(nameof(request), "StartOffsetMm, EndOffsetMm must be finite and StepMm must be finite > 0.");
            if ((request.SamplePolylines || request.CreateSketches) &&
                (!double.IsFinite(request.SampleToleranceMm) || request.SampleToleranceMm <= 0 || request.SampleToleranceMm > 100.0))
                throw new ArgumentOutOfRangeException(nameof(request), "SampleToleranceMm must be finite and in (0, 100] mm.");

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

            bool needSample = request.SamplePolylines || request.CreateSketches;
            string sketchPrefix = string.IsNullOrWhiteSpace(request.SketchNamePrefix) ? "Section" : request.SketchNamePrefix.Trim();
            var extracted = new List<object>();
            var createdSketchNames = new List<string>();
            var skippedOffsets = new List<double>();
            var samplingErrors = new List<string>();

            for (int k = 0; k < plannedCount; k++)
            {
                ct.ThrowIfCancellationRequested();
                double offsetMm = Math.Round(lo + k * request.StepMm, 6);
                if (offsetMm > hi + 1e-6) break;

                dynamic? ic = null;
                dynamic? cutPlane = null;
                int icConstIdx = 0;
                int edgeCount = 0;
                dynamic? icBody = null;

                // Narrow catch: only plane-intersection failures count as non-intersecting skipped offsets.
                try
                {
                    cutPlane = ReferenceResolver.ResolveRefPlane(doc, request.BasePlane, offsetMm);
                    int beforeIcConsts = (int)doc.Constructions.Count;

                    // Verified SE 2026 COM invariant: Constructions.IntersectionCurves.Add(entity1, entity2) takes 2 args.
                    ic = doc.Constructions.IntersectionCurves.Add((object)targetBody, (object)cutPlane);
                    if (ic is null)
                    {
                        skippedOffsets.Add(offsetMm);
                        continue;
                    }

                    ReferenceResolver.ValidateFeatureStatus(ic, "MeshSectionCurve");
                    icConstIdx = (int)doc.Constructions.Count;
                    if (icConstIdx > beforeIcConsts)
                    {
                        icBody = doc.Constructions.Item(icConstIdx).Body;
                        edgeCount = (int)icBody.Edges(SeConstants.IgQueryAll).Count;
                    }
                }
                catch (Exception ex)
                {
                    if (ic is not null) { try { ic.Delete(); } catch { /* cleanup failed intersection */ } }
                    _logger.LogDebug(ex, "ExtractMeshSections skipped non-intersecting plane at offset {OffsetMm} mm.", offsetMm);
                    skippedOffsets.Add(offsetMm);
                    continue;
                }

                if (edgeCount <= 0)
                {
                    try { ic.Delete(); } catch { /* cleanup empty intersection */ }
                    skippedOffsets.Add(offsetMm);
                    continue;
                }

                List<IReadOnlyList<Point2D>>? sampledLoops = null;
                string? createdSketchName = null;
                bool deletedIc = false;
                if (needSample && icBody is not null && cutPlane is not null)
                {
                    sampledLoops = SampleConstructionBodyTo2DLoopsMm((object)doc, (object)cutPlane, (object)icBody, request.SampleToleranceMm);
                    if (request.CreateSketches)
                    {
                        if (sampledLoops.Count == 0)
                        {
                            samplingErrors.Add($"Offset {offsetMm:F2} mm: section had {edgeCount} edge(s) but produced 0 closed 2D loops.");
                        }
                        else
                        {
                            string skLabel = $"{sketchPrefix}_{k + 1}_{offsetMm:F1}mm".Replace('.', '_').Replace('-', 'm');
                            var (skName, _, _) = CreateStandaloneSketchOnSta(
                                (object)doc,
                                request.BasePlane,
                                offsetMm,
                                pointsMm: null,
                                loopsMm: sampledLoops,
                                holeLoopsMm: null,
                                smoothSpline: request.SmoothSpline,
                                fitToleranceMm: null,
                                name: skLabel,
                                visible: true,
                                label: skLabel);
                            createdSketchName = skName;
                            createdSketchNames.Add(skName);
                        }
                    }

                    if (request.DeleteIntersectionCurvesAfter && (!request.CreateSketches || createdSketchName is not null))
                    {
                        try { ic.Delete(); deletedIc = true; }
                        catch (Exception ex) { _logger.LogDebug(ex, "Could not delete temporary IntersectionCurve at offset {OffsetMm} mm.", offsetMm); }
                    }
                }

                extracted.Add(new
                {
                    OffsetMm = offsetMm,
                    ConstructionIndex = deletedIc ? (int?)null : icConstIdx,
                    EdgeCount = edgeCount,
                    SketchName = createdSketchName,
                    LoopCount = sampledLoops?.Count,
                    LoopsMm = request.SamplePolylines ? sampledLoops : null
                });
            }

            ReferenceResolver.FitActiveView(doc);
            string sketchNote = request.CreateSketches ? $", created {createdSketchNames.Count} standalone sketch(es)" : "";
            bool ok = extracted.Count > 0 && samplingErrors.Count == 0 && (!request.CreateSketches || createdSketchNames.Count > 0);
            return new OperationResult(
                ok,
                $"Extracted {extracted.Count}/{plannedCount} section curve(s) along {request.BasePlane} ({lo:F1}..{hi:F1} mm, step {request.StepMm:F1} mm{sketchNote}).",
                extracted.Count > 0 ? "MeshSections" : null,
                new
                {
                    ExtractedCount = extracted.Count,
                    CreatedSketchCount = createdSketchNames.Count,
                    CreatedSketchNames = createdSketchNames,
                    SkippedOffsetsMm = skippedOffsets,
                    Errors = samplingErrors,
                    Sections = extracted
                });
        }, ct);
}
