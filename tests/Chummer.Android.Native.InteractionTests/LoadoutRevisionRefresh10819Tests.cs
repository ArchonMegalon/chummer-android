using System.Globalization;
using System.Reflection;
using Chummer.Android.Native;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;
using Chummer.Infrastructure.Workspaces;
using Chummer.Presentation.Overview;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;

internal static partial class AfterRunAuthorityHarness
{
    public static async Task RunBeforeRunRiggerReadsAsync(string contentRoot, string swapFixture, string autosoftFixture)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            foreach (bool autosoft in new[] { false, true })
            {
                var owners = new ControlledLinkedOwner();
                owners.Set(ContactsOwnerA);
                using var gear = new LoadoutGear10819();
                await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners,
                    beforeRunGearService: gear, retainedRuleSources: true);
                gear.Inner = runtime.Services.GetRequiredService<ICharacterCareerGearEquipmentService>();
                await runtime.Coordinator.InitializeAsync();
                await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
                await runtime.LoadRunnerAsync(autosoft ? autosoftFixture : swapFixture);
                await HydrateJournalAccountRuntimeAsync(runtime, owners, 1);
                var store = new FileWorkspaceStore(runtime.StateDirectory);
                var original = store.Get(ContactsOwnerA, runtime.Id).Value!;
                Require(store.CreateWorkspaceDocument(ContactsOwnerB, runtime.Id, original.Document).Success
                    && store.SaveCheckpoint(ContactsOwnerB, runtime.Id, 1).Success,
                    "SETUP: same-ID owner B fixture clone failed.");

                var prepare = typeof(RunnerSessionCoordinator).GetMethod("PrepareBeforeRunGearAsync", BindingFlags.Instance | BindingFlags.NonPublic,
                    null, [typeof(CancellationToken)], null)!;
                var frameTask = (Task)prepare.Invoke(runtime.Coordinator, [CancellationToken.None])!;
                await frameTask;
                object frame = frameTask.GetType().GetProperty("Result")!.GetValue(frameTask)!;
                Type pageType = autosoft ? typeof(Sr5BeforeRunAutosoftPage) : typeof(Sr5BeforeRunWeaponSwapPage);
                var page = (NativePageBase)Activator.CreateInstance(pageType, BindingFlags.Instance | BindingFlags.NonPublic,
                    null, [runtime.Coordinator, frame, null], null)!;
                var navigation = new NavigationPage(page);
                string prefix = autosoft ? "drone-autosoft-" : "weapon-swap-";
                const string prior = "Prior runner-specific save feedback.";
                FieldInfo Field(string name) => pageType.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!;
                void Refresh() => pageType.GetMethod("Refresh", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, null);
                Button Reload() => IssuedElements(page).OfType<Button>().Single(b => b.AutomationId == prefix + "reload");
                bool Shows(string text) => IssuedElements(page).OfType<Label>().Any(l => l.Text == text);
                void AssertLoading()
                {
                    var spinner = IssuedElements(page).OfType<ActivityIndicator>().Single(x => x.AutomationId == prefix + "progress");
                    Require(spinner.IsRunning && !string.IsNullOrWhiteSpace(SemanticProperties.GetDescription(spinner))
                        && !IssuedElements(page).OfType<Picker>().Any() && !Shows(prior),
                        "A held inventory read needs accessible progress without old feedback or choices.");
                }

