# Tutorial 07 — Front Loader Machine (Part, Multi-Level Assembly, Exploded View & BOM Drawing)

**Category:** Intermediate Synchronous/Ordered Part Modeling, Multi-Level Assembly, Exploded Configuration & 2D Production Drawings  
**Output Artifacts:** `Bucket.par`, `Main Body.par`, `Axle.par`, `Rim.par`, `Tire.par`, `Wheel.asm`, `Wheel Axle.asm`, `Piston.par`, `Rod.par`, `Piston Rod.asm`, `Arm.par`, `Skid Plate.par`, `Arm Skid Plate.asm`, `Cage.par`, `Seat.par`, `Cage Seat.asm`, `Right Fairing.par`, `Left Fairing.par`, `Front Loader.asm`, `Front Loader_Exploded.dft`  
**Units:** ISO Metric (mm)

---

## Engineering Overview

A full-scale articulated wheel front loader machine combining bottom-up part modeling of the steel digging bucket (`Bucket.par`) with a 10-occurrence, 4-level hierarchical mechanical assembly (`Front Loader.asm`), automatic exploded configuration (`EXPLODED`), and 2D production drawings with Parts List (BOM) and section view.

| Component / Subassembly | Qty | Key Dimensions (mm) | Engineering Role |
| --- | --- | --- | --- |
| `Bucket.par` | 1 | 940 × 1980 × 650 | Welded heavy-duty loader bucket: 910×1980×650 base, **550×838 mm unequal chamfer**, synchronous back-wall tilt, 30 mm corner rounds, thin-wall shell, 2×2 patterned Ø25 mm mounting holes (380×200 mm), symmetric cutting wear-blade with **14×88 mm unequal chamfer**, Black finish |
| `Main Body.par` | 1 | 2466 × 1286 × 1342 | Grounded loader chassis frame with front/rear axle mounts (`X = 625 / 2100, Z = 215`), hydraulic clevis bosses (`Y = ±592.8, Z = 751.8`), and boom pivot bosses (`X = 440.7, Z = 1192.4`) |
| `Wheel Axle.asm` (`Axle` + 2× `Wheel.asm`) | 2 | Ø65×1590 axle, Ø435×370 rims, Ø823.5×410 tires | Front and rear wheel-axle subassemblies (wheels at `Y = ±762.5 mm`), patterned along chassis wheelbase (`1475 mm`) |
| `Piston Rod.asm` (`Piston` + `Rod`) | 2 | Ø80×1270 barrel + Ø40×1400 rod | Twin hydraulic lift cylinders mounted at `Y = ±592.8 mm` driving the loader boom |
| `Arm Skid Plate.asm` (`Arm` + `Skid Plate`) | 1 | 2955×1266×772 boom + 170×1312×475 quick-attach plate | Twin-boom lifting arm pivoted on `Main Body`, driven by twin `Piston Rod` cylinders, carrying the bucket quick-attach plate |
| `Cage Seat.asm` (`Cage` + `Seat`) | 1 | 1122×900×1050 ROPS cab + 639×550×798 seat | Operator station subassembly mated atop `Main Body` (`X = 1056.5, Z = 700`) |
| `Right Fairing.par` / `Left Fairing.par` | 1 + 1 | 778 × 28 × 1127 | Mirrored left/right side engine cowlings (`Y = ±632.8 mm`) |

---

## Step-by-Step Build Instructions (Human Engineer POV)

