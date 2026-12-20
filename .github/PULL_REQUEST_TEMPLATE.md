## Summary
<!-- Briefly describe what this PR changes and why. -->

Fixes / Relates to: #

## Roadmap Alignment
- [ ] Addresses an open GitHub issue or complements [docs/SDK-COVERAGE-ROADMAP.md](docs/SDK-COVERAGE-ROADMAP.md)

## Verification & Quality Checklist
- [ ] **No proprietary binaries:** Zero Siemens Solid Edge DLLs, `.tlb`, `.exe`, or `docs/private/` files added.
- [ ] **Cross-platform core:** `CadMcp.Core` remains pure `net10.0` with no Windows/COM dependencies.
- [ ] **Tests added & passing:** `dotnet build SolidEdgeMcp.slnx -c Release` and `dotnet test SolidEdgeMcp.slnx -c Release` pass locally.
- [ ] **Backend parity:** Any new `ICadBackend` methods are implemented in both `SolidEdgeBackend` and `tests/CadMcp.Tests/ModelLibrary/RecordingCadBackend.cs`.
- [ ] **Live Solid Edge 2026 verification (if touching COM code):** Describe the live Solid Edge 2026 test(s) run with `SOLIDEDGE_LIVE_TESTS=1` and verified geometric/physical post-conditions.
- [ ] **Changelog:** Added a concise entry under `[Unreleased]` in `CHANGELOG.md` (if user-facing).

## Maintainer Review Notes
<!-- All external PRs are reviewed by @fusedmfg for security, code quality, and roadmap fit before merge. -->
