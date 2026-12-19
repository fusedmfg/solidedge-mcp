# Tutorial 13 — Wind Power: Advanced (Clark Y Twisted & Tapered Blades, Folded Sheet Blade, BlueSurf, Synchronous Optimization & Shadow Analysis)

**Category:** Advanced Aerodynamic Lofting, Coordinate-Table Airfoils (Clark Y), Sheet Metal Folded Aerofoil, BlueSurf Surfacing, Synchronous Direct Editing & Drawing Shadow Analysis  
**Output Artifacts:** `Blade_sheet.psm`, `Blade_sheet_flat.dxf`, `Blade_foil_twist_taper.par`, `Blade_foil_twist_taper.stl`, `Turbine_Nacelle_Opt.par`, `Turbine_Hub_Opt.par`, `Turbine_Tower_Adv.par`, `Turbine_aerofoil_taper_twist.asm`, `Turbine_shadow_analysis.dft`  
**Units:** Metric (mm)

---

## Engineering Overview

The official Siemens **Wind Power — Advanced** engineering curriculum (KS4–5) optimizes the introductory model turbine across five advanced Solid Edge workflows:
1. **Folded Sheet-Metal Aerofoil (`Blade_sheet.psm`):** Single-curvature contour-flange aerofoil (`8 mm` root tube reference) flattened to a 1:1 card/thermoplastic cutting net (`DXF`).
2. **Apparent Wind Twist & Drag-Reducing Taper (`Blade_foil_twist_taper.par`):** Authentic **Clark Y** coordinate-table aerofoil (`Clark_Y_hi_res.xlsx`, scaled `30 mm` at root and shifted `-10 mm` to 1/3 chord, tapered to `20 mm` at tip via parametric `Variables`, and twisted `15°` along the `150 mm` span) with a root pitch-index arrow and watertight `.STL` export for 3D printing or 2-sided CNC machining (`6 mm` ball-nose cutter).
3. **BlueSurf Dorsal Cowling & Synchronous Nacelle/Hub Optimization:** Converts baseline ordered nacelle and hub solids to Synchronous mode (`cad_move_to_synchronous`), stretches the rear generator bay (`cad_sync_move_faces`, `+22 mm`), tilts the aerodynamic wake roof (`cad_sync_rotate_faces`, `8°`), radiates the hub bore/collar (`cad_sync_radiate_faces`, `+4 mm`), and adds a smooth `BlueSurf` dorsal fairing (`cad_create_blue_surf`).
4. **3-Blade Spinning Rotor Assembly (`Turbine_aerofoil_taper_twist.asm`) & Shadow Analysis (`Turbine_shadow_analysis.dft`):** Assembles the 3× Clark Y twisted/tapered blades in a solver-constrained `RigidSet`, runs a `120°` kinematic rotation sweep, and generates a front-elevation Draft view for swept-area vs. blade-shadow analysis.

| Component / Artifact | Engineering Specification | Solid Edge Workflow |
| --- | --- | --- |
| `Blade_sheet.psm` | 0.5 mm card/sheet folded aerofoil, 115 mm span | Ordered `ContourFlange` + `SaveAsFlatDXFEx` |
| `Blade_foil_twist_taper.par` | **Clark Y** profile (`30 mm` root → `20 mm` tip, `15°` twist, `150 mm` span) + ball-end root + pitch index | Multi-section spline `Loft` + parametric `Variables` + `CheckBodyGeometry` + `.STL` |
| `Turbine_Nacelle_Opt.par` | `38 × 86 × 36 mm` → `+22 mm` Sync Move (`108 mm`) + `8°` Sync Rotate roof + `BlueSurf` cowling | `MoveToSynchronous` + `SyncLinearMove` + `SyncRotate` + `BlueSurf` |
| `Turbine_Hub_Opt.par` | `Ø36 mm` → `Ø44 mm` (`+4 mm` radius) upgraded rotor hub | `MoveToSynchronous` + `SyncRadiate` |
| `Turbine_shadow_analysis.dft` | Front elevation view of 3-blade rotor for swept-disc vs. blade-shadow ratio | `DraftDocument` + Front `DrawingView` |

