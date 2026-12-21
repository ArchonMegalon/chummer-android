using System.Globalization;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;
using static Chummer.Android.Native.Sr5CareerFlowStrings;

namespace Chummer.Android.Native;

/// <summary>
/// Phone-first entry point for the bounded typed Career commerce lane. It
/// does not provide a generic mutation fallback: only Core's complete
/// Gear purchase, supported whole-stack Gear sale, Cyberware purchase, custom-drug recipe, and vehicle-workshop authorities are actionable in
/// this build.
/// </summary>
public sealed class Sr5CareerCommerceHubPage : NativePageBase
{
    private readonly VerticalStackLayout _body = new()
    {
        Padding = new Thickness(20, 18, 20, 40),
        Spacing = 14
    };

    public Sr5CareerCommerceHubPage(RunnerSessionCoordinator coordinator) : base(coordinator)
    {
        Title = Text("Gear and implants");
        AutomationId = "sr5-career-commerce-hub";
        Content = new ScrollView { Content = _body };
    }

    protected override void Refresh()
    {
        _body.Clear();
        if (Coordinator.State.Profile?.Created != true
            || !string.Equals(Coordinator.State.Rules?.GameEdition, "SR5", StringComparison.OrdinalIgnoreCase)
            || Coordinator.State.WorkspaceId is null)
        {
            AddUnavailable(Text("This commerce hub requires one loaded, created SR5 runner."));
            return;
        }

        var gearEntry = Coordinator.CaptureCareerSocialEntry();
        long gearAppearance = CaptureAppearanceGeneration();
        bool openingGear = false;
        _body.Add(NativeTheme.NavigationRow(
            Text("Buy gear"),
            Text("Choose gear, review its cost, and confirm a purchase."),
            async () =>
            {
                if (openingGear || !IsCurrentAppearanceGeneration(gearAppearance)
                    || Navigation.ModalStack.Count != 0 || !ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this)
                    || gearEntry is null || !Coordinator.IsCareerSocialEntryCurrent(gearEntry)
                    || !Coordinator.CanEnterCareerGearPurchase) return;
                openingGear = true;
                try
                {
                    var page = new CareerGearPurchasePage(Coordinator, gearEntry);
                    await Navigation.PushAsync(page);
                }
                finally { openingGear = false; }
            },
            enabled: gearEntry is not null && Coordinator.CanEnterCareerGearPurchase,
            automationId: "sr5-career-purchase-gear"));
        _body.Add(NativeTheme.NavigationRow(
            Text("Purchase cyberware"),
            Text("Choose an implant, review its cost and effects, then confirm."),
            () => Navigation.PushAsync(new Sr5CareerCyberwarePurchasePage(Coordinator)),
            enabled: Coordinator.CanEnterCareerCyberwarePurchase,
            automationId: "sr5-career-purchase-cyberware"));
        _body.Add(NativeTheme.NavigationRow(
            Text("Cyberware grades and Adapsin"),
            Text("Choose grades including Adapsin when available. Purchases here cannot be undone."),
            () => Navigation.PushAsync(new Sr5CareerAugmentationPurchasePage(Coordinator, CharacterAugmentationKind.Cyberware)),
            enabled: Coordinator.CanEnterCareerCyberwareAugmentationPurchase,
            automationId: "sr5-career-purchase-cyberware-grades"));
        _body.Add(NativeTheme.NavigationRow(
            Text("Buy bioware"),
            Text("Choose an implant, review its cost and effects, then confirm."),
            () => Navigation.PushAsync(new Sr5CareerBiowarePurchasePage(Coordinator)),
            enabled: Coordinator.CanEnterCareerBiowarePurchase,
            automationId: "sr5-career-purchase-bioware"));
        var doseEntry = Coordinator.CaptureCareerSocialEntry();
        long doseAppearance = CaptureAppearanceGeneration();
        bool openingDoses = false;
        _body.Add(NativeTheme.NavigationRow(
            Text("Buy more doses"),
            Text("Choose a saved custom-drug recipe, review additional doses and cost, then confirm."),
            async () =>
            {
                if (openingDoses || !IsCurrentAppearanceGeneration(doseAppearance)
                    || Navigation.ModalStack.Count != 0 || !ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this)
                    || doseEntry is null || !Coordinator.IsCareerSocialEntryCurrent(doseEntry)) return;
                openingDoses = true;
                try
                {
                    var page = new Sr5CareerCustomDrugPurchasePage(Coordinator, doseEntry);
                    await Navigation.PushAsync(page);
                    await page.CompleteInitialNavigationAsync();
                }
                finally { openingDoses = false; }
            },
            enabled: doseEntry is not null && Coordinator.CanEnterCareerCustomDrugPurchase,
            automationId: "sr5-career-custom-drug-purchase"));
        _body.Add(NativeTheme.NavigationRow(
            Text("Define custom drug"),
            Text("Exact components and levels → Core quote → free initial dose → durable receipt"),
            () => Navigation.PushAsync(new Sr5CareerCustomDrugRecipePage(Coordinator)),
            enabled: Coordinator.CanEnterCareerCustomDrugRecipe,
            automationId: "sr5-career-custom-drug-recipe"));
        _body.Add(NativeTheme.NavigationRow(
            Text("Vehicle and drone workshop"),
            Text("Choose a vehicle or drone, add upgrades and check the price."),
            () => Navigation.PushAsync(new Sr5CareerVehicleWorkshopPage(Coordinator)),
            enabled: Coordinator.CanEnterCareerVehicleWorkshop,
            automationId: "sr5-career-vehicle-workshop"));
        var saleEntry = Coordinator.CaptureCareerSocialEntry();
        long saleAppearance = CaptureAppearanceGeneration();
        bool openingSale = false;
        _body.Add(NativeTheme.NavigationRow(
            Text("Sell gear"), Text("Choose a saved whole stack, enter a percentage, and review the sale."),
            async () =>
            {
                if (openingSale || !IsCurrentAppearanceGeneration(saleAppearance)
                    || Navigation.ModalStack.Count != 0 || !ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this)
                    || saleEntry is null || !Coordinator.IsCareerSocialEntryCurrent(saleEntry)
                    || !Coordinator.CanEnterCareerGearSale) return;
                openingSale = true;
                try
                {
                    var page = new CareerGearSalePage(Coordinator, saleEntry);
                    await Navigation.PushAsync(page);
                    await page.CompleteInitialNavigationAsync();
                }
                finally { openingSale = false; }
            }, enabled: saleEntry is not null && Coordinator.CanEnterCareerGearSale,
            automationId: "sr5-career-sell-gear"));
        _body.Add(NativeTheme.NavigationRow(
            Text("Remove gear"), Text("The listed whole stacks leave inventory. Nuyen and existing purchase and expense history stay unchanged."),
            async () =>
            {
                if (openingSale || !IsCurrentAppearanceGeneration(saleAppearance)
                    || Navigation.ModalStack.Count != 0 || !ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this)
                    || saleEntry is null || !Coordinator.IsCareerSocialEntryCurrent(saleEntry)
                    || !Coordinator.CanEnterCareerGearSale) return;
                openingSale = true; // Shared admission prevents simultaneous Sale/Remove navigation.
                try
                {
                    var page = new CareerGearSalePage(Coordinator, saleEntry,
                        Chummer.Contracts.Characters.CharacterCareerGearOperationKind.Remove);
                    await Navigation.PushAsync(page);
                    await page.CompleteInitialNavigationAsync();
                }
                finally { openingSale = false; }
            }, enabled: saleEntry is not null && Coordinator.CanEnterCareerGearSale,
            automationId: "sr5-career-remove-gear"));
        AddUnavailableLane(Text("Other installed gear changes"), "sr5-career-installed-gear-unavailable");
        AddUnavailableLane(
            Text("Installed bioware"),
            "sr5-career-installed-implants-unavailable");

        Label boundary = NativeTheme.Body(
            Text("Use Career · Installed implants for supported cyberware sales and grade changes. Gear sales and removals are limited to supported, eligible whole stacks. Other installed gear changes, bioware changes and Creation custom-drug finalization remain unavailable here."),
            NativeTheme.Muted);
        boundary.AutomationId = "sr5-career-commerce-authority-boundary";
        _body.Add(NativeTheme.Card(boundary));
    }

    private void AddUnavailableLane(string label, string automationId)
    {
        VerticalStackLayout lane = new() { Spacing = 5 };
        lane.Add(NativeTheme.Title(label, 19));
        lane.Add(NativeTheme.Body(
            Text("Unavailable until a complete typed transaction authority is bound to this exact runner revision."),
            NativeTheme.Danger));
        Border card = NativeTheme.Card(lane);
        card.AutomationId = automationId;
        _body.Add(card);
    }

    private void AddUnavailable(string reason)
    {
        Label blocker = NativeTheme.Body(reason, NativeTheme.Danger);
        blocker.AutomationId = "sr5-career-commerce-unavailable";
        _body.Add(NativeTheme.Card(blocker));
    }
}

