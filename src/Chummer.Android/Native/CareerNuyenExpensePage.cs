using System.Globalization;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Presentation.Overview;
using static Chummer.Android.Native.Sr5CareerFlowStrings;

namespace Chummer.Android.Native;

public sealed class CareerNuyenExpensePage : NativePageBase
{
    private readonly CareerNuyenExpenseEditorState _editor;
    private readonly OwnerContextStamp? _ownerContext;
    private readonly long _selection;
    private readonly Picker _expenses = null!;
    private readonly Entry _amount = null!;
    private readonly Editor _reason = null!;
    private readonly DatePicker _date = null!;
    private readonly TimePicker _time = null!;
    private readonly Label _amountHint = null!;
    private readonly Label _saveStatus = null!;
    private readonly Button _save = null!;
    private readonly Button _options = null!;
    private readonly VerticalStackLayout _optionsBody = null!;
    private readonly ActivityIndicator? _progress;
    private CharacterCareerNuyenExpenseEntry? _selected;
    private bool _attempted;
    private bool _saving;
    private bool _recorded;
    private long _editGeneration;

    public CareerNuyenExpensePage(
        RunnerSessionCoordinator coordinator,
        CareerNuyenExpenseEditorState editor)
        : this(coordinator, editor, coordinator.State.DisplayOwnerContext)
    {
    }

