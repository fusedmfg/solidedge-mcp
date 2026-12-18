using CadMcp.Core.Models;
using CadMcp.SolidEdge.Interop;
using Microsoft.Extensions.Logging;

namespace CadMcp.SolidEdge;

public sealed partial class SolidEdgeBackend
{
    public Task<IReadOnlyList<CadVariableInfo>> ListVariablesAsync(CancellationToken ct = default) =>
        _session.RunOnStaAsync<IReadOnlyList<CadVariableInfo>>(() =>
        {
            dynamic doc = GetActiveDoc();
            dynamic varList = doc.Variables.Query("*", SeConstants.SeVariableNameByBoth, SeConstants.SeVariableVarTypeBoth, false);
            int count = (int)varList.Count;
            var results = new List<CadVariableInfo>(count);
            for (int i = 1; i <= count; i++)
            {
                dynamic v = varList.Item(i);
                string name = "", displayName = "", formula = "";
                double rawVal = 0;
                int unitsType = 0;
                try { name = ComInterop.SanitizeBstr((object?)v.Name); }
                catch (Exception ex) { _logger.LogDebug(ex, "Could not read Variable[{Index}].Name.", i); }
                try { displayName = ComInterop.SanitizeBstr((object?)v.DisplayName); }
                catch (Exception ex) { _logger.LogDebug(ex, "Could not read Variable[{Index}].DisplayName.", i); displayName = name; }
                try { formula = ComInterop.SanitizeBstr((object?)v.Formula); }
                catch (Exception ex) { _logger.LogDebug(ex, "Could not read Variable[{Index}].Formula.", i); }
                try { rawVal = Convert.ToDouble(v.Value); }
                catch (Exception ex) { _logger.LogDebug(ex, "Could not read Variable[{Index}].Value.", i); }
                try { unitsType = Convert.ToInt32(v.UnitsType); }
                catch (Exception ex) { _logger.LogDebug(ex, "Could not read Variable[{Index}].UnitsType.", i); }

                (double displayVal, string unitLabel) = unitsType switch
                {
                    SeConstants.IgUnitDistance => (Math.Round(SeConstants.MToMm(rawVal), 4), "mm"),
                    SeConstants.IgUnitAngle => (Math.Round(rawVal * 180.0 / Math.PI, 4), "deg"),
                    SeConstants.IgUnitMass => (Math.Round(rawVal, 6), "kg"),
                    SeConstants.IgUnitArea => (Math.Round(rawVal * 1e6, 4), "mm²"),
                    SeConstants.IgUnitVolume => (Math.Round(rawVal * 1e9, 4), "mm³"),
                    SeConstants.IgUnitScalar => (Math.Round(rawVal, 6), "scalar"),
                    _ => (Math.Round(rawVal, 6), "raw")
                };

                results.Add(new CadVariableInfo(name, displayVal, formula, displayName, unitLabel));
            }
            return results;
        }, ct);

    public Task<OperationResult> SetVariableAsync(string name, string formulaOrValue, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("Variable name cannot be empty.", nameof(name));
            if (string.IsNullOrWhiteSpace(formulaOrValue))
                throw new ArgumentException("Variable formula or value cannot be empty.", nameof(formulaOrValue));

            string trimmedName = name.Trim();
            string trimmedVal = formulaOrValue.Trim();
            dynamic doc = GetActiveDoc();
            doc.Variables.Edit(trimmedName, trimmedVal);

            // Read-back verification via wildcard query (exact-name Query is case/display-name sensitive in Solid Edge)
            if (!VariableExistsInDocument(doc, trimmedName))
                throw new InvalidOperationException($"Variable '{trimmedName}' was not found in the active document after Variables.Edit.");

            return new OperationResult(true, $"Updated variable '{trimmedName}' = '{trimmedVal}'.");
        }, ct);

    public Task<OperationResult> AddVariableAsync(string name, string formulaOrValue, string units = "mm", CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("Variable name cannot be empty.", nameof(name));
            if (string.IsNullOrWhiteSpace(formulaOrValue))
                throw new ArgumentException("Variable formula or value cannot be empty.", nameof(formulaOrValue));

            int unitConst = (units ?? "mm").Trim().ToLowerInvariant() switch
            {
                "mm" or "cm" or "m" or "in" or "distance" or "length" => SeConstants.IgUnitDistance,
                "deg" or "rad" or "angle" => SeConstants.IgUnitAngle,
                "kg" or "g" or "mass" => SeConstants.IgUnitMass,
                "mm2" or "m2" or "area" => SeConstants.IgUnitArea,
                "mm3" or "m3" or "volume" => SeConstants.IgUnitVolume,
                "scalar" or "unitless" or "" => SeConstants.IgUnitScalar,
                _ => throw new ArgumentException($"Unsupported variable unit '{units}'. Expected mm, in, deg, rad, kg, area, volume, or scalar.", nameof(units))
            };

            string trimmedName = name.Trim();
            string trimmedVal = formulaOrValue.Trim();
            dynamic doc = GetActiveDoc();
            dynamic? added = doc.Variables.Add(trimmedName, trimmedVal, unitConst);
            if (added is null && !VariableExistsInDocument(doc, trimmedName))
                throw new InvalidOperationException($"Variable '{trimmedName}' was not found in the active document after Variables.Add.");

            return new OperationResult(true, $"Added variable '{trimmedName}' = '{trimmedVal}' ({units}).");
        }, ct);

    private static bool VariableExistsInDocument(dynamic doc, string targetName)
    {
        dynamic allVars = doc.Variables.Query("*", SeConstants.SeVariableNameByBoth, SeConstants.SeVariableVarTypeBoth, false);
        int count = (int)allVars.Count;
        for (int i = 1; i <= count; i++)
        {
            dynamic v = allVars.Item(i);
            string n = "", dn = "";
            try { n = ComInterop.SanitizeBstr((object?)v.Name); } catch { }
            try { dn = ComInterop.SanitizeBstr((object?)v.DisplayName); } catch { }
            if (string.Equals(n, targetName, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(dn, targetName, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }
}
