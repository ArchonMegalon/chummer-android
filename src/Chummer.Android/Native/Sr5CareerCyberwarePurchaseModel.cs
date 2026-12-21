using System.Globalization;
using System.Text.Json.Serialization;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;

namespace Chummer.Android.Native;

public static class Sr5CareerCyberwarePurchaseSchemas
{
    public const string CheckpointV1 = "chummer.android.sr5-career-cyberware-purchase.checkpoint.v1";
}

public static class Sr5CareerCyberwarePurchaseNotices
{
    public const string DraftUpdated = "cyberware-purchase-draft-updated";
    public const string DraftRestored = "cyberware-purchase-draft-restored";
    public const string ReviewStale = "cyberware-purchase-review-stale";
    public const string ReviewReady = "cyberware-purchase-review-ready";
    public const string CommitApplied = "cyberware-purchase-commit-applied";
    public const string CommitRecovered = "cyberware-purchase-commit-recovered";
    public const string CommitNotApplied = "cyberware-purchase-commit-not-applied";
    public const string RecoveryUnknown = "cyberware-purchase-recovery-unknown";
    public const string UndoApplied = "cyberware-purchase-undo-applied";
    public const string UndoExpired = "cyberware-purchase-undo-expired";
    public const string Reopened = "cyberware-purchase-reopened";
}

public enum Sr5CareerCyberwarePurchasePhase
{
    Editing = 0,
    Reviewed = 1,
    Applying = 2,
    Applied = 3,
    RecoveryUnknown = 4
}

public sealed record Sr5CareerCyberwarePurchaseCheckpoint(
    [property: JsonRequired] string SchemaId,
    [property: JsonRequired] CharacterWorkspaceId WorkspaceId,
    [property: JsonRequired] long BoundContentRevision,
    [property: JsonRequired] string BoundCharacterDigest,
    [property: JsonRequired] string BoundCatalogDigest,
    [property: JsonRequired] CharacterCyberwarePurchaseSelection Selection,
    [property: JsonRequired] Sr5CareerCyberwarePurchasePhase Phase,
    [property: JsonRequired] CharacterCyberwarePurchaseCommand? Command,
    [property: JsonRequired] CharacterCyberwarePurchaseUndoReceipt? Receipt)
{
    // Bound when recording the receipt; only Applied permits later-save
    // acknowledgement. The admitted store pair supplies owner isolation.
    public string? WorkspaceIncarnationId { get; init; }
    public bool UndoExpired { get; init; }

    public bool BelongsTo(CharacterWorkspaceId workspaceId)
        => string.Equals(SchemaId, Sr5CareerCyberwarePurchaseSchemas.CheckpointV1, StringComparison.Ordinal)
           && WorkspaceId == workspaceId
           && Selection is not null
           && BoundContentRevision >= 0
           && CharacterCyberwarePurchaseRules.IsCanonicalDigest(BoundCharacterDigest)
           && CharacterCyberwarePurchaseRules.IsCanonicalDigest(BoundCatalogDigest)
           && Enum.IsDefined(Phase)
           && (Phase == Sr5CareerCyberwarePurchasePhase.Editing
               ? Command is null : Command?.Selection is not null && Command.Selection == Selection)
           && (!UndoExpired || Phase == Sr5CareerCyberwarePurchasePhase.Applied)
           && (Phase != Sr5CareerCyberwarePurchasePhase.Applied || Receipt is not null)
           && (Receipt is null || Phase is Sr5CareerCyberwarePurchasePhase.Applying
               or Sr5CareerCyberwarePurchasePhase.Applied or Sr5CareerCyberwarePurchasePhase.RecoveryUnknown);

    public bool Matches(CharacterCyberwarePurchasePreparation preparation)
        => BoundContentRevision == preparation.ContentRevision
           && string.Equals(BoundCharacterDigest, preparation.CharacterDigest, StringComparison.Ordinal)
           && string.Equals(BoundCatalogDigest, preparation.CatalogDigest, StringComparison.Ordinal);

    public bool HasFreshReview(CharacterCyberwarePurchaseQuote quote)
        => Phase == Sr5CareerCyberwarePurchasePhase.Reviewed
           && Command is not null
           && Command.ExpectedContentRevision == BoundContentRevision
           && string.Equals(Command.ExpectedCharacterDigest, BoundCharacterDigest, StringComparison.Ordinal)
           && string.Equals(Command.ExpectedCatalogDigest, BoundCatalogDigest, StringComparison.Ordinal)
           && string.Equals(Command.ExpectedQuoteDigest, quote.QuoteDigest, StringComparison.Ordinal)
           && quote.SourceId == Selection.SourceId
           && quote.GradeId == Selection.GradeId
           && quote.Rating == Selection.Rating
           && Command.Selection == Selection;
}

