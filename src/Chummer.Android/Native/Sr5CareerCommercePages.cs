using System.Globalization;
using Chummer.Contracts.Characters;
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
        _body.Add(NativeTheme.Eyebrow(Text("SR5 Career · Typed commerce")));
        _body.Add(NativeTheme.Title(Text("Gear and implants")));
        _body.Add(NativeTheme.Body(
            Text("Buy, sell or remove supported gear, purchase cyberware, define a custom drug or buy more doses, or use the vehicle and drone workshop."),
            NativeTheme.Muted));
        _body.Add(NativeTheme.Body(
            Text("Choose an action. Review its options and any applicable cost or sale proceeds before confirming. Gear removal leaves Nuyen and expense history unchanged."),
            NativeTheme.Muted));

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
            Text("Exact chassis → modifications and weapon mounts → Core quote → durable purchase receipt"),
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
            Text("Remove gear"), Text("Review a whole stack and its supported contents, then confirm removal."),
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
    private readonly VerticalStackLayout _body = new()
    {
        Padding = new Thickness(20, 18, 20, 40),
        Spacing = 14
    };
    private string? _operationNotice;
    private readonly VerticalStackLayout _quoteAndActions = new() { Spacing = 12 };
    private Sr5CareerCyberwarePurchasePreview? _preview;

    public Sr5CareerCyberwarePurchasePage(RunnerSessionCoordinator coordinator) : base(coordinator)
    {
        Title = Text("Purchase cyberware");
        AutomationId = "sr5-career-cyberware-purchase-page";
        Content = new ScrollView { Content = _body };
    }

    protected override VerticalStackLayout CatalogBody => _body;
    protected override Task<Sr5CareerCyberwarePurchaseSnapshot> LoadCatalogAsync(CancellationToken token, Func<bool> isCurrentPage)
        => Coordinator.LoadCareerCyberwarePurchaseAsync(token, isCurrentPage);

    protected override void RenderCatalog(Sr5CareerCyberwarePurchaseSnapshot snapshot)
    {
        _preview?.Invalidate();
        _preview = new Sr5CareerCyberwarePurchasePreview(snapshot);
        _quoteAndActions.Clear();
        _body.Clear();
        _body.Add(NativeTheme.Eyebrow(Text("SR5 Career · Atomic purchase receipt")));
        _body.Add(NativeTheme.Title(Text("Purchase cyberware")));
        _body.Add(NativeTheme.Body(
            Text("Select one exact top-level Cyberware source and grade, review Core's current Nuyen and Essence quote, then confirm separately."),
            NativeTheme.Muted));

        AddNotice(_operationNotice ?? snapshot.Notice);
        if (snapshot.IsRecoveryUnknown)
        {
            AddRecoveryUnknown();
            return;
        }
        if (snapshot.HasAppliedReceipt)
        {
            AddReceipt(snapshot);
            return;
        }

        if (!snapshot.IsReady || snapshot.Preparation is not { } preparation)
        {
            AddBlockers(snapshot.Blockers);
            return;
        }
        AddBinding(preparation);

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
        _preview?.Invalidate();
        base.OnDisappearing();
    }

    private void RequireCurrentConfiguration(Sr5CareerCyberwarePurchasePreview preview, long appearance)
    {
        if (!ReferenceEquals(_preview, preview) || !IsCurrentAppearanceGeneration(appearance))
            throw new InvalidOperationException(Text("The Cyberware configuration changed. Reload the purchase page."));
    }

    private void AddBinding(CharacterCyberwarePurchasePreparation preparation)
    {
        VerticalStackLayout card = new() { Spacing = 6 };
        card.Add(NativeTheme.Metric(
            Text("Saved revision"),
            preparation.ContentRevision.ToString(CultureInfo.InvariantCulture)));
        card.Add(NativeTheme.Metric(Text("Available nuyen"), Nuyen(preparation.AvailableNuyen)));
        card.Add(NativeTheme.Metric(Text("Settings profile"), preparation.SettingsProfileId));
        card.Add(NativeTheme.Metric(Text("Catalog"), ShortDigest(preparation.CatalogDigest)));
        card.Add(NativeTheme.Metric(Text("Source bytes"), ShortDigest(preparation.CyberwareXmlDigest)));
        card.Add(NativeTheme.Metric(
            Text("Excluded unsupported catalog rows"),
            preparation.Exclusions.Count.ToString(CultureInfo.InvariantCulture)));
        Border border = NativeTheme.Card(card);
        border.AutomationId = "career-cyberware-purchase-binding";
        _body.Add(border);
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
                ? Text("Choose one exact source identity")
                : Format("{0} · {1} · {2} {3}", source.Name, source.Category, source.SourceBook, source.Page),
            () => Navigation.PushAsync(new Sr5CareerCyberwareCatalogPage(Coordinator)),
            automationId: "career-cyberware-purchase-source-route"));
        _body.Add(NativeTheme.NavigationRow(
            Text("Grade"),
            grade is null ? Text("Choose one exact grade identity") : grade.Name,
            () => Navigation.PushAsync(new Sr5CareerCyberwareGradePage(Coordinator)),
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
        if (source is not null && (source.MinimumRating != 0 || source.MaximumRating != 0))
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
        Entry essenceDiscount = NativeTheme.TextField(
            "career-cyberware-purchase-essence-discount",
            original.EssenceDiscountPercent.ToString(CultureInfo.InvariantCulture),
            Text("Integer percentage"));
        // Both exact domains admit negative values; Android's numeric keyboard
        // is not required to expose a minus sign on every device/locale.
        essenceDiscount.Keyboard = Keyboard.Default;
        essenceDiscount.IsEnabled = snapshot.Preparation!.Settings.AllowEssenceDiscounts;
        AddEntry(Text("Essence discount percent"), essenceDiscount);

        Entry markup = NativeTheme.TextField(
            "career-cyberware-purchase-markup",
            Sr5CareerPriceAdjustmentInput.Format(original.MarkupPercent),
            Text("-99 to 1000; at most two decimal places"));
        markup.Keyboard = Keyboard.Default;
        AddEntry(Text("Markup percent"), markup);

        Switch blackMarket = AddSwitch(
            Text("Black-market discount"),
            original.BlackMarketDiscount,
            "career-cyberware-purchase-black-market");
        blackMarket.IsEnabled = source?.BlackMarketEligible == true;
        Switch freeCost = AddSwitch(
            Text("Free cost"),
            original.FreeCost,
            "career-cyberware-purchase-free-cost");

        void InvalidateQuote()
        {
            if (!ReferenceEquals(_preview, preview) || !IsCurrentAppearanceGeneration(appearance))
                return;
            preview.Invalidate();
            _quoteAndActions.Clear();
            Label changed = NativeTheme.Body(
                Text("Configuration changed. Update the exact quote before reviewing or confirming."), NativeTheme.Muted);
            changed.AutomationId = "career-cyberware-purchase-quote-stale";
            _quoteAndActions.Add(changed);
        }
        if (rating is not null)
            rating.TextChanged += (_, _) => InvalidateQuote();
        essenceDiscount.TextChanged += (_, _) => InvalidateQuote();
        markup.TextChanged += (_, _) => InvalidateQuote();
        blackMarket.Toggled += (_, _) => InvalidateQuote();
        freeCost.Toggled += (_, _) => InvalidateQuote();

        Button apply = NativeTheme.SecondaryButton(Text("Update exact quote"));
        apply.AutomationId = "career-cyberware-purchase-update-quote";
        apply.Clicked += async (_, _) => await RunAsync(() =>
        {
            RequireCurrentConfiguration(preview, appearance);
            int selectedRating = 0;
            if (source is null || !Sr5CareerCyberwarePurchaseSelectionModel.TryParseRating(
                    source, rating is null ? "0" : rating.Text, out selectedRating))
                throw new InvalidOperationException(Text("Choose a rating within the current source range."));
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
            Coordinator.UpdateCareerCyberwarePurchaseSelection(snapshot, original with
            {
                Rating = selectedRating,
                EssenceDiscountPercent = discount,
                MarkupPercent = markupPercent,
                BlackMarketDiscount = blackMarket.IsToggled,
                FreeCost = freeCost.IsToggled
            });
            _operationNotice = null;
            return Task.CompletedTask;
        });
        _body.Add(apply);
    }

    private void AddQuote(Sr5CareerCyberwarePurchaseSnapshot snapshot)
    {
        _quoteAndActions.Add(NativeTheme.Eyebrow(Text("Exact Core quote")));
        if (!snapshot.HasMatchingQuote || snapshot.Quote is not { Exact: true } quote)
        {
            Label blocker = NativeTheme.Body(
                snapshot.Quote is { Exact: false } blocked ? blocked.BlockReason
                    : Text("The Cyberware configuration changed. Reload the purchase page."),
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
        card.Add(NativeTheme.Metric(Text("Charged now"), Nuyen(quote.ChargedCost)));
        card.Add(NativeTheme.Metric(
            Text("Nuyen after purchase"),
            Nuyen(snapshot.Preparation.AvailableNuyen + quote.NuyenDelta)));
        card.Add(NativeTheme.Metric(Text("Source availability"), source.AvailabilityExpression));
        card.Add(NativeTheme.Metric(
            Text("Grade availability modifier"),
            grade.AvailabilityModifier.ToString(CultureInfo.InvariantCulture)));
        card.Add(NativeTheme.Metric(
            Text("Final availability"),
            Text("Unavailable · Core carries the source expression and grade modifier separately")));
        card.Add(NativeTheme.Metric(
            Text("Karma mutation"),
            Text("None · this bounded purchase command contains no Karma field")));
        card.Add(NativeTheme.Metric(
            Text("Installed Essence"),
            quote.InstalledEssence.ToString("0.####", CultureInfo.CurrentCulture)));
        card.Add(NativeTheme.Metric(
            Text("Essence hole before / after"),
            Format(
                "{0} / {1}",
                StoredRating(snapshot.Preparation.EssenceHoleRating),
                StoredRating(quote.NewEssenceHoleRating))));
        card.Add(NativeTheme.Metric(
            Text("Elapsed time mutation"),
            Text("Unavailable · this bounded command carries no calendar or elapsed-time mutation")));
        card.Add(NativeTheme.Metric(
            Text("Bounded command prerequisites"),
            Text("Satisfied for this exact Core quote; final availability and elapsed time remain unresolved")));
        card.Add(NativeTheme.Metric(Text("Quote"), ShortDigest(quote.QuoteDigest)));
        Border border = NativeTheme.Card(card);
        border.AutomationId = "career-cyberware-purchase-quote";
        _quoteAndActions.Add(border);
    }

    private void AddActions(Sr5CareerCyberwarePurchaseSnapshot snapshot)
    {
        Sr5CareerCyberwarePurchasePreview preview = _preview!;
        long appearance = CaptureAppearanceGeneration();
        if (preview.CanReview)
        {
            Button review = NativeTheme.PrimaryButton(Text("Lock exact review"));
            review.AutomationId = "career-cyberware-purchase-review";
            review.Clicked += async (_, _) => await RunAsync(() =>
            {
                RequireCurrentConfiguration(preview, appearance);
                if (!preview.CanReview)
                    throw new InvalidOperationException(Text("Configuration changed. Update the exact quote before reviewing or confirming."));
                Sr5CareerCyberwarePurchaseSnapshot reviewed = Coordinator.ReviewCareerCyberwarePurchase(snapshot);
                _operationNotice = reviewed.Notice;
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
                throw new InvalidOperationException(Text("Configuration changed. Update the exact quote before reviewing or confirming."));
            bool accepted = await DisplayAlertAsync(
                Text("Confirm exact Cyberware purchase"),
                Text("Apply this digest-bound Core quote to the current clean saved Career revision?"),
                Text("Confirm"),
                Text("Keep reviewing"));
            if (!accepted)
                return;
            RequireCurrentConfiguration(preview, appearance);
            if (!preview.CanConfirm)
                throw new InvalidOperationException(Text("Configuration changed. Update the exact quote before reviewing or confirming."));
            Sr5CareerCyberwarePurchaseSnapshot result =
                await Coordinator.RunOrdinaryCyberwarePurchaseAsync(snapshot);
            _operationNotice = result.Notice;
        });
        _quoteAndActions.Add(confirm);
    }

    private void AddReviewDiff(Sr5CareerCyberwarePurchaseSnapshot snapshot)
    {
        CharacterCyberwarePurchasePreparation preparation = snapshot.Preparation!;
        CharacterCyberwarePurchaseQuote quote = snapshot.Quote!;
        CharacterCyberwarePurchaseCommand command = snapshot.Checkpoint!.Command!;
        VerticalStackLayout card = new() { Spacing = 6 };
        card.Add(NativeTheme.Eyebrow(Text("Review exact diff")));
        if (quote.Rating != 0)
            card.Add(NativeTheme.Metric(Text("Rating"), quote.Rating.ToString(CultureInfo.InvariantCulture)));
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
                StoredRating(preparation.EssenceHoleRating),
                StoredRating(quote.NewEssenceHoleRating))));
        card.Add(NativeTheme.Metric(
            Text("New Cyberware instance"),
            command.NewInstanceId.Value.ToString("D")));
        card.Add(NativeTheme.Metric(Text("New Nuyen expense"), command.NewExpenseId.ToString("D")));
        card.Add(NativeTheme.Metric(
            Text("Expense time"),
            command.ExpenseDate.ToLocalTime().ToString("g", CultureInfo.CurrentCulture)));
        Label sideEffects = NativeTheme.Body(
            Text("Confirm creates exactly one Cyberware instance and one Nuyen expense in one atomic saved revision. It does not create a calendar entry or apply elapsed time."),
            NativeTheme.Muted);
        sideEffects.AutomationId = "career-cyberware-purchase-review-side-effects";
        card.Add(sideEffects);
        Border border = NativeTheme.Card(card);
        border.AutomationId = "career-cyberware-purchase-review-diff";
        _quoteAndActions.Add(border);
    }

    private void AddReceipt(Sr5CareerCyberwarePurchaseSnapshot snapshot)
    {
        CharacterCyberwarePurchaseUndoReceipt receipt = snapshot.Checkpoint!.Receipt!;
        VerticalStackLayout card = new() { Spacing = 7 };
        card.Add(NativeTheme.Eyebrow(Text("Verified Career receipt")));
        card.Add(NativeTheme.Title(snapshot.Quote?.Name ?? Text("Cyberware purchase"), 21));
        card.Add(NativeTheme.Metric(
            Text("Saved revision"),
            receipt.ContentRevision.ToString(CultureInfo.InvariantCulture)));
        card.Add(NativeTheme.Metric(Text("Instance"), receipt.InstanceId.Value.ToString("D")));
        card.Add(NativeTheme.Metric(Text("Expense"), receipt.ExpenseId.ToString("D")));
        card.Add(NativeTheme.Metric(Text("Receipt"), ShortDigest(receipt.ReceiptDigest)));

        Button undo = NativeTheme.SecondaryButton(Text("Undo this purchase"));
        string? blocker = Coordinator.CareerCyberwarePurchaseBlocker(snapshot);
        undo.IsEnabled = snapshot.IsReady && blocker is null;
        undo.AutomationId = "career-cyberware-purchase-undo";
        undo.Clicked += async (_, _) => await RunAsync(async () =>
        {
            bool accepted = await DisplayAlertAsync(
                Text("Undo exact Cyberware purchase"),
                Text("Remove only the Cyberware and expense proven by this receipt in one new atomic saved revision?"),
                Text("Undo"),
                Text("Keep purchase"));
            if (!accepted)
                return;
            Sr5CareerCyberwarePurchaseSnapshot result =
                await Coordinator.RunOrdinaryCyberwarePurchaseAsync(snapshot, undo: true);
            _operationNotice = result.Notice;
        });
        card.Add(undo);

        Button next = NativeTheme.SecondaryButton(Text("Finish receipt and start another purchase"));
        next.IsEnabled = snapshot.IsReady && blocker is null;
        next.AutomationId = "career-cyberware-purchase-reopen";
        next.Clicked += async (_, _) => await RunAsync(async () =>
        {
            bool accepted = await DisplayAlertAsync(
                Text("Start another purchase"),
                Text("Close this phone undo receipt and prepare a new purchase from the current saved revision?"),
                Text("Continue"),
                Text("Keep receipt"));
            if (!accepted)
                return;
            Sr5CareerCyberwarePurchaseSnapshot result = await Coordinator.RunOrdinaryCyberwarePurchaseAsync(snapshot, reopen: true);
            _operationNotice = result.Notice;
        });
        card.Add(next);
        if (blocker is not null) card.Add(NativeTheme.Body(PurchaseBlockerNotice(blocker), NativeTheme.Muted));
        if (!snapshot.IsReady) AddBlockers(snapshot.Blockers);

        Border border = NativeTheme.Card(card);
        border.AutomationId = "career-cyberware-purchase-receipt";
        _body.Add(border);
    }

    private void AddRecoveryUnknown()
    {
        Label blocker = NativeTheme.Body(
            Text("Recovery is locked because neither the exact saved receipt nor an unchanged pre-commit revision can be proven. This phone will not replay the purchase."),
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
            _ => Text("Cyberware purchase authority unavailable")
        };

    private void AddNotice(string? notice)
    {
        if (string.IsNullOrWhiteSpace(notice))
            return;
        string message = notice switch
        {
            Sr5CareerCyberwarePurchaseNotices.DraftRestored =>
                Text("The phone draft was restored for this exact runner and catalog revision."),
            Sr5CareerCyberwarePurchaseNotices.ReviewStale =>
                Text("The runner or catalog changed. The selection was rebound and the old review was discarded."),
            Sr5CareerCyberwarePurchaseNotices.ReviewReady =>
                Text("The exact quote and new stable identities are durably reviewed. Confirm separately."),
            Sr5CareerCyberwarePurchaseNotices.CommitApplied =>
                Text("Core saved the Cyberware, Nuyen expense, Essence bookkeeping, and receipt atomically."),
            Sr5CareerCyberwarePurchaseNotices.CommitRecovered =>
                Text("Receipt lookup proved the interrupted purchase was already saved."),
            Sr5CareerCyberwarePurchaseNotices.CommitNotApplied =>
                Text("Core proved the purchase was not saved. Review the current quote before confirming again."),
            Sr5CareerCyberwarePurchaseNotices.UndoApplied =>
                Text("The receipt-bound Cyberware purchase was undone in one saved revision."),
            Sr5CareerCyberwarePurchaseNotices.Reopened =>
                Text("A new purchase draft is bound to the current saved runner revision."),
            _ => Text("The purchase outcome is not provable from the current receipt and runner revision.")
        };
        Label label = NativeTheme.Body(message, NativeTheme.Muted);
        label.AutomationId = "career-cyberware-purchase-notice";
        _body.Add(NativeTheme.Card(label));
    }

    private void AddBlockers(IReadOnlyList<string> blockers)
    {
        VerticalStackLayout card = new() { Spacing = 6 };
        card.Add(NativeTheme.Eyebrow(Text("Cyberware purchase authority unavailable")));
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

    internal static string ShortDigest(string value)
        => value.Length <= 19 ? value : value[..19] + "…";
}

public sealed class Sr5CareerCyberwareCatalogPage : CareerCommerceCatalogPage<Sr5CareerCyberwarePurchaseSnapshot>
{
    private readonly VerticalStackLayout _body = new()
    {
        Padding = new Thickness(20, 18, 20, 40),
        Spacing = 12
    };

    public Sr5CareerCyberwareCatalogPage(RunnerSessionCoordinator coordinator) : base(coordinator)
    {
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
        _body.Add(NativeTheme.Eyebrow(Text("Pinned effective cyberware catalog")));
        _body.Add(NativeTheme.Title(Text("Choose cyberware")));
        if (!snapshot.IsReady || snapshot.Preparation is not { } preparation)
        {
            AddUnavailable();
            return;
        }

        foreach (IGrouping<string, CharacterCyberwarePurchaseCatalogEntry> category in
                 preparation.Entries.GroupBy(static entry => entry.Category, StringComparer.Ordinal)
                     .OrderBy(static group => group.Key, StringComparer.CurrentCultureIgnoreCase))
        {
            _body.Add(NativeTheme.Eyebrow(category.Key));
            foreach (CharacterCyberwarePurchaseCatalogEntry entry in category
                         .OrderBy(static item => item.Name, StringComparer.CurrentCultureIgnoreCase))
            {
                _body.Add(NativeTheme.NavigationRow(
                    entry.Name,
                    Format(
                        "cost {0} · Essence {1} · availability {2} · {3} {4}",
                        entry.CostExpression,
                        entry.EssenceExpression,
                        entry.AvailabilityExpression,
                        entry.SourceBook,
                        entry.Page),
                    () => SelectAsync(snapshot, entry),
                    automationId: $"career-cyberware-source-{entry.SourceId.Value:N}"));
            }
        }
    }

    private Task SelectAsync(
        Sr5CareerCyberwarePurchaseSnapshot snapshot,
        CharacterCyberwarePurchaseCatalogEntry entry)
        => RunWithConditionalRefreshAsync(async () =>
    {
        Coordinator.UpdateCareerCyberwarePurchaseSelection(snapshot,
            Sr5CareerCyberwarePurchaseSelectionModel.ForSource(entry));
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
    private readonly VerticalStackLayout _body = new()
    {
        Padding = new Thickness(20, 18, 20, 40),
        Spacing = 12
    };

    public Sr5CareerCyberwareGradePage(RunnerSessionCoordinator coordinator) : base(coordinator)
    {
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
        _body.Add(NativeTheme.Eyebrow(Text("Source-authorized grades")));
        _body.Add(NativeTheme.Title(Text("Choose grade")));
        CharacterCyberwarePurchaseCatalogEntry? source = snapshot.Preparation?.Entries.SingleOrDefault(candidate =>
            candidate.SourceId == snapshot.Selection.SourceId);
        if (!snapshot.IsReady || source is null)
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
        Coordinator.UpdateCareerCyberwarePurchaseSelection(snapshot, snapshot.Selection with
        {
            GradeId = grade.Id
        });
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
