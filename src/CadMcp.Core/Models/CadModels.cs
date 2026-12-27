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
    bool Suppressed,
    string? Status = null,
    bool IsFailed = false,
    string? StatusDescription = null);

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

public sealed record BoundingBoxExtremeOwner(
    double ValueMm,
    string OccurrenceName,
    string OccurrencePath);

public sealed record BoundingBoxExtremes(
    BoundingBoxExtremeOwner XMin,
    BoundingBoxExtremeOwner XMax,
    BoundingBoxExtremeOwner YMin,
    BoundingBoxExtremeOwner YMax,
    BoundingBoxExtremeOwner ZMin,
    BoundingBoxExtremeOwner ZMax);

public sealed record OccurrenceBoundingBox(
    string OccurrenceName,
    string OccurrencePath,
    Point3D MinMm,
    Point3D MaxMm,
    double SizeXMm,
    double SizeYMm,
    double SizeZMm,
    bool Visible,
    bool IsSubassembly);

public sealed record BoundingBoxResult(
    Point3D MinMm,
    Point3D MaxMm,
    double SizeXMm,
    double SizeYMm,
    double SizeZMm,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    BoundingBoxExtremes? Extremes = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyList<OccurrenceBoundingBox>? Occurrences = null);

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
    bool Closed = true,
    IReadOnlyList<IReadOnlyList<Point2D>>? LoopsMm = null,
    IReadOnlyList<IReadOnlyList<Point2D>>? HoleLoopsMm = null);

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
    string ShapeType, // "Circle", "Rectangle", "Polygon", "Ellipse", or "Spline"
    double? DiameterMm = null,
    double? WidthMm = null,
    double? DepthMm = null,
    double CenterXMm = 0,
    double CenterYMm = 0,
    IReadOnlyList<Point2D>? PolygonPointsMm = null,
    IReadOnlyList<IReadOnlyList<Point2D>>? LoopsMm = null,
    IReadOnlyList<IReadOnlyList<Point2D>>? HoleLoopsMm = null);

public sealed record LoftGuideCurve(
    IReadOnlyList<Point3D> PointsMm,
    string CurveType = "Spline"); // "Spline" (3D B-spline) or "Polyline" (3D line segments)

public sealed record LoftRequest(
    PlaneReference BasePlane,
    IReadOnlyList<LoftSection> Sections,
    bool IsCutout = false,
    IReadOnlyList<LoftGuideCurve>? GuideCurves = null,
    bool SmoothSpline = false,
    double? FitToleranceMm = null,
    bool AlignStartVertices = true,
    string StartContinuity = "Natural",
    double StartContinuityMagnitude = 1.0,
    string EndContinuity = "Natural",
    double EndContinuityMagnitude = 1.0);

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
    double PlaneOffsetMm = 0.0,
    double RotationOffsetDeg = 0.0);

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
    bool IncludeIsometric = true,
    string? ConfigurationName = null,
    string? PrimaryView = null,
    bool SingleViewOnly = false,
    bool ShadedWithEdges = false);

public sealed record OperationResult(
    bool Success,
    string Message,
    string? FeatureName = null,
    object? Details = null);

public sealed record CloseDocumentResult(
    bool Success,
    string Message,
    bool WasDirty,
    bool Saved);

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
    IReadOnlyList<string> ModelViews,
    int FeatureControlFrameCount = 0,
    int DatumFrameCount = 0,
    int BalloonCount = 0,
    int SurfaceFinishCount = 0,
    int WeldSymbolCount = 0);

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

public sealed record InterferencePairInfo(
    string OccurrenceA,
    string OccurrenceB,
    bool? Confirmed = null);

public sealed record InterferenceCheckResult(
    InterferenceStatus Status,
    int InterferenceCount,
    int CheckedSet1Count,
    InterferenceComparisonMode ComparisonMode,
    string Summary,
    IReadOnlyList<InterferencePairInfo>? Pairs = null,
    string? DocumentName = null);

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
    int SurfaceFinishSymbolCount = 0,
    int WeldSymbolCount = 0,
    int DatumTargetCount = 0,
    int EdgeConditionSymbolCount = 0,
    int DraftBendTableCount = 0);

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
    bool FlipProjectionSide = false,
    bool Symmetric = false);

// === Tier 3: Assembly Axial/Pattern/Explode/Config, Advanced Surfaces, Sheet Metal Forming, Multi-Sheet & Detail/Section Draft ===

public sealed record AxialMateRequest(
    string Occurrence1Name,
    string Occurrence2Name,
    int Face1Index = 0,
    int Face2Index = 0,
    bool FlipAlignment = false,
    bool UngroundSecond = true,
    bool FixedRotate = true);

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
    bool Periodic = false,
    IReadOnlyList<LoftGuideCurve>? GuideCurves = null,
    string StartContinuity = "Natural",
    double StartContinuityMagnitude = 1.0,
    string EndContinuity = "Natural",
    double EndContinuityMagnitude = 1.0,
    string GuideStartContinuity = "Natural",
    string GuideEndContinuity = "Natural",
    bool SmoothSpline = false,
    double? FitToleranceMm = null,
    bool AlignStartVertices = true);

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

// === Tier 6 (#1): Complete Assembly 3D Mates, Relation Lifecycle & Kinematic Articulation ===

public enum GearMateType
{
    RotaryRotary,
    RotaryLinear,
    LinearLinear
}

public enum GearRatioType
{
    NumberOfTeeth,
    NumberOfTurns
}

public sealed record GearMateRequest(
    string Occurrence1Name,
    string Occurrence2Name,
    int Face1Index = 0,
    int Face2Index = 0,
    GearMateType GearType = GearMateType.RotaryRotary,
    GearRatioType RatioType = GearRatioType.NumberOfTeeth,
    double Ratio1 = 20.0,
    double Ratio2 = 20.0,
    bool Flip = true,
    bool UnlockAxialRotation = true);

public sealed record AxialOffsetMateRequest(
    string Occurrence1Name,
    string Occurrence2Name,
    double OffsetMm,
    int Face1Index = 0,
    int Face2Index = 0,
    bool FixedOffset = true,
    bool FixedRotate = false,
    bool UngroundSecond = true);

public sealed record AngularMateRequest(
    string Occurrence1Name,
    string Occurrence2Name,
    double AngleDeg,
    int ReferencePlane1Index = 2,
    int ReferencePlane2Index = 2,
    int MeasurePlane1Index = 1,
    bool ReverseElement1 = false,
    bool ReverseElement2 = false,
    bool MeasureToPositiveSide = true,
    bool MeasureFromPositiveSide = true,
    bool MeasureCcw = true,
    bool UngroundSecond = true,
    double? RangeLowDeg = null,
    double? RangeHighDeg = null);

public sealed record TangentMateRequest(
    string Occurrence1Name,
    string Occurrence2Name,
    int Face1Index = 0,
    int Face2Index = 0,
    double OffsetMm = 0.0,
    bool HalfSpacePositive = true,
    bool UngroundSecond = true);

public enum PointMateKeyPoint
{
    StartPoint,
    MidPoint,
    EndPoint,
    CenterPoint
}

public sealed record PointMateRequest(
    string Occurrence1Name,
    string Occurrence2Name,
    int Edge1Index = 1,
    PointMateKeyPoint KeyPoint1 = PointMateKeyPoint.StartPoint,
    int Edge2Index = 1,
    PointMateKeyPoint KeyPoint2 = PointMateKeyPoint.StartPoint,
    bool UngroundSecond = true);

public sealed record CenterPlaneMateRequest(
    string PlacementOccurrenceName,
    int PlacementFace1Index,
    int PlacementFace2Index,
    string TargetOccurrenceName,
    int TargetFace1Index,
    int TargetFace2Index,
    bool UngroundPlacement = true);

public sealed record CoordinateSystemMateRequest(
    string Occurrence1Name,
    string Occurrence2Name,
    int CoordSys1Index = 1,
    int CoordSys2Index = 1,
    bool UngroundSecond = true);

public sealed record AssemblyRelationInfo(
    int Index,
    string Name,
    string RelationType,
    bool Solved,
    bool Suppressed,
    string? Occurrence1,
    string? Occurrence2,
    double? OffsetMm,
    double? AngleDeg,
    double? Ratio1,
    double? Ratio2,
    bool? FixedRotate);

public enum AssemblyRelationAction
{
    Suppress,
    Unsuppress,
    Delete,
    SetOffset,
    SetAngle,
    SetFixedRotate,
    Flip
}

public enum DragComponentMode
{
    Rotation,
    Translation
}

public sealed record DragComponentRequest(
    string OccurrenceName,
    DragComponentMode Mode,
    double Amount,
    double DirectionX = 0.0,
    double DirectionY = 0.0,
    double DirectionZ = 1.0,
    bool DetectCollisions = false,
    bool AllPartsCollision = false,
    bool ConsiderMovingParts = true,
    bool ConsiderInactiveParts = false,
    bool MoveGroundedParts = false,
    double SensitivityMm = 1.0);

