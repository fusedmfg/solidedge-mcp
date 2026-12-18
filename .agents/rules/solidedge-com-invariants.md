---
description: Solid Edge 2026 COM automation invariants, live-test serialization, and hygiene rules for solidedge-mcp.
---

# Solid Edge MCP Project Invariants

## 1. Reflection & Live Spike Before New COM APIs
Before implementing any new Solid Edge COM surface, inspect the installed interop assemblies under `C:\Program Files\Siemens\Solid Edge 2026\Program\interop.SolidEdge*.dll` and run a minimal live `pwsh` probe to confirm exact enum values, `[opt]` defaults, and ownership semantics before editing `src/`.

## 2. Verified Solid Edge 2026 COM Traps (Do Not Repeat)
- **`SAFEARRAY(VT_DISPATCH)` methods** (`AddFiniteExtrudedProtrusion`, `AddFiniteRevolvedProtrusion`, `Helix*.AddFinite`, `Patterns.Add`, `WebNetworks.Add`): always use `ComInterop.ToDispatchArray` + `ComInterop.InvokeByRef`, never raw `object[]`.
- **Optional COM arguments**: never pass `Type.Missing` in C# `dynamic` calls; omit trailing `[opt]` args or use `ComInterop.Invoke`.
- **Topology geometry types**: read `face.Geometry.Type` / `edge.Geometry.Type` for `GNTTypePropertyConstants` (not `GeometryForm`, which returns small ints like `9` for Planar).
- **Sketching on planar faces**: `Profiles.Add(face)` throws `InvalidCastException`; use `doc.RefPlanes.AddParallelByDistance(face, offsetM, side)` (distance `0.0` works for coincident faces).
- **Named global datum planes**: pass `Local = false` (6th arg) to `RefPlanes.AddParallelByDistance`; omitting `Local` creates an unnamed read-only local plane.
- **`AddNormalToCurve` sweeps**: create the sweep path inside `doc.Sketches.Add().Profiles.Add(...)` (not `doc.ProfileSets.Add()`) and pass `igCurveStart = 14`, `igPivotStart = 3`.
- **Viewport PNG capture**: `View.SaveAsImage` writes a blank ~4.3 KB PNG when Solid Edge is hidden or minimized; ensure visibility via `SW_SHOWNOACTIVATE` + `ScreenUpdating = true` + `ActiveWindow.Activate()` + `Fit()`/`Update()`/`DoIdle()` and restore prior window state in `finally`.
- **Feature failure validation**: Always call `ReferenceResolver.ValidateFeatureStatus` (`Feature.Status(null) == igFeatureFailed (1216476311)`) after every feature-creation call; Solid Edge frequently returns a COM feature object without throwing when Parasolid fails to compute geometry.
- **CCW closed profiles**: Normalize polygons, obround slots, and closed B-splines to CCW winding so `ProfileSide = igLeft (1)` is always interior.
- **Tapped holes (`HoleDataCollection.Add`)**: Solid Edge's default ISO Metric hole table keys on `"M5"`/`"M6"` (not `"M5x0.8"`). Set `holeData.ThreadDataByDescription` so blind tapped holes `< M9` populate internal defaults; if unrecognized (`HoleDiameter <= 0`), recreate `HoleData` cleanly without setting `ThreadDataByDescription`. `Holes.AddFiniteEx`/`AddThroughAllEx` only support `igRight (2)` (`Positive`) and `igLeft (1)` (`Negative`), not `igSymmetric`.
- **Sheet Metal globals & flanges**: Use `doc.SetGlobalParameter(seSheetMetalGlobalMaterialThickness=4 / BendRadius=5 / NeutralFactor=8, valueM)` rather than `Variables.Edit("Material_Thickness", ...)`. Use Synchronous mode (`SeModelingModeSynchronous = 1`) + `model.Flanges.AddSync(edge, signedLenM)` for flanges (`SaveAsFlatDXFEx` works cleanly on Synchronous sheet metal).
- **Materials (`MatTable`)**: `app.GetMaterialTable().GetMaterialList` throws `E_NOTIMPL` in Solid Edge 2026; enumerate via `GetMaterialLibraryList` + `GetMaterialListFromLibrary` and assign via `ApplyMaterialToDoc`. Property values return SI units (`seDensity=23` kg/m³, `seModulusElasticity=27` Pa, `seYieldStress=29` Pa).
- **Custom properties (`doc.Properties("Custom")`)**: Calling `prop.Delete()` on an unsaved document leaves a tombstone with `Name == ""` without decrementing `Count`; always skip empty-name entries during enumeration.
- **BodyCheck (`Model.Get*OfBody`)**: `GetFaultsOfBody`, `GetSliverFacesOfBody`, `GetShorterEdgesOfBody`, `GetSmallFacesOfBody`, and `GetSpikeFacesOfBody` require exact typed `SAFEARRAY` out-params via `InvokeByRef` (`DispatchWrapper[]` for `VT_DISPATCH`, `int[]` for `VT_I4`, `double[]` for `VT_R8`); passing `null` or `object[]` fails with `NullReferenceException` / `DISP_E_TYPEMISMATCH`.
- **Multi-body & Booleans**: `doc.Models.AddBody(igPartType=1, name)` activates a pending body; `Models.Count` increments only after the next base extrusion (`doc.Models.AddFiniteExtrudedProtrusion`), and prior `Model` refs may invalidate (re-fetch `doc.Models.Item(i)`). `Model.BooleanFeatures.Add(count, DispatchWrapper[] of tool.Body, op)` takes `Model.Body` (NOT `Model`).
- **3D B-splines (`BSplineCurves3D.AddByPoints`)**: `ArraySize` is the **number of 3D points**, not the flat `double[]` length (`3 * pointCount`).
- **Body scaling (`ScaleBodyFeatures.Add`)**: 6th argument `RefKeyPoint` is `MarshalAs(IDispatch)`; pass `ComInterop.NullDispatch` when no reference keypoint is supplied (omitting or passing `Type.Missing` fails with `DISP_E_TYPEMISMATCH`).
- **Sheet Metal `BendTable` & Ordered features**: `doc.BendTable` throws `ArgumentException` (`E_INVALIDARG`) when `doc.Models.Count == 0` — always check `Models.Count > 0` first. `Hems.Add`, `Jogs.AddFinite`, and `Models.AddBaseContourFlange` require Ordered mode (`SeModelingModeOrdered = 2`); `AddBaseContourFlange` requires `Relations2d.AddKeypoint` between consecutive polyline segments so bends form.
- **Assembly interference (`CheckInterference2`)**: Requires `ComInterop.InvokeByRef` on `[1, 2, 9, 10, 11, 12, 13]` (plus `[5]` for `Set1VsSet2`) with `ToDispatchArray` for `Set1`/`Set2`.
- **Assembly axial mates, grounding, AutoExplode & configurations**: Newly added occurrences are auto-grounded (`igGroundRelation3d = 1959028688` in `occ.Relations3d`); delete the `GroundRelation3d` on `occ2` before `Relations3d.AddAxial` so it snaps coaxially (`Status = 1` = satisfied). `AssemblyDocument.AutoExplode` requires 6 args with `InvokeByRef` on `[3]` (`ErrorCode`) and `ComInterop.NullDispatch` for arg 5 (`Subassembly`). `AssemblyDocument.Configurations.Add` throws `STG_E_ACCESSDENIED` on unsaved assemblies (save `.asm` first so `.cfg` can be written).
- **DeleteFaces, Sheet Metal Louvers & Unbend/Rebend**: `Model.DeleteFaces.Add` / `AddNoHeal` requires a `SolidEdgeGeometry.Faces` collection (e.g. `feature.Faces(IgQueryAll)`), NOT a raw `Face` or `DispatchWrapper[]`. `Model.Louvers.Add` requires the open-line sketch profile to lie on a coincident planar sheet face (`RefPlanes.AddParallelByDistance(zNormalFace, 0, IgRight)`), and explicit `SeLouverRound`/`SeLouverNoRound`. `Model.Unbends.Add(refFace, bendFace)` flattens bends in Ordered mode; `Model.Rebends.Add` requires a face from `latestUnbend.Faces(IgQueryAll)`.
- **Draft multi-sheet, detail & section views**: Filter `draft.Sheets` by `Sheet.SectionType == igWorkingSection (0)` to exclude background sheets; call `Sheets.AddSheet` via `ComInterop.Invoke` when passing `Type.Missing` for an auto-named sheet. Section views are created via `parentView.CuttingPlanes.Add()` → `cp.Profile.Lines2d.AddBy2Points(...)` → `cp.CreateView()` → `secView.SetOrigin(...)` (on `DrawingView`, not `Sheet`). `HoleTables2.Add` throws `E_UNEXPECTED` without pre-saved table templates.
- **Tier 4 Surfacing, Sheet Metal & Draft II**:
  - `LoftedSurfaces.Add` requires `ComInterop.ToDispatchArray(sections)`, `int[]` of `IgProfileBasedCrossSection (48)`, `Origins` as `object[]` of `double[2]` (`OriginOnCurveM`), and `IgNone (44)` (NOT `0`) for start/end extent & tangent types.
  - `SweptSurfaces.AddEx` requires `ComInterop.InvokeByRef` on `[1, 4, 7]` (`TraceCurves`, `CrossSections`, `OriginRefs`) with `ToDispatchArray` and `IgNone (44)` extent types.
  - `StitchSurfaces.Add` takes `InvokeByRef` on `[1]` with `ToDispatchArray(surfaceFeatures)`. `TrimSurfaces.Add` lives on `ConstructionModel` (`doc.Constructions.Item(index).TrimSurfaces`) — note `ConstructionModel` has no `.Name` property, and `Add(1, ref ToDisp(refPlane), igTSLeft=1 / igTSRight=2)` trims cleanly with a `RefPlane`.
  - `CloseCorners.Add` uses `CloseCornerFeatureConstants` (`seCloseCornerCloseFaces = 1`, `seCloseCornerTreatmentOff = 3..9`), NOT `FeaturePropertyConstants`; `Etches.Add(profile)` stores features in `model.Etches` (not `model.Features`); `Model.Beads.Add` consistently returns `E_FAIL (0x80004005)` over late-bound COM in Solid Edge 2026 (falsified dead end).
  - `DraftDocument.Tables.Add()` populates via `Columns.Add(1, false)` / `Columns.Add(c, true)`, `Rows.Add(1, false)` / `Rows.Add(r, true)`, `Cell(r, c).value`, `SetOrigin(xM, yM)`, and `Update()`.

## 3. Live Test & Verification Hygiene
- Every live Solid Edge test class MUST be decorated with `[Collection("SolidEdgeLive")]` so xUnit never runs concurrent tests against the singleton Solid Edge COM process.
- Assert physical post-conditions (`Body != null`, `VolumeCubicMm > 0`, bounding-box deltas, PNG `FileSizeBytes > 8000`) — never rely solely on "no exception thrown".
- Do not mask failed topology/feature queries with silent hardcoded fallback indices in live tests.

## 4. Architecture & Hygiene
- Keep `stdout` strictly pure JSON-RPC; route all logging to `stderr` + `RollingFileLoggerProvider`.
- Never commit or reference `docs/private/` in tracked files.
