using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;
using Chummer.Presentation.Overview;

namespace Chummer.Android.Native;

// Only the active-skill coordinator reconstructs a typed Core operation.
// Other Career wizards share the checkpoint without that operation dependency.
public sealed partial record Sr5CareerDraftCheckpoint
{
    internal bool TryRestoreActiveSkillLookup(out WorkspaceActiveSkillAdvance action)
    {
        action = null!;
        // Reviewed -> Applying -> Reviewed/Applied increments the version each time.
        if (Phase is not (Sr5CareerCheckpointPhase.Applying or Sr5CareerCheckpointPhase.Applied)
            || Version < 2
            || (Phase == Sr5CareerCheckpointPhase.Applying && Version % 2 != 0)
            || (Phase == Sr5CareerCheckpointPhase.Applied && (Version < 3 || Version % 2 != 1))
            || ExpectedContentRevision == long.MaxValue
            || PreviousRating is < 0 or > CharacterCareerActiveSkillAdvanceRules.MaximumRating
            || ExpenseDateLocal.Kind != DateTimeKind.Unspecified
            || string.IsNullOrEmpty(IdempotencyKey)
            || !IsStructurallyValid())
        {
            return false;
        }

        decimal previousKarma = SavedKarma - ExpenseAmount;
        if (previousKarma > CharacterCareerActiveSkillAdvanceRules.MaximumKarma)
        {
            return false;
        }
        CharacterCareerActiveSkillAdvanceQuote quote = new(
            new CharacterCareerActiveSkillIdentity(SkillId, SourceSkillId),
            SkillName,
            SkillCategory,
            BasePoints,
            PreviousKarmaPoints,
            PreviousRating,
            RatingMaximum,
            AvailableKarma: (int)previousKarma,
            KarmaCost: (int)-ExpenseAmount,
            CanAdvance: true,
            Blocker: CharacterCareerActiveSkillAdvanceBlocker.None,
            LogicalRevision,
            SourceRevision,
            RuleDigest);
        if (!CharacterCareerActiveSkillAdvanceRules.IsCoherent(quote)
            || !CharacterCareerActiveSkillAdvanceRules.TryPlanAdvance(
                quote, RuleDigest, confirmed: true, ActionId, ExpenseDateLocal, out var plan))
        {
            return false;
        }
        Sr5CareerActiveSkillDraft draft = new(
            OwnerId, new CharacterWorkspaceId(WorkspaceId), ExpectedContentRevision, quote, plan);
        if (!MatchesActionDraft(draft))
        {
            return false;
        }

        CareerActiveSkillAdvanceRequest request = draft.ToRequest();
        action = new WorkspaceActiveSkillAdvance(
            request.ExpectedSkill, request.ExpectedRuleDigest, request.Confirmed,
            request.ExpenseId, request.ExpenseDateLocal);
        return true;
    }
}

internal delegate Task<Func<bool>?> VerifySavedActiveSkill(
    CharacterWorkspaceId workspace, long originalRevision, long displayedRevision,
    WorkspaceActiveSkillAdvance action, CancellationToken token);

public interface ISr5CareerActiveSkillPresenter
{
    Sr5CareerRunnerBinding Binding { get; }

    Task<CareerActiveSkillAdvanceEditorState?> LoadActiveSkillsAsync(CancellationToken cancellationToken);

    Task<CareerKarmaExpenseEditorState?> LoadKarmaExpensesAsync(CancellationToken cancellationToken);

    Task<bool> ApplyAndSaveAsync(
        CareerActiveSkillAdvanceRequest request,
        CancellationToken cancellationToken);
}

