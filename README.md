<p align="center">
  <img src="docs/showcase/social-preview.jpg" alt="SolidEdge-MCP — AI Engineering Co-Pilot for Siemens Solid Edge 2026" width="100%" />
</p>

# SolidEdge-MCP

**Turn any AI assistant into a live Siemens Solid Edge 2026 engineering co-pilot.**

[![CI](https://github.com/fusedmfg/solidedge-mcp/actions/workflows/ci.yml/badge.svg)](https://github.com/fusedmfg/solidedge-mcp/actions/workflows/ci.yml)
[![Latest Release](https://img.shields.io/github/v/release/fusedmfg/solidedge-mcp?include_prereleases&label=Release)](https://github.com/fusedmfg/solidedge-mcp/releases)
[![NuGet](https://img.shields.io/nuget/vpre/FusedMfg.SolidEdgeMcp?label=NuGet)](https://www.nuget.org/packages/FusedMfg.SolidEdgeMcp)
[![WinGet](https://img.shields.io/badge/WinGet-FusedMfg.SolidEdgeMcp-0078D4.svg)](#option-b-winget-zero-net-sdk-required)
[![Official MCP Registry](https://img.shields.io/badge/MCP%20Registry-Official-10b981.svg)](https://registry.modelcontextprotocol.io/v0/servers?search=io.github.fusedmfg/solidedge-mcp)
[![Downloads](https://img.shields.io/github/downloads/fusedmfg/solidedge-mcp/total?label=Downloads)](https://github.com/fusedmfg/solidedge-mcp/releases)
[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)
[![.NET 10](https://img.shields.io/badge/.NET-10.0-512BD4.svg)](https://dotnet.microsoft.com/)
[![MCP Tools: 256](https://img.shields.io/badge/MCP%20Tools-256-0ea5e9.svg)](#complete-tool-catalog-256-mcp-tools)
[![Live Solid Edge 2026 Verified](https://img.shields.io/badge/Solid%20Edge%202026-506%2F506%20Tests%20Passing-16a34a.svg)](#live-verified-engineering-benchmark)
[![Changelog](https://img.shields.io/badge/What's%20New-CHANGELOG.md-f59e0b.svg)](CHANGELOG.md)

**SolidEdge-MCP** is an open-source [Model Context Protocol (MCP)](https://modelcontextprotocol.io/) server that gives AI agents—**Claude, Gemini, Cursor, VS Code Copilot, Windsurf, and OpenAI Codex**—direct, closed-loop control over **Siemens Solid Edge 2026**.

Instead of generating fragile STL meshes or hallucinated macros, your AI assistant builds **native parametric Siemens Parasolid B-rep parts, multi-rail freeform surfaces, convergent mesh/RE reconstructions, sheet metal chassis, kinematic assemblies, 3D PMI/MBD annotations, and 2D engineering drawings**—verifying feature health, geometry, mass properties, collisions, and viewport renders at every step.

> **30-Second Quick Install (Windows x64 + Solid Edge 2026):** Run `dotnet tool install -g FusedMfg.SolidEdgeMcp --prerelease` (via [NuGet.org](https://www.nuget.org/packages/FusedMfg.SolidEdgeMcp), zero SmartScreen prompt) or install via **[WinGet](#option-b-winget-zero-net-sdk-required)** (`winget install FusedMfg.SolidEdgeMcp`) / **[Scoop](#option-c-scoop-zero-net-sdk-required)** / **[Windows Installer (.exe)](https://github.com/fusedmfg/solidedge-mcp/releases/latest)** (with SHA-256 & SLSA provenance), then run `solidedge-mcp configure claude` (or `cursor` / `vscode` / `windsurf` / `codex`). See [docs/AI-CLIENT-SETUP.md](docs/AI-CLIENT-SETUP.md).

---

## Why SolidEdge-MCP?

| Capability | What It Delivers |
| :--- | :--- |
| **True Parametric Parasolid Modeling** | Creates native Solid Edge `.par`, `.psm`, `.asm`, and `.dft` documents with full Ordered & Synchronous feature trees, standalone reusable sketches, PathFinder feature groups, datum planes, and face-based sketching—not one-off mesh approximations. |
| **Convergent Mesh & Reverse Engineering** | Imports `.stl` (millimeter default + multi-shell scaling), `.3mf` (including Bambu/OrcaSlicer Production Extension `p:path` multi-model archives), and `.obj` as native convergent facet bodies, repairs mesh holes, and extracts cross-section polylines directly into standalone editable sketches. |
| **Built-In ISO & ANSI Standards Engines** | Calculates and models **ISO 68-1/261 Metric** and **ANSI/ASME B1.1 Unified** threads (including true 3D physical helical threads) and **ISO 53 / DIN 3960 & ANSI/AGMA 2001** involute spur and helical gears with DIN 6885 keyways. |
| **Closed-Loop Verification & Self-Inspection** | Agents never model blind. Every feature is validated against Solid Edge's Parasolid status (`igFeatureFailed` / unsolved mate detection), paired with live B-rep face/edge queries, exact mass/volume/COG/bounding-box checks, colliding-pair interference checks, and high-res viewport captures. |
| **100% Local, Secure & Zero-Redistribution** | Runs locally on your Windows workstation via dedicated STA-marshaled late-bound COM. Zero proprietary Siemens DLLs redistributed, zero geometry uploaded to third-party CAD clouds, and SLSA build provenance on every release. |

---

## What Your AI Can Build Today

> *"Design a 2:1 gear reduction mounting plate for 16T and 32T module-2.5 ISO spur gears, add Ø22 mm and Ø28 mm bearing bores plus four corner M6 tapped mounting holes, check the mass in 6061-T6 aluminum, and export STEP and Parasolid."*

> *"Import this multi-shell millimeter 3MF scan, repair open mesh holes, extract 20 parallel cross-section sketches along `TopXY`, loft a smooth G2 BlueSurf with 3D guide rails, and organize the PathFinder features into named groups."*

> *"Create a 1.5 mm bent sheet metal electronics chassis (120 × 80 mm) with two 25 mm 90° flanges, verify the bent height, and export a laser-ready unfolded flat pattern DXF."*

> *"Build a 4-bar geared gripper assembly with phase-clocked 18T gears and `[0°, 28°]` ranged angular limits, run a kinematic collision sweep, and generate a multi-sheet 2D engineering drawing PDF with BOM and GD&T callouts."*

### 7 Live-Verified Engineering Domains

1. **Parametric Solid, Sketch & Conformal Surfacing** — Standalone reusable `doc.Sketches` (polygons, smooth cubic B-splines, circles, ellipses, rectangles, multi-loop/hole-loop), single/batch slice extrusion, revolves, multi-rail 3D lofts & `BlueSurf` (G1/G2 continuity), sweeps, conformal curved-surface recesses (`ProjectCurveToFace`, `SplitFace`, `OffsetFace`), variable-radius & face-blend fillets, directional ThinWall shelling, PathFinder feature groups, and Synchronous direct editing.
2. **Convergent Mesh & Reverse Engineering** — Native `.stl` / `.3mf` / `.obj` convergent mesh import with automatic STL unit correction & multi-shell scaling, mesh healing/hole-filling (`HealAndOptimizeWithMeshOptions`), and automated mesh-section extraction into 2D polylines and standalone sketches.
3. **Standards-Driven Fasteners & Power Transmission** — Exact ISO Metric (`M1.6`–`M64`) and ANSI Unified (`#0-80`–`2"-12`) thread calculators, blind/through/counterbored/countersunk tapped holes, physical 3D helical threads, and exact involute spur & helical gears with phase clocking.
4. **Multi-Part Assemblies, Kinematics & Wire Harness** — Complete 3D mates (planar, axial, gear, angular with range limits, tangent, point, center-plane, CSYS, rigid sets), `DragComponent` & stepped kinematic sweeps, colliding-pair interference detection, per-occurrence world bounding boxes, Family/Alternate-Position assemblies, 3D electrical wire harnesses, and recursive BOM extraction.
5. **Sheet Metal & Manufacturing Interchange** — Parametric thickness/bend-radius/K-factor globals, tabs, flanges, contour flanges, hems, jogs, dimples, louvers, gussets, closed corners, etches, unbend/rebend, unfolded flat-pattern `.dxf`, plus lossless Parasolid (`.x_t`/`.x_b`), STEP, 3MF, STL, IGES, and OBJ interchange.
6. **3D PMI / MBD & 2D Engineering Drawings** — 3D PMI dimensions, GD&T frames, datums, weld/surface-finish symbols & model views; multi-sheet `.dft` drawings with orthographic, isometric, section, detail, auxiliary & broken-out views, Parts Lists, Bend Tables, GD&T annotations, and print-ready `.pdf` export.
7. **Multi-Session Isolation, Inspection & Zero-Downtime Proxy** — Optional per-call `documentName`/`documentPath` targeting, serialized STA COM queue, parametric variables, exact mass/volume/COG/bounding-box inspection, viewport PNG capture, and zero-downtime hot-swapping `CadMcp.Proxy`.

---

## 60-Second Quick Start

### Option A: .NET Global Tool *(Recommended — Live on NuGet.org, No SmartScreen Prompt)*
```powershell
dotnet tool install -g FusedMfg.SolidEdgeMcp --prerelease
solidedge-mcp doctor
solidedge-mcp configure claude   # or: cursor | vscode | windsurf | codex
```
*(Update later with `dotnet tool update -g FusedMfg.SolidEdgeMcp --prerelease`.)*

### Option B: WinGet *(Zero .NET SDK Required)*
```powershell
winget install FusedMfg.SolidEdgeMcp
solidedge-mcp doctor
```
*(Update later with `winget upgrade FusedMfg.SolidEdgeMcp`. Reference manifests live under [`packaging/winget/FusedMfg.SolidEdgeMcp/`](packaging/winget/FusedMfg.SolidEdgeMcp/).)*

### Option C: Scoop *(Zero .NET SDK Required)*
```powershell
scoop bucket add fusedmfg https://github.com/fusedmfg/scoop-bucket
scoop install solidedge-mcp
solidedge-mcp doctor
```
*(Update later with `scoop update solidedge-mcp`.)*

### Option D: Standalone Windows Installer (.exe) *(Zero .NET SDK Required)*
1. Download **`SolidEdgeMcp-Setup-<version>-win-x64.exe`** from [GitHub Releases](https://github.com/fusedmfg/solidedge-mcp/releases/latest).
2. *(Optional — verify cryptographic SLSA build provenance & SHA-256 before running)*:
   ```powershell
   gh attestation verify SolidEdgeMcp-Setup-0.1.0-preview.6-win-x64.exe --repo fusedmfg/solidedge-mcp
   ```
   *(Because this community preview `.exe` is not yet Authenticode-signed, Windows SmartScreen may show "More info → Run anyway". Use Option A or verify the SLSA attestation above to confirm the binary came directly from GitHub Actions.)*
3. Run the per-user installer (no admin UAC required, adds `solidedge-mcp` to `PATH`, upgrades cleanly in-place without touching AI client configs).
4. Run `solidedge-mcp doctor` and `solidedge-mcp configure claude` (or `cursor` / `vscode` / `windsurf` / `codex`).

### Option E: Build & Test from Source
*Requires **.NET 10 SDK** (cross-platform headless build/tests run on Windows & Linux; live CAD tests require **Windows 10/11 + Siemens Solid Edge 2026**).*
```powershell
# Headless build & unit tests (506/506 tests, < 4 seconds)
dotnet build SolidEdgeMcp.slnx -c Release --nologo -v q
dotnet test SolidEdgeMcp.slnx -c Release --no-build --nologo -v q

# Live Siemens Solid Edge 2026 integration suite
$env:SOLIDEDGE_LIVE_TESTS = "1"
dotnet test SolidEdgeMcp.slnx --nologo -v q

# Build Windows Installer (.exe) + SHA256 + NuGet tool locally (requires Inno Setup 6)
.\scripts\Build-Installer.ps1
```

For AI client setup (Claude Desktop, Cursor, VS Code Copilot, Gemini CLI, Windsurf, OpenAI Codex), see [docs/AI-CLIENT-SETUP.md](docs/AI-CLIENT-SETUP.md). For packaging & zero-downtime side-by-side local upgrades, see [docs/DISTRIBUTION-AND-UPGRADES.md](docs/DISTRIBUTION-AND-UPGRADES.md).

---

## Live-Verified Engineering Benchmark

Every release is validated against a **506-test automated headless suite** (enforced on Linux CI for every PR) plus live **Siemens Solid Edge 2026 COM integration tests** asserting real geometric, topological, and kinematic post-conditions (positive volume, exact Boolean/scale/split/thicken conservation, surface face counts, coupled gear ratios, ranged mate limits, synchronous direct edits, kinematic collision sweeps, multi-shell STL/3MF mesh imports, sheet-metal bend heights, non-empty CAD/DXF/PDF exports, and rendered PNG thresholds):

- **18 Multi-Domain Engineering Models:** ISO spur & ANSI helical gears, 2:1 gear reduction plate, ISO M12 & ANSI 1/4-20 UNC 3D physical threads, stepped drive shaft, NEMA-17 mount plate, electronics enclosure, 6-bolt pipe flange, hydraulic manifold block, 608 pillow block, lofted transition duct, 3D swept hydraulic tube, molded ribbed housing, B-spline cam, bent sheet-metal chassis + flat DXF, gearbox assembly, and 2D drawing PDF ([docs/MODEL-BENCHMARK-AND-GAPS.md](docs/MODEL-BENCHMARK-AND-GAPS.md)).
- **13 Reproducible End-to-End Solid Edge Tutorial Scripts:** Beginner, Intermediate, and Advanced workflows documented step-by-step in [`docs/tutorials/`](docs/tutorials/) (`01-bird-house.md` through `13-wind-turbine-adv.md`).

---

## Complete Tool Catalog (256 MCP Tools)

<details>
<summary><strong>Click to expand all 256 MCP tools across 18 domains</strong></summary>

* **Session & Documents (8):** `cad_connect`, `cad_status`, `cad_new_part`, `cad_open_document`, `cad_select_document`, `cad_save_document`, `cad_close_document`, `cad_list_documents`
* **Standalone Reusable Sketches (8):** `cad_create_sketch`, `cad_batch_create_sketches`, `cad_list_sketches`, `cad_set_sketch_visible`, `cad_rename_sketch`, `cad_delete_sketch`, `cad_extrude_from_sketch`, `cad_loft_from_sketches` *(plus `cad_bluesurf_from_sketches`)*
* **3D Parametric Modeling & Batch Slicing (13):** `cad_extrude_box`, `cad_extrude_cylinder`, `cad_extrude_polygon`, `cad_batch_extrude_polygons`, `cad_extrude_slot`, `cad_extrude_spline`, `cad_extrude_sketch`, `cad_extrude_text`, `cad_revolve_profile`, `cad_create_hole`, `cad_fillet_all_edges`, `cad_chamfer_all_edges`, `cad_list_features`
* **Synchronous & Direct Editing (14):** `cad_move_to_synchronous`, `cad_sync_move_faces`, `cad_sync_rotate_faces`, `cad_sync_radiate_faces`, `cad_replace_face`, `cad_redefine_face`, `cad_resize_holes`, `cad_resize_rounds`, `cad_resize_bends`, `cad_delete_holes`, `cad_delete_blends`, `cad_delete_region`, `cad_offset_edge`, `cad_manage_live_section`
* **Plastic & Mold Features (7):** `cad_add_mounting_boss`, `cad_add_vent`, `cad_add_lip`, `cad_add_emboss`, `cad_add_enclosure`, `cad_add_parting_surface`, `cad_add_parting_split`
* **Feature Lifecycle & PathFinder Groups (8):** `cad_set_feature_suppressed`, `cad_rename_feature`, `cad_reorder_feature`, `cad_delete_feature`, `cad_group_features`, `cad_list_feature_groups`, `cad_ungroup_features`, `cad_cleanup_failed_features`
* **Multi-Body, Booleans, Scaling, Mirroring & Splitting (7):** `cad_list_bodies`, `cad_add_body`, `cad_activate_body`, `cad_boolean_bodies`, `cad_scale_body`, `cad_mirror_body`, `cad_split_body`
* **Part Families, Configurations, Adjustable, Divided & Derived Parts (10):** `cad_manage_part_family`, `cad_manage_part_configuration`, `cad_get_adjustable_part`, `cad_set_adjustable_part`, `cad_manage_divided_part`, `cad_save_mirror_part`, `cad_insert_copied_part`, `cad_list_copied_parts`, `cad_manage_copied_part`, `cad_pattern_part`
* **Convergent Mesh & Reverse Engineering (3):** `cad_import_mesh`, `cad_repair_mesh`, `cad_extract_mesh_sections`
* **Construction Surfaces, Conformal Face Editing, 3D Curves & Thicken (26):** `cad_create_extruded_surface`, `cad_create_offset_surface`, `cad_create_revolved_surface`, `cad_create_copy_surface`, `cad_create_lofted_surface`, `cad_create_swept_surface`, `cad_stitch_surfaces`, `cad_trim_surface`, `cad_extend_surface`, `cad_intersect_surfaces`, `cad_split_curve`, `cad_create_intersection_curve`, `cad_create_derived_curve`, `cad_create_cross_curve`, `cad_create_isocline_curve`, `cad_create_ruled_surface`, `cad_create_bounded_surface`, `cad_create_blue_surf`, `cad_bluesurf_from_sketches`, `cad_create_mid_surface`, `cad_list_construction_surfaces`, `cad_delete_faces`, `cad_thicken_surface`, `cad_project_curve_to_face`, `cad_split_face`, `cad_offset_face`
* **Topology Query, Selective Finishing & Patterns (9):** `cad_query_faces`, `cad_query_edges`, `cad_fillet_edges`, `cad_variable_fillet_edges`, `cad_face_blend`, `cad_chamfer_edges`, `cad_circular_pattern`, `cad_linear_pattern`, `cad_mirror_features`
* **Advanced Solid Features (6):** `cad_loft_profiles`, `cad_sweep_profile`, `cad_shell_body`, `cad_add_draft`, `cad_add_rib`, `cad_create_datum_plane`
* **ISO & ANSI Engineering (5):** `cad_calculate_thread`, `cad_list_standard_threads`, `cad_create_thread`, `cad_calculate_gear`, `cad_create_gear`
* **Assemblies, Complete 3D Mates, Range Limits, Kinematics, Wire Harness, Patterns, Explode, Families, Interference & BOM (34):** `cad_new_assembly`, `cad_add_occurrence`, `cad_list_occurrences`, `cad_query_occurrence_faces`, `cad_add_mate`, `cad_add_planar_face_mate`, `cad_add_axial_mate`, `cad_add_axial_offset_mate`, `cad_add_gear_mate`, `cad_add_angular_mate`, `cad_add_tangent_mate`, `cad_add_point_mate`, `cad_add_center_plane_mate`, `cad_add_coordinate_system_mate`, `cad_add_rigid_set`, `cad_list_assembly_relations`, `cad_manage_assembly_relation`, `cad_set_assembly_relation_range`, `cad_drag_component`, `cad_kinematic_sweep`, `cad_add_wire_harness_conductor`, `cad_list_wire_harness`, `cad_pattern_occurrence`, `cad_auto_explode_assembly`, `cad_manage_assembly_configuration`, `cad_set_occurrence_grounded`, `cad_set_subassembly_adjustable`, `cad_create_assembly_family`, `cad_manage_assembly_family_member`, `cad_check_interference`, `cad_get_occurrence_transform`, `cad_set_occurrence_transform`, `cad_update_occurrence`, `cad_extract_assembly_bom`
* **Top-Down Assembly Layouts & Sketch Blocks (10):** `cad_create_assembly_layout`, `cad_list_assembly_layouts`, `cad_manage_assembly_layout`, `cad_manage_component_sketch`, `cad_create_sketch_block`, `cad_list_sketch_blocks`, `cad_manage_sketch_block`, `cad_add_sketch_block_label`, `cad_place_sketch_block`, `cad_manage_sketch_block_occurrence`
* **Sheet Metal, Forming & Bend Tables (30):** `cad_new_sheet_metal`, `cad_add_sheet_metal_tab`, `cad_add_sheet_metal_flange`, `cad_add_lofted_flange`, `cad_add_multi_edge_flange`, `cad_export_flat_pattern_dxf`, `cad_manage_flat_pattern`, `cad_get_sheet_metal_bend_table`, `cad_set_sheet_metal_globals`, `cad_add_sheet_metal_bend`, `cad_change_bend_angle`, `cad_add_bend_bulge_relief`, `cad_add_sheet_metal_hem`, `cad_add_sheet_metal_jog`, `cad_add_contour_flange`, `cad_add_normal_cutout`, `cad_add_sheet_metal_drawn_cutout`, `cad_add_sheet_metal_dimple`, `cad_add_sheet_metal_louver`, `cad_add_break_corner`, `cad_add_tab_and_slot`, `cad_match_flange_face`, `cad_delete_sheet_metal_faces`, `cad_add_rip_edges`, `cad_convert_to_sheet_metal`, `cad_unbend_sheet_metal`, `cad_rebend_sheet_metal`, `cad_add_sheet_metal_gusset`, `cad_add_sheet_metal_close_corner`, `cad_add_sheet_metal_etch`
* **2D Engineering Drawings, Multi-Sheet, Views, Engineering Symbols, GD&T & Tables (24):** `cad_new_draft`, `cad_add_drawing_views`, `cad_export_drawing_pdf`, `cad_list_drawing_views`, `cad_add_drawing_dimension`, `cad_add_drawing_callout`, `cad_add_parts_list`, `cad_list_draft_annotations`, `cad_list_draft_sheets`, `cad_manage_draft_sheet`, `cad_add_detail_view`, `cad_add_section_view`, `cad_add_auxiliary_view`, `cad_add_broken_out_section`, `cad_add_center_mark`, `cad_add_center_line`, `cad_add_feature_control_frame`, `cad_add_datum_frame`, `cad_add_surface_finish_symbol`, `cad_add_weld_symbol`, `cad_add_datum_target`, `cad_add_edge_condition_symbol`, `cad_add_draft_bend_table`, `cad_add_draft_table`
* **Variables, Materials, Visual Styles, File Properties, Geometry Validation, CSYS, 3D Sketches, 3D PMI/MBD & Interchange (34):** `cad_list_variables`, `cad_set_variable`, `cad_add_variable`, `cad_list_materials`, `cad_get_material`, `cad_set_material`, `cad_list_face_styles`, `cad_set_face_style`, `cad_list_properties`, `cad_set_property`, `cad_delete_custom_property`, `cad_check_body_geometry`, `cad_heal_and_optimize_body`, `cad_create_coordinate_system`, `cad_list_coordinate_systems`, `cad_create_3d_sketch_lines`, `cad_create_3d_sketch_spline`, `cad_get_pmi_summary`, `cad_set_pmi_visibility`, `cad_create_pmi_model_view`, `cad_add_pmi_dimension`, `cad_add_pmi_feature_control_frame`, `cad_add_pmi_datum_frame`, `cad_add_pmi_callout`, `cad_add_pmi_surface_finish`, `cad_add_pmi_weld_symbol`, `cad_export_parasolid`, `cad_export_model`, `cad_import_model`, `cad_get_mass_properties`, `cad_get_bounding_box`, `cad_set_camera`, `cad_capture_viewport`, `cad_get_diagnostics`

</details>

---

## Roadmap, Security & Contributing

SolidEdge-MCP is in active pre-release development toward **100% Siemens Solid Edge 2026 COM SDK coverage** (**Tiers 1–7**, **13/13 tutorial suites**, and **#44–#63** complete — **256 MCP tools**, **506/506 unit tests**).

- **Roadmap:** [docs/SDK-COVERAGE-ROADMAP.md](docs/SDK-COVERAGE-ROADMAP.md) • [GitHub Project Board](https://github.com/users/fusedmfg/projects/3) • [Milestones](https://github.com/fusedmfg/solidedge-mcp/milestones)
- **What's New:** [CHANGELOG.md](CHANGELOG.md)
- **Contributing:** [CONTRIBUTING.md](CONTRIBUTING.md) *(all PRs are CI-gated and reviewed by `@fusedmfg`)*
- **Security:** [SECURITY.md](SECURITY.md) *(private vulnerability reporting enabled)*

---

## License & Trademark Notice

Licensed under the [MIT License](LICENSE) — Copyright (c) 2026 **FusedMfg**.

*Siemens, Solid Edge, and Parasolid are trademarks or registered trademarks of Siemens Digital Industries Software Inc. This project is an independent open-source MCP server and is not affiliated with, sponsored by, or endorsed by Siemens.*
