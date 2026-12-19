using CadMcp.Core.Models;
using CadMcp.SolidEdge.Interop;
using CadMcp.SolidEdge.Resolution;
using CadMcp.SolidEdge.Sketching;
using Microsoft.Extensions.Logging;

namespace CadMcp.SolidEdge;

public sealed partial class SolidEdgeBackend
{
    // === G1: 3D Extruded / Cut Text (TrueType/OpenType vector contours via GDI32) ===

    public Task<OperationResult> ExtrudeTextAsync(ExtrudeTextRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            ArgumentNullException.ThrowIfNull(request);
            if (string.IsNullOrWhiteSpace(request.Text))
                throw new ArgumentException("Text cannot be empty.", nameof(request));
            if (!double.IsFinite(request.HeightMm) || request.HeightMm <= 0)
                throw new ArgumentOutOfRangeException(nameof(request), "Text height must be a finite positive number.");
            if (!double.IsFinite(request.DepthMm) || request.DepthMm <= 0)
                throw new ArgumentOutOfRangeException(nameof(request), "Extrusion depth must be a finite positive number.");
            if (!double.IsFinite(request.CenterXMm) || !double.IsFinite(request.CenterYMm) ||
                !double.IsFinite(request.RotationDeg) || !double.IsFinite(request.PlaneOffsetMm))
                throw new ArgumentOutOfRangeException(nameof(request), "Text center, rotation, and plane offset must be finite numbers.");
            if (!Enum.IsDefined(request.Direction))
                throw new ArgumentOutOfRangeException(nameof(request), $"Invalid ExtrudeDirection '{request.Direction}'.");

            string effectiveFont = string.IsNullOrWhiteSpace(request.FontName) ? "Arial" : request.FontName.Trim();
            var loops = GlyphOutlineExtractor.ExtractContoursMm(
                request.Text,
                request.HeightMm,
                effectiveFont,
                request.Bold,
                request.Italic,
                request.CenterXMm,
                request.CenterYMm,
                request.RotationDeg);

            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "ExtrudeText", SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument, SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            ReferenceResolver.EnsureOrderedMode(doc);
            dynamic refPlane = ReferenceResolver.ResolveRefPlane(doc, request.Plane, request.PlaneOffsetMm);

            dynamic profileSet = doc.ProfileSets.Add();
            dynamic profile = profileSet.Profiles.Add(refPlane);
            int totalSegments = 0;

            foreach (var loop in loops)
            {
                dynamic? firstLine = null;
                dynamic? prevLine = null;
                for (int i = 0; i < loop.Count; i++)
                {
                    var p1 = loop[i];
                    var p2 = loop[(i + 1) % loop.Count];
                    dynamic line = profile.Lines2d.AddBy2Points(
                        SeConstants.MmToM(p1.X), SeConstants.MmToM(p1.Y),
                        SeConstants.MmToM(p2.X), SeConstants.MmToM(p2.Y));
                    firstLine ??= line;
                    if (prevLine is not null)
                        profile.Relations2d.AddKeypoint(prevLine, SeConstants.IgLineEnd, line, SeConstants.IgLineStart);
                    prevLine = line;
                    totalSegments++;
                }
                if (prevLine is not null && firstLine is not null)
                    profile.Relations2d.AddKeypoint(prevLine, SeConstants.IgLineEnd, firstLine, SeConstants.IgLineStart);
            }

            int endStatus = (int)profile.End(SeConstants.IgProfileClosed);
            if (endStatus != 0)
            {
                _logger.LogDebug("Text profile.End(IgProfileClosed) returned {Status}; retrying with IgProfileClosed|IgProfileAllowNested.", endStatus);
                endStatus = (int)profile.End(SeConstants.IgProfileClosed | SeConstants.IgProfileAllowNested);
            }
            if (endStatus != 0)
                throw new InvalidOperationException($"Text profile for '{request.Text}' failed validation (Profile.End status={endStatus}).");

            string featName = ExtrudeProfileInternal(doc, profile, request.DepthMm, request.Direction, request.IsCutout);
            try { profile.Visible = false; } catch (Exception ex) { _logger.LogDebug(ex, "Could not hide text profile."); }
            try { profileSet.Visible = false; } catch (Exception ex) { _logger.LogDebug(ex, "Could not hide text profileSet."); }
            ReferenceResolver.FitActiveView(doc);

            return new OperationResult(
                true,
                $"{(request.IsCutout ? "Engraved" : "Extruded")} 3D text \"{request.Text}\" ({effectiveFont}, {request.HeightMm:F1} mm high × {request.DepthMm:F2} mm deep, {loops.Count} loops).",
                featName,
                new { LoopCount = loops.Count, SegmentCount = totalSegments, FontName = effectiveFont, request.HeightMm, request.DepthMm });
        }, ct);

    // === G3: Composite 2D Sketch Extrusion / Cutout (Lines + Circular Arcs + Circles) ===

    public Task<OperationResult> ExtrudeSketchAsync(ExtrudeSketchRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            ArgumentNullException.ThrowIfNull(request);
            if (request.Segments is null || request.Segments.Count == 0)
                throw new ArgumentException("ExtrudeSketch requires at least one 2D sketch segment.", nameof(request));
            if (!double.IsFinite(request.DepthMm) || request.DepthMm <= 0)
                throw new ArgumentOutOfRangeException(nameof(request), "Extrusion depth must be a finite positive number.");
            if (!double.IsFinite(request.PlaneOffsetMm))
                throw new ArgumentOutOfRangeException(nameof(request), "Plane offset must be a finite number.");
            if (!Enum.IsDefined(request.Direction))
                throw new ArgumentOutOfRangeException(nameof(request), $"Invalid ExtrudeDirection '{request.Direction}'.");
            if (!Enum.IsDefined(request.ProfileSide))
                throw new ArgumentOutOfRangeException(nameof(request), $"Invalid SketchProfileSide '{request.ProfileSide}'.");

            // Pre-validate all segments before mutating document state
            for (int i = 0; i < request.Segments.Count; i++)
            {
                var seg = request.Segments[i] ?? throw new ArgumentException($"Sketch segment at index {i} cannot be null.", nameof(request));
                if (!double.IsFinite(seg.X1) || !double.IsFinite(seg.Y1) ||
                    !double.IsFinite(seg.X2) || !double.IsFinite(seg.Y2) ||
                    !double.IsFinite(seg.X3) || !double.IsFinite(seg.Y3) ||
                    !double.IsFinite(seg.RadiusMm))
                    throw new ArgumentOutOfRangeException(nameof(request), $"Sketch segment at index {i} contains non-finite coordinates or radius.");

                string kind = seg.Kind?.Trim() ?? string.Empty;
                if (kind.Equals("Line", StringComparison.OrdinalIgnoreCase))
                {
                    if (double.Hypot(seg.X2 - seg.X1, seg.Y2 - seg.Y1) < 1e-4)
                        throw new ArgumentException($"Line segment at index {i} has zero length.", nameof(request));
                }
                else if (kind.Equals("ArcCenter", StringComparison.OrdinalIgnoreCase))
                {
                    if (double.Hypot(seg.X2 - seg.X1, seg.Y2 - seg.Y1) < 1e-4 ||
                        double.Hypot(seg.X3 - seg.X1, seg.Y3 - seg.Y1) < 1e-4)
                        throw new ArgumentException($"ArcCenter segment at index {i} has zero radius.", nameof(request));
                }
                else if (kind.Equals("Arc3Pt", StringComparison.OrdinalIgnoreCase))
                {
                    if (double.Hypot(seg.X2 - seg.X1, seg.Y2 - seg.Y1) < 1e-4 ||
                        double.Hypot(seg.X3 - seg.X2, seg.Y3 - seg.Y2) < 1e-4)
                        throw new ArgumentException($"Arc3Pt segment at index {i} has coincident control points.", nameof(request));
                }
                else if (kind.Equals("Circle", StringComparison.OrdinalIgnoreCase))
                {
                    if (seg.RadiusMm <= 0)
                        throw new ArgumentOutOfRangeException(nameof(request), $"Circle segment at index {i} requires positive RadiusMm.");
                }
                else
                {
                    throw new ArgumentException($"Unsupported sketch segment kind '{seg.Kind}' at index {i}. Expected Line, ArcCenter, Arc3Pt, or Circle.", nameof(request));
                }
            }

            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "ExtrudeSketch", SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument, SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            ReferenceResolver.EnsureOrderedMode(doc);
            dynamic refPlane = ReferenceResolver.ResolveRefPlane(doc, request.Plane, request.PlaneOffsetMm);

            dynamic profileSet = doc.ProfileSets.Add();
            dynamic profile = profileSet.Profiles.Add(refPlane);

            var openCurves = new List<(object Obj, double Sx, double Sy, double Ex, double Ey, int StartKp, int EndKp)>();
            for (int i = 0; i < request.Segments.Count; i++)
            {
                var seg = request.Segments[i];
                string kind = seg.Kind.Trim();
                if (kind.Equals("Line", StringComparison.OrdinalIgnoreCase))
                {
                    dynamic line = profile.Lines2d.AddBy2Points(
                        SeConstants.MmToM(seg.X1), SeConstants.MmToM(seg.Y1),
                        SeConstants.MmToM(seg.X2), SeConstants.MmToM(seg.Y2));
                    openCurves.Add((line, seg.X1, seg.Y1, seg.X2, seg.Y2, SeConstants.IgLineStart, SeConstants.IgLineEnd));
                }
                else if (kind.Equals("ArcCenter", StringComparison.OrdinalIgnoreCase))
                {
                    dynamic arc = profile.Arcs2d.AddByCenterStartEnd(
                        SeConstants.MmToM(seg.X1), SeConstants.MmToM(seg.Y1),
                        SeConstants.MmToM(seg.X2), SeConstants.MmToM(seg.Y2),
                        SeConstants.MmToM(seg.X3), SeConstants.MmToM(seg.Y3));
                    openCurves.Add((arc, seg.X2, seg.Y2, seg.X3, seg.Y3, SeConstants.IgArcStart, SeConstants.IgArcEnd));
                }
                else if (kind.Equals("Arc3Pt", StringComparison.OrdinalIgnoreCase))
                {
                    dynamic arc = profile.Arcs2d.AddByStartAlongEnd(
                        SeConstants.MmToM(seg.X1), SeConstants.MmToM(seg.Y1),
                        SeConstants.MmToM(seg.X2), SeConstants.MmToM(seg.Y2),
                        SeConstants.MmToM(seg.X3), SeConstants.MmToM(seg.Y3));
                    openCurves.Add((arc, seg.X1, seg.Y1, seg.X3, seg.Y3, SeConstants.IgArcStart, SeConstants.IgArcEnd));
                }
                else
                {
                    profile.Circles2d.AddByCenterRadius(
                        SeConstants.MmToM(seg.X1), SeConstants.MmToM(seg.Y1),
                        SeConstants.MmToM(seg.RadiusMm));
                }
            }

            // Chain ALL coincident endpoints between open Line/Arc segments (handles 2-segment closed loops too)
            const double tolMm = 0.05;
            for (int i = 0; i < openCurves.Count; i++)
            {
                var a = openCurves[i];
                for (int j = i + 1; j < openCurves.Count; j++)
                {
                    var b = openCurves[j];
                    if (double.Hypot(a.Ex - b.Sx, a.Ey - b.Sy) < tolMm)
                        profile.Relations2d.AddKeypoint(a.Obj, a.EndKp, b.Obj, b.StartKp);
                    if (double.Hypot(a.Ex - b.Ex, a.Ey - b.Ey) < tolMm)
                        profile.Relations2d.AddKeypoint(a.Obj, a.EndKp, b.Obj, b.EndKp);
                    if (double.Hypot(a.Sx - b.Ex, a.Sy - b.Ey) < tolMm)
                        profile.Relations2d.AddKeypoint(a.Obj, a.StartKp, b.Obj, b.EndKp);
                    if (double.Hypot(a.Sx - b.Sx, a.Sy - b.Sy) < tolMm)
                        profile.Relations2d.AddKeypoint(a.Obj, a.StartKp, b.Obj, b.StartKp);
                }
            }

            int endStatus = (int)profile.End(SeConstants.IgProfileClosed);
            if (endStatus != 0)
                endStatus = (int)profile.End(SeConstants.IgProfileClosed | SeConstants.IgProfileAllowNested);
            if (endStatus != 0)
                throw new InvalidOperationException($"Composite sketch profile failed closed-profile validation (Profile.End status={endStatus}).");

            int? profileSideOverride = ResolveSketchProfileSide(request.Segments, request.IsCutout, request.ProfileSide);
            string featName = ExtrudeProfileInternal(doc, profile, request.DepthMm, request.Direction, request.IsCutout, profileSideOverride);
            try { profile.Visible = false; } catch (Exception ex) { _logger.LogDebug(ex, "Could not hide composite sketch profile."); }
            try { profileSet.Visible = false; } catch (Exception ex) { _logger.LogDebug(ex, "Could not hide composite sketch profileSet."); }
            ReferenceResolver.FitActiveView(doc);

            return new OperationResult(
                true,
                $"{(request.IsCutout ? "Cut" : "Extruded")} {request.Segments.Count}-segment composite sketch by {request.DepthMm:F2} mm ({request.Direction}, ProfileSide={request.ProfileSide}).",
                featName,
                new { SegmentCount = request.Segments.Count, request.DepthMm, Direction = request.Direction.ToString(), request.IsCutout, ProfileSide = request.ProfileSide.ToString() });
        }, ct);

    internal static int? ResolveSketchProfileSide(IReadOnlyList<SketchSegment2D> segments, bool isCutout, SketchProfileSide requestedSide)
    {
        if (requestedSide == SketchProfileSide.Left) return SeConstants.IgLeft;
        if (requestedSide == SketchProfileSide.Right) return SeConstants.IgRight;
        if (!isCutout) return null;

        double signedArea = ComputeClosedLoopSignedArea(segments);
        // Solid Edge ExtrudedCutouts.AddFinite interprets igLeft as interior for CCW loops (+area)
        // and igRight as interior for CW loops (-area).
        return signedArea < -1e-6 ? SeConstants.IgRight : SeConstants.IgLeft;
    }

    /// <summary>
    /// Computes the signed 2D area of the outer (largest |area|) closed chain of Line/Arc segments,
    /// including exact circular-segment curvature for ArcCenter and Arc3Pt curves and supporting multi-loop sketches.
    /// Positive = counter-clockwise (CCW), negative = clockwise (CW), 0 = circles-only or open/ambiguous.
    /// </summary>
    internal static double ComputeClosedLoopSignedArea(IReadOnlyList<SketchSegment2D> segments)
    {
        var edges = new List<(double Sx, double Sy, double Ex, double Ey, double ArcBulgeArea)>();
        foreach (var seg in segments)
        {
            string kind = seg.Kind?.Trim() ?? string.Empty;
            if (kind.Equals("Line", StringComparison.OrdinalIgnoreCase))
            {
                edges.Add((seg.X1, seg.Y1, seg.X2, seg.Y2, 0.0));
            }
            else if (kind.Equals("ArcCenter", StringComparison.OrdinalIgnoreCase))
            {
                // Solid Edge AddByCenterStartEnd sweeps CCW from (X2,Y2) to (X3,Y3) around center (X1,Y1)
                double cx = seg.X1, cy = seg.Y1;
                double r = 0.5 * (double.Hypot(seg.X2 - cx, seg.Y2 - cy) + double.Hypot(seg.X3 - cx, seg.Y3 - cy));
                double aStart = Math.Atan2(seg.Y2 - cy, seg.X2 - cx);
                double aEnd = Math.Atan2(seg.Y3 - cy, seg.X3 - cx);
                double dTheta = aEnd - aStart;
                if (dTheta <= 1e-9) dTheta += 2.0 * Math.PI;
                double bulge = 0.5 * r * r * (dTheta - Math.Sin(dTheta));
                edges.Add((seg.X2, seg.Y2, seg.X3, seg.Y3, bulge));
            }
            else if (kind.Equals("Arc3Pt", StringComparison.OrdinalIgnoreCase))
            {
                double bulge = ComputeArc3PtBulgeArea(seg.X1, seg.Y1, seg.X2, seg.Y2, seg.X3, seg.Y3);
                edges.Add((seg.X1, seg.Y1, seg.X3, seg.Y3, bulge));
            }
        }

        if (edges.Count < 2)
            return 0.0;

        const double tolMm = 0.05;
        var used = new bool[edges.Count];
        double bestSignedArea = 0.0;

        for (int start = 0; start < edges.Count; start++)
        {
            if (used[start]) continue;

            var vertices = new List<(double X, double Y)>
            {
                (edges[start].Sx, edges[start].Sy),
                (edges[start].Ex, edges[start].Ey)
            };
            double arcAreaSum = edges[start].ArcBulgeArea;
            used[start] = true;
            double curX = edges[start].Ex;
            double curY = edges[start].Ey;
            bool closed = false;

            while (true)
            {
                if (vertices.Count >= 3 && double.Hypot(curX - vertices[0].X, curY - vertices[0].Y) < tolMm)
                {
                    closed = true;
                    break;
                }

                int nextIdx = -1;
                bool reverse = false;
                for (int j = 0; j < edges.Count; j++)
                {
                    if (used[j]) continue;
                    if (double.Hypot(edges[j].Sx - curX, edges[j].Sy - curY) < tolMm)
                    {
                        nextIdx = j;
                        reverse = false;
                        break;
                    }
                    if (double.Hypot(edges[j].Ex - curX, edges[j].Ey - curY) < tolMm)
                    {
                        nextIdx = j;
                        reverse = true;
                        break;
                    }
                }
                if (nextIdx < 0)
                    break;

                used[nextIdx] = true;
                curX = reverse ? edges[nextIdx].Sx : edges[nextIdx].Ex;
                curY = reverse ? edges[nextIdx].Sy : edges[nextIdx].Ey;
                arcAreaSum += reverse ? -edges[nextIdx].ArcBulgeArea : edges[nextIdx].ArcBulgeArea;
                vertices.Add((curX, curY));
            }

            if (!closed && double.Hypot(curX - vertices[0].X, curY - vertices[0].Y) < tolMm)
                closed = true;
            if (!closed)
                continue;

            double twiceChordArea = 0.0;
            for (int i = 0; i < vertices.Count - 1; i++)
            {
                twiceChordArea += (vertices[i].X * vertices[i + 1].Y) - (vertices[i + 1].X * vertices[i].Y);
            }
            double loopArea = 0.5 * twiceChordArea + arcAreaSum;
            if (Math.Abs(loopArea) > Math.Abs(bestSignedArea))
                bestSignedArea = loopArea;
        }

        return bestSignedArea;
    }

    private static double ComputeArc3PtBulgeArea(double x1, double y1, double x2, double y2, double x3, double y3)
    {
        // Circumcenter of (x1,y1), (x2,y2), (x3,y3)
        double d = 2.0 * (x1 * (y2 - y3) + x2 * (y3 - y1) + x3 * (y1 - y2));
        if (Math.Abs(d) < 1e-9)
            return 0.0;

        double s1 = x1 * x1 + y1 * y1;
        double s2 = x2 * x2 + y2 * y2;
        double s3 = x3 * x3 + y3 * y3;
        double cx = (s1 * (y2 - y3) + s2 * (y3 - y1) + s3 * (y1 - y2)) / d;
        double cy = (s1 * (x3 - x2) + s2 * (x1 - x3) + s3 * (x2 - x1)) / d;
        double r = double.Hypot(x1 - cx, y1 - cy);

        double a1 = Math.Atan2(y1 - cy, x1 - cx);
        double a2 = Math.Atan2(y2 - cy, x2 - cx);
        double a3 = Math.Atan2(y3 - cy, x3 - cx);

        static double NormPos(double a) => ((a % (2.0 * Math.PI)) + 2.0 * Math.PI) % (2.0 * Math.PI);
        double ccw12 = NormPos(a2 - a1);
        double ccw13 = NormPos(a3 - a1);

        if (ccw12 < ccw13)
        {
            // Arc sweeps CCW from p1 through p2 to p3 (+bulge)
            return 0.5 * r * r * (ccw13 - Math.Sin(ccw13));
        }
        else
        {
            // Arc sweeps CW from p1 through p2 to p3 (-bulge)
            double cw13 = 2.0 * Math.PI - ccw13;
            return -0.5 * r * r * (cw13 - Math.Sin(cw13));
        }
    }

    // === G2: Per-Body / Per-Feature / Per-Face Visual Style Painting ===

    public Task<IReadOnlyList<FaceStyleInfo>> ListFaceStylesAsync(CancellationToken ct = default) =>
        _session.RunOnStaAsync<IReadOnlyList<FaceStyleInfo>>(() =>
        {
            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "ListFaceStyles", SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument, SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            dynamic styles = doc.FaceStyles;
            int count = (int)styles.Count;
            var list = new List<FaceStyleInfo>(count);

            for (int i = 1; i <= count; i++)
            {
                dynamic st = styles.Item(i);
                string name;
                try { name = ComInterop.SanitizeBstr((string)st.StyleName); }
                catch (Exception ex)
                {
                    _logger.LogDebug(ex, "Could not read StyleName for FaceStyle #{Index}.", i);
                    name = ComInterop.TryGetName(st, $"Style_{i}");
                }
                float r = 0, g = 0, b = 0;
                try { st.GetDiffuse(ref r, ref g, ref b); }
                catch (Exception ex) { _logger.LogDebug(ex, "Could not read diffuse RGB for style #{Index}.", i); }
                list.Add(new FaceStyleInfo(i, name, Math.Round(r, 3), Math.Round(g, 3), Math.Round(b, 3)));
            }
            return list;
        }, ct);

    public Task<OperationResult> SetFaceStyleAsync(FaceStyleRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            ArgumentNullException.ThrowIfNull(request);
            if (string.IsNullOrWhiteSpace(request.StyleName))
                throw new ArgumentException("StyleName cannot be empty.", nameof(request));
            if (!Enum.IsDefined(request.Target))
                throw new ArgumentOutOfRangeException(nameof(request), $"Unsupported FaceStyleTarget '{request.Target}'.");

            bool hasAnyRgb = request.Red.HasValue || request.Green.HasValue || request.Blue.HasValue;
            bool hasAllRgb = request.Red.HasValue && request.Green.HasValue && request.Blue.HasValue;
            if (hasAnyRgb && !hasAllRgb)
                throw new ArgumentException("Red, Green, and Blue must all be specified together when providing custom RGB values.", nameof(request));
            if (hasAllRgb)
            {
                ValidateRgbChannel(request.Red!.Value, nameof(request.Red));
                ValidateRgbChannel(request.Green!.Value, nameof(request.Green));
                ValidateRgbChannel(request.Blue!.Value, nameof(request.Blue));
            }

            if (request.Target == FaceStyleTarget.Feature && string.IsNullOrWhiteSpace(request.FeatureName))
                throw new ArgumentException("FeatureName is required when Target is Feature.", nameof(request));
            if (request.Target == FaceStyleTarget.Faces && (request.FaceIndices is null || request.FaceIndices.Count == 0))
                throw new ArgumentException("FaceIndices is required when Target is Faces.", nameof(request));

            dynamic doc = GetActiveDoc();
            ReferenceResolver.RequireDocumentType(doc, "SetFaceStyle", SeConstants.IgPartDocument, SeConstants.IgSyncPartDocument, SeConstants.IgSheetMetalDocument, SeConstants.IgSyncSheetMetalDocument);
            dynamic model = ReferenceResolver.GetPrimaryModel(doc, requireBody: true);
            dynamic body = model.Body;

            // Validate target existence before mutating doc.FaceStyles
            dynamic? targetFeature = null;
            dynamic? allFaces = null;
            if (request.Target == FaceStyleTarget.Feature)
            {
                targetFeature = FindFeatureByName(model, request.FeatureName!);
                if (targetFeature is null)
                    throw new InvalidOperationException($"Feature '{request.FeatureName}' not found in active model.");
            }
            else if (request.Target == FaceStyleTarget.Faces)
            {
                allFaces = body.Faces(SeConstants.IgQueryAll);
                int totalFaces = (int)allFaces.Count;
                foreach (int idx in request.FaceIndices!)
                {
                    if (idx < 1 || idx > totalFaces)
                        throw new ArgumentOutOfRangeException(nameof(request), $"Face index {idx} is out of range (1..{totalFaces}).");
                }
            }

            dynamic style = ResolveOrCreateFaceStyle(doc, request, hasAllRgb);
            int appliedCount = 0;

            switch (request.Target)
            {
                case FaceStyleTarget.Body:
                    body.Style = style;
                    appliedCount = 1;
                    break;

                case FaceStyleTarget.Feature:
                    try
                    {
                        targetFeature!.SetStyle(style);
                        appliedCount = 1;
                    }
                    catch (Exception ex)
                    {
                        _logger.LogDebug(ex, "Feature.SetStyle failed for '{Feature}'; falling back to feature faces.", request.FeatureName);
                        dynamic fFaces = targetFeature!.Faces(SeConstants.IgQueryAll);
                        int fc = (int)fFaces.Count;
                        for (int i = 1; i <= fc; i++)
                        {
                            dynamic f = fFaces.Item(i);
                            f.Style = style;
                            appliedCount++;
                        }
                    }
                    if (appliedCount == 0)
                        throw new InvalidOperationException($"Feature '{request.FeatureName}' had no paintable faces (it may be suppressed or consumed).");
                    break;

                case FaceStyleTarget.Faces:
                    foreach (int idx in request.FaceIndices!)
                    {
                        dynamic f = allFaces!.Item(idx);
                        f.Style = style;
                        appliedCount++;
                    }
                    break;
            }

            try { doc.Application.DoIdle(); }
            catch (Exception ex) { _logger.LogDebug(ex, "doc.Application.DoIdle() threw after SetFaceStyle."); }
            return new OperationResult(
                true,
                $"Applied face style '{request.StyleName.Trim()}' to {request.Target} ({appliedCount} target(s)).",
                request.FeatureName,
                new { StyleName = request.StyleName.Trim(), Target = request.Target.ToString(), AppliedCount = appliedCount });
        }, ct);

    private static void ValidateRgbChannel(double value, string channelName)
    {
        if (!double.IsFinite(value) || value < 0.0 || value > 1.0)
            throw new ArgumentOutOfRangeException(channelName, $"RGB channel {channelName} must be a finite number in [0.0, 1.0] (got {value}).");
    }

    private dynamic ResolveOrCreateFaceStyle(dynamic doc, FaceStyleRequest request, bool hasAllRgb)
    {
        dynamic styles = doc.FaceStyles;
        int count = (int)styles.Count;
        string wanted = request.StyleName.Trim();

        for (int i = 1; i <= count; i++)
        {
            dynamic st = styles.Item(i);
            string name;
            try { name = ComInterop.SanitizeBstr((string)st.StyleName); }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Could not read StyleName for FaceStyle #{Index}.", i);
                continue;
            }
            if (name.Equals(wanted, StringComparison.OrdinalIgnoreCase))
            {
                if (hasAllRgb)
                    ApplyRgbToStyle(st, request.Red!.Value, request.Green!.Value, request.Blue!.Value);
                return st;
            }
        }

        if (hasAllRgb)
        {
            dynamic created = styles.Add(wanted, "");
            ApplyRgbToStyle(created, request.Red!.Value, request.Green!.Value, request.Blue!.Value);
            return created;
        }

        throw new InvalidOperationException($"Face style '{wanted}' not found in document. Call cad_list_face_styles to see available styles, or supply Red/Green/Blue (0..1) to create a custom style.");
    }

    private void ApplyRgbToStyle(dynamic style, double red, double green, double blue)
    {
        float r = (float)red;
        float g = (float)green;
        float b = (float)blue;
        style.SetDiffuse(r, g, b);
        try { style.SetAmbient(r * 0.65f, g * 0.65f, b * 0.65f); }
        catch (Exception ex) { _logger.LogDebug(ex, "FaceStyle.SetAmbient not supported on this style."); }
    }

    private static dynamic? FindFeatureByName(dynamic model, string featureName)
    {
        dynamic features = model.Features;
        int count = (int)features.Count;
        string wanted = featureName.Trim();
        for (int i = 1; i <= count; i++)
        {
            dynamic f = features.Item(i);
            string name = ComInterop.TryGetName(f, string.Empty);
            if (name.Equals(wanted, StringComparison.OrdinalIgnoreCase))
                return f;
        }
        return null;
    }
}
