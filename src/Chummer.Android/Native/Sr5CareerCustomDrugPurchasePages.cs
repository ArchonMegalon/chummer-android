using System.Globalization;
using Chummer.Contracts.Characters;

namespace Chummer.Android.Native;

public sealed class Sr5CareerCustomDrugPurchasePage : NativePageBase
{
    private CareerSocialEntry _entry;
    private readonly VerticalStackLayout _body = new() { Padding = new Thickness(20, 18, 20, 40), Spacing = 14 };
    private CareerCustomDrugPurchaseScreen? _screen;
    private CareerCustomDrugPurchaseReview? _review;
    private CancellationTokenSource? _lifetime;
    private long _renderGeneration;
    private bool _busy;
    private bool _catalogStale;
    private bool _awaitingCatalogAfterSettlement;
    private string? _notice;
    private string _search = "";
    private int _visibleRows = 40;
    private readonly long _initialNavigationAppearance;
    private long _readAppearance;
    private Task? _appearanceRead;

    internal Sr5CareerCustomDrugPurchasePage(RunnerSessionCoordinator coordinator, CareerSocialEntry entry) : base(coordinator)
    {
        _entry = entry;
        _initialNavigationAppearance = CaptureAppearanceGeneration() + 1;
        Title = Text("Career · Buy more doses");
        AutomationId = "sr5-career-custom-drug-purchase-page";
        Content = new ScrollView { Content = _body };
    }

    private static string Text(string text) => Sr5CareerFlowStrings.Text(text);
    private static string Number(decimal number) => number.ToString(CultureInfo.CurrentCulture);

    protected override Task PrepareForAppearanceRefreshAsync(CancellationToken cancellationToken)
    {
        _lifetime?.Cancel();
        _lifetime?.Dispose();
        _lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _screen?.Invalidate();
        _screen = null;
        if (_review is { } review) Coordinator.CancelCareerCustomDrugPurchase(review);
        _review = null;
        _notice = null;
        _awaitingCatalogAfterSettlement = false;
        // Keep the owner/activation identity; a later genuine appearance may refresh its saved revision.
        if (Coordinator.IsCareerCustomDrugPurchaseIdentityCurrent(_entry)
            && Coordinator.CaptureCareerSocialEntry() is { } fresh) _entry = fresh;
        _readAppearance = CaptureAppearanceGeneration();
        _appearanceRead = null;
        return EnsureAppearanceReadAsync(_readAppearance);
    }

    // MAUI may call OnAppearing before PushAsync installs the new stack top.
    // The root route awaits this admission after PushAsync; no timer or relaxed guard.
    internal async Task CompleteInitialNavigationAsync()
    {
        long appearance = _initialNavigationAppearance;
        if (!IsCurrentAppearanceGeneration(appearance)) return;
        await EnsureAppearanceReadAsync(appearance);
        if (IsCurrentAppearanceGeneration(appearance) && IsTopPage()
            && Coordinator.IsCareerSocialEntryCurrent(_entry))
            await RefreshAfterBackgroundReadAsync(appearance);
    }

