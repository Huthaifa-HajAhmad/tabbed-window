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
- [x] **Phase 0.6** — Independent code review complete, all High/Medium/Low fixes verified (`final-build.log`, `final-test.log`, `final-bench.log`), and owner decisions signed off (Mode C `AlwaysMinimized`, Tier 1 Live Glass default, flush 36 DIP initial default with future customization, and default exclusion of native-tabbed shell/utility apps — File Explorer, Windows Terminal, Notepad — while keeping web browsers groupable for multi-workspace workflows). **Milestone 1 complete.**

## Milestone 2: Phase 1 — MVP (Daily Use)

- [x] **Phase 1.1** — Core domain, settings, overflow, and reducer extensions (strict TDD: RED in `artifacts/logs/phase1-core-red.log` & `phase1-review-core-red.log`; GREEN `71/71` passed in `artifacts/logs/phase1-final-test.log`)
- [x] **Phase 1.2** — Platform services (`SettingsStore`, `WindowEligibilityInspector`, `WindowDropScanner`, DPI-keyed `WindowController` with `RestoreFromMaximizeAsync`/`FlashWindowOnce`, `ComApartmentScope` + `VirtualDesktopManager`, background WIC `AppIconExtractor`, `GlobalHotkeyManager`, `SystemTrayHost`)
- [x] **Phase 1.3** — Strip UI & pickers (`DispatcherQueueHost` WARP fallback, High Contrast `GetSysColor` theme, `StripOverflowLayout` + `StripIconCache` + `StripTabPainter`, horizontal reorder, tear-off with hysteresis, middle-click close, hung-app dot + UIA status, `DropPreviewWindow`, `SearchablePickerWindow`)
- [x] **Phase 1.4** — Agent orchestration (Mode C / Tier 1 / `0 DIP` defaults, `DragGroupingCoordinator`, `WindowLifecycleBridge`, `AgentCommandExecutor`, `AgentRuntimeController`, `AgentHostHelpers`, full-identity crash recovery)
- [x] **Phase 1.5** — Verification (`71/71` Core + `20/20` real-desktop Integration incl. isolated Microsoft Edge grouping, Notepad exclusion, modal dialogs, 6-tab overflow + picker, WARP, 250-cycle icon leak check, hung-app detection, tray/hotkey lifecycle; `WindowsTabber.Bench` idle CPU `0.0625%` @ 3 groups / `0.0312%` @ 5 groups, `67.07 MB` private mem, `0.37 MB/group`, drag sync `0.76 ms p95 @ 60 Hz` / `0.68 ms p95 @ 120 Hz` with `0 px` delta, 1,000-cycle handles `515 -> 510` / GDI `40 -> 40` / USER `6 -> 6`, Native AOT `6.20 MB` live-strip smoke pass)
- [x] **Phase 1.6** — Independent final review complete, all High/Medium/Low findings addressed and re-verified (`phase1-final-build.log`, `phase1-final-test.log`, `phase1-final-bench.log`), all `src/**/*.cs` files `<= 300` lines, `0` warnings, `0` errors. **Milestone 2 complete — ready for Phase 2 (V1 — WinUI 3 Settings, Styles & Workspaces).**

## TDD Hinges Logged

- Step 0.2 config/docs files: configuration and documentation only (no executable behavior).
- Phase 0.2–0.4 Win32/Composition/FixtureApp/Bench glue: thin exploratory OS spikes and benchmark harness verified via real-desktop integration tests (`WindowsTabber.Integration.Tests`) and `WindowsTabber.Bench`.
- Phase 1.2–1.4 Win32/COM/WIC/Composition/Tray/Hotkey adapters: verified via real-desktop integration tests (`WindowsTabber.Integration.Tests`), real Edge/Notepad checks, and `WindowsTabber.Bench` Native AOT smoke run.
