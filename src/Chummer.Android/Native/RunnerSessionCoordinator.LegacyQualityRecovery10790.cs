using Chummer.Application.Characters;

namespace Chummer.Android.Native;

internal sealed class LegacyQualityFileReview10790(Sr5BeforeRunSustainedSpellFrame frame,
    CharacterLegacyQualityRecovery10790.Review quality)
{
    internal Sr5BeforeRunSustainedSpellFrame Frame { get; } = frame;
    internal CharacterLegacyQualityRecovery10790.Review Quality { get; } = quality;
    internal int ExportAttempted;
    internal bool NoDrugEffectsForPlay;
}

public sealed partial class RunnerSessionCoordinator
{
    private readonly ICharacterSourceDataResolver? _legacyQualityRecoverySources;

    internal bool CanReviewLegacyQuality10790(Sr5BeforeRunSustainedSpellFrame frame)
        => _legacyQualityRecoverySources is not null && frame.Owner.Owner.IsLocalSingleUser
            && frame.Retained is null && frame.Blocker is not null && IsBeforeRunSustainedSpellCurrent(frame);

    private async Task<string?> ReadLegacyQualityOriginal10790(Sr5BeforeRunSustainedSpellFrame frame, CancellationToken token)
    {
        if (!CanReviewLegacyQuality10790(frame)) return null;
        var result = await _client.GetWorkspaceAsync(frame.Selection.WorkspaceId, token);
        token.ThrowIfCancellationRequested();
        return CanReviewLegacyQuality10790(frame) && result.Success && result.Value is { } value
            && value.Id == frame.Selection.WorkspaceId && value.ContentRevision == frame.Selection.ContentRevision
            && value.SavedRevision == frame.Selection.SavedRevision && value.ContentRevision == value.SavedRevision
            ? value.Document.Content : null;
    }

    internal async Task<string?> DescribeLegacyImportBoundary10791Async(
        Sr5BeforeRunSustainedSpellFrame frame, CancellationToken token)
    {
        string? original = await ReadLegacyQualityOriginal10790(frame, token);
        if (original is null) return null;
        string? reason = await Task.Run(() => CharacterSheetDerivedQuery.Parse(original,
            _legacyQualityRecoverySources).UnavailableReason, token);
        token.ThrowIfCancellationRequested();
        if (!CanReviewLegacyQuality10790(frame)) return null;
        if (reason is not null && (reason.StartsWith("sheet:drug-", StringComparison.Ordinal)
            || reason == "sheet:owner-domain-unconsumed:drugs"))
            return "This runner has drug effects, timing or an inventory shape that Core cannot resolve. Carrying a drug is separate from using it; equipment and active-commlink flags do not establish an effect. The original items and effects are preserved. Active, pending and crash effects need supported saved state and rules before play; this copy review cannot clear them.";
        if (reason is not null && reason.StartsWith("sheet:vehicle-", StringComparison.Ordinal))
            return "This runner's vehicle modifications or equipment need further rules support for this play calculation. The vehicle, fitted items and recorded values are preserved. No spell catalog or preview is available yet.";
        if (reason is not null && reason.StartsWith("sheet:saved-bonus-source-mismatch:armors/", StringComparison.Ordinal)
            && reason.Contains("/armormods/", StringComparison.Ordinal))
            return "An armor modification's saved effect differs from the enabled installed rules. Review imported items for an available separate stock-copy choice. Keep the original if those rules are not intended. Campaign-specific effects require an authorized supported rules file; use Import portable runner (.chummer-runner) to review its frozen rules. No spell catalog or preview is available yet.";
        return reason is not null && reason.StartsWith("sheet:owner-child-semantics-unconsumed:armors/", StringComparison.Ordinal)
            && reason.EndsWith("/armormods", StringComparison.Ordinal)
            ? "Armor modifications need their own rules support before this runner can prepare sustained spells. The imported armor and modifications are preserved. No spell catalog or preview is available yet."
            : null;
    }

    internal async Task<LegacyQualityFileReview10790?> ReviewLegacyQuality10790Async(
        Sr5BeforeRunSustainedSpellFrame frame, CancellationToken token)
    {
        string? original = await ReadLegacyQualityOriginal10790(frame, token);
        if (original is null) return null;
        var review = await Task.Run(() => CharacterLegacyQualityRecovery10790.Prepare(original, _legacyQualityRecoverySources!), token);
        token.ThrowIfCancellationRequested();
        return CanReviewLegacyQuality10790(frame) && review is not null ? new(frame, review) : null;
    }

    internal async Task<string> ExportLegacyQuality10790Async(Sr5BeforeRunSustainedSpellFrame frame,
        LegacyQualityFileReview10790 review, CancellationToken token, Func<bool> pageCurrent)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token, _lifetime.Token);
        token = lifetime.Token;
        if (!ReferenceEquals(review.Frame, frame) || !pageCurrent() || Volatile.Read(ref review.ExportAttempted) != 0)
            return "This file export was already started or the review is no longer open. Check the selected file.";
        string? original = await ReadLegacyQualityOriginal10790(frame, token);
        if (original is null) return "The saved runner changed. Review it again before creating a copy.";
        byte[]? bytes = await Task.Run(() => CharacterLegacyQualityRecovery10790.CreateCopy(
            original, _legacyQualityRecoverySources!, review.Quality, review.NoDrugEffectsForPlay), token);
        token.ThrowIfCancellationRequested();
        if (bytes is null || !pageCurrent() || !CanReviewLegacyQuality10790(frame))
            return "The character or installed rules changed. Review again before creating a copy.";
        if (Interlocked.CompareExchange(ref review.ExportAttempted, 1, 0) != 0)
            return "This file export was already started. Check the selected file.";
        using var stream = new MemoryStream(bytes, writable: false);
        bool saved = await _documents.SaveAsAsync("runner-rule-recovery.chum5", "application/xml", stream, token);
        return saved
            ? "Saved a separate local file. Use Open character XML (.chum5) to open it and check the next blocker. Your original runner is unchanged."
            : "No completed file export was reported. Your original runner is unchanged. Check the selected destination before another export.";
    }
}
