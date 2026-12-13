using Chummer.Contracts.Characters;
using Chummer.Presentation.Overview;

namespace Chummer.Android.Native;

internal sealed class Sr6CareerAttributePage : NativePageBase
{
    private readonly CharacterOverviewState _entry;
    private readonly VerticalStackLayout _body = new() { Padding = new Thickness(20, 18, 20, 40), Spacing = 14 };
    private Sr6CareerAttributeScreen? _screen;
    private Sr6CareerAttributeReview? _review;
    private Sr6CareerAttributeResolution? _result;
    private bool _busy;
    private long _render;

    internal Sr6CareerAttributePage(RunnerSessionCoordinator coordinator) : base(coordinator)
    {
        _entry = coordinator.State;
        Title = Copy("Title");
        AutomationId = "sr6-career-attribute-page";
        Content = new ScrollView { Content = _body };
    }

    internal static string Copy(string key) => CreationAllocationStrings.Get("Sr6.CareerAttribute." + key, key);
    private bool OwnerVisible => Coordinator.IsSr6CareerAttributeOwnerVisible(new(_entry, [], null));

    protected override async Task PrepareForAppearanceRefreshAsync(CancellationToken cancellationToken)
    {
        long appearance = CaptureAppearanceGeneration();
        Coordinator.Changed -= OnViewChanged;
        Coordinator.Changed += OnViewChanged;
        if (!OwnerVisible) { RetireDisplay(); return; }
        _review = null;
        var screen = await Coordinator.LoadSr6CareerAttributesAsync(Coordinator.State,
            () => OwnerVisible && IsCurrentAppearanceGeneration(appearance), cancellationToken);
        if (OwnerVisible && IsCurrentAppearanceGeneration(appearance)) _screen = screen;
    }

    protected override void OnDisappearing()
    {
        Coordinator.Changed -= OnViewChanged;
        RetireDisplay();
        base.OnDisappearing();
    }

    private void OnViewChanged(object? sender, EventArgs args)
    {
        long appearance = CaptureAppearanceGeneration();
        void ConcealIfStale()
        {
            if (IsCurrentAppearanceGeneration(appearance) && !OwnerVisible)
                RetireDisplay();
        }

        // Ordinary refresh waits for the current action. Old account data must disappear immediately.
        if (Dispatcher.IsDispatchRequired) Dispatcher.Dispatch(ConcealIfStale);
        else ConcealIfStale();
    }

    private void RetireDisplay()
    {
        _render++;
        if (_review is { } review) Coordinator.CancelSr6CareerAttribute(review);
        _review = null;
        _screen = null;
        _result = null;
        _body.IsEnabled = false;
        _body.Clear();
        _body.Add(NativeTheme.Body(Copy("Stale")));
    }

