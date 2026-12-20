using System.Reflection;
using Chummer.Android.Native;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Owners;
using Chummer.Contracts.Workspaces;
using Chummer.Infrastructure.Workspaces;
using Microsoft.Maui.Controls;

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
