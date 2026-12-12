using Chummer.Presentation;
using Chummer.Presentation.Overview;

namespace Chummer.Android.Native;

internal sealed record SpiritFetteredEditorBinding(CharacterOverviewState Original, long ActivationGeneration);

public sealed partial class RunnerSessionCoordinator
{
    internal SpiritFetteredEditorBinding CaptureSpiritFetteredEditorBinding()
        => new(State, CaptureAfterRunRewardBinding(Guid.Empty).ActivationGeneration);

    internal bool IsSpiritFetteredOwnerCurrent(SpiritFetteredEditorBinding binding)
        => !_disposed && State.WorkspaceId == binding.Original.WorkspaceId
            && State.DisplayOwnerContext == binding.Original.DisplayOwnerContext
            && State.Session.OwnerContext == binding.Original.DisplayOwnerContext
            && _shellPresenter.State.OwnerContext == binding.Original.DisplayOwnerContext
            && IsNativePersistenceOwnerCurrent(binding.Original.DisplayOwnerContext)
            && CaptureAfterRunRewardBinding(Guid.Empty).ActivationGeneration == binding.ActivationGeneration;

    internal bool IsSpiritFetteredEditorCurrent(SpiritFetteredEditorBinding binding)
        => IsSpiritFetteredOwnerCurrent(binding) && IsNativeEditDisplayCurrent(binding.Original);

    internal bool IsSpiritFetteredSaveCurrent(SpiritFetteredEditorBinding binding)
        => binding.Original.ContentRevision < long.MaxValue && IsSpiritFetteredOwnerCurrent(binding)
            && IsNativeMutationObservationCurrent(binding.Original, binding.Original.ContentRevision + 1)
            && State.SavedRevision == binding.Original.ContentRevision + 1;

    internal Task<bool> TryApplyBoundSpiritFetteredEditAsync(SpiritFetteredEditorBinding binding,
        SpiritFetteredEditRequest request, Func<bool> currentPage, CancellationToken token = default)
        => WithWorkspaceActivationGateAsync(async () =>
        {
            var original = binding.Original;
            if (!currentPage() || !IsSpiritFetteredEditorCurrent(binding)
                || original.WorkspaceId != request.WorkspaceId
                || original.ContentRevision != request.ExpectedContentRevision
                || original.ContentRevision == long.MaxValue
                || original.DisplayOwnerContext is not { IsValid: true } owner
                || _presenter is not IOwnerBoundWorkspacePersistencePresenter persistence) return false;

            // The presenter uses the displayed owner and Core's exact-state rules.
            // Career remains routed through its reviewed, journalled transaction.
            await _presenter.ApplySpiritFetteredEditAsync(request, token);
            long committedRevision = original.ContentRevision + 1;
            bool MutationCurrent() => currentPage() && IsSpiritFetteredOwnerCurrent(binding)
                && IsNativeMutationObservationCurrent(original, committedRevision)
                && State.ActiveCollectionEditor?.Items.Any(item => item.SpiritFettering is { } spirit
                    && spirit.SpiritId == request.ExpectedState.SpiritId
                    && spirit.EntityType == request.ExpectedState.EntityType
                    && spirit.Fettered == request.Fettered) == true;
            if (!MutationCurrent()) return false;

            // Save only the revision observed from this mutation, under the owner
            // that supplied the editor. Global State.Error is not a save receipt.
            var saved = await persistence.SaveAsync(owner, request.WorkspaceId, committedRevision, token);
            if (!saved.Success || saved.Value is not { } receipt || receipt.Id != request.WorkspaceId
                || receipt.ContentRevision != committedRevision || receipt.SavedRevision != committedRevision
                || !MutationCurrent() || !IsSpiritFetteredSaveCurrent(binding)) return false;
            using var budget = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            try { await SyncShellAsync(budget.Token); }
            catch (Exception error) when (error is not OutOfMemoryException) { return false; }
            if (!MutationCurrent() || !IsSpiritFetteredSaveCurrent(binding)) return false;
            _durableSaveNotice = new(receipt.Id, receipt.SavedRevision) { OriginalOwner = owner };
            _notice = PhoneStrings.Get("SpiritFetteredSaved", "Fettered/Pet state saved.");
            NotifyChanged();
            return true;
        }, token);
}
