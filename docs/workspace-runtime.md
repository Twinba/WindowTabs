# Named workspace runtime integration

This local change builds on PR-01 and keeps the native getter, DPI fixture and
parking-oracle changes separate. It connects persistent identities to live
membership and adds explicit complete-open, close, restart and merge operations.
It does not claim that every application's project/chat identity is implemented.

## Ownership and grouping

The live group editor lists every eligible top-level window on the current desktop, including a
window whose application currently has tabs disabled. Moving it into a row is an explicit request
to enable tabs for that application; the setting is applied while discovery is suspended, before
the window is handed to the target group. Saving retains the existing row and tab order and adds
only the selected joining windows. Explorer and shared-host programs such as Python are therefore
available without allowing the next discovery refresh to undo the edit.

`WorkspaceRuntimeRegistry` is shared across models. Its serialized access also
supports reads from group STAs without synchronous main-thread calls. Membership
includes WorkspaceId, GroupId, SlotId and HWND/PID/process-start/generation. A
per-window native generation property disappears when the window is destroyed.
Reused handles invalidate old observations. Observation failure on a live HWND
keeps its claim protected and rejects operations; it is not treated as closure.

Saving a new named workspace explicitly claims its captured, previously unowned
windows. `bindNamed` accepts an explicit selected application HWND and slot; it
does not infer ownership from a title. A second workspace cannot claim it.
Catalog changes reconcile known definitions while retaining valid observations.

Guards run before optimistic group additions, before asynchronous source cleanup,
and on the destination STA. A protected group accepts only windows belonging to
the same WorkspaceId/GroupId. Rejected transfers report failure and remove only
their own staged token. Discovery filters incompatible targets; owned groups are
protected from automatic merging. Unowned grouping heuristics remain unchanged.
Named native placement, z-order and split callbacks recheck current observations.
Native calls still have the usual Windows check-to-call race; no cross-process
atomic HWND transaction is claimed.

## Restore modes and causal launch

`--workspace <name>` and the existing restore button retain legacy layout restore,
including legacy matching for unowned windows. Its own exact SlotId claims are
restored first; foreign claims are excluded, and a protected group never acquires
an unbound fallback window. Legacy retry retains that identity scope. Automatic session capture/read remains separate v3 data without named
identities. Session capture excludes destroyed/stale HWNDs before reading z-order.

New commands accept a unique name or canonical WorkspaceId:

```text
WindowTabs.exe --workspace-open "C"
WindowTabs.exe --workspace-close "C"
WindowTabs.exe --workspace-restart "C"
WindowTabs.exe --workspace-merge "C"
```

In Settings, select a named workspace and choose **Save workspace shortcut**.
Choose the destination of the Windows `.lnk` file. It points to this WindowTabs
executable and uses `--workspace-open-id <WorkspaceId>` to run complete-open.
The shortcut continues to identify its workspace after a rename. Removing
that workspace makes the shortcut fail even if a different workspace has the
same display name or a display name equal to the removed ID. The four named
operations above remain available from Settings and the command line.
Commands are forwarded to the running instance instead of replacing it. Their
initial response acknowledges acceptance; final outcomes are shown asynchronously.

The strict path accepts an existing exact claim or a causal per-slot launch
receipt. A process receipt requires exact PID/birth, executable and identity
argument plus the configured title. A `-nosession` Notepad++ document also
accepts the exact basename/full-path title derived from that document. An exact
WindowLaunch observation does not depend on a provisional caption. A
mutual-uniqueness planner covers the whole catalog; ties never resolve by order
or title similarity.
No unbound pre-existing window is acquired merely because its metadata matches.
In particular, Codex4 remains independent even when it is the sole pre-existing
window with the same metadata as a closed C slot.

Every missing slot launches separately, even when executable paths are equal.
The generic launcher returns the newly started PID and process-start time.
Forwarding to an older singleton process supplies no receipt for its windows.
A trusted app adapter may return an exact stamped WindowLaunch observation;
pre-existing HWNDs and zero/invalid generations are rejected. Receipts are scoped
to the operation/slot and removed on completion or failure. Discovery monitoring
is suspended during the operation and resumed during cleanup. Receipt, arguments
and observation are checked again immediately before the claim; an HWND or
context that changes after planning remains pending.

Planning reads one validated ownership snapshot for the complete slot/candidate
matrix instead of re-enumerating every claimed process for every comparison.
The selected candidate is still matched against the live registry and observed
again immediately before its claim, so this snapshot is not an authorization
cache.

## Explicit launch data

The slot editor exposes optional launch-target JSON. No arbitrary process command
line, browser state or authentication token is automatically saved. Example slot:

```json
{
  "slotId": "33333333-3333-4333-8333-333333333333",
  "name": "VS Code project C",
  "processPath": "C:\\Apps\\Microsoft VS Code\\Code.exe",
  "title": "ProjectC - Visual Studio Code",
  "launchTarget": {
    "arguments": ["--new-window", "--user-data-dir", "C:\\WorkspaceProfiles\\C", "C:\\Projects\\ProjectC"],
    "workingDirectory": "C:\\Projects\\ProjectC",
    "identityArgument": "C:\\WorkspaceProfiles\\C"
  }
}
```

