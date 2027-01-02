using System.Globalization;
using Chummer.Contracts.Characters;

namespace Chummer.Android.Native;

public sealed class CareerMartialAcquisitionPage : NativePageBase
{
    private CareerSocialEntry _entry;
    private readonly VerticalStackLayout _body = new() { Padding = new Thickness(20, 18, 20, 40), Spacing = 14 };
    private readonly List<Button> _actions = [];
    private readonly ActivityIndicator _progress = new() { AutomationId = "sr5-career-martial-busy" };
    private readonly Label _progressText = new() { AutomationId = "sr5-career-martial-progress" };
    private Button? _stopWaiting;
    private CareerMartialAcquisitionScreen? _screen;
    private CareerMartialAcquisitionReview? _review;
    private CharacterCareerMartialAcquisitionKind? _kind;
    private Guid? _parent;
    private CancellationTokenSource? _lifetime;
    private CancellationTokenSource? _operation;
    private string? _notice;
    private string? _settledNotice;
    private bool _busy;
    private long _render;

    internal CareerMartialAcquisitionPage(RunnerSessionCoordinator coordinator, CareerSocialEntry entry) : base(coordinator)
    {
        _entry = entry;
        Title = Text(Sr5CareerWizardPhoneCatalog.MartialArts.Title);
        AutomationId = "sr5-career-martial-page";
        Content = new ScrollView { Content = _body };
        ShowLoading();
    }

    private static string Text(string text) => Sr5CareerFlowStrings.Text(text);
    private void ShowLoading()
    {
        _render++; _screen = null; _notice = null; _actions.Clear(); _body.Clear();
        _body.Add(NativeTheme.Title(Title));
        _body.Add(new ActivityIndicator { IsRunning = true, IsVisible = true, AutomationId = "sr5-career-martial-loading-busy" });
        Notice(Text("Loading…"), "sr5-career-martial-loading");
    }

    protected override void OnAppearing()
    {
        ShowLoading();
        Coordinator.Changed += OnRunnerChanged;
        base.OnAppearing();
    }

    private void OnRunnerChanged(object? sender, EventArgs args)
    {
        // Normal page refresh waits for the action to finish. A visible
        // receipt must disappear as soon as its saved selection changes.
        string? receipt = _settledNotice;
        if (receipt is null || Coordinator.IsCareerSocialEntryCurrent(_entry)) return;
        long appearance = CaptureAppearanceGeneration();
        void RetireResult()
        {
            if (!IsCurrentAppearanceGeneration(appearance) || !ReferenceEquals(receipt, _settledNotice)) return;
            _operation?.Cancel();
            _settledNotice = null;
            _screen = null;
            Refresh();
        }
        if (Dispatcher.IsDispatchRequired) Dispatcher.Dispatch(RetireResult);
        else RetireResult();
    }

    private Func<bool> CurrentPage()
    {
        var visible = VisiblePage();
        return () => visible() && Coordinator.IsCareerMartialAcquisitionIdentityCurrent(_entry);
    }

