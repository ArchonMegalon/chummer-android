using System.Globalization;
using Chummer.Application.Owners;
using static Chummer.Android.Native.Sr5CareerFlowStrings;
using Chummer.Contracts.Characters;
using Chummer.Presentation.Overview;

namespace Chummer.Android.Native;

public sealed class CareerManualKarmaPage : NativePageBase
{
    private readonly CareerManualKarmaEditorState _editor;
    private readonly Entry _amount;
    private readonly Label _amountValidation;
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

    public CareerManualKarmaPage(
        RunnerSessionCoordinator coordinator,
        CareerManualKarmaEditorState editor) : base(coordinator)
    {
        _editor = editor ?? throw new ArgumentNullException(nameof(editor));
        _ownerContext = coordinator.State.DisplayOwnerContext;
        _selectionGeneration = coordinator.SaveFeedbackContext.Selection;
        Title = Text("Record Karma");
        AutomationId = "career-manual-karma-page";

        VerticalStackLayout body = new()
        {
            Padding = new Thickness(20, 18, 20, 40),
            Spacing = 14
        };
        body.Add(NativeTheme.Title(Text("Record Karma")));
        _draft = new VerticalStackLayout { Spacing = 14 };
        body.Add(_draft);
        _summary = NativeTheme.Body(
            Format("{0} Karma · {1} Nuyen", editor.Karma.AvailableKarma, editor.Karma.AvailableNuyen),
            NativeTheme.Muted);
        _summary.AutomationId = "career-manual-karma-summary";
        _draft.Add(NativeTheme.Card(_summary));

        _amount = NativeTheme.TextField("career-manual-karma-amount", "1");
        _amount.Keyboard = Keyboard.Numeric;
        // Preserve the full input for validation; clipping can change a transaction.
        _amount.TextChanged += (_, _) => RefreshEnabledState();
        AddLabeledField(_draft, Text("Amount"), _amount);
        _amountValidation = NativeTheme.Body(string.Empty, NativeTheme.Danger);
        _amountValidation.AutomationId = "career-manual-karma-amount-validation";
        _amountValidation.IsVisible = false;
        _draft.Add(_amountValidation);

        _draft.Add(NativeTheme.FieldLabel(Text("Reason")));
        _reason = NativeTheme.TextArea(
            "career-manual-karma-reason",
            Text("Expense"),
            Text("Reason"));
        _reason.MaxLength = CharacterCareerManualKarmaRules.MaximumReasonLength;
        _draft.Add(_reason);

        _optionsBody = new VerticalStackLayout { Spacing = 10, IsVisible = false,
            AutomationId = "career-manual-karma-options" };
        _date = NativeTheme.WithColors(new DatePicker
        {
            AutomationId = "career-manual-karma-date",
            Date = DateTime.Today,
            MinimumDate = new DateTime(1753, 1, 1),
            MaximumDate = new DateTime(9998, 12, 31),
            BackgroundColor = NativeTheme.Surface,
            TextColor = NativeTheme.Text
        }, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty, global::Microsoft.Maui.Controls.DatePicker.TextColorProperty);
        AddLabeledField(_optionsBody, Text("Date"), _date);
        _time = NativeTheme.WithColors(new TimePicker
        {
            AutomationId = "career-manual-karma-time",
            Time = DateTime.Now.TimeOfDay,
            BackgroundColor = NativeTheme.Surface,
            TextColor = NativeTheme.Text
        }, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty, global::Microsoft.Maui.Controls.TimePicker.TextColorProperty);
        AddLabeledField(_optionsBody, Text("Local time"), _time);

        _refund = ToggleRow(_optionsBody, Text("Refund"), "career-manual-karma-refund");
        _exchange = ToggleRow(_optionsBody, Text("Karma/Nuyen exchange"), "career-manual-karma-exchange");
        _forceCareerVisible = ToggleRow(
            _optionsBody,
            Text("Force Career visibility"),
            "career-manual-karma-force-career-visible");
        _exchange.Toggled += (_, args) =>
        {
            if (_clearingDraft || _reviewing || _attempted || !MatchesRunner()) return;
            if (!args.Value)
            {
                _forceCareerVisible.IsToggled = false;
            }
            RefreshEnabledState();
        };
        _optionsBody.Add(NativeTheme.Body(
            Format("Working for the People records {0} Nuyen in the expense and changes the balance by {1}. Working for the Man uses {1} for both.", editor.Karma.NuyenPerKarmaWorkingForPeople, editor.Karma.NuyenPerKarmaWorkingForMan),
            NativeTheme.Muted));

        _gain = NativeTheme.PrimaryButton(Text("Record Karma gained"));
        _gain.AutomationId = "career-manual-karma-gain";
        _gain.Clicked += async (_, _) => await RunAsync(() => ApplyAsync(CharacterCareerManualKarmaAction.Gain));
        _draft.Add(_gain);
        _spend = NativeTheme.SecondaryButton(Text("Record Karma spent"));
        _spend.AutomationId = "career-manual-karma-spend";
        _spend.Clicked += async (_, _) => await RunAsync(() => ApplyAsync(CharacterCareerManualKarmaAction.Spend));
        _draft.Add(_spend);

        _progress = NativeTheme.WithColors(new ActivityIndicator
        {
            AutomationId = "career-manual-karma-save-progress",
            IsVisible = false, IsRunning = false, Color = NativeTheme.Signal
        }, global::Microsoft.Maui.Controls.ActivityIndicator.ColorProperty);
        _saveStatus = NativeTheme.Body(Text("Saving entry…"), NativeTheme.Muted);
        _saveStatus.AutomationId = "career-manual-karma-save-status";
        _saveStatus.IsVisible = false;
        _options = NativeTheme.ReadingButton(Text("More options"));
        _options.AutomationId = "career-manual-karma-options-toggle";
        _options.Clicked += (_, _) =>
        {
            if (_attempted || _reviewing || IsPageActionRunning || !MatchesRunner()) return;
            _optionsBody.IsVisible = !_optionsBody.IsVisible;
            _options.Text = Text(_optionsBody.IsVisible ? "Fewer options" : "More options");
        };
        _draft.Add(_options);
        _draft.Add(_optionsBody);

        _review = new CareerExpenseReview("career-manual-karma");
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
            _date.Date = null;
            _time.Time = null;
            _refund.IsToggled = _exchange.IsToggled = _forceCareerVisible.IsToggled = false;
            _amount.IsEnabled = _reason.IsEnabled = false;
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

    private static Label BindFieldLabel(string text, View control)
    {
        Label label = NativeTheme.FieldLabel(text);
        // Keep the native editor value, picker role and switch state intact.
        // The visual label names the control without a second focus stop.
        AutomationProperties.SetLabeledBy(control, label);
        AutomationProperties.SetIsInAccessibleTree(label, false);
        control.MinimumHeightRequest = Math.Max(48, control.MinimumHeightRequest);
        control.MinimumWidthRequest = Math.Max(48, control.MinimumWidthRequest);
        return label;
    }

    private static void AddLabeledField(VerticalStackLayout body, string text, View control)
    {
        body.Add(BindFieldLabel(text, control));
        body.Add(control);
    }

    private Switch ToggleRow(VerticalStackLayout body, string label, string automationId)
    {
        Switch toggle = NativeTheme.ReadableSwitch();
        toggle.AutomationId = automationId;
        NativeTheme.BindColor(toggle, Switch.OnColorProperty, NativeTheme.Signal);
        Grid row = new()
        {
            ColumnSpacing = 12,
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto)
            }
        };
        row.Add(BindFieldLabel(label, toggle), 0, 0);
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
        var validation = ValidateAmount();
        bool amountValid = validation.RangeError is null;
        _amountValidation.Text = validation.RangeError
            ?? (validation.SpendError is { } spendError
                ? $"{Text("Record Karma spent")}: {spendError}"
                : string.Empty);
        _amountValidation.IsVisible = revisionMatches && _amountValidation.Text.Length > 0;
        _options.IsEnabled = revisionMatches;
        _progress.IsVisible = _saving;
        _progress.IsRunning = _saving;
        _saveStatus.IsVisible = _attempted;
        _saveStatus.Text = _saving ? Text("Saving entry…")
            : _recorded ? Text("Entry saved. Return to Career to continue.") : _reopenMessage;
        _amount.IsEnabled = revisionMatches;
        _reason.IsEnabled = revisionMatches;
        _date.IsEnabled = revisionMatches;
        _time.IsEnabled = revisionMatches;
        _refund.IsEnabled = revisionMatches;
        _exchange.IsEnabled = revisionMatches;
        _forceCareerVisible.IsEnabled = revisionMatches && _exchange.IsToggled;
        _gain.Text = Text(_saving ? "Saving entry…" : "Record Karma gained");
        _spend.Text = Text(_saving ? "Saving entry…" : "Record Karma spent");
        _gain.IsEnabled = revisionMatches && amountValid;
        _spend.IsEnabled = revisionMatches && amountValid && validation.SpendError is null;
    }

    private (int Amount, string? RangeError, string? SpendError) ValidateAmount()
    {
        if (!int.TryParse(
                _amount.Text,
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out int amount)
            || amount is < CharacterCareerManualKarmaRules.MinimumAmount
                or > CharacterCareerManualKarmaRules.MaximumAmount)
        {
            return (amount,
                Format("Enter a whole Karma amount from {0} to {1}.", CharacterCareerManualKarmaRules.MinimumAmount, CharacterCareerManualKarmaRules.MaximumAmount),
                null);
        }
        return (amount, null, amount > _editor.Karma.AvailableKarma
            ? Format("Only {0} Karma is available.", _editor.Karma.AvailableKarma)
            : null);
    }

    private async Task ApplyAsync(CharacterCareerManualKarmaAction action)
    {
        RefreshEnabledState();
        if (_attempted || _reviewing || !MatchesRunner()) return;
        long appearance = CaptureAppearanceGeneration();
        if (!CanReturn(appearance)) return;
        var validation = ValidateAmount();
        if (validation.RangeError is { } rangeError)
        {
            await DisplayAlertAsync(
                Text("Invalid amount"),
                rangeError,
                Text("OK"));
            return;
        }
        if (action == CharacterCareerManualKarmaAction.Spend
            && validation.SpendError is not null)
        {
            await DisplayAlertAsync(
                Text("Not enough Karma"),
                Text("The runner does not have enough Karma for this expense. Reduce the amount and try again. No Karma or Nuyen has changed."),
                Text("OK"));
            return;
        }

        DateTime localDate = (_date.Date ?? DateTime.Today).Date.Add(_time.Time ?? TimeSpan.Zero);
        var request = new CareerManualKarmaEditRequest(
            _editor.WorkspaceId,
            _editor.ContentRevision,
            _editor.Karma,
            action,
            validation.Amount,
            _reason.Text ?? string.Empty,
            localDate,
            _refund.IsToggled,
            _exchange.IsToggled,
            _forceCareerVisible.IsToggled);
        if (!CharacterCareerManualKarmaRules.TryQuote(_editor.Karma, action, validation.Amount,
                _exchange.IsToggled, out CharacterCareerManualKarmaQuote? quote)) return;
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
            await Coordinator.ApplyCareerManualKarmaEditAsync(request);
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
