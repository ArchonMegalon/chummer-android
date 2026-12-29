using System.Globalization;
using System.Reflection;
using System.Text.Json;
using Chummer.Android.Native;
using Chummer.Android.Platform;
using Chummer.Android.Sr5AfterRunReward.Tests;
using Chummer.Application.Characters;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Owners;
using Chummer.Contracts.Workspaces;
using Chummer.Infrastructure.Workspaces;
using Chummer.Presentation.Overview;
using Chummer.Presentation.Shell;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Internals;
using Microsoft.Maui.Storage;

internal static partial class AfterRunAuthorityHarness
{
    public static async Task RunNativeActionDepartureAsync()
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            foreach (bool cancel in new[] { false, true })
            {
                using var fixture = new PageFixture();
                var page = new ActionDeparturePage(fixture.Coordinator);
                var early = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var late = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var expected = new InvalidOperationException("Earlier appearance failed");
                page.Track(early.Task);
                Task drain = page.JoinPageWorkAsync();
                page.Track(late.Task);
                if (cancel) early.SetCanceled();
                else early.SetException(expected);
                await Task.Yield();
                bool waitedForBoth = !drain.IsCompleted;
                late.SetResult();
                try
                {
                    await drain.WaitAsync(TimeSpan.FromSeconds(10));
                    throw new InvalidOperationException("Page drain discarded its first failure.");
                }
                catch (Exception error) when (cancel ? error is OperationCanceledException : ReferenceEquals(error, expected))
                {
                    Require(waitedForBoth, "A failed page callback skipped a later queued callback.");
                }
                await page.JoinPageWorkAsync();
                Console.WriteLine($"PASS page work drain after {(cancel ? "cancellation" : "failure")}");
            }
            foreach (string entry in new[] { "normal", "conditional-true", "conditional-false" })
            foreach (string lifecycle in new[] { "current", "departed", "returned" })
            foreach (bool fails in new[] { false, true })
            {
                using var fixture = new PageFixture();
                var page = new ActionDeparturePage(fixture.Coordinator);
                var window = new Window(new NavigationPage(page));
                using var alerts = new IssuedPageAlerts(page, window);
                var navigation = new ActionDepartureNavigation();
                ((NavigationProxy)page.Navigation).Inner = navigation;
                page.AdmitTestAppearance();
                var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                int completions = 0;
                Task pending = page.ExecuteAsync(entry, async () =>
                {
                    await release.Task;
                    completions++;
                    if (fails) throw new InvalidOperationException("Late account response fixture");
                    fixture.State = fixture.State with
                    {
                        ActiveDialog = new("dialog.new_character", "Select Build Method", null, [], [])
                    };
                });
                Require(!pending.IsCompleted, "SETUP: action did not suspend at the controlled response.");
                await page.ExecuteAsync(entry, () => throw new InvalidOperationException("Overlapping action ran"));
                if (lifecycle != "current") page.Depart();
                if (lifecycle == "returned") page.AdmitTestAppearance();
                release.SetResult();
                await pending.WaitAsync(TimeSpan.FromSeconds(10));
                bool current = lifecycle == "current";
                Require(completions == 1, "Departure abandoned or replayed the admitted action.");
                Require(alerts.Messages.Count == (current && fails ? 1 : 0),
                    $"{entry}/{lifecycle}: error alert escaped its original appearance.");
                Require(navigation.ModalPushes == (current && !fails ? 1 : 0),
                    $"{entry}/{lifecycle}: active dialog escaped its original appearance.");
                Require(page.Renders == (current && !fails && entry != "conditional-false" ? 1 : 0),
                    $"{entry}/{lifecycle}: stale or conditional action rendered the wrong page.");
                Require(!IssuedPageField<NativePageActionGate>(page, "_actionGate").IsClaimed,
                    "Completed action retained the page action gate.");
                page.Depart();
                Console.WriteLine($"PASS native action completion {entry}/{lifecycle}/{(fails ? "error" : "dialog")}");
            }
        });
    }

    // Real NativePageBase action/lifecycle paths on the managed MAUI assembly.
    // Appearance fields establish the initial fixture without initializing unrelated
    // services. OnDisappearing itself is real. This is not Android handler evidence.
    private sealed class ActionDeparturePage(RunnerSessionCoordinator coordinator) : NativePageBase(coordinator)
    {
        public int Renders;
        public void Track(Task work) => TrackPageWork(work);
        protected override void Refresh() => Renders++;
        public void AdmitTestAppearance()
        {
            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var generation = typeof(NativePageBase).GetField("_appearanceGeneration", flags)!;
            generation.SetValue(this, (long)generation.GetValue(this)! + 1);
            typeof(NativePageBase).GetField("_subscribed", flags)!.SetValue(this, 1);
        }
        public void Depart() => base.OnDisappearing();
        public Task ExecuteAsync(string entry, Func<Task> action)
            => entry == "normal" ? RunAsync(action) : RunWithConditionalRefreshAsync(async () =>
            {
                await action();
                return entry == "conditional-true";
            });
    }

    // Observe modal admission only; no native modal rendering is claimed.
    private sealed class ActionDepartureNavigation : INavigation
    {
        public int ModalPushes;
        public IReadOnlyList<Page> NavigationStack => [];
        public IReadOnlyList<Page> ModalStack => [];
        public Task PushModalAsync(Page page) { ModalPushes++; return Task.CompletedTask; }
        public Task PushModalAsync(Page page, bool animated) => PushModalAsync(page);
        public void InsertPageBefore(Page page, Page before) => throw new NotSupportedException();
        public Task<Page> PopAsync() => throw new NotSupportedException();
        public Task<Page> PopAsync(bool animated) => throw new NotSupportedException();
        public Task<Page> PopModalAsync() => throw new NotSupportedException();
        public Task<Page> PopModalAsync(bool animated) => throw new NotSupportedException();
        public Task PopToRootAsync() => throw new NotSupportedException();
        public Task PopToRootAsync(bool animated) => throw new NotSupportedException();
        public Task PushAsync(Page page) => throw new NotSupportedException();
        public Task PushAsync(Page page, bool animated) => throw new NotSupportedException();
        public void RemovePage(Page page) => throw new NotSupportedException();
    }

    public static Task RunNativeDialogBusyCaseAsync()
    {
        using var fixture = new PageFixture();
        DesktopDialogState dialog = new("dialog.new_character", "Select Build Method", null, [],
            [new DesktopDialogAction("create_character", "OK"), new DesktopDialogAction("cancel", "Cancel")]);
        var page = new NativeDialogPage(fixture.Coordinator, dialog);
        MethodInfo setBusy = typeof(NativeDialogPage).GetMethod("SetInteractionBusy",
            BindingFlags.Instance | BindingFlags.NonPublic)!;
        MethodInfo render = typeof(NativeDialogPage).GetMethod("Render",
            BindingFlags.Instance | BindingFlags.NonPublic)!;

        Check(false);
        setBusy.Invoke(page, [true]);
        Check(true);
        // Replacement controls must retain the in-flight action's visible state.
        render.Invoke(page, [dialog]);
        Check(true);
        setBusy.Invoke(page, [false]);
        Check(false);
        Console.WriteLine("PASS actual native dialog busy container, children, actions and rerender");
        return Task.CompletedTask;

        void Check(bool busy)
        {
            var body = (VerticalStackLayout)((ScrollView)page.Content!).Content;
            var container = body.Children.OfType<Grid>()
                .Single(item => item.AutomationId == "dialog-busy");
            var indicator = container.Children.OfType<ActivityIndicator>().Single();
            var label = container.Children.OfType<Label>().Single();
            Require(container.ColumnDefinitions.Count == 2
                    && container.ColumnDefinitions[0].Width.IsAuto
                    && container.ColumnDefinitions[1].Width.IsStar
                    && Grid.GetColumn(indicator) == 0 && Grid.GetColumn(label) == 1,
                "Busy text must receive the remaining phone width beside its indicator.");
            Require(container.IsVisible == busy && indicator.IsVisible == busy
                    && indicator.IsRunning == busy && label.IsVisible == busy,
                "Busy feedback must have a visible parent and running children only during the action.");
            var actions = body.Children.OfType<Grid>()
                .SelectMany(item => item.Children.OfType<Button>()).ToArray();
            Require(actions.Select(button => button.AutomationId).SequenceEqual(
                    new[] { "dialog-action-create-character", "dialog-action-cancel" }),
                "Native dialog must render both expected actions independently of the busy grid.");
            Require(actions.All(button => button.IsEnabled == !busy)
                    && page.ToolbarItems.Single().IsEnabled == !busy,
                "Native dialog actions and Close must follow the busy interaction state.");
        }
    }

    // Managed MAUI controls and real click/lifecycle callbacks over the saved
    // Core reward/proposal/quote path. This does not claim Android handler proof.
    public static async Task RunManualProposalProgressAsync(bool contactsOnly = false)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            var setPreferences = typeof(Preferences).GetMethod("SetDefault",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)!;
            var priorPreferences = Preferences.Default;
            setPreferences.Invoke(null, [new RuntimePreferences()]);
            try
            {
                foreach (string outcome in contactsOnly
                    ? new[] { "contacts", "contacts-owner", "contacts-revision", "contacts-runner", "contacts-departed", "contacts-covered" }
                    : new[] { "refused", "rejected", "revision-changed", "canceled-read", "departed-publish", "unknown", "success" })
                {
                    var id = new CharacterWorkspaceId(Guid.NewGuid().ToString("N"));
                    using var saved = new RealAfterRunRewardFixture(workspaceId: id);
                    var preview = saved.Service.Preview(new(id, Guid.NewGuid(), Guid.NewGuid(), 8, 12500,
                        new DateTime(2078, 9, 6, 18, 30, 0), "Progress fixture run"));
                    var reward = saved.Service.Commit(preview.Preview!.Command with { ExplicitlyConfirmed = true });
                    Require(reward.Receipt is not null, "SETUP: recorded reward missing.");
                    var owners = new ControlledLinkedOwner();
                    var owner = owners.Capture();
                    var snapshots = new AndroidAfterRunWorkspaceSnapshotSource(saved.Store, owners);
                    Require(snapshots.TryRead(id, out var snapshot, out var blocker), blocker);
                    var originalRunner = saved.Store.Get(id).Value!;
                    var backend = new ManualProposalBackend();
                    var source = new Sr5AfterRunManualProposalSource(snapshots, backend);
                    var catalog = new PendingProposalCatalog(source);
                    var initial = Program.NewCreationOverview(id, snapshot.ContentRevision, snapshot.SavedRevision);
                    var state = initial with
                    {
                        DisplayOwnerContext = owner,
                        Session = initial.Session with { OwnerContext = owner },
                        Profile = initial.Profile! with { Created = true },
                        Rules = new CharacterRulesSection("SR5", "", "", 0, 0, 0, 0, [])
                    };
                    var client = ResourcesDisclosureDependencyProxy.Create<IResourcesDisclosureClient>((method, _) =>
                        method == "CaptureOwnerContext" ? owner
                            : throw new InvalidOperationException("Unexpected manual progress client call: " + method));
                    using var coordinator = new RunnerSessionCoordinator(
                        StrictPageProxy.Create<ICharacterOverviewPresenter>(() => state), client,
                        null!, null!, null!, null!, null!, StrictPageProxy.Create<IShellPresenter>(
                            () => ShellState.Empty with { OwnerContext = owner, ActiveWorkspaceId = id }),
                        null!, null!, null!, null!, null!, StrictPageProxy.Create<IAndroidAccountLinkService>(), null!, null!,
                        afterRunProposalCatalog: catalog,
                        afterRunSettlementService: new CharacterAfterRunSettlementService(
                            new WorkspaceCharacterAfterRunSettlementWorkspace(saved.Store, source, owners)));
                    var page = new Sr5AfterRunManualProposalPage(coordinator, id, snapshot.ContentRevision);
                    var navigation = new ProposalProgressNavigation(page);
                    ((NavigationProxy)page.Navigation).Inner = navigation;
                    using var lifetime = new CancellationTokenSource();
                    typeof(Sr5AfterRunManualProposalPage).GetField("_lifetime", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(page, lifetime);
                    await InvokePageActionAsync(page, "LoadRewardsAsync");
                    T Control<T>(string name) where T : Element => IssuedElements(page).OfType<T>().Single(x => x.AutomationId == name);
                    Control<Picker>("sr5-after-run-entry-receipt").SelectedIndex = 0;
                    Control<CheckBox>("sr5-after-run-entry-completed").IsChecked = true;
                    foreach (string name in new[] { "current-heat", "heat-delta", "street-cred-delta", "notoriety-delta", "public-awareness-delta" })
                        Control<Entry>("sr5-after-run-entry-" + name).Text = "0";
                    foreach (string name in new[] { "maximum-heat", "maximum-reputation", "maximum-connection", "maximum-loyalty", "contact-karma-rate" })
                        Control<Entry>("sr5-after-run-entry-" + name).Text = name is "maximum-heat" or "maximum-reputation" ? "100" : "6";
                    foreach (string name in new[] { "allow-reward-contacts", "allow-purchased-contacts", "calculate-awareness" })
                        Control<Picker>("sr5-after-run-entry-" + name).SelectedIndex = 0;
                    Control<Entry>("sr5-after-run-entry-gm-name").Text = "GM fixture";
                    Control<Entry>("sr5-after-run-entry-owner-name").Text = "Owner fixture";
                    var next = Control<Button>("sr5-after-run-entry-next");
                    CharacterAfterRunContactProposal[]? keptContacts = null;
                    Button? retainedRemove = null;
                    if (contactsOnly)
                    {
                        CheckContactRemoval();
                        if (outcome != "contacts")
                        {
                            if (outcome == "contacts-owner")
                            {
                                var otherOwner = new ControlledLinkedOwner().Capture();
                                state = state with { DisplayOwnerContext = otherOwner, Session = state.Session with { OwnerContext = otherOwner } };
                            }
                            if (outcome is "contacts-revision" or "contacts-runner")
                            {
                                var changed = Program.NewCreationOverview(outcome == "contacts-runner"
                                    ? new CharacterWorkspaceId(Guid.NewGuid().ToString("N")) : id,
                                    snapshot.ContentRevision + 1, snapshot.SavedRevision + 1);
                                state = state with { OpenWorkspaces = changed.OpenWorkspaces, Session = changed.Session with { OwnerContext = owner } };
                            }
                            if (outcome == "contacts-departed") Depart();
                            if (outcome == "contacts-covered") navigation.Cover(new ContentPage());
                            ((IButtonController)retainedRemove!).SendClicked();
                            CheckKeptContacts();
                            Require(catalog.PublishCalls == 0 && backend.Payload.Length == 0, "A stale contact control published a proposal.");
                            Console.WriteLine("PASS actual draft contact removal " + outcome);
                            continue;
                        }
                        ((IButtonController)Control<Button>("sr5-after-run-entry-previous")).SendClicked();
                    }
                    Control<CheckBox>("sr5-after-run-entry-gm-approved").IsChecked = true;
                    Control<CheckBox>("sr5-after-run-entry-owner-approved").IsChecked = true;
                    for (int step = 0; step < 3; step++) ((IButtonController)next).SendClicked();
                    var publish = Control<Button>("sr5-after-run-entry-publish");
                    var indicator = Control<ActivityIndicator>("sr5-after-run-entry-proposal-working");
                    var progress = Control<Label>("sr5-after-run-entry-proposal-progress");
                    var status = Control<Label>("sr5-after-run-entry-status");
                    string title = Control<Entry>("sr5-after-run-entry-title").Text;
                    Require(publish.IsEnabled && publish.IsVisible, "SETUP: manual proposal is not ready.");
                    CheckProgress(null);
                    using var read = new PendingProposalDependency();
                    using var write = new PendingProposalDependency();
                    using var load = new PendingProposalDependency();
                    catalog.BeforeRead = read.Wait;
                    catalog.BeforePublish = write.Wait;
                    catalog.BeforeLoad = load.Wait;
                    catalog.RefuseRead = outcome == "refused";
                    catalog.Reject = outcome == "rejected";
                    catalog.Unknown = outcome is "unknown" or "contacts";
                    var click = ui.BeginAsyncVoid(() => ((IButtonController)publish).SendClicked());
                    try
                    {
                        // This assertion runs before any dependency is released.
                        CheckProgress("Preparing run consequence review…");
                        await read.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                        if (contactsOnly) CheckBlockedRemoval();
                        Require(!click.IsCompleted && !Control<Label>("sr5-after-run-entry-loading").IsVisible,
                            "Proposal work was mislabeled as loading saved rewards or completed early.");
                        if (outcome == "revision-changed")
                        {
                            var changed = Program.NewCreationOverview(id, snapshot.ContentRevision + 1, snapshot.SavedRevision + 1);
                            state = state with { OpenWorkspaces = changed.OpenWorkspaces, Session = changed.Session with { OwnerContext = owner } };
                        }
                        if (outcome == "canceled-read") { Depart(); CheckProgress(null); }
                        read.Release.Set();
                        if (outcome is "rejected" or "departed-publish" or "unknown" or "success" or "contacts")
                        {
                            await write.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                            if (contactsOnly) CheckBlockedRemoval();
                            CheckProgress("Saving run proposal…");
                            ((IButtonController)publish).SendClicked();
                            Require(catalog.PublishCalls == 1, "A second tap redispatched the proposal.");
                            if (outcome == "departed-publish") { Depart(); CheckProgress(null); }
                            write.Release.Set();
                            if (outcome == "success")
                            {
                                await load.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                                CheckProgress("Loading run consequence review…");
                            }
                        }
                    }
                    finally
                    {
                        read.Release.Set(); write.Release.Set(); load.Release.Set();
                        await click.WaitAsync(TimeSpan.FromSeconds(10));
                    }
                    CheckProgress(null);
                    Require(Control<Entry>("sr5-after-run-entry-title").Text == title
                        && Control<CheckBox>("sr5-after-run-entry-owner-approved").IsChecked
                        && saved.Store.Get(id).Value!.ContentRevision == snapshot.ContentRevision
                        && !IssuedPageField<NativePageActionGate>(page, "_actionGate").IsClaimed,
                        "Completion changed input, mutated the runner or retained the page gate.");
                    RequireSameRewardDocument(originalRunner, saved.Store.Get(id).Value!);
                    if (outcome is "refused" or "revision-changed" or "canceled-read")
                        Require(catalog.PublishCalls == 0 && backend.Payload.Length == 0 && navigation.Pops == 0,
                            "Refused or canceled read published or navigated.");
                    if (outcome == "refused") Require(publish.IsEnabled && status.Text == "Controlled saved-read refusal.", "Read refusal did not restore the editable action and outcome.");
                    if (outcome == "rejected") Require(publish.IsEnabled && publish.Text == Sr5CareerFlowStrings.Text("Review run consequences")
                        && status.Text == "Controlled proposal rejection." && backend.Payload.Length == 0 && navigation.Pops == 0,
                        "Known no-write rejection did not restore editable input and the idle review action.");
                    if (outcome == "success") Require(navigation.Pops == 1 && navigation.NavigationStack.Last() is Sr5AfterRunSettlementWizardPage, "Successful publication did not open its review.");
                    if (outcome == "departed-publish") Require(backend.Payload.Length > 0 && navigation.Pops == 0
                        && publish.Text == Sr5CareerFlowStrings.Text("Check original saved proposal"),
                        "Departure accepted a late review or erased the admitted publication.");
                    if (outcome is "unknown" or "contacts")
                    {
                        var original = catalog.Submitted!;
                        if (contactsOnly)
                        {
                            var previous = Control<Button>("sr5-after-run-entry-previous");
                            ((IButtonController)previous).SendClicked();
                            ((IButtonController)previous).SendClicked();
                            var sections = (VerticalStackLayout[])typeof(Sr5AfterRunManualProposalPage)
                                .GetField("_steps", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!;
                            Require(sections[1].IsVisible && !sections[1].IsEnabled
                                && Control<CheckBox>("sr5-after-run-entry-owner-approved").IsChecked,
                                "The frozen proposal did not retain its contact step and approval.");
                            CheckBlockedRemoval();
                            Require(original.ContactProposals.SequenceEqual(keptContacts!), "The frozen proposal did not retain the chosen contact identities and values.");
                        }
                        Require(publish.IsEnabled && publish.Text == Sr5CareerFlowStrings.Text("Check original saved proposal"), "Uncertain publication did not expose read-only recovery.");
                        Require(source.Publish(original).Published, "SETUP: original proposal was not saved.");
                        string persisted = backend.Payload;
                        using var observe = new PendingProposalDependency();
                        catalog.BeforeRead = null;
                        catalog.BeforeObserve = observe.Wait;
                        var recovery = ui.BeginAsyncVoid(() => ((IButtonController)publish).SendClicked());
                        try
                        {
                            CheckProgress("Checking original saved proposal…");
                            await observe.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                            Require(!recovery.IsCompleted && ReferenceEquals(catalog.Submitted, original)
                                && catalog.PublishCalls == 1 && backend.Payload == persisted,
                                "Recovery replaced or republished the original proposal.");
                        }
                        finally { observe.Release.Set(); await recovery.WaitAsync(TimeSpan.FromSeconds(10)); }
                        CheckProgress(null);
                        Require(catalog.ObserveCalls == 1 && catalog.PublishCalls == 1 && backend.Payload == persisted && navigation.Pops == 1,
                            $"Original proposal recovery did not settle: observe={catalog.ObserveCalls}, publish={catalog.PublishCalls}, sameBytes={backend.Payload == persisted}, pops={navigation.Pops}, status={status.Text}");
                    }
                    Console.WriteLine("PASS actual manual proposal progress/cleanup " + outcome);

                    void Depart() => typeof(Sr5AfterRunManualProposalPage).GetMethod("OnDisappearing", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, null);
                    List<CharacterAfterRunContactProposal> Contacts() => (List<CharacterAfterRunContactProposal>)typeof(Sr5AfterRunManualProposalPage)
                        .GetField("_contacts", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!;
                    Button Remove(CharacterAfterRunContactProposal contact) => Control<Button>("sr5-after-run-entry-contact-remove-" + contact.ContactId.ToString("N"));
                    void CheckKeptContacts()
                    {
                        Require(Contacts().SequenceEqual(keptContacts!)
                            && Contacts().Zip(keptContacts!).All(pair => ReferenceEquals(pair.First, pair.Second)),
                            "Contact removal changed another draft contact's identity, order or values.");
                        RequireSameRewardDocument(originalRunner, saved.Store.Get(id).Value!);
                    }
                    void CheckBlockedRemoval()
                    {
                        Require(!retainedRemove!.IsEnabled, "Busy or frozen contact removal remained enabled.");
                        ((IButtonController)retainedRemove).SendClicked();
                        CheckKeptContacts();
                    }
                    void CheckContactRemoval()
                    {
                        Control<Picker>("sr5-after-run-entry-allow-reward-contacts").SelectedIndex = 1;
                        ((IButtonController)next).SendClicked();
                        for (int index = 0; index < 3; index++)
                        {
                            Control<Entry>("sr5-after-run-entry-contact-name").Text = "Alex";
                            Control<Entry>("sr5-after-run-entry-contact-role").Text = "Role " + index;
                            Control<Entry>("sr5-after-run-entry-contact-location").Text = "Location " + index;
                            Control<Entry>("sr5-after-run-entry-contact-connection").Text = (index * 2 + 1).ToString();
                            Control<Entry>("sr5-after-run-entry-contact-loyalty").Text = (index * 2 + 2).ToString();
                            Control<Picker>("sr5-after-run-entry-contact-kind").SelectedIndex = 0;
                            var add = Control<Button>("sr5-after-run-entry-contact-add");
                            Require(add.IsEnabled, "SETUP: contact add is disabled.");
                            ((IButtonController)add).SendClicked();
                        }
                        var before = Contacts().ToArray();
                        keptContacts = [before[0], before[2]];
                        var staleFirst = Remove(before[0]);
                        var middle = Remove(before[1]);
                        Require(SemanticProperties.GetDescription(middle) == Sr5CareerFlowStrings.Format("Remove contact {0}: {1}", 2, "Alex")
                            && SemanticProperties.GetDescription(middle) != SemanticProperties.GetDescription(staleFirst),
                            "Duplicate contact names need distinct accessible removal labels.");
                        Control<CheckBox>("sr5-after-run-entry-gm-approved").IsChecked = true;
                        Control<CheckBox>("sr5-after-run-entry-owner-approved").IsChecked = true;
                        ((IButtonController)middle).SendClicked();
                        CheckKeptContacts();
                        Require(!Control<CheckBox>("sr5-after-run-entry-gm-approved").IsChecked
                            && !Control<CheckBox>("sr5-after-run-entry-owner-approved").IsChecked
                            && catalog.PublishCalls == 0 && backend.Payload.Length == 0,
                            "Draft contact removal retained old approval or published a proposal.");
                        ((IButtonController)middle).SendClicked();
                        ((IButtonController)staleFirst).SendClicked();
                        CheckKeptContacts();
                        retainedRemove = Remove(before[2]);
                        typeof(Sr5AfterRunManualProposalPage).GetMethod("RenderContacts", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, null);
                        ((IButtonController)retainedRemove).SendClicked();
                        CheckKeptContacts();
                        retainedRemove = Remove(before[2]);
                        ((IButtonController)Control<Button>("sr5-after-run-entry-previous")).SendClicked();
                        ((IButtonController)retainedRemove).SendClicked();
                        CheckKeptContacts();
                        ((IButtonController)next).SendClicked();
                        Require(Remove(before[0]).IsEnabled && Remove(before[2]).IsEnabled, "Returning to contacts lost the editable draft.");
                    }
                    void CheckProgress(string? text)
                    {
                        bool working = text is not null;
                        Require(indicator.IsVisible == working && indicator.IsRunning == working && progress.IsVisible == working
                            && progress.Text == (working ? Sr5CareerFlowStrings.Text(text!) : string.Empty)
                            && (publish.Text == Sr5CareerFlowStrings.Text("Review run consequences")
                                || publish.Text == Sr5CareerFlowStrings.Text("Check original saved proposal"))
                            && (!working || !publish.IsEnabled && !next.IsEnabled),
                            outcome + ": proposal progress did not match the current operation.");
                    }
                }
            }
            finally { setPreferences.Invoke(null, [priorPreferences]); }
        });
    }

    private sealed class PendingProposalDependency : IDisposable
    {
        public readonly TaskCompletionSource Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly ManualResetEventSlim Release = new();
        public void Wait() { Entered.TrySetResult(); if (!Release.Wait(TimeSpan.FromSeconds(20))) throw new TimeoutException("Pending proposal fixture was not released."); }
        public void Dispose() => Release.Dispose();
    }

    private sealed class PendingProposalCatalog(Sr5AfterRunManualProposalSource source) : IManualEntryCatalog, ISr5AfterRunGuidedIntakeSource
    {
        public Action? BeforeRead, BeforePublish, BeforeObserve, BeforeLoad;
        public bool RefuseRead, Reject, Unknown;
        public int PublishCalls, ObserveCalls;
        public Sr5AfterRunManualProposalSubmission? Submitted;
        public bool TryReadIntake(CharacterWorkspaceId id, out Sr5AfterRunWorkspaceSnapshot snapshot, out string blocker)
        {
            BeforeRead?.Invoke();
            if (RefuseRead) { snapshot = null!; blocker = "Controlled saved-read refusal."; return false; }
            return source.TryReadIntake(id, out snapshot, out blocker);
        }
        public Sr5AfterRunManualProposalPublishResult Publish(Sr5AfterRunManualProposalSubmission submission)
        {
            PublishCalls++; Submitted = submission; BeforePublish?.Invoke();
            if (Reject) return new(false, false, null, "Controlled proposal rejection.");
            return Unknown ? new(false, false, null, "Controlled uncertain publication.") { OutcomeUnknown = true } : source.Publish(submission);
        }
        public Sr5AfterRunManualProposalPublishResult ObservePublished(Sr5AfterRunManualProposalSubmission submission)
        { ObserveCalls++; Submitted = submission; BeforeObserve?.Invoke(); return source.ObservePublished(submission); }
        public Sr5AfterRunProposalCatalogResult Load(CharacterWorkspaceId id)
        { BeforeLoad?.Invoke(); return source.Load(id); }
    }

    private sealed class ProposalProgressNavigation(Page page) : INavigation
    {
        private readonly List<Page> _stack = [new ContentPage(), page];
        public int Pops;
        public void Cover(Page other) => _stack.Add(other);
        public IReadOnlyList<Page> NavigationStack => _stack;
        public IReadOnlyList<Page> ModalStack => [];
        public void InsertPageBefore(Page inserted, Page before) => _stack.Insert(_stack.IndexOf(before), inserted);
        public void RemovePage(Page removed) => _stack.Remove(removed);
        public Task<Page> PopAsync()
        {
            Pops++; _stack.Remove(page);
            typeof(Sr5AfterRunManualProposalPage).GetMethod("OnDisappearing", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, null);
            return Task.FromResult(page);
        }
        public Task<Page> PopAsync(bool animated) => PopAsync();
        public Task PushAsync(Page pushed) => throw new NotSupportedException();
        public Task PushAsync(Page pushed, bool animated) => throw new NotSupportedException();
        public Task PushModalAsync(Page pushed) => throw new NotSupportedException();
        public Task PushModalAsync(Page pushed, bool animated) => throw new NotSupportedException();
        public Task<Page> PopModalAsync() => throw new NotSupportedException();
        public Task<Page> PopModalAsync(bool animated) => throw new NotSupportedException();
        public Task PopToRootAsync() => throw new NotSupportedException();
        public Task PopToRootAsync(bool animated) => throw new NotSupportedException();
    }

    public static async Task RunSettlementApplyFeedbackAsync()
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            using var fixture = new PageFixture(staleCatalog: false);
            var received = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var response = new TaskCompletionSource<CharacterAfterRunSettlementResult?>(TaskCreationOptions.RunContinuationsAsynchronously);
            int dispatches = 0;
            var presenter = new FakePresenter(Binding(41))
            {
                SettleAsyncHandler = _ =>
                {
                    dispatches++;
                    received.TrySetResult();
                    return response.Task;
                }
            };
            var review = new Sr5AfterRunSettlementReviewPage(
                fixture.Coordinator, fixture.EditorState, Draft(fixture.EditorState), fixture.Checkpoint,
                new Sr5AfterRunSettlementCoordinator(presenter, fixture.Dependencies.Owner),
                fixture.Store, fixture.Dependencies.CheckpointAuthority);
            var body = (VerticalStackLayout)((ScrollView)review.Content!).Content;
            var apply = PageButton(review, "sr5-after-run-confirm");
            var saving = body.Children.OfType<ActivityIndicator>().Single(x => x.AutomationId == "sr5-after-run-saving");
            var status = body.Children.OfType<Label>().Single(x => x.AutomationId == "sr5-after-run-review-status");
            string readyText = apply.Text;
            string initialStatus = status.Text;
            Require(apply.IsEnabled && !saving.IsVisible && !saving.IsRunning, "The review must start idle.");
            var click = ui.BeginAsyncVoid(() => ((IButtonController)apply).SendClicked());
            try
            {
                await received.Task.WaitAsync(TimeSpan.FromSeconds(10));
                Require(!click.IsCompleted && !apply.IsEnabled && saving.IsVisible && saving.IsRunning
                    && apply.Text == Sr5CareerFlowStrings.Text("Saving run settlement…"),
                    "A pending settlement must show visible progress and prevent another confirmation.");
            }
            finally
            {
                response.TrySetResult(null);
                await click;
            }
            Require(dispatches == 1 && !saving.IsVisible && !saving.IsRunning && apply.Text == readyText
                && !apply.IsEnabled && !string.IsNullOrWhiteSpace(status.Text) && status.Text != initialStatus,
                "An uncertain result must stop progress, show the outcome and keep confirmation disabled.");
        });
    }

    public static async Task RunSettlementRecoveryFeedbackAsync()
    {
        foreach (string culture in new[] { "en-GB", "de-AT", "es-MX" })
        {
            string localized = Sr5CareerFlowStrings.Text("Checking whether settlement was saved…",
                System.Globalization.CultureInfo.GetCultureInfo(culture));
            Require(!string.IsNullOrWhiteSpace(localized)
                && (culture == "en-GB" || localized != "Checking whether settlement was saved…"),
                $"Missing recovery-progress localization for {culture}.");
        }
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            foreach (string change in new[] { "current", "owner", "runner", "selection-returned", "departed", "returned", "covered", "disposed", "checkpoint" })
            {
                using var fixture = new PageFixture(staleCatalog: false);
                var owner = new ResultCheckOwner();
                var presenter = new ResultCheckPresenter(
                    () => new RunnerSessionSr5AfterRunSettlementPresenter(fixture.Coordinator).Binding,
                    fixture.Checkpoint.Draft);
                var authority = new Sr5AfterRunSettlementLiveCheckpointAuthority(owner, fixture.EditorState,
                    () => presenter.Binding);
                var store = new Sr5AfterRunSettlementCheckpointStore(fixture.Backend, authority,
                    new Sr5CareerMutationOwnerStore(fixture.OwnerBackend));
                Require(store.TryBeginApply(Sr5AfterRunSettlementCheckpointCas.From(fixture.Checkpoint),
                    out _, out string blocker), blocker);
                var page = new Sr5AfterRunSettlementWizardPage(fixture.Coordinator, fixture.EditorState,
                    new(new(presenter, owner), store, authority, owner));
                var navigation = new ResultCheckNavigation(page);
                ((NavigationProxy)page.Navigation).Inner = navigation;
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
                void Admit()
                {
                    var generation = typeof(NativePageBase).GetField("_appearanceGeneration", flags)!;
                    generation.SetValue(page, (long)generation.GetValue(page)! + 1);
                    typeof(NativePageBase).GetField("_subscribed", flags)!.SetValue(page, 1);
                }
                void Depart() => typeof(Sr5AfterRunSettlementWizardPage).GetMethod("OnDisappearing", flags)!.Invoke(page, null);
                void Refresh() => typeof(Sr5AfterRunSettlementWizardPage).GetMethod("Refresh", flags)!.Invoke(page, null);
                void SetSavedRevision()
                {
                    var saved = fixture.State.ActiveWorkspace! with { ContentRevision = 42, SavedRevision = 42 };
                    fixture.State = fixture.State with { OpenWorkspaces = [saved], Session = new(WorkspaceId, [saved], [WorkspaceId]) };
                }
                Admit();
                Refresh();
                var resolve = PageButton(page, "sr5-after-run-resolve");
                var controls = ((VerticalStackLayout)((ScrollView)page.Content!).Content).Children;
                var checking = controls.OfType<ActivityIndicator>().Single(x => x.AutomationId == "sr5-after-run-recovery-checking");
                var status = controls.OfType<Label>().Single(x => x.AutomationId == "sr5-after-run-recovery-status");
                string readyText = resolve.Text;
                string applying = fixture.Backend.Payload;
                string custody = fixture.OwnerBackend.Payload;
                var received = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var response = new TaskCompletionSource<CharacterAfterRunSettlementResult?>(TaskCreationOptions.RunContinuationsAsynchronously);
                presenter.Lookup = _ => { received.TrySetResult(); return response.Task; };
                try
                {
                    Require(readyText == Sr5CareerFlowStrings.Text("Check whether settlement was saved")
                        && resolve.IsEnabled && !checking.IsVisible && !checking.IsRunning, "Recovery did not start idle.");
                    Task pending = ui.BeginAsyncVoid(() => ((IButtonController)resolve).SendClicked());
                    try
                    {
                        await received.Task.WaitAsync(TimeSpan.FromSeconds(10));
                        Require(!pending.IsCompleted && !resolve.IsEnabled && checking.IsVisible && checking.IsRunning
                            && resolve.Text == Sr5CareerFlowStrings.Text("Checking whether settlement was saved…")
                            && !PageButton(page, "sr5-after-run-open-rewards").IsEnabled
                            && !PageButton(page, "sr5-after-run-resume").IsEnabled,
                            "Pending recovery did not show progress and block competing actions.");
                        ((IButtonController)resolve).SendClicked();
                        ((IButtonController)PageButton(page, "sr5-after-run-open-rewards")).SendClicked();
                        Require(presenter.Lookups == 1 && presenter.Dispatches == 0, "Overlapping recovery dispatched work.");
                        if (change != "current") SetSavedRevision();
                        switch (change)
                        {
                            case "owner": owner.CurrentOwnerId = Guid.NewGuid(); break;
                            case "runner": fixture.State = fixture.State with { WorkspaceId = new(Guid.NewGuid().ToString("D")) }; break;
                            case "selection-returned":
                                var original = fixture.State;
                                fixture.State = fixture.State with { WorkspaceId = new(Guid.NewGuid().ToString("D")) };
                                fixture.Coordinator.CaptureAfterRunRewardBinding(OwnerId);
                                fixture.State = original;
                                break;
                            case "departed": Depart(); break;
                            case "returned": Depart(); Admit(); break;
                            case "covered": navigation.Stack.Add(new ContentPage()); break;
                            case "disposed": fixture.Coordinator.Dispose(); break;
                            case "checkpoint":
                                // Simulate a changed journal and a refresh while the
                                // original lookup lease is pending. Never adopt its CAS.
                                var checkpoint = ResultCheckCheckpoint(page);
                                fixture.Backend.Payload = JsonSerializer.Serialize(checkpoint with { Version = checkpoint.Version + 1 });
                                applying = fixture.Backend.Payload;
                                typeof(Sr5AfterRunSettlementWizardPage).GetMethod("LoadCheckpoint", flags)!.Invoke(page, null);
                                break;
                        }
                    }
                    finally
                    {
                        response.TrySetResult(change == "current" ? null
                            : SuccessResult(fixture.Checkpoint.Draft, Receipt(fixture.Checkpoint.Draft),
                                fixture.Checkpoint.Draft.ToCommand(), replayed: true));
                        await pending.WaitAsync(TimeSpan.FromSeconds(10));
                    }
                    Require(!checking.IsVisible && !checking.IsRunning && resolve.Text == readyText
                        && presenter.Lookups == 1 && presenter.Dispatches == 0 && fixture.ServiceCalls == 0,
                        $"Recovery {change} retained progress or dispatched a write.");
                    Require(fixture.Backend.Payload == applying && fixture.OwnerBackend.Payload == custody
                        && !navigation.NavigationStack.OfType<Sr5AfterRunSettlementReceiptPage>().Any(),
                        $"Unavailable or stale {change} lookup changed custody or displayed a receipt.");
                    Console.WriteLine($"PASS settlement chooser recovery feedback and original-command custody: {change}");
                    if (change != "current") continue;

                    Require(resolve.IsEnabled && !string.IsNullOrWhiteSpace(status.Text), "Unavailable recovery stranded the original result check.");
                    presenter.Lookup = _ => throw new IOException("Offline recovery fixture");
                    await ui.BeginAsyncVoid(() => ((IButtonController)resolve).SendClicked()).WaitAsync(TimeSpan.FromSeconds(10));
                    Require(resolve.IsEnabled && !checking.IsRunning && fixture.Backend.Payload == applying
                        && fixture.OwnerBackend.Payload == custody, "Offline recovery lost the original checkpoint or progress state.");
                    presenter.Lookup = command =>
                    {
                        SetSavedRevision();
                        return Task.FromResult<CharacterAfterRunSettlementResult?>(
                            SuccessResult(fixture.Checkpoint.Draft, Receipt(fixture.Checkpoint.Draft), command, replayed: true));
                    };
                    await ui.BeginAsyncVoid(() => ((IButtonController)resolve).SendClicked()).WaitAsync(TimeSpan.FromSeconds(10));
                    Require(store.TryReadOwnedRecordedReceipt(out var recorded, out blocker), blocker);
                    Require(recorded.Draft.Plan.TransactionId == fixture.Checkpoint.Draft.Plan.TransactionId
                        && navigation.NavigationStack.Last() is Sr5AfterRunSettlementReceiptPage receiptPage
                        && Sr5AfterRunSettlementCheckpointCas.From(ResultCheckCheckpoint(receiptPage))
                            == Sr5AfterRunSettlementCheckpointCas.From(recorded)
                        && presenter.Lookups == 3 && presenter.Dispatches == 0 && fixture.ServiceCalls == 0
                        && !checking.IsVisible && !checking.IsRunning,
                        "Recovery did not display only the verified original receipt without resubmitting settlement.");
                }
                finally { Depart(); }
            }
        });
    }

    private static async Task SettlementReviewKeepsOriginalSelectionAsync()
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            foreach (string change in new[] { "current", "entry", "stage", "approval", "read", "write", "resume" })
            {
                using var fixture = new PageFixture(staleCatalog: false);
                int switches = 0;
                void SwitchAwayAndBack()
                {
                    switches++;
                    var original = fixture.State;
                    fixture.State = original with { WorkspaceId = new("another-runner") };
                    _ = fixture.Coordinator.CaptureAfterRunRewardBinding(OwnerId);
                    fixture.State = original;
                    _ = fixture.Coordinator.CaptureAfterRunRewardBinding(OwnerId);
                }

                Sr5AfterRunSettlementWizardPage Open() => new(fixture.Coordinator, fixture.EditorState, fixture.Dependencies);

                async Task<NativePageBase?> ClickAsync(NativePageBase source, string action, Action? before = null)
                {
                    var navigation = new SettlementEntryNavigation(source);
                    ((NavigationProxy)source.Navigation).Inner = navigation;
                    AdmitSettlementEntryAppearance(source);
                    var button = IssuedElements(source).OfType<Button>().Single(item =>
                        item.AutomationId?.StartsWith("sr5-after-run-" + action, StringComparison.Ordinal) == true);
                    Require(button.IsVisible && button.IsEnabled, "SETUP: review action unavailable " + action);
                    before?.Invoke();
                    await ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked())
                        .WaitAsync(TimeSpan.FromSeconds(10));
                    Require(fixture.ServiceCalls == 0 && navigation.Pushes <= 1,
                        "A review step dispatched settlement or opened multiple pages.");
                    if (navigation.Pushes == 1) return (NativePageBase)navigation.Stack.Last();
                    DepartSettlementEntry(source);
                    return null;
                }

                string owner = fixture.OwnerBackend.Payload;
                if (change == "resume")
                {
                    string retained = fixture.Backend.Payload;
                    Require(await ClickAsync(fixture.Page, "resume", SwitchAwayAndBack) is null
                        && fixture.Backend.Payload == retained && fixture.OwnerBackend.Payload == owner,
                        "Stale Resume opened or changed the retained review.");
                    Require(await ClickAsync(Open(), "resume") is Sr5AfterRunSettlementReviewPage
                        && fixture.Backend.Payload == retained && fixture.OwnerBackend.Payload == owner,
                        "Fresh Resume could not recover the original review unchanged.");
                    continue;
                }

                fixture.Backend.Payload = string.Empty;
                NativePageBase? page = await ClickAsync(Open(), "open-rewards", change == "entry" ? SwitchAwayAndBack : null);
                for (int step = 1; step <= 5 && page is not null; step++)
                {
                    Require(page is Sr5AfterRunSettlementStagePage, "SETUP: skipped an After Run stage.");
                    if (step == 5 && change == "read") fixture.Backend.BeforeRead = SwitchAwayAndBack;
                    if (step == 5 && change == "write") fixture.Backend.BeforeWrite = SwitchAwayAndBack;
                    bool switchNow = step == 2 && change == "stage" || step == 5 && change == "approval";
                    page = await ClickAsync(page, "acknowledge-", switchNow ? SwitchAwayAndBack : null);
                }
                fixture.Backend.BeforeRead = fixture.Backend.BeforeWrite = null;
                Require(switches == (change == "current" ? 0 : 1), "Did not exercise selection change at " + change);
                Require(change == "current" ? page is Sr5AfterRunSettlementReviewPage : page is null,
                    "Unexpected review navigation after " + change);
                Require(fixture.OwnerBackend.Payload == owner, "Review acquired mutation ownership.");
                if (change is "current" or "write")
                {
                    Require(fixture.Store.TryReadOwnedRecovery(out var saved, out _)
                        && saved.Phase == Sr5CareerCheckpointPhase.Reviewed,
                        "The stored review could not be recovered after " + change);
                    if (change == "write")
                        Require(await ClickAsync(Open(), "resume") is Sr5AfterRunSettlementReviewPage,
                            "Changing runners during write prevented later explicit recovery.");
                }
                else
                    Require(fixture.Backend.Payload.Length == 0, "A stale review was persisted after " + change);
            }
        });
    }

    public static async Task RunNativePageCasesAsync()
    {
        await SettlementReviewKeepsOriginalSelectionAsync();
        await NativeSettlementEntriesKeepOriginalAppearanceAsync();
        await RunSavedSettlementExpensesAsync();
        await RunManualProposalProgressAsync();
        await RunSettlementApplyFeedbackAsync();
        await RunSettlementRecoveryFeedbackAsync();
        await DiscardDialogKeepsOrDeletesOnlyTheReviewedJournalAsync();
        await DepartedDiscardDialogCannotDeleteReviewAsync();
        await ChangedRunnerDialogCannotDeleteReviewAsync();
        await ReplacedCheckpointDialogCannotDeleteNewReviewAsync();
        await ApplyingCheckpointDialogCannotDeleteRecoveryAsync();
        await NativeEntryFactorySelectsOnlyAllowedPagesAsync();
        await NativeExplicitGovernedEntryRequiresIntentAndPreservesRecoveryAsync();
        await ManualEntryAndPublicationRejectInactiveRunnerAsync();
        await ManualPublicationUsesRealSourceAndPreservesCanceledInputAsync();
        await ManualPublicationDoesNotAcceptResultAfterDisposalAsync();
        await NativeEntryFactoryRejectsChangedOrCanceledObservationAsync();
        await NativeEntryFactoryPreservesPendingRewardBesideSettlementAsync();
        await NativeEntryShowsJustSavedSettlementReceiptAsync();
        await SettlementReceiptFollowsOriginalSelectionAsync();
        await NativeEntryFactoryKeepsApplyingSettlementPriorityAsync();
        Console.WriteLine("PASS native After Run page/dialog/entry and saved expense cases");
    }

    private static async Task NativeSettlementEntriesKeepOriginalAppearanceAsync()
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            var setPreferences = typeof(Preferences).GetMethod("SetDefault",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)!;
            var priorPreferences = Preferences.Default;
            try
            {
                foreach (string route in new[] { "build", "table", "career", "governed" })
                foreach (string phase in new[] { "catalog", "recovery" })
                foreach (string change in new[] { "current", "departed", "returned", "covered", "modal", "owner", "runner", "selection-returned" })
                {
                    setPreferences.Invoke(null, [new RuntimePreferences()]);
                    await NativeSettlementEntryCaseAsync(ui, route, phase, change);
                }
                foreach (string route in new[] { "build", "table", "career", "governed" })
                foreach (string change in new[] { "fault", "canceled", "push-fault", "stale-row", "dirty" })
                {
                    setPreferences.Invoke(null, [new RuntimePreferences()]);
                    await NativeSettlementEntryCaseAsync(ui, route, "catalog", change);
                }
                foreach (string route in new[] { "build", "table", "career", "governed" })
                foreach (bool lateFault in new[] { false, true })
                {
                    setPreferences.Invoke(null, [new RuntimePreferences()]);
                    await NativeSettlementEntryReentersWhileOldCatalogBlockedAsync(ui, route, lateFault);
                }
                foreach (string route in new[] { "build", "table", "career", "governed" })
                {
                    foreach (string phase in new[] { "catalog", "recovery" })
                    {
                        foreach (string change in new[] { "lifetime-canceled", "refreshed", "revision" })
                        {
                            setPreferences.Invoke(null, [new RuntimePreferences()]);
                            await NativeSettlementEntryCaseAsync(ui, route, phase, change);
                        }
                        foreach (string change in new[] { "departed", "returned", "covered", "modal", "owner", "runner", "revision", "refreshed" })
                        {
                            setPreferences.Invoke(null, [new RuntimePreferences()]);
                            await NativeSettlementEntryCaseAsync(ui, route, phase, change, lateFault: true);
                        }
                    }
                    foreach (string change in new[] { "cancel-before-read", "depart-before-read" })
                    {
                        setPreferences.Invoke(null, [new RuntimePreferences()]);
                        await NativeSettlementEntryCaseAsync(ui, route, "catalog", change);
                    }
                }
                CultureInfo priorCulture = CultureInfo.CurrentUICulture;
                try
                {
                    foreach (string language in new[] { "en", "de" })
                    foreach (string route in new[] { "build", "table", "career", "governed" })
                    {
                        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
                        setPreferences.Invoke(null, [new RuntimePreferences()]);
                        await NativeSettlementEntryCaseAsync(ui, route, "recovery", "current");
                    }
                }
                finally { CultureInfo.CurrentUICulture = priorCulture; }
            }
            finally { setPreferences.Invoke(null, [priorPreferences]); }
        });
    }

    // Exercise the real NavigationRow async-void callback with controlled read
    // dependencies. Appearance admission avoids unrelated startup services;
    // departure uses the actual page lifecycle. This is managed MAUI evidence.
    private static async Task NativeSettlementEntryCaseAsync(
        IssuedPageUiContext ui, string route, string phase, string change, bool lateFault = false)
    {
        var owners = new ControlledLinkedOwner();
        using var fixture = new PageFixture(receiptOwner: owners);
        using var release = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int serviceCalls = 0;
        bool failRead = change == "fault" || lateFault;
        void PauseRead()
        {
            entered.TrySetResult();
            if (!release.Wait(TimeSpan.FromSeconds(10)))
                throw new TimeoutException("Settlement entry test did not release its read.");
            if (failRead) throw new IOException("Controlled settlement read failure.");
            if (change == "canceled") throw new OperationCanceledException();
        }
        var catalog = new SettlementEntryCatalog(phase == "catalog" ? PauseRead : () => { });
        if (phase == "recovery") fixture.RewardBackend.OnRead = PauseRead;
        using var coordinator = new RunnerSessionCoordinator(
            StrictPageProxy.Create<ICharacterOverviewPresenter>(() => fixture.State),
            ResourcesDisclosureDependencyProxy.Create<IResourcesDisclosureClient>((method, _) =>
                method == "CaptureOwnerContext" ? owners.Capture()
                    : throw new InvalidOperationException("Unexpected entry client call: " + method)),
            null!, null!, null!, null!, null!,
            StrictPageProxy.Create<IShellPresenter>(() => ShellState.Empty with
                { OwnerContext = fixture.State.DisplayOwnerContext, ActiveWorkspaceId = fixture.State.WorkspaceId }),
            null!, null!, null!, null!, null!,
            StrictPageProxy.Create<IAndroidAccountLinkService>(), null!, null!,
            afterRunSettlementService: StrictPageProxy.Create<ICharacterAfterRunSettlementService>(unexpected: () => serviceCalls++),
            afterRunProposalCatalog: catalog,
            afterRunRewardService: StrictPageProxy.Create<ICharacterAfterRunRewardService>(unexpected: () => serviceCalls++),
            afterRunRewardCheckpoints: fixture.RewardStore,
            damageJournalOwnerAccessor: owners);
        NativePageBase page = route switch
        {
            "build" => new BuildPage(coordinator),
            "table" => new PhoneTablePage(coordinator),
            _ => new Sr5CareerWizardPage(coordinator)
        };
        var window = new Window(new NavigationPage(page));
        using var alerts = new IssuedPageAlerts(page, window);
        var navigation = new SettlementEntryNavigation(page) { FailPush = change == "push-fault" };
        ((NavigationProxy)page.Navigation).Inner = navigation;
        AdmitSettlementEntryAppearance(page);
        await PrepareSettlementEntryAppearanceAsync(page);
        string id = route switch
        {
            "build" => "build-career-after-run-settlement",
            "table" => "phone-table-after-run",
            "career" => "sr5-career-action-after-run",
            _ => "sr5-career-action-after-run-governed"
        };
        var button = IssuedElements(page).OfType<Button>().Single(item => item.AutomationId == id);
        Require(button.IsEnabled, "SETUP: settlement entry is disabled.");
        string lifetimeField = page switch
        {
            BuildPage => "_creationDashboardRouteReadyLifetime",
            PhoneTablePage => "_reloadLifetime",
            _ => "_loadLifetime"
        };
        var lifetime = (CancellationTokenSource)page.GetType().GetField(lifetimeField,
            BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!;
        CancellationToken originalToken = lifetime.Token;
        Button[] unrelatedRows = IssuedElements(page).OfType<Button>().Where(item => !IsSettlementEntryRow(item)).ToArray();
        string originalSettlement = fixture.Backend.Payload;
        string originalOwner = fixture.OwnerBackend.Payload;
        Button? replacementRow = null;
        if (change == "stale-row")
        {
            DepartSettlementEntry(page);
            AdmitSettlementEntryAppearance(page);
            await PrepareSettlementEntryAppearanceAsync(page);
        }
        Task click = ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked());
        try
        {
            if (change != "stale-row")
            {
                Require(!click.IsCompleted && catalog.Reads == 0 && fixture.RewardBackend.Reads == 0,
                    "Settlement preparation started reading before yielding its pending feedback.");
                AssertSettlementEntryPending(page);
                if (page is not Sr5CareerWizardPage)
                    Require(unrelatedRows.SequenceEqual(IssuedElements(page).OfType<Button>().Where(item => !IsSettlementEntryRow(item))),
                        "Pending feedback refreshed unrelated Build/Table rows.");
            }
            if (change == "cancel-before-read") lifetime.Cancel();
            if (change == "depart-before-read") DepartSettlementEntry(page);
            if (change is not ("stale-row" or "cancel-before-read" or "depart-before-read"))
            {
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                Require(!click.IsCompleted, "Settlement entry did not await the controlled read.");
                if (page is Sr5CareerWizardPage)
                {
                    // Pending feedback must survive replacement controls in either read phase.
                    page.GetType().GetMethod("Refresh", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, null);
                }
                AssertSettlementEntryPending(page);
                foreach (var row in IssuedElements(page).OfType<Button>().Where(IsSettlementEntryRow))
                    ((IButtonController)row).SendClicked();
                // A second real tap must neither repeat catalog loading nor push.
                ((IButtonController)button).SendClicked();
                if (change is "departed" or "returned") DepartSettlementEntry(page);
                if (change == "returned")
                {
                    AdmitSettlementEntryAppearance(page);
                    await PrepareSettlementEntryAppearanceAsync(page);
                }
                if (change == "lifetime-canceled") lifetime.Cancel();
                if (change == "refreshed") await PrepareSettlementEntryAppearanceAsync(page);
                if (change is "returned" or "refreshed")
                {
                    Require(originalToken.IsCancellationRequested,
                        "The original preparation lifetime survived departure or replacement.");
                    Require(!IssuedElements(page).OfType<ActivityIndicator>().Any(item => item.AutomationId == SettlementEntryProgressId(page) + "-loading"),
                        "A new appearance retained the old pending feedback.");
                    replacementRow = IssuedElements(page).OfType<Button>().Single(item => item.AutomationId == id);
                    // The previous callback still owns the gate; this tap must not queue a replay.
                    ((IButtonController)replacementRow).SendClicked();
                }
                if (change == "covered") navigation.Stack.Add(new ContentPage());
                if (change == "modal") navigation.Modals.Add(new ContentPage());
                if (change == "owner") fixture.State = fixture.State with { DisplayOwnerContext = null };
                if (change is "dirty" or "revision")
                {
                    var current = fixture.State;
                    var changed = current.Session.OpenWorkspaces.Select(item =>
                        item == current.ActiveWorkspace ? item with
                        {
                            ContentRevision = item.SavedRevision + 1,
                            SavedRevision = change == "revision" ? item.SavedRevision + 1 : item.SavedRevision
                        } : item).ToArray();
                    fixture.State = current with { OpenWorkspaces = changed, Session = current.Session with { OpenWorkspaces = changed } };
                    Require(fixture.State.IsDirty == (change == "dirty"), "The entry fixture has the wrong saved-revision state.");
                }
                if (change is "runner" or "selection-returned")
                {
                    var original = fixture.State;
                    fixture.State = original with { WorkspaceId = new("another-entry-runner") };
                    _ = coordinator.CaptureAfterRunRewardBinding(Guid.Empty);
                    if (change == "selection-returned") fixture.State = original;
                }
            }
        }
        finally
        {
            release.Set();
            await click.WaitAsync(TimeSpan.FromSeconds(10));
        }
        await ui.DrainDispatchedAsyncVoidAsync();
        Require(catalog.Reads == (change is "stale-row" or "cancel-before-read" or "depart-before-read" ? 0 : 1),
            "Entry replayed or admitted a stale catalog read.");
        if (phase == "catalog" && (change is not ("current" or "push-fault")))
            Require(fixture.RewardBackend.Reads == 0,
                "A canceled, failed or stale catalog preparation continued into reward recovery.");
        Require(navigation.Pushes == (change is "current" or "push-fault" ? 1 : 0),
            $"{route}/{phase}/{change}: settlement navigation escaped its original page or selection.");
        // Current failures still report through RunAsync; obsolete selections
        // cannot show late alerts. Career retains its inline saved-runner blocker.
        bool reportsFailure = change is "fault" or "push-fault";
        Require(alerts.Messages.Count == (reportsFailure ? 1 : 0),
            $"{route}/{phase}/{change}: entry failure escaped RunAsync or showed an unexpected alert.");
        if (change == "dirty" && page is Sr5CareerWizardPage)
            Require(IssuedElements(page).OfType<Label>().Single(item => item.AutomationId == "sr5-career-after-run-unavailable").Text
                == Sr5AfterRunSettlementEntryGuard.CleanSavedRunnerRequired,
                "Career entry lost its clean-saved-runner status.");
        if (change == "current")
        {
            Require(route == "governed" ? navigation.Stack.Last() is Sr5AfterRunManualProposalPage
                : navigation.Stack.Last() is Sr5AfterRunRewardWizardPage,
                "Entry changed the intended reward-first or explicit governed destination.");
            Require(fixture.RewardBackend.Reads > 0,
                "A successful entry skipped the existing reward recovery observation.");
        }
        if (replacementRow is not null)
            Require(ReferenceEquals(replacementRow, IssuedElements(page).OfType<Button>().Single(item => item.AutomationId == id)),
                "A late preparation rerendered or clobbered the replacement appearance.");
        if (change is "fault" or "canceled" or "push-fault" or "lifetime-canceled" or "cancel-before-read")
        {
            Require(!IssuedElements(page).OfType<ActivityIndicator>().Any(item => item.AutomationId == SettlementEntryProgressId(page) + "-loading")
                && !IssuedElements(page).OfType<Label>().Any(item => item.AutomationId == SettlementEntryProgressId(page) + "-progress"),
                "Completed or canceled preparation left pending feedback on the current hub.");
            Require(IssuedElements(page).OfType<Button>().Where(IsSettlementEntryRow).All(item => item.IsEnabled),
                "A failed preparation stranded the current hub's After Run rows.");
            if (page is not Sr5CareerWizardPage)
                Require(unrelatedRows.SequenceEqual(IssuedElements(page).OfType<Button>().Where(item => !IsSettlementEntryRow(item))),
                    "Completing preparation refreshed unrelated Build/Table rows.");
        }
        Require(!IssuedPageField<NativePageActionGate>(page, "_actionGate").IsClaimed,
            "Settlement entry retained the page action gate.");
        if (replacementRow is not null)
        {
            // The returned appearance must admit its own fresh read after the
            // old callback releases the gate, including after a late failure.
            failRead = false;
            Task reopen = ui.BeginAsyncVoid(() => ((IButtonController)replacementRow).SendClicked());
            AssertSettlementEntryPending(page);
            await reopen.WaitAsync(TimeSpan.FromSeconds(10));
            await ui.DrainDispatchedAsyncVoidAsync();
            Require(catalog.Reads == 2 && navigation.Pushes == 1 && alerts.Messages.Count == 0
                && (route == "governed" ? navigation.Stack.Last() is Sr5AfterRunManualProposalPage
                    : navigation.Stack.Last() is Sr5AfterRunRewardWizardPage)
                && !IssuedPageField<NativePageActionGate>(page, "_actionGate").IsClaimed,
                "A late preparation stranded or replayed the returned hub's fresh After Run entry.");
        }
        Require(serviceCalls == 0 && fixture.ServiceCalls == 0 && fixture.RewardBackend.Writes == 0
            && fixture.Backend.Payload == originalSettlement && fixture.OwnerBackend.Payload == originalOwner,
            "Settlement entry invoked a mutation or changed a settlement, owner or reward journal.");
        DepartSettlementEntry(page);
        Console.WriteLine($"PASS settlement entry {route}/{phase}/{change}{(lateFault ? "/late-fault" : string.Empty)}");
    }

    private static async Task NativeSettlementEntryReentersWhileOldCatalogBlockedAsync(
        IssuedPageUiContext ui, string route, bool lateFault)
    {
        var owners = new ControlledLinkedOwner();
        using var fixture = new PageFixture(receiptOwner: owners);
        CharacterOverviewState runnerA = fixture.State;
        var runnerB = new CharacterWorkspaceId(Guid.NewGuid().ToString("N"));
        using var releaseOld = new ManualResetEventSlim();
        using var releaseNew = new ManualResetEventSlim();
        var oldEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var oldExited = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var newEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int oldReads = 0, newReads = 0, serviceCalls = 0;
        var catalog = new SettlementEntryCatalog(workspaceId =>
        {
            if (workspaceId == runnerA.WorkspaceId)
            {
                Interlocked.Increment(ref oldReads);
                oldEntered.TrySetResult();
                try
                {
                    if (!releaseOld.Wait(TimeSpan.FromSeconds(30)))
                        throw new TimeoutException("Old catalog read was not released.");
                    if (lateFault) throw new IOException("Abandoned runner A catalog failure.");
                }
                finally { oldExited.TrySetResult(); }
            }
            else
            {
                Require(workspaceId == runnerB, "A catalog read used the wrong runner.");
                if (Interlocked.Increment(ref newReads) == 2)
                {
                    newEntered.TrySetResult();
                    if (!releaseNew.Wait(TimeSpan.FromSeconds(30)))
                        throw new TimeoutException("New catalog read was not released.");
                }
            }
        });
        using var coordinator = new RunnerSessionCoordinator(
            StrictPageProxy.Create<ICharacterOverviewPresenter>(() => fixture.State),
            ResourcesDisclosureDependencyProxy.Create<IResourcesDisclosureClient>((method, _) => method == "CaptureOwnerContext"
                ? owners.Capture() : throw new InvalidOperationException("Unexpected entry client call: " + method)),
            null!, null!, null!, null!, null!,
            StrictPageProxy.Create<IShellPresenter>(() => ShellState.Empty with
                { OwnerContext = fixture.State.DisplayOwnerContext, ActiveWorkspaceId = fixture.State.WorkspaceId }),
            null!, null!, null!, null!, null!, StrictPageProxy.Create<IAndroidAccountLinkService>(), null!, null!,
            afterRunSettlementService: StrictPageProxy.Create<ICharacterAfterRunSettlementService>(unexpected: () => serviceCalls++),
            afterRunProposalCatalog: catalog,
            afterRunRewardService: StrictPageProxy.Create<ICharacterAfterRunRewardService>(unexpected: () => serviceCalls++),
            afterRunRewardCheckpoints: fixture.RewardStore,
            damageJournalOwnerAccessor: owners);
        NativePageBase page = route switch
        {
            "build" => new BuildPage(coordinator),
            "table" => new PhoneTablePage(coordinator),
            _ => new Sr5CareerWizardPage(coordinator)
        };
        var window = new Window(new NavigationPage(page));
        using var alerts = new IssuedPageAlerts(page, window);
        var navigation = new SettlementEntryNavigation(page);
        ((NavigationProxy)page.Navigation).Inner = navigation;
        AdmitSettlementEntryAppearance(page);
        await PrepareSettlementEntryAppearanceAsync(page);
        string id = route switch
        {
            "build" => "build-career-after-run-settlement",
            "table" => "phone-table-after-run",
            "career" => "sr5-career-action-after-run",
            _ => "sr5-career-action-after-run-governed"
        };
        Button Entry() => IssuedElements(page).OfType<Button>().Single(item => item.AutomationId == id);
        var gate = IssuedPageField<NativePageActionGate>(page, "_actionGate");
        string originalSettlement = fixture.Backend.Payload;
        string originalOwner = fixture.OwnerBackend.Payload;
        Task oldClick = ui.BeginAsyncVoid(() => ((IButtonController)Entry()).SendClicked());
        Task? pendingNew = null;
        try
        {
            await oldEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            AssertSettlementEntryPending(page);
            DepartSettlementEntry(page);
            navigation.Stack.Add(new ContentPage());
            var next = Program.NewCreationOverview(runnerB, runnerA.ContentRevision, runnerA.SavedRevision);
            fixture.State = next with
            {
                Profile = runnerA.Profile,
                Rules = runnerA.Rules,
                DisplayOwnerContext = runnerA.DisplayOwnerContext,
                Session = next.Session with { OwnerContext = runnerA.Session.OwnerContext }
            };
            coordinator.CaptureAfterRunRewardBinding(Guid.Empty);
            navigation.Stack.RemoveAt(navigation.Stack.Count - 1);
            AdmitSettlementEntryAppearance(page);
            await PrepareSettlementEntryAppearanceAsync(page);
            Button replacement = Entry();

            // This must finish while A is still inside catalog.Load, not after
            // a timeout, fault or release of that noncancellable synchronous read.
            await oldClick.WaitAsync(TimeSpan.FromSeconds(10));
            await ui.DrainDispatchedAsyncVoidAsync();
            Require(!releaseOld.IsSet && !oldExited.Task.IsCompleted && !gate.IsClaimed
                && ReferenceEquals(replacement, Entry()) && replacement.IsEnabled,
                "The departed catalog wait retained the gate or changed the replacement hub.");
            Task reopen = ui.BeginAsyncVoid(() => ((IButtonController)replacement).SendClicked());
            AssertSettlementEntryPending(page);
            await reopen.WaitAsync(TimeSpan.FromSeconds(10));
            await ui.DrainDispatchedAsyncVoidAsync();
            Require(!releaseOld.IsSet && !oldExited.Task.IsCompleted && oldReads == 1 && newReads == 1
                && navigation.Pushes == 1 && alerts.Messages.Count == 0 && !gate.IsClaimed
                && (route == "governed" ? navigation.Stack.Last() is Sr5AfterRunManualProposalPage
                    : navigation.Stack.Last() is Sr5AfterRunRewardWizardPage),
                "Runner B could not navigate through the same hub while runner A's read stayed blocked.");

            // Return once more with B. A's late success/fault must not clear B's
            // new pending controls or release the action gate owned by B.
            navigation.Stack.RemoveAt(navigation.Stack.Count - 1);
            AdmitSettlementEntryAppearance(page);
            await PrepareSettlementEntryAppearanceAsync(page);
            pendingNew = ui.BeginAsyncVoid(() => ((IButtonController)Entry()).SendClicked());
            await newEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            AssertSettlementEntryPending(page);
            Button[] pendingRows = IssuedElements(page).OfType<Button>().Where(IsSettlementEntryRow).ToArray();
            releaseOld.Set();
            await oldExited.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await Task.Yield();
            AssertSettlementEntryPending(page);
            Require(pendingRows.SequenceEqual(IssuedElements(page).OfType<Button>().Where(IsSettlementEntryRow))
                && !pendingNew.IsCompleted && navigation.Pushes == 1 && alerts.Messages.Count == 0,
                "An abandoned catalog completion changed the new appearance or its in-flight action.");
            foreach (Button row in pendingRows) ((IButtonController)row).SendClicked();
            Require(newReads == 2, "An old completion released B's gate and admitted an overlapping read.");
            releaseNew.Set();
            await pendingNew.WaitAsync(TimeSpan.FromSeconds(10));
            await ui.DrainDispatchedAsyncVoidAsync();
            Require(oldReads == 1 && newReads == 2 && navigation.Pushes == 2
                && alerts.Messages.Count == 0 && !gate.IsClaimed,
                "Late catalog completion stranded, replayed or reported an error on B's entry.");
            Require(serviceCalls == 0 && fixture.ServiceCalls == 0 && fixture.RewardBackend.Writes == 0
                && fixture.Backend.Payload == originalSettlement && fixture.OwnerBackend.Payload == originalOwner,
                "Hub re-entry mutated a runner or a retained settlement, reward or owner journal.");
        }
        finally
        {
            releaseOld.Set();
            releaseNew.Set();
            await oldClick.WaitAsync(TimeSpan.FromSeconds(10));
            if (oldEntered.Task.IsCompleted) await oldExited.Task.WaitAsync(TimeSpan.FromSeconds(10));
            if (pendingNew is not null) await pendingNew.WaitAsync(TimeSpan.FromSeconds(10));
            DepartSettlementEntry(page);
        }
        Console.WriteLine($"PASS {route} re-entry for runner B before releasing runner A catalog/{(lateFault ? "fault" : "success")}");
    }

    private static async Task PrepareSettlementEntryAppearanceAsync(NativePageBase page)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        if (page is BuildPage)
        {
            // Admit the production Build lifetime without its unrelated startup reads.
            page.GetType().GetMethod("BeginRunnerLoad", flags)!.Invoke(page, null);
            page.GetType().GetMethod("AddDossier", flags)!.Invoke(page, null);
        }
        else
        {
            await (Task)page.GetType().GetMethod("PrepareForAppearanceRefreshAsync", flags)!
                .Invoke(page, [CancellationToken.None])!;
            page.GetType().GetMethod("Refresh", flags)!.Invoke(page, null);
        }
    }

    private static bool IsSettlementEntryRow(Button row) => row.AutomationId is
        "build-career-after-run-settlement" or "phone-table-after-run"
        or "sr5-career-action-after-run" or "sr5-career-action-after-run-governed";

    private static string SettlementEntryProgressId(NativePageBase page) => page switch
    {
        BuildPage => "build-career-after-run-settlement",
        PhoneTablePage => "phone-table-after-run",
        _ => "sr5-career-after-run"
    };

    private static void AssertSettlementEntryPending(NativePageBase page)
    {
        var indicator = IssuedElements(page).OfType<ActivityIndicator>()
            .Single(item => item.AutomationId == SettlementEntryProgressId(page) + "-loading");
        var progress = IssuedElements(page).OfType<Label>()
            .Single(item => item.AutomationId == SettlementEntryProgressId(page) + "-progress");
        string expectedProgress = WizardStrings.Get("Career.PreparingAction", "MISSING");
        Require(indicator.IsRunning && indicator.IsVisible && progress.IsVisible
            && progress.Text == expectedProgress && expectedProgress != "MISSING",
            "Settlement preparation must show a running indicator and localized pending text.");
        foreach (Element element in new Element[] { indicator, progress })
        for (Element? ancestor = element.Parent; ancestor is not null; ancestor = ancestor.Parent)
            Require(ancestor is not VisualElement visual || visual.IsVisible,
                "Settlement pending feedback has a hidden parent.");
        var rows = IssuedElements(page).OfType<Button>().Where(IsSettlementEntryRow).ToArray();
        Require(rows.Length == (page is Sr5CareerWizardPage ? 2 : 1) && rows.All(item => !item.IsEnabled
                && SemanticProperties.GetDescription(item)?.Contains(expectedProgress, StringComparison.Ordinal) == true)
            && IssuedPageField<NativePageActionGate>(page, "_actionGate").IsClaimed,
            "After Run routes must stay disabled under the existing gate during preparation.");
    }

    private static void AdmitSettlementEntryAppearance(NativePageBase page)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var generation = typeof(NativePageBase).GetField("_appearanceGeneration", flags)!;
        generation.SetValue(page, (long)generation.GetValue(page)! + 1);
        typeof(NativePageBase).GetField("_subscribed", flags)!.SetValue(page, 1);
    }

    private static void DepartSettlementEntry(NativePageBase page)
        => page.GetType().GetMethod("OnDisappearing", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, null);

    private sealed class SettlementEntryCatalog(Action<CharacterWorkspaceId> beforeRead) : IManualEntryCatalog
    {
        public SettlementEntryCatalog(Action beforeRead) : this(_ => beforeRead()) { }
        public int Reads;
        public Sr5AfterRunProposalCatalogResult Load(CharacterWorkspaceId workspaceId)
        {
            Interlocked.Increment(ref Reads);
            beforeRead(workspaceId);
            return new(Sr5AfterRunCatalogStatus.Missing, [], 0, ["No recorded run proposal."]);
        }
        public Sr5AfterRunManualProposalPublishResult Publish(Sr5AfterRunManualProposalSubmission submission)
            => throw new InvalidOperationException("Settlement entry must not publish a proposal.");
    }

    private sealed class SettlementEntryNavigation(NativePageBase page) : INavigation
    {
        public readonly List<Page> Stack = [page];
        public readonly List<Page> Modals = [];
        public int Pushes;
        public bool FailPush;
        public IReadOnlyList<Page> NavigationStack => Stack;
        public IReadOnlyList<Page> ModalStack => Modals;
        public Task PushAsync(Page destination)
        {
            Pushes++;
            if (FailPush) throw new InvalidOperationException("Controlled navigation failure.");
            DepartSettlementEntry(page);
            Stack.Add(destination);
            return Task.CompletedTask;
        }
        public Task PushAsync(Page destination, bool animated) => PushAsync(destination);
        public void InsertPageBefore(Page inserted, Page before) => throw new NotSupportedException();
        public void RemovePage(Page removed) => throw new NotSupportedException();
        public Task<Page> PopAsync() => throw new NotSupportedException();
        public Task<Page> PopAsync(bool animated) => throw new NotSupportedException();
        public Task<Page> PopModalAsync() => throw new NotSupportedException();
        public Task<Page> PopModalAsync(bool animated) => throw new NotSupportedException();
        public Task PushModalAsync(Page destination) => throw new NotSupportedException();
        public Task PushModalAsync(Page destination, bool animated) => throw new NotSupportedException();
        public Task PopToRootAsync() => throw new NotSupportedException();
        public Task PopToRootAsync(bool animated) => throw new NotSupportedException();
    }

    private static async Task DiscardDialogKeepsOrDeletesOnlyTheReviewedJournalAsync()
    {
        using var fixture = new PageFixture();
        Button discard = fixture.Button("sr5-after-run-abandon");
        Require(discard.IsVisible && discard.IsEnabled, "Changed catalog hid explicit discard.");
        Require(!fixture.Button("sr5-after-run-resume").IsVisible
                && !fixture.Button("sr5-after-run-open-rewards").IsEnabled,
            "Discard-only page enabled resume or new settlement.");
        string retained = fixture.Backend.Payload;
        Task action = fixture.Page.AbandonReviewedAsync();
        Require(!action.IsCompleted && fixture.DialogCalls == 1, "Page did not await real action-path confirmation.");
        Require(fixture.Prompt.Contains("Operation Glass Harbor", StringComparison.Ordinal)
                && fixture.Prompt.Contains("41", StringComparison.Ordinal), "Dialog omitted original review identity.");
        await fixture.Page.AbandonReviewedAsync();
        Require(fixture.DialogCalls == 1, "Overlapping action opened a second confirmation.");
        fixture.Answer.SetResult(false);
        await action;
        Require(fixture.Backend.Payload == retained && fixture.OwnerBackend.Payload.Length == 0,
            "Declining confirmation changed retained state.");
        fixture.Answer = NewAnswer();
        action = fixture.Page.AbandonReviewedAsync();
        fixture.Answer.SetResult(true);
        await action;
        Require(fixture.Backend.Payload.Length == 0 && fixture.OwnerBackend.Payload.Length == 0,
            "Explicit confirmation did not retire only the local review.");
        Require(!discard.IsVisible && fixture.State.ContentRevision == 42,
            "Page retained stale discard control or changed runner revision.");
    }

    private static async Task DepartedDiscardDialogCannotDeleteReviewAsync()
    {
        using var fixture = new PageFixture();
        string retained = fixture.Backend.Payload;
        Task action = fixture.Page.AbandonReviewedAsync();
        // Invoke the actual native lifecycle hook, without substituting its body
        // or claiming Android handler/activity execution.
        typeof(Sr5AfterRunSettlementWizardPage).GetMethod("OnDisappearing",
            BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(fixture.Page, null);
        fixture.Answer.SetResult(true);
        await action;
        Require(fixture.Backend.Payload == retained,
            "A confirmation arriving after page departure deleted the review.");
        fixture.Answer = NewAnswer();
        int priorDialogs = fixture.DialogCalls;
        Task queued = fixture.Page.AbandonReviewedAsync();
        fixture.Answer.TrySetResult(false);
        await queued;
        Require(fixture.DialogCalls == priorDialogs && fixture.Backend.Payload == retained,
            "A queued old-page click opened a new dialog after departure.");
    }

    private static TaskCompletionSource<bool> NewAnswer()
        => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private static async Task ChangedRunnerDialogCannotDeleteReviewAsync()
    {
        foreach (string change in new[] { "revision", "busy", "dirty", "error", "selection-roundtrip", "disposed" })
        {
            using var fixture = new PageFixture();
            string retained = fixture.Backend.Payload;
            Task action = fixture.Page.AbandonReviewedAsync();
            var original = fixture.State;
            switch (change)
            {
                case "revision":
                case "dirty":
                    var workspace = original.ActiveWorkspace! with
                    {
                        ContentRevision = 43,
                        SavedRevision = change == "dirty" ? 42 : 43
                    };
                    fixture.State = original with
                    {
                        OpenWorkspaces = [workspace],
                        Session = new(WorkspaceId, [workspace], [WorkspaceId])
                    };
                    break;
                case "busy": fixture.State = original with { IsBusy = true }; break;
                case "error": fixture.State = original with { Error = "Reload failed." }; break;
                case "disposed": fixture.Coordinator.Dispose(); break;
                case "selection-roundtrip":
                    fixture.State = original with { WorkspaceId = new("another-runner") };
                    _ = fixture.Coordinator.CaptureAfterRunRewardBinding(OwnerId);
                    fixture.State = original;
                    _ = fixture.Coordinator.CaptureAfterRunRewardBinding(OwnerId);
                    break;
            }
            fixture.Answer.SetResult(true);
            await action;
            Require(fixture.Backend.Payload == retained && fixture.OwnerBackend.Payload.Length == 0,
                $"A {change} change allowed the old dialog to remove its review.");
        }
    }

    private static async Task ReplacedCheckpointDialogCannotDeleteNewReviewAsync()
    {
        using var fixture = new PageFixture(staleCatalog: false);
        Task action = fixture.Page.AbandonReviewedAsync();
        Require(fixture.Store.TryDeleteReviewed(Sr5AfterRunSettlementCheckpointCas.From(fixture.Checkpoint),
            out var blocker), blocker);
        var editor = Editor(Input());
        Require(Sr5AfterRunSettlementDraft.TryCreate(editor, editor.Candidates.Single(), OwnerId,
            Guid.NewGuid(), AllReviewed(), out var replacement, out blocker), blocker);
        Require(fixture.Store.TryCreate(Sr5AfterRunSettlementCheckpoint.FromDraft(replacement),
            out _, out blocker), blocker);
        string retained = fixture.Backend.Payload;
        // Execute actual page re-observation while its native dialog awaits input.
        typeof(Sr5AfterRunSettlementWizardPage).GetMethod("LoadCheckpoint",
            BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(fixture.Page, null);
        fixture.Answer.SetResult(true);
        await action;
        Require(fixture.Backend.Payload == retained,
            "The dialog confirmed the replacement review rather than its original checkpoint.");
    }

    private static async Task ApplyingCheckpointDialogCannotDeleteRecoveryAsync()
    {
        using var fixture = new PageFixture(staleCatalog: false);
        Task action = fixture.Page.AbandonReviewedAsync();
        Require(fixture.Store.TryBeginApply(Sr5AfterRunSettlementCheckpointCas.From(fixture.Checkpoint),
            out _, out var blocker), blocker);
        string retained = fixture.Backend.Payload;
        string ownership = fixture.OwnerBackend.Payload;
        fixture.Answer.SetResult(true);
        await action;
        Require(fixture.Backend.Payload == retained && fixture.OwnerBackend.Payload == ownership,
            "The dialog erased an Applying checkpoint or its shared recovery owner.");
        Require(!fixture.Button("sr5-after-run-abandon").IsVisible
            && !fixture.Button("sr5-after-run-resume").IsVisible
            && fixture.Button("sr5-after-run-resolve").IsVisible,
            "After rejected discard the page still presented the stale Reviewed controls.");
    }

    private static async Task NativeEntryFactorySelectsOnlyAllowedPagesAsync()
    {
        using var fixture = new PageFixture();
        var missing = fixture.EditorState with { Status = Sr5AfterRunCatalogStatus.Missing };
        // An old unapplied review must not turn Missing into a new award.
        Page review = await fixture.EnterAsync(missing);
        Require(review is Sr5AfterRunSettlementWizardPage && fixture.RewardBackend.Reads == 1,
            "Factory bypassed discard-only settlement or failed to observe local recovery.");
        Require(fixture.Store.TryDeleteReviewed(Sr5AfterRunSettlementCheckpointCas.From(fixture.Checkpoint),
            out var blocker), blocker);
        Page reward = await fixture.EnterAsync(missing);
        Require(reward is Sr5AfterRunRewardWizardPage
                && reward.AutomationId == "sr5-after-run-local-reward-page",
            "Missing catalog and empty journals did not route to the actual local reward page.");
        var rewardBody = (VerticalStackLayout)((ScrollView)((ContentPage)reward).Content!).Content;
        var view = rewardBody.Children.OfType<Sr5AfterRunRewardView>().Single();
        Require(ReferenceEquals(rewardBody.Children[0], view),
            "After Run placed supporting actions before the current local reward stage.");
        Require(rewardBody.Children.Count == 5
                && rewardBody.Children[1] is Sr5AfterRunSavedReceiptAction
                && rewardBody.Children[2] is Sr5AfterRunInjuriesView
                && rewardBody.Children[3] is Button { AutomationId: "sr5-after-run-reward-natural-recovery" }
                && rewardBody.Children[4] is Label { Text.Length: > 0 },
            "Reward-first entry removed or reordered the supporting receipt, injuries, Play action or description.");
        Require(RewardElement<Button>(view, "sr5-reward-preview").IsEnabled
                && !RewardElement<Button>(view, "sr5-reward-confirm").IsEnabled,
            "Factory did not hand its prepared editable model to the actual native reward controls.");
        Require(fixture.Backend.Payload.Length == 0 && fixture.OwnerBackend.Payload.Length == 0
                && fixture.RewardBackend.Writes == 0 && fixture.ServiceCalls == 0,
            "Entry observation wrote state or called a rule/mutation service.");

        using var governed = new PageFixture(staleCatalog: false);
        Require(governed.Store.TryDeleteReviewed(Sr5AfterRunSettlementCheckpointCas.From(governed.Checkpoint),
            out blocker), blocker);
        Page proposal = await governed.EnterAsync(governed.EditorState);
        Require(proposal is Sr5AfterRunSettlementWizardPage, "Available catalog was replaced by a new reward.");
        governed.RewardBackend.Payload = "{}";
        await ExpectEntryRejectedAsync(() => governed.EnterAsync(governed.EditorState));
        Require(governed.RewardBackend.Payload == "{}" && governed.RewardBackend.Writes == 0,
            "Corrupt local journal was cleared or bypassed on entry.");
    }

    private static async Task NativeExplicitGovernedEntryRequiresIntentAndPreservesRecoveryAsync()
    {
        using var fixture = new PageFixture(manualEntry: true);
        var missing = fixture.EditorState with { Status = Sr5AfterRunCatalogStatus.Missing };
        Require(await fixture.EnterAsync(missing, requestGovernedProposal: true) is Sr5AfterRunSettlementWizardPage,
            "Explicit manual entry bypassed a discard-only review.");
        Require(fixture.Store.TryDeleteReviewed(Sr5AfterRunSettlementCheckpointCas.From(fixture.Checkpoint),
            out var blocker), blocker);
        Require(await fixture.EnterAsync(missing) is Sr5AfterRunRewardWizardPage,
            "Manual authority availability changed the ordinary local reward default.");
        Page manual = await fixture.EnterAsync(missing, requestGovernedProposal: true);
        Require(manual is Sr5AfterRunManualProposalPage && manual.AutomationId == Sr5CareerWizardRoutes.AfterRunEnter,
            "Explicit governed entry cannot reach the actual manual proposal page.");
        Require(fixture.Backend.Payload.Length == 0 && fixture.OwnerBackend.Payload.Length == 0
                && fixture.RewardBackend.Writes == 0 && fixture.ServiceCalls == 0,
            "Selecting governed intake wrote a journal, fabricated a proposal, or called Core.");
        Require(await fixture.EnterAsync(fixture.EditorState, requestGovernedProposal: true) is Sr5AfterRunSettlementWizardPage,
            "Unavailable catalog was treated as permission for manual intake.");
        fixture.RewardBackend.Payload = "{}";
        await ExpectEntryRejectedAsync(() => fixture.EnterAsync(missing, requestGovernedProposal: true));
        Require(fixture.RewardBackend.Payload == "{}" && fixture.RewardBackend.Writes == 0,
            "Explicit intake cleared a corrupt local recovery journal.");

        using var unavailable = new PageFixture();
        Require(unavailable.Store.TryDeleteReviewed(Sr5AfterRunSettlementCheckpointCas.From(unavailable.Checkpoint),
            out blocker), blocker);
        Require(await unavailable.EnterAsync(missing, requestGovernedProposal: true) is Sr5AfterRunSettlementWizardPage,
            "Missing manual host authority permitted intake or silently substituted local rewards.");

        using var available = new PageFixture(staleCatalog: false, manualEntry: true);
        Require(available.Store.TryDeleteReviewed(Sr5AfterRunSettlementCheckpointCas.From(available.Checkpoint),
            out blocker), blocker);
        Require(await available.EnterAsync(available.EditorState, requestGovernedProposal: true) is Sr5AfterRunSettlementWizardPage,
            "An existing governed catalog was replaced by manual intake.");
    }

    private static async Task ManualEntryAndPublicationRejectInactiveRunnerAsync()
    {
        List<string> failures = [];
        foreach (string change in new[] { "disposed", "creation", "sr6", "busy", "error", "dirty", "revision", "foreign" })
        {
            using var fixture = new PageFixture(staleCatalog: false, manualEntry: true);
            Require(fixture.Coordinator.SupportsManualAfterRunProposalEntry,
                "The test did not compose real manual entry capability.");
            _ = new Sr5AfterRunManualProposalPage(fixture.Coordinator, WorkspaceId, 41);
            string journal = fixture.Backend.Payload;
            switch (change)
            {
                case "disposed": fixture.Coordinator.Dispose(); break;
                case "creation": fixture.State = fixture.State with
                    { Profile = fixture.State.Profile! with { Created = false } }; break;
                case "sr6": fixture.State = fixture.State with
                    { Rules = fixture.State.Rules! with { GameEdition = "SR6" } }; break;
                case "busy": fixture.State = fixture.State with { IsBusy = true }; break;
                case "error": fixture.State = fixture.State with { Error = "Reload failed." }; break;
                case "foreign": fixture.State = fixture.State with { WorkspaceId = new("other-runner") }; break;
                default:
                    var workspace = fixture.State.ActiveWorkspace! with
                    { ContentRevision = 42, SavedRevision = change == "dirty" ? 41 : 42 };
                    fixture.State = fixture.State with
                    { OpenWorkspaces = [workspace], Session = new(WorkspaceId, [workspace], [WorkspaceId]) };
                    break;
            }
            if (change == "disposed" && fixture.Coordinator.SupportsManualAfterRunProposalEntry)
                failures.Add("disposed coordinator still advertises manual authority");
            bool rejected = false;
            try { _ = new Sr5AfterRunManualProposalPage(fixture.Coordinator, WorkspaceId, 41); }
            catch (InvalidOperationException) { rejected = true; }
            if (!rejected) failures.Add($"{change} constructed a manual page");
            try
            {
                var result = await fixture.Coordinator.PublishManualAfterRunProposalAsync(ManualSubmission());
                if (result.Published || result.Proposal is not null || string.IsNullOrWhiteSpace(result.Blocker))
                    failures.Add($"{change} returned an accepted publication");
            }
            catch (InvalidOperationException)
            {
                // A throwing dependency is not an entry rejection: the call
                // counter below proves whether the host was reached at all.
            }
            if (fixture.ServiceCalls != 0) failures.Add($"{change} invoked proposal authority");
            Require(fixture.Backend.Payload == journal && fixture.OwnerBackend.Payload.Length == 0
                    && fixture.RewardBackend.Writes == 0,
                $"Rejected {change} entry changed recovery state.");
        }
        Require(failures.Count == 0, string.Join("; ", failures));
    }

    private static async Task ManualPublicationUsesRealSourceAndPreservesCanceledInputAsync()
    {
        var backend = new ManualProposalBackend();
        var source = new Sr5AfterRunManualProposalSource(new ManualSnapshotSource(ManualSnapshot(41)), backend);
        using var fixture = new PageFixture(staleCatalog: false, manualAuthority: source);
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        bool rejected = false;
        try { await fixture.Coordinator.PublishManualAfterRunProposalAsync(ManualSubmission(), canceled.Token); }
        catch (OperationCanceledException) { rejected = true; }
        Require(rejected && backend.Payload.Length == 0,
            "A canceled queued proposal entered the real persistent source.");
        var result = await fixture.Coordinator.PublishManualAfterRunProposalAsync(ManualSubmission());
        Require(result.Published && !result.Replayed && result.Proposal?.IsExact() == true,
            "An exact live Career runner cannot publish through the actual host/Core source.");
        string persisted = backend.Payload;
        var replay = await fixture.Coordinator.PublishManualAfterRunProposalAsync(ManualSubmission());
        Require(replay.Published && replay.Replayed && backend.Payload == persisted
                && fixture.State.ContentRevision == 41 && !fixture.State.IsDirty,
            "Revisiting the same manual proposal duplicated or changed the runner transaction.");
    }

    private static async Task ManualPublicationDoesNotAcceptResultAfterDisposalAsync()
    {
        var backend = new ManualProposalBackend();
        var source = new Sr5AfterRunManualProposalSource(new ManualSnapshotSource(ManualSnapshot(41)), backend);
        var observed = new ObservedManualCatalog(source);
        using var fixture = new PageFixture(staleCatalog: false, manualAuthority: observed);
        observed.BeforePublish = fixture.Coordinator.Dispose;
        bool rejected = false;
        try { await fixture.Coordinator.PublishManualAfterRunProposalAsync(ManualSubmission()); }
        catch (InvalidOperationException) { rejected = true; }
        Require(rejected && observed.PublishCalls == 1 && backend.Payload.Length > 0,
            "A disposed caller accepted an in-flight result or pretended the proposal write was rolled back.");
        string persisted = backend.Payload;
        var later = await fixture.Coordinator.PublishManualAfterRunProposalAsync(ManualSubmission());
        Require(!later.Published && observed.PublishCalls == 1 && backend.Payload == persisted
                && source.Load(WorkspaceId).Entries.Count == 1 && fixture.State.ContentRevision == 41,
            "Shutdown replayed, erased, duplicated or applied the durably recorded proposal.");
    }

    private sealed class ObservedManualCatalog(Sr5AfterRunManualProposalSource source) : IManualEntryCatalog
    {
        public Action? BeforePublish;
        public int PublishCalls;
        public Sr5AfterRunProposalCatalogResult Load(Chummer.Contracts.Workspaces.CharacterWorkspaceId workspaceId)
            => source.Load(workspaceId);
        public Sr5AfterRunManualProposalPublishResult Publish(Sr5AfterRunManualProposalSubmission submission)
        {
            PublishCalls++;
            BeforePublish?.Invoke();
            return source.Publish(submission);
        }
    }

    private static async Task NativeEntryFactoryRejectsChangedOrCanceledObservationAsync()
    {
        foreach (string change in new[] { "canceled-before", "canceled-during", "busy", "selection" })
        foreach (bool requestGovernedProposal in new[] { false, true })
        {
            using var fixture = new PageFixture();
            using var cancellation = new CancellationTokenSource();
            using var release = new ManualResetEventSlim();
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            fixture.RewardBackend.OnRead = () =>
            {
                entered.TrySetResult();
                if (!release.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException("Test did not release journal observation.");
            };
            string retained = fixture.Backend.Payload;
            if (change == "canceled-before") cancellation.Cancel();
            Task<Page> entry = fixture.EnterAsync(fixture.EditorState, cancellation.Token, requestGovernedProposal);
            try
            {
                if (change != "canceled-before")
                {
                    await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                    Require(!entry.IsCompleted, "Factory did not await background journal observation.");
                    if (change == "canceled-during") cancellation.Cancel();
                    else fixture.State = fixture.State with
                    {
                        IsBusy = change == "busy",
                        WorkspaceId = change == "selection" ? new("different-runner") : WorkspaceId
                    };
                }
            }
            finally { release.Set(); }
            await ExpectEntryRejectedAsync(() => entry);
            Require(fixture.Backend.Payload == retained && fixture.RewardBackend.Writes == 0
                    && fixture.ServiceCalls == 0,
                $"Rejected {change} entry mutated state.");
            if (change == "canceled-before") Require(fixture.DependencyReads == 0,
                "A canceled entry created platform dependencies before checking its token.");
        }
    }

    private static async Task ExpectEntryRejectedAsync(Func<Task<Page>> entry)
    {
        try { await entry(); }
        catch (OperationCanceledException) { return; }
        catch (InvalidOperationException) { return; }
        throw new InvalidOperationException("Changed, canceled or corrupt entry returned a page.");
    }

    private static async Task NativeEntryFactoryPreservesPendingRewardBesideSettlementAsync()
    {
        using var fixture = new PageFixture(staleCatalog: false);
        using var source = new RealAfterRunRewardFixture(workspaceId: WorkspaceId);
        var prepared = source.Service.Preview(new CharacterAfterRunRewardPreviewRequest(
            WorkspaceId, Guid.NewGuid(), Guid.NewGuid(), 8, 1000,
            new DateTime(2026, 9, 7, 11, 0, 0, DateTimeKind.Unspecified), "Earlier local reward"));
        Require(prepared.Preview is not null && prepared.Outcome == CharacterAfterRunRewardOutcome.Available,
            "Real Core could not prepare the older reward command.");
        var command = prepared.Preview!.Command with { ExplicitlyConfirmed = true };
        // The caller now observes a later saved revision; the original command
        // remains pending and needs explicit resolution, not an invented rebase.
        var pending = new Sr5AfterRunRewardCheckpoint(1, 1, OwnerId,
            Sr5AfterRunRewardCheckpointPhase.Confirmed, command, command.CommandDigest());
        Require(fixture.RewardStore.TryPrepare(pending, () => true, out var blocker), blocker);
        string retainedReward = fixture.RewardBackend.Payload;
        string retainedSettlement = fixture.Backend.Payload;
        Page route = await fixture.EnterAsync(fixture.EditorState);
        Require(route is Sr5AfterRunRewardWizardPage,
            "An available catalog/review hid the original pending reward.");
        Require(await fixture.EnterAsync(fixture.EditorState, requestGovernedProposal: true) is Sr5AfterRunRewardWizardPage,
            "Explicit governed entry bypassed the pending local reward.");
        Require(fixture.RewardBackend.Payload == retainedReward && fixture.Backend.Payload == retainedSettlement,
            "Entry rebased or retired either retained intent.");

        var applied = fixture.Checkpoint with
        {
            Version = 3,
            Phase = Sr5CareerCheckpointPhase.Applied,
            Receipt = Receipt(fixture.Checkpoint.Draft)
        };
        Require(applied.IsStructurallyValid(), "Recorded receipt fixture is invalid.");
        fixture.Backend.Payload = JsonSerializer.Serialize(applied);
        var saved = fixture.State.ActiveWorkspace! with { ContentRevision = 43, SavedRevision = 43 };
        fixture.State = fixture.State with { OpenWorkspaces = [saved], Session = new(WorkspaceId, [saved], [WorkspaceId]) };
        var current = Sr5AfterRunSettlementEditorState.Unavailable(WorkspaceId, 43, "No current catalog.");
        route = await fixture.EnterAsync(current);
        Require(route is Sr5AfterRunRewardWizardPage && fixture.RewardBackend.Payload == retainedReward,
            "Historical settlement receipt hid or replaced the pending reward.");
        fixture.RewardBackend.Payload = "{}";
        string receiptPayload = fixture.Backend.Payload;
        route = await fixture.EnterAsync(current);
        Require(route is Sr5AfterRunSettlementReceiptPage && fixture.RewardBackend.Payload == "{}"
                && fixture.Backend.Payload == receiptPayload && fixture.OwnerBackend.Payload.Length == 0
                && fixture.ServiceCalls == 0,
            "Read-only receipt fallback changed journals or invoked mutation/lookup authority.");
        var receiptBody = (VerticalStackLayout)((ScrollView)((ContentPage)route).Content!).Content;
        var receiptCard = (VerticalStackLayout)receiptBody.Children.OfType<Border>().Single().Content!;
        foreach ((string id, string expected) in new[]
        {
            ("sr5-after-run-receipt-transaction-id", applied.Receipt!.TransactionId.ToString("D")),
            ("sr5-after-run-receipt-digest", applied.Receipt.ReceiptDigest)
        })
        {
            var row = receiptCard.Children.OfType<VerticalStackLayout>().Single(item =>
                item.Children.OfType<Label>().Any(label => label.AutomationId == id));
            Require(row.Children.Count == 2 && row.Children[0] is Label { Text.Length: > 0 }
                    && row.Children[1] is Label value && value.Text == expected
                    && value.LineBreakMode == LineBreakMode.CharacterWrap,
                "Receipt identity must retain its full value beneath a separate label with character wrapping.");
        }
        Require(await fixture.EnterAsync(current, requestGovernedProposal: true) is Sr5AfterRunSettlementReceiptPage,
            "Explicit governed entry hid the read-only historical receipt.");
        Require(source.Service.Read(WorkspaceId).Snapshot!.AvailableKarma == 30,
            "Read-only entry committed the earlier reward.");
    }

    private static async Task NativeEntryShowsJustSavedSettlementReceiptAsync()
    {
        using var fixture = new PageFixture(staleCatalog: false);
        var checkpoint = fixture.Checkpoint with
        {
            Version = 3,
            Phase = Sr5CareerCheckpointPhase.Applied,
            Receipt = Receipt(fixture.Checkpoint.Draft)
        };
        fixture.Backend.Payload = JsonSerializer.Serialize(checkpoint);
        string originalJournal = fixture.Backend.Payload;
        long revision = checkpoint.Draft.ExpectedWorkspaceRevision + 1;
        var saved = fixture.State.ActiveWorkspace! with { ContentRevision = revision, SavedRevision = revision };
        fixture.State = fixture.State with { OpenWorkspaces = [saved], Session = new(WorkspaceId, [saved], [WorkspaceId]) };
        var editor = Sr5AfterRunSettlementEditorState.Unavailable(WorkspaceId, revision, "No current catalog.");
        Require(fixture.Store.TryReadOwnedRecovery(out var owned, out _) && owned.Phase == Sr5CareerCheckpointPhase.Applied,
            "Expected the saved transaction to belong to this runner at its exact successor revision.");

        foreach (bool governed in new[] { false, true })
        {
            Page page = await fixture.EnterAsync(editor, requestGovernedProposal: governed);
            Require(page is Sr5AfterRunSettlementReceiptPage,
                "Reopening the completed run should display its receipt even when there is no new proposal.");
            Require(IssuedElements(page).OfType<Sr5AfterRunExpenseView>().Single().IsVisible
                    && IssuedElements(page).OfType<Label>().Single(x => x.AutomationId == "sr5-after-run-receipt-expense-total").Text
                    == Sr5AfterRunExpenseSummary.FromReceipt(checkpoint.Receipt).Total,
                "The just-saved checkpoint receipt did not show Core's recorded expense.");
            Require(fixture.Backend.Payload == originalJournal && fixture.ServiceCalls == 0,
                "Opening a saved settlement changed the journal or issued another Core action.");
        }
    }

    private static async Task SettlementReceiptFollowsOriginalSelectionAsync()
    {
        var setPreferences = typeof(Preferences).GetMethod("SetDefault",
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)!;
        var prior = Preferences.Default;
        setPreferences.Invoke(null, [new RuntimePreferences()]);
        try { await CheckReceiptSelectionsAsync(); }
        finally { setPreferences.Invoke(null, [prior]); }
    }

    private static async Task CheckReceiptSelectionsAsync()
    {
        foreach (string change in new[] { "later-save", "runner", "runner-returned", "account", "account-returned" })
        {
            var owners = new ControlledLinkedOwner();
            using var fixture = new PageFixture(staleCatalog: false, receiptOwner: owners);
            var applied = fixture.Checkpoint with
            {
                Version = 3,
                Phase = Sr5CareerCheckpointPhase.Applied,
                Receipt = Receipt(fixture.Checkpoint.Draft)
            };
            string original = fixture.Backend.Payload = JsonSerializer.Serialize(applied);
            long revision = applied.Draft.ExpectedWorkspaceRevision + 1;
            void SaveAt(long value)
            {
                var saved = fixture.State.ActiveWorkspace! with { ContentRevision = value, SavedRevision = value };
                fixture.State = fixture.State with
                {
                    OpenWorkspaces = [saved],
                    Session = new(WorkspaceId, [saved], [WorkspaceId]) { OwnerContext = owners.Capture() }
                };
            }
            SaveAt(revision);
            var editor = Sr5AfterRunSettlementEditorState.Unavailable(WorkspaceId, revision, "No current catalog.");
            var page = (Sr5AfterRunSettlementReceiptPage)await fixture.EnterAsync(editor);
            int pops = 0;
            ((NavigationProxy)page.Navigation).Inner = ResourcesDisclosureDependencyProxy.Create<INavigation>((method, _) =>
            {
                if (method == "get_NavigationStack") return new Page[] { page };
                if (method == "get_ModalStack") return Array.Empty<Page>();
                if (method == "PopToRootAsync") { pops++; return Task.CompletedTask; }
                throw new InvalidOperationException("Unexpected receipt navigation: " + method);
            });
            var summary = IssuedElements(page).OfType<Border>().Single(x => x.AutomationId == "sr5-after-run-receipt-summary");
            var expense = IssuedElements(page).OfType<Sr5AfterRunExpenseView>().Single();
            var injuries = IssuedElements(page).OfType<Sr5AfterRunInjuriesView>().Single();
            var acknowledge = PageButton(page, "sr5-after-run-receipt-acknowledge");
            var sync = IssuedElements(page).OfType<Label>().Single(x => x.AutomationId == "sr5-after-run-receipt-saved-sync");
            Require(summary.IsVisible && expense.IsVisible && acknowledge.IsEnabled && sync.IsVisible,
                "The saved settlement was hidden from its current owner.");
            if (change == "later-save") SaveAt(revision + 1);
            else if (change.StartsWith("runner", StringComparison.Ordinal))
            {
                var previous = fixture.State;
                fixture.State = previous with { WorkspaceId = new("another-runner") };
                fixture.Coordinator.CaptureAfterRunRewardBinding(OwnerId);
                if (change == "runner-returned") fixture.State = previous;
            }
            else
            {
                owners.Set(new OwnerScope("another-account"));
                if (change == "account-returned") owners.Set(OwnerScope.LocalSingleUser);
                var owner = owners.Capture();
                fixture.State = fixture.State with
                {
                    DisplayOwnerContext = owner, Session = fixture.State.Session with { OwnerContext = owner }
                };
            }
            IssuedPageLifecycle(page, "Refresh");
            bool current = change == "later-save";
            Require(summary.IsVisible == current && expense.IsVisible == current && injuries.IsVisible == current
                    && sync.IsVisible == current && acknowledge.IsVisible == current && acknowledge.IsEnabled == current,
                $"After Run receipt exposed stale details or hid a valid later save ({change}).");
            // A queued callback can outlive the enabled state of the button.
            await InvokePageActionAsync(page, "AcknowledgeAsync");
            Require((current ? fixture.Backend.Payload.Length == 0 : fixture.Backend.Payload == original)
                    && pops == (current ? 1 : 0) && fixture.ServiceCalls == 0 && owners.ActiveLeases == 0,
                $"Receipt acknowledgement escaped its original selection or leaked a lease ({change}).");
        }
        Console.WriteLine("PASS After Run receipt: later saves, runner and account changes, return and stale acknowledgement");
    }

    private static async Task NativeEntryFactoryKeepsApplyingSettlementPriorityAsync()
    {
        using var fixture = new PageFixture(staleCatalog: false);
        Require(fixture.Store.TryBeginApply(Sr5AfterRunSettlementCheckpointCas.From(fixture.Checkpoint),
            out _, out var blocker), blocker);
        string settlement = fixture.Backend.Payload;
        string owner = fixture.OwnerBackend.Payload;
        fixture.RewardBackend.Payload = "{}";
        Page route = await fixture.EnterAsync(fixture.EditorState);
        Require(route is Sr5AfterRunSettlementWizardPage && fixture.RewardBackend.Reads == 0
                && fixture.Backend.Payload == settlement && fixture.OwnerBackend.Payload == owner
                && fixture.ServiceCalls == 0,
            "Entry failed to retain existing Applying settlement recovery priority.");
        Require(await fixture.EnterAsync(fixture.EditorState, requestGovernedProposal: true) is Sr5AfterRunSettlementWizardPage
                && fixture.RewardBackend.Reads == 0 && fixture.Backend.Payload == settlement
                && fixture.OwnerBackend.Payload == owner && fixture.ServiceCalls == 0,
            "Explicit governed entry bypassed Applying settlement ownership.");
    }

    private sealed class PageFixture : IDisposable
    {
        public readonly MemoryBackend Backend = new();
        public readonly MemoryBackend OwnerBackend = new();
        public readonly RunnerSessionCoordinator Coordinator;
        public readonly Sr5AfterRunSettlementWizardPage Page;
        public readonly Sr5AfterRunSettlementCheckpointStore Store;
        public readonly Sr5AfterRunSettlementCheckpoint Checkpoint;
        public readonly Sr5AfterRunSettlementWizardDependencies Dependencies;
        public readonly Sr5AfterRunSettlementEditorState EditorState;
        public readonly PageRewardBackend RewardBackend = new();
        public readonly Sr5AfterRunRewardCheckpointStore RewardStore;
        public CharacterOverviewState State;
        public TaskCompletionSource<bool> Answer = NewAnswer();
        public int DialogCalls;
        public int DependencyReads;
        public int ServiceCalls;
        public string Prompt = string.Empty;

        public PageFixture(bool staleCatalog = true, bool manualEntry = false,
            IAndroidAfterRunProposalCatalog? manualAuthority = null, bool withShellState = false,
            ControlledLinkedOwner? receiptOwner = null)
        {
            long revision = staleCatalog ? 42 : 41;
            var baseState = Program.NewCreationOverview(WorkspaceId, revision, revision);
            State = baseState with
            {
                Profile = baseState.Profile! with { Created = true },
                Rules = new CharacterRulesSection("SR5", "", "", 0, 0, 0, 0, [])
            };
            if (receiptOwner is not null)
            {
                var stamp = receiptOwner.Capture();
                State = State with { DisplayOwnerContext = stamp, Session = State.Session with { OwnerContext = stamp } };
            }
            var presenter = StrictPageProxy.Create<ICharacterOverviewPresenter>(() => State);
            RewardStore = new Sr5AfterRunRewardCheckpointStore(RewardBackend,
                new Sr5CareerMutationOwnerStore(OwnerBackend));
            Coordinator = new RunnerSessionCoordinator(presenter,
                receiptOwner is null ? null! : ResourcesDisclosureDependencyProxy.Create<IResourcesDisclosureClient>(
                    (method, _) => method == "CaptureOwnerContext" ? receiptOwner.Capture()
                        : throw new InvalidOperationException("Unexpected receipt client call: " + method)),
                null!, null!, null!, null!, null!,
                withShellState || receiptOwner is not null
                    ? StrictPageProxy.Create<IShellPresenter>(() => ShellState.Empty with
                        { OwnerContext = State.DisplayOwnerContext, ActiveWorkspaceId = State.WorkspaceId })
                    : StrictPageProxy.Create<IShellPresenter>(), null!, null!, null!, null!, null!,
                StrictPageProxy.Create<IAndroidAccountLinkService>(), null!, null!,
                afterRunProposalCatalog: manualAuthority ?? (manualEntry ? StrictPageProxy.Create<IManualEntryCatalog>(
                    unexpected: () => ServiceCalls++) : null),
                afterRunRewardService: StrictPageProxy.Create<ICharacterAfterRunRewardService>(
                    unexpected: () => ServiceCalls++),
                afterRunRewardCheckpoints: RewardStore,
                damageJournalOwnerAccessor: receiptOwner);
            var owner = new TestOwner(OwnerId);
            var editor = Editor(Input());
            var oldAuthority = new Sr5AfterRunSettlementLiveCheckpointAuthority(owner, editor, () => Binding(41));
            var original = new Sr5AfterRunSettlementCheckpointStore(Backend, oldAuthority,
                new Sr5CareerMutationOwnerStore(OwnerBackend));
            Require(original.TryCreate(Sr5AfterRunSettlementCheckpoint.FromDraft(Draft(editor)),
                out Checkpoint, out var blocker), blocker);
            var missing = staleCatalog
                ? Sr5AfterRunSettlementEditorState.Unavailable(WorkspaceId, revision, "Catalog changed.")
                : editor;
            EditorState = missing;
            var nativePresenter = new RunnerSessionSr5AfterRunSettlementPresenter(Coordinator);
            var authority = new Sr5AfterRunSettlementLiveCheckpointAuthority(owner, missing,
                () => nativePresenter.Binding);
            Store = new Sr5AfterRunSettlementCheckpointStore(Backend, authority,
                new Sr5CareerMutationOwnerStore(OwnerBackend));
            Dependencies = new(new(nativePresenter, owner), Store, authority, owner);
            Page = new Sr5AfterRunSettlementWizardPage(Coordinator, missing, Dependencies,
                (_, prompt, _, _) => { DialogCalls++; Prompt = prompt; return Answer.Task; });
        }

        public Button Button(string id)
            => ((VerticalStackLayout)((ScrollView)Page.Content!).Content).Children
                .OfType<Button>().Single(button => button.AutomationId == id);

        public void Dispose() => Coordinator.Dispose();

        public Task<Page> EnterAsync(Sr5AfterRunSettlementEditorState editor, CancellationToken token = default,
            bool requestGovernedProposal = false)
            => Sr5AfterRunSettlementWizardPage.CreateEntryDestinationAsync(Coordinator, editor, token,
                () => { DependencyReads++; return Dependencies; }, requestGovernedProposal);
    }

    private sealed class PageRewardBackend : ISr5AfterRunRewardJournalBackend
    {
        public string Payload = string.Empty;
        public int Reads;
        public int Writes;
        public Action? OnRead;
        public string Read() { Interlocked.Increment(ref Reads); OnRead?.Invoke(); return Payload; }
        public void Write(string payload) { Writes++; Payload = payload; }
    }
}

// Test-only outer presenter/event adapters. Unexpected runtime calls throw;
// the actual native coordinator, page, action gate and journal are not replaced.
public interface IManualEntryCatalog : IAndroidAfterRunProposalCatalog, ISr5AfterRunManualProposalAuthority { }

public class StrictPageProxy : DispatchProxy
{
    private Func<object?>? _state;
    private Action? _unexpected;
    public static T Create<T>(Func<object?>? state = null, Action? unexpected = null) where T : class
    {
        var instance = Create<T, StrictPageProxy>();
        ((StrictPageProxy)(object)instance)._state = state;
        ((StrictPageProxy)(object)instance)._unexpected = unexpected;
        return instance;
    }
    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        string name = method?.Name ?? throw new InvalidOperationException("Missing proxy method.");
        if (name.StartsWith("add_", StringComparison.Ordinal)
            || name.StartsWith("remove_", StringComparison.Ordinal)) return null;
        if (name == "get_State" && _state is not null) return _state();
        _unexpected?.Invoke();
        throw new InvalidOperationException($"Unexpected page-test dependency call: {name}");
    }
}
