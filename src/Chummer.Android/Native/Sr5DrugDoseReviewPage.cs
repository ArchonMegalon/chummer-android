using Chummer.Contracts.Characters;
using static Chummer.Android.Native.Sr5CareerFlowStrings;

namespace Chummer.Android.Native;

public sealed partial class Sr5DrugDoseReviewPage : NativePageBase
{
    private CareerSocialEntry _entry;
    private readonly VerticalStackLayout _body = new() { Padding = new Thickness(20, 18, 20, 40), Spacing = 14 };
    private Sr5DrugDoseFrame? _frame;
    private Sr5DrugDoseReview? _review;
    private CancellationTokenSource? _lifetime;
    private bool _busy;
    private string? _notice;
    private long _render;
    private long _appearance;
    private readonly long _initialNavigationAppearance;
    private long _readAppearance;
    private Task? _appearanceRead;
    private Task? _initialNavigationCompletion;

    internal Sr5DrugDoseReviewPage(RunnerSessionCoordinator coordinator, CareerSocialEntry entry) : base(coordinator)
    {
        _entry = entry;
        _initialNavigationAppearance = CaptureAppearanceGeneration() + 1;
        Title = Text("Play · Saved doses");
        AutomationId = "sr5-play-drug-dose-page";
        Content = new ScrollView { Content = _body };
    }

