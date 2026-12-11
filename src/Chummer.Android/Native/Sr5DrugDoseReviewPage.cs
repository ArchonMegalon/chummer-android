using Chummer.Contracts.Characters;
using static Chummer.Android.Native.Sr5CareerFlowStrings;

namespace Chummer.Android.Native;

public sealed class Sr5DrugDoseReviewPage : NativePageBase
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

    internal Sr5DrugDoseReviewPage(RunnerSessionCoordinator coordinator, CareerSocialEntry entry) : base(coordinator)
    {
        _entry = entry;
        Title = Text("Play · Review a dose");
        AutomationId = "sr5-play-drug-dose-page";
        Content = new ScrollView { Content = _body };
    }

    private bool Current(bool requireRevision = true) => _lifetime is { IsCancellationRequested: false }
        && Navigation.ModalStack.Count == 0 && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this)
        && Coordinator.IsDrugDoseCurrent(_entry, requireRevision);

    protected override async Task PrepareForAppearanceRefreshAsync(CancellationToken cancellationToken)
    {
        var appearance = ++_appearance;
        _lifetime?.Cancel();
        _lifetime?.Dispose();
        _lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _busy = true;
        Refresh();
        try { await LoadAsync(_lifetime.Token); }
        finally { if (appearance == _appearance) _busy = false; }
    }

    private async Task LoadAsync(CancellationToken token)
    {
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
            var frame = await Coordinator.LoadDrugDoseAsync(entry, token);
            token.ThrowIfCancellationRequested();
            if (Coordinator.IsDrugDoseCurrent(entry)) _frame = frame;
        }
        catch (Exception error) when (error is not OutOfMemoryException && !token.IsCancellationRequested)
        {
            _notice = "Saved doses could not be loaded. Try again.";
        }
    }

    protected override void OnDisappearing()
    {
        ++_appearance;
        _lifetime?.Cancel();
        _busy = false;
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
        _body.Add(NativeTheme.Title(Text("Review a saved dose")));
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
        if (!Coordinator.IsDrugDoseCurrent(_entry))
        {
            _frame = null;
            _review = null;
            _body.Add(NativeTheme.Body(Text("This runner has a newer save. Reload its saved doses."), NativeTheme.Muted));
            AddReloadButton();
            return;
        }
        if (_notice is not null) _body.Add(NativeTheme.Body(Text(_notice)));
        if (_frame is not { } frame)
        {
            if (_notice is null) _body.Add(NativeTheme.Body(Text("Saved doses could not be loaded. Try again."), NativeTheme.Muted));
            AddReloadButton();
            return;
        }
        if (_review is { } review)
        {
            _body.Add(NativeTheme.Eyebrow($"{review.Stack.Name} · {review.Stack.GradeName}"));
            _body.Add(NativeTheme.Body(Format("Saved stock: {0} doses", review.Stack.CurrentQuantity)));
            var evidence = Sr5DrugDoseReviewContract.Evidence(review);
            if (evidence.Count > 0)
                _body.Add(NativeTheme.Body(Text("Recipe evidence from Core. These values are not applied bonuses. Speed and duration modifiers are not an onset time or an expiry time."), NativeTheme.Muted));
            foreach (var line in evidence) _body.Add(NativeTheme.Body(line));
            var note = NativeTheme.Body(Text(Sr5DrugDoseReviewContract.Refusal(review)), NativeTheme.Muted);
            note.AutomationId = "sr5-play-drug-dose-refusal";
            _body.Add(note);
            AddButton("Back to saved doses", "sr5-play-drug-dose-back", (_, _) =>
            {
                _review = null;
                return Task.CompletedTask;
            });
            return;
        }
        if (frame.Blocker is not null) _body.Add(NativeTheme.Body(Text(frame.Blocker), NativeTheme.Muted));
        var rows = frame.Catalog?.Rows ?? [];
        if (frame.Blocker is null)
            _body.Add(NativeTheme.Body(rows.Count == 0
                ? Text("No saved custom-drug stacks are available in this inventory projection.")
                : Text("Choose a saved dose to see its ingredients and recorded effects."), NativeTheme.Muted));
        foreach (var row in rows)
        {
            var stack = row;
            _body.Add(NativeTheme.Body($"{stack.Name} · {stack.GradeName} · {Format("{0} saved doses", stack.CurrentQuantity)}"));
            AddButton("Review this stack", $"sr5-play-drug-dose-select-{stack.TargetDrugId:N}", async (token, current) =>
            {
                var offered = await Coordinator.ReviewDrugDoseAsync(frame, stack, token);
                if (current()) _review = offered;
            }, frame.Blocker is null && Sr5DrugDoseReviewContract.CanChoose(stack));
        }
        AddReloadButton();
    }

    private void AddReloadButton() => AddButton("Reload saved doses", "sr5-play-drug-dose-reload",
        (token, _) => LoadAsync(token), requireRevision: false);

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
                _review = null;
                _notice = "The recipe could not be loaded. Reload saved doses and try again.";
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
