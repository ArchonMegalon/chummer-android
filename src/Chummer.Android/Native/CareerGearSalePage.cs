using System.Globalization;
using Chummer.Application.Characters;
using Chummer.Contracts.Characters;

namespace Chummer.Android.Native;

public sealed class CareerGearSalePage : NativePageBase
{
    private CareerSocialEntry _entry;
    private CharacterCareerGearOperationKind _operationKind;
    private bool IsRemoval => _operationKind == CharacterCareerGearOperationKind.Remove;
    private string Id(string suffix) => (IsRemoval ? "sr5-career-gear-remove-" : "sr5-career-gear-sale-") + suffix;
    private void SetOperationKind(CharacterCareerGearOperationKind kind)
    {
        if (!CareerGearSaleModel.IsSupported(kind)) throw new ArgumentOutOfRangeException(nameof(kind));
        _operationKind = kind;
        Title = Sr5CareerFlowStrings.Text(IsRemoval ? "Career · Remove gear" : "Career · Sell gear");
    }
    private readonly VerticalStackLayout _body = new() { Padding = new Thickness(20, 18, 20, 40), Spacing = 14 };
    private readonly List<Button> _actions = [];
    private CareerGearSaleScreen? _screen;
    private CareerGearSaleReview? _review;
    private CharacterCareerGearSaleReceipt? _receipt;
    private IReadOnlyDictionary<(Guid, string), string>? _receiptLabels;
    private CancellationTokenSource? _lifetime;
    private CancellationTokenSource? _operation;
    private Label? _progress;
    private Button? _cancel;
    private Entry? _percentEntry;
    private long _renderGeneration;
    private string? _notice;
    private string _percentText = "";
    private Guid? _selectedId;
    private bool _draftSaveFailed;
    private CareerGearSaleStatus? _resolvedStatus;
    private readonly long _initialNavigationAppearance;
    private long _readAppearance;
    private Task? _appearanceRead;
    private Task? _initialNavigationCompletion;