    private bool IsTopPage() => Navigation.ModalStack.Count == 0
        && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this);

    private bool Current(bool requireRevision = true) => _lifetime is { IsCancellationRequested: false }
        && IsTopPage()
        && Coordinator.IsDrugDoseCurrent(_entry, requireRevision);

    protected override Task PrepareForAppearanceRefreshAsync(CancellationToken cancellationToken)
    {
        ++_appearance;
        _lifetime?.Cancel();
        _lifetime?.Dispose();
        _lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _readAppearance = CaptureAppearanceGeneration();
        _appearanceRead = null;
        _busy = true;
        Refresh();
        return EnsureAppearanceReadAsync(_readAppearance);
    }

    // MAUI can announce appearance before PushAsync promotes this page to the top.
    // Only that first deferred read needs a post-push render; reuse any admitted read.
    internal Task CompleteInitialNavigationAsync()
    {
        long appearance = _initialNavigationAppearance;
        if (appearance != _readAppearance || !IsCurrentAppearanceGeneration(appearance) || !IsTopPage()
            || _lifetime is not { IsCancellationRequested: false })
            return Task.CompletedTask;
        return _initialNavigationCompletion ??= _appearanceRead ?? CompleteInitialNavigationCoreAsync(appearance);
    }

    private async Task CompleteInitialNavigationCoreAsync(long appearance)
    {
        await EnsureAppearanceReadAsync(appearance);
        if (IsCurrentAppearanceGeneration(appearance) && IsTopPage()
            && _lifetime is { IsCancellationRequested: false })
            await RefreshAfterBackgroundReadAsync(appearance);
    }

    private Task EnsureAppearanceReadAsync(long appearance)
    {
        if (appearance != _readAppearance || !IsCurrentAppearanceGeneration(appearance) || !Current(false)
            || _lifetime is not { IsCancellationRequested: false } lifetime) return Task.CompletedTask;
        return _appearanceRead ??= ReadAppearanceAsync(appearance, lifetime.Token);
    }

    private async Task ReadAppearanceAsync(long appearance, CancellationToken token)
    {
        try { await LoadAsync(token); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        finally
        {
            if (IsCurrentAppearanceGeneration(appearance) && !token.IsCancellationRequested) _busy = false;
        }
    }

    private async Task LoadAsync(CancellationToken token)
    {
        // A retired appearance must not clear state loaded after the page returns.
        token.ThrowIfCancellationRequested();
        ClearMutationReview();
        _review = null;
        _frame = null;
        _notice = null;
        if (!Coordinator.IsDrugDoseCurrent(_entry, false)) return;
        if (!Coordinator.IsDrugDoseCurrent(_entry))
        {
            var fresh = Coordinator.CaptureBeforeRunEntry();
            if (fresh is null || fresh.Owner != _entry.Owner
                || !fresh.Runner.SameSelection(_entry.Runner) || !Coordinator.IsDrugDoseCurrent(fresh)) return;
            _entry = fresh;
        }
        var entry = _entry;
        try
        {
            var frame = await Coordinator.LoadDrugDoseAsync(entry, () => Current(), token);
            token.ThrowIfCancellationRequested();
            if (Current() && _entry == entry) _frame = frame;
        }
        catch (Exception error) when (error is not OutOfMemoryException && !token.IsCancellationRequested)
        {
            if (Current() && _entry == entry) _notice = "Saved doses could not be loaded. Try again.";
        }
    }

    protected override void OnDisappearing()
    {
        ++_appearance;
        _lifetime?.Cancel();
        _busy = false;
        ClearMutationReview();
        _frame = null;
        _review = null;
        _notice = null;
        _body.Clear();
        base.OnDisappearing();
    }

    protected override void Refresh()
    {
        ++_render;
        _body.Clear();
        _body.Add(NativeTheme.Title(Text("Saved doses")));
        if (!Coordinator.IsDrugDoseCurrent(_entry, false))
        {
            _frame = null;
            _review = null;
            _notice = null;
            _body.Add(NativeTheme.Body(Text("Reopen the original saved SR5 runner and account to review its doses."), NativeTheme.Muted));
            return;
        }
        if (_busy)
        {
            _body.Add(new ActivityIndicator { IsRunning = true, AutomationId = "sr5-play-drug-dose-loading" });
            _body.Add(NativeTheme.Body(Text("Loading…")));
            return;
        }
        if (_notice is not null) _body.Add(NativeTheme.Body(Text(_notice)));
        if (!Coordinator.IsDrugDoseCurrent(_entry))
        {
            _frame = null;
            _review = null;
            _body.Add(NativeTheme.Body(Text("This runner has a newer save. Reload its saved doses."), NativeTheme.Muted));
            AddReloadButton();
            return;
        }
        if (_frame is not { } frame)
        {
            if (_notice is null) _body.Add(NativeTheme.Body(Text("Saved doses could not be loaded. Try again."), NativeTheme.Muted));
            AddReloadButton();
            return;
        }
        if (RenderPending(frame)) return;
        if (RenderMutationReview()) return;
        if (_review is { } review)
        {
            _body.Add(NativeTheme.Eyebrow($"{review.Stack.Name} · {review.Stack.GradeName}"));
            _body.Add(NativeTheme.Body(Format("Saved stock: {0} doses", review.Stack.CurrentQuantity)));
            var evidence = Sr5DrugDoseReviewContract.Evidence(review);
            if (evidence.Count > 0)
                _body.Add(NativeTheme.Body(Text("These recipe values are not applied bonuses. Speed and duration modifiers do not specify when effects start or end."), NativeTheme.Muted));
            foreach (var line in evidence) _body.Add(NativeTheme.Body(line));
            var note = NativeTheme.Body(Text(Sr5DrugDoseReviewContract.Refusal(review)), NativeTheme.Muted);
            note.AutomationId = "sr5-play-drug-dose-refusal";
            _body.Add(note);
            RenderDoseChoices(review);
            AddButton("Back to saved doses", "sr5-play-drug-dose-back", (_, _) =>
            {
                ClearMutationReview();
                _review = null;
                return Task.CompletedTask;
            });
            return;
        }
        var rows = frame.Catalog?.Rows ?? [];
        bool empty = _notice is null && Sr5DrugDoseReviewContract.SavedStatusAvailable
            && frame.SavedUsesBlocker is null && frame.SavedUses.Count == 0
            && frame.Blocker is null && frame.Catalog is { Rows.Count: 0 };
        if (empty)
            _body.Add(NativeTheme.Body(Text("No saved dose uses or custom-drug stock. Open Career to manage custom drugs."), NativeTheme.Muted));
        else
            RenderSavedUses(frame);
        RenderGameTime(frame);
        if (empty)
        {
            AddReloadButton();
            return;
        }
        _body.Add(NativeTheme.Eyebrow(Text("Custom-drug stock")));
        if (frame.Blocker is not null) _body.Add(NativeTheme.Body(Text(frame.Blocker), NativeTheme.Muted));
        if (frame.Blocker is null)
            _body.Add(NativeTheme.Body(rows.Count == 0
                ? Text("No custom-drug stock is saved.")
                : Text("Choose stock to inspect its recipe."), NativeTheme.Muted));
        foreach (var row in rows)
        {
            var stack = row;
            _body.Add(NativeTheme.Body($"{stack.Name} · {stack.GradeName} · {Format("{0} saved doses", stack.CurrentQuantity)}"));
            AddButton("Review this stack", $"sr5-play-drug-dose-select-{stack.TargetDrugId:N}", async (token, current) =>
            {
                var offered = await Coordinator.ReviewDrugDoseAsync(frame, stack, token);
                if (current()) { ResetDoseChoices(); _review = offered; }
            }, frame.Blocker is null && Sr5DrugDoseReviewContract.CanChoose(stack));
        }
        AddReloadButton();
    }

    private void RenderSavedUses(Sr5DrugDoseFrame frame)
    {
        if (!Sr5DrugDoseReviewContract.SavedStatusAvailable) return;
        _body.Add(NativeTheme.Eyebrow(Text("Saved dose uses")));
        if (frame.SavedUsesBlocker is not null)
        {
            var failure = NativeTheme.Body(Text(frame.SavedUsesBlocker), NativeTheme.Muted);
            failure.AutomationId = "sr5-play-drug-dose-status-retry";
            _body.Add(failure);
            return;
        }
        if (frame.SavedUses.Count == 0)
        {
            _body.Add(NativeTheme.Body(Text("No saved dose uses."), NativeTheme.Muted));
            return;
        }
        _body.Add(NativeTheme.Body(Text("For current dice pools and limits, open Local play."), NativeTheme.Muted));
        for (int index = 0; index < frame.SavedUses.Count; index++)
        {
            var dose = frame.SavedUses[index];
            var status = NativeTheme.Body($"{dose.Name ?? Format("Saved dose {0}", index + 1)} · {Text(dose.Phase)}");
            status.AutomationId = $"sr5-play-drug-dose-status-{index}";
            _body.Add(status);
            _body.Add(NativeTheme.Body(Text(Sr5DrugDosePlayDisplay.PhaseExplanation(dose.Phase)), NativeTheme.Muted));
            foreach (var contribution in dose.Contributions) _body.Add(NativeTheme.Body(contribution));
            foreach (var obligation in dose.Obligations) _body.Add(NativeTheme.Body(Text(obligation), NativeTheme.Muted));
        }
    }

    private void AddReloadButton() => AddButton("Reload saved doses", "sr5-play-drug-dose-reload",
        async (token, _) =>
        {
            await Coordinator.ReloadDrugDoseRunnerAsync(_entry, token);
            await LoadAsync(token);
        }, requireRevision: false);

    private void AddButton(string label, string id, Func<CancellationToken, Func<bool>, Task> action,
        bool enabled = true, bool requireRevision = true)
    {
        long render = _render;
        var button = NativeTheme.SecondaryButton(Text(label));
        button.Clicked += async (_, _) => await RunAsync(async () =>
        {
            if (_busy || render != _render || !Current(requireRevision)) return;
            long appearance = _appearance;
            var token = _lifetime!.Token;
            bool StillHere() => appearance == _appearance && !token.IsCancellationRequested;
            bool CurrentPage() => StillHere() && Current();
            _busy = true;
            Refresh();
            try
            {
                await action(token, CurrentPage);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                if (!StillHere()) return;
                ClearMutationReview();
                _notice = Coordinator.SupportsDrugDoseMutation
                    ? error is InvalidOperationException ? error.Message
                        : "The dose change could not be completed. Reload saved doses and check the original change before another attempt."
                    : "The recipe could not be loaded. Reload saved doses and try again.";
                if (Coordinator.SupportsDrugDoseMutation)
                {
                    var message = _notice;
                    try { await LoadAsync(token); }
                    catch (Exception recoveryError) when (recoveryError is not OutOfMemoryException && !token.IsCancellationRequested) { }
                    if (StillHere() && Current(false)) _notice = message;
                }
            }
            finally
            {
                if (StillHere())
                {
                    _busy = false;
                    Refresh();
                }
            }
        });
        button.AutomationId = id;
        button.IsEnabled = enabled && !_busy;
        _body.Add(button);
    }
}
