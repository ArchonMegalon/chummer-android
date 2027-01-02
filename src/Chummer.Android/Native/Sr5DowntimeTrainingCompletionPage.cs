using System.Globalization;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Presentation.Overview;
using static Chummer.Android.Native.Sr5CareerFlowStrings;

namespace Chummer.Android.Native;

/// <summary>Explicit GM/manual completion, using the existing Career checkpoint and save path.</summary>
public sealed partial class Sr5DowntimeTrainingCompletionPage : NativePageBase
{
    private readonly Sr5DowntimeTrainingStore _plans;
    private readonly bool _receiptOnly;
    private readonly long _receiptRevision, _receiptSavedRevision;
    private Sr5DowntimeTrainingPlan _plan;
    private readonly OwnerContextStamp? _entryOwner;
    private readonly long _entryActivation;
    private readonly ISr5CareerCheckpointOwnerAuthority _localOwner = new PreferencesSr5CareerCheckpointOwnerAuthority();
    private readonly Picker _skills;
    private readonly Entry _date, _gm;
    private readonly Label _summary, _status;
    private readonly Button _review, _apply, _cancel, _recover;
    private CareerActiveSkillAdvanceEditorState? _editor;
    private Sr5CareerWizardBinding? _binding;
    private Sr5CareerDraftCheckpointStore? _checkpoints;
    private Sr5CareerActiveSkillCoordinator? _career;
    private Sr5CareerLiveReviewedCheckpointAuthority? _skillAuthority;
    private readonly HorizontalStackLayout _progressRow;
    private readonly ActivityIndicator _progress;
    private readonly Label _progressMessage;
    private readonly VerticalStackLayout _form;
    private long _loadingAppearance;
    private CancellationTokenSource? _outcomeRead;
    private bool _busy, _expired, _attempted;

