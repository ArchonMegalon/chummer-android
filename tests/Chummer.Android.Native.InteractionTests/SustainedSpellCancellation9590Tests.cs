using System.Reflection;
using Chummer.Android.Native;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Application.Workspaces;
using Microsoft.Extensions.DependencyInjection;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Owners;
using Chummer.Contracts.Workspaces;
using Chummer.Infrastructure.Workspaces;
using Microsoft.Maui.Controls;
using SustainedTx = Chummer.Application.Characters.CharacterSustainedSpellTransaction;

internal static partial class AfterRunAuthorityHarness
{
    // Actual page lifecycle and registered buttons on the existing managed UI pump.
    // The delayed synchronous read is a test service, not a native-device proof.
    public static async Task RunSustainedCancellation9590Async(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            foreach (bool initialAppearance in new[] { true, false })
            {
                using var core = new DelayedSustainedRead9590();
                await using var runtime = new NativeRewardRuntime(contentRoot, sustainedSpellService: core);
                await runtime.Coordinator.InitializeAsync();
                await runtime.LoadRunnerAsync();
                await runtime.Coordinator.SwitchWorkspaceAsync(runtime.Coordinator.State.OpenWorkspaces.Single(x => x.Id == runtime.Id));
                var coordinatorType = typeof(RunnerSessionCoordinator);
                var entry = coordinatorType.GetMethod("CaptureBeforeRunEntry", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(runtime.Coordinator, null) ?? throw new InvalidOperationException("Saved Before Run entry unavailable.");
                var frameType = coordinatorType.Assembly.GetType("Chummer.Android.Native.Sr5BeforeRunSustainedSpellFrame", true)!;
                var frame = Activator.CreateInstance(frameType, [entry.GetType().GetProperty("Owner")!.GetValue(entry),
                    entry.GetType().GetProperty("Runner")!.GetValue(entry), null, null, null])!;
                var page = (Sr5BeforeRunSustainedSpellsPage)Activator.CreateInstance(typeof(Sr5BeforeRunSustainedSpellsPage),
                    BindingFlags.Instance | BindingFlags.NonPublic, null, [runtime.Coordinator, frame], null)!;
                var navigation = new NavigationPage(page);
                var prepare = page.GetType().GetMethod("PrepareForAppearanceRefreshAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
                Task BeginAppearance() => (Task)prepare.Invoke(page, [CancellationToken.None])!;
                Button Button(string id) => IssuedElements(page).OfType<Button>().Single(x => x.AutomationId == id);
                string Visible() => string.Join("|", IssuedElements(page).OfType<Label>().Select(x => x.Text));
                FieldInfo Draft(string name) => page.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!;
                Draft("_force").SetValue(page, "4");
                Draft("_netHits").SetValue(page, "2");
                Task? pending = null;
                try
                {
                    if (!initialAppearance)
                    {
                        await BeginAppearance();
                        int beforeFailure = core.Reads;
                        core.FailNextRead();
                        await ui.BeginAsyncVoid(() => ((IButtonController)Button("sustained5111-reload")).SendClicked())
                            .WaitAsync(TimeSpan.FromSeconds(5));
                        Require(core.Reads == beforeFailure + 1 && core.Mutations == 0,
                            "A failed Reload started a second read or changed the runner.");
                        Require(Button("sustained5111-reload").IsEnabled
                            && !IssuedElements(page).OfType<Button>().Any(x => x.AutomationId is
                                "sustained5111-cancel-work" or "sustained5111-confirm" or "sustained5111-preview"),
                            "A failed Reload must release the wait and require an explicit read.");
                    }
                    core.BlockNextRead();
                    pending = initialAppearance ? BeginAppearance()
                        : ui.BeginAsyncVoid(() => ((IButtonController)Button("sustained5111-reload")).SendClicked());
                    await core.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                    int callsAtCancel = core.Reads;
                    var sameRunner = runtime.Coordinator.State;
                    if (!initialAppearance)
                        SetLoadoutState10819(runtime, LoadoutRevision10819(sameRunner,
                            sameRunner.ContentRevision + 1, sameRunner.SavedRevision + 1));
                    ((IButtonController)Button("sustained5111-cancel-work")).SendClicked();
                    await pending.WaitAsync(TimeSpan.FromSeconds(1));
                    Require(!core.Returned.Task.IsCompleted, "Cancellation waited for the synchronous Core read.");
                    Require(core.Reads == callsAtCancel, "Cancellation queued another Core read.");
                    Require(Visible().Contains("cancelled", StringComparison.OrdinalIgnoreCase),
                        "Same-runner cancellation lost its outcome after an ordinary revision advance.");
                    if (!initialAppearance)
                    {
                        SetLoadoutState10819(runtime, sameRunner);
                        page.GetType().GetMethod("Refresh", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, null);
                    }
                    Require(IssuedElements(page).OfType<Button>().Any(x => x.AutomationId == "sustained5111-reload")
                        && !IssuedElements(page).OfType<Button>().Any(x => x.AutomationId is "sustained5111-confirm" or "sustained5111-preview"),
                        "Cancellation retained mutation/preview permission instead of explicit reload.");
                    string cancelled = Visible();
                    Require(cancelled.Contains("cancelled", StringComparison.OrdinalIgnoreCase)
                        && Equals(Draft("_force").GetValue(page), "4") && Equals(Draft("_netHits").GetValue(page), "2"),
                        "Same-runner cancellation lost its outcome or cleared the editing draft.");
                    core.Release();
                    await core.Returned.Task.WaitAsync(TimeSpan.FromSeconds(5));
                    await Task.Yield(); await Task.Yield();
                    Require(Visible() == cancelled && core.Reads == callsAtCancel,
                        "A late read repainted the cancelled page or dispatched a reload.");
                    Require(core.Mutations == 0 && runtime.Coordinator.State.ContentRevision == 1
                        && runtime.Coordinator.State.SavedRevision == 1, "Cancellation changed saved state.");
                    await ui.BeginAsyncVoid(() => ((IButtonController)Button("sustained5111-reload")).SendClicked());
                    Require(!Visible().Contains("cancelled", StringComparison.OrdinalIgnoreCase),
                        "Explicit reload retained the stale cancellation message.");
                    Require(core.Reads > callsAtCancel && core.Mutations == 0
                        && runtime.Coordinator.State.ContentRevision == 1 && runtime.Coordinator.State.SavedRevision == 1,
                        "Explicit reload did not read or changed saved state.");
                    Console.WriteLine($"PASS sustained cancellation {(initialAppearance ? "appearance" : "reload-button")}: prompt return, no reload, no mutation, late result ignored.");
                }
                finally
                {
                    core.Release();
                    if (pending is not null)
                    {
                        await pending;
                        await core.Returned.Task.WaitAsync(TimeSpan.FromSeconds(5));
                    }
                    await Task.Yield(); await Task.Yield();
                    page.GetType().GetMethod("OnDisappearing", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, null);
                    GC.KeepAlive(navigation);
                }
            }
        });
        await RunSustainedFeedbackOwner1611Async(contentRoot);
        await RunSustainedTerminalRefresh9590Async(contentRoot);
    }