/// <summary>
/// Native renderer for Core's bounded SR5 Career top-level Cyberware purchase
/// authority. The page owns navigation and explicit confirmation only.
/// </summary>
public sealed class Sr5CareerCyberwarePurchasePage : CareerCommerceCatalogPage<Sr5CareerCyberwarePurchaseSnapshot>
{
    private readonly ScrollView _scroll = new();
    private readonly VerticalStackLayout _body = new()
    {
        Padding = new Thickness(20, 18, 20, 40),
        Spacing = 14
    };
    private Sr5CareerCyberwarePurchaseSnapshot? _operationResult;
    private OutcomeContext? _operationEntry;
    private long _operationAppearance;
    private long _outcomeRender;
    private Action? _cancelOutcomeReveal;
    private (OutcomeContext Context, string Kind, CharacterCyberwarePurchaseUndoReceipt? Receipt,
        Sr5CareerCyberwarePurchaseCheckpoint? Checkpoint)? _revealedOutcome;
    private Sr5CareerCyberwarePurchaseCheckpoint? _editedDraft;
    private readonly VerticalStackLayout _quoteAndActions = new() { Spacing = 12 };
    private Sr5CareerCyberwarePurchasePreview? _preview;

    public Sr5CareerCyberwarePurchasePage(RunnerSessionCoordinator coordinator) : base(coordinator)
    {
        Title = Text("Purchase cyberware");
        AutomationId = "sr5-career-cyberware-purchase-page";
        _scroll.Content = _body;
        Content = _scroll;
    }

    protected override VerticalStackLayout CatalogBody => _body;
    protected override Task<Sr5CareerCyberwarePurchaseSnapshot> LoadCatalogAsync(CancellationToken token, Func<bool> isCurrentPage)
        => Coordinator.LoadCareerCyberwarePurchaseAsync(token, isCurrentPage);

    protected override void RenderCatalog(Sr5CareerCyberwarePurchaseSnapshot snapshot)
    {
        CancelOutcomeReveal();
        if (!IsCurrentOutcomeContext(_operationEntry, _operationAppearance)
            || _operationEntry!.WorkspaceId != snapshot.WorkspaceId)
            _operationResult = null;
        _preview?.Invalidate();
        _preview = new Sr5CareerCyberwarePurchasePreview(snapshot);
        _quoteAndActions.Clear();
        _body.Clear();
        string notice = snapshot.IsUndoExpired || snapshot.IsRecoveryUnknown ? snapshot.Notice
            : _operationResult?.Notice ?? snapshot.NoticeAfterEdit(_editedDraft);
        AddNotice(notice);
        _editedDraft = null;
        if (snapshot.IsRecoveryUnknown)
        {
            AddRecoveryUnknown();
            RevealOutcomeAfterLayout(snapshot, notice);
            return;
        }
        if (snapshot.HasAppliedReceipt)
        {
            AddReceipt(snapshot);
            RevealOutcomeAfterLayout(snapshot, notice);
            return;
        }

        if (!snapshot.IsReady || snapshot.Preparation is not { } preparation)
        {
            AddBlockers(snapshot.Blockers);
            return;
        }
        AddBinding(preparation);
        RevealOutcomeAfterLayout(snapshot, notice);

        if (Coordinator.CareerCyberwarePurchaseBlocker(snapshot) is { } blocker)
        {
            _body.Add(NativeTheme.Body(PurchaseBlockerNotice(blocker), NativeTheme.Muted));
            return;
        }
        AddSelection(snapshot);
        AddConfiguration(snapshot);
        _body.Add(_quoteAndActions);
        AddQuote(snapshot);
        AddActions(snapshot);
    }

    protected override void OnDisappearing()
    {
        CancelOutcomeReveal();
        _operationResult = null;
        _operationEntry = null;
        _editedDraft = null;
        _preview?.Invalidate();
        base.OnDisappearing();
    }

    private sealed record OutcomeContext(OwnerContextStamp Owner, CharacterWorkspaceId WorkspaceId,
        long Activation);

