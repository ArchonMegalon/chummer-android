using System.Globalization;
using System.Reflection;
using System.Xml.Linq;
using Chummer.Android.Native;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Owners;
using Chummer.Infrastructure.Workspaces;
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
                    await CheckOwnerAsync();
                    Console.WriteLine($"PASS {culture}: live exchange guidance, no-op/rejection, normal save, funding, duplicate, revision and owner guards.");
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
            var navigation = new NavigationPage(new ContentPage());
            await navigation.PushAsync(page, false);
            var window = new Window(navigation);
            bool confirm = false;
            using var alerts = new IssuedPageAlerts(page, window, args => args.SetResult(confirm));
            await alerts.PreflightAsync();
            await ui.BeginAsyncVoid(() => NumericLifecycle(page, "OnAppearing")).WaitAsync(TimeSpan.FromSeconds(15));
            try
            {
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
                await ClickAsync(action); // Cancel the normal review first.
                Require(alerts.Titles.Last() == Sr5CareerFlowStrings.Text("Review entry") && action.IsEnabled,
                    "Corrected entry did not reach the normal review.");
                RequireSameRewardDocument(before, store.Get(runtime.Id).Value!);
                int saving = 0;
                action.PropertyChanged += (_, args) =>
                {
                    if (args.PropertyName != nameof(Button.Text) || action.Text != Sr5CareerFlowStrings.Text("Saving entry…")) return;
                    saving++;
                    Require(Find<ActivityIndicator>(page, "save-progress") is { IsRunning: true, IsVisible: true }
                        && Find<Label>(page, "save-status").Text == action.Text, "Saving feedback was absent or untranslated.");
                };
                confirm = true;
                await ClickAsync(action);
                var saved = store.Get(runtime.Id).Value!;
                var xml = XElement.Parse(saved.Document.Content);
                Require(saving == 1 && saved.ContentRevision == before.ContentRevision + 1
                    && saved.SavedRevision == saved.ContentRevision && (decimal)xml.Element("nuyen")! == quote!.UpdatedNuyen
                    && (int)xml.Element("karma")! == quote.UpdatedKarma
                    && xml.Element("expenses")!.Elements("expense").Count(x => x.Element("reason")?.Value == reason.Text) == 1
                    && navigation.Navigation.NavigationStack.Count == 1 && !action.IsEnabled
                    && !Find<ActivityIndicator>(page, "save-progress").IsRunning
                    && Find<Label>(page, "save-status").Text == Sr5CareerFlowStrings.Text("Entry saved. Return to Career to continue."),
                    "Normal entry did not save exactly one Core-priced revision and return safely.");
                await NumericApply(page, true, "nuyen", operation == CharacterCareerCreateExpenseOperation.NuyenSpent);
                RefreshExpense(stale);
                Require(!Find<Button>(stale, "ok").IsEnabled && !Find<Label>(stale, "feedback").IsVisible
                    && Find<Label>(stale, "save-status").IsVisible
                    && Find<Label>(stale, "save-status").Text == Sr5CareerFlowStrings.Text("Reopen the runner and check the balance before trying again."),
                    "Old revision retained exchange submission or lacked localized recovery.");
                await NumericApply(stale, true, "nuyen", false);
                RequireSameRewardDocument(saved, store.Get(runtime.Id).Value!);
            }
            finally { NumericLifecycle(page, "OnDisappearing"); await ui.DrainDispatchedAsyncVoidAsync(); }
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

        async Task CheckOwnerAsync()
        {
            var owners = new ControlledLinkedOwner();
            await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners);
            await runtime.Coordinator.InitializeAsync();
            await runtime.LoadRunnerAsync();
            var editor = (await runtime.Coordinator.PrepareCareerCreateExpenseEditAsync(CharacterCareerCreateExpenseOperation.NuyenGained))!;
            var page = new CareerCreateExpensePage(runtime.Coordinator, editor);
            Find<Switch>(page, "exchange").IsToggled = true;
            var before = new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!;
            OwnerScope original = owners.Current;
            owners.Set(new OwnerScope("expense-outcome-other"));
            owners.Set(original);
            RefreshExpense(page);
            Require(!Find<Button>(page, "ok").IsEnabled && !Find<Label>(page, "feedback").IsVisible
                && Find<Label>(page, "save-status").Text == Sr5CareerFlowStrings.Text("Reopen the runner and check the balance before trying again."),
                "Owner ABA retained an actionable stale exchange draft.");
            await NumericApply(page, true, "nuyen", false);
            RequireSameRewardDocument(before, new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!);
        }

        Task ClickAsync(Button button) => ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked())
            .WaitAsync(TimeSpan.FromSeconds(20));
    }

    private static T Find<T>(CareerCreateExpensePage page, string suffix) where T : Element
        => NumericElements(page).OfType<T>().Single(x => x.AutomationId == "career-create-expense-" + suffix);

    private static void RefreshExpense(CareerCreateExpensePage page)
        => typeof(CareerCreateExpensePage).GetMethod("Refresh", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, null);
}
