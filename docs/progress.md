# Progress

## Milestone 1: Step 0 & Phase 0 (Vertical Proof)

- [x] **Step 0.1** — Install `.NET 10 SDK` (`10.0.405`) via `winget` and verify `dotnet --list-sdks`
- [x] **Step 0.2** — Repository DX/AX foundation (`.gitignore`, `global.json`, `Directory.Build.props`, `Directory.Packages.props`, `.editorconfig`, `AGENTS.md`, `LICENSE`, `docs/`, `README.md`)
- [x] **Step 0.3** — Create `WindowsTabber.sln` and 8 projects
- [x] **Phase 0.1** — `WindowsTabber.Core` (strict TDD: RED verified in `artifacts/logs/core-red.log`, `demo-core-red.log`, and `review-fix-core-red.log`; GREEN `33/33` passed in `artifacts/logs/final-test.log`)
- [x] **Phase 0.2** — `WindowsTabber.Platform` (`CsWin32`, out-of-process hooks incl. minimize events, `SetWindowPlacement` non-activating restore with destination-monitor offset and preserved flags, cached frame margins, `WS_EX_TOPMOST` exclusion, 0 warnings/errors)
- [x] **Phase 0.3** — `WindowsTabber.Strip` (`WS_EX_NOREDIRECTIONBITMAP`, `CreateHostBackdropBrush` live glass with `COMException` fallback, blurred wallpaper & solid tiers, cached `StripTheme` / `StripLayout` / `StripPillVisuals` / `StripWindowInterop` / DirectWrite formats, grayscale AA, ellipsis, `Segoe Fluent Icons` close button, `WM_CAPTURECHANGED` and `WM_DPICHANGED` handling, Z-order guards, empty-space drag, UI Automation, 0 warnings/errors)
- [x] **Phase 0.4** — `WindowsTabber.FixtureApp` and `WindowsTabber.Agent` (`PendingCoordinator` with full identity validation, race-free `ResetDemoLayout`, live interactive `DemoStageWindow`, `NudgedWindowRect` + live DPI drag updates, constructor-safe journal cleanup, 0 warnings/errors, all `.cs` files <= 291 lines)
- [x] **Phase 0.5** — `WindowsTabber.Integration.Tests` (`10/10` passed incl. live-glass pixel proof, Z-order non-jumping, and non-activating focus check), `WindowsTabber.Bench` (`0.0312%` idle CPU at 3 groups / `0.0156%` at 5 groups, `63.08 MB` private memory, `0.23 MB/group`, drag sync `0.99 ms p95 @ 60 Hz` / `1.68 ms p95 @ 120 Hz`, 1,000-cycle handles `447 -> 440`, Native AOT `5.33 MB` live-strip smoke pass), and `docs/phase0-findings.md`
- [x] **Phase 0.6** — Independent code review complete, all High/Medium/Low fixes verified (`final-build.log`, `final-test.log`, `final-bench.log`), and owner decisions signed off (Mode C `AlwaysMinimized`, Tier 1 Live Glass default, flush 36 DIP initial default with future customization, and default exclusion of native-tabbed shell/utility apps — File Explorer, Windows Terminal, Notepad — while keeping web browsers groupable for multi-workspace workflows). **Milestone 1 complete — ready for Phase 1 (MVP) in a fresh thread.**

## TDD Hinges Logged

- Step 0.2 config/docs files: configuration and documentation only (no executable behavior).
- Phase 0.2–0.4 Win32/Composition/FixtureApp/Bench glue: thin exploratory OS spikes and benchmark harness verified via real-desktop integration tests (`WindowsTabber.Integration.Tests`) and `WindowsTabber.Bench`.
