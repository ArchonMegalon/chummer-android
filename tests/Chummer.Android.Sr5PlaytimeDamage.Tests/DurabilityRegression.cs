using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Chummer.Android.Native;
using Chummer.Application.Owners;
using Chummer.Contracts.Owners;
using Chummer.Contracts.Workspaces;
using Chummer.Presentation.Overview;
using Microsoft.Maui.Controls;

// Runs the production pages and durable store against explicit boundary seams.
// Each invocation is a fresh process; reopen reads only the modeled disk files.
internal static class DamageDurabilityRegression
{
    private static readonly OwnerScope Account = new("damage-owner-a");
    private static readonly CharacterWorkspaceId Workspace = new("damage-runner-a");
    private static readonly OwnerContextStamp Stamp = new(Account, "damage-model", 1);
    private sealed record Runner(int Physical = 1, int Stun = 2, long Revision = 40);

    public static Task RunAsync(string[] args)
    {
        using var ui = new UiQueue();
        ui.Run(() => CheckAsync(args, ui));
        return Task.CompletedTask;
    }

    private static async Task CheckAsync(string[] args, UiQueue ui)
    {
        string mode = args[0], path = args[2];
        var track = Enum.Parse<WorkspaceConditionMonitorTrack>(args[1]);
        string token = Sr5PlaytimeDamageWizardPage.Token(track);
        var disk = global::Android.Preferences.PreferenceManager.Store;
        disk.Open(path);
        Runner runner = File.Exists(path + ".runner")
            ? JsonSerializer.Deserialize<Runner>(File.ReadAllText(path + ".runner"))! : new();
        void SaveRunner() => File.WriteAllText(path + ".runner", JsonSerializer.Serialize(runner));
        SaveRunner();
        var session = new RunnerSessionCoordinator
        {
            ReadSavedRevision = () => JsonSerializer.Deserialize<Runner>(File.ReadAllText(path + ".runner"))!.Revision
        };
        void Hydrate() => session.State = new CharacterOverviewState
        {
            WorkspaceId = Workspace, DisplayOwnerContext = Stamp, Session = new(Stamp),
            ContentRevision = runner.Revision, SavedRevision = runner.Revision,
            ActiveConditionMonitor = Editor(runner)
        };
        Hydrate();
        var store = Sr5PlaytimeDamageJournalStore.CreateDefault(Account, track, Workspace);
        string key = Key(Account, Workspace, track);
        string otherKey = Key(Account, Workspace, track == WorkspaceConditionMonitorTrack.Physical
            ? WorkspaceConditionMonitorTrack.Stun : WorkspaceConditionMonitorTrack.Physical);
        var otherStore = Sr5PlaytimeDamageJournalStore.CreateDefault(Account,
            track == WorkspaceConditionMonitorTrack.Physical ? WorkspaceConditionMonitorTrack.Stun : WorkspaceConditionMonitorTrack.Physical, Workspace);
        if (mode == "legacy")
        {
            string legacy = $"sr5.playtime.damage.{token}.{Hash(Workspace.Value)}.v1";
            disk.Memory[legacy] = "unattributed";
            disk.PersistSetup();
            foreach (var owner in new[] { Account, new OwnerScope("damage-owner-b") })
            {
                var quarantined = Sr5PlaytimeDamageJournalStore.CreateDefault(owner, track, Workspace);
                Require(!quarantined.TryRead(out _, out var blocker)
                    && blocker == Sr5PlaytimeDamageJournalStore.LegacyUnattributedBlocker, "Legacy was adopted.");
            }
            Require(disk.Disk[legacy] == "unattributed" && disk.CommitCount == 0, "Legacy was changed.");
            Console.WriteLine($"PASS {track} legacy quarantine");
            return;
        }
        if (mode.StartsWith("reopen"))
        {
            Require(store.TryRead(out var pending, out var error), error);
            var recovery = new Sr5PlaytimeDamageWizardPage(session, track, Workspace);
            await recovery.ModelAppearance();
            Require(store.TryRead(out var recovered, out error), error);
            bool applied = mode == "reopen-applied";
            Require(recovered!.Phase == (applied ? Sr5PlaytimeDamageTransactionPhase.Applied : Sr5PlaytimeDamageTransactionPhase.Reviewed), "Wrong recovery phase.");
            Require(recovered.Quote.ActionId == pending!.Quote.ActionId && recovered.Quote == pending.Quote, "Recovery changed command.");
            if (applied) Require(recovered.Receipt is { } receipt && receipt.IsExact()
                && receipt.ActionId == pending.Quote.ActionId && runner.Revision == 41
                && (track == WorkspaceConditionMonitorTrack.Physical ? runner.Physical : runner.Stun) == 4, "Missing exact applied authority.");
            if (applied)
            {
                string expected = track == WorkspaceConditionMonitorTrack.Physical ? "Physical: 1 → 4" : "Stun: 2 → 4";
                var labels = Elements(recovery).OfType<Label>().ToArray();
                Require(labels.Any(l => l.Text == expected)
                    && !labels.Any(l => l.Text?.Contains("receipt", StringComparison.OrdinalIgnoreCase) == true
                        || l.Text?.Contains("revision", StringComparison.OrdinalIgnoreCase) == true),
                    "A recovered save must show the track change without technical details.");
            }
            string resolved = disk.Disk[key];
            await recovery.ModelAppearance();
            Require(disk.Disk[key] == resolved && session.Calls == 0 && disk.ApplyCount == 0, "Recovery replayed or rewrote receipt.");
            Require(OtherTrackUnchanged(runner, track), "Recovery lost other condition track.");
            Require(disk.Disk[otherKey] == File.ReadAllText(path + ".other"), "Other journal lost across process restart.");
            Console.WriteLine($"PASS {track} {mode}: authority resolved once, zero dispatch");
            return;
        }
        var snapshot = Sr5PlaytimeDamageWizardPage.ProjectForOriginalOwner(session, Stamp, Workspace, track)!;
        Require(Sr5PlaytimeDamageIntegrity.TryQuote(snapshot, 4, Guid.NewGuid(), out var quote), "Quote failed.");
        if (mode == "probe-review")
        {
            var wizard = new Sr5PlaytimeDamageWizardPage(session, track, Workspace);
            var navigation = new NavigationProbe();
            ((Microsoft.Maui.Controls.Internals.NavigationProxy)wizard.Navigation).Inner = navigation;
            await wizard.ModelAppearance();
            Elements(wizard).OfType<Picker>().Single().SelectedIndex = 4;
            ((IButtonController)Elements(wizard).OfType<Button>().Single(b =>
                b.AutomationId == $"sr5-playtime-damage-{token}-open-review")).SendClicked();
            await wizard.LastAction;
            Require(navigation.Pushes == 1 && disk.Disk.ContainsKey(key) && disk.ApplyCount == 0,
                "Review navigated without a committed recoverable command.");
            Console.WriteLine($"PASS {track} probe-review: durable before navigation");
            return;
        }
        var otherSnapshot = Sr5PlaytimeDamageWizardPage.ProjectForOriginalOwner(session, Stamp, Workspace,
            track == WorkspaceConditionMonitorTrack.Physical ? WorkspaceConditionMonitorTrack.Stun : WorkspaceConditionMonitorTrack.Physical)!;
        Require(Sr5PlaytimeDamageIntegrity.TryQuote(otherSnapshot, 5, Guid.NewGuid(), out var otherQuote)
            && otherStore.TryWriteReview(otherQuote, Guid.NewGuid(), out _, out _), "Other track setup failed.");
        string otherBytes = disk.Disk[otherKey];
        File.WriteAllText(path + ".other", otherBytes);
        string foreignKey = Key(new OwnerScope("damage-owner-b"), Workspace, track);
        disk.Memory[foreignKey] = "foreign-account-sentinel";
        disk.PersistSetup();
        session.Dispatch = request =>
        {
            Require(Environment.CurrentManagedThreadId == ui.Thread, "Core continuation did not return to UI context.");
            var applying = JsonSerializer.Deserialize<Sr5PlaytimeDamageJournal>(disk.Disk[key])!;
            Require(applying.Phase == Sr5PlaytimeDamageTransactionPhase.Applying && applying.IsExact()
                && applying.Quote.FilledAfter == request.Filled, "Core reached before recoverable command commit.");
            Require(disk.Disk.Any(pair => pair.Key.StartsWith("sr5.career.mutation-owner.")
                && pair.Value.Contains(applying.Quote.ActionId.ToString())), "Core reached before shared owner commit.");
            if (mode == "lost-before") throw new IOException("Modeled response lost before authority commit.");
            runner = request.Track == WorkspaceConditionMonitorTrack.Physical
                ? runner with { Physical = request.Filled, Revision = runner.Revision + 1 }
                : runner with { Stun = request.Filled, Revision = runner.Revision + 1 };
            SaveRunner(); Hydrate();
            if (mode == "lost-after") throw new IOException("Modeled response lost after authority commit.");
            return Task.FromResult<WorkspaceSaveReceipt?>(new(Workspace, 0, "sr5", ContentRevision: runner.Revision, SavedRevision: runner.Revision));
        };
        if (mode is "after-run-ack" or "after-run-changed")
        {
            var wizard = new Sr5PlaytimeDamageWizardPage(session, track, Workspace, preserveDraftOnContextChange: true);
            var navigation = new NavigationProbe();
            ((Microsoft.Maui.Controls.Internals.NavigationProxy)wizard.Navigation).Inner = navigation;
            await wizard.ModelAppearance();
            Elements(wizard).OfType<Picker>().Single().SelectedIndex = 4;
            async Task Click(NativePageBase source, string action)
            {
                var control = Elements(source).OfType<Button>().Single(b =>
                    b.AutomationId == $"sr5-playtime-damage-{token}-{action}");
                Require(control.IsEnabled, "Expected enabled " + action);
                ((IButtonController)control).SendClicked();
                await source.LastAction.WaitAsync(TimeSpan.FromSeconds(10));
            }
            await Click(wizard, "open-review");
            var issued = JsonSerializer.Deserialize<Sr5PlaytimeDamageJournal>(disk.Disk[key])!;
            if (mode == "after-run-changed")
            {
                // An edit not covered by the applied receipt must remain inert.
                Elements(wizard).OfType<Picker>().Single().SelectedIndex = 6;
            }
            var confirmation = new Sr5PlaytimeDamageReviewPage(session, store, issued);
            ((Microsoft.Maui.Controls.Internals.NavigationProxy)confirmation.Navigation).Inner = navigation;
            await confirmation.ModelAppearance();
            await Click(confirmation, "confirm");
            Require(confirmation.Alerts.SequenceEqual(new[] { "Damage saved" }) && session.Calls == 1
                && runner.Revision == 41 && navigation.Pops == 1, "Expected one confirmed edit.");
            string summary = track == WorkspaceConditionMonitorTrack.Physical ? "Physical: 1 → 4" : "Stun: 2 → 4";
            Require(confirmation.Messages.SequenceEqual(new[] { summary }),
                "The saved alert must show the change on this track.");
            await wizard.ModelAppearance();
            var labels = Elements(wizard).OfType<Label>().ToArray();
            Require(labels.Any(l => l.Text == summary)
                && !labels.Any(l => l.AutomationId == $"sr5-playtime-damage-{token}-receipt-digest"
                    || l.Text?.Contains("revision", StringComparison.OrdinalIgnoreCase) == true)
                && Elements(wizard).OfType<Button>().Single(b =>
                    b.AutomationId == $"sr5-playtime-damage-{token}-receipt-acknowledge").Text == "Done",
                "The saved damage card must show the same change without storage details.");
            await Click(wizard, "receipt-acknowledge");
            Require(!disk.Disk.ContainsKey(key) && session.Calls == 1 && runner.Revision == 41
                && OtherTrackUnchanged(runner, track) && session.Leases == 0, "Acknowledgment altered damage.");
            var retained = Elements(wizard).OfType<Label>().SingleOrDefault(l =>
                l.AutomationId == $"sr5-playtime-damage-{token}-retained-choice");
            var editor = Elements(wizard).OfType<Picker>().SingleOrDefault();
            if (mode == "after-run-ack")
                Require(retained is null && editor is { SelectedIndex: 4, IsEnabled: true },
                    "After Run presented the acknowledged edit as an unsaved conflict.");
            else
                Require(retained?.Text?.Contains("6") == true && editor is null,
                    "The receipt discarded or silently rebased an unrelated unconfirmed choice.");
            Console.WriteLine($"PASS {track} {mode}: one save, exact receipt and subsequent editor state");
            return;
        }

        bool creating = mode.StartsWith("review-");
        Sr5PlaytimeDamageJournal review = null!;
        if (!creating) Require(store.TryWriteReview(quote, Guid.NewGuid(), out review, out _), "Review setup failed.");
        bool removing = mode.StartsWith("remove-");
        NativePageBase page;
        string button;
        if (removing)
        {
            Require(store.TryBeginApplying(review, out var applying, out _), "Applying setup failed.");
            runner = track == WorkspaceConditionMonitorTrack.Physical ? runner with { Physical = 4, Revision = 41 } : runner with { Stun = 4, Revision = 41 };
            SaveRunner(); Hydrate();
            var observed = Sr5PlaytimeDamageWizardPage.ProjectForOriginalOwner(session, Stamp, Workspace, track)!;
            Require(store.TryComplete(applying, observed, out _, out _), "Receipt setup failed.");
            page = new Sr5PlaytimeDamageWizardPage(session, track, Workspace);
            button = $"sr5-playtime-damage-{token}-receipt-acknowledge";
        }
        else if (creating)
        {
            page = new Sr5PlaytimeDamageWizardPage(session, track, Workspace);
            button = $"sr5-playtime-damage-{token}-open-review";
        }
        else
        {
            page = new Sr5PlaytimeDamageReviewPage(session, store, review);
            button = $"sr5-playtime-damage-{token}-confirm";
        }
        // Observe navigation through MAUI's actual page proxy; native handler is absent.
        var nav = new NavigationProbe();
        ((Microsoft.Maui.Controls.Internals.NavigationProxy)page.Navigation).Inner = nav;
        NativeTheme.TechnicalDetailsEnabled = removing;
        await page.ModelAppearance();
        if (removing)
            Require(Elements(page).OfType<Label>().Any(l =>
                l.AutomationId == $"sr5-playtime-damage-{token}-receipt-digest"),
                "Proof mode lost the saved damage digest.");
        if (creating) Elements(page).OfType<Picker>().Single().SelectedIndex = 4;
        var control = Elements(page).OfType<Button>().Single(b => b.AutomationId == button);
        Require(control.IsEnabled, "Expected control disabled.");
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        bool held = mode is "success" or "switch-owner" or "switch-runner" or "depart"
            or "review-success" or "review-switch-owner" or "remove-success" or "remove-switch-runner";
        bool failed = mode.EndsWith("false") || mode.EndsWith("throw");
        bool hit = false, commitOnUi = false;
        disk.BeforeCommit = (changed, remove) =>
        {
            commitOnUi |= Environment.CurrentManagedThreadId == ui.Thread;
            Require(!commitOnUi, "Disk commit blocked UI thread.");
            bool target = mode == "owner-false" ? changed.StartsWith("sr5.career.mutation-owner.") && !remove
                : mode == "owner-remove-false" ? changed.StartsWith("sr5.career.mutation-owner.") && remove
                : changed == key && (removing ? remove : !remove &&
                    (creating || JsonSerializer.Deserialize<Sr5PlaytimeDamageJournal>(disk.Memory[key])!.Phase ==
                        (mode == "resolution-false" ? Sr5PlaytimeDamageTransactionPhase.Applied : Sr5PlaytimeDamageTransactionPhase.Applying)));
            if (!target) return true;
            hit = true;
            if (held && !release.IsSet)
            {
                entered.Set();
                Require(release.Wait(TimeSpan.FromSeconds(10)), "UI could not release held commit.");
            }
            if (mode.EndsWith("throw")) throw new IOException("Modeled commit exception after memory update.");
            return !failed;
        };
        ((IButtonController)control).SendClicked();
        Task action = page.LastAction;
        Require(!commitOnUi, "Disk commit ran on the UI thread.");
        if (held)
        {
            await Task.Run(() => Require(entered.Wait(TimeSpan.FromSeconds(5)), "Expected commit never entered."));
            Require(!action.IsCompleted && session.Calls == 0, "Core/action passed held journal commit.");
            ((IButtonController)control).SendClicked();
            Require(ReferenceEquals(action, page.LastAction), "Duplicate click entered second command.");
            if (mode.Contains("switch-owner")) session.State = session.State with
            { DisplayOwnerContext = new(new OwnerScope("damage-owner-b"), "damage-model", 2), Session = new(new(new OwnerScope("damage-owner-b"), "damage-model", 2)) };
            if (mode.Contains("switch-runner")) session.State = session.State with { WorkspaceId = new("damage-runner-b") };
            if (mode == "depart") page.ModelDeparture();
            release.Set();
        }
        await action.WaitAsync(TimeSpan.FromSeconds(10));
        Require(disk.ApplyCount == 0, "Damage used asynchronous MAUI Apply.");
        Require(disk.Disk[otherKey] == otherBytes && disk.Disk[foreignKey] == "foreign-account-sentinel", "Another scope's bytes changed.");
        Require(OtherTrackUnchanged(runner, track) && session.Leases == 0, "Other track changed or owner lease leaked.");
        if (failed)
        {
            Require(hit, "Failure point missed.");
            Require(session.Calls == (mode is "resolution-false" or "owner-remove-false" ? 1 : 0), "Wrong dispatch count at failed commit.");
            Require(!page.Alerts.Contains("Damage saved") && nav.Pushes == 0 && nav.Pops == 0, "Failed durability claimed success.");
            var fresh = Sr5PlaytimeDamageJournalStore.CreateDefault(Account, track, Workspace);
            Require(!fresh.TryRead(out _, out var blocker) && !string.IsNullOrWhiteSpace(blocker), "Fresh store trusted uncertain memory.");
            Require(!otherStore.TryRead(out _, out blocker) && !string.IsNullOrWhiteSpace(blocker), "Other track ignored shared uncertainty.");
        }
        else if (mode.Contains("switch") || mode == "depart")
            Require(session.Calls == 0 && page.Alerts.Count == 0 && nav.Pushes == 0 && nav.Pops == 0, "Stale runner/account received work or feedback.");
        else if (mode.StartsWith("lost"))
            Require(session.Calls == 1 && JsonSerializer.Deserialize<Sr5PlaytimeDamageJournal>(disk.Disk[key])!.Phase == Sr5PlaytimeDamageTransactionPhase.Applying
                && !page.Alerts.Contains("Damage saved"), "Lost response was replayable or reported saved.");
        else if (creating) Require(nav.Pushes == 1 && session.Calls == 0 && disk.Disk.ContainsKey(key), "Review was not committed before navigation.");
        else if (removing) Require(!disk.Disk.ContainsKey(key) && session.Calls == 0, "Receipt removal not durable.");
        else Require(session.Calls == 1 && runner.Revision == 41 && page.Alerts.SequenceEqual(new[] { "Damage saved" })
            && nav.Pops == 1 && store.TryRead(out var applied, out _) && applied!.Receipt!.IsExact(), "Expected one applied receipt/feedback.");
        Console.WriteLine($"PASS {track} {mode}: dispatch={session.Calls}, commits={disk.CommitCount}, apply={disk.ApplyCount}");
    }
    private static bool OtherTrackUnchanged(Runner r, WorkspaceConditionMonitorTrack t) => t == WorkspaceConditionMonitorTrack.Physical ? r.Stun == 2 : r.Physical == 1;
    private static string Hash(string s) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(s)));
    private static string Key(OwnerScope a, CharacterWorkspaceId w, WorkspaceConditionMonitorTrack t) => $"sr5.playtime.damage.{Sr5PlaytimeDamageWizardPage.Token(t)}.{Hash(a.NormalizedValue)}.{Hash(w.Value)}.v2";
    private static ConditionMonitorEditorState Editor(Runner r) => new(true,
    [new(WorkspaceConditionMonitorTrack.Physical, "Physical", r.Physical, 10, 2, 12, 0, "Body", false),
     new(WorkspaceConditionMonitorTrack.Stun, "Stun", r.Stun, 10, 0, 10, 0, "Willpower", false)]);
    private static IEnumerable<Element> Elements(Element root)
    {
        yield return root;
        if (root is IElementController e) foreach (var c in e.LogicalChildren) foreach (var child in Elements(c)) yield return child;
    }
    private static void Require(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
    private sealed class UiQueue : SynchronizationContext, IDisposable
    {
        private readonly BlockingCollection<(SendOrPostCallback, object?)> _queue = new();
        public int Thread { get; } = Environment.CurrentManagedThreadId;
        public override void Post(SendOrPostCallback d, object? state) => _queue.Add((d, state));
        public void Run(Func<Task> action)
        {
            var prior = Current; SetSynchronizationContext(this);
            try
            {
                Task task = action();
                while (!task.IsCompleted) if (_queue.TryTake(out var item, 100)) item.Item1(item.Item2);
                task.GetAwaiter().GetResult();
            }
            finally { SetSynchronizationContext(prior); }
        }
        public void Dispose() => _queue.Dispose();
    }
    private sealed class NavigationProbe : INavigation
    {
        public int Pushes, Pops;
        public IReadOnlyList<Page> NavigationStack => [];
        public IReadOnlyList<Page> ModalStack => [];
        public Task PushAsync(Page page) { Pushes++; return Task.CompletedTask; }
        public Task PushAsync(Page page, bool animated) => PushAsync(page);
        public Task<Page> PopAsync() { Pops++; return Task.FromResult<Page>(null!); }
        public Task<Page> PopAsync(bool animated) => PopAsync();
        public void InsertPageBefore(Page page, Page before) => throw new NotSupportedException();
        public void RemovePage(Page page) => throw new NotSupportedException();
        public Task<Page> PopModalAsync() => throw new NotSupportedException();
        public Task<Page> PopModalAsync(bool animated) => throw new NotSupportedException();
        public Task PopToRootAsync() => throw new NotSupportedException();
        public Task PopToRootAsync(bool animated) => throw new NotSupportedException();
        public Task PushModalAsync(Page page) => throw new NotSupportedException();
        public Task PushModalAsync(Page page, bool animated) => throw new NotSupportedException();
    }
}
