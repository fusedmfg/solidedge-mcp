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
                try { name = (string)v.Name; } catch { }
                try { displayName = (string)v.DisplayName; } catch { displayName = name; }
                try { formula = (string)v.Formula; } catch { }
                try { rawVal = Convert.ToDouble(v.Value); } catch { }
                results.Add(new CadVariableInfo(name, Math.Round(SeConstants.MToMm(rawVal), 4), formula, displayName, "mm/raw"));
            }
            return results;
        }, ct);

    public Task<OperationResult> SetVariableAsync(string name, string formulaOrValue, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActiveDoc();
            doc.Variables.Edit(name, formulaOrValue);
            return new OperationResult(true, $"Updated variable '{name}' = '{formulaOrValue}'.");
        }, ct);

    public Task<OperationResult> AddVariableAsync(string name, string formulaOrValue, string units = "mm", CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActiveDoc();
            int unitConst = units.ToLowerInvariant() switch
            {
                "deg" or "rad" or "angle" => SeConstants.IgUnitAngle,
                "kg" or "g" or "mass" => SeConstants.IgUnitMass,
                _ => SeConstants.IgUnitDistance
            };
            doc.Variables.Add(name, formulaOrValue, unitConst);
            return new OperationResult(true, $"Added variable '{name}' = '{formulaOrValue}' ({units}).");
        }, ct);
}
