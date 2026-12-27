using CadMcp.Core.Models;

namespace CadMcp.Core.Abstractions;

/// <summary>
/// Backend-agnostic CAD automation contract.
/// Implemented by SolidEdgeBackend (Windows COM / Siemens Parasolid) and designed so any
/// Parasolid or B-rep CAD application can implement the same MCP tool contract.
/// All linear dimensions are in millimeters (mm) and angles in degrees (deg).
/// </summary>
public interface ICadBackend : IAsyncDisposable
{
    Task<CadSessionStatus> ConnectAsync(bool launchIfNotRunning = true, bool visible = true, CancellationToken ct = default);
    Task<CadSessionStatus> ConnectAsync(bool launchIfNotRunning, bool visible, bool isolatedInstance, CancellationToken ct = default) =>
        ConnectAsync(launchIfNotRunning, visible, ct);
    Task<CadSessionStatus> GetStatusAsync(CancellationToken ct = default);

    // Document lifecycle
    Task<DocumentInfo> CreateNewPartAsync(string? templatePath = null, CancellationToken ct = default);
    Task<DocumentInfo> OpenDocumentAsync(string filePath, CancellationToken ct = default);
    Task<DocumentInfo> SelectDocumentAsync(string documentNameOrPath, CancellationToken ct = default);
    Task<OperationResult> SaveDocumentAsync(string? filePath = null, CancellationToken ct = default);
    Task<CloseDocumentResult> CloseDocumentAsync(bool saveChanges = false, CancellationToken ct = default);
    Task<CloseDocumentResult> CloseDocumentAsync(bool saveChanges, bool forceDiscard, CancellationToken ct = default);
    Task<IReadOnlyList<DocumentInfo>> ListOpenDocumentsAsync(CancellationToken ct = default);

    // Variables & Expressions
    Task<IReadOnlyList<CadVariableInfo>> ListVariablesAsync(CancellationToken ct = default);
    Task<OperationResult> SetVariableAsync(string name, string formulaOrValue, CancellationToken ct = default);
    Task<OperationResult> AddVariableAsync(string name, string formulaOrValue, string units = "mm", CancellationToken ct = default);

    // Core 3D Modeling Features
    Task<OperationResult> ExtrudeBoxAsync(ExtrudeBoxRequest request, CancellationToken ct = default);
    Task<OperationResult> ExtrudeCylinderAsync(ExtrudeCylinderRequest request, CancellationToken ct = default);
    Task<OperationResult> ExtrudePolygonAsync(SketchPolygonRequest sketch, double depthMm, ExtrudeDirection direction = ExtrudeDirection.Positive, bool isCutout = false, CancellationToken ct = default);
    Task<OperationResult> ExtrudeSlotAsync(ExtrudeSlotRequest request, CancellationToken ct = default);
    Task<OperationResult> ExtrudeSplineAsync(ExtrudeSplineRequest request, CancellationToken ct = default);
    Task<OperationResult> RevolveProfileAsync(RevolveProfileRequest request, CancellationToken ct = default);
    Task<OperationResult> CreateHoleAsync(HoleRequest request, CancellationToken ct = default);

    // Topology Query & Selective Edge Finishing (P0)
    Task<IReadOnlyList<FaceTopologyInfo>> QueryFacesAsync(string? geometryFilter = null, CancellationToken ct = default);
    Task<IReadOnlyList<EdgeTopologyInfo>> QueryEdgesAsync(string? geometryFilter = null, double? minLengthMm = null, double? maxLengthMm = null, CancellationToken ct = default);
    Task<OperationResult> AddFilletAllEdgesAsync(double radiusMm, CancellationToken ct = default);
    Task<OperationResult> FilletEdgesAsync(IReadOnlyList<int> edgeIndices, double radiusMm, CancellationToken ct = default);
    Task<OperationResult> AddChamferAllEdgesAsync(double setbackMm, CancellationToken ct = default);
    Task<OperationResult> ChamferEdgesAsync(IReadOnlyList<int> edgeIndices, double setbackMm, double? setback2Mm = null, int? referenceFaceIndex = null, CancellationToken ct = default);

    // Patterns & Mirror (P0)
    Task<OperationResult> CircularPatternAsync(CircularPatternRequest request, CancellationToken ct = default);
    Task<OperationResult> LinearPatternAsync(LinearPatternRequest request, CancellationToken ct = default);
    Task<OperationResult> MirrorFeaturesAsync(MirrorFeaturesRequest request, CancellationToken ct = default);
    Task<OperationResult> MirrorBodyAsync(PlaneReference mirrorPlane, double planeOffsetMm = 0, string? bodyNameOrIndex = null, bool removeOriginal = false, CancellationToken ct = default);

    // Advanced Solid Features: Loft, Sweep, Shell, Draft, Ribs, Datum Planes (P1)
    Task<OperationResult> LoftProfilesAsync(LoftRequest request, CancellationToken ct = default);
    Task<OperationResult> SweepProfileAsync(SweepProfileRequest request, CancellationToken ct = default);
    Task<OperationResult> ShellBodyAsync(double wallThicknessMm, IReadOnlyList<int>? openFaceIndices = null, bool outward = false, string? openFaceSelector = null, IReadOnlyList<UniqueFaceThickness>? uniqueFaceThicknesses = null, CancellationToken ct = default);
    Task<OperationResult> AddDraftAsync(PlaneReference draftPlane, IReadOnlyList<int> faceIndices, double angleDegrees, CancellationToken ct = default);
    Task<OperationResult> AddRibAsync(RibRequest request, CancellationToken ct = default);
    Task<OperationResult> CreateDatumPlaneAsync(PlaneReference basePlane, double offsetMm = 0, double? angleDegrees = null, string? name = null, CancellationToken ct = default);

