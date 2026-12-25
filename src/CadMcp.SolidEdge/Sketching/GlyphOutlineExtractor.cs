using System.Runtime.InteropServices;
using CadMcp.Core.Models;

namespace CadMcp.SolidEdge.Sketching;

/// <summary>
/// Extracts closed 2D vector glyph contours (outer outlines + inner holes) for any installed
/// Windows TrueType/OpenType font using Win32 GDI32 path flattening (zero external dependencies).
/// </summary>
public static class GlyphOutlineExtractor
{
    private const int Transparent = 1;
    private const int FwNormal = 400;
    private const int FwBold = 700;
    private const uint DefaultCharset = 1;
    private const uint OutTtOnlyPrecis = 7;
    private const uint ClipDefaultPrecis = 0;
    private const uint AntialiasedQuality = 4;
    private const uint DefaultPitch = 0;

    private const byte PtCloseFigure = 0x01;
    private const byte PtLineTo = 0x02;
    private const byte PtMoveTo = 0x06;

    [StructLayout(LayoutKind.Sequential)]
    private struct Win32Point
    {
        public int X;
        public int Y;
    }

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern IntPtr CreateCompatibleDC(IntPtr hdc);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern bool DeleteDC(IntPtr hdc);

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateFontW(
        int cHeight, int cWidth, int cEscapement, int cOrientation, int cWeight,
        uint bItalic, uint bUnderline, uint bStrikeOut, uint iCharSet,
        uint iOutPrecision, uint iClipPrecision, uint iQuality, uint iPitchAndFamily,
        string pszFaceName);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern IntPtr SelectObject(IntPtr hdc, IntPtr h);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern bool DeleteObject(IntPtr ho);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern int SetBkMode(IntPtr hdc, int mode);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern bool BeginPath(IntPtr hdc);

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool TextOutW(IntPtr hdc, int x, int y, string lpString, int c);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern bool EndPath(IntPtr hdc);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern bool FlattenPath(IntPtr hdc);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern int GetPath(IntPtr hdc, [Out] Win32Point[]? apt, [Out] byte[]? aj, int cpt);

