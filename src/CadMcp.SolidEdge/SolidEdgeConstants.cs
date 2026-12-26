namespace CadMcp.SolidEdge;

/// <summary>
/// Verified Solid Edge 2026 COM enum constants (inspected from interop.SolidEdgeConstantLib.dll).
/// Kept as plain integer constants so CadMcp.SolidEdge compiles cleanly cross-platform on net10.0.
/// </summary>
internal static class SeConstants
{
    public const string ProgIdApplication = "SolidEdge.Application";
    public const string ProgIdPartDocument = "SolidEdge.PartDocument";
    public const string ProgIdAssemblyDocument = "SolidEdge.AssemblyDocument";
    public const string ProgIdSheetMetalDocument = "SolidEdge.SheetMetalDocument";
    public const string ProgIdDraftDocument = "SolidEdge.DraftDocument";

    // DocumentTypeConstants (verified from interop.SolidEdgeConstantLib.dll)
    public const int IgPartDocument = 1;
    public const int IgDraftDocument = 2;
    public const int IgAssemblyDocument = 3;
    public const int IgSheetMetalDocument = 4;
    public const int IgWeldmentDocument = 6;
    public const int IgWeldmentAssemblyDocument = 7;
    public const int IgSyncPartDocument = 8;
    public const int IgSyncSheetMetalDocument = 9;
    public const int IgSyncAssemblyDocument = 10;

    // ModelingModeConstants
    public const int SeModelingModeSynchronous = 1;
    public const int SeModelingModeOrdered = 2;

    // SaveBodyConstants (verified from interop.SolidEdgeConstantLib.dll)
    public const int SeSaveBodyAsPartDocument = 0;
    public const int SeSaveBodyAsSheetMetalDocument = 1;
    public const int SeSaveBodyAsParasolidText = 2;
    public const int SeSaveBodyAsParasolidBinary = 3;

    // SheetMetalGlobalConstants
    public const int SeSheetMetalGlobalMaterialThickness = 4;
    public const int SeSheetMetalGlobalBendRadius = 5;
    public const int SeSheetMetalGlobalReliefWidth = 6;
    public const int SeSheetMetalGlobalReliefLength = 7;
    public const int SeSheetMetalGlobalNeutralFactor = 8;

    // BendDirectionConstants
    public const int SeBendDirectionUnknown = 0;
    public const int SeBendDirectionUp = 1;
    public const int SeBendDirectionDown = 2;

    // HemFeatureConstants
    public const int SeHemTypeClosed = 1;
    public const int SeHemTypeOpen = 2;
    public const int SeHemTypeSFlange = 3;
    public const int SeHemTypeCurl = 4;
    public const int SeHemTypeOpenLoop = 5;
    public const int SeHemTypeClosedLoop = 6;
    public const int SeHemTypeCenteredLoop = 7;
    public const int SeHemSideMaterialInside = 8;
    public const int SeHemSideMaterialOutside = 9;

    // JogFeatureConstants
    public const int SeJogMoveLeft = 11;
    public const int SeJogMoveRight = 12;
    public const int SeJogMaterialInside = 13;
    public const int SeJogNormal = 16;
    public const int SeJogReverseNormal = 17;

    // InterferenceStatusConstants
    public const int SeInterferenceStatusNoInterference = 1;
    public const int SeInterferenceStatusConfirmedInterference = 2;
    public const int SeInterferenceStatusProbableInterference = 3;
    public const int SeInterferenceStatusConfirmedAndProbable = 4;
    public const int SeInterferenceStatusIncompleteAnalysis = 5;

    // InterferenceComparisonConstants
    public const int SeInterferenceComparisonSet1VsSet2 = 1;
    public const int SeInterferenceComparisonSet1VsAllOther = 2;
    public const int SeInterferenceComparisonSet1VsVisible = 3;
    public const int SeInterferenceComparisonSet1VsItself = 4;

    // SETargetDesignBodyOption / SETargetConstructionBodyOption
    public const int IgCreateMultipleDesignBodiesOnNonManifold = 0;
    public const int IgCreateMultipleConstructionBodiesOnNonManifold = 0;

    // PatternTypeConstants & PatternOffsetTypeConstants
    public const int SeSmartPattern = 0;
    public const int SeFastPattern = 1;
    public const int SePatternFitOffset = 0;
    public const int SePatternFixedOffset = 2;
    public const int SePatternCurveRightSide = 2;

    // ReferenceElementConstants
    public const int IgReverseNormalSide = 1;
    public const int IgNormalSide = 2;
    public const int IgPivotStart = 3;
    public const int IgCurveStart = 14;
    public const int IgCurveEnd = 15;

