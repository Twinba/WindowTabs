# GroupLifecycle parking oracle follow-up

This test-only change follows the [DPI fixture correction](group-lifecycle-dpi-fixture.md).
It remains separate from PR-01, PR-NATIVE-01 and that correction. No production
code, configuration or earlier document/patch is changed.

## Expected behavior and the old false positive

A parked minimized title bar must cover no pixels of any actual monitor. This
includes taskbar pixels: the oracle uses Screen.Bounds, not WorkingArea.
Normal/maximized restore geometry and horizontal centering remain exact checks.
Parking must also leave the combined-group bar below its source monitor; a
screen elsewhere extending farther down does not by itself require going below
that screen's bottom. Any overlap with a monitor underneath is still rejected.

VERIFIED in the preceding run: the bar at `(1200,1080,160,28)` intersects neither
`(-1920,3,1920,1080)` nor `(0,0,2560,1080)`. It does intersect their bounding
VirtualScreen rectangle `(-1920,0,4480,1083)`. The latter contains an empty area
below the shorter monitor, so it is not an exact visibility oracle.

## Test changes

`intersectsMonitors` is a test-only pure function which detects positive-area
intersection with any supplied monitor rectangle. `intersectsDisplay` supplies
the actual Screen.Bounds values. Touching an edge has zero overlap; a single
overlapping pixel counts as visible. Zero-area window rectangles are not visible.

The function is checked against 12 explicit cases: the recorded offset layout,
one-pixel overlap, negative coordinates, exact edge contact, outside all screens,
a horizontal gap, visibility only on the second monitor, a bar spanning a gap,
stacked monitors, the bottom of a stack, zero width and zero height. An additional
counterexample confirms that the old bounding-rectangle check reports the
recorded empty gap as visible.

The same oracle now checks the normal and maximized parking results and the
combined-group fixture's visible-before/hidden-after conditions. The separate
combined-group vertical lower bound uses the source monitor captured before
parking, rather than VirtualScreen.Bottom. It retains a directional constraint
as well as the independent no-monitor-overlap constraint.

There are no new retries, sleeps, tolerances, positioning calls or DPI behavior
changes. Existing waits elsewhere in GroupLifecycle are unchanged.

## Actual local verification, 2026-11-18

Only GroupLifecycle was selected through the standard hidden-desktop runner,
using SDK 10.0.404 and its net48/x86 host. No WindowTabs production process was
started. The fixture owns the synthetic windows used by the suite.

| Verification | Result |
| --- | --- |
| Application assembly and test-host builds | PASS, zero warnings/errors |
| Pure parking geometry cases | PASS, 12 cases plus the old-oracle counterexample |
| Normal and maximized minimize/park/restore | PASS on both actual monitors, including 96/120 DPI |
| Complete GroupLifecycle body and cleanup | PASS, TEST_BODY_COMPLETE present |
| Runner result | ExitCode=0, TimedOut=false, Attempt=1 |

VERIFIED: the previously failing second-monitor parking position is unchanged
and passes the actual-monitor oracle. The later combined-group checks and the
rest of GroupLifecycle are now reached and complete successfully.

Limits: the physical machine supplies two side-by-side offset monitors; separated
and stacked configurations are covered by pure geometry cases, not by changing
the machine's display configuration. This run does not cover other suites,
Release, CI, interactive production use or applications that intentionally scale
their own windows on DPI changes. It is not a claim that all PR-01 checks passed
in this task.

The parent workspace's `.tools/group-lifecycle-parking-evidence/` contains the
entry snapshot, final logs/results and `GROUPLIFECYCLE-PARKING-ORACLE.patch`,
relative to the prior local state. Earlier patches remain intact. Independent
review covers this diff, its geometric contract and the saved execution evidence.