public sealed record DragComponentResult(
    string OccurrenceName,
    DragComponentMode Mode,
    double RequestedAmount,
    OccurrenceTransformInfo Before,
    OccurrenceTransformInfo After,
    Point3D DeltaOriginMm,
    Point3D DeltaRotationDeg,
    bool CollisionFound,
    IReadOnlyList<string> CollidingOccurrences,
    string Message);

public sealed record KinematicSweepRequest(
    string OccurrenceName,
    DragComponentMode Mode,
    double TotalAmount,
    int Steps = 6,
    double DirectionX = 0.0,
    double DirectionY = 0.0,
    double DirectionZ = 1.0,
    IReadOnlyList<string>? TrackedOccurrences = null,
    bool DetectInterference = true,
    bool StopOnCollision = false,
    string? CaptureFramesDirectory = null,
    int FrameWidth = 1280,
    int FrameHeight = 720);

public sealed record KinematicSweepStep(
    int StepIndex,
    double CumulativeAmount,
    IReadOnlyList<OccurrenceTransformInfo> TrackedTransforms,
    InterferenceStatus InterferenceStatus,
    int InterferenceCount,
    bool DragCollisionFound,
    string? CapturedFramePath);

public sealed record KinematicSweepResult(
    string OccurrenceName,
    DragComponentMode Mode,
    int CompletedSteps,
    int RequestedSteps,
    bool AnyInterferenceDetected,
    int? FirstCollisionStep,
    IReadOnlyList<KinematicSweepStep> Steps,
    string Message);

// === Tier 6 (#2): Surface Editing & 3D Construction Curves ===

public enum ExtendSurfaceType
{
    Natural,
    Linear,
    LinearTangentContinuous,
    LinearCurvatureContinuous,
    Reflective,
    ConstantRadiusArc
}

public sealed record ExtendSurfaceRequest(
    int ConstructionIndex,
    IReadOnlyList<int> EdgeIndices,
    double ExtensionDistanceMm,
    ExtendSurfaceType ExtensionType = ExtendSurfaceType.Linear);

public sealed record IntersectSurfacesRequest(
    IReadOnlyList<int> ConstructionIndices,
    bool Invert = false,
    bool StitchBodies = false,
    bool HealBodies = false,
    double StitchToleranceMm = 0.1);

public sealed record SplitCurveRequest(
    int ConstructionIndex,
    int EdgeIndex = 1,
    PlaneReference CuttingPlane = default,
    double PlaneOffsetMm = 0.0);

public sealed record IntersectionCurveRequest(
    int Construction1Index,
    int Face1Index,
    int Construction2Index,
    int Face2Index);

public enum DerivedCurveType
{
    Composite,
    Curve
}

public sealed record DerivedCurveRequest(
    IReadOnlyList<int> EdgeIndices,
    DerivedCurveType CurveType = DerivedCurveType.Composite,
    int? ConstructionIndex = null);

public sealed record CrossCurveRequest(
    IReadOnlyList<Point2D> Profile1PointsMm,
    PlaneReference Plane1,
    IReadOnlyList<Point2D> Profile2PointsMm,
    PlaneReference Plane2,
    double Plane1OffsetMm = 0.0,
    double Plane2OffsetMm = 0.0);

public enum IsoclineDirection
{
    Left,
    Right
}

public sealed record IsoclineCurveRequest(
    IReadOnlyList<int> FaceIndices,
    double AngleDeg,
    PlaneReference ReferencePlane = default,
    double PlaneOffsetMm = 0.0,
    IsoclineDirection Direction = IsoclineDirection.Left);

// === Tier 6 (#3): Draft Engineering Symbols & Specialized Tables ===

public enum WeldSymbolType
{
    None,
    Fillet,
    Spot,
    Seam,
    Bevel,
    VGroove,
    Slot,
    Square,
    UGroove,
    FlangeEdge,
    FlangeCorner,
    Backing,
    JGroove,
    FlareV,
    FlareBevel
}

public sealed record WeldSymbolRequest(
    double OriginXMm,
    double OriginYMm,
    WeldSymbolType TopType = WeldSymbolType.Fillet,
    WeldSymbolType BottomType = WeldSymbolType.None,
    string? TopNote = null,
    string? BottomNote = null,
    string? TailNote = null,
    bool WeldAllAround = false,
    bool WeldInField = false);

public enum DatumTargetType
{
    Regular,
    Movable,
    AlignedMovable
}

public sealed record DatumTargetRequest(
    string DatumReference,
    double OriginXMm,
    double OriginYMm,
    string? DatumNumber = null,
    string? DatumAreaSize = null,
    DatumTargetType TargetType = DatumTargetType.Regular);

public sealed record EdgeConditionSymbolRequest(
    double OriginXMm,
    double OriginYMm,
    string? UpperTolerance = null,
    string? LowerTolerance = null,
    string? Direction1Tolerance = null,
    string? Direction2Tolerance = null);

public sealed record DraftBendTableRequest(
    int SourceViewIndex = 1,
    string SavedSettings = "",
    bool AutoBalloon = true);

// === Tier 6 (#27): 3D PMI & Model-Based Definition (MBD) Authoring ===

public sealed record PmiLinearDimensionRequest(
    int EdgeIndex,
    PlaneReference Plane = default,
    double PlaneOffsetMm = 0.0);

public sealed record PmiFeatureControlFrameRequest(
    int EdgeIndex,
    string PrimaryFrame,
    string? SecondaryFrame = null,
    PlaneReference Plane = default,
    double PlaneOffsetMm = 0.0);

public sealed record PmiDatumFrameRequest(
    int EdgeIndex,
    string DatumText,
    PlaneReference Plane = default,
    double PlaneOffsetMm = 0.0);

public sealed record PmiCalloutRequest(
    int EdgeIndex,
    string Text,
    bool IsCallout = true,
    PlaneReference Plane = default,
    double PlaneOffsetMm = 0.0);

public sealed record PmiSurfaceFinishRequest(
    int EdgeIndex,
    string RoughnessValue,
    SurfaceFinishType SymbolType = SurfaceFinishType.Machined,
    string? ProductionMethod = null,
    SurfaceLayType LaySymbol = SurfaceLayType.None,
    PlaneReference Plane = default,
    double PlaneOffsetMm = 0.0);

public sealed record PmiWeldSymbolRequest(
    int EdgeIndex,
    WeldSymbolType TopType = WeldSymbolType.Fillet,
    WeldSymbolType BottomType = WeldSymbolType.None,
    string? TopNote = null,
    string? BottomNote = null,
    string? TailNote = null,
    bool WeldAllAround = false,
    bool WeldInField = false,
    PlaneReference Plane = default,
    double PlaneOffsetMm = 0.0);

// === Tutorial-Driven Generalized Capabilities (#31: G1–G3) ===

public sealed record ExtrudeTextRequest(
    string Text,
    double HeightMm,
    double DepthMm,
    string FontName = "Arial",
    bool Bold = true,
    bool Italic = false,
    double CenterXMm = 0.0,
    double CenterYMm = 0.0,
    double RotationDeg = 0.0,
    bool IsCutout = false,
    PlaneReference Plane = default,
    double PlaneOffsetMm = 0.0,
    ExtrudeDirection Direction = ExtrudeDirection.Positive);

public sealed record SketchSegment2D(
    string Kind, // "Line" | "ArcCenter" | "Arc3Pt" | "Circle"
    double X1,
    double Y1,
    double X2 = 0.0,
    double Y2 = 0.0,
    double X3 = 0.0,
    double Y3 = 0.0,
    double RadiusMm = 0.0);

public enum SketchProfileSide
{
    Auto = 0,
    Left = 1,
    Right = 2
}

public sealed record ExtrudeSketchRequest(
    IReadOnlyList<SketchSegment2D> Segments,
    double DepthMm,
    bool IsCutout = false,
    PlaneReference Plane = default,
    double PlaneOffsetMm = 0.0,
    ExtrudeDirection Direction = ExtrudeDirection.Positive,
    SketchProfileSide ProfileSide = SketchProfileSide.Auto);

public enum FaceStyleTarget
{
    Body,
    Feature,
    Faces
}

public sealed record FaceStyleInfo(
    int Index,
    string Name,
    double Red,
    double Green,
    double Blue);

public sealed record FaceStyleRequest(
    string StyleName,
    FaceStyleTarget Target = FaceStyleTarget.Body,
    string? FeatureName = null,
    IReadOnlyList<int>? FaceIndices = null,
    double? Red = null,
    double? Green = null,
    double? Blue = null);

// === Intermediate Tutorial / Tier 9 (#12): Electrical Wire Harness & 3D Route Paths ===

public sealed record WireHarnessConductorRequest(
    IReadOnlyList<Point3D> WaypointsMm,
    double OuterDiameterMm = 3.0,
    string Description = "18AWG",
    double? Red = null,
    double? Green = null,
    double? Blue = null,
    bool CreatePhysicalConductor = true,
    string? Name = null,
    double AddedLengthMm = 0.0);

