using System.Globalization;
using System.Text.RegularExpressions;
using CadMcp.Core.Models;

namespace CadMcp.Core.Engineering;

public enum ThreadStandard
{
    IsoMetric,      // ISO 68-1 / ISO 261 / ISO 965
    AnsiUnified     // ASME B1.1 (UNC / UNF / UNEF)
}

public sealed record ThreadGeometrySpec(
    string Designation,
    ThreadStandard Standard,
    string Series,
    double MajorDiameterMm,
    double PitchMm,
    double? ThreadsPerInch,
    double FundamentalTriangleHeightMm,
    double PitchDiameterMm,
    double ExternalMinorDiameterMm,
    double InternalMinorDiameterMm,
    double ThreadDepthExternalMm,
    double ThreadDepthInternalMm,
    double RecommendedTapDrillMm,
    double ClearanceHoleCloseMm,
    double ClearanceHoleNormalMm,
    double ClearanceHoleLooseMm,
    double FlankAngleDeg,
    string SolidEdgeStandardName,
    string SolidEdgeThreadSize);

/// <summary>
/// Industry-standard thread geometry calculator and catalog for:
/// - ISO 68-1 / ISO 261 / ISO 965 Metric Threads (M1.6 through M64, coarse & fine)
/// - ANSI / ASME B1.1 Unified Inch Screw Threads (#0-80 through 2"-12, UNC / UNF / UNEF)
/// </summary>
public static partial class ThreadCatalog
{
    private const double MmPerInch = 25.4;
    private static readonly double Sqrt3Over2 = Math.Sqrt(3.0) / 2.0; // 0.8660254037844386

    // ISO 261 Standard Coarse Pitch table: Nominal Diameter (mm) -> Pitch (mm)
    private static readonly Dictionary<double, double> IsoCoarsePitch = new()
    {
        [1.6] = 0.35, [2.0] = 0.4, [2.5] = 0.45, [3.0] = 0.5, [3.5] = 0.6,
        [4.0] = 0.7, [5.0] = 0.8, [6.0] = 1.0, [7.0] = 1.0, [8.0] = 1.25,
        [10.0] = 1.5, [12.0] = 1.75, [14.0] = 2.0, [16.0] = 2.0, [18.0] = 2.5,
        [20.0] = 2.5, [22.0] = 2.5, [24.0] = 3.0, [27.0] = 3.0, [30.0] = 3.5,
        [33.0] = 3.5, [36.0] = 4.0, [39.0] = 4.0, [42.0] = 4.5, [45.0] = 4.5,
        [48.0] = 5.0, [52.0] = 5.0, [56.0] = 5.5, [60.0] = 5.5, [64.0] = 6.0
    };

    // ASME B1.1 Numbered Screw Sizes (#0 through #12): Number -> Major Diameter (inches)
    private static readonly Dictionary<int, double> AnsiNumberedMajorIn = new()
    {
        [0] = 0.060, [1] = 0.073, [2] = 0.086, [3] = 0.099, [4] = 0.112,
        [5] = 0.125, [6] = 0.138, [8] = 0.164, [10] = 0.190, [12] = 0.216
    };

