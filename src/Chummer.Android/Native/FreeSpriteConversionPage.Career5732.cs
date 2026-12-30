using System.Globalization;
using Chummer.Contracts.Characters;

namespace Chummer.Android.Native;

public sealed partial class FreeSpriteConversionPage
{
    private CareerSocialEntry? _careerEntry;
    private readonly VerticalStackLayout _careerBody = new() { Padding = new Thickness(20, 18, 20, 40), Spacing = 14 };
    private readonly ActivityIndicator _careerProgressIndicator = NativeTheme.LoadingIndicator("free-sprite-conversion-progress-indicator", "Working on conversion");
    private readonly Label _careerProgressStatus = NativeTheme.WithColors(new Label() { AutomationId = "free-sprite-conversion-progress-status", TextColor = NativeTheme.Muted, VerticalOptions = LayoutOptions.Center }, global::Microsoft.Maui.Controls.Label.TextColorProperty);
    private readonly Grid _careerProgress = new()
    {
        AutomationId = "free-sprite-conversion-progress", IsVisible = false, ColumnSpacing = 12,
        ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star) }
    };
    private CareerFreeSpriteConversionScreen? _careerScreen;
    private CareerFreeSpriteConversionReview? _careerReview;
    private CancellationTokenSource? _careerLifetime;
    private CancellationTokenSource? _careerOperation;
    private string? _careerNotice;
    private bool _careerBusy;
    private bool _careerSaved;
    private long _careerRender;

    internal FreeSpriteConversionPage(RunnerSessionCoordinator coordinator, CareerSocialEntry entry) : base(coordinator)
    {
        _editor = null!; _convert = null!; _careerEntry = entry;
        Title = "Convert to Free Sprite"; AutomationId = "free-sprite-conversion-page";
        _careerProgressIndicator.IsRunning = false;
        _careerProgress.Children.Add(_careerProgressIndicator);
        Grid.SetColumn(_careerProgressStatus, 1); _careerProgress.Children.Add(_careerProgressStatus);
        Content = new ScrollView { Content = _careerBody };
    }
    private Func<bool> CareerPageCurrent()
    {
        long appearance = CaptureAppearanceGeneration(), render = _careerRender;
        return () => _careerEntry is { } entry && IsCurrentAppearanceGeneration(appearance) && render == _careerRender
            && Coordinator.IsCareerFreeSpriteConversionIdentityCurrent(entry) && Navigation.ModalStack.Count == 0
            && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this);
    }
    protected override async Task PrepareForAppearanceRefreshAsync(CancellationToken token)
    {
        if (_careerEntry is not { } entry) return;
        _careerLifetime?.Cancel(); _careerLifetime?.Dispose(); _careerLifetime = new();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, _careerLifetime.Token);
        long appearance = CaptureAppearanceGeneration(), render = _careerRender;
        bool CurrentLoad() => IsCurrentAppearanceGeneration(appearance) && render == _careerRender
            && Coordinator.IsCareerFreeSpriteConversionIdentityCurrent(entry);
        var screen = await Coordinator.LoadCareerFreeSpriteConversionAsync(entry, CurrentLoad, linked.Token);
        if (!CurrentLoad() || linked.IsCancellationRequested) return;
        _careerScreen = screen;
        if (screen is not null) _careerEntry = screen.Entry;
    }
    protected override void OnDisappearing()
    {
        _careerOperation?.Cancel(); _careerLifetime?.Cancel(); _careerLifetime?.Dispose(); _careerLifetime = null;
        SetCareerProgress(null);
        if (_careerReview is { } review) Coordinator.CancelCareerFreeSpriteConversion(review);
        _careerReview = null; _careerScreen = null; _careerNotice = null; _careerSaved = false;
        base.OnDisappearing();
    }
    private void RefreshCareerConversion()
    {
        _careerRender++; var current = CareerPageCurrent(); _careerBody.Clear();
        _careerBody.Add(NativeTheme.Title("Become a Free Sprite"));
        if (_careerEntry is not { } entry || !Coordinator.IsCareerFreeSpriteConversionIdentityCurrent(entry))
        {
            CareerNotice("This runner or account changed. Reopen the saved runner before reviewing conversion.", "free-sprite-conversion-unavailable");
            _careerReview = null; _careerScreen = null; _careerNotice = null; _careerSaved = false; return;
        }
        if (_careerNotice is not null) CareerNotice(_careerNotice, "free-sprite-conversion-notice");
        var close = NativeTheme.SecondaryButton(_careerSaved ? "Return to runner" : "Close"); close.AutomationId = "free-sprite-conversion-close";
        close.Clicked += async (_, _) => { if (current()) { _careerOperation?.Cancel(); await Navigation.PopAsync(); } };
        if (_careerSaved)
        {
            _careerBody.Add(close);
            return;
        }
        if (_careerScreen?.Pending is not null)
        {
            CareerNotice("This conversion is still pending. Check whether it was saved before making another change.", "free-sprite-conversion-pending");
            CareerAction("Check conversion status", "free-sprite-conversion-recover", "Checking the saved conversion result…", current, async token =>
                CompleteCareerConversion(await Coordinator.RecoverCareerFreeSpriteConversionAsync(_careerScreen, current, token), current, token));
        }
        else if (!Coordinator.IsCareerSocialEntryCurrent(entry))
        {
            if (_careerReview is { } stale) Coordinator.CancelCareerFreeSpriteConversion(stale);
            _careerReview = null;
            CareerNotice("The saved runner changed. Close and reopen conversion for a fresh review.", "free-sprite-conversion-unavailable");
        }
        else if (_careerReview is { } review)
        {
            var q = review.Preview.Quote;
            CareerNotice($"{q.State.MetatypeCategory} → {q.CategoryAfter}", "free-sprite-conversion-category");
            CareerNotice($"Add {q.DenialName} ({q.DenialSourceBook}), without counting toward the Critter Power limit. "
                + $"Critter Powers: {q.State.CritterPowerIds.Count} → {q.State.CritterPowerIds.Count + 1}.", "free-sprite-conversion-grant");
            CareerNotice(string.Format(CultureInfo.CurrentCulture, "Karma: {0} → {1}. Nuyen: {2} → {3}.",
                q.KarmaBefore, q.KarmaAfter, q.NuyenBefore, q.NuyenAfter), "free-sprite-conversion-budget");
            foreach (string xml in q.DenialEffectsXml)
            {
                var effect = System.Xml.Linq.XElement.Parse(xml);
                // Display Core's source-compiled changes, never calculate a second rules result.
                CareerNotice($"{effect.Element("improvementttype")?.Value}: {effect.Element("improvedname")?.Value} "
                    + $"{effect.Element("val")?.Value} (rating {effect.Element("rating")?.Value}, adjustment {effect.Element("aug")?.Value})",
                    "free-sprite-conversion-effect");
            }
            if (q.DenialEffectsXml.Count == 0)
                CareerNotice("The selected Denial source adds no numeric improvements.", "free-sprite-conversion-effects");
            CareerAction("Confirm conversion", "free-sprite-conversion-confirm", "Saving conversion and checking the saved result…", current, async token =>
            {
                _careerReview = null;
                CompleteCareerConversion(await Coordinator.ConfirmCareerFreeSpriteConversionAsync(review, current, token), current, token);
            });
            var cancel = NativeTheme.SecondaryButton("Cancel review"); cancel.AutomationId = "free-sprite-conversion-cancel";
            cancel.Clicked += (_, _) =>
            {
                if (!current() || _careerBusy) return;
                Coordinator.CancelCareerFreeSpriteConversion(review); _careerReview = null; Refresh();
            };
            _careerBody.Add(cancel);
        }
        else if (_careerScreen is null || _careerScreen.Blocker is not null || !Coordinator.IsCareerSocialEntryCurrent(entry))
            CareerNotice("Conversion cannot be reviewed. Reload this saved SR5 runner, resolve any conflict, and verify its selected sources.", "free-sprite-conversion-unavailable");
        else
        {
            CareerNotice("Review the selected Sprite category and Denial grant before saving. Your current sources must support both the original and converted character.", "free-sprite-conversion-summary");
            CareerAction("Review conversion", "free-sprite-conversion-preview", "Reviewing conversion…", current, async token =>
            {
                var result = await Coordinator.PreviewCareerFreeSpriteConversionAsync(_careerScreen, current, token);
                if (!current()) return;
                _careerReview = result?.Review;
                _careerNotice = _careerReview is null ? ConversionBlocker(result?.Blocker) : null;
            });
        }
        _careerBody.Add(close);
    }
    private static string ConversionBlocker(string? reason) => reason switch
    {
        "sheet:free-sprite-denial-source-unavailable:critterpowers" => "Denial is missing or disabled in the selected sources. Restore or enable the matching source on Windows, sync the saved runner, then review again.",
        "free_sprite_conversion_category_source_mismatch" or "free_sprite_conversion_metatype_source_unavailable"
            => "The saved Sprite category cannot be matched to its selected source. Correct the source selection on Windows, sync, and reopen this wizard.",
        "free_sprite_conversion_not_eligible" => "Only a Sprite that has not already become a Free Sprite can convert.",
        _ => "The current Sprite, Denial effects, or converted character cannot be verified with these sources. No conversion was submitted. Review the source selection on Windows, sync, and reopen this wizard."
    };
    private void CareerNotice(string text, string id) => _careerBody.Add(new Label { Text = text, AutomationId = id });
    private void SetCareerProgress(string? status)
    {
        _careerProgressStatus.Text = status ?? string.Empty;
        SemanticProperties.SetDescription(_careerProgressIndicator, status ?? string.Empty);
        _careerProgressIndicator.IsRunning = status is not null;
        _careerProgress.IsVisible = status is not null;
    }
    private void CareerAction(string text, string id, string progress, Func<bool> current, Func<CancellationToken, Task> action)
    {
        var button = NativeTheme.PrimaryButton(text); button.AutomationId = id; button.IsEnabled = !_careerBusy;
        button.Clicked += async (_, _) => await RunAsync(async () =>
        {
            if (!current() || _careerBusy || _careerLifetime is null) return;
            long appearance = CaptureAppearanceGeneration();
            _careerBusy = true; button.IsEnabled = false;
            using var operation = CancellationTokenSource.CreateLinkedTokenSource(_careerLifetime.Token); _careerOperation = operation;
            SetCareerProgress(progress);
            try { await action(operation.Token); }
            catch (Exception error) when (error is not OutOfMemoryException)
            { if (current()) _careerNotice = "The result could not be checked. Reopen this page to check the original operation."; }
            finally
            {
                if (current() && !_careerSaved && _careerReview is null && _careerLifetime is { IsCancellationRequested: false } lifetime)
                {
                    _careerScreen = null;
                    try
                    {
                        var screen = await Coordinator.LoadCareerFreeSpriteConversionAsync(_careerEntry!, current, lifetime.Token);
                        if (current() && !lifetime.IsCancellationRequested)
                        {
                            _careerScreen = screen;
                            if (screen is not null) _careerEntry = screen.Entry;
                        }
                    }
                    catch (Exception error) when (error is not OutOfMemoryException) { }
                }
                // A canceled operation may finish after this page has appeared again.
                if (ReferenceEquals(_careerOperation, operation))
                {
                    _careerBusy = false; _careerOperation = null;
                    if (IsCurrentAppearanceGeneration(appearance)) SetCareerProgress(null);
                }
            }
        });
        _careerBody.Add(_careerProgress); _careerBody.Add(button);
    }
    private void CompleteCareerConversion(CareerFreeSpriteConversionResolution? result, Func<bool> current, CancellationToken token)
    {
        if (!current() || token.IsCancellationRequested || result is null) return;
        _careerEntry = result.Entry; _careerReview = null;
        _careerSaved = result.Status == CareerFreeSpriteConversionStatus.Saved;
        if (_careerSaved) _careerScreen = null;
        _careerNotice = _careerSaved
            ? "Conversion saved. The Free Sprite category and Denial grant were read back from the saved runner."
            : "This conversion is still pending. Use Check conversion status to see whether it was saved.";
    }
}
