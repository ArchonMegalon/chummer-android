using System.Text.Json;
using Chummer.Application.Characters;
using Chummer.Contracts.Characters;

namespace Chummer.Android.Native;

internal sealed record CareerSpiritFetteringScreen(CareerSocialEntry Entry, CareerSpiritFetteringPending? Pending,
    IReadOnlyList<CharacterCareerSpiritFetteringEntry>? Spirits = null, string? Blocker = null);
internal sealed record CareerSpiritFetteringReview(CareerSpiritFetteringScreen Screen, CharacterCareerSpiritFetteringPreview Preview);
internal sealed record CareerSpiritFetteringPreviewState(CharacterCareerSpiritFetteringOutcome Outcome,
    CareerSpiritFetteringReview? Review = null, string? Blocker = null);
internal enum CareerSpiritFetteringStatus { Pending, Saved, NotApplied, NotStarted }
internal sealed record CareerSpiritFetteringResolution(CareerSpiritFetteringStatus Status, CareerSocialEntry Entry,
    CareerSpiritFetteringPending? Pending, CharacterCareerSpiritFetteringReceipt? Receipt = null);
internal static class CareerSpiritFetteringModel
{
    internal static string Identity(object value) => CharacterCareerSpiritFetteringTransaction.Hash(JsonSerializer.Serialize(value));
    internal static bool Matches(CharacterCareerSpiritFetteringPreview preview, CharacterCareerSpiritFetteringRequest request, CareerSocialEntry entry)
        => preview.Command.Request == request && !preview.Command.ExplicitlyConfirmed
        && CharacterCareerSpiritFetteringTransaction.OwnerMatches(entry.Owner, preview.Command with { ExplicitlyConfirmed = true })
        && preview.Command.Binding.WorkspaceRevision == entry.Runner.SavedRevision
        && preview.Command.Binding.WorkspaceId == entry.Runner.WorkspaceId
        && preview.Command.ExpectedPreviewDigest == preview.PreviewDigest
        && CharacterCareerSpiritFetteringTransaction.CreatePreview(preview.Command, preview.Quote).PreviewDigest == preview.PreviewDigest;
}
