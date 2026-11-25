# Approved companion acceptance cycle

This support prepares one assisted cycle. Preparation and synthetic validation do
not authorize or execute it. The current installed applications were inspected
through files/registry only; no --help, application startup, window close or
WindowTabs startup was used to discover them.

## Installed-cycle history

The retained single-use plans `7bfd76c3`, `96503f73`, `78f2c44c` and
`a699aae8` are consumed and must not be reused. They successively exposed the
close-checkpoint transition, a vanished preflight HWND, Chromium product-family
metadata and real Chrome's implicit profile. The latest cycle passed Code cold
restore, renamed Notepad++ shortcut, cancelled close and repeated close/deleted
shortcut, then blocked complete C before partial launch. Isolation after the
block passed; later C cases were not run.

Plan `744ca5a1-2617-45fa-a94d-1066ebd3176f` is also consumed and must not be
reused. It failed before showing the panel or launching an application because
its random port `55875` fell inside Windows' excluded range `55814-55913`.
Every scenario is NOT_RUN. Preparation now obtains an available dynamic port
from Windows, and the host binds it before consuming a plan.

The intermediate unconsumed proposal `bbbc652c` is superseded because its
support predates the browser-only entry point. The consumed `6501b38d` attempt
exposed a duplicate browser-only workspace sharing C's profile; it launched no
application and must not be reused. The corrected host creates one C workspace
containing only C-browser. The current unconsumed proposal is
`9a1cb8c5-5775-47d7-b65d-c7dd7e077637`, SHA256
`c97d8af0e7d766f9a9cf586bba7e59faf4e6131797b68dcb38a750c83e548447`.
The unconsumed `d191d3a9` package is superseded because its support pins predate
the optional-A snapshot correction. Windows allocated port `51244`, outside all
current excluded ranges. The current plan's
execution marker and settings catalog are absent and its results are empty.

The first companion button now verifies only Chrome C. It opens no VS Code or
Notepad++ target, requires a new current receipt for the single Chrome slot,
compares protected observations, and can complete the authorized browser-only
cycle independently. Existing Chrome is never acquired or closed. Every
historical marker, plan and event log remains intact.

The consumed `9a1cb8c5` browser-only attempt launched Chrome and created the
separate profile, but retained no claim because Chrome transferred the window
from the process returned by `Process.Start` to another process in the same new
profile. The current proposal `7db1fb55-a9a6-4bb6-8934-65066c9492c0`, SHA256
`81bcbf4ef3cd3fc2a2377ef6fc9529f6d22fa1c60963f52c846142f9f9bf4705`,
uses the reviewed multiprocess Chrome receipt and Windows-allocated port
`56508`.

That proposal was executed once on the operator's interactive desktop on
2026-11-24 and is now consumed. Installed Chrome C acceptance passed: the host
received a new window for the plan-owned physical profile, left pre-existing
Chrome windows and protected observations untouched, and detached normally
without issuing `WM_CLOSE`. The retained event log ends with
`COMPANION_CYCLE_COMPLETED_NATIVE_SCENARIO_BLOCKED`; process exit 0 is accepted
only together with the recorded Chrome PASS and that terminal status. The
verified Chrome test window was deliberately left open. Native
At the time of that cycle, native ChatGPT/Codex/Terminal restore was blocked and
was not substituted by the Chrome result. Terminal/Codex CLI later gained a
separate installed receipt result. Codex desktop now has an official local-thread
deep link, accepted only when no existing Codex window can be reused; native
ChatGPT chats and multi-window Codex targeting remain blocked. This installed
result supersedes the earlier prepared-only status for this plan and must not be
replayed.

Independent hidden-desktop verification for the Chrome and loopback corrections
passed WorkspaceRuntime with 301 assertions. The final browser-only support,
including the multiprocess Chrome receipt, passed WorkspaceCompanion with 88
assertions and emitted `TEST_BODY_COMPLETE`. Chromium/custom branding remains
blocked. Synthetic results do not replace installed-application acceptance.

