# Phase 0 Findings

> The product was called **Windows Tabber** until Phase 4. This page keeps the old project, file and log names.

All numbers below come directly from the final Phase 0 full Release runs recorded under `artifacts/logs/` (`final-build.log`, `final-test.log`, `final-bench.log`, `phase0-bench.json`, and `aot-publish.log`).

## Test Environment

- OS: Windows 11 (`Microsoft Windows NT 10.0.28000.0`)
- SDK: `.NET 10.0.405` with Windows SDK `10.0.26100.0`
- Logical processors: 20
- Build: `dotnet build WindowsTabber.sln -c Release` — exit `0`, `0` warnings, `0` errors
- Automated tests: `33/33` passed in `WindowsTabber.Core.Tests` and `10/10` passed in `WindowsTabber.Integration.Tests` (including pixel-verified live glass vs. solid backdrop, Z-order non-jumping, and non-activating restore focus checks)

## Proof 1 — Inactive-Tab Strategies (Modes A / B / C)

Two `FixtureApp` windows were grouped: an active normal window (`306 px` visible width) and an inactive translucent window with a larger minimum width (`380 px` minimum width, `260 px` minimum height).

| Mode | Switch enqueue p50 | Switch enqueue p95 | Min-size peek detected | Minimized at rest | Visible flag |
| --- | ---: | ---: | --- | --- | --- |
| **A (`Stacked`)** | `0.08 ms` | `8.26 ms` | `true` | `false` | `true` |
| **B (`StackedMinimizeOnDrag`)** | `0.01 ms` | `1.87 ms` | `true` | `false` | `true` |
| **C (`AlwaysMinimized`)** | `0.10 ms` | `0.89 ms` | `false` | `true` | `true` |

