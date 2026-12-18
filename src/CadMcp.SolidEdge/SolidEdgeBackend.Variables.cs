using CadMcp.Core.Models;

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
                try { name = (string)v.Name; } catch { }
                try { displayName = (string)v.DisplayName; } catch { displayName = name; }
                try { formula = (string)v.Formula; } catch { }
                try { rawVal = Convert.ToDouble(v.Value); } catch { }
                try { unitsType = Convert.ToInt32(v.UnitsType); } catch { }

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

            dynamic doc = GetActiveDoc();
            doc.Variables.Edit(name.Trim(), formulaOrValue.Trim());
            return new OperationResult(true, $"Updated variable '{name.Trim()}' = '{formulaOrValue.Trim()}'.");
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

            dynamic doc = GetActiveDoc();
            doc.Variables.Add(name.Trim(), formulaOrValue.Trim(), unitConst);
            return new OperationResult(true, $"Added variable '{name.Trim()}' = '{formulaOrValue.Trim()}' ({units}).");
        }, ct);
}
