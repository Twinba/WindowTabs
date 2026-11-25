# GroupLifecycle physical-frame fixture follow-up

This test-only follow-up is separate from PR-01 and
[PR-NATIVE-01](minimize-anchor.md). No production code or test configuration is
changed. The PR-NATIVE-01 factory correction and its saved patch remain intact.

## Verified cause of the setup failure

On 2026-11-18, a diagnostic GroupLifecycle run reproduced the setup failure on
the hidden desktop. Its source form moved from a 96 DPI monitor to a 120 DPI
monitor. A fixture-only WndProc override logged messages before and after the
unchanged base handler:

1. WM_WINDOWPOSCHANGED finished with the requested 640x480 frame.
2. WM_DPICHANGED entered with native DPI 120, managed DPI 96 and bounds 640x480.
   Its suggested rectangle was 800x600.
3. Inside the base WM_DPICHANGED handler, nested window-position messages applied
   800x600. The base handler exited with native and managed DPI 120 and 800x600.
4. The setup assertion failed before prepareMinimizeAnchor was called.

This identifies the fixture's WinForms DPI handling as the source of this size
change. It is not evidence of a production prepareMinimizeAnchor defect, nor of
the old WINDOWPLACEMENT getter causing it.

## Minimal correction

Only the existing source form in the native minimize/restore block subscribes to
DpiChanged and sets Cancel=true. This models an application which retains its
physical frame instead of applying WinForms' suggested scaled rectangle. The
subscription is disposed when that try body exits, including on failure. Global
DPI awareness, other forms, the rest of GroupLifecycle and TestInit are unchanged.

The trace still calls the base WndProc exactly once, without altering its message
or result. The test makes one positioning call per target monitor. It retains
all original geometry/state assertions and the PR-NATIVE-01 setup checks, and
adds exact equality between managed and native DPI. There are no new retries,
sleeps or tolerances. Applications which intentionally resize on DPI changes are
outside this fixture's model.

## Actual verification

SDK 10.0.404; net48/x86 test host; hidden desktop; only GroupLifecycle selected.
All three executed builds completed with zero warnings and zero errors.

| Run | Result |
| --- | --- |
| Trace, uncorrected fixture | FAIL at requested-frame setup, before prepare |
| Corrected fixture | Setup and exact before/after prepare checks pass on both monitors; FAIL at the later parking assertion |
| Corrected fixture with parking diagnostics | Same result; diagnostic evidence below |

VERIFIED: corrected transitions 96 to 120 and 120 to 96 retain 640x480, update
managed DPI to the native DPI, and preserve the requested frame through
prepareMinimizeAnchor on both monitors. The original first-monitor normal
minimize/park/restore checks also pass.

VERIFIED: the next failure is the unchanged assertion
`A centred minimized title bar remains on screen`. On the second monitor,
after parking, the observed title bar is `(1200,1080,160,28)`. The monitor bounds
are `(-1920,3,1920,1080)` and `(0,0,2560,1080)`; it intersects neither monitor.
However, VirtualScreen is `(-1920,0,4480,1083)`, whose bounding rectangle includes
the empty area at the second monitor's bottom. The title bar intersects this
bounding rectangle. The assertion is preserved; the suite remains FAIL.

INFERRED: a follow-up can express the intended no-visible-monitor condition by
checking exact intersection against each actual monitor, instead of the virtual
bounding rectangle. That assertion change is not part of this correction.

The later maximized cross-monitor block and the rest of GroupLifecycle after the
parking assertion are NOT REACHED. No full regression run, CI run, Release build,
interactive desktop run or production WindowTabs launch was performed.

## Evidence and separation

The parent workspace's `.tools/group-lifecycle-dpi-evidence/` contains the entry
snapshot, uncorrected trace source/logs, corrected logs, final logs/results and
`GROUPLIFECYCLE-DPI-FIX.patch`. This patch is relative to the local PR-NATIVE-01
state and contains only this fixture change and this document. PR-01 and the
original PR-NATIVE-01 patch are not included in it.

Independent review checks the diff, scoped cancellation, exact assertions and
saved diagnostic evidence. The passing targeted preparation checks must not be
reported as a passing GroupLifecycle suite.
