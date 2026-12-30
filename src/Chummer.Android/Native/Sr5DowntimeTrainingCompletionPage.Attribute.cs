using System.Globalization;
using System.Text.Json;
using Chummer.Contracts.Characters;
using Chummer.Presentation.Overview;
using static Chummer.Android.Native.Sr5CareerFlowStrings;

namespace Chummer.Android.Native;

public sealed partial class Sr5DowntimeTrainingCompletionPage
{
    private readonly Button? _reloadAttributes;
    private CancellationTokenSource? _attributeReloadLifetime;
    private bool _attributeLoadFailed;

    private bool IsAttribute => _plan.Subject == Sr5TrainingSubject.Attribute;
    private CareerAttributeAdvanceEditorState? _attributeEditor;
    private Sr5CareerAttributeCheckpointStore? _attributeCheckpoints;
    private Sr5CareerAttributeCoordinator? _attributeCareer;

    private async Task LoadAttributeAsync(CancellationToken token)
    {
        if (!await ReadTrainingPlanAsync(token)) return;
        var presenter = new GuardedAttributePresenter(new RunnerSessionSr5CareerAttributePresenter(Coordinator), RequireEntry);
        CareerAttributeAdvanceEditorState? editor = null;
        Sr5DowntimeCalendarPhoneLoadResult load = new(null, null, null);
        try
        {
            // Share only this read invocation's immutable evaluation. Each display read
            // still admits the original owner, live document and retained rule sources;
            // Calendar keeps its before/after authority checks. No mutation uses this scope.
            await Coordinator.ObserveSr5CareerWizardDisplayAsync(async readToken =>
            {
                editor = await presenter.LoadAttributesAsync(readToken);
                if (editor is null) return false;
                load = await new RunnerSessionSr5DowntimeCalendarAuthority(Coordinator).LoadAsync(readToken);
                return true;
            }, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // A denied child also retires the enclosing observation. Keep its typed
            // refusal, but never accept a result after the enclosing guard failed.
            load = new(null, null, load.Blocker);
        }
        RequireEntry();
        token.ThrowIfCancellationRequested();
        string? failure = AttributeLoadFailure(editor, load,
            load.Binding is { } binding && CleanRevision(binding));
        if (failure is not null)
        {
            _attributeEditor = null;
            _attributeCareer = null;
            _attributeCheckpoints = null;
            _binding = null;
            _skills.ItemsSource = Array.Empty<string>();
            _skills.SelectedIndex = -1;
            _attributeLoadFailed = true;
            _status.Text = failure;
            Refresh();
            return;
        }
        if (_attributeLoadFailed) _status.Text = string.Empty;
        _attributeLoadFailed = false;
        _attributeEditor = editor!;
        _binding = load.Binding!;
        var owner = new GuardedAttributeAuthority(new Sr5CareerAttributeLiveCheckpointAuthority(
            _localOwner, _attributeEditor, () => presenter.Binding, Coordinator), EntryCurrent);
        _attributeCheckpoints = Sr5CareerAttributeCheckpointStore.CreateDefault(owner);
        _attributeCareer = new Sr5CareerAttributeCoordinator(presenter, owner);
        _skills.ItemsSource = Sr5CareerAttributeChoices.ForPicker(_attributeEditor).Select(q =>
            $"{q.DisplayName} · {q.EffectiveValue} → {q.TargetValue} · "
            + (q.KarmaCost >= 0 ? $"{q.KarmaCost} Karma" : Text("Cost unavailable"))
            + $" · {q.Identity.Abbreviation}:{q.Identity.Kind}"
            + (q.CanAdvance ? string.Empty : " · " + Sr5CareerAttributeDraft.BlockerText(q.Blocker))).ToArray();
        _skills.SelectedIndex = -1; // Free text is never interpreted as a saved attribute identity.
        Refresh();
    }

    internal static string? AttributeLoadFailure(CareerAttributeAdvanceEditorState? editor,
        Sr5DowntimeCalendarPhoneLoadResult load, bool currentBinding)
    {
        if (editor is null)
            return Text("Your training plan is saved. Saved attributes could not be read. Check this runner's attributes and rules in Career, then reload here.");
        if (load.Editor is null || load.Blocker is not null)
        {
            // Only fixed authority refusals become product copy. Never render arbitrary
            // provider, exception, account, path or document text from a failed read.
            string reason = load.Blocker switch
            {
                "Downtime requires one clean, saved SR5 Career runner revision." =>
                    Text("Save this SR5 Career runner and resolve any pending changes first."),
                "The runner changed while the typed Downtime Calendar was projected." =>
                    Text("The runner changed while the calendar was loading. Reopen training from the current runner."),
                "The typed Downtime Calendar projection did not match its exact runtime, source, and content authority." =>
                    Text("The calendar's saved rules could not be verified. Reopen this runner to reload its saved rules."),
                _ => Text("Reopen Downtime to check the calendar, then reload here.")
            };
            return Text("Your training plan is saved. Saved attributes are available, but the calendar could not be read.") + " " + reason;
        }
        if (load.Binding is null)
            return Text("Your training plan is saved. The calendar could not be tied to this saved runner. Reopen Downtime from this runner, then reload here.");
        if (load.Binding.WorkspaceId != editor.WorkspaceId.Value
            || load.Binding.WorkspaceRevision != editor.ContentRevision)
            return Text("Your training plan is saved. Saved attributes and calendar belong to different runner revisions. Reopen training from the current runner, then reload here.");
        if (!currentBinding)
            return Text("Your training plan is saved. The saved runner changed while training was loading. Save any pending changes and reopen training from this runner.");
        return null;
    }

    private async Task ReloadAttributesAsync()
    {
        if (!_attributeLoadFailed || _busy || _loadingAppearance != 0 || !EntryCurrent()) return;
        using var lifetime = new CancellationTokenSource();
        _attributeReloadLifetime = lifetime;
        _progressMessage.Text = Text("Loading saved attributes…");
        _busy = true;
        Refresh();
        try
        {
            await LoadAttributeAsync(lifetime.Token);
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        finally
        {
            _attributeReloadLifetime = null;
            _busy = false;
            Refresh();
        }
    }

    private async Task ReviewAttributeAsync()
    {
        if (_plan.AttributeAdvancement is not null || _attributeEditor is null || _binding is null || !CleanRevision(_binding)) return;
        var choices = Sr5CareerAttributeChoices.ForPicker(_attributeEditor);
        if (_skills.SelectedIndex < 0 || _skills.SelectedIndex >= choices.Count
            || !DateOnly.TryParseExact(_date.Text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            || date < _plan.StartsOn || date.Year > CharacterCareerCalendarRules.FirstWeekMaximumYear
            || string.IsNullOrWhiteSpace(_gm.Text))
        {
            _status.Text = Text("Select a saved attribute, enter a game date on or after the planned start, and record the GM's completion decision (including any changed end date).");
            return;
        }
        var target = choices[_skills.SelectedIndex];
        string gmDecision = _gm.Text.Trim();
        var binding = _binding;
        if (!await CanPrepareTrainingReviewAsync(binding)) return;
        if (!Sr5CareerAttributeDraft.TryCreate(_attributeEditor, target,
            _localOwner.CurrentOwnerId, Guid.NewGuid(), date.ToDateTime(TimeOnly.MinValue), out var draft, out var blocker))
        { _status.Text = Text(blocker); return; }
        var checkpoint = Sr5CareerAttributeCheckpoint.FromDraft(draft);
        if (_attributeCheckpoints!.TryRead(out _, out var existingBlocker))
        { _status.Text = Text("Finish or cancel the existing Career attribute review before linking this plan."); return; }
        if (!string.IsNullOrWhiteSpace(existingBlocker)) throw new InvalidOperationException(existingBlocker);
        // Link before creating the ordinary checkpoint; recovery never creates a replacement action.
        _plan = _plans.LinkAttribute(_plan, _plan.OwnerId, _plan.Binding.WorkspaceId,
            new(binding, checkpoint, date, gmDecision));
        if (!_attributeCheckpoints.TryCreate(checkpoint, out _, out blocker))
        { _attempted = true; _status.Text = Text(blocker); return; }
        _attempted = false;
        _status.Text = Text("Review the selected attribute and Core costs. Cancel keeps the plan and character unchanged. Confirm applies the ordinary advancement once.");
    }

    private bool ReadMatchingAttribute(out Sr5CareerAttributeCheckpoint checkpoint, bool readOnly = false)
    {
        checkpoint = null!;
        if (_attributeCheckpoints is null || _plan.AttributeAdvancement is not { } link) return false;
        Sr5CareerAttributeCheckpoint current;
        string blocker;
        bool found = readOnly ? _attributeCheckpoints.TryReadForDisplay(out current, out blocker)
            : _attributeCheckpoints.TryRead(out current, out blocker);
        if (!string.IsNullOrWhiteSpace(blocker)) throw new InvalidOperationException(blocker);
        if (!found || JsonSerializer.Serialize(current with { Phase = link.Checkpoint.Phase, Version = link.Checkpoint.Version })
            != JsonSerializer.Serialize(link.Checkpoint))
            return false;
        checkpoint = current;
        return true;
    }

    private async Task ApplyAttributeAsync()
    {
        if (_attempted || _plan.AttributeAdvancement is not { Receipt: null } link || _attributeEditor is null) return;
        _attempted = true;
        if (!CleanRevision(link.Binding)) throw new InvalidOperationException("The reviewed revision changed.");
        var fresh = await new RunnerSessionSr5DowntimeCalendarAuthority(Coordinator).LoadAsync();
        RequireEntry();
        if (!fresh.IsReady || fresh.Binding != link.Binding || !CleanRevision(link.Binding)
            || !ReadMatchingAttribute(out var reviewed) || reviewed.Phase != Sr5CareerCheckpointPhase.Reviewed
            || !reviewed.TryResume(_attributeEditor, out var draft, out _))
            throw new InvalidOperationException("The frozen attribute review no longer owns this revision.");
        if (!_attributeCheckpoints!.TryBeginApply(Sr5CareerAttributeCheckpointCas.From(reviewed), out var applying, out var blocker))
            throw new InvalidOperationException(blocker);
        var result = await _attributeCareer!.ApplyAsync(draft, applying, _attributeCheckpoints);
        RequireEntry();
        if (result.Status == Sr5CareerAttributeApplyStatus.OutcomeUnknown)
        { _status.Text = Text(result.Message); return; }
        if (!_attributeCheckpoints.TryRecordAuthoritativeResolution(Sr5CareerAttributeCheckpointCas.From(applying), result.Resolution, out _, out blocker))
            throw new InvalidOperationException(blocker);
        await RecoverAttributeAsync(completingApply: true);
    }

    private async Task RecoverAttributeAsync(CancellationToken token = default,
        Func<bool>? current = null, bool completingApply = false)
    {
        long appearance = CaptureAppearanceGeneration();
        bool Current() => !token.IsCancellationRequested && (current?.Invoke() ?? true)
            && (completingApply || IsCurrentAppearanceGeneration(appearance));
        if (!Current() || !await ReadTrainingPlanAsync(token, completingApply) || !Current()) return;
        if (_plan.AttributeAdvancement is not { } link || _attributeCareer is null) return;
        var plan = _plan;
        var career = _attributeCareer;
        var checkpoints = _attributeCheckpoints;
        if (link.Receipt is not null)
        {
            AcknowledgeAttributeReceipt(link);
            _status.Text = Text("Original saved advancement linked. This receipt is historical; it does not assert the runner's current rating.");
            return;
        }
        bool retained = ReadMatchingAttribute(out var checkpoint, readOnly: !completingApply);
        if (retained && checkpoint.Phase == Sr5CareerCheckpointPhase.Reviewed)
        {
            _attempted = _binding != link.Binding || !CleanRevision(link.Binding)
                || _attributeEditor is null || !checkpoint.TryResume(_attributeEditor, out _, out _);
            _status.Text = Text(_attempted ? "The saved runner changed. This frozen review cannot apply."
                : "Original reviewed attribute restored. Confirm once or cancel; nothing has been charged.");
            return;
        }
        var resolution = await career.ResolveAsync(retained ? checkpoint : link.Checkpoint, token);
        token.ThrowIfCancellationRequested();
        if (!Current() || !ReferenceEquals(_plan, plan)
            || !ReferenceEquals(_attributeCareer, career) || !ReferenceEquals(_attributeCheckpoints, checkpoints)) return;
        RequireEntry();
        if (resolution.Status == Sr5CareerAttributeRecoveryStatus.OutcomeUnknown)
        { _attempted = true; _status.Text = Text(resolution.Message); return; }
        if (retained && checkpoint.Phase == Sr5CareerCheckpointPhase.Applying
            && !_attributeCheckpoints!.TryRecordAuthoritativeResolution(Sr5CareerAttributeCheckpointCas.From(checkpoint), resolution, out checkpoint, out var blocker))
            throw new InvalidOperationException(blocker);
        if (resolution.Receipt is { } receipt)
        {
            _plan = _plans.LinkAttribute(_plan, _plan.OwnerId, _plan.Binding.WorkspaceId, link with { Receipt = receipt });
            AcknowledgeAttributeReceipt(_plan.AttributeAdvancement!);
            _attempted = true;
            _status.Text = Text("Attribute advancement and Karma expense saved with the character. Original receipt linked to this device-local training plan.");
        }
        else
        {
            _attempted = !retained || checkpoint.Phase != Sr5CareerCheckpointPhase.Reviewed;
            _status.Text = Text(retained ? "No advancement was saved. Review the original selection before confirming or cancelling."
                : "No advancement was saved, but its checkpoint is missing. Cancel this review and select again; no operation was replayed.");
        }
    }

    private static bool HasExactAttributeRecoveryExpense(CareerAttributeAdvanceEditorState editor,
        Sr5CareerAttributeDraft draft, CharacterCareerAttributeAdvanceReceipt receipt)
        => editor.WorkspaceId == draft.WorkspaceId
            // At R+1 the coordinator proves the exact saved target and original
            // resulting balance. Unrelated omitted quotes must not prevent that
            // fresh proof. Later revisions still require a complete projection.
            && (editor.OmittedAttributeCount == 0
                || editor.OmittedAttributeCount > 0 && draft.ExpectedContentRevision < long.MaxValue
                    && editor.ContentRevision == draft.ExpectedContentRevision + 1)
            && editor.OmittedReceiptCount == 0
            && editor.Attributes.Count(q => q.Identity == draft.Quote.Identity) == 1
            && editor.RecoverableReceipts.Count(r => r.TransactionId == draft.Plan.ExpenseId
                || r.ExpenseId == draft.Plan.ExpenseId) == 1
            && editor.RecoverableReceipts.Contains(receipt)
            && Sr5CareerAttributeCoordinator.ReceiptMatchesDraft(draft, receipt);

    private async Task<bool> RecoverLegacyAttributeAsync(Sr5DowntimeTrainingPlan plan,
        Sr5CareerAttributeCheckpoint checkpoint, CharacterCareerAttributeAdvanceReceipt receipt,
        CareerAttributeAdvanceEditorState editor, Func<bool> contextCurrent, CancellationToken token)
    {
        if (plan.AttributeAdvancement is not { } link
            || checkpoint.Phase is not (Sr5CareerCheckpointPhase.Applying or Sr5CareerCheckpointPhase.Applied)
            || link.Receipt is not null
                && (link.Receipt != receipt || checkpoint.Phase != Sr5CareerCheckpointPhase.Applied))
            return false;

        // Keep the plan CAS and the read's owner, selection, revision and appearance
        // fences alive through proof verification, local association and acknowledgement.
        bool Current() => contextCurrent() && _plan.Digest == plan.Digest
            && _plans.Read(plan.OwnerId, plan.Binding.WorkspaceId)
                .Single(p => p.OperationId == plan.OperationId).Digest == plan.Digest
            && contextCurrent();
        void RequireCurrent()
        {
            if (!Current()) throw new InvalidOperationException("The original training recovery changed.");
        }
        RequireCurrent();
        var presenter = new GuardedAttributePresenter(new RunnerSessionSr5CareerAttributePresenter(Coordinator), RequireCurrent);
        var authority = new GuardedAttributeAuthority(new Sr5CareerAttributeLiveCheckpointAuthority(
            _localOwner, editor, () => presenter.Binding, Coordinator), Current);
        var checkpoints = Sr5CareerAttributeCheckpointStore.CreateDefault(authority);
        bool CheckpointCurrent(bool reconcile = false)
        {
            if (!Current()) return false;
            Sr5CareerAttributeCheckpoint retained;
            string readBlocker;
            bool found = reconcile ? checkpoints.TryRead(out retained, out readBlocker)
                : checkpoints.TryReadForDisplay(out retained, out readBlocker);
            return found && string.IsNullOrWhiteSpace(readBlocker)
                && JsonSerializer.Serialize(retained) == JsonSerializer.Serialize(checkpoint) && Current();
        }
        if (!CheckpointCurrent()) return false;
        var resolution = await new Sr5CareerAttributeCoordinator(presenter, authority).ResolveAsync(checkpoint, token);
        token.ThrowIfCancellationRequested();
        if (!CheckpointCurrent() || presenter.LastLoaded is not { } fresh
            || fresh.ContentRevision != editor.ContentRevision
            || !HasExactAttributeRecoveryExpense(fresh, checkpoint.Draft, receipt)
            || resolution.Status != Sr5CareerAttributeRecoveryStatus.AppliedVerified
            || resolution.Receipt != receipt || resolution.WorkspaceId != checkpoint.Draft.WorkspaceId.Value
            || resolution.OwnerId != checkpoint.Draft.OwnerId || resolution.ActionId != checkpoint.Draft.Plan.ExpenseId
            || resolution.CheckpointVersion != checkpoint.Version
            || !Sr5CareerAttributeRecoveryProof.Verifies(checkpoint, resolution))
            return false;

        if (checkpoint.Phase == Sr5CareerCheckpointPhase.Applying
            && !checkpoints.TryRecordAuthoritativeResolution(Sr5CareerAttributeCheckpointCas.From(checkpoint),
                resolution, out checkpoint, out var blocker))
            throw new InvalidOperationException(blocker);
        if (!CheckpointCurrent()) return false;
        // A prior attempt may have durably linked this exact receipt before
        // acknowledgement failed. Resume only its Applied checkpoint; do not relink.
        if (link.Receipt is null)
        {
            plan = _plans.LinkAttribute(plan, plan.OwnerId, plan.Binding.WorkspaceId, link with { Receipt = receipt });
            _plan = plan;
        }
        bool Linked() => Current() && _plans.HasLinkedReceipt(plan) && Current();
        if (!Linked()) return false;
        // Ordinary reads may reconcile a resolved mutation-owner journal. Delay
        // that side effect until independent proof and durable receipt association.
        if (!CheckpointCurrent(reconcile: true)) return false;
        if (!checkpoints.TryDeleteApplied(Sr5CareerAttributeCheckpointCas.From(checkpoint), receipt,
            out var acknowledgementBlocker, Linked))
            throw new InvalidOperationException(acknowledgementBlocker);
        return Linked();
    }

    private void AcknowledgeAttributeReceipt(Sr5TrainingAttributeAdvancementLink link)
    {
        if (ReadMatchingAttribute(out var current) && current.Phase == Sr5CareerCheckpointPhase.Applied
            && !_attributeCheckpoints!.TryDeleteApplied(Sr5CareerAttributeCheckpointCas.From(current), link.Receipt!,
                out var blocker, ConfirmLinkedReceipt))
            throw new InvalidOperationException(blocker);
    }

    private async Task CancelAttributeAsync()
    {
        if (_plan.AttributeAdvancement is not { Receipt: null } link || _attributeCareer is null) return;
        bool retained = ReadMatchingAttribute(out var current);
        if (retained && current.Phase == Sr5CareerCheckpointPhase.Reviewed)
        {
            if (!_attributeCheckpoints!.TryDeleteReviewed(Sr5CareerAttributeCheckpointCas.From(current), out var blocker))
                throw new InvalidOperationException(blocker);
        }
        else
        {
            var resolution = await _attributeCareer.ResolveAsync(retained ? current : link.Checkpoint);
            RequireEntry();
            if (resolution.Status != Sr5CareerAttributeRecoveryStatus.NotAppliedVerified)
            { _status.Text = Text("This operation cannot be cancelled until its original outcome is resolved."); return; }
            if (retained)
            {
                if (current.Phase == Sr5CareerCheckpointPhase.Applying
                    && !_attributeCheckpoints!.TryRecordAuthoritativeResolution(Sr5CareerAttributeCheckpointCas.From(current), resolution, out current, out _))
                    throw new InvalidOperationException("The interrupted operation must be resolved first.");
                if (!_attributeCheckpoints!.TryDeleteReviewed(Sr5CareerAttributeCheckpointCas.From(current), out var blocker))
                    throw new InvalidOperationException(blocker);
            }
        }
        _plan = _plans.LinkAttribute(_plan, _plan.OwnerId, _plan.Binding.WorkspaceId, null);
        _attempted = false;
        await LoadAttributeAsync(CancellationToken.None);
        if (!_attributeLoadFailed)
            _status.Text = Text("Advancement review cancelled. Training plan retained; rating and Karma unchanged.");
    }

    private void RefreshAttribute()
    {
        var link = _plan.AttributeAdvancement;
        _summary.Text = $"{_plan.Goal}\n{_plan.StartsOn:yyyy-MM-dd} to {_plan.EndsBefore:yyyy-MM-dd} (end exclusive)\n{_plan.SchedulingAuthority}";
        if (link is not null)
        {
            var d = link.Checkpoint.Draft;
            var q = d.Quote;
            _summary.Text += "\n" + (NativeTheme.TechnicalDetailsEnabled
                ? Format("Original review: {0} {1} → {2}\nQuoted cost: {3} Karma; expected balance after purchase: {4} Karma\nExpected expense amount: {5} Karma\nTraining plan: {6}\nOriginal expense: {7}",
                    q.DisplayName, q.EffectiveValue, q.TargetValue, q.KarmaCost, d.Plan.SavedCharacterKarma,
                    d.Plan.ExpenseAmount, _plan.OperationId.ToString("D"), d.Plan.ExpenseId.ToString("D"))
                : Format("Reviewed {0} {1} → {2}\nCost {3} Karma · Expected balance {4} Karma",
                    q.DisplayName, q.EffectiveValue, q.TargetValue, q.KarmaCost, d.Plan.SavedCharacterKarma));
            _summary.Text += "\n" + Format("Completion game date: {0}\nGM decision: {1}",
                link.CompletedOn.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), link.GmDecision);
        }
        if (_reloadAttributes is not null)
        {
            _reloadAttributes.IsVisible = _attributeLoadFailed && link is null;
            _reloadAttributes.IsEnabled = _attributeLoadFailed && !_busy && _loadingAppearance == 0;
        }
        bool ready = EntryCurrent() && !_busy && _attributeEditor is not null;
        _skills.IsVisible = _date.IsVisible = _gm.IsVisible = !_attributeLoadFailed && link is null;
        _review.IsVisible = !_attributeLoadFailed && link is null;
        _review.IsEnabled = ready && link is null && _binding is not null && CleanRevision(_binding);
        _apply.IsVisible = _cancel.IsVisible = !_receiptOnly && link is { Receipt: null };
        _apply.IsEnabled = !_receiptOnly && ready && !_attempted && link is { Receipt: null } && CleanRevision(link.Binding);
        _cancel.IsEnabled = !_receiptOnly && ready && !_attributePurchaseSaved;
        _recover.IsVisible = link is not null;
        _recover.Text = _receiptOnly ? Text("Check original purchase") : Text("Check purchase and update training plan");
        _recover.IsEnabled = EntryCurrent() && !_busy && _loadingAppearance == 0;
        if (_expired) _status.Text = Text("The account or runner changed. Reopen training from the intended runner.");
    }

    private sealed class GuardedAttributeAuthority(ISr5CareerAttributeCheckpointAuthority inner, Func<bool> current)
        : ISr5CareerAttributeCheckpointAuthority
    {
        public Guid CurrentOwnerId => current() ? inner.CurrentOwnerId : Guid.Empty;
        public Sr5CareerCheckpointScope? Scope => inner.Scope is { } scope
            ? scope with { IsCurrent = () => current() && scope.IsCurrent() } : null;
        public bool OwnsAccount(Sr5CareerAttributeCheckpoint checkpoint)
            => current() && inner.OwnsAccount(checkpoint);
        public bool MayReconcileResolved(Sr5CareerAttributeCheckpoint checkpoint)
            => current() && inner.MayReconcileResolved(checkpoint);
        public bool OwnsReviewed(Sr5CareerAttributeCheckpoint checkpoint) => current() && inner.OwnsReviewed(checkpoint);
        public bool OwnsCurrentRunner(Sr5CareerAttributeCheckpoint checkpoint) => current() && inner.OwnsCurrentRunner(checkpoint);
        public bool OwnsResolution(Sr5CareerAttributeCheckpoint checkpoint, Sr5CareerAttributeRecoveryStatus status)
            => current() && inner.OwnsResolution(checkpoint, status);
    }

    private sealed class GuardedAttributePresenter(ISr5CareerAttributePresenter inner, Action require) : ISr5CareerAttributePresenter
    {
        public CareerAttributeAdvanceEditorState? LastLoaded { get; private set; }
        public Sr5CareerRunnerBinding Binding { get { require(); return inner.Binding; } }
        public async Task<CareerAttributeAdvanceEditorState?> LoadAttributesAsync(CancellationToken token)
        { require(); var result = await inner.LoadAttributesAsync(token); require(); LastLoaded = result; return result; }
        public Task<bool> ApplyAndSaveAsync(CareerAttributeAdvanceRequest request, CancellationToken token)
        { require(); return inner.ApplyAndSaveAsync(request, token); }
    }
}