Paths/titles are examples, not discovered configuration. `WorkspaceTargets.vsCode`
builds this argument structure. The [official VS Code CLI documentation](https://code.visualstudio.com/docs/configure/command-line)
documents new-window and separate user-data directories; it does not establish
that our PID receipt works for every installed launcher/build. No real VS Code
launch was performed. Portable mode can override the user-data-directory option.
Windows arguments are individually quoted and parsed without a shell.

## Close, restart, merge and durability

One workspace operation lock covers preflight through final cleanup. Restart
validates every desired slot's specific target and executable before any close.
A checkpoint containing the named definition and phase is atomically flushed
through Settings before requests are sent. Settings without confirmed durable
flush support cannot execute this lifecycle path.

When a target is absent, the block names the affected slot and explains that the
exact window must be reopened before the workspace is updated or saved again, so
WindowTabs can recapture it automatically. **Restore selected** remains the
non-destructive action for arranging windows that are already open. Restart and
complete-open never fall back to an executable path that could reopen the wrong
document or sub-application.

Saving a named workspace now captures a target directly from each live window when
Windows exposes a concrete identity. Explorer windows use the folder reported by
the Shell window object and reopen it with Explorer's new-window option so a reused
window cannot satisfy the receipt. Direct processes such as `pythonw.exe` retain their exact
argument list only when it contains an absolute existing file or directory; that
resource becomes the identity checked on the launched process and window. A standalone
program whose verified command line contains only its image path instead retains that
exact absolute executable as an argument-free direct target. It is assigned only from
the newly started process receipt, never from an existing matching executable or title.
When a script lives in a folder with an adjacent, same-named Windows `.lnk` and that
shortcut verifiably references an existing launcher inside the script folder, the Shell
shortcut is retained as the preferred launcher. This preserves virtual-environment and
dependency setup performed by VBS/CMD wrappers instead of bypassing it by invoking the
observed interpreter directly. The target retains the original script identity. Assignment
requires a fresh exact-title window that was absent from the pre-launch inventory, the same
host image family and the same script argument; a wrong-image, wrong-script or pre-existing
lookalike is not acquired.
If automatic discovery finds no link, **Configure opening** offers **Windows
shortcut**. The user can browse for or replace both the `.lnk` launcher and the
expected script file. Both files must exist; the script remains the receipt
identity, so selecting a launcher never relaxes window assignment to title alone.
VS Code and Notepad++ are normalized through their existing verified builders. An
unreadable command line or a shared host without a concrete resource remains blocked.
Adding, binding, merging or recovering a live claimed slot also backfills the target,
so old definitions can be upgraded without hand-editing JSON.

At startup, catalog loading persists every target that can be recovered from a
still-current durable window membership. It also upgrades an existing closed slot
whose exact executable is a standalone application (for example `start.exe`) to an
argument-free direct target. Shared interpreters and hosts such as `pythonw.exe`,
Node, Java, shells, VS Code, browsers and Terminal are excluded from this shortcut:
their saved script, document, project, folder, profile or URL remains mandatory.
Explorer continues to reopen the exact saved folder with its dedicated adapter.
A named workspace that still lacks one
or more targets is reported as incomplete after discovery: the user can open the
Workspaces page focused on the first missing slot, complete it from the exact live
windows, delete that definition, or keep it for later. Opening or restarting such
a definition returns an incomplete
result without launching replacements, closing owned windows or raising the former
blocking preflight error. Coincident executable names or titles alone never repair
or acquire a slot.

Starting another split from tabs outside an existing parked split extends the
same pane tree. Repeating the operation for another pair in one group therefore
keeps the earlier panes instead of replacing them.

Closing a workspace whose slots are already closed succeeds when there are no
remaining live claims or unresolved window stamps in the recovery inventory.
The saved slots remain available to complete-open. If a prepared operation
fails while its catalog is still current, the model records the incomplete
phase. An unconfirmed checkpoint write is surfaced as an error.

Only exact owned observations receive asynchronous WM_CLOSE. The application
controls save prompts/cancellation as documented by [Microsoft](https://learn.microsoft.com/en-us/windows/win32/winmsg/wm-close).
Relaunch starts only after every requested exact window object is gone. A reused
numeric HWND with a different PID or process birth proves only that the original
object closed; the replacement is never touched. A generation-only change in the
same process remains ambiguous until the existing deadline, then blocks with
closed/live/ambiguous counts. Cancellation, an unreadable or unresponsive window,
changed catalog or a 15-second unresolved observation aborts without killing
processes or relaunching any replacement. Other windows may have
already accepted closure; their slots/checkpoint remain. There is no rollback of
application buffers and no automatic replay of an interrupted checkpoint.

Merge reads placement and legacy presentation fields between checks of the
current membership, then saves and requests confirmation from the settings
store. A slot with a configured launch target retains its launcher executable,
including when the application delegates its window to another process.
Appending selected windows to an existing group assigns order values after
the highest saved order, including closed slots.

Merge updates presentation/placement of owned open slots by identity. It retains
closed slots, explicit launch identities, unknown JSON and stable split references.
It does not silently import unrelated unbound windows or delete closed definitions.

## Previous integration verification (before residual recovery/UI)

Final hidden-desktop run (SDK 10.0.404, net48/x86):

| Suite | Actual result |
| --- | --- |
| WorkspaceRuntime | PASS, 42 assertions and completed cleanup |
| WorkspaceIdentity | PASS, 83 assertions |
| GroupingIsolation | PASS, 41 assertions |
| GroupLifecycle | PASS, completed body/cleanup including queued ownership change |
| Architecture | FAIL, callback phase=queued and groupExited=false at the original five-second assertion |

Builds completed with zero warnings/errors. The overall verification gate remains
open. The local original baseline also failed Architecture, earlier at Settings
dispatch; this is not proof of an identical cause. No timeout/retry/tolerance was
added to make a failing assertion pass. The test-host ordering invariant passes,
but the deferred harness does not resolve the Architecture callback failure.
Independent review found no further concrete static issue in the reviewed runtime
paths and confirmed four successful suites; it did not approve overall completion.
Logs and entry/current file fingerprints are in the parent workspace's
`.tools/workspace-runtime-evidence/`.

The test host registers the suite body during script initialization and executes it
from the STA entry point afterwards, inside the original WinForms lifetime.
Architecture asserts that its script initializer has completed before the body
starts. This avoids holding script initialization locks while workers call back.
The original callback deadlines and assertions are unchanged.

The native fixture uses synthetic HWNDs A/B/C plus independent Codex4, all with the
same EXE/title. Injected launch/identity adapters create only synthetic forms and
do not verify any real application's integration. Tests exercise real model/group
entrypoints, cancelled and successful restart, per-slot launches, repeated open,
close, merge/unknown JSON/splits, stale observations and legacy command parsing.

Functional gaps recorded at that earlier revision:

- ChatGPT/Codex chat/project identities, Chrome profiles/tabs, Terminal sessions
  and Notepad++ documents need verified per-application adapters where a new
  process receipt is insufficient. No internal application state is fabricated.
- The user must supply actual project/profile/document launch targets. Defaults
  cannot reconstruct a specific missing project from only an executable/title.
- This earlier verification predates durable HWND stamps and the window/target pickers described below.
- The earlier verification did not exercise the new explicit add/bind/configure UI workflows.
- No live application launch/closure, Release, CI or desktop E2E was authorized or
  performed. A synthetic pass is not final acceptance of the complete real-app
  A/B/C scenario.


## Residual integration: durable identity and explicit selection

The schema-v4 catalog still contains no HWNDs. `WorkspaceWindowStamp` stores the
workspace/group/slot UUIDs and PID/start time as fixed integer HWND properties.
A commit marker is written last; no process-owned pointer is stored on another
process's window. The properties survive WindowTabs exiting, but disappear when
the application destroys its HWND. Recovery validates the complete current
inventory before claiming anything: duplicate SlotIds on two windows quarantine
both, and unknown catalog identities, stale PID/start times, malformed versions
or failed observations are protected rather than matched by executable/title.
A fresh per-process generation guards subsequent HWND observations. This is
recovery while application windows survive WindowTabs, not restoration after the
application/Windows itself has restarted. A closed/recreated application needs a
new causal launch receipt or an explicit user selection.

Discovery registers the recovered group after restoring its native group token.
Both runtime grouping and legacy placement reject unresolved stamps; legacy
matching cannot move a quarantined unclaimed window before the group guard runs.
Removing a known catalog definition clears only the stamp of its still-current
observation. Unrecognized or invalid foreign stamps are not silently overwritten.
They require diagnosis instead of automatic assignment. An interrupted catalog
checkpoint is never automatically replayed into window closure.

The Workspaces page now offers selection of current unowned groups when creating
a named workspace, explicit addition of selected windows to a workspace/group,
binding a selected window to an existing closed slot, and a structured opening
configuration. Picker observations include PID/start/generation and are rechecked
at assignment; captions are for users and do not confer ownership. Catalog writes
must be durably confirmed before binding. New slots receive persistent IDs and
retain existing closed slots. Reopening a configured target retains its original
arguments when only its executable or expected title is edited.

## Documented target builders and acceptance boundary

These builders construct argument lists, without a shell. Paths and session IDs
are user-supplied; none is inferred from a coincident window title.

| Target | Context opened | Binding limit |
| --- | --- | --- |
| VS Code | absolute project/workspace plus separate absolute user-data directory | receipt, exact executable/title and isolated profile argument; implicit related peers remain blocked |
| Chrome / ChatGPT in Chrome | explicit HTTP(S) URL plus separate absolute user-data directory | same receipt safeguards; no claim to restoring every browser tab |
| Notepad++ document | `-multiInst -nosession` plus absolute document | new process receipt, exact resource argument and configured or document-derived exact title |
| Notepad++ session | `-multiInst -openSession` plus absolute session XML | same safeguards; session contents are managed by Notepad++ |
| Windows Terminal | new window, starting directory and optional profile | automatic receipt uses the documented forced-new window plus an unguessable, persistent tab title; baseline windows and non-Microsoft lookalikes are rejected |
| Codex CLI in Terminal | new terminal, absolute Codex executable, `resume` and supplied session UUID | the same Terminal receipt identifies the new window; the UUID identifies the requested CLI session, not a native Codex desktop chat |
| Codex desktop thread | official `codex://threads/<thread-id>` deep link copied by Codex | automatic only when no existing Codex desktop window can be reused; a sole fresh OpenAI Codex window is the causal receipt |

`requiresConfirmation: true` is an additive launchTarget field. It survives
serialization alongside unknown JSON. A launch receipt cannot automatically
acquire this target; the UI explains that selection is required. Restart rejects
it during preflight, leaving all current windows open. The public CLI documents
opening contexts; it does not by itself establish a reliable HWND identity across
Terminal brokers or a single-instance application's process handoff.

Primary specifications consulted:

- [VS Code CLI](https://code.visualstudio.com/docs/configure/command-line).
- [Chromium profiles](https://www.chromium.org/developers/creating-and-using-profiles/)
  and [user-data directories](https://github.com/chromium/chromium/blob/main/docs/user_data_dir.md).
- [Windows Terminal command-line arguments](https://learn.microsoft.com/en-us/windows/terminal/command-line-arguments).
- [Notepad++ manual source](https://github.com/notepad-plus-plus/npp-usermanual/blob/master/content/docs/command-prompt.md).
- [Codex CLI reference](https://developers.openai.com/codex/cli/reference/).
- [Codex commands and deep links](https://learn.chatgpt.com/docs/reference/commands).

A ChatGPT conversation URL or Codex CLI session UUID is not a native desktop
window identity. Codex desktop now publishes a stable local-thread identity and
deep link, so WindowTabs can open that exact thread when the launch can produce
one unambiguous fresh Codex window. The protocol does not select a window. If a
Codex window already exists, or more than one Codex thread is missing from an
operation, preflight blocks before contacting the singleton app; it never relies
on EXE/title coincidence or lets Codex reuse A/B/C/Codex4. Native ChatGPT chats
remain blocked because they have no equivalent documented per-chat deep link.

## Dispatch diagnosis in the residual integration

The diagnostic run captured the Architecture worker inside the first queued
`createGroupInfo` callback, constructing a TabStrip font through
`SystemFonts.MenuFont` / `GdipCreateFontFromLogfontW`. Dispatch was active; the
following test callback remained queued. This single sample does not establish
whether font initialization was slow or blocked, nor a common cause with the
original baseline's earlier Settings-dispatch failure.

Architecture now measures a separate, explicit `TabMetrics.font` precondition
for all four styles on the main fixture thread, disposing every result. Its
original five-second dispatcher assertion remains unchanged. A PASS following
this experiment would establish only the warmed fixture condition, not a product
font/startup fix. GroupLifecycle also failed its first callback in the diagnostic
run; a worker-stack probe was added without assuming the same cause. No retry,
sleep or relaxed geometric/time assertion was introduced. Results of the final
run are recorded separately in the parent `.tools/residual-integration-evidence`.


### Launch preflight and process-local fixture errors

Default platform launches now reject an executable that does not implement a
recognized documented builder: Code/Code Insiders, Chrome, Notepad++ and Windows
Terminal. A Chrome/VS Code target needs an isolated profile; portable VS Code with
an adjacent `data` directory is rejected because it overrides that isolation.
Terminal needs the exact documented new-window contract; that contract now gains
a causal title receipt at dispatch. Other Terminal argument shapes remain manual.
A supplied trusted launch adapter is separate from the default executable path;
synthetic fixtures use that injection rather than starting any real application.
Changing a native ChatGPT executable's arguments to Chrome/Code switches does
not turn it into a supported adapter and is rejected before closure/launch.

For profile targets, preflight checks every pending slot before the first launch,
and every restart slot before the first close. Both `--user-data-dir=value` and
`--user-data-dir value` are recognized; duplicate/missing profile flags and
Windows drive-relative/root-relative paths are rejected. Fully qualified paths
are normalized with GetFullPath and compared without case, across the complete
catalog including closed slots. Reusing another workspace's profile is rejected.
Outside windows of the same executable must expose a different verified profile;
a shared or unobservable profile blocks launch instead of contacting a singleton
instance that could belong to A/B/Codex4. Receipt rejection alone would be too late
to prevent that launch side effect.

At that earlier revision, path comparison was lexical: junctions,
8.3 aliases, extended namespaces and alternate network/mapped-drive names are not
resolved as one directory. Use distinct ordinary canonical profile directories;
That limitation is superseded by the physical-profile integration below.
Other concurrently opening programs can race Windows checks and native calls.

After the user observed a Windows application-error box from the failed synthetic
GroupLifecycle host, `TestInit` sets and reads back only that test process's
`SEM_NOGPFAULTERRORBOX` flag. No global Windows/WER configuration is changed;
exceptions and nonzero exit codes remain failures. This follows Microsoft's
[SetErrorMode](https://learn.microsoft.com/en-us/windows/win32/api/errhandlingapi/nf-errhandlingapi-seterrormode)
and [UnhandledExceptionFilter](https://learn.microsoft.com/en-us/windows/win32/api/errhandlingapi/nf-errhandlingapi-unhandledexceptionfilter)
contracts. A fresh deliberately crashing process was not used merely to verify
absence of a dialog. GroupLifecycle's captured worker stack independently showed
the same native font creation path, justifying its own measured font precondition.
The prior DPI fixture, exact monitor parking oracle, native WINDOWPLACEMENT getter
and PR-01 schema/migration changes have not been folded into a new native fix.


## Final residual integration verification, 2026-11-18

The final runner exited 0 on the hidden desktop, using the existing SDK 10.0.404,
net48/x86 and cached dependencies. Application/test builds reported zero warnings
and errors. All five suites exited 0 and wrote TEST_BODY_COMPLETE:

| Suite | Verified final result |
| --- | --- |
| WorkspaceRuntime | PASS, 88 assertions after modal UI extension (76 in the full five-suite run) |
| WorkspaceIdentity | PASS, 83 assertions |
| GroupingIsolation | PASS, 41 assertions |
| Architecture | PASS, full dispatch/settings/cleanup suite; 100 group cycles GDI +0 |
| GroupLifecycle | PASS, full suite including exact 12-case parking oracle, normal/maximized minimize/restore on two monitors, transfers and session splits |

Font preconditions completed in 4259 ms (Architecture) and 1387 ms
(GroupLifecycle). Earlier diagnostic Architecture precondition took 7363 ms;
its first style alone took 7254 ms. The first cold worker font sample and these
main-thread measurements explain why font readiness cannot be treated as the
five-second dispatch assertion. Original callback deadlines and geometric
assertions remain unchanged. This is a fixture correction, not a product font
optimization. No common cause with the original baseline is established.

The final hosts logged TEST_PROCESS_ERROR_MODE=2; stderr logs are empty. A new
negative test initially failed to compile because of a verbatim-string boundary;
the string syntax was corrected before the final run, without changing product
code or an assertion. Earlier failed runs are retained as diagnostic history,
not overwritten as successes. Final stdout/stderr, result records, file hashes
and review evidence are in the parent `.tools/residual-integration-evidence/`.

New checks cover durable native membership recovery, duplicate/stale stamps,
quarantined legacy fallback, documented builder/editor contracts, manual-binding
restart rejection, explicit slot addition and cross-workspace refusal, empty
named-workspace creation, and profile conflict preflight before earlier slots
can launch. Synthetic injected adapters never execute the configured programs.
Full application Settings navigation and installed application broker behavior were not
exercised; the modal editor/picker extension is verified separately below. Native ChatGPT/Codex desktop adapters, physical profile aliases and
installed-app acceptance remain explicitly outside the demonstrated result.


### Synthetic modal UI extension and final independent review

After the full five-suite pass, WorkspaceRuntime gained direct tests of the actual
modal pickers and target editor. A single Application.Idle callback selects the
synthetic dialog's controls and clicks Save/Preview; there is no polling, sleep,
retry, real input or real application launch. The tests save an explicitly named
empty workspace, choose/preview exactly one window, and reopen/save custom VS Code,
Notepad++ session, Terminal profile and Codex resume targets while changing only
the expected title. These operations preserve the original arguments and editor
mode. WorkspaceRuntime was rerun alone and passed 88 assertions with exit 0,
TEST_BODY_COMPLETE and empty stderr. The other four suites were not redundantly
rerun because only these test cases and documentation changed.

The UI run's application build reported zero warnings/errors. Its test-host build
reported one NU1900 warning because NuGet's vulnerability-advisory service was
unreachable; compilation and execution succeeded using the existing cache. This
is not a successful online vulnerability check and no such result is claimed.
The full five-suite run's builds had zero warnings/errors.

The independent residual-runtime reviewer verified closure of the reservation,
quarantined legacy placement and target-editor findings, plus the new launch
preflight, final exit/cleanup records and file hashes. The synthetic gate is
passed; real application acceptance is not approved by that review. The final
UI-only test addition and its evidence were rechecked without new findings. Native
ChatGPT/Codex desktop interfaces, physical profile aliases, installation-specific
process handoff and full application navigation remain the stated limits.


## Physical profile identity and launch isolation

The current preflight uses `Win32/WorkspaceProfilePath.cs` rather than comparing
profile path spelling. `CreateFileW` opens existing objects with metadata-only
access, read/write/delete sharing and backup semantics; reparse targets are
followed. Normalized `GetFinalPathNameByHandleW` volume-GUID names remove drive,
junction, existing 8.3 and supported extended-path aliases.
`GetFileInformationByHandle` supplies the file index on that local volume.
Directory observations compare the physical object/ancestor ID and remaining
suffix, or the canonical path. Object IDs also retain equivalence when an
existing directory or the ancestor of a missing profile is renamed between
observations. Keys are transient validation data, never saved to the catalog.

For an uncreated profile, the resolver walks upward only after native errors
FILE_NOT_FOUND/PATH_NOT_FOUND and a separate no-follow observation prove the
entry absent. It stops at the nearest existing directory, retaining its object
identity and the validated missing suffix. It creates nothing. A dangling
junction is an existing unresolvable entry, not a missing directory. Access,
sharing and other native errors fail closed. Missing short-name aliases, reserved
DOS names, streams, wildcard/control characters and trailing-dot/space components
are rejected. Ordinary absolute drive paths and canonical local extended/volume
paths are supported; UNC/device and unverifiable network-volume identities are
rejected rather than compared lexically.

The original root-to-leaf implementation failed on an unnecessary intermediate
ancestor with native access-denied error 5 while the requested fixture directory
was readable. Diagnostic phase/stack records identify that walk. The correction
starts with the requested path and only ascends through proven missing entries;
it does not classify access denied as absence. Failed runs are retained in the
parent `.tools/profile-identity-evidence/`.

Every pending slot passes full preflight before the first launch, and every
restart slot passes before any close. Targets are revalidated immediately before
each launch, with a fresh catalog check. No persisted physical-key cache can
outlive a retargeted junction. These are read-only observations, not a filesystem
transaction: concurrent changes between the final check and the native launch
remain the normal check-to-call boundary. Application launch and native HWND
receipt limitations remain distinct from profile identity.

Outside-window preflight reads profile evidence even for a different installation
of an application. Executable volume/file IDs also identify directory aliases and
hardlinks. Another Chrome installation, or Code/Code Insiders, remains a potential
singleton when its profile is implicit or unobservable; a different binary ID is
not proof of an independent context. Empty/null process command lines stay
unverifiable instead of being interpreted as the test/current process's command
line. This metadata can block a launch but never grants window ownership.

Only documented `--user-data-dir value` and `--user-data-dir=value` forms are
accepted. Case or single-dash/slash variants of that switch name are rejected,
including variants combined with a canonical flag, so an unrecognized override
cannot bypass profile validation. No undocumented CLI syntax is assumed valid.

Windows Terminal documents that `--window new` always creates a new window and
that `--title` combined with `--suppressApplicationTitle` keeps a tab title from
being replaced by the hosted application. WindowTabs adds an unguessable title
only at dispatch, then accepts only a window absent from the pre-launch baseline
whose title is still exact and whose executable has Microsoft's Windows Terminal
metadata. This supports automatic open/restart for Terminal and Codex CLI targets,
including older exact builder targets saved with `requiresConfirmation: true`.
It does not weaken ordinary grouping or manual binding.

Codex desktop documents `codex://threads/<thread-id>` and `Ctrl+Alt+L` for copying
the current chat deep link. The adapter persists the canonical thread UUID and
uses the registered protocol rather than parsing private session files. Because
the protocol has no documented new-window/window-target parameter, an existing
Codex-family window blocks open before any launch. A restart is permitted only
when every relevant Codex window is already owned by the workspace being closed;
after normal closure the same preflight must pass again. Native ChatGPT desktop
remains outside this contract.

### Terminal and Codex CLI receipt verification, 2026-11-24

The focused hidden-desktop contract run passed WorkspaceCompanion with **124
assertions**. It covers the official argument shape, runtime upgrade of older
exact targets, receipt-title injection, baseline exclusion, wrong-title
rejection, fully qualified Codex paths and Microsoft image metadata. The final integrated WorkspaceRuntime run
passed **359 assertions**, including the actual model launch/resolve/claim path,
official Codex thread deep-link parsing, singleton reuse preflight and multi-thread
partial-launch rejection, and exact SlotId ownership. Both runs emitted
`TEST_BODY_COMPLETE`; no real
Terminal, Codex, WindowTabs or other application was launched or closed.

Native contracts used:

- [CreateFileW](https://learn.microsoft.com/en-us/windows/win32/api/fileapi/nf-fileapi-createfilew).
- [GetFinalPathNameByHandleW](https://learn.microsoft.com/en-us/windows/win32/api/fileapi/nf-fileapi-getfinalpathnamebyhandlew).
- [GetFileInformationByHandle](https://learn.microsoft.com/en-us/windows/win32/api/fileapi/nf-fileapi-getfileinformationbyhandle).


### Physical-profile verification and independent review, 2026-11-18

WorkspaceRuntime passed **127 assertions**, exit 0, no timeout,
TEST_BODY_COMPLETE and empty stderr on the hidden desktop, using the existing
SDK/cache. The native/application build had zero warnings/errors. The test host
had zero errors and one NU1900 warning because the NuGet advisory service was
unreachable; this is not a successful online vulnerability audit.

The new fixtures verify real directory junctions, existing 8.3 aliases (the run
logged PROFILE_8DOT3_VERIFIED), volume GUID/extended aliases, object/ancestor
renames, missing profiles without creation, distinct siblings, file-as-directory,
dangling junctions, invalid suffixes/namespaces, executable directory aliases,
copied executable-file fixtures (never executed) and ambiguous switch variants. The real model rejects both
a foreign catalog profile alias and the synthetic independent Codex4 profile
alias before any slot launches. A/B observations are explicitly distinct in that
outside-window test so another ambiguous fixture cannot produce a false pass.
No separate direct-profile ACL-denial fixture was fabricated; native error 5 was
observed and retained in the failed traversal diagnostics, and its fail-closed
classification was not weakened.

Identity, GroupingIsolation, Architecture and GroupLifecycle were not rerun:
their existing passing evidence remains in `.tools/residual-integration-evidence`;
this change is covered by the affected Runtime suite. PR-01 identity/migration,
native placement getter and DPI/parking corrections remain separate.

The independent physical-profile reviewer confirmed closure of the implicit
profile/other-installation finding and switch-override finding and checked the
127-assertion result, completion marker, empty stderr and actual 8.3 coverage.
No substantial finding remained in the reviewed scope. Review and source hashes
are in `.tools/profile-identity-evidence`. Filesystem observations remain subject
to the documented final-check/native-call race. Unsupported remote/backend
identities fail closed. No real application or WindowTabs was launched, no user
application was closed, and no commit/push/remote write was performed.


## Assisted installed-application acceptance preparation

The reviewed preparation/support is documented in [workspace-acceptance.md](workspace-acceptance.md).
It stages a single-use, hash-bound companion cycle for the installed Code,
Notepad++ and Chrome, with fresh local data and explicit operator checkpoints.
That historical package does not cover native chats or Terminal. Later evidence
separately accepts installed Terminal/Codex CLI, and the Codex desktop deep-link
adapter has its conditional synthetic contract described above; native ChatGPT
and multi-window Codex targeting remain blocked.
Real execution requires separate user approval.
The helper is compiled only and normal Run-Tests never executes it. Runtime's
new boundary tests use only synthetic fixtures; preparation outputs and final
verification are retained in the parent `.tools/acceptance-evidence` directory.

The first authorized companion attempt stopped before any application launch:
its test-only slot builder omitted zorder. The helper and WorkspaceRuntime now
share the complete initial catalog round trip with per-group zorder indices.
The consumed plan and failed-attempt evidence remain intact. Replacement-plan
preparation and synthetic regression evidence are in
`.tools/acceptance-host-fix-evidence`; no new real acceptance is implied.

The next authorized attempt reached helper initialization but used the tool's
hidden desktop, so no operator scenario ran. Test support now checks the actual
input/thread desktop before host launch and again before plan consumption, and
separates preliminary data review from post-launch content review. The new proposal,
manual Windows PowerShell commands and synthetic evidence are in
`.tools/interactive-acceptance-evidence`. No real applications were started during
this correction, and both previous consumed plans remain historical evidence.

## Profile preflight and cross-architecture process context

The final synthetic run with the prepared-plan validation completed 271
assertions within the unchanged
120-second limit. The earlier timeout was traced to repeated process enumeration
during the slot/candidate matrix plus incomplete late fixture slots. The final
run used the validated ownership snapshot described above, initialized the
fixture fields through the same serialization contract, verified both process
architecture directions and emitted `TEST_BODY_COMPLETE`.

The native test entry point catches fixture and cleanup exceptions, writes them
to redirected stderr and returns a nonzero exit code. A failing hidden-desktop
fixture therefore cannot delegate an unhandled managed exception to Windows'
interactive application-error dialog.

The installed-app Seed stopped before any launch because an outsider's process
context was unavailable. Its HWND was not recorded; attributing that old failure
to a particular application or to the sentinels remains unverified.

Preflight now determines physical image identity and known application-family
relevance before reading context. File-version metadata may identify a renamed
family member; metadata never authorizes ignoring a process. A different image
with unreadable context remains unknown and blocks. Readable contexts from other
images still undergo explicit profile-collision checks. Related instances with
implicit/unverifiable profiles continue to block, as do physical alias collisions.
No OS allowlist or automatic acquisition was added.

`ProcessCommandLine.ReadObserved` pins a live process handle and its creation
time. It first reads `ProcessCommandLineInformation` from that handle; the
returned command line is in caller-owned memory and is verified in both x86 to
x64 and x64 to x86 fixture directions. A same-architecture PEB read remains the
next fallback. Only an unavailable native read reaches one local PID-filtered
`Win32_Process` query through the existing .NET Framework System.Management
assembly. PID, creation time and original handle liveness must agree before a
result is accepted. WMI microsecond precision is compared by exact truncation
of the native timestamp to that precision, not a time tolerance.

For an implicit VS Code or Chrome peer, preflight also reads an allowlist of six
environment values from the same process identity: `VSCODE_DEV`,
`VSCODE_PORTABLE`, `VSCODE_APPDATA`, `APPDATA`, `USERPROFILE` and
`LOCALAPPDATA`. It never returns or logs the
complete environment. The effective profile follows VS Code's installed
resolution order: portable `user-data`, app-data override plus the product data
folder, then the normal roaming product folder. The resolved directory is
compared by physical filesystem identity with the requested profile. Missing,
relative, unreadable, changed or aliased/shared evidence remains blocking.
On Windows, an implicit peer whose binary product is exactly `Google Chrome` is
resolved to Chromium's documented channel-specific directory under
`LOCALAPPDATA` (stable, Beta, Dev, Canary or Chrome for Testing). Both the
verified product branding and the known executable layout must identify the
channel; Chromium builds, renamed products and custom layouts without an
explicit `--user-data-dir` remain blocked. Chrome's `UserDataDir` policy
overrides both the default and the command
line, so any configured or unreadable policy keeps automatic isolation blocked.
Otherwise the existing Chrome and requested C profiles are compared by physical
directory identity, allowing Chrome to remain open only when the directories are
provably distinct. See Chromium's [user-data directory](https://chromium.googlesource.com/chromium/src/+/HEAD/docs/user_data_dir.md)
and [UserDataDir policy](https://chromium.googlesource.com/chromium/src/+/c6ef8c291d114bdc74177565fc66a4ab110e9cef/components/policy/resources/policy_templates.json).
Chrome may transfer a requested window from the short-lived process returned by
`Process.Start` to another process in the same new profile. Its in-memory
receipt admits a different PID only when the window was absent from the
pre-launch baseline, its process was created no earlier than the launch, and
executable, exact title and physical profile identity all match the approved
slot. The receipt is never persisted and cannot claim an existing Chrome
window.
A candidate HWND that is already gone, or whose native process lookup returns
zero during enumeration, is excluded before profile comparison because it no
longer identifies a live window. Exceptions from a still-live identity read
remain blocking; the rule does not ignore a different or unknown executable.
Executable-family metadata accepts the actual product names `Google Chrome`,
`Visual Studio Code` and `Visual Studio Code - Insiders`. `OriginalFilename`
alone is not a family receipt: Chromium-based applications such as the packaged
ChatGPT/Codex client can report `chrome.exe` while using a different product and
storage identity. A real `chrome.exe`, another Chrome installation, a renamed
binary whose product is Google Chrome, and any physical executable alias remain
inside the Chrome profile preflight.
`VSCODE_DEV` also remains blocking because it changes the product data-folder
contract to a development name. Node treats whitespace-only environment values
as present; preflight therefore blocks those values as development overrides or
unverifiable relative paths rather than falling through to another profile.

The provider has a 2-second result deadline, no retries and at most one outstanding
background query per process. A timed-out query is not forcibly interrupted;
additional provider requests fail closed while it remains outstanding. This is
not a nonblocking UI guarantee: the caller may wait for that deadline and repeated
successful reads/preflights can accumulate on the main thread. Provider denial,
missing data, unavailable service or identity changes remain blocking conditions.

Workspace preflight independently observes HWND/PID/start/generation before and
after reading context, and rechecks the executable file identity. Diagnostics
contain HWND, PID, relation, reader status and a stable reason; they omit full
command lines, titles, document names and profile paths. No launch occurs before
the complete slot preflight succeeds.

Regression fixtures keep the x86 test host and use a console-only x64 peer with
redirected pipes and no window. The x64 peer must bind the x86 host through the
native information-class reader; a WMI result does not satisfy that assertion.
The host then verifies the x64 peer with limited query rights. EOF ends the peer
normally. Pure cases cover creation/PID mismatches and missing commands;
they do not simulate a real PID reuse or an actual provider outage. Other cases
cover unrelated/related unreadable contexts, readable unrelated context, explicit
profile collisions, renamed metadata and zero launches on partial preflight failure.
The production grouping/restore heuristics, per-slot receipts and legacy/session
boundaries remain unchanged. Real installed-app acceptance is still pending.

Implementation references: [NtQueryInformationProcess](https://learn.microsoft.com/en-us/windows/win32/api/winternl/nf-winternl-ntqueryinformationprocess),
[Win32_Process](https://learn.microsoft.com/en-us/windows/win32/cimwin32prov/win32-process)
and [GetProcessTimes](https://learn.microsoft.com/en-us/windows/win32/api/processthreadsapi/nf-processthreadsapi-getprocesstimes).

## Process-image observation with limited rights

The next installed-app preflight identified HWND 0x60DE2/PID 12716 but failed
before reading its context. Read-only diagnostics resolved the image as Windows
System32/ApplicationFrameHost.exe with QueryFullProcessImageName and limited
query rights. The old diagnostic did not distinguish a failed legacy PSAPI read
from its device-to-drive conversion or a subsequent physical-file lookup. It is
not evidence that this process is always inaccessible or should be excluded.
The cycle exited INCOMPLETE without launching companion apps and remains consumed.

Pid.processImage now obtains a Unicode Win32 image path and creation identity
using only PROCESS_QUERY_LIMITED_INFORMATION, with process-time checks around
the query. Pid.processPath preserves that reported Win32 path for existing callers;
the legacy canQueryProcess/admission predicate is unchanged. Failed reads still
return an unavailable observation, never a guessed path.

Image and LookupPath are separate. A WOW64 reader reopening an observed physical
Windows/System32 image uses the dedicated Sysnative access path, regardless of the
target executable's architecture. SysWOW64 and component-prefix lookalikes are
unchanged. This applies only to kernel-reported process images, not configured
launch paths or the generic filesystem resolver. Preflight, family metadata,
display metadata and explicit acceptance binding use the appropriate physical
lookup. Preflight also binds the image creation identity to the HWND observation.

The synthetic x64 peer can temporarily deny PROCESS_QUERY_INFORMATION to its own
user SID while retaining limited-query access. The x86 test host must observe the
old canQueryProcess predicate as false and still verify the peer's actual image
and creation identity. The peer restores its original DACL and exits normally on
pipe EOF; no application, parent-process or filesystem ACL is changed. Another
read-only check compares native System32/kernel32.dll file identity from x64 with
the WOW64 image lookup from x86, while proving configured System32 still resolves
through its normal SysWOW64 view. No thread-global redirection switch is used.

API contract: [QueryFullProcessImageNameW](https://learn.microsoft.com/en-us/windows/win32/api/winbase/nf-winbase-queryfullprocessimagenamew).

### Outside windows with an unavailable command line

#### Decision for a related, unclaimed process with an implicit profile

For the d35fa5fd incident, metadata later linked the observed Codex process to
one physical profile distinct from C. That observation leaves open the case
where the same process also uses C. Electron's main process can create another
persistent session from an absolute path. Restart Manager reports current users
of registered resources; it does not enumerate every session directory used by
a process. Chromium acquires its singleton lock for a specific user-data root.
Releasing a probe lock before Chrome acquires its own leaves a race.

| Observation before dispatch | Decision for the implicit candidate |
| --- | --- |
| Verified use of a profile physically distinct from C | Other directories remain unknown. Keep the launch blocked. |
| Verified use of C, including a junction to C | Positive conflict. Keep the launch blocked. |
| Process creation or window identity changed | Discard the previous observation. It cannot authorize dispatch. |
| No reported user of one lockfile, empty C, or incomplete evidence | No exclusive claim on C. Keep the launch blocked. |

For Chrome and generic Electron applications, an automatic positive decision needs an adapter or OS mechanism that guarantees
exclusive use of the **physical target root** through acquisition by the intended
new instance, including detection of handoff to an existing process. No such
contract was identified in the interfaces used here. A receipt obtained after
launch cannot undo an earlier handoff. The existing explicit-profile and receipt
paths have narrower contracts; this decision adds no rule for implicit profiles.

VS Code documents `--user-data-dir` for distinct instances, but its runtime
resolves `VSCODE_PORTABLE` and `VSCODE_APPDATA` before that switch. These values
do not appear in a peer's command line. WindowTabs rejects either override in
its own launch environment. An existing related VS Code process with an implicit
profile remains blocked because its environment is not attested. Google Chrome
can proceed only under the narrower process-bound proof above: exact branding,
known installed channel, observable `LOCALAPPDATA`, no `UserDataDir` policy and
physical inequality with the requested profile. Every incomplete case remains
blocked.

Sources: [Electron session.fromPath](https://www.electronjs.org/docs/latest/api/session#sessionfrompathpath-options),
[Windows Restart Manager](https://learn.microsoft.com/en-us/windows/win32/api/restartmanager/nf-restartmanager-rmgetlist),
[Chromium's Windows singleton](https://github.com/chromium/chromium/blob/main/chrome/browser/process_singleton_win.cc), and
[VS Code command-line isolation](https://code.visualstudio.com/docs/configure/command-line#_advanced-cli-options), and
[VS Code user-data resolution](https://github.com/microsoft/vscode/blob/main/src/vs/platform/environment/node/userDataPath.ts).

#### Chrome launch modes

The Chrome adapter already requests a new window at the slot URL with a
persistent `--user-data-dir`. On Windows Chromium looks up the running
instance for that root and can forward the launch request. A new window is
therefore insufficient evidence of a newly owned process. ChromeDriver's
default temporary root avoids reusing the saved root by creating a new
profile for each session. Configuring ChromeDriver to use the saved root
restores the original contention question. Neither mode supplies the
persistent no-forward contract required for an ambiguous C launch.
See [Chromium user data directories](https://chromium.googlesource.com/chromium/src/+/HEAD/docs/user_data_dir.md)
and [ChromeDriver profile capabilities](https://developer.chrome.com/docs/chromedriver/capabilities).

#### Evidence retained for previously admitted windows

During a named launch the runtime records the physical executable and isolated
profile directory before dispatch. Admission can attach this evidence to the
live slot claim only after the launch receipt, observed window and process,
executable and independently read explicit profile agree. The directory must
already exist at launch and still identify the same filesystem object at admission.

If the Windows provider later returns an empty command line for that same live
window, preflight can compare its previously verified profile with the requested
one. It checks the current claim, executable identity and current directory object
before using the evidence. A shared profile still blocks, including aliases.
Fresh readable arguments take precedence. Manual assignments and recovery from
disk alone provide no launch evidence. The in-memory registry shares the proof
between UI and shortcut models and discards it when the claim is removed.

Cycle 57285cf8 stopped before dispatch on an outside candidate for which the
provider returned no command line. Its log supplies no verified isolated-profile
receipt. The rule above gives no exemption to that process by name or PID.

For an **unclaimed** window with a physically different image outside the target
family, there is a second source when WMI verifies the process birth but returns
an empty command. The runtime queries the live process for its command line with
limited query and synchronization rights. It accepts only an exact, ordinal match
to the observed image alone, quoted or unquoted (unquoted paths must have no
spaces or tabs). This supplies the same profile evidence as a readable single
executable argument. The candidate HWND, process birth and physical image are
rechecked. The fallback never assigns a window. It neither exports the command
line nor retains it as a receipt. Extra arguments, a changed process, malformed
data, access denial or an unavailable information class cannot grant an exemption.

The optional native information class is `ProcessCommandLineInformation` (60).
The entry point is resolved at runtime and the returned counted string is checked
against the caller's buffer. Windows can change this internal interface. See
[Microsoft's API notes](https://learn.microsoft.com/en-us/windows/win32/api/winternl/nf-winternl-ntqueryinformationprocess)
and the [process information class declarations](https://github.com/winsiderss/systeminformer/blob/master/phnt/include/ntpsapi.h).

## Editing and creating saved workspace groups

The settings UI now distinguishes two operations that previously shared an
ambiguous **Edit groups** label:

- **Edit current desktop groups** opens the existing live group editor. It is
  used to arrange windows before saving a new workspace.
- **Edit selected workspace groups** opens the persisted definition selected in
  the workspace tree. It lists the saved groups and stable slots, including
  closed slots, and never reconstructs its rows from the current desktop.

Moving a saved slot keeps its `SlotId` and raw JSON. Existing groups keep their
`GroupId` and unknown fields. Slot order is persisted as the restore order. A
split is remapped by stable slot identity when its panes remain in the group; if
fewer than two panes remain, the invalid split is removed. Saving this editor
does not rearrange live windows; the new definition takes effect on restore.

**Save group as workspace** in App rules converts the selected rule target from
its currently open, complete tab groups. A live group is eligible only when
every one of its windows resolves to that rule target and none is already owned
or unresolved. This prevents a mixed tab group from silently saving unrelated
windows. The resulting workspace capture uses the normal capture path, so
placements, tabs, split data and specific launch targets follow the same rules
as **Save workspace**. If no complete matching group is open, no workspace is
created and the UI explains what must be opened or separated first.
