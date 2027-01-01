using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Xml.Linq;
using Chummer.Android.Native;
using Chummer.Contracts.Owners;
using Chummer.Infrastructure.Workspaces;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Internals;

internal static partial class AfterRunAuthorityHarness
{
    internal static async Task RunCareerExpenseFeedbackAsync(string contentRoot, string fixture)
    {
        VerifyCareerExpenseAmountPrecision();
        using var json = JsonDocument.Parse(await File.ReadAllTextAsync(fixture));
        string xml = json.RootElement.GetProperty("Envelope").GetProperty("Payload").GetString()!;
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            foreach (string currency in new[] { "karma", "nuyen" })
            foreach (string scenario in new[]
            {
                "saved", "departure", "modal-during-save", "shell-failure", "owner-aba-before", "owner-aba-during",
                "review-confirm", "review-cancel", "review-amount", "review-reason",
                "review-date", "review-date-cleared", "review-time", "review-input-aba", "review-selection",
                "review-selection-aba", "review-selection-cleared", "review-owner-aba",
                "review-runner", "review-runner-aba", "review-navigation",
                "review-departure", "review-reappearance"
            })
            {
                NativePageBase? page = null;
                ContentPage? modal = null;
                Task? presentingModal = null;
                bool observing = false;
                int pendingObservations = 0;
                int shellListsAfterSave = 0;
                Button? gain = null;
                ActivityIndicator? progress = null;
                var owners = new ControlledLinkedOwner();
                void ObserveSave()
                {
                    if (!observing || pendingObservations != 0) return;
                    void Observe()
                    {
                        pendingObservations++;
                        Require(progress is { IsRunning: true, IsVisible: true },
                            "Career expense edit has no visible pending feedback.");
                        Require(MinimalVisible(page!).OfType<Button>().All(x => !x.IsEnabled)
                            && MinimalVisible(page!).OfType<Entry>().All(x => !x.IsEnabled)
                            && MinimalVisible(page!).OfType<Editor>().All(x => !x.IsEnabled),
                            "Pending expense edit allows editing or another submission.");
                        ((IButtonController)gain!).SendClicked();
                        if (scenario == "departure") IssuedPageLifecycle(page!, "OnDisappearing");
                        if (scenario == "modal-during-save")
                        {
                            modal = new ContentPage();
                            presentingModal = page!.Navigation.PushModalAsync(modal, animated: false);
                            Require(ReferenceEquals(page.Navigation.ModalStack.LastOrDefault(), modal),
                                "The modal must cover the editor before the save completes.");
                        }
                        if (scenario == "owner-aba-during")
                        {
                            OwnerScope original = owners.Current;
                            owners.Set(new OwnerScope("career-save-other"));
                            owners.Set(original);
                        }
                    }
                    if (ReferenceEquals(SynchronizationContext.Current, ui)) Observe();
                    else
                    {
                        var checkedUi = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                        ui.Post(_ =>
                        {
                            try { Observe(); checkedUi.SetResult(); }
                            catch (Exception error) { checkedUi.SetException(error); }
                        }, null);
                        checkedUi.Task.WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
                    }
                }
                await using var runtime = new NativeRewardRuntime(contentRoot,
                    linkedOwners: owners, productionCreationOverview: true,
                    beforeShellWorkspaceList: () =>
                    {
                        if (!observing) return;
                        shellListsAfterSave++;
                        if (scenario == "shell-failure") throw new IOException("Synthetic expense edit shell failure.");
                    });
                await runtime.Coordinator.InitializeAsync();
                await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
                await runtime.LoadRunnerAsync(xml);
                var c = runtime.Coordinator;
                var store = new FileWorkspaceStore(runtime.StateDirectory);
                var originalId = runtime.Id;
                var before = store.Get(runtime.Id).Value!;
                runtime.Presenter.StateChanged += (_, _) =>
                {
                    // Observe actual persistence, not the redundant shell refresh
                    // this regression removes. No fake mutation or save result.
                    if (runtime.Presenter.State.IsBusy && runtime.Presenter.State.IsDirty)
                        ObserveSave();
                };
                if (scenario == "shell-failure")
                {
                    // An incomplete shell must keep the full refresh/failure path.
                    typeof(Chummer.Presentation.Shell.ShellPresenter).GetProperty("State")!
                        .SetValue(runtime.Shell, runtime.Shell.State with { Commands = [] });
                }
                var karmaEditor = currency == "karma" ? await c.PrepareCareerKarmaExpenseEditAsync() : null;
                var nuyenEditor = currency == "nuyen" ? await c.PrepareCareerNuyenExpenseEditAsync() : null;
                if (scenario == "saved")
                {
                    // The wizard filters empty histories. Exercise the page's read-only
                    // states directly, including a revision retired before construction.
                    string historyId = $"career-{currency}-expense";
                    foreach (bool stale in new[] { false, true })
                    {
                        NativePageBase history = currency == "karma"
                            ? new CareerKarmaExpensePage(c, stale
                                ? karmaEditor! with { ContentRevision = karmaEditor!.ContentRevision + 1 }
                                : karmaEditor! with { Expenses = [] })
                            : new CareerNuyenExpensePage(c, stale
                                ? nuyenEditor! with { ContentRevision = nuyenEditor!.ContentRevision + 1 }
                                : nuyenEditor! with { Expenses = [] });
                        var historyNavigation = new NavigationPage(new ContentPage());
                        await historyNavigation.PushAsync(history, false);
                        _ = new Window(historyNavigation);
                        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(history, "OnAppearing")));
                        if (stale)
                        {
                            Require(history.Content is Label warning && warning.Text == Sr5CareerFlowStrings.Text(
                                "Reopen the runner and check the balance before trying again."),
                                "A stale history must show guidance without the old balance or controls.");
                        }
                        else
                        {
                            var children = ((VerticalStackLayout)((ScrollView)history.Content!).Content!).Children;
                            Require(children.OfType<Label>().Any(x => x.AutomationId == historyId + "-balance" && x.IsVisible)
                                && children.OfType<Label>().Any(x => x.AutomationId == historyId + "-empty" && x.IsVisible)
                                && !MinimalVisible(history).Any(x => x is Picker or Entry or Button or ActivityIndicator),
                                "Empty history must show the balance and explanation without editing controls.");
                        }
                        IssuedPageLifecycle(history, "OnDisappearing");
                        RequireSameRewardDocument(before, store.Get(runtime.Id).Value!);
                    }
                    Console.WriteLine($"PASS Career {currency}/history: empty and stale editor states survive appearance without a write.");
                }
                page = currency == "karma"
                    ? new CareerKarmaExpensePage(c, karmaEditor!)
                    : new CareerNuyenExpensePage(c, nuyenEditor!);
                int editableIndex = currency == "karma"
                    ? karmaEditor!.Expenses.ToList().FindIndex(x => x.AmountEditable)
                    : nuyenEditor!.Expenses.ToList().FindIndex(x => x.AmountEditable);
                Require(editableIndex >= 0, "Fixture needs a real editable saved expense.");
                string prefix = "career-" + currency + "-expense";
                var root = new ContentPage();
                var navigation = new NavigationPage(root);
                await navigation.PushAsync(page, false);
                var window = new Window(navigation);
                bool deferReview = scenario.StartsWith("review-", StringComparison.Ordinal);
                var reviews = new List<AlertArguments>();
                using var alerts = new IssuedPageAlerts(page, window, args =>
                {
                    reviews.Add(args);
                    if (!deferReview) args.SetResult(true);
                });
                await alerts.PreflightAsync();
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                var body = (VerticalStackLayout)((ScrollView)page.Content!).Content!;
                var options = body.Children.OfType<VerticalStackLayout>().Single(x => x.AutomationId == prefix + "-options");
                var toggle = body.Children.OfType<Button>().Single(x => x.AutomationId == prefix + "-options-toggle");
                gain = body.Children.OfType<Button>().Single(x => x.AutomationId == prefix + "-save");
                progress = body.Children.OfType<ActivityIndicator>().Single(x => x.AutomationId == prefix + "-save-progress");
                Require(!options.IsVisible && body.Children.IndexOf(gain) < body.Children.IndexOf(toggle),
                    "Optional bookkeeping fields hide the main Career action.");
                ((IButtonController)toggle).SendClicked();
                Require(options.IsVisible, "Optional date/exchange settings became inaccessible.");
                ((IButtonController)toggle).SendClicked();
                Require(!options.IsVisible, "Bookkeeping options did not collapse.");
                RequireSameRewardDocument(before, store.Get(runtime.Id).Value!);
                var picker = body.Children.OfType<Picker>().Single(x => x.AutomationId == prefix + "-picker");
                var ids = currency == "karma"
                    ? karmaEditor!.Expenses.Select(x => x.ExpenseId.ToString("D")).ToArray()
                    : nuyenEditor!.Expenses.Select(x => x.ExpenseId.ToString("D")).ToArray();
                Require(picker.ItemsSource.Cast<string>().All(label => ids.All(id => !label.Contains(id)))
                    && MinimalVisible(page).OfType<Label>().All(label => ids.All(id => !(label.Text ?? "").Contains(id))),
                    "Technical expense identities remain in the ordinary editor.");
                picker.SelectedIndex = editableIndex;
                var amount = body.Children.OfType<Entry>().Single(x => x.AutomationId == prefix + "-amount");
                decimal oldAmount = decimal.Parse(amount.Text, System.Globalization.CultureInfo.InvariantCulture);
                amount.Text = "invalid";
                Require(!gain.IsEnabled && body.Children.OfType<Label>()
                    .Single(x => x.AutomationId == prefix + "-save-status").IsVisible,
                    "Invalid amount silently disables Save.");
                if (scenario == "saved")
                {
                    CultureInfo originalCulture = CultureInfo.CurrentCulture;
                    try
                    {
                        foreach (string culture in new[] { "de-DE", "en-US" })
                        {
                            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
                            foreach (string separator in new[] { ".", CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator }.Distinct())
                            {
                                amount.Text = "-1" + separator + "00000000000000000000000000001";
                                Require(!gain.IsEnabled, "Rounded ledger amount enabled Save.");
                                ((IButtonController)gain).SendClicked();
                                Require(reviews.Count == 0, "Rounded ledger amount reached preview.");
                            }
                        }
                    }
                    finally { CultureInfo.CurrentCulture = originalCulture; }
                    RequireSameRewardDocument(before, store.Get(runtime.Id).Value!);
                }
                amount.Text = (oldAmount + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
                var reason = body.Children.OfType<Editor>().Single(x => x.AutomationId == prefix + "-reason");
                var date = options.Children.OfType<DatePicker>().Single();
                var time = options.Children.OfType<TimePicker>().Single();
                string expectedReason = "Edited synthetic expense";
                decimal expectedDelta = 1;
                reason.Text = expectedReason;
                Require(gain.IsEnabled, "Actual saved runner cannot record a saved expense edit.");
                Task? pendingReview = null;
                if (deferReview)
                {
                    pendingReview = ui.BeginAsyncVoid(() => ((IButtonController)gain).SendClicked());
                    Require(reviews.Count == 1 && !pendingReview.IsCompleted
                        && !gain.IsEnabled && !picker.IsEnabled && !amount.IsEnabled && !reason.IsEnabled
                        && !date.IsEnabled && !time.IsEnabled && !toggle.IsEnabled
                        && !progress.IsRunning && !progress.IsVisible,
                        "Review must own one confirmation, freeze the draft and leave persistence idle.");
                    ((IButtonController)gain).SendClicked();
                    ((IButtonController)gain).SendClicked();
                    Require(reviews.Count == 1 && !pendingReview.IsCompleted,
                        "Repeated Save taps opened overlapping expense reviews.");
                    switch (scenario)
                    {
                        // Delayed native/binding callbacks can still change disabled controls.
                        case "review-amount": amount.Text = (oldAmount + 2).ToString(System.Globalization.CultureInfo.InvariantCulture); break;
                        case "review-reason": reason.Text = "Later unreviewed expense"; break;
                        case "review-date": date.Date = date.Date!.Value.AddDays(-1); break;
                        case "review-date-cleared": date.Date = null; break;
                        case "review-time": time.Time = time.Time == TimeSpan.Zero ? TimeSpan.FromMinutes(1) : TimeSpan.Zero; break;
                        case "review-input-aba":
                            reason.Text = "Temporary unreviewed expense";
                            reason.Text = expectedReason;
                            break;
                        case "review-selection":
                        case "review-selection-aba":
                            Require(picker.ItemsSource.Count > 1, "Fixture needs two saved expenses for selection review.");
                            picker.SelectedIndex = (editableIndex + 1) % picker.ItemsSource.Count;
                            if (scenario == "review-selection-aba")
                            {
                                picker.SelectedIndex = editableIndex;
                                amount.Text = (oldAmount + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
                                reason.Text = expectedReason;
                            }
                            break;
                        case "review-selection-cleared": picker.SelectedIndex = -1; break;
                        case "review-owner-aba":
                            OwnerScope original = owners.Current;
                            owners.Set(new OwnerScope("expense-review-other"));
                            owners.Set(original);
                            break;
                        case "review-runner":
                        case "review-runner-aba":
                            await runtime.LoadRunnerAsync(xml);
                            Require(runtime.Id != originalId, "Runner-switch setup reused the original workspace.");
                            if (scenario == "review-runner-aba")
                                await runtime.Presenter.LoadAsync(originalId, default);
                            break;
                        case "review-navigation": await navigation.PushAsync(new ContentPage(), false); break;
                        case "review-departure": IssuedPageLifecycle(page, "OnDisappearing"); break;
                        case "review-reappearance":
                            IssuedPageLifecycle(page, "OnDisappearing");
                            IssuedPageLifecycle(page, "OnAppearing");
                            break;
                    }
                    RequireSameRewardDocument(before, store.Get(originalId).Value!);
                    if (scenario != "review-confirm")
                    {
                        var activeBeforeConfirmation = store.Get(runtime.Id).Value!;
                        reviews[0].SetResult(scenario != "review-cancel");
                        await JoinIssuedPageAsync(pendingReview);
                        await ui.DrainDispatchedAsyncVoidAsync();
                        RequireSameRewardDocument(before, store.Get(originalId).Value!);
                        RequireSameRewardDocument(activeBeforeConfirmation, store.Get(runtime.Id).Value!);
                        Require(reviews.Count == 1 && alerts.Titles.Count == 1 && pendingObservations == 0
                            && !progress.IsRunning && !progress.IsVisible
                            && navigation.Navigation.NavigationStack.Count == (scenario == "review-navigation" ? 3 : 2),
                            "Canceled/stale review wrote an expense, displayed another alert or navigated away.");
                        if (scenario != "review-cancel")
                        {
                            if (scenario == "review-selection-cleared")
                            {
                                Require(!gain.IsEnabled, "Cleared selection retained a saveable expense.");
                                ((IButtonController)gain).SendClicked();
                                await ui.DrainDispatchedAsyncVoidAsync();
                                Require(reviews.Count == 1, "Cleared selection opened a review for the old expense.");
                                RequireSameRewardDocument(before, store.Get(originalId).Value!);
                            }
                            IssuedPageLifecycle(page, "OnDisappearing");
                            Console.WriteLine($"PASS Career {currency}/{scenario}: stale confirmation rejected without writes or navigation.");
                            continue;
                        }
                        Require(gain.IsEnabled && picker.IsEnabled && amount.IsEnabled && reason.IsEnabled
                            && date.IsEnabled && time.IsEnabled && toggle.IsEnabled,
                            "A genuine cancel consumed the save attempt or left editing frozen.");
                        expectedDelta = 2;
                        expectedReason = "Edited synthetic expense after cancel";
                        amount.Text = (oldAmount + expectedDelta).ToString(System.Globalization.CultureInfo.InvariantCulture);
                        reason.Text = expectedReason;
                        deferReview = false;
                        pendingReview = null;
                    }
                }
                if (scenario == "owner-aba-before")
                {
                    OwnerScope original = owners.Current;
                    owners.Set(new OwnerScope("expense-editor-other"));
                    owners.Set(original);
                    page.GetType().GetMethod("Refresh", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, null);
                    Require(!gain.IsEnabled && !toggle.IsEnabled
                        && body.Children.OfType<Label>().Single(x => x.AutomationId == prefix + "-save-status").IsVisible,
                        "Owner ABA revived a stale expense edit or left it silently disabled.");
                    ((IButtonController)gain).SendClicked();
                    await ui.DrainDispatchedAsyncVoidAsync();
                    RequireSameRewardDocument(before, store.Get(runtime.Id).Value!);
                    Require(navigation.Navigation.NavigationStack.Count == 2 && !progress.IsRunning,
                        "Stale owner action started work or navigated away.");
                    IssuedPageLifecycle(page, "OnDisappearing");
                    Console.WriteLine($"PASS Career {currency}/owner-aba-before: stale action rejected, guidance visible, saved bytes unchanged.");
                    continue;
                }
                observing = true;
                if (pendingReview is not null)
                {
                    reviews[0].SetResult(true);
                    await JoinIssuedPageAsync(pendingReview);
                }
                else
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)gain).SendClicked()));
                observing = false;
                if (scenario is "saved" or "departure" or "review-confirm" or "review-cancel")
                    Require(shellListsAfterSave == 0,
                        "An exact durable economy save unnecessarily repeated shell roster/inbound synchronization.");
                if (scenario == "shell-failure")
                    Require(shellListsAfterSave > 0, "An incomplete shell skipped its required refresh.");
                Require(pendingObservations > 0 && !progress.IsRunning && !progress.IsVisible,
                    "Booking did not show bounded save feedback or left its spinner active.");
                Require(navigation.Navigation.NavigationStack.Count == (scenario is "saved" or "review-confirm" or "review-cancel" ? 1 : 2),
                    "Booking failed to continue, or a late completion navigated a departed/failed page.");
                if (scenario == "modal-during-save")
                {
                    await presentingModal!;
                    Require(modal is not null && ReferenceEquals(page.Navigation.ModalStack.LastOrDefault(), modal)
                        && ReferenceEquals(navigation.Navigation.NavigationStack.LastOrDefault(), page),
                        "A late save dismissed or replaced the covering page or its editor.");
                    await page.Navigation.PopModalAsync(animated: false);
                }
                if (scenario is "modal-during-save" or "shell-failure")
                    Require(page.Content is Label saved && saved.Text == Sr5CareerFlowStrings.Text(
                        "Entry saved. Return to Career to continue.") && !gain.IsEnabled,
                        "An exact saved correction left a retry prompt on the retained editor.");
                var after = new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!;
                ((IButtonController)gain).SendClicked();
                await ui.DrainDispatchedAsyncVoidAsync();
                RequireSameRewardDocument(after, store.Get(runtime.Id).Value!);
                if (scenario != "owner-aba-during")
                {
                    var oldXml = XElement.Parse(before.Document.Content);
                    var savedXml = XElement.Parse(after.Document.Content);
                    Require(after.ContentRevision == before.ContentRevision + 1
                        && after.SavedRevision == after.ContentRevision
                        && decimal.Parse(savedXml.Element(currency)!.Value, System.Globalization.CultureInfo.InvariantCulture)
                            == decimal.Parse(oldXml.Element(currency)!.Value, System.Globalization.CultureInfo.InvariantCulture) + expectedDelta
                        && savedXml.Element("expenses")!.Elements("expense").Count()
                            == oldXml.Element("expenses")!.Elements("expense").Count()
                        && savedXml.Element("expenses")!.Elements("expense").Count(x => x.Element("reason")?.Value == expectedReason) == 1
                        && XNode.DeepEquals(oldXml.Element("improvements"), savedXml.Element("improvements")),
                        "Expense edit changed the wrong balance, grants, expense count or durable revision.");
                    await runtime.Presenter.LoadAsync(runtime.Id, default);
                    RequireSameRewardDocument(after, store.Get(runtime.Id).Value!);
                }
                Require(!gain.IsEnabled, "Retained completed/uncertain expense edit can be submitted again.");
                Require(reviews.Count == (scenario == "review-cancel" ? 2 : 1),
                    "Expense edit reused a canceled review or opened a duplicate confirmation.");
                IssuedPageLifecycle(page, "OnDisappearing");
                Console.WriteLine($"PASS Career {currency}/{scenario}: actual Core/native handler, visible saving, frozen inputs, one submission, safe return and retained saved state.");
            }
        });
    }

    private static void VerifyCareerExpenseAmountPrecision()
    {
        CultureInfo originalCulture = CultureInfo.CurrentCulture;
        try
        {
            foreach (string culture in new[] { "de-DE", "en-US" })
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
                foreach (string separator in new[] { ".", CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator }.Distinct())
                {
                    foreach ((string text, decimal expected) in new (string, decimal)[]
                    {
                        ("-.5", -0.5m), ("+.5", 0.5m), ("-0", 0m),
                        ("-0001.230000000000000000000000000000000", -1.23m),
                        ("-1.00000000000000000000000000000", -1m),
                        ("-.0000000000000000000000000001", -0.0000000000000000000000000001m),
                        ("-7.9228162514264337593543950335", -7.9228162514264337593543950335m),
                        ("-999999999.9999999999999999999", -999999999.9999999999999999999m),
                        ("79228162514264337593543950335.0000", decimal.MaxValue),
                        ("-79228162514264337593543950335.0000", decimal.MinValue)
                    })
                    {
                        Require(Sr5CareerExpenseAmountInput.TryParse(text.Replace(".", separator), out decimal amount)
                            && amount == expected, $"Exact ledger amount rejected or changed: {culture}/{text}.");
                    }

                    foreach (string? text in new[]
                    {
                        "-1.00000000000000000000000000001", "+1.00000000000000000000000000001",
                        "-.00000000000000000000000000001", "-.00000000000000000000000000015",
                        "-7.9228162514264337593543950336", "-999999999.99999999999999999999",
                        "79228162514264337593543950335.1", "79228162514264337593543950336",
                        null, "", "+", "-", "--1", " 1", "1e1", "1,000.00", "1 000"
                    })
                    {
                        Require(!Sr5CareerExpenseAmountInput.TryParse(text?.Replace(".", separator), out decimal amount)
                            && amount == 0m, $"Inexact or invalid ledger amount accepted or returned nonzero: {culture}/{text}.");
                    }
                }
            }
        }
        finally { CultureInfo.CurrentCulture = originalCulture; }
    }
}
