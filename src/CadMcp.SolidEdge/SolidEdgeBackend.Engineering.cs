using CadMcp.Core.Engineering;
using CadMcp.Core.Models;
using CadMcp.SolidEdge.Interop;
using CadMcp.SolidEdge.Resolution;
using CadMcp.SolidEdge.Sketching;

namespace CadMcp.SolidEdge;

public sealed partial class SolidEdgeBackend
{
    /// <summary>
    /// Creates an ISO 68-1 / ISO 261 or ANSI/ASME B1.1 thread feature in Solid Edge 2026.
    /// Supports true physical 3D helical threads as well as cosmetic/engineering thread metadata.
    /// </summary>
    public Task<OperationResult> CreateThreadFeatureAsync(ThreadFeatureRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (!request.Physical3DThread)
            {
                throw new NotSupportedException(
                    "Cosmetic-only thread features (Physical3DThread=false) are not yet implemented. Set Physical3DThread=true for true 3D helical threads, or use cad_create_hole with threadDesignation for tapped holes.");
            }
            if (request.AxisPlane == StandardPlane.RightYZ)
                throw new NotSupportedException("Physical 3D helical threads currently support TopXY (Z-axis) and FrontXZ (Y-axis) planes; RightYZ is not yet supported.");

            var spec = ThreadCatalog.Resolve(request.Designation);
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "CreateThreadFeature", SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument, SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            ReferenceResolver.EnsureOrderedMode(doc);

            if ((int)doc.Models.Count == 0 || IsPendingNewBody(doc))
            {
                if (!request.CreateBaseCylinderIfEmpty)
                    throw new InvalidOperationException("No solid body exists (or a new body is pending its base feature). Create a blank cylinder or set CreateBaseCylinderIfEmpty=true.");

                dynamic blankPlane = ReferenceResolver.ResolveRefPlane(doc, request.AxisPlane, request.StartOffsetMm);
                if (!request.IsInternal)
                {
                    var p = SketchProfileBuilder.Begin(doc, blankPlane, _logger)
                        .AddCircle(request.CenterXMm, request.CenterYMm, spec.MajorDiameterMm)
                        .CompleteClosed("ThreadBlank");
                    ExtrudeProfileInternal(doc, p.Profile, request.LengthMm, ExtrudeDirection.Positive, isCutout: false);
                    p.Hide();
                }
                else
                {
                    var pOuter = SketchProfileBuilder.Begin(doc, blankPlane, _logger)
                        .AddCircle(request.CenterXMm, request.CenterYMm, spec.MajorDiameterMm * 1.8)
                        .CompleteClosed("NutBlank");
                    ExtrudeProfileInternal(doc, pOuter.Profile, request.LengthMm, ExtrudeDirection.Positive, isCutout: false);
                    pOuter.Hide();

                    var pBore = SketchProfileBuilder.Begin(doc, blankPlane, _logger)
                        .AddCircle(request.CenterXMm, request.CenterYMm, spec.InternalMinorDiameterMm)
                        .CompleteClosed("NutTapBore");
                    ExtrudeProfileInternal(doc, pBore.Profile, request.LengthMm, ExtrudeDirection.Positive, isCutout: true);
                    pBore.Hide();
                }
            }

            dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);
            StandardPlane cutPlane = request.AxisPlane == StandardPlane.TopXY ? StandardPlane.FrontXZ : StandardPlane.TopXY;
            dynamic refPlane = ReferenceResolver.ResolveRefPlane(doc, cutPlane, request.CenterYMm);

            var shiftedPts = ThreadCatalog.GenerateHelicalCutProfileMm(spec, request.IsInternal, request.StartOffsetMm)
                .Select(pt => new Point2D(request.CenterXMm + pt.X, pt.Y))
                .ToList();

