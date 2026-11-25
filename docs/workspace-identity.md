# Named workspace identity and persistence

The original PR-01 adds document identity and storage contracts. That patch does not change automatic grouping,
window matching, named restore, application launch or native window placement. In particular,
that patch's pure binding registry does not itself provide runtime isolation. The separate
[runtime integration](workspace-runtime.md) now connects identities to live ownership and
explicit lifecycle operations; see its verified results and remaining real-app limits.

## Document format

Named catalogs use `workspaceSchemaVersion: 4`. Each workspace has a nonempty GUID
`workspaceId`, each group a `groupId`, and each saved window slot a `slotId`. IDs are unique
per kind across the catalog, compared as GUIDs and written in canonical `D` format.
Titles and executable paths are not IDs. Rename and reorder keep IDs; independent copies
regenerate the tree's IDs and split references. Import validation rejects collisions before
replacing current settings, rather than silently changing imported identities.

A slot is a desired window, not a currently open HWND. No inventory is consulted when
serializing definitions, so closing an application does not remove its saved slot. Deleting a
slot explicitly still removes it and updates or drops the saved split as appropriate.

Split panes carry `slotId` and the legacy `window` index. Both must agree when read. On a
document reorder the slot reference is authoritative and the index is recomputed; unknown
pane metadata stays with its slot. Invalid or duplicate indices are rejected during migration.

Empty legacy groups keep their identities and raw data even though the editor does not show
them. An absent legacy `windows` array projects to an empty list without being materialized.
The automatic session remains a separate v3 snapshot, with no newly allocated named IDs.
Named saves preserve the latest session subtree; this does not change session capture policy.

## Migration and unknown fields

The Settings-owned catalog shares one tentative migration across model readers. Reading
does not write settings. An explicit named edit saves the candidate; missing v1-v3 IDs are
allocated once, while malformed, empty or duplicate IDs block catalog writes. A v4 node
missing an ID is invalid, and a future schema remains protected from named writes.

Raw JSON templates and decoded baselines preserve untouched fields and absent defaults.
Edits patch only changed known values. Nested object metadata is retained; pane arrays are
matched by SlotId rather than by position. This is semantic preservation, not a promise of
identical whitespace or property order. The dedicated pre-v4 backup retains original text.

Strict duplicate-property validation happens before migration and settings import. The
legacy JSON parser remains permissive elsewhere. An ambiguous existing settings document
also blocks unrelated rewrites: serializing that document would otherwise erase duplicate
properties before workspace validation could inspect them. Repair that source explicitly.

## Ownership and durability

`WorkspaceBindings` is a native-free registry over a fixed catalog revision and known slot
references. Claiming is idempotent, rejects stale revisions and unknown slots, and permits at
most one observed window per slot and one claim per HWND. A stale release cannot remove a
newer observation. Callers must serialize registry access; no cross-thread/native executor
or implicit transfer is supplied in this PR.

Catalog APIs require the Settings owner thread and reject access from other threads. Getting
the catalog through a dispatched Settings wrapper does not dispatch subsequent object calls.

Save tickets distinguish Pending, Committed, Superseded and Failed. Only an acknowledgement
of the text actually written can commit a matching catalog revision. An unrelated coalesced
write can confirm that same revision; a newer named edit supersedes the previous request.
Failed writes keep candidate IDs for retry. A failed flush prevents cache reload from
discarding that candidate. Import/reload of a different catalog invalidates it.

The existing atomic temporary-file/replace writer remains in use. The first v4 commit creates
a separate, non-overwriting pre-migration backup; failure to create it blocks the commit.
Settings export requires a successful flush so it cannot export unconfirmed candidate IDs.
There is no automatic downgrade, recovery of unsaved application buffers, or multiwriter
transaction guarantee for external processes editing the same settings file.

## Implementation and verification

- `WtProgram/Shared/WorkspaceIdentity.fs`: typed IDs and the binding registry.
- `WtProgram/Shared/WorkspaceDocument.fs`: validation, migration, patching and independent copy.
- `WtProgram/Shared/WorkspaceCatalogStore.fs`: shared candidates, revisions and save tickets.
- `WtProgram/Shared/JsonDom.fs`: opt-in duplicate-property rejection.
- `WtProgram/Shared/Services.fs`: optional catalog access and dispatched flush.
- `WtProgram/Settings.fs`, `SettingsFileStore.fs`: raw snapshots, backup and write acknowledgement.
- `WtProgram/Workspace/WorkspaceData.fs`, `WorkspaceModel.fs`: v4 projection and lossless models.
- `WtProgram/ManagerViewService/Views/DiagnosticsView.fs`: import validation and export flush gate.
- `WtProgram/WtProgram.fsproj`: compile order.
- `tests/WorkspaceIdentity.fsx`, `tests/Run-Tests.ps1`, `.github/workflows/build.yml`: regression coverage.

The relevant hidden-desktop run is:

```powershell
./tests/Run-Tests.ps1 -Suites WorkspaceIdentity,GroupingIsolation,Reliability,Architecture
```

The local run passed all four suites, including 83 identity/persistence assertions and the
41 PR-00 characterization assertions. GroupLifecycle was also attempted, but fails at
`Preparing the minimize destination moved the window` before its workspace tests. The same
failure was reproduced against the unmodified baseline `a89c2b99064ffe83fc18e76350b2e7abe2e4b5c2`
on this host. At that point the native regression was unresolved. Subsequent separate native/fixture
patches are documented in `minimize-anchor.md`, `group-lifecycle-dpi-fixture.md` and
`group-lifecycle-parking-oracle.md`; current integration results are in `workspace-runtime.md`.
No desktop E2E, live application restore, or production restart was performed.
