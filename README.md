<img src="assets/icon.svg" width="64" height="64" alt="">

# Windows Tabber

A native-feeling Windows 11 window-tabbing utility built on synchronized independent top-level windows and a lightweight `Windows.UI.Composition` tab strip.

## Status

**Phase 0 — Vertical Proof.** Validating inactive-tab behavior (Modes A/B/C), non-activating backdrop tiers, drag smoothness, UI Automation, crash recovery, and Native AOT compatibility before building MVP features.

See [docs/architecture.md](docs/architecture.md) for locked design decisions, [AGENTS.md](AGENTS.md) for repository rules, and [docs/progress.md](docs/progress.md) for current progress.

## Prerequisites

- Windows 11 (x64) with Windows SDK `10.0.26100.0`
- .NET 10 SDK (pinned in `global.json`)
- Visual Studio Build Tools 2022 (optional, required for Native AOT publish)

## Build & Test

```powershell
# Build the solution
dotnet build WindowsTabber.sln -c Release

# Run unit and integration tests
dotnet test WindowsTabber.sln -c Release
```

## Phase 0 Visual Demo & Benchmarks

```powershell
# Launch the interactive demo stage (toggle Modes A/B/C and Backdrops 1/2/3 live)
dotnet run --project src/WindowsTabber.Agent -c Release -- --demo

# Run Phase 0 automated benchmarks and probes
dotnet run --project tests/WindowsTabber.Bench -c Release
```
