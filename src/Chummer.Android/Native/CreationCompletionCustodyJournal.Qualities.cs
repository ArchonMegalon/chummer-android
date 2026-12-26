using System.Text.Json;
using Chummer.Android.Platform;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Run.Contracts.Completion;

namespace Chummer.Android.Native;

// Durable decisions and reconciliation selectors only. No provider output,
// Core plan, proposal or capability can be recovered from this record.
internal sealed record CompletionQualityCustody(long Revision, DateTimeOffset DeadlineUtc,
    DateTimeOffset ExpiresUtc, CompletionQualityBundleSelection Selection, string ReviewDigest,
    bool CanConfirm, bool Confirmed, CompletionQualityBundleOperationReceipt? LastOperation,
    string[] OperationIds, CompletionRoundRequest? PendingCommand)
{
    public override string ToString() => nameof(CompletionQualityCustody);
}

public sealed partial class CreationCompletionCustodyJournal
{
    private static readonly JsonSerializerOptions QualityWireJson = new(JsonSerializerDefaults.Web);

    // Caller holds the current owner/workspace lease. Flush before signing or
    // dispatch; a rejected or uncertain transport result never clears this fence.
    internal bool BeginQualityCommand(CompletionRoundCustody original, OwnerContextStamp owner,
        CompletionRoundRequest command, out CompletionRoundCustody? updated)
    {
        updated = null;
        if (!AndroidAccountLinkService.TryCaptureCompletionQuality(command, out var captured)
            || captured?.Quality is null || !ValidQualityRequest(original, captured)) return false;
        lock (Gate)
        {
            try
            {
                var envelope = ReadEnvelopeLocked();
                var rows = envelope.Rounds ?? [];
                int index = Array.FindIndex(rows, row => SameRoundCustody(row, original));
                if (index < 0 || rows[index].Retirement is not null || !rows[index].CanRead(owner)
                    || rows[index].Quality is not { Confirmed: false, PendingCommand: null } state
                    || state.ExpiresUtc <= DateTimeOffset.UtcNow
                    || !QualityCommandMatchesState(rows[index], state, captured)
                    || state.OperationIds.Contains(captured.Quality.OperationId, StringComparer.Ordinal)) return false;
                var next = rows[index] with { Quality = state with
                {
                    PendingCommand = captured,
                    OperationIds = [.. state.OperationIds, captured.Quality.OperationId]
                } };
                ValidateRound(next);
                rows = rows.ToArray();
                rows[index] = next;
                // An ordinary full journal is a refusal, not corruption. Preserve
                // existing pending decisions and keep read-only recovery available.
                if (!FitsRoundUpdate(envelope, rows)) return false;
                WriteLocked(envelope.Rows, rows);
                updated = next;
                return true;
            }
            catch { _faulted = true; throw; }
        }
    }