Notes:
- Switch timings above measure non-blocking command dispatch (`ShowNoActivateAsync`, `MoveWindowAsync`, `SetForegroundWindow`, plus one message-pump pass), not end-to-end target repaint time.
- In Modes A and B, an inactive window whose minimum size is larger than the active window visibly extends behind the active window (`InactivePeekDetected = true`).
- In Mode C, the inactive window minimizes using `SW_SHOWMINNOACTIVE`, preventing peek-through and translucency bleed while keeping the window reachable on the taskbar.
- Mode B restores inactive windows without stealing focus using `SetWindowPlacement` (`WPF_ASYNCWINDOWPLACEMENT` + `SW_SHOWNOACTIVATE`, preserving existing placement flags and computing the destination monitor's work-area offset) coordinated by `PendingCoordinator`. Mode A restacks inactive windows behind the active window on drag end. Mode C tab switches delegate the entire `restore -> align -> activate` sequence to `PendingCoordinator`.

## Proof 2 — Drag Sync & Frame Budget

Measured across 40 stepped window moves using `WindowController.MoveWindowAsync` (`SWP_ASYNCWINDOWPOS`) and spinning without `Thread.Sleep` until both target `Left`/`Top` reached the destination within `2 px` and the strip's visible `DWMWA_EXTENDED_FRAME_BOUNDS` matched within `1 px` (`0` timeouts across both runs).

| Target cadence | Sync p50 | Sync p95 | Max pixel delta | Timeouts | 1-frame budget |
| --- | ---: | ---: | ---: | ---: | ---: |
| 60 Hz | `0.58 ms` | `0.99 ms` | `0 px` | `0` | `16.67 ms` |
| 120 Hz | `0.47 ms` | `1.68 ms` | `0 px` | `0` | `8.33 ms` |

## Proof 3 — Three-Tier Non-Activating Backdrop Ladder

On Windows 11 (`Microsoft Windows NT 10.0.28000.0`), `DWMWA_SYSTEMBACKDROP_TYPE` (acrylic, Mica, and Tabbed) rendered flat grey (`211,211,211`, tinted `231,231,232`) on a permanently non-activating strip regardless of `WS_EX_NOREDIRECTIONBITMAP` or `DwmExtendFrameIntoClientArea`. All tiers now set `DWMSBT_NONE` with zero frame margins and `WS_EX_NOREDIRECTIONBITMAP` at window creation, and Tier 1 uses `DWMWA_USE_HOSTBACKDROPBRUSH = 1` with `Compositor.CreateHostBackdropBrush()` (falling back cleanly to solid if creation throws `COMException`).

| Requested tier | Effective tier | DWM `HRESULT` | Wallpaper brush available | Result |
| --- | ---: | ---: | --- | --- |
| 1 (`SystemTransient` / Live glass) | 1 | `0x00000000` | `false` | Host backdrop live glass applied. |
| 2 (`BlurredWallpaper`) | 2 | `0x00000000` | `true` | Blurred wallpaper brush applied. |
| 3 (`SolidThemed`) | 3 | `0x00000000` | `false` | Solid tier requested. |

Pixel regression verification (`VisualAndBehaviorTests.BackdropTier1_BlursUnderlyingColors_WhileTier3IsFlat`):
- Placed a live non-activating strip across a split red/blue background window and sampled screen pixels on both sides.
- Tier 1 transmitted distinct red on the left and blue on the right (`> 20` channel delta each side).
- Tier 3 rendered identical flat RGB values on both sides.

## Proof 4 — UI Automation, Z-Order & Crash Recovery

Verified on a live Windows 11 desktop in `WindowsTabber.Integration.Tests`:

- **Non-activating placement & switch request:** Strip window exposes `WS_EX_NOACTIVATE` and `WS_EX_TOOLWINDOW`, docks directly above `DWMWA_EXTENDED_FRAME_BOUNDS` at the DPI-scaled 36-DIP height, and queues switching to Tab Two when requested.
- **Z-order safety:** Calling `SetZOrderAbove` when the strip is already directly above its anchor (or when the anchor is invalid/minimized) returns early without jumping above an unrelated foreground window.
- **Live inactive-mode switching:** Switching from Mode A to Mode C minimizes the inactive tab; switching back to Mode A restores it without stealing focus from the foreground tab.
- **Hung-app responsiveness:** Against a window blocked on `Thread.Sleep(3000)`, `MoveWindowAsync` and `StackBehindAsync` completed in under `150 ms` without stalling.
- **UI Automation (screen-reader interface):** A cross-thread native `CUIAutomation` client read the root `Tab` element, verified `Tab One` starts selected and `Tab Two` starts unselected, called `ISelectionItemProvider.Select()` on `Tab Two`, and confirmed the strip emitted `TabSelected` for `Tab Two`.
- **Forced-kill crash recovery:** Killing `WindowsTabber.Agent.exe` left both grouped `FixtureApp` windows alive and reachable (`IsWindowVisible || IsWindowMinimized`), with the atomic recovery journal reconciling both entries by full `(Hwnd, Pid, ProcessStartTicksUtc)`.

## Proof 5 — Native AOT Publish & Live-Strip Smoke Test

Command: `dotnet publish src/WindowsTabber.Agent/WindowsTabber.Agent.csproj -c Release -r win-x64 -p:PublishAot=true -o artifacts/aot-publish`

- Result: **Succeeded** (`exit 0`), producing a `5.33 MB` native executable.
- Smoke run: Attached the Native AOT binary to two live `FixtureApp` windows (`--inactive-mode A --backdrop 1 --exit-after-ms 600`), confirmed it created a live `Windows.UI.Composition` tab strip HWND, and exited cleanly with code `0`.
- Build note: The linker step requires `vswhere.exe` on `PATH` (typically `C:\Program Files (x86)\Microsoft Visual Studio\Installer`) when invoking `dotnet publish` outside a Visual Studio developer prompt.

## Resource & 1,000-Cycle Leak Gates

### Idle CPU & Private Memory (Real `WindowsTabber.Agent.exe`, Mode A + Solid Tier 3, 5 s idle sample)

| Active groups | Idle CPU | Target | Private memory | Target |
| ---: | ---: | --- | ---: | --- |
| 3 | `0.0312%` | `< 0.2%` | `63.08 MB` | `< 80 MB` |
| 4 | `0.0312%` | `< 0.2%` | `63.43 MB` | — |
| 5 | `0.0156%` | `< 0.2%` | `63.54 MB` | — |

Marginal memory per additional group (3 to 5 groups): **`0.23 MB/group`** (target `< 5 MB/group`). Memory values report `Process.PrivateMemorySize64` (private committed bytes).

### 1,000 Strip Create / Resize / Destroy Cycles

Measured after 20 warmup cycles, pumping the UI message loop every 10 cycles and calling `Compositor.RequestCommitAsync()`, `IDXGIDevice3::Trim()` (returns cached graphics memory to Windows), and garbage collection before each snapshot:

| Snapshot | Handles | GDI objects | USER objects | Private memory |
| --- | ---: | ---: | ---: | ---: |
| Cycle 0 (after warmup) | `447` | `0` | `6` | `81.24 MB` |
| Cycle 500 | `485` | `0` | `6` | `98.56 MB` |
| Cycle 1,000 (+2 s settle) | `440` | `0` | `6` | `99.57 MB` |
| After host dispose | `394` | `0` | `5` | `61.40 MB` |

Observations:
- Process handles, GDI objects, and USER objects returned to or below baseline (`447 -> 440` handles, `0 -> 0` GDI, `6 -> 6` USER), confirming no handle leak across 1,000 cycles with the rounded-rect pill visuals and cached DirectWrite formats.
- Private memory growth flattened from `+17.32 MB` (cycles 0–500) to `+1.01 MB` (cycles 500–1,000) and dropped back to `61.40 MB` once the shared Direct3D/Direct2D host was disposed. `AgentCommandExecutor` also calls `TrimGraphicsMemory()` when the last strip closes.

## Owner Decisions Locked (Phase 0 Sign-Off)

The interactive demo (`dotnet run --project src/WindowsTabber.Agent -c Release -- --demo`) validated the core trade-offs, and the following defaults are now locked for Phase 1 (MVP):

1. **Inactive-tab strategy — Mode C (`AlwaysMinimized`):** Locked. Stacked modes (A and B) intentionally exposed how translucent active windows let inactive tabs show through and how larger minimum-size windows peek past the active edge; hide-on-drag adds no benefit over always minimizing inactive tabs with `SW_SHOWMINNOACTIVE`.
2. **Default backdrop — Tier 1 (Live Glass):** Locked as the default (`CreateHostBackdropBrush` + `DWMWA_USE_HOSTBACKDROPBRUSH`), with automatic solid fallback for High Contrast or transparency-off modes. Additional backdrop, tint, and style customizations will be added in MVP JSON settings and V1 Settings UI.
3. **Strip placement — flush above the frame (`36 DIP`):** Initial default, with floating gap (e.g., `0` vs. `4` DIP) and layout styling planned as user customizations in later phases.
4. **Native-tabbed apps excluded by default (browsers kept allowed):** Windows shell and utility apps with their own tab strip — File Explorer (`explorer.exe`), Windows Terminal (`WindowsTerminal.exe`), and Windows 11 Notepad (`Notepad.exe`) — will be excluded by default in Phase 1 via an inspectable, user-overridable list. Web browsers (`msedge.exe`, `chrome.exe`, `firefox.exe`, etc.) stay **allowed by default** so multi-workspace or multi-profile browser windows can be grouped cleanly without touching their internal tabs.

Demo command kept for reference:

```powershell
dotnet run --project src/WindowsTabber.Agent -c Release -- --demo
```