    // Standard ASME B1.1 UNC / UNF TPI lookup by normalized size key
    private static readonly Dictionary<string, (double MajorIn, double Tpi, string Series)> AnsiCatalog =
        new(StringComparer.OrdinalIgnoreCase)
        {
            // Numbered UNC & UNF
            ["#0-80"] = (0.060, 80, "UNF"),
            ["#1-64"] = (0.073, 64, "UNC"), ["#1-72"] = (0.073, 72, "UNF"),
            ["#2-56"] = (0.086, 56, "UNC"), ["#2-64"] = (0.086, 64, "UNF"),
            ["#3-48"] = (0.099, 48, "UNC"), ["#3-56"] = (0.099, 56, "UNF"),
            ["#4-40"] = (0.112, 40, "UNC"), ["#4-48"] = (0.112, 48, "UNF"),
            ["#5-40"] = (0.125, 40, "UNC"), ["#5-44"] = (0.125, 44, "UNF"),
            ["#6-32"] = (0.138, 32, "UNC"), ["#6-40"] = (0.138, 40, "UNF"),
            ["#8-32"] = (0.164, 32, "UNC"), ["#8-36"] = (0.164, 36, "UNF"),
            ["#10-24"] = (0.190, 24, "UNC"), ["#10-32"] = (0.190, 32, "UNF"),
            ["#12-24"] = (0.216, 24, "UNC"), ["#12-28"] = (0.216, 28, "UNF"),
            // Fractional UNC / UNF / UNEF
            ["1/4-20"] = (0.250, 20, "UNC"), ["1/4-28"] = (0.250, 28, "UNF"), ["1/4-32"] = (0.250, 32, "UNEF"),
            ["5/16-18"] = (0.3125, 18, "UNC"), ["5/16-24"] = (0.3125, 24, "UNF"), ["5/16-32"] = (0.3125, 32, "UNEF"),
            ["3/8-16"] = (0.375, 16, "UNC"), ["3/8-24"] = (0.375, 24, "UNF"), ["3/8-32"] = (0.375, 32, "UNEF"),
            ["7/16-14"] = (0.4375, 14, "UNC"), ["7/16-20"] = (0.4375, 20, "UNF"), ["7/16-28"] = (0.4375, 28, "UNEF"),
            ["1/2-13"] = (0.500, 13, "UNC"), ["1/2-20"] = (0.500, 20, "UNF"), ["1/2-28"] = (0.500, 28, "UNEF"),
            ["9/16-12"] = (0.5625, 12, "UNC"), ["9/16-18"] = (0.5625, 18, "UNF"), ["9/16-24"] = (0.5625, 24, "UNEF"),
            ["5/8-11"] = (0.625, 11, "UNC"), ["5/8-18"] = (0.625, 18, "UNF"), ["5/8-24"] = (0.625, 24, "UNEF"),
            ["3/4-10"] = (0.750, 10, "UNC"), ["3/4-16"] = (0.750, 16, "UNF"), ["3/4-20"] = (0.750, 20, "UNEF"),
            ["7/8-9"] = (0.875, 9, "UNC"), ["7/8-14"] = (0.875, 14, "UNF"), ["7/8-20"] = (0.875, 20, "UNEF"),
            ["1-8"] = (1.000, 8, "UNC"), ["1-12"] = (1.000, 12, "UNF"), ["1-20"] = (1.000, 20, "UNEF"),
            ["1-1/8-7"] = (1.125, 7, "UNC"), ["1-1/8-12"] = (1.125, 12, "UNF"),
            ["1-1/4-7"] = (1.250, 7, "UNC"), ["1-1/4-12"] = (1.250, 12, "UNF"),
            ["1-1/2-6"] = (1.500, 6, "UNC"), ["1-1/2-12"] = (1.500, 12, "UNF"),
            ["2-4.5"] = (2.000, 4.5, "UNC"), ["2-12"] = (2.000, 12, "UNF")
        };

    [GeneratedRegex(@"^M(?<dia>\d+(?:\.\d+)?)(?:[xX](?<pitch>\d+(?:\.\d+)?))?$", RegexOptions.IgnoreCase)]
    private static partial Regex IsoMetricRegex();

    [GeneratedRegex(@"^(?:#(?<num>\d+)|(?<whole>\d+)-(?<num2>\d+)/(?<den2>\d+)|(?<num1>\d+)/(?<den1>\d+)|(?<dec>\d+(?:\.\d+)?))(?:\s*""?)?\s*-\s*(?<tpi>\d+(?:\.\d+)?)(?:\s*(?<series>UNC|UNF|UNEF|UN))?$", RegexOptions.IgnoreCase)]
    private static partial Regex AnsiUnifiedRegex();

