# Solid Edge 2026 SDK 100% Coverage Roadmap

This roadmap maps every canonical **Siemens Solid Edge 2026** COM interop module (`interop.SolidEdge*Lib.dll`) to implemented MCP tools (**Tiers 1–6 + All 13 Authentic Siemens Tutorials + Multi-Session Isolation + Surfacing/RE/Sketch/PathFinder Enhancements (#46–#63) + Tier 7 #4–#6: 246 tools, 480/480 unit tests passing**) and planned GitHub Milestones & Issues (**Tiers 7–12**).

Track live progress on GitHub:
- **Project Board:** https://github.com/users/fusedmfg/projects/3
- **Milestones:** https://github.com/fusedmfg/solidedge-mcp/milestones
- **Roadmap Issues:** https://github.com/fusedmfg/solidedge-mcp/issues?q=label%3Aroadmap

---

## Completed Foundation — Tiers 1–6 (169 MCP Tools)

| Tier | Issue | Primary COM Modules | Delivered Capabilities |
| :--- | :--- | :--- | :--- |
| **Tier 1** | [#19](https://github.com/fusedmfg/solidedge-mcp/issues/19) | `PartLib`, `FrameworkLib`, `FrameworkSupportLib`, `GeometryLib` | Session/docs, 3D parametric modeling (extrude/revolve/loft/sweep/hole/thread/gear/fillet/chamfer/shell/draft/rib/patterns/mirror/datum planes), feature lifecycle, multi-body & Booleans, body check/heal, materials, properties, CSYS, 3D sketches, PMI, variables, mass/bbox, viewport PNG, Parasolid/STEP/3MF/STL/IGES/OBJ interchange (**80 tools**) |
| **Tier 2** | [#20](https://github.com/fusedmfg/solidedge-mcp/issues/20) | `AssemblyLib`, `DraftLib`, `PartLib` | Assembly interference (`CheckInterference2`), transforms, BOM; Draft views, dimensions, callouts, parts lists; Sheet Metal bend table, globals, hems, jogs, contour flanges; body scale/split; extruded/offset surfaces & thicken (**100 tools**) |
| **Tier 3** | [#21](https://github.com/fusedmfg/solidedge-mcp/issues/21) | `AssemblyLib`, `PartLib`, `DraftLib` | Axial mates, linear/circular occurrence patterns, `AutoExplode`, assembly configs, grounding; Sheet Metal normal cutout, dimple, louver, unbend/rebend; revolved/copy surfaces, surface listing, delete faces; multi-sheet draft, detail & section views (**118 tools**) |
| **Tier 4** | [#22](https://github.com/fusedmfg/solidedge-mcp/issues/22) | `PartLib`, `DraftLib` | Lofted, swept, stitched, and trimmed construction surfaces; Sheet Metal gussets, closed 2-bend corners, etches; Draft auxiliary views, center marks, center lines, general tables (**129 tools**) |
| **Tier 5** | [#23](https://github.com/fusedmfg/solidedge-mcp/issues/23) | `PartLib`, `DraftLib`, `FrameworkSupportLib`, `AssemblyLib` | Ruled surfaces, bounded surfaces, BlueSurfs, Sheet Metal mid-surfaces; Draft broken-out sections, GD&T feature control frames, datum frames, surface finish symbols; adjustable subassemblies, Family of Assemblies, Alternate Position Assemblies (**140 tools**) |
| **Tier 6** | [#1](https://github.com/fusedmfg/solidedge-mcp/issues/1), [#2](https://github.com/fusedmfg/solidedge-mcp/issues/2), [#3](https://github.com/fusedmfg/solidedge-mcp/issues/3), [#27](https://github.com/fusedmfg/solidedge-mcp/issues/27) | `AssemblyLib`, `PartLib`, `DraftLib`, `FrameworkSupportLib` | Complete 3D assembly mates (`AddGear`, `AddAngular`, `AddTangent`, `AddPoint`, `AddCenterPlane`, `AddCoordinateSystem`, `AddRigidSet`, `AddAxialWithParallelOffset`), `DragComponentRotation`/`Translation` & stepped kinematic sweep; surface extend/intersect & 3D curves (`Intersection`, `Derived`, `Split`, `Cross`, `Isocline`); Draft weld/datum-target/edge-condition symbols & bend tables; 3D PMI/MBD authoring (**169 tools**) |

---

## Solid Edge Tutorial Validation & Gap-Closure Track (Beginner → Advanced)

Public step-by-step tutorial exercises from [solidedge.siemens.com/en/tutorials/](https://solidedge.siemens.com/en/tutorials/) are executed end-to-end as MCP build scripts in skill-level order (**Beginner → Intermediate → Advanced**). Every step that cannot be performed cleanly by an existing MCP tool becomes a generalized capability gap implemented, live-verified, and reflected in `README.md`:

* **[#31](https://github.com/fusedmfg/solidedge-mcp/issues/31) — Beginner Tutorials (Completed — 173 MCP Tools):** *Design a Name Tag*, *Create a Fidget Spinner*, *Design a Garden Bird House* → Closed generalized MCP gaps **G1–G5** (`cad_extrude_text`, `cad_set_face_style`/`cad_list_face_styles`, `cad_extrude_sketch` with lines+arcs+symmetric, base/symmetric `cad_add_contour_flange`, `cad_add_drawing_views` configuration/orientation/shaded display); all 3 tutorials live-verified and rendered in `README.md`
* **[#32](https://github.com/fusedmfg/solidedge-mcp/issues/32) — Intermediate Tutorials (Completed — 175 MCP Tools):** *Building Block*, *Row Boat*, *Front Loader*, *Rocket (Sheet Metal + BOM + Draft)*, *F1 Racecar*, *AndyMark Robot Kit Chassis*, *FIRST Robot Wiring* → Closed generalized MCP gaps **G6–G8** (`LoftSection` `"Ellipse"` & `"Spline"` across Solid Loft / Lofted Surface / BlueSurf, `cad_add_wire_harness_conductor` + `cad_list_wire_harness`, `cad_create_gear` `rotationOffsetDeg` phase clocking, and 1D `LinearPattern` zero-spacing fix); all 7 tutorials live-verified and rendered in `README.md`
* **[#33](https://github.com/fusedmfg/solidedge-mcp/issues/33) — Advanced Tutorials (Completed — 180 MCP Tools):** *Robot Claw (phase-clocked meshing gears + range limits)*, *Building a Wind Turbine (twisted NACA airfoil spline loft + 3D-print STL)*, *Edit the Wind Turbine (GeoCAM synchronous edits + BlueSurf fairing)* → Closed generalized MCP gaps **G9–G10** (`cad_set_assembly_relation_range` + ranged `cad_add_angular_mate`, `cad_move_to_synchronous`, `cad_sync_move_faces`, `cad_sync_rotate_faces`, `cad_sync_radiate_faces`); all 3 tutorials live-verified and rendered in `README.md`
* **[#46](https://github.com/fusedmfg/solidedge-mcp/issues/46)–[#63](https://github.com/fusedmfg/solidedge-mcp/issues/63) — Aerodynamic Surfacing, Convergent Mesh/RE, Standalone Sketches & PathFinder Productivity (Completed — 206 MCP Tools):**
  * **Surfacing & Conformal Editing (#46, #50–#52, #57, #61):** `cad_mirror_body`, non-planar 3D multi-rail `BlueSurf`/Loft with G1/G2 continuity & smooth spline vertex alignment, `cad_bluesurf_from_sketches`, `cad_project_curve_to_face`, `cad_split_face`, `cad_offset_face`, `cad_variable_fillet_edges`, `cad_face_blend`, directional `cad_shell_body` selector & ThinWall diagnostics
  * **Convergent Mesh & Reverse Engineering (#56, #60, #62):** `cad_import_mesh` (`.stl` mm unit default + multi-shell scaling, native `.3mf` including Production Extension `p:path` multi-model archives, `.obj`), `cad_repair_mesh`, `cad_extract_mesh_sections` (with 2D polyline sampling & direct standalone `doc.Sketches` materialization)
  * **Standalone Reusable Sketches & High-Throughput Slicing (#54, #55, #58, #61):** multi-loop/hole-loop & analytic Circle/Ellipse/Rectangle sketches, `cad_batch_extrude_polygons`, `cad_create_sketch`, `cad_batch_create_sketches`, `cad_list_sketches`, `cad_set_sketch_visible`, `cad_rename_sketch`, `cad_delete_sketch`, `cad_extrude_from_sketch`, `cad_loft_from_sketches`
  * **PathFinder Organization & Health (#59, #63):** `cad_group_features`, `cad_list_feature_groups`, `cad_ungroup_features` (`Model.FeatureGroups`), feature health `Status`/`IsFailed`/human-readable `FeatureType` in multi-body `cad_list_features`, `cad_cleanup_failed_features` & `deleteFailedFeatures` on batch extrude

---

## Planned Sprints to 100% SDK Coverage — Tiers 7–12

Each tier builds directly on the prerequisites established in prior tiers.

### Tier 7 — Family of Parts, Top-Down Layouts, Sheet Metal Completeness & Synchronous Direct Editing
* [x] [#4](https://github.com/fusedmfg/solidedge-mcp/issues/4) **`module:part`** — **Completed (216 MCP Tools):** Family of Parts (`cad_manage_part_family`), Part Configurations (`cad_manage_part_configuration`), `AdjustableDefinition` (`cad_get_adjustable_part`, `cad_set_adjustable_part` — prerequisite for Tier 8 Adjustable Parts), Divided Parts (`cad_manage_divided_part`), Linked/Unlinked Mirror Parts (`cad_save_mirror_part`), Copied/Derived Parts (`cad_insert_copied_part`, `cad_list_copied_parts`, `cad_manage_copied_part`), and Whole-Body Pattern Parts (`cad_pattern_part`)
* [#28](https://github.com/fusedmfg/solidedge-mcp/issues/28) **`module:part` `module:assembly`** — Top-Down Assembly Layouts & Part Sketch Blocks (`Layouts`, `ComponentLayouts`, `SketchBlocks`, `SketchBlockOccurrences`, `SketchBlockViews`, `ComponentSketches`)
* [x] [#5](https://github.com/fusedmfg/solidedge-mcp/issues/5) **`module:sheet-metal`** — **Completed (229 MCP Tools):** `LoftedFlanges` (`cad_add_lofted_flange`), `MultiEdgeFlanges` (`cad_add_multi_edge_flange`), `DrawnCutouts` (`cad_add_sheet_metal_drawn_cutout`), `BreakCorners` (`cad_add_break_corner`), `Bends` (`cad_add_sheet_metal_bend`), `ChangeBendAngles` (`cad_change_bend_angle`), `BendBulgeReliefFeatures` (`cad_add_bend_bulge_relief`), `TabAndSlotFeatures` (`cad_add_tab_and_slot`), `MatchFlangeFaces` (`cad_match_flange_face`), `DelSMFaces` (`cad_delete_sheet_metal_faces`), `RipEdges` (`cad_add_rip_edges`), `ConvToSMs` (`cad_convert_to_sheet_metal`), and `FlatPatternModels` (`cad_manage_flat_pattern`). *(Solid Edge 2026 COM limitations verified and documented: `Beads.Add` returns `E_FAIL`, `CrossBrakes.AddCrossBrake` returns `E_NOINTERFACE`/`E_FAIL`, and `ConvertPartToSMCollection.Add` is unstable/crashes in Sync mode — replaced by deterministic `RipEdges` + `ConvToSMs`.)*
* [x] [#6](https://github.com/fusedmfg/solidedge-mcp/issues/6) **`module:part`** — **Completed (246 MCP Tools):** Direct Editing (`cad_replace_face`, `cad_redefine_face`, `cad_resize_holes`, `cad_resize_rounds`, `cad_resize_bends`, `cad_delete_holes`, `cad_delete_blends`, `cad_delete_region`, `cad_offset_edge`, `cad_manage_live_section`, plus core `cad_sync_move_faces`/`rotate`/`radiate`/`offset_face`/`split_face`) & Plastic/Mold Features (`cad_add_mounting_boss`, `cad_add_vent`, `cad_add_lip`, `cad_add_emboss`, `cad_add_enclosure`, `cad_add_parting_surface`, `cad_add_parting_split`)

### Tier 8 — Assembly Features, Weldments (.asm/.par/.pwd), Fastener Systems & Virtual Components
* [#7](https://github.com/fusedmfg/solidedge-mcp/issues/7) **`module:assembly`** — `AssemblyFeatures` (Extruded/Revolved Cutouts, Holes, Protrusions, Patterns, Mirrors, Threads) & `AssemblyBodies`
* [#8](https://github.com/fusedmfg/solidedge-mcp/issues/8) **`module:assembly` `module:part`** — Assembly & Part Weldments (`FilletWelds`, `GrooveWelds`, `StitchWelds`, `LabelWelds`)
* [#29](https://github.com/fusedmfg/solidedge-mcp/issues/29) **`module:part` `module:assembly`** — Dedicated Weldment Documents (`.pwd`: `WeldmentDocument`, `WeldmentModels`, `WeldBeadModels`, `WeldPartModels`, `WeldBeadByExtruded/Revolved/SweptProtrusions`, post-weld `WeldHoles`/`Cutouts`/`Chamfers`/`Rounds`/`Patterns`/`Mirrors`)
* [#9](https://github.com/fusedmfg/solidedge-mcp/issues/9) **`module:assembly`** — Adjustable Parts (`MakeAdjustablePart`), `FastenerSystems`, `VirtualComponentOccurrences`, `InternalComponents`, `Zones`, `SimplifiedAssemblies`, `AssemblyGroups`

### Tier 9 — Structural Frames, XpresRoute Piping/Tubing & Electrical Wire Harness
* [#10](https://github.com/fusedmfg/solidedge-mcp/issues/10) **`module:assembly`** — Structural Frame Design (`StructuralFrames`, `EndCaps`, `GussetPlates`, `TrimExtendCollection`)
* [#11](https://github.com/fusedmfg/solidedge-mcp/issues/11) **`module:assembly`** — XpresRoute Tubing, Piping & 3D Route Paths (`Paths`, `Pipes`, `Segments`, `SegmentRelations3d`, `TubeFeatures`, `AssemblyTrimTubes`)
* [#12](https://github.com/fusedmfg/solidedge-mcp/issues/12) **`module:assembly` `module:draft`** — Electrical Wire Harness (`Harnesses`, `Wires`, `Cables`, `Bundles`, `WirePaths`, `WireRuns`, `Terminals`, `ConductorTables`, `ConnectorTables`)

### Tier 10 — Draft 2D/Blocks, Subdivision/Mesh/PointClouds & Model Productivity Tools
* [#13](https://github.com/fusedmfg/solidedge-mcp/issues/13) **`module:draft`** — 2D Blocks, Title Block / Background Sheet Editing, Layers, View Cropping, Break Lines, `SmartFrames2d` & `Symbols`/`Symbol2d` (`Blocks`, `BlockOccurrences`, `BlockTables`, `Sheet.Background`, `SheetSetup`, `BreakLinePairs`, `CroppingBoundaryProfile`)
* [#14](https://github.com/fusedmfg/solidedge-mcp/issues/14) **`module:surfacing`** — Subdivision Modeling, BSpline Surfaces, Mesh/Facet Conversion, 3D Point Clouds & Geometry Patterns (`SubdivisionFeatures`, `BSplineSurfaces`, `ConvertToMeshes`, `RecoveredBodies`, `ReferencePointClouds`, `MirrorCopyGeometries`, `PatternCopyGeometries`)
* [#15](https://github.com/fusedmfg/solidedge-mcp/issues/15) **`module:part`** — Sensors, 3D Section Views, Decals, Named Views, Layers, Simplified Models, Solid Sweeps & User-Defined Patterns

### Tier 11 — Headless PDM, Thumbnails, Managed Data & Framework/Geometry Completeness
* [#16](https://github.com/fusedmfg/solidedge-mcp/issues/16) **`module:headless-pdm`** — Revision Manager / Design Manager (`interop.SolidEdgeRevisionManagerLib.dll`: Where-Used, Copy, Rename, Replace Links)
* [#17](https://github.com/fusedmfg/solidedge-mcp/issues/17) **`module:headless-pdm`** — Structure Editor (`interop.SolidEdgeStructureEditorLib.dll`) & Standalone File Properties (`interop.SolidEdgePropAutoLib.dll`)
* [#30](https://github.com/fusedmfg/solidedge-mcp/issues/30) **`module:headless-pdm` `module:framework`** — Headless Thumbnails/Preview (`SeThumbnail.tlb`, `SEPreview.tlb`), View-and-Markup (`SolidEdgeViewAndMarkupLib`) & Managed PDM Hooks (`SolidEdgeTCE`, `SolidEdgeInsightXT`, `CPDInitializerBiDM`, `ddmseapi.tlb`)
* [#18](https://github.com/fusedmfg/solidedge-mcp/issues/18) **`module:framework`** — Application Preferences, Full Styles (`DashStyles`/`FillStyles`/`HatchPatternStyles`/`TextStyles`/`ViewStyles`), Advanced Parasolid B-Rep Queries (`SolidEdgeGeometryLib`), `SolidEdgeInstallDataLib` & `SolidEdgeScreenCaptureLib`

### Tier 12 — Simulation (FEA / Simcenter NASTRAN) & Generative Design (100% SDK Target)
* [#24](https://github.com/fusedmfg/solidedge-mcp/issues/24) **`module:simulation`** — Part & Sheet Metal FEA Studies (`StudyOwner`, `Study`: Linear Static, Normal Modes, Linear Buckling, Thermal, Harmonic Response, `LoadOwner`, `ConstraintOwner`, `MeshOwner`, `Solve`, `ResultsOwner`, `CreateSimulationReport`)
* [#25](https://github.com/fusedmfg/solidedge-mcp/issues/25) **`module:simulation` `module:assembly`** — Assembly FEA, Connectors, Rigid Links & Study Optimization (`AssemblyDocument.StudyOwner`, `AddAllComponents`, `FEAConnector`, `CreateAutoRigidLinks`/`ManualRigidLink`, `GetOptimizationOwner`, `GetEquilibriumResults`)
* [#26](https://github.com/fusedmfg/solidedge-mcp/issues/26) **`module:simulation` `module:part`** — Generative Design & Topology Optimization (`PartDocument.GenerativeStudies`, `GenerativeStudy`, `DesignSpace`, `PreserveRegions`, `LoadCases`/`Loads`/`Constraints`, `GlobalGravityLoad`, `GlobalPlanarSymmetry`, `Solve`)
