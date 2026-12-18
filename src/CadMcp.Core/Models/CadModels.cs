namespace CadMcp.Core.Models;

/// <summary>
/// Reference planes supported across CAD kernels (mapped to Solid Edge RefPlanes 1..3).
/// </summary>
public enum StandardPlane
{
    TopXY = 1,
    RightYZ = 2,
    FrontXZ = 3
}

public enum PlaneReferenceKind
{
    Standard = 0,
    Datum = 1,
    Face = 2
}

/// <summary>
/// Generalized reference plane target supporting standard orthogonal planes ("TopXY", "FrontXZ", "RightYZ"),
/// named or 1-based indexed datum planes ("Datum:&lt;name-or-index&gt;"), and planar B-rep faces ("Face:&lt;1-based-index&gt;").
/// Default value represents <see cref="StandardPlane.TopXY"/>.
/// </summary>
public readonly record struct PlaneReference
{
    private readonly StandardPlane _standard;

    public PlaneReferenceKind Kind { get; init; }
    public StandardPlane Standard => Kind == PlaneReferenceKind.Standard ? (_standard == 0 ? StandardPlane.TopXY : _standard) : default;
    public string? DatumName { get; init; }
    public int? FaceIndex { get; init; }

    private PlaneReference(PlaneReferenceKind kind, StandardPlane standard, string? datumName, int? faceIndex)
    {
        Kind = kind;
        _standard = standard;
        DatumName = datumName;
        FaceIndex = faceIndex;
    }

    public static PlaneReference TopXY => FromStandard(StandardPlane.TopXY);
    public static PlaneReference RightYZ => FromStandard(StandardPlane.RightYZ);
    public static PlaneReference FrontXZ => FromStandard(StandardPlane.FrontXZ);

    public static PlaneReference FromStandard(StandardPlane plane) =>
        new(PlaneReferenceKind.Standard, plane, null, null);

    public static PlaneReference FromDatum(string nameOrIndex)
    {
        if (string.IsNullOrWhiteSpace(nameOrIndex))
            throw new ArgumentException("Datum plane name or 1-based index cannot be empty.", nameof(nameOrIndex));
        return new(PlaneReferenceKind.Datum, default, nameOrIndex.Trim(), null);
    }

    public static PlaneReference FromFace(int faceIndex)
    {
        if (faceIndex < 1)
            throw new ArgumentOutOfRangeException(nameof(faceIndex), "Face index must be a positive 1-based integer.");
        return new(PlaneReferenceKind.Face, default, null, faceIndex);
    }

    public static implicit operator PlaneReference(StandardPlane plane) => FromStandard(plane);

    public static PlaneReference Parse(string spec)
    {
        if (string.IsNullOrWhiteSpace(spec))
            throw new ArgumentException("Plane reference cannot be empty. Expected 'TopXY', 'FrontXZ', 'RightYZ', 'Datum:<name-or-index>', or 'Face:<1-based-index>'.", nameof(spec));

        string trimmed = spec.Trim();
        if (trimmed.StartsWith("Datum:", StringComparison.OrdinalIgnoreCase))
            return FromDatum(trimmed["Datum:".Length..]);

        if (trimmed.StartsWith("Face:", StringComparison.OrdinalIgnoreCase))
        {
            string idxText = trimmed["Face:".Length..].Trim();
            if (!int.TryParse(idxText, out int idx) || idx < 1)
                throw new ArgumentException($"Invalid face reference '{spec}'. Expected 'Face:<positive-1-based-index>'.", nameof(spec));
            return FromFace(idx);
        }

        if (Enum.TryParse<StandardPlane>(trimmed, ignoreCase: true, out var std) && Enum.IsDefined(std))
            return FromStandard(std);

        throw new ArgumentException(
            $"Invalid plane reference '{spec}'. Expected 'TopXY', 'FrontXZ', 'RightYZ', 'Datum:<name-or-index>', or 'Face:<1-based-index>'.",
            nameof(spec));
    }

    public override string ToString() => Kind switch
    {
        PlaneReferenceKind.Datum => $"Datum:{DatumName}",
        PlaneReferenceKind.Face => $"Face:{FaceIndex}",
        _ => Standard.ToString()
    };
}

