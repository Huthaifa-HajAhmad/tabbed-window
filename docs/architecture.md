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

### 4. Inactive-Tab Strategy (Locked: Mode C — Always Minimized)
Phase 0 evaluated three strategies for inactive tabs:
- **Mode A (Stacked):** Rejected — translucent active windows let inactive windows bleed through underneath, and inactive windows with larger minimum sizes visibly peek out past the active frame.
- **Mode B (Stacked + Drag Minimize):** Rejected — shares the same bleed-through and peek-out issues at rest and adds drag-restore complexity with no benefit over always minimizing.
- **Mode C (Always Minimized — Locked):** Inactive tabs minimize immediately via `SW_SHOWMINNOACTIVE` when switched away and restore via non-activating `SetWindowPlacement` (`WPF_ASYNCWINDOWPLACEMENT` + `SW_SHOWNOACTIVATE`) when selected.

Mode C eliminates bleed-through and peek-out while keeping every window reachable from the Windows taskbar even if Windows Tabber is forcefully terminated.

### 5. Three-Tier Non-Activating Backdrop Ladder
Because DWM system backdrops (`DWMWA_SYSTEMBACKDROP_TYPE`) render flat grey on this non-activating strip build, all tiers keep `DWMSBT_NONE` with zero frame margins and use `WS_EX_NOREDIRECTIONBITMAP` at window creation:
1. **Tier 1 (Live glass — Locked Default):** `DWMWA_USE_HOSTBACKDROPBRUSH = 1` + `Compositor.CreateHostBackdropBrush()` beneath a translucent themed tint.
2. **Tier 2 (Wallpaper):** `Compositor.TryCreateBlurredWallpaperBackdropBrush()` beneath a slightly stronger themed tint.
3. **Tier 3 (Solid):** Opaque surface synced with Windows light/dark theme, High Contrast mode, and `EnableTransparency = 0` (automatic fallback).

Backdrop tier, tint strength, and additional visual styles will be user-customizable via JSON settings in MVP and the on-demand WinUI 3 Settings app in V1.

### 6. Crash Recovery & Product Defaults
- **Async placement coordinator:** Tracks Mode C three-stage minimized tab switches (`restore -> align -> activate`) with a `750 ms` deadline so cross-process operations never flash or stall.
- **Recovery journal:** Atomically write `(Hwnd, Pid, ProcessStartTicksUtc)` and original `PixelRect` to `%LOCALAPPDATA%\WindowsTabber\journal.json` (write `.tmp`, then overwrite via `File.Move`) before modifying a window.
- **Placement:** Restored windows initially dock the strip flush above their frame (36 DIP, nudging down if near the work-area top), with floating gap (e.g., `0` vs. `4` DIP) and layout styling exposed as user customizations in MVP JSON settings and V1 Settings. Maximized windows use "Group Maximize" (work area minus 36 DIP). Snapped windows reserve 36 DIP at the top. Fullscreen hides the strip.
- **Native-tabbed apps excluded by default:** Windows shell and utility apps with their own native tab strip — specifically File Explorer (`explorer.exe`), Windows Terminal (`WindowsTerminal.exe`), and Windows 11 Notepad (`Notepad.exe`) — are excluded by default in Phase 1 via an inspectable, user-overridable exclusion list. Web browsers (`msedge.exe`, `chrome.exe`, `firefox.exe`, etc.) remain **allowed by default** so users can group multiple browser workspaces or profile windows (treating each browser window as a whole tab without touching its internal tabs), while remaining easy to exclude in settings if desired.
- **Grouping trigger:** Explicit `Ctrl`+drag onto a window's top edge (not `Shift`, which conflicts with PowerToys FancyZones), plus a hotkey in MVP. Elevated apps are excluded cleanly.

## Phase 1 MVP Architecture

