# SolidEdge-MCP (`FusedMfg.SolidEdgeMcp`)

Open-source Model Context Protocol (MCP) server for **Siemens Solid Edge 2026** — 206 parametric CAD, assembly, sheet metal, surfacing, convergent mesh/RE, 3D PMI, and 2D Draft tools for AI agents (Claude, Gemini, Cursor, VS Code Copilot, Windsurf, OpenAI Codex).

<!-- Official MCP Registry ownership verification -->
mcp-name: io.github.fusedmfg/solidedge-mcp

## Quick Install

```powershell
dotnet tool install -g FusedMfg.SolidEdgeMcp --prerelease
solidedge-mcp doctor
solidedge-mcp configure claude   # or: cursor | vscode | windsurf | codex
```

Requires **Windows 10/11 (x64)** with **Siemens Solid Edge 2026** installed locally. Runs 100% locally via STA-marshaled late-bound COM with zero proprietary Siemens DLL redistribution and zero network telemetry.

## Links
- Repository & Docs: https://github.com/fusedmfg/solidedge-mcp
- Windows Installer (.exe) & Releases: https://github.com/fusedmfg/solidedge-mcp/releases
- AI Client Setup: https://github.com/fusedmfg/solidedge-mcp/blob/main/docs/AI-CLIENT-SETUP.md
- Changelog: https://github.com/fusedmfg/solidedge-mcp/blob/main/CHANGELOG.md
