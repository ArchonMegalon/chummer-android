using System.Globalization;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;
using Chummer.Presentation.Overview;

namespace Chummer.Android.Native;

public sealed class CareerCreateExpenseMenuPage : NativePageBase
{
    private readonly OwnerContextStamp? _ownerContext;
    private readonly CharacterWorkspaceId? _workspaceId;
    private readonly long _selectionGeneration;
    private readonly VerticalStackLayout _operations;
    private readonly Label _unavailable;
    private bool _retired;
    public CareerCreateExpenseMenuPage(RunnerSessionCoordinator coordinator) : base(coordinator)
    {
        _ownerContext = coordinator.State.DisplayOwnerContext;
        _workspaceId = coordinator.State.WorkspaceId;
        _selectionGeneration = coordinator.SaveFeedbackContext.Selection;
        Title = Sr5CareerFlowStrings.Text("Add Career entry");
        AutomationId = "career-create-expense-menu-page";
        VerticalStackLayout body = new()
        {
            Padding = new Thickness(20, 18, 20, 40),
            Spacing = 14
        };
        body.Add(NativeTheme.Eyebrow(Sr5CareerFlowStrings.Text("Career")));
        body.Add(NativeTheme.Title(Title));
        _operations = new VerticalStackLayout { Spacing = 14 };
        _operations.Add(NativeTheme.Body(Sr5CareerFlowStrings.Text("Choose the Karma or Nuyen entry to record.")));
        AddOperation(_operations, "Record Karma gained", "career-create-expense-karma-gained",
            CharacterCareerCreateExpenseOperation.KarmaGained);
        AddOperation(_operations, "Record Karma spent", "career-create-expense-karma-spent",
            CharacterCareerCreateExpenseOperation.KarmaSpent);
        AddOperation(_operations, "Record Nuyen gained", "career-create-expense-nuyen-gained",
            CharacterCareerCreateExpenseOperation.NuyenGained);
        AddOperation(_operations, "Record Nuyen spent", "career-create-expense-nuyen-spent",
            CharacterCareerCreateExpenseOperation.NuyenSpent);
        body.Add(_operations);
        _unavailable = NativeTheme.Body(Sr5CareerFlowStrings.Text(
            "Return to Career and open a new entry for the current runner."), NativeTheme.Muted);
        _unavailable.AutomationId = "career-create-expense-menu-status";
        body.Add(_unavailable);
        Content = new ScrollView { Content = body };
        Refresh();
    }

    protected override void Refresh()
    {
        bool current = MatchesRunner();
        _operations.IsVisible = current;
        _operations.IsEnabled = current && !IsPageActionRunning;
        _unavailable.IsVisible = !current;
    }

    protected override void OnAppearing()
    {
        Refresh(); // Retire a hidden menu before appearance initialization can await.
        base.OnAppearing();
    }

    protected override void OnPageActionAvailabilityChanged() => Refresh();

    private bool MatchesRunner()
    {
        // Selection changes fence away-and-back navigation; ordinary saves do not.
        _retired |= _workspaceId is null
            || Coordinator.SaveFeedbackContext.Selection != _selectionGeneration
            || !Coordinator.IsCareerNavigationOwnerCurrent(_ownerContext)
            || Coordinator.State.WorkspaceId != _workspaceId;
        return !_retired;
    }

    private void AddOperation(
        VerticalStackLayout body,
        string label,
        string automationId,
        CharacterCareerCreateExpenseOperation operation)
    {
        body.Add(NativeTheme.NavigationRow(
            Sr5CareerFlowStrings.Text(label),
            Sr5CareerFlowStrings.Text("Enter the amount, description and date."),
            async () => await RunAsync(async () =>
            {
                long appearance = CaptureAppearanceGeneration();
                if (!MatchesRunner() || !IsCurrentAppearanceGeneration(appearance)
                    || !ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this)) return;
                CareerCreateExpenseEditorState? editor =
                    await Coordinator.PrepareCareerCreateExpenseEditAsync(operation);
                if (editor is not null && IsCurrentAppearanceGeneration(appearance)
                    && MatchesRunner() && editor.WorkspaceId == _workspaceId
                    && editor.ContentRevision == Coordinator.State.ContentRevision
                    && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this))
                {
                    await Navigation.PushAsync(new CareerCreateExpensePage(
                        Coordinator, editor, _ownerContext, _selectionGeneration));
                }
            }),
            automationId: automationId));
    }
}