    // Industry-Spec Engineering Features (ISO / ANSI Threads & Involute Gears)
    Task<OperationResult> CreateThreadFeatureAsync(ThreadFeatureRequest request, CancellationToken ct = default);
    Task<OperationResult> CreateGearFeatureAsync(GearFeatureRequest request, CancellationToken ct = default);

    // Assembly Documents & Mates (P2)
    Task<DocumentInfo> CreateNewAssemblyAsync(string? templatePath = null, CancellationToken ct = default);
    Task<AssemblyOccurrenceInfo> AddAssemblyOccurrenceAsync(string filePath, double xMm = 0, double yMm = 0, double zMm = 0, CancellationToken ct = default);
    Task<IReadOnlyList<AssemblyOccurrenceInfo>> ListAssemblyOccurrencesAsync(CancellationToken ct = default);
    Task<OperationResult> AddAssemblyMateAsync(AssemblyMateRequest request, CancellationToken ct = default);

    // Sheet Metal (P2)
    Task<DocumentInfo> CreateNewSheetMetalAsync(double thicknessMm = 1.5, double bendRadiusMm = 1.5, double kFactor = 0.33, CancellationToken ct = default);
    Task<OperationResult> AddSheetMetalTabAsync(double widthMm, double depthMm, double thicknessMm = 1.5, PlaneReference plane = default, CancellationToken ct = default);
    Task<OperationResult> AddSheetMetalFlangeAsync(SheetMetalFlangeRequest request, CancellationToken ct = default);
    Task<ExportResult> ExportFlatPatternDxfAsync(string outputPath, CancellationToken ct = default);

    // 2D Engineering Drawings / Draft (P2)
    Task<DocumentInfo> CreateNewDraftAsync(string? templatePath = null, CancellationToken ct = default);
    Task<OperationResult> AddDrawingViewsAsync(DrawingViewsRequest request, CancellationToken ct = default);
    Task<ExportResult> ExportDrawingPdfAsync(string outputPath, CancellationToken ct = default);

    // Inspection & Visual Feedback
    Task<IReadOnlyList<FeatureInfo>> ListFeaturesAsync(CancellationToken ct = default);
    Task<IReadOnlyList<FeatureInfo>> ListFeaturesAsync(string? bodyNameOrIndex, CancellationToken ct = default) => ListFeaturesAsync(ct);
    Task<MassPropertiesResult> GetMassPropertiesAsync(double densityGramsPerCm3 = 7.85, CancellationToken ct = default);
    Task<BoundingBoxResult> GetBoundingBoxAsync(CancellationToken ct = default);
    Task<BoundingBoxResult> GetBoundingBoxAsync(bool includeHidden, CancellationToken ct = default) => GetBoundingBoxAsync(ct);
    Task<BoundingBoxResult> GetBoundingBoxAsync(bool includeHidden, bool includePerOccurrence, CancellationToken ct = default) => GetBoundingBoxAsync(includeHidden, ct);
    Task<OperationResult> SetCameraViewAsync(CameraPreset preset, CancellationToken ct = default);
    Task<ScreenshotResult> CaptureViewportAsync(string outputPath, int width = 1280, int height = 720, CancellationToken ct = default);

    // Interchange (Lossless Parasolid .x_t/.x_b, plus STEP/STL/3MF/OBJ/DXF)
    Task<ExportResult> ExportAsync(string outputPath, CadExportFormat format, CancellationToken ct = default);
    Task<ExportResult> ExportAsync(string outputPath, CadExportFormat format, double? chordToleranceMm, double? angleToleranceDeg, CancellationToken ct = default) =>
        ExportAsync(outputPath, format, ct);
    Task<OperationResult> ImportParasolidOrStepAsync(string filePath, CancellationToken ct = default);

    // Feature Lifecycle (Tier 1)
    Task<OperationResult> SetFeatureSuppressedAsync(string featureName, bool suppressed, CancellationToken ct = default);
    Task<OperationResult> RenameFeatureAsync(string featureName, string newName, CancellationToken ct = default);
    Task<OperationResult> ReorderFeatureAsync(string featureName, string targetFeatureName, bool insertBefore = true, CancellationToken ct = default);
    Task<OperationResult> DeleteFeatureAsync(string featureName, CancellationToken ct = default);

    // Multi-Body & Boolean Operations (Tier 1)
    Task<IReadOnlyList<BodyInfo>> ListBodiesAsync(CancellationToken ct = default);
    Task<OperationResult> AddBodyAsync(string name, CancellationToken ct = default);
    Task<OperationResult> ActivateBodyAsync(string bodyNameOrIndex, CancellationToken ct = default);
    Task<OperationResult> BooleanBodiesAsync(string targetBody, IReadOnlyList<string> toolBodies, BooleanOperation operation, CancellationToken ct = default);

    // Materials & Document Properties (Tier 1)
    Task<MaterialLibraryListResult> ListMaterialsAsync(string? libraryName = null, CancellationToken ct = default);
    Task<MaterialInfo> GetMaterialAsync(CancellationToken ct = default);
    Task<OperationResult> SetMaterialAsync(string materialName, string? libraryName = null, CancellationToken ct = default);
    Task<IReadOnlyList<DocumentPropertyInfo>> ListPropertiesAsync(string? propertySet = null, CancellationToken ct = default);
    Task<OperationResult> SetPropertyAsync(string name, string value, string propertySet = "Custom", CancellationToken ct = default);
    Task<OperationResult> DeleteCustomPropertyAsync(string name, CancellationToken ct = default);

