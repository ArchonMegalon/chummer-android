using System.Globalization;
using Chummer.Contracts.Characters;

namespace Chummer.Android.Native;

/// <summary>
/// Stable native controls over the real reward model. Rendering never rebuilds
/// focused editors or submits a command. Only explicit buttons execute actions
/// through the owning page's action gate and current appearance lifetime.
/// </summary>
public sealed class Sr5AfterRunRewardView : ContentView
{
    private const int HistoryPageSize = 25;
    private readonly Sr5AfterRunRewardPhoneModel _model;
    private readonly Func<Func<Task>, Task> _runAction;
    private readonly Func<Task> _finish;
    private readonly Func<CancellationToken, Task>? _reviewConsequences;
    private readonly Func<CancellationToken, Task>? _planDowntime;
    private readonly Func<CancellationToken, Task>? _reviewReputation;
    private readonly Func<string?>? _savedSyncHint;
    private readonly Entry _karma, _nuyen;
    private readonly Editor _reason;
    private readonly DatePicker _date;
    private readonly TimePicker _time;
    private readonly CheckBox _noAward;
    private readonly Label _status, _review, _receipt, _historyPosition, _downtimeBoundary, _consequencesBoundary;
    private readonly Label _savedSync;
    private readonly ActivityIndicator _working;
    private readonly Button _preview, _confirm, _change, _recover, _retry, _done, _optionsToggle, _consequences, _downtime, _reputation, _resume, _previous, _next, _reloadPreparation;
    private readonly Picker _history;
    private readonly VerticalStackLayout _inputSection, _reviewSection, _savedSection, _options, _historySection;
    private IReadOnlyList<Sr5AfterRunRewardCheckpoint> _historySource = [];
    private Sr5AfterRunRewardCheckpoint[] _historyItems = [];
    private int _historyPage;
    private bool _rendering, _actionActive;
    private Button? _activeButton;
    private string? _activeButtonText;
    private bool _optionsExpanded;
    private Sr5AfterRunRewardConsequencesHandoff? _optionsHandoff;
    private CancellationToken _lifetime;

