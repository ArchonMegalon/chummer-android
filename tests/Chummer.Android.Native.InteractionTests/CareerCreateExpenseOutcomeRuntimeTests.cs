using System.Globalization;
using System.Reflection;
using System.Xml.Linq;
using Chummer.Android.Native;
using Chummer.Android.Platform;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Owners;
using Chummer.Infrastructure.Workspaces;
using Chummer.Presentation.Overview;
using Microsoft.Maui.Controls;

internal static partial class AfterRunAuthorityHarness
{
    // Real managed MAUI callbacks and Core persistence; no Android IME/device claim.
    internal static async Task RunCareerCreateExpenseOutcomesAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            CultureInfo prior = CultureInfo.CurrentCulture, priorUi = CultureInfo.CurrentUICulture;
            try
            {
                foreach (string culture in new[] { "en-GB", "de-AT", "es-MX" })
                {
                    CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
                    foreach (var operation in new[] { CharacterCareerCreateExpenseOperation.NuyenGained,
                        CharacterCareerCreateExpenseOperation.NuyenSpent })
                        await CheckExchangeAsync(operation);
                    foreach (var operation in new[] { CharacterCareerCreateExpenseOperation.KarmaSpent,
                        CharacterCareerCreateExpenseOperation.NuyenSpent })
                        await CheckBalanceAsync(operation);
                    foreach (var operation in new[] { CharacterCareerCreateExpenseOperation.KarmaGained,
                        CharacterCareerCreateExpenseOperation.KarmaSpent, CharacterCareerCreateExpenseOperation.NuyenGained,
                        CharacterCareerCreateExpenseOperation.NuyenSpent })
                        await CheckDraftReviewAsync(operation);
                    foreach (bool returning in new[] { false, true })
                    foreach (bool heldReview in new[] { false, true }) await CheckOwnerAsync(returning, heldReview);
                    foreach (bool heldReview in new[] { false, true }) await CheckRunnerTransitionAsync(heldReview);
                    await CheckStaleReviewAsync();
                    await CheckDepartedReviewAsync();
                    foreach (string currency in new[] { "karma", "nuyen" })
                    foreach (string transition in new[] { "owner", "runner", "revision", "departure" })
                    foreach (bool heldReview in new[] { false, true })
                        await CheckManualPrivacyAsync(currency, transition, heldReview);
                    Console.WriteLine($"PASS {culture}: localized entry guidance, exchange/no-op, save/menu return, funding, privacy, held review and owner/runner ABA guards.");
                }
            }
            finally { CultureInfo.CurrentCulture = prior; CultureInfo.CurrentUICulture = priorUi; }
        });

        async Task CheckExchangeAsync(CharacterCareerCreateExpenseOperation operation)
        {
            await using var runtime = new NativeRewardRuntime(contentRoot);
            await runtime.Coordinator.InitializeAsync();
            await runtime.LoadRunnerAsync();
            var editor = (await runtime.Coordinator.PrepareCareerCreateExpenseEditAsync(operation))!;
            var page = new CareerCreateExpensePage(runtime.Coordinator, editor);
            var stale = new CareerCreateExpensePage(runtime.Coordinator, editor);
            var menu = new CareerCreateExpenseMenuPage(runtime.Coordinator);
            var navigation = new NavigationPage(menu);
            await navigation.PushAsync(page, false);
            var window = new Window(navigation);
            using var alerts = new IssuedPageAlerts(page, window);
            await alerts.PreflightAsync();
            await ui.BeginAsyncVoid(() => NumericLifecycle(page, "OnAppearing")).WaitAsync(TimeSpan.FromSeconds(15));
            Task? pendingReview = null;
            try
            {
                string guidance = Sr5CareerFlowStrings.Text("Enter the amount, description and date.");
                Require(menu.Title == Sr5CareerFlowStrings.Text("Add Career entry")
                    && NumericElements(menu).OfType<Label>().Any(x => x.Text == Sr5CareerFlowStrings.Text("Choose the Karma or Nuyen entry to record."))
                    && NumericElements(page).OfType<Label>().Any(x => x.Text == guidance)
                    && NumericElements(menu).Concat(NumericElements(page)).OfType<Label>()
                        .All(x => !(x.Text?.Contains("CreateExpense", StringComparison.OrdinalIgnoreCase) ?? false)
                            && !(x.Text?.Contains("revision-bound", StringComparison.OrdinalIgnoreCase) ?? false)),
                    "Entry navigation exposed internal terminology or lost its localized guidance.");
                Require(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "en"
                    || guidance != "Enter the amount, description and date.", "Entry guidance fell back to English.");
                var store = new FileWorkspaceStore(runtime.StateDirectory);
                var before = store.Get(runtime.Id).Value!;
                var amount = Find<Entry>(page, "amount");
                var percent = Find<Entry>(page, "percent");
                var exchange = Find<Switch>(page, "exchange");
                var feedback = Find<Label>(page, "feedback");
                var action = Find<Button>(page, "ok");
                decimal price = editor.Expense.NuyenPerKarmaWorkingForPeople;
                Require(price > 1 && price == decimal.Truncate(price)
                    && price * 2 <= CharacterCareerCreateExpenseRules.MaximumAmount, "Fixture needs an integral exchange rate.");
                exchange.IsToggled = true;
                Find<Switch>(stale, "exchange").IsToggled = true;
                string noOp = Sr5CareerFlowStrings.Text("This exchange does not record an entry. Turn off Karma/Nuyen exchange to record a normal entry. No Karma or Nuyen has changed.");
                Require(feedback.IsVisible && feedback.Text == noOp && action.IsEnabled,
                    "Selecting exchange lacks timely, actionable no-change feedback.");
                amount.Text = (price * 2).ToString(CultureInfo.InvariantCulture);
                var reason = Find<Editor>(page, "description");
                reason.Text = "Player Nuyen note · <keep>";
                var date = Find<DatePicker>(page, "date");
                var time = Find<TimePicker>(page, "time");
                date.Date = new DateTime(2026, 12, 12);
                time.Time = new TimeSpan(21, 43, 0);
                Find<Switch>(page, "refund").IsToggled = true;
                Find<Switch>(page, "force-career-visible").IsToggled = true;
                for (int attempt = 0; attempt < 2; attempt++)
                {
                    await ClickAsync(action);
                    Require(alerts.Titles.Last() == Sr5CareerFlowStrings.Text("Entry not recorded")
                        && alerts.Messages.Last() == noOp, "OK silently ignored the exchange.");
                    RequireSameRewardDocument(before, store.Get(runtime.Id).Value!);
                    Require(navigation.Navigation.NavigationStack.Count == 2 && action.IsEnabled && amount.IsEnabled
                        && amount.Text == (price * 2).ToString(CultureInfo.InvariantCulture)
                        && reason.Text == "Player Nuyen note · <keep>" && date.Date == new DateTime(2026, 12, 12)
                        && time.Time == new TimeSpan(21, 43, 0) && exchange.IsToggled
                        && Find<Switch>(page, "refund").IsToggled && Find<Switch>(page, "force-career-visible").IsToggled,
                        "No-op closed, froze or changed the draft.");
                }
                amount.Text = (price + 1).ToString(CultureInfo.InvariantCulture);
                Require(CharacterCareerCreateExpenseRules.TryEvaluateDialog(editor.Expense, operation,
                    (int)price + 1, 100m, true, out var rejected)
                    && rejected == CharacterCareerCreateExpenseDialogOutcome.NuyenExchangeValidationRejected,
                    "Fixture did not reach Core's exchange rejection.");
                string multiple = Sr5CareerFlowStrings.Format("The exchange requires an exact multiple of {0} Nuyen. Turn off Karma/Nuyen exchange to record a normal entry. No Karma or Nuyen has changed.", price);
                Require(feedback.IsVisible && feedback.Text == multiple, "Amount change left stale no-op guidance or changed the Core price.");
                await ClickAsync(action);
                Require(alerts.Titles.Last() == Sr5CareerFlowStrings.Text("Invalid Karma/Nuyen exchange")
                    && alerts.Messages.Last() == multiple && navigation.Navigation.NavigationStack.Count == 2,
                    "Exchange rejection lost its localized correction guidance.");
                RequireSameRewardDocument(before, store.Get(runtime.Id).Value!);
                amount.Text = "1.5";
                Require(!feedback.IsVisible && !action.IsEnabled && amount.Text == "1.5", "Invalid input retained stale exchange feedback or changed input.");
                await NumericApply(page, true, "nuyen", operation == CharacterCareerCreateExpenseOperation.NuyenSpent);
                Require(alerts.Titles.Last() == Sr5CareerFlowStrings.Text("Invalid expense")
                    && alerts.Messages.Last() == Sr5CareerFlowStrings.Text("This entry cannot be calculated with the current amount, percentage or exchange rate. Check these values and try again. No Karma or Nuyen has changed."),
                    "Invalid calculation feedback was untranslated or incorrectly reported insufficient funds.");
                RequireSameRewardDocument(before, store.Get(runtime.Id).Value!);
                amount.Text = price.ToString(CultureInfo.InvariantCulture);
                Require(feedback.IsVisible && feedback.Text == noOp, "Correcting amount did not restore no-op guidance.");
                exchange.IsToggled = false;
                Require(action.IsEnabled && feedback.Text != noOp && feedback.Text != multiple,
                    "Turning off exchange retained exchange feedback instead of the ordinary entry's funding result.");
                amount.Text = "4";
                percent.Text = "75.25";
                Require(!feedback.IsVisible && action.IsEnabled, "An affordable normal entry retained stale exchange or funding feedback.");
                var source = new CharacterCareerManualNuyenState(editor.Expense.AvailableKarma,
                    editor.Expense.AvailableNuyen, price, editor.Expense.NuyenPerKarmaWorkingForMan);
                Require(CharacterCareerManualNuyenRules.TryQuote(source,
                    operation == CharacterCareerCreateExpenseOperation.NuyenGained
                        ? CharacterCareerManualNuyenAction.Gain : CharacterCareerManualNuyenAction.Spend,
                    4, 75.25m, false, out var quote), "Fixture lacks a normal Core quote.");
                string expectedReview = CareerExpenseReviewText.Create(editor.Expense, operation,
                    4, 75.25m, false, reason.Text!, date.Date!.Value.Add(time.Time!.Value))!;
                int previousAlerts = alerts.Titles.Count;
                pendingReview = BeginExpenseReview(ui, page);
                RequireExpenseReview(page, expectedReview);
                Require(alerts.Titles.Count == previousAlerts, "The private review escaped into a platform alert.");
                Button canceledConfirm = Find<Button>(page, "review-confirm");
                Button canceledCancel = Find<Button>(page, "review-cancel");
                await NumericApply(page, true, "nuyen", operation == CharacterCareerCreateExpenseOperation.NuyenSpent);
                PropagateExpenseClick(action); // A queued OK must respect the held action gate.
                Require(!pendingReview.IsCompleted, "Reentry dismissed the pending review.");
                RequireExpenseReview(page, expectedReview);
                RequireSameRewardDocument(before, store.Get(runtime.Id).Value!);
                ((IButtonController)canceledCancel).SendClicked();
                await pendingReview;
                pendingReview = null;
                RequireExpenseReviewCleared(page);
                Require(action.IsEnabled && amount.IsEnabled && amount.Text == "4" && percent.Text == "75.25"
                    && reason.Text == "Player Nuyen note · <keep>" && date.Date == new DateTime(2026, 12, 12)
                    && time.Time == new TimeSpan(21, 43, 0) && !exchange.IsToggled
                    && Find<Switch>(page, "refund").IsToggled && !Find<Switch>(page, "force-career-visible").IsToggled,
                    "Cancel did not preserve the editable same-context draft.");
                RequireSameRewardDocument(before, store.Get(runtime.Id).Value!);
                int saving = 0;
                action.PropertyChanged += (_, args) =>
                {
                    if (args.PropertyName != nameof(Button.Text) || action.Text != Sr5CareerFlowStrings.Text("Saving entry…")) return;
                    saving++;
                    Require(Find<ActivityIndicator>(page, "save-progress") is { IsRunning: true, IsVisible: true }
                        && Find<Label>(page, "save-status").Text == action.Text, "Saving feedback was absent or untranslated.");
                };
                string reviewedReason = reason.Text!;
                pendingReview = BeginExpenseReview(ui, page);
                RequireExpenseReview(page, expectedReview);
                PropagateExpenseClick(canceledConfirm);
                PropagateExpenseClick(canceledCancel);
                Require(!pendingReview.IsCompleted, "A retained callback completed a different review.");
                RequireExpenseReview(page, expectedReview);
                RequireSameRewardDocument(before, store.Get(runtime.Id).Value!);
                Button confirmed = Find<Button>(page, "review-confirm");
                ((IButtonController)confirmed).SendClicked();
                PropagateExpenseClick(confirmed); // A duplicate delivered before the save continuation.
                await pendingReview;
                pendingReview = null;
                RequireExpenseReviewCleared(page);
                Require(alerts.Titles.Count == previousAlerts, "A normal inline confirmation displayed a platform alert.");
                var saved = store.Get(runtime.Id).Value!;
                var xml = XElement.Parse(saved.Document.Content);
                Require(saving == 1, $"Expected one saving transition, saw {saving}.");
                Require(saved.ContentRevision == before.ContentRevision + 1 && saved.SavedRevision == saved.ContentRevision,
                    "Normal entry did not save exactly one revision.");
                Require((decimal)xml.Element("nuyen")! == quote!.UpdatedNuyen
                    && (int)xml.Element("karma")! == quote.UpdatedKarma, "Saved balances did not match the reviewed quote.");
                Require(xml.Element("expenses")!.Elements("expense").Count(x => x.Element("reason")?.Value == reviewedReason) == 1,
                    "The saved expense did not preserve the reviewed description exactly once.");
                Require(navigation.Navigation.NavigationStack.Count == 1, "Save did not return to the entry menu.");
                Require(!action.IsEnabled && !Find<ActivityIndicator>(page, "save-progress").IsRunning
                    && Find<Label>(page, "save-status").Text == Sr5CareerFlowStrings.Text("Entry saved. Return to Career to continue."),
                    "The retained page did not show a completed save.");
                await NumericApply(page, true, "nuyen", operation == CharacterCareerCreateExpenseOperation.NuyenSpent);
                RefreshExpense(stale);
                Require(!Find<Button>(stale, "ok").IsEnabled && !Find<Label>(stale, "feedback").IsVisible
                    && Find<Label>(stale, "save-status").IsVisible
                    && Find<Label>(stale, "save-status").Text == Sr5CareerFlowStrings.Text("Reopen the runner and check the balance before trying again."),
                    "Old revision retained exchange submission or lacked localized recovery.");
                await NumericApply(stale, true, "nuyen", false);
                RequireExpenseDraftCleared(stale);
                RequireSameRewardDocument(saved, store.Get(runtime.Id).Value!);

                NumericLifecycle(page, "OnDisappearing");
                RequireExpenseDraftCleared(page, saved: true);
                await ui.BeginAsyncVoid(() => NumericLifecycle(menu, "OnAppearing")).WaitAsync(TimeSpan.FromSeconds(15));
                Button nextEntry = ExpenseMenuButton(menu);
                Require(nextEntry.IsEnabled, "A same-runner save retired the entry menu.");
                await ClickAsync(nextEntry);
                Require(navigation.Navigation.NavigationStack.Count == 2
                    && navigation.Navigation.NavigationStack.Last() is CareerCreateExpensePage fresh
                    && !ReferenceEquals(fresh, page) && Find<Button>(fresh, "ok").IsEnabled
                    && Find<Label>(fresh, "summary").Text == Sr5CareerFlowStrings.Format("{0} Karma · {1} Nuyen",
                        quote.UpdatedKarma, quote.UpdatedNuyen),
                    "Returning from a saved entry did not prepare a fresh editor at the new balance.");
                RequireSameRewardDocument(saved, store.Get(runtime.Id).Value!);
            }
            finally
            {
                NumericLifecycle(page, "OnDisappearing");
                if (pendingReview is not null) await pendingReview;
                NumericLifecycle(menu, "OnDisappearing");
                await ui.DrainDispatchedAsyncVoidAsync();
            }
        }

        async Task CheckDraftReviewAsync(CharacterCareerCreateExpenseOperation operation)
        {
            await using var runtime = new NativeRewardRuntime(contentRoot);
            await runtime.Coordinator.InitializeAsync();
            await runtime.LoadRunnerAsync();
            var editor = (await runtime.Coordinator.PrepareCareerCreateExpenseEditAsync(operation))!;
            var page = new CareerCreateExpensePage(runtime.Coordinator, editor);
            var navigation = new NavigationPage(new ContentPage());
            await navigation.PushAsync(page, false);
            var window = new Window(navigation);
            using var alerts = new IssuedPageAlerts(page, window);
            await alerts.PreflightAsync();
            await ui.BeginAsyncVoid(() => NumericLifecycle(page, "OnAppearing")).WaitAsync(TimeSpan.FromSeconds(15));
            var store = new FileWorkspaceStore(runtime.StateDirectory);
            var before = store.Get(runtime.Id).Value!;
            var amount = Find<Entry>(page, "amount");
            var date = Find<DatePicker>(page, "date");
            var time = Find<TimePicker>(page, "time");
            var action = Find<Button>(page, "ok");
            Task? pending = null;
            try
            {
                amount.Text = "1.5";
                Require(!action.IsEnabled && Find<Label>(page, "amount-validation").IsVisible,
                    "Invalid amount did not disable submission with visible validation.");
                amount.Text = "1";
                Require(action.IsEnabled && !Find<Label>(page, "amount-validation").IsVisible,
                    "Correcting the amount retained stale validation or disabled submission.");
                foreach (string change in new[] { "amount", "invalid-amount", "date", "date-cleared", "time", "time-cleared",
                    "confirmed-amount-aba", "confirmed-date-aba" })
                {
                    amount.Text = "1";
                    date.Date = new DateTime(2026, 12, 12);
                    time.Time = new TimeSpan(21, 43, 0);
                    pending = BeginExpenseReview(ui, page);
                    RequireExpenseReview(page, CurrentReview());
                    Button oldConfirm = Find<Button>(page, "review-confirm");
                    Button oldCancel = Find<Button>(page, "review-cancel");
                    // A queued native change may arrive after Confirm but before its continuation.
                    if (change.StartsWith("confirmed-", StringComparison.Ordinal))
                        ((IButtonController)oldConfirm).SendClicked();
                    switch (change)
                    {
                        case "amount": amount.Text = "2"; break;
                        case "invalid-amount": amount.Text = "1.5"; break;
                        case "date": date.Date = date.Date!.Value.AddDays(-1); break;
                        case "date-cleared": date.Date = null; break;
                        case "time": time.Time = TimeSpan.FromMinutes(1); break;
                        case "time-cleared": time.Time = null; break;
                        case "confirmed-amount-aba":
                            amount.Text = "2";
                            amount.Text = "1";
                            break;
                        case "confirmed-date-aba":
                            date.Date = date.Date!.Value.AddDays(-1);
                            date.Date = new DateTime(2026, 12, 12);
                            break;
                    }
                    RequireExpenseReviewCleared(page);
                    PropagateExpenseClick(oldConfirm);
                    await pending;
                    pending = null;
                    RequireSameRewardDocument(before, store.Get(runtime.Id).Value!);
                    Require(action.IsEnabled == (change != "invalid-amount")
                        && amount.IsEnabled && date.IsEnabled && time.IsEnabled,
                        "Changing a reviewed input consumed the attempt or left the draft frozen.");
                    if (change == "invalid-amount") amount.Text = "1";
                    Require(action.IsEnabled && !Find<Label>(page, "amount-validation").IsVisible,
                        "Correcting a reviewed amount retained stale validation or disabled submission.");
                    pending = BeginExpenseReview(ui, page);
                    RequireExpenseReview(page, CurrentReview());
                    PropagateExpenseClick(oldConfirm);
                    PropagateExpenseClick(oldCancel);
                    Require(!pending.IsCompleted, "A retained callback completed the corrected draft's review.");
                    ((IButtonController)Find<Button>(page, "review-cancel")).SendClicked();
                    await pending;
                    pending = null;
                    RequireExpenseReviewCleared(page);
                    RequireSameRewardDocument(before, store.Get(runtime.Id).Value!);
                    Require(action.IsEnabled && alerts.Titles.Count == 0
                        && navigation.Navigation.NavigationStack.Count == 2,
                        "Correcting a reviewed draft wrote, alerted, navigated or prevented further editing.");
                }
            }
            finally
            {
                NumericLifecycle(page, "OnDisappearing");
                if (pending is not null) await pending;
                await ui.DrainDispatchedAsyncVoidAsync();
            }

            string CurrentReview() => CareerExpenseReviewText.Create(editor.Expense, operation,
                int.Parse(amount.Text, CultureInfo.InvariantCulture), 100m, false,
                Find<Editor>(page, "description").Text!,
                (date.Date ?? DateTime.Today).Date.Add(time.Time ?? TimeSpan.Zero))!;
        }

        async Task CheckBalanceAsync(CharacterCareerCreateExpenseOperation operation)
        {
            await using var runtime = new NativeRewardRuntime(contentRoot);
            await runtime.Coordinator.InitializeAsync();
            await runtime.LoadRunnerAsync();
            var editor = (await runtime.Coordinator.PrepareCareerCreateExpenseEditAsync(operation))!;
            var page = new CareerCreateExpensePage(runtime.Coordinator, editor);
            var navigation = new NavigationPage(new ContentPage());
            await navigation.PushAsync(page, false);
            var window = new Window(navigation);
            using var alerts = new IssuedPageAlerts(page, window, args => args.SetResult(false));
            await alerts.PreflightAsync();
            await ui.BeginAsyncVoid(() => NumericLifecycle(page, "OnAppearing")).WaitAsync(TimeSpan.FromSeconds(15));
            bool nuyen = CharacterCareerCreateExpenseRules.IsNuyen(operation);
            var before = new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!;
            Find<Entry>(page, "amount").Text = CharacterCareerCreateExpenseRules.MaximumAmount.ToString(CultureInfo.InvariantCulture);
            Require(CharacterCareerCreateExpenseRules.TryEvaluateDialog(editor.Expense, operation,
                CharacterCareerCreateExpenseRules.MaximumAmount, 100m, false, out var outcome)
                && outcome == CharacterCareerCreateExpenseDialogOutcome.CallerBalanceValidationRejected,
                "Fixture did not reach Core's funding refusal.");
            var hint = Find<Label>(page, "feedback");
            string message = Sr5CareerFlowStrings.Text(nuyen
                ? "The runner does not have enough Nuyen for this expense. Reduce the amount or percentage and try again. No Karma or Nuyen has changed."
                : "The runner does not have enough Karma for this expense. Reduce the amount and try again. No Karma or Nuyen has changed.");
            Require(hint.IsVisible && hint.Text == message, "Funding refusal lacks accurate currency and actionable guidance.");
            await ClickAsync(Find<Button>(page, "ok"));
            Require(alerts.Titles.Last() == Sr5CareerFlowStrings.Text(nuyen ? "Not enough Nuyen" : "Not enough Karma")
                && alerts.Messages.Last() == message && navigation.Navigation.NavigationStack.Count == 1,
                "Funding refusal changed the existing return behavior or showed the wrong cost currency.");
            RequireSameRewardDocument(before, new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!);
            NumericLifecycle(page, "OnDisappearing");
            await ui.DrainDispatchedAsyncVoidAsync();
        }

        async Task CheckOwnerAsync(bool returning, bool heldReview)
        {
            var owners = new ControlledLinkedOwner();
            var account = DispatchProxy.Create<IAndroidAccountLinkService, ExpenseAccount>();
            var ownerEvents = (ExpenseAccount)(object)account;
            await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners, accountService: account);
            await runtime.Coordinator.InitializeAsync();
            await runtime.LoadRunnerAsync();
            var editor = (await runtime.Coordinator.PrepareCareerCreateExpenseEditAsync(CharacterCareerCreateExpenseOperation.NuyenGained))!;
            var page = new CareerCreateExpensePage(runtime.Coordinator, editor);
            var menu = new CareerCreateExpenseMenuPage(runtime.Coordinator);
            var navigation = new NavigationPage(menu);
            await navigation.PushAsync(page, false);
            var window = new Window(navigation);
            using var alerts = new IssuedPageAlerts(page, window);
            await alerts.PreflightAsync();
            await ui.BeginAsyncVoid(() => NumericLifecycle(page, "OnAppearing")).WaitAsync(TimeSpan.FromSeconds(15));
            FillExpensePrivateDraft(page);
            var before = new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!;
            OwnerScope original = owners.Current;
            Task? pending = null;
            Button? retainedConfirm = null;
            Button? retainedCancel = null;
            try
            {
                if (heldReview)
                {
                    pending = BeginExpenseReview(ui, page);
                    RequireExpenseReview(page, PrivateExpenseReview(editor));
                    retainedConfirm = Find<Button>(page, "review-confirm");
                    retainedCancel = Find<Button>(page, "review-cancel");
                    RequireSameRewardDocument(before, new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!);
                }
                if (returning)
                {
                    NumericLifecycle(page, "OnDisappearing");
                    RequireExpenseDraftCleared(page);
                }
                owners.Set(new OwnerScope("expense-outcome-other"));
                if (!returning)
                {
                    ownerEvents.RaiseChanged();
                    await Task.Yield(); // Observe live privacy handling, without a manual page refresh.
                    RequireExpenseDraftCleared(page);
                }
                owners.Set(original);
                if (pending is not null) { await pending; pending = null; }
                if (retainedConfirm is not null) PropagateExpenseClick(retainedConfirm);
                if (retainedCancel is not null) PropagateExpenseClick(retainedCancel);
                if (returning)
                {
                    Task appearance = ui.BeginAsyncVoid(() => NumericLifecycle(page, "OnAppearing"));
                    RequireExpenseDraftCleared(page); // Before appearance initialization can await.
                    await appearance.WaitAsync(TimeSpan.FromSeconds(15));
                }
                else RefreshExpense(page);
                if (retainedConfirm is not null) PropagateExpenseClick(retainedConfirm);
                if (retainedCancel is not null) PropagateExpenseClick(retainedCancel);
                RequireExpenseDraftCleared(page);
                // Deliver retained input callbacks after retirement, including the
                // exchange callback that used to refill the old amount and reason.
                Find<Switch>(page, "exchange").IsToggled = true;
                Find<Entry>(page, "amount").Text = "321";
                Find<Editor>(page, "description").Text = "Late private draft";
                await NumericApply(page, true, "nuyen", false);
                RequireExpenseDraftCleared(page);
                Require(alerts.Titles.Count == 0 && navigation.Navigation.NavigationStack.Count == 2,
                    "An old-owner callback reviewed or navigated the retired draft.");
                await navigation.PopAsync(false);
                await ui.BeginAsyncVoid(() => NumericLifecycle(menu, "OnAppearing")).WaitAsync(TimeSpan.FromSeconds(15));
                await RetainedMenuClickAsync(ExpenseMenuButton(menu));
                RequireExpenseMenuRetired(menu, navigation);
                RequireSameRewardDocument(before, new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!);
            }
            finally
            {
                NumericLifecycle(page, "OnDisappearing");
                if (pending is not null) await pending;
                NumericLifecycle(menu, "OnDisappearing");
                await ui.DrainDispatchedAsyncVoidAsync();
            }
        }

        async Task CheckRunnerTransitionAsync(bool heldReview)
        {
            await using var runtime = new NativeRewardRuntime(contentRoot);
            await runtime.Coordinator.InitializeAsync();
            await runtime.LoadRunnerAsync();
            var originalId = runtime.Id;
            await runtime.LoadRunnerAsync();
            var otherId = runtime.Id;
            await runtime.Coordinator.SwitchWorkspaceAsync(runtime.Coordinator.State.OpenWorkspaces.Single(x => x.Id == originalId));
            var store = new FileWorkspaceStore(runtime.StateDirectory);
            var before = store.Get(originalId).Value!;
            var otherBefore = store.Get(otherId).Value!;
            var menu = new CareerCreateExpenseMenuPage(runtime.Coordinator);
            Button retainedMenuButton = ExpenseMenuButton(menu);
            var editor = (await runtime.Coordinator.PrepareCareerCreateExpenseEditAsync(CharacterCareerCreateExpenseOperation.NuyenGained))!;
            var page = new CareerCreateExpensePage(runtime.Coordinator, editor);
            var navigation = new NavigationPage(menu);
            await navigation.PushAsync(page, false);
            var window = new Window(navigation);
            using var alerts = new IssuedPageAlerts(page, window);
            await alerts.PreflightAsync();
            await ui.BeginAsyncVoid(() => NumericLifecycle(page, "OnAppearing")).WaitAsync(TimeSpan.FromSeconds(15));
            FillExpensePrivateDraft(page);
            Task? pending = null;
            Button? retainedConfirm = null;
            Button? retainedCancel = null;
            try
            {
                if (heldReview)
                {
                    pending = BeginExpenseReview(ui, page);
                    RequireExpenseReview(page, PrivateExpenseReview(editor));
                    retainedConfirm = Find<Button>(page, "review-confirm");
                    retainedCancel = Find<Button>(page, "review-cancel");
                    Require(alerts.Titles.Count == 0, "The private review escaped into a platform alert.");
                    RequireSameRewardDocument(before, store.Get(originalId).Value!);
                }
                else
                {
                    NumericLifecycle(page, "OnDisappearing");
                    RequireExpenseDraftCleared(page);
                }

                await runtime.Coordinator.SwitchWorkspaceAsync(runtime.Coordinator.State.OpenWorkspaces.Single(x => x.Id == otherId));
                await Task.Yield(); // Dispatch privacy refresh without joining the held review.
                if (heldReview) RequireExpenseDraftCleared(page);
                await runtime.Coordinator.SwitchWorkspaceAsync(runtime.Coordinator.State.OpenWorkspaces.Single(x => x.Id == originalId));
                if (heldReview)
                {
                    await pending!;
                    pending = null;
                    PropagateExpenseClick(retainedConfirm!);
                    PropagateExpenseClick(retainedCancel!);
                }
                else
                {
                    Task appearance = ui.BeginAsyncVoid(() => NumericLifecycle(page, "OnAppearing"));
                    RequireExpenseDraftCleared(page);
                    await appearance.WaitAsync(TimeSpan.FromSeconds(15));
                }
                RequireExpenseDraftCleared(page);
                await NumericApply(page, true, "nuyen", false);
                Require(alerts.Titles.Count == 0 && navigation.Navigation.NavigationStack.Count == 2,
                    "A stale review completed navigation after switching runners away and back.");
                NumericLifecycle(page, "OnDisappearing");
                await navigation.PopAsync(false);
                await ui.BeginAsyncVoid(() => NumericLifecycle(menu, "OnAppearing")).WaitAsync(TimeSpan.FromSeconds(15));
                await RetainedMenuClickAsync(retainedMenuButton);
                RequireExpenseMenuRetired(menu, navigation);
                RequireSameRewardDocument(before, store.Get(originalId).Value!);
                RequireSameRewardDocument(otherBefore, store.Get(otherId).Value!);
            }
            finally
            {
                NumericLifecycle(page, "OnDisappearing");
                if (pending is not null) await pending;
                NumericLifecycle(menu, "OnDisappearing");
                await ui.DrainDispatchedAsyncVoidAsync();
            }
        }

        async Task CheckStaleReviewAsync()
        {
            await using var runtime = new NativeRewardRuntime(contentRoot);
            await runtime.Coordinator.InitializeAsync();
            await runtime.LoadRunnerAsync();
            var editor = (await runtime.Coordinator.PrepareCareerCreateExpenseEditAsync(CharacterCareerCreateExpenseOperation.NuyenGained))!;
            var page = new CareerCreateExpensePage(runtime.Coordinator, editor);
            var navigation = new NavigationPage(new ContentPage());
            await navigation.PushAsync(page, false);
            var window = new Window(navigation);
            using var alerts = new IssuedPageAlerts(page, window);
            await alerts.PreflightAsync();
            await ui.BeginAsyncVoid(() => NumericLifecycle(page, "OnAppearing")).WaitAsync(TimeSpan.FromSeconds(15));
            var store = new FileWorkspaceStore(runtime.StateDirectory);
            var before = store.Get(runtime.Id).Value!;
            Task? pending = null;
            try
            {
                FillExpensePrivateDraft(page);
                pending = BeginExpenseReview(ui, page);
                RequireExpenseReview(page, PrivateExpenseReview(editor));
                Button confirm = Find<Button>(page, "review-confirm");
                Button cancel = Find<Button>(page, "review-cancel");
                RequireSameRewardDocument(before, store.Get(runtime.Id).Value!);
                // A separate real transaction advances this runner while its review is open.
                await runtime.Coordinator.ApplyCareerCreateExpenseEditAsync(new CareerCreateExpenseEditRequest(
                    editor.WorkspaceId, editor.ContentRevision, editor.Expense, editor.Operation,
                    1, 100m, "Separate entry", new DateTime(2026, 12, 13), false, false, false));
                await Task.Yield();
                RequireExpenseDraftCleared(page); // No manual Refresh and no confirmation to release the gate.
                var advanced = store.Get(runtime.Id).Value!;
                Require(advanced.ContentRevision == before.ContentRevision + 1
                    && advanced.SavedRevision == advanced.ContentRevision,
                    "Fixture did not advance the runner revision while review was pending.");
                await pending;
                pending = null;
                PropagateExpenseClick(confirm);
                PropagateExpenseClick(cancel);
                await NumericApply(page, true, "nuyen", false);
                RequireExpenseDraftCleared(page);
                Require(alerts.Titles.Count == 0 && navigation.Navigation.NavigationStack.Count == 2,
                    "A stale-revision review displayed an alert or navigated after retirement.");
                RequireSameRewardDocument(advanced, store.Get(runtime.Id).Value!);
            }
            finally
            {
                NumericLifecycle(page, "OnDisappearing");
                if (pending is not null) await pending;
                await ui.DrainDispatchedAsyncVoidAsync();
            }
        }

        async Task CheckDepartedReviewAsync()
        {
            await using var runtime = new NativeRewardRuntime(contentRoot);
            await runtime.Coordinator.InitializeAsync();
            await runtime.LoadRunnerAsync();
            var editor = (await runtime.Coordinator.PrepareCareerCreateExpenseEditAsync(CharacterCareerCreateExpenseOperation.NuyenGained))!;
            var page = new CareerCreateExpensePage(runtime.Coordinator, editor);
            var navigation = new NavigationPage(new ContentPage());
            await navigation.PushAsync(page, false);
            var window = new Window(navigation);
            using var alerts = new IssuedPageAlerts(page, window);
            await alerts.PreflightAsync();
            await ui.BeginAsyncVoid(() => NumericLifecycle(page, "OnAppearing")).WaitAsync(TimeSpan.FromSeconds(15));
            var store = new FileWorkspaceStore(runtime.StateDirectory);
            var before = store.Get(runtime.Id).Value!;
            Task? pending = null;
            try
            {
                FillExpensePrivateDraft(page);
                pending = BeginExpenseReview(ui, page);
                RequireExpenseReview(page, PrivateExpenseReview(editor));
                Button confirm = Find<Button>(page, "review-confirm");
                Button cancel = Find<Button>(page, "review-cancel");
                NumericLifecycle(page, "OnDisappearing");
                RequireExpenseDraftCleared(page); // Synchronous privacy, before joining the held action.
                PropagateExpenseClick(confirm);
                await pending;
                pending = null;
                await ui.BeginAsyncVoid(() => NumericLifecycle(page, "OnAppearing")).WaitAsync(TimeSpan.FromSeconds(15));
                PropagateExpenseClick(confirm);
                PropagateExpenseClick(cancel);
                await NumericApply(page, true, "nuyen", false);
                RequireExpenseDraftCleared(page);
                Require(alerts.Titles.Count == 0 && navigation.Navigation.NavigationStack.Count == 2,
                    "A departed review was resurrected on the same runner.");
                RequireSameRewardDocument(before, store.Get(runtime.Id).Value!);
            }
            finally
            {
                NumericLifecycle(page, "OnDisappearing");
                if (pending is not null) await pending;
                await ui.DrainDispatchedAsyncVoidAsync();
            }
        }

        async Task CheckManualPrivacyAsync(string currency, string transition, bool heldReview)
        {
            var owners = new ControlledLinkedOwner();
            var account = DispatchProxy.Create<IAndroidAccountLinkService, ExpenseAccount>();
            var ownerEvents = (ExpenseAccount)(object)account;
            await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners, accountService: account);
            await runtime.Coordinator.InitializeAsync();
            await runtime.LoadRunnerAsync();
            var c = runtime.Coordinator;
            var originalId = runtime.Id;
            var otherId = originalId;
            if (transition == "runner")
            {
                await runtime.LoadRunnerAsync();
                otherId = runtime.Id;
                await c.SwitchWorkspaceAsync(c.State.OpenWorkspaces.Single(x => x.Id == originalId));
            }
            var store = new FileWorkspaceStore(runtime.StateDirectory);
            var before = store.Get(originalId).Value!;
            var otherBefore = store.Get(otherId).Value!;
            const string reason = "Private manual note · <discard>";
            DateTime date = new(2026, 12, 12, 21, 43, 0);
            NativePageBase page;
            string expected;
            if (currency == "karma")
            {
                var editor = (await c.PrepareCareerManualKarmaEditAsync())!;
                page = new CareerManualKarmaPage(c, editor);
                Require(CharacterCareerManualKarmaRules.TryQuote(editor.Karma, CharacterCareerManualKarmaAction.Gain,
                    5, false, out var quote), "Manual Karma privacy fixture is invalid.");
                expected = CareerExpenseReviewText.NewEntry(quote!.KarmaExpenseAmount, quote.UpdatedKarma,
                    quote.NuyenExpenseAmount, quote.UpdatedNuyen, reason, date);
            }
            else
            {
                var editor = (await c.PrepareCareerManualNuyenEditAsync())!;
                page = new CareerManualNuyenPage(c, editor);
                Require(CharacterCareerManualNuyenRules.TryQuote(editor.Nuyen, CharacterCareerManualNuyenAction.Gain,
                    5, 87.5m, false, out var quote), "Manual Nuyen privacy fixture is invalid.");
                expected = CareerExpenseReviewText.NewEntry(quote!.KarmaExpenseAmount, quote.UpdatedKarma,
                    quote.NuyenExpenseAmount, quote.UpdatedNuyen, reason, date);
            }
            string prefix = "career-manual-" + currency;
            T Field<T>(string suffix) where T : Element => FindCareerExpense<T>(page, prefix, suffix);
            var navigation = new NavigationPage(new ContentPage());
            await navigation.PushAsync(page, false);
            var window = new Window(navigation);
            using var alerts = new IssuedPageAlerts(page, window);
            await alerts.PreflightAsync();
            await ui.BeginAsyncVoid(() => NumericLifecycle(page, "OnAppearing")).WaitAsync(TimeSpan.FromSeconds(15));
            Field<Entry>("amount").Text = "5";
            Field<Editor>("reason").Text = reason;
            Field<DatePicker>("date").Date = date.Date;
            Field<TimePicker>("time").Time = date.TimeOfDay;
            Field<Switch>("refund").IsToggled = true;
            if (currency == "nuyen") Field<Entry>("percent").Text = "87.5";
            ((IButtonController)Field<Button>("options-toggle")).SendClicked();
            Task? pending = null;
            Button? confirm = null, cancel = null;
            try
            {
                // A notification with the same selection must preserve the draft, even while reviewing.
                NotifyCareerExpenseCoordinatorChanged(c);
                await Task.Yield();
                Require(Field<Entry>("amount").Text == "5" && Field<Entry>("amount").IsEnabled
                    && Field<Editor>("reason").Text == reason, "A same-selection rerender retired the manual draft.");
                if (heldReview)
                {
                    pending = BeginCareerExpenseReview(ui, page, prefix, "gain");
                    RequireCareerExpenseReview(page, prefix, expected);
                    Button oldConfirm = Field<Button>("review-confirm"), oldCancel = Field<Button>("review-cancel");
                    PropagateExpenseClick(oldCancel);
                    await pending;
                    pending = null;
                    RequireCareerExpenseReviewCleared(page, prefix);
                    Require(Field<Entry>("amount").Text == "5" && Field<Entry>("amount").IsEnabled
                        && Field<Editor>("reason").Text == reason && Field<DatePicker>("date").Date == date.Date
                        && Field<TimePicker>("time").Time == date.TimeOfDay && Field<Switch>("refund").IsToggled
                        && Field<VerticalStackLayout>("options").IsVisible
                        && (currency != "nuyen" || Field<Entry>("percent").Text == "87.5"),
                        "Manual review Cancel lost inputs or expanded options.");
                    pending = BeginCareerExpenseReview(ui, page, prefix, "gain");
                    confirm = Field<Button>("review-confirm");
                    cancel = Field<Button>("review-cancel");
                    PropagateExpenseClick(oldConfirm);
                    PropagateExpenseClick(oldCancel);
                    PropagateExpenseClick(Field<Button>("gain"));
                    PropagateExpenseClick(Field<Button>("options-toggle"));
                    await NumericApply(page, false, currency, false);
                    NotifyCareerExpenseCoordinatorChanged(c);
                    await Task.Yield();
                    Require(!pending.IsCompleted, "A stale callback/reentry or same-selection rerender dismissed the review.");
                    RequireCareerExpenseReview(page, prefix, expected);
                    RequireSameRewardDocument(before, store.Get(originalId).Value!);
                }
                switch (transition)
                {
                    case "owner":
                        OwnerScope originalOwner = owners.Current;
                        CultureInfo originalUi = CultureInfo.CurrentUICulture;
                        try
                        {
                            // Coordinator notifications can arrive under a different background culture.
                            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-GB");
                            owners.Set(new OwnerScope("manual-review-other"));
                            ownerEvents.RaiseChanged();
                        }
                        finally { CultureInfo.CurrentUICulture = originalUi; }
                        await Task.Yield();
                        RequireManualExpenseDraftCleared(page, currency);
                        owners.Set(originalOwner);
                        break;
                    case "runner":
                        await c.SwitchWorkspaceAsync(c.State.OpenWorkspaces.Single(x => x.Id == otherId));
                        await Task.Yield();
                        RequireManualExpenseDraftCleared(page, currency);
                        await c.SwitchWorkspaceAsync(c.State.OpenWorkspaces.Single(x => x.Id == originalId));
                        break;
                    case "revision":
                        var separate = (await c.PrepareCareerCreateExpenseEditAsync(CharacterCareerCreateExpenseOperation.NuyenGained))!;
                        await c.ApplyCareerCreateExpenseEditAsync(new CareerCreateExpenseEditRequest(
                            separate.WorkspaceId, separate.ContentRevision, separate.Expense, separate.Operation,
                            1, 100m, "Separate entry", date.AddDays(1), false, false, false));
                        await Task.Yield();
                        RequireManualExpenseDraftCleared(page, currency);
                        var advanced = store.Get(originalId).Value!;
                        Require(advanced.ContentRevision == before.ContentRevision + 1
                            && advanced.SavedRevision == advanced.ContentRevision,
                            "The separate transaction did not advance the pending manual draft revision.");
                        before = advanced;
                        break;
                    case "departure":
                        NumericLifecycle(page, "OnDisappearing");
                        RequireManualExpenseDraftCleared(page, currency);
                        // Verify immediate retirement before joining the dismissed review. The harness
                        // only admits the next async-void lifecycle once that callback has returned.
                        if (pending is not null) { await pending; pending = null; }
                        await ui.BeginAsyncVoid(() => NumericLifecycle(page, "OnAppearing")).WaitAsync(TimeSpan.FromSeconds(15));
                        break;
                }
                if (pending is not null) { await pending; pending = null; }
                if (confirm is not null) PropagateExpenseClick(confirm);
                if (cancel is not null) PropagateExpenseClick(cancel);
                RequireManualExpenseDraftCleared(page, currency);
                Field<Switch>("exchange").IsToggled = true;
                Field<Entry>("amount").Text = "321";
                Field<Editor>("reason").Text = "Late private draft";
                PropagateExpenseClick(Field<Button>("options-toggle"));
                await NumericApply(page, false, currency, false);
                RequireManualExpenseDraftCleared(page, currency);
                Require(alerts.Titles.Count == 0 && navigation.Navigation.NavigationStack.Count == 2,
                    "A retired manual draft exposed a native alert, saved or navigated after its context changed.");
                RequireSameRewardDocument(before, store.Get(originalId).Value!);
                if (otherId != originalId) RequireSameRewardDocument(otherBefore, store.Get(otherId).Value!);
                Console.WriteLine($"PASS manual {currency}/{transition}/review={heldReview}: localized private review, Cancel, stale callbacks and context retirement.");
            }
            finally
            {
                NumericLifecycle(page, "OnDisappearing");
                if (pending is not null) await pending;
                await ui.DrainDispatchedAsyncVoidAsync();
            }
        }

        Task ClickAsync(Button button) => ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked())
            .WaitAsync(TimeSpan.FromSeconds(20));

        Task RetainedMenuClickAsync(Button button)
        {
            Require(!button.IsEnabled, "A retired menu still accepts ordinary taps.");
            int started = ui.AsyncVoidStarts;
            ((IButtonController)button).SendClicked();
            Require(ui.AsyncVoidStarts == started, "A disabled menu accepted an ordinary tap.");
            // Deliver the existing registered callback, as if queued before the
            // context changed. Do not enable the button or replace a page guard.
            Type element = typeof(Button).Assembly.GetType("Microsoft.Maui.Controls.Internals.IButtonElement", true)!;
            MethodInfo propagate = element.GetMethod("PropagateUpClicked")
                ?? throw new InvalidOperationException("SETUP: actual MAUI Clicked propagation is unavailable.");
            return ui.BeginAsyncVoid(() => propagate.Invoke(button, null)).WaitAsync(TimeSpan.FromSeconds(20));
        }
    }

    private static T Find<T>(CareerCreateExpensePage page, string suffix) where T : Element
        => FindCareerExpense<T>(page, "career-create-expense", suffix);

    private static void RefreshExpense(CareerCreateExpensePage page)
        => typeof(CareerCreateExpensePage).GetMethod("Refresh", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, null);

    // ControlledLinkedOwner.Set updates the stamp silently. Deliver the account event
    // through the actual coordinator subscription, including while a review is open.
    public class ExpenseAccount : CreationPageAccount
    {
        private EventHandler? _changed;

        public void RaiseChanged()
        {
            Require(_changed is not null, "The coordinator did not subscribe to account changes.");
            _changed!.Invoke(this, EventArgs.Empty);
        }

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            switch (method?.Name)
            {
                case "add_Changed": _changed += (EventHandler)args![0]!; return null;
                case "remove_Changed": _changed -= (EventHandler)args![0]!; return null;
                default: return base.Invoke(method, args);
            }
        }
    }

    private static void NotifyCareerExpenseCoordinatorChanged(RunnerSessionCoordinator coordinator)
    {
        // A progress update under the same owner must preserve the draft.
        MethodInfo notify = typeof(RunnerSessionCoordinator)
            .GetMethod("NotifySaveFeedbackProgress", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("SETUP: coordinator progress notification is unavailable.");
        notify.Invoke(coordinator, null);
    }

    private static Button ExpenseMenuButton(CareerCreateExpenseMenuPage menu)
        => FindCareerExpense<Button>(menu, "career-create-expense", "nuyen-gained");

    private static void RequireExpenseMenuRetired(CareerCreateExpenseMenuPage menu, NavigationPage navigation)
        => Require(!ExpenseMenuButton(menu).IsEnabled && navigation.Navigation.NavigationStack.Count == 1
            && NumericElements(menu).OfType<Label>().Any(x => x.IsVisible
                && x.AutomationId == "career-create-expense-menu-status"
                && x.Text == Sr5CareerFlowStrings.Text("Return to Career and open a new entry for the current runner.")),
            "An old menu reopened an entry after an owner/runner transition or lacked recovery guidance.");

    private static void FillExpensePrivateDraft(CareerCreateExpensePage page)
    {
        Find<Entry>(page, "amount").Text = "123";
        Find<Entry>(page, "percent").Text = "87.5";
        Find<Editor>(page, "description").Text = "Private runner note · <discard>";
        Find<DatePicker>(page, "date").Date = new DateTime(2026, 12, 12);
        Find<TimePicker>(page, "time").Time = new TimeSpan(21, 43, 0);
        Find<Switch>(page, "refund").IsToggled = true;
    }

    private static string PrivateExpenseReview(CareerCreateExpenseEditorState editor)
        => CareerExpenseReviewText.Create(editor.Expense, editor.Operation, 123, 87.5m, false,
            "Private runner note · <discard>", new DateTime(2026, 12, 12, 21, 43, 0))!;

    private static Task BeginExpenseReview(IssuedPageUiContext ui, CareerCreateExpensePage page)
        => BeginCareerExpenseReview(ui, page, "career-create-expense", "ok");

    private static T FindCareerExpense<T>(NativePageBase page, string prefix, string suffix) where T : Element
    {
        string id = prefix + "-" + suffix;
        T[] controls = NumericElements(page).OfType<T>().Where(x => x.AutomationId == id).ToArray();
        Require(controls.Length == 1, $"Expected one {typeof(T).Name} control {id}; found {controls.Length}.");
        return controls[0];
    }

    private static Task BeginCareerExpenseReview(IssuedPageUiContext ui, NativePageBase page, string prefix, string action)
    {
        Task pending = ui.BeginAsyncVoid(() => ((IButtonController)FindCareerExpense<Button>(page, prefix, action)).SendClicked())
            .WaitAsync(TimeSpan.FromSeconds(20));
        Require(!pending.IsCompleted && FindCareerExpense<VerticalStackLayout>(page, prefix, "review").IsVisible
            && !FindCareerExpense<Button>(page, prefix, action).IsEnabled
            && !FindCareerExpense<Entry>(page, prefix, "amount").IsEnabled,
            "The real submit callback did not hold an inline review with the draft frozen.");
        return pending;
    }

    private static void RequireExpenseReview(CareerCreateExpensePage page, string expected)
        => RequireCareerExpenseReview(page, "career-create-expense", expected);

    private static void RequireCareerExpenseReview(NativePageBase page, string prefix, string expected)
    {
        T Field<T>(string suffix) where T : Element => FindCareerExpense<T>(page, prefix, suffix);
        Require(!string.IsNullOrEmpty(expected) && Field<VerticalStackLayout>("review").IsVisible
            && Field<Label>("review-title").Text == Sr5CareerFlowStrings.Text("Review entry")
            && Field<Label>("review-text").Text == expected
            && Field<Button>("review-confirm") is { IsVisible: true, IsEnabled: true } confirm
            && confirm.Text == Sr5CareerFlowStrings.Text("Confirm")
            && Field<Button>("review-cancel") is { IsVisible: true, IsEnabled: true } cancel
            && cancel.Text == Sr5CareerFlowStrings.Text("Cancel")
            && Field<Entry>("amount").Parent is VisualElement { IsVisible: false }
            && !Field<ActivityIndicator>("save-progress").IsRunning,
            "The inline confirmation lost the exact localized review, actions or pending state.");
        Require(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "en"
            || (Field<Label>("review-title").Text != "Review entry"
                && Field<Button>("review-confirm").Text != "Confirm"
                && Field<Button>("review-cancel").Text != "Cancel"),
            "The inline review actions fell back to English.");
    }

    private static void RequireExpenseReviewCleared(CareerCreateExpensePage page)
        => RequireCareerExpenseReviewCleared(page, "career-create-expense");

    private static void RequireCareerExpenseReviewCleared(NativePageBase page, string prefix)
    {
        var review = FindCareerExpense<VerticalStackLayout>(page, prefix, "review");
        RequireCareerExpenseCleared(prefix,
            (!review.IsVisible, "review.IsVisible must be false"),
            (string.IsNullOrEmpty(FindCareerExpense<Label>(page, prefix, "review-text").Text), "review-text.Text must be empty"));
        foreach (Button button in NumericElements(review).OfType<Button>())
            Require(!button.IsEnabled, $"A dismissed {prefix} review retained an enabled {button.AutomationId} button.");
    }

    private static void RequireManualExpenseDraftCleared(NativePageBase page, string currency)
    {
        string prefix = "career-manual-" + currency;
        T Field<T>(string suffix) where T : Element => FindCareerExpense<T>(page, prefix, suffix);
        RequireCareerExpenseReviewCleared(page, prefix);
        RequireCareerExpenseCleared(prefix,
            (string.IsNullOrEmpty(Field<Entry>("amount").Text), "amount.Text must be empty"),
            (currency != "nuyen" || string.IsNullOrEmpty(Field<Entry>("percent").Text), "percent.Text must be empty"),
            (string.IsNullOrEmpty(Field<Editor>("reason").Text), "reason.Text must be empty"),
            (string.IsNullOrEmpty(Field<Label>("summary").Text), "summary.Text must be empty"),
            (string.IsNullOrEmpty(Field<Label>("amount-validation").Text), "amount-validation.Text must be empty"),
            (Field<DatePicker>("date").Date is null, "date.Date must be null"),
            (Field<TimePicker>("time").Time is null, "time.Time must be null"),
            (!Field<Switch>("refund").IsToggled, "refund.IsToggled must be false"),
            (!Field<Switch>("exchange").IsToggled, "exchange.IsToggled must be false"),
            (!Field<Switch>("force-career-visible").IsToggled, "force-career-visible.IsToggled must be false"),
            (!Field<Button>("gain").IsEnabled, "gain.IsEnabled must be false"),
            (!Field<Button>("spend").IsEnabled, "spend.IsEnabled must be false"),
            (!Field<Button>("options-toggle").IsEnabled, "options-toggle.IsEnabled must be false"),
            (!Field<VerticalStackLayout>("options").IsVisible, "options.IsVisible must be false"),
            (!Field<Entry>("amount").IsEnabled, "amount.IsEnabled must be false"),
            (Field<Entry>("amount").Parent is VisualElement { IsVisible: false }, "amount.Parent must be a hidden draft"),
            (Field<Entry>("amount").Parent is VisualElement { IsEnabled: false }, "amount.Parent must be a disabled draft"),
            (!Field<ActivityIndicator>("save-progress").IsRunning, "save-progress.IsRunning must be false"),
            (!Field<ActivityIndicator>("save-progress").IsVisible, "save-progress.IsVisible must be false"),
            (Field<Label>("save-status").IsVisible, "save-status.IsVisible must be true"),
            (Field<Label>("save-status").Text == Sr5CareerFlowStrings.Text("Reopen the runner and check the balance before trying again."),
                "save-status.Text must match localized recovery guidance"));
    }

    private static void PropagateExpenseClick(Button button)
    {
        // Deliver the actual registered MAUI callback even after ordinary taps are disabled.
        Type element = typeof(Button).Assembly.GetType("Microsoft.Maui.Controls.Internals.IButtonElement", true)!;
        MethodInfo propagate = element.GetMethod("PropagateUpClicked")
            ?? throw new InvalidOperationException("SETUP: actual MAUI Clicked propagation is unavailable.");
        propagate.Invoke(button, null);
    }

    private static void RequireExpenseDraftCleared(CareerCreateExpensePage page, bool saved = false)
    {
        RequireExpenseReviewCleared(page);
        RequireCareerExpenseCleared("career-create-expense",
            (string.IsNullOrEmpty(Find<Entry>(page, "amount").Text), "amount.Text must be empty"),
            (string.IsNullOrEmpty(Find<Entry>(page, "percent").Text), "percent.Text must be empty"),
            (string.IsNullOrEmpty(Find<Editor>(page, "description").Text), "description.Text must be empty"),
            (string.IsNullOrEmpty(Find<Label>(page, "summary").Text), "summary.Text must be empty"),
            (string.IsNullOrEmpty(Find<Label>(page, "feedback").Text), "feedback.Text must be empty"),
            (!Find<Label>(page, "feedback").IsVisible, "feedback.IsVisible must be false"),
            (Find<DatePicker>(page, "date").Date is null, "date.Date must be null"),
            (Find<TimePicker>(page, "time").Time is null, "time.Time must be null"),
            (!Find<Switch>(page, "refund").IsToggled, "refund.IsToggled must be false"),
            (!Find<Switch>(page, "exchange").IsToggled, "exchange.IsToggled must be false"),
            (!Find<Switch>(page, "force-career-visible").IsToggled, "force-career-visible.IsToggled must be false"),
            (!Find<Button>(page, "ok").IsEnabled, "ok.IsEnabled must be false"),
            (!Find<Entry>(page, "amount").IsEnabled, "amount.IsEnabled must be false"),
            (!Find<Entry>(page, "percent").IsEnabled, "percent.IsEnabled must be false"),
            (!Find<Editor>(page, "description").IsEnabled, "description.IsEnabled must be false"),
            (!Find<DatePicker>(page, "date").IsEnabled, "date.IsEnabled must be false"),
            (!Find<TimePicker>(page, "time").IsEnabled, "time.IsEnabled must be false"),
            (!Find<Switch>(page, "refund").IsEnabled, "refund.IsEnabled must be false"),
            (!Find<Switch>(page, "exchange").IsEnabled, "exchange.IsEnabled must be false"),
            (!Find<Switch>(page, "force-career-visible").IsEnabled, "force-career-visible.IsEnabled must be false"),
            (Find<Entry>(page, "amount").Parent is VisualElement { IsVisible: false }, "amount.Parent must be a hidden draft"),
            (Find<Entry>(page, "amount").Parent is VisualElement { IsEnabled: false }, "amount.Parent must be a disabled draft"),
            (!Find<Label>(page, "amount-validation").IsVisible, "amount-validation.IsVisible must be false"),
            (!Find<Label>(page, "percent-validation").IsVisible, "percent-validation.IsVisible must be false"),
            (!Find<ActivityIndicator>(page, "save-progress").IsRunning, "save-progress.IsRunning must be false"),
            (!Find<ActivityIndicator>(page, "save-progress").IsVisible, "save-progress.IsVisible must be false"),
            (Find<Label>(page, "save-status").IsVisible, "save-status.IsVisible must be true"),
            (Find<Label>(page, "save-status").Text == Sr5CareerFlowStrings.Text(saved
                ? "Entry saved. Return to Career to continue." : "Reopen the runner and check the balance before trying again."),
                "save-status.Text must match localized recovery guidance"));
    }

    private static void RequireCareerExpenseCleared(string prefix, params (bool Cleared, string Requirement)[] checks)
    {
        // Report only control/property names and expectations, never private field values.
        string[] failures = checks.Where(check => !check.Cleared).Select(check => check.Requirement).ToArray();
        Require(failures.Length == 0, $"Retired {prefix} controls failed: {string.Join("; ", failures)}.");
    }
}
