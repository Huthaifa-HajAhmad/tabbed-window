# Tabbed Window — User Guide

Tabbed Window adds a lightweight, native-feeling tab strip above Windows 11 desktop windows while keeping every application independent, visible in the taskbar, and recoverable even if Tabbed Window closes unexpectedly.

## Install & Uninstall

### Per-User Installer (Recommended)
1. Download `TabbedWindow-<version>-win-x64-setup.exe` from GitHub Releases.
2. Verify its SHA-256 digest against `SHA256SUMS.txt` if desired.
3. Run the installer — it installs under `%LOCALAPPDATA%\Programs\TabbedWindow` without administrator prompts.
4. Optionally check **Start Tabbed Window automatically when I sign in** (unchecked by default) or **Create a desktop shortcut**.

### Portable ZIP
1. Extract `TabbedWindow-<version>-win-x64-portable.zip` to any writable folder.
2. Run `TabbedWindow.Agent.exe` (keep `TabbedWindow.Settings.exe` in the same folder so Settings opens immediately).

### Uninstall
- Open **Settings → Apps → Installed apps → Tabbed Window → Uninstall** (or run the Start Menu uninstaller).
- Uninstall removes binaries, shortcuts, and the Start-with-Windows registry value (`HKCU\Software\Microsoft\Windows\CurrentVersion\Run\TabbedWindow`).
- Interactive uninstall asks whether to keep or delete your personal configuration under `%LOCALAPPDATA%\TabbedWindow` (default: **No / Keep**).

## Grouping Windows

- **Drag to group:** Hold **Ctrl** (configurable; `Shift` is never used so PowerToys FancyZones stays conflict-free) and drag a window onto another window's top edge or existing tab strip. Release after the preview strip or insertion marker appears. Press **Esc** to cancel.
- **Add button:** Click **+** at the end of the tabs and choose a window. It becomes the last tab. You can turn the button off in **Settings → Appearance**.
- **Keyboard grouping:** Focus an eligible window and press **Win+Alt+J** to open **Group with…**.
- **Reorder & tear off:** Drag a tab horizontally to reorder within its section (pinned tabs stay on the left). Drag a tab vertically off the strip (`>= 24 DIP`) to detach it into its own window.
- **Right-click a tab** to pin, rename, color, take out or close it. **Right-click an empty place on the strip** for the whole group: add a window, search its tabs, maximize, save it as a workspace, change the look or ungroup.
- **Close tab:** Click the close button (`×`) or middle-click an unpinned tab. Pinned tabs block accidental close until unpinned.

### Default Process Exclusions
Windows apps with built-in tabs — `explorer.exe`, `WindowsTerminal.exe`, and `Notepad.exe` — are excluded by default. Web browsers (`msedge.exe`, `chrome.exe`, `firefox.exe`, etc.) are **allowed by default** so multiple browser windows or profiles can be grouped without altering internal browser tabs. You can edit exclusions anytime in **Settings → Rules**.

Elevated (administrator) windows and Windows shell infrastructure windows (desktop, taskbar) are always excluded safely.

## Look & Customization

Open **Settings** from the system tray icon or the **Command Palette** (**Win+Alt+Space**). Settings runs as a separate on-demand WinUI 3 app using zero idle memory when closed.

- **Inactive tabs** are minimized, so nothing shows through behind the active window. Click one of them on the taskbar to switch to that tab.
- **Themes:** Classic, Windows color, Graphite, Ocean, Forest, Sunset, Rose, Lavender and Your color. Each works in light and dark mode, and **Light or dark** can follow Windows. High Contrast colors always win.
- **Tab styles:**
  - **Connected** (default): the active tab joins the window below it.
  - **Blended:** with the theme Classic, the strip takes the color of the window's title bar, so both look like one piece. Any other theme uses its own color instead. To know the title bar color, the app reads one row of pixels from the title bar on your screen, about every two seconds. It stores and sends nothing.
  - **Floating:** separate tabs with no strip behind them.
  - **Filled:** the active tab is filled with the accent color.
  - **Outlined:** the active tab has an outline in the accent color.
  - **Pill**, **Underlined** and **Compact** (a lower strip).
