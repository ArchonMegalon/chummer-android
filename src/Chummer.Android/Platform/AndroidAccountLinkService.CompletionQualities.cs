using System.Text.Json;
using System.Security.Cryptography;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Run.Contracts.Completion;

namespace Chummer.Android.Platform;

public sealed partial class AndroidAccountLinkService
{
    // Callers must create and retain commands in the native decision journal.
    // Transport sends each supplied identity once; observation never retries it.
    public Task<AndroidCompletionRoundResult> ReadCompletionQualityBundleAsync(OwnerContextStamp owner,
        CompletionRoundRequest originalRequest, CancellationToken ct = default)
        => StartCompletionRequest(owner, originalRequest, "quality-status", true, ct);

    public Task<AndroidCompletionRoundResult> ReviewCompletionQualityBundleAsync(OwnerContextStamp owner,
        CompletionRoundRequest command, bool externalProcessingConsent, CancellationToken ct = default)
        => StartCompletionRequest(owner, command, "quality-review", externalProcessingConsent, ct);

    public Task<AndroidCompletionRoundResult> ConfirmCompletionQualityBundleAsync(OwnerContextStamp owner,
        CompletionRoundRequest command, bool externalProcessingConsent, CancellationToken ct = default)
        => StartCompletionRequest(owner, command, "quality-confirm", externalProcessingConsent, ct);

