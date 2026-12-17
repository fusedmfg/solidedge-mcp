using CadMcp.Core.Models;

namespace CadMcp.SolidEdge;

public sealed partial class SolidEdgeBackend
{
    // === P0: TOPOLOGY QUERY & SELECTIVE EDGE FINISHING ===

    public Task<IReadOnlyList<FaceTopologyInfo>> QueryFacesAsync(string? geometryFilter = null, CancellationToken ct = default) =>
        _session.RunOnStaAsync<IReadOnlyList<FaceTopologyInfo>>(() =>
        {
            dynamic doc = GetActivePartDoc();
            if ((int)doc.Models.Count == 0) return [];

            dynamic faces = doc.Models.Item(1).Body.Faces(SeConstants.IgQueryAll);
            int count = (int)faces.Count;
            var results = new List<FaceTopologyInfo>(count);

            for (int i = 1; i <= count; i++)
            {
                dynamic face = faces.Item(i);
                string form = DescribeGeometryForm(Convert.ToInt32(face.GeometryForm));
                if (!string.IsNullOrWhiteSpace(geometryFilter) &&
                    !form.Contains(geometryFilter, StringComparison.OrdinalIgnoreCase))
                    continue;

                double areaMm2 = Math.Round(Convert.ToDouble(face.Area) * 1e6, 4);
                Array minPt = Array.CreateInstance(typeof(double), 3);
                Array maxPt = Array.CreateInstance(typeof(double), 3);
                face.GetRange(ref minPt, ref maxPt);

                var min = ToPoint3DMm(minPt);
                var max = ToPoint3DMm(maxPt);
                var center = new Point3D(
                    Math.Round((min.X + max.X) / 2.0, 4),
                    Math.Round((min.Y + max.Y) / 2.0, 4),
                    Math.Round((min.Z + max.Z) / 2.0, 4));

                results.Add(new FaceTopologyInfo(i, form, areaMm2, min, max, center));
            }
            return results;
        }, ct);

    public Task<IReadOnlyList<EdgeTopologyInfo>> QueryEdgesAsync(
        string? geometryFilter = null,
        double? minLengthMm = null,
        double? maxLengthMm = null,
        CancellationToken ct = default) =>
        _session.RunOnStaAsync<IReadOnlyList<EdgeTopologyInfo>>(() =>
        {
            dynamic doc = GetActivePartDoc();
            if ((int)doc.Models.Count == 0) return [];

            dynamic edges = doc.Models.Item(1).Body.Edges(SeConstants.IgQueryAll);
            int count = (int)edges.Count;
            var results = new List<EdgeTopologyInfo>(count);

            for (int i = 1; i <= count; i++)
            {
                dynamic edge = edges.Item(i);
                string form = DescribeGeometryForm(Convert.ToInt32(edge.GeometryForm));
                if (!string.IsNullOrWhiteSpace(geometryFilter) &&
                    !form.Contains(geometryFilter, StringComparison.OrdinalIgnoreCase))
                    continue;

                Array startPt = Array.CreateInstance(typeof(double), 3);
                Array endPt = Array.CreateInstance(typeof(double), 3);
                edge.GetEndPoints(ref startPt, ref endPt);

                var start = ToPoint3DMm(startPt);
                var end = ToPoint3DMm(endPt);

                Array minPt = Array.CreateInstance(typeof(double), 3);
                Array maxPt = Array.CreateInstance(typeof(double), 3);
                edge.GetRange(ref minPt, ref maxPt);
                var min = ToPoint3DMm(minPt);
                var max = ToPoint3DMm(maxPt);

                double chord = Math.Sqrt(
                    Math.Pow(end.X - start.X, 2) +
                    Math.Pow(end.Y - start.Y, 2) +
                    Math.Pow(end.Z - start.Z, 2));
                // For closed circular edges, chord is 0 -> approximate circumference from range diagonal
                double approxLen = chord > 1e-4
                    ? Math.Round(chord, 4)
                    : Math.Round(Math.PI * Math.Max(max.X - min.X, Math.Max(max.Y - min.Y, max.Z - min.Z)), 4);

                if (minLengthMm.HasValue && approxLen < minLengthMm.Value) continue;
                if (maxLengthMm.HasValue && approxLen > maxLengthMm.Value) continue;

                var mid = new Point3D(
                    Math.Round((min.X + max.X) / 2.0, 4),
                    Math.Round((min.Y + max.Y) / 2.0, 4),
                    Math.Round((min.Z + max.Z) / 2.0, 4));

                results.Add(new EdgeTopologyInfo(i, form, approxLen, start, end, mid));
            }
            return results;
        }, ct);