public sealed record WireHarnessConductorInfo(
    int Index,
    string Name,
    string Kind,
    string Description,
    double TrueLengthMm,
    double CutLengthMm,
    double OuterDiameterMm,
    int ColorRef);

public sealed record WireHarnessSummary(
    int PathCount,
    int HarnessCount,
    IReadOnlyList<WireHarnessConductorInfo> Conductors);

// === Advanced Tutorials (#33) / Tier 7 (#6): Synchronous Direct Editing (G10) ===

public enum SyncConnectedFaceBehavior
{
    ExtendTrim = 0,
    Tip = 1,
    Lift = 2
}

public sealed record SyncMoveFacesRequest(
    IReadOnlyList<int> FaceIndices,
    double DirectionX,
    double DirectionY,
    double DirectionZ,
    double DistanceMm,
    SyncConnectedFaceBehavior ConnectedFaceBehavior = SyncConnectedFaceBehavior.ExtendTrim,
    bool Copy = false,
    bool Detach = false);

public sealed record SyncRotateFacesRequest(
    IReadOnlyList<int> FaceIndices,
    Point3D AxisStartMm,
    Point3D AxisEndMm,
    double AngleDeg,
    SyncConnectedFaceBehavior ConnectedFaceBehavior = SyncConnectedFaceBehavior.ExtendTrim,
    bool Copy = false,
    bool Detach = false);

public sealed record SyncRadiateFacesRequest(
    IReadOnlyList<int> FaceIndices,
    double DeltaRadiusMm,
    bool RadiateAllCoaxialFaces = true);

// === Tutorial Batch 1 (G11): Planar Face-to-Face Assembly Mate ===

public sealed record PlanarFaceMateRequest(
    string Occurrence1Name,
    string Occurrence2Name,
    int Face1Index = 0,
    int Face2Index = 0,
    bool AlignNormals = false,
    double OffsetMm = 0.0,
    bool FixedOffset = true,
    bool UngroundSecond = true);

// === Issues #50-#57: Batch Slices, Variable/Face Fillets, Shell Unique Thicknesses, Conformal Surface Recesses, Mesh/RE ===

public sealed record BatchSliceItem(
    string Plane = "TopXY",
    double PlaneOffsetMm = 0,
    double ThicknessMm = 1.0,
    ExtrudeDirection Direction = ExtrudeDirection.Positive,
    bool IsCutout = false,
    IReadOnlyList<Point2D>? PolygonPointsMm = null,
    IReadOnlyList<IReadOnlyList<Point2D>>? LoopsMm = null,
    IReadOnlyList<IReadOnlyList<Point2D>>? HoleLoopsMm = null);

public sealed record BatchExtrudePolygonsRequest(
    string? SlicesFilePath = null,
    IReadOnlyList<BatchSliceItem>? Slices = null,
    bool ContinueOnError = false,
    bool BooleanUnion = false,
    bool DeleteFailedFeatures = false);

public sealed record GroupFeaturesRequest(
    string GroupName,
    IReadOnlyList<string>? FeatureNames = null,
    int? StartIndex = null,
    int? EndIndex = null,
    string? BodyNameOrIndex = null);

public sealed record FeatureGroupInfo(
    int Index,
    string Name,
    int MemberCount,
    bool Suppressed,
    string? Status = null);

public sealed record UniqueFaceThickness(
    int FaceIndex,
    double ThicknessMm);

public sealed record VariableFilletRequest(
    int EdgeIndex,
    double StartRadiusMm,
    double EndRadiusMm,
    bool RollAcrossTangentEdges = false);

public sealed record FaceBlendRequest(
    int Face1Index,
    int Face2Index,
    double RadiusMm,
    bool ReverseFace1Side = false,
    bool ReverseFace2Side = false,
    bool TrimInput = true,
    bool TrimOutput = true);

public sealed record ProjectCurveToFaceRequest(
    PlaneReference SketchPlane,
    double PlaneOffsetMm,
    string ShapeType, // "Circle", "Rectangle", "Polygon", "Spline"
    IReadOnlyList<int> TargetFaceIndices,
    double? DiameterMm = null,
    double? WidthMm = null,
    double? DepthMm = null,
    double CenterXMm = 0,
    double CenterYMm = 0,
    IReadOnlyList<Point2D>? PolygonPointsMm = null,
    string Direction = "Normal", // "Normal", "ReverseNormal", "Both"
    double ProjectionDepthMm = 500.0);

public sealed record SplitFaceRequest(
    IReadOnlyList<int> TargetFaceIndices,
    PlaneReference? CuttingPlane = null,
    double PlaneOffsetMm = 0.0,
    int? ConstructionIndex = null,
    ProjectCurveToFaceRequest? ProjectedSketch = null);

public sealed record OffsetFaceRequest(
    IReadOnlyList<int> FaceIndices,
    double DistanceMm, // negative = inward recess, positive = outward emboss
    bool RecreateBlends = true);

public sealed record ImportMeshRequest(
    string FilePath,
    double ScaleX = 1.0,
    double ScaleY = 1.0,
    double ScaleZ = 1.0,
    string? TemplatePath = null,
    string ImportUnits = "mm");

public sealed record MeshRepairRequest(
    bool Heal = true,
    bool Optimize = true,
    bool Clean = true,
    bool FullBodyOptimize = false,
    bool DeleteFacets = false,
    bool FillHoles = true,
    string FillHoleType = "Linear"); // "Linear", "Refined", "Tangent", "Curvature"

public sealed record ExtractMeshSectionsRequest(
    PlaneReference BasePlane,
    double StartOffsetMm,
    double EndOffsetMm,
    double StepMm,
    bool SamplePolylines = false,
    bool CreateSketches = false,
    bool SmoothSpline = false,
    double SampleToleranceMm = 0.25,
    string? SketchNamePrefix = null,
    bool DeleteIntersectionCurvesAfter = false);

// Issue #58: Standalone Reusable Sketches & Extrude/Loft-from-Sketch
public sealed record CreateSketchRequest(
    PlaneReference Plane = default,
    double PlaneOffsetMm = 0,
    IReadOnlyList<Point2D>? PointsMm = null,
    IReadOnlyList<IReadOnlyList<Point2D>>? LoopsMm = null,
    IReadOnlyList<IReadOnlyList<Point2D>>? HoleLoopsMm = null,
    bool SmoothSpline = false,
    double? FitToleranceMm = null,
    string? Name = null,
    bool Visible = true,
    string? ShapeType = null,
    double? DiameterMm = null,
    double? WidthMm = null,
    double? DepthMm = null,
    double CenterXMm = 0,
    double CenterYMm = 0);

public sealed record BatchSketchItem(
    string Plane = "TopXY",
    double PlaneOffsetMm = 0,
    IReadOnlyList<Point2D>? PointsMm = null,
    IReadOnlyList<Point2D>? PolygonPointsMm = null,
    IReadOnlyList<IReadOnlyList<Point2D>>? LoopsMm = null,
    IReadOnlyList<IReadOnlyList<Point2D>>? HoleLoopsMm = null,
    bool SmoothSpline = false,
    double? FitToleranceMm = null,
    string? Name = null,
    bool Visible = true);

public sealed record BatchCreateSketchesRequest(
    string? SketchesFilePath = null,
    IReadOnlyList<BatchSketchItem>? Sketches = null,
    bool ContinueOnError = false);

public sealed record SketchInfo(
    int Index,
    string Name,
    int ProfileCount,
    int CurveCount,
    bool Visible,
    string? Status = null,
    Point3D? OriginMm = null,
    Point3D? Normal = null);

public sealed record ExtrudeFromSketchRequest(
    string? SketchNameOrIndex = null,
    IReadOnlyList<string>? SketchNamesOrIndices = null,
    double DepthMm = 10.0,
    ExtrudeDirection Direction = ExtrudeDirection.Positive,
    bool IsCutout = false,
    bool HideSketchesAfter = false,
    bool ContinueOnError = false);

public sealed record LoftFromSketchesRequest(
    IReadOnlyList<string> SketchNamesOrIndices,
    bool IsCutout = false,
    string StartContinuity = "None",
    double StartContinuityMagnitude = 1.0,
    string EndContinuity = "None",
    double EndContinuityMagnitude = 1.0,
    bool HideSketchesAfter = false);

// Issue #61: Standalone Sketch Lifecycle & BlueSurf-from-Sketches
public sealed record SetSketchVisibleRequest(
    bool Visible,
    string? SketchNameOrIndex = null,
    IReadOnlyList<string>? SketchNamesOrIndices = null,
    bool All = false);