internal sealed class RunnerSessionSr5CareerActiveSkillPresenter(
    RunnerSessionCoordinator coordinator) : ISr5CareerActiveSkillPresenter
{
    // Keep an acknowledgement tied to the issuing account and the saved
    // purchase while retaining its receipt, including across asynchronous I/O.
    internal static Func<bool> CaptureReceiptContext(
        RunnerSessionCoordinator coordinator, Sr5CareerActiveSkillReceipt receipt,
        Func<bool>? stillVerified = null)
    {
        var issued = coordinator.State;
        var owner = issued.DisplayOwnerContext;
        var session = issued.Session.OwnerContext;
        long displayedRevision = issued.ContentRevision;
        bool issuedForReceipt = issued.WorkspaceId == receipt.WorkspaceId
            && (displayedRevision == receipt.SavedContentRevision
                || displayedRevision > receipt.SavedContentRevision && stillVerified?.Invoke() == true);
        return () =>
        {
            var state = coordinator.State;
            return issuedForReceipt && owner is not null && coordinator.IsCareerNavigationOwnerCurrent(owner)
                && state.DisplayOwnerContext == owner && state.Session.OwnerContext == session
                && state.WorkspaceId == receipt.WorkspaceId
                && state.ContentRevision == displayedRevision
                && (displayedRevision == receipt.SavedContentRevision || stillVerified?.Invoke() == true)
                && state.SavedRevision == state.ContentRevision
                && state.ConflictState is null && !state.IsDirty
                && string.IsNullOrWhiteSpace(state.Error);
        };
    }

    public Sr5CareerRunnerBinding Binding => new(
        coordinator.State.Profile?.Created == true,
        coordinator.State.Rules?.GameEdition,
        coordinator.State.WorkspaceId,
        coordinator.State.ContentRevision,
        coordinator.State.SavedRevision,
        coordinator.State.IsDirty,
        coordinator.State.Error);

    public Task<CareerActiveSkillAdvanceEditorState?> LoadActiveSkillsAsync(
        CancellationToken cancellationToken)
        => coordinator.PrepareCareerActiveSkillAdvanceAsync(cancellationToken);

    public Task<CareerKarmaExpenseEditorState?> LoadKarmaExpensesAsync(
        CancellationToken cancellationToken)
        => coordinator.PrepareCareerKarmaExpenseEditAsync(cancellationToken);

    public Task<bool> ApplyAndSaveAsync(
        CareerActiveSkillAdvanceRequest request,
        CancellationToken cancellationToken)
        => coordinator.ApplyCareerActiveSkillAdvanceAsync(request, cancellationToken);
}