    /// <summary>
    /// Parses an ISO Metric (e.g., "M8", "M8x1.25", "M10x1.0") or ANSI Unified (e.g., "1/4-20 UNC", "#10-32 UNF", "3/8-16")
    /// thread designation and computes exact ISO 68-1 / ASME B1.1 geometry.
    /// </summary>
    public static ThreadGeometrySpec Resolve(string designation)
    {
        if (string.IsNullOrWhiteSpace(designation))
            throw new ArgumentException("Thread designation cannot be empty.", nameof(designation));

        string trimmed = designation.Trim();

        // 1. ISO Metric (M<dia> or M<dia>x<pitch>)
        var isoMatch = IsoMetricRegex().Match(trimmed);
        if (isoMatch.Success)
        {
            double d = double.Parse(isoMatch.Groups["dia"].Value, CultureInfo.InvariantCulture);
            if (d <= 0)
                throw new ArgumentOutOfRangeException(nameof(designation), $"ISO thread diameter must be positive (got '{designation}').");

            double pitch;
            string series;

            if (isoMatch.Groups["pitch"].Success)
            {
                pitch = double.Parse(isoMatch.Groups["pitch"].Value, CultureInfo.InvariantCulture);
                if (pitch <= 0)
                    throw new ArgumentOutOfRangeException(nameof(designation), $"ISO thread pitch must be positive (got '{designation}').");
                series = IsoCoarsePitch.TryGetValue(d, out double cp) && Math.Abs(cp - pitch) < 1e-6
                    ? "ISO Coarse"
                    : "ISO Fine";
            }
            else
            {
                if (!IsoCoarsePitch.TryGetValue(d, out pitch))
                    throw new ArgumentException($"Unknown standard ISO coarse thread size '{designation}'. Specify pitch explicitly as 'M{d}x<pitch>'.");
                series = "ISO Coarse";
            }

            return BuildSpec(
                designation: $"M{d.ToString("G", CultureInfo.InvariantCulture)}x{pitch.ToString("G", CultureInfo.InvariantCulture)}",
                standard: ThreadStandard.IsoMetric,
                series: series,
                majorDiaMm: d,
                pitchMm: pitch,
                tpi: null,
                seStandard: "ISO Metric",
                seSize: $"M{d.ToString("G", CultureInfo.InvariantCulture)}");
        }

        // 2. ANSI Unified (ASME B1.1)
        var ansiMatch = AnsiUnifiedRegex().Match(trimmed);
        if (ansiMatch.Success)
        {
            double majorIn;
            string sizeLabel;
            if (ansiMatch.Groups["num"].Success)
            {
                int screwNo = int.Parse(ansiMatch.Groups["num"].Value, CultureInfo.InvariantCulture);
                majorIn = AnsiNumberedMajorIn.TryGetValue(screwNo, out double dIn)
                    ? dIn
                    : 0.060 + 0.013 * screwNo; // ASME B1.1 formula
                sizeLabel = $"#{screwNo}";
            }
            else if (ansiMatch.Groups["whole"].Success)
            {
                double w = double.Parse(ansiMatch.Groups["whole"].Value, CultureInfo.InvariantCulture);
                double n = double.Parse(ansiMatch.Groups["num2"].Value, CultureInfo.InvariantCulture);
                double dn = double.Parse(ansiMatch.Groups["den2"].Value, CultureInfo.InvariantCulture);
                if (dn <= 0) throw new ArgumentOutOfRangeException(nameof(designation), $"Thread fraction denominator must be positive (got '{designation}').");
                majorIn = w + (n / dn);
                sizeLabel = $"{w}-{n}/{dn}";
            }
            else if (ansiMatch.Groups["num1"].Success)
            {
                double n = double.Parse(ansiMatch.Groups["num1"].Value, CultureInfo.InvariantCulture);
                double dn = double.Parse(ansiMatch.Groups["den1"].Value, CultureInfo.InvariantCulture);
                if (dn <= 0) throw new ArgumentOutOfRangeException(nameof(designation), $"Thread fraction denominator must be positive (got '{designation}').");
                majorIn = n / dn;
                sizeLabel = $"{n}/{dn}";
            }
            else
            {
                majorIn = double.Parse(ansiMatch.Groups["dec"].Value, CultureInfo.InvariantCulture);
                sizeLabel = majorIn.ToString("G", CultureInfo.InvariantCulture);
            }

            if (majorIn <= 0)
                throw new ArgumentOutOfRangeException(nameof(designation), $"Thread major diameter must be positive (got '{designation}').");

            double tpi = double.Parse(ansiMatch.Groups["tpi"].Value, CultureInfo.InvariantCulture);
            if (tpi <= 0)
                throw new ArgumentOutOfRangeException(nameof(designation), $"Threads per inch (TPI) must be positive (got '{designation}').");
            string lookupKey = $"{sizeLabel}-{tpi.ToString("G", CultureInfo.InvariantCulture)}";
            string series = ansiMatch.Groups["series"].Success
                ? ansiMatch.Groups["series"].Value.ToUpperInvariant()
                : (AnsiCatalog.TryGetValue(lookupKey, out var entry) ? entry.Series : "UN");

            double majorMm = majorIn * MmPerInch;
            double pitchMm = MmPerInch / tpi;

            return BuildSpec(
                designation: $"{sizeLabel}-{tpi.ToString("G", CultureInfo.InvariantCulture)} {series}",
                standard: ThreadStandard.AnsiUnified,
                series: series,
                majorDiaMm: majorMm,
                pitchMm: pitchMm,
                tpi: tpi,
                seStandard: "ANSI Inch",
                seSize: $"{sizeLabel}-{tpi.ToString("G", CultureInfo.InvariantCulture)}");
        }

        throw new ArgumentException(
            $"Unsupported thread designation '{designation}'. Examples: 'M8', 'M10x1.25', '1/4-20 UNC', '#10-32 UNF', '3/8-16'.");
    }

