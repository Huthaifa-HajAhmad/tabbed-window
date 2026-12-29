# Windows Tabber — Public Release Checklist

Use this checklist before tagging and publishing any public release (`vX.Y.Z`).

## 1. Versioning & Hygiene
- [ ] Update `<VersionPrefix>`, `<AssemblyVersion>`, and `<FileVersion>` in [Directory.Build.props](../Directory.Build.props) (or pass `-Version X.Y.Z` to `scripts/build-release.ps1`).
- [ ] Confirm `assets/icon.ico` exists and matches `assets/icon.svg`.
- [ ] Confirm every `src/**/*.cs` and `tests/**/*.cs` file is `<= 300` lines and every method is `<= 50` lines.
- [ ] Confirm `git status` is clean of secrets, `.pfx` certificates, private keys, or `artifacts/`.
- [ ] Confirm all docs (`README.md`, `docs/user-guide.md`, `docs/compatibility-matrix.md`, `docs/architecture.md`, `docs/progress.md`) reflect current behavior.

## 2. Build, Test, Benchmark & Native AOT Gates
Redirect full command output to `artifacts/logs/<name>.log` and inspect exit code + summary:
- [ ] `dotnet build WindowsTabber.sln -c Release` — exit `0`, `0` warnings, `0` errors across all 9 projects.
- [ ] `dotnet test WindowsTabber.sln -c Release --no-build` — 100% pass across Core and real-desktop Integration tests.
- [ ] `dotnet run --project tests/WindowsTabber.Bench -c Release`:
  - [ ] Idle CPU `< 0.2%` across 3, 4, and 5 groups.
  - [ ] Private memory `< 80 MB` and marginal `< 5 MB/group`.
  - [ ] Drag sync p95 within 1-frame budget (`< 16.67 ms` @ 60 Hz, `< 8.33 ms` @ 120 Hz) with `0` timeouts.
  - [ ] 1,000-cycle leak check shows zero handle, GDI, or USER object growth.
  - [ ] Backdrop ladder Tiers 1/2/3 return `HRESULT 0x00000000`.
  - [ ] Native AOT publish + live-strip + named-pipe round trip pass.

## 3. Compatibility & Accessibility Sign-Off
- [ ] Review [docs/compatibility-matrix.md](compatibility-matrix.md) against the latest OS build tested.
- [ ] Confirm default exclusions (`explorer.exe`, `WindowsTerminal.exe`, `Notepad.exe`) and browser allow-by-default (`msedge.exe`, `chrome.exe`, `firefox.exe`).
- [ ] Confirm elevated windows and shell infrastructure windows (`Progman`, `Shell_TrayWnd`) fail closed.
- [ ] Confirm UIA tree audit (`Tab`, `TabItem`, `Close`, `Overflow` button, `AutomationId`, `IsOffscreen`, notification events) and Settings page accessible names pass.
- [ ] Spot-check Narrator + High Contrast mode on strip, Command Palette, hover preview, and all 5 Settings pages.

## 4. Packaging, Code Signing & SmartScreen
- [ ] Run `scripts/build-release.ps1 -Version X.Y.Z` (with `-Sign -RequireSigning` for public releases):
  - [ ] Co-located Native AOT `WindowsTabber.Agent.exe` + self-contained unpackaged WinUI 3 `WindowsTabber.Settings.exe` pass live smoke test.
  - [ ] `WindowsTabber-X.Y.Z-win-x64-portable.zip` created.
  - [ ] `WindowsTabber-X.Y.Z-win-x64-setup.exe` compiled with Inno Setup 6 (`PrivilegesRequired=lowest`).
  - [ ] `SHA256SUMS.txt` and `update-manifest.json` generated and verified.
- [ ] **Code signing (required for public auto-updates):**
  - Configure one of:
    1. `WT_SIGN_CERT_PFX_BASE64` + `WT_SIGN_CERT_PASSWORD` (OV/EV certificate),
    2. `WT_SIGN_THUMBPRINT` (local certificate store / HSM), or
    3. `WT_TRUSTED_SIGNING_METADATA` + `WT_TRUSTED_SIGNING_DLIB` (Azure Trusted Signing).
  - Verify `signtool verify /pa /all` passes for `WindowsTabber.Agent.exe`, `WindowsTabber.Settings.exe`, and `WindowsTabber-X.Y.Z-win-x64-setup.exe`.
  - Note: Unsigned dev builds are clearly labeled `UNSIGNED DEVELOPMENT BUILD` and will be rejected by the fail-closed auto-updater and trigger Windows SmartScreen warnings.

## 5. Install, Upgrade, Rollback & Uninstall Verification
- [ ] Silent install (`WindowsTabber-X.Y.Z-win-x64-setup.exe /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /DIR=<isolated>`) succeeds with zero UAC prompt.
- [ ] Default `Start with Windows` task is unchecked (HKCU `Run\WindowsTabber` absent unless selected).
- [ ] Launched `WindowsTabber.Agent.exe` opens co-located `WindowsTabber.Settings.exe` cleanly.
- [ ] Confirm `StagedUpdateApplier` rollback test passes (bad update restores prior version intact).
- [ ] Silent uninstall removes binaries, shortcuts, and HKCU `Run\WindowsTabber`; interactive uninstall prompts before deleting `%LOCALAPPDATA%\WindowsTabber`.

## 6. Publish GitHub Release
- [ ] Push annotated tag `vX.Y.Z` to `origin/master`.
- [ ] Upload all four release assets to the GitHub Release:
  1. `WindowsTabber-X.Y.Z-win-x64-setup.exe`
  2. `WindowsTabber-X.Y.Z-win-x64-portable.zip`
  3. `SHA256SUMS.txt`
  4. `update-manifest.json`
- [ ] Verify `https://github.com/Huthaifa-HajAhmad/windows-tabber/releases/latest/download/update-manifest.json` serves valid HTTPS JSON matching `SHA256SUMS.txt`.
