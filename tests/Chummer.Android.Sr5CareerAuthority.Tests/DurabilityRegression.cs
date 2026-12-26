// Managed Android disk/cache and appearance model. Real advancement pages,
// stores and coordinators are linked; no APK, native lifecycle or fsync claim.
using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;
using Chummer.Android.Native;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Owners;
using Chummer.Contracts.Workspaces;
using Chummer.Presentation.Overview;
using Microsoft.Maui.Controls;

internal static partial class Program
{
    private static Task RunDurabilityAsync(string[] args)
    {
        UiPump.Run(() => CheckDurabilityAsync(args[0], args[1], args[2]));
        return Task.CompletedTask;
    }

    // Run each checkpoint-owner mode in a fresh process, like the other disk
    // fence cases. Production uncertainty intentionally has no reset API.
    private static async Task CheckCheckpointOwnerAsync(string mode)
    {
        const string key = "sr5.career.owner.v1";
        var disk = global::Android.Preferences.PreferenceManager.Store;
        Guid prior = Guid.Parse("d97d549c-520f-49a2-881a-bef2bc4cbb21");
        if (mode == "reopen")
        {
            string payload = disk.Disk[key];
            Guid owner = new PreferencesSr5CareerCheckpointOwnerAuthority().CurrentOwnerId;
            Require(owner != Guid.Empty && owner == Guid.Parse(payload)
                && disk.Disk[key] == payload && disk.CommitCount == 0 && disk.ApplyCount == 0,
                "Fresh-process owner recovery replaced or rewrote the persisted identity.");
        }
        else
        {
            Require(disk.Memory.Count == 0, "Use a fresh empty model path for each owner case except reopen.");
            if (mode is "create" or "race")
            {
                Guid[] owners = await Task.WhenAll(Enumerable.Range(0, mode == "race" ? 16 : 1)
                    .Select(_ => Task.Run(() => new PreferencesSr5CareerCheckpointOwnerAuthority().CurrentOwnerId)));
                string payload = owners[0].ToString("D");
                Require(owners[0] != Guid.Empty && owners.All(owner => owner == owners[0])
                    && disk.Memory[key] == payload && disk.Disk[key] == payload
                    && disk.CommitCount == 1 && disk.ApplyCount == 0,
                    "Constructors did not share one exactly read-back, disk-committed owner.");
                Require(new PreferencesSr5CareerCheckpointOwnerAuthority().CurrentOwnerId == owners[0]
                    && disk.CommitCount == 1 && disk.ApplyCount == 0,
                    "Hot-path owner construction rewrote the durable identity.");
            }
            else if (mode == "preserve" || mode.StartsWith("invalid-", StringComparison.Ordinal))
            {
                string payload = mode switch
                {
                    "preserve" => prior.ToString("B").ToUpperInvariant(),
                    "invalid-empty" => string.Empty,
                    "invalid-whitespace" => " ",
                    "invalid-guid" => Guid.Empty.ToString("D"),
                    "invalid-text" => "invalid-owner",
                    _ => throw new ArgumentOutOfRangeException(nameof(mode))
                };
                disk.Memory[key] = payload;
                disk.PersistSetup();
                if (mode == "preserve")
                {
                    Require(PreferencesSr5CareerCheckpointOwnerAuthority.TryReadForNavigation() == prior
                        && !PreferencesSr5CareerCheckpointOwnerAuthority.IsUnavailable
                        && new PreferencesSr5CareerCheckpointOwnerAuthority().CurrentOwnerId == prior
                        && new PreferencesSr5CareerCheckpointOwnerAuthority().CurrentOwnerId == prior,
                        "An existing nonempty owner was not preserved.");
                }
                else
                {
                    RequireCheckpointOwnerDenied();
                    RequireCheckpointOwnerDenied();
                }
                Require(disk.Memory[key] == payload && disk.Disk[key] == payload
                    && disk.CommitCount == 0 && disk.ApplyCount == 0,
                    "Reading a retained owner replaced or normalized its saved payload.");
            }
            else if (mode == "shared-uncertain")
            {
                disk.Memory[key] = prior.ToString("D");
                disk.PersistSetup();
                disk.BeforeCommit = (_, _) => false;
                bool rejected = false;
                try { Sr5DurablePreferences.Set("sr5.career.mutation-owner.v1", "uncertain-test-write"); }
                catch (InvalidOperationException) { rejected = true; }
                Require(rejected, "The modeled shared storage failure was not observed.");
                RequireCheckpointOwnerDenied();
                Require(disk.Disk[key] == prior.ToString("D") && disk.CommitCount == 1 && disk.ApplyCount == 0,
                    "The owner bypassed shared storage uncertainty or replaced its saved identity.");
            }
            else
            {
                if (mode is not ("commit-false" or "commit-throw" or "readback-missing"
                    or "readback-different" or "readback-equivalent"))
                    throw new ArgumentOutOfRangeException(nameof(mode));
                string? candidate = null;
                disk.BeforeCommit = (changedKey, remove) =>
                {
                    Require(changedKey == key && !remove, "Owner initialization changed another preference.");
                    candidate = disk.Memory[key];
                    Require(Guid.TryParse(candidate, out Guid value) && value != Guid.Empty,
                        "Owner initialization did not write a nonempty GUID.");
                    if (mode == "commit-false") return false;
                    if (mode == "commit-throw") throw new IOException("Modeled owner disk failure.");
                    if (mode == "readback-missing") disk.Memory.Remove(key);
                    else disk.Memory[key] = mode == "readback-equivalent"
                        ? value.ToString("B") : Guid.Empty.ToString("D");
                    return true;
                };
                await Task.Run(RequireCheckpointOwnerDenied);
                Require(candidate is not null && disk.CommitCount == 1 && disk.ApplyCount == 0,
                    "Owner initialization did not use the synchronous disk fence exactly once.");
                var retained = new Dictionary<string, string>(disk.Disk);
                if (mode is "commit-false" or "commit-throw")
                    Require(!disk.Disk.ContainsKey(key), "A failed commit unexpectedly persisted an owner.");

                // Even a plausible cached candidate cannot rescue an uncertain
                // initialization, and missing cache cannot authorize replacement.
                disk.BeforeCommit = null;
                disk.Memory[key] = candidate!;
                await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(RequireCheckpointOwnerDenied)));
                disk.Memory.Remove(key);
                RequireCheckpointOwnerDenied();
                Require(disk.CommitCount == 1 && disk.ApplyCount == 0
                    && disk.Disk.Count == retained.Count
                    && retained.All(pair => disk.Disk.TryGetValue(pair.Key, out string? value) && value == pair.Value),
                    "An uncertain owner was adopted, replaced or retried by another constructor.");
            }
        }
        Console.WriteLine($"PASS checkpoint-owner {mode}: production authority under the managed disk/cache model");
    }

    private static void RequireCheckpointOwnerDenied()
    {
        Require(PreferencesSr5CareerCheckpointOwnerAuthority.TryReadForNavigation() is null
            && PreferencesSr5CareerCheckpointOwnerAuthority.IsUnavailable,
            "A navigation probe must report an unavailable owner without throwing.");
        try { _ = new PreferencesSr5CareerCheckpointOwnerAuthority(); }
        catch (InvalidOperationException) { return; }
        catch (IOException) { return; }
        throw new InvalidOperationException("Invalid or uncertain storage exposed a checkpoint owner.");
    }

    private static async Task CheckDurabilityAsync(string feature, string mode, string path)
    {
        var disk = global::Android.Preferences.PreferenceManager.Store;
        disk.Open(path);
        if (feature == "checkpoint-owner")
        {
            await CheckCheckpointOwnerAsync(mode);
            return;
        }
        if (mode == "review-remove-no-lease" && feature != "group")
            throw new ArgumentException("Only Skill Group ordinary review removal requires owner-lease admission; Active Skill and Knowledge use it for superseded discard.");
        if (mode == "review-remove-stale-account" && feature is not ("skill" or "knowledge" or "group"))
            throw new ArgumentException("Stale-account review removal is modeled for Active Skill, Knowledge and Skill Group.");
        if (feature == "knowledge" && mode.StartsWith("scope-"))
        {
            await CheckKnowledgeScopeAsync(mode);
            return;
        }
        if (feature == "group" && mode is "pending-display" or "concurrent-save" or "owner-left")
        {
            await GroupRecoveryPageAsync(mode);
            return;
        }
        if (feature == "specialization")
        {
            await SpecializationDurabilityAsync(mode);
            return;
        }
        if (mode == "legacy-load")
        {
            await LegacyLoadAsync(feature);
            return;
        }
        var fixture = feature switch
        {
            "attribute" => AttributeFixture(mode),
            "knowledge" => KnowledgeFixture(mode),
            "group" => GroupFixture(mode),
            "skill" => SkillFixture(mode),
            _ => throw new ArgumentOutOfRangeException(nameof(feature), feature, "Unknown advancement domain.")
        };
        var owners = Sr5CareerMutationOwnerStore.CreateDefault();
        bool IsOwnerKey(string key) => key.StartsWith("sr5.career.mutation-owner.", StringComparison.Ordinal);
        if (mode is "reopen-resolved" or "reopen-applied")
        {
            Require(fixture.Phase() == (mode == "reopen-applied" ? Sr5CareerCheckpointPhase.Applied : Sr5CareerCheckpointPhase.Reviewed), "Resolved checkpoint did not survive fresh-process reopen.");
            Require(owners.TryRunWhenUnowned(() => (true, ""), out _), "Fresh authoritative resolution did not reconcile the owner.");
            Require(fixture.Dispatches() == 0, "Resolved recovery replayed mutation.");
            Console.WriteLine($"PASS {feature} {mode}: fresh live authority reconciled saved resolution without dispatch");
            return;
        }
        if (mode == "reopen")
        {
            Require(fixture.Phase() == Sr5CareerCheckpointPhase.Applying, "Applying did not survive fresh-process model reopen.");
            Require(!fixture.BeginAgain(), "Recovered Applying allowed redispatch.");
            Require(!owners.TryRunWhenUnowned(() => (true, ""), out _), "Recovered owner was lost.");
            await fixture.Resolve();
            Require(fixture.Dispatches() == 0, "Recovery replayed mutation.");
            Console.WriteLine($"PASS {feature} fresh-process model reopen without dispatch");
            return;
        }
        // This control models the OS finishing an earlier review save, so the
        // later Applying fence must stand on its own even with old Apply stores.
        if (mode == "journal-fence") disk.PersistSetup();
        Require(disk.Disk.ContainsKey(fixture.Key), "Review was not committed to disk.");
        if (mode == "legacy")
        {
            Require((feature == "attribute" && fixture.Key == "sr5.career.attribute.draft.v1")
                || (feature == "knowledge" && fixture.Key == "sr5.career.knowledge-language.draft.v1"), "Legacy key changed.");
            Require(!disk.Disk.Keys.Any(k => k.StartsWith(fixture.Key + ".workspace.")), "Legacy review migrated on navigation.");
        }
        if (mode is "review-remove-no-lease" or "review-remove-stale-account")
        {
            fixture.ChangeBinding(mode == "review-remove-no-lease" ? "lease" : "account");
            string original = disk.Disk[fixture.Key];
            int commits = disk.CommitCount, applies = disk.ApplyCount;
            Require(!await Task.Run(fixture.DeleteReviewed), "Review deletion accepted denied owner admission.");
            Require(disk.Disk[fixture.Key] == original && disk.CommitCount == commits && disk.ApplyCount == applies,
                "Denied review deletion changed persisted evidence.");
            Require(fixture.Dispatches() == 0, "Denied review deletion dispatched mutation.");
            Console.WriteLine($"PASS {feature} {mode}");
            return;
        }
        if (mode is "review-remove" or "review-remove-false")
        {
            if (mode.EndsWith("false")) disk.BeforeCommit = (key, remove) => !(key == fixture.Key && remove);
            bool deleted = await Task.Run(fixture.DeleteReviewed);
            Require(deleted == (mode == "review-remove"), "Review deletion ignored disk result.");
            Require(disk.Disk.ContainsKey(fixture.Key) == !deleted, "Deletion disagrees with disk.");
            Require(fixture.Dispatches() == 0, "Deleting a review dispatched mutation.");
            if (!deleted) Require(fixture.Phase() is null, "Uncertain deletion trusted cache absence.");
            Console.WriteLine($"PASS {feature} {mode}");
            return;
        }

        int uiThread = Environment.CurrentManagedThreadId;
        bool committedOnUi = false;
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        bool block = mode is "blocked" or "depart" or "switch-owner" or "switch-workspace" or "switch-revision" or "switch-account" or "depart-applied";
        bool failure = mode is "owner-false" or "checkpoint-false" or "checkpoint-throw" or "storage-unavailable";
        disk.BeforeCommit = (key, remove) =>
        {
            committedOnUi |= Environment.CurrentManagedThreadId == uiThread;
            Require(!committedOnUi, "Disk commit ran on the UI thread.");
            if (mode == "owner-false" && IsOwnerKey(key)) return false;
            if (mode == "owner-remove-false" && IsOwnerKey(key) && remove) return false;
            if (key == fixture.Key && !remove)
            {
                if (mode == "checkpoint-false") return false;
                if (mode is "checkpoint-throw" or "storage-unavailable") throw new IOException("Modeled unavailable storage");
                if (block)
                {
                    entered.Set();
                    if (!release.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException("UI never released commit");
                }
            }
            return true;
        };
        try
        {
            // Exercise the real confirmation handler (including its one-shot gate).
            ((IButtonController)fixture.Apply).SendClicked();
            Require(!committedOnUi, "Disk commit ran on the UI thread.");
            Task action = fixture.Page.LastAction;
            ((IButtonController)fixture.Apply).SendClicked();
            Require(ReferenceEquals(action, fixture.Page.LastAction), "Second confirmation started another operation.");
            if (block)
            {
                await Until(() => entered.IsSet);
                Require(!action.IsCompleted && fixture.Dispatches() == 0, "Dispatch escaped blocked disk commit.");
                // A posted UI callback and input event must run before disk release.
                var typed = new Entry(); bool changed = false;
                typed.TextChanged += (_, _) => changed = true;
                var heartbeat = new TaskCompletionSource();
                SynchronizationContext.Current!.Post(_ => { typed.Text = "responsive"; heartbeat.SetResult(); }, null);
                await heartbeat.Task;
                Require(changed, "Input was blocked behind persistence.");
                if (mode.StartsWith("depart")) fixture.Page.ModelDeparture();
                if (mode == "switch-owner") fixture.ChangeOwner();
                if (mode == "switch-account") fixture.ChangeBinding("account");
                if (mode == "switch-workspace") fixture.ChangeBinding("workspace");
                if (mode == "switch-revision") fixture.ChangeBinding("revision");
                release.Set();
            }
            await action.WaitAsync(TimeSpan.FromSeconds(10));
            Require(!committedOnUi, "Disk commit ran on the UI thread after a wait.");
            Require(fixture.DispatchFailure?.Invoke() is null, fixture.DispatchFailure?.Invoke()?.ToString() ?? "");
            bool switched = mode.StartsWith("switch-");
            Require(fixture.Dispatches() == (failure || switched ? 0 : 1), "Wrong mutation dispatch count.");
            if (mode.StartsWith("depart")) Require(fixture.Page.Alerts == 0, "Departed page displayed a result.");
            if (failure)
            {
                Require(fixture.Page.Alerts == 1, "Current page did not display the persistence error.");
                int commits = disk.CommitCount;
                Require(!fixture.BeginAgain(), "Failed memory write allowed retry.");
                Require(fixture.Phase() is null, "Uncertain cache was trusted as durable.");
                Require(!owners.TryRunWhenUnowned(() => (true, ""), out _), "Uncertain owner opened another lane.");
                Require(commits == disk.CommitCount, "Failure replayed storage writes.");
            }
            else if (!switched && mode != "not-applied" && mode != "owner-remove-false" && mode is not ("applied" or "depart-applied"))
            {
                Require(fixture.Phase() == Sr5CareerCheckpointPhase.Applying, "Unknown outcome lost Applying.");
                Require(!fixture.BeginAgain(), "Unknown outcome allowed retry.");
                Require(!owners.TryRunWhenUnowned(() => (true, ""), out _), "Unknown outcome lost owner.");
            }
            else if (mode is "applied" or "depart-applied")
            {
                Require(fixture.Phase() == Sr5CareerCheckpointPhase.Applied, "Verified advancement was not recorded.");
                Require(!disk.Disk.Keys.Any(IsOwnerKey), "Resolved owner removal was not durable.");
                Require(!fixture.BeginAgain(), "Applied advancement allowed redispatch.");
            }
            else if (mode == "not-applied")
            {
                Require(fixture.Phase() == Sr5CareerCheckpointPhase.Reviewed, "Verified rejection not recorded.");
                Require(!disk.Disk.Keys.Any(IsOwnerKey), "Resolved owner removal was not durable.");
            }
            else if (mode == "owner-remove-false")
            {
                Require(disk.Disk.Keys.Any(IsOwnerKey), "Failed owner removal lost durable owner.");
                Require(!owners.TryRunWhenUnowned(() => (true, ""), out _), "Failed owner removal allowed another mutation.");
            }
            Require(disk.ApplyCount == 0, "Advancement persistence used MAUI Apply.");
            Console.WriteLine($"PASS {feature} {mode}: actual page confirmation, disk fence, dispatch and replay guards");
        }
        finally { release.Set(); }
    }

    private static async Task Until(Func<bool> ready)
    {
        var until = DateTime.UtcNow.AddSeconds(5);
        while (!ready()) { Require(DateTime.UtcNow < until, "Commit did not enter blocking model."); await Task.Delay(10); }
    }

    private sealed record Fixture(NativePageBase Page, string Key, Func<int> Dispatches,
        Func<Sr5CareerCheckpointPhase?> Phase, Func<bool> BeginAgain, Func<bool> DeleteReviewed,
        Func<Task> Resolve, Action ChangeOwner, Action<string> ChangeBinding, Func<Exception?>? DispatchFailure = null)
    {
        public Button Apply => (Button)Page.GetType().GetField("_apply", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(Page)!;
    }

    private static readonly OwnerContextStamp CareerAccount = new(OwnerScope.LocalSingleUser, "career-authority-fixture", 1);
    private static readonly OwnerContextStamp OtherCareerAccount = new(new OwnerScope("career-authority-other"), "career-authority-fixture", 2);

    private static RunnerSessionCoordinator Session(Sr5CareerRunnerBinding binding)
    {
        var session = new RunnerSessionCoordinator();
        session.State.DisplayOwnerContext = CareerAccount;
        session.State.Session = (CareerAccount, false);
        session.PersistenceOwnerContext = CareerAccount;
        session.DamageJournalOwnerLeaseAvailable = true;
        SetBinding(session, binding); return session;
    }

    private static Func<bool> CaptureAccountCurrent(RunnerSessionCoordinator session)
    {
        var account = session.State.DisplayOwnerContext;
        return () => session.IsCareerNavigationOwnerCurrent(account) && session.State.ConflictState is null;
    }

    private static Func<IDisposable?> CaptureJournalOwner(RunnerSessionCoordinator session, CharacterWorkspaceId workspace)
    {
        var account = session.State.DisplayOwnerContext;
        return () => session.TryAcquireDamageJournalOwner(account, workspace, out var lease) ? lease : null;
    }

    private static bool ChangeOwnerAdmission(RunnerSessionCoordinator session, string kind)
    {
        if (kind == "account")
        {
            session.State.DisplayOwnerContext = OtherCareerAccount;
            session.State.Session = (OtherCareerAccount, false);
            session.PersistenceOwnerContext = OtherCareerAccount;
        }
        else if (kind == "lease") session.DamageJournalOwnerLeaseAvailable = false;
        else return false;
        return true;
    }
    private static void SetBinding(RunnerSessionCoordinator session, Sr5CareerRunnerBinding binding)
    {
        session.State.Profile = new(binding.Created); session.State.Rules = new(binding.GameEdition);
        session.State.WorkspaceId = binding.WorkspaceId; session.State.ContentRevision = binding.ContentRevision;
        session.State.SavedRevision = binding.SavedRevision; session.State.IsDirty = binding.IsDirty;
        session.State.Error = binding.Error;
    }
    private static Sr5CareerRunnerBinding Changed(Sr5CareerRunnerBinding binding, string kind)
        => kind == "workspace" ? binding with { WorkspaceId = new CharacterWorkspaceId("other-runner") }
            : binding with { ContentRevision = 42, SavedRevision = 42 };

    private static Fixture SkillFixture(string mode)
    {
        var draft = Draft(); var presenter = FakePresenter.BeforeApply(); var owner = new MutableOwnerAuthority(OwnerId);
        var session = Session(presenter.Binding);
        var authority = new Sr5CareerLiveReviewedCheckpointAuthority(owner, presenter.Skills!, () => presenter.Binding,
            CaptureAccountCurrent(session), session.State.DisplayOwnerContext, CaptureJournalOwner(session, WorkspaceId));
        var store = Sr5CareerDraftCheckpointStore.CreateDefault(authority);
        var coordinator = new Sr5CareerActiveSkillCoordinator(presenter, owner);
        Sr5CareerDraftCheckpoint reviewed;
        if (mode == "reopen") Require(store.TryRead(out reviewed, out _), "Missing recovered skill checkpoint.");
        else Require(store.TryCreate(authority.BindStandaloneReview(Sr5CareerDraftCheckpoint.FromDraft(draft)), out reviewed, out _), "Review creation failed.");
        const string key = "sr5.career.active-skill.draft.v1";
        presenter.ApplyHandler = request =>
        {
            Require(request == draft.ToRequest(), "Dispatched skill action changed.");
            AssertDiskApplying(key);
            if (mode is not ("not-applied" or "owner-remove-false")) presenter.Skills = null;
            return Task.FromResult(false);
        };
        NativePageBase page = mode == "reopen" ? new EmptyPage(session) : new Sr5CareerActiveSkillReviewPage(session, draft, reviewed, coordinator, store, authority);
        return new(page, key, () => presenter.ApplyCalls,
            () => store.TryRead(out var saved, out _) ? saved.Phase : null,
            () => store.TryBeginApply(Sr5CareerCheckpointCas.From(reviewed), out _, out _),
            () => store.TryDeleteReviewed(Sr5CareerCheckpointCas.From(reviewed), out _),
            async () => { presenter.Skills = null; await coordinator.ResolveAsync(reviewed); },
            () => owner.CurrentOwnerId = Guid.NewGuid(),
            kind =>
            {
                if (ChangeOwnerAdmission(session, kind)) return;
                presenter.BindingValue = Changed(presenter.Binding, kind); SetBinding(session, presenter.Binding);
            });
    }

    private static Fixture AttributeFixture(string mode)
    {
        var input = new CharacterCareerAttributeAdvanceInput(new("BOD", CharacterCareerAttributeKind.Normal),
            true, CharacterCareerAttributeAdvanceRules.RulesetId, "Body", 1, 1, 2, 6, 1, 30,
            true, false, false, true, 0, new(5, false), [], "<attribute />", "<settings />");
        Require(CharacterCareerAttributeAdvanceRules.TryCreateQuote(input, out var quote), "Invalid attribute fixture.");
        var editor = new CareerAttributeAdvanceEditorState(WorkspaceId, 41, [quote], 0, [], 0);
        Require(Sr5CareerAttributeDraft.TryCreate(editor, quote, OwnerId, ActionId, ExpenseDate, out var draft, out _), "Invalid attribute draft.");
        var presenter = new AttributePresenter { Editor = editor, Binding = new(true, "SR5", WorkspaceId, 41, 41, false, null) };
        var owner = new MutableOwnerAuthority(OwnerId); var session = Session(presenter.Binding);
        var authority = new Sr5CareerAttributeLiveCheckpointAuthority(owner, editor, () => presenter.Binding);
        var store = Sr5CareerAttributeCheckpointStore.CreateDefault(authority);
        var coordinator = new Sr5CareerAttributeCoordinator(presenter, owner);
        string key = "sr5.career.attribute.draft.v1";
        if (mode == "legacy")
        {
            global::Android.Preferences.PreferenceManager.Store.Memory[key] = JsonSerializer.Serialize(Sr5CareerAttributeCheckpoint.FromDraft(draft));
            global::Android.Preferences.PreferenceManager.Store.PersistSetup();
        }
        else key += ".workspace." + authority.Scope.Key;
        Sr5CareerAttributeCheckpoint reviewed;
        if (mode is "legacy" or "reopen") Require(store.TryRead(out reviewed, out _), "Missing persisted attribute checkpoint.");
        else Require(store.TryCreate(Sr5CareerAttributeCheckpoint.FromDraft(draft), out reviewed, out _), "Review creation failed.");
        presenter.Apply = request =>
        {
            Require(request == draft.ToRequest(), "Dispatched attribute action changed."); AssertDiskApplying(key);
            if (mode is not ("not-applied" or "owner-remove-false")) presenter.Editor = null;
            return Task.FromResult(false);
        };
        NativePageBase page = mode == "reopen" ? new EmptyPage(session) : new Sr5CareerAttributeReviewPage(session, draft, reviewed, coordinator, store, authority);
        return new(page, key, () => presenter.Calls,
            () => store.TryRead(out var saved, out _) ? saved.Phase : null,
            () => store.TryBeginApply(Sr5CareerAttributeCheckpointCas.From(reviewed), out _, out _),
            () => store.TryDeleteReviewed(Sr5CareerAttributeCheckpointCas.From(reviewed), out _),
            async () => { presenter.Editor = null; await coordinator.ResolveAsync(reviewed); },
            () => owner.CurrentOwnerId = Guid.NewGuid(),
            kind => { presenter.Binding = Changed(presenter.Binding, kind); SetBinding(session, presenter.Binding); });
    }

    private static void AssertDiskApplying(string key)
    {
        var disk = global::Android.Preferences.PreferenceManager.Store;
        Require(disk.Disk.TryGetValue(key, out string? payload) && payload.Contains("\"Phase\":1"), "Mutation dispatched before Applying reached disk.");
        Require(disk.Disk.Keys.Any(k => k.StartsWith("sr5.career.mutation-owner.")), "Mutation dispatched before owner reached disk.");
    }
    private sealed class EmptyPage(RunnerSessionCoordinator session) : NativePageBase(session);
    private sealed class AttributePresenter : ISr5CareerAttributePresenter
    {
        public required Sr5CareerRunnerBinding Binding { get; set; }
        public CareerAttributeAdvanceEditorState? Editor { get; set; }
        public Func<CareerAttributeAdvanceRequest, Task<bool>> Apply { get; set; } = _ => Task.FromResult(false);
        public int Calls { get; private set; }
        public Task<CareerAttributeAdvanceEditorState?> LoadAttributesAsync(CancellationToken token) => Task.FromResult(Editor);
        public Task<bool> ApplyAndSaveAsync(CareerAttributeAdvanceRequest request, CancellationToken token) { Calls++; return Apply(request); }
    }

    private sealed class UiPump : SynchronizationContext
    {
        private readonly BlockingCollection<(SendOrPostCallback Callback, object? State)> _queue = new();
        public override void Post(SendOrPostCallback callback, object? state) => _queue.Add((callback, state));
        public static void Run(Func<Task> action)
        {
            var prior = Current; var pump = new UiPump(); SetSynchronizationContext(pump);
            try
            {
                var task = action(); var deadline = DateTime.UtcNow.AddSeconds(30);
                while (!task.IsCompleted)
                {
                    Require(DateTime.UtcNow < deadline, "Modeled UI pump exceeded deadline.");
                    if (pump._queue.TryTake(out var item, 50)) item.Callback(item.State);
                }
                task.GetAwaiter().GetResult();
            }
            finally { SetSynchronizationContext(prior); pump._queue.Dispose(); }
        }
    }
}
