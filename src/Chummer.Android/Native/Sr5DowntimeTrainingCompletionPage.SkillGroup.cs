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
        if (!await ReadTrainingPlanAsync(token)) return;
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
        var owner = CreateSkillGroupCheckpointAuthority(presenter);
        _groupCheckpoints = Sr5CareerSkillGroupCheckpointStore.CreateDefault(owner);
        _groupCareer = new Sr5CareerSkillGroupCoordinator(presenter, owner);
        RetireUnlinkedSkillGroupCancellation();
        if (ReadMatchingSkillGroup(out var retained) && retained.TrainingCancellationPlanId is not null)
            _attempted = true;
        _skills.ItemsSource = _groupEditor.SkillGroups.Select(q =>
            $"{q.Name} · {q.GroupRating} → {q.TargetGroupRating} · "
            + (q.KarmaCost >= 0 ? $"{q.KarmaCost} Karma" : Text("Cost unavailable"))
            + $" · {q.Identity.InternalId:D}"
            + (q.CanAdvance ? string.Empty : " · " + Sr5CareerSkillGroupDraft.BlockerText(q.Blocker))).ToArray();
        _skills.SelectedIndex = -1;
        if (_groupEditor.SkillGroups.Count == 0)
            _status.Text = Text("No Core-supported saved skill group is available in this runner and source environment. The training plan is retained.");
    }

    private ISr5CareerSkillGroupCheckpointAuthority CreateSkillGroupCheckpointAuthority(ISr5CareerSkillGroupPresenter presenter)
    {
        var editor = _groupEditor!;
        return new GuardedSkillGroupAuthority(new Sr5CareerSkillGroupLiveCheckpointAuthority(
            _groupOwner!, editor, () => presenter.Binding,
            () => Coordinator.IsCareerNavigationOwnerCurrent(_entryOwner) && Coordinator.State.ConflictState is null,
            () => Coordinator.TryAcquireDamageJournalOwner(_entryOwner, editor.WorkspaceId, out var lease) ? lease : null),
            EntryCurrent);
    }

    private async Task ReviewSkillGroupAsync()
    {
        if (_plan.SkillGroupAdvancement is not null || _groupEditor is null || _binding is null || !CleanRevision(_binding)) return;
        if (!TryCompletionDate(out var date)) return;
        var target = _groupEditor.SkillGroups[_skills.SelectedIndex];
        string gmDecision = _gm.Text.Trim();
        var binding = _binding;
        if (!await CanPrepareTrainingReviewAsync(binding)) return;
        RetireUnlinkedSkillGroupCancellation();
        if (!Sr5CareerSkillGroupDraft.TryCreate(_groupEditor, target,
            _groupOwner!.CurrentOwnerId, Guid.NewGuid(), date.ToDateTime(TimeOnly.MinValue), out var draft, out var blocker))
        { _status.Text = Text(blocker); return; }
        var checkpoint = Sr5CareerSkillGroupCheckpoint.FromDraft(draft);
        if (_groupCheckpoints!.TryRead(out _, out var existingBlocker))
        { _status.Text = Text("Finish or cancel the existing Career group review before linking this plan."); return; }
        if (!string.IsNullOrWhiteSpace(existingBlocker)) throw new InvalidOperationException(existingBlocker);
        // Core recovery requires the ordinary durable checkpoint. If linking is
        // interrupted, retain that exact review for Career to resume or cancel.
        if (!_groupCheckpoints.TryCreate(checkpoint, out var stored, out blocker))
        { _attempted = true; _status.Text = Text(blocker); return; }
        RequireEntry();
        _plan = _plans.LinkSkillGroup(_plan, _plan.OwnerId, _plan.Binding.WorkspaceId,
            new(binding, stored, date, gmDecision));
        _attempted = false;
        _status.Text = Text("Review the selected group and Core costs. Cancel keeps the plan and character unchanged. Confirm applies the ordinary advancement once.");
    }

    private bool ReadMatchingSkillGroup(out Sr5CareerSkillGroupCheckpoint checkpoint)
    {
        checkpoint = null!;
        if (_groupCheckpoints is null || _plan.SkillGroupAdvancement is not { } link) return false;
        bool found = _groupCheckpoints.TryRead(out var current, out var blocker);
        if (!string.IsNullOrWhiteSpace(blocker)) throw new InvalidOperationException(blocker);
        if (!found || (current.TrainingCancellationPlanId is { } planId && planId != _plan.OperationId)
            || JsonSerializer.Serialize(current with
            {
                SchemaVersion = link.Checkpoint.SchemaVersion, TrainingCancellationPlanId = null,
                Phase = link.Checkpoint.Phase, Version = link.Checkpoint.Version, Receipt = link.Checkpoint.Receipt
            })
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
        await RecoverSkillGroupAsync(completingApply: true);
    }

    private async Task RecoverSkillGroupAsync(bool completingApply, CancellationToken token = default)
    {
        if (!await ReadTrainingPlanAsync(token, completingApply)) return;
        if (_plan.SkillGroupAdvancement is not { } link || _groupCareer is null) return;
        var plan = _plan;
        var career = _groupCareer;
        var checkpoints = _groupCheckpoints;
        bool Current() => completingApply || (!token.IsCancellationRequested && ReferenceEquals(_plan, plan)
            && ReferenceEquals(_groupCareer, career) && ReferenceEquals(_groupCheckpoints, checkpoints));
        if (link.Receipt is not null)
        {
            AcknowledgeSkillGroupReceipt(link);
            _status.Text = Text("Original saved advancement linked. This receipt is historical; it does not assert the runner's current rating.");
            return;
        }
        bool retained = ReadMatchingSkillGroup(out var checkpoint);
        if (retained && checkpoint.TrainingCancellationPlanId is not null)
        {
            await CancelSkillGroupAsync();
            return;
        }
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
            var saved = await career.LookupTrainingReceiptAsync(link.Checkpoint, token);
            if (!Current()) return;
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
        var resolution = await career.ResolveAsync(checkpoint, checkpoints!, token);
        if (!Current()) return;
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
        if (_plan.SkillGroupAdvancement is not { Receipt: null } || _groupCareer is null) return;
        bool retained = ReadMatchingSkillGroup(out var current);
        if (!retained)
        {
            _status.Text = Text("Core cannot verify cancellation without the original skill-group checkpoint. Preserve the plan and resolve the original operation; no action will be replayed.");
            return;
        }
        if (current.Phase != Sr5CareerCheckpointPhase.Reviewed)
        {
            var resolution = await _groupCareer.ResolveAsync(current, _groupCheckpoints!);
            RequireEntry();
            if (resolution.Status != Sr5CareerSkillGroupRecoveryStatus.NotAppliedVerified)
            { _status.Text = Text("This operation cannot be cancelled until its original outcome is resolved."); return; }
            if (current.Phase == Sr5CareerCheckpointPhase.Applying
                && !_groupCheckpoints!.TryRecordAuthoritativeResolution(Sr5CareerSkillGroupCheckpointCas.From(current), resolution, out current, out _))
                throw new InvalidOperationException("The interrupted operation must be resolved first.");
        }
        FinishSkillGroupCancellation(current);
        _attempted = false;
        await LoadSkillGroupAsync(CancellationToken.None);
        _status.Text = Text("Advancement review cancelled. Training plan retained; rating and Karma unchanged.");
    }

    private void FinishSkillGroupCancellation(Sr5CareerSkillGroupCheckpoint checkpoint)
    {
        if (!_groupCheckpoints!.TryCancelTrainingReview(Sr5CareerSkillGroupCheckpointCas.From(checkpoint),
            _plan.OperationId, () =>
            {
                RequireEntry();
                _plan = _plans.LinkSkillGroup(_plan, _plan.OwnerId, _plan.Binding.WorkspaceId, null);
            }, out var blocker))
            throw new InvalidOperationException(blocker);
    }

    private void RetireUnlinkedSkillGroupCancellation()
    {
        // A lost unlink response or interrupted cleanup can leave only the terminal
        // receipt. Never clear a live review or infer cancellation from its absence.
        if (_plan.SkillGroupAdvancement is null
            && _groupCheckpoints!.TryRead(out var current, out _)
            && current.TrainingCancellationPlanId == _plan.OperationId)
            FinishSkillGroupCancellation(current);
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
                + $"\nCompletion game date: {link.CompletedOn:yyyy-MM-dd}\nGM decision: {link.GmDecision}";
            if (link.Receipt is not null)
                detail += "\n" + PhoneStrings.Get("TrainingApplied", "Training saved.");
        }
        RefreshNamed(link?.Binding, link is not null, link?.Receipt is not null, _groupEditor is not null, detail);
    }

    private sealed class GuardedSkillGroupAuthority(ISr5CareerSkillGroupCheckpointAuthority inner, Func<bool> current)
        : ISr5CareerSkillGroupCheckpointAuthority
    {
        public Guid CurrentOwnerId => current() ? inner.CurrentOwnerId : Guid.Empty;
        public IDisposable? AcquireReviewedOwner() => current() ? inner.AcquireReviewedOwner() : null;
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
