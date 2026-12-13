using System.Globalization;
using System.Text.Json;
using Chummer.Contracts.Characters;
using Chummer.Presentation.Overview;
using static Chummer.Android.Native.Sr5CareerFlowStrings;

namespace Chummer.Android.Native;

public sealed partial class Sr5DowntimeTrainingCompletionPage
{
    private ISr5CareerCheckpointOwnerAuthority? _groupOwner;
    private CareerSkillGroupAdvanceEditorState? _groupEditor;
    private Sr5CareerSkillGroupCheckpointStore? _groupCheckpoints;
    private Sr5CareerSkillGroupCoordinator? _groupCareer;

    private async Task LoadSkillGroupAsync(CancellationToken token)
    {
        RequireEntry();
        _plan = _plans.Read(_plan.OwnerId, _plan.Binding.WorkspaceId).Single(p => p.OperationId == _plan.OperationId);
        var presenter = new GuardedSkillGroupPresenter(new RunnerSessionSr5CareerSkillGroupPresenter(Coordinator), RequireEntry);
        try { _groupEditor = await presenter.LoadSkillGroupsAsync(token); }
        catch (InvalidOperationException error) when (error.Message == "skill_group_owner_lease_unavailable")
        {
            _binding = null; _groupEditor = null; _groupCareer = null; _groupCheckpoints = null;
            _status.Text = Text("The current Career skill-group authority cannot verify the required runner owner lease. Your original training plan, character and receipts are retained. No new advancement was attempted here. Resolve this authority limitation before completing the plan.");
            return;
        }
        if (_groupEditor is null)
        {
            _binding = null; _groupCareer = null; _groupCheckpoints = null;
            _status.Text = Text("This installed Career authority cannot load skill-group advancement for this saved runner and source environment. The original plan and character are retained.");
            return;
        }
        var load = await new RunnerSessionSr5DowntimeCalendarAuthority(Coordinator).LoadAsync(token);
        RequireEntry();
        if (_groupEditor is null || !load.IsReady || load.Binding is null
            || load.Binding.WorkspaceId != _groupEditor.WorkspaceId.Value
            || load.Binding.WorkspaceRevision != _groupEditor.ContentRevision)
            throw new InvalidOperationException("The exact saved groups and rule environment are unavailable.");
        _binding = load.Binding;
        _groupOwner = Coordinator.CreateSkillGroupCheckpointOwnerAuthority();
        var owner = new GuardedSkillGroupAuthority(new Sr5CareerSkillGroupLiveCheckpointAuthority(
            _groupOwner, _groupEditor, () => presenter.Binding), EntryCurrent);
        _groupCheckpoints = Sr5CareerSkillGroupCheckpointStore.CreateDefault(owner);
        _groupCareer = new Sr5CareerSkillGroupCoordinator(presenter, owner);
        _skills.ItemsSource = _groupEditor.SkillGroups.Select(q =>
            $"{q.Name} · {q.GroupRating} → {q.TargetGroupRating} · "
            + (q.KarmaCost >= 0 ? $"{q.KarmaCost} Karma" : Text("Cost unavailable"))
            + $" · {q.Identity.InternalId:D}"
            + (q.CanAdvance ? string.Empty : " · " + Sr5CareerSkillGroupDraft.BlockerText(q.Blocker))).ToArray();
        _skills.SelectedIndex = -1;
        if (_groupEditor.SkillGroups.Count == 0)
            _status.Text = Text("No Core-supported saved skill group is available in this runner and source environment. The training plan is retained.");
    }

