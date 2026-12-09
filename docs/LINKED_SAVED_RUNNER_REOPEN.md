# Linked saved runner recovery after restart

Base: `ed94d71` (toolbar delayed sync from `e8e24b06`). This change belongs to the
Android normal reopen path; it does not change the condition UI, Save hot path,
Core rules or the large amended-return transport fixture.

## Observed baseline

The existing automatic saved-runner test entry was extended with child processes.
One process imported a small synthetic SR5 runner, established the production
owner-bound roaming base, edited the runner and used the normal toolbar Save
while the synthetic transport was offline before dispatch. The process exited.
A separate process created a new account accessor, presenter, coordinator,
roaming adapter and `FileWorkspaceStore`, validated the original synthetic
account and opened the saved roster row through `SwitchWorkspaceAsync`.

At the unchanged base, Save retained revision 2 with no upload-pending record;
normal online reopen retained identical local bytes and made zero publications.
A second unmodified fresh-process reopen also made zero publications. The
existing presenter's load/switch and Android inbound roaming did not initiate
outbound recovery. This was an exercised failure to sync, not merely an inference
from the absence of a pending file.

## Changed behavior

Normal Runners selection (`SwitchWorkspaceAsync`) and selected-runner startup
restoration now offer one bounded background sync after successful activation.
The existing queue, lifetime/display fences and saved-runner transfer admission
are reused. Opening does not wait for export or HTTP and does not save again.

Eligibility comes from the existing owner-bound common base plus the durable
Core checkpoint. A clean saved revision newer than that base remains eligible
without a new journal or another edit. A clean imported runner with no base and
an unchanged linked runner do not enter the network path. Full export, frozen
rule environment, local incarnation/slot, current grant, revision and remote CAS
checks remain in the existing roaming service. The eligibility hint does not
replace those checks or confer authority.

An existing original upload always takes lookup-only recovery on reopen. A
known-unsent prepared operation is left for the explicit Sync saved runner
command; opening cannot dispatch it. A proven original is retired only after its
receipt, current remote base and unchanged local slot have been joined. If newer
local edits exist, they remain local during this check and can be sent by Sync
saved runner without another Save. Unresolved originals remain pending.

Offline and conflict results use the existing saved-runner feedback. Recovery
copy in English, German and Spanish points to Sync saved runner instead of
asking the user to Save again. Restoring connectivity after an offline open can
use that existing action; there is no connectivity polling or retry timer.

## Focused verification and limits

The existing `--automatic-saved-runner-sync <Core-content-root>` entry runs the
same-session cases and the new fresh-process cases. The new cases use the normal
metadata roster and native coordinator selection, the production Core file store,
real account/grant/signature code, roaming adapter and original publication
journal. The synthetic server persists each original's receipt across processes
and rejects duplicate publication. Assertions compare complete cold local
snapshots and the exported continuation digest, and check original remote CAS.

New cases cover offline Save/restart/online reopen exactly once, offline reopen
followed by explicit sync, unchanged reopen, unlinked import, changed account,
confirmed and unresolved lost responses, newer saved edits after an uncertain
original, coalescing two offline saves and a newer Save during blocked reopen, remote conflict, cancellation, runner
switch, concurrent local edit and account change/ABA during the background read.
The blocked-read cases require the normal opening call to return within five
seconds while sync remains blocked.

Simulation boundaries: the synthetic account transport supplies account/server
responses; it is not a real service account or a Hub integration test. The seed
models an already imported exact Windows copy through the production common-base
adoption hook. It does not execute Windows, the private receipt-bearing frozen
amend import, amendment calculations or a native Android process/emulator. The
unchanged production rule-environment export/recovery path is retained, but this
small continuation fixture does not independently qualify frozen-amend bytes.
The existing large exact-source amended-return fixture belongs to the separate
worker and was not repeated here.

Validation uses the existing managed `net10.0` native compile/interaction harness
with the retained package/runtime assemblies. No Android APK/AAB compiler,
emulator, Docker, real service, signer or Play operation is part of this check.
Exact commands, outputs and result counts are retained in the packet's `verify`
directory and `RESULT.json`; those local harness projects are not product changes.

Final result for this packet: the managed build completed with zero errors
(43 existing warnings in the final incremental build). The complete automatic
saved-runner entry exited 0: all 11 existing toolbar cases, its admission checks
and 16 fresh-process cases passed. Resource XML/key checks and `git diff --check`
also passed. No APK/AAB was built, signed or uploaded.