    public Task<OperationResult> FilletEdgesAsync(IReadOnlyList<int> edgeIndices, double radiusMm, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (edgeIndices.Count == 0) throw new ArgumentException("At least one edge index is required.");
            dynamic doc = GetActivePartDoc();
            dynamic model = doc.Models.Item(1);
            dynamic allEdges = model.Body.Edges(SeConstants.IgQueryAll);

            var selected = new object[edgeIndices.Count];
            var radii = new double[edgeIndices.Count];
            double r = SeConstants.MmToM(radiusMm);
            for (int i = 0; i < edgeIndices.Count; i++)
            {
                selected[i] = allEdges.Item(edgeIndices[i]);
                radii[i] = r;
            }

            dynamic round = model.Rounds.Add(selected.Length, selected, radii);
            return new OperationResult(true, $"Applied R{radiusMm:F2} mm fillet to {selected.Length} selected edges.", TryGetName(round, "Round"));
        }, ct);

    public Task<OperationResult> ChamferEdgesAsync(IReadOnlyList<int> edgeIndices, double setbackMm, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (edgeIndices.Count == 0) throw new ArgumentException("At least one edge index is required.");
            dynamic doc = GetActivePartDoc();
            dynamic model = doc.Models.Item(1);
            dynamic allEdges = model.Body.Edges(SeConstants.IgQueryAll);

            var selected = new object[edgeIndices.Count];
            for (int i = 0; i < edgeIndices.Count; i++)
                selected[i] = allEdges.Item(edgeIndices[i]);

            dynamic chamfer = model.Chamfers.AddEqualSetback(selected.Length, selected, SeConstants.MmToM(setbackMm));
            return new OperationResult(true, $"Applied {setbackMm:F2} mm chamfer to {selected.Length} selected edges.", TryGetName(chamfer, "Chamfer"));
        }, ct);

    // === P0: RICH SKETCH PRIMITIVES (OBROUND SLOTS & B-SPLINES) ===

    public Task<OperationResult> ExtrudeSlotAsync(ExtrudeSlotRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActivePartDoc();
            EnsureOrderedMode(doc);

            double dx = request.EndCenterMm.X - request.StartCenterMm.X;
            double dy = request.EndCenterMm.Y - request.StartCenterMm.Y;
            double len = double.Hypot(dx, dy);
            if (len < 1e-4) throw new ArgumentException("Slot start and end centers must be distinct.");

            double r = request.SlotWidthMm / 2.0;
            // Unit perpendicular vector
            double nx = -dy / len;
            double ny = dx / len;

            // Build exact obround (2 parallel lines + 2 semicircular arcs approximated smoothly or via Arcs2d)
            var p1a = new Point2D(request.StartCenterMm.X + nx * r, request.StartCenterMm.Y + ny * r);
            var p2a = new Point2D(request.EndCenterMm.X + nx * r, request.EndCenterMm.Y + ny * r);
            var p2b = new Point2D(request.EndCenterMm.X - nx * r, request.EndCenterMm.Y - ny * r);
            var p1b = new Point2D(request.StartCenterMm.X - nx * r, request.StartCenterMm.Y - ny * r);

            dynamic refPlane = ResolveRefPlane(doc, request.Plane, request.PlaneOffsetMm);
            dynamic profile = doc.ProfileSets.Add().Profiles.Add(refPlane);

            object l1 = profile.Lines2d.AddBy2Points(SeConstants.MmToM(p1a.X), SeConstants.MmToM(p1a.Y), SeConstants.MmToM(p2a.X), SeConstants.MmToM(p2a.Y));
            object a1 = profile.Arcs2d.AddByCenterStartEnd(
                SeConstants.MmToM(request.EndCenterMm.X), SeConstants.MmToM(request.EndCenterMm.Y),
                SeConstants.MmToM(p2b.X), SeConstants.MmToM(p2b.Y),
                SeConstants.MmToM(p2a.X), SeConstants.MmToM(p2a.Y));
            object l2 = profile.Lines2d.AddBy2Points(SeConstants.MmToM(p2b.X), SeConstants.MmToM(p2b.Y), SeConstants.MmToM(p1b.X), SeConstants.MmToM(p1b.Y));
            object a2 = profile.Arcs2d.AddByCenterStartEnd(
                SeConstants.MmToM(request.StartCenterMm.X), SeConstants.MmToM(request.StartCenterMm.Y),
                SeConstants.MmToM(p1a.X), SeConstants.MmToM(p1a.Y),
                SeConstants.MmToM(p1b.X), SeConstants.MmToM(p1b.Y));

            dynamic rels = profile.Relations2d;
            rels.AddKeypoint(l1, SeConstants.IgLineEnd, a1, SeConstants.IgArcEnd, true);
            rels.AddKeypoint(a1, SeConstants.IgArcStart, l2, SeConstants.IgLineStart, true);
            rels.AddKeypoint(l2, SeConstants.IgLineEnd, a2, SeConstants.IgArcEnd, true);
            rels.AddKeypoint(a2, SeConstants.IgArcStart, l1, SeConstants.IgLineStart, true);

            int status = (int)profile.End(SeConstants.IgProfileClosed);
            if (status != 0) throw new InvalidOperationException($"Slot profile validation failed (code {status}).");

            string featName = ExtrudeProfileInternal(doc, profile, request.DepthMm, request.Direction, request.IsCutout);
            profile.Visible = false;
            FitActiveView(doc);
            return new OperationResult(true, $"Created {request.SlotWidthMm:F2} mm × {len + request.SlotWidthMm:F2} mm obround slot {(request.IsCutout ? "cutout" : "protrusion")}.", featName);
        }, ct);

    public Task<OperationResult> ExtrudeSplineAsync(ExtrudeSplineRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (request.FitPointsMm.Count < 4)
                throw new ArgumentException("Closed B-spline requires at least 4 fit points.");

            dynamic doc = GetActivePartDoc();
            EnsureOrderedMode(doc);

            dynamic refPlane = ResolveRefPlane(doc, request.Plane, request.PlaneOffsetMm);
            dynamic profile = doc.ProfileSets.Add().Profiles.Add(refPlane);

            // Close the spline cleanly by repeating the first point at the end
            var closed = new List<Point2D>(request.FitPointsMm);
            if (double.Hypot(closed[^1].X - closed[0].X, closed[^1].Y - closed[0].Y) > 1e-4)
                closed.Add(closed[0]);

            double[] coords = new double[closed.Count * 2];
            for (int i = 0; i < closed.Count; i++)
            {
                coords[i * 2] = SeConstants.MmToM(closed[i].X);
                coords[i * 2 + 1] = SeConstants.MmToM(closed[i].Y);
            }
            Array coordArr = coords;
            profile.BSplineCurves2d.AddByPoints(Math.Clamp(request.Order, 3, 6), closed.Count, ref coordArr);

            int status = (int)profile.End(SeConstants.IgProfileClosed);
            if (status != 0) throw new InvalidOperationException($"Spline profile validation failed (code {status}).");

            string featName = ExtrudeProfileInternal(doc, profile, request.DepthMm, request.Direction, request.IsCutout);
            profile.Visible = false;
            FitActiveView(doc);
            return new OperationResult(true, $"Extruded closed B-spline ({request.FitPointsMm.Count} fit points) by {request.DepthMm:F2} mm.", featName);
        }, ct);

    // === P0: PATTERNS & MIRROR ===

    public Task<OperationResult> CircularPatternAsync(CircularPatternRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActivePartDoc();
            dynamic model = doc.Models.Item(1);
            var featArray = ToDispatchArray((object[])ResolveFeaturesByName(model, request.FeatureNames));

            dynamic refPlane = ResolveRefPlane(doc, request.Plane, 0);
            dynamic patProfile = doc.ProfileSets.Add().Profiles.Add(refPlane);
            var center = request.AxisCenterMm ?? new Point2D(0, 0);
            double cx = SeConstants.MmToM(center.X);
            double cy = SeConstants.MmToM(center.Y);
            double r = SeConstants.MmToM(15.0);
            double angleStepRad = SeConstants.DegToRad(request.TotalAngleDeg / Math.Max(1, request.Count));

            if (Math.Abs(request.TotalAngleDeg - 360.0) < 1e-3)
                patProfile.CircularPatterns2d.AddByCircle(cx, cy, cx + r, cy, 1, SeConstants.SePatternFitOffset, request.Count, angleStepRad);
            else
                patProfile.CircularPatterns2d.AddByArc(cx, cy, cx + r, cy, SeConstants.DegToRad(request.TotalAngleDeg), 1, SeConstants.SePatternFitOffset, request.Count, angleStepRad);
            patProfile.End(0);

            dynamic pat = InvokeComByRef((object)model.Patterns, "Add", new[] { 1 },
                featArray.Length, featArray, (object)patProfile, SeConstants.SeFastPattern)!;
            patProfile.Visible = false;
            return new OperationResult(true, $"Created {request.Count}x circular pattern ({request.TotalAngleDeg:F1}°).", TryGetName(pat, "CircularPattern"));
        }, ct);

    public Task<OperationResult> LinearPatternAsync(LinearPatternRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActivePartDoc();
            dynamic model = doc.Models.Item(1);
            var featArray = ToDispatchArray((object[])ResolveFeaturesByName(model, request.FeatureNames));

            dynamic refPlane = ResolveRefPlane(doc, request.Plane, 0);
            dynamic patProfile = doc.ProfileSets.Add().Profiles.Add(refPlane);
            double spX = SeConstants.MmToM(request.SpacingXMm);
            double spY = SeConstants.MmToM(request.SpacingYMm);
            double w = spX * Math.Max(1, request.CountX - 1);
            double h = spY * Math.Max(1, request.CountY - 1);
            patProfile.RectangularPatterns2d.Add(0.0, 0.0, w, h, 0.0, SeConstants.SePatternFixedOffset, request.CountX, request.CountY, spX, spY);
            patProfile.End(0);

            dynamic pat = InvokeComByRef((object)model.Patterns, "Add", new[] { 1 },
                featArray.Length, featArray, (object)patProfile, SeConstants.SeFastPattern)!;
            patProfile.Visible = false;
            return new OperationResult(true, $"Created {request.CountX}x{request.CountY} linear pattern ({request.SpacingXMm}x{request.SpacingYMm} mm).", TryGetName(pat, "LinearPattern"));
        }, ct);

    public Task<OperationResult> MirrorFeaturesAsync(MirrorFeaturesRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActivePartDoc();
            dynamic model = doc.Models.Item(1);
            Array featArray = ResolveFeaturesByName(model, request.FeatureNames);
            dynamic mirrorPlane = ResolveRefPlane(doc, request.MirrorPlane, request.PlaneOffsetMm);

            bool mirrorOpt = false;
            dynamic mirror = model.MirrorCopies.Add(mirrorPlane, featArray.Length, featArray);
            _ = mirrorOpt;
            return new OperationResult(true, $"Mirrored {featArray.Length} feature(s) across {request.MirrorPlane}.", TryGetName(mirror, "MirrorCopy"));
        }, ct);

    // === P1: LOFT, SWEEP, SHELL, DRAFT, RIB, DATUM PLANES ===

    public Task<OperationResult> LoftProfilesAsync(LoftRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (request.Sections.Count < 2)
                throw new ArgumentException("Loft requires at least 2 cross-sections.");

            dynamic doc = GetActivePartDoc();
            EnsureOrderedMode(doc);

            var sections = new object[request.Sections.Count];
            var sectionTypes = new object[request.Sections.Count];
            var origins = new object[request.Sections.Count];
            var segMaps = new object[request.Sections.Count];

            for (int i = 0; i < request.Sections.Count; i++)
            {
                var s = request.Sections[i];
                dynamic rp = ResolveRefPlane(doc, request.BasePlane, s.PlaneOffsetMm);
                dynamic prof = doc.ProfileSets.Add().Profiles.Add(rp);

                double origX = 0, origY = 0;
                if (s.ShapeType.Equals("Circle", StringComparison.OrdinalIgnoreCase))
                {
                    double dia = s.DiameterMm ?? throw new ArgumentException("Circle loft section requires DiameterMm.");
                    double rMm = dia / 2.0;
                    prof.Circles2d.AddByCenterRadius(SeConstants.MmToM(s.CenterXMm), SeConstants.MmToM(s.CenterYMm), SeConstants.MmToM(rMm));
                    origX = SeConstants.MmToM(s.CenterXMm + rMm);
                    origY = SeConstants.MmToM(s.CenterYMm);
                }
                else if (s.ShapeType.Equals("Rectangle", StringComparison.OrdinalIgnoreCase))
                {
                    double hw = (s.WidthMm ?? throw new ArgumentException("Rectangle loft section requires WidthMm.")) / 2.0;
                    double hd = (s.DepthMm ?? throw new ArgumentException("Rectangle loft section requires DepthMm.")) / 2.0;
                    DrawClosedPolygon(prof, new Point2D[]
                    {
                        new(s.CenterXMm - hw, s.CenterYMm - hd),
                        new(s.CenterXMm + hw, s.CenterYMm - hd),
                        new(s.CenterXMm + hw, s.CenterYMm + hd),
                        new(s.CenterXMm - hw, s.CenterYMm + hd)
                    });
                    origX = SeConstants.MmToM(s.CenterXMm + hw);
                    origY = SeConstants.MmToM(s.CenterYMm - hd);
                }
                else if (s.PolygonPointsMm is { Count: >= 3 })
                {
                    DrawClosedPolygon(prof, s.PolygonPointsMm);
                    origX = SeConstants.MmToM(s.PolygonPointsMm[0].X);
                    origY = SeConstants.MmToM(s.PolygonPointsMm[0].Y);
                }
                else
                {
                    throw new ArgumentException($"Unsupported loft section ShapeType '{s.ShapeType}'.");
                }

                int status = (int)prof.End(SeConstants.IgProfileClosed);
                if (status != 0) throw new InvalidOperationException($"Loft section #{i + 1} profile validation failed (code {status}).");
                prof.Visible = false;
                sections[i] = prof;
                sectionTypes[i] = SeConstants.IgProfileBasedCrossSection;
                origins[i] = new double[] { origX, origY };
                segMaps[i] = 0;
            }

            string featName;
            if ((int)doc.Models.Count == 0)
            {
                dynamic model = InvokeCom((object)doc.Models, "AddLoftedProtrusion",
                    sections.Length, sections, sectionTypes, origins, segMaps,
                    SeConstants.IgRight,
                    SeConstants.IgNone, 0.0, NullDispatch,
                    SeConstants.IgNone, 0.0, NullDispatch,
                    SeConstants.IgNone, 0.0,
                    SeConstants.IgNone, 0.0)!;
                featName = TryGetName(model, "LoftedProtrusion");
            }
            else
            {
                dynamic model = doc.Models.Item(1);
                dynamic feat = InvokeCom((object)model.LoftedProtrusions, "Add",
                    sections.Length, sections, sectionTypes, origins, segMaps,
                    SeConstants.IgRight,
                    SeConstants.IgNone, 0.0, NullDispatch,
                    SeConstants.IgNone, 0.0, NullDispatch,
                    SeConstants.IgNone, 0.0,
                    SeConstants.IgNone, 0.0)!;
                featName = TryGetName(feat, "LoftedProtrusion");
            }

            FitActiveView(doc);
            return new OperationResult(true, $"Created {request.Sections.Count}-section loft.", featName);
        }, ct);

    public Task<OperationResult> SweepProfileAsync(SweepProfileRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (request.PathPointsMm.Count < 2)
                throw new ArgumentException("Sweep path requires at least 2 points.");

            dynamic doc = GetActivePartDoc();
            EnsureOrderedMode(doc);

            // 1. Create path profile on PathPlane
            dynamic pathRefPlane = ResolveRefPlane(doc, request.PathPlane, 0);
            dynamic pathProf = doc.ProfileSets.Add().Profiles.Add(pathRefPlane);
            var pathLines = new List<object>(request.PathPointsMm.Count - 1);
            for (int i = 0; i < request.PathPointsMm.Count - 1; i++)
            {
                var p1 = request.PathPointsMm[i];
                var p2 = request.PathPointsMm[i + 1];
                pathLines.Add(pathProf.Lines2d.AddBy2Points(SeConstants.MmToM(p1.X), SeConstants.MmToM(p1.Y), SeConstants.MmToM(p2.X), SeConstants.MmToM(p2.Y)));
            }
            for (int i = 0; i < pathLines.Count - 1; i++)
                pathProf.Relations2d.AddKeypoint(pathLines[i], SeConstants.IgLineEnd, pathLines[i + 1], SeConstants.IgLineStart, true);
            pathProf.End(0); // Open path

            // 2. Create circular cross-section normal to first path segment
            double dx0 = request.PathPointsMm[1].X - request.PathPointsMm[0].X;
            double dy0 = request.PathPointsMm[1].Y - request.PathPointsMm[0].Y;
            StandardPlane secPlane = request.PathPlane switch
            {
                StandardPlane.TopXY => Math.Abs(dx0) >= Math.Abs(dy0) ? StandardPlane.RightYZ : StandardPlane.FrontXZ,
                StandardPlane.FrontXZ => Math.Abs(dx0) >= Math.Abs(dy0) ? StandardPlane.RightYZ : StandardPlane.TopXY,
                _ => Math.Abs(dx0) >= Math.Abs(dy0) ? StandardPlane.FrontXZ : StandardPlane.TopXY
            };
            double planeOffset = Math.Abs(dx0) >= Math.Abs(dy0) ? request.PathPointsMm[0].X : request.PathPointsMm[0].Y;
            dynamic secRefPlane = ResolveRefPlane(doc, secPlane, planeOffset);
            dynamic secProf = doc.ProfileSets.Add().Profiles.Add(secRefPlane);
            double secRadiusM = SeConstants.MmToM(request.SectionDiameterMm / 2.0);
            double secCenterYM = SeConstants.MmToM(Math.Abs(dx0) >= Math.Abs(dy0) ? request.PathPointsMm[0].Y : request.PathPointsMm[0].X);
            secProf.Circles2d.AddByCenterRadius(0, secCenterYM, secRadiusM);
            secProf.End(SeConstants.IgProfileClosed);

            object[] traceCurves = [pathProf];
            object[] traceTypes = [SeConstants.IgProfileBasedCrossSection];
            object[] crossSections = [secProf];
            object[] crossTypes = [SeConstants.IgProfileBasedCrossSection];
            object[] origins = [new double[] { secRadiusM, secCenterYM }];
            object[] segMaps = [0];

            string featName;
            if ((int)doc.Models.Count == 0)
            {
                if (request.IsCutout)
                    throw new InvalidOperationException("Cannot create a swept cutout on an empty part.");
                dynamic model = InvokeCom((object)doc.Models, "AddSweptProtrusion",
                    1, traceCurves, traceTypes, 1, crossSections, crossTypes, origins, segMaps,
                    SeConstants.IgRight, SeConstants.IgNone, 0.0, NullDispatch, SeConstants.IgNone, 0.0, NullDispatch)!;
                featName = TryGetName(model, "SweptProtrusion");
            }
            else
            {
                dynamic mdl = doc.Models.Item(1);
                object targetColl = request.IsCutout ? (object)mdl.SweptCutouts : (object)mdl.SweptProtrusions;
                dynamic feat = InvokeCom(targetColl, "Add",
                    1, traceCurves, traceTypes, 1, crossSections, crossTypes, origins, segMaps,
                    SeConstants.IgRight, SeConstants.IgNone, 0.0, NullDispatch, SeConstants.IgNone, 0.0, NullDispatch)!;
                featName = TryGetName(feat, "SweptFeature");
            }

            pathProf.Visible = false;
            secProf.Visible = false;
            FitActiveView(doc);
            return new OperationResult(true, $"Swept Ø{request.SectionDiameterMm:F2} mm section along {request.PathPointsMm.Count}-point path.", featName);
        }, ct);

    public Task<OperationResult> ShellBodyAsync(double wallThicknessMm, IReadOnlyList<int>? openFaceIndices = null, bool outward = false, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActivePartDoc();
            dynamic model = doc.Models.Item(1);
            dynamic allFaces = model.Body.Faces(SeConstants.IgQueryAll);

            int side = outward ? SeConstants.IgOutside : SeConstants.IgInside;
            dynamic thinWall;
            if (openFaceIndices is { Count: > 0 })
            {
                var openArr = new object[openFaceIndices.Count];
                for (int i = 0; i < openFaceIndices.Count; i++)
                    openArr[i] = allFaces.Item(openFaceIndices[i]);
                thinWall = model.Thinwalls.Add(side, SeConstants.MmToM(wallThicknessMm), openArr);
            }
            else
            {
                thinWall = model.Thinwalls.Add(side, SeConstants.MmToM(wallThicknessMm));
            }
            return new OperationResult(true, $"Shelled body to {wallThicknessMm:F2} mm wall thickness ({openFaceIndices?.Count ?? 0} open face(s)).", TryGetName(thinWall, "ThinWall"));
        }, ct);

    public Task<OperationResult> AddDraftAsync(StandardPlane draftPlane, IReadOnlyList<int> faceIndices, double angleDegrees, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (faceIndices.Count == 0) throw new ArgumentException("At least one face index is required for draft.");
            dynamic doc = GetActivePartDoc();
            dynamic model = doc.Models.Item(1);
            dynamic allFaces = model.Body.Faces(SeConstants.IgQueryAll);
            dynamic plane = ResolveRefPlane(doc, draftPlane, 0);

            var faceArr = new object[faceIndices.Count];
            var angleArr = new double[faceIndices.Count];
            double rad = SeConstants.DegToRad(angleDegrees);
            for (int i = 0; i < faceIndices.Count; i++)
            {
                faceArr[i] = allFaces.Item(faceIndices[i]);
                angleArr[i] = rad;
            }

            dynamic draft = model.Drafts.Add(plane, faceArr.Length, faceArr, angleArr, SeConstants.IgInside);
            return new OperationResult(true, $"Applied {angleDegrees:F2}° draft to {faceArr.Length} face(s).", TryGetName(draft, "Draft"));
        }, ct);

    public Task<OperationResult> AddRibAsync(RibRequest request, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            if (request.PathPointsMm.Count < 2) throw new ArgumentException("Rib requires at least 2 path points.");
            dynamic doc = GetActivePartDoc();
            dynamic model = doc.Models.Item(1);

            dynamic refPlane = ResolveRefPlane(doc, request.Plane, request.PlaneOffsetMm);
            dynamic profile = doc.ProfileSets.Add().Profiles.Add(refPlane);
            for (int i = 0; i < request.PathPointsMm.Count - 1; i++)
            {
                var p1 = request.PathPointsMm[i];
                var p2 = request.PathPointsMm[i + 1];
                profile.Lines2d.AddBy2Points(SeConstants.MmToM(p1.X), SeConstants.MmToM(p1.Y), SeConstants.MmToM(p2.X), SeConstants.MmToM(p2.Y));
            }
            profile.End(0);

            var profiles = ToDispatchArray((object)profile);
            dynamic web = request.FiniteDepthMm.HasValue
                ? InvokeComByRef((object)model.WebNetworks, "Add", [1],
                    1, profiles, SeConstants.MmToM(request.ThicknessMm),
                    SeConstants.SeWebNormal, SeConstants.SeWebExtendFinite, SeConstants.SeWebProfileExtend, SeConstants.MmToM(request.FiniteDepthMm.Value))!
                : InvokeComByRef((object)model.WebNetworks, "Add", [1],
                    1, profiles, SeConstants.MmToM(request.ThicknessMm),
                    SeConstants.SeWebNormal, SeConstants.SeWebExtendToNext, SeConstants.SeWebProfileExtend)!;
            profile.Visible = false;
            return new OperationResult(true, $"Added {request.ThicknessMm:F2} mm structural rib.", TryGetName(web, "Rib"));
        }, ct);

    public Task<OperationResult> CreateDatumPlaneAsync(StandardPlane basePlane, double offsetMm = 0, double? angleDegrees = null, CancellationToken ct = default) =>
        _session.RunOnStaAsync(() =>
        {
            dynamic doc = GetActivePartDoc();
            dynamic parent = doc.RefPlanes.Item((int)basePlane);
            dynamic created;

            if (angleDegrees.HasValue && Math.Abs(angleDegrees.Value) > 1e-6)
            {
                dynamic pivotPlane = doc.RefPlanes.Item(basePlane == StandardPlane.TopXY ? (int)StandardPlane.FrontXZ : (int)StandardPlane.TopXY);
                created = doc.RefPlanes.AddAngularByAngle(
                    parent, SeConstants.DegToRad(angleDegrees.Value),
                    SeConstants.IgNormalSide, pivotPlane, SeConstants.IgPivotStart, false);
                return new OperationResult(true, $"Created datum plane angled {angleDegrees.Value:F2}° from {basePlane}.", TryGetName(created, "DatumPlane"));
            }

            int side = offsetMm >= 0 ? SeConstants.IgNormalSide : SeConstants.IgReverseNormalSide;
            created = doc.RefPlanes.AddParallelByDistance(parent, SeConstants.MmToM(Math.Abs(offsetMm)), side);
            return new OperationResult(true, $"Created datum plane offset {offsetMm:F2} mm from {basePlane}.", TryGetName(created, "DatumPlane"));
        }, ct);

    // --- Helpers ---

    private static Array ResolveFeaturesByName(dynamic model, IReadOnlyList<string> names)
    {
        var matched = new List<object>();
        dynamic features = model.Features;
        int count = (int)features.Count;
        var wanted = new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);

        for (int i = 1; i <= count; i++)
        {
            dynamic f = features.Item(i);
            string n = TryGetName(f, "");
            if (wanted.Contains(n)) matched.Add(f);
        }

        if (matched.Count == 0 && count > 0)
        {
            // Fallback to most recent feature if caller passed generic label
            matched.Add(features.Item(count));
        }
        return matched.ToArray();
    }

    private static Point3D ToPoint3DMm(Array pt) => new(
        Math.Round(SeConstants.MToMm(Convert.ToDouble(pt.GetValue(0))), 4),
        Math.Round(SeConstants.MToMm(Convert.ToDouble(pt.GetValue(1))), 4),
        Math.Round(SeConstants.MToMm(Convert.ToDouble(pt.GetValue(2))), 4));

    private static string DescribeGeometryForm(int form) => form switch
    {
        -1909484335 => "Planar",
        -114972029 => "Cylindrical",
        -114972031 => "Conical",
        -114972027 => "Spherical",
        -114972025 => "Toroidal",
        1465959633 => "BSplineSurface",
        167551109 => "Line",
        167551105 => "Circle",
        167551107 => "Ellipse",
        167551103 => "BSplineCurve",
        434530178 => "Polyline",
        -1811952078 => "ParamBSplineCurve",
        _ => $"Form_{form}"
    };
}
