using System.Globalization;
using Chummer.Android.Native;
using Chummer.Contracts.Characters;

internal static partial class Program
{
    private const string ComplexFormPrefix = "sr5-career-complex-form-learning-";

    private static RunnerSessionCoordinator ComplexFormCoordinator(bool blockedOnly = false)
    {
        var entries = Enumerable.Range(1, 16).Select(i => new CharacterCareerComplexFormLearningCatalogEntry(
            Guid.Parse($"00000000-0000-0000-0000-{i:000000000000}"),
            i == 15 ? "Blocked source" : i == 16 ? "Unpriced source" : "Shared complex form name",
            i == 14 ? "SpecialBook" : "CoreBook", i == 14 ? "777" : "252",
            i != 15, i == 16 ? null : 5, i >= 15 ? ["unavailable"] : [])).ToArray();
        return new RunnerSessionCoordinator
        {
            ComplexFormCatalog = new(new("owner-a", default, 1, "source", "auxiliary", "runtime",
                "profile", "profile-digest", "catalog-digest", "context-digest"),
                ["CoreBook", "SpecialBook"], blockedOnly ? entries[14..] : entries)
        };
    }

    private static async Task<CareerComplexFormLearningPage> OpenComplexFormAsync(RunnerSessionCoordinator coordinator)
    {
        var page = new CareerComplexFormLearningPage(coordinator, coordinator.Current);
        _ = new NavigationPage(page);
        Lifecycle(page, "OnAppearing");
        await page.AppearanceRead.WaitAsync(TimeSpan.FromSeconds(5));
        LearningFooterIdle(page, ComplexFormPrefix);
        return page;
    }

    private static Button[] ComplexFormRows(CareerComplexFormLearningPage page)
        => Views(page).OfType<Button>().Where(x => x.AutomationId?.StartsWith(
            ComplexFormPrefix + "review-", StringComparison.Ordinal) == true).ToArray();

    private static void ComplexFormSearch(CareerComplexFormLearningPage page, string text)
        => Find<Entry>(page, ComplexFormPrefix + "search").Text = text;

    private static string ComplexFormRowId(CharacterCareerComplexFormLearningCatalogEntry entry)
        => ComplexFormPrefix + "review-" + entry.SourceId.ToString("D");

    private static async Task ComplexFormReturnBeforeAttachmentAsync(string change)
    {
        var coordinator = ComplexFormCoordinator();
        var page = new CareerComplexFormLearningPage(coordinator, coordinator.Current);
        var navigation = new NavigationPage(new ContentPage());
        await navigation.PushAsync(page, animated: false);
        Lifecycle(page, "OnAppearing");
        await page.AppearanceRead.WaitAsync(TimeSpan.FromSeconds(5));
        await ClickAsync(page, ComplexFormRows(page).First(row => row.IsEnabled));
        coordinator.CommitComplexFormBeforeWaiting = true;
        var response = coordinator.PauseLearningResponse();
        var waiting = ClickAsync(page, Button(page, ComplexFormPrefix + "confirm"));
        Equal(1, coordinator.ComplexFormConfirmations.Count, "learning committed before departure");
        Check(!waiting.IsCompleted, "saved result is still in flight");
        Lifecycle(page, "OnDisappearing");
        await page.Navigation.PopAsync();
        await waiting;
        Check(coordinator.LearningWait.IsCancellationRequested, "departure stops the committed learning wait");
        response.SetResult();
        var committed = coordinator.Current;
        coordinator.Current = change switch
        {
            "owner" => committed with { OwnerKey = "owner-b" },
            "workspace" => committed with { Workspace = "workspace-b" },
            _ => committed
        };
        Lifecycle(page, "OnAppearing");
        await page.AppearanceRead.WaitAsync(TimeSpan.FromSeconds(5));
        Equal(1, coordinator.ComplexFormReads.Count, "before-top return defers the pending read");
        await navigation.PushAsync(page, animated: false);
        await page.CompleteInitialNavigationAsync();
        Equal(1, coordinator.ComplexFormReads.Count, "old navigation completion cannot admit a return");
        bool sameActivation = change == "revision";
        if (sameActivation)
            await ClickAsync(page, Button(page, ComplexFormPrefix + "reload"));
        else
        {
            Check(!Views(page).Any(x => x.AutomationId == ComplexFormPrefix + "reload"
                || x.AutomationId == ComplexFormPrefix + "recover" || x.AutomationId == ComplexFormPrefix + "saved"),
                "stale learning cannot offer a dead retry, a foreign recovery or a receipt");
            Equal(Sr5CareerFlowStrings.Text("The runner changed. Close this page and reopen complex form learning from Career."),
                Find<Label>(page, ComplexFormPrefix + "reopen").Text, "explain how to reopen learning");
            var close = Button(page, ComplexFormPrefix + "close");
            await CloseStaleLearningPageAsync(page, navigation, ComplexFormPrefix);
            Lifecycle(page, "OnDisappearing");
            await navigation.PushAsync(page, animated: false);
            Lifecycle(page, "OnAppearing");
            await page.AppearanceRead.WaitAsync(TimeSpan.FromSeconds(5));
            ((IButtonController)close).SendClicked();
            Check(ReferenceEquals(page, navigation.CurrentPage), "a detached Close cannot pop a new appearance");
            Equal(0, coordinator.ComplexFormRecoveries.Count, "switching runners cannot resolve the old journal");
        }
        Equal(sameActivation ? 2 : 1, coordinator.ComplexFormReads.Count,
            "retry only reads within the original activation");
        if (sameActivation)
        {
            Equal(committed, coordinator.ComplexFormReads.Last(), "retry adopts the committed revision before attachment");
            await ClickAsync(page, Button(page, ComplexFormPrefix + "recover"));
            Equal(committed, coordinator.ComplexFormRecoveries.Single(), "pending lookup uses the fresh revision");
            Equal(0, ComplexFormRows(page).Length, "pending learning cannot offer another purchase");
        }
        Equal(1, coordinator.ComplexFormPreviews.Count, "return never previews again");
        Equal(1, coordinator.ComplexFormConfirmations.Count, "return never resubmits committed learning");
    }

