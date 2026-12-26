using System.Reflection;
using System.Runtime.InteropServices;
using CadMcp.Core.Models;
using CadMcp.SolidEdge.Interop;
using CadMcp.SolidEdge.Resolution;
using Microsoft.Extensions.Logging;

namespace CadMcp.SolidEdge;

public sealed partial class SolidEdgeBackend
{
    // === Tier 8 (#9): Assembly Architecture & Component Management ===

    public Task<AdjustableOccurrenceResult> ManageAdjustableOccurrenceAsync(
        ManageAdjustableOccurrenceRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!Enum.IsDefined(request.Action))
            throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported AdjustableOccurrenceAction '{request.Action}'.");
        if (string.IsNullOrWhiteSpace(request.OccurrenceName))
            throw new ArgumentException("OccurrenceName is required.", nameof(request));

        if (request.Action == AdjustableOccurrenceAction.SetVariables)
        {
            if (request.Mappings is null || request.Mappings.Count == 0)
                throw new ArgumentException("Mappings must contain at least one variable entry when Action is SetVariables.", nameof(request));
        }

        if (request.Mappings is not null && request.Mappings.Count > 0)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < request.Mappings.Count; i++)
            {
                AdjustableOccurrenceMappingEntry entry = request.Mappings[i]
                    ?? throw new ArgumentException($"Mappings[{i}] cannot be null.", nameof(request));
                if (string.IsNullOrWhiteSpace(entry.PartVariableName))
                    throw new ArgumentException($"Mappings[{i}].PartVariableName cannot be empty.", nameof(request));
                if (!seen.Add(entry.PartVariableName.Trim()))
                    throw new ArgumentException($"Duplicate PartVariableName '{entry.PartVariableName.Trim()}' in Mappings.", nameof(request));

                bool hasAsmVar = !string.IsNullOrWhiteSpace(entry.AssemblyVariableName);
                bool hasValue = entry.Value.HasValue;
                if (entry.AssemblyVariableName is not null && !hasAsmVar)
                    throw new ArgumentException($"Mappings[{i}].AssemblyVariableName cannot be whitespace when provided.", nameof(request));
                if (hasValue && !double.IsFinite(entry.Value!.Value))
                    throw new ArgumentOutOfRangeException(nameof(request), $"Mappings[{i}].Value must be finite.");
                if (hasAsmVar == hasValue)
                    throw new ArgumentException(
                        $"Mappings[{i}] ('{entry.PartVariableName.Trim()}') must specify exactly one of AssemblyVariableName or Value.",
                        nameof(request));
            }
        }

        return _session.RunOnStaAsync<AdjustableOccurrenceResult>(() =>
        {
            dynamic app = _session.GetApplicationOnSta();
            dynamic assy = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(assy, "ManageAdjustableOccurrence", AssemblyOnlyDocTypes);
            dynamic occ = ReferenceResolver.FindOccurrence(assy, request.OccurrenceName.Trim());
            string occName = ComInterop.TryGetName(occ, request.OccurrenceName.Trim());

            bool isSubassembly = ReadBoolRequired(() => (bool)occ.Subassembly, "Occurrence.Subassembly");
            if (isSubassembly)
                throw new InvalidOperationException(
                    $"Occurrence '{occName}' is a subassembly. Use cad_set_subassembly_adjustable for subassembly occurrences.");

            object? occDocObj = null;
            try { occDocObj = (object?)occ.OccurrenceDocument; }
            catch (Exception ex) { throw new InvalidOperationException($"Could not read OccurrenceDocument for '{occName}'.", ex); }
            if (occDocObj is null)
                throw new InvalidOperationException($"Occurrence '{occName}' has no loaded OccurrenceDocument.");

            dynamic occDoc = occDocObj;

            switch (request.Action)
            {
                case AdjustableOccurrenceAction.Get:
                    return ReadAdjustableOccurrenceState((object)occ, occDocObj, occName, _logger,
                        $"Read adjustable occurrence state for '{occName}'.", throwOnError: true);

                case AdjustableOccurrenceAction.Remove:
                {
                    bool wasAdj = ReadBoolRequired(() => (bool)occ.IsAdjustablePart, "Occurrence.IsAdjustablePart");
                    if (!wasAdj)
                        throw new InvalidOperationException($"Occurrence '{occName}' is not currently an adjustable part.");

                    dynamic adjPart = occ.GetAdjustablePart();
                    if (adjPart is null)
                        throw new InvalidOperationException($"Occurrence.GetAdjustablePart() returned null for '{occName}'.");
                    adjPart.Delete();
                    assy.UpdateAll();
                    TryDoIdle(app, _logger, "ManageAdjustableOccurrence.Remove");

                    bool stillAdj = ReadBoolRequired(() => (bool)occ.IsAdjustablePart, "Occurrence.IsAdjustablePart");
                    if (stillAdj)
                        throw new InvalidOperationException($"AdjustablePart.Delete() did not clear IsAdjustablePart on '{occName}'.");

                    return ReadAdjustableOccurrenceState((object)occ, occDocObj, occName, _logger,
                        $"Removed adjustable part override from '{occName}' (reverted to rigid part definition).", throwOnError: false);
                }

                case AdjustableOccurrenceAction.MakeAdjustable:
                case AdjustableOccurrenceAction.SetVariables:
                {
                    bool partIsAdjustable = ReadBoolRequired(() => (bool)occDoc.IsAdjustablePart, "OccurrenceDocument.IsAdjustablePart");
                    if (!partIsAdjustable)
                        throw new InvalidOperationException(
                            $"Part document for '{occName}' is not defined as an adjustable part. Open the part and call cad_set_adjustable_part first.");

                    dynamic adjPart;
                    if (ReadBoolRequired(() => (bool)occ.IsAdjustablePart, "Occurrence.IsAdjustablePart"))
                    {
                        adjPart = occ.GetAdjustablePart();
                    }
                    else
                    {
                        adjPart = occ.MakeAdjustablePart();
                    }

                    if (adjPart is null)
                        throw new InvalidOperationException($"Failed to obtain AdjustablePart interface for occurrence '{occName}'.");

                    if (request.AdjustToFit.HasValue)
                    {
                        adjPart.AdjustToFit = request.AdjustToFit.Value;
                        bool readBackFit = ReadBoolRequired(() => (bool)adjPart.AdjustToFit, "AdjustablePart.AdjustToFit");
                        if (readBackFit != request.AdjustToFit.Value)
                            throw new InvalidOperationException($"AdjustablePart.AdjustToFit did not update to {request.AdjustToFit.Value} (read back {readBackFit}).");
                    }

                    if (request.Mappings is { Count: > 0 })
                    {
                        ApplyAdjustableOccurrenceMappings((object)assy, (object)adjPart, occDocObj, occName, request.Mappings, _logger);
                        assy.UpdateAll();
                        TryDoIdle(app, _logger, "ManageAdjustableOccurrence.SetVariables");
                    }

                    bool isAdjAfter = ReadBoolRequired(() => (bool)occ.IsAdjustablePart, "Occurrence.IsAdjustablePart");
                    if (!isAdjAfter)
                        throw new InvalidOperationException($"Occurrence '{occName}' did not report IsAdjustablePart=true after {request.Action}.");

                    var state = ReadAdjustableOccurrenceState((object)occ, occDocObj, occName, _logger, "", throwOnError: true);
                    if (request.Mappings is { Count: > 0 })
                    {
                        foreach (var reqEntry in request.Mappings)
                        {
                            string reqVar = reqEntry.PartVariableName.Trim();
                            var matched = state.Mappings.FirstOrDefault(m =>
                                string.Equals(m.PartVariableName, reqVar, StringComparison.OrdinalIgnoreCase) ||
                                string.Equals(m.PartDisplayName, reqVar, StringComparison.OrdinalIgnoreCase));
                            if (matched is null)
                                throw new InvalidOperationException($"Adjustable mapping read-back did not contain part variable '{reqVar}' on '{occName}'.");

                            if (!string.IsNullOrWhiteSpace(reqEntry.AssemblyVariableName))
                            {
                                string expectedAsmVar = reqEntry.AssemblyVariableName.Trim();
                                if (!string.Equals(matched.AssemblyVariableName, expectedAsmVar, StringComparison.OrdinalIgnoreCase))
                                    throw new InvalidOperationException(
                                        $"Adjustable mapping read-back for '{reqVar}' expected assembly variable '{expectedAsmVar}', got '{matched.AssemblyVariableName ?? "(none)"}'.");
                            }
                            else if (reqEntry.Value.HasValue)
                            {
                                if (!matched.Value.HasValue || Math.Abs(matched.Value.Value - reqEntry.Value.Value) > 0.05)
                                    throw new InvalidOperationException(
                                        $"Adjustable mapping read-back for '{reqVar}' expected value {reqEntry.Value.Value}, got '{matched.Value?.ToString() ?? "(none)"}'.");
                            }
                        }
                    }

                    return state with
                    {
                        Message = $"Updated adjustable occurrence '{occName}' (Action={request.Action}, HasBodyOverride={state.HasBodyOverride}, Mappings={state.Mappings.Count})."
                    };
                }

                default:
                    throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported AdjustableOccurrenceAction '{request.Action}'.");
            }
        }, ct);
    }

    public Task<FastenerSystemListResult> ManageFastenerSystemsAsync(
        ManageFastenerSystemsRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!Enum.IsDefined(request.Action))
            throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported FastenerSystemAction '{request.Action}'.");
        if (request.Action != FastenerSystemAction.List && string.IsNullOrWhiteSpace(request.NameOrIndex))
            throw new ArgumentException($"NameOrIndex is required when Action is {request.Action}.", nameof(request));

        return _session.RunOnStaAsync<FastenerSystemListResult>(() =>
        {
            dynamic assy = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(assy, "ManageFastenerSystems", AssemblyOnlyDocTypes);
            dynamic coll = assy.FastenerSystems;

            if (request.Action == FastenerSystemAction.List)
            {
                var items = ReadFastenerSystems((object)coll, _logger);
                return new FastenerSystemListResult(items.Count, items, $"Listed {items.Count} fastener system(s).");
            }

            var (idx, fsObj) = ResolveNamedOrIndexedItem((object)coll, request.NameOrIndex!, "FastenerSystem", _logger);
            dynamic fs = fsObj;
            string name = ComInterop.TryGetName(fs, $"FastenerSystem_{idx}");

            switch (request.Action)
            {
                case FastenerSystemAction.Show:
                case FastenerSystemAction.Hide:
                {
                    bool target = request.Action == FastenerSystemAction.Show;
                    fs.Visible = target;
                    bool actual = ReadBoolRequired(() => (bool)fs.Visible, "FastenerSystem.Visible");
                    if (actual != target)
                        throw new InvalidOperationException($"FastenerSystem '{name}'.Visible did not update to {target} (read back {actual}).");
                    var items = ReadFastenerSystems((object)coll, _logger);
                    return new FastenerSystemListResult(items.Count, items, $"Set fastener system '{name}' Visible={actual}.");
                }

                case FastenerSystemAction.Flip:
                {
                    fs.Flip();
                    var items = ReadFastenerSystems((object)coll, _logger);
                    return new FastenerSystemListResult(items.Count, items, $"Flipped fastener system '{name}'.");
                }

                case FastenerSystemAction.Delete:
                {
                    int before = (int)coll.Count;
                    fs.Delete();
                    int after = (int)coll.Count;
                    if (after >= before)
                        throw new InvalidOperationException($"FastenerSystem.Delete() did not decrement Count ({before} -> {after}).");
                    var items = ReadFastenerSystems((object)coll, _logger);
                    return new FastenerSystemListResult(items.Count, items, $"Deleted fastener system '{name}' ({before} -> {after}).");
                }

                case FastenerSystemAction.AddSuppressionVariable:
                {
                    fs.AddSuppressionVariable();
                    bool hasVar = ReadBoolRequired(() => (bool)fs.HasSuppressionVariable(), "FastenerSystem.HasSuppressionVariable");
                    if (!hasVar)
                        throw new InvalidOperationException($"FastenerSystem '{name}'.AddSuppressionVariable() did not report HasSuppressionVariable()=true.");
                    var items = ReadFastenerSystems((object)coll, _logger);
                    return new FastenerSystemListResult(items.Count, items, $"Added suppression variable to fastener system '{name}'.");
                }

                case FastenerSystemAction.DeleteSuppressionVariable:
                {
                    fs.DeleteSuppressionVariable();
                    bool hasVar = ReadBoolRequired(() => (bool)fs.HasSuppressionVariable(), "FastenerSystem.HasSuppressionVariable");
                    if (hasVar)
                        throw new InvalidOperationException($"FastenerSystem '{name}'.DeleteSuppressionVariable() did not clear HasSuppressionVariable().");
                    var items = ReadFastenerSystems((object)coll, _logger);
                    return new FastenerSystemListResult(items.Count, items, $"Deleted suppression variable from fastener system '{name}'.");
                }

                default:
                    throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported FastenerSystemAction '{request.Action}'.");
            }
        }, ct);
    }

    public Task<VirtualComponentResult> ManageVirtualComponentAsync(
        ManageVirtualComponentRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!Enum.IsDefined(request.Action))
            throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported VirtualComponentAction '{request.Action}'.");
        if (!Enum.IsDefined(request.ComponentType))
            throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported VirtualComponentKind '{request.ComponentType}'.");

        if (request.Action != VirtualComponentAction.List && string.IsNullOrWhiteSpace(request.Name))
            throw new ArgumentException($"Name is required when Action is {request.Action}.", nameof(request));

        if (request.Action == VirtualComponentAction.Position)
        {
            if (string.IsNullOrWhiteSpace(request.LayoutNameOrIndex))
                throw new ArgumentException("LayoutNameOrIndex is required when Action is Position.", nameof(request));
            if (!request.XMm.HasValue || !double.IsFinite(request.XMm.Value))
                throw new ArgumentException("Finite XMm is required when Action is Position.", nameof(request));
            if (!request.YMm.HasValue || !double.IsFinite(request.YMm.Value))
                throw new ArgumentException("Finite YMm is required when Action is Position.", nameof(request));
            if (request.AngleDeg.HasValue && !double.IsFinite(request.AngleDeg.Value))
                throw new ArgumentOutOfRangeException(nameof(request), "AngleDeg must be finite.");
        }

        if (request.Action == VirtualComponentAction.SetOrigin)
        {
            if (!request.XMm.HasValue || !double.IsFinite(request.XMm.Value))
                throw new ArgumentException("Finite XMm is required when Action is SetOrigin.", nameof(request));
            if (!request.YMm.HasValue || !double.IsFinite(request.YMm.Value))
                throw new ArgumentException("Finite YMm is required when Action is SetOrigin.", nameof(request));
        }

        return _session.RunOnStaAsync<VirtualComponentResult>(() =>
        {
            dynamic assy = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(assy, "ManageVirtualComponent", AssemblyOnlyDocTypes);
            dynamic coll = assy.VirtualComponentOccurrences;

            switch (request.Action)
            {
                case VirtualComponentAction.List:
                {
                    var items = ReadVirtualComponents((object)coll, _logger);
                    return new VirtualComponentResult(items.Count, items, $"Listed {items.Count} virtual component occurrence(s).");
                }

                case VirtualComponentAction.Add:
                {
                    string name = request.Name!.Trim();
                    int typeConst = MapVirtualComponentType(request.ComponentType);
                    int before = (int)coll.Count;

                    object?[] args = [name, typeConst, 0];
                    dynamic? created = ComInterop.InvokeByRef((object)coll, "Add", [2], _logger, args);
                    int status = Convert.ToInt32(args[2]);
                    if (status != SeConstants.SeVcStatusSuccess)
                        throw new InvalidOperationException(
                            $"VirtualComponentOccurrences.Add('{name}') failed with {DescribeVirtualComponentStatus(status)} ({status}).");
                    if (created is null)
                        throw new InvalidOperationException($"VirtualComponentOccurrences.Add('{name}') returned null.");

                    int after = (int)coll.Count;
                    if (after <= before)
                        throw new InvalidOperationException($"VirtualComponentOccurrences.Count did not increment ({before} -> {after}).");

                    if (request.PublishPath is not null || request.TemplateName is not null)
                    {
                        try
                        {
                            dynamic vc = created.VirtualComponent;
                            if (request.PublishPath is not null)
                            {
                                vc.PublishPath = request.PublishPath.Trim();
                                string rb = ComInterop.SanitizeBstr((object?)vc.PublishPath);
                                if (!string.Equals(rb, request.PublishPath.Trim(), StringComparison.OrdinalIgnoreCase))
                                    throw new InvalidOperationException($"VirtualComponent.PublishPath did not persist (read back '{rb}').");
                            }
                            if (request.TemplateName is not null)
                            {
                                vc.TemplateName = request.TemplateName.Trim();
                                string rb = ComInterop.SanitizeBstr((object?)vc.TemplateName);
                                if (!string.Equals(rb, request.TemplateName.Trim(), StringComparison.OrdinalIgnoreCase))
                                    throw new InvalidOperationException($"VirtualComponent.TemplateName did not persist (read back '{rb}').");
                            }
                        }
                        catch
                        {
                            try { created.Delete(); }
                            catch (Exception rbEx) { _logger.LogDebug(rbEx, "Rollback VirtualComponentOccurrence.Delete() failed for '{Name}'.", name); }
                            throw;
                        }
                    }

                    var items = ReadVirtualComponents((object)coll, _logger);
                    return new VirtualComponentResult(items.Count, items,
                        $"Added virtual component '{name}' ({request.ComponentType}, {before} -> {after}).");
                }

                case VirtualComponentAction.Position:
                {
                    var (_, vcoObj) = ResolveNamedOrIndexedItem((object)coll, request.Name!.Trim(), "VirtualComponentOccurrence", _logger);
                    dynamic vco = vcoObj;
                    string vcName = ComInterop.TryGetName(vco, request.Name!.Trim());
                    var (_, layoutObj) = ResolveNamedOrIndexedItem((object)assy.Layouts, request.LayoutNameOrIndex!.Trim(), "AssemblyLayout", _logger);
                    dynamic prof = ((dynamic)layoutObj).Profile;
                    if (prof is null)
                        throw new InvalidOperationException($"Assembly layout '{request.LayoutNameOrIndex!.Trim()}' has no valid Profile.");

                    double targetAngleDeg = request.AngleDeg ?? 0.0;
                    double angleRad = SeConstants.DegToRad(targetAngleDeg);
                    object?[] posArgs = [prof, SeConstants.MmToM(request.XMm!.Value), SeConstants.MmToM(request.YMm!.Value), angleRad, 0];
                    ComInterop.InvokeByRef((object)vco, "PositionComponent", [4], _logger, posArgs);
                    int status = Convert.ToInt32(posArgs[4]);
                    if (status != SeConstants.SeVcStatusSuccess)
                        throw new InvalidOperationException(
                            $"PositionComponent on '{vcName}' failed with {DescribeVirtualComponentStatus(status)} ({status}).");

                    bool positioned = ReadBoolRequired(() => (bool)vco.IsPositioned, "VirtualComponentOccurrence.IsPositioned");
                    if (!positioned)
                        throw new InvalidOperationException($"Virtual component '{vcName}' reported IsPositioned=false after PositionComponent.");

                    // SE 2026 PositionComponent ignores x/y/angle and leaves Origin=(0,0), Angle=0;
                    // explicitly persist both via SetOrigin and Angle property.
                    vco.SetOrigin(SeConstants.MmToM(request.XMm!.Value), SeConstants.MmToM(request.YMm!.Value));
                    vco.Angle = angleRad;

                    object?[] rbOrigin = [0.0, 0.0];
                    ComInterop.InvokeByRef((object)vco, "GetOrigin", [0, 1], _logger, rbOrigin);
                    double rbX = SeConstants.MToMm(Convert.ToDouble(rbOrigin[0]));
                    double rbY = SeConstants.MToMm(Convert.ToDouble(rbOrigin[1]));
                    if (Math.Abs(rbX - request.XMm.Value) > 0.05 || Math.Abs(rbY - request.YMm.Value) > 0.05)
                        throw new InvalidOperationException(
                            $"Virtual component '{vcName}' position did not match requested ({request.XMm.Value:F2}, {request.YMm.Value:F2}) mm (read back ({rbX:F2}, {rbY:F2}) mm).");

                    double rbAngleDeg = SeConstants.RadToDeg(Convert.ToDouble(vco.Angle));
                    double angleDiff = Math.Abs(((rbAngleDeg - targetAngleDeg) % 360.0 + 540.0) % 360.0 - 180.0);
                    if (angleDiff > 0.1)
                        throw new InvalidOperationException(
                            $"Virtual component '{vcName}' angle did not match requested {targetAngleDeg:F2} deg (read back {rbAngleDeg:F2} deg).");

                    var items = ReadVirtualComponents((object)coll, _logger);
                    return new VirtualComponentResult(items.Count, items,
                        $"Positioned virtual component '{vcName}' on layout '{request.LayoutNameOrIndex!.Trim()}' at ({rbX:F2}, {rbY:F2}) mm, {rbAngleDeg:F2} deg.");
                }

                case VirtualComponentAction.SetOrigin:
                {
                    var (_, vcoObj) = ResolveNamedOrIndexedItem((object)coll, request.Name!.Trim(), "VirtualComponentOccurrence", _logger);
                    dynamic vco = vcoObj;
                    string vcName = ComInterop.TryGetName(vco, request.Name!.Trim());

                    vco.SetOrigin(SeConstants.MmToM(request.XMm!.Value), SeConstants.MmToM(request.YMm!.Value));
                    object?[] originArgs = [0.0, 0.0];
                    ComInterop.InvokeByRef((object)vco, "GetOrigin", [0, 1], _logger, originArgs);
                    double rbX = SeConstants.MToMm(Convert.ToDouble(originArgs[0]));
                    double rbY = SeConstants.MToMm(Convert.ToDouble(originArgs[1]));
                    if (Math.Abs(rbX - request.XMm.Value) > 0.05 || Math.Abs(rbY - request.YMm.Value) > 0.05)
                        throw new InvalidOperationException(
                            $"Virtual component '{vcName}' origin did not persist ({request.XMm.Value:F2}, {request.YMm.Value:F2}) mm (read back ({rbX:F2}, {rbY:F2}) mm).");

                    var items = ReadVirtualComponents((object)coll, _logger);
                    return new VirtualComponentResult(items.Count, items,
                        $"Set virtual component '{vcName}' origin to ({rbX:F2}, {rbY:F2}) mm.");
                }

                case VirtualComponentAction.Show:
                case VirtualComponentAction.Hide:
                {
                    var (_, vcoObj) = ResolveNamedOrIndexedItem((object)coll, request.Name!.Trim(), "VirtualComponentOccurrence", _logger);
                    dynamic vco = vcoObj;
                    string vcName = ComInterop.TryGetName(vco, request.Name!.Trim());
                    if (request.Action == VirtualComponentAction.Show)
                        vco.Show();
                    else
                        vco.Hide();

                    bool visAfter = ReadBoolSafe(() => (bool)vco.IsVisible(), _logger, "VirtualComponentOccurrence.IsVisible");
                    var items = ReadVirtualComponents((object)coll, _logger);
                    return new VirtualComponentResult(items.Count, items,
                        $"Invoked {request.Action} on virtual component '{vcName}' (IsVisible()={visAfter}).");
                }

                case VirtualComponentAction.Delete:
                {
                    var (_, vcoObj) = ResolveNamedOrIndexedItem((object)coll, request.Name!.Trim(), "VirtualComponentOccurrence", _logger);
                    dynamic vco = vcoObj;
                    string vcName = ComInterop.TryGetName(vco, request.Name!.Trim());
                    int before = (int)coll.Count;
                    vco.Delete();
                    int after = (int)coll.Count;
                    if (after >= before)
                        throw new InvalidOperationException($"VirtualComponentOccurrence.Delete() did not decrement Count ({before} -> {after}).");

                    var items = ReadVirtualComponents((object)coll, _logger);
                    return new VirtualComponentResult(items.Count, items,
                        $"Deleted virtual component '{vcName}' ({before} -> {after}).");
                }

                default:
                    throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported VirtualComponentAction '{request.Action}'.");
            }
        }, ct);
    }

    public Task<InternalComponentResult> ManageInternalComponentAsync(
        ManageInternalComponentRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!Enum.IsDefined(request.Action))
            throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported InternalComponentAction '{request.Action}'.");
        if (request.Action != InternalComponentAction.List && string.IsNullOrWhiteSpace(request.NameOrIndex))
            throw new ArgumentException($"NameOrIndex is required when Action is {request.Action}.", nameof(request));

        return _session.RunOnStaAsync<InternalComponentResult>(() =>
        {
            dynamic assy = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(assy, "ManageInternalComponent", AssemblyOnlyDocTypes);
            dynamic coll = assy.InternalComponents;

            if (request.Action == InternalComponentAction.List)
            {
                var items = ReadInternalComponents((object)coll, _logger);
                return new InternalComponentResult(items.Count, items, $"Listed {items.Count} internal component(s).");
            }

            var (idx, icObj) = ResolveNamedOrIndexedItem((object)coll, request.NameOrIndex!.Trim(), "InternalComponent", _logger);
            dynamic ic = icObj;
            string name = RequireComName((object)ic, "InternalComponent");

            switch (request.Action)
            {
                case InternalComponentAction.Activate:
                {
                    ic.MakeActive();
                    bool active = ReadBoolRequired(() => (bool)ic.IsActive(), "InternalComponent.IsActive");
                    if (!active)
                        throw new InvalidOperationException($"InternalComponent.MakeActive() did not set IsActive()=true on '{name}'.");
                    var items = ReadInternalComponents((object)coll, _logger);
                    return new InternalComponentResult(items.Count, items, $"Activated internal component '{name}'.");
                }

                case InternalComponentAction.Delete:
                {
                    int before = (int)coll.Count;
                    coll.DeleteInternalComponent(name);
                    int after = (int)coll.Count;
                    if (after >= before)
                        throw new InvalidOperationException($"DeleteInternalComponent('{name}') did not decrement Count ({before} -> {after}).");
                    var items = ReadInternalComponents((object)coll, _logger);
                    return new InternalComponentResult(items.Count, items, $"Deleted internal component '{name}' ({before} -> {after}).");
                }

                default:
                    throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported InternalComponentAction '{request.Action}'.");
            }
        }, ct);
    }

    public Task<AssemblyZoneResult> ManageAssemblyZoneAsync(
        ManageAssemblyZoneRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!Enum.IsDefined(request.Action))
            throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported AssemblyZoneAction '{request.Action}'.");
        if (request.Action != AssemblyZoneAction.List && string.IsNullOrWhiteSpace(request.Name))
            throw new ArgumentException($"Name is required when Action is {request.Action}.", nameof(request));
        if (request.NewName is not null && string.IsNullOrWhiteSpace(request.NewName))
            throw new ArgumentException("NewName cannot be empty or whitespace when provided.", nameof(request));

        bool hasAnyCoord = request.MinXMm.HasValue || request.MinYMm.HasValue || request.MinZMm.HasValue
            || request.MaxXMm.HasValue || request.MaxYMm.HasValue || request.MaxZMm.HasValue;
        bool hasAllCoords = request.MinXMm.HasValue && request.MinYMm.HasValue && request.MinZMm.HasValue
            && request.MaxXMm.HasValue && request.MaxYMm.HasValue && request.MaxZMm.HasValue;

        if (request.Action == AssemblyZoneAction.Add && !hasAllCoords)
            throw new ArgumentException("All six finite bounding coordinates (MinXMm..MaxZMm) are required when Action is Add.", nameof(request));
        if (hasAnyCoord && !hasAllCoords)
            throw new ArgumentException("Provide either all six bounding coordinates (MinXMm..MaxZMm) or none.", nameof(request));
        if (hasAllCoords)
        {
            double[] vals =
            [
                request.MinXMm!.Value, request.MinYMm!.Value, request.MinZMm!.Value,
                request.MaxXMm!.Value, request.MaxYMm!.Value, request.MaxZMm!.Value
            ];
            if (vals.Any(v => !double.IsFinite(v)))
                throw new ArgumentOutOfRangeException(nameof(request), "Zone coordinates must be finite numbers.");
            if (request.MaxXMm.Value <= request.MinXMm.Value ||
                request.MaxYMm.Value <= request.MinYMm.Value ||
                request.MaxZMm.Value <= request.MinZMm.Value)
                throw new ArgumentException("Zone max coordinates must be strictly greater than min coordinates on all axes.", nameof(request));
        }

        if (request.Action == AssemblyZoneAction.Update && !hasAllCoords && !request.Overlap.HasValue && request.NewName is null)
            throw new ArgumentException("Update requires at least one of coordinates, Overlap, or NewName.", nameof(request));

        return _session.RunOnStaAsync<AssemblyZoneResult>(() =>
        {
            dynamic assy = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(assy, "ManageAssemblyZone", AssemblyOnlyDocTypes);
            dynamic coll = assy.Zones;

            switch (request.Action)
            {
                case AssemblyZoneAction.List:
                {
                    var zones = ReadAssemblyZones((object)coll, _logger);
                    return new AssemblyZoneResult(zones.Count, null, zones, $"Listed {zones.Count} assembly zone(s).");
                }

                case AssemblyZoneAction.Add:
                {
                    string name = request.Name!.Trim();
                    EnsureZoneNameUnique((object)coll, name);
                    int before = (int)coll.Count;

                    dynamic zone = coll.Add(
                        SeConstants.MmToM(request.MinXMm!.Value),
                        SeConstants.MmToM(request.MinYMm!.Value),
                        SeConstants.MmToM(request.MinZMm!.Value),
                        SeConstants.MmToM(request.MaxXMm!.Value),
                        SeConstants.MmToM(request.MaxYMm!.Value),
                        SeConstants.MmToM(request.MaxZMm!.Value));
                    if (zone is null)
                        throw new InvalidOperationException($"Zones.Add('{name}') returned null.");

                    try
                    {
                        zone.Name = name;
                        string rbName = RequireComName((object)zone, "Zone");
                        if (!string.Equals(rbName, name, StringComparison.Ordinal))
                            throw new InvalidOperationException($"Zone.Name did not update to '{name}' (read back '{rbName}').");

                        if (request.Overlap.HasValue)
                        {
                            zone.Overlap = request.Overlap.Value;
                            bool rbOverlap = ReadBoolRequired(() => (bool)zone.Overlap, "Zone.Overlap");
                            if (rbOverlap != request.Overlap.Value)
                                throw new InvalidOperationException($"Zone '{name}'.Overlap did not update to {request.Overlap.Value} (read back {rbOverlap}).");
                        }

                        int after = (int)coll.Count;
                        if (after <= before)
                            throw new InvalidOperationException($"Zones.Count did not increment ({before} -> {after}).");

                        VerifyZonePoints((object)zone, name,
                            request.MinXMm.Value, request.MinYMm.Value, request.MinZMm.Value,
                            request.MaxXMm.Value, request.MaxYMm.Value, request.MaxZMm.Value, _logger);
                    }
                    catch
                    {
                        try
                        {
                            string rb = ComInterop.TryGetName(zone, "");
                            if (!string.IsNullOrWhiteSpace(rb)) coll.Delete(rb);
                        }
                        catch (Exception rbEx) { _logger.LogDebug(rbEx, "Rollback Zones.Delete() failed for '{Name}'.", name); }
                        throw;
                    }

                    var zones = ReadAssemblyZones((object)coll, _logger);
                    return new AssemblyZoneResult(zones.Count, null, zones,
                        $"Added assembly zone '{name}' ({before} -> {zones.Count}).");
                }

                case AssemblyZoneAction.Update:
                {
                    var (_, zoneObj) = ResolveNamedOrIndexedItem((object)coll, request.Name!.Trim(), "Zone", _logger);
                    dynamic zone = zoneObj;
                    string currentName = ComInterop.TryGetName(zone, request.Name!.Trim());

                    if (request.NewName is not null)
                    {
                        string newName = request.NewName.Trim();
                        if (!string.Equals(newName, currentName, StringComparison.OrdinalIgnoreCase))
                            EnsureZoneNameUnique((object)coll, newName);
                        zone.Name = newName;
                        string rbName = ComInterop.TryGetName(zone, "");
                        if (!string.Equals(rbName, newName, StringComparison.Ordinal))
                            throw new InvalidOperationException($"Zone.Name did not update to '{newName}' (read back '{rbName}').");
                        currentName = rbName;
                    }

                    if (hasAllCoords)
                    {
                        zone.SetPoints(
                            SeConstants.MmToM(request.MinXMm!.Value),
                            SeConstants.MmToM(request.MinYMm!.Value),
                            SeConstants.MmToM(request.MinZMm!.Value),
                            SeConstants.MmToM(request.MaxXMm!.Value),
                            SeConstants.MmToM(request.MaxYMm!.Value),
                            SeConstants.MmToM(request.MaxZMm!.Value));
                        VerifyZonePoints((object)zone, currentName,
                            request.MinXMm.Value, request.MinYMm.Value, request.MinZMm.Value,
                            request.MaxXMm.Value, request.MaxYMm.Value, request.MaxZMm.Value, _logger);
                    }

                    if (request.Overlap.HasValue)
                    {
                        zone.Overlap = request.Overlap.Value;
                        bool rbOverlap = ReadBoolRequired(() => (bool)zone.Overlap, "Zone.Overlap");
                        if (rbOverlap != request.Overlap.Value)
                            throw new InvalidOperationException($"Zone '{currentName}'.Overlap did not update to {request.Overlap.Value} (read back {rbOverlap}).");
                    }

                    var zones = ReadAssemblyZones((object)coll, _logger);
                    return new AssemblyZoneResult(zones.Count, null, zones, $"Updated assembly zone '{currentName}'.");
                }

                case AssemblyZoneAction.Delete:
                {
                    var (_, zoneObj) = ResolveNamedOrIndexedItem((object)coll, request.Name!.Trim(), "Zone", _logger);
                    string actualName = RequireComName(zoneObj, "Zone");
                    int before = (int)coll.Count;
                    coll.Delete(actualName);
                    int after = (int)coll.Count;
                    if (after >= before)
                        throw new InvalidOperationException($"Zones.Delete('{actualName}') did not decrement Count ({before} -> {after}).");

                    var zones = ReadAssemblyZones((object)coll, _logger);
                    return new AssemblyZoneResult(zones.Count, null, zones,
                        $"Deleted assembly zone '{actualName}' ({before} -> {after}).");
                }

                case AssemblyZoneAction.Show:
                case AssemblyZoneAction.Hide:
                {
                    var (_, zoneObj) = ResolveNamedOrIndexedItem((object)coll, request.Name!.Trim(), "Zone", _logger);
                    dynamic zone = zoneObj;
                    string actualName = ComInterop.TryGetName(zone, request.Name!.Trim());
                    if (request.Action == AssemblyZoneAction.Show) zone.Show();
                    else zone.Hide();
                    bool vis = ReadBoolSafe(() => (bool)zone.IsVisible(), _logger, "Zone.IsVisible");
                    var zones = ReadAssemblyZones((object)coll, _logger);
                    return new AssemblyZoneResult(zones.Count, null, zones, $"Invoked {request.Action} on zone '{actualName}' (IsVisible()={vis}).");
                }

                case AssemblyZoneAction.ShowParts:
                case AssemblyZoneAction.HideParts:
                case AssemblyZoneAction.ShowOnlyParts:
                {
                    var (_, zoneObj) = ResolveNamedOrIndexedItem((object)coll, request.Name!.Trim(), "Zone", _logger);
                    dynamic zone = zoneObj;
                    string actualName = ComInterop.TryGetName(zone, request.Name!.Trim());
                    if (request.Action == AssemblyZoneAction.ShowParts) zone.ShowParts();
                    else if (request.Action == AssemblyZoneAction.HideParts) zone.HideParts();
                    else zone.ShowOnlyParts();
                    var zones = ReadAssemblyZones((object)coll, _logger);
                    return new AssemblyZoneResult(zones.Count, null, zones, $"Applied {request.Action} for zone '{actualName}'.");
                }

                case AssemblyZoneAction.SelectParts:
                {
                    var (_, zoneObj) = ResolveNamedOrIndexedItem((object)coll, request.Name!.Trim(), "Zone", _logger);
                    dynamic zone = zoneObj;
                    string actualName = ComInterop.TryGetName(zone, request.Name!.Trim());
                    assy.SelectSet.RemoveAll();
                    zone.AddPartsToSelectSet();
                    int selCount = (int)assy.SelectSet.Count;
                    var zones = ReadAssemblyZones((object)coll, _logger);
                    return new AssemblyZoneResult(zones.Count, selCount, zones,
                        $"Selected {selCount} occurrence(s) inside zone '{actualName}'.");
                }

                default:
                    throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported AssemblyZoneAction '{request.Action}'.");
            }
        }, ct);
    }

    public Task<AssemblyGroupResult> ManageAssemblyGroupAsync(
        ManageAssemblyGroupRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!Enum.IsDefined(request.Action))
            throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported AssemblyGroupAction '{request.Action}'.");

        if (request.Action is AssemblyGroupAction.Add or AssemblyGroupAction.AddPacked
            or AssemblyGroupAction.AddMembers or AssemblyGroupAction.RemoveMembers)
        {
            if (request.OccurrenceNames is null || request.OccurrenceNames.Count == 0)
                throw new ArgumentException($"OccurrenceNames must contain at least one occurrence when Action is {request.Action}.", nameof(request));
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < request.OccurrenceNames.Count; i++)
            {
                string? occName = request.OccurrenceNames[i];
                if (string.IsNullOrWhiteSpace(occName))
                    throw new ArgumentException($"OccurrenceNames[{i}] cannot be empty.", nameof(request));
                if (!seen.Add(occName.Trim()))
                    throw new ArgumentException($"Duplicate occurrence name '{occName.Trim()}' in OccurrenceNames.", nameof(request));
            }
            if (request.Action == AssemblyGroupAction.AddPacked && request.OccurrenceNames.Count != 1)
                throw new ArgumentException("AddPacked requires exactly one occurrence name in OccurrenceNames.", nameof(request));
        }

        if (request.Action is AssemblyGroupAction.AddMembers or AssemblyGroupAction.RemoveMembers
            or AssemblyGroupAction.Rename or AssemblyGroupAction.Show or AssemblyGroupAction.Hide
            or AssemblyGroupAction.UnGroup or AssemblyGroupAction.Unpack or AssemblyGroupAction.Delete)
        {
            if (string.IsNullOrWhiteSpace(request.GroupName))
                throw new ArgumentException($"GroupName is required when Action is {request.Action}.", nameof(request));
        }

        if (request.Action == AssemblyGroupAction.Rename && string.IsNullOrWhiteSpace(request.NewName))
            throw new ArgumentException("NewName is required when Action is Rename.", nameof(request));
        if (request.Action is AssemblyGroupAction.Add or AssemblyGroupAction.AddPacked
            && request.GroupName is not null && string.IsNullOrWhiteSpace(request.GroupName))
            throw new ArgumentException("GroupName cannot be empty or whitespace when provided.", nameof(request));

        return _session.RunOnStaAsync<AssemblyGroupResult>(() =>
        {
            dynamic assy = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(assy, "ManageAssemblyGroup", AssemblyOnlyDocTypes);
            dynamic coll = assy.AssemblyGroups;

            switch (request.Action)
            {
                case AssemblyGroupAction.List:
                {
                    var groups = ReadAssemblyGroups((object)coll, _logger);
                    return new AssemblyGroupResult(groups.Count, groups, $"Listed {groups.Count} assembly group(s).");
                }

                case AssemblyGroupAction.Add:
                {
                    object[] occs = ResolveOccurrenceList(assy, request.OccurrenceNames!);
                    int before = (int)coll.Count;
                    object?[] args = [occs.Length, ComInterop.ToDispatchArray(occs)];
                    dynamic? grp = ComInterop.InvokeByRef((object)coll, "Add", [1], _logger, args);
                    if (grp is null)
                        throw new InvalidOperationException("AssemblyGroups.Add returned null.");

                    try
                    {
                        if (!string.IsNullOrWhiteSpace(request.GroupName))
                        {
                            string desired = request.GroupName.Trim();
                            grp.Name = desired;
                            string rbName = RequireComName((object)grp, "AssemblyGroup");
                            if (!string.Equals(rbName, desired, StringComparison.Ordinal))
                                throw new InvalidOperationException($"AssemblyGroup.Name did not update to '{desired}' (read back '{rbName}').");
                        }

                        int after = (int)coll.Count;
                        if (after <= before)
                            throw new InvalidOperationException($"AssemblyGroups.Count did not increment ({before} -> {after}).");

                        int numComp = Convert.ToInt32(grp.NumComponents);
                        if (numComp != occs.Length)
                            throw new InvalidOperationException($"Expected {occs.Length} component(s) in new assembly group, read back {numComp}.");
                    }
                    catch
                    {
                        try { grp.UnGroup(); }
                        catch (Exception rbEx) { _logger.LogDebug(rbEx, "Rollback AssemblyGroup.UnGroup() failed."); }
                        throw;
                    }

                    string grpName = ComInterop.TryGetName(grp, "AssemblyGroup");
                    var groups = ReadAssemblyGroups((object)coll, _logger);
                    return new AssemblyGroupResult(groups.Count, groups,
                        $"Created assembly group '{grpName}' with {occs.Length} component(s) ({before} -> {groups.Count}).");
                }

                case AssemblyGroupAction.AddPacked:
                {
                    dynamic occ = ReferenceResolver.FindOccurrence(assy, request.OccurrenceNames![0].Trim());
                    int before = (int)coll.Count;
                    dynamic? grp = coll.AddPacked(occ);
                    if (grp is null)
                        throw new InvalidOperationException("AssemblyGroups.AddPacked returned null.");

                    try
                    {
                        if (!string.IsNullOrWhiteSpace(request.GroupName))
                        {
                            string desired = request.GroupName.Trim();
                            grp.Name = desired;
                            string rbName = RequireComName((object)grp, "AssemblyGroup");
                            if (!string.Equals(rbName, desired, StringComparison.Ordinal))
                                throw new InvalidOperationException($"AssemblyGroup.Name did not update to '{desired}' (read back '{rbName}').");
                        }

                        int after = (int)coll.Count;
                        if (after <= before)
                            throw new InvalidOperationException($"AssemblyGroups.Count did not increment after AddPacked ({before} -> {after}).");

                        if (!ReadBoolRequired(() => (bool)grp.Packed(), "AssemblyGroup.Packed"))
                            throw new InvalidOperationException("AssemblyGroups.AddPacked created a group that reported Packed()=false.");
                    }
                    catch
                    {
                        try { grp.Unpack(); }
                        catch (Exception rbEx) { _logger.LogDebug(rbEx, "Rollback AssemblyGroup.Unpack() failed."); }
                        throw;
                    }

                    string grpName = ComInterop.TryGetName(grp, "PackedGroup");
                    var groups = ReadAssemblyGroups((object)coll, _logger);
                    return new AssemblyGroupResult(groups.Count, groups,
                        $"Created packed assembly group '{grpName}' ({before} -> {groups.Count}).");
                }

                case AssemblyGroupAction.AddMembers:
                case AssemblyGroupAction.RemoveMembers:
                {
                    var (_, grpObj) = ResolveNamedOrIndexedItem((object)coll, request.GroupName!.Trim(), "AssemblyGroup", _logger);
                    dynamic grp = grpObj;
                    string grpName = ComInterop.TryGetName(grp, request.GroupName!.Trim());
                    object[] occs = ResolveOccurrenceList(assy, request.OccurrenceNames!);
                    int beforeCount = Convert.ToInt32(grp.NumComponents);

                    string method = request.Action == AssemblyGroupAction.AddMembers ? "AddToGroup" : "RemoveFromGroup";
                    object?[] args = [occs.Length, ComInterop.ToDispatchArray(occs)];
                    ComInterop.InvokeByRef((object)grp, method, [1], _logger, args);

                    int afterCount = Convert.ToInt32(grp.NumComponents);
                    int expectedCount = request.Action == AssemblyGroupAction.AddMembers
                        ? beforeCount + occs.Length
                        : beforeCount - occs.Length;
                    if (afterCount != expectedCount)
                        throw new InvalidOperationException(
                            $"{method} on '{grpName}' expected NumComponents={expectedCount} (from {beforeCount}), read back {afterCount}.");

                    var groups = ReadAssemblyGroups((object)coll, _logger);
                    return new AssemblyGroupResult(groups.Count, groups,
                        $"Updated assembly group '{grpName}' via {method} ({beforeCount} -> {afterCount} component(s)).");
                }

                case AssemblyGroupAction.Rename:
                {
                    var (_, grpObj) = ResolveNamedOrIndexedItem((object)coll, request.GroupName!.Trim(), "AssemblyGroup", _logger);
                    dynamic grp = grpObj;
                    string newName = request.NewName!.Trim();
                    grp.Name = newName;
                    string rbName = ComInterop.TryGetName(grp, "");
                    if (!string.Equals(rbName, newName, StringComparison.Ordinal))
                        throw new InvalidOperationException($"AssemblyGroup.Name did not update to '{newName}' (read back '{rbName}').");

                    var groups = ReadAssemblyGroups((object)coll, _logger);
                    return new AssemblyGroupResult(groups.Count, groups, $"Renamed assembly group to '{rbName}'.");
                }

                case AssemblyGroupAction.Show:
                case AssemblyGroupAction.Hide:
                {
                    var (_, grpObj) = ResolveNamedOrIndexedItem((object)coll, request.GroupName!.Trim(), "AssemblyGroup", _logger);
                    dynamic grp = grpObj;
                    string grpName = ComInterop.TryGetName(grp, request.GroupName!.Trim());
                    bool targetVis = request.Action == AssemblyGroupAction.Show;
                    // AssemblyGroup.Visible is write-only over COM; verify member occurrence visibility.
                    grp.Visible = targetVis;
                    int expectedMembers = Convert.ToInt32(grp.NumComponents);
                    var members = ReadGroupComponentObjects((object)grp, _logger);
                    if (expectedMembers > 0 && members.Count == 0)
                        throw new InvalidOperationException(
                            $"AssemblyGroup '{grpName}' reported NumComponents={expectedMembers}, but GetComponents returned 0 occurrences; could not verify visibility.");
                    int mismatched = 0;
                    foreach (object mObj in members)
                    {
                        bool occVis = ReadBoolRequired(() => (bool)((dynamic)mObj).Visible, "Occurrence.Visible");
                        if (occVis != targetVis) mismatched++;
                    }
                    if (mismatched > 0)
                        throw new InvalidOperationException(
                            $"AssemblyGroup '{grpName}'.Visible={targetVis} left {mismatched}/{members.Count} member occurrence(s) at opposite visibility.");

                    var groups = ReadAssemblyGroups((object)coll, _logger);
                    return new AssemblyGroupResult(groups.Count, groups,
                        $"Set assembly group '{grpName}' Visible={targetVis} ({members.Count} member(s) verified).");
                }

                case AssemblyGroupAction.UnGroup:
                case AssemblyGroupAction.Delete:
                {
                    var (_, grpObj) = ResolveNamedOrIndexedItem((object)coll, request.GroupName!.Trim(), "AssemblyGroup", _logger);
                    dynamic grp = grpObj;
                    string grpName = ComInterop.TryGetName(grp, request.GroupName!.Trim());
                    int before = (int)coll.Count;
                    if (request.Action == AssemblyGroupAction.UnGroup) grp.UnGroup();
                    else grp.Delete();
                    int after = (int)coll.Count;
                    if (after >= before)
                        throw new InvalidOperationException($"AssemblyGroup.{request.Action}() did not decrement Count ({before} -> {after}).");

                    var groups = ReadAssemblyGroups((object)coll, _logger);
                    return new AssemblyGroupResult(groups.Count, groups,
                        $"{request.Action} assembly group '{grpName}' ({before} -> {after}).");
                }

                case AssemblyGroupAction.Unpack:
                {
                    var (_, grpObj) = ResolveNamedOrIndexedItem((object)coll, request.GroupName!.Trim(), "AssemblyGroup", _logger);
                    dynamic grp = grpObj;
                    string grpName = ComInterop.TryGetName(grp, request.GroupName!.Trim());
                    bool packed = ReadBoolRequired(() => (bool)grp.Packed(), "AssemblyGroup.Packed");
                    if (!packed)
                        throw new InvalidOperationException($"Assembly group '{grpName}' is not packed.");
                    grp.Unpack();
                    var groups = ReadAssemblyGroups((object)coll, _logger);
                    var after = groups.FirstOrDefault(g => string.Equals(g.Name, grpName, StringComparison.OrdinalIgnoreCase));
                    if (after is { Packed: true })
                        throw new InvalidOperationException($"AssemblyGroup.Unpack() left '{grpName}' reported as Packed=true.");
                    return new AssemblyGroupResult(groups.Count, groups, $"Unpacked assembly group '{grpName}'.");
                }

                default:
                    throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported AssemblyGroupAction '{request.Action}'.");
            }
        }, ct);
    }

    public Task<SimplifiedAssemblyResult> ManageSimplifiedAssemblyAsync(
        ManageSimplifiedAssemblyRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!Enum.IsDefined(request.Action))
            throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported SimplifiedAssemblyAction '{request.Action}'.");
        if (request.Action == SimplifiedAssemblyAction.SaveAs && string.IsNullOrWhiteSpace(request.FilePath))
            throw new ArgumentException("FilePath is required when Action is SaveAs.", nameof(request));
        if (request.Action == SimplifiedAssemblyAction.SetOccurrenceUseSimplified)
        {
            if (string.IsNullOrWhiteSpace(request.OccurrenceName))
                throw new ArgumentException("OccurrenceName is required when Action is SetOccurrenceUseSimplified.", nameof(request));
            if (!request.UseSimplified.HasValue)
                throw new ArgumentException("UseSimplified is required when Action is SetOccurrenceUseSimplified.", nameof(request));
        }

        return _session.RunOnStaAsync<SimplifiedAssemblyResult>(() =>
        {
            dynamic assy = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(assy, "ManageSimplifiedAssembly", AssemblyOnlyDocTypes);
            dynamic coll = assy.SimplifiedAssemblies;

            switch (request.Action)
            {
                case SimplifiedAssemblyAction.Status:
                    return ReadSimplifiedAssemblyState((object)assy, null, _logger, "Read simplified assembly status.");

                case SimplifiedAssemblyAction.CreateModeled:
                {
                    int before = (int)coll.Count;
                    dynamic? sa = coll.AddModel;
                    if (sa is null)
                        throw new InvalidOperationException("SimplifiedAssemblies.AddModel returned null.");
                    int after = (int)coll.Count;
                    if (after <= before)
                        throw new InvalidOperationException($"SimplifiedAssemblies.Count did not increment ({before} -> {after}).");

                    return ReadSimplifiedAssemblyState((object)assy, null, _logger,
                        $"Created modeled simplified assembly ({before} -> {after}).");
                }

                case SimplifiedAssemblyAction.Activate:
                case SimplifiedAssemblyAction.Deactivate:
                {
                    if ((int)coll.Count == 0)
                        throw new InvalidOperationException("No simplified assembly exists. Create one with Action=CreateModeled first.");
                    bool target = request.Action == SimplifiedAssemblyAction.Activate;
                    assy.ActivateSimplifiedAssembly = target;
                    bool actual = ReadBoolRequired(() => (bool)assy.ActivateSimplifiedAssembly, "AssemblyDocument.ActivateSimplifiedAssembly");
                    if (actual != target)
                        throw new InvalidOperationException($"ActivateSimplifiedAssembly did not update to {target} (read back {actual}).");
                    return ReadSimplifiedAssemblyState((object)assy, null, _logger,
                        $"Set ActivateSimplifiedAssembly={actual}.");
                }

                case SimplifiedAssemblyAction.Update:
                {
                    if ((int)coll.Count == 0)
                        throw new InvalidOperationException("No simplified assembly exists to update.");
                    dynamic sa = coll.Item(1);
                    sa.UpdateSimplifiedAssembly();
                    return ReadSimplifiedAssemblyState((object)assy, null, _logger, "Updated simplified assembly.");
                }

                case SimplifiedAssemblyAction.SaveAs:
                {
                    if ((int)coll.Count == 0)
                        throw new InvalidOperationException("No simplified assembly exists to save.");
                    dynamic sa = coll.Item(1);

                    // Guard before touching the target file: SE 2026 throws 0x807B003E
                    // on SaveSimplifiedAssemblyAs when SimplifiedModel.Body is null.
                    object? simplifiedModelObj = null;
                    try { simplifiedModelObj = (object?)sa.SimplifiedModel; }
                    catch (Exception ex) { _logger.LogDebug(ex, "Could not read SimplifiedAssembly.SimplifiedModel."); }
                    object? simplifiedBodyObj = null;
                    if (simplifiedModelObj is not null)
                    {
                        try { simplifiedBodyObj = (object?)((dynamic)simplifiedModelObj).Body; }
                        catch (Exception ex) { _logger.LogDebug(ex, "Could not read SimplifiedModel.Body."); }
                    }
                    if (simplifiedModelObj is null || simplifiedBodyObj is null)
                        throw new InvalidOperationException(
                            "Simplified assembly has no simplified solid body to save (SimplifiedModel.Body is null). Model simplified geometry before calling SaveAs.");

                    string full = Path.GetFullPath(request.FilePath!.Trim());
                    string? dir = Path.GetDirectoryName(full);
                    if (string.IsNullOrWhiteSpace(dir) || string.IsNullOrWhiteSpace(Path.GetFileName(full)))
                        throw new ArgumentException($"FilePath '{request.FilePath}' must include a directory and file name.", nameof(request));
                    Directory.CreateDirectory(dir);

                    // Write to a sibling temp file first so an existing file is never lost on COM export failure.
                    string tempPath = Path.Combine(dir, $".{Path.GetFileName(full)}.{Guid.NewGuid():N}.tmp");
                    long bytes;
                    try
                    {
                        sa.SaveSimplifiedAssemblyAs(tempPath);
                        bytes = ReferenceResolver.EnsureNonEmptyFile(tempPath, "SaveSimplifiedAssemblyAs");
                        File.Move(tempPath, full, overwrite: true);
                    }
                    catch
                    {
                        try { if (File.Exists(tempPath)) File.Delete(tempPath); }
                        catch (Exception delEx) { _logger.LogDebug(delEx, "Could not clean up temp file '{Path}'.", tempPath); }
                        throw;
                    }
                    return ReadSimplifiedAssemblyState((object)assy, full, _logger,
                        $"Saved simplified assembly to '{full}' ({bytes} bytes).");
                }

                case SimplifiedAssemblyAction.Delete:
                {
                    int before = (int)coll.Count;
                    if (before == 0)
                        throw new InvalidOperationException("No simplified assembly exists to delete.");
                    dynamic sa = coll.Item(1);
                    sa.DeleteSimplifiedAssembly();
                    int after = (int)coll.Count;
                    if (after >= before)
                        throw new InvalidOperationException($"DeleteSimplifiedAssembly() did not decrement Count ({before} -> {after}).");

                    return ReadSimplifiedAssemblyState((object)assy, null, _logger,
                        $"Deleted simplified assembly ({before} -> {after}).");
                }

                case SimplifiedAssemblyAction.SetOccurrenceUseSimplified:
                {
                    dynamic occ = ReferenceResolver.FindOccurrence(assy, request.OccurrenceName!.Trim());
                    string occName = ComInterop.TryGetName(occ, request.OccurrenceName!.Trim());
                    occ.UseSimplified = request.UseSimplified!.Value;
                    bool actual = ReadBoolRequired(() => (bool)occ.UseSimplified, "Occurrence.UseSimplified");
                    if (actual != request.UseSimplified.Value)
                        throw new InvalidOperationException($"Occurrence '{occName}'.UseSimplified did not update to {request.UseSimplified.Value} (read back {actual}).");
                    return ReadSimplifiedAssemblyState((object)assy, null, _logger,
                        $"Set occurrence '{occName}' UseSimplified={actual}.");
                }

                default:
                    throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported SimplifiedAssemblyAction '{request.Action}'.");
            }
        }, ct);
    }

    public Task<AssemblyQueryResult> ManageAssemblyQueryAsync(
        ManageAssemblyQueryRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!Enum.IsDefined(request.Action))
            throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported AssemblyQueryAction '{request.Action}'.");
        if (request.Scope.HasValue && !Enum.IsDefined(request.Scope.Value))
            throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported AssemblyQueryScope '{request.Scope.Value}'.");
        if (request.Action != AssemblyQueryAction.List && string.IsNullOrWhiteSpace(request.Name))
            throw new ArgumentException($"Name is required when Action is {request.Action}.", nameof(request));
        if (request.Action == AssemblyQueryAction.Rename && string.IsNullOrWhiteSpace(request.NewName))
            throw new ArgumentException("NewName is required when Action is Rename.", nameof(request));
        if (request.Action == AssemblyQueryAction.AddCriteria && (request.Criteria is null || request.Criteria.Count == 0))
            throw new ArgumentException("Criteria must contain at least one criterion when Action is AddCriteria.", nameof(request));

        if (request.Criteria is not null)
        {
            for (int i = 0; i < request.Criteria.Count; i++)
            {
                AssemblyQueryCriterion c = request.Criteria[i]
                    ?? throw new ArgumentException($"Criteria[{i}] cannot be null.", nameof(request));
                if (!Enum.IsDefined(c.Property))
                    throw new ArgumentOutOfRangeException(nameof(request), $"Criteria[{i}].Property '{c.Property}' is invalid.");
                if (!Enum.IsDefined(c.Condition))
                    throw new ArgumentOutOfRangeException(nameof(request), $"Criteria[{i}].Condition '{c.Condition}' is invalid.");
                if (c.Value is null)
                    throw new ArgumentException($"Criteria[{i}].Value cannot be null.", nameof(request));
                if (c.Property is AssemblyQueryProperty.Custom or AssemblyQueryProperty.CustomOccurrence &&
                    string.IsNullOrWhiteSpace(c.CustomPropertyName))
                    throw new ArgumentException(
                        $"Criteria[{i}].CustomPropertyName is required for property '{c.Property}'.", nameof(request));
            }
        }

        return _session.RunOnStaAsync<AssemblyQueryResult>(() =>
        {
            dynamic assy = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(assy, "ManageAssemblyQuery", AssemblyOnlyDocTypes);
            dynamic coll = assy.Queries;

            switch (request.Action)
            {
                case AssemblyQueryAction.List:
                {
                    var queries = ReadAssemblyQueries((object)coll, _logger);
                    return new AssemblyQueryResult(queries.Count, queries, $"Listed {queries.Count} assembly query(ies).");
                }

                case AssemblyQueryAction.Create:
                {
                    string name = request.Name!.Trim();
                    EnsureQueryNameUnique((object)coll, name, _logger);
                    int before = (int)coll.Count;
                    dynamic? q = coll.Add(name);
                    if (q is null)
                        throw new InvalidOperationException($"Queries.Add('{name}') returned null.");

                    try
                    {
                        ApplyQueryOptions(q, request);
                        if (request.Criteria is { Count: > 0 })
                            AddCriteriaToQuery(q, request.Criteria);
                    }
                    catch
                    {
                        try { coll.Remove(name); }
                        catch (Exception rmEx) { _logger.LogDebug(rmEx, "Rollback Queries.Remove('{Name}') failed.", name); }
                        throw;
                    }

                    int after = (int)coll.Count;
                    if (after <= before)
                        throw new InvalidOperationException($"Queries.Count did not increment ({before} -> {after}).");

                    var queries = ReadAssemblyQueries((object)coll, _logger);
                    int matches = Convert.ToInt32(q.MatchesCount);
                    return new AssemblyQueryResult(queries.Count, queries,
                        $"Created assembly query '{name}' ({matches} match(es), {before} -> {after}).");
                }

                case AssemblyQueryAction.Run:
                {
                    var (_, qObj) = ResolveQueryByNameOrIndex((object)coll, request.Name!.Trim(), _logger);
                    dynamic q = qObj;
                    ApplyQueryOptions(q, request);
                    int matches = Convert.ToInt32(q.MatchesCount);
                    string actualName = ReadQueryName((object)coll, qObj, _logger);
                    var queries = ReadAssemblyQueries((object)coll, _logger);
                    return new AssemblyQueryResult(queries.Count, queries,
                        $"Evaluated assembly query '{actualName}': {matches} match(es).");
                }

                case AssemblyQueryAction.AddCriteria:
                {
                    var (_, qObj) = ResolveQueryByNameOrIndex((object)coll, request.Name!.Trim(), _logger);
                    dynamic q = qObj;
                    int before = Convert.ToInt32(q.CriteriaCount);
                    AddCriteriaToQuery(q, request.Criteria!);
                    int after = Convert.ToInt32(q.CriteriaCount);
                    if (after != before + request.Criteria!.Count)
                        throw new InvalidOperationException(
                            $"Query.CriteriaCount expected {before + request.Criteria!.Count} (from {before}), read back {after}.");
                    string actualName = ReadQueryName((object)coll, qObj, _logger);
                    var queries = ReadAssemblyQueries((object)coll, _logger);
                    return new AssemblyQueryResult(queries.Count, queries,
                        $"Added {request.Criteria!.Count} criterion(ia) to query '{actualName}' ({before} -> {after}).");
                }

                case AssemblyQueryAction.ClearCriteria:
                {
                    var (_, qObj) = ResolveQueryByNameOrIndex((object)coll, request.Name!.Trim(), _logger);
                    dynamic q = qObj;
                    q.RemoveAllCriteria();
                    int after = Convert.ToInt32(q.CriteriaCount);
                    if (after != 0)
                        throw new InvalidOperationException($"RemoveAllCriteria() left {after} criterion(ia).");
                    string actualName = ReadQueryName((object)coll, qObj, _logger);
                    var queries = ReadAssemblyQueries((object)coll, _logger);
                    return new AssemblyQueryResult(queries.Count, queries,
                        $"Cleared all criteria from query '{actualName}'.");
                }

                case AssemblyQueryAction.Rename:
                {
                    var (_, qObj) = ResolveQueryByNameOrIndex((object)coll, request.Name!.Trim(), _logger);
                    string oldName = RequireQueryName((object)coll, qObj, _logger);
                    string newName = request.NewName!.Trim();
                    if (!string.Equals(oldName, newName, StringComparison.OrdinalIgnoreCase))
                        EnsureQueryNameUnique((object)coll, newName, _logger);
                    coll.Rename(oldName, newName);
                    string rbName = RequireQueryName((object)coll, qObj, _logger);
                    if (!string.Equals(rbName, newName, StringComparison.Ordinal))
                        throw new InvalidOperationException($"Queries.Rename('{oldName}', '{newName}') read back '{rbName}'.");
                    var queries = ReadAssemblyQueries((object)coll, _logger);
                    return new AssemblyQueryResult(queries.Count, queries,
                        $"Renamed assembly query '{oldName}' to '{rbName}'.");
                }

                case AssemblyQueryAction.Delete:
                {
                    var (_, qObj) = ResolveQueryByNameOrIndex((object)coll, request.Name!.Trim(), _logger);
                    string actualName = RequireQueryName((object)coll, qObj, _logger);
                    int before = (int)coll.Count;
                    coll.Remove(actualName);
                    int after = (int)coll.Count;
                    if (after >= before)
                        throw new InvalidOperationException($"Queries.Remove('{actualName}') did not decrement Count ({before} -> {after}).");
                    var queries = ReadAssemblyQueries((object)coll, _logger);
                    return new AssemblyQueryResult(queries.Count, queries,
                        $"Deleted assembly query '{actualName}' ({before} -> {after}).");
                }

                default:
                    throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported AssemblyQueryAction '{request.Action}'.");
            }
        }, ct);
    }

    public Task<ItemNumbersResult> ManageItemNumbersAsync(
        ManageItemNumbersRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!Enum.IsDefined(request.Action))
            throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported ItemNumberAction '{request.Action}'.");
        if (request.Mode.HasValue && !Enum.IsDefined(request.Mode.Value))
            throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported ItemNumberMode '{request.Mode.Value}'.");
        if (request.StartNumber.HasValue && request.StartNumber.Value < 1)
            throw new ArgumentOutOfRangeException(nameof(request), "StartNumber must be >= 1.");
        if (request.IncrementBy.HasValue && request.IncrementBy.Value < 1)
            throw new ArgumentOutOfRangeException(nameof(request), "IncrementBy must be >= 1.");
        if (request.Action == ItemNumberAction.CheckInUse && (!request.CheckNumber.HasValue || request.CheckNumber.Value < 1))
            throw new ArgumentOutOfRangeException(nameof(request), "CheckNumber (>= 1) is required when Action is CheckInUse.");

        return _session.RunOnStaAsync<ItemNumbersResult>(() =>
        {
            dynamic assy = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(assy, "ManageItemNumbers", AssemblyOnlyDocTypes);
            dynamic itemNums = assy.ItemNumbers;

            switch (request.Action)
            {
                case ItemNumberAction.Get:
                    return ReadItemNumbersState((object)assy, (object)itemNums, null, _logger, "Read assembly item numbers.");

                case ItemNumberAction.Configure:
                {
                    var (curMode, curExpand, curStart, curInc) = ReadItemNumberPreferences((object)itemNums, _logger);
                    int targetMode = request.Mode.HasValue ? MapItemNumberMode(request.Mode.Value) : curMode;
                    bool targetExpand = request.ExpandWeldmentSubassemblies ?? curExpand;
                    int targetStart = request.StartNumber ?? curStart;
                    int targetInc = request.IncrementBy ?? curInc;

                    itemNums.SetItemNumberPreferences(targetMode, targetExpand, targetStart, targetInc);
                    var (rbMode, rbExpand, rbStart, rbInc) = ReadItemNumberPreferences((object)itemNums, _logger);
                    if (rbMode != targetMode || rbExpand != targetExpand || rbStart != targetStart || rbInc != targetInc)
                        throw new InvalidOperationException(
                            $"SetItemNumberPreferences did not persist (expected mode={targetMode}, expand={targetExpand}, start={targetStart}, inc={targetInc}; got mode={rbMode}, expand={rbExpand}, start={rbStart}, inc={rbInc}).");

                    return ReadItemNumbersState((object)assy, (object)itemNums, null, _logger,
                        $"Configured item numbers (Mode={DescribeItemNumberMode(rbMode)}, Start={rbStart}, Increment={rbInc}, ExpandWeldment={rbExpand}).");
                }

                case ItemNumberAction.Regenerate:
                {
                    itemNums.Regenerate();
                    return ReadItemNumbersState((object)assy, (object)itemNums, null, _logger, "Regenerated assembly item numbers.");
                }

                case ItemNumberAction.RemoveUnused:
                {
                    itemNums.RemoveUnusedItemNumbers();
                    return ReadItemNumbersState((object)assy, (object)itemNums, null, _logger, "Removed unused assembly item numbers.");
                }

                case ItemNumberAction.CheckInUse:
                {
                    int checkNum = request.CheckNumber!.Value;
                    object?[] args = [checkNum, false];
                    ComInterop.InvokeByRef((object)itemNums, "IsInUse", [1], _logger, args);
                    bool inUse = Convert.ToBoolean(args[1]);
                    return ReadItemNumbersState((object)assy, (object)itemNums, inUse, _logger,
                        $"Item number {checkNum} in use: {inUse}.");
                }

                default:
                    throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported ItemNumberAction '{request.Action}'.");
            }
        }, ct);
    }

    public Task<AssemblyCopyResult> ManageAssemblyCopyAsync(
        ManageAssemblyCopyRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!Enum.IsDefined(request.Action))
            throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported AssemblyCopyAction '{request.Action}'.");
        if (!Enum.IsDefined(request.ComponentSelection))
            throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported AssemblyCopyComponentSelection '{request.ComponentSelection}'.");

        if (request.Action == AssemblyCopyAction.Add)
        {
            if (string.IsNullOrWhiteSpace(request.SourceAssemblyPath))
                throw new ArgumentException("SourceAssemblyPath is required when Action is Add.", nameof(request));
            if (request.ComponentSelection is AssemblyCopyComponentSelection.IncludeSpecified or AssemblyCopyComponentSelection.ExcludeSpecified)
                throw new ArgumentException(
                    $"ComponentSelection '{request.ComponentSelection}' is not yet supported without explicit component lists; use IncludeAll or ExcludeAll.",
                    nameof(request));
            if (request.MirrorPlane is not null && string.IsNullOrWhiteSpace(request.MirrorPlane))
                throw new ArgumentException("MirrorPlane cannot be empty or whitespace when provided.", nameof(request));
            string full = Path.GetFullPath(request.SourceAssemblyPath.Trim());
            if (!File.Exists(full))
                throw new FileNotFoundException($"Source assembly file not found: '{full}'.", full);
        }

        if (request.Action is AssemblyCopyAction.Update or AssemblyCopyAction.Freeze or AssemblyCopyAction.Unfreeze
            && string.IsNullOrWhiteSpace(request.CopyName))
        {
            throw new ArgumentException($"CopyName is required when Action is {request.Action}.", nameof(request));
        }

        return _session.RunOnStaAsync<AssemblyCopyResult>(() =>
        {
            dynamic assy = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(assy, "ManageAssemblyCopy", AssemblyOnlyDocTypes);
            dynamic coll = assy.AssemblyCopies;

            switch (request.Action)
            {
                case AssemblyCopyAction.List:
                {
                    var copies = ReadAssemblyCopies((object)coll, _logger);
                    return new AssemblyCopyResult(copies.Count, copies, $"Listed {copies.Count} assembly copy(ies).");
                }

                case AssemblyCopyAction.Add:
                {
                    string full = Path.GetFullPath(request.SourceAssemblyPath!.Trim());
                    int selConst = MapAssemblyCopySelection(request.ComponentSelection);
                    // SE 2026 AssemblyCopies.Count/Item omits mirrored (and multibody) copies; CountEx/ItemEx includes all copies.
                    int before = (int)coll.CountEx;

                    dynamic? created;
                    if (!string.IsNullOrWhiteSpace(request.MirrorPlane))
                    {
                        object mirrorPlaneObj = ResolveAssemblyRefPlane(assy, request.MirrorPlane.Trim(), _logger);
                        created = coll.Add(full, selConst, mirrorPlaneObj, request.IncludeAssemblyFeatures, request.AddNewComponentsOnUpdate);
                    }
                    else
                    {
                        created = coll.Add(full, selConst);
                        if (created is not null)
                        {
                            created.IncludeAssemblyFeatures = request.IncludeAssemblyFeatures;
                            created.AddNewComponentsOnUpdate = request.AddNewComponentsOnUpdate;
                        }
                    }

                    if (created is null)
                        throw new InvalidOperationException($"AssemblyCopies.Add('{full}') returned null.");

                    int after = (int)coll.CountEx;
                    if (after <= before)
                        throw new InvalidOperationException($"AssemblyCopies.CountEx did not increment ({before} -> {after}).");

                    int status = Convert.ToInt32(created.Status);
                    if (status is SeConstants.SeAssemblyCopyStatusFailed
                        or SeConstants.SeAssemblyCopyStatusMirrorPlaneMissing
                        or SeConstants.SeAssemblyCopyStatusCoordinateSystemMissing)
                        throw new InvalidOperationException(
                            $"AssemblyCopies.Add('{full}') reported Status={DescribeAssemblyCopyStatus(status)} ({status}).");

                    if (!string.IsNullOrWhiteSpace(request.MirrorPlane))
                    {
                        int copyType = Convert.ToInt32(created.AssemblyCopyType);
                        if (copyType != SeConstants.SeAssemblyCopyTypeMirror)
                            throw new InvalidOperationException(
                                $"Mirrored AssemblyCopy reported AssemblyCopyType={DescribeAssemblyCopyType(copyType)} ({copyType}) instead of Mirror.");
                    }

                    bool rbInclAf = ReadBoolRequired(() => (bool)created.IncludeAssemblyFeatures, "AssemblyCopy.IncludeAssemblyFeatures");
                    if (rbInclAf != request.IncludeAssemblyFeatures)
                        throw new InvalidOperationException($"AssemblyCopy.IncludeAssemblyFeatures did not persist {request.IncludeAssemblyFeatures} (read back {rbInclAf}).");
                    bool rbAddNew = ReadBoolRequired(() => (bool)created.AddNewComponentsOnUpdate, "AssemblyCopy.AddNewComponentsOnUpdate");
                    if (rbAddNew != request.AddNewComponentsOnUpdate)
                        throw new InvalidOperationException($"AssemblyCopy.AddNewComponentsOnUpdate did not persist {request.AddNewComponentsOnUpdate} (read back {rbAddNew}).");

                    string name = ComInterop.TryGetName(created, "AssemblyCopy");
                    var copies = ReadAssemblyCopies((object)coll, _logger);
                    return new AssemblyCopyResult(copies.Count, copies,
                        $"Added assembly copy '{name}' from '{Path.GetFileName(full)}' (Status={DescribeAssemblyCopyStatus(status)}, {before} -> {after}).");
                }

                case AssemblyCopyAction.Update:
                {
                    var (_, copyObj) = ResolveAssemblyCopyByNameOrIndex((object)coll, request.CopyName!.Trim(), _logger);
                    dynamic copy = copyObj;
                    string name = ComInterop.TryGetName(copy, request.CopyName!.Trim());
                    copy.Update();
                    int status = Convert.ToInt32(copy.Status);
                    if (status is SeConstants.SeAssemblyCopyStatusFailed
                        or SeConstants.SeAssemblyCopyStatusMirrorPlaneMissing
                        or SeConstants.SeAssemblyCopyStatusCoordinateSystemMissing)
                        throw new InvalidOperationException(
                            $"AssemblyCopy '{name}'.Update() reported Status={DescribeAssemblyCopyStatus(status)} ({status}).");
                    var copies = ReadAssemblyCopies((object)coll, _logger);
                    return new AssemblyCopyResult(copies.Count, copies,
                        $"Updated assembly copy '{name}' (Status={DescribeAssemblyCopyStatus(status)}).");
                }

                case AssemblyCopyAction.Freeze:
                case AssemblyCopyAction.Unfreeze:
                {
                    var (_, copyObj) = ResolveAssemblyCopyByNameOrIndex((object)coll, request.CopyName!.Trim(), _logger);
                    dynamic copy = copyObj;
                    string name = ComInterop.TryGetName(copy, request.CopyName!.Trim());
                    bool target = request.Action == AssemblyCopyAction.Freeze;
                    copy.IsFrozen = target;
                    bool actual = ReadBoolRequired(() => (bool)copy.IsFrozen, "AssemblyCopy.IsFrozen");
                    if (actual != target)
                        throw new InvalidOperationException($"AssemblyCopy '{name}'.IsFrozen did not update to {target} (read back {actual}).");
                    var copies = ReadAssemblyCopies((object)coll, _logger);
                    return new AssemblyCopyResult(copies.Count, copies,
                        $"Set assembly copy '{name}' IsFrozen={actual}.");
                }

                default:
                    throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported AssemblyCopyAction '{request.Action}'.");
            }
        }, ct);
    }

    // --- Private Helpers ---

    private static void TryDoIdle(dynamic app, ILogger logger, string context)
    {
        try { app.DoIdle(); }
        catch (Exception ex) { logger.LogDebug(ex, "app.DoIdle() threw during {Context}.", context); }
    }

    private static (int Index, object Item) ResolveNamedOrIndexedItem(
        object collectionObj,
        string nameOrIndex,
        string label,
        ILogger logger)
    {
        dynamic coll = collectionObj;
        int count = (int)coll.Count;
        if (count == 0)
            throw new InvalidOperationException($"No {label} entries exist in the active document.");

        string trimmed = nameOrIndex.Trim();
        if (int.TryParse(trimmed, out int idx))
        {
            if (idx < 1 || idx > count)
                throw new ArgumentOutOfRangeException(nameof(nameOrIndex), $"{label} index {idx} is out of range (1..{count}).");
            return (idx, (object)coll.Item(idx));
        }

        var available = new List<string>(count);
        var matches = new List<(int Index, object Item)>();
        for (int i = 1; i <= count; i++)
        {
            dynamic item = coll.Item(i);
            string n = ComInterop.TryGetName(item, $"{label}_{i}");
            available.Add($"{i}:{n}");
            if (string.Equals(n, trimmed, StringComparison.OrdinalIgnoreCase))
                matches.Add((i, (object)item));
        }

        if (matches.Count == 1) return matches[0];
        if (matches.Count > 1)
            throw new InvalidOperationException($"Multiple {label} items matched '{trimmed}'. Specify a 1-based index from: [{string.Join(", ", available)}].");

        logger.LogDebug("{Label} '{Name}' not found among [{Available}].", label, trimmed, string.Join(", ", available));
        throw new InvalidOperationException($"{label} '{trimmed}' not found. Available: [{string.Join(", ", available)}].");
    }

    private static object[] ResolveOccurrenceList(dynamic assy, IReadOnlyList<string> occurrenceNames)
    {
        var result = new object[occurrenceNames.Count];
        for (int i = 0; i < occurrenceNames.Count; i++)
            result[i] = (object)ReferenceResolver.FindOccurrence(assy, occurrenceNames[i].Trim());
        return result;
    }

    private static string RequireComName(object comObj, string label)
    {
        string name = ComInterop.SanitizeBstr((object?)((dynamic)comObj).Name);
        if (string.IsNullOrWhiteSpace(name))
            throw new InvalidOperationException($"Could not read a non-empty Name for {label}.");
        return name;
    }

    private static object ResolveAssemblyRefPlane(dynamic assy, string planeSpec, ILogger logger)
    {
        if (planeSpec.StartsWith("Datum:", StringComparison.OrdinalIgnoreCase))
        {
            string key = planeSpec["Datum:".Length..].Trim();
            if (string.IsNullOrWhiteSpace(key))
                throw new ArgumentException("Datum plane specification cannot be empty after 'Datum:'.", nameof(planeSpec));
            var (_, planeObj) = ResolveNamedOrIndexedItem((object)assy.AsmRefPlanes, key, "AsmRefPlane", logger);
            return planeObj;
        }

        StandardPlane std = planeSpec.ToLowerInvariant() switch
        {
            "topxy" or "xy" or "top" => StandardPlane.TopXY,
            "rightyz" or "yz" or "right" => StandardPlane.RightYZ,
            "frontxz" or "xz" or "front" => StandardPlane.FrontXZ,
            _ => throw new ArgumentException(
                $"Unsupported assembly mirror plane '{planeSpec}'. Expected TopXY, FrontXZ, RightYZ, or Datum:<name-or-index>.",
                nameof(planeSpec))
        };

        return (object)assy.AsmRefPlanes.Item((int)std);
    }

    // --- Adjustable Occurrence helpers ---

    private static void ApplyAdjustableOccurrenceMappings(
        object assyObj,
        object adjPartObj,
        object occDocObj,
        string occName,
        IReadOnlyList<AdjustableOccurrenceMappingEntry> mappings,
        ILogger logger)
    {
        dynamic occDoc = occDocObj;
        dynamic adjDef = occDoc.AdjustableDefinition;

        // Read part's adjustable variable definitions.
        object?[] defArgs = [0, ComInterop.EmptyDispatchArray, Array.Empty<string>()];
        ComInterop.InvokeByRef((object)adjDef, "GetAdjustables", [0, 1, 2], logger, defArgs);
        int defCount = Convert.ToInt32(defArgs[0]);
        var defVars = ExtractComObjectList(defArgs[1]);
        if (defCount == 0 || defVars.Count == 0)
            throw new InvalidOperationException($"Part document for '{occName}' has no adjustable variables defined.");

        var partVarLookup = new List<(object Var, string Name, string DisplayName, int? UnitsType)>(defVars.Count);
        foreach (object pv in defVars)
        {
            var (vn, vdn, units) = ReadVariableIdentity(pv, logger);
            partVarLookup.Add((pv, vn, vdn, units));
        }

        // Resolve requested mappings to mixed VT_DISPATCH (part vars) + VT_VARIANT (asm Variable or SI double).
        var partVarObjs = new object[mappings.Count];
        var asmVarValues = new object[mappings.Count];
        var seenResolved = new HashSet<object>();
        for (int i = 0; i < mappings.Count; i++)
        {
            var entry = mappings[i];
            string key = entry.PartVariableName.Trim();
            var match = partVarLookup.FirstOrDefault(p =>
                string.Equals(p.Name, key, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(p.DisplayName, key, StringComparison.OrdinalIgnoreCase));
            if (match.Var is null)
            {
                string avail = string.Join(", ", partVarLookup.Select(p => string.IsNullOrWhiteSpace(p.DisplayName) ? p.Name : p.DisplayName));
                throw new InvalidOperationException(
                    $"Part variable '{key}' is not defined as adjustable on '{occName}'. Available: [{avail}].");
            }
            if (!seenResolved.Add(match.Var))
                throw new ArgumentException($"Duplicate adjustable part variable '{key}' resolved to the same variable object.", nameof(mappings));

            partVarObjs[i] = match.Var;
            if (!string.IsNullOrWhiteSpace(entry.AssemblyVariableName))
            {
                asmVarValues[i] = ResolveAssemblyVariable(assyObj, entry.AssemblyVariableName.Trim(), logger);
            }
            else
            {
                if (!match.UnitsType.HasValue)
                    throw new InvalidOperationException(
                        $"Cannot apply numeric override to variable '{key}' on '{occName}' because its UnitsType could not be read from Solid Edge.");
                asmVarValues[i] = DisplayToSiValue(entry.Value!.Value, match.UnitsType.Value);
            }
        }

        // Verified SE 2026 COM invariant: PartVariables = SAFEARRAY(VT_DISPATCH), AsmVariables = SAFEARRAY(VT_VARIANT).
        object?[] saArgs = [mappings.Count, ComInterop.ToDispatchArray(partVarObjs), asmVarValues];
        ComInterop.InvokeByRef(adjPartObj, "SetAdjustables", [1, 2], logger, saArgs);
    }

    private static object ResolveAssemblyVariable(object assyObj, string varName, ILogger logger)
    {
        dynamic assy = assyObj;
        dynamic vl = assy.Variables.Query("*", SeConstants.SeVariableNameByBoth, SeConstants.SeVariableVarTypeBoth, false);
        int count = (int)vl.Count;
        var available = new List<string>(count);
        for (int i = 1; i <= count; i++)
        {
            dynamic v = vl.Item(i);
            var (n, dn, _) = ReadVariableIdentity((object)v, logger);
            string label = string.IsNullOrWhiteSpace(dn) ? n : dn;
            if (!string.IsNullOrWhiteSpace(label)) available.Add(label);
            if (string.Equals(n, varName, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(dn, varName, StringComparison.OrdinalIgnoreCase))
            {
                return (object)v;
            }
        }
        throw new InvalidOperationException(
            $"Assembly variable '{varName}' not found. Available: [{string.Join(", ", available.Take(20))}].");
    }

    private static AdjustableOccurrenceResult ReadAdjustableOccurrenceState(
        object occObj,
        object occDocObj,
        string occName,
        ILogger logger,
        string message,
        bool throwOnError = false)
    {
        dynamic occ = occObj;
        dynamic occDoc = occDocObj;
        bool isAdj = throwOnError
            ? ReadBoolRequired(() => (bool)occ.IsAdjustablePart, "Occurrence.IsAdjustablePart")
            : ReadBoolSafe(() => (bool)occ.IsAdjustablePart, logger, "Occurrence.IsAdjustablePart");
        bool hasBodyOverride = ReadBoolSafe(() => (bool)occ.HasBodyOverride, logger, "Occurrence.HasBodyOverride");
        double? bodyVolMm3 = null;
        if (hasBodyOverride)
        {
            try
            {
                object? body = (object?)occ.Body;
                if (body is not null)
                    bodyVolMm3 = Math.Round(Convert.ToDouble(((dynamic)body).Volume) * 1e9, 4);
            }
            catch (Exception ex) { logger.LogDebug(ex, "Could not read overridden Body.Volume on '{Name}'.", occName); }
        }

        bool adjustToFit = false;
        var mappings = new List<AdjustableOccurrenceMappingInfo>();
        if (isAdj)
        {
            try
            {
                dynamic adjPart = occ.GetAdjustablePart();
                adjustToFit = throwOnError
                    ? ReadBoolRequired(() => (bool)adjPart.AdjustToFit, "AdjustablePart.AdjustToFit")
                    : ReadBoolSafe(() => (bool)adjPart.AdjustToFit, logger, "AdjustablePart.AdjustToFit");

                dynamic adjDef = occDoc.AdjustableDefinition;
                object?[] defArgs = [0, ComInterop.EmptyDispatchArray, Array.Empty<string>()];
                ComInterop.InvokeByRef((object)adjDef, "GetAdjustables", [0, 1, 2], logger, defArgs);
                int defCount = Convert.ToInt32(defArgs[0]);
                var defVars = ExtractComObjectList(defArgs[1]);

                if (defCount > 0 && defVars.Count == defCount)
                {
                    // Verified SE 2026 COM invariant: GetAdjustables requires the part definition's
                    // PartVariables array as input; NullDispatch throws E_POINTER and 0 throws E_INVALIDARG.
                    object?[] gaArgs = [defCount, ComInterop.ToDispatchArray(defVars.ToArray()), new object[defCount]];
                    ComInterop.InvokeByRef((object)adjPart, "GetAdjustables", [1, 2], logger, gaArgs);
                    var asmArr = gaArgs[2] as Array;

                    for (int i = 0; i < defCount; i++)
                    {
                        var (vn, vdn, units) = ReadVariableIdentity(defVars[i], logger);
                        string? asmVarName = null;
                        double? val = null;
                        object? rawTarget = asmArr is not null && i < asmArr.Length ? asmArr.GetValue(i) : null;
#pragma warning disable CA1416 // Solid Edge COM automation is Windows-only
                        if (rawTarget is DispatchWrapper dw)
                            rawTarget = dw.WrappedObject;
                        else if (rawTarget is UnknownWrapper uw)
                            rawTarget = uw.WrappedObject;
#pragma warning restore CA1416
                        if (rawTarget is double d)
                        {
                            val = SiToDisplayValue(d, units);
                        }
                        else if (rawTarget is not null && Marshal.IsComObject(rawTarget))
                        {
                            var (an, adn, _) = ReadVariableIdentity(rawTarget, logger);
                            asmVarName = string.IsNullOrWhiteSpace(adn) ? an : adn;
                            try
                            {
                                double rawVal = Convert.ToDouble(((dynamic)rawTarget).Value);
                                val = SiToDisplayValue(rawVal, units);
                            }
                            catch (Exception ex) { logger.LogDebug(ex, "Could not read mapped assembly variable value for '{Name}'.", asmVarName); }
                        }

                        mappings.Add(new AdjustableOccurrenceMappingInfo(vn, vdn, asmVarName, val, DescribeUnitType(units)));
                    }
                }
            }
            catch (Exception ex)
            {
                if (throwOnError) throw;
                logger.LogDebug(ex, "Could not read AdjustablePart mappings for '{Name}'.", occName);
            }
        }

        return new AdjustableOccurrenceResult(occName, isAdj, adjustToFit, hasBodyOverride, bodyVolMm3, mappings, message);
    }

    // --- FastenerSystems helpers ---

    private static List<FastenerSystemInfo> ReadFastenerSystems(object collObj, ILogger logger)
    {
        dynamic coll = collObj;
        int count = (int)coll.Count;
        var list = new List<FastenerSystemInfo>(count);
        for (int i = 1; i <= count; i++)
        {
            dynamic fs = coll.Item(i);
            string name = ComInterop.TryGetName(fs, $"FastenerSystem_{i}");
            bool vis = ReadBoolSafe(() => (bool)fs.Visible, logger, "FastenerSystem.Visible");
            bool hasSupp = ReadBoolSafe(() => (bool)fs.HasSuppressionVariable(), logger, "FastenerSystem.HasSuppressionVariable");
            var compNames = new List<string>();
            try
            {
                object?[] cArgs = [0, ComInterop.EmptyDispatchArray];
                ComInterop.InvokeByRef((object)fs, "GetComponents", [0, 1], logger, cArgs);
                foreach (object c in ExtractComObjectList(cArgs[1]))
                    compNames.Add(ComInterop.TryGetName((dynamic)c, "Occurrence"));
            }
            catch (Exception ex) { logger.LogDebug(ex, "Could not read GetComponents for FastenerSystem '{Name}'.", name); }

            list.Add(new FastenerSystemInfo(i, name, vis, hasSupp, compNames.Count, compNames));
        }
        return list;
    }

    // --- VirtualComponent helpers ---

    private static List<VirtualComponentInfo> ReadVirtualComponents(object collObj, ILogger logger)
    {
        dynamic coll = collObj;
        int count = (int)coll.Count;
        var list = new List<VirtualComponentInfo>(count);
        for (int i = 1; i <= count; i++)
        {
            dynamic vco = coll.Item(i);
            string name = ComInterop.TryGetName(vco, $"VirtualComponent_{i}");
            bool isPositioned = ReadBoolSafe(() => (bool)vco.IsPositioned, logger, "VirtualComponentOccurrence.IsPositioned");
            bool isPreDefined = ReadBoolSafe(() => (bool)vco.IsPreDefined, logger, "VirtualComponentOccurrence.IsPreDefined");
            bool isVisible = ReadBoolSafe(() => (bool)vco.IsVisible(), logger, "VirtualComponentOccurrence.IsVisible");

            double? oxMm = null, oyMm = null;
            try
            {
                object?[] oArgs = [0.0, 0.0];
                ComInterop.InvokeByRef((object)vco, "GetOrigin", [0, 1], logger, oArgs);
                oxMm = Math.Round(SeConstants.MToMm(Convert.ToDouble(oArgs[0])), 4);
                oyMm = Math.Round(SeConstants.MToMm(Convert.ToDouble(oArgs[1])), 4);
            }
            catch (Exception ex) { logger.LogDebug(ex, "GetOrigin unavailable for virtual component '{Name}'.", name); }

            double angleDeg = 0;
            try { angleDeg = Math.Round(SeConstants.RadToDeg(Convert.ToDouble(vco.Angle)), 4); }
            catch (Exception ex) { logger.LogDebug(ex, "Could not read Angle for virtual component '{Name}'.", name); }

            string vcType = "Unknown";
            string publishPath = "";
            string templateName = "";
            try
            {
                dynamic vc = vco.VirtualComponent;
                vcType = DescribeVirtualComponentType(Convert.ToInt32(vc.VirtualComponentType));
                publishPath = ComInterop.SanitizeBstr((object?)vc.PublishPath);
                templateName = ComInterop.SanitizeBstr((object?)vc.TemplateName);
            }
            catch (Exception ex) { logger.LogDebug(ex, "Could not read VirtualComponent metadata for '{Name}'.", name); }

            list.Add(new VirtualComponentInfo(i, name, vcType, isPositioned, isPreDefined, isVisible, oxMm, oyMm, angleDeg, publishPath, templateName));
        }
        return list;
    }

    // --- InternalComponent helpers ---

    private static List<InternalComponentInfo> ReadInternalComponents(object collObj, ILogger logger)
    {
        dynamic coll = collObj;
        int count = (int)coll.Count;
        var list = new List<InternalComponentInfo>(count);
        for (int i = 1; i <= count; i++)
        {
            dynamic ic = coll.Item(i);
            string name = ComInterop.TryGetName(ic, $"InternalComponent_{i}");
            string typeStr = "Unknown";
            try { typeStr = DescribeInternalComponentType(Convert.ToInt32(ComInterop.Invoke((object)ic, "GetType", logger))); }
            catch (Exception ex) { logger.LogDebug(ex, "Could not invoke COM InternalComponent.GetType() for '{Name}'.", name); }
            bool active = ReadBoolSafe(() => (bool)ic.IsActive(), logger, "InternalComponent.IsActive");
            int modelCount = 0;
            try { modelCount = (int)ic.Models.Count; }
            catch (Exception ex) { logger.LogDebug(ex, "Could not read InternalComponent.Models.Count for '{Name}'.", name); }

            string? matName = null;
            try
            {
                object?[] mArgs = [""];
                ComInterop.InvokeByRef((object)ic, "GetCurrentMaterialName", [0], logger, mArgs);
                string s = ComInterop.SanitizeBstr(mArgs[0]);
                matName = string.IsNullOrWhiteSpace(s) ? null : s;
            }
            catch (Exception ex) { logger.LogDebug(ex, "Could not read material name for InternalComponent '{Name}'.", name); }

            string? gageName = null;
            try
            {
                object?[] gArgs = [""];
                ComInterop.InvokeByRef((object)ic, "GetCurrentGageName", [0], logger, gArgs);
                string s = ComInterop.SanitizeBstr(gArgs[0]);
                gageName = string.IsNullOrWhiteSpace(s) ? null : s;
            }
            catch (Exception ex) { logger.LogDebug(ex, "Could not read gage name for InternalComponent '{Name}'.", name); }

            list.Add(new InternalComponentInfo(i, name, typeStr, active, modelCount, matName, gageName));
        }
        return list;
    }

    // --- Zones helpers ---

    private static string RequireQueryName(object queriesCollObj, object queryObj, ILogger logger)
    {
        string name = ReadQueryName(queriesCollObj, queryObj, logger);
        if (string.IsNullOrWhiteSpace(name))
            throw new InvalidOperationException("Could not read a non-empty Name from Queries.QueryName[query].");
        return name;
    }

    private static void EnsureZoneNameUnique(object collObj, string name)
    {
        dynamic coll = collObj;
        int count = (int)coll.Count;
        for (int i = 1; i <= count; i++)
        {
            string existing = RequireComName((object)coll.Item(i), "Zone");
            if (string.Equals(existing, name, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"Assembly zone '{name}' already exists.");
        }
    }

    private static void VerifyZonePoints(
        object zoneObj,
        string name,
        double minXMm, double minYMm, double minZMm,
        double maxXMm, double maxYMm, double maxZMm,
        ILogger logger)
    {
        object?[] gpArgs = [0.0, 0.0, 0.0, 0.0, 0.0, 0.0];
        ComInterop.InvokeByRef(zoneObj, "GetPoints", [0, 1, 2, 3, 4, 5], logger, gpArgs);
        double[] rb = Array.ConvertAll(gpArgs, static o => SeConstants.MToMm(Convert.ToDouble(o)));
        double[] expected = [minXMm, minYMm, minZMm, maxXMm, maxYMm, maxZMm];
        for (int i = 0; i < 6; i++)
        {
            if (Math.Abs(rb[i] - expected[i]) > 0.05)
                throw new InvalidOperationException(
                    $"Zone '{name}' bounding box did not persist: expected ({minXMm:F2},{minYMm:F2},{minZMm:F2})..({maxXMm:F2},{maxYMm:F2},{maxZMm:F2}) mm, read back ({rb[0]:F2},{rb[1]:F2},{rb[2]:F2})..({rb[3]:F2},{rb[4]:F2},{rb[5]:F2}) mm.");
        }
    }

    private static List<AssemblyZoneInfo> ReadAssemblyZones(object collObj, ILogger logger)
    {
        dynamic coll = collObj;
        int count = (int)coll.Count;
        var list = new List<AssemblyZoneInfo>(count);
        for (int i = 1; i <= count; i++)
        {
            dynamic z = coll.Item(i);
            string name = ComInterop.TryGetName(z, $"Zone_{i}");
            bool overlap = ReadBoolSafe(() => (bool)z.Overlap, logger, "Zone.Overlap");
            bool vis = ReadBoolSafe(() => (bool)z.IsVisible(), logger, "Zone.IsVisible");
            object?[] gpArgs = [0.0, 0.0, 0.0, 0.0, 0.0, 0.0];
            ComInterop.InvokeByRef((object)z, "GetPoints", [0, 1, 2, 3, 4, 5], logger, gpArgs);
            var minPt = new Point3D(
                Math.Round(SeConstants.MToMm(Convert.ToDouble(gpArgs[0])), 4),
                Math.Round(SeConstants.MToMm(Convert.ToDouble(gpArgs[1])), 4),
                Math.Round(SeConstants.MToMm(Convert.ToDouble(gpArgs[2])), 4));
            var maxPt = new Point3D(
                Math.Round(SeConstants.MToMm(Convert.ToDouble(gpArgs[3])), 4),
                Math.Round(SeConstants.MToMm(Convert.ToDouble(gpArgs[4])), 4),
                Math.Round(SeConstants.MToMm(Convert.ToDouble(gpArgs[5])), 4));
            list.Add(new AssemblyZoneInfo(i, name, overlap, vis, minPt, maxPt));
        }
        return list;
    }

    // --- AssemblyGroups helpers ---

    private static List<object> ReadGroupComponentObjects(object grpObj, ILogger logger)
    {
        object?[] gcArgs = [ComInterop.EmptyDispatchArray];
        ComInterop.InvokeByRef(grpObj, "GetComponents", [0], logger, gcArgs);
        return ExtractComObjectList(gcArgs[0]);
    }

    private static List<AssemblyGroupInfo> ReadAssemblyGroups(object collObj, ILogger logger)
    {
        dynamic coll = collObj;
        int count = (int)coll.Count;
        var list = new List<AssemblyGroupInfo>(count);
        for (int i = 1; i <= count; i++)
        {
            dynamic grp = coll.Item(i);
            string name = ComInterop.TryGetName(grp, $"AssemblyGroup_{i}");
            int numComp = Convert.ToInt32(grp.NumComponents);
            bool packed = ReadBoolSafe(() => (bool)grp.Packed(), logger, "AssemblyGroup.Packed");
            var names = new List<string>(numComp);
            try
            {
                foreach (object mObj in ReadGroupComponentObjects((object)grp, logger))
                    names.Add(ComInterop.TryGetName((dynamic)mObj, "Occurrence"));
            }
            catch (Exception ex) { logger.LogDebug(ex, "Could not read GetComponents for AssemblyGroup '{Name}'.", name); }
            list.Add(new AssemblyGroupInfo(i, name, numComp, packed, names));
        }
        return list;
    }

    // --- SimplifiedAssemblies helpers ---

    private static SimplifiedAssemblyResult ReadSimplifiedAssemblyState(
        object assyObj,
        string? savedPath,
        ILogger logger,
        string message)
    {
        dynamic assy = assyObj;
        dynamic coll = assy.SimplifiedAssemblies;
        int count = (int)coll.Count;
        var items = new List<SimplifiedAssemblyInfo>(count);
        for (int i = 1; i <= count; i++)
        {
            dynamic sa = coll.Item(i);
            string typeStr = DescribeSimplifiedAssemblyMode(Convert.ToInt32(sa.SimplificationType));
            bool active = ReadBoolSafe(() => (bool)sa.ActivateSimplifiedAssembly, logger, "SimplifiedAssembly.ActivateSimplifiedAssembly");
            items.Add(new SimplifiedAssemblyInfo(i, typeStr, active));
        }

        bool isSimp = ReadBoolSafe(() => (bool)assy.IsAssemblySimplified, logger, "AssemblyDocument.IsAssemblySimplified");
        bool isSimpState = ReadBoolSafe(() => (bool)assy.IsSimplifyStateActive, logger, "AssemblyDocument.IsSimplifyStateActive");
        bool activateSimp = ReadBoolSafe(() => (bool)assy.ActivateSimplifiedAssembly, logger, "AssemblyDocument.ActivateSimplifiedAssembly");

        return new SimplifiedAssemblyResult(count, isSimp, isSimpState, activateSimp, items, savedPath, message);
    }

    // --- Queries helpers ---

    private static string ReadQueryName(object queriesCollObj, object queryObj, ILogger logger)
    {
        try
        {
            object? raw = queriesCollObj.GetType().InvokeMember(
                "QueryName", BindingFlags.GetProperty, null, queriesCollObj, [queryObj]);
            return ComInterop.SanitizeBstr(raw);
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Could not read Queries.QueryName[query].");
            return "";
        }
    }

    private static void EnsureQueryNameUnique(object queriesCollObj, string name, ILogger logger)
    {
        dynamic coll = queriesCollObj;
        int count = (int)coll.Count;
        for (int i = 1; i <= count; i++)
        {
            string existing = RequireQueryName(queriesCollObj, (object)coll.Item(i), logger);
            if (string.Equals(existing, name, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"Assembly query '{name}' already exists.");
        }
    }

    private static (int Index, object Query) ResolveQueryByNameOrIndex(object queriesCollObj, string nameOrIndex, ILogger logger)
    {
        dynamic coll = queriesCollObj;
        int count = (int)coll.Count;
        if (count == 0)
            throw new InvalidOperationException("No assembly queries exist in the active document.");

        string trimmed = nameOrIndex.Trim();
        if (int.TryParse(trimmed, out int idx))
        {
            if (idx < 1 || idx > count)
                throw new ArgumentOutOfRangeException(nameof(nameOrIndex), $"Query index {idx} is out of range (1..{count}).");
            return (idx, (object)coll.Item(idx));
        }

        var available = new List<string>(count);
        for (int i = 1; i <= count; i++)
        {
            object qObj = (object)coll.Item(i);
            string n = ReadQueryName(queriesCollObj, qObj, logger);
            available.Add($"{i}:{n}");
            if (string.Equals(n, trimmed, StringComparison.OrdinalIgnoreCase))
                return (i, qObj);
        }
        throw new InvalidOperationException($"Assembly query '{trimmed}' not found. Available: [{string.Join(", ", available)}].");
    }

    private static void ApplyQueryOptions(dynamic q, ManageAssemblyQueryRequest request)
    {
        if (request.Scope.HasValue)
            q.Scope = MapQueryScope(request.Scope.Value);
        if (request.SearchSubassemblies.HasValue)
            q.SearchSubassemblies = request.SearchSubassemblies.Value;
        if (request.LoadSubassemblies.HasValue)
            q.LoadSubassemblies = request.LoadSubassemblies.Value;
    }

    private static void AddCriteriaToQuery(dynamic q, IReadOnlyList<AssemblyQueryCriterion> criteria)
    {
        foreach (var c in criteria)
            q.AddCriteria(MapQueryProperty(c.Property), c.CustomPropertyName ?? "", MapQueryCondition(c.Condition), c.Value);
    }

    private static List<AssemblyQueryInfo> ReadAssemblyQueries(object queriesCollObj, ILogger logger)
    {
        dynamic coll = queriesCollObj;
        int count = (int)coll.Count;
        var list = new List<AssemblyQueryInfo>(count);
        for (int i = 1; i <= count; i++)
        {
            object qObj = (object)coll.Item(i);
            dynamic q = qObj;
            string name = ReadQueryName(queriesCollObj, qObj, logger);
            string scope = DescribeQueryScope(Convert.ToInt32(q.Scope));
            bool searchSub = ReadBoolSafe(() => (bool)q.SearchSubassemblies, logger, "Query.SearchSubassemblies");
            bool loadSub = ReadBoolSafe(() => (bool)q.LoadSubassemblies, logger, "Query.LoadSubassemblies");
            int critCount = Convert.ToInt32(q.CriteriaCount);
            int matches = Convert.ToInt32(q.MatchesCount);
            list.Add(new AssemblyQueryInfo(i, name, scope, searchSub, loadSub, critCount, matches));
        }
        return list;
    }

    // --- ItemNumbers helpers ---

    private static (int Mode, bool ExpandWeldment, int StartNumber, int IncrementBy) ReadItemNumberPreferences(
        object itemNumsObj,
        ILogger logger)
    {
        object?[] args = [0, false, 0, 0];
        ComInterop.InvokeByRef(itemNumsObj, "GetItemNumberPreferences", [0, 1, 2, 3], logger, args);
        return (
            Convert.ToInt32(args[0]),
            Convert.ToBoolean(args[1]),
            Convert.ToInt32(args[2]),
            Convert.ToInt32(args[3]));
    }

    private static ItemNumbersResult ReadItemNumbersState(
        object assyObj,
        object itemNumsObj,
        bool? checkedInUse,
        ILogger logger,
        string message)
    {
        dynamic assy = assyObj;
        dynamic itemNums = itemNumsObj;
        var (mode, expand, start, inc) = ReadItemNumberPreferences(itemNumsObj, logger);
        int nextAvail = Convert.ToInt32(itemNums.NextAvailableItemNumber);

        int occCount = (int)assy.Occurrences.Count;
        var occItems = new List<OccurrenceItemNumberInfo>(occCount);
        for (int i = 1; i <= occCount; i++)
        {
            dynamic occ = assy.Occurrences.Item(i);
            string name = ComInterop.TryGetName(occ, $"Occurrence_{i}");
            int num = 0;
            try { num = Convert.ToInt32(occ.ItemNumber); }
            catch (Exception ex) { logger.LogDebug(ex, "Could not read ItemNumber for occurrence '{Name}'.", name); }
            occItems.Add(new OccurrenceItemNumberInfo(i, name, num));
        }

        return new ItemNumbersResult(DescribeItemNumberMode(mode), expand, start, inc, nextAvail, checkedInUse, occItems, message);
    }

    // --- AssemblyCopies helpers ---

    private static (int Index, object Item) ResolveAssemblyCopyByNameOrIndex(
        object collObj,
        string nameOrIndex,
        ILogger logger)
    {
        dynamic coll = collObj;
        int count = (int)coll.CountEx;
        if (count == 0)
            throw new InvalidOperationException("No AssemblyCopy entries exist in the active document.");

        string trimmed = nameOrIndex.Trim();
        if (int.TryParse(trimmed, out int idx))
        {
            if (idx < 1 || idx > count)
                throw new ArgumentOutOfRangeException(nameof(nameOrIndex), $"AssemblyCopy index {idx} is out of range (1..{count}).");
            return (idx, (object)coll.ItemEx(idx));
        }

        var available = new List<string>(count);
        var matches = new List<(int Index, object Item)>();
        for (int i = 1; i <= count; i++)
        {
            dynamic item = coll.ItemEx(i);
            string n = ComInterop.TryGetName(item, $"AssemblyCopy_{i}");
            available.Add($"{i}:{n}");
            if (string.Equals(n, trimmed, StringComparison.OrdinalIgnoreCase))
                matches.Add((i, (object)item));
        }

        if (matches.Count == 1) return matches[0];
        if (matches.Count > 1)
            throw new InvalidOperationException($"Multiple AssemblyCopy items matched '{trimmed}'. Specify a 1-based index from: [{string.Join(", ", available)}].");

        logger.LogDebug("AssemblyCopy '{Name}' not found among [{Available}].", trimmed, string.Join(", ", available));
        throw new InvalidOperationException($"AssemblyCopy '{trimmed}' not found. Available: [{string.Join(", ", available)}].");
    }

    private static List<AssemblyCopyInfo> ReadAssemblyCopies(object collObj, ILogger logger)
    {
        dynamic coll = collObj;
        int count = (int)coll.CountEx;
        var list = new List<AssemblyCopyInfo>(count);
        for (int i = 1; i <= count; i++)
        {
            dynamic copy = coll.ItemEx(i);
            string name = ComInterop.TryGetName(copy, $"AssemblyCopy_{i}");
            string source = ComInterop.SanitizeBstr((object?)copy.SourceFilename);
            string copyType = DescribeAssemblyCopyType(Convert.ToInt32(copy.AssemblyCopyType));
            string status = DescribeAssemblyCopyStatus(Convert.ToInt32(copy.Status));
            bool frozen = ReadBoolSafe(() => (bool)copy.IsFrozen, logger, "AssemblyCopy.IsFrozen");
            bool ood = ReadBoolSafe(() => (bool)copy.IsOutOfDate, logger, "AssemblyCopy.IsOutOfDate");
            bool inclAf = ReadBoolSafe(() => (bool)copy.IncludeAssemblyFeatures, logger, "AssemblyCopy.IncludeAssemblyFeatures");
            bool addNew = ReadBoolSafe(() => (bool)copy.AddNewComponentsOnUpdate, logger, "AssemblyCopy.AddNewComponentsOnUpdate");

            int inCount = 0, outCount = 0;
            try
            {
                object?[] gdArgs = [ComInterop.EmptyDispatchArray, ComInterop.EmptyDispatchArray];
                ComInterop.InvokeByRef((object)copy, "GetDefinition", [0, 1], logger, gdArgs);
                inCount = (gdArgs[0] as Array)?.Length ?? 0;
                outCount = (gdArgs[1] as Array)?.Length ?? 0;
            }
            catch (Exception ex) { logger.LogDebug(ex, "Could not read GetDefinition for AssemblyCopy '{Name}'.", name); }

            list.Add(new AssemblyCopyInfo(i, name, source, copyType, status, frozen, ood, inclAf, addNew, inCount, outCount));
        }
        return list;
    }

    // --- Shared Enum Mappers & COM Array Unwrappers ---

    private static List<object> ExtractComObjectList(object? rawArray)
    {
        var list = new List<object>();
        if (rawArray is not Array arr) return list;
#pragma warning disable CA1416 // Solid Edge COM automation is Windows-only
        foreach (object? item in arr)
        {
            if (item is DispatchWrapper dw)
            {
                if (dw.WrappedObject is not null) list.Add(dw.WrappedObject);
            }
            else if (item is UnknownWrapper uw)
            {
                if (uw.WrappedObject is not null) list.Add(uw.WrappedObject);
            }
            else if (item is not null)
            {
                list.Add(item);
            }
        }
#pragma warning restore CA1416
        return list;
    }

    private static int MapVirtualComponentType(VirtualComponentKind kind) => kind switch
    {
        VirtualComponentKind.Part => SeConstants.SeVirtualComponentTypePart,
        VirtualComponentKind.Assembly => SeConstants.SeVirtualComponentTypeAssembly,
        VirtualComponentKind.SheetMetal => SeConstants.SeVirtualComponentTypeSheetMetal,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), $"Unsupported VirtualComponentKind '{kind}'.")
    };

    private static string DescribeVirtualComponentType(int val) => val switch
    {
        SeConstants.SeVirtualComponentTypePart => "Part",
        SeConstants.SeVirtualComponentTypeAssembly => "Assembly",
        SeConstants.SeVirtualComponentTypeSheetMetal => "SheetMetal",
        _ => $"Unknown({val})"
    };

    private static string DescribeVirtualComponentStatus(int status) => status switch
    {
        SeConstants.SeVcStatusSuccess => "Success",
        SeConstants.SeVcStatusFail => "Fail",
        SeConstants.SeVcStatusAddUnManagedToManaged => "AddUnManagedToManaged",
        SeConstants.SeVcStatusAddManagedToUnManaged => "AddManagedToUnManaged",
        SeConstants.SeVcStatusReplaceConflictWithVirtualComponent => "ReplaceConflictWithVirtualComponent",
        SeConstants.SeVcStatusSourceFileNotFound => "SourceFileNotFound",
        SeConstants.SeVcStatusNameConflictWithVirtualComponent => "NameConflictWithVirtualComponent",
        SeConstants.SeVcStatusNameConflictWithPreDefinedComponent => "NameConflictWithPreDefinedComponent",
        SeConstants.SeVcStatusDuplicateNameConflictWithVirtualComponent => "DuplicateNameConflictWithVirtualComponent",
        SeConstants.SeVcStatusCannotAddToComponent => "CannotAddToComponent",
        SeConstants.SeVcStatusComponentSketchMissing => "ComponentSketchMissing",
        _ => $"Status({status})"
    };

    private static string DescribeInternalComponentType(int val) => val switch
    {
        SeConstants.InternalComponentTypePart => "Part",
        SeConstants.InternalComponentTypeAssembly => "Assembly",
        SeConstants.InternalComponentTypeSheetMetal => "SheetMetal",
        _ => $"Unknown({val})"
    };

    private static string DescribeSimplifiedAssemblyMode(int val) => val switch
    {
        SeConstants.SeSimplifiedAssemblyModeModeled => "Modeled",
        SeConstants.SeSimplifiedAssemblyModeVisibleFaces => "VisibleFaces",
        _ => $"Unknown({val})"
    };

    private static int MapQueryProperty(AssemblyQueryProperty prop) => prop switch
    {
        AssemblyQueryProperty.Name => SeConstants.SeQueryPropertyName,
        AssemblyQueryProperty.Title => SeConstants.SeQueryPropertyTitle,
        AssemblyQueryProperty.Subject => SeConstants.SeQueryPropertySubject,
        AssemblyQueryProperty.Author => SeConstants.SeQueryPropertyAuthor,
        AssemblyQueryProperty.Manager => SeConstants.SeQueryPropertyManager,
        AssemblyQueryProperty.Company => SeConstants.SeQueryPropertyCompany,
        AssemblyQueryProperty.Category => SeConstants.SeQueryPropertyCategory,
        AssemblyQueryProperty.Keywords => SeConstants.SeQueryPropertyKeywords,
        AssemblyQueryProperty.Comments => SeConstants.SeQueryPropertyComments,
        AssemblyQueryProperty.DocumentNumber => SeConstants.SeQueryPropertyDocumentNumber,
        AssemblyQueryProperty.RevisionNumber => SeConstants.SeQueryPropertyRevisionNumber,
        AssemblyQueryProperty.Project => SeConstants.SeQueryPropertyProject,
        AssemblyQueryProperty.Material => SeConstants.SeQueryPropertyMaterial,
        AssemblyQueryProperty.Status => SeConstants.SeQueryPropertyStatus,
        AssemblyQueryProperty.Reference => SeConstants.SeQueryPropertyReference,
        AssemblyQueryProperty.Custom => SeConstants.SeQueryPropertyCustom,
        AssemblyQueryProperty.CustomOccurrence => SeConstants.SeQueryPropertyCustomOccurrence,
        _ => throw new ArgumentOutOfRangeException(nameof(prop), $"Unsupported AssemblyQueryProperty '{prop}'.")
    };

    private static int MapQueryCondition(AssemblyQueryCondition cond) => cond switch
    {
        AssemblyQueryCondition.Contains => SeConstants.SeQueryConditionContains,
        AssemblyQueryCondition.Is => SeConstants.SeQueryConditionIs,
        AssemblyQueryCondition.IsNot => SeConstants.SeQueryConditionIsNot,
        _ => throw new ArgumentOutOfRangeException(nameof(cond), $"Unsupported AssemblyQueryCondition '{cond}'.")
    };

    private static int MapQueryScope(AssemblyQueryScope scope) => scope switch
    {
        AssemblyQueryScope.AllParts => SeConstants.SeQueryScopeAllParts,
        AssemblyQueryScope.ShownParts => SeConstants.SeQueryScopeShownParts,
        AssemblyQueryScope.HiddenParts => SeConstants.SeQueryScopeHiddenParts,
        AssemblyQueryScope.SelectedParts => SeConstants.SeQueryScopeSelectedParts,
        _ => throw new ArgumentOutOfRangeException(nameof(scope), $"Unsupported AssemblyQueryScope '{scope}'.")
    };

    private static string DescribeQueryScope(int val) => val switch
    {
        SeConstants.SeQueryScopeAllParts => "AllParts",
        SeConstants.SeQueryScopeShownParts => "ShownParts",
        SeConstants.SeQueryScopeHiddenParts => "HiddenParts",
        SeConstants.SeQueryScopeSelectedParts => "SelectedParts",
        _ => $"Scope({val})"
    };

    private static int MapItemNumberMode(ItemNumberMode mode) => mode switch
    {
        ItemNumberMode.None => SeConstants.SeItemNumberNone,
        ItemNumberMode.Toplevel => SeConstants.SeItemNumberToplevel,
        ItemNumberMode.Atomic => SeConstants.SeItemNumberAtomic,
        ItemNumberMode.Exploded => SeConstants.SeItemNumberExploded,
        ItemNumberMode.LevelBased => SeConstants.SeItemNumberLevelBased,
        _ => throw new ArgumentOutOfRangeException(nameof(mode), $"Unsupported ItemNumberMode '{mode}'.")
    };

    private static string DescribeItemNumberMode(int val) => val switch
    {
        SeConstants.SeItemNumberNone => "None",
        SeConstants.SeItemNumberToplevel => "Toplevel",
        SeConstants.SeItemNumberAtomic => "Atomic",
        SeConstants.SeItemNumberExploded => "Exploded",
        SeConstants.SeItemNumberLevelBased => "LevelBased",
        _ => $"Mode({val})"
    };

    private static int MapAssemblyCopySelection(AssemblyCopyComponentSelection sel) => sel switch
    {
        AssemblyCopyComponentSelection.IncludeAll => SeConstants.SeAssemblyCopyComponentsIncludeAll,
        AssemblyCopyComponentSelection.ExcludeAll => SeConstants.SeAssemblyCopyComponentsExcludeAll,
        AssemblyCopyComponentSelection.IncludeSpecified => SeConstants.SeAssemblyCopyComponentsIncludeSpecified,
        AssemblyCopyComponentSelection.ExcludeSpecified => SeConstants.SeAssemblyCopyComponentsExcludeSpecified,
        _ => throw new ArgumentOutOfRangeException(nameof(sel), $"Unsupported AssemblyCopyComponentSelection '{sel}'.")
    };

    private static string DescribeAssemblyCopyType(int val) => val switch
    {
        SeConstants.SeAssemblyCopyTypeDefault => "Default",
        SeConstants.SeAssemblyCopyTypeMirror => "Mirror",
        SeConstants.SeAssemblyCopyTypeMultiBodyPart => "MultiBodyPart",
        _ => $"Type({val})"
    };

    private static string DescribeAssemblyCopyStatus(int val) => val switch
    {
        SeConstants.SeAssemblyCopyStatusOk => "OK",
        SeConstants.SeAssemblyCopyStatusOutOfDate => "OutOfDate",
        SeConstants.SeAssemblyCopyStatusFrozen => "Frozen",
        SeConstants.SeAssemblyCopyStatusPending => "Pending",
        SeConstants.SeAssemblyCopyStatusMirrorPlaneMissing => "MirrorPlaneMissing",
        SeConstants.SeAssemblyCopyStatusCoordinateSystemMissing => "CoordinateSystemMissing",
        SeConstants.SeAssemblyCopyStatusFailed => "Failed",
        _ => $"Status({val})"
    };
}