public sealed record BlueSurfFromSketchesRequest(
    IReadOnlyList<string> SketchNamesOrIndices,
    bool WantEndCaps = false,
    bool Periodic = false,
    IReadOnlyList<LoftGuideCurve>? GuideCurves = null,
    string StartContinuity = "Natural",
    double StartContinuityMagnitude = 1.0,
    string EndContinuity = "Natural",
    double EndContinuityMagnitude = 1.0,
    bool HideSketchesAfter = false);

// === Tier 7 (#4): Family of Parts, Part Configurations, Adjustable Parts, Divided/Copied/Pattern Parts ===

public enum PartFamilyAction
{
    List,
    Add,
    Copy,
    Apply,
    Populate,
    Rename,
    Delete,
    AddFamilyVariable,
    RemoveFamilyVariable,
    SetVariableOverride,
    SuppressFeature,
    UnsuppressFeature,
    SetMaterial
}

public sealed record PartFamilyRequest(
    PartFamilyAction Action,
    string? MemberName = null,
    string? NewMemberName = null,
    string? VariableName = null,
    double? VariableValue = null,
    string? FeatureName = null,
    string? OutputPath = null,
    string? MaterialName = null,
    string? Description = null);

public sealed record PartFamilyVariableOverride(
    string VariableName,
    string DisplayName,
    double Value,
    string Units);

public sealed record PartFamilyMemberInfo(
    int Index,
    string Name,
    string DocumentName,
    string Description,
    string Status,
    string Material,
    IReadOnlyList<string> SuppressedFeatures,
    IReadOnlyList<PartFamilyVariableOverride> VariableOverrides);

public sealed record PartFamilyResult(
    bool IsMaster,
    bool IsMember,
    bool IsSource,
    IReadOnlyList<string> FamilyVariables,
    IReadOnlyList<PartFamilyMemberInfo> Members,
    string Message);

public enum PartConfigAction
{
    List,
    Add,
    Apply,
    Update,
    Rename,
    Delete,
    TakeSnapshot,
    RestoreSnapshot
}

public sealed record PartConfigurationResult(
    IReadOnlyList<string> Configurations,
    string Message);

public sealed record AdjustableVariableEntry(
    string VariableName,
    string? Note = null);

public sealed record AdjustableVariableInfo(
    string VariableName,
    string DisplayName,
    double Value,
    string Units,
    string Note);

public sealed record AdjustablePartInfo(
    bool IsAdjustablePart,
    bool AdjustToFit,
    IReadOnlyList<AdjustableVariableInfo> Variables,
    string Message);

public sealed record SetAdjustablePartRequest(
    IReadOnlyList<AdjustableVariableEntry>? Variables = null,
    bool? AdjustToFit = null,
    bool ClearAll = false);

public enum DividedPartAction
{
    List,
    Add,
    Populate,
    PopulateAll,
    Delete
}

public sealed record DividedPartRequest(
    DividedPartAction Action,
    PlaneReference CuttingPlane = default,
    double PlaneOffsetMm = 0,
    bool ReverseCutDirection = false,
    string? OutputPath = null,
    bool Populate = false,
    int? DividedPartIndex = null);

public sealed record DividedPartInfo(
    int Index,
    int Order,
    string CutDirection,
    string Status,
    string DocumentName,
    bool IsRemainder);

public sealed record DividedPartListResult(
    IReadOnlyList<DividedPartInfo> Items,
    string Message);

public sealed record SaveMirrorPartRequest(
    string OutputPath,
    PlaneReference MirrorPlane = default,
    double PlaneOffsetMm = 0,
    bool LinkToOriginal = true);

public sealed record InsertCopiedPartRequest(
    string SourceFilePath,
    double ScaleX = 1.0,
    double ScaleY = 1.0,
    double ScaleZ = 1.0,
    PlaneReference? MirrorPlane = null,
    double MirrorPlaneOffsetMm = 0,
    bool Flatten = false,
    string? FamilyOfPartsMember = null,
    bool MergeIntoSingleBody = false,
    string? ConfigName = null,
    bool DeleteVoids = false);

public sealed record CopiedPartInfo(
    int ModelIndex,
    int Index,
    string Name,
    string FileName,
    string FamilyOfPartsMember,
    string ConfigName,
    double? ScaleX,
    double? ScaleY,
    double? ScaleZ,
    bool IsBroken,
    bool IsUpToDate,
    bool IsFlattened,
    bool LinkMaterial,
    bool MergeIntoSingleBody);

public enum CopiedPartAction
{
    Update,
    SetScale,
    BreakLinks,
    Delete
}

public sealed record ManageCopiedPartRequest(
    CopiedPartAction Action,
    string CopiedPartNameOrIndex,
    double? ScaleX = null,
    double? ScaleY = null,
    double? ScaleZ = null,
    int? ModelIndex = null);

public enum PatternPartMode
{
    Rectangular,
    Circular
}

public sealed record PatternPartRequest(
    PatternPartMode Mode,
    PlaneReference Plane = default,
    double PlaneOffsetMm = 0,
    int CountX = 2,
    int CountY = 1,
    double SpacingXMm = 50.0,
    double SpacingYMm = 50.0,
    Point2D? AxisCenterMm = null,
    double RadiusMm = 50.0,
    int CircularCount = 4,
    double TotalAngleDeg = 360.0,
    string? BodyNameOrIndex = null);

// === Tier 7 (#5): Advanced Sheet Metal Completeness ===

public enum LoftedFlangeSectionShape
{
    OpenPolyline,
    OpenArc,
    OpenRectangle
}

public sealed record LoftedFlangeSection(
    LoftedFlangeSectionShape Shape,
    double PlaneOffsetMm,
    IReadOnlyList<Point2D>? PointsMm = null,
    double CenterXMm = 0,
    double CenterYMm = 0,
    double? RadiusMm = null,
    double StartAngleDeg = -89.0,
    double SweepAngleDeg = 358.0,
    double? WidthMm = null,
    double? DepthMm = null,
    double GapMm = 1.0);

public sealed record LoftedFlangeRequest(
    IReadOnlyList<LoftedFlangeSection> Sections,
    PlaneReference BasePlane = default,
    double BendRadiusMm = 1.5,
    double NeutralFactor = 0.33,
    bool FlipThicknessSide = false);

public enum MultiEdgeFlangeWidthType
{
    FullEdge,
    CenterOfEdge,
    StartOnEndEdge,
    EndOnEndEdge,
    FromBothEndsOfEdge
}

public enum SheetMetalBendReliefType
{
    Square,
    Round,
    None
}

public sealed record MultiEdgeFlangeRequest(
    IReadOnlyList<int> EdgeIndices,
    double LengthMm,
    double BendAngleDeg = 90.0,
    double? InsideRadiusMm = null,
    bool FlipSide = false,
    bool ApplyMiter = true,
    MultiEdgeFlangeWidthType WidthType = MultiEdgeFlangeWidthType.FullEdge,
    double? WidthOrOffset1Mm = null,
    double? WidthOrOffset2Mm = null,
    SheetMetalBendReliefType? BendReliefType = null,
    double? BendReliefWidthMm = null,
    double? BendReliefDepthMm = null);

public sealed record SheetMetalDrawnCutoutRequest(
    string ShapeType,
    double DepthMm,
    double CenterXMm = 0,
    double CenterYMm = 0,
    double? DiameterMm = null,
    double? WidthMm = null,
    double? ProfileDepthMm = null,
    IReadOnlyList<Point2D>? PolygonPointsMm = null,
    double? DieRadiusMm = null,
    double TaperAngleDeg = 0,
    double? ProfileCornerRadiusMm = null,
    bool RoundEdges = true,
    bool RoundCorners = false,
    bool MaterialOutside = false,
    PlaneReference Plane = default,
    double PlaneOffsetMm = 0,
    bool FlipDepthSide = false);

public enum BreakCornerType
{
    Chamfer,
    Round
}

public sealed record BreakCornerRequest(
    IReadOnlyList<int>? EdgeIndices,
    BreakCornerType CornerType = BreakCornerType.Chamfer,
    double SetbackOrRadiusMm = 3.0,
    double MaxAutoEdgeLengthMm = 10.0);

public enum SheetMetalBendLocation
{
    Symmetric,
    Inside,
    Outside,
    Left,
    Right
}

public sealed record SheetMetalBendRequest(
    Point2D LineStartMm,
    Point2D LineEndMm,
    double BendAngleDeg = 90.0,
    PlaneReference Plane = default,
    double PlaneOffsetMm = 0,
    double? BendRadiusMm = null,
    SheetMetalBendLocation BendLocation = SheetMetalBendLocation.Symmetric,
    bool MoveLeft = false,
    bool ReverseNormal = false);

public sealed record ChangeBendAngleRequest(
    double IncludedAngleDeg,
    int? BendFaceIndex = null,
    int? ReferenceFaceIndex = null);

public enum BendBulgeReliefShape
{
    Circular,
    UShaped,
    VShaped
}

