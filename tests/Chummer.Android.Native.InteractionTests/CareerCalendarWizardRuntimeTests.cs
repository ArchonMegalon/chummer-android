using System.Globalization;
using Chummer.Android.Native;
using Chummer.Infrastructure.Workspaces;
using Chummer.Presentation.Overview;
using Microsoft.Maui.Controls;

internal static partial class AfterRunAuthorityHarness
{
    internal static async Task RunCalendarWizardAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            var previousApp = Application.Current;
            var previousCulture = CultureInfo.CurrentUICulture;
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-GB");
            var app = new ReviewRouteApplication();
            Application.Current = app;
            var window = (Window)((Microsoft.Maui.IApplication)app).CreateWindow(null!);
            bool observeShellLists = false;
            int shellLists = 0;
            await using var runtime = new NativeRewardRuntime(contentRoot,
                beforeShellWorkspaceList: () => { if (observeShellLists) shellLists++; });
            await runtime.Coordinator.InitializeAsync();
            await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(15));
            await runtime.LoadRunnerAsync();
            var store = new FileWorkspaceStore(runtime.StateDirectory);
            var original = store.Get(runtime.Id).Value!;
            Sr5DowntimeCalendarWizardPage? page = null;
            IssuedPageAlerts? alerts = null;
            bool accept = false, departDuringConfirmation = false;

            async Task OpenAsync(Page? parent = null, bool shellHost = false)
            {
                alerts?.Dispose();
                if (page is not null) IssuedPageLifecycle(page, "OnDisappearing");
                page = new Sr5DowntimeCalendarWizardPage(runtime.Coordinator);
                if (shellHost)
                {
                    var shell = new Shell();
                    shell.Items.Add(new ShellContent { Content = page });
                    window.Page = shell;
                    await ui.DrainDispatchedAsyncVoidAsync();
                    Require(ReferenceEquals(shell.CurrentPage, page), "Calendar must be the current Shell page.");
                }
                else if (parent is null)
                    window.Page = page;
                else
                {
                    var navigation = new NavigationPage(parent);
                    window.Page = navigation;
                    await navigation.PushAsync(page);
                }
                await ui.DrainDispatchedAsyncVoidAsync();
                IssuedPageLifecycle(page, "OnDisappearing");
                await ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
                await ui.DrainDispatchedAsyncVoidAsync();
                alerts = new IssuedPageAlerts(page, window, args =>
                {
                    Require(args.Title == "Confirm Calendar change" && args.Accept == "Confirm",
                        "Unexpected dialog before Calendar save.");
                    Require(!args.Message.Contains("sha256:") && !args.Message.Contains(runtime.Id.Value),
                        "Confirmation exposes technical authority instead of the chosen change.");
                    if (departDuringConfirmation) IssuedPageLifecycle(page, "OnDisappearing");
                    args.SetResult(accept);
                });
                RefreshCalendar(page);
            }

            async Task ClickAsync(string id)
            {
                var button = MinimalVisible(page!).OfType<Button>().Single(x => x.AutomationId == id);
                Require(button.IsEnabled, "Visible Calendar action is disabled: " + id);
                await ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked());
                await ui.DrainDispatchedAsyncVoidAsync();
            }

            void RequireWeekReceipt(string expected)
            {
                var week = MinimalVisible(page!).OfType<Label>()
                    .Single(x => x.AutomationId == "sr5-downtime-calendar-receipt-week");
                Require(week.Text == expected, "The calendar receipt lost the reviewed action or date.");
            }

            void RequireReview()
            {
                Require(!MinimalVisible(page!).Any(x => x.AutomationId == "sr5-downtime-calendar-receipt-week"),
                    "A calendar preview displayed a saved week receipt.");
                Require(!MinimalVisible(page!).Any(x => x is Entry or Microsoft.Maui.Controls.Editor or Picker),
                    "Review still exposes editable inputs that are not the confirmed preview.");
                Require(!CalendarField<Entry>(page!, "_week").IsEnabled
                    && !CalendarField<Picker>(page!, "_operation").IsEnabled,
                    "Reviewed form remains interactive.");
                var actions = MinimalVisible(page!).OfType<Button>().Select(x => x.AutomationId).Order().ToArray();
                Require(actions.SequenceEqual(new[] { "sr5-downtime-calendar-apply", "sr5-downtime-calendar-edit-review" }),
                    "Unexpected Calendar review actions: " + string.Join(", ", actions));
                MinimalRequireNoMachineValues(page!);
            }

            try
            {
                await OpenAsync();
                MinimalRequireNoMachineValues(page!);
                Require(!MinimalVisible(page!).OfType<Label>().Any(x => string.IsNullOrWhiteSpace(x.Text)),
                    "Empty status cards are still displayed.");
                Require(!MinimalVisible(page!).OfType<Label>().Any(x => x.Text is "Saved week" or "Notes color"),
                    "Labels for unavailable fields remain visible.");
                Entry year = CalendarField<Entry>(page!, "_year");
                Entry week = CalendarField<Entry>(page!, "_week");
                foreach (var (typedYear, typedWeek) in new[] { ("20780", "12"), ("2078", "120") })
                {
                    Require(year.MaxLength >= typedYear.Length && week.MaxLength >= typedWeek.Length,
                        "A pasted date would be truncated into a different campaign week.");
                    year.Text = typedYear;
                    week.Text = typedWeek;
                    int alertCount = alerts!.Titles.Count;
                    await ClickAsync("sr5-downtime-calendar-review");
                    Require(alerts.Titles.Count == alertCount + 1 && alerts.Titles.Last() == "Preview unavailable",
                        "An invalid campaign date must explain why it cannot be reviewed.");
                    Require(year.Text == typedYear && week.Text == typedWeek
                        && !CalendarField<Sr5DowntimeCalendarDesktopSession>(page!, "_session").State.CanApply,
                        "Invalid campaign dates must remain editable without opening a confirmation.");
                    RequireSameRewardDocument(original, store.Get(runtime.Id).Value!);
                }
                year.Text = "2078";
                week.Text = "12";
                await ClickAsync("sr5-downtime-calendar-review");
                RequireReview();
                var old = CalendarField<Sr5DowntimeCalendarJournal>(page!, "_journal");
                RequireSameRewardDocument(original, store.Get(runtime.Id).Value!);
                int alertsBeforeCancel = alerts!.Titles.Count;
                await ClickAsync("sr5-downtime-calendar-apply"); // Cancel the actual MAUI confirmation.
                Require(!CalendarField<Sr5DowntimeCalendarDesktopSession>(page!, "_session").State.CanApply
                    && alerts!.Titles.Count == alertsBeforeCancel + 1, "Cancel retained confirmation or did not show a dialog.");
                RequireSameRewardDocument(original, store.Get(runtime.Id).Value!);

                await ClickAsync("sr5-downtime-calendar-edit-review");
                Require(CalendarField<Entry>(page!, "_week") is { IsEnabled: true, Text: "12" }
                    && !Sr5DowntimeCalendarJournalStore.CreateDefault().TryRead(out _, out var blocker)
                    && string.IsNullOrEmpty(blocker), "Change preview failed to restore input and discard only its review.");
                CalendarField<Entry>(page!, "_week").Text = "14";
                await ClickAsync("sr5-downtime-calendar-review");
                var fresh = CalendarField<Sr5DowntimeCalendarJournal>(page!, "_journal");
                Require(fresh.ActionId != old.ActionId && fresh.Review.Preview.Week == 14,
                    "Changing inputs reused the old reviewed operation.");
                await OpenAsync(shellHost: true);
                RequireReview();
                Require(!CalendarField<Sr5DowntimeCalendarDesktopSession>(page!, "_session").State.CanApply
                    && CalendarField<Entry>(page!, "_week").Text == "14",
                    "Reopen restored confirmation or forgot the reviewed form values.");
                accept = true;
                observeShellLists = true;
                await ClickAsync("sr5-downtime-calendar-apply");
                observeShellLists = false;
                Require(shellLists == 0,
                    "An exact saved Calendar add unnecessarily repeated shell roster/inbound synchronization.");
                var added = store.Get(runtime.Id).Value!;
                var editor = await runtime.Coordinator.PrepareCareerCalendarEditAsync();
                Require(added.ContentRevision == original.ContentRevision + 1 && editor?.Weeks.Count == 1
                    && editor.Weeks[0].Year == 2078 && editor.Weeks[0].Week == 14,
                    "One confirmed button did not save the newly reviewed week exactly once.");
                MinimalRequireNoMachineValues(page!);
                Require(MinimalVisible(page!).OfType<Label>().Count(x => x.Text == "Calendar change saved.") == 1
                    && !MinimalVisible(page!).Any(x => x is Entry or Microsoft.Maui.Controls.Editor or Picker),
                    "Success duplicates receipts or leaves the old form interactive.");
                RequireWeekReceipt("2078 · Week 14 added");

                await ClickAsync("sr5-downtime-calendar-clear-applied");
                Require(CalendarField<Label>(page!, "_receiptWeek").Text == string.Empty,
                    "Clearing a calendar receipt left its previous date on the page.");
                CalendarField<Picker>(page!, "_operation").SelectedIndex = 1;
                Require(CalendarField<Picker>(page!, "_weekPicker").Items[0] == "2078 · Week 14",
                    "Week choice exposes GUIDs instead of a readable date.");
                CalendarField<Editor>(page!, "_notes").Text = "A quiet week.";
                await ClickAsync("sr5-downtime-calendar-review");
                RequireReview();
                Require(MinimalVisibleText(page!).Contains("A quiet week."), "Reviewed notes are not shown before saving.");
                // Incomplete shell context must still use the ordinary refresh.
                typeof(Chummer.Presentation.Shell.ShellPresenter).GetProperty("State")!
                    .SetValue(runtime.Shell, runtime.Shell.State with { Commands = [] });
                shellLists = 0;
                observeShellLists = true;
                await ClickAsync("sr5-downtime-calendar-apply");
                observeShellLists = false;
                Require(shellLists > 0, "An incomplete shell skipped its required refresh after Calendar edit.");
                var edited = store.Get(runtime.Id).Value!;
                editor = await runtime.Coordinator.PrepareCareerCalendarEditAsync();
                Require(edited.ContentRevision == added.ContentRevision + 1 && editor!.Weeks.Single().Notes == "A quiet week.",
                    "Typed week selection saved the wrong notes or duplicated the change.");
                RequireWeekReceipt("2078 · Week 14 edited");
                Require(!MinimalVisibleText(page!).Contains("A quiet week."), "Calendar notes leaked into the receipt.");

                await ClickAsync("sr5-downtime-calendar-clear-applied");
                CalendarField<Picker>(page!, "_operation").SelectedIndex = 2;
                await ClickAsync("sr5-downtime-calendar-review");
                RequireReview();
                departDuringConfirmation = true;
                await ClickAsync("sr5-downtime-calendar-apply");
                RequireSameRewardDocument(edited, store.Get(runtime.Id).Value!);
                Require(!CalendarField<Sr5DowntimeCalendarDesktopSession>(page!, "_session").State.CanApply,
                    "A departed confirmation granted save permission.");
                departDuringConfirmation = false;
                await OpenAsync();
                await ClickAsync("sr5-downtime-calendar-apply");
                var deleted = store.Get(runtime.Id).Value!;
                editor = await runtime.Coordinator.PrepareCareerCalendarEditAsync();
                Require(deleted.ContentRevision == edited.ContentRevision + 1 && editor!.Weeks.Count == 0,
                    "Reconfirmed delete did not remove exactly the reviewed week.");
                RequireWeekReceipt("2078 · Week 14 deleted");
                await OpenAsync();
                RequireWeekReceipt("2078 · Week 14 deleted");
                MinimalRequireNoMachineValues(page!);
                Require(MinimalVisible(page!).OfType<Button>().Single().AutomationId == "sr5-downtime-calendar-clear-applied",
                    "Applied receipt reopen offers another save or an editable form.");
                RequireSameRewardDocument(deleted, store.Get(runtime.Id).Value!);

                var parent = new ContentPage();
                await OpenAsync(parent);
                var receipt = CalendarField<Sr5DowntimeCalendarJournal>(page!, "_journal");
                await ClickAsync("sr5-downtime-calendar-leave");
                Require(window.Page is NavigationPage navigation && ReferenceEquals(navigation.CurrentPage, parent),
                    "Leaving a saved calendar did not return to the page that opened it.");
                Require(Sr5DowntimeCalendarJournalStore.CreateDefault().TryRead(out var retained, out _)
                    && retained.ActionId == receipt.ActionId && retained.Phase == Sr5DowntimeCalendarJournalPhase.Applied,
                    "Leaving the calendar cleared or replaced its saved operation.");
                RequireSameRewardDocument(deleted, store.Get(runtime.Id).Value!);
                ui.AssertHealthy();
                Console.WriteLine("PASS actual Calendar buttons: staged form/review, cancel, edit/review replacement, reopen/reconfirm, exact add/edit/delete, departed-dialog rejection, single saved receipt and no machine identifiers.");
            }
            finally
            {
                alerts?.Dispose();
                if (page is not null) IssuedPageLifecycle(page, "OnDisappearing");
                app.CloseWindow(window);
                Application.Current = previousApp!;
                CultureInfo.CurrentUICulture = previousCulture;
            }
        });
        await CheckCalendarIsoWeekBoundariesAsync(contentRoot);
        await CheckTrainingScreenAfterRunnerSwitchAsync(contentRoot);
        await CheckUnavailableTrainingAttributesAsync(contentRoot);
        await CheckCalendarReadFeedbackAsync(contentRoot);
        await CheckTrainingPlanFeedbackAsync(contentRoot);
        await CheckTrainingReadRetryAsync(contentRoot);
        await CheckTrainingCompletionReviewIntentAsync(contentRoot);
        await CheckCalendarReviewCheckpointAsync(contentRoot);
    }

    private static async Task CheckCalendarIsoWeekBoundariesAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            var previousApp = Application.Current;
            var previousCulture = CultureInfo.CurrentUICulture;
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-GB");
            var app = new ReviewRouteApplication();
            Application.Current = app;
            var window = (Window)((Microsoft.Maui.IApplication)app).CreateWindow(null!);
            await using var runtime = new NativeRewardRuntime(contentRoot);
            await runtime.Coordinator.InitializeAsync();
            await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(15));
            await runtime.LoadRunnerAsync();
            var store = new FileWorkspaceStore(runtime.StateDirectory);
            var original = store.Get(runtime.Id).Value!;
            var authority = new RunnerSessionSr5DowntimeCalendarAuthority(runtime.Coordinator);
            using var backend = new CalendarReviewCheckpointBackend();
            var journalStore = Sr5DowntimeCalendarJournalStore.CreateIsolated(backend);
            var page = new Sr5DowntimeCalendarWizardPage(runtime.Coordinator, authority, journalStore);
            var navigation = new NavigationPage(page);
            bool accept = false;
            async Task ClickAsync(string id)
            {
                Require(ReferenceEquals(window.Page, navigation) && ReferenceEquals(page.Window, window)
                    && ReferenceEquals(navigation.CurrentPage, page),
                    "ISO week Calendar action has no current page in its real Window: " + id);
                var button = MinimalVisible(page).OfType<Button>().Single(x => x.AutomationId == id);
                Require(button.IsEnabled, "ISO week Calendar action is disabled: " + id);
                await ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked());
                await ui.DrainDispatchedAsyncVoidAsync();
            }
            try
            {
                window.Page = navigation;
                await ui.DrainDispatchedAsyncVoidAsync();
                IssuedPageLifecycle(page, "OnDisappearing");
                await ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
                await ui.DrainDispatchedAsyncVoidAsync();
                RefreshCalendar(page);
                using var alerts = new IssuedPageAlerts(page, window, args =>
                {
                    Require(args.Title is "Preview unavailable" or "Confirm Calendar change",
                        "Unexpected ISO week Calendar dialog: " + args.Title);
                    if (args.Title == "Confirm Calendar change")
                        Require(args.Accept == "Confirm" && args.Cancel == "Cancel"
                            && args.Message == CalendarField<Label>(page, "_preview").Text,
                            "ISO week confirmation must offer cancellation of the visible preview.");
                    args.SetResult(accept);
                });
                var year = CalendarField<Entry>(page, "_year");
                var week = CalendarField<Entry>(page, "_week");
                year.Text = "2083";
                week.Text = "53";
                await ClickAsync("sr5-downtime-calendar-review");
                var session = CalendarField<Sr5DowntimeCalendarDesktopSession>(page, "_session");
                Require(alerts.Titles.SequenceEqual(new[] { "Preview unavailable" })
                    && session.State.Preview is null && !session.State.CanApply
                    && year.IsEnabled && week.IsEnabled && year.Text == "2083" && week.Text == "53",
                    "The short ISO year 2083 must reject week 53 without a review or lost input.");
                Require(backend.Writes == 0 && !journalStore.TryRead(out _, out var blocker)
                    && string.IsNullOrEmpty(blocker), "Invalid ISO week created a durable review.");
                RequireSameRewardDocument(original, store.Get(runtime.Id).Value!);

                year.Text = "2082";
                week.Text = "53";
                int alertCount = alerts.Titles.Count;
                await ClickAsync("sr5-downtime-calendar-review");
                Require(alerts.Titles.Count == alertCount
                    && CalendarField<Sr5DowntimeCalendarJournal>(page, "_journal").Review.Preview is
                        { Year: 2082, Week: 53, Operation: Sr5DowntimeCalendarOperation.Add },
                    "The native Calendar must preview the supported long ISO year 2082 week 53.");
                await ClickAsync("sr5-downtime-calendar-apply");
                Require(alerts.Titles.Count == alertCount + 1 && alerts.Titles.Last() == "Confirm Calendar change"
                    && !session.State.CanApply,
                    "Cancelling the actual week 53 confirmation must clear apply authorization.");
                RequireSameRewardDocument(original, store.Get(runtime.Id).Value!);

                accept = true;
                await ClickAsync("sr5-downtime-calendar-apply");
                var saved = store.Get(runtime.Id).Value!;
                var editor = await runtime.Coordinator.PrepareCareerCalendarEditAsync();
                Require(saved.ContentRevision == original.ContentRevision + 1 && editor?.Weeks.Count == 1
                    && editor.Weeks[0].Year == 2082 && editor.Weeks[0].Week == 53,
                    "Confirming week 53 must save exactly that week once.");
                await ClickAsync("sr5-downtime-calendar-clear-applied");
                accept = false;
                alertCount = alerts.Titles.Count;
                await ClickAsync("sr5-downtime-calendar-review");
                Require(alerts.Titles.Count == alertCount
                    && CalendarField<Sr5DowntimeCalendarJournal>(page, "_journal").Review.Preview is
                        { Year: 2083, Week: 1, Operation: Sr5DowntimeCalendarOperation.Add },
                    "The native next-week command must roll 2082-W53 forward to 2083-W01.");
                RequireSameRewardDocument(saved, store.Get(runtime.Id).Value!);
                await ClickAsync("sr5-downtime-calendar-apply");
                Require(alerts.Titles.Count == alertCount + 1 && alerts.Titles.Last() == "Confirm Calendar change"
                    && !CalendarField<Sr5DowntimeCalendarDesktopSession>(page, "_session").State.CanApply,
                    "Cancelling the rollover confirmation must clear apply authorization.");
                RequireSameRewardDocument(saved, store.Get(runtime.Id).Value!);
                ui.AssertHealthy();
                Console.WriteLine("PASS native Calendar ISO weeks: invalid 2083-W53 leaves runner and journal unchanged; 2082-W53 saves once; 2083-W01 rollover preview and explicit cancellations.");
            }
            finally
            {
                IssuedPageLifecycle(page, "OnDisappearing");
                app.CloseWindow(window);
                Application.Current = previousApp!;
                CultureInfo.CurrentUICulture = previousCulture;
            }
        });
    }

    private static async Task CheckCalendarReviewCheckpointAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            var previousApp = Application.Current;
            var previousCulture = CultureInfo.CurrentUICulture;
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-GB");
            var app = new ReviewRouteApplication();
            Application.Current = app;
            var window = (Window)((Microsoft.Maui.IApplication)app).CreateWindow(null!);
            try
            {
                foreach (string transition in new[] { "save", "failure", "lost-response", "training-buttons", "owner", "owner-aba", "activation", "runner", "departure" })
                {
                    var owners = new ControlledLinkedOwner();
                    await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners);
                    await runtime.Coordinator.InitializeAsync();
                    await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(15));
                    await runtime.LoadRunnerAsync();
                    var workspaceStore = new FileWorkspaceStore(runtime.StateDirectory);
                    var original = workspaceStore.Get(runtime.Id).Value!;
                    var authority = new RunnerSessionSr5DowntimeCalendarAuthority(runtime.Coordinator);
                    var binding = (await authority.LoadAsync()).Binding!;
                    using var backend = new CalendarReviewCheckpointBackend();
                    var journalStore = Sr5DowntimeCalendarJournalStore.CreateIsolated(backend);
                    using var trainingBackend = new TrainingRetryBackend();
                    var trainingStore = new Sr5DowntimeTrainingStore(trainingBackend);
                    string owner = owners.Capture().Owner.NormalizedValue;
                    var start = new DateOnly(2080, 1, 1);
                    var trainingPlan = trainingStore.Confirm(trainingStore.Review(owner, binding, Sr5TrainingSubject.Attribute,
                        "Body practice", start, start.AddDays(7), "GM agreed"), owner, binding);
                    trainingBackend.FailReads = transition == "failure";
                    var page = new Sr5DowntimeCalendarWizardPage(runtime.Coordinator, authority, journalStore);
                    typeof(Sr5DowntimeCalendarWizardPage).GetField("_trainingStore",
                        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(page, trainingStore);
                    window.Page = new NavigationPage(page);
                    await ui.DrainDispatchedAsyncVoidAsync();
                    IssuedPageLifecycle(page, "OnDisappearing");
                    await ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
                    await ui.DrainDispatchedAsyncVoidAsync();
                    T Find<T>(string id) where T : Element => IssuedElements(page).OfType<T>().Single(x => x.AutomationId == id);
                    var year = Find<Entry>("sr5-downtime-calendar-year");
                    var week = Find<Entry>("sr5-downtime-calendar-iso-week");
                    var review = Find<Button>("sr5-downtime-calendar-review");
                    var save = Find<Button>("sr5-downtime-calendar-apply");
                    var progress = Find<ActivityIndicator>("sr5-downtime-calendar-loading");
                    var status = Find<Label>("sr5-downtime-calendar-status");
                    var preview = Find<Label>("sr5-downtime-calendar-preview");
                    var trainingGoal = Find<Entry>("sr5-training-goal");
                    string completionId = "sr5-training-complete-" + trainingPlan.OperationId.ToString("D");
                    string completionLabel = Sr5CareerFlowStrings.Format("Choose an attribute for {0}", trainingPlan.Goal);
                    var loadedPlans = CalendarField<IReadOnlyList<Sr5DowntimeTrainingPlan>>(page, "_trainingPlans");
                    var completion = transition == "training-buttons" ? Find<Button>(completionId) : null;
                    year.Text = "2078"; week.Text = "12";
                    trainingGoal.Text = "Keep this training draft";
                    int trainingWrites = trainingBackend.Writes;
                    using var alerts = new IssuedPageAlerts(page, window, args =>
                    {
                        Require(args.Title == "Confirm Calendar change" && args.Message == preview.Text,
                            "Save confirmation differs from the visible durable review.");
                        args.SetResult(true);
                    });
                    async Task ClickAsync(Button button)
                    {
                        Require(button.IsVisible && button.IsEnabled, "Calendar checkpoint action unavailable: " + button.AutomationId);
                        await ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked());
                        await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(TimeSpan.FromSeconds(45));
                    }
                    void RequireCompletion(Button expected, bool enabled)
                    {
                        var active = Find<Button>(completionId);
                        Require(ReferenceEquals(active, expected) && active.IsVisible && active.IsEnabled == enabled
                            && active.Text == completionLabel,
                            "Training completion identity, enablement or label changed unexpectedly: " + transition);
                    }
                    async Task RequireStaleCompletionAsync(Button stale, string invalidation)
                    {
                        Require(!IssuedElements(page).OfType<Button>().Any(x => ReferenceEquals(x, stale)),
                            "An invalidated training completion remains active after " + invalidation);
                        int pages = page.Navigation.NavigationStack.Count;
                        // Dispatch the retained control directly, even though it has left the page.
                        await ui.BeginAsyncVoid(() => ((IButtonController)stale).SendClicked()).WaitAsync(TimeSpan.FromSeconds(45));
                        await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(TimeSpan.FromSeconds(45));
                        Require(page.Navigation.NavigationStack.Count == pages
                            && ReferenceEquals(page.Navigation.NavigationStack.LastOrDefault(), page)
                            && trainingBackend.Writes == trainingWrites,
                            "A stale training completion navigated or wrote storage after " + invalidation);
                    }
                    void RequireCheckpointLocked()
                    {
                        Require(progress.IsVisible && progress.IsRunning
                            && SemanticProperties.GetDescription(progress) == Sr5CareerFlowStrings.Text("Preparing calendar preview…")
                            && status.Text == Sr5CareerFlowStrings.Text("Preparing calendar preview…"),
                            "A delayed review checkpoint has no accessible progress feedback.");
                        Require(!review.IsEnabled && !save.IsEnabled && !year.IsEnabled && !week.IsEnabled
                            && !Find<Picker>("sr5-downtime-calendar-operation").IsEnabled
                            && !Find<Picker>("sr5-downtime-calendar-week").IsEnabled
                            && !Find<Editor>("sr5-downtime-calendar-notes").IsEnabled
                            && !Find<Entry>("sr5-downtime-calendar-notes-color").IsEnabled
                            && !Find<Button>("sr5-downtime-lifestyles").IsEnabled
                            && !Find<Border>("sr5-downtime-training-card").IsEnabled,
                            "A delayed review checkpoint still accepts calendar edits or another Downtime action.");
                        if (completion is not null)
                        {
                            Require(ReferenceEquals(loadedPlans, CalendarField<IReadOnlyList<Sr5DowntimeTrainingPlan>>(page, "_trainingPlans")),
                                "Enablement-only refresh replaced the loaded training plans.");
                            RequireCompletion(completion, enabled: false);
                        }
                    }
                    progress.PropertyChanged += (_, args) =>
                    {
                        if (args.PropertyName == nameof(progress.IsRunning) && progress.IsRunning
                            && SemanticProperties.GetDescription(progress) == Sr5CareerFlowStrings.Text("Preparing calendar preview…"))
                            RequireCheckpointLocked();
                    };
                    Task? checkpoint = null;
                    try
                    {
                        if (transition == "failure")
                        {
                            trainingBackend.FailReads = false;
                            trainingBackend.PauseNextRead();
                            var retry = Find<Button>("sr5-training-retry-read");
                            Require(retry.IsVisible && retry.IsEnabled, "Expected an independent training reload.");
                            checkpoint = ui.BeginAsyncVoid(() => ((IButtonController)retry).SendClicked());
                            await trainingBackend.ReadStarted.Task.WaitAsync(TimeSpan.FromSeconds(15));
                            Require(review.IsEnabled, "Reading training plans disabled the calendar.");
                        }
                        if (completion is not null)
                        {
                            RequireCompletion(completion, enabled: true);
                            RefreshCalendar(page);
                            RequireCompletion(completion, enabled: true);
                        }
                        backend.FailWrite = transition is "failure" or "training-buttons";
                        backend.LoseWriteResponse = transition == "lost-response";
                        backend.PauseNextWrite();
                        if (checkpoint is null)
                        {
                            checkpoint = ui.BeginAsyncVoid(() => ((IButtonController)review).SendClicked());
                        }
                        else
                        {
                            // The pump completes its current task when all overlapping
                            // handlers finish. Keep the paused read and Review on that task.
                            Require(!checkpoint.IsCompleted, "Training reload finished before Calendar Review.");
                            int starts = ui.AsyncVoidStarts;
                            ((IButtonController)review).SendClicked();
                            Require(ui.AsyncVoidStarts > starts, "Calendar Review did not start during training reload.");
                        }
                        await backend.WriteStarted.Task.WaitAsync(TimeSpan.FromSeconds(15));
                        Require(!checkpoint.IsCompleted, "Checkpoint fixture did not delay the production Review button.");
                        trainingBackend.ReleaseRead();
                        RequireCheckpointLocked();
                        RefreshCalendar(page);
                        RequireCheckpointLocked();
                        // Deliberately dispatch duplicate controls despite their disabled views.
                        ((IButtonController)review).SendClicked();
                        ((IButtonController)save).SendClicked();
                        ((IButtonController)Find<Button>("sr5-training-review")).SendClicked();
                        ((IButtonController)Find<Button>("sr5-downtime-lifestyles")).SendClicked();
                        Require(backend.Writes == 1 && trainingBackend.Writes == trainingWrites && alerts.Titles.Count == 0,
                            "A delayed checkpoint admitted another journal write, training action or confirmation.");
                        if (transition is "owner" or "owner-aba")
                        {
                            owners.Set(ContactsOwnerB);
                            if (transition == "owner-aba") owners.Set(Chummer.Contracts.Owners.OwnerScope.LocalSingleUser);
                        }
                        else if (transition == "activation")
                            await runtime.Coordinator.SwitchWorkspaceAsync(runtime.Coordinator.State.OpenWorkspaces.Single(x => x.Id == original.Id));
                        else if (transition == "runner") await runtime.LoadRunnerAsync();
                        else if (transition == "departure") IssuedPageLifecycle(page, "OnDisappearing");
                        backend.ReleaseWrite();
                        await checkpoint.WaitAsync(TimeSpan.FromSeconds(45));
                        await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(TimeSpan.FromSeconds(45));
                        Require((transition == "departure" || !progress.IsRunning) && backend.UiIo == 0,
                            "Review storage blocked the UI or left visible progress running.");
                        RequireSameRewardDocument(original, workspaceStore.Get(original.Id).Value!);
                        if (transition is "failure" or "lost-response" or "training-buttons")
                        {
                            Require(year.IsEnabled && week.IsEnabled && year.Text == "2078" && week.Text == "12"
                                && trainingGoal.Text == "Keep this training draft"
                                && Find<Border>("sr5-downtime-training-card").IsEnabled && !save.IsEnabled,
                                "A failed checkpoint lost a draft or enabled an uncheckpointed save.");
                            if (transition == "lost-response")
                            {
                                string retained = backend.Payload;
                                await ClickAsync(review);
                                Require(backend.Writes == 1 && backend.Payload == retained,
                                    "A lost checkpoint response replaced the possibly stored review.");
                            }
                            else if (completion is not null)
                            {
                                Require(ReferenceEquals(loadedPlans, CalendarField<IReadOnlyList<Sr5DowntimeTrainingPlan>>(page, "_trainingPlans")),
                                    "Finishing a failed calendar checkpoint replaced the training plans.");
                                RequireCompletion(completion, enabled: true);
                                RefreshCalendar(page);
                                RequireCompletion(completion, enabled: true);

                                const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                                await ((Task)typeof(Sr5DowntimeCalendarWizardPage).GetMethod("LoadTrainingPlansAsync", flags)!
                                    .Invoke(page, new object[] { CancellationToken.None })!).WaitAsync(TimeSpan.FromSeconds(45));
                                RefreshCalendar(page);
                                var reloadedPlans = CalendarField<IReadOnlyList<Sr5DowntimeTrainingPlan>>(page, "_trainingPlans");
                                var replacement = Find<Button>(completionId);
                                Require(reloadedPlans.Single() == loadedPlans.Single()
                                    && !ReferenceEquals(reloadedPlans.Single(), loadedPlans.Single())
                                    && !ReferenceEquals(replacement, completion),
                                    "Freshly read plan references reused the previous completion button.");
                                RequireCompletion(replacement, enabled: true);
                                await RequireStaleCompletionAsync(completion, "training reload");

                                IssuedPageLifecycle(page, "OnDisappearing");
                                RefreshCalendar(page);
                                Require(!IssuedElements(page).OfType<Button>().Any(x => x.AutomationId == completionId),
                                    "Departure retained a training completion button.");
                                await RequireStaleCompletionAsync(replacement, "departure");
                                await ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")).WaitAsync(TimeSpan.FromSeconds(45));
                                await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(TimeSpan.FromSeconds(45));
                                var returned = Find<Button>(completionId);
                                Require(!ReferenceEquals(returned, replacement) && !ReferenceEquals(returned, completion),
                                    "Re-entry reused a completion from the departed appearance.");
                                RequireCompletion(returned, enabled: true);
                                await RequireStaleCompletionAsync(replacement, "re-entry");

                                RequireSameRewardDocument(original, workspaceStore.Get(original.Id).Value!);
                                var reward = await runtime.PrepareRewardAsync();
                                await reward.ConfirmAsync();
                                var rewarded = workspaceStore.Get(original.Id).Value!;
                                await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(TimeSpan.FromSeconds(45));
                                RefreshCalendar(page);
                                Require(runtime.Id == original.Id && rewarded.ContentRevision == original.ContentRevision + 1
                                    && runtime.Coordinator.State.DisplayOwnerContext!.Value.Owner.NormalizedValue == owner
                                    && !IssuedElements(page).OfType<Button>().Any(x => x.AutomationId == completionId)
                                    && !MinimalVisible(page).OfType<Label>().Any(x => x.Text?.Contains(trainingPlan.Goal, StringComparison.Ordinal) == true),
                                    "An invalid saved-revision binding retained the old completion or training label.");
                                await RequireStaleCompletionAsync(returned, "saved runner binding change");
                                await ClickAsync(Find<Button>("sr5-training-retry-read"));
                                var rebound = Find<Button>(completionId);
                                Require(!ReferenceEquals(rebound, returned) && !ReferenceEquals(rebound, replacement)
                                    && !ReferenceEquals(rebound, completion),
                                    "Reloading a valid binding reused an invalidated completion.");
                                RequireCompletion(rebound, enabled: true);
                                await RequireStaleCompletionAsync(returned, "binding reload");
                                Require(trainingBackend.Writes == trainingWrites
                                    && trainingStore.Read(owner, original.Id.Value).Single() == trainingPlan,
                                    "Completion refresh or invalidation changed the saved training plan.");
                                RequireSameRewardDocument(rewarded, workspaceStore.Get(original.Id).Value!);
                                Console.WriteLine("PASS training completion buttons: same control and label through disabled/enabled refresh; fresh plan references rebuild; reload, departure, re-entry and invalid binding reject stale controls without navigation or writes.");
                            }
                        }
                        else if (transition is "owner" or "owner-aba" or "activation" or "runner")
                        {
                            Require(!review.IsEnabled && !save.IsEnabled && !MinimalVisible(page).Contains(preview)
                                && CalendarField<Sr5DowntimeCalendarJournal?>(page, "_journal") is null,
                                "A late checkpoint published review authority after " + transition);
                            Require(journalStore.TryReadRetained(out var retained, out _) && retained!.Review.WorkspaceId == original.Id.Value
                                && retained.Review.Preview.Week == 12 && retained.CoreOwnerId == owner && backend.Writes == 1,
                                "A stale checkpoint lost or reassigned the original owner's retained review.");
                        }
                        else
                        {
                            if (transition == "departure")
                            {
                                Require(CalendarField<Sr5DowntimeCalendarJournal?>(page, "_journal") is null,
                                    "A departed appearance adopted the late review.");
                                await ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
                                await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(TimeSpan.FromSeconds(45));
                            }
                            Require(preview.Text.Contains("2078 · Week 12", StringComparison.Ordinal) && save.IsEnabled
                                && year.Text == "2078" && week.Text == "12" && trainingGoal.Text == "Keep this training draft",
                                "The completed checkpoint did not show the exact review or preserve drafts.");
                            if (transition == "save")
                            {
                                await ClickAsync(save);
                                var editor = await runtime.Coordinator.PrepareCareerCalendarEditAsync();
                                Require(editor!.Weeks.Single() is { Year: 2078, Week: 12 }
                                    && workspaceStore.Get(original.Id).Value!.ContentRevision == original.ContentRevision + 1,
                                    "Save did not apply exactly the visible review once.");
                                await ClickAsync(Find<Button>("sr5-downtime-calendar-clear-applied"));
                                Find<Picker>("sr5-downtime-calendar-operation").SelectedIndex = 1;
                                var notes = Find<Editor>("sr5-downtime-calendar-notes");
                                var color = Find<Entry>("sr5-downtime-calendar-notes-color");
                                notes.Text = "A quiet training week."; color.Text = "#112233";
                                backend.PauseNextWrite();
                                checkpoint = ui.BeginAsyncVoid(() => ((IButtonController)review).SendClicked());
                                await backend.WriteStarted.Task.WaitAsync(TimeSpan.FromSeconds(15));
                                RequireCheckpointLocked();
                                Require(notes.Text == "A quiet training week." && color.Text == "#112233",
                                    "Checkpointing an edit lost its notes draft.");
                                backend.ReleaseWrite();
                                await checkpoint.WaitAsync(TimeSpan.FromSeconds(45));
                                await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(TimeSpan.FromSeconds(45));
                                Require(preview.Text.Contains(notes.Text, StringComparison.Ordinal) && preview.Text.Contains(color.Text, StringComparison.Ordinal),
                                    "The notes review differs from the checkpointed edit.");
                                await VerifyCalendarCoveredSaveAsync(runtime, ui, page, journalStore, backend);
                                await VerifyCalendarDepartedEditDraftAsync(runtime, ui, page, journalStore, backend);
                                await ClickAsync(review);
                                await ClickAsync(save);
                                editor = await runtime.Coordinator.PrepareCareerCalendarEditAsync();
                                Require(editor!.Weeks.Single() is { Notes: "A quiet training week.", NotesColor: "#112233" }
                                    && workspaceStore.Get(original.Id).Value!.ContentRevision == original.ContentRevision + 2,
                                    "Save did not apply exactly the visible notes review once.");
                                await ClickAsync(Find<Button>("sr5-downtime-calendar-clear-applied"));
                                Find<Picker>("sr5-downtime-calendar-operation").SelectedIndex = 1;
                                notes.Text = "Retain this exact interrupted save.";
                                color.Text = "#556677";
                                await ClickAsync(review);
                                await VerifyCalendarCoveredApplyingAsync(runtime, ui, page, journalStore, backend);
                            }
                        }
                        Console.WriteLine("PASS delayed Calendar Review checkpoint: " + transition);
                    }
                    finally
                    {
                        trainingBackend.ReleaseRead();
                        backend.ReleaseWrite();
                        if (checkpoint is not null) await checkpoint.WaitAsync(TimeSpan.FromSeconds(45));
                        IssuedPageLifecycle(page, "OnDisappearing");
                        await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(TimeSpan.FromSeconds(45));
                    }
                }
            }
            finally
            {
                app.CloseWindow(window);
                Application.Current = previousApp!;
                CultureInfo.CurrentUICulture = previousCulture;
            }
        });
    }

    private sealed class CalendarReviewCheckpointBackend : ISr5CareerCheckpointBackend, IDisposable
    {
        private readonly SynchronizationContext? _ui = SynchronizationContext.Current;
        private readonly int _uiThread = Environment.CurrentManagedThreadId;
        private readonly ManualResetEventSlim _release = new(true);
        internal TaskCompletionSource WriteStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource RemoveStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal string Payload = string.Empty;
        internal int Writes, UiIo;
        internal bool FailWrite, LoseWriteResponse;
        internal void PauseNextWrite()
        {
            WriteStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _release.Reset();
        }
        internal void ReleaseWrite() => _release.Set();
        internal void PauseNextRemove()
        {
            RemoveStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _release.Reset();
        }
        private void ObserveIo()
        {
            if (ReferenceEquals(SynchronizationContext.Current, _ui) || Environment.CurrentManagedThreadId == _uiThread)
                Interlocked.Increment(ref UiIo);
        }
        public string Read() { ObserveIo(); return Payload; }
        public void Write(string payload)
        {
            ObserveIo();
            Interlocked.Increment(ref Writes);
            if (!FailWrite) Payload = payload; // An admitted durable fence can finish after a switch.
            WriteStarted.TrySetResult();
            if (!_release.Wait(TimeSpan.FromSeconds(15))) throw new TimeoutException("Calendar checkpoint fixture was not released.");
            if (FailWrite || LoseWriteResponse) throw new IOException("Calendar checkpoint response unavailable.");
        }
        public void Remove()
        {
            ObserveIo();
            Payload = string.Empty;
            RemoveStarted.TrySetResult();
            if (!_release.Wait(TimeSpan.FromSeconds(15)))
                throw new TimeoutException("Calendar removal fixture not released.");
        }
        public void Dispose() => _release.Dispose();
    }

    internal static async Task CheckTrainingPlanFeedbackAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            using var account = new ActualAccountFixture();
            await account.Owner.InitializeAsync();
            await using var runtime = new NativeRewardRuntime(contentRoot, governedConsequences: true,
                linkedOwners: account.Owner, accountService: account.Account);
            await runtime.Coordinator.InitializeAsync();
            await runtime.LoadRunnerAsync();
            var store = new FileWorkspaceStore(runtime.StateDirectory);
            var original = store.Get(runtime.Id).Value!;
            using var backend = new TrainingRetryBackend
            {
                Storage = new FileSr5CareerCommandJournalBackend(runtime.StateDirectory, Sr5CareerCommandJournalDomain.DowntimeTraining)
            };
            var plans = new Sr5DowntimeTrainingStore(backend);
            var owner = runtime.Coordinator.State.DisplayOwnerContext!.Value.Owner.NormalizedValue;
            var page = new Sr5DowntimeCalendarWizardPage(runtime.Coordinator);
            typeof(Sr5DowntimeCalendarWizardPage).GetField("_trainingStore",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(page, plans);
            _ = new Window(new NavigationPage(page));
            T Find<T>(string name) where T : Element => IssuedElements(page).OfType<T>().Single(e => e.AutomationId == "sr5-training-" + name);
            var progress = Find<ActivityIndicator>("action-progress");
            var review = Find<Button>("review");
            var save = Find<Button>("save");
            var cancel = Find<Button>("cancel");
            var goal = Find<Entry>("goal");
            async Task Click(Button button)
            {
                Require(button.IsEnabled && button.IsVisible, "Training action unavailable.");
                await ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked());
                await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(TimeSpan.FromSeconds(45));
            }
            var busyLabels = new List<string>();
            progress.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName != nameof(progress.IsRunning) || !progress.IsRunning) return;
                var button = save.IsVisible ? save : review;
                Require(!button.IsEnabled && !cancel.IsEnabled && progress.IsVisible, "Training action still accepts input during its read.");
                busyLabels.Add(button.Text);
                if (button == review) goal.Text = "Late edit";
            };
            try
            {
                await backend.RequireOffUiAsync(async () =>
                {
                    IssuedPageLifecycle(page, "OnAppearing");
                    await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(TimeSpan.FromSeconds(45));
                }, "First training open", minimumReads: 1, expectedWrites: 0);
                goal.Text = "Practice Body";
                Require(goal.MaxLength == 256 && Find<Entry>("authority").MaxLength == 1024,
                    "Training descriptive text limits must remain bounded.");
                Find<Entry>("authority").Text = "GM approved";
                foreach (var (field, pasted) in new[]
                {
                    ("start", "2080-04-059"), ("start", "2080-04-05x"),
                    ("end", "2080-04-129"), ("end", "2080-04-12x"),
                    ("start", "2081-02-29"), ("end", "2080-4-12")
                })
                {
                    Find<Entry>("start").Text = "2080-04-05";
                    Find<Entry>("end").Text = "2080-04-12";
                    var input = Find<Entry>(field);
                    PasteTrainingDate(input, pasted);
                    await Click(review);
                    var persisted = plans.Read(owner, runtime.Id.Value);
                    Require(input.Text == pasted && input.IsEnabled && persisted.Count == 0 && busyLabels.Count == 0
                        && !save.IsVisible && !Find<Label>("preview").IsVisible
                        && Find<Label>("status").Text.Contains("YYYY-MM-DD", StringComparison.Ordinal),
                        $"Invalid training {field} paste must stay editable with ISO correction before review: input={input.Text}, plans={persisted.Count}.");
                    RequireSameRewardDocument(original, store.Get(runtime.Id).Value!);
                }
                Find<Entry>("start").Text = "2080-04-05";
                Find<Entry>("end").Text = "2080-04-04";
                await Click(review);
                Require(busyLabels.Count == 0 && plans.Read(owner, runtime.Id.Value).Count == 0
                    && Find<Label>("status").Text == Sr5CareerFlowStrings.Text("Enter a goal, scheduling authority and valid game dates, with the end after the start."),
                    "Invalid dates should give immediate feedback before loading the runner.");
                Find<Entry>("end").Text = "2080-04-12";
                await backend.RequireOffUiAsync(() => Click(review), "Review", minimumReads: 2, expectedWrites: 1);
                var pending = plans.Read(owner, runtime.Id.Value).Single();
                Require(pending.Goal == "Practice Body" && pending.Phase == Sr5TrainingPlanPhase.Review && !progress.IsRunning,
                    "The review must bind the inputs from the original tap.");
                Require(pending.StartsOn == new DateOnly(2080, 4, 5) && pending.EndsBefore == new DateOnly(2080, 4, 12)
                    && Find<Label>("preview").IsVisible && save.IsVisible,
                    "Corrected full dates must open the real training preview with exactly the chosen range.");
                await backend.RequireOffUiAsync(() => Click(save), "Confirm", minimumReads: 2, expectedWrites: 1);
                var saved = plans.Read(owner, runtime.Id.Value).Single();
                Require(saved.OperationId == pending.OperationId && saved.Goal == pending.Goal && saved.Phase == Sr5TrainingPlanPhase.Planned
                    && busyLabels.SequenceEqual(new[] { Sr5CareerFlowStrings.Text("Checking training plan…"), Sr5CareerFlowStrings.Text("Saving training plan…") })
                    && !progress.IsVisible && !progress.IsRunning && review.IsEnabled,
                    "The original review must save once and restore the form.");
                RequireSameRewardDocument(original, store.Get(runtime.Id).Value!);
                Console.WriteLine("PASS training scheduling dates: digit/character suffixes retained and rejected, invalid ISO/order rejected without writes, corrected range reviewed and confirmed once.");
            }
            finally { IssuedPageLifecycle(page, "OnDisappearing"); }
        });
    }

    internal static async Task CheckTrainingReadRetryAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            using var account = new ActualAccountFixture();
            await account.Owner.InitializeAsync();
            await using var runtime = new NativeRewardRuntime(contentRoot, governedConsequences: true,
                linkedOwners: account.Owner, accountService: account.Account);
            await runtime.Coordinator.InitializeAsync();
            await runtime.LoadRunnerAsync();
            var workspaceStore = new FileWorkspaceStore(runtime.StateDirectory);
            var original = workspaceStore.Get(runtime.Id).Value!;
            var owner = runtime.Coordinator.State.DisplayOwnerContext!.Value;
            var binding = (await new RunnerSessionSr5DowntimeCalendarAuthority(runtime.Coordinator).LoadAsync()).Binding!;
            using var backend = new TrainingRetryBackend();
            var plans = new Sr5DowntimeTrainingStore(backend);
            var review = plans.Review(owner.Owner.NormalizedValue, binding, Sr5TrainingSubject.Attribute,
                "Original Body plan", new DateOnly(2080, 4, 5), new DateOnly(2080, 4, 12), "Original GM agreement");
            string reviewedPayload = backend.Payload;
            backend.FailReads = true;
            var page = new Sr5DowntimeCalendarWizardPage(runtime.Coordinator);
            const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            typeof(Sr5DowntimeCalendarWizardPage).GetField("_trainingStore", flags)!.SetValue(page, plans);
            _ = new Window(new NavigationPage(page));
            T Find<T>(string id) where T : Element =>
                IssuedElements(page).OfType<T>().Single(e => e.AutomationId == "sr5-training-" + id);
            var retry = Find<Button>("retry-read");
            var progress = Find<ActivityIndicator>("action-progress");
            var status = Find<Label>("status");
            var goal = Find<Entry>("goal");
            goal.Text = "Keep this next goal";
            Find<Entry>("start").Text = "2080-05-01";
            Find<Entry>("end").Text = "2080-05-08";
            Find<Entry>("authority").Text = "Keep this next authority";
            void AssertInputs() => Require(goal.Text == "Keep this next goal"
                && Find<Entry>("start").Text == "2080-05-01" && Find<Entry>("end").Text == "2080-05-08"
                && Find<Entry>("authority").Text == "Keep this next authority", "Read retry lost the current form inputs.");
            async Task Click(Button button)
            {
                Require(button.IsVisible && button.IsEnabled, "Expected an available training action.");
                await ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked());
                await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(TimeSpan.FromSeconds(45));
            }
            async Task FailRead()
            {
                backend.FailReads = true;
                try
                {
                    await (Task)typeof(Sr5DowntimeCalendarWizardPage).GetMethod("LoadTrainingPlansAsync", flags)!
                        .Invoke(page, new object[] { CancellationToken.None })!;
                    RefreshCalendar(page);
                }
                finally { backend.FailReads = false; }
            }
            async Task<Task> BeginPausedRetry()
            {
                backend.PauseNextRead();
                Task click = ui.BeginAsyncVoid(() => ((IButtonController)retry).SendClicked());
                await backend.ReadStarted.Task.WaitAsync(TimeSpan.FromSeconds(15));
                return click;
            }
            try
            {
                IssuedPageLifecycle(page, "OnAppearing");
                await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(TimeSpan.FromSeconds(45));
                Require(retry.IsVisible && retry.IsEnabled && !Find<Button>("save").IsEnabled,
                    "A failed ledger read must offer its own retry without confirmation.");
                int writes = backend.Writes;
                await Click(retry); // Still unavailable: do not replace the ledger with an empty one.
                Require(retry.IsEnabled && !progress.IsRunning && backend.Writes == writes
                    && backend.Payload == reviewedPayload && !status.Text.Contains("PRIVATE", StringComparison.Ordinal),
                    "A failed retry must retain storage, hide raw errors and allow another read.");
                AssertInputs();
                backend.FailReads = false;
                var calendarLoad = CalendarField<Sr5DowntimeCalendarPhoneLoadResult>(page, "_load");
                var calendarJournal = CalendarField<Sr5DowntimeCalendarJournal?>(page, "_journal");
                Task reading = await BeginPausedRetry();
                try
                {
                    int reads = backend.Reads;
                    Require(progress.IsVisible && progress.IsRunning && !retry.IsEnabled
                        && retry.Text == Sr5CareerFlowStrings.Text("Loading training plans…")
                        && status.Text == retry.Text && !Find<Button>("review").IsEnabled
                        && !Find<Button>("save").IsEnabled && !Find<Button>("cancel").IsEnabled,
                        "Training reads must show progress and disable duplicate actions.");
                    ((IButtonController)retry).SendClicked(); // Deliberately dispatch a duplicate despite the disabled view.
                    Require(backend.Reads == reads && backend.Writes == writes
                        && PageButton(page, "sr5-downtime-calendar-review").IsEnabled,
                        "A duplicate training read was admitted or calendar actions were coupled to it.");
                }
                finally { backend.ReleaseRead(); }
                await reading.WaitAsync(TimeSpan.FromSeconds(45));
                await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(TimeSpan.FromSeconds(45));
                Require(!retry.IsVisible && !progress.IsRunning && Find<Button>("save").IsEnabled
                    && Find<Label>("preview").Text.Contains(review.Goal, StringComparison.Ordinal)
                    && plans.Read(owner.Owner.NormalizedValue, runtime.Id.Value).Single() == review
                    && backend.Payload == reviewedPayload && backend.Writes == writes,
                    "Retry must recover the exact original review without a write.");
                Require(ReferenceEquals(calendarLoad, CalendarField<Sr5DowntimeCalendarPhoneLoadResult>(page, "_load"))
                    && calendarJournal == CalendarField<Sr5DowntimeCalendarJournal?>(page, "_journal"),
                    "Training retry replaced calendar state.");
                AssertInputs();
                backend.LoseNextWriteResponse = true;
                await backend.RequireOffUiAsync(() => Click(Find<Button>("save")), "Lost confirmation response",
                    minimumReads: 1, expectedWrites: 1);
                var saved = plans.Read(owner.Owner.NormalizedValue, runtime.Id.Value).Single();
                string savedPayload = backend.Payload;
                Require(saved.OperationId == review.OperationId && saved.Phase == Sr5TrainingPlanPhase.Planned
                    && backend.Writes == writes + 1 && retry.IsEnabled && !Find<Button>("save").IsEnabled,
                    "The lost-response fixture must have committed exactly one original confirmation.");
                writes = backend.Writes;
                await backend.RequireOffUiAsync(() => Click(retry), "Read-only confirmation recovery",
                    minimumReads: 1, expectedWrites: 0);
                Require(plans.Read(owner.Owner.NormalizedValue, runtime.Id.Value).Single() == saved
                    && saved.OperationId == review.OperationId
                    && backend.Payload == savedPayload && backend.Writes == writes
                    && Find<Label>("saved").Text.Contains(saved.Goal, StringComparison.Ordinal)
                    && !Find<Button>("save").IsVisible,
                    "Read recovery replayed confirmation or lost the committed plan.");
                AssertInputs();
                backend.Payload = "{broken training ledger";
                await FailRead();
                await Click(retry);
                Require(retry.IsEnabled && backend.Payload == "{broken training ledger" && backend.Writes == writes
                    && !Find<Label>("preview").IsVisible && !Find<Label>("saved").Text.Contains(saved.Goal, StringComparison.Ordinal),
                    "A corrupt ledger was replaced or stale details were presented as a successful read.");
                backend.Payload = savedPayload;
                await Click(retry);
                Require(plans.Read(owner.Owner.NormalizedValue, runtime.Id.Value).Single() == saved,
                    "Restoring the original ledger must restore the same saved plan.");

                await FailRead();
                reading = await BeginPausedRetry();
                IssuedPageLifecycle(page, "OnDisappearing");
                IssuedPageLifecycle(page, "OnAppearing");
                backend.ReleaseRead();
                await reading.WaitAsync(TimeSpan.FromSeconds(45));
                await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(TimeSpan.FromSeconds(45));
                Require(!CalendarField<bool>(page, "_trainingLoaded"), "A departed appearance published its late read.");
                await Click(retry);
                AssertInputs();

                await FailRead();
                reading = await BeginPausedRetry();
                try
                {
                    await account.LinkAsync("training-retry-owner", "training-retry-test-grant"); // In-process fixture transport.
                    Require(account.Owner.Capture() != owner, "The owner fixture did not change its authority.");
                    RefreshCalendar(page);
                    Require(!retry.IsVisible && string.IsNullOrEmpty(goal.Text)
                        && string.IsNullOrEmpty(Find<Label>("saved").Text)
                        && string.IsNullOrEmpty(Find<Label>("preview").Text), "Prior owner's training details remained visible.");
                }
                finally { backend.ReleaseRead(); }
                await reading.WaitAsync(TimeSpan.FromSeconds(45));
                await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(TimeSpan.FromSeconds(45));
                Require(!CalendarField<bool>(page, "_trainingLoaded") && !retry.IsVisible
                    && backend.Payload == savedPayload && backend.Writes == writes,
                    "A late owner-bound read was adopted or wrote training storage.");
                RequireSameRewardDocument(original, workspaceStore.Get(runtime.Id).Value!);
                Console.WriteLine("PASS training read retry: transient failure, original review/committed plan, inputs, duplicate taps, corrupt storage, appearance and owner guards; runner revision unchanged.");
            }
            finally { backend.ReleaseRead(); IssuedPageLifecycle(page, "OnDisappearing"); }
        });
    }

    private sealed class TrainingRetryBackend : ISr5CareerCommandJournalBackend, IDisposable
    {
        internal ISr5CareerCommandJournalBackend? Storage { get; init; }
        internal string Payload = string.Empty;
        internal int Reads, Writes;
        internal bool FailReads, LoseNextWriteResponse;
        private SynchronizationContext? _observedUiContext;
        private int _uiThreadId, _observedReads, _observedWrites, _uiReads, _uiWrites;
        private bool _pause;
        private readonly ManualResetEventSlim _release = new(true);
        internal TaskCompletionSource ReadStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal async Task RequireOffUiAsync(Func<Task> action, string operation, int minimumReads, int expectedWrites)
        {
            var uiContext = SynchronizationContext.Current
                ?? throw new InvalidOperationException("Training I/O must be observed from the issued page UI context.");
            _uiThreadId = Environment.CurrentManagedThreadId;
            _observedReads = _observedWrites = _uiReads = _uiWrites = 0;
            Volatile.Write(ref _observedUiContext, uiContext);
            try { await action(); }
            finally { Volatile.Write(ref _observedUiContext, null); }
            Require(_observedReads >= minimumReads && _observedWrites == expectedWrites,
                $"{operation} must exercise training storage: reads={_observedReads}, writes={_observedWrites}.");
            Require(_uiReads == 0 && _uiWrites == 0,
                $"{operation} performed training I/O on the UI: reads={_uiReads}, writes={_uiWrites}.");
        }
        private void ObserveIo(bool write)
        {
            if (Volatile.Read(ref _observedUiContext) is not { } uiContext) return;
            bool onUi = ReferenceEquals(SynchronizationContext.Current, uiContext)
                || Environment.CurrentManagedThreadId == _uiThreadId;
            if (write)
            {
                Interlocked.Increment(ref _observedWrites);
                if (onUi) Interlocked.Increment(ref _uiWrites);
            }
            else
            {
                Interlocked.Increment(ref _observedReads);
                if (onUi) Interlocked.Increment(ref _uiReads);
            }
        }
        internal void PauseNextRead()
        {
            ReadStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _release.Reset();
            _pause = true;
        }
        internal void ReleaseRead() { _pause = false; _release.Set(); }
        public string Read()
        {
            ObserveIo(write: false);
            Interlocked.Increment(ref Reads);
            if (FailReads) throw new IOException("PRIVATE read failure");
            if (_pause)
            {
                ReadStarted.TrySetResult();
                if (!_release.Wait(TimeSpan.FromSeconds(15))) throw new TimeoutException("Fixture read was not released.");
            }
            return Storage?.Read() ?? Payload;
        }
        public void Write(string payload)
        {
            ObserveIo(write: true);
            Interlocked.Increment(ref Writes);
            if (Storage is null) Payload = payload;
            else Storage.Write(payload);
            if (!LoseNextWriteResponse) return;
            LoseNextWriteResponse = false;
            throw new IOException("PRIVATE committed write response lost");
        }
        public void Dispose() => _release.Dispose();
    }

    internal static async Task CheckCalendarReadFeedbackAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            using var account = new ActualAccountFixture();
            await account.Owner.InitializeAsync();
            await using var runtime = new NativeRewardRuntime(contentRoot, governedConsequences: true,
                linkedOwners: account.Owner, accountService: account.Account);
            await runtime.Coordinator.InitializeAsync();
            await runtime.LoadRunnerAsync();
            var authority = new RunnerSessionSr5DowntimeCalendarAuthority(runtime.Coordinator);
            Require((await authority.LoadAsync()).IsReady, "The initial saved fixture must admit Calendar.");
            var runnerPath = Path.Combine(runtime.StateDirectory, "workspaces", runtime.Id.Value + ".json");
            byte[] saved = File.ReadAllBytes(runnerPath);
            var page = new Sr5DowntimeCalendarWizardPage(runtime.Coordinator);
            typeof(Sr5DowntimeCalendarWizardPage).GetField("_trainingStore",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .SetValue(page, Sr5DowntimeTrainingStore.CreateDefault(runtime.StateDirectory));
            T Element<T>(string id) where T : Element => IssuedElements(page).OfType<T>().Single(x => x.AutomationId == id);
            var spinner = Element<ActivityIndicator>("sr5-downtime-calendar-loading");
            var status = Element<Label>("sr5-downtime-calendar-status");
            var retry = Element<Button>("sr5-downtime-calendar-retry-load");
            var training = Element<Border>("sr5-downtime-training-card");
            var body = (VerticalStackLayout)((ScrollView)page.Content).Content;
            Require(spinner.IsVisible && spinner.IsRunning && !string.IsNullOrWhiteSpace(status.Text)
                && !training.IsVisible && body.Children.IndexOf(spinner) < body.Children.IndexOf(retry)
                && body.Children.IndexOf(retry) < body.Children.IndexOf(training),
                $"Loading feedback and retry must precede training inputs (spinner={spinner.IsVisible}/{spinner.IsRunning}, status={status.Text}, training={training.IsVisible}, order={body.Children.IndexOf(spinner)}/{body.Children.IndexOf(retry)}/{body.Children.IndexOf(training)}).");

            string offlinePath = runnerPath + ".offline";
            File.Move(runnerPath, offlinePath);
            try
            {
                _ = new Window(new NavigationPage(page));
                IssuedPageLifecycle(page, "OnAppearing");
                await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(TimeSpan.FromSeconds(45));
                Require(!spinner.IsVisible && !spinner.IsRunning && !training.IsVisible && retry.IsVisible
                    && retry.IsEnabled && !string.IsNullOrWhiteSpace(status.Text), "A failed read must offer recovery.");
                File.Move(offlinePath, runnerPath);
                Require((await authority.LoadAsync()).IsReady, "Restoring the fixture must restore Calendar authority.");
                await ui.BeginAsyncVoid(() => ((IButtonController)retry).SendClicked());
                await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(TimeSpan.FromSeconds(45));
                var review = Element<Button>("sr5-training-review");
                Require(training.IsVisible && !spinner.IsVisible && !retry.IsVisible && review.IsEnabled,
                    $"Recovered training fields must accept input (training={training.IsVisible}, spinner={spinner.IsVisible}, retry={retry.IsVisible}, review={review.IsEnabled}, status={status.Text}, plans={Element<Label>("sr5-training-status").Text}).");
                Require(saved.SequenceEqual(File.ReadAllBytes(runnerPath)), "Retry changed the saved runner.");
            }
            finally
            {
                if (File.Exists(offlinePath)) File.Move(offlinePath, runnerPath);
                IssuedPageLifecycle(page, "OnDisappearing");
            }
        });
    }

    internal static async Task CheckTrainingCompletionReviewIntentAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            using var account = new ActualAccountFixture();
            await account.Owner.InitializeAsync();
            await using var runtime = new NativeRewardRuntime(contentRoot, governedConsequences: true,
                linkedOwners: account.Owner, accountService: account.Account);
            await runtime.Coordinator.InitializeAsync();
            await runtime.LoadRunnerAsync("""
                <character><name>Training review fixture</name><gameedition>SR5</gameedition>
                <settings>223a11ff-80e0-428b-89a9-6ef1c243b8b6</settings><metatype>Human</metatype>
                <buildmethod>Priority</buildmethod><createdversion>5.225.0</createdversion><appversion>5.225.0</appversion>
                <created>True</created><magenabled>False</magenabled><resenabled>False</resenabled><adept>False</adept><magician>False</magician>
                <attributes><attribute><name>BOD</name><base>1</base><karma>0</karma><metatypemin>1</metatypemin>
                <metatypemax>6</metatypemax><metatypeaugmax>9</metatypeaugmax><totalvalue>2</totalvalue></attribute></attributes>
                <karma>30</karma><nuyen>1000</nuyen><improvements/><contacts/><expenses/></character>
                """);
            var owner = runtime.Coordinator.State.DisplayOwnerContext!.Value.Owner.NormalizedValue;
            var binding = (await new RunnerSessionSr5DowntimeCalendarAuthority(runtime.Coordinator).LoadAsync(default)).Binding!;
            var plans = Sr5DowntimeTrainingStore.CreateDefault(runtime.StateDirectory);
            var start = new DateOnly(2080, 1, 1);
            var plan = plans.Confirm(plans.Review(owner, binding, Sr5TrainingSubject.Attribute, "Body training",
                start, start.AddDays(7), "GM approved schedule"), owner, binding);
            var store = new FileWorkspaceStore(runtime.StateDirectory);
            var original = store.Get(runtime.Id).Value!;
            var page = new Sr5DowntimeTrainingCompletionPage(runtime.Coordinator, plans, plan);
            _ = new Window(new NavigationPage(page));
            T Find<T>(string id) where T : Element =>
                IssuedElements(page).OfType<T>().Single(e => e.AutomationId == "sr5-training-completion-" + id);
            var picker = Find<Picker>("attribute");
            var gm = Find<Entry>("gm");
            Require(gm.MaxLength == 1024, "The GM completion decision must retain its descriptive text limit.");
            var review = Find<Button>("review");
            async Task Open()
            {
                IssuedPageLifecycle(page, "OnAppearing");
                await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(TimeSpan.FromSeconds(45));
                picker.SelectedIndex = Enumerable.Range(0, picker.Items.Count).Single(i =>
                    picker.Items[i].Contains("BOD:", StringComparison.Ordinal));
                Find<Entry>("date").Text = "2080-01-08";
                gm.Text = "GM approved Body";
                Require(review.IsEnabled && review.IsVisible, "Body review must be available.");
            }
            try
            {
                await Open();
                foreach (string pasted in new[] { "2080-01-089", "2080-01-08x", "2081-02-29", "2080-1-08", "2079-12-31" })
                {
                    var date = Find<Entry>("date");
                    PasteTrainingDate(date, pasted);
                    await ui.BeginAsyncVoid(() => ((IButtonController)review).SendClicked());
                    await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(TimeSpan.FromSeconds(45));
                    Require(date.Text == pasted && date.IsEnabled && plans.Read(owner, runtime.Id.Value).Single().Digest == plan.Digest
                        && !Find<Button>("apply").IsVisible && !string.IsNullOrWhiteSpace(Find<Label>("status").Text),
                        $"Invalid completion paste must preserve the plan without an advancement preview: input={date.Text}.");
                    if (pasted != "2079-12-31")
                        Require(Find<Label>("status").Text.Contains("YYYY-MM-DD", StringComparison.Ordinal),
                            "Malformed completion dates need a useful ISO correction before review.");
                    RequireSameRewardDocument(original, store.Get(runtime.Id).Value!);
                }
                Find<Entry>("date").Text = "2080-01-08";
                ((IButtonController)review).SendClicked();
                Require(Find<ActivityIndicator>("progress").IsRunning, "The review must be waiting on its runner.");
                IssuedPageLifecycle(page, "OnDisappearing");
                await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(TimeSpan.FromSeconds(45));
                Require(plans.Read(owner, runtime.Id.Value).Single().Digest == plan.Digest,
                    "Leaving the training screen during review must keep the saved plan unlinked.");
                await Open();
                ((IButtonController)review).SendClicked();
                Require(Find<ActivityIndicator>("progress").IsRunning, "The second review must be in progress.");
                picker.SelectedIndex = -1;
                gm.Text = "A later edit";
                await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(TimeSpan.FromSeconds(45));
                var link = plans.Read(owner, runtime.Id.Value).Single().AttributeAdvancement;
                Require(link is not null && link.GmDecision == "GM approved Body"
                    && link.CompletedOn == new DateOnly(2080, 1, 8)
                    && link.Checkpoint.Draft.Quote.Identity.Abbreviation == "BOD",
                    "A delayed picker or note update changed the advancement the player reviewed.");
                RequireSameRewardDocument(original, store.Get(runtime.Id).Value!);

                var cancel = Find<Button>("cancel");
                Require(cancel.IsEnabled, "The unchanged reviewed attribute must remain cancellable.");
                await ui.BeginAsyncVoid(() => ((IButtonController)cancel).SendClicked());
                await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(TimeSpan.FromSeconds(45));
                var retained = plans.Read(owner, runtime.Id.Value).Single();
                Require(retained.AttributeAdvancement is null && retained.OperationId == plan.OperationId
                    && retained.Goal == plan.Goal && retained.StartsOn == plan.StartsOn
                    && retained.EndsBefore == plan.EndsBefore && retained.SchedulingAuthority == plan.SchedulingAuthority,
                    "Cancel must remove only the advancement review and preserve the original training plan.");
                RequireSameRewardDocument(original, store.Get(runtime.Id).Value!);
                await Open();
                await ui.BeginAsyncVoid(() => ((IButtonController)review).SendClicked());
                await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(TimeSpan.FromSeconds(45));
                var apply = Find<Button>("apply");
                Require(apply.IsEnabled && apply.IsVisible, "The corrected full completion date must allow confirmation.");
                await ui.BeginAsyncVoid(() => ((IButtonController)apply).SendClicked());
                await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(TimeSpan.FromSeconds(45));
                var completed = plans.Read(owner, runtime.Id.Value).Single().AttributeAdvancement;
                var saved = store.Get(runtime.Id).Value!;
                Require(completed is { Receipt: not null } && completed.CompletedOn == new DateOnly(2080, 1, 8)
                    && saved.ContentRevision == original.ContentRevision + 1
                    && runtime.Coordinator.State.SavedRevision == saved.ContentRevision
                    && !apply.IsEnabled,
                    "Confirm must save the corrected-date advancement once and retain its receipt.");
                Require(saved.Document.AuxiliaryState.WorkspaceWizardReceipts is not { Count: > 0 },
                    "This fixture must use a legacy runner without a typed operation ledger.");
                var linkedPlan = plans.Read(owner, runtime.Id.Value).Single();
                var draft = linkedPlan.AttributeAdvancement!.Checkpoint.Draft;
                var technical = NativeTheme.TechnicalDetailsEnabled;
                try
                {
                    IssuedPageLifecycle(page, "OnDisappearing");
                    NativeTheme.TechnicalDetailsEnabled = false;
                    page = new Sr5DowntimeTrainingCompletionPage(runtime.Coordinator, plans, linkedPlan);
                    _ = new Window(new NavigationPage(page));
                    IssuedPageLifecycle(page, "OnAppearing");
                    await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(TimeSpan.FromSeconds(45));
                    var summary = Find<Label>("summary").Text;
                    var status = Find<Label>("status");
                    string expected = Sr5CareerFlowStrings.Format("Current saved {0}: {1}\nCurrent saved Karma: {2}",
                        draft.Quote.DisplayName, draft.Quote.TargetValue, draft.Plan.SavedCharacterKarma);
                    Require(summary.Contains(Sr5CareerFlowStrings.Format("Reviewed {0} {1} → {2}\nCost {3} Karma · Expected balance {4} Karma",
                            draft.Quote.DisplayName, draft.Quote.EffectiveValue, draft.Quote.TargetValue,
                            draft.Quote.KarmaCost, draft.Plan.SavedCharacterKarma))
                        && !summary.Contains(plan.OperationId.ToString("D"))
                        && !summary.Contains(draft.Plan.ExpenseId.ToString("D"))
                        && status.Text.Contains(expected), "Reopening training must distinguish the quote from current values.");
                    for (int attempt = 0; attempt < 2; attempt++)
                    {
                        var recover = Find<Button>("recover");
                        Require(recover.IsVisible && recover.IsEnabled, "The original purchase must remain checkable.");
                        await ui.BeginAsyncVoid(() => ((IButtonController)recover).SendClicked());
                        await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(TimeSpan.FromSeconds(45));
                        Require(status.Text.Contains(Sr5CareerFlowStrings.Text("This training plan matches a past purchase."))
                            && !status.Text.Contains(Sr5CareerFlowStrings.Text("Purchase saved and linked to this training plan."))
                            && status.Text.Contains(expected)
                            && status.Text.Contains(Sr5CareerFlowStrings.Text("One matching saved expense verified."))
                            && !status.Text.Contains(draft.Plan.ExpenseId.ToString("D"))
                            && !Find<Button>("apply").IsVisible && !Find<Button>("review").IsVisible,
                            "Checking training lost the saved amounts, exposed receipt details or offered another purchase.");
                        RequireSameRewardDocument(saved, store.Get(runtime.Id).Value!);
                        Require(plans.Read(owner, runtime.Id.Value).Single().Digest == linkedPlan.Digest,
                            "Reading an already linked purchase changed the plan.");
                    }
                }
                finally { NativeTheme.TechnicalDetailsEnabled = technical; }
                Console.WriteLine("PASS training completion dates: suffixes and malformed/order dates rejected without plan/runner writes; corrected full date preview, cancel and one confirmed saved advancement.");
            }
            finally { IssuedPageLifecycle(page, "OnDisappearing"); }
        });
    }

    private static void PasteTrainingDate(Entry entry, string pasted)
    {
        // Model the native MAUI input filter; the Linux runner has no platform text handler.
        entry.Text = pasted[..Math.Min(pasted.Length, entry.MaxLength)];
    }

    internal static async Task CheckUnavailableTrainingAttributesAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            using var account = new ActualAccountFixture();
            await account.Owner.InitializeAsync();
            await using var runtime = new NativeRewardRuntime(contentRoot, governedConsequences: true,
                linkedOwners: account.Owner, accountService: account.Account);
            await runtime.LoadRunnerAsync("""
                <character><name>Incomplete attribute training fixture</name><gameedition>SR5</gameedition>
                <settings>223a11ff-80e0-428b-89a9-6ef1c243b8b6</settings>
                <metatype>Human</metatype><buildmethod>Priority</buildmethod>
                <createdversion>5.225.0</createdversion><appversion>5.225.0</appversion>
                <created>True</created><karma>30</karma><nuyen>1000</nuyen>
                <streetcred>10</streetcred><notoriety>4</notoriety><publicawareness>6</publicawareness>
                <burntstreetcred>0</burntstreetcred><improvements/>
                <contacts/><expenses/><notes>Retain unrelated data</notes></character>
                """);
            var owner = runtime.Coordinator.State.DisplayOwnerContext!.Value.Owner.NormalizedValue;
            var calendar = new RunnerSessionSr5DowntimeCalendarAuthority(runtime.Coordinator);
            var binding = (await calendar.LoadAsync(default)).Binding!;
            var plans = Sr5DowntimeTrainingStore.CreateDefault(runtime.StateDirectory);
            var plan = plans.Confirm(plans.Review(owner, binding, Sr5TrainingSubject.Attribute, "Body training",
                new DateOnly(2080, 1, 1), new DateOnly(2080, 1, 8), "Approved by GM"), owner, binding);
            var store = new FileWorkspaceStore(runtime.StateDirectory);
            var original = store.Get(runtime.Id).Value!;
            var page = new Sr5DowntimeTrainingCompletionPage(runtime.Coordinator, plans, plan);
            _ = new Window(new NavigationPage(page));
            T Element<T>(string id) where T : Element => IssuedElements(page).OfType<T>().Single(x => x.AutomationId == id);
            try
            {
                IssuedPageLifecycle(page, "OnAppearing");
                await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(TimeSpan.FromSeconds(45));
                var reload = Element<Button>("sr5-training-reload-attributes");
                Require(reload.IsVisible && reload.IsEnabled, "An incomplete runner needs an inline reload.");
                Require(Element<Label>("sr5-training-completion-summary").Text.Contains(plan.Goal),
                    "A saved plan must remain readable while its attributes are unavailable.");
                await ui.BeginAsyncVoid(() => ((IButtonController)reload).SendClicked());
                await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(TimeSpan.FromSeconds(45));
                Require(reload.IsVisible && reload.IsEnabled && !Element<Button>("sr5-training-completion-apply").IsEnabled,
                    "Reload must settle without offering an unverified advancement.");
                RequireSameRewardDocument(original, store.Get(runtime.Id).Value!);
                Require(plans.Read(owner, runtime.Id.Value).Single().Digest == plan.Digest,
                    "Reload changed the saved plan.");
            }
            finally
            {
                IssuedPageLifecycle(page, "OnDisappearing");
            }
        });
    }

    internal static async Task CheckTrainingScreenAfterRunnerSwitchAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            using var account = new ActualAccountFixture();
            await account.Owner.InitializeAsync();
            await using var runtime = new NativeRewardRuntime(contentRoot, governedConsequences: true,
                linkedOwners: account.Owner, accountService: account.Account);
            await runtime.LoadRunnerAsync();
            var original = runtime.Id;
            var owner = runtime.Coordinator.State.DisplayOwnerContext!.Value;
            var authority = new RunnerSessionSr5DowntimeCalendarAuthority(runtime.Coordinator);
            var binding = (await authority.LoadAsync(default)).Binding!;
            var plans = Sr5DowntimeTrainingStore.CreateDefault(runtime.StateDirectory);
            var review = plans.Review(owner.Owner.NormalizedValue, binding, Sr5TrainingSubject.SkillGroup,
                "First runner's private training", new DateOnly(2080, 1, 1), new DateOnly(2080, 1, 8), "First runner's GM");
            var plan = plans.Confirm(review, owner.Owner.NormalizedValue, binding);
            var page = new Sr5DowntimeTrainingCompletionPage(runtime.Coordinator, plans, plan);
            var navigation = new NavigationPage(page);
            _ = new Window(navigation);
            var progress = IssuedElements(page).OfType<ActivityIndicator>().Single(
                x => x.AutomationId == "sr5-training-completion-progress");
            bool observedLoading = false;
            progress.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(progress.IsRunning) && progress.IsRunning)
                    observedLoading = true;
            };
            try
            {
                IssuedPageLifecycle(page, "OnAppearing");
                await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(TimeSpan.FromSeconds(45));
                Require(observedLoading && !progress.IsRunning, "Training did not indicate and finish its initial load.");
                Require(IssuedElements(page).OfType<Label>().Any(label => label.Text?.Contains(plan.Goal) == true),
                    "Expected the original runner's training to be visible.");
                await runtime.LoadRunnerAsync();
                await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(TimeSpan.FromSeconds(45));
                Require(runtime.Id != original && runtime.Coordinator.State.DisplayOwnerContext == owner,
                    "The second runner must belong to the same owner.");
                Require(page.Content?.AutomationId == "sr5-training-completion-expired"
                    && !IssuedElements(page).OfType<Label>().Any(label => label.Text?.Contains(plan.Goal) == true),
                    "The previous runner's private training remained on screen.");
                Require(plans.Read(owner.Owner.NormalizedValue, original.Value).Single().Digest == plan.Digest,
                    "Changing runners altered the saved training plan.");
            }
            finally
            {
                IssuedPageLifecycle(page, "OnDisappearing");
            }
        });
    }
}
