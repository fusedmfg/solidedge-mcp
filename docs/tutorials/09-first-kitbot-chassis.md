# Tutorial 09 — FIRST KitBot Chassis Assembly (AndyMark AM14U4 6-Wheel Tank Drive & Dual-CIM ToughBox Mini)

**Category:** Intermediate Multi-Subassembly Robotics Drivetrain, 2-Stage Spur Gearbox Kinematics & Belt Drive  
**Output Artifacts:** `End_Plate_Long.par`, `Outside_Plate.par`, `Inside_Plate.par`, `Churro_3375.par`, `Churro_18250.par`, `TM_Housing.par`, `CIM_Motor.par`, `Gear_14T.par`, `Gear_50T.par`, `Gear_16T.par`, `Gear_48T.par`, `TB_Output_Shaft.par`, `Gearbox.asm`, `Wheel_6in.par`, `HTD_Pulley_42T.par`, `Outside_Wheel.asm`, `Inside_Wheel.asm`, `Belt_800_5M_15.par`, `Frame_Half.asm`, `KitBot_Chassis.asm`  
**Units:** ANSI Inch (modeled in exact mm equivalents)

---

## Engineering Overview

The official FIRST Robotics Competition (FRC) **AndyMark AM14U4 6-Wheel Belt-Driven Tank Drive Chassis** built across 5 structured assembly lessons: (1) Frame Half, (2) Dual-CIM ToughBox Mini 2-stage gearbox (`14:50` + `16:48` = `10.71:1` reduction), (3) 6-inch Outside & Inside HTD Pulley Wheels, (4) Drivetrain with 4× `800-5M-15` timing belts, and (5) Full mirrored `KitBot Chassis.asm`.

