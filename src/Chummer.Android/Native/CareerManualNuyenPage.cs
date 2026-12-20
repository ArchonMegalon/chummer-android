using System.Globalization;
using Chummer.Application.Owners;
using static Chummer.Android.Native.Sr5CareerFlowStrings;
using Chummer.Contracts.Characters;
using Chummer.Presentation.Overview;

namespace Chummer.Android.Native;

public sealed class CareerManualNuyenPage : NativePageBase
{
    private readonly CareerManualNuyenEditorState _editor;
    private readonly Entry _amount;
    private readonly Label _amountValidation;
    private readonly Entry _percent;
    private readonly Editor _reason;
    private readonly DatePicker _date;
    private readonly TimePicker _time;
    private readonly Switch _refund;
    private readonly Switch _exchange;
    private readonly Switch _forceCareerVisible;
    private readonly Button _gain;
    private readonly Button _spend;
    private readonly Button _options;
    private readonly VerticalStackLayout _optionsBody;
    private readonly ActivityIndicator _progress;
    private readonly Label _saveStatus;
    private readonly OwnerContextStamp? _ownerContext;
    private readonly long _selectionGeneration;
    private readonly VerticalStackLayout _draft;
    private readonly Label _summary;
    private readonly CareerExpenseReview _review;
    private readonly string _reopenMessage = Text("Reopen the runner and check the balance before trying again.");
    private bool _retired;
    private bool _clearingDraft;
    private bool _reviewing;
    private bool _saving;
    private bool _attempted;
    private bool _recorded;

