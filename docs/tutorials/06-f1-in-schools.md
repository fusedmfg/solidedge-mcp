# Tutorial 06 — F1 in Schools CO₂ Racecar

**Category:** Intermediate Multi-Part Aerodynamic Modeling, Lofting, Mirroring, Library Assembly & Synchronous Styling  
**Output Artifacts:** `Car_Body.par`, `Front_Wing.par`, `Rear_Wing.par`, `Axle.par`, `Wheel.par`, `Bearing.par`, `Wheel_Spacer.par`, `CO2_Cartridge.par`, `Eye_Screw.par`, `My_F1_Car_Assembly.asm`  
**Units:** ISO Metric (mm)

---

## Engineering Overview

An F1 in Schools regulation CO₂-powered miniature racecar carved within the **65 × 223 × 50 mm** balsa blank envelope while enclosing the **40 × 54 × 8 mm** Virtual Cargo exclusion zone. The 5-part workflow builds the lofted car body with rear CO₂ cartridge bore and tether slot, polyurethane front and rear wings with mirrored endplates, complete wheel/bearing/spacer/axle/cartridge/eye-screw hardware assembly, and finishes with **Synchronous direct face styling** (angled nose taper, wheel-well clearance rotations, and nose length trim).

| Component | Qty | Material / Finish | Key Dimensions (mm) |
| --- | --- | --- | --- |
| `Car_Body.par` | 1 | Balsa / Racing Red + Dark Cockpit | 211 × 64 × 48 overall (trimmed −12 mm in Sync), Ø32 × 70 mm CO₂ housing, Ø19 × 52 mm bore, lofted cockpit fairing, 100 mm wheelbase Ø5 mm axle bores |
| `Front_Wing.par` | 1 | Polyurethane / Red + Black (dull) endplates | 80 mm span × 20 mm height, 40° airfoil (3 mm thick), mirrored 3 mm endplates, tether slot & keyed mount |
| `Rear_Wing.par` | 1 | Polyurethane / Red + Black (dull) endplates | 80 mm span, R70 mm × 25° curved airfoil (3 mm thick), 20 mm center pylon, mirrored 3 mm endplates |
| `Axle.par` | 2 | Steel | Ø5.0 × 80.0 mm shaft with end rounds |
| `Wheel.par` | 4 | Polymer / Black Tire + Alloy Rim | Ø26.0 × 16.0 mm with Ø12.5 mm bearing recess |
| `Bearing.par` | 4 | Steel | Ø12.5 OD × Ø5.0 ID × 5.0 mm wide |
| `Wheel_Spacer.par` | 4 | Polymer | Ø6.5 OD × Ø5.0 ID × 2.5 mm wide |
| `CO2_Cartridge.par` | 1 | Chrome / Steel | Ø18.6 × 64.0 mm revolved canister with hemispherical nose |
| `Eye_Screw.par` | 2 | Brass / Steel | 5.65 × 8.2 × 0.9 mm tether-line guide screws (150 mm spacing) |

---

## Step-by-Step Build Instructions (Human Engineer POV)

### 1. Car Body (`Car_Body.par` — Script 01)
1. Start a new ISO Metric Part (`cad_new_part`) sized inside the **65 × 223 × 50 mm** F1 blank.
2. On the Right (YZ) profile plane, sketch the aerodynamic side profile starting from a Ø10 mm nose circle (12 mm above bottom) with tangent angled upper/lower nose lines and rear chassis contour, and extrude **symmetrically 64 mm** wide (`cad_extrude_polygon`).
3. On the rear end face, extrude the **Ø32 mm** CO₂ cartridge housing **70 mm** forward into the body (`cad_extrude_cylinder`).
4. Cut the **Ø19 mm × 52 mm deep** CO₂ cartridge bore into the rear housing (`cad_create_hole`) and cut the **bottom tether-line guide slot** through the underside (`cad_extrude_box`, `isCutout: true`).
5. Create a **lofted aerodynamic cockpit fairing** (`cad_loft_profiles`) tapering smoothly forward from the Ø32 mm cartridge housing toward the nose.
6. Cut symmetrical rear and front **wheel-well cutouts** (100 mm spacing) along both sides (`cad_extrude_box`, `isCutout: true` + `cad_mirror_features`).
7. Drill two **Ø5.0 mm through axle bores** (`cad_create_hole`, horizontally aligned, 100 mm wheelbase, clearing Ø26 mm wheels).
8. Apply selective rounds (3 mm cockpit, 2 mm fuel-tank corners, 1 mm wheel wells) (`cad_fillet_edges`), verify the **40 × 54 × 8 mm Virtual Cargo** fits cleanly inside, paint the body and cockpit (`cad_set_face_style`), and save as `Car_Body.par`.

