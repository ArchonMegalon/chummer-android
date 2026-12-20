using System.Globalization;
using System.Reflection;
using System.Xml.Linq;
using Chummer.Android.Native;
using Chummer.Contracts.Characters;
using Chummer.Infrastructure.Workspaces;
using Microsoft.Maui.Controls;

internal static partial class AfterRunAuthorityHarness
{
    // Managed MAUI controls and actual page callbacks/Core persistence. The
    // MaxLength assertion protects native paste admission; Text assignment here
    // does not exercise an Android IME or its platform input filter.
    internal static async Task RunCareerNumericInputAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        var failures = new List<string>();
        await ui.RunAsync(async () =>
        {
            foreach (bool createExpense in new[] { true, false })
            foreach (string currency in new[] { "karma", "nuyen" })
            foreach (bool spend in new[] { false, true })
            {
                string route = $"{(createExpense ? "create-expense" : "manual")}/{currency}/{(spend ? "spend" : "gain")}";
                try { await CheckRoute(createExpense, currency, spend); }
                catch (Exception error)
                {
                    failures.Add(route);
                    Console.WriteLine($"FAIL {route}: {error}");
                }
            }
        });
        if (failures.Count != 0)
            throw new InvalidOperationException($"{failures.Count}/8 Career numeric routes failed: {string.Join(", ", failures)}");
        Console.WriteLine("PASS 8/8 Career numeric routes (managed MAUI/Core; device paste pending).");

