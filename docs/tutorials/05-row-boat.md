# Tutorial 05 — Mechanical Row Boat Automaton

**Category:** Intermediate Slider-Crank Linkage Mechanism, Thin-Wall Hull & Multi-Part Kinematic Assembly  
**Output Artifacts:** `FrameBase.par`, `CrankS.par`, `Slide1.par`, `ConnectingRod.par`, `Leg.par`, `Thigh.par`, `ThighMirror.par`, `Body.par`, `Arm.par`, `Boat3.par`, `OarLock.par`, `Oar.par`, `Rowboat.asm`  
**Units:** ISO Metric (mm)

---

## Engineering Overview

A 3D-printable mechanical rowing automaton driven by a four-bar **slider-crank linkage** nested inside a thin-walled double-arc boat hull. Turning the drive crank (`CrankS`) reciprocates the sliding seat (`Slide1`) along the slotted backbone (`FrameBase`), flexing the articulated rower (`Leg`, `Thigh`, `ThighMirror`, `Body`, `Arm`) and sweeping twin oars (`Oar`) pivoted in gunwale oarlocks (`OarLock`).

| Component | Qty | Key Dimensions (mm) | Engineering Role |
| --- | --- | --- | --- |
| `FrameBase.par` | 1 | 76.75 × 13.0 × 5.0 | Grounded backbone frame with extended slider guide slot, crank journal bore, and twin ankle pivot posts |
| `CrankS.par` | 1 | Ø17.4 wheel × 9.44 overall | Rotating drive crank with central shaft and eccentric crank pin (`R = 4.5 mm` throw) |
| `Slide1.par` | 1 | 15.23 × 13.0 × 5.0 | Sliding seat carriage with guide boss, connecting-rod pin, twin hip pins, and torso pivot cylinder |
| `ConnectingRod.par` | 1 | 30.27 × 9.2 × 5.0 | Links eccentric crank pin to slider pin; lightening cutouts and 0.5 mm rounds |
| `Leg.par` | 2 | 18.56 × 1.6 × 9.48 | Lower leg links connecting `FrameBase` ankle posts to `Thigh` knee joints |
| `Thigh.par` / `ThighMirror.par` | 1 + 1 | 18.0 × 4.4 × 5.0 | Mirrored upper leg links connecting `Slide1` hip pins to `Leg` knee joints (0.2 mm face clearance) |
| `Body.par` | 1 | 8.0 × 9.6 × 34.5 | Rower torso and revolved head pivoted on `Slide1` |
| `Arm.par` | 1 | 17.13 × 14.2 × 10.52 | Twin outstretched rower arms pivoted to `Body` shoulders and driving both oars |
| `Boat3.par` | 1 | 150.0 × 25.14 × 13.28 | Double-arc hull (`R = 230 mm` sides, 12 mm depth, 10 mm keel round, **0.75 mm thin-wall shell**), crank/mechanism clearance cutouts, mounting cradle & gunwale oarlock bosses |
| `OarLock.par` | 2 | 3.0 × 2.2 × 13.6 | Gunwale oarlock pivot pins mounted into `Boat3` |
| `Oar.par` | 2 | 47.0 × 5.0 × 2.0 | Rowing oars with shaft, oarlock collar, and flattened blade |

---

## Step-by-Step Build Instructions (Human Engineer POV)

### 1. Mechanism Backbone (`FrameBase.par`)
1. Start a new ISO Metric Part (`cad_new_part`).
2. Extrude the 76.75 × 13.0 × 5.0 mm backbone rail on the Top (XY) plane (`cad_extrude_box`).
3. Cut the longitudinal slider guide slot (extended by +1.8 mm left and +4.0 mm right to eliminate crank-end interference) (`cad_extrude_slot`, `isCutout: true`).
4. Cut the Ø3.2 mm crank journal bore at the stern end (`cad_create_hole`) and extrude twin Ø2.6 mm ankle pivot posts at the bow end (`cad_extrude_cylinder`).
5. Apply 0.5 mm rounds (`cad_fillet_edges`), assign material/finish, and save as `FrameBase.par`.

### 2. Drive Crank (`CrankS.par`)
1. Create a Ø17.4 × 3.0 mm crank disc (`cad_extrude_cylinder`) with a Ø3.0 mm central drive journal extending 6.4 mm downward and an eccentric Ø2.8 mm crank pin at `R = 4.5 mm` extending 4.0 mm upward.
2. Add 0.5 mm rounds and save as `CrankS.par`.