/// <summary>
/// Material extrusion direction relative to the sketch plane.
/// </summary>
public static class EnumParser
{
    public static TEnum ParseStrict<TEnum>(string value, string paramName) where TEnum : struct, Enum
    {
        if (string.IsNullOrWhiteSpace(value)
            || int.TryParse(value.Trim(), out _)
            || !Enum.TryParse<TEnum>(value.Trim(), ignoreCase: true, out var parsed)
            || !Enum.IsDefined(parsed))
        {
            string allowed = string.Join(", ", Enum.GetNames<TEnum>());
            throw new ArgumentException($"Invalid {paramName} '{value}'. Expected one of: {allowed}.", paramName);
        }
        return parsed;
    }
}

public enum ExtrudeDirection
{
    Positive,
    Negative,
    Symmetric
}

/// <summary>
/// Standard CAD export formats, with native Parasolid (.x_t / .x_b) for lossless B-rep interchange.
/// </summary>
public enum CadExportFormat
{
    ParasolidText,    // .x_t (lossless native Parasolid text transmit)
    ParasolidBinary,  // .x_b (lossless native Parasolid binary)
    Step,             // .stp / .step
    Stl,              // .stl
    ThreeMf,          // .3mf
    Iges,             // .igs
    Obj,              // .obj
    Dxf,              // .dxf
    Pdf               // .pdf (2D Draft drawings)
}

public enum CameraPreset
{
    Isometric,
    Front,
    Back,
    Top,
    Bottom,
    Left,
    Right
}

public sealed record Point2D(double X, double Y);
public sealed record Point3D(double X, double Y, double Z);

public sealed record CadSessionStatus(
    bool Connected,
    string BackendName,
    string BackendVersion,
    string KernelName,
    string KernelVersion,
    string? ActiveDocumentName,
    string? ActiveDocumentPath,
    int OpenDocumentCount,
    bool LaunchedBySession = false);

public sealed record DocumentInfo(
    string Name,
    string? FullPath,
    string DocumentType,
    int FeatureCount,
    int VariableCount);

public sealed record CadVariableInfo(
    string Name,
    double ValueMillimetersOrRaw,
    string Formula,
    string DisplayName,
    string Units);

public sealed record FeatureInfo(
    int Index,
    string Name,
    string FeatureType,
    bool Suppressed);

public sealed record FaceTopologyInfo(
    int Index,
    string GeometryForm,
    double AreaSquareMm,
    Point3D MinMm,
    Point3D MaxMm,
    Point3D CenterMm);

public sealed record EdgeTopologyInfo(
    int Index,
    string GeometryForm,
    double ApproxLengthMm,
    Point3D StartMm,
    Point3D EndMm,
    Point3D MidpointMm);

public sealed record MassPropertiesResult(
    double VolumeCubicMm,
    double SurfaceAreaSquareMm,
    double MassGrams,
    double DensityGramsPerCm3,
    Point3D CenterOfGravityMm);

public sealed record BoundingBoxResult(
    Point3D MinMm,
    Point3D MaxMm,
    double SizeXMm,
    double SizeYMm,
    double SizeZMm);

public sealed record ExportResult(
    string OutputPath,
    CadExportFormat Format,
    long FileSizeBytes,
    string Notes);

public sealed record ScreenshotResult(
    string OutputPath,
    int Width,
    int Height,
    long FileSizeBytes);

public sealed record SketchPolygonRequest(
    PlaneReference Plane,
    double PlaneOffsetMm,
    IReadOnlyList<Point2D> PointsMm,
    bool Closed = true);

public sealed record ExtrudeBoxRequest(
    double WidthMm,
    double DepthMm,
    double HeightMm,
    PlaneReference Plane = default,
    double CenterXMm = 0,
    double CenterYMm = 0,
    double PlaneOffsetMm = 0,
    ExtrudeDirection Direction = ExtrudeDirection.Positive,
    bool IsCutout = false);

