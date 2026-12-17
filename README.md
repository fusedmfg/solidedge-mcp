# SolidEdge-MCP (.NET 10)

[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)
[![.NET 10](https://img.shields.io/badge/.NET-10.0-512BD4.svg)](https://dotnet.microsoft.com/)

An open-source **Model Context Protocol (MCP)** server for **Siemens Solid Edge** built on modern cross-platform **.NET 10**, featuring built-in **ISO & ANSI thread and involute gear engineering engines**, STA-marshaled COM automation, lossless **Parasolid (`.x_t` / `.x_b`)** interchange, and a multi-domain CAD benchmark test library.

* **AI Client Setup Guide (Gemini, Claude, Grok, OpenAI, Copilot):** [docs/AI-CLIENT-SETUP.md](docs/AI-CLIENT-SETUP.md)
* **Benchmark Model Library & Feature Gap Matrix:** [docs/MODEL-BENCHMARK-AND-GAPS.md](docs/MODEL-BENCHMARK-AND-GAPS.md)

---

## Architecture

| Project | Target | Description |
| :--- | :--- | :--- |
| `src/CadMcp.Core` | `net10.0` (cross-platform) | Backend-agnostic `ICadBackend` contract, DTOs, **ISO 68-1/261 & ANSI/ASME B1.1 thread engine**, and **ISO 53 / ANSI AGMA 2001 involute spur & helical gear generator**. |
| `src/CadMcp.SolidEdge` | `net10.0` (Windows COM at runtime) | Dedicated STA-thread COM dispatcher (`SolidEdgeSession`) and `SolidEdgeBackend` using late-bound COM (zero proprietary Siemens DLLs redistributed). |
| `src/CadMcp.Server` | `net10.0` | Official `ModelContextProtocol` stdio MCP server exposing **56 CAD & engineering tools**. |
| `tests/CadMcp.Tests` | `net10.0` | xUnit suite covering ISO/ANSI thread math, involute gear geometry, MCP tool discovery, and **18 multi-domain CAD benchmark models** (with opt-in live Solid Edge execution). |

---

## Tool Catalog (56 MCP Tools)

* **Session & Documents (7):** `cad_connect`, `cad_status`, `cad_new_part`, `cad_open_document`, `cad_save_document`, `cad_close_document`, `cad_list_documents`
* **3D Parametric Modeling (10):** `cad_extrude_box`, `cad_extrude_cylinder`, `cad_extrude_polygon`, `cad_extrude_slot`, `cad_extrude_spline`, `cad_revolve_profile`, `cad_create_hole`, `cad_fillet_all_edges`, `cad_chamfer_all_edges`, `cad_list_features`
* **Topology Query, Selective Finishing & Patterns (7):** `cad_query_faces`, `cad_query_edges`, `cad_fillet_edges`, `cad_chamfer_edges`, `cad_circular_pattern`, `cad_linear_pattern`, `cad_mirror_features`
* **Advanced Solid Features (6):** `cad_loft_profiles`, `cad_sweep_profile`, `cad_shell_body`, `cad_add_draft`, `cad_add_rib`, `cad_create_datum_plane`
* **ISO & ANSI Engineering (5):**
  * `cad_calculate_thread`, `cad_list_standard_threads`, `cad_create_thread` — ISO 68-1/261 Metric (`M1.6`–`M64`, coarse & fine) and ANSI/ASME B1.1 Unified (`#0-80`–`2"-12`, UNC/UNF/UNEF), including **true 3D physical helical threads**.
  * `cad_calculate_gear`, `cad_create_gear` — ISO 53 / DIN 3960 (Module) and ANSI / AGMA 2001 (Diametral Pitch) exact **involute spur and helical gears** with pressure angle, helix angle, profile shift, backlash, center bore, and DIN 6885 keyways.
* **Assemblies, Sheet Metal & 2D Drawings (11):** `cad_new_assembly`, `cad_add_occurrence`, `cad_list_occurrences`, `cad_add_mate`, `cad_new_sheet_metal`, `cad_add_sheet_metal_tab`, `cad_add_sheet_metal_flange`, `cad_export_flat_pattern_dxf`, `cad_new_draft`, `cad_add_drawing_views`, `cad_export_drawing_pdf`
* **Variables & Expressions (3):** `cad_list_variables`, `cad_set_variable`, `cad_add_variable`
* **Inspection & Interchange (7):** `cad_export_parasolid` (lossless `.x_t` / `.x_b`), `cad_export_model` (STEP / STL / 3MF / IGES / OBJ / DXF), `cad_import_model`, `cad_get_mass_properties`, `cad_get_bounding_box`, `cad_set_camera`, `cad_capture_viewport`

---

## Quick Start

```powershell
# Build & run cross-platform unit tests + 12-model benchmark dry-run
dotnet build SolidEdgeMcp.slnx --nologo -v q
dotnet test SolidEdgeMcp.slnx --nologo -v q

# Optional: run all 12 benchmark models live in Solid Edge 2026
$env:SOLIDEDGE_LIVE_TESTS = "1"
dotnet test SolidEdgeMcp.slnx --filter LiveSolidEdge_RunFullModelLibrary_WhenEnabled
```

See [docs/AI-CLIENT-SETUP.md](docs/AI-CLIENT-SETUP.md) for copy-paste configuration snippets for **Gemini**, **Claude**, **OpenAI**, **GitHub Copilot**, and **Grok**.

---

## License & Trademark Notice

Licensed under the [MIT License](LICENSE) — Copyright (c) 2026 **FusedMfg**.

*Siemens, Solid Edge, and Parasolid are trademarks or registered trademarks of Siemens Digital Industries Software Inc. This project is an independent open-source MCP server and is not affiliated with, sponsored by, or endorsed by Siemens.*
