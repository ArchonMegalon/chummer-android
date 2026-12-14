Focused managed regression harness for Android SR5 Career Contacts, Lifestyle maintenance/payments and gear sale/removal results.

The executable links the production `CareerContactsPage.cs`,
`CareerContactsPage.Mutations.cs`, `CareerContactsModel.cs`, localization helper,
and English/German/Spanish resources. Tests click real MAUI buttons, edit real
entries, and inspect the rendered controls. It follows the repository's existing
console-test and native-compile conventions; no test framework is added.

The coordinator double supplies a successful preview/confirmation receipt and
records every list/actions read, preview, confirmation, recovery, cancellation,
and write. Either read can throw; either can be held pending across an identity
change. The page itself decides which controls to render and which operations to
request. `NativePageBase`, theme, phone strings, and coordinator/identity records
are narrow doubles. This harness does not exercise the production coordinator,
action coalescer, Core persistence/rules, Android lifecycle/handlers, or devices.
Receipt deltas are fixtures, not a rules assertion.

The Contacts cases cover:

- Confirmed save followed by a list exception, actions exception, or unavailable
  actions, in English, German, and Spanish. Saved Karma/nuyen feedback survives;
  editing requires recovered actions. Reload issues exactly one list read and
  one actions read, reveals the saved contact, and issues no mutation command.
- Initial list/actions failure, a failed retry, and successful retry in all three
  languages. An unavailable list is not presented as an empty list.
- Owner/workspace changes while either read is pending, with successful and
  failing stale completions. Prior contact details and receipt feedback stay
  cleared. Double clicks and detached controls do not repeat reads or writes.
- Departure during reload rejects the late result.
- Add/Edit preview exceptions retain entered identity and ratings. Unknown journal
  state disables preview until a read-only reload; a pending review replaces the
  draft and remains recoverable. Explicit retries preserve the contact identity
  and every field, and can be canceled without a write. Detached buttons stay inert.
- Retained drafts are cleared on owner, workspace, revision or page changes while
  a reload is pending; a late read cannot restore them.

The 22 preview-failure/draft-retention cases added on 2026-12-14 have not been
compiled or executed by this worker. They use the coordinator boundary double;
they do not establish Core persistence or recovery across process restart.

Run with the usual sibling Core checkout:

```sh
dotnet run --project tests/Chummer.Android.Sr5CareerContacts.NativeCompile.Tests
```

`ChummerCoreEngineRoot` can point at another Chummer6 Core checkout.
For bounded offline verification, set `ManagedReferencesRoot` to retained MAUI
and `Chummer.Engine.Contracts.dll` assemblies, and set
`CHUMMER_MANAGED_REFERENCES` to that same directory when running the executable.
`ContactsSourceRoot` and `ContactsResourcesRoot` select read-only source/resource
snapshots; default values use this checkout's production files. These overrides
avoid rebuilding Core and Android and require no network package source.

Execution evidence, 2026-12-13: the pre-fix snapshot compiled with zero warnings
and errors, then exited 1 with **0/24 passing**. A post-save list exception lost
`sr5-career-contacts-status`; actions failures lacked
`sr5-career-contacts-reload`; initial actions failure discarded the readable
saved list. Read-only copies of the controller's two changed page files and
three localization resources compiled with zero warnings and errors, then
exited 0 with **24/24 passing**. Builds and runs used retained managed assemblies.
No Android build, native/device test, full host/coordinator suite, network,
GitHub write, or publication was executed.


The same managed test host also runs 16 Lifestyle maintenance cases. They use the production page,
source options and model with MAUI controls and the English, German and Spanish phone resources.
They check confirmed, pending and refused outcomes after a failed list refresh, an initial failed read,
a successful read-only reload and stale callbacks on owner, runner, revision or page changes.
The lifecycle and coordinator doubles supply outcomes. Native device behavior and durable writes
require separate verification.

