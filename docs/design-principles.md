# Design Principles

Use this page when two good options compete. The reasons behind past decisions are in [architecture.md](architecture.md).

## Priority Order

When principles conflict, the higher one wins.

1. **Never lose a user's window.** Every grouped window must stay reachable, even if our process is killed. Failure example: an inactive tab is hidden and only our app knows how to show it again.
2. **Never slow down or damage another app.** Calls to other apps' windows must not block. Failure example: one frozen app freezes the tab strip.
3. **Fail closed on security.** If a signature, address or permission check cannot finish, refuse the action. Failure example: installing an update because its signature could not be read.
4. **Feel like part of Windows.** Respect theme, High Contrast, screen scaling, keyboard use and screen readers.
5. **Add features and visual polish** only after the four rules above hold.

The seven Win32 safety rules in [AGENTS.md](../AGENTS.md) always apply.

## Rules That Must Hold

- No network request without the user's choice, and no telemetry (usage data sent to us).
- Documentation and Settings text describe only what a user can do in the app today.
- New automatic behavior is off by default.

## Decisions That Need the Project Owner

- Product name, logo, visual style and backdrop.
- How inactive tabs behave.
- Any new network traffic, default exclusion or paid service.

## How to Check

- Rules 1 and 2: the integration tests cover forced termination and frozen apps.
- Rule 3: the update, signature and rollback tests.
- Rule 4: integration tests for UI Automation, plus the manual checks in [release-checklist.md](release-checklist.md).
- Speed, memory or drag changes: run `TabbedWindow.Bench` before and after, and compare the numbers.
