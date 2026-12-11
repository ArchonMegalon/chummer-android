using System.Text.Json;
using System.Xml.Linq;
using Chummer.Android.Native;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;
using Microsoft.Maui.Storage;

// Real Android coordinator/catalog/transaction/checkpoint code and Core rules;
// source admission, account transport and workspace I/O are controlled host seams.
// This is not a Windows transfer, current-environment admission or emulator test.
internal static class AmendedSettingsRouteTests
{
    private const string CatalogKey = "chummer.android.character-settings-catalog.v1";
    private const string ProfileId = "223a11ff-80e0-428b-89a9-6ef1c243b8b6";
    internal static readonly CharacterWorkspaceId WorkspaceId = new("amended-electronics-runner");
    private static readonly Guid GroupId = Guid.Parse("aaaaaaaa-1111-2222-3333-bbbbbbbbbbbb");
    private static readonly string[] SkillIds =
    ["1c14bf0d-cc69-4126-9a95-1f2429c11aa5", "41e184e0-7273-403a-9300-fa29a1707bf0", "b693f3bf-48dc-4570-9743-d94d14ee698b"];
    private static readonly string[] SkillNames = ["Computer", "Hardware", "Software"];

    internal static async Task RunAsync()
    {
        string directory = Path.Combine(AppContext.BaseDirectory, "amended-route-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "source-settings.xml"), Settings(7));
        string catalog = JsonSerializer.Serialize(new
        {
            ActiveProfileId = "different-device-default",
            Profiles = new[]
            {
                new { Id = "different-device-default", Xml = Settings(5).Replace(ProfileId, "different-device-default") },
                new { Id = ProfileId, Xml = Settings(5) }
            }
        });
        File.WriteAllText(Path.Combine(directory, "preferences.json"), catalog);
        Preferences.Default.Set(CatalogKey, catalog);
        var saved = new DiskStore(directory, new(WorkspaceId, new(CharacterXml(), "sr5"), 17, 17, DateTimeOffset.UtcNow));
        var coordinator = Open(saved, directory);
        var presenter = new RunnerSessionSr5CareerSkillGroupPresenter(coordinator);
        var owner = coordinator.CreateSkillGroupCheckpointOwnerAuthority();
        var authority = new Sr5CareerSkillGroupCoordinator(presenter, owner);
        var editor = (await authority.PrepareAsync())!;
        var quote = editor.SkillGroups.Single();
        Check(editor.OmittedSkillGroupCount == 0 && quote.Name == "Electronics"
            && quote.GroupRating == 2 && quote.TargetGroupRating == 3 && quote.KarmaCost == 21
            && quote.RatingMaximum == 8, "normal editor uses effective multiplier 7 and maximum 8");
        Check(Sr5CareerSkillGroupDraft.TryCreate(editor, quote, owner.CurrentOwnerId,
            Guid.NewGuid(), new(2081, 6, 3, 19, 30, 0), out var draft, out var blocker), "exact reviewed draft: " + blocker);
        Check(draft.Plan.SavedCharacterKarma == 19 && draft.ActionPlan.CostQuote.KarmaCost == 21,
            "review preview carries Core's 21 Karma cost and 40 to 19 diff");
        var live = new Sr5CareerSkillGroupLiveCheckpointAuthority(owner, editor, () => presenter.Binding);
        var checkpoints = new Sr5CareerSkillGroupCheckpointStore(new DiskCheckpoint(directory), live);
        Check(checkpoints.TryCreate(Sr5CareerSkillGroupCheckpoint.FromDraft(draft), out var reviewed, out blocker), "durable Reviewed checkpoint: " + blocker);
        Check(checkpoints.TryBeginApply(Sr5CareerSkillGroupCheckpointCas.From(reviewed), out var applying, out blocker), "durable Applying transition: " + blocker);
        File.WriteAllText(Path.Combine(directory, "applying.json"), JsonSerializer.Serialize(applying));
        var applied = await authority.ApplyAsync(draft, applying, checkpoints);
        Check(applied.Status == Sr5CareerSkillGroupApplyStatus.Applied && saved.Writes == 1,
            "normal confirmation performs one atomic save");
        Check(checkpoints.TryRecordAuthoritativeResolution(Sr5CareerSkillGroupCheckpointCas.From(applying),
            applied.Resolution, out var checkpoint, out blocker), "durable Applied receipt: " + blocker);
        File.WriteAllText(Path.Combine(directory, "applied.json"), JsonSerializer.Serialize(checkpoint));
        File.WriteAllText(Path.Combine(directory, "receipt.json"), JsonSerializer.Serialize(applied.Receipt));
        File.WriteAllText(Path.Combine(directory, "writer-pid"), Environment.ProcessId.ToString());
        XElement xml = XElement.Parse(saved.Current.Document.Content);
        Check(xml.Element("karma")!.Value == "19" && xml.Descendants("group").Single().Element("karma")!.Value == "1"
            && xml.Element("expenses")!.Elements("expense").Count() == 1
            && xml.Element("notes")!.Value == "Preserve Windows-authored runner notes",
            "saved XML retains rank 3, 19 Karma, one expense and unrelated content");

        // A different source result really changes the price; this catches vacuous fixtures.
        var defaultService = new CharacterCareerSkillGroupAdvanceService(new AndroidCharacterCareerSkillGroupAdvanceWorkspace(
            new DiskStore(Path.Combine(directory, "counterexample"), new(WorkspaceId, new(CharacterXml(), "sr5"), 17, 17, DateTimeOffset.UtcNow)),
            new Sources(Settings(5)), new PreferencesAndroidCareerSkillGroupSettingsCatalog()));
        Check(defaultService.Quote(new(WorkspaceId, new(GroupId))).Binding!.Quote.KarmaCost == 15,
            "counterexample with multiplier 5 costs 15 Karma");
        coordinator.State.IsDirty = true;
        await MustReject(() => coordinator.PrepareCurrentCareerSkillGroupsAsync(), "dirty runner cannot reopen an editor");
        coordinator.State.IsDirty = false;
        coordinator.Owners.Stamp = coordinator.Owners.Stamp with { Generation = 2 };
        await MustReject(() => coordinator.PrepareCurrentCareerSkillGroupsAsync(), "stale display owner cannot reopen an editor");
        Check(saved.Writes == 1, "owner/revision refusals perform no additional save");
        Console.WriteLine("REOPEN_STATE " + directory);
    }

    internal static async Task ReopenAsync(string directory)
    {
        Check(File.ReadAllText(Path.Combine(directory, "writer-pid")) != Environment.ProcessId.ToString(),
            "recovery runs in a fresh process");
        // An unrelated/broken local catalog must not replace already resolved character settings.
        Preferences.Default.Set(CatalogKey, "{invalid-device-catalog");
        var saved = new DiskStore(directory);
        string before = File.ReadAllText(saved.PathName);
        var coordinator = Open(saved, directory);
        var presenter = new RunnerSessionSr5CareerSkillGroupPresenter(coordinator);
        var authority = new Sr5CareerSkillGroupCoordinator(presenter, coordinator.CreateSkillGroupCheckpointOwnerAuthority());
        var editor = (await authority.PrepareAsync())!;
        Check(editor.ContentRevision == 18 && editor.SkillGroups.Single().GroupRating == 3
            && editor.SkillGroups.Single().AvailableKarma == 19 && editor.SkillGroups.Single().KarmaCost == 28,
            "reopened editor retains saved rank/Karma and next price 28 despite changed preferences");
        var checkpoint = JsonSerializer.Deserialize<Sr5CareerSkillGroupCheckpoint>(File.ReadAllText(Path.Combine(directory, "applied.json")))!;
        var live = new Sr5CareerSkillGroupLiveCheckpointAuthority(coordinator.CreateSkillGroupCheckpointOwnerAuthority(), editor, () => presenter.Binding);
        var store = new Sr5CareerSkillGroupCheckpointStore(new DiskCheckpoint(directory), live);
        var recovery = await authority.ResolveAsync(checkpoint, store);
        Check(recovery.Status == Sr5CareerSkillGroupRecoveryStatus.AppliedVerified
            && JsonSerializer.Serialize(recovery.Receipt) == File.ReadAllText(Path.Combine(directory, "receipt.json")),
            "recovery returns the exact saved receipt");
        var replay = await coordinator.AdvanceCurrentCareerSkillGroupAsync(checkpoint.Draft.ToCommand());
        Check(replay!.Outcome == CharacterCareerSkillGroupAdvanceServiceOutcome.Replayed && saved.Writes == 0
            && File.ReadAllText(saved.PathName) == before, "repeated confirmation preserves bytes and revision with zero extra charges");
    }

    private static async Task MustReject<T>(Func<Task<T>> action, string message)
    {
        bool rejected;
        try { rejected = await action() is null; }
        catch (InvalidOperationException) { rejected = true; }
        Check(rejected, message);
    }

    private static RunnerSessionCoordinator Open(DiskStore saved, string directory)
    {
        var owners = new AndroidAccountOwnerContextAccessor();
        var workspace = new AndroidCharacterCareerSkillGroupAdvanceWorkspace(saved,
            new Sources(File.ReadAllText(Path.Combine(directory, "source-settings.xml"))),
            new PreferencesAndroidCareerSkillGroupSettingsCatalog(), owners);
        return new(saved, owners, new CharacterCareerSkillGroupAdvanceService(workspace));
    }

    private static string Settings(int multiplier) => $"<settings><id>{ProfileId}</id><karmacost><karmanewskillgroup>{multiplier}</karmanewskillgroup><karmaimproveskillgroup>{multiplier}</karmaimproveskillgroup></karmacost><maxskillrating>8</maxskillrating><usepointsonbrokengroups>0</usepointsonbrokengroups></settings>";
    private static string CharacterXml() => new XElement("character",
        new XElement("name", "Windows-authored Electronics runner"), new XElement("gameedition", "SR5"),
        new XElement("created", "1"), new XElement("settings", ProfileId), new XElement("karma", 40),
        new XElement("newskills", new XElement("skills", SkillIds.Select((id, i) => new XElement("skill",
            new XElement("guid", Guid.Parse(id)), new XElement("suid", id), new XElement("name", SkillNames[i]),
            new XElement("isknowledge", "0"), new XElement("skillcategory", "Technical Active"),
            new XElement("base", 0), new XElement("karma", 0)))),
            new XElement("groups", new XElement("group", new XElement("id", GroupId), new XElement("name", "Electronics"),
                new XElement("base", 2), new XElement("karma", 0), new XElement("isbroken", "0")))),
        new XElement("improvements"), new XElement("notes", "Preserve Windows-authored runner notes")).ToString(SaveOptions.DisableFormatting);

    private sealed class Sources(string settings) : ICharacterSourceDataResolver, ICharacterSourceDataContext
    {
        public ICharacterSourceDataContext TryCreateContext(string xml) => this;
        public bool TryResolveCareerSettingsProfile(out string xml, out string authority)
        { xml = settings; authority = "fixture-effective-settings/v1\0" + settings; return true; }
        public bool TryResolveActiveSkillSource(string id, out CharacterActiveSkillSource source)
        {
            int i = Array.IndexOf(SkillIds, id);
            source = i < 0 ? CharacterActiveSkillSource.Unavailable : new(id, SkillNames[i], "Technical Active", "Electronics", "LOG",
                false, false, false, false, $"<skill><id>{id}</id><name>{SkillNames[i]}</name><skillgroup>Electronics</skillgroup></skill>");
            return i >= 0;
        }
    }

    internal sealed class DiskStore : IWorkspaceStore
    {
        internal string PathName { get; }
        internal int Writes { get; private set; }
        internal WorkspaceStoredDocument Current => JsonSerializer.Deserialize<WorkspaceStoredDocument>(File.ReadAllText(PathName))!;
        internal DiskStore(string directory, WorkspaceStoredDocument? initial = null)
        { Directory.CreateDirectory(directory); PathName = Path.Combine(directory, "workspace.json"); if (initial is not null) File.WriteAllText(PathName, JsonSerializer.Serialize(initial)); }
        public WorkspaceStoreReadResult Get(CharacterWorkspaceId id) => id == Current.Id ? new(WorkspaceOperationOutcome.Success, Current) : new(WorkspaceOperationOutcome.Missing);
        public WorkspaceStoreMutationResult ReplaceWorkspaceDocumentAndCheckpoint(CharacterWorkspaceId id, long revision, WorkspaceDocument document)
        {
            var before = Current;
            if (id != before.Id || revision != before.ContentRevision) return new(WorkspaceOperationOutcome.Conflict);
            var next = before with { Document = document, ContentRevision = revision + 1, SavedRevision = revision + 1 };
            File.WriteAllText(PathName + ".pending", JsonSerializer.Serialize(next));
            File.Move(PathName + ".pending", PathName, true); Writes++;
            return new(WorkspaceOperationOutcome.Success, new(id, next.LastUpdatedUtc, next.ContentRevision, next.SavedRevision));
        }
    }
    private sealed class DiskCheckpoint(string directory) : ISr5CareerCheckpointBackend
    {
        private readonly string path = Path.Combine(directory, "checkpoint.json");
        public string Read() => File.Exists(path) ? File.ReadAllText(path) : string.Empty;
        public void Write(string value) => File.WriteAllText(path, value);
        public void Remove() => File.Delete(path);
    }
    private static void Check(bool condition, string message)
    { if (!condition) throw new InvalidOperationException(message); Console.WriteLine("PASS " + message); }
}

namespace Chummer.Android.Native
{
    // Only the surrounding host is simulated. The production partial implements all
    // editor preparation, owner/revision guards, command dispatch and post-save reload.
    public sealed partial class RunnerSessionCoordinator
    {
        private readonly ICharacterCareerSkillGroupAdvanceService _careerSkillGroupService;
        private readonly IOwnerContextAccessor _damageJournalOwnerAccessor;
        private readonly HostWorkspaceClient _client;
        private readonly HostPresenter _presenter;
        private readonly HostShell _shellPresenter = new();
        private readonly bool _disposed = false;
        public RunnerSessionStateStub State { get; }
        internal AndroidAccountOwnerContextAccessor Owners => (AndroidAccountOwnerContextAccessor)_damageJournalOwnerAccessor;
        internal RunnerSessionCoordinator(AmendedSettingsRouteTests.DiskStore store, AndroidAccountOwnerContextAccessor owners,
            ICharacterCareerSkillGroupAdvanceService service)
        {
            _careerSkillGroupService = service; _damageJournalOwnerAccessor = owners;
            State = new() { Profile = new(true), Rules = new("SR5"), WorkspaceId = store.Current.Id,
                ContentRevision = store.Current.ContentRevision, SavedRevision = store.Current.SavedRevision,
                DisplayOwnerContext = owners.Capture(), Session = new() { OwnerContext = owners.Capture() } };
            _shellPresenter.State.OwnerContext = owners.Capture();
            _client = new(store); _presenter = new(store, State);
        }
        private bool TryCaptureNativeDisplayOwner(out OwnerContextStamp? owner)
        { owner = State.DisplayOwnerContext; return owner == Owners.Capture(); }
        private Task SyncShellAsync(CancellationToken token) => Task.CompletedTask;
        private void NotifyChanged() { }
        private sealed class HostShell { public RunnerSessionOwnerStub State { get; } = new(); }
        private sealed class HostWorkspaceClient(AmendedSettingsRouteTests.DiskStore store)
        { public Task<WorkspaceStoreReadResult> GetWorkspaceAsync(CharacterWorkspaceId id, CancellationToken token) => Task.FromResult(store.Get(id)); }
        private sealed class HostPresenter(AmendedSettingsRouteTests.DiskStore store, RunnerSessionStateStub state)
        { public Task LoadAsync(CharacterWorkspaceId id, CancellationToken token) { state.ContentRevision = store.Current.ContentRevision; state.SavedRevision = store.Current.SavedRevision; return Task.CompletedTask; } }
    }
}