    // Observing a result only needs the active UI selection. Never create or
    // read a checkpoint owner in preferences to lay out the catalog.
    private OutcomeContext? CaptureOutcomeContext()
    {
        var state = Coordinator.State;
        if (state.DisplayOwnerContext is not { IsValid: true } owner
            || state.WorkspaceId is not { } workspaceId
            || !Coordinator.IsCareerNavigationOwnerCurrent(owner)) return null;
        var runner = Coordinator.CaptureAfterRunRewardBinding(Guid.Empty);
        return runner.WorkspaceId == workspaceId && runner.ActivationGeneration > 0
            ? new(owner, workspaceId, runner.ActivationGeneration) : null;
    }

    private bool IsCurrentOutcomeContext(OutcomeContext? entry, long appearance)
        => entry is not null && IsCurrentAppearanceGeneration(appearance)
            && entry == CaptureOutcomeContext();

    private void SetOperationNotice(Sr5CareerCyberwarePurchaseSnapshot result,
        OutcomeContext? entry, long appearance)
    {
        // A save can finish after navigation or a runner/owner switch. It must
        // not repopulate feedback cleared by that transition.
        if (!IsCurrentOutcomeContext(entry, appearance) || entry!.WorkspaceId != result.WorkspaceId) return;
        _operationResult = result;
        _operationEntry = entry;
        _operationAppearance = appearance;
    }

    private void CancelOutcomeReveal()
    {
        ++_outcomeRender;
        _cancelOutcomeReveal?.Invoke();
        _cancelOutcomeReveal = null;
    }

    private void RevealOutcomeAfterLayout(Sr5CareerCyberwarePurchaseSnapshot snapshot, string notice)
    {
        string? kind = snapshot.HasAppliedReceipt ? "receipt" : notice switch
        {
            Sr5CareerCyberwarePurchaseNotices.UndoApplied
                or Sr5CareerCyberwarePurchaseNotices.CommitNotApplied
                or Sr5CareerCyberwarePurchaseNotices.RecoveryUnknown => notice,
            _ => null
        };
        // Catalog rebinding or an unrelated refresh is not a new transaction.
        if (kind is null) return;
        OutcomeContext? entry = CaptureOutcomeContext();
        if (entry is null || entry.WorkspaceId != snapshot.WorkspaceId) return;
        var outcome = (Context: entry, Kind: kind, Receipt: snapshot.HasAppliedReceipt ? snapshot.Checkpoint!.Receipt : null,
            Checkpoint: snapshot.HasAppliedReceipt ? null : (_operationResult ?? snapshot).Checkpoint);
        if (_revealedOutcome == outcome) return;
        long appearance = CaptureAppearanceGeneration();
        long render = _outcomeRender;
        if (!IsCurrentAppearanceGeneration(appearance)) return;

        // This fresh card follows the notice and contains the receipt, restored
        // funds or recovery warning. Its size, unlike the reused body size,
        // changes even when successive results have identical dimensions.
        View target = (View)_body.Children[^1];
        bool queued = false;
        bool LaidOut() => ReferenceEquals(target.Parent, _body) && _body.IsEnabled
            && target.Width > 0 && target.Height > 0 && _scroll.Width > 0 && _scroll.Height > 0;
        void OnSizeChanged(object? sender, EventArgs args)
        {
            if (queued || !LaidOut()) return;
            queued = true;
            queued = Dispatcher.Dispatch(() =>
            {
                if (render != _outcomeRender || !IsCurrentOutcomeContext(entry, appearance)) return;
                if (!LaidOut()) { queued = false; return; }
                _revealedOutcome = outcome;
                CancelOutcomeReveal();
                // Dispatch after layout, once per result. Avoid an animation
                // that could continue moving after the user leaves this page.
                _ = _scroll.ScrollToAsync(0, 0, animated: false);
            });
        }
        target.SizeChanged += OnSizeChanged;
        _scroll.SizeChanged += OnSizeChanged;
        _cancelOutcomeReveal = () =>
        {
            target.SizeChanged -= OnSizeChanged;
            _scroll.SizeChanged -= OnSizeChanged;
        };
    }

    private void RequireCurrentConfiguration(Sr5CareerCyberwarePurchasePreview preview, long appearance)
    {
        if (!ReferenceEquals(_preview, preview) || !IsCurrentAppearanceGeneration(appearance))
            throw new InvalidOperationException(Text("This purchase changed. Reload the page to review it again."));
    }

    private void AddBinding(CharacterCyberwarePurchasePreparation preparation)
    {
        VerticalStackLayout card = new() { Spacing = 6 };
        card.Add(NativeTheme.Metric(Text("Available nuyen"), Nuyen(preparation.AvailableNuyen)));
        card.Add(NativeTheme.Body(Text("Choose an implant, review its cost and effects, then confirm."), NativeTheme.Muted));
        Border border = NativeTheme.Card(card);
        border.AutomationId = "career-cyberware-purchase-binding";
        _body.Add(border);
    }

    private void SelectionUpdated(Sr5CareerCyberwarePurchaseSnapshot updated)
    {
        CancelOutcomeReveal();
        _operationResult = null;
        _operationEntry = null;
        _editedDraft = updated.Checkpoint;
    }

    private void AddSelection(Sr5CareerCyberwarePurchaseSnapshot snapshot)
    {
        CharacterCyberwarePurchaseCatalogEntry? source = snapshot.Preparation!.Entries.SingleOrDefault(candidate =>
            candidate.SourceId == snapshot.Selection.SourceId);
        CharacterCyberwarePurchaseGrade? grade = source?.Grades.SingleOrDefault(candidate =>
            candidate.Id == snapshot.Selection.GradeId);
        _body.Add(NativeTheme.NavigationRow(
            Text("Cyberware"),
            source is null
                ? Text("Choose cyberware")
                : Format("{0} · {1} · {2} {3}", source.Name, source.Category, source.SourceBook, source.Page),
            () => Navigation.PushAsync(new Sr5CareerCyberwareCatalogPage(Coordinator, SelectionUpdated)),
            automationId: "career-cyberware-purchase-source-route"));
        _body.Add(NativeTheme.NavigationRow(
            Text("Grade"),
            grade is null ? Text("Choose a grade") : grade.Name,
            () => Navigation.PushAsync(new Sr5CareerCyberwareGradePage(Coordinator, SelectionUpdated)),
            enabled: source is not null,
            automationId: "career-cyberware-purchase-grade-route"));
    }

