using System.Runtime.InteropServices;
using CadMcp.Core.Models;
using CadMcp.SolidEdge.Interop;
using CadMcp.SolidEdge.Resolution;
using CadMcp.SolidEdge.Topology;
using Microsoft.Extensions.Logging;

namespace CadMcp.SolidEdge;

public sealed partial class SolidEdgeBackend
{
    public Task<MassPropertiesResult> GetMassPropertiesAsync(double densityGramsPerCm3 = 7.85, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (!double.IsFinite(densityGramsPerCm3) || densityGramsPerCm3 <= 0)
                throw new ArgumentOutOfRangeException(nameof(densityGramsPerCm3), "Density must be a finite positive number.");

            dynamic doc = GetActiveDoc();
            int docType = Convert.ToInt32(doc.Type);

            if (docType is SeConstants.IgAssemblyDocument or SeConstants.IgSyncAssemblyDocument)
            {
                return ComputeAssemblyMassProperties((object)doc, densityGramsPerCm3);
            }

            dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);
            double densityKgM3 = densityGramsPerCm3 * 1000.0;
            double volume = 0, area = 0, mass = 0, relAcc = 0;
            int status = 0;
            Array cog = Array.CreateInstance(typeof(double), 3);
            Array cov = Array.CreateInstance(typeof(double), 3);
            Array gmoi = Array.CreateInstance(typeof(double), 6);
            Array pmoi = Array.CreateInstance(typeof(double), 3);
            Array paxes = Array.CreateInstance(typeof(double), 9);
            Array rg = Array.CreateInstance(typeof(double), 3);

            model.ComputePhysicalProperties(
                densityKgM3, 0.01,
                ref volume, ref area, ref mass,
                ref cog, ref cov, ref gmoi, ref pmoi, ref paxes, ref rg,
                ref relAcc, ref status);

            if (status == SeConstants.SePhysicalPropertiesStatusNone)
                throw new InvalidOperationException("Solid Edge ComputePhysicalProperties returned sePhysicalPropertiesStatus_None (physical properties could not be computed).");

