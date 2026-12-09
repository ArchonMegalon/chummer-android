using System.Text.Json.Serialization;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Run.Contracts.Completion;
using Chummer.Presentation.Creation;

namespace Chummer.Android.Native;

// Recovery selectors only. Never deserialize a Core graph, session, owner capability
// or candidate history from disk. LastCommand is flushed BEFORE every paid dispatch.
internal sealed record CompletionRoundCustody(
    string Owner, string Authority, long Transition, string Workspace,
    long ContentRevision, long SavedRevision, string InputsDigest, string ScopeDigest,
    CompletionRoundRequest Original, CompletionRoundRequest LastCommand)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CompletionRoundRetirement? Retirement { get; init; }

    // Optional comparison metadata. Null preserves old serialized fences and hashes;
    // recovery never manufactures a newer identity or a live execution capability.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CompletionOodaRequestSemantics? RequestSemantics { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CompletionQualityCustody? Quality { get; init; }

    internal bool SameOwner(OwnerContextStamp owner)
        => owner.IsValid && !owner.Owner.IsLocalSingleUser && Owner == owner.Owner.Value;

    internal bool CanRead(OwnerContextStamp owner)
        => SameOwner(owner) && (Authority != owner.AuthorityInstanceId || Transition == owner.TransitionRevision);

    public override string ToString() => nameof(CompletionRoundCustody);
}

public sealed partial class CreationCompletionCustodyJournal
{
    internal CompletionRoundCustody[] ReadRounds()
    {
        lock (Gate)
        {
            try { return ReadEnvelopeLocked().Rounds ?? []; }
            catch { _faulted = true; throw; }
        }
    }

    internal CompletionRoundCustody[] ReadActiveRounds()
        => ReadRounds().Where(row => row.Retirement is null).ToArray();

    internal bool BeginRound(CompletionRoundCustody row)
    {
        lock (Gate)
        {
            try
            {
                var envelope = ReadEnvelopeLocked();
                ValidateRound(row);
                var rounds = envelope.Rounds ?? [];
                if (row.Retirement is not null || row.Quality is not null
                    || envelope.Rows.Length + rounds.Length >= RunnerSessionCoordinator.PendingCreationCompletionCapacity
                    || rounds.Any(x => x.Original.OpenId == row.Original.OpenId)
                    || rounds.Any(x => x.Retirement is null && x.Owner == row.Owner && x.Workspace == row.Workspace)
                    || envelope.Rows.Any(x => x.Owner == row.Owner && x.Workspace == row.Workspace))
                    return false;
                WriteLocked(envelope.Rows, [.. rounds, row]);
                return true;
            }
            catch { _faulted = true; throw; }
        }
    }

    internal CompletionRoundCustody AdvanceRound(CompletionRoundCustody original, CompletionRoundRequest command)
    {
        lock (Gate)
        {
            try
            {
                var envelope = ReadEnvelopeLocked();
                var rows = envelope.Rounds ?? [];
                int index = Array.FindIndex(rows, row => SameRoundCustody(row, original));
                if (index < 0 || original.Retirement is not null || original.Quality is not null
                    || command.Open is not null || command.Round is null
                    || command.Round != (original.LastCommand.Round ?? 0) + 1
                    || command.ExpectedVersion <= (original.LastCommand.ExpectedVersion ?? 0))
                    throw new IOException("Completion round identity differs.");
                var next = original with { LastCommand = command };
                ValidateRound(next);
                rows[index] = next;
                WriteLocked(envelope.Rows, rows);
                return next;
            }
            catch { _faulted = true; throw; }
        }
    }

    // Retire only a witnessed settled operation after an explicit disposition.
    // Keep every historical selector and dispatch fence; saturation fails closed.
    // Caller holds the current owner lease. This does not confer Core Apply authority.
    internal bool RetireRound(CompletionRoundSettlement settled, OwnerContextStamp owner,
        CompletionRoundDisposition disposition)
    {
        lock (Gate)
        {
            try
            {
                if (settled.Owner != owner || !settled.Custody.CanRead(owner)
                    || !Enum.IsDefined(disposition)
                    || settled.Canceled && disposition != CompletionRoundDisposition.Discarded)
                    return false;
                var envelope = ReadEnvelopeLocked();
                var rows = envelope.Rounds ?? [];
                int index = Array.FindIndex(rows,
                    row => row.Original.OpenId == settled.Custody.Original.OpenId);
                if (index < 0 || !SameRoundCustody(rows[index] with { Retirement = null }, settled.Custody))
                    return false;
                var retirement = new CompletionRoundRetirement(disposition, settled.Version,
                    settled.NextRound, settled.ResponseDigest,
                    CharacterCreationFinalizationDigest.Compute(owner)) { Canceled = settled.Canceled };
                if (rows[index].Retirement is { } existing)
                    return existing == retirement;
                var next = rows[index] with { Retirement = retirement };
                ValidateRound(next);
                rows[index] = next;
                WriteLocked(envelope.Rows, rows);
                return true;
            }
            catch { _faulted = true; throw; }
        }
    }
    private static void ValidateRounds(Envelope envelope)
    {
        var rounds = envelope.Rounds;
        if (rounds is null)
        {
            if (envelope.RoundsDigest is not null) throw new IOException("Invalid round custody.");
            return;
        }
        var active = rounds.Where(row => row.Retirement is null).ToArray();
        if (rounds.Length + envelope.Rows.Length > RunnerSessionCoordinator.PendingCreationCompletionCapacity
            || envelope.RoundsDigest != CharacterCreationFinalizationDigest.Compute(rounds)
            || active.Select(x => (x.Owner, x.Workspace)).Distinct().Count() != active.Length
            || rounds.Select(x => x.Original.OpenId).Distinct().Count() != rounds.Length)
            throw new IOException("Invalid round custody.");
        foreach (var row in rounds) ValidateRound(row);
    }