    public Sr5AfterRunRewardView(Sr5AfterRunRewardPhoneModel model,
        Func<Func<Task>, Task> runAction, Func<Task> finish,
        Func<CancellationToken, Task>? reviewConsequences = null,
        Func<CancellationToken, Task>? planDowntime = null,
        Func<CancellationToken, Task>? reviewReputation = null,
        Func<string?>? savedSyncHint = null)
    {
        _model = model ?? throw new ArgumentNullException(nameof(model));
        _runAction = runAction ?? throw new ArgumentNullException(nameof(runAction));
        _finish = finish ?? throw new ArgumentNullException(nameof(finish));
        _reviewConsequences = reviewConsequences;
        _planDowntime = planDowntime;
        _reviewReputation = reviewReputation;
        _savedSyncHint = savedSyncHint;
        VerticalStackLayout body = new() { Padding = new Thickness(20, 18, 20, 40), Spacing = 14 };
        body.Add(NativeTheme.Title(T("AfterRunRewardTitle", "After Run · Rewards")));
        body.Add(NativeTheme.Body(T("AfterRunRewardExperimental",
            "Experimental workflow — not yet covered by the current phone release's device tests."), NativeTheme.Muted));
        _status = NativeTheme.Body(string.Empty);
        _status.AutomationId = "sr5-reward-status";
        body.Add(_status);
        _working = NativeTheme.WithColors(new ActivityIndicator() { AutomationId = "sr5-reward-working", Color = NativeTheme.Success }, global::Microsoft.Maui.Controls.ActivityIndicator.ColorProperty);
        body.Add(_working);
        _reloadPreparation = Button("sr5-reward-reload-preparation",
            T("AfterRunRewardReloadPreparation", "Reload run preparation"),
            token => _model.InitializeAsync(token), secondary: true);
        body.Add(_reloadPreparation);

        _karma = NativeTheme.TextField("sr5-reward-karma", model.Draft.Karma);
        _nuyen = NativeTheme.TextField("sr5-reward-nuyen", model.Draft.Nuyen);
        _karma.Keyboard = _nuyen.Keyboard = Keyboard.Numeric;
        _reason = NativeTheme.TextArea("sr5-reward-reason", model.Draft.Reason);
        _reason.MaxLength = CharacterCareerManualKarmaRules.MaximumReasonLength;
        _date = NativeTheme.WithColors(new DatePicker
        {
            AutomationId = "sr5-reward-date", Date = model.Draft.Date,
            BackgroundColor = NativeTheme.Surface, TextColor = NativeTheme.Text
        }, VisualElement.BackgroundColorProperty, DatePicker.TextColorProperty);
        _time = NativeTheme.WithColors(new TimePicker
        {
            AutomationId = "sr5-reward-time", Time = model.Draft.Time,
            BackgroundColor = NativeTheme.Surface, TextColor = NativeTheme.Text
        }, VisualElement.BackgroundColorProperty, TimePicker.TextColorProperty);
        _noAward = NativeTheme.WithColors(new CheckBox
        {
            AutomationId = "sr5-reward-no-award", Color = NativeTheme.Success
        }, CheckBox.ColorProperty);
        _inputSection = new() { AutomationId = "sr5-reward-input-section", Spacing = 14 };
        _inputSection.Add(NativeTheme.Body(T("AfterRunRewardIntro",
            "Record a local reward for this runner. Review the changes before saving. This does not approve run consequences."), NativeTheme.Muted));
        AddField(_inputSection, T("AfterRunRewardKarma", "Karma gained"), _karma);
        AddField(_inputSection, T("AfterRunRewardNuyen", "Nuyen gained"), _nuyen);
        AddField(_inputSection, T("AfterRunRewardReason", "Reason / run name (optional)"), _reason);
        AddField(_inputSection, T("AfterRunRewardDate", "Entry date"), _date);
        AddField(_inputSection, T("AfterRunRewardTime", "Local time"), _time);
        AddField(_inputSection, T("AfterRunRewardNoAward", "Explicitly record no reward (0 Karma / 0 Nuyen)"), _noAward);
        _karma.TextChanged += (_, _) => DraftChanged();
        _nuyen.TextChanged += (_, _) => DraftChanged();
        _reason.TextChanged += (_, _) => DraftChanged();
        _date.DateSelected += (_, _) => DraftChanged();
        _time.PropertyChanged += (_, args) => { if (args.PropertyName == nameof(TimePicker.Time)) DraftChanged(); };
        _noAward.CheckedChanged += (_, _) => DraftChanged();

        _preview = Button("sr5-reward-preview", T("AfterRunRewardPreview", "Review reward"),
            token => _model.PreviewAsync(CultureInfo.CurrentCulture, token));
        _inputSection.Add(_preview);
        body.Add(_inputSection);
        _reviewSection = new() { AutomationId = "sr5-reward-review-section", Spacing = 14 };
        _review = NativeTheme.Body(string.Empty);
        _review.AutomationId = "sr5-reward-review";
        _reviewSection.Add(_review);
        _confirm = Button("sr5-reward-confirm", T("AfterRunRewardConfirm", "Confirm and save this reward"),
            token => _model.ConfirmAsync(token, RefreshSavedProgress));
        _reviewSection.Add(_confirm);
        _change = Button("sr5-reward-change", T("AfterRunRewardChange", "Change reward"), _ =>
        {
            _model.ChangeReview();
            return Task.CompletedTask;
        }, secondary: true);
        _reviewSection.Add(_change);
        body.Add(_reviewSection);
        _recover = Button("sr5-reward-recover", T("AfterRunRewardRecover", "Check if the reward was saved"),
            token => _model.RecoverAsync(token, RefreshSavedProgress));
        body.Add(_recover);
        _retry = Button("sr5-reward-retry", T("AfterRunRewardRetry", "Retry the same confirmed reward"),
            token => _model.RetryAsync(token, RefreshSavedProgress));
        body.Add(_retry);
        _receipt = NativeTheme.Body(string.Empty, NativeTheme.Success);
        _receipt.AutomationId = "sr5-reward-receipt";
        _savedSection = new() { AutomationId = "sr5-reward-saved-section", Spacing = 14 };
        _savedSection.Add(_receipt);
        _savedSync = NativeTheme.Body(string.Empty, NativeTheme.Muted);
        _savedSync.AutomationId = "sr5-reward-saved-sync";
        _savedSection.Add(_savedSync);
        _done = Button("sr5-reward-done", T("AfterRunRewardDone", "Done · return to Career"), async _ =>
        {
            if (_model.CanContinue) await _finish();
        });
        _savedSection.Add(_done);
        _optionsToggle = Button("sr5-reward-options-toggle", T("AfterRunRewardOptions", "More options"), _ =>
        {
            if (_model.CanContinue) _optionsExpanded = !_optionsExpanded;
            return Task.CompletedTask;
        }, secondary: true);
        _savedSection.Add(_optionsToggle);
        _options = new() { AutomationId = "sr5-reward-options", Spacing = 14 };
        _downtime = Button("sr5-reward-downtime", T("AfterRunRewardDowntime", "Plan downtime"), async token =>
        {
            if (CanUseOptions && _planDowntime is not null) await _planDowntime(token);
        }, secondary: true);
        _options.Add(_downtime);
        _downtimeBoundary = NativeTheme.Body(T("AfterRunRewardDowntimeBoundary",
            "Plan your calendar locally. Each calendar change needs its own review and confirmation; it does not spend Karma, grant rewards or approve run consequences."), NativeTheme.Muted);
        _options.Add(_downtimeBoundary);
        _reputation = Button("sr5-reward-reputation", T("ReputationWizardTitle", "Career · Reputation"), async token =>
        {
            if (CanUseOptions && _reviewReputation is not null) await _reviewReputation(token);
        }, secondary: true);
        _options.Add(_reputation);
        _consequences = Button("sr5-reward-consequences", T("AfterRunRewardConsequences", "Review run consequences"), async token =>
        {
            if (CanUseOptions && _reviewConsequences is not null) await _reviewConsequences(token);
        }, secondary: true);
        _options.Add(_consequences);
        _consequencesBoundary = NativeTheme.Body(T("AfterRunRewardConsequencesBoundary",
            "Heat, reputation and contacts require a separate reviewed run proposal. Checking it does not grant rewards again or approve consequences."), NativeTheme.Muted);
        _options.Add(_consequencesBoundary);
        _savedSection.Add(_options);
        body.Add(_savedSection);

        _historySection = new() { Spacing = 10 };
        _historySection.Add(NativeTheme.FieldLabel(T("AfterRunRewardHistory", "Previously recorded rewards")));
        _history = NativeTheme.WithColors(new Picker
        {
            AutomationId = "sr5-reward-history", Title = T("AfterRunRewardHistoryChoose", "Choose a recorded reward"),
            BackgroundColor = NativeTheme.Surface, TextColor = NativeTheme.Text, TitleColor = NativeTheme.Muted
        }, VisualElement.BackgroundColorProperty, Picker.TextColorProperty, Picker.TitleColorProperty);
        _history.SelectedIndexChanged += (_, _) => { if (!_rendering) Refresh(); };
        _historySection.Add(_history);
        _historyPosition = NativeTheme.Body(string.Empty, NativeTheme.Muted);
        _historyPosition.AutomationId = "sr5-reward-history-position";
        _historySection.Add(_historyPosition);
        _previous = Button("sr5-reward-history-previous", T("AfterRunRewardHistoryPrevious", "Previous rewards"), _ =>
        {
            if (_model.CanReviewHistory && _historyPage > 0) { _historyPage--; BindHistory(force: true); }
            return Task.CompletedTask;
        });
        _next = Button("sr5-reward-history-next", T("AfterRunRewardHistoryNext", "More rewards"), _ =>
        {
            if (_model.CanReviewHistory && (_historyPage + 1) * HistoryPageSize < _historySource.Count)
            { _historyPage++; BindHistory(force: true); }
            return Task.CompletedTask;
        });
        _resume = Button("sr5-reward-history-resume", T("AfterRunRewardHistoryResume", "Verify selected saved reward"), async token =>
        {
            int index = _history.SelectedIndex;
            if (index >= 0 && index < _historyItems.Length)
                await _model.ResumeRecordedRewardAsync(_historyItems[index].Command.OperationId, token, RefreshSavedProgress);
        });
        _historySection.Add(_previous);
        _historySection.Add(_next);
        _historySection.Add(_resume);
        body.Add(_historySection);
        Content = body;
        Refresh();
    }

