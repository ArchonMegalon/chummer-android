using System.Globalization;
using Chummer.Android.Native;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Infrastructure.Workspaces;
using Chummer.Presentation.Overview;
using Microsoft.Maui.Controls;

internal static partial class AfterRunAuthorityHarness
{
    internal static async Task RunQualitiesForwardAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            var culture = CultureInfo.CurrentUICulture;
            try
            {
                await VerifyQualitiesReceiptContentionAsync(contentRoot, changeOwner: false);
                await VerifyQualitiesReceiptContentionAsync(contentRoot, changeOwner: true);
                foreach (string scenario in new[] { "mundane", "sum", "magician", "load-fault",
                    "owner-b", "owner-aba", "departure", "return", "unknown", "cold-receipt" })
                {
                    CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(
                        scenario == "sum" ? "de-AT" : scenario == "load-fault" ? "es-MX" : "en-GB");
                    var owners = new ControlledLinkedOwner();
                    QualitiesForwardProbe? qualities = null;
                    QualitiesNextMagicProbe? magic = null;
                    QualitiesNextResourcesProbe? resources = null;
                    await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners,
                        creationFinalization: true, creationAttributes: true, creationSkills: true,
                        productionCreationOverview: true, qualitiesDecorator: service => qualities = new(service),
                        magicDecorator: service => magic = new(service),
                        resourcesDecorator: presenter => resources = new(presenter));
                    var before = PrepareActualFinalizationReadyContext(runtime, stopBeforeQualities: true,
                        buildMethod: scenario == "sum" ? CharacterCreationBuildMethods.SumToTen : CharacterCreationBuildMethods.Priority,
                        attributeTalent: scenario == "magician" ? CharacterCreationMagicResonanceKinds.Magician : null,
                        attributeTalentRank: "A");
                    var coordinator = runtime.Coordinator;
                    await HydrateFinalizationOwnerAsync(runtime, owners, before);
                    await coordinator.InitializeAsync();
                    await HydrateFinalizationOwnerAsync(runtime, owners, before);
                    var original = coordinator.State;
                    var authority = coordinator.LoadCreationQualities().Value!;
                    var preview = coordinator.PreviewCreationQualities(authority.Binding, [], original).Value!;
                    Require(preview.CanConfirm, "SETUP: actual Core rejected the empty legal Qualities draft.");
                    var backend = new QualitiesFeedbackBackend();
                    var journal = new CharacterCreationQualitiesCheckpointStore(backend);
                    var reviewed = CharacterCreationQualitiesCheckpoint.CreateReviewed(preview, [], Guid.NewGuid());
                    Require(journal.TryCreate(reviewed, out reviewed, out var blocker), blocker);
                    var editor = new CreationQualitiesPage(coordinator, journal);
                    var navigation = new NavigationPage(editor);
                    var review = new CreationQualitiesReviewPage(coordinator, reviewed, journal, original);
                    await navigation.PushAsync(review, animated: false);
                    var window = new Window(navigation);
                    // The managed NavigationPage has no Android handler to deliver
                    // the departure. Model it only when the reviewed page is
                    // actually covered by the next step, once per appearance.
                    navigation.PropertyChanged += (_, e) =>
                    {
                        if (e.PropertyName == nameof(NavigationPage.CurrentPage)
                            && navigation.CurrentPage is CreationResourcesPage or CreationMagicResonancePage
                            && IssuedPageField<int>(review, "_subscribed") != 0)
                            IssuedPageLifecycle(review, "OnDisappearing");
                    };
                    using var alerts = new IssuedPageAlerts(review, window);
                    await alerts.PreflightAsync();
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(review, "OnAppearing")));
                    var save = MinimalVisible(review).OfType<Button>().Single(x => x.AutomationId == "creation-qualities-confirm-draft");
                    Require(save.IsEnabled, "SETUP: Qualities review is disabled.");
                    Exception? observationFailure = null;
                    string openingText = CreationFlowStrings.Get("Qualities.Review.OpeningNext", "missing");
                    // This explicit load happens after confirmation; production overview
                    // hydration uses its own real Core reader, not this probe.
                    magic!.BeforeLoad = () =>
                    {
                        Require(SynchronizationContext.Current != ui, "Next-step preparation blocked the UI.");
                        if (scenario is "load-fault" or "cold-receipt") throw new IOException("synthetic-next-read-failure");
                        var observed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                        ui.Post(_ =>
                        {
                            try
                            {
                                Require(!save.IsEnabled && save.Text == openingText,
                                    "Saved Qualities lacks visible continuation feedback: " + save.Text + " expected " + openingText);
                                ((IButtonController)save).SendClicked();
                                if (scenario is "owner-b" or "owner-aba") owners.Set(ContactsOwnerB);
                                if (scenario == "owner-aba") owners.Set(ContactsOwnerA);
                                if (scenario is "departure" or "return") IssuedPageLifecycle(review, "OnDisappearing");
                                if (scenario == "return") IssuedPageLifecycle(review, "OnAppearing");
                                observed.SetResult();
                            }
                            catch (Exception error) { observationFailure = error; observed.SetException(error); }
                        }, null);
                        Require(observed.Task.Wait(TimeSpan.FromSeconds(5)), "Next read prevented UI feedback.");
                        observed.Task.GetAwaiter().GetResult();
                    };
                    if (scenario == "unknown") qualities!.AfterConfirm = () => throw new IOException("synthetic-result-loss");
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)save).SendClicked()));
                    if (observationFailure is not null) throw observationFailure;
                    magic.BeforeLoad = null;
                    var saved = new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!;
                    Require(qualities!.ConfirmCalls == 1 && saved.ContentRevision == before.ContentRevision + 1
                        && saved.SavedRevision == saved.ContentRevision, "Qualities did not save exactly once.");
                    bool advanced = scenario is "mundane" or "sum" or "magician";
                    if (advanced)
                    {
                        Require(navigation.Navigation.NavigationStack.Last() is CreationMagicResonancePage == (scenario == "magician")
                            && navigation.Navigation.NavigationStack.Last() is CreationResourcesPage == (scenario != "magician"), $"Qualities did not open the applicable next step: {scenario}, "
                            + $"top={navigation.Navigation.NavigationStack.Last()?.GetType().Name}, "
                            + $"magic={magic.LoadCalls}, resources={resources?.LoadCalls}, alerts={alerts.Titles.Count}.");
                        Require(!navigation.Navigation.NavigationStack.Contains(review),
                            $"Review was not removed on {scenario}. Appearance generation "
                            + IssuedPageField<long>(review, "_appearanceGeneration")
                            + ", subscribed " + IssuedPageField<int>(review, "_subscribed"));
                        Require(!journal.TryRead(out _, out _), "Verified forward navigation left the Applied claim locked.");
                        var next = (NativePageBase)navigation.Navigation.NavigationStack.Last();
                        int magicLoads = magic.LoadCalls, resourceLoads = resources!.LoadCalls;
                        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(next, "OnAppearing")));
                        Require(magic.LoadCalls == magicLoads && resources.LoadCalls == resourceLoads,
                            "Next-page appearance discarded its exact one-use read.");
                        Require(MinimalVisible(next).OfType<Button>().Any(x => x.IsEnabled),
                            "Next page rendered no usable action.");
                        IssuedPageLifecycle(next, "OnDisappearing");
                        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(next, "OnAppearing")));
                        Require(scenario == "magician" ? magic.LoadCalls == magicLoads + 1
                            : resources.LoadCalls == resourceLoads + 1, "Re-entry reused a consumed next-step read.");
                        IssuedPageLifecycle(next, "OnDisappearing");
                        await navigation.PopAsync(animated: false);
                        Require(ReferenceEquals(navigation.Navigation.NavigationStack.Last(), editor),
                            "Back returned to the consumed Qualities review.");
                    }
                    else
                    {
                        Require(ReferenceEquals(navigation.Navigation.NavigationStack.Last(), review),
                            "Failed, stale or uncertain continuation stole navigation.");
                        Require(journal.TryRead(out var retained, out _)
                            && retained.Phase == (scenario == "unknown"
                                ? CharacterCreationQualitiesCheckpointPhase.Applying : CharacterCreationQualitiesCheckpointPhase.Applied),
                            "Failed continuation discarded a recovery claim.");
                    }
                    if (scenario is "load-fault" or "cold-receipt")
                    {
                        Require(MinimalVisibleText(review).Contains(CreationFlowStrings.Get("Qualities.Review.SavedRecovery", "missing")),
                            "A next-read failure hid the successful save.");
                        if (scenario == "cold-receipt")
                        {
                            IssuedPageLifecycle(review, "OnDisappearing");
                            await HydrateFinalizationOwnerAsync(runtime, owners, saved);
                            var reopenedJournal = new CharacterCreationQualitiesCheckpointStore(backend);
                            Require(reopenedJournal.TryRead(out var applied, out _), "Cold journal lost the saved claim.");
                            var receiptPage = new CreationQualitiesReceiptPage(coordinator, applied, applied.Receipt!, reopenedJournal);
                            await navigation.PushAsync(receiptPage, animated: false);
                            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(receiptPage, "OnAppearing")));
                            var resume = MinimalVisible(receiptPage).OfType<Button>().Single(x => x.AutomationId == "creation-qualities-receipt-acknowledge");
                            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)resume).SendClicked()));
                        }
                        else
                        {
                            var retry = review.ToolbarItems.Single(item => item.AutomationId == "creation-review-next-action");
                            var command = retry.Command ?? throw new InvalidOperationException("Missing saved review Continue command.");
                            Require(command.CanExecute(retry.CommandParameter), "Saved review retained a disabled read-only Continue button.");
                            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => command.Execute(retry.CommandParameter)));
                        }
                        Require(navigation.Navigation.NavigationStack.Last() is CreationResourcesPage
                            && !journal.TryRead(out _, out _), "Read-only retry/recovery did not advance.");
                    }
                    if (scenario == "unknown") Require(magic.LoadCalls == 0, "Uncertain save advanced without receipt.");
                    ((IButtonController)save).SendClicked();
                    Require(qualities.ConfirmCalls == 1 && resources!.ConfirmCalls == 0
                        && magic.ConfirmCalls == 0 && alerts.Titles.Count == 0,
                        "Continuation replayed a mutation or exposed a raw error.");
                    if (scenario == "mundane")
                        AssertCompositeQualitiesPhoneProjection(coordinator, coordinator.LoadCreationQualities().Value!,
                            saved.Document.AuxiliaryState.CharacterCreationQualitiesReceipts!.Last());
                    RequireSameRewardDocument(saved, new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!);
                    if (IssuedPageField<int>(review, "_subscribed") != 0)
                        IssuedPageLifecycle(review, "OnDisappearing");
                    Console.WriteLine("PASS Qualities forward: " + scenario);
                }
            }
            finally { CultureInfo.CurrentUICulture = culture; }
        });
    }

    private static async Task VerifyQualitiesReceiptContentionAsync(string contentRoot, bool changeOwner)
    {
        var account = new Chummer.Android.Platform.AndroidAccountLinkService(null!, null!, null!, null!);
        var owners = new AndroidAccountOwnerContextAccessor(account);
        var credentials = (SemaphoreSlim)account.GetType().GetField("_credentialCommitGate",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(account)!;
        credentials.Wait();
        try { account.OwnerAuthority.PublishLocal(); }
        finally { credentials.Release(); }

        QualitiesForwardProbe? probe = null;
        await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners,
            creationPrerequisite: true, creationFinalization: true, creationAttributes: true, creationSkills: true,
            productionCreationOverview: true, qualitiesDecorator: inner => probe = new(inner));
        var coordinator = runtime.Coordinator;
        await coordinator.InitializeAsync();
        await AccountStartupTask(coordinator).WaitAsync(TimeSpan.FromSeconds(10));
        var before = PrepareActualFinalizationReadyContext(runtime, stopBeforeQualities: true);
        await runtime.Shell.InitializeAsync(default);
        await runtime.Presenter.InitializeAsync(default);
        await runtime.Presenter.LoadAsync(before.Id, default);
        var original = coordinator.State;
        var state = coordinator.LoadCreationQualities().Value!;
        var preview = coordinator.PreviewCreationQualities(state.Binding, [], original).Value!;
        var journal = new CharacterCreationQualitiesCheckpointStore(new QualitiesFeedbackBackend());
        var reviewed = CharacterCreationQualitiesCheckpoint.CreateReviewed(preview, [], Guid.NewGuid());
        Require(journal.TryCreate(reviewed, out reviewed, out var blocker), blocker);
        Require(journal.TryBeginApply(CharacterCreationQualitiesCheckpointCas.From(reviewed),
            out var applying, out blocker), blocker);

        // A metadata writer takes the real owner gate between the one durable write
        // and its first receipt read. Never ask Core to confirm the same intent again.
        var reading = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        bool held = false;
        probe!.AfterConfirm = () =>
        {
            Require(held = credentials.Wait(0), "Expected an idle owner gate after Qualities confirm.");
            probe.BeforeLoad = () => reading.TrySetResult();
        };
        var confirmation = coordinator.ConfirmCreationQualitiesAsync(applying, display: original);
        Task<IDisposable>? pause = null;
        bool scheduled;
        try
        {
            await reading.Task.WaitAsync(TimeSpan.FromSeconds(30));
            // The verification read must own the scheduling slot while waiting
            // for credentials. Observe that fact without a timing assumption.
            pause = owners.PauseScheduledReadsAsync(default);
            scheduled = !pause.IsCompleted;
            if (changeOwner)
            {
                account.OwnerAuthority.Invalidate();
                account.OwnerAuthority.PublishLocal();
            }
        }
        finally
        {
            if (held) credentials.Release();
            if (pause is not null) (await pause.WaitAsync(TimeSpan.FromSeconds(30))).Dispose();
        }

        var result = await confirmation.WaitAsync(TimeSpan.FromSeconds(60));
        var saved = new FileWorkspaceStore(runtime.StateDirectory).Get(before.Id).Value!;
        var receipt = saved.Document.AuxiliaryState.CharacterCreationQualitiesReceipts!.Single();
        Require(probe.ConfirmCalls == 1 && saved.ContentRevision == before.ContentRevision + 1
            && saved.SavedRevision == saved.ContentRevision && receipt.TransactionId == applying.TransactionId,
            "Receipt contention lost or repeated the one Qualities save.");
        if (changeOwner)
            Require(!result.MutationOutcomeKnown && result.Receipt is null && result.RefreshedState is null,
                "A later owner generation received the previous owner's confirmation.");
        else
            Require(result.MutationOutcomeKnown && result.Receipt?.TransactionId == receipt.TransactionId
                && result.RefreshedState is not null && result.Blockers.Count == 0,
                "Same-owner contention lost the saved Qualities receipt. " + string.Join(", ", result.Blockers));
        Require(scheduled, "Receipt verification bypassed the scheduled owner read.");
        Console.WriteLine("PASS Qualities receipt contention, changed owner=" + changeOwner);
    }

    private static void AssertCompositeQualitiesPhoneProjection(RunnerSessionCoordinator coordinator,
        CharacterCreationQualitiesState ordinary, CharacterCreationQualitiesDraftReceipt historicalReceipt)
    {
        var overview = coordinator.State;
        Require(ordinary.PendingDraft is { SelectedOptionIds.Count: 0 }
            && CreationQualitiesPhoneAuthority.IsReady(ordinary, overview),
            "SETUP: ordinary saved quality authority is unavailable.");
        string guts = ordinary.Authority.Options.Single(option => option.Name == "Guts").OptionId;
        var evaluated = CharacterCreationQualitiesRules.Evaluate(new(ordinary.Binding, ordinary.Authority, [guts]));
        Require(evaluated.CanConfirm, "SETUP: Core must admit Guts in the saved fixture.");

        // Synthetic transport projections exercise only Android's trust boundary.
        // These review markers are not Core save receipts or composite integration evidence.
        string baselineReview = "sha256:" + new string('a', 64);
        string editedReview = "sha256:" + new string('b', 64);
        var baseline = SealPreview(evaluated with { CompositeReviewDigest = baselineReview });
        var older = ordinary.PendingDraft! with
        {
            AttributesDraftRevision = ordinary.Binding.AttributesDraftRevision - 1,
            AttributesDraftDigest = "sha256:" + new string('c', 64)
        };
        older = older with { DraftDigest = CharacterCreationQualitiesRules.ComputeDraftDigest(older) };
        foreach (var pending in new CharacterCreationQualitiesDraft?[] { null, older })
        {
            var state = SealState(ordinary with { PendingDraft = pending, Preview = baseline });
            var draft = new CreationQualitiesPhoneDraft();
            Require(CreationQualitiesPhoneAuthority.IsReady(state, overview) && draft.Bind(state, overview)
                && draft.SelectedOptionIds.SequenceEqual([guts]) && ReferenceEquals(draft.Preview, baseline),
                "A marked composite lost Guts to its absent or historical ordinary draft.");
            var editor = CreationQualitiesPhoneAuthority.ProjectEditor(state, overview);
            Require(editor.SelectedOptionIds.SequenceEqual([guts]) && ReferenceEquals(editor.Preview, baseline),
                "The editor dropped a saved composite choice or replaced its exact Core preview.");
            Require(draft.AvailableOptions(state, overview, editor, default).Any(option => option.OptionId == guts),
                "The selected composite quality disappeared from the editable catalog.");
            var copied = draft.Copy();
            Require(copied.Matches(state, overview) && copied.IsSelected(guts),
                "Appearance preparation lost the saved composite selection.");

            // Exercise the page's actual Back predicate without issuing another read.
            var page = new CreationQualitiesPage(coordinator,
                new CharacterCreationQualitiesCheckpointStore(new QualitiesFeedbackBackend()));
            const System.Reflection.BindingFlags fields = System.Reflection.BindingFlags.NonPublic
                | System.Reflection.BindingFlags.Instance;
            typeof(CreationQualitiesPage).GetField("_loaded", fields)!.SetValue(page,
                new CharacterCreationFoundationResult<CharacterCreationQualitiesState>(
                    CharacterCreationFoundationOutcomes.Success, state, []));
            typeof(CreationQualitiesPage).GetField("_draft", fields)!.SetValue(page, draft);
            var canGoPrevious = (Func<bool>)typeof(NativePageBase).GetField("_reviewPreviousAllowed", fields)!.GetValue(page)!;
            Require(canGoPrevious(), "Saved composite choices were mistaken for unsaved edits on Back.");

            var edited = SealPreview(CharacterCreationQualitiesRules.Evaluate(new(state.Binding, state.Authority, []))
                with { CompositeReviewDigest = editedReview });
            var result = new CharacterCreationFoundationResult<CharacterCreationQualitiesPreview>(
                CharacterCreationFoundationOutcomes.Success, edited, []);
            Require(edited.CompositeReviewDigest != baseline.CompositeReviewDigest
                && draft.TryAdopt(state, overview, result, [])
                && CreationQualitiesPhoneAuthority.CanConfirmPreview(state, overview, edited, [])
                && !canGoPrevious(),
                "A distinct edited composite review was rejected or treated as already saved.");
            Require(draft.TryAdopt(state, overview,
                    new(CharacterCreationFoundationOutcomes.Success, baseline, []), [guts]) && canGoPrevious(),
                "Returning to the exact saved composite choices did not restore Back navigation.");

            var checkpoint = CharacterCreationQualitiesCheckpoint.CreateReviewed(edited, [], Guid.NewGuid());
            var backend = new QualitiesFeedbackBackend();
            var journal = new CharacterCreationQualitiesCheckpointStore(backend);
            Require(journal.TryCreate(checkpoint, out checkpoint, out var blocker), blocker);
            Require(new CharacterCreationQualitiesCheckpointStore(backend).TryRead(out var reopened, out blocker)
                && reopened.OwnsExactReview(state, overview)
                && CreationQualitiesPhoneAuthority.CanonicallyEquals(reopened.Preview, edited),
                "A composite checkpoint could not resume its own distinct exact review: " + blocker);
            Require(journal.TryBeginApply(CharacterCreationQualitiesCheckpointCas.From(reopened), out var applying, out blocker)
                && CreationQualitiesPhoneAuthority.TryCreatePlan(applying.Preview, applying.SelectedOptionIds,
                    applying.IdempotencyKey, applying.TransactionId, out var plan)
                && plan.PreviewDigest == edited.PreviewDigest,
                "Composite confirmation lost the reviewed digest before the Applying checkpoint: " + blocker);
            Require(!journal.TryRecordApplied(CharacterCreationQualitiesCheckpointCas.From(applying), historicalReceipt,
                    out _, out _)
                && !CreationQualitiesPhoneAuthority.ReceiptMatchesPersistedState(applying, historicalReceipt, state),
                "A historical ordinary receipt was relabeled as the edited composite save.");

            foreach (var invalid in new[]
            {
                edited with { CompositeReviewDigest = null },
                edited with { CompositeReviewDigest = "" },
                edited with { CompositeReviewDigest = "not-a-review-digest" },
                edited with { Binding = edited.Binding with { ContentRevision = edited.Binding.ContentRevision + 1 } },
                edited with { Binding = edited.Binding with { AuxiliaryStateDigest = new string('d', 64) } },
                edited with { AuthorityDigest = "sha256:" + new string('e', 64) },
                edited with { KarmaRemaining = edited.KarmaRemaining + 1 },
                edited with { PositiveQualityBudget = edited.PositiveQualityBudget with { Used = 1 } },
                edited with { RequiresExplicitConfirmation = false }
            })
            {
                var sealedInvalid = SealPreview(invalid);
                var rejected = new CharacterCreationFoundationResult<CharacterCreationQualitiesPreview>(
                    CharacterCreationFoundationOutcomes.Success, sealedInvalid, []);
                Require(!draft.TryAdopt(state, overview, rejected, [])
                    && !CreationQualitiesPhoneAuthority.CanConfirmPreview(state, overview, sealedInvalid, [])
                    && !CharacterCreationQualitiesCheckpoint.CreateReviewed(sealedInvalid, [], Guid.NewGuid())
                        .OwnsExactReview(state, overview)
                    && draft.IsSelected(guts),
                    "An inconsistent re-sealed composite preview changed the draft or enabled confirmation.");
            }
            var changedDigest = edited with { CompositeReviewDigest = baselineReview };
            Require(!CreationQualitiesPhoneAuthority.CanDisplayPreview(state, overview,
                    new(CharacterCreationFoundationOutcomes.Success, changedDigest, []), []),
                "An altered composite binding retained admission under its old preview digest.");

            foreach (var invalid in new[]
            {
                baseline with { CompositeReviewDigest = null },
                baseline with { CompositeReviewDigest = "" },
                baseline with { Binding = baseline.Binding with { AttributesDraftDigest = older.AttributesDraftDigest } },
                baseline with { Selections = [baseline.Selections.Single() with
                    { KarmaCost = baseline.Selections.Single().KarmaCost + 1 }] },
                baseline with { KarmaRemaining = baseline.KarmaRemaining + 1 },
                baseline with { CanConfirm = false }
            })
            {
                var rejected = SealState(state with { Preview = SealPreview(invalid) });
                Require(!CreationQualitiesPhoneAuthority.IsReady(rejected, overview)
                    && !new CreationQualitiesPhoneDraft().Bind(rejected, overview),
                    "A missing or inconsistent composite baseline binding bypassed exact-state checks.");
            }
            Require(!CreationQualitiesPhoneAuthority.IsReady(state with { Preview = baseline with
                { CompositeReviewDigest = editedReview } }, overview)
                && !CreationQualitiesPhoneAuthority.IsReady(state with { SnapshotDigest = ordinary.SnapshotDigest }, overview)
                && !CreationQualitiesPhoneAuthority.IsReady(state, overview with
                {
                    Session = overview.Session with
                    {
                        OpenWorkspaces = overview.Session.OpenWorkspaces.Select(workspace =>
                            workspace.Id == overview.WorkspaceId
                                ? workspace with { ContentRevision = workspace.ContentRevision + 1 }
                                : workspace).ToArray()
                    }
                }),
                "An altered composite or stale display retained exact-state admission.");
        }

        Require(CreationQualitiesPhoneAuthority.IsReady(ordinary, overview)
            && !CreationQualitiesPhoneAuthority.CanConfirmPreview(ordinary, overview, baseline, [guts])
            && !CreationQualitiesPhoneAuthority.IsReady(SealState(ordinary with { Preview = evaluated }), overview),
            "The composite exception relaxed the ordinary pending-draft or unmarked-preview boundary.");
        var ordinaryDraft = new CreationQualitiesPhoneDraft();
        Require(ordinaryDraft.Bind(ordinary, overview) && ordinaryDraft.SelectedOptionIds.Count == 0
            && CreationQualitiesPhoneAuthority.ProjectEditor(ordinary, overview).SelectedOptionIds.Count == 0,
            "Ordinary saved selections no longer project unchanged.");
        Console.WriteLine("PASS composite quality phone projection: saved Guts, absent/stale ordinary draft, exact preview/editor/Back, distinct edited review, checkpoint custody, tamper rejection, historical receipt isolation");

        static CharacterCreationQualitiesPreview SealPreview(CharacterCreationQualitiesPreview preview)
            => preview with { PreviewDigest = CharacterCreationQualitiesRules.ComputePreviewDigest(preview) };
        static CharacterCreationQualitiesState SealState(CharacterCreationQualitiesState state)
            => state with { SnapshotDigest = CharacterCreationQualitiesRules.ComputeStateDigest(state) };
    }

    private sealed class QualitiesNextMagicProbe(IOwnerBoundCharacterCreationMagicResonanceService inner)
        : IOwnerBoundCharacterCreationMagicResonanceService
    {
        public Action? BeforeLoad;
        public int LoadCalls, ConfirmCalls;
        public CharacterCreationFoundationResult<CharacterCreationMagicResonanceState> Load(OwnerContextStamp owner, CharacterCreationMagicResonanceLoadRequest request)
        { LoadCalls++; BeforeLoad?.Invoke(); return inner.Load(owner, request); }
        public CharacterCreationFoundationResult<CharacterCreationMagicResonancePreview> Preview(OwnerContextStamp owner, CharacterCreationMagicResonancePreviewRequest request)
            => inner.Preview(owner, request);
        public CharacterCreationFoundationResult<CharacterCreationMagicResonanceReceipt> Confirm(OwnerContextStamp owner, CharacterCreationMagicResonanceConfirmRequest request)
        { ConfirmCalls++; return inner.Confirm(owner, request); }
    }

    private sealed class QualitiesNextResourcesProbe(ICharacterCreationResourcesInteractionPresenter inner)
        : ICharacterCreationResourcesInteractionPresenter
    {
        public int LoadCalls, ConfirmCalls;
        public CharacterCreationResourcesInteractionLoadResult Load(CharacterOverviewState display)
        { LoadCalls++; return inner.Load(display); }
        public CharacterCreationResourcesInteractionPrepareResult Prepare(CharacterOverviewState display, string optionId)
            => inner.Prepare(display, optionId);
        public CharacterCreationResourcesInteractionConfirmResult Confirm(CharacterOverviewState display, CharacterCreationResourcesConfirmation confirmation)
        { ConfirmCalls++; return inner.Confirm(display, confirmation); }
        public CharacterCreationResourcesInteractionReceiptLookupResult LookupReceipt(CharacterOverviewState display, string idempotencyKey)
            => inner.LookupReceipt(display, idempotencyKey);
    }
}
