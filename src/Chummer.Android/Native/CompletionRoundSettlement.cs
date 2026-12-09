using Chummer.Android.Platform;
using System.Text.Json.Serialization;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Presentation.Creation;

namespace Chummer.Android.Native;

internal enum CompletionRoundDisposition { Discarded, AppliedDraft, AppliedCareer }

// A local control-flow witness from the already authenticated account transport.
// It never restores a Core proposal, authorizes Apply or dispatches a paid job.
// The caller must recheck/hold the current owner when persisting disposition.
internal sealed class CompletionRoundSettlement
{
    internal CompletionRoundCustody Custody { get; }
    internal OwnerContextStamp Owner { get; }
    internal long Version { get; }
    internal int NextRound { get; }
    internal string ResponseDigest { get; }
    internal bool Canceled { get; private init; }

    private CompletionRoundSettlement(CompletionRoundCustody custody, OwnerContextStamp owner,
        long version, int nextRound, string responseDigest)
        => (Custody, Owner, Version, NextRound, ResponseDigest) =
            (custody, owner, version, nextRound, responseDigest);

    internal static CompletionRoundSettlement? Observe(CompletionRoundCustody custody,
        OwnerContextStamp owner, AndroidCompletionRoundResult result)
    {
        if (custody.Retirement is not null || !custody.CanRead(owner)
            || custody.LastCommand.Round is not { } round
            || custody.LastCommand.ExpectedVersion is not { } fromVersion
            || result.Outcome != AndroidCompletionRoundOutcome.Response
            || result.Error != AndroidCompletionRoundError.None || result.RequiresStatusReconciliation
            || result.Response is not { } response
            || response.Schema != custody.Original.Schema || response.OpenId != custody.Original.OpenId
            || response.State != nameof(CompletionOodaOutcome.ReadyForReview)
            || response.CandidateAdvice is null || response.CanDispatch
            || response.PendingRound is not null || response.CancellationRequested
            || response.PaidStatus is not (null or "Completed")
            || response.Version != fromVersion + 2 || response.NextRound != round
            || response.Limits != custody.Original.Open!.Limits
            || custody.Original.Open.QualityReviewSchema is not null
                && !CreationCompletionCustodyJournal.ConfirmedQualityMatches(custody, response))
            return null;
        // Canonical selection terminates the current round without advancing it.
        // Cold settled readback may legitimately omit PaidStatus. This must
        // remain the exact settled Hub projection, not any terminal status.
        return new(custody, owner, response.Version, response.NextRound,
            CharacterCreationFinalizationDigest.Compute(response));
    }
    internal static CompletionRoundSettlement? ObserveCancellation(CompletionRoundCustody custody,
        OwnerContextStamp owner, AndroidCompletionRoundResult result)
    {
        if (custody.Retirement is not null || !custody.CanRead(owner)
            || result.Outcome != AndroidCompletionRoundOutcome.Response || result.Error != AndroidCompletionRoundError.None
            || result.RequiresStatusReconciliation || result.Response is not { } response
            || response.Schema != custody.Original.Schema || response.OpenId != custody.Original.OpenId
            || response.State != "canceled" || !response.CancellationRequested || response.CanDispatch
            || response.PendingRound is not null || response.CandidateAdvice is not null
            || response.PartialCandidateAdvice is not null || response.QualityBundle is not null
            || response.PaidStatus is not (null or "Completed") || response.Limits != custody.Original.Open!.Limits
            || !CancellationVersionMatches(custody, response.Version, response.NextRound)) return null;
        // A cancellation with an unresolved paid attempt is deliberately not terminal.
        return new(custody, owner, response.Version, response.NextRound,
            CharacterCreationFinalizationDigest.Compute(response)) { Canceled = true };
    }

    internal static bool CancellationVersionMatches(CompletionRoundCustody custody, long version, int nextRound)
        => custody.LastCommand.Round is { } round && custody.LastCommand.ExpectedVersion is { } prior
            ? version == prior + 1 && nextRound == round // canceled before dispatch
                || version == prior + 3 && nextRound == round + 1 // reserved, settled, canceled
            : custody.LastCommand.Open is not null && version == 2 && nextRound == 1;
}

// Durable history only: no provider output, character contents or credentials.
internal sealed record CompletionRoundRetirement(CompletionRoundDisposition Disposition,
    long Version, int NextRound, string ResponseDigest, string ObservedOwnerDigest)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Canceled { get; init; }
}