public sealed record BendBulgeReliefRequest(
    BendBulgeReliefShape Shape = BendBulgeReliefShape.UShaped,
    double RadiusMm = 1.5,
    double WidthMm = 3.0,
    double DepthMm = 2.0,
    int? BendFaceIndex = null,
    int? EndVertexIndex = null);

public enum TabAndSlotPatternType
{
    Fit,
    Fill
}

public enum TabAndSlotGapType
{
    Single,
    Multiple
}

public enum TabAndSlotTreatmentType
{
    None,
    Round,
    Chamfer
}

public sealed record TabAndSlotRequest(
    int TabEdgeIndex,
    int SlotFaceIndex,
    int NumberOfTabs = 3,
    double TabLengthMm = 10.0,
    double TabSpacingMm = 20.0,
    double StartOffsetMm = 8.0,
    double EndOffsetMm = 8.0,
    double TabHeightMm = 2.0,
    TabAndSlotPatternType PatternType = TabAndSlotPatternType.Fit,
    TabAndSlotGapType GapType = TabAndSlotGapType.Single,
    double SlotLengthGapMm = 0.25,
    double SlotWidthGapMm = 0.25,
    double SlotDepthGapMm = 0.25,
    TabAndSlotTreatmentType TabTreatment = TabAndSlotTreatmentType.None,
    double TabTreatmentSizeMm = 0.0,
    TabAndSlotTreatmentType SlotTreatment = TabAndSlotTreatmentType.None,
    double SlotTreatmentSizeMm = 0.0,
    string? TabBodyNameOrIndex = null,
    string? SlotBodyNameOrIndex = null,
    bool ReverseStartVertex = false);

public sealed record MatchFlangeFaceRequest(
    int FlangeFaceIndex,
    PlaneReference TargetPlane = default,
    double TargetPlaneOffsetMm = 0,
    double OffsetMm = 0,
    bool FlipOffsetSide = false);

public enum DeleteSheetMetalFaceType
{
    ZeroBendRadius,
    SystemRelief,
    Both
}

public sealed record RipEdgesRequest(
    IReadOnlyList<int> EdgeIndices);

public enum ConvertToSheetMetalBendReliefType
{
    Rectangular,
    Fillet,
    Rip
}

public sealed record ConvertToSheetMetalRequest(
    int? ReferenceFaceIndex = null,
    IReadOnlyList<int>? BendEdgeIndices = null,
    ConvertToSheetMetalBendReliefType BendReliefType = ConvertToSheetMetalBendReliefType.Rectangular,
    double BendReliefWidthMm = 2.0,
    double BendReliefLengthMm = 2.0);

public enum FlatPatternAction
{
    Get,
    Create,
    Update,
    SetCutSizeLimits,
    ActivateFlat,
    ActivateFormed,
    Delete
}

public enum FlatPatternModelType
{
    Developable,
    NonDevelopable,
    FlattenAnything
}

public sealed record FlatPatternRequest(
    FlatPatternAction Action = FlatPatternAction.Get,
    int? ReferenceFaceIndex = null,
    int? ReferenceEdgeIndex = null,
    FlatPatternModelType ModelType = FlatPatternModelType.Developable,
    double? MaxCutSizeXMm = null,
    double? MaxCutSizeYMm = null,
    bool ShowRangeBox = false,
    bool AlarmOnX = false,
    bool AlarmOnY = false);

public sealed record FlatPatternResult(
    bool HasFlatPatternModel,
    int FlatPatternCount,
    string? FeatureName,
    string? ModelType,
    bool IsActive,
    bool IsUpToDate,
    double? CutSizeXMm,
    double? CutSizeYMm,
    bool CutSizeViolation,
    double? MaxCutSizeXMm,
    double? MaxCutSizeYMm,
    string Message);

// === Tier 7 (#6): Direct Editing & Plastic/Mold Features ===

public enum RedefineFaceTangencyType
{
    Natural,
    TangentContinuous,
    CurvatureContinuous,
    NormalToPlane
}

public enum RedefineFacePatchTopology
{
    Minimal,
    Single,
    Multiple
}

public enum ResizeHoleExtentType
{
    ThroughAll,
    Finite,
    None
}

public enum DeleteHoleType
{
    FeaturesOnly,
    CylindersAndConesOnly,
    All
}

public enum LiveSectionAction
{
    List,
    Add,
    Delete
}

public enum VentExtentType
{
    ThroughAll,
    Finite,
    ThroughNext
}

public enum LipFeatureType
{
    Lip,
    Groove
}

public enum EnclosureShapeType
{
    Box,
    InsideCylinder,
    OutsideCylinder
}

public sealed record LineSegment2D(Point2D StartMm, Point2D EndMm);

public sealed record Circle2D(double CenterXMm, double CenterYMm, double DiameterMm);

public sealed record ReplaceFaceRequest(
    int FaceIndex,
    PlaneReference? TargetPlane = null,
    double TargetPlaneOffsetMm = 0.0,
    int? ConstructionSurfaceIndex = null,
    int ConstructionFaceIndex = 1,
    string? ConstructionSurfaceCollection = null);

public sealed record RedefineFaceRequest(
    IReadOnlyList<int> FaceIndices,
    IReadOnlyList<int>? BoundaryEdgeIndices = null,
    RedefineFaceTangencyType TangencyType = RedefineFaceTangencyType.Natural,
    RedefineFacePatchTopology PatchTopology = RedefineFacePatchTopology.Single,
    bool ReplaceFacesOnSolidBody = true);

public sealed record ResizeHolesRequest(
    IReadOnlyList<int> FaceIndices,
    double DiameterMm,
    ResizeHoleExtentType ExtentType = ResizeHoleExtentType.ThroughAll);

public sealed record ResizeRoundsRequest(
    IReadOnlyList<int> FaceIndices,
    double RadiusMm);

public sealed record ResizeBendsRequest(
    IReadOnlyList<int> FaceIndices,
    double RadiusMm);

public sealed record DeleteHolesRequest(
    int? FaceIndex = null,
    double? ThresholdDiameterMm = null,
    DeleteHoleType HoleType = DeleteHoleType.All);

public sealed record DeleteBlendRequest(
    int FaceIndex);

public sealed record DeleteRegionRequest(
    int BoundaryEdgeIndex,
    int SideIndicatorFaceIndex);

public sealed record OffsetEdgeRequest(
    int EdgeIndex,
    int FaceIndex,
    double OffsetDistanceMm,
    bool ReverseDirection = false);

public sealed record LiveSectionRequest(
    LiveSectionAction Action = LiveSectionAction.List,
    PlaneReference? Plane = null,
    double PlaneOffsetMm = 0.0,
    string? NameOrIndex = null);

public sealed record LiveSectionInfo(
    int Index,
    string Name,
    int EdgeCount,
    bool Visible,
    string Status);

public sealed record LiveSectionResult(
    int Count,
    IReadOnlyList<LiveSectionInfo> Sections,
    string Message);

public sealed record MountingBossRequest(
    IReadOnlyList<Point2D> LocationsMm,
    double BossDiameterMm,
    PlaneReference Plane = default,
    double PlaneOffsetMm = 0.0,
    bool FlipSide = false,
    bool MountingHoleEnabled = true,
    double? MountingHoleDiameterMm = null,
    double? MountingHoleDepthMm = null,
    bool RibsEnabled = false,
    int NumberOfRibs = 4,
    double? RibThicknessMm = null,
    double? RibOffsetMm = null,
    double? RibExtentMm = null,
    double RibGradeDeg = 0.0,
    double RibTaperDeg = 0.0,
    bool DraftEnabled = false,
    double DraftAngleDeg = 0.0,
    bool RoundEnabled = false,
    double RoundRadiusMm = 0.0);

public sealed record VentRequest(
    string BoundaryShape,
    PlaneReference Plane = default,
    double PlaneOffsetMm = 0.0,
    VentExtentType ExtentType = VentExtentType.ThroughAll,
    double? ExtentDepthMm = null,
    bool ReverseDirection = false,
    double CenterXMm = 0.0,
    double CenterYMm = 0.0,
    double? DiameterMm = null,
    double? WidthMm = null,
    double? DepthMm = null,
    IReadOnlyList<Point2D>? PolygonPointsMm = null,
    IReadOnlyList<LineSegment2D>? RibsMm = null,
    double? RibThicknessMm = null,
    double RibOffsetMm = 0.0,
    double? RibDepthMm = null,
    double RibExtensionMm = 0.0,
    IReadOnlyList<Circle2D>? SparCirclesMm = null,
    IReadOnlyList<LineSegment2D>? SparLinesMm = null,
    double? SparThicknessMm = null,
    double SparOffsetMm = 0.0,
    double? SparDepthMm = null,
    double SparExtensionMm = 0.0,
    bool DraftEnabled = false,
    double DraftAngleDeg = 0.0,
    bool DraftFromOutsideEdges = true,
    bool DraftOutward = false,
    bool RoundEnabled = false,
    double RoundRadiusMm = 0.0);