    internal CareerNuyenExpensePage(
        RunnerSessionCoordinator coordinator,
        CareerNuyenExpenseEditorState editor,
        OwnerContextStamp? expectedOwnerContext) : base(coordinator)
    {
        _editor = editor ?? throw new ArgumentNullException(nameof(editor));
        _ownerContext = expectedOwnerContext;
        _selection = coordinator.SaveFeedbackContext.Selection;
        _selected = editor.Expenses.FirstOrDefault();
        Title = _selected is null ? Text("Nuyen history") : Text("Edit Nuyen entry");
        AutomationId = "career-nuyen-expense-page";
        if (!MatchesRunner())
        {
            _selected = null;
            ShowEntryStatus();
            return;
        }


        VerticalStackLayout body = new()
        {
            Padding = new Thickness(20, 18, 20, 40),
            Spacing = 14
        };
        body.Add(NativeTheme.Title(Title));
        Label balance = NativeTheme.Body(Format("{0} Nuyen available", editor.AvailableNuyen), NativeTheme.Muted);
        balance.AutomationId = "career-nuyen-expense-balance";
        body.Add(balance);
        if (_selected is null)
        {
            Label empty = NativeTheme.Body(Text("No Nuyen entries have been recorded for this runner."), NativeTheme.Muted);
            empty.AutomationId = "career-nuyen-expense-empty";
            body.Add(empty);
            Content = new ScrollView { Content = body };
            RefreshEnabledState();
            return;
        }


        body.Add(NativeTheme.FieldLabel(Text("Saved entry")));
        _expenses = NativeTheme.WithColors(new Picker
        {
            AutomationId = "career-nuyen-expense-picker",
            Title = Text("Saved entry"),
            ItemsSource = editor.Expenses.Select(ExpenseLabel).ToArray(),
            SelectedIndex = 0,
            BackgroundColor = NativeTheme.Surface,
            TextColor = NativeTheme.Text
        }, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty, global::Microsoft.Maui.Controls.Picker.TextColorProperty);
        _expenses.SelectedIndexChanged += (_, _) => SelectExpense();
        body.Add(_expenses);

        body.Add(NativeTheme.FieldLabel(Text("Amount")));
        _amount = NativeTheme.WithColors(new Entry
        {
            AutomationId = "career-nuyen-expense-amount",
            Keyboard = Keyboard.Default,
            BackgroundColor = NativeTheme.Surface,
            TextColor = NativeTheme.Text,
            MaxLength = 32
        }, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty, global::Microsoft.Maui.Controls.Entry.TextColorProperty);
        body.Add(_amount);
        _amountHint = NativeTheme.Body(Text("Only manually recorded amounts can be changed."), NativeTheme.Muted);
        _amountHint.AutomationId = "career-nuyen-expense-amount-hint";
        body.Add(_amountHint);

        body.Add(NativeTheme.FieldLabel(Text("Reason")));
        _reason = NativeTheme.TextArea(
            "career-nuyen-expense-reason", Text("Expense"), Text("Reason"));
        _reason.MaxLength = CharacterCareerNuyenExpenseEditRules.MaximumReasonLength;
        body.Add(_reason);

        _optionsBody = new VerticalStackLayout
        {
            Spacing = 10, IsVisible = false, AutomationId = "career-nuyen-expense-options"
        };
        _optionsBody.Add(NativeTheme.FieldLabel(Text("Date")));
        _date = NativeTheme.WithColors(new DatePicker
        {
            AutomationId = "career-nuyen-expense-date",
            MinimumDate = CharacterCareerNuyenExpenseEditRules.MinimumDate,
            MaximumDate = CharacterCareerNuyenExpenseEditRules.MaximumDate.Date,
            BackgroundColor = NativeTheme.Surface,
            TextColor = NativeTheme.Text
        }, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty, global::Microsoft.Maui.Controls.DatePicker.TextColorProperty);
        _optionsBody.Add(_date);
        _time = NativeTheme.WithColors(new TimePicker
        {
            AutomationId = "career-nuyen-expense-time",
            BackgroundColor = NativeTheme.Surface,
            TextColor = NativeTheme.Text
        }, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty, global::Microsoft.Maui.Controls.TimePicker.TextColorProperty);
        _optionsBody.Add(_time);

        _save = NativeTheme.PrimaryButton(Text("Save entry"));
        _save.AutomationId = "career-nuyen-expense-save";
        _save.Clicked += async (_, _) => await RunAsync(SaveAsync);
        body.Add(_save);
        _progress = NativeTheme.WithColors(new ActivityIndicator
        {
            AutomationId = "career-nuyen-expense-save-progress",
            IsVisible = false, IsRunning = false, Color = NativeTheme.Signal
        }, global::Microsoft.Maui.Controls.ActivityIndicator.ColorProperty);
        _saveStatus = NativeTheme.Body(string.Empty, NativeTheme.Muted);
        _saveStatus.AutomationId = "career-nuyen-expense-save-status";
        body.Add(_progress);
        body.Add(_saveStatus);
        _options = NativeTheme.ReadingButton(Text("More options"));
        _options.AutomationId = "career-nuyen-expense-options-toggle";
        _options.Clicked += (_, _) =>
        {
            if (_attempted || IsPageActionRunning || !MatchesRunner()) return;
            _optionsBody.IsVisible = !_optionsBody.IsVisible;
            _options.Text = Text(_optionsBody.IsVisible ? "Fewer options" : "More options");
        };
        body.Add(_options);
        body.Add(_optionsBody);
        Content = new ScrollView { Content = body };
        LoadSelection();
        _amount.TextChanged += (_, _) => OnEditChanged();
        _reason.TextChanged += (_, _) => OnEditChanged();
        _date.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(DatePicker.Date)) OnEditChanged();
        };
        _time.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(TimePicker.Time)) OnEditChanged();
        };
    }

    protected override void Refresh() => RefreshEnabledState();

    protected override void OnPageActionAvailabilityChanged() => RefreshEnabledState();

    private void OnEditChanged()
    {
        // Even a delayed native change that is later reversed retires its review.
        _editGeneration++;
        RefreshEnabledState();
    }

    private static string ExpenseLabel(CharacterCareerNuyenExpenseEntry expense)
    {
        string reason = string.IsNullOrWhiteSpace(expense.Reason) ? Text("No reason") : expense.Reason;
        return $"{expense.ExpenseDateLocal:yyyy-MM-dd HH:mm} · "
            + $"{expense.Amount.ToString(CultureInfo.CurrentCulture)} Nuyen · {reason}";
    }

    private void SelectExpense()
    {
        _editGeneration++;
        if (_attempted || !MatchesRunner()) return;
        _selected = _expenses.SelectedIndex >= 0 && _expenses.SelectedIndex < _editor.Expenses.Count
            ? _editor.Expenses[_expenses.SelectedIndex] : null;
        LoadSelection();
    }

    private void LoadSelection()
    {
        if (_selected is null)
        {
            RefreshEnabledState();
            return;
        }
        _amount.Text = _selected.Amount.ToString(CultureInfo.CurrentCulture);
        _reason.Text = _selected.Reason;
        _date.Date = _selected.ExpenseDateLocal.Date;
        _time.Time = _selected.ExpenseDateLocal.TimeOfDay;
        RefreshEnabledState();
    }

    private bool MatchesRunner()
        => MatchesRevision(_editor.ContentRevision);

    private bool MatchesRevision(long revision)
        => Coordinator.SaveFeedbackContext.Selection == _selection
           && Coordinator.IsCareerNavigationOwnerCurrent(_ownerContext)
           && Coordinator.State.WorkspaceId == _editor.WorkspaceId
           && Coordinator.State.ContentRevision == revision;

    private bool MatchesSuccessor()
        => _editor.ContentRevision < long.MaxValue && MatchesRevision(_editor.ContentRevision + 1);

    private bool MatchesSavedEntry()
        => MatchesSuccessor() && Coordinator.State.Error is null && !Coordinator.State.IsBusy
           && Coordinator.State.ConflictState is null && !Coordinator.State.IsDirty
           && Coordinator.State.SavedRevision == Coordinator.State.ContentRevision;

    private void ShowEntryStatus()
    {
        string message = Text(_recorded && MatchesSavedEntry()
            ? "Entry saved. Return to Career to continue."
            : "Reopen the runner and check the balance before trying again.");
        if (_progress is not null)
        {
            _progress.IsRunning = false;
            _progress.IsVisible = false;
            _save.IsEnabled = false;
            _options.IsEnabled = false;
            _saveStatus.Text = message;
            _saveStatus.IsVisible = true;
        }
        Content = NativeTheme.Body(message, NativeTheme.Muted);
    }

    private void RefreshEnabledState()
    {
        if (!MatchesRunner())
        {
            // The presenter can publish the successor before the save receipt arrives.
            if (_saving && MatchesSuccessor()) return;
            ShowEntryStatus();
            return;
        }

        // History without an editor still receives appearance and runner changes.
        if (_progress is null) return;
        _progress.IsRunning = _saving;
        _progress.IsVisible = _saving;
        bool current = !_attempted && !IsPageActionRunning;
        bool valid = _selected is not null
            && TryReadEdit(_selected, out decimal amount, out DateTime localDate)
            && CharacterCareerNuyenExpenseEditRules.TryEdit(_selected, amount, _reason.Text, localDate, out _);
        _expenses.IsEnabled = current;
        _amount.IsEnabled = current && _selected is { AmountEditable: true };
        _amountHint.IsVisible = _selected is { AmountEditable: false };
        _reason.IsEnabled = current;
        _date.IsEnabled = current;
        _time.IsEnabled = current;
        _options.IsEnabled = current;
        _save.IsEnabled = current && valid;
        _save.Text = Text(_saving ? "Saving entry…" : "Save entry");
        _saveStatus.IsVisible = _attempted || !MatchesRunner() || !valid;
        _saveStatus.Text = Text(_saving ? "Saving entry…"
            : _attempted || !MatchesRunner() ? "Reopen the runner and check its balance before trying again."
            : "Check the amount, reason and date before saving.");
    }

    private bool TryReadEdit(CharacterCareerNuyenExpenseEntry selected, out decimal amount, out DateTime localDate)
    {
        bool amountValid = Sr5CareerExpenseAmountInput.TryParse(_amount.Text, out amount);
        localDate = (_date.Date ?? selected.ExpenseDateLocal.Date).Date
            .Add(_time.Time ?? selected.ExpenseDateLocal.TimeOfDay);
        return amountValid;
    }

    private async Task SaveAsync()
    {
        if (_selected is null || _attempted || !MatchesRunner()
            || Navigation.ModalStack.Count != 0
            || !ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this)) return;
        if (!TryReadEdit(_selected, out decimal amount, out DateTime localDate)
            || !CharacterCareerNuyenExpenseEditRules.TryEdit(
                _selected, amount, _reason.Text, localDate, out CharacterCareerNuyenExpenseEditResult? edit))
        {
            RefreshEnabledState();
            return;
        }
        var request = new CareerNuyenExpenseEditRequest(
            _editor.WorkspaceId, _editor.ContentRevision, _editor.AvailableNuyen,
            _selected, amount, _reason.Text ?? string.Empty, localDate);
        long appearance = CaptureAppearanceGeneration();
        long editGeneration = _editGeneration;
        bool contextChanged = false;
        void OnReviewContextChanged(object? sender, EventArgs args)
        {
            // A runner switch away and back must not revive this confirmation.
            if (!MatchesRunner()) Volatile.Write(ref contextChanged, true);
        }
        bool confirmed;
        Coordinator.Changed += OnReviewContextChanged;
        try
        {
            confirmed = await DisplayAlertAsync(Text("Review entry"),
                CareerExpenseReviewText.Correction("Nuyen", _selected.Amount,
                    edit!.Expense.Amount, edit.NuyenDelta, edit.Expense.Reason, localDate),
                Text("Confirm"), Text("Cancel"));
        }
        finally
        {
            Coordinator.Changed -= OnReviewContextChanged;
        }
        if (!confirmed || Volatile.Read(ref contextChanged)
            || _attempted || editGeneration != _editGeneration
            || !IsCurrentAppearanceGeneration(appearance) || !MatchesRunner()
            || Navigation.ModalStack.Count != 0
            || !ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this)) return;
        _attempted = true;
        _saving = true;
        RefreshEnabledState();
        try
        {
            var feedback = await Coordinator.ApplyCareerNuyenExpenseWithFeedbackAsync(request);
            _recorded = feedback.Recorded && MatchesSavedEntry();
            if (_recorded && feedback.MayReturn && IsCurrentAppearanceGeneration(appearance)
                && Navigation.ModalStack.Count == 0
                && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this))
                await Navigation.PopAsync();
        }
        finally
        {
            _saving = false;
            RefreshEnabledState();
        }
    }
}

internal static class Sr5CareerExpenseAmountInput
{
    internal static bool TryParse(string? text, out decimal amount)
    {
        amount = 0m;
        if (string.IsNullOrEmpty(text)) return false;
        bool negative = text[0] == '-';
        string unsigned = text[0] is '+' or '-' ? text[1..] : text;
        // Ledger edits retain their signed amounts and require exact local or invariant decimals.
        if (!Sr5PlayDecimalInput.TryParseExact(unsigned, out decimal parsed)) return false;
        amount = negative ? -parsed : parsed;
        return true;
    }
}
