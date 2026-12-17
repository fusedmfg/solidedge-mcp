using CadMcp.Core.Models;

namespace CadMcp.Core.Engineering;

public enum GearStandard
{
    IsoMetricModule,       // ISO 53 / DIN 3960 (Module in mm)
    AnsiAgmaDiametralPitch // ANSI / AGMA 2001 (Diametral Pitch in teeth/inch)
}

public sealed record GearGeometrySpec(
    GearStandard Standard,
    int Teeth,
    double NormalModuleMm,
    double TransverseModuleMm,
    double DiametralPitch,
    double PressureAngleNormalDeg,
    double PressureAngleTransverseDeg,
    double HelixAngleDeg,
    bool LeftHandHelix,
    double ProfileShift,
    double BacklashMm,
    double PitchDiameterMm,
    double BaseDiameterMm,
    double TipDiameterMm,
    double RootDiameterMm,
    double AddendumMm,
    double DedendumMm,
    double WholeDepthMm,
    double CircularPitchMm,
    double ToothThicknessAtPitchMm,
    double FaceWidthMm,
    double? HelicalLeadMm,
    double? BoreDiameterMm,
    double? KeywayWidthMm,
    double? KeywayDepthMm);

/// <summary>
/// Exact involute spur & helical gear calculator and 2D profile generator
/// conforming to ISO 53 / DIN 3960 (Module) and ANSI / AGMA 2001 (Diametral Pitch).
/// </summary>
public static class GearGenerator
{
    private const double MmPerInch = 25.4;

