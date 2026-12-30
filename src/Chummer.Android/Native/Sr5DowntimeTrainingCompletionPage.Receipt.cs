using Chummer.Application.Workspaces;
using Chummer.Contracts.Workspaces;
using Chummer.Presentation.Overview;
using static Chummer.Android.Native.Sr5CareerFlowStrings;

namespace Chummer.Android.Native;

public sealed partial class Sr5DowntimeTrainingCompletionPage
{
    private CancellationTokenSource? _attributeCheckLifetime;
    private bool _attributePurchaseSaved;

    // Appearance and receipt-only checks never change a checkpoint or training link.
    // Explicit recovery may reconcile the existing local link after this read;
    // neither path saves a runner or dispatches another advancement.
    private async Task CheckAttributeOutcomeAsync(CancellationToken cancellationToken = default, bool recover = false)
    {
        RequireEntry();
        long appearance = CaptureAppearanceGeneration();
        if (!IsCurrentAppearanceGeneration(appearance)) return;
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _attributeCheckLifetime = lifetime;
        var token = lifetime.Token;
        _attributeEditor = null;
        _attributeCareer = null;
        _attributeCheckpoints = null;
        _binding = null;
        _attempted = true;
        _attributePurchaseSaved = false;
        _status.Text = Text("Checking the saved advancement…");
        Func<bool>? explicitRecoveryCurrent = null;
        try
        {
            // Capture the immutable row before yielding. Recovery and page changes
            // can replace _plan while the journal is locked by another writer.
            var issued = _plan;
            var captured = Coordinator.State;
            long activation = Coordinator.CaptureAfterRunRewardBinding(Guid.Empty).ActivationGeneration;
            bool SameSelection() => Coordinator.IsWizardRecoveryContextCurrent(captured)
                && Coordinator.CaptureAfterRunRewardBinding(Guid.Empty).ActivationGeneration == activation;
            var plan = await Task.Run(() => _plans.Read(issued.OwnerId, issued.Binding.WorkspaceId)
                .Single(p => p.OperationId == issued.OperationId), token);
            token.ThrowIfCancellationRequested();
            if (!IsCurrentAppearanceGeneration(appearance)) return;
            RequireEntry();
            if (!SameSelection() || (_receiptOnly && issued.Digest != plan.Digest)
                || plan.AttributeAdvancement is not { } link) throw new InvalidOperationException();
            var draft = link.Checkpoint.Draft;
            var original = draft.ToRequest();
            var action = new WorkspaceAttributeAdvance(original.ExpectedAttribute, original.ExpectedLogicalRevision,
                original.ExpectedSourceRevision, original.ExpectedRuleDigest, original.Confirmed,
                original.ExpenseId, original.ExpenseDateLocal);
            var request = new WorkspaceWizardRequest(original.WorkspaceId, original.ExpectedContentRevision,
                WorkspaceWizardTransaction.OperationIdentity(original.WorkspaceId, original.ExpectedContentRevision, action), action);
            var presenter = new GuardedAttributePresenter(new RunnerSessionSr5CareerAttributePresenter(Coordinator), RequireEntry);
            CareerAttributeAdvanceEditorState? editor = null;
            WorkspaceWizardResult? lookup = null;
            await Coordinator.ObserveSr5CareerWizardDisplayAsync(async readToken =>
            {
                editor = await presenter.LoadAttributesAsync(readToken);
                lookup = await Coordinator.LookupWizardMutationAsync(request, readToken, plan.OwnerId);
                return true;
            }, token);
            token.ThrowIfCancellationRequested();
            if (!IsCurrentAppearanceGeneration(appearance)) return;
            RequireEntry();
            if (!SameSelection() || editor is null || editor.WorkspaceId != original.WorkspaceId
                || editor.ContentRevision != captured.ContentRevision)
                throw new InvalidOperationException();
            var digest = await Task.Run(() => _plans.Read(plan.OwnerId, plan.Binding.WorkspaceId)
                .Single(p => p.OperationId == plan.OperationId).Digest, token);
            token.ThrowIfCancellationRequested();
            if (!IsCurrentAppearanceGeneration(appearance)) return;
            RequireEntry();
            if (digest != plan.Digest || !SameSelection()) throw new InvalidOperationException();

            var attributes = editor.Attributes.Where(q => q.Identity == draft.Quote.Identity).Take(2).ToArray();
            if (attributes.Length != 1) throw new InvalidOperationException();
            var current = attributes[0];
            var receipts = editor.RecoverableReceipts.Where(r => r.TransactionId == original.ExpenseId
                || r.ExpenseId == original.ExpenseId).Take(2).ToArray();
            _plan = plan;
            _attributeEditor = editor;
            _attributeLoadFailed = false;
            _binding = link.Binding;
            if (!_receiptOnly)
            {
                var authority = new GuardedAttributeAuthority(new Sr5CareerAttributeLiveCheckpointAuthority(
                    _localOwner, editor, () => presenter.Binding, Coordinator), EntryCurrent);
                _attributeCheckpoints = Sr5CareerAttributeCheckpointStore.CreateDefault(authority);
                _attributeCareer = new Sr5CareerAttributeCoordinator(presenter, authority);

            }
            bool saved = lookup is { Applied: true, Receipt: { AttributeReceipt: { } receipt } }
                && Sr5WizardReceiptRecovery.Matches(lookup.Receipt, request, plan.OwnerId, original.WorkspaceId, editor.ContentRevision)
                && Sr5CareerAttributeCoordinator.ReceiptMatchesDraft(draft, receipt);
            bool matchingExpense = saved && receipts.Length == 1 && receipts[0] == lookup!.Receipt!.AttributeReceipt;
            // A legacy runner has no typed operation ledger. Show a historical match
            // only for an already linked plan and its single exact expense. Never use
            // this observation to acknowledge, relink or retry an advancement.
            bool historicalMatch = lookup is { Outcome: WorkspaceWizardOutcome.Legacy, Receipt: null }
                && link.Receipt is { } linked && editor.OmittedReceiptCount == 0
                && receipts.Length == 1 && receipts[0] == linked
                && Sr5CareerAttributeCoordinator.ReceiptMatchesDraft(draft, linked);
            bool missing = lookup?.Outcome == WorkspaceWizardOutcome.NotFound
                && receipts.Length == 0 && editor.OmittedReceiptCount == 0 && link.Receipt is null;
            _attributePurchaseSaved = saved;
            // A read may expose the already-reviewed manual action. An Applying
            // checkpoint stays fenced even after authoritative NotFound; this check
            // never turns it back into a confirmable purchase.
            _attempted = _receiptOnly || !(missing || lookup?.Outcome == WorkspaceWizardOutcome.Legacy)
                || !ReadMatchingAttribute(out var checkpoint, readOnly: true)
                || checkpoint.Phase != Sr5CareerCheckpointPhase.Reviewed || !CleanRevision(link.Binding)
                || !checkpoint.TryResume(editor, out _, out _);
            string outcome = saved ? "Original purchase saved. Checking has changed nothing."
                : missing ? "Original purchase not recorded in this saved runner. Checking has changed nothing."
                : "Purchase check unavailable. Keep the original plan and check again; do not repeat the purchase.";
            string details = Format("Current saved {0}: {1}\nCurrent saved Karma: {2}",
                current.DisplayName, current.EffectiveValue, current.AvailableKarma);
            if (saved)
            {
                if (NativeTheme.TechnicalDetailsEnabled)
                    details += "\n" + Format("Original expense amount: {0} Karma\nExpense and receipt: {1}\nPurchase revision: {2}",
                        lookup!.Receipt!.AttributeReceipt!.ExpenseAmount,
                        lookup.Receipt.AttributeReceipt.ExpenseId.ToString("D"), lookup.Receipt.CommittedRevision);
                details += "\n" + Text(matchingExpense
                    ? "One matching saved expense verified."
                    : "The receipt records the original purchase. Its current expense could not be verified; later changes may differ.");
            }
            _status.Text = Text(outcome) + "\n" + details;
            // Legacy expense observation is not an acknowledgement. Only the
            // explicit action may ask the independent coordinator for fresh proof
            // against the retained submitted checkpoint; it must never replay it.
            // An already linked receipt may only resume Applied acknowledgement.
            if (recover && !_receiptOnly && (link.Receipt is null || historicalMatch)
                && lookup is { Outcome: WorkspaceWizardOutcome.Legacy, Receipt: null }
                && receipts.Length == 1
                && HasExactAttributeRecoveryExpense(editor, draft, receipts[0])
                && ReadMatchingAttribute(out var submitted, readOnly: true)
                && (submitted.Phase == Sr5CareerCheckpointPhase.Applied
                    || link.Receipt is null && submitted.Phase == Sr5CareerCheckpointPhase.Applying))
            {
                _attempted = true;
                bool Current() => !token.IsCancellationRequested
                    && ReferenceEquals(_attributeCheckLifetime, lifetime)
                    && IsCurrentAppearanceGeneration(appearance) && EntryCurrent()
                    && _localOwner.CurrentOwnerId == draft.OwnerId && activation > 0
                    && Coordinator.IsWizardReceiptSelectionCurrent(captured, activation)
                    && Coordinator.IsWizardRecoveryContextCurrent(captured);
                if (Current() && await RecoverLegacyAttributeAsync(plan, submitted, receipts[0], editor, Current, token)
                    && Current())
                {
                    _attributePurchaseSaved = true;
                    _status.Text = Text("Purchase saved and linked to this training plan.") + "\n" + details;
                }
                return;
            }
            if (historicalMatch)
            {
                _status.Text = Text("This training plan matches a past purchase.") + "\n" + details
                    + "\n" + Text("One matching saved expense verified.");
                return;
            }
            // The visible recovery action must finish the local association after a
            // process died between the atomic character save and receipt linking.
            // Require the exact authoritative lookup first; the existing recovery
            // also checks the local owner, checkpoint and original saved revision.
            if (recover && !_receiptOnly && ((saved && matchingExpense) || missing))
            {
                bool CurrentOperation() => !token.IsCancellationRequested
                    && ReferenceEquals(_attributeCheckLifetime, lifetime)
                    && IsCurrentAppearanceGeneration(appearance) && EntryCurrent()
                    && _localOwner.CurrentOwnerId == draft.OwnerId && activation > 0
                    && Coordinator.IsWizardReceiptSelectionCurrent(captured, activation)
                    && SameSelection() && _plan.OperationId == plan.OperationId;
                bool CurrentReview() => CurrentOperation() && _plan.Digest == plan.Digest;
                explicitRecoveryCurrent = CurrentReview;
                await RecoverAttributeAsync(token, CurrentReview);
                // A successful link changes the plan digest. Require the exact new
                // receipt on the original operation before exposing the verified amounts.
                if (matchingExpense && CurrentOperation()
                    && _plan.AttributeAdvancement?.Receipt == lookup!.Receipt!.AttributeReceipt)
                    _status.Text = Text("Purchase saved and linked to this training plan.") + "\n" + details;
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            if (!token.IsCancellationRequested && ReferenceEquals(_attributeCheckLifetime, lifetime)
                && IsCurrentAppearanceGeneration(appearance) && EntryCurrent()
                && (explicitRecoveryCurrent?.Invoke() ?? true))
                _status.Text = Text("Purchase check unavailable. Keep the original plan and check again; do not repeat the purchase.");
        }
        finally
        {
            if (ReferenceEquals(_attributeCheckLifetime, lifetime)) _attributeCheckLifetime = null;
            if (IsCurrentAppearanceGeneration(appearance)) Refresh();
        }
    }
}