    // FeatureStatusConstants (verified from interop.SolidEdgeConstantLib.dll)
    public const int IgFeatureOK = 1216476310;
    public const int IgFeatureFailed = 1216476311;
    public const int IgFeatureWarned = 1216476312;
    public const int IgFeatureSuppressed = 1216476313;
    public const int IgFeatureRolledBack = 1216476314;

    public static string FormatFeatureStatus(int statusCode) => statusCode switch
    {
        IgFeatureOK => "OK",
        IgFeatureFailed => "Failed",
        IgFeatureWarned => "Warned",
        IgFeatureSuppressed => "Suppressed",
        IgFeatureRolledBack => "RolledBack",
        _ => $"Unknown({statusCode})"
    };

    private static readonly Dictionary<int, string> FeatureTypeNames = new()
    {
        [462094706] = "ExtrudedProtrusion",
        [462094714] = "ExtrudedCutout",
        [462094710] = "RevolvedProtrusion",
        [462094718] = "RevolvedCutout",
        [462094722] = "Hole",
        [462094730] = "Rib",
        [462094734] = "Thinwall",
        [462094738] = "Round",
        [462094742] = "Chamfer",
        [462094746] = "Draft",
        [2057842144] = "LoftedProtrusion",
        [2057842149] = "LoftedCutout",
        [-2101194894] = "SweptProtrusion",
        [-398746894] = "SweptCutout",
        [-1204891230] = "HelixProtrusion",
        [1197717883] = "HelixCutout",
        [1336556513] = "Slot",
        [1718424353] = "WebNetwork",
        [-1042199833] = "FeatureGroup",
        [-848873917] = "Boolean",
        [-416228998] = "Pattern",
        [176240055] = "PatternPart",
        [66247736] = "MirrorCopy",
        [1908287958] = "MirrorPart",
        [1180468550] = "FaceOffset",
        [1100034230] = "FaceMove",
        [-1621393684] = "FaceRotate",
        [2113150981] = "DeleteFace",
        [-1385224025] = "SplitFace",
        [990795800] = "Thicken",
        [-109105343] = "BlueSurf",
        [421475437] = "LoftedSurface",
        [421475439] = "SweptSurface",
        [499918320] = "ExtrudedSurface",
        [-1934200528] = "RevolvedSurface",
        [1587872528] = "OffsetSurface",
        [1752082343] = "CopySurface",
        [-396962225] = "StitchSurface",
        [1917772600] = "TrimSurface",
        [-1575914081] = "ExtendSurface",
        [841561903] = "IntersectSurface",
        [-1483539936] = "SurfaceByBoundary",
        [-591258000] = "MidSurface",
        [-1470838992] = "Tab",
        [-1752010637] = "Flange",
        [281089316] = "ContourFlange",
        [438063868] = "LoftedFlange",
        [-292547215] = "NormalCutout",
        [721904086] = "Dimple",
        [316506019] = "Louver",
        [758717329] = "Gusset",
        [138029688] = "CloseCorner",
        [395285420] = "Jog",
        [1786053696] = "Etch",
        [-1906466896] = "Bend",
        [1323346977] = "Unbend",
        [-504033272] = "Rebend",
        [-1489778563] = "Body",
        [-1223346452] = "PartingSplit",
        [-1974090952] = "UnitedBody",
        [952998294] = "MultiEdgeFlange",
        [611936790] = "DrawnCutout",
        [-615522252] = "BreakCorner",
        [-1980935499] = "ChangeBendAngle",
        [-1323014948] = "BendBulgeRelief",
        [-48339624] = "TabAndSlot",
        [1647712262] = "MatchFlangeFace",
        [1073909038] = "DelSMFace",
        [-476638600] = "RipEdge",
        [451898536] = "ConvToSM",
        [1737031522] = "ConvertPartToSM",
        [-2099521208] = "Bead",
        [424701353] = "PartingSurface",
        [630099633] = "ReplaceFace",
        [759182187] = "DeleteBlend",
        [963690016] = "ResizeRound",
        [1106163506] = "ResizeBend",
        [2009702983] = "RedefineFace",
        [2113150980] = "DeleteRegion",
        [-2101998503] = "Emboss",
        [-1887900773] = "ResizeHole",
        [-1431348508] = "LiveSection",
        [-1078402089] = "DeleteHole",
        [-483645223] = "Lip",
        [-85880079] = "Vent",
        [-1746885455] = "AssemblyExtrudedCutout",
        [1541369857] = "AssemblyExtrudedProtrusion",
        [1532784456] = "AssemblyHole",
        [45018492] = "AssemblyMirror",
        [-869608965] = "AssemblyPattern",
        [339062508] = "AssemblyRevolvedCutout",
        [2079590812] = "AssemblyRevolvedProtrusion",
        [144813157] = "AssemblySweptProtrusion",
        [483231468] = "AssemblyThread",
        [731482635] = "AssemblyFilletWeld",
        [1498218798] = "AssemblyGrooveWeld",
        [-489073541] = "AssemblyLabelWeld",
        [-266365000] = "AssemblyStitchWeld",
        [-461605375] = "PartFilletWeld",
        [-1072882524] = "PartLabelWeld"
    };

