using System.Globalization;
using Chummer.Application.Characters;
using Chummer.Contracts.Characters;

namespace Chummer.Android.Native;

/// <summary>Stable native editors and explicit review actions; no rule calculations or XML edits.</summary>
public sealed class Sr5CareerReputationView : ContentView
{
    private readonly Sr5CareerReputationPhoneModel _model;
    private readonly Func<Func<Task>, Task> _run;
    private readonly Func<Task> _finish;
    private readonly VerticalStackLayout _inputs;
    private readonly Entry _streetCred, _notoriety, _awareness;
    private readonly Editor _reason;
    private readonly Label _status, _facts, _review, _receipt, _separateBurn, _historyHeading;
    private readonly ActivityIndicator _working;
    private readonly Button _preview, _burn, _confirm, _cancel, _recover, _retry, _close, _reload, _done, _resume, _older, _newer;
    private readonly Picker _history;
    private Sr5CareerReputationCheckpoint[] _historyEntries = [];
    private IReadOnlyList<Sr5CareerReputationCheckpoint>? _historySource, _supersededSource;
    private int _historyPage;
    private bool _rendering, _actionActive;
    private CancellationToken _lifetime;
    private const int PageSize = 20;

    public Sr5CareerReputationView(Sr5CareerReputationPhoneModel model, Func<Func<Task>, Task> run, Func<Task> finish)
    {
        _model = model ?? throw new ArgumentNullException(nameof(model));
        _run = run ?? throw new ArgumentNullException(nameof(run));
        _finish = finish ?? throw new ArgumentNullException(nameof(finish));
        VerticalStackLayout body = new() { Padding = new Thickness(20, 18, 20, 40), Spacing = 14 };
        body.Add(NativeTheme.Title(T("Title")));
        body.Add(NativeTheme.Body(T("Intro"), NativeTheme.Muted));
        body.Add(NativeTheme.Body(T("Scope"), NativeTheme.Muted));
        _status = NativeTheme.Body(""); _status.AutomationId = "sr5-reputation-status"; body.Add(_status);
        _working = NativeTheme.WithColors(new ActivityIndicator() { AutomationId = "sr5-reputation-working", Color = NativeTheme.Success }, global::Microsoft.Maui.Controls.ActivityIndicator.ColorProperty); body.Add(_working);
        _facts = NativeTheme.Body(""); _facts.AutomationId = "sr5-reputation-facts"; body.Add(_facts);
        _inputs = new() { AutomationId = "sr5-reputation-inputs", Spacing = 14 };
        body.Add(_inputs);
        _inputs.Add(NativeTheme.Body(T("InputHelp"), NativeTheme.Muted));
        _streetCred = Field(_inputs, "street-cred", "StreetCred");
        _notoriety = Field(_inputs, "notoriety", "Notoriety");
        _awareness = Field(_inputs, "awareness", "Awareness");
        _reason = NativeTheme.TextArea("sr5-reputation-reason", model.Draft.Reason);
        _reason.MaxLength = CharacterCareerReputationTransaction.MaximumReasonLength;
        _inputs.Add(NativeTheme.FieldLabel(T("Reason"))); SemanticProperties.SetDescription(_reason, T("Reason")); _inputs.Add(_reason);
        _reason.TextChanged += (_, _) => DraftChanged();
        _preview = AddButton(_inputs, "preview", "Preview", t => model.PreviewAsync(culture: CultureInfo.CurrentCulture, token: t));
        _separateBurn = NativeTheme.Body(T("SeparateBurn"), NativeTheme.Muted);
        _separateBurn.AutomationId = "sr5-reputation-separate-burn";
        _inputs.Add(_separateBurn);
        _burn = AddButton(_inputs, "burn", "Burn", t => model.PreviewAsync(burnStreetCred: true, token: t));
        _review = NativeTheme.Body(""); _review.AutomationId = "sr5-reputation-review"; body.Add(_review);
        _confirm = AddButton(body, "confirm", "Confirm", model.ConfirmAsync);
        _cancel = AddButton(body, "cancel", "CancelReview", _ =>
        {
            model.CancelReview();
            return Task.CompletedTask;
        });
        _recover = AddButton(body, "recover", "Recover", model.RecoverAsync);
        _retry = AddButton(body, "retry", "Retry", model.RetryAsync);
        _close = AddButton(body, "close-superseded", "CloseSuperseded", model.CloseSupersededAsync);
        _reload = AddButton(body, "reload", "Reload", model.InitializeAsync);
        _receipt = NativeTheme.Body(""); _receipt.AutomationId = "sr5-reputation-receipt"; body.Add(_receipt);
        _done = AddButton(body, "done", "Done", async _ => { if (model.CanFinish) await _finish(); });
        _historyHeading = NativeTheme.FieldLabel(T("History"));
        _historyHeading.AutomationId = "sr5-reputation-history-heading";
        body.Add(_historyHeading);
        _history = new() { AutomationId = "sr5-reputation-history", Title = T("ChooseHistory") };
        _history.SelectedIndexChanged += (_, _) => { if (!_rendering) Refresh(); }; body.Add(_history);
        _newer = AddButton(body, "newer", "Newer", _ => { if (_model.CanEdit && _historyPage > 0) { _historyPage--; BindHistory(); } return Task.CompletedTask; });
        _older = AddButton(body, "older", "Older", _ => { if (_model.CanEdit && (_historyPage + 1) * PageSize < HistoryCount) { _historyPage++; BindHistory(); } return Task.CompletedTask; });
        _resume = AddButton(body, "resume", "Resume", async token =>
        {
            int index = _history.SelectedIndex;
            if (index >= 0 && index < _historyEntries.Length)
                await model.ResumeHistoryAsync(_historyEntries[index].Command.Request.OperationId, token);
        });
        Content = body;
        Refresh();
    }

