using CadMcp.Core.Models;
using CadMcp.SolidEdge.Interop;
using CadMcp.SolidEdge.Topology;
using Microsoft.Extensions.Logging;

namespace CadMcp.SolidEdge.Resolution;

/// <summary>
/// Centralized document, model, plane, feature, and occurrence resolution with strict guard rails.
/// Eliminates silent fallbacks and null-body RuntimeBinderExceptions across all backend modules.
/// </summary>
internal static class ReferenceResolver
{
    internal static ILogger? DiagnosticsLogger { get; set; }

    public static dynamic GetActiveDocument(dynamic app)
    {
        if ((int)app.Documents.Count == 0)
            throw new InvalidOperationException("No active Solid Edge document. Create or open a document first.");
        return app.ActiveDocument;
    }

    public static void RequireDocumentType(dynamic doc, string operation, params int[] allowedTypes)
    {
        int docType;
        try
        {
            docType = Convert.ToInt32(doc.Type);
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"Could not determine active Solid Edge document type for {operation}.", ex);
        }

        if (Array.IndexOf(allowedTypes, docType) < 0)
        {
            string actualLabel = DescribeDocumentType(docType);
            string expectedLabel = string.Join(" or ", allowedTypes.Select(DescribeDocumentType).Distinct());
            throw new InvalidOperationException(
                $"{operation} requires an active {expectedLabel} document, but the active document is {actualLabel} (Type={docType}).");
        }
    }

    private static string DescribeDocumentType(int docType) => docType switch
    {
        SeConstants.IgPartDocument or SeConstants.IgSyncPartDocument => "Part (.par)",
        SeConstants.IgSheetMetalDocument or SeConstants.IgSyncSheetMetalDocument => "Sheet Metal (.psm)",
        SeConstants.IgAssemblyDocument or SeConstants.IgSyncAssemblyDocument => "Assembly (.asm)",
        SeConstants.IgWeldmentDocument => "Weldment (.pwd)",
        SeConstants.IgWeldmentAssemblyDocument => "Weldment Assembly (.asm)",
        SeConstants.IgDraftDocument => "Draft (.dft)",
        _ => $"Unknown({docType})"
    };

    public static dynamic GetPrimaryModel(dynamic doc, bool requireBody = true)
    {
        int count = (int)doc.Models.Count;
        if (count == 0)
            throw new InvalidOperationException("No solid model exists in the active document. Create a base feature first.");

        dynamic? model = null;
        if (count == 1)
        {
            model = doc.Models.Item(1);
        }
        else
        {
            for (int i = 1; i <= count; i++)
            {
                dynamic candidate = doc.Models.Item(i);
                bool isActive = false;
                try { isActive = (bool)candidate.IsBodyActive; }
                catch (Exception ex) { DiagnosticsLogger?.LogDebug(ex, "Could not read Model[{Index}].IsBodyActive.", i); }
                if (isActive)
                {
                    model = candidate;
                    break;
                }
            }
            if (model is null)
                throw new InvalidOperationException($"Document has {count} design bodies, but none reported IsBodyActive=true. Call cad_activate_body to select the target body explicitly.");
        }

        if (requireBody && model.Body is null)
            throw new InvalidOperationException("The active model has no valid solid body (the previous feature may have failed to compute geometry).");

        return model;
    }

    public static (int Index, object Model) ResolveModelByNameOrIndex(object docObj, string nameOrIndex, bool requireBody = true)
    {
        dynamic doc = docObj;
        if (string.IsNullOrWhiteSpace(nameOrIndex))
            throw new ArgumentException("Body name or 1-based index cannot be empty.", nameof(nameOrIndex));

        int count = (int)doc.Models.Count;
        if (count == 0)
            throw new InvalidOperationException("No solid bodies exist in the active document.");

        string trimmed = nameOrIndex.Trim();
        if (int.TryParse(trimmed, out int idx))
        {
            if (idx < 1 || idx > count)
                throw new ArgumentOutOfRangeException(nameof(nameOrIndex), $"Body index {idx} is out of range (1..{count}).");
            dynamic indexedModel = doc.Models.Item(idx);
            if (requireBody && indexedModel.Body is null)
                throw new InvalidOperationException($"Body #{idx} has no valid solid body.");
            return (idx, (object)indexedModel);
        }

        var available = new List<string>(count);
        var matches = new List<(int Index, object Model)>();
        for (int i = 1; i <= count; i++)
        {
            dynamic m = doc.Models.Item(i);
            string bodyName = "";
            try { bodyName = (string?)m.BodyName ?? ""; } catch { }
            if (string.IsNullOrWhiteSpace(bodyName))
                bodyName = ComInterop.TryGetName(m, $"Body_{i}");

            available.Add($"{i}:{bodyName}");
            if (string.Equals(bodyName, trimmed, StringComparison.OrdinalIgnoreCase))
                matches.Add((i, (object)m));
        }

        if (matches.Count > 1)
        {
            string idxs = string.Join(", ", matches.Select(x => x.Index));
            throw new InvalidOperationException($"Body name '{trimmed}' is ambiguous (matched indices {idxs}). Specify a 1-based body index instead.");
        }

        if (matches.Count == 1)
        {
            var match = matches[0];
            dynamic matchedModel = match.Model;
            if (requireBody && matchedModel.Body is null)
                throw new InvalidOperationException($"Body '{trimmed}' has no valid solid body.");
            return match;
        }

        throw new KeyNotFoundException(
            $"Body '{trimmed}' not found. Available bodies: [{string.Join(", ", available)}].");
    }

    public static int FindFeatureIndex(object modelObj, string featureName)
    {
        dynamic model = modelObj;
        dynamic features = model.Features;
        int count = (int)features.Count;
        for (int i = 1; i <= count; i++)
        {
            dynamic f = features.Item(i);
            string n = ComInterop.TryGetName(f, $"Feature_{i}");
            if (string.Equals(n, featureName, StringComparison.OrdinalIgnoreCase))
                return i;
        }
        return -1;
    }

    public static object ResolveFeatureByName(dynamic model, string name) =>
        ((object[])ResolveFeaturesByName(model, new[] { name }))[0];

    public static void EnsureOrderedMode(dynamic doc)
    {
        try { doc.ModelingMode = SeConstants.SeModelingModeOrdered; }
        catch (Exception ex) { DiagnosticsLogger?.LogDebug(ex, "Could not set ModelingMode=Ordered (normal on non-part docs)."); }
    }

    public static dynamic ResolveRefPlane(dynamic doc, PlaneReference planeRef, double offsetMm = 0)
    {
        return planeRef.Kind switch
        {
            PlaneReferenceKind.Standard => ResolveStandardOrOffset(doc, doc.RefPlanes.Item((int)planeRef.Standard), offsetMm),
            PlaneReferenceKind.Datum => ResolveStandardOrOffset(doc, ResolveDatumPlane(doc, planeRef.DatumName!), offsetMm),
            PlaneReferenceKind.Face => ResolvePlanarFacePlane(doc, planeRef.FaceIndex!.Value, offsetMm),
            _ => throw new ArgumentOutOfRangeException(nameof(planeRef), $"Unsupported plane reference kind: {planeRef.Kind}.")
        };
    }

    private static dynamic ResolveStandardOrOffset(dynamic doc, dynamic basePlane, double offsetMm)
    {
        if (Math.Abs(offsetMm) < 1e-6)
            return basePlane;

        int side = offsetMm >= 0 ? SeConstants.IgNormalSide : SeConstants.IgReverseNormalSide;
        return doc.RefPlanes.AddParallelByDistance(basePlane, SeConstants.MmToM(Math.Abs(offsetMm)), side);
    }

    private static dynamic ResolveDatumPlane(dynamic doc, string nameOrIndex)
    {
        dynamic refPlanes = doc.RefPlanes;
        int count = (int)refPlanes.Count;

        if (int.TryParse(nameOrIndex, out int idx))
        {
            if (idx < 1 || idx > count)
                throw new ArgumentOutOfRangeException(nameof(nameOrIndex), $"Datum plane index {idx} is out of range (1..{count}).");
            return refPlanes.Item(idx);
        }

        var available = new List<string>(count);
        for (int i = 1; i <= count; i++)
        {
            dynamic rp = refPlanes.Item(i);
            string n = ComInterop.TryGetName(rp, "");
            if (!string.IsNullOrEmpty(n))
            {
                available.Add($"{i}:{n}");
                if (string.Equals(n, nameOrIndex, StringComparison.OrdinalIgnoreCase))
                    return rp;
            }
            else
            {
                available.Add($"{i}:<unnamed>");
            }
        }

        throw new KeyNotFoundException(
            $"Datum plane '{nameOrIndex}' not found. Available RefPlanes: [{string.Join(", ", available)}].");
    }

    private static dynamic ResolvePlanarFacePlane(dynamic doc, int faceIndex, double offsetMm)
    {
        dynamic model = GetPrimaryModel(doc, requireBody: true);
        dynamic faces = model.Body.Faces(SeConstants.IgQueryAll);
        int count = (int)faces.Count;
        if (faceIndex < 1 || faceIndex > count)
            throw new ArgumentOutOfRangeException(nameof(faceIndex), $"Face index {faceIndex} is out of range (body has {count} faces).");

        dynamic face = faces.Item(faceIndex);
        string formName = TopologyQueryService.DescribeTopologyGeometry(face);
        if (!string.Equals(formName, "Planar", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"Face:{faceIndex} has geometry form '{formName}' and cannot be used as a sketch plane (must be Planar).");
        }

        int side = offsetMm >= 0 ? SeConstants.IgNormalSide : SeConstants.IgReverseNormalSide;
        return doc.RefPlanes.AddParallelByDistance(face, SeConstants.MmToM(Math.Abs(offsetMm)), side);
    }

    /// <summary>
    /// Creates a local reference plane normal to <paramref name="curveObj"/> at its start point,
    /// oriented relative to <paramref name="orientationPlaneObj"/>.
    /// </summary>
    public static object ResolveNormalToCurvePlane(object docObj, object curveObj, object orientationPlaneObj)
    {
        dynamic doc = docObj;
        return (object)doc.RefPlanes.AddNormalToCurve(
            curveObj,
            SeConstants.IgCurveStart,
            orientationPlaneObj,
            SeConstants.IgPivotStart,
            true);
    }

    /// <summary>
    /// Computes the orthogonal cross-section plane and offset/center coordinates perpendicular
    /// to the first segment of a 2D sweep path on <paramref name="pathPlane"/>.
    /// </summary>
    public static (object RefPlane, double CenterXMm, double CenterYMm) ResolveSweepSectionPlane(
        object docObj,
        StandardPlane pathPlane,
        Point2D startMm,
        Point2D nextMm)
    {
        dynamic doc = docObj;
        double dx = nextMm.X - startMm.X;
        double dy = nextMm.Y - startMm.Y;
        bool alongX = Math.Abs(dx) >= Math.Abs(dy);

        (StandardPlane secPlane, double offsetMm, double cxMm, double cyMm) = pathPlane switch
        {
            StandardPlane.TopXY => alongX
                ? (StandardPlane.RightYZ, startMm.X, startMm.Y, 0.0)
                : (StandardPlane.FrontXZ, startMm.Y, startMm.X, 0.0),
            StandardPlane.FrontXZ => alongX
                ? (StandardPlane.RightYZ, startMm.X, 0.0, startMm.Y)
                : (StandardPlane.TopXY, startMm.Y, startMm.X, 0.0),
            _ => alongX
                ? (StandardPlane.FrontXZ, startMm.X, 0.0, startMm.Y)
                : (StandardPlane.TopXY, startMm.Y, 0.0, startMm.X)
        };

        return ((object)ResolveRefPlane(doc, secPlane, offsetMm), cxMm, cyMm);
    }

    /// <summary>
    /// Resolves features by name (case-insensitive) from <paramref name="model"/>.
    /// Throws a descriptive KeyNotFoundException listing available features rather than silently guessing.
    /// </summary>
    public static object[] ResolveFeaturesByName(dynamic model, IReadOnlyList<string> names)
    {
        if (names.Count == 0)
            throw new ArgumentException("At least one feature name is required.");

        dynamic features = model.Features;
        int count = (int)features.Count;
        var available = new List<string>(count);
        var byName = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);

        for (int i = 1; i <= count; i++)
        {
            dynamic f = features.Item(i);
            string n = ComInterop.TryGetName(f, $"Feature_{i}");
            available.Add(n);
            byName.TryAdd(n, (object)f);
        }

        var matched = new List<object>(names.Count);
        var missing = new List<string>();
        foreach (string name in names)
        {
            if (byName.TryGetValue(name, out object? feat))
                matched.Add(feat);
            else
                missing.Add(name);
        }

        if (missing.Count > 0)
        {
            throw new KeyNotFoundException(
                $"Feature(s) not found: {string.Join(", ", missing)}. Available features: [{string.Join(", ", available)}].");
        }

        return matched.ToArray();
    }

    public static dynamic FindOccurrence(dynamic assy, string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Assembly occurrence name cannot be null or empty.", nameof(name));

        int count = (int)assy.Occurrences.Count;
        var entries = new List<(string Name, object Occ)>(count);
        for (int i = 1; i <= count; i++)
        {
            dynamic occ = assy.Occurrences.Item(i);
            string occName = ComInterop.TryGetName(occ, "");
            entries.Add((occName, (object)occ));
        }

        // 1. Exact match
        foreach (var (occName, occ) in entries)
            if (string.Equals(occName, name, StringComparison.OrdinalIgnoreCase))
                return occ;

        // 2. Prefix match (e.g. "Part1" matching "Part1.par:1")
        var prefixMatches = entries.Where(e =>
            e.Name.StartsWith(name + ".", StringComparison.OrdinalIgnoreCase) ||
            e.Name.StartsWith(name + ":", StringComparison.OrdinalIgnoreCase)).ToList();
        if (prefixMatches.Count == 1)
            return prefixMatches[0].Occ;

        // 3. Unambiguous substring match
        var containsMatches = entries.Where(e =>
            e.Name.Contains(name, StringComparison.OrdinalIgnoreCase)).ToList();
        if (containsMatches.Count == 1)
            return containsMatches[0].Occ;

        string available = string.Join(", ", entries.Select(e => e.Name));
        if (prefixMatches.Count > 1 || containsMatches.Count > 1)
            throw new InvalidOperationException(
                $"Assembly occurrence name '{name}' is ambiguous. Matching/available occurrences: [{available}].");

        throw new KeyNotFoundException(
            $"Assembly occurrence '{name}' not found. Available occurrences: [{available}].");
    }

    public static void ValidateBaseModel(dynamic model, string contextLabel)
    {
        if (model is null)
            throw new InvalidOperationException($"{contextLabel} returned a null Solid Edge model.");

        object? body = null;
        try { body = model.Body; } catch { }
        if (body is null)
            throw new InvalidOperationException($"{contextLabel} created a model with no valid solid body.");

        try
        {
            int featCount = (int)model.Features.Count;
            if (featCount > 0)
                ValidateFeatureStatus(model.Features.Item(featCount), contextLabel);
        }
        catch (InvalidOperationException) { throw; }
        catch (Exception ex) { DiagnosticsLogger?.LogDebug(ex, "ValidateBaseModel({Context}) could not inspect model.Features.", contextLabel); }
    }

    public static long EnsureNonEmptyFile(string fullPath, string operationName)
    {
        if (!File.Exists(fullPath))
            throw new IOException($"{operationName} did not produce output file '{fullPath}'.");
        long bytes = new FileInfo(fullPath).Length;
        if (bytes == 0)
            throw new IOException($"{operationName} produced an empty (0-byte) file at '{fullPath}'.");
        return bytes;
    }

    public static bool TryReadFeatureStatus(object featureObj, out int statusCode, out string statusDescription, ILogger? logger = null)
    {
        dynamic feature = featureObj;
        ILogger? effectiveLogger = logger ?? DiagnosticsLogger;
        statusCode = 0;
        statusDescription = string.Empty;
        try
        {
            object?[] descArgs = [""];
            object? raw = ComInterop.InvokeByRef((object)feature, "GetStatusEx", [0], descArgs);
            statusCode = Convert.ToInt32(raw);
            statusDescription = ComInterop.SanitizeBstr(descArgs[0]);
            return true;
        }
        catch (Exception ex1)
        {
            effectiveLogger?.LogDebug(ex1, "TryReadFeatureStatus: GetStatusEx failed; trying Status property fallback.");
            try
            {
                object?[] statusArgs = [""];
                object? raw = ComInterop.GetPropertyByRef((object)feature, "Status", [0], statusArgs);
                statusCode = Convert.ToInt32(raw);
                statusDescription = ComInterop.SanitizeBstr(statusArgs[0]);
                return true;
            }
            catch (Exception ex2)
            {
                effectiveLogger?.LogDebug(ex2, "TryReadFeatureStatus: GetPropertyByRef(Status) failed; trying plain Status property.");
                try
                {
                    statusCode = Convert.ToInt32(feature.Status);
                    return true;
                }
                catch (Exception ex3)
                {
                    effectiveLogger?.LogDebug(ex3, "TryReadFeatureStatus: neither GetStatusEx nor Status is exposed on feature object.");
                    return false;
                }
            }
        }
    }

    public static void ValidateFeatureStatus(dynamic feature, string contextLabel, ILogger? logger = null)
    {
        ILogger? effectiveLogger = logger ?? DiagnosticsLogger;
        if (!TryReadFeatureStatus(feature, out int status, out string statusDesc, effectiveLogger))
        {
            effectiveLogger?.LogWarning("ValidateFeatureStatus({Context}): neither GetStatusEx nor Status is exposed on feature object.", contextLabel);
            return;
        }

        if (status == SeConstants.IgFeatureFailed)
        {
            string name = ComInterop.TryGetName(feature, contextLabel);
            string detail = string.IsNullOrEmpty(statusDesc)
                ? "igFeatureFailed — check for zero-thickness tangency, self-intersection, or non-intersecting cutout"
                : $"igFeatureFailed: {statusDesc}";
            throw new InvalidOperationException($"{contextLabel} ('{name}') failed to compute geometry in Solid Edge ({detail}).");
        }

        if (status == SeConstants.IgFeatureWarned)
        {
            string name = ComInterop.TryGetName(feature, contextLabel);
            effectiveLogger?.LogWarning("{Context} ('{FeatureName}') computed with warning (igFeatureWarned): {Detail}",
                contextLabel, name, string.IsNullOrEmpty(statusDesc) ? "<no detail>" : statusDesc);
        }
    }

    public static void ValidateRelationStatus(dynamic relation, string contextLabel)
    {
        int status = Convert.ToInt32(relation.Status);
        if (status != SeConstants.IgRelation3dStatusSolved)
        {
            // Solid Edge occasionally defers 3D mate solving (DetailedStatus=0 Unknown) until DelayCompute=false + UpdateAll/DoIdle runs.
            try { relation.Application.DelayCompute = false; } catch { }
            try { relation.Parent.UpdateAll(); } catch { }
            try { relation.Application.DoIdle(); } catch { }
            status = Convert.ToInt32(relation.Status);
        }
        if (status != SeConstants.IgRelation3dStatusSolved)
        {
            string name = ComInterop.TryGetName(relation, contextLabel);
            string detail = "";
            try { detail = $" DetailedStatus={relation.DetailedStatus}"; } catch { }
            throw new InvalidOperationException(
                $"{contextLabel} ('{name}') could not be solved in Solid Edge (igRelation3dStatusUnsolved{detail} — check for conflicting or over-constrained mates).");
        }
    }

    public static void FitActiveView(dynamic doc)
    {
        try
        {
            dynamic app = doc.Application;
            dynamic? win = app.ActiveWindow;
            if (win is not null)
                win.View.Fit();
        }
        catch (Exception ex) { DiagnosticsLogger?.LogDebug(ex, "FitActiveView skipped (headless or no active view)."); }
    }
}