    private static async Task ComplexFormReadRetryAsync()
    {
        var coordinator = ComplexFormCoordinator();
        coordinator.ComplexFormReadFailures = 1;
        var page = await OpenComplexFormAsync(coordinator);
        Check(!Views(page).Any(v => v.AutomationId == ComplexFormPrefix + "select"
                || v.AutomationId == ComplexFormPrefix + "variants") && ComplexFormRows(page).Length == 0,
            "failed read offers retry without inactive choices or unrelated restrictions");
        var retry = Button(page, ComplexFormPrefix + "reload");
        await ClickAsync(page, retry);
        Equal(Sr5CareerFlowStrings.Text("Checking complex form learning…"), retry.Text,
            "retry shows localized progress on itself");
        Check(ComplexFormRows(page).Any(row => row.IsEnabled), "retry restores available sources");
        var fresh = await OpenComplexFormAsync(ComplexFormCoordinator());
        Equal(VisibleText(fresh), VisibleText(page), "retry removes obsolete learning instructions");
        Equal(0, coordinator.ComplexFormPreviews.Count + coordinator.ComplexFormConfirmations.Count,
            "retry must only read sources");

        Find<DatePicker>(page, ComplexFormPrefix + "expense-date").Date = null;
        await ClickAsync(page, ComplexFormRows(page).First(row => row.IsEnabled));
        var dateWarning = Sr5CareerFlowStrings.Text("Choose an expense date.");
        Check(VisibleText(page).Contains(dateWarning), "missing date shows validation without previewing");
        var correctedDate = DateTime.Today.AddDays(-1);
        Find<DatePicker>(page, ComplexFormPrefix + "expense-date").Date = correctedDate;
        await ClickAsync(page, Button(page, ComplexFormPrefix + "reload"));
        Check(!VisibleText(page).Contains(dateWarning), "explicit reload removes the obsolete date warning");
        Equal<DateTime?>(correctedDate, Find<DatePicker>(page, ComplexFormPrefix + "expense-date").Date,
            "reload preserves the corrected expense date");
        Check(ComplexFormRows(page).Any(row => row.IsEnabled), "reload keeps available choices usable");
        Equal(0, coordinator.ComplexFormPreviews.Count + coordinator.ComplexFormConfirmations.Count,
            "date validation and reload do not submit learning");
    }

