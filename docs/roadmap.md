# Roadmap

Status: Phase 4 is nearly complete. Phases 5 and 6 are **proposals** until the project owner approves them. Finished work is in [progress.md](progress.md).

## Where the Project Stands

Phases 0 to 4 are built and tested. There is no git tag and no GitHub Release, so no public version exists yet. The next goal is a first release that strangers can install and trust, not more features.

Known gaps before a release:

- **Updates are installed by hand until packages are signed.** The app can install an update by itself, but only when a trusted publisher is built in. This path has never run with a real signed release. It relies on the installer and has no rollback: `StagedUpdateApplier` is not called by the app.
- **The release workflow is untested with a real tag.** A `v*` tag should create a draft GitHub Release with the packages. The owner publishes it by hand.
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
- [x] Make a version tag create a draft GitHub Release with all four files. (Written, not yet run with a real tag.)
- [x] Rewrite the README for users, with a picture and a note about the SmartScreen warning.
- [ ] Add a short demo recording to the README.

Done when: a new user can install the beta and group two windows without outside help, and no known bug can lose a window.

## Phase 6: Trusted 1.0

- [ ] Choose a signing service. Options are SignPath Foundation (free for open source, and shown as the publisher), Microsoft Artifact Signing (check country and individual eligibility) or a purchased certificate.
- [x] Set the trusted publisher inside the app at build time.
- [ ] Finish the update path. Ask, download, verify and install are connected. Still open: a test with a signed release, and going back to the old version when the new one fails.
- [ ] Publish to `winget`, the Windows package manager.
- [ ] Reduce the download. The unpacked app is 247 MB, and about 40 MB is `onnxruntime.dll` and `DirectML.dll`, which are AI libraries. Confirm that Settings runs without them before removing them.

Done when: a signed 1.0 updates itself to a signed 1.0.1 on a clean computer, and a deliberately broken update rolls back.

## After 1.0: Decide From Feedback

Candidates, in no fixed order: ARM64 build, more languages, workspace restore at sign-in, theme sharing and a Microsoft Store package. Choose only when beta users ask for them.
