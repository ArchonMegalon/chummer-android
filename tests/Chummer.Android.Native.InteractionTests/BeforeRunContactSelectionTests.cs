using System.Globalization;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Xml.Linq;
using Chummer.Android.Native;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Owners;
using Chummer.Contracts.Rulesets;
using Chummer.Contracts.Workspaces;
using Chummer.Infrastructure.Files;
using Chummer.Infrastructure.Workspaces;
using Chummer.Presentation;
using Chummer.Presentation.Overview;
using Chummer.Presentation.Shell;
using Microsoft.Maui.Controls;
using Microsoft.Extensions.DependencyInjection;

internal static partial class AfterRunAuthorityHarness
{
    public static Task RunBeforeRunContactSelectionAsync(string contentRoot, string? clonedLocalFixture = null)
        => RunContactSelectionFixtureAsync(contentRoot, clonedLocalFixture, careerReturn: false);

    public static Task RunCareerContactReturnAsync(string contentRoot)
        => RunContactSelectionFixtureAsync(contentRoot, null, careerReturn: true);

    private static async Task RunContactSelectionFixtureAsync(string contentRoot, string? clonedLocalFixture, bool careerReturn)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            Guid a = Guid.Parse("68d13c30-c402-4c85-8e04-2ad87e6ccc01"), b = Guid.Parse("68d13c30-c402-4c85-8e04-2ad87e6ccc02");
            bool focused = clonedLocalFixture is not null;
            string? runnerXml = focused ? null : await CreateRunContactImportAsync(contentRoot, a, b);
            foreach (bool linked in focused ? new[] { false } : new[] { false, true })
            {
                using var account = linked ? new ActualAccountFixture() : null;
                if (account is not null)
                { await account.Account.InitializeAsync(); await account.LinkAsync("run-contacts-A", "run-contacts-grant-A"); }
                int shellLists = 0;
                await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: account?.Owner,
                    accountService: account?.Account, runContacts: true, retainedRuleSources: true,
                    retainedStateDirectory: clonedLocalFixture, beforeShellWorkspaceList: () => shellLists++);
                await runtime.Coordinator.InitializeAsync();
                if (account is not null) await AwaitNativeAccountOwnerInitializationAsync(runtime, account, account.Owner.Capture());
                if (focused) runtime.Id = runtime.Coordinator.State.OpenWorkspaces.Single().Id;
                else await runtime.LoadRunnerAsync(runnerXml);
                await runtime.Coordinator.SwitchWorkspaceAsync(runtime.Coordinator.State.OpenWorkspaces.Single(x => x.Id == runtime.Id));
                var coordinator = runtime.Coordinator;
                if (careerReturn)
                {
                    // Keep the new saved revision and the change of selection out
                    // of the separate Before Run preparation fixture.
                    await AdmitRunContactFixtureAsync(runtime);
                    await VerifyCareerContactsSamePageReturnAsync(runtime, ui, a, account);
                    continue;
                }
                RunContactTimingProbe? timing = null;
                if (focused)
                {
                    Require(coordinator.CaptureBeforeRunEntry()?.Owner.Owner == OwnerScope.LocalSingleUser,
                        "Focused removal requires a cloned synthetic local runner.");
                    var capability = typeof(RunnerSessionCoordinator).GetField("_runContactWorkspaces", BindingFlags.Instance | BindingFlags.NonPublic)!;
                    timing = new((IWorkspaceWizardMutationCapability)capability.GetValue(coordinator)!);
                    capability.SetValue(coordinator, timing);
                }
                if (!focused)
                {
                    var unprepared = coordinator.CreateAfterRunRewardModel(DateTime.Now);
                    await unprepared.InitializeAsync();
                    Require(unprepared.CanEdit && unprepared.RewardId != Guid.Empty,
                        "Existing runners without preparation must retain ordinary After Run entry.");
                    await VerifyAfterRunPreparationReadsAsync(runtime, unprepared, ui);
                    await VerifyLegacyRunContactSelectionAsync(runtime, ui);
                    await AdmitRunContactFixtureAsync(runtime);
                    var admitted = coordinator.CreateAfterRunRewardModel(DateTime.Now);
                    await admitted.InitializeAsync();
                    Require(admitted.CanEdit, "An admitted runner with no plan must retain ordinary After Run entry.");
                    await VerifyAfterRunPreparationReadsAsync(runtime, admitted, ui);
                    await VerifyDamagedRunContactRulesAsync(runtime);
                }
                var entry = coordinator.CaptureBeforeRunEntry()!;
                var parent = new Sr5TableWizardPage(coordinator, Sr5TableWizardLane.BeforeRun);
                var navigation = new NavigationPage(parent);
                string phase = "seed";
                Task Join(Task callback, string stage) => focused || phase == "remove-b"
                    ? ObserveRunContactCallbackAsync(ui, callback, phase + "/" + stage) : JoinIssuedPageAsync(callback);
                Task Appear(NativePageBase page) => Join(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")), "appear");
                async Task Click(Button button)
                {
                    await ui.DrainDispatchedAsyncVoidAsync();
                    await Join(ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked()), button.AutomationId);
                    await ui.DrainDispatchedAsyncVoidAsync();
                }
                Button Find(Page page, string id) => IssuedElements(page).OfType<Button>().Single(x => x.AutomationId == id);
                object? Field(object value, string name) => value.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(value);
                await Appear(parent);
                Require(IssuedElements(parent).Any(x => x.AutomationId == "sr5-before-run-contacts"), "Contact maintenance must remain separate.");
                Require(!IssuedElements(parent).Any(x => x.AutomationId == "sr5-before-run-contact-selection-rules"),
                    "An admitted runner must offer contact selection without the Legacy saved-rules status.");
                await Click(Find(parent, "sr5-before-run-contact-selection-entry"));
                Require(navigation.CurrentPage is Sr5BeforeRunContactsPage, "Before Run must open the typed selection page.");
                IssuedPageLifecycle(parent, "OnDisappearing");
                var page = (Sr5BeforeRunContactsPage)navigation.CurrentPage;
                await Appear(page);
                if (focused)
                    Require(((Sr5RunContactsFrame)Field(page, "_frame")!).Snapshot is { Plan: null, Completed: false },
                        "The cloned fixture must begin before any contact-plan mutation; never resume uncertain writes.");
                if (timing is not null)
                {
                    string loadFailure = Sr5CareerFlowStrings.Text("Contact selection could not be loaded. Reload the saved runner.");
                    int VisibleLoadErrors() => IssuedElements(page).OfType<Label>().Count(label => label.Text == loadFailure);
                    var originalRevision = coordinator.State.ContentRevision;
                    timing.FailNextRead = true;
                    await Click(Find(page, "run-contacts-reload"));
                    Require(VisibleLoadErrors() == 1, "One failed contact read must show one explanation and allow retry.");

                    var reload = Find(page, "run-contacts-reload");
                    Task retry = ui.BeginAsyncVoid(() => ((IButtonController)reload).SendClicked());
                    bool loadingWithoutFailure = IssuedElements(page).Any(item => item.AutomationId == "run-contacts-loading")
                        && VisibleLoadErrors() == 0;
                    await Join(retry, "retry-contact-read");
                    await ui.DrainDispatchedAsyncVoidAsync();
                    Require(loadingWithoutFailure, "A new contact read must show progress with the old failure cleared.");
                    Require(VisibleLoadErrors() == 0 && IssuedElements(page).OfType<CheckBox>().Count() == 2,
                        "A successful retry must display the two contacts and clear the previous read error.");
                    Require(coordinator.State.ContentRevision == originalRevision && timing.Commits == 0,
                        "Reloading a contact selection must leave the runner unchanged.");
                }
                CheckBox Contact(Guid id) => IssuedElements(page).OfType<CheckBox>().Single(x => x.AutomationId == "run-contact-" + id.ToString("N"));
                Sr5RunContactsDraft Draft() => (Sr5RunContactsDraft)Field(page, "_draft")!;
                async Task ReappearContacts()
                {
                    IssuedPageLifecycle(page, "OnDisappearing");
                    Require(!IssuedElements(page).Any(item => item is Label or Button or CheckBox),
                        "A covered contact plan must release the displayed names, review and selection controls.");
                    await navigation.PushAsync(new ContentPage());
                    await navigation.PopAsync();
                    await Appear(page);
                }
                async Task ReappearContactsWithSnapshot(Func<CharacterRunContactsSnapshot, CharacterRunContactsSnapshot> change)
                {
                    var before = (Sr5RunContactsFrame)Field(page, "_frame")!;
                    var capability = typeof(RunnerSessionCoordinator).GetField("_runContactWorkspaces", BindingFlags.Instance | BindingFlags.NonPublic)!;
                    var original = (IWorkspaceWizardMutationCapability)capability.GetValue(coordinator)!;
                    using var release = new ManualResetEventSlim();
                    var readStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                    var probe = new PreparationReadProbe(original)
                    {
                        Result = (read, token) =>
                        {
                            readStarted.TrySetResult(true);
                            if (!release.Wait(TimeSpan.FromSeconds(20), token))
                                throw new TimeoutException("Timed out waiting to release the contact snapshot.");
                            return read with { Snapshot = change(read.Snapshot!) };
                        }
                    };
                    capability.SetValue(coordinator, probe);
                    try
                    {
                        var returning = ReappearContacts();
                        try
                        {
                            await readStarted.Task.WaitAsync(TimeSpan.FromSeconds(20));
                            var controls = IssuedElements(page).ToArray();
                            Require(controls.Count(item => item.AutomationId == "run-contacts-loading") == 1
                                && !controls.Any(item => item is CheckBox or Button)
                                && !controls.OfType<Label>().Any(label => before.Snapshot!.Contacts.Any(contact =>
                                    !string.IsNullOrWhiteSpace(contact.Name)
                                    && label.Text?.Contains(contact.Name, StringComparison.Ordinal) == true)),
                                "While checking the new snapshot, show progress without old names or draft controls.");
                        }
                        finally
                        {
                            release.Set();
                            await returning;
                        }
                    }
                    finally { capability.SetValue(coordinator, original); }
                    var after = (Sr5RunContactsFrame)Field(page, "_frame")!;
                    Require(probe.Reads > 0 && probe.NonReadCalls == 0
                        && after.Entry.Owner == before.Entry.Owner
                        && after.Entry.Runner.SameSelection(before.Entry.Runner)
                        && after.Entry.Runner.ContentRevision == before.Entry.Runner.ContentRevision
                        && after.Entry.Runner.SavedRevision == before.Entry.Runner.SavedRevision
                        && after.Snapshot!.ContentRevision == before.Snapshot!.ContentRevision,
                        "Synthetic appearance refresh must keep the same binding and revision and perform reads only.");
                }
                Require(IssuedElements(page).OfType<CheckBox>().Count() == 2, "Only unique saved IDs can be chosen, even when names match.");
                Contact(a).IsChecked = true;
                Guid unsavedRewardId = Draft().RewardId;
                await ReappearContacts();
                Require(Contact(a).IsChecked && !Contact(b).IsChecked && Draft().RewardId == unsavedRewardId
                    && coordinator.State.ContentRevision == entry.Runner.ContentRevision,
                    "Returning to an unchanged runner must retain unsaved choices and run identity without saving.");
                await ReappearContactsWithSnapshot(snapshot => snapshot with { Contacts = snapshot.Contacts.Reverse().ToArray() });
                Require(Contact(a).IsChecked && !Contact(b).IsChecked && Draft().RewardId == unsavedRewardId,
                    "Equivalent contact contents in a new order must retain unsaved choices and run identity.");
                await ReappearContactsWithSnapshot(snapshot => snapshot with
                {
                    Contacts = snapshot.Contacts.Where(contact => contact.ContactId != a).ToArray()
                });
                Require(Draft().Selected.Count == 0
                    && !IssuedElements(page).Any(item => item.AutomationId == "run-contact-" + a.ToString("N")),
                    "Changed contact contents at the same revision must discard a selected ID that no longer has a control.");
                await ReappearContacts();
                Contact(a).IsChecked = true;
                unsavedRewardId = Draft().RewardId;
                await ReappearContactsWithSnapshot(snapshot => snapshot with
                {
                    Contacts = snapshot.Contacts.Select(contact => contact.ContactId == a
                        ? contact with { Available = false } : contact).ToArray()
                });
                Require(Draft().Selected.Count == 0 && !Contact(a).IsChecked && !Contact(a).IsEnabled
                    && Draft().RewardId != unsavedRewardId,
                    "Changed availability at the same revision must discard an unsaved choice that can no longer be selected.");
                await ReappearContacts();
                Contact(a).IsChecked = true;
                unsavedRewardId = Draft().RewardId;
                int beforeReload = shellLists;
                await Click(Find(page, "run-contacts-reload"));
                Require(shellLists == beforeReload + 1, "Explicit contact reload must synchronize the roster exactly once.");
                Require(!Contact(a).IsChecked && !Contact(b).IsChecked && Draft().RewardId != unsavedRewardId,
                    "Explicit reload must discard an unsaved selection and its unprepared run identity.");
                Contact(a).IsChecked = true;
                var previousContact = Contact(b);
                previousContact.IsChecked = true;
                var previousClear = Find(page, "run-contacts-clear");
                await Click(Find(page, "run-contacts-review"));
                var canceled = (Sr5RunContactsReview)Field(page, "_review")!;
                Require(canceled.Selection.Selected.Count == 2, "The full proposed set must be reviewed.");
                previousContact.IsChecked = false;
                Require(ReferenceEquals(canceled, Field(page, "_review")),
                    "A retired checkbox must leave the visible review intact.");
                await Click(previousClear);
                Require(ReferenceEquals(canceled, Field(page, "_review"))
                    && Find(page, "run-contacts-confirm").IsEnabled,
                    "A retired Clear button must leave the visible review ready for confirmation.");
                await Click(Find(page, "run-contacts-cancel"));
                Require(coordinator.State.ContentRevision == entry.Runner.ContentRevision, "Cancel must not mutate the runner.");
                Require(Contact(a).IsChecked && Contact(b).IsChecked,
                    "Cancel must restore both chosen contacts after input from retired controls.");
                bool refused = false;
                try { await coordinator.ConfirmRunContactsAsync(canceled, () => true, default); }
                catch (InvalidOperationException) { refused = true; }
                Require(refused, "Canceled review must lose confirmation authority.");
                await Click(Find(page, "run-contacts-review"));
                var abandonedReview = (Sr5RunContactsReview)Field(page, "_review")!;
                var abandonedConfirm = Find(page, "run-contacts-confirm");
                await ReappearContacts();
                Require(Contact(a).IsChecked && Contact(b).IsChecked
                    && Draft().RewardId == abandonedReview.Selection.After.RewardId
                    && Field(page, "_review") is null
                    && !IssuedElements(page).Any(item => item.AutomationId == "run-contacts-confirm"),
                    "Appearance must retain draft intent but require a new review before confirmation.");
                await Click(abandonedConfirm);
                Require(coordinator.State.ContentRevision == entry.Runner.ContentRevision,
                    "A confirmation control retained across appearance must not save the preserved draft.");
                refused = false;
                try { await coordinator.ConfirmRunContactsAsync(abandonedReview, () => true, default); }
                catch (InvalidOperationException) { refused = true; }
                Require(refused, "A review abandoned on disappearance must lose coordinator confirmation authority.");
                await Click(Find(page, "run-contacts-review"));
                Guid rewardId = ((Sr5RunContactsReview)Field(page, "_review")!).Selection.After.RewardId;
                var staleConfirm = Find(page, "run-contacts-confirm");
                int beforeConfirm = shellLists;
                await Click(staleConfirm);
                Require(shellLists == beforeConfirm + 1, "Contact confirmation must synchronize the roster exactly once.");
                long savedRevision = coordinator.State.ContentRevision;
                Require(savedRevision > entry.Runner.ContentRevision && savedRevision == coordinator.State.SavedRevision, "Confirm must really save.");
                await Click(staleConfirm);
                Require(coordinator.State.ContentRevision == savedRevision, "Retained confirm control cannot dispatch again.");
                IssuedPageLifecycle(page, "OnDisappearing");
                await navigation.PopAsync();
                var fresh = coordinator.CaptureBeforeRunEntry()!;
                page = new Sr5BeforeRunContactsPage(coordinator, fresh);
                await navigation.PushAsync(page); await Appear(page);
                Require(Contact(a).IsChecked && Contact(b).IsChecked, "A new editor must read the persisted selection.");
                var reward = coordinator.CreateAfterRunRewardModel(DateTime.Now);
                await reward.InitializeAsync();
                Require(reward.RewardId == rewardId, "After Run must use the persisted preparation RewardId.");
                var returningReward = coordinator.CreateAfterRunRewardModel(DateTime.Now);
                Guid draftRewardId = returningReward.RewardId;
                await returningReward.InitializeAsync();
                Require(returningReward.RewardId == rewardId, "An admitted plan must replace the draft identity.");
                await ReviewRunContactNoAwardAsync(returningReward, ui, "Returning draft");
                await Click(Find(page, "run-contacts-clear"));
                await ReappearContactsWithSnapshot(snapshot => snapshot with
                {
                    Contacts = snapshot.Contacts.Reverse().ToArray(),
                    Plan = snapshot.Plan! with { ContactIds = snapshot.Plan!.ContactIds.Reverse().ToArray() }
                });
                Require(Draft().Selected.Count == 0 && Draft().RewardId == rewardId,
                    "Equivalent saved selection contents must preserve an unsaved empty selection and prepared identity.");
                await ReappearContactsWithSnapshot(snapshot => snapshot with
                {
                    Plan = snapshot.Plan! with { ContactIds = [b] }
                });
                Require(!Contact(a).IsChecked && Contact(b).IsChecked && Draft().RewardId == rewardId,
                    "Changed saved IDs at the same revision and reward identity must replace the old draft with the refreshed selection.");
                await Click(Find(page, "run-contacts-reload"));
                phase = "remove-b";
                await Click(Find(page, "run-contacts-clear"));
                await ReappearContacts();
                Require(!Contact(a).IsChecked && !Contact(b).IsChecked && Draft().RewardId == rewardId
                    && coordinator.State.ContentRevision == savedRevision,
                    "An unsaved empty selection must survive appearance with the prepared identity and no write.");
                await Click(Find(page, "run-contacts-reload"));
                Require(Contact(a).IsChecked && Contact(b).IsChecked && Draft().RewardId == rewardId,
                    "Explicit reload must restore the saved complete selection and prepared identity.");
                Contact(b).IsChecked = false;
                await ReappearContactsWithSnapshot(snapshot => snapshot with { Contacts = snapshot.Contacts.Reverse().ToArray() });
                Require(Contact(a).IsChecked && !Contact(b).IsChecked && Draft().Selected.Single() == a
                    && Draft().RewardId == rewardId,
                    "Reordered contacts with matching names must retain the exact remaining ID and prepared run identity.");
                await Click(Find(page, "run-contacts-review"));
                var removal = (Sr5RunContactsReview)Field(page, "_review")!;
                Require(removal.Selection.Removed.Single().ContactId == b && removal.Selection.Selected.Single().ContactId == a,
                    "Review must show both the complete remaining set and the removed contact.");
                if (timing is null)
                {
                    var capability = typeof(RunnerSessionCoordinator).GetField("_runContactWorkspaces", BindingFlags.Instance | BindingFlags.NonPublic)!;
                    timing = new((IWorkspaceWizardMutationCapability)capability.GetValue(coordinator)!);
                    capability.SetValue(coordinator, timing);
                }
                int commitsBeforeRemoval = timing.Commits;
                timing.FailReadAfterNextAppliedCommit = true;
                int beforeRemovalConfirm = shellLists;
                await Click(Find(page, "run-contacts-confirm"));
                Require(shellLists == beforeRemovalConfirm + 1,
                    "A saved selection with a failed contact read must synchronize the roster exactly once.");
                string savedMessage = Sr5CareerFlowStrings.Text("Contact selection saved. Reload the runner to see the updated selection.");
                Require(IssuedElements(page).OfType<Label>().Count(label => label.Text == savedMessage) == 1
                    && !IssuedElements(page).OfType<Button>().Any(button => button.AutomationId is
                        "run-contacts-confirm" or "run-contacts-review" or "run-contacts-recover" or "run-contacts-retry"),
                    "A failed refresh after a verified save must offer read-only reload without a second mutation.");
                int beforeRecoveryReload = shellLists;
                await Click(Find(page, "run-contacts-reload"));
                Require(shellLists == beforeRecoveryReload + 1,
                    "Reload after a saved selection's failed read must synchronize the roster exactly once.");
                Require(Contact(a).IsChecked && !Contact(b).IsChecked && timing.Commits == commitsBeforeRemoval + 1,
                    "Reload after a saved selection must restore exactly the accepted choices without dispatch.");
                Contact(b).IsChecked = true;
                timing.FailNextRead = true;
                await ReappearContacts();
                Require(Field(page, "_draft") is null && Field(page, "_review") is null,
                    "A failed appearance read must invalidate retained draft intent and review.");
                await ReappearContacts();
                Require(Contact(a).IsChecked && !Contact(b).IsChecked && Draft().RewardId == rewardId
                    && timing.Commits == commitsBeforeRemoval + 1,
                    "Appearance after a failed read must use saved state without resurrecting unsaved choices or saving.");
                if (focused)
                {
                    Require(coordinator.State.ContentRevision == savedRevision + 1
                        && coordinator.State.SavedRevision == coordinator.State.ContentRevision
                        && timing!.Commits == 2 && !returningReward.CanConfirm,
                        "Removal must save once and invalidate the earlier reward review.");
                    Require(Contact(a).IsChecked && !Contact(b).IsChecked,
                        "Applied removal must refresh the page from the current Core snapshot.");
                    IssuedPageLifecycle(page, "OnDisappearing");
                    await navigation.PopAsync();
                    page = new Sr5BeforeRunContactsPage(coordinator, coordinator.CaptureBeforeRunEntry()!);
                    await navigation.PushAsync(page); await Appear(page);
                    Require(Contact(a).IsChecked && !Contact(b).IsChecked && timing.Commits == 2,
                        "Reopening must preserve the complete remaining set without another mutation.");
                    IssuedPageLifecycle(page, "OnDisappearing");
                    Console.WriteLine("PASS contacts0136 local cloned removal: cancel, full set, save/reopen, stale confirm/reward, two commits.");
                    GC.KeepAlive(navigation);
                    continue;
                }
                await Click(Find(page, "run-contacts-clear"));
                await Click(Find(page, "run-contacts-review"));
                var lostReview = (Sr5RunContactsReview)Field(page, "_review")!;
                Require(lostReview.Selection.After.ContactIds.Count == 0, "Empty selection is explicit intent.");

