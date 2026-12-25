using CadMcp.Core.Engineering;
using CadMcp.Core.Models;
using CadMcp.SolidEdge.Interop;
using CadMcp.SolidEdge.Resolution;
using CadMcp.SolidEdge.Sketching;
using CadMcp.SolidEdge.Topology;
using Microsoft.Extensions.Logging;

namespace CadMcp.SolidEdge;

public sealed partial class SolidEdgeBackend
{
    // === Tier 8 (#7): Assembly-Level Features & Assembly Bodies ===

    public Task<OperationResult> AddAssemblyExtrudedCutoutAsync(AssemblyExtrudedCutoutRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!Enum.IsDefined(request.Plane))
            throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported StandardPlane '{request.Plane}'.");
        if (!double.IsFinite(request.PlaneOffsetMm))
            throw new ArgumentOutOfRangeException(nameof(request), "PlaneOffsetMm must be finite.");
        if (!Enum.IsDefined(request.Shape))
            throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported AssemblyProfileShape '{request.Shape}'.");
        if (!Enum.IsDefined(request.ExtentType))
            throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported AssemblyCutoutExtentType '{request.ExtentType}'.");
        if (!Enum.IsDefined(request.Direction))
            throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported ExtrudeDirection '{request.Direction}'.");
        ValidateProfileShapeInputs(request.Shape, request.CenterXMm, request.CenterYMm, request.DiameterMm, request.WidthMm, request.HeightMm, request.PolygonPointsMm);
        if (request.ExtentType == AssemblyCutoutExtentType.Finite && (!double.IsFinite(request.DepthMm) || request.DepthMm <= 0))
            throw new ArgumentOutOfRangeException(nameof(request), "DepthMm must be a finite positive number when ExtentType is Finite.");
        ValidateScopeOccurrenceNames(request.ScopeOccurrences);