public sealed record LipRequest(
    IReadOnlyList<int> EdgeIndices,
    int SideFaceIndex,
    int CapFaceIndex,
    double WidthMm,
    double HeightMm,
    LipFeatureType LipType = LipFeatureType.Lip);

public sealed record EmbossRequest(
    string TargetBody,
    IReadOnlyList<string> ToolBodies,
    bool Thicken = true,
    bool FlipSide = false,
    double ClearanceMm = 0.0,
    double ThicknessMm = 2.0,
    bool AddDieRounding = false,
    double DieRadiusMm = 0.0,
    bool AddPunchCornerRounding = false,
    double PunchSideRadiusMm = 0.0);

public sealed record EnclosureRequest(
    EnclosureShapeType ShapeType = EnclosureShapeType.Box,
    PlaneReference OrientationPlane = default,
    double PlaneOffsetMm = 0.0,
    IReadOnlyList<int>? FaceIndices = null,
    string BodyName = "Enclosure");

public sealed record PartingSurfaceRequest(
    IReadOnlyList<int> EdgeIndices,
    PlaneReference ReferencePlane = default,
    double DistanceMm = 10.0,
    bool FlipSide = false);

public sealed record PartingSplitRequest(
    IReadOnlyList<int> FaceIndices,
    PlaneReference PartingPlane = default,
    double PlaneOffsetMm = 0.0);

// === Tier 7 (#28): Top-Down Assembly Layouts & Part/Assembly Sketch Blocks ===

public enum AssemblyLayoutAction
{
    Delete,
    SetVisible,
    Rename
}

public enum ComponentSketchAction
{
    List,
    Add,
    Delete
}

public enum SketchBlockAction
{
    Rename,
    Delete,
    Copy,
    AddView,
    DeleteView
}

public enum SketchBlockOccurrenceAction
{
    List,
    Move,
    Transform,
    SetLabel,
    Unblock,
    Delete
}

public enum BlockLabelOriginLocation
{
    TopLeft = 0,
    TopCenter = 1,
    TopRight = 2,
    MiddleLeft = 3,
    MiddleCenter = 4,
    MiddleRight = 5,
    BottomLeft = 6,
    BottomCenter = 7,
    BottomRight = 8,
    UnderLeft = 9,
    UnderCenter = 10,
    UnderRight = 11
}

public sealed record BlockGeometry2D(
    IReadOnlyList<LineSegment2D>? LinesMm = null,
    IReadOnlyList<Circle2D>? CirclesMm = null,
    IReadOnlyList<IReadOnlyList<Point2D>>? PolygonsMm = null);

public sealed record CreateAssemblyLayoutRequest(
    StandardPlane Plane = StandardPlane.TopXY,
    double PlaneOffsetMm = 0.0,
    bool IsComponentLayout = false,
    bool ReturnExisting = false,
    BlockGeometry2D? Geometry = null,
    string? Name = null);

public sealed record AssemblyLayoutInfo(
    int Index,
    string Name,
    string RefPlaneName,
    int LineCount,
    int CircleCount,
    int ArcCount,
    int BlockOccurrenceCount,
    bool Visible,
    string Status);

public sealed record ManageAssemblyLayoutRequest(
    AssemblyLayoutAction Action,
    string NameOrIndex,
    string? NewName = null,
    bool? Visible = null);

public sealed record ComponentSketchRequest(
    ComponentSketchAction Action = ComponentSketchAction.List,
    PlaneReference? Plane = null,
    double PlaneOffsetMm = 0.0,
    BlockGeometry2D? Geometry = null,
    string? NameOrIndex = null);

public sealed record ComponentSketchInfo(
    int Index,
    string Name,
    int ProfileCount,
    int LineCount,
    int CircleCount,
    int BlockOccurrenceCount);

public sealed record ComponentSketchResult(
    int Count,
    IReadOnlyList<ComponentSketchInfo> Sketches,
    string Message);

public sealed record CreateSketchBlockRequest(
    string? Name = null,
    double OriginXMm = 0.0,
    double OriginYMm = 0.0,
    bool ScaleDimensionsAndAnnotations = true,
    BlockGeometry2D? Geometry = null,
    string? ImportFilePath = null);

public sealed record SketchBlockInfo(
    int Index,
    string Name,
    string DefaultViewName,
    IReadOnlyList<string> ViewNames,
    int OccurrenceCount,
    bool ScaleDimensionsAndAnnotations,
    int DefaultViewGeometryCount,
    int DefaultViewLabelCount);

public sealed record ManageSketchBlockRequest(
    SketchBlockAction Action,
    string BlockNameOrIndex,
    string? NewName = null,
    string? ViewName = null,
    double ViewOriginXMm = 0.0,
    double ViewOriginYMm = 0.0,
    BlockGeometry2D? ViewGeometry = null);

public sealed record AddSketchBlockLabelRequest(
    string BlockNameOrIndex,
    string LabelName,
    string Value,
    string Description = "",
    double OriginXMm = 0.0,
    double OriginYMm = 0.0,
    BlockLabelOriginLocation OriginLocation = BlockLabelOriginLocation.MiddleCenter,
    bool VisibleInOccurrence = true,
    bool Global = false,
    bool Prompt = false,
    bool PositionLocked = false,
    double AngleDeg = 0.0,
    string? ViewName = null);

public sealed record PlaceSketchBlockRequest(
    string BlockName,
    double OriginXMm = 0.0,
    double OriginYMm = 0.0,
    string? ViewName = null,
    double Scale = 1.0,
    double RotationDeg = 0.0,
    string? TargetSketchOrLayoutNameOrIndex = null,
    bool TargetComponentSketch = false,
    PlaneReference? CreateSketchPlane = null,
    double CreateSketchPlaneOffsetMm = 0.0,
    IReadOnlyDictionary<string, string>? LabelOverrides = null);

public sealed record SketchBlockLabelInfo(
    string Name,
    string Value,
    string DisplayedText,
    string Description);

public sealed record SketchBlockOccurrenceInfo(
    int Index,
    string Name,
    string BlockName,
    string ViewName,
    double OriginXMm,
    double OriginYMm,
    double ScaleFactor,
    double RotationDeg,
    IReadOnlyList<SketchBlockLabelInfo> Labels);

public sealed record ManageSketchBlockOccurrenceRequest(
    SketchBlockOccurrenceAction Action = SketchBlockOccurrenceAction.List,
    string? TargetSketchOrLayoutNameOrIndex = null,
    bool TargetComponentSketch = false,
    string? OccurrenceNameOrIndex = null,
    double? OriginXMm = null,
    double? OriginYMm = null,
    double? Scale = null,
    double? RotationDeg = null,
    string? LabelName = null,
    string? LabelValue = null);

public sealed record SketchBlockOccurrenceResult(
    int Count,
    IReadOnlyList<SketchBlockOccurrenceInfo> Occurrences,
    string Message);

// === Tier 8 (#7): Assembly-Level Features & Assembly Bodies ===

public enum AssemblyHoleType
{
    Regular,
    Counterbore,
    Tapped
}

public enum AssemblyProfileShape
{
    Circle,
    Rectangle,
    Polygon
}

public enum AssemblyCutoutExtentType
{
    Finite,
    ThroughAll
}

public enum AssemblyFeaturePatternMode
{
    Rectangular,
    Circular
}

public enum AssemblyFeatureAction
{
    Suppress,
    Unsuppress,
    Delete,
    Recompute
}

public enum AssemblyBodyAction
{
    List,
    SetVisible,
    Mirror
}

public sealed record AssemblyExtrudedCutoutRequest(
    StandardPlane Plane = StandardPlane.TopXY,
    double PlaneOffsetMm = 0.0,
    AssemblyProfileShape Shape = AssemblyProfileShape.Circle,
    double CenterXMm = 0.0,
    double CenterYMm = 0.0,
    double? DiameterMm = null,
    double? WidthMm = null,
    double? HeightMm = null,
    IReadOnlyList<Point2D>? PolygonPointsMm = null,
    AssemblyCutoutExtentType ExtentType = AssemblyCutoutExtentType.Finite,
    double DepthMm = 0.0,
    ExtrudeDirection Direction = ExtrudeDirection.Positive,
    IReadOnlyList<string>? ScopeOccurrences = null);

public sealed record AssemblyHoleRequest(
    double DiameterMm,
    StandardPlane Plane = StandardPlane.TopXY,
    double PlaneOffsetMm = 0.0,
    double CenterXMm = 0.0,
    double CenterYMm = 0.0,
    IReadOnlyList<Point2D>? HoleCentersMm = null,
    AssemblyHoleType HoleType = AssemblyHoleType.Regular,
    double DepthMm = 10.0,
    bool ThroughAll = true,
    ExtrudeDirection Direction = ExtrudeDirection.Positive,
    double? CounterboreDiameterMm = null,
    double? CounterboreDepthMm = null,
    string? ThreadDesignation = null,
    IReadOnlyList<string>? ScopeOccurrences = null);