### 1. Heavy-Duty Loader Bucket (`Bucket.par`)
1. Start a new ISO Metric Part (`cad_new_part`).
2. On the Front (XZ) plane, sketch a **910 × 650 mm** rectangle and extrude symmetrically **1980 mm** along Y (`cad_extrude_box`).
3. Apply an **unequal 2-setback chamfer** (`cad_chamfer_edges` with `setbackMm = 838`, `setback2Mm = 550`, `referenceFaceIndex` = top face) along the front-top horizontal edge to form the sloping open mouth of the bucket.
4. Apply **30 mm** exterior rounds (`cad_fillet_edges`) to the back-top, back-bottom, and front-bottom transition edges.
5. Create a **thin-wall shell** (`cad_shell_body`, 25 mm wall thickness) opening the top and angled front mouth faces.
6. Cut a **Ø25 mm** mounting hole on the back wall (`cad_create_hole`) and pattern it into a **2×2 rectangular bolt pattern** (`cad_linear_pattern`, `380 × 200 mm` spacing).
7. Extrude the symmetric front cutting wear-blade (`cad_extrude_box`, 1980 mm wide × 95 mm deep × 25 mm thick) along the bottom lip and apply a **14 × 88 mm unequal 2-setback chamfer** (`cad_chamfer_edges`) to bevel the digging edge.
8. Transition to Synchronous (`cad_move_to_synchronous`) and verify direct-edit capability by rotating/adjusting the back face angle cleanly (`cad_sync_rotate_faces`).
9. Paint the bucket **Black** (`cad_set_face_style`), verify zero body faults (`cad_check_body_geometry`), and save as `Bucket.par`.

### 2. Chassis, Wheels, Hydraulics, Boom, Cab & Fairings
1. **`Main Body.par`:** Extrude the 2466 × 1286 × 1342 mm stepped loader chassis with rear engine hood, front axle clearances, boom pivot towers, and axle mounting bores; finish in Industrial Caterpillar Yellow (`cad_set_face_style`).
2. **`Rim.par` & `Tire.par` → `Wheel.asm` → `Wheel Axle.asm`:** Revolve the Ø435×370 mm wheel rim (Yellow) with 6-bolt lug pattern and Ø823.5×410 mm heavy off-road tire (Charcoal Black) with chamfered shoulders; assemble `Rim` + `Tire` into `Wheel.asm`, then mate two `Wheel.asm` occurrences onto the Ø65×1590 mm `Axle.par` at `Y = ±762.5 mm`.
3. **`Piston.par` & `Rod.par` → `Piston Rod.asm`:** Extrude the Ø80×1270 mm hydraulic barrel (Black) and Ø40×1400 mm chrome rod (Chrome Steel) and mate coaxially.
4. **`Arm.par` & `Skid Plate.par` → `Arm Skid Plate.asm`:** Build the twin-rail 2955×1266×772 mm loader boom (Yellow) with cross-tube and pivot bores, mated to the 170×1312×475 mm quick-attach `Skid Plate.par` (Dark Gray).
5. **`Cage.par` & `Seat.par` → `Cage Seat.asm`:** Build the 1122×900×1050 mm hollowed ROPS safety cab (Dark Charcoal) and 639×550×798 mm contoured operator seat (Dark Slate).
6. **`Right Fairing.par` & `Left Fairing.par`:** Extrude the 778×28×1127 mm side engine fairings (Yellow) with rounded corners.

### 3. Top-Level Assembly (`Front Loader.asm`), Exploded View & Production Drawing
1. Create a new assembly (`cad_new_assembly`) and place `Main Body.par` grounded at the origin.
2. Place `Wheel Axle.asm` at front (`X = 2100, Z = 215`) and rear (`X = 625, Z = 215`) axle stations with axial & planar mates (`cad_add_axial_mate`, `cad_add_planar_face_mate`).
3. Place twin `Piston Rod.asm` cylinders (`Y = ±592.8`), `Arm Skid Plate.asm` pivoted to `Main Body` and the lift cylinders, `Cage Seat.asm` on the operator deck, `Bucket.par` mated to `Skid Plate`, and `Right Fairing.par` / `Left Fairing.par` on the sides.
4. Save `Front Loader.asm`, capture an isometric 1280×720 render (`cad_capture_viewport`), and generate an **automatic exploded view** (`cad_auto_explode_assembly`) saved as the `EXPLODED` configuration (`cad_manage_assembly_configuration`).
5. Create a 2D ISO Draft (`cad_new_draft`), place standard + isometric views of `Front Loader.asm` (`cad_add_drawing_views`), insert a **Parts List (BOM)** with auto-balloons (`cad_add_parts_list`), and export to PDF (`cad_export_drawing_pdf`).
