using CadMcp.Core.Models;
using CadMcp.SolidEdge.Interop;

namespace CadMcp.SolidEdge.Resolution;

/// <summary>
/// Centralized document, model, plane, feature, and occurrence resolution with strict guard rails.
/// Eliminates silent fallbacks and null-body RuntimeBinderExceptions across all backend modules.
/// </summary>
internal static class ReferenceResolver
{
    public static dynamic GetActiveDocument(dynamic app)
    {
        if ((int)app.Documents.Count == 0)
            throw new InvalidOperationException("No active Solid Edge document. Create or open a document first.");
        return app.ActiveDocument;
    }

    public static dynamic GetPrimaryModel(dynamic doc, bool requireBody = true)
    {
        if ((int)doc.Models.Count == 0)
            throw new InvalidOperationException("No solid model exists in the active document. Create a base feature first.");

        dynamic model = doc.Models.Item(1);
        if (requireBody && model.Body is null)
            throw new InvalidOperationException("The active model has no valid solid body (the previous feature may have failed to compute geometry).");

        return model;
    }

    public static void EnsureOrderedMode(dynamic doc)
    {
        try { doc.ModelingMode = SeConstants.SeModelingModeOrdered; } catch { /* ignore on non-part docs */ }
    }

    public static dynamic ResolveRefPlane(dynamic doc, StandardPlane plane, double offsetMm)
    {
        dynamic basePlane = doc.RefPlanes.Item((int)plane);
        if (Math.Abs(offsetMm) < 1e-6)
            return basePlane;

        int side = offsetMm >= 0 ? SeConstants.IgRight : SeConstants.IgLeft;
        return doc.RefPlanes.AddParallelByDistance(basePlane, SeConstants.MmToM(Math.Abs(offsetMm)), side);
    }

    /// <summary>
    /// Computes the orthogonal cross-section plane and offset/center coordinates perpendicular
    /// to the first segment of a 2D sweep path on <paramref name="pathPlane"/>.
    /// </summary>
    public static (object RefPlane, double CenterYMm) ResolveSweepSectionPlane(
        object docObj,
        StandardPlane pathPlane,
        Point2D startMm,
        Point2D nextMm)
    {
        dynamic doc = docObj;
        double dx = nextMm.X - startMm.X;
        double dy = nextMm.Y - startMm.Y;
        bool alongX = Math.Abs(dx) >= Math.Abs(dy);

        StandardPlane secPlane = pathPlane switch
        {
            StandardPlane.TopXY => alongX ? StandardPlane.RightYZ : StandardPlane.FrontXZ,
            StandardPlane.FrontXZ => alongX ? StandardPlane.RightYZ : StandardPlane.TopXY,
            _ => alongX ? StandardPlane.FrontXZ : StandardPlane.TopXY
        };

        double offsetMm = alongX ? startMm.X : startMm.Y;
        double centerYMm = alongX ? startMm.Y : startMm.X;
        return ((object)ResolveRefPlane(doc, secPlane, offsetMm), centerYMm);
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
        int count = (int)assy.Occurrences.Count;
        var available = new List<string>(count);
        for (int i = 1; i <= count; i++)
        {
            dynamic occ = assy.Occurrences.Item(i);
            string occName = ComInterop.TryGetName(occ, "");
            available.Add(occName);
            if (string.Equals(occName, name, StringComparison.OrdinalIgnoreCase) ||
                occName.StartsWith(name + ".", StringComparison.OrdinalIgnoreCase) ||
                occName.StartsWith(name + ":", StringComparison.OrdinalIgnoreCase) ||
                occName.Contains(name, StringComparison.OrdinalIgnoreCase))
            {
                return occ;
            }
        }

        throw new KeyNotFoundException(
            $"Assembly occurrence '{name}' not found. Available occurrences: [{string.Join(", ", available)}].");
    }

    public static void FitActiveView(dynamic doc)
    {
        try
        {
            dynamic app = doc.Application;
            app.ActiveWindow.View.Fit();
        }
        catch { /* headless / hidden window may not have a view */ }
    }
}