### 7. Versioned JSON Settings (`%LOCALAPPDATA%\WindowsTabber\settings.json`)
- Stored and validated once at load time via `AppSettingsValidator` and `SettingsStore` (source-generated JSON, atomic writes with per-write unique `.tmp` filenames).
- Malformed files are **never overwritten**; startup falls back to safe defaults with tray warnings, and live reload preserves the last valid runtime settings.
- Fields (`version: 1`):
  - `inactiveMode`: `"AlwaysMinimized"` (default), `"Stacked"`, or `"StackedMinimizeOnDrag"`
  - `backdropTier`: `"SystemTransient"` (Tier 1 Live Glass, default), `"BlurredWallpaper"` (Tier 2), or `"SolidThemed"` (Tier 3)
  - `stripGapDips`: `0` (default, clamped `0..12`)
  - `groupingModifier`: `"Ctrl"` (default), `"Alt"`, `"CtrlAlt"`, or `"None"` (`"Shift"` is rejected to avoid conflicting with PowerToys FancyZones)
  - `excludedProcesses`: `["explorer.exe", "WindowsTerminal.exe", "Notepad.exe"]` by default (browsers allowed by default; explicit empty list overrides defaults)
  - `hotkeys`: default `Win+Alt` family (`nextTab: Win+Alt+PgDn`, `previousTab: Win+Alt+PgUp`, `moveTabLeft: Win+Alt+Shift+PgUp`, `moveTabRight: Win+Alt+Shift+PgDn`, `groupWith: Win+Alt+J`, `showOverflow: Win+Alt+O`, `detachTab: Win+Alt+U`, `ungroupGroup: ""`).

### 8. Daily-Use UX & Windows Fundamentals
- **Live `Ctrl`+drag grouping & preview:** `DragGroupingCoordinator` polls only during active drags, uses `EnumWindows` Z-order scanning (`WindowDropScanner`) ignoring non-interactive overlay/tool windows, shows a non-activating click-through ghost `36 DIP` strip (`DropPreviewWindow`) after an 80 ms hover dwell (or insertion line on an existing strip), latches `Escape` cancellation, ignores resizes (DPI-normalized DIP check), makes the dropped window active at the target's frame, inserts at the previewed slot, and enforces a 500 ms post-tear-off recapture cooldown.
- **Tab strip polish:** `StripOverflowLayout` enforces `120..228 DIP` tab widths with active-tab visibility and a right-aligned `32 DIP` overflow button (`+N`), `AppIconExtractor` decodes icons off-thread via WIC into premultiplied BGRA cached in a bounded LRU `StripIconCache`, horizontal reorder (`6 DIP`) and vertical tear-off (`24 DIP` / `12 DIP` hysteresis) avoid accidental Mode C restore on inactive tabs, middle-click closes tabs, `IsHungAppWindow` drives an amber dot + UIA `"(Not responding)"` suffix, and `StripTheme` queries live Windows High Contrast colors via `GetSysColor`.
- **Shared searchable picker (`SearchablePickerWindow`):** Lightweight activating `WS_POPUP | WS_EX_TOOLWINDOW` popup shared by Overflow and **Group with…**, clamped to the anchor monitor's work area (supports negative multi-monitor coordinates), recreating its font per DPI, and re-validating full `(Hwnd, Pid, ProcessStartTicksUtc)` identity before acting.
- **Windows fundamentals:** Manual active-tab minimize hides the strip and minimizes the whole group (restoring any member restores the group on that tab); native maximize transitions to Group Maximize with preserved normal bounds and timeout-guarded pending state; Snap Layout clamping keeps nudged windows above `rcWork.Bottom`; modal-dialog detection blocks strip switch/detach/close with flash + `"Finish the open dialog first"` notice; `VirtualDesktopManager` (`IVirtualDesktopManager` raw COM vtables) hides/shows strips per desktop without losing membership; `DispatcherQueueHost` falls back cleanly to Direct3D software WARP when hardware creation fails.
- **System tray & clean exit:** `SystemTrayHost` uses a hidden ordinary top-level window (receiving `TaskbarCreated` broadcasts, `NOTIFYICON_VERSION_4` callbacks, and `WM_HOTKEY` with `MOD_NOREPEAT`). Pause disables new grouping triggers only while keeping existing groups active. Clean exit restores all minimized and group-maximized windows (after re-verifying full identity) and clears the recovery journal.

## Phase 2 V1 Architecture

