using System.Globalization;
using Chummer.Application.Characters;
using Chummer.Contracts.Session;
using Chummer.Presentation.Overview;
using static Chummer.Android.Native.Sr5CareerFlowStrings;

namespace Chummer.Android.Native;

internal sealed partial class Sr5LocalPlayPanel
{
    private CharacterInitialEdgeReview? _initialEdgeReview;
    private Sr5LocalPlayContext? _initialEdgeContext;
    private bool _initialEdgeOpening;

    private bool RenderInitialEdge()
    {
        if (_initialEdgeReview is not { } review || _initialEdgeContext is not { } context
            || Capture() != context) return false;
        var edge = review.State.Edge;
        var value = NativeTheme.Body(string.Format(CultureInfo.CurrentCulture,
            Text("Edge: {0} of {1} available"), edge.AvailableEdge, edge.TotalEdge));
        value.AutomationId = "sr5-local-play-initial-edge-value";
        body.Add(value);
        if (_noticeAppearance == _appearance && _notice is not null)
            body.Add(NativeTheme.Body(InitialEdgeNotice(_notice), NativeTheme.Muted));
        var spend = NativeTheme.PrimaryButton(Text("Review spending 1 Edge"));
        spend.AutomationId = "sr5-local-play-initial-edge-spend";
        spend.IsEnabled = edge.CanSpend && !_initialEdgeOpening;
        spend.Clicked += async (_, _) => await OpenInitialEdgeAsync(review, context, reviewSpend: true);
        body.Add(spend);
        var all = NativeTheme.SecondaryButton(Text("Open all Play actions"));
        all.AutomationId = "sr5-local-play-open-all-actions";
        all.IsEnabled = !_initialEdgeOpening;
        all.Clicked += async (_, _) => await OpenInitialEdgeAsync(review, context, reviewSpend: false, openAll: all);
        body.Add(all);
        return true;
    }

    private static string InitialEdgeNotice(string notice)
        => notice switch
        {
            "Edge review was canceled because the runner changed. No Edge was spent." =>
                Text("Edge review was canceled because the runner changed. No Edge was spent."),
            "Edge review stopped because the saved Play projection could not be verified. Follow the reason below, then choose Spend 1 Edge again. No Edge was spent." =>
                Text("Edge review stopped because the saved Play projection could not be verified. Follow the reason below, then choose Spend 1 Edge again. No Edge was spent."),
            "Edge review could not open. Choose Reload current local play, then review Spend 1 Edge again. No Edge was spent." =>
                Text("Edge review could not open. Choose Reload current local play, then review Spend 1 Edge again. No Edge was spent."),
            _ => Text("Play could not be loaded. Reopen Play to try again.")
        };