    protected override void Refresh()
    {
        if (!OwnerVisible) { RetireDisplay(); return; }
        if (_busy) return;
        long render = ++_render, appearance = CaptureAppearanceGeneration();
        bool Current() => render == _render && IsCurrentAppearanceGeneration(appearance) && OwnerVisible;
        _body.IsEnabled = true;
        _body.Clear();
        if (_result?.Receipt is { } receipt)
        {
            var saved = NativeTheme.Body(CreationAllocationStrings.Format("Sr6.CareerAttribute.Saved",
                "Saved: {0} natural rating {1}. Karma remaining: {2}.", Sr6CreationCopy.Label(receipt.Command.Quote.AttributeId),
                receipt.Command.Quote.TargetNaturalRating, receipt.KarmaAfter));
            saved.AutomationId = "sr6-career-attribute-saved";
            _body.Add(saved);
            if (!_result.Refreshed) _body.Add(NativeTheme.Body(Copy("RefreshNeeded")));
            AddButton("Reload", "reload", async () => { _result = null; await LoadAsync(Current); }, Current);
            return;
        }
        if (_screen is not { } screen || !Coordinator.IsSr6CareerAttributeScreenCurrent(screen))
        {
            _body.Add(NativeTheme.Body(Copy("Stale")));
            AddButton("Reload", "reload", () => LoadAsync(Current), Current);
            return;
        }
        if (_result is { Rejected: true }) _body.Add(NativeTheme.Body(Copy("Rejected")));
        if (screen.Pending is not null)
        {
            _body.Add(NativeTheme.Body(Copy("Unknown")));
            AddButton("Check", "check", async () =>
            {
                var result = await Coordinator.RecoverSr6CareerAttributeAsync(screen, Current);
                if (Current()) _result = result;
            }, Current);
            return;
        }
        if (_review is { } review)
        {
            if (!Coordinator.IsSr6CareerAttributeReviewCurrent(review))
            { _review = null; _body.Add(NativeTheme.Body(Copy("Stale"))); return; }
            Quote(review.Command.Quote);
            _body.Add(NativeTheme.Body(Copy("Review")));
            AddButton("Confirm", "confirm", async () =>
            {
                if (!Coordinator.IsSr6CareerAttributeReviewCurrent(review)) return;
                var result = await Coordinator.ConfirmSr6CareerAttributeAsync(review, Current);
                if (!Current()) return;
                _review = null;
                _result = result;
                if (result?.Receipt is null) await LoadAsync(Current);
            }, Current);
            AddButton("Cancel", "cancel", () =>
            {
                Coordinator.CancelSr6CareerAttribute(review);
                _review = null;
                return Task.CompletedTask;
            }, Current);
            return;
        }
        _body.Add(NativeTheme.Body(Copy("Choose")));
        bool hasQuote = false;
        foreach (var option in screen.Options)
        {
            if (option.Outcome != Sr6CareerAttributeOutcome.Available || option.Quote is not { } quote) continue;
            hasQuote = true;
            Quote(quote);
            if (quote.CanAdvance)
                AddButton("Select", "select-" + quote.AttributeId, () =>
                {
                    _review = Coordinator.ReviewSr6CareerAttribute(screen, quote);
                    _result = null;
                    return Task.CompletedTask;
                }, Current);
            else _body.Add(NativeTheme.Body(Copy(quote.Blocker switch
            {
                "sr6_attribute_natural_limit" => "NaturalLimit",
                "sr6_attribute_insufficient_karma" => "KarmaLimit",
                _ => "Unavailable"
            }), NativeTheme.Muted));
        }
        if (screen.Unavailable || !hasQuote) _body.Add(NativeTheme.Body(Copy("Unavailable")));
    }

    private void Quote(Sr6CareerAttributeQuote quote)
    {
        var summary = NativeTheme.Body(CreationAllocationStrings.Format("Sr6.CareerAttribute.Quote",
            "{0}: natural {1} → {2}; natural maximum {3}. Augmentation bonus {4}; current effective rating {5}. Cost: {6} Karma; available: {7}.",
            Sr6CreationCopy.Label(quote.AttributeId), quote.NaturalRating, quote.TargetNaturalRating, quote.NaturalMaximum,
            quote.AugmentationBonus, quote.EffectiveRating, quote.KarmaCost, quote.AvailableKarma));
        summary.AutomationId = "sr6-career-attribute-quote-" + quote.AttributeId;
        _body.Add(summary);
        _body.Add(NativeTheme.Body(string.Join(" · ", quote.SourceAnchorIds), NativeTheme.Muted));
    }

    private async Task LoadAsync(Func<bool> current)
    {
        var screen = await Coordinator.LoadSr6CareerAttributesAsync(Coordinator.State, current);
        if (current()) { _screen = screen; _review = null; }
    }

    private void AddButton(string label, string id, Func<Task> action, Func<bool> current)
    {
        var button = NativeTheme.PrimaryButton(Copy(label));
        button.AutomationId = "sr6-career-attribute-" + id;
        button.Clicked += async (_, _) => await RunAsync(async () =>
        {
            if (!current() || _busy) return;
            _busy = true; _body.IsEnabled = false;
            try { await action(); }
            finally { _busy = false; if (current()) Refresh(); }
        });
        _body.Add(button);
    }
}
