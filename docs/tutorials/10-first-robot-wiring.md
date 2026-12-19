# Tutorial 10 — Introduction to Wiring Your FIRST Robot (Team 3339 BumbleB Electrical Routing)

**Category:** Intermediate Electrical Wire Routing, Physical Conductors, Cut-List Reporting, Configurations & 3D PMI Callouts  
**Output Artifacts:** `Robot_Assembly_With_Wires.asm`, `Control_Board_Deck.par`, `PDP.par`, `Motor_Controller.par`, `Connector_Stack.par`, `Arm_Motor.par`, `Elevator_Motor.par`, `Drive_Motor.par`, `Zip_Tie_5mm.par`  
**Units:** Metric (mm)

---

## Engineering Overview

Based on the official Siemens FIRST Robotics Competition (FRC) electrical routing tutorial featuring **Team 3339 BumbleB's 2019 robot**, this workflow routes color-coded 12-gauge stranded copper conductors between motor controllers, connector stacks, drive/elevator/arm motors, and cable zip ties, validates bend radius, assigns elevator-travel added cut length (`+500.0 mm`), generates a harness cut-list report, organizes assembly display configurations (`Wiring`, `Left Side Wiring`, `Right Side Wiring`), and documents wire IDs with 3D PMI callouts and model views.

| Subsystem / Conductor Group | Wire Spec & Color | Key Details |
| --- | --- | --- |
| Motor Controllers (`MC-9`, `MC-10`) → Connectors | 12-AWG Stranded Copper **White** (`Neg`) & **Green** (`Pos`), Ø3.2 mm | `Wire-MC-9 Neg`, `Wire-MC-10 Neg`, `Wire-MC-9 Pos`, `Wire-MC-10 Pos` |
| Arm & Left Elevator Motors → Connectors | 12-AWG Stranded Copper **Red** (`Pos`) & **Black** (`Neg`), Ø3.2 mm | `Arm Motor Pos/Neg` (**+500.0 mm** added length for vertical lift travel), `Left Front/Rear Elevator Motor Pos/Neg` |
| Left Drive Motors (Upper, Middle, Lower) → Connectors | 12-AWG Stranded Copper **Red** (`Pos`) & **Black** (`Neg`), Ø3.2 mm | Routed cleanly through `Left Motors Bundle` + `5mm Zip-Tie.par` clearing the Upper Drive Motor |
| Ball Retrieval Motor → Lower Connector | 12-AWG Stranded Copper **Red** (`Pos`) & **Black** (`Neg`), Ø3.2 mm | Routed through 4× `5mm Zip-Tie.par` clips and split into `Left Motors Bundle` |
| Harness Documentation & Display States | Assembly Configurations + 3D PMI | `Wiring` / `Left Side Wiring` / `Right Side Wiring` configs, Connections cut-list report, `Left Side Motors` PMI Model View |

---

## Step-by-Step Build Instructions (Human Engineer POV)

### 1. Assembly Setup & Routing Configuration
1. Assemble the robot electrical deck (`Control_Board_Deck.par`), Power Distribution Panel (`PDP.par`), Motor Controllers (`MC-9`, `MC-10`), Connector Stack, Arm Motor (`BumbleB0227`), Left Elevator Motors, 3× Left Drive Motors, Ball Retrieval Motor, and `5mm Zip-Tie` cable clips.
2. Save the assembly (`cad_save_document`) — Solid Edge requires a saved `.asm` before creating 3D electrical paths (`AssemblyDocument.Paths.Add`).
3. Create display configurations (`cad_manage_assembly_configuration`) to isolate the electrical harness from structural plates (`Routing`, `Wiring`, `Left Side Wiring`, `Right Side Wiring`).

### 2. Route Motor Controller Wires (Videos 1–2)
1. Route 4× 12-gauge stranded copper conductors from `MC-9` and `MC-10` terminals to the connector stack using `cad_add_wire_harness_conductor`:
   - `Wire-MC-9 Neg` & `Wire-MC-10 Neg` — White (`RGB 0.94, 0.94, 0.96`), Ø3.2 mm, `createPhysicalConductor: true`.
   - `Wire-MC-9 Pos` & `Wire-MC-10 Pos` — Green (`RGB 0.12, 0.70, 0.24`), Ø3.2 mm, `createPhysicalConductor: true`.
2. Route 12-gauge Red (`Pos`, `RGB 0.88, 0.12, 0.12`) and Black (`Neg`, `RGB 0.12, 0.12, 0.14`) conductors from the `Arm Motor`, `Left Front/Rear Elevator Motors`, and `Left Upper/Middle/Lower Drive Motors` to the connector stack.

### 3. Bundle Routing, Zip-Tie Clips & Bend Radius Refinement (Videos 3–6)
1. Guide the motor conductors through the `5mm Zip-Tie` clip centers and shared trunk bundle waypoints (`Left Motors Bundle`) so wires clear the Upper Drive Motor housing and maintain smooth bend radii without kinks.
2. Route `Ball Retrieval Motor Pos` (Red) and `Ball Retrieval Motor Neg` (Black) through the 4× `5mm Zip-Tie` clips on the ball-retrieval arm and merge into the shared trunk corridor toward the lower connector.

### 4. Vertical-Lift Added Length, Harness Cut-List & 3D PMI Views (Videos 7–8)
1. Because the `Arm Motor` travels vertically with the elevator lift mechanism, override default adders (`UseGlobalAdders = false`) and add **`+500.0 mm`** pure added length (`addedLengthMm: 500.0`) on `Arm Motor Pos` and `Arm Motor Neg` so `CutLength = TrueLength + 500.0 mm`.
2. Query the full harness cut list via `cad_list_wire_harness` and verify every conductor's `Name`, `Description`, `OuterDiameterMm`, `TrueLengthMm`, and `CutLengthMm` (confirming `Arm Motor` wires include the `+500.0 mm` adder).
3. Save the `Wiring` and `Left Side Wiring` assembly configurations (`cad_manage_assembly_configuration`), attach 3D PMI wire callouts (`cad_add_pmi_callout`), capture the `Left Side Motors` PMI model view (`cad_create_pmi_model_view`), and render a 1280×720 isometric view (`cad_capture_viewport`).
