# Tabbed Window — Project Guide

Tabbed Window adds a clean, browser-style tab strip above normal Windows 11 application windows without reparenting or injecting code into other apps.

## Project Guidance

- [Design principles](docs/design-principles.md) — Read when two options compete, or when a change affects safety, defaults or visual style.
- [Project goals](docs/project-goals.md) — Read before adding a feature or changing scope. Compare benchmark numbers before and after any change to speed, memory or dragging.
- [Roadmap](docs/roadmap.md) — Read to find what comes next.

## Project Map

- `src/TabbedWindow.Core` (`net10.0`) — Pure state reducer, window identity, and geometry math. Zero Win32 or OS dependencies.
- `src/TabbedWindow.Platform` (`net10.0-windows10.0.26100.0`) — Win32 window inspection, event hooks (`SetWinEventHook`), non-blocking window placement, DPI helpers, and the crash-recovery journal (`CsWin32`).
- `src/TabbedWindow.Strip` (`net10.0-windows10.0.26100.0`) — Plain Win32 non-activating strip window rendered with `Windows.UI.Composition`, Direct2D/DirectWrite text, three-tier backdrop support, and a UI Automation provider.
- `src/TabbedWindow.Agent` (`net10.0-windows10.0.26100.0`) — Single-UI-thread process that wires Core, Platform, and Strip together, with CLI flags for Phase 0 testing and demo runs.
- `tests/TabbedWindow.Core.Tests` — Deterministic unit tests and seeded random-sequence property tests for `Core`.
- `tests/TabbedWindow.FixtureApp` — Controllable Win32 test window (minimum size, translucency, close refusal, simulated hang, ready file).
- `tests/TabbedWindow.Integration.Tests` — Real-desktop HWND tests (grouping, hung app responsiveness, UI Automation, forced-kill crash recovery).
- `tests/TabbedWindow.Bench` — Automated benchmark and probe harness (modes A/B/C, idle CPU, memory, drag lag, 1,000-cycle leak check, backdrop tiers, Native AOT check).

## Non-Negotiable Win32 Safety Rules

1. **Never reparent foreign windows.** Do not call `SetParent` or apply `WS_CHILD` to another app's window.
2. **Never hijack window ownership.** Do not set `GWLP_HWNDPARENT` on another app's window to point at our process.
3. **Never hide or park foreign windows.** Do not call `ShowWindow(SW_HIDE)`, move windows offscreen, or alter another app's opacity.
4. **Never block on foreign windows.** Always use `SWP_ASYNCWINDOWPOS` and `ShowWindowAsync`. Do not call blocking `SendMessage` (such as `WM_GETTEXT`) on another app's HWND.
5. **No DLL injection.** Use out-of-process `SetWinEventHook` only.
6. **Elevated apps are excluded.** Respect Windows privilege isolation (UIPI); refuse elevated windows cleanly without failing.
7. **Always validate full window identity.** Use `(Hwnd, Pid, ProcessStartTicksUtc)` when reattaching after a restart because Windows reuses HWNDs.

## Code & Style Rules

- Keep files `<= 300` lines, functions `<= 50` lines, and cyclomatic complexity `<= 10`.
- Validate unknown inputs once at the owning boundary and pass typed values inward.
- Avoid `try`/`catch` except at real external OS/process boundaries where failure is expected and handled.
- Write plain-English comments a non-native reader understands on the first read; explain technical terms the first time they appear.
- Do not add speculative abstractions or single-use helpers unless they hide a complex Win32/COM boundary.
- Treat warnings as errors (`TreatWarningsAsErrors=true` in `Directory.Build.props`).

## Testing & Verification Workflow

- **TDD by default:** Write a failing test in `TabbedWindow.Core.Tests` first, run `dotnet test`, confirm it fails for the expected reason, write minimal code to pass, then refactor. Skip TDD only for clear hinges (config files, generated bindings, thin exploratory OS spikes) and note the reason in `docs/progress.md`.
- **Full-log verification:** Never judge pass/fail from filtered or piped output. Redirect full command output to `artifacts/logs/<name>.log`, then inspect the exit code and summary.
- **UI & visual decisions:** Pause and ask the project owner before locking visual styling, backdrop feel, or inactive-tab behavior.

## Common Commands

```powershell
# Build entire solution
dotnet build TabbedWindow.sln -c Release > artifacts\logs\build.log 2>&1

# Run all tests (unit + real-desktop integration)
dotnet test TabbedWindow.sln -c Release > artifacts\logs\test.log 2>&1

# Run Phase 0 visual demo
dotnet run --project src/TabbedWindow.Agent -c Release -- --demo --inactive-mode A --backdrop 1

# Run Phase 0 benchmarks and probes
dotnet run --project tests/TabbedWindow.Bench -c Release
```