            return new MassPropertiesResult(
                VolumeCubicMm: Math.Round(volume * 1e9, 4),
                SurfaceAreaSquareMm: Math.Round(area * 1e6, 4),
                MassGrams: Math.Round(mass * 1000.0, 4),
                DensityGramsPerCm3: densityGramsPerCm3,
                CenterOfGravityMm: TopologyQueryService.ToPoint3DMm(cog));
        }, ct);

    private MassPropertiesResult ComputeAssemblyMassProperties(object assyObj, double densityGramsPerCm3)
    {
        dynamic assy = assyObj;
        dynamic pp = assy.PhysicalProperties;
        pp.Update();

        double[] d0 = [];
        object?[] args =
        [
            0.0, 0.0, 0.0,
            d0, d0, d0, d0, d0, d0, d0, d0,
            false, false
        ];
        ComInterop.InvokeByRef((object)pp, "GetAssemblyPhysicalProperties", [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12], _logger, args);

        double massKg = Convert.ToDouble(args[0]);
        double volumeM3 = Convert.ToDouble(args[1]);
        double areaM2 = Convert.ToDouble(args[2]);
        bool isSick = args[11] is true;
        bool updateStatus = args[12] is true;

        if (isSick)
            throw new InvalidOperationException("Solid Edge reported IsSick=true while computing assembly physical properties.");
        if (!updateStatus)
            throw new InvalidOperationException("Solid Edge reported UpdateStatus=false while computing assembly physical properties (geometry may be stale or invalid).");
        if (!double.IsFinite(volumeM3) || volumeM3 <= 0)
            throw new InvalidOperationException($"Assembly contains no computable solid geometry (PhysicalProperties volume={volumeM3}).");
        if (!double.IsFinite(massKg) || massKg < 0)
            throw new InvalidOperationException($"Solid Edge returned invalid assembly mass ({massKg} kg).");
        if (!double.IsFinite(areaM2))
            throw new InvalidOperationException($"Solid Edge returned non-finite assembly surface area ({areaM2} m²).");

        var cogArray = (massKg > 0 ? args[3] : args[4]) as Array;
        if (cogArray is not { Length: >= 3 })
            throw new InvalidOperationException("Solid Edge GetAssemblyPhysicalProperties returned a missing or incomplete center-of-mass/volume array.");
        Point3D cogMm = TopologyQueryService.ToPoint3DMm(cogArray);

        double effDensityGcm3 = massKg > 0 ? Math.Round((massKg / volumeM3) / 1000.0, 4) : densityGramsPerCm3;
        double massGrams = massKg > 0 ? massKg * 1000.0 : volumeM3 * densityGramsPerCm3 * 1e6;
        // Verified SE 2026 quirk: GetAssemblyPhysicalProperties returns Area=-1 for assemblies.
        double areaMm2 = areaM2 >= 0 ? Math.Round(areaM2 * 1e6, 4) : 0.0;

        return new MassPropertiesResult(
            VolumeCubicMm: Math.Round(volumeM3 * 1e9, 4),
            SurfaceAreaSquareMm: areaMm2,
            MassGrams: Math.Round(massGrams, 4),
            DensityGramsPerCm3: effDensityGcm3,
            CenterOfGravityMm: cogMm);
    }

    public Task<BoundingBoxResult> GetBoundingBoxAsync(CancellationToken ct = default) =>
        GetBoundingBoxAsync(includeHidden: false, includePerOccurrence: false, ct);

    public Task<BoundingBoxResult> GetBoundingBoxAsync(bool includeHidden, CancellationToken ct = default) =>
        GetBoundingBoxAsync(includeHidden, includePerOccurrence: false, ct);

    public Task<BoundingBoxResult> GetBoundingBoxAsync(bool includeHidden, bool includePerOccurrence, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActiveDoc();
            int docType = Convert.ToInt32(doc.Type);

            if (docType is SeConstants.IgAssemblyDocument or SeConstants.IgSyncAssemblyDocument)
            {
                var contributions = new List<RawOccurrenceBox>();
                CollectAssemblyOccurrenceBoxes((object)doc.Occurrences, includeHidden, parentPath: null, depth: 0, isSubOccurrenceLevel: false, parentVisible: true, contributions);

                if (contributions.Count == 0)
                    throw new InvalidOperationException(includeHidden
                        ? "Assembly contains no occurrences with computable geometry."
                        : "Assembly contains no visible occurrences with computable geometry.");

                return AggregateAssemblyBoundingBox(contributions, includePerOccurrence);
            }

            dynamic body = ReferenceResolver.GetPrimaryModel(doc, requireBody: true).Body;
            Array minPt = Array.CreateInstance(typeof(double), 3);
            Array maxPt = Array.CreateInstance(typeof(double), 3);
            body.GetExactRange(ref minPt, ref maxPt);

            var min = TopologyQueryService.ToPoint3DMm(minPt);
            var max = TopologyQueryService.ToPoint3DMm(maxPt);

            return new BoundingBoxResult(
                MinMm: min,
                MaxMm: max,
                SizeXMm: Math.Round(max.X - min.X, 4),
                SizeYMm: Math.Round(max.Y - min.Y, 4),
                SizeZMm: Math.Round(max.Z - min.Z, 4));
        }, ct);

    internal readonly record struct RawOccurrenceBox(
        string OccurrenceName,
        string OccurrencePath,
        double MinXM,
        double MinYM,
        double MinZM,
        double MaxXM,
        double MaxYM,
        double MaxZM,
        bool Visible,
        bool IsSubassembly);

    private void CollectAssemblyOccurrenceBoxes(
        object occsObj,
        bool includeHidden,
        string? parentPath,
        int depth,
        bool isSubOccurrenceLevel,
        bool parentVisible,
        List<RawOccurrenceBox> results)
    {
        const int maxRecursionDepth = 16;
        if (depth > maxRecursionDepth)
            return;

        dynamic occs = occsObj;

        int count;
        try { count = (int)occs.Count; }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Could not read Occurrences.Count at depth {Depth}.", depth);
            return;
        }

        for (int i = 1; i <= count; i++)
        {
            dynamic occ;
            try { occ = occs.Item(i); }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Could not access Occurrence[{Index}] at depth {Depth}.", i, depth);
                continue;
            }

            bool suppressed = false;
            try
            {
                suppressed = isSubOccurrenceLevel
                    ? (bool)occ.ThisAsOccurrence.Suppressed
                    : (bool)occ.Suppressed;
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Could not read Suppressed on Occurrence[{Index}] at depth {Depth}.", i, depth);
            }
            if (suppressed) continue;

            bool localVisible = true;
            try { localVisible = (bool)occ.Visible; }
            catch (Exception ex) { _logger.LogDebug(ex, "Could not read Occurrence[{Index}].Visible at depth {Depth}.", i, depth); }
            bool effectiveVisible = parentVisible && localVisible;
            if (!includeHidden && !effectiveVisible) continue;

            string occName = ComInterop.TryGetName(occ, $"Occurrence_{i}");
            string occPath = string.IsNullOrEmpty(parentPath) ? occName : $"{parentPath} / {occName}";

            bool isSub = false;
            try { isSub = (bool)occ.Subassembly; }
            catch (Exception ex) { _logger.LogDebug(ex, "Could not read Subassembly flag on '{Path}'.", occPath); }

            if (isSub && depth < maxRecursionDepth)
            {
                bool traversedSubOccurrences = false;
                try
                {
                    dynamic? subOccs = occ.SubOccurrences;
                    if (subOccs is not null && (int)subOccs.Count > 0)
                    {
                        traversedSubOccurrences = true;
                        CollectAssemblyOccurrenceBoxes((object)subOccs, includeHidden, occPath, depth + 1, isSubOccurrenceLevel: true, effectiveVisible, results);
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogDebug(ex, "SubOccurrences traversal failed for '{Path}'; falling back to subassembly GetRangeBox.", occPath);
                }

                // Only fall back to the subassembly's own GetRangeBox when SubOccurrences could not be
                // enumerated or was empty — never when child occurrences existed and were excluded as hidden/suppressed.
                if (traversedSubOccurrences)
                    continue;
            }

            if (TryReadOccurrenceRangeBoxM((object)occ, occPath, out double minX, out double minY, out double minZ, out double maxX, out double maxY, out double maxZ))
            {
                results.Add(new RawOccurrenceBox(occName, occPath, minX, minY, minZ, maxX, maxY, maxZ, effectiveVisible, isSub));
            }
        }
    }

    private bool TryReadOccurrenceRangeBoxM(
        object occObj,
        string occPath,
        out double minX, out double minY, out double minZ,
        out double maxX, out double maxY, out double maxZ)
    {
        minX = minY = minZ = maxX = maxY = maxZ = 0;
        double[]? occMin = new double[3];
        double[]? occMax = new double[3];
        try
        {
            object[] rangeArgs = [occMin, occMax];
            ComInterop.InvokeByRef(occObj, "GetRangeBox", [0, 1], _logger, rangeArgs);
            occMin = rangeArgs[0] as double[];
            occMax = rangeArgs[1] as double[];
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "GetRangeBox failed for '{Path}'; skipping.", occPath);
            return false;
        }

        if (occMin is not { Length: >= 3 } || occMax is not { Length: >= 3 } ||
            !double.IsFinite(occMin[0]) || !double.IsFinite(occMin[1]) || !double.IsFinite(occMin[2]) ||
            !double.IsFinite(occMax[0]) || !double.IsFinite(occMax[1]) || !double.IsFinite(occMax[2]))
        {
            return false;
        }

        if (occMax[0] < occMin[0] || occMax[1] < occMin[1] || occMax[2] < occMin[2])
            return false;

        // Skip degenerate empty origin range boxes returned for non-geometric/empty occurrences
        if (occMin[0] == 0 && occMin[1] == 0 && occMin[2] == 0 &&
            occMax[0] == 0 && occMax[1] == 0 && occMax[2] == 0)
            return false;

        minX = occMin[0];
        minY = occMin[1];
        minZ = occMin[2];
        maxX = occMax[0];
        maxY = occMax[1];
        maxZ = occMax[2];
        return true;
    }

    internal static BoundingBoxResult AggregateAssemblyBoundingBox(IReadOnlyList<RawOccurrenceBox> boxes, bool includePerOccurrence)
    {
        if (boxes.Count == 0)
            throw new InvalidOperationException("Assembly contains no occurrences with computable geometry.");

        RawOccurrenceBox xMinOwner = boxes[0], xMaxOwner = boxes[0];
        RawOccurrenceBox yMinOwner = boxes[0], yMaxOwner = boxes[0];
        RawOccurrenceBox zMinOwner = boxes[0], zMaxOwner = boxes[0];

        List<OccurrenceBoundingBox>? perOcc = includePerOccurrence ? new List<OccurrenceBoundingBox>(boxes.Count) : null;

        for (int i = 0; i < boxes.Count; i++)
        {
            var b = boxes[i];
            if (b.MinXM < xMinOwner.MinXM) xMinOwner = b;
            if (b.MaxXM > xMaxOwner.MaxXM) xMaxOwner = b;
            if (b.MinYM < yMinOwner.MinYM) yMinOwner = b;
            if (b.MaxYM > yMaxOwner.MaxYM) yMaxOwner = b;
            if (b.MinZM < zMinOwner.MinZM) zMinOwner = b;
            if (b.MaxZM > zMaxOwner.MaxZM) zMaxOwner = b;

            if (perOcc is not null)
            {
                var oMin = new Point3D(
                    Math.Round(SeConstants.MToMm(b.MinXM), 4),
                    Math.Round(SeConstants.MToMm(b.MinYM), 4),
                    Math.Round(SeConstants.MToMm(b.MinZM), 4));
                var oMax = new Point3D(
                    Math.Round(SeConstants.MToMm(b.MaxXM), 4),
                    Math.Round(SeConstants.MToMm(b.MaxYM), 4),
                    Math.Round(SeConstants.MToMm(b.MaxZM), 4));
                perOcc.Add(new OccurrenceBoundingBox(
                    b.OccurrenceName,
                    b.OccurrencePath,
                    oMin,
                    oMax,
                    Math.Round(oMax.X - oMin.X, 4),
                    Math.Round(oMax.Y - oMin.Y, 4),
                    Math.Round(oMax.Z - oMin.Z, 4),
                    b.Visible,
                    b.IsSubassembly));
            }
        }

        var asmMin = new Point3D(
            Math.Round(SeConstants.MToMm(xMinOwner.MinXM), 4),
            Math.Round(SeConstants.MToMm(yMinOwner.MinYM), 4),
            Math.Round(SeConstants.MToMm(zMinOwner.MinZM), 4));
        var asmMax = new Point3D(
            Math.Round(SeConstants.MToMm(xMaxOwner.MaxXM), 4),
            Math.Round(SeConstants.MToMm(yMaxOwner.MaxYM), 4),
            Math.Round(SeConstants.MToMm(zMaxOwner.MaxZM), 4));

        var extremes = new BoundingBoxExtremes(
            XMin: new BoundingBoxExtremeOwner(asmMin.X, xMinOwner.OccurrenceName, xMinOwner.OccurrencePath),
            XMax: new BoundingBoxExtremeOwner(asmMax.X, xMaxOwner.OccurrenceName, xMaxOwner.OccurrencePath),
            YMin: new BoundingBoxExtremeOwner(asmMin.Y, yMinOwner.OccurrenceName, yMinOwner.OccurrencePath),
            YMax: new BoundingBoxExtremeOwner(asmMax.Y, yMaxOwner.OccurrenceName, yMaxOwner.OccurrencePath),
            ZMin: new BoundingBoxExtremeOwner(asmMin.Z, zMinOwner.OccurrenceName, zMinOwner.OccurrencePath),
            ZMax: new BoundingBoxExtremeOwner(asmMax.Z, zMaxOwner.OccurrenceName, zMaxOwner.OccurrencePath));

        return new BoundingBoxResult(
            MinMm: asmMin,
            MaxMm: asmMax,
            SizeXMm: Math.Round(asmMax.X - asmMin.X, 4),
            SizeYMm: Math.Round(asmMax.Y - asmMin.Y, 4),
            SizeZMm: Math.Round(asmMax.Z - asmMin.Z, 4),
            Extremes: extremes,
            Occurrences: perOcc);
    }

    public Task<OperationResult> SetCameraViewAsync(CameraPreset preset, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (!Enum.IsDefined(preset))
                throw new ArgumentOutOfRangeException(nameof(preset), $"Unsupported camera preset: {preset}.");

            dynamic app = _session.GetApplicationOnSta();
            dynamic doc = GetActiveDoc();
            return WithActiveWindow((object)app, (object)doc, win =>
            {
                dynamic view = win.View;
                (double ex, double ey, double ez, double ux, double uy, double uz) = preset switch
                {
                    CameraPreset.Front => (0, -1, 0, 0, 0, 1),
                    CameraPreset.Back => (0, 1, 0, 0, 0, 1),
                    CameraPreset.Top => (0, 0, 1, 0, 1, 0),
                    CameraPreset.Bottom => (0, 0, -1, 0, -1, 0),
                    CameraPreset.Left => (-1, 0, 0, 0, 0, 1),
                    CameraPreset.Right => (1, 0, 0, 0, 0, 1),
                    _ => (1, -1, 1, -0.408248, 0.408248, 0.816497)
                };
                view.SetCamera(ex, ey, ez, 0, 0, 0, ux, uy, uz, false, 1.0);
                view.Fit();
                view.Update();
                try { app.DoIdle(); }
                catch (Exception ex2) { _logger.LogDebug(ex2, "app.DoIdle() threw after SetCamera."); }
                return new OperationResult(true, $"Camera aligned to {preset} view.");
            });
        }, ct);

    public Task<ScreenshotResult> CaptureViewportAsync(string outputPath, int width = 1280, int height = 720, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (string.IsNullOrWhiteSpace(outputPath))
                throw new ArgumentException("Output path cannot be empty.", nameof(outputPath));
            if (width <= 0 || height <= 0)
                throw new ArgumentOutOfRangeException(width <= 0 ? nameof(width) : nameof(height), "Viewport capture width and height must be positive integers.");

            dynamic app = _session.GetApplicationOnSta();
            dynamic doc = GetActiveDoc();
            return WithActiveWindow((object)app, (object)doc, (win, windowStateChanged) =>
            {
                dynamic view = win.View;
                view.Fit();
                view.Update();
                try { app.DoIdle(); }
                catch (Exception ex) { _logger.LogDebug(ex, "app.DoIdle() threw before SaveAsImage."); }

                // Give Solid Edge's OpenGL swapchain one frame to paint after un-hiding or restoring.
                if (windowStateChanged)
                {
                    Thread.Sleep(150);
                    view.Update();
                    try { app.DoIdle(); }
                    catch (Exception ex) { _logger.LogDebug(ex, "app.DoIdle() threw after window restore in CaptureViewport."); }
                }

                string full = Path.GetFullPath(outputPath);
                Directory.CreateDirectory(Path.GetDirectoryName(full)!);

                ComInterop.Invoke((object)view, "SaveAsImage", _logger, full, width, height, Type.Missing, 1.0, 24, SeConstants.SeImageQualityHigh, false);
                long size = ReferenceResolver.EnsureNonEmptyFile(full, "CaptureViewport");
                return new ScreenshotResult(full, width, height, size);
            });
        }, ct);

    private T WithActiveWindow<T>(object appObj, Func<dynamic, T> action) =>
        WithActiveWindow(appObj, (object)GetActiveDoc(), (win, _) => action(win));

    private T WithActiveWindow<T>(object appObj, object targetDocObj, Func<dynamic, T> action) =>
        WithActiveWindow(appObj, targetDocObj, (win, _) => action(win));

    private T WithActiveWindow<T>(object appObj, object targetDocObj, Func<dynamic, bool, T> action)
    {
        dynamic app = appObj;
        string targetKey = GetDocumentIdentityKey(targetDocObj);
        bool wasVisible = true;
        bool wasIconic = false;
        bool wasScreenUpdating = true;
        nint hwnd = 0;

        try { wasVisible = (bool)app.Visible; }
        catch (Exception ex) { _logger.LogDebug(ex, "Could not read app.Visible in WithActiveWindow."); }
        try { wasScreenUpdating = (bool)app.ScreenUpdating; }
        catch (Exception ex) { _logger.LogDebug(ex, "Could not read app.ScreenUpdating in WithActiveWindow."); }
        try { hwnd = (nint)unchecked((uint)Convert.ToInt32(app.hWnd)); }
        catch (Exception ex) { _logger.LogDebug(ex, "Could not read app.hWnd in WithActiveWindow."); }
        if (OperatingSystem.IsWindows() && hwnd != 0)
            wasIconic = IsIconic(hwnd);

        bool windowStateChanged = !wasVisible || wasIconic;
        try
        {
            if (!wasVisible)
                app.Visible = true;
            if (OperatingSystem.IsWindows() && hwnd != 0 && windowStateChanged)
                ShowWindow(hwnd, SwShowNoActivate);

            try { app.ScreenUpdating = true; }
            catch (Exception ex) { _logger.LogDebug(ex, "Could not enable app.ScreenUpdating in WithActiveWindow."); }

            dynamic? win = null;
            try
            {
                win = app.ActiveWindow;
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException($"Solid Edge has no active document window for '{targetKey}'.", ex);
            }
            if (win is null)
                throw new InvalidOperationException($"Solid Edge has no active document window for '{targetKey}'.");

            if (!WindowMatchesDocument(win, targetDocObj, targetKey))
            {
                dynamic? docWin = TryGetDocumentWindow(targetDocObj);
                if (docWin is null)
                    throw new InvalidOperationException(
                        $"Target document '{targetKey}' has no open Solid Edge viewport window (it may be loaded invisibly in memory).");
                win = docWin;
            }

            try { win.Activate(); }
            catch (Exception ex) { _logger.LogDebug(ex, "win.Activate() threw in WithActiveWindow."); }
            try { app.DoIdle(); }
            catch (Exception ex) { _logger.LogDebug(ex, "app.DoIdle() threw in WithActiveWindow."); }

            return action(win, windowStateChanged);
        }
        finally
        {
            if (!wasScreenUpdating)
                try { app.ScreenUpdating = false; }
                catch (Exception ex) { _logger.LogDebug(ex, "Could not restore app.ScreenUpdating=false in WithActiveWindow."); }
            if (wasIconic && OperatingSystem.IsWindows() && hwnd != 0)
                ShowWindow(hwnd, SwShowMinNoActive);
            if (!wasVisible)
                try { app.Visible = false; }
                catch (Exception ex) { _logger.LogDebug(ex, "Could not restore app.Visible=false in WithActiveWindow."); }
        }
    }

    private bool WindowMatchesDocument(dynamic win, object targetDocObj, string targetKey)
    {
        try
        {
            object? winDoc = (object?)win.Document;
            if (winDoc is null) return false;
            return ReferenceEquals(winDoc, targetDocObj) ||
                string.Equals(GetDocumentIdentityKey(winDoc), targetKey, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Could not inspect win.Document in WithActiveWindow.");
            return false;
        }
    }

    private dynamic? TryGetDocumentWindow(object targetDocObj)
    {
        try
        {
            dynamic windows = ((dynamic)targetDocObj).Windows;
            if ((int)windows.Count > 0)
                return windows.Item(1);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Could not read targetDoc.Windows in WithActiveWindow.");
        }
        return null;
    }

    private const int SwShowNoActivate = 4;
    private const int SwShowMinNoActive = 7;

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(nint hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(nint hWnd);

    public Task<ExportResult> ExportAsync(string outputPath, CadExportFormat format, CancellationToken ct = default) =>
        ExportAsync(outputPath, format, chordToleranceMm: null, angleToleranceDeg: null, ct);

    public Task<ExportResult> ExportAsync(
        string outputPath,
        CadExportFormat format,
        double? chordToleranceMm,
        double? angleToleranceDeg,
        CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (string.IsNullOrWhiteSpace(outputPath))
                throw new ArgumentException("Output path cannot be empty.", nameof(outputPath));
            FacetMeshExporter.ValidateToleranceParameters(chordToleranceMm, angleToleranceDeg);
            string seExt = format switch
            {
                CadExportFormat.ParasolidText => ".x_t",
                CadExportFormat.ParasolidBinary => ".x_b",
                CadExportFormat.Step => ".stp",
                CadExportFormat.Stl => ".stl",
                CadExportFormat.ThreeMf => ".3mf",
                CadExportFormat.Iges => ".igs",
                CadExportFormat.Obj => ".obj",
                CadExportFormat.Dxf => ".dxf",
                CadExportFormat.Pdf => ".pdf",
                _ => throw new ArgumentOutOfRangeException(nameof(format), $"Unsupported export format: {format}.")
            };

            dynamic doc = GetActiveDoc();

            string full = Path.GetFullPath(outputPath);
            bool preserveAliasExt =
                (format == CadExportFormat.Step && full.EndsWith(".step", StringComparison.OrdinalIgnoreCase)) ||
                (format == CadExportFormat.Iges && full.EndsWith(".iges", StringComparison.OrdinalIgnoreCase));

            if (!preserveAliasExt && !full.EndsWith(seExt, StringComparison.OrdinalIgnoreCase))
                full = Path.ChangeExtension(full, seExt);

            string dir = Path.GetDirectoryName(full)!;
            Directory.CreateDirectory(dir);

            long bytes;
            string notes;
            if (format is CadExportFormat.ThreeMf or CadExportFormat.Stl or CadExportFormat.Obj)
            {
                double reqChord = chordToleranceMm ?? FacetMeshExporter.DefaultChordToleranceMm;
                double reqAngle = angleToleranceDeg ?? FacetMeshExporter.DefaultAngleToleranceDeg;
                var (bodies, minEffectiveChordMm, maxEffectiveChordMm) = FacetMeshExporter.ExtractDocumentFacets((object)doc, reqChord, reqAngle, _logger);
                MeshExportSummary summary = format switch
                {
                    CadExportFormat.ThreeMf => FacetMeshExporter.WriteThreeMf(full, bodies, minEffectiveChordMm),
                    CadExportFormat.Stl => FacetMeshExporter.WriteBinaryStl(full, bodies, minEffectiveChordMm),
                    CadExportFormat.Obj => FacetMeshExporter.WriteObj(full, bodies, minEffectiveChordMm),
                    _ => throw new InvalidOperationException($"Unexpected mesh format: {format}.")
                };
                bytes = ReferenceResolver.EnsureNonEmptyFile(full, $"Export({format})");
                string chordReport = Math.Abs(maxEffectiveChordMm - minEffectiveChordMm) < 1e-6
                    ? $"{minEffectiveChordMm:G4}"
                    : $"{minEffectiveChordMm:G4}..{maxEffectiveChordMm:G4}";
                notes = $"Exported {format} via Body.GetFacetData (units=mm, bodies={summary.BodyCount}, verts={summary.VertexCount}, tris={summary.TriangleCount}, effectiveChordTolMm={chordReport}, requestedChordMm={reqChord:G4}, requestedAngleDeg={reqAngle:G4}).";
            }
            else if (format == CadExportFormat.Dxf)
            {
                int docType = Convert.ToInt32(doc.Type);
                DxfEntitiesSummary? dxfSummary = null;
                bool projectedFromPlanarFace = false;
                bool flatPatternFallbackUsed = false;
                string tempDxfPath = Path.Combine(dir, $"{Path.GetFileNameWithoutExtension(full)}._se_export_{Guid.NewGuid():N}.dxf");

                try
                {
                    if (docType is SeConstants.IgPartDocument or SeConstants.IgSyncPartDocument &&
                        (int)doc.Models.Count > 0 && !IsPendingNewBody(doc))
                    {
                        dxfSummary = DxfFaceExporter.ExportPrimaryPlanarFaceDxf(doc, tempDxfPath, _logger);
                        projectedFromPlanarFace = true;
                    }
                    else if (docType is SeConstants.IgSheetMetalDocument or SeConstants.IgSyncSheetMetalDocument)
                    {
                        // Try unfolded flat pattern export first; avoid silently overwriting target with a stale file.
                        if ((int)doc.Models.Count > 0 && !IsPendingNewBody(doc))
                        {
                            try
                            {
                                ComInterop.Invoke((object)doc.Models, "SaveAsFlatDXFEx", _logger, tempDxfPath, ComInterop.NullDispatch, ComInterop.NullDispatch, ComInterop.NullDispatch, true);
                                if (File.Exists(tempDxfPath))
                                    dxfSummary = DxfFaceExporter.InspectEntitiesFile(tempDxfPath);
                            }
                            catch (Exception ex)
                            {
                                _logger.LogWarning(ex, "Sheet metal SaveAsFlatDXFEx failed for DXF export; trying document SaveAs / planar face fallback.");
                            }
                        }

                        if (dxfSummary is null || dxfSummary.TotalEntities == 0)
                        {
                            try { if (File.Exists(tempDxfPath)) File.Delete(tempDxfPath); }
                            catch (Exception ex) { _logger.LogDebug(ex, "Could not delete temp DXF '{Path}' before SaveAs fallback.", tempDxfPath); }
                            doc.SaveAs(tempDxfPath);
                            if (File.Exists(tempDxfPath))
                                dxfSummary = DxfFaceExporter.InspectEntitiesFile(tempDxfPath);
                        }

                        if ((dxfSummary is null || dxfSummary.TotalEntities == 0) &&
                            (int)doc.Models.Count > 0 && !IsPendingNewBody(doc))
                        {
                            try { if (File.Exists(tempDxfPath)) File.Delete(tempDxfPath); }
                            catch (Exception ex) { _logger.LogDebug(ex, "Could not delete empty temp DXF '{Path}' before planar fallback.", tempDxfPath); }
                            dxfSummary = DxfFaceExporter.ExportPrimaryPlanarFaceDxf(doc, tempDxfPath, _logger);
                            projectedFromPlanarFace = true;
                            flatPatternFallbackUsed = true;
                        }
                    }
                    else
                    {
                        doc.SaveAs(tempDxfPath);
                    }

                    ReferenceResolver.EnsureNonEmptyFile(tempDxfPath, "Export(Dxf)");
                    dxfSummary ??= DxfFaceExporter.InspectEntitiesFile(tempDxfPath);
                    if (dxfSummary.TotalEntities == 0)
                    {
                        throw new InvalidOperationException(
                            $"Exported DXF '{full}' has an empty ENTITIES section (0 geometric entities). " +
                            "For 3D parts without planar faces, create a 2D Drawing (.dft) or Sheet Metal flat pattern (.psm) before exporting to DXF.");
                    }

                    File.Move(tempDxfPath, full, overwrite: true);
                    bytes = ReferenceResolver.EnsureNonEmptyFile(full, "Export(Dxf)");
                }
                finally
                {
                    if (File.Exists(tempDxfPath))
                    {
                        try { File.Delete(tempDxfPath); }
                        catch (Exception delEx) { _logger.LogDebug(delEx, "Best-effort cleanup of temp DXF '{Path}' failed.", tempDxfPath); }
                    }
                }

                notes = flatPatternFallbackUsed
                    ? $"WARNING: Sheet metal flat pattern unfolding failed; exported 1:1 2D DXF from a single primary planar face instead ({dxfSummary.TotalEntities} entities: {dxfSummary.Lines} LINE, {dxfSummary.Circles} CIRCLE, {dxfSummary.Arcs} ARC) in mm."
                    : projectedFromPlanarFace
                        ? $"Exported 1:1 2D DXF from primary planar face ({dxfSummary.TotalEntities} entities: {dxfSummary.Lines} LINE, {dxfSummary.Circles} CIRCLE, {dxfSummary.Arcs} ARC) in mm."
                        : $"Exported DXF file from Solid Edge ({dxfSummary.TotalEntities} entities: {dxfSummary.Lines} LINE, {dxfSummary.Circles} CIRCLE, {dxfSummary.Arcs} ARC, {dxfSummary.OtherEntities} other).";
            }
            else if (preserveAliasExt)
            {
                string tempSePath = Path.Combine(dir, $"{Path.GetFileNameWithoutExtension(full)}._se_export_{Guid.NewGuid():N}{seExt}");
                try
                {
                    doc.SaveAs(tempSePath);
                    ReferenceResolver.EnsureNonEmptyFile(tempSePath, $"Export({format})");
                    File.Move(tempSePath, full, overwrite: true);
                    bytes = ReferenceResolver.EnsureNonEmptyFile(full, $"Export({format})");
                }
                finally
                {
                    if (File.Exists(tempSePath))
                    {
                        try { File.Delete(tempSePath); }
                        catch (Exception ex) { _logger.LogDebug(ex, "Best-effort cleanup of temp export '{Path}' failed.", tempSePath); }
                    }
                    string tempLogPath = Path.ChangeExtension(tempSePath, ".log");
                    if (File.Exists(tempLogPath))
                    {
                        try { File.Delete(tempLogPath); }
                        catch (Exception ex) { _logger.LogDebug(ex, "Best-effort cleanup of temp translator log '{Path}' failed.", tempLogPath); }
                    }
                }
                notes = $"Exported {format} file from Solid Edge.";
            }
            else
            {
                doc.SaveAs(full);
                bytes = ReferenceResolver.EnsureNonEmptyFile(full, $"Export({format})");
                notes = format is CadExportFormat.ParasolidText or CadExportFormat.ParasolidBinary
                    ? "Native Parasolid transmit file — lossless B-rep interchange for any Parasolid-based CAD system."
                    : $"Exported {format} file from Solid Edge.";
            }

            return new ExportResult(full, format, bytes, notes);
        }, ct);

    public Task<OperationResult> ImportParasolidOrStepAsync(string filePath, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            string full = Path.GetFullPath(filePath);
            if (!File.Exists(full))
                throw new FileNotFoundException($"Import file not found: {full}", full);

            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "ImportParasolidOrStep", SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument, SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            ReferenceResolver.EnsureOrderedMode(doc);
            dynamic model = doc.Models.AddBodyFeature(full);
            ReferenceResolver.ValidateBaseModel(model, "ImportedBody");
            ClearPendingNewBody(doc);
            ReferenceResolver.FitActiveView(doc);
            return new OperationResult(true, $"Imported geometry from '{full}' into active part.", ComInterop.TryGetName(model, "ImportedBody"));
        }, ct);
}
