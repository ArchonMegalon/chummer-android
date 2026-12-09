using System.Globalization;
using Chummer.Contracts.Characters;

namespace Chummer.Android.Native;

public sealed class CareerSpellLearningPage : NativePageBase
{
    private CareerSocialEntry _entry;
    private readonly VerticalStackLayout _body = new() { Padding = new Thickness(20, 18, 20, 40), Spacing = 14 };
    private readonly List<Button> _actions = [];
    private CareerSpellLearningScreen? _screen;
    private CareerSpellLearningReview? _review;
    private CharacterCareerSpellLearningReceipt? _receipt;
    private CancellationTokenSource? _lifetime;
    private CancellationTokenSource? _operation;
    private Label? _progress;
    private Button? _cancel;
    private long _renderGeneration;
    private string? _notice;

    internal CareerSpellLearningPage(RunnerSessionCoordinator coordinator, CareerSocialEntry entry) : base(coordinator)
    {
        _entry = entry;
        Title = Sr5CareerFlowStrings.Text("Career · Learn spells");
        AutomationId = "sr5-career-spell-learning-page";
        Content = new ScrollView { Content = _body };
    }

    protected override async Task PrepareForAppearanceRefreshAsync(CancellationToken cancellationToken)
    {
        _lifetime?.Cancel();
        _lifetime?.Dispose();
        _lifetime = new();
        long appearance = CaptureAppearanceGeneration(), render = ++_renderGeneration;
        bool Current() => IsCurrentAppearanceGeneration(appearance) && render == _renderGeneration
            && Coordinator.IsCareerSpellLearningIdentityCurrent(_entry)
            && Navigation.ModalStack.Count == 0 && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this);
        using var load = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
        _body.Clear();
        _body.Add(NativeTheme.Title(Title));
        AddNotice(Sr5CareerFlowStrings.Text("Checking spell learning…"), "sr5-career-spell-learning-progress");
        var stop = NativeTheme.SecondaryButton(Sr5CareerFlowStrings.Text("Stop waiting"));
        stop.AutomationId = "sr5-career-spell-learning-stop";
        stop.Clicked += (_, _) => { if (Current()) { stop.IsEnabled = false; load.Cancel(); } };
        _body.Add(stop);
        var close = NativeTheme.SecondaryButton(PhoneStrings.Get("CommonClose", "Close"));
        close.Clicked += async (_, _) => { if (Current()) await Navigation.PopAsync(); };
        _body.Add(close);
        try { await LoadAsync(Current, load.Token); }
        catch (OperationCanceledException) when (load.IsCancellationRequested)
        {
            if (Current()) _notice = Sr5CareerFlowStrings.Text("Stopped waiting. Check any pending learning result before trying again.");
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            if (Current()) _notice = Sr5CareerFlowStrings.Text("The learning result could not be checked. Reopen this page before starting another operation.");
        }
    }

    private async Task LoadAsync(Func<bool> currentPage, CancellationToken token)
    {
        if (!currentPage()) return;
        if (_review is { } review) Coordinator.CancelCareerSpellLearning(review);
        _review = null;
        _screen = null;
        var screen = await Coordinator.LoadCareerSpellLearningAsync(_entry, currentPage, token);
        if (currentPage() && Coordinator.IsCareerSocialEntryCurrent(_entry)) _screen = screen;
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
        if (!Coordinator.IsCareerSocialEntryCurrent(_entry))
        {
            if (_review is { } stale) Coordinator.CancelCareerSpellLearning(stale);
            _screen = null;
            _review = null;
            _receipt = null;
            _notice = null;
        }
        if (_notice is not null) _body.Add(NativeTheme.Body(_notice, NativeTheme.Muted));
        if (_receipt is { } receipt)
            AddNotice(Sr5CareerFlowStrings.Format("Learning saved. Karma spent: {0}.",
                receipt.Quote.KarmaCost.ToString(CultureInfo.CurrentCulture)), "sr5-career-spell-learning-saved");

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
            foreach (var group in catalog.Entries.GroupBy(x => new { x.Kind, x.Category }))
            {
                _body.Add(NativeTheme.FieldLabel(group.Key.Kind == CharacterCareerSpellLearningKind.Ritual
                    ? Sr5CareerFlowStrings.Text("Rituals") : Sr5CareerFlowStrings.Format(
                        group.Key.Kind == CharacterCareerSpellLearningKind.Spell ? "Spell category: {0}" : "Source category: {0}",
                        group.Key.Category)));
                foreach (var selection in group) AddSource(ready, selection, currentPage);
            }
            AddAction("Refresh available sources", "sr5-career-spell-learning-reload", "Checking spell learning…", currentPage,
                _ => Task.CompletedTask); // ExecuteAsync reloads once after the action.
        }
        else
        {
            AddNotice(Sr5CareerFlowStrings.Text(_screen is null
                ? "Spell learning is unavailable. Reopen this page for the current saved SR5 Career runner."
                : "The available spell and ritual list cannot be loaded. New learning is unavailable."),
                "sr5-career-spell-learning-unavailable");
            AddNotice(Sr5CareerFlowStrings.Text("Limited, extended, alchemical, and free learning are unavailable here."),
                "sr5-career-spell-learning-variants");
            if (_screen?.Blocker is { } blocker)
                AddNotice(CareerSpellLearningModel.BlockerText(blocker), "sr5-career-spell-learning-blocker");
            var select = NativeTheme.SecondaryButton(Sr5CareerFlowStrings.Text("Choose a spell or ritual"));
            select.AutomationId = "sr5-career-spell-learning-select";
            select.IsEnabled = false;
            _body.Add(select);
            AddAction("Retry", "sr5-career-spell-learning-reload", "Checking spell learning…", currentPage,
                _ => Task.CompletedTask);
        }

        _progress = NativeTheme.Body("", NativeTheme.Muted);
        _progress.AutomationId = "sr5-career-spell-learning-progress";
        _body.Add(_progress);
        _cancel = NativeTheme.SecondaryButton(Sr5CareerFlowStrings.Text("Stop waiting"));
        _cancel.AutomationId = "sr5-career-spell-learning-stop";
        _cancel.IsEnabled = false;
        _cancel.Clicked += (_, _) =>
        {
            if (!currentPage() || _operation is null) return;
            _operation.Cancel();
            _cancel.IsEnabled = false;
            _progress.Text = Sr5CareerFlowStrings.Text("Stopping. Any submitted learning still needs its result checked.");
        };
        _body.Add(_cancel);
        var close = NativeTheme.SecondaryButton(PhoneStrings.Get("CommonClose", "Close"));
        close.AutomationId = "sr5-career-spell-learning-close";
        close.Clicked += async (_, _) => { if (currentPage()) await Navigation.PopAsync(); };
        _body.Add(close);
    }

    private void AddSource(CareerSpellLearningScreen screen, CharacterCareerSpellLearningCatalogEntry selection,
        Func<bool> currentPage)
    {
        _body.Add(NativeTheme.FieldLabel(selection.Name));
        if (selection.KarmaCost is { } cost)
            _body.Add(NativeTheme.Body(Sr5CareerFlowStrings.Format("Karma cost: {0}", cost.ToString(CultureInfo.CurrentCulture))));
        foreach (var blocker in selection.Blockers)
            _body.Add(NativeTheme.Body(CareerSpellLearningModel.BlockerText(blocker), NativeTheme.Muted));
        bool available = CareerSpellLearningModel.CanReview(selection);
        var button = NativeTheme.SecondaryButton(Sr5CareerFlowStrings.Text(available ? "Review learning" : "Learning unavailable"));
        button.AutomationId = "sr5-career-spell-learning-review-" + selection.SourceId.ToString("D");
        button.IsEnabled = available;
        if (available) button.Clicked += async (_, _) => await ExecuteAsync("Checking eligibility and Karma cost…", currentPage, async token =>
        {
            var result = await Coordinator.PreviewCareerSpellLearningAsync(screen, selection, currentPage, token);
            if (!currentPage()) return;
            if (_review is { } previous) Coordinator.CancelCareerSpellLearning(previous);
            _review = result?.Review;
            _receipt = null;
            _notice = result?.Review is not null ? null : CareerSpellLearningModel.BlockerText(result?.Blocker);
        });
        if (available) _actions.Add(button);
        _body.Add(button);
    }

    private void AddAction(string text, string id, string progress, Func<bool> currentPage,
        Func<CancellationToken, Task> action)
    {
        var button = NativeTheme.SecondaryButton(Sr5CareerFlowStrings.Text(text));
        button.AutomationId = id;
        button.Clicked += async (_, _) => await ExecuteAsync(progress, currentPage, action);
        _actions.Add(button);
        _body.Add(button);
    }

    private Task ExecuteAsync(string progress, Func<bool> currentPage, Func<CancellationToken, Task> action)
    {
        if (!currentPage() || _lifetime is null || _operation is not null) return Task.CompletedTask;
        return RunAsync(async () =>
        {
            if (!currentPage() || _lifetime is null) return;
            using var operation = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
            _operation = operation;
            foreach (var button in _actions) button.IsEnabled = false;
            if (_cancel is not null) _cancel.IsEnabled = true;
            if (_progress is not null) _progress.Text = Sr5CareerFlowStrings.Text(progress);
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
                // A cancellation/write failure may have left durable intent. Reload that exact journal,
                // using the still-live page token, before enabling any new attempt.
                if (currentPage() && _lifetime is { IsCancellationRequested: false } lifetime && _review is null)
                {
                    try { await LoadAsync(currentPage, lifetime.Token); }
                    catch (Exception error) when (error is not OutOfMemoryException)
                    {
                        if (currentPage()) _screen = null;
                    }
                }
                if (ReferenceEquals(_operation, operation)) _operation = null;
            }
        });
    }

    private Task CompleteAsync(CareerSpellLearningResolution? result, Func<bool> currentPage, CancellationToken token)
    {
        // Consume the review even on a null/unknown response; only the persisted intent can recover.
        if (!currentPage()) return Task.CompletedTask;
        _review = null;
        if (result is null) return Task.CompletedTask;
        _entry = result.Entry;
        _receipt = result.Receipt;
        _notice = result.Status == CareerSpellLearningStatus.NotApplied
            ? Sr5CareerFlowStrings.Text("No learning was saved. A new review is required to try again.") : null;
        return Task.CompletedTask; // ExecuteAsync reloads the resolved entry or original pending intent.
    }

    private void AddNotice(string text, string id)
    {
        var label = NativeTheme.Body(text, NativeTheme.Muted);
        label.AutomationId = id;
        _body.Add(label);
    }
}
