using Chummer.Contracts.Session;
using Chummer.Presentation.Overview;
using static Chummer.Android.Native.Sr5CareerFlowStrings;

namespace Chummer.Android.Native;

internal sealed partial class Sr5LocalPlayPanel
{
    private Sr5LocalPlayContext? _earlyEdgeReviewContext;
    private VerticalStackLayout? _earlyEdgeReviewView;
    private bool _earlyEdgeReviewSelected;

    // View-only invalidation while Core owns its lease. Even coordinator.State
    // captures the live owner and can wait for that lease. A transient choice
    // uses only this appearance's admission; the full live capture, pending
    // check and frame checks still run before confirmation and dispatch.
    private bool EarlyEdgeViewCurrent(Sr5LocalPlayContext context)
    {
        return _visible && _appearance == context.Appearance
            && _appearanceLifetime is { IsCancellationRequested: false }
            && _admission is { CleanSaved: true } admitted
            && admitted.Owner == context.Owner && admitted.CharacterId == context.CharacterId
            && admitted.SelectionGeneration == context.SelectionGeneration
            && admitted.Revision == context.Revision;
    }

    private void ClearEarlyEdgeReview()
    {
        if (_earlyEdgeReviewView is { } view)
        {
            foreach (var button in view.Children.OfType<Button>()) button.IsEnabled = false;
            body.Children.Remove(view);
        }
        _earlyEdgeReviewView = null;
        _earlyEdgeReviewContext = null;
        _earlyEdgeReviewSelected = false;
    }

    private void ReconcileEarlyEdgeReview()
    {
        if (_earlyEdgeReviewContext is not { } context) return;
        if (EarlyEdgeViewCurrent(context)) return;
        if (_earlyEdgeReviewSelected)
        {
            _noticeAppearance = _appearance;
            _notice = "Edge review was canceled because the runner changed. No Edge was spent.";
        }
        ClearEarlyEdgeReview();
    }

    private void ShowEarlyEdgeReview(Sr5LocalPlayPresenter presenter, Sr5LocalPlayContext context, bool selected = false)
    {
        ReconcileEarlyEdgeReview();
        if (_earlyEdgeReviewView is not null || !EarlyEdgeViewCurrent(context)) return;

        _earlyEdgeReviewContext = context;
        var view = _earlyEdgeReviewView = new VerticalStackLayout { Spacing = 10 };
        var status = NativeTheme.Body(Text("Choose an action to review while runner rules load. Availability will be checked before confirmation. No Edge is spent yet."), NativeTheme.Muted);
        status.AutomationId = "sr5-local-play-early-edge-status";
        var choose = NativeTheme.SecondaryButton(Text("Spend 1 Edge — review when ready"));
        choose.AutomationId = "sr5-local-play-early-edge-review";
        var cancel = NativeTheme.SecondaryButton(Text("Cancel Edge review"));
        cancel.AutomationId = "sr5-local-play-early-edge-cancel";
        cancel.IsVisible = false;
        bool Current() => ReferenceEquals(_presenter, presenter) && _earlyEdgeReviewContext == context
            && ReferenceEquals(_earlyEdgeReviewView, view) && body.Children.Contains(view)
            && EarlyEdgeViewCurrent(context);
        void SelectReview()
        {
            if (!Current() || _earlyEdgeReviewSelected) { ReconcileEarlyEdgeReview(); return; }
            _earlyEdgeReviewSelected = true;
            choose.IsEnabled = false;
            cancel.IsVisible = true;
            status.Text = Text("Edge review queued. Confirm later to spend Edge; cancel or leave without spending it.");
        }
        choose.Clicked += (_, _) => SelectReview();
        cancel.Clicked += (_, _) =>
        {
            if (!Current()) { ReconcileEarlyEdgeReview(); return; }
            _earlyEdgeReviewSelected = false;
            choose.IsEnabled = true;
            cancel.IsVisible = false;
            status.Text = Text("Edge review canceled. No Edge was spent. Runner rules are still loading.");
        };
        view.Add(status);
        view.Add(choose);
        view.Add(cancel);
        body.Add(view);
        if (selected) SelectReview();
    }

    private async Task ResolveEarlyEdgeReviewAsync()
    {
        var context = _earlyEdgeReviewContext;
        bool selected = _earlyEdgeReviewSelected;
        ClearEarlyEdgeReview();
        if (!selected) return;
        // The early choice is nonbinding. First materialization may have issued
        // a fresh frame for this exact saved runner with a different effective
        // runtime. Review only that frame; never carry a confirmation or intent
        // across an owner, runner, selection, revision or appearance change.
        if (context is { CleanSaved: true } original && _presenter is { } loaded
            && loaded.Screen.Frame is { Context.CleanSaved: true } fresh && loaded.IsCurrent(fresh)
            && fresh.Context.Owner == original.Owner && fresh.Context.CharacterId == original.CharacterId
            && fresh.Context.SelectionGeneration == original.SelectionGeneration
            && fresh.Context.Revision == original.Revision && fresh.Context.Appearance == original.Appearance)
            context = fresh.Context;
        if (_presenter is not { } presenter || context is null || Capture() != context
            || _appearanceLifetime is not { IsCancellationRequested: false }
            || _recoveryBlock is not null || presenter.Screen.Pending is not null)
        {
            _noticeAppearance = _appearance;
            _notice = EarlyEdgeFailureNotice();
            Render();
            return;
        }
        // Consume the transient choice before awaiting anything. This is the same
        // explicit confirmation, custody gate and durable command as the loaded button.
        var token = _appearanceLifetime.Token;
        await RunPanelActionAsync(async () =>
        {
            var frame = await presenter.ReviewEarlyEdgeAsync(context, token);
            if (frame is null || Capture() != context || !presenter.IsCurrent(frame)
                || frame.Actions.FirstOrDefault(a => a.Id == "edge-spend" && a.EventType == SessionEventTypes.ResourceSpend) is not { } action)
            {
                _notice = EarlyEdgeFailureNotice();
                return;
            }
            await ConfirmLocalActionAsync(presenter, frame, action);
        });
    }

    private string EarlyEdgeFailureNotice() => _presenter?.Screen.ProjectionFailure is not null
        ? "Edge review stopped because the saved Play projection could not be verified. Follow the reason below, then choose Spend 1 Edge again. No Edge was spent."
        : "Edge review could not open. Choose Reload current local play, then review Spend 1 Edge again. No Edge was spent.";

    private async Task ConfirmLocalActionAsync(Sr5LocalPlayPresenter presenter,
        Sr5LocalPlayFrame frame, Sr5LocalPlayAction action)
    {
        if (!presenter.IsCurrent(frame)) return;
        if (action.EventType == SessionPlayEventTypes.InitiativeEnd)
        {
            if (await confirm(Text("Leave turn tracking"), Text(Sr5LocalPlayActions.InitiativeEndConsequence))
                && presenter.IsCurrent(frame))
                await presenter.ApplyAsync(frame, action, true, CancellationToken.None);
            return;
        }
        var detail = action.Partial ? Text("This confirms a shortened burst using the remaining rounds. ") : "";
        if (await confirm(Text("Confirm local action"), detail + LocalActionText(action, frame)) && presenter.IsCurrent(frame))
            await presenter.ApplyAsync(frame, action, true, CancellationToken.None);
    }
}
