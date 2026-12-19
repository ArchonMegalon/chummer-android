using System.Globalization;
using Chummer.Contracts.Characters;
using Chummer.Presentation.Overview;
using static Chummer.Android.Native.Sr5CareerFlowStrings;

namespace Chummer.Android.Native;

/// <summary>Cyberware and bioware. The UI renders typed Core choices and consequences; it never reads source XML.</summary>
public sealed class Sr5CareerBiowarePurchasePage(RunnerSessionCoordinator coordinator)
    : Sr5CareerAugmentationPurchasePage(coordinator, CharacterAugmentationKind.Bioware);

public class Sr5CareerAugmentationPurchasePage : NativePageBase
{
    private readonly CharacterAugmentationKind _kind;
    private readonly VerticalStackLayout _body = new() { Padding = new Thickness(20, 18, 20, 40), Spacing = 14 };
    private CancellationTokenSource? _work;
    private long _generation;
    private bool _busy;

    public Sr5CareerAugmentationPurchasePage(RunnerSessionCoordinator coordinator, CharacterAugmentationKind kind) : base(coordinator)
    {
        if (kind is not (CharacterAugmentationKind.Cyberware or CharacterAugmentationKind.Bioware))
            throw new ArgumentOutOfRangeException(nameof(kind));
        _kind = kind;
        Title = PurchaseText("Buy bioware");
        AutomationId = Id("sr5-career-bioware-purchase-page");
        Content = new ScrollView { Content = _body };
    }

    protected override void Refresh()
    {
        if (!_busy) _ = LoadAsync();
    }

    private Task LoadAsync() => ExecuteAsync((token, current) => Coordinator.LoadCareerAugmentationPurchaseAsync(token, current, _kind));

    protected override void OnDisappearing()
    {
        ++_generation;
        _work?.Cancel();
        _work = null;
        _busy = false;
        base.OnDisappearing();
    }

    private async Task ExecuteAsync(
        Func<CancellationToken, Func<bool>, Task<Sr5CareerAugmentationPurchaseSnapshot>> action)
    {
        if (_busy) return;
        _busy = true;
        long generation = ++_generation;
        long appearance = CaptureAppearanceGeneration();
        using var lifetime = new CancellationTokenSource();
        _work = lifetime;
        bool Visible() => generation == _generation && IsCurrentAppearanceGeneration(appearance);
        bool Current() => Visible() && !lifetime.IsCancellationRequested;
        void ShowStopped(bool allowReload = true) =>
            ShowRecoveryReload("Waiting stopped. Check the saved result before starting another purchase.", allowReload);
        _body.Clear();
        _body.Add(NativeTheme.Title(PurchaseText("Checking bioware purchase")));
        var progress = new ActivityIndicator { IsRunning = true, AutomationId = Id("bioware-purchase-progress") };
        _body.Add(progress);
        _body.Add(NativeTheme.Body(Text("Checking the saved runner, purchase options and any pending result."), NativeTheme.Muted));
        var cancel = NativeTheme.SecondaryButton(Text("Stop waiting"));
        cancel.AutomationId = Id("bioware-purchase-cancel-wait");
        void StopWaiting(object? sender, EventArgs args)
        {
            if (!ReferenceEquals(_work, lifetime) || !Current() || !cancel.IsEnabled) return;
            cancel.Clicked -= StopWaiting;
            cancel.IsEnabled = false;
            progress.IsRunning = false;
            ShowStopped(allowReload: false);
            // The original action still owns _work and _busy until it unwinds. Back remains available;
            // reload must wait because a dispatched save may still finish after cancellation.
            lifetime.Cancel();
        }
        cancel.Clicked += StopWaiting;
        _body.Add(cancel);
        try
        {
            var result = await action(lifetime.Token, Current);
            if (Current()) Render(result, generation, appearance);
            else if (Visible()) ShowStopped();
        }
        catch (OperationCanceledException)
        {
            if (Visible()) ShowStopped();
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            if (!Visible()) return;
            if (lifetime.IsCancellationRequested) ShowStopped();
            else ShowRecoveryReload("Bioware purchases could not be loaded. Reload to check the current runner and any pending purchase.");
        }
        finally
        {
            cancel.Clicked -= StopWaiting;
            if (ReferenceEquals(_work, lifetime)) { _work = null; _busy = false; }
        }
    }

