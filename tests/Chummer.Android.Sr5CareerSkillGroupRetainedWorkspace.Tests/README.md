# Recovering an SR5 training purchase after a restart

This managed Android regression launches three processes against the same private
Core file store and Android Downtime journal.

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

The assertions require Athletics 2, one 10 Karma expense, 30 Karma left, one ledger
entry and a single revision increment. Both recovery processes must leave the saved
runner and retained sources byte-identical and dispatch zero advances.

## Run locally

Use Linux with .NET 10. Supply the Core checkout containing the funded group
finalization and retained skill changes from `41d6cfacd157` and the matching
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
