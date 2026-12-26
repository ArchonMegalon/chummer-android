using System.Text.Json.Serialization;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Run.Contracts.Completion;
using Chummer.Presentation.Creation;

namespace Chummer.Android.Native;

// Exact settlement comparison only: no proposal, provider payload or authority.
internal sealed record CompletionCareerRoundLink(string OpenId, string CustodyDigest,
    string ObservedOwnerDigest, long Version, int NextRound, string ResponseDigest);

internal sealed record CompletionDraftRoundLink(string OpenId, string CustodyDigest,
    string ObservedOwnerDigest, long Version, int NextRound, string ResponseDigest);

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
    // History stays in the original bounded, digest-covered envelope. It consumes
    // bytes, never active slots. Each active round reserves its eventual Apply and
    // retirement before paid admission. The validated Apply shape has four text
    // fields of at most 256 characters (at most six JSON bytes each), fixed hashes
    // and an optional fixed-shape link; 8 KiB includes its envelope separator.
    private const int ReservedApplyBytes = 8 * 1024;
    private const int ReservedRetirementBytes = 512;

    private static bool UsesApplyReservation(CompletionCustody apply, CompletionRoundCustody round)
    {
        if (apply.DraftRound is not null)
        {
            try { ValidateDraftRound(apply, round, requireActive: true); return true; }
            catch (IOException) { return false; }
        }
        // Historical unlinked drafts reserve storage only, never settlement.
        if (apply.Draft && apply.CareerRound is null)
            return !apply.LocalOwner && apply.Owner == round.Owner && apply.Workspace == round.Workspace
                && apply.ContentRevision == round.ContentRevision && apply.SavedRevision == round.SavedRevision
                && (apply.Authority != round.Authority || apply.Transition == round.Transition);
        if (apply.CareerRound?.OpenId != round.Original.OpenId) return false;
        try { ValidateCareerRound(apply, round, requireActive: true); return true; }
        catch (IOException) { return false; } // Ambiguous Career rows keep their own slot.
    }

    private static int ReservedApplyCount(CompletionCustody[] rows, CompletionRoundCustody[]? rounds)
        => rounds?.Count(round => round.Retirement is null
            && !rows.Any(row => UsesApplyReservation(row, round))) ?? 0;

    private static int ActiveAdmissionSlots(CompletionCustody[] rows, CompletionRoundCustody[]? rounds)
        => rows.Length + (rounds?.Count(round => round.Retirement is null) ?? 0)
            + ReservedApplyCount(rows, rounds);

    private static long AdmissionBytes(CompletionCustody[] rows, CompletionRoundCustody[]? rounds)
        => SerializeEnvelope(rows, rounds).LongLength
            + (long)ReservedApplyBytes * ReservedApplyCount(rows, rounds)
            + (long)ReservedRetirementBytes * (rounds?.Count(round => round.Retirement is null) ?? 0);

    private static bool FitsAdmissionBytes(CompletionCustody[] rows, CompletionRoundCustody[]? rounds)
        => AdmissionBytes(rows, rounds) <= MaximumBytes;

    private static bool FitsRoundUpdate(Envelope envelope, CompletionRoundCustody[] rounds)
        => SerializeEnvelope(envelope.Rows, rounds).Length <= MaximumBytes
            // Old files did not reserve bytes. Keep their original recovery path;
            // new admissions must first fit the full reservation budget.
            && (!FitsAdmissionBytes(envelope.Rows, envelope.Rounds)
                || FitsAdmissionBytes(envelope.Rows, rounds));

    internal static CompletionCareerRoundLink CaptureCareerRoundLink(
        CompletionCustody row, CompletionRoundSettlement settled)
    {
        Validate(row);
        if (row.CareerRound is not null || settled.Canceled || !settled.Custody.CanRead(settled.Owner)
            || !row.SameOwner(settled.Owner)
            || row.OwnerStampDigest != CharacterCreationFinalizationDigest.Compute(settled.Owner))
            throw new IOException("Completion Career settlement differs.");
        var link = new CompletionCareerRoundLink(settled.Custody.Original.OpenId,
            CharacterCreationFinalizationDigest.Compute(settled.Custody),
            CharacterCreationFinalizationDigest.Compute(settled.Owner),
            settled.Version, settled.NextRound, settled.ResponseDigest);
        var linked = row with { CareerRound = link };
        Validate(linked);
        ValidateCareerRound(linked, settled.Custody, requireActive: true);
        return link;
    }

    internal static CompletionDraftRoundLink CaptureDraftRoundLink(
        CompletionCustody row, CompletionRoundSettlement settled)
    {
        Validate(row);
        if (!row.Draft || row.DraftRound is not null || settled.Canceled || !settled.Custody.CanRead(settled.Owner)
            || !row.SameOwner(settled.Owner)
            || row.OwnerStampDigest != CharacterCreationFinalizationDigest.Compute(settled.Owner))
            throw new IOException("Completion Draft settlement differs.");
        var link = new CompletionDraftRoundLink(settled.Custody.Original.OpenId,
            CharacterCreationFinalizationDigest.Compute(settled.Custody),
            CharacterCreationFinalizationDigest.Compute(settled.Owner),
            settled.Version, settled.NextRound, settled.ResponseDigest);
        var linked = row with { DraftRound = link };
        Validate(linked);
        ValidateDraftRound(linked, settled.Custody, requireActive: true);
        return link;
    }

    private static void ValidateDraftRoundLink(CompletionCustody row)
    {
        if (row.DraftRound is not { } link) return;
        if (!row.Draft || row.CareerRound is not null || row.LocalOwner || !Guid.TryParseExact(link.OpenId, "N", out var id)
            || id == Guid.Empty || link.OpenId != id.ToString("N") || !Hash(link.CustodyDigest)
            || !Hash(link.ObservedOwnerDigest) || link.ObservedOwnerDigest != row.OwnerStampDigest
            || link.Version <= 0 || link.NextRound <= 0 || !Hash(link.ResponseDigest))
            throw new IOException("Invalid completion Draft round link.");
    }

    private static CompletionRoundRetirement DraftRetirement(CompletionDraftRoundLink link)
        => new(CompletionRoundDisposition.AppliedDraft, link.Version, link.NextRound,
            link.ResponseDigest, link.ObservedOwnerDigest);

    private static void ValidateDraftRound(CompletionCustody row, CompletionRoundCustody round, bool requireActive)
    {
        var link = row.DraftRound ?? throw new IOException("Completion Draft round link is missing.");
        ValidateRound(round);
        var retirement = DraftRetirement(link);
        if (round.Original.OpenId != link.OpenId || round.Owner != row.Owner || round.Workspace != row.Workspace
            || round.ContentRevision != row.ContentRevision || round.SavedRevision != row.SavedRevision
            || round.Authority == row.Authority && round.Transition != row.Transition
            || round.Retirement is { } existing && (requireActive || existing != retirement)
            || CharacterCreationFinalizationDigest.Compute(round with { Retirement = null }) != link.CustodyDigest)
            throw new IOException("Completion Draft round custody differs.");
        ValidateRound(round with { Retirement = retirement });
    }

    private static int RequireDraftRoundIndex(Envelope envelope, CompletionCustody row, bool requireActive)
    {
        if (row.DraftRound is not { } link) return -1;
        int index = Array.FindIndex(envelope.Rounds ?? [], round => round.Original.OpenId == link.OpenId);
        if (index < 0) throw new IOException("Completion Draft round custody is missing.");
        if (envelope.Rounds!.Any(round => round.Original.OpenId != link.OpenId && round.Retirement is null
                && round.Owner == row.Owner && round.Workspace == row.Workspace))
            throw new IOException("Completion Draft round custody was superseded.");
        ValidateDraftRound(row, envelope.Rounds![index], requireActive);
        return index;
    }

    internal void ValidateDraftDispatch(CompletionCustody row)
    {
        lock (Gate)
        {
            try
            {
                var envelope = ReadEnvelopeLocked();
                if (!row.Draft || !envelope.Rows.Contains(row)) throw new IOException("Completion custody differs.");
                _ = RequireDraftRoundIndex(envelope, row, requireActive: true);
            }
            catch { _faulted = true; throw; }
        }
    }

    // The caller has matched the durable Core receipt, freshly reopened the
    // saved revision and completed navigation while retaining the read-owner
    // lease. One replacement retires Apply and only its exact witnessed round.
    internal void RetireDraftAfterNavigation(CompletionCustody row)
    {
        lock (Gate)
        {
            try
            {
                var envelope = ReadEnvelopeLocked();
                if (!row.Draft || !envelope.Rows.Contains(row)) throw new IOException("Completion custody differs.");
                int index = RequireDraftRoundIndex(envelope, row, requireActive: false);
                var rounds = envelope.Rounds;
                if (index >= 0 && rounds is not null)
                    rounds[index] = rounds[index] with { Retirement = DraftRetirement(row.DraftRound!) };
                // Legacy drafts have no witness: remove only their Apply row.
                WriteLocked(envelope.Rows.Where(current => current != row).ToArray(), rounds);
            }
            catch { _faulted = true; throw; }
        }
    }

    private static void ValidateCareerRoundLink(CompletionCustody row)
    {
        if (row.CareerRound is not { } link) return;
        if (row.Draft || row.LocalOwner || !Guid.TryParseExact(link.OpenId, "N", out var id)
            || id == Guid.Empty || link.OpenId != id.ToString("N") || !Hash(link.CustodyDigest)
            || !Hash(link.ObservedOwnerDigest) || link.ObservedOwnerDigest != row.OwnerStampDigest
            || link.Version <= 0 || link.NextRound <= 0 || !Hash(link.ResponseDigest))
            throw new IOException("Invalid completion Career round link.");
    }

    private static CompletionRoundRetirement CareerRetirement(CompletionCareerRoundLink link)
        => new(CompletionRoundDisposition.AppliedCareer, link.Version, link.NextRound,
            link.ResponseDigest, link.ObservedOwnerDigest);

    private static void ValidateCareerRound(CompletionCustody row, CompletionRoundCustody round, bool requireActive)
    {
        var link = row.CareerRound ?? throw new IOException("Completion Career round link is missing.");
        ValidateRound(round);
        var retirement = CareerRetirement(link);
        if (round.Original.OpenId != link.OpenId || round.Owner != row.Owner || round.Workspace != row.Workspace
            || round.ContentRevision != row.ContentRevision || round.SavedRevision != row.SavedRevision
            || round.Authority == row.Authority && round.Transition != row.Transition
            || round.Retirement is { } existing && (requireActive || existing != retirement)
            || CharacterCreationFinalizationDigest.Compute(round with { Retirement = null }) != link.CustodyDigest)
            throw new IOException("Completion Career round custody differs.");
        // Reuse the settled-version/next-round and confirmed-quality invariants.
        ValidateRound(round with { Retirement = retirement });
    }

    private static int RequireCareerRoundIndex(Envelope envelope, CompletionCustody row, bool requireActive)
    {
        if (row.CareerRound is not { } link) return -1;
        int index = Array.FindIndex(envelope.Rounds ?? [], round => round.Original.OpenId == link.OpenId);
        if (index < 0) throw new IOException("Completion Career round custody is missing.");
        if (envelope.Rounds!.Any(round => round.Original.OpenId != link.OpenId && round.Retirement is null
                && round.Owner == row.Owner && round.Workspace == row.Workspace))
            throw new IOException("Completion Career round custody was superseded.");
        ValidateCareerRound(row, envelope.Rounds![index], requireActive);
        return index;
    }

    // Recheck the retained Apply and exact active dispatch immediately before Core.
    // This observes existing custody; it cannot grant or reconstruct Apply authority.
    internal void ValidateCareerDispatch(CompletionCustody row)
    {
        lock (Gate)
        {
            try
            {
                var envelope = ReadEnvelopeLocked();
                if (!envelope.Rows.Contains(row)) throw new IOException("Completion custody differs.");
                _ = RequireCareerRoundIndex(envelope, row, requireActive: true);
            }
            catch { _faulted = true; throw; }
        }
    }

    // Caller has verified receipt, reopen and navigation and holds the current
    // owner lease. Keep the originally observed owner digest across cold restart.
    internal void RetireCareerAfterNavigation(CompletionCustody row)
    {
        lock (Gate)
        {
            try
            {
                var envelope = ReadEnvelopeLocked();
                if (row.Draft || !envelope.Rows.Contains(row)) throw new IOException("Completion custody differs.");
                int index = RequireCareerRoundIndex(envelope, row, requireActive: false);
                var rounds = envelope.Rounds;
                if (index >= 0 && rounds is not null)
                    rounds[index] = rounds[index] with { Retirement = CareerRetirement(row.CareerRound!) };
                // Legacy unlinked rows remove only Apply; never adopt by workspace.
                // Both changes share the existing single durable replacement.
                WriteLocked(envelope.Rows.Where(current => current != row).ToArray(), rounds);
            }
            catch { _faulted = true; throw; }
        }
    }

    internal CompletionRoundCustody[] ReadRounds()
        => ReadRoundsWithCapacity().Rounds;

    // Observe active/history rows and shared Apply/round capacity from the same
    // validated envelope. Callers project only the current runner's custody.
    internal (CompletionRoundCustody[] Rounds, bool AtCapacity) ReadRoundsWithCapacity()
    {
        lock (Gate)
        {
            try
            {
                var envelope = ReadEnvelopeLocked();
                var rounds = envelope.Rounds ?? [];
                return (rounds,
                    ActiveAdmissionSlots(envelope.Rows, rounds) + 2 > RunnerSessionCoordinator.PendingCreationCompletionCapacity
                    || AdmissionBytes(envelope.Rows, rounds) + ReservedApplyBytes + ReservedRetirementBytes >= MaximumBytes);
            }
            catch { _faulted = true; throw; }
        }
    }

    internal CompletionRoundCustody[] ReadActiveRounds()
        => ReadRounds().Where(row => row.Retirement is null).ToArray();

    internal bool BeginRound(CompletionRoundCustody row)
        => BeginRound(row, out _);

    internal bool BeginRound(CompletionRoundCustody row, out bool atCapacity)
    {
        atCapacity = false;
        lock (Gate)
        {
            try
            {
                var envelope = ReadEnvelopeLocked();
                ValidateRound(row);
                var rounds = envelope.Rounds ?? [];
                if (row.Retirement is not null || row.Quality is not null
                    || rounds.Any(x => x.Original.OpenId == row.Original.OpenId)
                    || rounds.Any(x => x.Retirement is null && x.Owner == row.Owner && x.Workspace == row.Workspace)
                    || envelope.Rows.Any(x => x.Owner == row.Owner && x.Workspace == row.Workspace))
                    return false;
                // Only a definite capacity-only refusal may use manual guidance.
                // Conflicts and uncertain writes retain original recovery semantics.
                var next = rounds.Append(row).ToArray();
                if (ActiveAdmissionSlots(envelope.Rows, next) > RunnerSessionCoordinator.PendingCreationCompletionCapacity
                    || !FitsAdmissionBytes(envelope.Rows, next))
                {
                    atCapacity = true;
                    return false;
                }
                WriteLocked(envelope.Rows, next);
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
                rows = rows.ToArray();
                rows[index] = next;
                if (!FitsRoundUpdate(envelope, rows)) throw new IOException("Completion custody capacity exceeded.");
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
        foreach (var row in rounds) ValidateRound(row);
        var active = rounds.Where(row => row.Retirement is null).ToArray();
        // Validate physical active rows, not new-admission reservations: old v1
        // files could contain eight active rounds. They must remain recoverable.
        // The unchanged MaximumBytes bounds history without dropping any old ID.
        if (active.Length + envelope.Rows.Length > RunnerSessionCoordinator.PendingCreationCompletionCapacity
            || envelope.RoundsDigest != CharacterCreationFinalizationDigest.Compute(rounds)
            || active.Select(x => (x.Owner, x.Workspace)).Distinct().Count() != active.Length
            || rounds.Select(x => x.Original.OpenId).Distinct().Count() != rounds.Length)
            throw new IOException("Invalid round custody.");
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