        return _session.RunOnStaAsync(() =>
        {
            dynamic assy = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(assy, "AddAssemblyExtrudedCutout", AssemblyOnlyDocTypes);

            var (scopeOccs, scopeNames) = ResolveScopeOccurrences((object)assy, request.ScopeOccurrences);
            var (targetPlane, createdOffsetPlane) = ResolveAssemblyFeaturePlane((object)assy, request.Plane, request.PlaneOffsetMm);
            BuiltProfile? built = null;
            SketchProfileBuilder? builder = null;
            dynamic? created = null;

            try
            {
                double volBefore = GetAssemblyVolumeMm3Internal((object)assy);
                dynamic coll = assy.AssemblyFeatures.AssemblyFeaturesExtrudedCutouts;
                int countBefore = (int)coll.Count;

                (builder, built) = BuildClosedAssemblyProfile(
                    (object)assy, targetPlane, request.Shape,
                    request.CenterXMm, request.CenterYMm,
                    request.DiameterMm, request.WidthMm, request.HeightMm, request.PolygonPointsMm,
                    "AssemblyExtrudedCutout");

                int extType = request.ExtentType == AssemblyCutoutExtentType.ThroughAll
                    ? SeConstants.IgThroughAll
                    : SeConstants.IgFinite;
                int extSide = MapExtrudeDirection(request.Direction);
                double depthM = request.ExtentType == AssemblyCutoutExtentType.ThroughAll
                    ? 0.0
                    : SeConstants.MmToM(request.DepthMm);

                object?[] args =
                [
                    scopeOccs.Length,
                    ComInterop.ToUnknownArray(scopeOccs),
                    1,
                    ComInterop.ToUnknownArray((object)built.Profile),
                    extType,
                    extSide,
                    SeConstants.IgLeft,
                    depthM,
                    ComInterop.NullUnknown,
                    SeConstants.IgTangentNormal,
                    ComInterop.NullUnknown,
                    ComInterop.NullUnknown
                ];

                created = ComInterop.InvokeByRef((object)coll, "Add", [1, 3, 5, 7, 9], _logger, args);
                if (created is null)
                    throw new InvalidOperationException("AssemblyFeaturesExtrudedCutouts.Add returned null.");

                ReferenceResolver.ValidateFeatureStatus(created, "AssemblyExtrudedCutout");
                int countAfter = (int)coll.Count;
                if (countAfter <= countBefore)
                    throw new InvalidOperationException($"AssemblyFeaturesExtrudedCutouts.Count did not increment ({countBefore} -> {countAfter}).");

                built.Hide();

                double volAfter = GetAssemblyVolumeMm3Internal((object)assy);
                double volDelta = volAfter - volBefore;
                if (!double.IsFinite(volDelta) || volAfter >= volBefore - 1e-3)
                    throw new InvalidOperationException(
                        $"Assembly extruded cutout did not remove material from scoped occurrence(s) [{string.Join(", ", scopeNames)}] (volume {volBefore:F2} -> {volAfter:F2} mm³). Verify profile position, plane, direction, and scope.");

                string featName = ComInterop.TryGetName(created, $"Cutout_{countAfter}");
                return new OperationResult(
                    true,
                    $"Created assembly extruded cutout '{featName}' ({request.Shape}, {request.ExtentType}, Δvol={volDelta:F2} mm³) across {scopeOccs.Length} occurrence(s).",
                    featName,
                    new
                    {
                        Name = featName,
                        ScopeOccurrences = scopeNames,
                        VolumeBeforeMm3 = Math.Round(volBefore, 4),
                        VolumeAfterMm3 = Math.Round(volAfter, 4),
                        VolumeDeltaMm3 = Math.Round(volDelta, 4)
                    });
            }
            catch
            {
                TryCleanupAssemblyFeature(created, built, builder, createdOffsetPlane);
                throw;
            }
        }, ct);
    }

    public Task<OperationResult> AddAssemblyHoleAsync(AssemblyHoleRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!double.IsFinite(request.DiameterMm) || request.DiameterMm <= 0)
            throw new ArgumentOutOfRangeException(nameof(request), "DiameterMm must be a finite positive number.");
        if (!Enum.IsDefined(request.Plane))
            throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported StandardPlane '{request.Plane}'.");
        if (!double.IsFinite(request.PlaneOffsetMm))
            throw new ArgumentOutOfRangeException(nameof(request), "PlaneOffsetMm must be finite.");
        if (!Enum.IsDefined(request.HoleType))
            throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported AssemblyHoleType '{request.HoleType}'.");
        if (!Enum.IsDefined(request.Direction) || request.Direction == ExtrudeDirection.Symmetric)
            throw new ArgumentException("Assembly hole direction must be 'Positive' or 'Negative' (Solid Edge holes do not support Symmetric extent).", nameof(request));
        if (!request.ThroughAll && (!double.IsFinite(request.DepthMm) || request.DepthMm <= 0))
            throw new ArgumentOutOfRangeException(nameof(request), "DepthMm must be a finite positive number when ThroughAll is false.");
        if (request.HoleCentersMm is { Count: > 0 })
        {
            var seenPts = new HashSet<(double, double)>();
            foreach (var pt in request.HoleCentersMm)
            {
                if (pt is null)
                    throw new ArgumentException("HoleCentersMm cannot contain null points.", nameof(request));
                if (!double.IsFinite(pt.X) || !double.IsFinite(pt.Y))
                    throw new ArgumentOutOfRangeException(nameof(request), "All HoleCentersMm coordinates must be finite.");
                if (!seenPts.Add((Math.Round(pt.X, 6), Math.Round(pt.Y, 6))))
                    throw new ArgumentException($"Duplicate hole center ({pt.X}, {pt.Y}) in HoleCentersMm.", nameof(request));
            }
        }
        else if (!double.IsFinite(request.CenterXMm) || !double.IsFinite(request.CenterYMm))
        {
            throw new ArgumentOutOfRangeException(nameof(request), "CenterXMm and CenterYMm must be finite.");
        }

        switch (request.HoleType)
        {
            case AssemblyHoleType.Counterbore:
                if (request.CounterboreDiameterMm is null || !double.IsFinite(request.CounterboreDiameterMm.Value) || request.CounterboreDiameterMm.Value <= request.DiameterMm)
                    throw new ArgumentException("CounterboreDiameterMm must be finite and greater than DiameterMm for Counterbore holes.", nameof(request));
                if (request.CounterboreDepthMm is null || !double.IsFinite(request.CounterboreDepthMm.Value) || request.CounterboreDepthMm.Value <= 0)
                    throw new ArgumentException("CounterboreDepthMm must be finite and positive for Counterbore holes.", nameof(request));
                break;
            case AssemblyHoleType.Tapped:
                if (string.IsNullOrWhiteSpace(request.ThreadDesignation))
                    throw new ArgumentException("ThreadDesignation is required for Tapped holes (e.g. 'M6x1.0', 'M8').", nameof(request));
                break;
        }
        ValidateScopeOccurrenceNames(request.ScopeOccurrences);

        return _session.RunOnStaAsync(() =>
        {
            dynamic assy = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(assy, "AddAssemblyHole", AssemblyOnlyDocTypes);

            var (scopeOccs, scopeNames) = ResolveScopeOccurrences((object)assy, request.ScopeOccurrences);
            var (targetPlane, createdOffsetPlane) = ResolveAssemblyFeaturePlane((object)assy, request.Plane, request.PlaneOffsetMm);
            BuiltProfile? built = null;
            SketchProfileBuilder? builder = null;
            dynamic? created = null;
            object? holeDataObj = null;

            try
            {
                double volBefore = GetAssemblyVolumeMm3Internal((object)assy);
                dynamic coll = assy.AssemblyFeatures.AssemblyFeaturesHoles;
                int countBefore = (int)coll.Count;

                var centers = request.HoleCentersMm is { Count: > 0 }
                    ? request.HoleCentersMm
                    : [new Point2D(request.CenterXMm, request.CenterYMm)];

                builder = SketchProfileBuilder.Begin((object)assy, targetPlane, _logger);
                foreach (var pt in centers)
                    builder.AddHolePoint(pt.X, pt.Y);
                built = builder.CompleteOpen("AssemblyHole");

                // Verified Solid Edge 2026 COM invariant: Profile.End(0) splits multiple Holes2d points
                // into separate Profile objects inside ProfileSet.Profiles; pass ALL of them and assert count.
                object[] holeProfiles = GetAllProfilesInSet((object)built.Profile);
                if (holeProfiles.Length != centers.Count)
                    throw new InvalidOperationException(
                        $"Assembly hole profile split mismatch: expected {centers.Count} profile(s) in ProfileSet.Profiles after End(0), found {holeProfiles.Length}.");

                var (hd, effectiveDiaMm, threadTableMatched) = BuildAssemblyHoleData((object)assy, request);
                holeDataObj = hd;

                int extSide = request.Direction == ExtrudeDirection.Positive ? SeConstants.IgRight : SeConstants.IgLeft;
                int extType = request.ThroughAll ? SeConstants.IgThroughAll : SeConstants.IgFinite;
                double depthM = request.ThroughAll ? 0.0 : SeConstants.MmToM(request.DepthMm);

                object?[] args =
                [
                    (uint)scopeOccs.Length,
                    ComInterop.ToUnknownArray(scopeOccs),
                    (uint)holeProfiles.Length,
                    ComInterop.ToUnknownArray(holeProfiles),
                    extSide,
                    hd,
                    extType,
                    depthM,
                    ComInterop.NullUnknown,
                    ComInterop.NullUnknown,
                    ComInterop.NullUnknown,
                    SeConstants.IgTangentNormal
                ];

                created = ComInterop.InvokeByRef((object)coll, "Add", [1, 3, 4, 7, 11], _logger, args);
                if (created is null)
                    throw new InvalidOperationException("AssemblyFeaturesHoles.Add returned null.");

                ReferenceResolver.ValidateFeatureStatus(created, "AssemblyHole");
                int countAfter = (int)coll.Count;
                if (countAfter <= countBefore)
                    throw new InvalidOperationException($"AssemblyFeaturesHoles.Count did not increment ({countBefore} -> {countAfter}).");

                built.Hide();

                double volAfter = GetAssemblyVolumeMm3Internal((object)assy);
                double volDelta = volAfter - volBefore;
                if (!double.IsFinite(volDelta) || volAfter >= volBefore - 1e-3)
                    throw new InvalidOperationException(
                        $"Assembly hole did not remove material from scoped occurrence(s) [{string.Join(", ", scopeNames)}] (volume {volBefore:F2} -> {volAfter:F2} mm³).");

                string featName = ComInterop.TryGetName(created, $"Hole_{countAfter}");
                string threadNote = request.HoleType == AssemblyHoleType.Tapped && !threadTableMatched
                    ? " [warning: thread designation not found in Solid Edge hole table; using catalog tap-drill fallback]"
                    : string.Empty;
                string cbNote = request.HoleType == AssemblyHoleType.Counterbore && Math.Abs(request.CounterboreDepthMm!.Value - 12.7) > 0.05
                    ? " [warning: Solid Edge 2026 AssemblyFeaturesHoles ignores HoleData.CounterboreDepth and uses 12.7 mm (0.5 in); use cad_add_assembly_extruded_cutout for custom CB depth]"
                    : string.Empty;
                return new OperationResult(
                    true,
                    $"Created assembly {request.HoleType} hole '{featName}' (Ø{effectiveDiaMm:F2} mm × {centers.Count} location(s), Δvol={volDelta:F2} mm³) across {scopeOccs.Length} occurrence(s).{threadNote}{cbNote}",
                    featName,
                    new
                    {
                        Name = featName,
                        HoleType = request.HoleType.ToString(),
                        DiameterMm = effectiveDiaMm,
                        HoleCount = centers.Count,
                        ThreadTableMatched = request.HoleType == AssemblyHoleType.Tapped ? (bool?)threadTableMatched : null,
                        ScopeOccurrences = scopeNames,
                        VolumeBeforeMm3 = Math.Round(volBefore, 4),
                        VolumeAfterMm3 = Math.Round(volAfter, 4),
                        VolumeDeltaMm3 = Math.Round(volDelta, 4)
                    });
            }
            catch
            {
                TryCleanupAssemblyFeature(created, built, builder, createdOffsetPlane);
                if (holeDataObj is not null)
                    TryDeleteFeatureBestEffort(holeDataObj, "HoleData");
                throw;
            }
        }, ct);
    }

    public Task<OperationResult> AddAssemblyRevolvedCutoutAsync(AssemblyRevolvedCutoutRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidateRevolvedInputs(request.PolygonPointsMm, request.AxisStartMm, request.AxisEndMm, request.Plane, request.PlaneOffsetMm, request.AngleDeg, request.Direction);
        ValidateScopeOccurrenceNames(request.ScopeOccurrences);

        return _session.RunOnStaAsync(() =>
        {
            dynamic assy = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(assy, "AddAssemblyRevolvedCutout", AssemblyOnlyDocTypes);

            var (scopeOccs, scopeNames) = ResolveScopeOccurrences((object)assy, request.ScopeOccurrences);
            var (targetPlane, createdOffsetPlane) = ResolveAssemblyFeaturePlane((object)assy, request.Plane, request.PlaneOffsetMm);
            BuiltProfile? built = null;
            SketchProfileBuilder? builder = null;
            dynamic? created = null;

            try
            {
                double volBefore = GetAssemblyVolumeMm3Internal((object)assy);
                dynamic coll = assy.AssemblyFeatures.AssemblyFeaturesRevolvedCutouts;
                int countBefore = (int)coll.Count;

                builder = SketchProfileBuilder.Begin((object)assy, targetPlane, _logger);
                built = builder
                    .AddClosedPolygon(request.PolygonPointsMm)
                    .AddAxisOfRevolution(request.AxisStartMm, request.AxisEndMm)
                    .CompleteClosed("AssemblyRevolvedCutout");

                int extSide = MapExtrudeDirection(request.Direction);
                double angleRad = SeConstants.DegToRad(Math.Min(request.AngleDeg, 360.0));

                object?[] args =
                [
                    scopeOccs.Length,
                    ComInterop.ToUnknownArray(scopeOccs),
                    1,
                    ComInterop.ToUnknownArray((object)built.Profile),
                    (object)built.RefAxis!,
                    SeConstants.IgFinite,
                    extSide,
                    SeConstants.IgLeft,
                    angleRad,
                    ComInterop.NullUnknown,
                    SeConstants.IgTangentNormal,
                    ComInterop.NullUnknown,
                    ComInterop.NullUnknown
                ];

                created = ComInterop.InvokeByRef((object)coll, "Add", [1, 3, 8, 10], _logger, args);
                if (created is null)
                    throw new InvalidOperationException("AssemblyFeaturesRevolvedCutouts.Add returned null.");

                ReferenceResolver.ValidateFeatureStatus(created, "AssemblyRevolvedCutout");
                int countAfter = (int)coll.Count;
                if (countAfter <= countBefore)
                    throw new InvalidOperationException($"AssemblyFeaturesRevolvedCutouts.Count did not increment ({countBefore} -> {countAfter}).");

                built.Hide();

                double volAfter = GetAssemblyVolumeMm3Internal((object)assy);
                double volDelta = volAfter - volBefore;
                if (!double.IsFinite(volDelta) || volAfter >= volBefore - 1e-3)
                    throw new InvalidOperationException(
                        $"Assembly revolved cutout did not remove material from scoped occurrence(s) [{string.Join(", ", scopeNames)}] (volume {volBefore:F2} -> {volAfter:F2} mm³).");

                string featName = ComInterop.TryGetName(created, $"RevolvedCutout_{countAfter}");
                return new OperationResult(
                    true,
                    $"Created assembly revolved cutout '{featName}' ({request.AngleDeg:F1}°, Δvol={volDelta:F2} mm³) across {scopeOccs.Length} occurrence(s).",
                    featName,
                    new
                    {
                        Name = featName,
                        AngleDeg = request.AngleDeg,
                        ScopeOccurrences = scopeNames,
                        VolumeBeforeMm3 = Math.Round(volBefore, 4),
                        VolumeAfterMm3 = Math.Round(volAfter, 4),
                        VolumeDeltaMm3 = Math.Round(volDelta, 4)
                    });
            }
            catch
            {
                TryCleanupAssemblyFeature(created, built, builder, createdOffsetPlane);
                throw;
            }
        }, ct);
    }

    public Task<OperationResult> AddAssemblyExtrudedProtrusionAsync(AssemblyExtrudedProtrusionRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!double.IsFinite(request.DepthMm) || request.DepthMm <= 0)
            throw new ArgumentOutOfRangeException(nameof(request), "DepthMm must be a finite positive number.");
        if (!Enum.IsDefined(request.Plane))
            throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported StandardPlane '{request.Plane}'.");
        if (!double.IsFinite(request.PlaneOffsetMm))
            throw new ArgumentOutOfRangeException(nameof(request), "PlaneOffsetMm must be finite.");
        if (!Enum.IsDefined(request.Shape))
            throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported AssemblyProfileShape '{request.Shape}'.");
        if (!Enum.IsDefined(request.Direction))
            throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported ExtrudeDirection '{request.Direction}'.");
        ValidateProfileShapeInputs(request.Shape, request.CenterXMm, request.CenterYMm, request.DiameterMm, request.WidthMm, request.HeightMm, request.PolygonPointsMm);

        return _session.RunOnStaAsync(() =>
        {
            dynamic assy = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(assy, "AddAssemblyExtrudedProtrusion", AssemblyOnlyDocTypes);

            var (targetPlane, createdOffsetPlane) = ResolveAssemblyFeaturePlane((object)assy, request.Plane, request.PlaneOffsetMm);
            BuiltProfile? built = null;
            SketchProfileBuilder? builder = null;
            dynamic? created = null;

            try
            {
                dynamic coll = assy.AssemblyFeatures.ExtrudedProtrusions;
                int countBefore = (int)coll.Count;

                (builder, built) = BuildClosedAssemblyProfile(
                    (object)assy, targetPlane, request.Shape,
                    request.CenterXMm, request.CenterYMm,
                    request.DiameterMm, request.WidthMm, request.HeightMm, request.PolygonPointsMm,
                    "AssemblyExtrudedProtrusion");

                int extSide = MapExtrudeDirection(request.Direction);
                object?[] args =
                [
                    1,
                    ComInterop.ToUnknownArray((object)built.Profile),
                    SeConstants.IgFinite,
                    extSide,
                    SeConstants.IgLeft,
                    SeConstants.MmToM(request.DepthMm),
                    ComInterop.NullUnknown,
                    SeConstants.IgTangentNormal,
                    ComInterop.NullUnknown,
                    ComInterop.NullUnknown
                ];

                created = ComInterop.InvokeByRef((object)coll, "Add", [1, 3, 5, 7], _logger, args);
                if (created is null)
                    throw new InvalidOperationException("AssemblyFeatures.ExtrudedProtrusions.Add returned null.");

                ReferenceResolver.ValidateFeatureStatus(created, "AssemblyExtrudedProtrusion");
                int countAfter = (int)coll.Count;
                if (countAfter <= countBefore)
                    throw new InvalidOperationException($"AssemblyFeatures.ExtrudedProtrusions.Count did not increment ({countBefore} -> {countAfter}).");

                built.Hide();

                var (bodyName, bodyType, bodyVolMm3) = ValidateAssemblyFeatureBody((object)created, "AssemblyExtrudedProtrusion");
                int bodyCount = (int)assy.AssemblyBodies.Count;
                string featName = ComInterop.TryGetName(created, $"Protrusion_{countAfter}");

                return new OperationResult(
                    true,
                    $"Created assembly extruded protrusion '{featName}' ({request.Shape}, depth={request.DepthMm:F2} mm, body='{bodyName}', vol={bodyVolMm3:F2} mm³).",
                    featName,
                    new
                    {
                        Name = featName,
                        AssemblyBodyName = bodyName,
                        AssemblyBodyType = bodyType,
                        BodyVolumeCubicMm = Math.Round(bodyVolMm3, 4),
                        AssemblyBodyCount = bodyCount
                    });
            }
            catch
            {
                TryCleanupAssemblyFeature(created, built, builder, createdOffsetPlane);
                throw;
            }
        }, ct);
    }

    public Task<OperationResult> AddAssemblyRevolvedProtrusionAsync(AssemblyRevolvedProtrusionRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidateRevolvedInputs(request.PolygonPointsMm, request.AxisStartMm, request.AxisEndMm, request.Plane, request.PlaneOffsetMm, request.AngleDeg, request.Direction);

        return _session.RunOnStaAsync(() =>
        {
            dynamic assy = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(assy, "AddAssemblyRevolvedProtrusion", AssemblyOnlyDocTypes);

            var (targetPlane, createdOffsetPlane) = ResolveAssemblyFeaturePlane((object)assy, request.Plane, request.PlaneOffsetMm);
            BuiltProfile? built = null;
            SketchProfileBuilder? builder = null;
            dynamic? created = null;

            try
            {
                dynamic coll = assy.AssemblyFeatures.RevolvedProtrusions;
                int countBefore = (int)coll.Count;

                builder = SketchProfileBuilder.Begin((object)assy, targetPlane, _logger);
                built = builder
                    .AddClosedPolygon(request.PolygonPointsMm)
                    .AddAxisOfRevolution(request.AxisStartMm, request.AxisEndMm)
                    .CompleteClosed("AssemblyRevolvedProtrusion");

                int extSide = MapExtrudeDirection(request.Direction);
                double angleRad = SeConstants.DegToRad(Math.Min(request.AngleDeg, 360.0));

                object?[] args =
                [
                    1,
                    ComInterop.ToUnknownArray((object)built.Profile),
                    (object)built.RefAxis!,
                    SeConstants.IgFinite,
                    extSide,
                    SeConstants.IgLeft,
                    angleRad,
                    ComInterop.NullUnknown,
                    SeConstants.IgTangentNormal,
                    ComInterop.NullUnknown,
                    ComInterop.NullUnknown
                ];

                created = ComInterop.InvokeByRef((object)coll, "Add", [1, 6, 8], _logger, args);
                if (created is null)
                    throw new InvalidOperationException("AssemblyFeatures.RevolvedProtrusions.Add returned null.");

                ReferenceResolver.ValidateFeatureStatus(created, "AssemblyRevolvedProtrusion");
                int countAfter = (int)coll.Count;
                if (countAfter <= countBefore)
                    throw new InvalidOperationException($"AssemblyFeatures.RevolvedProtrusions.Count did not increment ({countBefore} -> {countAfter}).");

                built.Hide();

                var (bodyName, bodyType, bodyVolMm3) = ValidateAssemblyFeatureBody((object)created, "AssemblyRevolvedProtrusion");
                int bodyCount = (int)assy.AssemblyBodies.Count;
                string featName = ComInterop.TryGetName(created, $"RevolvedProtrusion_{countAfter}");

                return new OperationResult(
                    true,
                    $"Created assembly revolved protrusion '{featName}' ({request.AngleDeg:F1}°, body='{bodyName}', vol={bodyVolMm3:F2} mm³).",
                    featName,
                    new
                    {
                        Name = featName,
                        AngleDeg = request.AngleDeg,
                        AssemblyBodyName = bodyName,
                        AssemblyBodyType = bodyType,
                        BodyVolumeCubicMm = Math.Round(bodyVolMm3, 4),
                        AssemblyBodyCount = bodyCount
                    });
            }
            catch
            {
                TryCleanupAssemblyFeature(created, built, builder, createdOffsetPlane);
                throw;
            }
        }, ct);
    }

    public Task<OperationResult> PatternAssemblyFeatureAsync(AssemblyFeaturePatternRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidateFeatureNames(request.FeatureNames, nameof(request));
        if (!Enum.IsDefined(request.Mode))
            throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported AssemblyFeaturePatternMode '{request.Mode}'.");
        if (!Enum.IsDefined(request.Plane))
            throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported StandardPlane '{request.Plane}'.");
        if (!double.IsFinite(request.PlaneOffsetMm))
            throw new ArgumentOutOfRangeException(nameof(request), "PlaneOffsetMm must be finite.");

        if (request.Mode == AssemblyFeaturePatternMode.Rectangular)
        {
            if (request.CountX < 1 || request.CountY < 1)
                throw new ArgumentOutOfRangeException(nameof(request), "CountX and CountY must be >= 1.");
            if (request.CountX == 1 && request.CountY == 1)
                throw new ArgumentException("Rectangular pattern requires CountX > 1 or CountY > 1.", nameof(request));
            if (!double.IsFinite(request.SpacingXMm) || !double.IsFinite(request.SpacingYMm))
                throw new ArgumentOutOfRangeException(nameof(request), "SpacingXMm and SpacingYMm must be finite.");
            if (request.CountX > 1 && Math.Abs(request.SpacingXMm) < 1e-6)
                throw new ArgumentOutOfRangeException(nameof(request), "SpacingXMm must be non-zero when CountX > 1.");
            if (request.CountY > 1 && Math.Abs(request.SpacingYMm) < 1e-6)
                throw new ArgumentOutOfRangeException(nameof(request), "SpacingYMm must be non-zero when CountY > 1.");
        }
        else
        {
            if (request.CircularCount < 2)
                throw new ArgumentOutOfRangeException(nameof(request), "CircularCount must be >= 2.");
            if (!double.IsFinite(request.CenterXMm) || !double.IsFinite(request.CenterYMm))
                throw new ArgumentOutOfRangeException(nameof(request), "CenterXMm and CenterYMm must be finite.");
            if (!double.IsFinite(request.RadiusMm) || request.RadiusMm <= 0)
                throw new ArgumentOutOfRangeException(nameof(request), "RadiusMm must be finite and positive.");
            if (!double.IsFinite(request.StartAngleDeg) || !double.IsFinite(request.TotalAngleDeg) || request.TotalAngleDeg <= 0 || request.TotalAngleDeg > 360.0)
                throw new ArgumentOutOfRangeException(nameof(request), "TotalAngleDeg must be in (0, 360] and StartAngleDeg must be finite.");
        }

        return _session.RunOnStaAsync(() =>
        {
            dynamic assy = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(assy, "PatternAssemblyFeature", AssemblyOnlyDocTypes);

            var featObjs = ResolveMutableAssemblyFeatures((object)assy, request.FeatureNames, "pattern");
            var (targetPlane, createdOffsetPlane) = ResolveAssemblyFeaturePlane((object)assy, request.Plane, request.PlaneOffsetMm);
            BuiltProfile? built = null;
            SketchProfileBuilder? builder = null;
            dynamic? created = null;

            try
            {
                double volBefore = GetAssemblyVolumeMm3Internal((object)assy);
                int bodiesBefore = (int)assy.AssemblyBodies.Count;
                dynamic coll = assy.AssemblyFeatures.AssemblyFeaturesPatterns;
                int countBefore = (int)coll.Count;

                builder = SketchProfileBuilder.Begin((object)assy, targetPlane, _logger);
                if (request.Mode == AssemblyFeaturePatternMode.Rectangular)
                {
                    builder.AddRectangularPattern(request.CountX, request.CountY, request.SpacingXMm, request.SpacingYMm);
                }
                else
                {
                    // Verified Solid Edge 2026 COM invariant: assembly circular patterns require
                    // SePatternFixedOffset (2) — SePatternFitOffset (0) only produces 1 extra copy.
                    double cx = SeConstants.MmToM(request.CenterXMm);
                    double cy = SeConstants.MmToM(request.CenterYMm);
                    double r = SeConstants.MmToM(request.RadiusMm);
                    double startRad = SeConstants.DegToRad(request.StartAngleDeg);
                    double sx = cx + r * Math.Cos(startRad);
                    double sy = cy + r * Math.Sin(startRad);
                    bool isFullCircle = Math.Abs(request.TotalAngleDeg - 360.0) < 1e-3;
                    double stepRad = isFullCircle
                        ? SeConstants.DegToRad(360.0 / request.CircularCount)
                        : SeConstants.DegToRad(request.TotalAngleDeg / (request.CircularCount - 1));

                    dynamic prof = builder.CompleteWithoutEnd().Profile;
                    if (isFullCircle)
                        prof.CircularPatterns2d.AddByCircle(cx, cy, sx, sy, SeConstants.IgGeom2dOrientCounterClockwise, SeConstants.SePatternFixedOffset, request.CircularCount, stepRad);
                    else
                        prof.CircularPatterns2d.AddByArc(cx, cy, sx, sy, SeConstants.DegToRad(request.TotalAngleDeg), SeConstants.IgGeom2dOrientCounterClockwise, SeConstants.SePatternFixedOffset, request.CircularCount, stepRad);
                }
                built = builder.CompleteOpen("AssemblyFeaturePattern");

                // Verified Solid Edge 2026 COM invariant: AssemblyFeaturesPatterns.Add MUST use SeSmartPattern (0).
                object?[] args =
                [
                    featObjs.Length,
                    ComInterop.ToUnknownArray(featObjs),
                    (object)built.Profile,
                    SeConstants.SeSmartPattern
                ];
                created = ComInterop.InvokeByRef((object)coll, "Add", [1], _logger, args);
                if (created is null)
                    throw new InvalidOperationException("AssemblyFeaturesPatterns.Add returned null.");

                ReferenceResolver.ValidateFeatureStatus(created, "AssemblyFeaturePattern");
                int countAfter = (int)coll.Count;
                if (countAfter <= countBefore)
                    throw new InvalidOperationException($"AssemblyFeaturesPatterns.Count did not increment ({countBefore} -> {countAfter}).");

                built.Hide();

                double volAfter = GetAssemblyVolumeMm3Internal((object)assy);
                int bodiesAfter = (int)assy.AssemblyBodies.Count;
                double volDelta = volAfter - volBefore;
                if (!double.IsFinite(volDelta) || (Math.Abs(volDelta) <= 1e-3 && bodiesAfter <= bodiesBefore))
                    throw new InvalidOperationException(
                        $"Assembly feature pattern did not change assembly volume or body count (volume {volBefore:F2} -> {volAfter:F2} mm³, bodies {bodiesBefore} -> {bodiesAfter}).");

                string featName = ComInterop.TryGetName(created, $"Pattern_{countAfter}");
                string summary = request.Mode == AssemblyFeaturePatternMode.Rectangular
                    ? $"{request.CountX}x{request.CountY} rectangular ({request.SpacingXMm}x{request.SpacingYMm} mm)"
                    : $"{request.CircularCount}x circular (R={request.RadiusMm} mm, sweep={request.TotalAngleDeg}°)";

                return new OperationResult(
                    true,
                    $"Created assembly feature pattern '{featName}' ({summary}, Δvol={volDelta:F2} mm³).",
                    featName,
                    new
                    {
                        Name = featName,
                        Mode = request.Mode.ToString(),
                        VolumeBeforeMm3 = Math.Round(volBefore, 4),
                        VolumeAfterMm3 = Math.Round(volAfter, 4),
                        VolumeDeltaMm3 = Math.Round(volDelta, 4),
                        AssemblyBodyCount = bodiesAfter
                    });
            }
            catch
            {
                TryCleanupAssemblyFeature(created, built, builder, createdOffsetPlane);
                throw;
            }
        }, ct);
    }

    public Task<OperationResult> MirrorAssemblyFeatureAsync(AssemblyFeatureMirrorRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidateFeatureNames(request.FeatureNames, nameof(request));
        if (!Enum.IsDefined(request.MirrorPlane))
            throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported StandardPlane '{request.MirrorPlane}'.");
        if (!double.IsFinite(request.PlaneOffsetMm))
            throw new ArgumentOutOfRangeException(nameof(request), "PlaneOffsetMm must be finite.");

        return _session.RunOnStaAsync(() =>
        {
            dynamic assy = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(assy, "MirrorAssemblyFeature", AssemblyOnlyDocTypes);

            var featObjs = ResolveMutableAssemblyFeatures((object)assy, request.FeatureNames, "mirror");
            var (mirrorPlane, createdOffsetPlane) = ResolveAssemblyFeaturePlane((object)assy, request.MirrorPlane, request.PlaneOffsetMm);
            dynamic? created = null;

            try
            {
                double volBefore = GetAssemblyVolumeMm3Internal((object)assy);
                int bodiesBefore = (int)assy.AssemblyBodies.Count;
                dynamic coll = assy.AssemblyFeatures.AssemblyFeaturesMirrors;
                int countBefore = (int)coll.Count;

                object?[] args =
                [
                    featObjs.Length,
                    ComInterop.ToUnknownArray(featObjs),
                    mirrorPlane,
                    SeConstants.MirrorOptionNormal
                ];
                created = ComInterop.InvokeByRef((object)coll, "Add", [1], _logger, args);
                if (created is null)
                    throw new InvalidOperationException("AssemblyFeaturesMirrors.Add returned null.");

                ReferenceResolver.ValidateFeatureStatus(created, "AssemblyFeatureMirror");
                int countAfter = (int)coll.Count;
                if (countAfter <= countBefore)
                    throw new InvalidOperationException($"AssemblyFeaturesMirrors.Count did not increment ({countBefore} -> {countAfter}).");

                double volAfter = GetAssemblyVolumeMm3Internal((object)assy);
                int bodiesAfter = (int)assy.AssemblyBodies.Count;
                double volDelta = volAfter - volBefore;
                if (!double.IsFinite(volDelta) || (Math.Abs(volDelta) <= 1e-3 && bodiesAfter <= bodiesBefore))
                    throw new InvalidOperationException(
                        $"Assembly feature mirror did not change assembly volume or body count (volume {volBefore:F2} -> {volAfter:F2} mm³, bodies {bodiesBefore} -> {bodiesAfter}).");

                string featName = ComInterop.TryGetName(created, $"Mirror_{countAfter}");
                return new OperationResult(
                    true,
                    $"Mirrored {featObjs.Length} assembly feature(s) across {request.MirrorPlane} (offset {request.PlaneOffsetMm:F2} mm) as '{featName}' (Δvol={volDelta:F2} mm³).",
                    featName,
                    new
                    {
                        Name = featName,
                        SourceFeatures = request.FeatureNames,
                        MirrorPlane = request.MirrorPlane.ToString(),
                        VolumeBeforeMm3 = Math.Round(volBefore, 4),
                        VolumeAfterMm3 = Math.Round(volAfter, 4),
                        VolumeDeltaMm3 = Math.Round(volDelta, 4),
                        AssemblyBodyCount = bodiesAfter
                    });
            }
            catch
            {
                TryCleanupAssemblyFeature(created, null, null, createdOffsetPlane);
                throw;
            }
        }, ct);
    }

    public Task<IReadOnlyList<AssemblyFeatureInfo>> ListAssemblyFeaturesAsync(CancellationToken ct = default) =>
        _session.RunOnStaAsync<IReadOnlyList<AssemblyFeatureInfo>>(() =>
        {
            dynamic assy = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(assy, "ListAssemblyFeatures", AssemblyOnlyDocTypes);
            return EnumerateAllAssemblyFeatures((object)assy);
        }, ct);

    public Task<OperationResult> ManageAssemblyFeatureAsync(ManageAssemblyFeatureRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!Enum.IsDefined(request.Action))
            throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported AssemblyFeatureAction '{request.Action}'.");
        if (request.Action != AssemblyFeatureAction.Recompute && string.IsNullOrWhiteSpace(request.FeatureName))
            throw new ArgumentException($"FeatureName is required when Action is {request.Action}.", nameof(request));

        return _session.RunOnStaAsync(() =>
        {
            dynamic assy = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(assy, "ManageAssemblyFeature", AssemblyOnlyDocTypes);

            if (request.Action == AssemblyFeatureAction.Recompute)
            {
                assy.AssemblyFeatures.Recompute(0);
                var all = EnumerateAllAssemblyFeatures((object)assy);
                int failed = all.Count(f => f.IsFailed);
                int unknown = all.Count(f => string.Equals(f.Status, "Unknown", StringComparison.Ordinal));
                bool ok = failed == 0 && unknown == 0;
                return new OperationResult(
                    ok,
                    $"Recomputed assembly features ({all.Count} total, {failed} failed, {unknown} unknown status).",
                    null,
                    new { TotalCount = all.Count, FailedCount = failed, UnknownStatusCount = unknown });
            }

            var (featObj, collObj, collName, isDriven) = FindAssemblyFeatureByName((object)assy, request.FeatureName!.Trim());
            if (isDriven)
                throw new NotSupportedException($"Assembly feature '{request.FeatureName!.Trim()}' belongs to read-only collection '{collName}' and cannot be modified via ManageAssemblyFeature.");
            dynamic feat = featObj;
            string featName = ComInterop.TryGetName(feat, request.FeatureName.Trim());

            switch (request.Action)
            {
                case AssemblyFeatureAction.Suppress:
                case AssemblyFeatureAction.Unsuppress:
                {
                    bool desired = request.Action == AssemblyFeatureAction.Suppress;
                    feat.Suppress = desired;
                    bool actual = Convert.ToBoolean(feat.Suppress);
                    if (actual != desired)
                        throw new InvalidOperationException($"Assembly feature '{featName}' Suppress readback was {actual} (expected {desired}).");
                    return new OperationResult(true, $"{(desired ? "Suppressed" : "Unsuppressed")} assembly feature '{featName}' ({collName}).", featName);
                }

                case AssemblyFeatureAction.Delete:
                {
                    dynamic coll = collObj;
                    int before = (int)coll.Count;
                    feat.Delete();
                    int after = (int)coll.Count;
                    if (after >= before)
                        throw new InvalidOperationException($"Deleting assembly feature '{featName}' did not decrement {collName}.Count (remained {after}).");
                    return new OperationResult(true, $"Deleted assembly feature '{featName}' from {collName} ({after} remaining).", featName, new { Collection = collName, RemainingCount = after });
                }

                default:
                    throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported AssemblyFeatureAction '{request.Action}'.");
            }
        }, ct);
    }

    public Task<AssemblyBodyResult> ManageAssemblyBodyAsync(ManageAssemblyBodyRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!Enum.IsDefined(request.Action))
            throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported AssemblyBodyAction '{request.Action}'.");
        if (request.Action != AssemblyBodyAction.List && string.IsNullOrWhiteSpace(request.NameOrIndex))
            throw new ArgumentException($"NameOrIndex is required when Action is {request.Action}.", nameof(request));
        if (request.Action == AssemblyBodyAction.SetVisible && !request.Visible.HasValue)
            throw new ArgumentException("Visible is required when Action is SetVisible.", nameof(request));
        if (request.Action == AssemblyBodyAction.Mirror)
        {
            if (!request.MirrorPlane.HasValue || !Enum.IsDefined(request.MirrorPlane.Value))
                throw new ArgumentException("A valid MirrorPlane is required when Action is Mirror.", nameof(request));
            if (!double.IsFinite(request.MirrorPlaneOffsetMm))
                throw new ArgumentOutOfRangeException(nameof(request), "MirrorPlaneOffsetMm must be finite.");
        }

        return _session.RunOnStaAsync(() =>
        {
            dynamic assy = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(assy, "ManageAssemblyBody", AssemblyOnlyDocTypes);
            dynamic bodies = assy.AssemblyBodies;

            switch (request.Action)
            {
                case AssemblyBodyAction.List:
                {
                    var list = ListAssemblyBodyInfos((object)assy);
                    return new AssemblyBodyResult(list.Count, list, $"Found {list.Count} assembly body(ies).");
                }

                case AssemblyBodyAction.SetVisible:
                {
                    dynamic target = ResolveCollectionItemByNameOrIndex(bodies, request.NameOrIndex!, "AssemblyBody");
                    string name = ComInterop.TryGetName(target, request.NameOrIndex!.Trim());
                    bool vis = request.Visible!.Value;
                    target.Visible = vis;
                    bool readVis = Convert.ToBoolean(target.Visible);
                    if (readVis != vis)
                        throw new InvalidOperationException($"AssemblyBody '{name}' Visible readback was {readVis} (expected {vis}).");
                    var list = ListAssemblyBodyInfos((object)assy);
                    return new AssemblyBodyResult(list.Count, list, $"Set visibility of assembly body '{name}' to {readVis}.");
                }

                case AssemblyBodyAction.Mirror:
                {
                    dynamic target = ResolveCollectionItemByNameOrIndex(bodies, request.NameOrIndex!, "AssemblyBody");
                    string name = ComInterop.TryGetName(target, request.NameOrIndex!.Trim());
                    var (minBefore, maxBefore) = TryGetAssemblyBodyRange((object)target);
                    int countBefore = (int)bodies.Count;

                    var (mirrorPlane, createdOffsetPlane) = ResolveAssemblyFeaturePlane((object)assy, request.MirrorPlane!.Value, request.MirrorPlaneOffsetMm);
                    int countAfter;
                    try
                    {
                        target.Mirror(mirrorPlane);
                        countAfter = (int)bodies.Count;
                        var (minAfter, maxAfter) = TryGetAssemblyBodyRange((object)target);
                        bool changed = countAfter > countBefore || HasRangeChanged(minBefore, maxBefore, minAfter, maxAfter);
                        if (!changed)
                            throw new InvalidOperationException($"AssemblyBody.Mirror on '{name}' did not modify body count or bounding box.");
                    }
                    catch
                    {
                        TryDeleteFeatureBestEffort(createdOffsetPlane, "AsmRefPlane");
                        throw;
                    }

                    var list = ListAssemblyBodyInfos((object)assy);
                    return new AssemblyBodyResult(
                        list.Count,
                        list,
                        $"Mirrored assembly body '{name}' across {request.MirrorPlane.Value} (offset {request.MirrorPlaneOffsetMm:F2} mm; bodies {countBefore} -> {countAfter}).");
                }

                default:
                    throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported AssemblyBodyAction '{request.Action}'.");
            }
        }, ct);
    }

    // === Tier 8 (#7) Helpers ===

    private static void ValidateProfileShapeInputs(
        AssemblyProfileShape shape,
        double cx,
        double cy,
        double? diameterMm,
        double? widthMm,
        double? heightMm,
        IReadOnlyList<Point2D>? polygonPointsMm)
    {
        if (!double.IsFinite(cx) || !double.IsFinite(cy))
            throw new ArgumentOutOfRangeException(nameof(cx), "CenterXMm and CenterYMm must be finite.");

        switch (shape)
        {
            case AssemblyProfileShape.Circle:
                if (diameterMm is null || !double.IsFinite(diameterMm.Value) || diameterMm.Value <= 0)
                    throw new ArgumentException("DiameterMm must be finite and positive when Shape is Circle.");
                break;
            case AssemblyProfileShape.Rectangle:
                if (widthMm is null || !double.IsFinite(widthMm.Value) || widthMm.Value <= 0)
                    throw new ArgumentException("WidthMm must be finite and positive when Shape is Rectangle.");
                if (heightMm is null || !double.IsFinite(heightMm.Value) || heightMm.Value <= 0)
                    throw new ArgumentException("HeightMm must be finite and positive when Shape is Rectangle.");
                break;
            case AssemblyProfileShape.Polygon:
                if (polygonPointsMm is null || polygonPointsMm.Count < 3)
                    throw new ArgumentException("PolygonPointsMm must contain at least 3 vertices when Shape is Polygon.");
                foreach (var pt in polygonPointsMm)
                {
                    if (pt is null)
                        throw new ArgumentException("PolygonPointsMm cannot contain null vertices.", nameof(polygonPointsMm));
                    if (!double.IsFinite(pt.X) || !double.IsFinite(pt.Y))
                        throw new ArgumentOutOfRangeException(nameof(polygonPointsMm), "All polygon vertex coordinates must be finite.");
                }
                break;
        }
    }

    private static void ValidateRevolvedInputs(
        IReadOnlyList<Point2D> polygonPointsMm,
        Point2D axisStartMm,
        Point2D axisEndMm,
        StandardPlane plane,
        double planeOffsetMm,
        double angleDeg,
        ExtrudeDirection direction)
    {
        if (polygonPointsMm is null || polygonPointsMm.Count < 3)
            throw new ArgumentException("PolygonPointsMm must contain at least 3 vertices.", nameof(polygonPointsMm));
        foreach (var pt in polygonPointsMm)
        {
            if (pt is null)
                throw new ArgumentException("PolygonPointsMm cannot contain null vertices.", nameof(polygonPointsMm));
            if (!double.IsFinite(pt.X) || !double.IsFinite(pt.Y))
                throw new ArgumentOutOfRangeException(nameof(polygonPointsMm), "All polygon vertex coordinates must be finite.");
        }
        if (axisStartMm is null || axisEndMm is null)
            throw new ArgumentException("AxisStartMm and AxisEndMm are required.", nameof(axisStartMm));
        if (!double.IsFinite(axisStartMm.X) || !double.IsFinite(axisStartMm.Y) ||
            !double.IsFinite(axisEndMm.X) || !double.IsFinite(axisEndMm.Y))
            throw new ArgumentOutOfRangeException(nameof(axisStartMm), "Axis endpoints must be finite.");
        double dx = axisEndMm.X - axisStartMm.X;
        double dy = axisEndMm.Y - axisStartMm.Y;
        double axisLen = Math.Sqrt(dx * dx + dy * dy);
        if (axisLen < 1e-6)
            throw new ArgumentException("AxisStartMm and AxisEndMm must define a non-zero revolution axis.", nameof(axisEndMm));
        if (!Enum.IsDefined(plane))
            throw new ArgumentOutOfRangeException(nameof(plane), $"Unsupported StandardPlane '{plane}'.");
        if (!double.IsFinite(planeOffsetMm))
            throw new ArgumentOutOfRangeException(nameof(planeOffsetMm), "PlaneOffsetMm must be finite.");
        if (!double.IsFinite(angleDeg) || angleDeg <= 0 || angleDeg > 360.0)
            throw new ArgumentOutOfRangeException(nameof(angleDeg), "AngleDeg must be in (0, 360] degrees.");
        if (!Enum.IsDefined(direction))
            throw new ArgumentOutOfRangeException(nameof(direction), $"Unsupported ExtrudeDirection '{direction}'.");
    }

    private static void ValidateScopeOccurrenceNames(IReadOnlyList<string>? names)
    {
        if (names is null)
            return;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var n in names)
        {
            if (string.IsNullOrWhiteSpace(n))
                throw new ArgumentException("ScopeOccurrences cannot contain blank occurrence names.", nameof(names));
            if (!seen.Add(n.Trim()))
                throw new ArgumentException($"Duplicate occurrence name '{n}' in ScopeOccurrences.", nameof(names));
        }
    }

    private static void ValidateFeatureNames(IReadOnlyList<string>? names, string paramName)
    {
        if (names is null || names.Count == 0)
            throw new ArgumentException("FeatureNames must contain at least one non-empty assembly feature name.", paramName);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var n in names)
        {
            if (string.IsNullOrWhiteSpace(n))
                throw new ArgumentException("FeatureNames cannot contain blank assembly feature names.", paramName);
            if (!seen.Add(n.Trim()))
                throw new ArgumentException($"Duplicate assembly feature name '{n}' in FeatureNames.", paramName);
        }
    }

    private object[] ResolveMutableAssemblyFeatures(object assyObj, IReadOnlyList<string> featureNames, string operation)
    {
        var objs = new object[featureNames.Count];
        for (int i = 0; i < featureNames.Count; i++)
        {
            var (feat, _, collName, isDriven) = FindAssemblyFeatureByName(assyObj, featureNames[i]);
            if (isDriven)
                throw new NotSupportedException($"Cannot {operation} read-only driven assembly feature '{featureNames[i]}' ({collName}).");
            objs[i] = feat;
        }
        return objs;
    }

    private static int MapExtrudeDirection(ExtrudeDirection direction) => direction switch
    {
        ExtrudeDirection.Positive => SeConstants.IgRight,
        ExtrudeDirection.Negative => SeConstants.IgLeft,
        ExtrudeDirection.Symmetric => SeConstants.IgSymmetric,
        _ => throw new ArgumentOutOfRangeException(nameof(direction), $"Unsupported ExtrudeDirection '{direction}'.")
    };

    private static (object TargetPlane, object? CreatedOffsetPlane) ResolveAssemblyFeaturePlane(
        object assyObj,
        StandardPlane plane,
        double offsetMm)
    {
        dynamic assy = assyObj;
        dynamic basePlane = assy.AsmRefPlanes.Item((int)plane);
        if (Math.Abs(offsetMm) < 1e-6)
            return ((object)basePlane, null);

        int side = offsetMm >= 0 ? SeConstants.IgNormalSide : SeConstants.IgReverseNormalSide;
        dynamic offsetPlane = assy.AsmRefPlanes.AddParallelByDistance(basePlane, SeConstants.MmToM(Math.Abs(offsetMm)), side);
        return ((object)offsetPlane, (object)offsetPlane);
    }

    private (object[] Occs, string[] Names) ResolveScopeOccurrences(object assyObj, IReadOnlyList<string>? requestedNames)
    {
        dynamic assy = assyObj;
        var occs = new List<object>();
        var names = new List<string>();

        if (requestedNames is { Count: > 0 })
        {
            foreach (var reqName in requestedNames)
            {
                dynamic occ = ReferenceResolver.FindOccurrence(assy, reqName.Trim());
                occs.Add((object)occ);
                names.Add(ComInterop.TryGetName(occ, reqName.Trim()));
            }
            return (occs.ToArray(), names.ToArray());
        }

        int total = (int)assy.Occurrences.Count;
        for (int i = 1; i <= total; i++)
        {
            dynamic occ = assy.Occurrences.Item(i);
            bool suppressed = false;
            try { suppressed = Convert.ToBoolean(occ.Suppressed); }
            catch (Exception ex) { _logger.LogDebug(ex, "Could not read Suppressed on Occurrence[{Index}].", i); }
            if (suppressed) continue;

            occs.Add((object)occ);
            names.Add(ComInterop.TryGetName(occ, $"Occurrence_{i}"));
        }

        if (occs.Count == 0)
            throw new InvalidOperationException("Assembly contains no active (unsuppressed) occurrences to scope the assembly feature.");

        return (occs.ToArray(), names.ToArray());
    }

    private (SketchProfileBuilder Builder, BuiltProfile Built) BuildClosedAssemblyProfile(
        object assyObj,
        object refPlaneObj,
        AssemblyProfileShape shape,
        double cxMm,
        double cyMm,
        double? diameterMm,
        double? widthMm,
        double? heightMm,
        IReadOnlyList<Point2D>? polygonPointsMm,
        string label)
    {
        var builder = SketchProfileBuilder.Begin(assyObj, refPlaneObj, _logger);
        try
        {
            switch (shape)
            {
                case AssemblyProfileShape.Circle:
                    builder.AddCircle(cxMm, cyMm, diameterMm!.Value);
                    break;
                case AssemblyProfileShape.Rectangle:
                    builder.AddRectangle(cxMm, cyMm, widthMm!.Value, heightMm!.Value);
                    break;
                case AssemblyProfileShape.Polygon:
                    builder.AddClosedPolygon(SketchProfileBuilder.PrepareClosedPolygonMm(polygonPointsMm!));
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(shape), $"Unsupported AssemblyProfileShape '{shape}'.");
            }
            return (builder, builder.CompleteClosed(label));
        }
        catch
        {
            builder.DeleteProfileSet();
            throw;
        }
    }

    private double GetAssemblyVolumeMm3Internal(object assyObj)
    {
        dynamic assy = assyObj;
        dynamic pp = assy.PhysicalProperties;
        pp.Update();
        double[] d0 = [];
        object?[] args = [0.0, 0.0, 0.0, d0, d0, d0, d0, d0, d0, d0, d0, false, false];
        ComInterop.InvokeByRef((object)pp, "GetAssemblyPhysicalProperties", [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12], _logger, args);

        bool isSick = args[11] is true;
        bool updateStatus = args[12] is true;
        if (isSick)
            throw new InvalidOperationException("Solid Edge reported IsSick=true while computing assembly volume.");
        if (!updateStatus)
            throw new InvalidOperationException("Solid Edge reported UpdateStatus=false while computing assembly volume.");

        double volMm3 = Convert.ToDouble(args[1]) * 1e9;
        if (!double.IsFinite(volMm3) || volMm3 < 0)
            throw new InvalidOperationException($"Solid Edge returned invalid assembly volume ({volMm3} mm³).");
        return volMm3;
    }

    private (object HoleData, double EffectiveDiameterMm, bool ThreadTableMatched) BuildAssemblyHoleData(object assyObj, AssemblyHoleRequest request)
    {
        dynamic assy = assyObj;
        int holeType = SeConstants.IgRegularHole;
        double diaMm = request.DiameterMm;
        object cbDia = Type.Missing, cbDepth = Type.Missing;
        object csDia = Type.Missing, csAngle = Type.Missing;
        object threadDesc = Type.Missing, threadMinor = Type.Missing;
        object threadDepth = Type.Missing;
        string? seThreadKey = null;

        switch (request.HoleType)
        {
            case AssemblyHoleType.Counterbore:
                holeType = SeConstants.IgCounterboreHole;
                cbDia = SeConstants.MmToM(request.CounterboreDiameterMm!.Value);
                cbDepth = SeConstants.MmToM(request.CounterboreDepthMm!.Value);
                break;
            case AssemblyHoleType.Tapped:
                var spec = ThreadCatalog.Resolve(request.ThreadDesignation!);
                holeType = SeConstants.IgTappedHole;
                diaMm = spec.MajorDiameterMm;
                threadMinor = SeConstants.MmToM(spec.RecommendedTapDrillMm);
                seThreadKey = spec.SolidEdgeThreadSize;
                threadDesc = seThreadKey;
                threadDepth = request.ThroughAll ? Type.Missing : SeConstants.MmToM(request.DepthMm);
                break;
        }

        dynamic holeData = ComInterop.Invoke((object)assy.HoleDataCollection, "Add", _logger,
            holeType, SeConstants.MmToM(diaMm), cbDia, cbDepth, csDia, csAngle,
            Type.Missing, Type.Missing, Type.Missing, Type.Missing,
            threadMinor, Type.Missing, threadDepth,
            Type.Missing, Type.Missing, Type.Missing, Type.Missing, Type.Missing, Type.Missing,
            threadDesc, true)!;

        bool threadMatched = true;
        if (holeType == SeConstants.IgTappedHole && !string.IsNullOrWhiteSpace(seThreadKey))
        {
            bool setOk = ComInterop.TrySetProperty((object)holeData, "ThreadDataByDescription", seThreadKey);
            bool matched = setOk && IsHoleDataThreadMatched((object)holeData);

            if (!matched && !string.Equals(seThreadKey, request.ThreadDesignation!.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                setOk = ComInterop.TrySetProperty((object)holeData, "ThreadDataByDescription", request.ThreadDesignation.Trim());
                matched = setOk && IsHoleDataThreadMatched((object)holeData);
            }

            if (!matched)
            {
                threadMatched = false;
                _logger.LogWarning("Thread '{Thread}' not found in Solid Edge assembly hole table; recreating HoleData without ThreadDataByDescription.", request.ThreadDesignation);
                try { holeData.Delete(); }
                catch (Exception delEx) { _logger.LogDebug(delEx, "Could not delete unmatched assembly HoleData."); }
                holeData = ComInterop.Invoke((object)assy.HoleDataCollection, "Add", _logger,
                    holeType, SeConstants.MmToM(diaMm), cbDia, cbDepth, csDia, csAngle,
                    Type.Missing, Type.Missing, Type.Missing, Type.Missing,
                    threadMinor, Type.Missing, threadDepth,
                    Type.Missing, Type.Missing, Type.Missing, Type.Missing, Type.Missing, Type.Missing,
                    threadDesc, true)!;
            }
        }

        return ((object)holeData, diaMm, threadMatched);
    }

    private bool IsHoleDataThreadMatched(object holeDataObj)
    {
        try
        {
            dynamic hd = holeDataObj;
            double holeDia = Convert.ToDouble(hd.HoleDiameter);
            double tapDrill = Convert.ToDouble(hd.ThreadTapDrillDiameter);
            return holeDia > 0 && tapDrill > 0;
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Could not verify Assembly HoleData thread table match.");
            return false;
        }
    }

    private (string BodyName, string BodyType, double VolumeMm3) ValidateAssemblyFeatureBody(object featObj, string label)
    {
        dynamic feat = featObj;
        dynamic? ab = feat.AssemblyBody;
        if (ab is null)
            throw new InvalidOperationException($"{label} returned a null AssemblyBody.");
        dynamic? body = ab.Body;
        if (body is null)
            throw new InvalidOperationException($"{label} created an AssemblyBody with a null Parasolid Body.");
        double volMm3 = Convert.ToDouble(body.Volume) * 1e9;
        if (!double.IsFinite(volMm3) || volMm3 <= 0)
            throw new InvalidOperationException($"{label} created an AssemblyBody with non-positive volume ({volMm3:F4} mm³).");
        string name = ComInterop.TryGetName(ab, "AssemblyBody");
        int typeCode = 0;
        try { typeCode = Convert.ToInt32(ab.AssemblyBodyType); }
        catch (Exception ex) { _logger.LogDebug(ex, "Could not read AssemblyBodyType for '{Name}'.", name); }
        return (name, FormatAssemblyBodyType(typeCode), volMm3);
    }

    private static string FormatAssemblyBodyType(int typeCode) => typeCode switch
    {
        SeConstants.SeAssemblyBodyTypeWeldBead => "WeldBeadBody",
        SeConstants.SeAssemblyBodyTypeHarness => "HarnessBody",
        SeConstants.SeAssemblyBodyTypeGeneric => "GenericAssemblyBody",
        _ => $"Unknown({typeCode})"
    };

    private IReadOnlyList<(string Name, object Collection, bool IsDriven)> GetAssemblyFeatureCollections(object assyObj)
    {
        dynamic assy = assyObj;
        var af = assy.AssemblyFeatures;
        var result = new List<(string, object, bool)>
        {
            ("AssemblyFeaturesExtrudedCutouts", (object)af.AssemblyFeaturesExtrudedCutouts, false),
            ("AssemblyFeaturesHoles", (object)af.AssemblyFeaturesHoles, false),
            ("AssemblyFeaturesRevolvedCutouts", (object)af.AssemblyFeaturesRevolvedCutouts, false),
            ("ExtrudedProtrusions", (object)af.ExtrudedProtrusions, false),
            ("RevolvedProtrusions", (object)af.RevolvedProtrusions, false),
            ("AssemblyFeaturesPatterns", (object)af.AssemblyFeaturesPatterns, false),
            ("AssemblyFeaturesMirrors", (object)af.AssemblyFeaturesMirrors, false),
            ("AssemblyFeaturesSweptProtrusions", (object)af.AssemblyFeaturesSweptProtrusions, false),
            ("Threads", (object)af.Threads, false)
        };

        try
        {
            dynamic adpf = assy.AssemblyDrivenPartFeatures;
            result.Add(("AssemblyDrivenPartFeaturesExtrudedCutouts", (object)adpf.AssemblyDrivenPartFeaturesExtrudedCutouts, true));
            result.Add(("AssemblyDrivenPartFeaturesHoles", (object)adpf.AssemblyDrivenPartFeaturesHoles, true));
            result.Add(("AssemblyDrivenPartFeaturesRevolvedCutouts", (object)adpf.AssemblyDrivenPartFeaturesRevolvedCutouts, true));
            result.Add(("AssemblyDrivenPartFeaturesTabAndSlots", (object)adpf.AssemblyDrivenPartFeaturesTabAndSlots, true));
            result.Add(("AssemblyDrivenPartFeaturesTrimTubes", (object)adpf.AssemblyDrivenPartFeaturesTrimTubes, true));
        }
        catch (Exception ex)
        {
            _logger?.LogDebug(ex, "AssemblyDrivenPartFeatures collections are unavailable on this assembly.");
        }

        return result;
    }

    private IReadOnlyList<AssemblyFeatureInfo> EnumerateAllAssemblyFeatures(object assyObj)
    {
        var items = new List<AssemblyFeatureInfo>();
        int globalIdx = 0;

        foreach (var (collName, collObj, isDriven) in GetAssemblyFeatureCollections(assyObj))
        {
            dynamic coll = collObj;
            int count;
            try { count = (int)coll.Count; }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Could not read Count on {Collection}.", collName);
                continue;
            }

            for (int i = 1; i <= count; i++)
            {
                dynamic feat;
                try
                {
                    feat = coll.Item(i);
                }
                catch (Exception ex) when (isDriven)
                {
                    // Verified Solid Edge 2026 COM invariant: ADPF collections mirror AF.Holes.Count
                    // while Item(i) throws E_FAIL (0x80004005) for non-driven assembly features.
                    _logger.LogDebug(ex, "Skipping inaccessible driven entry {Collection}.Item({Index}).", collName, i);
                    continue;
                }
                globalIdx++;
                string name = ComInterop.TryGetName(feat, $"{collName}_{i}");

                string featType = collName;
                try { featType = SeConstants.FormatFeatureType(Convert.ToInt32(feat.FeatureType)); }
                catch (Exception ex) { _logger.LogDebug(ex, "Could not read FeatureType on '{Name}'.", name); }

                int statusCode = SeConstants.IgFeatureOK;
                string statusText = "Unknown";
                bool isFailed = false;
                try
                {
                    statusCode = Convert.ToInt32(feat.Status);
                    statusText = SeConstants.FormatFeatureStatus(statusCode);
                    isFailed = statusCode == SeConstants.IgFeatureFailed;
                }
                catch (Exception ex) { _logger.LogDebug(ex, "Could not read Status on '{Name}'.", name); }

                bool suppressed = false;
                try { suppressed = Convert.ToBoolean(feat.Suppress); }
                catch (Exception ex) { _logger.LogDebug(ex, "Could not read Suppress on '{Name}'.", name); }

                int? scopeCount = null;
                try
                {
                    object?[] sArgs = [0, ComInterop.EmptyUnknownArray];
                    ComInterop.InvokeByRef((object)feat, "GetScopeParts", [0, 1], _logger, sArgs);
                    scopeCount = Convert.ToInt32(sArgs[0]);
                }
                catch (Exception ex)
                {
                    _logger.LogDebug(ex, "Could not read GetScopeParts on assembly feature '{Name}'.", name);
                }

                string? bodyName = null;
                try
                {
                    dynamic? ab = feat.AssemblyBody;
                    if (ab is not null)
                        bodyName = ComInterop.TryGetName(ab, "");
                }
                catch (Exception ex)
                {
                    _logger.LogDebug(ex, "Could not read AssemblyBody on assembly feature '{Name}'.", name);
                }

                items.Add(new AssemblyFeatureInfo(
                    globalIdx, name, collName, featType, statusText, isFailed, suppressed,
                    scopeCount, string.IsNullOrEmpty(bodyName) ? null : bodyName));
            }
        }

        return items;
    }

    private (object Feature, object Collection, string CollectionName, bool IsDriven) FindAssemblyFeatureByName(object assyObj, string featureName)
    {
        string target = featureName.Trim();
        var matches = new List<(object Feature, object Collection, string CollectionName, bool IsDriven)>();
        var available = new List<string>();

        foreach (var (collName, collObj, isDriven) in GetAssemblyFeatureCollections(assyObj))
        {
            dynamic coll = collObj;
            int count;
            try { count = (int)coll.Count; }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Could not read Count on {Collection}.", collName);
                continue;
            }

            for (int i = 1; i <= count; i++)
            {
                dynamic feat;
                try
                {
                    feat = coll.Item(i);
                }
                catch (Exception ex) when (isDriven)
                {
                    _logger.LogDebug(ex, "Skipping inaccessible driven entry {Collection}.Item({Index}).", collName, i);
                    continue;
                }
                string name = ComInterop.TryGetName(feat, "");
                if (!string.IsNullOrEmpty(name))
                    available.Add(name);
                if (string.Equals(name, target, StringComparison.OrdinalIgnoreCase))
                    matches.Add(((object)feat, collObj, collName, isDriven));
            }
        }

        if (matches.Count > 1)
            throw new InvalidOperationException($"Assembly feature name '{target}' is ambiguous across collections: [{string.Join(", ", matches.Select(m => m.CollectionName))}].");
        if (matches.Count == 1)
            return matches[0];

        throw new KeyNotFoundException($"Assembly feature '{target}' not found. Available features: [{string.Join(", ", available)}].");
    }

    private List<AssemblyBodyInfo> ListAssemblyBodyInfos(object assyObj)
    {
        dynamic assy = assyObj;
        dynamic bodies = assy.AssemblyBodies;
        int count = (int)bodies.Count;
        var list = new List<AssemblyBodyInfo>(count);

        for (int i = 1; i <= count; i++)
        {
            dynamic ab = bodies.Item(i);
            string name = ComInterop.TryGetName(ab, $"AssemblyBody_{i}");

            int typeCode = 0;
            try { typeCode = Convert.ToInt32(ab.AssemblyBodyType); }
            catch (Exception ex) { _logger.LogDebug(ex, "Could not read AssemblyBodyType on '{Name}'.", name); }

            bool visible = true;
            try { visible = Convert.ToBoolean(ab.Visible); }
            catch (Exception ex) { _logger.LogDebug(ex, "Could not read Visible on AssemblyBody '{Name}'.", name); }

            string style = "";
            try { style = ComInterop.SanitizeBstr((object?)ab.Style); }
            catch (Exception ex) { _logger.LogDebug(ex, "Could not read Style on AssemblyBody '{Name}'.", name); }

            double volMm3 = 0;
            int faceCount = 0, edgeCount = 0;
            try
            {
                dynamic? body = ab.Body;
                if (body is not null)
                {
                    volMm3 = Math.Round(Convert.ToDouble(body.Volume) * 1e9, 4);
                    faceCount = (int)body.Faces(SeConstants.IgQueryAll).Count;
                    edgeCount = (int)body.Edges(SeConstants.IgQueryAll).Count;
                }
            }
            catch (Exception ex) { _logger.LogDebug(ex, "Could not read B-rep metrics on AssemblyBody '{Name}'.", name); }

            var (minMm, maxMm) = TryGetAssemblyBodyRange((object)ab);
            list.Add(new AssemblyBodyInfo(i, name, FormatAssemblyBodyType(typeCode), visible, style, volMm3, faceCount, edgeCount, minMm, maxMm));
        }

        return list;
    }

    private (Point3D? MinMm, Point3D? MaxMm) TryGetAssemblyBodyRange(object abObj)
    {
        try
        {
            dynamic ab = abObj;
            dynamic? body = ab.Body;
            if (body is null)
                return (null, null);
            Array minArr = Array.CreateInstance(typeof(double), 3);
            Array maxArr = Array.CreateInstance(typeof(double), 3);
            body.GetExactRange(ref minArr, ref maxArr);
            return (TopologyQueryService.ToPoint3DMm(minArr), TopologyQueryService.ToPoint3DMm(maxArr));
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Could not read AssemblyBody.Body.GetExactRange.");
            return (null, null);
        }
    }

    private static bool HasRangeChanged(Point3D? minA, Point3D? maxA, Point3D? minB, Point3D? maxB)
    {
        if (minA is null || maxA is null || minB is null || maxB is null)
            return false;
        const double tol = 1e-3;
        return Math.Abs(minA.X - minB.X) > tol || Math.Abs(minA.Y - minB.Y) > tol || Math.Abs(minA.Z - minB.Z) > tol ||
               Math.Abs(maxA.X - maxB.X) > tol || Math.Abs(maxA.Y - maxB.Y) > tol || Math.Abs(maxA.Z - maxB.Z) > tol;
    }

    private void TryCleanupAssemblyFeature(object? featObj, BuiltProfile? built, SketchProfileBuilder? builder, object? createdOffsetPlane)
    {
        TryDeleteFeatureBestEffort(featObj, "AssemblyFeature");
        if (built is not null)
        {
            try { built.Profile.Parent.Delete(); }
            catch (Exception ex) { _logger.LogDebug(ex, "Could not delete assembly profile set during rollback."); }
        }
        else if (builder is not null)
        {
            builder.DeleteProfileSet();
        }
        TryDeleteFeatureBestEffort(createdOffsetPlane, "AsmRefPlane");
    }

    private object[] GetAllProfilesInSet(object profileObj)
    {
        try
        {
            dynamic prof = profileObj;
            dynamic? profiles = prof.Parent?.Profiles;
            if (profiles is null)
                return [profileObj];
            int count = (int)profiles.Count;
            if (count <= 1)
                return [profileObj];
            var result = new object[count];
            for (int i = 1; i <= count; i++)
                result[i - 1] = (object)profiles.Item(i);
            return result;
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Could not enumerate ProfileSet.Profiles; falling back to single profile.");
            return [profileObj];
        }
    }
}
