using Chummer.Android.Platform;
using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Chummer.Android.Native;
using Chummer.Application.Characters;
using Chummer.Contracts.Characters;
using Chummer.Application.Owners;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Owners;
using Chummer.Contracts.Workspaces;
using Chummer.Desktop.Runtime;
using Chummer.Infrastructure.Files;
using Chummer.Infrastructure.Workspaces;
using Chummer.Infrastructure.Xml;
using Chummer.Presentation.Creation;
using Chummer.Presentation.Overview;
using Chummer.Run.Contracts.Completion;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;

internal static partial class AfterRunAuthorityHarness
{
    private enum RiggerPreferenceContinuationCase
    {
        RunnerRoundTrip, RealRefreshWhileEditing,
        RenewedSession, ChangedRunner, ChangedOwner, ReloadedProfileConsent,
        PreferenceReadRetryDeclined, VerifiedOriginalRecovery
    }

    internal static async Task RunRiggerPreferencesAsync(string contentRoot)
    {
        CheckSuggestionSession();
        AssertTransitionToLocalReview(
            new CompletionReadProgress(new CompletionRoundProgress(CompletionRoundPhase.Waiting, 0, 0)), 1);
        var needs = new CharacterCreationVehicleRequirements(CharacterCreationMobilityRequirement.OwnedTransport,
            CharacterCreationDroneRequirement.OwnedDrone, 3, 1, true);
        var vehicle = Guid.NewGuid();
        var offers = new[] { Guid.NewGuid(), Guid.NewGuid() }.Select(drone =>
            new CompletionEquipmentVehicleOption(CharacterCreationFinalizationDigest.Compute(new[] { vehicle, drone }),
                "Transport + drone", needs, [vehicle, drone], 9000m, 3, 1, 0)).ToArray();
        var equipment = new CompletionEquipmentQuote(CharacterCreationFinalizationDigest.Compute(offers), [], offers, []);
        Require(offers.Select(CreationCompletionPage.VehicleActionId).Distinct(StringComparer.Ordinal).Count() == 2,
            "Two offers with the same transport and different drones need distinct controls.");
        var first = CompletionEquipmentChoices.Choose(equipment, null, offers[0].Id);
        var next = CompletionEquipmentChoices.Choose(equipment, first, offers[1].Id);
        Require(CompletionEquipmentChoices.IsValid(next) && next.VehicleOptionId == offers[1].Id
            && first.VehicleOptionId == offers[0].Id && next.ChoicesDigest == equipment.ChoicesDigest,
            "Changing drones must select the complete, reviewed pair.");
        foreach (var continuation in Enum.GetValues<RiggerPreferenceContinuationCase>())
            await RunCreationCompletionHostedDraftSelectionAsync(contentRoot, deselectOptionalQuality: false,
                checkRiggerPreferences: true, riggerContinuation: continuation);
    }

    private static string RiggerEquipmentMetadata(CharacterCreationVehicleRequirements? candidateRequirements,
        CharacterCreationVehicleRequirements requestedRequirements, CompletionEquipmentQuote? equipment,
        IReadOnlyList<string> blockers)
    {
        // Requirements contain only role enums, seat/Pilot minima and purchase permission.
        // Do not include requests, advice, catalog labels, source/option IDs or digests.
        var available = equipment is null ? "<none>"
            : string.Join("; ", equipment.Vehicles.Select(option => option.Requirements.ToString()));
        return $"Candidate vehicle requirements: {candidateRequirements?.ToString() ?? "<none>"}. "
            + $"Requested vehicle requirements: {requestedRequirements}. "
            + $"Offered vehicles: {equipment?.Vehicles.Count ?? 0}. Available vehicle requirements: [{available}]. "
            + $"Ammunition choices: {equipment?.Ammunition.Count ?? 0}. Blockers: {string.Join(",", blockers)}.";
    }

    private static async Task CheckRiggerStalePreferenceContinuationAsync(IssuedPageUiContext ui,
        NativeRewardRuntime runtime, ContinuationAccountFixture fixture, NativeQualityPeerCounters peer,
        CompletionServiceProbe service, CreationCompletionPage page, Window window,
        WorkspaceStoredDocument saved, IReadOnlyDictionary<string, string> files,
        RiggerPreferenceContinuationCase scenario, CharacterWorkspaceId? otherWorkspace, Func<Button, Task> clickAsync)
    {
        var coordinator = runtime.Coordinator;
        var owner = fixture.Owner.Capture();
        var original = coordinator.State;
        long selection = coordinator.SaveFeedbackContext.Selection;
        long appearance = IssuedPageField<long>(page, "_appearanceGeneration");
        var timeout = TimeSpan.FromSeconds(CompletionRoundLimits.MaximumCompleteSeconds);
        bool reload = scenario == RiggerPreferenceContinuationCase.ReloadedProfileConsent;
        var checking = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseSettings = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var consentShown = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Action<bool>? consentReply = null;
        bool cleaningUp = false;
        using var alerts = new IssuedPageAlerts(page, window, confirmation =>
        {
            Require(confirmation.Title == CreationCompletionPage.Copy("Ai.ConsentTitle", "Send this Finish request?"),
                "The stale Rigger continuation received an unexpected confirmation.");
            if (reload && !cleaningUp)
            {
                consentReply = accepted => confirmation.SetResult(accepted);
                consentShown.TrySetResult();
            }
            else confirmation.SetResult(!cleaningUp);
        });
        await alerts.PreflightAsync();

        // These cases invalidate real profile or runner authority without controlled session renewal.
        const string prefix = "creation-completion-vehicle-";
        T Field<T>(string id) where T : VisualElement => CompletionPageControl<T>(page, prefix + id);
        var request = CompletionPageControl<Button>(page, "creation-completion-ai-request");
        await clickAsync(request).WaitAsync(timeout);
        var transport = Field<Picker>("transport");
        var drones = Field<Picker>("drones");
        transport.SelectedIndex = drones.SelectedIndex = 1;
        var seats = Field<Entry>("seats");
        var pilot = Field<Entry>("pilot");
        var purchases = Field<Switch>("purchases");
        seats.Text = "3";
        pilot.Text = "1";
        purchases.IsToggled = true;
        var accept = Field<Button>("continue");
        var skip = Field<Button>("skip");
        var cancel = Field<Button>("cancel");
        var inputs = DraftPageField<CharacterCreationCompletionReviewInputs>(page, "_inputs");
        Require(accept.IsEnabled && coordinator.IsCreationCompletionInputsCurrent(inputs),
            "SETUP: the original runner must have current, editable Rigger preferences.");
        int preferenceReads = fixture.StarterAiPreferenceReads, requests = fixture.CompletionRequests;
        string custody = JsonSerializer.Serialize(runtime.CompletionCustody.ReadActiveRounds(), RoundTestJson);
        var custodyFiles = CustodyFiles();
        if (!reload)
            fixture.BeforeHttpResponse = () =>
            {
                if (fixture.StarterAiPreferenceReads == preferenceReads) return Task.CompletedTask;
                checking.TrySetResult();
                return releaseSettings.Task;
            };

        Task? sending = null;
        try
        {
            sending = clickAsync(accept);
            Task held = reload ? consentShown.Task : checking.Task;
            if (await Task.WhenAny(held, sending).WaitAsync(timeout) == sending)
            {
                await sending;
                throw new InvalidOperationException("The Rigger settings or consent gate was never reached.");
            }
            await held;
            Require(!sending.IsCompleted && fixture.StarterAiPreferenceReads == preferenceReads + 1
                && alerts.Titles.Count == (reload ? 1 : 0),
                "SETUP: the Rigger send must wait at the intended consent or settings gate.");
            fixture.BeforeHttpResponse = null;
            if (reload)
            {
                await runtime.Presenter.LoadAsync(saved.Id, default).WaitAsync(timeout);
                Require(!ReferenceEquals(coordinator.State.Profile, original.Profile)
                    && coordinator.SaveFeedbackContext.Selection == selection
                    && coordinator.State.ContentRevision == saved.ContentRevision
                    && coordinator.State.SavedRevision == saved.SavedRevision,
                    "SETUP: real profile reload must replace the profile at the same saved runner and selection.");
            }
            else
            {
                Require(otherWorkspace is not null, "SETUP: the round-trip runner must be seeded before shell initialization.");
                await coordinator.SwitchWorkspaceAsync(coordinator.State.OpenWorkspaces.Single(row => row.Id == otherWorkspace))
                    .WaitAsync(timeout);
                long otherSelection = coordinator.SaveFeedbackContext.Selection;
                Require(coordinator.State.WorkspaceId == otherWorkspace
                    && coordinator.State.Session.ActiveWorkspaceId == otherWorkspace && otherSelection != selection,
                    "SETUP: real A to B switch must retire the original selection.");
                await coordinator.SwitchWorkspaceAsync(coordinator.State.OpenWorkspaces.Single(row => row.Id == saved.Id))
                    .WaitAsync(timeout);
                Require(coordinator.SaveFeedbackContext.Selection != selection
                    && coordinator.SaveFeedbackContext.Selection != otherSelection && !releaseSettings.Task.IsCompleted,
                    "SETUP: real B to A return must finish with a new selection while settings remain held.");
            }
            Require(fixture.Owner.Capture() == owner && coordinator.Account.IsLinked
                && coordinator.State.DisplayOwnerContext == owner && coordinator.State.Session.OwnerContext == owner
                && coordinator.State.WorkspaceId == saved.Id && coordinator.State.Session.ActiveWorkspaceId == saved.Id
                && IssuedPageField<long>(page, "_appearanceGeneration") == appearance,
                "SETUP: invalidation must retain the linked owner, original runner and page appearance.");
            RequireNoDispatch();
            if (reload)
            {
                Require(consentReply is not null && !sending.IsCompleted,
                    "SETUP: the original positive consent must arrive only after profile reload.");
                var reply = consentReply!;
                consentReply = null;
                reply(true);
            }
            else releaseSettings.TrySetResult();
            await sending.WaitAsync(timeout);
            await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(timeout);
            RequireRejected();

            // Exercise the detached field handlers as well as late Send/Skip/Cancel gestures.
            transport.SelectedIndex = drones.SelectedIndex = 0;
            seats.Text = "4";
            pilot.Text = "2";
            purchases.IsToggled = false;
            RequireRejected();
            foreach (var stale in new[] { accept, skip, cancel, request })
            {
                ((IButtonController)stale).SendClicked();
                await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(timeout);
                RequireRejected();
            }
            ui.AssertHealthy();
            Console.WriteLine($"PASS Rigger stale continuation rejected after {scenario}, without dispatch, custody changes or restored preferences.");
        }
        finally
        {
            cleaningUp = true;
            fixture.BeforeHttpResponse = null;
            releaseSettings.TrySetResult();
            consentReply?.Invoke(false);
            if (sending is not null) await sending.WaitAsync(timeout);
        }

        Dictionary<string, string> CustodyFiles()
            => Directory.EnumerateFiles(runtime.StateDirectory, "*", SearchOption.AllDirectories)
                .Where(path => Path.GetRelativePath(runtime.StateDirectory, path)
                    .StartsWith("completion-private" + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                .ToDictionary(path => Path.GetRelativePath(runtime.StateDirectory, path),
                    path => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))), StringComparer.Ordinal);