// Only selection bounds and identity binding belong here. Core owns every
// expression, price, Essence calculation and purchase prerequisite.
public static class Sr5CareerCyberwarePurchaseSelectionModel
{
    public static bool TryParseRating(CharacterCyberwarePurchaseCatalogEntry source, string? text, out int rating)
        => int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out rating)
           && IsRatingAllowed(source, rating);

    public static bool IsRatingAllowed(CharacterCyberwarePurchaseCatalogEntry source, int rating)
        => source.MinimumRating >= 0
           && source.MaximumRating >= source.MinimumRating
           && rating >= source.MinimumRating
           && rating <= source.MaximumRating;

    public static bool IsAdmitted(
        CharacterCyberwarePurchasePreparation preparation,
        CharacterCyberwarePurchaseSelection selection)
    {
        var sources = preparation.Entries.Where(entry => entry.SourceId == selection.SourceId).Take(2).ToArray();
        return sources.Length == 1
            && IsRatingAllowed(sources[0], selection.Rating)
            && sources[0].Grades.Count(grade => grade.Id == selection.GradeId) == 1;
    }

    public static CharacterCyberwarePurchaseSelection ForSource(CharacterCyberwarePurchaseCatalogEntry source)
    {
        if (!IsRatingAllowed(source, source.MinimumRating) || source.Grades.Count == 0)
            throw new InvalidOperationException("The Cyberware source has no admitted rating or grade.");
        return Sr5CareerCyberwarePurchaseService.EmptySelection with
        {
            SourceId = source.SourceId,
            GradeId = source.Grades[0].Id,
            Rating = source.MinimumRating
        };
    }
}

// A form edit invalidates the displayed quote even if the user later types the
// old value again. A new canonical preview must be loaded before reviewing.
public sealed class Sr5CareerCyberwarePurchasePreview(Sr5CareerCyberwarePurchaseSnapshot snapshot)
{
    private bool _invalidated;

    public bool CanReview => !_invalidated && snapshot.CanReview;
    public bool CanConfirm => !_invalidated && snapshot.CanConfirm;
    public void Invalidate() => _invalidated = true;
}

public sealed record Sr5CareerCyberwarePurchaseSnapshot(
    CharacterWorkspaceId WorkspaceId,
    CharacterCyberwarePurchasePreparation? Preparation,
    CharacterCyberwarePurchaseSelection Selection,
    CharacterCyberwarePurchaseQuote? Quote,
    Sr5CareerCyberwarePurchaseCheckpoint? Checkpoint,
    string Notice,
    IReadOnlyList<string> Blockers)
{
    // Display-only Core result, reconstructed after receipt verification.
    // This is never persisted in the checkpoint or used to admit an action.
    public decimal? ReceiptInstalledEssence { get; init; }

    // A routine refresh after editing reads the same saved draft as a restart.
    // Only that exact edit can suppress the restoration message.
    public string NoticeAfterEdit(Sr5CareerCyberwarePurchaseCheckpoint? edited)
        => Notice == Sr5CareerCyberwarePurchaseNotices.DraftRestored
           && edited is { Phase: Sr5CareerCyberwarePurchasePhase.Editing }
           && edited == Checkpoint && edited.WorkspaceId == WorkspaceId && edited.Selection == Selection
            ? Sr5CareerCyberwarePurchaseNotices.DraftUpdated
            : Notice;

    public bool IsReady => !IsRecoveryUnknown && Preparation is { Exact: true } && Blockers.Count == 0;

    public bool HasMatchingQuote => IsReady
        && Quote is { Exact: true } quote
        && Sr5CareerCyberwarePurchaseSelectionModel.IsAdmitted(Preparation!, Selection)
        && quote.SourceId == Selection.SourceId
        && quote.GradeId == Selection.GradeId
        && quote.Rating == Selection.Rating
        && (Checkpoint is null || Checkpoint.BelongsTo(WorkspaceId)
            && Checkpoint.Matches(Preparation!) && Checkpoint.Selection == Selection);

    public bool CanReview => HasMatchingQuote
        && Checkpoint?.Phase is null or Sr5CareerCyberwarePurchasePhase.Editing;

    public bool CanEditSelection => IsReady
        && Checkpoint?.Phase is null or Sr5CareerCyberwarePurchasePhase.Editing or Sr5CareerCyberwarePurchasePhase.Reviewed;

    public bool CanConfirm => HasMatchingQuote
        && Checkpoint?.HasFreshReview(Quote!) == true;

    public bool HasAppliedReceipt
        => Checkpoint is
        {
            Phase: Sr5CareerCyberwarePurchasePhase.Applied,
            Receipt: { }
        };

    public bool IsUndoExpired => HasAppliedReceipt && Checkpoint!.UndoExpired;

    public bool CanUndo => IsReady && HasAppliedReceipt && !IsUndoExpired;

    public bool CanReopen => IsReady && HasAppliedReceipt;

    public bool IsRecoveryUnknown
        => Checkpoint?.Phase == Sr5CareerCyberwarePurchasePhase.RecoveryUnknown;

    public static Sr5CareerCyberwarePurchaseSnapshot Blocked(
        CharacterWorkspaceId workspaceId,
        params string[] blockers)
        => new(
            workspaceId,
            null,
            Sr5CareerCyberwarePurchaseService.EmptySelection,
            null,
            null,
            string.Empty,
            blockers.Where(static value => !string.IsNullOrWhiteSpace(value)).ToArray());
}

public interface ISr5CareerCyberwarePurchaseCheckpointStore
{
    Sr5CareerCyberwarePurchaseCheckpoint? Read(CharacterWorkspaceId workspaceId);

    void Write(Sr5CareerCyberwarePurchaseCheckpoint checkpoint);

    void Clear(CharacterWorkspaceId workspaceId);
}
