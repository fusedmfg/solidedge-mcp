using CadMcp.Core.Models;
using CadMcp.SolidEdge.Interop;
using CadMcp.SolidEdge.Resolution;
using CadMcp.SolidEdge.Sketching;
using Microsoft.Extensions.Logging;

namespace CadMcp.SolidEdge;

public sealed partial class SolidEdgeBackend
{
    public Task<OperationResult> CreateExtrudedSurfaceAsync(
        IReadOnlyList<Point2D> pathPointsMm,
        double depthMm,
        PlaneReference plane = default,
        double planeOffsetMm = 0,
        ExtrudeDirection direction = ExtrudeDirection.Positive,
        bool closedProfile = false,
        bool wantEndCaps = false,
        CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (pathPointsMm is null || pathPointsMm.Count < (closedProfile ? 3 : 2))
                throw new ArgumentException($"Extruded surface requires at least {(closedProfile ? 3 : 2)} points.", nameof(pathPointsMm));
            if (!double.IsFinite(depthMm) || depthMm <= 0)
                throw new ArgumentOutOfRangeException(nameof(depthMm), "Extruded surface depth must be a finite positive number.");
            if (!double.IsFinite(planeOffsetMm))
                throw new ArgumentException("Plane offset must be a finite number.", nameof(planeOffsetMm));
            if (wantEndCaps && !closedProfile)
                throw new ArgumentException("wantEndCaps=true requires closedProfile=true.", nameof(wantEndCaps));

            int segCount = closedProfile ? pathPointsMm.Count : pathPointsMm.Count - 1;
            // Pre-validate all points and segments before mutating document state
            for (int i = 0; i < pathPointsMm.Count; i++)
            {
                var pt = pathPointsMm[i];
                if (pt is null)
                    throw new ArgumentException($"Surface profile point at index {i} cannot be null.", nameof(pathPointsMm));
                if (!double.IsFinite(pt.X) || !double.IsFinite(pt.Y))
                    throw new ArgumentOutOfRangeException(nameof(pathPointsMm), $"Surface profile point at index {i} must have finite coordinates.");
            }
            for (int i = 0; i < segCount; i++)
            {
                var p1 = pathPointsMm[i];
                var p2 = pathPointsMm[(i + 1) % pathPointsMm.Count];
                if (double.Hypot(p2.X - p1.X, p2.Y - p1.Y) < 1e-4)
                    throw new ArgumentException($"Surface profile segment {i} has zero length.", nameof(pathPointsMm));
            }

            int sideConst = direction switch
            {
                ExtrudeDirection.Positive => SeConstants.IgRight,
                ExtrudeDirection.Negative => SeConstants.IgLeft,
                ExtrudeDirection.Symmetric => SeConstants.IgSymmetric,
                _ => throw new ArgumentOutOfRangeException(nameof(direction), $"Unsupported extrude direction: {direction}.")
            };

            dynamic doc = GetActiveDoc();
            ReferenceResolver.EnsureOrderedMode(doc);
            dynamic refPlane = ReferenceResolver.ResolveRefPlane(doc, plane, planeOffsetMm);

            dynamic profileSet = doc.ProfileSets.Add();
            dynamic profile = profileSet.Profiles.Add(refPlane);
            dynamic? firstLine = null;
            dynamic? prevLine = null;
            for (int i = 0; i < segCount; i++)
            {
                var p1 = pathPointsMm[i];
                var p2 = pathPointsMm[(i + 1) % pathPointsMm.Count];
                dynamic line = profile.Lines2d.AddBy2Points(
                    SeConstants.MmToM(p1.X), SeConstants.MmToM(p1.Y),
                    SeConstants.MmToM(p2.X), SeConstants.MmToM(p2.Y));
                firstLine ??= line;
                if (prevLine is not null)
                    profile.Relations2d.AddKeypoint(prevLine, SeConstants.IgLineEnd, line, SeConstants.IgLineStart);
                prevLine = line;
            }
            if (closedProfile && firstLine is not null && prevLine is not null)
                profile.Relations2d.AddKeypoint(prevLine, SeConstants.IgLineEnd, firstLine, SeConstants.IgLineStart);

            int endStatus = (int)profile.End(closedProfile ? SeConstants.IgProfileClosed : SeConstants.IgProfileOpen);
            if (closedProfile && endStatus != 0)
                throw new InvalidOperationException($"ExtrudedSurface closed profile validation failed with status {endStatus}.");
            if (!closedProfile && endStatus != 0)
                _logger.LogDebug("ExtrudedSurface open profile.End returned status {Status}.", endStatus);

            int beforeCount = (int)doc.Constructions.ExtrudedSurfaces.Count;
            object?[] callArgs =
            [
                1,
                ComInterop.ToDispatchArray((object)profile),
                sideConst,
                SeConstants.MmToM(depthMm),
                wantEndCaps
            ];
            dynamic? surf = ComInterop.InvokeByRef((object)doc.Constructions.ExtrudedSurfaces, "AddFinite", [1], _logger, callArgs);
            if (surf is null)
                throw new InvalidOperationException("Solid Edge failed to create the construction extruded surface.");

            ReferenceResolver.ValidateFeatureStatus(surf, "ExtrudedSurface");
            int total = (int)doc.Constructions.ExtrudedSurfaces.Count;
            if (total <= beforeCount)
                throw new InvalidOperationException($"ExtrudedSurfaces.AddFinite did not add a surface (count remained {total}).");
            SketchProfileBuilder.HideProfileSet((object)profile, _logger);
            ReferenceResolver.FitActiveView(doc);

            return new OperationResult(
                true,
                $"Created construction extruded surface ({segCount} segment(s), depth {depthMm:F2} mm).",
                ComInterop.TryGetName(surf, $"ExtrudedSurface_{total}"),
                new { SurfaceIndex = total, ConstructionIndex = (int)doc.Constructions.Count });
        }, ct);

    public Task<OperationResult> CreateOffsetSurfaceAsync(
        int faceIndex,
        double offsetMm,
        bool flipSide = false,
        CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (faceIndex < 1)
                throw new ArgumentOutOfRangeException(nameof(faceIndex), "Face index must be a 1-based positive integer.");
            if (!double.IsFinite(offsetMm) || offsetMm < 0)
                throw new ArgumentOutOfRangeException(nameof(offsetMm), "Offset surface distance must be a finite non-negative number.");

            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "CreateOffsetSurface", SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument, SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            EnsureNoPendingNewBody(doc, nameof(CreateOffsetSurfaceAsync));
            ReferenceResolver.EnsureOrderedMode(doc);
            dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);
            dynamic allFaces = model.Body.Faces(SeConstants.IgQueryAll);
            int faceCount = (int)allFaces.Count;
            if (faceIndex < 1 || faceIndex > faceCount)
                throw new ArgumentOutOfRangeException(nameof(faceIndex), $"Face index {faceIndex} is out of range (1..{faceCount}).");

            dynamic face = allFaces.Item(faceIndex);
            int sideConst = flipSide ? SeConstants.IgLeft : SeConstants.IgRight;
            int beforeCount = (int)doc.Constructions.OffsetSurfaces.Count;
            dynamic? surf = doc.Constructions.OffsetSurfaces.Add(sideConst, SeConstants.MmToM(offsetMm), face);
            if (surf is null)
                throw new InvalidOperationException($"Solid Edge failed to create offset surface from face #{faceIndex}.");

            ReferenceResolver.ValidateFeatureStatus(surf, "OffsetSurface");
            int total = (int)doc.Constructions.OffsetSurfaces.Count;
            if (total <= beforeCount)
                throw new InvalidOperationException($"OffsetSurfaces.Add did not add a surface (count remained {total}).");
            ReferenceResolver.FitActiveView(doc);

            return new OperationResult(
                true,
                $"Created construction offset surface ({offsetMm:F2} mm) from face #{faceIndex}.",
                ComInterop.TryGetName(surf, $"OffsetSurface_{total}"),
                new { SurfaceIndex = total, ConstructionIndex = (int)doc.Constructions.Count });
        }, ct);

    public Task<OperationResult> ThickenSurfaceAsync(
        int surfaceIndex,
        double thicknessMm,
        ExtrudeDirection direction = ExtrudeDirection.Positive,
        bool fromOffsetSurfaces = false,
        string? surfaceCollection = null,
        CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (surfaceIndex < 1)
                throw new ArgumentOutOfRangeException(nameof(surfaceIndex), "Surface index must be a 1-based positive integer.");
            if (!double.IsFinite(thicknessMm) || thicknessMm <= 0)
                throw new ArgumentOutOfRangeException(nameof(thicknessMm), "Thicken thickness must be a finite positive number.");

            int sideConst = direction switch
            {
                ExtrudeDirection.Positive => SeConstants.IgRight,
                ExtrudeDirection.Negative => SeConstants.IgLeft,
                ExtrudeDirection.Symmetric => SeConstants.IgSymmetric,
                _ => throw new ArgumentOutOfRangeException(nameof(direction), $"Unsupported thicken direction: {direction}.")
            };

            string resolvedColl = string.IsNullOrWhiteSpace(surfaceCollection)
                ? (fromOffsetSurfaces ? "Offset" : "Extruded")
                : surfaceCollection.Trim();

            string collName = NormalizeSurfaceCollectionName(resolvedColl, nameof(surfaceCollection));

            dynamic doc = GetActiveDoc();
            ReferenceResolver.EnsureOrderedMode(doc);

            dynamic collection = GetSurfaceCollection(doc, collName);

            int surfCount = (int)collection.Count;
            if (surfaceIndex < 1 || surfaceIndex > surfCount)
                throw new ArgumentOutOfRangeException(nameof(surfaceIndex), $"Surface index {surfaceIndex} is out of range (1..{surfCount}) in {collName}.");

            dynamic surf = collection.Item(surfaceIndex);
            dynamic faces = surf.Faces(SeConstants.IgQueryAll);
            int faceCount = (int)faces.Count;
            if (faceCount == 0)
                throw new InvalidOperationException($"Construction surface #{surfaceIndex} in {collName} has no faces to thicken.");

            var faceObjs = new object[faceCount];
            for (int i = 1; i <= faceCount; i++)
                faceObjs[i - 1] = (object)faces.Item(i);

            object?[] callArgs =
            [
                sideConst,
                SeConstants.MmToM(thicknessMm),
                faceCount,
                ComInterop.ToDispatchArray(faceObjs)
            ];

            string featName;
            if ((int)doc.Models.Count == 0 || IsPendingNewBody(doc))
            {
                dynamic? model = ComInterop.InvokeByRef((object)doc.Models, "AddThickenFeature", [3], _logger, callArgs);
                if (model is null)
                    throw new InvalidOperationException($"Solid Edge failed to create base thickened solid from surface #{surfaceIndex}.");
                ReferenceResolver.ValidateBaseModel(model, "Thicken");
                ClearPendingNewBody(doc);
                featName = ComInterop.TryGetName(model, "Thicken");
            }
            else
            {
                dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: false);
                dynamic? feat = ComInterop.InvokeByRef((object)model.Thickens, "Add", [3], _logger, callArgs);
                if (feat is null)
                    throw new InvalidOperationException($"Solid Edge failed to thicken surface #{surfaceIndex}.");
                ReferenceResolver.ValidateFeatureStatus(feat, "Thicken");
                featName = ComInterop.TryGetName(feat, "Thicken");
            }

            // Re-fetch active model to verify resulting solid body post-condition
            dynamic refreshed = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);
            double volMm3 = Math.Round(Convert.ToDouble(refreshed.Body.Volume) * 1e9, 4);
            if (volMm3 <= 0)
                throw new InvalidOperationException($"ThickenSurface on {collName}[{surfaceIndex}] produced a non-positive solid volume ({volMm3} mm³).");
            ReferenceResolver.FitActiveView(doc);

            return new OperationResult(
                true,
                $"Thickened {collName}[{surfaceIndex}] ({faceCount} face(s)) by {thicknessMm:F2} mm ({direction}; active body volume: {volMm3:F2} mm³).",
                featName,
                new { VolumeCubicMm = volMm3 });
        }, ct);

    // === Tier 3: Revolved Surfaces, Copy Surfaces, Surface Listing & Delete Faces ===

    public Task<OperationResult> CreateRevolvedSurfaceAsync(
        IReadOnlyList<Point2D> pathPointsMm,
        Point2D axisStartMm,
        Point2D axisEndMm,
        double angleDeg = 360.0,
        PlaneReference plane = default,
        double planeOffsetMm = 0,
        bool closedProfile = false,
        bool wantEndCaps = false,
        bool flipDirection = false,
        CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (pathPointsMm is null || pathPointsMm.Count < (closedProfile ? 3 : 2))
                throw new ArgumentException($"Revolved surface requires at least {(closedProfile ? 3 : 2)} profile points.", nameof(pathPointsMm));
            if (axisStartMm is null || axisEndMm is null)
                throw new ArgumentNullException(nameof(axisStartMm), "Revolution axis start and end points are required.");
            if (!double.IsFinite(axisStartMm.X) || !double.IsFinite(axisStartMm.Y) || !double.IsFinite(axisEndMm.X) || !double.IsFinite(axisEndMm.Y))
                throw new ArgumentOutOfRangeException(nameof(axisStartMm), "Revolution axis coordinates must be finite.");
            if (double.Hypot(axisEndMm.X - axisStartMm.X, axisEndMm.Y - axisStartMm.Y) < 1e-4)
                throw new ArgumentException("Revolution axis start and end points must be distinct.", nameof(axisEndMm));
            if (!double.IsFinite(angleDeg) || angleDeg <= 0 || angleDeg > 360.0)
                throw new ArgumentOutOfRangeException(nameof(angleDeg), "Revolution angle must be between (0, 360] degrees.");
            if (!double.IsFinite(planeOffsetMm))
                throw new ArgumentException("Plane offset must be a finite number.", nameof(planeOffsetMm));
            if (wantEndCaps && !closedProfile)
                throw new ArgumentException("wantEndCaps=true requires closedProfile=true.", nameof(wantEndCaps));

            int segCount = closedProfile ? pathPointsMm.Count : pathPointsMm.Count - 1;
            for (int i = 0; i < pathPointsMm.Count; i++)
            {
                var pt = pathPointsMm[i];
                if (pt is null)
                    throw new ArgumentException($"Revolved surface profile point at index {i} cannot be null.", nameof(pathPointsMm));
                if (!double.IsFinite(pt.X) || !double.IsFinite(pt.Y))
                    throw new ArgumentOutOfRangeException(nameof(pathPointsMm), $"Revolved surface profile point at index {i} must have finite coordinates.");
            }
            for (int i = 0; i < segCount; i++)
            {
                var p1 = pathPointsMm[i];
                var p2 = pathPointsMm[(i + 1) % pathPointsMm.Count];
                if (double.Hypot(p2.X - p1.X, p2.Y - p1.Y) < 1e-4)
                    throw new ArgumentException($"Revolved surface profile segment {i} has zero length.", nameof(pathPointsMm));
            }

            dynamic doc = GetActiveDoc();
            ReferenceResolver.EnsureOrderedMode(doc);
            dynamic refPlane = ReferenceResolver.ResolveRefPlane(doc, plane, planeOffsetMm);

            dynamic profileSet = doc.ProfileSets.Add();
            dynamic profile = profileSet.Profiles.Add(refPlane);
            dynamic? firstLine = null;
            dynamic? prevLine = null;
            for (int i = 0; i < segCount; i++)
            {
                var p1 = pathPointsMm[i];
                var p2 = pathPointsMm[(i + 1) % pathPointsMm.Count];
                dynamic line = profile.Lines2d.AddBy2Points(
                    SeConstants.MmToM(p1.X), SeConstants.MmToM(p1.Y),
                    SeConstants.MmToM(p2.X), SeConstants.MmToM(p2.Y));
                firstLine ??= line;
                if (prevLine is not null)
                    profile.Relations2d.AddKeypoint(prevLine, SeConstants.IgLineEnd, line, SeConstants.IgLineStart);
                prevLine = line;
            }
            if (closedProfile && firstLine is not null && prevLine is not null)
                profile.Relations2d.AddKeypoint(prevLine, SeConstants.IgLineEnd, firstLine, SeConstants.IgLineStart);

            dynamic axisLine = profile.Lines2d.AddBy2Points(
                SeConstants.MmToM(axisStartMm.X), SeConstants.MmToM(axisStartMm.Y),
                SeConstants.MmToM(axisEndMm.X), SeConstants.MmToM(axisEndMm.Y));
            dynamic refAxis = profile.SetAxisOfRevolution(axisLine);

            int endStatus = (int)profile.End(closedProfile ? SeConstants.IgProfileClosed : SeConstants.IgProfileOpen);
            if (closedProfile && endStatus != 0)
                throw new InvalidOperationException($"RevolvedSurface closed profile validation failed with status {endStatus}.");
            if (!closedProfile && endStatus != 0)
                _logger.LogDebug("RevolvedSurface open profile.End returned status {Status}.", endStatus);

            int beforeCount = (int)doc.Constructions.RevolvedSurfaces.Count;
            int sideConst = flipDirection ? SeConstants.IgRight : SeConstants.IgLeft;
            object?[] callArgs =
            [
                1,
                ComInterop.ToDispatchArray((object)profile),
                (object)refAxis,
                sideConst,
                SeConstants.DegToRad(angleDeg),
                wantEndCaps
            ];
            dynamic? surf = ComInterop.InvokeByRef((object)doc.Constructions.RevolvedSurfaces, "AddFinite", [1], _logger, callArgs);
            if (surf is null)
                throw new InvalidOperationException("Solid Edge failed to create the construction revolved surface.");

            ReferenceResolver.ValidateFeatureStatus(surf, "RevolvedSurface");
            int total = (int)doc.Constructions.RevolvedSurfaces.Count;
            if (total <= beforeCount)
                throw new InvalidOperationException($"RevolvedSurfaces.AddFinite did not add a surface (count remained {total}).");
            SketchProfileBuilder.HideProfileSet((object)profile, _logger);
            ReferenceResolver.FitActiveView(doc);

            return new OperationResult(
                true,
                $"Created construction revolved surface ({segCount} segment(s), {angleDeg:F1}°).",
                ComInterop.TryGetName(surf, $"RevolvedSurface_{total}"),
                new { SurfaceIndex = total, Collection = "RevolvedSurfaces", ConstructionIndex = (int)doc.Constructions.Count });
        }, ct);

    public Task<OperationResult> CreateCopySurfaceAsync(int faceIndex, CancellationToken ct = default) =>
        CreateOffsetSurfaceAsync(faceIndex, 0.0, flipSide: false, ct);

    public Task<IReadOnlyList<ConstructionSurfaceInfo>> ListConstructionSurfacesAsync(CancellationToken ct = default) =>
        _session.RunOnStaAsync<IReadOnlyList<ConstructionSurfaceInfo>>(() =>
        {
            dynamic doc = GetActiveDoc();
            dynamic constructions = doc.Constructions;
            var list = new List<ConstructionSurfaceInfo>();

            void Collect(string collName, Func<dynamic?> getter)
            {
                dynamic? coll;
                try { coll = getter(); }
                catch (Exception ex) { _logger.LogDebug(ex, "Construction surface collection '{Collection}' unavailable.", collName); return; }
                if (coll is null) return;
                int count;
                try { count = (int)coll.Count; }
                catch (Exception ex) { _logger.LogDebug(ex, "Could not read Count for '{Collection}'.", collName); return; }
                for (int i = 1; i <= count; i++)
                {
                    dynamic item = coll.Item(i);
                    string name = ComInterop.TryGetName(item, $"{collName}_{i}");
                    int faces = 0;
                    try { faces = (int)item.Faces(SeConstants.IgQueryAll).Count; }
                    catch (Exception ex) { _logger.LogDebug(ex, "Could not read face count for '{Name}'.", name); }
                    list.Add(new ConstructionSurfaceInfo(collName, i, name, faces));
                }
            }

            Collect("ExtrudedSurfaces", () => constructions.ExtrudedSurfaces);
            Collect("OffsetSurfaces", () => constructions.OffsetSurfaces);
            Collect("RevolvedSurfaces", () => constructions.RevolvedSurfaces);
            Collect("LoftedSurfaces", () => constructions.LoftedSurfaces);
            Collect("SweptSurfaces", () => constructions.SweptSurfaces);
            Collect("StitchSurfaces", () => constructions.StitchSurfaces);
            Collect("CopySurfaces", () => constructions.CopySurfaces);
            Collect("RuledSurfaces", () => constructions.RuledSurfaces);
            Collect("SurfaceByBoundaries", () => constructions.SurfaceByBoundaries);
            Collect("BlueSurfs", () => constructions.BlueSurfs);
            Collect("MidSurfaces", () => constructions.MidSurfaces);
            Collect("PartingSurfaces", () => constructions.PartingSurfaces);

            return list;
        }, ct);

    public Task<OperationResult> DeleteFacesAsync(string featureName, bool heal = true, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (string.IsNullOrWhiteSpace(featureName))
                throw new ArgumentException("Feature name cannot be empty.", nameof(featureName));

            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "DeleteFaces", SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument, SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            EnsureNoPendingNewBody(doc, nameof(DeleteFacesAsync));
            ReferenceResolver.EnsureOrderedMode(doc);
            dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);
            dynamic targetFeature = ReferenceResolver.ResolveFeatureByName(model, featureName.Trim());
            dynamic faceSet = targetFeature.Faces(SeConstants.IgQueryAll);
            int deletedCount = (int)faceSet.Count;
            if (deletedCount == 0)
                throw new InvalidOperationException($"Feature '{featureName}' has no B-rep faces to delete.");

            int beforeCount = (int)model.DeleteFaces.Count;
            string method = heal ? "Add" : "AddNoHeal";
            dynamic? feat = ComInterop.Invoke((object)model.DeleteFaces, method, _logger, (object)faceSet);
            if (feat is null)
                throw new InvalidOperationException($"Solid Edge DeleteFaces.{method} returned null.");

            ReferenceResolver.ValidateFeatureStatus(feat, "DeleteFace");
            int afterCount = (int)model.DeleteFaces.Count;
            if (afterCount <= beforeCount)
                throw new InvalidOperationException($"DeleteFaces.{method} did not add a feature (DeleteFaces.Count remained {afterCount}).");
            ReferenceResolver.FitActiveView(doc);

            return new OperationResult(
                true,
                $"Deleted {deletedCount} face(s) of feature '{featureName.Trim()}' ({(heal ? "healed" : "unhealed")}).",
                ComInterop.TryGetName(feat, "DeleteFace"),
                new { DeletedFaceCount = deletedCount, Healed = heal });
        }, ct);

    // === Tier 4: Lofted Surfaces, Swept Surfaces, Stitch Surfaces & Trim Surfaces ===

    public Task<OperationResult> CreateLoftedSurfaceAsync(LoftedSurfaceRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (request is null)
                throw new ArgumentNullException(nameof(request));
            if (request.Sections is null || request.Sections.Count < 2)
                throw new ArgumentException("Lofted surface requires at least 2 cross-section profiles.", nameof(request));

            // Pre-validate all sections before mutating document state
            for (int i = 0; i < request.Sections.Count; i++)
            {
                var s = request.Sections[i];
                if (s is null)
                    throw new ArgumentException($"Loft surface section at index {i} cannot be null.", nameof(request));
                if (string.IsNullOrWhiteSpace(s.ShapeType))
                    throw new ArgumentException($"Loft surface section #{i + 1} requires a non-empty ShapeType.", nameof(request));
                if (!double.IsFinite(s.PlaneOffsetMm) || !double.IsFinite(s.CenterXMm) || !double.IsFinite(s.CenterYMm))
                    throw new ArgumentOutOfRangeException(nameof(request), $"Loft surface section #{i + 1} has non-finite offset or center coordinates.");
                if (i > 0 && Math.Abs(s.PlaneOffsetMm - request.Sections[i - 1].PlaneOffsetMm) < 1e-4)
                    throw new ArgumentException($"Loft surface sections #{i} and #{i + 1} lie on coincident planes (PlaneOffsetMm={s.PlaneOffsetMm}).", nameof(request));
                if (s.ShapeType.Equals("Circle", StringComparison.OrdinalIgnoreCase))
                {
                    if (!s.DiameterMm.HasValue || !double.IsFinite(s.DiameterMm.Value) || s.DiameterMm.Value <= 0)
                        throw new ArgumentOutOfRangeException(nameof(request), $"Circle loft surface section #{i + 1} requires a finite positive DiameterMm.");
                }
                else if (s.ShapeType.Equals("Rectangle", StringComparison.OrdinalIgnoreCase))
                {
                    if (!s.WidthMm.HasValue || !double.IsFinite(s.WidthMm.Value) || s.WidthMm.Value <= 0 ||
                        !s.DepthMm.HasValue || !double.IsFinite(s.DepthMm.Value) || s.DepthMm.Value <= 0)
                        throw new ArgumentOutOfRangeException(nameof(request), $"Rectangle loft surface section #{i + 1} requires finite positive WidthMm and DepthMm.");
                }
                else if (s.ShapeType.Equals("Polygon", StringComparison.OrdinalIgnoreCase))
                {
                    if (s.PolygonPointsMm is null || s.PolygonPointsMm.Count < 3)
                        throw new ArgumentException($"Polygon loft surface section #{i + 1} requires at least 3 points.", nameof(request));
                    for (int pi = 0; pi < s.PolygonPointsMm.Count; pi++)
                    {
                        var pt = s.PolygonPointsMm[pi];
                        if (pt is null)
                            throw new ArgumentException($"Polygon loft surface section #{i + 1} point at index {pi} cannot be null.", nameof(request));
                        if (!double.IsFinite(pt.X) || !double.IsFinite(pt.Y))
                            throw new ArgumentOutOfRangeException(nameof(request), $"Polygon loft surface section #{i + 1} contains non-finite coordinates.");
                    }
                    for (int pi = 0; pi < s.PolygonPointsMm.Count; pi++)
                    {
                        var p1 = s.PolygonPointsMm[pi];
                        var p2 = s.PolygonPointsMm[(pi + 1) % s.PolygonPointsMm.Count];
                        if (double.Hypot(p2.X - p1.X, p2.Y - p1.Y) < 1e-4)
                            throw new ArgumentException($"Polygon loft surface section #{i + 1} segment {pi} has zero length.", nameof(request));
                    }
                }
                else if (s.ShapeType.Equals("Ellipse", StringComparison.OrdinalIgnoreCase))
                {
                    if (!s.WidthMm.HasValue || !double.IsFinite(s.WidthMm.Value) || s.WidthMm.Value <= 0 ||
                        !s.DepthMm.HasValue || !double.IsFinite(s.DepthMm.Value) || s.DepthMm.Value <= 0)
                        throw new ArgumentOutOfRangeException(nameof(request), $"Ellipse loft surface section #{i + 1} requires finite positive WidthMm and DepthMm.");
                }
                else if (s.ShapeType.Equals("Spline", StringComparison.OrdinalIgnoreCase))
                {
                    if (s.PolygonPointsMm is null || s.PolygonPointsMm.Count < 4)
                        throw new ArgumentException($"Spline loft surface section #{i + 1} requires at least 4 points.", nameof(request));
                    _ = SketchProfileBuilder.PrepareClosedBSplineCoordsM(s.PolygonPointsMm);
                }
                else
                {
                    throw new ArgumentException($"Unsupported loft surface section ShapeType '{s.ShapeType}'. Expected Circle, Rectangle, Polygon, Ellipse, or Spline.", nameof(request));
                }
            }

            dynamic doc = GetActiveDoc();
            ReferenceResolver.EnsureOrderedMode(doc);

            int n = request.Sections.Count;
            var sectionObjs = new object[n];
            var secTypes = new int[n];
            var origins = new object[n];
            var builtProfiles = new List<BuiltProfile>(n);

            for (int i = 0; i < n; i++)
            {
                var s = request.Sections[i];
                dynamic rp = ReferenceResolver.ResolveRefPlane(doc, request.BasePlane, s.PlaneOffsetMm);
                var builder = SketchProfileBuilder.Begin(doc, rp, _logger);

                if (s.ShapeType.Equals("Circle", StringComparison.OrdinalIgnoreCase))
                    builder.AddCircle(s.CenterXMm, s.CenterYMm, s.DiameterMm!.Value);
                else if (s.ShapeType.Equals("Rectangle", StringComparison.OrdinalIgnoreCase))
                    builder.AddRectangle(s.CenterXMm, s.CenterYMm, s.WidthMm!.Value, s.DepthMm!.Value);
                else if (s.ShapeType.Equals("Ellipse", StringComparison.OrdinalIgnoreCase))
                    builder.AddEllipse(s.CenterXMm, s.CenterYMm, s.WidthMm!.Value, s.DepthMm!.Value);
                else if (s.ShapeType.Equals("Spline", StringComparison.OrdinalIgnoreCase))
                    builder.AddClosedBSpline(s.PolygonPointsMm!);
                else
                    builder.AddClosedPolygon(s.PolygonPointsMm!);

                var built = builder.CompleteClosed($"LoftSurfSection_{i + 1}");
                builtProfiles.Add(built);
                sectionObjs[i] = (object)built.Profile;
                secTypes[i] = SeConstants.IgProfileBasedCrossSection;
                origins[i] = built.OriginOnCurveM;
            }

            int beforeCount = (int)doc.Constructions.LoftedSurfaces.Count;
            dynamic? surf = ComInterop.Invoke(
                (object)doc.Constructions.LoftedSurfaces,
                "Add",
                _logger,
                n,
                ComInterop.ToDispatchArray(sectionObjs),
                secTypes,
                origins,
                SeConstants.IgNone,
                SeConstants.IgNone,
                SeConstants.IgNone,
                0.0,
                SeConstants.IgNone,
                0.0,
                Type.Missing,
                Type.Missing,
                request.WantEndCaps);

            if (surf is null)
                throw new InvalidOperationException("Solid Edge failed to create the construction lofted surface.");

            ReferenceResolver.ValidateFeatureStatus(surf, "LoftedSurface");
            int afterCount = (int)doc.Constructions.LoftedSurfaces.Count;
            if (afterCount <= beforeCount)
                throw new InvalidOperationException($"LoftedSurfaces.Add did not add a surface (count remained {afterCount}).");

            foreach (var bp in builtProfiles) bp.Hide();
            ReferenceResolver.FitActiveView(doc);

            int faceCount = (int)surf.Faces(SeConstants.IgQueryAll).Count;
            if (faceCount == 0)
                throw new InvalidOperationException("LoftedSurfaces.Add produced a construction surface with 0 faces.");

            return new OperationResult(
                true,
                $"Created {n}-section construction lofted surface ({faceCount} face(s)).",
                ComInterop.TryGetName(surf, $"LoftedSurface_{afterCount}"),
                new { SurfaceIndex = afterCount, Collection = "LoftedSurfaces", FaceCount = faceCount, ConstructionIndex = (int)doc.Constructions.Count });
        }, ct);

    public Task<OperationResult> CreateSweptSurfaceAsync(SweptSurfaceRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (request is null)
                throw new ArgumentNullException(nameof(request));
            if (request.PathPointsMm is null || request.PathPointsMm.Count < 2)
                throw new ArgumentException("Swept surface path requires at least 2 points.", nameof(request));
            if (!double.IsFinite(request.SectionDiameterMm) || request.SectionDiameterMm <= 0)
                throw new ArgumentOutOfRangeException(nameof(request), "SectionDiameterMm must be a finite positive number.");

            for (int i = 0; i < request.PathPointsMm.Count; i++)
            {
                var pt = request.PathPointsMm[i];
                if (pt is null)
                    throw new ArgumentException($"Swept surface path point at index {i} cannot be null.", nameof(request));
                if (!double.IsFinite(pt.X) || !double.IsFinite(pt.Y))
                    throw new ArgumentOutOfRangeException(nameof(request), $"Swept surface path point at index {i} must have finite coordinates.");
            }
            for (int i = 0; i < request.PathPointsMm.Count - 1; i++)
            {
                var a = request.PathPointsMm[i];
                var b = request.PathPointsMm[i + 1];
                if (double.Hypot(b.X - a.X, b.Y - a.Y) < 1e-4)
                    throw new ArgumentException($"Swept surface path segment {i} has zero length.", nameof(request));
            }

            dynamic doc = GetActiveDoc();
            ReferenceResolver.EnsureOrderedMode(doc);

            dynamic pathRefPlane = ReferenceResolver.ResolveRefPlane(doc, request.PathPlane, 0);
            var p0 = request.PathPointsMm[0];
            var p1 = request.PathPointsMm[1];
            bool axisAlignedOnStandard = request.PathPlane.Kind == PlaneReferenceKind.Standard
                && (Math.Abs(p1.X - p0.X) < 1e-4 || Math.Abs(p1.Y - p0.Y) < 1e-4);

            BuiltProfile pathBuilt;
            object secRefPlane;
            double secCenterXMm = 0, secCenterYMm = 0;
            if (axisAlignedOnStandard)
            {
                pathBuilt = SketchProfileBuilder.Begin(doc, pathRefPlane, _logger)
                    .AddOpenPolyline(request.PathPointsMm)
                    .CompleteOpen("SweptSurfPath");
                (secRefPlane, secCenterXMm, secCenterYMm) = ReferenceResolver.ResolveSweepSectionPlane(
                    (object)doc, request.PathPlane.Standard, p0, p1);
            }
            else
            {
                pathBuilt = SketchProfileBuilder.BeginInSketch(doc, pathRefPlane, _logger)
                    .AddOpenPolyline(request.PathPointsMm)
                    .CompleteOpen("SweptSurfPath");
                if (pathBuilt.FirstCurve is null)
                    throw new ArgumentException("Sweep path collapsed to zero non-degenerate segments.");
                secRefPlane = ReferenceResolver.ResolveNormalToCurvePlane(
                    (object)doc, pathBuilt.FirstCurve, (object)pathRefPlane);
            }

            var secBuilt = SketchProfileBuilder.Begin((object)doc, secRefPlane, _logger)
                .AddCircle(secCenterXMm, secCenterYMm, request.SectionDiameterMm)
                .CompleteClosed("SweptSurfSection");

            int beforeCount = (int)doc.Constructions.SweptSurfaces.Count;
            object[] origins = [secBuilt.OriginOnCurveM];
            int origRef = 0;
            object?[] callArgs =
            [
                1,
                ComInterop.ToDispatchArray((object)pathBuilt.Profile),
                SeConstants.IgProfileBasedCrossSection,
                1,
                ComInterop.ToDispatchArray((object)secBuilt.Profile),
                SeConstants.IgProfileBasedCrossSection,
                origins,
                origRef,
                SeConstants.IgNone,
                SeConstants.IgNone,
                request.WantEndCaps
            ];
            dynamic? surf = ComInterop.InvokeByRef((object)doc.Constructions.SweptSurfaces, "AddEx", [1, 4, 7], _logger, callArgs);
            if (surf is null)
                throw new InvalidOperationException("Solid Edge failed to create the construction swept surface.");

            ReferenceResolver.ValidateFeatureStatus(surf, "SweptSurface");
            int afterCount = (int)doc.Constructions.SweptSurfaces.Count;
            if (afterCount <= beforeCount)
                throw new InvalidOperationException($"SweptSurfaces.AddEx did not add a surface (count remained {afterCount}).");

            pathBuilt.Hide();
            secBuilt.Hide();
            ReferenceResolver.FitActiveView(doc);

            int faceCount = (int)surf.Faces(SeConstants.IgQueryAll).Count;
            if (faceCount == 0)
                throw new InvalidOperationException("SweptSurfaces.AddEx produced a construction surface with 0 faces.");

            return new OperationResult(
                true,
                $"Created construction swept surface (Ø{request.SectionDiameterMm:F2} mm along {request.PathPointsMm.Count}-point path, {faceCount} face(s)).",
                ComInterop.TryGetName(surf, $"SweptSurface_{afterCount}"),
                new { SurfaceIndex = afterCount, Collection = "SweptSurfaces", FaceCount = faceCount, ConstructionIndex = (int)doc.Constructions.Count });
        }, ct);

    public Task<OperationResult> StitchSurfacesAsync(
        IReadOnlyList<SurfaceReference> surfaces,
        bool heal = true,
        double toleranceMm = 0.1,
        CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (surfaces is null || surfaces.Count < 2)
                throw new ArgumentException("Stitching requires at least 2 construction surface references.", nameof(surfaces));
            if (!double.IsFinite(toleranceMm) || toleranceMm <= 0)
                throw new ArgumentOutOfRangeException(nameof(toleranceMm), "Stitch tolerance must be a finite positive number.");

            var normalizedRefs = new List<(string CollName, int Index)>(surfaces.Count);
            var seenRefs = new HashSet<(string CollName, int Index)>();
            for (int i = 0; i < surfaces.Count; i++)
            {
                var sref = surfaces[i];
                if (sref is null)
                    throw new ArgumentException($"Surface reference at index {i} cannot be null.", nameof(surfaces));
                if (sref.Index < 1)
                    throw new ArgumentOutOfRangeException(nameof(surfaces), $"Surface index at position {i} must be a 1-based positive integer.");
                string collName = NormalizeSurfaceCollectionName(sref.Collection, nameof(surfaces));
                if (!seenRefs.Add((collName, sref.Index)))
                    throw new ArgumentException($"Duplicate surface reference ({collName}[{sref.Index}]) cannot be stitched with itself.", nameof(surfaces));
                normalizedRefs.Add((collName, sref.Index));
            }

            dynamic doc = GetActiveDoc();
            ReferenceResolver.EnsureOrderedMode(doc);

            var surfObjs = new object[normalizedRefs.Count];
            for (int i = 0; i < normalizedRefs.Count; i++)
            {
                var (collName, idx) = normalizedRefs[i];
                dynamic coll = GetSurfaceCollection(doc, collName);
                int count = (int)coll.Count;
                if (idx > count)
                    throw new ArgumentOutOfRangeException(nameof(surfaces), $"Surface index {idx} is out of range (1..{count}) in {collName}.");
                surfObjs[i] = (object)coll.Item(idx);
            }

            int beforeCount = (int)doc.Constructions.StitchSurfaces.Count;
            object?[] callArgs =
            [
                surfObjs.Length,
                ComInterop.ToDispatchArray(surfObjs),
                heal,
                SeConstants.MmToM(toleranceMm)
            ];
            dynamic? stitched = ComInterop.InvokeByRef((object)doc.Constructions.StitchSurfaces, "Add", [1], _logger, callArgs);
            if (stitched is null)
                throw new InvalidOperationException("Solid Edge failed to stitch the specified construction surfaces.");

            ReferenceResolver.ValidateFeatureStatus(stitched, "StitchSurface");
            int afterCount = (int)doc.Constructions.StitchSurfaces.Count;
            if (afterCount <= beforeCount)
                throw new InvalidOperationException($"StitchSurfaces.Add did not add a stitched surface (count remained {afterCount}).");

            ReferenceResolver.FitActiveView(doc);
            int faceCount = (int)stitched.Faces(SeConstants.IgQueryAll).Count;
            if (faceCount == 0)
                throw new InvalidOperationException("StitchSurfaces.Add produced a stitched surface with 0 faces.");

            return new OperationResult(
                true,
                $"Stitched {surfObjs.Length} construction surfaces into '{ComInterop.TryGetName(stitched, $"StitchedSurface_{afterCount}")}' ({faceCount} face(s), tolerance {toleranceMm:F3} mm).",
                ComInterop.TryGetName(stitched, $"StitchedSurface_{afterCount}"),
                new { SurfaceIndex = afterCount, Collection = "StitchSurfaces", FaceCount = faceCount, ConstructionIndex = (int)doc.Constructions.Count });
        }, ct);

    public Task<OperationResult> TrimSurfaceAsync(TrimSurfaceRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (request is null)
                throw new ArgumentNullException(nameof(request));
            if (request.ConstructionIndex < 1)
                throw new ArgumentOutOfRangeException(nameof(request), "ConstructionIndex must be a 1-based positive integer.");
            if (!double.IsFinite(request.PlaneOffsetMm))
                throw new ArgumentOutOfRangeException(nameof(request), "PlaneOffsetMm must be finite.");
            if (!Enum.IsDefined(request.AreaSide))
                throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported TrimSurfaceSide: {request.AreaSide}.");

            int sideConst = request.AreaSide == TrimSurfaceSide.Right ? SeConstants.IgTSRight : SeConstants.IgTSLeft;

            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "TrimSurface", SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument, SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            ReferenceResolver.EnsureOrderedMode(doc);

            int cmCount = (int)doc.Constructions.Count;
            if (request.ConstructionIndex > cmCount)
                throw new ArgumentOutOfRangeException(nameof(request), $"ConstructionIndex {request.ConstructionIndex} is out of range (1..{cmCount}).");

            dynamic cmTarget = doc.Constructions.Item(request.ConstructionIndex);
            double areaBeforeMm2 = TryComputeConstructionAreaMm2(cmTarget, _logger);
            if (areaBeforeMm2 <= 0)
                throw new InvalidOperationException($"Construction model #{request.ConstructionIndex} has no measurable surface area before trim (computed {areaBeforeMm2:F2} mm²).");
            dynamic cutPlane = ReferenceResolver.ResolveRefPlane(doc, request.CuttingPlane, request.PlaneOffsetMm);

            int beforeCount = (int)cmTarget.TrimSurfaces.Count;
            object?[] callArgs =
            [
                1,
                ComInterop.ToDispatchArray((object)cutPlane),
                sideConst
            ];
            dynamic? trim = ComInterop.InvokeByRef((object)cmTarget.TrimSurfaces, "Add", [1], _logger, callArgs);
            if (trim is null)
                throw new InvalidOperationException($"Solid Edge failed to trim construction surface #{request.ConstructionIndex}.");

            ReferenceResolver.ValidateFeatureStatus(trim, "TrimSurface");
            int afterCount = (int)cmTarget.TrimSurfaces.Count;
            if (afterCount <= beforeCount)
                throw new InvalidOperationException($"TrimSurfaces.Add did not add a trim feature (count remained {afterCount}).");

            double areaAfterMm2 = TryComputeConstructionAreaMm2(cmTarget, _logger);
            if (areaAfterMm2 < 0)
                throw new InvalidOperationException($"Could not read surface area of construction model #{request.ConstructionIndex} after TrimSurface.");
            if (areaAfterMm2 <= 0)
                throw new InvalidOperationException($"TrimSurface removed all faces of construction model #{request.ConstructionIndex} (remaining area 0 mm²).");
            if (areaAfterMm2 >= areaBeforeMm2 - 1e-3)
                throw new InvalidOperationException($"TrimSurface did not reduce surface area of construction model #{request.ConstructionIndex} (remained {areaAfterMm2:F2} mm² — cutting plane may not intersect the surface).");

            ReferenceResolver.FitActiveView(doc);
            return new OperationResult(
                true,
                $"Trimmed construction model #{request.ConstructionIndex} with {request.CuttingPlane} (offset {request.PlaneOffsetMm:F2} mm, side {request.AreaSide}).",
                ComInterop.TryGetName(trim, $"TrimSurface_{afterCount}"),
                new
                {
                    ConstructionIndex = request.ConstructionIndex,
                    TrimCount = afterCount,
                    AreaSide = request.AreaSide.ToString(),
                    AreaBeforeMm2 = Math.Round(areaBeforeMm2, 4),
                    AreaAfterMm2 = Math.Round(areaAfterMm2, 4)
                });
        }, ct);

    private static double TryComputeConstructionAreaMm2(dynamic constructionModel, ILogger logger)
    {
        try
        {
            dynamic faces = constructionModel.Body.Faces(SeConstants.IgQueryAll);
            int fc = (int)faces.Count;
            double totalM2 = 0.0;
            for (int i = 1; i <= fc; i++)
                totalM2 += Convert.ToDouble(faces.Item(i).Area);
            return totalM2 * 1e6;
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Could not compute construction model surface area.");
            return -1.0;
        }
    }

    // === Tier 5: Advanced Surfacing (Ruled, Bounded, BlueSurf, MidSurface) ===

    public Task<OperationResult> CreateRuledSurfaceAsync(RuledSurfaceRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (request is null)
                throw new ArgumentNullException(nameof(request));
            if (request.EdgeIndices is null || request.EdgeIndices.Count == 0)
                throw new ArgumentException("Ruled surface requires at least one 1-based edge index.", nameof(request));
            if (!double.IsFinite(request.LengthMm) || request.LengthMm <= 0)
                throw new ArgumentOutOfRangeException(nameof(request), "Ruled surface LengthMm must be finite and positive.");
            if (!double.IsFinite(request.AngleDeg) || Math.Abs(request.AngleDeg) >= 90.0)
                throw new ArgumentOutOfRangeException(nameof(request), "Ruled surface AngleDeg must be finite and strictly between -90 and 90 degrees.");
            if (!double.IsFinite(request.PlaneOffsetMm))
                throw new ArgumentOutOfRangeException(nameof(request), "PlaneOffsetMm must be finite.");
            if (!Enum.IsDefined(request.RuledType))
                throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported RuledSurfaceType '{request.RuledType}'.");

            var uniqueEdgeIndices = new List<int>(request.EdgeIndices.Count);
            var seen = new HashSet<int>();
            foreach (int idx in request.EdgeIndices)
            {
                if (idx < 1)
                    throw new ArgumentOutOfRangeException(nameof(request), $"Edge index {idx} must be >= 1.");
                if (seen.Add(idx))
                    uniqueEdgeIndices.Add(idx);
            }

            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "CreateRuledSurface", SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument, SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            EnsureNoPendingNewBody(doc, nameof(CreateRuledSurfaceAsync));
            ReferenceResolver.EnsureOrderedMode(doc);

            dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);
            dynamic allEdges = model.Body.Edges(SeConstants.IgQueryAll);
            int edgeCount = (int)allEdges.Count;
            var edgeObjs = new object[uniqueEdgeIndices.Count];
            for (int i = 0; i < uniqueEdgeIndices.Count; i++)
            {
                int idx = uniqueEdgeIndices[i];
                if (idx > edgeCount)
                    throw new ArgumentOutOfRangeException(nameof(request), $"Edge index {idx} is out of range (1..{edgeCount}).");
                edgeObjs[i] = (object)allEdges.Item(idx);
            }

            int ruledTypeConst = request.RuledType switch
            {
                RuledSurfaceType.Natural => SeConstants.IgRuledNatural,
                RuledSurfaceType.TangentContinuous => SeConstants.IgRuledTangentContinuous,
                RuledSurfaceType.NormalToPlane => SeConstants.IgRuledNormalToPlane,
                RuledSurfaceType.TaperedToPlane => SeConstants.IgRuledTaperedToPlane,
                _ => throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported RuledSurfaceType '{request.RuledType}'.")
            };

            object planeOrNull = request.RuledType is RuledSurfaceType.NormalToPlane or RuledSurfaceType.TaperedToPlane
                ? (object)ReferenceResolver.ResolveRefPlane(doc, request.ReferencePlane, request.PlaneOffsetMm)
                : ComInterop.NullDispatch;

            int dirConst = request.FlipDirection ? SeConstants.IgRuledSurfaceRight : SeConstants.IgRuledSurfaceLeft;
            int sideConst = request.InsideSide ? SeConstants.IgRuledSurfaceInside : SeConstants.IgRuledSurfaceOutside;

            int beforeCount = (int)doc.Constructions.RuledSurfaces.Count;
            dynamic? surf = ComInterop.InvokeByRef(
                (object)doc.Constructions.RuledSurfaces,
                "Add",
                [1],
                _logger,
                edgeObjs.Length,
                ComInterop.ToDispatchArray(edgeObjs),
                planeOrNull,
                SeConstants.MmToM(request.LengthMm),
                SeConstants.DegToRad(request.AngleDeg),
                ruledTypeConst,
                dirConst,
                sideConst);

            if (surf is null)
                throw new InvalidOperationException("Solid Edge RuledSurfaces.Add returned null.");

            ReferenceResolver.ValidateFeatureStatus(surf, "RuledSurface");
            int afterCount = (int)doc.Constructions.RuledSurfaces.Count;
            if (afterCount <= beforeCount)
                throw new InvalidOperationException($"RuledSurfaces.Add did not add a surface (count remained {afterCount}).");

            int faceCount = 0;
            try { faceCount = (int)surf.Faces(SeConstants.IgQueryAll).Count; }
            catch (Exception ex) { _logger.LogDebug(ex, "Could not read RuledSurface face count."); }
            if (faceCount == 0)
                throw new InvalidOperationException("RuledSurfaces.Add succeeded without creating any surface faces.");

            ReferenceResolver.FitActiveView(doc);
            string name = ComInterop.TryGetName(surf, $"Ruled_Surface_{afterCount}");
            return new OperationResult(
                true,
                $"Created ruled surface '{name}' ({request.RuledType}, length {request.LengthMm:F2} mm, {faceCount} face(s)) from {edgeObjs.Length} edge(s).",
                name,
                new { SurfaceIndex = afterCount, Collection = "RuledSurfaces", ConstructionIndex = (int)doc.Constructions.Count, EdgeCount = edgeObjs.Length, FaceCount = faceCount });
        }, ct);

    public Task<OperationResult> CreateBoundedSurfaceAsync(BoundedSurfaceRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (request is null)
                throw new ArgumentNullException(nameof(request));
            if (request.EdgeIndices is null || request.EdgeIndices.Count == 0)
                throw new ArgumentException("Bounded surface requires at least one 1-based edge index forming a closed boundary.", nameof(request));

            var uniqueEdgeIndices = new List<int>(request.EdgeIndices.Count);
            var seen = new HashSet<int>();
            foreach (int idx in request.EdgeIndices)
            {
                if (idx < 1)
                    throw new ArgumentOutOfRangeException(nameof(request), $"Edge index {idx} must be >= 1.");
                if (seen.Add(idx))
                    uniqueEdgeIndices.Add(idx);
            }

            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "CreateBoundedSurface", SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument, SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            EnsureNoPendingNewBody(doc, nameof(CreateBoundedSurfaceAsync));
            ReferenceResolver.EnsureOrderedMode(doc);

            dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);
            dynamic allEdges = model.Body.Edges(SeConstants.IgQueryAll);
            int edgeCount = (int)allEdges.Count;
            var edgeObjs = new object[uniqueEdgeIndices.Count];
            for (int i = 0; i < uniqueEdgeIndices.Count; i++)
            {
                int idx = uniqueEdgeIndices[i];
                if (idx > edgeCount)
                    throw new ArgumentOutOfRangeException(nameof(request), $"Edge index {idx} is out of range (1..{edgeCount}).");
                edgeObjs[i] = (object)allEdges.Item(idx);
            }

            int beforeCount = (int)doc.Constructions.SurfaceByBoundaries.Count;
            dynamic? surf = ComInterop.InvokeByRef(
                (object)doc.Constructions.SurfaceByBoundaries,
                "Add",
                [1],
                _logger,
                edgeObjs.Length,
                ComInterop.ToDispatchArray(edgeObjs));

            if (surf is null)
                throw new InvalidOperationException("Solid Edge SurfaceByBoundaries.Add returned null.");

            ReferenceResolver.ValidateFeatureStatus(surf, "SurfaceByBoundary");
            int afterCount = (int)doc.Constructions.SurfaceByBoundaries.Count;
            if (afterCount <= beforeCount)
                throw new InvalidOperationException($"SurfaceByBoundaries.Add did not add a surface (count remained {afterCount}).");

            int faceCount = 0;
            try { faceCount = (int)surf.Faces(SeConstants.IgQueryAll).Count; }
            catch (Exception ex) { _logger.LogDebug(ex, "Could not read SurfaceByBoundary face count."); }
            if (faceCount == 0)
                throw new InvalidOperationException("SurfaceByBoundaries.Add succeeded without creating any surface faces.");

            ReferenceResolver.FitActiveView(doc);
            string name = ComInterop.TryGetName(surf, $"SurfacePatch_{afterCount}");
            return new OperationResult(
                true,
                $"Created bounded surface '{name}' ({faceCount} face(s)) from {edgeObjs.Length} boundary edge(s).",
                name,
                new { SurfaceIndex = afterCount, Collection = "SurfaceByBoundaries", ConstructionIndex = (int)doc.Constructions.Count, EdgeCount = edgeObjs.Length, FaceCount = faceCount });
        }, ct);

    public Task<OperationResult> CreateBlueSurfAsync(BlueSurfRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (request is null)
                throw new ArgumentNullException(nameof(request));
            if (request.Sections is null || request.Sections.Count < 2)
                throw new ArgumentException("BlueSurf requires at least 2 cross-section profiles.", nameof(request));
            if (request.Periodic && request.Sections.Count < 3)
                throw new ArgumentException("Periodic BlueSurf requires at least 3 cross-section profiles.", nameof(request));
            if (request.FitToleranceMm.HasValue && (!double.IsFinite(request.FitToleranceMm.Value) || request.FitToleranceMm.Value < 0))
                throw new ArgumentOutOfRangeException(nameof(request), "FitToleranceMm must be a finite non-negative number.");
            if (!double.IsFinite(request.StartContinuityMagnitude) || request.StartContinuityMagnitude < 0 ||
                !double.IsFinite(request.EndContinuityMagnitude) || request.EndContinuityMagnitude < 0)
                throw new ArgumentOutOfRangeException(nameof(request), "Continuity magnitudes must be finite non-negative numbers.");

            // Validate continuity options upfront
            _ = ResolveLoftContinuityConstant(request.StartContinuity, isBlueSurf: true);
            _ = ResolveLoftContinuityConstant(request.EndContinuity, isBlueSurf: true);
            _ = ResolveLoftContinuityConstant(request.GuideStartContinuity, isBlueSurf: true);
            _ = ResolveLoftContinuityConstant(request.GuideEndContinuity, isBlueSurf: true);

            for (int i = 0; i < request.Sections.Count; i++)
            {
                var s = request.Sections[i];
                if (s is null)
                    throw new ArgumentException($"BlueSurf section at index {i} cannot be null.", nameof(request));
                if (string.IsNullOrWhiteSpace(s.ShapeType))
                    throw new ArgumentException($"BlueSurf section #{i + 1} requires a non-empty ShapeType.", nameof(request));
                if (!double.IsFinite(s.PlaneOffsetMm) || !double.IsFinite(s.CenterXMm) || !double.IsFinite(s.CenterYMm))
                    throw new ArgumentOutOfRangeException(nameof(request), $"BlueSurf section #{i + 1} has non-finite offset or center coordinates.");
                for (int prev = 0; prev < i; prev++)
                {
                    if (Math.Abs(s.PlaneOffsetMm - request.Sections[prev].PlaneOffsetMm) < 1e-4)
                        throw new ArgumentException($"BlueSurf sections #{prev + 1} and #{i + 1} lie on coincident planes (PlaneOffsetMm={s.PlaneOffsetMm}).", nameof(request));
                }
                if (s.ShapeType.Equals("Circle", StringComparison.OrdinalIgnoreCase))
                {
                    if (!s.DiameterMm.HasValue || !double.IsFinite(s.DiameterMm.Value) || s.DiameterMm.Value <= 0)
                        throw new ArgumentOutOfRangeException(nameof(request), $"Circle BlueSurf section #{i + 1} requires a finite positive DiameterMm.");
                }
                else if (s.ShapeType.Equals("Rectangle", StringComparison.OrdinalIgnoreCase) ||
                         s.ShapeType.Equals("Ellipse", StringComparison.OrdinalIgnoreCase))
                {
                    if (!s.WidthMm.HasValue || !double.IsFinite(s.WidthMm.Value) || s.WidthMm.Value <= 0 ||
                        !s.DepthMm.HasValue || !double.IsFinite(s.DepthMm.Value) || s.DepthMm.Value <= 0)
                        throw new ArgumentOutOfRangeException(nameof(request), $"{s.ShapeType} BlueSurf section #{i + 1} requires finite positive WidthMm and DepthMm.");
                }
                else if (s.ShapeType.Equals("Spline", StringComparison.OrdinalIgnoreCase) ||
                         (s.ShapeType.Equals("Polygon", StringComparison.OrdinalIgnoreCase) && request.SmoothSpline))
                {
                    var loops = SketchProfileBuilder.ResolveClosedLoops(s.PolygonPointsMm, s.LoopsMm, s.HoleLoopsMm);
                    foreach (var loop in loops)
                        _ = SketchProfileBuilder.PrepareClosedBSplineCoordsM(loop, request.FitToleranceMm, allowTriangleSubdivide: request.SmoothSpline);
                }
                else if (s.ShapeType.Equals("Polygon", StringComparison.OrdinalIgnoreCase))
                {
                    var loops = SketchProfileBuilder.ResolveClosedLoops(s.PolygonPointsMm, s.LoopsMm, s.HoleLoopsMm);
                    foreach (var loop in loops)
                        _ = SketchProfileBuilder.PrepareClosedPolygonMm(loop, request.FitToleranceMm);
                }
                else
                {
                    throw new ArgumentException($"Unsupported BlueSurf section ShapeType '{s.ShapeType}'. Expected Circle, Rectangle, Polygon, Ellipse, or Spline.", nameof(request));
                }
            }

            if (request.GuideCurves is { Count: > 0 })
            {
                for (int gi = 0; gi < request.GuideCurves.Count; gi++)
                {
                    var gc = request.GuideCurves[gi] ?? throw new ArgumentException($"BlueSurf guide curve #{gi + 1} cannot be null.", nameof(request));
                    string curveType = string.IsNullOrWhiteSpace(gc.CurveType) ? "Spline" : gc.CurveType.Trim();
                    if (!curveType.Equals("Spline", StringComparison.OrdinalIgnoreCase) &&
                        !curveType.Equals("Polyline", StringComparison.OrdinalIgnoreCase))
                        throw new ArgumentException($"Unsupported BlueSurf guide curve #{gi + 1} CurveType '{gc.CurveType}'. Expected 'Spline' or 'Polyline'.", nameof(request));
                    if (gc.PointsMm is null || gc.PointsMm.Count < 2)
                        throw new ArgumentException($"BlueSurf guide curve #{gi + 1} requires at least 2 3D points.", nameof(request));
                    for (int pi = 0; pi < gc.PointsMm.Count; pi++)
                    {
                        var pt = gc.PointsMm[pi] ?? throw new ArgumentException($"BlueSurf guide curve #{gi + 1} point #{pi + 1} cannot be null.", nameof(request));
                        if (!double.IsFinite(pt.X) || !double.IsFinite(pt.Y) || !double.IsFinite(pt.Z))
                            throw new ArgumentOutOfRangeException(nameof(request), $"BlueSurf guide curve #{gi + 1} point #{pi + 1} has non-finite coordinates.");
                        if (pi > 0)
                        {
                            var prev = gc.PointsMm[pi - 1];
                            double dx = pt.X - prev.X, dy = pt.Y - prev.Y, dz = pt.Z - prev.Z;
                            if (Math.Sqrt(dx * dx + dy * dy + dz * dz) < 1e-6)
                                throw new ArgumentException($"BlueSurf guide curve #{gi + 1} has coincident consecutive points at indices {pi - 1} and {pi}.", nameof(request));
                        }
                    }
                }
            }

            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "CreateBlueSurf", SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument, SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            ReferenceResolver.EnsureOrderedMode(doc);
            return CreateBlueSurfOnSta((object)doc, request);
        }, ct);

    private OperationResult CreateBlueSurfOnSta(object docObj, BlueSurfRequest request)
    {
        dynamic doc = docObj;
        int startTan = ResolveLoftContinuityConstant(request.StartContinuity, isBlueSurf: true);
        int endTan = ResolveLoftContinuityConstant(request.EndContinuity, isBlueSurf: true);
        int guideStartTan = ResolveLoftContinuityConstant(request.GuideStartContinuity, isBlueSurf: true);
        int guideEndTan = ResolveLoftContinuityConstant(request.GuideEndContinuity, isBlueSurf: true);

        int n = request.Sections.Count;
        var sectionObjs = new object[n];
        var createdProfiles = new List<dynamic>(n);
        var createdSketches = new List<dynamic>(n);
        var createdGuideFeatures = new List<dynamic>();
        var guideEdgeObjs = new List<object>();
        dynamic? createdSurf = null;
        Point2D? prevStartMm = null;

        try
        {
            for (int i = 0; i < n; i++)
            {
                var s = request.Sections[i];
                dynamic rp = ReferenceResolver.ResolveRefPlane(doc, request.BasePlane, s.PlaneOffsetMm);
                dynamic sketch = doc.Sketches.Add();
                createdSketches.Add(sketch);
                dynamic profile = sketch.Profiles.Add(rp);
                bool allowNested = false;

                if (s.ShapeType.Equals("Circle", StringComparison.OrdinalIgnoreCase))
                {
                    profile.Circles2d.AddByCenterRadius(
                        SeConstants.MmToM(s.CenterXMm),
                        SeConstants.MmToM(s.CenterYMm),
                        SeConstants.MmToM(s.DiameterMm!.Value / 2.0));
                    prevStartMm = new Point2D(s.CenterXMm + s.DiameterMm.Value / 2.0, s.CenterYMm);
                }
                else if (s.ShapeType.Equals("Rectangle", StringComparison.OrdinalIgnoreCase))
                {
                    double hw = s.WidthMm!.Value / 2.0;
                    double hd = s.DepthMm!.Value / 2.0;
                    var pts = new[]
                    {
                        new Point2D(s.CenterXMm - hw, s.CenterYMm - hd),
                        new Point2D(s.CenterXMm + hw, s.CenterYMm - hd),
                        new Point2D(s.CenterXMm + hw, s.CenterYMm + hd),
                        new Point2D(s.CenterXMm - hw, s.CenterYMm + hd)
                    };
                    DrawClosedPolygonOnProfile(profile, pts);
                    prevStartMm = pts[0];
                }
                else if (s.ShapeType.Equals("Ellipse", StringComparison.OrdinalIgnoreCase))
                {
                    double rxM = SeConstants.MmToM(s.WidthMm!.Value / 2.0);
                    double ryM = SeConstants.MmToM(s.DepthMm!.Value / 2.0);
                    double cxM = SeConstants.MmToM(s.CenterXMm);
                    double cyM = SeConstants.MmToM(s.CenterYMm);
                    double majorX = rxM >= ryM ? cxM + rxM : cxM;
                    double majorY = rxM >= ryM ? cyM : cyM + ryM;
                    double ratio = rxM >= ryM ? ryM / rxM : rxM / ryM;
                    profile.Ellipses2d.AddByCenter(cxM, cyM, majorX, majorY, ratio, SeConstants.IgGeom2dOrientCounterClockwise);
                    prevStartMm = new Point2D(SeConstants.MToMm(majorX), SeConstants.MToMm(majorY));
                }
                else if (s.ShapeType.Equals("Spline", StringComparison.OrdinalIgnoreCase) ||
                         (s.ShapeType.Equals("Polygon", StringComparison.OrdinalIgnoreCase) && request.SmoothSpline))
                {
                    var loops = SketchProfileBuilder.ResolveClosedLoops(s.PolygonPointsMm, s.LoopsMm, s.HoleLoopsMm);
                    allowNested = loops.Count > 1;
                    for (int li = 0; li < loops.Count; li++)
                    {
                        double[] coords = SketchProfileBuilder.PrepareClosedBSplineCoordsM(
                            loops[li],
                            request.FitToleranceMm,
                            li == 0 && request.AlignStartVertices ? prevStartMm : null,
                            allowTriangleSubdivide: request.SmoothSpline);
                        if (li == 0)
                            prevStartMm = new Point2D(SeConstants.MToMm(coords[0]), SeConstants.MToMm(coords[1]));
                        int ptCount = coords.Length / 2;
                        Array coordArr = coords;
                        profile.BSplineCurves2d.AddByPoints(3, ptCount, ref coordArr);
                    }
                }
                else
                {
                    var loops = SketchProfileBuilder.ResolveClosedLoops(s.PolygonPointsMm, s.LoopsMm, s.HoleLoopsMm);
                    allowNested = loops.Count > 1;
                    for (int li = 0; li < loops.Count; li++)
                    {
                        var prepared = SketchProfileBuilder.PrepareClosedPolygonMm(
                            loops[li],
                            request.FitToleranceMm,
                            li == 0 && request.AlignStartVertices ? prevStartMm : null);
                        if (li == 0)
                            prevStartMm = prepared[0];
                        DrawClosedPolygonOnProfile(profile, prepared);
                    }
                }

                int endFlags = allowNested
                    ? (SeConstants.IgProfileClosed | SeConstants.IgProfileAllowNested)
                    : SeConstants.IgProfileClosed;
                int endStatus = (int)profile.End(endFlags);
                if (endStatus != 0)
                    throw new InvalidOperationException($"BlueSurf section #{i + 1} closed profile validation failed with status {endStatus}.");

                createdProfiles.Add(profile);
                sectionObjs[i] = (object)profile;
            }

            // Build arbitrary 3D non-planar (or planar) guide rails via KeyPointCurves.AddEx -> construction curve edge (#51)
            if (request.GuideCurves is { Count: > 0 })
            {
                foreach (var gc in request.GuideCurves)
                {
                    var (kpcFeat, curveEdge) = Build3DKeyPointGuideCurve((object)doc, gc, _logger);
                    createdGuideFeatures.Add(kpcFeat);
                    guideEdgeObjs.Add(curveEdge);
                }
            }

            int beforeCount = (int)doc.Constructions.BlueSurfs.Count;
            object guideDispArr = guideEdgeObjs.Count > 0
                ? ComInterop.ToDispatchArray(guideEdgeObjs.ToArray())
                : ComInterop.EmptyDispatchArray;

            dynamic? surf = ComInterop.InvokeByRef(
                (object)doc.Constructions.BlueSurfs,
                "Add",
                [1, 2, 8],
                _logger,
                n,
                ComInterop.ToDispatchArray(sectionObjs),
                ComInterop.NullDispatchArray(n),
                startTan,
                request.StartContinuityMagnitude,
                endTan,
                request.EndContinuityMagnitude,
                guideEdgeObjs.Count,
                guideDispArr,
                guideStartTan,
                1.0,
                guideEndTan,
                1.0,
                request.WantEndCaps,
                request.Periodic);

            if (surf is null)
                throw new InvalidOperationException("Solid Edge BlueSurfs.Add returned null.");
            createdSurf = surf;

            ReferenceResolver.ValidateFeatureStatus(surf, "BlueSurf");
            int afterCount = (int)doc.Constructions.BlueSurfs.Count;
            if (afterCount <= beforeCount)
                throw new InvalidOperationException($"BlueSurfs.Add did not add a surface (count remained {afterCount}).");

            int faceCount = 0;
            try { faceCount = (int)surf.Faces(SeConstants.IgQueryAll).Count; }
            catch (Exception ex) { _logger.LogDebug(ex, "Could not read BlueSurf face count."); }
            if (faceCount == 0)
                throw new InvalidOperationException("BlueSurfs.Add succeeded without creating any surface faces.");

            foreach (dynamic prof in createdProfiles)
                SketchProfileBuilder.HideProfileSet((object)prof, _logger);

            ReferenceResolver.FitActiveView(doc);
            string name = ComInterop.TryGetName(surf, $"BlueSurf_{afterCount}");
            return new OperationResult(
                true,
                $"Created BlueSurf '{name}' through {n} cross-section(s) with {guideEdgeObjs.Count} 3D guide rail(s) ({faceCount} face(s), start={request.StartContinuity}, end={request.EndContinuity}, endCaps={request.WantEndCaps}, periodic={request.Periodic}).",
                name,
                new
                {
                    SurfaceIndex = afterCount,
                    Collection = "BlueSurfs",
                    ConstructionIndex = (int)doc.Constructions.Count,
                    SectionCount = n,
                    GuideCurveCount = guideEdgeObjs.Count,
                    FaceCount = faceCount,
                    request.StartContinuity,
                    request.EndContinuity
                });
        }
        catch
        {
            if (createdSurf is not null)
            {
                try { createdSurf.Delete(); }
                catch (Exception delEx) { _logger.LogWarning(delEx, "Could not delete failed BlueSurf feature during rollback."); }
            }
            for (int k = createdGuideFeatures.Count - 1; k >= 0; k--)
            {
                try { createdGuideFeatures[k].Delete(); }
                catch (Exception delEx) { _logger.LogWarning(delEx, "Could not delete orphaned BlueSurf 3D guide curve #{Index} after failure.", k + 1); }
            }
            for (int k = createdSketches.Count - 1; k >= 0; k--)
            {
                try { createdSketches[k].Delete(); }
                catch (Exception delEx) { _logger.LogWarning(delEx, "Could not delete orphaned BlueSurf sketch #{Index} after failure.", k + 1); }
            }
            throw;
        }
    }

    public Task<OperationResult> CreateMidSurfaceAsync(MidSurfaceRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (request is null)
                throw new ArgumentNullException(nameof(request));
            if (!double.IsFinite(request.OffsetMm))
                throw new ArgumentOutOfRangeException(nameof(request), "MidSurface OffsetMm must be finite.");
            if (request.ReferenceLayer < 0)
                throw new ArgumentOutOfRangeException(nameof(request), "MidSurface ReferenceLayer must be >= 0.");

            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "CreateMidSurface", SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            EnsureNoPendingNewBody(doc, nameof(CreateMidSurfaceAsync));
            ReferenceResolver.EnsureOrderedMode(doc);
            _ = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);

            int beforeCount = (int)doc.Constructions.MidSurfaces.Count;
            dynamic? surf = doc.Constructions.MidSurfaces.Add(SeConstants.MmToM(request.OffsetMm), request.ReferenceLayer);
            if (surf is null)
                throw new InvalidOperationException("Solid Edge MidSurfaces.Add returned null.");

            ReferenceResolver.ValidateFeatureStatus(surf, "MidSurface");
            int afterCount = (int)doc.Constructions.MidSurfaces.Count;
            if (afterCount <= beforeCount)
                throw new InvalidOperationException($"MidSurfaces.Add did not add a mid-surface (count remained {afterCount}).");

            int faceCount = 0;
            try { faceCount = (int)surf.Faces(SeConstants.IgQueryAll).Count; }
            catch (Exception ex) { _logger.LogDebug(ex, "Could not read MidSurface face count."); }
            if (faceCount == 0)
                throw new InvalidOperationException("MidSurfaces.Add succeeded without creating any mid-surface faces.");

            ReferenceResolver.FitActiveView(doc);
            string name = ComInterop.TryGetName(surf, $"MidSurface_{afterCount}");
            return new OperationResult(
                true,
                $"Created mid-surface '{name}' ({faceCount} face(s), offset {request.OffsetMm:F2} mm, refLayer={request.ReferenceLayer}).",
                name,
                new { SurfaceIndex = afterCount, Collection = "MidSurfaces", ConstructionIndex = (int)doc.Constructions.Count, FaceCount = faceCount });
        }, ct);

    private static object DrawClosedPolygonOnProfile(dynamic profile, IReadOnlyList<Point2D> pts)
    {
        // Normalize winding to CCW (positive signed area) for consistent loft/BlueSurf section orientation
        double signedArea2 = 0.0;
        for (int i = 0; i < pts.Count; i++)
        {
            var p1 = pts[i];
            var p2 = pts[(i + 1) % pts.Count];
            signedArea2 += (p1.X * p2.Y) - (p2.X * p1.Y);
        }
        var ordered = signedArea2 < 0 ? pts.Reverse().ToList() : pts;

        dynamic? firstLine = null;
        dynamic? prevLine = null;
        for (int i = 0; i < ordered.Count; i++)
        {
            var p1 = ordered[i];
            var p2 = ordered[(i + 1) % ordered.Count];
            dynamic line = profile.Lines2d.AddBy2Points(
                SeConstants.MmToM(p1.X), SeConstants.MmToM(p1.Y),
                SeConstants.MmToM(p2.X), SeConstants.MmToM(p2.Y));
            firstLine ??= line;
            if (prevLine is not null)
                profile.Relations2d.AddKeypoint(prevLine, SeConstants.IgLineEnd, line, SeConstants.IgLineStart, true);
            prevLine = line;
        }
        if (firstLine is not null && prevLine is not null)
            profile.Relations2d.AddKeypoint(prevLine, SeConstants.IgLineEnd, firstLine, SeConstants.IgLineStart, true);
        return (object)firstLine!;
    }

    private static string NormalizeSurfaceCollectionName(string? collection, string paramName)
    {
        if (string.IsNullOrWhiteSpace(collection))
            throw new ArgumentException("Surface collection name cannot be empty.", paramName);
        return collection.Trim().ToLowerInvariant() switch
        {
            "extruded" or "extrudedsurfaces" => "ExtrudedSurfaces",
            "offset" or "offsetsurfaces" => "OffsetSurfaces",
            "revolved" or "revolvedsurfaces" => "RevolvedSurfaces",
            "lofted" or "loftedsurfaces" => "LoftedSurfaces",
            "swept" or "sweptsurfaces" => "SweptSurfaces",
            "stitch" or "stitchsurfaces" => "StitchSurfaces",
            "copy" or "copysurfaces" => "CopySurfaces",
            "ruled" or "ruledsurfaces" => "RuledSurfaces",
            "bounded" or "surfacebyboundaries" => "SurfaceByBoundaries",
            "bluesurf" or "bluesurfs" => "BlueSurfs",
            "midsurface" or "midsurfaces" => "MidSurfaces",
            _ => throw new ArgumentException(
                $"Unsupported surface collection '{collection}'. Expected Extruded, Offset, Revolved, Lofted, Swept, Stitch, Copy, Ruled, Bounded, BlueSurf, or MidSurface.",
                paramName)
        };
    }

    private static dynamic GetSurfaceCollection(dynamic doc, string canonicalName) =>
        canonicalName switch
        {
            "ExtrudedSurfaces" => doc.Constructions.ExtrudedSurfaces,
            "OffsetSurfaces" => doc.Constructions.OffsetSurfaces,
            "RevolvedSurfaces" => doc.Constructions.RevolvedSurfaces,
            "LoftedSurfaces" => doc.Constructions.LoftedSurfaces,
            "SweptSurfaces" => doc.Constructions.SweptSurfaces,
            "StitchSurfaces" => doc.Constructions.StitchSurfaces,
            "CopySurfaces" => doc.Constructions.CopySurfaces,
            "RuledSurfaces" => doc.Constructions.RuledSurfaces,
            "SurfaceByBoundaries" => doc.Constructions.SurfaceByBoundaries,
            "BlueSurfs" => doc.Constructions.BlueSurfs,
            "MidSurfaces" => doc.Constructions.MidSurfaces,
            _ => throw new InvalidOperationException($"Unhandled surface collection '{canonicalName}'.")
        };
}
