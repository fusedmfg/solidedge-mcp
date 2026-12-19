# Tutorial 11 — VEX Robot Claw (Linkage Part Modeling & 4-Bar Geared Gripper Assembly)

**Category:** Advanced Parametric Part Modeling, Mirrored Lightening Pockets, 4-Bar Parallel Linkage Kinematics, 1:1 Counter-Rotating Gear Mate & Ranged Motion Limits  
**Output Artifacts:** `CLAW_LINKAGE.par`, `VEX_Bracket.par`, `VEX_Motor_393.par`, `CLAW_GEAR_LINKAGE.par`, `FLAT_CLAMP_JAW.par`, `CLAW_PIN_LONG.par`, `CLAW_SNAP.par`, `LONG_PIN_ASSEMBLY.asm`, `Claw_Assembly.asm`  
**Units:** Metric (mm)

---

## Engineering Overview

The official two-part Siemens Solid Edge **VEX Robot Claw** tutorial:
- **Part 1 (`CLAW_LINKAGE.par`):** Models the 50 mm center-to-center high-impact red ABS parallel linkage bar with a stepped Ø9.0 × 12.5 mm end boss, five Ø4.25 mm through-holes (`X = -25, -12, 0, +12, +25 mm`), and 4.0 mm blind lightening pockets mirrored symmetrically across the Top (`XY`) reference plane.
- **Part 2 (`Claw_Assembly.asm`):** Assembles the twin-plate aluminum gripper bracket, VEX 2-Wire Motor 393, two meshing counter-rotating gear linkages (`1:1` gear mate, `12:36` motor pinion reduction), two `CLAW_LINKAGE.par` parallel bars, two serrated `FLAT_CLAMP_JAW.par` fingers, and four `LONG_PIN_ASSEMBLY.asm` (`CLAW-PIN-LONG` + `CLAW-SNAP` C-clip) pivot pins, then drives the coupled jaws within their mechanical travel range.

| Component / Subassembly | Qty | Key Dimensions (mm) | Material / Appearance |
| --- | --- | --- | --- |
| `CLAW_LINKAGE.par` | 2 | 50 mm C-to-C obround (`59 × 9 × 9.5 mm`), Ø9 × 12.5 mm stepped boss, 5× Ø4.25 mm holes, 4 mm mirrored pockets | `ABS Plastic, high impact` (VEX Red) |
| `VEX_Bracket.par` (Top & Bottom Plates) | 2 | Machined twin aluminum gripper plates with motor mount & pivot bores | `Aluminum, 6061-T6` (Brushed Silver) |
| `VEX_Motor_393.par` | 1 | VEX 2-Wire Motor 393 housing (green/black) driving 12T input pinion | Polymer / Steel (VEX Green & Black) |
| `CLAW_GEAR_LINKAGE.par` | 2 | Meshing involute spur gear sectors (`1:1` counter-rotating) with integral 50 mm linkage arm | `ABS Plastic, high impact` (VEX Red) |
| `FLAT_CLAMP_JAW.par` | 2 | Serrated gripping jaw with rear linkage clevis slot and dual Ø4.25 mm pivot bores | `ABS Plastic, high impact` (VEX Red) |
| `LONG_PIN_ASSEMBLY.asm` | 4 | `CLAW_PIN_LONG.par` (Ø4.2 mm shank + domed head + snap groove) + `CLAW_SNAP.par` C-clip | `Stainless Steel, 316` / Black Polymer |

---

## Step-by-Step Build Instructions (Human Engineer POV)

### Part 1 — Model `CLAW_LINKAGE.par`
1. Create a new Metric Part (`cad_new_part`).
2. **Base Obround Bar:** On Top (`XY`), extrude a 50 mm center-to-center obround slot (`X = -25..+25 mm`, width `9.0 mm`, end radius `4.5 mm`) symmetrically `9.5 mm` (`Z = -4.75..+4.75 mm`) using `cad_extrude_slot`.
3. **Stepped End Boss:** On Top (`XY`), extrude a Ø9.0 mm cylinder concentric with the right end (`X = +25 mm`) symmetrically `12.5 mm` (`Z = -6.25..+6.25 mm`) using `cad_extrude_cylinder`, creating a `1.5 mm` step on top and bottom.
4. **Five Pivot Through-Holes:** Cut five `Ø4.25 mm` through-holes on centerline at `X = -25, -12, 0, +12, +25 mm` (`cad_extrude_cylinder`, `isCutout: true`).
5. **Mirrored Lightening Pockets:** Cut blind lightening pockets `4.0 mm` deep into the top face (`Z = +4.75` down to `+0.75 mm`) leaving `1.5 mm` perimeter walls and `1.5 mm` bosses around the holes, then mirror the pocket cutouts across the Top (`XY`) reference plane (`cad_mirror_features`) onto the bottom face.
6. **Material & Save:** Assign `ABS Plastic, high impact` (`cad_set_material`), apply VEX Red face style (`cad_set_face_style`), and save as `CLAW_LINKAGE.par`.

### Part 2 — Assemble & Articulate `Claw_Assembly.asm`
1. **Pin Subassembly (`LONG_PIN_ASSEMBLY.asm`):** Model `CLAW_PIN_LONG.par` (domed head + Ø4.2 mm pin + bottom retention groove) and `CLAW_SNAP.par` (C-clip), mate coaxially + planar in `LONG_PIN_ASSEMBLY.asm`, and save.
2. **Gripper Frame & Motor:** Ground the lower and upper `VEX_Bracket.par` plates spaced apart by pivot pins, and mount `VEX_Motor_393.par` on the top plate.
3. **Meshing Gear Linkages:** Place left and right `CLAW_GEAR_LINKAGE.par` parts (phase-clocked by `180° / Z` with `0.10 mm` DIN 3967 backlash for zero tooth overlap), add coaxial mates (`cad_add_axial_mate`, `fixedRotate: false`, `ungroundSecond: true`) to their bracket pivot pins, planar-mate to the lower bracket (`cad_add_planar_face_mate`), and add a **`1:1` counter-rotating Gear Mate** (`cad_add_gear_mate`, `flip: true`, `unlockAxialRotation: true`).
4. **Parallel Linkages, Serrated Jaws & Pin Subassemblies:** Mate two `CLAW_LINKAGE.par` bars to the outer bracket pins, mate left and right serrated `FLAT_CLAMP_JAW.par` fingers to the linkage pairs, and install 4× `LONG_PIN_ASSEMBLY.asm` pivot pins.
5. **Mechanical Travel Limits & Coupled Kinematic Verification:**
   - Add a ranged angular motion limit (`cad_add_angular_mate` + `cad_set_assembly_relation_range`, `0°..28°`) on the left gear linkage (modeling the tutorial's `Linkage Travel Path` jaw limit).
   - Verify **0 interference** between the meshing gear linkages at rest (`cad_check_interference`).
   - Drive the left gear linkage through its opening stroke, verifying synchronized `1:1` counter-rotation of the right gear linkage with **0 tooth interference**, re-engage the `[0°, 28°]` mechanical range limit, and capture a 1280×720 isometric render (`cad_capture_viewport`).
