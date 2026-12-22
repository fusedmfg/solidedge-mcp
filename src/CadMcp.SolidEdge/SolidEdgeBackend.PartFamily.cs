using System.Reflection;
using System.Runtime.InteropServices;
using CadMcp.Core.Models;
using CadMcp.SolidEdge.Interop;
using CadMcp.SolidEdge.Resolution;
using CadMcp.SolidEdge.Sketching;
using Microsoft.Extensions.Logging;

namespace CadMcp.SolidEdge;

public sealed partial class SolidEdgeBackend
{
    private static readonly int[] PartAndSheetMetalDocTypes =
    [
        SeConstants.IgPartDocument,
        SeConstants.IgSyncPartDocument,
        SeConstants.IgSheetMetalDocument,
        SeConstants.IgSyncSheetMetalDocument
    ];

    // === Tier 7 (#4): Family of Parts ===

    public Task<PartFamilyResult> ManagePartFamilyAsync(PartFamilyRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!Enum.IsDefined(request.Action))
            throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported PartFamilyAction '{request.Action}'.");

        switch (request.Action)
        {
            case PartFamilyAction.List:
                break;
            case PartFamilyAction.Add:
            case PartFamilyAction.Apply:
            case PartFamilyAction.Populate:
            case PartFamilyAction.Delete:
                RequireNonEmpty(request.MemberName, nameof(request.MemberName), request.Action);
                break;
            case PartFamilyAction.Copy:
            case PartFamilyAction.Rename:
                RequireNonEmpty(request.MemberName, nameof(request.MemberName), request.Action);
                RequireNonEmpty(request.NewMemberName, nameof(request.NewMemberName), request.Action);
                if (string.Equals(request.MemberName!.Trim(), request.NewMemberName!.Trim(), StringComparison.OrdinalIgnoreCase))
                    throw new ArgumentException("NewMemberName must differ from MemberName.", nameof(request));
                break;
            case PartFamilyAction.AddFamilyVariable:
            case PartFamilyAction.RemoveFamilyVariable:
                RequireNonEmpty(request.VariableName, nameof(request.VariableName), request.Action);
                break;
            case PartFamilyAction.SetVariableOverride:
                RequireNonEmpty(request.MemberName, nameof(request.MemberName), request.Action);
                RequireNonEmpty(request.VariableName, nameof(request.VariableName), request.Action);
                if (!request.VariableValue.HasValue || !double.IsFinite(request.VariableValue.Value))
                    throw new ArgumentOutOfRangeException(nameof(request), "VariableValue must be a finite number for SetVariableOverride.");
                break;
            case PartFamilyAction.SuppressFeature:
            case PartFamilyAction.UnsuppressFeature:
                RequireNonEmpty(request.MemberName, nameof(request.MemberName), request.Action);
                RequireNonEmpty(request.FeatureName, nameof(request.FeatureName), request.Action);
                break;
            case PartFamilyAction.SetMaterial:
                RequireNonEmpty(request.MemberName, nameof(request.MemberName), request.Action);
                RequireNonEmpty(request.MaterialName, nameof(request.MaterialName), request.Action);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported PartFamilyAction '{request.Action}'.");
        }

