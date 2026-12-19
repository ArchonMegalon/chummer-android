using System.Globalization;
using Chummer.Contracts.Characters;

namespace Chummer.Android.Native;

public sealed class CareerImplantCommercePage : NativePageBase
{
    private CareerSocialEntry _entry;
    private readonly VerticalStackLayout _body = new() { Padding = new Thickness(20, 18, 20, 40), Spacing = 14 };
    private readonly List<Button> _actions = [];
    private CareerImplantCommerceScreen? _screen;
    private CareerImplantCommerceReview? _review;
    private CharacterCareerImplantCommerceReceipt? _receipt;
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
    private CareerSocialEntry? _refundDraftEntry;
    private string? _refundDraft;

    private bool IsTopPage() => Navigation.ModalStack.Count == 0
        && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this);

    internal CareerImplantCommercePage(RunnerSessionCoordinator coordinator, CareerSocialEntry entry) : base(coordinator)
    {
        _entry = entry;
        _initialNavigationAppearance = CaptureAppearanceGeneration() + 1;
        Title = Sr5CareerFlowStrings.Text("Career · Installed implants");
        AutomationId = "sr5-career-implant-commerce-page";
        Content = new ScrollView { Content = _body };
    }

    protected override Task PrepareForAppearanceRefreshAsync(CancellationToken cancellationToken)
    {
        _operation?.Cancel();
        _lifetime?.Cancel();
        _lifetime?.Dispose();
        _lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (_review is { } review) Coordinator.CancelCareerImplantCommerce(review);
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
            && Coordinator.IsCareerImplantCommerceIdentityCurrent(_entry))
            await RefreshAfterBackgroundReadAsync(appearance);
    }

    private Task EnsureAppearanceReadAsync(long appearance)
    {
        if (appearance != _readAppearance || !IsCurrentAppearanceGeneration(appearance) || !IsTopPage()
            || !Coordinator.IsCareerImplantCommerceIdentityCurrent(_entry)
            || _lifetime is not { IsCancellationRequested: false } lifetime) return Task.CompletedTask;
        return _appearanceRead ??= ReadAppearanceAsync(appearance, lifetime.Token);
    }

    private async Task ReadAppearanceAsync(long appearance, CancellationToken cancellationToken)
    {
        // Refresh the revision only on an actual appearance of this same owner/workspace activation.
        if (Coordinator.CaptureCareerSocialEntry() is not { } fresh
            || !Coordinator.IsCareerImplantCommerceIdentityCurrent(_entry)) return;
        _entry = fresh;
        bool Current() => IsCurrentAppearanceGeneration(appearance) && IsTopPage()
            && Coordinator.IsCareerImplantCommerceIdentityCurrent(fresh);
        using var load = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _body.Clear();
        _body.Add(NativeTheme.Title(Title));
        AddNotice(Sr5CareerFlowStrings.Text("Checking installed implant actions…"), "sr5-career-implant-commerce-progress");
        var stop = NativeTheme.SecondaryButton(Sr5CareerFlowStrings.Text("Stop waiting"));
        stop.AutomationId = "sr5-career-implant-commerce-stop";
        stop.Clicked += (_, _) => { if (Current()) { stop.IsEnabled = false; load.Cancel(); } };
        _body.Add(stop);
        var close = NativeTheme.SecondaryButton(PhoneStrings.Get("CommonClose", "Close"));
        close.Clicked += async (_, _) => { if (Current()) await Navigation.PopAsync(); };
        _body.Add(close);
        try { await LoadAsync(Current, load.Token); }
        catch (OperationCanceledException) when (load.IsCancellationRequested)
        {
            if (Current()) _notice = Sr5CareerFlowStrings.Text("Stopped waiting. Check any pending implant result before trying again.");
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            if (Current()) _notice = Sr5CareerFlowStrings.Text("The implant result could not be checked. Reopen this page before starting another operation.");
        }
    }

    private async Task LoadAsync(Func<bool> currentPage, CancellationToken token)
    {
        if (!currentPage()) return;
        if (_review is { } review) Coordinator.CancelCareerImplantCommerce(review);
        _review = null;
        _screen = null;
        var screen = await Coordinator.LoadCareerImplantCommerceAsync(_entry, currentPage, token);
        if (currentPage() && Coordinator.IsCareerSocialEntryCurrent(_entry)) _screen = screen;
    }

    protected override void OnDisappearing()
    {
        _operation?.Cancel();
        _lifetime?.Cancel();
        _lifetime?.Dispose();
        _lifetime = null;
        if (_review is { } review) Coordinator.CancelCareerImplantCommerce(review);
        _review = null;
        _screen = null;
        _receipt = null;
        _notice = null;
        ClearRefundDraft();
        base.OnDisappearing();
    }

    private void ClearRefundDraft()
    {
        _refundDraftEntry = null;
        _refundDraft = null;
    }

    private Func<bool> CaptureCurrentPage()
    {
        long appearance = CaptureAppearanceGeneration(), render = _renderGeneration;
        var entry = _entry;
        return () => IsCurrentAppearanceGeneration(appearance) && render == _renderGeneration
            && Coordinator.IsCareerImplantCommerceIdentityCurrent(entry)
            && Navigation.ModalStack.Count == 0 && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this);
    }

    protected override void Refresh()
    {
        ++_renderGeneration;
        var currentPage = CaptureCurrentPage();
        _body.Clear();
        _actions.Clear();
        _body.Add(NativeTheme.Title(Title));
        if (_refundDraftEntry != _entry) ClearRefundDraft();
        if (!Coordinator.IsCareerSocialEntryCurrent(_entry))
        {
            if (_review is { } stale) Coordinator.CancelCareerImplantCommerce(stale);
            _screen = null;
            _review = null;
            _receipt = null;
            _notice = null;
            ClearRefundDraft();
        }
        if (_notice is not null) _body.Add(NativeTheme.Body(_notice, NativeTheme.Muted));
        if (_receipt is { NeverApplied: false, Quote: { } savedQuote })
            AddNotice(Sr5CareerFlowStrings.Format("Implant action saved. Nuyen after: {0}.",
                savedQuote.NuyenAfter.ToString(CultureInfo.CurrentCulture)), "sr5-career-implant-commerce-saved");

        if (_screen is { Pending: { } pending } screen)
        {
            AddNotice(Sr5CareerFlowStrings.Text("An implant action is pending. Check its original result before starting another."),
                "sr5-career-implant-commerce-pending");
            AddNotice(Sr5CareerFlowStrings.Format("Saved item: {0}", pending.Command.Request.InstanceId.ToString("D")),
                "sr5-career-implant-commerce-pending-identity");
            AddAction("Check implant result", "sr5-career-implant-commerce-recover", "Checking the saved implant result…",
                currentPage, async token => await CompleteAsync(
                    await Coordinator.RecoverCareerImplantCommerceAsync(screen, currentPage, token), currentPage, token));
        }
        else if (_review is { } review)
        {
            var quote = review.Preview.Quote;
            AddQuote(quote);
            AddAction("Confirm implant action", "sr5-career-implant-commerce-confirm",
                "Saving confirmed implant action…", currentPage, async token =>
                {
                    _review = null;
                    await CompleteAsync(await Coordinator.ConfirmCareerImplantCommerceAsync(review, currentPage, token), currentPage, token);
                });
            AddAction("Cancel", "sr5-career-implant-commerce-cancel-review", "Canceling review…", currentPage, _ =>
            {
                Coordinator.CancelCareerImplantCommerce(review);
                _review = null;
                return Task.CompletedTask;
            });
        }
        else if (_screen is { Catalog: { } catalog } ready)
        {
            AddNotice(Sr5CareerFlowStrings.Text("Choose an installed implant action, then review its exact consequences."),
                "sr5-career-implant-commerce-select");
            if (catalog.Rows.Count == 0)
                AddNotice(Sr5CareerFlowStrings.Text("No installed implants are available."), "sr5-career-implant-commerce-empty");
            else
            {
                // Keep raw text (including invalid input) only for this exact owner/runner revision.
                // The live catalog is still required to parse and validate every review attempt.
                var draftEntry = _entry;
                if (_refundDraftEntry != draftEntry)
                {
                    _refundDraftEntry = draftEntry;
                    _refundDraft = catalog.RefundDefault.ToString(CultureInfo.CurrentCulture);
                }
                _body.Add(NativeTheme.FieldLabel(Sr5CareerFlowStrings.Text("Refund percentage")));
                var refund = new Entry
                {
                    AutomationId = "sr5-career-implant-commerce-refund",
                    Keyboard = Keyboard.Numeric,
                    Text = _refundDraft
                };
                _body.Add(refund);
                var refundError = NativeTheme.Body(string.Empty, NativeTheme.Muted);
                refundError.AutomationId = "sr5-career-implant-commerce-refund-error";
                refundError.IsVisible = false;
                refund.TextChanged += (_, args) =>
                {
                    if (!currentPage() || !Coordinator.IsCareerSocialEntryCurrent(draftEntry)) return;
                    _refundDraftEntry = draftEntry;
                    _refundDraft = args.NewTextValue;
                    refundError.IsVisible = false;
                };
                _body.Add(refundError);
                AddNotice(Sr5CareerFlowStrings.Format("Allowed refund: {0} to {1}; decimal places: {2}.",
                    catalog.RefundMinimum, catalog.RefundMaximum, catalog.RefundDecimalPlaces),
                    "sr5-career-implant-commerce-refund-limits");
                foreach (var row in catalog.Rows) AddInstalled(ready, row, refund, refundError, currentPage);
            }
            AddAction("Refresh installed implants", "sr5-career-implant-commerce-reload",
                "Checking installed implants…", currentPage, _ => Task.CompletedTask);
        }
        else
        {
            AddNotice(Sr5CareerFlowStrings.Text("Installed implant actions are unavailable. Reopen this page with the current saved SR5 Career runner."),
                "sr5-career-implant-commerce-unavailable");
            if (_screen?.Blocker is { } blocker) AddNotice(blocker, "sr5-career-implant-commerce-blocker");
            AddAction("Retry", "sr5-career-implant-commerce-reload", "Checking installed implants…",
                currentPage, _ => Task.CompletedTask);
        }
        _progress = NativeTheme.Body("", NativeTheme.Muted);
        _progress.AutomationId = "sr5-career-implant-commerce-progress";
        _body.Add(_progress);
        _cancel = NativeTheme.SecondaryButton(Sr5CareerFlowStrings.Text("Stop waiting"));
        _cancel.AutomationId = "sr5-career-implant-commerce-stop";
        _cancel.IsEnabled = false;
        _cancel.IsVisible = false;
        _cancel.Clicked += (_, _) =>
        {
            if (!currentPage() || _operation is null) return;
            _operation.Cancel();
            _cancel.IsEnabled = false;
            _progress.Text = Sr5CareerFlowStrings.Text("Stopping. Any submitted implant action still needs its result checked.");
        };
        _body.Add(_cancel);
        var close = NativeTheme.SecondaryButton(PhoneStrings.Get("CommonClose", "Close"));
        close.AutomationId = "sr5-career-implant-commerce-close";
        close.Clicked += async (_, _) => { if (currentPage()) await Navigation.PopAsync(); };
        _body.Add(close);
    }

    private void AddInstalled(CareerImplantCommerceScreen screen, CharacterCareerImplantCommerceRow row,
        Entry refund, Label refundError, Func<bool> currentPage)
    {
        _body.Add(NativeTheme.FieldLabel(row.Name));
        string identity = row.InstanceId?.ToString("D") ?? "missing";
        if (row.InstanceId is not null)
            AddNotice(Sr5CareerFlowStrings.Format("Saved item: {0}", identity),
                "sr5-career-implant-commerce-item-" + identity);
        foreach (string blocker in row.Blockers) AddNotice(blocker, "sr5-career-implant-commerce-row-blocker");
        foreach (var action in row.Actions)
        {
            // IDs, labels and unsupported reasons are supplied by Core. No UI support matrix.
            var button = NativeTheme.SecondaryButton(action.Name);
            button.AutomationId = "sr5-career-implant-commerce-review-" + row.InstanceId?.ToString("D") + "-" + action.Id;
            button.IsEnabled = CareerImplantCommerceModel.CanReview(row, action);
            if (action.Blocker is { Length: > 0 } blocker)
                AddNotice(blocker, button.AutomationId + "-blocker");
            button.Clicked += async (_, _) =>
            {
                if (!currentPage() || _operation is not null || screen.Catalog is not { } catalog) return;
                if (!TryReadRefund(refund.Text, catalog, out decimal percentage))
                {
                    refundError.Text = Sr5CareerFlowStrings.Text("Enter a refund percentage using the displayed limits.");
                    refundError.IsVisible = true;
                    refund.Focus();
                    return;
                }
                await ExecuteAsync("Checking implant action…", currentPage, async token =>
                {
                    var result = await Coordinator.PreviewCareerImplantCommerceAsync(screen, row, action, percentage, currentPage, token);
                    if (!currentPage()) return;
                    if (_review is { } previous) Coordinator.CancelCareerImplantCommerce(previous);
                    _review = result?.Review;
                    _notice = result?.Review is not null ? null : result?.Blocker
                        ?? Sr5CareerFlowStrings.Text("This implant action is unavailable. Refresh and review again.");
                });
            };
            if (button.IsEnabled) _actions.Add(button);
            _body.Add(button);
        }
    }

    internal static bool TryReadRefund(string? text, CharacterCareerImplantCommerceCatalog catalog, out decimal percentage)
        => Sr5PlayDecimalInput.TryParse(text, out percentage, catalog.RefundDecimalPlaces)
            && percentage >= catalog.RefundMinimum && percentage <= catalog.RefundMaximum;

    private void AddQuote(CharacterCareerImplantCommerceQuote quote)
    {
        var canonical = quote.Canonical;
        _body.Add(NativeTheme.FieldLabel(quote.Item.Name));
        AddNotice(Sr5CareerFlowStrings.Format("Saved item: {0}", quote.Item.InstanceId.ToString("D")),
            "sr5-career-implant-commerce-identity");
        AddNotice(Sr5CareerFlowStrings.Format("Implant: {0}", quote.Item.Name),
            "sr5-career-implant-commerce-source");
        AddNotice(Sr5CareerFlowStrings.Text(canonical.Action == CharacterCyberwareCommerceAction.Sell ? "Sell implant" : "Upgrade implant grade"),
            "sr5-career-implant-commerce-action");
        AddNotice(Sr5CareerFlowStrings.Format("Grade: {0} → {1}", quote.Item.Snapshot.CurrentGradeName, canonical.GradeName),
            "sr5-career-implant-commerce-grade");
        AddNotice(Sr5CareerFlowStrings.Format("Rating: {0} → {1}; refund: {2}%", quote.Item.Snapshot.CurrentRating,
            canonical.Rating, canonical.RefundPercentage),
            "sr5-career-implant-commerce-terms");
        AddNotice(Sr5CareerFlowStrings.Format("Nuyen: {0} → {1}", quote.NuyenBefore, quote.NuyenAfter),
            "sr5-career-implant-commerce-nuyen");
        AddNotice(Sr5CareerFlowStrings.Format("Installed cost: {0}; replacement cost: {1}", canonical.CurrentTotalCost, canonical.NewTotalCost),
            "sr5-career-implant-commerce-cost");
        AddNotice(Sr5CareerFlowStrings.Format("Sale credit: {0}; net cost: {1}; Nuyen change: {2}",
            canonical.SaleCredit, canonical.NetNuyenCost, canonical.NuyenDelta), "sr5-career-implant-commerce-credit");
        AddNotice(Sr5CareerFlowStrings.Format("Implant Essence: {0} → {1}; change: {2}",
            canonical.CurrentEssence, canonical.NewEssence, canonical.EssenceDelta), "sr5-career-implant-commerce-essence");
        AddNotice(Sr5CareerFlowStrings.Format("Essence hole: {0} → {1}; Essence anti-hole: {2} → {3}",
            quote.Item.Snapshot.EssenceHoleRating, canonical.NewEssenceHoleRating,
            quote.Item.Snapshot.EssenceAntiHoleRating, canonical.NewEssenceAntiHoleRating),
            "sr5-career-implant-commerce-bookkeeping");
        AddNotice(quote.Consequences, "sr5-career-implant-commerce-consequences");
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
            if (_cancel is not null)
            {
                _cancel.IsVisible = true;
                _cancel.IsEnabled = true;
            }
            if (_progress is not null) _progress.Text = Sr5CareerFlowStrings.Text(progress);
            try { await action(operation.Token); }
            catch (OperationCanceledException)
            {
                if (currentPage()) _notice = Sr5CareerFlowStrings.Text("Stopped waiting. Check any pending implant result before trying again.");
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                if (currentPage()) _notice = Sr5CareerFlowStrings.Text("The implant result could not be checked. Reopen this page before starting another operation.");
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

    private Task CompleteAsync(CareerImplantCommerceResolution? result, Func<bool> currentPage, CancellationToken token)
    {
        // Consume the review even on a null/unknown response; only the persisted intent can recover.
        if (!currentPage()) return Task.CompletedTask;
        _review = null;
        if (result is null) return Task.CompletedTask;
        if (result.Status == CareerImplantCommerceStatus.Saved || _refundDraftEntry != result.Entry)
            ClearRefundDraft();
        _entry = result.Entry;
        _receipt = result.Receipt;
        _notice = result.Status switch
        {
            CareerImplantCommerceStatus.NotApplied => Sr5CareerFlowStrings.Text("This action did not change your implant or Nuyen."),
            CareerImplantCommerceStatus.Pending => Sr5CareerFlowStrings.Text("The original implant result is unresolved. Check it again before starting another action."),
            _ => null
        };
        return Task.CompletedTask; // ExecuteAsync reloads the resolved entry or original pending intent.
    }

    private void AddNotice(string text, string id)
    {
        var label = NativeTheme.Body(text, NativeTheme.Muted);
        label.AutomationId = id;
        _body.Add(label);
    }
}
