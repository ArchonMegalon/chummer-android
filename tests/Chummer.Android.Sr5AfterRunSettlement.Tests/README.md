# Settlement checkpoint tests

`AfterRunAuthorityHarness.cs` is shared by two deliberately distinct executables:

- The original standalone `Chummer.Android.Sr5AfterRunSettlement.Tests` compiles
  selected Android sources and host compatibility stubs against the production
  Core application/contracts. It references `ChummerCoreRoot` by default; set
  `ChummerCoreReferenceDirectory` to an existing matching Core assembly directory
  for offline verification without restoring private feeds. This does not verify
  Android packaging or the complete native application assembly.
- `Chummer.Android.Native.InteractionTests` now also executes the same cases
  against the actual `Native.CompileCheck` assembly and its actual Core package
  dependencies. The standalone `AuthorityCompileStubs.cs` is **not included** in
  that executable. Assembly-identity assertions reject source substitution.

The eighteen settlement cases use the actual Core quote/plan/receipt algorithms.
They substitute the presenter and checkpoint/owner storage with explicit memory
and fault adapters; no real workspace transaction, Android Preferences process
durability, rendered page, phone lifecycle or Play qualification is claimed.

Manual/guided composition includes the production guided-intake source and uses
the real owner stamp and workspace/reward contracts. Synthetic saved rewards are
prepared with Core's preview/build algorithms and checked by its receipt-ledger
integrity rules. They retain their genuine receipt digests and canonical runner
identity. Guided cases reject changed owners, saved contexts, identities, awards,
duplicate/tampered receipts and missing approvals. A lost acknowledgement freezes
the original submission; fresh-source observation verifies it without another
write. These facts are test data, not an authenticated GM or live owner lease.

Restart recovery supplies the original receipt through the presenter's read-only
lookup seam and explicitly requires zero settlement dispatches. Unavailable
lookup still retains Applying custody and cross-lane ownership.

The receipt-retirement regression was reproduced against the actual native/Core
assemblies: a failed shared-owner release left an Applied checkpoint, but
acknowledgment could delete the checkpoint and orphan that owner. Retirement
now holds the existing shared unowned gate before the domain gate. Unreleased,
foreign, corrupt and racing ownership prevent deletion, retaining both journals.

Historical receipt display uses a separate `OwnsRecordedReceipt` authority.
Later clean saved revisions of the same runner/owner can display and acknowledge
an already-Applied receipt without granting permission to resume or replay it.
The old exact-revision recovery checks are unchanged and explicitly remain
negative for later revisions. Tests also cover stale CAS, earlier/dirty/unsaved
states, wrong runner/owner/edition, presenter errors and non-Applied checkpoints.

`OwnsDiscardableReview` separately admits explicit retirement of an unapplied
Reviewed checkpoint after its catalog or saved revision changes. This was first
reproduced as a failing actual-assembly test. Resume/apply/recovery admission is
unchanged: a stale review still cannot apply. Discard holds the same shared
unowned gate and exact original checkpoint CAS. Foreign/empty owners, older or
dirty/unsaved/wrong-runner frames, corrupt or active ownership, stale confirmation
and a checkpoint that entered Applying all retain the review. The page captures
the original CAS before showing a run-title/revision-specific confirmation.
Source composition checks cover that wiring; the real native confirmation dialog
and full entry lifecycle are not executed by this harness.

Only the local recovery checkpoint is acknowledged; no settlement method or
workspace mutation is executed by receipt display or retirement. Runtime testing
of the actual entry factory, lifecycle and coexistence with another pending
Career workflow remains required.