    private void AddConfiguration(Sr5CareerCyberwarePurchaseSnapshot snapshot)
    {
        Sr5CareerCyberwarePurchasePreview preview = _preview!;
        long appearance = CaptureAppearanceGeneration();
        CharacterCyberwarePurchaseSelection original = snapshot.Selection;
        CharacterCyberwarePurchaseCatalogEntry? source = snapshot.Preparation!.Entries.SingleOrDefault(candidate =>
            candidate.SourceId == original.SourceId);
        Entry? rating = null;
        if (source is not null && source.MinimumRating != source.MaximumRating)
        {
            rating = NativeTheme.TextField(
                "career-cyberware-purchase-rating",
                original.Rating.ToString(CultureInfo.InvariantCulture),
                Format("Allowed ratings: {0}–{1}", source.MinimumRating, source.MaximumRating));
            rating.Keyboard = Keyboard.Numeric;
            AddEntry(Text("Rating"), rating);
            _body.Add(NativeTheme.Body(
                Format("Allowed ratings: {0}–{1}", source.MinimumRating, source.MaximumRating), NativeTheme.Muted));
        }
        else if (source is not null && original.Rating != 0)
            _body.Add(NativeTheme.Metric(Text("Rating"), original.Rating.ToString(CultureInfo.InvariantCulture)));
        Entry essenceDiscount = NativeTheme.TextField(
            "career-cyberware-purchase-essence-discount",
            original.EssenceDiscountPercent.ToString(CultureInfo.InvariantCulture),
            Text("Whole-number percentage"));
        // Both exact domains admit negative values; Android's numeric keyboard
        // is not required to expose a minus sign on every device/locale.
        essenceDiscount.Keyboard = Keyboard.Default;
        essenceDiscount.IsEnabled = snapshot.Preparation!.Settings.AllowEssenceDiscounts;
        AddEntry(Text("Essence discount (%)"), essenceDiscount);

        Entry markup = NativeTheme.TextField(
            "career-cyberware-purchase-markup",
            Sr5CareerPriceAdjustmentInput.Format(original.MarkupPercent),
            Text("-99 to 1000; at most two decimal places"));
        markup.Keyboard = Keyboard.Default;
        AddEntry(Text("Price adjustment (%)"), markup);

        Switch blackMarket = AddSwitch(
            Text("Black-market discount"),
            original.BlackMarketDiscount,
            "career-cyberware-purchase-black-market");
        blackMarket.IsEnabled = source?.BlackMarketEligible == true;
        Switch freeCost = AddSwitch(
            Text("Free purchase"),
            original.FreeCost,
            "career-cyberware-purchase-free-cost");

        void InvalidateQuote()
        {
            if (!ReferenceEquals(_preview, preview) || !IsCurrentAppearanceGeneration(appearance))
                return;
            CancelOutcomeReveal();
            _operationResult = null;
            _operationEntry = null;
            preview.Invalidate();
            _quoteAndActions.Clear();
            Label changed = NativeTheme.Body(
                Text("Your choices changed. Update the price and Essence before reviewing or confirming."), NativeTheme.Muted);
            changed.AutomationId = "career-cyberware-purchase-quote-stale";
            _quoteAndActions.Add(changed);
        }
        if (rating is not null)
            rating.TextChanged += (_, _) => InvalidateQuote();
        essenceDiscount.TextChanged += (_, _) => InvalidateQuote();
        markup.TextChanged += (_, _) => InvalidateQuote();
        blackMarket.Toggled += (_, _) => InvalidateQuote();
        freeCost.Toggled += (_, _) => InvalidateQuote();

        Button apply = NativeTheme.SecondaryButton(Text("Update price and Essence"));
        apply.AutomationId = "career-cyberware-purchase-update-quote";
        apply.Clicked += async (_, _) => await RunAsync(() =>
        {
            RequireCurrentConfiguration(preview, appearance);
            int selectedRating = 0;
            if (source is null || !Sr5CareerCyberwarePurchaseSelectionModel.TryParseRating(
                    source, rating is null ? original.Rating.ToString(CultureInfo.InvariantCulture) : rating.Text, out selectedRating))
                throw new InvalidOperationException(Text("Choose a rating within the allowed range."));
            if (!int.TryParse(
                    essenceDiscount.Text,
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out int discount)
                || !Sr5CareerPriceAdjustmentInput.TryParse(markup.Text, out decimal markupPercent))
            {
                throw new InvalidOperationException(Text("Enter a whole-number Essence discount.")
                    + " " + Sr5CareerPriceAdjustmentInput.Instructions);
            }
            Sr5CareerCyberwarePurchaseSnapshot updated = Coordinator.UpdateCareerCyberwarePurchaseSelection(snapshot, original with
            {
                Rating = selectedRating,
                EssenceDiscountPercent = discount,
                MarkupPercent = markupPercent,
                BlackMarketDiscount = blackMarket.IsToggled,
                FreeCost = freeCost.IsToggled
            });
            SelectionUpdated(updated);
            return Task.CompletedTask;
        });
        _body.Add(apply);
    }

    private void AddQuote(Sr5CareerCyberwarePurchaseSnapshot snapshot)
    {
        _quoteAndActions.Add(NativeTheme.Eyebrow(Text("Cost and Essence")));
        if (!snapshot.HasMatchingQuote || snapshot.Quote is not { Exact: true } quote)
        {
            Label blocker = NativeTheme.Body(
                snapshot.Quote is { Exact: false } blocked ? blocked.BlockReason
                    : Text("This purchase changed. Reload the page to review it again."),
                NativeTheme.Danger);
            blocker.AutomationId = "career-cyberware-purchase-quote-blocker";
            _quoteAndActions.Add(NativeTheme.Card(blocker));
            return;
        }

        CharacterCyberwarePurchaseCatalogEntry source = snapshot.Preparation!.Entries.Single(candidate =>
            candidate.SourceId == quote.SourceId);
        CharacterCyberwarePurchaseGrade grade = source.Grades.Single(candidate =>
            candidate.Id == quote.GradeId);
        VerticalStackLayout card = new() { Spacing = 6 };
        card.Add(NativeTheme.Metric(Text("Item"), quote.Name));
        card.Add(NativeTheme.Metric(Text("Grade"), quote.GradeName));
        if (source.MinimumRating != 0 || source.MaximumRating != 0)
            card.Add(NativeTheme.Metric(Text("Rating"), quote.Rating.ToString(CultureInfo.InvariantCulture)));
        card.Add(NativeTheme.Metric(Text("Base cost"), Nuyen(quote.BaseCost)));
        card.Add(NativeTheme.Metric(Text("Cost"), Nuyen(quote.ChargedCost)));
        card.Add(NativeTheme.Metric(
            Text("Nuyen after purchase"),
            Nuyen(snapshot.Preparation.AvailableNuyen + quote.NuyenDelta)));
        card.Add(NativeTheme.Metric(Text("Source availability"), source.AvailabilityExpression));
        card.Add(NativeTheme.Metric(
            Text("Grade availability modifier"),
            grade.AvailabilityModifier.ToString(CultureInfo.InvariantCulture)));
        card.Add(NativeTheme.Metric(
            Text("Final availability"),
            Text("Not calculated here. Check availability and purchase timing with your group.")));
        card.Add(NativeTheme.Metric(
            Text("Karma"),
            Text("No change")));
        card.Add(NativeTheme.Metric(
            Text("Installed Essence"),
            quote.InstalledEssence.ToString("0.####", CultureInfo.CurrentCulture)));
        card.Add(NativeTheme.Metric(
            Text("Essence hole before / after"),
            Format(
                "{0} / {1}",
                EssenceHole(snapshot.Preparation.EssenceHoleRating),
                EssenceHole(quote.NewEssenceHoleRating))));
        card.Add(NativeTheme.Metric(
            Text("Calendar and time"),
            Text("No calendar entry is created and no time is advanced.")));
        Border border = NativeTheme.Card(card);
        border.AutomationId = "career-cyberware-purchase-quote";
        _quoteAndActions.Add(border);
    }