public sealed record ExtrudeCylinderRequest(
    double DiameterMm,
    double HeightMm,
    PlaneReference Plane = default,
    double CenterXMm = 0,
    double CenterYMm = 0,
    double PlaneOffsetMm = 0,
    ExtrudeDirection Direction = ExtrudeDirection.Positive,
    bool IsCutout = false);

public sealed record ExtrudeSlotRequest(
    Point2D StartCenterMm,
    Point2D EndCenterMm,
    double SlotWidthMm,
    double DepthMm,
    PlaneReference Plane = default,
    double PlaneOffsetMm = 0,
    ExtrudeDirection Direction = ExtrudeDirection.Positive,
    bool IsCutout = true);

public sealed record ExtrudeSplineRequest(
    IReadOnlyList<Point2D> FitPointsMm,
    double DepthMm,
    int Order = 3,
    PlaneReference Plane = default,
    double PlaneOffsetMm = 0,
    ExtrudeDirection Direction = ExtrudeDirection.Positive,
    bool IsCutout = false);

public sealed record RevolveProfileRequest(
    IReadOnlyList<Point2D> ProfilePointsMm,
    Point2D AxisStartMm,
    Point2D AxisEndMm,
    double AngleDegrees = 360.0,
    PlaneReference? Plane = null,
    bool IsCutout = false)
{
    public PlaneReference EffectivePlane => Plane ?? PlaneReference.FrontXZ;
}

public sealed record HoleRequest(
    double CenterXMm,
    double CenterYMm,
    double DiameterMm,
    double DepthMm,
    bool ThroughAll = false,
    PlaneReference Plane = default,
    double PlaneOffsetMm = 0,
    string? ThreadDesignation = null,
    bool PhysicalThread = false,
    double? CounterboreDiameterMm = null,
    double? CounterboreDepthMm = null,
    double? CountersinkDiameterMm = null,
    double? CountersinkAngleDeg = null,
    ExtrudeDirection Direction = ExtrudeDirection.Positive);

public sealed record CircularPatternRequest(
    IReadOnlyList<string> FeatureNames,
    int Count,
    double TotalAngleDeg = 360.0,
    Point2D? AxisCenterMm = null,
    PlaneReference Plane = default);

public sealed record LinearPatternRequest(
    IReadOnlyList<string> FeatureNames,
    int CountX,
    double SpacingXMm,
    int CountY = 1,
    double SpacingYMm = 0,
    PlaneReference Plane = default);

public sealed record MirrorFeaturesRequest(
    IReadOnlyList<string> FeatureNames,
    PlaneReference MirrorPlane,
    double PlaneOffsetMm = 0);

public sealed record LoftSection(
    double PlaneOffsetMm,
    string ShapeType, // "Circle", "Rectangle", or "Polygon"
    double? DiameterMm = null,
    double? WidthMm = null,
    double? DepthMm = null,
    double CenterXMm = 0,
    double CenterYMm = 0,
    IReadOnlyList<Point2D>? PolygonPointsMm = null);

public sealed record LoftRequest(
    PlaneReference BasePlane,
    IReadOnlyList<LoftSection> Sections,
    bool IsCutout = false);

public sealed record SweepProfileRequest(
    PlaneReference PathPlane,
    IReadOnlyList<Point2D> PathPointsMm,
    double SectionDiameterMm,
    bool IsCutout = false);

public sealed record RibRequest(
    IReadOnlyList<Point2D> PathPointsMm,
    double ThicknessMm,
    PlaneReference? Plane = null,
    double PlaneOffsetMm = 0,
    double? FiniteDepthMm = null)
{
    public PlaneReference EffectivePlane => Plane ?? PlaneReference.FrontXZ;
}

public sealed record ThreadFeatureRequest(
    string Designation,
    double LengthMm,
    bool IsInternal = false,
    bool Physical3DThread = true,
    bool LeftHand = false,
    double CenterXMm = 0,
    double CenterYMm = 0,
    double StartOffsetMm = 0,
    StandardPlane AxisPlane = StandardPlane.TopXY,
    bool CreateBaseCylinderIfEmpty = true);