    private static void ValidateRound(CompletionRoundCustody row)
    {
        if (row is null || !Text(row.Owner) || !Text(row.Authority) || !Text(row.Workspace)
            || row.RequestSemantics is { } semantics && !semantics.IsSupported
            || row.Transition < 0 || row.ContentRevision < 0 || row.SavedRevision < 0
            || row.SavedRevision > row.ContentRevision || !Hash(row.InputsDigest) || !Hash(row.ScopeDigest)
            || row.Original is not { Open: { Purpose: "complete" } open } original
            || original.Schema != "chummer.completion-round/v1" || !Text(original.InstallationId)
            || !Guid.TryParseExact(original.OpenId, "N", out var id) || id == Guid.Empty
            || original.OpenId != id.ToString("N") || original.Round is not null || original.ExpectedVersion is not null
            || original.Quality is not null || row.LastCommand.Quality is not null
            || open.QualityReviewSchema is not (null or CompletionQualityBundleQuote.SchemaV1)
            || open.Selection.WorkspaceId != row.Workspace || open.Selection.RemoteRevision < 1
            || !ContinuationHash(open.Selection.ContinuationDigest) || string.IsNullOrWhiteSpace(open.Selection.ServerToken)
            || open.Selection.ServerToken.Length > 512 || open.Selection.ServerToken.Any(char.IsControl)
            || open.Limits is not { MaximumRounds: >= 2 and <= 8, MaximumCandidates: >= 1 and <= 7,
                MaximumSeconds: >= 1 and <= CompletionRoundLimits.MaximumCompleteSeconds }
            || !CompletionRoundLimits.SupportsDuration(open.Purpose, open.Limits.MaximumSeconds)
            || open.Limits.MaximumCandidates >= open.Limits.MaximumRounds
            || row.LastCommand.Schema != original.Schema || row.LastCommand.OpenId != original.OpenId
            || row.LastCommand.InstallationId != original.InstallationId
            || row.LastCommand.SupportsQualityContactReviewV1 != original.SupportsQualityContactReviewV1
            || original.SupportsQualityContactReviewV1 && open.QualityReviewSchema != CompletionQualityBundleQuote.SchemaV1
            || row.LastCommand != original && (row.LastCommand.Open is not null
                || row.LastCommand.Round is not (>= 1 and <= 8)
                || row.LastCommand.ExpectedVersion is not (>= 1 and <= 32)))
            throw new IOException("Invalid completion round identity.");
        ValidateQualityCustody(row);
        if (row.Retirement is { Canceled: true } canceled)
        {
            if (canceled.Disposition != CompletionRoundDisposition.Discarded
                || !CompletionRoundSettlement.CancellationVersionMatches(row, canceled.Version, canceled.NextRound)
                || !Hash(canceled.ResponseDigest) || !Hash(canceled.ObservedOwnerDigest))
                throw new IOException("Invalid canceled completion disposition.");
        }
        else if (row.Retirement is { } retired && (!Enum.IsDefined(retired.Disposition)
                || row.LastCommand.Round is not { } round
                || row.LastCommand.ExpectedVersion is not { } version
                || retired.Version != version + 2 || retired.NextRound != round
                || !Hash(retired.ResponseDigest) || !Hash(retired.ObservedOwnerDigest)
                || open.QualityReviewSchema is not null && row.Quality is not { Confirmed: true, PendingCommand: null }))
            throw new IOException("Invalid completion round disposition.");
    }

    private static bool SameRoundCustody(CompletionRoundCustody left, CompletionRoundCustody right)
        => CharacterCreationFinalizationDigest.Compute(left) == CharacterCreationFinalizationDigest.Compute(right);

    // Continuation wire identity is lower-case bare SHA-256. Core authority
    // digests above retain their separate canonical "sha256:" representation.
    private static bool ContinuationHash(string? value)
        => value is { Length: 64 } && value.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');
}
