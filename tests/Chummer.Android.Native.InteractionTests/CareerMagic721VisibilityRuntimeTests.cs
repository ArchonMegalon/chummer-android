using System.Globalization;
using Chummer.Android.Native;
using Microsoft.Maui.Controls;

internal static partial class AfterRunAuthorityHarness
{
    // Real native page, controls, coordinator and durable pending journal; the existing
    // MagicInteractionTransactions double owns rule quotes and transaction receipts.
    // This does not prove canonical Magic persistence, a process restart or Android rendering.
    internal static async Task RunCareerMagic721NativeAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            var previousCulture = CultureInfo.CurrentUICulture;
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-GB");
            try
            {
                foreach (bool initiation in new[] { false, true })
                foreach (bool modal in new[] { false, true })
                    await RunCareerMagic721VisibilityAsync(contentRoot, ui, initiation, modal);
            }
            finally { CultureInfo.CurrentUICulture = previousCulture; }
        });
    }

    private static async Task RunCareerMagic721VisibilityAsync(
        string contentRoot, IssuedPageUiContext ui, bool initiation, bool modal)
    {
        string scenario = (initiation ? "initiation" : "power") + (modal ? "/modal" : "/navigation");
        var owners = new ControlledLinkedOwner();
        await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners);
        await runtime.Coordinator.InitializeAsync();
        await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
        await runtime.LoadRunnerAsync();
        var tx = new MagicInteractionTransactions(runtime, owners, initiation ? "unknown-initiation" : "unknown");
        string directory = Path.Combine(runtime.StateDirectory, "career-magic721-recovery");
        var journal = new CareerMagicPendingStore(directory);
        SetMagicDependency(runtime.Coordinator, "_careerMagicTransactions", tx);
        SetMagicDependency(runtime.Coordinator, "_careerMagicPendingStore", journal);
        var navigation = new NavigationPage(new ContentPage());
        var page = new CareerMagicPage(runtime.Coordinator);
        await navigation.PushAsync(page, animated: false);
        var window = new Window(navigation);
        using var alerts = new IssuedPageAlerts(page, window);
        await alerts.PreflightAsync();
        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
        long revision = runtime.Coordinator.State.ContentRevision;

        bool Has(string id) => MinimalVisible(page).Any(x => x.AutomationId == id);
        Button Button(string id) => MinimalVisible(page).OfType<Button>().Single(x => x.AutomationId == id);
        Picker Picker(string id) => MinimalVisible(page).OfType<Picker>().Single(x => x.AutomationId == id);
        Task Click(Button button) => JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked()));
        async Task Pick(Picker picker, int index)
        {
            // Power selection is synchronous; initiation requotes asynchronously.
            // Exercise the real event in either case and join any work it actually starts.
            picker.SelectedIndex = index;
            await ui.DrainDispatchedAsyncVoidAsync();
        }
        async Task CoverAsync()
        {
            long appearance = IssuedPageField<long>(page, "_appearanceGeneration");
            if (modal) await navigation.Navigation.PushModalAsync(new ContentPage(), animated: false);
            else await navigation.PushAsync(new ContentPage(), animated: false);
            await ui.DrainDispatchedAsyncVoidAsync();
            // As in the existing entry harness, deliberately isolate navigation admission
            // from OnDisappearing. A queued callback must not rely on lifecycle timing.
            Require(IssuedPageField<long>(page, "_appearanceGeneration") == appearance
                && IssuedPageField<int>(page, "_subscribed") != 0,
                scenario + ": SETUP: cover unexpectedly changed page lifecycle.");
        }
        async Task UncoverAsync()
        {
            if (modal) await navigation.Navigation.PopModalAsync(animated: false);
            else await navigation.PopAsync(animated: false);
            await ui.DrainDispatchedAsyncVoidAsync();
        }

        if (initiation) await Click(Button("career-magic-initiation"));
        var choice = Picker(initiation ? "career-magic-benefit" : "career-magic-power");
        int quotes = tx.InitiationSelections.Count;
        await CoverAsync();
        await Pick(choice, 0);
        Require(tx.InitiationSelections.Count == quotes && !Has("career-magic-rating")
            && !Has("career-magic-review-initiation") && tx.Reviews == 0 && tx.Commits == 0,
            scenario + ": covered chooser accepted a retained selection.");
        await UncoverAsync();
        // The native Picker itself accepted the value even though the app handler refused it.
        // Make a fresh gesture after returning; no reflection installs application state.
        await Pick(choice, -1);
        await Pick(choice, 0);
        if (initiation)
        {
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => MinimalVisible(page).OfType<CheckBox>()
                .Single(x => x.AutomationId == "career-magic-obligations").IsChecked = true));
            await Click(Button("career-magic-review-initiation"));
        }
        else
        {
            await Pick(Picker("career-magic-rating"), 0);
            await Click(Button("career-magic-review-power"));
        }
        var confirm = Button("career-magic-confirm");
        int reviews = tx.Reviews;
        quotes = tx.InitiationSelections.Count;
        await CoverAsync();
        var stack = navigation.Navigation.NavigationStack.ToArray();
        var modals = navigation.Navigation.ModalStack.ToArray();
        await Click(confirm);
        Require(tx.Commits == 0 && tx.Lookups.Count == 0 && tx.Reviews == reviews
            && tx.InitiationSelections.Count == quotes && journal.Read(owners.Capture(), runtime.Id) is null
            && runtime.Coordinator.State.ContentRevision == revision
            && navigation.Navigation.NavigationStack.SequenceEqual(stack)
            && navigation.Navigation.ModalStack.SequenceEqual(modals),
            scenario + ": covered confirmation dispatched, persisted intent or changed navigation.");
        await UncoverAsync();
        await Click(Button("career-magic-confirm"));
        var pending = journal.Read(owners.Capture(), runtime.Id);
        Require(tx.Commits == 1 && pending is not null && pending.Operation == tx.Operation
            && Has("career-magic-recover") && !Has("career-magic-confirm"),
            scenario + ": visible confirmation did not retain the original uncertain operation.");

        var recover = Button("career-magic-recover");
        int lookups = tx.Lookups.Count;
        await CoverAsync();
        tx.FailLookup = false;
        await Click(recover);
        Require(tx.Commits == 1 && tx.Lookups.Count == lookups && Has("career-magic-recover")
            && !Has("career-magic-forward") && journal.Read(owners.Capture(), runtime.Id)?.Operation == pending!.Operation,
            scenario + ": covered recovery queried, replayed or discarded the pending operation.");
        await UncoverAsync();
        await Click(Button("career-magic-recover"));
        Require(Has("career-magic-forward") && tx.Commits == 1
            && tx.Lookups.All(x => x == pending!.Operation),
            scenario + ": visible recovery did not resolve the original operation without replay.");

        // Recreate the page and journal, not the process or transaction double. No in-memory
        // page resolution may clear the file without a fresh lookup and presenter refresh.
        IssuedPageLifecycle(page, "OnDisappearing");
        await navigation.PopAsync(animated: false);
        journal = new CareerMagicPendingStore(directory);
        SetMagicDependency(runtime.Coordinator, "_careerMagicPendingStore", journal);
        page = new CareerMagicPage(runtime.Coordinator);
        await navigation.PushAsync(page, animated: false);
        using var reopenedAlerts = new IssuedPageAlerts(page, window);
        await reopenedAlerts.PreflightAsync();
        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
        Require(Has("career-magic-recover") && !Has("career-magic-confirm")
            && journal.Read(owners.Capture(), runtime.Id)?.Operation == pending!.Operation,
            scenario + ": reopened page lost the durable pending operation.");
        await Click(Button("career-magic-recover"));
        await Click(Button("career-magic-forward"));
        Require(tx.Commits == 1 && tx.Lookups.All(x => x == pending!.Operation)
            && journal.Read(owners.Capture(), runtime.Id) is null
            && runtime.Coordinator.State.ContentRevision == revision + 1
            && runtime.Coordinator.State.SavedRevision == revision + 1
            && navigation.CurrentPage is BuildPage && !navigation.Navigation.NavigationStack.Contains(page)
            && owners.ActiveLeases == 0 && alerts.Titles.Count == 0 && reopenedAlerts.Titles.Count == 0,
            scenario + ": recovery failed to refresh, clear resolved intent or advance without replay.");
        IssuedPageLifecycle(page, "OnDisappearing");
    }
}
