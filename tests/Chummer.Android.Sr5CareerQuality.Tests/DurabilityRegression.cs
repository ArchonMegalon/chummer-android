// Production Quality pages/coordinator/store, Core quotes and the existing disk/cache
// failure model. Managed UI responsiveness is not native Android acceptance.
using System.Collections.Concurrent;
using System.Text.Json;
using Chummer.Android.Native;
using Chummer.Contracts.Characters;
using Chummer.Presentation.Overview;
using Microsoft.Maui.Controls;

namespace Chummer.Android.Sr5CareerQuality.Tests;

internal static partial class Program
{
    private const string QualityKey = "sr5.career.quality.draft.v1";

    private static async Task CheckDurabilityAsync(string[] args)
    {
        string operation = args[0], mode = args[1], path = args[2];
        var disk = global::Android.Preferences.PreferenceManager.Store;
        disk.Open(path);
        var workspace = new FakeAtomicWorkspace();
        var presenter = new TestPresenter(workspace);
        var owner = new OwnerAuthority();
        var coordinator = new Sr5CareerQualityCoordinator(presenter, owner);
        if (mode.StartsWith("reopen"))
            workspace.Restore(JsonSerializer.Deserialize<CareerQualityAuthoritySnapshot>(File.ReadAllText(path + ".runner"))!);
        else if (operation == "remove")
        {
            // Arrange an owned Core bundle. The tested normal wizard removes this
            // exact instance; it never invents a local price or choice.
            var initial = (await coordinator.PrepareAsync())!;
            var draft = await coordinator.ReviewAsync(initial, initial.Quotes.Single(), Guid.NewGuid(), DateTime.Now);
            await presenter.ConfirmAndRefreshAsync(draft.Review, draft.TransactionId, draft.ExpenseDateLocal, default);
        }
        var editor = (await coordinator.PrepareAsync())!;
        var authority = new Sr5CareerQualityLiveCheckpointAuthority(owner, editor, () => presenter.Binding);
        var store = Sr5CareerQualityCheckpointStore.CreateDefault(authority);
        var session = new RunnerSessionCoordinator();
        void SetSession()
        {
            var b = presenter.Binding;
            session.State.WorkspaceId = b.WorkspaceId;
            session.State.ContentRevision = b.ContentRevision;
            session.State.SavedRevision = b.SavedRevision;
            session.State.IsDirty = b.IsDirty;
            session.State.Error = b.Error;
        }
        SetSession();
        int baseline = workspace.CommitCount;
        int dispatches = 0;
        presenter.BeforeConfirm = () =>
        {
            dispatches++;
            Require(disk.ApplyCount == 0, "MAUI Apply was used for a Quality journal.");
            var applying = JsonSerializer.Deserialize<Sr5CareerQualityCheckpoint>(disk.Disk[QualityKey])!;
            Require(applying.Phase == Sr5CareerCheckpointPhase.Applying, "Dispatch preceded the disk Applying checkpoint.");
            Require(disk.Disk.Any(pair => pair.Key.StartsWith("sr5.career.mutation-owner.")
                && pair.Value.Contains(applying.Draft.TransactionId.ToString())), "Dispatch preceded durable shared ownership.");
        };
        presenter.AfterConfirm = SetSession;

        if (mode.StartsWith("reopen"))
        {
            Require(store.TryRead(out var saved, out var failure), failure);
            if (mode == "reopen-reviewed")
            {
                Require(saved.Phase == Sr5CareerCheckpointPhase.Reviewed, "Earlier review was erased or replaced.");
                Require(saved.TryResume(editor, out _, out failure), failure);
            }
            else
            {
                var result = await coordinator.ResolveAsync(saved);
                bool applied = mode == "reopen-applied";
                Require(result.Status == (applied ? Sr5CareerQualityRecoveryStatus.AppliedVerified
                    : Sr5CareerQualityRecoveryStatus.NotAppliedVerified), result.Message);
                if (saved.Phase == Sr5CareerCheckpointPhase.Applying)
                    Require(store.TryRecordAuthoritativeResolution(Sr5CareerQualityCheckpointCas.From(saved), result,
                        out _, out failure), failure);
                Require(workspace.Snapshot.PersistedReceipts.Count(r => r.Receipt.TransactionId == saved.Draft.TransactionId)
                    == (applied ? 1 : 0), "Recovery changed receipt count.");
            }
            Require(dispatches == 0 && workspace.CommitCount == 0, "Restart recovery dispatched the operation again.");
            Console.WriteLine($"PASS {operation} {mode}");
            return;
        }

        bool reviewMode = mode.StartsWith("review-create");
        bool deleteMode = mode.StartsWith("review-remove") || mode.StartsWith("receipt-remove") || mode.StartsWith("correction-remove");
        var draftToApply = await coordinator.ReviewAsync(editor, editor.Quotes.Single(),
            Guid.Parse("d2000000-0000-4000-8000-000000000001"), new DateTime(2026, 12, 9, 12, 0, 0));
        var checkpoint = Sr5CareerQualityCheckpoint.FromDraft(draftToApply);
        if (!reviewMode) Require(store.TryCreate(checkpoint, out checkpoint, out var failure), failure);
        NativePageBase page;
        string button;
        if (reviewMode || mode.StartsWith("review-remove"))
        {
            page = new Sr5CareerQualityWizardPage(session, editor, coordinator, store, authority);
            button = reviewMode ? "sr5-career-quality-review" : "sr5-career-quality-abandon-reviewed";
        }
        else if (mode.StartsWith("receipt-remove") || mode.StartsWith("correction-remove"))
        {
            Require(store.TryBeginApply(Sr5CareerQualityCheckpointCas.From(checkpoint), out var applying, out var failure), failure);
            var result = await coordinator.ApplyAsync(draftToApply, applying, store);
            Require(result.Status == Sr5CareerQualityApplyStatus.Applied, result.Message);
            Require(store.TryRecordAuthoritativeResolution(Sr5CareerQualityCheckpointCas.From(applying), result.Resolution,
                out checkpoint, out failure), failure);
            page = new Sr5CareerQualityReceiptPage(session, result.Receipt!, checkpoint, coordinator, store, authority);
            button = mode.StartsWith("receipt-remove") ? "sr5-career-quality-receipt-acknowledge" : "sr5-career-quality-receipt-correct";
        }
        else
        {
            page = new Sr5CareerQualityReviewPage(session, draftToApply, checkpoint, coordinator, store, authority);
            button = "sr5-career-quality-apply";
        }
        page.Confirm = true;
        page.Prompt = "Explicit correction test";
        var navigation = new NavigationPage(page);
        await page.ModelAppearance();
        var control = FindButton(page, button);
        Require(control.IsEnabled, "Expected explicit action unavailable.");
        int uiThread = Environment.CurrentManagedThreadId;
        bool committedOnUi = false;
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        bool failureMode = mode.EndsWith("false") || mode.EndsWith("throw");
        bool delayed = mode is "blocked" or "depart" or "switch-owner" or "switch-runner" or "switch-revision"
            or "review-create" or "review-create-depart" or "review-create-owner" or "receipt-remove" or "review-remove" or "correction-remove";
        disk.BeforeCommit = (key, remove) =>
        {
            committedOnUi |= Environment.CurrentManagedThreadId == uiThread;
            Require(!committedOnUi, "Disk Commit ran on the modeled UI thread.");
            bool target = mode == "owner-false" ? key.StartsWith("sr5.career.mutation-owner.") && !remove
                : mode == "owner-remove-false" ? key.StartsWith("sr5.career.mutation-owner.") && remove
                : key == QualityKey && (deleteMode ? remove : !remove);
            if (target && mode == "resolution-false")
                target = JsonSerializer.Deserialize<Sr5CareerQualityCheckpoint>(disk.Memory[key])!.Phase == Sr5CareerCheckpointPhase.Applied;
            if (!target) return true;
            if (delayed && !release.IsSet)
            {
                entered.Set();
                if (!release.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException("Modeled UI did not release disk commit.");
            }
            if (mode.EndsWith("throw")) throw new IOException("Modeled disk write failure");
            return !failureMode;
        };
        try
        {
            ((IButtonController)control).SendClicked();
            Task action = page.LastAction;
            if (!reviewMode && !deleteMode)
            {
                ((IButtonController)control).SendClicked();
                Require(ReferenceEquals(action, page.LastAction), "Second confirmation started another attempt.");
            }
            if (delayed)
            {
                await Until(() => entered.IsSet);
                Require(!action.IsCompleted, "Action acknowledged before disk commit.");
                if (!deleteMode) Require(dispatches == 0, "Dispatch escaped the disk wait.");
                var input = new Entry(); bool changed = false;
                input.TextChanged += (_, _) => changed = true;
                var heartbeat = new TaskCompletionSource();
                SynchronizationContext.Current!.Post(_ => { input.Text = "responsive"; heartbeat.SetResult(); }, null);
                await heartbeat.Task;
                Require(changed, "Input blocked behind disk storage.");
                if (mode.EndsWith("depart") || mode == "depart") page.ModelDeparture();
                if (mode is "switch-owner" or "review-create-owner") owner.CurrentOwnerId = Guid.NewGuid();
                if (mode == "switch-runner") presenter.OverrideBinding = presenter.Binding with { WorkspaceId = new("other-runner") };
                if (mode == "switch-revision") presenter.OverrideBinding = presenter.Binding with { ContentRevision = 99, SavedRevision = 99 };
                SetSession();
                release.Set();
            }
            await action.WaitAsync(TimeSpan.FromSeconds(10));
            Require(!committedOnUi && disk.ApplyCount == 0, "Quality storage did not use background Commit.");
            bool stale = mode.StartsWith("switch-");
            bool shouldApply = !reviewMode && !mode.StartsWith("review-remove") && !stale
                && mode is not ("owner-false" or "checkpoint-false" or "checkpoint-throw");
            Require(dispatches == (shouldApply ? 1 : 0), "Unexpected number of confirmed dispatches.");
            Require(workspace.CommitCount == baseline + dispatches, "Quality spent twice.");
            if (mode.Contains("depart") || mode.Contains("owner") && reviewMode || stale)
                Require(navigation.Navigation.NavigationStack.Count == 1, "A retired result navigated to another page.");
            if (reviewMode && failureMode)
                Require(!control.IsEnabled, "Failed review storage re-enabled confirmation.");
            if (failureMode)
            {
                Require(!store.TryRead(out _, out var failure) && !string.IsNullOrEmpty(failure), "Uncertain cache trusted as durable.");
                var other = Sr5CareerQualityCheckpointStore.CreateDefault(authority);
                Require(!other.TryCreate(Sr5CareerQualityCheckpoint.FromDraft(draftToApply), out _, out _), "New instance bypassed storage fence.");
                Require(!other.TryDeleteReviewed(Sr5CareerQualityCheckpointCas.From(checkpoint), out _), "Uncertain delete bypassed fence.");
            }
            if (mode is "checkpoint-false" or "checkpoint-throw" or "owner-false" or "review-remove-false")
                Require(JsonSerializer.Deserialize<Sr5CareerQualityCheckpoint>(disk.Disk[QualityKey])!.Phase == Sr5CareerCheckpointPhase.Reviewed,
                    "Failed persistence erased the earlier review.");
            if (mode == "resolution-false")
                Require(JsonSerializer.Deserialize<Sr5CareerQualityCheckpoint>(disk.Disk[QualityKey])!.Phase == Sr5CareerCheckpointPhase.Applying,
                    "Failed resolution lost the Applying recovery identity.");
            if (deleteMode)
                Require(disk.Disk.ContainsKey(QualityKey) == failureMode, "Checkpoint deletion disagrees with durable disk.");
            File.WriteAllText(path + ".runner", JsonSerializer.Serialize(workspace.Snapshot));
            Console.WriteLine($"PASS {operation} {mode}: dispatches={dispatches}; commits={disk.CommitCount}; MAUI-apply={disk.ApplyCount}");
        }
        finally { release.Set(); disk.BeforeCommit = null; }
    }

    private static Button FindButton(NativePageBase page, string id)
    {
        static IEnumerable<Element> Elements(Element root)
        {
            yield return root;
            if (root is IElementController controller)
                foreach (var child in controller.LogicalChildren)
                    foreach (var item in Elements(child)) yield return item;
        }
        return Elements(page).OfType<Button>().Single(b => b.AutomationId == id);
    }

    private static async Task Until(Func<bool> ready)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (!ready()) await Task.Delay(5, timeout.Token);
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
                    Require(DateTime.UtcNow < deadline, "Modeled UI exceeded deadline.");
                    if (pump._queue.TryTake(out var item, 50)) item.Callback(item.State);
                }
                task.GetAwaiter().GetResult();
            }
            finally { SetSynchronizationContext(prior); pump._queue.Dispose(); }
        }
    }
}