        async Task CheckRoute(bool createExpense, string currency, bool spend)
        {
            await using var runtime = new NativeRewardRuntime(contentRoot);
            await runtime.Coordinator.InitializeAsync();
            await runtime.LoadRunnerAsync();
            var coordinator = runtime.Coordinator;
            int minimum = createExpense ? CharacterCareerCreateExpenseRules.MinimumAmount
                : currency == "karma" ? CharacterCareerManualKarmaRules.MinimumAmount : CharacterCareerManualNuyenRules.MinimumAmount;
            int maximum = createExpense ? CharacterCareerCreateExpenseRules.MaximumAmount
                : currency == "karma" ? CharacterCareerManualKarmaRules.MaximumAmount : CharacterCareerManualNuyenRules.MaximumAmount;
            NativePageBase page;
            string prefix;
            if (createExpense)
            {
                var operation = currency == "karma"
                    ? (spend ? CharacterCareerCreateExpenseOperation.KarmaSpent : CharacterCareerCreateExpenseOperation.KarmaGained)
                    : (spend ? CharacterCareerCreateExpenseOperation.NuyenSpent : CharacterCareerCreateExpenseOperation.NuyenGained);
                page = new CareerCreateExpensePage(coordinator, (await coordinator.PrepareCareerCreateExpenseEditAsync(operation))!);
                prefix = "career-create-expense";
            }
            else
            {
                page = currency == "karma"
                    ? new CareerManualKarmaPage(coordinator, (await coordinator.PrepareCareerManualKarmaEditAsync())!)
                    : new CareerManualNuyenPage(coordinator, (await coordinator.PrepareCareerManualNuyenEditAsync())!);
                prefix = "career-manual-" + currency;
            }
            var navigation = new NavigationPage(new ContentPage());
            await navigation.PushAsync(page, false);
            var window = new Window(navigation);
            using var alerts = new IssuedPageAlerts(page, window, args => args.SetResult(false));
            await alerts.PreflightAsync();
            await ui.BeginAsyncVoid(() => NumericLifecycle(page, "OnAppearing")).WaitAsync(TimeSpan.FromSeconds(15));
            Task? pendingReview = null;
            try
            {
                T Find<T>(string suffix) where T : Element => NumericElements(page).OfType<T>()
                    .Single(element => element.AutomationId == prefix + "-" + suffix);
                var amount = Find<Entry>("amount");
                var action = Find<Button>(createExpense ? "ok" : spend ? "spend" : "gain");
                var before = new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!;
                string oversized = maximum.ToString(CultureInfo.InvariantCulture) + "0";
                Require(amount.MaxLength >= oversized.Length,
                    $"Native MaxLength={amount.MaxLength} would clip {oversized} into {maximum} before validation.");
                foreach (string invalid in new[] { oversized, "10000000000",
                    ((long)maximum + 1).ToString(CultureInfo.InvariantCulture),
                    ((long)minimum - 1).ToString(CultureInfo.InvariantCulture), "-" + oversized, "-1", "1.5", "10000000000x" })
                {
                    amount.Text = invalid;
                    Require(amount.Text == invalid && amount.IsEnabled, "Invalid input was altered or correction was disabled.");
                    var validation = Find<Label>("amount-validation");
                    Require(validation.IsVisible && validation.Text.Contains(minimum.ToString(CultureInfo.InvariantCulture))
                        && validation.Text.Contains(maximum.ToString(CultureInfo.InvariantCulture)),
                        "Invalid amount lacks visible Core-bound guidance.");
                    Require(!action.IsEnabled, "Invalid amount permits the ordinary submit action.");
                    int previousAlerts = alerts.Titles.Count;
                    ((IButtonController)action).SendClicked();
                    await ui.DrainDispatchedAsyncVoidAsync();
                    // Disabled controls suppress clicks. Also invoke the actual
                    // private handler to verify its defensive input validation.
                    await NumericApply(page, createExpense, currency, spend).WaitAsync(TimeSpan.FromSeconds(15));
                    Require(alerts.Titles.Count == previousAlerts + 1, "Handler did not visibly reject the whole invalid amount.");
                    Require(amount.Text == invalid && amount.IsEnabled, "Rejection lost the editable draft.");
                    var unchanged = new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!;
                    Require(unchanged.Document.Content == before.Document.Content
                        && unchanged.ContentRevision == before.ContentRevision && unchanged.SavedRevision == before.SavedRevision,
                        "Invalid input reached persistence.");
                }
                foreach (int boundary in new[] { minimum, maximum })
                {
                    amount.Text = boundary.ToString(CultureInfo.InvariantCulture);
                    // Karma also displays a separate spend-balance warning at
                    // the upper boundary; its gain action still admits it.
                    Require(!createExpense && currency == "karma" ? Find<Button>("gain").IsEnabled
                        : !Find<Label>("amount-validation").IsVisible, "A Core amount boundary was rejected.");
                }
                amount.Text = "5";
                if (currency == "nuyen")
                {
                    Entry percentage = Find<Entry>("percent");
                    Label? hint = createExpense ? Find<Label>("percent-validation") : null;
                    foreach (string invalidRate in new[] { "1000.001", "100.0099", "1000.0000000000000000000000000000001" })
                    {
                        Require(percentage.MaxLength >= invalidRate.Length,
                            "The native percentage editor would silently shorten the pasted rate.");
                        percentage.Text = invalidRate;
                        Require(percentage.Text == invalidRate && (hint is null || hint.IsVisible) && !action.IsEnabled,
                            "An invalid percentage must stay editable and visibly block the transaction.");
                        var current = new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!;
                        Require(current.Document.Content == before.Document.Content && current.SavedRevision == before.SavedRevision
                            && current.ContentRevision == before.ContentRevision, "An invalid percentage mutated the saved entry.");
                    }
                    percentage.Text = "99.25";
                    Require((hint is null || !hint.IsVisible) && action.IsEnabled, "A valid two-place percentage did not restore the action.");
                    percentage.Text = "100.00000";
                    Require((hint is null || !hint.IsVisible) && action.IsEnabled, "Harmless trailing zeros changed the accepted percentage.");
                }
                Require(action.IsEnabled && !Find<Label>("amount-validation").IsVisible,
                    "Correcting the amount did not restore the ordinary action.");
                var balances = XElement.Parse(before.Document.Content);
                int initialKarma = (int)balances.Element("karma")!;
                decimal initialNuyen = (decimal)balances.Element("nuyen")!;
                int delta = spend ? -5 : 5;
                string signed = spend ? "-5" : "+5";
                string expectedChange = Sr5CareerFlowStrings.Format("{0} Karma · {1} Nuyen",
                    currency == "karma" ? signed : "0", currency == "nuyen" ? signed : "0");
                string expectedBalance = Sr5CareerFlowStrings.Format("New balance · {0} Karma · {1} Nuyen",
                    initialKarma + (currency == "karma" ? delta : 0),
                    initialNuyen + (currency == "nuyen" ? delta : 0));
                int previousReviewAlerts = alerts.Titles.Count;
                string actionSuffix = createExpense ? "ok" : spend ? "spend" : "gain";
                pendingReview = BeginCareerExpenseReview(ui, page, prefix, actionSuffix);
                string displayedReview = Find<Label>("review-text").Text ?? string.Empty;
                RequireCareerExpenseReview(page, prefix, displayedReview);
                Require(alerts.Titles.Count == previousReviewAlerts, "An expense review exposed private text in a platform alert.");
                RequireSameRewardDocument(before, new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!);
                Button canceledConfirm = Find<Button>("review-confirm");
                Button canceledCancel = Find<Button>("review-cancel");
                PropagateExpenseClick(canceledCancel);
                await pendingReview;
                pendingReview = null;
                RequireCareerExpenseReviewCleared(page, prefix);
                Require(amount.Text == "5" && amount.IsEnabled, "Cancel lost the corrected editable amount.");
                var afterCancel = new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!;
                RequireSameRewardDocument(before, afterCancel);
                Require(displayedReview.Contains(expectedChange) && displayedReview.Contains(expectedBalance) && action.IsEnabled,
                    $"Expected {expectedChange} and {expectedBalance} in the review. Displayed {displayedReview}; editable={action.IsEnabled}.");
                pendingReview = BeginCareerExpenseReview(ui, page, prefix, actionSuffix);
                RequireCareerExpenseReview(page, prefix, displayedReview);
                PropagateExpenseClick(canceledConfirm);
                PropagateExpenseClick(canceledCancel);
                Require(!pendingReview.IsCompleted, "A canceled review callback completed a different review.");
                RequireCareerExpenseReview(page, prefix, displayedReview);
                RequireSameRewardDocument(before, new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!);
                Button confirmed = Find<Button>("review-confirm");
                PropagateExpenseClick(confirmed);
                PropagateExpenseClick(confirmed);
                await pendingReview;
                pendingReview = null;
                RequireCareerExpenseReviewCleared(page, prefix);
                Require(alerts.Titles.Count == previousReviewAlerts, "Confirm escaped into a native review alert.");
                var saved = new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!;
                var oldXml = XElement.Parse(before.Document.Content);
                var savedXml = XElement.Parse(saved.Document.Content);
                Require(saved.ContentRevision == before.ContentRevision + 1 && saved.SavedRevision == saved.ContentRevision
                    && decimal.Parse(savedXml.Element(currency)!.Value, CultureInfo.InvariantCulture)
                        == decimal.Parse(oldXml.Element(currency)!.Value, CultureInfo.InvariantCulture) + (spend ? -5 : 5)
                    && savedXml.Element("expenses")!.Elements("expense").Count()
                        == oldXml.Element("expenses")!.Elements("expense").Count() + 1,
                    "Corrected ordinary action did not save exactly the intended signed transaction.");
                Require(!action.IsEnabled, "Retained completed page permits another write.");
                ((IButtonController)action).SendClicked();
                await ui.DrainDispatchedAsyncVoidAsync();
                await NumericApply(page, createExpense, currency, spend).WaitAsync(TimeSpan.FromSeconds(15));
                await runtime.Presenter.LoadAsync(runtime.Id, default);
                var reopened = new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!;
                Require(reopened.Document.Content == saved.Document.Content && reopened.ContentRevision == saved.ContentRevision
                    && reopened.SavedRevision == saved.SavedRevision, "Duplicate submit/reopen changed the saved transaction.");
                Console.WriteLine($"PASS {(createExpense ? "create-expense" : "manual")}/{currency}/{(spend ? "spend" : "gain")}: full invalid input retained, visible rejection, correction, one Core save, reopen, duplicate blocked.");
            }
            finally
            {
                NumericLifecycle(page, "OnDisappearing");
                if (pendingReview is not null) await pendingReview;
                await ui.DrainDispatchedAsyncVoidAsync();
            }
        }
    }

    private static void NumericLifecycle(Page page, string method)
        => typeof(NativePageBase).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic,
            binder: null, types: Type.EmptyTypes, modifiers: null)!.Invoke(page, null);

    private static Task NumericApply(Page page, bool createExpense, string currency, bool spend)
    {
        object[] args = createExpense ? [] : currency == "karma"
            ? [spend ? CharacterCareerManualKarmaAction.Spend : CharacterCareerManualKarmaAction.Gain]
            : [spend ? CharacterCareerManualNuyenAction.Spend : CharacterCareerManualNuyenAction.Gain];
        return (Task)page.GetType().GetMethod("ApplyAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, args)!;
    }

    private static IEnumerable<Element> NumericElements(Element element)
    {
        yield return element;
        if (element is Microsoft.Maui.IVisualTreeElement tree)
            foreach (Element child in tree.GetVisualChildren().OfType<Element>())
                foreach (Element descendant in NumericElements(child)) yield return descendant;
    }
}