        return _session.RunOnStaAsync<PartFamilyResult>(() =>
        {
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "ManagePartFamily", PartAndSheetMetalDocTypes);
            dynamic fm = doc.FamilyMembers;

            string memberName = request.MemberName?.Trim() ?? "";
            string newMemberName = request.NewMemberName?.Trim() ?? "";
            string varName = request.VariableName?.Trim() ?? "";
            string featName = request.FeatureName?.Trim() ?? "";
            string matName = request.MaterialName?.Trim() ?? "";
            string msg;

            switch (request.Action)
            {
                case PartFamilyAction.List:
                {
                    PartFamilyResult state = ReadPartFamilyState((object)doc, _logger);
                    return state with { Message = $"Listed {state.Members.Count} family member(s) and {state.FamilyVariables.Count} family variable(s)." };
                }

                case PartFamilyAction.Add:
                {
                    dynamic created = fm.Add(memberName);
                    if (created is null)
                        throw new InvalidOperationException($"Solid Edge failed to create family member '{memberName}'.");
                    if (!string.IsNullOrWhiteSpace(request.Description))
                        created.Description = request.Description.Trim();
                    if (!string.IsNullOrWhiteSpace(request.OutputPath))
                    {
                        string outPath = Path.GetFullPath(request.OutputPath.Trim());
                        EnsureParentDirectory(outPath);
                        created.DocumentName = outPath;
                    }
                    msg = $"Added family member '{memberName}'.";
                    break;
                }

                case PartFamilyAction.Copy:
                {
                    _ = FindFamilyMember((object)fm, memberName);
                    dynamic copied = fm.Copy(memberName, newMemberName);
                    if (copied is null)
                        throw new InvalidOperationException($"Solid Edge failed to copy family member '{memberName}' to '{newMemberName}'.");
                    if (!string.IsNullOrWhiteSpace(request.Description))
                        copied.Description = request.Description.Trim();
                    msg = $"Copied family member '{memberName}' to '{newMemberName}'.";
                    break;
                }

                case PartFamilyAction.Apply:
                {
                    dynamic member = FindFamilyMember((object)fm, memberName);
                    member.Apply();
                    ReferenceResolver.FitActiveView(doc);
                    msg = $"Applied family member '{memberName}'.";
                    break;
                }

                case PartFamilyAction.Populate:
                {
                    string masterPath = GetDocumentFullName(doc, _logger);
                    if (string.IsNullOrWhiteSpace(masterPath) || !File.Exists(masterPath))
                        throw new InvalidOperationException("Save the master part/sheet-metal document to disk before populating a family member.");

                    dynamic member = FindFamilyMember((object)fm, memberName);
                    if (!string.IsNullOrWhiteSpace(request.OutputPath))
                    {
                        string outPath = Path.GetFullPath(request.OutputPath.Trim());
                        EnsureParentDirectory(outPath);
                        member.DocumentName = outPath;
                    }

                    string targetPath = ComInterop.SanitizeBstr((object?)member.DocumentName);
                    if (string.IsNullOrWhiteSpace(targetPath))
                        throw new InvalidOperationException($"Family member '{memberName}' has no DocumentName. Provide outputPath to populate it to disk.");
                    targetPath = Path.GetFullPath(targetPath);
                    EnsureParentDirectory(targetPath);

                    doc.Save();
                    long bytes = PopulateWithFreshFileCheck(targetPath, () => member.Populate(), $"FamilyMember.Populate({memberName})", _logger);
                    int status = Convert.ToInt32(member.Status);
                    if (status != SeConstants.SeFamilyStatusUpToDate)
                        throw new InvalidOperationException($"Family member '{memberName}' populated '{targetPath}' ({bytes} bytes) but reported status {DescribeFamilyMemberStatus(status)} ({status}) instead of UpToDate.");
                    msg = $"Populated family member '{memberName}' to '{targetPath}' ({bytes} bytes, Status=UpToDate).";
                    break;
                }

                case PartFamilyAction.Rename:
                {
                    dynamic member = FindFamilyMember((object)fm, memberName);
                    member.Name = newMemberName;
                    string actualName = ComInterop.SanitizeBstr((object?)member.Name);
                    if (!string.Equals(actualName, newMemberName, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException($"Solid Edge did not rename family member '{memberName}' to '{newMemberName}' (name is '{actualName}').");
                    msg = $"Renamed family member '{memberName}' to '{newMemberName}'.";
                    break;
                }

                case PartFamilyAction.Delete:
                {
                    dynamic member = FindFamilyMember((object)fm, memberName);
                    int beforeCount = (int)fm.Count;
                    member.Delete();
                    int afterCount = (int)fm.Count;
                    if (afterCount >= beforeCount)
                        throw new InvalidOperationException($"Solid Edge did not delete family member '{memberName}' (count remained {afterCount}).");
                    msg = $"Deleted family member '{memberName}'.";
                    break;
                }

                case PartFamilyAction.AddFamilyVariable:
                {
                    var varEntry = ResolveDocumentVariable((object)doc, varName, _logger);
                    fm.AddFamilyVariable(varEntry.Variable);
                    if (FindFamilyVariableIndex((object)fm, varName, _logger) < 1)
                        throw new InvalidOperationException($"Solid Edge did not add variable '{varName}' to FamilyMembers.FamilyVariable.");
                    msg = $"Added family variable '{varEntry.DisplayName}'.";
                    break;
                }

                case PartFamilyAction.RemoveFamilyVariable:
                {
                    var varEntry = ResolveDocumentVariable((object)doc, varName, _logger);
                    fm.RemoveFamilyVariable(varEntry.Variable);
                    if (FindFamilyVariableIndex((object)fm, varName, _logger) >= 1)
                        throw new InvalidOperationException($"Solid Edge did not remove variable '{varName}' from FamilyMembers.FamilyVariable.");
                    msg = $"Removed family variable '{varEntry.DisplayName}'.";
                    break;
                }

                case PartFamilyAction.SetVariableOverride:
                {
                    dynamic member = FindFamilyMember((object)fm, memberName);
                    var varEntry = ResolveDocumentVariable((object)doc, varName, _logger);
                    int memberVarIdx = FindMemberVariableIndex((object)member, varName, _logger);
                    if (memberVarIdx < 1)
                    {
                        fm.AddFamilyVariable(varEntry.Variable);
                        memberVarIdx = FindMemberVariableIndex((object)member, varName, _logger);
                        if (memberVarIdx < 1)
                            throw new InvalidOperationException($"Variable '{varName}' was added to the family table but was not found on member '{memberName}'.");
                    }

                    if (!varEntry.UnitsType.HasValue)
                        throw new InvalidOperationException($"Cannot convert SetVariableOverride value for variable '{varEntry.DisplayName}' because Variable.UnitsType could not be read from Solid Edge.");
                    double targetSi = DisplayToSiValue(request.VariableValue!.Value, varEntry.UnitsType.Value);
                    SetIndexedProperty((object)member, "Value", memberVarIdx, targetSi);
                    double readBackSi = Convert.ToDouble(GetIndexedProperty((object)member, "Value", memberVarIdx));
                    double tol = 1e-6 * Math.Max(1.0, Math.Abs(targetSi));
                    if (Math.Abs(readBackSi - targetSi) > tol)
                        throw new InvalidOperationException($"Family member '{memberName}' variable '{varEntry.DisplayName}' read-back mismatch: expected {targetSi:G6} SI, got {readBackSi:G6} SI.");

                    string unitLabel = DescribeUnitType(varEntry.UnitsType.Value);
                    msg = $"Set variable '{varEntry.DisplayName}' on member '{memberName}' to {request.VariableValue.Value:G6} {unitLabel}.";
                    break;
                }

                case PartFamilyAction.SuppressFeature:
                {
                    dynamic member = FindFamilyMember((object)fm, memberName);
                    dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: false);
                    object feat = ReferenceResolver.ResolveFeatureByName(model, featName);
                    member.AddSuppressedFeature(feat);
                    if (!MemberHasSuppressedFeature((object)member, featName, _logger))
                        throw new InvalidOperationException($"Solid Edge did not suppress feature '{featName}' on family member '{memberName}'.");
                    msg = $"Suppressed feature '{featName}' on family member '{memberName}'.";
                    break;
                }

                case PartFamilyAction.UnsuppressFeature:
                {
                    dynamic member = FindFamilyMember((object)fm, memberName);
                    dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: false);
                    object feat = ReferenceResolver.ResolveFeatureByName(model, featName);
                    member.RemoveSuppressedFeature(feat);
                    if (MemberHasSuppressedFeature((object)member, featName, _logger))
                        throw new InvalidOperationException($"Solid Edge did not unsuppress feature '{featName}' on family member '{memberName}'.");
                    msg = $"Unsuppressed feature '{featName}' on family member '{memberName}'.";
                    break;
                }

                case PartFamilyAction.SetMaterial:
                {
                    dynamic member = FindFamilyMember((object)fm, memberName);
                    string targetPath = ComInterop.SanitizeBstr((object?)member.DocumentName);
                    if (string.IsNullOrWhiteSpace(targetPath) || !File.Exists(targetPath))
                        throw new InvalidOperationException($"Family member '{memberName}' must be populated to disk (action=Populate) before calling SetMaterial (Solid Edge updates material on the populated member file).");
                    member.SetMaterial(matName);
                    object?[] matArgs = [""];
                    ComInterop.InvokeByRef((object)member, "GetMaterial", [0], _logger, matArgs);
                    string actualMat = ComInterop.SanitizeBstr(matArgs[0]);
                    if (!string.Equals(actualMat, matName, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException($"Family member '{memberName}' material read-back mismatch: expected '{matName}', got '{actualMat}'.");
                    msg = $"Set material of family member '{memberName}' to '{actualMat}'.";
                    break;
                }

                default:
                    throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported PartFamilyAction '{request.Action}'.");
            }

            PartFamilyResult snapshot = ReadPartFamilyState((object)doc, _logger);
            if (request.Action == PartFamilyAction.Add &&
                !snapshot.Members.Any(m => string.Equals(m.Name, memberName, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException($"Solid Edge did not register new family member '{memberName}'.");
            if (request.Action == PartFamilyAction.Copy &&
                !snapshot.Members.Any(m => string.Equals(m.Name, newMemberName, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException($"Solid Edge did not register copied family member '{newMemberName}'.");
            if (request.Action == PartFamilyAction.Rename &&
                (!snapshot.Members.Any(m => string.Equals(m.Name, newMemberName, StringComparison.OrdinalIgnoreCase)) ||
                 snapshot.Members.Any(m => string.Equals(m.Name, memberName, StringComparison.OrdinalIgnoreCase))))
                throw new InvalidOperationException($"Solid Edge did not complete rename of family member '{memberName}' to '{newMemberName}'.");
            if (request.Action == PartFamilyAction.Delete &&
                snapshot.Members.Any(m => string.Equals(m.Name, memberName, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException($"Solid Edge did not remove family member '{memberName}'.");

            return snapshot with { Message = msg };
        }, ct);
    }

    // === Tier 7 (#4): Part Configurations ===

    public Task<PartConfigurationResult> ManagePartConfigurationAsync(
        PartConfigAction action,
        string? name = null,
        string? newName = null,
        CancellationToken ct = default)
    {
        if (!Enum.IsDefined(action))
            throw new ArgumentOutOfRangeException(nameof(action), $"Unsupported PartConfigAction '{action}'.");

        if (action is PartConfigAction.Add or PartConfigAction.Apply or PartConfigAction.Update or PartConfigAction.Rename or PartConfigAction.Delete)
            RequireNonEmpty(name, nameof(name), action);
        if (action == PartConfigAction.Rename)
        {
            RequireNonEmpty(newName, nameof(newName), action);
            if (string.Equals(name!.Trim(), newName!.Trim(), StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("newName must differ from name.", nameof(newName));
        }

        return _session.RunOnStaAsync<PartConfigurationResult>(() =>
        {
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "ManagePartConfiguration", PartAndSheetMetalDocTypes);
            dynamic configs = doc.PartConfigurations;

            string trimmedName = name?.Trim() ?? "";
            string trimmedNew = newName?.Trim() ?? "";
            List<string> beforeSnapshotNames = action == PartConfigAction.TakeSnapshot
                ? ReadPartConfigurationNames((object)configs)
                : [];
            bool beforeHadSnapshot = beforeSnapshotNames.Any(n => n.Contains("Snapshot", StringComparison.OrdinalIgnoreCase));

            string msg;

            switch (action)
            {
                case PartConfigAction.List:
                {
                    List<string> list = ReadPartConfigurationNames((object)configs);
                    return new PartConfigurationResult(list, $"Listed {list.Count} part configuration(s).");
                }
                case PartConfigAction.Add:
                {
                    dynamic added = configs.Add(trimmedName);
                    if (added is null)
                        throw new InvalidOperationException($"Solid Edge failed to add part configuration '{trimmedName}'.");
                    msg = $"Added part configuration '{trimmedName}'.";
                    break;
                }
                case PartConfigAction.Apply:
                {
                    dynamic cfg = FindPartConfiguration((object)configs, trimmedName);
                    cfg.Apply();
                    msg = $"Applied part configuration '{trimmedName}'.";
                    break;
                }
                case PartConfigAction.Update:
                {
                    dynamic cfg = FindPartConfiguration((object)configs, trimmedName);
                    cfg.Update();
                    msg = $"Updated part configuration '{trimmedName}'.";
                    break;
                }
                case PartConfigAction.Rename:
                {
                    dynamic cfg = FindPartConfiguration((object)configs, trimmedName);
                    cfg.Name = trimmedNew;
                    msg = $"Renamed part configuration '{trimmedName}' to '{trimmedNew}'.";
                    break;
                }
                case PartConfigAction.Delete:
                {
                    dynamic cfg = FindPartConfiguration((object)configs, trimmedName);
                    cfg.Delete();
                    msg = $"Deleted part configuration '{trimmedName}'.";
                    break;
                }
                case PartConfigAction.TakeSnapshot:
                {
                    configs.TakeSnapshot();
                    msg = "Captured part configuration snapshot.";
                    break;
                }
                case PartConfigAction.RestoreSnapshot:
                {
                    configs.RestoreSnapshot();
                    msg = "Restored part configuration snapshot.";
                    break;
                }
                default:
                    throw new ArgumentOutOfRangeException(nameof(action), $"Unsupported PartConfigAction '{action}'.");
            }

            List<string> names = ReadPartConfigurationNames((object)configs);
            if (action == PartConfigAction.Add && !names.Any(n => string.Equals(n, trimmedName, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException($"Solid Edge did not register part configuration '{trimmedName}'.");
            if (action == PartConfigAction.Delete && names.Any(n => string.Equals(n, trimmedName, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException($"Solid Edge did not delete part configuration '{trimmedName}'.");
            if (action == PartConfigAction.Rename &&
                (!names.Any(n => string.Equals(n, trimmedNew, StringComparison.OrdinalIgnoreCase)) ||
                 names.Any(n => string.Equals(n, trimmedName, StringComparison.OrdinalIgnoreCase))))
                throw new InvalidOperationException($"Solid Edge did not rename part configuration '{trimmedName}' to '{trimmedNew}' (found: [{string.Join(", ", names)}]).");
            if (action == PartConfigAction.TakeSnapshot)
            {
                bool hasSnapshot = names.Any(n => n.Contains("Snapshot", StringComparison.OrdinalIgnoreCase));
                bool addedNew = names.Count > beforeSnapshotNames.Count;
                if (!hasSnapshot || (!beforeHadSnapshot && !addedNew))
                    throw new InvalidOperationException($"PartConfigurations.TakeSnapshot did not create a snapshot configuration (before: [{string.Join(", ", beforeSnapshotNames)}], after: [{string.Join(", ", names)}]).");
            }

            return new PartConfigurationResult(names, msg);
        }, ct);
    }

    // === Tier 7 (#4): Adjustable Part Definition ===

    public Task<AdjustablePartInfo> GetAdjustablePartAsync(CancellationToken ct = default) =>
        _session.RunOnStaAsync<AdjustablePartInfo>(() =>
        {
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "GetAdjustablePart", PartAndSheetMetalDocTypes);
            AdjustablePartInfo info = ReadAdjustablePartState((object)doc, _logger);
            return info with { Message = $"Read adjustable part definition (IsAdjustablePart={info.IsAdjustablePart}, {info.Variables.Count} variable(s))." };
        }, ct);

    public Task<AdjustablePartInfo> SetAdjustablePartAsync(SetAdjustablePartRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!request.ClearAll && (request.Variables is null || request.Variables.Count == 0) && !request.AdjustToFit.HasValue)
            throw new ArgumentException("Specify ClearAll=true, at least one entry in Variables, or AdjustToFit.", nameof(request));

        if (!request.ClearAll && request.Variables is { Count: > 0 })
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < request.Variables.Count; i++)
            {
                AdjustableVariableEntry entry = request.Variables[i]
                    ?? throw new ArgumentException($"Variables[{i}] cannot be null.", nameof(request));
                if (string.IsNullOrWhiteSpace(entry.VariableName))
                    throw new ArgumentException($"Variables[{i}].VariableName cannot be empty.", nameof(request));
                if (!seen.Add(entry.VariableName.Trim()))
                    throw new ArgumentException($"Duplicate variable '{entry.VariableName.Trim()}' in Variables.", nameof(request));
            }
        }

        return _session.RunOnStaAsync<AdjustablePartInfo>(() =>
        {
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "SetAdjustablePart", PartAndSheetMetalDocTypes);
            dynamic adj = doc.AdjustableDefinition;

            if (request.ClearAll)
            {
                adj.RemoveAllAdjustables();
                if (request.AdjustToFit.HasValue)
                    adj.AdjustToFit = request.AdjustToFit.Value;

                AdjustablePartInfo cleared = ReadAdjustablePartState((object)doc, _logger);
                if (cleared.IsAdjustablePart || cleared.Variables.Count > 0)
                    throw new InvalidOperationException($"RemoveAllAdjustables did not clear adjustable state (IsAdjustablePart={cleared.IsAdjustablePart}, Count={cleared.Variables.Count}).");
                if (request.AdjustToFit.HasValue && cleared.AdjustToFit != request.AdjustToFit.Value)
                    throw new InvalidOperationException($"Solid Edge did not update AdjustToFit to {request.AdjustToFit.Value} (remains {cleared.AdjustToFit}).");
                return cleared with { Message = "Cleared all adjustable part variables." };
            }

            int expectedCount = -1;
            if (request.Variables is { Count: > 0 })
            {
                int count = request.Variables.Count;
                var varObjects = new object[count];
                var notes = new string[count];
                for (int i = 0; i < count; i++)
                {
                    var entry = request.Variables[i];
                    var resolved = ResolveDocumentVariable((object)doc, entry.VariableName.Trim(), _logger);
                    varObjects[i] = resolved.Variable;
                    notes[i] = entry.Note?.Trim() ?? "";
                }

#pragma warning disable CA1416
                object?[] callArgs = [count, ComInterop.ToDispatchArray(varObjects), notes];
#pragma warning restore CA1416
                ComInterop.InvokeByRef((object)adj, "SetAdjustables", [1, 2], _logger, callArgs);
                expectedCount = count;
            }

            if (request.AdjustToFit.HasValue)
                adj.AdjustToFit = request.AdjustToFit.Value;

            AdjustablePartInfo after = ReadAdjustablePartState((object)doc, _logger);
            if (expectedCount > 0)
            {
                if (!after.IsAdjustablePart)
                    throw new InvalidOperationException("SetAdjustables did not mark the document as an adjustable part (IsAdjustablePart=false).");
                if (after.Variables.Count != expectedCount)
                    throw new InvalidOperationException($"Expected {expectedCount} adjustable variable(s) after SetAdjustables, got {after.Variables.Count}.");
            }
            if (request.AdjustToFit.HasValue && after.AdjustToFit != request.AdjustToFit.Value)
                throw new InvalidOperationException($"Solid Edge did not update AdjustToFit to {request.AdjustToFit.Value} (remains {after.AdjustToFit}).");

            return after with { Message = $"Updated adjustable part definition (IsAdjustablePart={after.IsAdjustablePart}, AdjustToFit={after.AdjustToFit}, {after.Variables.Count} variable(s))." };
        }, ct);
    }

    // === Tier 7 (#4): Divided Parts ===

    public Task<DividedPartListResult> ManageDividedPartAsync(DividedPartRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!Enum.IsDefined(request.Action))
            throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported DividedPartAction '{request.Action}'.");
        if (!double.IsFinite(request.PlaneOffsetMm))
            throw new ArgumentOutOfRangeException(nameof(request), "PlaneOffsetMm must be a finite number.");

        switch (request.Action)
        {
            case DividedPartAction.List:
            case DividedPartAction.PopulateAll:
                break;
            case DividedPartAction.Add:
                RequireNonEmpty(request.OutputPath, nameof(request.OutputPath), request.Action);
                break;
            case DividedPartAction.Populate:
            case DividedPartAction.Delete:
                if (!request.DividedPartIndex.HasValue || request.DividedPartIndex.Value < 1)
                    throw new ArgumentOutOfRangeException(nameof(request), $"DividedPartIndex must be >= 1 for action '{request.Action}'.");
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported DividedPartAction '{request.Action}'.");
        }

        return _session.RunOnStaAsync<DividedPartListResult>(() =>
        {
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "ManageDividedPart", PartAndSheetMetalDocTypes);
            dynamic dps = doc.DividedParts;

            string msg;
            switch (request.Action)
            {
                case DividedPartAction.List:
                {
                    var items = ReadDividedPartsList((object)dps, _logger);
                    return new DividedPartListResult(items, $"Listed {items.Count} divided part entry/entries.");
                }

                case DividedPartAction.Add:
                {
                    ReferenceResolver.EnsureOrderedMode(doc);
                    _ = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);

                    string fullOut = Path.GetFullPath(request.OutputPath!.Trim());
                    EnsureParentDirectory(fullOut);

                    dynamic cutPlane = ResolvePersistentRefPlane(doc, request.CuttingPlane, request.PlaneOffsetMm);
                    int cutDir = request.ReverseCutDirection
                        ? SeConstants.SeDividedPartCutReverseNormal
                        : SeConstants.SeDividedPartCutNormal;

                    int beforeCount = (int)dps.Count;
                    dynamic? dp = dps.Add(cutPlane, cutDir, fullOut);
                    if (dp is null)
                        throw new InvalidOperationException($"Solid Edge failed to add divided part '{fullOut}'.");
                    int afterCount = (int)dps.Count;
                    if (afterCount <= beforeCount)
                        throw new InvalidOperationException($"DividedParts.Add did not add an entry (count remained {afterCount}).");

                    if (request.Populate)
                    {
                        RequireSavedMasterDocument(doc, "DividedPart.Populate", _logger);
                        doc.Save();
                        long bytes = PopulateWithFreshFileCheck(fullOut, () => dp.Populate(), "DividedPart.Populate", _logger);
                        int st = ReadDividedPartStatus((object)dp, _logger);
                        if (st != SeConstants.SeDividedStatusUpToDate)
                            throw new InvalidOperationException($"Divided part populated '{fullOut}' ({bytes} bytes) but status is {DescribeDividedPartStatus(st)} ({st}) instead of UpToDate.");
                        msg = $"Added and populated divided part to '{fullOut}' ({bytes} bytes).";
                    }
                    else
                    {
                        msg = $"Added divided part definition targeting '{fullOut}'.";
                    }
                    break;
                }

                case DividedPartAction.Populate:
                {
                    int idx = request.DividedPartIndex!.Value;
                    int count = (int)dps.Count;
                    if (idx > count)
                        throw new ArgumentOutOfRangeException(nameof(request), $"DividedPartIndex {idx} is out of range (1..{count}).");

                    dynamic dp = dps.Item(idx);
                    string targetPath = ComInterop.SanitizeBstr((object?)dp.DocumentName);
                    if (string.IsNullOrWhiteSpace(targetPath))
                        throw new InvalidOperationException($"DividedPart #{idx} is the trailing remainder entry with no DocumentName and cannot be populated.");

                    RequireSavedMasterDocument(doc, "DividedPart.Populate", _logger);
                    targetPath = Path.GetFullPath(targetPath);
                    EnsureParentDirectory(targetPath);
                    doc.Save();
                    long bytes = PopulateWithFreshFileCheck(targetPath, () => dp.Populate(), $"DividedPart[{idx}].Populate", _logger);
                    int st = ReadDividedPartStatus((object)dp, _logger);
                    if (st != SeConstants.SeDividedStatusUpToDate)
                        throw new InvalidOperationException($"DividedPart #{idx} populated '{targetPath}' ({bytes} bytes) but status is {DescribeDividedPartStatus(st)} ({st}) instead of UpToDate.");
                    msg = $"Populated divided part #{idx} to '{targetPath}' ({bytes} bytes).";
                    break;
                }

                case DividedPartAction.PopulateAll:
                {
                    int count = (int)dps.Count;
                    var targets = new List<(int Index, dynamic Entry, string Path)>();
                    for (int i = 1; i <= count; i++)
                    {
                        dynamic dp = dps.Item(i);
                        string docName = ComInterop.SanitizeBstr((object?)dp.DocumentName);
                        if (!string.IsNullOrWhiteSpace(docName))
                            targets.Add((i, dp, Path.GetFullPath(docName)));
                    }
                    if (targets.Count == 0)
                        throw new InvalidOperationException("No non-remainder divided part definitions exist to populate.");

                    RequireSavedMasterDocument(doc, "DividedPart.PopulateAll", _logger);
                    doc.Save();
                    foreach (var (idx, dp, path) in targets)
                    {
                        EnsureParentDirectory(path);
                        long bytes = PopulateWithFreshFileCheck(path, () => dp.Populate(), $"DividedPart[{idx}].Populate", _logger);
                        int st = ReadDividedPartStatus((object)dp, _logger);
                        if (st != SeConstants.SeDividedStatusUpToDate)
                            throw new InvalidOperationException($"DividedPart #{idx} populated '{path}' ({bytes} bytes) but status is {DescribeDividedPartStatus(st)} ({st}) instead of UpToDate.");
                    }
                    msg = $"Populated {targets.Count} divided part file(s).";
                    break;
                }

                case DividedPartAction.Delete:
                {
                    int idx = request.DividedPartIndex!.Value;
                    int beforeCount = (int)dps.Count;
                    if (idx > beforeCount)
                        throw new ArgumentOutOfRangeException(nameof(request), $"DividedPartIndex {idx} is out of range (1..{beforeCount}).");
                    dynamic dp = dps.Item(idx);
                    dp.Delete();
                    int afterCount = (int)dps.Count;
                    if (afterCount >= beforeCount)
                        throw new InvalidOperationException($"Solid Edge did not delete divided part #{idx} (count remained {afterCount}).");
                    msg = $"Deleted divided part #{idx}.";
                    break;
                }

                default:
                    throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported DividedPartAction '{request.Action}'.");
            }

            var updated = ReadDividedPartsList((object)dps, _logger);
            return new DividedPartListResult(updated, msg);
        }, ct);
    }

    // === Tier 7 (#4): Mirror Part Export (Linked or Unlinked) ===

    public Task<OperationResult> SaveMirrorPartAsync(SaveMirrorPartRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.OutputPath))
            throw new ArgumentException("OutputPath cannot be empty.", nameof(request));
        if (!double.IsFinite(request.PlaneOffsetMm))
            throw new ArgumentOutOfRangeException(nameof(request), "PlaneOffsetMm must be a finite number.");

        return _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "SaveMirrorPart", PartAndSheetMetalDocTypes);
            _ = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);

            if (request.LinkToOriginal)
            {
                RequireSavedMasterDocument(doc, "SaveMirrorPart (LinkToOriginal=true)", _logger);
                doc.Save();
            }

            string fullPath = Path.GetFullPath(request.OutputPath.Trim());
            EnsureParentDirectory(fullPath);
            if (File.Exists(fullPath))
                File.Delete(fullPath);

            dynamic mirrorPlane = ResolvePersistentRefPlane(doc, request.MirrorPlane, request.PlaneOffsetMm);
            doc.Models.SaveAsMirrorPart(fullPath, mirrorPlane, request.LinkToOriginal);

            long bytes = ReferenceResolver.EnsureNonEmptyFile(fullPath, "SaveAsMirrorPart");
            return new OperationResult(
                true,
                $"Saved {(request.LinkToOriginal ? "linked" : "unlinked")} mirror part to '{fullPath}' ({bytes} bytes).",
                Path.GetFileName(fullPath),
                new { FilePath = fullPath, Bytes = bytes, LinkToOriginal = request.LinkToOriginal });
        }, ct);
    }

    // === Tier 7 (#4): Copied / Derived Parts ===

    public Task<OperationResult> InsertCopiedPartAsync(InsertCopiedPartRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.SourceFilePath))
            throw new ArgumentException("SourceFilePath cannot be empty.", nameof(request));
        if (!double.IsFinite(request.ScaleX) || request.ScaleX <= 0 ||
            !double.IsFinite(request.ScaleY) || request.ScaleY <= 0 ||
            !double.IsFinite(request.ScaleZ) || request.ScaleZ <= 0)
            throw new ArgumentOutOfRangeException(nameof(request), "ScaleX, ScaleY, and ScaleZ must be finite positive numbers.");
        if (!double.IsFinite(request.MirrorPlaneOffsetMm))
            throw new ArgumentOutOfRangeException(nameof(request), "MirrorPlaneOffsetMm must be a finite number.");

        string fullSrc = Path.GetFullPath(request.SourceFilePath.Trim());
        if (!File.Exists(fullSrc))
            throw new FileNotFoundException($"Source part file not found: '{fullSrc}'.", fullSrc);

        return _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "InsertCopiedPart", PartAndSheetMetalDocTypes);
            ReferenceResolver.EnsureOrderedMode(doc);

