using System.Globalization;
using System.Reflection;
using System.Text.Json;
using Chummer.Android.Native;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;
using Chummer.Infrastructure.Workspaces;
using Chummer.Presentation.Overview;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;

internal static partial class AfterRunAuthorityHarness
{
    internal static async Task RunResourcesSaveFeedbackAsync(string contentRoot)
    {
        await RunResourcesIssuedConfirmationAsync(contentRoot);
        foreach (string scenario in new[] { "local", "sum-to-ten", "linked", "owner-aba", "lost-reply", "failed-refresh" })
        {
            var owners = new ControlledLinkedOwner();
            await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners,
                creationFinalization: true, productionCreationOverview: true);
            var before = PrepareActualFinalizationReadyContext(runtime, stopBeforeResources: true,
                buildMethod: scenario == "sum-to-ten" ? CharacterCreationBuildMethods.SumToTen : CharacterCreationBuildMethods.Priority);
            var store = new FileWorkspaceStore(runtime.StateDirectory);
            bool linked = scenario is not ("local" or "sum-to-ten");
            if (linked)
            {
                CloneFinalizationRecordFixture(runtime, ContactsOwnerA, before);
                Require(store.Delete(runtime.Id, before.ContentRevision).Success, "SETUP: could not remove the temporary legacy fixture.");
                owners.Set(ContactsOwnerA);
            }
            await HydrateFinalizationOwnerAsync(runtime, owners, before);
            WorkspaceStoredDocument Read() => (linked ? store.Get(ContactsOwnerA, runtime.Id) : store.Get(runtime.Id)).Value!;
            var actual = new CharacterCreationResourcesInteractionPresenter(
                runtime.Services.GetRequiredService<ICharacterCreationResourcesService>(),
                runtime.Services.GetRequiredService<IOwnerBoundCharacterCreationResourcesService>());
            var original = runtime.Coordinator.State;
            int investment = scenario is "local" or "sum-to-ten" ? 1 : 0;
            var option = actual.Load(original).State!.Options.Single(row => row.IsEnabled && row.KarmaInvestment == investment);
            var preparation = actual.Prepare(original, option.OptionId);
            var prepared = preparation.PreparedPreview
                ?? throw new InvalidOperationException("SETUP: actual Resources preview unavailable.");
            var issuedAuthority = preparation.State
                ?? throw new InvalidOperationException("SETUP: actual Resources authority unavailable.");
            using var release = new ManualResetEventSlim();
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var probe = new ResourcesSaveFeedbackProbe(actual, scenario, () =>
            {
                entered.TrySetResult();
                Require(release.Wait(TimeSpan.FromSeconds(10)), "Test did not release Resources confirmation.");
            });
            using var ui = new IssuedPageUiContext();
            await ui.RunAsync(async () =>
            {
                probe.UiThread = Environment.CurrentManagedThreadId;
                bool mismatchedAuthority = scenario == "sum-to-ten";
                probe.RejectAppearanceReload = !mismatchedAuthority;
                var page = new CreationResourcesPreviewPage(runtime.Coordinator, probe, runtime.Presenter,
                    prepared, AndroidSurfaceStrings.Resolve(), original,
                    mismatchedAuthority ? issuedAuthority with { SnapshotDigest = "mismatched-issued-state" } : issuedAuthority);
                var navigation = new NavigationPage(new ContentPage());
                await navigation.PushAsync(page, animated: false);
                var window = new Window(navigation);
                using var alerts = new IssuedPageAlerts(page, window);
                await alerts.PreflightAsync();
                var type = typeof(CreationResourcesPreviewPage);
                void Render() => type.GetMethod("Refresh", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, null);
                var body = (VerticalStackLayout)((ScrollView)page.Content!).Content!;
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                Render();
                int firstAppearanceLoads = mismatchedAuthority ? 1 : 0;
                Require(probe.LoadCalls == firstAppearanceLoads
                    && body.Children.OfType<Button>().Single(row => row.AutomationId == "creation-resources-confirm").IsEnabled,
                    "Fresh Resources preparation repeated its full read, or mismatched preparation bypassed a fresh read.");
                probe.RejectAppearanceReload = false;
                IssuedPageLifecycle(page, "OnDisappearing");
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                Render();
                Require(probe.LoadCalls == firstAppearanceLoads + 1,
                    "Returning to Resources reused the consumed first-appearance authority.");
                var button = body.Children.OfType<Button>().Single(row => row.AutomationId == "creation-resources-confirm");
                var authority = body.Children.OfType<Label>().Single(row => row.AutomationId == "creation-resources-confirm-authority");
                Require(button.IsEnabled, "Actual issued Resources preview cannot confirm.");
                var controls = body.Children.ToArray();
                Task pending = ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked());
                ActivityIndicator? progress = null;
                try
                {
                    await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                    Require(!button.IsEnabled && body.Children.SequenceEqual(controls),
                        "Pending Resources save replaced its issued controls or left Confirm enabled.");
                    Require(button.Text == CreationFlowStrings.Get("Resources.Saving", "Saving budget…")
                        && authority.Text == CreationFlowStrings.Get("Resources.SavingDetail", "Saving your resource budget. Please wait…")
                        && authority.TextColor == NativeTheme.Muted,
                        "Pending Resources save is falsely presented as stale or failed.");
                    progress = body.Children.OfType<ActivityIndicator>().Single(row => row.AutomationId == "creation-resources-save-progress");
                    Require(progress.IsVisible && progress.IsRunning, "Pending Resources save has no visible activity indicator.");
                    var heartbeat = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    ui.Post(_ => heartbeat.SetResult(), null);
                    await heartbeat.Task.WaitAsync(TimeSpan.FromSeconds(2));
                    Render();
                    Require(body.Children.SequenceEqual(controls), "Coordinator refresh rebuilt a valid pending Resources preview.");
                    ((IButtonController)button).SendClicked();
                    Require(probe.ConfirmCalls == 1, "Duplicate tap dispatched a second Resources save.");
                    if (scenario == "owner-aba")
                    {
                        owners.Set(ContactsOwnerB);
                        Render();
                        Require(!body.Children.OfType<Border>().Any() && !body.Children.OfType<Button>().Any(),
                            "Pending Resources display exposed the original account's preview after owner change.");
                        owners.Set(ContactsOwnerA);
                        Render();
                        Require(!body.Children.OfType<Border>().Any(), "Owner A→B→A revived the original Resources preview.");
                    }
                }
                finally
                {
                    release.Set();
                    await pending.WaitAsync(TimeSpan.FromSeconds(20));
                }
                Render();
                Require(progress is { IsRunning: false, IsVisible: false }, "Completed Resources save left its spinner active.");
                ((IButtonController)button).SendClicked();
                await ui.DrainDispatchedAsyncVoidAsync();
                Require(probe.ConfirmCalls == 1, "Retained button replayed a terminal Resources save.");
                var after = Read();
                if (scenario == "owner-aba")
                {
                    Require(FinalizationDocumentDigest(after) == FinalizationDocumentDigest(before)
                        && !body.Children.OfType<Border>().Any(), "Stale owner saved or exposed a Resources result.");
                }
                else
                {
                    Require(after.ContentRevision == before.ContentRevision + 1 && after.SavedRevision == after.ContentRevision
                        && after.Document.Content == before.Document.Content && owners.ActiveLeases == 0
                        && after.Document.AuxiliaryState.CharacterCreationResourcesReceipts?.Count == 1
                        && JsonSerializer.Serialize(after.Document.AuxiliaryState with
                            { CharacterCreationResourcesDraft = null, CharacterCreationResourcesReceipts = null })
                            == JsonSerializer.Serialize(before.Document.AuxiliaryState),
                        "Resources did not persist exactly one checkpoint or changed unrelated state.");
                    Require(after.Document.AuxiliaryState.CharacterCreationResourcesDraft is { } saved
                        && saved.KarmaInvestment == investment && saved.SelectedOptionId == option.OptionId
                        && saved.Budget.TotalStartingNuyen == option.TotalStartingNuyen,
                        "Resources saved a different Karma conversion than the player selected.");
                    if (scenario is "local" or "sum-to-ten")
                    {
                        var reopened = new CharacterCreationResourcesService(new FileWorkspaceStore(runtime.StateDirectory),
                            runtime.Services.GetRequiredService<ICharacterSourceDataResolver>()).Load(new(runtime.Id));
                        Require(reopened.Value is { PendingDraft: { } restored }
                            && restored.KarmaInvestment == investment && restored.SelectedOptionId == option.OptionId
                            && reopened.Value.Budget.TotalStartingNuyen == option.TotalStartingNuyen,
                            "A fresh file-backed Resources service lost the nonzero conversion.");
                    }
                    bool hasReceipt = body.Children.OfType<Border>().Any(row => row.AutomationId == "creation-resources-confirm-receipt");
                    Require(hasReceipt == (scenario != "lost-reply"), "Known/uncertain Resources receipt display is incorrect.");
                    MinimalRequireNoMachineValues(page);
                    if (scenario != "lost-reply")
                    {
                        Require(probe.LoadCalls == firstAppearanceLoads + 1
                            && ReferenceEquals(navigation.Navigation.NavigationStack.Last(), page),
                            "Save waited for a post-commit authority read or navigated before explicit Continue.");
                        Require(body.Children.OfType<Button>().Single(row => row.AutomationId == "creation-resources-continue-next")
                            is { IsEnabled: true, IsVisible: true },
                            "A verified saved receipt lost its visible explicit next-step action.");
                    }
                    if (scenario == "failed-refresh")
                    {
                        var next = body.Children.OfType<Button>().Single(row => row.AutomationId == "creation-resources-continue-next");
                        await ui.BeginAsyncVoid(() => ((IButtonController)next).SendClicked()).WaitAsync(TimeSpan.FromSeconds(20));
                        Render();
                        Require(probe.LoadCalls == firstAppearanceLoads + 2 && probe.ConfirmCalls == 1
                            && ReferenceEquals(navigation.Navigation.NavigationStack.Last(), page)
                            && FinalizationDocumentDigest(Read()) == FinalizationDocumentDigest(after),
                            "Failed Continue skipped fresh authority, navigated, or repeated the saved mutation.");
                        Require(((VerticalStackLayout)body.Children.OfType<Border>().Single(row => row.AutomationId == "creation-resources-confirm-receipt").Content!)
                            .Children.OfType<Label>().Any(row => row.Text == CreationFlowStrings.Get("Resources.NextUnavailable", "Your budget is saved. Gear could not be opened. Try Continue again; this will not save twice.")),
                            "Failed next-step refresh hid the known saved receipt or its recovery guidance.");
                    }
                    if (scenario == "lost-reply")
                        Require(body.Children.OfType<Button>().All(row => !row.IsEnabled)
                            && body.Children.OfType<Border>().Any(row => row.Content is Label label
                                && label.AutomationId == "creation-resources-confirm-failed"),
                            "Uncertain Resources reply permitted retry or hid its warning.");
                    await HydrateFinalizationOwnerAsync(runtime, owners, after);
                    var cold = actual.LookupReceipt(runtime.Coordinator.State, prepared.IdempotencyKey);
                    Require(cold.Receipt is { } receipt && CreationResourcesPhoneAuthority.ReceiptMatches(prepared, receipt)
                        && CreationResourcesPhoneAuthority.RefreshedStateMatches(prepared, receipt, actual.Load(runtime.Coordinator.State).State!)
                        && FinalizationDocumentDigest(Read()) == FinalizationDocumentDigest(after),
                        "Cold reopen failed to recover exact saved Resources without another mutation.");
                }
                Require(!linked || !store.Get(runtime.Id).Success, "Scoped Resources save created a hidden legacy workspace.");
                IssuedPageLifecycle(page, "OnDisappearing");
            });
            Console.WriteLine("PASS Resources save feedback " + scenario + ": real Core, UI heartbeat, stable controls, one submission and cold recovery");
        }
        foreach (string locale in new[] { "en-GB", "de-AT", "es-MX" })
            foreach (string key in new[] { "Resources.Saving", "Resources.SavingDetail" })
                Require(CreationFlowStrings.Get(key, "missing", CultureInfo.GetCultureInfo(locale)) != "missing",
                    "Missing Resources save-feedback resource: " + locale + "/" + key);
    }

    private static async Task RunResourcesIssuedConfirmationAsync(string contentRoot)
    {
        var owners = new ControlledLinkedOwner();
        await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners,
            creationFinalization: true, productionCreationOverview: true);
        var before = PrepareActualFinalizationReadyContext(runtime, stopBeforeResources: true);
        var store = new FileWorkspaceStore(runtime.StateDirectory);
        await HydrateFinalizationOwnerAsync(runtime, owners, before);
        var probe = new ResourcesIssuedCoreProbe(runtime.Services.GetRequiredService<IOwnerBoundCharacterCreationResourcesService>());
        var presenter = new CharacterCreationResourcesInteractionPresenter(
            runtime.Services.GetRequiredService<ICharacterCreationResourcesService>(), probe);
        var original = runtime.Coordinator.State;
        Require(original.DisplayOwnerContext is not null, "SETUP: issued confirmation needs an actual display owner.");
        var option = presenter.Load(original).State!.Options.Single(row => row.IsEnabled && row.KarmaInvestment == 1);
        var prepared = presenter.Prepare(original, option.OptionId).PreparedPreview!;
        var confirmation = new CharacterCreationResourcesConfirmation(prepared, prepared.PreviewDigest,
            prepared.IdempotencyKey, ExplicitlyConfirmed: true);
        int loads = probe.Loads, previews = probe.Previews;
        void Reject(CharacterCreationResourcesConfirmation command, CharacterOverviewState? display = null)
        {
            var result = presenter.Confirm(display ?? original, command);
            Require(result.Receipt is null && probe.Confirms == 0 && probe.Loads == loads && probe.Previews == previews
                && FinalizationDocumentDigest(store.Get(runtime.Id).Value!) == FinalizationDocumentDigest(before),
                "An unconfirmed, copied, altered or mismatched issued Resources preview reached Core or changed the runner.");
            var hostResult = presenter.ConfirmForHostRefresh(display ?? original, command);
            Require(hostResult.Receipt is null && probe.Confirms == 0 && probe.Loads == loads && probe.Previews == previews
                && FinalizationDocumentDigest(store.Get(runtime.Id).Value!) == FinalizationDocumentDigest(before),
                "Host-managed refresh bypassed issued Resources confirmation checks.");
        }
        Reject(confirmation with { ExplicitlyConfirmed = false });
        Reject(confirmation with { IdempotencyKey = "different-issued-intent" });
        Reject(confirmation with { PreparedPreview = prepared with { } });
        Reject(confirmation, original with { WorkspaceId = new CharacterWorkspaceId("another-runner") });
        var anchors = prepared.SelectedOption.SourceAnchorIds as string[];
        Require(anchors is { Length: > 0 }, "SETUP: need a mutable nested option list for preview tampering.");
        string anchor = anchors![0];
        try
        {
            anchors[0] = "altered-after-issue";
            Reject(confirmation);
        }
        finally { anchors[0] = anchor; }

        var saved = presenter.ConfirmForHostRefresh(original, confirmation);
        var after = store.Get(runtime.Id).Value!;
        Require(saved.Outcome == CharacterCreationResourcesOutcomes.Applied && saved.Receipt is not null
            && saved.RefreshedState is null
            && saved.Blockers.SequenceEqual([CharacterCreationResourcesInteractionBlockers.RefreshAuthorityRequired])
            && probe.Confirms == 1 && probe.Previews == previews && probe.Loads == loads
            && after.ContentRevision == before.ContentRevision + 1 && after.SavedRevision == after.ContentRevision,
            "Host-managed confirmation repeated a read, issued premature display authority or failed the Core checkpoint.");

        await HydrateFinalizationOwnerAsync(runtime, owners, after);
        var current = runtime.Coordinator.State;
        var nextOption = presenter.Load(current).State!.Options.Single(row => row.IsEnabled && row.KarmaInvestment == 0);
        var next = presenter.Prepare(current, nextOption.OptionId).PreparedPreview!;
        var competingOption = presenter.Load(current).State!.Options.Single(row => row.IsEnabled && row.KarmaInvestment == 2);
        var competing = presenter.Prepare(current, competingOption.OptionId).PreparedPreview!;
        int ordinaryLoads = probe.Loads;
        var intervening = presenter.Confirm(current, new(competing, competing.PreviewDigest, competing.IdempotencyKey, true));
        Require(intervening.Outcome == CharacterCreationResourcesOutcomes.Applied && intervening.Receipt is not null
            && intervening.RefreshedState is not null && probe.Loads == ordinaryLoads + 1,
            "SETUP: intervening Resources edit was not committed.");
        var changed = store.Get(runtime.Id).Value!;
        loads = probe.Loads; previews = probe.Previews;
        var stale = presenter.ConfirmForHostRefresh(current, new(next, next.PreviewDigest, next.IdempotencyKey, true));
        Require(stale.Receipt is null && probe.Confirms == 3 && probe.Loads == loads && probe.Previews == previews
            && FinalizationDocumentDigest(store.Get(runtime.Id).Value!) == FinalizationDocumentDigest(changed)
            && owners.ActiveLeases == 0,
            "An issued display envelope bypassed Core's fresh revision validation or wrote a stale budget.");
        Console.WriteLine("PASS Resources issued confirmation: exact envelope, nested tampering, no redundant reads, real Core save and stale revision refusal");
    }

    private sealed class ResourcesIssuedCoreProbe(IOwnerBoundCharacterCreationResourcesService actual)
        : IOwnerBoundCharacterCreationResourcesService
    {
        public int Loads, Previews, Confirms;
        public CharacterCreationResourcesResult<CharacterCreationResourcesState> Load(OwnerContextStamp owner, CharacterCreationResourcesLoadRequest request)
        { Loads++; return actual.Load(owner, request); }
        public CharacterCreationResourcesResult<CharacterCreationResourcesPreview> Preview(OwnerContextStamp owner, CharacterCreationResourcesPreviewRequest request)
        { Previews++; return actual.Preview(owner, request); }
        public CharacterCreationResourcesResult<CharacterCreationResourcesReceipt> Confirm(OwnerContextStamp owner, CharacterCreationResourcesConfirmRequest request)
        { Confirms++; return actual.Confirm(owner, request); }
        public CharacterCreationResourcesResult<CharacterCreationResourcesReceipt> LookupReceipt(OwnerContextStamp owner, CharacterCreationResourcesReceiptLookupRequest request)
            => actual.LookupReceipt(owner, request);
    }

    private sealed class ResourcesSaveFeedbackProbe(ICharacterCreationResourcesInteractionPresenter inner, string scenario,
        Action wait) : ICharacterCreationResourcesInteractionPresenter
    {
        public int UiThread { get; set; }
        public int ConfirmCalls { get; private set; }
        public int LoadCalls { get; private set; }
        public bool RejectAppearanceReload { get; set; }
        public CharacterCreationResourcesInteractionLoadResult Load(CharacterOverviewState overview)
        {
            LoadCalls++;
            Require(!RejectAppearanceReload, "Issued Resources preview repeated its already completed Core authority load.");
            if (ConfirmCalls > 0 && scenario == "failed-refresh") throw new IOException("Synthetic post-commit read failure.");
            return inner.Load(overview);
        }
        public CharacterCreationResourcesInteractionPrepareResult Prepare(CharacterOverviewState overview, string optionId)
            => inner.Prepare(overview, optionId);
        public CharacterCreationResourcesInteractionConfirmResult Confirm(CharacterOverviewState overview,
            CharacterCreationResourcesConfirmation confirmation)
        {
            Require(Environment.CurrentManagedThreadId != UiThread, "Resources persistence ran on the UI thread.");
            ConfirmCalls++;
            wait();
            var result = inner.Confirm(overview, confirmation);
            if (scenario == "lost-reply") throw new IOException("Synthetic lost reply after actual commit.");
            return result;
        }
        public CharacterCreationResourcesInteractionReceiptLookupResult LookupReceipt(CharacterOverviewState overview,
            string idempotencyKey) => inner.LookupReceipt(overview, idempotencyKey);
    }
}
