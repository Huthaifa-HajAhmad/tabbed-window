<img src="assets/icon.svg" width="64" height="64" alt="">

# Windows Tabber

A native-feeling Windows 11 window-tabbing utility built on synchronized independent top-level windows and a lightweight `Windows.UI.Composition` tab strip.

## Status

**Phase 2 — V1 (WinUI 3 Settings, Styles & Workspaces) Complete.** Builds on Phase 1 MVP (`AlwaysMinimized` Mode C, Tier 1 Live Glass with High Contrast / transparency-off fallback, default exclusions for `explorer.exe`, `WindowsTerminal.exe`, and `Notepad.exe` with browsers allowed, live `Ctrl`+drag ghost strip, overflow picker, icons, virtual desktops, WARP, and tray controls) with:
- On-demand unpackaged WinUI 3 Settings app (`WindowsTabber.Settings`, zero idle RAM when closed) connected over a same-user secured local named pipe (`%LOCALAPPDATA%\WindowsTabber\settings.json` v2 with silent v1 migration).
- Pill (36 DIP), Underlined (36 DIP), and Compact (30 DIP) tab styles, tint opacity slider, strip gap (`0..12 DIP`), global and per-tab `#RRGGBB` accents, custom tab rename, and pinned icon-only tabs.
- Non-blocking DWM thumbnail hover previews (`DwmRegisterThumbnail`) with automatic card fallback.
- Opt-in auto-grouping rules (off by default) with rule badges, undo & disable, and visual process-exclusion editor.
- Saved named workspaces (`%LOCALAPPDATA%\WindowsTabber\workspaces.json`) with restore preview checkboxes and safe non-elevated app launching.
- Searchable `Win+Alt+Space` command palette unifying tabs, actions, workspaces, and Settings.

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
