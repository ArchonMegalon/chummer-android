using System.Globalization;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Presentation.Overview;

namespace Chummer.Android.Native;

public sealed class CareerCreateExpenseMenuPage : NativePageBase
{
    private readonly OwnerContextStamp? _ownerContext;
    public CareerCreateExpenseMenuPage(RunnerSessionCoordinator coordinator) : base(coordinator)
    {
        _ownerContext = coordinator.State.DisplayOwnerContext;
        Title = "Create expense";
        AutomationId = "career-create-expense-menu-page";
        VerticalStackLayout body = new()
        {
            Padding = new Thickness(20, 18, 20, 40),
            Spacing = 14
        };
        body.Add(NativeTheme.Eyebrow("Career runner"));
        body.Add(NativeTheme.Title("Create expense"));
        body.Add(NativeTheme.Body(
            "Choose the exact CharacterCareer operation before editing so exchange labels and signs remain source-exact.",
            NativeTheme.Muted));
        AddOperation(body, "Karma gained", "career-create-expense-karma-gained",
            CharacterCareerCreateExpenseOperation.KarmaGained);
        AddOperation(body, "Karma spent", "career-create-expense-karma-spent",
            CharacterCareerCreateExpenseOperation.KarmaSpent);
        AddOperation(body, "Nuyen gained", "career-create-expense-nuyen-gained",
            CharacterCareerCreateExpenseOperation.NuyenGained);
        AddOperation(body, "Nuyen spent", "career-create-expense-nuyen-spent",
            CharacterCareerCreateExpenseOperation.NuyenSpent);
        Content = new ScrollView { Content = body };
    }

    protected override void Refresh()
    {
    }

