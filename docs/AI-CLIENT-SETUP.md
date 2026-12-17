# Installing & Using SolidEdge-MCP Across All Major AI Stacks

This guide covers installing `SolidEdge-MCP` on Windows (for full Solid Edge 2026 COM modeling) or macOS/Linux (for cross-platform ISO/ANSI thread & involute gear calculation tools) and connecting it to **Google Gemini**, **Anthropic Claude**, **OpenAI**, **GitHub Copilot**, and **xAI Grok**.

---

## 1. Prerequisites & Installation

### Requirements
* **.NET 10 SDK** (or newer): [https://dotnet.microsoft.com/download](https://dotnet.microsoft.com/download)
* **Siemens Solid Edge** (2024 / 2025 / 2026) on **Windows 10/11** for 3D CAD modeling & Parasolid export.

### Option A — Publish a Fast Standalone Executable (Recommended)

Publishing a release executable eliminates `dotnet run` build latency when AI clients start the MCP server:

```powershell
git clone https://github.com/fusedmfg/solidedge-mcp.git
cd solidedge-mcp
dotnet publish src/CadMcp.Server/CadMcp.Server.csproj -c Release -r win-x64 --self-contained false -o C:\tools\solidedge-mcp
```

Your MCP server executable is now:
```text
C:\tools\solidedge-mcp\CadMcp.Server.exe
```

*(For a zero-runtime-dependency binary, pass `--self-contained true -p:PublishSingleFile=true`.)*

### Option B — Run Directly from Source

```powershell
dotnet run --project C:\source\solidedge-mcp\src\CadMcp.Server\CadMcp.Server.csproj --no-build
```

---

## 2. Google Gemini

### A. Gemini CLI (`~/.gemini/settings.json`)

Add `solidedge` under `mcpServers` in `%USERPROFILE%\.gemini\settings.json`:

```json
{
  "mcpServers": {
    "solidedge": {
      "command": "C:\\tools\\solidedge-mcp\\CadMcp.Server.exe",
      "args": []
    }
  }
}
```

Verify inside Gemini CLI:
```text
/mcp
```

### B. Google Antigravity

Open **MCP Servers → Manage MCP Servers → View raw config** (`mcp_config.json`) and add:

```json
{
  "mcpServers": {
    "solidedge": {
      "command": "C:\\tools\\solidedge-mcp\\CadMcp.Server.exe",
      "args": []
    }
  }
}
```

### C. Gemini API / Google ADK (Python)

```python
from google.adk.tools.mcp_tool.mcp_toolset import MCPToolset, StdioServerParameters

tools, exit_stack = await MCPToolset.from_server(
    connection_params=StdioServerParameters(
        command=r"C:\tools\solidedge-mcp\CadMcp.Server.exe",
        args=[],
    )
)
```

---

## 3. Anthropic Claude

### A. Claude Desktop (`claude_desktop_config.json`)

Edit `%APPDATA%\Claude\claude_desktop_config.json`:

```json
{
  "mcpServers": {
    "solidedge": {
      "command": "C:\\tools\\solidedge-mcp\\CadMcp.Server.exe",
      "args": []
    }
  }
}
```

Restart Claude Desktop. You will see **30 tools** listed under the MCP tools (hammer/slider) icon.

### B. Claude Code CLI

Register directly from PowerShell:

```powershell
claude mcp add solidedge -- C:\tools\solidedge-mcp\CadMcp.Server.exe
```

Verify:
```powershell
claude mcp list
```

---

## 4. OpenAI (Codex CLI & OpenAI Agents SDK)

### A. OpenAI Codex CLI (`~/.codex/config.toml`)

Add to `%USERPROFILE%\.codex\config.toml`:

```toml
[mcp_servers.solidedge]
command = "C:\\tools\\solidedge-mcp\\CadMcp.Server.exe"
args = []
```

### B. OpenAI Agents SDK (Python)

```python
from agents import Agent, Runner
from agents.mcp import MCPServerStdio

async with MCPServerStdio(
    params={
        "command": r"C:\tools\solidedge-mcp\CadMcp.Server.exe",
        "args": [],
    }
) as cad_mcp:
    agent = Agent(
        name="CAD Engineer",
        instructions="Design mechanical parts in Solid Edge using the CAD MCP tools.",
        mcp_servers=[cad_mcp],
    )
    result = await Runner.run(agent, "Create an ISO 24-tooth module 2.0 spur gear with a 16mm bore and DIN 6885 keyway, then export to C:\\temp\\gear.x_t.")
    print(result.final_output)
```

### C. ChatGPT Desktop / Remote Responses API
ChatGPT's cloud Responses API requires a remotely reachable Streamable HTTP MCP endpoint. For local desktop Solid Edge automation, use **Codex CLI** or **OpenAI Agents SDK** locally over stdio (above).

---

## 5. GitHub Copilot

### A. VS Code (Workspace `.vscode/mcp.json` or User `mcp.json`)

Create `.vscode/mcp.json` in your workspace (or run **MCP: Open User Configuration** in the Command Palette):

```json
{
  "servers": {
    "solidedge": {
      "type": "stdio",
      "command": "C:\\tools\\solidedge-mcp\\CadMcp.Server.exe",
      "args": []
    }
  }
}
```

Open **GitHub Copilot Chat**, switch to **Agent Mode**, and click the **Tools** icon to verify `solidedge` tools are enabled.

### B. Visual Studio 2022 / 2026 (`.mcp.json`)

Place `.mcp.json` in your solution root or `%USERPROFILE%\.mcp.json`:

```json
{
  "servers": {
    "solidedge": {
      "type": "stdio",
      "command": "C:\\tools\\solidedge-mcp\\CadMcp.Server.exe",
      "args": []
    }
  }
}
```

---

## 6. xAI Grok

xAI Grok models (`grok-3`, `grok-4`, `grok-code-fast`) support standard MCP tool-calling through any MCP-capable IDE/CLI or via the OpenAI-compatible xAI API endpoint (`https://api.x.ai/v1`).

### A. Cursor / Windsurf / Cline / Continue with Grok API Key

1. Configure your provider in Cursor, Windsurf, Cline, or Continue to use **xAI (`https://api.x.ai/v1`)** with your `XAI_API_KEY`.
2. Add the stdio MCP server in your client's MCP config (e.g., `.cursor/mcp.json` or Cline `cline_mcp_settings.json`):

```json
{
  "mcpServers": {
    "solidedge": {
      "command": "C:\\tools\\solidedge-mcp\\CadMcp.Server.exe",
      "args": []
    }
  }
}
```

### B. Programmatic Grok + MCP (Python via OpenAI Agents SDK pointed at xAI)

```python
import os
from openai import AsyncOpenAI
from agents import Agent, Runner, OpenAIChatCompletionsModel
from agents.mcp import MCPServerStdio

xai_client = AsyncOpenAI(
    api_key=os.environ["XAI_API_KEY"],
    base_url="https://api.x.ai/v1",
)

async with MCPServerStdio(
    params={"command": r"C:\tools\solidedge-mcp\CadMcp.Server.exe", "args": []}
) as cad_mcp:
    agent = Agent(
        name="Grok CAD Engineer",
        model=OpenAIChatCompletionsModel(model="grok-3", openai_client=xai_client),
        mcp_servers=[cad_mcp],
    )
    res = await Runner.run(agent, "Calculate an M12x1.75 ISO bolt and model a 35mm hex bolt in Solid Edge.")
    print(res.final_output)
```

---

## 7. Example Prompts to Try First

1. **ISO Spur Gear + Parasolid Export:**
   > "Connect to Solid Edge, create a new part, and build an ISO 53 spur gear with 24 teeth, module 2.0 mm, 20° pressure angle, 16 mm face width, a 16 mm center bore, and a DIN 6885 keyway. Report the mass in steel and export a Parasolid `.x_t` to `C:\temp\spur_24t_m2.x_t`."

2. **ANSI Helical Gear:**
   > "Calculate the center distance for a pair of ANSI 12 DP helical gears (18T and 36T, 15° helix angle), then model the 18-tooth pinion in Solid Edge with a 10 mm bore."

3. **Physical 3D ISO & ANSI Threads:**
   > "Model an M10x1.5 external physical 3D threaded shaft 25 mm long, capture an isometric screenshot to `C:\temp\m10_bolt.png`, and export to `.x_t`."
   > "Create a 1/4-20 UNC hex nut with true 3D internal helical threads."

4. **NEMA-17 Mounting Plate:**
   > "Build a 42x42x6 mm NEMA-17 stepper motor plate with a 22 mm center pilot bore, four M3 counterbored mounting holes at ±15.5 mm, and 1 mm edge fillets. Export STEP and Parasolid."
