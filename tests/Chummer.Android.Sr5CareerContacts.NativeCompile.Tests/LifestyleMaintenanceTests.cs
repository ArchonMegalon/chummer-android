using System.Text.Json;
using Chummer.Android.Native;
using Chummer.Contracts.Characters;

namespace Chummer.Android.Native
{
    internal sealed record CareerLifestyleMaintenancePending;

    public sealed partial class RunnerSessionCoordinator
    {
        internal readonly Guid LifestyleId = Guid.NewGuid();
        internal int MaintenanceReads, MaintenanceWrites, MaintenancePreviews;
        internal bool Uncertain, NotApplied;
        internal bool MaintenanceForm;
        internal readonly Guid MaintenanceQualityId = Guid.NewGuid();
        internal Task? NextMaintenancePreview, NextMaintenanceSave;
        internal CareerLifestyleMaintenanceDraft? LastMaintenanceDraft;
        internal Func<Task<CareerLifestyleMaintenanceScreen?>>? NextRead;
        internal CareerSocialEntry CaptureCareerSocialEntry() => Current;
        internal bool IsCareerLifestyleMaintenanceIdentityCurrent(CareerSocialEntry entry) =>
            entry.OwnerKey == Current.OwnerKey && entry.Workspace == Current.Workspace;
        internal string? CareerLifestyleMaintenanceUnavailableReason => null;

        internal CareerLifestyleMaintenanceScreen Lifestyles()
        {
            if (Uncertain && MaintenanceWrites > 0) return new(Current, new(), null, null);
            var configuration = new CharacterCreationLifestyleConfiguration(LifestyleId, "low", "Bolt Hole", "standard",
                "month", 1, 100m, 0, false, false, 0, 0, 0, 0, "", "", "", []);
            if (MaintenanceForm) configuration = configuration with
            {
                Qualities = [new(MaintenanceQualityId, "source-quality", "Original text", false, false, false)
                    { TextSelection = new("custom", null) }]
            };
            var row = new CharacterCareerLifestyleMaintenanceEntry(LifestyleId, "Bolt Hole", configuration, 2000m, null);
            if (MaintenanceForm)
            {
                // Narrow source projections for the real form, including its quality prompt controls.
                var state = JsonSerializer.Deserialize<CharacterCareerLifestyleMaintenanceState>(JsonSerializer.Serialize(new
                {
                    options = new[]
                    {
                        new { optionId = "low", name = "Low", baseCost = 2000m, defaultIncrementId = "month", sourceBook = "Core", page = "1" },
                        new { optionId = "high", name = "High", baseCost = 10000m, defaultIncrementId = "month", sourceBook = "Core", page = "1" }
                    },
                    entries = MaintenanceWrites == 0 || NotApplied ? new[] { row } : Array.Empty<CharacterCareerLifestyleMaintenanceEntry>(),
                    authority = new
                    {
                        qualityOptions = new[]
                        {
                            new
                            {
                                optionId = "source-quality", name = "Source quality", sourceBook = "Core", page = "1",
                                isSelectable = true, eligibilityIsExact = true, blockers = Array.Empty<string>(),
                                mechanics = new { prompt = new { allowCustom = true, choices = new[] { new { choiceId = "catalogue", text = "Catalogue text" } } } }
                            }
                        }
                    }
                }), new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
                return new(Current, null, state, null);
            }
            return new(Current, null, new([], MaintenanceWrites == 0 || NotApplied ? [row] : [], 0), null);
        }

        internal Task<CareerLifestyleMaintenanceScreen?> LoadCareerLifestyleMaintenanceAsync(
            CareerSocialEntry entry, Func<bool> current, CancellationToken token)
        {
            ++MaintenanceReads;
            var read = NextRead;
            NextRead = null;
            return read is null ? Task.FromResult<CareerLifestyleMaintenanceScreen?>(Lifestyles()) : read();
        }

        internal async Task<CareerLifestyleMaintenanceReview?> PreviewCareerLifestyleMaintenanceAsync(
            CareerLifestyleMaintenanceScreen screen, CareerLifestyleMaintenanceDraft draft, Func<bool> current, CancellationToken token)
        {
            ++MaintenancePreviews;
            LastMaintenanceDraft = draft;
            var request = new CharacterCareerLifestyleMaintenanceRequest(default, Guid.NewGuid(), draft.LifestyleId,
                draft.Kind, draft.OptionId, draft.Name);
            var command = new CharacterCareerLifestyleMaintenanceCommand(request,
                new(Current.OwnerKey, default, Current.Revision, "source", "aux", "rules", "runtime", "instance"));
            var quote = new CharacterCareerLifestyleMaintenanceQuote(Guid.NewGuid(), "Low", "Core", "1",
                draft.Name, 2000m, 2000m, 1, 2000m, false);
            var review = new CareerLifestyleMaintenanceReview(screen, new(command, quote, "preview"));
            var delay = NextMaintenancePreview;
            NextMaintenancePreview = null;
            if (delay is not null) await delay;
            return review;
        }

        internal async Task<CareerLifestyleMaintenanceResolution?> ConfirmCareerLifestyleMaintenanceAsync(
            CareerLifestyleMaintenanceReview review, Func<bool> current, CancellationToken token)
        {
            ++MaintenanceWrites;
            var delay = NextMaintenanceSave;
            NextMaintenanceSave = null;
            if (delay is not null) await delay;
            if (NotApplied)
                return new(CareerLifestyleMaintenanceStatus.NotApplied, Current, null);
            if (Uncertain)
                return new(CareerLifestyleMaintenanceStatus.Pending, Current, new());
            var preview = review.Preview!;
            Current = Current with { Revision = Current.Revision + 1 };
            var receipt = new CharacterCareerLifestyleMaintenanceReceipt(preview.Command with { ExplicitlyConfirmed = true },
                preview.Quote, "command", Current.Revision, "payload", "previous", "receipt");
            return new(CareerLifestyleMaintenanceStatus.Saved, Current, null, receipt);
        }

        internal Task<CareerLifestyleMaintenanceResolution?> RecoverCareerLifestyleMaintenanceAsync(
            CareerLifestyleMaintenanceScreen screen, Func<bool> current, CancellationToken token) =>
            throw new InvalidOperationException("Reload must not trigger recovery.");
        internal void CancelCareerLifestyleMaintenance(CareerLifestyleMaintenanceReview review) { }
    }
}

internal static partial class Program
{
    private const string Maintenance = "sr5-career-lifestyle-maintenance-";
    private static bool Has(CareerLifestyleMaintenancePage page, string id) =>
        Views(page).OfType<VisualElement>().Any(view => view.IsVisible && view.AutomationId == Maintenance + id);

