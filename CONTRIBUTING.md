# Contributing to SolidEdge-MCP

Contributions are welcome! See [docs/MODEL-BENCHMARK-AND-GAPS.md](docs/MODEL-BENCHMARK-AND-GAPS.md) for the prioritized P0/P1/P2 feature roadmap (topology queries, sketch arcs/splines, patterns/mirror, loft, 3D sweep, shell/draft/ribs, assemblies, and sheet metal).

## Guidelines

1. **No Proprietary Binaries:** Never commit Siemens Solid Edge DLLs, `.tlb` files, or proprietary SDK files. Use late-bound COM (`dynamic`) and verified enum integer constants in `SolidEdgeConstants.cs` so the solution compiles cleanly cross-platform.
2. **Keep `CadMcp.Core` Cross-Platform:** Engineering calculators (ISO/ANSI threads, gears, tolerances) and `ICadBackend` abstractions must remain pure `net10.0` with zero Windows/COM dependencies.
3. **Add Tests:** Every new engineering calculator or modeling tool should include xUnit tests in `tests/CadMcp.Tests` and, where applicable, a benchmark recipe in `tests/CadMcp.Tests/ModelLibrary/ModelRecipes.cs`.
4. **Verify Before PR:**
   ```powershell
   dotnet build SolidEdgeMcp.slnx --nologo -v q
   dotnet test SolidEdgeMcp.slnx --nologo -v q
   ```
