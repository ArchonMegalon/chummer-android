using System.Globalization;
using System.Text.Json;
using Chummer.Contracts.Characters;
using Chummer.Presentation.Overview;
using static Chummer.Android.Native.Sr5CareerFlowStrings;

namespace Chummer.Android.Native;

public sealed partial class Sr5DowntimeTrainingCompletionPage
{
    private CareerKnowledgeSkillAdvanceEditorState? _knowledgeEditor;
    private Sr5CareerKnowledgeSkillCheckpointStore? _knowledgeCheckpoints;
    private Sr5CareerKnowledgeSkillCoordinator? _knowledgeCareer;

    private async Task LoadKnowledgeSkillAsync(CancellationToken token)
    {
        RequireEntry();
        _plan = _plans.Read(_plan.OwnerId, _plan.Binding.WorkspaceId).Single(p => p.OperationId == _plan.OperationId);
        var presenter = new GuardedKnowledgeSkillPresenter(new RunnerSessionSr5CareerKnowledgeSkillPresenter(Coordinator), RequireEntry);
        _knowledgeEditor = await presenter.LoadKnowledgeSkillsAsync(token);
        if (_knowledgeEditor is null)
        {
            _binding = null; _knowledgeCareer = null; _knowledgeCheckpoints = null;
            _status.Text = Text("This installed Career authority cannot load knowledge/language learning or advancement for this saved runner and source environment. The original plan and character are retained.");
            return;
        }
        var load = await new RunnerSessionSr5DowntimeCalendarAuthority(Coordinator).LoadAsync(token);
        RequireEntry();
        if (_knowledgeEditor is null || !load.IsReady || load.Binding is null
            || load.Binding.WorkspaceId != _knowledgeEditor.WorkspaceId.Value
            || load.Binding.WorkspaceRevision != _knowledgeEditor.ContentRevision)
            throw new InvalidOperationException("The exact saved knowledges and rule environment are unavailable.");
        _binding = load.Binding;
        var owner = new GuardedKnowledgeSkillAuthority(new Sr5CareerKnowledgeSkillLiveCheckpointAuthority(
            _localOwner, _knowledgeEditor, () => presenter.Binding), EntryCurrent);
        _knowledgeCheckpoints = Sr5CareerKnowledgeSkillCheckpointStore.CreateDefault(owner);
        _knowledgeCareer = new Sr5CareerKnowledgeSkillCoordinator(presenter, owner);
        SetKnowledgeChoices();
    }

    private async Task ReviewKnowledgeSkillAsync()
    {
        if (_plan.KnowledgeAdvancement is not null || _knowledgeEditor is null || _binding is null || !CleanRevision(_binding)) return;
        if (!TryCompletionDate(out var date)) return;
        var target = _knowledgeChoices[_skills.SelectedIndex];
        string gmDecision = _gm.Text.Trim();
        var binding = _binding;
        if (!await CanPrepareTrainingReviewAsync(binding)) return;
        if (!Sr5CareerKnowledgeSkillDraft.TryCreate(_knowledgeEditor, target.Quote,
            _localOwner.CurrentOwnerId, Guid.NewGuid(), date.ToDateTime(TimeOnly.MinValue), out var draft, out var blocker, target.Intent))
        { _status.Text = Text(blocker); return; }
        var checkpoint = Sr5CareerKnowledgeSkillCheckpoint.FromDraft(draft);
        if (_knowledgeCheckpoints!.TryRead(out _, out var existingBlocker))
        { _status.Text = Text("Finish or cancel the existing Career knowledge review before linking this plan."); return; }
        if (!string.IsNullOrWhiteSpace(existingBlocker)) throw new InvalidOperationException(existingBlocker);
        // Link before creating the ordinary checkpoint; recovery never creates a replacement action.
        _plan = _plans.LinkKnowledge(_plan, _plan.OwnerId, _plan.Binding.WorkspaceId,
            new(binding, checkpoint, date, gmDecision));
        if (!_knowledgeCheckpoints.TryCreate(checkpoint, out _, out blocker))
        { _attempted = true; _status.Text = Text(blocker); return; }
        _attempted = false;
        _status.Text = Text("Review the selected knowledge and Core costs. Cancel keeps the plan and character unchanged. Confirm applies the ordinary advancement once.");
    }

    private bool ReadMatchingKnowledgeSkill(out Sr5CareerKnowledgeSkillCheckpoint checkpoint)
    {
        checkpoint = null!;
        if (_knowledgeCheckpoints is null || _plan.KnowledgeAdvancement is not { } link) return false;
        bool found = _knowledgeCheckpoints.TryRead(out var current, out var blocker);
        if (!string.IsNullOrWhiteSpace(blocker)) throw new InvalidOperationException(blocker);
        if (!found || JsonSerializer.Serialize(current with { Phase = link.Checkpoint.Phase, Version = link.Checkpoint.Version })
            != JsonSerializer.Serialize(link.Checkpoint))
            return false;
        checkpoint = current;
        return true;
    }