public sealed record GearFeatureRequest(
    string Standard,            // "ISO" (module) or "ANSI" (diametral pitch)
    int Teeth,
    double ModuleOrDP,          // Module in mm (ISO) or Diametral Pitch in teeth/in (ANSI)
    double FaceWidthMm,
    double PressureAngleDeg = 20.0,
    double HelixAngleDeg = 0.0,
    bool LeftHandHelix = false,
    double ProfileShift = 0.0,
    double BacklashMm = 0.0,
    double? BoreDiameterMm = null,
    bool IncludeKeyway = false,
    PlaneReference Plane = default,
    double PlaneOffsetMm = 0.0);

public sealed record AssemblyOccurrenceInfo(
    int Index,
    string Name,
    string FilePath,
    Point3D OriginMm);

public sealed record AssemblyMateRequest(
    string Occurrence1Name,
    string Occurrence2Name,
    string MateType, // "Axial" or "Planar"
    int ReferencePlane1Index = 1,
    int ReferencePlane2Index = 1,
    bool FlipAlignment = false);

public sealed record SheetMetalFlangeRequest(
    int EdgeIndex,
    double LengthMm,
    double BendAngleDeg = 90.0,
    double InsideRadiusMm = 1.5,
    bool FlipSide = false);

public sealed record DrawingViewsRequest(
    string ModelFilePath,
    double Scale = 1.0,
    bool IncludeIsometric = true);

public sealed record OperationResult(
    bool Success,
    string Message,
    string? FeatureName = null,
    object? Details = null);

// === Tier 1: Multi-body Booleans, Materials, Properties, BodyCheck, CSYS, 3D Sketches, PMI ===

public enum BooleanOperation
{
    Unite,
    Subtract,
    Intersect
}

public sealed record BodyInfo(
    int Index,
    string Name,
    bool IsActive,
    bool IsSolid,
    bool Valid,
    double VolumeCubicMm);

public sealed record MaterialLibraryListResult(
    string LibraryName,
    IReadOnlyList<string> AvailableLibraries,
    IReadOnlyList<string> Materials);

public sealed record MaterialInfo(
    string Name,
    double? DensityKgPerM3,
    double? ModulusElasticityPa,
    double? YieldStressPa);

public sealed record DocumentPropertyInfo(
    string PropertySet,
    string Name,
    string Value);

public sealed record BodyCheckResult(
    bool Valid,
    bool IsSolid,
    double VolumeCubicMm,
    int PrimaryFaultCount,
    int SecondaryFaultCount,
    int SliverFaceCount,
    int ShortEdgeCount,
    int SmallFaceCount,
    int SpikeFaceCount);

public sealed record CoordinateSystemInfo(
    int Index,
    string Name,
    Point3D OriginMm,
    double RotXDeg,
    double RotYDeg,
    double RotZDeg);

public sealed record LineSegment3D(
    Point3D StartMm,
    Point3D EndMm);

public sealed record PmiSummaryResult(
    bool Show,
    bool ShowDimensions,
    bool ShowAnnotations,
    int DimensionCount,
    IReadOnlyList<string> ModelViews);

// === Tier 2: Assembly Interference/Transforms/BOM, Draft Annotations/PartsList, Sheet Metal Bends/Hem/Jog/ContourFlange, Body Scale/Split & Surfaces ===

public enum InterferenceComparisonMode
{
    Set1VsAllOther,
    Set1VsVisible,
    Set1VsItself,
    Set1VsSet2
}

public enum InterferenceStatus
{
    Unknown,
    NoInterference,
    ConfirmedInterference,
    ProbableInterference,
    ConfirmedAndProbable,
    IncompleteAnalysis
}

public sealed record InterferenceCheckResult(
    InterferenceStatus Status,
    int InterferenceCount,
    int CheckedSet1Count,
    InterferenceComparisonMode ComparisonMode,
    string Summary);