    public void SetLifetime(CancellationToken token) { _lifetime = token; Refresh(); }
    private static string T(string key) => PhoneStrings.Get("ReputationWizard" + key, key);
    private static string Format(string key, params object[] args) => string.Format(CultureInfo.CurrentCulture, T(key), args);
    private int HistoryCount => _model.History.Count + _model.SupersededHistory.Count;
    private Entry Field(VerticalStackLayout body, string id, string key)
    {
        body.Add(NativeTheme.FieldLabel(T(key)));
        // Numeric Android keyboards need not expose a minus key; signed intent
        // therefore uses the normal keyboard and bounded culture-aware parsing.
        var entry = NativeTheme.TextField("sr5-reputation-" + id, ""); entry.MaxLength = 12;
        SemanticProperties.SetDescription(entry, T(key)); entry.TextChanged += (_, _) => DraftChanged(); body.Add(entry); return entry;
    }
    private Button AddButton(VerticalStackLayout body, string id, string key, Func<CancellationToken, Task> action)
    {
        var button = NativeTheme.PrimaryButton(T(key)); button.AutomationId = "sr5-reputation-" + id;
        button.Clicked += async (_, _) =>
        {
            var token = _lifetime;
            Refresh();
            if (_actionActive || token.IsCancellationRequested || !button.IsVisible || !button.IsEnabled) return;
            var operation = _model.OperationId;
            var draft = _model.Draft;
            var review = _model.Review;
            var historyOperation = SelectedHistoryOperation;
            await _run(async () =>
            {
                // A retained delivery must still own the same enabled action and intent.
                Refresh();
                if (_actionActive || token.IsCancellationRequested || token != _lifetime
                    || !button.IsVisible || !button.IsEnabled || _model.OperationId != operation
                    || _model.Draft != draft || !ReferenceEquals(_model.Review, review)
                    || button == _resume && SelectedHistoryOperation != historyOperation) return;
                _actionActive = true; Refresh();
                try { await action(token); }
                finally { _actionActive = false; if (!_lifetime.IsCancellationRequested) Refresh(); }
            });
        };
        body.Add(button); return button;
    }
    private Guid? SelectedHistoryOperation => _history.SelectedIndex >= 0 && _history.SelectedIndex < _historyEntries.Length
        ? _historyEntries[_history.SelectedIndex].Command.Request.OperationId : null;
    private void DraftChanged()
    {
        if (_rendering || _actionActive || _lifetime.IsCancellationRequested) return;
        _model.UpdateDraft(new(_streetCred.Text ?? "", _notoriety.Text ?? "", _awareness.Text ?? "", _reason.Text ?? ""));
        Refresh();
    }
    private static string Facts(CharacterCareerReputationProjection p)
        => Format("Values", p.Inputs.StreetCred, p.TotalStreetCred, p.Inputs.Notoriety, p.TotalNotoriety,
            p.Inputs.PublicAwareness, p.TotalPublicAwareness, p.Inputs.BurntStreetCred);
    private void BindHistory()
    {
        _historySource = _model.History; _supersededSource = _model.SupersededHistory;
        _historyEntries = _model.History.Concat(_model.SupersededHistory)
            .OrderByDescending(e => e.Command.Binding.WorkspaceRevision).Skip(_historyPage * PageSize).Take(PageSize).ToArray();
        _history.ItemsSource = _historyEntries.Select(e => Format("HistoryRow",
            e.Phase == Sr5CareerReputationPhase.Applied ? e.Receipt!.CommittedWorkspaceRevision : e.Command.Binding.WorkspaceRevision,
            T(e.Phase == Sr5CareerReputationPhase.Applied ? "Recorded" : "Superseded"), e.Command.Request.Reason)).ToArray();
        _history.SelectedIndex = -1;
    }
    public void Refresh() => RefreshCore(preparing: false);