    private static async Task ComplexFormChooserAsync()
    {
        var blockedPage = await OpenComplexFormAsync(ComplexFormCoordinator(blockedOnly: true));
        Check(!Find<Switch>(blockedPage, ComplexFormPrefix + "available").IsToggled
            && ComplexFormRows(blockedPage) is { Length: 2 } unavailable && unavailable.All(row => !row.IsEnabled),
            "a runner with no learnable forms sees blocked choices and their reasons");

        var coordinator = ComplexFormCoordinator();
        var page = await OpenComplexFormAsync(coordinator);
        var availability = Find<Switch>(page, ComplexFormPrefix + "available");
        Check(availability.IsToggled && !Views(page).Any(v => v.AutomationId == ComplexFormPrefix + "variants"),
            "learning opens with available forms and no unrelated restrictions");
        await ClickAsync(page, Button(page, ComplexFormPrefix + "next"));
        Equal(2, ComplexFormRows(page).Length, "the initial list omits blocked and unpriced forms");
        availability.IsToggled = false;
        var first = ComplexFormRows(page);
        Equal(12, first.Length, "first page has twelve source rows");
        Check(!Button(page, ComplexFormPrefix + "previous").IsEnabled, "first page cannot go back");
        await ClickAsync(page, Button(page, ComplexFormPrefix + "next"));
        var second = ComplexFormRows(page);
        Equal(4, second.Length, "last page contains the remaining sources");
        Equal(16, first.Concat(second).Select(x => x.AutomationId).Distinct().Count(),
            "same-name sources keep distinct identities across pages");
        Check(!Button(page, ComplexFormPrefix + "next").IsEnabled, "last page cannot advance");
        await ClickAsync(page, first[0]);
        Equal(0, coordinator.ComplexFormPreviews.Count, "row from the previous result page cannot preview");
        var detachedSecond = second.First(x => x.IsEnabled);
        await ClickAsync(page, Button(page, ComplexFormPrefix + "previous"));
        Check(first.Select(x => x.AutomationId).SequenceEqual(ComplexFormRows(page).Select(x => x.AutomationId)),
            "previous returns to the same source identities");
        await ClickAsync(page, detachedSecond);
        Equal(0, coordinator.ComplexFormPreviews.Count, "row from the next result page cannot preview");

        var detached = ComplexFormRows(page).First(x => x.IsEnabled);
        ComplexFormSearch(page, "no matching complex form");
        Equal(0, ComplexFormRows(page).Length, "name filter updates live");
        await ClickAsync(page, detached);
        Equal(0, coordinator.ComplexFormPreviews.Count, "detached row cannot preview after filtering");
        var special = coordinator.ComplexFormCatalog.Entries[13];
        foreach (string query in new[] { "  specialbook  ", "777" })
        {
            ComplexFormSearch(page, query);
            Equal(ComplexFormRowId(special), ComplexFormRows(page).Single().AutomationId,
                "book and page search preserve source identity, ignoring case and surrounding spaces");
        }
        Check(VisibleText(page).Contains(special.Book) && VisibleText(page).Contains(special.Page),
            "picker shows source book and page");
        foreach (string name in new[] { "Blocked source", "Unpriced source" })
        {
            ComplexFormSearch(page, name);
            var blocked = ComplexFormRows(page).Single();
            Check(!blocked.IsEnabled, "unavailable and unpriced rows are disabled");
            await ClickAsync(page, blocked);
            Equal(0, coordinator.ComplexFormPreviews.Count, "blocked row never previews");
        }
        Find<Switch>(page, ComplexFormPrefix + "available").IsToggled = true;
        Equal(0, ComplexFormRows(page).Length, "availability filter hides unpriced rows");
        ComplexFormSearch(page, "Blocked source");
        Equal(0, ComplexFormRows(page).Length, "availability filter hides unavailable rows");
        ComplexFormSearch(page, "Shared complex form name");
        Equal(12, ComplexFormRows(page).Length, "name search finds the first twelve matching sources");
        await ClickAsync(page, Button(page, ComplexFormPrefix + "next"));
        Equal(2, ComplexFormRows(page).Length, "all fourteen eligible identities remain reachable");
        var detachedAvailable = ComplexFormRows(page).First(x => x.IsEnabled);
        Find<Switch>(page, ComplexFormPrefix + "available").IsToggled = false;
        Equal(12, ComplexFormRows(page).Length, "changing availability resets paging");
        await ClickAsync(page, detachedAvailable);
        Equal(0, coordinator.ComplexFormPreviews.Count, "row detached by availability filtering cannot preview");
        await ClickAsync(page, Button(page, ComplexFormPrefix + "next"));
        Equal(2, ComplexFormRows(page).Length, "matching sources remain reachable after changing availability");
        ComplexFormSearch(page, "Shared complex form");
        Equal(12, ComplexFormRows(page).Length, "changing search resets paging");
        Equal(0, coordinator.ComplexFormPreviews.Count, "picker navigation and filtering never submit learning");
        Equal(0, coordinator.ComplexFormConfirmations.Count, "picker cannot confirm learning");
        await LearningActionProgressAsync(page, ComplexFormPrefix, ComplexFormRows(page).First(), coordinator,
            "Checking complex form learning…", () => coordinator.ComplexFormPreviews.Count + coordinator.ComplexFormConfirmations.Count);
    }

