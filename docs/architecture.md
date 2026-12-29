# Windows Tabber — Architecture & Decision Record

## Goal

Provide a calm, reliable, native-feeling tab strip for Windows 11 desktop apps while keeping every grouped window independent, recoverable, and responsive.

## Key Architectural Choices

### 1. Start From Scratch With Synchronized Top-Level Windows
- Grouped applications remain independent top-level windows (each keeps its own taskbar button and Alt+Tab entry).
- A borderless, non-activating overlay tab strip sits directly outside the top edge of the active window (36 DIP tall, device-independent pixels that scale with monitor DPI).
- Cross-process `SetParent` / `WS_CHILD`, owner-window hijacking, DLL injection, `SW_HIDE`, and offscreen parking are explicitly forbidden because they cause DPI resets, input-queue coupling, browser/WinUI breakage, and unreachable windows if the tabber crashes.

### 2. Pure Core Reducer (`Core`) + Thin OS Adapters (`Platform`, `Strip`)
- `WindowsTabber.Core` implements `Reduce(AppState, WindowEvent) -> ReduceResult(AppState, Commands)`.
- Window hooks emit typed events into the reducer; the reducer returns typed commands (`MoveStrip`, `StackBehind`, `MinimizeInactive`, `RestoreWindow`, `ActivateWindow`, `WriteJournal`, etc.).
- Because `Core` has zero Win32 calls, grouping invariants and race conditions are tested deterministically and with seeded random sequences.

### 3. Rendering & Accessibility
- Each tab strip is a plain Win32 popup window (`WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW`) rendered with `Windows.UI.Composition` and Direct2D/DirectWrite text.
- This avoids loading a full XAML visual tree per strip while giving hardware-accelerated animations, clips, and crisp Per-Monitor DPI v2 rendering.
- Accessibility is built in from the start through a bounded UI Automation provider (`Tab`, `TabItem`, `ISelectionItemProvider`, and close `IInvokeProvider`).
- A separate on-demand WinUI 3 Settings app is planned for V1 so Settings uses zero idle memory when closed.

### 4. Inactive-Tab Strategies Under Phase 0 Evaluation
- **Mode A (Stacked):** Inactive tabs stay Z-stacked directly behind the active tab at all times.
- **Mode B (Stacked + Drag Minimize):** Inactive tabs stay Z-stacked at rest, minimize (`SW_SHOWMINNOACTIVE`) during drag, and restore after drag ends.
- **Mode C (Always Minimized):** Inactive tabs minimize immediately on switch and restore when selected.

All three leave every window reachable from the Windows taskbar even if Windows Tabber is forcefully terminated.

### 5. Three-Tier Non-Activating Backdrop Ladder
Because DWM system backdrops (`DWMWA_SYSTEMBACKDROP_TYPE`) render flat grey on this non-activating strip build, all tiers keep `DWMSBT_NONE` with zero frame margins and use `WS_EX_NOREDIRECTIONBITMAP` at window creation:
1. **Tier 1 (Live glass):** `DWMWA_USE_HOSTBACKDROPBRUSH = 1` + `Compositor.CreateHostBackdropBrush()` beneath a translucent themed tint.
2. **Tier 2 (Wallpaper):** `Compositor.TryCreateBlurredWallpaperBackdropBrush()` beneath a slightly stronger themed tint.
3. **Tier 3 (Solid):** Opaque surface synced with Windows light/dark theme, High Contrast mode, and `EnableTransparency = 0` (guaranteed fallback).

### 6. Crash Recovery & Product Defaults
- **Async placement coordinator:** Tracks Mode B non-activating restore-behind (`SetWindowPlacement` with `WPF_ASYNCWINDOWPLACEMENT` + `SW_SHOWNOACTIVATE`) and Mode C three-stage minimized tab switches (`restore -> align -> activate`) with a `750 ms` deadline so cross-process operations never flash or stall.
- **Recovery journal:** Atomically write `(Hwnd, Pid, ProcessStartTicksUtc)` and original `PixelRect` to `%LOCALAPPDATA%\WindowsTabber\journal.json` (write `.tmp`, then overwrite via `File.Move`) before modifying a window.
- **Placement:** Restored windows dock the strip above their frame (nudging down if near the work-area top). Maximized windows use "Group Maximize" (work area minus 36 DIP). Snapped windows reserve 36 DIP at the top. Fullscreen hides the strip.
- **Already-tabbed apps (Chrome, Edge, Explorer, Terminal):** Same rule — never draw over their native tabs or caption buttons.
- **Grouping trigger:** Explicit `Ctrl`+drag onto a window's top edge (not `Shift`, which conflicts with PowerToys FancyZones), plus a hotkey in MVP. Elevated apps are excluded cleanly.
