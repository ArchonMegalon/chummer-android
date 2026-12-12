# Local Play process restart coverage

Run the focused managed interaction executable with:

```text
--local-play-restart <Core-repo>/Chummer <new-private-output-directory>
```

The output directory must be new. Each child phase has a 120-second deadline;
expiration terminates its owned process tree. Build with the repository's
compatible managed Core/Presentation/MAUI references. This test does not build
Core or an Android package.

The six processes exercise five behavioral cases:

1. The setup process reuses `PrepareActualFinalizationReadyContext`, the canonical
   synthetic fixture used by `ConditionReceipt5412RuntimeTests`. Core creates and
   finalizes that fixture, which supplies a trusted saved Career runner. Setup
   then opens Runner → Career → the Playtime action family → Play.
   It clicks **Open all Play actions**, then the rendered **Spend Edge** button,
   and accepts the actual MAUI confirmation. After Core commits the operation and before the presenter
   receives its acknowledgement, the child exits without disposing the runtime.
2. A new process restores the selection from private preferences and repeats the
   normal page navigation. An interrupted original-result read leaves the exact
   request pending, with further effects blocked and recovery still available.
3. Another process opens the same route and clicks **Recover original local
   result**. It checks the original operation, payload and persisted result,
   reloads through the rendered control, and appends a private note through the
   rendered input and button to demonstrate subsequent use.
4. A cold process verifies the recovered state and subsequent note remain
   available. The original Edge spend occurs exactly once; recovery and the note
   do not spend more Edge or change the canonical saved runner document.

5. A forced refresh immediately before primary Play projection dispatch verifies
   that neither rendering nor a previous injury reader's cleanup can start an
   auxiliary read during opening. After reappearance, the issued Play controls
   must display Core's authoritative saved tracks. If the observation is
   unavailable, the test verifies the explicit unavailable labels and clicks
   the existing Retry control before checking the saved values. Review and retry
   must leave the saved runner and ledger unchanged; correction remains blocked
   while the existing Play history is retained.
6. A second cold process repeats that check and changes the synthetic account.
   The previous injuries disappear, and the old owner lease, projection and
   frame are rejected without changing the saved runner or session ledger.

For focused reuse of a private copy of the recovered fixture, invoke
`--local-play-restart-phase <Core-repo>/Chummer <private-fixture-copy> cold-render`
or `cold-owner-change`. The latter changes only that copy's account preferences.

Evidence includes process IDs, assembly hashes, the original request/result,
ledger reads, current recovery call owner/runner/operation, screen state, phase
logs, and a summary. Every successful session result comes from the real local
service. Failure injection only interrupts readback or ends the setup process;
it never supplies a successful notice or calls a Core mutation in place of the
rendered verification action.

This is **managed Linux MAUI evidence**, starting at the production selected
Runner page and issuing Play through production navigation. Android MainActivity,
native touch/handlers, OS package restart, device storage hardware and Play Store
installation are not exercised. The serial UI dispatcher, scroll completion,
alert transport and private file-backed Preferences are test platform adapters.
The account fixture is synthetic and unlinked; no live account/provider is used.
Production workspace, pending-request and session-ledger storage are recreated
over the same private directory across processes.