    private async Task ReviewSkillGroupAsync()
    {
        if (_plan.SkillGroupAdvancement is not null || _groupEditor is null || _binding is null || !CleanRevision(_binding)) return;
        if (!TryCompletionDate(out var date)) return;
        var target = _groupEditor.SkillGroups[_skills.SelectedIndex];
        string gmDecision = _gm.Text.Trim();
        var binding = _binding;
        if (!await CanPrepareTrainingReviewAsync(binding)) return;
        if (!Sr5CareerSkillGroupDraft.TryCreate(_groupEditor, target,
            _groupOwner!.CurrentOwnerId, Guid.NewGuid(), date.ToDateTime(TimeOnly.MinValue), out var draft, out var blocker))
        { _status.Text = Text(blocker); return; }
        var checkpoint = Sr5CareerSkillGroupCheckpoint.FromDraft(draft);
        if (_groupCheckpoints!.TryRead(out _, out var existingBlocker))
        { _status.Text = Text("Finish or cancel the existing Career group review before linking this plan."); return; }
        if (!string.IsNullOrWhiteSpace(existingBlocker)) throw new InvalidOperationException(existingBlocker);
        // Link before creating the ordinary checkpoint; recovery never creates a replacement action.
        _plan = _plans.LinkSkillGroup(_plan, _plan.OwnerId, _plan.Binding.WorkspaceId,
            new(binding, checkpoint, date, gmDecision));
        if (!_groupCheckpoints.TryCreate(checkpoint, out _, out blocker))
        { _attempted = true; _status.Text = Text(blocker); return; }
        _attempted = false;
        _status.Text = Text("Review the selected group and Core costs. Cancel keeps the plan and character unchanged. Confirm applies the ordinary advancement once.");
    }

    private bool ReadMatchingSkillGroup(out Sr5CareerSkillGroupCheckpoint checkpoint)
    {
        checkpoint = null!;
        if (_groupCheckpoints is null || _plan.SkillGroupAdvancement is not { } link) return false;
        bool found = _groupCheckpoints.TryRead(out var current, out var blocker);
        if (!string.IsNullOrWhiteSpace(blocker)) throw new InvalidOperationException(blocker);
        if (!found || JsonSerializer.Serialize(current with { Phase = link.Checkpoint.Phase, Version = link.Checkpoint.Version, Receipt = link.Checkpoint.Receipt })
            != JsonSerializer.Serialize(link.Checkpoint))
            return false;
        checkpoint = current;
        return true;
    }

    private async Task ApplySkillGroupAsync()
    {
        if (_attempted || _plan.SkillGroupAdvancement is not { Receipt: null } link || _groupEditor is null) return;
        _attempted = true;
        if (!CleanRevision(link.Binding)) throw new InvalidOperationException("The reviewed revision changed.");
        var fresh = await new RunnerSessionSr5DowntimeCalendarAuthority(Coordinator).LoadAsync();
        RequireEntry();
        if (!fresh.IsReady || fresh.Binding != link.Binding || !CleanRevision(link.Binding)
            || !ReadMatchingSkillGroup(out var reviewed) || reviewed.Phase != Sr5CareerCheckpointPhase.Reviewed
            || !reviewed.TryResume(_groupEditor, out var draft, out _))
            throw new InvalidOperationException("The frozen group review no longer owns this revision.");
        if (!_groupCheckpoints!.TryBeginApply(Sr5CareerSkillGroupCheckpointCas.From(reviewed), out var applying, out var blocker))
            throw new InvalidOperationException(blocker);
        var result = await _groupCareer!.ApplyAsync(draft, applying, _groupCheckpoints);
        RequireEntry();
        if (result.Status == Sr5CareerSkillGroupApplyStatus.OutcomeUnknown)
        { _status.Text = Text(result.Message); return; }
        if (!_groupCheckpoints.TryRecordAuthoritativeResolution(Sr5CareerSkillGroupCheckpointCas.From(applying), result.Resolution, out _, out blocker))
            throw new InvalidOperationException(blocker);
        await RecoverSkillGroupAsync();
    }