    private bool IsTopPage() => Navigation.ModalStack.Count == 0
        && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this);

    internal CareerGearSalePage(RunnerSessionCoordinator coordinator, CareerSocialEntry entry,
        CharacterCareerGearOperationKind kind = CharacterCareerGearOperationKind.Sale) : base(coordinator)
    {
        _entry = entry;
        _initialNavigationAppearance = CaptureAppearanceGeneration() + 1;
        SetOperationKind(kind);
        // MAUI page identity is assigned once; the displayed operation may change during recovery.
        AutomationId = Id("page");
        Content = new ScrollView { Content = _body };
    }

    protected override Task PrepareForAppearanceRefreshAsync(CancellationToken cancellationToken)
    {
        _operation?.Cancel();
        _lifetime?.Cancel();
        _lifetime?.Dispose();
        _lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (_review is { } review) Coordinator.CancelCareerGearSale(review);
        _review = null;
        _screen = null;
        _receipt = null;
        _receiptLabels = null;
        _resolvedStatus = null;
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
            && Coordinator.IsCareerGearSaleIdentityCurrent(_entry))
            await RefreshAfterBackgroundReadAsync(appearance);
    }

    private Task EnsureAppearanceReadAsync(long appearance)
    {
        if (appearance != _readAppearance || !IsCurrentAppearanceGeneration(appearance) || !IsTopPage()
            || !Coordinator.IsCareerGearSaleIdentityCurrent(_entry)
            || _lifetime is not { IsCancellationRequested: false } lifetime) return Task.CompletedTask;
        return _appearanceRead ??= ReadAppearanceAsync(lifetime.Token);
    }

    private async Task ReadAppearanceAsync(CancellationToken cancellationToken)
    {
        // Refresh the revision only on an actual appearance of this same owner/workspace activation.
        if (Coordinator.CaptureCareerSocialEntry() is not { } fresh
            || !Coordinator.IsCareerGearSaleIdentityCurrent(_entry)) return;
        _entry = fresh;
        await ReadInventoryAsync(cancellationToken);
    }

    private bool HasFinalOutcome => _resolvedStatus is CareerGearSaleStatus.Saved
        or CareerGearSaleStatus.HistoricalSaved or CareerGearSaleStatus.NotApplied;

    private async Task ReadInventoryAsync(CancellationToken lifetime)
    {
        // Retire the action buttons before installing a separate, read-only wait.
        // Stopping this read must never cancel or replay the original change.
        ++_renderGeneration;
        var currentPage = CaptureCurrentPage();
        using var load = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
        bool waiting = true;
        bool Current() => waiting && currentPage();
        ClearControls();
        _body.Add(NativeTheme.Title(Title));
        if (Coordinator.IsCareerSocialEntryCurrent(_entry)) AddOutcome(includeReceipt: false);
        AddNotice(Sr5CareerFlowStrings.Text("Checking saved gear…"), Id("progress"));
        var stop = NativeTheme.SecondaryButton(Sr5CareerFlowStrings.Text("Stop waiting"));
        stop.AutomationId = Id("stop");
        stop.Clicked += (_, _) => { if (Current()) { stop.IsEnabled = false; load.Cancel(); } };
        _body.Add(stop);
        var close = NativeTheme.SecondaryButton(PhoneStrings.Get("CommonClose", "Close"));
        close.AutomationId = Id("close");
        close.Clicked += async (_, _) => { if (Current()) await Navigation.PopAsync(); };
        _body.Add(close);
        try { await LoadAsync(Current, load.Token); }
        catch (OperationCanceledException) when (load.IsCancellationRequested)
        {
            if (Current() && !HasFinalOutcome)
                _notice ??= Sr5CareerFlowStrings.Text("Stopped waiting. Check any pending gear result before trying again.");
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            if (Current() && !HasFinalOutcome)
                _notice ??= Sr5CareerFlowStrings.Text("The gear result could not be checked. Reopen this page before starting another operation.");
        }
        finally { waiting = false; }
    }

    private async Task LoadAsync(Func<bool> currentPage, CancellationToken token)
    {
        if (!currentPage()) return;
        var rejectedDraft = _draftSaveFailed ? _screen : null;
        if (_review is { } review) Coordinator.CancelCareerGearSale(review);
        _review = null;
        _screen = null;
        var read = Coordinator.LoadCareerGearSaleAsync(_entry, currentPage, token, _operationKind);
        CareerGearSaleScreen? screen;
        try
        {
            // A synchronous Core catalog read may still own the activation gate.
            // Only the wait is cancellable. Never publish its late result.
            screen = await read.WaitAsync(token);
            token.ThrowIfCancellationRequested();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            _ = read.ContinueWith(static failed => { _ = failed.Exception; },
                CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
            throw;
        }
        if (currentPage() && Coordinator.IsCareerSocialEntryCurrent(_entry))
        {
            _screen = screen;
            // Original custody wins over the hub entry, including cold recovery of the other kind.
            if (screen is not null) SetOperationKind(screen.OperationKind);
            if (screen?.Catalog is not null)
            {
                // A failed draft write must not replace the visible edits with the older saved draft.
                // Still read the journal first: pending work or a changed binding always wins.
                _draftSaveFailed = screen.Pending is null && rejectedDraft is { Pending: null, Catalog: { } rejectedCatalog }
                    && rejectedDraft.OperationKind == screen.OperationKind && rejectedCatalog.Binding == screen.Catalog.Binding;
                if (!_draftSaveFailed)
                {
                    _percentText = screen.Draft?.PercentText ?? "";
                    _selectedId = screen.Draft?.InstanceId;
                }
                if (!screen.Catalog.Nodes.Any(n => n.InstanceId == _selectedId)) _selectedId = null;
            }
        }
    }

    protected override void OnDisappearing()
    {
        ++_renderGeneration;
        _operation?.Cancel();
        _lifetime?.Cancel();
        _lifetime?.Dispose();
        _lifetime = null;
        ClearControls();
        if (_review is { } review) Coordinator.CancelCareerGearSale(review);
        _review = null;
        _screen = null;
        _receipt = null;
        _receiptLabels = null;
        _resolvedStatus = null;
        _notice = null;
        base.OnDisappearing();
    }

    private Func<bool> CaptureCurrentPage()
    {
        long appearance = CaptureAppearanceGeneration(), render = _renderGeneration;
        var entry = _entry;
        return () => IsCurrentAppearanceGeneration(appearance) && render == _renderGeneration
            && Coordinator.IsCareerGearSaleIdentityCurrent(entry)
            && Navigation.ModalStack.Count == 0 && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this);
    }

    private void ClearControls()
    {
        _body.Clear();
        _actions.Clear();
        _percentEntry = null;
        _progress = null;
        _cancel = null;
    }

    private void AddOutcome(bool includeReceipt)
    {
        if (_notice is not null) _body.Add(NativeTheme.Body(_notice, NativeTheme.Muted));
        if (_resolvedStatus is CareerGearSaleStatus.Saved or CareerGearSaleStatus.HistoricalSaved)
        {
            AddNotice(Sr5CareerFlowStrings.Text(_resolvedStatus == CareerGearSaleStatus.HistoricalSaved
                ? (IsRemoval ? "The original removal was saved to the earlier runner. No gear was removed from this runner again."
                    : "The original sale was saved to the earlier runner. This runner was not sold from again.")
                : (IsRemoval ? "Gear removed." : "Gear sale saved.")), Id("saved"));
            if (includeReceipt && _receipt is { } receipt) AddQuote(receipt.Command, saved: true);
        }
        else if (_resolvedStatus == CareerGearSaleStatus.NotApplied)
            AddNotice(Sr5CareerFlowStrings.Text(IsRemoval ? "The original removal was confirmed not applied. No gear was removed by that operation."
                : "The original sale was confirmed not applied. No gear was sold by that operation."),
                Id("not-applied"));
    }

    protected override void Refresh()
    {
        ++_renderGeneration;
        var currentPage = CaptureCurrentPage();
        ClearControls();
        _body.Add(NativeTheme.Title(Title));
        if (!Coordinator.IsCareerSocialEntryCurrent(_entry))
        {
            if (_review is { } stale) Coordinator.CancelCareerGearSale(stale);
            _screen = null;
            _review = null;
            _receipt = null;
            _receiptLabels = null;
            _resolvedStatus = null;
            _notice = null;
        }
        AddOutcome(includeReceipt: true);

        if (_screen?.Pending is not null)
        {
            AddNotice(Sr5CareerFlowStrings.Text(IsRemoval ? "An original gear removal is unresolved. Check its result before starting another gear change."
                : "An original gear sale is unresolved. Check its result before starting another gear change."),
                Id("pending"));
            var screen = _screen;
            AddAction(IsRemoval ? "Check original removal result" : "Check original sale result", Id("recover"), IsRemoval ? "Checking the original removal result…" : "Checking the original sale result…",
                currentPage, async token => await CompleteAsync(
                    await Coordinator.RecoverCareerGearSaleAsync(screen, currentPage, token), currentPage, token));
        }
        else if (_review is { } review)
        {
            // Keep the labels actually rendered before the inventory can be reordered or refreshed.
            var labels = new Dictionary<(Guid, string), string>();
            AddQuote(review.Preview, catalog: review.Screen.Catalog, reviewedLabels: labels);
            AddAction(IsRemoval ? "Confirm removal" : "Confirm sale", Id("confirm"),
                IsRemoval ? "Saving confirmed removal…" : "Saving confirmed sale…", currentPage, async token =>
                {
                    _receiptLabels = null;
                    _review = null;
                    await CompleteAsync(await Coordinator.ConfirmCareerGearSaleAsync(review, currentPage, token),
                        currentPage, token, review, labels);
                });
            AddAction("Cancel", Id("cancel-review"), "Canceling review…", currentPage, _ =>
            {
                Coordinator.CancelCareerGearSale(review);
                _review = null;
                _receiptLabels = null;
                return Task.CompletedTask;
            });
        }
        else if (_screen is { Catalog: { } catalog } ready)
        {
            AddNotice(Sr5CareerFlowStrings.Text(IsRemoval ? "Remove a whole saved stack and its supported contents. Review every item before confirming. Partial stacks and unsupported dependencies are unavailable."
                : "Sell the entire saved stack of supported gear. Partial stacks and gear with unsupported dependencies are unavailable."),
                Id("select"));
            Entry? percent = null;
            if (!IsRemoval)
            {
                _body.Add(NativeTheme.FieldLabel(Sr5CareerFlowStrings.Text("Resale percentage")));
                percent = new Entry
                {
                    AutomationId = Id("percent"), Keyboard = Keyboard.Numeric,
                    Text = _percentText, MaxLength = 64,
                    Placeholder = Sr5CareerFlowStrings.Text("Enter a percentage")
                };
                _percentEntry = percent;
                percent.TextChanged += (_, _) =>
                {
                    if (!currentPage() || _operation is not null) return;
                    _percentText = percent?.Text ?? "";
                    PersistDraft(ready, currentPage);
                };
                _body.Add(percent);
                AddNotice(Sr5CareerFlowStrings.Format("Enter {0} to {1} percent, with at most {2} decimal places. No rate is preselected.",
                    CharacterCareerGearSaleAuthority.MinimumResalePercent, CharacterCareerGearSaleAuthority.MaximumResalePercent,
                    CharacterCareerGearSaleAuthority.ResalePercentDecimalPlaces), Id("percent-limits"));
            }
            if (catalog.Nodes.Count == 0)
                AddNotice(Sr5CareerFlowStrings.Text("No saved gear is available."), Id("empty"));
            foreach (var display in CareerGearSaleModel.DisplayItems(catalog.Nodes))
                AddInstalled(ready, display, percent, currentPage);
            AddAction("Refresh saved gear", Id("reload"),
                "Checking saved gear…", currentPage, _ => Task.CompletedTask);
        }
        else
        {
            if (HasFinalOutcome)
                AddNotice(Sr5CareerFlowStrings.Text("Couldn’t load your inventory. Refresh to see your saved gear."),
                    Id("inventory-refresh"));
            else
                AddNotice(Sr5CareerFlowStrings.Text(IsRemoval ? "Gear removal is unavailable. Reopen this page with the current saved SR5 Career runner."
                    : "Gear sales are unavailable. Reopen this page with the current saved SR5 Career runner."),
                    Id("unavailable"));
            if (_screen?.Blocker is { } blocker) AddTechnicalDetails(blocker, Id("blocker"));
            AddAction(HasFinalOutcome ? "Refresh saved gear" : "Retry", Id("reload"), "Checking saved gear…",
                currentPage, _ => Task.CompletedTask);
        }
        _progress = NativeTheme.Body("", NativeTheme.Muted);
        _progress.AutomationId = Id("progress");
        _progress.IsVisible = false;
        _body.Add(_progress);
        _cancel = NativeTheme.SecondaryButton(Sr5CareerFlowStrings.Text("Stop waiting"));
        _cancel.AutomationId = Id("stop");
        _cancel.IsVisible = false;
        _cancel.IsEnabled = false;
        _cancel.Clicked += (_, _) =>
        {
            if (!currentPage() || _operation is null) return;
            _cancel.IsEnabled = false;
            _progress.Text = Sr5CareerFlowStrings.Text("Stopping. Any submitted gear change still needs its result checked.");
            _operation.Cancel();
        };
        _body.Add(_cancel);
        var close = NativeTheme.SecondaryButton(PhoneStrings.Get("CommonClose", "Close"));
        close.AutomationId = Id("close");
        close.Clicked += async (_, _) => { if (currentPage()) await Navigation.PopAsync(); };
        _body.Add(close);
    }

    private bool PersistDraft(CareerGearSaleScreen screen, Func<bool> currentPage)
    {
        try
        {
            if (Coordinator.SaveCareerGearSaleDraft(screen, _selectedId, _percentText, currentPage))
            {
                _draftSaveFailed = false;
                return true;
            }
        }
        catch (Exception error) when (error is not OutOfMemoryException) { }
        _draftSaveFailed = true;
        _notice = Sr5CareerFlowStrings.Text("Your gear draft could not be saved. Reopen this page before reviewing a change.");
        ShowProgress(_notice);
        return false;
    }

    private void AddInstalled(CareerGearSaleScreen screen, CareerGearSaleItemDisplay display,
        Entry? percent, Func<bool> currentPage)
    {
        var row = display.Item;
        string identity = row.InstanceId?.ToString("D") ?? "missing";
        AddItemLabel(display.Label, Id("item-label-") + identity);
        if (row.InstanceId is { } id && id != Guid.Empty)
            AddIdentityDetails(Sr5CareerFlowStrings.Format("Saved item: {0}", identity), Id("item-") + identity,
                "Show saved item ID", "Hide saved item ID");
        else AddNotice(Sr5CareerFlowStrings.Text("This item has no usable saved identity."), Id("item-") + identity);
        if (display.Quantity is { } quantity)
            AddNotice(Sr5CareerFlowStrings.Format("Whole stack: {0}", quantity), Id("quantity-") + identity);
        if (_selectedId == row.InstanceId && _selectedId is not null)
            AddNotice(Sr5CareerFlowStrings.Text(_draftSaveFailed
                ? "Your gear draft could not be saved. Reopen this page before reviewing a change."
                : "Selected in your saved draft"), Id("selected"));
        foreach (string blocker in CareerGearSaleModel.Blockers(row, screen.OperationKind))
        {
            AddNotice(IsRemoval ? CareerGearSaleModel.RemovalUnavailable(blocker) : CareerGearSaleModel.Unavailable(blocker), Id("row-blocker"));
            AddTechnicalDetails(blocker, Id("row-details"));
        }
        var button = NativeTheme.SecondaryButton(Sr5CareerFlowStrings.Text(IsRemoval ? "Review removal" : "Review sale"));
        button.AutomationId = Id("review-") + identity;
        button.IsEnabled = CareerGearSaleModel.CanReview(row, screen.OperationKind);
        button.Clicked += async (_, _) => await ExecuteAsync(IsRemoval ? "Checking removal plan…" : "Checking sale quote…", currentPage, async token =>
        {
            if (!CareerGearSaleModel.CanReview(row, screen.OperationKind)) return;
            _selectedId = row.InstanceId;
            _percentText = percent?.Text ?? "";
            if (!PersistDraft(screen, currentPage)) return;
            decimal percentage = 0m;
            if (!IsRemoval && !CareerGearSaleModel.TryPercent(_percentText, out percentage))
            {
                _notice = Sr5CareerFlowStrings.Text("Enter an explicit resale percentage using the displayed limits.");
                return;
            }
            var result = IsRemoval
                ? await Coordinator.PreviewCareerGearRemovalAsync(screen, row, currentPage, token)
                : await Coordinator.PreviewCareerGearSaleAsync(screen, row, percentage, currentPage, token);
            if (!currentPage()) return;
            if (_review is { } previous) Coordinator.CancelCareerGearSale(previous);
            _review = result?.Review;
            _receipt = null;
            _receiptLabels = null;
            _resolvedStatus = null;
            _notice = result?.Review is not null ? null
                : Sr5CareerFlowStrings.Text(IsRemoval ? "This removal is unavailable. Refresh saved gear and review again."
                    : "This sale is unavailable. Refresh saved gear and review again.");
        });
        if (button.IsEnabled) _actions.Add(button);
        _body.Add(button);
    }

    private void AddQuote(CharacterCareerGearSaleCommand command, bool saved = false,
        CharacterCareerGearSaleCatalog? catalog = null, Dictionary<(Guid, string), string>? reviewedLabels = null)
    {
        var quote = command.Quote;
        string prefix = Id(saved ? "receipt-" : "");
        var displays = CareerGearSaleModel.DisplayItems(catalog?.Nodes ?? [quote.Item]);
        string ItemLabel(Guid? instanceId, string revision, string fallback)
        {
            if (saved && instanceId is { } id && _receiptLabels?.TryGetValue((id, revision), out var label) == true)
                return label;
            if (displays.Where(display => display.Item.InstanceId == instanceId && display.Item.NodeRevision == revision)
                .ToArray() is not [var match]) return fallback;
            if (reviewedLabels is not null && instanceId is { } reviewedId && reviewedId != Guid.Empty)
                reviewedLabels[(reviewedId, revision)] = match.Label;
            return match.Label;
        }
        if (command.Request.OperationKind == CharacterCareerGearOperationKind.Remove)
        {
            // This is Core's issued preorder tree witness; Android derives no deletion authority from XML.
            AddNotice(Sr5CareerFlowStrings.Text(saved ? "Removed items" : "Items to remove"), prefix + "items");
            foreach (var item in quote.RemovedItems!)
            {
                AddNotice(Sr5CareerFlowStrings.Format("{0} · entire stack: {1}",
                    ItemLabel(item.InstanceId, item.NodeRevision, item.Name), item.Quantity),
                    prefix + "item-" + item.InstanceId.ToString("D"));
                AddIdentityDetails(Sr5CareerFlowStrings.Format("Saved item: {0}", item.InstanceId),
                    prefix + "identity-" + item.InstanceId.ToString("D"), "Show saved item ID", "Hide saved item ID");
            }
            AddNotice(Sr5CareerFlowStrings.Text("The listed whole stacks leave inventory. Nuyen and existing purchase and expense history stay unchanged."),
                prefix + "consequences");
            return;
        }
        AddItemLabel(ItemLabel(quote.Item.InstanceId, quote.Item.NodeRevision, quote.Item.Name), prefix + "item-label");
        AddIdentityDetails(Sr5CareerFlowStrings.Format("Saved item: {0}", quote.Item.InstanceId), prefix + "identity",
            "Show saved item ID", "Hide saved item ID");
        AddNotice(Sr5CareerFlowStrings.Format("Entire stack: {0} · resale: {1}%", quote.Item.Cost!.Quantity,
            command.Request.ResalePercent), prefix + "terms");
        AddNotice(Sr5CareerFlowStrings.Format("Stack cost: {0} · sale proceeds: {1}", quote.TotalCost, quote.Proceeds), prefix + "proceeds");
        AddNotice(Sr5CareerFlowStrings.Format("Nuyen: {0} → {1}", quote.Item.Nuyen, quote.NuyenAfter), prefix + "nuyen");
        // ExpenseXml is issued and validated by Core. The UI never materializes it into a workspace.
        var expense = System.Xml.Linq.XElement.Parse(quote.ExpenseXml);
        AddNotice(Sr5CareerFlowStrings.Format("Sale expense: {0} · {1} nuyen · {2}",
            (string?)expense.Element("reason") ?? "", (string?)expense.Element("amount") ?? "",
            command.Request.ExpenseDate.ToLocalTime().ToString("g", CultureInfo.CurrentCulture)), prefix + "expense");
        AddIdentityDetails(Sr5CareerFlowStrings.Format("Expense identity: {0}", command.Request.ExpenseId), prefix + "expense-id",
            "Show expense ID", "Hide expense ID");
        AddNotice(Sr5CareerFlowStrings.Text("The entire stack leaves inventory. A sale expense is recorded even when the percentage is zero."),
            prefix + "consequences");
    }

    private void AddItemLabel(string text, string id)
    {
        var label = NativeTheme.FieldLabel(text);
        label.AutomationId = id;
        _body.Add(label);
    }

    private void AddIdentityDetails(string text, string id, string show, string hide)
    {
        // Item/expense identity is useful for an informed choice in release builds too.
        // NativeTheme.TechnicalDetails is reserved for debug diagnostics and may be unavailable.
        var currentPage = CaptureCurrentPage();
        var details = NativeTheme.Body(text, NativeTheme.Muted);
        details.AutomationId = id;
        details.IsVisible = false;
        var toggle = NativeTheme.SecondaryButton(Sr5CareerFlowStrings.Text(show));
        toggle.AutomationId = id + "-toggle";
        toggle.Clicked += (_, _) =>
        {
            if (!currentPage()) return;
            details.IsVisible = !details.IsVisible;
            toggle.Text = Sr5CareerFlowStrings.Text(details.IsVisible ? hide : show);
        };
        _body.Add(toggle);
        _body.Add(details);
    }

    private void AddTechnicalDetails(string reason, string id)
    {
        var details = NativeTheme.Body(reason, NativeTheme.Muted);
        details.AutomationId = id + "-value";
        _body.Add(NativeTheme.TechnicalDetails(details, id, CaptureCurrentPage()));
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

    private void ShowProgress(string message)
    {
        if (_progress is null) return;
        _progress.Text = message;
        _progress.IsVisible = true;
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
            if (_percentEntry is not null) _percentEntry.IsEnabled = false;
            ShowProgress(Sr5CareerFlowStrings.Text(progress));
            if (_cancel is not null)
            {
                _cancel.IsEnabled = true;
                _cancel.IsVisible = true;
            }
            try { await action(operation.Token); }
            catch (OperationCanceledException)
            {
                if (currentPage()) _notice = Sr5CareerFlowStrings.Text("Stopped waiting. Check any pending gear result before trying again.");
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                if (currentPage()) _notice = Sr5CareerFlowStrings.Text("The gear result could not be checked. Reopen this page before starting another operation.");
            }
            finally
            {
                // A cancellation/write failure may have left durable intent. Reload that exact journal,
                // using the still-live page token, before enabling any new attempt.
                try
                {
                    if (currentPage() && _lifetime is { IsCancellationRequested: false } lifetime && _review is null)
                        await ReadInventoryAsync(lifetime.Token);
                }
                finally
                {
                    if (ReferenceEquals(_operation, operation)) _operation = null;
                }
            }
        });
    }

    private Task CompleteAsync(CareerGearSaleResolution? result, Func<bool> currentPage, CancellationToken token,
        CareerGearSaleReview? confirmedReview = null, IReadOnlyDictionary<(Guid, string), string>? reviewedLabels = null)
    {
        // Consume the review even on a null/unknown response; only the persisted intent can recover.
        if (!currentPage()) return Task.CompletedTask;
        _review = null;
        _receiptLabels = null;
        if (result is null) return Task.CompletedTask;
        // Labels describe this immediate review only. Core still owns receipt validation and settlement.
        if (!token.IsCancellationRequested && result.Status == CareerGearSaleStatus.Saved
            && confirmedReview is { } review && result.Receipt is { } receipt
            && result.OperationKind == review.Screen.OperationKind
            && result.OperationKind == review.Preview.Request.OperationKind
            && review.Screen.AdmittedOwner == review.Screen.Entry.Owner
            && result.Entry.Owner == review.Screen.AdmittedOwner
            && Coordinator.IsCareerGearSaleIdentityCurrent(review.Screen.Entry)
            && Coordinator.IsCareerSocialEntryCurrent(result.Entry)
            && CharacterCareerGearSaleTransaction.Same(receipt.Command, review.Preview with { ExplicitlyConfirmed = true }))
            _receiptLabels = reviewedLabels;
        _entry = result.Entry;
        SetOperationKind(result.OperationKind);
        _receipt = result.Receipt;
        _resolvedStatus = result.Status;
        _notice = result.Status == CareerGearSaleStatus.Pending
            ? Sr5CareerFlowStrings.Text("The original gear result is unresolved. Check it again before starting another action.") : null;
        return Task.CompletedTask; // ExecuteAsync reloads the resolved entry or original pending intent.
    }

    private void AddNotice(string text, string id)
    {
        var label = NativeTheme.Body(text, NativeTheme.Muted);
        label.AutomationId = id;
        _body.Add(label);
    }
}