    // Only already authenticated transport observations are admitted. This is
    // local custody, not a replacement for fresh Core review or Apply authority.
    internal bool ObserveQualityRound(CompletionRoundCustody original, OwnerContextStamp owner,
        AndroidCompletionRoundResult result, out CompletionRoundCustody? updated)
    {
        updated = null;
        lock (Gate)
        {
            try
            {
                var envelope = ReadEnvelopeLocked();
                var rows = envelope.Rounds ?? [];
                int index = Array.FindIndex(rows, row => SameRoundCustody(row, original));
                if (index < 0 || !rows[index].CanRead(owner) || rows[index].Retirement is not null
                    || result.Outcome != AndroidCompletionRoundOutcome.Response
                    || result.Error != AndroidCompletionRoundError.None || result.RequiresStatusReconciliation
                    || result.Response is not { } response || !ValidQualityResponse(rows[index], response)) return false;
                var current = rows[index];
                var status = response.QualityBundle!;
                // Expiry removes quote authority, not an exact acknowledgement.
                // Only a locally retained confirmation may settle after expiry;
                // neither a fresh quote nor an unconfirmed decision is adopted.
                if (status.ExpiresUtc <= DateTimeOffset.UtcNow
                    && (status.State != "confirmed" || current.Quality is not { Confirmed: true, PendingCommand: null }
                        and not { PendingCommand.Quality.ExplicitlyConfirmed: true })) return false;
                var quote = status.Quote!;
                var selection = CopyQualitySelection(status.Selection!);
                if (CharacterCreationFinalizationDigest.Compute(selection) != quote.SelectionDigest) return false;
                CompletionQualityCustody nextState;
                if (current.Quality is not { } state)
                {
                    // A fresh local decision journal cannot adopt another client's
                    // committed command as if it had dispatched it itself.
                    if (status.Revision != 0 || status.LastOperation is not null) return false;
                    nextState = new(0, response.DeadlineUtc!.Value, status.ExpiresUtc,
                        selection, quote.ReviewDigest, quote.CanConfirm,
                        false, null, [], null);
                }
                else
                {
                    if (state.DeadlineUtc != response.DeadlineUtc || state.ExpiresUtc != status.ExpiresUtc
                        || state.Selection.CandidateDigest != status.Selection!.CandidateDigest) return false;
                    if (status.Revision == state.Revision)
                    {
                        if (!QualityProjectionMatches(state, status)) return false;
                        // Still pending, or a byte-stable repeat of an acknowledgement.
                        // Observation alone never reposts, abandons or replaces a command.
                        updated = current;
                        return true;
                    }
                    if (state.PendingCommand?.Quality is not { } pending
                        || status.Revision != state.Revision + 1
                        || status.LastOperation?.OperationId != pending.OperationId
                        || status.LastOperation.CommandDigest != AndroidAccountLinkService.CompletionQualityCommandDigest(pending)
                        || quote.SelectionDigest != CharacterCreationFinalizationDigest.Compute(pending.Selection)
                        || (status.State == "confirmed") != pending.ExplicitlyConfirmed) return false;
                    nextState = state with
                    {
                        Revision = status.Revision, Selection = selection,
                        ReviewDigest = quote.ReviewDigest, CanConfirm = quote.CanConfirm,
                        Confirmed = status.State == "confirmed", LastOperation = status.LastOperation,
                        PendingCommand = null
                    };
                }
                var next = current with { Quality = nextState };
                ValidateRound(next);
                rows = rows.ToArray();
                rows[index] = next;
                if (!FitsRoundUpdate(envelope, rows)) return false;
                WriteLocked(envelope.Rows, rows);
                updated = next;
                return true;
            }
            catch { _faulted = true; throw; }
        }
    }

    internal static bool ConfirmedQualityMatches(CompletionRoundCustody row, CompletionRoundResponse response)
        => row.Quality is { Confirmed: true, PendingCommand: null } state
            && ConfirmedQualityCommand(row) is not null
            && ValidQualityResponse(row, response) && state.DeadlineUtc == response.DeadlineUtc
            && QualityProjectionMatches(state, response.QualityBundle!);

    // Reconstruct only the exact acknowledged wire command for comparison after
    // restart. Its authenticated digest must match; this never authorizes POST.
    internal static CompletionRoundRequest? ConfirmedQualityCommand(CompletionRoundCustody row)
    {
        if (row.Quality is not { Confirmed: true, PendingCommand: null, Revision: > 0,
                LastOperation: { Action: "quality-confirm" } receipt } state) return null;
        var command = new CompletionQualityBundleCommand(receipt.OperationId, state.Revision - 1,
            CopyQualitySelection(state.Selection), state.ReviewDigest, true);
        if (state.Selection.SupportsQualityContactReviewV1 != row.Original.SupportsQualityContactReviewV1
            || receipt.Revision != state.Revision
            || AndroidAccountLinkService.CompletionQualityCommandDigest(command) != receipt.CommandDigest) return null;
        return row.Original with { Open = null, Round = null, ExpectedVersion = null, Quality = command };
    }

    private static bool ValidQualityResponse(CompletionRoundCustody row, CompletionRoundResponse response)
        => row.Original.Open?.QualityReviewSchema == CompletionQualityBundleQuote.SchemaV1
            && row.LastCommand is { Round: { } round, ExpectedVersion: { } version }
            && response.Version == version + 2 && response.NextRound == round
            && response.Limits == row.Original.Open.Limits
            && response.PaidStatus is null or "Completed"
            && response.QualityBundle is { Selection: { } selection, Quote: { } } status
            && selection.InputsSnapshotDigest == row.InputsDigest
            && AndroidAccountLinkService.ValidCompletionQualityObservation(response,
                row.Quality?.PendingCommand ?? row.Original);