    private async Task OpenInitialEdgeAsync(CharacterInitialEdgeReview review,
        Sr5LocalPlayContext context, bool reviewSpend, Button? openAll = null)
    {
        if (_initialEdgeOpening || _working || !_visible || _appearance != context.Appearance
            || _initialEdgeContext != context || !ReferenceEquals(_initialEdgeReview, review)) return;
        if (!reviewSpend && (openAll is null || !body.Children.Contains(openAll))) return;
        if (reviewSpend && Capture() != context) return;
        _initialEdgeOpening = true;
        bool failed = false;
        try
        {
            foreach (var button in body.Children.OfType<Button>()) button.IsEnabled = false;
            if (!reviewSpend)
            {
                // Acknowledge the click before waiting on a saved-injury read or an owner lease.
                // Keep elapsed feedback on this view only. Admission still needs a live capture.
                openAll!.Text = Text("Preparing runner actions…");
                var status = NativeTheme.Body(string.Empty, NativeTheme.Muted);
                status.AutomationId = "sr5-local-play-expanding";
                status.IsVisible = false;
                body.Add(status);
                var account = coordinator.Account;
                bool CurrentView() => _visible && _initialEdgeOpening && body.Children.Contains(status)
                    && coordinator.IsLocalPlayOpeningViewCurrent(context, account);
                using var progress = new NativePlayOpeningProgress(TimeProvider.System, body.Dispatcher.CreateTimer(),
                    CurrentView, seconds =>
                    {
                        status.Text = Format("Still working. {0} s elapsed.", seconds);
                        status.IsVisible = true;
                    });
                await Task.Yield();
                if (!CurrentView() || _appearance != context.Appearance || Capture() != context) return;
                await AppearAsync(CancellationToken.None, openAllActions: true);
                return;
            }

            // Quote the actual Core-backed Edge decision before enrolling unrelated
            // Play capabilities. This read creates neither an origin nor an outbox
            // request. The displayed value is never used as mutation authority.
            var quote = await coordinator.ReadInitialPlayEdgeAsync(context, CancellationToken.None);
            if (quote is null || !InitialEdgeQuoteCurrent(quote, context))
            {
                InitialEdgeQuoteChanged(context.Appearance);
                return;
            }
            _initialEdgeReview = quote;
            var edge = quote.State.Edge;
            var detail = Text("Spend 1 Edge") + "\n" + string.Format(CultureInfo.CurrentCulture,
                Text("Edge: {0} of {1} available"), edge.AvailableEdge, edge.TotalEdge);
            if (!await confirm(Text("Confirm local action"), detail) || Capture() != context) return;

            // Decline/leave never enters full Play. An accepted quote must still be
            // identical under a fresh Core read (including source authority), and
            // no local original request may have appeared while the dialog was open.
            var current = await coordinator.ReadInitialPlayEdgeAsync(context, CancellationToken.None);
            if (!InitialEdgeQuoteCurrent(current, context) || current != quote)
            {
                InitialEdgeQuoteChanged(context.Appearance);
                return;
            }

            long loadedAppearance = checked(context.Appearance + 1);
            body.Add(new ActivityIndicator { IsRunning = true });
            body.Add(NativeTheme.Body(Text("Preparing runner actions…"), NativeTheme.Muted));
            if (!await AppearAsync(CancellationToken.None, openAllActions: true, offerEarlyEdgeReview: false)
                || _appearance != loadedAppearance || _presenter is not { } presenter
                || Capture() is not { } loaded) return;
            await RunPanelActionAsync(async () =>
            {
                var frame = await presenter.ReviewEarlyEdgeAsync(loaded, CancellationToken.None);
                if (frame is null || !presenter.IsCurrent(frame)
                    || !MatchesInitialEdgeQuote(quote, context, loadedAppearance, frame)
                    || frame.Actions.FirstOrDefault(a => a.Id == "edge-spend"
                        && a.EventType == SessionEventTypes.ResourceSpend) is not { } action)
                {
                    InitialEdgeQuoteChanged(loadedAppearance);
                    return;
                }
                // The ordinary custody gate, live runtime validation, stable
                // operation, durable outbox and Core reducer remain the only write.
                await presenter.ApplyAsync(frame, action, true, CancellationToken.None);
            });
        }
        catch (OperationCanceledException) { }
        catch (Exception error) when (error is IOException or InvalidDataException or InvalidOperationException or UnauthorizedAccessException)
        {
            failed = true;
        }
        finally
        {
            _initialEdgeOpening = false;
            if (_visible)
            {
                Render();
                if (failed) body.Add(NativeTheme.Body(Text("Play could not be loaded. Reopen Play to try again."), NativeTheme.Danger));
            }
        }
    }

    private bool InitialEdgeQuoteCurrent(CharacterInitialEdgeReview? quote, Sr5LocalPlayContext context)
        => Capture() == context && context.CleanSaved && quote is { State.Edge.CanSpend: true }
            && quote.Owner == context.Owner && quote.WorkspaceId.Value == context.CharacterId
            && quote.ContentRevision == context.Revision && !string.IsNullOrWhiteSpace(quote.State.AuthorityDigest);

    internal static bool MatchesInitialEdgeQuote(CharacterInitialEdgeReview quote, Sr5LocalPlayContext original,
        long loadedAppearance, Sr5LocalPlayFrame frame)
    {
        var current = frame.Context;
        var version = frame.Snapshot.BaseCharacterVersion;
        // Only this deliberate full admission may change the provisional runtime
        // and appearance. It must still be the same clean saved selection, with
        // an empty history and the exact reviewed natural/current Edge values.
        if (!original.CleanSaved || !current.CleanSaved || current.Owner != original.Owner
            || current.CharacterId != original.CharacterId || current.Revision != original.Revision
            || current.SelectionGeneration != original.SelectionGeneration || current.Appearance != loadedAppearance
            || quote.Owner != original.Owner || quote.WorkspaceId.Value != original.CharacterId
            || quote.ContentRevision != original.Revision || !quote.State.Edge.CanSpend
            || string.IsNullOrWhiteSpace(quote.State.AuthorityDigest)
            || version.RulesetId != "sr5" || version.CharacterId != current.CharacterId
            || version.VersionId != current.Revision.ToString(CultureInfo.InvariantCulture)
            || string.IsNullOrWhiteSpace(current.RuntimeFingerprint) || version.RuntimeFingerprint != current.RuntimeFingerprint
            || frame.Snapshot.Play is not { History.Count: 0 }) return false;
        var trackers = frame.Snapshot.Trackers.Where(t => t.Definition.TrackerId == "edge").ToArray();
        return trackers.Length == 1 && trackers[0].Definition.SessionSafe
            && trackers[0].Definition.MaximumValue == quote.State.Edge.TotalEdge
            && trackers[0].CurrentValue == quote.State.Edge.AvailableEdge;
    }

    private void InitialEdgeQuoteChanged(long appearance)
    {
        if (!_visible || _appearance != appearance) return;
        _noticeAppearance = appearance;
        _notice = "Edge review was canceled because the runner changed. No Edge was spent.";
    }
}