    private async Task RecoverSkillGroupAsync()
    {
        RequireEntry();
        _plan = _plans.Read(_plan.OwnerId, _plan.Binding.WorkspaceId).Single(p => p.OperationId == _plan.OperationId);
        if (_plan.SkillGroupAdvancement is not { } link || _groupCareer is null) return;
        if (link.Receipt is not null)
        {
            AcknowledgeSkillGroupReceipt(link);
            _status.Text = Text("Original saved advancement linked. This receipt is historical; it does not assert the runner's current rating.");
            return;
        }
        bool retained = ReadMatchingSkillGroup(out var checkpoint);
        if (retained && checkpoint.Phase == Sr5CareerCheckpointPhase.Reviewed)
        {
            _attempted = _binding != link.Binding || !CleanRevision(link.Binding)
                || _groupEditor is null || !checkpoint.TryResume(_groupEditor, out _, out _);
            _status.Text = Text(_attempted ? "The saved runner changed. This frozen review cannot apply."
                : "Original reviewed group restored. Confirm once or cancel; nothing has been charged.");
            return;
        }
        if (!retained)
        {
            _attempted = true;
            var saved = await _groupCareer.LookupTrainingReceiptAsync(link.Checkpoint);
            RequireEntry();
            if (saved is not null)
            {
                _plan = _plans.LinkSkillGroup(_plan, _plan.OwnerId, _plan.Binding.WorkspaceId,
                    link with { Receipt = saved });
                _status.Text = Text("Original saved advancement linked. This receipt is historical; it does not assert the runner's current rating.");
                return;
            }
            _status.Text = Text("The original skill-group checkpoint is missing or different. Core recovery requires its durable checkpoint. Preserve the plan and resolve the original Career operation; no action will be replayed.");
            return;
        }
        var resolution = await _groupCareer.ResolveAsync(checkpoint, _groupCheckpoints!);
        RequireEntry();
        if (resolution.Status == Sr5CareerSkillGroupRecoveryStatus.OutcomeUnknown)
        { _attempted = true; _status.Text = Text(resolution.Message); return; }
        if (retained && checkpoint.Phase == Sr5CareerCheckpointPhase.Applying
            && !_groupCheckpoints!.TryRecordAuthoritativeResolution(Sr5CareerSkillGroupCheckpointCas.From(checkpoint), resolution, out checkpoint, out var blocker))
            throw new InvalidOperationException(blocker);
        if (resolution.Receipt is { } receipt)
        {
            _plan = _plans.LinkSkillGroup(_plan, _plan.OwnerId, _plan.Binding.WorkspaceId, link with { Receipt = receipt });
            AcknowledgeSkillGroupReceipt(_plan.SkillGroupAdvancement!);
            _attempted = true;
            _status.Text = Text("SkillGroup advancement and Karma expense saved with the character. Original receipt linked to this device-local training plan.");
        }
        else
        {
            _attempted = !retained || checkpoint.Phase != Sr5CareerCheckpointPhase.Reviewed;
            _status.Text = Text(retained ? "No advancement was saved. Review the original selection before confirming or cancelling."
                : "No advancement was saved, but its checkpoint is missing. Cancel this review and select again; no operation was replayed.");
        }
    }

    private void AcknowledgeSkillGroupReceipt(Sr5TrainingSkillGroupAdvancementLink link)
    {
        if (ReadMatchingSkillGroup(out var current) && current.Phase == Sr5CareerCheckpointPhase.Applied)
            _groupCheckpoints!.TryDeleteApplied(Sr5CareerSkillGroupCheckpointCas.From(current), link.Receipt!, out _);
    }

    private async Task CancelSkillGroupAsync()
    {
        if (_plan.SkillGroupAdvancement is not { Receipt: null } link || _groupCareer is null) return;
        bool retained = ReadMatchingSkillGroup(out var current);
        if (retained && current.Phase == Sr5CareerCheckpointPhase.Reviewed)
        {
            if (!_groupCheckpoints!.TryDeleteReviewed(Sr5CareerSkillGroupCheckpointCas.From(current), out var blocker))
                throw new InvalidOperationException(blocker);
        }
        else
        {
            if (!retained)
            {
                _status.Text = Text("Core cannot verify cancellation without the original skill-group checkpoint. Preserve the plan and resolve the original operation; no action will be replayed.");
                return;
            }
            var resolution = await _groupCareer.ResolveAsync(retained ? current : link.Checkpoint, _groupCheckpoints!);
            RequireEntry();
            if (resolution.Status != Sr5CareerSkillGroupRecoveryStatus.NotAppliedVerified)
            { _status.Text = Text("This operation cannot be cancelled until its original outcome is resolved."); return; }
            if (retained)
            {
                if (current.Phase == Sr5CareerCheckpointPhase.Applying
                    && !_groupCheckpoints!.TryRecordAuthoritativeResolution(Sr5CareerSkillGroupCheckpointCas.From(current), resolution, out current, out _))
                    throw new InvalidOperationException("The interrupted operation must be resolved first.");
                if (!_groupCheckpoints!.TryDeleteReviewed(Sr5CareerSkillGroupCheckpointCas.From(current), out var blocker))
                    throw new InvalidOperationException(blocker);
            }
        }
        _plan = _plans.LinkSkillGroup(_plan, _plan.OwnerId, _plan.Binding.WorkspaceId, null);
        _attempted = false;
        await LoadSkillGroupAsync(CancellationToken.None);
        _status.Text = Text("Advancement review cancelled. Training plan retained; rating and Karma unchanged.");
    }