    /// <summary>
    /// Generates the exact ISO 68-1 / ASME B1.1 60-degree basic thread tooth cutter profile
    /// in the (R = radial distance from axis, Z = axial coordinate) plane, in millimeters.
    /// Ready to sweep along a helix via Solid Edge HelixCutouts.AddFinite (external or internal).
    /// </summary>
    public static IReadOnlyList<Point2D> GenerateHelicalCutProfileMm(
        ThreadGeometrySpec spec,
        bool isInternal,
        double axialStartMm = 0.0)
    {
        double p = spec.PitchMm;
        double h = spec.FundamentalTriangleHeightMm;

        // Slight radial clearance overshoot outside the blank cylinder/hole so Parasolid boolean never produces zero-thickness slivers
        double overshoot = Math.Max(0.05 * p, 0.02);

        if (!isInternal)
        {
            // External thread: cut a 60° V-groove into a cylinder of diameter MajorDiameterMm
            // Root is at d3/2 (with H/6 root truncation per ISO 68-1 external thread), crest at d/2
            double rMajor = spec.MajorDiameterMm / 2.0;
            double rRoot = spec.ExternalMinorDiameterMm / 2.0;
            double rOuter = rMajor + overshoot;

            // Half-width of groove at rRoot (flat width = P/4 for basic profile, or P/8 at root)
            double halfFlatRoot = p / 8.0;
            // Radial depth from rOuter down to rRoot; tan(30°) = 1/sqrt(3)
            double tan30 = 1.0 / Math.Sqrt(3.0);
            double halfWidthAtOuter = halfFlatRoot + (rOuter - rRoot) * tan30;

            // Clamp halfWidthAtOuter strictly below 0.495 * P so adjacent turns never self-intersect in helical sweep
            double maxHalfWidth = 0.485 * p;
            if (halfWidthAtOuter > maxHalfWidth)
            {
                halfWidthAtOuter = maxHalfWidth;
            }

            double zCenter = axialStartMm + p / 2.0;
            return
            [
                new Point2D(rRoot, zCenter - halfFlatRoot),
                new Point2D(rOuter, zCenter - halfWidthAtOuter),
                new Point2D(rOuter, zCenter + halfWidthAtOuter),
                new Point2D(rRoot, zCenter + halfFlatRoot)
            ];
        }
        else
        {
            // Internal thread: cut a 60° V-groove outward from a tap-drill bore of diameter InternalMinorDiameterMm
            double rMinor = spec.InternalMinorDiameterMm / 2.0;
            double rMajor = spec.MajorDiameterMm / 2.0;
            double rInner = Math.Max(0.05, rMinor - overshoot);

            double halfFlatCrest = p / 8.0;
            double tan30 = 1.0 / Math.Sqrt(3.0);
            double halfWidthAtInner = halfFlatCrest + (rMajor - rInner) * tan30;
            double maxHalfWidth = 0.485 * p;
            if (halfWidthAtInner > maxHalfWidth)
            {
                halfWidthAtInner = maxHalfWidth;
            }

            double zCenter = axialStartMm + p / 2.0;
            return
            [
                new Point2D(rInner, zCenter - halfWidthAtInner),
                new Point2D(rMajor, zCenter - halfFlatCrest),
                new Point2D(rMajor, zCenter + halfFlatCrest),
                new Point2D(rInner, zCenter + halfWidthAtInner)
            ];
        }
    }

