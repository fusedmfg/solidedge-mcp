using CadMcp.Core.Models;
using CadMcp.SolidEdge.Interop;
using CadMcp.SolidEdge.Resolution;
using Microsoft.Extensions.Logging;

namespace CadMcp.SolidEdge;

public sealed partial class SolidEdgeBackend
{
    public Task<IReadOnlyList<BodyInfo>> ListBodiesAsync(CancellationToken ct = default) =>
        _session.RunOnStaAsync<IReadOnlyList<BodyInfo>>(() =>
        {
            dynamic doc = GetActiveDoc();
            int count = (int)doc.Models.Count;
            var bodies = new List<BodyInfo>(count);
            for (int i = 1; i <= count; i++)
            {
                dynamic model = doc.Models.Item(i);
                string bodyName = "";
                try { bodyName = ComInterop.SanitizeBstr((object?)model.BodyName); }
                catch (Exception ex) { _logger.LogDebug(ex, "Could not read Model[{Index}].BodyName.", i); }
                if (string.IsNullOrWhiteSpace(bodyName))
                    bodyName = ComInterop.TryGetName(model, $"Body_{i}");

                bool isActive = false;
                try { isActive = (bool)model.IsBodyActive; }
                catch (Exception ex) { _logger.LogDebug(ex, "Could not read Model[{Index}].IsBodyActive.", i); }

                bool isSolid = false;
                bool valid = false;
                double volMm3 = 0;
                dynamic? body = null;
                try { body = model.Body; }
                catch (Exception ex) { _logger.LogDebug(ex, "Could not read Model[{Index}].Body.", i); }
                if (body is not null)
                {
                    try { isSolid = (bool)body.IsSolid; }
                    catch (Exception ex) { _logger.LogDebug(ex, "Could not read Body.IsSolid for Model[{Index}].", i); }
                    try { valid = (bool)body.Valid; }
                    catch (Exception ex) { _logger.LogDebug(ex, "Could not read Body.Valid for Model[{Index}].", i); }
                    try { volMm3 = Math.Round(Convert.ToDouble(body.Volume) * 1e9, 4); }
                    catch (Exception ex) { _logger.LogDebug(ex, "Could not read Body.Volume for Model[{Index}].", i); }
                }

                bodies.Add(new BodyInfo(i, bodyName, isActive, isSolid, valid, volMm3));
            }
            return bodies;
        }, ct);