    public static GearGeometrySpec Calculate(GearFeatureRequest request)
    {
        if (request.Teeth < 6 || request.Teeth > 300)
            throw new ArgumentOutOfRangeException(nameof(request.Teeth), "Teeth count must be between 6 and 300.");
        if (request.ModuleOrDP <= 0)
            throw new ArgumentOutOfRangeException(nameof(request.ModuleOrDP), "Module or Diametral Pitch must be positive.");
        if (request.FaceWidthMm <= 0)
            throw new ArgumentOutOfRangeException(nameof(request.FaceWidthMm), "Face width must be positive.");
        if (request.PressureAngleDeg is < 10.0 or > 35.0)
            throw new ArgumentOutOfRangeException(nameof(request.PressureAngleDeg), "Pressure angle must be between 10° and 35°.");
        if (Math.Abs(request.HelixAngleDeg) > 45.0)
            throw new ArgumentOutOfRangeException(nameof(request.HelixAngleDeg), "Helix angle must be between -45° and 45°.");
        if (request.BacklashMm < 0)
            throw new ArgumentOutOfRangeException(nameof(request.BacklashMm), "Backlash must be non-negative.");

        bool isAnsi = request.Standard.Equals("ANSI", StringComparison.OrdinalIgnoreCase)
                   || request.Standard.Equals("AGMA", StringComparison.OrdinalIgnoreCase)
                   || request.Standard.Equals("DP", StringComparison.OrdinalIgnoreCase);
        bool isIso = request.Standard.Equals("ISO", StringComparison.OrdinalIgnoreCase)
                  || request.Standard.Equals("METRIC", StringComparison.OrdinalIgnoreCase)
                  || request.Standard.Equals("DIN", StringComparison.OrdinalIgnoreCase);
        if (!isAnsi && !isIso)
            throw new ArgumentException($"Unsupported gear standard '{request.Standard}'. Expected 'ISO', 'Metric', 'DIN', 'ANSI', 'AGMA', or 'DP'.", nameof(request.Standard));

        var standard = isAnsi ? GearStandard.AnsiAgmaDiametralPitch : GearStandard.IsoMetricModule;
        double mn = isAnsi ? MmPerInch / request.ModuleOrDP : request.ModuleOrDP;
        double dp = isAnsi ? request.ModuleOrDP : MmPerInch / request.ModuleOrDP;

        double betaRad = Math.Abs(request.HelixAngleDeg) * Math.PI / 180.0;
        double alphaNRad = request.PressureAngleDeg * Math.PI / 180.0;

        // Transverse module & pressure angle for helical gears (reduces to mn, alphaN when beta = 0)
        double mt = mn / Math.Cos(betaRad);
        double alphaTRad = Math.Atan(Math.Tan(alphaNRad) / Math.Cos(betaRad));
        double alphaTDeg = alphaTRad * 180.0 / Math.PI;

        int z = request.Teeth;
        double x = request.ProfileShift;

        // ISO 53 / AGMA 2001 full-depth tooth proportions (ha* = 1.0, hf* = 1.25)
        double addendum = mn * (1.0 + x);
        double dedendum = mn * (1.25 - x);
        double pitchDia = z * mt;
        double baseDia = pitchDia * Math.Cos(alphaTRad);
        double tipDia = pitchDia + 2.0 * addendum;
        double rootDia = pitchDia - 2.0 * dedendum;
        if (rootDia <= 0)
            throw new ArgumentException($"Invalid gear geometry: computed root diameter ({rootDia:F2} mm) is non-positive (check teeth/profile shift).");
        double circularPitch = Math.PI * mt;

        // Circular tooth thickness at pitch circle including profile shift & backlash
        double toothThickness = mt * (Math.PI / 2.0 + 2.0 * x * Math.Tan(alphaTRad)) - request.BacklashMm;
        if (toothThickness <= 0)
            throw new ArgumentException($"Invalid gear geometry: computed tooth thickness ({toothThickness:F3} mm) is non-positive (backlash too large).");

        // Helical lead L = pi * d / tan(beta)
        double? helicalLead = betaRad > 1e-6 ? Math.PI * pitchDia / Math.Tan(betaRad) : null;

        // Optional DIN 6885 / ANSI B17.1 keyway sizing based on bore diameter
        double? keyW = null, keyD = null;
        if (request.BoreDiameterMm is > 0 && request.IncludeKeyway)
        {
            (keyW, keyD) = LookupKeywayDin6885(request.BoreDiameterMm.Value);
        }

        if (request.BoreDiameterMm is > 0 && request.BoreDiameterMm.Value >= rootDia - mn)
        {
            throw new ArgumentException(
                $"Bore diameter ({request.BoreDiameterMm:F2} mm) is too large for root diameter ({rootDia:F2} mm).");
        }

        return new GearGeometrySpec(
            Standard: standard,
            Teeth: z,
            NormalModuleMm: Math.Round(mn, 4),
            TransverseModuleMm: Math.Round(mt, 4),
            DiametralPitch: Math.Round(dp, 4),
            PressureAngleNormalDeg: request.PressureAngleDeg,
            PressureAngleTransverseDeg: Math.Round(alphaTDeg, 4),
            HelixAngleDeg: Math.Abs(request.HelixAngleDeg),
            LeftHandHelix: request.LeftHandHelix,
            ProfileShift: x,
            BacklashMm: request.BacklashMm,
            PitchDiameterMm: Math.Round(pitchDia, 4),
            BaseDiameterMm: Math.Round(baseDia, 4),
            TipDiameterMm: Math.Round(tipDia, 4),
            RootDiameterMm: Math.Round(rootDia, 4),
            AddendumMm: Math.Round(addendum, 4),
            DedendumMm: Math.Round(dedendum, 4),
            WholeDepthMm: Math.Round(addendum + dedendum, 4),
            CircularPitchMm: Math.Round(circularPitch, 4),
            ToothThicknessAtPitchMm: Math.Round(toothThickness, 4),
            FaceWidthMm: request.FaceWidthMm,
            HelicalLeadMm: helicalLead.HasValue ? Math.Round(helicalLead.Value, 4) : null,
            BoreDiameterMm: request.BoreDiameterMm,
            KeywayWidthMm: keyW,
            KeywayDepthMm: keyD);
    }

    /// <summary>
    /// Computes center distance between two mating external gears.
    /// </summary>
    public static double CalculateCenterDistanceMm(GearGeometrySpec gear1, GearGeometrySpec gear2)
    {
        return Math.Round((gear1.PitchDiameterMm + gear2.PitchDiameterMm) / 2.0, 4);
    }