    private void AddActions(Sr5CareerCyberwarePurchaseSnapshot snapshot)
    {
        Sr5CareerCyberwarePurchasePreview preview = _preview!;
        long appearance = CaptureAppearanceGeneration();
        OutcomeContext? entry = CaptureOutcomeContext();
        if (preview.CanReview)
        {
            Button review = NativeTheme.PrimaryButton(Text("Review purchase"));
            review.AutomationId = "career-cyberware-purchase-review";
            review.Clicked += async (_, _) => await RunAsync(() =>
            {
                RequireCurrentConfiguration(preview, appearance);
                if (!preview.CanReview)
                    throw new InvalidOperationException(Text("Your choices changed. Update the price and Essence before reviewing or confirming."));
                Sr5CareerCyberwarePurchaseSnapshot reviewed = Coordinator.ReviewCareerCyberwarePurchase(snapshot);
                SetOperationNotice(reviewed, entry, appearance);
                return Task.CompletedTask;
            });
            _quoteAndActions.Add(review);
        }
        if (!preview.CanConfirm)
            return;

        AddReviewDiff(snapshot);

        Button confirm = NativeTheme.PrimaryButton(Text("Confirm and save purchase"));
        confirm.AutomationId = "career-cyberware-purchase-confirm";
        confirm.Clicked += async (_, _) => await RunAsync(async () =>
        {
            RequireCurrentConfiguration(preview, appearance);
            if (!preview.CanConfirm)
                throw new InvalidOperationException(Text("Your choices changed. Update the price and Essence before reviewing or confirming."));
            bool accepted = await DisplayAlertAsync(
                Text("Confirm cyberware purchase"),
                Format("Buy {0} for {1}? Installed Essence: {2}. This also records a nuyen expense.",
                    PurchaseDescription(snapshot.Quote!.Name, snapshot.Quote.Rating, snapshot.Quote.GradeName),
                    Nuyen(snapshot.Quote.ChargedCost),
                    snapshot.Quote.InstalledEssence.ToString("0.####", CultureInfo.CurrentCulture)),
                Text("Confirm"),
                Text("Keep reviewing"));
            if (!accepted)
                return;
            RequireCurrentConfiguration(preview, appearance);
            if (!preview.CanConfirm)
                throw new InvalidOperationException(Text("Your choices changed. Update the price and Essence before reviewing or confirming."));
            Sr5CareerCyberwarePurchaseSnapshot result =
                await Coordinator.RunOrdinaryCyberwarePurchaseAsync(snapshot);
            SetOperationNotice(result, entry, appearance);
        });
        _quoteAndActions.Add(confirm);
    }

    private void AddReviewDiff(Sr5CareerCyberwarePurchaseSnapshot snapshot)
    {
        CharacterCyberwarePurchasePreparation preparation = snapshot.Preparation!;
        CharacterCyberwarePurchaseQuote quote = snapshot.Quote!;
        CharacterCyberwarePurchaseCommand command = snapshot.Checkpoint!.Command!;
        VerticalStackLayout card = new() { Spacing = 6 };
        card.Add(NativeTheme.Eyebrow(Text("Review purchase")));
        card.Add(NativeTheme.Title(PurchaseDescription(quote.Name, quote.Rating, quote.GradeName), 21));
        card.Add(NativeTheme.Metric(Text("Cost"), Nuyen(quote.ChargedCost)));
        card.Add(NativeTheme.Metric(
            Text("Nuyen before / after"),
            Format(
                "{0} / {1}",
                Nuyen(preparation.AvailableNuyen),
                Nuyen(preparation.AvailableNuyen + quote.NuyenDelta))));
        card.Add(NativeTheme.Metric(
            Text("Essence hole before / after"),
            Format(
                "{0} / {1}",
                EssenceHole(preparation.EssenceHoleRating),
                EssenceHole(quote.NewEssenceHoleRating))));
        card.Add(NativeTheme.Metric(
            Text("Installed Essence"),
            quote.InstalledEssence.ToString("0.####", CultureInfo.CurrentCulture)));
        card.Add(NativeTheme.Metric(
            Text("Expense time"),
            command.ExpenseDate.ToLocalTime().ToString("g", CultureInfo.CurrentCulture)));
        Label sideEffects = NativeTheme.Body(
            Text("Saves one implant and one nuyen expense together. Karma stays the same. No calendar entry is created and no time is advanced."),
            NativeTheme.Muted);
        sideEffects.AutomationId = "career-cyberware-purchase-review-side-effects";
        card.Add(sideEffects);
        Border border = NativeTheme.Card(card);
        border.AutomationId = "career-cyberware-purchase-review-diff";
        _quoteAndActions.Add(border);
    }

