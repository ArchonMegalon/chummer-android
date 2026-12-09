using System.Security.Cryptography;
using System.Text;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;

namespace Chummer.Android.Native;

/// <summary>
/// A read of the admitted local saved record, not campaign membership or GM
/// authority. Local character identity is the store-issued workspace UUID.
/// Non-UUID/imported aliases require an explicit host identity mapping; never
/// hash an arbitrary alias or borrow an identity from an unrelated receipt.
/// </summary>
public sealed record Sr5AfterRunGuidedFacts(
    OwnerContextStamp Owner,
    Guid LocalCharacterId,
    IReadOnlyList<CharacterAfterRunRewardReceipt> Rewards,
    IReadOnlyList<CharacterAfterRunSettlementReceiptLedgerEntry> Settlements)
{
    public string RunnerName { get; init; } = "";

    public bool IsExact(Sr5AfterRunWorkspaceSnapshot snapshot)
        => Owner.IsValid && snapshot.IsExact()
            && Sr5AfterRunWorkspaceSnapshot.IsContext(snapshot.CurrentContextDigest)
            && Guid.TryParseExact(snapshot.WorkspaceId.Value, "N", out var id)
            && id != Guid.Empty && id == LocalCharacterId
            && Rewards is not null && Settlements is not null
            && CharacterAfterRunRewardReceiptLedgerIntegrity.IsValidLedger(
                snapshot.WorkspaceId, snapshot.ContentRevision, Rewards)
            && CharacterAfterRunSettlementReceiptLedgerIntegrity.IsValidLedger(
                snapshot.WorkspaceId, snapshot.ContentRevision, Settlements);
}

public interface ISr5AfterRunGuidedIntakeSource
{
    bool TryReadIntake(CharacterWorkspaceId workspaceId,
        out Sr5AfterRunWorkspaceSnapshot snapshot, out string blocker);

    // Observation after dispatch is read-only. It must never retry a write.
    Sr5AfterRunManualProposalPublishResult ObservePublished(
        Sr5AfterRunManualProposalSubmission submission);
}

/// <summary>
/// Receipt selection and internal identities only; mechanics remain in Core.
/// IDs are domain-separated from the persisted logical reward, so reopening or
/// changing an unconfirmed draft cannot evade an existing settlement identity.
/// A local reward ID is explicitly local provenance, not an external run ID.
/// </summary>
public sealed class Sr5AfterRunGuidedDraft
{
    public Sr5AfterRunGuidedDraft(Sr5AfterRunWorkspaceSnapshot snapshot)
    {
        if (snapshot.GuidedFacts is not { } facts || !facts.IsExact(snapshot))
            throw new ArgumentException("The owner-bound saved reward context is unavailable.");
        Snapshot = snapshot;
        Choices = Array.AsReadOnly(facts.Rewards.Where(receipt => !facts.Settlements.Any(
            settled => settled.Receipt.Identity.ProposalId == IdentityFor(snapshot, receipt).ProposalId)).ToArray());
    }

    public Sr5AfterRunWorkspaceSnapshot Snapshot { get; }
    public IReadOnlyList<CharacterAfterRunRewardReceipt> Choices { get; }
    public CharacterAfterRunRewardReceipt? Selected { get; private set; }
    public CharacterAfterRunSettlementIdentity? Identity
        => Selected is { } receipt ? IdentityFor(Snapshot, receipt) : null;
    public Guid GmReviewId => Identity is { } id ? InternalId("gm-review", id.ProposalId.ToString("N")) : Guid.Empty;
    public Guid OwnerReviewId => Identity is { } id ? InternalId("owner-review", id.ProposalId.ToString("N")) : Guid.Empty;
    public Sr5AfterRunManualProposalSubmission? Dispatched { get; private set; }

    public bool Select(Guid rewardId)
    {
        if (Dispatched is not null) return false;
        var matches = Choices.Where(receipt => receipt.RewardId == rewardId).Take(2).ToArray();
        if (matches.Length != 1) return false;
        Selected = matches[0];
        return true;
    }

    public void ClearSelection()
    {
        if (Dispatched is null) Selected = null;
    }