    private async Task ApplyKnowledgeSkillAsync()
    {
        if (_attempted || _plan.KnowledgeAdvancement is not { Receipt: null } link || _knowledgeEditor is null) return;
        _attempted = true;
        if (!CleanRevision(link.Binding)) throw new InvalidOperationException("The reviewed revision changed.");
        var fresh = await new RunnerSessionSr5DowntimeCalendarAuthority(Coordinator).LoadAsync();
        RequireEntry();
        if (!fresh.IsReady || fresh.Binding != link.Binding || !CleanRevision(link.Binding)
            || !ReadMatchingKnowledgeSkill(out var reviewed) || reviewed.Phase != Sr5CareerCheckpointPhase.Reviewed
            || !reviewed.TryResume(_knowledgeEditor, out var draft, out _))
            throw new InvalidOperationException("The frozen knowledge review no longer owns this revision.");
        if (!_knowledgeCheckpoints!.TryBeginApply(Sr5CareerKnowledgeSkillCheckpointCas.From(reviewed), out var applying, out var blocker))
            throw new InvalidOperationException(blocker);
        var result = await _knowledgeCareer!.ApplyAsync(draft, applying, _knowledgeCheckpoints);
        RequireEntry();
        if (result.Status == Sr5CareerKnowledgeSkillApplyStatus.OutcomeUnknown)
        { _status.Text = Text(result.Message); return; }
        if (!_knowledgeCheckpoints.TryRecordAuthoritativeResolution(Sr5CareerKnowledgeSkillCheckpointCas.From(applying), result.Resolution, out _, out blocker))
            throw new InvalidOperationException(blocker);
        await RecoverKnowledgeSkillAsync();
    }

    private async Task RecoverKnowledgeSkillAsync()
    {
        RequireEntry();
        _plan = _plans.Read(_plan.OwnerId, _plan.Binding.WorkspaceId).Single(p => p.OperationId == _plan.OperationId);
        if (_plan.KnowledgeAdvancement is not { } link || _knowledgeCareer is null) return;
        if (link.Receipt is not null)
        {
            AcknowledgeKnowledgeSkillReceipt(link);
            _status.Text = Text("Original saved advancement linked. This receipt is historical; it does not assert the runner's current rating.");
            return;
        }
        bool retained = ReadMatchingKnowledgeSkill(out var checkpoint);
        if (retained && checkpoint.Phase == Sr5CareerCheckpointPhase.Reviewed)
        {
            _attempted = _binding != link.Binding || !CleanRevision(link.Binding)
                || _knowledgeEditor is null || !checkpoint.TryResume(_knowledgeEditor, out _, out _);
            _status.Text = Text(_attempted ? "The saved runner changed. This frozen review cannot apply."
                : "Original reviewed knowledge restored. Confirm once or cancel; nothing has been charged.");
            return;
        }
        var resolution = await _knowledgeCareer.ResolveAsync(retained ? checkpoint : link.Checkpoint);
        RequireEntry();
        if (resolution.Status == Sr5CareerKnowledgeSkillRecoveryStatus.OutcomeUnknown)
        { _attempted = true; _status.Text = Text(resolution.Message); return; }
        if (retained && checkpoint.Phase == Sr5CareerCheckpointPhase.Applying
            && !_knowledgeCheckpoints!.TryRecordAuthoritativeResolution(Sr5CareerKnowledgeSkillCheckpointCas.From(checkpoint), resolution, out checkpoint, out var blocker))
            throw new InvalidOperationException(blocker);
        if (resolution.Receipt is { } receipt)
        {
            _plan = _plans.LinkKnowledge(_plan, _plan.OwnerId, _plan.Binding.WorkspaceId, link with { Receipt = receipt });
            AcknowledgeKnowledgeSkillReceipt(_plan.KnowledgeAdvancement!);
            _attempted = true;
            _status.Text = Text("KnowledgeSkill advancement and Karma expense saved with the character. Original receipt linked to this device-local training plan.");
        }
        else
        {
            _attempted = !retained || checkpoint.Phase != Sr5CareerCheckpointPhase.Reviewed;
            _status.Text = Text(retained ? "No advancement was saved. Review the original selection before confirming or cancelling."
                : "No advancement was saved, but its checkpoint is missing. Cancel this review and select again; no operation was replayed.");
        }
    }

    private void AcknowledgeKnowledgeSkillReceipt(Sr5TrainingKnowledgeAdvancementLink link)
    {
        if (ReadMatchingKnowledgeSkill(out var current) && current.Phase == Sr5CareerCheckpointPhase.Applied)
            _knowledgeCheckpoints!.TryDeleteApplied(Sr5CareerKnowledgeSkillCheckpointCas.From(current), link.Receipt!, out _);
    }

