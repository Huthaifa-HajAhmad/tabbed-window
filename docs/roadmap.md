# Roadmap

Status: Phase 4 is nearly complete. Phases 5 and 6 are **proposals** until the project owner approves them. Finished work is in [progress.md](progress.md).

## Where the Project Stands

Phases 0 to 4 are built and tested. There is no git tag and no GitHub Release, so no public version exists yet. The next goal is a first release that strangers can install and trust, not more features.

Known gaps before a release:

- **Updates are installed by hand.** The app opens the download page. `UpdateChecker.DownloadAndVerifyAsync` and `StagedUpdateApplier` are not called by the app. Only the rollback code has a test caller.
- **A tag does not publish anything.** The workflow stores the packages as workflow artifacts and does not create a GitHub Release.
- **Packages are unsigned.** Windows SmartScreen will warn users.
- **Important apps are untested.** Chrome, Firefox, VS Code, Office and a second monitor have not been checked live.

## Phase 4: Name and Logo

Do this first. After a public release, the program names, data folder, startup entry and update address are difficult to change.

- [x] Owner chooses the name and logo: **Tabbed Window**, with two tabs above a window.
- [ ] Search the USPTO, EUIPO and WIPO trademark databases for the name. The name is descriptive, so it may be hard to protect as a trademark.
- [x] Rename user-visible text, program files, code namespaces, installer, data folder, registry value, pipe name, GitHub repository and update address together.
- [x] Use one SVG as the source for the app, tray and README icons, with a paused version for the tray.

Done when: a search for the old name finds only history notes, all tests pass, and the icon is clear at 16 px on light and dark taskbars.

## Phase 5: Public Beta (0.9.0)

- [x] Make updates honest: when one is found, open its download page. Correct the README, guide and Settings text.
- [x] Add a short first-run screen that teaches `Ctrl`+drag and `Win+Alt+Space`.
- [x] Redesign the strip, popups and Settings, with themes, tab styles and customization.
- [ ] Test Chrome, Firefox, VS Code, Office and two monitors with different scaling.
- [ ] Install, upgrade and uninstall on a clean Windows 11 computer.
- [ ] Use the app daily for one week and fix what is annoying.
- [ ] Make a version tag create a draft GitHub Release with all four files.
- [ ] Rewrite the README for users: a short demo recording, screenshots, install steps and a note about the SmartScreen warning.

Done when: a new user can install the beta and group two windows without outside help, and no known bug can lose a window.

## Phase 6: Trusted 1.0

- [ ] Choose a signing service. Options are SignPath Foundation (free for open source, and shown as the publisher), Microsoft Artifact Signing (check country and individual eligibility) or a purchased certificate.
- [ ] Set the trusted publisher inside the app at build time. Today it is read from an environment variable on the user's computer.
- [ ] Connect the full update path: ask, download, verify, install, roll back on failure.
- [ ] Publish to `winget`, the Windows package manager.
- [ ] Reduce the download. The unpacked app is 247 MB, and about 40 MB is `onnxruntime.dll` and `DirectML.dll`, which are AI libraries. Confirm that Settings runs without them before removing them.

Done when: a signed 1.0 updates itself to a signed 1.0.1 on a clean computer, and a deliberately broken update rolls back.

## After 1.0: Decide From Feedback

Candidates, in no fixed order: ARM64 build, more languages, workspace restore at sign-in, theme sharing and a Microsoft Store package. Choose only when beta users ask for them.
