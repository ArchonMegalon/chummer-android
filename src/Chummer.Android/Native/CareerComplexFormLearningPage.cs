using System.Globalization;
using Chummer.Contracts.Characters;

namespace Chummer.Android.Native;

public sealed class CareerComplexFormLearningPage : NativePageBase
{
    private CareerSocialEntry _entry;
    private readonly VerticalStackLayout _body = new() { Padding = new Thickness(20, 18, 20, 40), Spacing = 14 };
    private readonly List<Button> _actions = [];
    private CareerComplexFormLearningScreen? _screen;
    private CareerComplexFormLearningReview? _review;
    private CharacterCareerComplexFormLearningReceipt? _receipt;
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

    internal CareerComplexFormLearningPage(RunnerSessionCoordinator coordinator, CareerSocialEntry entry) : base(coordinator)
    {
        _entry = entry;
        _initialNavigationAppearance = CaptureAppearanceGeneration() + 1;
        Title = Sr5CareerFlowStrings.Text("Career · Learn complex forms");
        AutomationId = "sr5-career-complex-form-learning-page";
        Content = new ScrollView { Content = _body };
    }

    protected override Task PrepareForAppearanceRefreshAsync(CancellationToken cancellationToken)
    {
        _operation?.Cancel();
        _lifetime?.Cancel();
        _lifetime?.Dispose();
        _lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (_review is { } review) Coordinator.CancelCareerComplexFormLearning(review);
        _review = null;
        _screen = null;
        _receipt = null;
        _notice = null;
        _readAppearance = CaptureAppearanceGeneration();
        _appearanceRead = null;
        return EnsureAppearanceReadAsync(_readAppearance);
    }

    // Like Contacts: PushAsync may invoke OnAppearing before the destination is top.
    // The menu calls this AFTER PushAsync. A completion from an old appearance cannot admit a return.
    internal Task CompleteInitialNavigationAsync()
    {
        long appearance = _initialNavigationAppearance;
        if (!IsCurrentAppearanceGeneration(appearance) || !IsTopPage()) return Task.CompletedTask;
        return _initialNavigationCompletion ??= CompleteInitialNavigationCoreAsync(appearance);
    }

    private async Task CompleteInitialNavigationCoreAsync(long appearance)
    {
        await EnsureAppearanceReadAsync(appearance);
        if (IsCurrentAppearanceGeneration(appearance) && IsTopPage()
            && Coordinator.IsCareerComplexFormLearningIdentityCurrent(_entry))
            await RefreshAfterBackgroundReadAsync(appearance);
    }

    private Task EnsureAppearanceReadAsync(long appearance)
    {
        if (appearance != _readAppearance || !IsCurrentAppearanceGeneration(appearance) || !IsTopPage()
            || !Coordinator.IsCareerComplexFormLearningIdentityCurrent(_entry)
            || _lifetime is not { IsCancellationRequested: false } lifetime) return Task.CompletedTask;
        return _appearanceRead ??= ReadAppearanceAsync(appearance, lifetime.Token);
    }

    private async Task ReadAppearanceAsync(long appearance, CancellationToken cancellationToken)
    {
        // Refresh the revision only on an actual appearance of this same owner/workspace activation.
        if (Coordinator.CaptureCareerSocialEntry() is not { } fresh
            || !Coordinator.IsCareerComplexFormLearningIdentityCurrent(_entry)) return;
        _entry = fresh;
        bool Current() => IsCurrentAppearanceGeneration(appearance) && IsTopPage()
            && Coordinator.IsCareerComplexFormLearningIdentityCurrent(fresh);
        using var load = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _body.Clear();
        _body.Add(NativeTheme.Title(Title));
        AddNotice(Sr5CareerFlowStrings.Text("Checking complex form learning…"), "sr5-career-complex-form-learning-progress");
        var stop = NativeTheme.SecondaryButton(Sr5CareerFlowStrings.Text("Stop waiting"));
        stop.AutomationId = "sr5-career-complex-form-learning-stop";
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
        if (_review is { } review) Coordinator.CancelCareerComplexFormLearning(review);
        _review = null;
        _screen = null;
        var screen = await Coordinator.LoadCareerComplexFormLearningAsync(_entry, currentPage, token);
        if (currentPage() && Coordinator.IsCareerSocialEntryCurrent(_entry)) _screen = screen;
    }