    internal static bool TryCaptureCompletionQuality(CompletionRoundRequest? original, out CompletionRoundRequest? captured)
    {
        captured = null;
        if (original is null) return false;
        if (original.Quality is not { } command) { captured = original; return true; }
        if (command.Selection is not { } selection
            || selection.SupportsQualityContactReviewV1 != original.SupportsQualityContactReviewV1) return false;
        try
        {
            if (!CopyQualityIds(selection.SelectedOptionIds, out var selected)
                || !CopyQualityIds(selection.RemovedOriginalOptionIds, out var removed)
                || !CopyQualityIds(selection.AcceptedNegativeOptionIds, out var negatives)
                || !CompletionEquipmentChoices.IsValid(selection.Equipment)) return false;
            captured = original with { Quality = command with { Selection = selection with
                { SelectedOptionIds = selected, RemovedOriginalOptionIds = removed, AcceptedNegativeOptionIds = negatives,
                    Equipment = CompletionEquipmentChoices.Copy(selection.Equipment) } } };
            return true;
        }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException)
        { return false; }
    }

    private static bool CopyQualityIds(IReadOnlyList<string>? values, out string[] copy)
    {
        copy = [];
        if (values is null || values.Count > 256) return false;
        int count = values.Count;
        copy = values.Take(257).ToArray();
        return copy.Length == count && values.Count == count && QualityIds(copy);
    }

    private static bool QualityIds(IReadOnlyList<string>? values)
        => values is not null && values.Count <= 256 && values.All(id => CompletionText(id, 256))
            && values.Distinct(StringComparer.Ordinal).Count() == values.Count;

    internal static bool ValidCompletionQualitySelection(CompletionQualityBundleSelection? selection)
        => selection is not null && selection.Mode is "suggested" or "custom" or "skip"
            && CharacterCreationFinalizationDigest.IsCanonical(selection.InputsSnapshotDigest)
            && CharacterCreationFinalizationDigest.IsCanonical(selection.CandidateDigest)
            && QualityIds(selection.SelectedOptionIds) && QualityIds(selection.RemovedOriginalOptionIds)
            && QualityIds(selection.AcceptedNegativeOptionIds) && CompletionEquipmentChoices.IsValid(selection.Equipment);

    internal static bool ValidCompletionQualityCommand(CompletionQualityBundleCommand? command, bool confirm)
        => command is not null && Guid.TryParseExact(command.OperationId, "N", out var id)
            && id != Guid.Empty && command.OperationId == id.ToString("N")
            && command.ExpectedRevision is >= 0 and < 64
            && command.ExplicitlyConfirmed == confirm && ValidCompletionQualitySelection(command.Selection)
            && (confirm ? CharacterCreationFinalizationDigest.IsCanonical(command.ExpectedReviewDigest)
                : command.ExpectedReviewDigest is null);

    internal static string CompletionQualityCommandDigest(CompletionQualityBundleCommand command)
    {
        string action = command.ExplicitlyConfirmed ? "quality-confirm" : "quality-review";
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(new { action, command }, CompletionRoundJson);
        try { return Convert.ToHexStringLower(SHA256.HashData(bytes)); }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    internal static bool ValidCompletionQualityObservation(CompletionRoundResponse response, CompletionRoundRequest original)
    {
        try { return ValidCompletionResponse(response, original, "quality-status"); }
        catch (Exception error) when (error is JsonException or ArgumentException or InvalidOperationException)
        { return false; }
    }

    private static bool ValidCompletionQualityWireMarkers(JsonElement body)
    {
        if (!body.TryGetProperty("qualityBundle", out var bundle) || bundle.ValueKind == JsonValueKind.Null) return true;
        if (bundle.ValueKind != JsonValueKind.Object) return false;
        if (!bundle.TryGetProperty("quote", out var quote) || quote.ValueKind == JsonValueKind.Null) return true;
        return quote.ValueKind == JsonValueKind.Object
            && quote.TryGetProperty("requiresExplicitConfirmation", out var consent) && consent.ValueKind == JsonValueKind.True
            && quote.TryGetProperty("isFinalCompletionPreview", out var preview) && preview.ValueKind == JsonValueKind.False;
    }

    private static bool ValidCompletionQualityProjection(CompletionRoundResponse response,
        CompletionRoundRequest original, string action)
    {
        var advice = response.CandidateAdvice;
        if (response.QualityBundle is not { } status)
            return response.State != "AwaitingQualities" && advice?.AcceptedQualities is null
                && advice?.QualityReviewDigest is null && advice?.CandidateRound is null
                && (original.Open?.QualityReviewSchema is null || advice is null)
                && (action is not ("quality-review" or "quality-confirm") || response.State is "canceled" or "deadline");
        if (original.Open is { QualityReviewSchema: null } || status.Revision is < 0 or > 64
            || response.State is not ("AwaitingQualities" or "ReadyForReview")
            || response.CancellationRequested || response.CanDispatch || response.PendingRound is not null
            || response.Limits is null || response.DeadlineUtc is not { } deadline
            || status.ExpiresUtc - deadline != TimeSpan.FromHours(24) - TimeSpan.FromSeconds(response.Limits.MaximumSeconds)
            || status.State is not ("awaiting-review" or "changes-required" or "awaiting-confirmation" or "confirmed"))
            return false;
        // A digest echo from an unaware reader cannot supply contact consent.
        if (status.Selection is { } choice
                && choice.SupportsQualityContactReviewV1 != original.SupportsQualityContactReviewV1
            || !original.SupportsQualityContactReviewV1 && status.Quote?.AddedContacts is { Count: > 0 })
            return false;
        bool confirmed = status.State == "confirmed";
        if (confirmed != (response.State == "ReadyForReview") || confirmed && status.Revision == 0
            || !confirmed && advice is not null) return false;
        var operation = status.LastOperation;
        if (status.Revision == 0 ? operation is not null : operation is null) return false;
        if (operation is not null && (!Guid.TryParseExact(operation.OperationId, "N", out var operationId)
            || operationId == Guid.Empty || operation.OperationId != operationId.ToString("N")
            || !CompletionDigest(operation.CommandDigest) || operation.Revision != status.Revision
            || operation.Action is not ("quality-review" or "quality-confirm")
            || (operation.Action == "quality-confirm") != confirmed)) return false;
        if (original.Quality is { } pendingCommand)
        {
            // A read may observe the predecessor or exact successor, including
            // an initial quote-less predecessor only when revision zero is expected.
            if (status.Revision < pendingCommand.ExpectedRevision || status.Revision > pendingCommand.ExpectedRevision + 1)
                return false;
            if (action is "quality-review" or "quality-confirm" && status.Revision != pendingCommand.ExpectedRevision + 1)
                return false;
        }
        if (status.Quote is not { } quote)
            return status.State == "awaiting-review" && status.Revision == 0 && status.Selection is null
                && advice is null && action is not ("quality-review" or "quality-confirm");
        if (!ValidCompletionQualitySelection(status.Selection) || quote.Schema != CompletionQualityBundleQuote.SchemaV1
            || quote.InputsSnapshotDigest != status.Selection!.InputsSnapshotDigest
            || quote.CandidateDigest != status.Selection.CandidateDigest
            || quote.SelectionDigest != CharacterCreationFinalizationDigest.Compute(status.Selection)
            || !CharacterCreationFinalizationDigest.IsCanonical(quote.ReviewDigest)
            || quote.ReviewDigest != CharacterCreationFinalizationDigest.Compute(quote with { ReviewDigest = string.Empty })
            || quote.PositiveBudget is null || quote.NegativeBudget is null || quote.Balances is null
            || quote.Blockers is null || quote.Blockers.Count > 256 || quote.Blockers.Any(b => !CompletionText(b, 1024))
            || quote.Options is null || quote.Options.Count > 512 || quote.Options.Any(row => row is null
                || !CompletionText(row.OptionId, 256) || string.IsNullOrWhiteSpace(row.Name)
                || row.Type is not ("Positive" or "Negative") || row.Change is not ("retained" or "added" or "removed")
                || row.SourceAnchorIds is null)
            || quote.Options.Select(row => row.OptionId).Distinct(StringComparer.Ordinal).Count() != quote.Options.Count
            || quote.CanConfirm && quote.Blockers.Count != 0
            || status.State == "awaiting-review" || (status.State != "changes-required") != quote.CanConfirm)
            return false;
        if (original.Quality is { } command)
        {
            if (status.Revision == command.ExpectedRevision + 1
                && (CharacterCreationFinalizationDigest.Compute(command.Selection) != quote.SelectionDigest
                    || command.ExplicitlyConfirmed != confirmed
                    || operation?.OperationId != command.OperationId
                    || operation.CommandDigest != CompletionQualityCommandDigest(command))) return false;
            if (confirmed && (command.ExpectedReviewDigest != quote.ReviewDigest || !command.ExplicitlyConfirmed)) return false;
        }
        if (!confirmed) return advice is null;
        return advice is { AcceptedQualities: not null, QualityReviewDigest: not null }
            && advice.CandidateRound is >= 1 && advice.CandidateRound < response.NextRound
            && advice.QualityReviewDigest == quote.ReviewDigest
            && CharacterCreationFinalizationDigest.Compute(advice.AcceptedQualities) == quote.SelectionDigest;
    }
}
