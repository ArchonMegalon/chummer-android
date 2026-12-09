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
    private bool _busy;
    private long _render;
    internal CareerSpiritFetteringPage(RunnerSessionCoordinator coordinator, CareerSocialEntry entry, Guid? selectedSpirit = null) : base(coordinator)
    {
        _entry = entry; _selectedSpirit = selectedSpirit;
        Title = Text("Career · Spirits and sprites"); AutomationId = "sr5-career-spirit-fettering-page";
        Content = new ScrollView { Content = _body };
    }
    private static string Text(string text) => Sr5CareerFlowStrings.Text(text);
    private Func<bool> CurrentPage()
    {
        long appearance = CaptureAppearanceGeneration(), render = _render;
        return () => IsCurrentAppearanceGeneration(appearance) && render == _render
            && Coordinator.IsCareerSpiritFetteringIdentityCurrent(_entry) && Navigation.ModalStack.Count == 0
            && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this);
    }
    protected override async Task PrepareForAppearanceRefreshAsync(CancellationToken token)
    {
        _lifetime?.Cancel(); _lifetime?.Dispose(); _lifetime = new();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, _lifetime.Token);
        // Appearance can precede navigation-stack promotion; actions still require CurrentPage().
        long appearance = CaptureAppearanceGeneration(), render = _render;
        bool CurrentLoad() => IsCurrentAppearanceGeneration(appearance) && render == _render
            && Coordinator.IsCareerSpiritFetteringIdentityCurrent(_entry);
        _screen = await Coordinator.LoadCareerSpiritFetteringAsync(_entry, CurrentLoad, linked.Token);
    }
    protected override void OnDisappearing()
    {
        _operation?.Cancel(); _lifetime?.Cancel(); _lifetime?.Dispose(); _lifetime = null;
        if (_review is { } review) Coordinator.CancelCareerSpiritFettering(review);
        _review = null; _screen = null; _notice = null;
        base.OnDisappearing();
    }
    protected override void Refresh()
    {
        _render++; var current = CurrentPage(); _body.Clear(); _body.Add(NativeTheme.Title(Title));
        if (_notice is not null) Notice(_notice, "sr5-career-spirit-fettering-notice");
        if (!Coordinator.IsCareerSocialEntryCurrent(_entry) || _screen is null)
        {
            Notice(Text("Fettering is unavailable. Reopen this saved runner to check its state."), "sr5-career-spirit-fettering-unavailable");
        }
        else if (_screen.Pending is not null)
        {
            Notice(Text("A fettering result is pending. Check the original operation before making another change."), "sr5-career-spirit-fettering-pending");
            AddAction("Check spirit bond", "sr5-career-spirit-fettering-recover", current, async token =>
                await CompleteAsync(await Coordinator.RecoverCareerSpiritFetteringAsync(_screen, current, token), current, token));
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
                _review = null;
                await CompleteAsync(await Coordinator.ConfirmCareerSpiritFetteringAsync(review, current, token), current, token);
            });
            var cancel = NativeTheme.SecondaryButton(Text("Cancel review")); cancel.AutomationId = "sr5-career-spirit-fettering-cancel";
            cancel.Clicked += (_, _) => { if (current() && !_busy) { Coordinator.CancelCareerSpiritFettering(review); _review = null; Refresh(); } };
            _body.Add(cancel);
        }
        else if (_screen.Blocker is not null)
        {
            Notice(Text("The saved entity, selected settings, or effect authority could not be verified. No change was submitted."), "sr5-career-spirit-fettering-blocker");
        }
        else
        {
            var rows = _screen.Spirits?.Where(x => _selectedSpirit is null || x.SpiritId == _selectedSpirit).ToArray() ?? [];
            if (rows.Length == 0) Notice(Text("No owned Spirit or Sprite is available."), "sr5-career-spirit-fettering-empty");
            foreach (var row in rows)
            {
                var selected = row;
                Notice(row.Name + " · " + row.EntityType, "spirit-fettering-name-" + row.SpiritId.ToString("N"));
                AddAction(row.Fettered ? "Review unfettering" : row.EntityType == "Sprite" ? "Review Sprite Pet" : "Review Spirit fettering",
                    "spirit-fettering-review-" + row.SpiritId.ToString("N"), current, async token =>
                    {
                        var result = await Coordinator.PreviewCareerSpiritFetteringAsync(_screen, selected, current, token);
                        if (!current()) return;
                        _review = result?.Review;
                        if (_review is null) _notice = Text("The saved entity, selected settings, or effect authority could not be verified. No change was submitted.");
                    });
            }
        }
        var stop = NativeTheme.SecondaryButton(Text("Stop waiting")); stop.AutomationId = "sr5-career-spirit-fettering-stop";
        stop.Clicked += (_, _) => { if (current()) _operation?.Cancel(); }; _body.Add(stop);
        var close = NativeTheme.SecondaryButton(PhoneStrings.Get("CommonClose", "Close"));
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
            using var operation = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token); _operation = operation;
            try { await action(operation.Token); }
            catch (Exception error) when (error is not OutOfMemoryException)
            { if (current()) _notice = Text("The result could not be checked. Reopen this page to recover the original operation."); }
            finally
            {
                if (current() && _review is null && _lifetime is { IsCancellationRequested: false } lifetime)
                {
                    _screen = null;
                    try { _screen = await Coordinator.LoadCareerSpiritFetteringAsync(_entry, current, lifetime.Token); }
                    catch (Exception error) when (error is not OutOfMemoryException) { }
                }
                _busy = false; _operation = null;
            }
        });
        _body.Add(button);
    }
    private Task CompleteAsync(CareerSpiritFetteringResolution? result, Func<bool> current, CancellationToken token)
    {
        if (!current() || token.IsCancellationRequested || result is null) return Task.CompletedTask;
        _entry = result.Entry; _review = null;
        _notice = result.Status == CareerSpiritFetteringStatus.NotApplied
            ? Text("The original operation was not applied. A new review is required.")
            : result.Status == CareerSpiritFetteringStatus.Saved && result.Receipt is { NeverApplied: false, Quote: { } quote }
                ? string.Format(CultureInfo.CurrentCulture, Text("Saved. Karma: {0}."), quote.KarmaAfter)
                : Text("A fettering result is pending. Check the original operation before making another change.");
        return Task.CompletedTask;
    }
}