public sealed record AssemblyRevolvedCutoutRequest(
    IReadOnlyList<Point2D> PolygonPointsMm,
    Point2D AxisStartMm,
    Point2D AxisEndMm,
    StandardPlane Plane = StandardPlane.FrontXZ,
    double PlaneOffsetMm = 0.0,
    double AngleDeg = 360.0,
    ExtrudeDirection Direction = ExtrudeDirection.Positive,
    IReadOnlyList<string>? ScopeOccurrences = null);

public sealed record AssemblyExtrudedProtrusionRequest(
    double DepthMm,
    StandardPlane Plane = StandardPlane.TopXY,
    double PlaneOffsetMm = 0.0,
    AssemblyProfileShape Shape = AssemblyProfileShape.Circle,
    double CenterXMm = 0.0,
    double CenterYMm = 0.0,
    double? DiameterMm = null,
    double? WidthMm = null,
    double? HeightMm = null,
    IReadOnlyList<Point2D>? PolygonPointsMm = null,
    ExtrudeDirection Direction = ExtrudeDirection.Positive);

public sealed record AssemblyRevolvedProtrusionRequest(
    IReadOnlyList<Point2D> PolygonPointsMm,
    Point2D AxisStartMm,
    Point2D AxisEndMm,
    StandardPlane Plane = StandardPlane.FrontXZ,
    double PlaneOffsetMm = 0.0,
    double AngleDeg = 360.0,
    ExtrudeDirection Direction = ExtrudeDirection.Positive);

public sealed record AssemblyFeaturePatternRequest(
    IReadOnlyList<string> FeatureNames,
    AssemblyFeaturePatternMode Mode = AssemblyFeaturePatternMode.Rectangular,
    StandardPlane Plane = StandardPlane.TopXY,
    double PlaneOffsetMm = 0.0,
    int CountX = 2,
    int CountY = 1,
    double SpacingXMm = 20.0,
    double SpacingYMm = 20.0,
    int CircularCount = 4,
    double CenterXMm = 0.0,
    double CenterYMm = 0.0,
    double RadiusMm = 20.0,
    double StartAngleDeg = 0.0,
    double TotalAngleDeg = 360.0);

public sealed record AssemblyFeatureMirrorRequest(
    IReadOnlyList<string> FeatureNames,
    StandardPlane MirrorPlane = StandardPlane.RightYZ,
    double PlaneOffsetMm = 0.0);

public sealed record AssemblyFeatureInfo(
    int Index,
    string Name,
    string Collection,
    string FeatureType,
    string Status,
    bool IsFailed,
    bool Suppressed,
    int? ScopePartCount = null,
    string? AssemblyBodyName = null);

public sealed record ManageAssemblyFeatureRequest(
    AssemblyFeatureAction Action,
    string? FeatureName = null);

public sealed record AssemblyBodyInfo(
    int Index,
    string Name,
    string BodyType,
    bool Visible,
    string Style,
    double VolumeCubicMm,
    int FaceCount,
    int EdgeCount,
    Point3D? MinMm,
    Point3D? MaxMm);

public sealed record ManageAssemblyBodyRequest(
    AssemblyBodyAction Action = AssemblyBodyAction.List,
    string? NameOrIndex = null,
    bool? Visible = null,
    StandardPlane? MirrorPlane = null,
    double MirrorPlaneOffsetMm = 0.0);

public sealed record AssemblyBodyResult(
    int Count,
    IReadOnlyList<AssemblyBodyInfo> Bodies,
    string Message);

// === Tier 8 (#8): Assembly & Part Weldments ===

public enum FilletWeldSetbackType
{
    EqualSetback,
    UnequalSetback,
    Thickness
}

public enum GrooveWeldCapMethod
{
    Project,
    Surface,
    SameAsTop
}

public enum StitchWeldMode
{
    StitchOnly,
    StitchPlusOffsets,
    OffsetsOnly
}

public enum StitchWeldFormat
{
    LengthPitch,
    NxL,
    NxL_E
}

public enum WeldTailType
{
    None,
    Open,
    Closed
}

public enum WeldDashLineType
{
    None,
    Above,
    Below
}

public enum WeldSurfaceTreatment
{
    None,
    Flush,
    Concave,
    Convex,
    SmoothBlend,
    PermanentBacking,
    RemovableBacking
}

public enum WeldKind
{
    Fillet,
    Groove,
    Stitch,
    Label
}

public enum WeldManageAction
{
    Suppress,
    Unsuppress,
    Delete,
    Recompute,
    Show,
    Hide
}

public sealed record WeldFaceTarget(int FaceIndex, string? OccurrenceName = null);

public sealed record WeldEdgeTarget(int EdgeIndex, string? OccurrenceName = null);

public sealed record LabelWeldSpec(
    WeldSymbolType TopType = WeldSymbolType.Fillet,
    WeldSymbolType BottomType = WeldSymbolType.None,
    WeldSurfaceTreatment TopTreatment = WeldSurfaceTreatment.None,
    WeldSurfaceTreatment BottomTreatment = WeldSurfaceTreatment.None,
    WeldTailType Tail = WeldTailType.None,
    WeldDashLineType DashLine = WeldDashLineType.None,
    string? TopNote1 = null,
    string? TopNote2 = null,
    string? TopNote3 = null,
    string? BottomNote1 = null,
    string? BottomNote2 = null,
    string? BottomNote3 = null,
    string? TailNote = null,
    bool WeldInField = false,
    bool WeldAllAround = false,
    bool Symmetrical = false,
    bool ZSymbol = false,
    double? CrossSectionAreaSqMm = null);

public sealed record LabelWeldSummary(
    string TopType,
    string BottomType,
    string TopTreatment,
    string BottomTreatment,
    string Tail,
    string DashLine,
    string? TopNote1,
    string? TopNote2,
    string? TopNote3,
    string? BottomNote1,
    string? BottomNote2,
    string? BottomNote3,
    string? TailNote,
    bool WeldInField,
    bool WeldAllAround,
    bool Symmetrical,
    bool ZSymbol,
    double? CrossSectionAreaSqMm);

public sealed record ConfigureWeldmentRequest(
    bool? Enabled = null,
    string? BeadMaterial = null,
    double? BeadDensityKgPerM3 = null);

public sealed record WeldmentConfigResult(
    bool IsWeldmentAssembly,
    string BeadMaterial,
    double BeadDensityKgPerM3,
    int AssemblyWeldCount,
    int WeldBeadBodyCount);

public sealed record FilletWeldRequest(
    IReadOnlyList<WeldFaceTarget> BaseFaces,
    IReadOnlyList<WeldFaceTarget> TargetFaces,
    double BaseThicknessMm,
    double? TargetThicknessMm = null,
    FilletWeldSetbackType SetbackType = FilletWeldSetbackType.EqualSetback,
    LabelWeldSpec? LabelWeld = null,
    string? BodyNameOrIndex = null);

public sealed record GrooveWeldRequest(
    int BaseFaceIndex,
    int TargetFaceIndex,
    int BaseTopEdgeIndex,
    int BaseBottomEdgeIndex,
    int TargetTopEdgeIndex,
    int TargetBottomEdgeIndex,
    GrooveWeldCapMethod TopCap = GrooveWeldCapMethod.Project,
    GrooveWeldCapMethod BottomCap = GrooveWeldCapMethod.Project,
    GrooveWeldCapMethod StartCap = GrooveWeldCapMethod.Project,
    GrooveWeldCapMethod EndCap = GrooveWeldCapMethod.Project,
    double StartOffsetMm = 0.0,
    double EndOffsetMm = 0.0,
    LabelWeldSpec? LabelWeld = null,
    string? BodyNameOrIndex = null);

public sealed record StitchWeldRequest(
    string BeadBodyNameOrIndex,
    double BeadLengthMm = 0.0,
    double GapLengthMm = 0.0,
    StitchWeldMode Mode = StitchWeldMode.StitchOnly,
    StitchWeldFormat AnnotationFormat = StitchWeldFormat.LengthPitch,
    double StartOffsetMm = 0.0,
    double EndOffsetMm = 0.0,
    IReadOnlyList<int>? EdgeIndices = null,
    bool FlipDirection = false,
    string StyleName = "");

public sealed record LabelWeldRequest(
    IReadOnlyList<WeldEdgeTarget> Edges,
    LabelWeldSpec? LabelWeld = null,
    string? BodyNameOrIndex = null);

public sealed record WeldFeatureInfo(
    int Index,
    string Name,
    WeldKind Kind,
    string DocumentScope,
    int? OwnerModelIndex,
    string? OwnerModelName,
    string Status,
    bool IsFailed,
    bool Suppressed,
    bool? Visible,
    string? BeadBodyName,
    double? BeadVolumeCubicMm,
    LabelWeldSummary? LabelWeld);

public sealed record ManageWeldRequest(
    WeldManageAction Action,
    string? WeldName = null);

// === Tier 8 (#9): Assembly Architecture & Component Management ===

