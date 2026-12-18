using CadMcp.Core.Models;
using CadMcp.SolidEdge.Interop;
using CadMcp.SolidEdge.Resolution;
using Microsoft.Extensions.Logging;

namespace CadMcp.SolidEdge;

public sealed partial class SolidEdgeBackend
{
    public Task<MaterialLibraryListResult> ListMaterialsAsync(string? libraryName = null, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            dynamic app = _session.GetApplicationOnSta();
            dynamic matTable = app.GetMaterialTable();

            List<string> libraries = GetMaterialLibrariesInternal((object)matTable);
            if (libraries.Count == 0)
                throw new InvalidOperationException("Solid Edge reported no installed material libraries.");

            string selectedLibrary = string.IsNullOrWhiteSpace(libraryName)
                ? libraries[0]
                : libraries.FirstOrDefault(l => string.Equals(l, libraryName.Trim(), StringComparison.OrdinalIgnoreCase))
                    ?? throw new KeyNotFoundException($"Material library '{libraryName}' not found. Available libraries: [{string.Join(", ", libraries)}].");

            List<string> materials = GetMaterialsFromLibraryInternal((object)matTable, selectedLibrary);
            return new MaterialLibraryListResult(selectedLibrary, libraries, materials);
        }, ct);

    public Task<MaterialInfo> GetMaterialAsync(CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            dynamic app = _session.GetApplicationOnSta();
            dynamic doc = GetActiveDoc();
            dynamic matTable = app.GetMaterialTable();

            object?[] nameArgs = [(object)doc, ""];
            ComInterop.InvokeByRef((object)matTable, "GetCurrentMaterialName", [1], _logger, nameArgs);
            string currentName = ComInterop.SanitizeBstr(nameArgs[1]);

            double? density = TryGetMaterialDoubleProp(matTable, doc, SeConstants.SeMatPropDensity);
            double? modulus = TryGetMaterialDoubleProp(matTable, doc, SeConstants.SeMatPropModulusElasticity);
            double? yield = TryGetMaterialDoubleProp(matTable, doc, SeConstants.SeMatPropYieldStress);

            return new MaterialInfo(currentName, density, modulus, yield);
        }, ct);

    public Task<OperationResult> SetMaterialAsync(string materialName, string? libraryName = null, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (string.IsNullOrWhiteSpace(materialName))
                throw new ArgumentException("Material name cannot be empty.", nameof(materialName));

            dynamic app = _session.GetApplicationOnSta();
            dynamic doc = GetActiveDoc();
            dynamic matTable = app.GetMaterialTable();

            List<string> libraries = GetMaterialLibrariesInternal((object)matTable);
            if (libraries.Count == 0)
                throw new InvalidOperationException("Solid Edge reported no installed material libraries.");

            string targetName = materialName.Trim();
            string? resolvedLibrary = null;
            string? resolvedMaterial = null;

            IEnumerable<string> searchLibraries;
            if (!string.IsNullOrWhiteSpace(libraryName))
            {
                string lib = libraries.FirstOrDefault(l => string.Equals(l, libraryName.Trim(), StringComparison.OrdinalIgnoreCase))
                    ?? throw new KeyNotFoundException($"Material library '{libraryName}' not found. Available libraries: [{string.Join(", ", libraries)}].");
                searchLibraries = [lib];
            }
            else
            {
                searchLibraries = libraries;
            }

            foreach (string lib in searchLibraries)
            {
                List<string> mats = GetMaterialsFromLibraryInternal((object)matTable, lib);
                string? exact = mats.FirstOrDefault(m => string.Equals(m, targetName, StringComparison.OrdinalIgnoreCase));
                if (exact is not null)
                {
                    resolvedLibrary = lib;
                    resolvedMaterial = exact;
                    break;
                }
            }

            if (resolvedLibrary is null || resolvedMaterial is null)
                throw new KeyNotFoundException($"Material '{targetName}' not found in {(string.IsNullOrWhiteSpace(libraryName) ? "any installed material library" : $"library '{libraryName}'")}. Call cad_list_materials to inspect available names.");

            ComInterop.Invoke((object)matTable, "ApplyMaterialToDoc", _logger, (object)doc, resolvedMaterial, resolvedLibrary);

            object?[] verifyArgs = [(object)doc, ""];
            ComInterop.InvokeByRef((object)matTable, "GetCurrentMaterialName", [1], _logger, verifyArgs);
            string applied = ComInterop.SanitizeBstr(verifyArgs[1]);
            if (!string.Equals(applied, resolvedMaterial, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"Solid Edge did not apply material '{resolvedMaterial}' from '{resolvedLibrary}' (current material: '{applied}').");

            double? density = TryGetMaterialDoubleProp(matTable, doc, SeConstants.SeMatPropDensity);
            return new OperationResult(
                true,
                $"Applied material '{applied}' from library '{resolvedLibrary}'" + (density is > 0 ? $" (density: {density.Value:F1} kg/m³)." : "."),
                applied,
                new { Library = resolvedLibrary, DensityKgPerM3 = density });
        }, ct);

    public Task<IReadOnlyList<DocumentPropertyInfo>> ListPropertiesAsync(string? propertySet = null, CancellationToken ct = default) =>
        _session.RunOnStaAsync<IReadOnlyList<DocumentPropertyInfo>>(() =>
        {
            dynamic doc = GetActiveDoc();
            dynamic propSets = doc.Properties;
            int setCount = (int)propSets.Count;
            var results = new List<DocumentPropertyInfo>();

            if (!string.IsNullOrWhiteSpace(propertySet))
            {
                dynamic set = ResolvePropertySet(propSets, propertySet);
                string setName = ComInterop.TryGetName(set, propertySet);
                CollectProperties(set, setName, results, _logger);
                return results;
            }

            for (int i = 1; i <= setCount; i++)
            {
                dynamic set = propSets.Item(i);
                string setName = ComInterop.TryGetName(set, $"Set_{i}");
                CollectProperties(set, setName, results, _logger);
            }
            return results;
        }, ct);

    public Task<OperationResult> SetPropertyAsync(string name, string value, string propertySet = "Custom", CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("Property name cannot be empty.", nameof(name));
            ArgumentNullException.ThrowIfNull(value);
            if (string.IsNullOrWhiteSpace(propertySet))
                throw new ArgumentException("Property set name cannot be empty.", nameof(propertySet));

            string trimmedName = name.Trim();
            string trimmedSet = propertySet.Trim();

            dynamic doc = GetActiveDoc();
            dynamic set = ResolvePropertySet(doc.Properties, trimmedSet);
            string resolvedSetName = ComInterop.TryGetName(set, trimmedSet);

            dynamic? existing = TryFindProperty(set, trimmedName);
            dynamic targetProp;
            if (existing is not null)
            {
                existing.Value = value;
                targetProp = existing;
            }
            else if (string.Equals(resolvedSetName, "Custom", StringComparison.OrdinalIgnoreCase))
            {
                targetProp = set.Add(trimmedName, value);
            }
            else
            {
                throw new KeyNotFoundException($"Property '{trimmedName}' does not exist in standard property set '{resolvedSetName}'. Use propertySet='Custom' to add new custom properties.");
            }

            try { set.Save(); }
            catch (Exception ex) { _logger.LogDebug(ex, "PropertySet.Save() failed for '{SetName}' (expected on unsaved documents).", resolvedSetName); }

            string actualVal = ComInterop.SanitizeBstr((object?)targetProp.Value);
            if (!string.Equals(actualVal, value, StringComparison.Ordinal))
                throw new InvalidOperationException($"Property '{resolvedSetName}.{trimmedName}' did not persist value '{value}' (read back '{actualVal}'; property may be read-only).");

            return new OperationResult(
                true,
                $"Set property '{resolvedSetName}.{trimmedName}' = '{actualVal}'.",
                trimmedName);
        }, ct);

    public Task<OperationResult> DeleteCustomPropertyAsync(string name, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("Custom property name cannot be empty.", nameof(name));

            string trimmedName = name.Trim();
            dynamic doc = GetActiveDoc();
            dynamic customSet = ResolvePropertySet(doc.Properties, "Custom");
            dynamic? prop = TryFindProperty(customSet, trimmedName);
            if (prop is null)
                throw new KeyNotFoundException($"Custom property '{trimmedName}' not found.");

            prop.Delete();
            try { customSet.Save(); }
            catch (Exception ex) { _logger.LogDebug(ex, "Custom PropertySet.Save() failed after deleting '{Name}'.", trimmedName); }

            if (TryFindProperty(customSet, trimmedName) is not null)
                throw new InvalidOperationException($"Solid Edge did not delete custom property '{trimmedName}'.");

            return new OperationResult(
                true,
                $"Deleted custom property '{trimmedName}'.",
                trimmedName);
        }, ct);

    // --- Helpers ---

    private List<string> GetMaterialLibrariesInternal(object matTable)
    {
        object?[] args = [null, 0];
        ComInterop.InvokeByRef(matTable, "GetMaterialLibraryList", [0, 1], _logger, args);
        return ExtractStringList(args[0]);
    }

    private List<string> GetMaterialsFromLibraryInternal(object matTable, string libraryName)
    {
        object?[] args = [libraryName, 0, null];
        ComInterop.InvokeByRef(matTable, "GetMaterialListFromLibrary", [1, 2], _logger, args);
        return ExtractStringList(args[2]);
    }

    private double? TryGetMaterialDoubleProp(dynamic matTable, dynamic doc, int propIndex)
    {
        try
        {
            object?[] args = [(object)doc, propIndex, null];
            ComInterop.InvokeByRef((object)matTable, "GetMaterialPropValueFromDoc", [2], _logger, args);
            if (args[2] is null) return null;
            double val = Convert.ToDouble(args[2]);
            return double.IsFinite(val) ? val : null;
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Could not read material property index {PropIndex}.", propIndex);
            return null;
        }
    }

    private static List<string> ExtractStringList(object? raw)
    {
        var list = new List<string>();
        if (raw is Array arr)
        {
            foreach (object? item in arr)
            {
                string s = ComInterop.SanitizeBstr(item);
                if (!string.IsNullOrWhiteSpace(s))
                    list.Add(s);
            }
        }
        return list;
    }

    private static dynamic ResolvePropertySet(dynamic propSets, string setName)
    {
        int count = (int)propSets.Count;
        var available = new List<string>(count);
        for (int i = 1; i <= count; i++)
        {
            dynamic s = propSets.Item(i);
            string n = ComInterop.TryGetName(s, $"Set_{i}");
            available.Add(n);
            if (string.Equals(n, setName, StringComparison.OrdinalIgnoreCase))
                return s;
        }
        throw new KeyNotFoundException($"Property set '{setName}' not found. Available property sets: [{string.Join(", ", available)}].");
    }

    private static void CollectProperties(dynamic propSet, string setName, List<DocumentPropertyInfo> target, ILogger logger)
    {
        // Enumerate via IEnumerable and skip empty-name tombstones left by Custom.Delete() on unsaved documents.
        foreach (dynamic prop in propSet)
        {
            string name = "";
            try { name = ComInterop.SanitizeBstr((object?)prop.Name); }
            catch (Exception ex) { logger.LogDebug(ex, "Could not read Property.Name in set '{SetName}'.", setName); }
            if (string.IsNullOrWhiteSpace(name))
                continue;

            string valStr = "";
            try
            {
                valStr = ComInterop.SanitizeBstr((object?)prop.Value);
            }
            catch (Exception ex) { logger.LogDebug(ex, "Could not read Property.Value for '{SetName}.{PropName}'.", setName, name); }

            target.Add(new DocumentPropertyInfo(setName, name, valStr));
        }
    }

    private static dynamic? TryFindProperty(dynamic propSet, string name)
    {
        foreach (dynamic prop in propSet)
        {
            string n = "";
            try { n = ComInterop.SanitizeBstr((object?)prop.Name); } catch { }
            if (string.Equals(n, name, StringComparison.OrdinalIgnoreCase))
                return prop;
        }
        return null;
    }
}
