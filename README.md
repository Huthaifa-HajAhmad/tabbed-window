<img src="assets/icon.svg" width="64" height="64" alt="">

# Tabbed Window

Browser-style tabs for the windows of Windows 11. Put a few windows together, and a tab strip above them switches between them, whichever apps they belong to.

![The Appearance page of the settings, with a preview of the tab strip and the color themes](docs/images/appearance.png)

## What it does

- **Group by dragging.** Hold `Ctrl` and drag one window onto the top edge of another. Or drag a window onto **+** on a strip, or click **+** and choose one.
- **Work with tabs.** Reorder, rename, color, pin or close tabs, or drag a tab off the strip to take its window out of the group.
- **Search.** `Win+Alt+Space` finds any tab or command.
- **Make it yours.** Nine color themes, eight tab styles, light and dark mode, and a strip that can be solid or see-through.
- **Save a set of windows** as a workspace and open it again later.
- **Group automatically**, if you want, with rules for apps and window titles.

## Careful with your windows and your data

- Windows stay normal, separate windows. Tabbed Window does not put code into other apps. If it ends unexpectedly, your windows are still there on the taskbar.
- It sends no usage data. It goes online only to look for a new version, and only when you ask, unless you choose a daily check.
- It needs no administrator rights. Windows of apps that run as administrator cannot be grouped.

## Install

**There is no public release yet.** The first beta is in preparation. Until then you can build the app yourself, as described below. New versions will appear under [Releases](https://github.com/Huthaifa-HajAhmad/tabbed-window/releases) as an installer and as a ZIP file that needs no installation.

The packages do not have a digital signature yet, so Windows SmartScreen can warn about an unknown publisher when you start one.

You need 64-bit Windows 11.

## Learn more

- [User guide](docs/user-guide.md): every feature, all shortcuts and privacy details
- [App compatibility](docs/compatibility-matrix.md): which apps were tested
- [Roadmap](docs/roadmap.md): what comes next

Found a problem? [Open an issue](https://github.com/Huthaifa-HajAhmad/tabbed-window/issues). **Settings → Status → Save report** creates a ZIP file that helps to find the cause. By default it leaves out your window titles.

## Build it yourself

You need the .NET 10 SDK. The exact version is in [global.json](global.json). To build the packages as well, you need Visual Studio Build Tools 2022 with the C++ tools, and Inno Setup 6 for the installer.

```powershell
# Build everything
dotnet build TabbedWindow.sln -c Release

# Start the app
dotnet run --project src/TabbedWindow.Agent -c Release

# Run the tests. They open and move real windows on your desktop.
dotnet test TabbedWindow.sln -c Release

# Make the installer and the ZIP file
./scripts/build-release.ps1
```

[Architecture](docs/architecture.md) explains how the parts work together, and [AGENTS.md](AGENTS.md) lists the rules for changes.

## License

[MIT](LICENSE)