        void RequireNoDispatch()
        {
            var actualCustodyFiles = CustodyFiles();
            Require(fixture.CompletionRequests == requests && peer.OpenCalls == 0 && peer.RoundCalls == 0
                && peer.Reviews == 0 && peer.QualityConfirmCalls == 0
                && JsonSerializer.Serialize(runtime.CompletionCustody.ReadActiveRounds(), RoundTestJson) == custody
                && actualCustodyFiles.Count == custodyFiles.Count && custodyFiles.All(pair =>
                    actualCustodyFiles.TryGetValue(pair.Key, out string? digest) && digest == pair.Value)
                && service.DraftApplyCalls == 0 && service.ApplyCalls == 0
                && !coordinator.TryGetPendingCreationCompletion(out _, out _, out _),
                "Stale Rigger work must not dispatch suggestions, change custody or prepare/apply a draft.");
            var actual = CompletionFiles(runtime);
            var delta = files.Keys.Union(actual.Keys, StringComparer.Ordinal)
                .Where(key => !files.TryGetValue(key, out string? before)
                    || !actual.TryGetValue(key, out string? after) || before != after)
                .Select(key => (files.ContainsKey(key) ? actual.ContainsKey(key) ? "modified" : "removed" : "added")
                    + " " + Classify(key)).ToArray();
            Require(delta.Length == 0,
                "A saved file changed while a Rigger request was suspended. " + string.Join(", ", delta));

            string Classify(string key)
            {
                string name = Path.GetFileName(key);
                bool workspace = Path.GetFileName(Path.GetDirectoryName(key)) == "workspaces";
                if (workspace && otherWorkspace is { } second && name == second.Value + ".json.lock")
                    return "second workspace lease";
                if (workspace && name == saved.Id.Value + ".json.lock") return "first workspace lease";
                if (workspace) return "workspace record";
                if (key.StartsWith("continuation-remote-seen-v1" + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                    return "last remote revision";
                return key.EndsWith(".lock", StringComparison.Ordinal) ? "other lease" : "other state";
            }
        }

        void RequireRejected()
        {
            RequireNoDispatch();
            Require(fixture.StarterAiPreferenceReads == preferenceReads + 1 && alerts.Titles.Count == (reload ? 1 : 0)
                && page.Suggestions.Pending is null && DraftPageField<object>(page, "_busy") is false
                && DraftPageFieldOrNull<object>(page, "_vehiclePreferenceReview") is null
                && DraftPageFieldOrNull<CompletionAssistantProposal>(page, "_proposal") is null
                && DraftPageFieldOrNull<CharacterCreationCompletionDraftReview>(page, "_draftReview") is null
                && !MinimalVisible(page).Any(row => row.AutomationId?.StartsWith(prefix, StringComparison.Ordinal) == true),
                "Stale consent/settings and detached controls must not restore old Rigger preferences or start another read.");
        }
    }

    private static async Task CheckRiggerRealRefreshWhileEditingAsync(IssuedPageUiContext ui,
        NativeRewardRuntime runtime, ContinuationAccountFixture fixture, NativeQualityPeerCounters peer,
        CompletionServiceProbe service, CreationCompletionPage page, BuildPage root,
        Window window, IssuedPageAlerts alerts,
        WorkspaceStoredDocument saved, IReadOnlyDictionary<string, string> files, Func<Button, Task> clickAsync)
    {
        var coordinator = runtime.Coordinator;
        var owner = fixture.Owner.Capture();
        long selection = coordinator.SaveFeedbackContext.Selection;
        long appearance = IssuedPageField<long>(page, "_appearanceGeneration");
        var timeout = TimeSpan.FromSeconds(CompletionRoundLimits.MaximumCompleteSeconds);
        int preferenceReads = fixture.StarterAiPreferenceReads, requests = fixture.CompletionRequests;
        int consentCount = alerts.Titles.Count;
        string custody = JsonSerializer.Serialize(runtime.CompletionCustody.ReadActiveRounds(), RoundTestJson);
        var custodyFiles = CustodyFiles();

        const string prefix = "creation-completion-vehicle-";
        T Field<T>(string id) where T : VisualElement => CompletionPageControl<T>(page, prefix + id);
        var request = CompletionPageControl<Button>(page, "creation-completion-ai-request");
        await clickAsync(request).WaitAsync(timeout);
        var transport = Field<Picker>("transport");
        var drones = Field<Picker>("drones");
        transport.SelectedIndex = drones.SelectedIndex = 1;
        var seats = Field<Entry>("seats");
        var pilot = Field<Entry>("pilot");
        var purchases = Field<Switch>("purchases");
        seats.Text = "3";
        pilot.Text = "1";
        purchases.IsToggled = true;
        var accept = Field<Button>("continue");
        var skip = Field<Button>("skip");
        var cancel = Field<Button>("cancel");
        var editing = coordinator.State;
        var inputs = DraftPageField<CharacterCreationCompletionReviewInputs>(page, "_inputs");
        VisualElement[] oldControls = [transport, drones, seats, pilot, purchases, accept, skip, cancel, request];
        Require(accept.IsEnabled && editing.Profile?.Created == false
            && coordinator.IsCreationFinalizationDisplayCurrent(editing)
            && coordinator.IsCreationCompletionInputsCurrent(inputs)
            && DraftPageFieldOrNull<object>(page, "_vehiclePreferenceReview") is not null,
            "SETUP: real refresh needs the ordinary draft's current, editable three-seat/Pilot 1 Rigger form.");

        // Exercise the real roster path without installing a retained rule environment
        // or replacing any presenter state. This ordinary draft reloads its profile.
        await coordinator.RefreshLocalRunnersAsync().WaitAsync(timeout);
        await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(timeout);
        var refreshed = coordinator.State;
        Require(!ReferenceEquals(refreshed.Profile, editing.Profile) && refreshed.Profile?.Created == false
            && fixture.Owner.Capture() == owner && coordinator.Account.IsLinked
            && refreshed.DisplayOwnerContext == owner && refreshed.Session.OwnerContext == owner
            && refreshed.WorkspaceId == saved.Id && refreshed.Session.ActiveWorkspaceId == saved.Id
            && refreshed.ContentRevision == saved.ContentRevision && refreshed.SavedRevision == saved.SavedRevision
            && coordinator.SaveFeedbackContext.Selection == selection
            && IssuedPageField<long>(page, "_appearanceGeneration") == appearance
            && !coordinator.IsCreationFinalizationDisplayCurrent(editing)
            && !coordinator.IsCreationCompletionInputsCurrent(inputs),
            "Real roster refresh must reload this ordinary draft's profile and invalidate its prior issued inputs.");
        RequireRejected();

        // Detached native field handlers and late gestures cannot revive the old review.
        transport.SelectedIndex = drones.SelectedIndex = 0;
        seats.Text = "4";
        pilot.Text = "2";
        purchases.IsToggled = false;
        RequireRejected();
        foreach (var stale in new[] { accept, skip, cancel, request })
        {
            ((IButtonController)stale).SendClicked();
            await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(timeout);
            RequireRejected();
        }
        // Use the visible return and Creation entry, never rebind the retired inputs
        // or carry a preference review across the real profile replacement.
        // Shell may represent its root by a null slot in NavigationStack.
        // Use the fixture's actual page and verify its identity again after Pop.
        long rootAppearance = IssuedPageField<long>(root, "_appearanceGeneration");
        var back = CompletionPageControl<Button>(page, "creation-completion-return");
        Require(MinimalVisible(page).Contains(back) && back.IsEnabled
            && !MinimalVisible(page).Any(control => control.AutomationId == "creation-completion-cancel"),
            "The stale form must offer an enabled navigation-only return, not an inert Discard.");
        await clickAsync(back).WaitAsync(timeout);
        DepartIfSubscribed(page);
        await JoinAppearanceAsync(root, rootAppearance);
        Require(root.Navigation.NavigationStack.Count == 1 && ReferenceEquals(Shell.Current?.CurrentPage, root),
            "Return must visibly reach Creation without discarding, applying or sending anything.");
        // Creation discards its preference session on departure. Returning to the
        // dashboard reads it once before enabling a new Starter suggestions entry.
        int freshEntryPreferenceReads = preferenceReads + 1;
        RequireNoEffects(freshEntryPreferenceReads);
        var reopen = CompletionPageControl<Button>(root, "creation-completion-open");
        Require(MinimalVisible(root).Contains(reopen) && reopen.IsEnabled,
            "Creation must offer an explicit, enabled Starter suggestions entry after real refresh.");
        await clickAsync(reopen).WaitAsync(timeout);
        var fresh = (CreationCompletionPage)root.Navigation.NavigationStack.Last();
        Require(!ReferenceEquals(fresh, page), "Explicit reopening must create a new suggestions page.");
        DepartIfSubscribed(root);
        try
        {
            using var freshAlerts = new IssuedPageAlerts(fresh, window, confirmation =>
            {
                Require(confirmation.Title == CreationCompletionPage.Copy("Ai.ConsentTitle", "Send this Finish request?"),
                    "Reopened Rigger preferences must request fresh send consent.");
                confirmation.SetResult(false); // Controlled decline: no hosted command is authorized.
            });
            await freshAlerts.PreflightAsync();
            await JoinAppearanceAsync(fresh, 0);
            var freshInputs = DraftPageField<CharacterCreationCompletionReviewInputs>(fresh, "_inputs");
            var freshDisplay = DraftPageField<CharacterOverviewState>(fresh, "_display");
            Require(!ReferenceEquals(freshInputs, inputs) && !ReferenceEquals(freshDisplay.Profile, editing.Profile)
                && coordinator.IsCreationCompletionInputsCurrent(freshInputs)
                && coordinator.IsCreationFinalizationDisplayCurrent(freshDisplay)
                && freshDisplay.WorkspaceId == saved.Id && freshDisplay.DisplayOwnerContext == owner
                && freshDisplay.Session.OwnerContext == owner && fixture.Owner.Capture() == owner
                && coordinator.SaveFeedbackContext.Selection == selection
                && DraftPageFieldOrNull<object>(fresh, "_vehiclePreferenceReview") is null
                && freshAlerts.Titles.Count == 0,
                "Reopening must issue current owner-bound inputs without transferring the retired review or consent.");
            var archetype = CompletionPageControl<Picker>(fresh, "creation-completion-archetype");
            archetype.SelectedIndex = archetype.ItemsSource.Cast<string>().ToList().IndexOf(
                CreationCompletionPage.Copy("Archetype.Rigger", "Rigger"));
            var freshRequest = CompletionPageControl<Button>(fresh, "creation-completion-ai-request");
            Require(MinimalVisible(fresh).Contains(freshRequest) && freshRequest.IsEnabled,
                "The freshly selected Rigger must offer an explicit request control.");
            await clickAsync(freshRequest).WaitAsync(timeout);
            await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(timeout);
            Require(ReferenceEquals(Shell.Current?.CurrentPage, fresh)
                && DraftPageField<object>(fresh, "_busy") is false
                && DraftPageFieldOrNull<object>(fresh, "_vehiclePreferenceReview") is not null,
                "The fresh Rigger request must finish loading its current editable preference review.");
            T FreshField<T>(string id) where T : VisualElement => CompletionPageControl<T>(fresh, prefix + id);
            var freshTransport = FreshField<Picker>("transport");
            var freshDrones = FreshField<Picker>("drones");
            var freshPurchases = FreshField<Switch>("purchases");
            var freshAccept = FreshField<Button>("continue");
            Require(freshTransport.SelectedIndex == -1 && freshDrones.SelectedIndex == -1
                && !freshPurchases.IsToggled
                && !freshAccept.IsEnabled && freshAlerts.Titles.Count == 0
                && MinimalVisible(fresh).Contains(freshAccept)
                && FreshField<Label>("validation").Text == CreationAllocationStrings.Get(
                    "Completion.VehiclePreference.NeedTransport", "missing")
                && !MinimalVisible(fresh).Any(control => control.AutomationId is
                    "creation-completion-vehicle-seats" or "creation-completion-vehicle-pilot")
                && new VisualElement[] { freshTransport, freshDrones, freshPurchases }
                    .All(control => control.IsEnabled && MinimalVisible(fresh).Contains(control))
                && oldControls.All(control => !IssuedElements(fresh).Any(element => ReferenceEquals(element, control))),
                "The new editable form must start with unselected roles and hidden minimums, without old controls or selections.");
            RequireNoEffects(freshEntryPreferenceReads);
            // Minimum entries live inside role-dependent containers. Select the
            // real pickers before resolving those entries through the visible UI.
            freshTransport.SelectedIndex = 1;
            var freshSeats = FreshField<Entry>("seats");
            Require(freshSeats.IsEnabled && freshSeats.Text == "1" && !freshAccept.IsEnabled
                && FreshField<Label>("validation").Text == CreationAllocationStrings.Get(
                    "Completion.VehiclePreference.NeedDrone", "missing")
                && !MinimalVisible(fresh).Any(control => control.AutomationId == "creation-completion-vehicle-pilot"),
                "Owned transport must reveal default seats while still requiring an explicit drone role and hiding Pilot.");
            freshDrones.SelectedIndex = 1;
            var freshPilot = FreshField<Entry>("pilot");
            Require(freshPilot.Text == "1" && freshAccept.IsEnabled
                && ReferenceEquals(freshAccept, FreshField<Button>("continue"))
                && new VisualElement[] { freshSeats, freshPilot }.All(control =>
                    control.IsEnabled && MinimalVisible(fresh).Contains(control)),
                "Selecting both owned roles must expose editable native minimum fields with valid defaults on the same form.");
            freshSeats.Text = "";
            Require(!freshAccept.IsEnabled && FreshField<Label>("validation").Text == CreationAllocationStrings.Get(
                    "Completion.VehiclePreference.InvalidSeats", "missing"),
                "The reopened form must validate edits to the visible seats field.");
            freshSeats.Text = "3";
            freshPilot.Text = "";
            Require(!freshAccept.IsEnabled && FreshField<Label>("validation").Text == CreationAllocationStrings.Get(
                    "Completion.VehiclePreference.InvalidPilot", "missing"),
                "The reopened form must validate edits to the visible Pilot field.");
            freshPilot.Text = "1";
            freshPurchases.IsToggled = true;
            Require(freshSeats.Text == "3" && freshPilot.Text == "1"
                && freshAccept.IsEnabled && MinimalVisible(fresh).Contains(freshAccept)
                && ReferenceEquals(freshAccept, FreshField<Button>("continue")) && freshAlerts.Titles.Count == 0,
                "Re-entering both roles, three seats and Pilot 1 must enable the current visible form.");
            RequireNoEffects(freshEntryPreferenceReads);
            await clickAsync(freshAccept).WaitAsync(timeout);
            await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(timeout);
            Require(freshAlerts.Titles.Count == 1
                && freshAlerts.Messages.Last().Contains("Minimum seats: 3", StringComparison.Ordinal)
                && freshAlerts.Messages.Last().Contains("Minimum drone Pilot: 1", StringComparison.Ordinal)
                && freshAlerts.Messages.Last().Contains("Allow vehicle and drone purchase suggestions: Yes", StringComparison.Ordinal)
                && FreshField<Button>("continue").IsEnabled
                && !ReferenceEquals(freshAccept, FreshField<Button>("continue"))
                && FreshField<Picker>("transport").SelectedIndex == 1 && FreshField<Picker>("drones").SelectedIndex == 1
                && FreshField<Entry>("seats").Text == "3" && FreshField<Entry>("pilot").Text == "1"
                && FreshField<Switch>("purchases").IsToggled
                && fresh.Suggestions.Pending is null && DraftPageField<object>(fresh, "_busy") is false
                && DraftPageFieldOrNull<CompletionAssistantProposal>(fresh, "_proposal") is null
                && DraftPageFieldOrNull<CharacterCreationCompletionDraftReview>(fresh, "_draftReview") is null,
                "Fresh consent must describe the re-entered preferences and decline back to an editable form without a proposal.");
            RequireNoEffects(freshEntryPreferenceReads + 1);
            // Neither old-page controls nor the now-detached consent initiator can resend.
            foreach (var stale in new[] { accept, skip, cancel, request, back, freshAccept, freshRequest })
            {
                ((IButtonController)stale).SendClicked();
                await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(timeout);
                Require(freshAlerts.Titles.Count == 1 && ReferenceEquals(Shell.Current?.CurrentPage, fresh)
                    && FreshField<Button>("continue").IsEnabled,
                    "Detached gestures must not request consent again or disturb the reopened form.");
                RequireNoEffects(freshEntryPreferenceReads + 1);
            }
        }
        finally
        {
            DepartIfSubscribed(fresh);
            await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(timeout);
        }
        ui.AssertHealthy();
        Console.WriteLine("PASS real roster refresh: stale controls rejected, visible return/reopen, fresh Rigger 3-seat/Pilot 1 consent declined without dispatch, apply, writes or replay.");

        async Task JoinAppearanceAsync(NativePageBase current, long previous)
        {
            await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(timeout);
            if (IssuedPageField<long>(current, "_appearanceGeneration") == previous)
                await ui.BeginAsyncVoid(() => IssuedPageLifecycle(current, "OnAppearing")).WaitAsync(timeout);
            await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(timeout);
            if (current is BuildPage) await current.JoinPageWorkAsync().WaitAsync(timeout);
            Require(ReferenceEquals(Shell.Current?.CurrentPage, current)
                && IssuedPageField<long>(current, "_appearanceGeneration") == previous + 1
                && IssuedPageField<int>(current, "_subscribed") == 1
                && IssuedPageField<int>(current, "_appearanceRefreshActive") == 0,
                "Reopening must finish exactly one real page appearance.");
        }

        static void DepartIfSubscribed(NativePageBase current)
        {
            if (IssuedPageField<int>(current, "_subscribed") == 1)
                IssuedPageLifecycle(current, "OnDisappearing");
        }

        void RequireNoEffects(int expectedPreferenceReads)
        {
            var actualCustodyFiles = CustodyFiles();
            Require(fixture.StarterAiPreferenceReads == expectedPreferenceReads && alerts.Titles.Count == consentCount
                && requests == 0 && fixture.CompletionRequests == 0 && peer.OpenCalls == 0 && peer.RoundCalls == 0
                && peer.Reviews == 0 && peer.QualityConfirmCalls == 0
                && service.DraftApplyCalls == 0 && service.ApplyCalls == 0
                && !coordinator.TryGetPendingCreationCompletion(out _, out _, out _)
                && !coordinator.IsCreationCompletionInputsCurrent(inputs)
                && JsonSerializer.Serialize(runtime.CompletionCustody.ReadActiveRounds(), RoundTestJson) == custody
                && actualCustodyFiles.Count == custodyFiles.Count && custodyFiles.All(pair =>
                    actualCustodyFiles.TryGetValue(pair.Key, out string? digest) && digest == pair.Value),
                "Return, reopen and declined fresh consent must not dispatch, apply, write custody or revive retired inputs.");
            AssertCompletionFilesUnchanged(runtime, files);
        }

        Dictionary<string, string> CustodyFiles()
            => Directory.EnumerateFiles(runtime.StateDirectory, "*", SearchOption.AllDirectories)
                .Where(path => Path.GetRelativePath(runtime.StateDirectory, path)
                    .StartsWith("completion-private" + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                .ToDictionary(path => Path.GetRelativePath(runtime.StateDirectory, path),
                    path => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))), StringComparer.Ordinal);

        void RequireRejected()
        {
            var actualCustodyFiles = CustodyFiles();
            var elements = IssuedElements(page).ToArray();
            var visible = MinimalVisible(page).ToArray();
            Require(fixture.StarterAiPreferenceReads == preferenceReads && alerts.Titles.Count == consentCount
                && fixture.CompletionRequests == requests && peer.OpenCalls == 0 && peer.RoundCalls == 0
                && peer.Reviews == 0 && peer.QualityConfirmCalls == 0
                && JsonSerializer.Serialize(runtime.CompletionCustody.ReadActiveRounds(), RoundTestJson) == custody
                && actualCustodyFiles.Count == custodyFiles.Count && custodyFiles.All(pair =>
                    actualCustodyFiles.TryGetValue(pair.Key, out string? digest) && digest == pair.Value)
                && service.DraftApplyCalls == 0 && service.ApplyCalls == 0
                && !coordinator.TryGetPendingCreationCompletion(out _, out _, out _)
                && page.Suggestions.Pending is null && DraftPageField<object>(page, "_busy") is false
                && !coordinator.IsCreationCompletionInputsCurrent(inputs)
                && DraftPageFieldOrNull<object>(page, "_vehiclePreferenceReview") is null
                && DraftPageFieldOrNull<CompletionAssistantProposal>(page, "_proposal") is null
                && DraftPageFieldOrNull<CharacterCreationCompletionDraftReview>(page, "_draftReview") is null
                && oldControls.All(control => !elements.Any(element => ReferenceEquals(element, control)))
                && !visible.Any(row => row.AutomationId?.StartsWith(prefix, StringComparison.Ordinal) == true),
                "Real refresh and detached Rigger controls must not consume settings/custody, dispatch or restore stale preferences.");
            Require(visible.OfType<Label>().Any(label => label.Text == CreationAllocationStrings.Get(
                    "Completion.VehiclePreference.ReviewChanged",
                    "Vehicle and drone preferences are no longer current. Return to creation and review them again before requesting suggestions.")),
                "Real refresh must visibly explain that vehicle and drone preferences need review, even when profile inputs are stale.");
            AssertCompletionFilesUnchanged(runtime, files);
        }
    }