The Code cold-restore checkpoint and the independent Notepad++ shortcut/rename,
repeat-close and deleted-shortcut checkpoints precede complete C. Their results
remain recordable when Code or Chrome preflight blocks. Complete C open/restart
is indivisible and still requires both its Notepad++ and Chrome receipts; a
Chrome block cannot be downgraded to partial success. Operator commands and the
pre-execution record are under `.tools/installed-acceptance-final-evidence`.

The earlier unconsumed proposal `b7607249` is retained as history and is
superseded. A synthetic forced failure proved that the revised test entry point
returns exit 1 with `TEST_BODY_FAILED` in stderr instead of raising an unhandled
managed exception through Windows' interactive application-error UI.

The next consumed proposal, `536cac98`, stopped before launching A. Its native
command-line reader identified a same-image Code process with an implicit
profile. The new allowlisted environment reader then observed that exact live
PID and creation time: both `VSCODE_PORTABLE` and `VSCODE_APPDATA` were absent,
so the installed Code build resolves the peer to `%APPDATA%\Code`, not A's
plan-owned profile. Production now performs that process-bound read during
preflight, compares the resulting directory by filesystem identity, and still
blocks aliases, shared profiles, changed processes and incomplete reads. The
old result remains INCOMPLETE; only the new plan can test the correction.

The intermediate unconsumed proposal `cd4d7966` is also superseded. Independent
review identified `VSCODE_DEV`, which changes VS Code's product data-folder name.
The later unconsumed proposal `911d66f9` is superseded as well: review found that
VS Code treats whitespace-only environment overrides as present, so the final
implementation and package fail closed for those values instead of treating them
as absent. Neither superseded proposal may be executed.
Preflight now reads that allowlisted flag and blocks development-mode peers
instead of inferring a production profile. Conflicting case-insensitive duplicate
environment entries also fail closed as `environment-ambiguous`.

## Consumed companion proposal 0feea5b8

Prepared run `0feea5b8-3779-41e4-bbe3-59ae83e1998b` has SHA256
`f40d2e5275713df0a18775108992cace36e937eb21ee7fb893e46b2b3ded6289`.
The preparation record and literal operator commands are under
`.tools/final-companion-review-evidence` in the project root. The independent
hidden-desktop WorkspaceCompanion run passed 58 assertions with exit 0.
The separate full WorkspaceRuntime run stopped when the x64 synthetic peer's
WMI provider exceeded its deadline. Its previous 235-assertion pass is
historical. The operator subsequently ran this plan. See the installed-app outcome below.

## Latest installed-app outcome

Plan `0feea5b8` exited INCOMPLETE with no verified memberships at exit.
A stopped before launch. The same-image process had a readable WMI context
with an implicit profile. The evidence identifies the intended A directory
but contains no process-bound physical profile identity that excludes its use
by the external Code process. VS Code resolves `VSCODE_PORTABLE` and
`VSCODE_APPDATA` before `--user-data-dir`; those values are not present in the
peer's command line. WindowTabs blocks its own environment overrides, but cannot
prove the environment of an existing implicit peer. The A block therefore
remains. Explicit profiles with physical identities continue through the normal
alias and collision checks. Chrome is unchanged.

The operator saw the run token in independent.txt. The N open checkpoint
remained incomplete. The retained event contains a single aggregate error;
it cannot recover the candidate's caption, receipt or the individual restore
result. C and later scenarios did not run. The exit evidence is under
`.tools/companion-0feea5b8-exit-evidence`.

The companion now reports pending slot names and IDs, restore errors,
expected and observed membership counts, and per-claim observation status
when a receipt check fails. A registry read error is distinguished from an
empty snapshot. Snapshot removes demonstrably stale memberships before
returning. Zero current claims cannot distinguish a never-assigned slot from
a membership already removed.
The shared synthetic fixture displays a test document and exercises the
production exact-title matcher and assignment planner with a full-path
caption and then the expected basename caption. This isolates one possible
failure mechanism; the historical caption was never recorded. An exact window
receipt may ignore the provisional caption. A process receipt still requires
the configured title or, for `-nosession` document launches only, the exact
basename/full-path Notepad++ title derived from the document identity. Session
files and unrelated windows in the same process receive no such exception.
Legacy matching retains its configured title rule.