    private void AddReceipt(Sr5CareerCyberwarePurchaseSnapshot snapshot)
    {
        long appearance = CaptureAppearanceGeneration();
        OutcomeContext? entry = CaptureOutcomeContext();
        CharacterCyberwarePurchaseUndoReceipt receipt = snapshot.Checkpoint!.Receipt!;
        string purchase = ReceiptPurchaseDescription(snapshot);
        VerticalStackLayout card = new() { Spacing = 7 };
        card.Add(NativeTheme.Eyebrow(snapshot.IsUndoExpired ? Text("Earlier purchase saved") : Text("Purchase saved")));
        card.Add(NativeTheme.Title(purchase, 21));
        card.Add(NativeTheme.Metric(Text("Cost"), Nuyen(-receipt.NuyenDelta)));
        card.Add(NativeTheme.Metric(
            snapshot.IsUndoExpired ? Text("Nuyen at purchase (before / after)") : Text("Nuyen before / after"),
            Format("{0} / {1}", Nuyen(receipt.PreviousAvailableNuyen),
                Nuyen(receipt.PreviousAvailableNuyen + receipt.NuyenDelta))));
        card.Add(NativeTheme.Metric(Text("Installed Essence"),
            snapshot.ReceiptInstalledEssence is { } installedEssence
                ? installedEssence.ToString("0.####", CultureInfo.CurrentCulture)
                : Text("Not recorded on this receipt")));
        if (snapshot.Preparation is { Exact: true } preparation
            && preparation.ContentRevision == receipt.ContentRevision
            && string.Equals(preparation.CharacterDigest, receipt.CharacterDigest, StringComparison.Ordinal))
        {
            card.Add(NativeTheme.Metric(
                Text("Essence hole before / after"),
                Format("{0} / {1}", EssenceHole(receipt.PreviousEssenceHoleRating),
                    EssenceHole(preparation.EssenceHoleRating))));
        }
        card.Add(NativeTheme.Metric(
            Text("Expense time"),
            receipt.ExpenseDate.ToLocalTime().ToString("g", CultureInfo.CurrentCulture)));
        card.Add(NativeTheme.Body(
            snapshot.IsUndoExpired
                ? Text("These amounts show the balance at the time of purchase.")
                : Text("Keep this receipt on this phone to undo. A later saved change or starting another purchase ends this undo option."),
            NativeTheme.Muted));

        Button undo = NativeTheme.SecondaryButton(Text("Undo this purchase"));
        string? blocker = Coordinator.CareerCyberwarePurchaseBlocker(snapshot);
        undo.IsEnabled = snapshot.CanUndo && blocker is null;
        undo.AutomationId = "career-cyberware-purchase-undo";
        undo.Clicked += async (_, _) => await RunAsync(async () =>
        {
            bool accepted = await DisplayAlertAsync(
                Text("Undo cyberware purchase"),
                Format("Undo {0}? Remove the implant and its nuyen expense, refund {1}, and restore the previous Essence hole values.",
                    purchase, Nuyen(-receipt.NuyenDelta)),
                Text("Undo"),
                Text("Keep purchase"));
            if (!accepted)
                return;
            Sr5CareerCyberwarePurchaseSnapshot result =
                await Coordinator.RunOrdinaryCyberwarePurchaseAsync(snapshot, undo: true);
            SetOperationNotice(result, entry, appearance);
        });
        card.Add(undo);

        Button next = NativeTheme.SecondaryButton(Text("Start another purchase"));
        next.IsEnabled = snapshot.CanReopen && blocker is null;
        next.AutomationId = "career-cyberware-purchase-reopen";
        next.Clicked += async (_, _) => await RunAsync(async () =>
        {
            bool accepted = await DisplayAlertAsync(
                Text("Start another purchase"),
                snapshot.IsUndoExpired
                    ? Text("Start a new purchase? This closes the earlier receipt. Undo has already expired.")
                    : Text("Start a new purchase? This closes the current receipt and ends undo for this purchase on this phone."),
                Text("Continue"),
                Text("Keep receipt"));
            if (!accepted)
                return;
            Sr5CareerCyberwarePurchaseSnapshot result = await Coordinator.RunOrdinaryCyberwarePurchaseAsync(snapshot, reopen: true);
            SetOperationNotice(result, entry, appearance);
        });
        card.Add(next);
        if (blocker is not null) card.Add(NativeTheme.Body(PurchaseBlockerNotice(blocker), NativeTheme.Muted));
        if (!snapshot.IsReady) AddBlockers(snapshot.Blockers);

        Border border = NativeTheme.Card(card);
        border.AutomationId = "career-cyberware-purchase-receipt";
        _body.Add(border);
    }

    private static string PurchaseDescription(string name, int rating, string grade)
    {
        string ratedName = rating == 0 ? name : Format("{0} · Rating {1}", name, rating);
        return Format("{0} · {1}", ratedName, grade);
    }

    private static string ReceiptPurchaseDescription(Sr5CareerCyberwarePurchaseSnapshot snapshot)
    {
        CharacterCyberwarePurchaseUndoReceipt receipt = snapshot.Checkpoint!.Receipt!;
        CharacterCyberwarePurchaseCatalogEntry? source = null;
        CharacterCyberwarePurchaseGrade? grade = null;
        // Resolve names only from the original catalog and receipt selection.
        // Snapshot.Quote is recomputed on load and is not the saved purchase.
        if (snapshot.Preparation is { Exact: true } preparation
            && string.Equals(preparation.CatalogDigest, receipt.CatalogDigest, StringComparison.Ordinal)
            && receipt.Selection.SourceId == receipt.SourceId
            && receipt.Selection.GradeId == receipt.GradeId)
        {
            var sources = preparation.Entries.Where(candidate => candidate.SourceId == receipt.SourceId).Take(2).ToArray();
            if (sources is [var originalSource])
            {
                source = originalSource;
                var grades = source.Grades.Where(candidate => candidate.Id == receipt.GradeId).Take(2).ToArray();
                if (grades is [var originalGrade])
                    grade = originalGrade;
            }
        }
        return PurchaseDescription(source?.Name ?? Text("Cyberware purchase"), receipt.Selection.Rating,
            grade?.Name ?? Text("Grade unavailable"));
    }

    private void AddRecoveryUnknown()
    {
        Label blocker = NativeTheme.Body(
            Text("The purchase result could not be verified. No purchase will be retried on this phone. Check the saved runner before continuing."),
            NativeTheme.Danger);
        blocker.AutomationId = "career-cyberware-purchase-recovery-unknown";
        _body.Add(NativeTheme.Card(blocker));
    }

    private static string PurchaseBlockerNotice(string blocker)
        => blocker switch
        {
            "Check the pending implant purchase with its original account before starting another purchase." =>
                Text("Check the pending implant purchase with its original account before starting another purchase."),
            "Check the earlier cyberware purchase with its original account before starting another purchase." =>
                Text("Check the earlier cyberware purchase with its original account before starting another purchase."),
            _ => Text("Cyberware purchase unavailable")
        };