    public static string FormatFeatureType(int featureTypeCode) =>
        FeatureTypeNames.TryGetValue(featureTypeCode, out string? name)
            ? name
            : featureTypeCode.ToString();

    // Relation3dStatusConstants (Assembly Relations3d)
    public const int IgRelation3dStatusUnsolved = 0;
    public const int IgRelation3dStatusSolved = 1;

    // PhysicalPropertiesStatusConstants
    public const int SePhysicalPropertiesStatusNone = 0;
    public const int SePhysicalPropertiesStatusModel = 1;

    // GNTTypePropertyConstants
    public const int IgPlanarFace = -1909484335;

    // WebNetworkFeatureConstants
    public const int SeWebNormal = 1;
    public const int SeWebExtendToNext = 3;
    public const int SeWebExtendFinite = 4;
    public const int SeWebProfileExtend = 5;

    // Draft ViewOrientationConstants, PartDrawingViewTypeConstants & AssemblyDrawingViewTypeConstants
    public const int IgTopView = 1;
    public const int IgRightView = 2;
    public const int IgFrontView = 4;
    public const int IgTopFrontRightView = 9;
    public const int SePartDesignedView = 0;
    public const int SeAssemblyDesignedView = 0;

    // Profile-based cross-section constant for Loft / Sweep
    public const int IgProfileBasedCrossSection = 48;

    // Geom2dOrientationConstants
    public const int IgGeom2dOrientClockwise = 0;
    public const int IgGeom2dOrientCounterClockwise = 1;

    // Assembly 3D Route Paths & Electrical Wire Harness
    public const int IgSpacePoint = 0;
    public const int SeKeypointEndConditionNatural = 1;

    // FeaturePropertyConstants
    public const int IgLeft = 1;
    public const int IgRight = 2;
    public const int IgSymmetric = 3;
    public const int IgInside = 4;
    public const int IgOutside = 5;
    public const int IgFinite = 13;
    public const int IgThroughAll = 16;
    public const int IgStart = 29;
    public const int IgEnd = 30;
    public const int IgRegularHole = 33;
    public const int IgCounterboreHole = 34;
    public const int IgCountersinkHole = 35;
    public const int IgTappedHole = 37;
    public const int IgNone = 44;
    public const int IgRegularThread = 164;

    // ProfileValidationType
    public const int IgProfileOpen = 0;
    public const int IgProfileClosed = 1;
    public const int IgProfileAllowNested = 8192;

    // KeypointIndexConstants
    public const int IgLineStart = 0;
    public const int IgLineEnd = 1;
    public const int IgArcStart = 1;
    public const int IgArcEnd = 2;

    // FeatureTopologyQueryTypeConstants
    public const int IgQueryAll = 1;

    // UnitTypeConstants
    public const int IgUnitDistance = 1;
    public const int IgUnitAngle = 2;
    public const int IgUnitMass = 3;
    public const int IgUnitArea = 13;
    public const int IgUnitVolume = 56;
    public const int IgUnitScalar = 58;

    // SeImageQualityType
    public const int SeImageQualityHigh = 3;

    // Variable query constants
    public const int SeVariableNameByBoth = 2;
    public const int SeVariableVarTypeBoth = 3;

    // AddBodyTypeConstants
    public const int IgPartType = 1;

    // BooleanFeatureConstants
    public const int SeBooleanIntersect = 1;
    public const int SeBooleanSubtract = 2;
    public const int SeBooleanUnite = 3;

    // MatTablePropIndex
    public const int SeMatPropDensity = 23;
    public const int SeMatPropModulusElasticity = 27;
    public const int SeMatPropYieldStress = 29;

    // Tier 3: Assembly AutoExplode & GroundRelation3d
    public const int SeTopLevelAssembly = 0;
    public const int SeSubassembly = 1;
    public const int SeBySubassemblyLevel = 0;
    public const int SeByIndividualPart = 1;
    public const int IgGroundRelation3d = 1959028688;

