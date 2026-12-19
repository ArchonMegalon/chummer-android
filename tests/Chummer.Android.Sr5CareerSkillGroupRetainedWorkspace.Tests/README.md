# Recovering an SR5 training purchase after a restart

This managed Android regression runs two independent cases, each launching three
processes against its own private Core file store and Android Downtime journal.

1. Create a Priority runner with Athletics 1, import the complete XML with 40 Karma
   and capture the amended rule sources. Remove the original source directory.
   Save a training plan and the reviewed Career action, then drop the reply after
   Core commits the advancement.
2. Open the runner with a fresh owner session. Read the original receipt through
   Career, check it again, and acknowledge it. This clears the Career checkpoint.
   Exit before Downtime receives the result.
3. Reopen Downtime. The only remaining copy of the original request is in the
   training plan. Verify that only the correct account and runner can find the
   plan, look up the exact receipt and attach it. Reload the plan and verify the
   original game date, GM decision and receipt.

The original case requires Athletics 2, one 10 Karma expense, 30 Karma left, one
advancement ledger entry and a single revision increment.

The second case commits an unrelated +5 Karma reward after the purchase reply is
lost and before either restart. It uses the real owner-bound
`WorkspaceCharacterAfterRunRewardService` to read, preview and commit a separately
journaled command; it does not edit the saved XML to award Karma. Career and
Downtime must recover the exact original 40-to-30 purchase receipt at current R+2,
with 35 live Karma, one original -10 expense, one separate +5 expense and one
receipt for each transaction. Repeated Career and Downtime lookups must not buy
another level.
Both cases require both recovery processes to leave the saved runner and retained
sources byte-identical and dispatch zero advances.

## Run locally

Use Linux with .NET 10. Supply the Core checkout containing the funded group
finalization and retained skill changes from `41d6cfacd157`, plus the owner-bound
after-run reward service reviewed at `71bcf195`, and the matching
Presentation checkout. The project links Core's Contracts, Application and
Infrastructure projects and the calendar projection used on Android.

```bash
project=tests/Chummer.Android.Sr5CareerSkillGroupRetainedWorkspace.Tests
dotnet build "$project" -p:ChummerCoreRoot=/absolute/path/to/core \
  -p:ChummerPresentationRoot=/absolute/path/to/presentation
dotnet "$project/bin/Debug/net10.0/Chummer.Android.Sr5CareerSkillGroupRetainedWorkspace.Tests.dll"
```

The test uses the Android workspace adapter, coordinator, checkpoint stores and
file-backed training ledger. It supplies a synthetic owner, a forwarding presenter,
test snapshot digests and private checkpoint files in place of MAUI preferences.
Unrelated training types and calendar mutation recovery throw if reached. Native
UI, Android process termination, device storage and real linked-account transfers
require separate tests.