    public void SetLifetime(CancellationToken cancellationToken)
    {
        if (_lifetime != cancellationToken || cancellationToken.IsCancellationRequested) _optionsExpanded = false;
        _lifetime = cancellationToken;
        Refresh();
    }

    private bool CanUseOptions => _optionsExpanded && _model.CanContinue
        && ReferenceEquals(_optionsHandoff, _model.Handoff);

    private static string T(string key, string fallback) => PhoneStrings.Get(key, fallback);

    private static void AddField(VerticalStackLayout body, string label, View field)
    {
        body.Add(NativeTheme.FieldLabel(label));
        SemanticProperties.SetDescription(field, label);
        body.Add(field);
    }

    private Button Button(string id, string label, Func<CancellationToken, Task> action, bool secondary = false)
    {
        var button = secondary ? NativeTheme.SecondaryButton(label) : NativeTheme.PrimaryButton(label);
        button.AutomationId = id;
        button.HeightRequest = -1;
        button.MinimumHeightRequest = 50;
        button.LineBreakMode = LineBreakMode.WordWrap;
        button.Clicked += async (_, _) => await ExecuteAsync(button, action);
        return button;
    }

    private Task ExecuteAsync(Button button, Func<CancellationToken, Task> action)
    {
        // Capture this appearance before awaiting the page gate. A later page
        // appearance must never renew an already canceled click's authority.
        CancellationToken token = _lifetime;
        return _runAction(async () =>
        {
            if (_actionActive || token.IsCancellationRequested) return;
            if (!_model.HasCurrentSelection)
            {
                Refresh();
                return;
            }
            _actionActive = true;
            _activeButton = button;
            _activeButtonText = button.Text;
            Refresh();
            try { await action(token); }
            finally
            {
                button.Text = _activeButtonText;
                _activeButton = null;
                _activeButtonText = null;
                _actionActive = false;
                // A return can happen before the old canceled action drains.
                // Render this model's latest state for a live NEW appearance,
                // without renewing the old click's captured mutation token.
                if (!_lifetime.IsCancellationRequested) Refresh();
            }
        });
    }