    internal void RefreshForObservation() => RefreshCore(preparing: true);

    private void RefreshCore(bool preparing)
    {
        if (_rendering) return;
        _rendering = true;
        try
        {
            // The navigation stack can retain this view after the runner has
            // left it. Bind the controls only for an admitted appearance.
            bool admitted = !_lifetime.IsCancellationRequested;
            bool current = admitted && _model.HasCurrentSelection;
            bool busy = _actionActive || _model.IsBusy;
            bool editable = current && _model.CanEdit;
            bool edit = editable && !busy;
            // Keep the original operation and draft in the model for recovery.
            // A disabled editor still exposes its text to the next runner.
            var pending = current ? _model.PendingOperation : null;
            bool pendingBurn = pending == CharacterCareerReputationOperation.BurnStreetCred;
            _inputs.IsVisible = current && !_model.CanFinish && !pendingBurn
                && _model.Status != Sr5CareerReputationPhoneStatus.OtherRunnerPending;
            _working.IsVisible = _working.IsRunning = preparing
                || current && (busy || _model.Status == Sr5CareerReputationPhoneStatus.Loading);
            _status.Text = !admitted ? T("Loading") : !current ? T("RunnerChanged")
                : busy ? T("Working") : T(_model.Status.ToString());
            var draft = current ? _model.Draft : null;
            if (_streetCred.Text != draft?.StreetCred) _streetCred.Text = draft?.StreetCred ?? "";
            if (_notoriety.Text != draft?.Notoriety) _notoriety.Text = draft?.Notoriety ?? "";
            if (_awareness.Text != draft?.PublicAwareness) _awareness.Text = draft?.PublicAwareness ?? "";
            if (_reason.Text != draft?.Reason) _reason.Text = draft?.Reason ?? "";
            _streetCred.IsEnabled = _notoriety.IsEnabled = _awareness.IsEnabled = _reason.IsEnabled = edit;
            _preview.IsVisible = editable; _preview.IsEnabled = edit;
            bool burnAvailable = editable && _model.Snapshot?.Reputation.CanBurnStreetCred == true;
            _separateBurn.IsVisible = burnAvailable && _model.HasManualInput;
            _burn.IsVisible = burnAvailable && !_model.HasManualInput;
            _burn.IsEnabled = edit && _burn.IsVisible;
            _cancel.IsVisible = _confirm.IsVisible = current && _model.CanConfirm;
            _review.IsVisible = _confirm.IsVisible || pending.HasValue;
            _cancel.IsEnabled = _confirm.IsEnabled = current && !busy && _model.CanConfirm;
            _review.Text = pendingBurn ? T("PendingBurn") +
                    (string.IsNullOrWhiteSpace(draft?.Reason) ? "" : Environment.NewLine + draft.Reason)
                : pending.HasValue ? T("PendingAdjustment")
                : current && _model.Review is { } review ? Format("Comparison",
                    T(review.Preview.Quote.Operation == CharacterCareerReputationOperation.BurnStreetCred ? "Burn" : "Preview"),
                    Facts(review.Preview.Quote.Before), Facts(review.Preview.Quote.After)) : "";
            _facts.Text = current && _model.Snapshot is { } snapshot ? Facts(snapshot.Reputation) : "";
            _facts.IsVisible = !string.IsNullOrEmpty(_facts.Text);
            _recover.IsVisible = current && _model.HasRetainedIntent && !_model.CanFinish;
            _close.IsVisible = current && _model.HasRetainedIntent && _model.Checkpoint?.IsTerminal != true;
            _retry.IsVisible = _close.IsVisible && !_model.ExpiredReview;
            _recover.IsEnabled = current && !busy && _model.CanRecover;
            _close.IsEnabled = current && !busy && _model.CanCloseSuperseded;
            _retry.IsEnabled = current && !busy && _model.CanRetry;
            _reload.IsVisible = current && !busy && !_model.HasRetainedIntent
                && (_model.Snapshot is null || !_model.CanEdit
                    || _model.Status is Sr5CareerReputationPhoneStatus.Unavailable
                        or Sr5CareerReputationPhoneStatus.ReviewUnavailable or Sr5CareerReputationPhoneStatus.RunnerChanged
                    || _model.Status == Sr5CareerReputationPhoneStatus.Review && !_model.CanConfirm);
            _reload.IsEnabled = current && !busy && _reload.IsVisible;
            _done.IsVisible = current && _model.CanFinish; _done.IsEnabled = current && !busy && _model.CanFinish;
            _receipt.Text = current && _model.Checkpoint is { IsTerminal: true } checkpoint
                ? checkpoint.Receipt is { } receipt ? Format("SavedReceipt", receipt.CommittedWorkspaceRevision, Facts(receipt.Quote.After))
                    : Format("ClosedReceipt", checkpoint.SupersededAtRevision!) : "";
            _receipt.IsVisible = !string.IsNullOrEmpty(_receipt.Text);
            if (!current)
            {
                _historySource = _supersededSource = null;
                _historyEntries = [];
                _history.SelectedIndex = -1;
                _history.ItemsSource = null;
            }
            else if (!ReferenceEquals(_historySource, _model.History) || !ReferenceEquals(_supersededSource, _model.SupersededHistory))
            { _historyPage = 0; BindHistory(); }
            _historyHeading.IsVisible = _history.IsVisible = _resume.IsVisible = current && HistoryCount > 0;
            _history.IsEnabled = edit;
            _resume.IsEnabled = edit && _history.SelectedIndex >= 0;
            _older.IsVisible = _newer.IsVisible = current && HistoryCount > PageSize;
            _older.IsEnabled = edit && (_historyPage + 1) * PageSize < HistoryCount;
            _newer.IsEnabled = edit && _historyPage > 0;
        }
        finally { _rendering = false; }
    }
}
