using System.Globalization;
using Chummer.Contracts.Characters;

namespace Chummer.Android.Native;

public sealed class CareerGearPurchasePage : NativePageBase
{
    private CareerSocialEntry _entry;
    private readonly VerticalStackLayout _body = new() { Padding = new Thickness(20, 18, 20, 40), Spacing = 14 };
    private CareerGearPurchaseScreen? _screen;
    private CareerGearPurchaseReview? _review;
    private CareerGearPurchaseResolution? _completedPurchase;
    private readonly ActivityIndicator _openingProgress = NativeTheme.WithColors(
        new ActivityIndicator { AutomationId = "sr5-career-gear-opening-progress", Color = NativeTheme.Text, HeightRequest = 28 },
        ActivityIndicator.ColorProperty);
    private NativePlayOpeningProgress? _catalogWait;
    private Entry? _openingSearch;
    private string? _restoreDraftQuery;
    private CancellationTokenSource? _lifetime;
    private long _renderGeneration;
    private bool _busy;
    private string? _notice;
    private bool _catalogLoadFailed;
    private string _search = "";
    private const int CatalogPageSize = 40;
    private int _catalogPage;
    private CatalogPresentation? _catalogPresentation;
    private readonly SemaphoreSlim _catalogPreparationGate = new(1, 1);
    private CatalogRequest? _catalogRequest;
    private CancellationTokenSource? _catalogPreparationCancellation;
    private Task? _catalogPreparationWork;

    private sealed record CatalogRequest(CareerGearPurchaseScreen Screen,
        CharacterCareerGearPurchaseCatalog Catalog, string Search, CultureInfo Culture,
        CancellationTokenSource Lifetime, long Appearance);

    // One presentation for this screen, never a cache of workspaces or past searches.
    private sealed record CatalogPresentation(CareerGearPurchaseScreen Screen,
        CharacterCareerGearPurchaseCatalog Catalog, string Search, CultureInfo Culture,
        (CharacterCareerGearPurchaseCatalogRow Row, bool Available)[] Rows)
    {
        internal bool Matches(CareerGearPurchaseScreen screen, CharacterCareerGearPurchaseCatalog catalog,
            string search, CultureInfo culture) => ReferenceEquals(Screen, screen)
            && ReferenceEquals(Catalog, catalog) && Search == search && Culture.Equals(culture);
    }

    internal CareerGearPurchasePage(RunnerSessionCoordinator coordinator, CareerSocialEntry entry) : base(coordinator)
    {
        _entry = entry;
        Title = Text("Career · Buy gear");
        AutomationId = "sr5-career-gear-purchase-page";
        Content = new ScrollView { Content = _body };
    }

    private static string Text(string text) => Sr5CareerFlowStrings.Text(text);
    private static string Number(decimal number) => number.ToString(CultureInfo.CurrentCulture);

    protected override void OnAppearing()
    {
        ShowCatalogWait();
        base.OnAppearing();
    }

    private void ShowCatalogWait(string? currentSearch = null, string? outcome = null)
    {
        EndCatalogWait();
        _body.Clear();
        // The purchase controls are gone. Only the new search and Back are interactive.
        _body.IsEnabled = true;
        if (outcome is not null) Notice(outcome, "sr5-career-gear-notice");
        _openingProgress.IsRunning = true;
        _body.Add(_openingProgress);
        string message = Text("Loading the gear catalog…");
        var status = NativeTheme.Body(message, NativeTheme.Muted);
        status.AutomationId = "sr5-career-gear-opening-status";
        SemanticProperties.SetDescription(status, message);
        _body.Add(status);
        // Only collect text. No items, prices or actions are available from an old catalog.
        // An unchanged reload should keep the current editor or browsing mode.
        _restoreDraftQuery = _screen?.PausedDraft is null ? currentSearch?.Trim() ?? "" : null;
        var search = _openingSearch = new Entry
        {
            Text = currentSearch,
            Placeholder = Text("Find gear"),
            AutomationId = "sr5-career-gear-opening-search"
        };
        _body.Add(search);
        AddBack(() => _openingProgress.IsRunning);
        _catalogWait = new NativePlayOpeningProgress(TimeProvider.System, _body.Dispatcher.CreateTimer(),
            () => ReferenceEquals(_openingSearch, search) && _openingProgress.IsRunning && _body.Children.Contains(status),
            seconds => status.Text = message + "\n" + Sr5CareerFlowStrings.Format("Still working. {0} s elapsed.", seconds));
    }

    private void EndCatalogWait()
    {
        _catalogWait?.Dispose();
        _catalogWait = null;
        _openingSearch = null;
        _restoreDraftQuery = null;
        _openingProgress.IsRunning = false;
    }

    protected override async Task PrepareForAppearanceRefreshAsync(CancellationToken cancellationToken)
    {
        _lifetime?.Cancel();
        _lifetime?.Dispose();
        _lifetime = new();
        using var loading = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
        long appearance = CaptureAppearanceGeneration();
        await LoadAsync(() => IsCurrentAppearanceGeneration(appearance)
            && Coordinator.IsCareerGearPurchaseIdentityCurrent(_entry), loading.Token);
    }