    private void ShowRecoveryReload(string message, bool allowReload = true)
    {
        _body.Clear();
        _body.Add(NativeTheme.Body(PurchaseText(message), NativeTheme.Muted));
        if (!allowReload) return;
        long generation = _generation;
        long appearance = CaptureAppearanceGeneration();
        AddAction("Reload bioware purchases", "bioware-purchase-reload", () => LoadAsync(),
            () => generation == _generation && IsCurrentAppearanceGeneration(appearance));
    }

    private void Render(Sr5CareerAugmentationPurchaseSnapshot snapshot, long generation, long appearance)
    {
        bool Current() => generation == _generation && IsCurrentAppearanceGeneration(appearance);
        _body.Clear();
        if (!string.IsNullOrWhiteSpace(snapshot.Notice)) _body.Add(NativeTheme.Body(PurchaseText(snapshot.Notice), NativeTheme.Muted));
        foreach (var blocker in snapshot.Blockers) _body.Add(NativeTheme.Body(blocker, NativeTheme.Danger));
        if (snapshot.Pending is not null)
        {
            _body.Add(NativeTheme.Body(Text(snapshot.Pending.Command.Selection.Kind == CharacterAugmentationKind.Cyberware
                ? "Cyberware" : "Bioware"), NativeTheme.Muted));
            if (snapshot.HasAppliedReceipt && snapshot.Receipt is { } receipt)
            {
                _body.Add(NativeTheme.Metric(Text("Nuyen change"), Number(receipt.NuyenDelta)));
                // A receipt can outlive the displayed revision. Never substitute the earlier quote.
                if (SavedNuyen(snapshot, Coordinator.State) is { } nuyen)
                    _body.Add(NativeTheme.Metric(Text("Available nuyen"), Number(nuyen)));
                _body.Add(NativeTheme.Metric(Text("Saved revision"), receipt.NewContentRevision.ToString(CultureInfo.InvariantCulture)));
                _body.Add(NativeTheme.Metric(Text("Purchased instances"), receipt.InstanceIds.Count.ToString(CultureInfo.InvariantCulture)));
            }
            if (snapshot.CanAcknowledge)
                AddAction("Choose another purchase", "bioware-purchase-acknowledge",
                    () => ExecuteAsync((token, current) => Coordinator.AcknowledgeCareerAugmentationPurchaseAsync(snapshot, current, token, _kind)), Current);
            else
                AddAction("Check bioware purchase", "bioware-purchase-recover", () => LoadAsync(), Current);
            return;
        }
        if (snapshot.Preparation is not { } preparation) return;
        _body.Add(NativeTheme.Metric(Text("Available nuyen"), Number(preparation.AvailableNuyen)));
        if (snapshot.Status == Sr5CareerAugmentationPurchaseStatus.Editing
            && preparation.Exact && preparation.CurrentEssence is { } currentEssence)
            _body.Add(NativeTheme.Metric(Text("Essence before"), Number(currentEssence)));
        if (!preparation.Exact) { AddExclusions(preparation, Current); return; }
        if (snapshot.Status == Sr5CareerAugmentationPurchaseStatus.Reviewed)
        {
            AddQuote(snapshot);
            AddAction("Confirm purchase", "bioware-purchase-confirm",
                () => ExecuteAsync((token, current) => Coordinator.ConfirmCareerAugmentationPurchaseAsync(snapshot, current, token)),
                Current, snapshot.CanConfirm);
            AddAction("Back to options", "bioware-purchase-cancel-review",
                () => ExecuteAsync((token, current) => Coordinator.CancelCareerAugmentationReviewAsync(snapshot, current, token)), Current);
            return;
        }
        var nameComparer = StringComparer.Create(CultureInfo.CurrentCulture, ignoreCase: true);
        var entries = Sr5CareerAugmentationSelection.OrderedChoices(preparation, _kind);
        if (entries.Length == 0 || snapshot.Selection is not { } selected)
        {
            _body.Add(NativeTheme.Body(PurchaseText("No supported Bioware purchases are available for this runner."), NativeTheme.Muted));
            AddExclusions(preparation, Current);
            return;
        }
        var sourceIndex = Array.FindIndex(entries, row => row.SourceId == selected.SourceId);
        if (sourceIndex < 0) { ShowRecoveryReload("The selected Bioware source changed. Reload the purchase options."); return; }
        var source = entries[sourceIndex];
        var duplicateNames = entries.GroupBy(row => row.Name, nameComparer).Where(group => group.Count() > 1)
            .Select(group => group.Key).ToHashSet(nameComparer);
        var sourceNames = entries.Select(row => duplicateNames.Contains(row.Name)
            ? $"{row.Name} ({row.SourceBook} {row.Page} · {row.Category})" : row.Name).ToArray();
        var sourcePicker = Picker("Bioware", "bioware-purchase-source", sourceNames, sourceIndex);
        var grades = source.Grades.ToArray();
        var gradePicker = Picker("Grade", "bioware-purchase-grade", grades.Select(grade => grade.Name).ToArray(),
            Array.FindIndex(grades, grade => grade.Id == selected.GradeId));
        _body.Add(NativeTheme.Body($"{source.Category} · {source.SourceBook} {source.Page}", NativeTheme.Muted));
        Entry? rating = null;
        if (source.MinimumRating != source.MaximumRating)
            rating = Input(Format("Rating ({0}–{1})", source.MinimumRating, source.MaximumRating), "bioware-purchase-rating", selected.Rating);
        else if (selected.Rating != 0)
            _body.Add(NativeTheme.Metric(Text("Rating"), selected.Rating.ToString(CultureInfo.InvariantCulture)));
        var quantity = Input("Quantity", "bioware-purchase-quantity", selected.Quantity);
        _body.Add(NativeTheme.Body(Text("The quote checks how many of this implant the runner can install."), NativeTheme.Muted));
        var essenceDiscount = Input("Essence discount (%)", "bioware-purchase-essence-discount", selected.EssenceDiscountPercent);
        essenceDiscount.Keyboard = Keyboard.Default;
        var markup = Input("Price adjustment (%)", "bioware-purchase-markup", selected.MarkupPercent);
        markup.Text = Sr5CareerPriceAdjustmentInput.Format(selected.MarkupPercent);
        markup.Keyboard = Keyboard.Default;
        var blackMarket = Toggle("Black market discount", "bioware-purchase-black-market", selected.BlackMarketDiscount);
        blackMarket.IsEnabled = source.BlackMarketEligible;
        var free = Toggle("Free purchase", "bioware-purchase-free", selected.FreeCost);
        var validation = NativeTheme.Body(string.Empty, NativeTheme.Danger);
        _body.Add(validation);
        var quoteBody = new VerticalStackLayout { Spacing = 8 };
        _body.Add(quoteBody);
        AddQuote(snapshot, quoteBody);
        bool edited = false;
        var review = AddAction("Review purchase", "bioware-purchase-review",
            () => ExecuteAsync((token, current) => Coordinator.ReviewCareerAugmentationPurchaseAsync(snapshot, current, token)),
            () => Current() && !edited, snapshot.CanReview);
        void Invalidate()
        {
            if (!Current()) return;
            edited = true;
            review.IsEnabled = false;
            quoteBody.Clear();
            quoteBody.Add(NativeTheme.Body(Text("Update the quote to review these options."), NativeTheme.Muted));
        }
        if (rating is not null) rating.TextChanged += (_, _) => Invalidate();
        quantity.TextChanged += (_, _) => Invalidate();
        essenceDiscount.TextChanged += (_, _) => Invalidate();
        markup.TextChanged += (_, _) => Invalidate();
        blackMarket.Toggled += (_, _) => Invalidate();
        free.Toggled += (_, _) => Invalidate();
        gradePicker.SelectedIndexChanged += (_, _) => Invalidate();
        sourcePicker.SelectedIndexChanged += async (_, _) =>
        {
            if (!Current() || sourcePicker.SelectedIndex < 0 || sourcePicker.SelectedIndex >= entries.Length) return;
            Invalidate();
            var selection = Sr5CareerAugmentationSelection.ForSource(entries[sourcePicker.SelectedIndex]);
            await ExecuteAsync((token, current) => Coordinator.SelectCareerAugmentationPurchaseAsync(snapshot, selection, current, token));
        };
        AddAction("Update quote", "bioware-purchase-quote", async () =>
        {
            if (gradePicker.SelectedIndex < 0 || gradePicker.SelectedIndex >= grades.Length
                || !Sr5CareerAugmentationSelection.TryInteger(rating is null ? selected.Rating.ToString(CultureInfo.InvariantCulture) : rating.Text, out int level)
                || !Sr5CareerAugmentationSelection.TryInteger(quantity.Text, out int count)
                || !Sr5CareerAugmentationSelection.TryInteger(essenceDiscount.Text, out int discount)
                || !Sr5CareerPriceAdjustmentInput.TryParse(markup.Text, out decimal adjustment))
            { validation.Text = Text("Enter whole numbers for rating, quantity and Essence discount, and select a grade.")
                    + " " + Sr5CareerPriceAdjustmentInput.Instructions; return; }
            var selection = selected with { GradeId = grades[gradePicker.SelectedIndex].Id, Rating = level,
                Quantity = count, EssenceDiscountPercent = discount, MarkupPercent = adjustment,
                BlackMarketDiscount = blackMarket.IsToggled, FreeCost = free.IsToggled };
            await ExecuteAsync((token, current) => Coordinator.SelectCareerAugmentationPurchaseAsync(snapshot, selection, current, token));
        }, Current);
        AddExclusions(preparation, Current);
    }