    public Task<OperationResult> AddBodyAsync(string name, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("Body name cannot be empty.", nameof(name));

            string trimmed = name.Trim();
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "AddBody", SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument, SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            EnsureNoPendingNewBody(doc, nameof(AddBodyAsync));
            ReferenceResolver.EnsureOrderedMode(doc);

            doc.Models.AddBody(SeConstants.IgPartType, trimmed);
            MarkPendingNewBody(doc);

            return new OperationResult(
                true,
                $"Prepared new design body '{trimmed}'. The next base feature (extrude/revolve/loft/sweep) will create this body.",
                trimmed);
        }, ct);

    public Task<OperationResult> ActivateBodyAsync(string bodyNameOrIndex, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActiveDoc();
            var (idx, modelObj) = ReferenceResolver.ResolveModelByNameOrIndex((object)doc, bodyNameOrIndex, requireBody: false);
            dynamic model = modelObj;
            model.ActivateBody();
            ClearPendingNewBody(doc);

            dynamic refreshed = doc.Models.Item(idx);
            bool isActive = false;
            try { isActive = (bool)refreshed.IsBodyActive; } catch { }
            if (!isActive)
                throw new InvalidOperationException($"Solid Edge did not activate design body '{bodyNameOrIndex}' (index {idx}).");

            string bodyName = "";
            try { bodyName = ComInterop.SanitizeBstr((object?)refreshed.BodyName); }
            catch (Exception ex) { _logger.LogDebug(ex, "Could not read BodyName after ActivateBody."); }
            if (string.IsNullOrWhiteSpace(bodyName))
                bodyName = ComInterop.TryGetName(refreshed, bodyNameOrIndex);

            return new OperationResult(
                true,
                $"Activated design body '{bodyName}'.",
                bodyName);
        }, ct);

    public Task<OperationResult> BooleanBodiesAsync(
        string targetBody,
        IReadOnlyList<string> toolBodies,
        BooleanOperation operation,
        CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (toolBodies is null || toolBodies.Count == 0)
                throw new ArgumentException("At least one tool body name or index is required.", nameof(toolBodies));

            dynamic doc = GetActiveDoc();
            var (targetIdx, targetModelObj) = ReferenceResolver.ResolveModelByNameOrIndex((object)doc, targetBody, requireBody: true);
            dynamic targetModel = targetModelObj;
            targetModel.ActivateBody();
            ClearPendingNewBody(doc);

            var seenToolIndices = new HashSet<int>();
            var toolBodyObjects = new object[toolBodies.Count];
            for (int i = 0; i < toolBodies.Count; i++)
            {
                var (toolIdx, toolModelObj) = ReferenceResolver.ResolveModelByNameOrIndex((object)doc, toolBodies[i], requireBody: true);
                dynamic toolModel = toolModelObj;
                if (toolIdx == targetIdx)
                    throw new ArgumentException($"Tool body '{toolBodies[i]}' (index {toolIdx}) cannot be the same as target body '{targetBody}'.", nameof(toolBodies));
                if (!seenToolIndices.Add(toolIdx))
                    throw new ArgumentException($"Duplicate tool body '{toolBodies[i]}' (index {toolIdx}) in toolBodies.", nameof(toolBodies));
                toolBodyObjects[i] = (object)toolModel.Body;
            }

            int opConst = operation switch
            {
                BooleanOperation.Unite => SeConstants.SeBooleanUnite,
                BooleanOperation.Subtract => SeConstants.SeBooleanSubtract,
                BooleanOperation.Intersect => SeConstants.SeBooleanIntersect,
                _ => throw new ArgumentOutOfRangeException(nameof(operation), $"Unsupported boolean operation: {operation}.")
            };

            var dispatchTools = ComInterop.ToDispatchArray(toolBodyObjects);
            dynamic feat = ComInterop.Invoke(
                (object)targetModel.BooleanFeatures, "Add", _logger,
                toolBodyObjects.Length, dispatchTools, opConst)!;

            ReferenceResolver.ValidateFeatureStatus(feat, $"Boolean{operation}");

            // Re-fetch active target model after boolean mutation (SE COM refs and model indices can shift if a lower-indexed tool body was consumed)
            dynamic refreshedTarget = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);
            if (refreshedTarget.Body is null)
                throw new InvalidOperationException($"Boolean {operation} produced a null solid body on target '{targetBody}'.");

            string featName = ComInterop.TryGetName(feat, $"Boolean_{operation}");
            double volMm3 = Math.Round(Convert.ToDouble(refreshedTarget.Body.Volume) * 1e9, 4);
            ReferenceResolver.FitActiveView(doc);

            return new OperationResult(
                true,
                $"Executed Boolean {operation} on '{targetBody}' using {toolBodies.Count} tool body/bodies (resulting volume: {volMm3:F2} mm³).",
                featName,
                new { VolumeCubicMm = volMm3 });
        }, ct);

    public Task<OperationResult> ScaleBodyAsync(
        string bodyNameOrIndex,
        double scaleX,
        double scaleY,
        double scaleZ,
        CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (!double.IsFinite(scaleX) || !double.IsFinite(scaleY) || !double.IsFinite(scaleZ)
                || scaleX <= 0 || scaleY <= 0 || scaleZ <= 0)
                throw new ArgumentOutOfRangeException(nameof(scaleX), "Scale factors (scaleX, scaleY, scaleZ) must be finite positive numbers.");

            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "ScaleBody", SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument, SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            ReferenceResolver.EnsureOrderedMode(doc);
            var (idx, modelObj) = ReferenceResolver.ResolveModelByNameOrIndex((object)doc, bodyNameOrIndex, requireBody: true);
            dynamic model = modelObj;
            model.ActivateBody();
            ClearPendingNewBody(doc);

            // Verified SE 2026 COM invariant: ScaleBodyFeatures.Add requires 6th arg RefKeyPoint = NullDispatch (VT_DISPATCH null)
            object?[] callArgs =
            [
                1,
                ComInterop.ToDispatchArray((object)model.Body),
                scaleX,
                scaleY,
                scaleZ,
                ComInterop.NullDispatch
            ];
            dynamic? feat = ComInterop.InvokeByRef((object)model.ScaleBodyFeatures, "Add", [1], _logger, callArgs);
            if (feat is null)
                throw new InvalidOperationException($"Solid Edge failed to scale body '{bodyNameOrIndex}'.");

            ReferenceResolver.ValidateFeatureStatus(feat, "ScaleBody");
            dynamic refreshed = doc.Models.Item(idx);
            if (refreshed.Body is null)
                throw new InvalidOperationException($"ScaleBody produced a null solid body on '{bodyNameOrIndex}'.");

            double volMm3 = Math.Round(Convert.ToDouble(refreshed.Body.Volume) * 1e9, 4);
            ReferenceResolver.FitActiveView(doc);

            return new OperationResult(
                true,
                $"Scaled body '{bodyNameOrIndex}' by ({scaleX:F3}, {scaleY:F3}, {scaleZ:F3}) (resulting volume: {volMm3:F2} mm³).",
                ComInterop.TryGetName(feat, "ScaleBody"),
                new { VolumeCubicMm = volMm3 });
        }, ct);

    internal static string ResolveSplitBodyExportExtension(string? exportFormat)
    {
        if (string.IsNullOrWhiteSpace(exportFormat))
            return ".par";

        string key = exportFormat.Trim().TrimStart('.').ToUpperInvariant();
        return key switch
        {
            "PAR" or "PART" => ".par",
            "THREEMF" or "3MF" => ".3mf",
            "STL" => ".stl",
            "OBJ" => ".obj",
            "STEP" or "STP" => ".stp",
            "PARASOLIDTEXT" or "X_T" => ".x_t",
            "PARASOLIDBINARY" or "X_B" => ".x_b",
            _ => throw new ArgumentException(
                $"Unsupported split exportFormat '{exportFormat}'. Expected Par, ThreeMf (.3mf), Stl (.stl), Obj (.obj), Step (.stp), ParasolidText (.x_t), or ParasolidBinary (.x_b).",
                nameof(exportFormat))
        };
    }

    public Task<OperationResult> SplitBodyAsync(
        string bodyNameOrIndex,
        PlaneReference splitPlane,
        double planeOffsetMm = 0,
        string? exportDirectory = null,
        string? exportPrefix = null,
        string? exportFormat = null,
        CancellationToken ct = default) =>
        SplitBodyAsync(bodyNameOrIndex, splitPlane, planeOffsetMm, exportDirectory, exportPrefix, exportFormat, chordToleranceMm: null, angleToleranceDeg: null, ct);

    public Task<OperationResult> SplitBodyAsync(
        string bodyNameOrIndex,
        PlaneReference splitPlane,
        double planeOffsetMm,
        string? exportDirectory,
        string? exportPrefix,
        string? exportFormat,
        double? chordToleranceMm,
        double? angleToleranceDeg,
        CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (!double.IsFinite(planeOffsetMm))
                throw new ArgumentException("Plane offset must be a finite number.", nameof(planeOffsetMm));
            FacetMeshExporter.ValidateToleranceParameters(chordToleranceMm, angleToleranceDeg);

            string? normalizedExportDir = string.IsNullOrWhiteSpace(exportDirectory) || string.Equals(exportDirectory.Trim(), "null", StringComparison.OrdinalIgnoreCase)
                ? null
                : exportDirectory.Trim();
            string? normalizedExportPrefix = string.IsNullOrWhiteSpace(exportPrefix) || string.Equals(exportPrefix.Trim(), "null", StringComparison.OrdinalIgnoreCase)
                ? null
                : exportPrefix.Trim();

            bool doExport = normalizedExportDir is not null;
            string exportExt = doExport ? ResolveSplitBodyExportExtension(exportFormat) : ".par";

            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "SplitBody", SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument, SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            EnsureNoPendingNewBody(doc, nameof(SplitBodyAsync));
            ReferenceResolver.EnsureOrderedMode(doc);
            var (targetIndex, modelObj) = ReferenceResolver.ResolveModelByNameOrIndex((object)doc, bodyNameOrIndex, requireBody: true);
            dynamic model = modelObj;
            string resolvedName = ComInterop.TryGetName((object)model, $"Body_{targetIndex}");
            int beforeCount = (int)doc.Models.Count;

            model.ActivateBody();
            ClearPendingNewBody(doc);

            dynamic refPlane = ReferenceResolver.ResolveRefPlane(doc, splitPlane, planeOffsetMm);

            object?[] callArgs =
            [
                1,
                ComInterop.ToDispatchArray((object)model.Body),
                1,
                ComInterop.ToDispatchArray((object)refPlane),
                SeConstants.IgCreateMultipleDesignBodiesOnNonManifold,
                SeConstants.IgCreateMultipleConstructionBodiesOnNonManifold
            ];
            dynamic? feat = ComInterop.InvokeByRef((object)model.Splits, "Add", [1, 3], _logger, callArgs);
            if (feat is null)
                throw new InvalidOperationException($"Solid Edge failed to split body '{bodyNameOrIndex}'.");

            ReferenceResolver.ValidateFeatureStatus(feat, "SplitBody");
            int afterCount = (int)doc.Models.Count;
            if (afterCount <= beforeCount)
                throw new InvalidOperationException($"SplitBody did not produce a second design body (body count remained {afterCount}; ensure the split plane intersects the body).");

            // Collect resulting split body indices: the original target body + newly created bodies
            var splitBodyIndices = new List<int> { targetIndex };
            for (int i = beforeCount + 1; i <= afterCount; i++)
                splitBodyIndices.Add(i);

            var bodySummaries = new List<object>(splitBodyIndices.Count);
            foreach (int idx in splitBodyIndices)
            {
                dynamic bm = doc.Models.Item(idx);
                string bName = ComInterop.TryGetName((object)bm, $"Body_{idx}");
                double volMm3 = 0;
                try { volMm3 = Math.Round((double)bm.Body.Volume * 1e9, 4); }
                catch (Exception ex) { _logger.LogDebug(ex, "Could not read volume for split body #{Index}.", idx); }
                bodySummaries.Add(new { Index = idx, Name = bName, VolumeCubicMm = volMm3 });
            }

            var exportedFiles = new List<object>();
            if (doExport)
            {
                string outDir = Path.GetFullPath(normalizedExportDir!);
                Directory.CreateDirectory(outDir);
                string rawPrefix = normalizedExportPrefix ?? resolvedName;
                string safePrefix = string.Concat(rawPrefix.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
                if (string.IsNullOrWhiteSpace(safePrefix)) safePrefix = "split_body";

                dynamic app = _session.GetApplicationOnSta();
                try
                {
                    int partNum = 0;
                    foreach (int idx in splitBodyIndices)
                    {
                        partNum++;
                        dynamic bm = doc.Models.Item(idx);
                        string bName = ComInterop.TryGetName((object)bm, $"Body_{idx}");
                        string outPath = Path.Combine(outDir, $"{safePrefix}_part{partNum}{exportExt}");
                        bool isMeshExport =
                            exportExt.Equals(".3mf", StringComparison.OrdinalIgnoreCase) ||
                            exportExt.Equals(".stl", StringComparison.OrdinalIgnoreCase) ||
                            exportExt.Equals(".obj", StringComparison.OrdinalIgnoreCase);

                        long bytes;
                        if (isMeshExport)
                        {
                            double reqChord = chordToleranceMm ?? FacetMeshExporter.DefaultChordToleranceMm;
                            double reqAngle = angleToleranceDeg ?? FacetMeshExporter.DefaultAngleToleranceDeg;
                            var (meshBody, effectiveChordMm) = FacetMeshExporter.ExtractSingleModelFacets((object)bm, bName, reqChord, reqAngle, _logger);
                            MeshExportSummary summary = exportExt.ToLowerInvariant() switch
                            {
                                ".3mf" => FacetMeshExporter.WriteThreeMf(outPath, [meshBody], effectiveChordMm),
                                ".stl" => FacetMeshExporter.WriteBinaryStl(outPath, [meshBody], effectiveChordMm),
                                ".obj" => FacetMeshExporter.WriteObj(outPath, [meshBody], effectiveChordMm),
                                _ => throw new InvalidOperationException($"Unexpected mesh extension: {exportExt}.")
                            };
                            bytes = ReferenceResolver.EnsureNonEmptyFile(outPath, $"SplitBody.Export({bName})");
                            exportedFiles.Add(new
                            {
                                BodyIndex = idx,
                                BodyName = bName,
                                FilePath = outPath,
                                Bytes = bytes,
                                Vertices = summary.VertexCount,
                                Triangles = summary.TriangleCount,
                                EffectiveChordToleranceMm = summary.EffectiveChordToleranceMm
                            });
                            continue;
                        }

                        if (File.Exists(outPath))
                            File.Delete(outPath);

                        if (exportExt.Equals(".x_t", StringComparison.OrdinalIgnoreCase))
                        {
                            ComInterop.Invoke((object)bm, "SaveBody", _logger, outPath, SeConstants.SeSaveBodyAsParasolidText);
                            bytes = ReferenceResolver.EnsureNonEmptyFile(outPath, $"SplitBody.SaveBody({bName})");
                        }
                        else if (exportExt.Equals(".x_b", StringComparison.OrdinalIgnoreCase))
                        {
                            ComInterop.Invoke((object)bm, "SaveBody", _logger, outPath, SeConstants.SeSaveBodyAsParasolidBinary);
                            bytes = ReferenceResolver.EnsureNonEmptyFile(outPath, $"SplitBody.SaveBody({bName})");
                        }
                        else
                        {
                            // Export the individual body as lossless Parasolid (.x_t), import into a fresh Part as a
                            // self-contained active design body (avoiding SaveBodyAsPartDocument's empty/locked PartCopy
                            // documents — issue #53), verify body geometry, SaveAs to target format (.par/.stp),
                            // and close the temporary document cleanly.
                            string tempXt = Path.Combine(outDir, $"{safePrefix}._split_tmp_{partNum}_{Guid.NewGuid():N}.x_t");
                            dynamic? tempDoc = null;
                            try
                            {
                                ComInterop.Invoke((object)bm, "SaveBody", _logger, tempXt, SeConstants.SeSaveBodyAsParasolidText);
                                ReferenceResolver.EnsureNonEmptyFile(tempXt, $"SplitBody.TempParasolid({bName})");
                                tempDoc = app.Documents.Add(SeConstants.ProgIdPartDocument);
                                ReferenceResolver.EnsureOrderedMode(tempDoc);
                                dynamic importedModel = tempDoc.Models.AddBodyFeature(tempXt);
                                ReferenceResolver.ValidateBaseModel(importedModel, "SplitExportBody");
                                tempDoc.SaveAs(outPath);
                                bytes = ReferenceResolver.EnsureNonEmptyFile(outPath, $"SplitBody.Export({bName})");
                            }
                            finally
                            {
                                if (tempDoc is not null)
                                {
                                    try { tempDoc.Close(false); }
                                    catch (Exception ex) { _logger.LogDebug(ex, "Could not close temp split export document for '{Path}'.", outPath); }
                                }
                                if (File.Exists(tempXt))
                                {
                                    try { File.Delete(tempXt); }
                                    catch (Exception ex) { _logger.LogDebug(ex, "Could not delete temp split Parasolid file '{Path}'.", tempXt); }
                                }
                                string tempLog = Path.ChangeExtension(tempXt, ".log");
                                if (File.Exists(tempLog))
                                {
                                    try { File.Delete(tempLog); }
                                    catch (Exception ex) { _logger.LogDebug(ex, "Could not delete temp split translator log '{Path}'.", tempLog); }
                                }
                            }
                        }

                        exportedFiles.Add(new { BodyIndex = idx, BodyName = bName, FilePath = outPath, Bytes = bytes });
                    }
                }
                finally
                {
                    try { doc.Activate(); }
                    catch (Exception ex) { _logger.LogDebug(ex, "Could not re-activate original part document after split export."); }
                }
            }

            ReferenceResolver.FitActiveView(doc);
            string exportNote = exportedFiles.Count > 0 ? $"; exported {exportedFiles.Count} file(s) ({exportExt})" : "";
            return new OperationResult(
                true,
                $"Split body '{bodyNameOrIndex}' with plane '{splitPlane}' (offset {planeOffsetMm:F2} mm); design body count is now {afterCount}{exportNote}.",
                ComInterop.TryGetName(feat, "SplitBody"),
                new { BodyCount = afterCount, SplitBodies = bodySummaries, ExportedFiles = exportedFiles });
        }, ct);
}