public sealed record OccurrenceTransformInfo(
    string Name,
    Point3D OriginMm,
    double RotXDeg,
    double RotYDeg,
    double RotZDeg,
    bool Visible,
    bool IncludeInBom,
    bool IsSubassembly);

public sealed record BomItemInfo(
    int ItemNumber,
    int Level,
    string PartName,
    string FilePath,
    int Quantity,
    bool IsSubassembly,
    string? DocumentNumber,
    string? Title);

public sealed record AssemblyBomResult(
    string AssemblyName,
    int UniquePartCount,
    int TotalQuantity,
    IReadOnlyList<BomItemInfo> Items);

public sealed record DrawingViewInfo(
    int Index,
    string Name,
    double ScaleFactor,
    double OriginXMm,
    double OriginYMm,
    int LineCount,
    int CircleCount,
    int ArcCount);

public enum DrawingDimensionMode
{
    LineLength,
    CircleDiameter,
    RetrieveModelDimensions
}

public sealed record PartsListResult(
    int RowCount,
    int ColumnCount,
    IReadOnlyList<string> Headers,
    IReadOnlyList<IReadOnlyList<string>> Rows);

public sealed record DraftAnnotationsSummary(
    int ViewCount,
    int DimensionCount,
    int BalloonCount,
    int PartsListCount,
    int FeatureControlFrameCount = 0,
    int DatumFrameCount = 0,
    int SurfaceFinishSymbolCount = 0);

public sealed record SheetMetalBendInfo(
    int Index,
    string FeatureName,
    double BendRadiusMm,
    double BendAngleDeg,
    double IncludedAngleDeg,
    string Direction);

public sealed record SheetMetalBendTableResult(
    double ThicknessMm,
    double DefaultBendRadiusMm,
    double ReliefWidthMm,
    double ReliefLengthMm,
    double KFactor,
    int BendCount,
    IReadOnlyList<SheetMetalBendInfo> Bends);

public enum SheetMetalHemType
{
    Closed,
    Open,
    SFlange,
    Curl,
    OpenLoop,
    ClosedLoop,
    CenteredLoop
}

public sealed record SheetMetalHemRequest(
    int EdgeIndex,
    SheetMetalHemType HemType = SheetMetalHemType.Open,
    double BendRadiusMm = 1.5,
    double FlangeLengthMm = 10.0,
    bool FlipBendSide = false);

public sealed record SheetMetalJogRequest(
    Point2D LineStartMm,
    Point2D LineEndMm,
    double OffsetMm,
    PlaneReference Plane = default,
    double? BendRadiusMm = null,
    bool MoveLeft = false,
    bool ReverseNormal = false);

public sealed record ContourFlangeRequest(
    IReadOnlyList<Point2D> PathPointsMm,
    double WidthMm,
    double BendRadiusMm = 1.5,
    PlaneReference Plane = default,
    bool FlipThicknessSide = false,
    bool FlipProjectionSide = false);

// === Tier 3: Assembly Axial/Pattern/Explode/Config, Advanced Surfaces, Sheet Metal Forming, Multi-Sheet & Detail/Section Draft ===

public sealed record AxialMateRequest(
    string Occurrence1Name,
    string Occurrence2Name,
    int Face1Index = 0,
    int Face2Index = 0,
    bool FlipAlignment = false,
    bool UngroundSecond = true);

public enum OccurrencePatternMode
{
    Linear,
    Circular
}

public sealed record OccurrencePatternRequest(
    string SourceOccurrenceName,
    OccurrencePatternMode Mode = OccurrencePatternMode.Linear,
    int CountX = 2,
    double SpacingXMm = 50.0,
    int CountY = 1,
    double SpacingYMm = 50.0,
    int CircularCount = 4,
    double CenterXMm = 0.0,
    double CenterYMm = 0.0,
    double RadiusMm = 50.0,
    double StartAngleDeg = 0.0,
    double TotalAngleDeg = 360.0,
    bool RotateWithPattern = true);

public enum AssemblyConfigAction
{
    List,
    Add,
    Apply
}

