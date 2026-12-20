# SolidEdge-MCP

**Turn any AI assistant into a live Siemens Solid Edge 2026 engineering co-pilot.**

[![CI](https://github.com/fusedmfg/solidedge-mcp/actions/workflows/ci.yml/badge.svg)](https://github.com/fusedmfg/solidedge-mcp/actions/workflows/ci.yml)
[![Latest Release](https://img.shields.io/github/v/release/fusedmfg/solidedge-mcp?include_prereleases&label=Release)](https://github.com/fusedmfg/solidedge-mcp/releases)
[![Downloads](https://img.shields.io/github/downloads/fusedmfg/solidedge-mcp/total?label=Downloads)](https://github.com/fusedmfg/solidedge-mcp/releases)
[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)
[![.NET 10](https://img.shields.io/badge/.NET-10.0-512BD4.svg)](https://dotnet.microsoft.com/)
[![MCP Tools: 206](https://img.shields.io/badge/MCP%20Tools-206-0ea5e9.svg)](docs/SDK-COVERAGE-ROADMAP.md)
[![Live Solid Edge 2026 Verified](https://img.shields.io/badge/Solid%20Edge%202026-336%2F336%20Tests%20Passing-16a34a.svg)](#live-verified-engineering-benchmark)
[![Changelog](https://img.shields.io/badge/What's%20New-CHANGELOG.md-f59e0b.svg)](CHANGELOG.md)

**SolidEdge-MCP** is an open-source [Model Context Protocol (MCP)](https://modelcontextprotocol.io/) server that gives AI agents—**Claude, Gemini, Cursor, VS Code Copilot, Windsurf, and OpenAI Codex**—direct, reliable control over **Siemens Solid Edge 2026**.

> **Quick Install (Windows x64 + Solid Edge 2026):** Download the latest **[Windows Installer (.exe)](https://github.com/fusedmfg/solidedge-mcp/releases/latest)** (with SHA-256 checksum & SLSA provenance) or install via .NET (`dotnet tool install -g FusedMfg.SolidEdgeMcp`), then paste the 5-line config from [docs/AI-CLIENT-SETUP.md](docs/AI-CLIENT-SETUP.md) into Claude, Gemini, Cursor, VS Code, or Codex.

Instead of generating fragile STL meshes or hallucinated macros, your AI assistant builds **real parametric Siemens Parasolid B-rep parts, sheet metal chassis, multi-part kinematic assemblies, 3D PMI/MBD annotations, and 2D engineering drawings**—verifying geometry, mass properties, collisions, and viewport renders at every step.

---

## Solid Edge Tutorial Benchmarks — Built 100% via MCP

*Every model below follows the public step-by-step exercises at [solidedge.siemens.com/en/tutorials/](https://solidedge.siemens.com/en/tutorials/) executed end-to-end through SolidEdge-MCP tools (Beginner Tier — Issue [#31](https://github.com/fusedmfg/solidedge-mcp/issues/31)):*

| #1 Design a Name Tag | #2 Create a 6-Arm Fidget Spinner | #3 Design a Garden Bird House |
| :---: | :---: | :---: |
| ![Name Tag built via SolidEdge-MCP](docs/showcase/beginner-01-nametag.png) | ![Fidget Spinner built via SolidEdge-MCP](docs/showcase/beginner-02-fidget-spinner.png) | ![Garden Bird House built via SolidEdge-MCP](docs/showcase/beginner-03-bird-house.png) |
| Rounded 4 mm thin-wall shell, 1.5 mm rim rounds, Ø5 mm lanyard hole, raised 3D TrueType text (`cad_extrude_text`), multi-color Part Painter (`cad_set_face_style`), STL export, and Synchronous edits (`cad_sync_move_faces`, `cad_sync_rotate_faces`) | `C¹`-tangent 6-arm profile (`cad_extrude_sketch`), Ø23→Ø22.25 mm synchronous bore radiate (`cad_sync_radiate_faces`), lightening windows, 608 bearing (recessed shields) + 6× cross-slot threaded truss screws & chamfered hex jam nuts, mate-constrained assembly, `EXPLODE` config & 2-sheet PDF drawing with section/detail views & BOM | 11-component wood & sheet-metal assembly: roof-beveled pine walls, mirrored doorway cutout (`cad_mirror_features`), selective outer-face Teal/White paint, galvanized-steel symmetric gable roof (`cad_add_contour_flange`) + flat-pattern DXF, face-to-face mates (`cad_add_planar_face_mate` with 7.5 mm overhang offset) & synchronous +40 mm gable lift |

*Intermediate Tier — Issue [#32](https://github.com/fusedmfg/solidedge-mcp/issues/32) (7 end-to-end tutorials closing generalized gaps G6–G8: Ellipse/Spline lofts & BlueSurfs, 3D Electrical Wire Harness conductors, and phase-clocked zero-interference meshing gears):*

| #1 Building Block (2×4 Brick) | #2 Row Boat (Slider-Crank Automaton) | #3 Front Loader + BOM Draft | #4 Rocket (Sheet Metal + BOM) |
| :---: | :---: | :---: | :---: |
| ![Building Block](docs/showcase/intermediate-01-building-block.png) | ![Row Boat](docs/showcase/intermediate-02-row-boat.png) | ![Front Loader](docs/showcase/intermediate-03-front-loader.png) | ![Rocket](docs/showcase/intermediate-04-rocket.png) |
| 31.5×15.5×10 mm ABS brick, 0.25 mm exterior rounds (excluding bottom), 1.5 mm thin-wall shell, 2×4 Ø4.5×2 mm studs, 3× 0.75 mm-wall clutch tubes, embossed `"EDGE"` text patterned across all 8 studs (`cad_extrude_text` + `cad_linear_pattern`), 0 faults, STL | 15-occurrence mechanical rowing automaton: R230 mm double-arc thin-wall hull (`cad_extrude_sketch` + 0.75 mm shell), slotted frame, crank, connecting rod, slider, articulated rower (`Leg`/`Thigh`/`Body`/`Arm`), gunwale oarlocks & cedar oars, axial/planar mates & verified 180° solver crank sweep (`cad_kinematic_sweep`) | Authentic 4-level Front Loader: welded `Bucket.par` with **G12 unequal 2-setback chamfers** (838×550 & 14×88 mm via `cad_chamfer_edges`), 30 mm rounds, 25 mm thin-wall shell, 2×2 patterned Ø25 holes, 10-occurrence hierarchical assembly (`Wheel_Axle`, `Piston_Rod`, `Arm_Skid_Plate`, `Cage_Seat`, fairings), `EXPLODED` config (`cad_auto_explode_assembly`) & 2D BOM PDF | 5-part CAAP Rocket & Z-bent Steel sheet-metal cradle: `Body` (Ø30×100, M20 & M12 taps, revolved Ø17 relief, 0.5×45° chamfers), revolved 20° `Head` (2×45° chamfer), stepped `Tail` (Ø54/Ø44, internal 20° cone), `Front Piece`, 1 mm Steel Z-contour flange `Base.psm` + flat DXF, coaxial assembly & 5-row Draft BOM PDF |

| #5 F1 in Schools CO₂ Racecar | #6 AndyMark KitBot (AM14U4 + 1:3 Gearbox) | #7 FIRST Robot 3D Wire Harness |
| :---: | :---: | :---: |
| ![F1 in Schools CO₂ Racecar](docs/showcase/intermediate-05-f1-racecar.png) | ![KitBot Chassis](docs/showcase/intermediate-06-kitbot-chassis.png) | ![FIRST Robot Wiring](docs/showcase/intermediate-07-robot-wiring.png) |
| 20-occurrence regulation CO₂ racecar: 64 mm symmetric chassis, Ø32×70 mm cartridge housing, secondary lofted cockpit fairing (`cad_loft_profiles`), Ø19×52 mm bore, tether slot, mirrored wheel wells & black wing endplates (`cad_mirror_features`), Synchronous −12 mm nose trim (`cad_move_to_synchronous` + `cad_sync_move_faces`), coaxial revolved CO₂ cartridge, axles, bearings, spacers & wheels | Authentic 6-wheel AndyMark AM14U4 tank drive: flanged Aluminum 1060 C-channel end/side rails, hex churro standoffs, 2× Dual-CIM ToughBox Mini housings, 6× 6-inch HTD pulley wheels, 4× `800-5M-15` timing belts & phase-clocked 18T:54T (1:3) spur gear stage (`cad_create_gear` + `cad_add_gear_mate`) with verified 36°:12° counter-rotating zero-interference kinematic sweep | Authentic Team 3339 BumbleB FRC wiring deck: PDP, MC-9/MC-10 motor controllers, PowerPole connector stack, Arm/Elevator/Drive motors, 5 mm zip-tie trunk clips, 9× color-coded 12-AWG physical conductors with **G13 custom wire names & +500 mm vertical-lift added cut length** (`cad_add_wire_harness_conductor` + `cad_list_wire_harness`), and `Wiring` / `Left Side Wiring` configs |

*Advanced Tier — Issue [#33](https://github.com/fusedmfg/solidedge-mcp/issues/33) (3 end-to-end tutorials closing generalized gaps G9–G10 & G13: Assembly Mate Range Limits, Synchronous Direct Editing, and all 13/13 authentic human-POV guides in [`docs/tutorials/`](docs/tutorials/)):*

| #1 VEX Robot Claw (4-Bar Gears + Range Limits) | #2 Wind Power — Intro (Sheet Tube + Solid Blade + Rotor) | #3 Wind Power — Advanced (Twist/Taper + Sync Edits + Shadow Draft) |
| :---: | :---: | :---: |
| ![Robot Claw](docs/showcase/advanced-01-robot-claw.png) | ![Wind Turbine](docs/showcase/advanced-02-wind-turbine.png) | ![GeoCAM Wind Turbine Sync Edit](docs/showcase/advanced-03-geocam-wind-turbine-edit.png) |
| Authentic VEX Robot Claw: 50 mm `CLAW_LINKAGE.par` (obround slot, stepped Ø9×12.5 boss, 5× Ø4.25 holes, 4 mm mirrored pockets, high-impact red ABS), twin aluminum VEX brackets, VEX 393 motor, phase-clocked 18T:18T counter-rotating gear jaws (`cad_add_gear_mate`), `[0°, 28°]` ranged angular limit (`cad_set_assembly_relation_range`), verified 0-interference articulation | Authentic 9-session Wind Power Intro: `Blade_tube.psm` sheet-metal contour flange → flat DXF + 1:1 Draft template, `Blade_foil_parallel.par` 30 mm chord aerofoil + pitch index (0 faults, `.stl`), revolved spinner hub, M6 spindle, nacelle, tapered tower & 3-blade `RigidSet` 120° spinning rotor sweep (`cad_kinematic_sweep`) | Authentic Wind Power Advanced: `Blade_sheet.psm` folded sheet aerofoil DXF, twisted & tapered 4-station aerofoil blade (`30→20 mm` chord, `15°` twist, parametric `Variables`, 0-fault `.stl`), Synchronous nacelle stretch (+22 mm) & 8° roof tilt + `BlueSurf` fairing, hub radiate (Ø36→Ø44 mm), 120° spinning rotor & Front Shadow Analysis Draft |

---

## Why SolidEdge-MCP?

| Capability | What It Delivers |
| :--- | :--- |
| **True Parametric Solid Modeling** | Creates native Solid Edge `.par`, `.psm`, `.asm`, and `.dft` documents with full feature trees, parametric variables, datum planes, and face-based sketching—not one-off mesh approximations. |
| **Built-In ISO & ANSI Standards Engines** | Calculates and models **ISO 68-1/261 Metric** and **ANSI/ASME B1.1 Unified** threads (including true 3D physical helical threads) and **ISO 53 / DIN 3960 & ANSI/AGMA 2001** involute spur and helical gears with DIN 6885 keyways. |
| **Closed-Loop Verification & Self-Inspection** | Agents never model blind. Every feature is validated against Solid Edge's Parasolid status (`igFeatureFailed` / unsolved mate detection), paired with live B-rep face/edge queries, exact mass/volume/bounding-box checks, and high-res PNG viewport captures. |
| **Manufacturing-Ready Interchange** | Exports lossless native **Parasolid** (`.x_t` / `.x_b`), **STEP** (`.stp`), **3MF**, **STL**, **IGES**, **OBJ**, unfolded **sheet metal flat-pattern DXFs**, and third-angle **2D drawing PDFs**. |
| **Local, Secure & Zero-Redistribution** | Runs 100% locally on your Windows workstation via dedicated STA-marshaled late-bound COM. Zero proprietary Siemens DLLs redistributed, zero geometry uploaded to third-party CAD clouds. |

---

## What Your AI Can Build Today

> *"Design a 2:1 gear reduction mounting plate for 16T and 32T module-2.5 ISO spur gears, add Ø22 mm and Ø28 mm bearing bores plus four corner M6 tapped mounting holes, check the mass in 6061-T6 aluminum, and export STEP and Parasolid."*

> *"Create a 1.5 mm bent sheet metal electronics chassis (120 × 80 mm) with two 25 mm 90° flanges, verify the bent height, and export a laser-ready unfolded flat pattern DXF."*

> *"Model a drafted, 2.5 mm shelled injection-molded housing with an internal stiffening rib, obround mounting slots, and selective 0.5 mm edge fillets, then render an isometric PNG so we can review it."*

### 7 Live-Verified Engineering Domains

1. **Parametric Solid & Freeform Modeling** — Boxes, cylinders, closed polygons, obround slots, closed B-splines, revolves, lofts (protrusions & cutouts), multi-segment/diagonal 3D sweeps, shells, mold draft, stiffening ribs, and named/angled datum planes.
2. **Standards-Driven Fasteners & Power Transmission** — Exact ISO Metric (`M1.6`–`M64`) and ANSI Unified (`#0-80`–`2"-12`) thread calculators, blind/through tapped holes, counterbored/countersunk holes, physical 3D helical threads, and exact involute spur & helical gears.
3. **Topology Intelligence & Selective Finishing** — Query live B-rep faces (`Planar`, `Cylindrical`, etc.) and edges (`Line`, `Circle`, length ranges) to apply selective fillets, chamfers, face-based sketches, circular/linear patterns, and mirrors.
4. **Sheet Metal & Laser Fabrication** — Parametric thickness, bend radius, and K-factor (`SetGlobalParameter`), base tabs, Synchronous bent flanges with custom bend angle/radius, and unfolded flat-pattern `.dxf` export.
5. **Multi-Part Assemblies** — Create `.asm` documents, place and position occurrences, inspect occurrence coordinates, and apply verified `Planar` assembly mates.
6. **2D Engineering Drawings** — Generate `.dft` drawings with orthographic + isometric views from `.par`, `.psm`, or `.asm` models and export print-ready `.pdf` sheets.
7. **Inspection, Variables & Visual Review** — Read/write unit-aware parametric variables (`mm`, `deg`, `kg`, `mm²`, `mm³`), compute exact mass/volume/COG/bounding box, orient cameras, and capture crisp viewport PNGs—even when Solid Edge is minimized or hidden.

---

## Live-Verified Engineering Benchmark

Every release is validated against a **246-test automated suite** including **18 real-world multi-domain CAD models**, **all 13 end-to-end authentic Siemens Solid Edge tutorials (`docs/tutorials/01`–`13`, Beginner → Intermediate → Advanced)**, and dedicated **Tier 1–Tier 6 live COM integration tests** executed end-to-end inside live **Siemens Solid Edge 2026**, asserting real physical and kinematic post-conditions (positive volume, exact Boolean/scale/split/thicken volume conservation, lofted/swept/stitched/trimmed/ruled/bounded/BlueSurf/mid-surface/extended/intersected surface area & face counts, 3D construction curves, coupled gear ratios, ranged assembly mate limits, synchronous direct face edits, stepped kinematic collision sweeps, axial/angular/tangent/point/center-plane/CSYS/rigid-set mates, adjustable subassemblies, family of assemblies & alternate position members, 3D PMI/MBD dimensions & GD&T, bent/unbent/rebent sheet metal heights, dimples/louvers/normal cutouts/gussets/closed corners/etches, parts lists, multi-sheet detail/section/auxiliary/broken-out views, weld/datum-target/edge-condition/GD&T symbols, bend & general tables, non-empty CAD exports, and rendered PNG sizes):

* **Power Transmission:** ISO spur gear (`24T m=2`), ANSI helical pinion (`18T DP=12, 15°`), matched 2:1 gear reduction plate
* **Fasteners & Shafts:** ISO M12×1.75 hex bolt (3D thread), ANSI 1/4-20 UNC hex nut (3D internal thread), stepped drive shaft with M10×1.25 fine thread
* **Brackets, Plates & Enclosures:** NEMA-17 stepper mount plate, L-bracket with M6 taps & outer chamfers, electronics enclosure with PCB standoffs & cable gland port
* **Fluid & Mechanical Housings:** 6-bolt raised-face pipe flange, cross-drilled hydraulic manifold block, parametric 608 bearing pillow block with grease boss & M5 tap
* **Freeform & Injection Molding:** Lofted square-to-round shelled transition duct, 3D swept bent hydraulic tube, drafted/shelled molded housing with ribs & slots, B-spline cam with circular pattern, mirror & 30° datum plane
* **Sheet Metal, Assemblies & Drawings:** Bent sheet metal chassis with unfolded flat-pattern DXF, multi-part gearbox assembly & 2D engineering drawing PDF

See [docs/MODEL-BENCHMARK-AND-GAPS.md](docs/MODEL-BENCHMARK-AND-GAPS.md) for the full benchmark breakdown.

---

## 60-Second Quick Start

### Option A: Windows Installer *(Recommended — Zero .NET SDK Required)*
1. Download the latest **`SolidEdgeMcp-Setup-<version>-win-x64.exe`** from [GitHub Releases](https://github.com/fusedmfg/solidedge-mcp/releases).
2. Run the installer (installs per-user with no admin UAC required, adds `solidedge-mcp` to your `PATH`, and registers cleanly in Windows *Settings → Installed Apps*).
3. **Upgrading later:** Simply download and run the newer installer—it upgrades in-place automatically without touching your AI client MCP configs.
4. Verify your environment and generate your AI client config:
```powershell
solidedge-mcp doctor
solidedge-mcp configure claude   # or: cursor | vscode | windsurf | codex
```

### Option B: Build from Source or Build the Installer Locally
*Requires **Windows 10/11** with **Siemens Solid Edge 2026** (for live CAD) and **.NET 10 SDK**.*
```powershell
# Build & run headless unit tests + 18-model benchmark dry-run (< 2 seconds)
dotnet build SolidEdgeMcp.slnx --nologo -v q
dotnet test SolidEdgeMcp.slnx --nologo -v q

# Run full live Siemens Solid Edge 2026 verification suite (246/246 tests)
$env:SOLIDEDGE_LIVE_TESTS = "1"
dotnet test SolidEdgeMcp.slnx --no-build --nologo -v q

# Build the self-contained Windows Installer (.exe) + SHA256 + NuGet tool locally (requires Inno Setup 6)
.\scripts\Build-Installer.ps1
```

For step-by-step setup with **Claude Desktop, Cursor, VS Code Copilot, Gemini CLI, Windsurf, and OpenAI Codex**, see [docs/AI-CLIENT-SETUP.md](docs/AI-CLIENT-SETUP.md). For packaging and upgrade workflows, see [docs/DISTRIBUTION-AND-UPGRADES.md](docs/DISTRIBUTION-AND-UPGRADES.md).

---

## Complete Tool Catalog (183 MCP Tools)

<details>
<summary><strong>Click to expand all 183 MCP tools across 14 domains</strong></summary>

* **Session & Documents (8):** `cad_connect`, `cad_status`, `cad_new_part`, `cad_open_document`, `cad_select_document`, `cad_save_document`, `cad_close_document`, `cad_list_documents`
* **3D Parametric Modeling (12):** `cad_extrude_box`, `cad_extrude_cylinder`, `cad_extrude_polygon`, `cad_extrude_slot`, `cad_extrude_spline`, `cad_extrude_sketch`, `cad_extrude_text`, `cad_revolve_profile`, `cad_create_hole`, `cad_fillet_all_edges`, `cad_chamfer_all_edges`, `cad_list_features`
* **Synchronous Direct Editing (4):** `cad_move_to_synchronous`, `cad_sync_move_faces`, `cad_sync_rotate_faces`, `cad_sync_radiate_faces`
* **Feature Lifecycle (4):** `cad_set_feature_suppressed`, `cad_rename_feature`, `cad_reorder_feature`, `cad_delete_feature`
* **Multi-Body, Booleans, Scaling & Splitting (6):** `cad_list_bodies`, `cad_add_body`, `cad_activate_body`, `cad_boolean_bodies`, `cad_scale_body`, `cad_split_body`
* **Construction Surfaces, Surface Editing, 3D Curves, Face Deletion & Thicken (22):** `cad_create_extruded_surface`, `cad_create_offset_surface`, `cad_create_revolved_surface`, `cad_create_copy_surface`, `cad_create_lofted_surface`, `cad_create_swept_surface`, `cad_stitch_surfaces`, `cad_trim_surface`, `cad_extend_surface`, `cad_intersect_surfaces`, `cad_split_curve`, `cad_create_intersection_curve`, `cad_create_derived_curve`, `cad_create_cross_curve`, `cad_create_isocline_curve`, `cad_create_ruled_surface`, `cad_create_bounded_surface`, `cad_create_blue_surf`, `cad_create_mid_surface`, `cad_list_construction_surfaces`, `cad_delete_faces`, `cad_thicken_surface`
* **Topology Query, Selective Finishing & Patterns (7):** `cad_query_faces`, `cad_query_edges`, `cad_fillet_edges`, `cad_chamfer_edges`, `cad_circular_pattern`, `cad_linear_pattern`, `cad_mirror_features`
* **Advanced Solid Features (6):** `cad_loft_profiles`, `cad_sweep_profile`, `cad_shell_body`, `cad_add_draft`, `cad_add_rib`, `cad_create_datum_plane`
* **ISO & ANSI Engineering (5):** `cad_calculate_thread`, `cad_list_standard_threads`, `cad_create_thread`, `cad_calculate_gear`, `cad_create_gear`
* **Assemblies, Complete 3D Mates, Range Limits, Kinematics, Wire Harness, Patterns, Explode, Families, Interference & BOM (34):** `cad_new_assembly`, `cad_add_occurrence`, `cad_list_occurrences`, `cad_query_occurrence_faces`, `cad_add_mate`, `cad_add_planar_face_mate`, `cad_add_axial_mate`, `cad_add_axial_offset_mate`, `cad_add_gear_mate`, `cad_add_angular_mate`, `cad_add_tangent_mate`, `cad_add_point_mate`, `cad_add_center_plane_mate`, `cad_add_coordinate_system_mate`, `cad_add_rigid_set`, `cad_list_assembly_relations`, `cad_manage_assembly_relation`, `cad_set_assembly_relation_range`, `cad_drag_component`, `cad_kinematic_sweep`, `cad_add_wire_harness_conductor`, `cad_list_wire_harness`, `cad_pattern_occurrence`, `cad_auto_explode_assembly`, `cad_manage_assembly_configuration`, `cad_set_occurrence_grounded`, `cad_set_subassembly_adjustable`, `cad_create_assembly_family`, `cad_manage_assembly_family_member`, `cad_check_interference`, `cad_get_occurrence_transform`, `cad_set_occurrence_transform`, `cad_update_occurrence`, `cad_extract_assembly_bom`
* **Sheet Metal, Forming & Bend Tables (17):** `cad_new_sheet_metal`, `cad_add_sheet_metal_tab`, `cad_add_sheet_metal_flange`, `cad_export_flat_pattern_dxf`, `cad_get_sheet_metal_bend_table`, `cad_set_sheet_metal_globals`, `cad_add_sheet_metal_hem`, `cad_add_sheet_metal_jog`, `cad_add_contour_flange`, `cad_add_normal_cutout`, `cad_add_sheet_metal_dimple`, `cad_add_sheet_metal_louver`, `cad_unbend_sheet_metal`, `cad_rebend_sheet_metal`, `cad_add_sheet_metal_gusset`, `cad_add_sheet_metal_close_corner`, `cad_add_sheet_metal_etch`
* **2D Engineering Drawings, Multi-Sheet, Views, Engineering Symbols, GD&T & Tables (24):** `cad_new_draft`, `cad_add_drawing_views`, `cad_export_drawing_pdf`, `cad_list_drawing_views`, `cad_add_drawing_dimension`, `cad_add_drawing_callout`, `cad_add_parts_list`, `cad_list_draft_annotations`, `cad_list_draft_sheets`, `cad_manage_draft_sheet`, `cad_add_detail_view`, `cad_add_section_view`, `cad_add_auxiliary_view`, `cad_add_broken_out_section`, `cad_add_center_mark`, `cad_add_center_line`, `cad_add_feature_control_frame`, `cad_add_datum_frame`, `cad_add_surface_finish_symbol`, `cad_add_weld_symbol`, `cad_add_datum_target`, `cad_add_edge_condition_symbol`, `cad_add_draft_bend_table`, `cad_add_draft_table`
* **Variables & Expressions (3):** `cad_list_variables`, `cad_set_variable`, `cad_add_variable`
* **Materials, Visual Styles, File Properties, Geometry Validation, CSYS, 3D Sketches, 3D PMI/MBD & Interchange (31):** `cad_list_materials`, `cad_get_material`, `cad_set_material`, `cad_list_face_styles`, `cad_set_face_style`, `cad_list_properties`, `cad_set_property`, `cad_delete_custom_property`, `cad_check_body_geometry`, `cad_heal_and_optimize_body`, `cad_create_coordinate_system`, `cad_list_coordinate_systems`, `cad_create_3d_sketch_lines`, `cad_create_3d_sketch_spline`, `cad_get_pmi_summary`, `cad_set_pmi_visibility`, `cad_create_pmi_model_view`, `cad_add_pmi_dimension`, `cad_add_pmi_feature_control_frame`, `cad_add_pmi_datum_frame`, `cad_add_pmi_callout`, `cad_add_pmi_surface_finish`, `cad_add_pmi_weld_symbol`, `cad_export_parasolid`, `cad_export_model`, `cad_import_model`, `cad_get_mass_properties`, `cad_get_bounding_box`, `cad_set_camera`, `cad_capture_viewport`, `cad_get_diagnostics`

</details>

---

## Roadmap

SolidEdge-MCP is in active pre-release development with a public roadmap toward **100% Siemens Solid Edge 2026 COM SDK coverage**. **Tiers 1–6** plus all **13 authentic Siemens Solid Edge Tutorial Benchmarks (Beginner #31, Intermediate #32, and Advanced #33)** are live-verified across **183 MCP tools** and **246/246 automated tests**.

See **[docs/SDK-COVERAGE-ROADMAP.md](docs/SDK-COVERAGE-ROADMAP.md)**, the live **[GitHub Project Board](https://github.com/users/fusedmfg/projects/3)**, and our **[GitHub Milestones](https://github.com/fusedmfg/solidedge-mcp/milestones)** / **[Roadmap Issues](https://github.com/fusedmfg/solidedge-mcp/issues?q=label%3Aroadmap)** for the full module-by-module plan across **Tiers 7–12** (Family of Parts, Sheet Metal II & Synchronous → Assembly Features & Weldments → Structural Frames, Piping & Wire Harness → Draft Blocks & Subdivision/Mesh → Headless PDM & Framework/Geometry → Simulation FEA/NASTRAN & Generative Design).

Contributions are welcome—see [CONTRIBUTING.md](CONTRIBUTING.md).

---

## License & Trademark Notice

Licensed under the [MIT License](LICENSE) — Copyright (c) 2026 **FusedMfg**.

*Siemens, Solid Edge, and Parasolid are trademarks or registered trademarks of Siemens Digital Industries Software Inc. This project is an independent open-source MCP server and is not affiliated with, sponsored by, or endorsed by Siemens.*