    public CareerManualNuyenPage(
        RunnerSessionCoordinator coordinator,
        CareerManualNuyenEditorState editor) : base(coordinator)
    {
        _editor = editor ?? throw new ArgumentNullException(nameof(editor));
        _ownerContext = coordinator.State.DisplayOwnerContext;
        _selectionGeneration = coordinator.SaveFeedbackContext.Selection;
        Title = Text("Record Nuyen");
        AutomationId = "career-manual-nuyen-page";

        VerticalStackLayout body = new()
        {
            Padding = new Thickness(20, 18, 20, 40),
            Spacing = 14
        };
        body.Add(NativeTheme.Title(Text("Record Nuyen")));
        _draft = new VerticalStackLayout { Spacing = 14 };
        body.Add(_draft);
        _summary = NativeTheme.Body(
            Format("{0} Karma · {1} Nuyen", editor.Nuyen.AvailableKarma, editor.Nuyen.AvailableNuyen),
            NativeTheme.Muted);
        _summary.AutomationId = "career-manual-nuyen-summary";
        _draft.Add(NativeTheme.Card(_summary));

        _draft.Add(NativeTheme.FieldLabel(Text("Amount")));
        _amount = NativeTheme.WithColors(new Entry
        {
            Text = "1",
            Keyboard = Keyboard.Numeric,
            AutomationId = "career-manual-nuyen-amount",
            BackgroundColor = NativeTheme.Surface,
            TextColor = NativeTheme.Text
        }, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty, global::Microsoft.Maui.Controls.Entry.TextColorProperty);
        _amount.TextChanged += (_, _) => RefreshEnabledState();
        // Preserve the full input for validation; clipping can change a transaction.
        _draft.Add(_amount);
        _amountValidation = NativeTheme.Body(
            Format("Enter a whole amount from {0} to {1}.",
                CharacterCareerManualNuyenRules.MinimumAmount, CharacterCareerManualNuyenRules.MaximumAmount),
            NativeTheme.Danger);
        _amountValidation.AutomationId = "career-manual-nuyen-amount-validation";
        _amountValidation.IsVisible = false;
        _draft.Add(_amountValidation);

        _draft.Add(NativeTheme.FieldLabel(Text("Reason")));
        _reason = NativeTheme.TextArea(
            "career-manual-nuyen-reason",
            Text("Expense"),
            Text("Reason"));
        _reason.MaxLength = CharacterCareerManualNuyenRules.MaximumReasonLength;
        _draft.Add(_reason);

        _optionsBody = new VerticalStackLayout { Spacing = 10, IsVisible = false,
            AutomationId = "career-manual-nuyen-options" };
        _optionsBody.Add(NativeTheme.FieldLabel(Text("Percent")));
        _percent = NativeTheme.WithColors(new Entry
        {
            Text = "100",
            Keyboard = Keyboard.Numeric,
            AutomationId = "career-manual-nuyen-percent",
            BackgroundColor = NativeTheme.Surface,
            TextColor = NativeTheme.Text
        }, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty, global::Microsoft.Maui.Controls.Entry.TextColorProperty);
        _percent.TextChanged += (_, _) => RefreshEnabledState();
        _optionsBody.Add(_percent);

        _optionsBody.Add(NativeTheme.FieldLabel(Text("Date")));
        _date = NativeTheme.WithColors(new DatePicker
        {
            AutomationId = "career-manual-nuyen-date",
            Date = DateTime.Today,
            MinimumDate = new DateTime(1753, 1, 1),
            MaximumDate = new DateTime(9998, 12, 31),
            BackgroundColor = NativeTheme.Surface,
            TextColor = NativeTheme.Text
        }, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty, global::Microsoft.Maui.Controls.DatePicker.TextColorProperty);
        _optionsBody.Add(_date);
        _time = NativeTheme.WithColors(new TimePicker
        {
            AutomationId = "career-manual-nuyen-time",
            Time = DateTime.Now.TimeOfDay,
            BackgroundColor = NativeTheme.Surface,
            TextColor = NativeTheme.Text
        }, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty, global::Microsoft.Maui.Controls.TimePicker.TextColorProperty);
        _optionsBody.Add(_time);

        _refund = ToggleRow(_optionsBody, Text("Refund"), "career-manual-nuyen-refund");
        _exchange = ToggleRow(_optionsBody, Text("Karma/Nuyen exchange"), "career-manual-nuyen-exchange");
        _forceCareerVisible = ToggleRow(
            _optionsBody,
            Text("Force Career visibility"),
            "career-manual-nuyen-force-career-visible");
        _exchange.Toggled += (_, args) =>
        {
            if (_clearingDraft || _reviewing || _attempted || !MatchesRunner()) return;
            if (args.Value
                && editor.Nuyen.NuyenPerKarmaWorkingForPeople == decimal.Truncate(
                    editor.Nuyen.NuyenPerKarmaWorkingForPeople)
                && editor.Nuyen.NuyenPerKarmaWorkingForPeople is >= CharacterCareerManualNuyenRules.MinimumAmount
                    and <= CharacterCareerManualNuyenRules.MaximumAmount)
            {
                _amount.Text = decimal.ToInt32(editor.Nuyen.NuyenPerKarmaWorkingForPeople)
                    .ToString(CultureInfo.InvariantCulture);
            }
            if (!args.Value)
            {
                _forceCareerVisible.IsToggled = false;
            }
            RefreshEnabledState();
        };
        _optionsBody.Add(NativeTheme.Body(
            Format("Exchange uses multiples of {0} Nuyen. Working for the Man uses {1} Nuyen per Karma.", editor.Nuyen.NuyenPerKarmaWorkingForPeople, editor.Nuyen.NuyenPerKarmaWorkingForMan),
            NativeTheme.Muted));

        _gain = NativeTheme.PrimaryButton(Text("Record Nuyen gained"));
        _gain.AutomationId = "career-manual-nuyen-gain";
        _gain.Clicked += async (_, _) => await RunAsync(() => ApplyAsync(CharacterCareerManualNuyenAction.Gain));
        _draft.Add(_gain);
        _spend = NativeTheme.SecondaryButton(Text("Record Nuyen spent"));
        _spend.AutomationId = "career-manual-nuyen-spend";
        _spend.Clicked += async (_, _) => await RunAsync(() => ApplyAsync(CharacterCareerManualNuyenAction.Spend));
        _draft.Add(_spend);

        _progress = NativeTheme.WithColors(new ActivityIndicator
        {
            AutomationId = "career-manual-nuyen-save-progress",
            IsVisible = false, IsRunning = false, Color = NativeTheme.Signal
        }, global::Microsoft.Maui.Controls.ActivityIndicator.ColorProperty);
        _saveStatus = NativeTheme.Body(Text("Saving entry…"), NativeTheme.Muted);
        _saveStatus.AutomationId = "career-manual-nuyen-save-status";
        _saveStatus.IsVisible = false;
        _options = NativeTheme.ReadingButton(Text("More options"));
        _options.AutomationId = "career-manual-nuyen-options-toggle";
        _options.Clicked += (_, _) =>
        {
            if (_attempted || _reviewing || IsPageActionRunning || !MatchesRunner()) return;
            _optionsBody.IsVisible = !_optionsBody.IsVisible;
            _options.Text = Text(_optionsBody.IsVisible ? "Fewer options" : "More options");
        };
        _draft.Add(_options);
        _draft.Add(_optionsBody);

        _review = new CareerExpenseReview("career-manual-nuyen");
        body.Add(_review);
        body.Add(_progress);
        body.Add(_saveStatus);

        Content = new ScrollView { Content = body };
        _reason.TextChanged += (_, _) => RefreshEnabledState();
        RefreshEnabledState();
    }