    private void RefreshSavedProgress()
    {
        if (!_lifetime.IsCancellationRequested) Refresh();
    }

    private void DraftChanged()
    {
        if (_rendering || _actionActive) return;
        _model.UpdateDraft(new(_karma.Text ?? string.Empty, _nuyen.Text ?? string.Empty,
            _reason.Text ?? string.Empty, _date.Date ?? _model.Draft.Date,
            _time.Time ?? _model.Draft.Time, _noAward.IsChecked));
        Refresh();
    }

    public void Refresh()
    {
        if (_rendering) return;
        _rendering = true;
        try
        {
            bool current = _model.HasCurrentSelection;
            bool busy = _actionActive || _model.IsBusy;
            bool editable = !busy && _model.CanEdit;
            bool canReviewHistory = !busy && _model.CanReviewHistory;
            _reloadPreparation.IsVisible = current
                && _model.Status == Sr5AfterRunRewardPhoneStatus.PreparationUnavailable;
            _reloadPreparation.IsEnabled = !busy && _reloadPreparation.IsVisible;
            // Keep the exact confirmed review and its disabled action in place
            // while saving/reloading, including the durable-save progress render.
            bool reviewing = current && _model.Review is not null
                && (!_model.HasRetainedIntent || _model.IsBusy && _activeButton == _confirm);
            bool saved = current && _model.CanContinue;
            _inputSection.IsVisible = current && !reviewing && !_model.HasRetainedIntent;
            _reviewSection.IsVisible = reviewing;
            _savedSection.IsVisible = saved;
            var handoff = saved ? _model.Handoff : null;
            if (!ReferenceEquals(_optionsHandoff, handoff))
            {
                _optionsExpanded = false;
                _optionsHandoff = handoff;
            }
            _working.IsVisible = _working.IsRunning = busy || _model.Status == Sr5AfterRunRewardPhoneStatus.Loading;
            _status.Text = StatusText(busy);
            SemanticProperties.SetDescription(_working, _status.Text);
            _status.IsVisible = busy || !saved;
            // The model keeps its original draft and any uncertain intent. Hidden
            // native controls must not keep the previous runner's values.
            var draft = current ? _model.Draft : null;
            if (_karma.Text != draft?.Karma) _karma.Text = draft?.Karma;
            if (_nuyen.Text != draft?.Nuyen) _nuyen.Text = draft?.Nuyen;
            if (_reason.Text != draft?.Reason) _reason.Text = draft?.Reason;
            if (_date.Date != draft?.Date) _date.Date = draft?.Date;
            if (_time.Time != draft?.Time) _time.Time = draft?.Time;
            _noAward.IsChecked = draft?.NoAward == true;
            _karma.IsEnabled = _nuyen.IsEnabled = editable;
            _reason.IsEnabled = _date.IsEnabled = _time.IsEnabled = _noAward.IsEnabled = editable;
            _preview.IsEnabled = editable;
            _preview.IsVisible = _inputSection.IsVisible;
            _confirm.IsVisible = reviewing;
            _confirm.IsEnabled = !busy && _model.CanConfirm;
            _change.IsVisible = reviewing;
            _change.IsEnabled = !busy && _model.CanChangeReview;
            _review.IsVisible = reviewing;
            _review.Text = reviewing && _model.Review is { } review ? PreviewText(review.Preview) : string.Empty;
            _recover.IsVisible = _retry.IsVisible = current && _model.HasRetainedIntent && !saved;
            _recover.IsEnabled = !busy && _model.CanRecover;
            _retry.IsEnabled = !busy && _model.CanRetry;
            _done.IsVisible = saved;
            _done.IsEnabled = !busy && saved;
            _optionsToggle.IsVisible = saved && (_planDowntime is not null || _reviewReputation is not null || _reviewConsequences is not null);
            _optionsToggle.IsEnabled = !busy && _optionsToggle.IsVisible;
            _optionsToggle.Text = _optionsExpanded
                ? T("AfterRunRewardHideOptions", "Hide options") : T("AfterRunRewardOptions", "More options");
            _options.IsVisible = _optionsToggle.IsVisible && _optionsExpanded;
            _consequences.IsVisible = _reviewConsequences is not null && _options.IsVisible;
            _consequences.IsEnabled = !busy && _consequences.IsVisible;
            _consequencesBoundary.IsVisible = _consequences.IsVisible;
            _downtime.IsVisible = _planDowntime is not null && _options.IsVisible;
            _downtime.IsEnabled = !busy && _downtime.IsVisible;
            _downtimeBoundary.IsVisible = _downtime.IsVisible;
            _reputation.IsVisible = _reviewReputation is not null && _options.IsVisible;
            _reputation.IsEnabled = !busy && _reputation.IsVisible;
            _receipt.IsVisible = saved;
            _savedSync.Text = saved ? _savedSyncHint?.Invoke() ?? string.Empty : string.Empty;
            _savedSync.IsVisible = !string.IsNullOrEmpty(_savedSync.Text);
            _receipt.Text = handoff is not null
                ? PhoneStrings.Format("AfterRunRewardSaved", "Saved. Current balance: {0} Karma · {1} Nuyen.",
                    handoff.Snapshot.AvailableKarma.ToString("N0", CultureInfo.CurrentCulture),
                    handoff.Snapshot.AvailableNuyen.ToString("N2", CultureInfo.CurrentCulture)) : string.Empty;
            if (current)
                BindHistory();
            else
            {
                _historyPage = 0;
                _historySource = [];
                _historyItems = [];
                _history.SelectedIndex = -1;
                _history.ItemsSource = Array.Empty<string>();
                _historyPosition.Text = string.Empty;
            }
            _historySection.IsVisible = _historySource.Count > 0 && _inputSection.IsVisible;
            _history.IsEnabled = canReviewHistory;
            _previous.IsEnabled = canReviewHistory && _historyPage > 0;
            _next.IsEnabled = canReviewHistory && (_historyPage + 1) * HistoryPageSize < _historySource.Count;
            _resume.IsEnabled = canReviewHistory && _history.SelectedIndex >= 0;
            // The status at the top can be outside the viewport after entering
            // a long form. Also show progress where the player started the work.
            if (_activeButton is { } activeButton)
                activeButton.Text = _activeButtonText + "\n" + _status.Text;
        }
        finally { _rendering = false; }
    }