    // Geometry Validation & Repair (Tier 1)
    Task<BodyCheckResult> CheckBodyGeometryAsync(double sliverToleranceMm = 0.1, double shortEdgeToleranceMm = 0.1, double smallFaceRadiusMm = 0.1, double spikeWidthMm = 0.1, CancellationToken ct = default);
    Task<OperationResult> HealAndOptimizeBodyAsync(bool heal = true, bool optimize = true, CancellationToken ct = default);

    // Coordinate Systems, 3D Sketches & PMI (Tier 1)
    Task<OperationResult> CreateCoordinateSystemAsync(double xMm = 0, double yMm = 0, double zMm = 0, double rotXDeg = 0, double rotYDeg = 0, double rotZDeg = 0, string? name = null, CancellationToken ct = default);
    Task<IReadOnlyList<CoordinateSystemInfo>> ListCoordinateSystemsAsync(CancellationToken ct = default);
    Task<OperationResult> Create3DSketchLinesAsync(IReadOnlyList<LineSegment3D> segments, string? name = null, CancellationToken ct = default);
    Task<OperationResult> Create3DSketchSplineAsync(IReadOnlyList<Point3D> pointsMm, bool closed = false, string? name = null, CancellationToken ct = default);
    Task<PmiSummaryResult> GetPmiSummaryAsync(CancellationToken ct = default);
    Task<OperationResult> SetPmiVisibilityAsync(bool? show = null, bool? showDimensions = null, bool? showAnnotations = null, CancellationToken ct = default);
    Task<OperationResult> CreatePmiModelViewAsync(string name, int renderMode = 1, CancellationToken ct = default);

    // Tier 2: Assembly Interference, Occurrence Transforms & BOM
    Task<InterferenceCheckResult> CheckInterferenceAsync(IReadOnlyList<string>? set1Occurrences = null, IReadOnlyList<string>? set2Occurrences = null, InterferenceComparisonMode comparisonMode = InterferenceComparisonMode.Set1VsAllOther, bool includeHidden = false, CancellationToken ct = default);
    Task<OccurrenceTransformInfo> GetOccurrenceTransformAsync(string occurrenceName, CancellationToken ct = default);
    Task<OccurrenceTransformInfo> SetOccurrenceTransformAsync(string occurrenceName, double xMm, double yMm, double zMm, double rotXDeg = 0, double rotYDeg = 0, double rotZDeg = 0, CancellationToken ct = default);
    Task<OperationResult> UpdateOccurrenceAsync(string occurrenceName, bool? visible = null, bool? includeInBom = null, bool delete = false, CancellationToken ct = default);
    Task<AssemblyBomResult> ExtractAssemblyBomAsync(bool recursive = true, bool includeExcluded = false, CancellationToken ct = default);

    // Tier 2: 2D Draft Views, Dimensions, Callouts & Parts Lists
    Task<IReadOnlyList<DrawingViewInfo>> ListDrawingViewsAsync(CancellationToken ct = default);
    Task<OperationResult> AddDrawingDimensionAsync(int viewIndex, DrawingDimensionMode mode, int entityIndex = 1, CancellationToken ct = default);
    Task<OperationResult> AddDrawingCalloutAsync(double xMm, double yMm, string text, string? lowerText = null, bool isCallout = true, CancellationToken ct = default);
    Task<PartsListResult> AddPartsListAsync(int viewIndex = 1, bool autoBalloon = false, bool linkToActive = true, CancellationToken ct = default);
    Task<DraftAnnotationsSummary> ListDraftAnnotationsAsync(CancellationToken ct = default);

    // Tier 2: Sheet Metal Bend Tables, Globals, Hem, Jog & Contour Flange
    Task<SheetMetalBendTableResult> GetSheetMetalBendTableAsync(CancellationToken ct = default);
    Task<SheetMetalBendTableResult> SetSheetMetalGlobalsAsync(double? thicknessMm = null, double? bendRadiusMm = null, double? reliefWidthMm = null, double? reliefLengthMm = null, double? kFactor = null, CancellationToken ct = default);
    Task<OperationResult> AddSheetMetalHemAsync(SheetMetalHemRequest request, CancellationToken ct = default);
    Task<OperationResult> AddSheetMetalJogAsync(SheetMetalJogRequest request, CancellationToken ct = default);
    Task<OperationResult> AddContourFlangeAsync(ContourFlangeRequest request, CancellationToken ct = default);

