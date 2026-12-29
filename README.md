<img src="assets/icon.svg" width="64" height="64" alt="">

# Windows Tabber

A native-feeling Windows 11 window-tabbing utility built on synchronized independent top-level windows and a lightweight `Windows.UI.Composition` tab strip.

## Status

**Phase 3 — Public Release, Installer, Auto-Updates & Compatibility Matrix.** Built on Phase 2 V1 (`AlwaysMinimized` Mode C, Tier 1 Live Glass with High Contrast / transparency-off fallback, default exclusions for `explorer.exe`, `WindowsTerminal.exe`, and `Notepad.exe` with browsers allowed, live `Ctrl`+drag ghost strip, overflow picker, icons, virtual desktops, WARP, tray controls, WinUI 3 Settings app, Pill/Underlined/Compact styles, DWM hover previews, opt-in auto-grouping rules, saved workspaces, and `Win+Alt+Space` command palette) with:
- Per-user **Inno Setup 6** installer (`%LOCALAPPDATA%\Programs\WindowsTabber`, zero UAC, unchecked Start-with-Windows option, interactive user-data prompt on uninstall) plus portable `.zip` and reproducible `scripts/build-release.ps1` / GitHub Actions workflow.
- **Authenticode & fail-closed auto-updater:** HTTPS GitHub Releases manifest check (manual only by default), streaming SHA-256 + `WinVerifyTrust` leaf-signer verification, and staged side-by-side swap with automatic rollback on failed live IPC health check.
- **Local privacy-first diagnostics:** Zero telemetry, local redacted crash logs with best-effort window restoration, and one-click **Export Diagnostics Bundle (.zip)** (window titles and profile paths redacted by default).
- **Accessibility & real-app compatibility:** Full UIA strip tree including `OverflowButtonProvider` (`IInvokeProvider`), `AutomationId`, `IsOffscreen`, and notification events; keyboard-navigable picker with screen-reader labels; explicit accessible names across all 5 WinUI 3 Settings pages; verified compatibility matrix ([docs/compatibility-matrix.md](docs/compatibility-matrix.md)).

See [docs/user-guide.md](docs/user-guide.md) for end-user instructions, [docs/compatibility-matrix.md](docs/compatibility-matrix.md) for app compatibility, [docs/release-checklist.md](docs/release-checklist.md) for release sign-off, [docs/architecture.md](docs/architecture.md) for design decisions, and [docs/progress.md](docs/progress.md) for current progress.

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