            object mirrorArg = request.MirrorPlane.HasValue
                ? (object)ResolvePersistentRefPlane(doc, request.MirrorPlane.Value, request.MirrorPlaneOffsetMm)
                : Type.Missing;
            object memberArg = !string.IsNullOrWhiteSpace(request.FamilyOfPartsMember)
                ? request.FamilyOfPartsMember.Trim()
                : Type.Missing;

            bool useEx = request.MergeIntoSingleBody || !string.IsNullOrWhiteSpace(request.ConfigName) || request.DeleteVoids;
            dynamic? createdModel;
            if (useEx)
            {
                createdModel = ComInterop.Invoke(
                    (object)doc.Models,
                    "AddCopiedPartEx",
                    _logger,
                    fullSrc,
                    request.ScaleX,
                    request.ScaleY,
                    request.ScaleZ,
                    mirrorArg,
                    request.Flatten,
                    memberArg,
                    Type.Missing,
                    request.MergeIntoSingleBody,
                    request.ConfigName?.Trim() ?? "",
                    request.DeleteVoids);
            }
            else
            {
                createdModel = ComInterop.Invoke(
                    (object)doc.Models,
                    "AddCopiedPart",
                    _logger,
                    fullSrc,
                    request.ScaleX,
                    request.ScaleY,
                    request.ScaleZ,
                    mirrorArg,
                    request.Flatten,
                    memberArg,
                    Type.Missing);
            }

