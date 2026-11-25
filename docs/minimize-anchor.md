# PR-NATIVE-01: minimize-anchor characterization

This local change is independent of the uncommitted workspace identity work
(PR-01). The only production change initializes `WINDOWPLACEMENT` through
`NewWindowPlacement()` in `Win32Helper.GetWindowPlacement`. It does not change
placement queues, show commands, coordinates, grouping, matching or restore.

The Win32 input contract requires `length` to be initialized before calling
[`GetWindowPlacement`](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-getwindowplacement).
This contract correction is not evidence that the old getter caused the
GroupLifecycle failure.

## Focused fixture

`tests/MinimizeAnchor.fsx` creates only its own forms, on the runner's hidden
desktop. On each enumerated monitor it checks fresh normal, show/maximize/show,
maximized and genuine no-owner control windows. Separate preconditions verify
native read success, visibility, minimized/maximized state, native show command,
monitor, exact requested frame (normal windows) and the expected active branch.
Failed setup is reported before preparation is called.

Snapshots record bounds, DPI, monitor/work area, owner, extended style,
IsZoomed/IsIconic, the wrapper's placement, and an initialized native read's
return value and last error on failure. A zero-length native read is diagnostic
only: successful readback does not prove valid input initialization.
Immediate and one posted UI observation assert exact frame and show-state
preservation, and completion of anchor preparation. There are no added sleeps,
retries or geometry tolerances. No-owner controls must have a native owner of
zero and must skip the active branch.

The original GroupLifecycle block gains diagnostic snapshots and explicit setup
assertions. Its original post-prepare equality assertion remains unchanged.

## Local evidence, 2026-11-18

Source HEAD: `a89c2b99064ffe83fc18e76350b2e7abe2e4b5c2`, with local PR-00/PR-01
changes retained. SDK 10.0.404, net48/x86 test host, hidden desktop, two monitors.
Only MinimizeAnchor and GroupLifecycle were selected for the comparison.

| Verification | Before factory | After factory |
| --- | --- | --- |
| Build | PASS, zero warnings/errors | PASS, zero warnings/errors |
| MinimizeAnchor | PASS, 267 assertions | PASS, 267 assertions |
| Active preparation cases | 6, no setup skipped | 6, no setup skipped |
| No-owner controls | 2 | 2 |
| GroupLifecycle | FAIL before prepare: requested frame not established | FAIL before prepare: requested frame not established |

VERIFIED: in both GroupLifecycle runs, before the failing preparation call,
the requested `(-1820,103,640,480)` frame is already
`(-1820,103,800,600)`. The monitor changes from DISPLAY2 at 96 DPI to DISPLAY1
at 120 DPI. The window is visible, normal, not minimized, with `showCmd=1` and
`needsMinimizeAnchor=true`. Preparation is not called after failed setup.

VERIFIED: zero-length diagnostic reads succeeded on this Windows installation
and returned the same placement fields as initialized reads. The factory change
did not change these observed test outcomes.

INFERRED: DPI-dependent fixture scaling is a plausible explanation for the exact
1.25 size ratio. The responsible message/handler is not yet traced; this is not
a demonstrated production placement bug.

An initial run of the new fixture also found that removing the owner after
positioning resized a no-owner control from 640x480 to 800x600 on the 120 DPI
monitor, before preparation. The fixture now removes its owner before its single
positioning call. This changes setup order only; strict assertions remain.

## Limits and next gate

The focused maximized case covers its current monitor, not a maximized window
with its restore rectangle on a different monitor. No production app launch,
interactive desktop verification, Release build, full regression run or CI run
was performed. GroupLifecycle stops at the new setup assertion, so later checks
are not covered by this run. The existing suite's unrelated waits were not
changed or used to relax these checks.

Independent review found no blocking issue in this scoped diff. Review feedback
added explicit target-monitor and native-show-command preconditions.
The integration gate remains failing. A separate fixture investigation should
trace the DPI transition and propose the smallest setup correction, preserving
the exact geometry assertions and keeping queue/state/coordinate production
behavior unchanged unless additional diagnostics justify a change.

Raw comparison logs and a patch containing only PR-NATIVE-01 are kept outside
the source repository in `.tools/native01-evidence/` of the parent workspace.
