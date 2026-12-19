using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;

namespace Chummer.Android.Native;

public enum Sr5CareerAugmentationPurchaseStatus { Editing, Reviewed, Pending, Applied, NotApplied }

public sealed record Sr5CareerAugmentationOwner(string OwnerId, bool IsLocalSingleUser);

// The production adapter delegates both issuance and ABA checks to the existing owner lease.
public interface ISr5CareerAugmentationOwnerContext
{
    Sr5CareerAugmentationOwner RequireOwner(CharacterWorkspaceId workspace);
    T BindSnapshot<T>(CharacterWorkspaceId workspace, T snapshot) where T : class;
    void RequireSnapshot(CharacterWorkspaceId workspace, object snapshot);
}

public sealed record Sr5CareerAugmentationPending(
    CharacterAugmentationPurchaseCommand Command, bool WasTrustedLocalSingleUser, string? Rejection = null)
{
    // Private recovery identity, never included in the exported purchase command.
    // Omitting null preserves the exact shape and digest of legacy pending entries.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? WorkspaceIncarnationId { get; init; }

    public bool Matches(Sr5CareerAugmentationOwner owner, CharacterWorkspaceId workspace)
        => Command?.Binding is { } binding && Command.Selection is { Kind: CharacterAugmentationKind.Bioware or CharacterAugmentationKind.Cyberware }
            && (WorkspaceIncarnationId is null || Guid.TryParseExact(WorkspaceIncarnationId, "N", out Guid incarnation)
                && incarnation != Guid.Empty && incarnation.ToString("N") == WorkspaceIncarnationId)
            && binding.OwnerId == owner.OwnerId && binding.WorkspaceId == workspace.Value
            && WasTrustedLocalSingleUser == owner.IsLocalSingleUser
            && binding.OperationId != Guid.Empty && Command.NewExpenseId != Guid.Empty
            && Command.Selection.Quantity > 0 && Command.NewInstanceIds is { Count: > 0 } ids
            && ids.Count == Command.Selection.Quantity && ids.All(id => id != Guid.Empty)
            && ids.Distinct().Count() == ids.Count && !ids.Contains(Command.NewExpenseId)
            && !ids.Contains(binding.OperationId) && Command.NewExpenseId != binding.OperationId
            && Command.ExpectedContentRevision > 0
            && !string.IsNullOrWhiteSpace(Command.ExpectedCharacterDigest)
            && !string.IsNullOrWhiteSpace(Command.ExpectedCatalogDigest)
            && !string.IsNullOrWhiteSpace(Command.ExpectedQuoteDigest)
            && !string.IsNullOrWhiteSpace(Command.ExpectedSettingsProfileId);
}

public interface ISr5CareerAugmentationPurchaseJournal
{
    Sr5CareerAugmentationPending? Read(Sr5CareerAugmentationOwner owner, CharacterWorkspaceId workspace);
    IReadOnlyList<Sr5CareerAugmentationPending> ReadWorkspace(CharacterWorkspaceId workspace);
    void Create(Sr5CareerAugmentationPending pending);
    void MarkRejected(Sr5CareerAugmentationPending expected, string reason);
    void ClearResolved(Sr5CareerAugmentationPending expected);
}

public sealed record Sr5CareerAugmentationLoad(
    Sr5CareerCyberwareWorkspaceSnapshot Workspace, Sr5CareerAugmentationPending? Pending,
    CharacterAugmentationKind Kind = CharacterAugmentationKind.Bioware);

