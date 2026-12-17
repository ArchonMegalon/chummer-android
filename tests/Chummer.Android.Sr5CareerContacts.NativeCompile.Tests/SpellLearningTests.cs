using System.Globalization;
using Chummer.Android.Native;
using Chummer.Contracts.Characters;

internal static partial class Program
{
    private const string SpellPrefix = "sr5-career-spell-learning-";

    private static RunnerSessionCoordinator SpellCoordinator()
    {
        var entries = Enumerable.Range(1, 15).Select(i => new CharacterCareerSpellLearningCatalogEntry(
            Guid.Parse($"00000000-0000-0000-0000-{i:000000000000}"),
            i == 15 ? "Blocked source" : "Shared spell name", CharacterCareerSpellLearningKind.Spell,
            i == 14 ? "Detection" : "Combat", i == 14 ? "SpecialBook" : "CoreBook",
            i == 14 ? "777" : "283", i != 15, i == 15 ? null : 5,
            i == 15 ? ["unavailable"] : [],
            [new(CharacterCareerSpellLearningOptionKind.Ordinary, i != 15, [])])).ToArray();
        return new RunnerSessionCoordinator
        {
            SpellCatalog = new(new("owner-a", default, 1, "source", "auxiliary", "runtime",
                "profile", "profile-digest", "catalog-digest", "context-digest"),
                ["CoreBook", "SpecialBook"], ["Combat", "Detection"], entries)
        };
    }

    private static async Task<CareerSpellLearningPage> OpenSpellAsync(RunnerSessionCoordinator coordinator)
    {
        var page = new CareerSpellLearningPage(coordinator, coordinator.Current);
        _ = new NavigationPage(page);
        Lifecycle(page, "OnAppearing");
        await page.AppearanceRead.WaitAsync(TimeSpan.FromSeconds(5));
        return page;
    }

    private static Button[] SpellRows(CareerSpellLearningPage page)
        => Views(page).OfType<Button>().Where(x => x.AutomationId?.StartsWith(
            SpellPrefix + "review-", StringComparison.Ordinal) == true).ToArray();

    private static void SpellSearch(CareerSpellLearningPage page, string text)
        => Find<Entry>(page, SpellPrefix + "search").Text = text;

    private static string SpellRowId(CharacterCareerSpellLearningCatalogEntry entry)
        => SpellPrefix + "review-" + entry.SourceId.ToString("D");

    private static async Task SpellReadRetryAsync()
    {
        var coordinator = SpellCoordinator();
        coordinator.SpellReadFailures = 1;
        var page = await OpenSpellAsync(coordinator);
        Check(!Button(page, SpellPrefix + "select").IsEnabled, "failed read disables the chooser");
        var retry = Button(page, SpellPrefix + "reload");
        await ClickAsync(page, retry);
        Check(SpellRows(page).Any(row => row.IsEnabled), "retry restores available sources");
        var fresh = await OpenSpellAsync(SpellCoordinator());
        Equal(VisibleText(fresh), VisibleText(page), "retry removes obsolete learning instructions");
        Equal(0, coordinator.SpellPreviews.Count + coordinator.SpellConfirmations.Count,
            "retry must only read sources");
    }