    private void RefreshSkillGroup()
    {
        var link = _plan.SkillGroupAdvancement;
        string detail = string.Empty;
        if (link is not null)
        {
            var d = link.Checkpoint.Draft; var q = d.Quote;
            detail = $"\n{q.Name} · {"Skill group"}: {q.GroupRating} → {q.TargetGroupRating}"
                + $"\nKarma cost: {q.KarmaCost}; saved Karma: {q.AvailableKarma}; remaining Karma: {d.Plan.SavedCharacterKarma}"
                + $"\nCompletion game date: {link.CompletedOn:yyyy-MM-dd}\nGM decision: {link.GmDecision}"
                + $"\nSaved target: {q.Identity.InternalId:D}\nFrozen revision: {link.Binding.WorkspaceRevision}"
                + $"\nRules: {q.RuleDigest}\nSources: {link.Binding.SourceDigest}";
            if (link.Receipt is { } receipt)
                detail += $"\nOriginal saved receipt: {receipt.ExpenseId:D}\nSaved character revision: {d.ExpectedContentRevision + 1}";
        }
        RefreshNamed(link?.Binding, link is not null, link?.Receipt is not null, _groupEditor is not null, detail);
    }

    private sealed class GuardedSkillGroupAuthority(ISr5CareerSkillGroupCheckpointAuthority inner, Func<bool> current)
        : ISr5CareerSkillGroupCheckpointAuthority
    {
        public Guid CurrentOwnerId => current() ? inner.CurrentOwnerId : Guid.Empty;
        public bool OwnsReviewed(Sr5CareerSkillGroupCheckpoint checkpoint) => current() && inner.OwnsReviewed(checkpoint);
        public bool OwnsCurrentRunner(Sr5CareerSkillGroupCheckpoint checkpoint) => current() && inner.OwnsCurrentRunner(checkpoint);
        public bool OwnsResolution(Sr5CareerSkillGroupCheckpoint checkpoint, Sr5CareerSkillGroupRecoveryStatus status)
            => current() && inner.OwnsResolution(checkpoint, status);
        public bool OwnsCorrected(Sr5CareerSkillGroupCheckpoint checkpoint, CharacterCareerSkillGroupAdvanceReceipt receipt,
            CharacterCareerSkillGroupCorrectionPlan correction) => current() && inner.OwnsCorrected(checkpoint, receipt, correction);
    }

    private sealed class GuardedSkillGroupPresenter(ISr5CareerSkillGroupPresenter inner, Action require) : ISr5CareerSkillGroupPresenter
    {
        public Sr5CareerRunnerBinding Binding { get { require(); return inner.Binding; } }
        public async Task<CareerSkillGroupAdvanceEditorState?> LoadSkillGroupsAsync(CancellationToken token)
        { require(); var result = await inner.LoadSkillGroupsAsync(token); require(); return result; }
        public Task<CharacterCareerSkillGroupAdvanceResult?> AdvanceAsync(CharacterCareerSkillGroupAdvanceCommand command, CancellationToken token)
        { require(); return inner.AdvanceAsync(command, token); }
        public Task<CharacterCareerSkillGroupAdvanceResult?> LookupAsync(CharacterCareerSkillGroupAdvanceCommand command, CancellationToken token)
        { require(); return inner.LookupAsync(command, token); }
    }
}