    /// <summary>
    /// Generates an exact closed 2D involute gear outer perimeter in millimeters, centered at (0, 0).
    /// Suitable for direct Solid Edge 2D sketch creation + extrusion (spur) or helical sweep (helical).
    /// </summary>
    public static IReadOnlyList<Point2D> GenerateInvoluteProfileMm(GearGeometrySpec spec, int pointsPerFlank = 8)
    {
        pointsPerFlank = Math.Clamp(pointsPerFlank, 4, 24);

        double rPitch = spec.PitchDiameterMm / 2.0;
        double rBase = spec.BaseDiameterMm / 2.0;
        double rTip = spec.TipDiameterMm / 2.0;
        double rRoot = spec.RootDiameterMm / 2.0;
        double alphaT = spec.PressureAngleTransverseDeg * Math.PI / 180.0;

        // Involute function inv(alpha) = tan(alpha) - alpha
        double invAlpha = Math.Tan(alphaT) - alphaT;

        // Half angular tooth thickness at pitch circle & base circle
        double halfToothAnglePitch = (spec.ToothThicknessAtPitchMm / rPitch) / 2.0;
        double halfToothAngleBase = halfToothAnglePitch + invAlpha;

        // Involute parameter t range from start radius to tip radius
        double rStart = Math.Max(rBase, rRoot);
        double tStart = rStart > rBase ? Math.Sqrt((rStart * rStart) / (rBase * rBase) - 1.0) : 0.0;
        double tTip = Math.Sqrt((rTip * rTip) / (rBase * rBase) - 1.0);

        // Precompute one single tooth centered at angle 0 (from root trough to root trough)
        // Right flank goes from -halfToothAngleBase upward toward tip; left flank mirrors it
        var rightFlank = new List<(double R, double Theta)>(pointsPerFlank + 2);
        if (rRoot < rBase)
        {
            // Radial root transition segment from root circle to base circle
            rightFlank.Add((rRoot, -halfToothAngleBase));
        }

        for (int i = 0; i <= pointsPerFlank; i++)
        {
            double t = tStart + (tTip - tStart) * i / pointsPerFlank;
            double r = rBase * Math.Sqrt(1.0 + t * t);
            double phi = t - Math.Atan(t); // involute roll angle
            double theta = -halfToothAngleBase + phi;
            rightFlank.Add((r, theta));
        }

        // Clamp if tooth is pointed (tip angle crossed 0)
        if (rightFlank[^1].Theta > 0)
        {
            rightFlank[^1] = (rightFlank[^1].R, 0.0);
        }

        double pitchAngle = 2.0 * Math.PI / spec.Teeth;
        var perimeter = new List<Point2D>(spec.Teeth * (rightFlank.Count * 2 + 2));

        for (int k = 0; k < spec.Teeth; k++)
        {
            double toothCenterAngle = k * pitchAngle;

            // 1. Right flank (root -> tip)
            foreach (var (r, theta) in rightFlank)
            {
                double a = toothCenterAngle + theta;
                perimeter.Add(new Point2D(r * Math.Cos(a), r * Math.Sin(a)));
            }

            // 2. Tip midpoint (if tooth tip has finite width)
            double tipHalfAngle = -rightFlank[^1].Theta;
            if (tipHalfAngle > 1e-4)
            {
                perimeter.Add(new Point2D(rTip * Math.Cos(toothCenterAngle), rTip * Math.Sin(toothCenterAngle)));
            }

            // 3. Left flank (tip -> root, mirrored)
            for (int i = rightFlank.Count - 1; i >= 0; i--)
            {
                var (r, theta) = rightFlank[i];
                double a = toothCenterAngle - theta;
                perimeter.Add(new Point2D(r * Math.Cos(a), r * Math.Sin(a)));
            }

            // 4. Root trough midpoint between tooth k and tooth k+1
            double rootMidAngle = toothCenterAngle + pitchAngle / 2.0;
            perimeter.Add(new Point2D(rRoot * Math.Cos(rootMidAngle), rRoot * Math.Sin(rootMidAngle)));
        }

        return perimeter;
    }

    private static (double WidthMm, double DepthMm) LookupKeywayDin6885(double boreMm) => boreMm switch
    {
        <= 8 => (2.0, 1.0),
        <= 10 => (3.0, 1.4),
        <= 12 => (4.0, 1.8),
        <= 17 => (5.0, 2.3),
        <= 22 => (6.0, 2.8),
        <= 30 => (8.0, 3.3),
        <= 38 => (10.0, 3.3),
        <= 44 => (12.0, 3.3),
        <= 50 => (14.0, 3.8),
        <= 58 => (16.0, 4.3),
        <= 65 => (18.0, 4.4),
        <= 75 => (20.0, 4.9),
        <= 85 => (22.0, 5.4),
        <= 95 => (25.0, 5.4),
        _ => (28.0, 6.4)
    };
}