    internal static decimal? SavedNuyen(Sr5CareerAugmentationPurchaseSnapshot snapshot, CharacterOverviewState overview)
    {
        // The existing post-confirm refresh can fail, and a cold receipt can predate the
        // current runner. Use only an already loaded projection of this receipt's saved revision.
        if (!snapshot.HasAppliedReceipt || snapshot.Receipt is not { } receipt || snapshot.Pending is not { } pending
            || overview.DisplayOwnerContext is not { IsValid: true } owner || overview.Session.OwnerContext != owner
            || owner.Owner.NormalizedValue != receipt.Binding.OwnerId
            || owner.Owner.IsLocalSingleUser != pending.WasTrustedLocalSingleUser
            || overview.WorkspaceId != snapshot.WorkspaceId || overview.ActiveWorkspace?.Id != snapshot.WorkspaceId
            || receipt.Binding.WorkspaceId != snapshot.WorkspaceId.Value || !overview.HasSavedWorkspace
            || snapshot.ContentRevision != receipt.NewContentRevision || snapshot.SavedRevision != receipt.NewContentRevision
            || overview.ContentRevision != receipt.NewContentRevision || overview.SavedRevision != receipt.NewContentRevision
            || overview.Profile?.Created != true || !string.Equals(overview.Rules?.GameEdition, "SR5", StringComparison.OrdinalIgnoreCase)
            || overview.IsDirty || overview.IsBusy || overview.Error is not null || overview.ConflictState is not null)
            return null;
        return overview.Progress?.Nuyen;
    }