    // Tier 3: Sheet Metal NormalCutout, Dimple, Louver
    public const int IgSMMidPlaneCutout = 182;
    public const int SeDimpleDepthLeft = 1;
    public const int SeDimpleDepthRight = 2;
    public const int SeDimpleProfileLeft = 5;
    public const int SeDimpleProfileRight = 6;
    public const int SeLouverDepthDirectionLeft = 1;
    public const int SeLouverDepthDirectionRight = 2;
    public const int SeLouverFormedEnd = 5;
    public const int SeLouverLancedEnd = 6;
    public const int SeLouverHeightNormal = 7;
    public const int SeLouverHeightReverseNormal = 8;
    public const int SeLouverRound = 9;
    public const int SeLouverNoRound = 10;

    // Tier 3: Draft SheetSectionTypeConstants
    public const int IgWorkingSection = 0;

    // Tier 4: TrimSurfaceAreaSideConstants
    public const int IgTSLeft = 1;
    public const int IgTSRight = 2;

    // Tier 4: GussetConstants
    public const int IgGussetNone = 0;
    public const int IgRoundShape = 3;
    public const int IgSquareShape = 4;
    public const int IgIncludeRounding = 5;

    // Tier 4: CloseCornerFeatureConstants
    public const int SeCloseCornerCloseFaces = 1;
    public const int SeCloseCornerOverlapFaces = 2;
    public const int SeCloseCornerTreatmentOff = 3;
    public const int SeCloseCornerTreatmentIntersect = 4;
    public const int SeCloseCornerTreatmentCircularCutout = 5;
    public const int SeCloseCornerTreatmentUCutout = 6;
    public const int SeCloseCornerTreatmentVCutout = 7;
    public const int SeCloseCornerTreatmentSquareCutout = 8;
    public const int SeCloseCornerTreatmentMiter = 9;

    // Tier 5: Surfacing (RuledSurfaces, BlueSurfs)
    public const int IgNatural = 113;
    public const int IgRuledTangentContinuous = 1;
    public const int IgRuledNormalToPlane = 2;
    public const int IgRuledNatural = 3;
    public const int IgRuledTaperedToPlane = 4;
    public const int IgRuledSurfaceLeft = 1;
    public const int IgRuledSurfaceRight = 2;
    public const int IgRuledSurfaceInside = 1;
    public const int IgRuledSurfaceOutside = 2;

    // Tier 5: Draft Surface Finish Symbols (DimSurfTextureSymTypeConstants & DimSurfTextureLaySymTypeConstants)
    public const int IgDimSurfaceFinishBasic = 1;
    public const int IgDimSurfaceFinishMachined = 2;
    public const int IgDimSurfaceFinishNoMaterialRemoval = 3;
    public const int IgDimSurfaceFinishLayNone = 1;
    public const int IgDimSurfaceFinishLayPerpendicular = 2;
    public const int IgDimSurfaceFinishLayHzParallel = 4;
    public const int IgDimSurfaceFinishLayCrossed = 5;
    public const int IgDimSurfaceFinishLayCircular = 6;
    public const int IgDimSurfaceFinishLayRadial = 7;
    public const int IgDimSurfaceFinishLayParticulate = 8;
    public const int IgDimSurfaceFinishLayMulti = 9;

    // Tier 6 (#1): Assembly Relations3d & DragComponent Constants
    public const int IgRelation3dGearTypeRotaryRotary = 0;
    public const int IgRelation3dGearTypeRotaryLinear = 1;
    public const int IgRelation3dGearTypeLinearLinear = 2;
    public const int IgRelation3dGearRatioTypeNumberOfTurns = 0;
    public const int IgRelation3dGearRatioTypeNumberOfTeeth = 1;

    public const int IgRelation3dStartPoint = 4;
    public const int IgRelation3dMidPoint = 5;
    public const int IgRelation3dEndPoint = 6;
    public const int IgRelation3dCenterPoint = 7;

    public const int SeDragNoAnalysis = 0;
    public const int SeDragDetectCollisions = 1;
    public const int SeDragCollisionsSelectedOnly = 0;
    public const int SeDragCollisionsAllParts = 1;

    // ObjectType values for Relations3d
    public const int IgPlanarRelation3d = -2058948880;
    public const int IgAxialRelation3d = 1472929712;
    public const int IgAngularRelation3d = 1290792304;
    public const int IgTangentRelation3d = 918452310;
    public const int IgRigidSetRelation3d = 1917428400;
    public const int IgCamFollowerRelation3d = -1356510324;
    public const int IgPathRelation3d = -1356510323;
    public const int IgCoordinateSystemRelation3d = -1282956375;
    public const int IgGearRelation3d = -1244417873;
    public const int IgCenterPlaneRelation3d = -890093169;
    public const int IgPointRelation3d = -31813184;

