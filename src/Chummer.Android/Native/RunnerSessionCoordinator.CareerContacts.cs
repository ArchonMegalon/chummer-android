using Chummer.Application.Owners;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Rulesets;
using Chummer.Contracts.Workspaces;

namespace Chummer.Android.Native;

// A saved read projection, not a contact-edit or creation-session capability.
internal sealed record CareerContactsScreen(
    CareerSocialEntry Entry,
    NativeWorkspaceAuthoritySnapshot Authority,
    CharacterContactsSection Section);

public sealed partial class RunnerSessionCoordinator
{
    // Root injects the runtime's existing Core mapper in the shared constructor.
    private readonly IRulesetWorkspaceCodecResolver? _careerContactsWorkspaceCodecs;

    internal bool IsCareerContactsScreenCurrent(CareerContactsScreen screen)
        => IsCareerSocialEntryCurrent(screen.Entry) && screen.Authority.Matches(State);

    internal async Task<CareerContactsScreen?> LoadCareerContactsAsync(
        CareerSocialEntry entry, Func<bool> currentPage, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!Current() || _careerContacts is null || _careerContactsWorkspaceCodecs is null) return null;

        // Read owns current-environment admission and its owner lease. In particular,
        // do not wrap it in WithContactsOwner: Android rejects a nested owner lease.
        var before = await ReadAsync();
        token.ThrowIfCancellationRequested();
        if (!Current() || before is null || !Authority(before).Matches(State)) return null;

        // Keep the exact Core section mapper used by WorkspaceService.GetSection.
        // The admitted observation replaces only its generic store read.
        var section = await Task.Run(() => _careerContactsWorkspaceCodecs
            .Resolve(before.Document.RulesetId).ParseSection("contacts", before) as CharacterContactsSection, token);
        token.ThrowIfCancellationRequested();
        if (!Current() || section?.Contacts is null || section.Count != section.Contacts.Count
            || section.Contacts.Any(static contact => contact is null)) return null;

        var after = await ReadAsync();
        token.ThrowIfCancellationRequested();
        if (!Current() || after is null || !AuthoritySnapshotsMatch(Snapshot(before), Snapshot(after))) return null;
        var authority = Authority(after);
        return authority.Matches(State) ? new(entry, authority, section) : null;

        bool Current() => currentPage() && IsCareerSocialEntryCurrent(entry);

        Task<WorkspaceStoredDocument?> ReadAsync()
            => _damageJournalOwnerAccessor is AndroidAccountOwnerContextAccessor android
                ? android.RunReadAsync(entry.Owner, Read, token)
                : Task.Run(Read, token);

        WorkspaceStoredDocument? Read()
        {
            token.ThrowIfCancellationRequested();
            if (!IsCareerContactsIdentityCurrent(entry)
                || _damageJournalOwnerAccessor is not IOwnerContextLeaseAccessor owners
                || owners.Capture() != entry.Owner) return null;
            var read = _careerContacts.Read(entry.Owner, entry.Runner.WorkspaceId);
            token.ThrowIfCancellationRequested();
            if (owners.Capture() != entry.Owner
                || !IsCareerContactsIdentityCurrent(entry) || !read.Success || read.Value is not { } saved
                || saved.Id != entry.Runner.WorkspaceId || saved.ContentRevision <= 0
                || saved.SavedRevision != saved.ContentRevision
                || saved.Document.RulesetId != RulesetDefaults.Sr5) return null;
            return saved;
        }

        static WorkspaceDocumentSnapshot Snapshot(WorkspaceStoredDocument saved)
            => new(saved.Id, saved.Document, saved.LastUpdatedUtc, saved.ContentRevision, saved.SavedRevision);

        static NativeWorkspaceAuthoritySnapshot Authority(WorkspaceStoredDocument saved)
            => new(saved.Id.Value, saved.ContentRevision, saved.SavedRevision,
                Sha256Hex(saved.Document.Content), ComputeDocumentAuthoritySha256(saved.Document));
    }
}
