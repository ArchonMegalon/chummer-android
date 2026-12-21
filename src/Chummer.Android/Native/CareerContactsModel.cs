using Chummer.Contracts.Characters;

namespace Chummer.Android.Native;

// Interaction state only; Core owns rules, quotes, command digests and receipts.
internal sealed record CareerContactsActions(CareerContactsScreen Screen, CareerContactsPending? Pending);
internal sealed record CareerContactsReview(CareerContactsActions Actions,
    CharacterCareerContactsPreview Preview, CareerContactsPending Pending);
internal enum CareerContactsStatus { Pending, Saved, NotApplied }
internal sealed record CareerContactsResolution(CareerContactsStatus Status, CareerSocialEntry Entry,
    CareerContactsPending? Pending, CharacterCareerContactsReceipt? Receipt = null);

internal sealed class CareerContactsDraft(CharacterContactSummary? original)
{
    internal bool PreviewPending { get; set; }
    internal CharacterContactSummary? Original { get; } = original;
    internal Guid ContactId { get; } = original is null ? Guid.NewGuid() : Guid.Parse(original.Guid);
    internal CharacterCareerContactIdentity Identity { get; set; } = original is null ? new() : new(
        original.Name, original.Role, original.Location, original.Notes, original.CustomName,
        original.Metatype, original.Gender, original.Age, original.ContactType, original.PreferredPayment,
        original.HobbiesVice, original.PersonalLife, original.GroupName);
    internal string Connection { get; set; } = original?.Connection.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "1";
    internal string Loyalty { get; set; } = original?.Loyalty.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "1";
    internal bool IsGroup { get; set; } = original?.IsGroup ?? false;
    internal bool Family { get; set; } = original?.Family ?? false;
    internal bool Blackmail { get; set; } = original?.Blackmail ?? false;
    internal CharacterCareerContactEntityType EntityType { get; set; } = CharacterCareerContactEntityType.Contact;

    internal CharacterCareerContactChange ToChange()
    {
        // Unchanged effective ratings/flags must not overwrite latent saved values.
        int connection = int.Parse(Connection, System.Globalization.CultureInfo.InvariantCulture);
        int loyalty = int.Parse(Loyalty, System.Globalization.CultureInfo.InvariantCulture);
        return new(ContactId, Original is null ? CharacterCareerContactChangeKind.Add : CharacterCareerContactChangeKind.Edit,
            Identity: Original is not null && Identity == new CareerContactsDraft(Original).Identity ? null : Identity,
            Connection: Original?.Connection == connection ? null : connection,
            Loyalty: Original?.Loyalty == loyalty ? null : loyalty,
            IsGroup: Original?.IsGroup == IsGroup ? null : IsGroup,
            Family: Original?.Family == Family ? null : Family,
            Blackmail: Original?.Blackmail == Blackmail ? null : Blackmail,
            EntityType: Original is null ? EntityType : null);
    }
}
