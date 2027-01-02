using System.Globalization;
using Chummer.Contracts.Characters;

namespace Chummer.Android.Native;

public sealed class CareerSpiritFetteringPage : NativePageBase
{
    private CareerSocialEntry _entry;
    private readonly Guid? _selectedSpirit;
    private readonly VerticalStackLayout _body = new() { Padding = new Thickness(20, 18, 20, 40), Spacing = 14 };
    private CareerSpiritFetteringScreen? _screen;
    private CareerSpiritFetteringReview? _review;
    private CancellationTokenSource? _lifetime;
    private CancellationTokenSource? _operation;
    private string? _notice;
    private string? _settledNotice;
    private bool _busy;
    private bool _reloadRequired;
    private long _render;
    private int _identityEnded;
    private readonly ActivityIndicator _activity = new() { IsVisible = false };
    private readonly Label _activityText = NativeTheme.Body("");
    internal CareerSpiritFetteringPage(RunnerSessionCoordinator coordinator, CareerSocialEntry entry, Guid? selectedSpirit = null) : base(coordinator)
    {
        _entry = entry; _selectedSpirit = selectedSpirit;
        Title = Text("Career · Spirits and sprites"); AutomationId = "sr5-career-spirit-fettering-page";
        _activity.AutomationId = "sr5-career-spirit-fettering-saving";
        _activityText.AutomationId = "sr5-career-spirit-fettering-saving-status";
        Content = new ScrollView { Content = new VerticalStackLayout
        {
            Children = { _body, _activity, _activityText }
        } };
    }
    private static string Text(string text) => Sr5CareerFlowStrings.Text(text);
    internal static string NotStartedNotice => Text("Couldn't start this change. Check free space and unfinished spirit or sprite changes.");
    private Func<bool> CurrentPage()
    {
        long appearance = CaptureAppearanceGeneration(), render = _render;
        return () => IsCurrentAppearanceGeneration(appearance) && render == _render
            && Volatile.Read(ref _identityEnded) == 0
            && Coordinator.IsCareerSpiritFetteringIdentityCurrent(_entry) && Navigation.ModalStack.Count == 0
            && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this);
    }
    protected override void OnAppearing()
    {
        Coordinator.Changed += OnContextChanged;
        OnContextChanged(this, EventArgs.Empty);
        base.OnAppearing();
    }
    private void OnContextChanged(object? sender, EventArgs args)
    {
        if (Coordinator.IsCareerSpiritFetteringIdentityCurrent(_entry))
        {
            // Normal refresh waits for the action. Do not retain a visible
            // result if a different saved revision arrives during the read.
            var receipt = _settledNotice;
            if (receipt is null || Coordinator.IsCareerSocialEntryCurrent(_entry)) return;
            long appearance = CaptureAppearanceGeneration();
            void RetireResult()
            {
                if (!IsCurrentAppearanceGeneration(appearance) || !ReferenceEquals(receipt, _settledNotice)) return;
                _operation?.Cancel();
                _settledNotice = null; _screen = null; _notice = null;
                Refresh();
            }
            if (Dispatcher.IsDispatchRequired) Dispatcher.Dispatch(RetireResult);
            else RetireResult();
            return;
        }
        Interlocked.Exchange(ref _identityEnded, 1);
        void ClearPreviousRunner()
        {
            _operation?.Cancel();
            if (_review is { } review) Coordinator.CancelCareerSpiritFettering(review);
            _review = null; _screen = null; _notice = _settledNotice = null; _reloadRequired = false;
            _activity.IsVisible = _activity.IsRunning = false;
            _activityText.Text = "";
            SemanticProperties.SetDescription(_activity, "");
            SemanticProperties.SetDescription(_activityText, "");
            Refresh();
        }
        if (Dispatcher.IsDispatchRequired) Dispatcher.Dispatch(ClearPreviousRunner);
        else ClearPreviousRunner();
    }
    protected override async Task PrepareForAppearanceRefreshAsync(CancellationToken token)
    {
        _lifetime?.Cancel(); _lifetime?.Dispose(); _lifetime = new();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, _lifetime.Token);
        // Appearance can precede navigation-stack promotion; actions still require CurrentPage().
        long appearance = CaptureAppearanceGeneration(), render = _render;
        bool CurrentLoad() => IsCurrentAppearanceGeneration(appearance) && render == _render
            && Volatile.Read(ref _identityEnded) == 0
            && Coordinator.IsCareerSpiritFetteringIdentityCurrent(_entry);
        await ReloadScreenAsync(CurrentLoad, linked.Token);
    }
    protected override void OnDisappearing()
    {
        Coordinator.Changed -= OnContextChanged;
        _operation?.Cancel(); _lifetime?.Cancel(); _lifetime?.Dispose(); _lifetime = null;
        if (_review is { } review) Coordinator.CancelCareerSpiritFettering(review);
        _review = null; _screen = null; _notice = _settledNotice = null; _reloadRequired = false;
        _body.Clear();
        _activity.IsVisible = _activity.IsRunning = false;
        _activityText.Text = "";
        SemanticProperties.SetDescription(_activity, "");
        SemanticProperties.SetDescription(_activityText, "");
        base.OnDisappearing();
    }
    protected override void Refresh()
    {
        _render++; var current = CurrentPage(); _body.Clear(); _body.Add(NativeTheme.Title(Title));
        if (Volatile.Read(ref _identityEnded) != 0 || !Coordinator.IsCareerSpiritFetteringIdentityCurrent(_entry))
        {
            _notice = _settledNotice = null;
            Notice(PhoneStrings.Get("SpiritFetteredChanged", "The runner or account changed. Reopen Spirits and sprites. Check any previous save before trying again."),
                "sr5-career-spirit-fettering-unavailable");
            return;
        }
        bool valid = Coordinator.IsCareerSocialEntryCurrent(_entry);
        if (!valid) _settledNotice = null;
        if ((_settledNotice ?? _notice) is { } message) Notice(message, "sr5-career-spirit-fettering-notice");
        if (valid && _settledNotice is not null && (_screen is null || _screen.Blocker is not null))
        {
            if (!_busy)
            {
                if (_notice is not null) Notice(_notice, "sr5-career-spirit-fettering-list-status");
                AddAction("Reload catalog", "sr5-career-spirit-fettering-reload", current, ReloadSettledChoicesAsync);
            }
        }
        else if (!valid || (_screen is null && !_reloadRequired))
        {
            Notice(Text("Fettering is unavailable. Reopen this saved runner to check its state."), "sr5-career-spirit-fettering-unavailable");
        }
        else if (_reloadRequired || _screen?.Pending is not null)
        {
            if (!_reloadRequired)
                Notice(Text("A fettering result is pending. Check the original operation before making another change."), "sr5-career-spirit-fettering-pending");
            AddAction("Check spirit bond", "sr5-career-spirit-fettering-recover", current, async token =>
            {
                if (_reloadRequired)
                {
                    await ReloadScreenAsync(current, token);
                    if (!current() || token.IsCancellationRequested || _reloadRequired) return;
                    _notice = null;
                }
                if (_screen?.Pending is not null)
                    await CompleteAsync(await Coordinator.RecoverCareerSpiritFetteringAsync(_screen, current, token), current, token);
            });
        }
        else if (_review is { } review)
        {
            var q = review.Preview.Quote;
            Notice(q.Name + " · " + q.State.EntityType + " · " + q.State.Force.ToString(CultureInfo.CurrentCulture), "sr5-career-spirit-fettering-review");
            Notice(Text(review.Preview.Command.Request.Fettered ? (q.State.EntityType == "Sprite" ? "Make Sprite Pet" : "Fetter Spirit") : "Unfetter"), "sr5-career-spirit-fettering-target");
            Notice(string.Format(CultureInfo.CurrentCulture, Text("Karma: {0} → {1} (cost {2})."), q.KarmaBefore, q.KarmaAfter, q.KarmaCost), "sr5-career-spirit-fettering-cost");
            Notice(Text(q.State.EntityType == "Sprite" ? "Sprite Pet does not change MAG."
                : review.Preview.Command.Request.Fettered ? "Fettering adds the Spirit MAG −1 improvement." : "Unfettering removes the Spirit MAG improvement. No Karma is refunded."), "sr5-career-spirit-fettering-effects");
            AddAction("Confirm fettering change", "sr5-career-spirit-fettering-confirm", current, async token =>
            {
                _review = null; _notice = null; _reloadRequired = true;
                await CompleteAsync(await Coordinator.ConfirmCareerSpiritFetteringAsync(review, current, token), current, token);
            });
            var cancel = NativeTheme.SecondaryButton(Text("Cancel review")); cancel.AutomationId = "sr5-career-spirit-fettering-cancel";
            cancel.Clicked += (_, _) => { if (current() && !_busy) { Coordinator.CancelCareerSpiritFettering(review); _review = null; Refresh(); } };
            _body.Add(cancel);
        }
        else if (_screen is not { } screen || screen.Blocker is not null)
        {
            Notice(Text("The saved entity, selected settings, or effect authority could not be verified. No change was submitted."), "sr5-career-spirit-fettering-blocker");
        }
        else
        {
            var rows = screen.Spirits?.Where(x => _selectedSpirit is null || x.SpiritId == _selectedSpirit).ToArray() ?? [];
            if (rows.Length == 0) Notice(Text("No owned Spirit or Sprite is available."), "sr5-career-spirit-fettering-empty");
            foreach (var row in rows)
            {
                var selected = row;
                Notice(row.Name + " · " + row.EntityType, "spirit-fettering-name-" + row.SpiritId.ToString("N"));
                AddAction(row.Fettered ? "Review unfettering" : row.EntityType == "Sprite" ? "Review Sprite Pet" : "Review Spirit fettering",
                    "spirit-fettering-review-" + row.SpiritId.ToString("N"), current, async token =>
                    {
                        _settledNotice = null;
                        var result = await Coordinator.PreviewCareerSpiritFetteringAsync(screen, selected, current, token);
                        if (!current() || token.IsCancellationRequested) return;
                        _review = result?.Review;
                        _notice = _review is null
                            ? Text("The saved entity, selected settings, or effect authority could not be verified. No change was submitted.")
                            : null;
                    });
            }
        }
        var stop = NativeTheme.SecondaryButton(Text("Stop waiting")); stop.AutomationId = "sr5-career-spirit-fettering-stop";
        stop.IsVisible = _busy;
        stop.Clicked += (_, _) => { if (current()) _operation?.Cancel(); }; _body.Add(stop);
        var close = NativeTheme.SecondaryButton(PhoneStrings.Get("CommonClose", "Close"));
        close.AutomationId = "sr5-career-spirit-fettering-close";
        close.Clicked += async (_, _) => { if (current()) { _operation?.Cancel(); await Navigation.PopAsync(); } }; _body.Add(close);
    }
    private void Notice(string message, string id) => _body.Add(new Label { Text = message, AutomationId = id });
    private void AddAction(string label, string id, Func<bool> current, Func<CancellationToken, Task> action)
    {
        var button = NativeTheme.SecondaryButton(Text(label)); button.AutomationId = id; button.IsEnabled = !_busy;
        button.Clicked += async (_, _) => await RunAsync(async () =>
        {
            if (!current() || _busy || _lifetime is null) return;
            _busy = true; button.IsEnabled = false;
            Button? stop = null;
            foreach (var control in _body.Children.OfType<Button>())
            {
                if (control.AutomationId == "sr5-career-spirit-fettering-stop") stop = control;
                else if (control.AutomationId != "sr5-career-spirit-fettering-close") control.IsEnabled = false;
            }
            if (stop is not null) stop.IsVisible = true;
            string progress = id switch
            {
                "sr5-career-spirit-fettering-confirm" => PhoneStrings.Get("SpiritFetteredSaving", "Saving Fettered/Pet state…"),
                "sr5-career-spirit-fettering-reload" => Text("Loading…"),
                _ => PhoneStrings.Get("SpiritFetteredChecking", "Checking the saved spirit or sprite…")
            };
            ShowProgress(progress);
            using var operation = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token); _operation = operation;
            try
            {
                try { Microsoft.Maui.Accessibility.SemanticScreenReader.Default.Announce(progress); }
                catch (NotImplementedException) { }
                catch (FeatureNotSupportedException) { }
                await Task.Yield();
                if (current() && !operation.IsCancellationRequested) await action(operation.Token);
            }
            catch (OperationCanceledException) when (operation.IsCancellationRequested)
            {
                if (current() && _reloadRequired)
                    _notice ??= Text("The result could not be checked. Reopen this page to recover the original operation.");
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                if (current())
                {
                    if (_reloadRequired)
                        _notice ??= Text("The result could not be checked. Reopen this page to recover the original operation.");
                    else _notice = Text(_screen?.Pending is not null
                        ? "The result could not be checked. Reopen this page to recover the original operation."
                        : "The saved entity, selected settings, or effect authority could not be verified. No change was submitted.");
                }
            }
            finally
            {
                _busy = false; _operation = null;
                if (stop is not null) stop.IsVisible = false;
                _activity.IsVisible = _activity.IsRunning = false;
                _activityText.Text = "";
                SemanticProperties.SetDescription(_activity, "");
                SemanticProperties.SetDescription(_activityText, "");
            }
        });
        _body.Add(button);
    }
    private void ShowProgress(string message)
    {
        _activityText.Text = message;
        SemanticProperties.SetDescription(_activity, message);
        SemanticProperties.SetDescription(_activityText, message);
        _activity.IsVisible = _activity.IsRunning = true;
    }

    private async Task ReloadScreenAsync(Func<bool> current, CancellationToken token)
    {
        var screen = await Coordinator.LoadCareerSpiritFetteringAsync(_entry, current, token);
        if (!current() || token.IsCancellationRequested) return;
        if (screen is not null) _entry = screen.Entry;
        _screen = screen;
        _reloadRequired = screen is null;
    }
    private async Task CompleteAsync(CareerSpiritFetteringResolution? result, Func<bool> current, CancellationToken token)
    {
        if (!current()) return;
        // Confirm consumes the issued review even when its reply is canceled or
        // missing. Reload the journal so recovery cannot reuse that confirmation.
        _review = null;
        if (result is null || token.IsCancellationRequested && result.Status != CareerSpiritFetteringStatus.Pending)
        {
            _notice = Text("The result could not be checked. Reopen this page to recover the original operation.");
            return;
        }
        if (_lifetime is not { IsCancellationRequested: false } lifetime
            || result.Entry.Owner != _entry.Owner || !result.Entry.Runner.SameSelection(_entry.Runner)
            || !Coordinator.IsCareerSocialEntryCurrent(result.Entry)) return;
        bool rebound = result.Status == CareerSpiritFetteringStatus.Pending && result.Entry != _entry;
        _entry = result.Entry;
        _settledNotice = result.Status switch
        {
            CareerSpiritFetteringStatus.NotApplied => Text("The original operation was not applied. A new review is required."),
            CareerSpiritFetteringStatus.Saved when result.Receipt is { NeverApplied: false, Quote: { } quote }
                => string.Format(CultureInfo.CurrentCulture, Text("Saved. Karma: {0}."), quote.KarmaAfter),
            _ => null
        };
        if (_settledNotice is not null)
        {
            // The journal has settled. Retire Confirm and Recover before
            // waiting on the independent list read for the saved revision.
            _screen = null; _notice = null; _reloadRequired = false;
            ShowProgress(Text("Loading…"));
            Refresh();
            await ReloadSettledChoicesAsync(token);
            return;
        }
        if (rebound) _reloadRequired = true;
        _notice = result.Status == CareerSpiritFetteringStatus.NotStarted ? NotStartedNotice
            : Text("A fettering result is pending. Check the original operation before making another change.");
        // A post-load entry needs a newly admitted pending screen even when
        // Stop waiting canceled the operation. This read never resolves it.
        if (_reloadRequired && current() && (rebound || !token.IsCancellationRequested))
            await ReloadScreenAsync(current, rebound ? lifetime.Token : token);
    }

    private async Task ReloadSettledChoicesAsync(CancellationToken token)
    {
        var current = CurrentPage();
        var entry = _entry;
        bool CanRead() => current() && !token.IsCancellationRequested && Coordinator.IsCareerSocialEntryCurrent(entry);
        if (!CanRead() || _settledNotice is null) return;

        async Task<CareerSpiritFetteringScreen?> ReadAsync()
        {
            try { return await Coordinator.LoadCareerSpiritFetteringAsync(entry, CanRead, token); }
            catch (Exception error) when (error is not OutOfMemoryException) { return null; }
        }

        // List is synchronous inside the workspace gate. A stopped waiter
        // must never publish its late result or clear a pending operation.
        try
        {
            var next = await ReadAsync().WaitAsync(token);
            if (!CanRead()) return;
            _screen = next?.Entry == entry ? next : null;
            if (_screen?.Pending is not null) _settledNotice = null;
            _notice = _screen is null || _screen.Blocker is not null ? Text("Choices could not be loaded.") : null;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            if (current()) _notice = Text("Loading canceled. Retry when you are ready.");
        }
    }
}