/// <summary>
/// SR5-only public action boundary. The adapter's typed loaders perform fresh
/// revision-bound workspace reads, so a receipt is produced from reloaded
/// skill and expense projections rather than the reviewed draft.
/// </summary>
public sealed class Sr5CareerActiveSkillCoordinator(
    ISr5CareerActiveSkillPresenter presenter,
    ISr5CareerCheckpointOwnerAuthority ownerAuthority)
{
    public async Task<CareerActiveSkillAdvanceEditorState?> PrepareAsync(
        CancellationToken cancellationToken = default)
    {
        Sr5CareerRunnerGuard.RequireCreated(presenter.Binding);
        CareerActiveSkillAdvanceEditorState? editor =
            await presenter.LoadActiveSkillsAsync(cancellationToken).ConfigureAwait(false);
        Sr5CareerRunnerBinding after = presenter.Binding;
        Sr5CareerRunnerGuard.RequireCreated(after);
        if (editor is not null
            && (after.WorkspaceId != editor.WorkspaceId
                || after.ContentRevision != editor.ContentRevision))
        {
            throw new InvalidOperationException(
                "The SR5 runner changed while its active skills were being loaded.");
        }
        return editor;
    }

    public async Task<Sr5CareerApplyResult> ApplyAsync(
        Sr5CareerActiveSkillDraft draft,
        Sr5CareerDraftCheckpoint applyingCheckpoint,
        Sr5CareerDraftCheckpointStore checkpointStore,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentNullException.ThrowIfNull(applyingCheckpoint);
        ArgumentNullException.ThrowIfNull(checkpointStore);
        Sr5CareerRunnerBinding before = presenter.Binding;
        Sr5CareerRunnerGuard.RequireCreated(before);
        if (ownerAuthority.CurrentOwnerId != draft.OwnerId
            || before.WorkspaceId != draft.WorkspaceId
            || before.ContentRevision != draft.ExpectedContentRevision)
        {
            throw new InvalidOperationException(
                "The reviewed SR5 action does not own the current runner revision.");
        }
        if (applyingCheckpoint.Phase != Sr5CareerCheckpointPhase.Applying
            || !applyingCheckpoint.MatchesActionDraft(draft)
            || applyingCheckpoint.WorkspaceId != draft.WorkspaceId.Value
            || applyingCheckpoint.OwnerId != draft.OwnerId
            || applyingCheckpoint.ActionId != draft.Plan.ExpenseId
            || applyingCheckpoint.IdempotencyKey != draft.ActionPlan.IdempotencyKey)
        {
            throw new InvalidOperationException(
                "The exact Applying checkpoint does not own this SR5 action.");
        }

        using IDisposable applyingLease =
            await checkpointStore.AcquireDurableApplyingLeaseAsync(
                applyingCheckpoint,
                cancellationToken).ConfigureAwait(false);

        _ = await presenter.ApplyAndSaveAsync(draft.ToRequest(), cancellationToken)
            .ConfigureAwait(false);
        Sr5CareerRecoveryResolution resolution = await ResolveAsync(
            applyingCheckpoint,
            cancellationToken).ConfigureAwait(false);
        return resolution.Status switch
        {
            Sr5CareerRecoveryStatus.AppliedVerified when resolution.Receipt is { } receipt =>
                new Sr5CareerApplyResult(
                    Sr5CareerApplyStatus.Applied,
                    draft.ActionPlan,
                    receipt.SavedContentRevision,
                    receipt,
                    resolution,
                    resolution.Message),
            Sr5CareerRecoveryStatus.NotAppliedVerified =>
                new Sr5CareerApplyResult(
                    Sr5CareerApplyStatus.RejectedBeforeMutation,
                    draft.ActionPlan,
                    SavedContentRevision: null,
                    Receipt: null,
                    resolution,
                    resolution.Message),
            _ => new Sr5CareerApplyResult(
                Sr5CareerApplyStatus.OutcomeUnknown,
                draft.ActionPlan,
                SavedContentRevision: null,
                Receipt: null,
                resolution,
                resolution.Message)
        };
    }

    public async Task<Sr5CareerRecoveryResolution> ResolveAsync(
        Sr5CareerDraftCheckpoint checkpoint,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(checkpoint);
        Sr5CareerRunnerBinding before = presenter.Binding;
        Sr5CareerRunnerGuard.RequireCreated(before);
        if (!checkpoint.IsStructurallyValid()
            || ownerAuthority.CurrentOwnerId == Guid.Empty
            || ownerAuthority.CurrentOwnerId != checkpoint.OwnerId
            || before.WorkspaceId?.Value != checkpoint.WorkspaceId)
        {
            throw new InvalidOperationException(
                "The recovery checkpoint does not belong to the authenticated local SR5 owner and runner.");
        }

        CareerActiveSkillAdvanceEditorState? skills =
            await presenter.LoadActiveSkillsAsync(cancellationToken).ConfigureAwait(false);
        CareerKarmaExpenseEditorState? expenses =
            await presenter.LoadKarmaExpensesAsync(cancellationToken).ConfigureAwait(false);
        Sr5CareerRunnerBinding after = presenter.Binding;
        Sr5CareerRunnerGuard.RequireCreated(after);
        if (ownerAuthority.CurrentOwnerId != checkpoint.OwnerId
            || before.WorkspaceId != after.WorkspaceId
            || before.ContentRevision != after.ContentRevision
            || before.SavedRevision != after.SavedRevision)
        {
            return Unknown(checkpoint, "The runner changed during authoritative outcome lookup.");
        }

        return Resolve(checkpoint, after, skills, expenses);
    }

    // Only the live presenter can obtain a fresh Core lookup. A retained local
    // receipt alone must never authorize a later revision, including after import.
    internal async Task<Sr5VerifiedSkillHistory?> ObserveHistoryAsync(
        VerifySavedActiveSkill lookup, Sr5CareerDraftCheckpoint checkpoint,
        Sr5CareerActiveSkillReceipt? retained, CancellationToken token)
    {
        var before = presenter.Binding;
        if (ownerAuthority.CurrentOwnerId != checkpoint.OwnerId
            || before.WorkspaceId is not { } workspace || workspace.Value != checkpoint.WorkspaceId
            || before.ContentRevision != before.SavedRevision || before.IsDirty
            || checkpoint.ExpectedContentRevision >= long.MaxValue
            || before.ContentRevision <= checkpoint.ExpectedContentRevision + 1
            || retained is not null && (checkpoint.Phase != Sr5CareerCheckpointPhase.Applied
                || !Sr5CareerDraftCheckpointStore.ReceiptMatchesCheckpoint(checkpoint, retained))
            || !string.IsNullOrWhiteSpace(before.Error)
            || !Sr5CareerWizardCatalog.IsSr5CareerRunner(before.Created, before.GameEdition)
            || !checkpoint.TryRestoreActiveSkillLookup(out var action)) return null;

        var current = await lookup(workspace,
            checkpoint.ExpectedContentRevision, before.ContentRevision, action, token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        if (current is null) return null;
        bool SameRunner() => ownerAuthority.CurrentOwnerId == checkpoint.OwnerId
            && presenter.Binding == before && current();
        if (!SameRunner()) return null;
        var skills = await presenter.LoadActiveSkillsAsync(token).ConfigureAwait(false);
        if (!SameRunner()) return null;
        var expenses = await presenter.LoadKarmaExpensesAsync(token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        if (!SameRunner()) return null;
        var result = ResolveCore(checkpoint, before, skills, expenses, action, retained);
        if (result.Status != Sr5CareerRecoveryStatus.AppliedVerified || result.Receipt is null
            || !Sr5CareerDraftCheckpointStore.ReceiptMatchesCheckpoint(checkpoint, result.Receipt)
            || retained is not null && retained != result.Receipt || !SameRunner()) return null;
        return new(checkpoint, result, SameRunner);
    }

    internal static Sr5CareerRecoveryResolution Resolve(
        Sr5CareerDraftCheckpoint checkpoint,
        Sr5CareerRunnerBinding binding,
        CareerActiveSkillAdvanceEditorState? skills,
        CareerKarmaExpenseEditorState? expenses)
        => ResolveCore(checkpoint, binding, skills, expenses, null, null);

    private static Sr5CareerRecoveryResolution ResolveCore(
        Sr5CareerDraftCheckpoint checkpoint, Sr5CareerRunnerBinding binding,
        CareerActiveSkillAdvanceEditorState? skills, CareerKarmaExpenseEditorState? expenses,
        WorkspaceActiveSkillAdvance? verifiedAction, Sr5CareerActiveSkillReceipt? retained)
    {
        if (!checkpoint.IsStructurallyValid()
            || binding.WorkspaceId?.Value != checkpoint.WorkspaceId
            || skills is null
            || expenses is null
            || skills.WorkspaceId.Value != checkpoint.WorkspaceId
            || expenses.WorkspaceId.Value != checkpoint.WorkspaceId
            || skills.ContentRevision != binding.ContentRevision
            || expenses.ContentRevision != binding.ContentRevision
            || binding.IsDirty
            || !string.IsNullOrWhiteSpace(binding.Error))
        {
            return Unknown(checkpoint, "Fresh typed skill and expense projections were not available for one clean revision.");
        }

        CharacterCareerActiveSkillAdvanceQuote[] matchingSkills = skills.Skills
            .Where(candidate => candidate.Identity.SkillId == checkpoint.SkillId
                && candidate.Identity.SourceSkillId == checkpoint.SourceSkillId)
            .Take(2)
            .ToArray();
        CharacterCareerKarmaExpenseEntry[] matchingExpenses = expenses.Expenses
            .Where(candidate => candidate.ExpenseId == checkpoint.ActionId)
            .Take(2)
            .ToArray();
        if (matchingSkills.Length != 1 || matchingExpenses.Length > 1)
        {
            return Unknown(checkpoint, "The saved skill or expense identity is missing or ambiguous.");
        }

        CharacterCareerActiveSkillAdvanceQuote loadedSkill = matchingSkills[0];
        bool sourceMatches = string.Equals(
            loadedSkill.SourceRevision,
            checkpoint.SourceRevision,
            StringComparison.Ordinal);
        bool exactSuccessorQuote = CharacterCareerActiveSkillAdvanceRules.IsCoherent(loadedSkill)
            && string.Equals(loadedSkill.RuleDigest, checkpoint.RuleDigest, StringComparison.Ordinal)
            && string.Equals(loadedSkill.Name, checkpoint.SkillName, StringComparison.Ordinal)
            && string.Equals(loadedSkill.SkillCategory, checkpoint.SkillCategory, StringComparison.Ordinal)
            && loadedSkill.BasePoints == checkpoint.BasePoints
            && checkpoint.PreviousKarmaPoints < int.MaxValue
            && loadedSkill.KarmaPoints == checkpoint.PreviousKarmaPoints + 1
            && loadedSkill.RatingMaximum == checkpoint.RatingMaximum;
        // Both normal recovery and all projection-only readers remain R+1.
        bool appliedRevision = checkpoint.ExpectedContentRevision < long.MaxValue
            && binding.ContentRevision == checkpoint.ExpectedContentRevision + 1
            && binding.SavedRevision == binding.ContentRevision;
        bool skillApplied = loadedSkill.TotalBaseRating == checkpoint.TargetRating;
        bool expenseApplied = matchingExpenses.Length == 1
            && ExpenseMatches(checkpoint, matchingExpenses[0]);
        bool later = verifiedAction is not null && checkpoint.ExpectedContentRevision < long.MaxValue
            && binding.ContentRevision > checkpoint.ExpectedContentRevision + 1
            && binding.SavedRevision == binding.ContentRevision && skills.OmittedSkillCount == 0;
        if (later && retained is not null && checkpoint.Phase == Sr5CareerCheckpointPhase.Applied
            && sourceMatches && exactSuccessorQuote && skillApplied && expenseApplied
            && loadedSkill.AvailableKarma == expenses.AvailableKarma
            && Sr5CareerDraftCheckpointStore.ReceiptMatchesCheckpoint(checkpoint, retained))
        {
            return Sr5CareerRecoveryProof.Create(checkpoint, Sr5CareerRecoveryStatus.AppliedVerified,
                retained, "The original saved receipt and the current skill and expense agree.");
        }
        if ((appliedRevision || later)
            && sourceMatches && exactSuccessorQuote && skillApplied && expenseApplied
            && loadedSkill.AvailableKarma == expenses.AvailableKarma)
        {
            if (loadedSkill.AvailableKarma != checkpoint.SavedKarma)
            {
                // A lost response can leave the journal Applying across a later
                // reward or expense. Only a fresh Core lookup proves the purchase.
                if (!later || verifiedAction is null || retained is not null
                    || checkpoint.Phase != Sr5CareerCheckpointPhase.Applying
                    || !CharacterCareerActiveSkillAdvanceRules.TryProjectSavedQuote(
                        verifiedAction.ExpectedSkill, loadedSkill, out var original)
                    || original.AvailableKarma != checkpoint.SavedKarma)
                {
                    return Unknown(checkpoint, "The original saved skill balance could not be verified.");
                }

                loadedSkill = original;
            }

            CharacterCareerKarmaExpenseEntry loadedExpense = matchingExpenses[0];
            int loadedKarmaCost;
            try
            {
                loadedKarmaCost = checked(-decimal.ToInt32(loadedExpense.Amount));
            }
            catch (OverflowException)
            {
                return Unknown(
                    checkpoint,
                    "The saved Karma expense amount is outside the supported receipt range.");
            }
            CharacterCareerKarmaExpenseSourceAuthority loadedSource =
                loadedExpense.SourceAuthority;
            Sr5CareerActiveSkillReceipt receipt = new(
                checkpoint.OwnerId,
                checkpoint.ActionId,
                checkpoint.IdempotencyKey,
                Sr5CareerWizardRoutes.ActiveSkillReceipt,
                skills.WorkspaceId,
                checkpoint.ExpectedContentRevision,
                checked(checkpoint.ExpectedContentRevision + 1),
                loadedSkill.Identity.SkillId,
                loadedSkill.Identity.SourceSkillId,
                loadedSkill.Name,
                loadedSkill.SkillCategory,
                loadedSkill.BasePoints,
                loadedSkill.KarmaPoints,
                loadedSkill.RatingMaximum,
                checkpoint.PreviousRating,
                loadedSkill.TotalBaseRating,
                loadedKarmaCost,
                loadedSkill.AvailableKarma,
                loadedSkill.KarmaCost,
                loadedSkill.CanAdvance,
                loadedSkill.Blocker,
                loadedExpense.ExpenseId,
                loadedExpense.ExpenseDateLocal,
                loadedExpense.Reason,
                loadedSource.RawExpenseType!,
                loadedExpense.Refund,
                loadedExpense.ForceCareerVisible,
                loadedExpense.RawKarmaUndoType!,
                loadedSource.RawNuyenUndoType!,
                loadedSource.RawUndoObjectId!,
                loadedSource.UndoQuantity!.Value,
                loadedSource.RawUndoExtra!,
                checkpoint.RuleDigest,
                loadedSkill.LogicalRevision,
                loadedSkill.RuleDigest,
                loadedSkill.SourceRevision);
            return Sr5CareerRecoveryProof.Create(
                checkpoint,
                Sr5CareerRecoveryStatus.AppliedVerified,
                receipt,
                "Fresh typed projections verified the saved skill and every exact Karma expense and undo value.");
        }

        int previousKarma;
        try
        {
            previousKarma = checked(checkpoint.SavedKarma - decimal.ToInt32(checkpoint.ExpenseAmount));
        }
        catch (OverflowException)
        {
            return Unknown(checkpoint, "The checkpoint's saved Karma delta is outside the supported range.");
        }
        bool notAppliedRevision = binding.ContentRevision == checkpoint.ExpectedContentRevision
            && binding.SavedRevision == checkpoint.ExpectedContentRevision;
        bool skillNotApplied = loadedSkill.TotalBaseRating == checkpoint.PreviousRating
            && sourceMatches
            && CharacterCareerActiveSkillAdvanceRules.IsCoherent(loadedSkill)
            && string.Equals(loadedSkill.LogicalRevision, checkpoint.LogicalRevision, StringComparison.Ordinal)
            && string.Equals(loadedSkill.RuleDigest, checkpoint.RuleDigest, StringComparison.Ordinal)
            && string.Equals(loadedSkill.Name, checkpoint.SkillName, StringComparison.Ordinal)
            && string.Equals(loadedSkill.SkillCategory, checkpoint.SkillCategory, StringComparison.Ordinal)
            && loadedSkill.BasePoints == checkpoint.BasePoints
            && loadedSkill.KarmaPoints == checkpoint.PreviousKarmaPoints
            && loadedSkill.RatingMaximum == checkpoint.RatingMaximum
            && loadedSkill.AvailableKarma == previousKarma;
        if (notAppliedRevision && skillNotApplied && matchingExpenses.Length == 0)
        {
            return Sr5CareerRecoveryProof.Create(
                checkpoint,
                Sr5CareerRecoveryStatus.NotAppliedVerified,
                receipt: null,
                "Fresh typed projections prove that neither the skill nor expense mutation was saved.");
        }

        return Unknown(
            checkpoint,
            "The authoritative state is partial or conflicts with the reviewed action. Do not replay or clear it.");
    }

    private static bool ExpenseMatches(
        Sr5CareerDraftCheckpoint checkpoint,
        CharacterCareerKarmaExpenseEntry expense)
        => expense.ExpenseId == checkpoint.ActionId
           && expense.ExpenseDateLocal.Kind == DateTimeKind.Unspecified
           && expense.ExpenseDateLocal == DateTime.SpecifyKind(
               checkpoint.ExpenseDateLocal,
               DateTimeKind.Unspecified)
           && expense.Amount == checkpoint.ExpenseAmount
           && string.Equals(expense.Reason, checkpoint.ExpenseReason, StringComparison.Ordinal)
           && expense.SourceAuthority.RefundElementPresent
           && expense.Refund == checkpoint.ExpenseRefund
           && expense.SourceAuthority.ForceCareerVisibleElementPresent
           && expense.ForceCareerVisible == checkpoint.ExpenseForceCareerVisible
           && expense.KarmaUndoTypeElementPresent
           && string.Equals(
               expense.RawKarmaUndoType,
               checkpoint.KarmaUndoType,
               StringComparison.Ordinal)
           && expense.SourceAuthority.ExpenseTypeElementPresent
           && string.Equals(
               expense.SourceAuthority.RawExpenseType,
               checkpoint.ExpenseType,
               StringComparison.Ordinal)
           && expense.SourceAuthority.NuyenUndoTypeElementPresent
           && string.Equals(
               expense.SourceAuthority.RawNuyenUndoType,
               checkpoint.NuyenUndoType,
               StringComparison.Ordinal)
           && expense.SourceAuthority.UndoObjectIdElementPresent
           && string.Equals(
               expense.SourceAuthority.RawUndoObjectId,
               checkpoint.UndoObjectId,
               StringComparison.Ordinal)
           && expense.SourceAuthority.UndoQuantityElementPresent
           && expense.SourceAuthority.UndoQuantity == checkpoint.UndoQuantity
           && expense.SourceAuthority.UndoExtraElementPresent
           && string.Equals(
               expense.SourceAuthority.RawUndoExtra,
               checkpoint.UndoExtra,
               StringComparison.Ordinal);

    private static Sr5CareerRecoveryResolution Unknown(
        Sr5CareerDraftCheckpoint checkpoint,
        string message)
        => Sr5CareerRecoveryProof.Create(
            checkpoint,
            Sr5CareerRecoveryStatus.OutcomeUnknown,
            receipt: null,
            message);
}

// Bound to one in-memory observation. An Applying checkpoint may progress to
// its exact Applied successor. It can never return to Reviewed on this proof.
internal sealed record Sr5VerifiedSkillHistory(
    Sr5CareerDraftCheckpoint Original, Sr5CareerRecoveryResolution Resolution, Func<bool> Current)
{
    internal bool Matches(Sr5CareerDraftCheckpoint checkpoint)
        => (checkpoint == Original || Original.Phase == Sr5CareerCheckpointPhase.Applying
            && Original.Version < long.MaxValue && checkpoint == (Original with
                { Phase = Sr5CareerCheckpointPhase.Applied, Version = Original.Version + 1 }))
            && Resolution.Status == Sr5CareerRecoveryStatus.AppliedVerified
            && Resolution.Receipt is { } receipt
            && Sr5CareerRecoveryProof.Verifies(Original, Resolution)
            && Sr5CareerDraftCheckpointStore.ReceiptMatchesCheckpoint(checkpoint, receipt)
            && Current();
}
