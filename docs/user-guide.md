# Windows Tabber — User Guide

Windows Tabber adds a lightweight, native-feeling tab strip above Windows 11 desktop windows while keeping every application independent, visible in the taskbar, and recoverable even if Windows Tabber closes unexpectedly.

## Install & Uninstall

### Per-User Installer (Recommended)
1. Download `WindowsTabber-<version>-win-x64-setup.exe` from GitHub Releases.
2. Verify its SHA-256 digest against `SHA256SUMS.txt` if desired.
3. Run the installer — it installs under `%LOCALAPPDATA%\Programs\WindowsTabber` without administrator prompts.
4. Optionally check **Start Windows Tabber automatically when I sign in** (unchecked by default) or **Create a desktop shortcut**.

### Portable ZIP
1. Extract `WindowsTabber-<version>-win-x64-portable.zip` to any writable folder.
2. Run `WindowsTabber.Agent.exe` (keep `WindowsTabber.Settings.exe` in the same folder so Settings opens immediately).

### Uninstall
- Open **Settings → Apps → Installed apps → Windows Tabber → Uninstall** (or run the Start Menu uninstaller).
- Uninstall removes binaries, shortcuts, and the Start-with-Windows registry value (`HKCU\Software\Microsoft\Windows\CurrentVersion\Run\WindowsTabber`).
- Interactive uninstall asks whether to keep or delete your personal configuration under `%LOCALAPPDATA%\WindowsTabber` (default: **No / Keep**).

## Grouping Windows

- **Drag to group:** Hold **Ctrl** (configurable; `Shift` is never used so PowerToys FancyZones stays conflict-free) and drag a window onto another window's top edge or existing tab strip. Release after the preview strip or insertion marker appears. Press **Esc** to cancel.
- **Keyboard grouping:** Focus an eligible window and press **Win+Alt+J** to open **Group with…**.
- **Reorder & tear off:** Drag a tab horizontally to reorder within its section (pinned tabs stay on the left). Drag a tab vertically off the strip (`>= 24 DIP`) to detach it into its own window.
- **Close tab:** Click the close button (`×`) or middle-click an unpinned tab. Pinned tabs block accidental close until unpinned.

### Default Process Exclusions
Windows apps with built-in tabs — `explorer.exe`, `WindowsTerminal.exe`, and `Notepad.exe` — are excluded by default. Web browsers (`msedge.exe`, `chrome.exe`, `firefox.exe`, etc.) are **allowed by default** so multiple browser windows or profiles can be grouped without altering internal browser tabs. You can edit exclusions anytime in **Settings → Rules & Exclusions**.

Elevated (administrator) windows and Windows shell infrastructure windows (desktop, taskbar) are always excluded safely.

## Locked Defaults & Customization

Open **Settings** from the system tray icon or the **Command Palette** (**Win+Alt+Space**). Settings runs as a separate on-demand WinUI 3 app using zero idle memory when closed.

- **Inactive tabs (Mode C — Always Minimized):** Switching away immediately minimizes inactive tabs via `SW_SHOWMINNOACTIVE`, preventing translucent bleed-through and peeking. Restoring any minimized member from the taskbar restores the group on that tab.
- **Backdrops:**
  - **Tier 1 — Live Glass (Default):** Host backdrop blur beneath a themed tint; automatically falls back to Solid when High Contrast or transparency-off is active.
  - **Tier 2 — Blurred Wallpaper:** Subtle wallpaper backdrop brush.
  - **Tier 3 — Solid Themed:** Opaque surface matched to Windows Light/Dark/High Contrast colors.
- **Tab styles:** **Pill** (`36 DIP`, default), **Underlined** (`36 DIP` bottom accent bar), or **Compact** (`30 DIP`).
- **Customization:** Adjust tint opacity (`0–100%`), strip gap (`0–12 DIP`), global or per-tab `#RRGGBB` accent color, custom tab rename (leave blank to reset), and pinned icon-only tabs.
- **Hover previews:** Enabled by default (`DwmRegisterThumbnail` after 350 ms hover on inactive tabs, with a crisp info-card fallback when preview pixels are unavailable).