    private static async Task<CareerLifestyleMaintenancePage> OpenLifestylesAsync(RunnerSessionCoordinator coordinator, bool canGoBack = false)
    {
        var page = new CareerLifestyleMaintenancePage(coordinator, coordinator.Current);
        if (canGoBack)
        {
            var navigation = new NavigationPage(new ContentPage());
            await navigation.PushAsync(page, animated: false);
        }
        else _ = new NavigationPage(page);
        Lifecycle(page, "OnAppearing");
        await page.AppearanceRead.WaitAsync(TimeSpan.FromSeconds(5));
        await page.CompleteInitialNavigationAsync();
        Equal(1, coordinator.MaintenanceReads, "one initial read");
        return page;
    }

    private static Task<CareerLifestyleMaintenanceScreen?> FailedRead() => throw new IOException("private read failure");

    private static async Task<CareerLifestyleMaintenancePage> AfterFailedRefreshAsync(RunnerSessionCoordinator coordinator)
    {
        var page = await OpenLifestylesAsync(coordinator);
        await ClickAsync(page, Button(page, Maintenance + "delete-" + coordinator.LifestyleId.ToString("D")));
        coordinator.NextRead = FailedRead;
        await ClickAsync(page, Button(page, Maintenance + "confirm"));
        Equal(1, coordinator.MaintenanceWrites, "one write");
        Check(Has(page, "reload") && !Has(page, "add"), "only read-only reload available");
        Check(!VisibleText(page).Contains("private"), "private read error suppressed");
        return page;
    }

