using System.Text.Json;
using Chummer.Application.Characters;
using Chummer.Contracts.Characters;

namespace Chummer.Android.Native;

internal sealed record CareerFreeSpriteConversionScreen(CareerSocialEntry Entry, CareerFreeSpriteConversionPending? Pending,
    string? Blocker = null);
internal sealed record CareerFreeSpriteConversionReview(CareerFreeSpriteConversionScreen Screen, CharacterCareerFreeSpriteConversionPreview Preview);
internal sealed record CareerFreeSpriteConversionPreviewState(CharacterCareerFreeSpriteConversionOutcome Outcome,
    CareerFreeSpriteConversionReview? Review = null, string? Blocker = null);
internal enum CareerFreeSpriteConversionStatus { Pending, Saved }
internal sealed record CareerFreeSpriteConversionResolution(CareerFreeSpriteConversionStatus Status, CareerSocialEntry Entry,
    CareerFreeSpriteConversionPending? Pending, CharacterCareerFreeSpriteConversionReceipt? Receipt = null);
internal static class CareerFreeSpriteConversionModel
{
    internal static string Identity(object value) => CharacterCareerFreeSpriteConversionTransaction.Hash(JsonSerializer.Serialize(value));
    internal static bool Matches(CharacterCareerFreeSpriteConversionPreview preview, CharacterCareerFreeSpriteConversionRequest request, CareerSocialEntry entry)
        => preview.Command.Request == request && !preview.Command.ExplicitlyConfirmed
        && CharacterCareerFreeSpriteConversionTransaction.OwnerMatches(entry.Owner, preview.Command with { ExplicitlyConfirmed = true })
        && preview.Command.Binding.WorkspaceRevision == entry.Runner.SavedRevision
        && preview.Command.Binding.WorkspaceId == entry.Runner.WorkspaceId
        && preview.Command.ExpectedPreviewDigest == preview.PreviewDigest
        && CharacterCareerFreeSpriteConversionTransaction.CreatePreview(preview.Command, preview.Quote).PreviewDigest == preview.PreviewDigest;
}
