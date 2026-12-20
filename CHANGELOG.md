# Changelog

All notable changes to **SolidEdge-MCP** are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

---

## [0.1.0-preview.5] — 2026-12-20

**206 MCP tools | 336/336 headless unit tests passing | Stable ModelContextProtocol 2.5.0 & SLSA Provenance**

### Changed
- **Upgraded `ModelContextProtocol` SDK** from `0.4.0-preview.3` to stable **`2.5.0`** (migrated tool request filters to `options.Filters.Request.*` in `Program.cs`, [#74](https://github.com/fusedmfg/solidedge-mcp/pull/74)).
- **Updated NuGet & CI dependencies:** `Microsoft.Extensions.Hosting` & `Microsoft.Extensions.Logging.Abstractions` `11.0.1`, `Microsoft.NET.Test.Sdk` `18.13.0`, `xunit.runner.visualstudio` `4.0.2`, `actions/checkout@v7`, `actions/setup-dotnet@v6`, `actions/upload-artifact@v7`.

### Security & Release Supply Chain
- **SLSA Build Provenance Attestations:** Added `actions/attest-build-provenance@v2` to `.github/workflows/release.yml` for both the Windows x64 installer (`.exe`) and NuGet global tool package (`.nupkg`) ([#72](https://github.com/fusedmfg/solidedge-mcp/pull/72)).
- **Repository Hardening:** Added PR CI (`Hygiene & Binary Guard` + cross-platform Ubuntu .NET 10 build/tests), CodeQL SAST scanning, `CODEOWNERS`, `SECURITY.md`, `CONTRIBUTING.md`, `server.json`, `llms.txt`, and `.github/FUNDING.yml`.

---

## [0.1.0-preview.4] — 2026-12-20

**206 MCP tools | 336/336 headless unit tests passing | Live Solid Edge 2026 verified**

### Added
- **Standalone Reusable Sketches & Sketch-Driven Modeling ([#58](https://github.com/fusedmfg/solidedge-mcp/issues/58), [#61](https://github.com/fusedmfg/solidedge-mcp/issues/61)):**
  - `cad_create_sketch` & `cad_batch_create_sketches` (`sketchesFilePath` or inline JSON in a single STA lock) supporting polygons, smooth cubic B-splines, analytic `Circle`/`Ellipse`/`Rectangle`, multi-loop/hole-loop profiles, custom PathFinder names, and visibility flags.
  - `cad_list_sketches` reporting index, name, profile/curve counts, visibility, health status, and plane origin/normal (`Sketch.GetMatrix`).
  - `cad_set_sketch_visible` (single, list, or `all: true` with read-back verification), `cad_rename_sketch`, and `cad_delete_sketch`.
  - `cad_extrude_from_sketch` (single or batch), `cad_loft_from_sketches` (polygon and smooth spline sketches), and `cad_bluesurf_from_sketches` (with optional 3D `KeyPointCurves` guide rails, G1/G2 continuity, `wantEndCaps`, `periodic`, and `hideSketchesAfter`).
- **Convergent Mesh Import & Reverse Engineering ([#56](https://github.com/fusedmfg/solidedge-mcp/issues/56), [#60](https://github.com/fusedmfg/solidedge-mcp/issues/60), [#62](https://github.com/fusedmfg/solidedge-mcp/issues/62)):**
  - `cad_import_mesh` for `.stl`, `.3mf`, and `.obj` convergent facet bodies, with `importUnits` (default `"mm"` compensating for Solid Edge's `SESTL.ini` 25.4× inch default), multi-shell scaling across **all** imported design bodies, and a pure-.NET `.3mf` → binary `.stl` converter supporting `<model unit>`, affine 4×3 transforms, mirrored negative-determinant winding preservation, and **3MF Production Extension (`p:path`)** external multi-model archives (Bambu Studio, OrcaSlicer, PrusaSlicer).
  - `cad_repair_mesh` (`Model.HealAndOptimizeWithMeshOptions`) for cleaning, healing, optimizing, and filling open mesh holes (`Linear`, `Refined`, `Tangent`, `Curvature`).
  - `cad_extract_mesh_sections` with optional `samplePolylines`, `createSketches`, `smoothSpline`, `sampleToleranceMm`, `sketchNamePrefix`, and `deleteIntersectionCurvesAfter` — sampling `IntersectionCurve` edges via `Edge.GetStrokeData`, chaining closed 2D loops, and materializing standalone `doc.Sketches`.
- **Conformal Curved-Surface Editing, Multi-Rail Surfacing & Finishing ([#46](https://github.com/fusedmfg/solidedge-mcp/issues/46), [#49](https://github.com/fusedmfg/solidedge-mcp/issues/49)–[#52](https://github.com/fusedmfg/solidedge-mcp/issues/52), [#57](https://github.com/fusedmfg/solidedge-mcp/issues/57)):**
  - `cad_project_curve_to_face`, `cad_split_face`, and `cad_offset_face` for conformal curved-surface recesses and embosses.
  - `cad_mirror_body`, `cad_variable_fillet_edges`, and `cad_face_blend`.
  - Non-planar 3D multi-rail `KeyPointCurves` guide rails, G1/G2 continuity, and automatic closed-loop start-vertex correspondence in `cad_loft_profiles` and `cad_create_blue_surf`.
  - Directional `openFaceSelector` and ThinWall diagnostics in `cad_shell_body`, plus keep-both export in `cad_split_body`.
- **High-Throughput Multi-Loop & Batch Slicing ([#54](https://github.com/fusedmfg/solidedge-mcp/issues/54), [#55](https://github.com/fusedmfg/solidedge-mcp/issues/55)):**
  - Multi-loop / multi-island (`loopsJson`) and inner hole-loop (`holeLoopsJson`) support in `cad_extrude_polygon` and `cad_loft_profiles`.
  - `cad_batch_extrude_polygons` (`slicesFilePath` or inline JSON inside a single STA lock with `continueOnError`, `deleteFailedFeatures`, and `booleanUnion`).
- **PathFinder Feature Groups & Multi-Body Health ([#59](https://github.com/fusedmfg/solidedge-mcp/issues/59), [#63](https://github.com/fusedmfg/solidedge-mcp/issues/63)):**
  - `cad_group_features` (by index range or named feature set), `cad_list_feature_groups`, and `cad_ungroup_features` (`Model.FeatureGroups`).
  - Real Solid Edge feature health `Status` (`OK`/`Failed`/`Warned`/`Suppressed`/`RolledBack`), `IsFailed`, and human-readable `FeatureType` in `cad_list_features`.
  - `cad_cleanup_failed_features` (`dryRun` supported) and optional `bodyNameOrIndex` across feature listing, grouping, and cleanup for multi-body parts.
- **Multi-Session Targeting, Assembly BBox & Zero-Downtime Local Installs ([#44](https://github.com/fusedmfg/solidedge-mcp/issues/44), [#45](https://github.com/fusedmfg/solidedge-mcp/issues/45)):**
  - Optional `documentName` / `documentPath` targeting across CAD tools for safe multi-agent session isolation.
  - Per-occurrence world-space bounding boxes and extreme-owner attribution (`XMin`..`ZMax`) in Assembly `cad_get_bounding_box`.
  - Zero-downtime hot-swapping stdio proxy (`CadMcp.Proxy`) and versioned side-by-side NTFS-junction installer (`scripts/Install-Local.ps1`).

### Fixed
- `cad_open_document` throwing `COMException` on `.step` files ([#47](https://github.com/fusedmfg/solidedge-mcp/issues/47)).
- `cad_check_interference` with `null` `set1OccurrencesJson` only checking a subset of assembly occurrences ([#48](https://github.com/fusedmfg/solidedge-mcp/issues/48)).
- `cad_split_body(exportFormat="Par")` writing empty `.par` files (`FeatureCount=0`) and leaving them open ([#53](https://github.com/fusedmfg/solidedge-mcp/issues/53)).
- `cad_import_mesh` STL 25.4× inch import scaling, multi-shell scaling only affecting Body #1, and `.3mf` `COMException` ([#60](https://github.com/fusedmfg/solidedge-mcp/issues/60)).

---

## [0.1.0-preview.3] — 2026-12-19

**183 MCP tools | 246/246 unit tests passing | All 13 Siemens Solid Edge Tutorials Live Verified**

### Added
- **Tier 6 Complete ([#1](https://github.com/fusedmfg/solidedge-mcp/issues/1), [#2](https://github.com/fusedmfg/solidedge-mcp/issues/2), [#3](https://github.com/fusedmfg/solidedge-mcp/issues/3), [#27](https://github.com/fusedmfg/solidedge-mcp/issues/27)):** Full 3D assembly mates (`AddGear`, `AddAngular`, `AddTangent`, `AddPoint`, `AddCenterPlane`, `AddCoordinateSystem`, `AddRigidSet`, `AddAxialWithParallelOffset`), kinematic articulation (`cad_drag_component`, `cad_kinematic_sweep`), surface extend/intersect & 3D construction curves, Draft weld/datum-target/edge-condition symbols & bend tables, and 3D PMI/MBD authoring.
- **All 13 Siemens Tutorial Benchmarks ([#31](https://github.com/fusedmfg/solidedge-mcp/issues/31)–[#33](https://github.com/fusedmfg/solidedge-mcp/issues/33)):** Beginner, Intermediate, and Advanced tutorial suites closing generalized MCP gaps **G1–G13** (`cad_extrude_text`, `cad_extrude_sketch`, `cad_set_face_style`/`cad_list_face_styles`, Ellipse/Spline lofts, 3D Electrical Wire Harness conductors with custom names & added cut length, assembly mate range limits, Synchronous direct editing `cad_move_to_synchronous`/`cad_sync_move_faces`/`cad_sync_rotate_faces`/`cad_sync_radiate_faces`, planar face-to-face mates, and unequal 2-setback chamfers).
- **Multi-Session Isolation & Stability ([#34](https://github.com/fusedmfg/solidedge-mcp/issues/34)–[#43](https://github.com/fusedmfg/solidedge-mcp/issues/43)):** Serialized STA COM queue, `cad_select_document`, assembly bounding boxes, colliding occurrence pair names in `cad_check_interference`, plane normal documentation, idempotent grounding, `.step`/`.iges` export filename preservation, and sketch cut-side winding fixes.

---

## [0.1.0-preview.2] — 2026-12-18

**140 MCP tools | Tiers 1–5 Foundation & Windows Installer**

### Added
- Complete **Tiers 1–5** Solid Edge 2026 COM automation covering Part Modeling, Sheet Metal, Assemblies, 2D Draft Drawings, Surfacing (Loft/Sweep/Stitch/Trim/Ruled/Bounded/BlueSurf/MidSurface), Multi-Body & Booleans, ISO/ANSI Threads & Involute Gears, Materials, Properties, CSYS, 3D Sketches, and PMI.
- Installable Windows Inno Setup x64 installer (`SolidEdgeMcp-Setup-*-win-x64.exe`) with fixed UpgradeCode and NuGet global tool package (`FusedMfg.SolidEdgeMcp`).

---

[0.1.0-preview.5]: https://github.com/fusedmfg/solidedge-mcp/compare/v0.1.0-preview.4...v0.1.0-preview.5
[0.1.0-preview.4]: https://github.com/fusedmfg/solidedge-mcp/compare/v0.1.0-preview.3...v0.1.0-preview.4
[0.1.0-preview.3]: https://github.com/fusedmfg/solidedge-mcp/compare/v0.1.0-preview.2...v0.1.0-preview.3
[0.1.0-preview.2]: https://github.com/fusedmfg/solidedge-mcp/releases/tag/v0.1.0-preview.2
