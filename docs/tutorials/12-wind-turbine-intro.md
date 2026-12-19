# Tutorial 12 — Wind Power: An Introduction (Tube Sheet-Metal Blade, Solid Aerofoil Blade, STL 3D Printing & 3-Blade Model Turbine)

**Category:** Advanced Renewable Energy Curriculum, Sheet Metal Flat-Pattern Templates, Solid Aerofoil Modeling, 3D Printing STL Verification & Spinning Rotor Assembly  
**Output Artifacts:** `Blade_root.par`, `Blade_tube.psm`, `Blade_tube_flat.dxf`, `Blade_tube_drawing.dft`, `Blade_foil_parallel.par`, `Blade_foil_parallel.stl`, `Split_Hub.par`, `Spinner_Cone.par`, `Spindle_M6.par`, `Gear_38T.par`, `Gear_13T.par`, `Turbine_Nacelle.par`, `Turbine_Tower.par`, `Turbine_full.asm`  
**Units:** Metric (mm)

---

## Engineering Overview

The official 9-session Siemens **Wind Power — An Introduction** curriculum (KS3 STEM horizontal-axis model wind turbine, `150 mm` blade radius, Betz limit `Cp_max = 0.593`, pitch testing `10°–70°` with `Angle_gauge.par` baseline `30°`):
- **Session 7 (`Blade_tube.psm`):** Sheet-metal curved blade cut from Ø15 mm plastic plumbing pipe (`1 mm` wall, `115 mm` span), flattened to a 1:1 cutting template (`DXF` + `1:1` Draft drawing).
- **Session 8 (`Blade_foil_parallel.par`):** One-piece 3D-printable solid aerofoil blade built on the captive ball-end safety root (`Blade_root.par`), `30 mm` chord extruded `115 mm`, `2 mm` triangular chord pitch-angle indicator, `25 mm` tapered root blend (`7°`), and root fillets.
- **Session 9 (Blade Manufacture):** Watertight body check (`0` faults) and binary `.STL` export (`0.001 mm` tolerance) ready for FDM 3D printing.
- **Complete Model Turbine (`Turbine_full.asm`):** Split 2-piece hub clamped by an M6 threaded steel spindle, aerodynamic nose spinner, 3× `Blade_foil_parallel.par` at `120°` spacing, 38T:13T (`1:2.92` hunting-tooth ratio) spur gear generator drive, nacelle, and tower with a solver-constrained `120°` spinning rotor sweep.

| Component | Key Dimensions (mm) | Manufacturing / Role |
| --- | --- | --- |
| `Blade_tube.psm` | 115 mm span, 1 mm wall, curved contour flange | Sheet Metal flattened via `cad_export_flat_pattern_dxf` + 1:1 Draft template |
| `Blade_foil_parallel.par` | Ball-end root + 30 mm chord aerofoil × 115 mm span + 2 mm pitch index + 25 mm root blend | One-piece FDM 3D-printed blade (`0` faults, exported to `.stl`) |
| `Split_Hub.par` & `Spinner_Cone.par` | Ø38 mm captive-ball split hub + Ø38 × 45 mm revolved nose fairing | Captures blade ball roots safely under centrifugal load; clamped by M6 spindle |
| `Gear_38T.par` / `Gear_13T.par` | `38T : 13T` (`1:2.92` odd/hunting-tooth step-up ratio) | Drives DC generator below hub while distributing tooth wear evenly |
| `Turbine_full.asm` | 3-blade rotor (`R ≈ 150 mm`), M6 spindle, nacelle & tower | Solver-constrained `RigidSet` spinning rotor (`120°` periodic kinematic sweep) |

---

## Step-by-Step Build Instructions (Human Engineer POV)

### 1. Sheet-Metal Tube Blade & 1:1 Flat-Pattern Template (Session 7)
1. Create a Sheet Metal part (`cad_new_sheet_metal`) with `1.0 mm` material thickness (`cad_set_sheet_metal_globals`).
2. Extrude the curved tube blade profile (`115 mm` span) via `cad_add_contour_flange` (Ordered mode).
3. Export the flat development (`cad_export_flat_pattern_dxf`) to `Blade_tube_flat.dxf` and create a 1:1 scale Draft drawing (`cad_new_draft`, `cad_add_drawing_views` with `scale: 1.0`) for printing the pipe cutting template.

### 2. One-Piece Solid Aerofoil Blade & STL Export (Sessions 8–9)
1. Create a new Metric Part (`cad_new_part`) for `Blade_foil_parallel.par`.
2. **Captive Ball-End Root (`Blade_root.par`):** Revolve the Ø10 mm safety ball end + Ø8 mm shank (`Z = 0..18 mm`) so the blade locks safely inside the split hub (`cad_revolve_profile`).
3. **Parallel Aerofoil Wing (`30 mm` chord × `115 mm` span):** Extrude a closed smooth aerofoil spline (`30 mm` chord centered on the root axis) `115 mm` away from the root (`cad_extrude_spline`, `Z = 18..133 mm`).
4. **Pitch Angle Indicator:** Extrude the `2 mm` triangular chord-aligned pitch index arrow at the blade root (`cad_extrude_polygon`, `Z = 18..20 mm`) for sighting against `Angle_gauge.par`.
5. **Root Stress-Relief Blend:** Add a `25 mm` tapered transition (`cad_loft_profiles` / `cad_extrude_cylinder` + `cad_fillet_edges`) blending the aerofoil underside smoothly into the cylindrical root shank.
6. **3D Printing Readiness:** Run `cad_check_body_geometry` (assert `PrimaryFaultCount == 0`) and export watertight binary `.STL` via `cad_export_model` (`Blade_foil_parallel.stl`).

### 3. Split Hub, Spinner, Nacelle, Tower & Spinning 3-Blade Assembly
1. Revolve `Spinner_Cone.par` (`cad_revolve_profile`) with rear hub flange and Ø6.2 mm M6 spindle bore.
2. Model `Spindle_M6.par` (Ø6 mm × 48 mm stainless shaft), `Turbine_Nacelle.par` (generator housing + yaw collar), and `Turbine_Tower.par` (tapered tubular mast + bolted base flange with 6× circular-patterned anchor holes).
3. In `Turbine_full.asm`, assemble tower, nacelle, grounded M6 spindle, spinner/hub (`cad_add_axial_mate` with `fixedRotate: false` + planar axial lock), and 3× `Blade_foil_parallel.par` at `0°`, `120°`, `240°` bound to the hub via `cad_add_rigid_set`.
4. Drive a solver-constrained `120°` rotation sweep (`cad_kinematic_sweep`) verifying full 3-blade rotor rotation and capture a 1280×720 isometric render (`cad_capture_viewport`).