public sealed record Sr5CareerAugmentationPurchaseSnapshot(
    CharacterWorkspaceId WorkspaceId, long ContentRevision, long SavedRevision,
    CharacterAugmentationPurchasePreparation? Preparation,
    CharacterAugmentationPurchaseSelection? Selection,
    CharacterAugmentationPurchaseQuote? Quote,
    CharacterAugmentationPurchaseCommand? Command,
    Sr5CareerAugmentationPending? Pending,
    CharacterAugmentationPurchaseReceipt? Receipt,
    Sr5CareerAugmentationPurchaseStatus Status, string Notice, IReadOnlyList<string> Blockers)
{
    internal string? WorkspaceIncarnationId { get; init; }

    public bool HasQuote => Preparation is { Exact: true } preparation
        && Selection is not null && Sr5CareerAugmentationSelection.IsAdmitted(preparation, Selection)
        && Quote is { Allowed: true } && Selection == Quote.Selection && Blockers.Count == 0;
    public bool CanReview => Status == Sr5CareerAugmentationPurchaseStatus.Editing && HasQuote;
    public bool CanConfirm => Status == Sr5CareerAugmentationPurchaseStatus.Reviewed && HasQuote
        && Command is not null && Command.Selection == Selection && Command.ExpectedQuoteDigest == Quote!.QuoteDigest;
    public bool HasAppliedReceipt => Status == Sr5CareerAugmentationPurchaseStatus.Applied && Receipt is not null;
    public bool CanAcknowledge => HasAppliedReceipt || Status == Sr5CareerAugmentationPurchaseStatus.NotApplied;
    public static Sr5CareerAugmentationPurchaseSnapshot Blocked(CharacterWorkspaceId workspace, string reason)
        => new(workspace, 0, 0, null, null, null, null, null, null,
            Sr5CareerAugmentationPurchaseStatus.Editing, string.Empty, [reason]);
}

public static class Sr5CareerAugmentationSelection
{
    // Initial selection and the picker must use the same eligible, displayed order.
    public static CharacterAugmentationPurchaseCatalogEntry[] OrderedChoices(
        CharacterAugmentationPurchasePreparation preparation, CharacterAugmentationKind kind)
        => preparation.Entries.Where(row => row.Kind == kind
                && row.Grades.Count > 0 && row.MinimumRating <= row.MaximumRating)
            .OrderBy(row => row.Name, StringComparer.Create(CultureInfo.CurrentCulture, ignoreCase: true))
            .ThenBy(row => row.SourceId).ToArray();

    public static CharacterAugmentationPurchaseSelection ForSource(CharacterAugmentationPurchaseCatalogEntry source)
        => new(source.Kind, source.SourceId, InitialGrade(source), source.MinimumRating,
            1, 0, false, 0m, false);

    private static Guid InitialGrade(CharacterAugmentationPurchaseCatalogEntry source)
    {
        // Only a new, unrestricted choice gets a default. Keep Core's order for special grades.
        if (string.IsNullOrWhiteSpace(source.ForcedGrade)
            && !source.BannedGrades.Contains("Standard", StringComparer.OrdinalIgnoreCase))
        {
            var standard = source.Grades.Where(grade => grade.Name == "Standard").Take(2).ToArray();
            if (standard.Length == 1)
                return standard[0].Id;
        }
        return source.Grades.First().Id;
    }

    public static bool IsAdmitted(CharacterAugmentationPurchasePreparation preparation,
        CharacterAugmentationPurchaseSelection selection)
    {
        var sources = preparation.Entries.Where(row => row.Kind == selection.Kind
            && row.SourceId == selection.SourceId).Take(2).ToArray();
        return preparation.Exact && preparation.Kind is CharacterAugmentationKind.Bioware or CharacterAugmentationKind.Cyberware
            && selection.Kind == preparation.Kind && sources.Length == 1 && selection.Quantity > 0
            && sources[0].Grades.Count(grade => grade.Id == selection.GradeId) == 1
            && selection.Rating >= sources[0].MinimumRating && selection.Rating <= sources[0].MaximumRating;
    }

    public static bool TryInteger(string? text, out int value)
        => int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
}

internal static class Sr5CareerAugmentationIdentity
{
    internal static string Value<T>(T value) => JsonSerializer.Serialize(value);
    internal static bool Same<T>(T left, T right) => Value(left) == Value(right);
    internal static string Hash(string value)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();
}