### 2. Front Wing (`Front_Wing.par` — Script 02)
1. Create a new Polyurethane part (`cad_new_part`, `cad_set_material`).
2. On the Right (YZ) plane, sketch the **40° angled airfoil** (3 mm thick, 20 mm vertical height) and extrude **symmetrically 80 mm** wide (`cad_extrude_polygon`).
3. On the outer end face (`X = +40 mm`), extrude a **3 mm thick aerodynamic endplate** inward with 1 mm acute and 5 mm obtuse rounds, then **mirror** it across the YZ center plane (`cad_mirror_features`) and paint both endplates `Black (dull)`.
4. Cut the bottom tether-line slot clearance and add the center mounting key tab (10 mm) with 0.5 mm chamfer (`cad_chamfer_edges`). Save as `Front_Wing.par`.

### 3. Rear Wing (`Rear_Wing.par` — Script 03)
1. Create a new Polyurethane part (`cad_new_part`, `cad_set_material`).
2. On the Right (YZ) plane, sketch the **R70 mm × 25° curved airfoil** (3 mm thick) and extrude **symmetrically 80 mm** wide (`cad_extrude_polygon`).
3. Add the **20 mm wide symmetric center mounting pylon** connecting down to the rear cartridge housing, plus **3 mm endplates** mirrored across the YZ center plane (`cad_mirror_features`) and painted `Black (dull)`.
4. Apply 0.5 mm chamfers and 2 mm rounds, and save as `Rear_Wing.par`.

### 4. Library Hardware (`Axle`, `Wheel`, `Bearing`, `Wheel_Spacer`, `CO2_Cartridge`, `Eye_Screw`)
1. **`Axle.par`:** Ø5.0 × 80.0 mm cylinder (`cad_extrude_cylinder`) with 0.4 mm end rounds.
2. **`Wheel.par`:** Ø26.0 × 16.0 mm wheel (`cad_extrude_cylinder`) with recessed outer/inner rim pockets and Ø12.5 mm bearing bore (`cad_create_hole`), painted matte black rubber with silver rim.
3. **`Bearing.par`:** Ø12.5 OD / Ø5.0 ID × 5.0 mm ring (`cad_extrude_sketch`).
4. **`Wheel_Spacer.par`:** Ø6.5 OD / Ø5.0 ID × 2.5 mm ring (`cad_extrude_sketch`).
5. **`CO2_Cartridge.par`:** Ø18.6 × 64.0 mm revolved canister (`cad_revolve_profile`) with hemispherical nose and crimped neck, chrome finish.
6. **`Eye_Screw.par`:** Small ring-and-shank tether guide (5.65 × 8.2 × 0.9 mm).

### 5. Complete Assembly (`My_F1_Car_Assembly.asm` — Script 04)
1. Create a new assembly (`cad_new_assembly`) and place `Car_Body.par` grounded at the origin.
2. Place `Front_Wing.par` and `Rear_Wing.par` mated to the nose and rear pylon mounts (`cad_add_planar_face_mate`).
3. Place 2× `Axle.par`, **axially aligning** each to the front/rear Ø5 mm axle bores (`cad_add_axial_mate`) and centering symmetrically across the body (`cad_add_center_plane_mate`).
4. Place 4× `Wheel_Spacer.par`, 4× `Bearing.par`, and 4× `Wheel.par` axially aligned to the axles (`cad_add_axial_mate`) and mated outboard of the chassis (`cad_add_planar_face_mate`).
5. Place `CO2_Cartridge.par` axially aligned into the Ø19 mm rear bore (`cad_add_axial_mate`).
6. Place 2× `Eye_Screw.par` along the bottom tether slot spaced **150 mm** apart.

### 6. Synchronous Aerodynamic Styling (`05-Style with Sync`)
1. Open `Car_Body.par`, convert to Synchronous mode (`cad_move_to_synchronous`), and apply synchronous styling edits:
   - Rotate the lateral nose faces inward (`cad_sync_rotate_faces`, −15° to −30° taper) for aerodynamic profiling.
   - Shorten the front nose length by **12.0 mm** (`cad_sync_move_faces`) to tighten overall length inside the 223 mm regulation limit.
2. Verify geometry change, zero Parasolid faults, re-open `My_F1_Car_Assembly.asm`, verify wheel spin (`cad_kinematic_sweep`) and capture a 1280×720 isometric showcase render.