    protected override void OnDisappearing()
    {
        _operation?.Cancel();
        _lifetime?.Cancel();
        _lifetime?.Dispose();
        _lifetime = null;
        if (_review is { } review) Coordinator.CancelCareerComplexFormLearning(review);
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
            && Coordinator.IsCareerComplexFormLearningIdentityCurrent(entry)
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
            if (_review is { } stale) Coordinator.CancelCareerComplexFormLearning(stale);
            _screen = null;
            _review = null;
            _receipt = null;
            _notice = null;
        }
        if (_notice is not null) _body.Add(NativeTheme.Body(_notice, NativeTheme.Muted));
        if (_receipt is { } receipt)
            AddNotice(Sr5CareerFlowStrings.Format("Learning saved. Karma spent: {0}.",
                receipt.Quote.KarmaCost.ToString(CultureInfo.CurrentCulture)), "sr5-career-complex-form-learning-saved");

        if (_screen?.Pending is not null)
        {
            AddNotice(Sr5CareerFlowStrings.Text("A learning operation is pending. Check its result before starting another."),
                "sr5-career-complex-form-learning-pending");
            var screen = _screen;
            AddAction("Check learning result", "sr5-career-complex-form-learning-recover", "Checking the saved learning result…",
                currentPage, async token => await CompleteAsync(
                    await Coordinator.RecoverCareerComplexFormLearningAsync(screen, currentPage, token), currentPage, token));
        }
        else if (_review is { } review)
        {
            var quote = review.Preview.Quote;
            _body.Add(NativeTheme.FieldLabel(quote.Name));
            _body.Add(NativeTheme.Body(Sr5CareerFlowStrings.Format("Source: {0}, page {1}", quote.Book, quote.Page)));
            _body.Add(NativeTheme.Body(Sr5CareerFlowStrings.Format("Effective Resonance: {0}",
                quote.EffectiveResonance.ToString(CultureInfo.CurrentCulture))));
            _body.Add(NativeTheme.Body(Sr5CareerFlowStrings.Format("Complex forms already learned: {0}",
                quote.OwnedFormCount.ToString(CultureInfo.CurrentCulture))));
            _body.Add(NativeTheme.Body(quote.IgnoreComplexFormLimit
                ? Sr5CareerFlowStrings.Text("The saved rules ignore the complex form limit.")
                : Sr5CareerFlowStrings.Format("Complex form limit: {0}", quote.ComplexFormLimit.ToString(CultureInfo.CurrentCulture))));
            _body.Add(NativeTheme.Body(Sr5CareerFlowStrings.Format("Karma cost: {0}",
                quote.KarmaCost.ToString(CultureInfo.CurrentCulture))));
            _body.Add(NativeTheme.Body(Sr5CareerFlowStrings.Format("Karma after learning: {0}",
                quote.KarmaAfter.ToString(CultureInfo.CurrentCulture))));
            AddAction("Confirm learning", "sr5-career-complex-form-learning-confirm", "Saving learning and checking its result…",
                currentPage, async token =>
                {
                    _review = null;
                    await CompleteAsync(await Coordinator.ConfirmCareerComplexFormLearningAsync(review, currentPage, token),
                        currentPage, token);
                });
            AddAction("Cancel", "sr5-career-complex-form-learning-cancel-review", "Canceling review…", currentPage, _ =>
            {
                Coordinator.CancelCareerComplexFormLearning(review);
                _review = null;
                return Task.CompletedTask;
            });
        }
        else if (_screen is { Catalog: { } catalog } ready)
        {
            AddNotice(Sr5CareerFlowStrings.Text("Choose a complex form"), "sr5-career-complex-form-learning-select");
            AddNotice(Sr5CareerFlowStrings.Text("Repeat learning, submersion and echoes are not supported here yet."),
                "sr5-career-complex-form-learning-variants");
            if (catalog.Entries.Count == 0)
                AddNotice(Sr5CareerFlowStrings.Text("No complex form sources are available for this runner."),
                    "sr5-career-complex-form-learning-empty");
            foreach (var selection in catalog.Entries) AddSource(ready, selection, currentPage);
            AddAction("Refresh available sources", "sr5-career-complex-form-learning-reload", "Checking complex form learning…", currentPage,
                _ => Task.CompletedTask); // ExecuteAsync reloads once after the action.
        }
        else
        {
            AddNotice(Sr5CareerFlowStrings.Text(_screen is null
                ? "Complex form learning is unavailable. Reopen this page for the current saved SR5 Career runner."
                : "The available complex form list cannot be loaded. New learning is unavailable."),
                "sr5-career-complex-form-learning-unavailable");
            AddNotice(Sr5CareerFlowStrings.Text("Repeat learning, submersion and echoes are not supported here yet."),
                "sr5-career-complex-form-learning-variants");
            if (_screen?.Blocker is { } blocker)
                AddNotice(CareerComplexFormLearningModel.BlockerText(blocker), "sr5-career-complex-form-learning-blocker");
            var select = NativeTheme.SecondaryButton(Sr5CareerFlowStrings.Text("Choose a complex form"));
            select.AutomationId = "sr5-career-complex-form-learning-select";
            select.IsEnabled = false;
            _body.Add(select);
            AddAction("Retry", "sr5-career-complex-form-learning-reload", "Checking complex form learning…", currentPage,
                _ => Task.CompletedTask);
        }

