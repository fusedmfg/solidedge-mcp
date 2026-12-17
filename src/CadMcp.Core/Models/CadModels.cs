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

/// <summary>
/// Material extrusion direction relative to the sketch plane.
/// </summary>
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
    int OpenDocumentCount);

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
    StandardPlane Plane,
    double PlaneOffsetMm,
    IReadOnlyList<Point2D> PointsMm,
    bool Closed = true);

public sealed record ExtrudeBoxRequest(
    double WidthMm,
    double DepthMm,
    double HeightMm,
    StandardPlane Plane = StandardPlane.TopXY,
    double CenterXMm = 0,
    double CenterYMm = 0,
    double PlaneOffsetMm = 0,
    ExtrudeDirection Direction = ExtrudeDirection.Positive,
    bool IsCutout = false);

public sealed record ExtrudeCylinderRequest(
    double DiameterMm,
    double HeightMm,
    StandardPlane Plane = StandardPlane.TopXY,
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
    StandardPlane Plane = StandardPlane.TopXY,
    double PlaneOffsetMm = 0,
    ExtrudeDirection Direction = ExtrudeDirection.Positive,
    bool IsCutout = true);

public sealed record ExtrudeSplineRequest(
    IReadOnlyList<Point2D> FitPointsMm,
    double DepthMm,
    int Order = 3,
    StandardPlane Plane = StandardPlane.TopXY,
    double PlaneOffsetMm = 0,
    ExtrudeDirection Direction = ExtrudeDirection.Positive,
    bool IsCutout = false);

public sealed record RevolveProfileRequest(
    IReadOnlyList<Point2D> ProfilePointsMm,
    Point2D AxisStartMm,
    Point2D AxisEndMm,
    double AngleDegrees = 360.0,
    StandardPlane Plane = StandardPlane.FrontXZ,
    bool IsCutout = false);

public sealed record HoleRequest(
    double CenterXMm,
    double CenterYMm,
    double DiameterMm,
    double DepthMm,
    bool ThroughAll = false,
    StandardPlane Plane = StandardPlane.TopXY,
    double PlaneOffsetMm = 0,
    string? ThreadDesignation = null,
    bool PhysicalThread = false,
    double? CounterboreDiameterMm = null,
    double? CounterboreDepthMm = null,
    double? CountersinkDiameterMm = null,
    double? CountersinkAngleDeg = null);

public sealed record CircularPatternRequest(
    IReadOnlyList<string> FeatureNames,
    int Count,
    double TotalAngleDeg = 360.0,
    Point2D? AxisCenterMm = null,
    StandardPlane Plane = StandardPlane.TopXY);

public sealed record LinearPatternRequest(
    IReadOnlyList<string> FeatureNames,
    int CountX,
    double SpacingXMm,
    int CountY = 1,
    double SpacingYMm = 0,
    StandardPlane Plane = StandardPlane.TopXY);

public sealed record MirrorFeaturesRequest(
    IReadOnlyList<string> FeatureNames,
    StandardPlane MirrorPlane,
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
    StandardPlane BasePlane,
    IReadOnlyList<LoftSection> Sections,
    bool IsCutout = false);

public sealed record SweepProfileRequest(
    StandardPlane PathPlane,
    IReadOnlyList<Point2D> PathPointsMm,
    double SectionDiameterMm,
    bool IsCutout = false);

public sealed record RibRequest(
    IReadOnlyList<Point2D> PathPointsMm,
    double ThicknessMm,
    StandardPlane Plane = StandardPlane.FrontXZ,
    double PlaneOffsetMm = 0,
    double? FiniteDepthMm = null);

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
    StandardPlane Plane = StandardPlane.TopXY,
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
