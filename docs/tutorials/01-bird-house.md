# Tutorial 01 — Garden Bird House

**Category:** Beginner Multi-Part & Sheet Metal Assembly + Synchronous Editing  
**Output Artifacts:** `BirdHouseBottom.par`, `BirdHouseSide.par`, `BirdHouseBack.par`, `BirdHouseFront.par`, `BirdHouseDoor.par`, `BirdHouseDivider.par`, `BirdHousePerch.par`, `BirdHouseRoof.psm`, `BirdHouseRoof_Flat.dxf`, `BirdHouse.asm`  
**Units:** ISO Metric (mm)

---

## Engineering Overview

A two-compartment pine birdhouse with a galvanized steel gable roof, teal exterior finish, natural pine interior, white removable doors, and wooden perches. The design exercises multi-part modeling, feature mirroring, selective face painting, sheet metal contour flanging with flat-pattern export, mate-constrained assembly, and synchronous direct editing.

| Component | Qty | Material | Key Dimensions (mm) | Exterior Finish |
| --- | --- | --- | --- | --- |
| `BirdHouseBottom.par` | 1 | Wood, Pine | 288 × 175 × 6 | Natural Pine |
| `BirdHouseSide.par` | 2 | Wood, Pine | 175 W × 125 eave × 175 peak × 6 thick | Teal (outer face) |
| `BirdHouseBack.par` | 1 | Wood, Pine | 300 × 125 × 6 (top edge beveled to roof slope) | Teal (outer + thickness faces) |
| `BirdHouseFront.par` | 1 | Wood, Pine | 300 × 125 × 6, 2× 75×100 cutouts (40 mm from ends), top beveled | Teal (outer + thickness faces) |
| `BirdHouseDoor.par` | 2 | Wood, Pine | 75 × 100 × 6, Ø40 entry (Z=65), Ø6 perch hole (Z=25) | White (front face) |
| `BirdHouseDivider.par` | 1 | Wood, Pine | 175 W × 125 eave × 175 peak × 6 symmetric | Natural Pine |
| `BirdHousePerch.par` | 2 | Wood, Pine | Ø6 × 50 dowel | Natural Pine |
| `BirdHouseRoof.psm` | 1 | Galvanized steel | 2-slope gable, 1 mm sheet, 315 mm wide, 25 mm eave overhang + 50 mm front awning flange | Galvanized steel |

---

## Step-by-Step Build Instructions (Human Engineer POV)

### 1. Back Panel (`BirdHouseBack.par`)
1. Start a new ISO Metric Part (`cad_new_part`).
2. Sketch a 300 mm × 125 mm rectangle on the Front (XZ) plane centered at X=0, Z=62.5 mm, and extrude 6 mm (`cad_extrude_box`).
3. Trim/bevel the top outer edge flush with the 29.74° roof underside slope (`atan(50 / 87.5)`) so the 6 mm wall never protrudes through the roof (`cad_extrude_polygon` sloped cut or synchronous face edit).
4. Assign material `Wood, Pine` (`cad_set_material`).
5. Apply `Teal` face style to the exterior front face and perimeter thickness faces, leaving the interior face natural pine (`cad_query_faces` + `cad_set_face_style`).
6. Save as `BirdHouseBack.par` (`cad_save_document`).

### 2. Front Panel (`BirdHouseFront.par`)
1. Start from the 300 mm × 125 mm × 6 mm Front (XZ) panel with top roof-slope bevel (`cad_new_part` + `cad_extrude_box`).
2. Sketch a 75 mm wide × 100 mm tall rectangle starting on the bottom edge, 40 mm from the left outer edge (center X = −72.5 mm, Z = 50 mm), and cut through the 6 mm panel (`cad_extrude_box`, `isCutout: true`).
3. **Mirror** the doorway cutout across the Right (YZ) reference plane to create the matching right-hand doorway at X = +72.5 mm (`cad_mirror_features`).
4. Assign material `Wood, Pine` (`cad_set_material`).
5. Apply `Teal` face style to the exterior face and thickness faces (`cad_query_faces` + `cad_set_face_style`).
6. Save as `BirdHouseFront.par` (`cad_save_document`).

### 3. Side Panels (`BirdHouseSide.par`)
1. Start a new ISO Metric Part (`cad_new_part`).
2. On the Right (YZ) plane, sketch a symmetric gable pentagon: 175 mm wide (Y = −87.5 to +87.5 mm), vertical side walls 125 mm tall, and two equal angled roof lines meeting at the peak (Y = 0, Z = 175 mm).
3. Extrude the pentagon 6 mm (`cad_extrude_polygon`).
4. Assign material `Wood, Pine` (`cad_set_material`).
5. Paint **only the outward-facing gable face** `Teal`, leaving the inside face natural pine (`cad_query_faces` + `cad_set_face_style`).
6. Save as `BirdHouseSide.par` (`cad_save_document`).