The host also links `CareerLifestylesPage.cs` and `CareerLifestylePaymentModel.cs`
through `LifestyleSourceRoot`. Its 35 payment cases click real MAUI review,
confirmation, recovery and reload controls. English, German and Spanish cases
cover a saved confirmation followed by a failed list read, saved recovery followed
by a failed payment-state read, NotApplied followed by either failed read, an
uncertain confirmation retaining its pending command, and an initially unknown
payment state. Reload must preserve a same-revision outcome, clear load errors,
and perform no preview, confirmation, recovery or write. Detached buttons must
remain inactive after rerender.

Additional cases hold either read across owner, workspace, revision or page
lifecycle changes, then return a stale result or exception. A newer revision
adopted during reload must retire the previous receipt. Payment coordinator and
journal boundaries use doubles. The Core DTOs and production payment interaction
models are reused. Projection and receipt fixtures describe UI outcomes and do
not establish Core transaction coherence, persistence, or owner-lease admission.
The payment cases exercise the visible outcome and count reads and writes at
the coordinator boundary. Native payment and recovery across a process restart
still need device verification.

The host also links the production `CareerGearSalePage.cs`,
`CareerGearSaleModel.cs` and `CareerGearSaleJournal.cs`. Its 34 gear cases use
real MAUI recovery and reload buttons. For Sale and Remove in English, German
and Spanish, a Saved resolution is followed by a throwing read, a screen with
no catalog, or a successful empty catalog. Saved status must remain visible;
failed reads require the dedicated `inventory-refresh` notice and `reload`
button without claiming that current inventory is displayed. The next reload
reads only the catalog, clears the dedicated notice and retains the outcome.
Pending and NotApplied resolutions never become Saved after a failed read or
retry. Detached controls cannot issue another read or original-result lookup.
Four additional cases hold a reload across an owner change, then complete it
with an old catalog or an exception. Prior-owner feedback must stay retired.

`GearSourceRoot` overrides only `CareerGearSalePage.cs` for an opt-in comparison
with the original page. Model and journal always come from the checkout's
production paths; no override or historical snapshot is used by default.
`Chummer.Application` is also referenced (or its retained managed DLL when
`ManagedReferencesRoot` is set). The shared test identity now exposes the
owner/runner shape needed to compile the real model. It remains synthetic and
does not establish production owner admission.

The gear coordinator double returns a recovered original's resolution without
a receipt. Its pending fixture is presence-only and its successful catalog is
empty; command validity, Core rules, receipt details, persistence, confirmation
dispatch and populated inventories are outside these cases. The journal is
linked to reuse its pending type; it is not exercised, and its filesystem
durability boundary throws if called. Gear compilation and execution have not
been performed by this worker.

The same runner also links the real `CareerSpellLearningPage.cs` and
`CareerSpellLearningModel.cs`. Two focused managed cases cover twelve-row paging
with duplicate names and distinct source IDs; live name/book/category/page search;
detached and blocked rows; availability filtering; source references in picker
and review; a nondefault expense date; and exact review cancellation/confirmation
dispatch. `SpellLearningBoundary.cs` supplies only coordinator/journal doubles.
These cases exercise MAUI controls without an Android device or emulator and run
with the existing English harness culture. They do not verify Core admission or
actual learning persistence.

The host also links the production `CareerComplexFormLearningPage.cs` and
`CareerComplexFormLearningModel.cs`. Two focused managed cases use real MAUI
controls to cover sixteen distinct source IDs across twelve-row pages, duplicate
names, live name/book/page search, availability filtering, unavailable and
unpriced rows, and stale rows after paging or filtering. Review coverage checks
the exact source and nondefault expense date, visible source/date evidence,
explicit cancellation retaining search, availability, result page and date,
then a fresh review followed by exactly one confirmation despite a repeated tap.
Detached selection, cancellation and confirmation controls must remain inert.
`ComplexFormLearningBoundary.cs` supplies a typed coordinator double and a
presence-only pending type; it records every dispatch without deduplicating it.
Fixture costs and outcomes do not verify Core admission, rules, persistence,
provider behavior, recovery, or Android device lifecycle/handlers. These cases
use the existing English harness culture. This worker checked the diff only;
compilation and execution were not performed and remain with the controller.