            var cutter = SketchProfileBuilder.Begin((object)doc, (object)refPlane, _logger)
                .AddClosedPolygon(shiftedPts)
                .AddAxisOfRevolution(new(request.CenterXMm, request.StartOffsetMm), new(request.CenterXMm, request.StartOffsetMm + request.LengthMm))
                .CompleteClosed("HelicalThreadCutter");

            double pitchM = SeConstants.MmToM(spec.PitchMm);
            double heightM = SeConstants.MmToM(request.LengthMm);
            double turns = request.LengthMm / spec.PitchMm;
            int helixDir = request.LeftHand ? SeConstants.IgLeft : SeConstants.IgRight;

            var sections = ComInterop.ToDispatchArray((object)cutter.Profile);
            dynamic helixCut = ComInterop.InvokeByRef((object)model.HelixCutouts, "AddFinite", [3], _logger,
                (object)cutter.RefAxis!, SeConstants.IgStart, 1, sections, SeConstants.IgRight,
                heightM, pitchM, turns, helixDir)!;

            ReferenceResolver.ValidateFeatureStatus(helixCut, "HelixCutout");
            cutter.Hide();
            ReferenceResolver.FitActiveView(doc);

            return new OperationResult(
                true,
                $"Created physical 3D {(request.IsInternal ? "internal" : "external")} {spec.Designation} thread ({request.LengthMm:F2} mm, pitch {spec.PitchMm:F4} mm, {turns:F1} turns).",
                ComInterop.TryGetName(helixCut, "HelixThread"),
                spec);
        }, ct);

    /// <summary>
    /// Creates an exact ISO 53 / DIN 3960 (Metric Module) or ANSI / AGMA 2001 (Diametral Pitch)
    /// involute spur or helical gear in Solid Edge 2026, with optional bore and DIN 6885 keyway.
    /// </summary>
    public Task<OperationResult> CreateGearFeatureAsync(GearFeatureRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            ArgumentNullException.ThrowIfNull(request);
            if (!double.IsFinite(request.RotationOffsetDeg))
                throw new ArgumentOutOfRangeException(nameof(request), "RotationOffsetDeg must be finite.");

            var spec = GearGenerator.Calculate(request);
            if (spec.HelixAngleDeg >= 1e-4 && (request.Plane.Kind != PlaneReferenceKind.Standard || request.Plane.Standard == StandardPlane.RightYZ))
                throw new NotSupportedException($"Helical gears currently support TopXY and FrontXZ standard planes (got '{request.Plane}').");

            var perimeter = GearGenerator.GenerateInvoluteProfileMm(spec, pointsPerFlank: 7);
            if (Math.Abs(request.RotationOffsetDeg) > 1e-9)
            {
                double rad = request.RotationOffsetDeg * Math.PI / 180.0;
                double cos = Math.Cos(rad);
                double sin = Math.Sin(rad);
                perimeter = perimeter
                    .Select(p => new Point2D(p.X * cos - p.Y * sin, p.X * sin + p.Y * cos))
                    .ToList();
            }

            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "CreateGearFeature", SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument, SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            ReferenceResolver.EnsureOrderedMode(doc);
            dynamic refPlane = ReferenceResolver.ResolveRefPlane(doc, request.Plane, request.PlaneOffsetMm);
            string gearFeatName;

            if (spec.HelixAngleDeg < 1e-4)
            {
                var built = SketchProfileBuilder.Begin(doc, refPlane, _logger)
                    .AddClosedPolygon(perimeter)
                    .CompleteClosed("InvoluteSpurGear");
                gearFeatName = ExtrudeProfileInternal(doc, built.Profile, spec.FaceWidthMm, ExtrudeDirection.Positive, isCutout: false);
                built.Hide();
            }
            else
            {
                double coreDia = Math.Max(spec.RootDiameterMm * 0.96, (spec.BoreDiameterMm ?? 0) + 1.0);
                var hub = SketchProfileBuilder.Begin(doc, refPlane, _logger)
                    .AddCircle(0, 0, coreDia)
                    .CompleteClosed("HelicalGearHub");
                ExtrudeProfileInternal(doc, hub.Profile, spec.FaceWidthMm, ExtrudeDirection.Positive, isCutout: false);
                hub.Hide();

                var gearProf = SketchProfileBuilder.Begin(doc, refPlane, _logger)
                    .AddClosedPolygon(perimeter)
                    .CompleteClosed("HelicalGearProfile");

                StandardPlane axisPlane = request.Plane.Standard == StandardPlane.TopXY
                    ? StandardPlane.FrontXZ
                    : StandardPlane.TopXY;
                dynamic axisRefPlane = ReferenceResolver.ResolveRefPlane(doc, axisPlane, 0);
                var axisBuilt = SketchProfileBuilder.Begin((object)doc, (object)axisRefPlane, _logger)
                    .AddAxisOfRevolution(new(0, request.PlaneOffsetMm), new(0, request.PlaneOffsetMm + spec.FaceWidthMm))
                    .CompleteWithoutEnd();
                axisBuilt.Hide();

                double leadM = SeConstants.MmToM(spec.HelicalLeadMm!.Value);
                double heightM = SeConstants.MmToM(spec.FaceWidthMm);
                double turns = spec.FaceWidthMm / spec.HelicalLeadMm.Value;
                int helixDir = spec.LeftHandHelix ? SeConstants.IgLeft : SeConstants.IgRight;

                dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);
                var sections = ComInterop.ToDispatchArray((object)gearProf.Profile);
                dynamic helixGear = ComInterop.InvokeByRef((object)model.HelixProtrusions, "AddFinite", [3], _logger,
                    (object)axisBuilt.RefAxis!, SeConstants.IgStart, 1, sections, SeConstants.IgRight,
                    heightM, leadM, turns, helixDir)!;

                ReferenceResolver.ValidateFeatureStatus(helixGear, "HelixProtrusion");
                gearProf.Hide();
                gearFeatName = ComInterop.TryGetName(helixGear, "HelicalGear");
            }

            if (spec.BoreDiameterMm is > 0)
            {
                var bore = SketchProfileBuilder.Begin(doc, refPlane, _logger)
                    .AddCircle(0, 0, spec.BoreDiameterMm.Value)
                    .CompleteClosed("GearBore");
                ExtrudeProfileInternal(doc, bore.Profile, spec.FaceWidthMm + 1.0, ExtrudeDirection.Positive, isCutout: true);
                bore.Hide();

                if (spec.KeywayWidthMm is > 0 && spec.KeywayDepthMm is > 0)
                {
                    double rBore = spec.BoreDiameterMm.Value / 2.0;
                    double halfW = spec.KeywayWidthMm.Value / 2.0;
                    double yTop = rBore + spec.KeywayDepthMm.Value;
                    double yBot = rBore * 0.5;
                    var kw = SketchProfileBuilder.Begin((object)doc, (object)refPlane, _logger)
                        .AddClosedPolygon([new(-halfW, yBot), new(halfW, yBot), new(halfW, yTop), new(-halfW, yTop)])
                        .CompleteClosed("GearKeyway");
                    ExtrudeProfileInternal(doc, kw.Profile, spec.FaceWidthMm + 1.0, ExtrudeDirection.Positive, isCutout: true);
                    kw.Hide();
                }
            }

            ReferenceResolver.FitActiveView(doc);
            string kind = spec.HelixAngleDeg > 0 ? $"{spec.HelixAngleDeg:F1}° helical" : "spur";
            return new OperationResult(
                true,
                $"Created {spec.Standard} {kind} gear: Z={spec.Teeth}, m={spec.NormalModuleMm:F3} mm (DP={spec.DiametralPitch:F2}), Pitch Ø{spec.PitchDiameterMm:F3} mm, Face {spec.FaceWidthMm:F2} mm.",
                gearFeatName,
                spec);
        }, ct);
}