    private static async Task ComplexFormReviewAsync()
    {
        var coordinator = ComplexFormCoordinator();
        var page = await OpenComplexFormAsync(coordinator);
        var selected = coordinator.ComplexFormCatalog.Entries[13];
        const string search = "  SHARED complex FORM name  ";
        ComplexFormSearch(page, search);
        Find<Switch>(page, ComplexFormPrefix + "available").IsToggled = true;
        await ClickAsync(page, Button(page, ComplexFormPrefix + "next"));
        var secondPageIds = ComplexFormRows(page).Select(x => x.AutomationId).ToArray();
        var date = new DateTime(2042, 3, 17);
        Find<DatePicker>(page, ComplexFormPrefix + "expense-date").Date = date;
        var selectedRow = Button(page, ComplexFormRowId(selected));
        await ClickAsync(page, selectedRow);
        Equal(Sr5CareerFlowStrings.Text("Checking eligibility and Karma cost…"), selectedRow.Text,
            "review shows localized progress on the tapped row");
        Check(!selectedRow.IsEnabled, "submitted row remains disabled");
        LearningFooterIdle(page, ComplexFormPrefix);
        var capture = coordinator.ComplexFormPreviews.Single();
        Check(ReferenceEquals(selected, capture.Selection), "preview receives exact catalog entry");
        Check(ReferenceEquals(coordinator.ComplexFormCatalog, capture.Screen.Catalog), "preview retains catalog");
        Equal(date, capture.Date, "preview receives chosen nondefault local date");
        var canceled = coordinator.LastComplexFormReview!;
        Equal(selected.SourceId, canceled.Preview.Command.Request.SourceId, "review binds selected source");
        Equal(date, canceled.Preview.Command.Request.ExpenseDateLocal, "review binds expense date");
        Check(Find<Label>(page, ComplexFormPrefix + "review-date").Text!.Contains(
            date.ToString("d", CultureInfo.CurrentCulture)), "review visibly shows chosen expense date");
        var sourceText = Find<Label>(page, ComplexFormPrefix + "review-source").Text!;
        Check(sourceText.Contains(selected.Book) && sourceText.Contains(selected.Page), "review shows book and page");
        Equal(0, coordinator.ComplexFormConfirmations.Count, "review requires an explicit confirmation");
        var canceledConfirm = Button(page, ComplexFormPrefix + "confirm");
        var cancel = Button(page, ComplexFormPrefix + "cancel-review");
        await ClickAsync(page, cancel);
        Check(ReferenceEquals(canceled, coordinator.ComplexFormCancellations.Single()),
            "cancel dispatches exact review");
        Equal(0, coordinator.ComplexFormConfirmations.Count, "cancel does not confirm");
        Equal(search, Find<Entry>(page, ComplexFormPrefix + "search").Text!, "cancel preserves entered search");
        Check(Find<Switch>(page, ComplexFormPrefix + "available").IsToggled, "cancel preserves availability filter");
        Equal<DateTime?>(date, Find<DatePicker>(page, ComplexFormPrefix + "expense-date").Date,
            "cancel preserves expense date without reentering it");
        Check(secondPageIds.SequenceEqual(ComplexFormRows(page).Select(x => x.AutomationId)),
            "cancel preserves result page and source identities");
        await ClickAsync(page, selectedRow);
        await ClickAsync(page, canceledConfirm);
        await ClickAsync(page, cancel);
        Equal(1, coordinator.ComplexFormPreviews.Count, "detached chooser row cannot start another preview");
        Equal(0, coordinator.ComplexFormConfirmations.Count, "canceled review cannot confirm");
        Equal(1, coordinator.ComplexFormCancellations.Count, "detached cancel cannot cancel again");

        await ClickAsync(page, Button(page, ComplexFormRowId(selected)));
        var confirmed = coordinator.LastComplexFormReview!;
        Check(!ReferenceEquals(canceled, confirmed), "re-review creates a fresh review");
        Check(canceled.Preview.Command.Request.OperationId != confirmed.Preview.Command.Request.OperationId,
            "re-review creates a new operation");
        Check(ReferenceEquals(selected, coordinator.ComplexFormPreviews[1].Selection),
            "re-review preserves exact source identity");
        Equal(date, coordinator.ComplexFormPreviews[1].Date, "re-review uses the retained expense date");
        await ClickAsync(page, canceledConfirm);
        Equal(0, coordinator.ComplexFormConfirmations.Count, "old confirmation cannot dispatch the fresh review");
        await CheckLearningConfirmationAsync(page, ComplexFormPrefix, coordinator, () => coordinator.ComplexFormConfirmations.Count);
        Check(ReferenceEquals(confirmed, coordinator.ComplexFormConfirmations.Single()),
            "confirmation dispatches exactly the current review once");
        Equal(selected.SourceId, confirmed.Preview.Command.Request.SourceId, "confirm preserves source identity");
        Equal(date, confirmed.Preview.Command.Request.ExpenseDateLocal, "confirm preserves expense date");
        Equal(1, coordinator.ComplexFormCancellations.Count, "confirmation does not cancel the fresh review");
        Equal(2, coordinator.ComplexFormPreviews.Count, "only the two explicit selections preview");
    }
}
