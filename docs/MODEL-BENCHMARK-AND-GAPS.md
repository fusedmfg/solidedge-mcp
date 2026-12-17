# Multi-Domain Model Benchmark Library & Feature Gap Matrix

This document catalogs the **18 benchmark models** across **7 engineering domains** in `tests/CadMcp.Tests/ModelLibrary/ModelRecipes.cs` and tracks closure of the **P0, P1, and P2 feature completeness gaps**.

## 1. Benchmark Model Library (18 Models Verified via 56 MCP Tools)

| ID | Domain | Model | Key MCP Tools Exercised |
| :--- | :--- | :--- | :--- |
| `01_iso_spur_gear` | Power Transmission | ISO 53 Spur Gear (`Z=24, m=2.0`) + DIN 6885 Keyway | `cad_calculate_gear`, `cad_create_gear`, `cad_get_mass_properties`, `cad_get_bounding_box`, `cad_export_parasolid`, `cad_capture_viewport` |
| `02_ansi_helical_pinion` | Power Transmission | ANSI / AGMA 2001 Helical Pinion (`Z=18, DP=12, β=15°`) | `cad_create_gear` (helical lead + `HelixProtrusions`), `cad_export_parasolid` |
| `03_gear_reduction_plate` | Power Transmission | Matched 2:1 Gear Reduction Bearing Plate | `cad_calculate_gear` (mating center distance), `cad_add_variable`, `cad_extrude_box`, `cad_create_hole` (bores + M6 taps) |
| `04_iso_m12_hex_bolt` | Fasteners & Threads | ISO `M12x1.75` Hex Machine Bolt (3D Physical Thread) | `cad_extrude_polygon`, `cad_extrude_cylinder`, `cad_create_thread` (physical 3D `HelixCutouts`) |
| `05_ansi_quarter20_nut` | Fasteners & Threads | ANSI `1/4-20 UNC` Hex Nut (3D Internal Thread) | `cad_calculate_thread`, `cad_extrude_polygon`, `cad_extrude_cylinder` (cutout), `cad_create_thread` (internal 3D) |
| `06_stepped_drive_shaft` | Fasteners & Threads | Stepped Turned Drive Shaft + `M10x1.25` Fine End | `cad_revolve_profile`, `cad_create_thread` (ISO fine), `cad_get_mass_properties` |
| `07_nema17_mount_plate` | Brackets & Enclosures | NEMA-17 Stepper Motor Mounting Plate | `cad_add_variable`, `cad_extrude_box`, `cad_create_hole` (pilot + counterbored M3), `cad_fillet_all_edges`, `cad_export_model` (STEP) |
| `08_gusseted_l_bracket` | Brackets & Enclosures | L-Bracket with M6 Tapped Holes & Chamfers | `cad_extrude_polygon` (`FrontXZ`), `cad_create_hole` (tapped), `cad_chamfer_all_edges` |
| `09_electronics_enclosure` | Brackets & Enclosures | Electronics Enclosure Base with PCB Standoffs & Cable Gland | `cad_extrude_box` (shell cavity), `cad_extrude_cylinder` (standoffs + side cutout), `cad_export_model` (3MF) |
| `10_six_bolt_pipe_flange` | Fluid & Aerospace | 6-Bolt Raised-Face Pipe Flange | `cad_revolve_profile`, `cad_create_hole` (bolt circle), `cad_export_parasolid` |
| `11_manifold_block` | Fluid & Aerospace | Cross-Drilled Hydraulic Manifold Block | Multi-plane cutouts (`TopXY` + `RightYZ`), `cad_create_hole` (`3/8-16 UNC`), `cad_get_mass_properties` (6061-T6 Al) |
| `12_bearing_pillow_block` | Mechanical Housings | Parametric 608 Bearing Pillow Block | `cad_add_variable`, multi-plane symmetric extrude/cutout, `cad_create_hole` (`M5`), `cad_list_features` |
| `13_lofted_transition_duct` | Aerospace & HVAC | Round-to-Square Lofted Transition Duct | `cad_loft_profiles`, `cad_query_faces`, `cad_shell_body`, `cad_export_parasolid` |
| `14_swept_hydraulic_tube` | Fluid & Aerospace | Bent Hydraulic Tube via 3D Sweep | `cad_sweep_profile`, `cad_query_edges`, `cad_chamfer_edges` |
| `15_molded_housing_draft_ribs` | Injection Molding | Drafted & Shelled Housing with Stiffening Ribs & Slots | `cad_add_draft`, `cad_shell_body`, `cad_add_rib`, `cad_extrude_slot`, `cad_fillet_edges` |
| `16_spline_cam_pattern_mirror` | Aerospace & HVAC | B-Spline Cam Profile with Pattern, Mirror & Angled Datum | `cad_extrude_spline`, `cad_circular_pattern`, `cad_mirror_features`, `cad_create_datum_plane` |
| `17_sheet_metal_chassis` | Sheet Metal | Bent Sheet Metal Chassis with Flat Pattern DXF | `cad_new_sheet_metal`, `cad_add_sheet_metal_tab`, `cad_add_sheet_metal_flange`, `cad_export_flat_pattern_dxf` |
| `18_gearbox_assembly_and_draft` | Assemblies & Drawings | Multi-Part Gearbox Assembly & 2D Drawing PDF | `cad_new_assembly`, `cad_add_occurrence`, `cad_add_mate`, `cad_new_draft`, `cad_add_drawing_views`, `cad_export_drawing_pdf` |