    // Tier 6 (#2): Surface Editing & 3D Construction Curves
    public const int IgESNatural = 1;
    public const int IgESLinear = 2;
    public const int IgESLinearTangentContinuous = 3;
    public const int IgESLinearCurvatureContinuous = 4;
    public const int IgESReflective = 5;
    public const int IgESConstantRadiusArc = 6;

    public const int IgDCComposite = 1;
    public const int IgDCCurve = 2;

    public const int IgIsoclineLeft = 1;
    public const int IgIsoclineRight = 2;

    // Tier 6 (#3): Draft Engineering Symbols (DimWeldTypeConstants & DimDatumTargetTypeConstants)
    public const int IgDimWeldTypeNone = 0;
    public const int IgDimWeldTopFillet = 1;
    public const int IgDimWeldTopSpot = 2;
    public const int IgDimWeldTopSeam = 3;
    public const int IgDimWeldTopBevel = 4;
    public const int IgDimWeldTopVGroove = 5;
    public const int IgDimWeldTopSlot = 6;
    public const int IgDimWeldTopSquare = 7;
    public const int IgDimWeldTopUGroove = 8;
    public const int IgDimWeldTopFlangeEdge = 9;
    public const int IgDimWeldTopFlangeCorner = 10;
    public const int IgDimWeldTopBacking = 11;
    public const int IgDimWeldTopJGroove = 12;
    public const int IgDimWeldTopFlareV = 13;
    public const int IgDimWeldTopFlareBevel = 14;

    public const int IgDimWeldBottomFillet = 22;
    public const int IgDimWeldBottomSpot = 23;
    public const int IgDimWeldBottomSeam = 24;
    public const int IgDimWeldBottomBevel = 25;
    public const int IgDimWeldBottomVGroove = 26;
    public const int IgDimWeldBottomSlot = 27;
    public const int IgDimWeldBottomSquare = 28;
    public const int IgDimWeldBottomUGroove = 29;
    public const int IgDimWeldBottomFlangeEdge = 30;
    public const int IgDimWeldBottomFlangeCorner = 31;
    public const int IgDimWeldBottomBacking = 32;
    public const int IgDimWeldBottomJGroove = 33;
    public const int IgDimWeldBottomFlareV = 34;
    public const int IgDimWeldBottomFlareBevel = 35;

    public const int IgDimDatumTargetRegular = 1;
    public const int IgDimDatumTargetMovable = 2;
    public const int IgDimDatumTargetAlignedMovable = 3;

    // Tier 6 (#1/#27): Assembly Command & 3D PMI Dimension Constants
    public const int SeAssemblyToolsSelect = 45000;
    public const int IgDimTypeLinear = 1;
    public const int IgDimAxisModeDefault = 1;

    // Advanced Tutorials (#33) / Tier 7 (#6): Synchronous Direct Editing Constants
    public const int SeMoveConnectedFaceTypeExtendTrim = 0;
    public const int SeMoveConnectedFaceTypeTip = 1;
    public const int SeMoveConnectedFaceTypeLift = 2;
    public const int IgSelectSetMovePrecedence = 1;
    public const int IgModelMovePrecedence = 2;

    // GNTTypePropertyConstants (verified via Solid Edge 2026 live topology)
    public const int GntPlane = -1909484335;
    public const int GntCylinder = -114972029;
    public const int GntCone = -114972031;

    // Issues #50-#57: Continuity, FaceOffset, ProjectCurve, Mesh FillHole constants (verified via Solid Edge 2026 interop)
    public const int IgNormal = 20;
    public const int IgTangent = 50;
    public const int IgCurvatureContinuous = 171;
    public const int IgReverseNormal = 192;
    public const int IgRecreateBlends = 193;
    public const int IgIgnoreBlends = 194;
    public const int IgProjectOptionProject = 82;
    public const int IgProjectOptionWrap = 83;
    public const int SeFillHoleTypeLinear = 0;
    public const int SeFillHoleTypeRefined = 1;
    public const int SeFillHoleTypeTangent = 2;
    public const int SeFillHoleTypeCurvature = 3;

