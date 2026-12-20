using System.Globalization;
using Chummer.Android.Native;
using Chummer.Application.Characters;
using Chummer.Contracts.Characters;
using Chummer.Infrastructure.Workspaces;
using Chummer.Presentation.Overview;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;

internal static partial class AfterRunAuthorityHarness
{
    internal static async Task RunResourcesForwardAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            var previousApp = Application.Current;
            var culture = CultureInfo.CurrentUICulture;
            try
            {
                VerifyKarmaConversionSlider();
                foreach (string scenario in new[] { "local", "sum", "gear-fault", "refresh-fault",
                    "owner-b", "owner-aba", "departure", "return", "unknown" })
                {
                    CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(
                        scenario == "sum" ? "de-AT" : scenario == "gear-fault" ? "es-MX" : "en-GB");
                    var owners = new ControlledLinkedOwner();
                    ResourcesNextGearProbe? gear = null;
                    await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners,
                        creationFinalization: true, productionCreationOverview: true,
                        gearDecorator: presenter => gear = new(presenter));
                    var before = PrepareActualFinalizationReadyContext(runtime, stopBeforeResources: true,
                        buildMethod: scenario == "sum" ? CharacterCreationBuildMethods.SumToTen : CharacterCreationBuildMethods.Priority);
                    var coordinator = runtime.Coordinator;
                    await HydrateFinalizationOwnerAsync(runtime, owners, before);
                    await coordinator.InitializeAsync();
                    await HydrateFinalizationOwnerAsync(runtime, owners, before);
                    var resources = new ResourcesForwardProbe(new CharacterCreationResourcesInteractionPresenter(
                        runtime.Services.GetRequiredService<ICharacterCreationResourcesService>(),
                        runtime.Services.GetRequiredService<IOwnerBoundCharacterCreationResourcesService>()));
                    var original = coordinator.State;
                    var state = resources.Load(original).State!;
                    var option = state.Options.Single(x => x.IsEnabled && x.KarmaInvestment == 0);
                    var prepared = resources.Prepare(original, option.OptionId).PreparedPreview!;
                    var editor = new CreationResourcesPage(coordinator, resources, runtime.Presenter);
                    var navigation = new NavigationPage(editor);
                    var review = new CreationResourcesPreviewPage(coordinator, resources, runtime.Presenter,
                        prepared, AndroidSurfaceStrings.Resolve(), original);
                    await navigation.PushAsync(review, animated: false);
                    var window = new Window(navigation);
                    using var alerts = new IssuedPageAlerts(review, window);
                    await alerts.PreflightAsync();
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(review, "OnAppearing")));
                    var save = MinimalVisible(review).OfType<Button>().Single(x => x.AutomationId == "creation-resources-confirm");
                    Require(save.IsEnabled, "SETUP: Resources confirm disabled.");
                    string openingText = CreationFlowStrings.Get("Resources.OpeningNext", "missing");
                    Button? forward = null;
                    Exception? observationFailure = null;
                    gear!.BeforeLoad = () =>
                    {
                        Require(SynchronizationContext.Current != ui, "Gear preparation blocked the UI.");
                        if (scenario == "gear-fault") throw new IOException("synthetic-gear-read");
                        var observed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                        ui.Post(_ =>
                        {
                            try
                            {
                                Require(forward is { IsEnabled: false } && forward.Text == openingText,
                                    "Next-step read lacks visible disabled feedback.");
                                ((IButtonController)forward!).SendClicked();
                                if (scenario is "owner-b" or "owner-aba") owners.Set(ContactsOwnerB);
                                if (scenario == "owner-aba") owners.Set(ContactsOwnerA);
                                if (scenario is "departure" or "return") IssuedPageLifecycle(review, "OnDisappearing");
                                if (scenario == "return") IssuedPageLifecycle(review, "OnAppearing");
                                observed.SetResult();
                            }
                            catch (Exception error) { observationFailure = error; observed.SetException(error); }
                        }, null);
                        Require(observed.Task.Wait(TimeSpan.FromSeconds(5)), "Next read blocked UI feedback.");
                        observed.Task.GetAwaiter().GetResult();
                    };
                    if (scenario == "unknown") resources.AfterConfirm = () => throw new IOException("synthetic-result-loss");
                    if (scenario == "refresh-fault") resources.AfterConfirm = () => resources.FailLoad = true;
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)save).SendClicked()));
                    Require(gear.LoadCalls == 0 && ReferenceEquals(navigation.Navigation.NavigationStack.Last(), review),
                        "Ordinary save must acknowledge the budget before reading the next catalog.");
                    if (scenario != "unknown")
                    {
                        forward = MinimalVisible(review).OfType<Button>().Single(x =>
                            x.AutomationId == "creation-resources-continue-next");
                        Require(forward.IsEnabled, "A saved budget must offer Continue.");
                        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)forward).SendClicked()));
                    }
                    if (observationFailure is not null) throw observationFailure;
                    gear.BeforeLoad = null;
                    resources.FailLoad = false;
                    var store = new FileWorkspaceStore(runtime.StateDirectory);
                    var saved = store.Get(runtime.Id).Value!;
                    Require(resources.ConfirmCalls == 1 && saved.ContentRevision == before.ContentRevision + 1
                        && saved.SavedRevision == saved.ContentRevision
                        && saved.Document.AuxiliaryState.CharacterCreationResourcesReceipts?.Count == 1,
                        "Resources did not persist exactly once.");
                    bool advanced = scenario is "local" or "sum";
                    Require(navigation.Navigation.NavigationStack.Last() is CreationGearPage == advanced,
                        "Resources advanced incorrectly: " + scenario);
                    if (scenario is "gear-fault" or "refresh-fault")
                    {
                        var retry = MinimalVisible(review).OfType<Button>().Single(x => x.AutomationId == "creation-resources-continue-next");
                        Require(retry.IsEnabled, "Known saved resources lost its read-only Continue.");
                        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)retry).SendClicked()));
                        advanced = true;
                    }
                    if (advanced)
                    {
                        Require(navigation.Navigation.NavigationStack.Last() is CreationGearPage
                            && !navigation.Navigation.NavigationStack.Contains(review), "Saved review was not replaced by Gear.");
                        var next = (CreationGearPage)navigation.Navigation.NavigationStack.Last();
                        int loads = gear.LoadCalls;
                        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(next, "OnAppearing")));
                        Require(gear.LoadCalls == loads && MinimalVisible(next).OfType<Button>().Any(x => x.IsEnabled),
                            "First Gear appearance discarded its read or exposed no actions.");
                        Require(!MinimalVisible(next).Any(x => x.AutomationId == "creation-resources-receipt-digest"),
                            "Receipt identifiers leaked into the normal Gear surface.");
                        var details = MinimalVisible(next).OfType<Button>().Single(x => x.AutomationId == "creation-gear-details-toggle");
                        ((IButtonController)details).SendClicked();
                        var observedReceipt = MinimalVisible(next).OfType<Label>().Single(x => x.AutomationId == "creation-resources-receipt-digest");
                        Require(observedReceipt.Text == resources.LookupReceipt(coordinator.State, prepared.IdempotencyKey).Receipt!.ReceiptDigest,
                            "Forwarded diagnostic receipt did not match the real Core commit.");
                        ((IButtonController)details).SendClicked();
                        IssuedPageLifecycle(next, "OnDisappearing");
                        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(next, "OnAppearing")));
                        Require(gear.LoadCalls == loads + 1, "Later Gear appearance reused stale authority.");
                        IssuedPageLifecycle(next, "OnDisappearing");
                        await navigation.PopAsync(animated: false);
                        Require(ReferenceEquals(navigation.Navigation.NavigationStack.Last(), editor),
                            "Back returned to consumed Resources review.");
                    }
                    if (scenario == "unknown") Require(gear.LoadCalls == 0, "Unknown commit advanced without a receipt.");
                    ((IButtonController)save).SendClicked();
                    await ui.DrainDispatchedAsyncVoidAsync();
                    Require(resources.ConfirmCalls == 1 && gear.ConfirmCalls == 0 && alerts.Titles.Count == 0,
                        "Continuation replayed a mutation or showed a raw exception.");
                    RequireSameRewardDocument(saved, store.Get(runtime.Id).Value!);
                    if (scenario is not ("owner-b" or "owner-aba"))
                    {
                        await HydrateFinalizationOwnerAsync(runtime, owners, saved);
                        var cold = resources.LookupReceipt(coordinator.State, prepared.IdempotencyKey).Receipt;
                        Require(cold is not null && CreationResourcesPhoneAuthority.ReceiptMatches(prepared, cold)
                            && CreationResourcesPhoneAuthority.RefreshedStateMatches(prepared, cold, resources.Load(coordinator.State).State!),
                            "Cold Core receipt/budget differs from the committed resource choice.");
                        RequireSameRewardDocument(saved, new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!);
                    }
                    IssuedPageLifecycle(review, "OnDisappearing");
                    Console.WriteLine("PASS Resources forward: " + scenario);
                }
                await RunResourcesPreviewLifetimeAsync(contentRoot, ui);
                await RunSavedResourcesForwardAsync(contentRoot, ui);
                await RunFundingChangedGearForwardAsync(contentRoot, ui);
            }
            finally
            {
                CultureInfo.CurrentUICulture = culture;
                Application.Current = previousApp!;
            }
        });
    }

    private static void VerifyKarmaConversionSlider()
    {
        var original = CultureInfo.CurrentCulture;
        try
        {
            foreach (string locale in new[] { "en-GB", "de-AT", "es-ES" })
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(locale);
                var body = new VerticalStackLayout();
                var input = new Entry { AutomationId = "life-resource-investment", Text = 1.5m.ToString(CultureInfo.CurrentCulture) };
                bool current = true;
                CreationKarmaPage.AddConversionSlider(body, input, 10.25m, () => current);
                var slider = body.Children.OfType<Slider>().Single();
                Require(slider.Value == 1.5, "The slider lost an existing fractional investment.");
                slider.Value = 2.5;
                Require(input.Text == "3" && slider.Value == 3, "The slider did not snap to whole Karma.");
                slider.Value = 3.2;
                Require(input.Text == "3" && slider.Value == 3, "The thumb drifted within the same Karma step.");
                slider.Value = slider.Maximum;
                Require(input.Text == 10.25m.ToString(CultureInfo.CurrentCulture), "The slider missed the exact limit.");
                slider.Value = 0;
                Require(input.Text == "0", "Conversion cannot return to zero.");
                input.Text = 5.75m.ToString(CultureInfo.CurrentCulture);
                Require(slider.Value == 5.75, "The slider failed to mirror a localized amount.");
                current = false;
                slider.Value = 4;
                Require(input.Text == 5.75m.ToString(CultureInfo.CurrentCulture), "An old slider edited the active amount.");
            }
            Console.WriteLine("PASS Karma conversion: amount, limit, localization and stale controls");
        }
        finally { CultureInfo.CurrentCulture = original; }
    }

    private static async Task RunFundingChangedGearForwardAsync(string contentRoot, IssuedPageUiContext ui)
    {
        foreach (bool nonempty in new[] { false, true })
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(nonempty ? "en-GB" : "de-AT");
            var owners = new ControlledLinkedOwner();
            await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners,
                creationFinalization: true, productionCreationOverview: true, creationContacts: true);
            var before = PrepareActualFinalizationReadyContext(runtime, stopBeforeGear: true);
            var store = new FileWorkspaceStore(runtime.StateDirectory);
            var coreGear = runtime.Services.GetRequiredService<ICharacterCreationGearService>();
            var initial = coreGear.Load(new(runtime.Id)).Value!;
            CharacterCreationGearSelection[] basket = nonempty
                ? [new("gear:c49a893a-d445-4aac-bec0-c8501cba4c2c", 1)] : [];
            var firstPreview = coreGear.Preview(new(initial.Binding, basket)).Value!;
            Require(firstPreview.CanConfirm, "SETUP: initial Gear basket unavailable.");
            Require(coreGear.Confirm(new(initial.Binding, basket, firstPreview.PreviewDigest,
                "gear-before-funding-rereview", true)).Outcome == CharacterCreationGearOutcomes.Applied,
                "SETUP: initial Gear save failed.");
            before = store.Get(runtime.Id).Value!;
            var oldGear = before.Document.AuxiliaryState.CharacterCreationGearDraft!;
            var coordinator = runtime.Coordinator;
            await HydrateFinalizationOwnerAsync(runtime, owners, before);
            await coordinator.InitializeAsync();
            await HydrateFinalizationOwnerAsync(runtime, owners, before);
            var resources = new ResourcesForwardProbe(new CharacterCreationResourcesInteractionPresenter(
                runtime.Services.GetRequiredService<ICharacterCreationResourcesService>(),
                runtime.Services.GetRequiredService<IOwnerBoundCharacterCreationResourcesService>()));
            var gear = new GearForwardProbe(new CharacterCreationGearInteractionPresenter(coreGear,
                runtime.Services.GetRequiredService<IOwnerBoundCharacterCreationGearService>()));
            var editor = new CreationResourcesPage(coordinator, resources, runtime.Presenter, gear);
            var navigation = new NavigationPage(editor);
            // Confirmation requires the active app's visible page, including in the managed host.
            var app = new ReviewRouteApplication();
            Application.Current = app;
            var window = (Window)((Microsoft.Maui.IApplication)app).CreateWindow(null!);
            window.Page = navigation;
            ((Microsoft.Maui.IWindow)window).Activated();
            // The active MAUI window may already have dispatched Appearing.
            await ui.DrainDispatchedAsyncVoidAsync();
            if (!MinimalVisible(editor).Any(x => x.AutomationId == "creation-resources-karma-slider"))
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(editor, "OnAppearing")));
            var slider = CompletionPageControl<Slider>(editor, "creation-resources-karma-slider");
            Require(slider.Value == 0, "Original saved conversion must be selected.");
            slider.Value = 1;
            await ui.DrainDispatchedAsyncVoidAsync();
            var choose = CompletionPageControl<Button>(editor, "creation-resources-option-karma-1");
            Require(slider.Value == 1 && choose.IsEnabled && resources.ConfirmCalls == 0,
                "The slider must present the exact new conversion without committing it.");
            await ClickCompletionControlAsync(ui, choose);
            var review = navigation.Navigation.NavigationStack.Last() as CreationResourcesPreviewPage
                ?? throw new InvalidOperationException("The selected conversion did not open the review.");
            IssuedPageLifecycle(editor, "OnDisappearing");
            using var alerts = new IssuedPageAlerts(review, window);
            await alerts.PreflightAsync();
            await ui.DrainDispatchedAsyncVoidAsync();
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(review, "OnAppearing")));
            var saveResources = MinimalVisible(review).OfType<Button>().Single(x => x.AutomationId == "creation-resources-confirm");
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)saveResources).SendClicked()));
            var advance = CompletionPageControl<Button>(review, "creation-resources-continue-next");
            Require(advance.IsEnabled && resources.ConfirmCalls == 1,
                "The conversion should commit once and offer Continue.");
            await ClickCompletionControlAsync(ui, advance);
            Require(navigation.Navigation.NavigationStack.Last() is CreationGearPage,
                "Changed funding must advance to the retained Gear basket.");
            var gearPage = (CreationGearPage)navigation.Navigation.NavigationStack.Last();
            await ui.DrainDispatchedAsyncVoidAsync();
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(gearPage, "OnAppearing")));
            var awaitingReview = store.Get(runtime.Id).Value!;
            Require(awaitingReview.ContentRevision == before.ContentRevision + 1
                && awaitingReview.Document.AuxiliaryState.CharacterCreationGearDraft!.DraftDigest == oldGear.DraftDigest,
                "Opening Gear silently rebound or saved the basket.");
            var views = MinimalVisible(gearPage).ToArray();
            Require(!views.Any(x => x.AutomationId == "creation-gear-saved-continue")
                && views.OfType<Label>().Any(x => x.Text == CreationFlowStrings.Get("Gear.BudgetChanged", "missing")),
                "Changed funding must request review, not claim the basket is current.");
            var state = gear.Load(coordinator.State).State!;
            Require(!CreationGearPhoneBasket.HasCurrentResourcesBinding(state.PendingDraft, state.Binding)
                && await coordinator.PrepareSavedCreationGearNextPageAsync(gear, coordinator.State, state, default) is null,
                "Unreviewed funding bypassed the saved-basket continuation guard.");
            var preview = views.OfType<Button>().Single(x => x.AutomationId == "creation-gear-preview");
            Require(preview.IsEnabled, "An unchanged basket must allow a changed-budget review.");
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)preview).SendClicked()));
            Require(navigation.Navigation.NavigationStack.Last() is CreationGearPreviewPage,
                "Retained basket review did not open.");
            var gearReview = (CreationGearPreviewPage)navigation.Navigation.NavigationStack.Last();
            await ui.DrainDispatchedAsyncVoidAsync();
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(gearReview, "OnAppearing")));
            RequireSameRewardDocument(awaitingReview, store.Get(runtime.Id).Value!);
            var confirm = MinimalVisible(gearReview).OfType<Button>().Single(x => x.AutomationId == "creation-gear-confirm");
            Require(confirm.IsEnabled, "Current-budget confirmation is disabled.");
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)confirm).SendClicked()));
            var saved = store.Get(runtime.Id).Value!;
            var currentGear = saved.Document.AuxiliaryState.CharacterCreationGearDraft!;
            Require(saved.ContentRevision == before.ContentRevision + 2 && saved.SavedRevision == saved.ContentRevision
                && saved.Document.Content == before.Document.Content,
                $"Expected only the conversion and gear saves. Revision change {saved.ContentRevision - before.ContentRevision}.");
            Require(saved.Document.AuxiliaryState.CharacterCreationGearReceipts!.Count == 2
                && saved.Document.AuxiliaryState.CharacterCreationResourcesReceipts!.Count == 2,
                "Funding re-review must preserve both receipts for each step.");
            Require(currentGear.ResourcesDraftDigest == saved.Document.AuxiliaryState.CharacterCreationResourcesDraft!.DraftDigest,
                "Re-reviewed equipment does not reference the saved conversion.");
            Require(currentGear.Budget.BasketCost == oldGear.Budget.BasketCost
                && System.Text.Json.JsonSerializer.Serialize(currentGear.Lines)
                    == System.Text.Json.JsonSerializer.Serialize(oldGear.Lines),
                "Funding re-review changed the retained equipment or its cost.");
            Require(navigation.Navigation.NavigationStack.Last() is CreationContactsPage,
                $"Funding re-review stopped at {navigation.Navigation.NavigationStack.Last()?.GetType().Name} instead of Contacts.");
            ((IButtonController)confirm).SendClicked();
            await ui.DrainDispatchedAsyncVoidAsync();
            RequireSameRewardDocument(saved, new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!);
            await HydrateFinalizationOwnerAsync(runtime, owners, saved);
            var cold = gear.Load(coordinator.State).State!;
            Require(CreationGearPhoneBasket.HasCurrentResourcesBinding(cold.PendingDraft, cold.Binding)
                && cold.PendingDraft!.DraftDigest == currentGear.DraftDigest && alerts.Titles.Count == 0,
                "Cold reopen lost the reviewed resource binding or exposed an error.");
            IssuedPageLifecycle(gearReview, "OnDisappearing");
            IssuedPageLifecycle(gearPage, "OnDisappearing");
            Console.WriteLine("PASS Resources funding re-review: " + (nonempty ? "retained item" : "empty basket"));
        }
    }

    private static async Task RunSavedResourcesForwardAsync(string contentRoot, IssuedPageUiContext ui)
    {
        foreach (string scenario in new[] { "local", "sum", "read-fault", "stale", "owner-aba", "departure", "return" })
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(scenario == "sum" ? "de-AT" : "en-GB");
            var owners = new ControlledLinkedOwner();
            ResourcesNextGearProbe? gear = null;
            await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners,
                creationFinalization: true, productionCreationOverview: true,
                gearDecorator: presenter => gear = new(presenter));
            var before = PrepareActualFinalizationReadyContext(runtime, stopBeforeGear: true,
                buildMethod: scenario == "sum" ? CharacterCreationBuildMethods.SumToTen : CharacterCreationBuildMethods.Priority);
            var store = new FileWorkspaceStore(runtime.StateDirectory);
            if (scenario == "owner-aba")
            {
                CloneFinalizationRecordFixture(runtime, ContactsOwnerA, before);
                Require(store.Delete(runtime.Id, before.ContentRevision).Success, "SETUP: legacy fixture removal failed.");
                owners.Set(ContactsOwnerA);
            }
            var coordinator = runtime.Coordinator;
            await HydrateFinalizationOwnerAsync(runtime, owners, before);
            await coordinator.InitializeAsync();
            await HydrateFinalizationOwnerAsync(runtime, owners, before);
            var resources = new ResourcesForwardProbe(new CharacterCreationResourcesInteractionPresenter(
                runtime.Services.GetRequiredService<ICharacterCreationResourcesService>(),
                runtime.Services.GetRequiredService<IOwnerBoundCharacterCreationResourcesService>()));
            var editor = new CreationResourcesPage(coordinator, resources, runtime.Presenter, gear);
            var navigation = new NavigationPage(editor);
            var window = new Window(navigation);
            using var alerts = new IssuedPageAlerts(editor, window);
            await alerts.PreflightAsync();
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(editor, "OnAppearing")));
            var next = MinimalVisible(editor).OfType<Button>().Single(x => x.AutomationId == "creation-resources-open-gear");
            var views = MinimalVisible(editor).ToArray();
            Require(next.IsEnabled && !views.Any(x => x.AutomationId == "creation-resources-option-karma-0")
                && Array.IndexOf(views, next) > Array.FindIndex(views, x => x.AutomationId == "creation-resources-karma-slider"),
                "Saved Resources must show conversion above Continue, without a redundant no-change preview.");
            var investment = views.OfType<Slider>().Single(x => x.AutomationId == "creation-resources-karma-slider");
            Require(investment.Value == 0, "Saved zero conversion was not restored on the slider.");
            investment.Value = 1;
            await ui.DrainDispatchedAsyncVoidAsync();
            Require(!next.IsEnabled && MinimalVisible(editor).Any(row => row.AutomationId == "creation-resources-option-karma-1"),
                "A changed amount must offer its exact review instead of advancing with the saved budget.");
            investment.Value = 0;
            await ui.DrainDispatchedAsyncVoidAsync();
            Require(next.IsEnabled && !MinimalVisible(editor).Any(row => row.AutomationId == "creation-resources-option-karma-0"),
                "Returning to the saved budget must restore Continue.");
            if (scenario == "read-fault") resources.FailLoad = true;
            if (scenario == "stale") resources.StateOverride = state => state with { SnapshotDigest = "sha256:" + new string('1', 64) };
            // The UI test dispatcher's Post does not flow the caller's culture.
            // Capture the expected translated label in the page's context.
            string openingText = CreationFlowStrings.Get("Resources.OpeningNext", "missing");
            Exception? observationFailure = null;
            gear!.BeforeLoad = () =>
            {
                Require(SynchronizationContext.Current != ui, "Saved Resources continuation blocked the UI.");
                var observed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                ui.Post(_ =>
                {
                    try
                    {
                        Require(!next.IsEnabled && next.Text == openingText,
                            "Saved Resources lacks immediate localized progress: " + scenario + " / " + next.Text);
                        ((IButtonController)next).SendClicked();
                        if (scenario == "owner-aba") { owners.Set(ContactsOwnerB); owners.Set(ContactsOwnerA); }
                        if (scenario is "departure" or "return") IssuedPageLifecycle(editor, "OnDisappearing");
                        if (scenario == "return") IssuedPageLifecycle(editor, "OnAppearing");
                        observed.SetResult();
                    }
                    catch (Exception error) { observationFailure = error; observed.SetException(error); }
                }, null);
                Require(observed.Task.Wait(TimeSpan.FromSeconds(5)), "Continue blocked progress or cancellation.");
                observed.Task.GetAwaiter().GetResult();
            };
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)next).SendClicked()));
            if (observationFailure is not null) throw observationFailure;
            gear.BeforeLoad = null;
            resources.FailLoad = false;
            resources.StateOverride = null;
            bool advanced = scenario is "local" or "sum";
            Require(navigation.Navigation.NavigationStack.Last() is CreationGearPage == advanced,
                "Saved Resources continuation admitted the wrong state: " + scenario);
            if (scenario is "read-fault" or "stale")
            {
                Require(next.IsEnabled && MinimalVisible(editor).Any(x => x.AutomationId == "creation-resources-saved-next-unavailable")
                    && gear.LoadCalls == 0, "Unavailable saved authority must retain a safe retry without loading Gear.");
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)next).SendClicked()));
                advanced = true;
            }
            if (advanced)
            {
                var page = navigation.Navigation.NavigationStack.Last() as CreationGearPage;
                Require(page is not null, "Saved Resources retry failed.");
                int reads = gear.LoadCalls;
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page!, "OnAppearing")));
                Require(gear.LoadCalls == reads && MinimalVisible(page!).Any(x => x.AutomationId == "creation-gear-preview"),
                    "Prepared Gear read was discarded or its actual controls are missing.");
                IssuedPageLifecycle(page!, "OnDisappearing");
                await navigation.PopAsync(animated: false);
            }
            IssuedPageLifecycle(editor, "OnDisappearing");
            ((IButtonController)next).SendClicked();
            await ui.DrainDispatchedAsyncVoidAsync();
            Require(navigation.Navigation.NavigationStack.Last() == editor && resources.PrepareCalls == 0
                && resources.ConfirmCalls == 0 && gear.ConfirmCalls == 0 && alerts.Titles.Count == 0,
                "Saved continuation replayed a mutation, exposed raw errors, or a departed control navigated.");
            RequireSameRewardDocument(before, (scenario == "owner-aba" ? store.Get(ContactsOwnerA, runtime.Id) : store.Get(runtime.Id)).Value!);
            Console.WriteLine("PASS saved Resources continue: " + scenario);
        }
    }

    private static async Task RunResourcesPreviewLifetimeAsync(string contentRoot, IssuedPageUiContext ui)
    {
        foreach (string scenario in new[] { "zero", "saved", "applied", "applied-stale", "applied-invalid", "fault", "wrong-option", "stale-result",
            "owner-aba", "departure", "return", "detached", "selection", "navigation" })
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(
                scenario == "zero" ? "de-AT" : scenario == "saved" ? "es-ES" : "en-GB");
            var copy = AndroidSurfaceStrings.Resolve();
            var owners = new ControlledLinkedOwner();
            ResourcesNextGearProbe? gear = null;
            await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners,
                creationFinalization: true, productionCreationOverview: true,
                gearDecorator: presenter => gear = new(presenter));
            var before = scenario == "saved"
                ? PrepareActualFinalizationReadyContext(runtime, stopBeforeGear: true)
                : PrepareActualFinalizationReadyContext(runtime, stopBeforeResources: true);
            var coordinator = runtime.Coordinator;
            await HydrateFinalizationOwnerAsync(runtime, owners, before);
            await coordinator.InitializeAsync();
            await HydrateFinalizationOwnerAsync(runtime, owners, before);
            var resources = new ResourcesForwardProbe(new CharacterCreationResourcesInteractionPresenter(
                runtime.Services.GetRequiredService<ICharacterCreationResourcesService>(),
                runtime.Services.GetRequiredService<IOwnerBoundCharacterCreationResourcesService>()));
            if (scenario == "zero") resources.StateOverride = state => state with
            { Options = state.Options.Where(option => option.KarmaInvestment == 0).ToArray() };
            var editor = new CreationResourcesPage(coordinator, resources, runtime.Presenter, gear);
            var navigation = new NavigationPage(editor);
            var window = new Window(navigation);
            using var alerts = new IssuedPageAlerts(editor, window);
            await alerts.PreflightAsync();
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(editor, "OnAppearing")));
            var slider = CompletionPageControl<Slider>(editor, "creation-resources-karma-slider");
            Require(MinimalVisible(editor).OfType<Label>().Any(label => label.Text == copy["Resources.KarmaToNuyen"]),
                "Conversion needs a visible localized Karma-to-nuyen label.");
            if (scenario == "zero")
            {
                Require(!slider.IsEnabled && slider.Value == 0
                    && MinimalVisible(editor).Any(x => x.AutomationId == "creation-resources-karma-slider-scale")
                    && MinimalVisible(editor).Any(x => x.AutomationId == "creation-resources-conversion-unavailable")
                    && !MinimalVisible(editor).Any(x => x.AutomationId == "creation-resources-karma-slider-value-1"),
                    "Zero-only Core choices must retain a disabled scale and explanation without an invented amount.");
            }
            Button? next = MinimalVisible(editor).OfType<Button>().SingleOrDefault(x => x.AutomationId == "creation-resources-open-gear");
            if (scenario == "saved")
            {
                slider.Value = 1;
                await ui.DrainDispatchedAsyncVoidAsync();
            }
            var choose = CompletionPageControl<Button>(editor,
                scenario == "saved" ? "creation-resources-option-karma-1" : "creation-resources-option-karma-0");
            Exception? observationFailure = null;
            resources.BeforePrepare = () =>
            {
                Require(SynchronizationContext.Current != ui, "Resources preview blocked the UI.");
                var observed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                ui.Post(async _ =>
                {
                    try
                    {
                        Require(!choose.IsEnabled && !slider.IsEnabled && (next is null || !next.IsEnabled)
                            && MinimalVisible(editor).OfType<ActivityIndicator>().Any(x =>
                                x.AutomationId == "creation-resources-preview-progress" && x.IsRunning)
                            && MinimalVisible(editor).OfType<Label>().Any(x =>
                                x.AutomationId == "creation-resources-preview-status" && x.Text == copy["Resources.Calculating"]),
                            "Slow preview must immediately show progress and lock its controls.");
                        ((IButtonController)choose).SendClicked();
                        if (next is not null) ((IButtonController)next).SendClicked();
                        if (scenario == "owner-aba") { owners.Set(ContactsOwnerB); owners.Set(ContactsOwnerA); }
                        if (scenario is "departure" or "return") IssuedPageLifecycle(editor, "OnDisappearing");
                        if (scenario == "return") IssuedPageLifecycle(editor, "OnAppearing");
                        if (scenario == "detached") ((VerticalStackLayout)slider.Parent).Remove(slider);
                        if (scenario == "selection") slider.Value = slider.Maximum;
                        if (scenario == "navigation") await navigation.Navigation.PushAsync(new ContentPage(), animated: false);
                        observed.SetResult();
                    }
                    catch (Exception error) { observationFailure = error; observed.SetException(error); }
                }, null);
                Require(observed.Task.Wait(TimeSpan.FromSeconds(5)), "Preview blocked cancellation or progress feedback.");
                observed.Task.GetAwaiter().GetResult();
                if (scenario == "fault") throw new IOException("synthetic-private-preview-error");
            };
            if (scenario == "wrong-option")
            {
                string otherOption = resources.Load(coordinator.State).State!.Options.Single(option =>
                    option.IsEnabled && option.KarmaInvestment == 1).OptionId;
                resources.PrepareOptionOverride = _ => otherOption;
            }
            if (scenario.StartsWith("applied", StringComparison.Ordinal))
            {
                // Model the Core response for an unchanged starter allocation without a standalone receipt.
                resources.PrepareResultOverride = result =>
                {
                    var p = result.PreparedPreview!;
                    string[] unchanged = [CharacterCreationResourcesBlockers.NoChange];
                    var proof = new CharacterCreationResourcesPreview(
                        CharacterCreationResourcesSchemas.PreviewV1, CharacterCreationWizardStepIds.Resources,
                        p.Binding, p.Before, p.After, p.SelectedOption, p.BudgetBefore, p.BudgetAfter,
                        p.FinalizationContribution, unchanged, true, false, string.Empty)
                    { CompositeReviewDigest = p.StateSnapshotDigest };
                    var review = p with
                    {
                        CompositeReviewDigest = proof.CompositeReviewDigest, CanConfirm = false, Blockers = unchanged,
                        PreviewDigest = scenario == "applied-invalid" ? p.PreviewDigest
                            : CharacterCreationResourcesRules.ComputePreviewDigest(proof)
                    };
                    Require(!CreationResourcesPhoneAuthority.PreparedMatches(review, result.State!, coordinator.State),
                        "An unchanged budget must never authorize confirmation.");
                    return result with
                    {
                        State = scenario == "applied-stale" ? result.State! with { SnapshotDigest = p.PreviewDigest } : result.State,
                        Outcome = CharacterCreationResourcesOutcomes.Blocked, Blockers = unchanged, PreparedPreview = review
                    };
                };
            }
            if (scenario == "stale-result") resources.PrepareResultOverride = result => result with
            { State = result.State! with { SnapshotDigest = "sha256:" + new string('1', 64) } };
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)choose).SendClicked()));
            if (observationFailure is not null) throw observationFailure;
            resources.BeforePrepare = null;
            resources.PrepareOptionOverride = null;
            resources.PrepareResultOverride = null;
            Require(resources.PrepareCalls == 1 && resources.ConfirmCalls == 0 && gear!.LoadCalls == 0,
                "Preview or Continue double tap replayed work or saved a choice.");
            bool opened = scenario is "zero" or "saved";
            Require(navigation.Navigation.NavigationStack.Last() is CreationResourcesPreviewPage == opened,
                "A stale or failed Resources preview navigated: " + scenario);
            if (scenario == "applied")
            {
                var views = MinimalVisible(editor).ToArray();
                Require(views.OfType<Label>().Any(x => x.AutomationId == "creation-resources-already-applied"
                        && x.Text.StartsWith(copy["Resources.AlreadyApplied"], StringComparison.Ordinal))
                    && !views.Any(x => x.AutomationId is "creation-resources-preview-status"
                        or "creation-resources-option-karma-0" or "creation-resources-confirm")
                    && slider.IsEnabled, "An unchanged starter allocation should be shown as saved without another commit.");
                slider.Value = 1;
                await ui.DrainDispatchedAsyncVoidAsync();
                Require(CompletionPageControl<Button>(editor, "creation-resources-option-karma-1").IsEnabled,
                    "Already saved feedback locked a different conversion.");
                slider.Value = 0;
                await ui.DrainDispatchedAsyncVoidAsync();
                Require(MinimalVisible(editor).Any(x => x.AutomationId == "creation-resources-already-applied")
                    && resources.PrepareCalls == 1, "Returning to the known budget requested another preview.");
            }
            if (scenario is "fault" or "wrong-option" or "stale-result" or "applied-stale" or "applied-invalid")
            {
                Require(choose.IsEnabled && slider.IsEnabled
                    && MinimalVisible(editor).OfType<Label>().Any(x => x.AutomationId == "creation-resources-preview-status"
                        && x.Text == copy["Resources.CalculationUnavailable"]),
                    "Preview failure must restore controls with localized safe feedback.");
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)choose).SendClicked()));
                Require(resources.PrepareCalls == 2 && navigation.Navigation.NavigationStack.Last() is CreationResourcesPreviewPage,
                    "A failed preview lost its explicit retry.");
            }
            if (scenario == "return")
            {
                await ui.DrainDispatchedAsyncVoidAsync();
                var fresh = CompletionPageControl<Button>(editor, "creation-resources-option-karma-0");
                Require(!ReferenceEquals(fresh, choose) && fresh.IsEnabled, "Return retained an old preview operation.");
                ((IButtonController)choose).SendClicked();
                await ui.DrainDispatchedAsyncVoidAsync();
                Require(resources.PrepareCalls == 1, "A retired control admitted a preview after return.");
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)fresh).SendClicked()));
                Require(resources.PrepareCalls == 2 && navigation.Navigation.NavigationStack.Last() is CreationResourcesPreviewPage,
                    "A fresh appearance could not prepare its own preview.");
            }
            Require(resources.ConfirmCalls == 0 && alerts.Titles.Count == 0,
                "Preview committed without confirmation or exposed a raw error.");
            RequireSameRewardDocument(before, new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!);
            IssuedPageLifecycle(editor, "OnDisappearing");
            Console.WriteLine("PASS Resources preview lifetime: " + scenario);
        }
    }

    private sealed class ResourcesForwardProbe(ICharacterCreationResourcesInteractionPresenter inner)
        : ICharacterCreationResourcesInteractionPresenter
    {
        public int PrepareCalls, ConfirmCalls;
        public bool FailLoad;
        public Action? AfterConfirm;
        public Action? BeforePrepare;
        public Func<string, string>? PrepareOptionOverride;
        public Func<CharacterCreationResourcesInteractionPrepareResult, CharacterCreationResourcesInteractionPrepareResult>? PrepareResultOverride;
        public Func<CharacterCreationResourcesInteractionState, CharacterCreationResourcesInteractionState>? StateOverride;
        public CharacterCreationResourcesInteractionLoadResult Load(CharacterOverviewState display)
        {
            if (FailLoad) throw new IOException("synthetic-resources-read");
            var result = inner.Load(display);
            return StateOverride is not null && result.State is { } state ? result with { State = StateOverride(state) } : result;
        }
        public CharacterCreationResourcesInteractionPrepareResult Prepare(CharacterOverviewState display, string optionId)
        {
            PrepareCalls++;
            BeforePrepare?.Invoke();
            var result = inner.Prepare(display, PrepareOptionOverride?.Invoke(optionId) ?? optionId);
            return PrepareResultOverride?.Invoke(result) ?? result;
        }
        public CharacterCreationResourcesInteractionConfirmResult Confirm(CharacterOverviewState display, CharacterCreationResourcesConfirmation confirmation)
        { ConfirmCalls++; var result = inner.Confirm(display, confirmation); AfterConfirm?.Invoke(); return result; }
        public CharacterCreationResourcesInteractionReceiptLookupResult LookupReceipt(CharacterOverviewState display, string idempotencyKey)
            => inner.LookupReceipt(display, idempotencyKey);
    }

    private sealed class ResourcesNextGearProbe(ICharacterCreationGearInteractionPresenter inner)
        : ICharacterCreationGearInteractionPresenter
    {
        public int LoadCalls, ConfirmCalls;
        public Action? BeforeLoad;
        public CharacterCreationGearInteractionLoadResult Load(CharacterOverviewState display)
        { LoadCalls++; BeforeLoad?.Invoke(); return inner.Load(display); }
        public CharacterCreationGearInteractionPrepareResult Prepare(CharacterOverviewState display, IReadOnlyList<CharacterCreationGearSelection> basket)
            => inner.Prepare(display, basket);
        public CharacterCreationGearInteractionConfirmResult Confirm(CharacterOverviewState display, CharacterCreationGearConfirmation confirmation)
        { ConfirmCalls++; return inner.Confirm(display, confirmation); }
        public CharacterCreationGearInteractionReceiptLookupResult LookupReceipt(CharacterOverviewState display, string idempotencyKey)
            => inner.LookupReceipt(display, idempotencyKey);
    }
}
