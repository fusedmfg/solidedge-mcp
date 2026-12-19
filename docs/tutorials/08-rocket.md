# Tutorial 08 — Rocket & Sheet-Metal Cradle (Threaded Revolved Parts, Z-Bent Base & Draft BOM)

**Category:** Intermediate Revolved & Threaded Part Modeling, Sheet Metal Contour Flange, Assembly & Multi-Sheet Draft BOM  
**Output Artifacts:** `Rocket-1001-Body-A.par`, `Rocket-1002-Head-A.par`, `Rocket-1003-Tail-A.par`, `Rocket-1004-Front Piece-A.par`, `Rocket-2001-Base-A.psm`, `Rocket-2001-Base-A_Flat.dxf`, `Rocket-3001-Assembly-A.asm`, `Rocket-3001-Assembly-A.dft`, `Rocket-3001-Assembly-A.pdf`  
**Units:** ISO Metric (mm)

---

## Engineering Overview

A 5-component threaded desktop model rocket mounted upright in a circular Z-bent steel sheet-metal display cradle, complete with standard ISO file properties (`Title`, `Document Number`, `Revision`, `Project Name`), flat-pattern DXF, and 2D ISO Draft drawings with Parts List (BOM) and linked item balloons.

| Item | File Name | Material / Finish | Key Dimensions (mm) | Engineering Role |
| --- | --- | --- | --- | --- |
| 1 | `Rocket-2001-Base-A.psm` | Steel (1.0 mm sheet metal) | Ø100 circular planform (`R50`), 90 mm tall Z-contour flange, 120 mm diagonal web, Ø55 upper clearance cutout, Ø44 bottom seat hole | Grounded Z-bent sheet-metal display cradle supporting the rocket |
| 2 | `Rocket-1003-Tail-A.par` | ABS Plastic, high impact | 83 mm overall, Ø44×10 base flange, Ø54×10 collar, 20° cone to Ø30, Ø17 neck, **M20×29.5 mm** external threaded stud, internal 20° exhaust cone + Ø10.1 bore, 0.5×45° chamfers | Lower thruster tail seated in `Base` Ø44 hole and threaded into `Body` |
| 3 | `Rocket-1002-Head-A.par` | ABS Plastic, high impact (Blue clear) | 40 mm overall, Ø40 base (5 mm collar, 2×45° rear chamfer), 20° half-angle taper to Ø14.52 tip, Ø30×8 counterbore, Ø10.1 through bore | Conical nose collar slipping over `Body` Ø30 OD |
| 4 | `Rocket-1001-Body-A.par` | ABS Plastic, high impact (White clear) | Ø30 × 100 mm cylinder, **M20×30** bottom tapped hole, **M12×19.5** top tapped hole, internal Ø17×50.5 mm relieved chamber with 30° taper, 0.5×45° end chamfers | Central cylindrical fuselage connecting `Tail`, `Head`, and `Front Piece` |
| 5 | `Rocket-1004-Front Piece-A.par` | ABS Plastic, high impact | 66 mm overall, R2 tip, 20° cone to Ø14.5, Ø9.8 shaft, **M10×19 mm** external threaded end | Aerodynamic nose spike passing through `Head` and threading into `Body` |

---

## Step-by-Step Build Instructions (Human Engineer POV)

### 1. Fuselage Body (`Rocket-1001-Body-A.par`)
1. Start a new ISO Metric Part (`cad_new_part`).
2. Extrude a **Ø30 mm × 100 mm** cylinder symmetrically (`cad_extrude_cylinder`, `Direction: Symmetric`).
3. Cut an **M20 × 30 mm** finite threaded hole centered on the bottom end face (`cad_create_hole`, `threadDescription: "M20"`).
4. Cut an **M12 × 19.5 mm** finite threaded hole centered on the top end face (`cad_create_hole`, `threadDescription: "M12"`).
5. On the Right (YZ) plane, sketch the internal relief profile (Ø17 mm chamber, 50.5 mm long, with a 2 mm / 30° tapered lead-in) and revolve-cut 360° (`cad_revolve_profile`, `isCutout: true`).
6. Apply **0.5 × 45°** equal-setback chamfers to both outer end edges (`cad_chamfer_edges`).
7. Assign material `ABS` (`cad_set_material`), paint **White (clear)** (`cad_set_face_style`), set file properties (`DocumentNumber = 1001`, `Revision = A`, `Project = Rocket`), and save as `Rocket-1001-Body-A.par`.