### 9. On-Demand WinUI 3 Settings App & Same-User Named Pipe IPC
- **Zero idle RAM when closed:** `WindowsTabber.Settings` is a separate unpackaged WinUI 3 executable (`WindowsPackageType=None`, `Microsoft.WindowsAppSDK 2.7.2`, x64) kept strictly outside the reference graph of `Core`, `Platform`, `Strip`, and `Agent`. Launching from the tray or command palette opens the app; closing it exits the process completely.
- **Same-user secured local IPC:** `AgentIpcServer` creates each pipe instance via `CreateNamedPipeW` with `PIPE_REJECT_REMOTE_CLIENTS`, `FILE_FLAG_FIRST_PIPE_INSTANCE` on the initial instance, an explicit current-user SID SDDL ACL (`D:(A;;GA;;;{userSid})S:(ML;;NW;;;ME)` blocking low-integrity processes), 4-byte length-prefixed UTF-8 JSON framing (256 KiB cap), source-generated JSON (including `IntPtrJsonConverter` for `nint`), a strict `IpcActions` allowlist (no arbitrary shell execution), per-client 5 s timeouts, and a `SemaphoreSlim(4)` concurrency cap. Incoming requests enqueue onto `AgentIpcHandler` and wake the single STA UI thread via private `WM_APP + 43` (`PostIpcWake`) with zero background polling.
- **Settings schema v2 (`%LOCALAPPDATA%\WindowsTabber\settings.json`):** Migrates v1 files silently with zero warnings and adds `hotkeys.commandPalette` (default `Win+Alt+Space`, verified free on Windows 11 since `Win+Alt+K` is reserved), `tabStyle` (`Pill` / `Underlined` / `Compact` 30 DIP), `tintOpacityPercent` (`0..100`, default `75`), `accentColorHex` (optional `#RRGGBB` override), `hoverPreviewsEnabled` (default `true`), `autoGroupingEnabled` (default `false`, opt-in), and `autoGroupingRules`. Offline edits fall back atomically to `settings.json`.

### 10. Customization, Pinned Tabs, Hover Previews, Auto-Grouping & Workspaces
- **Rich tab styling & custom metadata:** `StripPillVisuals`, `StripTheme`, and `StripTabPainter` support Pill (36 DIP), Underlined (36 DIP bottom accent bar), and Compact (30 DIP) styles with tier-aware tint opacity, optional global/per-tab `#RRGGBB` accent colors, and custom tab rename (`InlineTextPromptWindow`, blank resets to live OS title). All styles stay High Contrast safe.
- **Pinned tabs:** Contiguous pinned prefix (`[0..pinnedCount-1]`) rendered as compact icon-only slots (`36 DIP`, `32 DIP` in Compact) with a vertical divider. Reorder, insert, UIA hit-testing, middle-click close, and context menu actions all enforce the pinned boundary and block closing pinned tabs until unpinned.
- **Non-blocking DWM hover previews:** `TabHoverPreviewWindow` is a non-activating `WS_POPUP` (intentionally omitting `WS_EX_NOREDIRECTIONBITMAP`) using `DwmRegisterThumbnail` after a 350 ms dwell on inactive tabs, with automatic card fallback when thumbnail pixels are unavailable, `DT_NOPREFIX` title rendering, GDI font/DC restoration, DPI-aware resize on `WM_DPICHANGED`, and strict `DwmUnregisterThumbnail` cleanup.
- **Opt-in auto-grouping rules:** Strictly off by default; `WinEventMonitor` installs `EVENT_OBJECT_SHOW` only when `autoGroupingEnabled` is true. Matching rules tag tabs with `AutoGroupedRuleId`/`AutoGroupedRuleName` and show a brief strip notice; detaching, undoing, or ungrouping adds the window identity to a suppression set so it is never recaptured.
- **Saved workspaces (`%LOCALAPPDATA%\WindowsTabber\workspaces.json`):** Stores named groups (executable path, title hint, custom title, accent color, pinned state, bounds, display mode, active tab) atomically. `WorkspaceMatcher.PlanRestore` matches open windows by exact title, then title substring, and uses process-only fallback strictly for entries with no `TitleHint` so unrelated same-executable windows are never hijacked. Missing launchable `.exe` entries appear with per-app checkboxes and are launched non-elevated (`UseShellExecute = false`), verified with full process start-time checks against PID reuse.
- **Command palette (`Win+Alt+Space`):** Reuses the lightweight activating `SearchablePickerWindow` to unify tab switching, pinning, renaming, undo/disable auto-group rule, saving workspaces, opening workspace restore previews, grouping, pause/resume, Settings, reload, diagnostics export, and ungroup all.

## Phase 3 Public Release, Packaging & Safety Architecture

