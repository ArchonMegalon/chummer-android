using System.Globalization;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Presentation.Overview;

namespace Chummer.Android.Native;

public sealed class CyberwareCommercePage : NativePageBase
{
    private readonly CyberwareCommerceEditorState _state;
    private readonly OwnerContextStamp? _ownerContext;
    private readonly long _activationGeneration;
    private readonly CharacterCyberwareCommerceSnapshot? _snapshot;
    private readonly Picker _grade;
    private readonly Entry _rating;
    private readonly Entry _refundPercentage;
    private readonly Switch _freeCost;
    private readonly Button _upgrade;
    private readonly Button _sell;
    private long _editGeneration;
    private bool _attempted;

    public CyberwareCommercePage(
        RunnerSessionCoordinator coordinator,
        CyberwareCommerceEditorState state) : base(coordinator)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.CyberwareId == Guid.Empty)
        {
            throw new ArgumentException("Cyberware commerce requires a stable Cyberware identity.", nameof(state));
        }

        _state = state;
        _ownerContext = coordinator.State.DisplayOwnerContext;
        _activationGeneration = coordinator.CaptureAfterRunRewardBinding(Guid.Empty).ActivationGeneration;
        _snapshot = state.Semantics.Snapshot;
        string token = state.CyberwareId.ToString("N");
        Title = PhoneStrings.Get("EditorUXCyberwareCommerceTitle", "Upgrade or sell cyberware");
        AutomationId = $"cyberware-commerce-page-{token}";

        VerticalStackLayout body = new()
        {
            Padding = new Thickness(20, 18, 20, 40),
            Spacing = 14
        };
        body.Add(NativeTheme.Eyebrow(PhoneStrings.Get("EditorUXCareerCyberware", "Career cyberware")));
        body.Add(NativeTheme.Title(string.IsNullOrWhiteSpace(state.CyberwareName)
            ? PhoneStrings.Get("EditorUXCyberwareCommerceTitle", "Upgrade or sell cyberware")
            : state.CyberwareName));
        body.Add(NativeTheme.Body(
            PhoneStrings.Get("EditorUXCyberwareQuoteHelp", "Review the price and Essence Hole change before confirming an upgrade or sale."),
            NativeTheme.Muted));

        CharacterCyberwareGradeOption[] grades = _snapshot?.GradeOptions.ToArray() ?? [];
        _grade = NativeTheme.WithColors(new Picker
        {
            Title = PhoneStrings.Get("EditorUXCyberwareGrade", "Grade"),
            AutomationId = $"cyberware-commerce-grade-{token}",
            ItemsSource = grades.Select(option => option.Name).ToArray(),
            BackgroundColor = NativeTheme.Surface,
            TextColor = NativeTheme.Text
        }, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty, global::Microsoft.Maui.Controls.Picker.TextColorProperty);
        _grade.SelectedIndex = _snapshot is null
            ? -1
            : Array.FindIndex(grades, option => string.Equals(
                option.Id,
                _snapshot.CurrentGradeId,
                StringComparison.OrdinalIgnoreCase));
        body.Add(NativeTheme.FieldLabel(PhoneStrings.Get("EditorUXUpgradeGrade", "New grade")));
        body.Add(_grade);

        _rating = NativeTheme.WithColors(new Entry
        {
            Text = (_snapshot?.CurrentRating ?? 0).ToString(CultureInfo.InvariantCulture),
            Keyboard = Keyboard.Numeric,
            AutomationId = $"cyberware-commerce-rating-{token}",
            BackgroundColor = NativeTheme.Surface,
            TextColor = NativeTheme.Text
        }, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty, global::Microsoft.Maui.Controls.Entry.TextColorProperty);
        body.Add(NativeTheme.FieldLabel(PhoneStrings.Get("EditorUXUpgradeRating", "New rating")));
        body.Add(_rating);

        _refundPercentage = NativeTheme.WithColors(new Entry
        {
            Text = CharacterCyberwareCommerceRules.DefaultRefundPercentage.ToString("0.00", CultureInfo.CurrentCulture),
            Keyboard = Keyboard.Numeric,
            AutomationId = $"cyberware-commerce-refund-percent-{token}",
            BackgroundColor = NativeTheme.Surface,
            TextColor = NativeTheme.Text
        }, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty, global::Microsoft.Maui.Controls.Entry.TextColorProperty);
        body.Add(NativeTheme.FieldLabel(PhoneStrings.Get("EditorUXRefundPercent", "Refund / sale percentage (0.00–9999.99)")));
        body.Add(_refundPercentage);

        _freeCost = NativeTheme.WithColors(new Switch
        {
            IsToggled = false,
            AutomationId = $"cyberware-commerce-free-cost-{token}",
            OnColor = NativeTheme.Signal
        }, global::Microsoft.Maui.Controls.Switch.OnColorProperty);
        Grid freeCostRow = new()
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto)
            }
        };
        freeCostRow.Add(NativeTheme.FieldLabel(PhoneStrings.Get("EditorUXFreeUpgrade", "Free upgrade")), 0, 0);
        freeCostRow.Add(_freeCost, 1, 0);
        body.Add(NativeTheme.Card(freeCostRow));

        AddAvailability(body, "Upgrade", state.Semantics.UpgradeExact, state.Semantics.UpgradeBlockReason, token);
        AddAvailability(body, "Sell", state.Semantics.SellExact, state.Semantics.SellBlockReason, token);

        _upgrade = NativeTheme.PrimaryButton(PhoneStrings.Get("EditorUXUpgradeCyberware", "Upgrade cyberware"));
        _upgrade.AutomationId = $"cyberware-commerce-upgrade-{token}";
        _upgrade.Clicked += async (_, _) => await RunAsync(UpgradeAsync);
        body.Add(_upgrade);

        _sell = NativeTheme.PrimaryButton(PhoneStrings.Get("EditorUXSellCyberware", "Sell cyberware"));
        NativeTheme.BindColor(_sell, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty, NativeTheme.Danger);
        _sell.AutomationId = $"cyberware-commerce-sell-{token}";
        _sell.Clicked += async (_, _) => await RunAsync(SellAsync);
        body.Add(_sell);
        _grade.SelectedIndexChanged += (_, _) => _editGeneration++;
        _rating.TextChanged += (_, _) => _editGeneration++;
        _refundPercentage.TextChanged += (_, _) => _editGeneration++;
        _freeCost.Toggled += (_, _) => _editGeneration++;
        Content = new ScrollView { Content = body };
        RefreshEnabledState();
    }

    protected override void Refresh() => RefreshEnabledState();
    protected override void OnPageActionAvailabilityChanged() => RefreshEnabledState();

    private bool MatchesRunner()
        => Coordinator.IsCareerNavigationOwnerCurrent(_ownerContext)
           && Coordinator.State.WorkspaceId == _state.WorkspaceId
           && Coordinator.CaptureAfterRunRewardBinding(Guid.Empty).ActivationGeneration == _activationGeneration;

    private bool CurrentPage(long appearance)
        => IsCurrentAppearanceGeneration(appearance) && MatchesRunner()
           && Navigation.ModalStack.Count == 0
           && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this);

    private bool CanReview(long appearance)
        => !_attempted && CurrentPage(appearance)
           && Coordinator.State.ContentRevision == _state.ContentRevision;

    private bool CanDismiss(long appearance)
    {
        var saved = Coordinator.State;
        return CurrentPage(appearance) && saved.Error is null && !saved.IsDirty
            && _state.ContentRevision < long.MaxValue && saved.ContentRevision == _state.ContentRevision + 1
            && saved.SavedRevision == saved.ContentRevision;
    }

    private void RefreshEnabledState()
    {
        // Navigation can run Refresh before this page becomes the stack's top.
        // The action itself must also own the current appearance and top page.
        bool revisionMatches = !_attempted && MatchesRunner() && !IsPageActionRunning
            && Coordinator.State.ContentRevision == _state.ContentRevision;
        _grade.IsEnabled = revisionMatches && _state.Semantics.UpgradeExact;
        _rating.IsEnabled = revisionMatches && _state.Semantics.UpgradeExact;
        _refundPercentage.IsEnabled = revisionMatches
            && (_state.Semantics.UpgradeExact || _state.Semantics.SellExact);
        _freeCost.IsEnabled = revisionMatches && _state.Semantics.UpgradeExact;
        _upgrade.IsEnabled = revisionMatches && _state.Semantics.UpgradeExact;
        _sell.IsEnabled = revisionMatches && _state.Semantics.SellExact;
    }

    private async Task UpgradeAsync()
    {
        long appearance = CaptureAppearanceGeneration();
        if (!CanReview(appearance)) return;
        long editGeneration = _editGeneration;
        bool freeCost = _freeCost.IsToggled;
        if (_snapshot is null
            || _grade.SelectedIndex < 0
            || _grade.SelectedIndex >= _snapshot.GradeOptions.Count
            || !int.TryParse(_rating.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int rating)
            || !TryReadPercentage(_refundPercentage.Text, out decimal percentage))
        {
            await DisplayAlertAsync(PhoneStrings.Get("EditorUXInvalidCyberwareUpgrade", "Check upgrade details"), PhoneStrings.Get("EditorUXCyberwareUpgradeInput", "Choose a grade and enter a valid rating and refund percentage."), PhoneStrings.Get("EditorUXOK", "OK"));
            return;
        }

        CharacterCyberwareGradeOption grade = _snapshot.GradeOptions[_grade.SelectedIndex];
        CharacterCyberwareCommerceQuote quote = CharacterCyberwareCommerceRules.QuoteUpgrade(
            _state.Semantics,
            grade.Id,
            rating,
            percentage,
            freeCost);
        if (!quote.Exact)
        {
            await DisplayAlertAsync(PhoneStrings.Get("EditorUXCyberwareUpgradeUnavailable", "Upgrade unavailable"), quote.BlockReason, PhoneStrings.Get("EditorUXOK", "OK"));
            return;
        }

        bool confirmed = await DisplayAlertAsync(
            PhoneStrings.Get("EditorUXConfirmCyberwareUpgrade", "Upgrade cyberware?"),
            PhoneStrings.Format("EditorUXCyberwareUpgradeQuote", "Grade: {0}. Rating: {1}. Nuyen change: {2}. Essence Hole change: {3}. Continue?", quote.GradeName, quote.Rating.ToString(CultureInfo.InvariantCulture), quote.NuyenDelta.ToString(CultureInfo.InvariantCulture), quote.EssenceDelta.ToString(CultureInfo.InvariantCulture)),
            PhoneStrings.Get("EditorUXUpgrade", "Upgrade"),
            PhoneStrings.Get("EditorUXCancel", "Cancel"));
        if (!confirmed || !CanReview(appearance) || editGeneration != _editGeneration)
        {
            return;
        }

        _attempted = true;
        await Coordinator.ApplyCyberwareCommerceEditAsync(new CyberwareCommerceRequest(
            _state.WorkspaceId,
            _state.ContentRevision,
            _state.CyberwareId,
            CharacterCyberwareCommerceAction.Upgrade,
            grade.Id,
            rating,
            percentage,
            freeCost,
            Confirmed: true,
            QuoteDigest: quote.QuoteDigest));
        if (CanDismiss(appearance))
        {
            await Navigation.PopAsync();
        }
    }

    private async Task SellAsync()
    {
        long appearance = CaptureAppearanceGeneration();
        if (!CanReview(appearance)) return;
        long editGeneration = _editGeneration;
        if (_snapshot is null || !TryReadPercentage(_refundPercentage.Text, out decimal percentage))
        {
            await DisplayAlertAsync(PhoneStrings.Get("EditorUXInvalidCyberwareSale", "Check sale percentage"), PhoneStrings.Get("EditorUXCyberwareSaleInput", "Enter a valid sale percentage (0.00–9999.99)."), PhoneStrings.Get("EditorUXOK", "OK"));
            return;
        }

        CharacterCyberwareCommerceQuote quote = CharacterCyberwareCommerceRules.QuoteSale(
            _state.Semantics,
            percentage);
        if (!quote.Exact)
        {
            await DisplayAlertAsync(PhoneStrings.Get("EditorUXCyberwareSaleUnavailable", "Sale unavailable"), quote.BlockReason, PhoneStrings.Get("EditorUXOK", "OK"));
            return;
        }

        bool confirmed = await DisplayAlertAsync(
            PhoneStrings.Get("EditorUXConfirmCyberwareSale", "Sell cyberware?"),
            PhoneStrings.Format("EditorUXCyberwareSaleQuote", "Permanently remove this cyberware and receive {0} Nuyen?", quote.NuyenDelta.ToString(CultureInfo.InvariantCulture)),
            PhoneStrings.Get("EditorUXSell", "Sell"),
            PhoneStrings.Get("EditorUXCancel", "Cancel"));
        if (!confirmed || !CanReview(appearance) || editGeneration != _editGeneration)
        {
            return;
        }

        _attempted = true;
        await Coordinator.ApplyCyberwareCommerceEditAsync(new CyberwareCommerceRequest(
            _state.WorkspaceId,
            _state.ContentRevision,
            _state.CyberwareId,
            CharacterCyberwareCommerceAction.Sell,
            GradeId: string.Empty,
            Rating: _snapshot.CurrentRating,
            RefundPercentage: percentage,
            FreeCost: false,
            Confirmed: true,
            QuoteDigest: quote.QuoteDigest));
        if (CanDismiss(appearance))
        {
            await Navigation.PopAsync();
        }
    }

    internal static bool TryReadPercentage(string? text, out decimal percentage)
        => Sr5PlayDecimalInput.TryParse(text, out percentage, CharacterCyberwareCommerceRules.RefundPercentageDecimalPlaces)
            && CharacterCyberwareCommerceRules.TryNormalizeRefundPercentage(percentage, out _);

    private static void AddAvailability(
        VerticalStackLayout body,
        string action,
        bool exact,
        string reason,
        string token)
    {
        Label status = NativeTheme.Body(
            exact
                ? PhoneStrings.Format("EditorUXCommerceQuoteAvailable", "{0}: quote available.", action == "Upgrade" ? PhoneStrings.Get("EditorUXUpgrade", "Upgrade") : PhoneStrings.Get("EditorUXSell", "Sell"))
                : $"{(action == "Upgrade" ? PhoneStrings.Get("EditorUXUpgrade", "Upgrade") : PhoneStrings.Get("EditorUXSell", "Sell"))}: {reason}",
            exact ? NativeTheme.Muted : NativeTheme.Danger);
        status.AutomationId = $"cyberware-commerce-{action.ToLowerInvariant()}-status-{token}";
        body.Add(status);
    }
}