    private void AddQuote(Sr5CareerAugmentationPurchaseSnapshot snapshot, VerticalStackLayout? target = null)
    {
        var body = target ?? _body;
        if (snapshot.Quote is not { } quote) return;
        if (!quote.Allowed) { body.Add(NativeTheme.Body(quote.BlockReason ?? "This purchase is unavailable.", NativeTheme.Danger)); return; }
        var source = snapshot.Preparation!.Entries.Single(row => row.SourceId == quote.Selection.SourceId);
        body.Add(NativeTheme.Title($"{source.Name} · {quote.GradeName}", 20));
        if (source.MinimumRating != source.MaximumRating || quote.Selection.Rating != 0)
            body.Add(NativeTheme.Metric(Text("Rating"), quote.Selection.Rating.ToString(CultureInfo.InvariantCulture)));
        body.Add(NativeTheme.Metric(Text("Quantity"), quote.Selection.Quantity.ToString(CultureInfo.InvariantCulture)));
        body.Add(NativeTheme.Metric(Text("Essence discount (%)"), quote.Selection.EssenceDiscountPercent.ToString(CultureInfo.InvariantCulture)));
        body.Add(NativeTheme.Metric(Text("Price adjustment (%)"), Number(quote.Selection.MarkupPercent)));
        body.Add(NativeTheme.Metric(Text("Black market discount"), quote.Selection.BlackMarketDiscount ? Text("Yes") : Text("No")));
        body.Add(NativeTheme.Metric(Text("Free purchase"), quote.Selection.FreeCost ? Text("Yes") : Text("No")));
        body.Add(NativeTheme.Metric(Text("Cost"), Number(quote.ChargedCost)));
        body.Add(NativeTheme.Metric(Text("Nuyen change"), Number(quote.NuyenDelta)));
        body.Add(NativeTheme.Metric(Text("Installed Essence"), Number(quote.InstalledEssence)));
        // A regular cyberware quote may have no authoritative total. Keep its explicit
        // unavailable indicator when there is no separate current Essence metric.
        if (snapshot.Status == Sr5CareerAugmentationPurchaseStatus.Reviewed || snapshot.Preparation.CurrentEssence is null)
            body.Add(NativeTheme.Metric(Text("Essence before"), Number(quote.PreviousEssence)));
        body.Add(NativeTheme.Metric(Text("Essence after"), Number(quote.NewEssence)));
        body.Add(NativeTheme.Metric(Text("Essence hole after"), quote.NewEssenceHoleRating?.ToString(CultureInfo.InvariantCulture) ?? Text("None")));
        body.Add(NativeTheme.Metric(Text("Essence anti-hole after"), quote.NewEssenceAntiHoleRating?.ToString(CultureInfo.InvariantCulture) ?? Text("None")));
        body.Add(NativeTheme.Title(Text("Effects"), 18));
        foreach (var effect in quote.Effects)
        {
            body.Add(NativeTheme.Body(effect.ImprovementSource == "EssenceLoss"
                ? Text("Runner effect after Essence loss") : Text("Implant effect per instance"), NativeTheme.Muted));
            body.Add(NativeTheme.Body($"{EffectName(effect)}: {Number(effect.Value)}; rating {effect.Rating}; "
                + $"minimum {effect.Minimum}; maximum {effect.Maximum}; augmented {Number(effect.Augmented)}; "
                + $"augmented maximum {effect.AugmentedMaximum}; add to rating {effect.AddToRating}.", NativeTheme.Muted));
            if (!string.IsNullOrWhiteSpace(effect.Condition)) body.Add(NativeTheme.Body($"Condition: {effect.Condition}", NativeTheme.Muted));
            if (!string.IsNullOrWhiteSpace(effect.Target)) body.Add(NativeTheme.Body($"Target: {effect.Target}", NativeTheme.Muted));
            if (!string.IsNullOrWhiteSpace(effect.Exclude)) body.Add(NativeTheme.Body($"Excludes: {effect.Exclude}", NativeTheme.Muted));
            if (!string.IsNullOrWhiteSpace(effect.UniqueName)) body.Add(NativeTheme.Body($"Effect group: {effect.UniqueName}", NativeTheme.Muted));
        }
        if (quote.Effects.Count == 0) body.Add(NativeTheme.Body(Text("No additional effects in this quote."), NativeTheme.Muted));
    }