### 2. Conical Head (`Rocket-1002-Head-A.par`)
1. On the Front (XZ) plane, sketch the half cross-section of the 40 mm long conical collar: Ø10.1 mm through bore, Ø30 mm × 8 mm bottom counterbore, Ø40 mm outer collar (5 mm tall), and 20° half-angle outer taper to Ø14.52 mm tip.
2. Revolve 360° around the Z axis (`cad_revolve_profile`).
3. Apply a **2 × 45°** chamfer on the rear outer edge (`cad_chamfer_edges`).
4. Paint **Blue (clear)** (`cad_set_face_style`), set metadata (`1002`, `A`, `Rocket`), and save as `Rocket-1002-Head-A.par`.

### 3. Thruster Tail (`Rocket-1003-Tail-A.par`)
1. On the Front (XZ) plane, sketch the 83 mm tall stepped thruster cross-section: Ø44×10 mm base flange, Ø54×10 mm mid ring, 20° outer cone tapering to Ø30 mm at Z=46 mm, Ø17 mm neck (Z=46..53.5), Ø20 mm top stud (Z=53.5..83), internal 20° exhaust cone (25 mm deep), and Ø10.1 mm axial bore.
2. Revolve 360° around the Z axis (`cad_revolve_profile`).
3. Apply **0.5 × 45°** chamfers on the outer edges (`cad_chamfer_edges`) and add an external **M20** thread on the Ø20×29.5 mm stud (`cad_create_thread`).
4. Paint **Rocket Red/Charcoal** (`cad_set_face_style`), set metadata (`1003`, `A`, `Rocket`), and save as `Rocket-1003-Tail-A.par`.

### 4. Nose Spike (`Rocket-1004-Front Piece-A.par`)
1. On the Front (XZ) plane, sketch the 66 mm long nose spike: Ø10×19 mm threaded base stud, Ø9.8 mm smooth shaft, 20° conical nose from Ø14.5 mm tapering to an R2 rounded tip.
2. Revolve 360° around the Z axis (`cad_revolve_profile`) and apply an external **M10** thread to the Ø10×19 mm stud (`cad_create_thread`).
3. Paint **Blue/Silver** (`cad_set_face_style`), set metadata (`1004`, `A`, `Rocket`), and save as `Rocket-1004-Front Piece-A.par`.

### 5. Z-Bent Sheet-Metal Display Cradle (`Rocket-2001-Base-A.psm`)
1. Start a new ISO Sheet Metal document (`cad_new_sheet_metal`, 1.0 mm Steel, 1.0 mm bend radius, K=0.33).
2. Create the **Z-shaped contour flange** (`cad_add_contour_flange`): bottom horizontal leg (100 mm), 120 mm slanted diagonal web spanning 90 mm height, and top horizontal leg (100 mm), extruded **100 mm** wide.
3. Cut the **Ø55 mm** clearance hole through the top flange and diagonal web, and the **Ø44 mm** mounting seat hole in the bottom flange (`cad_add_normal_cutout` / `cad_extrude_cylinder`, `isCutout: true`).
4. Assign `Steel` material (`cad_set_material`), save as `Rocket-2001-Base-A.psm`, and export the flat pattern DXF (`cad_export_flat_pattern_dxf`).

### 6. Assembly (`Rocket-3001-Assembly-A.asm`) & Draft BOM (`Rocket-3001-Assembly-A.dft`)
1. Create a new assembly (`cad_new_assembly`) and place `Rocket-2001-Base-A.psm` grounded at the origin.
2. Mate `Rocket-1003-Tail-A.par` coaxially into the `Base` Ø44 mm bottom hole (`cad_add_axial_mate`) and flush to the bottom flange (`cad_add_planar_face_mate`).
3. Mate `Rocket-1001-Body-A.par` coaxially onto the `Tail` M20 stud and flush to the `Tail` shoulder.
4. Mate `Rocket-1002-Head-A.par` coaxially onto the `Body` Ø30 mm OD and flush to the `Body` top face.
5. Mate `Rocket-1004-Front Piece-A.par` coaxially into the `Head` Ø10.1 mm bore and flush to the `Head` nose face.
6. Save `Rocket-3001-Assembly-A.asm`, capture an isometric 1280×720 render (`cad_capture_viewport`), create the ISO Draft drawing (`cad_new_draft`, `cad_add_drawing_views`, `cad_add_parts_list` with auto-balloons), and export `Rocket-3001-Assembly-A.pdf`.