    private void AddOperation(
        VerticalStackLayout body,
        string label,
        string automationId,
        CharacterCareerCreateExpenseOperation operation)
    {
        body.Add(NativeTheme.NavigationRow(
            label,
            "Open the revision-bound CreateExpense editor",
            async () => await RunAsync(async () =>
            {
                if (!Coordinator.IsCareerNavigationOwnerCurrent(_ownerContext)) return;
                long appearance = CaptureAppearanceGeneration();
                CareerCreateExpenseEditorState? editor =
                    await Coordinator.PrepareCareerCreateExpenseEditAsync(operation);
                if (editor is not null && IsCurrentAppearanceGeneration(appearance)
                    && Coordinator.IsCareerNavigationOwnerCurrent(_ownerContext)
                    && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this))
                {
                    await Navigation.PushAsync(new CareerCreateExpensePage(Coordinator, editor));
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
    private readonly OwnerContextStamp? _ownerContext;
    private bool _attempted;
    private bool _saving;
    private bool _recorded;

    public CareerCreateExpensePage(
        RunnerSessionCoordinator coordinator,
        CareerCreateExpenseEditorState editor) : base(coordinator)
    {
        _editor = editor ?? throw new ArgumentNullException(nameof(editor));
        _ownerContext = coordinator.State.DisplayOwnerContext;
        bool nuyen = CharacterCareerCreateExpenseRules.IsNuyen(editor.Operation);
        string operationLabel = OperationLabel(editor.Operation);
        Title = operationLabel;
        AutomationId = "career-create-expense-page";

        VerticalStackLayout body = new()
        {
            Padding = new Thickness(20, 18, 20, 40),
            Spacing = 14
        };
        body.Add(NativeTheme.Eyebrow("Career runner · CreateExpense"));
        body.Add(NativeTheme.Title(operationLabel));
        Label summary = NativeTheme.Body(
            $"{editor.Expense.AvailableKarma.ToString(CultureInfo.InvariantCulture)} Karma · "
            + $"{editor.Expense.AvailableNuyen.ToString(CultureInfo.InvariantCulture)} Nuyen",
            NativeTheme.Muted);
        summary.AutomationId = "career-create-expense-summary";
        body.Add(NativeTheme.Card(summary));

        body.Add(NativeTheme.FieldLabel(nuyen ? "Nuyen amount" : "Karma amount"));
        _amount = NativeTheme.WithColors(new Entry
        {
            Text = CharacterCareerCreateExpenseRules.MinimumAmount.ToString(CultureInfo.InvariantCulture),
            Keyboard = Keyboard.Numeric,
            AutomationId = "career-create-expense-amount",
            BackgroundColor = NativeTheme.Surface,
            TextColor = NativeTheme.Text
        }, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty, global::Microsoft.Maui.Controls.Entry.TextColorProperty);
        _amount.TextChanged += (_, _) => RefreshEnabledState();
        // Preserve the full input for validation; clipping can change a transaction.
        body.Add(_amount);
        _amountValidation = NativeTheme.Body(
            Sr5CareerFlowStrings.Format("Enter a whole amount from {0} to {1}.",
                CharacterCareerCreateExpenseRules.MinimumAmount, CharacterCareerCreateExpenseRules.MaximumAmount),
            NativeTheme.Danger);
        _amountValidation.AutomationId = "career-create-expense-amount-validation";
        _amountValidation.IsVisible = false;
        body.Add(_amountValidation);

        _percent = NativeTheme.WithColors(new Entry
        {
            Text = "100",
            Keyboard = Keyboard.Numeric,
            AutomationId = "career-create-expense-percent",
            BackgroundColor = NativeTheme.Surface,
            TextColor = NativeTheme.Text
        }, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty, global::Microsoft.Maui.Controls.Entry.TextColorProperty);
        _percent.TextChanged += (_, _) => RefreshEnabledState();
        _percentValidation = NativeTheme.Body(
            Sr5CareerFlowStrings.Format("Enter a percentage from {0} to {1} with up to {2} decimal places.",
                CharacterCareerCreateExpenseRules.MinimumPercent, CharacterCareerCreateExpenseRules.MaximumPercent,
                CharacterCareerCreateExpenseRules.MaximumPercentDecimalPlaces), NativeTheme.Danger);
        _percentValidation.AutomationId = "career-create-expense-percent-validation";
        _percentValidation.IsVisible = false;
        if (nuyen)
        {
            body.Add(NativeTheme.FieldLabel("Percent"));
            body.Add(_percent);
            body.Add(_percentValidation);
        }

        body.Add(NativeTheme.FieldLabel("Description"));
        _reason = NativeTheme.TextArea(
            "career-create-expense-description",
            CharacterCareerCreateExpenseRules.DefaultReason,
            "Description");
        _reason.Text = CharacterCareerCreateExpenseRules.DefaultReason;
        _reason.MaxLength = CharacterCareerCreateExpenseRules.MaximumReasonLength;
        body.Add(_reason);

        DateTime opened = DateTime.Now;
        body.Add(NativeTheme.FieldLabel("Local expense date"));
        _date = NativeTheme.WithColors(new DatePicker
        {
            AutomationId = "career-create-expense-date",
            Date = opened.Date,
            MinimumDate = CharacterCareerCreateExpenseRules.MinimumDate,
            MaximumDate = CharacterCareerCreateExpenseRules.MaximumDate.Date,
            BackgroundColor = NativeTheme.Surface,
            TextColor = NativeTheme.Text
        }, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty, global::Microsoft.Maui.Controls.DatePicker.TextColorProperty);
        body.Add(_date);
        _time = NativeTheme.WithColors(new TimePicker
        {
            AutomationId = "career-create-expense-time",
            Time = opened.TimeOfDay,
            BackgroundColor = NativeTheme.Surface,
            TextColor = NativeTheme.Text
        }, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty, global::Microsoft.Maui.Controls.TimePicker.TextColorProperty);
        body.Add(_time);

        _refund = ToggleRow(body, "Refund", "career-create-expense-refund");
        _exchange = ToggleRow(body, Sr5CareerFlowStrings.Text("Karma/Nuyen exchange"), "career-create-expense-exchange");
        _forceCareerVisible = ToggleRow(
            body,
            "Show in Career Karma/Nuyen",
            "career-create-expense-force-career-visible");
        _exchange.Toggled += (_, args) =>
        {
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
            RefreshEnabledState();
        };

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
        RefreshEnabledState();
    }

    protected override void Refresh() => RefreshEnabledState();

    private static string OperationLabel(CharacterCareerCreateExpenseOperation operation)
        => operation switch
        {
            CharacterCareerCreateExpenseOperation.KarmaGained => "Karma gained",
            CharacterCareerCreateExpenseOperation.KarmaSpent => "Karma spent",
            CharacterCareerCreateExpenseOperation.NuyenGained => "Nuyen gained",
            CharacterCareerCreateExpenseOperation.NuyenSpent => "Nuyen spent",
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

    private bool MatchesRunner()
        => Coordinator.IsCareerNavigationOwnerCurrent(_ownerContext)
           && Coordinator.State.WorkspaceId == _editor.WorkspaceId
           && Coordinator.State.ContentRevision == _editor.ContentRevision;

    private bool CanReturn(long appearance)
        => IsCurrentAppearanceGeneration(appearance)
           && Coordinator.IsCareerNavigationOwnerCurrent(_ownerContext)
           && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this);

    private void RefreshEnabledState()
    {
        bool revisionMatches = !_attempted && MatchesRunner();
        _amountValidation.IsVisible = revisionMatches && !TryReadAmount(out _);
        _progress.IsVisible = _saving;
        _progress.IsRunning = _saving;
        _saveStatus.IsVisible = _attempted || !MatchesRunner();
        _saveStatus.Text = Sr5CareerFlowStrings.Text(_saving ? "Saving entry…"
            : _recorded ? "Entry saved. Return to Career to continue."
            : "Reopen the runner and check the balance before trying again.");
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
        if (_attempted || !MatchesRunner()) return;
        long appearance = CaptureAppearanceGeneration();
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
        if (review is null || !await DisplayAlertAsync(Sr5CareerFlowStrings.Text("Review entry"), review,
                Sr5CareerFlowStrings.Text("Confirm"), Sr5CareerFlowStrings.Text("Cancel"))
            || !CanReturn(appearance) || !MatchesRunner()) return;
        // Freeze the admitted request before any await. An uncertain result requires
        // reopening the runner; this retained page must never replay the mutation.
        _attempted = true;
        _saving = true;
        RefreshEnabledState();
        try
        {
            await Coordinator.ApplyCareerCreateExpenseEditAsync(request);
            _recorded = Coordinator.State.Error is null && !Coordinator.State.IsDirty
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