    public static IReadOnlyList<string> ListStandardDesignations(ThreadStandard? filter = null)
    {
        var list = new List<string>();
        if (filter is null or ThreadStandard.IsoMetric)
        {
            foreach (var (d, p) in IsoCoarsePitch.OrderBy(kv => kv.Key))
                list.Add($"M{d.ToString("G", CultureInfo.InvariantCulture)}x{p.ToString("G", CultureInfo.InvariantCulture)}");
        }
        if (filter is null or ThreadStandard.AnsiUnified)
        {
            foreach (var (k, v) in AnsiCatalog)
                list.Add($"{k} {v.Series}");
        }
        return list;
    }

    private static ThreadGeometrySpec BuildSpec(
        string designation,
        ThreadStandard standard,
        string series,
        double majorDiaMm,
        double pitchMm,
        double? tpi,
        string seStandard,
        string seSize)
    {
        // ISO 68-1 / ASME B1.1 exact 60° basic thread profile formulas
        double h = Sqrt3Over2 * pitchMm;
        double pitchDia = majorDiaMm - 0.75 * h;                 // d2 = d - 3/4 H = d - 0.649519 P
        double internalMinorDia = majorDiaMm - 1.25 * h;         // D1 = d - 5/4 H = d - 1.082532 P
        double externalMinorDia = majorDiaMm - (17.0 / 12.0) * h; // d3 = d - 17/12 H = d - 1.226869 P
        if (externalMinorDia <= 0 || internalMinorDia <= 0)
            throw new ArgumentOutOfRangeException(nameof(pitchMm), $"Pitch ({pitchMm:F3} mm) is too coarse for major diameter ({majorDiaMm:F3} mm) in '{designation}'.");

        double depthExt = (majorDiaMm - externalMinorDia) / 2.0; // h3 = 0.613435 P
        double depthInt = (majorDiaMm - internalMinorDia) / 2.0; // H1 = 0.541266 P

        // Standard ~75% engagement tap drill: d - P (for metric) or d - 0.9743*P (for unified 75%)
        double tapDrill = standard == ThreadStandard.IsoMetric
            ? Math.Round(majorDiaMm - pitchMm, 2)
            : Math.Round(majorDiaMm - 0.9743 * pitchMm, 2);

        // ISO 273 / ASME B18.2.8 approximate clearance holes
        double closeClearance = Math.Round(majorDiaMm + Math.Max(0.2, 0.04 * majorDiaMm), 2);
        double normalClearance = Math.Round(majorDiaMm + Math.Max(0.4, 0.08 * majorDiaMm), 2);
        double looseClearance = Math.Round(majorDiaMm + Math.Max(0.8, 0.14 * majorDiaMm), 2);

        return new ThreadGeometrySpec(
            Designation: designation,
            Standard: standard,
            Series: series,
            MajorDiameterMm: Math.Round(majorDiaMm, 4),
            PitchMm: Math.Round(pitchMm, 4),
            ThreadsPerInch: tpi,
            FundamentalTriangleHeightMm: Math.Round(h, 4),
            PitchDiameterMm: Math.Round(pitchDia, 4),
            ExternalMinorDiameterMm: Math.Round(externalMinorDia, 4),
            InternalMinorDiameterMm: Math.Round(internalMinorDia, 4),
            ThreadDepthExternalMm: Math.Round(depthExt, 4),
            ThreadDepthInternalMm: Math.Round(depthInt, 4),
            RecommendedTapDrillMm: tapDrill,
            ClearanceHoleCloseMm: closeClearance,
            ClearanceHoleNormalMm: normalClearance,
            ClearanceHoleLooseMm: looseClearance,
            FlankAngleDeg: 60.0,
            SolidEdgeStandardName: seStandard,
            SolidEdgeThreadSize: seSize);
    }
}
