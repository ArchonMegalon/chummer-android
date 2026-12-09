using Chummer.Contracts.Characters;

namespace Chummer.Android.Native;

public sealed partial class RunnerSessionCoordinator
{
    private readonly Sr5CareerAugmentationPurchaseService? _careerAugmentationPurchaseService;

    public bool CanEnterCareerBiowarePurchase
        => _careerAugmentationPurchaseService is not null && HasSavedCareerCommerceContext;

    internal Task<Sr5CareerAugmentationPurchaseSnapshot> LoadCareerBiowarePurchaseAsync(
        CancellationToken cancellationToken, Func<bool> currentPage)
        => WithWorkspaceActivationGateAsync(() => LoadCommerceAsync(
            id => _careerAugmentationPurchaseService?.CaptureLoad(id),
            captured => _careerAugmentationPurchaseService!.PrepareLoad(captured),
            (captured, prepared) => _careerAugmentationPurchaseService!.CompleteLoad(captured, prepared),
            id => Sr5CareerAugmentationPurchaseSnapshot.Blocked(id, "The saved runner changed. Reopen Bioware purchases."),
            captured => captured.Workspace.ContentRevision == State.ContentRevision
                && captured.Workspace.SavedRevision == State.SavedRevision,
            cancellationToken, currentPage), cancellationToken);

    internal Task<Sr5CareerAugmentationPurchaseSnapshot> SelectCareerBiowarePurchaseAsync(
        Sr5CareerAugmentationPurchaseSnapshot expected, CharacterAugmentationPurchaseSelection selection,
        Func<bool> currentPage, CancellationToken token)
        => RunBiowareActionAsync(expected, currentPage,
            () => _careerAugmentationPurchaseService!.Select(expected, selection), token);

    internal Task<Sr5CareerAugmentationPurchaseSnapshot> ReviewCareerBiowarePurchaseAsync(
        Sr5CareerAugmentationPurchaseSnapshot expected, Func<bool> currentPage, CancellationToken token)
        => RunBiowareActionAsync(expected, currentPage,
            () => _careerAugmentationPurchaseService!.Review(expected), token);

    internal Task<Sr5CareerAugmentationPurchaseSnapshot> CancelCareerBiowareReviewAsync(
        Sr5CareerAugmentationPurchaseSnapshot expected, Func<bool> currentPage, CancellationToken token)
        => RunBiowareActionAsync(expected, currentPage,
            () => _careerAugmentationPurchaseService!.CancelReview(expected), token);

    internal Task<Sr5CareerAugmentationPurchaseSnapshot> ConfirmCareerBiowarePurchaseAsync(
        Sr5CareerAugmentationPurchaseSnapshot expected, Func<bool> currentPage, CancellationToken token)
        => RunBiowareActionAsync(expected, currentPage,
            () => _careerAugmentationPurchaseService!.Confirm(expected, token), token, refresh: true);

    internal Task<Sr5CareerAugmentationPurchaseSnapshot> AcknowledgeCareerBiowarePurchaseAsync(
        Sr5CareerAugmentationPurchaseSnapshot expected, Func<bool> currentPage, CancellationToken token)
        => RunBiowareActionAsync(expected, currentPage,
            () => _careerAugmentationPurchaseService!.Acknowledge(expected), token);

    private Task<Sr5CareerAugmentationPurchaseSnapshot> RunBiowareActionAsync(
        Sr5CareerAugmentationPurchaseSnapshot expected, Func<bool> currentPage,
        Func<Sr5CareerAugmentationPurchaseSnapshot> operation, CancellationToken token, bool refresh = false)
        => WithWorkspaceActivationGateAsync(async () =>
        {
            token.ThrowIfCancellationRequested();
            var original = RequireCommerceIssuance(expected);
            var workspace = expected.WorkspaceId;
            if (!currentPage() || _careerAugmentationPurchaseService is null || _commerceOwnerAdmission is null
                || original.WorkspaceId != workspace || original.DisplayOwnerContext is not { } stamp)
                throw new InvalidOperationException("The Bioware purchase page changed. Reload it.");
            var result = await Task.Run(() =>
            {
                token.ThrowIfCancellationRequested();
                if (!_commerceOwnerAdmission.TryEnter(stamp, workspace, out var lease))
                    throw new InvalidOperationException("The Bioware purchase owner changed.");
                using (lease)
                {
                    _ = RequireCommerceIssuance(expected);
                    if (!currentPage()) throw new OperationCanceledException("The Bioware page changed.");
                    token.ThrowIfCancellationRequested();
                    return operation();
                }
            }, token);
            // A completed save remains saved even if cancellation arrives during display refresh.
            // Do not issue the result against an unrelated owner/workspace or a departed page.
            if (refresh && (result.HasAppliedReceipt || result.Status == Sr5CareerAugmentationPurchaseStatus.Pending))
                await RefreshCommerceReceiptAsync(original, CancellationToken.None);
            if (!currentPage() || !CommerceOwnerAndWorkspaceCurrent(original))
                throw new OperationCanceledException("The purchase result can be checked by reopening Bioware recovery.");
            return IssueCommerceSnapshot(result, State);
        }, token);
}
