# Native SR6 Career attribute advancement

The ordinary `BuildPage` Career sheet exposes **Advance SR6 attributes** for a
saved SR6 Career runner. The route is reconstructed from the current workspace
and owner, including a fresh application session; it does not depend on having
just finished Creation. SR5 keeps its existing Career hub and Creation keeps its
existing routes.

`RunnerSessionCoordinator.Sr6CareerAttribute` calls the registered Core
`ISr6CareerAttributeAdvancementService` for each of the eight ordinary attribute
IDs. The native page displays Core's natural rating, target, natural maximum,
augmentation bonus, effective rating, Karma cost, balance, blockers and source
anchors. Only an available, advanceable quote can enter review. Cancel retires
that review without writing. Confirmation freezes the exact Core quote and
spends through Core's atomic workspace operation once.

The coordinator captures the current owner stamp, workspace and revision using
the existing native display admission and workspace activation gate. Before
dispatch it writes an app-private, flushed recovery command, using the existing
Android directory durability adapter. The file is scoped by owner and workspace;
it is data, never owner authority. Corruption blocks further spending. A duplicate
or departed review cannot dispatch again, and an owner transition hides prior
runner values, including while a result is returning.

After dispatch the coordinator uses Core `Lookup` and verifies the exact command
and receipt digest. Saved outcomes refresh `IOwnerBoundWorkspaceRefreshPresenter`
and the shell before clearing the pending command. A failed refresh retains the
receipt and recovery intent. A lost response, unavailable lookup, idempotency
conflict or uncertain `NotFound` retains the original operation ID and offers
only lookup. It never silently resubmits or creates a replacement spend. An
explicit Core rejection can retire the intent only after a fresh `NotFound`.

Required Core dependency: the contract, integrity helper, SR6 service registration
and `FileWorkspaceStore.Sr6CareerAttribute` described in Core's
`docs/architecture/SR6_CAREER_ATTRIBUTE_ADVANCEMENT.md`. These were source-only in
the supplied Core reference; Android's selected Core/runtime packages must expose
them together. No package publication or dependency rollout is performed here.
Receipt-bearing workspaces use Core's version-6 file format and require an aware
reader. Core currently refuses continuation/adoption of those workspaces.

Saved or imported runners are eligible only when Core can still validate their
retained Priority, Sum-to-Ten or Point-Buy finalization archive and supported
effects. An XML-only import lacks that archive and remains explicitly unavailable;
Android does not infer eligibility from displayed totals or XML ceilings.

Focused production-path coverage is in `Sr6CareerAttributeNativeTests.cs`, selected
by the interaction harness argument `--sr6-career-attribute-content-root <Core
content root>`. It covers the ordinary route, real Core natural/augmented limits,
cancel, stale owner/revision, duplicate confirmation, persisted balance/receipt,
and fresh-session lookup after a lost response. Running it requires the native
managed harness and Presentation/runtime bound to the compatible Core version.
No Android compiler, device or emulator is required for that harness.

A Linux managed check exercised Android’s pending store and the Core file workspace
across three processes. The first increased Body from 5 to 6 for 30 Karma and
exited with the pending operation still on disk. A second process recovered the
receipt through lookup. A third reopened the character with 70 Karma, one receipt
and one additional revision. A separate four-process check covered refusal to
replace an unresolved command and refusal to clear it using another operation ID.

The managed MAUI Career test passed against the locally built Core Life Path
candidate. It opens the saved runner’s Career sheet, uses the attribute controls,
and checks the saved balance and natural ceiling. Four delayed-call cases also
switch the owner or runner while confirmation or receipt lookup is in flight.
They verify that the previous values disappear and the original operation can
be recovered. Android emulator and physical-device acceptance remain open.
