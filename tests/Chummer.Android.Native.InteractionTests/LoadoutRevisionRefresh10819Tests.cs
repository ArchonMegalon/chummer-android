using System.Globalization;
using System.Reflection;
using Chummer.Android.Native;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Owners;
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
                object beforeRaceFrame = LoadoutField10819<object>(page, "_frame");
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
                        && !LoadoutVisible10819(page, "save") && !LoadoutVisible10819(page, "reload")
                        && LoadoutField10819<object?>(page, "_review") is null
                        && ReferenceEquals(beforeRaceFrame, LoadoutField10819<object>(page, "_frame"))
                        && !LoadoutField10819<bool>(page, "_working"),
                        "A refresh race published stale controls, retried, or left the page busy. "
                        + $"Reads={gear.Reads}/{reads}; refresh={LoadoutVisible10819(page, "refresh")}; "
                        + $"reload={LoadoutVisible10819(page, "reload")}; working={LoadoutField10819<bool>(page, "_working")}; "
                        + LoadoutFeedback10819(page));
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
                var beforeBusyName = IssuedElements(page).OfType<Entry>().Single(x => x.AutomationId == "loadouts2510-name");
                var beforeBusyPicker = IssuedElements(page).OfType<Picker>().Single(x => x.AutomationId == "loadouts2510-presets");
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
                // The editor has returned on the same saved revision. Detached controls cannot act again.
                var liveName = IssuedElements(page).OfType<Entry>().Single(x => x.AutomationId == "loadouts2510-name");
                liveName.Text = "Current draft";
                int previewsBeforeDetached = gear.Previews;
                beforeBusyName.Text = "Detached draft";
                Require(LoadoutField10819<string>(page, "_name") == "Current draft",
                    "A detached text event replaced the displayed preset draft.");
                beforeBusyPicker.SelectedIndex = 0;
                Require(LoadoutField10819<Guid?>(page, "_selected") is null
                    && LoadoutField10819<string>(page, "_name") == "Current draft",
                    "A detached selection replaced the current preset or draft.");
                await ClickLoadout10819(ui, beforeBusySave);
                Require(gear.Previews == previewsBeforeDetached && gear.Reads == beforeBusyReads
                    && gear.Commits == 1 && LoadoutVisible10819(page, "save") && !LoadoutVisible10819(page, "confirm"),
                    "A detached action opened a preview after the presenter became ready.");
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
        await ui.RunAsync(async () => await QueuedLoadoutReview10819(contentRoot));
        await ui.RunAsync(async () => await WrongLoadoutOwner10819(contentRoot, ui));
        await ui.RunAsync(async () => await DuplicateLoadoutNames10819(contentRoot, ui));
        await ui.RunAsync(async () => await DuplicateLoadoutGear10819(contentRoot, ui));
        await ui.RunAsync(async () => await FailedLoadoutReads10819(contentRoot, ui));
        ui.AssertHealthy();
    }

    private static async Task QueuedLoadoutReview10819(string contentRoot)
    {
        using var account = new ActualAccountFixture();
        using var gear = new LoadoutGear10819();
        await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: account.Owner,
            accountService: account.Account, beforeRunGearService: gear, retainedRuleSources: true);
        gear.Inner = runtime.Services.GetRequiredService<ICharacterCareerGearEquipmentService>();
        await runtime.Coordinator.InitializeAsync();
        await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
        await runtime.LoadRunnerAsync(LoadoutRunnerXml10819);
        await runtime.Coordinator.SwitchWorkspaceAsync(runtime.Coordinator.State.OpenWorkspaces.Single(x => x.Id == runtime.Id));
        var owner = account.Owner.Capture();
        Require(owner.Owner == OwnerScope.LocalSingleUser, "SETUP: queued review requires the actual device-local owner.");
        RequireNativeAccountDisplay(runtime, account, owner, runtime.Id, "before queued preset review");
        var prepare = typeof(RunnerSessionCoordinator).GetMethod("PrepareBeforeRunGearAsync",
            BindingFlags.Instance | BindingFlags.NonPublic, null, [typeof(CancellationToken)], null)!;
        var prepared = (Task)prepare.Invoke(runtime.Coordinator, [CancellationToken.None])!;
        await prepared;
        object frame = prepared.GetType().GetProperty("Result")!.GetValue(prepared)!;
        var review = typeof(RunnerSessionCoordinator).GetMethod("ReviewBeforeRunLoadoutAsync",
            BindingFlags.Instance | BindingFlags.NonPublic)!;
        var original = new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!;
        int uiThread = Environment.CurrentManagedThreadId;
        foreach (bool cancel in new[] { false, true })
        {
            using var cancellation = new CancellationTokenSource();
            var selection = new CharacterCareerLoadoutSelection(CharacterCareerLoadoutAction.Save, Guid.NewGuid(), "Queued preset");
            int reads = gear.Reads, previews = gear.Previews;
            Task pending;
            using var started = new ManualResetEventSlim();
            using var returned = new ManualResetEventSlim();
            gear.ReviewReadStarted = started;
            gear.ReviewReadReturned = returned;
            bool waited;
            Require(account.Owner.TryAcquire(owner, out var held), "SETUP: current Android owner lease unavailable.");
            using (held)
            {
                // Invoke on the issued UI context; no await spans this thread-bound lease.
                pending = (Task)review.Invoke(runtime.Coordinator, [frame, selection, cancellation.Token])!;
                // Observe the actual service boundary, not a continuation waiting on this UI thread.
                waited = started.Wait(TimeSpan.FromSeconds(5))
                    && !returned.Wait(TimeSpan.FromMilliseconds(300));
                Require(held!.Stamp == owner && account.Owner.Capture() == owner,
                    "Credential contention changed the current Android owner.");
                if (cancel) cancellation.Cancel();
            }
            bool canceled = false;
            try { await pending.WaitAsync(TimeSpan.FromSeconds(10)); }
            catch (OperationCanceledException) when (cancel && cancellation.IsCancellationRequested) { canceled = true; }
            gear.ReviewReadStarted = gear.ReviewReadReturned = null;
            Require(waited && gear.Reads == reads + 1 && gear.LastReadThread != uiThread && gear.LastReadOwner == owner,
                "Preset review did not wait off the UI thread for the actual busy Android credential gate.");
            Require(canceled == cancel && account.Owner.Capture() == owner && gear.Commits == 0,
                "Queued review ignored cancellation, changed owner, or committed without explicit confirmation.");
            if (cancel)
                Require(gear.Previews == previews, "A canceled staged preset review reached preview.");
            else
            {
                object result = pending.GetType().GetProperty("Result")!.GetValue(pending)!;
                var command = (CharacterCareerGearEquipmentCommand?)result.GetType().GetProperty("Command")!.GetValue(result);
                Require(command?.Loadout is not null && command.Loadout.Selection.PresetId == selection.PresetId
                    && command.Binding.WorkspaceId == runtime.Id
                    && CharacterCareerGearEquipmentTransaction.MatchesOwner(owner.Owner, command.Binding)
                    && gear.Previews == previews + 1 && gear.LastPreviewThread != uiThread && gear.LastPreviewOwner == owner,
                    "Released credential gate did not yield a real current-owner preset command awaiting confirmation.");
            }
            RequireSameRewardDocument(original, new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!);
        }
        Require(account.Requests == 0, "Device-local preset review queried the account transport.");
        Console.WriteLine("PASS actual Android credential contention: preset review waits off UI, returns a current-owner command without committing, and refuses a canceled review.");
    }

    private static async Task FailedLoadoutReads10819(string contentRoot, IssuedPageUiContext ui)
    {
        using var gear = new LoadoutGear10819();
        await using var runtime = new NativeRewardRuntime(contentRoot, beforeRunGearService: gear, retainedRuleSources: true);
        gear.Inner = runtime.Services.GetRequiredService<ICharacterCareerGearEquipmentService>();
        await runtime.Coordinator.InitializeAsync();
        await runtime.LoadRunnerAsync(LoadoutRunnerXml10819);
        await runtime.Coordinator.SwitchWorkspaceAsync(runtime.Coordinator.State.OpenWorkspaces.Single(x => x.Id == runtime.Id));
        var (page, navigation, parent) = await LoadoutPage10819(runtime, ui);
        Picker Picker() => IssuedElements(page).OfType<Picker>().Single(p => p.AutomationId == "loadouts2510-presets");
        Entry Name() => IssuedElements(page).OfType<Entry>().Single(e => e.AutomationId == "loadouts2510-name");
        void RequireRecovery()
        {
            Require(LoadoutVisible10819(page, "reload") && LoadoutButton10819(page, "reload").IsEnabled
                && !LoadoutVisible10819(page, "save") && !LoadoutVisible10819(page, "confirm")
                && !LoadoutVisible10819(page, "presets") && !LoadoutField10819<bool>(page, "_working")
                && LoadoutField10819<object?>(page, "_review") is null
                && LoadoutField10819<string?>(page, "_message") is null,
                "A failed preset read retained its editor/review/result or lost the usable retry.");
            string feedback = LoadoutFeedback10819(page);
            Require(feedback.Contains(Sr5CareerFlowStrings.Text("Equipment could not be loaded. Reload the presets to try again."), StringComparison.Ordinal)
                && !feedback.Contains("Private test read detail", StringComparison.Ordinal)
                && !feedback.Contains(Sr5CareerFlowStrings.Text("Preset saved. Nuyen and Karma are unchanged."), StringComparison.Ordinal),
                "A failed preset read needs useful recovery text without old success or exception details.");
        }
        try
        {
            int priorReads = gear.Reads;
            Name().Text = "Carry502";
            gear.FailNextRead = true;
            await ClickLoadout10819(ui, LoadoutButton10819(page, "save"));
            Require(gear.Reads == priorReads + 1 && gear.Commits == 0 && gear.Previews == 0
                && LoadoutVisible10819(page, "reload") && !LoadoutVisible10819(page, "confirm")
                && !LoadoutVisible10819(page, "save")
                && LoadoutFeedback10819(page).Contains(Sr5CareerFlowStrings.Text(
                    "Couldn’t review this preset. Nothing was saved. Reload presets and try again."), StringComparison.Ordinal)
                && !LoadoutFeedback10819(page).Contains("Private test read detail", StringComparison.Ordinal),
                "A failed review must not silently reload, expose a stale confirmation or imply a save.");
            await ClickLoadout10819(ui, LoadoutButton10819(page, "reload"));
            Require(gear.Reads == priorReads + 2 && gear.Commits == 0 && gear.Previews == 0
                && Name().Text == "Carry502" && !LoadoutVisible10819(page, "confirm"),
                "Only an explicit reload may restore the draft, without saving or recreating a review.");

            foreach (string name in new[] { "First current preset", "Second current preset" })
            {
                await ReviewLoadout10819(page, ui, name);
                await ClickLoadout10819(ui, LoadoutButton10819(page, "confirm"));
                Require(gear.LastResult?.Outcome == CharacterCareerGearEquipmentOutcome.Recorded,
                    "SETUP: failed-read fixture could not save a real preset.");
            }
            Picker().SelectedIndex = 0;
            Guid? selected = LoadoutField10819<Guid?>(page, "_selected");
            Require(selected.HasValue, "SETUP: failed-read fixture has no selected preset.");
            var oldPicker = Picker();
            var oldName = Name();
            oldName.Text = "Keep this draft";
            var oldSave = LoadoutButton10819(page, "save");
            await ClickLoadout10819(ui, oldSave);
            var oldConfirm = LoadoutButton10819(page, "confirm");
            var reward = await runtime.PrepareRewardAsync();
            await reward.ConfirmAsync();
            var store = new FileWorkspaceStore(runtime.StateDirectory);
            var original = store.Get(runtime.Id).Value!;
            int commits = gear.Commits, previews = gear.Previews, reads = gear.Reads;

            LoadoutRefresh10819(page);
            var refresh = LoadoutButton10819(page, "refresh");
            gear.FailNextRead = true;
            await ClickLoadout10819(ui, refresh);
            RequireRecovery();
            Require(gear.Reads == reads + 1, "A failed explicit refresh retried its read automatically.");
            oldName.Text = "Detached draft";
            oldPicker.SelectedIndex = -1;
            await ClickLoadout10819(ui, oldSave);
            await ClickLoadout10819(ui, oldConfirm);
            Require(gear.Reads == reads + 1 && gear.Commits == commits && gear.Previews == previews
                && LoadoutField10819<Guid?>(page, "_selected") == selected
                && LoadoutField10819<string>(page, "_name") == "Keep this draft",
                "Detached preset controls changed the retained draft or performed work after a failed read.");

            gear.ReversePresets = true;
            await ClickLoadout10819(ui, LoadoutButton10819(page, "reload"));
            Require(gear.Reads == reads + 2 && LoadoutVisible10819(page, "save")
                && !LoadoutVisible10819(page, "confirm") && !LoadoutVisible10819(page, "reload")
                && Picker().SelectedIndex == 1 && LoadoutField10819<Guid?>(page, "_selected") == selected
                && Name().Text == "Keep this draft" && LoadoutField10819<string?>(page, "_message") is null,
                "Reload did not restore the freshly reordered catalog while preserving the same-context draft.");
            await ClickLoadout10819(ui, oldConfirm);
            Require(gear.Commits == commits, "Retry revived the original confirmation.");

            // Re-entry uses the same read path without an action handler to catch its exception.
            var departedName = Name();
            var departedSave = LoadoutButton10819(page, "save");
            IssuedPageLifecycle(page, "OnDisappearing");
            reads = gear.Reads;
            gear.FailNextRead = true;
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
            RequireRecovery();
            departedName.Text = "Departed draft";
            await ClickLoadout10819(ui, departedSave);
            Require(gear.Reads == reads + 1 && LoadoutField10819<string>(page, "_name") == ""
                && LoadoutField10819<Guid?>(page, "_selected") is null,
                "A failed appearance read retried automatically or revived a departed draft.");
            await ClickLoadout10819(ui, LoadoutButton10819(page, "reload"));
            Require(gear.Reads == reads + 2 && LoadoutVisible10819(page, "save") && Picker().ItemsSource!.Count == 2
                && !LoadoutField10819<bool>(page, "_working") && gear.Commits == commits && gear.Previews == previews,
                "Appearance retry failed to restore current presets or re-issued a mutation.");
            RequireSameRewardDocument(original, store.Get(runtime.Id).Value!);
            Console.WriteLine("PASS real Loadouts failed refresh/re-entry: useful retry, fresh catalog, same-context draft preserved; detached controls and reviews cannot write.");
        }
        finally
        {
            IssuedPageLifecycle(page, "OnDisappearing");
            GC.KeepAlive(navigation); GC.KeepAlive(parent);
        }
    }

    private static async Task DuplicateLoadoutGear10819(string contentRoot, IssuedPageUiContext ui)
    {
        const string firstId = "1b446ed5-a640-b523-aa8d-8eb276a0dca2";
        const string secondId = "5f0a3e02-888a-1568-f2fe-dacaaeec7dd6";
        const string uniqueId = "f2450b1c-1678-4f71-8a4c-a0f6ea7c4cba";
        string Gear(string id, string name) => $"""
            <gear><guid>{id}</guid><sourceid>c49a893a-d445-4aac-bec0-c8501cba4c2c</sourceid>
            <name>{name}</name><source>SR5</source><page>449</page><category>Survival Gear</category>
            <rating>0</rating><qty>3</qty><equipped>True</equipped><extra/><location/><notes/></gear>
            """;
        using var gear = new LoadoutGear10819();
        await using var runtime = new NativeRewardRuntime(contentRoot, beforeRunGearService: gear, retainedRuleSources: true);
        gear.Inner = runtime.Services.GetRequiredService<ICharacterCareerGearEquipmentService>();
        var priorCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
            await runtime.Coordinator.InitializeAsync();
            await runtime.LoadRunnerAsync(LoadoutRunnerXml10819.Replace("<gears/>", "<gears>"
                + Gear(secondId, "Medkit Supplies") + Gear(firstId, "Medkit Supplies")
                + Gear(uniqueId, "Flashlight") + "</gears>", StringComparison.Ordinal));
            await runtime.Coordinator.SwitchWorkspaceAsync(runtime.Coordinator.State.OpenWorkspaces.Single(x => x.Id == runtime.Id));
            var (page, navigation, parent) = await LoadoutPage10819(runtime, ui);
            try
            {
                string[] Rows() => IssuedElements(page).OfType<Label>().Select(label => label.Text ?? "")
                    .Where(text => text.StartsWith("Medkit Supplies", StringComparison.Ordinal)
                        || text.StartsWith("Flashlight", StringComparison.Ordinal)).ToArray();
                var initialRows = Rows();
                await ReviewLoadout10819(page, ui, "Field kit");
                await ClickLoadout10819(ui, LoadoutButton10819(page, "confirm"));
                Require(gear.LastResult?.Outcome == CharacterCareerGearEquipmentOutcome.Recorded,
                    "SETUP: saving the equipped copies failed.");
                Guid presetId = gear.LastCommand!.Loadout!.Selection.PresetId;

                IssuedPageLifecycle(page, "OnDisappearing");
                var (equipmentPage, equipmentNavigation, equipmentParent) = await LoadoutPage10819(runtime, ui, ownedGear: true);
                try
                {
                    var picker = IssuedElements(equipmentPage).OfType<Picker>().Single(p => p.AutomationId == "gear1946-chooser");
                    var options = picker.ItemsSource!.Cast<object>().ToArray();
                    CharacterGearEquipmentState Node(object option)
                        => (CharacterGearEquipmentState)option.GetType().GetProperty("Node")!.GetValue(option)!;
                    Require(initialRows.Length == options.Length && options.All(option => initialRows.Contains(
                        (string)option.GetType().GetProperty("Label")!.GetValue(option)! + ": equipped", StringComparer.Ordinal)),
                        "Loadout inventory rows must use the same visible duplicate labels as Gear, including the unchanged singleton.");
                    picker.SelectedIndex = Array.FindIndex(options, option => Node(option).Identity.GearPath.Last() == Guid.Parse(secondId));
                    Require(picker.SelectedIndex >= 0, "SETUP: the second gear copy was unavailable.");
                    Button EquipmentButton(string suffix) => IssuedElements(equipmentPage).OfType<Button>()
                        .Single(b => b.AutomationId == "gear1946-" + suffix);
                    await ClickLoadout10819(ui, EquipmentButton("review-no"));
                    await ClickLoadout10819(ui, EquipmentButton("confirm"));
                    Require(gear.LastResult?.Outcome == CharacterCareerGearEquipmentOutcome.Recorded
                        && gear.LastCommand!.Before!.Identity.GearPath.Last() == Guid.Parse(secondId),
                        "SETUP: changing the second copy's equipment failed.");
                }
                finally
                {
                    IssuedPageLifecycle(equipmentPage, "OnDisappearing");
                    GC.KeepAlive(equipmentNavigation); GC.KeepAlive(equipmentParent);
                }
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                await ReviewLoadout10819(page, ui, "Field kit");
                await ClickLoadout10819(ui, LoadoutButton10819(page, "confirm"));
                Require(gear.LastResult?.Outcome == CharacterCareerGearEquipmentOutcome.Recorded
                    && gear.LastCommand!.Loadout!.Selection.PresetId != presetId,
                    "SETUP: saving a second preset with one copy unequipped failed.");
                int writes = gear.Commits;
                foreach (var (culture, firstCopy, secondCopy) in new[]
                {
                    ("en-US", "Medkit Supplies (×3) · Copy 1 of 2", "Medkit Supplies (×3) · Copy 2 of 2"),
                    ("de-DE", "Medkit Supplies (×3) · Exemplar 1 von 2", "Medkit Supplies (×3) · Exemplar 2 von 2"),
                    ("es-ES", "Medkit Supplies (×3) · Copia 1 de 2", "Medkit Supplies (×3) · Copia 2 de 2")
                })
                {
                    CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
                    LoadoutRefresh10819(page);
                    var rows = Rows();
                    Require(rows.Length == 3 && rows.Contains(firstCopy + ": equipped", StringComparer.Ordinal)
                        && rows.Contains(secondCopy + ": unequipped", StringComparer.Ordinal)
                        && rows.Contains("Flashlight (×3): equipped", StringComparer.Ordinal),
                        culture + ": actual inventory rows must keep localized copy identities across an equipment change.");
                    gear.ReverseLoadoutInventory = !gear.ReverseLoadoutInventory;
                    await (Task)typeof(Sr5BeforeRunLoadoutsPage).GetMethod("ReloadAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
                        .Invoke(page, null)!;
                    LoadoutRefresh10819(page);
                    Require(Rows().SequenceEqual(rows.Reverse()),
                        culture + ": inventory refresh must preserve incoming row order without renumbering copies.");
                    var presets = IssuedElements(page).OfType<Picker>().Single(p => p.AutomationId == "loadouts2510-presets");
                    var choices = presets.ItemsSource!.Cast<object>().ToArray();
                    var labels = choices.Select(option => (string)option.GetType().GetProperty("Label")!.GetValue(option)!).ToArray();
                    Require(labels.Length == 2 && labels.Distinct(StringComparer.Ordinal).Count() == 2
                        && labels.All(label => label.Contains(secondCopy, StringComparison.Ordinal)),
                        culture + ": both preset choices must identify the copy whose state differs.");
                    presets.SelectedIndex = Array.FindIndex(choices, option =>
                        ((CharacterCareerLoadoutPreset)option.GetType().GetProperty("Preset")!.GetValue(option)!).Id == presetId);
                    await ClickLoadout10819(ui, LoadoutButton10819(page, "apply"));
                    var review = LoadoutField10819<object>(page, "_review");
                    var plan = ((CharacterCareerLoadoutReview)review.GetType().GetProperty("Review")!.GetValue(review)!).Plan!;
                    Require(plan.Changes.Count == 1 && plan.Changes[0].Before.Item.Equipped == false && plan.Changes[0].Equipped
                        && Rows().SequenceEqual(new[] { secondCopy + ": unequipped → equipped" })
                        && LoadoutVisible10819(page, "confirm") && gear.Commits == writes,
                        culture + ": applying a preset must review the same localized copy without submitting changes.");
                    Require(new[] { firstId, secondId, uniqueId }.All(id =>
                        !LoadoutFeedback10819(page).Contains(id, StringComparison.OrdinalIgnoreCase)
                        && !LoadoutFeedback10819(page).Contains(Guid.Parse(id).ToString("N"), StringComparison.OrdinalIgnoreCase)),
                        "Copy labels must not expose raw item identities.");
                    await ClickLoadout10819(ui, LoadoutButton10819(page, "cancel"));
                }
                Console.WriteLine("PASS loadout gear copies: actual inventory and review labels match Gear, localize, survive reordered refresh and equipment changes, and leave singletons unchanged.");
            }
            finally
            {
                IssuedPageLifecycle(page, "OnDisappearing");
                GC.KeepAlive(navigation); GC.KeepAlive(parent);
            }
        }
        finally { CultureInfo.CurrentUICulture = priorCulture; }
    }

    private static async Task DuplicateLoadoutNames10819(string contentRoot, IssuedPageUiContext ui)
    {
        using var gear = new LoadoutGear10819();
        await using var runtime = new NativeRewardRuntime(contentRoot, beforeRunGearService: gear, retainedRuleSources: true);
        gear.Inner = runtime.Services.GetRequiredService<ICharacterCareerGearEquipmentService>();
        await runtime.Coordinator.InitializeAsync();
        await runtime.LoadRunnerAsync(LoadoutRunnerXml10819.Replace("<gears/>", """
            <gears><gear><guid>1b446ed5-a640-b523-aa8d-8eb276a0dca2</guid>
            <sourceid>c49a893a-d445-4aac-bec0-c8501cba4c2c</sourceid><name>Medkit Supplies</name>
            <source>SR5</source><page>449</page><category>Survival Gear</category><rating>0</rating>
            <qty>3</qty><equipped>True</equipped><extra/><location/><notes/></gear>
            <gear><guid>b804c113-330c-4de7-8d5e-53aa9d92d108</guid>
            <sourceid>c49a893a-d445-4aac-bec0-c8501cba4c2c</sourceid><name>Flashlight</name>
            <source>SR5</source><page>449</page><category>Survival Gear</category><rating>0</rating>
            <qty>1</qty><equipped>True</equipped><extra/><location/><notes/></gear></gears>
            """, StringComparison.Ordinal));
        await runtime.Coordinator.SwitchWorkspaceAsync(runtime.Coordinator.State.OpenWorkspaces.Single(x => x.Id == runtime.Id));
        var (page, navigation, parent) = await LoadoutPage10819(runtime, ui);
        var priorCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
            Picker Picker() => IssuedElements(page).OfType<Picker>().Single(p => p.AutomationId == "loadouts2510-presets");
            object[] Options() => Picker().ItemsSource!.Cast<object>().ToArray();
            string Label(object option) => (string)option.GetType().GetProperty("Label")!.GetValue(option)!;
            CharacterCareerLoadoutPreset Preset(object option)
                => (CharacterCareerLoadoutPreset)option.GetType().GetProperty("Preset")!.GetValue(option)!;
            Entry Name() => IssuedElements(page).OfType<Entry>().Single(e => e.AutomationId == "loadouts2510-name");
            void Select(Guid id) => Picker().SelectedIndex = Array.FindIndex(Options(), o => Preset(o).Id == id);
            async Task<Guid> Save(string name)
            {
                await ReviewLoadout10819(page, ui, name);
                await ClickLoadout10819(ui, LoadoutButton10819(page, "confirm"));
                Require(gear.LastResult?.Outcome == CharacterCareerGearEquipmentOutcome.Recorded,
                    "SETUP: real duplicate preset save failed.");
                return gear.LastCommand!.Loadout!.Selection.PresetId;
            }
            async Task Reload()
            {
                await (Task)typeof(Sr5BeforeRunLoadoutsPage).GetMethod("ReloadAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(page, null)!;
                LoadoutRefresh10819(page);
            }

            string[] presetActions = ["apply", "rename", "delete"];
            void RequireFirstUseSelection()
            {
                var labels = IssuedElements(page).OfType<Label>().Select(l => l.Text).ToArray();
                Require(!LoadoutVisible10819(page, "presets")
                    && presetActions.All(action => !LoadoutVisible10819(page, action))
                    && !labels.Contains("Choose a preset") && !labels.Contains("Saved loadout preset")
                    && !labels.Contains("Selected preset") && !labels.Contains("No preset selected")
                    && !labels.Contains("Cost of preset changes") && !labels.Contains("Selected preset actions")
                    && !labels.Contains("Select a saved preset to apply, rename or delete it."),
                    "First use must omit empty choices, selected summary and dependent actions.");
                Require(Name().IsEnabled && LoadoutButton10819(page, "save").IsEnabled
                    && !LoadoutVisible10819(page, "confirm") && !LoadoutVisible10819(page, "cancel")
                    && labels.Contains("Current inventory (2)")
                    && labels.Any(text => text is not null && text.StartsWith("Medkit Supplies", StringComparison.Ordinal)
                        && text.EndsWith(": equipped", StringComparison.Ordinal))
                    && labels.Contains("Flashlight: equipped"),
                    "First use must keep the name, explicit save review and actual equipped inventory.");
            }

            LoadoutRefresh10819(page);
            RequireFirstUseSelection();
            var original = new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!;
            var firstUseName = Name();
            firstUseName.Text = "Run";
            var firstUseSave = LoadoutButton10819(page, "save");
            await ClickLoadout10819(ui, firstUseSave);
            var firstReview = LoadoutField10819<object>(page, "_review");
            var firstPlan = ((CharacterCareerLoadoutReview)firstReview.GetType().GetProperty("Review")!
                .GetValue(firstReview)!).Plan!;
            Require(firstPlan.Selection.Action == CharacterCareerLoadoutAction.Save
                && firstPlan.BeforePresets.Count == 0 && firstPlan.AfterPresets.Single().Name == "Run"
                && gear.Commits == 0 && LoadoutVisible10819(page, "confirm") && LoadoutVisible10819(page, "cancel"),
                "Saving the first preset must require explicit review and confirmation without submitting it.");
            var canceledFirstConfirm = LoadoutButton10819(page, "confirm");
            await ClickLoadout10819(ui, LoadoutButton10819(page, "cancel"));
            RequireFirstUseSelection();
            Require(Name().Text == "Run" && gear.Commits == 0,
                "Canceling the first preset review must keep the name without saving a preset.");
            RequireSameRewardDocument(original, new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!);

            Guid first = await Save("Run");
            Require(gear.Commits == 1 && Options().Length == 1 && Preset(Options()[0]).Id == first && Picker().SelectedIndex == -1
                && LoadoutField10819<Guid?>(page, "_selected") is null
                && presetActions.All(action => LoadoutVisible10819(page, action) && !LoadoutButton10819(page, action).IsEnabled)
                && IssuedElements(page).OfType<Label>().Any(l => l.Text == "Selected preset")
                && IssuedElements(page).OfType<Label>().Any(l => l.Text == "No preset selected"),
                "The first confirmed save must restore the picker, summary and actions awaiting selection.");
            Select(first);
            Require(Name().Text == "Run" && LoadoutField10819<Guid?>(page, "_selected") == first
                && presetActions.All(action => LoadoutButton10819(page, action).IsEnabled)
                && SemanticProperties.GetDescription(Picker())?.Contains("Run", StringComparison.Ordinal) == true
                && IssuedElements(page).OfType<Label>().Any(l => l.Text == "Run")
                && IssuedElements(page).OfType<Label>().Any(l => l.Text == "Current inventory (2)"),
                "Selecting the first saved preset must restore its editable name, summary and real actions alongside inventory.");
            int firstReads = gear.Reads, firstPreviews = gear.Previews, firstCommits = gear.Commits;
            firstUseName.Text = "Detached first-use draft";
            await ClickLoadout10819(ui, firstUseSave);
            await ClickLoadout10819(ui, canceledFirstConfirm);
            Require(gear.Reads == firstReads && gear.Previews == firstPreviews && gear.Commits == firstCommits
                && Name().Text == "Run" && LoadoutField10819<string>(page, "_name") == "Run"
                && LoadoutField10819<Guid?>(page, "_selected") == first
                && LoadoutField10819<object?>(page, "_review") is null && !LoadoutVisible10819(page, "confirm"),
                "Detached first-use fields, save and canceled confirm must not affect the saved-preset selection or perform work.");
            Console.WriteLine("PASS first loadout preset: focused inventory/name/save, explicit review/cancel/confirm, restored selection/actions and inert detached callbacks.");

            Guid selected = await Save("Run");
            Guid unique = await Save("Travel");
            Require(Preset(Options().Single(o => Preset(o).Id == first)).Items
                .SequenceEqual(Preset(Options().Single(o => Preset(o).Id == selected)).Items),
                "SETUP: the two same-name presets must have identical equipment.");

            // Save a third case-insensitive name match with a different real equipment state.
            IssuedPageLifecycle(page, "OnDisappearing");
            var (equipmentPage, equipmentNavigation, equipmentParent) = await LoadoutPage10819(runtime, ui, ownedGear: true);
            try
            {
                // Flashlight comes first alphabetically and stays equipped in all three presets.
                var items = IssuedElements(equipmentPage).OfType<Picker>().Single(p => p.AutomationId == "gear1946-chooser");
                var medkit = Guid.Parse("1b446ed5-a640-b523-aa8d-8eb276a0dca2");
                int selectedItem = Array.FindIndex(items.ItemsSource!.Cast<object>().ToArray(), option =>
                    ((CharacterGearEquipmentState)option.GetType().GetProperty("Node")!.GetValue(option)!).Identity.GearPath.Last() == medkit);
                Require(selectedItem >= 0, "SETUP: the medkit must appear in owned gear.");
                items.SelectedIndex = selectedItem;
                Button EquipmentButton(string suffix) => IssuedElements(equipmentPage).OfType<Button>()
                    .Single(b => b.AutomationId == "gear1946-" + suffix);
                await ClickLoadout10819(ui, EquipmentButton("review-no"));
                await ClickLoadout10819(ui, EquipmentButton("confirm"));
                Require(gear.LastResult?.Outcome == CharacterCareerGearEquipmentOutcome.Recorded,
                    "SETUP: real equipment change failed.");
            }
            finally
            {
                IssuedPageLifecycle(equipmentPage, "OnDisappearing");
                GC.KeepAlive(equipmentNavigation); GC.KeepAlive(equipmentParent);
            }
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
            Guid different = await Save("RUN");
            var identicalIds = new[] { first, selected }.OrderBy(id => id).ToArray();
            int writes = gear.Commits;
            foreach (var (culture, equipped, unequipped, ordinal) in new[]
            {
                ("en-US", "Equipped: Medkit Supplies (×3)", "Unequipped: Medkit Supplies (×3)", "Preset {0} of 2"),
                ("de-DE", "Ausgerüstet: Medkit Supplies (×3)", "Nicht ausgerüstet: Medkit Supplies (×3)", "Preset {0} von 2"),
                ("es-ES", "Equipado: Medkit Supplies (×3)", "Sin equipar: Medkit Supplies (×3)", "Preajuste {0} de 2")
            })
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
                LoadoutRefresh10819(page);
                Require(Picker().ItemDisplayBinding is Binding { Path: "Label" },
                    "The real native picker must display the disambiguated label.");
                var labels = Options().ToDictionary(o => Preset(o).Id, Label);
                Require(labels.Values.Distinct(StringComparer.OrdinalIgnoreCase).Count() == 4,
                    culture + ": all duplicate presets must be distinguishable before choosing an action.");
                for (int copy = 0; copy < identicalIds.Length; copy++)
                    Require(labels[identicalIds[copy]] == "Run · " + equipped + " · " + string.Format(ordinal, copy + 1),
                        culture + ": identical contents need an ID-ordered, localized ordinal.");
                Require(labels[different] == "RUN · " + unequipped && labels[unique] == "Travel",
                    culture + ": equipment cues must distinguish case-insensitive names and leave unique names unchanged.");
                Require(Options().All(o => !Label(o).Contains(Preset(o).Id.ToString(), StringComparison.OrdinalIgnoreCase)),
                    "Picker labels must not expose raw preset IDs.");
                Select(unique);
                Require(Name().Text == "Travel" && Label(Options()[Picker().SelectedIndex]) == "Travel",
                    "A unique preset must keep its exact visible and editable name.");
                Select(selected);
                Require(Name().Text == "Run" && LoadoutField10819<Guid?>(page, "_selected") == selected
                    && SemanticProperties.GetDescription(Picker())?.Contains(labels[selected], StringComparison.Ordinal) == true
                    && IssuedElements(page).OfType<Label>().Any(l => l.Text == labels[selected])
                    && Picker().FontAutoScalingEnabled && Picker().MinimumHeightRequest >= 48,
                    culture + ": selection, unchanged edit text and accessible summary must identify the same preset.");
                var previousOrder = Options().Select(o => Preset(o).Id).ToArray();
                gear.ReversePresets = !gear.ReversePresets;
                await Reload();
                Require(Options().Select(o => Preset(o).Id).SequenceEqual(previousOrder.Reverse())
                    && Options().All(o => Label(o) == labels[Preset(o).Id])
                    && Preset(Options()[Picker().SelectedIndex]).Id == selected && Name().Text == "Run",
                    "A reordered read must preserve every label and the original selected ID, not its old index.");
            }

            // Restore service ordering before Core preview comparison; selection still follows the ID.
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
            gear.ReversePresets = false;
            await Reload();
            string selectedLabel = Label(Options().Single(o => Preset(o).Id == selected));
            foreach (var (button, action) in new[]
            {
                ("rename", CharacterCareerLoadoutAction.Rename),
                ("delete", CharacterCareerLoadoutAction.Delete),
                ("apply", CharacterCareerLoadoutAction.Apply)
            })
            {
                if (action == CharacterCareerLoadoutAction.Rename) Name().Text = "Changed name";
                await ClickLoadout10819(ui, LoadoutButton10819(page, button));
                var review = LoadoutField10819<object>(page, "_review");
                var plan = ((CharacterCareerLoadoutReview)review.GetType().GetProperty("Review")!.GetValue(review)!).Plan!;
                Require(plan.Selection.PresetId == selected && plan.Selection.Action == action && gear.Commits == writes
                    && LoadoutVisible10819(page, "confirm") && LoadoutFeedback10819(page).Contains(selectedLabel, StringComparison.Ordinal),
                    "Review must name and target the actual selected duplicate, without submitting it.");
                if (action == CharacterCareerLoadoutAction.Rename)
                    Require(plan.Selection.Name == "Changed name" && plan.AfterPresets.Single(p => p.Id == selected).Name == "Changed name"
                        && plan.AfterPresets.Single(p => p.Id == first).Name == "Run",
                        "Rename must use actual edit text and leave the other same-name preset alone.");
                if (action == CharacterCareerLoadoutAction.Delete)
                    Require(plan.AfterPresets.All(p => p.Id != selected) && plan.AfterPresets.Any(p => p.Id == first),
                        "Delete must remove only the selected stable ID.");
                if (action == CharacterCareerLoadoutAction.Apply)
                {
                    Require(plan.Changes.Count == 1 && plan.Changes[0].Equipped,
                        "Apply must use the selected saved equipment state.");
                    await ClickLoadout10819(ui, LoadoutButton10819(page, "confirm"));
                    Require(gear.Commits == writes + 1 && gear.LastResult?.Outcome == CharacterCareerGearEquipmentOutcome.Recorded
                        && gear.LastCommand!.Loadout!.Selection.PresetId == selected,
                        "Confirmation must commit the selected duplicate's ID through the real service.");
                }
                else await ClickLoadout10819(ui, LoadoutButton10819(page, "cancel"));
            }
            Console.WriteLine("PASS duplicate loadout names: real saves, identical/different equipment, localized labels, reordered refresh, unchanged names and selected-ID review/commit.");
        }
        finally
        {
            CultureInfo.CurrentUICulture = priorCulture;
            IssuedPageLifecycle(page, "OnDisappearing");
            GC.KeepAlive(navigation); GC.KeepAlive(parent);
        }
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
        public ManualResetEventSlim? ReviewReadStarted, ReviewReadReturned;
        public int LastReadThread, LastPreviewThread;
        public OwnerContextStamp LastReadOwner, LastPreviewOwner;
        public CharacterCareerGearEquipmentCommand? LastCommand;
        public CharacterCareerGearEquipmentResult? LastResult;
        public string LastRead = "";
        public bool HideLookup, LoseCommitReply, FailNextRead, ReverseNodes, ReversePresets, ReverseLoadoutInventory;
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
            LastReadThread = Environment.CurrentManagedThreadId;
            LastReadOwner = owner;
            Interlocked.Increment(ref Reads);
            if (FailNextRead) { FailNextRead = false; throw new IOException("Private test read detail"); }
            CharacterCareerGearEquipmentReadResult result;
            ReviewReadStarted?.Set();
            try { result = Inner.Read(owner, workspace, token); }
            finally { ReviewReadReturned?.Set(); }
            LastRead = result.Outcome + "/" + result.Error;
            var gate = Interlocked.Exchange(ref _next, null);
            if (gate is not null)
            {
                gate.Entered.TrySetResult();
                if (!gate.Release.Wait(TimeSpan.FromSeconds(30))) throw new TimeoutException("Held test read was not released.");
            }
            if ((ReversePresets || ReverseLoadoutInventory) && result.Catalog?.Loadouts is { } loadouts)
                result = result with { Catalog = result.Catalog with { Loadouts = loadouts with
                {
                    Presets = ReversePresets ? loadouts.Presets.Reverse().ToArray() : loadouts.Presets,
                    Inventory = ReverseLoadoutInventory ? loadouts.Inventory.Reverse().ToArray() : loadouts.Inventory
                } } };
            return ReverseNodes && result.Catalog is { } catalog
                ? result with { Catalog = catalog with { Nodes = catalog.Nodes.Reverse().ToArray() } } : result;
        }
        public CharacterCareerGearEquipmentPreviewResult Preview(OwnerContextStamp owner,
            CharacterCareerGearEquipmentBinding binding, CharacterCareerGearEquipmentRequest request)
        {
            LastPreviewThread = Environment.CurrentManagedThreadId;
            LastPreviewOwner = owner;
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
