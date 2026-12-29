using System.Net;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;
using Microsoft.Maui.Controls;
using Chummer.Presentation;
using Chummer.Presentation.Shell;
using Chummer.Android.Native;
using Chummer.Android.Platform;
using Chummer.Application.Workspaces;
using Chummer.Infrastructure.Workspaces;
using Chummer.Presentation.Creation;
using Chummer.Presentation.Overview;

internal static partial class AfterRunAuthorityHarness
{
    private static void CheckStarterSelectionGroups()
    {
        StarterBaseline baseline = new([new("AGI", 1, 0)], [new("pistols", "active", 1, null, false)],
            [new("stealth", 1)], null, ["Existing"], [new("spell", "existing")]);
        CharacterCreationMagicResonanceSelections magic = new(Tradition: new("tradition", "hermetic"), Stream: null,
            AdeptPowers: [], Spells: [..baseline.Spells, new("spell", "new")], ComplexForms: []);
        CharacterCreationCompletionSelections proposed = new([new("AGI", 2, 0)],
            [new("pistols", "active", 2, null, false)], [new("stealth", 2)], magic, ["Existing", "Guts"],
            3, [], [], [], null);
        CharacterCreationCompletionReviewRequest request = new("inputs", proposed);
        var unchanged = request with { Selections = proposed with { AttributeAllocations = baseline.Attributes } };
        Require(baseline.Changes(request) == (StarterGroup)15
            && (baseline.Changes(unchanged) & StarterGroup.Attributes) == 0
            && baseline.Select(unchanged, StarterGroup.Attributes) is null
            && baseline.Select(request, (StarterGroup)16) is null
            && baseline.Select(request, StarterGroup.None) is null, "An unchanged or unknown group was offered.");
        for (int mask = 1; mask < 16; ++mask)
        {
            var skipped = (StarterGroup)mask;
            var selection = baseline.Select(request, skipped)!.Selections;
            bool skills = skipped.HasFlag(StarterGroup.Skills);
            Require(selection.AttributeAllocations.SequenceEqual(skipped.HasFlag(StarterGroup.Attributes) ? baseline.Attributes : proposed.AttributeAllocations)
                && selection.SkillAllocations.SequenceEqual(skills ? baseline.Skills : proposed.SkillAllocations)
                && selection.GroupAllocations.SequenceEqual(skills ? baseline.Groups : proposed.GroupAllocations)
                && selection.QualityOptionIds.SequenceEqual(skipped.HasFlag(StarterGroup.Qualities) ? baseline.Qualities : proposed.QualityOptionIds)
                && selection.MagicSelections.Spells.SequenceEqual(skipped.HasFlag(StarterGroup.Spells) ? baseline.Spells : magic.Spells)
                && selection.MagicSelections.Tradition == magic.Tradition && selection.TotalKarmaInvestment == 3
                && request.Selections == proposed, "Selected changes lost a retained choice or changed an unrelated field.");
        }
        Console.WriteLine("PASS starter draft choices preserve prior selections and unrelated decisions");
    }

    private static void CheckStarterLanguageHint()
    {
        static CharacterCreationSkillCatalogEntry Language(string name, bool enabled = true)
            => new("key-" + name, "knowledge", name, "Language", "INT", null, false, "digest", [], [])
                { CanBeNativeLanguage = enabled };
        CharacterCreationSkillCatalogEntry[] catalog = [Language("English"), Language("German"), Language("French")];
        string? Pick(string? hint, string device) => CreationCompletionPage.SuggestStarterLanguage(catalog, hint, device);
        Require(Pick("de", "en") == "key-German" && Pick("de fr it", "fr") == "key-French"
            && Pick(null, "fr") == "key-French" && Pick("pt", "es") == "key-English",
            "Local or fallback starter language was not resolved against the catalog.");
        Require(CreationCompletionPage.SuggestStarterLanguage([Language("German", false)], "de", "de") is null
            && CreationCompletionPage.SuggestStarterLanguage([Language("German"), Language("German")], "de", "de") is null,
            "An unavailable or ambiguous native language was suggested.");
        using var reply = new HttpResponseMessage();
        var headers = reply.Headers;
        headers.TryAddWithoutValidation("Chummer-Starter-Languages", "de fr it");
        Require(AndroidAccountLinkHttpTransport.ReadStarterLanguages(headers) == "de fr it", "Valid hint lost.");
        headers.TryAddWithoutValidation("Chummer-Starter-Languages", "de");
        Require(AndroidAccountLinkHttpTransport.ReadStarterLanguages(headers) is null, "Duplicate hint accepted.");
        headers.Clear();
        headers.TryAddWithoutValidation("Chummer-Starter-Languages", "192.0.2.1");
        Require(AndroidAccountLinkHttpTransport.ReadStarterLanguages(headers) is null, "Malformed hint accepted.");
        Console.WriteLine("PASS editable starter language hint, catalog admission and fallback");
    }