    private static async Task RunSustainedTerminalRefresh9590Async(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            foreach (bool navigateAway in new[] { false, true })
            foreach (string ancillaryRead in new[] { "success", "failure", "cancel" })
            {
                using var core = new TerminalSustainedRead9590();
                int shellLists = 0;
                await using var runtime = new NativeRewardRuntime(contentRoot, sustainedSpellService: core,
                    beforeShellWorkspaceList: () => Interlocked.Increment(ref shellLists));
                await runtime.Coordinator.InitializeAsync();
                await runtime.LoadRunnerAsync();
                await runtime.Coordinator.SwitchWorkspaceAsync(runtime.Coordinator.State.OpenWorkspaces.Single(x => x.Id == runtime.Id));
                var entry = runtime.Coordinator.CaptureBeforeRunEntry()
                    ?? throw new InvalidOperationException("SETUP: saved sustained-spell entry missing.");
                var saved = runtime.Coordinator.State;
                core.Prepare(entry);
                using var backend = new InterruptedSustainedJournal9590();
                var journal = new Sr5BeforeRunSustainedSpellJournal(backend, Sr5CareerMutationOwnerStore.CreateIsolated(), core);
                typeof(RunnerSessionCoordinator).GetField("_sustainedSpellJournal", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .SetValue(runtime.Coordinator, journal);
                Require(journal.TryStart(core.Receipt.Command, () => true, out var retained, out var error), error);

                // Model an already applied command with a newer saved document, while
                // the actual presenter still displays its original clean revision.
                // This service tests interruption/reload, not spell rule execution.
                var store = (FileWorkspaceStore)runtime.Services.GetRequiredService<IWorkspaceStore>();
                var before = store.Get(runtime.Id).Value!;
                Require(store.ReplaceWorkspaceDocumentAndCheckpoint(runtime.Id, before.ContentRevision,
                    before.Document with { State = before.Document.State with { Payload = before.Document.Content + "\n" } }).Success,
                    "SETUP: newer saved document could not be installed.");
                var committed = store.Get(runtime.Id).Value!;
                Require(committed.ContentRevision == core.Receipt.CommittedRevision
                    && runtime.Coordinator.State.ContentRevision == entry.Runner.ContentRevision,
                    "SETUP: saved terminal must precede the in-memory reload.");

                Sr5BeforeRunSustainedSpellsPage Page()
                {
                    var selected = runtime.Coordinator.CaptureBeforeRunEntry()
                        ?? throw new InvalidOperationException("The saved Before Run navigation entry was lost.");
                    return new(runtime.Coordinator, new(selected.Owner, selected.Runner));
                }
                var page = Page();
                var navigation = new NavigationPage(page);
                var type = typeof(Sr5BeforeRunSustainedSpellsPage);
                Task Appear(Sr5BeforeRunSustainedSpellsPage target) => (Task)type
                    .GetMethod("PrepareForAppearanceRefreshAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(target, [CancellationToken.None])!;
                void Disappear(Sr5BeforeRunSustainedSpellsPage target) => type
                    .GetMethod("OnDisappearing", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(target, null);
                Sr5BeforeRunSustainedSpellFrame Frame(Sr5BeforeRunSustainedSpellsPage target)
                    => (Sr5BeforeRunSustainedSpellFrame)type.GetField("_frame", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(target)!;
                using var wait = new CancellationTokenSource();
                Task<Sr5BeforeRunSustainedSpellResolution>? interrupted = null;
                Task? recoveryWait = null;
                Sr5BeforeRunSustainedSpellsPage? reopened = null;
                try
                {
                    await Appear(page);
                    Require(Frame(page).Retained?.CustodyId == retained!.CustodyId, "SETUP: pending original was not recovered.");
                    var pageLifetime = (CancellationTokenSource)type.GetField("_pageLifetime", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!;
                    backend.HoldNextWrite();
                    interrupted = runtime.Coordinator.ResolveBeforeRunSustainedSpellAsync(Frame(page),
                        navigateAway ? pageLifetime.Token : wait.Token);
                    await backend.Written.Task.WaitAsync(TimeSpan.FromSeconds(5));
                    if (navigateAway) Disappear(page);
                    else wait.Cancel();
                    backend.Release();
                    bool cancelled = false;
                    try { await interrupted.WaitAsync(TimeSpan.FromSeconds(5)); }
                    catch (OperationCanceledException) { cancelled = true; }
                    Require(cancelled && runtime.Coordinator.State.ContentRevision == saved.ContentRevision
                        && runtime.Coordinator.State.SavedRevision == saved.SavedRevision,
                        "Interrupted receipt persistence refreshed the cancelled view.");
                    Require(journal.TryInspect(entry.Owner, runtime.Id, out var hidden, out error) && hidden is null,
                        "SETUP: the ordinary journal inspection should have completed custody.");
                    int writes = backend.Writes;
                    if (!navigateAway) Disappear(page);

                    // Reopening the destination uses the same stale saved selection;
                    // it must find the terminal before reading a newer Core catalog.
                    reopened = Page();
                    navigation = new NavigationPage(reopened);
                    await Appear(reopened);
                    var recovery = Frame(reopened);
                    Require(recovery.Retained is { Resolution: not null } terminal
                        && terminal.CustodyId == retained.CustodyId && recovery.Catalog is null && core.Reads == 0,
                        "Reopening hid the durable terminal behind a newer catalog/revision mismatch.");
                    Require(IssuedElements(reopened).OfType<Button>().Select(b => b.AutomationId)
                        .SequenceEqual(new[] { "sustained5111-check-original" }),
                        "A terminal recovery must expose only the read-only original check.");

                    int lookups = core.Lookups;
                    foreach (var blocked in new[]
                    {
                        LoadoutRevision10819(saved, saved.ContentRevision + 1, saved.SavedRevision),
                        LoadoutRevision10819(saved, saved.ContentRevision + 1, saved.SavedRevision + 1),
                        saved with { WorkspaceId = new CharacterWorkspaceId("other-sustained-runner") }
                    })
                    {
                        SetLoadoutState10819(runtime, blocked);
                        var result = await runtime.Coordinator.ResolveBeforeRunSustainedSpellAsync(recovery);
                        Require(!result.Resolved && ReferenceEquals(runtime.Coordinator.State, blocked) && core.Lookups == lookups,
                            "Terminal recovery discarded unsaved work or crossed an exact revision/selection fence.");
                    }
                    SetLoadoutState10819(runtime, saved);
                    // Visiting another runner and returning advances the selection generation.
                    // Even an identical saved state must not reactivate the previous button.
                    var stale = await runtime.Coordinator.ResolveBeforeRunSustainedSpellAsync(recovery);
                    Require(!stale.Resolved && core.Lookups == lookups,
                        "An obsolete selection checked the original after a workspace switch.");
                    Disappear(reopened);
                    reopened = Page();
                    navigation = new NavigationPage(reopened);
                    await Appear(reopened);
                    recovery = Frame(reopened);
                    Require(recovery.Retained?.CustodyId == retained.CustodyId && core.Reads == 0,
                        "Reopening after a selection change lost the original terminal.");
                    var detached = await runtime.Coordinator.ResolveBeforeRunSustainedSpellAsync(recovery, pageCurrent: () => false);
                    using var cancelledRead = new CancellationTokenSource();
                    cancelledRead.Cancel();
                    var cancelledRecovery = await runtime.Coordinator.ResolveBeforeRunSustainedSpellAsync(recovery, cancelledRead.Token);
                    Require(!detached.Resolved && !cancelledRecovery.Resolved && core.Lookups == lookups,
                        "Detached or cancelled recovery looked up/refreshed a terminal.");
                    foreach (var foreignOwner in new[]
                    {
                        entry.Owner with { Owner = ContactsOwnerB },
                        entry.Owner with { AuthorityInstanceId = Guid.NewGuid().ToString("N") },
                        entry.Owner with { TransitionRevision = entry.Owner.TransitionRevision + 1 }
                    })
                        Require(journal.TryInspect(foreignOwner, runtime.Id, out var foreign, out error,
                            refreshRevision: saved.ContentRevision) && foreign is null,
                            "A different owner/authority/transition adopted the terminal refresh.");

                    core.LookupOutcome = CharacterSustainedSpellOutcome.NotFound;
                    var missing = await runtime.Coordinator.ResolveBeforeRunSustainedSpellAsync(recovery);
                    Require(core.Lookups == lookups + 1,
                        $"Expected one terminal lookup, got {core.Lookups - lookups}. Current {runtime.Coordinator.IsBeforeRunSustainedSpellCurrent(recovery)}.");
                    Require(!missing.Resolved && ReferenceEquals(runtime.Coordinator.State, saved)
                        && journal.TryInspect(entry.Owner, runtime.Id, out var stillRetained, out error,
                            refreshRevision: saved.ContentRevision) && stillRetained?.CustodyId == retained.CustodyId
                        && backend.Writes == writes && core.Mutations == 0,
                        "Missing independent evidence refreshed, rewrote or discarded the retained terminal.");
                    core.LookupOutcome = CharacterSustainedSpellOutcome.Recorded;
                    lookups = core.Lookups;

                    var check = IssuedElements(reopened).OfType<Button>().Single(b => b.AutomationId == "sustained5111-check-original");
                    Require(check.IsEnabled && runtime.Coordinator.IsBeforeRunSustainedSpellCurrent(recovery)
                        && ReferenceEquals(reopened.Navigation.NavigationStack.LastOrDefault(), reopened),
                        "Reopened terminal check is not active.");
                    int beforeRecovery = shellLists;
                    void RequireSavedOutcome()
                    {
                        var outcome = IssuedElements(reopened).OfType<Label>()
                            .Single(label => label.AutomationId == "sustained5111-outcome");
                        Require(outcome.IsVisible && outcome.Text == "Spell saved.",
                            "The resolved success must remain visible while refreshing and after an ancillary read fails or is cancelled.");
                    }
                    void RequireReadOnlyRecovery(int reads)
                    {
                        Require(runtime.Coordinator.State.ContentRevision == committed.ContentRevision
                            && runtime.Coordinator.State.SavedRevision == committed.SavedRevision,
                            "Ancillary refresh lost the successfully recovered saved revision.");
                        Require(core.Reads == reads && core.Lookups == lookups + 1
                            && backend.Writes == writes && core.Mutations == 0 && shellLists == beforeRecovery + 1,
                            "Ancillary refresh repeated a read, original lookup, roster reload or mutation.");
                        Require(!IssuedElements(reopened).OfType<Button>().Any(button => button.AutomationId is
                            "sustained5111-confirm" or "sustained5111-check-original" or "sustained5111-cancel-original"),
                            "Resolved recovery exposed confirmation or original resubmission.");
                        RequireSameRewardDocument(committed, store.Get(runtime.Id).Value!);
                    }
                    if (ancillaryRead == "success")
                    {
                        await ui.BeginAsyncVoid(() => ((IButtonController)check).SendClicked()).WaitAsync(TimeSpan.FromSeconds(10));
                        Require(shellLists == beforeRecovery + 1,
                            "Recovering a saved sustained spell registration must synchronize the roster exactly once.");
                        Require(runtime.Coordinator.State.ContentRevision == committed.ContentRevision
                            && runtime.Coordinator.State.SavedRevision == committed.SavedRevision
                            && Frame(reopened) is { Retained: null, Blocker: null, Catalog: not null }
                            && core.Lookups == lookups + 1 && core.Reads == 1,
                            $"Terminal refresh revision {runtime.Coordinator.State.ContentRevision}/{committed.ContentRevision}, "
                            + $"saved {runtime.Coordinator.State.SavedRevision}/{committed.SavedRevision}, retained {Frame(reopened).Retained != null}, "
                            + $"blocked {Frame(reopened).Blocker != null}, catalog {Frame(reopened).Catalog != null}, "
                            + $"additional lookups {core.Lookups - lookups}, reads {core.Reads}.");
                    }
                    else
                    {
                        core.BlockNextRead();
                        recoveryWait = ui.BeginAsyncVoid(() => ((IButtonController)check).SendClicked());
                        await core.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                        Require(!recoveryWait.IsCompleted && !core.Returned.Task.IsCompleted,
                            "SETUP: the ancillary catalog read must still be blocked after resolved success.");
                        RequireSavedOutcome();
                        RequireReadOnlyRecovery(1);
                        if (ancillaryRead == "cancel")
                        {
                            var cancel = IssuedElements(reopened).OfType<Button>()
                                .Single(button => button.AutomationId == "sustained5111-cancel-work");
                            Require(cancel.IsEnabled, "Resolved ancillary work must allow Cancel waiting.");
                            ((IButtonController)cancel).SendClicked();
                            await recoveryWait.WaitAsync(TimeSpan.FromSeconds(1));
                            Require(!core.Returned.Task.IsCompleted,
                                "Cancel waiting joined the blocked ancillary read.");
                            RequireSavedOutcome();
                            RequireReadOnlyRecovery(1);
                        }
                        core.Release();
                        await core.Returned.Task.WaitAsync(TimeSpan.FromSeconds(5));
                        await recoveryWait.WaitAsync(TimeSpan.FromSeconds(5));
                        await Task.Yield(); await Task.Yield();
                        RequireSavedOutcome();
                        RequireReadOnlyRecovery(1);
                        Require(Frame(reopened) is { Catalog: null, Blocker: not null }
                            && !IssuedElements(reopened).OfType<Button>().Any(button => button.AutomationId is
                                "sustained5111-cancel-work" or "sustained5111-preview"),
                            "An unsuccessful ancillary read must release the wait and require an explicit reload.");
                        await ui.BeginAsyncVoid(() => ((IButtonController)check).SendClicked())
                            .WaitAsync(TimeSpan.FromSeconds(5));
                        RequireSavedOutcome();
                        RequireReadOnlyRecovery(1);
                        var reload = IssuedElements(reopened).OfType<Button>()
                            .Single(button => button.AutomationId == "sustained5111-reload");
                        Require(reload.IsEnabled, "An ancillary read failure must leave explicit Reload available.");
                        await ui.BeginAsyncVoid(() => ((IButtonController)reload).SendClicked())
                            .WaitAsync(TimeSpan.FromSeconds(5));
                        RequireReadOnlyRecovery(2);
                        Require(Frame(reopened) is { Retained: null, Blocker: null, Catalog: not null },
                            "Explicit Reload did not recover the catalog after the ancillary failure.");
                    }
                    Require(backend.Writes == writes && core.Mutations == 0,
                        "Recovery rewrote the journal or sent another confirmation/cancellation.");
                    RequireSameRewardDocument(committed, store.Get(runtime.Id).Value!);
                    Require(journal.TryInspect(entry.Owner, runtime.Id, out var historical, out error,
                        refreshRevision: committed.ContentRevision) && historical is null,
                        "The refreshed runner recovered a historical terminal again.");
                    Console.WriteLine($"PASS sustained terminal interruption navigation={navigateAway}, ancillary={ancillaryRead}: exact read-only recovery, saved revision reload, no replay, dirty/selection/token fences.");
                }
                finally
                {
                    backend.Release();
                    core.Release();
                    if (recoveryWait is not null) await recoveryWait.WaitAsync(TimeSpan.FromSeconds(5));
                    if (core.Entered.Task.IsCompleted) await core.Returned.Task.WaitAsync(TimeSpan.FromSeconds(5));
                    if (interrupted is not null)
                        try { await interrupted.WaitAsync(TimeSpan.FromSeconds(5)); } catch (OperationCanceledException) { }
                    Disappear(page);
                    if (reopened is not null) Disappear(reopened);
                    GC.KeepAlive(navigation);
                }
            }
        });
    }

    private sealed class InterruptedSustainedJournal9590 : ISr5CareerCommandJournalBackend, IDisposable
    {
        private readonly ManualResetEventSlim _release = new(true);
        private string _payload = "";
        private bool _hold;
        public int Writes;
        public TaskCompletionSource Written { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public string Read() => _payload;
        public void HoldNextWrite() { _hold = true; _release.Reset(); }
        public void Release() => _release.Set();
        public void Write(string payload)
        {
            _payload = payload;
            Writes++;
            if (!_hold) return;
            _hold = false;
            Written.TrySetResult();
            if (!_release.Wait(TimeSpan.FromSeconds(15))) throw new TimeoutException("Terminal journal write was not joined.");
        }
        public void Dispose() => _release.Dispose();
    }

    private sealed class TerminalSustainedRead9590 : ICharacterSustainedSpellService, IDisposable
    {
        private readonly ManualResetEventSlim _release = new(true);
        private int _blockNextRead;
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Returned { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public void BlockNextRead() { _release.Reset(); Interlocked.Exchange(ref _blockNextRead, 1); }
        public void Release() => _release.Set();
        public CharacterSustainedSpellReceipt Receipt = null!;
        public CharacterSustainedSpellOutcome LookupOutcome = CharacterSustainedSpellOutcome.Recorded;
        public int Reads, Lookups, Mutations;
        public void Prepare(CareerSocialEntry entry)
        {
            string digest = new('a', 64);
            var preparation = new CharacterSustainedSpellPreparationBinding(entry.Owner.Owner.NormalizedValue,
                entry.Owner.Owner.IsLocalSingleUser, entry.Runner.WorkspaceId, entry.Runner.ContentRevision,
                entry.Runner.SavedRevision, digest, digest, digest);
            var binding = new CharacterSustainedSpellBinding(preparation, digest, Guid.NewGuid().ToString("N"),
                Guid.NewGuid().ToString("N"), entry.Owner.AuthorityInstanceId, entry.Owner.TransitionRevision);
            var spell = Guid.NewGuid();
            var review = new CharacterSustainedSpellPreparationReview(preparation, new(spell, 4, 2),
                new("Spell", spell, 0), "Terminal fixture spell", 0, -2, "before", "after");
            var command = new CharacterSustainedSpellCommand(Guid.NewGuid(), binding, review, true);
            Receipt = new(command, SustainedTx.CommandDigest(command), preparation.ContentRevision + 1, digest, "");
            Receipt = Receipt with { ReceiptDigest = SustainedTx.ReceiptDigest(Receipt) };
        }
        public CharacterSustainedSpellResult Read(OwnerContextStamp owner, CharacterWorkspaceId workspace)
        {
            Interlocked.Increment(ref Reads);
            if (Interlocked.Exchange(ref _blockNextRead, 0) != 0)
            {
                try
                {
                    Entered.TrySetResult();
                    if (!_release.Wait(TimeSpan.FromSeconds(15)))
                        throw new TimeoutException("The ancillary sustained-spell read was not joined.");
                    throw new System.IO.IOException("Simulated ancillary sustained-spell catalog failure after saved success.");
                }
                finally { Returned.TrySetResult(); }
            }
            var binding = Receipt.Command.Binding;
            binding = binding with { Preparation = binding.Preparation with
                { ContentRevision = Receipt.CommittedRevision, SavedRevision = Receipt.CommittedRevision } };
            return new(CharacterSustainedSpellOutcome.Available, Catalog: new(binding, new([], [], 1, -2)));
        }
        public CharacterSustainedSpellResult Lookup(OwnerContextStamp owner, CharacterSustainedSpellLookup original)
        {
            Interlocked.Increment(ref Lookups);
            Require(SustainedTx.MatchesOwner(owner.Owner, Receipt.Command.Binding.Preparation)
                && original == SustainedTx.Original(Receipt.Command), "Recovery changed the original lookup.");
            return LookupOutcome == CharacterSustainedSpellOutcome.Recorded
                ? new(LookupOutcome, Receipt: Receipt) : new(LookupOutcome);
        }
        public CharacterSustainedSpellResult Preview(OwnerContextStamp owner, CharacterSustainedSpellBinding binding,
            Guid id, CharacterSustainedSpellPreparationRequest request) => throw new InvalidOperationException("Unexpected preview.");
        public CharacterSustainedSpellResult Confirm(OwnerContextStamp owner, CharacterSustainedSpellCommand command,
            string digest, CancellationToken token = default) { Mutations++; throw new InvalidOperationException("Unexpected confirmation."); }
        public CharacterSustainedSpellResult Cancel(OwnerContextStamp owner, CharacterSustainedSpellCommand command,
            string digest, CancellationToken token = default) { Mutations++; throw new InvalidOperationException("Unexpected cancellation."); }
        public void Dispose() => _release.Dispose();
    }

    private static async Task RunSustainedFeedbackOwner1611Async(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            foreach (string change in new[] { "runner", "owner", "activation" })
            foreach (bool cancelWait in new[] { false, true })
            {
                var owners = new ControlledLinkedOwner();
                owners.Set(OwnerScope.LocalSingleUser);
                using var core = new DelayedSustainedRead9590();
                await using var runtime = new NativeRewardRuntime(contentRoot,
                    linkedOwners: owners, sustainedSpellService: core);
                await runtime.Coordinator.InitializeAsync();
                await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
                await runtime.LoadRunnerAsync();
                await runtime.Coordinator.SwitchWorkspaceAsync(runtime.Coordinator.State.OpenWorkspaces.Single(x => x.Id == runtime.Id));
                var entry = runtime.Coordinator.CaptureBeforeRunEntry()
                    ?? throw new InvalidOperationException("SETUP: original saved Before Run entry missing.");
                var frame = new Sr5BeforeRunSustainedSpellFrame(entry.Owner, entry.Runner);
                var page = new Sr5BeforeRunSustainedSpellsPage(runtime.Coordinator, frame);
                var navigation = new NavigationPage(page);
                var type = page.GetType();
                FieldInfo Field(string name) => type.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!;
                void Refresh() => type.GetMethod("Refresh", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, null);
                string Visible() => string.Join("|", IssuedElements(page).OfType<Label>().Select(x => x.Text));
                Button Button(string id) => IssuedElements(page).OfType<Button>().Single(x => x.AutomationId == id);
                const string prior = "Runner A / owner A: previous sustained-spell feedback 1611.";
                Guid selected = Guid.Parse("16110000-0000-4000-8000-000000000001");
                void DraftRetained()
                {
                    Require(Equals(Field("_selectedSpell").GetValue(page), selected)
                        && Equals(Field("_force").GetValue(page), "4")
                        && Equals(Field("_netHits").GetValue(page), "2")
                        && Equals(Field("_quickeningKarma").GetValue(page), "3"),
                        "Feedback/lifetime handling discarded the original runner's draft.");
                }
                Task? pending = null;
                try
                {
                    await (Task)type.GetMethod("PrepareForAppearanceRefreshAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
                        .Invoke(page, [CancellationToken.None])!;
                    Field("_message").SetValue(page, prior);
                    Field("_selectedSpell").SetValue(page, selected);
                    Field("_force").SetValue(page, "4");
                    Field("_netHits").SetValue(page, "2");
                    Field("_quickeningKarma").SetValue(page, "3");
                    Refresh();
                    Require(Visible().Contains(prior), "SETUP: distinguishable original feedback was not visible.");
                    DraftRetained();

                    // Use the suite's existing revision projection helper; owner,
                    // workspace and real activation remain the original selection.
                    var saved = runtime.Coordinator.State;
                    SetLoadoutState10819(runtime, LoadoutRevision10819(saved, saved.ContentRevision + 1, saved.SavedRevision + 1));
                    Require(runtime.Coordinator.IsBeforeRunSustainedSpellCurrent(frame, requireRevision: false)
                        && !runtime.Coordinator.IsBeforeRunSustainedSpellCurrent(frame),
                        "SETUP: expected an ordinary same-selection saved revision advance.");
                    Refresh();
                    Require(Visible().Contains(prior), "A same-runner revision advance discarded the original outcome.");
                    DraftRetained();
                    Require(!IssuedElements(page).OfType<Button>().Any(), "An old revision exposed review/dispatch actions.");
                    SetLoadoutState10819(runtime, saved);
                    Refresh();

                    core.BlockNextRead();
                    pending = ui.BeginAsyncVoid(() => ((IButtonController)Button("sustained5111-reload")).SendClicked());
                    await core.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                    // Reload clears feedback deliberately; install a distinct original
                    // outcome while its read is held, before the actual owner switch.
                    Field("_message").SetValue(page, prior);
                    Refresh();
                    Require(Visible().Contains(prior), "Same-runner pending work concealed its feedback.");
                    var cancel = Button("sustained5111-cancel-work");
                    object beforeFrame = Field("_frame").GetValue(page)!;
                    var store = new FileWorkspaceStore(runtime.StateDirectory);
                    Require(entry.Owner.Owner == OwnerScope.LocalSingleUser && entry.Runner.WorkspaceId == runtime.Id,
                        "The original saved runner must belong to this isolated local profile.");
                    var before = store.Get(entry.Runner.WorkspaceId).Value
                        ?? throw new InvalidOperationException("The saved local runner was missing before the switch.");
                    if (change == "owner") owners.Set(ContactsOwnerB);
                    else
                    {
                        if (change == "runner") await runtime.LoadRunnerAsync();
                        await runtime.Coordinator.SwitchWorkspaceAsync(runtime.Coordinator.State.OpenWorkspaces.Single(x => x.Id == runtime.Id));
                    }
                    Require(!runtime.Coordinator.IsBeforeRunSustainedSpellCurrent(
                        (Sr5BeforeRunSustainedSpellFrame)beforeFrame, requireRevision: false),
                        "SETUP: the real owner/runner/activation switch did not invalidate the original page.");
                    Refresh();
                    Require(!Visible().Contains(prior), "The selected sustained-spells page exposed the previous runner/account's feedback.");
                    if (cancelWait)
                    {
                        ((IButtonController)cancel).SendClicked();
                        await pending.WaitAsync(TimeSpan.FromSeconds(1));
                        Require(!core.Returned.Task.IsCompleted, "A detached cancellation waited for Core.");
                    }
                    core.Release();
                    await core.Returned.Task.WaitAsync(TimeSpan.FromSeconds(5));
                    await pending.WaitAsync(TimeSpan.FromSeconds(5));
                    await Task.Yield(); await Task.Yield();
                    Require(Equals(Field("_message").GetValue(page), prior)
                        && ReferenceEquals(beforeFrame, Field("_frame").GetValue(page)),
                        "Detached cancellation or late completion assigned an outcome to the original page.");
                    Refresh();
                    Require(!Visible().Contains(prior) && !IssuedElements(page).OfType<Button>().Any(),
                        "A stale page repainted private feedback or exposed actions after completion.");
                    DraftRetained();
                    var after = store.Get(entry.Runner.WorkspaceId).Value
                        ?? throw new InvalidOperationException("The original local runner was missing after the switch.");
                    Require(core.Mutations == 0 && before.Document.Content == after.Document.Content
                        && before.ContentRevision == after.ContentRevision && before.SavedRevision == after.SavedRevision,
                        "Switch/cancellation/late read changed the original saved runner.");
                    Console.WriteLine($"PASS sustained feedback {change}; cancel={cancelWait}: real switch, concealed prior feedback, no late assignment, retained draft, original unchanged.");
                }
                finally
                {
                    core.Release();
                    if (pending is not null) await pending.WaitAsync(TimeSpan.FromSeconds(5));
                    type.GetMethod("OnDisappearing", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, null);
                    GC.KeepAlive(navigation);
                }
            }
        });
    }

    private sealed class DelayedSustainedRead9590 : ICharacterSustainedSpellService, IDisposable
    {
        private readonly ManualResetEventSlim _release = new(true);
        private bool _block;
        private int _failNextRead;
        public void FailNextRead() => Interlocked.Exchange(ref _failNextRead, 1);
        public int Reads;
        public int Mutations;
        public TaskCompletionSource Entered { get; private set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Returned { get; private set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public void BlockNextRead() { _block = true; _release.Reset(); }
        public void Release() => _release.Set();
        public CharacterSustainedSpellResult Read(OwnerContextStamp owner, CharacterWorkspaceId workspace)
        {
            Interlocked.Increment(ref Reads);
            if (Interlocked.Exchange(ref _failNextRead, 0) != 0)
                throw new InvalidOperationException("Simulated spell read failure.");
            if (_block)
            {
                _block = false; Entered.TrySetResult();
                if (!_release.Wait(TimeSpan.FromSeconds(15))) throw new TimeoutException("Test read was not joined.");
                Returned.TrySetResult();
            }
            return new(CharacterSustainedSpellOutcome.Unavailable);
        }
        public CharacterSustainedSpellResult Preview(OwnerContextStamp owner, CharacterSustainedSpellBinding displayed,
            Guid operationId, CharacterSustainedSpellPreparationRequest request) => throw new InvalidOperationException("Unexpected preview.");
        public CharacterSustainedSpellResult Lookup(OwnerContextStamp owner, CharacterSustainedSpellLookup original)
            => throw new InvalidOperationException("Unexpected lookup.");
        public CharacterSustainedSpellResult Confirm(OwnerContextStamp owner, CharacterSustainedSpellCommand command,
            string digest, CancellationToken token = default) { Mutations++; throw new InvalidOperationException("Unexpected confirmation."); }
        public CharacterSustainedSpellResult Cancel(OwnerContextStamp owner, CharacterSustainedSpellCommand command,
            string digest, CancellationToken token = default) { Mutations++; throw new InvalidOperationException("Unexpected cancellation publication."); }
        public void Dispose() => _release.Dispose();
    }
}
