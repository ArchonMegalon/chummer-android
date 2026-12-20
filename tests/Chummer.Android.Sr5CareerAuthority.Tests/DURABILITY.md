# Normal SR5 advancement disk fence

This regression mode links the real Active Skill, Attribute and Knowledge normal advancement review pages, their
live checkpoint authorities, journals, coordinators and shared mutation owner.
It reuses the settlement suite's Android SharedPreferences failure model.
MAUI Apply updates memory only; Commit can block or fail after changing memory.
The product uses `Sr5DurablePreferences` and the existing preference keys.

Build this existing lightweight host with `-p:DurabilityModel=true`, providing
`ChummerCoreRoot` and `ChummerPresentationRoot` as usual. Run each case in a fresh
process because production uncertainty deliberately has no reset escape hatch:

```sh
dotnet run --project tests/Chummer.Android.Sr5CareerAuthority.Tests \
  -p:DurabilityModel=true -- attribute blocked /tmp/attribute-blocked.json
# Use the same path for a separate fresh-process recovery check:
dotnet run --project tests/Chummer.Android.Sr5CareerAuthority.Tests \
  -p:DurabilityModel=true -- attribute reopen /tmp/attribute-blocked.json
```

Use a new empty file path for every other case. Both `attribute` and `skill`
support `journal-fence`, `blocked`, `owner-false`, `checkpoint-false`,
`checkpoint-throw`, `storage-unavailable`, `depart`, `switch-owner`,
`switch-workspace`, `switch-revision`, `not-applied`, `owner-remove-false`,
`review-remove` and `review-remove-false`. Attribute also supports `legacy`.
Without arguments the existing active-skill authority suite still runs, including
its saved-expense XML negative checks in the lightweight composition.

The confirmation checks click the actual one-shot button and verify the exact
request and both disk journals at the presenter mutation boundary. A pumped
managed synchronization context verifies an input event and posted callback can
run while Commit is blocked. Modeled departure suppresses presentation but
preserves the already confirmed dispatch if its original selection remains
current. Failed persistence and changed owner/workspace/revision send nothing;
unknown outcomes retain ownership and cannot be replayed. A separate process
reads the persisted model to check recovery without redispatch.

`journal-fence` first models the OS finishing a previous review save. This makes
an original-source negative control expose the later Applying fence even when
that earlier review was already durable. Original page controls separately
expose synchronous Commit on the UI thread.

These are managed models, not Android device, crash/fsync, native keyboard,
navigation, save/reopen or physical-phone performance evidence. The exact
Android API 36 / MAUI Essentials reference compile is a separate compile check.
Native acceptance still needs the controller's existing candidate/device route.

Active Skill, Knowledge and Skill Group fixtures now supply a typed simulated
account matching the displayed, session and persistence owner. Journal admission
also requires an explicitly available lease, the same workspace, and no busy,
error or conflict state. The lease is limited to its acquiring thread and ends
on disposal. This is a managed host seam, not Android credential or Core save
evidence; historical saved-expense verification still grants no authority.
New Active Skill and Knowledge reviews carry their account binding; legacy
fixtures keep their original unbound bytes.

`skill`, `knowledge` and `group` support `switch-account` and
`review-remove-stale-account`. Skill Group also supports `review-remove-no-lease`.
The denied deletion cases require unchanged journal bytes, no storage writes
and no mutation dispatch. Active Skill and Knowledge use journal lease admission
for superseded discard rather than ordinary current-review deletion.

The standalone compositions were stale before this correction: attribute lacked
current shared-model Core inputs and account-scope state signatures; active-skill
lacked current MAUI imports/theme/navigation/appearance seams. The source checks
also still expected an old direct chooser method and initialization call. Their
updates retain exact typed navigation, recovery ordering and all existing
behavioral assertions. Only the named advancement domains are qualified by this managed model.

Knowledge uses the same host with `knowledge` as the feature argument. It covers
all common cases above plus `applied`, `depart-applied`, `switch-account`,
`reopen-applied`, `reopen-resolved`, `scope-prepare-owner`,
`scope-prepare-revision`, `scope-resolve-owner`, `scope-resolve-account`,
`scope-resolve-session`, `scope-resolve-conflict`, `scope-resolve-revision`,
`scope-legacy-corrupt`, `scope-legacy-conflict` and `scope-legacy-foreign`.
`legacy` followed by `reopen` uses the same file to verify the original key.
`applied` followed by `reopen-applied` and `owner-remove-false` followed by
`reopen-resolved` verify fresh live-authority reconciliation without dispatch.

Knowledge checks use its actual review button, live checkpoint authority,
CAS journal, coordinator, shared mutation owner and unchanged draft model.
The successful case advances the host binding from revision 41 to 42 and returns
an exact receipt created by the real Core rules. Owner, account/session context,
workspace and revision changes are observable by the live authority; no
always-true authority is used in this page model. The delayed projection cases
verify owner checks after an await in both prepare and recovery.

The host session/coordinator, Presentation records and mutation/save boundary are
managed stand-ins. The learning intent/choice type signatures are copied from
the frozen Application source because the selected standalone host does not
reference Application. These cases do not qualify learning, source resolution,
real RunnerSessionCoordinator transitions or native/Core XML persistence.
The separate Knowledge authority suite retains its nine existing cases; its
stale type signatures and missing shared-model Core inputs are updated for the
current source. The navigation source check now follows the actual typed
PrepareKnowledgeSkillWizardAsync route.

Skill Group and Specialization use the same managed mode. `group` supports
`journal-fence`, `blocked`, `depart`, `switch-owner`, `switch-workspace`,
`switch-revision`, `owner-false`, `checkpoint-false`, `checkpoint-throw`,
`storage-unavailable`, `review-remove`, `review-remove-false`, `legacy-load` and
`reopen`. `specialization` supports `blocked`, `depart`, `switch-owner`,
`switch-workspace`, `switch-revision`, `switch-local-owner`, `stale-lease`,
`owner-false`, `checkpoint-false`, `checkpoint-throw`, `legacy-load`,
`legacy-write`, `legacy-write-false`, `legacy-remove`, `legacy-remove-false` and
`reopen`. Each case needs its own process and new path, except `reopen`, which
uses the preceding `blocked` case's saved file.

These cases link the normal group chooser/review and specialization
load/preview/confirmation pages, real coordinators, live group checkpoint
authority, both legacy preference backends, the v2 specialization journal and
the shared mutation owner. The specialization service and native owner host
are explicit test seams; the actual Core quote and command-integrity code are
used. Assertions at dispatch are retained outside the service callback, so
production's unknown-outcome exception handling cannot swallow a test failure.

The production specialization v2 journal retains its existing file format and
file backend. For deterministic delay/failure injection, the managed test
supplies the existing preference backend to the same journal. This verifies
publication-before-dispatch and custody handling, not Android file fsync. Both
legacy keys are exercised unchanged, including first appearance with saved
legacy data. A blocked disk read/commit must leave the modeled UI pump free;
an old appearance cannot display a completed confirmation. Owner, workspace,
revision and live-lease changes cannot dispatch. Closing the page with the
original runner still selected permits exactly one previously confirmed
operation. Restart only looks up the original operation and never resubmits it.