public enum AdjustableOccurrenceAction { Get, MakeAdjustable, SetVariables, Remove }

public sealed record AdjustableOccurrenceMappingEntry(
    string PartVariableName,
    string? AssemblyVariableName = null,
    double? Value = null);

public sealed record AdjustableOccurrenceMappingInfo(
    string PartVariableName,
    string PartDisplayName,
    string? AssemblyVariableName,
    double? Value,
    string Units);

public sealed record ManageAdjustableOccurrenceRequest(
    AdjustableOccurrenceAction Action,
    string OccurrenceName,
    IReadOnlyList<AdjustableOccurrenceMappingEntry>? Mappings = null,
    bool? AdjustToFit = null);

public sealed record AdjustableOccurrenceResult(
    string OccurrenceName,
    bool IsAdjustablePart,
    bool AdjustToFit,
    bool HasBodyOverride,
    double? BodyVolumeCubicMm,
    IReadOnlyList<AdjustableOccurrenceMappingInfo> Mappings,
    string Message);

public enum FastenerSystemAction { List, Show, Hide, Flip, Delete, AddSuppressionVariable, DeleteSuppressionVariable }

public sealed record ManageFastenerSystemsRequest(
    FastenerSystemAction Action,
    string? NameOrIndex = null);

public sealed record FastenerSystemInfo(
    int Index,
    string Name,
    bool Visible,
    bool HasSuppressionVariable,
    int ComponentCount,
    IReadOnlyList<string> ComponentNames);

public sealed record FastenerSystemListResult(
    int Count,
    IReadOnlyList<FastenerSystemInfo> Items,
    string Message);

public enum VirtualComponentAction { List, Add, Position, Show, Hide, SetOrigin, Delete }

public enum VirtualComponentKind { Part, Assembly, SheetMetal }

public sealed record ManageVirtualComponentRequest(
    VirtualComponentAction Action,
    string? Name = null,
    VirtualComponentKind ComponentType = VirtualComponentKind.Part,
    string? LayoutNameOrIndex = null,
    double? XMm = null,
    double? YMm = null,
    double? AngleDeg = null,
    string? PublishPath = null,
    string? TemplateName = null);

public sealed record VirtualComponentInfo(
    int Index,
    string Name,
    string ComponentType,
    bool IsPositioned,
    bool IsPreDefined,
    bool Visible,
    double? OriginXMm,
    double? OriginYMm,
    double AngleDeg,
    string PublishPath,
    string TemplateName);

public sealed record VirtualComponentResult(
    int Count,
    IReadOnlyList<VirtualComponentInfo> Items,
    string Message);

public enum InternalComponentAction { List, Activate, Delete }

public sealed record ManageInternalComponentRequest(
    InternalComponentAction Action,
    string? NameOrIndex = null);

public sealed record InternalComponentInfo(
    int Index,
    string Name,
    string ComponentType,
    bool IsActive,
    int ModelCount,
    string? MaterialName,
    string? GageName);

public sealed record InternalComponentResult(
    int Count,
    IReadOnlyList<InternalComponentInfo> Items,
    string Message);

public enum AssemblyZoneAction { List, Add, Update, Delete, Show, Hide, ShowParts, HideParts, ShowOnlyParts, SelectParts }

public sealed record ManageAssemblyZoneRequest(
    AssemblyZoneAction Action,
    string? Name = null,
    string? NewName = null,
    double? MinXMm = null,
    double? MinYMm = null,
    double? MinZMm = null,
    double? MaxXMm = null,
    double? MaxYMm = null,
    double? MaxZMm = null,
    bool? Overlap = null);

public sealed record AssemblyZoneInfo(
    int Index,
    string Name,
    bool Overlap,
    bool Visible,
    Point3D MinPointMm,
    Point3D MaxPointMm);

public sealed record AssemblyZoneResult(
    int Count,
    int? SelectedOccurrenceCount,
    IReadOnlyList<AssemblyZoneInfo> Zones,
    string Message);

public enum AssemblyGroupAction { List, Add, AddPacked, AddMembers, RemoveMembers, Rename, Show, Hide, UnGroup, Unpack, Delete }

public sealed record ManageAssemblyGroupRequest(
    AssemblyGroupAction Action,
    string? GroupName = null,
    string? NewName = null,
    IReadOnlyList<string>? OccurrenceNames = null);

public sealed record AssemblyGroupInfo(
    int Index,
    string Name,
    int ComponentCount,
    bool Packed,
    IReadOnlyList<string> ComponentNames);

public sealed record AssemblyGroupResult(
    int Count,
    IReadOnlyList<AssemblyGroupInfo> Groups,
    string Message);

public enum SimplifiedAssemblyAction { Status, CreateModeled, Activate, Deactivate, Update, SaveAs, Delete, SetOccurrenceUseSimplified }

public sealed record ManageSimplifiedAssemblyRequest(
    SimplifiedAssemblyAction Action,
    string? FilePath = null,
    string? OccurrenceName = null,
    bool? UseSimplified = null);

public sealed record SimplifiedAssemblyInfo(
    int Index,
    string SimplificationType,
    bool IsActive);

public sealed record SimplifiedAssemblyResult(
    int Count,
    bool IsAssemblySimplified,
    bool IsSimplifyStateActive,
    bool ActivateSimplifiedAssembly,
    IReadOnlyList<SimplifiedAssemblyInfo> Items,
    string? SavedFilePath,
    string Message);

public enum AssemblyQueryAction { List, Create, Run, AddCriteria, ClearCriteria, Rename, Delete }

public enum AssemblyQueryProperty
{
    Name,
    Title,
    Subject,
    Author,
    Manager,
    Company,
    Category,
    Keywords,
    Comments,
    DocumentNumber,
    RevisionNumber,
    Project,
    Material,
    Status,
    Reference,
    Custom,
    CustomOccurrence
}

public enum AssemblyQueryCondition { Contains, Is, IsNot }

public enum AssemblyQueryScope { AllParts, ShownParts, HiddenParts, SelectedParts }

public sealed record AssemblyQueryCriterion(
    AssemblyQueryProperty Property,
    AssemblyQueryCondition Condition,
    string Value,
    string CustomPropertyName = "");

public sealed record ManageAssemblyQueryRequest(
    AssemblyQueryAction Action,
    string? Name = null,
    string? NewName = null,
    AssemblyQueryScope? Scope = null,
    bool? SearchSubassemblies = null,
    bool? LoadSubassemblies = null,
    IReadOnlyList<AssemblyQueryCriterion>? Criteria = null);

public sealed record AssemblyQueryInfo(
    int Index,
    string Name,
    string Scope,
    bool SearchSubassemblies,
    bool LoadSubassemblies,
    int CriteriaCount,
    int MatchesCount);

public sealed record AssemblyQueryResult(
    int Count,
    IReadOnlyList<AssemblyQueryInfo> Queries,
    string Message);

public enum ItemNumberAction { Get, Configure, Regenerate, RemoveUnused, CheckInUse }

public enum ItemNumberMode { None, Toplevel, Atomic, Exploded, LevelBased }

public sealed record ManageItemNumbersRequest(
    ItemNumberAction Action,
    ItemNumberMode? Mode = null,
    bool? ExpandWeldmentSubassemblies = null,
    int? StartNumber = null,
    int? IncrementBy = null,
    int? CheckNumber = null);

public sealed record OccurrenceItemNumberInfo(
    int Index,
    string OccurrenceName,
    int ItemNumber);

public sealed record ItemNumbersResult(
    string Mode,
    bool ExpandWeldmentSubassemblies,
    int StartNumber,
    int IncrementBy,
    int NextAvailableItemNumber,
    bool? CheckedNumberInUse,
    IReadOnlyList<OccurrenceItemNumberInfo> OccurrenceItemNumbers,
    string Message);

public enum AssemblyCopyAction { List, Add, Update, Freeze, Unfreeze }

public enum AssemblyCopyComponentSelection { IncludeAll, ExcludeAll, IncludeSpecified, ExcludeSpecified }

public sealed record ManageAssemblyCopyRequest(
    AssemblyCopyAction Action,
    string? CopyName = null,
    string? SourceAssemblyPath = null,
    AssemblyCopyComponentSelection ComponentSelection = AssemblyCopyComponentSelection.IncludeAll,
    string? MirrorPlane = null,
    bool IncludeAssemblyFeatures = false,
    bool AddNewComponentsOnUpdate = true);

public sealed record AssemblyCopyInfo(
    int Index,
    string Name,
    string SourceFilename,
    string CopyType,
    string Status,
    bool IsFrozen,
    bool IsOutOfDate,
    bool IncludeAssemblyFeatures,
    bool AddNewComponentsOnUpdate,
    int InputOccurrenceCount,
    int OutputOccurrenceCount);

public sealed record AssemblyCopyResult(
    int Count,
    IReadOnlyList<AssemblyCopyInfo> Copies,
    string Message);
