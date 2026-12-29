<img src="assets/icon.svg" width="64" height="64" alt="">

# Windows Tabber

A native-feeling Windows 11 window-tabbing utility built on synchronized independent top-level windows and a lightweight `Windows.UI.Composition` tab strip.

## Status

**Phase 1 — MVP (Daily Use) Complete.** Ships with Mode C (`AlwaysMinimized`), Tier 1 Live Glass (auto solid fallback for High Contrast / transparency off), flush `36 DIP` strip (`stripGapDips` configurable in `%LOCALAPPDATA%\WindowsTabber\settings.json`), default exclusions for `explorer.exe`, `WindowsTerminal.exe`, and `Notepad.exe` (web browsers allowed by default), live `Ctrl`+drag ghost-strip preview, tab reorder/tear-off/overflow picker, non-blocking app icons, modal/minimize/maximize/Snap/virtual-desktop/WARP fundamentals, `Win+Alt` global hotkeys, and system tray controls.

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