    private void BindHistory(bool force = false)
    {
        if (!force && ReferenceEquals(_historySource, _model.RecordedRewards)) return;
        bool wasRendering = _rendering;
        _rendering = true;
        try
        {
            if (!ReferenceEquals(_historySource, _model.RecordedRewards)) _historyPage = 0;
            _historySource = _model.RecordedRewards;
            _historyItems = _historySource.Reverse().Skip(_historyPage * HistoryPageSize).Take(HistoryPageSize).ToArray();
            _history.ItemsSource = _historyItems.Select(entry => PhoneStrings.Format("AfterRunRewardHistoryItem",
                "{0} · {1} · {2} Karma / {3} Nuyen", entry.Command.ExpenseDateLocal.ToString("g", CultureInfo.CurrentCulture),
                entry.Command.Reason.Length > 80 ? entry.Command.Reason[..80] + "…" : entry.Command.Reason,
                entry.Command.KarmaAmount.ToString("N0", CultureInfo.CurrentCulture),
                entry.Command.NuyenAmount.ToString("N0", CultureInfo.CurrentCulture))).ToArray();
            _history.SelectedIndex = -1;
            _historyPosition.Text = PhoneStrings.Format("AfterRunRewardHistoryPosition", "Page {0} of {1}",
                _historyPage + 1, Math.Max(1, (_historySource.Count + HistoryPageSize - 1) / HistoryPageSize));
        }
        finally { _rendering = wasRendering; }
    }