- **Strip background:** **Solid** (default), **Glass** or **Blurred wallpaper**. Floating has no background, so it does not use this setting.
- **Transparency:** how much of the background shows through Glass or Blurred wallpaper. `0%` is solid. Raising it while the background is Solid switches to Glass. Windows must also allow it: **Windows Settings → Personalization → Colors → Transparency effects**.
- **Accent color:** marks the active tab in Filled, Outlined and Underlined, and the chosen row in lists. With the theme Your color it also colors the strip.
- **Customization:** round corners, space between strip and window (`0–12`), widest tab, text size, app icons, the add button, and when the close button shows. Each tab can also have its own accent color and name (leave the name empty to reset it), or be pinned as an icon.
- **Menus:** the tray menu and the right-click menus of the strip use the colors of your theme.
- **Hover previews:** Enabled by default (`DwmRegisterThumbnail` after 350 ms hover on inactive tabs, with a crisp info-card fallback when preview pixels are unavailable).

## Auto-Grouping Rules (Opt-In)

Auto-grouping is **off by default**. Enable it in **Settings → Rules** and add rules matching a process name and/or window title substring. Auto-grouped tabs show a brief notice and rule badge; detaching, undoing, or ungrouping suppresses recapture for that window instance.

## Workspaces

1. Open the tray menu, **Command Palette** (**Win+Alt+Space**), or **Settings → Workspaces**.
2. Type a name and save. The tray menu and Settings save the group you used last (stored in `%LOCALAPPDATA%\TabbedWindow\workspaces.json`).
3. Click **Open…** next to a workspace to inspect matched open windows vs. missing launchable `.exe` entries. Unrelated open windows with the same executable name are never hijacked when a title hint is saved.
4. Select which missing apps to launch (non-elevated) and click **Open workspace**. UWP / Store apps (`ApplicationFrameHost.exe`) must be opened manually to reattach.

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

All shortcuts are customizable in **Settings → Behavior**. An empty box brings back the default shortcut. Only **Ungroup all tabs of the group** can stay empty, which means no shortcut.

## Start with Windows & Updates

- **Start with Windows:** Off by default. Toggle anytime in **Settings → Behavior** (writes/deletes `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\TabbedWindow` without admin prompts).
- **Updates:** **Look for updates** in **Settings → Behavior** starts as **Only when I ask** (zero automatic network requests). You can choose **Every day** or **Never**.
- **Installing an update:** The app tells you when a new version exists. **Install update** appears in **Settings → Status** only when two things are true: you used the installer (not the ZIP file), and your copy was built with the name of a trusted publisher. The app then downloads the installer, checks it, installs it and starts again. In every other case, the button opens the download page and you run the installer yourself. The packages are not signed yet, so today you always get the download page.
- **Security:** The app looks for updates only at the project's GitHub Releases page. It refuses an installer when its checksum is wrong or when it is not signed by exactly the trusted publisher.

## Privacy, Crash Logs & Diagnostics

- **Zero telemetry:** Tabbed Window sends no analytics, usage metrics, or crash reports over the network.
- **Activity log:** **Settings → Activity log** (also in the tray menu) shows live what the app does, for example `code.exe joined a group, now 3 tabs.` It names apps by file name only and never contains window titles, folders, rule names or typed text. It keeps the newest 500 lines in memory, writes no file, and is gone when the app ends.
- **Local crash logs:** Unhandled exceptions are written locally to `%LOCALAPPDATA%\TabbedWindow\logs` (max 10 files) with user profile paths redacted, while attempting best-effort restoration of grouped windows.
- **Diagnostics bundle:** Click **Save report** in **Settings → Status**, the tray menu, Command Palette, or run `TabbedWindow.Agent.exe --export-diagnostics`. By default, active window titles, names and title filters of auto-group rules, and your Windows user profile path are redacted (`[redacted]`, `<USERPROFILE>`). Turn on **Include window titles** only if you want to share them.

## Accessibility & Keyboard Navigation

- Tab strips expose a full UI Automation tree (`Tab` → `TabItem` with `ISelectionItemProvider` → `Close` button `IInvokeProvider`, add button, and `Overflow` button `IInvokeProvider` when tabs overflow) with `AutomationId`, `IsOffscreen`, and notification events for Narrator.
- The searchable picker (`Win+Alt+Space`, `Win+Alt+J`, Overflow) labels both controls for screen readers and supports `Tab` (switch between Filter and Results), `Up`/`Down`, `Home`/`End`, `Enter`, and `Esc`.
- High Contrast system themes (`GetSysColor`) and disabled transparency automatically switch strips, hover previews, and pickers to high-contrast solid surfaces.

## CLI Reference

```powershell
TabbedWindow.Agent.exe --version
TabbedWindow.Agent.exe --export-diagnostics [path.zip] [--include-window-titles]
TabbedWindow.Agent.exe --check-updates
TabbedWindow.Agent.exe --demo
```

In a PowerShell script, add `| Out-String` to read the output. PowerShell does not wait for a windowed program otherwise.