        _progress = NativeTheme.Body("", NativeTheme.Muted);
        _progress.AutomationId = "sr5-career-complex-form-learning-progress";
        _body.Add(_progress);
        _cancel = NativeTheme.SecondaryButton(Sr5CareerFlowStrings.Text("Stop waiting"));
        _cancel.AutomationId = "sr5-career-complex-form-learning-stop";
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
        close.AutomationId = "sr5-career-complex-form-learning-close";
        close.Clicked += async (_, _) => { if (currentPage()) await Navigation.PopAsync(); };
        _body.Add(close);
    }

    private void AddSource(CareerComplexFormLearningScreen screen, CharacterCareerComplexFormLearningCatalogEntry selection,
        Func<bool> currentPage)
    {
        _body.Add(NativeTheme.FieldLabel(selection.Name));
        _body.Add(NativeTheme.Body(Sr5CareerFlowStrings.Format("Source: {0}, page {1}", selection.Book, selection.Page)));
        if (selection.KarmaCost is { } cost)
            _body.Add(NativeTheme.Body(Sr5CareerFlowStrings.Format("Karma cost: {0}", cost.ToString(CultureInfo.CurrentCulture))));
        foreach (var blocker in selection.Blockers)
            _body.Add(NativeTheme.Body(CareerComplexFormLearningModel.BlockerText(blocker), NativeTheme.Muted));
        bool available = CareerComplexFormLearningModel.CanReview(selection);
        var button = NativeTheme.SecondaryButton(Sr5CareerFlowStrings.Text(available ? "Review learning" : "Learning unavailable"));
        button.AutomationId = "sr5-career-complex-form-learning-review-" + selection.SourceId.ToString("D");
        button.IsEnabled = available;
        if (available) button.Clicked += async (_, _) => await ExecuteAsync("Checking eligibility and Karma cost…", currentPage, async token =>
        {
            var result = await Coordinator.PreviewCareerComplexFormLearningAsync(screen, selection, currentPage, token);
            if (!currentPage()) return;
            if (_review is { } previous) Coordinator.CancelCareerComplexFormLearning(previous);
            _review = result?.Review;
            _receipt = null;
            _notice = result?.Review is not null ? null : CareerComplexFormLearningModel.BlockerText(result?.Blocker);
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

    private Task CompleteAsync(CareerComplexFormLearningResolution? result, Func<bool> currentPage, CancellationToken token)
    {
        // Consume the review even on a null/unknown response; only the persisted intent can recover.
        if (!currentPage()) return Task.CompletedTask;
        _review = null;
        if (result is null) return Task.CompletedTask;
        _entry = result.Entry;
        _receipt = result.Receipt;
        _notice = result.Status == CareerComplexFormLearningStatus.NotApplied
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
