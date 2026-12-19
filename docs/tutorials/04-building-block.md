# Tutorial 04 — Building Block (`2x4 BRICK`)

**Category:** Intermediate Parametric Modeling, Patterning, Thin-Wall Shelling & Embossed Text  
**Output Artifacts:** `2x4_Brick.par`, `2x4_Brick.stl`  
**Units:** ISO Metric (mm)

---

## Engineering Overview

A precision 2×4 interlocking ABS plastic building brick modeled from scratch following the Solid Edge Building Brick workflow: start from a single top stud, edit its diameter and height, create a centered 2×4 rectangular pattern on 8.00 mm pitch, build the 1.5 mm offset body shell downward 10.0 mm, round all exterior edges except the bottom face (0.25 mm), thin-wall shell to 1.5 mm from the open bottom, add 3× hollow underside clutch tubes (0.75 mm wall to prevent injection-molding sink marks), and emboss `"EDGE"` 0.10 mm high onto all 8 studs.

| Feature | Specification |
| --- | --- |
| Overall Footprint | 31.50 × 15.50 mm (28.50 × 12.50 mm stud-tangent envelope + 1.50 mm outward offset) |
| Body Height | 10.00 mm (Z = 0.0 to 10.0 mm); total height with studs + embossed text = 12.10 mm |
| Top Studs | 8× Ø4.50 mm × 2.00 mm tall, 2×4 rectangular pattern on 8.00 mm × 8.00 mm pitch |
| Exterior Rounds | 0.25 mm on all exterior edges excluding the bottom face (Z = 0) |
| Thin-Wall Shell | 1.50 mm uniform wall thickness, open bottom face (Z = 0) |
| Underside Clutch Tubes | 3× hollow tubes at X = −8, 0, +8 mm, Y = 0 mm; Ø6.81 mm OD / Ø5.31 mm ID (0.75 mm wall), 8.50 mm tall from inside ceiling (Z = 8.50 mm) down to Z = 0.0 mm |
| Embossed Stud Logo | `"EDGE"`, 1.00 mm tall, Comic Sans MS, 0.10 mm upward extrusion centered on top of each stud (2×4 pattern) |
| Material / Finish | ABS Plastic (`ABS Plastic, high impact`), glossy red (`BrickRed`) |

---

## Step-by-Step Build Instructions (Human Engineer POV)

### 1. Base Brick Body (`31.5 × 15.5 × 10.0 mm`)
1. Start a new ISO Metric Part (`cad_new_part`).
2. On the Top (XY) plane, sketch a centered rectangle tangent to the outer envelope of a 2×4 array of Ø4.5 mm studs on 8.00 mm pitch (28.5 × 12.5 mm), offset **1.50 mm outward** to **31.50 × 15.50 mm**, and extrude **10.00 mm** upward (`cad_extrude_box`).

### 2. Exterior 0.25 mm Rounds (Excluding Bottom Face)
1. Query all B-rep edges (`cad_query_edges`) and filter to exterior edges above the bottom face (`midpoint Z > 0.1 mm`) — matching Solid Edge's *All Rounds* with the bottom face deselected.
2. Apply **0.25 mm** rounds (`cad_fillet_edges`).

### 3. 1.50 mm Thin-Wall Shell (Open Bottom)
1. Query planar faces (`cad_query_faces`) and identify the bottom face at `Z = 0`.
2. Create a **1.50 mm** thin-wall shell opening the bottom face (`cad_shell_body`).

### 4. Top Studs (Ø4.50 × 2.00 mm, 2×4 Pattern on 8.00 mm Pitch)
1. On the top face (`Z = 10.0 mm`), sketch a Ø5.00 mm circle at `(−12.0, −4.0)` and extrude 4.00 mm (or directly model the finalized **Ø4.50 mm × 2.00 mm** stud after diameter/height revision via `cad_extrude_cylinder`).
2. Create a **Fixed 4×2 Rectangular Pattern** (`cad_linear_pattern`, `CountX: 4, SpacingXMm: 8.0, CountY: 2, SpacingYMm: 8.0`) so the 8 studs are symmetrically centered at `X ∈ {−12, −4, +4, +12}`, `Y ∈ {−4, +4}`.

### 5. Underside Clutch Tubes (3× Hollow Rings, 0.75 mm Wall)
1. On the inside ceiling plane (`Z = 8.50 mm`), sketch a circle at `(−8.0, 0.0)` tangent to the 4 surrounding stud positions (`R = √(4² + 4²) − 2.25 = 3.407 mm`, Ø6.81 mm OD).
2. Offset the circle **0.75 mm** inward (Ø5.31 mm ID, thin wall prevents molding sink marks) and extrude the ring downward **8.50 mm** to flush with the bottom rim (`cad_extrude_sketch`, `Direction: Negative`).
3. Pattern the clutch tube **3× along X** on **8.00 mm** pitch (`cad_linear_pattern`, `CountX: 3, SpacingXMm: 8.0, CountY: 1`) to populate `X = −8, 0, +8 mm`.

### 6. Embossed `"EDGE"` Logo on All 8 Studs
1. On the top face of the first stud (`Z = 12.0 mm`, centered at `(−12.0, −4.0)`), sketch `"EDGE"` in `Comic Sans MS` at **1.00 mm** character height and extrude **0.10 mm** upward (`cad_extrude_text`).
2. Pattern the embossed text feature **4×2** on **8.00 mm × 8.00 mm** pitch (`cad_linear_pattern`) so every stud carries `"EDGE"`.

### 7. Material, Finish, Verification & Export
1. Assign `ABS` plastic material (`cad_set_material`) and apply glossy red finish (`cad_set_face_style`).
2. Verify bounding box (`31.5 × 15.5 × 12.1 mm`), positive hollow volume, and zero Parasolid geometry faults (`cad_get_bounding_box`, `cad_get_mass_properties`, `cad_check_body_geometry`).
3. Save `2x4_Brick.par`, export `2x4_Brick.stl` (`cad_export_model`), and capture a 1280×720 isometric viewport PNG (`cad_capture_viewport`).
