using System.Text.Json;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;

namespace Chummer.Android.Native;

// Interaction state only. Core owns eligibility, economics, Essence and receipt validation.
internal sealed record CareerImplantCommerceScreen(CareerSocialEntry Entry, OwnerContextStamp AdmittedOwner,
    CareerImplantCommercePending? Pending, CharacterCareerImplantCommerceCatalog? Catalog = null,
    string? Blocker = null);
internal sealed record CareerImplantCommerceReview(CareerImplantCommerceScreen Screen,
    CharacterCareerImplantCommercePreview Preview);
internal sealed record CareerImplantCommercePreviewState(CharacterCareerImplantCommerceOutcome Outcome,
    CareerImplantCommerceReview? Review = null, string? Blocker = null);
internal enum CareerImplantCommerceStatus { Pending, Saved, NotApplied }
internal sealed record CareerImplantCommerceResolution(CareerImplantCommerceStatus Status,
    CareerSocialEntry Entry, CareerImplantCommercePending? Pending,
    CharacterCareerImplantCommerceReceipt? Receipt = null);

internal static class CareerImplantCommerceModel
{
    internal static string CatalogIdentity(CharacterCareerImplantCommerceCatalog? catalog)
        => CharacterCareerImplantCommerceTransaction.Hash(JsonSerializer.Serialize(catalog));
    internal static string PreviewIdentity(CharacterCareerImplantCommercePreview preview)
        => CharacterCareerImplantCommerceTransaction.Hash(JsonSerializer.Serialize(preview));

    internal static bool Matches(CharacterCareerImplantCommerceCatalog catalog, CareerSocialEntry entry,
        OwnerContextStamp admittedOwner)
        => CharacterCareerImplantCommerceTransaction.StampMatches(admittedOwner, catalog.Binding)
            && admittedOwner == entry.Owner && catalog.Binding.WorkspaceId == entry.Runner.WorkspaceId
            && catalog.Binding.ContentRevision == entry.Runner.ContentRevision
            && catalog.Binding.SavedRevision == entry.Runner.SavedRevision;

    internal static bool CanReview(CharacterCareerImplantCommerceRow row, CharacterCareerImplantCommerceAction action)
        => row.InstanceId is { } id && id != Guid.Empty && action.Supported;

    internal static bool Matches(CharacterCareerImplantCommercePreview preview,
        CharacterCareerImplantCommerceRequest request, CareerImplantCommerceScreen screen)
        => screen.Catalog is { } catalog && preview.Command.Request == request
            && preview.Command.Binding == catalog.Binding && !preview.Command.ExplicitlyConfirmed
            && CharacterCareerImplantCommerceTransaction.IsCommand(preview.Command with { ExplicitlyConfirmed = true })
            && CharacterCareerImplantCommerceTransaction.StampMatches(screen.AdmittedOwner, preview.Command.Binding)
            && preview.Quote.Item.InstanceId == request.InstanceId && preview.Quote.Canonical.Exact
            && preview.Command.PreviewDigest == CharacterCareerImplantCommerceTransaction.PreviewDigest(
                request, catalog.Binding, preview.Quote);
}