    private static async Task LifestyleSaveAsync()
    {
        var coordinator = new RunnerSessionCoordinator();
        var page = await AfterFailedRefreshAsync(coordinator);
        Check(Has(page, "saved"), "confirmed result must survive failed reload");
        Equal(PhoneStrings.Get("CareerLifestyleMaintenanceSaved", "missing translation"),
            Find<Label>(page, Maintenance + "saved").Text!, "localized saved result");
        Check(Has(page, "read-error"), "refresh error shown separately");
        await ClickAsync(page, Button(page, Maintenance + "reload"));
        Check(!Has(page, "read-error"), "no stale refresh failure");
        Check(Has(page, "saved") && Has(page, "add") && !Has(page, "reload"), "confirmed result and refreshed list");
        Check(!VisibleText(page).Contains("Bolt Hole"), "deleted lifestyle no longer present");
        Equal(3, coordinator.MaintenanceReads, "reload reads once");
        Equal(1, coordinator.MaintenanceWrites, "reload does not repeat the write");
        Equal(1, coordinator.MaintenancePreviews, "reload does not prepare another change");
        await ClickAsync(page, Button(page, Maintenance + "add"));
        Check(!Has(page, "saved"), "new draft retires the previous receipt");
        await OnContactsUiThreadAsync(async () =>
        {
            foreach (bool failure in new[] { false, true })
            {
                await LifestyleBusyReviewAsync(failure);
                await LifestyleBusySaveAsync(failure);
            }
        });
    }

    private static async Task LifestyleReadAsync()
    {
        var coordinator = new RunnerSessionCoordinator { NextRead = FailedRead };
        var page = await OpenLifestylesAsync(coordinator);
        Check(Has(page, "reload") && !Has(page, "saved"), "initial failure offers a read");
        await ClickAsync(page, Button(page, Maintenance + "reload"));
        Check(Has(page, "add") && !Has(page, "reload"), "recovered controls");
        Check(!Has(page, "read-error") && !VisibleText(page).Contains("could not be checked"), "successful refresh clears old failure");
        Equal(0, coordinator.MaintenanceWrites, "initial read retry is read-only");
    }

    private static async Task LifestylePendingAsync()
    {
        var coordinator = new RunnerSessionCoordinator { Uncertain = true };
        var page = await AfterFailedRefreshAsync(coordinator);
        Check(Has(page, "pending") && !Has(page, "saved"), "pending outcome stays distinct from a save");
        await ClickAsync(page, Button(page, Maintenance + "reload"));
        Check(Has(page, "recover") && !Has(page, "saved") && !Has(page, "add"), "pending outcome can only be checked");
        Equal(1, coordinator.MaintenanceWrites, "pending command not replayed");
    }

    private static async Task LifestyleNotAppliedAsync()
    {
        var coordinator = new RunnerSessionCoordinator { NotApplied = true };
        var page = await AfterFailedRefreshAsync(coordinator);
        Check(Has(page, "not-applied") && !Has(page, "saved"), "refused change stays distinct from a save");
        await ClickAsync(page, Button(page, Maintenance + "reload"));
        Check(Has(page, "not-applied") && VisibleText(page).Contains("Bolt Hole"), "unchanged lifestyle still visible");
        Equal(1, coordinator.MaintenanceWrites, "no repeat after refusal");
    }

    private static async Task<CareerLifestyleMaintenancePage> OpenLifestyleFormAsync(RunnerSessionCoordinator coordinator, bool canGoBack = false)
    {
        coordinator.MaintenanceForm = true;
        var page = await OpenLifestylesAsync(coordinator, canGoBack);
        await ClickAsync(page, Button(page, Maintenance + "edit-" + coordinator.LifestyleId.ToString("D")));
        return page;
    }

    private static Dictionary<string, string> FillLifestyleForm(CareerLifestyleMaintenancePage page, RunnerSessionCoordinator coordinator)
    {
        const string source = "sr5-career-lifestyle-";
        Find<Picker>(page, Maintenance + "tier").SelectedIndex = 1;
        string choice = source + "text-choice-" + coordinator.MaintenanceQualityId;
        Find<Picker>(page, choice).SelectedIndex = 0;
        Find<Picker>(page, choice).SelectedIndex = 1;
        var style = Find<Picker>(page, source + "style");
        style.SelectedIndex = style.Items.Count - 1;
        var values = new Dictionary<string, string>
        {
            [Maintenance + "name"] = "Entered lifestyle",
            [Maintenance + "percentage"] = "75", [Maintenance + "roommates"] = "2",
            [source + "area"] = "1", [source + "comforts"] = "2", [source + "security"] = "3",
            [source + "bonus-lp"] = "4", [source + "city"] = "Entered city",
            [source + "district"] = "Entered district", [source + "borough"] = "Entered borough",
            [source + "extra-" + coordinator.MaintenanceQualityId] = "Entered source text"
        };
        foreach (var (id, value) in values) Find<Entry>(page, id).Text = value;
        foreach (string id in new[] { Maintenance + "split", Maintenance + "trust", source + "quality-lp-" + coordinator.MaintenanceQualityId })
            Find<Switch>(page, id).IsToggled = true;
        return values;
    }