    // Tier 2: Body Scaling, Splitting & Construction Surfaces
    Task<OperationResult> ScaleBodyAsync(string bodyNameOrIndex, double scaleX, double scaleY, double scaleZ, CancellationToken ct = default);
    Task<OperationResult> SplitBodyAsync(string bodyNameOrIndex, PlaneReference splitPlane, double planeOffsetMm = 0, string? exportDirectory = null, string? exportPrefix = null, string? exportFormat = null, CancellationToken ct = default);
    Task<OperationResult> SplitBodyAsync(string bodyNameOrIndex, PlaneReference splitPlane, double planeOffsetMm, string? exportDirectory, string? exportPrefix, string? exportFormat, double? chordToleranceMm, double? angleToleranceDeg, CancellationToken ct = default) =>
        SplitBodyAsync(bodyNameOrIndex, splitPlane, planeOffsetMm, exportDirectory, exportPrefix, exportFormat, ct);
    Task<OperationResult> CreateExtrudedSurfaceAsync(IReadOnlyList<Point2D> pathPointsMm, double depthMm, PlaneReference plane = default, double planeOffsetMm = 0, ExtrudeDirection direction = ExtrudeDirection.Positive, bool closedProfile = false, bool wantEndCaps = false, CancellationToken ct = default);
    Task<OperationResult> CreateOffsetSurfaceAsync(int faceIndex, double offsetMm, bool flipSide = false, CancellationToken ct = default);
    Task<OperationResult> ThickenSurfaceAsync(int surfaceIndex, double thicknessMm, ExtrudeDirection direction = ExtrudeDirection.Positive, bool fromOffsetSurfaces = false, string? surfaceCollection = null, CancellationToken ct = default);

    // Tier 3: Assembly Cylindrical/Axial Mates, Occurrence Patterns, AutoExplode, Configurations & Grounding
    Task<OperationResult> AddAxialMateAsync(AxialMateRequest request, CancellationToken ct = default);
    Task<OperationResult> PatternOccurrenceAsync(OccurrencePatternRequest request, CancellationToken ct = default);
    Task<OperationResult> AutoExplodeAssemblyAsync(double spreadDistanceMm = 50.0, bool byIndividualPart = true, bool bindAllSubassemblies = false, CancellationToken ct = default);
    Task<AssemblyConfigurationResult> ManageAssemblyConfigurationAsync(AssemblyConfigAction action, string? name = null, CancellationToken ct = default);
    Task<OperationResult> SetOccurrenceGroundedAsync(string occurrenceName, bool grounded, CancellationToken ct = default);

    // Tier 3: Advanced Construction Surfaces & Face Deletion
    Task<OperationResult> CreateRevolvedSurfaceAsync(IReadOnlyList<Point2D> pathPointsMm, Point2D axisStartMm, Point2D axisEndMm, double angleDeg = 360.0, PlaneReference plane = default, double planeOffsetMm = 0, bool closedProfile = false, bool wantEndCaps = false, bool flipDirection = false, CancellationToken ct = default);
    Task<OperationResult> CreateCopySurfaceAsync(int faceIndex, CancellationToken ct = default);
    Task<IReadOnlyList<ConstructionSurfaceInfo>> ListConstructionSurfacesAsync(CancellationToken ct = default);
    Task<OperationResult> DeleteFacesAsync(string featureName, bool heal = true, CancellationToken ct = default);

    // Tier 3: Sheet Metal Advanced Forming (Normal Cutout, Dimple, Louver, Unbend, Rebend)
    Task<OperationResult> AddSheetMetalNormalCutoutAsync(SheetMetalNormalCutoutRequest request, CancellationToken ct = default);
    Task<OperationResult> AddSheetMetalDimpleAsync(SheetMetalDimpleRequest request, CancellationToken ct = default);
    Task<OperationResult> AddSheetMetalLouverAsync(SheetMetalLouverRequest request, CancellationToken ct = default);
    Task<OperationResult> UnbendSheetMetalAsync(int? referenceFaceIndex = null, int? bendFaceIndex = null, CancellationToken ct = default);
    Task<OperationResult> RebendSheetMetalAsync(int? unbentFaceIndex = null, CancellationToken ct = default);

    // Tier 3: 2D Draft Multi-Sheet, Detail Views & Section Views
    Task<IReadOnlyList<DraftSheetInfo>> ListDraftSheetsAsync(CancellationToken ct = default);
    Task<OperationResult> ManageDraftSheetAsync(DraftSheetAction action, string? sheetNameOrIndex = null, string? newName = null, CancellationToken ct = default);
    Task<OperationResult> AddDetailViewAsync(DetailViewRequest request, CancellationToken ct = default);
    Task<OperationResult> AddSectionViewAsync(SectionViewRequest request, CancellationToken ct = default);

    // Tier 4: Advanced Surfacing (Loft, Sweep, Stitch, Trim)
    Task<OperationResult> CreateLoftedSurfaceAsync(LoftedSurfaceRequest request, CancellationToken ct = default);
    Task<OperationResult> CreateSweptSurfaceAsync(SweptSurfaceRequest request, CancellationToken ct = default);
    Task<OperationResult> StitchSurfacesAsync(IReadOnlyList<SurfaceReference> surfaces, bool heal = true, double toleranceMm = 0.1, CancellationToken ct = default);
    Task<OperationResult> TrimSurfaceAsync(TrimSurfaceRequest request, CancellationToken ct = default);

    // Tier 4: Sheet Metal Forming II (Gusset, CloseCorner, Etch)
    Task<OperationResult> AddSheetMetalGussetAsync(SheetMetalGussetRequest request, CancellationToken ct = default);
    Task<OperationResult> AddSheetMetalCloseCornerAsync(SheetMetalCloseCornerRequest request, CancellationToken ct = default);
    Task<OperationResult> AddSheetMetalEtchAsync(SheetMetalEtchRequest request, CancellationToken ct = default);

    // Tier 4: 2D Draft II (Auxiliary View, Center Marks, Center Lines, Tables)
    Task<OperationResult> AddAuxiliaryViewAsync(AuxiliaryViewRequest request, CancellationToken ct = default);
    Task<OperationResult> AddCenterMarkAsync(double xMm, double yMm, CancellationToken ct = default);
    Task<OperationResult> AddCenterLineAsync(double startXMm, double startYMm, double endXMm, double endYMm, CancellationToken ct = default);
    Task<OperationResult> AddDraftTableAsync(DraftTableRequest request, CancellationToken ct = default);

