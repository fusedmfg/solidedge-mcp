using CadMcp.Core;
using CadMcp.Core.Abstractions;
using CadMcp.Core.Engineering;
using CadMcp.Core.Models;

namespace CadMcp.Tests.ModelLibrary;

/// <summary>
/// Cross-platform in-memory ICadBackend that validates inputs, runs real ISO/ANSI engineering math,
/// tracks state (documents, features, variables), and records every call so the entire multi-domain
/// model library can execute in CI without Windows/Solid Edge installed.
/// </summary>
public sealed class RecordingCadBackend : ICadBackend
{
    private readonly List<string> _callLog = [];
    private readonly List<FeatureInfo> _features = [];
    private readonly Dictionary<string, CadVariableInfo> _variables = new(StringComparer.OrdinalIgnoreCase);
    private string? _activeDoc;
    private bool _isDirty;
    private bool _hasFilePath;
    private int _docCounter;

    public IReadOnlyList<string> CallLog => _callLog;
    public IReadOnlyList<FeatureInfo> Features => _features;

    public Task<CadSessionStatus> ConnectAsync(bool launchIfNotRunning = true, bool visible = true, CancellationToken ct = default)
    {
        _callLog.Add($"Connect(launch={launchIfNotRunning},visible={visible})");
        return Task.FromResult(new CadSessionStatus(true, "RecordingMockBackend", "1.0.0", "Parasolid-Mock", "38.00.150", _activeDoc, null, _activeDoc is null ? 0 : 1));
    }

    public Task<CadSessionStatus> ConnectAsync(bool launchIfNotRunning, bool visible, bool isolatedInstance, CancellationToken ct = default)
    {
        _callLog.Add($"Connect(launch={launchIfNotRunning},visible={visible},isolated={isolatedInstance})");
        return Task.FromResult(new CadSessionStatus(true, "RecordingMockBackend", "1.0.0", "Parasolid-Mock", "38.00.150", _activeDoc, null, _activeDoc is null ? 0 : 1));
    }

    public Task<CadSessionStatus> GetStatusAsync(CancellationToken ct = default) =>
        Task.FromResult(new CadSessionStatus(true, "RecordingMockBackend", "1.0.0", "Parasolid-Mock", "38.00.150", _activeDoc, null, _activeDoc is null ? 0 : 1));

    public Task<DocumentInfo> CreateNewPartAsync(string? templatePath = null, CancellationToken ct = default)
    {
        _docCounter++;
        _activeDoc = $"Part{_docCounter}.par";
        _features.Clear();
        _variables.Clear();
        _isDirty = false;
        _hasFilePath = false;
        _callLog.Add($"CreateNewPart({_activeDoc})");
        return Task.FromResult(new DocumentInfo(_activeDoc, null, "Part", 0, 0));
    }

    public Task<DocumentInfo> OpenDocumentAsync(string filePath, CancellationToken ct = default)
    {
        _activeDoc = Path.GetFileName(filePath);
        _isDirty = false;
        _hasFilePath = true;
        _callLog.Add($"OpenDocument({filePath})");
        return Task.FromResult(new DocumentInfo(_activeDoc, filePath, "Part", _features.Count, _variables.Count));
    }

    public Task<DocumentInfo> SelectDocumentAsync(string documentNameOrPath, CancellationToken ct = default)
    {
        _activeDoc = Path.GetFileName(documentNameOrPath);
        _callLog.Add($"SelectDocument({documentNameOrPath})");
        return Task.FromResult(new DocumentInfo(_activeDoc, null, "Part", _features.Count, _variables.Count));
    }

    public Task<OperationResult> SaveDocumentAsync(string? filePath = null, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _isDirty = false;
        _hasFilePath = true;
        _callLog.Add($"SaveDocument({filePath ?? _activeDoc})");
        return Task.FromResult(new OperationResult(true, $"Saved {filePath ?? _activeDoc}"));
    }

    public Task<CloseDocumentResult> CloseDocumentAsync(bool saveChanges = false, CancellationToken ct = default) =>
        CloseDocumentAsync(saveChanges, forceDiscard: false, ct);

    public Task<CloseDocumentResult> CloseDocumentAsync(bool saveChanges, bool forceDiscard, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        string docName = _activeDoc!;
        var decision = CloseDocumentPolicy.Evaluate(
            docName,
            _isDirty,
            _hasFilePath ? docName : "",
            saveChanges,
            forceDiscard);
        _callLog.Add($"CloseDocument(save={saveChanges},forceDiscard={forceDiscard})");
        _activeDoc = null;
        _isDirty = false;
        _hasFilePath = false;
        return Task.FromResult(new CloseDocumentResult(
            Success: true,
            Message: $"Closed document '{docName}' (saveChanges={saveChanges}, forceDiscard={forceDiscard}, wasDirty={decision.WasDirty}, saved={decision.ShouldSave}).",
            WasDirty: decision.WasDirty,
            Saved: decision.ShouldSave));
    }

    public Task<IReadOnlyList<DocumentInfo>> ListOpenDocumentsAsync(CancellationToken ct = default)
    {
        IReadOnlyList<DocumentInfo> list = _activeDoc is null
            ? []
            : [new DocumentInfo(_activeDoc, null, "Part", _features.Count, _variables.Count)];
        return Task.FromResult(list);
    }