            if (createdModel is null || createdModel.Body is null)
                throw new InvalidOperationException($"Solid Edge failed to insert copied part from '{fullSrc}'.");

            double volMm3 = Math.Round(Convert.ToDouble(createdModel.Body.Volume) * 1e9, 4);
            if (!double.IsFinite(volMm3) || volMm3 <= 0)
                throw new InvalidOperationException($"Inserted copied part from '{fullSrc}' produced zero/invalid volume ({volMm3} mm³).");

            int cpCount = (int)createdModel.CopiedParts.Count;
            if (cpCount < 1)
                throw new InvalidOperationException($"AddCopiedPart returned a body but Model.CopiedParts is empty.");
            dynamic cp = createdModel.CopiedParts.Item(cpCount);
            string cpName = ComInterop.TryGetName(cp, $"CopiedPart_{cpCount}");
            string actualMember = ReadStringSafe(() => (object?)cp.FamilyOfPartsMember, _logger, "CopiedPart.FamilyOfPartsMember");
            string actualConfig = ReadStringSafe(() => (object?)cp.ConfigName, _logger, "CopiedPart.ConfigName");
            bool isBroken = ReadBoolRequired(() => (bool)cp.IsBroken, "CopiedPart.IsBroken");
            double? actualScaleX = null, actualScaleY = null, actualScaleZ = null;
            if (!isBroken)
            {
                var scale = ReadCopiedPartScale((object)cp, _logger);
                actualScaleX = scale.ScaleX;
                actualScaleY = scale.ScaleY;
                actualScaleZ = scale.ScaleZ;
            }
            bool isUpToDate = ReadBoolSafe(() => (bool)cp.IsUpToDate, _logger, "CopiedPart.IsUpToDate");
            bool isFlattened = ReadBoolSafe(() => (bool)cp.IsFlattened, _logger, "CopiedPart.IsFlattened");
            bool mergeSingle = ReadBoolSafe(() => (bool)cp.MergeIntoSingleBody, _logger, "CopiedPart.MergeIntoSingleBody");

