using System.Text.Json;
using Chummer.Application.Characters;
using Chummer.Contracts.Characters;

namespace Chummer.Android.Native;

internal sealed record CareerFocusBondingScreen(CareerSocialEntry Entry, CareerFocusBondingPending? Pending,
    IReadOnlyList<CharacterCareerFocusBondingEntry>? Foci = null, string? Blocker = null);
internal sealed record CareerFocusBondingReview(CareerFocusBondingScreen Screen, CharacterCareerFocusBondingPreview Preview);
internal sealed record CareerFocusBondingPreviewState(CharacterCareerFocusBondingOutcome Outcome,
    CareerFocusBondingReview? Review = null, string? Blocker = null);
internal enum CareerFocusBondingStatus { Pending, Saved, NotApplied, NotStarted }
internal sealed record CareerFocusBondingResolution(CareerFocusBondingStatus Status, CareerSocialEntry Entry,
    CareerFocusBondingPending? Pending, CharacterCareerFocusBondingReceipt? Receipt = null);
internal static class CareerFocusBondingModel
{
    internal static string Identity(object value) => CharacterCareerFocusBondingTransaction.Hash(JsonSerializer.Serialize(value));
    internal static bool Matches(CharacterCareerFocusBondingPreview preview, CharacterCareerFocusBondingRequest request, CareerSocialEntry entry)
        => preview.Command.Request == request && !preview.Command.ExplicitlyConfirmed
        && CharacterCareerFocusBondingTransaction.OwnerMatches(entry.Owner, preview.Command with { ExplicitlyConfirmed = true })
        && preview.Command.Binding.WorkspaceRevision == entry.Runner.SavedRevision
        && preview.Command.Binding.WorkspaceId == entry.Runner.WorkspaceId
        && preview.Command.ExpectedPreviewDigest == preview.PreviewDigest
        && CharacterCareerFocusBondingTransaction.CreatePreview(preview.Command, preview.Quote).PreviewDigest == preview.PreviewDigest;
}