    private static string EffectName(CharacterAugmentationPurchaseEffect effect)
        => effect.ImprovedName switch { "MAG" => Text("Magic"), "MAGAdept" => Text("Adept Magic"), "RES" => Text("Resonance"),
            "BOD" => Text("Body"), "AGI" => Text("Agility"), "REA" => Text("Reaction"), "STR" => Text("Strength"),
            "CHA" => Text("Charisma"), "INT" => Text("Intuition"), "LOG" => Text("Logic"), "WIL" => Text("Willpower"),
            _ => string.IsNullOrWhiteSpace(effect.ImprovedName) ? effect.Type : $"{effect.ImprovedName} ({effect.Type})" };

    private void AddExclusions(CharacterAugmentationPurchasePreparation preparation, Func<bool> current)
    {
        if (preparation.Exclusions.Count == 0) return;
        bool expanded = false;
        var disclosure = NativeTheme.SecondaryButton(string.Empty);
        disclosure.AutomationId = Id("bioware-purchase-exclusions-toggle");
        var details = new VerticalStackLayout
        {
            Spacing = 8, IsVisible = false, AutomationId = Id("bioware-purchase-exclusions")
        };
        void UpdateDisclosure() => disclosure.Text = $"{(expanded ? "▾" : "▸")} {Text("Unavailable options")} ({preparation.Exclusions.Count.ToString(CultureInfo.InvariantCulture)})";
        UpdateDisclosure();
        disclosure.Clicked += (_, _) =>
        {
            // A detached disclosure must not mutate even its old controls after a new render.
            if (_busy || !current() || !_body.Children.Contains(disclosure)) return;
            expanded = !expanded;
            if (expanded && details.Children.Count == 0)
                foreach (var row in preparation.Exclusions)
                    details.Add(NativeTheme.Body($"{row.Name}: {row.Reason}", NativeTheme.Muted));
            details.IsVisible = expanded;
            UpdateDisclosure();
        };
        _body.Add(disclosure);
        _body.Add(details);
    }

