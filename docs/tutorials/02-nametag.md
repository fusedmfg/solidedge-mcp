# Tutorial 02 — Custom Name Tag (3D Printable + Synchronous Editing)

**Category:** Beginner Part Modeling, 3D Text, Part Painter & Synchronous Direct Editing  
**Output Artifacts:** `NameTag.par`, `NameTag.stl`  
**Units:** ANSI / ISO Metric (mm)

---

## Engineering Overview

A recessed, pocketed 3D-printable name tag with rounded corners, thin-walled rim, lanyard hole, raised 3D TrueType lettering on the inner pocket floor, multi-color Part Painter appearance, and synchronous direct-editing modifications (width resize, angled short sides, and hole relocation).

*(Note: A compact keychain variant uses 75 × 35 × 6 mm, 5 mm corners, 3 mm wall, 1.25 mm rim rounds, Ø5 mm hole 8 mm from edge, and 13 mm Impact text.)*

---

## Step-by-Step Build Instructions (Human Engineer POV)

### 1. Base Block
1. Start a new Metric Part (`cad_new_part`).
2. On the Top (XY) reference plane, sketch a **100 mm × 50 mm** rectangle centered on the origin.
3. Extrude the region **10 mm in the −Z direction** (`cad_extrude_box`, `widthMm: 100`, `depthMm: 50`, `heightMm: 10`, `direction: Negative`).

### 2. Outer Corner Rounds
1. Query the 4 vertical corner edges (length ≈ 10 mm) (`cad_query_edges`).
2. Apply **10 mm radius rounds** to all four corners (`cad_fillet_edges`).

### 3. Thin Wall (Shell)
1. Query the top planar face at Z = 0 (`cad_query_faces`).
2. Create a **4 mm Thin Wall (Shell)** opening the top face (`cad_shell_body`, `thicknessMm: 4.0`). The inner pocket floor now sits at Z = −6.0 mm.

### 4. Rim Edge Rounds
1. Query the outside and inside top rim edges at Z ≈ 0 (`cad_query_edges`).
2. Apply **1.5 mm radius rounds** to the outside and inside rim edges (`cad_fillet_edges`).

### 5. Lanyard Hole
1. On the inside pocket floor (Z = −6.0 mm), sketch a **Ø5 mm circle** centered vertically (Y = 0) and **14 mm from the outside left edge** (X = −50 + 14 = −36 mm).
2. Cut the circular region through the part (`cad_create_hole`, `throughAll: true`).

### 6. Raised 3D Text Profile
1. On the inside pocket floor (Z = −6.0 mm), create a centered TrueType text profile (bold font such as `Barlow Condensed ExtraBold` or `Impact`, height **12 mm**, vertically centered with the lanyard hole at Y = 0, shifted right of the hole around X = +7 mm).
2. Extrude the text profile **2 mm upward (+Z)** (`cad_extrude_text`).

### 7. Part Painter (Multi-Color Appearance)
1. List available face styles (`cad_list_face_styles`).
2. Paint the main **Body** with the primary color (`cad_set_face_style`, `target: Body`).
3. Paint the inner pocket floor face a contrasting dark accent (`cad_set_face_style`, `target: Faces`).
4. Paint the raised 3D text **By Feature** in a contrasting highlight color (`cad_set_face_style`, `target: Feature`, `featureName`).

### 8. Save & Export 3D-Printable STL
1. Save the part as `NameTag.par` (`cad_save_document`).
2. Capture a 1280×720 isometric viewport render (`cad_set_camera` + `cad_capture_viewport`).
3. Export an STL mesh for 3D printing (`cad_export_model`, format `Stl`).

### 9. Synchronous Technology Direct Edits
1. Transition the part features to Synchronous mode (`cad_move_to_synchronous`).
2. **Change tag width:** Select the right outer planar end face and move it outward in +X by **+10 mm** (`cad_sync_move_faces`), verifying the X bounding box expands from 100 mm to 110 mm.
3. **Angle a short side:** Rotate the right end face about a Z axis by **10°** (`cad_sync_rotate_faces`).
4. **Move the lanyard hole:** Select the cylindrical lanyard hole face and move it by (+2 mm, +4 mm, 0) (`cad_sync_move_faces`), verifying the hole center shifts cleanly.
5. **Angle the opposite short side:** Rotate the left end face about a Z axis by **−10°** (`cad_sync_rotate_faces`).
6. Save the synchronously edited variant and verify valid solid geometry (`cad_get_bounding_box`, `cad_get_mass_properties`).