    private Func<bool> VisiblePage()
    {
        long appearance = CaptureAppearanceGeneration(), render = _render;
        return () => IsCurrentAppearanceGeneration(appearance) && render == _render
            && Navigation.ModalStack.Count == 0
            && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this);
    }

    protected override async Task PrepareForAppearanceRefreshAsync(CancellationToken token)
    {
        _lifetime?.Cancel(); _lifetime?.Dispose(); _lifetime = new();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, _lifetime.Token);
        long appearance = CaptureAppearanceGeneration(), render = _render;
        bool CurrentLoad() => IsCurrentAppearanceGeneration(appearance) && render == _render
            && Coordinator.IsCareerMartialAcquisitionIdentityCurrent(_entry);
        _screen = null;
        try
        {
            // A departed receipt check may have refreshed this selection's saved revision.
            if (CurrentLoad() && Coordinator.CaptureCareerSocialEntry() is { } fresh
                && fresh.Owner == _entry.Owner && fresh.Runner.SameSelection(_entry.Runner))
                _entry = fresh;
            var screen = await Coordinator.LoadCareerMartialAcquisitionAsync(_entry, CurrentLoad, linked.Token);
            if (CurrentLoad() && !linked.IsCancellationRequested) _screen = screen;
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        { if (CurrentLoad()) _notice = Text("Martial arts could not be loaded. Reopen this saved runner and try again."); }
    }

    protected override void OnDisappearing()
    {
        Coordinator.Changed -= OnRunnerChanged;
        _settledNotice = null;
        _operation?.Cancel(); _lifetime?.Cancel(); _lifetime?.Dispose(); _lifetime = null;
        if (_review is { } review) Coordinator.CancelCareerMartialAcquisition(review);
        _review = null; _screen = null; _notice = null;
        base.OnDisappearing();
    }

    protected override void Refresh()
    {
        _render++;
        var current = CurrentPage();
        _body.Clear(); _actions.Clear(); _body.Add(NativeTheme.Title(Title));
        _body.Add(_progress); _body.Add(_progressText);
        SetBusy(_busy, _progressText.Text ?? Text("Working…"));
        bool valid = Coordinator.IsCareerSocialEntryCurrent(_entry);
        if (valid && (_settledNotice ?? _notice) is { } message)
            Notice(message, "sr5-career-martial-notice");
        if (valid && _settledNotice is not null && (_screen is null || _screen.Blocker is not null))
        {
            if (!_busy)
            {
                if (_notice is not null) Notice(_notice, "sr5-career-martial-catalog-status");
                AddAction("Reload catalog", "sr5-career-martial-reload", "Loading…", current, ReloadCatalogAsync);
            }
        }
        else if (!valid || _screen is null)
            Notice(Text("Martial arts are unavailable. Reopen this saved runner to check its state."), "sr5-career-martial-unavailable");
        else if (_screen.Pending is not null)
        {
            Notice(Text("A learning result is pending. Check the saved result before making another change."), "sr5-career-martial-pending");
            AddAction("Check martial arts training", "sr5-career-martial-recover", "Checking martial arts training…", current, async token =>
                await CompleteAsync(await Coordinator.RecoverCareerMartialAcquisitionAsync(_screen, current, token), current, token));
        }
        else if (_review is { } review)
            AddReview(review, current);
        else if (_screen.Blocker is not null)
            Notice(Text("Martial arts could not be checked with this runner's current rules and sources. Reopen the saved runner and try again."), "sr5-career-martial-blocker");
        else
            AddCatalog(current);

        var stop = NativeTheme.SecondaryButton(Text("Stop waiting")); stop.AutomationId = "sr5-career-martial-stop";
        _stopWaiting = stop; stop.IsVisible = _busy;
        stop.Clicked += (_, _) => { if (current()) _operation?.Cancel(); }; _body.Add(stop);
        var close = NativeTheme.SecondaryButton(PhoneStrings.Get("CommonClose", "Close"));
        close.AutomationId = "sr5-career-martial-close";
        var visible = VisiblePage();
        close.Clicked += async (_, _) => { if (visible()) { _operation?.Cancel(); await Navigation.PopAsync(); } };
        _body.Add(close);
    }

    private void AddCatalog(Func<bool> current)
    {
        var rows = _screen!.Catalog ?? [];
        AddChoice("Learn an art", "sr5-career-martial-art", current, () => { _kind = CharacterCareerMartialAcquisitionKind.Art; _parent = null; });
        AddChoice("Learn a technique", "sr5-career-martial-technique", current, () => { _kind = CharacterCareerMartialAcquisitionKind.Technique; _parent = null; });
        if (_kind is null)
        {
            Notice(Text("Choose an art or a technique. Review its cost before you confirm."), "sr5-career-martial-choose");
            return;
        }
        var choices = rows.Where(x => x.Kind == _kind).ToArray();
        if (_kind == CharacterCareerMartialAcquisitionKind.Technique && _parent is null)
        {
            Notice(Text("Choose the art for this technique."), "sr5-career-martial-choose-parent");
            var parents = choices.Where(x => x.IsAvailable && x.ParentArtId is not null).GroupBy(x => x.ParentArtId!.Value).ToArray();
            if (parents.Length == 0)
                Notice(Text("No owned art has an available technique with the current rules and Karma."), "sr5-career-martial-empty");
            foreach (var group in parents)
            {
                Guid parent = group.Key;
                AddChoice(group.First().ParentName, "sr5-career-martial-parent-" + parent.ToString("N"), current, () => _parent = parent);
            }
            return;
        }
        if (_kind == CharacterCareerMartialAcquisitionKind.Technique)
            choices = choices.Where(x => x.ParentArtId == _parent).ToArray();
        if (choices.Length == 0)
            Notice(Text("No entries are available for this selection."), "sr5-career-martial-empty");
        foreach (var row in choices)
        {
            var selected = row;
            string id = row.SourceId.ToString("N") + (row.ParentArtId is { } parent ? "-" + parent.ToString("N") : "");
            Notice(row.Name + " · " + row.Book + " " + row.Page, "sr5-career-martial-entry-" + id);
            if (!row.IsAvailable)
            {
                Notice(Text("Unavailable with this runner's current rules, training or Karma."), "sr5-career-martial-unavailable-" + id);
                continue;
            }
            if (row.KarmaCost is { } cost)
                Notice(string.Format(CultureInfo.CurrentCulture, Text("Cost: {0} Karma."), cost), "sr5-career-martial-price-" + id);
            AddAction("Review " + row.Name, "sr5-career-martial-review-" + id, "Checking learning…", current, async token =>
            {
                var result = await Coordinator.PreviewCareerMartialAcquisitionAsync(_screen!, selected, current, token);
                if (!current() || token.IsCancellationRequested) return;
                _review = result?.Review;
                if (_review is null) _notice = Text("This choice is no longer available. Check the current catalog and review again. No learning was submitted.");
            });
        }
    }

    private void AddReview(CareerMartialAcquisitionReview review, Func<bool> current)
    {
        var q = review.Preview.Quote;
        Notice(q.Name, "sr5-career-martial-review-name");
        if (q.Kind == CharacterCareerMartialAcquisitionKind.Technique)
            Notice(q.ParentName, "sr5-career-martial-review-parent");
        Notice(Text("Available for this saved runner. Confirming will learn this selection."), "sr5-career-martial-eligible");
        Notice(string.Format(CultureInfo.CurrentCulture, Text("Karma: {0} → {1} (cost {2})."), q.KarmaBefore, q.KarmaAfter, q.KarmaCost), "sr5-career-martial-cost");
        Notice(q.Book + " " + q.Page, "sr5-career-martial-source");
        if (q.Effects.Count == 0)
            Notice(Text("This selection will be added to your martial arts."), "sr5-career-martial-effect");
        foreach (var effect in q.Effects)
            Notice(CareerMartialAcquisitionModel.EffectText(effect), "sr5-career-martial-effect");
        AddAction("Confirm learning", "sr5-career-martial-confirm", "Saving learning…", current, async token =>
        {
            _review = null;
            await CompleteAsync(await Coordinator.ConfirmCareerMartialAcquisitionAsync(review, current, token), current, token);
        });
        AddChoice("Cancel review", "sr5-career-martial-cancel", current, () =>
        { Coordinator.CancelCareerMartialAcquisition(review); _review = null; });
    }

    private void Notice(string message, string id) => _body.Add(new Label { Text = message, AutomationId = id });
    private void SetBusy(bool busy, string message)
    {
        _busy = busy; _progress.IsRunning = busy; _progress.IsVisible = busy;
        _progressText.Text = message; _progressText.IsVisible = busy;
        if (_stopWaiting is { } stop) stop.IsVisible = busy;
        foreach (var button in _actions) button.IsEnabled = !busy;
    }
    private void AddChoice(string label, string id, Func<bool> current, Action choose)
    {
        var button = NativeTheme.SecondaryButton(Text(label)); button.AutomationId = id; button.IsEnabled = !_busy;
        button.Clicked += async (_, _) =>
        {
            if (!current() || _busy) return;
            await RunAsync(() =>
            {
                if (current() && !_busy) { _settledNotice = null; _notice = null; choose(); }
                return Task.CompletedTask;
            });
        };
        _actions.Add(button); _body.Add(button);
    }
    private void AddAction(string label, string id, string progress, Func<bool> current, Func<CancellationToken, Task> action)
    {
        var button = NativeTheme.SecondaryButton(Text(label)); button.AutomationId = id; button.IsEnabled = !_busy;
        button.Clicked += async (_, _) =>
        {
            if (!current() || _busy || _lifetime is null) return;
            await RunAsync(async () =>
            {
                if (!current() || _busy || _lifetime is null) return;
                // Update existing controls without replacing the render that admitted this operation.
                if (_screen is { Blocker: null }) _settledNotice = null;
                SetBusy(true, Text(progress)); _notice = null;
                button.Text = Text(progress);
                if (_stopWaiting is { } stop)
                {
                    _body.Remove(stop);
                    _body.Insert(_body.Children.IndexOf(button) + 1, stop);
                }
                using var operation = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token); _operation = operation;
                bool preview = _screen is { Pending: null, Catalog: not null, Blocker: null } && _review is null;
                try { await action(operation.Token); }
                catch (OperationCanceledException) when (operation.IsCancellationRequested) { }
                catch (Exception error) when (error is not OutOfMemoryException)
                { if (current()) _notice = Text("The result could not be checked. Reopen Martial Arts to check the saved result before trying again."); }
                finally
                {
                    // Stopping a preview leaves its previously admitted choices intact.
                    // Confirm and Recover still require the journal check below.
                    if (current() && _review is null && _settledNotice is null
                        && !(preview && operation.IsCancellationRequested)
                        && _lifetime is { IsCancellationRequested: false } lifetime)
                    {
                        // A stopped receipt check may already have refreshed the saved revision.
                        // Rebind only this live selection; recovery still owns the pending command.
                        if (Coordinator.CaptureCareerSocialEntry() is { } fresh && fresh.Owner == _entry.Owner
                            && fresh.Runner.SameSelection(_entry.Runner) && current())
                            _entry = fresh;
                        _screen = null;
                        try
                        {
                            var next = await Coordinator.LoadCareerMartialAcquisitionAsync(_entry, current, lifetime.Token);
                            if (current() && !lifetime.IsCancellationRequested) _screen = next;
                        }
                        catch (Exception error) when (error is not OutOfMemoryException) { }
                    }
                    button.Text = Text(label);
                    SetBusy(false, Text(progress)); _operation = null;
                }
            });
        };
        _actions.Add(button); _body.Add(button);
    }
    private async Task CompleteAsync(CareerMartialAcquisitionResolution? result, Func<bool> current, CancellationToken token)
    {
        if (!current() || result is null || (token.IsCancellationRequested && result.Status == CareerMartialAcquisitionStatus.Pending)) return;
        _entry = result.Entry; _review = null;
        _settledNotice = result.Status == CareerMartialAcquisitionStatus.NotApplied
            ? Text("The original learning was not applied. Review again before confirming.")
            : result.Status == CareerMartialAcquisitionStatus.Saved && result.Receipt is { NeverApplied: false, Quote: { } quote }
                ? string.Format(CultureInfo.CurrentCulture, Text("Saved {0}. Karma: {1}."), quote.Name, quote.KarmaAfter)
                : null;
        if (_settledNotice is null)
        {
            _notice = Text("A learning result is pending. Check the saved result before making another change.");
            return;
        }

        // Retire Confirm and Recover before waiting on a separate read.
        _screen = null;
        SetBusy(true, Text("Loading…"));
        Refresh();
        await ReloadCatalogAsync(token);
    }

    private async Task ReloadCatalogAsync(CancellationToken token)
    {
        var current = CurrentPage();
        var entry = _entry;
        bool CanRead() => current() && !token.IsCancellationRequested && Coordinator.IsCareerSocialEntryCurrent(entry);
        if (!CanRead()) return;

        async Task<CareerMartialAcquisitionScreen?> ReadAsync()
        {
            try { return await Coordinator.LoadCareerMartialAcquisitionAsync(entry, CanRead, token); }
            catch (Exception error) when (error is not OutOfMemoryException) { return null; }
        }

        // List is synchronous. Stop can end the wait while the coordinator
        // finishes the read under its workspace gate. A late read cannot render.
        try
        {
            var screen = await ReadAsync().WaitAsync(token);
            if (!CanRead()) return;
            if (screen?.Entry == entry) _screen = screen;
            if (_screen is null || _screen.Blocker is not null)
                _notice = Text("Choices could not be loaded.");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            if (current()) _notice = Text("Loading canceled. Retry when you are ready.");
        }
    }
}
