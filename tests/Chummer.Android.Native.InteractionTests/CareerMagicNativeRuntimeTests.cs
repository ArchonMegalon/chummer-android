using System.Globalization;
using System.Reflection;
using Chummer.Android.Native;
using Chummer.Application.Characters;
using Chummer.Application.Workspaces;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Owners;
using Chummer.Contracts.Workspaces;
using Chummer.Infrastructure.Workspaces;
using Microsoft.Maui.Controls;
using Microsoft.Extensions.DependencyInjection;

internal static partial class AfterRunAuthorityHarness
{
    // Existing native harness, actual page lifecycle/pickers/buttons/coordinator/refresh.
    // Transactions below are explicit controlled doubles. These tests DO NOT establish
    // Core power/initiation execution correctness, store receipt persistence, or device behavior.
    internal static async Task RunCareerMagicNativeAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            foreach (string scenario in new[] { "power", "way-discount", "initiation", "initiation-reentry", "initiation-retry", "insufficient-pp", "insufficient-karma",
                "initiation-cancel", "submersion-cancel", "initiation-owner", "initiation-owner-aba", "initiation-revision", "initiation-double-tap",
                "owner", "owner-aba", "runner-return", "revision", "unknown", "unknown-way-discount", "unknown-initiation", "unknown-metamagic", "not-written", "double-tap", "cancel", "campaign", "mundane", "read-fault",
                "refresh-fault", "unknown-refresh-fault", "error-without-pending",
                "missing-binding", "stale-binding", "denied", "receipt-mismatch", "lookup-conflict", "lookup-corrupt", "lookup-missing", "pending-corrupt" })
            {
                var previousCulture = CultureInfo.CurrentUICulture;
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(scenario == "initiation" ? "de-AT" : "en-GB");
                try
                {
                    var owners = new ControlledLinkedOwner();
                    await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners);
                    await runtime.Coordinator.InitializeAsync();
                    await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
                    await runtime.LoadRunnerAsync();
                    if (scenario == "power") VerifyMagicComposition(runtime, owners);
                    var tx = new MagicInteractionTransactions(runtime, owners, scenario);
                    if (scenario == "unknown-metamagic")
                    {
                        using var stream = typeof(AfterRunAuthorityHarness).Assembly.GetManifestResourceStream("Sr5InitiationOwnedEffects.json")!;
                        var fixture = System.Text.Json.JsonSerializer.Deserialize<InitiationEffectsFixture>(stream)!;
                        tx.InitiationPresentation = q => q with
                        {
                            CurrentGrade = fixture.CurrentGrade, NextGrade = fixture.NextGrade,
                            KarmaBefore = fixture.KarmaBefore, KarmaCost = fixture.KarmaCost,
                            Benefits = [fixture.SelectedBenefit], RecompiledMetamagics = fixture.RecompiledMetamagics,
                            Blockers = q.Blockers.Where(x => x != "benefit_required")
                                .Concat(q.Selection.BenefitSourceId == fixture.SelectedBenefit.SourceId ? [] : new[] { "benefit_required" }).ToArray()
                        };
                    }
                    var directory = Path.Combine(runtime.StateDirectory, "magic-ui-test-recovery");
                    var journal = new CareerMagicPendingStore(directory);
                    SetMagicDependency(runtime.Coordinator, "_careerMagicTransactions", tx);
                    SetMagicDependency(runtime.Coordinator, "_careerMagicPendingStore", journal);
                    if (scenario == "error-without-pending")
                    {
                        runtime.Presenter.GetType().GetProperty("State")!.SetValue(runtime.Presenter,
                            runtime.Presenter.State with { Error = "Controlled error before opening Magic." });
                        Require(runtime.Coordinator.State.Error is not null && !runtime.Coordinator.State.IsDirty,
                            "SETUP: failed to create the clean error state.");
                    }
                    if (scenario == "pending-corrupt")
                    {
                        Directory.CreateDirectory(directory);
                        File.WriteAllText(Path.Combine(directory,
                            CharacterCareerInitiationRules.Hash(owners.Capture().Owner.NormalizedValue + "\0" + runtime.Id.Value) + ".json"), "{");
                    }
                    var root = new ContentPage();
                    var navigation = new NavigationPage(root);
                    var page = new CareerMagicPage(runtime.Coordinator);
                    await navigation.PushAsync(page, animated: false);
                    var window = new Window(navigation);
                    using var alerts = new IssuedPageAlerts(page, window);
                    await alerts.PreflightAsync();
                    Button? priorLoadCancel = null;
                    if (scenario is "double-tap" or "initiation-double-tap")
                    {
                        using var resumeOpening = new ManualResetEventSlim();
                        var openingRead = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                        tx.AfterRead = () =>
                        {
                            openingRead.TrySetResult();
                            Require(resumeOpening.Wait(TimeSpan.FromSeconds(10)), "Opening read was never released.");
                        };
                        var opening = ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
                        try
                        {
                            await openingRead.Task.WaitAsync(TimeSpan.FromSeconds(10));
                            priorLoadCancel = Button("career-magic-cancel-loading");
                        }
                        finally
                        {
                            tx.AfterRead = null;
                            resumeOpening.Set();
                            await JoinIssuedPageAsync(opening);
                        }
                    }
                    else await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                    Button Button(string id) => MinimalVisible(page).OfType<Button>().Single(x => x.AutomationId == id);
                    Task Click(string id) => JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)Button(id)).SendClicked()));
                    async Task Pick(string id, int index)
                    {
                        MinimalVisible(page).OfType<Picker>().Single(x => x.AutomationId == id).SelectedIndex = index;
                        await ui.DrainDispatchedAsyncVoidAsync();
                    }
                    bool Has(string id) => MinimalVisible(page).OfType<VisualElement>().Any(x => x.AutomationId == id);
                    if (scenario == "error-without-pending")
                    {
                        Require(Has("career-magic-reload"), "Presenter error has no retry.");
                        await Click("career-magic-reload");
                        Require(!Has("career-magic-power") && !Has("career-magic-initiation") && !Has("career-magic-recover")
                            && tx.Reads == 0 && tx.Commits == 0 && tx.Lookups.Count == 0 && journal.Read(owners.Capture(), runtime.Id) is null,
                            "Presenter error without pending intent admitted a catalog or transaction.");
                        IssuedPageLifecycle(page, "OnDisappearing"); continue;
                    }
                    if (scenario is "campaign" or "mundane")
                    {
                        Require(!Has("career-magic-power") && !Has("career-magic-initiation"), "Inapplicable/unauthorized runner offered spend.");
                        Require(tx.Commits == 0, "Opening Magic mutated a runner.");
                        if (scenario == "campaign")
                            Require(MinimalVisibleText(page).Contains("Existing power"), "Campaign denial hid an owned power.");
                        IssuedPageLifecycle(page, "OnDisappearing"); continue;
                    }
                    if (scenario == "pending-corrupt")
                    {
                        Require(Has("career-magic-reload") && !Has("career-magic-power"), "Corrupt intent allowed fresh spend.");
                        await Click("career-magic-reload");
                        Require(!Has("career-magic-power") && tx.Commits == 0, "Retry treated corrupt intent as absent.");
                        IssuedPageLifecycle(page, "OnDisappearing"); continue;
                    }
                    if (scenario == "read-fault")
                    {
                        Require(Has("career-magic-reload"), "Read failure has no retry.");
                        tx.FailRead = false;
                        await Click("career-magic-reload");
                        Require(Has("career-magic-power"), "Retry did not load actual controls.");
                        IssuedPageLifecycle(page, "OnDisappearing"); continue;
                    }
                    if (scenario == "insufficient-pp")
                    {
                        Require(!Has("career-magic-power") && !Has("career-magic-confirm"), "Unaffordable PP target was selectable.");
                        Require(MinimalVisibleText(page).Contains("Existing power"), "Restricted existing power disappeared.");
                        IssuedPageLifecycle(page, "OnDisappearing"); continue;
                    }
                    bool submersion = scenario == "submersion-cancel";
                    bool initiationConfirmation = submersion || scenario is "initiation-cancel" or "initiation-owner" or "initiation-owner-aba"
                        or "initiation-revision" or "initiation-double-tap";
                    bool initiation = initiationConfirmation || scenario is "initiation" or "initiation-reentry" or "initiation-retry" or "insufficient-karma" or "unknown-initiation" or "unknown-metamagic";
                    if (submersion)
                    {
                        Require(page.Title == "Resonance" && Button("career-magic-initiation").Text == "Submersion"
                            && !Has("career-magic-power"), "SETUP: Technomancer did not open the Resonance family.");
                        await Click("career-magic-initiation");
                        Require(Has("career-submersion-mode") && !Has("career-magic-review-initiation")
                            && !Has("career-magic-confirm"), "Submersion defaulted an admitted choice.");
                        tx.InitiationPresentation = _ => throw new IOException("Interrupted Submersion mode read.");
                        await Pick("career-submersion-mode", 1);
                        Require(Has("career-magic-retry-quote") && !Has("career-magic-review-initiation"),
                            "Failed grade-only read reused the previous Submersion quote.");
                        tx.InitiationPresentation = null;
                        await Click("career-magic-retry-quote");
                        Require(tx.InitiationSelections.Last() == new CharacterCareerInitiationSelection(Guid.Empty)
                            { Mode = CharacterCareerInitiationMode.GradeOnly }
                            && !Has("career-magic-benefit") && !Has("career-magic-obligations")
                            && Button("career-magic-review-initiation").Text == "Review Submersion",
                            "Explicit grade-only Submersion did not produce the supported review choice.");
                        await Click("career-magic-review-initiation");
                    }
                    else if (initiation)
                    {
                        await Click("career-magic-initiation");
                        Require(!Has("career-magic-review-initiation"), "Initiation defaulted a hidden benefit.");
                        await Pick("career-magic-benefit", 0);
                        Require(!Has("career-magic-review-initiation"), "Training obligations were implicitly accepted.");
                        if (scenario == "initiation-retry")
                        {
                            CheckBox Checkbox(string id) => MinimalVisible(page).OfType<CheckBox>().Single(x => x.AutomationId == id);
                            int reads = tx.Reads;
                            var benefit = tx.InitiationSelections.Last().BenefitSourceId;
                            tx.InitiationPresentation = _ => throw new IOException("Controlled quote read failure.");
                            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => Checkbox("career-magic-adjustment-group").IsChecked = true));
                            var oldRetry = Button("career-magic-retry-quote");
                            var requested = tx.InitiationSelections.Last();
                            Require(benefit != Guid.Empty && requested.BenefitSourceId == benefit && requested.Group
                                && !Has("career-magic-confirm") && !Has("career-magic-review-initiation") && !Has("career-magic-reload"),
                                "A failed refresh offered an old quote or discarded the changed selection.");

                            // Cancel the next read while the authority is still producing its response.
                            using var release = new ManualResetEventSlim();
                            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                            tx.InitiationPresentation = q =>
                            {
                                entered.TrySetResult();
                                Require(release.Wait(TimeSpan.FromSeconds(10)), "Quote read was never released.");
                                return q;
                            };
                            var loading = ui.BeginAsyncVoid(() => ((IButtonController)oldRetry).SendClicked());
                            try
                            {
                                await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                                var stop = Button("career-magic-cancel-loading");
                                ((IButtonController)stop).SendClicked();
                                Require(!stop.IsEnabled && Has("career-magic-read-back") && !Has("career-magic-retry-quote"),
                                    "A canceled quote must acknowledge cancellation before Core returns.");
                            }
                            finally
                            {
                                release.Set();
                                await JoinIssuedPageAsync(loading);
                                tx.InitiationPresentation = null;
                            }
                            Require(Has("career-magic-retry-quote") && !Has("career-magic-benefit") && !Has("career-magic-confirm"),
                                "The late response from a canceled quote was displayed.");
                            int count = tx.InitiationSelections.Count;
                            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)oldRetry).SendClicked()));
                            Require(tx.InitiationSelections.Count == count, "A retired Retry control read another quote.");
                            await Click("career-magic-retry-quote");
                            Require(tx.Reads == reads && tx.InitiationSelections.Count == count + 1
                                && tx.InitiationSelections.TakeLast(3).All(x => x == requested)
                                && Checkbox("career-magic-adjustment-group").IsChecked
                                && MinimalVisible(page).OfType<Picker>().Single(x => x.AutomationId == "career-magic-benefit").SelectedIndex == 0,
                                "Retry did not keep the selected benefit and group adjustment on the same screen.");

                            tx.InitiationPresentation = _ => throw new IOException("Interrupted agreement check.");
                            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => Checkbox("career-magic-obligations").IsChecked = true));
                            tx.InitiationPresentation = null;
                            await Click("career-magic-retry-quote");
                            Require(tx.InitiationSelections.Last() == requested && !Checkbox("career-magic-obligations").IsChecked
                                && !Has("career-magic-review-initiation"), "Retry silently accepted the new quote's obligations.");
                            tx.InitiationPresentation = q => q with { Selection = q.Selection with { Group = false } };
                            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => Checkbox("career-magic-obligations").IsChecked = true));
                            Require(Has("career-magic-reload") && !Has("career-magic-retry-quote") && !Has("career-magic-review-initiation")
                                && !Has("career-magic-confirm") && tx.InitiationSelections.Count == count + 4
                                && tx.Commits == 0 && journal.Read(owners.Capture(), runtime.Id) is null,
                                "A mismatching quote allowed another retry, review or write.");
                            Console.WriteLine("PASS career-magic/initiation-retry: interrupted choices retained, consent reset and mismatched response refused (UI double)");
                            IssuedPageLifecycle(page, "OnDisappearing"); continue;
                        }
                        if (scenario == "unknown-initiation")
                            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => MinimalVisible(page).OfType<CheckBox>()
                                .Single(x => x.AutomationId == "career-magic-adjustment-schooling").IsChecked = true));
                        if (scenario == "initiation-reentry")
                        {
                            CheckBox Check(string id) => MinimalVisible(page).OfType<CheckBox>().Single(x => x.AutomationId == id);
                            Task CheckAsync(string id, bool value) => JoinIssuedPageAsync(ui.BeginAsyncVoid(() => Check(id).IsChecked = value));
                            string[] adjustments = ["group", "ordeal", "schooling"];
                            foreach (string adjustment in adjustments)
                            {
                                Require(Check("career-magic-adjustment-" + adjustment).IsEnabled, "SETUP: adjustment is unavailable.");
                                await CheckAsync("career-magic-adjustment-" + adjustment, true);
                            }
                            await CheckAsync("career-magic-obligations", true);
                            var previous = tx.InitiationSelections.Last();
                            Require(previous.BenefitSourceId != Guid.Empty && previous.Group && previous.Ordeal
                                && previous.Schooling && previous.AcceptObligations && Has("career-magic-review-initiation"),
                                "SETUP: real controls did not retain the initial benefit, adjustments and obligations.");
                            await Click("career-magic-back");
                            Require(Has("career-magic-initiation") && !Has("career-magic-benefit"),
                                "Back did not return to Magic.");
                            await Click("career-magic-initiation");
                            void RequireEmptyChoices()
                            {
                                Require(MinimalVisible(page).OfType<Picker>().Single(x => x.AutomationId == "career-magic-benefit").SelectedIndex == -1
                                    && adjustments.All(id => !Check("career-magic-adjustment-" + id).IsChecked)
                                    && !Has("career-magic-review-initiation") && !Has("career-magic-confirm"),
                                    "Reopened initiation restored hidden benefit/adjustments or enabled review.");
                            }
                            RequireEmptyChoices();
                            Require(!Check("career-magic-obligations").IsChecked
                                && tx.InitiationSelections.Last() == new CharacterCareerInitiationSelection(Guid.Empty),
                                "Reopened initiation did not quote an empty selection.");
                            await CheckAsync("career-magic-obligations", true);
                            RequireEmptyChoices();
                            Require(tx.InitiationSelections.Last() == new CharacterCareerInitiationSelection(Guid.Empty) { AcceptObligations = true },
                                "Accepting obligations restored the previous initiation selection.");
                            await Pick("career-magic-benefit", 0);
                            Require(!Check("career-magic-obligations").IsChecked && !Has("career-magic-review-initiation"),
                                "A fresh benefit did not require fresh obligation acceptance.");
                        }
                        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() =>
                            MinimalVisible(page).OfType<CheckBox>().Single(x => x.AutomationId == "career-magic-obligations").IsChecked = true));
                        if (scenario == "initiation-reentry")
                        {
                            var selected = tx.InitiationSelections.Last();
                            Require(selected.BenefitSourceId != Guid.Empty && selected.AcceptObligations
                                && !selected.Group && !selected.Ordeal && !selected.Schooling,
                                "Fresh initiation still carries adjustments from the previous visit.");
                        }
                        if (scenario == "insufficient-karma")
                        {
                            Require(!Has("career-magic-review-initiation") && !Has("career-magic-confirm"), "Unaffordable initiation allowed confirm.");
                            Require(MinimalVisibleText(page).Contains("not enough Karma"), "Insufficient Karma feedback missing.");
                            IssuedPageLifecycle(page, "OnDisappearing"); continue;
                        }
                        await Click("career-magic-review-initiation");
                    }
                    else
                    {
                        await Pick("career-magic-power", 0);
                        var ratings = MinimalVisible(page).OfType<Picker>().Single(x => x.AutomationId == "career-magic-rating");
                        Require(ratings.Items.Count == 2 && !MinimalVisible(page).OfType<Slider>().Any(), "Sparse legal ratings became an inferred slider.");
                        await Pick("career-magic-rating", 0);
                        await Click("career-magic-review-power");
                    }
                    if (scenario is "missing-binding" or "stale-binding")
                    {
                        Require(!Has("career-magic-confirm") && tx.Commits == 0 && tx.Reviews == 0,
                            "Missing/stale Core owner read binding survived native review.");
                        Require(MinimalVisibleText(page).Contains("This choice changed"), "Stale binding was not explained.");
                        IssuedPageLifecycle(page, "OnDisappearing"); continue;
                    }
                    if (scenario is "power" or "way-discount")
                        Require(MinimalVisibleText(page).Contains("Way discount") == (scenario == "way-discount"),
                            "The confirmation must identify the reviewed Way variant.");
                    Require(Has("career-magic-confirm"), "Valid explicit choice did not reach confirmation.");
                    if (scenario == "initiation")
                        Require(MinimalVisibleText(page).Contains("Initiationsgrad")
                            && MinimalVisibleText(page).Contains("Magie bleibt"), "German confirmation lost distinct grade/Magic copy.");
                    Require(!MinimalVisibleText(page).Contains(tx.PowerSource.ToString(), StringComparison.OrdinalIgnoreCase), "Source GUID leaked into normal UI.");
                    var reviewOwner = owners.Capture();
                    CareerMagicPending? expectedInitiation = null;
                    // Observe the review issued by actual controls; never install a plan or source authority.
                    CareerMagicReview Review() => (CareerMagicReview)typeof(CareerMagicPage)
                        .GetField("_review", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!;
                    var originalReview = Review();
                    var originalPending = new CareerMagicPending(reviewOwner, originalReview.Power, originalReview.Initiation);
                    string[] originalDetails = originalReview.Initiation is not null
                        ? MinimalVisible(page).OfType<Label>().Where(x => x.AutomationId != "career-magic-owned-effect")
                            .Select(x => x.Text).Skip(2).ToArray()
                        : MinimalVisible(page).OfType<Label>().Select(x => x.Text)
                            .Where(x => x.StartsWith("Level ", StringComparison.Ordinal) || x.StartsWith("Remaining PP ", StringComparison.Ordinal)).ToArray();
                    if (initiationConfirmation)
                    {
                        var review = Review();
                        Require(review.Power is null && review.Initiation is { } plan && plan.Quote.CanApply
                            && (submersion
                                ? plan.Quote.Family == CharacterCareerInitiationFamily.Resonance
                                    && plan.Quote.Selection == new CharacterCareerInitiationSelection(Guid.Empty)
                                    { Mode = CharacterCareerInitiationMode.GradeOnly }
                                : plan.Quote.Selection.BenefitSourceId != Guid.Empty && plan.Quote.Selection.AcceptObligations),
                            scenario + ": SETUP: confirmation lacks an explicit, admitted initiation selection.");
                        expectedInitiation = new(reviewOwner, null, review.Initiation);
                        Require(expectedInitiation.IsValid && tx.Commits == 0 && tx.Reviews == 0
                            && tx.Operation == Guid.Empty && tx.Lookups.Count == 0 && journal.Read(reviewOwner, runtime.Id) is null,
                            scenario + ": review submitted, queried or retained a transaction before confirmation.");
                    }
                    if (scenario is "initiation-cancel" or "submersion-cancel")
                    {
                        var canceledConfirm = Button("career-magic-confirm");
                        var canceledCancel = Button("career-magic-cancel-review");
                        await Click("career-magic-cancel-review");
                        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)canceledConfirm).SendClicked()));
                        Require(Review() is null && !Has("career-magic-confirm") && Has("career-magic-review-initiation") && tx.Commits == 0
                            && tx.Operation == Guid.Empty && tx.Lookups.Count == 0 && journal.Read(reviewOwner, runtime.Id) is null
                            && MinimalVisibleText(page).Contains("Canceled. Nothing was submitted."),
                            "Canceled initiation retained confirmation dispatched or persisted intent.");
                        await Click("career-magic-review-initiation");
                        var fresh = Review();
                        Require(Has("career-magic-confirm") && fresh.Power is null && fresh.Initiation is { } plan
                            && plan.TransactionId != expectedInitiation!.Operation
                            && CharacterCareerInitiationRules.Same(plan.Quote, expectedInitiation!.Initiation!.Quote),
                            "Fresh initiation review reused the canceled transaction or silently changed the explicit choice.");
                        expectedInitiation = new(reviewOwner, null, fresh.Initiation);
                        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)canceledConfirm).SendClicked()));
                        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)canceledCancel).SendClicked()));
                        Require(tx.Commits == 0 && tx.Operation == Guid.Empty && tx.Lookups.Count == 0
                            && journal.Read(reviewOwner, runtime.Id) is null && ReferenceEquals(fresh, Review())
                            && Has("career-magic-confirm") && !MinimalVisibleText(page).Contains("Canceled. Nothing was submitted."),
                            "Canceled review callbacks changed the fresh initiation review.");
                        if (submersion)
                        {
                            Require(tx.Reviews == 0 && owners.ActiveLeases == 0
                                && runtime.Coordinator.State.ContentRevision == fresh.Initiation!.ExpectedWorkspaceRevision
                                && runtime.Coordinator.State.SavedRevision == fresh.Initiation!.ExpectedSavedRevision,
                                "Canceled Submersion dispatched a power review, retained a lease or changed the runner.");
                            Console.WriteLine("PASS career-magic/submersion-cancel: explicit grade-only review canceled; stale callbacks rejected and fresh review preserved without dispatch or pending intent (UI double)");
                            IssuedPageLifecycle(page, "OnDisappearing"); continue;
                        }
                    }
                    if (scenario == "cancel")
                    {
                        await Click("career-magic-cancel-review");
                        Require(tx.Commits == 0 && journal.Read(owners.Capture(), runtime.Id) is null
                            && !Has("career-magic-confirm") && MinimalVisibleText(page).Contains("Canceled. Nothing was submitted."),
                            "Cancel did not dismiss the unsubmitted review without retaining a purchase.");
                        IssuedPageLifecycle(page, "OnDisappearing"); continue;
                    }
                    if (scenario == "runner-return")
                    {
                        var confirm = Button("career-magic-confirm");
                        var issued = Review();
                        ObserveMagicRunnerReturn(runtime);
                        Require(!runtime.Coordinator.IsCareerMagicScreenCurrent(issued.Screen),
                            "An earlier confirmation remained current after reopening the runner.");
                        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)confirm).SendClicked()));
                        Require(tx.Commits == 0 && tx.Lookups.Count == 0
                            && journal.Read(owners.Capture(), runtime.Id) is null && owners.ActiveLeases == 0,
                            "A stale Magic confirmation dispatched, recovered or retained an operation.");
                        IssuedPageLifecycle(page, "OnDisappearing");
                        Console.WriteLine("PASS career-magic/runner-return: stale confirmation ignored (UI double)");
                        continue;
                    }
                    if (scenario is "owner" or "owner-aba" or "revision" or "initiation-owner" or "initiation-owner-aba" or "initiation-revision")
                    {
                        var retained = Button("career-magic-confirm");
                        var retainedReview = initiationConfirmation ? Review() : null;
                        if (scenario is "revision" or "initiation-revision")
                        {
                            tx.AdvanceFixtureRevision();
                            await runtime.Presenter.LoadAsync(runtime.Id, default);
                        }
                        else
                        {
                            owners.Set(new OwnerScope("magic-other-owner"));
                            if (scenario is "owner-aba" or "initiation-owner-aba") owners.Set(OwnerScope.LocalSingleUser);
                        }
                        long driftRevision = runtime.Coordinator.State.ContentRevision;
                        long driftSavedRevision = runtime.Coordinator.State.SavedRevision;
                        int quotes = tx.InitiationSelections.Count;
                        if (initiationConfirmation)
                        {
                            Require(!runtime.Coordinator.IsCareerMagicScreenCurrent(retainedReview!.Screen),
                                scenario + ": SETUP: retained initiation confirmation is still current.");
                            if (scenario == "initiation-revision")
                                Require(driftRevision == expectedInitiation!.Initiation!.Quote.Binding.WorkspaceRevision + 1
                                    && driftSavedRevision == driftRevision, "SETUP: initiation revision did not advance.");
                            else
                                Require(owners.Capture() != reviewOwner
                                    && (owners.Capture().Owner == reviewOwner.Owner) == (scenario == "initiation-owner-aba"),
                                    scenario + ": SETUP: expected owner transition did not occur.");
                        }
                        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)retained).SendClicked()));
                        Require(tx.Commits == 0, "Stale revision/owner/ABA retained handler submitted a purchase.");
                        if (initiationConfirmation)
                        {
                            Require(tx.Operation == Guid.Empty && tx.Lookups.Count == 0 && tx.Reviews == 0
                                && tx.InitiationSelections.Count == quotes && journal.Read(reviewOwner, runtime.Id) is null
                                && journal.Read(owners.Capture(), runtime.Id) is null && owners.ActiveLeases == 0
                                && runtime.Coordinator.State.ContentRevision == driftRevision
                                && runtime.Coordinator.State.SavedRevision == driftSavedRevision,
                                scenario + ": stale confirmation requoted, persisted intent or changed the runner.");
                            Console.WriteLine($"PASS career-magic/{scenario}: retained initiation confirmation rejected without dispatch or pending intent (UI double)");
                        }
                        IssuedPageLifecycle(page, "OnDisappearing"); continue;
                    }
                    long beforeRevision = runtime.Coordinator.State.ContentRevision;
                    if (scenario is "double-tap" or "initiation-double-tap")
                    {
                        using var release = new ManualResetEventSlim();
                        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                        tx.BeforeCommit = () => { entered.TrySetResult(); Require(release.Wait(TimeSpan.FromSeconds(10)), "Commit release missing."); };
                        var confirm = Button("career-magic-confirm");
                        var cancel = Button("career-magic-cancel-review");
                        var review = Review();
                        var pending = new CareerMagicPending(reviewOwner, review.Power, review.Initiation);
                        Require(pending.IsValid, "SETUP: confirmation lacks a valid reviewed operation.");
                        var first = ui.BeginAsyncVoid(() => ((IButtonController)confirm).SendClicked());
                        try
                        {
                            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                            Require(tx.Commits == 0 && ReferenceEquals(review, Review())
                                && CharacterCareerInitiationRules.Same(journal.Read(reviewOwner, runtime.Id), pending),
                                "Confirmation did not persist its exact reviewed operation before dispatch.");
                            var busyControls = MinimalVisible(page).ToArray();
                            // An event queued while opening must never cancel a later purchase.
                            Require(priorLoadCancel is not null && !Has("career-magic-cancel-loading")
                                && !Has("career-magic-read-back") && Has("career-magic-progress"),
                                "Expected a retired loading control and a non-cancelable commit.");
                            ((IButtonController)priorLoadCancel!).SendClicked();
                            ((IButtonController)cancel).SendClicked();
                            ((IButtonController)confirm).SendClicked();
                            await Task.Yield();
                            Require(ReferenceEquals(review, Review()) && MinimalVisible(page).SequenceEqual(busyControls)
                                && !Has("career-magic-confirm") && Has("career-magic-loading")
                                && !MinimalVisibleText(page).Contains("Canceled. Nothing was submitted."),
                                "Retained busy confirmation callbacks canceled the review or changed its controls.");
                            Require(tx.Commits == 0 && CharacterCareerInitiationRules.Same(journal.Read(reviewOwner, runtime.Id), pending),
                                "Overlapping confirmation callbacks replaced or lost pending identity.");
                        }
                        finally { release.Set(); }
                        await JoinIssuedPageAsync(first);
                        int lookups = tx.Lookups.Count;
                        var savedControls = MinimalVisible(page).ToArray();
                        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)cancel).SendClicked()));
                        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)confirm).SendClicked()));
                        Require(tx.Commits == 1 && tx.Operation == pending.Operation && tx.Lookups.Count == lookups
                            && tx.Lookups.All(x => x == pending.Operation)
                            && CharacterCareerInitiationRules.Same(journal.Read(reviewOwner, runtime.Id), pending)
                            && MinimalVisible(page).SequenceEqual(savedControls) && Has("career-magic-forward") && !Has("career-magic-confirm")
                            && MinimalVisibleText(page).Contains("Magic change saved")
                            && !MinimalVisibleText(page).Contains("Canceled. Nothing was submitted."),
                            "Retained completed confirmation callbacks changed the saved operation or falsely reported cancellation.");
                    }
                    else await Click("career-magic-confirm");
                    Require(tx.Commits == 1, "Confirm did not call exactly one typed transaction.");
                    if (scenario is "power" or "way-discount")
                        Require(tx.CommittedPower?.Command.ApplyWayDiscount == (scenario == "way-discount"),
                            "The committed power must keep the reviewed Way variant.");
                    if (initiationConfirmation)
                        Require(tx.Operation == expectedInitiation!.Operation && tx.Lookups.Count > 0
                            && tx.Lookups.All(x => x == expectedInitiation!.Operation)
                            && CharacterCareerInitiationRules.Same(journal.Read(reviewOwner, runtime.Id), expectedInitiation),
                            scenario + ": initiation confirmation reused, replaced or lost the reviewed pending operation.");
                    if (scenario is "receipt-mismatch" or "lookup-conflict" or "lookup-corrupt" or "lookup-missing")
                    {
                        Require(Has("career-magic-recover") && !Has("career-magic-forward"), "Unverified result unlocked forward navigation.");
                        await Click("career-magic-recover");
                        await Click("career-magic-recover");
                        Require(tx.Commits == 1 && Has("career-magic-recover") && !Has("career-magic-confirm")
                            && journal.Read(owners.Capture(), runtime.Id)?.Operation == tx.Operation
                            && tx.Lookups.All(x => x == tx.Operation), "Uncertain recovery resubmitted, changed key or cleared intent.");
                        IssuedPageLifecycle(page, "OnDisappearing"); continue;
                    }
                    if (scenario.StartsWith("unknown", StringComparison.Ordinal))
                    {
                        var retained = journal.Read(owners.Capture(), runtime.Id)!;
                        Require(CharacterCareerInitiationRules.Same(retained, originalPending) && retained.Operation == tx.Operation,
                            "Unknown outcome changed the original reviewed operation.");
                        void RequireOriginalRequest(bool saved = false)
                        {
                            string text = MinimalVisibleText(page);
                            Require(text.Contains("Original request") && originalDetails.Length > 0 && originalDetails.All(text.Contains)
                                && !Has("career-magic-confirm") && !Has("career-magic-power") && !Has("career-magic-initiation")
                                && !MinimalVisible(page).OfType<Picker>().Any() && !MinimalVisible(page).OfType<CheckBox>().Any()
                                && Has(saved ? "career-magic-forward" : "career-magic-recover"),
                                scenario + ": recovery hid the original request/price or offered fresh choices.");
                            if (!saved) Require(!Has("career-magic-owned-effect") && !text.Contains("Magic change saved"),
                                "Unverified original request claimed installed effects or a saved result.");
                        }
                        if (scenario == "unknown-initiation")
                            Require(retained.Initiation!.Quote.Selection.Schooling && retained.Initiation.Quote.NuyenCost == 250.5m
                                && originalDetails.Any(x => x.Contains("Spend 250.5 ¥"))
                                && originalDetails.Any(x => x.Contains("Schooling:"))
                                && originalDetails.Contains("Attend agreed training."),
                                "SETUP: original review lacks the selected adjustment, exact funds cost or obligation.");
                        if (scenario == "unknown-way-discount")
                            Require(retained.Power!.Command.ApplyWayDiscount && originalDetails.Any(x => x.Contains("Way discount")),
                                "SETUP: original power review lacks the selected Way variant.");
                        RequireOriginalRequest();
                        int reads = tx.Reads, quotes = tx.InitiationSelections.Count, reviews = tx.Reviews, lookups = tx.Lookups.Count;
                        tx.FailRead = true;
                        tx.InitiationPresentation = _ => throw new IOException("Fresh initiation sources are unavailable during recovery.");
                        IssuedPageLifecycle(page, "OnDisappearing");
                        await navigation.PopAsync(animated: false);
                        SetMagicDependency(runtime.Coordinator, "_careerMagicPendingStore", new CareerMagicPendingStore(directory));
                        page = new CareerMagicPage(runtime.Coordinator);
                        await navigation.PushAsync(page, animated: false);
                        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                        RequireOriginalRequest();
                        Require(tx.Lookups.Count == lookups, "Cold reopen automatically dispatched receipt recovery.");
                        await Click("career-magic-recover");
                        RequireOriginalRequest();
                        tx.FailLookup = false;
                        await Click("career-magic-recover");
                        RequireOriginalRequest(saved: true);
                        if (scenario == "unknown-metamagic")
                            Require(Has("career-magic-owned-effect") && MinimalVisibleText(page).Contains("Owned effects saved by this initiation"),
                                "Verified metamagic recovery lost the saved owned effects.");
                        Require(tx.Reads == reads && tx.InitiationSelections.Count == quotes && tx.Reviews == reviews
                            && tx.Commits == 1 && tx.Lookups.All(x => x == retained.Operation)
                            && CharacterCareerInitiationRules.Same(journal.Read(owners.Capture(), runtime.Id), originalPending),
                            "Recovery read new choices, requoted, resubmitted, replaced or cleared the original operation.");
                    }
                    Require(Has("career-magic-forward"), "Resolved operation has no forward route.");
                    if (scenario is "refresh-fault" or "unknown-refresh-fault")
                    {
                        var retained = journal.Read(owners.Capture(), runtime.Id)!;
                        int reads = tx.Reads;
                        runtime.Settings.FailSelectedWorkspaceWrite = true;
                        try { await Click("career-magic-forward"); }
                        finally { runtime.Settings.FailSelectedWorkspaceWrite = false; }
                        // This fails the selected-workspace write, which can occur after
                        // the presenter has already loaded the saved document successfully.
                        var interrupted = runtime.Coordinator.State;
                        Require(runtime.Settings.RejectedWrites == 1 && !interrupted.IsDirty && !interrupted.IsBusy
                            && interrupted.ContentRevision == interrupted.SavedRevision && interrupted.ConflictState is null
                            && navigation.Navigation.NavigationStack.Last() == page
                            && CharacterCareerInitiationRules.Same(journal.Read(owners.Capture(), runtime.Id), retained),
                            "Interrupted refresh lost the exact pending operation or advanced the page.");
                        // Cover a subsequent same-owner display error independently of that interruption.
                        if (scenario == "refresh-fault")
                            runtime.Presenter.GetType().GetProperty("State")!.SetValue(runtime.Presenter,
                                interrupted with { Error = "Controlled display error after interrupted refresh." });
                        var failed = runtime.Coordinator.State;
                        var committed = new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!;
                        tx.FailRead = true; // Recovery must not depend on the catalog remaining available.
                        async Task Reopen()
                        {
                            IssuedPageLifecycle(page, "OnDisappearing");
                            await navigation.PopAsync(animated: false);
                            SetMagicDependency(runtime.Coordinator, "_careerMagicPendingStore", new CareerMagicPendingStore(directory));
                            page = new CareerMagicPage(runtime.Coordinator);
                            await navigation.PushAsync(page, animated: false);
                            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                        }
                        int lookups = tx.Lookups.Count;
                        await Reopen();
                        Require(Has("career-magic-recover") && !Has("career-magic-forward") && !Has("career-magic-power")
                            && !Has("career-magic-initiation") && tx.Reads == reads && tx.Lookups.Count == lookups && tx.Commits == 1,
                            "Reopening after interrupted refresh lost Check result, read a catalog or automatically dispatched.");
                        await Click("career-magic-recover");
                        Require(Has("career-magic-forward") && MinimalVisibleText(page).Contains("Magic change saved")
                            && tx.Lookups.All(x => x == retained.Operation)
                            && CharacterCareerInitiationRules.Same(journal.Read(owners.Capture(), runtime.Id), retained),
                            "Check result did not resolve and retain the original saved operation.");
                        if (scenario == "refresh-fault")
                        {
                            // Controlled presenter drafts exercise the actual page's retry callbacks.
                            // Restore only the test frame afterwards; recovery must never discard it.
                            var stateProperty = runtime.Presenter.GetType().GetProperty("State")!;
                            foreach (bool duringLookup in new[] { false, true })
                            {
                                var dirty = failed with { Session = failed.Session with
                                {
                                    OpenWorkspaces = failed.Session.OpenWorkspaces.Select(w => w.Id == failed.WorkspaceId
                                        ? w with { ContentRevision = failed.ContentRevision + 1 } : w).ToArray()
                                } };
                                Require(dirty.IsDirty && dirty.ContentRevision != dirty.SavedRevision,
                                    "SETUP: controlled draft did not become dirty.");
                                using var release = new ManualResetEventSlim();
                                var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                                if (duringLookup) tx.BeforeLookup = () =>
                                {
                                    entered.TrySetResult();
                                    Require(release.Wait(TimeSpan.FromSeconds(10)), "Refresh lookup release missing.");
                                };
                                else stateProperty.SetValue(runtime.Presenter, dirty);
                                var retry = ui.BeginAsyncVoid(() => ((IButtonController)Button("career-magic-forward")).SendClicked());
                                try
                                {
                                    if (duringLookup)
                                    {
                                        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                                        stateProperty.SetValue(runtime.Presenter, dirty);
                                    }
                                }
                                finally { release.Set(); }
                                await JoinIssuedPageAsync(retry);
                                tx.BeforeLookup = null;
                                Require(ReferenceEquals(runtime.Presenter.State, dirty) && tx.Reads == reads && tx.Commits == 1
                                    && CharacterCareerInitiationRules.Same(journal.Read(owners.Capture(), runtime.Id), retained)
                                    && navigation.Navigation.NavigationStack.Last() == page,
                                    "Refresh retry discarded an unrelated draft or cleared pending intent.");
                                await Reopen();
                                Require(Has("career-magic-reload") && !Has("career-magic-recover") && !Has("career-magic-power")
                                    && ReferenceEquals(runtime.Presenter.State, dirty) && tx.Reads == reads,
                                    "Dirty error context admitted recovery or reloaded over unsaved work.");
                                stateProperty.SetValue(runtime.Presenter, failed);
                                await Reopen();
                                await Click("career-magic-recover");
                            }
                        }
                        await Click("career-magic-forward");
                        Require(runtime.Coordinator.State.Error is null && tx.Reads == reads && tx.Commits == 1
                            && tx.Lookups.All(x => x == retained.Operation), "Successful refresh replayed the operation or read a catalog.");
                        RequireSameRewardDocument(committed, new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!);
                    }
                    else await Click("career-magic-forward");
                    if (scenario is "not-written" or "denied")
                    {
                        Require(Has("career-magic-power") && tx.Commits == 1, "NotFound recovery failed to reopen fresh choices.");
                        Require(runtime.Coordinator.State.ContentRevision == beforeRevision, "Unwritten operation changed the revision.");
                    }
                    else
                    {
                        Require(navigation.Navigation.NavigationStack.Last() is BuildPage
                            && !navigation.Navigation.NavigationStack.Contains(page), "Saved result did not advance to the refreshed character.");
                        Require(runtime.Coordinator.State.ContentRevision == beforeRevision + 1
                            && runtime.Coordinator.State.SavedRevision == beforeRevision + 1, "Forward navigation did not refresh the actual presenter.");
                    }
                    Require(journal.Read(owners.Capture(), runtime.Id) is null, "Resolved operation retained a spend lock after refresh.");
                    Require(owners.ActiveLeases == 0, "Native Magic retained an owner lease.");
                    if (scenario is "refresh-fault" or "unknown-refresh-fault")
                        Console.WriteLine($"PASS career-magic/{scenario}: recovered without a second purchase.");
                    if (initiationConfirmation)
                    {
                        Require(tx.Commits == 1 && tx.Lookups.All(x => x == expectedInitiation!.Operation),
                            scenario + ": finishing initiation replayed or replaced the transaction.");
                        Console.WriteLine($"PASS career-magic/{scenario}: one initiation commit, reviewed pending identity and presenter refresh (UI double)");
                    }
                    IssuedPageLifecycle(page, "OnDisappearing");
                }
                finally { CultureInfo.CurrentUICulture = previousCulture; }
            }
            await RunMagicUnavailableBenefitsAsync(contentRoot, ui);
            await RunSubmersionChoicePresentationAsync(contentRoot, ui);
            await RunMagicStaleReadAsync(contentRoot, ui);
            await RunMagicCareerEntryAsync(contentRoot, ui);
            await RunMagicDestinationCallbacksAsync(contentRoot, ui);
        });
    }

    private static async Task RunMagicUnavailableBenefitsAsync(string contentRoot, IssuedPageUiContext ui)
    {
        var previousCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-GB");
        try
        {
            foreach (bool allBlocked in new[] { false, true })
            {
                string scenario = allBlocked ? "initiation-all-blocked-benefits" : "initiation-empty-benefits";
                var owners = new ControlledLinkedOwner();
                await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners);
                await runtime.Coordinator.InitializeAsync();
                await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
                await runtime.LoadRunnerAsync();
                var tx = new MagicInteractionTransactions(runtime, owners, scenario);
                tx.InitiationPresentation = quote => quote with
                {
                    Benefits = allBlocked
                        ? quote.Benefits.Select(benefit => benefit with { Blockers = ["unavailable"] }).ToArray()
                        : []
                };
                var journal = new CareerMagicPendingStore(Path.Combine(runtime.StateDirectory, scenario));
                SetMagicDependency(runtime.Coordinator, "_careerMagicTransactions", tx);
                SetMagicDependency(runtime.Coordinator, "_careerMagicPendingStore", journal);
                var navigation = new NavigationPage(new ContentPage());
                var page = new CareerMagicPage(runtime.Coordinator);
                await navigation.PushAsync(page, animated: false);
                var window = new Window(navigation);
                using var alerts = new IssuedPageAlerts(page, window);
                await alerts.PreflightAsync();
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                bool Has(string id) => MinimalVisible(page).OfType<VisualElement>().Any(x => x.AutomationId == id);
                async Task Click(string id) => await JoinIssuedPageAsync(ui.BeginAsyncVoid(() =>
                    ((IButtonController)MinimalVisible(page).OfType<Button>().Single(x => x.AutomationId == id)).SendClicked()));
                var initialRevision = runtime.Coordinator.State.ContentRevision;
                var initialSavedRevision = runtime.Coordinator.State.SavedRevision;
                try
                {
                    await Click("career-magic-initiation");
                    Require(tx.InitiationSelections.Count == 1
                        && tx.InitiationSelections.Single() == new CharacterCareerInitiationSelection(Guid.Empty)
                        && !Has("career-magic-benefit") && !Has("career-magic-review-initiation")
                        && !Has("career-magic-confirm")
                        && MinimalVisibleText(page).Contains("No initiation benefits are available with the current sources.")
                        && !MinimalVisible(page).OfType<Label>().Any(label => label.Text is { } text
                            && text.Contains("choose", StringComparison.OrdinalIgnoreCase)
                            && text.Contains("benefit", StringComparison.OrdinalIgnoreCase)),
                        scenario + ": unavailable benefits exposed a picker, impossible choice prompt or review, or lost the English explanation.");
                    Require(Has("career-magic-back"), scenario + ": unavailable initiation trapped the user.");
                    await Click("career-magic-back");
                    Require(Has("career-magic-initiation") && !Has("career-magic-benefit")
                        && !Has("career-magic-review-initiation") && !Has("career-magic-confirm")
                        && !MinimalVisibleText(page).Contains("No initiation benefits are available with the current sources."),
                        scenario + ": returning to Magic retained initiation controls or its empty-state message.");
                    Require(tx.InitiationSelections.Count == 1 && tx.Commits == 0 && tx.Reviews == 0
                        && tx.Lookups.Count == 0 && journal.Read(owners.Capture(), runtime.Id) is null
                        && owners.ActiveLeases == 0 && alerts.Titles.Count == 0
                        && runtime.Coordinator.State.ContentRevision == initialRevision
                        && runtime.Coordinator.State.SavedRevision == initialSavedRevision,
                        scenario + ": unavailable initiation or return mutated the workspace, submitted a transaction or retained authority.");
                }
                finally { IssuedPageLifecycle(page, "OnDisappearing"); }
                Console.WriteLine($"PASS career-magic/{scenario}: no available benefit, no transaction and safe return to Magic (UI double)");
            }
        }
        finally { CultureInfo.CurrentUICulture = previousCulture; }
    }

    private static async Task RunSubmersionChoicePresentationAsync(string contentRoot, IssuedPageUiContext ui)
    {
        var previousCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-GB");
        try
        {
            var owners = new ControlledLinkedOwner();
            await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners);
            await runtime.Coordinator.InitializeAsync();
            await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
            await runtime.LoadRunnerAsync();
            var tx = new MagicInteractionTransactions(runtime, owners, "submersion-cancel");
            CharacterCareerInitiationBenefit[] echoes =
            [
                new(Guid.NewGuid(), "Blocked Echo A", "SR5", "258", "<metamagic/>", CharacterCareerInitiationBenefitKind.Echo, 0, ["submersion_echo_source_disabled"]),
                new(Guid.NewGuid(), "Available Echo A", "SR5", "258", "<metamagic/>", CharacterCareerInitiationBenefitKind.Echo, 0, []),
                new(Guid.NewGuid(), "Blocked Echo B", "SR5", "258", "<metamagic/>", CharacterCareerInitiationBenefitKind.Echo, 0, ["submersion_echo_effects_or_choices_unsupported"]),
                new(Guid.NewGuid(), "Available Echo B", "SR5", "258", "<metamagic/>", CharacterCareerInitiationBenefitKind.Echo, 0, [])
            ];
            bool emptyEchoes = false;
            tx.InitiationPresentation = quote => quote with
            {
                Benefits = emptyEchoes || quote.Selection.Mode == CharacterCareerInitiationMode.GradeOnly ? [] : echoes,
                Blockers = quote.Selection.Mode switch
                {
                    CharacterCareerInitiationMode.GradeOnly => quote.Blockers,
                    CharacterCareerInitiationMode.DeferredBenefit => ["submersion_target_grade_required", "initiation_benefit_choice_required", "submersion_receipt_history_inconsistent"],
                    _ => emptyEchoes ? ["initiation_benefit_choice_required", "submersion_resonance_cap"]
                        : quote.Selection.BenefitSourceId == Guid.Empty ? ["initiation_benefit_choice_required"] : []
                }
            };
            var journal = new CareerMagicPendingStore(Path.Combine(runtime.StateDirectory, "submersion-choice-presentation"));
            SetMagicDependency(runtime.Coordinator, "_careerMagicTransactions", tx);
            SetMagicDependency(runtime.Coordinator, "_careerMagicPendingStore", journal);
            var navigation = new NavigationPage(new ContentPage());
            var page = new CareerMagicPage(runtime.Coordinator);
            await navigation.PushAsync(page, animated: false);
            var window = new Window(navigation);
            using var alerts = new IssuedPageAlerts(page, window);
            await alerts.PreflightAsync();
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
            bool Has(string id) => MinimalVisible(page).OfType<VisualElement>().Any(x => x.AutomationId == id);
            Picker Picker(string id) => MinimalVisible(page).OfType<Picker>().Single(x => x.AutomationId == id);
            async Task Pick(string id, int index)
            {
                Picker(id).SelectedIndex = index;
                await ui.DrainDispatchedAsyncVoidAsync();
            }
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)MinimalVisible(page).OfType<Button>()
                .Single(x => x.AutomationId == "career-magic-initiation")).SendClicked()));
            var choices = Picker("career-magic-benefit");
            Require(choices.Items.SequenceEqual(new[] { "Available Echo A · SR5, page 258", "Available Echo B · SR5, page 258",
                    "Blocked Echo A · SR5, page 258 · Unavailable here", "Blocked Echo B · SR5, page 258 · Unavailable here" })
                && choices.SelectedIndex == -1 && tx.InitiationSelections.Count == 1
                && tx.InitiationSelections.Single().BenefitSourceId == Guid.Empty
                && !Has("career-magic-review-initiation") && !Has("career-magic-confirm"),
                "Echo choices were not stably ordered with blocked choices marked and no implicit selection.");
            await Pick("career-magic-benefit", 1);
            Require(tx.InitiationSelections.Last() == new CharacterCareerInitiationSelection(echoes[3].SourceId)
                && Picker("career-magic-benefit").SelectedIndex == 1 && Has("career-magic-review-initiation"),
                "Reordered available Echo selection did not bind the displayed item's source ID.");
            await Pick("career-magic-benefit", 2);
            Require(tx.InitiationSelections.Last().BenefitSourceId == echoes[0].SourceId
                && Picker("career-magic-benefit").SelectedIndex == 2 && !Has("career-magic-review-initiation")
                && MinimalVisibleText(page).Contains("This Echo is unavailable with the selected sources."),
                "Blocked Echo lost its source binding, explanation or review protection.");
            await Pick("career-magic-benefit", 3);
            Require(tx.InitiationSelections.Last().BenefitSourceId == echoes[2].SourceId
                && Picker("career-magic-benefit").SelectedIndex == 3 && !Has("career-magic-review-initiation")
                && MinimalVisibleText(page).Contains("This Echo's choices, prerequisites, limits or effects are not supported here yet."),
                "The later blocked Echo was inaccessible or lost its own blocker explanation.");
            await Pick("career-submersion-mode", 2);
            string deferred = MinimalVisibleText(page);
            Require(tx.InitiationSelections.Last() == new CharacterCareerInitiationSelection(Guid.Empty)
                    { Mode = CharacterCareerInitiationMode.DeferredBenefit }
                && !Has("career-submersion-grade") && !Has("career-magic-benefit")
                && !Has("career-magic-review-initiation") && !Has("career-magic-confirm")
                && deferred.Contains("No saved Submersion grades are available.") && !deferred.Contains("Some Echo choices")
                && !deferred.Contains("Choose a saved grade") && !deferred.Contains("Choose an Echo")
                && !deferred.Contains("Choose a supported ordinary Echo")
                && deferred.Contains("The saved Submersion history does not match its receipts."),
                "Deferred Echo without saved grades showed empty/inapplicable choices, redundant prompts or hid other blockers.");
            emptyEchoes = true;
            await Pick("career-submersion-mode", 0);
            string empty = MinimalVisibleText(page);
            Require(!Has("career-magic-benefit") && !Has("career-magic-review-initiation") && !Has("career-magic-confirm")
                && empty.Contains("No Echo choices are available with the current sources.")
                && !empty.Contains("Review the next Submersion grade") && !empty.Contains("Some Echo choices")
                && !empty.Contains("Choose an Echo") && !empty.Contains("Choose a supported ordinary Echo")
                && empty.Contains("The next Submersion grade exceeds effective Resonance."),
                "Empty Echo catalog showed an empty picker or a choose prompt, or hid another blocker.");
            await Pick("career-submersion-mode", 1);
            Require(!Has("career-magic-benefit") && Has("career-magic-review-initiation")
                && !MinimalVisibleText(page).Contains("No Echo choices are available with the current sources."),
                "The empty Echo explanation changed the explicit grade-only action.");
            Require(tx.Commits == 0 && tx.Reviews == 0 && tx.Lookups.Count == 0
                && journal.Read(owners.Capture(), runtime.Id) is null && owners.ActiveLeases == 0 && alerts.Titles.Count == 0,
                "Echo presentation interactions submitted a transaction or retained authority.");
            IssuedPageLifecycle(page, "OnDisappearing");
            Console.WriteLine("PASS career-magic/submersion-choice-presentation: ordered explicit source choices, blocked explanations and empty states (UI double)");
        }
        finally { CultureInfo.CurrentUICulture = previousCulture; }
    }

    private static void VerifyMagicComposition(NativeRewardRuntime runtime, ControlledLinkedOwner owners)
    {
        // Actual Core types and existing runtime dependencies. No surrogate reader/resolver/store.
        var services = new ServiceCollection();
        services.AddSingleton(runtime.Services.GetRequiredService<IWorkspaceStore>());
        services.AddSingleton(runtime.Services.GetRequiredService<ICharacterSourceDataResolver>());
        services.AddSingleton<IOwnerContextAccessor>(owners);
        services.AddAndroidCareerMagic(runtime.StateDirectory);
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
        Require(provider.GetRequiredService<ICharacterCareerPowerAuthorityResolver>() is CampaignDenyingCareerPowerAuthorityResolver,
            "Android did not register Core's campaign-denying authority.");
        Require(provider.GetRequiredService<ICharacterCareerMagicReader>() is OwnerBoundCharacterCareerMagicReader,
            "Android did not register the evaluated Core reader.");
        using (var scope = provider.CreateScope())
        {
            Require(scope.ServiceProvider.GetRequiredService<ICharacterCareerInitiationAuthorityResolver>()
                is CharacterCareerInitiationAuthorityResolver, "Missing actual initiation authority.");
            _ = scope.ServiceProvider.GetRequiredService<OwnerBoundCharacterCareerInitiationService>();
        }
        var adapter = provider.GetRequiredService<ICareerMagicTransactions>();
        Require(adapter is CareerMagicTransactions, "A substitute native adapter was registered.");
        Require(adapter.Read(owners.Capture(), runtime.Id) is { Applicable: false },
            "Actual Core reader admitted the existing mundane runtime fixture.");
        _ = adapter.QuoteInitiation(owners.Capture(), runtime.Id, new(Guid.Empty));
        Require(owners.ActiveLeases == 0, "Actual scoped Core read retained an owner lease.");
    }

    private static void SetMagicDependency(RunnerSessionCoordinator coordinator, string field, object value)
        => typeof(RunnerSessionCoordinator).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(coordinator, value);

    private static async Task RunMagicCareerEntryAsync(string contentRoot, IssuedPageUiContext ui)
    {
        foreach (string scenario in new[] { "live", "campaign", "mundane", "read-fault", "departed", "reappeared",
            "covered", "modal", "owner", "owner-aba", "revision" })
        {
            var owners = new ControlledLinkedOwner();
            await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners);
            await runtime.Coordinator.InitializeAsync();
            await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
            await runtime.LoadRunnerAsync();
            var tx = new MagicInteractionTransactions(runtime, owners, scenario);
            var journal = new CareerMagicPendingStore(Path.Combine(runtime.StateDirectory, "magic-entry"));
            SetMagicDependency(runtime.Coordinator, "_careerMagicTransactions", tx);
            SetMagicDependency(runtime.Coordinator, "_careerMagicPendingStore", journal);
            var page = new Sr5CareerWizardPage(runtime.Coordinator);
            var navigation = new NavigationPage(new ContentPage());
            await navigation.PushAsync(page, animated: false);
            var window = new Window(navigation);
            using var alerts = new IssuedPageAlerts(page, window);
            await alerts.PreflightAsync();
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
            Button Entry() => MinimalVisible(page).OfType<Button>().Single(x => x.AutomationId == "sr5-career-family-magic");
            Task Click(Button button) => JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked()));
            async Task DeniedAsync(Button button, string reason)
            {
                var stack = navigation.Navigation.NavigationStack.ToArray();
                var modals = navigation.Navigation.ModalStack.ToArray();
                int reads = tx.Reads;
                await Click(button);
                Require(navigation.Navigation.NavigationStack.SequenceEqual(stack)
                    && navigation.Navigation.ModalStack.SequenceEqual(modals) && tx.Reads == reads,
                    reason + ": retained Career Magic entry navigated or read Magic authority.");
            }
            var retained = Entry();
            long appearance = IssuedPageField<long>(page, "_appearanceGeneration");
            Require(retained.IsEnabled && tx.Reads == 0,
                "SETUP: lazy Career Magic entry is unavailable or read a catalog at the hub.");
            if (scenario is "departed" or "reappeared")
            {
                IssuedPageLifecycle(page, "OnDisappearing");
                if (scenario == "reappeared")
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
            }
            else if (scenario is "covered" or "modal")
            {
                var cover = new ContentPage();
                if (scenario == "covered") await navigation.PushAsync(cover, animated: false);
                else await navigation.Navigation.PushModalAsync(cover, animated: false);
                await ui.DrainDispatchedAsyncVoidAsync();
                Require(IssuedPageField<long>(page, "_appearanceGeneration") == appearance
                    && IssuedPageField<int>(page, "_subscribed") != 0,
                    "SETUP: covering navigation must isolate the topmost-page guard from departure.");
            }
            else if (scenario is "owner" or "owner-aba")
            {
                owners.Set(new OwnerScope("magic-entry-other-owner"));
                if (scenario == "owner-aba") owners.Set(OwnerScope.LocalSingleUser);
            }
            else if (scenario == "revision")
            {
                tx.AdvanceFixtureRevision();
                await runtime.Presenter.LoadAsync(runtime.Id, default);
                await ui.DrainDispatchedAsyncVoidAsync();
            }
            if (scenario is not ("live" or "campaign" or "mundane" or "read-fault"))
                await DeniedAsync(retained, scenario);
            Require(tx.Reads == 0, scenario + ": hub lifecycle read Magic authority.");
            if (scenario is "live" or "campaign" or "mundane" or "read-fault" or "reappeared")
            {
                int count = navigation.Navigation.NavigationStack.Count;
                await Click(Entry());
                Require(navigation.Navigation.NavigationStack.Count == count + 1
                    && navigation.CurrentPage is CareerMagicPage magic && magic.UsesCoordinator(runtime.Coordinator),
                    scenario + ": fresh Career Magic entry failed to open the actual page.");
                var next = (CareerMagicPage)navigation.CurrentPage;
                using var nextAlerts = new IssuedPageAlerts(next, window);
                await nextAlerts.PreflightAsync();
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(next, "OnAppearing")));
                bool Has(string id) => MinimalVisible(next).OfType<VisualElement>().Any(x => x.AutomationId == id);
                bool editable = scenario is "live" or "reappeared";
                Require(tx.Reads == 1 && Has("career-magic-initiation") == editable
                    && Has("career-magic-power") == editable && !Has("career-magic-confirm"),
                    scenario + ": destination lost ordinary Magic controls or admitted unavailable spend.");
                if (scenario == "campaign")
                    Require(MinimalVisibleText(next).Contains("Existing power") && Has("career-magic-reload"),
                        "Campaign read-only Magic lost the owned power or retry.");
                if (scenario is "mundane" or "read-fault")
                    Require(Has("career-magic-reload"), scenario + ": unavailable destination has no visible retry.");
                await DeniedAsync(retained, "repeated entry while Magic is topmost");
                Require(nextAlerts.Titles.Count == 0, "Career Magic destination raised an unexpected alert.");
                IssuedPageLifecycle(next, "OnDisappearing");
            }
            Require(tx.Commits == 0 && tx.Reviews == 0 && tx.InitiationSelections.Count == 0
                && journal.Read(owners.Capture(), runtime.Id) is null && owners.ActiveLeases == 0,
                "Career Magic entry mutated a runner or retained transaction authority.");
            Require(alerts.Titles.Count == 0, "Career Magic entry raised an unexpected page alert.");
            IssuedPageLifecycle(page, "OnDisappearing");
            Console.WriteLine($"PASS career-magic/entry/{scenario}: lazy hub and destination availability (UI double)");
        }
    }

    private static async Task RunMagicDestinationCallbacksAsync(string contentRoot, IssuedPageUiContext ui)
    {
        foreach (string scenario in new[] { "departed", "reappeared", "covered", "modal", "owner", "owner-aba",
            "revision", "read-mutation", "rerender", "reload" })
        {
            var owners = new ControlledLinkedOwner();
            await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners);
            await runtime.Coordinator.InitializeAsync();
            await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
            await runtime.LoadRunnerAsync();
            var tx = new MagicInteractionTransactions(runtime, owners, scenario);
            var journal = new CareerMagicPendingStore(Path.Combine(runtime.StateDirectory, "magic-destination"));
            SetMagicDependency(runtime.Coordinator, "_careerMagicTransactions", tx);
            SetMagicDependency(runtime.Coordinator, "_careerMagicPendingStore", journal);
            var page = new CareerMagicPage(runtime.Coordinator);
            var navigation = new NavigationPage(new ContentPage());
            await navigation.PushAsync(page, animated: false);
            var window = new Window(navigation);
            using var alerts = new IssuedPageAlerts(page, window);
            await alerts.PreflightAsync();
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
            bool Has(string id) => MinimalVisible(page).OfType<VisualElement>().Any(x => x.AutomationId == id);
            Button Button(string id) => MinimalVisible(page).OfType<Button>().Single(x => x.AutomationId == id);
            Task Click(Button button) => JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked()));
            async Task Pick(string id, int index)
            {
                MinimalVisible(page).OfType<Picker>().Single(x => x.AutomationId == id).SelectedIndex = index;
                await ui.DrainDispatchedAsyncVoidAsync();
            }
            await Pick("career-magic-power", 0);
            await Pick("career-magic-rating", 0);
            var retainedReview = Button("career-magic-review-power");
            var retainedInitiation = Button("career-magic-initiation");
            var issuedRead = tx.LastRead!;
            long appearance = IssuedPageField<long>(page, "_appearanceGeneration");
            Require(tx.Reads == 1 && retainedReview.IsEnabled && retainedInitiation.IsEnabled,
                "SETUP: destination did not issue actual Magic choices.");
            async Task DeniedAsync(string reason, bool inFlight = false)
            {
                var controls = MinimalVisible(page).ToArray();
                var stack = navigation.Navigation.NavigationStack.ToArray();
                var modals = navigation.Navigation.ModalStack.ToArray();
                int reads = tx.Reads;
                if (inFlight)
                {
                    // The UI pump already tracks the retry's async-void lifetime.
                    // These guarded callbacks must finish without starting work;
                    // joining the retry below also joins any overlapping callbacks.
                    ((IButtonController)retainedReview).SendClicked();
                    ((IButtonController)retainedInitiation).SendClicked();
                    await Task.Yield();
                }
                else
                {
                    await Click(retainedReview);
                    await Click(retainedInitiation);
                }
                Require(MinimalVisible(page).SequenceEqual(controls)
                    && navigation.Navigation.NavigationStack.SequenceEqual(stack)
                    && navigation.Navigation.ModalStack.SequenceEqual(modals)
                    && tx.Reads == reads && tx.Reviews == 0 && tx.Commits == 0
                    && tx.InitiationSelections.Count == 0 && !Has("career-magic-confirm"),
                    reason + ": retained Magic callback changed controls, navigation or transaction authority.");
            }
            if (scenario is "departed" or "reappeared")
            {
                IssuedPageLifecycle(page, "OnDisappearing");
                if (scenario == "reappeared")
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
            }
            else if (scenario is "covered" or "modal")
            {
                var cover = new ContentPage();
                if (scenario == "covered") await navigation.PushAsync(cover, animated: false);
                else await navigation.Navigation.PushModalAsync(cover, animated: false);
                await ui.DrainDispatchedAsyncVoidAsync();
                Require(IssuedPageField<long>(page, "_appearanceGeneration") == appearance
                    && IssuedPageField<int>(page, "_subscribed") != 0,
                    "SETUP: destination cover unexpectedly departed the page.");
            }
            else if (scenario is "owner" or "owner-aba")
            {
                owners.Set(new OwnerScope("magic-destination-other-owner"));
                if (scenario == "owner-aba") owners.Set(OwnerScope.LocalSingleUser);
                await ui.DrainDispatchedAsyncVoidAsync();
            }
            else if (scenario is "revision" or "reload")
            {
                tx.AdvanceFixtureRevision();
                await runtime.Presenter.LoadAsync(runtime.Id, default);
                await ui.DrainDispatchedAsyncVoidAsync();
                Require(Has("career-magic-reload") && !Has("career-magic-power"),
                    "Changed runner retained source choices instead of offering reload.");
            }
            else if (scenario == "read-mutation")
            {
                // The double retains the exact catalog handed to the destination. Changing
                // it must invalidate both issued actions through the coordinator's digest.
                ((List<CharacterCareerMagicPowerTarget>)issuedRead.Choices[0].Targets).Clear();
            }
            else if (scenario == "rerender") await Pick("career-magic-rating", 1);
            await DeniedAsync(scenario);
            if (scenario == "reload")
            {
                using var release = new ManualResetEventSlim();
                var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                tx.AfterRead = () =>
                {
                    entered.TrySetResult();
                    Require(release.Wait(TimeSpan.FromSeconds(10)), "Destination reload release missing.");
                };
                Button retry = Button("career-magic-reload");
                Task reload = ui.BeginAsyncVoid(() => ((IButtonController)retry).SendClicked());
                try
                {
                    await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                    Require(Has("career-magic-loading") && Has("career-magic-cancel-loading"),
                        "Destination retry has no visible loading/cancel controls.");
                    await DeniedAsync("in-flight destination reload", inFlight: true);
                }
                finally { release.Set(); }
                await JoinIssuedPageAsync(reload);
                tx.AfterRead = null;
                Require(tx.Reads == 2 && !ReferenceEquals(issuedRead, tx.LastRead)
                    && IssuedPageField<long>(page, "_appearanceGeneration") == appearance
                    && Has("career-magic-power") && Has("career-magic-initiation"),
                    "Visible retry did not replace destination choices in the same appearance.");
                await DeniedAsync("completed destination reload");
            }
            Require(tx.Commits == 0 && tx.Reviews == 0 && tx.InitiationSelections.Count == 0
                && journal.Read(owners.Capture(), runtime.Id) is null && owners.ActiveLeases == 0,
                scenario + ": stale destination action retained or wrote transaction authority.");
            if (scenario is "reappeared" or "rerender" or "reload")
            {
                await Click(Button("career-magic-initiation"));
                Require(tx.InitiationSelections.Count == 1 && Has("career-magic-benefit")
                    && !Has("career-magic-confirm") && tx.Reviews == 0 && tx.Commits == 0,
                    scenario + ": fresh destination action failed to quote without review or commit.");
            }
            Require(alerts.Titles.Count == 0, "Destination callbacks raised an unexpected alert.");
            IssuedPageLifecycle(page, "OnDisappearing");
            Console.WriteLine($"PASS career-magic/destination/{scenario}: retained choices rejected without review or commit (UI double)");
        }
    }

    private static void ObserveMagicRunnerReturn(NativeRewardRuntime runtime)
    {
        // Keep the final display identical, including object identity and both revisions.
        var original = runtime.Presenter.State;
        var state = runtime.Presenter.GetType().GetProperty("State")!;
        var before = runtime.Coordinator.CaptureAfterRunRewardBinding(Guid.Empty);
        try
        {
            state.SetValue(runtime.Presenter, original with { WorkspaceId = null });
            _ = runtime.Coordinator.CaptureAfterRunRewardBinding(Guid.Empty);
        }
        finally { state.SetValue(runtime.Presenter, original); }
        var after = runtime.Coordinator.CaptureAfterRunRewardBinding(Guid.Empty);
        Require(before.WorkspaceId == runtime.Id && after.WorkspaceId == before.WorkspaceId
            && after.ActivationGeneration > before.ActivationGeneration
            && ReferenceEquals(original, runtime.Coordinator.State), "SETUP: runner return was not observed.");
    }

    private static async Task RunMagicStaleReadAsync(string contentRoot, IssuedPageUiContext ui)
    {
        foreach (string scenario in new[] { "owner", "owner-aba", "revision", "error", "departed", "reappeared", "covered", "modal", "cancel", "runner-return",
            "cancel-return", "cancel-return-resonance" })
        {
            var owners = new ControlledLinkedOwner();
            await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners);
            await runtime.Coordinator.InitializeAsync();
            await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
            await runtime.LoadRunnerAsync();
            bool returning = scenario is "cancel-return" or "cancel-return-resonance";
            bool resonance = scenario == "cancel-return-resonance";
            var tx = new MagicInteractionTransactions(runtime, owners, resonance ? "submersion-cancel" : "power");
            var journal = new CareerMagicPendingStore(Path.Combine(runtime.StateDirectory, "magic-stale"));
            SetMagicDependency(runtime.Coordinator, "_careerMagicTransactions", tx);
            SetMagicDependency(runtime.Coordinator, "_careerMagicPendingStore", journal);
            var page = new CareerMagicPage(runtime.Coordinator);
            var navigation = new NavigationPage(new ContentPage());
            await navigation.PushAsync(page, animated: false);
            bool OffersChoices() => MinimalVisible(page).OfType<Button>().Any(x => x.AutomationId == "career-magic-initiation")
                && (resonance || MinimalVisible(page).OfType<Picker>().Any(x => x.AutomationId == "career-magic-power"));
            if (returning)
            {
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                Require(tx.Reads == 1 && OffersChoices(), "SETUP: first visit did not offer current choices.");
                IssuedPageLifecycle(page, "OnDisappearing");
            }
            int expectedReads = returning ? 2 : 1;
            using var release = new ManualResetEventSlim();
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            // Hold a completed read so owner/revision changes cannot silently turn the
            // test into a new-authority read. The callback carries the old binding.
            tx.AfterRead = () =>
            {
                Require(!ReferenceEquals(SynchronizationContext.Current, ui), "Magic source read blocked the UI context.");
                entered.TrySetResult();
                Require(release.Wait(TimeSpan.FromSeconds(10)), "Read release missing.");
            };
            var appearance = ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
            try
            {
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                Require(MinimalVisible(page).OfType<ActivityIndicator>().Any() && tx.Reads == expectedReads
                    && tx.LastRead!.Binding.WorkspaceRevision == runtime.Coordinator.State.ContentRevision,
                    "SETUP: destination has no loading feedback or completed current read to hold.");
                if (scenario is "owner" or "owner-aba")
                {
                    owners.Set(new OwnerScope("magic-stale-other"));
                    if (scenario == "owner-aba") owners.Set(OwnerScope.LocalSingleUser);
                }
                else if (scenario == "runner-return") ObserveMagicRunnerReturn(runtime);
                else if (scenario == "revision")
                {
                    tx.AdvanceFixtureRevision();
                    await runtime.Presenter.LoadAsync(runtime.Id, default);
                }
                else if (scenario == "error")
                    runtime.Presenter.GetType().GetProperty("State")!.SetValue(runtime.Presenter,
                        runtime.Presenter.State with { Error = "Controlled error during catalog read." });
                else if (scenario is "departed" or "reappeared") IssuedPageLifecycle(page, "OnDisappearing");
                else if (scenario is "covered" or "modal")
                {
                    var cover = new ContentPage();
                    if (scenario == "covered") await navigation.PushAsync(cover, animated: false);
                    else await navigation.Navigation.PushModalAsync(cover, animated: false);
                }
                else
                {
                    var cancel = MinimalVisible(page).OfType<Button>().Single(x => x.AutomationId == "career-magic-cancel-loading");
                    // Appearance already owns the tracked async-void lifetime.
                    var back = MinimalVisible(page).OfType<Button>().Single(x => x.AutomationId == "career-magic-read-back");
                    var status = MinimalVisible(page).OfType<Label>().Single(x => x.AutomationId == "career-magic-progress");
                    string? before = status.Text;
                    ((IButtonController)cancel).SendClicked();
                    Require(!appearance.IsCompleted && !cancel.IsEnabled && back.IsEnabled
                        && !string.IsNullOrWhiteSpace(status.Text) && status.Text != before && !OffersChoices(),
                        "Cancel must acknowledge the held read immediately without publishing choices.");
                    if (scenario == "cancel")
                    {
                        ((IButtonController)back).SendClicked();
                        await Task.Yield();
                        Require(!appearance.IsCompleted && !ReferenceEquals(navigation.CurrentPage, page),
                            "Back must leave before the read is released.");
                        IssuedPageLifecycle(page, "OnDisappearing");
                        Require(((VerticalStackLayout)((ScrollView)page.Content!).Content!).Children.Count == 0,
                            "The departing Magic page retained its controls.");
                        ((IButtonController)back).SendClicked();
                        Require(navigation.NavigationStack.Count == 1, "The detached Back action must be inert.");
                    }
                }
            }
            finally { release.Set(); }
            await JoinIssuedPageAsync(appearance);
            Require(!MinimalVisible(page).OfType<Picker>().Any()
                && !MinimalVisible(page).OfType<Button>().Any(x => x.AutomationId is "career-magic-initiation" or "career-magic-confirm")
                && tx.Reads == expectedReads && tx.Reviews == 0 && tx.Commits == 0 && tx.InitiationSelections.Count == 0
                && journal.Read(owners.Capture(), runtime.Id) is null && owners.ActiveLeases == 0,
                scenario + ": stale in-flight destination read rendered choices or retained transaction authority.");
            tx.AfterRead = null;
            if (returning)
            {
                var retry = MinimalVisible(page).OfType<Button>().Single(x => x.AutomationId == "career-magic-reload");
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)retry).SendClicked()));
                Require(tx.Reads == 3 && OffersChoices(), "Retry did not load fresh choices after a canceled return.");
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)retry).SendClicked()));
                Require(tx.Reads == 3 && OffersChoices() && tx.Reviews == 0 && tx.Commits == 0
                    && tx.InitiationSelections.Count == 0 && journal.Read(owners.Capture(), runtime.Id) is null
                    && owners.ActiveLeases == 0, "A removed Retry control reloaded or acted on a newer screen.");
            }
            if (scenario == "reappeared")
            {
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                Require(tx.Reads == 2 && MinimalVisible(page).OfType<Picker>().Any(x => x.AutomationId == "career-magic-power"),
                    "Fresh destination appearance did not load new authority after discarding its departed read.");
            }
            IssuedPageLifecycle(page, "OnDisappearing");
            Console.WriteLine($"PASS career-magic/in-flight/{scenario}: old destination read discarded (UI double)");
        }
    }

    private sealed class MagicInteractionTransactions(NativeRewardRuntime runtime, ControlledLinkedOwner owners, string scenario) : ICareerMagicTransactions
    {
        private readonly FileWorkspaceStore _store = new(runtime.StateDirectory);
        private readonly Dictionary<Guid, CharacterCareerPowerPlan> _plans = new();
        private CharacterCareerPowerEntry? _powerReceipt;
        private CharacterCareerInitiationEntry? _initiationReceipt;
        public readonly Guid PowerSource = Guid.NewGuid();
        private readonly Guid _benefit = Guid.NewGuid();
        private readonly string _digest = new('a', 64);
        public bool FailRead = scenario == "read-fault";
        public bool FailLookup = scenario.StartsWith("unknown", StringComparison.Ordinal);
        public Action? AfterRead;
        public int Reads;
        public CharacterCareerMagicRead? LastRead;
        public Action? BeforeCommit;
        public Action? BeforeLookup;
        public int Commits;
        public int Reviews;
        public Guid Operation;
        public readonly List<Guid> Lookups = [];
        public readonly List<CharacterCareerInitiationSelection> InitiationSelections = [];
        public Func<CharacterCareerInitiationQuote, CharacterCareerInitiationQuote>? InitiationPresentation;
        private Chummer.Application.Workspaces.WorkspaceStoredDocument Saved => _store.Get(runtime.Id).Value!;
        private CharacterCareerMagicBinding Binding(OwnerContextStamp owner) => new(owner.Owner.NormalizedValue, runtime.Id.Value,
            owner.AuthorityInstanceId, owner.TransitionRevision, Saved.ContentRevision, Saved.SavedRevision,
            CharacterCareerInitiationRules.Hash(Saved.Document.Content), Saved.Document.AuxiliaryStateDigest);

        public CharacterCareerMagicRead? Read(OwnerContextStamp owner, CharacterWorkspaceId workspace)
        {
            Reads++;
            if (FailRead) throw new IOException("Controlled source read failure.");
            var b = Binding(owner);
            if (scenario == "submersion-cancel")
            {
                LastRead = new(b, true, true, false, null, [], [], [])
                { Family = CharacterCareerInitiationFamily.Resonance };
                AfterRead?.Invoke();
                return LastRead;
            }
            var targets = new List<CharacterCareerMagicPowerTarget>();
            foreach (int level in new[] { 2, 4 })
            {
                var quote = new CharacterAdeptPowerPointIncreaseQuote(new(1, 0, 1, 0, 0.5m), new(level, 0, level, 0, level * 0.5m),
                    2m, 0m, level * 0.5m - 0.5m, 1.5m, 2m - level * 0.5m, scenario != "insufficient-pp");
                var plan = new CharacterCareerPowerPlan(b.OwnerId, b.WorkspaceId, b.WorkspaceRevision, b.SavedRevision,
                    b.CharacterDigest, b.AuxiliaryDigest, _digest, _digest,
                    new(Guid.NewGuid(), new(Guid.NewGuid(), PowerSource, ""), level, (scenario is "way-discount" or "unknown-way-discount") && level == 2)
                    {
                        ReadBinding = scenario == "missing-binding" ? null
                            : scenario == "stale-binding" ? b with { OwnerTransitionRevision = b.OwnerTransitionRevision + 1 } : b
                    }, quote, _digest);
                _plans[plan.Command.TransactionId] = plan;
                targets.Add(new(plan, [new("dodge", "", level)]));
            }
            var read = new CharacterCareerMagicRead(b, scenario != "mundane", scenario != "campaign", true, scenario == "insufficient-pp" ? 0m : 1.5m,
                [new(PowerSource, "Existing power", "", 1, [], ["restricted"])], [new("Available power", "", targets)], []);
            LastRead = read;
            AfterRead?.Invoke();
            return read;
        }
        public CharacterCareerPowerReview ReviewPower(OwnerContextStamp owner, CharacterWorkspaceId workspace, CharacterCareerPowerCommand command)
        {
            Reviews++;
            return new(owners.Capture() == owner && _plans.TryGetValue(command.TransactionId, out var plan) ? plan : null, null);
        }
        public CharacterCareerInitiationQuote? QuoteInitiation(OwnerContextStamp owner, CharacterWorkspaceId workspace, CharacterCareerInitiationSelection selection)
        {
            InitiationSelections.Add(selection);
            var b = Binding(owner);
            bool resonance = scenario == "submersion-cancel";
            List<string> blockers = [];
            if (resonance ? selection.Mode != CharacterCareerInitiationMode.GradeOnly || selection.BenefitSourceId != Guid.Empty
                : selection.BenefitSourceId != _benefit) blockers.Add(resonance ? "submersion_echo_required" : "benefit_required");
            if (!resonance && !selection.AcceptObligations) blockers.Add("obligations_required");
            if (scenario == "insufficient-karma") blockers.Add("initiation_karma_insufficient");
            CharacterCareerInitiationAdjustment Adjustment(string id, bool selected) => scenario == "unknown-initiation" && id == "schooling"
                ? new(id, selected, 0.15m, 250.5m, "Attend agreed training.", [])
                : scenario is "initiation-reentry" or "initiation-retry"
                ? new(id, selected, 0, 0, "", [])
                : new(id, false, 0, 0, "", ["unavailable"]);
            var quote = new CharacterCareerInitiationQuote(new(b.OwnerId, b.WorkspaceId, b.OwnerAuthorityInstanceId, b.OwnerTransitionRevision,
                b.WorkspaceRevision, b.SavedRevision, b.CharacterDigest, b.AuxiliaryDigest, _digest), selection,
                0, 1, resonance ? 0 : 6, null, false, scenario == "insufficient-karma" ? 5 : 30, 1000,
                scenario == "unknown-initiation" && selection.Schooling ? 11 : 13,
                scenario == "unknown-initiation" && selection.Schooling ? 250.5m : 0, _digest,
                [Adjustment("group", selection.Group), Adjustment("ordeal", selection.Ordeal), Adjustment("schooling", selection.Schooling)],
                resonance ? [] : [new(_benefit, "Power Point", "SR5", "325", "<metamagic/>", CharacterCareerInitiationBenefitKind.PowerPoint, 1, [])],
                resonance ? [] : ["Attend agreed training."], blockers)
            {
                Family = resonance ? CharacterCareerInitiationFamily.Resonance : CharacterCareerInitiationFamily.Magic,
                EffectiveResonance = resonance ? 6 : null,
                SubmersionGrades = resonance ? [] : null
            };
            return InitiationPresentation?.Invoke(quote) ?? quote;
        }
        public void AdvanceFixtureRevision()
        {
            var saved = Saved;
            var document = saved.Document with { State = saved.Document.State with
            { Payload = saved.Document.Content.Replace("Retain unrelated data", "Updated fixture note", StringComparison.Ordinal) } };
            Require(_store.ReplaceWorkspaceDocumentAndCheckpoint(runtime.Id, saved.ContentRevision, document).Success, "Fixture revision failed.");
        }
        private void ApplyFixture(OwnerContextStamp owner, Guid operation)
        {
            Require(owner == owners.Capture(), "Fixture received stale owner.");
            BeforeCommit?.Invoke(); Commits++; Operation = operation;
            if (scenario == "not-written") throw new IOException("Controlled failure before write.");
            if (scenario == "denied") return;
            AdvanceFixtureRevision();
        }
        public CharacterCareerPowerPlan? CommittedPower { get; private set; }

        public CharacterCareerPowerResult CommitPower(OwnerContextStamp owner, CharacterCareerPowerPlan plan)
        {
            CommittedPower = plan;
            ApplyFixture(owner, plan.Command.TransactionId);
            if (scenario == "denied") return new(CharacterCareerPowerOutcome.Conflict, Error: "power_campaign_authority_unavailable");
            _powerReceipt = new(plan, [], _digest, _digest);
            if (FailLookup) throw new IOException("Controlled lost response.");
            return new(CharacterCareerPowerOutcome.Applied, _powerReceipt, plan.TargetWorkspaceRevision);
        }
        public CharacterCareerInitiationResult CommitInitiation(OwnerContextStamp owner, CharacterCareerInitiationPlan plan)
        {
            ApplyFixture(owner, plan.TransactionId);
            _initiationReceipt = new(plan, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), null, _digest, _digest, _digest);
            if (FailLookup) throw new IOException("Controlled lost response.");
            return new(CharacterCareerInitiationOutcome.Applied, _initiationReceipt, plan.TargetWorkspaceRevision);
        }
        public CharacterCareerPowerResult LookupPower(OwnerContextStamp owner, CharacterCareerPowerPlan plan)
        {
            BeforeLookup?.Invoke();
            Lookups.Add(plan.Command.TransactionId);
            if (scenario == "receipt-mismatch" && _powerReceipt is { } wrong)
                return new(CharacterCareerPowerOutcome.Replayed, wrong with { Plan = wrong.Plan with { ResultCharacterDigest = new string('b', 64) } });
            if (scenario == "lookup-conflict") return new(CharacterCareerPowerOutcome.IdempotencyConflict);
            if (scenario == "lookup-corrupt") return new(CharacterCareerPowerOutcome.Corrupt);
            if (scenario == "lookup-missing") return new(CharacterCareerPowerOutcome.Missing);
            return FailLookup ? new(CharacterCareerPowerOutcome.Unavailable) : _powerReceipt is { } receipt
                ? new(CharacterCareerPowerOutcome.Replayed, receipt, Saved.ContentRevision) : new(CharacterCareerPowerOutcome.NotFound);
        }
        public CharacterCareerInitiationResult LookupInitiation(OwnerContextStamp owner, CharacterCareerInitiationPlan plan)
        {
            Lookups.Add(plan.TransactionId);
            return FailLookup ? new(CharacterCareerInitiationOutcome.Unavailable) : _initiationReceipt is { } receipt
                ? new(CharacterCareerInitiationOutcome.Replayed, receipt, Saved.ContentRevision) : new(CharacterCareerInitiationOutcome.NotFound);
        }
    }
}