    private async Task LoadAsync(Func<bool> currentPage, CancellationToken token)
    {
        _catalogRequest = null;
        _catalogPreparationCancellation?.Cancel();
        if (_review is { } old) Coordinator.CancelCareerGearPurchase(old);
        _review = null;
        _screen = null;
        _catalogPresentation = null;
        _completedPurchase = null;
        _catalogLoadFailed = false;
        try
        {
            // A synchronous Core catalog read may finish after the page is gone.
            // Stop waiting here while the coordinator retains its workspace lock until the read exits.
            var screen = await Coordinator.LoadCareerGearPurchaseAsync(_entry, currentPage, token).WaitAsync(token);
            if (screen?.CatalogResult is { Outcome: CharacterCareerGearPurchaseOutcome.Available, Blockers.Count: 0, Catalog: { } catalog })
            {
                // Keep the opening controls responsive while preparing the immutable catalog.
                // Typing during preparation can change the query; only publish its latest result.
                while (!token.IsCancellationRequested && currentPage() && Coordinator.IsCareerSocialEntryCurrent(_entry))
                {
                    string query = OpeningQuery() ?? _search;
                    var culture = CultureInfo.CurrentCulture;
                    var presentation = await PrepareCatalogAsync(screen, catalog, query, culture, token).WaitAsync(token);
                    if (token.IsCancellationRequested || !currentPage() || !Coordinator.IsCareerSocialEntryCurrent(_entry)) return;
                    if (query != (OpeningQuery() ?? _search) || !culture.Equals(CultureInfo.CurrentCulture)) continue;
                    _catalogPresentation = presentation;
                    break;
                }
            }
            if (!token.IsCancellationRequested && currentPage() && Coordinator.IsCareerSocialEntryCurrent(_entry)) _screen = screen;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            if (currentPage()) _catalogLoadFailed = true;
        }
    }

    protected override void OnDisappearing()
    {
        // Detaching the editor can raise callbacks while cancellation is still unwinding.
        ++_renderGeneration;
        _catalogRequest = null;
        _catalogPreparationCancellation?.Cancel();
        EndCatalogWait();
        _lifetime?.Cancel();
        _lifetime?.Dispose();
        _lifetime = null;
        _busy = false;
        _body.IsEnabled = true;
        if (_review is { } review) Coordinator.CancelCareerGearPurchase(review);
        _review = null;
        _screen = null;
        _catalogPresentation = null;
        _completedPurchase = null;
        _notice = null;
        _search = "";
        _catalogPage = 0;
        _body.Clear();
        base.OnDisappearing();
    }

    private string? OpeningQuery() => _openingSearch is { } entry ? entry.Text?.Trim() ?? "" : null;

    protected override void Refresh()
    {
        string? openingSearch = OpeningQuery();
        bool browse = openingSearch is not null && openingSearch != _restoreDraftQuery;
        EndCatalogWait();
        long render = ++_renderGeneration;
        long appearance = CaptureAppearanceGeneration();
        var entry = _entry;
        // A stale runner cannot authorize a catalog read, but its page must still allow Back.
        bool CurrentPage() => IsCurrentAppearanceGeneration(appearance) && render == _renderGeneration
            && Navigation.ModalStack.Count == 0 && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this);
        bool Current() => CurrentPage() && Coordinator.IsCareerGearPurchaseIdentityCurrent(entry);
        _body.Clear();
        if (Parent is not NavigationPage || !NavigationPage.GetHasNavigationBar(this))
            _body.Add(NativeTheme.Title(Title));
        bool canReload = Coordinator.IsCareerGearPurchaseIdentityCurrent(entry)
            && Coordinator.IsCareerSocialEntryCurrent(entry);
        if (!canReload)
        {
            if (_review is { } stale) Coordinator.CancelCareerGearPurchase(stale);
            _review = null;
            _screen = null;
            _catalogPresentation = null;
            _completedPurchase = null;
            _notice = null;
        }
        Entry? filter = null;
        if (_notice is not null) Notice(_notice, "sr5-career-gear-notice");
        if (_completedPurchase is { } completed)
        {
            if (completed is { Status: CareerGearPurchaseStatus.Saved, Receipt: { } receipt })
                RenderSavedPurchase(receipt);
        }
        else if (_screen?.Pending is not null)
        {
            Notice(Text("A purchase is pending. Check its result before starting another purchase."), "sr5-career-gear-pending");
            var pendingScreen = _screen;
            Action("Check purchase result", "sr5-career-gear-recover", Current,
                async token => await CompleteAsync(await Coordinator.RecoverCareerGearPurchaseAsync(pendingScreen, Current, token), Current, token));
        }
        else if (_review is { } review && !review.Canceled && review.SelectionVersion == review.Screen.SelectionVersion)
            RenderReview(review, Current);
        else if (_screen is not { } screen)
            Notice(_catalogLoadFailed ? CareerGearPurchaseCopy.Blocker(null, loadingCatalog: true)
                : Text("Gear purchases are unavailable for this runner. Return to Career and reopen purchases after saving."),
                "sr5-career-gear-unavailable");
        else if (screen.CatalogResult is not { Outcome: CharacterCareerGearPurchaseOutcome.Available, Blockers.Count: 0, Catalog: { } catalog })
        {
            var blockers = screen.CatalogResult?.Blockers;
            if (blockers is { Count: > 0 })
                foreach (var message in blockers.Select(code => CareerGearPurchaseCopy.Blocker(code, loadingCatalog: true)).Distinct())
                    Notice(message, "sr5-career-gear-catalog-blocked");
            else Notice(CareerGearPurchaseCopy.Blocker(null, loadingCatalog: true), "sr5-career-gear-catalog-blocked");
        }
        else
        {
            // Search wins over a restored draft. Keep its freshly rebound options
            // available without selecting a hidden item or reviving an old quote.
            if (browse) screen.PauseDraftForSearch();
            if (screen.Input is { } input) RenderOptions(screen, input, Current);
            else
            {
                if (openingSearch is not null)
                {
                    _search = openingSearch;
                    _catalogPage = 0;
                }
                filter = RenderCatalog(screen, catalog, Current);
            }
        }

