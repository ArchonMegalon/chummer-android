using Chummer.Contracts.Characters;

namespace Chummer.Android.Native;

public sealed partial class CareerMagicPage : NativePageBase
{
    private readonly VerticalStackLayout _body = new() { Padding = new Thickness(20, 18, 20, 40), Spacing = 14 };
    private CareerMagicScreen? _screen;
    private CareerMagicReview? _review;
    private CareerMagicResolution? _resolution;
    private CharacterCareerInitiationQuote? _initiation;
    private CharacterCareerMagicPowerChoice? _power;
    private CharacterCareerMagicPowerTarget? _target;
    private CharacterCareerInitiationSelection _initiationSelection = new(Guid.Empty);
    private CancellationTokenSource? _work;
    private NativePlayOpeningProgress? _progress;
    private bool _busy;
    private bool _initiationOpen;
    private bool _retryInitiationQuote;
    private bool _cancelableRead;
    private string? _message;
    private long _render;

    public CareerMagicPage(RunnerSessionCoordinator coordinator) : base(coordinator)
    {
        Title = S("Magic");
        AutomationId = "career-magic-page";
        Content = new ScrollView { Content = _body };
    }

    private static string S(string value) => Sr5CareerFlowStrings.Text(value);
    private static string F(string value, params object?[] args) => Sr5CareerFlowStrings.Format(value, args);
    private bool IsResonance => _screen is { } screen && Coordinator.IsCareerMagicScreenCurrent(screen)
        && screen.Family == CharacterCareerInitiationFamily.Resonance;
    private string FamilyText(string magic, string resonance) => IsResonance ? resonance : magic;
    private bool Here(long appearance) => IsCurrentAppearanceGeneration(appearance)
        && Navigation.ModalStack.Count == 0
        && (Navigation.NavigationStack.Count == 0 || ReferenceEquals(Navigation.NavigationStack.Last(), this));

