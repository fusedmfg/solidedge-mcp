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

            dynamic model = ReferenceResolver.GetPrimaryModel(GetActiveDoc(), requireBody: true);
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

    public Task<BoundingBoxResult> GetBoundingBoxAsync(CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            dynamic body = ReferenceResolver.GetPrimaryModel(GetActiveDoc(), requireBody: true).Body;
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

    public Task<OperationResult> SetCameraViewAsync(CameraPreset preset, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (!Enum.IsDefined(preset))
                throw new ArgumentOutOfRangeException(nameof(preset), $"Unsupported camera preset: {preset}.");

            dynamic app = _session.GetApplicationOnSta();
            return WithActiveWindow((object)app, win =>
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
            return WithActiveWindow((object)app, (win, windowStateChanged) =>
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
        WithActiveWindow(appObj, (win, _) => action(win));

    private T WithActiveWindow<T>(object appObj, Func<dynamic, bool, T> action)
    {
        dynamic app = appObj;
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

            dynamic? win;
            try
            {
                win = app.ActiveWindow;
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException("Solid Edge has no active document window.", ex);
            }
            if (win is null)
                throw new InvalidOperationException("Solid Edge has no active document window.");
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

    private const int SwShowNoActivate = 4;
    private const int SwShowMinNoActive = 7;

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(nint hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(nint hWnd);

    public Task<ExportResult> ExportAsync(string outputPath, CadExportFormat format, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (string.IsNullOrWhiteSpace(outputPath))
                throw new ArgumentException("Output path cannot be empty.", nameof(outputPath));
            string ext = format switch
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
            if (!full.EndsWith(ext, StringComparison.OrdinalIgnoreCase))
                full = Path.ChangeExtension(full, ext);

            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            doc.SaveAs(full);

            long bytes = ReferenceResolver.EnsureNonEmptyFile(full, $"Export({format})");
            string notes = format is CadExportFormat.ParasolidText or CadExportFormat.ParasolidBinary
                ? "Native Parasolid transmit file — lossless B-rep interchange for any Parasolid-based CAD system."
                : $"Exported {format} file from Solid Edge.";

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