    protected override void Refresh() => RefreshEnabledState();
    protected override void OnPageActionAvailabilityChanged() => RefreshEnabledState();

    protected override void OnAppearing()
    {
        RefreshEnabledState();
        Coordinator.Changed -= OnDraftContextChanged;
        Coordinator.Changed += OnDraftContextChanged;
        base.OnAppearing();
    }

    protected override void OnDisappearing()
    {
        Coordinator.Changed -= OnDraftContextChanged;
        RetireDraft();
        base.OnDisappearing();
    }

    private void OnDraftContextChanged(object? sender, EventArgs args)
    {
        // The base page defers refresh while the review/save action gate is held.
        long appearance = CaptureAppearanceGeneration();
        if (MatchesRunner() || IsOwnSave()) return;
        // Do not lose a real invalidation if a later notification restores the old selection.
        void ClearStaleDraft()
        {
            if (IsCurrentAppearanceGeneration(appearance)) RetireDraft();
        }
        if (Dispatcher.IsDispatchRequired) Dispatcher.Dispatch(ClearStaleDraft);
        else ClearStaleDraft();
    }

    private void RetireDraft()
    {
        _retired = true;
        _review.Dismiss();
        _clearingDraft = true;
        try
        {
            _draft.IsVisible = _draft.IsEnabled = false;
            _summary.Text = string.Empty;
            _amount.Text = _reason.Text = string.Empty;
            _percent.Text = string.Empty;
            _date.Date = null;
            _time.Time = null;
            _refund.IsToggled = _exchange.IsToggled = _forceCareerVisible.IsToggled = false;
            _amount.IsEnabled = _reason.IsEnabled = false;
            _percent.IsEnabled = false;
            _date.IsEnabled = _time.IsEnabled = false;
            _refund.IsEnabled = _exchange.IsEnabled = _forceCareerVisible.IsEnabled = false;
            _amountValidation.Text = string.Empty;
            _amountValidation.IsVisible = false;
            _optionsBody.IsVisible = false;
            _options.IsEnabled = _gain.IsEnabled = _spend.IsEnabled = false;
            _progress.IsRunning = _progress.IsVisible = false;
            _saveStatus.Text = _recorded && IsSameRunnerContext() && _editor.ContentRevision < long.MaxValue
                && Coordinator.State.ContentRevision == _editor.ContentRevision + 1
                ? Text("Entry saved. Return to Career to continue.") : _reopenMessage;
            _saveStatus.IsVisible = true;
        }
        finally { _clearingDraft = false; }
    }