    private static (VisualElement View, bool Enabled)[] LifestyleControlStates(CareerLifestyleMaintenancePage page) =>
        Views(page).OfType<VisualElement>()
            .Where(view => (view is Entry or Picker or Switch or Microsoft.Maui.Controls.Button) && view.AutomationId != Maintenance + "close")
            .Select(view => (view, view.IsEnabled)).ToArray();

    private static void CheckLifestyleBusy(CareerLifestyleMaintenancePage page, Task action, VisualElement body,
        (VisualElement View, bool Enabled)[] controls)
    {
        Check(!action.IsCompleted && !body.IsEnabled && controls.All(control => !control.View.IsEnabled),
            "in-flight action disables every form field, selector, toggle and action");
        Check(Has(page, "busy") && Find<ActivityIndicator>(page, Maintenance + "progress").IsRunning,
            "in-flight feedback stays visible and running");
        Check(Button(page, Maintenance + "close").IsEnabled, "Back remains available during the reply");
    }

    private static void CheckLifestyleReturned(CareerLifestyleMaintenancePage page, VisualElement body,
        (VisualElement View, bool Enabled)[] controls)
    {
        Check(body.IsEnabled && !Has(page, "busy") && !Find<ActivityIndicator>(page, Maintenance + "progress").IsRunning,
            "returned action restores the form and retires busy feedback");
        foreach (var control in controls)
            Equal(control.Enabled, control.View.IsEnabled, "prior enabled state retained for " + control.View.AutomationId);
    }

    private static void CheckLifestyleDraft(CareerLifestyleMaintenancePage page, RunnerSessionCoordinator coordinator,
        Dictionary<string, string> values)
    {
        foreach (var (id, value) in values)
            Equal(value, Find<Entry>(page, id).Text, "returned draft retains " + id);
        Equal(1, Find<Picker>(page, Maintenance + "tier").SelectedIndex, "source tier retained");
        var style = Find<Picker>(page, "sr5-career-lifestyle-style");
        Equal(style.Items.Count - 1, style.SelectedIndex, "source style retained");
        Equal(1, Find<Picker>(page, "sr5-career-lifestyle-text-choice-" + coordinator.MaintenanceQualityId).SelectedIndex,
            "quality prompt choice retained");
        Check(Views(page).OfType<Switch>().All(toggle => toggle.IsToggled), "base and source switches retain entered values");
        Check(Button(page, Maintenance + "review").IsEnabled, "returned draft can be reviewed again");
    }