public sealed record AssemblyConfigurationResult(
    string ActiveConfiguration,
    IReadOnlyList<string> Configurations,
    string Message);

public sealed record ConstructionSurfaceInfo(
    string Collection,
    int Index,
    string Name,
    int FaceCount);

public sealed record SheetMetalNormalCutoutRequest(
    string ShapeType, // "Circle", "Rectangle", or "Polygon"
    double CenterXMm = 0,
    double CenterYMm = 0,
    double? DiameterMm = null,
    double? WidthMm = null,
    double? DepthMm = null,
    IReadOnlyList<Point2D>? PolygonPointsMm = null,
    double? CutDepthMm = null, // null = ThroughAll
    PlaneReference Plane = default,
    double PlaneOffsetMm = 0,
    bool FlipSide = false);

public sealed record SheetMetalDimpleRequest(
    string ShapeType, // "Circle", "Rectangle", or "Polygon"
    double DepthMm,
    double CenterXMm = 0,
    double CenterYMm = 0,
    double? DiameterMm = null,
    double? WidthMm = null,
    double? ProfileDepthMm = null,
    IReadOnlyList<Point2D>? PolygonPointsMm = null,
    double? PunchRadiusMm = null,
    double? DieRadiusMm = null,
    double TaperAngleDeg = 0.0,
    PlaneReference Plane = default,
    double PlaneOffsetMm = 0,
    bool FlipDepthSide = false);

public sealed record SheetMetalLouverRequest(
    Point2D LineStartMm,
    Point2D LineEndMm,
    double DepthMm,
    double HeightMm,
    bool FormedEnd = true,
    double? DieRadiusMm = null,
    PlaneReference Plane = default,
    double PlaneOffsetMm = 0,
    bool FlipDepthDirection = false,
    bool FlipHeightDirection = false);

public sealed record DraftSheetInfo(
    int Index,
    string Name,
    bool IsActive,
    int DrawingViewCount);

public enum DraftSheetAction
{
    Add,
    Activate,
    Rename,
    Delete
}

public sealed record DetailViewRequest(
    int SourceViewIndex,
    double CenterXMm,
    double CenterYMm,
    double RadiusMm,
    double Scale,
    double TargetXMm,
    double TargetYMm,
    bool Independent = false);

public sealed record SectionViewRequest(
    int SourceViewIndex,
    double LineStartXMm,
    double LineStartYMm,
    double LineEndXMm,
    double LineEndYMm,
    double TargetXMm,
    double TargetYMm);

// === Tier 4: Advanced Surfacing (Loft, Sweep, Stitch, Trim), Sheet Metal Forming II (Gusset, CloseCorner, Etch) & Draft II (AuxiliaryView, CenterMarks, CenterLines, Tables) ===

public sealed record LoftedSurfaceRequest(
    IReadOnlyList<LoftSection> Sections,
    PlaneReference BasePlane = default,
    bool WantEndCaps = false);

public sealed record SweptSurfaceRequest(
    IReadOnlyList<Point2D> PathPointsMm,
    double SectionDiameterMm,
    PlaneReference PathPlane = default,
    bool WantEndCaps = false);

public sealed record SurfaceReference(
    string Collection,
    int Index);

public enum TrimSurfaceSide
{
    Left,
    Right
}

public sealed record TrimSurfaceRequest(
    int ConstructionIndex,
    PlaneReference CuttingPlane = default,
    double PlaneOffsetMm = 0,
    TrimSurfaceSide AreaSide = TrimSurfaceSide.Left);

public sealed record SheetMetalGussetRequest(
    int? BendFaceIndex = null,
    int? BendEdgeIndex = null,
    double DistanceFromEdgeMm = 20.0,
    double DepthMm = 6.0,
    double WidthMm = 6.0,
    double TaperAngleDeg = 0.0,
    bool RoundShape = true,
    double FormedRadiusMm = 1.0,
    bool IncludeRounding = true,
    double PunchRadiusMm = 1.0,
    double DieRadiusMm = 1.0);

public enum CloseCornerClosureType
{
    CloseFaces,
    OverlapFaces
}

