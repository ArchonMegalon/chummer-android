using Chummer.Application.Characters;
using System.Runtime.CompilerServices;
using Chummer.Contracts.Characters;
using Chummer.Presentation.Overview;

namespace Chummer.Android.Native;

public sealed partial class RunnerSessionCoordinator
{
    private readonly CharacterCreationAugmentationService? _creationAugmentationService;
    private readonly ConditionalWeakTable<CharacterCreationAugmentationPreview, CreationAugmentationAdmission> _creationAugmentationPreviews = new();
    private sealed class CreationAugmentationAdmission(CharacterOverviewState display, string digest)
    {
        internal readonly CharacterOverviewState Display = display;
        internal readonly string Digest = digest;
        internal int Phase; // 0 reviewed, 1 dispatched (lookup only), 2 canceled
    }
    internal bool HasCreationAugmentationService => _creationAugmentationService is not null;

    private static bool AugmentationMatchesDisplay(CharacterOverviewState display, CharacterCreationAugmentationBinding binding)
        => display.DisplayOwnerContext is { } owner && owner.Owner.NormalizedValue == binding.OwnerId
            && display.WorkspaceId == binding.WorkspaceId && display.ContentRevision == binding.ContentRevision
            && display.SavedRevision == binding.SavedRevision
            && display.CreationWizard is { CharacterCreated: false } wizard
            && wizard.WorkspaceId == binding.WorkspaceId.Value && wizard.WorkspaceRevision == binding.ContentRevision
            && wizard.ContentDigest == binding.RawCharacterDigest;

    internal void CancelCreationAugmentation(CharacterCreationAugmentationPreview preview)
    {
        if (_creationAugmentationPreviews.TryGetValue(preview, out var admission))
            Interlocked.CompareExchange(ref admission.Phase, 2, 0);
    }

    internal Task<CharacterCreationFoundationResult<CharacterCreationAugmentationState>> LoadCreationAugmentationAsync(
        CharacterOverviewState display, CharacterAugmentationKind kind, CancellationToken ct)
        => WithWorkspaceActivationGateAsync(() => Task.Run(() =>
        {
            if (_creationAugmentationService is null || !IsCreationCatalogDisplayCurrent(display)
                || display.DisplayOwnerContext is not { } owner || display.WorkspaceId is not { } id)
                return AugmentationUnavailable<CharacterCreationAugmentationState>();
            var result = _creationAugmentationService.Load(owner, id, kind, ct);
            return result.Value is not { } value || AugmentationMatchesDisplay(display, value.Binding)
                ? result : AugmentationUnavailable<CharacterCreationAugmentationState>();
        }, ct), ct);

    internal Task<CharacterCreationFoundationResult<CharacterCreationAugmentationPreview>> PreviewCreationAugmentationAsync(
        CharacterOverviewState display, CharacterCreationAugmentationRequest request, CancellationToken ct)
        => WithWorkspaceActivationGateAsync(() => Task.Run(() =>
        {
            if (_creationAugmentationService is null || !IsCreationCatalogDisplayCurrent(display)
                || display.DisplayOwnerContext is not { } owner || display.WorkspaceId != request.Binding.WorkspaceId
                || !AugmentationMatchesDisplay(display, request.Binding))
                return AugmentationUnavailable<CharacterCreationAugmentationPreview>();
            var result = _creationAugmentationService.Preview(owner, request, ct);
            if (result.Value is { } preview)
            {
                if (!AugmentationMatchesDisplay(display, preview.Request.Binding)
                    || preview.PreviewDigest != CharacterCreationAugmentationRules.PreviewDigest(preview))
                    return AugmentationUnavailable<CharacterCreationAugmentationPreview>();
                _creationAugmentationPreviews.Add(preview, new(display, preview.PreviewDigest));
            }
            return result;
        }, ct), ct);

    internal Task<CharacterCreationFoundationResult<CharacterCreationAugmentationReceipt>> ConfirmCreationAugmentationAsync(
        CharacterOverviewState display, CharacterCreationAugmentationPreview preview, CancellationToken ct)
        => WithWorkspaceActivationGateAsync(async () =>
        {
            if (_creationAugmentationService is null || !IsCreationCatalogDisplayCurrent(display)
                || display.DisplayOwnerContext is not { } owner || display.WorkspaceId != preview.Request.Binding.WorkspaceId
                || !AugmentationMatchesDisplay(display, preview.Request.Binding)
                || !_creationAugmentationPreviews.TryGetValue(preview, out var admission)
                || !ReferenceEquals(admission.Display, display) || admission.Digest != preview.PreviewDigest
                || admission.Digest != CharacterCreationAugmentationRules.PreviewDigest(preview))
                return AugmentationUnavailable<CharacterCreationAugmentationReceipt>();
            if (Interlocked.CompareExchange(ref admission.Phase, 1, 0) != 0)
                return new(CharacterCreationAugmentationOutcomes.Unknown, null, ["This review is no longer available to submit. Check its saved status."]);
            var result = await Task.Run(() =>
            {
                ct.ThrowIfCancellationRequested();
                if (!IsCreationCatalogDisplayCurrent(display)) return AugmentationUnavailable<CharacterCreationAugmentationReceipt>();
                return _creationAugmentationService.Confirm(owner, new(preview, ExplicitlyConfirmed: true), ct);
            }, ct);
            if (result.Value is { } receipt)
            {
                try { await RefreshCreationPurchaseAsync(display, receipt.WorkspaceId, receipt.ContentRevision, receipt.ContentRevision, ct); }
                catch (Exception error) when (error is not OutOfMemoryException) { /* Retain the known durable receipt. */ }
            }
            return result;
        }, ct);

    internal Task<CharacterCreationFoundationResult<CharacterCreationAugmentationReceipt>> RecoverCreationAugmentationAsync(
        CharacterOverviewState display, Guid operation, CancellationToken ct)
        => WithWorkspaceActivationGateAsync(async () =>
        {
            if (_creationAugmentationService is null || !CanDisplayCreationPurchase(display)
                || display.DisplayOwnerContext is not { } owner || display.WorkspaceId is not { } id)
                return AugmentationUnavailable<CharacterCreationAugmentationReceipt>();
            var result = await Task.Run(() => _creationAugmentationService.Recover(owner, id, operation, ct), ct);
            if (result.Value is { } receipt)
            {
                try { await RefreshCreationPurchaseAsync(display, id, receipt.ContentRevision, receipt.ContentRevision, ct); }
                catch (Exception error) when (error is not OutOfMemoryException) { /* Receipt remains known. */ }
            }
            return result;
        }, ct);

    private static CharacterCreationFoundationResult<T> AugmentationUnavailable<T>() where T : class
        => new(CharacterCreationFoundationOutcomes.Blocked, null, ["The saved Create runner or owner changed. Reopen it before continuing."]);
}