    private static async Task LifestyleBusyReviewAsync(bool failure)
    {
        var coordinator = new RunnerSessionCoordinator();
        var page = await OpenLifestyleFormAsync(coordinator);
        var values = FillLifestyleForm(page, coordinator);
        var name = Find<Entry>(page, Maintenance + "name");
        var body = (VisualElement)name.Parent!;
        Find<Entry>(page, "sr5-career-lifestyle-comforts").IsEnabled = false;
        var controls = LifestyleControlStates(page);
        Check(controls.Count(control => control.View is Picker) == 4 && controls.Count(control => control.View is Switch) == 3,
            "fixture exercises base selectors and source prompt, quality, style and toggle controls");
        var delayed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var readStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var read = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        coordinator.NextMaintenancePreview = delayed.Task;
        if (failure) coordinator.NextRead = async () =>
        {
            readStarted.SetResult();
            await read.Task;
            return coordinator.Lifestyles();
        };
        var review = Button(page, Maintenance + "review");
        ((IButtonController)review).SendClicked();
        var action = page.LastAction;
        CheckLifestyleBusy(page, action, body, controls);
        Check(ReferenceEquals(name, Find<Entry>(page, Maintenance + "name")), "busy feedback does not rebuild the submitted form");
        ((IButtonController)review).SendClicked();
        ((IButtonController)Button(page, Maintenance + "draft-cancel")).SendClicked();
        Check(ReferenceEquals(action, page.LastAction), "busy taps do not replace the admitted review");
        Equal(1, coordinator.MaintenancePreviews, "one held review");
        var submitted = coordinator.LastMaintenanceDraft ?? throw new InvalidOperationException("Review did not receive a draft.");
        var configuration = submitted.Configuration ?? throw new InvalidOperationException("Review did not receive source configuration.");
        Equal("Entered lifestyle", submitted.Name, "review receives the entered name");
        Equal("Entered city", configuration.City, "review receives source configuration edits");
        Equal("Entered source text", configuration.Qualities.Single().Extra, "review receives quality text");
        if (failure)
        {
            delayed.SetException(new IOException("private preview failure"));
            await readStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            CheckLifestyleBusy(page, action, body, controls);
            read.SetResult();
        }
        else delayed.SetResult();
        await action.WaitAsync(TimeSpan.FromSeconds(5));
        CheckLifestyleReturned(page, body, controls);
        if (!failure)
        {
            var confirm = Button(page, Maintenance + "confirm");
            Check(confirm.IsEnabled && VisibleText(page).Contains("Entered lifestyle"), "reply provides a usable matching review");
            await ClickAsync(page, Button(page, Maintenance + "cancel"));
            await ClickAsync(page, confirm);
        }
        CheckLifestyleDraft(page, coordinator, values);
        Check(!VisibleText(page).Contains("private"), "preview recovery suppresses private exception details");
        await ClickAsync(page, review);
        Equal(1, coordinator.MaintenancePreviews, "detached review cannot submit a second preview");
        Equal(0, coordinator.MaintenanceWrites, "review and cancellation do not save");
        // A fresh review uses fresh edits, rather than the earlier accepted quote.
        Find<Entry>(page, Maintenance + "name").Text = "Changed after reply";
        await ClickAsync(page, Button(page, Maintenance + "review"));
        Equal(2, coordinator.MaintenancePreviews, "fresh draft remains reviewable after the reply");
        Check(VisibleText(page).Contains("Changed after reply"), "new review reflects subsequent edits");
    }

    private static async Task LifestyleBusySaveAsync(bool failure)
    {
        var coordinator = new RunnerSessionCoordinator();
        var page = await OpenLifestyleFormAsync(coordinator);
        var values = FillLifestyleForm(page, coordinator);
        await ClickAsync(page, Button(page, Maintenance + "review"));
        var confirm = Button(page, Maintenance + "confirm");
        var cancel = Button(page, Maintenance + "cancel");
        var body = (VisualElement)confirm.Parent!;
        cancel.IsEnabled = false;
        var controls = LifestyleControlStates(page);
        var delayed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var readStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var read = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        coordinator.NextMaintenanceSave = delayed.Task;
        coordinator.NextRead = async () =>
        {
            readStarted.SetResult();
            await read.Task;
            return coordinator.Lifestyles();
        };
        ((IButtonController)confirm).SendClicked();
        var action = page.LastAction;
        CheckLifestyleBusy(page, action, body, controls);
        ((IButtonController)confirm).SendClicked();
        ((IButtonController)cancel).SendClicked();
        Check(ReferenceEquals(action, page.LastAction), "busy taps cannot replace the admitted save");
        Equal(1, coordinator.MaintenanceWrites, "one submitted save");
        if (failure) delayed.SetException(new IOException("private save failure"));
        else delayed.SetResult();
        await readStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        CheckLifestyleBusy(page, action, body, controls);
        read.SetResult();
        await action.WaitAsync(TimeSpan.FromSeconds(5));
        CheckLifestyleReturned(page, body, controls);
        Check(!Has(page, "confirm"), "returned result retires the submitted confirmation");
        if (failure) CheckLifestyleDraft(page, coordinator, values);
        else Check(Has(page, "saved") && Button(page, Maintenance + "add").IsEnabled, "saved reply restores list actions");
        Check(!VisibleText(page).Contains("private"), "save recovery suppresses private exception details");
        await ClickAsync(page, confirm);
        await ClickAsync(page, cancel);
        Equal(1, coordinator.MaintenanceWrites, "late confirmation cannot replay the submitted save");
        Equal(1, coordinator.MaintenancePreviews, "save and readback do not prepare another command");
        Equal(2, coordinator.MaintenanceReads, "save result causes one readback");
    }