    // Tier 7 (#4): Family of Parts, Part Configurations, Adjustable Parts & Divided Parts
    public const int SeFamilyStatusUnknown = 0;
    public const int SeFamilyStatusNotCreated = 1;
    public const int SeFamilyStatusUpToDate = 2;
    public const int SeFamilyStatusOutOfDate = 3;
    public const int SeFamilyStatusLinkBroken = 4;
    public const int SeFamilyStatusFileReleased = 7;

    public const int SeFamilyOptionFlatPattern = 1;
    public const int SeFamilyOptionSimplify = 2;
    public const int SeFamilyOptionCoordinateSystems = 4;
    public const int SeFamilyOptionReferencePlanes = 8;
    public const int SeFamilyOptionSketches = 16;
    public const int SeFamilyOptionCopyFaceStyleOverride = 32;
    public const int SeFamilyOptionSameMaterialToAllMembers = 64;

    public const int SeDividedPartCutNormal = 0;
    public const int SeDividedPartCutReverseNormal = 1;

    public const int SeDividedPartStatusNotCreated = 0;
    public const int SeDividedStatusUpToDate = 1;
    public const int SeDividedStatusOutOfDate = 2;
    public const int SeDividedStatusLinkBroken = 3;

    // Tier 7 (#5): Advanced Sheet Metal Completeness (verified from Solid Edge 2026 interop & live spikes)
    public const int IgNFType = 57;
    public const int IgRectangularBendRelief = 51;
    public const int IgFilletBendRelief = 52;
    public const int IgRipBendRelief = 53;
    public const int IgBendOnlyCornerRelief = 54;

    public const int IgConstRadiusRound = 39;
    public const int IgChamfer45degSetback = 41;

    public const int IgFlangeFullEdge = 134;
    public const int IgFlangeCenterOfEdge = 135;
    public const int IgFlangeStartOnEndEdge = 136;
    public const int IgFlangeEndOnEndEdge = 137;
    public const int IgFlangeFromBothEndsOfEdge = 140;

    public const int SeFlangeBendReliefSquare = 7;
    public const int SeFlangeBendReliefRound = 8;
    public const int SeFlangeBendReliefNone = 9;

    public const int SeDrawnCutoutDepthLeft = 1;
    public const int SeDrawnCutoutDepthRight = 2;
    public const int SeDrawnCutoutMaterialInside = 3;
    public const int SeDrawnCutoutMaterialOutside = 4;
    public const int SeDrawnCutoutProfileLeft = 5;
    public const int SeDrawnCutoutProfileRight = 6;
    public const int SeDrawnCutoutRoundEdges = 7;
    public const int SeDrawnCutoutNoRoundEdges = 8;
    public const int SeDrawnCutoutRoundCorners = 9;
    public const int SeDrawnCutoutNoRoundCorners = 10;

    public const int SeBendMoveRight = 5;
    public const int SeBendMoveLeft = 6;
    public const int SeBendNormal = 7;
    public const int SeBendReverseNormal = 8;
    public const int SeBendPZLInside = 11;
    public const int SeBendPZLOutside = 12;
    public const int SeBendPZLLeft = 13;
    public const int SeBendPZLRight = 14;
    public const int SeBendPZLSymmetric = 15;

    public const int IgCircular = 120;
    public const int IgUShaped = 121;
    public const int IgVShaped = 122;

    public const int TabAndSlotPatternFit = 0;
    public const int TabAndSlotPatternFill = 1;
    public const int SlotGapTypeSingle = 0;
    public const int SlotGapTypeMultiple = 1;
    public const int TabAndSlotExtentFinite = 13;
    public const int TabAndSlotTreatmentNone = 0;
    public const int TabAndSlotTreatmentRound = 1;
    public const int TabAndSlotTreatmentChamfer = 2;
    public const int SeOffsetNone = 44;
    public const int IgTangentNormal = 1;

    public const int IgDelZeroBendRadius = 189;
    public const int IgDelSystemRelief = 190;
    public const int IgDelSMFaceBoth = 191;

    public const int IgFlattenPatternModelTypeDevelopable = 0;
    public const int IgFlattenPatternModelTypeNonDevelopable = 1;
    public const int IgFlattenPatternModelTypeFlattenAnything = 2;

    // Tier 7 (#6): Direct Editing & Plastic/Mold Features (verified from Solid Edge 2026 interop & live spikes)
    public const int IgRedefineFaceNormalToPlane = 20;
    public const int IgRedefineFaceTangentContinuous = 50;
    public const int IgRedefineFaceNatural = 113;
    public const int IgRedefineFaceCurvatureContinuous = 171;

    public const int IgSurfaceByBoundaryMinimal = 1;
    public const int IgSurfaceByBoundarySingle = 2;
    public const int IgSurfaceByBoundaryMultiple = 3;