    private static async Task CheckRiggerPreferenceReadRetryDeclinedAsync(IssuedPageUiContext ui,
        NativeRewardRuntime runtime, ContinuationAccountFixture fixture, NativeQualityPeerCounters peer,
        CompletionServiceProbe service, CreationCompletionPage page, IssuedPageAlerts alerts,
        IReadOnlyDictionary<string, string> files,
        Func<Button, Task> clickAsync)
    {
        const string prefix = "creation-completion-vehicle-";
        const string unavailable = "completion.android.preference-unavailable";
        const string access = "completion.android.preference-access";
        var timeout = TimeSpan.FromSeconds(CompletionRoundLimits.MaximumCompleteSeconds);
        var coordinator = runtime.Coordinator;
        var owner = fixture.Owner.Capture();
        var display = coordinator.State;
        long selection = coordinator.SaveFeedbackContext.Selection;
        var custodyFiles = CustodyFiles();
        int reads = fixture.StarterAiPreferenceReads, requests = fixture.CompletionRequests;
        string unavailableText = CreationCompletionPage.Copy("Ai.PreferenceUnavailable",
            "We couldn’t confirm whether AI is on for this account. Check your connection and try again. No suggestion request was sent.");
        string accessText = CreationCompletionPage.Copy("Ai.PreferenceAccess",
            "The app couldn’t access your account’s AI setting. Check your account link or continue editing manually. No suggestion request was sent.");
        int previousConsents = alerts.Titles.Count;
        int previousMessages = alerts.Messages.Count;
        T Field<T>(string id) where T : VisualElement => CompletionPageControl<T>(page, prefix + id);
        await clickAsync(CompletionPageControl<Button>(page, "creation-completion-ai-request"));
        // BuildAiAsync loads fresh policy inputs before issuing the Rigger form.
        // Freeze that form's authority before Continue; the previous page inputs
        // are not the inputs that preference failure and retry must preserve.
        var inputs = DraftPageField<CharacterCreationCompletionReviewInputs>(page, "_inputs");
        Field<Picker>("transport").SelectedIndex = 1;
        Field<Picker>("drones").SelectedIndex = 1;
        Field<Entry>("seats").Text = "3";
        Field<Entry>("pilot").Text = "1";
        Field<Switch>("purchases").IsToggled = true;
        RequireEditableForm();
        Require(fixture.StarterAiPreferenceReads == reads,
            "Opening and editing the Rigger form must not read the account AI preference.");
        Require(alerts.Titles.Count == previousConsents,
            "Opening and editing the Rigger form must not request Send consent.");
        RequireNoEffects("before preference read");
        var failedControl = Field<Button>("continue");
        var beforeResponse = fixture.BeforeHttpResponse;
        int failures = 0;
        fixture.BeforeHttpResponse = () =>
        {
            if (fixture.StarterAiPreferenceReads > reads)
            {
                failures++;
                throw new HttpRequestException("Synthetic AI preference read failure.");
            }
            return Task.CompletedTask;
        };
        try
        {
            await clickAsync(failedControl).WaitAsync(timeout);
            await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(timeout);
        }
        finally { fixture.BeforeHttpResponse = beforeResponse; }
        Require(failures == 1 && fixture.StarterAiPreferenceReads == reads + 1 && alerts.Titles.Count == previousConsents
            && DraftPageField<IReadOnlyList<string>>(page, "_blockers").Contains(unavailable)
            && MinimalVisible(page).OfType<Label>().Any(label => label.Text == unavailableText),
            "A failed preference read must report its failure on the restored form before any consent.");
        RequireEditableForm();
        RequireNoEffects("after failed preference read");
        var retry = Field<Button>("continue");
        Require(!ReferenceEquals(failedControl, retry), "A failed read must retire its issued Continue control.");
        await clickAsync(retry).WaitAsync(timeout);
        await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(timeout);
        Require(fixture.StarterAiPreferenceReads == reads + 2 && alerts.Titles.Count == previousConsents + 1
            && alerts.Messages.Count == previousMessages + 1
            && alerts.Messages.Last().Contains("Minimum seats: 3", StringComparison.Ordinal)
            && alerts.Messages.Last().Contains("Minimum drone Pilot: 1", StringComparison.Ordinal)
            && alerts.Messages.Last().Contains("Allow vehicle and drone purchase suggestions: Yes", StringComparison.Ordinal)
            && !DraftPageField<IReadOnlyList<string>>(page, "_blockers").Any(code => code is unavailable or access)
            && !MinimalVisible(page).OfType<Label>().Any(label => label.Text == unavailableText || label.Text == accessText),
            "A verified retry followed by declined Send must clear the resolved preference failure.");
        RequireEditableForm();
        RequireNoEffects("after verified retry and declined consent");
        Require(!ReferenceEquals(retry, Field<Button>("continue")), "Declined consent must retire its Continue control.");
        ((IButtonController)failedControl).SendClicked();
        ((IButtonController)retry).SendClicked();
        await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(timeout);
        Require(fixture.StarterAiPreferenceReads == reads + 2 && alerts.Titles.Count == previousConsents + 1,
            "Detached failed-read and declined-consent controls must not replay preflight or consent.");
        RequireNoEffects("after detached controls");
        Field<Picker>("transport").SelectedIndex = 0;
        Field<Picker>("transport").SelectedIndex = 1;
        Field<Picker>("drones").SelectedIndex = 0;
        Field<Picker>("drones").SelectedIndex = 1;
        Field<Entry>("seats").Text = "";
        Require(!Field<Button>("continue").IsEnabled && Field<Label>("validation").IsVisible,
            "The restored form must still reject an invalid seat minimum.");
        Field<Entry>("seats").Text = "3";
        Field<Entry>("pilot").Text = "";
        var pilotWarning = Field<Label>("validation");
        Require(!Field<Button>("continue").IsEnabled && pilotWarning.IsVisible,
            "The restored form must still reject an invalid drone Pilot minimum.");
        Field<Entry>("pilot").Text = "1";
        RequireEditableForm();
        Require(!pilotWarning.IsVisible
            && !MinimalVisible(page).Any(view => view.AutomationId == prefix + "validation"),
            "Valid edited minima must clear the local validation warning.");
        RequireNoEffects("after restored form edits");
        MinimalRequireNoMachineValues(page);
        Console.WriteLine("PASS Rigger preference read failure, verified retry and declined Send: editable 3 seats/Pilot 1, no stale error, custody or dispatch.");

        void RequireEditableForm() => Require(Field<Picker>("transport") is { IsEnabled: true, SelectedIndex: 1 }
            && Field<Picker>("drones") is { IsEnabled: true, SelectedIndex: 1 }
            && Field<Entry>("seats") is { IsEnabled: true, Text: "3" }
            && Field<Entry>("pilot") is { IsEnabled: true, Text: "1" }
            && Field<Switch>("purchases") is { IsEnabled: true, IsToggled: true }
            && Field<Button>("continue").IsEnabled,
            "Preference recovery must preserve editable roles, three seats, Pilot 1 and purchase permission.");

        void RequireNoEffects(string checkpoint)
        {
            // Report only the checkpoint and failed invariant, never account/runner
            // values, proposal payloads, custody paths or file digests.
            void Check(bool condition, string invariant)
                => Require(condition, $"Rigger preference {checkpoint}: {invariant}");

            Check(fixture.CompletionRequests == requests, "completion request count changed.");
            Check(peer.OpenCalls == 0, "an Open was dispatched.");
            Check(peer.RoundCalls == 0, "a round was dispatched.");
            Check(peer.Reviews == 0, "a quality review was dispatched.");
            Check(peer.QualityConfirmCalls == 0, "a quality confirmation was dispatched.");
            Check(runtime.CompletionCustody.ReadActiveRounds().Length == 0, "active round custody was written.");
            Check(page.Suggestions.Pending is null, "the page retained a pending Send.");
            Check(!page.Suggestions.HasOriginal, "the page retained an original request.");
            Check(DraftPageField<object>(page, "_busy") is false, "the page remained busy.");
            Check(DraftPageFieldOrNull<CompletionAssistantProposal>(page, "_proposal") is null,
                "the page retained a proposal.");
            Check(DraftPageFieldOrNull<CharacterCreationCompletionDraftReview>(page, "_draftReview") is null,
                "the page retained a draft review.");
            Check(service.DraftApplyCalls == 0, "a draft was applied.");
            Check(service.ApplyCalls == 0, "a career transition was applied.");
            Check(!coordinator.TryGetPendingCreationCompletion(out _, out _, out _),
                "the coordinator retained a pending completion.");
            Check(fixture.Owner.Capture() == owner, "owner authority changed.");
            Check(ReferenceEquals(coordinator.State, display), "runner display authority was replaced.");
            Check(ReferenceEquals(DraftPageField<CharacterCreationCompletionReviewInputs>(page, "_inputs"), inputs),
                "the issued form's input authority was replaced.");
            Check(coordinator.IsCreationCompletionInputsCurrent(inputs), "the issued form's inputs became stale.");
            Check(coordinator.SaveFeedbackContext.Selection == selection, "runner selection authority changed.");
            var actualCustodyFiles = CustodyFiles();
            Check(actualCustodyFiles.Count == custodyFiles.Count, "custody file count changed.");
            Check(custodyFiles.All(pair => actualCustodyFiles.TryGetValue(pair.Key, out string? digest)
                && digest == pair.Value), "custody file identity or content changed.");
            AssertCompletionFilesUnchanged(runtime, files);
        }

        Dictionary<string, string> CustodyFiles()
            => Directory.EnumerateFiles(runtime.StateDirectory, "*", SearchOption.AllDirectories)
                .Where(path => Path.GetRelativePath(runtime.StateDirectory, path)
                    .StartsWith("completion-private" + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                .ToDictionary(path => Path.GetRelativePath(runtime.StateDirectory, path),
                    path => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))), StringComparer.Ordinal);
    }

    private static async Task CheckRiggerPreferenceContinuationAsync(IssuedPageUiContext ui,
        NativeRewardRuntime runtime, ContinuationAccountFixture fixture, NativeQualityPeerCounters peer,
        CompletionServiceProbe service, CreationCompletionPage page, IssuedPageAlerts alerts,
        WorkspaceStoredDocument saved, IReadOnlyDictionary<string, string> files,
        RiggerPreferenceContinuationCase scenario, CharacterWorkspaceId? otherWorkspace, Func<Button, Task> clickAsync)
    {
        if (scenario == RiggerPreferenceContinuationCase.PreferenceReadRetryDeclined)
        {
            await CheckRiggerPreferenceReadRetryDeclinedAsync(ui, runtime, fixture, peer, service, page, alerts,
                files, clickAsync);
            return;
        }
        if (scenario == RiggerPreferenceContinuationCase.VerifiedOriginalRecovery)
        {
            await CheckRiggerVerifiedOriginalRecoveryAsync(ui, runtime, fixture, peer, service, page,
                alerts, saved, files, clickAsync);
            return;
        }
        var coordinator = runtime.Coordinator;
        var owner = fixture.Owner.Capture();
        long selection = coordinator.SaveFeedbackContext.Selection;
        long appearance = IssuedPageField<long>(page, "_appearanceGeneration");
        var timeout = TimeSpan.FromSeconds(CompletionRoundLimits.MaximumCompleteSeconds);
        var requirements = new CharacterCreationVehicleRequirements(CharacterCreationMobilityRequirement.OwnedTransport,
            CharacterCreationDroneRequirement.OwnedDrone, 3, 1, true);
        if (scenario == RiggerPreferenceContinuationCase.ChangedRunner)
        {
            Require(otherWorkspace is not null && otherWorkspace != saved.Id
                && coordinator.State.OpenWorkspaces.Any(row => row.Id == otherWorkspace),
                "SETUP: Rigger isolation requires a distinct runner in the current roster.");
        }

        const string prefix = "creation-completion-vehicle-";
        T Field<T>(string id) where T : VisualElement => CompletionPageControl<T>(page, prefix + id);
        var request = CompletionPageControl<Button>(page, "creation-completion-ai-request");
        await clickAsync(request);
        Require(Field<Picker>("transport").SelectedIndex == -1 && Field<Picker>("drones").SelectedIndex == -1
            && !Field<Switch>("purchases").IsToggled,
            "Cancel must discard the previous request's vehicle roles and purchase permission.");
        Field<Picker>("transport").SelectedIndex = 1;
        Field<Picker>("drones").SelectedIndex = 1;
        Field<Entry>("seats").Text = "2";
        Field<Entry>("pilot").Text = "1";
        Field<Switch>("purchases").IsToggled = true;
        var beforeRefresh = Field<Button>("continue");
        var editing = coordinator.State;
        var inputs = DraftPageField<CharacterCreationCompletionReviewInputs>(page, "_inputs");
        Require(beforeRefresh.IsEnabled && coordinator.IsCreationCompletionInputsCurrent(inputs),
            "SETUP: the Rigger form must be editable before controlled session renewal.");
        // Controlled session renewal: replace only the session reference. The ordinary
        // draft's real roster refresh reloads profile authority; it is covered separately.
        SetLoadoutState10819(runtime, editing with { Session = editing.Session with { } });
        IssuedPageLifecycle(page, "Refresh");
        await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(timeout);
        var renewed = coordinator.State;
        Require(!ReferenceEquals(renewed.Session, editing.Session) && ReferenceEquals(renewed.Profile, editing.Profile)
            && fixture.Owner.Capture() == owner && coordinator.Account.IsLinked
            && renewed.DisplayOwnerContext == owner && renewed.Session.OwnerContext == owner
            && renewed.WorkspaceId == saved.Id && renewed.Session.ActiveWorkspaceId == saved.Id
            && renewed.ContentRevision == saved.ContentRevision && renewed.SavedRevision == saved.SavedRevision
            && renewed.Profile?.Created == false && coordinator.SaveFeedbackContext.Selection == selection
            && IssuedPageField<long>(page, "_appearanceGeneration") == appearance
            && coordinator.IsCreationFinalizationDisplayCurrent(editing)
            && coordinator.IsCreationCompletionInputsCurrent(inputs)
            && ReferenceEquals(DraftPageField<CharacterCreationCompletionReviewInputs>(page, "_inputs"), inputs),
            "Controlled session renewal must preserve this runner's original profile and issued input authority.");
        Require(Field<Picker>("transport").SelectedIndex == 1 && Field<Picker>("drones").SelectedIndex == 1
            && Field<Entry>("seats").Text == "2" && Field<Entry>("pilot").Text == "1"
            && Field<Switch>("purchases").IsToggled && Field<Button>("continue").IsEnabled
            && !ReferenceEquals(beforeRefresh, Field<Button>("continue")),
            "Same-runner session renewal dropped or reset the editable Rigger preferences.");

        void EditMinimum(string name, string valid, string guidance)
        {
            var entry = Field<Entry>(name);
            var proceed = Field<Button>("continue");
            entry.Text = string.Empty;
            var validation = Field<Label>("validation");
            Require(!proceed.IsEnabled && validation.IsVisible && validation.Text == guidance,
                $"Clearing {name} must disable Continue and explain the invalid minimum.");
            entry.Text = valid;
            Require(proceed.IsEnabled && !validation.IsVisible,
                $"Restoring {name} must clear the warning and enable Continue.");
        }

        EditMinimum("seats", "3", CreationAllocationStrings.Get("Completion.VehiclePreference.InvalidSeats",
            "Enter a whole number from 1 to 100 for minimum seats."));
        // Pilot starts at 1. Change it before returning to 1 so both edits must reach the live form.
        EditMinimum("pilot", "2", CreationAllocationStrings.Get("Completion.VehiclePreference.InvalidPilot",
            "Enter a whole number from 1 to 12 for minimum drone Pilot."));
        var beforeEditsRefresh = Field<Button>("continue");
        IssuedPageLifecycle(page, "Refresh");
        await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(timeout);
        var accept = Field<Button>("continue");
        Require(!ReferenceEquals(beforeEditsRefresh, accept) && accept.IsEnabled
            && Field<Picker>("transport").SelectedIndex == 1 && Field<Picker>("drones").SelectedIndex == 1
            && Field<Entry>("seats").Text == "3" && Field<Entry>("pilot").Text == "2"
            && Field<Switch>("purchases").IsToggled,
            "Refreshing the edited form must preserve both roles, both minimums and purchase permission.");
        Field<Entry>("pilot").Text = "1";
        Require(accept.IsEnabled && Field<Entry>("seats").Text == "3" && Field<Entry>("pilot").Text == "1",
            "Editing the renewed Rigger form must enable three seats and Pilot 1.");
        AssertCompletionFilesUnchanged(runtime, files);

        int preferenceReads = fixture.StarterAiPreferenceReads, consentCount = alerts.Titles.Count;
        var checking = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseSettings = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var replyHeld = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseReply = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var commands = new List<(string Path, CompletionRoundRequest Command, JsonObject Body)>();
        var respond = fixture.CompletionResponse!;
        fixture.BeforeHttpResponse = () =>
        {
            if (fixture.StarterAiPreferenceReads == preferenceReads) return Task.CompletedTask;
            checking.TrySetResult();
            return releaseSettings.Task;
        };
        fixture.CompletionResponse = (path, body) =>
        {
            var command = body.Deserialize<CompletionRoundRequest>(RoundTestJson)!;
            commands.Add((path, command, (JsonObject)body.DeepClone()));
            if (path.Contains("/operations/", StringComparison.Ordinal))
                return new(System.Net.HttpStatusCode.NotFound);
            if (path.EndsWith("/status", StringComparison.Ordinal))
                return CompletionRaw("{\"code\":\"completion.round.unavailable\"}", System.Net.HttpStatusCode.ServiceUnavailable);
            var response = respond(path, body);
            if (path.EndsWith("/round", StringComparison.Ordinal))
            {
                // Deliberately uncertain mock result: exercise original-only recovery
                // without the quality peer's unrelated external-transport candidate.
                Require(command.Round == 1, "The unavailable Rigger round must not be replayed or advanced.");
                response.Dispose();
                return CompletionRaw("{\"code\":\"completion.round.unavailable\"}", System.Net.HttpStatusCode.ServiceUnavailable);
            }
            Require(path.EndsWith("/open", StringComparison.Ordinal), "Unexpected Rigger fixture mutation.");
            string json = response.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            response.Content.Dispose();
            response.Content = new RunnerGrantsWaitContent(async () =>
            {
                replyHeld.TrySetResult();
                await releaseReply.Task.WaitAsync(timeout);
            }, json);
            return response;
        };
        Task? sending = null;
        try
        {
            ((IButtonController)beforeRefresh).SendClicked();
            Require(fixture.StarterAiPreferenceReads == preferenceReads && commands.Count == 0,
                "A control detached by session renewal started a settings read or request.");
            sending = clickAsync(accept);
            await checking.Task.WaitAsync(TimeSpan.FromSeconds(10));
            // Only the already-started settings read stays held; allow owner linking.
            fixture.BeforeHttpResponse = null;
            Require(!sending.IsCompleted && fixture.StarterAiPreferenceReads == preferenceReads + 1
                && alerts.Titles.Count == consentCount && commands.Count == 0 && peer.OpenCalls == 0
                && CompletionPageControl<ActivityIndicator>(page, "creation-completion-read-progress").IsRunning
                && CompletionPageControl<Label>(page, "creation-completion-read-status").Text ==
                    CreationAllocationStrings.Get("Completion.Progress.CheckingPreference", "missing")
                && !MinimalVisible(page).Any(row => row.AutomationId is "creation-completion-vehicle-continue"
                    or "creation-completion-ai-request" or "creation-completion-stage-count"),
                "Renewed Rigger Send must visibly wait for settings without consent, dispatch or duplicate controls.");
            ((IButtonController)accept).SendClicked();
            ((IButtonController)request).SendClicked();

            if (scenario == RiggerPreferenceContinuationCase.ChangedRunner)
            {
                await coordinator.SwitchWorkspaceAsync(coordinator.State.OpenWorkspaces.Single(row => row.Id == otherWorkspace))
                    .WaitAsync(timeout);
                Require(fixture.Owner.Capture() == owner && coordinator.State.WorkspaceId == otherWorkspace
                    && coordinator.State.Session.ActiveWorkspaceId == otherWorkspace
                    && coordinator.SaveFeedbackContext.Selection != selection,
                    "SETUP: the real runner switch did not retire the Rigger selection.");
            }
            else if (scenario == RiggerPreferenceContinuationCase.ChangedOwner)
            {
                await fixture.LinkAsync("rigger-other-subject", "rigger-other-grant").WaitAsync(timeout);
                Require(fixture.Owner.Capture() != owner && fixture.Owner.Capture().Owner != owner.Owner
                    && coordinator.Account.IsLinked,
                    "SETUP: the real linked-account change did not replace the Rigger owner.");
            }
            releaseSettings.TrySetResult();
            if (scenario != RiggerPreferenceContinuationCase.RenewedSession)
            {
                await sending;
                await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(timeout);
                RequireRejectedContinuation();
                if (scenario == RiggerPreferenceContinuationCase.ChangedRunner)
                {
                    await coordinator.SwitchWorkspaceAsync(coordinator.State.OpenWorkspaces.Single(row => row.Id == saved.Id))
                        .WaitAsync(timeout);
                    await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(timeout);
                    Require(coordinator.State.WorkspaceId == saved.Id && coordinator.SaveFeedbackContext.Selection != selection,
                        "Returning to the original runner must not restore the retired selection generation.");
                }
                ((IButtonController)beforeRefresh).SendClicked();
                ((IButtonController)accept).SendClicked();
                ((IButtonController)request).SendClicked();
                await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(timeout);
                RequireRejectedContinuation();
                var persisted = runtime.Services.GetRequiredService<IWorkspaceStore>().Get(owner.Owner, saved.Id);
                Require(persisted.Success && persisted.Value is not null
                    && JsonSerializer.Serialize(persisted.Value, RoundTestJson) == JsonSerializer.Serialize(saved, RoundTestJson),
                    "Rejected Rigger continuation changed the original owner's saved runner.");
                ui.AssertHealthy();
                Console.WriteLine($"PASS Rigger held-settings continuation rejected after {scenario}, including delayed controls.");
                return;
            }

            // The held Open cannot finish before release. If the callback
            // settles early, surface its failure rather than waiting on an
            // unreachable fixture signal for the entire review timeout.
            if (await Task.WhenAny(replyHeld.Task, sending).WaitAsync(timeout) == sending)
            {
                await sending;
                var codes = DraftPageField<IReadOnlyList<string>>(page, "_blockers");
                var stages = page.PreviewObservations.Select(stage =>
                    $"{stage.Stage}@{stage.ElapsedMilliseconds}ms/{stage.Outcome}");
                throw new InvalidOperationException($"Rigger Send settled before Open was held (consents={alerts.Titles.Count - consentCount}, requests={commands.Count}, attempts={fixture.CompletionRequests}, custody={runtime.CompletionCustody.ReadActiveRounds().Length}). "
                    + $"Blockers {string.Join(",", codes)}. Stages {string.Join(", ", stages)}.");
            }
            await replyHeld.Task;
            var opened = commands.Single();
            var held = runtime.CompletionCustody.ReadActiveRounds().Single();
            Require(!sending.IsCompleted && opened.Path == RoundRoute + "/open"
                && opened.Command.Open is { } open && open.Intent.ArchetypeId == CompletionAssistantRules.Rigger
                && open.Intent.VehicleRequirements == requirements
                && held.SameOwner(owner) && held.CanRead(owner) && held.Workspace == saved.Id.Value
                && held.InputsDigest == inputs.SnapshotDigest
                && JsonSerializer.Serialize(held.Original, RoundTestJson) == JsonSerializer.Serialize(opened.Command, RoundTestJson)
                && peer.OpenCalls == 1 && peer.RoundCalls == 0 && alerts.Titles.Count == consentCount + 1
                && fixture.StarterAiPreferenceReads == preferenceReads + 1
                && alerts.Messages.Last().Contains("Minimum seats: 3", StringComparison.Ordinal)
                && alerts.Messages.Last().Contains("Minimum drone Pilot: 1", StringComparison.Ordinal)
                && alerts.Messages.Last().Contains("Allow vehicle and drone purchase suggestions: Yes", StringComparison.Ordinal)
                && coordinator.IsCreationFinalizationDisplayCurrent(editing)
                && coordinator.IsCreationCompletionInputsCurrent(inputs)
                // Open has no confirmed round yet. Show the wait and its exit,
                // without claiming that the provider is analyzing the runner.
                && CompletionPageControl<Label>(page, "creation-completion-read-status").Text ==
                    CreationAllocationStrings.Get("Completion.Progress.Round.Waiting", "missing")
                && CompletionPageControl<Label>(page, "creation-completion-stage-count").Text ==
                    CreationAllocationStrings.Get("Completion.Progress.Round.Unknown", "missing")
                && CompletionPageControl<Button>(page, "creation-completion-ai-cancel").IsEnabled
                && !MinimalVisible(page).Any(row => row.AutomationId is "creation-completion-vehicle-continue"
                    or "creation-completion-ai-request" or "creation-completion-read-progress"
                    or "creation-completion-stage-progress"),
                "One consented, typed Rigger Open must retain exact requirements and show progress while its mock reply is held.");
            ((IButtonController)accept).SendClicked();
            ((IButtonController)request).SendClicked();
            releaseReply.TrySetResult();
            await sending;
            await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(timeout);
            Require(commands.Count == 2 && commands[1].Path == RoundRoute + "/round"
                && commands[1].Command.Round == 1 && commands[1].Command.OpenId == opened.Command.OpenId
                && peer.OpenCalls == 1 && peer.RoundCalls == 1,
                "Releasing the Rigger Open must issue only its first round, with no replay after the unavailable result.");
            var retained = runtime.CompletionCustody.ReadActiveRounds().Single();
            string identity = JsonSerializer.Serialize(retained, RoundTestJson);
            Require(retained.Original.Open?.Intent.VehicleRequirements == requirements
                && JsonSerializer.Serialize(retained.Original, RoundTestJson) == JsonSerializer.Serialize(opened.Command, RoundTestJson)
                && JsonSerializer.Serialize(retained.LastCommand, RoundTestJson) == JsonSerializer.Serialize(commands[1].Command, RoundTestJson),
                "Rigger recovery lost the typed original request or its exact dispatched round.");
            var status = RequireRecovery();
            ((IButtonController)beforeRefresh).SendClicked();
            ((IButtonController)accept).SendClicked();
            ((IButtonController)request).SendClicked();
            await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(timeout);
            Require(commands.Count == 2, "Delayed Rigger taps replayed work after the mock result settled.");
            RequireRecovery();
            await clickAsync(status);
            var recovery = commands.Skip(2).ToArray();
            string expectedRead = JsonSerializer.Serialize(retained.LastCommand with
                { Open = null, Round = null, ExpectedVersion = null, Quality = null }, RoundTestJson);
            Require(recovery.Length == 2
                && recovery[0].Path == RoundRoute + "/operations/" + CompletionHostedIdentity.OperationId(retained.LastCommand)
                && recovery[1].Path == RoundRoute + "/status"
                && recovery.All(row => JsonSerializer.Serialize(row.Command, RoundTestJson) == expectedRead
                    && JsonNode.DeepEquals(row.Body, JsonNode.Parse(expectedRead))),
                "Rigger Check original must read only the retained operation and status, preserving every request selector.");
            RequireRecovery();
            ui.AssertHealthy();
            Console.WriteLine("PASS controlled session-renewal Rigger edit: held settings/Open, one typed request, original-only recovery and no delayed replay.");

            Button RequireRecovery()
            {
                var visible = MinimalVisible(page).ToArray();
                var status = visible.OfType<Button>().SingleOrDefault(button => button.AutomationId == "creation-completion-ai-status");
                Require(status is { IsEnabled: true }
                    && status.Text == CreationCompletionPage.Copy("Ai.Status", "Check original AI request")
                    && DraftPageField<object>(page, "_busy") is false && page.Suggestions.Pending is null
                    && fixture.Owner.Capture() == owner && coordinator.Account.IsLinked
                    && coordinator.State.DisplayOwnerContext == owner && coordinator.State.Session.OwnerContext == owner
                    && coordinator.State.WorkspaceId == saved.Id && coordinator.State.Session.ActiveWorkspaceId == saved.Id
                    && coordinator.SaveFeedbackContext.Selection == selection
                    && IssuedPageField<long>(page, "_appearanceGeneration") == appearance
                    && coordinator.IsCreationFinalizationDisplayCurrent(editing)
                    && DraftPageFieldOrNull<CompletionAssistantProposal>(page, "_proposal") is null
                    && DraftPageFieldOrNull<CharacterCreationCompletionDraftReview>(page, "_draftReview") is null
                    && !visible.Any(row => row.AutomationId is "creation-completion-ai-request" or "creation-completion-ai-resume"
                        or "creation-completion-vehicle-continue" or "creation-completion-read-busy"
                        or "creation-completion-apply-draft" or "creation-completion-draft-apply" or "creation-completion-apply")
                    && runtime.CompletionCustody.ReadActiveRounds() is [var current]
                    && JsonSerializer.Serialize(current, RoundTestJson) == identity
                    && peer.OpenCalls == 1 && peer.RoundCalls == 1 && peer.Reviews == 0 && peer.QualityConfirmCalls == 0
                    && alerts.Titles.Count == consentCount + 1 && fixture.StarterAiPreferenceReads == preferenceReads + 1
                    && service.DraftApplyCalls == 0 && service.ApplyCalls == 0
                    && !coordinator.TryGetPendingCreationCompletion(out _, out _, out _),
                    "Rigger recovery must remain actionable, original-only, owner-bound and free of replay or Apply work.");
                AssertCompletionFilesUnchanged(runtime, files);
                MinimalRequireNoMachineValues(page);
                return status!;
            }
        }
        finally
        {
            fixture.BeforeHttpResponse = null;
            releaseSettings.TrySetResult();
            releaseReply.TrySetResult();
            try { if (sending is not null) await sending; }
            finally { fixture.CompletionResponse = respond; }
        }

        void RequireRejectedContinuation()
        {
            Require(commands.Count == 0 && peer.OpenCalls == 0 && peer.RoundCalls == 0
                && fixture.StarterAiPreferenceReads == preferenceReads + 1 && alerts.Titles.Count == consentCount
                && page.Suggestions.Pending is null && DraftPageField<object>(page, "_busy") is false
                && runtime.CompletionCustody.ReadActiveRounds().Length == 0
                && service.DraftApplyCalls == 0 && service.ApplyCalls == 0
                && !coordinator.TryGetPendingCreationCompletion(out _, out _, out _)
                && !MinimalVisible(page).Any(row => row.AutomationId is "creation-completion-vehicle-continue"
                    or "creation-completion-ai-request" or "creation-completion-ai-status" or "creation-completion-ai-resume"),
                "A changed runner or owner must reject the held continuation without consent, dispatch, custody or inherited controls.");
        }
    }

    // Local synthetic HTTP advice; both the equipment quote and recovered draft
    // must pass the stock owner-bound Core services. No provider or device work.
    private static async Task CheckRiggerVerifiedOriginalRecoveryAsync(IssuedPageUiContext ui,
        NativeRewardRuntime runtime, ContinuationAccountFixture fixture, NativeQualityPeerCounters peer,
        CompletionServiceProbe service, CreationCompletionPage page, IssuedPageAlerts alerts,
        WorkspaceStoredDocument saved, IReadOnlyDictionary<string, string> files, Func<Button, Task> clickAsync)
    {
        var coordinator = runtime.Coordinator;
        var owner = fixture.Owner.Capture();
        long selection = coordinator.SaveFeedbackContext.Selection;
        long appearance = IssuedPageField<long>(page, "_appearanceGeneration");
        var requirements = new CharacterCreationVehicleRequirements(CharacterCreationMobilityRequirement.OwnedTransport,
            CharacterCreationDroneRequirement.OwnedDrone, 3, 1, true);
        var respond = fixture.CompletionResponse!;
        var observe = coordinator.ObserveNativeIntentRoundtrip1480;
        CompletionOodaPreparedContext? prepared = null;
        CompletionRoundRequest? open = null;
        CompletionRoundResponse? selected = null;
        CharacterCreationCompletionPlanRequest? candidate = null;
        string? advice = null;
        DateTimeOffset deadline = default;
        var commands = new List<(string Path, CompletionRoundRequest Command)>();
        var scope = Enum.GetValues<CompletionOodaAspect>()
            .Select(aspect => new CompletionOodaScope(aspect, CompletionOodaRequirement.Evaluate)).ToArray();
        coordinator.ObserveNativeIntentRoundtrip1480 = (a, b, local, remote) =>
        {
            observe?.Invoke(a, b, local, remote);
            Require(local.Intent.VehicleRequirements == requirements && local.Intent.ArchetypeId == CompletionAssistantRules.Rigger,
                "SETUP: real preparation lost the consented Rigger requirements.");
            prepared = local with { Campaign = null, RuleSources = null, FreshEvaluation = null, OriginalReviewAdmission = null };
        };

        CompletionQualityBundleQuote Quote(CompletionQualityBundleSelection choice)
        {
            var binding = prepared!.AuthorizedBaseline.CampaignAuthority!;
            var reader = ActivatorUtilities.CreateInstance<WorkspaceContinuationCompletionReader>(runtime.Services);
            using var lifetime = new CancellationTokenSource(TimeSpan.FromSeconds(open!.Open!.Limits.MaximumSeconds));
            var exported = new WorkspaceContinuationExportService(runtime.Services.GetRequiredService<IWorkspaceStore>(),
                fixture.Owner).Export(owner, saved.Id);
            Require(exported.Success && exported.Value?.SnapshotDigest == open.Open.Selection.ContinuationDigest,
                "SETUP: Rigger quote must use the original saved continuation.");
            byte[] bytes = WorkspaceContinuationCodec.Encode(exported.Value!, 512 * 1024);
            try
            {
                return reader.EvaluateCompletionInputs(owner, bytes, 512 * 1024,
                    CharacterCreationCompletionReviewSchemas.RuleSourceExecutionV4, (fresh, sources) =>
                    {
                        Require(fresh.Success && fresh.Identity == binding.RetainedIdentity && sources is not null,
                            "SETUP: stock Rigger quote lost its retained rule sources.");
                        var live = prepared with { Inputs = fresh.Inputs!, RuleSources = sources,
                            Campaign = new(binding, (phase, token) => CharacterCreationCampaignExecutionContext.Capture(
                                new NativeQualityPeerCampaign8539(binding, phase, () => fixture.Owner.Capture() == owner), phase, token)),
                            FreshEvaluation = new((run, token) => { token.ThrowIfCancellationRequested(); run(fresh.Inputs!, sources); }) };
                        var result = CompletionQualityBundleReview.Prepare(live, candidate!, choice, scope, lifetime.Token);
                        Require(result.Quote is not null,
                            "SETUP: stock Rigger quote unavailable: " + string.Join(",", result.Blockers));
                        return result.Quote!;
                    }, lifetime.Token, sourcebookSelection: true);
            }
            finally { CryptographicOperations.ZeroMemory(bytes); }
        }

        fixture.CompletionResponse = (path, body) =>
        {
            var command = body.Deserialize<CompletionRoundRequest>(RoundTestJson)!;
            commands.Add((path, command));
            string route = path.Split('/').Last();
            if (route == "open")
            {
                Require(open is null && command.Open?.Intent.VehicleRequirements == requirements,
                    "Only one typed Open with the reviewed Rigger preferences is authorized.");
                open = command;
                deadline = DateTimeOffset.UtcNow.AddSeconds(open.Open!.Limits.MaximumSeconds);
                using var response = respond(path, body); // Reuse the controlled peer's Open/custody checks.
                return CompletionReply(CompletionObservation(open) with { DeadlineUtc = deadline, Limits = open.Open.Limits });
            }
            if (route == "round")
            {
                peer.RoundCalls++;
                // As in CompletionQualityNativeJourneyTests, the first response returns
                // feedback. The second selects the previous candidate for quality review.
                Require(peer.RoundCalls is 1 or 2 && command.Round == peer.RoundCalls
                    && command.ExpectedVersion == (peer.RoundCalls == 1 ? 1 : 3)
                    && command.OpenId == open!.OpenId
                    && runtime.CompletionCustody.ReadActiveRounds().Single().LastCommand == command,
                    "Rigger rounds must advance once in order, with durable custody.");
                if (command.Round == 1)
                    return CompletionReply(CompletionObservation(open!, 3, 2) with
                    {
                        Feedback = [new("candidate-a", "Success", [], new string('a', 64))],
                        DeadlineUtc = deadline, Limits = open!.Open!.Limits
                    });
                var retained = runtime.CompletionCustody.ReadActiveRounds().Single();
                advice = HostedDraftQualityDecision(prepared!, retained.ScopeDigest, []);
                var intent = prepared!.Intent;
                var observation = new CompletionOodaObservation(retained.ScopeDigest, 1, prepared.Inputs.SnapshotDigest,
                    intent.ArchetypeId, intent.Concept, intent.SecondaryRole, intent.PlayStyle, scope, [])
                    { Inputs = prepared.Inputs, AuthorizedBaseline = prepared.AuthorizedBaseline };
                Require(CompletionOodaDecisionReader.TryReadCandidateAdvice(System.Text.Encoding.UTF8.GetBytes(advice),
                    observation, "candidate-a", out var parsed, out var error), "SETUP: Rigger advice is invalid: " + error);
                Require(CompletionOodaRuntime.ValidateAdviceCandidate(prepared.Inputs, intent, prepared.AuthorizedBaseline,
                    scope, parsed!) is null, "SETUP: Rigger advice exceeded the actual edit permissions.");
                candidate = parsed!.Request;
                selected = CompletionObservation(open!, 5, 2) with
                {
                    State = "AwaitingQualities", CanDispatch = false, PaidStatus = "Completed",
                    Feedback = [new("candidate-a", "Success", [], new string('a', 64))],
                    Progress = "quality-review-required", DeadlineUtc = deadline, Limits = open!.Open!.Limits,
                    QualityBundle = new(0, "awaiting-review", deadline.AddHours(24).AddSeconds(-open.Open.Limits.MaximumSeconds), null, null)
                };
                return CompletionReply(selected);
            }
            if (route is "quality-status" or "status")
            {
                peer.QualityReads++;
                if (selected?.QualityBundle?.State == "confirmed") peer.ConfirmedQualityReads++;
                Require(command.OpenId == open!.OpenId && command.Open is null && command.Round is null && command.Quality is null,
                    "Rigger status must read only the original operation.");
                if (selected!.QualityBundle!.Quote is null)
                {
                    var choice = new CompletionQualityBundleSelection("suggested", prepared!.Inputs.SnapshotDigest,
                        CompletionQualityBundleReview.CandidateDigest(candidate!), candidate!.QualityOptionIds.ToArray(), [], [])
                        { SupportsQualityContactReviewV1 = open.SupportsQualityContactReviewV1 };
                    var initial = Quote(choice);
                    var equipment = initial.Equipment
                        ?? throw new InvalidOperationException("SETUP: stock Rigger quote has no equipment offers. "
                            + RiggerEquipmentMetadata(candidate!.Vehicles?.Requirements, requirements, null, initial.Blockers));
                    var offer = equipment.Vehicles.Where(option => option.Requirements == requirements)
                        .OrderBy(option => option.Cost).ThenBy(option => option.Id, StringComparer.Ordinal).FirstOrDefault();
                    string equipmentMetadata = RiggerEquipmentMetadata(candidate!.Vehicles?.Requirements, requirements,
                        equipment, initial.Blockers);
                    Require(offer is not null,
                        "SETUP: stock quote has no three-seat/Pilot-1 owned transport/drone offer. " + equipmentMetadata);
                    Require(equipment.Ammunition.Count == 0,
                        "SETUP: stock Rigger quote needs ammunition selection. " + equipmentMetadata);
                    Require(offer!.PurchaseSourceIds.Count == 2 && offer.PurchaseSourceIds.Distinct().Count() == 2
                        && offer.Seats >= requirements.MinimumSeats && offer.Pilot >= requirements.MinimumDronePilot
                        && offer.Cost > 0 && equipment.Vehicles.Count <= 64
                        && equipment.Vehicles.Select(row => row.Id).Distinct(StringComparer.Ordinal).Count() == equipment.Vehicles.Count,
                        "SETUP: stock Rigger pair must quote distinct transport and drone sources together.");
                    var selectedEquipment = CompletionEquipmentChoices.Choose(equipment, null, offer.Id);
                    choice = choice with { Equipment = selectedEquipment };
                    var quoted = Quote(choice);
                    Require(CompletionEquipmentChoices.IsValid(selectedEquipment)
                        && quoted.Equipment is { } reviewedEquipment
                        && reviewedEquipment.ChoicesDigest == selectedEquipment.ChoicesDigest
                        && reviewedEquipment.Vehicles.Any(option => option.Id == selectedEquipment.VehicleOptionId
                            && option.Requirements == requirements && option.Cost == offer.Cost
                            && option.PurchaseSourceIds.SequenceEqual(offer.PurchaseSourceIds)),
                        "SETUP: fresh stock quote changed the selected Rigger transport/drone requirements.");
                    Require(quoted.CanConfirm && quoted.Blockers.Count == 0,
                        "SETUP: stock Rigger equipment cannot be confirmed: " + string.Join(",", quoted.Blockers));
                    selected = selected with { QualityBundle = selected.QualityBundle with
                        { State = "awaiting-confirmation", Selection = choice, Quote = quoted } };
                }
                return CompletionReply(selected);
            }
            Require(route == "quality-confirm", "Unexpected Rigger mutation: " + route);
            peer.QualityConfirmCalls++;
            var quality = command.Quality!;
            Require(peer.QualityConfirmCalls == 1 && JsonSerializer.Serialize(
                runtime.CompletionCustody.ReadActiveRounds().Single().Quality?.PendingCommand, RoundTestJson)
                == JsonSerializer.Serialize(command, RoundTestJson), "Quality confirmation must have exact durable custody once.");
            var quote = Quote(quality.Selection);
            Require(quote.CanConfirm && quality.ExpectedReviewDigest == quote.ReviewDigest,
                "SETUP: fresh stock Rigger confirmation failed: " + string.Join(",", quote.Blockers));
            selected = selected! with
            {
                State = "ReadyForReview", Progress = "review-ready",
                QualityBundle = new(quality.ExpectedRevision + 1, "confirmed", selected.QualityBundle!.ExpiresUtc,
                    quality.Selection, quote) { LastOperation = new(quality.OperationId, route,
                        AndroidAccountLinkService.CompletionQualityCommandDigest(quality), quality.ExpectedRevision + 1) },
                CandidateAdvice = new("candidate-a", advice!)
                    { CandidateRound = 1, AcceptedQualities = quality.Selection, QualityReviewDigest = quote.ReviewDigest }
            };
            Require(AndroidAccountLinkService.ValidCompletionQualityObservation(selected, command),
                "SETUP: Rigger confirmation must satisfy the actual transport contract.");
            peer.ConfirmedQualityOptionIds = quality.Selection.SelectedOptionIds.ToArray();
            return CompletionReply(selected);
        };
        // The account client can translate a failed local peer into an unavailable
        // response. Preserve the concrete stock-quote failure for this test's report.
        var riggerRespond = fixture.CompletionResponse;
        Exception? peerFailure = null;
        fixture.CompletionResponse = (path, body) =>
        {
            try { return riggerRespond!(path, body); }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                peerFailure = error;
                throw;
            }
        };

        try
        {
            int preferences = fixture.StarterAiPreferenceReads, consents = alerts.Titles.Count;
            var request = CompletionPageControl<Button>(page, "creation-completion-ai-request");
            await clickAsync(request);
            T Field<T>(string id) where T : VisualElement => CompletionPageControl<T>(page, "creation-completion-vehicle-" + id);
            Field<Picker>("transport").SelectedIndex = Field<Picker>("drones").SelectedIndex = 1;
            Field<Entry>("seats").Text = "3";
            Field<Entry>("pilot").Text = "1";
            Field<Switch>("purchases").IsToggled = true;
            var accept = Field<Button>("continue");
            await clickAsync(accept);
            Require(peerFailure is null, "SETUP: real stock Rigger quote failed: " + peerFailure?.Message);
            Require(peer.OpenCalls == 1 && peer.RoundCalls == 2 && alerts.Titles.Count == consents + 1
                && fixture.StarterAiPreferenceReads == preferences + 1
                && alerts.Messages.Last().Contains("Minimum seats: 3", StringComparison.Ordinal)
                && alerts.Messages.Last().Contains("Minimum drone Pilot: 1", StringComparison.Ordinal)
                && alerts.Messages.Last().Contains("Allow vehicle and drone purchase suggestions: Yes", StringComparison.Ordinal),
                "Exactly one consented Rigger Send must reach the equipment review with one candidate and one selection round.");
            var original = runtime.CompletionCustody.ReadActiveRounds().Single();
            string originalOpen = JsonSerializer.Serialize(original.Original, RoundTestJson);
            string originalRound = JsonSerializer.Serialize(original.LastCommand, RoundTestJson);
            Require(original.SameOwner(owner) && original.CanRead(owner) && original.Workspace == saved.Id.Value
                && original.LastCommand.Round == 2 && original.InputsDigest == prepared!.Inputs.SnapshotDigest,
                "The Rigger selection round must retain owner-bound original custody.");
            Require(selected is { NextRound: 2, QualityBundle.State: "awaiting-confirmation" }
                && selected.Version == original.LastCommand.ExpectedVersion + 2
                && AndroidAccountLinkService.ValidCompletionQualityObservation(selected, original.Original)
                && original.Quality is { Revision: 0, CanConfirm: true, Confirmed: false, PendingCommand: null }
                && coordinator.CreationCompletionQualitySnapshot() is { PendingCommand: false,
                    Status: { State: "awaiting-confirmation", Quote.CanConfirm: true } }
                && peer.QualityReads == 1 && peer.QualityConfirmCalls == 0,
                "The Rigger selection checkpoint must retain its quote and expose quality review: "
                + string.Join(",", DraftPageField<IReadOnlyList<string>>(page, "_blockers")));

            // Check a premature advance against the real
            // custody fence. Only the normal Send path above may admit the quote.
            string beforeInvalidCheckpoint = JsonSerializer.Serialize(runtime.CompletionCustody.ReadActiveRounds(), RoundTestJson);
            var advancedCheckpoint = new AndroidCompletionRoundResult(AndroidCompletionRoundOutcome.Response,
                selected! with { NextRound = 3 });
            Require(!runtime.CompletionCustody.ObserveQualityRound(original, owner, advancedCheckpoint, out var rejected)
                && rejected is null && runtime.CompletionCustody.IsAvailable
                && JsonSerializer.Serialize(runtime.CompletionCustody.ReadActiveRounds(), RoundTestJson) == beforeInvalidCheckpoint,
                "A quality checkpoint that advances past the selection round must not alter Rigger custody.");
            var confirm = CompletionPageControl<Button>(page, "completion-quality-confirm");
            Require(confirm.IsEnabled && MinimalVisible(page).Contains(confirm)
                && DraftPageField<CompletionQualityChoiceDraft>(page, "_qualityDraft").CanConfirm,
                "The admitted Rigger quote must render an enabled confirmation control before local verification.");
            int failures = 0;
            string? failedCustody = null;
            service.BeforeCampaignDraftReview = () =>
            {
                Require(DraftPageFieldOrNull<CompletionAssistantProposal>(page, "_proposal") is { } attached
                    && coordinator.IsCreationCompletionProposalCurrent(attached),
                    "SETUP: fail only the actual attached Rigger proposal's local draft validation.");
                failures++;
                failedCustody = JsonSerializer.Serialize(runtime.CompletionCustody.ReadActiveRounds().Single(), RoundTestJson);
                throw new IOException("Synthetic Rigger local draft verification failure.");
            };
            await clickAsync(confirm);
            Require(peerFailure is null, "SETUP: real stock Rigger confirmation failed: " + peerFailure?.Message);
            Require(failures == 1 && service.CampaignDraftPreparations == 1 && service.DraftReviewCalls == 0,
                "The local Rigger draft verification fault must occur exactly once.");
            var status = CompletionPageControl<Button>(page, "creation-completion-ai-status");
            Require(status.IsEnabled && MinimalVisible(page).Contains(status)
                && status.Text == CreationCompletionPage.Copy("Ai.Status", "Check original AI request")
                && DraftPageField<object>(page, "_busy") is false && page.Suggestions.Pending is null
                && DraftPageField<IReadOnlyList<string>>(page, "_blockers").Contains("completion-ui-validation-failed")
                && DraftPageFieldOrNull<CharacterCreationCompletionDraftReview>(page, "_draftReview") is null
                && service.DraftApplyCalls == 0 && service.ApplyCalls == 0
                && !coordinator.TryGetPendingCreationCompletion(out _, out _, out _)
                && !MinimalVisible(page).Any(row => row.AutomationId is "creation-completion-ai-request"
                    or "creation-completion-ai-resume" or "creation-completion-apply-draft" or "creation-completion-apply")
                && JsonSerializer.Serialize(runtime.CompletionCustody.ReadActiveRounds().Single(), RoundTestJson) == failedCustody,
                "Failed verification must retain pending original custody and only actionable recovery, never Apply.");
            int beforeStale = commands.Count;
            foreach (var stale in new[] { request, accept, confirm }) ((IButtonController)stale).SendClicked();
            await ui.DrainDispatchedAsyncVoidAsync();
            Require(commands.Count == beforeStale && failures == 1, "Detached Send/confirm controls replayed Rigger work.");

            service.BeforeCampaignDraftReview = null; // Recovery now delegates to the real stock service.
            int beforeRecovery = commands.Count;
            await clickAsync(status);
            Require(peerFailure is null, "Real stock Rigger recovery failed: " + peerFailure?.Message);
            var reads = commands.Skip(beforeRecovery).ToArray();
            string expectedRead = JsonSerializer.Serialize(original.LastCommand with
                { Open = null, Round = null, ExpectedVersion = null, Quality = null }, RoundTestJson);
            Require(reads.Length > 0 && reads.All(row => row.Path == RoundRoute + "/quality-status"
                && JsonSerializer.Serialize(row.Command, RoundTestJson) == expectedRead),
                "One recovery gesture and its Core rechecks may only read the exact original confirmed operation.");
            var draft = DraftPageFieldOrNull<CharacterCreationCompletionDraftReview>(page, "_draftReview");
            Require(draft is not null && service.CampaignDraftPreparations == 2 && service.DraftReviewCalls == 1
                && coordinator.IsCreationCompletionDraftReviewCurrent(draft)
                && DraftPageFieldOrNull<CompletionAssistantProposal>(page, "_proposal") is { } proposal
                && coordinator.IsCreationCompletionProposalCurrent(proposal)
                && draft.DraftReviewDigest == CharacterCreationCompletionDraftReviewRules.ComputeDigest(draft)
                && draft.Binding.WorkspaceId == saved.Id && draft.Binding.ContentRevision == saved.ContentRevision
                && draft.Binding.SavedRevision == saved.SavedRevision
                && DraftPageFieldOrNull<CompletionAssistantProposal>(page, "_proposalNeedingStatus") is null
                && !DraftPageField<IReadOnlyList<string>>(page, "_blockers").Contains("completion-ui-validation-failed"),
                "Real stock Rigger draft verification did not recover successfully: "
                + string.Join(",", DraftPageField<IReadOnlyList<string>>(page, "_blockers")));
            var apply = CompletionPageControl<Button>(page, "creation-completion-apply-draft");
            Require(apply.IsEnabled && MinimalVisible(page).Contains(apply)
                && apply.Text == CreationCompletionPage.Copy("Draft.Apply", "Apply starter suggestions")
                && DraftPageField<object>(page, "_busy") is false && page.Suggestions.Pending is null
                && !MinimalVisible(page).Any(row => row.AutomationId is "creation-completion-ai-request" or "creation-completion-ai-resume")
                && service.DraftApplyCalls == 0 && service.ApplyCalls == 0
                && !coordinator.TryGetPendingCreationCompletion(out _, out _, out _)
                && peer.OpenCalls == 1 && peer.RoundCalls == 2 && peer.QualityConfirmCalls == 1 && peer.Reviews == 0
                && commands.Count(row => row.Path == RoundRoute + "/open") == 1
                && commands.Count(row => row.Path == RoundRoute + "/round") == 2
                && failures == 1 && alerts.Titles.Count == consents + 1 && fixture.StarterAiPreferenceReads == preferences + 1,
                "Verified Rigger preview must offer Apply without applying, reconfirming consent or resubmitting to the provider.");
            int settledRequests = commands.Count;
            ((IButtonController)status).SendClicked();
            await ui.DrainDispatchedAsyncVoidAsync();
            Require(commands.Count == settledRequests && service.CampaignDraftPreparations == 2 && service.DraftReviewCalls == 1
                && ReferenceEquals(draft, DraftPageFieldOrNull<CharacterCreationCompletionDraftReview>(page, "_draftReview")),
                "The detached recovery control must not repeat recovery or replace the verified preview.");
            var retained = runtime.CompletionCustody.ReadActiveRounds().Single();
            Require(retained.SameOwner(owner) && retained.CanRead(owner)
                && JsonSerializer.Serialize(retained.Original, RoundTestJson) == originalOpen
                && JsonSerializer.Serialize(retained.LastCommand, RoundTestJson) == originalRound
                && retained.Quality is { PendingCommand: null }
                && fixture.Owner.Capture() == owner && coordinator.State.WorkspaceId == saved.Id
                && coordinator.SaveFeedbackContext.Selection == selection
                && IssuedPageField<long>(page, "_appearanceGeneration") == appearance,
                "Successful recovery must preserve exact original custody and page/runner authority.");
            AssertCompletionFilesUnchanged(runtime, files);
            MinimalRequireNoMachineValues(page);
            ui.AssertHealthy();
            Console.WriteLine("PASS local-only Rigger: one Open/first round, one selection round, failed draft verification, one original recovery to a real verified actionable preview.");
        }
        finally
        {
            service.BeforeCampaignDraftReview = null;
            fixture.CompletionResponse = respond;
            coordinator.ObserveNativeIntentRoundtrip1480 = observe;
        }
    }
}