                try
                {
                    // Fail the ordinary appearance read, after the navigation frame was acquired.
                    Field("_message").SetValue(page, prior);
                    gear.FailNextRead = true;
                    int reads = gear.Reads;
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                    Require(gear.Reads == reads + 1 && Reload().IsEnabled && !Shows(prior)
                        && !IssuedElements(page).OfType<Label>().Any(l => l.Text?.Contains("Private test read detail") == true)
                        && !IssuedElements(page).OfType<Picker>().Any(),
                        "Initial read failure must stay on the page with a safe read-only retry.");
                    await ClickLoadout10819(ui, Reload());
                    Require(gear.Reads == reads + 2 && gear.Commits == 0 && IssuedElements(page).OfType<Picker>().Any(),
                        "One explicit retry must read once and restore the editor without a write.");

                    var saved = runtime.Coordinator.State;
                    Button StaleRevisionReload()
                    {
                        SetLoadoutState10819(runtime, LoadoutRevision10819(saved, saved.ContentRevision + 1, saved.SavedRevision + 1));
                        Refresh();
                        var reload = Reload();
                        Require(reload.IsEnabled, "Same-owner revision change lost its usable reload.");
                        SetLoadoutState10819(runtime, saved);
                        return reload;
                    }

                    Field("_message").SetValue(page, prior);
                    Button sameOwnerReload = StaleRevisionReload();
                    Require(Shows(prior), "Same-owner revision feedback was treated as a foreign runner.");
                    using (var held = gear.HoldNextRead())
                    {
                        reads = gear.Reads;
                        Task refresh = ui.BeginAsyncVoid(() => ((IButtonController)sameOwnerReload).SendClicked());
                        await held.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                        AssertLoading();
                        held.Release.Set();
                        await JoinIssuedPageAsync(refresh);
                        Require(gear.Reads == reads + 1 && gear.Commits == 0 && !(bool)Field("_working").GetValue(page)!
                            && !IssuedElements(page).OfType<ActivityIndicator>().Any() && IssuedElements(page).OfType<Picker>().Any(),
                            "Same-owner reload failed to restore choices or replayed a read/write.");
                    }

                    // Even the same runner cannot adopt a read of an older revision.
                    Button revisionRaceReload = StaleRevisionReload();
                    object revisionFrame = Field("_frame").GetValue(page)!;
                    using (var held = gear.HoldNextRead())
                    {
                        Task refresh = ui.BeginAsyncVoid(() => ((IButtonController)revisionRaceReload).SendClicked());
                        await held.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                        SetLoadoutState10819(runtime, LoadoutRevision10819(saved, saved.ContentRevision + 1, saved.SavedRevision + 1));
                        held.Release.Set();
                        await JoinIssuedPageAsync(refresh);
                        Require(ReferenceEquals(revisionFrame, Field("_frame").GetValue(page)) && Reload().IsEnabled
                            && !IssuedElements(page).OfType<Picker>().Any(), "A delayed read adopted an obsolete same-owner revision.");
                    }
                    SetLoadoutState10819(runtime, saved);
                    await ClickLoadout10819(ui, Reload());

                    // A late completion must not release a successor appearance's spinner.
                    Button lifetimeReload = StaleRevisionReload();
                    using (var oldRead = gear.HoldNextRead())
                    {
                        Task refresh = ui.BeginAsyncVoid(() => ((IButtonController)lifetimeReload).SendClicked());
                        await oldRead.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                        IssuedPageLifecycle(page, "OnDisappearing");
                        using var nextRead = gear.HoldNextRead();
                        IssuedPageLifecycle(page, "OnAppearing");
                        oldRead.Release.Set();
                        await nextRead.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                        await Task.Yield();
                        AssertLoading();
                        nextRead.Release.Set();
                        await JoinIssuedPageAsync(refresh);
                        Require(!(bool)Field("_loading").GetValue(page)!, "Successor read left the page busy.");
                    }

                    foreach (bool changeOwner in new[] { false, true })
                    {
                        Button detachedReload = StaleRevisionReload();
                        Field("_message").SetValue(page, prior);
                        object beforeFrame = Field("_frame").GetValue(page)!;
                        using (var held = gear.HoldNextRead())
                        {
                            Task refresh = ui.BeginAsyncVoid(() => ((IButtonController)detachedReload).SendClicked());
                            await held.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                            AssertLoading();
                            if (changeOwner) owners.Set(ContactsOwnerB);
                            else SetLoadoutState10819(runtime, saved with { WorkspaceId = new CharacterWorkspaceId("other-runner") });
                            Require(!(bool)pageType.GetMethod("TryDeferCoordinatorRefresh", BindingFlags.Instance | BindingFlags.NonPublic)!
                                .Invoke(page, null)!, "Busy work must not defer concealment after an identity change.");
                            Refresh();
                            string guidance = Sr5CareerFlowStrings.Text("The runner or account changed. Return to Before the run and reopen gear.");
                            Require(Shows(guidance) && !Shows(prior) && Field("_message").GetValue(page) is null
                                && !IssuedElements(page).OfType<Picker>().Any() && !IssuedElements(page).OfType<Button>().Any(),
                                "Foreign runner/account retained feedback, choices, or an unusable reload.");
                            reads = gear.Reads;
                            held.Release.Set();
                            await JoinIssuedPageAsync(refresh);
                            Require(ReferenceEquals(beforeFrame, Field("_frame").GetValue(page)) && Shows(guidance) && !Shows(prior),
                                "A delayed read published into a switched owner/runner.");
                        }
                        await ClickLoadout10819(ui, detachedReload);
                        Require(gear.Reads == reads && gear.Commits == 0, "Detached reload read or wrote for another identity.");
                        if (changeOwner)
                        {
                            owners.Set(ContactsOwnerA);
                            await HydrateJournalAccountRuntimeAsync(runtime, owners, 1);
                        }
                        else SetLoadoutState10819(runtime, saved);
                        await ClickLoadout10819(ui, detachedReload);
                        Refresh();
                        Require(gear.Reads == reads && gear.Commits == 0 && !Shows(prior),
                            "Returning to the original identity revived detached work or old feedback.");
                    }
                    RequireSameRewardDocument(original, store.Get(ContactsOwnerA, runtime.Id).Value!);
                    Console.WriteLine("PASS " + prefix + "read retry, accessible delayed progress, appearance custody, revision reload and identity concealment; no writes");
                }
                finally
                {
                    IssuedPageLifecycle(page, "OnDisappearing");
                    GC.KeepAlive(navigation);
                }
            }
        });
        ui.AssertHealthy();
    }

    public static async Task RunLoadoutRevisionRefresh10819Async(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            using var gear = new LoadoutGear10819();
            await using var runtime = new NativeRewardRuntime(contentRoot, beforeRunGearService: gear, retainedRuleSources: true);
            gear.Inner = runtime.Services.GetRequiredService<ICharacterCareerGearEquipmentService>();
            await runtime.Coordinator.InitializeAsync();
            await runtime.LoadRunnerAsync(LoadoutRunnerXml10819);
            await runtime.Coordinator.SwitchWorkspaceAsync(runtime.Coordinator.State.OpenWorkspaces.Single(x => x.Id == runtime.Id));
            var (page, navigation, parentNavigation) = await LoadoutPage10819(runtime, ui, initialRead: gear);
            try
            {
                Require(LoadoutVisible10819(page, "save") && !LoadoutField10819<bool>(page, "_working"),
                    "Normal appearance did not finish with the real preset editor; reads=" + gear.Reads + "; read=" + gear.LastRead
                    + "; " + string.Join("|", IssuedElements(page).OfType<Label>().Select(x => x.Text)));
                await ReviewLoadout10819(page, ui, "Original draft");
                Button oldConfirm = LoadoutButton10819(page, "confirm");
                var review = LoadoutField10819<object>(page, "_review");

                // Advance the same saved runner using another real Core transaction.
                var reward = await runtime.PrepareRewardAsync();
                await reward.ConfirmAsync();
                var original = new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!;
                LoadoutRefresh10819(page);
                Require(!LoadoutVisible10819(page, "confirm") && LoadoutField10819<object?>(page, "_review") is null,
                    "A same-runner revision change retained its old review.");
                Require(LoadoutVisible10819(page, "refresh"), "REGRESSION: same-runner revision change has no refresh action.");
                await ClickLoadout10819(ui, oldConfirm);
                Require(gear.Commits == 0, "Detached stale confirm committed.");

                foreach (string culture in new[] { "en", "de", "es" })
                {
                    var prior = CultureInfo.CurrentUICulture;
                    try
                    {
                        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
                        LoadoutRefresh10819(page);
                        var message = IssuedElements(page).OfType<Label>().Single(x => x.AutomationId == "loadouts2510-revision-changed");
                        var button = LoadoutButton10819(page, "refresh");
                        Require(message.FontAutoScalingEnabled && button.FontAutoScalingEnabled
                            && button.MinimumHeightRequest >= 48 && button.MinimumWidthRequest >= 48
                            && button.HeightRequest < 0 && !string.IsNullOrWhiteSpace(SemanticProperties.GetDescription(button)),
                            "Refresh controls lost accessible native theme sizing/description.");
                        Require(button.Text == (culture == "de" ? "Presets neu laden"
                            : culture == "es" ? "Actualizar preajustes" : "Refresh presets"), "Refresh action is not localized: " + culture);
                        Require(culture == "en" || !message.Text!.StartsWith("This runner", StringComparison.Ordinal),
                            "Revision message is not localized: " + culture);
                    }
                    finally { CultureInfo.CurrentUICulture = prior; }
                }
                await ClickLoadout10819(ui, LoadoutButton10819(page, "refresh"));
                Require(LoadoutVisible10819(page, "save") && !LoadoutVisible10819(page, "confirm")
                    && LoadoutField10819<object?>(page, "_review") is null, "Refresh reused a review or failed to restore editor.");
                await ClickLoadout10819(ui, oldConfirm);
                Require(gear.Commits == 0, "Old confirmation became valid after refresh.");
                RequireSameRewardDocument(original, new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!);
                await ReviewLoadout10819(page, ui, "Fresh review");
                Require(!ReferenceEquals(review, LoadoutField10819<object>(page, "_review")), "Explicit new review was not created.");
                Console.WriteLine("PASS real Loadouts: normal entry/review, saved same-runner revision refresh, EN/DE/ES scalable 48dp controls; detached confirm cannot write.");

                // No repaint before this click: the handler itself must invalidate the review.
                Button unpaintedConfirm = LoadoutButton10819(page, "confirm");
                var savedState = runtime.Coordinator.State;
                SetLoadoutState10819(runtime, LoadoutRevision10819(savedState,
                    savedState.ContentRevision + 1, savedState.SavedRevision + 1));
                await ClickLoadout10819(ui, unpaintedConfirm);
                Require(LoadoutField10819<object?>(page, "_review") is null && LoadoutVisible10819(page, "refresh")
                    && gear.Commits == 0, "Retained confirm failed to invalidate a stale review before repaint.");
                SetLoadoutState10819(runtime, savedState);
                LoadoutRefresh10819(page);
                Require(!LoadoutVisible10819(page, "confirm"), "Old review resurrected after returning to saved revision.");

                // A completed read from an older revision must not win a refresh race.
                SetLoadoutState10819(runtime, LoadoutRevision10819(savedState,
                    savedState.ContentRevision + 1, savedState.SavedRevision + 1));
                LoadoutRefresh10819(page);
                // Return to actual persisted revision after showing the stale action.
                SetLoadoutState10819(runtime, savedState);
                using (var held = gear.HoldNextRead())
                {
                    Task refresh = ui.BeginAsyncVoid(() => ((IButtonController)LoadoutButton10819(page, "refresh")).SendClicked());
                    await held.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                    var progress = IssuedElements(page).OfType<ActivityIndicator>().Single(x => x.AutomationId == "loadouts2510-progress");
                    Require(progress.IsRunning && SemanticProperties.GetDescription(progress) == Sr5CareerFlowStrings.Text("Loading or saving…"),
                        "A pending preset read must show and announce its progress.");
                    int reads = gear.Reads;
                    SetLoadoutState10819(runtime, LoadoutRevision10819(savedState,
                        savedState.ContentRevision + 1, savedState.SavedRevision + 1));
                    held.Release.Set();
                    await JoinIssuedPageAsync(refresh);
                    Require(gear.Reads == reads && LoadoutVisible10819(page, "refresh") && !LoadoutVisible10819(page, "confirm")
                        && !LoadoutField10819<bool>(page, "_working"), "A refresh race published stale controls, retried, or left the page busy.");
                }
                SetLoadoutState10819(runtime, savedState);
                await ClickLoadout10819(ui, LoadoutButton10819(page, "refresh"));
                Console.WriteLine("PASS stale click before repaint and refresh race: review invalidated, stale read refused, no automatic read retry or mutation.");

                // Departure followed by a new appearance owns its own loading state.
                await ReviewLoadout10819(page, ui, "Leave and return");
                Button departedConfirm = LoadoutButton10819(page, "confirm");
                IssuedPageLifecycle(page, "OnDisappearing");
                Require(LoadoutField10819<string>(page, "_name") == ""
                    && LoadoutField10819<Guid?>(page, "_selected") is null
                    && LoadoutField10819<string?>(page, "_message") is null,
                    "Departure kept the previous appearance's preset draft or status.");
                var nextReward = await runtime.PrepareRewardAsync();
                await nextReward.ConfirmAsync();
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                Require(LoadoutVisible10819(page, "save") && !LoadoutVisible10819(page, "confirm")
                    && !LoadoutField10819<bool>(page, "_working"), "Reentry could not read the same runner's new revision.");
                await ClickLoadout10819(ui, departedConfirm);
                Require(gear.Commits == 0, "A departed appearance's confirm committed.");

                // Also depart during the actual refresh read and let old cleanup finish late.
                var current = runtime.Coordinator.State;
                SetLoadoutState10819(runtime, LoadoutRevision10819(current,
                    current.ContentRevision + 1, current.SavedRevision + 1));
                LoadoutRefresh10819(page);
                SetLoadoutState10819(runtime, current);
                using (var oldRead = gear.HoldNextRead())
                {
                    Task refresh = ui.BeginAsyncVoid(() => ((IButtonController)LoadoutButton10819(page, "refresh")).SendClicked());
                    await oldRead.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                    IssuedPageLifecycle(page, "OnDisappearing");
                    using var newRead = gear.HoldNextRead();
                    // The pump tracks both real async-void lifetimes under the pending callback.
                    IssuedPageLifecycle(page, "OnAppearing");
                    oldRead.Release.Set();
                    await newRead.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                    await Task.Yield();
                    Require(LoadoutField10819<bool>(page, "_working"), "Old appearance cleanup cleared the new appearance's busy state.");
                    newRead.Release.Set();
                    await JoinIssuedPageAsync(refresh);
                    Require(LoadoutVisible10819(page, "save") && !LoadoutVisible10819(page, "confirm")
                        && !LoadoutField10819<bool>(page, "_working"), "Late refresh crossed the appearance boundary.");
                }
                Console.WriteLine("PASS actual leave/reenter and canceled refresh: new revision reloads; old controls/completions cannot publish or clear current busy state.");

                // A lost reply after a real saved preset must retain the original operation.
                await ReviewLoadout10819(page, ui, "Unknown saved preset");
                Button unknownConfirm = LoadoutButton10819(page, "confirm");
                gear.HideLookup = true;
                gear.LoseCommitReply = true;
                await ClickLoadout10819(ui, unknownConfirm);
                Require(gear.LastResult?.Outcome == CharacterCareerGearEquipmentOutcome.Recorded,
                    "SETUP: the lost reply must follow an actual saved preset.");
                var firstCommand = gear.LastCommand!;
                Require(gear.Commits == 1 && LoadoutVisible10819(page, "check-original"), "Unknown saved outcome was not retained.");
                await runtime.Presenter.LoadAsync(runtime.Id, default);
                LoadoutRefresh10819(page);
                Require(LoadoutVisible10819(page, "refresh"), "Retained unknown outcome blocked safe same-runner revision refresh.");
                await ClickLoadout10819(ui, LoadoutButton10819(page, "refresh"));
                Require(LoadoutVisible10819(page, "check-original") && !LoadoutVisible10819(page, "save"),
                    "Refresh discarded unknown original operation or exposed new mutation.");
                IssuedPageLifecycle(page, "OnDisappearing");
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                Require(gear.Commits == 1 && LoadoutVisible10819(page, "check-original") && !LoadoutVisible10819(page, "save"),
                    "Reentry dropped or replayed the retained unknown operation.");
                await ClickLoadout10819(ui, unknownConfirm);
                await ClickLoadout10819(ui, LoadoutButton10819(page, "check-original"));
                Require(gear.Commits == 1 && LoadoutVisible10819(page, "check-original"), "Unknown outcome was replayed or dropped.");
                var afterSaved = new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!;
                gear.HideLookup = false;
                await ClickLoadout10819(ui, LoadoutButton10819(page, "check-original"));
                Require(gear.Commits == 1 && LoadoutVisible10819(page, "save") && !LoadoutVisible10819(page, "confirm"),
                    "Read-only reconciliation replayed or reused a review.");
                RequireSameRewardDocument(afterSaved, new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!);
                // Presenter loading is temporary unreadiness, not an owner/runner switch.
                var beforeBusy = runtime.Coordinator.State;
                long beforeBusyVersion = LoadoutField10819<long>(page, "_version");
                string? beforeBusyMessage = LoadoutField10819<string?>(page, "_message");
                Button beforeBusySave = LoadoutButton10819(page, "save");
                int beforeBusyReads = gear.Reads;
                SetLoadoutState10819(runtime, beforeBusy with { IsBusy = true });
                LoadoutRefresh10819(page);
                Require(LoadoutField10819<long>(page, "_version") == beforeBusyVersion
                    && LoadoutField10819<string?>(page, "_message") == beforeBusyMessage
                    && !LoadoutVisible10819(page, "save"),
                    "Same-identity presenter loading discarded completion state or exposed mutation controls.");
                await ClickLoadout10819(ui, beforeBusySave);
                Require(gear.Reads == beforeBusyReads && gear.Commits == 1,
                    "A callback issued before presenter loading performed a read or write while busy.");
                SetLoadoutState10819(runtime, beforeBusy);
                LoadoutRefresh10819(page);
                await ReviewLoadout10819(page, ui, "Explicit successful preset");
                object secondReview = LoadoutField10819<object>(page, "_review");
                var secondCommand = (CharacterCareerGearEquipmentCommand)secondReview.GetType().GetProperty("Command")!.GetValue(secondReview)!;
                await ClickLoadout10819(ui, LoadoutButton10819(page, "confirm"));
                Require(gear.Commits == 2 && LoadoutVisible10819(page, "save") && !LoadoutVisible10819(page, "confirm"),
                    "A new explicit review/confirmation could not save normally: " + LoadoutFeedback10819(page));
                Require(gear.LastResult?.Outcome == CharacterCareerGearEquipmentOutcome.Recorded
                    && gear.LastCommand!.Request.OperationId == secondCommand.Request.OperationId
                    && secondCommand.Request.OperationId != firstCommand.Request.OperationId,
                    "The new confirmation must save a distinct operation, not merely return to the editor.");
                object savedFrame = LoadoutField10819<object>(page, "_frame");
                var savedSelection = (Sr5AfterRunRewardRunnerBinding)savedFrame.GetType().GetProperty("Selection")!.GetValue(savedFrame)!;
                Require(savedSelection.ContentRevision == runtime.Coordinator.State.ContentRevision
                    && savedSelection.SavedRevision == runtime.Coordinator.State.SavedRevision
                    && savedSelection.ContentRevision == secondCommand.Binding.ContentRevision + 1
                    && savedSelection.SavedRevision == secondCommand.Binding.SavedRevision + 1,
                    "The second saved operation did not automatically adopt its exact new saved revision.");
                Require(LoadoutField10819<string?>(page, "_message") == Sr5CareerFlowStrings.Text("Preset saved. Nuyen and Karma are unchanged.")
                    && LoadoutFeedback10819(page).Contains(Sr5CareerFlowStrings.Text("Preset saved. Nuyen and Karma are unchanged."), StringComparison.Ordinal)
                    && !LoadoutVisible10819(page, "refresh")
                    && !LoadoutField10819<bool>(page, "_working"),
                    "The second saved operation suppressed saved feedback or left a manual refresh/busy page.");
                Console.WriteLine("PASS real saved preset/lost reply: refresh retains original, checks only look up; no duplicate save; fresh explicit review/confirm succeeds with saved feedback and the exact new revision.");

                // Retain an actual refresh action across a selected-runner change.
                string savedFeedback = LoadoutField10819<string>(page, "_message");
                Require(!string.IsNullOrEmpty(savedFeedback) && IssuedElements(page).OfType<Label>().Any(x => x.Text == savedFeedback),
                    "The current runner should see the result of saving the equipment preset.");
                await ReviewLoadout10819(page, ui, "Runner switch draft");
                Button wrongRunnerConfirm = LoadoutButton10819(page, "confirm");
                var beforeSwitch = runtime.Coordinator.State;
                SetLoadoutState10819(runtime, LoadoutRevision10819(beforeSwitch,
                    beforeSwitch.ContentRevision + 1, beforeSwitch.SavedRevision + 1));
                LoadoutRefresh10819(page);
                Button switchedRefresh = LoadoutButton10819(page, "refresh");
                var foreign = new CharacterWorkspaceId("different-runner-10819");
                SetLoadoutState10819(runtime, beforeSwitch with { WorkspaceId = foreign,
                    Session = beforeSwitch.Session with { ActiveWorkspaceId = foreign,
                        OpenWorkspaces = beforeSwitch.Session.OpenWorkspaces.Select(w => w.Id == runtime.Id ? w with { Id = foreign } : w).ToArray() } });
                int beforeReads = gear.Reads;
                await ClickLoadout10819(ui, switchedRefresh);
                await ClickLoadout10819(ui, wrongRunnerConfirm);
                Require(IssuedElements(page).OfType<Label>().All(x => x.Text != savedFeedback)
                    && LoadoutField10819<string?>(page, "_message") is null
                    && LoadoutField10819<string>(page, "_name") == ""
                    && LoadoutField10819<Guid?>(page, "_selected") is null,
                    "Switching runners kept the previous runner's preset feedback or draft.");
                Require(gear.Reads == beforeReads && gear.Commits == 2
                    && !LoadoutVisible10819(page, "refresh") && !LoadoutVisible10819(page, "save"),
                    "A retained read-only refresh crossed the selected-runner boundary.");
                SetLoadoutState10819(runtime, beforeSwitch);
                await ClickLoadout10819(ui, switchedRefresh);
                Require(gear.Reads == beforeReads, "A switch-invalidated refresh resurrected after returning.");
                Console.WriteLine("PASS wrong selected runner: retained refresh denied without reads or writes and cannot resurrect after return.");
            }
            finally
            {
                IssuedPageLifecycle(page, "OnDisappearing");
                GC.KeepAlive(navigation); GC.KeepAlive(parentNavigation);
            }
        });
        await ui.RunAsync(async () => await WrongLoadoutOwner10819(contentRoot, ui));
        ui.AssertHealthy();
    }

    private static async Task WrongLoadoutOwner10819(string contentRoot, IssuedPageUiContext ui)
    {
        using var account = new ActualAccountFixture();
        var owners = new ControlledLinkedOwner();
        owners.Set(ContactsOwnerA);
        using var gear = new LoadoutGear10819();
        await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners, beforeRunGearService: gear,
            retainedRuleSources: true, accountService: account.Account);
        gear.Inner = runtime.Services.GetRequiredService<ICharacterCareerGearEquipmentService>();
        await runtime.Coordinator.InitializeAsync();
        await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
        await runtime.LoadRunnerAsync(LoadoutRunnerXml10819);
        var store = new FileWorkspaceStore(runtime.StateDirectory);
        var original = store.Get(ContactsOwnerA, runtime.Id).Value!;
        Require(store.CreateWorkspaceDocument(ContactsOwnerB, runtime.Id, original.Document).Success
            && store.SaveCheckpoint(ContactsOwnerB, runtime.Id, 1).Success, "SETUP: owner B same-ID fixture clone failed.");
        await ActivateSavedOwnedRuntimeAsync(runtime, owners, 1);
        var (page, navigation, parentNavigation) = await LoadoutPage10819(runtime, ui);
        try
        {
            await ReviewLoadout10819(page, ui, "Wrong owner draft");
            Button confirm = LoadoutButton10819(page, "confirm");
            var state = runtime.Coordinator.State;
            SetLoadoutState10819(runtime, LoadoutRevision10819(state, state.ContentRevision + 1, state.SavedRevision + 1));
            LoadoutRefresh10819(page);
            Button refresh = LoadoutButton10819(page, "refresh");
            owners.Set(ContactsOwnerB);
            int reads = gear.Reads;
            await ClickLoadout10819(ui, refresh);
            await ClickLoadout10819(ui, confirm);
            Require(LoadoutField10819<string>(page, "_name") == "" && LoadoutField10819<string?>(page, "_message") is null,
                "Switching accounts kept the previous account's preset draft or status.");
            Require(gear.Reads == reads && gear.Commits == 0 && !LoadoutVisible10819(page, "refresh")
                && !LoadoutVisible10819(page, "save"), "Refresh or old confirm crossed the actual owner boundary.");
            owners.Set(ContactsOwnerA);
            await ActivateSavedOwnedRuntimeAsync(runtime, owners, 1);
            await ClickLoadout10819(ui, refresh);
            LoadoutRefresh10819(page);
            Require(gear.Reads == reads && gear.Commits == 0 && !LoadoutVisible10819(page, "refresh"),
                "A-B-A owner epoch reused the old page's read authority.");
            Console.WriteLine("PASS actual wrong owner and A-B-A epoch: retained refresh/confirm denied; original page remains closed.");
            Require(!account.Account.Snapshot.IsLinked && account.Requests == 0,
                "Offline loadout fixture unexpectedly accessed account transport.");
        }
        finally
        {
            IssuedPageLifecycle(page, "OnDisappearing");
            GC.KeepAlive(navigation); GC.KeepAlive(parentNavigation);
        }
    }

    private static async Task<(NativePageBase Page, NavigationPage Navigation, NavigationPage Parent)> LoadoutPage10819(
        NativeRewardRuntime runtime, IssuedPageUiContext ui, bool ownedGear = false, LoadoutGear10819? initialRead = null)
    {
        var entry = typeof(RunnerSessionCoordinator).GetMethod("CaptureBeforeRunEntry", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(runtime.Coordinator, null)!;
        var parent = new Sr5TableWizardPage(runtime.Coordinator, Sr5TableWizardLane.BeforeRun);
        var parentNavigation = new NavigationPage(parent);
        await (Task)typeof(Sr5TableWizardPage).GetMethod("LoadBeforeRunConditionMonitorAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(parent, [entry, 0L, CancellationToken.None])!;
        object frame = typeof(Sr5TableWizardPage).GetField("_beforeRunGear", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(parent)!;
        Type pageType = ownedGear ? typeof(Sr5BeforeRunGearPage) : typeof(Sr5BeforeRunLoadoutsPage);
        object?[] arguments = ownedGear ? [runtime.Coordinator, frame, null, false] : [runtime.Coordinator, frame];
        var page = (NativePageBase)Activator.CreateInstance(pageType,
            BindingFlags.Instance | BindingFlags.NonPublic, null, arguments, null)!;
        var navigation = new NavigationPage(page);
        using var held = initialRead?.HoldNextRead();
        Task appearing = ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
        if (held is not null)
        {
            try
            {
                await held.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                var indicators = IssuedElements(page).OfType<ActivityIndicator>().ToArray();
                Require(indicators.Length == 1 && indicators[0].AutomationId == "loadouts2510-progress"
                    && indicators[0].IsRunning && !string.IsNullOrWhiteSpace(SemanticProperties.GetDescription(indicators[0]))
                    && !LoadoutVisible10819(page, "save"), "Initial unloaded presets need exactly one accessible busy indicator.");
            }
            finally { held.Release.Set(); }
        }
        await JoinIssuedPageAsync(appearing);
        if (ownedGear)
            await (Task)typeof(Sr5BeforeRunGearPage).GetMethod("CompleteInitialNavigationAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, null)!;
        return (page, navigation, parentNavigation);
    }

    // Gear authority requires the saved hierarchy, including its empty root.
    private const string LoadoutRunnerXml10819 = """
        <character><name>Loadout refresh fixture</name><gameedition>SR5</gameedition>
        <settings>223a11ff-80e0-428b-89a9-6ef1c243b8b6</settings><metatype>Human</metatype>
        <buildmethod>Priority</buildmethod><createdversion>5.225.0</createdversion><appversion>5.225.0</appversion>
        <created>True</created><karma>30</karma><nuyen>1000</nuyen><streetcred>10</streetcred>
        <notoriety>4</notoriety><publicawareness>6</publicawareness><burntstreetcred>0</burntstreetcred><improvements/>
        <physicalcm>10</physicalcm><physicalcmoverflow>3</physicalcmoverflow><physicalcmfilled>2</physicalcmfilled>
        <stuncm>10</stuncm><stuncmfilled>4</stuncmfilled><contacts/><expenses/><gears/>
        <notes>Preserve unrelated loadout fixture data</notes></character>
        """;

    private static T LoadoutField10819<T>(NativePageBase page, string field)
        => (T)typeof(Sr5BeforeRunLoadoutsPage).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!;
    private static string LoadoutFeedback10819(NativePageBase page)
        => string.Join("|", IssuedElements(page).OfType<Label>().Select(x => x.Text));
    private static void LoadoutRefresh10819(NativePageBase page)
        => typeof(Sr5BeforeRunLoadoutsPage).GetMethod("Refresh", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, null);
    private static void SetLoadoutState10819(NativeRewardRuntime runtime, CharacterOverviewState state)
        => typeof(CharacterOverviewPresenter).GetProperty("State")!.SetValue(runtime.Presenter, state);
    private static CharacterOverviewState LoadoutRevision10819(CharacterOverviewState state, long content, long saved)
        => state with { Session = state.Session with { OpenWorkspaces = state.Session.OpenWorkspaces
            .Select(w => w.Id == state.WorkspaceId ? w with { ContentRevision = content, SavedRevision = saved } : w).ToArray() } };
    private static bool LoadoutVisible10819(NativePageBase page, string suffix)
        => IssuedElements(page).Any(x => x.AutomationId == "loadouts2510-" + suffix);
    private static Button LoadoutButton10819(NativePageBase page, string suffix)
        => IssuedElements(page).OfType<Button>().Single(x => x.AutomationId == "loadouts2510-" + suffix);
    private static async Task ClickLoadout10819(IssuedPageUiContext ui, Button button)
    {
        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked()));
        await ui.DrainDispatchedAsyncVoidAsync();
    }
    private static async Task ReviewLoadout10819(NativePageBase page, IssuedPageUiContext ui, string name)
    {
        IssuedElements(page).OfType<Entry>().Single(x => x.AutomationId == "loadouts2510-name").Text = name;
        await ClickLoadout10819(ui, LoadoutButton10819(page, "save"));
        Require(LoadoutVisible10819(page, "confirm"), "A real explicit preset review was unavailable: "
            + string.Join("|", IssuedElements(page).OfType<Label>().Select(x => x.Text)));
    }

    private sealed class LoadoutReadGate10819 : IDisposable
    {
        public readonly TaskCompletionSource Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly ManualResetEventSlim Release = new();
        public void Dispose() { Release.Set(); Release.Dispose(); }
    }

    private sealed class LoadoutGear10819 : ICharacterCareerGearEquipmentService, IDisposable
    {
        public ICharacterCareerGearEquipmentService Inner = null!;
        public int Reads, Previews, Commits, Lookups;
        public CharacterCareerGearEquipmentCommand? LastCommand;
        public CharacterCareerGearEquipmentResult? LastResult;
        public string LastRead = "";
        public bool HideLookup, LoseCommitReply, FailNextRead, ReverseNodes;
        private LoadoutReadGate10819? _next;
        private LoadoutReadGate10819? _nextPreview, _nextCommit, _nextLookup;
        public LoadoutReadGate10819 HoldNextPreview() => Hold(ref _nextPreview);
        public LoadoutReadGate10819 HoldNextCommit() => Hold(ref _nextCommit);
        public LoadoutReadGate10819 HoldNextLookup() => Hold(ref _nextLookup);
        private static LoadoutReadGate10819 Hold(ref LoadoutReadGate10819? next)
        {
            var gate = new LoadoutReadGate10819();
            Require(Interlocked.CompareExchange(ref next, gate, null) is null, "SETUP: overlapping held action.");
            return gate;
        }
        private static void WaitForAction(ref LoadoutReadGate10819? next)
        {
            var gate = Interlocked.Exchange(ref next, null);
            if (gate is null) return;
            gate.Entered.TrySetResult();
            if (!gate.Release.Wait(TimeSpan.FromSeconds(30))) throw new TimeoutException("Held test action was not released.");
        }
        public LoadoutReadGate10819 HoldNextRead()
        {
            var gate = new LoadoutReadGate10819();
            Require(Interlocked.CompareExchange(ref _next, gate, null) is null, "SETUP: overlapping held read.");
            return gate;
        }
        public CharacterCareerGearEquipmentReadResult Read(OwnerContextStamp owner, CharacterWorkspaceId workspace)
            => Read(owner, workspace, CancellationToken.None);
        public CharacterCareerGearEquipmentReadResult Read(OwnerContextStamp owner, CharacterWorkspaceId workspace, CancellationToken token)
        {
            Interlocked.Increment(ref Reads);
            if (FailNextRead) { FailNextRead = false; throw new IOException("Private test read detail"); }
            var result = Inner.Read(owner, workspace, token);
            LastRead = result.Outcome + "/" + result.Error;
            var gate = Interlocked.Exchange(ref _next, null);
            if (gate is not null)
            {
                gate.Entered.TrySetResult();
                if (!gate.Release.Wait(TimeSpan.FromSeconds(30))) throw new TimeoutException("Held test read was not released.");
            }
            return ReverseNodes && result.Catalog is { } catalog
                ? result with { Catalog = catalog with { Nodes = catalog.Nodes.Reverse().ToArray() } } : result;
        }
        public CharacterCareerGearEquipmentPreviewResult Preview(OwnerContextStamp owner,
            CharacterCareerGearEquipmentBinding binding, CharacterCareerGearEquipmentRequest request)
        {
            Interlocked.Increment(ref Previews);
            WaitForAction(ref _nextPreview);
            return Inner.Preview(owner, binding, request);
        }
        public CharacterCareerGearEquipmentResult Commit(OwnerContextStamp owner, CharacterCareerGearEquipmentCommand command,
            CancellationToken token = default)
        {
            Interlocked.Increment(ref Commits);
            WaitForAction(ref _nextCommit);
            LastCommand = command;
            LastResult = null;
            var result = Inner.Commit(owner, command, token);
            LastResult = result;
            if (LoseCommitReply) { LoseCommitReply = false; throw new IOException("Simulated lost reply after actual saved preset."); }
            return result;
        }
        public CharacterCareerGearEquipmentResult CancelUnadmittedOriginal(OwnerContextStamp owner,
            CharacterCareerGearEquipmentCommand command, CancellationToken token = default)
            => Inner.CancelUnadmittedOriginal(owner, command, token);
        public CharacterCareerGearEquipmentResult Lookup(OwnerContextStamp owner, string originalOwnerId, bool trustedLocalOwner,
            CharacterWorkspaceId workspace, Guid operationId, string commandDigest, string incarnationId, string slotGeneration)
        {
            Interlocked.Increment(ref Lookups);
            WaitForAction(ref _nextLookup);
            return HideLookup ? new(CharacterCareerGearEquipmentOutcome.Unavailable)
                : Inner.Lookup(owner, originalOwnerId, trustedLocalOwner, workspace, operationId, commandDigest, incarnationId, slotGeneration);
        }
        public void Dispose()
        {
            Interlocked.Exchange(ref _next, null)?.Release.Set();
            Interlocked.Exchange(ref _nextPreview, null)?.Release.Set();
            Interlocked.Exchange(ref _nextCommit, null)?.Release.Set();
            Interlocked.Exchange(ref _nextLookup, null)?.Release.Set();
        }
    }
}