    // Tier 5: Advanced Surfacing (Ruled, Bounded, BlueSurf, MidSurface)
    Task<OperationResult> CreateRuledSurfaceAsync(RuledSurfaceRequest request, CancellationToken ct = default);
    Task<OperationResult> CreateBoundedSurfaceAsync(BoundedSurfaceRequest request, CancellationToken ct = default);
    Task<OperationResult> CreateBlueSurfAsync(BlueSurfRequest request, CancellationToken ct = default);
    Task<OperationResult> CreateMidSurfaceAsync(MidSurfaceRequest request, CancellationToken ct = default);

    // Tier 5: Draft Broken-Out Sections & GD&T Annotations (FCF, Datum Frame, Surface Finish)
    Task<OperationResult> AddBrokenOutSectionAsync(BrokenOutSectionRequest request, CancellationToken ct = default);
    Task<OperationResult> AddFeatureControlFrameAsync(FeatureControlFrameRequest request, CancellationToken ct = default);
    Task<OperationResult> AddDatumFrameAsync(DatumFrameRequest request, CancellationToken ct = default);
    Task<OperationResult> AddSurfaceFinishSymbolAsync(SurfaceFinishSymbolRequest request, CancellationToken ct = default);

    // Tier 5: Assembly Adjustable Subassemblies, Family of Assemblies & Alternate Position Assemblies
    Task<OperationResult> SetSubassemblyAdjustableAsync(string occurrenceName, bool adjustable, CancellationToken ct = default);
    Task<AssemblyFamilyResult> CreateAssemblyFamilyAsync(string firstMemberName, string secondMemberName, bool isAlternatePosition = false, CancellationToken ct = default);
    Task<AssemblyFamilyResult> ManageAssemblyFamilyMemberAsync(AssemblyFamilyMemberAction action, string? memberName = null, string? newName = null, CancellationToken ct = default);

    // Tier 6 (#1): Complete Assembly 3D Mates, Relation Lifecycle & Kinematic Articulation
    Task<OperationResult> AddGearMateAsync(GearMateRequest request, CancellationToken ct = default);
    Task<OperationResult> AddAxialWithParallelOffsetMateAsync(AxialOffsetMateRequest request, CancellationToken ct = default);
    Task<OperationResult> AddAngularMateAsync(AngularMateRequest request, CancellationToken ct = default);
    Task<OperationResult> AddTangentMateAsync(TangentMateRequest request, CancellationToken ct = default);
    Task<OperationResult> AddPointMateAsync(PointMateRequest request, CancellationToken ct = default);
    Task<OperationResult> AddCenterPlaneMateAsync(CenterPlaneMateRequest request, CancellationToken ct = default);
    Task<OperationResult> AddCoordinateSystemMateAsync(CoordinateSystemMateRequest request, CancellationToken ct = default);
    Task<OperationResult> AddRigidSetAsync(IReadOnlyList<string> occurrenceNames, CancellationToken ct = default);
    Task<IReadOnlyList<AssemblyRelationInfo>> ListAssemblyRelationsAsync(CancellationToken ct = default);
    Task<OperationResult> ManageAssemblyRelationAsync(int relationIndex, AssemblyRelationAction action, double? value = null, bool? flag = null, CancellationToken ct = default);
    Task<DragComponentResult> DragComponentAsync(DragComponentRequest request, CancellationToken ct = default);
    Task<KinematicSweepResult> KinematicSweepAsync(KinematicSweepRequest request, CancellationToken ct = default);

    // Tier 6 (#2): Surface Editing & 3D Construction Curves
    Task<OperationResult> ExtendSurfaceAsync(ExtendSurfaceRequest request, CancellationToken ct = default);
    Task<OperationResult> IntersectSurfacesAsync(IntersectSurfacesRequest request, CancellationToken ct = default);
    Task<OperationResult> SplitCurveAsync(SplitCurveRequest request, CancellationToken ct = default);
    Task<OperationResult> CreateIntersectionCurveAsync(IntersectionCurveRequest request, CancellationToken ct = default);
    Task<OperationResult> CreateDerivedCurveAsync(DerivedCurveRequest request, CancellationToken ct = default);
    Task<OperationResult> CreateCrossCurveAsync(CrossCurveRequest request, CancellationToken ct = default);
    Task<OperationResult> CreateIsoclineCurveAsync(IsoclineCurveRequest request, CancellationToken ct = default);

    // Tier 6 (#3): Draft Engineering Symbols & Specialized Tables
    Task<OperationResult> AddWeldSymbolAsync(WeldSymbolRequest request, CancellationToken ct = default);
    Task<OperationResult> AddDatumTargetAsync(DatumTargetRequest request, CancellationToken ct = default);
    Task<OperationResult> AddEdgeConditionSymbolAsync(EdgeConditionSymbolRequest request, CancellationToken ct = default);
    Task<OperationResult> AddDraftBendTableAsync(DraftBendTableRequest request, CancellationToken ct = default);

