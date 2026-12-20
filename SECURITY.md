# Security Policy

## Supported Versions

Only the latest preview/release of **SolidEdge-MCP** (`v0.1.0-preview.*`) is actively supported with security updates.

## Security Model & Scope

SolidEdge-MCP is a **local-only Windows stdio MCP server** that automates a locally installed Siemens Solid Edge 2026 process via late-bound COM. It does not listen on network sockets, upload geometry to external servers, or redistribute Siemens binaries.

Because MCP tools read/write local CAD files and invoke COM APIs on behalf of the user's AI client, please report any of the following privately:
- Path traversal or unintended file overwrite/deletion outside caller-specified paths
- Command injection, unsafe deserialization, or arbitrary code execution via malformed CAD/3MF/JSON inputs
- Supply-chain, installer, or dependency vulnerabilities

## Privacy Policy

**SolidEdge-MCP** is a 100% local stdio Model Context Protocol (MCP) server. This program will not transfer any information to other networked systems unless specifically requested by the user or the person installing or operating it. It collects no telemetry, analytics, crash reports, or CAD geometry, and makes no outbound network connections.

## Reporting a Vulnerability

**Please do not open a public GitHub issue for security vulnerabilities.**

Instead, report vulnerabilities privately via **GitHub Private Vulnerability Reporting** (`Security` tab → `Report a vulnerability` on [fusedmfg/solidedge-mcp](https://github.com/fusedmfg/solidedge-mcp/security/advisories/new)).

You can expect an initial acknowledgement within **72 hours** and coordinated disclosure once a fix is verified and released.