    private static string PreviewText(CharacterAfterRunRewardPreview preview)
        => PhoneStrings.Format("AfterRunRewardPreviewSummary",
            "Karma: {0} → {1}\nNuyen: {2} → {3}\n{4} · {5}",
            preview.KarmaBefore.ToString("N0", CultureInfo.CurrentCulture),
            preview.KarmaAfter.ToString("N0", CultureInfo.CurrentCulture),
            preview.NuyenBefore.ToString("N2", CultureInfo.CurrentCulture),
            preview.NuyenAfter.ToString("N2", CultureInfo.CurrentCulture),
            preview.Command.ExpenseDateLocal.ToString("g", CultureInfo.CurrentCulture), preview.Command.Reason);

    private string StatusText(bool busy)
    {
        if (busy && _model.HasCurrentSelection && _model.Status == Sr5AfterRunRewardPhoneStatus.RefreshRequired
            && _model.Checkpoint?.Phase == Sr5AfterRunRewardCheckpointPhase.Applied)
            return T("AfterRunRewardSavedRefreshing", "Reward saved. Refreshing the runner…");
        if (busy) return T("AfterRunRewardWorking", "Working… Please wait.");
        if (!_model.HasCurrentSelection)
            return T("AfterRunRewardRunnerChanged", "The selected runner changed. Reopen After Run for the current saved runner.");
        if (_model.CanChangeReview && !_model.CanConfirm)
            return T("AfterRunRewardReviewStale", "The runner changed. Change the reward and review the current balances before saving.");
        return _model.Status switch
        {
            Sr5AfterRunRewardPhoneStatus.Loading => T("AfterRunRewardLoading", "Checking saved rewards…"),
            Sr5AfterRunRewardPhoneStatus.Editing => T("AfterRunRewardEditing", "Enter the reward, then review it."),
            Sr5AfterRunRewardPhoneStatus.Review => T("AfterRunRewardReviewReady", "Check the exact changes below before confirming."),
            Sr5AfterRunRewardPhoneStatus.InvalidInput => T("AfterRunRewardInvalid", "Check the non-negative whole amounts, date and note. For 0 / 0, explicitly select no reward."),
            Sr5AfterRunRewardPhoneStatus.ReviewUnavailable => T("AfterRunRewardReviewUnavailable", "A current reward preview is unavailable. Recheck the saved runner and try reviewing again."),
            Sr5AfterRunRewardPhoneStatus.Pending => T("AfterRunRewardPending", "Check your runner’s record to see whether the reward was saved. Checking won’t award it again."),
            Sr5AfterRunRewardPhoneStatus.OutcomeUnknown => T("AfterRunRewardUnknown", "The result is uncertain. Do not enter it again as a new reward. Check the result or explicitly retry this same operation."),
            Sr5AfterRunRewardPhoneStatus.Recorded => T("AfterRunRewardRecorded", "Reward recorded and saved runner reloaded."),
            Sr5AfterRunRewardPhoneStatus.RefreshRequired => T("AfterRunRewardRefreshRequired", "Reload the saved reward to see what your runner received."),
            Sr5AfterRunRewardPhoneStatus.RunnerChanged => T("AfterRunRewardRunnerChanged", "The selected runner changed. Reopen After Run for the current saved runner."),
            Sr5AfterRunRewardPhoneStatus.PreparationUnavailable => T("AfterRunRewardPreparationUnavailable",
                "Run preparation could not be loaded. Reload it to enter a new reward."),
            _ => T("AfterRunRewardJournalUnavailable", "A pending Career operation or unreadable journal prevents a new reward. Resolve that operation first; nothing has been cleared.")
        };
    }
}