    private void AddNotice(string? notice)
    {
        if (string.IsNullOrWhiteSpace(notice)
            || notice == Sr5CareerCyberwarePurchaseNotices.DraftUpdated)
            return;
        string message = notice switch
        {
            Sr5CareerCyberwarePurchaseNotices.DraftRestored =>
                Text("Your saved purchase progress was restored."),
            Sr5CareerCyberwarePurchaseNotices.ReviewStale =>
                Text("The runner or available cyberware changed. Review the current choices again."),
            Sr5CareerCyberwarePurchaseNotices.ReviewReady =>
                Text("The purchase is ready to confirm. Nothing has been bought yet."),
            Sr5CareerCyberwarePurchaseNotices.CommitApplied =>
                Text("Purchase saved with its nuyen expense and Essence changes."),
            Sr5CareerCyberwarePurchaseNotices.CommitRecovered =>
                Text("The interrupted purchase was already saved. It was not bought again."),
            Sr5CareerCyberwarePurchaseNotices.CommitNotApplied =>
                Text("The purchase was not saved. Review the current cost and Essence before confirming again."),
            Sr5CareerCyberwarePurchaseNotices.UndoApplied =>
                Text("Purchase undone. The implant and its expense were removed, and nuyen and Essence hole values were restored."),
            Sr5CareerCyberwarePurchaseNotices.UndoExpired =>
                Text("You saved another change, so you can no longer undo this purchase."),
            Sr5CareerCyberwarePurchaseNotices.Reopened =>
                Text("Choose the next purchase and review its cost and Essence."),
            _ => Text("The purchase result could not be verified. No purchase will be retried on this phone. Check the saved runner before continuing.")
        };
        Label label = NativeTheme.Body(message, NativeTheme.Muted);
        label.AutomationId = "career-cyberware-purchase-notice";
        _body.Add(NativeTheme.Card(label));
    }

    private void AddBlockers(IReadOnlyList<string> blockers)
    {
        VerticalStackLayout card = new() { Spacing = 6 };
        card.Add(NativeTheme.Eyebrow(Text("Cyberware purchase unavailable")));
        foreach (string blocker in blockers.DefaultIfEmpty(
                     CharacterCyberwarePurchaseBlockers.SourceAuthorityUnavailable))
        {
            card.Add(NativeTheme.Body(blocker, NativeTheme.Danger));
        }
        Border border = NativeTheme.Card(card);
        border.AutomationId = "career-cyberware-purchase-blockers";
        _body.Add(border);
    }

    private void AddEntry(string label, Entry entry)
    {
        VerticalStackLayout field = new() { Spacing = 5 };
        field.Add(NativeTheme.FieldLabel(label));
        field.Add(entry);
        _body.Add(field);
    }

    private Switch AddSwitch(string label, bool value, string automationId)
    {
        Switch toggle = new() { IsToggled = value, AutomationId = automationId };
        Grid row = new()
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto)
            },
            ColumnSpacing = 12
        };
        row.Add(NativeTheme.Body(label), 0, 0);
        row.Add(toggle, 1, 0);
        _body.Add(NativeTheme.Card(row));
        return toggle;
    }

    internal static string Nuyen(decimal value)
        => Format("{0} nuyen", value.ToString("0.##", CultureInfo.CurrentCulture));

    internal static string StoredRating(int? value)
        => value?.ToString(CultureInfo.InvariantCulture) ?? Text("not present");

    private static string EssenceHole(int? value)
        => value.HasValue
            ? (value.Value / 100m).ToString("0.##", CultureInfo.CurrentCulture)
            : Text("not recorded");

    internal static string ShortDigest(string value)
        => value.Length <= 19 ? value : value[..19] + "…";
}

public sealed class Sr5CareerCyberwareCatalogPage : CareerCommerceCatalogPage<Sr5CareerCyberwarePurchaseSnapshot>
{
    private readonly Action<Sr5CareerCyberwarePurchaseSnapshot>? _selectionChanged;
    private readonly VerticalStackLayout _body = new()
    {
        Padding = new Thickness(20, 18, 20, 40),
        Spacing = 12
    };

    public Sr5CareerCyberwareCatalogPage(RunnerSessionCoordinator coordinator,
        Action<Sr5CareerCyberwarePurchaseSnapshot>? selectionChanged = null) : base(coordinator)
    {
        _selectionChanged = selectionChanged;
        Title = Text("Choose cyberware");
        AutomationId = "sr5-career-cyberware-catalog-page";
        Content = new ScrollView { Content = _body };
    }

    protected override VerticalStackLayout CatalogBody => _body;
    protected override Task<Sr5CareerCyberwarePurchaseSnapshot> LoadCatalogAsync(CancellationToken token, Func<bool> isCurrentPage)
        => Coordinator.LoadCareerCyberwarePurchaseAsync(token, isCurrentPage);

    protected override void RenderCatalog(Sr5CareerCyberwarePurchaseSnapshot snapshot)
    {
        _body.Clear();
        if (!snapshot.CanEditSelection || snapshot.Preparation is not { } preparation)
        {
            AddUnavailable();
            return;
        }

        SearchBar search = NativeTheme.SearchField("career-cyberware-catalog-search", string.Empty,
            Text("Search by name, category, book or page"));
        Label noResults = NativeTheme.Body(
            Text("No matching cyberware."), NativeTheme.Muted);
        noResults.AutomationId = "career-cyberware-catalog-no-results";
        _body.Add(search);
        _body.Add(noResults);
        var groups = new List<(string Category, Label Heading, List<(string Name, string Book, string Page, Border Row)> Rows)>();
        foreach (IGrouping<string, CharacterCyberwarePurchaseCatalogEntry> category in
                 preparation.Entries.GroupBy(static entry => entry.Category, StringComparer.Ordinal)
                     .OrderBy(static group => group.Key, StringComparer.CurrentCultureIgnoreCase))
        {
            Label heading = NativeTheme.Eyebrow(category.Key);
            var rows = new List<(string Name, string Book, string Page, Border Row)>();
            groups.Add((category.Key, heading, rows));
            _body.Add(heading);
            foreach (CharacterCyberwarePurchaseCatalogEntry entry in category
                         .OrderBy(static item => item.Name, StringComparer.CurrentCultureIgnoreCase))
            {
                Border row = NativeTheme.NavigationRow(
                    entry.Name,
                    Format(
                        "cost {0} · Essence {1} · availability {2} · {3} {4}",
                        entry.CostExpression,
                        entry.EssenceExpression,
                        entry.AvailabilityExpression,
                        entry.SourceBook,
                        entry.Page),
                    () => SelectAsync(snapshot, entry),
                    automationId: $"career-cyberware-source-{entry.SourceId.Value:N}");
                rows.Add((entry.Name, entry.SourceBook, entry.Page, row));
                _body.Add(row);
            }
        }

        // Keep the input and exact-source rows mounted: typing only changes visibility.
        // Each render owns its filter; detached controls cannot change a newer catalog.
        long appearance = CaptureAppearanceGeneration();
        search.TextChanged += (_, args) =>
        {
            if (!_body.IsEnabled || !ReferenceEquals(search.Parent, _body)
                || !IsCurrentAppearanceGeneration(appearance)) return;
            Filter(args.NewTextValue);
        };
        Filter(search.Text);

        void Filter(string? text)
        {
            string query = text?.Trim() ?? string.Empty;
            bool any = false;
            foreach (var group in groups)
            {
                bool categoryMatches = group.Category.Contains(query, StringComparison.OrdinalIgnoreCase);
                bool groupMatches = false;
                foreach (var (name, book, page, row) in group.Rows)
                {
                    row.IsVisible = categoryMatches || name.Contains(query, StringComparison.OrdinalIgnoreCase)
                        || book.Contains(query, StringComparison.OrdinalIgnoreCase)
                        || page.Contains(query, StringComparison.OrdinalIgnoreCase);
                    groupMatches |= row.IsVisible;
                }
                group.Heading.IsVisible = groupMatches;
                any |= groupMatches;
            }
            noResults.IsVisible = !any;
        }
    }