| Component / Subassembly | Qty | Key Dimensions (mm / in) | Engineering Role |
| --- | --- | --- | --- |
| `End_Plate_Long.par` (`am-3920`) | 2 | 685.8 × 54.0 × 84.6 mm (27.0" × 2.125" × 3.33") | 6061/1060 Aluminum flanged end rail joining left and right drive halves |
| `Outside_Plate.par` (`am-3921`) | 2 | 812.8 × 22.2 × 77.7 mm (32.0" × 0.875" × 3.06") | Flanged outer side rail with 6-wheel bearing & churro pattern |
| `Inside_Plate.par` (`am-3922`) | 2 | 812.8 × 38.1 × 116.3 mm (32.0" × 1.50" × 4.58") | Tall inner side rail mounting the ToughBox Mini gearbox and inner wheel bearings |
| `Churro_3375.par` / `Churro_18250.par` | 12 + 2 | Ø12.7 mm (0.5") hex × 85.7 mm / 463.6 mm | Extruded aluminum hex standoffs stiffening the drive rails and center frame |
| `Gearbox.asm` (ToughBox Mini) | 2 | `TM_Housing` 139.9×118.4×41.5, 2× `CIM` Ø64×154.9, **14T:50T** + **16T:48T** 20DP spur gears, Ø12.7×142.3 hex output shaft | Dual-CIM 2-stage reduction gearbox (`10.71:1`) driving each side's center wheel |
| `Outside_Wheel.asm` / `Inside_Wheel.asm` | 4 + 2 | Ø152.4 mm (6.0") × 25.4 mm tread, Ø132.1 mm hub, **42T HTD** Ø74.2 mm pulleys (1× outside, 2× mirrored inside) | 6-wheel center-drop tank drive wheels driven by twin 15 mm HTD timing belts |
| `Belt_800_5M_15.par` | 4 | 368.2 × 15.0 × 73.1 mm (800 mm pitch length, 5M profile) | Continuous HTD timing belts linking center `Inside_Wheel` pulleys to front & rear `Outside_Wheel` pulleys |

---

## Step-by-Step Build Instructions (Human Engineer POV)

### 1. Frame Structural Components (`Frame_Half.asm`)
1. Model `End_Plate_Long.par` (685.8×54.0×84.6 mm flanged C-channel with lightening slots and bolt patterns), `Outside_Plate.par` (812.8×22.2×77.7 mm with 3 wheel axle bores and churro holes), and `Inside_Plate.par` (812.8×38.1×116.3 mm with ToughBox Mini mount pattern).
2. Model the 12.7 mm hex `Churro_3375.par` (85.7 mm) and `Churro_18250.par` (463.6 mm) aluminum standoffs (`cad_extrude_polygon`, 6-sided).
3. In `Frame_Half.asm`, ground `End_Plate_Long.par`, mate `Inside_Plate.par` and `Outside_Plate.par` with planar and axial mates (`cad_add_planar_face_mate`, `cad_add_axial_mate`), and install the six `3.375in` churro standoffs plus the `18.250in` center cross-churro.

### 2. Dual-CIM ToughBox Mini 2-Stage Gearbox (`Gearbox.asm`)
1. Model `TM_Housing.par` (139.9×118.4×41.5 mm machined aluminum gearbox plate) and `CIM_Motor.par` (Ø64×154.9 mm brushed DC motor with Ø8 mm shaft).
2. Generate the meshing involute spur gears (`cad_create_gear`):
   - **Reference ToughBox Mini Ratios:** Stage 1 (`14T:50T`) + Stage 2 (`16T:48T`, `1:3`, combined `10.71:1`).
   - **Live MCP Kinematic Stage (undercut-free `Z >= 17`):** 18T steel pinion (`m = 1.5 mm`, 12.7 mm face) meshing with 54T bronze gear (`m = 1.5 mm`, 10.2 mm face, center distance `54.0 mm`, half-tooth phase clocked `180°/54`, `0.10 mm` DIN 3967 backlash — exact **1:3** Stage 2 reduction).
3. Assemble `Gearbox.asm` with `TM_Housing` grounded, two `CIM_Motor` units bolted to the rear face, axial mates (`FixedRotate: false`) on the input/cluster/output shafts, and **gear mates** (`cad_add_gear_mate`, ratios `14:50` and `16:48`).
4. Run a **solver-driven kinematic sweep** (`cad_kinematic_sweep`) rotating the drive pinion and verifying synchronized counter-rotation and zero tooth interference (`cad_check_interference`).

### 3. 6-Inch HTD Pulley Wheels (`Outside_Wheel.asm` & `Inside_Wheel.asm`)
1. Model `Wheel_6in.par` (Ø132.1×34.9 mm ribbed wheel core + Ø152.4×25.4 mm dark rubber tread) and `HTD_Pulley_42T.par` (Ø74.2×26 mm paired 42-tooth HTD pulley).
2. **`Outside_Wheel.asm`:** Mate one `HTD_Pulley_42T` coaxially to `Wheel_6in` (single-pulley outer wheel).
3. **`Inside_Wheel.asm`:** Mate two `HTD_Pulley_42T` occurrences symmetrically on opposite sides of `Wheel_6in` (dual-pulley center drive wheel) with the `500EX Hex Hub`.

### 4. Drivetrain & Full Mirrored Chassis (`KitBot_Chassis.asm`)
1. Mount `Gearbox.asm` onto the inside face of `Inside_Plate.par` with the hex output shaft aligned to the center wheel bore.
2. Mount `Inside_Wheel.asm` at the center axle (`X = 0`) and two `Outside_Wheel.asm` units at front and rear axles (`X = ±285 mm`) between `Inside_Plate` and `Outside_Plate`.
3. Install two `Belt_800_5M_15.par` timing belts (`368.2×15×73.1 mm` obround loops) linking the center `Inside_Wheel` dual pulleys to the front and rear `Outside_Wheel` pulleys.
4. In `KitBot_Chassis.asm`, assemble two mirrored `Frame_Half` + drivetrain sides joined by the front and rear `End_Plate_Long` rails and `18.250in` cross-churros, verify zero interference, and capture an isometric 1280×720 render (`cad_capture_viewport`).
