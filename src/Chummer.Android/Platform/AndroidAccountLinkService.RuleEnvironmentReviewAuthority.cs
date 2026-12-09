using System.Runtime.CompilerServices;
using Chummer.Application.Owners;
using Chummer.Contracts.Workspaces;
using Chummer.Infrastructure.Workspaces;

namespace Chummer.Android.Platform;

public sealed partial class AndroidAccountLinkService
{
    private readonly ConditionalWeakTable<byte[], RuleEnvironmentReviewAuthority> _downloadedOriginReviews = new();
    internal TimeProvider RuleEnvironmentReviewClock { get; set; } = TimeProvider.System;

    // Download custody is handed once to the native review. No archive copy, account
    // credential, serializable renewal token or replacement restore operation is kept.
    internal sealed class RuleEnvironmentReviewAuthority(AndroidAccountLinkService issuer, OwnerContextStamp owner,
        AndroidAccountOwnerState account, AndroidWorkspaceContinuationItem selected, FileWorkspaceStore store,
        WorkspaceOriginSnapshot? snapshot)
    {
        internal AndroidAccountLinkService Issuer { get; } = issuer;
        internal OwnerContextStamp Owner { get; } = owner;
        internal AndroidAccountOwnerState Account { get; } = account;
        internal AndroidWorkspaceContinuationItem Selected { get; } = selected;
        internal FileWorkspaceStore Store { get; } = store;
        internal WorkspaceOriginSnapshot? Snapshot { get; } = snapshot;
        private int _claimed;
        internal bool TryClaim() => Interlocked.CompareExchange(ref _claimed, 1, 0) == 0;
    }

    internal RuleEnvironmentReviewAuthority CaptureRuleEnvironmentReviewAuthority(OwnerContextStamp owner,
        AndroidWorkspaceContinuationItem selected, byte[] bytes)
    {
        if (!_downloadedOriginReviews.TryGetValue(bytes, out var authority)
            || !_downloadedOriginReviews.Remove(bytes) || authority.Owner != owner
            || !SameReviewedSelection(authority.Selected, selected)
            || selected.RuleEnvironment?.MatchesBytes(bytes) != true) throw InvalidEnvironment();
        RequireContinuationOwnerCurrent(authority.Account);
        return authority;
    }

    internal async Task RefreshRuleEnvironmentReviewAuthorityAsync(OwnerContextStamp owner,
        AndroidWorkspaceContinuationItem selected, RuleEnvironmentReviewAuthority? authority, CancellationToken ct)
    {
        if (authority is null || !ReferenceEquals(authority.Issuer, this) || authority.Owner != owner
            || !SameReviewedSelection(authority.Selected, selected) || !authority.TryClaim()) throw InvalidEnvironment();
        RequireContinuationOwnerCurrent(authority.Account);
        ct.ThrowIfCancellationRequested();
        if (authority.Snapshot is not { } reviewed) return; // History-free ordinary review.
        var grant = await ReadContinuationGrantAsync(authority.Account, ct);
        if (WorkspaceOriginProtocol.Fresh(reviewed.IssuedAt, reviewed.ExpiresAt,
                RuleEnvironmentReviewClock.GetUtcNow().ToUnixTimeSeconds())) return;
        if (!ReferenceEquals(_originStore?.Invoke(), authority.Store)) throw InvalidEnvironment();
        var owners = _originOwners?.Invoke() ?? throw InvalidEnvironment();
        // RefreshAsync only requests a signed snapshot. Never EnsureEnrolledAsync:
        // a revoked/changed grant cannot silently obtain a new possession operation.
        var transport = new OriginTransport(this, authority.Account, grant) { ReviewedAuthority = reviewed };
        await WorkspaceOriginEnrollmentClient.RefreshAsync(authority.Store.WorkspaceOriginTrust, owners, owner,
            grant.InstallationId, Guid.NewGuid(), reviewed.Request.HistoryDigest, transport, ct);
        RequireContinuationOwnerCurrent(authority.Account);
        ct.ThrowIfCancellationRequested();
    }

    private static bool SameReviewedSelection(AndroidWorkspaceContinuationItem reviewed, AndroidWorkspaceContinuationItem current)
        => reviewed.Character.WorkspaceId == current.Character.WorkspaceId
            && reviewed.RemoteRevision == current.RemoteRevision && reviewed.ServerToken == current.ServerToken
            && reviewed.RuleEnvironment == current.RuleEnvironment;

    // Only the read nonce/operation and the 120-second issuance window may change.
    // Core independently verifies the signature, freshness, custody and final fence.
    private static bool SameReviewedOriginAuthority(WorkspaceOriginSnapshot reviewed, WorkspaceOriginSnapshot current)
        => current is not null && reviewed.OwnerId == current.OwnerId && reviewed.OwnerEpoch == current.OwnerEpoch
            && reviewed.Revision == current.Revision && !reviewed.Erased && !current.Erased
            && reviewed.Request.InstallationId == current.Request.InstallationId
            && reviewed.Request.OriginId == current.Request.OriginId && reviewed.Request.PublicKey == current.Request.PublicKey
            && reviewed.Request.HistoryDigest == current.Request.HistoryDigest
            && current.Origins is not null && reviewed.Origins.SequenceEqual(current.Origins);
}