    protected override async Task PrepareForAppearanceRefreshAsync(CancellationToken token)
    {
        long appearance = CaptureAppearanceGeneration();
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token);
        _work = lifetime; _busy = true; _cancelableRead = true; _message = null; Refresh();
        try { await ReloadAsync(lifetime.Token); }
        catch (OperationCanceledException) { if (Here(appearance)) _message = S("Loading canceled. Retry when you are ready."); }
        catch (Exception error) when (error is not OutOfMemoryException)
        { if (Here(appearance)) { _message = S(FamilyText("Magic could not be checked. Retry to reload this runner.",
            "Resonance could not be checked. Retry to reload this runner.")); _screen = null; } }
        finally
        {
            if (ReferenceEquals(_work, lifetime)) { _work = null; _busy = false; _cancelableRead = false; }
        }
    }
    protected override bool TryDeferCoordinatorRefresh() => _busy;
    protected override void OnDisappearing()
    {
        _render++;
        EndWait();
        _work?.Cancel();
        _body.Clear();
        base.OnDisappearing();
    }

    private async Task ReloadAsync(CancellationToken token = default)
    {
        long appearance = CaptureAppearanceGeneration();
        // The latest read must check the private journal before any choices can be offered.
        // A canceled return visit cannot reuse a catalog from before the page went away.
        _screen = null;
        _review = null; _initiation = null; _power = null; _target = null;
        _initiationSelection = new(Guid.Empty); _initiationOpen = false; _retryInitiationQuote = false;
        var loaded = await Coordinator.LoadCareerMagicAsync(() => Here(appearance), token);
        token.ThrowIfCancellationRequested();
        if (Here(appearance)) _screen = loaded;
    }

    private Task ActAsync(Func<Func<bool>, CancellationToken, Task> action, bool read = false)
    {
        if (_busy || !Here(CaptureAppearanceGeneration())) return Task.CompletedTask;
        return RunAsync(async () =>
        {
            long appearance = CaptureAppearanceGeneration();
            using var lifetime = new CancellationTokenSource();
            _work = lifetime; _busy = true; _cancelableRead = read; _message = null;
            bool Current() => Here(appearance) && !lifetime.IsCancellationRequested;
            Refresh();
            try { await action(Current, lifetime.Token); }
            catch (OperationCanceledException) { if (Here(appearance)) _message = S("Loading canceled. Retry when you are ready."); }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                if (Here(appearance)) _message = S(_retryInitiationQuote
                    ? "The cost could not be checked. Retry with your current choices."
                    : FamilyText("Magic could not be checked. Retry to reload this runner.",
                        "Resonance could not be checked. Retry to reload this runner."));
            }
            finally
            {
                if (ReferenceEquals(_work, lifetime)) { _work = null; _busy = false; _cancelableRead = false; }
            }
        });
    }

    private void EndWait()
    {
        _progress?.Dispose();
        _progress = null;
    }

    private void RenderWait(CancellationTokenSource work)
    {
        long appearance = CaptureAppearanceGeneration();
        bool read = _cancelableRead;
        string message = S(read
            ? FamilyText("Checking available Magic choices…", "Checking available Resonance choices…")
            : "Checking the saved result…");
        _body.Add(new ActivityIndicator { IsRunning = true, AutomationId = "career-magic-loading" });
        var status = NativeTheme.Body(message);
        status.AutomationId = "career-magic-progress";
        _body.Add(status);

        // A synchronous Core read can outlive Cancel. Keep its gate until it finishes.
        // Progress and navigation must not try to acquire the owner lease it may hold.
        bool Visible() => _busy && ReferenceEquals(_work, work) && Here(appearance)
            && _body.Children.Contains(status);
        _progress = new NativePlayOpeningProgress(TimeProvider.System, _body.Dispatcher.CreateTimer(), Visible,
            seconds => status.Text = message + "\n" + F("Still working. {0} s elapsed.", seconds));
        if (!read) return;

        var cancel = NativeTheme.ReadingButton(S("Cancel loading"));
        cancel.AutomationId = "career-magic-cancel-loading";
        SemanticProperties.SetDescription(cancel, cancel.Text);
        cancel.Clicked += (_, _) =>
        {
            if (!Visible() || !cancel.IsEnabled || work.IsCancellationRequested) return;
            cancel.IsEnabled = false;
            message = S("Canceling. Waiting for the current check to finish…");
            status.Text = message;
            work.Cancel();
        };
        _body.Add(cancel);
        if (Navigation.NavigationStack.Count < 2) return;

        bool leaving = false;
        AddButton("Back", "career-magic-read-back", async () =>
        {
            if (leaving || !Visible() || Navigation.NavigationStack.Count < 2) return;
            leaving = true;
            try
            {
                work.Cancel();
                if (Here(appearance) && Navigation.NavigationStack.Count > 1)
                    await Navigation.PopAsync();
            }
            finally { leaving = false; }
        });
    }

    protected override void Refresh()
    {
        EndWait();
        long render = _busy ? _render : ++_render;
        _body.Clear();
        Title = S(FamilyText("Magic", "Resonance"));
        _body.Add(NativeTheme.Title(Title));
        if (_busy)
        {
            if (_work is { } work) RenderWait(work);
            return;
        }
        if (_message is not null) _body.Add(NativeTheme.Body(_message, NativeTheme.Danger));
        if (_screen is null || !Coordinator.IsCareerMagicScreenCurrent(_screen))
        {
            _body.Add(NativeTheme.Body(S("This runner changed or Magic is unavailable. Reload to continue.")));
            AddReload(); return;
        }
        var screen = _screen;
        long appearance = CaptureAppearanceGeneration();
        bool CurrentSelection() => Here(appearance) && render == _render && ReferenceEquals(screen, _screen)
            && Coordinator.IsCareerMagicScreenCurrent(screen);
        if (screen.Pending is { } pending)
        {
            RenderRecovery(screen, pending, CurrentSelection); return;
        }
        if (screen.Catalog is not { } catalog) { AddReload(); return; }
        if (!catalog.AllowsOwnerManagedTransactions)
        {
            _body.Add(NativeTheme.Body(S(FamilyText("This runner needs campaign authorization. Magic changes are unavailable here.",
                "This runner needs campaign authorization. Resonance changes are unavailable here."))));
            if (!IsResonance && (catalog.IsAdept || catalog.OwnedPowers.Count > 0)) RenderPowers(screen, CurrentSelection, allowChanges: false);
            AddReload();
            return;
        }
        if (_review is not null) { RenderConfirmation(screen, CurrentSelection); return; }
        if (_initiationOpen) { RenderInitiation(screen, CurrentSelection); return; }
        OwnedMetamagics(catalog);
        if (!IsResonance && (catalog.IsAdept || catalog.OwnedPowers.Count > 0)) RenderPowers(screen, CurrentSelection, allowChanges: catalog.IsAdept);
        AddButton(FamilyText("Initiation", "Submersion"), "career-magic-initiation", () => ActAsync(async (current, token) =>
        {
            if (!CurrentSelection()) return;
            var selection = new CharacterCareerInitiationSelection(Guid.Empty);
            var quote = await Coordinator.QuoteCareerInitiationAsync(screen, selection, current, token);
            if (!current()) return;
            _initiationSelection = selection; _initiation = quote; _initiationOpen = true;
        }, read: true), CurrentSelection);
    }

    private void AddReload()
    {
        long appearance = CaptureAppearanceGeneration();
        long render = _render;
        AddButton("Retry", "career-magic-reload",
            () => ActAsync(async (current, token) => { await ReloadAsync(token); if (current()) _resolution = null; }, read: true),
            () => !_busy && Here(appearance) && render == _render);
    }

    private void AddButton(string text, string id, Func<Task> action, Func<bool>? valid = null)
    {
        var button = NativeTheme.ReadingButton(S(text));
        button.AutomationId = id;
        SemanticProperties.SetDescription(button, button.Text);
        button.Clicked += async (_, _) => { if (valid?.Invoke() != false) await action(); };
        _body.Add(button);
    }

    private void RenderConfirmation(CareerMagicScreen screen, Func<bool> selectionCurrent)
    {
        var review = _review!;
        _body.Add(NativeTheme.Title(S(FamilyText("Confirm Magic change", "Confirm Submersion")), 20));
        if (review.Power is { } power)
        {
            _body.Add(NativeTheme.Body(_power is null ? S("Adept power") : PowerLabel(_power)));
            PowerQuote(power);
            if (_target is not null) Effects(_target.Effects);
        }
        else if (review.Initiation is { } initiation)
            ReviewedInitiation(initiation.Quote);
        AddButton("Confirm", "career-magic-confirm", () => ActAsync(async (current, token) =>
        {
            if (!selectionCurrent() || !ReferenceEquals(review, _review)) return;
            try
            {
                var result = await Coordinator.ConfirmCareerMagicAsync(review, current, token);
                if (current()) _resolution = result;
            }
            finally
            {
                // A persistence error may follow a successful rename. Remove the purchase
                // controls before reading recovery; a failed read never means no pending intent.
                if (current()) { _review = null; _screen = null; await ReloadAsync(token); }
            }
        }), selectionCurrent);
        AddButton("Cancel", "career-magic-cancel-review", () =>
        {
            if (_busy || !selectionCurrent() || !ReferenceEquals(review, _review)) return Task.CompletedTask;
            _review = null; _message = S("Canceled. Nothing was submitted."); Refresh();
            return Task.CompletedTask;
        }, selectionCurrent);
    }

    private void RenderRecovery(CareerMagicScreen screen, CareerMagicPending pending, Func<bool> selectionCurrent)
    {
        var resolution = _resolution is { } known && CharacterCareerInitiationRules.Same(known.Pending, pending) ? known : null;
        string message = resolution?.Status switch
        {
            CareerMagicStatus.Saved => FamilyText("Magic change saved. Open your refreshed character.",
                "Submersion saved. Open your refreshed character."),
            CareerMagicStatus.NotApplied => "No change was saved. Reload before choosing again.",
            _ => "The result is not known yet. Check the original operation before making another change."
        };
        _body.Add(NativeTheme.Body(S(message)));
        // The durable plan is the original review, not a new offer or proof of application.
        // Recovery must not depend on a fresh catalog or the page's transient selections.
        _body.Add(NativeTheme.Title(S("Original request"), 20));
        if (pending.Power is { } power)
        {
            // Power plans retain identity and price, but not the catalog's display name/effects.
            _body.Add(NativeTheme.Body(S("Adept power")));
            if (!string.IsNullOrWhiteSpace(power.Command.Identity.Extra))
                _body.Add(NativeTheme.Body(power.Command.Identity.Extra));
            PowerQuote(power);
        }
        else if (pending.Initiation is { } requested)
            ReviewedInitiation(requested.Quote, includeOwnedEffects: false);
        if (resolution?.Status == CareerMagicStatus.Saved && pending.Initiation is { } initiation)
            RecompiledMetamagics(initiation.Quote, saved: true);
        if (resolution?.Status is CareerMagicStatus.Saved or CareerMagicStatus.NotApplied)
        {
            AddButton(resolution.Status == CareerMagicStatus.Saved ? "View character" : "Reload choices", "career-magic-forward",
                () => ActAsync(async (current, token) =>
                {
                    if (!selectionCurrent()) return;
                    bool done = await Coordinator.FinishCareerMagicAsync(screen, resolution, current, token);
                    if (!current()) return;
                    if (!done) { _message = S("The result is retained. Retry refreshing the character."); return; }
                    if (resolution.Status == CareerMagicStatus.NotApplied)
                    { _resolution = null; await ReloadAsync(token); return; }
                    var next = new BuildPage(Coordinator);
                    await Navigation.PushAsync(next);
                    if (ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), next)) Navigation.RemovePage(this);
                }), selectionCurrent);
            return;
        }
        AddButton("Check result", "career-magic-recover", () => ActAsync(async (current, token) =>
        {
            if (!selectionCurrent()) return;
            var result = await Coordinator.RecoverCareerMagicAsync(screen, pending, current, token);
            if (current()) _resolution = result;
        }), selectionCurrent);
    }
}