    private static bool QualityProjectionMatches(CompletionQualityCustody state, CompletionQualityBundleStatus status)
        => state.Revision == status.Revision && state.ExpiresUtc == status.ExpiresUtc
            && state.LastOperation == status.LastOperation && state.Confirmed == (status.State == "confirmed")
            && status.Quote is { } quote && state.CanConfirm == quote.CanConfirm
            && state.ReviewDigest == quote.ReviewDigest
            && CharacterCreationFinalizationDigest.Compute(state.Selection) == quote.SelectionDigest;

    private static CompletionQualityBundleSelection CopyQualitySelection(CompletionQualityBundleSelection selection)
        => selection with { SelectedOptionIds = selection.SelectedOptionIds.ToArray(),
            RemovedOriginalOptionIds = selection.RemovedOriginalOptionIds.ToArray(),
            AcceptedNegativeOptionIds = selection.AcceptedNegativeOptionIds.ToArray() };

    private static bool ValidQualityRequest(CompletionRoundCustody row, CompletionRoundRequest command)
        => command.Schema == row.Original.Schema && command.InstallationId == row.Original.InstallationId
            && command.OpenId == row.Original.OpenId && command.Open is null
            && command.SupportsQualityContactReviewV1 == row.Original.SupportsQualityContactReviewV1
            && command.Quality?.Selection.SupportsQualityContactReviewV1 == command.SupportsQualityContactReviewV1
            && command.Round is null && command.ExpectedVersion is null && command.Quality is { } quality
            && AndroidAccountLinkService.ValidCompletionQualityCommand(quality, quality.ExplicitlyConfirmed)
            && JsonSerializer.SerializeToUtf8Bytes(command, QualityWireJson).Length <= 8192;

    private static bool QualityCommandMatchesState(CompletionRoundCustody row, CompletionQualityCustody state,
        CompletionRoundRequest request)
        => request.Quality is { } command && command.ExpectedRevision == state.Revision
            && command.Selection.InputsSnapshotDigest == row.InputsDigest
            && command.Selection.CandidateDigest == state.Selection.CandidateDigest
            && (!command.ExplicitlyConfirmed || state.CanConfirm
                && command.ExpectedReviewDigest == state.ReviewDigest
                && CharacterCreationFinalizationDigest.Compute(command.Selection)
                    == CharacterCreationFinalizationDigest.Compute(state.Selection));

    private static void ValidateQualityCustody(CompletionRoundCustody row)
    {
        if (row.Quality is not { } state) return;
        if (row.Original.Open?.QualityReviewSchema != CompletionQualityBundleQuote.SchemaV1
            || row.LastCommand.Round is null || row.LastCommand.ExpectedVersion is null
            || state.Revision is < 0 or > 64 || state.DeadlineUtc == default
            || state.ExpiresUtc - state.DeadlineUtc != TimeSpan.FromHours(24)
                - TimeSpan.FromSeconds(row.Original.Open.Limits.MaximumSeconds)
            || !AndroidAccountLinkService.ValidCompletionQualitySelection(state.Selection)
            || state.Selection.SupportsQualityContactReviewV1 != row.Original.SupportsQualityContactReviewV1
            || state.Selection.InputsSnapshotDigest != row.InputsDigest || !Hash(state.ReviewDigest)
            || state.OperationIds is null || state.OperationIds.Length > 64
            || state.OperationIds.Length != state.Revision + (state.PendingCommand is null ? 0 : 1)
            || state.OperationIds.Any(id => !Guid.TryParseExact(id, "N", out var parsed)
                || parsed == Guid.Empty || id != parsed.ToString("N"))
            || state.OperationIds.Distinct(StringComparer.Ordinal).Count() != state.OperationIds.Length
            || state.Confirmed && (!state.CanConfirm || state.PendingCommand is not null))
            throw new IOException("Invalid completion Quality custody.");
        if (state.Revision == 0 ? state.LastOperation is not null || state.Confirmed
            : state.LastOperation is not { } operation || operation.Revision != state.Revision
                || operation.OperationId != state.OperationIds[checked((int)state.Revision - 1)]
                || !ContinuationHash(operation.CommandDigest)
                || operation.Action is not ("quality-review" or "quality-confirm")
                || (operation.Action == "quality-confirm") != state.Confirmed)
            throw new IOException("Invalid completion Quality acknowledgement.");
        if (state.PendingCommand is { } pending && (!ValidQualityRequest(row, pending)
            || !QualityCommandMatchesState(row, state, pending)
            || state.OperationIds[^1] != pending.Quality!.OperationId))
            throw new IOException("Invalid pending completion Quality decision.");
    }
}