                // Drop only the response after the real Core commit. Recovery must query
                // the original operation, including after a new journal instance opens.
                var field = typeof(RunnerSessionCoordinator).GetField("_runContactWorkspaces", BindingFlags.Instance | BindingFlags.NonPublic)!;
                var fault = new RunContactsLostResponse((IWorkspaceWizardMutationCapability)field.GetValue(coordinator)!);
                field.SetValue(coordinator, fault);
                fault.FailNextLookup = true;
                await Click(Find(page, "run-contacts-confirm"));
                Require(fault.Commits == 1 && fault.Lookups == 1,
                    "An uncertain contact save must check once without resending the selection.");
                Require(Find(page, "run-contacts-recover").IsEnabled && !RetryVisible()
                    && Field(page, "_draft") is null && Field(page, "_review") is null
                    && !IssuedElements(page).Any(e => e.AutomationId is "run-contacts-confirm" or "run-contacts-review"),
                    "An unavailable result must keep the original check and block new saves.");
                var originalPending = ((Sr5RunContactsFrame)Field(page, "_frame")!).Pending!;
                IssuedPageLifecycle(page, "OnDisappearing");
                await navigation.PopAsync();
                typeof(RunnerSessionCoordinator).GetField("_runContactsJournal", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .SetValue(coordinator, new Sr5RunContactsJournal(Path.Combine(runtime.StateDirectory, "run-contact-plan")));
                // Return to the same page while the original dispatch is still unresolved.
                await navigation.PushAsync(page);
                fault.MissNextLookup = true;
                await Appear(page);
                bool RetryVisible() => IssuedElements(page).OfType<Button>().Any(x => x.AutomationId == "run-contacts-retry");
                Require(fault.Commits == 1 && fault.Lookups == 2, "Reopen must check the pending selection exactly once.");
                Require(Field(page, "_draft") is null && Field(page, "_review") is null,
                    "Pending recovery must not restore editable draft intent or a previous review.");
                Require(RetryVisible(), "A missing receipt at the reviewed revision may offer the original retry.");
                var previousRetry = Find(page, "run-contacts-retry");
                fault.FailNextLookup = true;
                await Click(Find(page, "run-contacts-recover"));
                Require(!RetryVisible(), "A failed lookup must clear the previous retry offer.");
                var pendingBeforeStaleClick = (Sr5RunContactsFrame)Field(page, "_frame")!;
                await Click(previousRetry);
                Require(ReferenceEquals(pendingBeforeStaleClick, Field(page, "_frame"))
                    && pendingBeforeStaleClick.Pending is not null && fault.Commits == 1,
                    "A retired retry must not resolve or dispatch the pending operation.");
                await Click(Find(page, "run-contacts-reload"));
                var pendingFrame = (Sr5RunContactsFrame)Field(page, "_frame")!;
                Require(pendingFrame.Entry.Runner.ContentRevision > pendingFrame.Pending!.Command.Request.ExpectedContentRevision,
                    "Reload must observe the committed revision while the original receipt is outstanding.");
                fault.MissNextLookup = true;
                await Click(Find(page, "run-contacts-recover"));
                Require(!RetryVisible(), "A missing receipt on a changed runner must only offer another check.");
                fault.MissNextLookup = true;
                var staleRetry = await coordinator.RecoverRunContactsAsync(pendingFrame, true, () => true, default);
                Require(!staleRetry.CanRetry && !staleRetry.Resolved && fault.Commits == 1,
                    "Even an explicit stale retry must only look up the original operation.");
                IssuedPageLifecycle(page, "OnDisappearing");
                await navigation.PopAsync();
                var savedBeforeRecovery = ReadRunContactFixture(runtime);
                var recoveryOwner = ((IOwnerContextLeaseAccessor)runtime.Services.GetRequiredService<IOwnerContextAccessor>()).Capture();
                var recoveryEntry = coordinator.CaptureBeforeRunEntry()!;
                Require(recoveryEntry.Owner == recoveryOwner && recoveryEntry.Runner.WorkspaceId == runtime.Id
                    && recoveryEntry.Runner.ContentRevision == savedBeforeRecovery.ContentRevision
                    && recoveryEntry.Runner.SavedRevision == savedBeforeRecovery.ContentRevision
                    && savedBeforeRecovery.ContentRevision == lostReview.Command.Request.ExpectedContentRevision + 1,
                    "Cold recovery must use the actual saved workspace, current owner and committed revision.");
                var coldJournal = new Sr5RunContactsJournal(Path.Combine(runtime.StateDirectory, "run-contact-plan"));
                var coldPending = coldJournal.Inspect(recoveryOwner, recoveryEntry.Runner.WorkspaceId);
                string originalRequestDigest = WorkspaceWizardTransaction.RequestDigest(lostReview.Command.Request);
                Require(coldPending is { Resolved: false } && !ReferenceEquals(coldPending, originalPending)
                    && coldPending.Owner == recoveryOwner.Owner.NormalizedValue
                    && coldPending.Local == recoveryOwner.Owner.IsLocalSingleUser
                    && coldPending.CustodyId == originalPending.CustodyId
                    && coldPending.Command.BindingDigest == lostReview.Command.BindingDigest
                    && WorkspaceWizardTransaction.RequestDigest(coldPending.Command.Request) == originalRequestDigest,
                    "A cold journal must reconstruct the original owner, custody and exact issued command from disk.");
                typeof(RunnerSessionCoordinator).GetField("_runContactsJournal", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .SetValue(coordinator, coldJournal);
                int readsBeforeRecovery = fault.ReadRequests.Count;
                page = new Sr5BeforeRunContactsPage(coordinator, recoveryEntry);
                await navigation.PushAsync(page);
                await Appear(page);
                Require(fault.Commits == 1 && fault.Lookups == 6, "Lost-response recovery must not replay the write.");
                Require(fault.LookupRequests.Count == fault.Lookups && fault.LookupRequests.All(lookup =>
                    lookup.Owner == recoveryOwner && lookup.LeaseOwner == recoveryOwner
                    && WorkspaceWizardTransaction.RequestDigest(lookup.Request) == originalRequestDigest),
                    "Every recovery check must read the exact original request under its original owner lease.");
                var recoveryReads = fault.ReadRequests.Skip(readsBeforeRecovery).ToArray();
                Require(recoveryReads.Length == 1 && recoveryReads[0].Owner == recoveryOwner
                    && recoveryReads[0].LeaseOwner == recoveryOwner && recoveryReads[0].WorkspaceId == runtime.Id
                    && recoveryReads[0].Revision == savedBeforeRecovery.ContentRevision,
                    "Recovery must read the current saved contact selection exactly once under the original owner lease.");
                RequireSameRewardDocument(savedBeforeRecovery, ReadRunContactFixture(runtime));
                Require(!RetryVisible() && !IssuedElements(page).Any(e => e.AutomationId == "run-contacts-recover"),
                    "A recovered contact plan must reopen without a manual check.");
                Require(!Contact(a).IsChecked && !Contact(b).IsChecked, "Recovered empty selection must come from saved Core state.");
                reward = coordinator.CreateAfterRunRewardModel(DateTime.Now);
                await reward.InitializeAsync();
                Require(reward.RewardId == rewardId, "Clear must preserve the same run identity.");
                Contact(a).IsChecked = true;
                await ReviewRunContactNoAwardAsync(reward, ui, "Run complete");
                await VerifyPreparedRewardRecoveryAsync(runtime, reward);
                await reward.ConfirmAsync();
                Require(reward.Status == Sr5AfterRunRewardPhoneStatus.Recorded, "NoAward must complete the prepared run.");
                var next = await coordinator.LoadRunContactsAsync(coordinator.CaptureBeforeRunEntry()!, default);
                Require(next.Snapshot!.Completed && new Sr5RunContactsDraft(next.Snapshot).RewardId != rewardId,
                    "A completed run must allow a new reward identity.");
                await ReappearContacts();
                Require(!Contact(a).IsChecked && !Contact(b).IsChecked && Draft().RewardId != rewardId,
                    "Completion must discard unsaved intent and the completed run identity on appearance.");
                Guid nextRewardId = Draft().RewardId;
                Contact(b).IsChecked = true;
                await ReappearContacts();
                Require(!Contact(a).IsChecked && Contact(b).IsChecked && Draft().RewardId == nextRewardId,
                    "An unchanged completed snapshot must preserve the new run's unsaved choice and identity.");
                Require(!returningReward.CanConfirm, "A changed saved revision must invalidate the old reward review.");
                await returningReward.InitializeAsync();
                Require(returningReward.CanEdit && returningReward.RewardId == draftRewardId
                    && returningReward.Review is null && !returningReward.CanConfirm,
                    "Authoritative completion must retire the old prepared ID and review, retaining this draft's own ID.");
                await returningReward.InitializeAsync();
                Require(returningReward.RewardId == draftRewardId, "Repeated completed reads must keep the new draft identity stable.");
                var completedDocument = ReadRunContactFixture(runtime);
                await returningReward.ConfirmAsync();
                RequireSameRewardDocument(completedDocument, ReadRunContactFixture(runtime));
                await VerifyRecordedRewardPreparationIndependenceAsync(runtime, reward);
                var staleReview = await coordinator.ReviewRunContactsAsync(next, Guid.NewGuid(), [a], default);
                if (account is not null)
                { await account.Account.UnlinkAsync(); await account.LinkAsync("run-contacts-B", "run-contacts-grant-B"); }
                else await runtime.LoadRunnerAsync();
                refused = false;
                try { await coordinator.ConfirmRunContactsAsync(staleReview, () => true, default); }
                catch (InvalidOperationException) { refused = true; }
                Require(refused, "Owner/grant or workspace changes must invalidate issued review.");
                await ReappearContacts();
                Require(Field(page, "_draft") is null && Field(page, "_review") is null
                    && !IssuedElements(page).Any(item => item.AutomationId is "run-contacts-review" or "run-contacts-confirm"),
                    "A different owner or runner binding must discard the previous page's draft and review.");
                IssuedPageLifecycle(page, "OnDisappearing");
                GC.KeepAlive(navigation);
                Console.WriteLine($"PASS run contacts: linked={linked}, real page, cancel, save/reopen, removal/empty, read admission, completed identity, issued/recorded recovery, NoAward, stale owner/workspace.");
            }
        });
    }

    private static void VerifyCareerContactsJournalCapacity(NativeRewardRuntime runtime, CareerContactsReview review)
    {
        var entry = review.Actions.Screen.Entry;
        var pending = review.Pending;
        Require(pending.IsValid && !pending.Command.ExplicitlyConfirmed
            && pending.Matches(entry.Owner, entry.Runner.WorkspaceId),
            "Capacity regression must use the real owner's valid unconfirmed review.");
        string directory = Path.Combine(runtime.StateDirectory, "career-contacts-capacity");
        var journal = new CareerContactsJournal(directory);
        journal.CreateReview(pending);
        string path = Directory.EnumerateFiles(directory).Single();
        byte[] evidence = File.ReadAllBytes(path);
        // Model abandoned durable staging files using a real validated envelope.
        File.Move(path, path + ".abandoned-0.tmp");
        for (int i = 1; i < 127; i++)
            File.WriteAllBytes(Path.Combine(directory, $"abandoned-{i}.tmp"), evidence);
        var preserved = Snapshot(directory);
        Require(preserved.Count == 127 && journal.Read(entry.Owner, entry.Runner.WorkspaceId) is null,
            "The last admission must start with exactly 127 abandoned entries and no current review.");
        journal.CreateReview(pending);
        Require(Directory.EnumerateFileSystemEntries(directory).Count() == 128
            && new CareerContactsJournal(directory).Read(entry.Owner, entry.Runner.WorkspaceId) == pending,
            "The 128th review must be admitted and survive reopening.");
        RequirePreserved(directory, preserved);

        CareerContactsPending Confirmed(CareerContactsPending original)
        {
            var command = original.Command with { ExplicitlyConfirmed = true };
            return new(command, CharacterCareerContactsTransaction.CommandDigest(command), original.WasTrustedLocalSingleUser);
        }
        var confirmed = Confirmed(pending);
        var stale = pending with { WasTrustedLocalSingleUser = !pending.WasTrustedLocalSingleUser };
        Refuse<InvalidOperationException>(directory, () => journal.Confirm(stale, Confirmed(stale)));
        var differentOperation = confirmed.Command with
        {
            Request = confirmed.Command.Request with { OperationId = Guid.NewGuid() }
        };
        var differentOperationPending = new CareerContactsPending(differentOperation,
            CharacterCareerContactsTransaction.CommandDigest(differentOperation), pending.WasTrustedLocalSingleUser);
        Refuse<InvalidDataException>(directory, () => journal.Confirm(pending, differentOperationPending));
        var differentOwner = confirmed.Command with
        {
            Binding = confirmed.Command.Binding with { OwnerId = confirmed.Command.Binding.OwnerId + "-other" }
        };
        var differentOwnerPending = new CareerContactsPending(differentOwner,
            CharacterCareerContactsTransaction.CommandDigest(differentOwner), pending.WasTrustedLocalSingleUser);
        Refuse<InvalidDataException>(directory, () => journal.Confirm(pending, differentOwnerPending));

        string extra = Path.Combine(directory, "abandoned-overcapacity.tmp");
        File.WriteAllBytes(extra, evidence);
        Refuse<IOException>(directory, () => journal.Confirm(pending, confirmed));
        File.Delete(extra); // Remove only the extra entry introduced by this test.
        journal.Confirm(pending, confirmed);
        var reopened = new CareerContactsJournal(directory);
        Require(reopened.Read(entry.Owner, entry.Runner.WorkspaceId) == confirmed
            && Directory.EnumerateFileSystemEntries(directory).Count() == 128,
            "Confirmation at capacity must durably replace exactly the review and leave no staging entry.");
        RequirePreserved(directory, preserved);
        Refuse<InvalidOperationException>(directory, () => reopened.Confirm(pending, confirmed));
        Refuse<InvalidDataException>(directory, () => reopened.Confirm(confirmed, confirmed));

        // A separate full journal has no record for this key, so refusal tests new admission.
        string fullDirectory = Path.Combine(runtime.StateDirectory, "career-contacts-new-at-capacity");
        Directory.CreateDirectory(fullDirectory);
        for (int i = 0; i < 128; i++)
            File.WriteAllBytes(Path.Combine(fullDirectory, $"abandoned-{i}.tmp"), evidence);
        var full = new CareerContactsJournal(fullDirectory);
        Refuse<IOException>(fullDirectory, () => full.CreateReview(pending));
        Require(full.Read(entry.Owner, entry.Runner.WorkspaceId) is null,
            "New admission at capacity must not create a review.");
        File.WriteAllBytes(Path.Combine(fullDirectory, "abandoned-overcapacity.tmp"), evidence);
        Refuse<IOException>(fullDirectory, () => full.CreateReview(pending));

        static Dictionary<string, byte[]> Snapshot(string location) => Directory.EnumerateFiles(location)
            .ToDictionary(file => Path.GetFileName(file)!, File.ReadAllBytes, StringComparer.Ordinal);
        static void RequirePreserved(string location, Dictionary<string, byte[]> before)
        {
            var after = Snapshot(location);
            Require(before.All(pair => after.TryGetValue(pair.Key, out var bytes) && pair.Value.SequenceEqual(bytes)),
                "Journal writes must retain every preserved evidence byte.");
        }
        static void Refuse<T>(string location, Action action) where T : Exception
        {
            var before = Snapshot(location);
            bool refused = false;
            try { action(); }
            catch (T) { refused = true; }
            Require(refused, $"Journal must refuse with {typeof(T).Name}.");
            Require(Directory.EnumerateFileSystemEntries(location).Count() == before.Count,
                "A refused write must not add, remove or leave staging entries.");
            RequirePreserved(location, before);
        }
    }

    private static async Task VerifyCareerContactsSamePageReturnAsync(NativeRewardRuntime runtime,
        IssuedPageUiContext ui, Guid contactId, ActualAccountFixture? account)
    {
        var coordinator = runtime.Coordinator;
        var service = DispatchProxy.Create<ICharacterCareerContactsService, CareerContactsReturnServiceProbe>();
        var probe = (CareerContactsReturnServiceProbe)(object)service;
        probe.Inner = runtime.Services.GetRequiredService<ICharacterCareerContactsService>();
        var shell = DispatchProxy.Create<IShellPresenter, LearningRecoveryShellProbe>();
        var shellProbe = (LearningRecoveryShellProbe)(object)shell;
        shellProbe.Inner = runtime.Shell;
        var journal = new CareerContactsJournal(Path.Combine(runtime.StateDirectory, "career-contacts-return"));
        var originals = new Dictionary<FieldInfo, object?>();
        void Replace(string name, object value)
        {
            var field = typeof(RunnerSessionCoordinator).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!;
            originals.Add(field, field.GetValue(coordinator));
            field.SetValue(coordinator, value);
        }
        var entry = coordinator.CaptureCareerSocialEntry()
            ?? throw new InvalidOperationException("Contact return requires a clean saved Career runner.");
        var page = new CareerContactsPage(coordinator, entry);
        var navigation = new NavigationPage(new ContentPage());
        object? Field(string name) => typeof(CareerContactsPage).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page);
        Button Find(string id) => IssuedElements(page).OfType<Button>().Single(button => button.AutomationId == id);
        Task Appear() => JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
        async Task Click(Button button, string? expectedPending = null)
        {
            await ui.DrainDispatchedAsyncVoidAsync();
            var click = ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked());
            if (expectedPending is not null)
            {
                bool pending = !button.IsEnabled && button.Text == expectedPending;
                await ObserveRunContactCallbackAsync(ui, click, button.AutomationId!);
                Require(pending, "The active contact action must show progress and reject another tap.");
            }
            else
                await JoinIssuedPageAsync(click);
            await ui.DrainDispatchedAsyncVoidAsync();
        }
        try
        {
            // Install actual runtime capabilities; never manufacture a screen,
            // review, receipt, owner stamp or selection binding for admission.
            Replace("_careerContacts", service);
            Replace("_careerContactsJournal", journal);
            Replace("_careerContactsWorkspaceCodecs", runtime.Services.GetRequiredService<IRulesetWorkspaceCodecResolver>());
            Replace("_shellPresenter", shell);
            await navigation.PushAsync(page);
            await Appear();
            var screen = (CareerContactsScreen)Field("_screen")!;
            int index = Enumerable.Range(0, screen.Section.Contacts.Count)
                .Single(i => Guid.TryParse(screen.Section.Contacts[i].Guid, out var id) && id == contactId);
            var retiredEdit = Find("sr5-career-contact-edit-" + index.ToString(CultureInfo.InvariantCulture));
            var retiredClose = Find("sr5-career-contacts-close");
            await Click(retiredEdit);
            var retiredNotes = IssuedElements(page).OfType<Entry>().Single(input => input.AutomationId == "sr5-career-contact-draft-notes");
            const string savedNotes = "Saved during contact return regression";
            retiredNotes.Text = savedNotes;
            await Click(Find("sr5-career-contact-preview"));
            var capacityReview = Field("_review") as CareerContactsReview
                ?? throw new InvalidOperationException("Journal capacity regression requires an actual contact preview.");
            var beforeCapacity = ReadRunContactFixture(runtime);
            int callsBeforeCapacity = probe.Calls;
            VerifyCareerContactsJournalCapacity(runtime, capacityReview);
            Require(probe.Calls == callsBeforeCapacity, "Journal capacity checks must never dispatch or replay a contact command.");
            RequireSameRewardDocument(beforeCapacity, ReadRunContactFixture(runtime));
            var retiredConfirm = Find("sr5-career-contact-confirm");
            async Task TapRetiredConfirm()
            {
                // MAUI suppresses Clicked on a disabled control. Send the actual tap
                // without requiring a new async handler to start.
                Require(!retiredConfirm.IsEnabled, "An old Confirm must stay disabled after leaving during save.");
                ((IButtonController)retiredConfirm).SendClicked();
                await ui.DrainDispatchedAsyncVoidAsync();
            }
            bool departedAfterRefresh = false;
            shellProbe.BeforeSync = _ =>
            {
                departedAfterRefresh = coordinator.State.ContentRevision > entry.Runner.ContentRevision
                    && coordinator.State.SavedRevision == coordinator.State.ContentRevision;
                IssuedPageLifecycle(page, "OnDisappearing");
            };
            await Click(retiredConfirm, PhoneStrings.Get("SavingRunnerSync", "Saving runner…"));
            Require(departedAfterRefresh && probe.Commits == 1 && probe.Lookups == 1
                && ReferenceEquals(Field("_entry"), entry) && !coordinator.IsCareerSocialEntryCurrent(entry),
                "A real contact save must advance the presenter while its departed callback leaves the page entry stale.");
            var saved = ReadRunContactFixture(runtime);
            Require(XElement.Parse(saved.Document.Content).Element("contacts")!.Elements("contact")
                .Single(contact => Guid.TryParse((string?)contact.Element("guid"), out var id) && id == contactId)
                .Element("notes")?.Value == savedNotes,
                "The contact-return regression must observe the actual saved edit.");
            int reads = probe.Reads, previews = probe.Previews;
            await navigation.PushAsync(new ContentPage());
            await navigation.PopAsync();
            await Appear();
            var returned = (CareerContactsScreen)Field("_screen")!;
            var actions = (CareerContactsActions)Field("_actions")!;
            Require(ReferenceEquals(navigation.CurrentPage, page) && returned.Entry.Owner == entry.Owner
                && returned.Entry.Runner.SameSelection(entry.Runner)
                && returned.Entry.Runner.SavedRevision == saved.SavedRevision
                && coordinator.IsCareerContactsScreenCurrent(returned)
                && returned.Section.Contacts.Single(contact => Guid.TryParse(contact.Guid, out var id) && id == contactId).Notes == savedNotes
                && actions.Pending is { Command.ExplicitlyConfirmed: true }
                && Field("_draft") is null && Field("_review") is null
                && probe.Reads > reads && probe.Previews == previews && probe.Commits == 1 && probe.Lookups == 1,
                "Returning to the same page must read the clean saved revision and retain pending evidence without replay.");
            int calls = probe.Calls;
            retiredNotes.Text = "Retired input";
            await Click(retiredEdit);
            await TapRetiredConfirm();
            await Click(retiredClose);
            Require(probe.Calls == calls && ReferenceEquals(navigation.CurrentPage, page)
                && ReferenceEquals(Field("_screen"), returned) && Field("_draft") is null && Field("_review") is null,
                "Controls retained across the save and appearance must neither mutate nor close the returned page.");
            await Click(Find("sr5-career-contact-recover"), Sr5CareerFlowStrings.Text("Checking…"));
            Require(probe.Commits == 1 && probe.Lookups == 2
                && Field("_actions") is CareerContactsActions { Pending: null },
                "An explicit check must resolve the original saved operation without another commit.");
            RequireSameRewardDocument(saved, ReadRunContactFixture(runtime));

            // Hold the real saved commit result before the coordinator can look
            // it up or refresh the presenter. Return on the same page, then lose
            // that old result: only explicit recovery may publish the saved edit.
            var lateEntry = (CareerSocialEntry)Field("_entry")!;
            int commitsBeforeLate = probe.Commits, lookupsBeforeLate = probe.Lookups;
            var lateEdit = Find("sr5-career-contact-edit-" + index.ToString(CultureInfo.InvariantCulture));
            var lateClose = Find("sr5-career-contacts-close");
            await Click(lateEdit);
            var lateInput = IssuedElements(page).OfType<Entry>().Single(input => input.AutomationId == "sr5-career-contact-draft-notes");
            const string lateNotes = "Saved before the delayed contact callback";
            lateInput.Text = lateNotes;
            await Click(Find("sr5-career-contact-preview"));
            var lateConfirm = Find("sr5-career-contact-confirm");
            var lateReview = (CareerContactsReview)Field("_review")!;
            int previewsBeforeReturn = probe.Previews;
            var commitReached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var releaseCommit = new ManualResetEventSlim();
            probe.AfterCommit = () =>
            {
                commitReached.TrySetResult();
                releaseCommit.Wait();
            };
            probe.LoseNextCommitResult = true;
            Task? lateCallbacks = null;
            try
            {
                await ui.DrainDispatchedAsyncVoidAsync();
                lateCallbacks = ui.BeginAsyncVoid(() => ((IButtonController)lateConfirm).SendClicked());
                Require(!lateConfirm.IsEnabled && lateConfirm.Text == PhoneStrings.Get("SavingRunnerSync", "Saving runner…"),
                    "A contact save with a delayed result must disable its actual confirmation control.");
                await ObserveRunContactCallbackAsync(ui, commitReached.Task, "career-contact-real-commit-held");
                var lateSaved = ReadRunContactFixture(runtime);
                var pending = journal.Read(lateEntry.Owner, lateEntry.Runner.WorkspaceId)
                    ?? throw new InvalidOperationException("The held contact commit has no durable pending record.");
                var receipt = probe.LastCommit?.Receipt
                    ?? throw new InvalidOperationException("The held contact commit has no actual saved receipt.");
                Require(probe.Commits == commitsBeforeLate + 1 && probe.Lookups == lookupsBeforeLate
                    && !lateCallbacks.IsCompleted && pending is { Command.ExplicitlyConfirmed: true }
                    && pending.Command == (lateReview.Preview.Command with { ExplicitlyConfirmed = true })
                    && CharacterCareerContactsTransaction.IsCoherent(receipt)
                    && receipt.Command == pending.Command && receipt.CommandDigest == pending.CommandDigest
                    && receipt.CommittedWorkspaceRevision == lateSaved.SavedRevision
                    && receipt.CharacterPayloadDigestAfter == CharacterCareerContactsTransaction.Hash(lateSaved.Document.Content)
                    && coordinator.State.SavedRevision == lateEntry.Runner.SavedRevision
                    && lateSaved.SavedRevision > coordinator.State.SavedRevision
                    && XElement.Parse(lateSaved.Document.Content).Element("contacts")!.Elements("contact")
                        .Single(contact => Guid.TryParse((string?)contact.Element("guid"), out var id) && id == contactId)
                        .Element("notes")?.Value == lateNotes,
                    "The delayed result must follow a real saved edit and coherent receipt while the presenter still has the old revision.");

                IssuedPageLifecycle(page, "OnDisappearing");
                Require(Field("_screen") is null && Field("_actions") is null && Field("_pendingRecovery") is null
                    && Field("_draft") is null && Field("_review") is null
                    && ((VerticalStackLayout)Field("_body")!).Children.Count == 0,
                    "Departure must clear contact projections, pending controls and private review state.");
                await navigation.PushAsync(new ContentPage());
                await navigation.PopAsync();
                long departed = IssuedPageField<long>(page, "_appearanceGeneration");
                // BeginAsyncVoid owns the combined BCL completion count. Invoke
                // this real overlapping appearance without replacing that waiter.
                IssuedPageLifecycle(page, "OnAppearing");
                Require(ReferenceEquals(navigation.CurrentPage, page)
                    && IssuedPageField<long>(page, "_appearanceGeneration") > departed
                    && Field("_appearanceRead") is Task { IsCompleted: false }
                    && IssuedElements(page).Any(item => item.AutomationId == "sr5-career-contacts-loading")
                    && !lateCallbacks.IsCompleted && Field("_message") is null,
                    "The same page must start its new appearance before the retired save callback is released.");
                lateInput.Text = "Detached input after return";
                ((IButtonController)lateEdit).SendClicked();
                ((IButtonController)lateConfirm).SendClicked();
                ((IButtonController)lateClose).SendClicked();
                Require(probe.Previews == previewsBeforeReturn && probe.Commits == commitsBeforeLate + 1
                    && probe.Lookups == lookupsBeforeLate && ReferenceEquals(navigation.CurrentPage, page)
                    && Field("_draft") is null && Field("_review") is null,
                    "Retired controls must remain inert while the returned appearance overlaps the old callback.");

                releaseCommit.Set();
                await ObserveRunContactCallbackAsync(ui, lateCallbacks, "career-contact-late-return-callbacks");
                lateCallbacks = null;
                await ui.DrainDispatchedAsyncVoidAsync();
                Require(Field("_screen") is null && ReferenceEquals(Field("_entry"), lateEntry)
                    && Field("_actions") is null
                    && Field("_pendingRecovery") is CareerContactsRecovery lateRecovery && lateRecovery.Pending == pending
                    && ReferenceEquals(lateRecovery.Entry, lateEntry)
                    && lateRecovery.Entry.Owner == lateEntry.Owner
                    && lateRecovery.Entry.Runner.SameSelection(lateEntry.Runner)
                    && journal.Read(lateEntry.Owner, lateEntry.Runner.WorkspaceId) == pending
                    && Field("_draft") is null && Field("_review") is null && Field("_message") is null
                    && !lateConfirm.IsEnabled && probe.LostCommitResults == 1
                    && probe.Previews == previewsBeforeReturn && probe.Commits == commitsBeforeLate + 1
                    && probe.Lookups == lookupsBeforeLate
                    && !IssuedElements(page).Any(item => item.AutomationId is "sr5-career-contacts-add" or "sr5-career-contact-confirm"
                        || item.AutomationId?.StartsWith("sr5-career-contact-edit-", StringComparison.Ordinal) == true)
                    && !IssuedElements(page).OfType<Label>().Any(label => label.Text == savedNotes || label.Text == lateNotes),
                    "A late lost result must leave only explicit recovery available, with durable evidence and no stale contacts, success notice or new change.");
                probe.LoseNextLookupResult = true;
                await Click(Find("sr5-career-contact-recover"), Sr5CareerFlowStrings.Text("Checking…"));
                Require(probe.LostLookupResults == 1 && probe.Commits == commitsBeforeLate + 1
                    && probe.Lookups == lookupsBeforeLate + 1 && Field("_screen") is null
                    && Field("_actions") is null
                    && Field("_pendingRecovery") is CareerContactsRecovery retryRecovery && retryRecovery.Pending == pending
                    && journal.Read(lateEntry.Owner, lateEntry.Runner.WorkspaceId) == pending
                    && !IssuedElements(page).Any(item => item.AutomationId == "sr5-career-contacts-add"),
                    "A lost recovery lookup must retain the same explicit retry and journal without exposing a new change.");
                RequireSameRewardDocument(lateSaved, ReadRunContactFixture(runtime));
                await Click(Find("sr5-career-contact-recover"), Sr5CareerFlowStrings.Text("Checking…"));
                var lateReturned = (CareerContactsScreen)Field("_screen")!;
                Require(probe.Previews == previewsBeforeReturn && probe.Commits == commitsBeforeLate + 1
                    && probe.Lookups == lookupsBeforeLate + 2
                    && probe.LastLookup?.Receipt is { } recovered && CharacterCareerContactsTransaction.IsCoherent(recovered)
                    && recovered.Command == receipt.Command && recovered.CommandDigest == receipt.CommandDigest
                    && recovered.ReceiptDigest == receipt.ReceiptDigest
                    && journal.Read(lateEntry.Owner, lateEntry.Runner.WorkspaceId) is null
                    && Field("_actions") is CareerContactsActions { Pending: null }
                    && lateReturned.Entry.Owner == lateEntry.Owner && lateReturned.Entry.Runner.SameSelection(lateEntry.Runner)
                    && lateReturned.Entry.Runner.SavedRevision == lateSaved.SavedRevision
                    && coordinator.IsCareerContactsScreenCurrent(lateReturned)
                    && lateReturned.Section.Contacts.Single(contact => Guid.TryParse(contact.Guid, out var id) && id == contactId).Notes == lateNotes,
                    "Explicit recovery must reuse the exact saved receipt, refresh contacts and clear durable evidence without a second mutation.");
                RequireSameRewardDocument(lateSaved, ReadRunContactFixture(runtime));
                Console.WriteLine($"PASS lost Career contact result and late same-page callback: linked={account is not null}, exact receipt, one commit, explicit recovery.");
            }
            finally
            {
                probe.AfterCommit = null;
                releaseCommit.Set();
                if (lateCallbacks is not null)
                    await ObserveRunContactCallbackAsync(ui, lateCallbacks, "career-contact-late-return-cleanup");
            }

            var throwingReturn = await VerifyCareerContactsThrowingReadRecoveryAsync(runtime, ui, page,
                navigation, probe, journal, contactId);
            page = throwingReturn.Page;
            var beforeAba = (CareerSocialEntry)Field("_entry")!;
            var previousClose = Find("sr5-career-contacts-close");
            var guardedEdit = Find("sr5-career-contact-edit-" + index.ToString(CultureInfo.InvariantCulture));
            IssuedPageLifecycle(page, "OnDisappearing");
            await navigation.PushAsync(new ContentPage());
            var originalWorkspace = runtime.Id;
            if (account is not null)
            {
                await account.Account.UnlinkAsync();
                await AwaitNativeAccountOwnerInitializationAsync(runtime, account, account.Owner.Capture());
                await account.LinkAsync("run-contacts-A", "run-contacts-grant-A");
                await AwaitNativeAccountOwnerInitializationAsync(runtime, account, account.Owner.Capture());
            }
            else
            {
                await runtime.LoadRunnerAsync();
                runtime.Id = originalWorkspace;
            }
            await coordinator.SwitchWorkspaceAsync(coordinator.State.OpenWorkspaces.Single(workspace => workspace.Id == originalWorkspace));
            var afterAba = coordinator.CaptureCareerSocialEntry()!;
            Require(afterAba.Runner.WorkspaceId == beforeAba.Runner.WorkspaceId
                && (account is not null
                    ? afterAba.Owner.Owner == beforeAba.Owner.Owner && afterAba.Owner != beforeAba.Owner
                    : afterAba.Owner == beforeAba.Owner && !afterAba.Runner.SameSelection(beforeAba.Runner)),
                "The negative return case must exercise an actual owner or runner-selection ABA transition.");
            calls = probe.Calls;
            await navigation.PopAsync();
            await Appear();
            await Click(guardedEdit);
            await TapRetiredConfirm();
            Require(await coordinator.LoadCareerContactsRecoveryAsync(beforeAba, () => true, default) is null
                && await coordinator.RecoverCareerContactsAsync(throwingReturn.Recovery, () => true, default) is null,
                "An old owner stamp or activation must refuse both pending-only admission and an issued recovery capability.");
            Require(probe.Calls == calls && ReferenceEquals(Field("_entry"), beforeAba)
                && Field("_screen") is null && Field("_pendingRecovery") is null && Field("_actions") is null
                && Field("_draft") is null && Field("_review") is null && Field("_message") is null
                && !IssuedElements(page).Any(item => item.AutomationId == "sr5-career-contacts-reload"
                    || item.AutomationId?.StartsWith("sr5-career-contact-", StringComparison.Ordinal) == true)
                && !IssuedElements(page).OfType<Label>().Any(label => label.Text == savedNotes || label.Text == lateNotes),
                "Owner/selection ABA must keep the old page blocked without reads, stale controls or contact disclosure.");
            await Click(previousClose);
            Require(ReferenceEquals(navigation.CurrentPage, page)
                && IssuedElements(page).Any(item => item.AutomationId == "sr5-career-contacts-runner-changed"),
                "Only the new appearance may close the unavailable Contacts page.");
            var close = Find("sr5-career-contacts-close");
            Require(close.IsEnabled && page.Content is Grid layout
                && layout.Children.OfType<ScrollView>().SingleOrDefault() is { } scroll
                && !IssuedElements(scroll).Contains(close),
                "Close must remain reachable outside the scrolling contact list.");
            var priorStack = page.Navigation.NavigationStack.ToArray();
            Require(priorStack.Length >= 2 && ReferenceEquals(priorStack[^1], page),
                "SETUP: stale Contacts must be the current page.");
            await Click(close);
            await Click(close);
            Require(probe.Calls == calls && ReferenceEquals(navigation.CurrentPage, priorStack[^2])
                && priorStack[^2].Navigation.NavigationStack.SequenceEqual(priorStack.SkipLast(1)),
                "Close must leave the changed Contacts page exactly once without reading or mutating either runner.");
            Console.WriteLine($"PASS saved Career contact return: linked={account is not null}, one commit per edit, explicit lookup, stale controls and selection changes blocked.");
        }
        finally
        {
            shellProbe.BeforeSync = null;
            IssuedPageLifecycle(page, "OnDisappearing");
            foreach (var original in originals) original.Key.SetValue(coordinator, original.Value);
            GC.KeepAlive(navigation);
        }
    }

    private static async Task<(CareerContactsPage Page, CareerContactsRecovery Recovery)> VerifyCareerContactsThrowingReadRecoveryAsync(
        NativeRewardRuntime runtime, IssuedPageUiContext ui, CareerContactsPage page, NavigationPage navigation,
        CareerContactsReturnServiceProbe probe, CareerContactsJournal journal, Guid contactId)
    {
        var coordinator = runtime.Coordinator;
        object? Field(string name) => typeof(CareerContactsPage).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page);
        Button Find(string id) => IssuedElements(page).OfType<Button>().Single(button => button.AutomationId == id);
        async Task Click(Button button, string? pendingText = null)
        {
            await ui.DrainDispatchedAsyncVoidAsync();
            var callback = ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked());
            bool pending = pendingText is null || !button.IsEnabled && button.Text == pendingText;
            await ObserveRunContactCallbackAsync(ui, callback, button.AutomationId!);
            await ui.DrainDispatchedAsyncVoidAsync();
            Require(pending, "An explicit recovery must show progress while its original lookup is pending.");
        }
        void RequireCleared()
            => Require(Field("_screen") is null && Field("_actions") is null && Field("_pendingRecovery") is null
                && Field("_draft") is null && Field("_review") is null
                && ((VerticalStackLayout)Field("_body")!).Children.Count == 0,
                "Disappearance must clear all contact projection, recovery and private editor state.");

        var entry = (CareerSocialEntry)Field("_entry")!;
        var screen = (CareerContactsScreen)Field("_screen")!;
        int index = Enumerable.Range(0, screen.Section.Contacts.Count)
            .Single(i => Guid.TryParse(screen.Section.Contacts[i].Guid, out var id) && id == contactId);
        string? oldNotes = screen.Section.Contacts[index].Notes;
        const string savedNotes = "Saved before the throwing contact projection";
        int commits = probe.Commits, lookups = probe.Lookups, lostResults = probe.LostCommitResults;
        await Click(Find("sr5-career-contact-edit-" + index.ToString(CultureInfo.InvariantCulture)));
        var input = IssuedElements(page).OfType<Entry>().Single(item => item.AutomationId == "sr5-career-contact-draft-notes");
        input.Text = savedNotes;
        await Click(Find("sr5-career-contact-preview"));
        var confirm = Find("sr5-career-contact-confirm");
        var review = (CareerContactsReview)Field("_review")!;
        int previews = probe.Previews;
        var commitReached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var releaseCommit = new ManualResetEventSlim();
        probe.AfterCommit = () => { commitReached.TrySetResult(); releaseCommit.Wait(); };
        probe.LoseNextCommitResult = true;
        Task? callbacks = null;
        bool completed = false;
        try
        {
            await ui.DrainDispatchedAsyncVoidAsync();
            callbacks = ui.BeginAsyncVoid(() => ((IButtonController)confirm).SendClicked());
            Require(!confirm.IsEnabled && confirm.Text == PhoneStrings.Get("SavingRunnerSync", "Saving runner…"),
                "The held real commit must disable the confirmation control.");
            await ObserveRunContactCallbackAsync(ui, commitReached.Task, "career-contact-throwing-read-commit-held");
            var saved = ReadRunContactFixture(runtime);
            var pending = journal.Read(entry.Owner, entry.Runner.WorkspaceId)
                ?? throw new InvalidOperationException("The held commit must retain its pending command.");
            var receipt = probe.LastCommit?.Receipt
                ?? throw new InvalidOperationException("The held commit must provide its real receipt.");
            Require(pending is { Command.ExplicitlyConfirmed: true }
                && pending.Command == (review.Preview.Command with { ExplicitlyConfirmed = true })
                && CharacterCareerContactsTransaction.IsCoherent(receipt)
                && receipt.Command == pending.Command && receipt.CommandDigest == pending.CommandDigest
                && receipt.CommittedWorkspaceRevision == saved.SavedRevision
                && receipt.CharacterPayloadDigestAfter == CharacterCareerContactsTransaction.Hash(saved.Document.Content)
                && coordinator.State.SavedRevision == entry.Runner.SavedRevision
                && saved.SavedRevision > coordinator.State.SavedRevision
                && probe.Commits == commits + 1 && probe.Lookups == lookups && !callbacks.IsCompleted,
                "The read-failure case must begin after one real saved commit with its original receipt and pending command.");

            void RequirePendingOnly()
            {
                Require(Field("_screen") is null && Field("_actions") is null
                    && Field("_pendingRecovery") is CareerContactsRecovery recovery && recovery.Pending == pending
                    && recovery.Entry == (CareerSocialEntry)Field("_entry")!
                    && recovery.Entry.Owner == entry.Owner && recovery.Entry.Runner.SameSelection(entry.Runner)
                    && coordinator.IsCareerSocialEntryCurrent(recovery.Entry)
                    && journal.Read(entry.Owner, entry.Runner.WorkspaceId) == pending
                    && Field("_draft") is null && Field("_review") is null
                    && probe.Commits == commits + 1 && probe.Previews == previews
                    && Find("sr5-career-contact-recover") is { IsEnabled: true }
                    && !IssuedElements(page).Any(item => item.AutomationId == "sr5-career-contacts-add"
                        || item.AutomationId?.StartsWith("sr5-career-contact-", StringComparison.Ordinal) == true
                            && item.AutomationId != "sr5-career-contact-recover")
                    && !IssuedElements(page).OfType<Label>().Any(label => label.Text == oldNotes || label.Text == savedNotes),
                    "A throwing read may expose only the current pending check, never stale contacts, new edits or a replay.");
            }

            IssuedPageLifecycle(page, "OnDisappearing");
            RequireCleared();
            probe.ThrowProjectionReads = true;
            int failedReads = probe.ThrownProjectionReads;
            await navigation.PushAsync(new ContentPage());
            await navigation.PopAsync();
            IssuedPageLifecycle(page, "OnAppearing");
            Require(Field("_appearanceRead") is Task { IsCompleted: false } && !callbacks.IsCompleted,
                "The throwing projection must overlap the retired save while recovery waits for the serial gate.");
            releaseCommit.Set();
            await ObserveRunContactCallbackAsync(ui, callbacks, "career-contact-throwing-read-return");
            callbacks = null;
            await ui.DrainDispatchedAsyncVoidAsync();
            RequirePendingOnly();
            Require(probe.ThrownProjectionReads > failedReads && probe.LostCommitResults == lostResults + 1
                && probe.Lookups == lookups && Field("_message") is null && !confirm.IsEnabled,
                "The real throwing projection must retain explicit recovery without an automatic lookup or stale save notice.");

            var retiredCheck = Find("sr5-career-contact-recover");
            IssuedPageLifecycle(page, "OnDisappearing");
            RequireCleared();
            page = new CareerContactsPage(coordinator, coordinator.CaptureCareerSocialEntry()!);
            failedReads = probe.ThrownProjectionReads;
            await navigation.PushAsync(page);
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
            await ui.DrainDispatchedAsyncVoidAsync();
            RequirePendingOnly();
            Require(probe.ThrownProjectionReads > failedReads && probe.Lookups == lookups,
                "A fresh page with no previous projection must recover the same pending operation after its read throws.");
            int calls = probe.Calls;
            await Click(retiredCheck);
            Require(probe.Calls == calls && ReferenceEquals(navigation.CurrentPage, page),
                "A recovery control from a departed page must remain inert.");

            var oldRevisionRecovery = await coordinator.LoadCareerContactsRecoveryAsync(entry, () => true, default)
                ?? throw new InvalidOperationException("The original current entry must admit pending-only recovery.");
            failedReads = probe.ThrownProjectionReads;
            await Click(Find("sr5-career-contact-recover"), Sr5CareerFlowStrings.Text("Checking…"));
            RequirePendingOnly();
            var revised = (CareerSocialEntry)Field("_entry")!;
            Require(revised.Runner.SavedRevision == saved.SavedRevision
                && revised.Runner.SavedRevision > entry.Runner.SavedRevision
                && probe.Lookups == lookups + 1 && probe.ThrownProjectionReads >= failedReads + 2
                && probe.LastLookup?.Receipt is { } firstLookup
                && firstLookup.Command == receipt.Command && firstLookup.CommandDigest == receipt.CommandDigest
                && firstLookup.ReceiptDigest == receipt.ReceiptDigest,
                "Failed readback after a clean presenter advance must retain the original lookup and pending check at the new revision.");
            Require(await coordinator.LoadCareerContactsRecoveryAsync(entry, () => true, default) is null
                && await coordinator.RecoverCareerContactsAsync(oldRevisionRecovery, () => true, default) is null
                && probe.Lookups == lookups + 1,
                "A previous saved revision must not admit or dispatch pending-only recovery after the presenter advances.");
            RequireSameRewardDocument(saved, ReadRunContactFixture(runtime));
            // Keep a separately issued capability to verify real owner/activation ABA refusal below.
            var retainedRecovery = await coordinator.LoadCareerContactsRecoveryAsync(revised, () => true, default)
                ?? throw new InvalidOperationException("The clean revised entry must admit pending-only recovery.");
            Require(await coordinator.LoadCareerContactsRecoveryAsync(revised, () => false, default) is null
                && await coordinator.RecoverCareerContactsAsync(retainedRecovery, () => false, default) is null,
                "A departed page predicate must refuse pending admission and recovery.");

            probe.ThrowProjectionReads = false;
            await Click(Find("sr5-career-contact-recover"), Sr5CareerFlowStrings.Text("Checking…"));
            var returned = (CareerContactsScreen)Field("_screen")!;
            Require(probe.Commits == commits + 1 && probe.Previews == previews && probe.Lookups == lookups + 2
                && probe.LastLookup?.Receipt is { } recovered && CharacterCareerContactsTransaction.IsCoherent(recovered)
                && recovered.Command == receipt.Command && recovered.CommandDigest == receipt.CommandDigest
                && recovered.ReceiptDigest == receipt.ReceiptDigest
                && journal.Read(entry.Owner, entry.Runner.WorkspaceId) is null
                && Field("_pendingRecovery") is null && Field("_actions") is CareerContactsActions { Pending: null }
                && returned.Entry.Owner == entry.Owner && returned.Entry.Runner.SameSelection(entry.Runner)
                && returned.Entry.Runner.SavedRevision == saved.SavedRevision
                && coordinator.IsCareerContactsScreenCurrent(returned)
                && returned.Section.Contacts.Single(contact => Guid.TryParse(contact.Guid, out var id) && id == contactId).Notes == savedNotes,
                "Only a later explicit check with verified readback may clear pending evidence and show the saved contacts, with one commit.");
            RequireSameRewardDocument(saved, ReadRunContactFixture(runtime));
            IssuedPageLifecycle(page, "OnDisappearing");
            RequireCleared();
            probe.ThrowProjectionReads = true;
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
            await ui.DrainDispatchedAsyncVoidAsync();
            Require(Field("_screen") is null && Field("_actions") is null && Field("_pendingRecovery") is null
                && Field("_draft") is null && Field("_review") is null
                && !IssuedElements(page).Any(item => item.AutomationId is "sr5-career-contact-recover" or "sr5-career-contacts-add")
                && journal.Read(entry.Owner, entry.Runner.WorkspaceId) is null
                && probe.Commits == commits + 1 && probe.Previews == previews && probe.Lookups == lookups + 2,
                "A failed projection with no pending journal must not manufacture recovery or enable a new request.");
            probe.ThrowProjectionReads = false;
            await Click(Find("sr5-career-contacts-reload"));
            Require(Field("_screen") is CareerContactsScreen reloaded && coordinator.IsCareerContactsScreenCurrent(reloaded)
                && Field("_actions") is CareerContactsActions { Pending: null }
                && probe.Commits == commits + 1 && probe.Previews == previews && probe.Lookups == lookups + 2,
                "An ordinary reload after recovery must restore only the verified saved contacts without replay.");
            RequireSameRewardDocument(saved, ReadRunContactFixture(runtime));
            completed = true;
            Console.WriteLine("PASS throwing Career contact read recovery: held real commit, fresh page, revised readback, original lookup, no stale contacts.");
            return (page, retainedRecovery);
        }
        finally
        {
            probe.AfterCommit = null;
            probe.ThrowProjectionReads = false;
            releaseCommit.Set();
            if (callbacks is not null)
                await ObserveRunContactCallbackAsync(ui, callbacks, "career-contact-throwing-read-cleanup");
            if (!completed) IssuedPageLifecycle(page, "OnDisappearing");
        }
    }

    public class CareerContactsReturnServiceProbe : DispatchProxy
    {
        internal ICharacterCareerContactsService Inner = null!;
        internal int Calls, Reads, Previews, Commits, Lookups;
        internal bool LoseNextCommitResult, LoseNextLookupResult;
        internal int LostCommitResults, LostLookupResults;
        internal bool ThrowProjectionReads;
        internal int ThrownProjectionReads;
        internal CharacterCareerContactsResult? LastCommit, LastLookup;
        internal Action? AfterCommit;

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            ArgumentNullException.ThrowIfNull(method);
            Calls++;
            switch (method.Name)
            {
                case "Read": Reads++; break;
                case "Preview": Previews++; break;
                case "Commit": Commits++; break;
                case "Lookup": Lookups++; break;
            }
            try
            {
                var result = method.Invoke(Inner, args);
                if (method.Name == "Read" && ThrowProjectionReads)
                {
                    ThrownProjectionReads++;
                    throw new IOException("Synthetic lost contact projection after real service read.");
                }
                if (method.Name == "Lookup")
                {
                    LastLookup = (CharacterCareerContactsResult?)result;
                    if (LoseNextLookupResult)
                    {
                        LoseNextLookupResult = false;
                        LostLookupResults++;
                        throw new IOException("Synthetic lost contact lookup result after real service completion.");
                    }
                }
                if (method.Name == "Commit")
                {
                    LastCommit = (CharacterCareerContactsResult?)result;
                    var after = AfterCommit;
                    AfterCommit = null;
                    after?.Invoke();
                }
                if (method.Name == "Commit" && LoseNextCommitResult)
                {
                    LoseNextCommitResult = false;
                    LostCommitResults++;
                    throw new IOException("Synthetic lost contact commit result after real service completion.");
                }
                return result;
            }
            catch (TargetInvocationException error) when (error.InnerException is not null)
            { ExceptionDispatchInfo.Capture(error.InnerException).Throw(); throw; }
        }
    }

    // Observation only: this bound does not cancel, retry or declare a write
    // successful. The old 30-second helper and the aggregate route stay intact.
    private static async Task ObserveRunContactCallbackAsync(IssuedPageUiContext ui, Task callback, string stage)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        using var process = System.Diagnostics.Process.GetCurrentProcess();
        var cpu = process.TotalProcessorTime;
        Console.WriteLine($"CONTACTS0136 callback start stage={stage}");
        Task joined = callback.WaitAsync(TimeSpan.FromSeconds(120));
        while (!joined.IsCompleted)
        {
            await Task.WhenAny(joined, Task.Delay(10000)).ConfigureAwait(false);
            if (joined.IsCompleted) break;
            var heartbeat = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            ui.Post(_ => heartbeat.TrySetResult(), null);
            await Task.WhenAny(heartbeat.Task, Task.Delay(1000)).ConfigureAwait(false);
            Console.WriteLine($"CONTACTS0136 callback pending stage={stage} elapsedMs={clock.ElapsedMilliseconds} cpuMs={(long)(process.TotalProcessorTime - cpu).TotalMilliseconds} uiResponsive={heartbeat.Task.IsCompletedSuccessfully}");
        }
        try { await joined.ConfigureAwait(false); }
        catch (TimeoutException error)
        { throw new IssuedPageUnjoinedException("Focused contact callback exceeded 120 seconds; stop without replay.", error); }
        Console.WriteLine($"CONTACTS0136 callback joined stage={stage} elapsedMs={clock.ElapsedMilliseconds} cpuMs={(long)(process.TotalProcessorTime - cpu).TotalMilliseconds}");
    }

    // The failure injection affects one read. Mutations use the production capability.
    private sealed class RunContactTimingProbe(IWorkspaceWizardMutationCapability inner) : IWorkspaceWizardMutationCapability
    {
        public int Commits { get; private set; }
        public bool FailNextRead { get; set; }
        public bool FailReadAfterNextAppliedCommit { get; set; }
        private static T Measure<T>(string operation, Func<T> action)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            using var process = System.Diagnostics.Process.GetCurrentProcess();
            var cpu = process.TotalProcessorTime;
            bool returned = false;
            Console.WriteLine($"CONTACTS0136 core start operation={operation}");
            try
            {
                var result = action();
                returned = true;
                return result;
            }
            finally
            {
                Console.WriteLine($"CONTACTS0136 core end operation={operation} returned={returned} elapsedMs={clock.ElapsedMilliseconds} cpuMs={(long)(process.TotalProcessorTime - cpu).TotalMilliseconds}");
            }
        }
        public CharacterRunContactsReadResult ReadWizardRunContacts(IOwnerContextAccessor owners, OwnerContextStamp owner, IOwnerContextLease lease,
            CharacterWorkspaceId id, long revision, CancellationToken token = default)
        {
            if (FailNextRead)
            {
                FailNextRead = false;
                throw new IOException("Synthetic contact read failure.");
            }
            return Measure("read", () => inner.ReadWizardRunContacts(owners, owner, lease, id, revision, token));
        }
        public WorkspaceWizardAdvancementCatalog ReadWizardAdvancement(IOwnerContextAccessor owners, OwnerContextStamp owner, IOwnerContextLease lease,
            CharacterWorkspaceId id, long revision, bool attributes, CancellationToken token = default)
            => inner.ReadWizardAdvancement(owners, owner, lease, id, revision, attributes, token);
        public WorkspaceWizardResult PreviewWizardMutation(IOwnerContextAccessor owners, OwnerContextStamp owner, IOwnerContextLease lease,
            WorkspaceWizardRequest request, CancellationToken token = default)
            => Measure("preview", () => inner.PreviewWizardMutation(owners, owner, lease, request, token));
        public WorkspaceWizardResult CommitWizardMutation(IOwnerContextAccessor owners, OwnerContextStamp owner, IOwnerContextLease lease,
            WorkspaceWizardCommand command, CancellationToken token = default)
        {
            Commits++;
            var result = Measure("commit", () => inner.CommitWizardMutation(owners, owner, lease, command, token));
            if (result.Applied && FailReadAfterNextAppliedCommit)
            {
                FailReadAfterNextAppliedCommit = false;
                FailNextRead = true;
            }
            return result;
        }
        public WorkspaceWizardResult LookupWizardMutation(IOwnerContextAccessor owners, OwnerContextStamp owner, IOwnerContextLease lease,
            WorkspaceWizardRequest request, CancellationToken token = default)
            => Measure("lookup", () => inner.LookupWizardMutation(owners, owner, lease, request, token));
    }

    private static async Task<string> CreateRunContactImportAsync(string contentRoot, Guid a, Guid b)
    {
        // Use the existing real creation/finalization setup for native saved XML.
        // A hand-written EDG-only document lacks the full current-rule semantics.
        await using var runtime = new NativeRewardRuntime(contentRoot, creationFinalization: true);
        await runtime.Coordinator.InitializeAsync();
        PrepareActualFinalizationReadyContext(runtime);
        await runtime.Shell.InitializeAsync(CancellationToken.None);
        await runtime.Presenter.InitializeAsync(CancellationToken.None);
        await runtime.Presenter.LoadAsync(runtime.Id, CancellationToken.None);
        var ready = runtime.Coordinator.LoadCreationFinalization().Value!;
        var review = await runtime.Coordinator.ReviewCreationFinalizationAsync(ready.Binding, FinalizationFixtureCash(ready));
        Require(review.Value is { CanConfirm: true }, "Run-contact import needs an actual finalization review.");
        var finalized = await runtime.Coordinator.ConfirmCreationFinalizationAsync(review.Value!, "run-contact-import");
        Require(finalized.Outcome == CharacterCreationFinalizationOutcomes.Applied,
            "Run-contact import must be finalized by Core.");
        var xml = XElement.Parse(runtime.Services.GetRequiredService<IWorkspaceStore>().Get(runtime.Id).Value!.Document.Content);
        xml.SetElementValue("name", "Run contact UI");
        xml.SetElementValue("notes", "Preserve unrelated preparation data");
        var contacts = xml.Element("contacts");
        if (contacts is null) { contacts = new XElement("contacts"); xml.Add(contacts); }
        contacts.ReplaceNodes(new[] { (Id: a, Role: "Fixer"), (Id: b, Role: "Medic") }.Select(contact =>
            new XElement("contact", new XElement("guid", contact.Id), new XElement("name", "Alex"),
                new XElement("role", contact.Role), new XElement("type", "Contact"),
                new XElement("connection", 2), new XElement("loyalty", 3))));
        contacts.Add(new XElement("contact", new XElement("name", "No ID"), new XElement("role", "Unidentified")));
        return xml.ToString(SaveOptions.DisableFormatting);
    }

    private static WorkspaceStoredDocument ReadRunContactFixture(NativeRewardRuntime runtime)
    {
        var owners = (IOwnerContextLeaseAccessor)runtime.Services.GetRequiredService<IOwnerContextAccessor>();
        var owner = owners.Capture();
        var store = (FileWorkspaceStore)runtime.Services.GetRequiredService<IWorkspaceStore>();
        // Ordinary Get deliberately refuses a retained current environment.
        var persisted = new FileWorkspaceStore(runtime.StateDirectory);
        var ordinary = owner.Owner == OwnerScope.LocalSingleUser
            ? persisted.Get(runtime.Id)
            : persisted.Get(owner.Owner, runtime.Id);
        return ordinary.Success ? ordinary.Value! : store.WithCurrentRuleEnvironment(owners, owner, runtime.Id, (saved, _) => saved);
    }

    private static async Task VerifyLegacyRunContactSelectionAsync(NativeRewardRuntime runtime, IssuedPageUiContext ui)
    {
        var coordinator = runtime.Coordinator;
        var entry = coordinator.CaptureBeforeRunEntry()!;
        var before = ReadRunContactFixture(runtime);
        var contentRevision = coordinator.State.ContentRevision;
        var savedRevision = coordinator.State.SavedRevision;
        var capability = typeof(RunnerSessionCoordinator).GetField("_runContactWorkspaces", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var original = (IWorkspaceWizardMutationCapability)capability.GetValue(coordinator)!;
        var probe = new PreparationReadProbe(original)
        {
            Result = (read, _) =>
            {
                Require(read is { Outcome: WorkspaceWizardOutcome.Legacy, Error: null, Snapshot: { Plan: null, Completed: false } }
                    && read.Snapshot.WorkspaceId == runtime.Id && read.Snapshot.ContentRevision == contentRevision,
                    "The ordinary saved runner must supply a genuine matching empty Legacy read before rule admission.");
                return read;
            }
        };
        var parent = new Sr5TableWizardPage(coordinator, Sr5TableWizardLane.BeforeRun);
        var navigation = new NavigationPage(parent);
        const string rulesId = "sr5-before-run-contact-selection-rules";
        const string selectionId = "sr5-before-run-contact-selection-entry";
        Task Appear() => JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(parent, "OnAppearing")));
        async Task Click(Button button)
        {
            await ui.DrainDispatchedAsyncVoidAsync();
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked()));
            await ui.DrainDispatchedAsyncVoidAsync();
        }
        capability.SetValue(coordinator, probe);
        try
        {
            var legacy = await coordinator.LoadRunContactsAsync(entry, default);
            Require(legacy is { RequiresSavedRules: true, Pending: null, Snapshot: null },
                "Only a genuine empty Legacy read must produce the non-editable saved-rules frame.");
            await Appear();
            var status = IssuedElements(parent).Single(x => x.AutomationId == rulesId);
            Require(status is Label statusLabel && statusLabel.Text == Sr5BeforeRunContactsPage.SavedRulesNotice,
                "Legacy contact selection must show the distinct saved-rules text status.");
            Require(!IssuedElements(parent).Any(x => x.AutomationId == selectionId),
                "A Legacy runner must have no contact-selection navigation entry.");
            string loadFailure = Sr5CareerFlowStrings.Text("Contact selection could not be loaded. Reload the saved runner.");
            Require(!IssuedElements(parent).OfType<Label>().Any(label => label.Text == loadFailure),
                "A genuine Legacy runner must not be presented as a failed contact read.");
            var maintenance = IssuedElements(parent).OfType<Button>().Single(x => x.AutomationId == "sr5-before-run-contacts");
            Require(maintenance.IsEnabled, "Legacy contact maintenance must remain usable independently of plan selection.");
            await Click(maintenance);
            Require(navigation.CurrentPage is CareerContactsPage,
                "The Legacy maintenance entry must open the real Contacts page.");
            IssuedPageLifecycle(parent, "OnDisappearing");
            IssuedPageLifecycle((CareerContactsPage)navigation.CurrentPage, "OnDisappearing");
            await navigation.PopAsync();

            // Exercise the refusal UI once; keep the malformed/stale matrix at the coordinator boundary.
            probe.Result = (read, _) => read with { Outcome = WorkspaceWizardOutcome.Rejected };
            await Appear();
            Require(!IssuedElements(parent).Any(x => x.AutomationId == rulesId)
                && !IssuedElements(parent).OfType<Button>().Any(x => x.AutomationId == selectionId && x.IsEnabled),
                "An explicit refusal must clear the Legacy status and leave no active selection route.");
            Require(IssuedElements(parent).OfType<Label>().Any(label => label.Text == loadFailure),
                "An explicit refusal must retain the contact-read error instead of the Legacy explanation.");

            Func<CharacterRunContactsReadResult, CancellationToken, CharacterRunContactsReadResult>[] failures =
            [
                (read, _) => read with { Outcome = WorkspaceWizardOutcome.Rejected },
                (read, _) => read with { Outcome = WorkspaceWizardOutcome.NotFound },
                (read, _) => read with { Error = "Injected unavailable Legacy contact rules" },
                (read, _) => read with { Snapshot = null },
                (read, _) => read with { Snapshot = read.Snapshot! with { WorkspaceId = default } },
                (read, _) => read with { Snapshot = read.Snapshot! with { ContentRevision = read.Snapshot.ContentRevision + 1 } },
                (read, _) => read with { Snapshot = read.Snapshot! with { Plan = new(Guid.NewGuid(), []) } },
                (read, _) => read with { Snapshot = read.Snapshot! with { Plan = new(Guid.Empty, []) } },
                (read, _) => read with { Snapshot = read.Snapshot! with { Completed = true } }
            ];
            foreach (var failure in failures)
            {
                probe.Result = failure;
                bool refused = false;
                try { await coordinator.LoadRunContactsAsync(entry, default); }
                catch (InvalidOperationException) { refused = true; }
                Require(refused, "Refused, stale or malformed Legacy reads must issue neither a saved-rules frame nor selection authority.");
            }
            probe.Result = null;
            var recovered = await coordinator.LoadRunContactsAsync(entry, default);
            Require(recovered is { RequiresSavedRules: true, Pending: null, Snapshot: null },
                "A later genuine Legacy read must recover the saved-rules status without selection authority.");
            Require(probe.Reads >= failures.Length + 4 && probe.NonReadCalls == 0
                && coordinator.State.ContentRevision == contentRevision && coordinator.State.SavedRevision == savedRevision,
                "Legacy status, maintenance navigation and refused reads must only observe the unchanged saved runner.");
            RequireSameRewardDocument(before, ReadRunContactFixture(runtime));
        }
        finally
        {
            IssuedPageLifecycle(parent, "OnDisappearing");
            capability.SetValue(coordinator, original);
        }
    }

    private static async Task AdmitRunContactFixtureAsync(NativeRewardRuntime runtime)
    {
        var owners = (IOwnerContextLeaseAccessor)runtime.Services.GetRequiredService<IOwnerContextAccessor>();
        var owner = owners.Capture();
        var store = (FileWorkspaceStore)runtime.Services.GetRequiredService<IWorkspaceStore>();
        var before = ReadRunContactFixture(runtime);
        Require(owners.TryAcquire(owner, out var lease), "Run-contact fixture owner must be current.");
        using (lease)
        {
            var legacy = store.ReadWizardRunContacts(owners, owner, lease!, runtime.Id, before.ContentRevision);
            Require(legacy is { Outcome: WorkspaceWizardOutcome.Legacy, Error: null, Snapshot.Plan: null }
                && legacy.Snapshot?.WorkspaceId == runtime.Id && legacy.Snapshot.ContentRevision == before.ContentRevision,
                "Only an admitted unbound empty plan may retain ordinary After Run entry.");
            Require(store.ReadWizardRunContacts(owners, owner, lease!, runtime.Id, before.ContentRevision + 1).Outcome
                == WorkspaceWizardOutcome.Rejected, "Unprepared legacy must still reject a different saved revision.");
            Require(store.ReadWizardRunContacts(owners, owner with { TransitionRevision = owner.TransitionRevision + 1 },
                lease!, runtime.Id, before.ContentRevision).Outcome == WorkspaceWizardOutcome.Rejected,
                "Unprepared legacy must still reject a stale owner stamp.");
        }
        // Same genuine capture/review/confirmation used by Core's SavedRunner.
        // This publishes complete retained sources; it never replaces the protected read.
        var bridge = new WorkspaceRoamingRuleEnvironmentBridge(store, owners, runtime.SourceResolver,
            runtime.Services.GetRequiredService<ICharacterFileQueries>());
        using var exported = bridge.Export(owner, runtime.Id);
        using var review = bridge.ReviewLocalCapture(owner, exported);
        Require(review.Result.Outcome == WorkspaceContinuationRestoreOutcome.Available,
            "Run-contact source admission failed: " + string.Join(",", review.Result.Blockers ?? []));
        var applied = bridge.ConfirmLocalCapture(review);
        Require(applied.Outcome == WorkspaceContinuationRestoreOutcome.Applied,
            "Run-contact source publication failed: " + string.Join(",", applied.Blockers ?? []));
        await ((IOwnerBoundWorkspaceRefreshPresenter)runtime.Presenter).LoadAsync(owner, runtime.Id, CancellationToken.None);
        var frame = await runtime.Coordinator.LoadRunContactsAsync(runtime.Coordinator.CaptureBeforeRunEntry()!, default);
        Require(frame.Snapshot is { Plan: null, Completed: false, Contacts.Count: 2, OmittedContactCount: 1 },
            "The real guarded read must admit the complete rule environment and original contact IDs.");
    }

    private static async Task VerifyDamagedRunContactRulesAsync(NativeRewardRuntime runtime)
    {
        string archive = Directory.EnumerateDirectories(runtime.StateDirectory, ".retained-rule-sources", SearchOption.AllDirectories)
            .SelectMany(directory => Directory.EnumerateFiles(directory, "*.bin", SearchOption.AllDirectories)).First();
        byte[] bytes = File.ReadAllBytes(archive);
        var timestamp = File.GetLastWriteTimeUtc(archive);
        var before = ReadRunContactFixture(runtime);
        var journal = new FileSr5AfterRunRewardJournalBackend(runtime.StateDirectory);
        string beforeJournal = journal.Read();
        var model = runtime.Coordinator.CreateAfterRunRewardModel(DateTime.Now);
        try
        {
            File.WriteAllBytes(archive, [0]);
            await model.InitializeAsync();
            Require(model.Status == Sr5AfterRunRewardPhoneStatus.PreparationUnavailable && !model.CanEdit,
                "Damaged retained rules must not become an unprepared legacy runner.");
            await model.PreviewAsync(CultureInfo.InvariantCulture);
            await model.ConfirmAsync();
            Require(journal.Read() == beforeJournal, "Damaged rule reads must not write a reward journal.");
        }
        finally { File.WriteAllBytes(archive, bytes); File.SetLastWriteTimeUtc(archive, timestamp); }
        RequireSameRewardDocument(before, ReadRunContactFixture(runtime));
        await model.InitializeAsync();
        Require(model.CanEdit, "Restored unchanged sources must admit the original empty plan again.");
    }

    private static async Task ReviewRunContactNoAwardAsync(Sr5AfterRunRewardPhoneModel model,
        IssuedPageUiContext ui, string reason)
    {
        Console.WriteLine($"ENTER run contacts NoAward review: {reason}");
        Task pending = Task.CompletedTask;
        var view = new Sr5AfterRunRewardView(model, action => pending = action(), () => Task.CompletedTask);
        RewardElement<CheckBox>(view, "sr5-reward-no-award").IsChecked = true;
        RewardElement<Microsoft.Maui.Controls.Editor>(view, "sr5-reward-reason").Text = reason;
        var preview = RewardElement<Button>(view, "sr5-reward-preview");
        Require(preview.IsEnabled && MinimalVisible(view).Contains(preview), "NoAward preview must be available in the native form.");
        Console.WriteLine($"ENTER run contacts native preview click: {reason}");
        await ui.BeginAsyncVoid(() => ((IButtonController)preview).SendClicked());
        await pending;
        await ui.DrainDispatchedAsyncVoidAsync();
        Require(model.CanConfirm, $"{reason} needs an issued Core review; status={model.Status}.");
        Require(CharacterAfterRunRewardProjector.IsDigest(model.Review!.Preview.Command.ExpectedCurrentBindingDigest),
            "The native review must bind the real owner-scoped current environment.");
        Console.WriteLine($"PASS run contacts guarded NoAward review: {reason}");
    }

    private static async Task VerifyAfterRunPreparationReadsAsync(NativeRewardRuntime runtime, Sr5AfterRunRewardPhoneModel model,
        IssuedPageUiContext ui)
    {
        var coordinator = runtime.Coordinator;
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var capability = typeof(RunnerSessionCoordinator).GetField("_runContactWorkspaces", flags)!;
        var journal = typeof(RunnerSessionCoordinator).GetField("_runContactsJournal", flags)!;
        var original = (IWorkspaceWizardMutationCapability)capability.GetValue(coordinator)!;
        var originalJournal = journal.GetValue(coordinator);
        var probe = new PreparationReadProbe(original);
        capability.SetValue(coordinator, probe);
        Guid rewardId = model.RewardId, operationId = model.OperationId;
        var before = ReadRunContactFixture(runtime);
        var rewardJournal = new FileSr5AfterRunRewardJournalBackend(runtime.StateDirectory);
        string beforeJournal = rewardJournal.Read();
        try
        {
            await model.InitializeAsync();
            Require(model.CanEdit && model.RewardId == rewardId, "A successful empty plan must keep the unprepared draft identity.");
            await ReviewRunContactNoAwardAsync(model, ui, "Read boundary");

            Func<CharacterRunContactsReadResult, CancellationToken, CharacterRunContactsReadResult>[] failures =
            [
                (read, _) => read with { Outcome = WorkspaceWizardOutcome.Rejected },
                (read, _) => read with { Outcome = WorkspaceWizardOutcome.NotFound },
                (read, _) => read with { Outcome = WorkspaceWizardOutcome.Legacy, Snapshot = read.Snapshot! with { Plan = new(Guid.NewGuid(), []) } },
                (read, _) => read with { Outcome = WorkspaceWizardOutcome.Legacy, Snapshot = read.Snapshot! with { Completed = true } },
                (read, _) => read with { Snapshot = null },
                (read, _) => read with { Snapshot = read.Snapshot! with { ContentRevision = read.Snapshot.ContentRevision + 1 } },
                (read, _) => read with { Snapshot = read.Snapshot! with { WorkspaceId = default } },
                (read, _) => read with { Error = "Injected unavailable preparation" },
                (read, _) => read with { Snapshot = read.Snapshot! with { Plan = new(Guid.Empty, []) } }
            ];
            foreach (var failure in failures)
            {
                probe.Result = failure;
                await model.InitializeAsync();
                Require(model.Status == Sr5AfterRunRewardPhoneStatus.PreparationUnavailable && !model.CanEdit
                    && !model.CanConfirm && model.Review is null && model.RewardId == rewardId && model.OperationId == operationId,
                    "An unavailable or wrongly bound read must block the existing draft without substituting identity or retaining review authority.");
                Require(!model.UpdateDraft(model.Draft with { Reason = "Must not edit" }), "A blocked draft cannot be edited.");
                await model.PreviewAsync(CultureInfo.InvariantCulture);
                await model.ConfirmAsync();
                var fresh = coordinator.CreateAfterRunRewardModel(DateTime.Now);
                await fresh.InitializeAsync();
                Require(!fresh.CanEdit && fresh.Status == Sr5AfterRunRewardPhoneStatus.PreparationUnavailable,
                    "A failed first read must not admit an unrelated reward.");
                RequireSameRewardDocument(before, ReadRunContactFixture(runtime));
                Require(rewardJournal.Read() == beforeJournal && probe.NonReadCalls == 0,
                    "Failed preparation reads must not write a reward journal or dispatch a contact mutation.");
                probe.Result = null;
                await model.InitializeAsync();
                Require(model.CanEdit && model.RewardId == rewardId, "A later authoritative empty read must recover the same unprepared draft.");
            }

            using var cancellation = new CancellationTokenSource();
            probe.Result = (read, _) => { cancellation.Cancel(); return read with { Snapshot = read.Snapshot! with { Plan = new(Guid.NewGuid(), []) } }; };
            var canceled = coordinator.CreateAfterRunRewardModel(DateTime.Now);
            Guid canceledId = canceled.RewardId;
            await canceled.InitializeAsync(cancellation.Token);
            Require(!canceled.CanEdit && canceled.RewardId == canceledId, "Cancellation must not publish the prepared identity or admit a fresh draft.");
            probe.Result = null;

            capability.SetValue(coordinator, null);
            var partial = coordinator.CreateAfterRunRewardModel(DateTime.Now);
            await partial.InitializeAsync();
            Require(!partial.CanEdit, "Partial contact-feature wiring must not be mistaken for a legacy host.");
            journal.SetValue(coordinator, null);
            var legacy = coordinator.CreateAfterRunRewardModel(DateTime.Now);
            Guid legacyId = legacy.RewardId;
            await legacy.InitializeAsync();
            await legacy.InitializeAsync();
            Require(legacy.CanEdit && legacy.RewardId == legacyId, "A host omitting the contact feature must retain stable ordinary After Run entry.");
            RequireSameRewardDocument(before, ReadRunContactFixture(runtime));
            Require(rewardJournal.Read() == beforeJournal && probe.NonReadCalls == 0, "Entry observation must never mutate saved state.");
        }
        finally
        {
            capability.SetValue(coordinator, original);
            journal.SetValue(coordinator, originalJournal);
        }
    }

    private static async Task VerifyPreparedRewardRecoveryAsync(NativeRewardRuntime runtime, Sr5AfterRunRewardPhoneModel reviewed)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var coordinator = runtime.Coordinator;
        var review = reviewed.Review!;
        var command = review.Preview.Command with { ExplicitlyConfirmed = true };
        var checkpoint = new Sr5AfterRunRewardCheckpoint(1, 1, review.Runner.OwnerId,
            Sr5AfterRunRewardCheckpointPhase.Confirmed, command, command.CommandDigest());
        var checkpoints = (Sr5AfterRunRewardCheckpointStore)typeof(RunnerSessionCoordinator)
            .GetField("_afterRunRewardCheckpoints", flags)!.GetValue(coordinator)!;
        Require(checkpoints.TryPrepare(checkpoint, () => coordinator.CaptureAfterRunRewardBinding(review.Runner.OwnerId) == review.Runner,
            out string blocker), "Already-issued reward fixture could not be prepared: " + blocker);
        var capability = typeof(RunnerSessionCoordinator).GetField("_runContactWorkspaces", flags)!;
        var original = (IWorkspaceWizardMutationCapability)capability.GetValue(coordinator)!;
        var probe = new PreparationReadProbe(original) { Result = (read, _) => read with { Outcome = WorkspaceWizardOutcome.Rejected } };
        var before = ReadRunContactFixture(runtime);
        capability.SetValue(coordinator, probe);
        try
        {
            var recovery = coordinator.CreateAfterRunRewardModel(DateTime.Now);
            await recovery.InitializeAsync();
            await recovery.InitializeAsync();
            Require(recovery.HasRetainedIntent && recovery.Status == Sr5AfterRunRewardPhoneStatus.Pending
                && recovery.OperationId == command.OperationId && recovery.RewardId == command.RewardId
                && recovery.Checkpoint!.CommandDigest == checkpoint.CommandDigest && probe.Reads == 0 && probe.NonReadCalls == 0,
                "Recovery must retain the already-issued command without depending on preparation or retrying it on appearance.");
            RequireSameRewardDocument(before, ReadRunContactFixture(runtime));
        }
        finally { capability.SetValue(coordinator, original); }
    }

    private static async Task VerifyRecordedRewardPreparationIndependenceAsync(NativeRewardRuntime runtime, Sr5AfterRunRewardPhoneModel recorded)
    {
        var capability = typeof(RunnerSessionCoordinator).GetField("_runContactWorkspaces", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var original = (IWorkspaceWizardMutationCapability)capability.GetValue(runtime.Coordinator)!;
        var probe = new PreparationReadProbe(original) { Result = (read, _) => read with { Outcome = WorkspaceWizardOutcome.Rejected } };
        var checkpoint = recorded.Checkpoint!;
        capability.SetValue(runtime.Coordinator, probe);
        try
        {
            await recorded.InitializeAsync();
            Require(recorded.Status == Sr5AfterRunRewardPhoneStatus.Recorded && recorded.CanContinue
                && recorded.OperationId == checkpoint.Command.OperationId && recorded.RewardId == checkpoint.Command.RewardId
                && recorded.Checkpoint == checkpoint && probe.Reads == 0,
                "A recorded reward must keep its receipt and identity without consulting a new preparation read.");
        }
        finally { capability.SetValue(runtime.Coordinator, original); }
        var historyProbe = new PreparationReadProbe(original)
        {
            Result = (read, _) => read with { Outcome = WorkspaceWizardOutcome.Rejected }
        };
        capability.SetValue(runtime.Coordinator, historyProbe);
        var history = runtime.Coordinator.CreateAfterRunRewardModel(DateTime.Now);
        try { await history.InitializeAsync(); }
        finally { capability.SetValue(runtime.Coordinator, original); }
        Require(history.Status == Sr5AfterRunRewardPhoneStatus.PreparationUnavailable
            && !history.CanEdit && history.CanReviewHistory
            && history.RecordedRewards.Any(x => x.Command.OperationId == checkpoint.Command.OperationId),
            "An unavailable preparation read must preserve verified reward history without admitting a new write.");
        var before = ReadRunContactFixture(runtime);
        await history.ResumeRecordedRewardAsync(checkpoint.Command.OperationId);
        Require(history.CanContinue && history.RewardId == checkpoint.Command.RewardId && history.OperationId == checkpoint.Command.OperationId,
            "Explicit history resume must retain the recorded identity after completion.");
        RequireSameRewardDocument(before, ReadRunContactFixture(runtime));
    }

    private sealed class PreparationReadProbe(IWorkspaceWizardMutationCapability inner) : IWorkspaceWizardMutationCapability
    {
        public Func<CharacterRunContactsReadResult, CancellationToken, CharacterRunContactsReadResult>? Result;
        public int Reads;
        public int NonReadCalls;
        public CharacterRunContactsReadResult ReadWizardRunContacts(IOwnerContextAccessor owners, OwnerContextStamp owner, IOwnerContextLease lease,
            CharacterWorkspaceId id, long revision, CancellationToken token = default)
        { Reads++; var read = inner.ReadWizardRunContacts(owners, owner, lease, id, revision, token); return Result?.Invoke(read, token) ?? read; }
        private T Unexpected<T>() { NonReadCalls++; throw new InvalidOperationException("Preparation observation dispatched a non-read call."); }
        public WorkspaceWizardAdvancementCatalog ReadWizardAdvancement(IOwnerContextAccessor owners, OwnerContextStamp owner, IOwnerContextLease lease,
            CharacterWorkspaceId id, long revision, bool attributes, CancellationToken token = default) => Unexpected<WorkspaceWizardAdvancementCatalog>();
        public WorkspaceWizardResult PreviewWizardMutation(IOwnerContextAccessor owners, OwnerContextStamp owner, IOwnerContextLease lease,
            WorkspaceWizardRequest request, CancellationToken token = default) => Unexpected<WorkspaceWizardResult>();
        public WorkspaceWizardResult CommitWizardMutation(IOwnerContextAccessor owners, OwnerContextStamp owner, IOwnerContextLease lease,
            WorkspaceWizardCommand command, CancellationToken token = default) => Unexpected<WorkspaceWizardResult>();
        public WorkspaceWizardResult LookupWizardMutation(IOwnerContextAccessor owners, OwnerContextStamp owner, IOwnerContextLease lease,
            WorkspaceWizardRequest request, CancellationToken token = default) => Unexpected<WorkspaceWizardResult>();
    }

    private sealed class RunContactsLostResponse(IWorkspaceWizardMutationCapability inner) : IWorkspaceWizardMutationCapability
    {
        public int Commits { get; private set; }
        public int Lookups { get; private set; }
        public List<(OwnerContextStamp Owner, OwnerContextStamp LeaseOwner, WorkspaceWizardRequest Request)> LookupRequests { get; } = [];
        public List<(OwnerContextStamp Owner, OwnerContextStamp LeaseOwner, CharacterWorkspaceId WorkspaceId, long Revision)> ReadRequests { get; } = [];
        public bool MissNextLookup { get; set; }
        public bool FailNextLookup { get; set; }
        public CharacterRunContactsReadResult ReadWizardRunContacts(IOwnerContextAccessor owners, OwnerContextStamp owner, IOwnerContextLease lease,
            CharacterWorkspaceId id, long revision, CancellationToken token = default)
        {
            ReadRequests.Add((owner, lease.Stamp, id, revision));
            return inner.ReadWizardRunContacts(owners, owner, lease, id, revision, token);
        }
        public WorkspaceWizardAdvancementCatalog ReadWizardAdvancement(IOwnerContextAccessor owners, OwnerContextStamp owner, IOwnerContextLease lease,
            CharacterWorkspaceId id, long revision, bool attributes, CancellationToken token = default) => inner.ReadWizardAdvancement(owners, owner, lease, id, revision, attributes, token);
        public WorkspaceWizardResult PreviewWizardMutation(IOwnerContextAccessor owners, OwnerContextStamp owner, IOwnerContextLease lease,
            WorkspaceWizardRequest request, CancellationToken token = default) => inner.PreviewWizardMutation(owners, owner, lease, request, token);
        public WorkspaceWizardResult CommitWizardMutation(IOwnerContextAccessor owners, OwnerContextStamp owner, IOwnerContextLease lease,
            WorkspaceWizardCommand command, CancellationToken token = default)
        { Commits++; var result = inner.CommitWizardMutation(owners, owner, lease, command, token); if (result.Applied) throw new IOException("Injected lost reply"); return result; }
        public WorkspaceWizardResult LookupWizardMutation(IOwnerContextAccessor owners, OwnerContextStamp owner, IOwnerContextLease lease,
            WorkspaceWizardRequest request, CancellationToken token = default)
        {
            Lookups++;
            LookupRequests.Add((owner, lease.Stamp, request));
            if (FailNextLookup) { FailNextLookup = false; throw new IOException("Injected lookup failure"); }
            if (MissNextLookup) { MissNextLookup = false; return new(WorkspaceWizardOutcome.NotFound); }
            return inner.LookupWizardMutation(owners, owner, lease, request, token);
        }
    }
}
