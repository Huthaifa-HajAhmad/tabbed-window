# Project Goals

## User Outcome

A Windows 11 user can group any normal desktop windows into tabs, trust that no window is ever lost, and forget the tool is running.

## Agreed Targets

Limits come from [release-checklist.md](release-checklist.md). Last values were recorded at the end of Phase 3 in [progress.md](progress.md).

| Goal | Target | Last value |
| --- | --- | --- |
| Idle CPU, 3 to 5 groups | below 0.2% | 0.03% to 0.12% |
| Private memory | below 80 MB | about 69 MB |
| Memory for each extra group | below 5 MB | 0.17 MB |
| Strip follows a dragged window (95th percentile) | below 16.67 ms at 60 Hz, 8.33 ms at 120 Hz | 1.27 ms, 1.32 ms |
| Handle growth after 1,000 cycles | none | none |

## Not Goals

- Reparenting windows or injecting code into other apps.
- Grouping apps that run as administrator.
- Replacing the internal tabs of browsers, File Explorer, Terminal or Notepad.
- Telemetry or accounts.

## Open Questions

- Is the goal a free open-source tool only, or also a paid or Store version?
- Which users come first: developers, office users or multi-profile browser users?

## How to Check

Requires Windows 11 x64, the .NET 10 SDK and a signed-in desktop session. Run the build, test and benchmark commands in [AGENTS.md](../AGENTS.md). The integration tests open real windows, so do not use the computer while they run.