    private Task SelectAsync(
        Sr5CareerCyberwarePurchaseSnapshot snapshot,
        CharacterCyberwarePurchaseCatalogEntry entry)
        => RunWithConditionalRefreshAsync(async () =>
    {
        Sr5CareerCyberwarePurchaseSnapshot updated = Coordinator.UpdateCareerCyberwarePurchaseSelection(snapshot,
            Sr5CareerCyberwarePurchaseSelectionModel.ForSource(entry));
        _selectionChanged?.Invoke(updated);
        await Navigation.PopAsync();
        return false;
    });

    private void AddUnavailable()
    {
        Label blocker = NativeTheme.Body(
            Text("The exact Cyberware catalog changed or became unavailable. Return to the purchase page."),
            NativeTheme.Danger);
        blocker.AutomationId = "career-cyberware-catalog-unavailable";
        _body.Add(NativeTheme.Card(blocker));
    }

}

public sealed class Sr5CareerCyberwareGradePage : CareerCommerceCatalogPage<Sr5CareerCyberwarePurchaseSnapshot>
{
    private readonly Action<Sr5CareerCyberwarePurchaseSnapshot>? _selectionChanged;
    private readonly VerticalStackLayout _body = new()
    {
        Padding = new Thickness(20, 18, 20, 40),
        Spacing = 12
    };

    public Sr5CareerCyberwareGradePage(RunnerSessionCoordinator coordinator,
        Action<Sr5CareerCyberwarePurchaseSnapshot>? selectionChanged = null) : base(coordinator)
    {
        _selectionChanged = selectionChanged;
        Title = Text("Choose grade");
        AutomationId = "sr5-career-cyberware-grade-page";
        Content = new ScrollView { Content = _body };
    }

    protected override VerticalStackLayout CatalogBody => _body;
    protected override Task<Sr5CareerCyberwarePurchaseSnapshot> LoadCatalogAsync(CancellationToken token, Func<bool> isCurrentPage)
        => Coordinator.LoadCareerCyberwarePurchaseAsync(token, isCurrentPage);

    protected override void RenderCatalog(Sr5CareerCyberwarePurchaseSnapshot snapshot)
    {
        _body.Clear();
        CharacterCyberwarePurchaseCatalogEntry? source = snapshot.Preparation?.Entries.SingleOrDefault(candidate =>
            candidate.SourceId == snapshot.Selection.SourceId);
        if (!snapshot.CanEditSelection || source is null)
        {
            Label blocker = NativeTheme.Body(
                Text("Choose an exact Cyberware source before selecting its grade."),
                NativeTheme.Danger);
            blocker.AutomationId = "career-cyberware-grade-unavailable";
            _body.Add(NativeTheme.Card(blocker));
            return;
        }

        foreach (CharacterCyberwarePurchaseGrade grade in source.Grades)
        {
            _body.Add(NativeTheme.NavigationRow(
                grade.Name,
                Format(
                    "Cost × {0} · Essence × {1} · availability {2}",
                    grade.CostMultiplier,
                    grade.EssenceMultiplier,
                    grade.AvailabilityModifier),
                () => SelectAsync(snapshot, grade),
                automationId: $"career-cyberware-grade-{grade.Id.Value:N}"));
        }
    }

    private Task SelectAsync(
        Sr5CareerCyberwarePurchaseSnapshot snapshot,
        CharacterCyberwarePurchaseGrade grade)
        => RunWithConditionalRefreshAsync(async () =>
    {
        Sr5CareerCyberwarePurchaseSnapshot updated = Coordinator.UpdateCareerCyberwarePurchaseSelection(snapshot, snapshot.Selection with
        {
            GradeId = grade.Id
        });
        _selectionChanged?.Invoke(updated);
        await Navigation.PopAsync();
        return false;
    });
}

internal static class Sr5CareerPriceAdjustmentInput
{
    internal static string Format(decimal value) =>
        value.ToString("0.############################", CultureInfo.CurrentCulture);

    internal static string Instructions => Text(
        "Price adjustment must be from -99 to 1000 with at most two decimal places. "
        + "Use your local decimal separator or a dot, without thousands separators.");

    internal static bool TryParse(string? text, out decimal value)
    {
        value = 0m;
        if (string.IsNullOrEmpty(text)) return false;
        NumberFormatInfo numberFormat = CultureInfo.CurrentCulture.NumberFormat;
        bool negative;
        string magnitude;
        if (text.StartsWith(numberFormat.NegativeSign, StringComparison.Ordinal))
        { negative = true; magnitude = text[numberFormat.NegativeSign.Length..]; }
        else if (text.StartsWith(numberFormat.PositiveSign, StringComparison.Ordinal))
        { negative = false; magnitude = text[numberFormat.PositiveSign.Length..]; }
        else
        {
            // Keep the invariant signs accepted by the previous editable form.
            negative = text[0] == '-';
            magnitude = text[0] is '-' or '+' ? text[1..] : text;
        }
        string normalized = magnitude.Replace(
            numberFormat.NumberDecimalSeparator, ".", StringComparison.Ordinal);
        int point = normalized.IndexOf('.');
        // Three-digit suffixes are ambiguous with grouping. Editable values are
        // ungrouped decimals in Core's two-place domain; never round input to fit.
        if (point >= 0 && normalized.Length - point - 1 > CharacterCyberwarePurchaseRules.MarkupDecimalPlaces)
            return false;
        try
        {
            decimal parsed = Sr5PlayDecimalInput.Parse(magnitude);
            if (negative) parsed = -parsed;
            if (parsed < CharacterCyberwarePurchaseRules.MinimumMarkupPercent
                || parsed > CharacterCyberwarePurchaseRules.MaximumMarkupPercent)
                return false;
            value = parsed;
            return true;
        }
        catch (Exception error) when (error is FormatException or OverflowException)
        {
            return false;
        }
    }
}