            if (!string.IsNullOrWhiteSpace(request.FamilyOfPartsMember) &&
                !string.Equals(actualMember, request.FamilyOfPartsMember.Trim(), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"AddCopiedPart did not select family member '{request.FamilyOfPartsMember.Trim()}' (actual: '{actualMember}').");
            if (!string.IsNullOrWhiteSpace(request.ConfigName) &&
                !string.Equals(actualConfig, request.ConfigName.Trim(), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"AddCopiedPartEx did not apply config '{request.ConfigName.Trim()}' (actual: '{actualConfig}').");
            if (request.MergeIntoSingleBody && !mergeSingle)
                throw new InvalidOperationException("AddCopiedPartEx did not persist MergeIntoSingleBody=true.");
            if (request.Flatten && !isFlattened)
                throw new InvalidOperationException("AddCopiedPart did not flatten the copied sheet-metal part (IsFlattened=false).");

            ReferenceResolver.FitActiveView(doc);
            return new OperationResult(
                true,
                $"Inserted copied part '{cpName}' from '{Path.GetFileName(fullSrc)}' (volume: {volMm3:F2} mm³).",
                cpName,
                new
                {
                    FileName = fullSrc,
                    FamilyOfPartsMember = actualMember,
                    ConfigName = actualConfig,
                    ScaleX = actualScaleX,
                    ScaleY = actualScaleY,
                    ScaleZ = actualScaleZ,
                    IsBroken = isBroken,
                    IsUpToDate = isUpToDate,
                    IsFlattened = isFlattened,
                    MergeIntoSingleBody = mergeSingle,
                    VolumeCubicMm = volMm3
                });
        }, ct);
    }

    public Task<IReadOnlyList<CopiedPartInfo>> ListCopiedPartsAsync(CancellationToken ct = default) =>
        _session.RunOnStaAsync<IReadOnlyList<CopiedPartInfo>>(() =>
        {
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "ListCopiedParts", PartAndSheetMetalDocTypes);

            var results = new List<CopiedPartInfo>();
            int modelCount = (int)doc.Models.Count;
            for (int m = 1; m <= modelCount; m++)
            {
                dynamic model = doc.Models.Item(m);
                dynamic cps = model.CopiedParts;
                int cpCount = (int)cps.Count;
                for (int i = 1; i <= cpCount; i++)
                {
                    results.Add(ReadCopiedPartInfo(m, i, (object)cps.Item(i), _logger));
                }
            }
            return results;
        }, ct);

    public Task<OperationResult> ManageCopiedPartAsync(ManageCopiedPartRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!Enum.IsDefined(request.Action))
            throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported CopiedPartAction '{request.Action}'.");
        if (string.IsNullOrWhiteSpace(request.CopiedPartNameOrIndex))
            throw new ArgumentException("CopiedPartNameOrIndex cannot be empty.", nameof(request));
        if (request.ModelIndex.HasValue && request.ModelIndex.Value < 1)
            throw new ArgumentOutOfRangeException(nameof(request), "ModelIndex must be >= 1 when specified.");

        if (request.Action == CopiedPartAction.SetScale)
        {
            if (!request.ScaleX.HasValue || !request.ScaleY.HasValue || !request.ScaleZ.HasValue)
                throw new ArgumentException("ScaleX, ScaleY, and ScaleZ are all required for SetScale.", nameof(request));
            if (!double.IsFinite(request.ScaleX.Value) || request.ScaleX.Value <= 0 ||
                !double.IsFinite(request.ScaleY.Value) || request.ScaleY.Value <= 0 ||
                !double.IsFinite(request.ScaleZ.Value) || request.ScaleZ.Value <= 0)
                throw new ArgumentOutOfRangeException(nameof(request), "ScaleX, ScaleY, and ScaleZ must be finite positive numbers.");
        }

        return _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "ManageCopiedPart", PartAndSheetMetalDocTypes);

            var (modelIdx, modelObj, cpIdx, cpObj) = FindCopiedPart((object)doc, request.CopiedPartNameOrIndex.Trim(), request.ModelIndex);
            dynamic model = modelObj;
            dynamic cp = cpObj;
            string cpName = ComInterop.TryGetName(cp, $"CopiedPart_{cpIdx}");

            switch (request.Action)
            {
                case CopiedPartAction.Update:
                {
                    if (ReadBoolRequired(() => (bool)cp.IsBroken, "CopiedPart.IsBroken"))
                        throw new InvalidOperationException($"Cannot update copied part '{cpName}' because its external link is broken (IsBroken=true).");
                    cp.Update();
                    bool isUpToDate = ReadBoolRequired(() => (bool)cp.IsUpToDate, "CopiedPart.IsUpToDate");
                    if (!isUpToDate)
                        throw new InvalidOperationException($"CopiedPart '{cpName}' is still out of date after Update (IsUpToDate=false).");
                    double volMm3 = ReadBodyVolumeMm3Required((object)model);
                    if (volMm3 <= 0)
                        throw new InvalidOperationException($"CopiedPart '{cpName}' produced zero/invalid volume ({volMm3} mm³) after Update.");
                    return new OperationResult(true, $"Updated copied part '{cpName}' (volume: {volMm3:F2} mm³).", cpName, new { ModelIndex = modelIdx, IsUpToDate = true, VolumeCubicMm = volMm3 });
                }

                case CopiedPartAction.SetScale:
                {
                    if (ReadBoolRequired(() => (bool)cp.IsBroken, "CopiedPart.IsBroken"))
                        throw new InvalidOperationException($"Cannot rescale copied part '{cpName}' because its external link is broken (IsBroken=true).");
                    double sx = request.ScaleX!.Value;
                    double sy = request.ScaleY!.Value;
                    double sz = request.ScaleZ!.Value;
                    cp.SetScale(sx, sy, sz);
                    cp.Update();

                    var (rx, ry, rz) = ReadCopiedPartScale((object)cp, _logger);
                    if (Math.Abs(rx - sx) > 1e-4 || Math.Abs(ry - sy) > 1e-4 || Math.Abs(rz - sz) > 1e-4)
                        throw new InvalidOperationException($"CopiedPart '{cpName}' scale read-back mismatch: expected ({sx:G6}, {sy:G6}, {sz:G6}), got ({rx:G6}, {ry:G6}, {rz:G6}).");

                    double volMm3 = ReadBodyVolumeMm3Required((object)model);
                    if (volMm3 <= 0)
                        throw new InvalidOperationException($"CopiedPart '{cpName}' produced zero/invalid volume ({volMm3} mm³) after SetScale.");
                    return new OperationResult(
                        true,
                        $"Scaled copied part '{cpName}' to ({rx:F3}, {ry:F3}, {rz:F3}) (volume: {volMm3:F2} mm³).",
                        cpName,
                        new { ModelIndex = modelIdx, ScaleX = rx, ScaleY = ry, ScaleZ = rz, VolumeCubicMm = volMm3 });
                }

                case CopiedPartAction.BreakLinks:
                {
                    cp.BreakLinks();
                    bool isBroken = ReadBoolRequired(() => (bool)cp.IsBroken, "CopiedPart.IsBroken");
                    if (!isBroken)
                        throw new InvalidOperationException($"Solid Edge did not break links on copied part '{cpName}' (IsBroken=false).");
                    return new OperationResult(true, $"Broke external links on copied part '{cpName}'.", cpName, new { ModelIndex = modelIdx, IsBroken = true });
                }

                case CopiedPartAction.Delete:
                {
                    int beforeCount = (int)model.CopiedParts.Count;
                    cp.Delete();
                    int afterCount = (int)model.CopiedParts.Count;
                    if (afterCount >= beforeCount)
                        throw new InvalidOperationException($"Solid Edge did not delete copied part '{cpName}' (count remained {afterCount}).");
                    return new OperationResult(true, $"Deleted copied part '{cpName}' from model #{modelIdx}.", cpName, new { ModelIndex = modelIdx, RemainingCopiedParts = afterCount });
                }

                default:
                    throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported CopiedPartAction '{request.Action}'.");
            }
        }, ct);
    }

    // === Tier 7 (#4): Whole-Body Pattern Part ===

    public Task<OperationResult> PatternPartAsync(PatternPartRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!Enum.IsDefined(request.Mode))
            throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported PatternPartMode '{request.Mode}'.");
        if (!double.IsFinite(request.PlaneOffsetMm))
            throw new ArgumentOutOfRangeException(nameof(request), "PlaneOffsetMm must be a finite number.");

        if (request.Mode == PatternPartMode.Rectangular)
        {
            if (request.CountX < 1 || request.CountY < 1 || (request.CountX == 1 && request.CountY == 1))
                throw new ArgumentOutOfRangeException(nameof(request), "Rectangular pattern requires CountX >= 1, CountY >= 1, and at least 2 total instances.");
            if (!double.IsFinite(request.SpacingXMm) || !double.IsFinite(request.SpacingYMm))
                throw new ArgumentOutOfRangeException(nameof(request), "Rectangular pattern spacings must be finite numbers.");
            if (request.CountX > 1 && Math.Abs(request.SpacingXMm) < 1e-4)
                throw new ArgumentOutOfRangeException(nameof(request), "SpacingXMm must be non-zero when CountX > 1.");
            if (request.CountY > 1 && Math.Abs(request.SpacingYMm) < 1e-4)
                throw new ArgumentOutOfRangeException(nameof(request), "SpacingYMm must be non-zero when CountY > 1.");
        }
        else
        {
            if (request.CircularCount < 2)
                throw new ArgumentOutOfRangeException(nameof(request), "Circular pattern requires CircularCount >= 2.");
            if (request.AxisCenterMm is { } c && (!double.IsFinite(c.X) || !double.IsFinite(c.Y)))
                throw new ArgumentOutOfRangeException(nameof(request), "Circular pattern AxisCenterMm coordinates must be finite numbers.");
            if (!double.IsFinite(request.RadiusMm) || request.RadiusMm <= 0)
                throw new ArgumentOutOfRangeException(nameof(request), "Circular pattern RadiusMm must be a finite positive number.");
            if (!double.IsFinite(request.TotalAngleDeg) || Math.Abs(request.TotalAngleDeg) < 1e-4 || Math.Abs(request.TotalAngleDeg) > 360.0 + 1e-6)
                throw new ArgumentOutOfRangeException(nameof(request), "Circular pattern TotalAngleDeg must be non-zero within [-360, 360].");
        }

        return _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "PatternPart", PartAndSheetMetalDocTypes);
            EnsureNoPendingNewBody(doc, nameof(PatternPartAsync));
            ReferenceResolver.EnsureOrderedMode(doc);

            dynamic model = !string.IsNullOrWhiteSpace(request.BodyNameOrIndex)
                ? ReferenceResolver.ResolveModelByNameOrIndex((object)doc, request.BodyNameOrIndex.Trim(), requireBody: true).Model
                : ReferenceResolver.GetPrimaryModel(doc, requireBody: true);
            model.ActivateBody();
            ClearPendingNewBody(doc);

            double beforeVolMm3 = ReadBodyVolumeMm3Required((object)model);
            dynamic refPlane = ReferenceResolver.ResolveRefPlane(doc, request.Plane, request.PlaneOffsetMm);

            var builder = SketchProfileBuilder.Begin((object)doc, (object)refPlane, _logger);
            if (request.Mode == PatternPartMode.Rectangular)
                builder.AddRectangularPattern(request.CountX, request.CountY, request.SpacingXMm, request.SpacingYMm);
            else
                builder.AddCircularPattern(request.AxisCenterMm ?? new Point2D(0, 0), request.RadiusMm, request.CircularCount, request.TotalAngleDeg);

            var built = builder.CompleteOpen("PatternPart");
            dynamic? pp = model.PatternParts.Add(built.Profile);
            built.Hide();
            if (pp is null)
                throw new InvalidOperationException($"Solid Edge failed to create {request.Mode} PatternPart feature.");

            ReferenceResolver.ValidateFeatureStatus(pp, $"PatternPart({request.Mode})");
            int occs = Convert.ToInt32(pp.NumberOfOccurrences);
            if (occs < 2)
                throw new InvalidOperationException($"PatternPart({request.Mode}) reported only {occs} occurrence(s).");

            double afterVolMm3 = ReadBodyVolumeMm3Required((object)model);
            if (afterVolMm3 <= beforeVolMm3)
                throw new InvalidOperationException($"PatternPart({request.Mode}) did not increase solid volume (before={beforeVolMm3:F2} mm³, after={afterVolMm3:F2} mm³).");

            string featName = ComInterop.TryGetName(pp, "PatternBody");
            ReferenceResolver.FitActiveView(doc);
            return new OperationResult(
                true,
                $"Created {request.Mode} whole-body pattern '{featName}' ({occs} occurrences, volume: {beforeVolMm3:F2} -> {afterVolMm3:F2} mm³).",
                featName,
                new { Mode = request.Mode.ToString(), Occurrences = occs, VolumeBeforeCubicMm = beforeVolMm3, VolumeAfterCubicMm = afterVolMm3 });
        }, ct);
    }

    // === Helpers ===

    private static void RequireNonEmpty(string? value, string paramName, Enum action)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new ArgumentException($"Parameter '{paramName}' is required for action '{action}'.", paramName);
    }

    private static void EnsureParentDirectory(string fullPath)
    {
        string? dir = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrWhiteSpace(dir))
            Directory.CreateDirectory(dir);
    }

    private static string GetDocumentFullName(dynamic doc, ILogger logger)
    {
        try { return ComInterop.SanitizeBstr((object?)doc.FullName); }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Could not read Document.FullName.");
            return "";
        }
    }

    private static void RequireSavedMasterDocument(dynamic doc, string operation, ILogger logger)
    {
        string masterPath = GetDocumentFullName(doc, logger);
        if (string.IsNullOrWhiteSpace(masterPath) || !File.Exists(masterPath))
            throw new InvalidOperationException($"Save the active document to disk before calling {operation}.");
    }

    private static long PopulateWithFreshFileCheck(string targetPath, Action populateAction, string operation, ILogger logger)
    {
        string? backupPath = null;
        if (File.Exists(targetPath))
        {
            backupPath = $"{targetPath}.bak_{Guid.NewGuid():N}";
            File.Move(targetPath, backupPath);
        }

        try
        {
            populateAction();
            long bytes = ReferenceResolver.EnsureNonEmptyFile(targetPath, operation);
            if (backupPath is not null && File.Exists(backupPath))
            {
                try { File.Delete(backupPath); }
                catch (Exception ex) { logger.LogDebug(ex, "Could not delete temp backup '{BackupPath}'.", backupPath); }
            }
            return bytes;
        }
        catch
        {
            if (backupPath is not null && File.Exists(backupPath) && !File.Exists(targetPath))
            {
                try { File.Move(backupPath, targetPath); }
                catch (Exception restoreEx) { logger.LogDebug(restoreEx, "Could not restore backup '{BackupPath}' to '{TargetPath}'.", backupPath, targetPath); }
            }
            throw;
        }
    }

    private static dynamic ResolvePersistentRefPlane(dynamic doc, PlaneReference planeRef, double offsetMm)
    {
        if (Math.Abs(offsetMm) < 1e-6)
            return ReferenceResolver.ResolveRefPlane(doc, planeRef, 0);

        dynamic basePlane = ReferenceResolver.ResolveRefPlane(doc, planeRef, 0);
        int side = offsetMm >= 0 ? SeConstants.IgNormalSide : SeConstants.IgReverseNormalSide;
        return ComInterop.Invoke(
            (object)doc.RefPlanes,
            "AddParallelByDistance",
            (object)basePlane,
            SeConstants.MmToM(Math.Abs(offsetMm)),
            side,
            Type.Missing,
            Type.Missing,
            false)!;
    }

    private static object? GetIndexedProperty(object target, string propertyName, object index) =>
        target.GetType().InvokeMember(propertyName, BindingFlags.GetProperty, null, target, [index]);

    private static void SetIndexedProperty(object target, string propertyName, object index, object value) =>
        target.GetType().InvokeMember(propertyName, BindingFlags.SetProperty, null, target, [index, value]);

    private static (object Variable, string Name, string DisplayName, int? UnitsType) ResolveDocumentVariable(
        object docObj,
        string targetName,
        ILogger logger)
    {
        dynamic doc = docObj;
        dynamic allVars = doc.Variables.Query("*", SeConstants.SeVariableNameByBoth, SeConstants.SeVariableVarTypeBoth, false);
        int count = (int)allVars.Count;
        var available = new List<string>(Math.Min(count, 25));

        for (int i = 1; i <= count; i++)
        {
            dynamic v = allVars.Item(i);
            var (n, dn, unitsType) = ReadVariableIdentity((object)v, logger);
            if (available.Count < 25 && !string.IsNullOrWhiteSpace(dn))
                available.Add(dn);

            if (string.Equals(n, targetName, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(dn, targetName, StringComparison.OrdinalIgnoreCase))
            {
                return ((object)v, n, dn, unitsType);
            }
        }

        throw new KeyNotFoundException($"Variable '{targetName}' not found. Sample available variables: [{string.Join(", ", available)}].");
    }

    private static (string Name, string DisplayName, int? UnitsType) ReadVariableIdentity(object varObj, ILogger logger)
    {
        dynamic v = varObj;
        string name = "";
        string displayName = "";
        int? unitsType = null;

        // System Dimension objects expose a parameterized Name(Recurse) property; catch safely and fall back to DisplayName.
        try { name = ComInterop.SanitizeBstr((object?)v.Name); }
        catch (Exception ex) { logger.LogDebug(ex, "Could not read Variable.Name (expected on Dimension objects)."); }

        try { displayName = ComInterop.SanitizeBstr((object?)v.DisplayName); }
        catch (Exception ex) { logger.LogDebug(ex, "Could not read Variable.DisplayName."); }

        if (string.IsNullOrWhiteSpace(name))
            name = displayName;
        if (string.IsNullOrWhiteSpace(displayName))
            displayName = name;

        try { unitsType = Convert.ToInt32(v.UnitsType); }
        catch (Exception ex) { logger.LogDebug(ex, "Could not read Variable.UnitsType for '{Name}'.", displayName); }

        return (name, displayName, unitsType);
    }

    private static double SiToDisplayValue(double siValue, int? unitsType) => unitsType switch
    {
        SeConstants.IgUnitDistance => Math.Round(SeConstants.MToMm(siValue), 4),
        SeConstants.IgUnitAngle => Math.Round(SeConstants.RadToDeg(siValue), 4),
        SeConstants.IgUnitMass => Math.Round(siValue, 6),
        SeConstants.IgUnitArea => Math.Round(siValue * 1e6, 4),
        SeConstants.IgUnitVolume => Math.Round(siValue * 1e9, 4),
        _ => Math.Round(siValue, 6)
    };

    private static double DisplayToSiValue(double displayValue, int unitsType) => unitsType switch
    {
        SeConstants.IgUnitDistance => SeConstants.MmToM(displayValue),
        SeConstants.IgUnitAngle => SeConstants.DegToRad(displayValue),
        SeConstants.IgUnitArea => displayValue / 1e6,
        SeConstants.IgUnitVolume => displayValue / 1e9,
        _ => displayValue
    };

    private static string DescribeUnitType(int? unitsType) => unitsType switch
    {
        SeConstants.IgUnitDistance => "mm",
        SeConstants.IgUnitAngle => "deg",
        SeConstants.IgUnitMass => "kg",
        SeConstants.IgUnitArea => "mm²",
        SeConstants.IgUnitVolume => "mm³",
        SeConstants.IgUnitScalar => "scalar",
        null => "unknown",
        _ => "raw"
    };

    private static string DescribeFamilyMemberStatus(int status) => status switch
    {
        SeConstants.SeFamilyStatusUnknown => "Unknown",
        SeConstants.SeFamilyStatusNotCreated => "NotCreated",
        SeConstants.SeFamilyStatusUpToDate => "UpToDate",
        SeConstants.SeFamilyStatusOutOfDate => "OutOfDate",
        SeConstants.SeFamilyStatusLinkBroken => "LinkBroken",
        SeConstants.SeFamilyStatusFileReleased => "FileReleased",
        _ => $"Status({status})"
    };

    private static string DescribeDividedPartStatus(int status) => status switch
    {
        SeConstants.SeDividedPartStatusNotCreated => "NotCreated",
        SeConstants.SeDividedStatusUpToDate => "UpToDate",
        SeConstants.SeDividedStatusOutOfDate => "OutOfDate",
        SeConstants.SeDividedStatusLinkBroken => "LinkBroken",
        -1 => "Unknown",
        _ => $"Status({status})"
    };

    private static dynamic FindFamilyMember(object fmObj, string memberName)
    {
        dynamic fm = fmObj;
        int count = (int)fm.Count;
        var names = new List<string>(count);
        for (int i = 1; i <= count; i++)
        {
            dynamic m = fm.Item(i);
            string n = ComInterop.SanitizeBstr((object?)m.Name);
            names.Add(n);
            if (string.Equals(n, memberName, StringComparison.OrdinalIgnoreCase))
                return m;
        }
        throw new KeyNotFoundException($"Family member '{memberName}' not found. Available members: [{string.Join(", ", names)}].");
    }

    private static int FindFamilyVariableIndex(object fmObj, string targetName, ILogger logger)
    {
        dynamic fm = fmObj;
        int count = (int)fm.FamilyVariableCount;
        for (int i = 1; i <= count; i++)
        {
            object? varObj = GetIndexedProperty((object)fm, "FamilyVariable", i);
            if (varObj is null) continue;
            var (n, dn, _) = ReadVariableIdentity(varObj, logger);
            if (string.Equals(n, targetName, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(dn, targetName, StringComparison.OrdinalIgnoreCase))
                return i;
        }
        return -1;
    }

    private static int FindMemberVariableIndex(object memberObj, string targetName, ILogger logger)
    {
        dynamic member = memberObj;
        int count = (int)member.VariableCount;
        for (int i = 1; i <= count; i++)
        {
            object? varObj = GetIndexedProperty(memberObj, "Variable", i);
            if (varObj is null) continue;
            var (n, dn, _) = ReadVariableIdentity(varObj, logger);
            if (string.Equals(n, targetName, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(dn, targetName, StringComparison.OrdinalIgnoreCase))
                return i;
        }
        return -1;
    }

    private static bool MemberHasSuppressedFeature(object memberObj, string targetFeatureName, ILogger logger)
    {
        dynamic member = memberObj;
        int count = (int)member.SuppressedFeatureCount;
        for (int i = 1; i <= count; i++)
        {
            try
            {
                object? feat = GetIndexedProperty(memberObj, "SuppressedFeature", i);
                if (feat is not null)
                {
                    string n = ComInterop.TryGetName(feat, "");
                    if (string.Equals(n, targetFeatureName, StringComparison.OrdinalIgnoreCase))
                        return true;
                }
            }
            catch (Exception ex)
            {
                logger.LogDebug(ex, "Could not inspect SuppressedFeature[{Index}].", i);
            }
        }
        return false;
    }

    private static PartFamilyResult ReadPartFamilyState(object docObj, ILogger logger)
    {
        dynamic doc = docObj;
        bool isMaster = ReadBoolSafe(() => (bool)doc.IsFamilyOfPartsMaster, logger, "IsFamilyOfPartsMaster");
        bool isMember = ReadBoolSafe(() => (bool)doc.IsFamilyOfPartsMember, logger, "IsFamilyOfPartsMember");
        bool isSource = ReadBoolSafe(() => (bool)doc.IsFamilyOfPartsSource, logger, "IsFamilyOfPartsSource");

        dynamic fm = doc.FamilyMembers;
        int varCount = (int)fm.FamilyVariableCount;
        var famVars = new List<string>(varCount);
        for (int i = 1; i <= varCount; i++)
        {
            object? varObj = GetIndexedProperty((object)fm, "FamilyVariable", i);
            if (varObj is null) continue;
            var (_, dn, _) = ReadVariableIdentity(varObj, logger);
            if (!string.IsNullOrWhiteSpace(dn))
                famVars.Add(dn);
        }

        int mCount = (int)fm.Count;
        var members = new List<PartFamilyMemberInfo>(mCount);
        for (int i = 1; i <= mCount; i++)
        {
            dynamic m = fm.Item(i);
            string name = ComInterop.SanitizeBstr((object?)m.Name);
            string docName = ReadStringSafe(() => (object?)m.DocumentName, logger, "FamilyMember.DocumentName");
            string desc = ReadStringSafe(() => (object?)m.Description, logger, "FamilyMember.Description");
            int status = 0;
            try { status = Convert.ToInt32(m.Status); }
            catch (Exception ex) { logger.LogDebug(ex, "Could not read FamilyMember[{Index}].Status.", i); }

            string mat = "";
            try
            {
                object?[] matArgs = [""];
                ComInterop.InvokeByRef((object)m, "GetMaterial", [0], logger, matArgs);
                mat = ComInterop.SanitizeBstr(matArgs[0]);
            }
            catch (Exception ex) { logger.LogDebug(ex, "Could not read FamilyMember[{Index}].GetMaterial.", i); }

            int supCount = 0;
            try { supCount = (int)m.SuppressedFeatureCount; }
            catch (Exception ex) { logger.LogDebug(ex, "Could not read FamilyMember[{Index}].SuppressedFeatureCount.", i); }
            var supFeats = new List<string>(supCount);
            for (int s = 1; s <= supCount; s++)
            {
                try
                {
                    object? sf = GetIndexedProperty((object)m, "SuppressedFeature", s);
                    if (sf is not null)
                    {
                        string sn = ComInterop.TryGetName(sf, $"Feature_{s}");
                        supFeats.Add(sn);
                    }
                }
                catch (Exception ex) { logger.LogDebug(ex, "Could not read FamilyMember[{Index}].SuppressedFeature[{S}].", i, s); }
            }

            int mvCount = 0;
            try { mvCount = (int)m.VariableCount; }
            catch (Exception ex) { logger.LogDebug(ex, "Could not read FamilyMember[{Index}].VariableCount.", i); }
            var overrides = new List<PartFamilyVariableOverride>(mvCount);
            for (int v = 1; v <= mvCount; v++)
            {
                try
                {
                    object? varObj = GetIndexedProperty((object)m, "Variable", v);
                    if (varObj is null) continue;
                    var (vn, vdn, unitsType) = ReadVariableIdentity(varObj, logger);
                    double siVal = Convert.ToDouble(GetIndexedProperty((object)m, "Value", v));
                    overrides.Add(new PartFamilyVariableOverride(vn, vdn, SiToDisplayValue(siVal, unitsType), DescribeUnitType(unitsType)));
                }
                catch (Exception ex) { logger.LogDebug(ex, "Could not read FamilyMember[{Index}].Variable[{V}].", i, v); }
            }

            members.Add(new PartFamilyMemberInfo(i, name, docName, desc, DescribeFamilyMemberStatus(status), mat, supFeats, overrides));
        }

        return new PartFamilyResult(isMaster, isMember, isSource, famVars, members, "");
    }

    private static List<string> ReadPartConfigurationNames(dynamic configs)
    {
        int count = (int)configs.Count;
        var names = new List<string>(count);
        for (int i = 1; i <= count; i++)
            names.Add(ComInterop.TryGetName(configs.Item(i), $"Config_{i}"));
        return names;
    }

    private static dynamic FindPartConfiguration(dynamic configs, string name)
    {
        int count = (int)configs.Count;
        var names = new List<string>(count);
        for (int i = 1; i <= count; i++)
        {
            dynamic c = configs.Item(i);
            string n = ComInterop.TryGetName(c, $"Config_{i}");
            names.Add(n);
            if (string.Equals(n, name, StringComparison.OrdinalIgnoreCase))
                return c;
        }
        throw new KeyNotFoundException($"Part configuration '{name}' not found. Available configurations: [{string.Join(", ", names)}].");
    }

    private static AdjustablePartInfo ReadAdjustablePartState(object docObj, ILogger logger)
    {
        dynamic doc = docObj;
        bool isAdj = ReadBoolSafe(() => (bool)doc.IsAdjustablePart, logger, "IsAdjustablePart");
        dynamic adj = doc.AdjustableDefinition;
        bool adjustToFit = ReadBoolSafe(() => (bool)adj.AdjustToFit, logger, "AdjustableDefinition.AdjustToFit");

        var vars = new List<AdjustableVariableInfo>();
        if (isAdj)
        {
#pragma warning disable CA1416
            // Verified SE 2026 COM invariant: GetAdjustables requires typed empty arrays (null causes DISP_E_TYPEMISMATCH).
            object?[] callArgs = [0, Array.Empty<DispatchWrapper>(), Array.Empty<string>()];
#pragma warning restore CA1416
            ComInterop.InvokeByRef((object)adj, "GetAdjustables", [0, 1, 2], logger, callArgs);
            int nOut = Convert.ToInt32(callArgs[0]);
            var varArr = callArgs[1] as Array;
            var noteArr = callArgs[2] as Array;

            for (int i = 0; i < nOut; i++)
            {
                object? vObj = varArr is not null && i < varArr.Length ? varArr.GetValue(i) : null;
                string note = noteArr is not null && i < noteArr.Length ? ComInterop.SanitizeBstr(noteArr.GetValue(i)) : "";
                if (vObj is null) continue;
                var (vn, vdn, unitsType) = ReadVariableIdentity(vObj, logger);
                double siVal = 0;
                try { siVal = Convert.ToDouble(((dynamic)vObj).Value); }
                catch (Exception ex) { logger.LogDebug(ex, "Could not read adjustable variable '{Name}'.Value.", vdn); }
                vars.Add(new AdjustableVariableInfo(vn, vdn, SiToDisplayValue(siVal, unitsType), DescribeUnitType(unitsType), note));
            }
        }

        return new AdjustablePartInfo(isAdj, adjustToFit, vars, "");
    }

    private static int ReadDividedPartStatus(object dpObj, ILogger logger)
    {
        dynamic dp = dpObj;
        try { return Convert.ToInt32(dp.Status); }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Could not read DividedPart.Status.");
            return -1;
        }
    }

    private static List<DividedPartInfo> ReadDividedPartsList(object dpsObj, ILogger logger)
    {
        dynamic dps = dpsObj;
        int count = (int)dps.Count;
        var items = new List<DividedPartInfo>(count);
        for (int i = 1; i <= count; i++)
        {
            dynamic dp = dps.Item(i);
            int order = 0;
            try { order = Convert.ToInt32(dp.Order); }
            catch (Exception ex) { logger.LogDebug(ex, "Could not read DividedPart[{Index}].Order.", i); }
            int dir = 0;
            try { dir = Convert.ToInt32(dp.CutDirection); }
            catch (Exception ex) { logger.LogDebug(ex, "Could not read DividedPart[{Index}].CutDirection.", i); }
            int status = ReadDividedPartStatus((object)dp, logger);
            string docName = ReadStringSafe(() => (object?)dp.DocumentName, logger, "DividedPart.DocumentName");
            bool isRemainder = string.IsNullOrWhiteSpace(docName);
            string dirLabel = dir == SeConstants.SeDividedPartCutReverseNormal ? "ReverseNormal" : "Normal";
            items.Add(new DividedPartInfo(i, order, dirLabel, DescribeDividedPartStatus(status), docName, isRemainder));
        }
        return items;
    }

    private static (double ScaleX, double ScaleY, double ScaleZ) ReadCopiedPartScale(object cpObj, ILogger logger)
    {
        object?[] args = [0.0, 0.0, 0.0];
        ComInterop.InvokeByRef(cpObj, "GetScale", [0, 1, 2], logger, args);
        return (Convert.ToDouble(args[0]), Convert.ToDouble(args[1]), Convert.ToDouble(args[2]));
    }

    private static CopiedPartInfo ReadCopiedPartInfo(int modelIdx, int cpIdx, object cpObj, ILogger logger)
    {
        dynamic cp = cpObj;
        string name = ComInterop.TryGetName(cp, $"CopiedPart_{cpIdx}");
        string fileName = ReadStringSafe(() => (object?)cp.FileName, logger, "CopiedPart.FileName");
        string member = ReadStringSafe(() => (object?)cp.FamilyOfPartsMember, logger, "CopiedPart.FamilyOfPartsMember");
        string cfgName = ReadStringSafe(() => (object?)cp.ConfigName, logger, "CopiedPart.ConfigName");
        bool isBroken = ReadBoolRequired(() => (bool)cp.IsBroken, "CopiedPart.IsBroken");
        double? sx = null, sy = null, sz = null;
        if (!isBroken)
        {
            var scale = ReadCopiedPartScale(cpObj, logger);
            sx = scale.ScaleX;
            sy = scale.ScaleY;
            sz = scale.ScaleZ;
        }
        bool isUpToDate = ReadBoolSafe(() => (bool)cp.IsUpToDate, logger, "CopiedPart.IsUpToDate");
        bool isFlattened = ReadBoolSafe(() => (bool)cp.IsFlattened, logger, "CopiedPart.IsFlattened");
        bool linkMaterial = ReadBoolSafe(() => (bool)cp.LinkMaterial, logger, "CopiedPart.LinkMaterial");
        bool mergeSingle = ReadBoolSafe(() => (bool)cp.MergeIntoSingleBody, logger, "CopiedPart.MergeIntoSingleBody");

        return new CopiedPartInfo(modelIdx, cpIdx, name, fileName, member, cfgName, sx, sy, sz, isBroken, isUpToDate, isFlattened, linkMaterial, mergeSingle);
    }

    private static (int ModelIndex, object Model, int CopiedPartIndex, object CopiedPart) FindCopiedPart(
        object docObj,
        string nameOrIndex,
        int? modelIndexFilter)
    {
        dynamic doc = docObj;
        int modelCount = (int)doc.Models.Count;
        if (modelCount == 0)
            throw new InvalidOperationException("No solid models exist in the active document.");

        int startModel = modelIndexFilter ?? 1;
        int endModel = modelIndexFilter ?? modelCount;
        if (startModel < 1 || endModel > modelCount)
            throw new ArgumentOutOfRangeException(nameof(modelIndexFilter), $"ModelIndex {modelIndexFilter} is out of range (1..{modelCount}).");

        if (int.TryParse(nameOrIndex, out int targetIdx))
        {
            if (targetIdx < 1)
                throw new ArgumentOutOfRangeException(nameof(nameOrIndex), "CopiedPart index must be >= 1.");
            var matches = new List<(int ModelIndex, object Model, int CopiedPartIndex, object CopiedPart)>();
            for (int m = startModel; m <= endModel; m++)
            {
                dynamic model = doc.Models.Item(m);
                dynamic cps = model.CopiedParts;
                if (targetIdx <= (int)cps.Count)
                    matches.Add((m, (object)model, targetIdx, (object)cps.Item(targetIdx)));
            }
            if (matches.Count == 1)
                return matches[0];
            if (matches.Count > 1)
            {
                string modelList = string.Join(", ", matches.Select(x => x.ModelIndex));
                throw new InvalidOperationException($"CopiedPart index {targetIdx} is ambiguous across multiple design bodies (models: {modelList}). Specify modelIndex explicitly.");
            }
            throw new ArgumentOutOfRangeException(nameof(nameOrIndex), $"CopiedPart index {targetIdx} was not found in model range {startModel}..{endModel}.");
        }

        var available = new List<string>();
        for (int m = startModel; m <= endModel; m++)
        {
            dynamic model = doc.Models.Item(m);
            dynamic cps = model.CopiedParts;
            int cpCount = (int)cps.Count;
            for (int i = 1; i <= cpCount; i++)
            {
                dynamic cp = cps.Item(i);
                string n = ComInterop.TryGetName(cp, $"CopiedPart_{i}");
                available.Add($"M{m}:{i}:{n}");
                if (string.Equals(n, nameOrIndex, StringComparison.OrdinalIgnoreCase))
                    return (m, (object)model, i, (object)cp);
            }
        }

        throw new KeyNotFoundException($"CopiedPart '{nameOrIndex}' not found. Available: [{string.Join(", ", available)}].");
    }

    private static double ReadBodyVolumeMm3Required(object modelObj)
    {
        dynamic model = modelObj;
        if (model.Body is null)
            throw new InvalidOperationException("Target model has no valid solid body.");
        double volMm3 = Math.Round(Convert.ToDouble(model.Body.Volume) * 1e9, 4);
        if (!double.IsFinite(volMm3))
            throw new InvalidOperationException($"Target model returned non-finite Body.Volume ({volMm3}).");
        return volMm3;
    }

    private static bool ReadBoolRequired(Func<bool> getter, string label)
    {
        try { return getter(); }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"Could not read required COM property '{label}'.", ex);
        }
    }

    private static bool ReadBoolSafe(Func<bool> getter, ILogger logger, string label)
    {
        try { return getter(); }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Could not read {Label}.", label);
            return false;
        }
    }

    private static string ReadStringSafe(Func<object?> getter, ILogger logger, string label)
    {
        try { return ComInterop.SanitizeBstr(getter()); }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Could not read {Label}.", label);
            return "";
        }
    }
}
