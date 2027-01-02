using System.Globalization;
using Chummer.Contracts.Characters;

namespace Chummer.Android.Native;

public sealed class CareerSpellLearningPage : NativePageBase
{
    private CareerSocialEntry _entry;
    private readonly VerticalStackLayout _body = new() { Padding = new Thickness(20, 18, 20, 40), Spacing = 14 };
    private readonly List<View> _actions = [];
    private string _search = string.Empty;
    private bool _availableOnly;
    private int _firstResult;
    private DateTime? _expenseDate = DateTime.Today;
    private CareerSpellLearningScreen? _screen;
    private CareerSpellLearningReview? _review;
    private CharacterCareerSpellLearningReceipt? _receipt;
    private CancellationTokenSource? _lifetime;
    private CancellationTokenSource? _operation;
    private Label? _progress;
    private Button? _cancel;
    private long _renderGeneration;
    private string? _notice;
    private readonly long _initialNavigationAppearance;
    private long _readAppearance;
    private Task? _appearanceRead;
    private Task? _initialNavigationCompletion;

    private bool IsTopPage() => Navigation.ModalStack.Count == 0
        && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this);

    internal CareerSpellLearningPage(RunnerSessionCoordinator coordinator, CareerSocialEntry entry) : base(coordinator)
    {
        _entry = entry;
        _initialNavigationAppearance = CaptureAppearanceGeneration() + 1;
        Title = Sr5CareerFlowStrings.Text("Career · Learn spells");
        AutomationId = "sr5-career-spell-learning-page";
        Content = new ScrollView { Content = _body };
    }

    protected override Task PrepareForAppearanceRefreshAsync(CancellationToken cancellationToken)
    {
        _operation?.Cancel();
        _lifetime?.Cancel();
        _lifetime?.Dispose();
        _lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (_review is { } review) Coordinator.CancelCareerSpellLearning(review);
        _review = null;
        _screen = null;
        _receipt = null;
        _notice = null;
        // Only a new appearance may adopt a revision, within the original owner/workspace activation.
        if (_readAppearance != 0 && Coordinator.CaptureCareerSocialEntry() is { } fresh
            && Coordinator.IsCareerSpellLearningIdentityCurrent(_entry)
            && Coordinator.IsCareerSpellLearningIdentityCurrent(fresh)) _entry = fresh;
        _readAppearance = CaptureAppearanceGeneration();
        _appearanceRead = null;
        return EnsureAppearanceReadAsync(_readAppearance);
    }

    // OnAppearing can run before PushAsync attaches this page. Only that deferred read needs a render here.
    internal Task CompleteInitialNavigationAsync()
    {
        long appearance = _initialNavigationAppearance;
        if (appearance != _readAppearance || !IsCurrentAppearanceGeneration(appearance) || !IsTopPage())
            return Task.CompletedTask;
        return _initialNavigationCompletion ??= _appearanceRead ?? CompleteInitialNavigationCoreAsync(appearance);
    }

    private async Task CompleteInitialNavigationCoreAsync(long appearance)
    {
        await EnsureAppearanceReadAsync(appearance);
        if (IsCurrentAppearanceGeneration(appearance) && IsTopPage()
            && Coordinator.IsCareerSpellLearningIdentityCurrent(_entry))
            await RefreshAfterBackgroundReadAsync(appearance);
    }

    private Task EnsureAppearanceReadAsync(long appearance)
    {
        if (appearance != _readAppearance || !IsCurrentAppearanceGeneration(appearance) || !IsTopPage()
            || !Coordinator.IsCareerSpellLearningIdentityCurrent(_entry)
            || _lifetime is not { IsCancellationRequested: false } lifetime) return Task.CompletedTask;
        return _appearanceRead ??= ReadAppearanceAsync(appearance, lifetime.Token);
    }

    private async Task ReadAppearanceAsync(long appearance, CancellationToken cancellationToken)
    {
        var entry = _entry;
        long render = ++_renderGeneration;
        bool Current() => IsCurrentAppearanceGeneration(appearance) && render == _renderGeneration
            && Coordinator.IsCareerSpellLearningIdentityCurrent(entry) && IsTopPage();
        using var load = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _body.Clear();
        _body.Add(NativeTheme.Title(Title));
        var progress = NativeTheme.Body(Sr5CareerFlowStrings.Text("Checking spell learning…"), NativeTheme.Muted);
        progress.AutomationId = "sr5-career-spell-learning-progress";
        _body.Add(progress);
        var stop = NativeTheme.SecondaryButton(Sr5CareerFlowStrings.Text("Stop waiting"));
        stop.AutomationId = "sr5-career-spell-learning-stop";
        stop.Clicked += (_, _) =>
        {
            if (!Current() || load.IsCancellationRequested) return;
            stop.IsEnabled = false;
            stop.IsVisible = false;
            progress.Text = Sr5CareerFlowStrings.Text("Stopping. Any submitted learning still needs its result checked.");
            _notice = Sr5CareerFlowStrings.Text("Stopped waiting. Check any pending learning result before trying again.");
            load.Cancel();
        };
        _body.Add(stop);
        var close = NativeTheme.SecondaryButton(PhoneStrings.Get("CommonClose", "Close"));
        close.Clicked += async (_, _) =>
        {
            if (IsCurrentAppearanceGeneration(appearance) && render == _renderGeneration && IsTopPage())
                await Navigation.PopAsync();
        };
        _body.Add(close);
        try { await LoadAsync(Current, load.Token); }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // An interrupted initial read has no purchase outcome. Show Retry only while the list is unavailable.
            if (Current()) _screen = null;
        }
    }

    private async Task LoadAsync(Func<bool> currentPage, CancellationToken token)
    {
        if (!currentPage() || token.IsCancellationRequested) return;
        if (_review is { } review) Coordinator.CancelCareerSpellLearning(review);
        _review = null;
        _screen = null;
        var entry = _entry;
        var screen = await Coordinator.LoadCareerSpellLearningAsync(entry, currentPage, token);
        if (!token.IsCancellationRequested && currentPage() && Coordinator.IsCareerSocialEntryCurrent(entry)) _screen = screen;
    }

    protected override void OnDisappearing()
    {
        _operation?.Cancel();
        _lifetime?.Cancel();
        _lifetime?.Dispose();
        _lifetime = null;
        if (_review is { } review) Coordinator.CancelCareerSpellLearning(review);
        _review = null;
        _screen = null;
        _receipt = null;
        _notice = null;
        ResetChooser();
        base.OnDisappearing();
    }

    private Func<bool> CaptureCurrentPage()
    {
        long appearance = CaptureAppearanceGeneration(), render = _renderGeneration;
        var entry = _entry;
        return () => IsCurrentAppearanceGeneration(appearance) && render == _renderGeneration
            && Coordinator.IsCareerSpellLearningIdentityCurrent(entry)
            && Navigation.ModalStack.Count == 0 && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this);
    }

    protected override void Refresh()
    {
        ++_renderGeneration;
        var currentPage = CaptureCurrentPage();
        _body.Clear();
        _actions.Clear();
        _body.Add(NativeTheme.Title(Title));
        bool entryCurrent = Coordinator.IsCareerSocialEntryCurrent(_entry);
        if (!entryCurrent)
        {
            if (_review is { } stale) Coordinator.CancelCareerSpellLearning(stale);
            _screen = null;
            _review = null;
            _receipt = null;
            _notice = null;
            ResetChooser();
        }
        AddOutcome();

        if (_screen?.Pending is not null)
        {
            AddNotice(Sr5CareerFlowStrings.Text("A learning operation is pending. Check its result before starting another."),
                "sr5-career-spell-learning-pending");
            var screen = _screen;
            AddAction("Check learning result", "sr5-career-spell-learning-recover", "Checking the saved learning result…",
                currentPage, async token => await CompleteAsync(
                    await Coordinator.RecoverCareerSpellLearningAsync(screen, currentPage, token), currentPage, token));
        }
        else if (_review is { } review)
        {
            var quote = review.Preview.Quote;
            _body.Add(NativeTheme.FieldLabel(quote.Name));
            _body.Add(NativeTheme.Body(SourceText(quote.Book, quote.Page), NativeTheme.Muted));
            AddNotice(Sr5CareerFlowStrings.Format("Expense date: {0}",
                review.Preview.Command.Request.ExpenseDateLocal.ToString("d", CultureInfo.CurrentCulture)),
                "sr5-career-spell-learning-review-date");
            _body.Add(NativeTheme.Body(review.Preview.Command.Request.Kind == CharacterCareerSpellLearningKind.Ritual
                ? Sr5CareerFlowStrings.Text("Ritual") : Sr5CareerFlowStrings.Format("Spell category: {0}", quote.Category)));
            _body.Add(NativeTheme.Body(Sr5CareerFlowStrings.Format("Karma cost: {0}",
                quote.KarmaCost.ToString(CultureInfo.CurrentCulture))));
            _body.Add(NativeTheme.Body(Sr5CareerFlowStrings.Format("Karma after learning: {0}",
                quote.KarmaAfter.ToString(CultureInfo.CurrentCulture))));
            AddAction("Confirm learning", "sr5-career-spell-learning-confirm", "Saving learning and checking its result…",
                currentPage, async token =>
                {
                    _review = null;
                    await CompleteAsync(await Coordinator.ConfirmCareerSpellLearningAsync(review, currentPage, token),
                        currentPage, token);
                });
            AddAction("Cancel", "sr5-career-spell-learning-cancel-review", "Canceling review…", currentPage, _ =>
            {
                Coordinator.CancelCareerSpellLearning(review);
                _review = null;
                return Task.CompletedTask;
            });
        }
        else if (_screen is { Catalog: { } catalog } ready)
        {
            AddNotice(Sr5CareerFlowStrings.Text("Choose a spell or ritual"), "sr5-career-spell-learning-select");
            AddNotice(Sr5CareerFlowStrings.Text("Limited, extended, alchemical, and free learning are unavailable here."),
                "sr5-career-spell-learning-variants");
            if (catalog.Entries.Count == 0)
                AddNotice(Sr5CareerFlowStrings.Text("No spell or ritual sources are available for this runner."),
                    "sr5-career-spell-learning-empty");
            else
                AddChooser(ready, currentPage);
            AddAction("Refresh available sources", "sr5-career-spell-learning-reload", "Checking spell learning…", currentPage,
                _ => Task.CompletedTask); // ExecuteAsync reloads once after the action.
        }
        else if (!entryCurrent)
        {
            // Retry cannot advance this appearance's entry. A new appearance must
            // revalidate the original owner/workspace activation before reading.
            AddNotice(Sr5CareerFlowStrings.Text("The runner changed. Close this page and reopen spell learning from Career."),
                "sr5-career-spell-learning-reopen");
        }
        else
        {
            AddNotice(Sr5CareerFlowStrings.Text("The available spell and ritual list cannot be loaded. New learning is unavailable."),
                "sr5-career-spell-learning-unavailable");
            AddNotice(Sr5CareerFlowStrings.Text("Limited, extended, alchemical, and free learning are unavailable here."),
                "sr5-career-spell-learning-variants");
            if (_screen?.Blocker is { } blocker)
                AddNotice(CareerSpellLearningModel.BlockerText(blocker), "sr5-career-spell-learning-blocker");
            var select = NativeTheme.SecondaryButton(Sr5CareerFlowStrings.Text("Choose a spell or ritual"));
            select.AutomationId = "sr5-career-spell-learning-select";
            select.IsEnabled = false;
            _body.Add(select);
            AddAction("Retry", "sr5-career-spell-learning-reload", "Checking spell learning…", currentPage, _ =>
            {
                _notice = null;
                return Task.CompletedTask;
            });
        }

        AddFooter(currentPage, refreshingSources: false);
    }

    private void AddOutcome()
    {
        if (_notice is not null) _body.Add(NativeTheme.Body(_notice, NativeTheme.Muted));
        if (_receipt is { } receipt)
            AddNotice(Sr5CareerFlowStrings.Format("Learning saved. Karma spent: {0}.",
                receipt.Quote.KarmaCost.ToString(CultureInfo.CurrentCulture)), "sr5-career-spell-learning-saved");
    }

    private void AddFooter(Func<bool> currentPage, bool refreshingSources)
    {
        long appearance = CaptureAppearanceGeneration(), render = _renderGeneration;
        _progress = NativeTheme.Body(refreshingSources
            ? Sr5CareerFlowStrings.Text("Checking spell learning…") : string.Empty, NativeTheme.Muted);
        _progress.AutomationId = "sr5-career-spell-learning-progress";
        _progress.IsVisible = refreshingSources;
        _body.Add(_progress);
        _cancel = NativeTheme.SecondaryButton(Sr5CareerFlowStrings.Text("Stop waiting"));
        _cancel.AutomationId = "sr5-career-spell-learning-stop";
        _cancel.IsEnabled = _cancel.IsVisible = refreshingSources;
        _cancel.Clicked += (sender, _) =>
        {
            if (!ReferenceEquals(sender, _cancel) || !currentPage() || _operation is null) return;
            _cancel.IsEnabled = false;
            _cancel.IsVisible = false;
            if (refreshingSources)
                _progress.IsVisible = false;
            else
                _progress.Text = Sr5CareerFlowStrings.Text("Stopping. Any submitted learning still needs its result checked.");
            _operation.Cancel();
        };
        _body.Add(_cancel);
        var close = NativeTheme.SecondaryButton(PhoneStrings.Get("CommonClose", "Close"));
        close.AutomationId = "sr5-career-spell-learning-close";
        close.Clicked += async (_, _) =>
        {
            // Leaving the visible page needs no runner authority. Detached Close
            // callbacks must still never pop a different page or appearance.
            if (IsCurrentAppearanceGeneration(appearance) && render == _renderGeneration && IsTopPage())
                await Navigation.PopAsync();
        };
        _body.Add(close);
    }

    private void ResetChooser()
    {
        _search = string.Empty;
        _availableOnly = false;
        _firstResult = 0;
        _expenseDate = DateTime.Today;
    }

    private void AddChooser(CareerSpellLearningScreen screen, Func<bool> currentPage)
    {
        const int pageSize = 12;
        var entries = screen.Catalog!.Entries;
        var date = new DatePicker
        {
            Date = _expenseDate,
            AutomationId = "sr5-career-spell-learning-expense-date"
        };
        var search = new Entry
        {
            Text = _search,
            Placeholder = Sr5CareerFlowStrings.Text("Search by name, category, book or page"),
            AutomationId = "sr5-career-spell-learning-search"
        };
        var available = new Switch
        {
            IsToggled = _availableOnly,
            AutomationId = "sr5-career-spell-learning-available"
        };
        var previous = NativeTheme.SecondaryButton(Sr5CareerFlowStrings.Text("Previous results"));
        previous.AutomationId = "sr5-career-spell-learning-previous";
        var next = NativeTheme.SecondaryButton(Sr5CareerFlowStrings.Text("Next results"));
        next.AutomationId = "sr5-career-spell-learning-next";
        var count = NativeTheme.Body(string.Empty, NativeTheme.Muted);
        count.AutomationId = "sr5-career-spell-learning-count";
        var results = new VerticalStackLayout { Spacing = 10 };
        var chooser = new VerticalStackLayout
        {
            Spacing = 8,
            Children =
            {
                NativeTheme.FieldLabel(Sr5CareerFlowStrings.Text("Expense date")), date,
                search, NativeTheme.FieldLabel(Sr5CareerFlowStrings.Text("Show available choices only")),
                available, count, previous, next, results
            }
        };
        _body.Add(chooser);
        _actions.Add(chooser);

        int generation = 0;
        bool restoringChoice = false;
        bool Editable() => currentPage() && _operation is null && Coordinator.IsCareerSocialEntryCurrent(_entry);
        bool TryChoice(Action update)
        {
            if (restoringChoice || !currentPage()) return false;
            if (!Editable())
            {
                // Native input callbacks can arrive after the chooser was disabled.
                // Keep its displayed values aligned with the choice awaiting review.
                restoringChoice = true;
                try
                {
                    date.Date = _expenseDate;
                    search.Text = _search;
                    available.IsToggled = _availableOnly;
                }
                finally { restoringChoice = false; }
                return false;
            }
            update();
            return true;
        }
        void RenderResults()
        {
            int issued = ++generation;
            bool CurrentResults() => issued == generation && currentPage();
            results.Clear();
            var matches = CareerSpellLearningModel.Filter(entries, _search, _availableOnly);
            _firstResult = Math.Min(_firstResult, Math.Max(0, matches.Count - 1) / pageSize * pageSize);
            int end = Math.Min(_firstResult + pageSize, matches.Count);
            count.Text = matches.Count == 0
                ? Sr5CareerFlowStrings.Text("No matching spells or rituals.")
                : Sr5CareerFlowStrings.Format("Results {0}–{1} of {2}", _firstResult + 1, end, matches.Count);
            previous.IsVisible = previous.IsEnabled = _firstResult > 0;
            next.IsVisible = next.IsEnabled = end < matches.Count;
            for (int i = _firstResult; i < end; i++)
                AddSource(results, screen, matches[i], CurrentResults);
        }

        date.DateSelected += (_, _) => TryChoice(() => _expenseDate = date.Date);
        search.TextChanged += (_, args) =>
        {
            if (!TryChoice(() => _search = args.NewTextValue ?? string.Empty)) return;
            _firstResult = 0;
            RenderResults();
        };
        available.Toggled += (_, args) =>
        {
            if (!TryChoice(() => _availableOnly = args.Value)) return;
            _firstResult = 0;
            RenderResults();
        };
        previous.Clicked += (_, _) =>
        {
            if (!Editable() || !previous.IsEnabled) return;
            _firstResult -= pageSize;
            RenderResults();
        };
        next.Clicked += (_, _) =>
        {
            if (!Editable() || !next.IsEnabled) return;
            _firstResult += pageSize;
            RenderResults();
        };
        RenderResults();
    }

    private static string SourceText(string book, string page)
        => string.IsNullOrWhiteSpace(page) ? book
            : Sr5CareerFlowStrings.Format("{0} · page {1}", book, page);

    private void AddSource(VerticalStackLayout results, CareerSpellLearningScreen screen, CharacterCareerSpellLearningCatalogEntry selection,
        Func<bool> currentPage)
    {
        results.Add(NativeTheme.FieldLabel(selection.Name));
        string category = selection.Kind switch
        {
            CharacterCareerSpellLearningKind.Ritual => Sr5CareerFlowStrings.Text("Rituals"),
            CharacterCareerSpellLearningKind.Spell => selection.Category,
            _ => Sr5CareerFlowStrings.Format("Source category: {0}", selection.Category)
        };
        results.Add(NativeTheme.Body(string.Join(" · ", new[] { category, SourceText(selection.Book, selection.Page) }
            .Where(s => !string.IsNullOrWhiteSpace(s))), NativeTheme.Muted));
        if (selection.KarmaCost is { } cost)
            results.Add(NativeTheme.Body(Sr5CareerFlowStrings.Format("Karma cost: {0}", cost.ToString(CultureInfo.CurrentCulture))));
        foreach (var blocker in selection.Blockers)
            results.Add(NativeTheme.Body(CareerSpellLearningModel.BlockerText(blocker), NativeTheme.Muted));
        bool available = CareerSpellLearningModel.CanReview(selection);
        var button = NativeTheme.SecondaryButton(Sr5CareerFlowStrings.Text(available ? "Review learning" : "Learning unavailable"));
        button.AutomationId = "sr5-career-spell-learning-review-" + selection.SourceId.ToString("D");
        button.IsEnabled = available;
        if (available) button.Clicked += async (_, _) => await ExecuteAsync(button, "Checking eligibility and Karma cost…", currentPage, async token =>
        {
            if (_expenseDate is not DateTime selected)
            {
                _notice = Sr5CareerFlowStrings.Text("Choose an expense date.");
                return;
            }
            var date = DateTime.SpecifyKind(selected.Date, DateTimeKind.Unspecified);
            var result = await Coordinator.PreviewCareerSpellLearningAsync(screen, selection, date, currentPage, token);
            if (!currentPage()) return;
            if (_review is { } previous) Coordinator.CancelCareerSpellLearning(previous);
            _review = result?.Review;
            _receipt = null;
            _notice = result?.Review is not null ? null : CareerSpellLearningModel.BlockerText(result?.Blocker);
        });
        results.Add(button);
    }

    private void AddAction(string text, string id, string progress, Func<bool> currentPage,
        Func<CancellationToken, Task> action)
    {
        var button = NativeTheme.SecondaryButton(Sr5CareerFlowStrings.Text(text));
        button.AutomationId = id;
        button.Clicked += async (_, _) => await ExecuteAsync(button, progress, currentPage, action);
        _actions.Add(button);
        _body.Add(button);
    }

    private async Task ExecuteAsync(Button button, string progress, Func<bool> currentPage, Func<CancellationToken, Task> action)
    {
        if (!currentPage() || !button.IsEnabled || _lifetime is null || _operation is not null) return;
        using var operation = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _operation = operation;
        try
        {
            await RunAsync(async () =>
            {
                if (!currentPage() || operation.IsCancellationRequested) return;
                button.Text = Sr5CareerFlowStrings.Text(progress);
                button.IsEnabled = false;
                foreach (var control in _actions) control.IsEnabled = false;
                if (_cancel is not null) _cancel.IsVisible = _cancel.IsEnabled = true;
                if (_progress is not null)
                {
                    _progress.Text = button.Text;
                    _progress.IsVisible = true;
                }
                try { await action(operation.Token); }
                catch (OperationCanceledException)
                {
                    if (currentPage()) _notice = Sr5CareerFlowStrings.Text("Stopped waiting. Check any pending learning result before trying again.");
                }
                catch (Exception error) when (error is not OutOfMemoryException)
                {
                    if (currentPage()) _notice = Sr5CareerFlowStrings.Text("The learning result could not be checked. Reopen this page before starting another operation.");
                }
                finally
                {
                    // Reconcile an interrupted write with the live page token. Otherwise
                    // let Stop waiting cancel the read. A failed read offers only a retry.
                    if (currentPage() && _lifetime is { IsCancellationRequested: false } lifetime && _review is null)
                    {
                        var readToken = operation.IsCancellationRequested ? lifetime.Token : operation.Token;
                        try { await LoadAsync(currentPage, readToken); }
                        catch (Exception error) when (error is not OutOfMemoryException)
                        {
                            if (currentPage()) _screen = null;
                        }
                    }
                }
            });
        }
        finally
        {
            if (ReferenceEquals(_operation, operation)) _operation = null;
        }
    }

    private Task CompleteAsync(CareerSpellLearningResolution? result, Func<bool> currentPage, CancellationToken token)
    {
        // Consume the review even on a null/unknown response; only the persisted intent can recover.
        if (!currentPage()) return Task.CompletedTask;
        _review = null;
        if (result is null) return Task.CompletedTask;
        _entry = result.Entry;
        _receipt = result.Status == CareerSpellLearningStatus.Saved && result.Pending is null ? result.Receipt : null;
        if (_receipt is not null) ResetChooser();
        _notice = result.Status == CareerSpellLearningStatus.NotApplied
            ? Sr5CareerFlowStrings.Text("No learning was saved. A new review is required to try again.") : null;
        // A slow catalog read must not leave the old confirmation or pending
        // message on screen after the operation has already been resolved.
        if (result.Pending is null && (_receipt is not null || _notice is not null)
            && Coordinator.IsCareerSocialEntryCurrent(_entry))
        {
            _screen = null;
            _body.Clear();
            _actions.Clear();
            _body.Add(NativeTheme.Title(Title));
            AddOutcome();
            AddFooter(currentPage, refreshingSources: true);
        }
        return Task.CompletedTask; // ExecuteAsync reloads the resolved entry or original pending intent.
    }

    private void AddNotice(string text, string id)
    {
        var label = NativeTheme.Body(text, NativeTheme.Muted);
        label.AutomationId = id;
        _body.Add(label);
    }
}
