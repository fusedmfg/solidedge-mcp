# Tutorial 03 — 6-Arm Fidget Spinner (Part, Hardware, Assembly, Exploded View & 2-Sheet Drawing)

**Category:** Beginner-to-Intermediate Full Product Workflow (Part + Synchronous + Assembly + ERA Explode + 2-Sheet Production Drawing)  
**Output Artifacts:** `FidgetSpinner.par`, `FidgetSpinner.stl`, `Bearing.par`, `Screw.par`, `JamNut.par`, `FidgetSpinnerAssembly.asm`, `FidgetSpinner.dft`, `FidgetSpinner.pdf`  
**Units:** ISO Metric (mm)

---

## Engineering Overview

A complete 6-arm 3D-printable fidget spinner built around a 608-2RS skateboard bearing and six 1/4-20 truss-head machine screws with hex jam nuts. The tutorial covers C1-tangent arc sketching, circular patterning, synchronous hole/diameter adjustments, offset pockets and lightening windows, 60° rotational arm doubling, hardware modeling from scratch, mate-constrained assembly with double center-plane centering, Auto-Explode with saved `EXPLODE` configuration, and a 2-sheet production drawing with section view, detail view, center marks/lines, dimensions, exploded view, and associative Parts List BOM.

| Component | Qty | Material | Key Dimensions (mm) |
| --- | --- | --- | --- |
| `FidgetSpinner.par` | 1 | ABS Plastic, high impact | 6 arms at R=34 mm pitch, Ø40 center hub, Ø30 lobes, R25 tangent valleys, 7 mm thick, Ø22.25 slip-fit center bore, 6× Ø6.5 fastener holes, 2 mm deep lightening pockets, through-all cutouts, 1.0/0.75 mm rounds |
| `Bearing.par` | 1 | Steel | 608-2RS: Ø22.0 OD × Ø8.0 bore × 7.0 wide, outer/inner races, recessed shields, 0.5 mm chamfers |
| `Screw.par` | 6 | Stainless steel | 1/4-20 × 1/2" truss head: Ø14.2 × 3.6 domed head with cross-slot drive, Ø6.35 × 12.2 threaded shank |
| `JamNut.par` | 6 | Stainless steel | 1/4-20 hex jam nut: 11.11 mm (7/16") AF hex × 4.2 mm thick, Ø6.35 bore, chamfered faces |

---

## Step-by-Step Build Instructions (Human Engineer POV)

### 1. Fidget Spinner Body (`FidgetSpinner.par`)
1. Start a new ISO Metric Part (`cad_new_part`).
2. **Initial 3-Arm Base Contour:** On the Top (XY) plane, sketch a Ø40 mm center circle, Ø30 mm outer lobes spaced at 120° on a 34 mm pitch radius (initially 40 mm, then synchronously brought inward 6 mm to 34 mm), joined by **R25 mm C1-tangent fillet arcs** (`cad_extrude_sketch`, **Symmetric 7.0 mm**).
3. **Holes:** Cut a **Ø23.0 mm** center hole (later adjusted synchronously to Ø22.25 mm for a 0.25 mm slip fit with the Ø22.0 mm bearing) and **Ø6.5 mm** through-all fastener holes centered on each lobe (`cad_create_hole`).
4. **Synchronous Slip-Fit Adjustment:** Move to Synchronous mode (`cad_move_to_synchronous`) and use `cad_sync_radiate_faces` on the center bore cylindrical face (delta radius = −0.375 mm) to tighten the Ø23.0 mm bore to **Ø22.25 mm** for a slip fit on the Ø22.0 mm bearing.
5. **Perimeter Rounds:** Apply **1.0 mm radius rounds** to the top and bottom perimeter edges (`cad_query_edges` + `cad_fillet_edges`).
6. **6-Arm Rotational Doubling:** Add the second interleaved set of 3 arms rotated **60°** about the Z axis (creating the signature 6-arm overlapping star geometry with 6× Ø6.5 mm fastener holes at 60° intervals on the 34 mm bolt circle).
7. **Lightening Pockets & Through Windows:**
   - On the top face (Z = +3.5 mm), cut **2.0 mm deep** recessed pockets (offset 2.0 mm around holes, 2.5 mm inside outer contour) (`cad_extrude_sketch` / `cad_extrude_polygon`, `isCutout: true`).
   - Apply **0.75 mm radius rounds** to the pocket edges (`cad_fillet_edges`).
   - Cut through-all **lightening windows** centered inside the arms (`cad_extrude_cylinder` / `cad_extrude_polygon`, `isCutout: true`).
8. **Material & Appearance:** Assign `ABS Plastic, high impact` (`cad_set_material`) and apply a vivid cobalt/blue face style (`cad_set_face_style`).
9. **Save & 3D Print STL:** Save as `FidgetSpinner.par` (`cad_save_document`) and export fine-tolerance `FidgetSpinner.stl` (`cad_export_model`).

### 2. Hardware Parts (Modeled From Scratch)
1. **608-2RS Bearing (`Bearing.par`):**
   - Extrude Ø22.0 mm × 7.0 mm symmetric cylinder (`cad_extrude_cylinder`), cut Ø8.0 mm through bore (`cad_create_hole`).
   - Cut front and back concentric recessed shield grooves (Ø19.0 mm OD / Ø11.5 mm ID, 0.8 mm deep on both faces) to represent the outer race, inner race, and recessed seal.
   - Add 0.4 mm rounds on outer/inner race edges (`cad_fillet_edges`), assign `Steel` material (`cad_set_material`), and paint the recessed shield faces dark charcoal (`cad_set_face_style`).
2. **1/4-20 × 1/2" Truss Machine Screw (`Screw.par`):**
   - Extrude Ø14.2 mm × 3.6 mm truss head (`cad_extrude_cylinder`) with top edge round (1.5 mm) (`cad_fillet_edges`).
   - Cut a combo Phillips/slotted cross drive recess (2.0 mm wide × 1.6 mm deep) in the top of the head (`cad_extrude_box`, `isCutout: true`).
   - Extrude Ø6.35 mm × 12.2 mm shank (`cad_extrude_cylinder`) and add cosmetic thread (`cad_create_thread`).
   - Assign `Stainless steel` (`cad_set_material`).
3. **1/4-20 Hex Jam Nut (`JamNut.par`):**
   - Extrude a 11.11 mm across-flats (circumradius 6.415 mm) hexagon 4.2 mm thick (`cad_extrude_polygon`).
   - Cut Ø6.35 mm through bore (`cad_create_hole`).
   - Chamfer the top and bottom outer hex edges 0.5 mm (`cad_chamfer_edges`).
   - Assign `Stainless steel` (`cad_set_material`).

### 3. Assembly (`FidgetSpinnerAssembly.asm`) & Exploded Configuration
1. Start a new ISO Metric Assembly (`cad_new_assembly`).
2. Place `FidgetSpinner.par` at the origin (grounded).
3. Place `Bearing.par` (ungrounded), constrain with **Axial Align** to the center Ø22.25 mm bore (`cad_add_axial_mate`, `unlockRotation: true`) and **Center-Plane (Double)** mate between the top/bottom faces of the Bearing and the top/bottom faces of the Fidget Spinner (`cad_add_center_plane_mate`).
4. Place **6× `Screw.par`** and **6× `JamNut.par`** into all six Ø6.5 mm arm holes, mating each screw head underside to the spinner top face, each jam nut face to the spinner bottom face, and axially aligning each screw and nut to its hole (`cad_add_mate`, `cad_add_axial_mate`).
5. Save `FidgetSpinnerAssembly.asm` (`cad_save_document`) and capture a 1280×720 assembled isometric render (`cad_capture_viewport`).
6. **Auto-Explode & `EXPLODE` Configuration:** Unground hardware occurrences, run **Auto-Explode** (`cad_auto_explode_assembly`), save the exploded state as display configuration **`EXPLODE`** (`cad_manage_assembly_configuration`), capture the exploded isometric render, and save the assembly.

### 4. 2-Sheet Production Drawing (`FidgetSpinner.dft` → `FidgetSpinner.pdf`)
1. Start a new ISO Metric Draft document (`cad_new_draft`).
2. **Sheet 1 (Part Detail):**
   - Place the Top primary view (scale 1.5) and Shaded Isometric view (scale 1.0) of `FidgetSpinner.par` (`cad_add_drawing_views`).
   - Add a **Center Mark** on the center bore (`cad_add_center_mark`).
   - Create a **Section View** cutting across the spinner (`cad_add_section_view`).
   - Add **Center Lines** (`cad_add_center_line`) and **Smart Dimensions** (`cad_add_drawing_dimension`).
   - Create a magnified **Detail View** of a pocket/arm corner (`cad_add_detail_view`).
3. **Sheet 2 (Exploded Assembly & BOM):**
   - Add a second working sheet (`cad_manage_draft_sheet`, `action: Add`).
   - Place the **Exploded Assembly View** referencing configuration `EXPLODE` at scale 1.25 (`cad_add_drawing_views`, `configurationName: "EXPLODE"`).
   - Generate an associative **Parts List (BOM)** with automatic item balloons (`cad_add_parts_list`, `autoBalloon: true`).
   - Place a shaded isometric view of the assembled Fidget Spinner.
4. Save `FidgetSpinner.dft` (`cad_save_document`) and export `FidgetSpinner.pdf` (`cad_export_drawing_pdf`).