### 11. Packaging, Per-User Installer & Signing Readiness
- **Unpackaged co-located release layout:** Native AOT `WindowsTabber.Agent.exe` (`10.21 MB`, zero .NET runtime dependency) and self-contained unpackaged WinUI 3 `WindowsTabber.Settings.exe` (`SelfContained=true`, `WindowsAppSDKSelfContained=true`, with `*.xbf` and `WindowsTabber.Settings.pri` explicitly staged from `bin/` due to `EnableMsixTooling=false`) ship side-by-side under `%LOCALAPPDATA%\Programs\WindowsTabber` (`PrivilegesRequired=lowest`, zero UAC prompts).
- **Inno Setup 6 + portable ZIP:** `installer/WindowsTabber.iss` ships Start Menu shortcuts, an optional **unchecked** Start-with-Windows task (`HKCU\Software\Microsoft\Windows\CurrentVersion\Run\WindowsTabber`), `CloseApplications=yes` (wired to `WM_CLOSE` clean shutdown in `SystemTrayHost` so grouped windows restore and journals clear before upgrade/uninstall), unconditional `Run` value removal on uninstall, prerelease-safe `NumericVersion`, and an interactive prompt (default No) before deleting `%LOCALAPPDATA%\WindowsTabber`.
- **Authenticode signing & CI:** `scripts/sign-artifacts.ps1` supports PFX base64, certificate store thumbprint, and Azure Trusted Signing (`signtool` SHA-256 + RFC 3161 timestamp + `verify /pa /all`), clearly labeling unsigned dev builds and failing closed with `-RequireSigning`. `scripts/build-release.ps1` and `.github/workflows/ci-release.yml` produce the portable `.zip`, setup `.exe`, UTF-8 no-BOM `SHA256SUMS.txt`, and `update-manifest.json` (only emitted when an installer `.exe` is built).

### 12. Fail-Closed Auto-Updater, Diagnostics Privacy & Accessibility
- **Fail-closed auto-updater:** `UpdateManifestValidator` enforces HTTPS (no userinfo, port 443 only) on allowlisted GitHub Releases hosts and the official repository release prefix for `github.com`, valid SemVer (`> current`), 64-char SHA-256, symmetric portable ZIP URL/digest, validated `ReleaseNotesUrl`, and `MinimumOsBuild`. `UpdateChecker` disables automatic redirects and re-validates every `3xx` hop, streams bounded UTF-8 manifests (stripping optional BOM), and deletes `.part` files on any failure. `UpdateCheckPolicy` defaults to `Manual`. `AuthenticodeVerifier` checks streaming constant-time SHA-256 plus native `WinVerifyTrust` (`WTD_REVOKE_WHOLECHAIN`), optional `WT_EXPECTED_PUBLISHER` pinning, and extracts the exact leaf signer certificate (`CryptMsgGetParam` `CMSG_SIGNER_INFO_PARAM` + `CertFindCertificateInStore`). `StagedUpdateApplier` runs isolated pre-swap and post-swap live IPC health checks (with `--workspaces-path` in temp) and rolls back automatically on failure or thrown exception.
- **Privacy-first crash logs & diagnostics:** Zero telemetry. `AgentReleaseBridge` hooks unhandled exceptions and `Program.Main` (thread-safe via `Interlocked`/`Volatile`, cleared on exit) to persist redacted local logs (`CrashLogStore`, max 10 files, full `InnerException` chain + redacted context) and attempt best-effort window restoration without clearing the recovery journal. `DiagnosticsBundleExporter` writes a redacted local `.zip` excluding window titles and `<USERPROFILE>` paths (raw, JSON-escaped `\\`, and forward-slash `/`) unless the user explicitly checks **Include active window titles**.
- **Shell hardening & UWP workspace safety:** `WindowEligibilityInspector` refuses Windows shell infrastructure classes (`Progman`, `WorkerW`, `Shell_TrayWnd`, `Shell_SecondaryTrayWnd`, `Windows.UI.Core.CoreWindow`, `ForegroundStaging`, `ApplicationManager_DesktopShellWindow`) and zero-area windows even when `excludedProcesses` is empty. `WorkspaceMatcher` blocks launching raw `ApplicationFrameHost.exe` entries. `NativeStripWindow.SetVisible` uses `SWP_SHOWWINDOW` / `SWP_HIDEWINDOW` so Windows never overrides the first `ShowWindow` call with an inherited `STARTF_USESHOWWINDOW = SW_HIDE`.
- **Accessibility (UIA / Narrator):** `StripAutomationHost` exposes `AutomationId`, `IsControlElement`, `IsContentElement`, `IsEnabled`, `IsOffscreen`, HWND-stable `RuntimeId`s, `OverflowButtonProvider` (`IInvokeProvider` guarded by `HasOverflow`), and `UiaRaiseNotificationEvent` notices. `SearchablePickerWindow` and `InlineTextPromptWindow` provide labeled controls, `Tab`/`Home`/`End`/Arrow keyboard navigation, and `WM_CTLCOLOR*` dark-mode + High Contrast parity. All 5 WinUI 3 Settings pages supply explicit accessible names and High Contrast-aware theme brushes.