    private bool IsTopPage() => Navigation.ModalStack.Count == 0
        && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this);

    private Task EnsureAppearanceReadAsync(long appearance)
    {
        if (appearance != _readAppearance || !IsCurrentAppearanceGeneration(appearance)
            || !IsTopPage() || !Coordinator.IsCareerSocialEntryCurrent(_entry)
            || _lifetime is not { IsCancellationRequested: false } lifetime) return Task.CompletedTask;
        bool Current() => !lifetime.IsCancellationRequested && IsCurrentAppearanceGeneration(appearance)
            && IsTopPage() && Coordinator.IsCareerCustomDrugPurchaseIdentityCurrent(_entry);
        return _appearanceRead ??= LoadAsync(Current, lifetime.Token);
    }

    private async Task LoadAsync(Func<bool> currentPage, CancellationToken token)
    {
        if (_review is { } old) Coordinator.CancelCareerCustomDrugPurchase(old);
        _review = null;
        _screen?.Invalidate();
        _screen = null;
        _catalogStale = false;
        ActivityIndicator? progress = null;
        if (_awaitingCatalogAfterSettlement && _notice is { } settled && !token.IsCancellationRequested
            && currentPage() && Coordinator.IsCareerSocialEntryCurrent(_entry))
        {
            // The original journal is resolved. Only the next catalog is still loading.
            _body.Clear();
            _body.Add(NativeTheme.Title(Title));
            Notice(settled, "sr5-career-custom-drug-purchase-notice");
            progress = PurchaseProgress();
            _body.Add(progress);
        }
        try
        {
            var screen = await Coordinator.LoadCareerCustomDrugPurchaseAsync(_entry, currentPage, token);
            if (token.IsCancellationRequested || !currentPage() || !Coordinator.IsCareerSocialEntryCurrent(_entry)) return;
            _screen = screen;
            if (screen?.Pending is not null || !CanReloadCatalog()) _awaitingCatalogAfterSettlement = false;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            if (!token.IsCancellationRequested && currentPage() && !_awaitingCatalogAfterSettlement)
                _notice = Text("The purchase result could not be checked. Reopen this page before starting another purchase.");
        }
        finally
        {
            if (progress is not null) progress.IsRunning = false;
        }
    }

    protected override void OnDisappearing()
    {
        _lifetime?.Cancel();
        _lifetime?.Dispose();
        _lifetime = null;
        if (_review is { } review) Coordinator.CancelCareerCustomDrugPurchase(review);
        _review = null;
        _screen?.Invalidate();
        _screen = null;
        _body.Clear();
        ++_renderGeneration;
        base.OnDisappearing();
    }

    protected override bool TryDeferCoordinatorRefresh() => _busy;

    protected override void Refresh()
    {
        long render = ++_renderGeneration;
        long appearance = CaptureAppearanceGeneration();
        var entry = _entry;
        bool OnPage() => IsCurrentAppearanceGeneration(appearance) && render == _renderGeneration && IsTopPage();
        bool Current() => OnPage() && Coordinator.IsCareerCustomDrugPurchaseIdentityCurrent(entry);
        _body.Clear();
        _body.Add(NativeTheme.Title(Title));
        if (!Coordinator.IsCareerSocialEntryCurrent(_entry))
        {
            if (_review is { } stale) Coordinator.CancelCareerCustomDrugPurchase(stale);
            _review = null;
            _screen?.Invalidate();
            _screen = null;
            _notice = null;
            _awaitingCatalogAfterSettlement = false;
        }
        var notice = _notice is not null ? Notice(_notice, "sr5-career-custom-drug-purchase-notice") : null;
        if (_screen?.Pending is not null)
        {
            Notice(Text("A purchase is pending. Check its result before starting another purchase."), "sr5-career-custom-drug-purchase-pending");
            var pendingScreen = _screen;
            Action("Check purchase result", "sr5-career-custom-drug-purchase-recover", Current,
                async token => await CompleteAsync(await Coordinator.RecoverCareerCustomDrugPurchaseAsync(pendingScreen, Current, token), Current, token),
                "Checking original purchase receipt…");
        }
        else if (_review is { } review && !review.Canceled && review.SelectionVersion == review.Screen.SelectionVersion)
            RenderReview(review, Current);
        else if (_screen is null && _awaitingCatalogAfterSettlement)
            Notice(Text("The saved recipes could not be loaded for this runner."), "sr5-career-custom-drug-purchase-catalog-blocked");
        else if (_screen is not { } screen)
            Notice(Text("Dose purchases are unavailable for this runner. Return to Career and reopen purchases after saving."), "sr5-career-custom-drug-purchase-unavailable");
        else if (screen.CatalogResult is not { Outcome: CharacterCareerCustomDrugPurchaseOutcome.Available, Blockers.Count: 0, Catalog: { } catalog })
        {
            var blockers = screen.CatalogResult?.Blockers;
            if (blockers is { Count: > 0 })
                foreach (string blocker in blockers.Distinct()) Notice(CareerCustomDrugPurchaseCopy.Blocker(blocker), "sr5-career-custom-drug-purchase-catalog-blocked");
            else Notice(Text("The saved recipes could not be loaded for this runner."), "sr5-career-custom-drug-purchase-catalog-blocked");
        }
        else if (screen.Input is { } input) RenderOptions(screen, input, Current, notice);
        else if (_catalogStale)
            Notice(Text("The selection changed. Review a fresh quote before confirming."), "sr5-career-custom-drug-purchase-catalog-blocked");
        else RenderCatalog(screen, catalog, Current);

        if (CanReloadCatalog())
            Action("Reload catalog", "sr5-career-custom-drug-purchase-reload", Current, async token =>
            {
                if (!CanReloadCatalog() || Coordinator.CaptureCareerSocialEntry() is not { } fresh
                    || fresh.Owner != _entry.Owner || !fresh.Runner.SameSelection(_entry.Runner)) return;
                // Refresh a saved revision only for this same owner and runner activation.
                // A reload never carries a quantity draft into a new catalog.
                _entry = fresh;
                if (!_awaitingCatalogAfterSettlement) _notice = null;
                await LoadAsync(Current, token);
            }, "Working…");
        var back = NativeTheme.SecondaryButton(Text("Back"));
        back.AutomationId = "sr5-career-custom-drug-purchase-back";
        back.Clicked += async (_, _) => { if (OnPage() && !_busy) await Navigation.PopAsync(); };
        _body.Add(back);
    }

    private bool CanReloadCatalog()
        => _review is null && _screen?.Pending is null && _screen?.Input is null
            && (_catalogStale || _screen?.CatalogResult is not
                { Outcome: CharacterCareerCustomDrugPurchaseOutcome.Available, Blockers.Count: 0, Catalog: not null })
            && Coordinator.IsCareerCustomDrugPurchaseIdentityCurrent(_entry)
            && Coordinator.CanEnterCareerCustomDrugPurchase;

    private static bool IsStaleCatalog(string? blocker) => blocker is
        CharacterCustomDrugBlockers.StaleRevision or CharacterCustomDrugBlockers.StaleCharacter
        or CharacterCustomDrugBlockers.StaleCatalog or CharacterCustomDrugBlockers.StaleRules
        or CharacterCustomDrugBlockers.StaleQuote or "custom_drug_target_not_found"
        or "custom_drug_catalog_revision_conflict" or "custom_drug_catalog_selection_stale"
        or "custom_drug_catalog_selection_invalid" or "custom_drug_catalog_snapshot_changed"
        or "custom_drug_source_changed";

    private void RenderCatalog(CareerCustomDrugPurchaseScreen screen, CharacterCareerCustomDrugPurchaseCatalog catalog, Func<bool> currentPage)
    {
        Notice(Text("Choose a saved recipe, enter additional doses, then review the cost before confirming."), "sr5-career-custom-drug-purchase-catalog-help");
        var search = new Entry { Text = _search, Placeholder = Text("Find saved recipe"), AutomationId = "sr5-career-custom-drug-purchase-search" };
        _body.Add(search);
        Action("Find saved recipe", "sr5-career-custom-drug-purchase-find", currentPage, _ =>
        { _search = search.Text?.Trim() ?? ""; _visibleRows = 40; return Task.CompletedTask; });
        var rows = catalog.Rows.Where(row => row.Name.Contains(_search, StringComparison.CurrentCultureIgnoreCase)).ToArray();
        if (rows.Length == 0) Notice(Text("No saved recipes match this search."), "sr5-career-custom-drug-purchase-empty");
        foreach (var row in rows.Take(_visibleRows))
        {
            _body.Add(NativeTheme.FieldLabel(screen.DisplayName(row.TargetDrugId, row.Name)));
            Notice(Sr5CareerFlowStrings.Format("Grade: {0}; saved doses: {1}", row.GradeName, Number(row.CurrentQuantity)), "sr5-career-custom-drug-purchase-row");
            if (CareerCustomDrugPurchaseScreen.CanSelect(row))
                Action("Choose recipe", "sr5-career-custom-drug-purchase-select-" + row.TargetDrugId.ToString("N"), currentPage, _ =>
                {
                    if (Coordinator.SelectCareerCustomDrugPurchase(screen, row)) _notice = null;
                    return Task.CompletedTask;
                });
            else
                foreach (string blocker in row.Blockers.DefaultIfEmpty("custom_drug_recipe_shape_unsupported").Distinct())
                    Notice(CareerCustomDrugPurchaseCopy.Blocker(blocker), "sr5-career-custom-drug-purchase-item-blocked");
        }
        if (rows.Length > _visibleRows)
            Action("Show more recipes", "sr5-career-custom-drug-purchase-more", currentPage, _ => { _visibleRows += 40; return Task.CompletedTask; });
    }

    private void RenderOptions(CareerCustomDrugPurchaseScreen screen, CareerCustomDrugPurchaseInput input, Func<bool> currentPage, Label? notice)
    {
        _body.Add(NativeTheme.FieldLabel(screen.DisplayName(input.Row.TargetDrugId, input.Row.Name)));
        Notice(Sr5CareerFlowStrings.Format("Grade: {0}; saved doses: {1}", input.Row.GradeName, Number(input.Row.CurrentQuantity)),
            "sr5-career-custom-drug-purchase-current-quantity");
        var descriptor = input.Row.Quantity!;
        _body.Add(NativeTheme.FieldLabel(Text("Additional quantity (doses)")));
        var quantity = new Entry { Text = input.Quantity, Keyboard = Keyboard.Numeric, AutomationId = "sr5-career-custom-drug-purchase-quantity" };
        _body.Add(quantity);
        Notice(Sr5CareerFlowStrings.Format("Additional doses: {0} to {1}; increment {2}; decimal places {3}; default {4}.",
            Number(descriptor.Minimum), Number(descriptor.Maximum), Number(descriptor.Increment), descriptor.DecimalPlaces,
            Number(descriptor.DefaultValue)), "sr5-career-custom-drug-purchase-quantity-limits");
        Notice(Sr5CareerFlowStrings.Format("Maximum saved doses after purchase: {0}", Number(descriptor.MaximumResultingQuantity)), "sr5-career-custom-drug-purchase-stack-limit");
        var hint = NativeTheme.Body(CareerCustomDrugPurchaseCopy.Blocker("custom_drug_input_invalid"), NativeTheme.Muted);
        hint.AutomationId = "sr5-career-custom-drug-purchase-quantity-error";
        _body.Add(hint);
        var preview = Action("Review purchase", "sr5-career-custom-drug-purchase-preview", currentPage, async token =>
        {
            if (!MatchesQuantity()) return;
            long selectionVersion = screen.SelectionVersion;
            var result = await Coordinator.PreviewCareerCustomDrugPurchaseAsync(screen, currentPage, token);
            if (!currentPage()) return;
            if (selectionVersion != screen.SelectionVersion)
            {
                if (result.Review is { } superseded) Coordinator.CancelCareerCustomDrugPurchase(superseded);
                _review = null;
                _notice = Text("The selection changed. Review a fresh quote before confirming.");
                return;
            }
            _review = result.Review;
            _catalogStale |= result.Review is null && IsStaleCatalog(result.Blocker);
            _notice = result.Review is null ? CareerCustomDrugPurchaseCopy.Blocker(result.Blocker) : null;
        }, "Reviewing purchase cost…");

        bool MatchesQuantity() => screen.Input is { } draft && ReferenceEquals(draft.Row, input.Row)
            && draft.Quantity == quantity.Text && draft.TryQuantity(out var doses)
            && doses >= descriptor.Minimum && doses <= descriptor.Maximum;

        void UpdateReview()
        {
            preview.IsEnabled = MatchesQuantity();
            hint.IsVisible = !preview.IsEnabled;
        }

        UpdateReview();
        quantity.TextChanged += (_, _) =>
        {
            if (!currentPage()) return;
            if (_review is { } old) Coordinator.CancelCareerCustomDrugPurchase(old);
            _review = null;
            Coordinator.ConfigureCareerCustomDrugPurchase(screen, quantity.Text ?? "");
            _notice = null;
            if (notice is not null) _body.Remove(notice);
            UpdateReview();
        };
        Action("Choose another recipe", "sr5-career-custom-drug-purchase-change-item", currentPage, _ =>
        { screen.Change(null); _notice = null; return Task.CompletedTask; });
    }

    private void RenderReview(CareerCustomDrugPurchaseReview review, Func<bool> currentPage)
    {
        var quote = review.Preview.Quote;
        var request = review.Preview.Command.Request;
        _body.Add(NativeTheme.FieldLabel(review.Screen.DisplayName(request.TargetDrugId, quote.Price.Name)));
        foreach (var component in quote.Price.Components)
            Notice(Sr5CareerFlowStrings.Format("{0} · level {1} · {2} {3}", component.Name,
                component.Level, component.SourceBook, component.Page), "sr5-career-custom-drug-purchase-component");
        Notice(Sr5CareerFlowStrings.Format("Doses before purchase: {0}", Number(quote.QuantityBefore)), "sr5-career-custom-drug-purchase-doses-before");
        Notice(Sr5CareerFlowStrings.Format("Additional doses: {0}", Number(request.AdditionalQuantity)), "sr5-career-custom-drug-purchase-doses-additional");
        Notice(Sr5CareerFlowStrings.Format("Doses after purchase: {0}", Number(quote.QuantityAfter)), "sr5-career-custom-drug-purchase-doses-after");
        Notice(Sr5CareerFlowStrings.Format("Price per dose: {0} Nuyen", Number(quote.Price.UnitCost)), "sr5-career-custom-drug-purchase-unit-price");
        Notice(Sr5CareerFlowStrings.Format("Purchase cost: {0} Nuyen", Number(quote.Price.ChargedCost)), "sr5-career-custom-drug-purchase-cost");
        Notice(Sr5CareerFlowStrings.Format("Nuyen before purchase: {0}", Number(quote.NuyenBefore)), "sr5-career-custom-drug-purchase-balance-before");
        Notice(Sr5CareerFlowStrings.Format("Nuyen after purchase: {0}", Number(quote.NuyenAfter)), "sr5-career-custom-drug-purchase-balance-after");
        Notice(Sr5CareerFlowStrings.Format("Expense amount: {0} Nuyen", Number(quote.Price.NuyenDelta)), "sr5-career-custom-drug-purchase-expense");
        Notice(Sr5CareerFlowStrings.Format("Expense date: {0}", request.ExpenseDateLocal.ToString("g", CultureInfo.CurrentCulture)), "sr5-career-custom-drug-purchase-date");
        Action("Confirm purchase", "sr5-career-custom-drug-purchase-confirm", currentPage,
            async token => await CompleteAsync(await Coordinator.ConfirmCareerCustomDrugPurchaseAsync(review, currentPage, token), currentPage, token),
            "Saving reviewed purchase…");
        Action("Cancel", "sr5-career-custom-drug-purchase-cancel", currentPage, _ =>
        {
            Coordinator.CancelCareerCustomDrugPurchase(review);
            _review = null;
            _notice = Text("Purchase canceled. No purchase was sent.");
            return Task.CompletedTask;
        });
    }

    private async Task CompleteAsync(CareerCustomDrugPurchaseResolution? result, Func<bool> currentPage, CancellationToken token)
    {
        if (!currentPage()) return;
        if (result is null)
        {
            _notice = Text("The selection changed. Review a fresh quote before confirming.");
            await LoadAsync(currentPage, token);
            return;
        }
        _entry = result.Entry;
        _awaitingCatalogAfterSettlement = result.Status is CareerCustomDrugPurchaseStatus.Saved
            or CareerCustomDrugPurchaseStatus.NotApplied;
        _notice = Text(result.Status switch
        {
            CareerCustomDrugPurchaseStatus.Saved => "Dose purchase saved.",
            CareerCustomDrugPurchaseStatus.NotApplied => "No purchase was saved.",
            _ => "The purchase result is not yet known. Check its result before starting another purchase."
        });
        await LoadAsync(currentPage, token);
    }

    private static ActivityIndicator PurchaseProgress() => new()
    {
        IsRunning = true, HeightRequest = 24, AutomationId = "sr5-career-custom-drug-purchase-progress"
    };

    private Button Action(string text, string id, Func<bool> currentPage, Func<CancellationToken, Task> action,
        string? progress = null)
    {
        var button = NativeTheme.SecondaryButton(Text(text));
        button.AutomationId = id;
        button.Clicked += async (_, _) =>
        {
            if (!currentPage() || _busy || !button.IsEnabled || _lifetime is null) return;
            var token = _lifetime.Token;
            await RunAsync(async () =>
            {
                if (!currentPage() || token.IsCancellationRequested) return;
                _busy = true;
                _body.IsEnabled = false;
                ActivityIndicator? indicator = null;
                try
                {
                    if (progress is not null)
                    {
                        button.Text = Text(progress);
                        indicator = PurchaseProgress();
                        _body.Insert(_body.Children.IndexOf(button) + 1, indicator);
                    }
                    await action(token);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { }
                catch (Exception error) when (error is not OutOfMemoryException)
                {
                    if (!currentPage()) return;
                    _notice = Text("The purchase result could not be checked. Reopen this page before starting another purchase.");
                    await LoadAsync(currentPage, token);
                }
                finally
                {
                    if (indicator is not null)
                    {
                        indicator.IsRunning = false;
                        _body.Remove(indicator);
                        button.Text = Text(text);
                    }
                    _busy = false;
                    _body.IsEnabled = true;
                }
            });
        };
        _body.Add(button);
        return button;
    }

    private Label Notice(string text, string id)
    {
        var label = NativeTheme.Body(text, NativeTheme.Muted);
        label.AutomationId = id;
        _body.Add(label);
        return label;
    }
}