    // Tier 6 (#27): 3D PMI & Model-Based Definition (MBD) Authoring
    Task<OperationResult> AddPmiLinearDimensionAsync(PmiLinearDimensionRequest request, CancellationToken ct = default);
    Task<OperationResult> AddPmiFeatureControlFrameAsync(PmiFeatureControlFrameRequest request, CancellationToken ct = default);
    Task<OperationResult> AddPmiDatumFrameAsync(PmiDatumFrameRequest request, CancellationToken ct = default);
    Task<OperationResult> AddPmiCalloutAsync(PmiCalloutRequest request, CancellationToken ct = default);
    Task<OperationResult> AddPmiSurfaceFinishAsync(PmiSurfaceFinishRequest request, CancellationToken ct = default);
    Task<OperationResult> AddPmiWeldSymbolAsync(PmiWeldSymbolRequest request, CancellationToken ct = default);

    // Tutorial-Driven Generalized Capabilities (#31: G1–G3, #32: G6–G8)
    Task<OperationResult> ExtrudeTextAsync(ExtrudeTextRequest request, CancellationToken ct = default);
    Task<OperationResult> ExtrudeSketchAsync(ExtrudeSketchRequest request, CancellationToken ct = default);
    Task<IReadOnlyList<FaceStyleInfo>> ListFaceStylesAsync(CancellationToken ct = default);
    Task<OperationResult> SetFaceStyleAsync(FaceStyleRequest request, CancellationToken ct = default);

    // Electrical Wire Harness & 3D Route Paths (#32 / Tier 9 #12)
    Task<OperationResult> AddWireHarnessConductorAsync(WireHarnessConductorRequest request, CancellationToken ct = default);
    Task<WireHarnessSummary> ListWireHarnessAsync(CancellationToken ct = default);

    // Advanced Tutorials (#33): Assembly Range Limits (G9) & Synchronous Direct Editing (G10 / Tier 7 #6)
    Task<OperationResult> SetAssemblyRelationRangeAsync(int relationIndex, double rangeLow, double rangeHigh, bool enabled = true, CancellationToken ct = default);
    Task<OperationResult> MoveToSynchronousAsync(string? featureName = null, bool extendSelection = true, bool ignoreWarnings = true, CancellationToken ct = default);
    Task<OperationResult> SyncMoveFacesAsync(SyncMoveFacesRequest request, CancellationToken ct = default);
    Task<OperationResult> SyncRotateFacesAsync(SyncRotateFacesRequest request, CancellationToken ct = default);
    Task<OperationResult> SyncRadiateFacesAsync(SyncRadiateFacesRequest request, CancellationToken ct = default);

    // Tutorial Batch 1 (G11): Occurrence Face Query & Planar Face-to-Face Assembly Mate
    Task<IReadOnlyList<FaceTopologyInfo>> QueryOccurrenceFacesAsync(string occurrenceName, string? geometryFilter = null, CancellationToken ct = default);
    Task<OperationResult> AddPlanarFaceMateAsync(PlanarFaceMateRequest request, CancellationToken ct = default);

    // Issues #50-#57: Batch Slices, Variable/Face Fillets, Conformal Surface Recesses, Mesh Import & RE
    Task<OperationResult> BatchExtrudePolygonsAsync(BatchExtrudePolygonsRequest request, CancellationToken ct = default);
    Task<OperationResult> VariableFilletEdgesAsync(VariableFilletRequest request, CancellationToken ct = default);
    Task<OperationResult> FaceBlendAsync(FaceBlendRequest request, CancellationToken ct = default);
    Task<OperationResult> ProjectCurveToFaceAsync(ProjectCurveToFaceRequest request, CancellationToken ct = default);
    Task<OperationResult> SplitFaceAsync(SplitFaceRequest request, CancellationToken ct = default);
    Task<OperationResult> OffsetFaceAsync(OffsetFaceRequest request, CancellationToken ct = default);
    Task<OperationResult> ImportMeshAsync(ImportMeshRequest request, CancellationToken ct = default);
    Task<OperationResult> RepairMeshAsync(MeshRepairRequest request, CancellationToken ct = default);
    Task<OperationResult> ExtractMeshSectionsAsync(ExtractMeshSectionsRequest request, CancellationToken ct = default);

    // Issue #59 & #63: PathFinder Feature Groups & Failed-Feature Cleanup
    Task<OperationResult> GroupFeaturesAsync(GroupFeaturesRequest request, CancellationToken ct = default);
    Task<IReadOnlyList<FeatureGroupInfo>> ListFeatureGroupsAsync(string? bodyNameOrIndex = null, CancellationToken ct = default);
    Task<OperationResult> UngroupFeaturesAsync(string groupNameOrIndex, string? bodyNameOrIndex = null, CancellationToken ct = default);
    Task<OperationResult> CleanupFailedFeaturesAsync(bool dryRun = false, CancellationToken ct = default);
    Task<OperationResult> CleanupFailedFeaturesAsync(bool dryRun, string? bodyNameOrIndex, CancellationToken ct = default) => CleanupFailedFeaturesAsync(dryRun, ct);

    // Issue #58 & #61: Standalone Reusable Sketches, Lifecycle & Extrude/Loft/BlueSurf-from-Sketch
    Task<OperationResult> CreateSketchAsync(CreateSketchRequest request, CancellationToken ct = default);
    Task<OperationResult> BatchCreateSketchesAsync(BatchCreateSketchesRequest request, CancellationToken ct = default);
    Task<IReadOnlyList<SketchInfo>> ListSketchesAsync(CancellationToken ct = default);
    Task<OperationResult> SetSketchVisibleAsync(SetSketchVisibleRequest request, CancellationToken ct = default);
    Task<OperationResult> RenameSketchAsync(string sketchNameOrIndex, string newName, CancellationToken ct = default);
    Task<OperationResult> DeleteSketchAsync(string sketchNameOrIndex, CancellationToken ct = default);
    Task<OperationResult> ExtrudeFromSketchAsync(ExtrudeFromSketchRequest request, CancellationToken ct = default);
    Task<OperationResult> LoftFromSketchesAsync(LoftFromSketchesRequest request, CancellationToken ct = default);
    Task<OperationResult> BlueSurfFromSketchesAsync(BlueSurfFromSketchesRequest request, CancellationToken ct = default);