### Running the Benchmark Library

* **Fast cross-platform dry-run (CI default):**
  ```powershell
  dotnet test SolidEdgeMcp.slnx --filter ModelLibraryTests
  ```
* **Live Solid Edge 2026 run (generates real `.x_t`, `.stp`, `.3mf`, `.png` in `output/models/`):**
  ```powershell
  $env:SOLIDEDGE_LIVE_TESTS = "1"
  dotnet test SolidEdgeMcp.slnx --filter LiveSolidEdge_RunFullModelLibrary_WhenEnabled
  ```

---

## 2. Feature Completeness & Gap Matrix (All P0, P1, and P2 Gaps Closed)

| Priority | Capability | Status | MCP Tools Implemented | Solid Edge 2026 COM API Target |
| :--- | :--- | :--- | :--- | :--- |
| **P0** | **Topology Query + Selective Fillet/Chamfer** | **Closed** | `cad_query_faces`, `cad_query_edges`, `cad_fillet_edges`, `cad_chamfer_edges` | `Body.Faces`, `Body.Edges`, `Rounds.Add`, `Chamfers.AddEqualSetback` |
| **P0** | **Rich Sketch Primitives (Obround Slots & B-Splines)** | **Closed** | `cad_extrude_slot`, `cad_extrude_spline` | `Arcs2d.AddByCenterStartEnd`, `BSplineCurves2d.AddByPoints` |
| **P0** | **Feature Patterns & Mirror** | **Closed** | `cad_circular_pattern`, `cad_linear_pattern`, `cad_mirror_features` | `Model.Patterns.Add`, `Model.MirrorCopies.Add` |
| **P1** | **Lofted Protrusion / Cutout** | **Closed** | `cad_loft_profiles` | `Models.AddLoftedProtrusion`, `Model.LoftedProtrusions.Add` |
| **P1** | **3D Swept Protrusion / Cutout** | **Closed** | `cad_sweep_profile` | `Model.SweptProtrusions.Add`, `Model.SweptCutouts.Add` |
| **P1** | **Thin-Wall / Shell, Draft & Ribs** | **Closed** | `cad_shell_body`, `cad_add_draft`, `cad_add_rib` | `Model.Thinwalls.Add`, `Model.Drafts.Add`, `Model.WebNetworks.Add` |
| **P1** | **Custom Datum Planes (Parallel & Angled)** | **Closed** | `cad_create_datum_plane` | `RefPlanes.AddParallelByDistance`, `RefPlanes.AddAngularByAngle` |
| **P2** | **Assembly Documents & Mates** | **Closed** | `cad_new_assembly`, `cad_add_occurrence`, `cad_list_occurrences`, `cad_add_mate` | `SolidEdge.AssemblyDocument`, `Occurrences.AddByFilename`, `Relations3d.AddAxial` / `AddPlanar` |
| **P2** | **Sheet Metal & Flat Pattern DXF** | **Closed** | `cad_new_sheet_metal`, `cad_add_sheet_metal_tab`, `cad_add_sheet_metal_flange`, `cad_export_flat_pattern_dxf` | `SolidEdge.SheetMetalDocument`, `Models.AddBaseTab`, `Flanges.Add`, `SaveAsFlatDXFEx` |
| **P2** | **2D Engineering Drawings (Draft) & PDF** | **Closed** | `cad_new_draft`, `cad_add_drawing_views`, `cad_export_drawing_pdf` | `SolidEdge.DraftDocument`, `ModelLinks.Add`, `DrawingViews.AddPartView`, `SaveAs(.pdf)` |
