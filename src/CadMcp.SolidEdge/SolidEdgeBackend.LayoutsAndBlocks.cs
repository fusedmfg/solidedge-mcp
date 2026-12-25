using System.Runtime.InteropServices;
using CadMcp.Core.Models;
using CadMcp.SolidEdge.Interop;
using CadMcp.SolidEdge.Resolution;
using CadMcp.SolidEdge.Sketching;
using Microsoft.Extensions.Logging;

namespace CadMcp.SolidEdge;

public sealed partial class SolidEdgeBackend
{
    private static readonly int[] AssemblyOnlyDocTypes =
    [
        SeConstants.IgAssemblyDocument,
        SeConstants.IgSyncAssemblyDocument
    ];

    private static readonly int[] PartSheetMetalAndAssemblyDocTypes =
    [
        SeConstants.IgPartDocument,
        SeConstants.IgSyncPartDocument,
        SeConstants.IgSheetMetalDocument,
        SeConstants.IgSyncSheetMetalDocument,
        SeConstants.IgAssemblyDocument,
        SeConstants.IgSyncAssemblyDocument
    ];

    // === Tier 7 (#28): Top-Down Assembly Layouts ===

    public Task<OperationResult> CreateAssemblyLayoutAsync(CreateAssemblyLayoutRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!Enum.IsDefined(request.Plane))
            throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported StandardPlane '{request.Plane}'.");
        if (!double.IsFinite(request.PlaneOffsetMm))
            throw new ArgumentOutOfRangeException(nameof(request), "PlaneOffsetMm must be finite.");
        if (request.Name is not null && string.IsNullOrWhiteSpace(request.Name))
            throw new ArgumentException("Name cannot be whitespace when specified.", nameof(request));
        ValidateBlockGeometry2D(request.Geometry, nameof(request.Geometry));