    public bool IsCurrent(Sr5AfterRunWorkspaceSnapshot current)
        => current.GuidedFacts is { } facts && facts.IsExact(current)
            && current.WorkspaceId == Snapshot.WorkspaceId
            && current.ContentRevision == Snapshot.ContentRevision
            && current.CharacterProjectionDigest == Snapshot.CharacterProjectionDigest
            && current.CurrentContextDigest == Snapshot.CurrentContextDigest
            && facts.Owner == Snapshot.GuidedFacts!.Owner
            && (Selected is null || facts.Rewards.Any(r => r.RewardId == Selected.RewardId
                && r.ReceiptDigest == Selected.ReceiptDigest));

    public Sr5AfterRunManualProposalSubmission Freeze(Sr5AfterRunManualProposalSubmission submission)
    {
        if (Dispatched is not null) return Dispatched;
        if (Selected is null || submission.RecordedRewardId != Selected.RewardId
            || submission.Identity != Identity || !MatchesRecordedReward(Snapshot, submission))
            throw new InvalidOperationException("The selected saved reward changed.");
        Dispatched = submission with { ContactProposals = Array.AsReadOnly(submission.ContactProposals.ToArray()) };
        return Dispatched;
    }

    // Only a known rejection before/during validation permits editing again.
    // A lost reply leaves the original immutable submission for observation.
    public void Observe(Sr5AfterRunManualProposalPublishResult result)
    {
        if (!result.Published && !result.OutcomeUnknown) Dispatched = null;
    }

    public static CharacterAfterRunSettlementIdentity IdentityFor(
        Sr5AfterRunWorkspaceSnapshot snapshot, CharacterAfterRunRewardReceipt receipt)
        => new(InternalId("proposal", snapshot.WorkspaceId.Value + "/" + receipt.RewardId.ToString("N")),
            receipt.RewardId, snapshot.GuidedFacts!.LocalCharacterId);

    public static bool MatchesRecordedReward(Sr5AfterRunWorkspaceSnapshot snapshot,
        Sr5AfterRunManualProposalSubmission submission)
    {
        if (snapshot.GuidedFacts is not { } facts || !facts.IsExact(snapshot)
            || submission.ExpectedOwner != facts.Owner
            || submission.ExpectedCurrentContextDigest != snapshot.CurrentContextDigest
            || submission.WorkspaceId != snapshot.WorkspaceId
            || submission.ExpectedWorkspaceRevision != snapshot.ContentRevision)
            return false;
        var matches = facts.Rewards.Where(r => r.RewardId == submission.RecordedRewardId).Take(2).ToArray();
        if (matches.Length != 1) return false;
        var receipt = matches[0];
        return submission.Identity == IdentityFor(snapshot, receipt)
            && submission.KarmaAward == receipt.Command.KarmaAmount
            && submission.NuyenAward == receipt.Command.NuyenAmount
            // Use the exact Core receipt digest, without conversion or synthesis.
            && ReceiptDigest(receipt) is { } digest && submission.RewardReceiptDigest == digest
            && !facts.Settlements.Any(entry => entry.Receipt.Identity.ProposalId == submission.Identity.ProposalId);
    }

    public static string? ReceiptDigest(CharacterAfterRunRewardReceipt receipt)
        => CharacterAfterRunSettlementRules.IsCanonicalDigest(receipt.ReceiptDigest)
            ? receipt.ReceiptDigest : null;

    public static string ManualActor(Guid reviewId) => "local-attestation." + reviewId.ToString("N");

    public static bool TryManualReview(string name, string note, out string reason)
    {
        reason = $"Local attestation; identity/role unverified. {name.Trim()}: {note.Trim()}";
        return !string.IsNullOrWhiteSpace(name)
            && reason.Length <= CharacterAfterRunSettlementRules.MaximumTextLength;
    }

    public static IReadOnlyList<TimeSpan> CompletionOffsets(DateTime date, TimeSpan time, TimeZoneInfo zone)
    {
        DateTime wall = DateTime.SpecifyKind(date.Date.Add(time), DateTimeKind.Unspecified);
        return zone.IsInvalidTime(wall) ? [] : zone.IsAmbiguousTime(wall)
            ? zone.GetAmbiguousTimeOffsets(wall) : [zone.GetUtcOffset(wall)];
    }

    private static Guid InternalId(string purpose, string value)
    {
        byte[] digest = SHA256.HashData(Encoding.UTF8.GetBytes("chummer.android.after-run-guided/v1\0" + purpose + "\0" + value));
        return new Guid(digest.AsSpan(0, 16));
    }
}