    /// <summary>
    /// Extracts closed 2D polygon loops in millimeters for the specified text string,
    /// centered around (<paramref name="centerXMm"/>, <paramref name="centerYMm"/>) and scaled to <paramref name="heightMm"/>.
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<Point2D>> ExtractContoursMm(
        string text,
        double heightMm,
        string fontName = "Arial",
        bool bold = true,
        bool italic = false,
        double centerXMm = 0.0,
        double centerYMm = 0.0,
        double rotationDeg = 0.0)
    {
        if (string.IsNullOrWhiteSpace(text))
            throw new ArgumentException("Text cannot be empty.", nameof(text));
        if (!double.IsFinite(heightMm) || heightMm <= 0)
            throw new ArgumentOutOfRangeException(nameof(heightMm), "Text height must be a finite positive number.");
        if (!double.IsFinite(centerXMm) || !double.IsFinite(centerYMm) || !double.IsFinite(rotationDeg))
            throw new ArgumentOutOfRangeException(nameof(centerXMm), "Center coordinates and rotation angle must be finite numbers.");
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("TrueType glyph extraction requires Windows GDI32.");

        IntPtr hdc = CreateCompatibleDC(IntPtr.Zero);
        if (hdc == IntPtr.Zero)
            throw new InvalidOperationException("Failed to create compatible GDI device context for text extraction.");

        IntPtr hFont = IntPtr.Zero;
        IntPtr oldFont = IntPtr.Zero;
        try
        {
            const int emUnits = 1000;
            hFont = CreateFontW(
                -emUnits, 0, 0, 0,
                bold ? FwBold : FwNormal,
                italic ? 1u : 0u, 0, 0,
                DefaultCharset, OutTtOnlyPrecis, ClipDefaultPrecis, AntialiasedQuality, DefaultPitch,
                string.IsNullOrWhiteSpace(fontName) ? "Arial" : fontName.Trim());
            if (hFont == IntPtr.Zero)
                throw new InvalidOperationException($"Failed to create GDI font '{fontName}'.");

            oldFont = SelectObject(hdc, hFont);
            if (oldFont == IntPtr.Zero || oldFont == new IntPtr(-1))
            {
                oldFont = IntPtr.Zero;
                throw new InvalidOperationException($"Failed to select GDI font '{fontName}' into device context.");
            }
            if (SetBkMode(hdc, Transparent) == 0)
                throw new InvalidOperationException("GDI SetBkMode failed.");

            if (!BeginPath(hdc))
                throw new InvalidOperationException("GDI BeginPath failed.");
            if (!TextOutW(hdc, 0, 0, text, text.Length))
                throw new InvalidOperationException($"GDI TextOutW failed for text '{text}'.");
            if (!EndPath(hdc))
                throw new InvalidOperationException("GDI EndPath failed.");
            if (!FlattenPath(hdc))
                throw new InvalidOperationException("GDI FlattenPath failed.");

            int count = GetPath(hdc, null, null, 0);
            if (count <= 0)
                throw new InvalidOperationException($"Font '{fontName}' produced no vector contours for text '{text}'.");

            var pts = new Win32Point[count];
            var types = new byte[count];
            int got = GetPath(hdc, pts, types, count);
            if (got <= 0)
                throw new InvalidOperationException($"GDI GetPath failed for text '{text}'.");

            // Parse raw loops in GDI integer coordinates (Y increases downward)
            var rawLoops = new List<List<(double X, double Y)>>();
            List<(double X, double Y)>? current = null;

            for (int i = 0; i < got; i++)
            {
                byte t = types[i];
                byte baseType = (byte)(t & ~PtCloseFigure);
                double x = pts[i].X;
                double y = -pts[i].Y; // Flip Y so CAD +Y is up

                if (baseType == PtMoveTo)
                {
                    if (current is not null && current.Count >= 3)
                        rawLoops.Add(current);
                    current = [(x, y)];
                }
                else if (baseType == PtLineTo && current is not null)
                {
                    current.Add((x, y));
                }

                if ((t & PtCloseFigure) != 0 && current is not null)
                {
                    if (current.Count >= 3)
                        rawLoops.Add(current);
                    current = null;
                }
            }
            if (current is not null && current.Count >= 3)
                rawLoops.Add(current);

            if (rawLoops.Count == 0)
                throw new InvalidOperationException($"Font '{fontName}' produced no valid closed glyph loops for '{text}'.");

            double minX = double.PositiveInfinity, maxX = double.NegativeInfinity;
            double minY = double.PositiveInfinity, maxY = double.NegativeInfinity;
            foreach (var raw in rawLoops)
            {
                foreach (var (x, y) in raw)
                {
                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;
                }
            }

            double rawHeight = maxY - minY;
            if (rawHeight <= 1e-6)
                throw new InvalidOperationException($"Font '{fontName}' produced zero-height glyph contours for '{text}'.");

            double scale = heightMm / rawHeight;
            double rawCx = (minX + maxX) * 0.5;
            double rawCy = (minY + maxY) * 0.5;
            double rad = rotationDeg * Math.PI / 180.0;
            double cos = Math.Cos(rad);
            double sin = Math.Sin(rad);
            const double minSegMm = 0.03;

            var result = new List<IReadOnlyList<Point2D>>(rawLoops.Count);
            foreach (var raw in rawLoops)
            {
                var cleaned = new List<Point2D>(raw.Count);
                foreach (var (rx, ry) in raw)
                {
                    double sx = (rx - rawCx) * scale;
                    double sy = (ry - rawCy) * scale;
                    double fx = centerXMm + sx * cos - sy * sin;
                    double fy = centerYMm + sx * sin + sy * cos;
                    if (cleaned.Count == 0 || double.Hypot(fx - cleaned[^1].X, fy - cleaned[^1].Y) >= minSegMm)
                        cleaned.Add(new Point2D(fx, fy));
                }
                // Drop closing duplicate if coincident with first point
                while (cleaned.Count >= 2 && double.Hypot(cleaned[^1].X - cleaned[0].X, cleaned[^1].Y - cleaned[0].Y) < minSegMm)
                    cleaned.RemoveAt(cleaned.Count - 1);

                if (cleaned.Count >= 3)
                {
                    double area = ComputeSignedArea(cleaned);
                    if (Math.Abs(area) < 1e-8)
                        continue;
                    if (area < 0)
                        cleaned.Reverse();
                    result.Add(cleaned);
                }
            }

            if (result.Count == 0)
                throw new InvalidOperationException($"All glyph loops for '{text}' collapsed below minimum segment tolerance.");
            return result;
        }
        finally
        {
            if (oldFont != IntPtr.Zero) SelectObject(hdc, oldFont);
            if (hFont != IntPtr.Zero) DeleteObject(hFont);
            DeleteDC(hdc);
        }
    }

    /// <summary>
    /// Computes the signed 2D area of a closed polygon loop using the shoelace formula.
    /// Positive values indicate counter-clockwise (CCW) winding; negative values indicate clockwise (CW).
    /// </summary>
    internal static double ComputeSignedArea(IReadOnlyList<Point2D> loop)
    {
        double area2 = 0.0;
        for (int i = 0; i < loop.Count; i++)
        {
            var a = loop[i];
            var b = loop[(i + 1) % loop.Count];
            area2 += (a.X * b.Y) - (b.X * a.Y);
        }
        return 0.5 * area2;
    }
}