        return _session.RunOnStaAsync(() =>
        {
            dynamic assy = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(assy, "CreateAssemblyLayout", AssemblyOnlyDocTypes);

            dynamic basePlane = assy.AsmRefPlanes.Item((int)request.Plane);
            dynamic targetPlane = basePlane;
            object? createdOffsetPlane = null;
            dynamic? createdLayout = null;
            var addedGeoms = new List<object>();

            try
            {
                if (Math.Abs(request.PlaneOffsetMm) >= 1e-6)
                {
                    int side = request.PlaneOffsetMm >= 0 ? SeConstants.IgNormalSide : SeConstants.IgReverseNormalSide;
                    targetPlane = assy.AsmRefPlanes.AddParallelByDistance(
                        basePlane, SeConstants.MmToM(Math.Abs(request.PlaneOffsetMm)), side);
                    createdOffsetPlane = (object)targetPlane;
                }

                int layoutsBefore = (int)assy.Layouts.Count;
                object targetColl = request.IsComponentLayout
                    ? (object)assy.ComponentLayouts
                    : (object)assy.Layouts;

                object?[] addArgs = [(object)targetPlane, request.ReturnExisting, 0];
                dynamic? lay = ComInterop.InvokeByRef(targetColl, "Add", [2], _logger, addArgs);
                int statusOut = Convert.ToInt32(addArgs[2] ?? -1);

                if (statusOut == SeConstants.SeLayoutFailedBecauseOfExisting)
                    throw new InvalidOperationException($"Assembly layout already exists on plane {request.Plane} (offset {request.PlaneOffsetMm:F2} mm). Set returnExisting=true to reuse it.");
                if (statusOut != SeConstants.SeLayoutAddedNewLayout && statusOut != SeConstants.SeLayoutReturnedExistingLayout)
                    throw new InvalidOperationException($"Assembly layout Add returned unexpected status code {statusOut} (expected 0=AddedNewLayout or 1=ReturnedExistingLayout).");
                if (lay is null)
                    throw new InvalidOperationException($"Solid Edge {(request.IsComponentLayout ? "ComponentLayouts" : "Layouts")}.Add returned null (status={statusOut}).");

                bool isNew = statusOut == SeConstants.SeLayoutAddedNewLayout;
                if (isNew)
                    createdLayout = lay;

                int layoutsAfter = (int)assy.Layouts.Count;
                if (isNew && layoutsAfter <= layoutsBefore)
                    throw new InvalidOperationException($"Layout Add reported AddedNewLayout, but Layouts.Count remained {layoutsAfter}.");

                if (isNew && !string.IsNullOrWhiteSpace(request.Name))
                {
                    string desired = request.Name.Trim();
                    lay.Name = desired;
                    string readName = ComInterop.SanitizeBstr((object?)lay.Name);
                    if (!string.Equals(readName, desired, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException($"Layout rename readback '{readName}' did not match requested '{desired}'.");
                }
                else if (!isNew && !string.IsNullOrWhiteSpace(request.Name))
                {
                    throw new InvalidOperationException($"Refused to rename reused existing layout '{ComInterop.TryGetName(lay, "Layout")}'. Use cad_manage_assembly_layout (Rename) explicitly.");
                }

                int linesAdded = 0;
                int circlesAdded = 0;
                if (request.Geometry is not null)
                {
                    dynamic prof = lay.Profile
                        ?? throw new InvalidOperationException("Assembly layout returned a null Profile.");
                    int linesBefore = GetCollectionCount((object)prof, "Lines2d");
                    int circlesBefore = GetCollectionCount((object)prof, "Circles2d");
                    (linesAdded, circlesAdded) = Populate2DGeometry((object)prof, request.Geometry, addedGeoms);
                    int linesAfter = GetCollectionCount((object)prof, "Lines2d");
                    int circlesAfter = GetCollectionCount((object)prof, "Circles2d");
                    if (linesAfter < linesBefore + linesAdded || circlesAfter < circlesBefore + circlesAdded)
                        throw new InvalidOperationException($"Layout geometry count mismatch (lines {linesBefore}->{linesAfter} expected +{linesAdded}, circles {circlesBefore}->{circlesAfter} expected +{circlesAdded}).");
                    try { prof.End(SeConstants.IgProfileOpen); }
                    catch (Exception ex) { _logger.LogDebug(ex, "Layout profile.End returned non-fatal exception."); }
                }

                string layName = ComInterop.TryGetName(lay, $"Layout_{layoutsAfter}");
                string statusText = FormatLayoutStatus(statusOut);
                return new OperationResult(
                    true,
                    $"{(request.IsComponentLayout ? "ComponentLayout" : "Layout")} '{layName}' on {request.Plane} (offset {request.PlaneOffsetMm:F2} mm, status={statusText}, +{linesAdded} line(s), +{circlesAdded} circle(s); total layouts={layoutsAfter}).",
                    layName,
                    new
                    {
                        Name = layName,
                        IsComponentLayout = request.IsComponentLayout,
                        Status = statusText,
                        StatusCode = statusOut,
                        LayoutCount = layoutsAfter,
                        LinesAdded = linesAdded,
                        CirclesAdded = circlesAdded
                    });
            }
            catch
            {
                if (createdLayout is not null)
                {
                    TryDeleteFeatureBestEffort(createdLayout, "AssemblyLayout");
                }
                else
                {
                    // Reused existing layout: remove only geometry objects added during this failed call
                    for (int i = addedGeoms.Count - 1; i >= 0; i--)
                        TryDeleteFeatureBestEffort(addedGeoms[i], "LayoutGeometry2d");
                }
                TryDeleteFeatureBestEffort(createdOffsetPlane, "AsmRefPlane");
                throw;
            }
        }, ct);
    }

    public Task<IReadOnlyList<AssemblyLayoutInfo>> ListAssemblyLayoutsAsync(CancellationToken ct = default) =>
        _session.RunOnStaAsync<IReadOnlyList<AssemblyLayoutInfo>>(() =>
        {
            dynamic assy = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(assy, "ListAssemblyLayouts", AssemblyOnlyDocTypes);
            dynamic layouts = assy.Layouts;
            int count = (int)layouts.Count;
            var list = new List<AssemblyLayoutInfo>(count);

            for (int i = 1; i <= count; i++)
            {
                dynamic lay = layouts.Item(i);
                string name = ComInterop.TryGetName(lay, $"Layout_{i}");
                string refPlaneName = "";
                try { refPlaneName = ComInterop.TryGetName(lay.RefPlane, ""); }
                catch (Exception ex) { _logger.LogDebug(ex, "Could not read RefPlane name on layout #{Index}.", i); }

                int lines = 0, circles = 0, arcs = 0, blockOccs = 0;
                try
                {
                    dynamic? prof = lay.Profile;
                    if (prof is not null)
                    {
                        lines = TryCollectionCount(() => prof.Lines2d, $"{name}.Lines2d");
                        circles = TryCollectionCount(() => prof.Circles2d, $"{name}.Circles2d");
                        arcs = TryCollectionCount(() => prof.Arcs2d, $"{name}.Arcs2d");
                        blockOccs = TryCollectionCount(() => prof.BlockOccurrences, $"{name}.BlockOccurrences");
                    }
                }
                catch (Exception ex) { _logger.LogDebug(ex, "Could not read Profile counts on layout '{Name}'.", name); }

                bool visible = false;
                try { visible = Convert.ToBoolean(lay.Visible); }
                catch (Exception ex)
                {
                    _logger.LogDebug(ex, "Could not read Layout.Visible on '{Name}'; reading Layouts.Visible.", name);
                    try { visible = Convert.ToBoolean(layouts.Visible); }
                    catch (Exception ex2) { _logger.LogWarning(ex2, "Could not read Layouts.Visible."); }
                }

                string status = "Unknown";
                try { status = SeConstants.FormatFeatureStatus(Convert.ToInt32(lay.Status)); }
                catch (Exception ex) { _logger.LogDebug(ex, "Could not read Status on layout '{Name}'.", name); }

                list.Add(new AssemblyLayoutInfo(i, name, refPlaneName, lines, circles, arcs, blockOccs, visible, status));
            }
            return list;
        }, ct);

    public Task<OperationResult> ManageAssemblyLayoutAsync(ManageAssemblyLayoutRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!Enum.IsDefined(request.Action))
            throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported AssemblyLayoutAction '{request.Action}'.");
        if (string.IsNullOrWhiteSpace(request.NameOrIndex))
            throw new ArgumentException("NameOrIndex is required.", nameof(request));
        if (request.Action == AssemblyLayoutAction.Rename && string.IsNullOrWhiteSpace(request.NewName))
            throw new ArgumentException("NewName is required when Action=Rename.", nameof(request));
        if (request.Action == AssemblyLayoutAction.SetVisible && !request.Visible.HasValue)
            throw new ArgumentException("Visible is required when Action=SetVisible.", nameof(request));

        return _session.RunOnStaAsync(() =>
        {
            dynamic assy = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(assy, "ManageAssemblyLayout", AssemblyOnlyDocTypes);
            dynamic layouts = assy.Layouts;
            dynamic target = ResolveCollectionItemByNameOrIndex(layouts, request.NameOrIndex, "Layout");
            string currentName = ComInterop.TryGetName(target, request.NameOrIndex.Trim());

            switch (request.Action)
            {
                case AssemblyLayoutAction.Delete:
                {
                    int before = (int)layouts.Count;
                    target.Delete();
                    int after = (int)layouts.Count;
                    if (after >= before)
                        throw new InvalidOperationException($"Deleting layout '{currentName}' did not decrement Layouts.Count (remained {after}).");
                    return new OperationResult(true, $"Deleted assembly layout '{currentName}' ({after} remaining).", currentName, new { LayoutCount = after });
                }

                case AssemblyLayoutAction.Rename:
                {
                    string desired = request.NewName!.Trim();
                    target.Name = desired;
                    string readName = ComInterop.SanitizeBstr((object?)target.Name);
                    if (!string.Equals(readName, desired, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException($"Renaming layout '{currentName}' to '{desired}' read back '{readName}'.");
                    return new OperationResult(true, $"Renamed assembly layout '{currentName}' to '{readName}'.", readName);
                }

                case AssemblyLayoutAction.SetVisible:
                {
                    bool vis = request.Visible!.Value;
                    try
                    {
                        target.Visible = vis;
                        bool readVis = Convert.ToBoolean(target.Visible);
                        if (readVis != vis)
                            throw new InvalidOperationException($"Layout '{currentName}' Visible readback was {readVis} (expected {vis}).");
                        return new OperationResult(true, $"Set layout '{currentName}' Visible = {readVis}.", currentName, new { Visible = readVis, Scope = "Layout" });
                    }
                    catch (COMException comEx) when (comEx.HResult is unchecked((int)0x80020006) or unchecked((int)0x80004001))
                    {
                        // DISP_E_UNKNOWNNAME / E_NOTIMPL only: fall back to collection-level Layouts.Visible
                        layouts.Visible = vis;
                        bool readCollVis = Convert.ToBoolean(layouts.Visible);
                        if (readCollVis != vis)
                            throw new InvalidOperationException($"AssemblyDocument.Layouts.Visible readback was {readCollVis} (expected {vis}).");
                        return new OperationResult(true, $"Set AssemblyDocument.Layouts.Visible = {readCollVis} (per-layout Visible is unavailable on Layout).", currentName, new { Visible = readCollVis, Scope = "Collection" });
                    }
                    catch (Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
                    {
                        layouts.Visible = vis;
                        bool readCollVis = Convert.ToBoolean(layouts.Visible);
                        if (readCollVis != vis)
                            throw new InvalidOperationException($"AssemblyDocument.Layouts.Visible readback was {readCollVis} (expected {vis}).");
                        return new OperationResult(true, $"Set AssemblyDocument.Layouts.Visible = {readCollVis} (per-layout Visible is unavailable on Layout).", currentName, new { Visible = readCollVis, Scope = "Collection" });
                    }
                }

                default:
                    throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported AssemblyLayoutAction '{request.Action}'.");
            }
        }, ct);
    }

    // === Tier 7 (#28): Part / Sheet Metal Component Sketches ===

    public Task<ComponentSketchResult> ManageComponentSketchAsync(ComponentSketchRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!Enum.IsDefined(request.Action))
            throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported ComponentSketchAction '{request.Action}'.");
        if (!double.IsFinite(request.PlaneOffsetMm))
            throw new ArgumentOutOfRangeException(nameof(request), "PlaneOffsetMm must be finite.");
        if (request.Action == ComponentSketchAction.Delete && string.IsNullOrWhiteSpace(request.NameOrIndex))
            throw new ArgumentException("NameOrIndex is required when Action=Delete.", nameof(request));
        if (request.Action == ComponentSketchAction.Add)
            ValidateBlockGeometry2D(request.Geometry, nameof(request.Geometry));

        return _session.RunOnStaAsync<ComponentSketchResult>(() =>
        {
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "ManageComponentSketch", PartAndSheetMetalDocTypes);
            dynamic compSketches = doc.ComponentSketches;

            string msg;
            switch (request.Action)
            {
                case ComponentSketchAction.List:
                    msg = $"Listed {(int)compSketches.Count} component sketch(es).";
                    break;

                case ComponentSketchAction.Add:
                {
                    PlaneReference planeRef = request.Plane ?? StandardPlane.TopXY;
                    var (refPlaneObj, createdPlane) = ResolvePlaneWithTracking((object)doc, planeRef, request.PlaneOffsetMm);
                    int before = (int)compSketches.Count;
                    dynamic? cs = null;
                    try
                    {
                        cs = compSketches.Add();
                        if (cs is null)
                            throw new InvalidOperationException("Solid Edge ComponentSketches.Add returned null.");

                        dynamic prof = cs.Profiles.Add(refPlaneObj);
                        int linesAdded = 0, circlesAdded = 0;
                        if (request.Geometry is not null)
                        {
                            (linesAdded, circlesAdded) = Populate2DGeometry((object)prof, request.Geometry);
                            int actualLines = GetCollectionCount((object)prof, "Lines2d");
                            int actualCircles = GetCollectionCount((object)prof, "Circles2d");
                            if (actualLines < linesAdded || actualCircles < circlesAdded)
                                throw new InvalidOperationException($"ComponentSketch geometry count mismatch (expected >={linesAdded} lines / >={circlesAdded} circles, got {actualLines} / {actualCircles}).");
                        }
                        try { prof.End(SeConstants.IgProfileOpen); }
                        catch (Exception ex) { _logger.LogDebug(ex, "ComponentSketch profile.End returned non-fatal exception."); }

                        int after = (int)compSketches.Count;
                        if (after <= before)
                            throw new InvalidOperationException($"ComponentSketches.Add did not increment Count (remained {after}).");
                        if ((int)cs.Profiles.Count < 1)
                            throw new InvalidOperationException("Created ComponentSketch contains 0 profiles.");

                        msg = $"Created component sketch '{ComInterop.TryGetName(cs, $"ComponentSketch_{after}")}' on {planeRef} (+{linesAdded} line(s), +{circlesAdded} circle(s)).";
                    }
                    catch
                    {
                        TryDeleteFeatureBestEffort(cs, "ComponentSketch");
                        TryDeleteFeatureBestEffort(createdPlane, "ComponentSketchPlane");
                        throw;
                    }
                    break;
                }

                case ComponentSketchAction.Delete:
                {
                    int before = (int)compSketches.Count;
                    dynamic target = ResolveCollectionItemByNameOrIndex(compSketches, request.NameOrIndex!, "ComponentSketch");
                    string targetName = ComInterop.TryGetName(target, request.NameOrIndex!.Trim());
                    target.Delete();
                    int after = (int)compSketches.Count;
                    if (after >= before)
                        throw new InvalidOperationException($"Deleting component sketch '{targetName}' did not decrement Count (remained {after}).");
                    msg = $"Deleted component sketch '{targetName}' ({after} remaining).";
                    break;
                }

                default:
                    throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported ComponentSketchAction '{request.Action}'.");
            }

            var infos = ReadComponentSketches((object)compSketches);
            return new ComponentSketchResult(infos.Count, infos, msg);
        }, ct);
    }

    // === Tier 7 (#28): Sketch Blocks (Part, Sheet Metal & Assembly) ===

    public Task<OperationResult> CreateSketchBlockAsync(CreateSketchBlockRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        bool hasName = !string.IsNullOrWhiteSpace(request.Name);
        bool hasFile = !string.IsNullOrWhiteSpace(request.ImportFilePath);
        if (hasName == hasFile)
            throw new ArgumentException("CreateSketchBlock requires exactly one source: Name (new block) or ImportFilePath (AddBlockByFile).", nameof(request));
        if (!double.IsFinite(request.OriginXMm) || !double.IsFinite(request.OriginYMm))
            throw new ArgumentOutOfRangeException(nameof(request), "OriginXMm and OriginYMm must be finite.");
        if (hasFile)
        {
            if (Math.Abs(request.OriginXMm) > 1e-9 || Math.Abs(request.OriginYMm) > 1e-9 || !request.ScaleDimensionsAndAnnotations)
                throw new ArgumentException("OriginXMm, OriginYMm, and ScaleDimensionsAndAnnotations cannot be overridden when using ImportFilePath (AddBlockByFile).", nameof(request));
            if (!File.Exists(request.ImportFilePath!.Trim()))
                throw new FileNotFoundException($"Sketch block import file not found: '{request.ImportFilePath}'.", request.ImportFilePath);
        }
        ValidateBlockGeometry2D(request.Geometry, nameof(request.Geometry));

        return _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "CreateSketchBlock", PartSheetMetalAndAssemblyDocTypes);
            dynamic blocks = doc.Blocks;
            int before = (int)blocks.Count;
            dynamic? blk = null;

            try
            {
                if (hasFile)
                {
                    blk = ComInterop.Invoke((object)blocks, "AddBlockByFile", _logger, Path.GetFullPath(request.ImportFilePath!.Trim()));
                }
                else
                {
                    blk = ComInterop.Invoke(
                        (object)blocks, "Add", _logger,
                        request.Name!.Trim(),
                        SeConstants.MmToM(request.OriginXMm),
                        SeConstants.MmToM(request.OriginYMm),
                        request.ScaleDimensionsAndAnnotations,
                        false);
                }

                if (blk is null)
                    throw new InvalidOperationException("Solid Edge Blocks.Add returned null.");

                int after = (int)blocks.Count;
                if (after <= before)
                    throw new InvalidOperationException($"Blocks.Add did not increment Blocks.Count (remained {after}).");

                int linesAdded = 0, circlesAdded = 0;
                if (request.Geometry is not null)
                {
                    dynamic defView = blk.DefaultView
                        ?? throw new InvalidOperationException("Created SketchBlock has a null DefaultView.");
                    (linesAdded, circlesAdded) = Populate2DGeometry((object)defView, request.Geometry);
                    int actualLines = GetCollectionCount((object)defView, "Lines2d");
                    int actualCircles = GetCollectionCount((object)defView, "Circles2d");
                    if (actualLines < linesAdded || actualCircles < circlesAdded)
                        throw new InvalidOperationException($"SketchBlock DefaultView geometry mismatch (expected >={linesAdded} lines / >={circlesAdded} circles, got {actualLines} / {actualCircles}).");
                }

                string blockName = ComInterop.TryGetName(blk, request.Name?.Trim() ?? $"Block_{after}");
                string defViewName = ComInterop.TryGetName(blk.DefaultView, "View1");
                return new OperationResult(
                    true,
                    $"Created sketch block '{blockName}' (default view '{defViewName}', +{linesAdded} line(s), +{circlesAdded} circle(s); total blocks={after}).",
                    blockName,
                    new
                    {
                        BlockName = blockName,
                        DefaultViewName = defViewName,
                        BlockCount = after,
                        LinesAdded = linesAdded,
                        CirclesAdded = circlesAdded
                    });
            }
            catch
            {
                TryDeleteFeatureBestEffort(blk, "SketchBlock");
                throw;
            }
        }, ct);
    }

    public Task<IReadOnlyList<SketchBlockInfo>> ListSketchBlocksAsync(CancellationToken ct = default) =>
        _session.RunOnStaAsync<IReadOnlyList<SketchBlockInfo>>(() =>
        {
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "ListSketchBlocks", PartSheetMetalAndAssemblyDocTypes);
            dynamic blocks = doc.Blocks;
            int count = (int)blocks.Count;
            var list = new List<SketchBlockInfo>(count);

            for (int i = 1; i <= count; i++)
            {
                dynamic blk = blocks.Item(i);
                string name = ComInterop.TryGetName(blk, $"Block_{i}");
                string defViewName = "";
                int defGeomCount = 0, defLabelCount = 0;
                try
                {
                    dynamic? dv = blk.DefaultView;
                    if (dv is not null)
                    {
                        defViewName = ComInterop.TryGetName(dv, "");
                        defGeomCount = Count2DGeometry((object)dv, tryMode: true, $"{name}.DefaultView");
                        defLabelCount = TryCollectionCount(() => dv.BlockLabels, $"{name}.DefaultView.BlockLabels");
                    }
                }
                catch (Exception ex) { _logger.LogDebug(ex, "Could not read DefaultView info for block '{Name}'.", name); }

                var viewNames = new List<string>();
                try
                {
                    dynamic views = blk.Views;
                    int vc = (int)views.Count;
                    for (int v = 1; v <= vc; v++)
                        viewNames.Add(ComInterop.TryGetName(views.Item(v), $"View{v}"));
                }
                catch (Exception ex) { _logger.LogDebug(ex, "Could not enumerate Views for block '{Name}'.", name); }

                int occCount = Convert.ToInt32(blk.OccurrenceCount);
                bool scaleDim = Convert.ToBoolean(blk.ScaleDimAndAnnot);

                list.Add(new SketchBlockInfo(i, name, defViewName, viewNames, occCount, scaleDim, defGeomCount, defLabelCount));
            }
            return list;
        }, ct);

    public Task<OperationResult> ManageSketchBlockAsync(ManageSketchBlockRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!Enum.IsDefined(request.Action))
            throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported SketchBlockAction '{request.Action}'.");
        if (string.IsNullOrWhiteSpace(request.BlockNameOrIndex))
            throw new ArgumentException("BlockNameOrIndex is required.", nameof(request));
        if (request.Action == SketchBlockAction.Rename && string.IsNullOrWhiteSpace(request.NewName))
            throw new ArgumentException("NewName is required when Action=Rename.", nameof(request));
        if (request.Action == SketchBlockAction.Copy && request.NewName is not null && string.IsNullOrWhiteSpace(request.NewName))
            throw new ArgumentException("NewName cannot be whitespace when specified for Copy.", nameof(request));
        if ((request.Action == SketchBlockAction.AddView || request.Action == SketchBlockAction.DeleteView) &&
            string.IsNullOrWhiteSpace(request.ViewName))
            throw new ArgumentException("ViewName is required for AddView/DeleteView.", nameof(request));
        if (!double.IsFinite(request.ViewOriginXMm) || !double.IsFinite(request.ViewOriginYMm))
            throw new ArgumentOutOfRangeException(nameof(request), "ViewOriginXMm and ViewOriginYMm must be finite.");
        if (request.Action == SketchBlockAction.AddView)
            ValidateBlockGeometry2D(request.ViewGeometry, nameof(request.ViewGeometry));

        return _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "ManageSketchBlock", PartSheetMetalAndAssemblyDocTypes);
            dynamic blocks = doc.Blocks;
            dynamic blk = ResolveCollectionItemByNameOrIndex(blocks, request.BlockNameOrIndex, "SketchBlock");
            string blockName = ComInterop.TryGetName(blk, request.BlockNameOrIndex.Trim());

            switch (request.Action)
            {
                case SketchBlockAction.Rename:
                {
                    string desired = request.NewName!.Trim();
                    blk.Name = desired;
                    string readName = ComInterop.SanitizeBstr((object?)blk.Name);
                    if (!string.Equals(readName, desired, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException($"Renaming block '{blockName}' to '{desired}' read back '{readName}'.");
                    return new OperationResult(true, $"Renamed sketch block '{blockName}' to '{readName}'.", readName);
                }

                case SketchBlockAction.Delete:
                {
                    int before = (int)blocks.Count;
                    blk.Delete();
                    int after = (int)blocks.Count;
                    if (after >= before)
                        throw new InvalidOperationException($"Deleting sketch block '{blockName}' did not decrement Blocks.Count (remained {after}).");
                    return new OperationResult(true, $"Deleted sketch block '{blockName}' ({after} remaining).", blockName, new { BlockCount = after });
                }

                case SketchBlockAction.Copy:
                {
                    int before = (int)blocks.Count;
                    string desiredName = !string.IsNullOrWhiteSpace(request.NewName)
                        ? request.NewName.Trim()
                        : $"{blockName}_Copy";
                    // Verified SE 2026 COM invariant: Blocks.CopyBlock is cross-document only
                    // (calling it on the same document returns the existing block without incrementing Count).
                    // Duplicate in-document strictly (preserve origins, ScaleDimAndAnnot, views, curves, and labels).
                    dynamic? copied = null;
                    try
                    {
                        bool scaleDim = Convert.ToBoolean(blk.ScaleDimAndAnnot);
                        dynamic srcDefView = blk.DefaultView
                            ?? throw new InvalidOperationException($"Source block '{blockName}' has a null DefaultView.");
                        string srcDefName = GetStrictName((object)srcDefView, $"SketchBlock('{blockName}').DefaultView");
                        var (defOxM, defOyM) = ReadOriginM((object)srcDefView);

                        copied = ComInterop.Invoke((object)blocks, "Add", _logger, desiredName, defOxM, defOyM, scaleDim, false);
                        if (copied is null)
                            throw new InvalidOperationException($"Blocks.Add('{desiredName}') returned null while copying '{blockName}'.");

                        int after = (int)blocks.Count;
                        if (after <= before)
                            throw new InvalidOperationException($"Copying sketch block '{blockName}' did not increment Blocks.Count (remained {after}).");

                        string copiedName = ComInterop.SanitizeBstr((object?)copied.Name);
                        if (!string.Equals(copiedName, desiredName, StringComparison.OrdinalIgnoreCase))
                            throw new InvalidOperationException($"Copied block name readback '{copiedName}' did not match requested '{desiredName}'.");

                        CloneBlockViewContents((object)srcDefView, (object)copied.DefaultView, $"{blockName}.{srcDefName}");

                        dynamic srcViews = blk.Views;
                        int vc = (int)srcViews.Count;
                        for (int vi = 1; vi <= vc; vi++)
                        {
                            dynamic sv = srcViews.Item(vi);
                            string svName = GetStrictName((object)sv, $"SketchBlock('{blockName}').Views[{vi}]");
                            if (string.Equals(svName, srcDefName, StringComparison.OrdinalIgnoreCase))
                                continue;
                            var (svOxM, svOyM) = ReadOriginM((object)sv);
                            dynamic? dv = ComInterop.Invoke((object)copied.Views, "Add", _logger, svName, svOxM, svOyM, false);
                            if (dv is null)
                                throw new InvalidOperationException($"SketchBlockViews.Add('{svName}') returned null while copying block '{blockName}'.");
                            CloneBlockViewContents((object)sv, (object)dv, $"{blockName}.{svName}");
                        }

                        return new OperationResult(true, $"Copied sketch block '{blockName}' to '{copiedName}' (total blocks={after}, views={vc}).", copiedName, new { BlockCount = after, ViewCount = vc });
                    }
                    catch
                    {
                        TryDeleteFeatureBestEffort(copied, "CopiedSketchBlock");
                        throw;
                    }
                }

                case SketchBlockAction.AddView:
                {
                    string viewName = request.ViewName!.Trim();
                    dynamic views = blk.Views;
                    int before = (int)views.Count;
                    dynamic? newView = null;
                    try
                    {
                        newView = ComInterop.Invoke(
                            (object)views, "Add", _logger,
                            viewName, SeConstants.MmToM(request.ViewOriginXMm), SeConstants.MmToM(request.ViewOriginYMm), false);
                        if (newView is null)
                            throw new InvalidOperationException($"SketchBlockViews.Add('{viewName}') returned null.");

                        int after = (int)views.Count;
                        if (after <= before)
                            throw new InvalidOperationException($"SketchBlockViews.Add did not increment Views.Count (remained {after}).");

                        int linesAdded = 0, circlesAdded = 0;
                        if (request.ViewGeometry is not null)
                        {
                            (linesAdded, circlesAdded) = Populate2DGeometry((object)newView, request.ViewGeometry);
                            int actualLines = GetCollectionCount((object)newView, "Lines2d");
                            int actualCircles = GetCollectionCount((object)newView, "Circles2d");
                            if (actualLines < linesAdded || actualCircles < circlesAdded)
                                throw new InvalidOperationException($"SketchBlockView geometry count mismatch (expected >={linesAdded} lines / >={circlesAdded} circles, got {actualLines} / {actualCircles}).");
                        }

                        string actualViewName = ComInterop.TryGetName(newView, viewName);
                        return new OperationResult(
                            true,
                            $"Added view '{actualViewName}' to block '{blockName}' (+{linesAdded} line(s), +{circlesAdded} circle(s); total views={after}).",
                            actualViewName,
                            new { BlockName = blockName, ViewName = actualViewName, ViewCount = after, LinesAdded = linesAdded, CirclesAdded = circlesAdded });
                    }
                    catch
                    {
                        TryDeleteFeatureBestEffort(newView, "SketchBlockView");
                        throw;
                    }
                }

                case SketchBlockAction.DeleteView:
                {
                    string viewName = request.ViewName!.Trim();
                    dynamic defView = blk.DefaultView
                        ?? throw new InvalidOperationException($"Block '{blockName}' has a null DefaultView.");
                    string defViewName = GetStrictName((object)defView, $"SketchBlock('{blockName}').DefaultView");
                    if (string.Equals(viewName, defViewName, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException($"Cannot delete DefaultView '{defViewName}' of block '{blockName}'.");

                    dynamic views = blk.Views;
                    int before = (int)views.Count;
                    dynamic targetView = ResolveCollectionItemByNameOrIndex(views, viewName, "SketchBlockView");
                    string actualViewName = GetStrictName((object)targetView, $"SketchBlockView('{viewName}')");
                    if (string.Equals(actualViewName, defViewName, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException($"Cannot delete DefaultView '{defViewName}' of block '{blockName}'.");

                    targetView.Delete();
                    int after = (int)views.Count;
                    if (after >= before)
                        throw new InvalidOperationException($"Deleting view '{actualViewName}' did not decrement Views.Count (remained {after}).");

                    return new OperationResult(true, $"Deleted view '{actualViewName}' from block '{blockName}' ({after} remaining).", actualViewName, new { BlockName = blockName, ViewCount = after });
                }

                default:
                    throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported SketchBlockAction '{request.Action}'.");
            }
        }, ct);
    }

    public Task<OperationResult> AddSketchBlockLabelAsync(AddSketchBlockLabelRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.BlockNameOrIndex))
            throw new ArgumentException("BlockNameOrIndex is required.", nameof(request));
        if (string.IsNullOrWhiteSpace(request.LabelName))
            throw new ArgumentException("LabelName is required.", nameof(request));
        if (request.Value is null)
            throw new ArgumentNullException(nameof(request), "Value cannot be null.");
        if (!Enum.IsDefined(request.OriginLocation))
            throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported BlockLabelOriginLocation '{request.OriginLocation}'.");
        if (!double.IsFinite(request.OriginXMm) || !double.IsFinite(request.OriginYMm) || !double.IsFinite(request.AngleDeg))
            throw new ArgumentOutOfRangeException(nameof(request), "OriginXMm, OriginYMm, and AngleDeg must be finite.");

        return _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "AddSketchBlockLabel", PartSheetMetalAndAssemblyDocTypes);
            dynamic blk = ResolveCollectionItemByNameOrIndex(doc.Blocks, request.BlockNameOrIndex, "SketchBlock");
            string blockName = ComInterop.TryGetName(blk, request.BlockNameOrIndex.Trim());

            dynamic view = string.IsNullOrWhiteSpace(request.ViewName)
                ? blk.DefaultView
                : ResolveCollectionItemByNameOrIndex(blk.Views, request.ViewName!, "SketchBlockView");
            string viewName = GetStrictName((object)view, $"SketchBlock('{blockName}').View");

            dynamic labels = view.BlockLabels;
            int before = (int)labels.Count;
            dynamic? lbl = null;
            try
            {
                string desiredName = request.LabelName.Trim();
                lbl = ComInterop.Invoke(
                    (object)labels, "Add", _logger,
                    desiredName,
                    request.Value,
                    request.Description ?? "",
                    SeConstants.MmToM(request.OriginXMm),
                    SeConstants.MmToM(request.OriginYMm),
                    (int)request.OriginLocation,
                    request.VisibleInOccurrence,
                    request.Global,
                    request.Prompt,
                    request.PositionLocked,
                    SeConstants.DegToRad(request.AngleDeg));
                if (lbl is null)
                    throw new InvalidOperationException("Solid Edge SketchBlockLabels.Add returned null.");

                int after = (int)labels.Count;
                if (after <= before)
                    throw new InvalidOperationException($"SketchBlockLabels.Add did not increment Count (remained {after}).");

                string readName = ComInterop.SanitizeBstr((object?)lbl.Name);
                string readVal = ComInterop.SanitizeBstr((object?)lbl.Value);
                if (!string.Equals(readName, desiredName, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException($"SketchBlockLabel name readback '{readName}' did not match requested '{desiredName}'.");
                if (!string.Equals(readVal, request.Value.Trim(), StringComparison.Ordinal))
                    throw new InvalidOperationException($"SketchBlockLabel value readback '{readVal}' did not match requested '{request.Value}'.");

                return new OperationResult(
                    true,
                    $"Added label '{readName}' = '{readVal}' to block '{blockName}' view '{viewName}' (total labels={after}).",
                    readName,
                    new { BlockName = blockName, ViewName = viewName, LabelName = readName, Value = readVal, LabelCount = after });
            }
            catch
            {
                TryDeleteFeatureBestEffort(lbl, "SketchBlockLabel");
                throw;
            }
        }, ct);
    }

    public Task<OperationResult> PlaceSketchBlockAsync(PlaceSketchBlockRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.BlockName))
            throw new ArgumentException("BlockName is required.", nameof(request));
        if (!double.IsFinite(request.OriginXMm) || !double.IsFinite(request.OriginYMm) || !double.IsFinite(request.RotationDeg))
            throw new ArgumentOutOfRangeException(nameof(request), "OriginXMm, OriginYMm, and RotationDeg must be finite.");
        if (!double.IsFinite(request.Scale) || request.Scale <= 0)
            throw new ArgumentOutOfRangeException(nameof(request), "Scale must be a finite positive number.");
        if (!double.IsFinite(request.CreateSketchPlaneOffsetMm))
            throw new ArgumentOutOfRangeException(nameof(request), "CreateSketchPlaneOffsetMm must be finite.");
        if (request.CreateSketchPlane.HasValue && !string.IsNullOrWhiteSpace(request.TargetSketchOrLayoutNameOrIndex))
            throw new ArgumentException("Specify either TargetSketchOrLayoutNameOrIndex or CreateSketchPlane, not both.", nameof(request));
        if (request.LabelOverrides is not null)
        {
            foreach (var (k, v) in request.LabelOverrides)
            {
                if (string.IsNullOrWhiteSpace(k))
                    throw new ArgumentException("LabelOverrides cannot contain empty or whitespace label names.", nameof(request));
                if (v is null)
                    throw new ArgumentException($"LabelOverrides['{k}'] cannot be null.", nameof(request));
            }
        }

        return _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "PlaceSketchBlock", PartSheetMetalAndAssemblyDocTypes);
            int docType = Convert.ToInt32(doc.Type);
            bool isAssy = docType is SeConstants.IgAssemblyDocument or SeConstants.IgSyncAssemblyDocument;
            if (isAssy && request.TargetComponentSketch)
                throw new InvalidOperationException("ComponentSketches are only supported on Part/Sheet Metal documents; use Assembly Layouts on .asm.");
            if (isAssy && request.CreateSketchPlane.HasValue)
                throw new InvalidOperationException("CreateSketchPlane is only supported on Part/Sheet Metal documents; create an Assembly Layout first on .asm.");

            // Validate block exists before creating any host sketch
            dynamic blk = ResolveCollectionItemByNameOrIndex(doc.Blocks, request.BlockName, "SketchBlock");
            string canonicalBlockName = ComInterop.TryGetName(blk, request.BlockName.Trim());
            if (!string.IsNullOrWhiteSpace(request.ViewName))
                _ = ResolveCollectionItemByNameOrIndex(blk.Views, request.ViewName!, "SketchBlockView");

            object? createdHostSketch = null;
            object? createdOffsetPlane = null;
            dynamic? occ = null;
            try
            {
                dynamic hostProfile;
                string hostDesc;
                if (request.CreateSketchPlane.HasValue)
                {
                    var (rpObj, offPlane) = ResolvePlaneWithTracking((object)doc, request.CreateSketchPlane.Value, request.CreateSketchPlaneOffsetMm);
                    createdOffsetPlane = offPlane;
                    dynamic sk = doc.Sketches.Add();
                    createdHostSketch = (object)sk;
                    hostProfile = sk.Profiles.Add(rpObj);
                    hostDesc = ComInterop.TryGetName(sk, "Sketch");
                }
                else
                {
                    (hostProfile, hostDesc) = ResolveHostProfile((object)doc, isAssy, request.TargetSketchOrLayoutNameOrIndex, request.TargetComponentSketch);
                }

                int profOccsBefore = (int)hostProfile.BlockOccurrences.Count;
                int blkOccsBefore = Convert.ToInt32(blk.OccurrenceCount);

                object viewArg = string.IsNullOrWhiteSpace(request.ViewName) ? Type.Missing : request.ViewName!.Trim();
                occ = ComInterop.Invoke(
                    (object)hostProfile.BlockOccurrences, "Add", _logger,
                    canonicalBlockName,
                    SeConstants.MmToM(request.OriginXMm),
                    SeConstants.MmToM(request.OriginYMm),
                    viewArg,
                    request.Scale,
                    SeConstants.DegToRad(request.RotationDeg));
                if (occ is null)
                    throw new InvalidOperationException("Solid Edge BlockOccurrences.Add returned null.");

                int profOccsAfter = (int)hostProfile.BlockOccurrences.Count;
                int blkOccsAfter = Convert.ToInt32(blk.OccurrenceCount);
                if (profOccsAfter <= profOccsBefore || blkOccsAfter <= blkOccsBefore)
                    throw new InvalidOperationException($"BlockOccurrences.Add did not increment occurrence counts (profile {profOccsBefore}->{profOccsAfter}, block {blkOccsBefore}->{blkOccsAfter}).");

                if (request.LabelOverrides is { Count: > 0 })
                {
                    foreach (var (k, v) in request.LabelOverrides)
                        _ = SetOccurrenceLabelValue((object)occ, k.Trim(), v);
                }

                try { hostProfile.End(SeConstants.IgProfileOpen); }
                catch (Exception ex) { _logger.LogDebug(ex, "Host profile.End after PlaceSketchBlock returned non-fatal exception."); }

                var info = ReadBlockOccurrenceInfo((object)occ, profOccsAfter);
                return new OperationResult(
                    true,
                    $"Placed block '{canonicalBlockName}' (view '{info.ViewName}') into '{hostDesc}' at ({info.OriginXMm:F2}, {info.OriginYMm:F2}) mm (scale={info.ScaleFactor:G4}, rot={info.RotationDeg:F1}°).",
                    info.Name,
                    info);
            }
            catch
            {
                TryDeleteFeatureBestEffort(occ, "SketchBlockOccurrence");
                TryDeleteFeatureBestEffort(createdHostSketch, "HostSketch");
                TryDeleteFeatureBestEffort(createdOffsetPlane, "HostSketchPlane");
                throw;
            }
        }, ct);
    }

    public Task<SketchBlockOccurrenceResult> ManageSketchBlockOccurrenceAsync(ManageSketchBlockOccurrenceRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!Enum.IsDefined(request.Action))
            throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported SketchBlockOccurrenceAction '{request.Action}'.");

        switch (request.Action)
        {
            case SketchBlockOccurrenceAction.List:
                break;
            case SketchBlockOccurrenceAction.Move:
                if (string.IsNullOrWhiteSpace(request.OccurrenceNameOrIndex))
                    throw new ArgumentException("OccurrenceNameOrIndex is required for Move.", nameof(request));
                if (!request.OriginXMm.HasValue || !request.OriginYMm.HasValue ||
                    !double.IsFinite(request.OriginXMm.Value) || !double.IsFinite(request.OriginYMm.Value))
                    throw new ArgumentOutOfRangeException(nameof(request), "Finite OriginXMm and OriginYMm are required for Move.");
                break;
            case SketchBlockOccurrenceAction.Transform:
                if (string.IsNullOrWhiteSpace(request.OccurrenceNameOrIndex))
                    throw new ArgumentException("OccurrenceNameOrIndex is required for Transform.", nameof(request));
                if (!request.Scale.HasValue && !request.RotationDeg.HasValue)
                    throw new ArgumentException("At least one of Scale or RotationDeg is required for Transform.", nameof(request));
                if (request.Scale.HasValue && (!double.IsFinite(request.Scale.Value) || request.Scale.Value <= 0))
                    throw new ArgumentOutOfRangeException(nameof(request), "Scale must be finite and positive.");
                if (request.RotationDeg.HasValue && !double.IsFinite(request.RotationDeg.Value))
                    throw new ArgumentOutOfRangeException(nameof(request), "RotationDeg must be finite.");
                break;
            case SketchBlockOccurrenceAction.SetLabel:
                if (string.IsNullOrWhiteSpace(request.OccurrenceNameOrIndex))
                    throw new ArgumentException("OccurrenceNameOrIndex is required for SetLabel.", nameof(request));
                if (string.IsNullOrWhiteSpace(request.LabelName))
                    throw new ArgumentException("LabelName is required for SetLabel.", nameof(request));
                if (request.LabelValue is null)
                    throw new ArgumentNullException(nameof(request), "LabelValue cannot be null for SetLabel.");
                break;
            case SketchBlockOccurrenceAction.Unblock:
            case SketchBlockOccurrenceAction.Delete:
                if (string.IsNullOrWhiteSpace(request.OccurrenceNameOrIndex))
                    throw new ArgumentException($"OccurrenceNameOrIndex is required for {request.Action}.", nameof(request));
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported SketchBlockOccurrenceAction '{request.Action}'.");
        }

        return _session.RunOnStaAsync<SketchBlockOccurrenceResult>(() =>
        {
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "ManageSketchBlockOccurrence", PartSheetMetalAndAssemblyDocTypes);
            int docType = Convert.ToInt32(doc.Type);
            bool isAssy = docType is SeConstants.IgAssemblyDocument or SeConstants.IgSyncAssemblyDocument;
            if (isAssy && request.TargetComponentSketch)
                throw new InvalidOperationException("ComponentSketches are only supported on Part/Sheet Metal documents.");

            var (hostProfile, hostDesc) = ResolveHostProfile((object)doc, isAssy, request.TargetSketchOrLayoutNameOrIndex, request.TargetComponentSketch);
            dynamic occs = hostProfile.BlockOccurrences;

            string msg;
            switch (request.Action)
            {
                case SketchBlockOccurrenceAction.List:
                    msg = $"Listed {(int)occs.Count} block occurrence(s) in '{hostDesc}'.";
                    break;

                case SketchBlockOccurrenceAction.Move:
                {
                    dynamic target = ResolveCollectionItemByNameOrIndex(occs, request.OccurrenceNameOrIndex!, "SketchBlockOccurrence");
                    string name = ComInterop.TryGetName(target, request.OccurrenceNameOrIndex!.Trim());
                    target.SetOrigin(SeConstants.MmToM(request.OriginXMm!.Value), SeConstants.MmToM(request.OriginYMm!.Value));
                    var (rx, ry) = ReadBlockOccurrenceOriginMm((object)target);
                    if (Math.Abs(rx - request.OriginXMm.Value) > 0.05 || Math.Abs(ry - request.OriginYMm.Value) > 0.05)
                        throw new InvalidOperationException($"Move readback ({rx:F2}, {ry:F2}) mm did not match requested ({request.OriginXMm.Value:F2}, {request.OriginYMm.Value:F2}) mm.");
                    msg = $"Moved block occurrence '{name}' to ({rx:F2}, {ry:F2}) mm.";
                    break;
                }

                case SketchBlockOccurrenceAction.Transform:
                {
                    dynamic target = ResolveCollectionItemByNameOrIndex(occs, request.OccurrenceNameOrIndex!, "SketchBlockOccurrence");
                    string name = ComInterop.TryGetName(target, request.OccurrenceNameOrIndex!.Trim());
                    if (request.Scale.HasValue)
                    {
                        double currentScale = Convert.ToDouble(target.ScaleFactor);
                        if (currentScale <= 0)
                            throw new InvalidOperationException($"Current ScaleFactor ({currentScale}) on '{name}' is non-positive.");
                        double relScale = request.Scale.Value / currentScale;
                        if (Math.Abs(relScale - 1.0) > 1e-9)
                            ComInterop.Invoke((object)target, "Scale", _logger, relScale);
                        double readScale = Convert.ToDouble(target.ScaleFactor);
                        double scaleTol = Math.Max(1e-4, 1e-3 * request.Scale.Value);
                        if (Math.Abs(readScale - request.Scale.Value) > scaleTol)
                            throw new InvalidOperationException($"ScaleFactor readback {readScale:G4} did not match requested {request.Scale.Value:G4}.");
                    }
                    if (request.RotationDeg.HasValue)
                    {
                        double currentRad = Convert.ToDouble(target.RotationAngle);
                        double desiredRad = SeConstants.DegToRad(request.RotationDeg.Value);
                        double deltaRad = desiredRad - currentRad;
                        if (Math.Abs(deltaRad) > 1e-9)
                        {
                            var (oxMm, oyMm) = ReadBlockOccurrenceOriginMm((object)target);
                            ComInterop.Invoke((object)target, "Rotate", _logger, deltaRad, SeConstants.MmToM(oxMm), SeConstants.MmToM(oyMm));
                        }
                        double readDeg = SeConstants.RadToDeg(Convert.ToDouble(target.RotationAngle));
                        double wrapped = ((readDeg - request.RotationDeg.Value + 540.0) % 360.0 + 360.0) % 360.0 - 180.0;
                        if (Math.Abs(wrapped) > 0.1)
                            throw new InvalidOperationException($"RotationAngle readback {readDeg:F2}° did not match requested {request.RotationDeg.Value:F2}°.");
                    }
                    msg = $"Transformed block occurrence '{name}' (scale={Convert.ToDouble(target.ScaleFactor):G4}, rot={SeConstants.RadToDeg(Convert.ToDouble(target.RotationAngle)):F1}°).";
                    break;
                }

                case SketchBlockOccurrenceAction.SetLabel:
                {
                    dynamic target = ResolveCollectionItemByNameOrIndex(occs, request.OccurrenceNameOrIndex!, "SketchBlockOccurrence");
                    string name = ComInterop.TryGetName(target, request.OccurrenceNameOrIndex!.Trim());
                    string displayed = SetOccurrenceLabelValue((object)target, request.LabelName!.Trim(), request.LabelValue!);
                    msg = $"Set label '{request.LabelName.Trim()}' = '{displayed}' on block occurrence '{name}'.";
                    break;
                }

                case SketchBlockOccurrenceAction.Unblock:
                {
                    dynamic target = ResolveCollectionItemByNameOrIndex(occs, request.OccurrenceNameOrIndex!, "SketchBlockOccurrence");
                    string name = ComInterop.TryGetName(target, request.OccurrenceNameOrIndex!.Trim());
                    int expectedViewGeom = 0;
                    try { expectedViewGeom = Count2DGeometry((object)target.BlockView, tryMode: true, $"{name}.BlockView"); }
                    catch (Exception ex) { _logger.LogDebug(ex, "Could not inspect BlockView geometry count before Unblock on '{Name}'.", name); }

                    int occBefore = (int)occs.Count;
                    int geomBefore = Count2DGeometry((object)hostProfile, tryMode: false, hostDesc);
                    target.Unblock();
                    int occAfter = (int)occs.Count;
                    int geomAfter = Count2DGeometry((object)hostProfile, tryMode: false, hostDesc);
                    if (occAfter >= occBefore)
                        throw new InvalidOperationException($"Unblock on '{name}' did not decrement BlockOccurrences.Count (remained {occAfter}).");
                    if (expectedViewGeom > 0 && geomAfter <= geomBefore)
                        throw new InvalidOperationException($"Unblock on '{name}' did not release 2D geometry into host profile (expected +{expectedViewGeom}, count remained {geomAfter}).");
                    msg = $"Unblocked '{name}' into host profile '{hostDesc}' (geometry {geomBefore} -> {geomAfter}, remaining occurrences={occAfter}).";
                    break;
                }

                case SketchBlockOccurrenceAction.Delete:
                {
                    dynamic target = ResolveCollectionItemByNameOrIndex(occs, request.OccurrenceNameOrIndex!, "SketchBlockOccurrence");
                    string name = ComInterop.TryGetName(target, request.OccurrenceNameOrIndex!.Trim());
                    int occBefore = (int)occs.Count;
                    target.Delete();
                    int occAfter = (int)occs.Count;
                    if (occAfter >= occBefore)
                        throw new InvalidOperationException($"Deleting block occurrence '{name}' did not decrement BlockOccurrences.Count (remained {occAfter}).");
                    msg = $"Deleted block occurrence '{name}' from '{hostDesc}' ({occAfter} remaining).";
                    break;
                }

                default:
                    throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported SketchBlockOccurrenceAction '{request.Action}'.");
            }

            int finalCount = (int)occs.Count;
            var infos = new List<SketchBlockOccurrenceInfo>(finalCount);
            for (int i = 1; i <= finalCount; i++)
                infos.Add(ReadBlockOccurrenceInfo((object)occs.Item(i), i));

            return new SketchBlockOccurrenceResult(infos.Count, infos, msg);
        }, ct);
    }

    // === Helpers ===

    private static void ValidateBlockGeometry2D(BlockGeometry2D? geom, string paramName)
    {
        if (geom is null) return;
        if (geom.LinesMm is not null)
        {
            for (int i = 0; i < geom.LinesMm.Count; i++)
                ValidateLineSegment2D(geom.LinesMm[i], $"{paramName}.LinesMm[{i}]");
        }
        if (geom.CirclesMm is not null)
        {
            for (int i = 0; i < geom.CirclesMm.Count; i++)
            {
                var c = geom.CirclesMm[i] ?? throw new ArgumentException($"{paramName}.CirclesMm[{i}] cannot be null.", paramName);
                if (!double.IsFinite(c.CenterXMm) || !double.IsFinite(c.CenterYMm) || !double.IsFinite(c.DiameterMm) || c.DiameterMm <= 0)
                    throw new ArgumentOutOfRangeException(paramName, $"{paramName}.CirclesMm[{i}] must have finite center and positive diameter.");
            }
        }
        if (geom.PolygonsMm is not null)
        {
            for (int i = 0; i < geom.PolygonsMm.Count; i++)
            {
                var poly = geom.PolygonsMm[i] ?? throw new ArgumentException($"{paramName}.PolygonsMm[{i}] cannot be null.", paramName);
                if (poly.Count < 3)
                    throw new ArgumentException($"{paramName}.PolygonsMm[{i}] requires at least 3 points.", paramName);
                SketchProfileBuilder.PrepareClosedPolygonMm(poly);
            }
        }
    }

    private void CloneBlockViewContents(object srcViewObj, object dstViewObj, string label)
    {
        dynamic src = srcViewObj;
        dynamic dst = dstViewObj;

        int unsupportedArcs = GetCollectionCount(srcViewObj, "Arcs2d");
        int unsupportedEllipses = GetCollectionCount(srcViewObj, "Ellipses2d");
        int unsupportedSplines = GetCollectionCount(srcViewObj, "BSplineCurves2d");
        int unsupportedNested = GetCollectionCount(srcViewObj, "BlockOccurrences");
        if (unsupportedArcs > 0 || unsupportedEllipses > 0 || unsupportedSplines > 0 || unsupportedNested > 0)
        {
            throw new NotSupportedException(
                $"Cannot clone block view '{label}' in-document because it contains unsupported entities (arcs={unsupportedArcs}, ellipses={unsupportedEllipses}, splines={unsupportedSplines}, nestedBlocks={unsupportedNested}). Only Lines2d, Circles2d, and BlockLabels are cloned in-document.");
        }

        int lc = GetCollectionCount(srcViewObj, "Lines2d");
        for (int i = 1; i <= lc; i++)
        {
            object l = (object)src.Lines2d.Item(i);
            object?[] sArgs = [0.0, 0.0];
            object?[] eArgs = [0.0, 0.0];
            ComInterop.InvokeByRef(l, "GetStartPoint", [0, 1], sArgs);
            ComInterop.InvokeByRef(l, "GetEndPoint", [0, 1], eArgs);
            dst.Lines2d.AddBy2Points(
                Convert.ToDouble(sArgs[0]), Convert.ToDouble(sArgs[1]),
                Convert.ToDouble(eArgs[0]), Convert.ToDouble(eArgs[1]));
        }

        int cc = GetCollectionCount(srcViewObj, "Circles2d");
        for (int i = 1; i <= cc; i++)
        {
            dynamic c = src.Circles2d.Item(i);
            object?[] cArgs = [0.0, 0.0];
            ComInterop.InvokeByRef((object)c, "GetCenterPoint", [0, 1], cArgs);
            dst.Circles2d.AddByCenterRadius(
                Convert.ToDouble(cArgs[0]), Convert.ToDouble(cArgs[1]),
                Convert.ToDouble(c.Radius));
        }

        int lblCount = GetCollectionCount(srcViewObj, "BlockLabels");
        for (int i = 1; i <= lblCount; i++)
        {
            dynamic sl = src.BlockLabels.Item(i);
            object?[] oArgs = [0.0, 0.0];
            ComInterop.InvokeByRef((object)sl, "GetOrigin", [0, 1], oArgs);
            ComInterop.Invoke(
                (object)dst.BlockLabels, "Add", _logger,
                ComInterop.SanitizeBstr((object?)sl.Name),
                ComInterop.SanitizeBstr((object?)sl.Value),
                ComInterop.SanitizeBstr((object?)sl.Description),
                Convert.ToDouble(oArgs[0]),
                Convert.ToDouble(oArgs[1]),
                Convert.ToInt32(sl.OriginLocation),
                Convert.ToBoolean(sl.VisibleInOccurrence),
                Convert.ToBoolean(sl.Global),
                Convert.ToBoolean(sl.Prompt),
                Convert.ToBoolean(sl.PositionLocked),
                Convert.ToDouble(sl.Angle));
        }

        int dstLines = GetCollectionCount(dstViewObj, "Lines2d");
        int dstCircles = GetCollectionCount(dstViewObj, "Circles2d");
        int dstLabels = GetCollectionCount(dstViewObj, "BlockLabels");
        if (dstLines != lc || dstCircles != cc || dstLabels != lblCount)
        {
            throw new InvalidOperationException(
                $"Cloned block view '{label}' fidelity mismatch (lines {lc}->{dstLines}, circles {cc}->{dstCircles}, labels {lblCount}->{dstLabels}).");
        }
    }

    private static (int LinesAdded, int CirclesAdded) Populate2DGeometry(object target2dObj, BlockGeometry2D geom, List<object>? addedTracker = null)
    {
        dynamic target = target2dObj;
        int linesAdded = 0;
        int circlesAdded = 0;

        if (geom.LinesMm is not null)
        {
            foreach (var seg in geom.LinesMm)
            {
                object line = (object)target.Lines2d.AddBy2Points(
                    SeConstants.MmToM(seg.StartMm.X), SeConstants.MmToM(seg.StartMm.Y),
                    SeConstants.MmToM(seg.EndMm.X), SeConstants.MmToM(seg.EndMm.Y));
                addedTracker?.Add(line);
                linesAdded++;
            }
        }

        if (geom.CirclesMm is not null)
        {
            foreach (var c in geom.CirclesMm)
            {
                object circle = (object)target.Circles2d.AddByCenterRadius(
                    SeConstants.MmToM(c.CenterXMm), SeConstants.MmToM(c.CenterYMm),
                    SeConstants.MmToM(c.DiameterMm / 2.0));
                addedTracker?.Add(circle);
                circlesAdded++;
            }
        }

        if (geom.PolygonsMm is not null)
        {
            foreach (var poly in geom.PolygonsMm)
            {
                var ordered = SketchProfileBuilder.PrepareClosedPolygonMm(poly);
                var lines = new List<object>(ordered.Count);
                for (int i = 0; i < ordered.Count; i++)
                {
                    var p1 = ordered[i];
                    var p2 = ordered[(i + 1) % ordered.Count];
                    if (double.Hypot(p2.X - p1.X, p2.Y - p1.Y) < 1e-6) continue;
                    object line = (object)target.Lines2d.AddBy2Points(
                        SeConstants.MmToM(p1.X), SeConstants.MmToM(p1.Y),
                        SeConstants.MmToM(p2.X), SeConstants.MmToM(p2.Y));
                    lines.Add(line);
                    addedTracker?.Add(line);
                    linesAdded++;
                }
                if (lines.Count >= 3)
                {
                    dynamic rels = target.Relations2d;
                    for (int i = 0; i < lines.Count; i++)
                        rels.AddKeypoint(lines[i], SeConstants.IgLineEnd, lines[(i + 1) % lines.Count], SeConstants.IgLineStart, true);
                }
            }
        }

        return (linesAdded, circlesAdded);
    }

    private static (dynamic Profile, string Description) ResolveHostProfile(
        object docObj,
        bool isAssy,
        string? nameOrIndex,
        bool targetComponentSketch)
    {
        dynamic doc = docObj;
        if (isAssy)
        {
            dynamic layouts = doc.Layouts;
            int count = (int)layouts.Count;
            if (count == 0)
                throw new InvalidOperationException("Assembly contains no Layouts. Call cad_create_assembly_layout first.");
            dynamic lay = string.IsNullOrWhiteSpace(nameOrIndex)
                ? layouts.Item(count)
                : ResolveCollectionItemByNameOrIndex(layouts, nameOrIndex!, "Layout");
            dynamic prof = lay.Profile ?? throw new InvalidOperationException("Resolved assembly layout has a null Profile.");
            return (prof, ComInterop.TryGetName(lay, "Layout"));
        }

        if (targetComponentSketch)
        {
            dynamic csColl = doc.ComponentSketches;
            int count = (int)csColl.Count;
            if (count == 0)
                throw new InvalidOperationException("Document contains no ComponentSketches. Call cad_manage_component_sketch (Add) first.");
            dynamic cs = string.IsNullOrWhiteSpace(nameOrIndex)
                ? csColl.Item(count)
                : ResolveCollectionItemByNameOrIndex(csColl, nameOrIndex!, "ComponentSketch");
            if ((int)cs.Profiles.Count == 0)
                throw new InvalidOperationException("Resolved ComponentSketch contains 0 profiles.");
            return (cs.Profiles.Item(1), ComInterop.TryGetName(cs, "ComponentSketch"));
        }

        dynamic skColl = doc.Sketches;
        int skCount = (int)skColl.Count;
        if (skCount == 0)
            throw new InvalidOperationException("Document contains no standalone Sketches. Call cad_create_sketch first or pass createSketchPlane.");
        dynamic sk = string.IsNullOrWhiteSpace(nameOrIndex)
            ? skColl.Item(skCount)
            : ResolveCollectionItemByNameOrIndex(skColl, nameOrIndex!, "Sketch");
        if ((int)sk.Profiles.Count == 0)
            throw new InvalidOperationException("Resolved Sketch contains 0 profiles.");
        return (sk.Profiles.Item(1), ComInterop.TryGetName(sk, "Sketch"));
    }

    private static string SetOccurrenceLabelValue(object occObj, string labelName, string newValue)
    {
        dynamic occ = occObj;
        dynamic lblOccs = occ.BlockLabelOccurrences;
        int count = (int)lblOccs.Count;
        var available = new List<string>(count);
        for (int i = 1; i <= count; i++)
        {
            dynamic lo = lblOccs.Item(i);
            string n = ComInterop.SanitizeBstr((object?)lo.Name);
            available.Add(n);
            if (string.Equals(n, labelName, StringComparison.OrdinalIgnoreCase))
            {
                lo.Value = newValue;
                string readVal = ComInterop.SanitizeBstr((object?)lo.Value);
                if (!string.Equals(readVal, newValue.Trim(), StringComparison.Ordinal))
                    throw new InvalidOperationException($"Block label '{labelName}' Value readback '{readVal}' did not match requested '{newValue}' (label may be locked/global).");
                return ComInterop.SanitizeBstr((object?)lo.DisplayedText);
            }
        }
        throw new KeyNotFoundException($"Block label '{labelName}' not found on occurrence. Available labels: [{string.Join(", ", available)}].");
    }

    private static (double XM, double YM) ReadOriginM(object viewOrOccObj)
    {
        object?[] args = [0.0, 0.0];
        ComInterop.InvokeByRef(viewOrOccObj, "GetOrigin", [0, 1], args);
        return (Convert.ToDouble(args[0]), Convert.ToDouble(args[1]));
    }

    private static (double XMm, double YMm) ReadBlockOccurrenceOriginMm(object occObj)
    {
        var (xm, ym) = ReadOriginM(occObj);
        return (SeConstants.MToMm(xm), SeConstants.MToMm(ym));
    }

    private static string GetStrictName(object comObj, string context)
    {
        dynamic d = comObj;
        string name = ComInterop.SanitizeBstr((object?)d.Name);
        if (string.IsNullOrWhiteSpace(name))
            throw new InvalidOperationException($"Solid Edge returned an empty Name for {context}.");
        return name;
    }

    private SketchBlockOccurrenceInfo ReadBlockOccurrenceInfo(object occObj, int index)
    {
        dynamic occ = occObj;
        string name = ComInterop.TryGetName(occ, $"BlockOcc_{index}");
        string blockName = "";
        try { blockName = ComInterop.TryGetName(occ.Block, ""); }
        catch (Exception ex) { _logger.LogDebug(ex, "Could not read Block name for occurrence '{Name}'.", name); }
        string viewName = "";
        try { viewName = ComInterop.TryGetName(occ.BlockView, ""); }
        catch (Exception ex) { _logger.LogDebug(ex, "Could not read BlockView name for occurrence '{Name}'.", name); }

        var (ox, oy) = ReadBlockOccurrenceOriginMm(occObj);
        double scale = Convert.ToDouble(occ.ScaleFactor);
        double rotDeg = SeConstants.RadToDeg(Convert.ToDouble(occ.RotationAngle));

        var labels = new List<SketchBlockLabelInfo>();
        dynamic lblOccs = occ.BlockLabelOccurrences;
        int lc = (int)lblOccs.Count;
        for (int i = 1; i <= lc; i++)
        {
            dynamic lo = lblOccs.Item(i);
            labels.Add(new SketchBlockLabelInfo(
                ComInterop.SanitizeBstr((object?)lo.Name),
                ComInterop.SanitizeBstr((object?)lo.Value),
                ComInterop.SanitizeBstr((object?)lo.DisplayedText),
                ComInterop.SanitizeBstr((object?)lo.Description)));
        }

        return new SketchBlockOccurrenceInfo(
            index, name, blockName, viewName,
            Math.Round(ox, 4), Math.Round(oy, 4),
            Math.Round(scale, 6), Math.Round(rotDeg, 4),
            labels);
    }

    private IReadOnlyList<ComponentSketchInfo> ReadComponentSketches(object compSketchesObj)
    {
        dynamic coll = compSketchesObj;
        int count = (int)coll.Count;
        var list = new List<ComponentSketchInfo>(count);
        for (int i = 1; i <= count; i++)
        {
            dynamic cs = coll.Item(i);
            string name = ComInterop.TryGetName(cs, $"ComponentSketch_{i}");
            int profCount = GetCollectionCount((object)cs, "Profiles");
            int lines = 0, circles = 0, blockOccs = 0;
            for (int p = 1; p <= profCount; p++)
            {
                dynamic prof = cs.Profiles.Item(p);
                lines += TryCollectionCount(() => prof.Lines2d, $"{name}.Profiles[{p}].Lines2d");
                circles += TryCollectionCount(() => prof.Circles2d, $"{name}.Profiles[{p}].Circles2d");
                blockOccs += TryCollectionCount(() => prof.BlockOccurrences, $"{name}.Profiles[{p}].BlockOccurrences");
            }
            list.Add(new ComponentSketchInfo(i, name, profCount, lines, circles, blockOccs));
        }
        return list;
    }

    private int Count2DGeometry(object target2dObj, bool tryMode, string context)
    {
        if (!tryMode)
        {
            return GetCollectionCount(target2dObj, "Lines2d")
                 + GetCollectionCount(target2dObj, "Circles2d")
                 + GetCollectionCount(target2dObj, "Arcs2d")
                 + GetCollectionCount(target2dObj, "Ellipses2d")
                 + GetCollectionCount(target2dObj, "BSplineCurves2d");
        }

        dynamic t = target2dObj;
        return TryCollectionCount(() => t.Lines2d, $"{context}.Lines2d")
             + TryCollectionCount(() => t.Circles2d, $"{context}.Circles2d")
             + TryCollectionCount(() => t.Arcs2d, $"{context}.Arcs2d")
             + TryCollectionCount(() => t.Ellipses2d, $"{context}.Ellipses2d")
             + TryCollectionCount(() => t.BSplineCurves2d, $"{context}.BSplineCurves2d");
    }

    private static int GetCollectionCount(object owner, string propertyName)
    {
        object? coll = GetPropertyValue(owner, propertyName)
            ?? throw new InvalidOperationException($"Property '{propertyName}' returned null.");
        dynamic d = coll;
        return (int)d.Count;
    }

    private int TryCollectionCount(Func<dynamic?> getter, string label)
    {
        try
        {
            dynamic? coll = getter();
            return coll is null ? 0 : (int)coll.Count;
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Could not read count for '{Label}'.", label);
            return 0;
        }
    }

    private static string FormatLayoutStatus(int code) => code switch
    {
        SeConstants.SeLayoutAddedNewLayout => "AddedNewLayout",
        SeConstants.SeLayoutReturnedExistingLayout => "ReturnedExistingLayout",
        SeConstants.SeLayoutFailedBecauseOfExisting => "FailedBecauseOfExisting",
        _ => $"Unknown({code})"
    };
}