        if (canReload) AddReload(CurrentPage, entry, filter);
        AddBack(() => CurrentPage() && !_busy);
    }

    private void AddReload(Func<bool> currentPage, CareerSocialEntry entry, Entry? filter)
    {
        bool CanRead() => currentPage() && Coordinator.IsCareerGearPurchaseIdentityCurrent(entry)
            && Coordinator.IsCareerSocialEntryCurrent(entry);
        var reload = NativeTheme.SecondaryButton(Text(_completedPurchase?.Status == CareerGearPurchaseStatus.Saved
            ? "Shop for more gear" : "Reload catalog"));
        reload.AutomationId = "sr5-career-gear-reload";
        reload.Clicked += async (_, _) =>
        {
            if (!currentPage() || _busy || _lifetime is not { } lifetime) return;
            if (!CanRead())
            {
                Refresh();
                return;
            }
            // The player can reload before pressing Find, including after clearing the field.
            // Carry the current text only. The new catalog owns all choices and prices.
            string query = filter is null ? _search : filter.Text?.Trim() ?? "";
            await RunAsync(async () =>
            {
                if (!CanRead() || !ReferenceEquals(lifetime, _lifetime)) return;
                _busy = true;
                try
                {
                    if (_completedPurchase is not null) _notice = null;
                    ShowCatalogWait(query);
                    await LoadAsync(CanRead, lifetime.Token);
                }
                finally
                {
                    if (ReferenceEquals(lifetime, _lifetime)) _busy = false;
                }
            });
        };
        _body.Add(reload);
    }

    private void AddBack(Func<bool> available)
    {
        var back = NativeTheme.SecondaryButton(Text("Back"));
        back.AutomationId = "sr5-career-gear-back";
        back.Clicked += async (_, _) =>
        {
            if (!available() || !_body.Children.Contains(back) || !back.IsEnabled || Navigation.ModalStack.Count != 0
                || !ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this)) return;
            back.IsEnabled = false;
            try { await Navigation.PopAsync(); }
            finally { back.IsEnabled = true; }
        };
        _body.Add(back);
    }

    private static CatalogPresentation PrepareCatalog(CareerGearPurchaseScreen screen,
        CharacterCareerGearPurchaseCatalog catalog, string query, CultureInfo culture, CancellationToken token)
    {
        // A book variant can contain the entire name of the stock item.
        // Keep both entries and their original Core selections.
        var comparison = culture.CompareInfo;
        var comparer = StringComparer.Create(culture, ignoreCase: true);
        var rows = catalog.Rows
            .Where(row =>
            {
                token.ThrowIfCancellationRequested();
                return comparison.IndexOf(row.Name, query, CompareOptions.IgnoreCase) >= 0;
            })
            .Select(row => (Row: row, Available: CareerGearPurchaseScreen.CanSelect(row)))
            .OrderByDescending(item => item.Available)
            .ThenByDescending(item => comparer.Equals(item.Row.Name, query))
            .ThenByDescending(item => comparison.IsPrefix(item.Row.Name, query, CompareOptions.IgnoreCase))
            .ThenBy(item => item.Row.Name, comparer)
            .ThenBy(item => item.Row.SourceBook, comparer)
            .ToArray();
        token.ThrowIfCancellationRequested();
        return new(screen, catalog, query, culture, rows);
    }

    private async Task<CatalogPresentation> PrepareCatalogAsync(CareerGearPurchaseScreen screen,
        CharacterCareerGearPurchaseCatalog catalog, string query, CultureInfo culture, CancellationToken token)
    {
        // Include opening/reload work in the same bound. Hold the gate until sorting exits,
        // even if its caller stops waiting; never throw cancellation from a comparer.
        await _catalogPreparationGate.WaitAsync(token);
        try { return await Task.Run(() => PrepareCatalog(screen, catalog, query, culture, token), token); }
        finally { _catalogPreparationGate.Release(); }
    }

    private void RequestCatalog(CareerGearPurchaseScreen screen, CharacterCareerGearPurchaseCatalog catalog)
    {
        if (_lifetime is not { IsCancellationRequested: false } lifetime) return;
        var request = new CatalogRequest(screen, catalog, _search, CultureInfo.CurrentCulture,
            lifetime, CaptureAppearanceGeneration());
        if (_catalogRequest != request)
        {
            _catalogRequest = request;
            _catalogPreparationCancellation?.Cancel();
        }
        // One running preparation and one replaceable request, regardless of typing/Find frequency.
        if (_catalogPreparationWork is { IsCompleted: false }) return;
        _catalogPreparationWork = PrepareRequestedCatalogAsync();
        TrackPageWork(_catalogPreparationWork);
    }

    private async Task PrepareRequestedCatalogAsync()
    {
        await Task.Yield(); // Let Refresh finish adding search, progress and Back first.
        while (_catalogRequest is { } request)
        {
            bool Current() => ReferenceEquals(_lifetime, request.Lifetime)
                && !request.Lifetime.IsCancellationRequested && IsCurrentAppearanceGeneration(request.Appearance)
                && ReferenceEquals(_screen, request.Screen) && request.Screen.Input is null && _search == request.Search
                && Navigation.ModalStack.Count == 0 && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this)
                && Coordinator.IsCareerGearPurchaseIdentityCurrent(_entry)
                && Coordinator.IsCareerSocialEntryCurrent(_entry);
            if (!Current())
            {
                if (ReferenceEquals(_catalogRequest, request)) _catalogRequest = null;
                continue;
            }
            using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(request.Lifetime.Token);
            _catalogPreparationCancellation = cancellation;
            try
            {
                var presentation = await PrepareCatalogAsync(request.Screen, request.Catalog,
                    request.Search, request.Culture, cancellation.Token);
                if (cancellation.IsCancellationRequested || !Current()
                    || !ReferenceEquals(_catalogRequest, request) || _search != request.Search) continue;
                _catalogRequest = null;
                _catalogPresentation = presentation;
                // A refresh may have requested a new culture while this continuation was suspended.
                CultureInfo.CurrentCulture = request.Culture;
                Refresh();
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                if (!ReferenceEquals(_catalogRequest, request)) continue;
                _catalogRequest = null;
                if (Current())
                {
                    _screen = null;
                    _catalogLoadFailed = true;
                    Refresh();
                }
            }
            finally { _catalogPreparationCancellation = null; }
        }
    }

    private Entry RenderCatalog(CareerGearPurchaseScreen screen, CharacterCareerGearPurchaseCatalog catalog, Func<bool> currentPage)
    {
        Notice(Text("Choose an item, check its options, then review the cost before confirming."), "sr5-career-gear-catalog-help");
        var search = new Entry
        {
            Text = _search, Placeholder = Text("Find gear"),
            ReturnType = ReturnType.Search, AutomationId = "sr5-career-gear-search"
        };
        _body.Add(search);
        if (screen.PausedDraft is { } draft)
        {
            Action("Resume item draft", "sr5-career-gear-resume-draft", currentPage, _ =>
            {
                if (ReferenceEquals(screen.PausedDraft, draft) && Coordinator.IsCareerSocialEntryCurrent(screen.Entry))
                    screen.Change(draft);
                return Task.CompletedTask;
            });
        }
        View[] resultViews = [];
        search.TextChanged += (_, _) =>
        {
            if (!currentPage() || !_body.Children.Contains(search)) return;
            string query = search.Text?.Trim() ?? "";
            foreach (var view in resultViews) view.IsVisible = query == _search;
            if (_catalogRequest is null) return;
            _search = query;
            _catalogPage = 0;
            RequestCatalog(screen, catalog);
        };
        var find = NativeTheme.SecondaryButton(Text("Find gear"));
        find.AutomationId = "sr5-career-gear-find";
        void SubmitSearch()
        {
            if (!currentPage() || _busy || _lifetime is not { IsCancellationRequested: false }
                || !_body.Children.Contains(search) || !_body.Children.Contains(find)) return;
            _search = search.Text?.Trim() ?? "";
            _catalogPage = 0;
            Refresh();
        }
        search.Completed += (_, _) => SubmitSearch();
        find.Clicked += async (_, _) =>
        {
            SubmitSearch();
            // Retain the async event contract without adding one preparation waiter per tap.
            await Task.CompletedTask;
        };
        _body.Add(find);
        if (_catalogPresentation?.Matches(screen, catalog, _search, CultureInfo.CurrentCulture) != true)
        {
            _catalogPresentation = null;
            // Preserve immediate small-fixture rendering with a strict, one-page work bound.
            if (catalog.Rows.Count <= CatalogPageSize && _catalogRequest is null
                && _lifetime is { IsCancellationRequested: false } lifetime && _catalogPreparationGate.Wait(0))
            {
                try { _catalogPresentation = PrepareCatalog(screen, catalog, _search, CultureInfo.CurrentCulture, lifetime.Token); }
                finally { _catalogPreparationGate.Release(); }
            }
            else
            {
                Notice(Text("Loading the gear catalog…"), "sr5-career-gear-preparing-status");
                _body.Add(new ActivityIndicator { IsRunning = true, HeightRequest = 24,
                    AutomationId = "sr5-career-gear-preparing-progress" });
                RequestCatalog(screen, catalog);
                return search;
            }
        }
        var presentation = _catalogPresentation;
        bool CurrentCatalog() => currentPage() && ReferenceEquals(_catalogPresentation, presentation)
            && presentation.Matches(screen, catalog, search.Text?.Trim() ?? "", CultureInfo.CurrentCulture);
        int resultsStart = _body.Children.Count;
        var rows = _catalogPresentation.Rows;
        int lastPage = Math.Max(0, (rows.Length - 1) / CatalogPageSize);
        _catalogPage = Math.Clamp(_catalogPage, 0, lastPage);
        void AddPageNavigation(string suffix)
        {
            if (_catalogPage > 0)
                Action("Previous results", "sr5-career-gear-previous" + suffix, CurrentCatalog,
                    _ => { _catalogPage--; return Task.CompletedTask; });
            if (_catalogPage < lastPage)
                Action("Next results", "sr5-career-gear-next" + suffix, CurrentCatalog,
                    _ => { _catalogPage++; return Task.CompletedTask; });
        }
        AddPageNavigation("");
        if (rows.Length == 0) Notice(Text("No gear matches this search."), "sr5-career-gear-empty");
        int first = _catalogPage * CatalogPageSize;
        for (int index = first; index < Math.Min(rows.Length, first + CatalogPageSize); index++)
        {
            var (row, available) = rows[index];
            _body.Add(NativeTheme.FieldLabel(row.Name));
            if (!string.IsNullOrWhiteSpace(row.SourceBook)) _body.Add(NativeTheme.Body(row.SourceBook, NativeTheme.Muted));
            if (available)
            {
                Action("Choose item", "sr5-career-gear-select-" + index, CurrentCatalog, _ =>
                {
                    if (Coordinator.SelectCareerGearPurchase(screen, row)) _notice = null;
                    return Task.CompletedTask;
                });
            }
            else
            {
                foreach (string blocker in row.Blockers.DefaultIfEmpty("gear_source_shape_unsupported").Distinct())
                    Notice(CareerGearPurchaseCopy.Blocker(blocker), "sr5-career-gear-item-blocked");
            }
        }
        // A page can be many screens tall. Let the runner continue at either end.
        if (rows.Length - first > 5) AddPageNavigation("-bottom");
        resultViews = _body.Children.Skip(resultsStart).OfType<View>().ToArray();
        if (Content is ScrollView { Handler: not null, ScrollY: > 0 } scroll && currentPage())
            _ = scroll.ScrollToAsync(0, 0, animated: false);
        return search;
    }

    private void RenderOptions(CareerGearPurchaseScreen screen, CareerGearPurchaseInput input, Func<bool> currentPage)
    {
        var row = input.Row;
        _body.Add(NativeTheme.FieldLabel(row.Name));
        Picker? ammunition = null;
        var choices = row.AmmunitionChoices;
        if (choices is not null)
        {
            _body.Add(NativeTheme.FieldLabel(Text("Weapon category (required)")));
            ammunition = new Picker { Title = Text("Choose weapon category"), AutomationId = "sr5-career-gear-ammunition-category" };
            foreach (var choice in choices) ammunition.Items.Add(choice.WeaponCategory);
            ammunition.SelectedIndex = input.Ammunition is null ? -1 : Array.IndexOf(choices.ToArray(), input.Ammunition);
            _body.Add(ammunition);
        }
        Picker? autosoft = null;
        Picker? host = null;
        var autosofts = row.AutosoftChoices;
        var hosts = row.AutosoftHosts;
        if (autosofts is not null && hosts is not null)
        {
            bool weapon = autosofts.FirstOrDefault()?.Kind == CharacterCareerGearPurchaseAutosoftKind.Weapon;
            _body.Add(NativeTheme.FieldLabel(Text(weapon ? "Target weapon (required)" : "Vehicle or drone model (required)")));
            autosoft = new Picker { Title = Text(weapon ? "Choose target weapon" : "Choose vehicle or drone model"),
                AutomationId = "sr5-career-gear-autosoft-choice" };
            foreach (var choice in autosofts) autosoft.Items.Add(CareerGearPurchaseCopy.AutosoftChoice(choice));
            autosoft.SelectedIndex = input.Autosoft is null ? -1 : Array.IndexOf(autosofts.ToArray(), input.Autosoft);
            _body.Add(autosoft);
            _body.Add(NativeTheme.FieldLabel(Text("Owned RCC (required)")));
            host = new Picker { Title = Text("Choose owned RCC"), AutomationId = "sr5-career-gear-autosoft-host" };
            foreach (var device in hosts) host.Items.Add(CareerGearPurchaseCopy.AutosoftHost(device));
            host.SelectedIndex = input.AutosoftHost is null ? -1 : Array.IndexOf(hosts.ToArray(), input.AutosoftHost);
            _body.Add(host);
            Notice(Text("Choose the target and the RCC that will own this new copy. Entry and copy IDs distinguish identical names."),
                "sr5-career-gear-autosoft-help");
        }
        var ratings = row.Ratings!.Values.Where(value => value.Blockers.Count == 0).Select(value => value.Value).ToArray();
        var rating = new Picker { Title = Text("Rating"), AutomationId = "sr5-career-gear-rating" };
        foreach (int value in ratings) rating.Items.Add(value.ToString(CultureInfo.CurrentCulture));
        rating.SelectedIndex = Array.IndexOf(ratings, input.Rating);
        if (ratings.Length != 1 || ratings[0] != 0 || rating.SelectedIndex < 0)
        {
            _body.Add(NativeTheme.FieldLabel(Text("Rating")));
            _body.Add(rating);
        }

        // Keep required choices and the price review in reach on a phone. Opening
        // the limits must not rebuild the form or change the current selection.
        var details = new VerticalStackLayout
        {
            AutomationId = "sr5-career-gear-details", Spacing = 8, IsVisible = false
        };
        void Detail(string text, string id)
        {
            var label = NativeTheme.Body(text, NativeTheme.Muted);
            label.AutomationId = id;
            details.Add(label);
        }
        foreach (var blocked in row.Ratings!.Values.Where(value => value.Blockers.Count != 0))
            foreach (string blocker in blocked.Blockers.Distinct())
                Detail(Sr5CareerFlowStrings.Format("Rating {0}: {1}", blocked.Value, CareerGearPurchaseCopy.Blocker(blocker)), "sr5-career-gear-rating-blocked");
        var descriptor = row.Quantity!;
        var quantity = new Entry { Text = input.Quantity, Keyboard = Keyboard.Numeric,
            IsReadOnly = descriptor.Minimum == descriptor.Maximum, AutomationId = "sr5-career-gear-quantity" };
        string unit = descriptor.Unit switch
        {
            CharacterCareerGearPurchaseQuantityUnit.Nuyen => Text("Nuyen units"),
            CharacterCareerGearPurchaseQuantityUnit.Currency => Text("currency units"),
            CharacterCareerGearPurchaseQuantityUnit.Round => Text("rounds"),
            _ => Text("items")
        };
        _body.Add(NativeTheme.FieldLabel(Sr5CareerFlowStrings.Format("Quantity ({0})", unit)));
        _body.Add(quantity);
        Detail(Sr5CareerFlowStrings.Format("Quantity: {0} to {1}; increment {2}; decimal places {3}.",
            Number(descriptor.Minimum), Number(descriptor.Maximum), Number(descriptor.Increment), descriptor.DecimalPlaces), "sr5-career-gear-quantity-limits");
        if (descriptor.PackageDivisor != 1)
            Notice(Sr5CareerFlowStrings.Format("Units per package: {0}", descriptor.PackageDivisor), "sr5-career-gear-package");
        var markup = new Entry { Text = input.MarkupPercent, Keyboard = Keyboard.Numeric, AutomationId = "sr5-career-gear-markup" };
        _body.Add(NativeTheme.FieldLabel(Text("Markup (%)")));
        _body.Add(markup);
        var limits = row.Options.MarkupPercent;
        Detail(Sr5CareerFlowStrings.Format("Markup: {0}% to {1}%; increment {2}%.",
            Number(limits.Minimum), Number(limits.Maximum), Number(limits.Increment)), "sr5-career-gear-markup-limits");
        var discount = new CheckBox { IsChecked = input.BlackMarketDiscount, AutomationId = "sr5-career-gear-discount" };
        if (row.Options.BlackMarketDiscount.Supported)
        {
            _body.Add(NativeTheme.FieldLabel(Text("Black market discount")));
            _body.Add(discount);
        }
        else Detail(CareerGearPurchaseCopy.Blocker(row.Options.BlackMarketDiscount.Blocker), "sr5-career-gear-discount-blocked");
        foreach (var option in new[] { row.Options.ParentGear, row.Options.StackPurchase }.Where(option => !option.Supported))
            Detail(CareerGearPurchaseCopy.Blocker(option.Blocker), "sr5-career-gear-option-blocked");
        void Changed()
        {
            if (!currentPage() || _busy) return;
            if (_review is { } old) Coordinator.CancelCareerGearPurchase(old);
            _review = null;
            Coordinator.ConfigureCareerGearPurchase(screen, rating.SelectedIndex < 0 ? -1 : ratings[rating.SelectedIndex],
                quantity.Text ?? "", markup.Text ?? "", discount.IsChecked,
                ammunition is { SelectedIndex: >= 0 } ? choices![ammunition.SelectedIndex] : null,
                autosoft is { SelectedIndex: >= 0 } ? autosofts![autosoft.SelectedIndex] : null,
                host is { SelectedIndex: >= 0 } ? hosts![host.SelectedIndex] : null);
        }
        if (ammunition is not null) ammunition.SelectedIndexChanged += (_, _) => Changed();
        if (autosoft is not null) autosoft.SelectedIndexChanged += (_, _) => Changed();
        if (host is not null) host.SelectedIndexChanged += (_, _) => Changed();
        rating.SelectedIndexChanged += (_, _) => Changed();
        quantity.TextChanged += (_, _) => Changed();
        markup.TextChanged += (_, _) => Changed();
        discount.CheckedChanged += (_, _) => Changed();
        Action("Review purchase", "sr5-career-gear-preview", currentPage, async token =>
        {
            if (_review is { } old) Coordinator.CancelCareerGearPurchase(old);
            _review = null;
            long selectionVersion = screen.SelectionVersion;
            // The coordinator owns the workspace gate until the read finishes, even if we leave.
            CareerGearPurchaseQuoteResult result;
            try
            {
                result = await Coordinator.PreviewCareerGearPurchaseAsync(screen, currentPage, token).WaitAsync(token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                if (token.IsCancellationRequested || !currentPage()) return;
                // A failed read dispatched no purchase. Keep only the still-current draft;
                // retrying the price review or reloading the catalog remains explicit.
                if (!ReferenceEquals(_screen, screen) || selectionVersion != screen.SelectionVersion
                    || !Coordinator.IsCareerSocialEntryCurrent(screen.Entry))
                {
                    _screen = null;
                    _notice = CareerGearPurchaseCopy.Blocker("gear_catalog_selection_stale");
                }
                else _notice = CareerGearPurchaseCopy.Blocker(null);
                return;
            }
            if (token.IsCancellationRequested || !currentPage())
            {
                if (result.Review is { } stale) Coordinator.CancelCareerGearPurchase(stale);
                return;
            }
            _review = result.Review;
            _notice = result.Review is null ? CareerGearPurchaseCopy.Blocker(result.Blocker) : null;
        }, isPricePreview: true);
        var toggle = NativeTheme.SecondaryButton(Text("More options"));
        toggle.AutomationId = "sr5-career-gear-toggle-details";
        toggle.Clicked += (_, _) =>
        {
            if (_busy || !currentPage()) return;
            details.IsVisible = !details.IsVisible;
            toggle.Text = Text(details.IsVisible ? "Fewer options" : "More options");
        };
        _body.Add(toggle);
        _body.Add(details);
        Action("Choose another item", "sr5-career-gear-change-item", currentPage, _ =>
        { Coordinator.ClearCareerGearPurchaseSelection(screen); _notice = null; return Task.CompletedTask; });
    }

    private void RenderReview(CareerGearPurchaseReview review, Func<bool> currentPage)
    {
        var quote = review.Preview.Quote;
        var request = review.Preview.Command.Request;
        var contents = CareerGearPurchaseIncludedEquipment.Read(quote.GearXml);
        string purchaseName = contents.PurchaseName ?? quote.Source.Name;
        _body.Add(NativeTheme.FieldLabel(purchaseName));
        Notice(Sr5CareerFlowStrings.Format("Rating {0}; quantity {1}; markup {2}%", request.Rating,
            Number(request.Quantity), Number(request.MarkupPercent)), "sr5-career-gear-confirm-options");
        if (request.Ammunition is { } ammunition)
            Notice(Sr5CareerFlowStrings.Format("Weapon category: {0}; rounds {1}", ammunition.WeaponCategory,
                Number(request.Quantity)), "sr5-career-gear-confirm-ammunition");
        RenderAutosoftSelection(request, quote, "confirm");
        if (request.BlackMarketDiscount) _body.Add(NativeTheme.Body(Text("Black market discount included.")));
        CareerGearPurchaseIncludedEquipment.AddTo(_body, contents, purchaseName, saved: false);
        Notice(Sr5CareerFlowStrings.Format("Base unit cost: {0} Nuyen", Number(quote.UnitCost)), "sr5-career-gear-unit-cost");
        Notice(Sr5CareerFlowStrings.Format("Quoted cost: {0} Nuyen", Number(quote.TotalCost)), "sr5-career-gear-cost");
        Notice(Sr5CareerFlowStrings.Format("Nuyen before purchase: {0}", Number(quote.NuyenBefore)), "sr5-career-gear-balance-before");
        Notice(Sr5CareerFlowStrings.Format("Projected Nuyen after purchase: {0}", Number(quote.NuyenAfter)), "sr5-career-gear-balance-after");
        Notice(Sr5CareerFlowStrings.Format("Expense date: {0}", request.ExpenseDateLocal.ToString("g", CultureInfo.CurrentCulture)), "sr5-career-gear-date");
        Action("Confirm purchase", "sr5-career-gear-confirm", currentPage,
            async token => await CompleteAsync(await Coordinator.ConfirmCareerGearPurchaseAsync(review, currentPage, token), currentPage, token));
        Action("Cancel", "sr5-career-gear-cancel", currentPage, _ =>
        {
            Coordinator.CancelCareerGearPurchase(review);
            _review = null;
            _notice = Text("Purchase canceled. No purchase was sent.");
            return Task.CompletedTask;
        });
    }

    private void RenderSavedPurchase(CharacterCareerGearPurchaseReceipt receipt)
    {
        var quote = receipt.Quote;
        var contents = CareerGearPurchaseIncludedEquipment.Read(quote.GearXml);
        string purchaseName = contents.PurchaseName ?? quote.Source.Name;
        decimal quantity = receipt.Command.Request.Quantity;
        Notice(quantity == 1 ? purchaseName : Sr5CareerFlowStrings.Format("{0} × {1}", Number(quantity), purchaseName),
            "sr5-career-gear-saved-item");
        RenderAutosoftSelection(receipt.Command.Request, quote, "saved");
        if (receipt.Command.Request.Autosoft is not null)
            Notice(Sr5CareerFlowStrings.Format("New autosoft copy: {0}", quote.GearId.ToString("D")), "sr5-career-gear-saved-copy");
        CareerGearPurchaseIncludedEquipment.AddTo(_body, contents, purchaseName, saved: true);
        Notice(Sr5CareerFlowStrings.Format("Paid: {0} Nuyen", Number(quote.TotalCost)), "sr5-career-gear-saved-cost");
        Notice(Sr5CareerFlowStrings.Format("Nuyen after purchase: {0}", Number(quote.NuyenAfter)), "sr5-career-gear-saved-balance");
        if (_completedPurchase is { } completed && !completed.Entry.Owner.Owner.IsLocalSingleUser)
            Notice(PhoneStrings.SavedGearSyncHint(), "sr5-career-gear-saved-sync");
    }

    private void RenderAutosoftSelection(CharacterCareerGearPurchaseRequest request,
        CharacterCareerGearPurchaseQuote quote, string stage)
    {
        if (request.Autosoft is not { } choice || quote.Host is not { } host) return;
        Notice(Sr5CareerFlowStrings.Format(choice.Kind == CharacterCareerGearPurchaseAutosoftKind.Weapon
            ? "Target weapon: {0}" : "Vehicle or drone model: {0}", CareerGearPurchaseCopy.AutosoftChoice(choice)),
            "sr5-career-gear-" + stage + "-autosoft-choice");
        Notice(Sr5CareerFlowStrings.Format("Owned RCC: {0}", CareerGearPurchaseCopy.AutosoftHost(host)),
            "sr5-career-gear-" + stage + "-autosoft-host");
    }

    private async Task CompleteAsync(CareerGearPurchaseResolution? result, Func<bool> currentPage, CancellationToken token)
    {
        if (!currentPage()) return;
        if (result is null)
        {
            _notice = Text("The selection changed. Review a fresh quote before confirming.");
            ShowCatalogWait(_search, _notice);
            await LoadAsync(currentPage, token);
            return;
        }
        _entry = result.Entry;
        _notice = Text(result switch
        {
            { Pending: null, Status: CareerGearPurchaseStatus.Saved, Receipt: not null } => "Gear purchase saved.",
            { Pending: null, Status: CareerGearPurchaseStatus.NotApplied, Receipt: null } => "No purchase was saved.",
            _ => "The purchase result is not yet known. Check its result before starting another purchase."
        });
        if (result is { Pending: null, Status: CareerGearPurchaseStatus.Saved, Receipt: not null })
        {
            _screen = null;
            _catalogPresentation = null;
            _review = null;
            _completedPurchase = result;
            return;
        }
        // Report the lookup outcome immediately, even when rebinding a draft is slow.
        ShowCatalogWait(_search, _notice);
        await LoadAsync(currentPage, token);
    }

    private void Action(string text, string id, Func<bool> currentPage, Func<CancellationToken, Task> action,
        bool isPricePreview = false)
    {
        var button = NativeTheme.SecondaryButton(Text(text));
        button.AutomationId = id;
        button.Clicked += async (_, _) =>
        {
            if (!currentPage() || _busy || _lifetime is null || !_body.Children.Contains(button)) return;
            var token = _lifetime.Token;
            _busy = true;
            _body.IsEnabled = isPricePreview;
            string progressText = Text(id switch
            {
                "sr5-career-gear-confirm" => "Saving reviewed purchase…",
                "sr5-career-gear-recover" => "Checking original purchase receipt…",
                "sr5-career-gear-preview" => "Reviewing purchase cost…",
                _ => "Updating gear shop…"
            });
            string idleText = button.Text;
            button.Text = progressText;
            var status = NativeTheme.Body(progressText, NativeTheme.Text);
            status.AutomationId = "sr5-career-gear-operation-status";
            SemanticProperties.SetDescription(status, progressText);
            var progress = new ActivityIndicator { IsRunning = true, HeightRequest = 24, AutomationId = "sr5-career-gear-progress" };
            try
            {
                await RunAsync(async () =>
                {
                    if (!currentPage()) return;
                    if (isPricePreview)
                    {
                        _body.Clear();
                        _body.Add(status);
                        _body.Add(progress);
                        AddBack(() => _busy && !token.IsCancellationRequested);
                    }
                    else
                    {
                        int feedbackIndex = _body.Children.IndexOf(button) + 1;
                        _body.Children.Insert(feedbackIndex, status);
                        _body.Children.Insert(feedbackIndex + 1, progress);
                    }
                    try { await action(token); }
                    catch (OperationCanceledException) when (token.IsCancellationRequested) { }
                    catch (Exception error) when (error is not OutOfMemoryException)
                    {
                        if (!currentPage()) return;
                        _notice = Text("The purchase result could not be checked. Reopen this page before starting another purchase.");
                        ShowCatalogWait(_search, _notice);
                        await LoadAsync(currentPage, token);
                    }
                });
            }
            finally
            {
                button.Text = idleText;
                progress.IsRunning = false;
                _body.Children.Remove(status);
                _body.Children.Remove(progress);
                if (_lifetime?.Token == token)
                {
                    _busy = false;
                    _body.IsEnabled = true;
                }
            }
        };
        _body.Add(button);
    }

    private void Notice(string text, string id)
    {
        var label = NativeTheme.Body(text, NativeTheme.Muted);
        label.AutomationId = id;
        _body.Add(label);
    }
}