public enum CloseCornerTreatmentType
{
    Off,
    Intersect,
    CircularCutout,
    UCutout,
    VCutout,
    SquareCutout,
    Miter
}

public sealed record SheetMetalCloseCornerRequest(
    int? EdgeIndex = null,
    CloseCornerClosureType ClosureType = CloseCornerClosureType.CloseFaces,
    CloseCornerTreatmentType TreatmentType = CloseCornerTreatmentType.Off,
    double TreatmentDiameterMm = 2.0,
    double CornerGapMm = 0.5,
    double OverlapRatio = 0.0);

public sealed record SheetMetalEtchRequest(
    IReadOnlyList<Point2D> PathPointsMm,
    bool ClosedProfile = false,
    PlaneReference Plane = default,
    double PlaneOffsetMm = 0);

public sealed record AuxiliaryViewRequest(
    int SourceViewIndex,
    double FoldStartXMm,
    double FoldStartYMm,
    double FoldEndXMm,
    double FoldEndYMm,
    double TargetXMm,
    double TargetYMm);

public sealed record DraftTableRequest(
    IReadOnlyList<string> ColumnHeaders,
    IReadOnlyList<IReadOnlyList<string>>? Rows = null,
    string? Title = null,
    double OriginXMm = 50.0,
    double OriginYMm = 250.0,
    double ColumnWidthMm = 40.0);

// === Tier 5: Advanced Surfacing (Ruled, Bounded, BlueSurf, MidSurface), Draft GD&T/BrokenOut, & Assembly Adjustable/Family/Alternate ===

public enum RuledSurfaceType
{
    Natural,
    TangentContinuous,
    NormalToPlane,
    TaperedToPlane
}

public sealed record RuledSurfaceRequest(
    IReadOnlyList<int> EdgeIndices,
    double LengthMm,
    RuledSurfaceType RuledType = RuledSurfaceType.Natural,
    double AngleDeg = 0.0,
    PlaneReference ReferencePlane = default,
    double PlaneOffsetMm = 0.0,
    bool FlipDirection = false,
    bool InsideSide = false);

public sealed record BoundedSurfaceRequest(
    IReadOnlyList<int> EdgeIndices);

public sealed record BlueSurfRequest(
    IReadOnlyList<LoftSection> Sections,
    PlaneReference BasePlane = default,
    bool WantEndCaps = false,
    bool Periodic = false);

public sealed record MidSurfaceRequest(
    double OffsetMm = 0.0,
    int ReferenceLayer = 0);

public sealed record BrokenOutSectionRequest(
    int TargetViewIndex,
    IReadOnlyList<Point2D> BoundaryPointsMm,
    double DepthMm);

public sealed record FeatureControlFrameRequest(
    string PrimaryFrame,
    double OriginXMm,
    double OriginYMm,
    string? SecondaryFrame = null,
    double? LeaderTargetXMm = null,
    double? LeaderTargetYMm = null);

public sealed record DatumFrameRequest(
    string DatumText,
    double OriginXMm,
    double OriginYMm,
    double? LeaderTargetXMm = null,
    double? LeaderTargetYMm = null);

public enum SurfaceFinishType
{
    Basic,
    Machined,
    NoMaterialRemoval
}

public enum SurfaceLayType
{
    None,
    Perpendicular,
    Parallel,
    Crossed,
    Circular,
    Radial,
    Particulate,
    Multi
}

public sealed record SurfaceFinishSymbolRequest(
    string RoughnessValue,
    double OriginXMm,
    double OriginYMm,
    SurfaceFinishType SymbolType = SurfaceFinishType.Machined,
    string? ProductionMethod = null,
    SurfaceLayType LaySymbol = SurfaceLayType.None,
    bool AllAround = false);

public enum AssemblyFamilyMemberAction
{
    List,
    Add,
    Activate,
    Rename,
    Delete
}

public sealed record AssemblyFamilyResult(
    bool IsFamilyOfAssemblies,
    bool IsAlternatePosition,
    string ActiveMember,
    IReadOnlyList<string> Members,
    string Message);