public sealed class CareerCreateExpensePage : NativePageBase
{
    private readonly CareerCreateExpenseEditorState _editor;
    private readonly Entry _amount;
    private readonly Label _amountValidation;
    private readonly Entry _percent;
    private readonly Label _percentValidation;
    private readonly Editor _reason;
    private readonly DatePicker _date;
    private readonly TimePicker _time;
    private readonly Switch _refund;
    private readonly Switch _exchange;
    private readonly Switch _forceCareerVisible;
    private readonly Label _entryFeedback;
    private readonly Button _ok;
    private readonly ActivityIndicator _progress;
    private readonly Label _saveStatus;
    // A coordinator notification may arrive under a background culture. Match the rest of this page.
    private readonly string _reopenMessage = Sr5CareerFlowStrings.Text("Reopen the runner and check the balance before trying again.");
    private readonly OwnerContextStamp? _ownerContext;
    private readonly long _selectionGeneration;
    private readonly VerticalStackLayout _draft;
    private readonly Label _summary;
    private readonly CareerExpenseReview _review;
    private bool _reviewing;
    private bool _reviewInvalidated;
    private bool _retired;
    private bool _clearingDraft;
    private bool _attempted;
    private bool _saving;
    private bool _recorded;

    public CareerCreateExpensePage(
        RunnerSessionCoordinator coordinator,
        CareerCreateExpenseEditorState editor)
        : this(coordinator, editor, coordinator.State.DisplayOwnerContext,
            coordinator.SaveFeedbackContext.Selection)
    {
    }