    private static async Task LifestyleStaleAsync(string change)
    {
        var coordinator = new RunnerSessionCoordinator();
        var page = await AfterFailedRefreshAsync(coordinator);
        var delayed = new TaskCompletionSource<CareerLifestyleMaintenanceScreen?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var previous = coordinator.Lifestyles();
        coordinator.NextRead = () => delayed.Task;
        ((IButtonController)Button(page, Maintenance + "reload")).SendClicked();
        var inFlight = page.LastAction;
        Check(!inFlight.IsCompleted, "read in progress");
        if (change == "departure") Lifecycle(page, "OnDisappearing");
        else
        {
            coordinator.Current = change switch
            {
                "owner" => coordinator.Current with { OwnerKey = "owner-b" },
                "workspace" => coordinator.Current with { Workspace = "workspace-b" },
                _ => coordinator.Current with { Revision = coordinator.Current.Revision + 1 }
            };
            page.NotifyCoordinatorChanged();
            Check(Has(page, "changed") && !Has(page, "reload"), "retired page offers guidance without old actions");
        }
        Check(!Has(page, "saved") && !Has(page, "read-error") && !VisibleText(page).Contains("could not be checked"), "retired page clears status");
        delayed.SetResult(previous);
        await inFlight.WaitAsync(TimeSpan.FromSeconds(5));
        Check(!Has(page, "saved") && !Has(page, "add"), "late result cannot restore old data");
        Equal(1, coordinator.MaintenanceWrites, "late completion did not write");
        await OnContactsUiThreadAsync(async () =>
        {
            foreach (bool save in new[] { false, true })
                await LifestyleBusyStaleAsync(change, save);
            if (change == "departure") await LifestyleBusyStaleAsync("return", save: false);
        });
    }

    private static async Task LifestyleBusyStaleAsync(string change, bool save)
    {
        var coordinator = new RunnerSessionCoordinator();
        var page = await OpenLifestyleFormAsync(coordinator, canGoBack: true);
        if (save) await ClickAsync(page, Button(page, Maintenance + "review"));
        var delayed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (save) coordinator.NextMaintenanceSave = delayed.Task;
        else coordinator.NextMaintenancePreview = delayed.Task;
        var submit = Button(page, Maintenance + (save ? "confirm" : "review"));
        var body = (VisualElement)submit.Parent!;
        ((IButtonController)submit).SendClicked();
        var action = page.LastAction;
        Check(!action.IsCompleted && !body.IsEnabled, "review or save is held before retiring the page");
        if (change is "departure" or "return")
        {
            var navigation = page.Navigation;
            var previous = navigation.NavigationStack[^2];
            ((IButtonController)Button(page, Maintenance + "close")).SendClicked();
            await Task.Yield();
            Check(previous.Navigation.NavigationStack.Count == 1
                && ReferenceEquals(previous, previous.Navigation.NavigationStack[0]), "Back navigates while a reply is held");
            Lifecycle(page, "OnDisappearing");
            if (change == "return")
            {
                await previous.Navigation.PushAsync(page, animated: false);
                Lifecycle(page, "OnAppearing");
                await page.AppearanceRead.WaitAsync(TimeSpan.FromSeconds(5));
                Check(!Button(page, Maintenance + "add").IsEnabled, "returned page stays blocked until the old action releases");
            }
        }
        else
        {
            coordinator.Current = change switch
            {
                "owner" => coordinator.Current with { OwnerKey = "owner-b" },
                "workspace" => coordinator.Current with { Workspace = "workspace-b" },
                _ => coordinator.Current with { Revision = coordinator.Current.Revision + 1 }
            };
            page.NotifyCoordinatorChanged();
            Check(Has(page, "changed") && Button(page, Maintenance + "close").IsEnabled,
                "identity changes retire old actions and keep Back available");
        }
        delayed.SetResult();
        await action.WaitAsync(TimeSpan.FromSeconds(5));
        Check(body.IsEnabled && !Has(page, "saved") && !Has(page, "confirm"), "stale reply restores container state without restoring its result");
        if (change == "return") Check(Button(page, Maintenance + "add").IsEnabled, "fresh appearance becomes usable after old action completes");
        else Check(!Has(page, "add"), "retired page cannot regain editing from a late reply");
        await ClickAsync(page, submit);
        Equal(1, coordinator.MaintenancePreviews, "late controls do not prepare another review");
        Equal(save ? 1 : 0, coordinator.MaintenanceWrites, "late controls do not replay a submitted save");
    }
}