    public const int SeHoleTypeToDeleteFeaturesOnly = 0;
    public const int SeHoleTypeToDeleteCylindersAndConesOnly = 1;
    public const int SeHoleTypeToDeleteAll = 2;

    public const int SeVentReverseSketchPlaneNormalSide = 1;
    public const int SeVentSketchPlaneNormalSide = 2;
    public const int SeVentDraftSideInward = 4;
    public const int SeVentDraftSideOutward = 5;

    // LipFeatureConstants (Lips.Add VT_VARIANT Type arg; distinct from FeaturePropertyConstants igLip=84 / igGroove=85)
    public const int SeLipTypeLip = 1;
    public const int SeLipTypeGroove = 2;

    public const int IgAddRound = 101;
    public const int IgNoRound = 102;
    public const int IgCornerRound = 111;
    public const int IgNoCornerRound = 112;

    public const int IgEnclosureTypeBox = 0;
    public const int IgEnclosureTypeInsideCylinder = 1;
    public const int IgEnclosureTypeOutsideCylinder = 2;

    // Tier 7 (#28): Assembly Layouts & Sketch Blocks (verified from Solid Edge 2026 interop & live spikes)
    public const int SeLayoutAddedNewLayout = 0;
    public const int SeLayoutReturnedExistingLayout = 1;
    public const int SeLayoutFailedBecauseOfExisting = 2;

    public const int IgBlockLabelTopLeft = 0;
    public const int IgBlockLabelTopCenter = 1;
    public const int IgBlockLabelTopRight = 2;
    public const int IgBlockLabelMiddleLeft = 3;
    public const int IgBlockLabelMiddleCenter = 4;
    public const int IgBlockLabelMiddleRight = 5;
    public const int IgBlockLabelBottomLeft = 6;
    public const int IgBlockLabelBottomCenter = 7;
    public const int IgBlockLabelBottomRight = 8;
    public const int IgBlockLabelUnderLeft = 9;
    public const int IgBlockLabelUnderCenter = 10;
    public const int IgBlockLabelUnderRight = 11;

    // Tier 8 (#7): Assembly Features & Assembly Bodies (verified from Solid Edge 2026 interop & live spikes)
    public const int SeAssemblyBodyTypeWeldBead = 1;
    public const int SeAssemblyBodyTypeHarness = 2;
    public const int SeAssemblyBodyTypeGeneric = 3;
    public const int MirrorOptionNormal = 1;

    // Tier 8 (#8): Assembly & Part Weldments (verified from Solid Edge 2026 interop & live spikes)
    // FilletWeldSetbackConstants
    public const int SeFilletWeldEqualSetback = 0;
    public const int SeFilletWeldUnequalSetback = 1;
    public const int SeFilletWeldThickness = 2;

    // StitchWeldType
    public const int SeStitchOnly = 1;
    public const int SeStitchPlusOffsets = 2;
    public const int SeOffsetsOnly = 3;

    // StitchWeldAnnotationFormat
    public const int SeStitchLengthPitch = 1;
    public const int SeStitchNxL = 2;
    public const int SeStitchNxL_E = 3;

    // FeaturePropertyConstants (Groove Weld Caps)
    public const int IgWeldGrooveCapProject = 202;
    public const int IgWeldGrooveCapSurface = 203;
    public const int IgWeldGrooveCapSameAsTop = 204;

    // DimWeldTailTypeConstants
    public const int IgDimWeldTailNone = 0;
    public const int IgDimWeldTailOpen = 1;
    public const int IgDimWeldTailClosed = 2;

    // DimWeldDashLineTypeConstants
    public const int IgDimWeldDashLineNone = 0;
    public const int IgDimWeldDashLineAbove = 1;
    public const int IgDimWeldDashLineBelow = 2;

    // DimWeldTreatmentTypeConstants
    public const int IgDimWeldTreatmentNone = 0;
    public const int IgDimWeldTreatmentFlush = 1;
    public const int IgDimWeldTreatmentConcave = 2;
    public const int IgDimWeldTreatmentConvex = 3;
    public const int IgDimWeldTreatmentSmoothBlend = 4;
    public const int IgDimWeldTreatmentPermBacking = 5;
    public const int IgDimWeldTreatmentRemBacking = 6;

    // Tier 8 (#9): Assembly Architecture & Component Management (verified from Solid Edge 2026 interop & live spikes)
    // VirtualComponentTypeConstants
    public const int SeVirtualComponentTypeUnknown = 1;
    public const int SeVirtualComponentTypeAssembly = 2;
    public const int SeVirtualComponentTypePart = 3;
    public const int SeVirtualComponentTypeSheetMetal = 4;