---

## Step-by-Step Build Instructions (Human Engineer POV)

### 1. Folded Sheet-Metal Aerofoil Blade (`Blade_sheet.psm`)
1. Create a Sheet Metal document (`cad_new_sheet_metal`, thickness `0.5 mm`, bend radius `1.0 mm`).
2. Create an open folded aerofoil contour flange (`cad_add_contour_flange`, `115 mm` span) wrapping a single-curvature upper wing and flat underside around an `8 mm` root mounting tube.
3. Export the flat development (`cad_export_flat_pattern_dxf`) to `Blade_sheet_flat.dxf` for 1:1 full-scale printing and folding.

### 2. Clark Y Twisted & Tapered Aerofoil Blade (`Blade_foil_twist_taper.par`)
1. Create a new Metric Part (`cad_new_part`) and register parametric design variables (`cad_add_variable`: `RootChordMm = 30.0`, `TipChordMm = 20.0`, `BladeTwistDeg = 15.0`).
2. Using the authentic **Clark Y** airfoil coordinates from `Clark_Y_hi_res.xlsx` (scaled to chord and shifted `-1/3` chord to align the aerodynamic pitch center over the blade root), loft four closed spline sections (`cad_loft_profiles`) from root to tip:
   - Root (`Z = 12 mm`): `30.0 mm` chord, `22°` pitch.
   - Mid-inner (`Z = 58 mm`): `26.5 mm` chord, `16°` pitch.
   - Mid-outer (`Z = 105 mm`): `23.0 mm` chord, `11°` pitch.
   - Tip (`Z = 150 mm`): `20.0 mm` chord, `7°` pitch (`15°` total aerodynamic twist from root to tip).
3. Add the cylindrical blade root shank (`Ø12 × 14 mm`) and chord-aligned `2 mm` triangular pitch index arrow (`cad_extrude_polygon`).
4. Verify zero geometry faults (`cad_check_body_geometry`) and export `Blade_foil_twist_taper.stl` (`cad_export_model`) for 3D printing or 2-sided Boxford 3D GeoCAM CNC machining.

### 3. Synchronous Nacelle & Hub Optimization + BlueSurf Fairing
1. **Nacelle (`Turbine_Nacelle_Opt.par`):** Extrude the baseline `38 × 86 × 36 mm` ordered housing, convert to Synchronous (`cad_move_to_synchronous`), move the rear bulkhead `+22 mm` (`cad_sync_move_faces` → `108 mm` total length for a larger generator), tilt the top roof `8°` (`cad_sync_rotate_faces`), and add a smooth 3-section `BlueSurf` dorsal cowling (`cad_create_blue_surf`).
2. **Hub (`Turbine_Hub_Opt.par`):** Extrude the baseline `Ø36 × 26 mm` hub, convert to Synchronous (`cad_move_to_synchronous`), and radiate the outer cylindrical face by `+4.0 mm` (`cad_sync_radiate_faces` → `Ø44.0 mm`).

### 4. Full Spinning Assembly & Shadow Analysis Drawing
1. Assemble `Turbine_Tower_Adv.par`, `Turbine_Nacelle_Opt.par`, grounded rotor shaft, `Turbine_Hub_Opt.par` (`cad_add_axial_mate` with `fixedRotate: false` + planar axial lock), and 3× `Blade_foil_twist_taper.par` at `0°`, `120°`, `240°` bound via `cad_add_rigid_set`.
2. Save `Turbine_aerofoil_taper_twist.asm`, run a `120°` solver-constrained kinematic rotation sweep (`cad_kinematic_sweep`), and capture a 1280×720 isometric render (`cad_capture_viewport`).
3. Create `Turbine_shadow_analysis.dft` (`cad_new_draft`) and place a Front orthographic view (`cad_add_drawing_views`) of `Turbine_aerofoil_taper_twist.asm` for blade-shadow vs. swept-area ratio analysis.