### Earlier installed-app outcome

Plan `d35fa5fd-6592-45e7-b3d5-ec64a9b24807` is consumed. A received an automatic
VS Code launch receipt. C reached its open checkpoint and blocked on
`related-implicit-profile`. Exit was INCOMPLETE, with the verified Code window
left open. The historical events are in `.tools/companion-d35fa5fd-exit-evidence`.
That consumed proposal cannot be replayed. See the operator handoff for the current proposal.

In a later metadata-only observation, PID 20288 had the OpenAI.Codex package
identity (ChatGPT.exe, product Codex, original filename chrome.exe). A child
referenced the Codex web profile. Windows Restart Manager identified that exact
parent PID and creation time as the sole reported user of the Chromium lockfile
in the package's redirected LocalCache/Roaming/Codex/web/Codex directory.
The physical profile resolver observed two existing, distinct directories for
that profile and the consumed run's empty C/profile. This establishes the
observed distinction; it does not reconstruct historical state or certify that
a process using one directory cannot also use another. Runtime classification
continues to block an unverified implicit profile. See the
[Chromium singleton implementation](https://chromium.googlesource.com/chromium/src/+/HEAD/chrome/browser/process_singleton_win.cc)
and [Restart Manager's resource-user query](https://learn.microsoft.com/en-us/windows/win32/api/restartmanager/nf-restartmanager-rmgetlist).

The host now handles errors inside deferred completion callbacks as well as during
the initial click. If starting C from A's completion raises an exception, the
panel displays the workspace, operation and reason, releases the busy state and
records a sticky BLOCKED event. An earlier successful receipt remains in the log.

VS Code 1.147.0 selected `~/.vscode-shared/sharedStorage/state.vscdb` in this
attempt. Its `wasCreated: false` message describes the storage directory; the
three items reported belong to the run-local fallback store. The log does not
identify any personal database record read or written. The companion builder
now supplies the run's Code profile as both `--user-data-dir` and
`--shared-data-dir`. Code resolves its shared database under
`sharedStorage` and its fallback under `User/globalStorage` there. The
preflight checks existing entries in the sharedStorage branch for links without
opening database contents. This covers these stores; other Code I/O and the
behavior of the revised arguments in a real launch remain unverified.
See [VS Code's shared data root](https://github.com/microsoft/vscode/blob/main/src/vs/platform/environment/common/environmentService.ts).

## Scope and blocked parts

| Actor | Real-cycle scope |
| --- | --- |
| A | Existing VS Code installation, new local project and empty isolated profile; extensions disabled and extension directory inside the run |
| N | Independent Notepad++ document and settings, used for shortcut, cancellation and repeated close before attempting C. N is a separate test workspace. |
| C | Existing Notepad++ installation, new document and separate settings directory, no plugins; Chrome with a separate empty profile and HTTP loopback page |
| B / Codex4 | Clearly labelled synthetic protected sentinels in this companion package; later Terminal/Codex CLI installed evidence is separate |
| Native chats | Codex local threads have a conditional official deep-link adapter; ChatGPT chats and Codex launches with any reusable existing Codex window remain blocked |
| Terminal / Codex CLI | Automatic new-window receipt is implemented; the separate 2026-11-24 installed cycle verified four exclusive claims, recovery, Codex4 slot relaunch and normal closure with no residual test windows |

The original complete native A/B/C/Codex4 scenario is **not accepted** by a
successful companion cycle. Loopback Chrome content is not a ChatGPT conversation.
No cookies, profiles, authentication tokens or user documents are copied.

## Preparation and approval binding

Build the helper, without executing it, using the existing SDK/cache:

```powershell
dotnet build tests/TestHost.fsproj -p:TestName=WorkspaceAcceptanceHost
./tests/Prepare-WorkspaceAcceptance.ps1
```

The application assembly must already exist in tests/Debug, as produced by the
normal synthetic runner. Preparing creates a new tests/Debug/acceptance-UUID
folder, fixtures, ownership marker and plan.json. Existing folders are rejected.
The returned plan path and SHA256 identify the exact proposal. The consumed
d35fa5fd proposal is recorded in `.tools/companion-release-evidence/prepared-plan.json`. Earlier proposals and
their execution markers are historical evidence and must not be reset or reused.

The plan pins installed executable hashes, the reviewed sources and compiled
helper/dependencies, physical run-root identity, marker, workspace definition,
document and HTML. Read-only validation rejects roots outside the physical
project/Debug, retargeted roots, reparse/hardlinked resources and changed immutable
assets. The test document may change only after the single-use execution marker
exists, and must remain an ordinary unlinked file within the run. Profiles must
remain physically distinct. These are observations, not a global filesystem
transaction: keep the run data/configuration unchanged except planned test edits.

A separate, explicit user approval must name this proposal and its scope. A hash
binds that approval; it is not a substitute for human permission. Only afterwards:

```powershell
./tests/Start-WorkspaceAcceptance.ps1 -Plan '<approved-plan.json>' `
    -ExecuteApprovedPlan -ApprovedPlanSha256 '<literal-reviewed-sha256>'
```

The starter does not rebuild, install, start WindowTabs or use the ordinary test
runner's timeout/kill supervisor. It checks pinned support before starting the
compiled acceptance helper. The helper rechecks approval binding, binaries,
resources and environment. Preparation asks Windows for an available dynamic
loopback port instead of guessing one. At execution the helper binds that exact
port successfully before it atomically creates `execution.started` with
CreateNew, sets CWD before Settings(true), and verifies the standalone settings
path. An occupied or administratively excluded port therefore cannot consume a
plan.
Replay/concurrent acquisition fails; no marker is removed after failure.
VSCODE_PORTABLE blocks authorization. Chrome policy is checked before each C open or restart. A policy conflict leaves the independent Code and Notepad++ checks available.

## One assisted cycle

1. **Independent cases and complete C setup.** Check the prepared paths. Use
   buttons 1–4 before requesting C. Code opens A, closes it normally and opens
   the missing project again. Confirm its contents. The host creates a real
   shell link for N inside the run directory, renames N, reads the link back
   and passes its parsed ID to the production model. Confirm independent.txt,
   edit it, leave it unsaved, tick the cancellation box, then use step 3.
   Cancel the native save request. Confirm the retained buffer, save that test
   file and use step 4. Two normal close operations must finish with no claims.
   The host removes only this test workspace and checks the old link ID against
   a same-name replacement. These results are recorded before Chrome preflight.
   Step 5 reads a second shell link for complete C and calls full open by ID.
   Inspect the project, C document and local page before confirming seed.
   If profile isolation is uncertain, stop at the recorded block. Do not open
   just the document from C as a fallback. Partial/missing receipts and manual
   seed assignments cannot establish automatic restore success.
2. **Missing C slots.** Normal close, then full open; both document and browser
   need production receipts. No manual binding can turn this case into PASS.
   A and sentinels must match the frozen seed snapshot.
3. **Registry recovery.** Clear the in-process registry and reload the same
   standalone catalog. Exact memberships/observations must match. This is not a
   real WindowTabs process restart.
4. **Cancelled close.** Make an unsaved edit only in the test Notepad++ document,
   select the confirmation and request C restart. Cancel its native save prompt.
   Require the same NPP slot/HWND/PID/start/generation observed live, zero restored
   replacements, an aborted result and operator confirmation of the retained
   buffer. Other failures/unverifiable observations are not a cancellation PASS.
5. **Merge and reopen.** Compare slot order and z-order, executable and launch
   target, vendor data and split slot IDs before/after merge. Then normally
   close C, merge with zero remaining claims and require both automatic receipts
   when reopening C. Save only test edits if a normal save dialog appears.
6. **Restart C.** Save/discard only test changes through the normal application
   prompts. Require complete production restore; cancellation/incomplete receipts
   remain incomplete, with no force, kill or automatic recovery.
7. **Legacy.** Restrict discovery to already leased test windows, restore C through
   the legacy entrypoint and save only the standalone session. Session data must
   remain v3 without named workspace IDs. No user catalog/session is accessed.
8. **Cleanup.** Normal close of C/A current claims only. Frozen sentinels must
   remain unchanged even though A's intended closure is allowed. A cancelled or
   unverifiable close leaves the window open and the cycle incomplete.

The helper supplies a visible control panel after approval. The save-prompt case
requires an operator; it is not unattended desktop E2E. No code adopts a window
merely because it appeared after launch or has a matching caption. Fresh process
receipt failure can expose installed-app handoff limitations and must be reported.

## Companion and Explorer evidence

The companion reads both .lnk files via Windows Shell automation. It checks
target, working directory and parsed ID and calls the production full-open
model in the isolated catalog. A rejected operation records the checkpoint
observable in the standalone settings file. A preflight rejection before a
prepared checkpoint can leave the prior phase, or no checkpoint. A blocked
multi-slot open/restart is never split into individual C launches.

Actual double-click activation from Explorer, process startup or handoff,
catalog selection in WindowTabs and shell behavior after rename/deletion
require a **separately authorized, isolated Windows session** running real
WindowTabs. Starting it can replace a running instance. Do not double-click
the companion links on the ordinary desktop. The synthetic suite covers
checkpoint failure and changed-launcher/order regressions even if the
installed-app path never encounters those conditions.

## Evidence, abort and completion

Events are compact UTF-8 JSONL, attributed to the plan hash. Full completion uses
COMPANION_CYCLE_COMPLETED_NATIVE_SCENARIO_BLOCKED; process exit 0 alone is not
success. Any failed/unverified case is sticky, even if later operator actions
continue independent checks. The starter rejects missing/incomplete exit records.
STDOUT/STDERR are retained in separate project Debug files.

Abort requests only normal close of verified workspace claims. Closing the helper
itself issues no application WM_CLOSE: it detaches only verified group members,
with an immutable snapshot, full worker preflight, per-member rechecks and empty-
group destruction. Unknown/reused HWNDs block detach. There are no main-to-group
synchronous waits. Remaining observations are reported; no app is killed and
run data is retained. Do not open user documents inside test instances.

## Validation performed before approval

WorkspaceRuntime includes synthetic tests for approval/hash rejection, source/
binary binding, single-use acquisition, physical root/resource escape, unlinked
assets, stale/baseline window selection, ordered cases, compact JSONL, fragmented/
truncated HTTP headers and incomplete-vs-complete exit classification. The same
run exercises the existing real model with synthetic HWNDs for missing slots,
A/B/C/Codex4 isolation, recovery, cancelled close, closed-slot merge and legacy.
The interactive real helper is compiled and independently reviewed, not executed.
No installed-application receipt or native save dialog is claimed verified here.

Primary references for fixture isolation:

- [VS Code CLI](https://code.visualstudio.com/docs/configure/command-line): separate user/extension directories and disabling installed extensions.
- [Notepad++ manual source](https://github.com/notepad-plus-plus/npp-usermanual/blob/master/content/docs/command-prompt.md): multi-instance, no-session, no-plugin and settings-directory switches.


### Historical preparation and failed first attempt

The final hidden-desktop WorkspaceRuntime run passed **157 assertions**, exit 0,
no timeout, TEST_BODY_COMPLETE and empty stderr. This includes the original 127
model/identity-isolation assertions and the new acceptance-boundary cases. The
actual prepared proposal was read and its source/binary/executable binding checked
by authorize(proposal, proposal.hash) in read-only mode; acquire/dispatch/host
startup were not called on that real proposal. Its execution.started and settings
JSON remain absent. The starter without approval was rejected before Process.Start.
PowerShell parsing passed; the interactive helper compiled but was not run.

Builds have no compiler errors; NU1900 warnings report an unavailable NuGet
advisory service, not a failed compilation or a successful vulnerability audit.
No packages or SDKs were installed. Logs, exact proposal/hash, file fingerprints,
review and readiness state are in the parent .tools/acceptance-evidence folder.
The existing other regression suites were not redundantly rerun. Production
WindowTabs sources were not changed by this preparation.

The first authorized attempt on 2026-11-19 failed during helper initialization,
before the panel, listener, sentinels or companion launch callbacks. Its builder
omitted `WorkspaceWindow.zorder`, causing a null unboxing failure on the first
`original.serialize()`. All real acceptance cases remain NOT_RUN. Its consumed
plan, marker, standalone catalog and logs are preserved unchanged in the prior
run directory and `.tools/acceptance-real-evidence`; the 157 assertions above did
not cover that exact helper construction path.

### Shared initialization regression correction

Only test support changes: `WorkspaceAcceptanceSupport.initialCatalog` now owns
the helper's entire initial workspace construction, identity assignment,
serialization, vendor metadata, split references and deserialization. It sets
`zorder` from the zero-based index within each group. Both the helper and the
hidden-desktop synthetic suite call this same function. Production getters and
restore behavior are unchanged.

The regression verifies the A/B/C catalog including empty B, exact per-group
orders `[0; 0; 1]`, target preservation, distinct slot IDs and unknown metadata /
split references after the round trip. The replacement proposal's actual target
data is also constructed and serialized without acquiring its execution marker
or invoking a launcher. This verifies catalog initialization, not full real host
startup or installed-application acceptance. The replacement plan needs separate
explicit approval; B/Codex4 remain sentinels, native ChatGPT/Codex desktop stays
blocked, and installed Terminal/Codex CLI acceptance remains outside this package.

Historical replacement preparation validation: WorkspaceRuntime passed **166 assertions**
on the hidden desktop, exit 0, no timeout, TEST_BODY_COMPLETE and empty stderr.
The helper compiled without errors and was not executed. The replacement plan
was read-only validated against all nine support and three executable hashes;
its execution marker and settings catalog remain absent. Starting without
approval was rejected before Process.Start. The prior attempt's recorded files
remain byte-for-byte unchanged. Build warnings are the disclosed NU1900 advisory
service availability warnings. No SDK or dependencies were installed and no
unrelated suites were rerun.

### Interactive desktop correction and operator launch

The second authorized attempt initialized successfully but ran on a
CodexSandboxDesktop while the operator's input desktop was Default. Only
approval and exit INCOMPLETE were recorded, with no Seed or acceptance scenario.
The helper was closed normally; both consumed plans, markers and evidence folders
are retained. See `.tools/acceptance-companion-execution-evidence`.

The launcher now performs a read-only desktop check before Process.Start, and
the helper independently checks immediately before CreateNew consumes the plan.
Both require an interactive nonzero session, WinSta0, and a thread desktop named
Default matching the input desktop. Missing/unreadable information blocks the
operation. No desktop switch or environment bypass exists. The synthetic fixture
may explicitly inject an observation; the real helper always uses native reads.
The check observes a point in time, not a guarantee against a later desktop switch.

The operator must open **Windows PowerShell from the Windows Start menu on the
normal desktop**, outside the coding tool's command runner. The exact prepared
commands, including the proposal hash, are in
`.tools/companion-release-evidence/operator-commands.txt`. A read-only
preflight is safe without execution approval:

```powershell
& 'C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe' -NoProfile -ExecutionPolicy Bypass -File 'C:\Users\twinba\Desktop\AI_Workspace\Progetti\WindowTabs\source\tests\Start-WorkspaceAcceptance.ps1' -CheckDesktopOnly
```

DESKTOP_READY only confirms the desktop observation. It does not start a helper,
consume a plan or establish acceptance/application-content checks. After separate
approval of the new proposal, the operator runs the second command in that file.
The helper starts with Normal window style; no script rebuilds or installs anything.
If the desktop or hashes fail validation, stop without regeneration or retry.
The complete visible helper and installed-app cycle remain unverified until then.

Current preparation verification: WorkspaceRuntime **PASS 181**, exit 0, no
timeout, TEST_BODY_COMPLETE and empty stderr. Its actual native acquisition
rejected the hidden regression desktop before creating a marker; the launcher's
read-only probe independently rejected the coding tool's hidden desktop.
Synthetic observations also cover noninteractive sessions, wrong stations,
mismatched/unknown desktops and single-use acquisition. Checkbox tests verify
that preliminary path review cannot satisfy post-launch content review.
The interactive positive case is synthetic only; the actual visible host was
compiled, not executed. Nine support and three installed-executable pins match;
the replacement marker and settings file are absent. All recorded historical
files remain unchanged. NU1900 advisory-service warnings remain disclosed;
no SDK/dependency installations or unrelated suite runs were needed.

### Status after cycle 57285cf8 and the broker investigation

The consumed cycle reached Seed and exited INCOMPLETE before the first adapter
launch. Its historical HWND could not be reobserved from the tools desktop.
A separate read-only probe using the final 32-bit library verified the running
OmApSvcBroker process birth, its distinct executable and its image-only command
line while WMI still returned an unavailable command. The synthetic runtime
suite passed 224 assertions on the hidden desktop. It exercised opening A with
an unclaimed x64 peer and preserved the blocks for an unverifiable candidate
and a shared live profile. No new companion plan or real cycle was run.
The installed-app scenarios (including cancelled close, restart, merge and
legacy restore) still have no real acceptance result. B/Codex4 remain synthetic.

### Profile-context preflight correction

The subsequent Seed reached the real preflight and stopped before any launch on
an outside window with unreadable context. It exited INCOMPLETE; the candidate
HWND was not recorded in that attempt, and attribution to a particular app remains
unverified. Its consumed plan and logs remain intact.

The profile-context implementation and limits are documented in
[workspace-runtime.md](workspace-runtime.md#profile-preflight-and-cross-architecture-process-context).
Current synthetic verification passed WorkspaceRuntime **196 assertions** and
GroupingIsolation **41 assertions**, exit 0, no timeout, completed bodies and empty
stderr. A console-only x64 peer and the unchanged x86 test host actually read and
bind each other's contexts. Provider denial under the tool restriction first
failed closed; the authorized hidden-desktop verification outside that restriction
passed. No installed applications were used, no assertions weakened, no retry or
sleep added to the fixtures. A restore-assets collision in the new helper project
was fixed by placing the project in its own directory.

The replacement plan pins the corrected compiled support and current installations.
It is prepared only: a new explicit authorization is required for the operator's
manual desktop execution. Unknown/inaccessible contexts can still block correctly;
the correction does not guarantee installed-app acceptance. That historical
cycle retained its then-current native chat/Terminal limits and synthetic
B/Codex4 scope.

### Process-image lookup correction

The following consumed attempt f8179a52 recorded an image-identity preflight block
for HWND 0x60DE2/PID 12716, then exited INCOMPLETE with no remaining claims. No Seed
launch completed. The correction uses query-limited process-image observation and
a physical lookup dedicated to observed images, including WOW64 System32 access;
see [workspace-runtime.md](workspace-runtime.md#process-image-observation-with-limited-rights).
No process-name exclusion, additional launch permissions or manual acquisition
bypass is added. This is distinct from the earlier context-reader correction.

Verification after independent-review correction: WorkspaceRuntime **PASS209**,
exit 0, no timeout, TEST_BODY_COMPLETE, empty stderr. The synthetic peer denies
the old full-query right while its image remains readable with limited rights;
its DACL is restored before normal exit. Native-System32 file identity matches
between the x64 peer and x86 image lookup, while configured System32 remains in
the x86 filesystem view. GroupingIsolation **PASS41** was also run in this change;
it precedes the final image-lookup-only adjustment and its pure algorithms were
unchanged. The final Runtime run covers that adjustment. No assertion, retry,
sleep or tolerance was used to hide a failure. The new prepared plan requires
separate operator approval; installed-app acceptance remains unverified.

The dedicated `WorkspaceCompanion` suite runs the shared fixture contracts on
a hidden desktop, including the saved link for the independent document and
the complete two-slot C workspace after renaming. It does not start the
interactive acceptance helper. `WorkspaceRuntime` continues to include the
same contracts along with its process-provider and lifecycle tests.