    // Tier 7 (#4): Family of Parts, Part Configurations, Adjustable Part Definition & Divided/Derived Parts
    Task<PartFamilyResult> ManagePartFamilyAsync(PartFamilyRequest request, CancellationToken ct = default);
    Task<PartConfigurationResult> ManagePartConfigurationAsync(PartConfigAction action, string? name = null, string? newName = null, CancellationToken ct = default);
    Task<AdjustablePartInfo> GetAdjustablePartAsync(CancellationToken ct = default);
    Task<AdjustablePartInfo> SetAdjustablePartAsync(SetAdjustablePartRequest request, CancellationToken ct = default);
    Task<DividedPartListResult> ManageDividedPartAsync(DividedPartRequest request, CancellationToken ct = default);
    Task<OperationResult> SaveMirrorPartAsync(SaveMirrorPartRequest request, CancellationToken ct = default);
    Task<OperationResult> InsertCopiedPartAsync(InsertCopiedPartRequest request, CancellationToken ct = default);
    Task<IReadOnlyList<CopiedPartInfo>> ListCopiedPartsAsync(CancellationToken ct = default);
    Task<OperationResult> ManageCopiedPartAsync(ManageCopiedPartRequest request, CancellationToken ct = default);
    Task<OperationResult> PatternPartAsync(PatternPartRequest request, CancellationToken ct = default);

    // Tier 7 (#5): Advanced Sheet Metal Completeness
    Task<OperationResult> AddLoftedFlangeAsync(LoftedFlangeRequest request, CancellationToken ct = default);
    Task<OperationResult> AddMultiEdgeFlangeAsync(MultiEdgeFlangeRequest request, CancellationToken ct = default);
    Task<OperationResult> AddSheetMetalDrawnCutoutAsync(SheetMetalDrawnCutoutRequest request, CancellationToken ct = default);
    Task<OperationResult> AddBreakCornerAsync(BreakCornerRequest request, CancellationToken ct = default);
    Task<OperationResult> AddSheetMetalBendAsync(SheetMetalBendRequest request, CancellationToken ct = default);
    Task<OperationResult> ChangeBendAngleAsync(ChangeBendAngleRequest request, CancellationToken ct = default);
    Task<OperationResult> AddBendBulgeReliefAsync(BendBulgeReliefRequest request, CancellationToken ct = default);
    Task<OperationResult> AddTabAndSlotAsync(TabAndSlotRequest request, CancellationToken ct = default);
    Task<OperationResult> MatchFlangeFaceAsync(MatchFlangeFaceRequest request, CancellationToken ct = default);
    Task<OperationResult> DeleteSheetMetalFacesAsync(DeleteSheetMetalFaceType deleteType, CancellationToken ct = default);
    Task<OperationResult> AddRipEdgesAsync(RipEdgesRequest request, CancellationToken ct = default);
    Task<OperationResult> ConvertToSheetMetalAsync(ConvertToSheetMetalRequest request, CancellationToken ct = default);
    Task<FlatPatternResult> ManageFlatPatternAsync(FlatPatternRequest request, CancellationToken ct = default);

    // Tier 7 (#6): Direct Editing & Plastic/Mold Features
    Task<OperationResult> ReplaceFaceAsync(ReplaceFaceRequest request, CancellationToken ct = default);
    Task<OperationResult> RedefineFaceAsync(RedefineFaceRequest request, CancellationToken ct = default);
    Task<OperationResult> ResizeHolesAsync(ResizeHolesRequest request, CancellationToken ct = default);
    Task<OperationResult> ResizeRoundsAsync(ResizeRoundsRequest request, CancellationToken ct = default);
    Task<OperationResult> ResizeBendsAsync(ResizeBendsRequest request, CancellationToken ct = default);
    Task<OperationResult> DeleteHolesAsync(DeleteHolesRequest request, CancellationToken ct = default);
    Task<OperationResult> DeleteBlendAsync(DeleteBlendRequest request, CancellationToken ct = default);
    Task<OperationResult> DeleteRegionAsync(DeleteRegionRequest request, CancellationToken ct = default);
    Task<OperationResult> OffsetEdgeAsync(OffsetEdgeRequest request, CancellationToken ct = default);
    Task<LiveSectionResult> ManageLiveSectionAsync(LiveSectionRequest request, CancellationToken ct = default);

    Task<OperationResult> AddMountingBossAsync(MountingBossRequest request, CancellationToken ct = default);
    Task<OperationResult> AddVentAsync(VentRequest request, CancellationToken ct = default);
    Task<OperationResult> AddLipAsync(LipRequest request, CancellationToken ct = default);
    Task<OperationResult> AddEmbossAsync(EmbossRequest request, CancellationToken ct = default);
    Task<OperationResult> AddEnclosureAsync(EnclosureRequest request, CancellationToken ct = default);
    Task<OperationResult> AddPartingSurfaceAsync(PartingSurfaceRequest request, CancellationToken ct = default);
    Task<OperationResult> AddPartingSplitAsync(PartingSplitRequest request, CancellationToken ct = default);