    private async Task CancelKnowledgeSkillAsync()
    {
        if (_plan.KnowledgeAdvancement is not { Receipt: null } link || _knowledgeCareer is null) return;
        bool retained = ReadMatchingKnowledgeSkill(out var current);
        if (retained && current.Phase == Sr5CareerCheckpointPhase.Reviewed)
        {
            if (!_knowledgeCheckpoints!.TryDeleteReviewed(Sr5CareerKnowledgeSkillCheckpointCas.From(current), out var blocker))
                throw new InvalidOperationException(blocker);
        }
        else
        {
            var resolution = await _knowledgeCareer.ResolveAsync(retained ? current : link.Checkpoint);
            RequireEntry();
            if (resolution.Status != Sr5CareerKnowledgeSkillRecoveryStatus.NotAppliedVerified)
            { _status.Text = Text("This operation cannot be cancelled until its original outcome is resolved."); return; }
            if (retained)
            {
                if (current.Phase == Sr5CareerCheckpointPhase.Applying
                    && !_knowledgeCheckpoints!.TryRecordAuthoritativeResolution(Sr5CareerKnowledgeSkillCheckpointCas.From(current), resolution, out current, out _))
                    throw new InvalidOperationException("The interrupted operation must be resolved first.");
                if (!_knowledgeCheckpoints!.TryDeleteReviewed(Sr5CareerKnowledgeSkillCheckpointCas.From(current), out var blocker))
                    throw new InvalidOperationException(blocker);
            }
        }
        _plan = _plans.LinkKnowledge(_plan, _plan.OwnerId, _plan.Binding.WorkspaceId, null);
        _attempted = false;
        await LoadKnowledgeSkillAsync(CancellationToken.None);
        _status.Text = Text("Advancement review cancelled. Training plan retained; rating and Karma unchanged.");
    }

    private void RefreshKnowledgeSkill()
    {
        var link = _plan.KnowledgeAdvancement;
        string detail = string.Empty;
        if (link is not null)
        {
            var d = link.Checkpoint.Draft; var q = d.Quote;
            detail = $"\n{q.Name} · {q.SkillType + (d.LearningIntent is null ? " · advancement" : " · learning")}: {q.TotalBaseRating} → {q.TotalBaseRating + 1}"
                + $"\nKarma cost: {q.KarmaCost}; saved Karma: {q.AvailableKarma}; remaining Karma: {d.Plan.SavedCharacterKarma}"
                + $"\nCompletion game date: {link.CompletedOn:yyyy-MM-dd}\nGM decision: {link.GmDecision}"
                + $"\nSaved target: {q.Identity.SkillId:D}\nFrozen revision: {link.Binding.WorkspaceRevision}"
                + $"\nRules: {q.RuleDigest}\nSources: {link.Binding.SourceDigest}";
            if (link.Receipt is { } receipt)
                detail += $"\nOriginal saved receipt: {receipt.ExpenseId:D}\nSaved character revision: {d.ExpectedContentRevision + 1}";
        }
        RefreshNamed(link?.Binding, link is not null, link?.Receipt is not null, _knowledgeEditor is not null, detail);
    }

    private sealed class GuardedKnowledgeSkillAuthority(ISr5CareerKnowledgeSkillCheckpointAuthority inner, Func<bool> current)
        : ISr5CareerKnowledgeSkillCheckpointAuthority
    {
        public Guid CurrentOwnerId => current() ? inner.CurrentOwnerId : Guid.Empty;
        public bool OwnsReviewed(Sr5CareerKnowledgeSkillCheckpoint checkpoint) => current() && inner.OwnsReviewed(checkpoint);
        public bool OwnsCurrentRunner(Sr5CareerKnowledgeSkillCheckpoint checkpoint) => current() && inner.OwnsCurrentRunner(checkpoint);
        public bool OwnsResolution(Sr5CareerKnowledgeSkillCheckpoint checkpoint, Sr5CareerKnowledgeSkillRecoveryStatus status)
            => current() && inner.OwnsResolution(checkpoint, status);
    }

    private sealed class GuardedKnowledgeSkillPresenter(ISr5CareerKnowledgeSkillPresenter inner, Action require) : ISr5CareerKnowledgeSkillPresenter
    {
        public Sr5CareerRunnerBinding Binding { get { require(); return inner.Binding; } }
        public async Task<CareerKnowledgeSkillAdvanceEditorState?> LoadKnowledgeSkillsAsync(CancellationToken token)
        { require(); var result = await inner.LoadKnowledgeSkillsAsync(token); require(); return result; }
        public Task<bool> ApplyAndSaveAsync(CareerKnowledgeSkillAdvanceRequest request, CancellationToken token)
        { require(); return inner.ApplyAndSaveAsync(request, token); }
    }
}