    private static Switch ToggleRow(VerticalStackLayout body, string label, string automationId)
    {
        Switch toggle = NativeTheme.WithColors(new Switch()
        {
            AutomationId = automationId,
            OnColor = NativeTheme.Signal
        }, global::Microsoft.Maui.Controls.Switch.OnColorProperty);
        Grid row = new()
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto)
            }
        };
        row.Add(NativeTheme.FieldLabel(label), 0, 0);
        row.Add(toggle, 1, 0);
        body.Add(NativeTheme.Card(row));
        return toggle;
    }

    private bool IsSameRunnerContext()
        => Coordinator.SaveFeedbackContext.Selection == _selectionGeneration
           && Coordinator.IsCareerNavigationOwnerCurrent(_ownerContext)
           && Coordinator.State.WorkspaceId == _editor.WorkspaceId;

    private bool MatchesRunnerIdentity() => !_retired && IsSameRunnerContext();

    private bool MatchesRunner()
        => MatchesRunnerIdentity() && Coordinator.State.ContentRevision == _editor.ContentRevision;

    private bool CanReturn(long appearance)
        => IsCurrentAppearanceGeneration(appearance) && MatchesRunnerIdentity()
           && Navigation.ModalStack.Count == 0
           && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this);

    private bool IsOwnSave()
        => (_saving || _recorded) && MatchesRunnerIdentity() && _editor.ContentRevision < long.MaxValue
           && Coordinator.State.ContentRevision == _editor.ContentRevision + 1;

    private void RefreshEnabledState()
    {
        if (_clearingDraft) return;
        bool matches = MatchesRunner();
        // A successful submission advances one revision; only its own context may retain progress.
        if (!matches && !IsOwnSave())
        {
            RetireDraft();
            return;
        }
        bool revisionMatches = !_attempted && matches && !IsPageActionRunning && !_reviewing;
        _draft.IsVisible = !_review.IsPending;
        _amountValidation.IsVisible = revisionMatches && !TryReadAmount(out _);
        bool inputsValid = TryReadInputs(out int amount, out decimal percent);
        bool gainValid = inputsValid
            && CharacterCareerManualNuyenRules.TryQuote(
                _editor.Nuyen,
                CharacterCareerManualNuyenAction.Gain,
                amount,
                percent,
                _exchange.IsToggled,
                out _);
        bool spendValid = inputsValid
            && CharacterCareerManualNuyenRules.TryQuote(
                _editor.Nuyen,
                CharacterCareerManualNuyenAction.Spend,
                amount,
                percent,
                _exchange.IsToggled,
                out _);

        _options.IsEnabled = revisionMatches;
        _progress.IsVisible = _saving;
        _progress.IsRunning = _saving;
        _saveStatus.IsVisible = _attempted;
        _saveStatus.Text = _saving ? Text("Saving entry…")
            : _recorded ? Text("Entry saved. Return to Career to continue.") : _reopenMessage;
        _amount.IsEnabled = revisionMatches;
        _percent.IsEnabled = revisionMatches && !_exchange.IsToggled;
        _reason.IsEnabled = revisionMatches;
        _date.IsEnabled = revisionMatches;
        _time.IsEnabled = revisionMatches;
        _refund.IsEnabled = revisionMatches;
        _exchange.IsEnabled = revisionMatches;
        _forceCareerVisible.IsEnabled = revisionMatches && _exchange.IsToggled;
        _gain.Text = Text(_saving ? "Saving entry…" : "Record Nuyen gained");
        _spend.Text = Text(_saving ? "Saving entry…" : "Record Nuyen spent");
        _gain.IsEnabled = revisionMatches && gainValid;
        _spend.IsEnabled = revisionMatches && spendValid;
    }

    private bool TryReadAmount(out int amount)
        => int.TryParse(
            _amount.Text,
            NumberStyles.None,
            CultureInfo.InvariantCulture,
            out amount)
            && amount is >= CharacterCareerManualNuyenRules.MinimumAmount
                and <= CharacterCareerManualNuyenRules.MaximumAmount;

    private bool TryReadInputs(out int amount, out decimal percent)
    {
        bool amountValid = TryReadAmount(out amount);
        bool percentValid = Sr5PlayDecimalInput.TryParse(
            _percent.Text, out percent, CharacterCareerManualNuyenRules.MaximumPercentDecimalPlaces)
            && percent is >= CharacterCareerManualNuyenRules.MinimumPercent
                and <= CharacterCareerManualNuyenRules.MaximumPercent;
        return amountValid && percentValid;
    }

    private async Task ApplyAsync(CharacterCareerManualNuyenAction action)
    {
        RefreshEnabledState();
        if (_attempted || _reviewing || !MatchesRunner()) return;
        long appearance = CaptureAppearanceGeneration();
        if (!CanReturn(appearance)) return;
        if (!TryReadInputs(out int amount, out decimal percent)
            || !CharacterCareerManualNuyenRules.TryQuote(
                _editor.Nuyen,
                action,
                amount,
                percent,
                _exchange.IsToggled,
                out CharacterCareerManualNuyenQuote? quote))
        {
            await DisplayAlertAsync(
                Text("Invalid Nuyen entry"),
                Text(action == CharacterCareerManualNuyenAction.Spend
                    ? "The amount, percentage, exchange multiple, or available Nuyen does not permit this spend."
                    : "The amount, percentage, or exchange multiple does not permit this gain."),
                Text("OK"));
            return;
        }

        DateTime localDate = (_date.Date ?? DateTime.Today).Date.Add(_time.Time ?? TimeSpan.Zero);
        string reason = _reason.Text ?? string.Empty;
        if (_exchange.IsToggled && string.IsNullOrWhiteSpace(reason))
        {
            reason = action == CharacterCareerManualNuyenAction.Gain
                ? "Working for the Man"
                : "Working for the People";
        }
        var request = new CareerManualNuyenEditRequest(
            _editor.WorkspaceId,
            _editor.ContentRevision,
            _editor.Nuyen,
            action,
            amount,
            percent,
            reason,
            localDate,
            _refund.IsToggled,
            _exchange.IsToggled,
            _forceCareerVisible.IsToggled);
        bool confirmed;
        _reviewing = true;
        try
        {
            Task<bool> pending = _review.ShowAsync(
                CareerExpenseReviewText.NewEntry(quote!.KarmaExpenseAmount, quote.UpdatedKarma,
                    quote.NuyenExpenseAmount, quote.UpdatedNuyen, request.Reason, localDate),
                () => !_attempted && MatchesRunner() && CanReturn(appearance), RetireDraft);
            RefreshEnabledState();
            confirmed = await pending;
        }
        finally { _reviewing = false; }
        RefreshEnabledState();
        if (!confirmed || !CanReturn(appearance) || !MatchesRunner()) return;
        _attempted = true;
        _saving = true;
        RefreshEnabledState();
        try
        {
            // Keep the original request immutable while the action is pending.
            // The existing coordinator/presenter retains owner and save admission.
            await Coordinator.ApplyCareerManualNuyenEditAsync(request);
            _recorded = MatchesRunnerIdentity() && Coordinator.State.Error is null && !Coordinator.State.IsBusy
                && Coordinator.State.ConflictState is null && !Coordinator.State.IsDirty
                && Coordinator.State.WorkspaceId == _editor.WorkspaceId
                && _editor.ContentRevision < long.MaxValue
                && Coordinator.State.ContentRevision == _editor.ContentRevision + 1
                && Coordinator.State.SavedRevision == Coordinator.State.ContentRevision;
            if (_recorded && CanReturn(appearance)) await Navigation.PopAsync();
        }
        finally
        {
            _saving = false;
            RefreshEnabledState();
        }
    }
}