### 4. Bottom Panel (`BirdHouseBottom.par`)
1. Start a new ISO Metric Part (`cad_new_part`).
2. On the Top (XY) plane, create a centered 288 mm × 175 mm × 6 mm box (`cad_extrude_box`). Note that 288 mm + 2 × 6 mm side panels = 300 mm overall width.
3. Assign material `Wood, Pine` (`cad_set_material`).
4. Save as `BirdHouseBottom.par` (`cad_save_document`).

### 5. Door Panels (`BirdHouseDoor.par`)
1. Start a new ISO Metric Part (`cad_new_part`).
2. Create a 75 mm × 100 mm × 6 mm plate on the Front (XZ) plane (`cad_extrude_box`).
3. Cut a Ø40 mm entrance hole centered horizontally (X = 0) and 65 mm above the bottom edge (`cad_create_hole`).
4. Cut a Ø6 mm perch mounting hole centered horizontally (X = 0) and 25 mm above the bottom edge (`cad_create_hole`).
5. Assign material `Wood, Pine` (`cad_set_material`).
6. Paint the front face `White` (`cad_query_faces` + `cad_set_face_style`).
7. Save as `BirdHouseDoor.par` (`cad_save_document`).

### 6. Center Wall Divider (`BirdHouseDivider.par`)
1. Start a new ISO Metric Part (`cad_new_part`).
2. On the Right (YZ) plane, sketch the same 175 mm × 125 mm eave × 175 mm peak gable pentagon and extrude **symmetrically 6 mm** (`cad_extrude_polygon`, `direction: Symmetric`).
3. Assign material `Wood, Pine` (`cad_set_material`).
4. Save as `BirdHouseDivider.par` (`cad_save_document`).

### 7. Perches (`BirdHousePerch.par`)
1. Start a new ISO Metric Part (`cad_new_part`).
2. Extrude a Ø6 mm × 50 mm cylinder on the Front (XZ) plane (`cad_extrude_cylinder`).
3. Assign material `Wood, Pine` (`cad_set_material`).
4. Save as `BirdHousePerch.par` (`cad_save_document`).

### 8. Galvanized Steel Sheet Metal Roof (`BirdHouseRoof.psm`)
1. Start a new ISO Metric Sheet Metal part (`cad_new_sheet_metal`) with 1.0 mm material thickness and 1.5 mm bend radius.
2. Assign material `Galvanized steel` (`cad_set_material`).
3. On the Right (YZ) plane, sketch the two angled roof slopes matching the gable peak at (0, 175 mm) with 25 mm eave overhang along each slope, and create a **symmetric 315 mm Contour Flange** with thickness added to the outside (`cad_add_contour_flange`, `symmetric: true`). Note 315 mm provides 7.5 mm overhang past each 300 mm gable end.
4. Generate and export the **Flat Pattern DXF** (`cad_export_flat_pattern_dxf`) to verify the blank dimensions (~315 mm × 252 mm).
5. **Synchronous Sheet Metal Edit:** Move the roof to Synchronous mode (`cad_move_to_synchronous`), extend the roof eaves outward by an additional 25 mm (`cad_sync_move_faces`), and add a **50 mm front awning flange** along the front eave edge (`cad_add_sheet_metal_flange`).
6. Save as `BirdHouseRoof.psm` (`cad_save_document`).

### 9. Assembly (`BirdHouse.asm`) & Mate Constraints
1. Start a new ISO Metric Assembly (`cad_new_assembly`).
2. Place `BirdHouseBottom.par` at the origin (grounded).
3. Place two instances of `BirdHouseSide.par` (ungrounded), mate each inner face to the left/right short edges of `BirdHouseBottom`, align bottom faces, and align side edges so both Teal faces point outward (`cad_add_occurrence`, `cad_set_occurrence_grounded`, `cad_add_mate`).
4. Place `BirdHouseFront.par` and `BirdHouseBack.par`, mate their inner faces to the front/back long edges of `BirdHouseBottom`, align side edges to the outer Teal faces of `BirdHouseSide`, and align bottom faces (`cad_add_mate`).
5. Place two instances of `BirdHouseDoor.par` into the two Front panel openings, aligning the front faces and mating the top/side opening faces (`cad_add_mate`).
6. Place `BirdHouseDivider.par` centered inside the cavity on the assembly YZ plane.
7. Place `BirdHouseRoof.psm`, mating the roof underside faces to the angled gable top edges with a −7.5 mm end alignment offset from the side panel.
8. Place two instances of `BirdHousePerch.par`, **axially aligning** each dowel to the Ø6 mm Door hole (`cad_add_axial_mate`) and planar-aligning the inner end face to the inside face of the Door (`cad_add_mate`) so 44 mm protrudes outward.
9. Save `BirdHouse.asm`, capture a 1280×720 isometric render (`cad_capture_viewport`), and generate an **Exploded View** (`cad_auto_explode_assembly`) matching the tutorial's exploded diagram.

### 10. Synchronous Height Edit Verification
1. Open `BirdHouseSide.par` (or transition to Synchronous mode via `cad_move_to_synchronous`) and move the upper gable faces vertically by **+40 mm** (`cad_sync_move_faces`), verifying the bounding-box Z height increases by 40 mm while preserving the roof pitch.