## Auto-Grouping Rules (Opt-In)

Auto-grouping is **off by default**. Enable it in **Settings → Rules & Exclusions** and add rules matching a process name and/or window title substring. Auto-grouped tabs show a brief notice and rule badge; detaching, undoing, or ungrouping suppresses recapture for that window instance.

## Workspaces

1. Open the tray menu, **Command Palette** (**Win+Alt+Space**), or **Settings → Workspaces**.
2. Save an active group under a workspace name (stored in `%LOCALAPPDATA%\WindowsTabber\workspaces.json`).
3. Click **Preview Restore** to inspect matched open windows vs. missing launchable `.exe` entries. Unrelated open windows with the same executable name are never hijacked when a title hint is saved.
4. Select which missing apps to launch (non-elevated) and confirm. UWP / Store apps (`ApplicationFrameHost.exe`) must be opened manually to reattach.

## Default Keyboard Shortcuts (`Win+Alt` Family)

| Action | Default Shortcut |
| --- | --- |
| Command Palette | `Win+Alt+Space` |
| Group active window with… | `Win+Alt+J` |
| Next / Previous tab | `Win+Alt+PgDn` / `Win+Alt+PgUp` |
| Move tab left / right | `Win+Alt+Shift+PgUp` / `Win+Alt+Shift+PgDn` |
| Show overflow picker | `Win+Alt+O` |
| Detach active tab | `Win+Alt+U` |
| Ungroup active group | *(disabled by default)* |

All shortcuts are customizable in **Settings → Behavior & Hotkeys**. Set a shortcut to empty to disable it.

## Start with Windows & Updates

- **Start with Windows:** Off by default. Toggle anytime in **Settings → Behavior & Hotkeys** (writes/deletes `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\WindowsTabber` without admin prompts).
- **Updates:** Defaults to **Manual only** (zero automatic network requests). Choose **Check daily** (confirm before install) or **Disabled** in **Settings → Behavior & Hotkeys**.
- **Security:** Update checks fetch the HTTPS GitHub Releases manifest only. Any downloaded installer is strictly verified for both **SHA-256** and a valid **Windows Authenticode signature** (failing closed if either fails). Staged updates run a live IPC health check before and after swap and roll back automatically if startup fails.

## Privacy, Crash Logs & Diagnostics

- **Zero telemetry:** Windows Tabber sends no analytics, usage metrics, or crash reports over the network.
- **Local crash logs:** Unhandled exceptions are written locally to `%LOCALAPPDATA%\WindowsTabber\logs` (max 10 files) with user profile paths redacted, while attempting best-effort restoration of grouped windows.
- **Diagnostics bundle:** Click **Export Diagnostics Bundle (.zip)** in **Settings → Status & Active Groups**, the tray menu, Command Palette, or run `WindowsTabber.Agent.exe --export-diagnostics`. By default, active window titles, auto-group title filters, and your Windows user profile path are redacted (`[redacted]`, `<USERPROFILE>`). Check **Include active window titles** only if you explicitly choose to share them.

## Accessibility & Keyboard Navigation

- Tab strips expose a full UI Automation tree (`Tab` → `TabItem` with `ISelectionItemProvider` → `Close` button `IInvokeProvider` + `Overflow` button `IInvokeProvider` when tabs overflow) with `AutomationId`, `IsOffscreen`, and notification events for Narrator.
- The searchable picker (`Win+Alt+Space`, `Win+Alt+J`, Overflow) labels both controls for screen readers and supports `Tab` (switch between Filter and Results), `Up`/`Down`, `Home`/`End`, `Enter`, and `Esc`.
- High Contrast system themes (`GetSysColor`) and disabled transparency automatically switch strips, hover previews, and pickers to high-contrast solid surfaces.

## CLI Reference

```powershell
WindowsTabber.Agent.exe --version
WindowsTabber.Agent.exe --export-diagnostics [path.zip] [--include-window-titles]
WindowsTabber.Agent.exe --check-updates
WindowsTabber.Agent.exe --demo --inactive-mode C --backdrop 1
```
