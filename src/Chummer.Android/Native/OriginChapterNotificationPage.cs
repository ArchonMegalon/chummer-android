using Chummer.Android.Platform;

namespace Chummer.Android.Native;

// A notification opens the complete, specifically addressed chapter. It never
// redirects to Creation, accepts prose, or creates/reconciles a generation.
internal sealed class OriginChapterNotificationPage(
    RunnerSessionCoordinator coordinator, OriginChapterNotificationQueue queue, OriginChapterNotificationRoute expectedRoute) : NativePageBase(coordinator)
{
    private readonly OriginChapterNotificationCopy _copy = OriginChapterNotificationCopy.Resolve();
    private OriginChapterNotificationRoute? _route;
    private RetainedOriginBook? _book;
    private string? _text;
    private long _refreshRevision;
    private CancellationTokenSource? _refreshCancellation;

    protected override void OnAppearing()
    {
        Title = _copy.Title;
        AutomationId = "origin-notification-chapter";
        Show(_copy.Loading);
        base.OnAppearing();
    }

    protected override async Task PrepareForAppearanceRefreshAsync(CancellationToken ct)
    {
        long appearance = CaptureAppearanceGeneration();
        _text = null; _book = null; _route = null;
        using var ownerLifetime = CancellationTokenSource.CreateLinkedTokenSource(ct);
        ct = ownerLifetime.Token;
        // Changed runs at the owner transition, before an old operation can be
        // admitted after waiting for the coordinator's activation gate.
        void OnOwnerChanged(object? sender, EventArgs args)
        {
            if (!queue.IsCurrent(expectedRoute))
            {
                // An event already captured by another thread can arrive after
                // the appearance has detached and disposed its lifetime.
                try { ownerLifetime.Cancel(); }
                catch (ObjectDisposedException) { }
            }
        }
        Coordinator.Changed += OnOwnerChanged;
        bool Current() => IsCurrentAppearanceGeneration(appearance) && !ct.IsCancellationRequested;
        try
        {
            OnOwnerChanged(null, EventArgs.Empty);
            await OriginChapterNotificationHandoff.WaitWhilePendingAsync(
                () => Coordinator.CaptureInitialPhoneRouteReadiness().Kind == PhoneInitialRouteReadinessKind.Pending,
                handler => Coordinator.Changed += handler, handler => Coordinator.Changed -= handler, ct);
            if (!Current() || Coordinator.CaptureInitialPhoneRouteReadiness().Kind != PhoneInitialRouteReadinessKind.Ready)
                return;
            var route = await queue.ResolveAsync(expectedRoute.Notice.Token, ct);
            if (route is null || route.Owner != expectedRoute.Owner
                || route.Notice.SourceDigest != expectedRoute.Notice.SourceDigest
                || route.Notice.CompletedTextDigest != expectedRoute.Notice.CompletedTextDigest
                || !Current() || !SessionOwnerMatches(route)) return;
            string workspace = route.Notice.Source.WorkspaceId;
            if (Coordinator.State.WorkspaceId?.Value != workspace)
            {
                var target = Coordinator.State.OpenWorkspaces.SingleOrDefault(w => w.Id.Value == workspace);
                if (target is null) return; // no file import, online adoption, or implicit owner change
                // The owner-change observer cancels the activation-gate wait.
                // Core retains its own owner admission; never enter it while
                // holding the notification queue's credential lease.
                ct.ThrowIfCancellationRequested();
                if (!SessionOwnerMatches(route)) return;
                var activated = await Coordinator.SwitchWorkspaceAsync(target, ct);
                if (activated is null || !Current() || !OwnerMatches(route)) return;
            }
            var loaded = await Coordinator.LoadOriginBookReaderAsync(ct, Current);
            if (!Current() || !OwnerMatches(route) || Coordinator.State.WorkspaceId?.Value != workspace
                || loaded.Book is not { } book || !Coordinator.IsRetainedOriginBookCurrent(book)) return;
            var chapter = book.Chapters.SingleOrDefault(c => c.ChapterId == route.Notice.Source.ChapterId);
            if (chapter is null) return;
            var source = book.AuthoringSource(chapter);
            if (!OriginChapterNotificationQueue.MatchesSource(route.Notice, source)) return;
            var read = await queue.ReadForTapAsync(route, source, ct);
            if (read is null || !Current() || !OwnerMatches(route) || !Coordinator.IsRetainedOriginBookCurrent(book)) return;
            await queue.RunCurrentAsync(route, () =>
            {
                if (!Current() || !OwnerMatches(route) || !Coordinator.IsRetainedOriginBookCurrent(book)) return;
                _route = route; _book = book; _text = read.Text;
            }, ct);
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or IOException
            or UnauthorizedAccessException or System.Text.Json.JsonException or OperationCanceledException) { }
        finally
        {
            Coordinator.Changed -= OnOwnerChanged;
        }
    }

    private bool SessionOwnerMatches(OriginChapterNotificationRoute route)
        => SessionOwnerMatches(queue, route, Coordinator.CaptureInitialPhoneRouteReadiness());

    // Before activation there may be no displayed workspace, or a different one.
    // Readiness captures the live authority and checks the initialized session;
    // the queue also fences account/grant changes after that capture.
    internal static bool SessionOwnerMatches(OriginChapterNotificationQueue queue,
        OriginChapterNotificationRoute route, PhoneInitialRouteReadiness session)
        => session is { Kind: PhoneInitialRouteReadinessKind.Ready, Owner: { IsValid: true } owner }
            && queue.IsCurrent(route) && owner.Owner.Value == route.Owner.OwnerKey
            && owner.AuthorityInstanceId + ":" + owner.TransitionRevision == route.Owner.Epoch;

    private bool OwnerMatches(OriginChapterNotificationRoute route)
        => queue.IsCurrent(route) && Coordinator.State.DisplayOwnerContext is { } owner
            && owner.Owner.Value == route.Owner.OwnerKey
            && owner.AuthorityInstanceId + ":" + owner.TransitionRevision == route.Owner.Epoch;

    protected override void Refresh()
    {
        // A held writer means loading, not revoked authority. Never block UI.
        _refreshCancellation?.Cancel();
        _refreshCancellation?.Dispose();
        _refreshCancellation = new();
        Show(_copy.Loading);
        _ = RefreshAuthorizedAsync(++_refreshRevision, CaptureAppearanceGeneration(), _refreshCancellation.Token);
    }

    private async Task RefreshAuthorizedAsync(long revision, long appearance, CancellationToken ct)
    {
        bool Current() => !ct.IsCancellationRequested && revision == _refreshRevision && IsCurrentAppearanceGeneration(appearance);
        try
        {
            if (_route is { } route && _book is { } book && _text is { } text)
            {
                bool shown = false;
                await queue.RunCurrentAsync(route, () =>
                {
                    if (!Current() || _route != route || _book != book || !OwnerMatches(route)
                        || !Coordinator.IsRetainedOriginBookCurrent(book)) return;
                    Show(text);
                    shown = true;
                }, ct);
                if (shown || !Current()) return;
            }
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or IOException
            or UnauthorizedAccessException or System.Text.Json.JsonException or OperationCanceledException) { }
        if (!Current()) return;
        _text = null; _book = null; _route = null;
        Show(_copy.Unavailable);
    }

    private void Show(string text)
    {
        var label = NativeTheme.Body(text);
        label.AutomationId = "origin-notification-full-chapter";
        Content = new ScrollView { Content = new VerticalStackLayout { Padding = 20, Children = { label } } };
    }

    protected override void OnDisappearing()
    {
        ++_refreshRevision;
        _refreshCancellation?.Cancel();
        _refreshCancellation?.Dispose();
        _refreshCancellation = null;
        _text = null; _book = null; _route = null;
        Show(_copy.Loading);
        base.OnDisappearing();
    }
}