    internal CareerCreateExpensePage(
        RunnerSessionCoordinator coordinator,
        CareerCreateExpenseEditorState editor,
        OwnerContextStamp? expectedOwner,
        long selectionGeneration) : base(coordinator)
    {
        _editor = editor ?? throw new ArgumentNullException(nameof(editor));
        _ownerContext = expectedOwner;
        _selectionGeneration = selectionGeneration;
        bool nuyen = CharacterCareerCreateExpenseRules.IsNuyen(editor.Operation);
        string operationLabel = OperationLabel(editor.Operation);
        Title = operationLabel;
        AutomationId = "career-create-expense-page";

        VerticalStackLayout body = new()
        {
            Padding = new Thickness(20, 18, 20, 40),
            Spacing = 14
        };
        body.Add(NativeTheme.Eyebrow(Sr5CareerFlowStrings.Text("Career")));
        body.Add(NativeTheme.Title(operationLabel));
        _draft = new VerticalStackLayout { Spacing = 14 };
        body.Add(_draft);
        _draft.Add(NativeTheme.Body(Sr5CareerFlowStrings.Text("Enter the amount, description and date.")));
        _summary = NativeTheme.Body(
            Sr5CareerFlowStrings.Format("{0} Karma · {1} Nuyen",
                editor.Expense.AvailableKarma, editor.Expense.AvailableNuyen),
            NativeTheme.Muted);
        _summary.AutomationId = "career-create-expense-summary";
        _draft.Add(NativeTheme.Card(_summary));

        _draft.Add(NativeTheme.FieldLabel(Sr5CareerFlowStrings.Text(nuyen ? "Nuyen amount" : "Karma amount")));
        _amount = NativeTheme.WithColors(new Entry
        {
            Text = CharacterCareerCreateExpenseRules.MinimumAmount.ToString(CultureInfo.InvariantCulture),
            Keyboard = Keyboard.Numeric,
            AutomationId = "career-create-expense-amount",
            BackgroundColor = NativeTheme.Surface,
            TextColor = NativeTheme.Text
        }, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty, global::Microsoft.Maui.Controls.Entry.TextColorProperty);
        _amount.TextChanged += (_, _) => OnDraftInputChanged();
        // Preserve the full input for validation; clipping can change a transaction.
        _draft.Add(_amount);
        _amountValidation = NativeTheme.Body(
            Sr5CareerFlowStrings.Format("Enter a whole amount from {0} to {1}.",
                CharacterCareerCreateExpenseRules.MinimumAmount, CharacterCareerCreateExpenseRules.MaximumAmount),
            NativeTheme.Danger);
        _amountValidation.AutomationId = "career-create-expense-amount-validation";
        _amountValidation.IsVisible = false;
        _draft.Add(_amountValidation);

        _percent = NativeTheme.WithColors(new Entry
        {
            Text = "100",
            Keyboard = Keyboard.Numeric,
            AutomationId = "career-create-expense-percent",
            BackgroundColor = NativeTheme.Surface,
            TextColor = NativeTheme.Text
        }, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty, global::Microsoft.Maui.Controls.Entry.TextColorProperty);
        _percent.TextChanged += (_, _) => OnDraftInputChanged();
        _percentValidation = NativeTheme.Body(
            Sr5CareerFlowStrings.Format("Enter a percentage from {0} to {1} with up to {2} decimal places.",
                CharacterCareerCreateExpenseRules.MinimumPercent, CharacterCareerCreateExpenseRules.MaximumPercent,
                CharacterCareerCreateExpenseRules.MaximumPercentDecimalPlaces), NativeTheme.Danger);
        _percentValidation.AutomationId = "career-create-expense-percent-validation";
        _percentValidation.IsVisible = false;
        if (nuyen)
        {
            _draft.Add(NativeTheme.FieldLabel(Sr5CareerFlowStrings.Text("Percent")));
            _draft.Add(_percent);
            _draft.Add(_percentValidation);
        }

        _draft.Add(NativeTheme.FieldLabel(Sr5CareerFlowStrings.Text("Description")));
        _reason = NativeTheme.TextArea(
            "career-create-expense-description",
            CharacterCareerCreateExpenseRules.DefaultReason,
            Sr5CareerFlowStrings.Text("Description"));
        _reason.Text = CharacterCareerCreateExpenseRules.DefaultReason;
        _reason.MaxLength = CharacterCareerCreateExpenseRules.MaximumReasonLength;
        _draft.Add(_reason);

        DateTime opened = DateTime.Now;
        _draft.Add(NativeTheme.FieldLabel(Sr5CareerFlowStrings.Text("Entry date")));
        _date = NativeTheme.WithColors(new DatePicker
        {
            AutomationId = "career-create-expense-date",
            Date = opened.Date,
            MinimumDate = CharacterCareerCreateExpenseRules.MinimumDate,
            MaximumDate = CharacterCareerCreateExpenseRules.MaximumDate.Date,
            BackgroundColor = NativeTheme.Surface,
            TextColor = NativeTheme.Text
        }, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty, global::Microsoft.Maui.Controls.DatePicker.TextColorProperty);
        _draft.Add(_date);
        _time = NativeTheme.WithColors(new TimePicker
        {
            AutomationId = "career-create-expense-time",
            Time = opened.TimeOfDay,
            BackgroundColor = NativeTheme.Surface,
            TextColor = NativeTheme.Text
        }, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty, global::Microsoft.Maui.Controls.TimePicker.TextColorProperty);
        _draft.Add(_time);

        _refund = ToggleRow(_draft, Sr5CareerFlowStrings.Text("Refund"), "career-create-expense-refund");
        _exchange = ToggleRow(_draft, Sr5CareerFlowStrings.Text("Karma/Nuyen exchange"), "career-create-expense-exchange");
        _forceCareerVisible = ToggleRow(
            _draft,
            Sr5CareerFlowStrings.Text("Show in Career Karma/Nuyen"),
            "career-create-expense-force-career-visible");
        _exchange.Toggled += (_, args) =>
        {
            if (_clearingDraft) return;
            if (_attempted || !MatchesRunner())
            {
                OnDraftInputChanged();
                return;
            }
            if (args.Value)
            {
                _reason.Text = CharacterCareerCreateExpenseRules.ExchangeReason(_editor.Operation);
                if (nuyen
                    && editor.Expense.NuyenPerKarmaWorkingForPeople == decimal.Truncate(
                        editor.Expense.NuyenPerKarmaWorkingForPeople)
                    && editor.Expense.NuyenPerKarmaWorkingForPeople
                        is >= CharacterCareerCreateExpenseRules.MinimumAmount
                        and <= CharacterCareerCreateExpenseRules.MaximumAmount)
                {
                    _amount.Text = decimal.ToInt32(editor.Expense.NuyenPerKarmaWorkingForPeople)
                        .ToString(CultureInfo.InvariantCulture);
                }
            }
            else
            {
                _forceCareerVisible.IsToggled = false;
            }
            OnDraftInputChanged();
        };

        _review = new CareerExpenseReview("career-create-expense");
        body.Add(_review);

        _entryFeedback = NativeTheme.Body(string.Empty, NativeTheme.Muted);
        _entryFeedback.AutomationId = "career-create-expense-feedback";
        _entryFeedback.IsVisible = false;
        body.Add(_entryFeedback);

        _ok = NativeTheme.PrimaryButton(Sr5CareerFlowStrings.Text("OK"));
        _ok.AutomationId = "career-create-expense-ok";
        _ok.Clicked += async (_, _) => await RunAsync(ApplyAsync);
        body.Add(_ok);
        _progress = NativeTheme.WithColors(new ActivityIndicator
        {
            AutomationId = "career-create-expense-save-progress",
            IsVisible = false, IsRunning = false, Color = NativeTheme.Signal
        }, global::Microsoft.Maui.Controls.ActivityIndicator.ColorProperty);
        _saveStatus = NativeTheme.Body(Sr5CareerFlowStrings.Text("Saving entry…"), NativeTheme.Muted);
        _saveStatus.AutomationId = "career-create-expense-save-status";
        _saveStatus.IsVisible = false;
        body.Add(_progress);
        body.Add(_saveStatus);
        body.Add(NativeTheme.Body(
            Sr5CareerFlowStrings.Text("Back cancels and discards this draft."),
            NativeTheme.Muted));

        Content = new ScrollView { Content = body };
        _reason.TextChanged += (_, _) => OnDraftInputChanged();
        _date.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(DatePicker.Date)) OnDraftInputChanged();
        };
        _time.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(TimePicker.Time)) OnDraftInputChanged();
        };
        _refund.Toggled += (_, _) => OnDraftInputChanged();
        _forceCareerVisible.Toggled += (_, _) => OnDraftInputChanged();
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
        // The base page defers refresh while a review/save holds the action gate.
        // Privacy still needs a UI pass, including revisions changed by another action.
        long appearance = CaptureAppearanceGeneration();
        if (MatchesRunner() || IsOwnSave()) return;
        // Remember an actual invalidation even if the state changes back before dispatch.
        void ClearStaleDraft()
        {
            if (IsCurrentAppearanceGeneration(appearance)) RetireDraft();
        }
        if (Dispatcher.IsDispatchRequired) Dispatcher.Dispatch(ClearStaleDraft);
        else ClearStaleDraft();
    }

    private static string OperationLabel(CharacterCareerCreateExpenseOperation operation)
        => operation switch
        {
            CharacterCareerCreateExpenseOperation.KarmaGained => Sr5CareerFlowStrings.Text("Record Karma gained"),
            CharacterCareerCreateExpenseOperation.KarmaSpent => Sr5CareerFlowStrings.Text("Record Karma spent"),
            CharacterCareerCreateExpenseOperation.NuyenGained => Sr5CareerFlowStrings.Text("Record Nuyen gained"),
            CharacterCareerCreateExpenseOperation.NuyenSpent => Sr5CareerFlowStrings.Text("Record Nuyen spent"),
            _ => throw new ArgumentOutOfRangeException(nameof(operation))
        };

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
        => MatchesRunnerIdentity()
           && Coordinator.State.ContentRevision == _editor.ContentRevision;

    private bool CanReturn(long appearance)
        => IsCurrentAppearanceGeneration(appearance)
           && MatchesRunnerIdentity()
           && Navigation.ModalStack.Count == 0
           && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this);

    private bool IsOwnSave()
        => (_saving || _recorded) && MatchesRunnerIdentity()
           && _editor.ContentRevision < long.MaxValue
           && Coordinator.State.ContentRevision == _editor.ContentRevision + 1;

    private void OnDraftInputChanged()
    {
        if (_clearingDraft) return;
        if (_reviewing)
        {
            // Queued native callbacks can change disabled controls, even just after Confirm.
            _reviewInvalidated = true;
            _review.Dismiss();
        }
        RefreshEnabledState();
    }

    private void RefreshEnabledState()
    {
        if (_clearingDraft) return;
        bool matches = MatchesRunner();
        // A successful submission advances this runner by one revision. Keep its
        // progress/result visible, but never let that exception cross a selection.
        if (!matches && !IsOwnSave())
        {
            RetireDraft();
            return;
        }
        bool revisionMatches = !_attempted && matches && !IsPageActionRunning && !_reviewing;
        _draft.IsVisible = !_review.IsPending;
        _ok.IsVisible = !_review.IsPending;
        _amountValidation.IsVisible = revisionMatches && !TryReadAmount(out _);
        _progress.IsVisible = _saving;
        _progress.IsRunning = _saving;
        _saveStatus.IsVisible = _attempted;
        _saveStatus.Text = _saving ? Sr5CareerFlowStrings.Text("Saving entry…")
            : _recorded ? Sr5CareerFlowStrings.Text("Entry saved. Return to Career to continue.")
            : _reopenMessage;
        _ok.Text = Sr5CareerFlowStrings.Text(_saving ? "Saving entry…" : "OK");
        CharacterCareerCreateExpenseDialogOutcome outcome = default;
        bool valid = TryReadInputs(out int amount, out decimal percent)
            && CharacterCareerCreateExpenseRules.TryEvaluateDialog(
                _editor.Expense,
                _editor.Operation,
                amount,
                percent,
                _exchange.IsToggled,
                out outcome);
        _entryFeedback.Text = revisionMatches && valid ? OutcomeFeedback(outcome) : string.Empty;
        _entryFeedback.IsVisible = !string.IsNullOrEmpty(_entryFeedback.Text);
        _amount.IsEnabled = revisionMatches;
        _percent.IsEnabled = revisionMatches && !_exchange.IsToggled;
        _percentValidation.IsVisible = revisionMatches && CharacterCareerCreateExpenseRules.IsNuyen(_editor.Operation)
            && !TryReadPercent(out _);
        _reason.IsEnabled = revisionMatches;
        _date.IsEnabled = revisionMatches;
        _time.IsEnabled = revisionMatches;
        _refund.IsEnabled = revisionMatches;
        _exchange.IsEnabled = revisionMatches;
        _forceCareerVisible.IsEnabled = revisionMatches && _exchange.IsToggled;
        _ok.IsEnabled = revisionMatches && valid;
    }

    private void RetireDraft()
    {
        _retired = true;
        _review.Dismiss();
        _clearingDraft = true;
        try
        {
            _draft.IsVisible = false;
            _draft.IsEnabled = false;
            _summary.Text = string.Empty;
            _amount.Text = _percent.Text = _reason.Text = string.Empty;
            _date.Date = null;
            _time.Time = null;
            _refund.IsToggled = _exchange.IsToggled = _forceCareerVisible.IsToggled = false;
            _amount.IsEnabled = _percent.IsEnabled = _reason.IsEnabled = false;
            _date.IsEnabled = _time.IsEnabled = false;
            _refund.IsEnabled = _exchange.IsEnabled = _forceCareerVisible.IsEnabled = false;
            _amountValidation.IsVisible = _percentValidation.IsVisible = false;
            _entryFeedback.Text = string.Empty;
            _entryFeedback.IsVisible = false;
            _progress.IsRunning = _progress.IsVisible = false;
            _ok.IsEnabled = false;
            _ok.IsVisible = true;
            _ok.Text = Sr5CareerFlowStrings.Text("OK");
            _saveStatus.Text = _recorded && IsSameRunnerContext()
                && _editor.ContentRevision < long.MaxValue
                && Coordinator.State.ContentRevision == _editor.ContentRevision + 1
                ? Sr5CareerFlowStrings.Text("Entry saved. Return to Career to continue.") : _reopenMessage;
            _saveStatus.IsVisible = true;
        }
        finally { _clearingDraft = false; }
    }

    private Task<bool> ReviewAsync(string text, long appearance)
    {
        Task<bool> pending = _review.ShowAsync(text,
            () => !_attempted && MatchesRunner() && CanReturn(appearance), RetireDraft);
        RefreshEnabledState();
        return pending;
    }

    private string? OutcomeFeedback(CharacterCareerCreateExpenseDialogOutcome outcome)
        => outcome switch
        {
            CharacterCareerCreateExpenseDialogOutcome.NuyenExchangeCanonicalNoOp => Sr5CareerFlowStrings.Text(
                "This exchange does not record an entry. Turn off Karma/Nuyen exchange to record a normal entry. No Karma or Nuyen has changed."),
            CharacterCareerCreateExpenseDialogOutcome.NuyenExchangeValidationRejected => Sr5CareerFlowStrings.Format(
                "The exchange requires an exact multiple of {0} Nuyen. Turn off Karma/Nuyen exchange to record a normal entry. No Karma or Nuyen has changed.",
                _editor.Expense.NuyenPerKarmaWorkingForPeople),
            CharacterCareerCreateExpenseDialogOutcome.CallerBalanceValidationRejected => Sr5CareerFlowStrings.Text(
                CharacterCareerCreateExpenseRules.IsNuyen(_editor.Operation)
                    ? "The runner does not have enough Nuyen for this expense. Reduce the amount or percentage and try again. No Karma or Nuyen has changed."
                    : "The runner does not have enough Karma for this expense. Reduce the amount and try again. No Karma or Nuyen has changed."),
            _ => null
        };

    private bool TryReadAmount(out int amount)
        => int.TryParse(
            _amount.Text,
            NumberStyles.None,
            CultureInfo.InvariantCulture,
            out amount)
            && amount is >= CharacterCareerCreateExpenseRules.MinimumAmount
                and <= CharacterCareerCreateExpenseRules.MaximumAmount;

    private bool TryReadInputs(out int amount, out decimal percent)
    {
        bool amountValid = TryReadAmount(out amount);
        if (!CharacterCareerCreateExpenseRules.IsNuyen(_editor.Operation))
        {
            percent = 100m;
            return amountValid;
        }
        bool percentValid = TryReadPercent(out percent);
        return amountValid && percentValid;
    }

    private bool TryReadPercent(out decimal percent)
        => Sr5PlayDecimalInput.TryParse(_percent.Text, out percent, CharacterCareerCreateExpenseRules.MaximumPercentDecimalPlaces)
            && percent is >= CharacterCareerCreateExpenseRules.MinimumPercent
                and <= CharacterCareerCreateExpenseRules.MaximumPercent;

    private async Task ApplyAsync()
    {
        RefreshEnabledState();
        if (_attempted || _reviewing || !MatchesRunner()) return;
        long appearance = CaptureAppearanceGeneration();
        if (!CanReturn(appearance)) return;
        if (!TryReadInputs(out int amount, out decimal percent)
            || !CharacterCareerCreateExpenseRules.TryEvaluateDialog(
                _editor.Expense,
                _editor.Operation,
                amount,
                percent,
                _exchange.IsToggled,
                out CharacterCareerCreateExpenseDialogOutcome outcome))
        {
            await DisplayAlertAsync(Sr5CareerFlowStrings.Text("Invalid expense"),
                Sr5CareerFlowStrings.Text("This entry cannot be calculated with the current amount, percentage or exchange rate. Check these values and try again. No Karma or Nuyen has changed."),
                Sr5CareerFlowStrings.Text("OK"));
            return;
        }
        if (outcome == CharacterCareerCreateExpenseDialogOutcome.NuyenExchangeValidationRejected)
        {
            await DisplayAlertAsync(
                Sr5CareerFlowStrings.Text("Invalid Karma/Nuyen exchange"),
                OutcomeFeedback(outcome)!,
                Sr5CareerFlowStrings.Text("OK"));
            return;
        }
        if (outcome == CharacterCareerCreateExpenseDialogOutcome.NuyenExchangeCanonicalNoOp)
        {
            // fe4355d CreateExpense.cmdOK_Click has no success branch here: do not save,
            // do not close, and leave the editor draft untouched.
            await DisplayAlertAsync(Sr5CareerFlowStrings.Text("Entry not recorded"),
                OutcomeFeedback(outcome)!, Sr5CareerFlowStrings.Text("OK"));
            return;
        }
        if (outcome == CharacterCareerCreateExpenseDialogOutcome.CallerBalanceValidationRejected)
        {
            await DisplayAlertAsync(
                Sr5CareerFlowStrings.Text(CharacterCareerCreateExpenseRules.IsNuyen(_editor.Operation)
                    ? "Not enough Nuyen" : "Not enough Karma"),
                OutcomeFeedback(outcome)!,
                Sr5CareerFlowStrings.Text("OK"));
            if (CanReturn(appearance)) await Navigation.PopAsync();
            return;
        }

        DateTime localDate = (_date.Date ?? DateTime.Today).Date.Add(_time.Time ?? TimeSpan.Zero);
        var request = new CareerCreateExpenseEditRequest(
            _editor.WorkspaceId,
            _editor.ContentRevision,
            _editor.Expense,
            _editor.Operation,
            amount,
            percent,
            _reason.Text ?? string.Empty,
            localDate,
            _refund.IsToggled,
            _exchange.IsToggled,
            _forceCareerVisible.IsToggled);
        string? review = CareerExpenseReviewText.Create(_editor.Expense, _editor.Operation,
            amount, percent, _exchange.IsToggled, request.Reason, localDate);
        if (review is null) return;
        bool confirmed;
        _reviewInvalidated = false;
        _reviewing = true;
        try { confirmed = await ReviewAsync(review, appearance); }
        finally { _reviewing = false; }
        RefreshEnabledState();
        if (!confirmed || _reviewInvalidated || !CanReturn(appearance) || !MatchesRunner()) return;
        // Freeze the admitted request before any await. An uncertain result requires
        // reopening the runner; this retained page must never replay the mutation.
        _attempted = true;
        _saving = true;
        RefreshEnabledState();
        try
        {
            await Coordinator.ApplyCareerCreateExpenseEditAsync(request);
            _recorded = MatchesRunnerIdentity() && Coordinator.State.Error is null && !Coordinator.State.IsDirty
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

// The review belongs to the page tree, so departure or a context change can erase it.
// Each button pair belongs to one pending review; retained callbacks cannot accept another.
internal sealed class CareerExpenseReview : VerticalStackLayout
{
    private readonly string _prefix;
    private readonly string _confirmText = Sr5CareerFlowStrings.Text("Confirm");
    private readonly string _cancelText = Sr5CareerFlowStrings.Text("Cancel");
    private readonly Label _text;
    private readonly VerticalStackLayout _actions = new() { Spacing = 14 };
    private TaskCompletionSource<bool>? _pending;

    internal CareerExpenseReview(string prefix)
    {
        _prefix = prefix;
        AutomationId = prefix + "-review";
        Spacing = 14;
        IsVisible = false;
        Label title = NativeTheme.Title(Sr5CareerFlowStrings.Text("Review entry"));
        title.AutomationId = prefix + "-review-title";
        Add(title);
        _text = NativeTheme.Body(string.Empty);
        _text.AutomationId = prefix + "-review-text";
        Add(_text);
        Add(_actions);
    }

    internal bool IsPending => _pending is not null;

    internal Task<bool> ShowAsync(string text, Func<bool> isCurrent, Action retire)
    {
        if (IsPending) return Task.FromResult(false);
        var pending = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending = pending;
        _text.Text = text;
        _actions.Clear();
        Button confirm = NativeTheme.PrimaryButton(_confirmText);
        confirm.AutomationId = _prefix + "-review-confirm";
        Button cancel = NativeTheme.SecondaryButton(_cancelText);
        cancel.AutomationId = _prefix + "-review-cancel";
        // Review controls remain reachable while the page action gate is held.
        confirm.Clicked += (_, _) => Complete(true);
        cancel.Clicked += (_, _) => Complete(false);
        _actions.Add(confirm);
        _actions.Add(cancel);
        IsVisible = true;
        return pending.Task;

        void Complete(bool confirmed)
        {
            if (!ReferenceEquals(_pending, pending)) return;
            if (!isCurrent())
            {
                retire();
                return;
            }
            Dismiss(confirmed);
        }
    }

    internal void Dismiss(bool confirmed = false)
    {
        TaskCompletionSource<bool>? pending = _pending;
        _pending = null;
        IsVisible = false;
        _text.Text = string.Empty;
        foreach (Button button in _actions.Children.OfType<Button>()) button.IsEnabled = false;
        pending?.TrySetResult(confirmed);
    }
}

internal static class CareerExpenseReviewText
{
    internal static string NewEntry(int karma, int updatedKarma, decimal nuyen, decimal updatedNuyen,
        string reason, DateTime localDate)
        => string.Join("\n",
            Sr5CareerFlowStrings.Format("{0} Karma · {1} Nuyen", Signed(karma), Signed(nuyen)),
            Sr5CareerFlowStrings.Format("New balance · {0} Karma · {1} Nuyen", updatedKarma,
                updatedNuyen.ToString("0.############################", CultureInfo.CurrentCulture)),
            string.IsNullOrWhiteSpace(reason) ? Sr5CareerFlowStrings.Text("Expense") : reason,
            localDate.ToString("g", CultureInfo.CurrentCulture));

    internal static string Correction(string currency, decimal original, decimal updated, decimal delta,
        string reason, DateTime localDate)
        => string.Join("\n",
            Sr5CareerFlowStrings.Format("{0} · {1} → {2}", Sr5CareerFlowStrings.Text(currency),
                Signed(original), Signed(updated)),
            Sr5CareerFlowStrings.Format("Balance change · {0}", Signed(delta)),
            reason, localDate.ToString("g", CultureInfo.CurrentCulture));

    private static string Signed(decimal amount)
        => amount.ToString("+0.############################;-0.############################;0", CultureInfo.CurrentCulture);

    internal static string? Create(CharacterCareerCreateExpenseState state,
        CharacterCareerCreateExpenseOperation operation, int amount, decimal percent, bool exchange,
        string reason, DateTime localDate)
    {
        if (CharacterCareerCreateExpenseRules.IsNuyen(operation))
        {
            var source = new CharacterCareerManualNuyenState(state.AvailableKarma, state.AvailableNuyen,
                state.NuyenPerKarmaWorkingForPeople, state.NuyenPerKarmaWorkingForMan);
            var action = operation == CharacterCareerCreateExpenseOperation.NuyenGained
                ? CharacterCareerManualNuyenAction.Gain : CharacterCareerManualNuyenAction.Spend;
            return CharacterCareerManualNuyenRules.TryQuote(source, action, amount, percent, exchange, out var quote)
                ? NewEntry(quote!.KarmaExpenseAmount, quote.UpdatedKarma, quote.NuyenExpenseAmount,
                    quote.UpdatedNuyen, reason, localDate) : null;
        }
        else
        {
            var source = new CharacterCareerManualKarmaState(state.AvailableKarma, state.AvailableNuyen,
                state.NuyenPerKarmaWorkingForPeople, state.NuyenPerKarmaWorkingForMan);
            var action = operation == CharacterCareerCreateExpenseOperation.KarmaGained
                ? CharacterCareerManualKarmaAction.Gain : CharacterCareerManualKarmaAction.Spend;
            return CharacterCareerManualKarmaRules.TryQuote(source, action, amount, exchange, out var quote)
                ? NewEntry(quote!.KarmaExpenseAmount, quote.UpdatedKarma, quote.NuyenExpenseAmount,
                    quote.UpdatedNuyen, reason, localDate) : null;
        }
    }
}
