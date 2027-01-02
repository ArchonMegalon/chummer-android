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
        await page.CompleteInitialNavigationAsync();
        LearningFooterIdle(page, SpellPrefix);
        return page;
    }

    private static TaskCompletionSource<CareerSpellLearningScreen?> HoldSpellRead(RunnerSessionCoordinator coordinator)
    {
        var response = new TaskCompletionSource<CareerSpellLearningScreen?>(TaskCreationOptions.RunContinuationsAsynchronously);
        coordinator.SpellReadResponses.Enqueue(response.Task);
        return response;
    }

    private static async Task SpellNavigationAsync(bool beforeTop, bool held)
    {
        var coordinator = SpellCoordinator();
        var response = held ? HoldSpellRead(coordinator) : null;
        var page = new CareerSpellLearningPage(coordinator, coordinator.Current);
        var navigation = new NavigationPage(new ContentPage());
        if (!beforeTop) await navigation.PushAsync(page, animated: false);
        Lifecycle(page, "OnAppearing");
        var appearance = page.AppearanceRead;
        if (beforeTop)
        {
            await appearance.WaitAsync(TimeSpan.FromSeconds(5));
            Equal(0, coordinator.SpellReads.Count, "before-top appearance defers the catalog read");
            await navigation.PushAsync(page, animated: false);
        }
        var originalRow = SpellRows(page).FirstOrDefault();
        var completion = page.CompleteInitialNavigationAsync();
        var progress = Find<Label>(page, SpellPrefix + "progress");
        var duplicate = page.CompleteInitialNavigationAsync();
        Check(ReferenceEquals(completion, duplicate), "overlapping navigation callbacks share completion");
        Equal(1, coordinator.SpellReads.Count, "both navigation orders read the catalog once");
        if (response is not null)
        {
            Check(!completion.IsCompleted && progress.IsVisible, "held catalog keeps visible progress");
            Check(ReferenceEquals(progress, Find<Label>(page, SpellPrefix + "progress")), "duplicate callback preserves loading controls");
            response.SetResult(new(coordinator.Current, null, coordinator.SpellCatalog));
        }
        await Task.WhenAll(appearance, completion, duplicate).WaitAsync(TimeSpan.FromSeconds(5));
        if (originalRow is not null)
            Check(ReferenceEquals(originalRow, SpellRows(page).First()), "ordinary navigation must not rerender ready controls");
        var row = SpellRows(page).First(x => x.IsEnabled);
        await page.CompleteInitialNavigationAsync();
        Check(ReferenceEquals(row, SpellRows(page).First(x => x.IsEnabled)), "late completion preserves current gestures");
        Equal(1, coordinator.SpellReads.Count, "completion never rereads a ready catalog");
        LearningFooterIdle(page, SpellPrefix);
        Equal(0, coordinator.SpellPreviews.Count + coordinator.SpellConfirmations.Count, "navigation never purchases learning");
    }

    private static async Task SpellNavigationDuringPreviewAsync()
    {
        var coordinator = SpellCoordinator();
        var page = new CareerSpellLearningPage(coordinator, coordinator.Current);
        _ = new NavigationPage(page);
        Lifecycle(page, "OnAppearing");
        await page.AppearanceRead.WaitAsync(TimeSpan.FromSeconds(5));
        var row = SpellRows(page).First(x => x.IsEnabled);
        var response = coordinator.PauseLearningResponse();
        var preview = ClickAsync(page, row);
        await page.CompleteInitialNavigationAsync();
        await page.CompleteInitialNavigationAsync();
        Check(!preview.IsCompleted && ReferenceEquals(row, SpellRows(page).First(x => x.AutomationId == row.AutomationId)),
            "normal navigation completion cannot replace an active preview gesture");
        response.SetResult();
        await preview;
        Equal(1, coordinator.SpellReads.Count, "navigation during preview cannot reload the catalog");
        Equal(1, coordinator.SpellPreviews.Count, "the active gesture completes exactly one review");
        await CheckLearningConfirmationAsync(page, SpellPrefix, coordinator, () => coordinator.SpellConfirmations.Count);
        Equal(1, coordinator.SpellConfirmations.Count, "navigation cannot reissue a purchase");
    }

    private static async Task SpellInitialCancellationAsync(bool beforeTop)
    {
        var coordinator = SpellCoordinator();
        var response = HoldSpellRead(coordinator);
        var page = new CareerSpellLearningPage(coordinator, coordinator.Current);
        var navigation = new NavigationPage(new ContentPage());
        if (!beforeTop) await navigation.PushAsync(page, animated: false);
        Lifecycle(page, "OnAppearing");
        if (beforeTop) await navigation.PushAsync(page, animated: false);
        var completion = page.CompleteInitialNavigationAsync();
        var stop = Button(page, SpellPrefix + "stop");
        ((IButtonController)stop).SendClicked();
        Check(coordinator.SpellReadTokens.Single().IsCancellationRequested, "initial Stop waiting cancels the catalog read");
        Check(!completion.IsCompleted, "uncooperative response is still held");
        Equal(Sr5CareerFlowStrings.Text("Stopping. Any submitted learning still needs its result checked."),
            Find<Label>(page, SpellPrefix + "progress").Text, "cancellation immediately displays localized feedback");
        Check(!stop.IsVisible && !stop.IsEnabled, "Stop waiting becomes inactive immediately");
        response.SetResult(new(coordinator.Current, null, coordinator.SpellCatalog));
        await Task.WhenAll(page.AppearanceRead, completion).WaitAsync(TimeSpan.FromSeconds(5));
        Equal(0, SpellRows(page).Length, "a late canceled catalog cannot appear successful");
        Check(VisibleText(page).Contains(Sr5CareerFlowStrings.Text("Stopped waiting. Check any pending learning result before trying again.")),
            "canceled read retains its localized notice");
        Check(Button(page, SpellPrefix + "reload").IsEnabled, "canceled initial read offers Retry");
        Equal(1, coordinator.SpellReads.Count, "cancellation cannot automatically repeat the read");
        await ClickAsync(page, Button(page, SpellPrefix + "reload"));
        Equal(2, coordinator.SpellReads.Count, "explicit Retry issues one fresh read");
        Check(SpellRows(page).Any(x => x.IsEnabled), "explicit Retry restores the chooser");
        Check(!VisibleText(page).Contains(Sr5CareerFlowStrings.Text("Stopped waiting. Check any pending learning result before trying again.")),
            "a successful Retry leaves no stale cancellation message");
        Equal(0, coordinator.SpellPreviews.Count + coordinator.SpellConfirmations.Count, "initial cancellation and Retry never purchase learning");
    }

    private static async Task SpellDepartureAsync(bool reenter, bool failure)
    {
        var coordinator = SpellCoordinator();
        var oldEntry = coordinator.Current;
        var oldResponse = HoldSpellRead(coordinator);
        var page = new CareerSpellLearningPage(coordinator, oldEntry);
        var navigation = new NavigationPage(new ContentPage());
        Lifecycle(page, "OnAppearing");
        await navigation.PushAsync(page, animated: false);
        var oldCompletion = page.CompleteInitialNavigationAsync();
        var oldStop = Button(page, SpellPrefix + "stop");
        Lifecycle(page, "OnDisappearing");
        Check(coordinator.SpellReadTokens.Single().IsCancellationRequested, "departure cancels the initial read");
        TaskCompletionSource<CareerSpellLearningScreen?>? currentResponse = null;
        if (reenter)
        {
            coordinator.Current = oldEntry with { Revision = oldEntry.Revision + 1 };
            currentResponse = HoldSpellRead(coordinator);
            Lifecycle(page, "OnAppearing");
            Equal(coordinator.Current, coordinator.SpellReads.Last(), "real reappearance reads the fresh revision of the same identity");
        }
        var currentProgress = Find<Label>(page, SpellPrefix + "progress");
        await page.CompleteInitialNavigationAsync();
        if (failure) oldResponse.SetException(new IOException("Late old catalog failure"));
        else oldResponse.SetResult(new(oldEntry, null, coordinator.SpellCatalog));
        await oldCompletion.WaitAsync(TimeSpan.FromSeconds(5));
        Check(ReferenceEquals(currentProgress, Find<Label>(page, SpellPrefix + "progress")), "stale completion cannot replace current controls");
        ((IButtonController)oldStop).SendClicked();
        if (currentResponse is not null)
        {
            Check(!page.AppearanceRead.IsCompleted && !coordinator.SpellReadTokens.Last().IsCancellationRequested,
                "old response and Stop waiting cannot finish or cancel the new appearance");
            currentResponse.SetResult(new(coordinator.Current, null, coordinator.SpellCatalog));
            await page.AppearanceRead.WaitAsync(TimeSpan.FromSeconds(5));
            Check(SpellRows(page).Any(x => x.IsEnabled), "fresh reappearance supplies its own chooser");
        }
        else Equal(0, SpellRows(page).Length, "departed page cannot accept a late catalog");
        Equal(reenter ? 2 : 1, coordinator.SpellReads.Count, "only real appearances read the catalog");
        Equal(0, coordinator.SpellPreviews.Count + coordinator.SpellConfirmations.Count, "departure and return never purchase learning");
    }

    private static async Task SpellIdentityChangeAsync(string change)
    {
        var coordinator = SpellCoordinator();
        var entry = coordinator.Current;
        var response = HoldSpellRead(coordinator);
        var page = new CareerSpellLearningPage(coordinator, entry);
        var navigation = new NavigationPage(new ContentPage());
        await navigation.PushAsync(page, animated: false);
        Lifecycle(page, "OnAppearing");
        coordinator.Current = change switch
        {
            "owner" => entry with { OwnerKey = "owner-b" },
            "workspace" => entry with { Workspace = "workspace-b" },
            _ => entry with { Revision = entry.Revision + 1 }
        };
        response.SetResult(new(entry, null, coordinator.SpellCatalog));
        await page.AppearanceRead.WaitAsync(TimeSpan.FromSeconds(5));
        await page.CompleteInitialNavigationAsync();
        Equal(0, SpellRows(page).Length, "changed binding rejects the old catalog");
        Equal(1, coordinator.SpellReads.Count, "navigation callback cannot adopt a changed revision or identity");
        Check(!Views(page).Any(x => x.AutomationId == SpellPrefix + "reload"),
            "a stale entry must not offer a Retry that cannot read");
        Equal(Sr5CareerFlowStrings.Text("The runner changed. Close this page and reopen spell learning from Career."),
            Find<Label>(page, SpellPrefix + "reopen").Text,
            "stale entry explains where to reopen learning");
        var close = Button(page, SpellPrefix + "close");
        await CloseStaleLearningPageAsync(page, navigation, SpellPrefix);
        Lifecycle(page, "OnDisappearing");
        await navigation.PushAsync(page, animated: false);
        Lifecycle(page, "OnAppearing");
        await page.AppearanceRead.WaitAsync(TimeSpan.FromSeconds(5));
        Equal(change == "revision" ? 2 : 1, coordinator.SpellReads.Count, "reappearance only rereads within the same identity");
        Equal(change == "revision", SpellRows(page).Any(x => x.IsEnabled), "only the original owner and workspace can reopen learning");
        ((IButtonController)close).SendClicked();
        Check(ReferenceEquals(navigation.CurrentPage, page), "a detached Close cannot pop the new appearance");
        Equal(0, coordinator.SpellPreviews.Count + coordinator.SpellConfirmations.Count, "identity changes never purchase learning");
        if (change == "revision")
            foreach (bool reviewed in new[] { false, true }) await SpellStaleRevisionAsync(reviewed);
    }

    private static async Task SpellStaleRevisionAsync(bool reviewed)
    {
        var coordinator = SpellCoordinator();
        var entry = coordinator.Current;
        var page = new CareerSpellLearningPage(coordinator, entry);
        var navigation = new NavigationPage(new ContentPage());
        await navigation.PushAsync(page, animated: false);
        Lifecycle(page, "OnAppearing");
        await page.AppearanceRead.WaitAsync(TimeSpan.FromSeconds(5));
        await page.CompleteInitialNavigationAsync();
        var row = SpellRows(page).First(x => x.IsEnabled);
        var reload = Button(page, SpellPrefix + "reload");
        Button? confirm = null;
        if (reviewed)
        {
            await ClickAsync(page, row);
            confirm = Button(page, SpellPrefix + "confirm");
        }
        var review = coordinator.LastSpellReview;
        int reads = coordinator.SpellReads.Count;
        // Only the revision advances: owner, workspace and activation stay fixed.
        coordinator.Current = entry with { Revision = entry.Revision + 1 };
        page.NotifyCoordinatorChanged();
        Equal(0, SpellRows(page).Length, "revision refresh clears the old chooser");
        Check(!Views(page).Any(x => x.AutomationId == SpellPrefix + "reload"
            || x.AutomationId == SpellPrefix + "confirm" || x.AutomationId == SpellPrefix + "saved"),
            "stale refresh offers neither dead Retry nor an old confirmation or saved receipt");
        Check(Find<Label>(page, SpellPrefix + "reopen").IsVisible, "revision refresh shows reopen guidance");
        LearningFooterIdle(page, SpellPrefix);
        if (reviewed)
            Check(ReferenceEquals(review, coordinator.SpellCancellations.Single()), "stale refresh cancels the exact old review");
        await ClickAsync(page, reload);
        await ClickAsync(page, row);
        if (confirm is not null) await ClickAsync(page, confirm);
        await page.CompleteInitialNavigationAsync();
        Equal(reads, coordinator.SpellReads.Count, "refresh and detached callbacks cannot adopt the later revision");
        Equal(reviewed ? 1 : 0, coordinator.SpellPreviews.Count, "stale controls cannot create a new review");
        Equal(0, coordinator.SpellConfirmations.Count, "stale controls cannot submit learning");

        var close = Button(page, SpellPrefix + "close");
        await CloseStaleLearningPageAsync(page, navigation, SpellPrefix);
        Lifecycle(page, "OnDisappearing");
        await navigation.PushAsync(page, animated: false);
        Lifecycle(page, "OnAppearing");
        await page.AppearanceRead.WaitAsync(TimeSpan.FromSeconds(5));
        Equal(reads + 1, coordinator.SpellReads.Count, "fresh appearance reads the later revision once");
        Equal(coordinator.Current, coordinator.SpellReads.Last(), "fresh appearance retains the original identity at N+1");
        Check(SpellRows(page).Any(x => x.IsEnabled), "fresh appearance restores the chooser");
        Check(!Views(page).Any(x => x.AutomationId == SpellPrefix + "reopen"
            || x.AutomationId == SpellPrefix + "confirm" || x.AutomationId == SpellPrefix + "saved"),
            "reappearance discards stale guidance, review and receipt");
        ((IButtonController)close).SendClicked();
        if (confirm is not null) await ClickAsync(page, confirm);
        Check(ReferenceEquals(navigation.CurrentPage, page), "old Close cannot leave the fresh appearance");
        Equal(0, coordinator.SpellConfirmations.Count, "reappearance never reuses the old review");
    }

    private static async Task CloseStaleLearningPageAsync(NativePageBase page, NavigationPage navigation, string prefix)
    {
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void ObserveClose()
        {
            if (!ReferenceEquals(navigation.CurrentPage, page)
                && !navigation.Navigation.NavigationStack.Contains(page)) closed.TrySetResult();
        }
        void OnCurrentPageChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
        {
            if (args.PropertyName == nameof(NavigationPage.CurrentPage)) ObserveClose();
        }
        navigation.PropertyChanged += OnCurrentPageChanged;
        try
        {
            var close = Button(page, prefix + "close");
            Check(close.IsEnabled, "Close remains enabled for a stale entry");
            ((IButtonController)close).SendClicked();
            ObserveClose();
            await closed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally { navigation.PropertyChanged -= OnCurrentPageChanged; }
        Check(!navigation.Navigation.NavigationStack.Contains(page), "Close returns from the stale learning page");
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
        Check(!Views(page).Any(x => x.AutomationId == SpellPrefix + "reopen"),
            "a transient read failure does not require reopening the page");
        var retry = Button(page, SpellPrefix + "reload");
        await ClickAsync(page, retry);
        Equal(2, coordinator.SpellReads.Count, "transient Retry performs one new read of the current entry");
        Equal(Sr5CareerFlowStrings.Text("Checking spell learning…"), retry.Text, "retry shows localized progress on itself");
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
        await LearningActionProgressAsync(page, SpellPrefix, SpellRows(page).First(), coordinator,
            "Checking spell learning…", () => coordinator.SpellPreviews.Count + coordinator.SpellConfirmations.Count);
    }

    private static Task SpellReviewAsync() => OnContactsUiThreadAsync(SpellReviewOnUiThreadAsync);

    private static async Task SpellReviewOnUiThreadAsync()
    {
        var coordinator = SpellCoordinator();
        var page = await OpenSpellAsync(coordinator);
        var selected = coordinator.SpellCatalog.Entries[13];
        var search = Find<Entry>(page, SpellPrefix + "search");
        var available = Find<Switch>(page, SpellPrefix + "available");
        var expenseDate = Find<DatePicker>(page, SpellPrefix + "expense-date");
        search.Text = "Shared spell name";
        available.IsToggled = true;
        await ClickAsync(page, Button(page, SpellPrefix + "next"));
        var date = new DateTime(2042, 3, 17);
        expenseDate.Date = date;
        var rows = SpellRows(page);
        var previous = Button(page, SpellPrefix + "previous");
        var next = Button(page, SpellPrefix + "next");
        var selectedRow = Button(page, SpellRowId(selected));
        var response = coordinator.PauseLearningResponse();
        var pending = ClickAsync(page, selectedRow);
        Check(!pending.IsCompleted, "preview remains held while chooser callbacks arrive");
        Check(!search.IsEnabled && !available.IsEnabled && !expenseDate.IsEnabled
            && !previous.IsEnabled && !next.IsEnabled && rows.All(row => !row.IsEnabled),
            "waiting disables every chooser input, page button and source row");
        var stop = Button(page, SpellPrefix + "stop");
        Check(stop.IsVisible && stop.IsEnabled && Button(page, SpellPrefix + "close").IsEnabled,
            "Stop waiting and Close remain usable while the chooser is frozen");
        // Simulate native input callbacks already queued when the operation disabled the chooser.
        search.Text = "CoreBook";
        available.IsToggled = false;
        expenseDate.Date = date.AddDays(1);
        Equal("Shared spell name", search.Text, "rejected search cannot visibly replace the accepted filter");
        Check(available.IsToggled, "rejected availability change restores the visible switch");
        Equal<DateTime?>(date, expenseDate.Date, "rejected date change restores the visible expense date");
        var admitted = page.LastAction;
        foreach (var button in rows.Concat(new[] { previous, next, Button(page, SpellPrefix + "reload") }))
            ((IButtonController)button).SendClicked();
        Check(ReferenceEquals(admitted, page.LastAction), "waiting callbacks cannot schedule another action");
        Check(rows.SequenceEqual(SpellRows(page)), "rejected filters and paging retain the exact visible source rows");
        Equal(1, coordinator.SpellPreviews.Count, "another same-name source cannot replace the pending preview");
        Equal(0, coordinator.SpellConfirmations.Count, "waiting callbacks cannot confirm learning");
        response.SetResult();
        await pending;
        Equal(Sr5CareerFlowStrings.Text("Checking eligibility and Karma cost…"), selectedRow.Text,
            "review shows localized progress on the tapped row");
        Check(!selectedRow.IsEnabled, "submitted row remains disabled");
        LearningFooterIdle(page, SpellPrefix);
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
        search.Text = "Blocked source";
        available.IsToggled = false;
        expenseDate.Date = date.AddDays(2);
        await ClickAsync(page, selectedRow);
        Equal("Shared spell name", Find<Entry>(page, SpellPrefix + "search").Text,
            "detached search callback cannot edit the current chooser");
        Check(Find<Switch>(page, SpellPrefix + "available").IsToggled,
            "detached switch callback cannot edit the current chooser");
        Equal<DateTime?>(date, Find<DatePicker>(page, SpellPrefix + "expense-date").Date,
            "detached date callback cannot edit the current chooser");
        Equal(1, coordinator.SpellPreviews.Count, "detached source cannot reopen a canceled review");
        SpellSearch(page, "SpecialBook");
        Find<DatePicker>(page, SpellPrefix + "expense-date").Date = date;
        response = coordinator.PauseLearningResponse();
        pending = ClickAsync(page, Button(page, SpellRowId(selected)));
        ((IButtonController)stop).SendClicked();
        Check(!coordinator.LearningWait.IsCancellationRequested,
            "a detached Stop waiting cannot cancel the new preview");
        response.SetResult();
        await pending;
        var confirmed = coordinator.LastSpellReview!;
        Check(!ReferenceEquals(canceled, confirmed), "new selection creates a fresh review");
        await CheckLearningConfirmationAsync(page, SpellPrefix, coordinator, () => coordinator.SpellConfirmations.Count);
        Check(ReferenceEquals(confirmed, coordinator.SpellConfirmations.Single()),
            "confirm dispatches exact current review");
        Equal(selected.SourceId, confirmed.Preview.Command.Request.SourceId, "confirm preserves source identity");
        Equal(date, confirmed.Preview.Command.Request.ExpenseDateLocal, "confirm preserves expense date");
        Equal(1, coordinator.SpellCancellations.Count, "confirmation does not cancel the fresh review");
        Equal(2, coordinator.SpellPreviews.Count, "only the two explicit selections preview");
        await SpellCloseDuringPreviewAsync();
    }

    private static async Task SpellCloseDuringPreviewAsync()
    {
        var coordinator = SpellCoordinator();
        var page = new CareerSpellLearningPage(coordinator, coordinator.Current);
        var navigation = new NavigationPage(new ContentPage());
        await navigation.PushAsync(page, animated: false);
        Lifecycle(page, "OnAppearing");
        await page.AppearanceRead.WaitAsync(TimeSpan.FromSeconds(5));
        await page.CompleteInitialNavigationAsync();
        var row = SpellRows(page).First(x => x.IsEnabled);
        var response = coordinator.PauseLearningResponse();
        var pending = ClickAsync(page, row);
        Check(!pending.IsCompleted, "preview is still waiting before Close");
        var close = Button(page, SpellPrefix + "close");
        var stop = Button(page, SpellPrefix + "stop");
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        // Headless navigation updates the stack but has no handler to report Popped.
        void ObserveClose()
        {
            if (!ReferenceEquals(navigation.CurrentPage, page)
                && !navigation.Navigation.NavigationStack.Contains(page)) closed.TrySetResult();
        }
        void OnCurrentPageChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
        {
            if (args.PropertyName == nameof(NavigationPage.CurrentPage)) ObserveClose();
        }
        Check(close.IsEnabled, "Close is enabled during the pending preview");
        navigation.PropertyChanged += OnCurrentPageChanged;
        try
        {
            ((IButtonController)close).SendClicked();
            ObserveClose();
            await closed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally { navigation.PropertyChanged -= OnCurrentPageChanged; }
        Check(!navigation.Navigation.NavigationStack.Contains(page), "Close leaves the waiting learning page");
        Lifecycle(page, "OnDisappearing");
        Check(coordinator.LearningWait.IsCancellationRequested, "departure cancels the pending preview");
        response.SetResult();
        await pending;
        ((IButtonController)stop).SendClicked();
        await ClickAsync(page, row);
        Equal(1, coordinator.SpellPreviews.Count, "departed callbacks cannot request another preview");
        Equal(0, coordinator.SpellConfirmations.Count, "Close and late completion cannot confirm learning");
    }

    private static void LearningFooterIdle(NativePageBase page, string prefix)
    {
        Check(!Find<Label>(page, prefix + "progress").IsVisible, "idle learning progress is hidden");
        var stop = Button(page, prefix + "stop");
        Check(!stop.IsVisible && !stop.IsEnabled, "inactive Stop waiting is hidden and disabled");
    }

    private static async Task LearningActionProgressAsync(NativePageBase page, string prefix, Button review,
        RunnerSessionCoordinator coordinator, string reloadProgress, Func<int> requests)
    {
        coordinator.PauseLearningResponse();
        var pending = ClickAsync(page, review);
        Check(!pending.IsCompleted, "review waits for the selected source");
        Equal(Sr5CareerFlowStrings.Text("Checking eligibility and Karma cost…"), review.Text,
            "waiting progress appears on the tapped row immediately");
        Check(!review.IsEnabled && Find<Label>(page, prefix + "progress").IsVisible, "waiting row and progress");
        var stop = Button(page, prefix + "stop");
        Check(stop.IsVisible && stop.IsEnabled, "Stop waiting is available during the operation");
        var admitted = page.LastAction;
        ((Microsoft.Maui.Controls.IButtonController)review).SendClicked();
        ((Microsoft.Maui.Controls.IButtonController)Button(page, prefix + "reload")).SendClicked();
        Check(ReferenceEquals(admitted, page.LastAction), "repeated taps do not schedule an extra page action");
        Equal(1, requests(), "only the requested preview is sent");
        ((Microsoft.Maui.Controls.IButtonController)stop).SendClicked();
        Check(coordinator.LearningWait.IsCancellationRequested, "Stop waiting cancels the preview");
        await pending;
        LearningFooterIdle(page, prefix);

        var reload = Button(page, prefix + "reload");
        coordinator.PauseLearningResponse();
        pending = ClickAsync(page, reload);
        Check(!pending.IsCompleted && !reload.IsEnabled, "reload awaits the actual source read");
        Equal(Sr5CareerFlowStrings.Text(reloadProgress), reload.Text, "reload shows progress on itself");
        ((Microsoft.Maui.Controls.IButtonController)Button(page, prefix + "stop")).SendClicked();
        Check(coordinator.LearningWait.IsCancellationRequested, "Stop waiting cancels an explicit reload");
        await pending;
        LearningFooterIdle(page, prefix);
        Check(Button(page, prefix + "reload").IsEnabled, "canceled read allows a retry");

        coordinator.PauseLearningResponse();
        pending = ClickAsync(page, Button(page, prefix + "reload"));
        Lifecycle(page, "OnDisappearing");
        Check(coordinator.LearningWait.IsCancellationRequested, "disappearance cancels waiting");
        await pending;
        Equal(1, requests(), "cancellation and retries never submit learning");
    }

    private static async Task LearningSavedBeforeRefreshAsync(string route)
    {
        bool spell = route == "spell", recovery = route == "complex form recovery";
        var coordinator = spell ? SpellCoordinator() : ComplexFormCoordinator();
        string prefix = spell ? SpellPrefix : ComplexFormPrefix;
        NativePageBase page = spell ? await OpenSpellAsync(coordinator) : await OpenComplexFormAsync(coordinator);
        var row = spell ? SpellRows((CareerSpellLearningPage)page).First(x => x.IsEnabled)
            : ComplexFormRows((CareerComplexFormLearningPage)page).First(x => x.IsEnabled);
        await ClickAsync(page, row);
        coordinator.SaveSpellAndHoldReload = spell;
        coordinator.SaveComplexFormAndHoldReload = !spell;
        coordinator.ReturnPendingComplexForm = recovery;
        var confirm = Button(page, prefix + "confirm");
        if (recovery)
        {
            await ClickAsync(page, confirm);
            Check(!Views(page).Any(x => x.AutomationId == prefix + "saved"), "pending cannot imply saved");
        }
        var originalStop = Button(page, prefix + "stop");
        var pending = ClickAsync(page, recovery ? Button(page, prefix + "recover") : confirm);
        Check(!pending.IsCompleted && coordinator.LearningWait.CanBeCanceled, "post-save catalog read held");
        string result = Sr5CareerFlowStrings.Format("Learning saved. Karma spent: {0}.", "5");
        Equal(result, Find<Label>(page, prefix + "saved").Text, "receipt shown before refresh");
        Check(!Views(page).Any(x => x.AutomationId == prefix + "confirm" || x.AutomationId == prefix + "pending"),
            "resolved learning must replace the old controls");
        ((IButtonController)originalStop).SendClicked();
        ((IButtonController)confirm).SendClicked();
        Check(!coordinator.LearningWait.IsCancellationRequested, "detached Stop cannot cancel reload");
        if (spell)
            coordinator.HeldSpellReload!.SetException(new IOException("catalog unavailable"));
        else
        {
            ((IButtonController)Button(page, prefix + "stop")).SendClicked();
            Check(coordinator.LearningWait.IsCancellationRequested, "Stop cancels only the catalog refresh");
            Check(!VisibleText(page).Contains(Sr5CareerFlowStrings.Text(
                "Stopping. Any submitted learning still needs its result checked.")), "saved result remains definitive");
        }
        await pending;
        Equal(result, Find<Label>(page, prefix + "saved").Text, "interrupted read keeps receipt");
        await ClickAsync(page, Button(page, prefix + "reload"));
        Equal(result, Find<Label>(page, prefix + "saved").Text, "retry keeps the original receipt");
        Equal(1, coordinator.SpellConfirmations.Count + coordinator.ComplexFormConfirmations.Count,
            "refresh and stale taps cannot submit another purchase");
        Equal(recovery ? 1 : 0, coordinator.ComplexFormRecoveries.Count, "only explicit recovery looks up the result");
        LearningFooterIdle(page, prefix);
    }

    private static async Task CheckLearningConfirmationAsync(NativePageBase page, string prefix,
        RunnerSessionCoordinator coordinator, Func<int> confirmations)
    {
        var confirm = Button(page, prefix + "confirm");
        var response = coordinator.PauseLearningResponse();
        var pending = ClickAsync(page, confirm);
        Check(!pending.IsCompleted && !confirm.IsEnabled, "confirmation waits for the submitted operation");
        Equal(Sr5CareerFlowStrings.Text("Saving learning and checking its result…"), confirm.Text,
            "confirmation shows localized progress on itself");
        ((Microsoft.Maui.Controls.IButtonController)confirm).SendClicked();
        Equal(1, confirmations(), "a second tap cannot purchase twice while waiting");
        response.SetResult();
        await pending;
        await ClickAsync(page, confirm);
        Equal(1, confirmations(), "the previous confirmation cannot be reused");
        LearningFooterIdle(page, prefix);
    }
}