    public Task<IReadOnlyList<CadVariableInfo>> ListVariablesAsync(CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<CadVariableInfo>>(_variables.Values.ToList());

    public Task<OperationResult> SetVariableAsync(string name, string formulaOrValue, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _variables[name] = new CadVariableInfo(name, 0, formulaOrValue, name, "mm");
        _isDirty = true;
        _callLog.Add($"SetVariable({name}={formulaOrValue})");
        return Task.FromResult(new OperationResult(true, $"Set {name}"));
    }

    public Task<OperationResult> AddVariableAsync(string name, string formulaOrValue, string units = "mm", CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _variables[name] = new CadVariableInfo(name, 0, formulaOrValue, name, units);
        _isDirty = true;
        _callLog.Add($"AddVariable({name}={formulaOrValue} {units})");
        return Task.FromResult(new OperationResult(true, $"Added {name}"));
    }

    public Task<OperationResult> ExtrudeBoxAsync(ExtrudeBoxRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        if (request.WidthMm <= 0 || request.DepthMm <= 0 || request.HeightMm <= 0)
            throw new ArgumentOutOfRangeException(nameof(request), "Box dimensions must be positive.");
        var feat = AddFeature(request.IsCutout ? "BoxCutout" : "BoxProtrusion");
        _callLog.Add($"ExtrudeBox({request.WidthMm}x{request.DepthMm}x{request.HeightMm},cut={request.IsCutout})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> ExtrudeCylinderAsync(ExtrudeCylinderRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        if (request.DiameterMm <= 0 || request.HeightMm <= 0)
            throw new ArgumentOutOfRangeException(nameof(request), "Cylinder dimensions must be positive.");
        var feat = AddFeature(request.IsCutout ? "CylinderCutout" : "CylinderProtrusion");
        _callLog.Add($"ExtrudeCylinder(D={request.DiameterMm},H={request.HeightMm},cut={request.IsCutout})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> ExtrudePolygonAsync(SketchPolygonRequest sketch, double depthMm, ExtrudeDirection direction = ExtrudeDirection.Positive, bool isCutout = false, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        if (sketch.PointsMm.Count < 3 || depthMm <= 0)
            throw new ArgumentException("Polygon requires >= 3 points and positive depth.");
        var feat = AddFeature(isCutout ? "PolygonCutout" : "PolygonProtrusion");
        _callLog.Add($"ExtrudePolygon(pts={sketch.PointsMm.Count},depth={depthMm},cut={isCutout})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> RevolveProfileAsync(RevolveProfileRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        if (request.ProfilePointsMm.Count < 3 || request.AngleDegrees <= 0)
            throw new ArgumentException("Invalid revolve profile.");
        var feat = AddFeature(request.IsCutout ? "RevolveCutout" : "RevolveProtrusion");
        _callLog.Add($"RevolveProfile(pts={request.ProfilePointsMm.Count},angle={request.AngleDegrees})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> CreateHoleAsync(HoleRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        if (!string.IsNullOrWhiteSpace(request.ThreadDesignation))
            _ = ThreadCatalog.Resolve(request.ThreadDesignation);
        var feat = AddFeature("Hole");
        _callLog.Add($"CreateHole({request.CenterXMm},{request.CenterYMm},D={request.DiameterMm},thread={request.ThreadDesignation})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> AddFilletAllEdgesAsync(double radiusMm, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        if (radiusMm <= 0) throw new ArgumentOutOfRangeException(nameof(radiusMm));
        var feat = AddFeature("Round");
        _callLog.Add($"AddFilletAllEdges(R={radiusMm})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> AddChamferAllEdgesAsync(double setbackMm, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        if (setbackMm <= 0) throw new ArgumentOutOfRangeException(nameof(setbackMm));
        var feat = AddFeature("Chamfer");
        _callLog.Add($"AddChamferAllEdges(C={setbackMm})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> CreateThreadFeatureAsync(ThreadFeatureRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var spec = ThreadCatalog.Resolve(request.Designation);
        var profile = ThreadCatalog.GenerateHelicalCutProfileMm(spec, request.IsInternal, request.StartOffsetMm);
        if (profile.Count != 4) throw new InvalidOperationException("Unexpected thread profile point count.");
        var feat = AddFeature($"Thread_{spec.Designation}");
        _callLog.Add($"CreateThread({spec.Designation},L={request.LengthMm},int={request.IsInternal},3d={request.Physical3DThread})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name, spec));
    }

    public Task<OperationResult> CreateGearFeatureAsync(GearFeatureRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var spec = GearGenerator.Calculate(request);
        var profile = GearGenerator.GenerateInvoluteProfileMm(spec);
        if (profile.Count < spec.Teeth * 10) throw new InvalidOperationException("Insufficient involute points.");
        var feat = AddFeature($"Gear_Z{spec.Teeth}_M{spec.NormalModuleMm}");
        _callLog.Add($"CreateGear({spec.Standard},Z={spec.Teeth},m={spec.NormalModuleMm},helix={spec.HelixAngleDeg},bore={spec.BoreDiameterMm},rot={request.RotationOffsetDeg})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name, spec));
    }

    public Task<IReadOnlyList<FeatureInfo>> ListFeaturesAsync(CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<FeatureInfo>>(_features.ToList());

    public Task<MassPropertiesResult> GetMassPropertiesAsync(double densityGramsPerCm3 = 7.85, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"GetMassProperties(rho={densityGramsPerCm3})");
        return Task.FromResult(new MassPropertiesResult(10000.0, 3500.0, 10.0 * densityGramsPerCm3, densityGramsPerCm3, new Point3D(0, 0, 5)));
    }

    public Task<BoundingBoxResult> GetBoundingBoxAsync(CancellationToken ct = default) =>
        GetBoundingBoxAsync(includeHidden: false, includePerOccurrence: false, ct);

    public Task<BoundingBoxResult> GetBoundingBoxAsync(bool includeHidden, CancellationToken ct = default) =>
        GetBoundingBoxAsync(includeHidden, includePerOccurrence: false, ct);

    public Task<BoundingBoxResult> GetBoundingBoxAsync(bool includeHidden, bool includePerOccurrence, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add((includeHidden, includePerOccurrence) switch
        {
            (false, false) => "GetBoundingBox()",
            (true, false) => "GetBoundingBox(includeHidden=true)",
            (false, true) => "GetBoundingBox(includePerOccurrence=true)",
            (true, true) => "GetBoundingBox(includeHidden=true,includePerOccurrence=true)"
        });
        return Task.FromResult(new BoundingBoxResult(new Point3D(-25, -25, 0), new Point3D(25, 25, 20), 50, 50, 20));
    }

    public Task<OperationResult> SetCameraViewAsync(CameraPreset preset, CancellationToken ct = default)
    {
        _callLog.Add($"SetCamera({preset})");
        return Task.FromResult(new OperationResult(true, $"Camera={preset}"));
    }

    public Task<ScreenshotResult> CaptureViewportAsync(string outputPath, int width = 1280, int height = 720, CancellationToken ct = default)
    {
        _callLog.Add($"CaptureViewport({Path.GetFileName(outputPath)},{width}x{height})");
        return Task.FromResult(new ScreenshotResult(outputPath, width, height, 1024));
    }

    public Task<ExportResult> ExportAsync(string outputPath, CadExportFormat format, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"Export({Path.GetFileName(outputPath)},{format})");
        return Task.FromResult(new ExportResult(outputPath, format, 4096, "Mock export"));
    }

    public Task<OperationResult> ImportParasolidOrStepAsync(string filePath, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("ImportedBody");
        _callLog.Add($"Import({Path.GetFileName(filePath)})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    // === P0 / P1 / P2 Implementations ===

    public Task<OperationResult> ExtrudeSlotAsync(ExtrudeSlotRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("Slot");
        _callLog.Add($"ExtrudeSlot(W={request.SlotWidthMm},D={request.DepthMm})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> ExtrudeSplineAsync(ExtrudeSplineRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        if (request.FitPointsMm.Count < 4) throw new ArgumentException("Spline requires >= 4 points.");
        var feat = AddFeature("SplineExtrude");
        _callLog.Add($"ExtrudeSpline(pts={request.FitPointsMm.Count},D={request.DepthMm})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<IReadOnlyList<FaceTopologyInfo>> QueryFacesAsync(string? geometryFilter = null, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"QueryFaces(filter={geometryFilter})");
        FaceTopologyInfo[] allFaces =
        [
            new(1, "Planar", 2500, new(-25, -25, 0), new(25, 25, 0), new(0, 0, 0)),
            new(2, "Planar", 1000, new(-25, -25, 0), new(25, -25, 20), new(0, -25, 10)),
            new(6, "Planar", 2500, new(-25, -25, 20), new(25, 25, 20), new(0, 0, 20))
        ];
        IReadOnlyList<FaceTopologyInfo> filtered = string.IsNullOrWhiteSpace(geometryFilter)
            ? allFaces
            : allFaces.Where(f => f.GeometryForm.Contains(geometryFilter, StringComparison.OrdinalIgnoreCase)).ToList();
        return Task.FromResult(filtered);
    }

    public Task<IReadOnlyList<EdgeTopologyInfo>> QueryEdgesAsync(string? geometryFilter = null, double? minLengthMm = null, double? maxLengthMm = null, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"QueryEdges(filter={geometryFilter})");
        EdgeTopologyInfo[] allEdges =
        [
            new(1, "Line", 60.0, new(-30, -25, 20), new(30, -25, 20), new(0, -25, 20)),
            new(2, "Line", 60.0, new(30, -25, 20), new(30, 35, 20), new(30, 5, 20)),
            new(3, "Circle", 31.4159, new(5, 0, 20), new(5, 0, 20), new(0, 0, 20)),
            new(5, "Line", 120.0, new(-60, -40, 0), new(60, -40, 0), new(0, -40, 0)),
            new(11, "Line", 120.0, new(-60, 40, 0), new(60, 40, 0), new(0, 40, 0))
        ];
        IEnumerable<EdgeTopologyInfo> q = allEdges;
        if (!string.IsNullOrWhiteSpace(geometryFilter))
            q = q.Where(e => e.GeometryForm.Contains(geometryFilter, StringComparison.OrdinalIgnoreCase));
        if (minLengthMm.HasValue)
            q = q.Where(e => e.ApproxLengthMm >= minLengthMm.Value);
        if (maxLengthMm.HasValue)
            q = q.Where(e => e.ApproxLengthMm <= maxLengthMm.Value);
        return Task.FromResult<IReadOnlyList<EdgeTopologyInfo>>(q.ToList());
    }

    public Task<OperationResult> FilletEdgesAsync(IReadOnlyList<int> edgeIndices, double radiusMm, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("SelectiveRound");
        _callLog.Add($"FilletEdges(count={edgeIndices.Count},R={radiusMm})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> ChamferEdgesAsync(IReadOnlyList<int> edgeIndices, double setbackMm, double? setback2Mm = null, int? referenceFaceIndex = null, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("SelectiveChamfer");
        string desc = setback2Mm.HasValue
            ? $"ChamferEdges(count={edgeIndices.Count},C1={setbackMm},C2={setback2Mm.Value},refFace={referenceFaceIndex})"
            : $"ChamferEdges(count={edgeIndices.Count},C={setbackMm})";
        _callLog.Add(desc);
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> CircularPatternAsync(CircularPatternRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("CircularPattern");
        _callLog.Add($"CircularPattern(count={request.Count})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> LinearPatternAsync(LinearPatternRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("LinearPattern");
        _callLog.Add($"LinearPattern({request.CountX}x{request.CountY})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> MirrorFeaturesAsync(MirrorFeaturesRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("MirrorCopy");
        _callLog.Add($"MirrorFeatures(plane={request.MirrorPlane})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> MirrorBodyAsync(PlaneReference mirrorPlane, double planeOffsetMm = 0, string? bodyNameOrIndex = null, bool removeOriginal = false, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("MirrorPart");
        _callLog.Add($"MirrorBody(plane={mirrorPlane},offset={planeOffsetMm},body={bodyNameOrIndex ?? "active"},removeOriginal={removeOriginal})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> LoftProfilesAsync(LoftRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        if (request.Sections.Count < 2) throw new ArgumentException("Loft requires >= 2 sections.");
        var feat = AddFeature("Loft");
        _callLog.Add($"Loft(sections={request.Sections.Count})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> SweepProfileAsync(SweepProfileRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        if (request.PathPointsMm.Count < 2) throw new ArgumentException("Sweep requires >= 2 path points.");
        var feat = AddFeature("Sweep");
        _callLog.Add($"Sweep(D={request.SectionDiameterMm},pts={request.PathPointsMm.Count})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> ShellBodyAsync(double wallThicknessMm, IReadOnlyList<int>? openFaceIndices = null, bool outward = false, string? openFaceSelector = null, IReadOnlyList<UniqueFaceThickness>? uniqueFaceThicknesses = null, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("ThinWall");
        _callLog.Add($"Shell(t={wallThicknessMm},open={openFaceIndices?.Count ?? 0},selector={openFaceSelector ?? "none"},unique={uniqueFaceThicknesses?.Count ?? 0})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> AddDraftAsync(PlaneReference draftPlane, IReadOnlyList<int> faceIndices, double angleDegrees, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("Draft");
        _callLog.Add($"Draft(angle={angleDegrees},faces={faceIndices.Count})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> AddRibAsync(RibRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("Rib");
        _callLog.Add($"Rib(t={request.ThicknessMm})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> CreateDatumPlaneAsync(PlaneReference basePlane, double offsetMm = 0, double? angleDegrees = null, string? name = null, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("DatumPlane");
        _callLog.Add($"DatumPlane({basePlane},offset={offsetMm},angle={angleDegrees})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<DocumentInfo> CreateNewAssemblyAsync(string? templatePath = null, CancellationToken ct = default)
    {
        _docCounter++;
        _activeDoc = $"Assembly{_docCounter}.asm";
        _features.Clear();
        _isDirty = false;
        _hasFilePath = false;
        _callLog.Add($"CreateNewAssembly({_activeDoc})");
        return Task.FromResult(new DocumentInfo(_activeDoc, null, "Assembly", 0, 0));
    }

    public Task<AssemblyOccurrenceInfo> AddAssemblyOccurrenceAsync(string filePath, double xMm = 0, double yMm = 0, double zMm = 0, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("Occurrence");
        _callLog.Add($"AddOccurrence({Path.GetFileName(filePath)})");
        return Task.FromResult(new AssemblyOccurrenceInfo(_features.Count, Path.GetFileNameWithoutExtension(filePath), filePath, new Point3D(xMm, yMm, zMm)));
    }

    public Task<IReadOnlyList<AssemblyOccurrenceInfo>> ListAssemblyOccurrencesAsync(CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<AssemblyOccurrenceInfo>>([]);

    public Task<OperationResult> AddAssemblyMateAsync(AssemblyMateRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature($"{request.MateType}Mate");
        _callLog.Add($"AddMate({request.MateType},{request.Occurrence1Name},{request.Occurrence2Name})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<DocumentInfo> CreateNewSheetMetalAsync(double thicknessMm = 1.5, double bendRadiusMm = 1.5, double kFactor = 0.33, CancellationToken ct = default)
    {
        _docCounter++;
        _activeDoc = $"SheetMetal{_docCounter}.psm";
        _features.Clear();
        _isDirty = true;
        _hasFilePath = false;
        _callLog.Add($"CreateNewSheetMetal(t={thicknessMm})");
        return Task.FromResult(new DocumentInfo(_activeDoc, null, "SheetMetal", 0, 0));
    }

    public Task<OperationResult> AddSheetMetalTabAsync(double widthMm, double depthMm, double thicknessMm = 1.5, PlaneReference plane = default, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("BaseTab");
        _callLog.Add($"AddSheetMetalTab({widthMm}x{depthMm}x{thicknessMm})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> AddSheetMetalFlangeAsync(SheetMetalFlangeRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("Flange");
        _callLog.Add($"AddSheetMetalFlange(edge={request.EdgeIndex},L={request.LengthMm})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<ExportResult> ExportFlatPatternDxfAsync(string outputPath, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"Export({Path.GetFileName(outputPath)},FlatPatternDxf)");
        return Task.FromResult(new ExportResult(outputPath, CadExportFormat.Dxf, 2048, "Flat pattern DXF"));
    }

    public Task<DocumentInfo> CreateNewDraftAsync(string? templatePath = null, CancellationToken ct = default)
    {
        _docCounter++;
        _activeDoc = $"Drawing{_docCounter}.dft";
        _features.Clear();
        _isDirty = false;
        _hasFilePath = false;
        _callLog.Add($"CreateNewDraft({_activeDoc})");
        return Task.FromResult(new DocumentInfo(_activeDoc, null, "Draft", 0, 0));
    }

    public Task<OperationResult> AddDrawingViewsAsync(DrawingViewsRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("DrawingViews");
        _callLog.Add($"AddDrawingViews({Path.GetFileName(request.ModelFilePath)})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<ExportResult> ExportDrawingPdfAsync(string outputPath, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"Export({Path.GetFileName(outputPath)},Pdf)");
        return Task.FromResult(new ExportResult(outputPath, CadExportFormat.Pdf, 8192, "Drawing PDF"));
    }

    // === Tier 1 ===

    public Task<OperationResult> SetFeatureSuppressedAsync(string featureName, bool suppressed, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _isDirty = true;
        _callLog.Add($"SetFeatureSuppressed({featureName},{suppressed})");
        return Task.FromResult(new OperationResult(true, featureName, featureName));
    }

    public Task<OperationResult> RenameFeatureAsync(string featureName, string newName, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _isDirty = true;
        _callLog.Add($"RenameFeature({featureName}->{newName})");
        return Task.FromResult(new OperationResult(true, newName, newName));
    }

    public Task<OperationResult> ReorderFeatureAsync(string featureName, string targetFeatureName, bool insertBefore = true, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _isDirty = true;
        _callLog.Add($"ReorderFeature({featureName},{targetFeatureName},before={insertBefore})");
        return Task.FromResult(new OperationResult(true, featureName, featureName));
    }

    public Task<OperationResult> DeleteFeatureAsync(string featureName, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _isDirty = true;
        _callLog.Add($"DeleteFeature({featureName})");
        return Task.FromResult(new OperationResult(true, featureName, featureName));
    }

    public Task<IReadOnlyList<BodyInfo>> ListBodiesAsync(CancellationToken ct = default)
    {
        EnsureActiveDoc();
        return Task.FromResult<IReadOnlyList<BodyInfo>>([new BodyInfo(1, "Design Body_1", true, true, true, 10000.0)]);
    }

    public Task<OperationResult> AddBodyAsync(string name, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _isDirty = true;
        _callLog.Add($"AddBody({name})");
        return Task.FromResult(new OperationResult(true, name, name));
    }

    public Task<OperationResult> ActivateBodyAsync(string bodyNameOrIndex, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"ActivateBody({bodyNameOrIndex})");
        return Task.FromResult(new OperationResult(true, bodyNameOrIndex, bodyNameOrIndex));
    }

    public Task<OperationResult> BooleanBodiesAsync(string targetBody, IReadOnlyList<string> toolBodies, BooleanOperation operation, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _isDirty = true;
        _callLog.Add($"BooleanBodies({operation},{targetBody},tools={toolBodies.Count})");
        return Task.FromResult(new OperationResult(true, $"Boolean_{operation}", $"Boolean_{operation}"));
    }

    public Task<MaterialLibraryListResult> ListMaterialsAsync(string? libraryName = null, CancellationToken ct = default) =>
        Task.FromResult(new MaterialLibraryListResult(libraryName ?? "Materials", ["Materials"], ["Stainless steel", "Aluminum, 6061"]));

    public Task<MaterialInfo> GetMaterialAsync(CancellationToken ct = default)
    {
        EnsureActiveDoc();
        return Task.FromResult(new MaterialInfo("Stainless steel", 7750.0, 193e9, 310e6));
    }

    public Task<OperationResult> SetMaterialAsync(string materialName, string? libraryName = null, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _isDirty = true;
        _callLog.Add($"SetMaterial({materialName},{libraryName})");
        return Task.FromResult(new OperationResult(true, materialName, materialName));
    }

    public Task<IReadOnlyList<DocumentPropertyInfo>> ListPropertiesAsync(string? propertySet = null, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        return Task.FromResult<IReadOnlyList<DocumentPropertyInfo>>([]);
    }

    public Task<OperationResult> SetPropertyAsync(string name, string value, string propertySet = "Custom", CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _isDirty = true;
        _callLog.Add($"SetProperty({propertySet}.{name}={value})");
        return Task.FromResult(new OperationResult(true, name, name));
    }

    public Task<OperationResult> DeleteCustomPropertyAsync(string name, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _isDirty = true;
        _callLog.Add($"DeleteCustomProperty({name})");
        return Task.FromResult(new OperationResult(true, name, name));
    }

    public Task<BodyCheckResult> CheckBodyGeometryAsync(double sliverToleranceMm = 0.1, double shortEdgeToleranceMm = 0.1, double smallFaceRadiusMm = 0.1, double spikeWidthMm = 0.1, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        return Task.FromResult(new BodyCheckResult(true, true, 10000.0, 0, 0, 0, 0, 0, 0));
    }

    public Task<OperationResult> HealAndOptimizeBodyAsync(bool heal = true, bool optimize = true, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"HealAndOptimizeBody({heal},{optimize})");
        return Task.FromResult(new OperationResult(true, "Healed"));
    }

    public Task<OperationResult> CreateCoordinateSystemAsync(double xMm = 0, double yMm = 0, double zMm = 0, double rotXDeg = 0, double rotYDeg = 0, double rotZDeg = 0, string? name = null, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"CreateCoordinateSystem({name})");
        return Task.FromResult(new OperationResult(true, name ?? "CoordinateSystem", name ?? "CoordinateSystem"));
    }

    public Task<IReadOnlyList<CoordinateSystemInfo>> ListCoordinateSystemsAsync(CancellationToken ct = default)
    {
        EnsureActiveDoc();
        return Task.FromResult<IReadOnlyList<CoordinateSystemInfo>>([new CoordinateSystemInfo(1, "Base", new Point3D(0, 0, 0), 0, 0, 0)]);
    }

    public Task<OperationResult> Create3DSketchLinesAsync(IReadOnlyList<LineSegment3D> segments, string? name = null, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"Create3DSketchLines({segments.Count})");
        return Task.FromResult(new OperationResult(true, name ?? "Sketch3D", name ?? "Sketch3D"));
    }

    public Task<OperationResult> Create3DSketchSplineAsync(IReadOnlyList<Point3D> pointsMm, bool closed = false, string? name = null, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"Create3DSketchSpline({pointsMm.Count},closed={closed})");
        return Task.FromResult(new OperationResult(true, name ?? "Sketch3D", name ?? "Sketch3D"));
    }

    public Task<PmiSummaryResult> GetPmiSummaryAsync(CancellationToken ct = default)
    {
        EnsureActiveDoc();
        return Task.FromResult(new PmiSummaryResult(false, true, true, 0, []));
    }

    public Task<OperationResult> SetPmiVisibilityAsync(bool? show = null, bool? showDimensions = null, bool? showAnnotations = null, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"SetPmiVisibility({show},{showDimensions},{showAnnotations})");
        return Task.FromResult(new OperationResult(true, "PMI updated"));
    }

    public Task<OperationResult> CreatePmiModelViewAsync(string name, int renderMode = 1, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"CreatePmiModelView({name},{renderMode})");
        return Task.FromResult(new OperationResult(true, name, name));
    }

    // === Tier 2 Implementations ===

    public Task<InterferenceCheckResult> CheckInterferenceAsync(IReadOnlyList<string>? set1Occurrences = null, IReadOnlyList<string>? set2Occurrences = null, InterferenceComparisonMode comparisonMode = InterferenceComparisonMode.Set1VsAllOther, bool includeHidden = false, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"CheckInterference({comparisonMode},includeHidden={includeHidden})");
        return Task.FromResult(new InterferenceCheckResult(InterferenceStatus.NoInterference, 0, set1Occurrences?.Count ?? 1, comparisonMode, "No interference", [], _activeDoc));
    }

    public Task<OccurrenceTransformInfo> GetOccurrenceTransformAsync(string occurrenceName, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        return Task.FromResult(new OccurrenceTransformInfo(occurrenceName, new Point3D(0, 0, 0), 0, 0, 0, true, true, false));
    }

    public Task<OccurrenceTransformInfo> SetOccurrenceTransformAsync(string occurrenceName, double xMm, double yMm, double zMm, double rotXDeg = 0, double rotYDeg = 0, double rotZDeg = 0, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"SetOccurrenceTransform({occurrenceName},{xMm},{yMm},{zMm})");
        return Task.FromResult(new OccurrenceTransformInfo(occurrenceName, new Point3D(xMm, yMm, zMm), rotXDeg, rotYDeg, rotZDeg, true, true, false));
    }

    public Task<OperationResult> UpdateOccurrenceAsync(string occurrenceName, bool? visible = null, bool? includeInBom = null, bool delete = false, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"UpdateOccurrence({occurrenceName},del={delete})");
        return Task.FromResult(new OperationResult(true, occurrenceName, occurrenceName));
    }

    public Task<AssemblyBomResult> ExtractAssemblyBomAsync(bool recursive = true, bool includeExcluded = false, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"ExtractAssemblyBom(rec={recursive})");
        return Task.FromResult(new AssemblyBomResult("MockAssembly", 0, 0, []));
    }

    public Task<IReadOnlyList<DrawingViewInfo>> ListDrawingViewsAsync(CancellationToken ct = default)
    {
        EnsureActiveDoc();
        return Task.FromResult<IReadOnlyList<DrawingViewInfo>>([new DrawingViewInfo(1, "View1", 1.0, 120, 120, 8, 2, 0)]);
    }

    public Task<OperationResult> AddDrawingDimensionAsync(int viewIndex, DrawingDimensionMode mode, int entityIndex = 1, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"AddDrawingDimension({viewIndex},{mode},{entityIndex})");
        return Task.FromResult(new OperationResult(true, "Added dim", "Dim1"));
    }

    public Task<OperationResult> AddDrawingCalloutAsync(double xMm, double yMm, string text, string? lowerText = null, bool isCallout = true, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"AddDrawingCallout({text})");
        return Task.FromResult(new OperationResult(true, text, text));
    }

    public Task<PartsListResult> AddPartsListAsync(int viewIndex = 1, bool autoBalloon = false, bool linkToActive = true, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"AddPartsList({viewIndex})");
        return Task.FromResult(new PartsListResult(1, 2, ["Item", "Part"], [["1", "Part1"]]));
    }

    public Task<DraftAnnotationsSummary> ListDraftAnnotationsAsync(CancellationToken ct = default)
    {
        EnsureActiveDoc();
        return Task.FromResult(new DraftAnnotationsSummary(1, 1, 1, 1));
    }

    public Task<SheetMetalBendTableResult> GetSheetMetalBendTableAsync(CancellationToken ct = default)
    {
        EnsureActiveDoc();
        return Task.FromResult(new SheetMetalBendTableResult(1.5, 1.5, 1.5, 2.0, 0.33, 0, []));
    }

    public Task<SheetMetalBendTableResult> SetSheetMetalGlobalsAsync(double? thicknessMm = null, double? bendRadiusMm = null, double? reliefWidthMm = null, double? reliefLengthMm = null, double? kFactor = null, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"SetSheetMetalGlobals(T={thicknessMm},R={bendRadiusMm})");
        return Task.FromResult(new SheetMetalBendTableResult(thicknessMm ?? 1.5, bendRadiusMm ?? 1.5, reliefWidthMm ?? 1.5, reliefLengthMm ?? 2.0, kFactor ?? 0.33, 0, []));
    }

    public Task<OperationResult> AddSheetMetalHemAsync(SheetMetalHemRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("Hem");
        _callLog.Add($"AddSheetMetalHem({request.HemType},{request.FlangeLengthMm})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> AddSheetMetalJogAsync(SheetMetalJogRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("Jog");
        _callLog.Add($"AddSheetMetalJog({request.OffsetMm})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> AddContourFlangeAsync(ContourFlangeRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("ContourFlange");
        _callLog.Add($"AddContourFlange({request.PathPointsMm.Count},{request.WidthMm})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> ScaleBodyAsync(string bodyNameOrIndex, double scaleX, double scaleY, double scaleZ, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("ScaleBody");
        _callLog.Add($"ScaleBody({bodyNameOrIndex},{scaleX},{scaleY},{scaleZ})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> SplitBodyAsync(string bodyNameOrIndex, PlaneReference splitPlane, double planeOffsetMm = 0, string? exportDirectory = null, string? exportPrefix = null, string? exportFormat = null, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("SplitBody");
        _callLog.Add($"SplitBody({bodyNameOrIndex},{splitPlane},{planeOffsetMm},exportDir={exportDirectory ?? "none"},fmt={exportFormat ?? "default"})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> CreateExtrudedSurfaceAsync(IReadOnlyList<Point2D> pathPointsMm, double depthMm, PlaneReference plane = default, double planeOffsetMm = 0, ExtrudeDirection direction = ExtrudeDirection.Positive, bool closedProfile = false, bool wantEndCaps = false, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("ExtrudedSurface");
        _callLog.Add($"CreateExtrudedSurface({pathPointsMm.Count},{depthMm})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> CreateOffsetSurfaceAsync(int faceIndex, double offsetMm, bool flipSide = false, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("OffsetSurface");
        _callLog.Add($"CreateOffsetSurface({faceIndex},{offsetMm})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> ThickenSurfaceAsync(int surfaceIndex, double thicknessMm, ExtrudeDirection direction = ExtrudeDirection.Positive, bool fromOffsetSurfaces = false, string? surfaceCollection = null, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("Thicken");
        _callLog.Add($"ThickenSurface({surfaceIndex},{thicknessMm},{surfaceCollection ?? (fromOffsetSurfaces ? "Offset" : "Extruded")})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    // === Tier 3 ===

    public Task<OperationResult> AddAxialMateAsync(AxialMateRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"AddAxialMate({request.Occurrence1Name},{request.Occurrence2Name})");
        return Task.FromResult(new OperationResult(true, "AxialMate", "AxialMate_1"));
    }

    public Task<OperationResult> PatternOccurrenceAsync(OccurrencePatternRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"PatternOccurrence({request.SourceOccurrenceName},{request.Mode})");
        return Task.FromResult(new OperationResult(true, "Patterned", request.SourceOccurrenceName));
    }

    public Task<OperationResult> AutoExplodeAssemblyAsync(double spreadDistanceMm = 50.0, bool byIndividualPart = true, bool bindAllSubassemblies = false, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"AutoExplode({spreadDistanceMm})");
        return Task.FromResult(new OperationResult(true, "AutoExploded"));
    }

    public Task<AssemblyConfigurationResult> ManageAssemblyConfigurationAsync(AssemblyConfigAction action, string? name = null, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"ManageAssemblyConfig({action},{name})");
        return Task.FromResult(new AssemblyConfigurationResult(name ?? "Default", [name ?? "Default"], "OK"));
    }

    public Task<OperationResult> SetOccurrenceGroundedAsync(string occurrenceName, bool grounded, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"SetOccurrenceGrounded({occurrenceName},{grounded})");
        return Task.FromResult(new OperationResult(true, "OK", occurrenceName));
    }

    public Task<OperationResult> CreateRevolvedSurfaceAsync(IReadOnlyList<Point2D> pathPointsMm, Point2D axisStartMm, Point2D axisEndMm, double angleDeg = 360.0, PlaneReference plane = default, double planeOffsetMm = 0, bool closedProfile = false, bool wantEndCaps = false, bool flipDirection = false, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("RevolvedSurface");
        _callLog.Add($"CreateRevolvedSurface({pathPointsMm.Count},{angleDeg})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> CreateCopySurfaceAsync(int faceIndex, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("CopySurface");
        _callLog.Add($"CreateCopySurface({faceIndex})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<IReadOnlyList<ConstructionSurfaceInfo>> ListConstructionSurfacesAsync(CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add("ListConstructionSurfaces()");
        return Task.FromResult<IReadOnlyList<ConstructionSurfaceInfo>>([new ConstructionSurfaceInfo("ExtrudedSurfaces", 1, "ExtrudedSurface_1", 1)]);
    }

    public Task<OperationResult> DeleteFacesAsync(string featureName, bool heal = true, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("DeleteFace");
        _callLog.Add($"DeleteFaces({featureName},{heal})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> AddSheetMetalNormalCutoutAsync(SheetMetalNormalCutoutRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("NormalCutout");
        _callLog.Add($"AddNormalCutout({request.ShapeType})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> AddSheetMetalDimpleAsync(SheetMetalDimpleRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("Dimple");
        _callLog.Add($"AddDimple({request.ShapeType},{request.DepthMm})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> AddSheetMetalLouverAsync(SheetMetalLouverRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("Louver");
        _callLog.Add($"AddLouver({request.DepthMm},{request.HeightMm})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> UnbendSheetMetalAsync(int? referenceFaceIndex = null, int? bendFaceIndex = null, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("Unbend");
        _callLog.Add($"Unbend({referenceFaceIndex},{bendFaceIndex})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> RebendSheetMetalAsync(int? unbentFaceIndex = null, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("Rebend");
        _callLog.Add($"Rebend({unbentFaceIndex})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<IReadOnlyList<DraftSheetInfo>> ListDraftSheetsAsync(CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add("ListDraftSheets()");
        return Task.FromResult<IReadOnlyList<DraftSheetInfo>>([new DraftSheetInfo(1, "Sheet1", true, 1)]);
    }

    public Task<OperationResult> ManageDraftSheetAsync(DraftSheetAction action, string? sheetNameOrIndex = null, string? newName = null, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"ManageDraftSheet({action},{sheetNameOrIndex})");
        return Task.FromResult(new OperationResult(true, "OK", sheetNameOrIndex));
    }

    public Task<OperationResult> AddDetailViewAsync(DetailViewRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"AddDetailView({request.SourceViewIndex},{request.Scale})");
        return Task.FromResult(new OperationResult(true, "DetailView", "DetailView_1"));
    }

    public Task<OperationResult> AddSectionViewAsync(SectionViewRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"AddSectionView({request.SourceViewIndex})");
        return Task.FromResult(new OperationResult(true, "SectionView", "SectionView_1"));
    }

    // === Tier 4 Implementations ===

    public Task<OperationResult> CreateLoftedSurfaceAsync(LoftedSurfaceRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("LoftedSurface");
        _callLog.Add($"CreateLoftedSurface({request.Sections.Count})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> CreateSweptSurfaceAsync(SweptSurfaceRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("SweptSurface");
        _callLog.Add($"CreateSweptSurface(D={request.SectionDiameterMm})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> StitchSurfacesAsync(IReadOnlyList<SurfaceReference> surfaces, bool heal = true, double toleranceMm = 0.1, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("StitchSurface");
        _callLog.Add($"StitchSurfaces({surfaces.Count})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> TrimSurfaceAsync(TrimSurfaceRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("TrimSurface");
        _callLog.Add($"TrimSurface({request.ConstructionIndex},{request.AreaSide})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> AddSheetMetalGussetAsync(SheetMetalGussetRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("Gusset");
        _callLog.Add($"AddGusset({request.DepthMm}x{request.WidthMm})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> AddSheetMetalCloseCornerAsync(SheetMetalCloseCornerRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("CloseCorner");
        _callLog.Add($"AddCloseCorner({request.ClosureType},{request.TreatmentType})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> AddSheetMetalEtchAsync(SheetMetalEtchRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("Etch");
        _callLog.Add($"AddEtch({request.PathPointsMm.Count})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> AddAuxiliaryViewAsync(AuxiliaryViewRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"AddAuxiliaryView({request.SourceViewIndex})");
        return Task.FromResult(new OperationResult(true, "AuxiliaryView", "AuxiliaryView_1"));
    }

    public Task<OperationResult> AddCenterMarkAsync(double xMm, double yMm, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"AddCenterMark({xMm},{yMm})");
        return Task.FromResult(new OperationResult(true, "CenterMark", "CenterMark_1"));
    }

    public Task<OperationResult> AddCenterLineAsync(double startXMm, double startYMm, double endXMm, double endYMm, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"AddCenterLine({startXMm},{startYMm},{endXMm},{endYMm})");
        return Task.FromResult(new OperationResult(true, "CenterLine", "CenterLine_1"));
    }

    public Task<OperationResult> AddDraftTableAsync(DraftTableRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"AddDraftTable({request.ColumnHeaders.Count})");
        return Task.FromResult(new OperationResult(true, "Table", "Table_1"));
    }

    public Task<OperationResult> CreateRuledSurfaceAsync(RuledSurfaceRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("RuledSurface");
        _callLog.Add($"CreateRuledSurface({request.RuledType},L={request.LengthMm})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> CreateBoundedSurfaceAsync(BoundedSurfaceRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("SurfaceByBoundary");
        _callLog.Add($"CreateBoundedSurface({request.EdgeIndices.Count})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> CreateBlueSurfAsync(BlueSurfRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("BlueSurf");
        _callLog.Add($"CreateBlueSurf({request.Sections.Count})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> CreateMidSurfaceAsync(MidSurfaceRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("MidSurface");
        _callLog.Add($"CreateMidSurface(offset={request.OffsetMm})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> AddBrokenOutSectionAsync(BrokenOutSectionRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"AddBrokenOutSection(view={request.TargetViewIndex},depth={request.DepthMm})");
        return Task.FromResult(new OperationResult(true, "BrokenOutSection", "BrokenOutSection_1"));
    }

    public Task<OperationResult> AddFeatureControlFrameAsync(FeatureControlFrameRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"AddFCF({request.PrimaryFrame})");
        return Task.FromResult(new OperationResult(true, "FCF", "FCF_1"));
    }

    public Task<OperationResult> AddDatumFrameAsync(DatumFrameRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"AddDatumFrame({request.DatumText})");
        return Task.FromResult(new OperationResult(true, "DatumFrame", "DatumFrame_1"));
    }

    public Task<OperationResult> AddSurfaceFinishSymbolAsync(SurfaceFinishSymbolRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"AddSurfaceFinish({request.SymbolType},{request.RoughnessValue})");
        return Task.FromResult(new OperationResult(true, "SurfaceFinish", "SurfaceFinish_1"));
    }

    public Task<OperationResult> SetSubassemblyAdjustableAsync(string occurrenceName, bool adjustable, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"SetSubassemblyAdjustable({occurrenceName},{adjustable})");
        return Task.FromResult(new OperationResult(true, occurrenceName, occurrenceName));
    }

    public Task<AssemblyFamilyResult> CreateAssemblyFamilyAsync(string firstMemberName, string secondMemberName, bool isAlternatePosition = false, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"CreateAssemblyFamily({firstMemberName},{secondMemberName},alt={isAlternatePosition})");
        return Task.FromResult(new AssemblyFamilyResult(!isAlternatePosition, isAlternatePosition, secondMemberName, [firstMemberName, secondMemberName], "Created"));
    }

    public Task<AssemblyFamilyResult> ManageAssemblyFamilyMemberAsync(AssemblyFamilyMemberAction action, string? memberName = null, string? newName = null, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"ManageAssemblyFamilyMember({action},{memberName},{newName})");
        return Task.FromResult(new AssemblyFamilyResult(true, false, memberName ?? "ConfigA", ["ConfigA", "ConfigB"], "Managed"));
    }

    public Task<OperationResult> AddGearMateAsync(GearMateRequest request, CancellationToken ct = default) =>
        Task.FromResult(new OperationResult(true, "GearMate", "GearMate_1"));
    public Task<OperationResult> AddAxialWithParallelOffsetMateAsync(AxialOffsetMateRequest request, CancellationToken ct = default) =>
        Task.FromResult(new OperationResult(true, "AxialOffsetMate", "AxialOffsetMate_1"));
    public Task<OperationResult> AddAngularMateAsync(AngularMateRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        string range = request.RangeLowDeg.HasValue ? $",range=[{request.RangeLowDeg},{request.RangeHighDeg}]" : "";
        _callLog.Add($"AddAngularMate({request.Occurrence1Name},{request.Occurrence2Name},deg={request.AngleDeg}{range})");
        return Task.FromResult(new OperationResult(true, "AngularMate", "AngularMate_1"));
    }
    public Task<OperationResult> AddTangentMateAsync(TangentMateRequest request, CancellationToken ct = default) =>
        Task.FromResult(new OperationResult(true, "TangentMate", "TangentMate_1"));
    public Task<OperationResult> AddPointMateAsync(PointMateRequest request, CancellationToken ct = default) =>
        Task.FromResult(new OperationResult(true, "PointMate", "PointMate_1"));
    public Task<OperationResult> AddCenterPlaneMateAsync(CenterPlaneMateRequest request, CancellationToken ct = default) =>
        Task.FromResult(new OperationResult(true, "CenterPlaneMate", "CenterPlaneMate_1"));
    public Task<IReadOnlyList<FaceTopologyInfo>> QueryOccurrenceFacesAsync(string occurrenceName, string? geometryFilter = null, CancellationToken ct = default)
    {
        _callLog.Add($"QueryOccurrenceFaces:{occurrenceName}:{geometryFilter ?? "All"}");
        return Task.FromResult<IReadOnlyList<FaceTopologyInfo>>([]);
    }
    public Task<OperationResult> AddPlanarFaceMateAsync(PlanarFaceMateRequest request, CancellationToken ct = default)
    {
        _callLog.Add($"AddPlanarFaceMate:{request.Occurrence1Name}#{request.Face1Index}->{request.Occurrence2Name}#{request.Face2Index}:align={request.AlignNormals}:off={request.OffsetMm:F2}:fixed={request.FixedOffset}:unground={request.UngroundSecond}");
        return Task.FromResult(new OperationResult(true, "PlanarFaceMate", "PlanarFaceMate_1"));
    }
    public Task<OperationResult> AddCoordinateSystemMateAsync(CoordinateSystemMateRequest request, CancellationToken ct = default) =>
        Task.FromResult(new OperationResult(true, "CoordinateSystemMate", "CoordinateSystemMate_1"));
    public Task<OperationResult> AddRigidSetAsync(IReadOnlyList<string> occurrenceNames, CancellationToken ct = default) =>
        Task.FromResult(new OperationResult(true, "RigidSet", "RigidSet_1"));
    public Task<IReadOnlyList<AssemblyRelationInfo>> ListAssemblyRelationsAsync(CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<AssemblyRelationInfo>>([]);
    public Task<OperationResult> ManageAssemblyRelationAsync(int relationIndex, AssemblyRelationAction action, double? value = null, bool? flag = null, CancellationToken ct = default) =>
        Task.FromResult(new OperationResult(true, $"Relation {action}", $"Rel_{relationIndex}"));
    public Task<DragComponentResult> DragComponentAsync(DragComponentRequest request, CancellationToken ct = default)
    {
        var t = new OccurrenceTransformInfo(request.OccurrenceName, new Point3D(0, 0, 0), 0, 0, 0, true, true, false);
        return Task.FromResult(new DragComponentResult(request.OccurrenceName, request.Mode, request.Amount, t, t, new Point3D(0, 0, 0), new Point3D(0, 0, 0), false, [], "Dragged"));
    }
    public Task<KinematicSweepResult> KinematicSweepAsync(KinematicSweepRequest request, CancellationToken ct = default) =>
        Task.FromResult(new KinematicSweepResult(request.OccurrenceName, request.Mode, request.Steps, request.Steps, false, null, [], "Sweep"));

    public Task<OperationResult> ExtendSurfaceAsync(ExtendSurfaceRequest request, CancellationToken ct = default) =>
        Task.FromResult(new OperationResult(true, "ExtendSurface", "ExtendSurface_1"));
    public Task<OperationResult> IntersectSurfacesAsync(IntersectSurfacesRequest request, CancellationToken ct = default) =>
        Task.FromResult(new OperationResult(true, "IntersectSurfaces", "IntersectSurface_1"));
    public Task<OperationResult> SplitCurveAsync(SplitCurveRequest request, CancellationToken ct = default) =>
        Task.FromResult(new OperationResult(true, "SplitCurve", "SplitCurve_1"));
    public Task<OperationResult> CreateIntersectionCurveAsync(IntersectionCurveRequest request, CancellationToken ct = default) =>
        Task.FromResult(new OperationResult(true, "IntersectionCurve", "IntersectionCurve_1"));
    public Task<OperationResult> CreateDerivedCurveAsync(DerivedCurveRequest request, CancellationToken ct = default) =>
        Task.FromResult(new OperationResult(true, "DerivedCurve", "DerivedCurve_1"));
    public Task<OperationResult> CreateCrossCurveAsync(CrossCurveRequest request, CancellationToken ct = default) =>
        Task.FromResult(new OperationResult(true, "CrossCurve", "CrossCurve_1"));
    public Task<OperationResult> CreateIsoclineCurveAsync(IsoclineCurveRequest request, CancellationToken ct = default) =>
        Task.FromResult(new OperationResult(true, "IsoclineCurve", "IsoclineCurve_1"));

    public Task<OperationResult> AddWeldSymbolAsync(WeldSymbolRequest request, CancellationToken ct = default) =>
        Task.FromResult(new OperationResult(true, "WeldSymbol", "WeldSymbol_1"));
    public Task<OperationResult> AddDatumTargetAsync(DatumTargetRequest request, CancellationToken ct = default) =>
        Task.FromResult(new OperationResult(true, "DatumTarget", "DatumTarget_1"));
    public Task<OperationResult> AddEdgeConditionSymbolAsync(EdgeConditionSymbolRequest request, CancellationToken ct = default) =>
        Task.FromResult(new OperationResult(true, "EdgeCondition", "EdgeCondition_1"));
    public Task<OperationResult> AddDraftBendTableAsync(DraftBendTableRequest request, CancellationToken ct = default) =>
        Task.FromResult(new OperationResult(true, "DraftBendTable", "DraftBendTable_1"));

    public Task<OperationResult> AddPmiLinearDimensionAsync(PmiLinearDimensionRequest request, CancellationToken ct = default) =>
        Task.FromResult(new OperationResult(true, "PmiDim", "PMIDim_1"));
    public Task<OperationResult> AddPmiFeatureControlFrameAsync(PmiFeatureControlFrameRequest request, CancellationToken ct = default) =>
        Task.FromResult(new OperationResult(true, "PmiFCF", "PMI_FCF_1"));
    public Task<OperationResult> AddPmiDatumFrameAsync(PmiDatumFrameRequest request, CancellationToken ct = default) =>
        Task.FromResult(new OperationResult(true, "PmiDatum", "PMI_Datum_1"));
    public Task<OperationResult> AddPmiCalloutAsync(PmiCalloutRequest request, CancellationToken ct = default) =>
        Task.FromResult(new OperationResult(true, "PmiCallout", "PMI_Callout_1"));
    public Task<OperationResult> AddPmiSurfaceFinishAsync(PmiSurfaceFinishRequest request, CancellationToken ct = default) =>
        Task.FromResult(new OperationResult(true, "PmiSurfaceFinish", "PMI_SurfaceFinish_1"));
    public Task<OperationResult> AddPmiWeldSymbolAsync(PmiWeldSymbolRequest request, CancellationToken ct = default) =>
        Task.FromResult(new OperationResult(true, "PmiWeld", "PMI_Weld_1"));

    public Task<OperationResult> ExtrudeTextAsync(ExtrudeTextRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var f = AddFeature(request.IsCutout ? "TextCutout" : "TextProtrusion");
        return Task.FromResult(new OperationResult(true, $"Extruded text '{request.Text}'.", f.Name));
    }

    public Task<OperationResult> ExtrudeSketchAsync(ExtrudeSketchRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var f = AddFeature(request.IsCutout ? "SketchCutout" : "SketchProtrusion");
        _callLog.Add($"ExtrudeSketch({request.Segments.Count}segs,cut={request.IsCutout},side={request.ProfileSide})");
        return Task.FromResult(new OperationResult(true, $"Extruded {request.Segments.Count}-segment sketch ({request.ProfileSide}).", f.Name));
    }

    public Task<IReadOnlyList<FaceStyleInfo>> ListFaceStylesAsync(CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<FaceStyleInfo>>([new(1, "Teal", 0.0, 0.5, 0.5), new(2, "Gold", 0.85, 0.68, 0.12)]);

    public Task<OperationResult> SetFaceStyleAsync(FaceStyleRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        return Task.FromResult(new OperationResult(true, $"Applied style '{request.StyleName}' to {request.Target}.", request.FeatureName));
    }

    private readonly List<WireHarnessConductorInfo> _wireConductors = [];

    public Task<OperationResult> AddWireHarnessConductorAsync(WireHarnessConductorRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        string wireName = string.IsNullOrWhiteSpace(request.Name) ? $"Wire {_wireConductors.Count + 1}" : request.Name.Trim();
        var f = AddFeature(wireName);
        int colorRef = request.Red.HasValue && request.Green.HasValue && request.Blue.HasValue
            ? (int)Math.Round(request.Red.Value * 255.0) | ((int)Math.Round(request.Green.Value * 255.0) << 8) | ((int)Math.Round(request.Blue.Value * 255.0) << 16)
            : 255;
        _wireConductors.Add(new WireHarnessConductorInfo(
            _wireConductors.Count + 1,
            wireName,
            "Wire",
            request.Description,
            120.0,
            120.0 + request.AddedLengthMm,
            request.OuterDiameterMm,
            colorRef));
        string suffix = request.AddedLengthMm > 0 ? $",+{request.AddedLengthMm}mm" : string.Empty;
        _callLog.Add($"AddWireHarnessConductor({request.Description},{request.WaypointsMm.Count}pts{suffix})");
        return Task.FromResult(new OperationResult(true, $"Routed {request.Description} ({request.WaypointsMm.Count} waypoints).", f.Name));
    }

    public Task<WireHarnessSummary> ListWireHarnessAsync(CancellationToken ct = default)
    {
        EnsureActiveDoc();
        if (_wireConductors.Count == 0)
            return Task.FromResult(new WireHarnessSummary(1, 1, [new(1, "Wire 1", "Wire", "18AWG", 120.0, 120.0, 3.0, 255)]));
        return Task.FromResult(new WireHarnessSummary(_wireConductors.Count, 1, [.. _wireConductors]));
    }

    public Task<OperationResult> SetAssemblyRelationRangeAsync(int relationIndex, double rangeLow, double rangeHigh, bool enabled = true, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"SetRelationRange(#{relationIndex},[{rangeLow},{rangeHigh}],en={enabled})");
        return Task.FromResult(new OperationResult(true, $"Range [{rangeLow}, {rangeHigh}] set on relation #{relationIndex}.", $"Relation_{relationIndex}"));
    }

    public Task<OperationResult> MoveToSynchronousAsync(string? featureName = null, bool extendSelection = true, bool ignoreWarnings = true, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"MoveToSynchronous({featureName ?? "all"})");
        return Task.FromResult(new OperationResult(true, "Moved to Synchronous mode.", featureName ?? "Feature_1"));
    }

    public Task<OperationResult> SyncMoveFacesAsync(SyncMoveFacesRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"SyncMoveFaces({request.FaceIndices.Count}faces,d={request.DistanceMm})");
        return Task.FromResult(new OperationResult(true, $"Moved {request.FaceIndices.Count} face(s) by {request.DistanceMm} mm.", "SyncLinearMove"));
    }

    public Task<OperationResult> SyncRotateFacesAsync(SyncRotateFacesRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"SyncRotateFaces({request.FaceIndices.Count}faces,deg={request.AngleDeg})");
        return Task.FromResult(new OperationResult(true, $"Rotated {request.FaceIndices.Count} face(s) by {request.AngleDeg} deg.", "SyncRotate"));
    }

    public Task<OperationResult> SyncRadiateFacesAsync(SyncRadiateFacesRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"SyncRadiateFaces({request.FaceIndices.Count}faces,dr={request.DeltaRadiusMm})");
        return Task.FromResult(new OperationResult(true, $"Radiated {request.FaceIndices.Count} face(s) by {request.DeltaRadiusMm} mm.", "SyncRadiate"));
    }

    public Task<OperationResult> BatchExtrudePolygonsAsync(BatchExtrudePolygonsRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("BatchExtrude");
        _callLog.Add($"BatchExtrude(file={request.SlicesFilePath ?? "inline"},count={request.Slices?.Count ?? 0})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> VariableFilletEdgesAsync(VariableFilletRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("VariableRound");
        _callLog.Add($"VariableFillet(edge={request.EdgeIndex},r={request.StartRadiusMm}->{request.EndRadiusMm})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> FaceBlendAsync(FaceBlendRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("FaceBlend");
        _callLog.Add($"FaceBlend({request.Face1Index},{request.Face2Index},r={request.RadiusMm})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> ProjectCurveToFaceAsync(ProjectCurveToFaceRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("ProjectedCurve");
        _callLog.Add($"ProjectCurveToFace({request.ShapeType},faces={request.TargetFaceIndices.Count})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> SplitFaceAsync(SplitFaceRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("SplitFace");
        _callLog.Add($"SplitFace(faces={request.TargetFaceIndices.Count})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> OffsetFaceAsync(OffsetFaceRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("FaceOffset");
        _callLog.Add($"OffsetFace(faces={request.FaceIndices.Count},d={request.DistanceMm})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> ImportMeshAsync(ImportMeshRequest request, CancellationToken ct = default)
    {
        _docCounter++;
        _activeDoc = Path.GetFileNameWithoutExtension(request.FilePath) + ".par";
        _features.Clear();
        _callLog.Add($"ImportMesh({Path.GetFileName(request.FilePath)})");
        return Task.FromResult(new OperationResult(true, _activeDoc, _activeDoc));
    }

    public Task<OperationResult> RepairMeshAsync(MeshRepairRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"RepairMesh(fill={request.FillHoles},{request.FillHoleType})");
        return Task.FromResult(new OperationResult(true, "RepairedMesh", "MeshBody"));
    }

    public Task<OperationResult> ExtractMeshSectionsAsync(ExtractMeshSectionsRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"ExtractMeshSections({request.StartOffsetMm}..{request.EndOffsetMm}@{request.StepMm})");
        return Task.FromResult(new OperationResult(true, "MeshSections", "MeshSections"));
    }

    public Task<OperationResult> GroupFeaturesAsync(GroupFeaturesRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"GroupFeatures({request.GroupName})");
        return Task.FromResult(new OperationResult(true, request.GroupName, request.GroupName));
    }

    public Task<IReadOnlyList<FeatureGroupInfo>> ListFeatureGroupsAsync(string? bodyNameOrIndex = null, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"ListFeatureGroups(body={bodyNameOrIndex})");
        return Task.FromResult<IReadOnlyList<FeatureGroupInfo>>([]);
    }

    public Task<OperationResult> UngroupFeaturesAsync(string groupNameOrIndex, string? bodyNameOrIndex = null, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"UngroupFeatures({groupNameOrIndex})");
        return Task.FromResult(new OperationResult(true, groupNameOrIndex, groupNameOrIndex));
    }

    public Task<OperationResult> CleanupFailedFeaturesAsync(bool dryRun = false, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"CleanupFailedFeatures(dryRun={dryRun})");
        return Task.FromResult(new OperationResult(true, "CleanupFailedFeatures", null));
    }

    public Task<OperationResult> CreateSketchAsync(CreateSketchRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        string name = string.IsNullOrWhiteSpace(request.Name) ? $"Sketch_{_features.Count + 1}" : request.Name.Trim();
        _callLog.Add($"CreateSketch({name})");
        return Task.FromResult(new OperationResult(true, name, name));
    }

    public Task<OperationResult> BatchCreateSketchesAsync(BatchCreateSketchesRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"BatchCreateSketches(count={request.Sketches?.Count ?? 0})");
        return Task.FromResult(new OperationResult(true, "BatchSketches", "BatchSketches"));
    }

    public Task<IReadOnlyList<SketchInfo>> ListSketchesAsync(CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add("ListSketches()");
        return Task.FromResult<IReadOnlyList<SketchInfo>>([]);
    }

    public Task<OperationResult> SetSketchVisibleAsync(SetSketchVisibleRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"SetSketchVisible(visible={request.Visible},all={request.All})");
        return Task.FromResult(new OperationResult(true, "SetSketchVisible", null));
    }

    public Task<OperationResult> RenameSketchAsync(string sketchNameOrIndex, string newName, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"RenameSketch({sketchNameOrIndex}->{newName})");
        return Task.FromResult(new OperationResult(true, newName, newName));
    }

    public Task<OperationResult> DeleteSketchAsync(string sketchNameOrIndex, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"DeleteSketch({sketchNameOrIndex})");
        return Task.FromResult(new OperationResult(true, sketchNameOrIndex, sketchNameOrIndex));
    }

    public Task<OperationResult> ExtrudeFromSketchAsync(ExtrudeFromSketchRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature(request.IsCutout ? "ExtrudedCutout" : "ExtrudedProtrusion");
        _callLog.Add($"ExtrudeFromSketch({request.SketchNameOrIndex ?? string.Join(",", request.SketchNamesOrIndices ?? [])})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> LoftFromSketchesAsync(LoftFromSketchesRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature(request.IsCutout ? "LoftedCutout" : "LoftedProtrusion");
        _callLog.Add($"LoftFromSketches(count={request.SketchNamesOrIndices.Count})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> BlueSurfFromSketchesAsync(BlueSurfFromSketchesRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"BlueSurfFromSketches(count={request.SketchNamesOrIndices.Count})");
        return Task.FromResult(new OperationResult(true, "BlueSurf_1", "BlueSurf_1"));
    }

    // === Tier 7 (#4): Family of Parts, Part Configurations, Adjustable Parts & Divided/Derived Parts ===

    public Task<PartFamilyResult> ManagePartFamilyAsync(PartFamilyRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"ManagePartFamily({request.Action},member={request.MemberName})");
        return Task.FromResult(new PartFamilyResult(true, false, false, [], [], $"PartFamily {request.Action}"));
    }

    public Task<PartConfigurationResult> ManagePartConfigurationAsync(PartConfigAction action, string? name = null, string? newName = null, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"ManagePartConfiguration({action},name={name},newName={newName})");
        return Task.FromResult(new PartConfigurationResult(["Default"], $"PartConfig {action}"));
    }

    public Task<AdjustablePartInfo> GetAdjustablePartAsync(CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add("GetAdjustablePart()");
        return Task.FromResult(new AdjustablePartInfo(false, false, [], "Listed adjustable part."));
    }

    public Task<AdjustablePartInfo> SetAdjustablePartAsync(SetAdjustablePartRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"SetAdjustablePart(clear={request.ClearAll},count={request.Variables?.Count ?? 0},adjustToFit={request.AdjustToFit})");
        return Task.FromResult(new AdjustablePartInfo(!request.ClearAll, request.AdjustToFit ?? false, [], "Updated adjustable part."));
    }

    public Task<DividedPartListResult> ManageDividedPartAsync(DividedPartRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"ManageDividedPart({request.Action},index={request.DividedPartIndex})");
        return Task.FromResult(new DividedPartListResult([], $"DividedPart {request.Action}"));
    }

    public Task<OperationResult> SaveMirrorPartAsync(SaveMirrorPartRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"SaveMirrorPart({Path.GetFileName(request.OutputPath)},link={request.LinkToOriginal})");
        return Task.FromResult(new OperationResult(true, $"Saved mirror part to {request.OutputPath}"));
    }

    public Task<OperationResult> InsertCopiedPartAsync(InsertCopiedPartRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("CopiedPart");
        _callLog.Add($"InsertCopiedPart({Path.GetFileName(request.SourceFilePath)},member={request.FamilyOfPartsMember})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<IReadOnlyList<CopiedPartInfo>> ListCopiedPartsAsync(CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add("ListCopiedParts()");
        return Task.FromResult<IReadOnlyList<CopiedPartInfo>>([]);
    }

    public Task<OperationResult> ManageCopiedPartAsync(ManageCopiedPartRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"ManageCopiedPart({request.Action},{request.CopiedPartNameOrIndex})");
        return Task.FromResult(new OperationResult(true, $"CopiedPart {request.Action}"));
    }

    public Task<OperationResult> PatternPartAsync(PatternPartRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("PatternBody");
        _callLog.Add($"PatternPart({request.Mode})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    // === Tier 7 (#5): Advanced Sheet Metal Completeness ===

    public Task<OperationResult> AddLoftedFlangeAsync(LoftedFlangeRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("LoftedFlange");
        _callLog.Add($"AddLoftedFlange({request.Sections.Count})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> AddMultiEdgeFlangeAsync(MultiEdgeFlangeRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("MultiEdgeFlange");
        _callLog.Add($"AddMultiEdgeFlange({request.EdgeIndices.Count},{request.LengthMm})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> AddSheetMetalDrawnCutoutAsync(SheetMetalDrawnCutoutRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("DrawnCutout");
        _callLog.Add($"AddSheetMetalDrawnCutout({request.ShapeType},{request.DepthMm})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> AddBreakCornerAsync(BreakCornerRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("BreakCorner");
        _callLog.Add($"AddBreakCorner({request.CornerType},{request.SetbackOrRadiusMm})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> AddSheetMetalBendAsync(SheetMetalBendRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("InsertBend");
        _callLog.Add($"AddSheetMetalBend({request.BendAngleDeg},{request.BendLocation})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> ChangeBendAngleAsync(ChangeBendAngleRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("ChangeBendAngle");
        _callLog.Add($"ChangeBendAngle({request.IncludedAngleDeg})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> AddBendBulgeReliefAsync(BendBulgeReliefRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("BendBulgeRelief");
        _callLog.Add($"AddBendBulgeRelief({request.Shape},{request.RadiusMm})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> AddTabAndSlotAsync(TabAndSlotRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("TabAndSlot");
        _callLog.Add($"AddTabAndSlot({request.TabEdgeIndex},{request.SlotFaceIndex},{request.NumberOfTabs})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> MatchFlangeFaceAsync(MatchFlangeFaceRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("MatchFlangeFace");
        _callLog.Add($"MatchFlangeFace({request.FlangeFaceIndex},{request.OffsetMm})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> DeleteSheetMetalFacesAsync(DeleteSheetMetalFaceType deleteType, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("DelSMFace");
        _callLog.Add($"DeleteSheetMetalFaces({deleteType})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> AddRipEdgesAsync(RipEdgesRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("RipEdge");
        _callLog.Add($"AddRipEdges({request.EdgeIndices.Count})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> ConvertToSheetMetalAsync(ConvertToSheetMetalRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("ConvToSM");
        _callLog.Add($"ConvertToSheetMetal({request.BendReliefType})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<FlatPatternResult> ManageFlatPatternAsync(FlatPatternRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"ManageFlatPattern({request.Action})");
        bool hasLimits = request.MaxCutSizeXMm.HasValue && request.MaxCutSizeYMm.HasValue;
        bool violation = hasLimits && (100.0 > request.MaxCutSizeXMm!.Value || 80.0 > request.MaxCutSizeYMm!.Value);
        return Task.FromResult(new FlatPatternResult(
            true,
            request.Action == FlatPatternAction.Delete ? 0 : 1,
            request.Action == FlatPatternAction.Delete ? null : "Flatten_1",
            request.ModelType.ToString(),
            request.Action == FlatPatternAction.ActivateFlat,
            true,
            request.Action == FlatPatternAction.Delete ? null : 100.0,
            request.Action == FlatPatternAction.Delete ? null : 80.0,
            violation,
            request.MaxCutSizeXMm,
            request.MaxCutSizeYMm,
            $"FlatPattern {request.Action}"));
    }

    // === Tier 7 (#6): Direct Editing & Plastic/Mold Features ===

    public Task<OperationResult> ReplaceFaceAsync(ReplaceFaceRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("ReplaceFace");
        _callLog.Add($"ReplaceFace({request.FaceIndex})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> RedefineFaceAsync(RedefineFaceRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("RedefineFace");
        _callLog.Add($"RedefineFace({request.FaceIndices.Count},{request.TangencyType},{request.PatchTopology})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> ResizeHolesAsync(ResizeHolesRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("ResizeHole");
        _callLog.Add($"ResizeHoles({request.FaceIndices.Count},{request.DiameterMm})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> ResizeRoundsAsync(ResizeRoundsRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("ResizeRound");
        _callLog.Add($"ResizeRounds({request.FaceIndices.Count},{request.RadiusMm})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> ResizeBendsAsync(ResizeBendsRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("ResizeBend");
        _callLog.Add($"ResizeBends({request.FaceIndices.Count},{request.RadiusMm})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> DeleteHolesAsync(DeleteHolesRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("DeleteHole");
        _callLog.Add($"DeleteHoles({request.FaceIndex?.ToString() ?? $"th:{request.ThresholdDiameterMm}"})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> DeleteBlendAsync(DeleteBlendRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("DeleteBlend");
        _callLog.Add($"DeleteBlend({request.FaceIndex})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> DeleteRegionAsync(DeleteRegionRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("DeleteRegion");
        _callLog.Add($"DeleteRegion({request.BoundaryEdgeIndex},{request.SideIndicatorFaceIndex})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> OffsetEdgeAsync(OffsetEdgeRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("OffsetEdge");
        _callLog.Add($"OffsetEdge({request.EdgeIndex},{request.FaceIndex},{request.OffsetDistanceMm})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<LiveSectionResult> ManageLiveSectionAsync(LiveSectionRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"ManageLiveSection({request.Action})");
        IReadOnlyList<LiveSectionInfo> list = request.Action == LiveSectionAction.Delete
            ? []
            : [new LiveSectionInfo(1, "Live Section_1", 4, true, "OK")];
        return Task.FromResult(new LiveSectionResult(list.Count, list, $"LiveSection {request.Action}"));
    }

    public Task<OperationResult> AddMountingBossAsync(MountingBossRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("MountingBoss");
        _callLog.Add($"AddMountingBoss({request.LocationsMm.Count},{request.BossDiameterMm})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> AddVentAsync(VentRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("Vent");
        _callLog.Add($"AddVent({request.BoundaryShape},{request.ExtentType})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> AddLipAsync(LipRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature(request.LipType.ToString());
        _callLog.Add($"AddLip({request.LipType},{request.EdgeIndices.Count})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> AddEmbossAsync(EmbossRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("Emboss");
        _callLog.Add($"AddEmboss({request.TargetBody},{request.ToolBodies.Count})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> AddEnclosureAsync(EnclosureRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"AddEnclosure({request.ShapeType},{request.BodyName})");
        return Task.FromResult(new OperationResult(true, request.BodyName, request.BodyName));
    }

    public Task<OperationResult> AddPartingSurfaceAsync(PartingSurfaceRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("PartingSurface");
        _callLog.Add($"AddPartingSurface({request.EdgeIndices.Count},{request.DistanceMm})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> AddPartingSplitAsync(PartingSplitRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("PartingSplit");
        _callLog.Add($"AddPartingSplit({request.FaceIndices.Count})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    // === Tier 7 (#28): Top-Down Assembly Layouts & Sketch Blocks ===

    public Task<OperationResult> CreateAssemblyLayoutAsync(CreateAssemblyLayoutRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"CreateAssemblyLayout({request.Plane},{request.IsComponentLayout})");
        return Task.FromResult(new OperationResult(true, "Layout_1", request.Name ?? "Layout_1"));
    }

    public Task<IReadOnlyList<AssemblyLayoutInfo>> ListAssemblyLayoutsAsync(CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add("ListAssemblyLayouts()");
        return Task.FromResult<IReadOnlyList<AssemblyLayoutInfo>>([new AssemblyLayoutInfo(1, "Sketch_1", "Top (xy)", 4, 1, 0, 0, true, "OK")]);
    }

    public Task<OperationResult> ManageAssemblyLayoutAsync(ManageAssemblyLayoutRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"ManageAssemblyLayout({request.Action},{request.NameOrIndex})");
        return Task.FromResult(new OperationResult(true, $"{request.Action}", request.NewName ?? request.NameOrIndex));
    }

    public Task<ComponentSketchResult> ManageComponentSketchAsync(ComponentSketchRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"ManageComponentSketch({request.Action})");
        IReadOnlyList<ComponentSketchInfo> list = request.Action == ComponentSketchAction.Delete
            ? []
            : [new ComponentSketchInfo(1, "Top (xy)", 1, 0, 1, 0)];
        return Task.FromResult(new ComponentSketchResult(list.Count, list, $"ComponentSketch {request.Action}"));
    }

    public Task<OperationResult> CreateSketchBlockAsync(CreateSketchBlockRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"CreateSketchBlock({request.Name ?? request.ImportFilePath})");
        return Task.FromResult(new OperationResult(true, request.Name ?? "ImportedBlock", request.Name ?? "ImportedBlock"));
    }

    public Task<IReadOnlyList<SketchBlockInfo>> ListSketchBlocksAsync(CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add("ListSketchBlocks()");
        return Task.FromResult<IReadOnlyList<SketchBlockInfo>>([new SketchBlockInfo(1, "Block1", "View1", ["View1"], 0, true, 4, 0)]);
    }

    public Task<OperationResult> ManageSketchBlockAsync(ManageSketchBlockRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"ManageSketchBlock({request.Action},{request.BlockNameOrIndex})");
        return Task.FromResult(new OperationResult(true, $"{request.Action}", request.NewName ?? request.ViewName ?? request.BlockNameOrIndex));
    }

    public Task<OperationResult> AddSketchBlockLabelAsync(AddSketchBlockLabelRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"AddSketchBlockLabel({request.BlockNameOrIndex},{request.LabelName})");
        return Task.FromResult(new OperationResult(true, request.LabelName, request.LabelName));
    }

    public Task<OperationResult> PlaceSketchBlockAsync(PlaceSketchBlockRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"PlaceSketchBlock({request.BlockName},{request.Scale},{request.RotationDeg})");
        return Task.FromResult(new OperationResult(true, $"{request.BlockName}_1", $"{request.BlockName}_1"));
    }

    public Task<SketchBlockOccurrenceResult> ManageSketchBlockOccurrenceAsync(ManageSketchBlockOccurrenceRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"ManageSketchBlockOccurrence({request.Action})");
        IReadOnlyList<SketchBlockOccurrenceInfo> list = request.Action is SketchBlockOccurrenceAction.Delete or SketchBlockOccurrenceAction.Unblock
            ? []
            : [new SketchBlockOccurrenceInfo(1, "Block1_1", "Block1", "View1", request.OriginXMm ?? 0, request.OriginYMm ?? 0, request.Scale ?? 1, request.RotationDeg ?? 0, [])];
        return Task.FromResult(new SketchBlockOccurrenceResult(list.Count, list, $"Occurrence {request.Action}"));
    }

    public Task<OperationResult> AddAssemblyExtrudedCutoutAsync(AssemblyExtrudedCutoutRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("AssemblyExtrudedCutout");
        _callLog.Add($"AddAssemblyExtrudedCutout({request.Shape},{request.ExtentType})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> AddAssemblyHoleAsync(AssemblyHoleRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("AssemblyHole");
        _callLog.Add($"AddAssemblyHole({request.HoleType},D={request.DiameterMm})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> AddAssemblyRevolvedCutoutAsync(AssemblyRevolvedCutoutRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("AssemblyRevolvedCutout");
        _callLog.Add($"AddAssemblyRevolvedCutout({request.AngleDeg})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> AddAssemblyExtrudedProtrusionAsync(AssemblyExtrudedProtrusionRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("AssemblyExtrudedProtrusion");
        _callLog.Add($"AddAssemblyExtrudedProtrusion({request.Shape},depth={request.DepthMm})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> AddAssemblyRevolvedProtrusionAsync(AssemblyRevolvedProtrusionRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("AssemblyRevolvedProtrusion");
        _callLog.Add($"AddAssemblyRevolvedProtrusion({request.AngleDeg})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> PatternAssemblyFeatureAsync(AssemblyFeaturePatternRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("AssemblyPattern");
        _callLog.Add($"PatternAssemblyFeature({request.Mode})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> MirrorAssemblyFeatureAsync(AssemblyFeatureMirrorRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("AssemblyMirror");
        _callLog.Add($"MirrorAssemblyFeature({request.MirrorPlane})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<IReadOnlyList<AssemblyFeatureInfo>> ListAssemblyFeaturesAsync(CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add("ListAssemblyFeatures()");
        return Task.FromResult<IReadOnlyList<AssemblyFeatureInfo>>([new AssemblyFeatureInfo(1, "Cutout 1", "AssemblyFeaturesExtrudedCutouts", "AssemblyExtrudedCutout", "OK", false, false, 1, null)]);
    }

    public Task<OperationResult> ManageAssemblyFeatureAsync(ManageAssemblyFeatureRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"ManageAssemblyFeature({request.Action},{request.FeatureName})");
        return Task.FromResult(new OperationResult(true, $"{request.Action}", request.FeatureName));
    }

    public Task<AssemblyBodyResult> ManageAssemblyBodyAsync(ManageAssemblyBodyRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"ManageAssemblyBody({request.Action},{request.NameOrIndex})");
        return Task.FromResult(new AssemblyBodyResult(1, [new AssemblyBodyInfo(1, "Protrusion 1", "GenericAssemblyBody", request.Visible ?? true, "", 7853.98, 3, 2, null, null)], $"AssemblyBody {request.Action}"));
    }

    // === Tier 8 (#8): Assembly & Part Weldments ===

    public Task<WeldmentConfigResult> ConfigureWeldmentAsync(ConfigureWeldmentRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"ConfigureWeldment(enabled={request.Enabled},mat={request.BeadMaterial},density={request.BeadDensityKgPerM3})");
        return Task.FromResult(new WeldmentConfigResult(request.Enabled ?? true, request.BeadMaterial ?? "Steel", request.BeadDensityKgPerM3 ?? 7850.0, 0, 0));
    }

    public Task<OperationResult> AddFilletWeldAsync(FilletWeldRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("FilletWeld");
        _callLog.Add($"AddFilletWeld(base={request.BaseFaces.Count},target={request.TargetFaces.Count},t={request.BaseThicknessMm})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> AddGrooveWeldAsync(GrooveWeldRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("GrooveWeld");
        _callLog.Add($"AddGrooveWeld(base={request.BaseFaceIndex},target={request.TargetFaceIndex})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> AddStitchWeldAsync(StitchWeldRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("StitchWeld");
        _callLog.Add($"AddStitchWeld(bead={request.BeadBodyNameOrIndex},mode={request.Mode},L={request.BeadLengthMm},G={request.GapLengthMm})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<OperationResult> AddLabelWeldAsync(LabelWeldRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        var feat = AddFeature("LabelWeld");
        _callLog.Add($"AddLabelWeld(edges={request.Edges.Count},top={request.LabelWeld?.TopType})");
        return Task.FromResult(new OperationResult(true, feat.Name, feat.Name));
    }

    public Task<IReadOnlyList<WeldFeatureInfo>> ListWeldsAsync(CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add("ListWelds()");
        return Task.FromResult<IReadOnlyList<WeldFeatureInfo>>([
            new WeldFeatureInfo(1, "Fillet Weld 1", WeldKind.Fillet, "Part", 1, "Model_1", "OK", false, false, null, "Fillet Weld 1", 500.0, null)
        ]);
    }

    public Task<OperationResult> ManageWeldAsync(ManageWeldRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"ManageWeld({request.Action},{request.WeldName})");
        return Task.FromResult(new OperationResult(true, $"{request.Action}", request.WeldName));
    }

    // === Tier 8 (#9): Assembly Architecture & Component Management ===

    public Task<AdjustableOccurrenceResult> ManageAdjustableOccurrenceAsync(ManageAdjustableOccurrenceRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"ManageAdjustableOccurrence({request.Action},{request.OccurrenceName})");
        return Task.FromResult(new AdjustableOccurrenceResult(request.OccurrenceName, request.Action != AdjustableOccurrenceAction.Remove, request.AdjustToFit ?? false, false, null, [], $"{request.Action}"));
    }

    public Task<FastenerSystemListResult> ManageFastenerSystemsAsync(ManageFastenerSystemsRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"ManageFastenerSystems({request.Action},{request.NameOrIndex})");
        return Task.FromResult(new FastenerSystemListResult(0, [], $"{request.Action}"));
    }

    public Task<VirtualComponentResult> ManageVirtualComponentAsync(ManageVirtualComponentRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"ManageVirtualComponent({request.Action},{request.Name})");
        return Task.FromResult(new VirtualComponentResult(0, [], $"{request.Action}"));
    }

    public Task<InternalComponentResult> ManageInternalComponentAsync(ManageInternalComponentRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"ManageInternalComponent({request.Action},{request.NameOrIndex})");
        return Task.FromResult(new InternalComponentResult(0, [], $"{request.Action}"));
    }

    public Task<AssemblyZoneResult> ManageAssemblyZoneAsync(ManageAssemblyZoneRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"ManageAssemblyZone({request.Action},{request.Name})");
        return Task.FromResult(new AssemblyZoneResult(0, null, [], $"{request.Action}"));
    }

    public Task<AssemblyGroupResult> ManageAssemblyGroupAsync(ManageAssemblyGroupRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"ManageAssemblyGroup({request.Action},{request.GroupName})");
        return Task.FromResult(new AssemblyGroupResult(0, [], $"{request.Action}"));
    }

    public Task<SimplifiedAssemblyResult> ManageSimplifiedAssemblyAsync(ManageSimplifiedAssemblyRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"ManageSimplifiedAssembly({request.Action})");
        return Task.FromResult(new SimplifiedAssemblyResult(0, false, false, false, [], request.FilePath, $"{request.Action}"));
    }

    public Task<AssemblyQueryResult> ManageAssemblyQueryAsync(ManageAssemblyQueryRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"ManageAssemblyQuery({request.Action},{request.Name})");
        return Task.FromResult(new AssemblyQueryResult(0, [], $"{request.Action}"));
    }

    public Task<ItemNumbersResult> ManageItemNumbersAsync(ManageItemNumbersRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"ManageItemNumbers({request.Action})");
        return Task.FromResult(new ItemNumbersResult("Toplevel", false, 1, 1, 1, null, [], $"{request.Action}"));
    }

    public Task<AssemblyCopyResult> ManageAssemblyCopyAsync(ManageAssemblyCopyRequest request, CancellationToken ct = default)
    {
        EnsureActiveDoc();
        _callLog.Add($"ManageAssemblyCopy({request.Action},{request.CopyName})");
        return Task.FromResult(new AssemblyCopyResult(0, [], $"{request.Action}"));
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private void EnsureActiveDoc()
    {
        if (_activeDoc is null) throw new InvalidOperationException("No active document.");
    }

    private FeatureInfo AddFeature(string type)
    {
        _isDirty = true;
        var f = new FeatureInfo(_features.Count + 1, $"{type}_{_features.Count + 1}", type, false);
        _features.Add(f);
        return f;
    }
}