    internal static async Task RunCompletionSourceRecoveryAsync(string contentRoot)
    {
        CheckStarterLanguageHint();
        CheckStarterSelectionGroups();
        RunCompletionRoundRetirementCases();
        WithRoundJournal((path, journal) =>
        {
            var original = RoundCustody(); Require(journal.BeginRound(original), "Cancellation fixture custody missing.");
            var dispatched = RoundDispatch(journal, original);
            var ready = RoundSettled(dispatched);
            var canceled = ready with { Response = ready.Response! with { State = "canceled", CancellationRequested = true,
                CandidateAdvice = null, Version = 6, NextRound = 3 } };
            foreach (var refused in new[] { canceled with { RequiresStatusReconciliation = true },
                canceled with { Response = canceled.Response! with { PendingRound = 2 } },
                canceled with { Response = canceled.Response! with { OpenId = Guid.NewGuid().ToString("N") } },
                canceled with { Response = canceled.Response! with { NextRound = 2 } },
                canceled with { Response = canceled.Response! with { Version = 600 } },
                canceled with { Response = canceled.Response! with { CancellationRequested = false } },
                canceled with { Response = canceled.Response! with { PaidStatus = "OutcomeUnknown" } } })
                Require(CompletionRoundSettlement.ObserveCancellation(dispatched, RoundOwner, refused) is null,
                    "Unresolved, foreign or mismatched cancellation released paid custody.");
            var terminal = CompletionRoundSettlement.ObserveCancellation(dispatched, RoundOwner, canceled);
            Require(terminal is not null && terminal.Canceled
                && !journal.RetireRound(terminal, RoundOwner, CompletionRoundDisposition.AppliedDraft)
                && journal.RetireRound(terminal, RoundOwner, CompletionRoundDisposition.Discarded),
                "Terminal cancellation did not require explicit discard or allowed Apply.");
            var cold = CreationCompletionCustodyJournal.CreateForPrivateDirectory(() => path);
            Require(cold.ReadRounds().Single().Retirement?.Canceled == true && cold.ReadActiveRounds().Length == 0
                && cold.BeginRound(RoundCustody()), "Canceled history was lost or blocked an intentional new request.");
        });
        Console.WriteLine("PASS terminal cancellation: unresolved/foreign negatives, discard-only retirement, cold retained history, intentional successor");
        WithRoundJournal((path, journal) =>
        {
            var quality = SeedQuality8534(journal);
            Require(journal.BeginQualityCommand(quality, RoundOwner, QualityCommand8534(quality), out var pending),
                "SETUP pending quality review.");
            var ready = RoundSettled(pending!);
            var cancellation = ready with { Response = ready.Response! with { State = "canceled", CancellationRequested = true,
                CandidateAdvice = null, Version = 6, NextRound = 3 } };
            var terminal = CompletionRoundSettlement.ObserveCancellation(pending!, RoundOwner, cancellation);
            Require(terminal is not null && journal.RetireRound(terminal, RoundOwner, CompletionRoundDisposition.Discarded),
                "A canceled, fully settled quality review cannot be discarded.");
            var cold = CreationCompletionCustodyJournal.CreateForPrivateDirectory(() => path);
            var history = cold.ReadRounds().Single();
            Require(history.Retirement?.Canceled == true && history.Quality?.PendingCommand is { } retained
                && CharacterCreationFinalizationDigest.Compute(retained) == CharacterCreationFinalizationDigest.Compute(pending!.Quality!.PendingCommand!)
                && !history.Quality.Confirmed && cold.ReadActiveRounds().Length == 0 && cold.BeginRound(QualityCustody8534()),
                "Canceled quality recovery lost choices/history, promoted approval or blocked a new request.");
        });
        Console.WriteLine("PASS canceled pending quality review preserves unapproved choices/history across cold reopen; new request allowed");
        using var account = new ContinuationAccountFixture() { EnableStarterAi = true };
        await account.LinkAsync("subject", "source-recovery-offline-fixture");
        {
            var owner = account.Owner.Capture();
            var continuation = ContinuationFixture(owner);
            var workspace = continuation.Snapshot.Workspace;
            byte[] bytes = new byte[2048];
            var binding = new WorkspacePrivateRuleSourceClosureBinding(WorkspacePrivateRuleSourceClosureBinding.SchemaV2,
                owner.Owner.NormalizedValue, workspace.Id, workspace.ContentRevision, workspace.SavedRevision,
                continuation.SnapshotDigest, WorkspaceRuleEnvironmentTransfer.ArchiveDigest(bytes), 1, 1024, 0)
                { CurrentEnvironmentDigest = CharacterCreationFinalizationDigest.Compute("source-set-v2") };
            var transfer = new WorkspaceRuleEnvironmentTransfer(WorkspaceRuleEnvironmentTransfer.SchemaV1, binding, bytes.Length);
            var row = JsonSerializer.SerializeToNode(WorkspaceRoamingRuleEnvironmentSnapshot.From(continuation, transfer), RoundTestJson)!.AsObject();
            row["remoteRevision"] = 1; row["serverToken"] = new string('b', 64);
            account.ListRows = new JsonArray(row);
            var selected = (await account.Transport.ListContinuationsAsync(owner)).Single();
            // Structural identity fixture only: these bytes are not a Core-admitted
            // archive. Production obtains this value only from the owner-bound exporter.
            using var local = new WorkspaceRuleEnvironmentExport(transfer, continuation, bytes);
            Require(selected.Continuation is null && RunnerSessionCoordinator.CompletionSourceMatches(owner, selected, local),
                "A matching signed frozen-source pointer was rejected for lacking an inline continuation.");
            Require(!RunnerSessionCoordinator.CompletionSourceMatches(owner, selected with { RuleEnvironment = null }, local)
                && !RunnerSessionCoordinator.CompletionSourceMatches(owner, selected with { RuleEnvironment = transfer with
                    { Binding = binding with { CurrentEnvironmentDigest = CharacterCreationFinalizationDigest.Compute("stale-source-v1") } } }, local),
                "Missing or stale rules fell back to the same continuation/default source.");
            bytes[0] = 1;
            Require(!RunnerSessionCoordinator.CompletionSourceMatches(owner, selected, local), "Changed rule bytes reused the old identity.");
            account.ListRows = new JsonArray();
        }
        Console.WriteLine("PASS production roster pointer parsing (synthetic transport) and production source comparison: matching V2; missing, changed and stale source rejected");
        var open = CompletionOpen(account);
        string[] sourceCodes = ["completion.round.retained-inputs-changed", "completion.round.retained-inputs-unavailable",
            "completion.round.rule-source-execution-unavailable", "completion.quality-bundle.candidate-changed"];
        foreach (string code in sourceCodes)
        {
            account.CompletionResponse = (_, _) => CompletionRaw("{\"code\":\"" + code + "\"}", HttpStatusCode.Conflict);
            int calls = account.CompletionRequests;
            var result = await account.Account.OpenCompletionRoundAsync(account.Owner.Capture(), open, true);
            Require(result.Error == AndroidCompletionRoundError.SourceSynchronizationRequired
                && result.Response is null && result.RequiresStatusReconciliation
                && account.CompletionRequests == calls + 1
                && RunnerSessionCoordinator.AiTransportBlocked(result).Blockers.SequenceEqual(["completion.android.source-sync-required"]),
                "Exact source refusal was lost, replayed or released the original proof fence.");
        }
        foreach (string code in new[] { "completion.round.primary-observation-unavailable", "completion.round.runtime-capacity",
            "completion.round.owner-changed", "completion.quality-bundle.revision-conflict" })
        {
            account.CompletionResponse = (_, _) => CompletionRaw("{\"code\":\"" + code + "\"}", HttpStatusCode.ServiceUnavailable);
            var result = await account.Account.OpenCompletionRoundAsync(account.Owner.Capture(), open, true);
            Require(result.Error != AndroidCompletionRoundError.SourceSynchronizationRequired,
                "Connectivity, capacity, owner or decision revision was mislabeled as source synchronization.");
        }
        account.CompletionResponse = (_, _) => throw new HttpRequestException("Offline fixture");
        var unavailable = await account.Account.OpenCompletionRoundAsync(account.Owner.Capture(), open, true);
        Require(unavailable.Outcome == AndroidCompletionRoundOutcome.Uncertain
            && !RunnerSessionCoordinator.AiTransportBlocked(unavailable).Blockers.Contains("completion.android.source-sync-required"),
            "Uncertain connectivity lost its original-request reconciliation path.");
        Console.WriteLine("PASS real Finish HTTP adapter: exact source refusals, connectivity distinction, original proof fence, no automatic replay");

        await account.LinkAsync("subject", "source-recovery-offline-fixture");
        var terminalOpen = CompletionOpen(account);
        account.CompletionResponse = (path, _) => path.Contains("/operations/", StringComparison.Ordinal)
            ? new(HttpStatusCode.NotFound) : CompletionReply(new(terminalOpen.Schema, terminalOpen.OpenId, 4,
            "canceled", 2, null, true, false, "awaiting-round", "not-queued", 0,
            DateTimeOffset.UtcNow.AddMinutes(2), terminalOpen.Open!.Limits, [], null));
        var terminalStatus = await account.Account.ReadCompletionRoundStatusAsync(account.Owner.Capture(), CompletionAttempt(terminalOpen));
        Require(terminalStatus.Outcome == AndroidCompletionRoundOutcome.Response && terminalStatus.Response is not null,
            $"Terminal cancellation transport rejected: {terminalStatus.Outcome}/{terminalStatus.Error}/{terminalStatus.RequiresStatusReconciliation}");
        Console.WriteLine("PASS terminal cancellation through the real HTTP adapter");

        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            var previous = Application.Current;
            var app = new ReviewRouteApplication(); Application.Current = app;
            var window = (Window)((Microsoft.Maui.IApplication)app).CreateWindow(null!);
            try
            {
                Console.WriteLine("TRACE source recovery: constructing Core fixture");
                await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: account.Owner,
                    accountService: account.Account, creationCompletion: true, creationFinalization: true, creationContacts: true,
                    productionCreationOverview: true);
                await runtime.Coordinator.InitializeAsync();
                await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
                // The preceding adapter negatives and startup can retire fixture linkage.
                // Re-admit the existing synthetic account before capturing UI authority.
                await account.LinkAsync("subject", "source-recovery-offline-fixture");
                Require(runtime.Coordinator.Account.IsLinked, "SETUP: UI fixture account is not linked.");
                Console.WriteLine("TRACE source recovery: preparing actual creation");
                var before = PrepareActualFinalizationReadyContext(runtime, stopBeforeAttributes: false);
                CloneFinalizationRecordFixture(runtime, account.Owner.Capture().Owner, before);
                Console.WriteLine("TRACE source recovery: initializing real presenters");
                await runtime.Shell.InitializeAsync(default);
                await runtime.Presenter.InitializeAsync(default);
                await runtime.Presenter.LoadAsync(runtime.Id, default);
                Console.WriteLine("TRACE source recovery: real fixture loaded");
                var root = new BuildPage(runtime.Coordinator);
                var scroll = (IScrollViewController)(ScrollView)root.Content!;
                scroll.ScrollToRequested += (_, _) => scroll.SendScrollFinished();
                var shell = new Shell(); shell.Items.Add(new ShellContent { Content = root }); window.Page = shell;
                await ui.DrainDispatchedAsyncVoidAsync();
                // Retire Shell's completed automatic appearance before observing one lifecycle.
                IssuedPageLifecycle(root, "OnDisappearing");
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(root, "OnAppearing")));
                await root.JoinPageWorkAsync();
                Console.WriteLine("TRACE source recovery: normal Build entry ready");
                await ClickSourceControlAsync(CompletionPageControl<Button>(root, "creation-completion-open"));
                var page = (CreationCompletionPage)root.Navigation.NavigationStack.Last();
                IssuedPageLifecycle(root, "OnDisappearing");
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                Console.WriteLine("TRACE source recovery: normal Finish entry ready");
                var initialInputs = Field<CharacterCreationCompletionReviewInputs?>("_inputs");
                Require(initialInputs is not null, "SETUP: normal Finish entry did not load real inputs.");
                var archetype = CompletionPageControl<Picker>(page, "creation-completion-archetype");
                archetype.SelectedIndex = (archetype.SelectedIndex + 1) % archetype.ItemsSource.Count;
                string choice = Field<string>("_archetypeId");
                int requests = account.CompletionRequests;
                var files = CompletionFiles(runtime);
                var onlineRecovery = new RunnersPage(runtime.Coordinator, "..");
                Require((string?)typeof(HomePage).GetField("_runnerRoute", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .GetValue(onlineRecovery) == "..", "Online recovery would discard the original Finish page.");

                // Inject only the failed response at the page result boundary. The mapping,
                // real MAUI controls, navigation, Core reads and Save route are production code.
                // This does not pretend the fixture has authenticated hosted frozen custody.
                Refuse();
                Console.WriteLine($"TRACE source entry current={runtime.Coordinator.IsCreationFinalizationDisplayCurrent(runtime.Coordinator.State)} busy={Field<bool>("_busy")} linked={runtime.Coordinator.Account.IsLinked}");
                await ClickSourceControlAsync(CompletionPageControl<Button>(page, "creation-completion-source-sync"));
                var recovery = (CreationCompletionSourceRecoveryPage)page.Navigation.NavigationStack.Last();
                IssuedPageLifecycle(page, "OnDisappearing");
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(recovery, "OnAppearing")));
                await ClickSourceControlAsync(CompletionPageControl<Button>(recovery, "completion-source-return"));
                IssuedPageLifecycle(recovery, "OnDisappearing");
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                Require(Field<string>("_archetypeId") == choice && account.CompletionRequests == requests,
                    "Cancel lost selected preferences or started AI.");
                AssertCompletionFilesUnchanged(runtime, files);
                Console.WriteLine("PASS normal Build → Finish → source recovery → cancel: selected preference and saved bytes preserved; no AI request");

                var owner = account.Owner.Capture();
                var original = CompletionOpen(account) with { OpenId = Guid.NewGuid().ToString("N") };
                original = original with { Open = original.Open! with { Selection = original.Open.Selection with { WorkspaceId = runtime.Id.Value } } };
                var display = runtime.Coordinator.State;
                var custody = new CompletionRoundCustody(owner.Owner.Value, owner.AuthorityInstanceId, owner.TransitionRevision,
                    runtime.Id.Value, display.ContentRevision, display.SavedRevision, initialInputs!.SnapshotDigest,
                    CharacterCreationFinalizationDigest.Compute("source-recovery-fixture"), original, original);
                Require(runtime.CompletionCustody.BeginRound(custody), "SETUP original request fence.");
                custody = runtime.CompletionCustody.AdvanceRound(custody,
                    original with { Open = null, Round = 1, ExpectedVersion = 1 });
                Refuse();
                await ClickSourceControlAsync(CompletionPageControl<Button>(page, "creation-completion-source-sync"));
                recovery = (CreationCompletionSourceRecoveryPage)page.Navigation.NavigationStack.Last();
                IssuedPageLifecycle(page, "OnDisappearing");
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(recovery, "OnAppearing")));
                await ClickSourceControlAsync(CompletionPageControl<Button>(recovery, "completion-source-save"));
                Require(runtime.Coordinator.HasDurableSaveNotice && !runtime.Coordinator.HasToolbarSaveIssue,
                    "Recovery did not use the normal per-character Save route.");

                // A real Core-confirmed contact changes the saved gameplay inputs while
                // preserving the prerequisite's original character source. This is a
                // local fixture update, not proof of remote source synchronization.
                var contacts = runtime.Coordinator.LoadCreationContacts().State;
                Require(contacts?.NewContactTemplate is not null, "SETUP fresh contact authority unavailable.");
                var contact = CreationContactsPhoneAuthority.NewContact(contacts!, CreationContactId)!;
                var contactDraft = new CreationContactsPhoneDraft();
                contactDraft.Bind(contacts!, contact);
                Require(contactDraft.TrySetText(contacts!, contact, CharacterCreationContactFieldIds.Name, "Fresh fixture contact"),
                    "SETUP fresh contact name refused.");
                var contactReview = runtime.Coordinator.PrepareCreationContact(contactDraft.ToInput(contacts!, contact, true)!);
                Require(contactReview.PreparedPreview is not null, "Fresh contact Core preview refused.");
                var contactSaved = await runtime.Coordinator.ConfirmCreationContactAsync(contactReview.PreparedPreview!, default);
                Require(contactSaved.Receipt is not null && contactSaved.RefreshedState is not null,
                    "Fresh contact was not confirmed and persisted through Core.");
                await ui.DrainDispatchedAsyncVoidAsync();
                await ClickSourceControlAsync(CompletionPageControl<Button>(recovery, "completion-source-return"));
                IssuedPageLifecycle(recovery, "OnDisappearing");
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                // Retained original custody deliberately defers new proposal inputs.
                // Explicitly discard the settled cancellation before requiring fresh inputs.
                Require(Field<CharacterCreationCompletionReviewInputs?>("_inputs") is null
                    && await runtime.Coordinator.HasCreationCompletionAiCustodyAsync()
                    && !MinimalVisible(page).Any(x => x.AutomationId == "creation-completion-ai-request"),
                    "Source return bypassed original-request recovery or offered a new AI request.");
                var changedDisplay = runtime.Coordinator.State;
                Require(changedDisplay.ContentRevision > display.ContentRevision
                    && changedDisplay.SavedRevision == changedDisplay.ContentRevision,
                    "The fixture did not persist a genuinely new revision.");
                Require(Field<string>("_archetypeId") == choice, "Source recovery lost the selected archetype.");
                Require(Field<object?>("_proposal") is null && Field<object?>("_review") is null
                    && Field<object?>("_draftReview") is null, "Fresh data inherited old review/approval.");
                Require(account.CompletionRequests == requests, "Source recovery automatically requested AI.");
                Console.WriteLine("PASS fresh Core-confirmed contact: new saved revision, inputs deferred for original recovery, preserved preference, no old approval or automatic AI");
                account.CompletionResponse = (path, _) =>
                {
                    Require(path.EndsWith("/cancel", StringComparison.Ordinal), "Recovery dispatched a paid route.");
                    // The server may have accepted cancellation; a lost acknowledgement
                    // must retain custody until exact original status is observed.
                    throw new HttpRequestException("Injected lost cancellation acknowledgement");
                };
                await ClickSourceControlAsync(CompletionPageControl<Button>(page, "creation-completion-ai-cancel"));
                Require(!runtime.Coordinator.CanDiscardRecoveredCreationCompletionAi()
                    && await runtime.Coordinator.HasCreationCompletionAiCustodyAsync(), "Uncertain cancellation released custody.");
                account.CompletionResponse = (path, _) =>
                {
                    // Existing transport first observes the hosted operation. A missing
                    // operation falls back to original status; neither read dispatches AI.
                    if (path.Contains("/operations/", StringComparison.Ordinal)) return new(HttpStatusCode.NotFound);
                    Require(path.EndsWith("/status", StringComparison.Ordinal), "Recovery dispatched a paid route.");
                    return CompletionReply(new(original.Schema, original.OpenId, 4, "canceled", 2, null, true, false,
                        "awaiting-round", "not-queued", 0, DateTimeOffset.UtcNow.AddMinutes(2), original.Open!.Limits, [], null));
                };
                await ClickSourceControlAsync(CompletionPageControl<Button>(page, "creation-completion-ai-status"));
                Require(account.CompletionRequests == requests + 3,
                    $"Original cancel/operation/status reads did not reach the transport: {account.CompletionRequests - requests}, linked={runtime.Coordinator.Account.IsLinked}");
                Require(runtime.Coordinator.CanDiscardRecoveredCreationCompletionAi(),
                    "Terminal status did not admit explicit discard: " + string.Join(",", Field<IReadOnlyList<string>>("_blockers")));
                await ClickSourceControlAsync(CompletionPageControl<Button>(page, "creation-completion-ai-discard-settled"));
                requests += 3;
                Require(account.CompletionRequests == requests && runtime.CompletionCustody.ReadRounds().Single().Retirement?.Canceled == true
                    && !await runtime.Coordinator.HasCreationCompletionAiCustodyAsync(), "Explicit discard lost original history or repeated a paid call.");
                var fresh = Field<CharacterCreationCompletionReviewInputs?>("_inputs");
                Require(fresh is not null, "Fresh Core inputs were not loaded after explicit discard: " + string.Join(",", Field<IReadOnlyList<string>>("_blockers")));
                Require(!ReferenceEquals(initialInputs, fresh) && runtime.Coordinator.IsCreationCompletionInputsCurrent(fresh!),
                    "Finish reused stale inputs after the saved fixture revision changed.");
                // Fresh inputs must reflect the confirmed gameplay change without another save.
                Require(fresh!.SnapshotDigest != initialInputs!.SnapshotDigest
                    && runtime.Coordinator.State.ContentRevision == changedDisplay.ContentRevision
                    && runtime.Coordinator.State.SavedRevision == changedDisplay.SavedRevision,
                    "Fresh inputs lost the changed gameplay digest or recovery changed the saved revision.");
                Require(Field<string>("_archetypeId") == choice, "Explicit discard lost the selected archetype.");
                Require(Field<object?>("_proposal") is null && Field<object?>("_review") is null
                    && Field<object?>("_draftReview") is null, "Fresh data inherited old review/approval after explicit discard.");
                Require(CompletionPageControl<Button>(page, "creation-completion-ai-request").IsEnabled
                    && !MinimalVisible(page).Any(x => x.AutomationId == "creation-completion-preview"),
                    "A separate new Finish request is unavailable after fresh authoritative inputs.");
                Console.WriteLine("PASS changed authoritative fixture revision: fresh inputs, no inherited approval/draft; uncertain cancellation fenced, settled cancellation explicitly discarded, new request available");

                Refuse();
                var stale = CompletionPageControl<Button>(page, "creation-completion-source-sync");
                await ClickSourceControlAsync(stale);
                recovery = (CreationCompletionSourceRecoveryPage)page.Navigation.NavigationStack.Last();
                IssuedPageLifecycle(page, "OnDisappearing");
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(recovery, "OnAppearing")));
                var staleSave = CompletionPageControl<Button>(recovery, "completion-source-save");
                var store = new FileWorkspaceStore(runtime.StateDirectory);
                var savedBeforeUnlink = store.Get(runtime.Id).Value!;
                await account.Account.UnlinkAsync();
                await ui.DrainDispatchedAsyncVoidAsync();
                RequireSameRewardDocument(savedBeforeUnlink, store.Get(runtime.Id).Value!);
                // Unlink changes the installation's account state. Snapshot it separately
                // so the stale gestures must preserve the whole post-unlink directory.
                files = CompletionFiles(runtime);
                await ClickSourceControlAsync(staleSave);
                await ClickSourceControlAsync(stale);
                Require(page.Navigation.NavigationStack.OfType<CreationCompletionSourceRecoveryPage>().Single() == recovery
                    && account.CompletionRequests == requests, "Stale owner opened another recovery or dispatched AI.");
                AssertCompletionFilesUnchanged(runtime, files);
                IssuedPageLifecycle(recovery, "OnDisappearing"); ui.AssertHealthy();
                Console.WriteLine("PASS stale-owner recovery and Save gestures refused; saved bytes unchanged");

                async Task ClickSourceControlAsync(Button button)
                {
                    Console.WriteLine($"TRACE source control: {button.AutomationId} enabled={button.IsEnabled}");
                    if (!button.IsEnabled)
                    {
                        ((IButtonController)button).SendClicked();
                        await ui.DrainDispatchedAsyncVoidAsync();
                        return;
                    }
                    await ClickCompletionControlAsync(ui, button);
                }

                T Field<T>(string name) => (T)typeof(CreationCompletionPage).GetField(name,
                    BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!;
                void Refuse()
                {
                    typeof(CreationCompletionPage).GetField("_blockers", BindingFlags.Instance | BindingFlags.NonPublic)!
                        .SetValue(page, RunnerSessionCoordinator.AiTransportBlocked(new(AndroidCompletionRoundOutcome.Rejected,
                            Error: AndroidCompletionRoundError.SourceSynchronizationRequired, RequiresStatusReconciliation: true)).Blockers);
                    typeof(CreationCompletionPage).GetMethod("Refresh", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, null);
                }
            }
            finally { app.CloseWindow(window); Application.Current = previous!; }
        });
    }
}