    // Tier 7 (#28): Top-Down Assembly Layouts & Part/Assembly Sketch Blocks
    Task<OperationResult> CreateAssemblyLayoutAsync(CreateAssemblyLayoutRequest request, CancellationToken ct = default);
    Task<IReadOnlyList<AssemblyLayoutInfo>> ListAssemblyLayoutsAsync(CancellationToken ct = default);
    Task<OperationResult> ManageAssemblyLayoutAsync(ManageAssemblyLayoutRequest request, CancellationToken ct = default);
    Task<ComponentSketchResult> ManageComponentSketchAsync(ComponentSketchRequest request, CancellationToken ct = default);
    Task<OperationResult> CreateSketchBlockAsync(CreateSketchBlockRequest request, CancellationToken ct = default);
    Task<IReadOnlyList<SketchBlockInfo>> ListSketchBlocksAsync(CancellationToken ct = default);
    Task<OperationResult> ManageSketchBlockAsync(ManageSketchBlockRequest request, CancellationToken ct = default);
    Task<OperationResult> AddSketchBlockLabelAsync(AddSketchBlockLabelRequest request, CancellationToken ct = default);
    Task<OperationResult> PlaceSketchBlockAsync(PlaceSketchBlockRequest request, CancellationToken ct = default);
    Task<SketchBlockOccurrenceResult> ManageSketchBlockOccurrenceAsync(ManageSketchBlockOccurrenceRequest request, CancellationToken ct = default);

    // Tier 8 (#7): Assembly-Level Features & Assembly Bodies
    Task<OperationResult> AddAssemblyExtrudedCutoutAsync(AssemblyExtrudedCutoutRequest request, CancellationToken ct = default);
    Task<OperationResult> AddAssemblyHoleAsync(AssemblyHoleRequest request, CancellationToken ct = default);
    Task<OperationResult> AddAssemblyRevolvedCutoutAsync(AssemblyRevolvedCutoutRequest request, CancellationToken ct = default);
    Task<OperationResult> AddAssemblyExtrudedProtrusionAsync(AssemblyExtrudedProtrusionRequest request, CancellationToken ct = default);
    Task<OperationResult> AddAssemblyRevolvedProtrusionAsync(AssemblyRevolvedProtrusionRequest request, CancellationToken ct = default);
    Task<OperationResult> PatternAssemblyFeatureAsync(AssemblyFeaturePatternRequest request, CancellationToken ct = default);
    Task<OperationResult> MirrorAssemblyFeatureAsync(AssemblyFeatureMirrorRequest request, CancellationToken ct = default);
    Task<IReadOnlyList<AssemblyFeatureInfo>> ListAssemblyFeaturesAsync(CancellationToken ct = default);
    Task<OperationResult> ManageAssemblyFeatureAsync(ManageAssemblyFeatureRequest request, CancellationToken ct = default);
    Task<AssemblyBodyResult> ManageAssemblyBodyAsync(ManageAssemblyBodyRequest request, CancellationToken ct = default);

    // Tier 8 (#8): Assembly & Part Weldments
    Task<WeldmentConfigResult> ConfigureWeldmentAsync(ConfigureWeldmentRequest request, CancellationToken ct = default);
    Task<OperationResult> AddFilletWeldAsync(FilletWeldRequest request, CancellationToken ct = default);
    Task<OperationResult> AddGrooveWeldAsync(GrooveWeldRequest request, CancellationToken ct = default);
    Task<OperationResult> AddStitchWeldAsync(StitchWeldRequest request, CancellationToken ct = default);
    Task<OperationResult> AddLabelWeldAsync(LabelWeldRequest request, CancellationToken ct = default);
    Task<IReadOnlyList<WeldFeatureInfo>> ListWeldsAsync(CancellationToken ct = default);
    Task<OperationResult> ManageWeldAsync(ManageWeldRequest request, CancellationToken ct = default);

    // Tier 8 (#9): Assembly Architecture & Component Management
    Task<AdjustableOccurrenceResult> ManageAdjustableOccurrenceAsync(ManageAdjustableOccurrenceRequest request, CancellationToken ct = default);
    Task<FastenerSystemListResult> ManageFastenerSystemsAsync(ManageFastenerSystemsRequest request, CancellationToken ct = default);
    Task<VirtualComponentResult> ManageVirtualComponentAsync(ManageVirtualComponentRequest request, CancellationToken ct = default);
    Task<InternalComponentResult> ManageInternalComponentAsync(ManageInternalComponentRequest request, CancellationToken ct = default);
    Task<AssemblyZoneResult> ManageAssemblyZoneAsync(ManageAssemblyZoneRequest request, CancellationToken ct = default);
    Task<AssemblyGroupResult> ManageAssemblyGroupAsync(ManageAssemblyGroupRequest request, CancellationToken ct = default);
    Task<SimplifiedAssemblyResult> ManageSimplifiedAssemblyAsync(ManageSimplifiedAssemblyRequest request, CancellationToken ct = default);
    Task<AssemblyQueryResult> ManageAssemblyQueryAsync(ManageAssemblyQueryRequest request, CancellationToken ct = default);
    Task<ItemNumbersResult> ManageItemNumbersAsync(ManageItemNumbersRequest request, CancellationToken ct = default);
    Task<AssemblyCopyResult> ManageAssemblyCopyAsync(ManageAssemblyCopyRequest request, CancellationToken ct = default);
}