    private Picker Picker(string label, string id, string[] names, int index)
    {
        _body.Add(NativeTheme.FieldLabel(PurchaseText(label)));
        var picker = NativeTheme.WithColors(new Picker { Title = PurchaseText(label), AutomationId = Id(id), ItemsSource = names, SelectedIndex = index,
            BackgroundColor = NativeTheme.Surface, TextColor = NativeTheme.Text }, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty, global::Microsoft.Maui.Controls.Picker.TextColorProperty);
        _body.Add(picker);
        return picker;
    }

    private Entry Input(string label, string id, decimal value)
    {
        _body.Add(NativeTheme.FieldLabel(Text(label)));
        var input = NativeTheme.WithColors(new Entry { Text = Number(value), AutomationId = Id(id), Keyboard = Keyboard.Numeric,
            BackgroundColor = NativeTheme.Surface, TextColor = NativeTheme.Text }, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty, global::Microsoft.Maui.Controls.Entry.TextColorProperty);
        _body.Add(input);
        return input;
    }

    private Switch Toggle(string label, string id, bool value)
    {
        _body.Add(NativeTheme.FieldLabel(Text(label)));
        var toggle = NativeTheme.WithColors(new Switch { IsToggled = value, AutomationId = Id(id), OnColor = NativeTheme.Signal }, global::Microsoft.Maui.Controls.Switch.OnColorProperty);
        _body.Add(toggle);
        return toggle;
    }

    private Button AddAction(string label, string id, Func<Task> action, Func<bool> current, bool enabled = true)
    {
        var button = NativeTheme.PrimaryButton(PurchaseText(label));
        button.AutomationId = Id(id);
        button.IsEnabled = enabled;
        button.Clicked += async (_, _) => { if (!_busy && current() && button.IsEnabled) await action(); };
        _body.Add(button);
        return button;
    }

    private string Id(string value) => _kind == CharacterAugmentationKind.Cyberware
        ? value.Replace("bioware", "cyberware", StringComparison.Ordinal) : value;

    private string PurchaseText(string value) => Text(_kind == CharacterAugmentationKind.Cyberware && value == "Buy bioware"
        ? "Cyberware grades and Adapsin" : _kind == CharacterAugmentationKind.Cyberware
        ? value.Replace("Bioware", "Cyberware", StringComparison.Ordinal)
            .Replace("bioware", "cyberware", StringComparison.Ordinal) : value);

    private static string Number(decimal? value) => value?.ToString(CultureInfo.InvariantCulture) ?? Text("Unavailable");
}