    internal Sr5DowntimeTrainingCompletionPage(RunnerSessionCoordinator coordinator,
        Sr5DowntimeTrainingStore plans, Sr5DowntimeTrainingPlan plan, bool receiptOnly = false) : base(coordinator)
    {
        _receiptOnly = receiptOnly;
        _receiptRevision = coordinator.State.ContentRevision;
        _receiptSavedRevision = coordinator.State.SavedRevision;
        if (receiptOnly && (plan.Subject != Sr5TrainingSubject.Attribute || plan.AttributeAdvancement is null))
            throw new InvalidOperationException("A linked attribute training purchase is required.");
        _plans = plans;
        _plan = plan;
        _entryOwner = coordinator.State.DisplayOwnerContext;
        _entryActivation = coordinator.CaptureAfterRunRewardBinding(Guid.Empty).ActivationGeneration;
        RequireEntry();
        if (plan.Subject is not (Sr5TrainingSubject.ActiveSkill or Sr5TrainingSubject.Attribute
            or Sr5TrainingSubject.SkillGroup or Sr5TrainingSubject.KnowledgeOrLanguage)
            || plan.Phase != Sr5TrainingPlanPhase.Planned)
            throw new InvalidOperationException("Only a saved named training subject can use this completion journey.");
        Title = Text(_receiptOnly ? "Training purchase" : IsAttribute ? "Complete attribute training" : IsSkillGroup ? "Complete skill-group training" : IsKnowledge ? "Complete knowledge/language training" : "Complete skill training");
        AutomationId = "sr5-training-completion-page";
        var body = _form = new VerticalStackLayout { Padding = new Thickness(20), Spacing = 12 };
        body.Add(NativeTheme.Title(Title));
        body.Add(NativeTheme.Body(Text(_receiptOnly ? "View past attribute training purchases without changing your runner." : "Select the saved target that this plan meant. Names in older plans are never matched automatically. Confirm the in-world completion date and GM decision yourself; this does not advance game time. The ordinary Career advancement is saved with the character. The training plan and its receipt link stay on this device and are not exported or synced."), NativeTheme.Muted));
        _summary = NativeTheme.Body(string.Empty);
        _summary.AutomationId = "sr5-training-completion-summary";
        body.Add(_summary);
        if (IsAttribute)
        {
            _reloadAttributes = NativeTheme.SecondaryButton(Text("Reload saved attributes"));
            _reloadAttributes.AutomationId = "sr5-training-reload-attributes";
            _reloadAttributes.Clicked += async (_, _) => await RunTrainingActionAsync(_reloadAttributes, ReloadAttributesAsync);
            body.Add(_reloadAttributes);
        }
        _skills = NativeTheme.WithColors(new Picker
        {
            Title = Text(IsAttribute ? "Select the exact saved attribute" : IsSkillGroup ? "Select the exact saved skill group" : IsKnowledge ? "Select the exact knowledge or language target" : "Select the exact saved active skill"),
            AutomationId = IsAttribute ? "sr5-training-completion-attribute" : IsSkillGroup ? "sr5-training-completion-group" : IsKnowledge ? "sr5-training-completion-knowledge" : "sr5-training-completion-skill",
            SelectedIndex = -1, MinimumHeightRequest = 52,
            BackgroundColor = NativeTheme.Surface, TextColor = NativeTheme.Text
        }, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty, global::Microsoft.Maui.Controls.Picker.TextColorProperty);
        if (IsKnowledge) AddKnowledgeInputs(body);
        body.Add(_skills);
        // Keep the entire pasted date for exact ISO validation before review.
        _date = Input("date", "Actual completion game date (YYYY-MM-DD)");
        _gm = Input("gm", "GM confirms completion; explain any change to the planned end", 1024);
        body.Add(_date); body.Add(_gm);
        _review = Button("review", "Review selected advancement", ReviewAsync);
        _apply = Button("apply", "Confirm completion and spend Karma once", ApplyAsync);
        _cancel = Button("cancel", "Cancel advancement review; keep the plan", CancelAsync);
        _recover = Button("recover", "Read original advancement outcome", RecoverAsync);
        body.Add(_review); body.Add(_apply); body.Add(_cancel); body.Add(_recover);
        _status = NativeTheme.Body(string.Empty, NativeTheme.Muted);
        _status.AutomationId = "sr5-training-completion-status";
        body.Add(_status);
        _progress = NativeTheme.WithColors(new ActivityIndicator
        {
            AutomationId = "sr5-training-completion-progress", Color = NativeTheme.Text,
            WidthRequest = 24, HeightRequest = 24
        }, global::Microsoft.Maui.Controls.ActivityIndicator.ColorProperty);
        _progressMessage = NativeTheme.Body(string.Empty, NativeTheme.Muted);
        _progressMessage.AutomationId = "sr5-training-completion-progress-message";
        _progressRow = new HorizontalStackLayout { Padding = new Thickness(20, 4), Spacing = 8 };
        _progressRow.Add(_progress);
        _progressRow.Add(_progressMessage);
        var layout = new Grid { RowDefinitions = { new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star) } };
        layout.Add(_progressRow, 0, 0);
        layout.Add(new ScrollView { Content = body }, 0, 1);
        Content = layout;
        Refresh();
    }

    private static Entry Input(string id, string placeholder, int maximum = int.MaxValue) => NativeTheme.WithColors(new Entry
    {
        AutomationId = "sr5-training-completion-" + id, Placeholder = Text(placeholder), MaxLength = maximum,
        MinimumHeightRequest = 52, BackgroundColor = NativeTheme.Surface, TextColor = NativeTheme.Text
    }, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty, global::Microsoft.Maui.Controls.Entry.TextColorProperty);

    private Task RunTrainingActionAsync(Button source, Func<Task> action)
    {
        // A navigation push can cover the review before OnDisappearing runs.
        // Guard admission only. An admitted save still needs to record its outcome.
        long appearance = CaptureAppearanceGeneration();
        bool IsCurrentReview() => IsCurrentAppearanceGeneration(appearance)
            && Navigation.ModalStack.Count == 0
            && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this);

        if (!IsCurrentReview() || !source.IsVisible || !source.IsEnabled)
            return Task.CompletedTask;
        return RunAsync(() => IsCurrentReview() ? action() : Task.CompletedTask);
    }

    private Button Button(string id, string label, Func<Task> action)
    {
        var button = NativeTheme.PrimaryButton(Text(label));
        button.AutomationId = "sr5-training-completion-" + id;
        button.Clicked += async (_, _) => await RunTrainingActionAsync(button, async () =>
        {
            if ((_receiptOnly && id != "recover") || _busy || _loadingAppearance != 0 || !EntryCurrent()) { Refresh(); return; }
            _progressMessage.Text = Text(id switch
            {
                "apply" => "Saving the advancement…",
                "recover" => "Checking the saved advancement…",
                "cancel" => "Cancelling the review…",
                "quote" => "Checking the learning cost…",
                _ => "Preparing the advancement review…"
            });
            _busy = true; Refresh();
            try { RequireEntry(); await action(); }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                _attempted = true;
                _status.Text = Text("This review could not finish. Reopen training to read the original outcome. Do not repeat advancement from another screen.");
            }
            finally { _busy = false; Refresh(); }
        });
        return button;
    }

    private bool EntryCurrent()
    {
        if (!MatchesEntry()) _expired = true;
        return !_expired;
    }

    private bool MatchesEntry()
    {
        var state = Coordinator.State;
        return _entryOwner is { IsValid: true } owner && state.DisplayOwnerContext == owner
            && Coordinator.CaptureAfterRunRewardBinding(Guid.Empty).ActivationGeneration == _entryActivation
            && owner.Owner.NormalizedValue == _plan.OwnerId && state.WorkspaceId?.Value == _plan.Binding.WorkspaceId
            && (!_receiptOnly || (state.ContentRevision == _receiptRevision && state.SavedRevision == _receiptSavedRevision
                && !state.IsDirty));
    }

    protected override void OnAppearing()
    {
        _outcomeRead?.Cancel();
        Coordinator.Changed -= OnTrainingContextChanged;
        Coordinator.Changed += OnTrainingContextChanged;
        Refresh();
        base.OnAppearing();
    }

    protected override void OnDisappearing()
    {
        _attributeReloadLifetime?.Cancel();
        _attributeCheckLifetime?.Cancel();
        _outcomeRead?.Cancel();
        Coordinator.Changed -= OnTrainingContextChanged;
        base.OnDisappearing();
    }

    private void OnTrainingContextChanged(object? sender, EventArgs args)
    {
        if (MatchesEntry()) return;
        void ClosePreviousRunner()
        {
            _expired = true;
            Refresh();
        }
        if (Dispatcher.IsDispatchRequired) Dispatcher.Dispatch(ClosePreviousRunner);
        else ClosePreviousRunner();
    }

    private void RequireEntry()
    {
        if (!EntryCurrent()) throw new InvalidOperationException("The training owner or runner changed.");
    }

    protected override Task InitializeForAppearanceAsync(CancellationToken token)
        => _receiptOnly ? Task.CompletedTask : base.InitializeForAppearanceAsync(token);

    protected override async Task PrepareForAppearanceRefreshAsync(CancellationToken cancellationToken)
    {
        if (!EntryCurrent()) { Refresh(); return; }
        long appearance = CaptureAppearanceGeneration();
        _loadingAppearance = appearance;
        _progressMessage.Text = Text("Loading saved training…");
        Refresh();
        try
        {
            if (IsAttribute && _plan.AttributeAdvancement is not null)
            {
                await CheckAttributeOutcomeAsync(cancellationToken);
                return;
            }
            await LoadAsync(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (!EntryCurrent()) return;
            if (_plan.Advancement is not null || _plan.AttributeAdvancement is not null
                || _plan.SkillGroupAdvancement is not null || _plan.KnowledgeAdvancement is not null)
                await RecoverAsync();
        }
        finally
        {
            if (_loadingAppearance == appearance) { _loadingAppearance = 0; Refresh(); }
        }
    }

    // All four subjects share one journal lock. Keep waits off the UI thread.
    // Once Apply has durably recorded a resolution it may still link its receipt
    // after Back. An ordinary load or recovery tap belongs to just one appearance.
    private async Task<bool> ReadTrainingPlanAsync(CancellationToken token = default, bool completingApply = false)
    {
        RequireEntry();
        long appearance = CaptureAppearanceGeneration();
        if (!completingApply && !IsCurrentAppearanceGeneration(appearance)) return false;
        var issued = _plan;
        var selection = Coordinator.CaptureAfterRunRewardBinding(Guid.Empty);
        var plan = await Task.Run(() => _plans.Read(issued.OwnerId, issued.Binding.WorkspaceId)
            .Single(p => p.OperationId == issued.OperationId), token);
        token.ThrowIfCancellationRequested();
        if (!completingApply && !IsCurrentAppearanceGeneration(appearance)) return false;
        RequireEntry();
        var current = Coordinator.CaptureAfterRunRewardBinding(Guid.Empty);
        if (!ReferenceEquals(_plan, issued)) return false;
        if (selection.ActivationGeneration != current.ActivationGeneration
            || selection.ContentRevision != current.ContentRevision || selection.SavedRevision != current.SavedRevision
            || plan.Subject != issued.Subject || plan.Phase != issued.Phase || plan.Binding != issued.Binding
            || plan.StartsOn != issued.StartsOn || plan.EndsBefore != issued.EndsBefore
            || plan.Goal != issued.Goal || plan.SchedulingAuthority != issued.SchedulingAuthority)
        {
            _expired = true;
            Refresh();
            return false;
        }
        _plan = plan;
        return true;
    }

    private async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        if (IsAttribute) { await LoadAttributeAsync(cancellationToken); return; }
        if (IsSkillGroup) { await LoadSkillGroupAsync(cancellationToken); return; }
        if (IsKnowledge) { await LoadKnowledgeSkillAsync(cancellationToken); return; }
        if (!await ReadTrainingPlanAsync(cancellationToken)) return;
        var presenter = new GuardedPresenter(new RunnerSessionSr5CareerActiveSkillPresenter(Coordinator), RequireEntry);
        _editor = await presenter.LoadActiveSkillsAsync(cancellationToken);
        var load = await new RunnerSessionSr5DowntimeCalendarAuthority(Coordinator).LoadAsync(cancellationToken);
        RequireEntry();
        if (_editor is null || !load.IsReady || load.Binding is null
            || load.Binding.WorkspaceId != _editor.WorkspaceId.Value
            || load.Binding.WorkspaceRevision != _editor.ContentRevision)
            throw new InvalidOperationException("The exact saved skill and rule environment are unavailable.");
        _binding = load.Binding;
        _skillAuthority = new Sr5CareerLiveReviewedCheckpointAuthority(
            _localOwner, _editor, () => presenter.Binding, EntryCurrent);
        _checkpoints = Sr5CareerDraftCheckpointStore.CreateDefault(_skillAuthority);
        _career = new Sr5CareerActiveSkillCoordinator(presenter, _skillAuthority);
        _skills.ItemsSource = _editor.Skills.Select(s => $"{s.Name} · {s.TotalBaseRating} → {s.TotalBaseRating + 1} · {s.KarmaCost} Karma · {s.Identity.SkillId:D}").ToArray();
        _skills.SelectedIndex = -1; // A player must select; never infer from the free-text plan.
        Refresh();
    }

    private bool CleanRevision(Sr5CareerWizardBinding binding) => EntryCurrent()
        && Coordinator.State.ContentRevision == binding.WorkspaceRevision
        && Coordinator.State.SavedRevision == binding.SavedRevision
        && !Coordinator.State.IsDirty && string.IsNullOrWhiteSpace(Coordinator.State.Error);

    private async Task<bool> CanPrepareTrainingReviewAsync(Sr5CareerWizardBinding binding)
    {
        long appearance = CaptureAppearanceGeneration();
        if (!IsCurrentAppearanceGeneration(appearance)) return false;
        var fresh = await new RunnerSessionSr5DowntimeCalendarAuthority(Coordinator).LoadAsync();
        if (!IsCurrentAppearanceGeneration(appearance)) return false;
        RequireEntry();
        if (!fresh.IsReady || fresh.Binding != binding || _binding != binding || !CleanRevision(binding))
            throw new InvalidOperationException("The saved revision changed; reopen the review.");
        return true;
    }

    private async Task ReviewAsync()
    {
        if (!DateOnly.TryParseExact(_date.Text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
        {
            _status.Text = Text("Enter the completion game date exactly as YYYY-MM-DD (for example 2080-01-08). Correct the full value before reviewing.");
            return;
        }
        if (IsAttribute) { await ReviewAttributeAsync(); return; }
        if (IsSkillGroup) { await ReviewSkillGroupAsync(); return; }
        if (IsKnowledge) { await ReviewKnowledgeSkillAsync(); return; }
        if (_plan.Advancement is not null || _editor is null || _binding is null || !CleanRevision(_binding)) return;
        if (_skills.SelectedIndex < 0 || _skills.SelectedIndex >= _editor.Skills.Count
            || !DateOnly.TryParseExact(_date.Text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            || date < _plan.StartsOn || date.Year > CharacterCareerCalendarRules.FirstWeekMaximumYear
            || string.IsNullOrWhiteSpace(_gm.Text))
        {
            _status.Text = Text("Select a saved skill, enter a game date on or after the planned start, and record the GM's completion decision (including any changed end date).");
            return;
        }
        var target = _editor.Skills[_skills.SelectedIndex];
        string gmDecision = _gm.Text.Trim();
        var binding = _binding;
        if (!await CanPrepareTrainingReviewAsync(binding)) return;
        if (!Sr5CareerActiveSkillDraft.TryCreate(_editor, target, _localOwner.CurrentOwnerId,
            Guid.NewGuid(), date.ToDateTime(TimeOnly.MinValue), out var draft, out var blocker))
        { _status.Text = Text(blocker); return; }
        var checkpoint = Sr5CareerDraftCheckpoint.FromDraft(draft);
        if (_checkpoints!.TryRead(out _, out var existingBlocker))
        { _status.Text = Text("Finish or cancel the existing Career skill review before linking this plan."); return; }
        if (!string.IsNullOrWhiteSpace(existingBlocker)) throw new InvalidOperationException(existingBlocker);
        // Persist the reference before creating a Career checkpoint. An interrupted link is
        // recoverable by its original action identity; missing checkpoints are never replayed.
        var link = new Sr5TrainingAdvancementLink(binding, checkpoint, date, gmDecision);
        _plan = _plans.Link(_plan, _plan.OwnerId, _plan.Binding.WorkspaceId, link);
        if (!_checkpoints!.TryCreate(checkpoint, out _, out blocker))
        { _attempted = true; _status.Text = Text(blocker); return; }
        _attempted = false;
        _status.Text = Text("Review the selected skill and frozen costs. Cancel leaves the training plan and character unchanged. Confirm applies the ordinary advancement once.");
    }

    private bool ReadMatching(out Sr5CareerDraftCheckpoint checkpoint)
        => ReadMatching(out checkpoint, out _);

    private bool ReadMatching(out Sr5CareerDraftCheckpoint checkpoint, out Sr5CareerActiveSkillReceipt? receipt)
    {
        checkpoint = null!;
        receipt = null;
        if (_checkpoints is null || _plan.Advancement is not { } link) return false;
        bool found = _checkpoints.TryRead(out var current, out var original, out var blocker);
        if (!string.IsNullOrWhiteSpace(blocker)) throw new InvalidOperationException(blocker);
        if (!found) return false;
        // Compare all immutable reviewed fields, not just the action GUID.
        if ((current with { Phase = link.Checkpoint.Phase, Version = link.Checkpoint.Version }) != link.Checkpoint)
            return false;
        checkpoint = current;
        receipt = original;
        return true;
    }

    private async Task ApplyAsync()
    {
        if (IsAttribute) { await ApplyAttributeAsync(); return; }
        if (IsSkillGroup) { await ApplySkillGroupAsync(); return; }
        if (IsKnowledge) { await ApplyKnowledgeSkillAsync(); return; }
        if (_attempted || _plan.Advancement is not { Receipt: null } link || _editor is null) return;
        _attempted = true;
        if (!CleanRevision(link.Binding)) throw new InvalidOperationException("The reviewed revision changed.");
        var fresh = await new RunnerSessionSr5DowntimeCalendarAuthority(Coordinator).LoadAsync();
        RequireEntry();
        if (!fresh.IsReady || fresh.Binding != link.Binding || !CleanRevision(link.Binding)
            || !ReadMatching(out var reviewed) || reviewed.Phase != Sr5CareerCheckpointPhase.Reviewed
            || !reviewed.TryResume(_editor, out var draft, out _))
            throw new InvalidOperationException("The frozen skill review no longer owns this revision.");
        if (!_checkpoints!.TryBeginApply(Sr5CareerCheckpointCas.From(reviewed), out var applying, out var blocker))
            throw new InvalidOperationException(blocker);
        var result = await _career!.ApplyAsync(draft, applying, _checkpoints);
        RequireEntry();
        if (result.Status == Sr5CareerApplyStatus.OutcomeUnknown)
        { _status.Text = Text(result.Message); return; }
        if (!_checkpoints.TryRecordAuthoritativeResolution(Sr5CareerCheckpointCas.From(applying), result.Resolution, out _, out blocker))
            throw new InvalidOperationException(blocker);
        await ReadOriginalOutcomeAsync(completingApply: true);
    }

    private async Task RecoverAsync()
    {
        if (IsAttribute) { await CheckAttributeOutcomeAsync(recover: true); return; }

        // Only a read belongs to this appearance. An issued Apply calls the
        // settlement path directly so it can still record its original receipt.
        using var read = new CancellationTokenSource();
        var previous = _outcomeRead;
        _outcomeRead = read;
        previous?.Cancel();
        try { await ReadOriginalOutcomeAsync(completingApply: false, token: read.Token); }
        catch (Exception error) when (error is not OutOfMemoryException && read.IsCancellationRequested)
        {
            // A retired lookup can fail even when the presenter ignores cancellation.
        }
        finally
        {
            if (ReferenceEquals(_outcomeRead, read)) _outcomeRead = null;
        }
    }

    private async Task ReadOriginalOutcomeAsync(bool completingApply, CancellationToken token = default)
    {
        if (IsSkillGroup) { await RecoverSkillGroupAsync(completingApply, token); return; }
        if (IsKnowledge) { await RecoverKnowledgeSkillAsync(completingApply, token); return; }
        if (!await ReadTrainingPlanAsync(token, completingApply)) return;
        if (_plan.Advancement is not { } link || _career is null || _skillAuthority is not { } live) return;
        var plan = _plan;
        var career = _career;
        var checkpoints = _checkpoints;
        live.Remember(null);
        bool retained = ReadMatching(out var checkpoint, out var original);
        Sr5VerifiedSkillHistory? history = null;
        if (retained && checkpoint.Phase is (Sr5CareerCheckpointPhase.Applying or Sr5CareerCheckpointPhase.Applied)
            && checkpoint.ExpectedContentRevision < long.MaxValue
            && Coordinator.State.ContentRevision > checkpoint.ExpectedContentRevision + 1)
        {
            long appearance = CaptureAppearanceGeneration();
            history = await career.ObserveHistoryAsync(Coordinator.VerifySavedActiveSkillAsync,
                checkpoint, original ?? link.Receipt, token);
            if (token.IsCancellationRequested || !IsCurrentAppearanceGeneration(appearance)
                || !ReferenceEquals(_plan, plan) || !ReferenceEquals(_career, career)
                || !ReferenceEquals(_checkpoints, checkpoints)) return;
            RequireEntry();
            if (live != _skillAuthority || history is null || !history.Matches(checkpoint)
                || link.Receipt is not null && history.Resolution.Receipt != link.Receipt
                || !ReadMatching(out var latest, out var currentReceipt)
                || latest != checkpoint || currentReceipt != original)
            {
                _attempted = true;
                _status.Text = Text("The purchase result is unknown. Check the saved result again. The purchase will not be repeated.");
                return;
            }
            live.Remember(history);
        }
        if (link.Receipt is not null)
        {
            AcknowledgeLinkedReceipt(link);
            _status.Text = Text("Original saved advancement linked. This receipt is historical; it does not assert the runner's current rating.");
            return;
        }
        // Reviewed is the ordinary workflow's pre-mutation state. Resume its exact
        // frozen review without invoking the expense *editor*, which legitimately
        // has no editable row for runners with no previous Karma expenses.
        if (retained && checkpoint.Phase == Sr5CareerCheckpointPhase.Reviewed)
        {
            _attempted = _binding != link.Binding || !CleanRevision(link.Binding)
                || _editor is null || !checkpoint.TryResume(_editor, out _, out _);
            _status.Text = Text(_attempted ? "The saved runner changed. This frozen review cannot apply."
                : "Original reviewed skill restored. Confirm once or cancel; nothing has been charged.");
            return;
        }
        var resolution = history?.Resolution ?? await career.ResolveAsync(retained ? checkpoint : link.Checkpoint, token);
        if (!completingApply && (token.IsCancellationRequested || !ReferenceEquals(_plan, plan)
            || !ReferenceEquals(_career, career) || !ReferenceEquals(_checkpoints, checkpoints)
            || !ReferenceEquals(_skillAuthority, live))) return;
        RequireEntry();
        if (resolution.Status == Sr5CareerRecoveryStatus.OutcomeUnknown)
        { _attempted = true; _status.Text = Text(resolution.Message); return; }
        if (retained && checkpoint.Phase == Sr5CareerCheckpointPhase.Applying)
        {
            if (!_checkpoints!.TryRecordAuthoritativeResolution(Sr5CareerCheckpointCas.From(checkpoint), resolution, out checkpoint, out var blocker))
                throw new InvalidOperationException(blocker);
        }
        if (resolution.Receipt is { } receipt)
        {
            if (history is not null && live.HistoricalResult(checkpoint) != resolution)
                throw new InvalidOperationException("The saved advancement context changed.");
            // Save/read back the original receipt before acknowledging the shared Career checkpoint.
            _plan = _plans.Link(_plan, _plan.OwnerId, _plan.Binding.WorkspaceId, link with { Receipt = receipt });
            AcknowledgeLinkedReceipt(_plan.Advancement!);
            _attempted = true;
            _status.Text = Text("Skill advancement and Karma expense saved with the character. Original receipt linked to this device-local training plan.");
        }
        else
        {
            _attempted = !retained || checkpoint.Phase != Sr5CareerCheckpointPhase.Reviewed;
            _status.Text = Text(retained ? "No advancement was saved. Review the original selection before confirming or cancelling."
                : "No advancement was saved, but its checkpoint is missing. Cancel this review and select again; no operation was replayed.");
        }
    }

    private bool ConfirmLinkedReceipt() =>
        EntryCurrent() && _plans.HasLinkedReceipt(_plan) && EntryCurrent();

    private void AcknowledgeLinkedReceipt(Sr5TrainingAdvancementLink link)
    {
        if (!ReadMatching(out var current) || current.Phase != Sr5CareerCheckpointPhase.Applied) return;
        var currentReceipt = RunnerSessionSr5CareerActiveSkillPresenter.CaptureReceiptContext(Coordinator, link.Receipt!,
            () => _skillAuthority?.HistoricalResult(current)?.Receipt == link.Receipt);
        if (!_checkpoints!.TryDeleteApplied(Sr5CareerCheckpointCas.From(current), link.Receipt!,
                out var blocker, ConfirmLinkedReceipt, () => EntryCurrent() && currentReceipt()))
            throw new InvalidOperationException(blocker);
    }

    private async Task CancelAsync()
    {
        if (IsAttribute) { await CancelAttributeAsync(); return; }
        if (IsSkillGroup) { await CancelSkillGroupAsync(); return; }
        if (IsKnowledge) { await CancelKnowledgeSkillAsync(); return; }
        if (_plan.Advancement is not { Receipt: null } link || _career is null) return;
        bool retained = ReadMatching(out var current);
        if (retained && current.Phase == Sr5CareerCheckpointPhase.Reviewed)
        {
            // Reuse ordinary Career cancellation: its CAS, authenticated owner,
            // exact clean revision and shared mutation-owner guard prevent races.
            if (!_checkpoints!.TryDeleteReviewed(Sr5CareerCheckpointCas.From(current), out var reviewedBlocker))
                throw new InvalidOperationException(reviewedBlocker);
            await ClearCancelledLinkAsync();
            return;
        }
        var resolution = await _career.ResolveAsync(retained ? current : link.Checkpoint);
        RequireEntry();
        if (resolution.Status != Sr5CareerRecoveryStatus.NotAppliedVerified)
        { _status.Text = Text("This operation cannot be cancelled until its original outcome is resolved."); return; }
        if (retained)
        {
            if (current.Phase == Sr5CareerCheckpointPhase.Applying
                && !_checkpoints!.TryRecordAuthoritativeResolution(Sr5CareerCheckpointCas.From(current), resolution, out current, out _))
                throw new InvalidOperationException("The interrupted operation must be resolved first.");
            if (!_checkpoints!.TryDeleteReviewed(Sr5CareerCheckpointCas.From(current), out var blocker))
                throw new InvalidOperationException(blocker);
        }
        await ClearCancelledLinkAsync();
    }

    private async Task ClearCancelledLinkAsync()
    {
        _plan = _plans.Link(_plan, _plan.OwnerId, _plan.Binding.WorkspaceId, null);
        _attempted = false;
        await LoadAsync();
        _status.Text = Text("Advancement review cancelled. Training plan retained; rating and Karma unchanged.");
    }

    protected override void Refresh()
    {
        if (_summary is null || _progress is null) return;
        if (!EntryCurrent())
        {
            _progress.IsRunning = false;
            if (Content?.AutomationId != "sr5-training-completion-expired")
            {
                Title = Text("Training");
                var notice = NativeTheme.Body(Text("The account or runner changed. Open Downtime on the runner you want to train."));
                notice.AutomationId = "sr5-training-completion-expired";
                notice.Margin = new Thickness(20);
                Content = notice;
            }
            return;
        }
        bool working = _busy || _loadingAppearance != 0;
        _form.IsEnabled = !working;
        _progressRow.IsVisible = working;
        _progress.IsRunning = working;
        if (IsAttribute) { RefreshAttribute(); return; }
        if (IsSkillGroup) { RefreshSkillGroup(); return; }
        if (IsKnowledge) { RefreshKnowledgeSkill(); return; }
        var link = _plan.Advancement;
        _summary.Text = $"{_plan.Goal}\n{_plan.StartsOn:yyyy-MM-dd} to {_plan.EndsBefore:yyyy-MM-dd} (end exclusive)\n{_plan.SchedulingAuthority}";
        if (link is not null)
        {
            var c = link.Checkpoint;
            _summary.Text += $"\n{c.SkillName}: {c.PreviousRating} → {c.TargetRating}\nKarma cost: {-c.ExpenseAmount}; saved Karma: {c.SavedKarma}\nCompletion game date: {link.CompletedOn:yyyy-MM-dd}\nGM decision: {link.GmDecision}";
            if (link.Receipt is not null)
                _summary.Text += "\n" + PhoneStrings.Get("TrainingApplied", "Training saved.");
        }
        bool ready = EntryCurrent() && !_busy && _editor is not null;
        _skills.IsVisible = _date.IsVisible = _gm.IsVisible = link is null;
        _review.IsVisible = link is null;
        _review.IsEnabled = ready && link is null && _binding is not null && CleanRevision(_binding);
        _apply.IsVisible = _cancel.IsVisible = link is { Receipt: null };
        _apply.IsEnabled = ready && !_attempted && link is { Receipt: null } && CleanRevision(link.Binding);
        _cancel.IsEnabled = ready;
        _recover.IsVisible = link is not null;
        _recover.IsEnabled = ready;
        if (_expired) _status.Text = Text("The account or runner changed. Reopen training from the intended runner.");
    }

    private sealed class GuardedPresenter(ISr5CareerActiveSkillPresenter inner, Action require) : ISr5CareerActiveSkillPresenter
    {
        public Sr5CareerRunnerBinding Binding { get { require(); return inner.Binding; } }
        public async Task<CareerActiveSkillAdvanceEditorState?> LoadActiveSkillsAsync(CancellationToken token)
        { require(); var result = await inner.LoadActiveSkillsAsync(token); require(); return result; }
        public async Task<CareerKarmaExpenseEditorState?> LoadKarmaExpensesAsync(CancellationToken token)
        { require(); var result = await inner.LoadKarmaExpensesAsync(token); require(); return result; }
        public Task<bool> ApplyAndSaveAsync(CareerActiveSkillAdvanceRequest request, CancellationToken token)
        { require(); return inner.ApplyAndSaveAsync(request, token); }
    }
}
