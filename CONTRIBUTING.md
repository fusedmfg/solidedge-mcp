# Contributing to SolidEdge-MCP

Thank you for your interest in **SolidEdge-MCP**! Please read this guide before opening an issue or pull request.

## Contribution & Review Policy

- **Maintainer-Gated Merges:** All pull requests are reviewed and merged exclusively by the project maintainer (`@fusedmfg`). Every PR is evaluated for:
  1. **Security & Trust:** No obfuscated code, unexpected network calls, telemetry, or unsafe file/COM side effects.
  2. **Code Quality & Verification:** Strict input validation, COM post-condition checks, and automated tests.
  3. **Roadmap Fit:** Changes should resolve an open issue or clearly complement [docs/SDK-COVERAGE-ROADMAP.md](docs/SDK-COVERAGE-ROADMAP.md).
- **Becoming a Contributor:** Before starting large features, open an issue (or comment on an existing roadmap issue) to align on scope and get explicit approval from `@fusedmfg`.

## Engineering Guidelines

1. **No Proprietary Binaries:** Never commit Siemens Solid Edge DLLs, `.tlb` files, executables, or proprietary SDK files (enforced by CI). Use late-bound COM (`dynamic`) and verified enum integer constants in `src/CadMcp.SolidEdge/SolidEdgeConstants.cs` so the solution compiles cleanly cross-platform.
2. **Keep `CadMcp.Core` Cross-Platform:** Engineering calculators (ISO/ANSI threads, gears, tolerances) and `ICadBackend` abstractions must remain pure `net10.0` with zero Windows/COM dependencies.
3. **Strict COM Post-Conditions:** Never treat "no COM exception thrown" as success. Validate feature health (`ReferenceResolver.ValidateFeatureStatus`), mate status (`ValidateRelationStatus`), non-empty file exports (`EnsureNonEmptyFile`), and geometric read-backs.
4. **Tests & Parity:**
   - Add headless xUnit tests in `tests/CadMcp.Tests` for all validation, geometry math, parsers, and MCP tool wiring.
   - Implement any new `ICadBackend` methods in `tests/CadMcp.Tests/ModelLibrary/RecordingCadBackend.cs`.
   - For Solid Edge COM changes, add `[Trait("Category", "LiveSolidEdge")]` tests decorated with `[Collection("SolidEdgeLive")]` and verify them against Solid Edge 2026 (`$env:SOLIDEDGE_LIVE_TESTS='1'`).
5. **Changelog:** Add a concise bullet under `[Unreleased]` in [CHANGELOG.md](CHANGELOG.md) for user-facing changes.

## Local Verification Before Opening a PR

```powershell
# Headless build & unit tests (must pass on Windows and Linux CI)
dotnet build SolidEdgeMcp.slnx -c Release --nologo -v q
dotnet test SolidEdgeMcp.slnx -c Release --no-build --nologo -v q

# Optional live Solid Edge 2026 integration test (Windows with Solid Edge 2026 installed)
$env:SOLIDEDGE_LIVE_TESTS = '1'
dotnet test tests/CadMcp.Tests/CadMcp.Tests.csproj --filter "FullyQualifiedName~YourTestClass" --nologo -v q
```

## Security

Please report security issues privately per [SECURITY.md](SECURITY.md) rather than in public issues or PRs.
