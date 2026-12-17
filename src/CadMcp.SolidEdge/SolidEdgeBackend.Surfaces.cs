using CadMcp.Core.Models;
using CadMcp.SolidEdge.Interop;
using CadMcp.SolidEdge.Resolution;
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
            try { profile.Visible = false; } catch { }
            ReferenceResolver.FitActiveView(doc);

            int total = (int)doc.Constructions.ExtrudedSurfaces.Count;
            return new OperationResult(
                true,
                $"Created construction extruded surface ({segCount} segment(s), depth {depthMm:F2} mm).",
                ComInterop.TryGetName(surf, $"ExtrudedSurface_{total}"),
                new { SurfaceIndex = total });
        }, ct);

    public Task<OperationResult> CreateOffsetSurfaceAsync(
        int faceIndex,
        double offsetMm,
        bool flipSide = false,
        CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (!double.IsFinite(offsetMm) || offsetMm < 0)
                throw new ArgumentOutOfRangeException(nameof(offsetMm), "Offset surface distance must be a finite non-negative number.");

            dynamic doc = GetActiveDoc();
            ReferenceResolver.EnsureOrderedMode(doc);
            dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);
            dynamic allFaces = model.Body.Faces(SeConstants.IgQueryAll);
            int faceCount = (int)allFaces.Count;
            if (faceIndex < 1 || faceIndex > faceCount)
                throw new ArgumentOutOfRangeException(nameof(faceIndex), $"Face index {faceIndex} is out of range (1..{faceCount}).");

            dynamic face = allFaces.Item(faceIndex);
            int sideConst = flipSide ? SeConstants.IgLeft : SeConstants.IgRight;
            dynamic? surf = doc.Constructions.OffsetSurfaces.Add(sideConst, SeConstants.MmToM(offsetMm), face);
            if (surf is null)
                throw new InvalidOperationException($"Solid Edge failed to create offset surface from face #{faceIndex}.");

            ReferenceResolver.ValidateFeatureStatus(surf, "OffsetSurface");
            ReferenceResolver.FitActiveView(doc);

            int total = (int)doc.Constructions.OffsetSurfaces.Count;
            return new OperationResult(
                true,
                $"Created construction offset surface ({offsetMm:F2} mm) from face #{faceIndex}.",
                ComInterop.TryGetName(surf, $"OffsetSurface_{total}"),
                new { SurfaceIndex = total });
        }, ct);

    public Task<OperationResult> ThickenSurfaceAsync(
        int surfaceIndex,
        double thicknessMm,
        ExtrudeDirection direction = ExtrudeDirection.Positive,
        bool fromOffsetSurfaces = false,
        CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (!double.IsFinite(thicknessMm) || thicknessMm <= 0)
                throw new ArgumentOutOfRangeException(nameof(thicknessMm), "Thicken thickness must be a finite positive number.");

            int sideConst = direction switch
            {
                ExtrudeDirection.Positive => SeConstants.IgRight,
                ExtrudeDirection.Negative => SeConstants.IgLeft,
                ExtrudeDirection.Symmetric => SeConstants.IgSymmetric,
                _ => throw new ArgumentOutOfRangeException(nameof(direction), $"Unsupported thicken direction: {direction}.")
            };

            dynamic doc = GetActiveDoc();
            ReferenceResolver.EnsureOrderedMode(doc);

            dynamic collection = fromOffsetSurfaces
                ? doc.Constructions.OffsetSurfaces
                : doc.Constructions.ExtrudedSurfaces;
            string collName = fromOffsetSurfaces ? "OffsetSurfaces" : "ExtrudedSurfaces";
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

            dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: false);
            object?[] callArgs =
            [
                sideConst,
                SeConstants.MmToM(thicknessMm),
                faceCount,
                ComInterop.ToDispatchArray(faceObjs)
            ];
            dynamic? feat = ComInterop.InvokeByRef((object)model.Thickens, "Add", [3], _logger, callArgs);
            if (feat is null)
                throw new InvalidOperationException($"Solid Edge failed to thicken surface #{surfaceIndex}.");

            ReferenceResolver.ValidateFeatureStatus(feat, "Thicken");

            // Re-fetch active model to verify resulting solid body post-condition
            dynamic refreshed = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);
            double volMm3 = Math.Round(Convert.ToDouble(refreshed.Body.Volume) * 1e9, 4);
            ReferenceResolver.FitActiveView(doc);

            return new OperationResult(
                true,
                $"Thickened {collName}[{surfaceIndex}] ({faceCount} face(s)) by {thicknessMm:F2} mm ({direction}; active body volume: {volMm3:F2} mm³).",
                ComInterop.TryGetName(feat, "Thicken"),
                new { VolumeCubicMm = volMm3 });
        }, ct);
}