### 3. Sliding Seat Carriage (`Slide1.par`)
1. Extrude the 15.23 × 13.0 × 5.0 mm carriage body with guide runner (`cad_extrude_box`).
2. Add the connecting-rod drive pin, twin lateral hip pins, and the raised center pivot cylinder for the rower's torso (`cad_extrude_cylinder`).
3. Save as `Slide1.par`.

### 4. Connecting Rod (`ConnectingRod.par`)
1. Extrude a 30.27 mm overall (22.0 mm center-to-center) × 9.2 mm wide × 5.0 mm thick obround link (`cad_extrude_slot`).
2. Cut Ø3.0 mm pivot bores at both ends (`cad_create_hole`) and a central weight-reduction pocket (`cad_extrude_slot`, `isCutout: true`).
3. Round exterior edges 0.5 mm (`cad_fillet_all_edges`) and save as `ConnectingRod.par`.

### 5. Lower Legs (`Leg.par`) & Mirrored Thighs (`Thigh.par`, `ThighMirror.par`)
1. **`Leg.par`:** Extrude an 18.56 × 9.48 × 1.6 mm contoured link (`cad_extrude_slot`) with Ø2.6 mm ankle and knee pivot bores (`cad_create_hole`) and 0.5 mm rounds.
2. **`Thigh.par` / `ThighMirror.par`:** Extrude an 18.0 × 4.4 × 5.0 mm upper leg link with hip and knee bores (0.2 mm axial clearance offset) and mirror for the opposite side.

### 6. Rower Torso (`Body.par`) & Arms (`Arm.par`)
1. **`Body.par`:** Extrude the 8.0 × 9.6 × 26.0 mm tapered torso with hip pivot bore and shoulder pivot bore, topped with a Ø7.5 mm revolved head (`cad_revolve_profile`, overall height 34.5 mm).
2. **`Arm.par`:** Extrude the 17.13 × 14.2 × 10.52 mm U-shaped twin arm yoke with shoulder bore and twin oar-grip holes.

### 7. Double-Arc Thin-Wall Hull (`Boat3.par`)
1. On the Top (XY) plane, sketch a symmetric pointed boat hull bounded by two tangent `R = 230 mm` arcs spanning **150.0 mm** long × **25.14 mm** beam (`cad_extrude_sketch`), and extrude **12.0 mm** deep.
2. Apply **10.0 mm** bottom/keel rounds (`cad_fillet_edges`) to sculpt the hull bilge.
3. Create a **0.75 mm thin-wall shell** opening the top deck face (`cad_shell_body`).
4. Add internal mechanism mounting cradle pads and gunwale oarlock bosses (`cad_extrude_box` + `cad_create_hole`) and save as `Boat3.par`.

### 8. Oarlocks (`OarLock.par`) & Oars (`Oar.par`)
1. **`OarLock.par`:** Extrude the 3.0 × 2.2 × 13.6 mm gunwale pin with top oar pivot fork (`cad_extrude_cylinder` + `cad_extrude_box`).
2. **`Oar.par`:** Extrude the Ø2.0 mm × 35 mm shaft (`cad_extrude_cylinder`), 12 × 5 × 1.5 mm flattened paddle blade (`cad_extrude_box`), and oarlock pivot collar (47.0 mm total length).

### 9. Full Assembly (`Rowboat.asm`) & Solver-Driven Crank Kinematics
1. Create a new assembly (`cad_new_assembly`).
2. Place `Boat3.par` and `FrameBase.par` (grounded) aligned to the hull centerline.
3. Place `CrankS.par`, `ConnectingRod.par`, and `Slide1.par` with **axial mates** (`cad_add_axial_mate`) on the crank journal and crank pin, and **planar face mates** (`cad_add_planar_face_mate`) establishing the mechanism plane and 0.2 mm running clearances.
4. Place `Leg.par` (2×), `Thigh.par`, `ThighMirror.par`, `Body.par`, `Arm.par`, `OarLock.par` (2×), and `Oar.par` (2×) into their working positions with axial/planar mates.
5. Drive `CrankS.par` through a **360° solver-driven rotational sweep** (`cad_kinematic_sweep`) to verify smooth mechanism articulation and capture frames for an animated GIF + isometric 1280×720 render.
