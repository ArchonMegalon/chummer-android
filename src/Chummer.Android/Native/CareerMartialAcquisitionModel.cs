using System.Text.Json;
using Chummer.Application.Characters;
using Chummer.Contracts.Characters;

namespace Chummer.Android.Native;

internal sealed record CareerMartialAcquisitionScreen(CareerSocialEntry Entry, CareerMartialAcquisitionPending? Pending,
    IReadOnlyList<CharacterCareerMartialAcquisitionEntry>? Catalog = null, string? Blocker = null);
internal sealed record CareerMartialAcquisitionReview(CareerMartialAcquisitionScreen Screen, CharacterCareerMartialAcquisitionPreview Preview);
internal sealed record CareerMartialAcquisitionPreviewState(CharacterCareerMartialAcquisitionOutcome Outcome,
    CareerMartialAcquisitionReview? Review = null, string? Blocker = null);
internal enum CareerMartialAcquisitionStatus { Pending, Saved, NotApplied }
internal sealed record CareerMartialAcquisitionResolution(CareerMartialAcquisitionStatus Status, CareerSocialEntry Entry,
    CareerMartialAcquisitionPending? Pending, CharacterCareerMartialAcquisitionReceipt? Receipt = null);
internal static class CareerMartialAcquisitionModel
{
    internal static string EffectText(CharacterCareerMartialAcquisitionEffect effect)
        => effect.Type switch
        {
            "UnarmedReach" => string.Format(System.Globalization.CultureInfo.CurrentCulture,
                Sr5CareerFlowStrings.Text("Unarmed reach changes by {0}."), effect.Value),
            "SkillSpecialization" => string.Format(System.Globalization.CultureInfo.CurrentCulture,
                Sr5CareerFlowStrings.Text("Adds the {0} specialization for {1}."), effect.Specialization, effect.SkillKey),
            "SkillSpecializationOption" => string.Format(System.Globalization.CultureInfo.CurrentCulture,
                Sr5CareerFlowStrings.Text("Makes {0} available as a specialization for {1}."), effect.Specialization, effect.SkillKey),
            _ => Sr5CareerFlowStrings.Text("This selection changes the runner's abilities.")
        };
    internal static string Identity(object value) => CharacterCareerMartialAcquisitionTransaction.Hash(JsonSerializer.Serialize(value));
    internal static bool Matches(CharacterCareerMartialAcquisitionPreview preview, CharacterCareerMartialAcquisitionRequest request, CareerSocialEntry entry)
        => preview.Command.Request == request && !preview.Command.ExplicitlyConfirmed
        && CharacterCareerMartialAcquisitionTransaction.OwnerMatches(entry.Owner, preview.Command with { ExplicitlyConfirmed = true })
        && preview.Command.Binding.WorkspaceRevision == entry.Runner.SavedRevision
        && preview.Command.Binding.WorkspaceId == entry.Runner.WorkspaceId
        && preview.Quote.SourceId == request.SourceId && preview.Quote.Kind == request.Kind
        && preview.Quote.ParentArtId == request.ParentArtId
        && preview.Command.ExpectedPreviewDigest == preview.PreviewDigest
        && CharacterCareerMartialAcquisitionTransaction.CreatePreview(preview.Command, preview.Quote).PreviewDigest == preview.PreviewDigest;
}
