# Distribution, Installation & Upgrade Strategy

`solidedge-mcp` is published as pre-release (`0.1.0-preview.5`) across NuGet.org, GitHub Releases (with SLSA provenance), Official MCP Registry, Scoop (`fusedmfg/scoop-bucket`), and Winget (`FusedMfg.SolidEdgeMcp`).

## 1. Distribution Channels

### Channel A: .NET Global Tool (Developers & Power Users)
`CadMcp.Server.csproj` is already configured with `PackAsTool=true`, `PackageId=FusedMfg.SolidEdgeMcp`, and `ToolCommandName=solidedge-mcp`.

- **Install:** `dotnet tool install --global FusedMfg.SolidEdgeMcp`
- **Upgrade:** `dotnet tool update --global FusedMfg.SolidEdgeMcp`
- **Uninstall:** `dotnet tool uninstall --global FusedMfg.SolidEdgeMcp`
- **Build locally:** `dotnet pack src/CadMcp.Server/CadMcp.Server.csproj -c Release -o artifacts/nupkg`

### Local Side-by-Side Dev/Workstation Install (Zero-Downtime Hot-Swap on Windows)
Because `dotnet tool update -g` cannot overwrite a locked `.exe` while an MCP client session is running `solidedge-mcp.exe` — and shared-host clients like Antigravity keep one persistent stdio MCP process across conversations — local workstation upgrades use versioned directories + an NTFS `current` junction + a permanent thin hot-swapping stdio proxy (`CadMcp.Proxy`):

```powershell
pwsh -NoProfile -File scripts/Install-Local.ps1
```

This publishes `CadMcp.Server` into `%LOCALAPPDATA%\SolidEdgeMcp\versions\<version>-<sha>\`, flips the `%LOCALAPPDATA%\SolidEdgeMcp\current` junction, installs `%LOCALAPPDATA%\SolidEdgeMcp\proxy\solidedge-mcp-proxy.exe` on first run, and prunes old unlocked versions. Point your MCP client's `command` once at `%LOCALAPPDATA%\SolidEdgeMcp\proxy\solidedge-mcp-proxy.exe`: whenever `Install-Local.ps1` flips `current`, the proxy waits until zero tool calls are in flight, transparently swaps the child `solidedge-mcp.exe` to the new version, replays `initialize`, and emits `notifications/tools/list_changed` — with zero manual MCP reload.

### Channel B: Self-Contained Windows Single-File Binary + WinGet (Zero-Runtime End Users)
For Solid Edge engineers who do not have the .NET SDK installed:

- **Publish command:**
  ```powershell
  dotnet publish src/CadMcp.Server/CadMcp.Server.csproj `
    -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
    -o artifacts/publish/win-x64
  ```
- **Install / Upgrade via Scoop:**
  - `scoop bucket add fusedmfg https://github.com/fusedmfg/scoop-bucket`
  - `scoop install solidedge-mcp` / `scoop update solidedge-mcp`
- **Install / Upgrade via WinGet (`FusedMfg.SolidEdgeMcp`, [PR #513227](https://github.com/microsoft/winget-pkgs/pull/513227)):**
  - `winget install FusedMfg.SolidEdgeMcp`
  - `winget upgrade FusedMfg.SolidEdgeMcp`
- **Optional Auto-Updater:** [Velopack](https://velopack.io/) can wrap the `win-x64` publish output into a signed Windows installer with delta updates from GitHub Releases if silent background updates are desired.

## 2. Built-in End-User CLI Commands

The `solidedge-mcp` executable runs as a pure stdio MCP server with no arguments, and provides built-in diagnostics/setup commands when invoked directly:

- `solidedge-mcp --version` — prints SemVer and .NET runtime info.
- `solidedge-mcp doctor` — verifies Windows OS, Solid Edge COM ProgID registration, running Solid Edge process, Parasolid kernel version, and writable log directory.
- `solidedge-mcp configure <claude|cursor|vscode|windsurf|codex>` — emits the exact MCP client configuration snippet pointing to the installed executable.

## 3. Logging & Diagnostics

- **Stdio Safety:** `stdout` carries pure JSON-RPC frames only. All logs route to `stderr` and a rolling daily file under `%LOCALAPPDATA%\SolidEdgeMcp\logs\solidedge-mcp-YYYYMMDD.log`.
- **Controls:**
  - `SOLIDEDGE_MCP_LOG_LEVEL` (`Trace`, `Debug`, `Information` default, `Warning`, `Error`)
  - `SOLIDEDGE_MCP_LOG_FILE` (override log directory)
- **In-Session Debugging:** AI clients can call the `cad_get_diagnostics` MCP tool at any time to inspect the last 200 STA/COM operation timings, errors, and the active log path.
