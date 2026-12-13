using Chummer.Contracts.Characters;

namespace Chummer.Android.Native;

public sealed partial class RunnerSessionCoordinator
{
    private readonly Sr5CareerAugmentationPurchaseService? _careerAugmentationPurchaseService;

    public bool CanEnterCareerBiowarePurchase
        => _careerAugmentationPurchaseService is not null && HasSavedCareerCommerceContext;

    public bool CanEnterCareerCyberwareAugmentationPurchase
        => _careerAugmentationPurchaseService is not null && HasSavedCareerCommerceContext;

    internal string? CareerCyberwarePurchaseBlocker(Sr5CareerCyberwarePurchaseSnapshot expected)
    {
        var original = RequireCommerceIssuance(expected);
        if (_commerceOwnerAdmission is null || original.DisplayOwnerContext is not { } stamp
            || !_commerceOwnerAdmission.TryEnter(stamp, expected.WorkspaceId, out var lease))
            throw new InvalidOperationException("The implant purchase owner changed.");
        using (lease) return _careerAugmentationPurchaseService?.PurchaseBlocker(expected.WorkspaceId, ordinary: true);
    }

    // Both phone routes confirm under the same activation gate and owner lease.
    // Check durable journals again after any modal confirmation has returned.
    internal Task<Sr5CareerCyberwarePurchaseSnapshot> RunOrdinaryCyberwarePurchaseAsync(
        Sr5CareerCyberwarePurchaseSnapshot expected, bool undo = false, bool reopen = false,
        CancellationToken cancellationToken = default)
        => WithWorkspaceActivationGateAsync(async () =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var original = RequireCommerceIssuance(expected);
            var result = WithCyberwareSnapshot(expected, id =>
            {
                _careerAugmentationPurchaseService?.RequirePurchaseAdmission(id, ordinary: true);
                if (reopen)
                {
                    if (!expected.HasAppliedReceipt) throw new InvalidOperationException("Only a verified receipt can be closed.");
                    return _careerCyberwarePurchaseService!.Reopen(id);
                }
                return undo ? _careerCyberwarePurchaseService!.Undo(id) : _careerCyberwarePurchaseService!.Confirm(id);
            });
            if (result.HasAppliedReceipt || result.IsRecoveryUnknown || result.Notice == Sr5CareerCyberwarePurchaseNotices.UndoApplied)
                await RefreshCommerceReceiptAsync(original, CancellationToken.None);
            return result;
        }, cancellationToken);

    internal Task<Sr5CareerAugmentationPurchaseSnapshot> LoadCareerAugmentationPurchaseAsync(
        CancellationToken cancellationToken, Func<bool> currentPage,
        CharacterAugmentationKind kind = CharacterAugmentationKind.Bioware)
        => WithWorkspaceActivationGateAsync(() => LoadCommerceAsync(
            id => _careerAugmentationPurchaseService?.CaptureLoad(id, kind),
            captured => _careerAugmentationPurchaseService!.PrepareLoad(captured),
            (captured, prepared) => _careerAugmentationPurchaseService!.CompleteLoad(captured, prepared),
            id => Sr5CareerAugmentationPurchaseSnapshot.Blocked(id, "The saved runner changed. Reopen implant purchases."),
            captured => captured.Workspace.ContentRevision == State.ContentRevision
                && captured.Workspace.SavedRevision == State.SavedRevision,
            cancellationToken, currentPage), cancellationToken);

    internal Task<Sr5CareerAugmentationPurchaseSnapshot> SelectCareerAugmentationPurchaseAsync(
        Sr5CareerAugmentationPurchaseSnapshot expected, CharacterAugmentationPurchaseSelection selection,
        Func<bool> currentPage, CancellationToken token)
        => RunAugmentationActionAsync(expected, currentPage,
            () => _careerAugmentationPurchaseService!.Select(expected, selection), token);

    internal Task<Sr5CareerAugmentationPurchaseSnapshot> ReviewCareerAugmentationPurchaseAsync(
        Sr5CareerAugmentationPurchaseSnapshot expected, Func<bool> currentPage, CancellationToken token)
        => RunAugmentationActionAsync(expected, currentPage,
            () => _careerAugmentationPurchaseService!.Review(expected), token);

    internal Task<Sr5CareerAugmentationPurchaseSnapshot> CancelCareerAugmentationReviewAsync(
        Sr5CareerAugmentationPurchaseSnapshot expected, Func<bool> currentPage, CancellationToken token)
        => RunAugmentationActionAsync(expected, currentPage,
            () => _careerAugmentationPurchaseService!.CancelReview(expected), token);

    internal Task<Sr5CareerAugmentationPurchaseSnapshot> ConfirmCareerAugmentationPurchaseAsync(
        Sr5CareerAugmentationPurchaseSnapshot expected, Func<bool> currentPage, CancellationToken token)
        => RunAugmentationActionAsync(expected, currentPage,
            () => _careerAugmentationPurchaseService!.Confirm(expected, token), token, refresh: true);

    internal Task<Sr5CareerAugmentationPurchaseSnapshot> AcknowledgeCareerAugmentationPurchaseAsync(
        Sr5CareerAugmentationPurchaseSnapshot expected, Func<bool> currentPage, CancellationToken token,
        CharacterAugmentationKind kind = CharacterAugmentationKind.Bioware)
        => RunAugmentationActionAsync(expected, currentPage,
            () => _careerAugmentationPurchaseService!.Acknowledge(expected, kind), token);

    private Task<Sr5CareerAugmentationPurchaseSnapshot> RunAugmentationActionAsync(
        Sr5CareerAugmentationPurchaseSnapshot expected, Func<bool> currentPage,
        Func<Sr5CareerAugmentationPurchaseSnapshot> operation, CancellationToken token, bool refresh = false)
        => WithWorkspaceActivationGateAsync(async () =>
        {
            token.ThrowIfCancellationRequested();
            var original = RequireCommerceIssuance(expected);
            var workspace = expected.WorkspaceId;
            if (!currentPage() || _careerAugmentationPurchaseService is null || _commerceOwnerAdmission is null
                || original.WorkspaceId != workspace || original.DisplayOwnerContext is not { } stamp)
                throw new InvalidOperationException("The implant purchase page changed. Reload it.");
            var result = await Task.Run(() =>
            {
                token.ThrowIfCancellationRequested();
                if (!_commerceOwnerAdmission.TryEnter(stamp, workspace, out var lease))
                    throw new InvalidOperationException("The implant purchase owner changed.");
                using (lease)
                {
                    _ = RequireCommerceIssuance(expected);
                    if (!currentPage()) throw new OperationCanceledException("The implant page changed.");
                    token.ThrowIfCancellationRequested();
                    return operation();
                }
            }, token);
            // A completed save remains saved even if cancellation arrives during display refresh.
            // Do not issue the result against an unrelated owner/workspace or a departed page.
            if (refresh && (result.HasAppliedReceipt || result.Status == Sr5CareerAugmentationPurchaseStatus.Pending))
                await RefreshCommerceReceiptAsync(original, CancellationToken.None);
            if (!currentPage() || !CommerceOwnerAndWorkspaceCurrent(original))
                throw new OperationCanceledException("The purchase result can be checked by reopening implant recovery.");
            return IssueCommerceSnapshot(result, State);
        }, token);
}