    private static async Task SpellChooserAsync()
    {
        var coordinator = SpellCoordinator();
        var page = await OpenSpellAsync(coordinator);
        Find<Switch>(page, SpellPrefix + "available").IsToggled = false;
        var first = SpellRows(page);
        Equal(12, first.Length, "first page has twelve source rows");
        Check(!Button(page, SpellPrefix + "previous").IsEnabled, "first page cannot go back");
        await ClickAsync(page, Button(page, SpellPrefix + "next"));
        var second = SpellRows(page);
        Equal(3, second.Length, "last page contains the remaining sources");
        Equal(15, first.Concat(second).Select(x => x.AutomationId).Distinct().Count(),
            "same-name sources keep distinct identities across pages");
        Check(!Button(page, SpellPrefix + "next").IsEnabled, "last page cannot advance");
        await ClickAsync(page, Button(page, SpellPrefix + "previous"));
        Check(first.Select(x => x.AutomationId).SequenceEqual(SpellRows(page).Select(x => x.AutomationId)),
            "previous returns to the same source identities");

        var detached = SpellRows(page).First(x => x.IsEnabled);
        SpellSearch(page, "no matching spell");
        Equal(0, SpellRows(page).Length, "name filter updates live");
        await ClickAsync(page, detached);
        Equal(0, coordinator.SpellPreviews.Count, "detached row cannot preview after filtering");
        var special = coordinator.SpellCatalog.Entries[13];
        foreach (string query in new[] { "SpecialBook", "Detection", "777" })
        {
            SpellSearch(page, query);
            Equal(SpellRowId(special), SpellRows(page).Single().AutomationId,
                "book, category and page filters preserve source identity");
        }
        Check(VisibleText(page).Contains("SpecialBook") && VisibleText(page).Contains("777"),
            "picker shows source book and page");
        SpellSearch(page, "Blocked source");
        var blocked = SpellRows(page).Single();
        Check(!blocked.IsEnabled, "unavailable row is disabled");
        await ClickAsync(page, blocked);
        Equal(0, coordinator.SpellPreviews.Count, "blocked row never previews");
        Find<Switch>(page, SpellPrefix + "available").IsToggled = true;
        Equal(0, SpellRows(page).Length, "availability filter hides blocked rows");
        SpellSearch(page, "Shared spell name");
        Equal(12, SpellRows(page).Length, "changing filter resets paging");
        await ClickAsync(page, Button(page, SpellPrefix + "next"));
        Equal(2, SpellRows(page).Length, "availability filter retains all fourteen eligible identities");
    }

    private static async Task SpellReviewAsync()
    {
        var coordinator = SpellCoordinator();
        var page = await OpenSpellAsync(coordinator);
        var selected = coordinator.SpellCatalog.Entries[13];
        SpellSearch(page, "SpecialBook");
        var date = new DateTime(2042, 3, 17);
        Find<DatePicker>(page, SpellPrefix + "expense-date").Date = date;
        await ClickAsync(page, Button(page, SpellRowId(selected)));
        var capture = coordinator.SpellPreviews.Single();
        Check(ReferenceEquals(selected, capture.Selection), "preview receives exact catalog entry");
        Check(ReferenceEquals(coordinator.SpellCatalog, capture.Screen.Catalog), "preview retains catalog");
        Equal(date, capture.Date, "preview receives chosen nondefault local date");
        var canceled = coordinator.LastSpellReview!;
        Equal(selected.SourceId, canceled.Preview.Command.Request.SourceId, "review binds selected source");
        Equal(date, canceled.Preview.Command.Request.ExpenseDateLocal, "review binds expense date");
        Check(Find<Label>(page, SpellPrefix + "review-date").Text!.Contains(
            date.ToString("d", CultureInfo.CurrentCulture)), "review visibly shows chosen expense date");
        Check(VisibleText(page).Contains(selected.Book) && VisibleText(page).Contains(selected.Page),
            "review shows book and page");
        await ClickAsync(page, Button(page, SpellPrefix + "cancel-review"));
        Check(ReferenceEquals(canceled, coordinator.SpellCancellations.Single()),
            "cancel dispatches exact review");
        Equal(0, coordinator.SpellConfirmations.Count, "cancel does not confirm");
        SpellSearch(page, "SpecialBook");
        Find<DatePicker>(page, SpellPrefix + "expense-date").Date = date;
        await ClickAsync(page, Button(page, SpellRowId(selected)));
        var confirmed = coordinator.LastSpellReview!;
        Check(!ReferenceEquals(canceled, confirmed), "new selection creates a fresh review");
        await ClickAsync(page, Button(page, SpellPrefix + "confirm"));
        Check(ReferenceEquals(confirmed, coordinator.SpellConfirmations.Single()),
            "confirm dispatches exact current review");
        Equal(selected.SourceId, confirmed.Preview.Command.Request.SourceId, "confirm preserves source identity");
        Equal(date, confirmed.Preview.Command.Request.ExpenseDateLocal, "confirm preserves expense date");
        Equal(1, coordinator.SpellCancellations.Count, "confirmation does not cancel the fresh review");
        Equal(2, coordinator.SpellPreviews.Count, "only the two explicit selections preview");
    }
}