    // VirtualComponentStatusConstants
    public const int SeVcStatusSuccess = 1;
    public const int SeVcStatusFail = 2;
    public const int SeVcStatusAddUnManagedToManaged = 3;
    public const int SeVcStatusAddManagedToUnManaged = 4;
    public const int SeVcStatusReplaceConflictWithVirtualComponent = 5;
    public const int SeVcStatusSourceFileNotFound = 6;
    public const int SeVcStatusNameConflictWithVirtualComponent = 7;
    public const int SeVcStatusNameConflictWithPreDefinedComponent = 8;
    public const int SeVcStatusDuplicateNameConflictWithVirtualComponent = 9;
    public const int SeVcStatusCannotAddToComponent = 10;
    public const int SeVcStatusComponentSketchMissing = 11;

    // InternalComponentTypeConstant
    public const int InternalComponentTypeUnknown = 0;
    public const int InternalComponentTypePart = 1;
    public const int InternalComponentTypeAssembly = 2;
    public const int InternalComponentTypeSheetMetal = 3;

    // SimplifiedAssemblyMode
    public const int SeSimplifiedAssemblyModeUnknown = 0;
    public const int SeSimplifiedAssemblyModeModeled = 1;
    public const int SeSimplifiedAssemblyModeVisibleFaces = 2;

    // QueryPropertyConstants
    public const int SeQueryPropertyName = 0;
    public const int SeQueryPropertyTitle = 1;
    public const int SeQueryPropertySubject = 2;
    public const int SeQueryPropertyAuthor = 3;
    public const int SeQueryPropertyManager = 4;
    public const int SeQueryPropertyCompany = 5;
    public const int SeQueryPropertyCategory = 6;
    public const int SeQueryPropertyKeywords = 7;
    public const int SeQueryPropertyComments = 8;
    public const int SeQueryPropertyDocumentNumber = 9;
    public const int SeQueryPropertyRevisionNumber = 10;
    public const int SeQueryPropertyProject = 11;
    public const int SeQueryPropertyMaterial = 12;
    public const int SeQueryPropertyStatus = 13;
    public const int SeQueryPropertyReference = 14;
    public const int SeQueryPropertyCustom = 15;
    public const int SeQueryPropertyCustomOccurrence = 16;

    // QueryConditionConstants
    public const int SeQueryConditionContains = 0;
    public const int SeQueryConditionIs = 1;
    public const int SeQueryConditionIsNot = 2;

    // QueryScopeConstants
    public const int SeQueryScopeAllParts = 0;
    public const int SeQueryScopeShownParts = 1;
    public const int SeQueryScopeHiddenParts = 2;
    public const int SeQueryScopeSelectedParts = 3;

    // ItemNumberModeConstants
    public const int SeItemNumberNone = 0;
    public const int SeItemNumberToplevel = 1;
    public const int SeItemNumberAtomic = 2;
    public const int SeItemNumberExploded = 3;
    public const int SeItemNumberLevelBased = 4;

    // AssemblyCopyComponentConstants
    public const int SeAssemblyCopyComponentsIncludeAll = 0;
    public const int SeAssemblyCopyComponentsExcludeAll = 1;
    public const int SeAssemblyCopyComponentsIncludeSpecified = 2;
    public const int SeAssemblyCopyComponentsExcludeSpecified = 3;

    // AssemblyCopyTypeConstants
    public const int SeAssemblyCopyTypeDefault = 0;
    public const int SeAssemblyCopyTypeMirror = 1;
    public const int SeAssemblyCopyTypeMultiBodyPart = 2;

    // AssemblyCopyStatusConstants
    public const int SeAssemblyCopyStatusOk = 0;
    public const int SeAssemblyCopyStatusOutOfDate = 1;
    public const int SeAssemblyCopyStatusFrozen = 2;
    public const int SeAssemblyCopyStatusPending = 3;
    public const int SeAssemblyCopyStatusMirrorPlaneMissing = 4;
    public const int SeAssemblyCopyStatusCoordinateSystemMissing = 5;
    public const int SeAssemblyCopyStatusFailed = 6;

    // Unit conversions (Solid Edge internal API uses meters and radians)
    public static double MmToM(double mm) => mm / 1000.0;
    public static double MToMm(double m) => m * 1000.0;
    public static double DegToRad(double deg) => deg * Math.PI / 180.0;
    public static double RadToDeg(double rad) => rad * 180.0 / Math.PI;
}
