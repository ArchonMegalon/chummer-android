using System.Globalization;
using System.Reflection;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using Chummer.Android.Native;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Owners;
using Chummer.Contracts.Workspaces;
using Chummer.Presentation;
using Chummer.Presentation.Overview;
using Chummer.Presentation.Shell;
using Microsoft.Maui.Controls;

internal static partial class AfterRunAuthorityHarness
{
    public static async Task RunSavedDrugDosePageAsync(string contentRoot)
    {
        const string emptyText = "No saved dose uses or custom-drug stock. Open Career to manage custom drugs.";
        const string usageGuidance = "For current dice pools and limits, open Local play.";
        DrugDosePlayDisplayTests.Run();
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            var priorCulture = CultureInfo.CurrentUICulture;
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
            try
            {
                var owners = new ControlledLinkedOwner();
                var stockService = DispatchProxy.Create<ICharacterCareerCustomDrugPurchaseService, SavedDoseStockCatalogProbe>();
                var stock = (SavedDoseStockCatalogProbe)(object)stockService;
                await using var runtime = new NativeRewardRuntime(contentRoot, durablePlay: true, runContacts: true,
                    linkedOwners: owners, dosePurchases: stockService);
                await runtime.Coordinator.InitializeAsync();
                // This runner has no purchase inventory. The synthetic Core response below
                // isolates Android routing; Core's own tests own persisted lifecycle validity.
                var runner = XElement.Parse(await CreateRunContactImportAsync(contentRoot, Guid.NewGuid(), Guid.NewGuid()));
                runner.Element("drugs")?.Remove();
                await runtime.LoadRunnerAsync(runner.ToString(SaveOptions.DisableFormatting));
                await runtime.Coordinator.SwitchWorkspaceAsync(runtime.Coordinator.State.OpenWorkspaces.Single(x => x.Id == runtime.Id));
                var entry = runtime.Coordinator.CaptureCareerSocialEntry()!;
                Require(entry is not null, "Saved SR5 runner did not activate.");
                var parent = new Sr5TableWizardPage(runtime.Coordinator, Sr5TableWizardLane.Playtime);
                var navigation = new NavigationPage(parent);
                Task Appear(NativePageBase page) => JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                async Task Click(Button button)
                {
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked()));
                    await ui.DrainDispatchedAsyncVoidAsync();
                }
                Button Find(Page page, string id) => IssuedElements(page).OfType<Button>().Single(x => x.AutomationId == id);
                string[] Labels(Page page) => IssuedElements(page).OfType<Label>().Select(x => x.Text ?? "").ToArray();
                await Appear(parent);
                var doseEntry = Find(parent, "sr5-local-play-drug-dose");
                var actionGate = (NativePageActionGate)typeof(NativePageBase)
                    .GetField("_actionGate", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(parent)!;
                Require(actionGate.TryClaim(), "The test must hold the real page action gate.");
                try
                {
                    await Click(doseEntry);
                    Require(navigation.CurrentPage == parent && doseEntry.IsEnabled,
                        "A busy page must keep Saved Doses available for a later tap.");
                }
                finally { actionGate.Release(); }
                await Click(doseEntry);
                Require(navigation.CurrentPage is Sr5DrugDoseReviewPage, "Normal Play entry must open Saved Doses.");
                IssuedPageLifecycle(parent, "OnDisappearing");
                var page = (Sr5DrugDoseReviewPage)navigation.CurrentPage;

                var clientField = typeof(RunnerSessionCoordinator).GetField("_client", BindingFlags.Instance | BindingFlags.NonPublic)!;
                var originalClient = (IChummerClient)clientField.GetValue(runtime.Coordinator)!;
                var proxy = DispatchProxy.Create<ISavedDoseProjectionClient, SavedDoseProjectionProbe>();
                var probe = (SavedDoseProjectionProbe)(object)proxy;
                probe.Inner = originalClient;
                probe.Owner = entry.Owner;
                probe.Workspace = runtime.Id;
                clientField.SetValue(runtime.Coordinator, proxy);
                try
                {
                    if (!Sr5DrugDoseReviewContract.SavedStatusAvailable)
                    {
                        await Appear(page);
                        await page.CompleteInitialNavigationAsync();
                        Require(probe.Reads == 0 && !Labels(page).Contains("SAVED DOSE USES"),
                            "An earlier review-only Core must not expose saved status support.");
                        Require(Labels(page).Contains("CUSTOM-DRUG STOCK") && !Labels(page).Contains(emptyText)
                            && !Labels(page).Contains("No saved dose uses.") && !Labels(page).Contains(usageGuidance)
                            && Find(page, "sr5-play-drug-dose-reload").IsEnabled,
                            "Legacy stock review must retain reload without claiming saved status is absent or available.");
                        IssuedPageLifecycle(page, "OnDisappearing");
                        await navigation.PopAsync();
                        await VerifyEarlyEntryAsync("current");
                        return;
                    }
                    await page.CompleteInitialNavigationAsync();
                    Require(probe.Reads == 0, "Push completion before appearance must not start an unbound read.");
                    probe.Defer();
                    Task appearance = Appear(page);
                    Task attached = Task.CompletedTask;
                    try
                    {
                        await probe.Started.Task.WaitAsync(TimeSpan.FromSeconds(15));
                        attached = page.CompleteInitialNavigationAsync();
                        Require(IssuedElements(page).Any(x => x.AutomationId == "sr5-play-drug-dose-loading"),
                            "Actual sheet I/O must show loading.");
                        Require(probe.Reads == 1 && !attached.IsCompleted,
                            "Push completion must join the already-top appearance read without starting another.");
                    }
                    finally
                    {
                        probe.Complete();
                        await appearance;
                        await attached;
                        await ui.DrainDispatchedAsyncVoidAsync();
                    }
                    await page.CompleteInitialNavigationAsync();
                    Require(probe.Reads == 1 && runtime.Coordinator.State.ContentRevision == entry.Runner.ContentRevision
                        && runtime.Coordinator.State.SavedRevision == entry.Runner.SavedRevision,
                        "First entry after top attachment must read once without changing the saved runner.");
                    var labels = Labels(page);
                    Require(labels.Contains("Saved dose 1 · Scheduled") && labels.Contains("Night shift · Active")
                        && labels.Contains("Saved dose 3 · Expired") && labels.Contains("synthetic-active: +2"),
                        "Zero stock must not hide Core-projected saved phases, names or active contributions.");
                    Require(!labels.Any(x => x.Contains("inactive-must-not-show") || x.Contains(SavedDoseProjectionProbe.OperationId)),
                        "Inactive contributions and operation IDs must not become displayed effects or dose names.");
                    Require(labels.Contains("CUSTOM-DRUG STOCK") && labels.Contains("No custom-drug stock is saved.")
                        && !labels.Contains(emptyText), "Empty stock must remain separate from valid saved uses.");
                    foreach (string phase in new[] { "Scheduled", "Active", "Expired" })
                        Require(labels.Contains(Sr5DrugDosePlayDisplay.PhaseExplanation(phase)),
                            "Each saved phase must explain its current scope without claiming applied Play totals.");
                    Require(labels.Count(x => x == usageGuidance) == 1,
                        "Saved status must point to the separately authoritative Play sheet.");

                    stock.HasStock = true;
                    probe.Fail = true;
                    await Click(Find(page, "sr5-play-drug-dose-reload"));
                    labels = Labels(page);
                    Require(IssuedElements(page).Any(x => x.AutomationId == "sr5-play-drug-dose-status-retry")
                        && !labels.Contains("Night shift · Active"), "Failed I/O must clear old status and offer reload.");
                    Require(labels.Contains("CUSTOM-DRUG STOCK") && labels.Contains("Choose stock to inspect its recipe.")
                        && Find(page, $"sr5-play-drug-dose-select-{stock.Target:N}").IsEnabled
                        && Find(page, "sr5-play-drug-dose-reload").IsEnabled
                        && !labels.Contains(emptyText) && !labels.Contains("No saved dose uses.")
                        && !labels.Contains(usageGuidance) && !labels.Contains("No custom-drug stock is saved."),
                        "Failed status must keep good stock inspectable and reload available without absence claims or usage guidance.");

                    stock.HasStock = false;
                    await Click(Find(page, "sr5-play-drug-dose-reload"));
                    Require(IssuedElements(page).Any(x => x.AutomationId == "sr5-play-drug-dose-status-retry")
                        && !Labels(page).Contains(emptyText) && !Labels(page).Contains("No saved dose uses.")
                        && !Labels(page).Contains(usageGuidance),
                        "Empty stock must not turn failed status into a healthy empty state.");
                    probe.Fail = false;
                    // The optional projection is absent on old characters, not a read failure.
                    probe.Payload = new JsonObject();
                    await Click(Find(page, "sr5-play-drug-dose-reload"));
                    labels = Labels(page);
                    Require(labels.Count(x => x == emptyText) == 1
                        && !labels.Any(x => x is "SAVED DOSE USES" or "CUSTOM-DRUG STOCK" or "No saved dose uses."
                            or "No custom-drug stock is saved." or "Choose stock to inspect its recipe." || x == usageGuidance)
                        && !IssuedElements(page).Any(x => x.AutomationId == "sr5-play-drug-dose-status-retry")
                        && Find(page, "sr5-play-drug-dose-reload").IsEnabled,
                        "An old character without lifecycle state and readable empty stock needs one helpful empty state and reload.");

                    stock.HasStock = true;
                    await Click(Find(page, "sr5-play-drug-dose-reload"));
                    labels = Labels(page);
                    Require(labels.Contains("No saved dose uses.") && labels.Contains("Choose stock to inspect its recipe.")
                        && Find(page, $"sr5-play-drug-dose-select-{stock.Target:N}").IsEnabled
                        && !labels.Contains(emptyText) && !labels.Contains(usageGuidance),
                        "Good stock without saved uses needs recipe inspection without guidance for nonexistent uses.");

                    stock.Unavailable = true;
                    await Click(Find(page, "sr5-play-drug-dose-reload"));
                    labels = Labels(page);
                    Require(labels.Contains("The saved dose inventory could not be read. Restore its recipe and retained rules, then reopen the runner.")
                        && !labels.Contains(emptyText) && !labels.Contains("No custom-drug stock is saved.")
                        && !labels.Contains(usageGuidance) && Find(page, "sr5-play-drug-dose-reload").IsEnabled,
                        "Unreadable stock must keep its recovery explanation instead of claiming confirmed empty stock.");
                    stock.Unavailable = false;
                    stock.HasStock = false;

                    probe.Payload = SavedDoseProjectionProbe.SavedUses();
                    probe.Defer();
                    Task pending = ui.BeginAsyncVoid(() => ((IButtonController)Find(page, "sr5-play-drug-dose-reload")).SendClicked());
                    await probe.Started.Task.WaitAsync(TimeSpan.FromSeconds(15));
                    IssuedPageLifecycle(page, "OnDisappearing");
                    await navigation.PopAsync();
                    // Deliberately complete despite cancellation, as a late I/O completion can.
                    probe.Complete();
                    await JoinIssuedPageAsync(pending);
                    await ui.DrainDispatchedAsyncVoidAsync();
                    Require(!Labels(page).Contains("Night shift · Active"), "A late read must not repopulate a departed page.");

                    foreach (string interruption in new[] { "current", "leave", "modal", "covered", "revision", "owner" })
                        await VerifyEarlyEntryAsync(interruption);

                    async Task VerifyEarlyEntryAsync(string interruption)
                    {
                        var selected = runtime.Coordinator.CaptureCareerSocialEntry()!;
                        Require(selected is not null, "SETUP: early entry needs the current saved runner.");
                        var early = new Sr5DrugDoseReviewPage(runtime.Coordinator, selected);
                        var host = new NavigationPage(new ContentPage());
                        int before = probe.Reads;
                        bool savedStatus = Sr5DrugDoseReviewContract.SavedStatusAvailable;
                        Task read = Task.CompletedTask;
                        bool departed = false;
                        try
                        {
                            // Deliberately finish OnAppearing while this page is still unattached.
                            await Appear(early);
                            await early.CompleteInitialNavigationAsync();
                            Require(probe.Reads == before
                                && IssuedElements(early).Any(x => x.AutomationId == "sr5-play-drug-dose-loading")
                                && !Labels(early).Contains("Saved doses could not be loaded. Try again."),
                                "Early appearance must wait visibly for attachment without a read or a false failure.");
                            await host.PushAsync(early, false);
                            if (savedStatus) probe.Defer();
                            try
                            {
                                read = early.CompleteInitialNavigationAsync();
                                Task repeated = early.CompleteInitialNavigationAsync();
                                Require(ReferenceEquals(read, repeated), "Repeated push completion must share the initial read.");
                                if (savedStatus)
                                {
                                    await probe.Started.Task.WaitAsync(TimeSpan.FromSeconds(15));
                                    Require(probe.Reads == before + 1
                                        && IssuedElements(early).Any(x => x.AutomationId == "sr5-play-drug-dose-loading"),
                                        "The deferred initial read must start once and keep visible feedback.");
                                }
                                switch (interruption)
                                {
                                    case "leave":
                                        IssuedPageLifecycle(early, "OnDisappearing");
                                        departed = true;
                                        await host.PopAsync(false);
                                        break;
                                    case "modal":
                                        await host.Navigation.PushModalAsync(new ContentPage(), false);
                                        break;
                                    case "covered":
                                        await host.PushAsync(new ContentPage(), false);
                                        break;
                                    case "revision":
                                        Require((await runtime.Client.UpdateMetadataAsync(runtime.Id,
                                            selected.Runner.ContentRevision, PersistenceMetadata(), default)).Success,
                                            "SETUP: external revision change failed.");
                                        Require((await runtime.Client.SaveAsync(runtime.Id, default)).Success,
                                            "SETUP: external save failed.");
                                        await runtime.Presenter.LoadAsync(runtime.Id, default);
                                        break;
                                    case "owner":
                                        owners.Set(ContactsOwnerB);
                                        break;
                                }
                            }
                            finally
                            {
                                // The probe deliberately ignores cancellation. Join it before another UI callback.
                                if (savedStatus) probe.Complete();
                                await read.WaitAsync(TimeSpan.FromSeconds(30));
                                await ui.DrainDispatchedAsyncVoidAsync();
                            }
                            await early.CompleteInitialNavigationAsync();
                            Require(probe.Reads == before + (savedStatus ? 1 : 0),
                                "An initial-navigation rendezvous must never replay its read.");
                            if (interruption == "current")
                            {
                                Require(Labels(early).Contains("CUSTOM-DRUG STOCK")
                                    && Labels(early).Contains("SAVED DOSE USES") == savedStatus
                                    && (!savedStatus || Labels(early).Contains("Night shift · Active"))
                                    && !IssuedElements(early).Any(x => x.AutomationId == "sr5-play-drug-dose-loading")
                                    && runtime.Coordinator.State.ContentRevision == selected.Runner.ContentRevision
                                    && runtime.Coordinator.State.SavedRevision == selected.Runner.SavedRevision,
                                    "First entry before top attachment must render its one read without saving.");
                                foreach (bool modal in new[] { true, false })
                                {
                                    var reload = Find(early, "sr5-play-drug-dose-reload");
                                    if (modal) await host.Navigation.PushModalAsync(new ContentPage(), false);
                                    else await host.PushAsync(new ContentPage(), false);
                                    await Click(reload);
                                    Require(probe.Reads == before + (savedStatus ? 1 : 0),
                                        "A covered page's retained Reload action must not read.");
                                    if (modal) await host.Navigation.PopModalAsync(false);
                                    else await host.PopAsync(false);
                                }
                            }
                            else
                            {
                                Require(typeof(Sr5DrugDoseReviewPage).GetField("_frame",
                                        BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(early) is null
                                    && !Labels(early).Contains("Night shift · Active"),
                                    $"A delayed initial read must not publish after {interruption}.");
                                if (interruption is "revision" or "owner")
                                    Require(!IssuedElements(early).Any(x => x.AutomationId == "sr5-play-drug-dose-loading")
                                        && Labels(early).Contains(interruption == "revision"
                                            ? "This runner has a newer save. Reload its saved doses."
                                            : "Reopen the original saved SR5 runner and account to review its doses."),
                                        "A changed context must show its refusal instead of leaving loading feedback behind.");
                            }
                            if (departed)
                            {
                                await host.PushAsync(early, false);
                                await Appear(early);
                                departed = false;
                                int reopenedReads = probe.Reads;
                                await early.CompleteInitialNavigationAsync();
                                Require(reopenedReads == before + 2 && probe.Reads == reopenedReads
                                    && Labels(early).Contains("Night shift · Active"),
                                    "A new appearance must load once; an old push completion cannot replay it.");
                            }
                        }
                        finally
                        {
                            if (!departed) IssuedPageLifecycle(early, "OnDisappearing");
                            await ui.DrainDispatchedAsyncVoidAsync();
                        }
                    }
                }
                finally { clientField.SetValue(runtime.Coordinator, originalClient); }
            }
            finally { CultureInfo.CurrentUICulture = priorCulture; }
        });
    }
}

public interface ISavedDoseProjectionClient : IChummerClient, IOwnerBoundWorkspaceMutationClient,
    IOwnerBoundWorkspaceProjectionClient, IOwnerBoundShellStateClient, IOwnerBoundWorkspaceDisplayObservationClient { }

public class SavedDoseStockCatalogProbe : DispatchProxy
{
    public readonly Guid Target = Guid.NewGuid();
    public bool HasStock;
    public bool Unavailable;

    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        if (method?.Name == nameof(ICharacterCareerCustomDrugPurchaseService.QueryCatalog)
            && args is [OwnerScope owner, CharacterCareerCustomDrugPurchaseCatalogQuery query])
        {
            // Catalog-only fixture for page rendering; it grants no dose-use or purchase authority.
            if (Unavailable)
                return new CharacterCareerCustomDrugPurchaseCatalogResult(CharacterCareerCustomDrugPurchaseOutcome.Unavailable,
                    null, query.ExpectedWorkspaceRevision, ["custom_drug_catalog_unresolved"]);
            string digest = new('a', 64);
            var binding = new CharacterCareerCustomDrugPurchaseBinding(owner.NormalizedValue, query.WorkspaceId,
                query.ExpectedWorkspaceRevision, digest, digest, digest, digest, digest, "profile", digest, digest);
            var row = new CharacterCareerCustomDrugPurchaseCatalogRow(Target, "Saved recipe", "Standard", 2m, true,
                new(CharacterCareerCustomDrugPurchaseQuantityUnit.Dose, 2, 0.01m, 8m, 0.01m, 1m, 10m), [], new(Target, binding));
            return new CharacterCareerCustomDrugPurchaseCatalogResult(CharacterCareerCustomDrugPurchaseOutcome.Available,
                new(binding, HasStock ? [row] : []), query.ExpectedWorkspaceRevision, []);
        }
        throw new InvalidOperationException("Saved-dose page rendering must not purchase or mutate stock.");
    }
}

public class SavedDoseProjectionProbe : DispatchProxy
{
    public const string OperationId = "a82bd466-bfe7-48cf-bb58-439b429ae7b1";
    public IChummerClient Inner = null!;
    public OwnerContextStamp Owner;
    public CharacterWorkspaceId Workspace;
    public int Reads;
    public bool Fail;
    public JsonNode Payload = SavedUses();
    public TaskCompletionSource Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private TaskCompletionSource? _pending;
    public void Defer()
    {
        Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
    public void Complete()
    {
        var pending = _pending!;
        _pending = null;
        pending.SetResult();
    }
    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        if (method!.Name == nameof(IOwnerBoundWorkspaceDisplayObservationClient.ObserveWorkspaceDisplayAsync))
        {
            // Delay delivery after the real observation releases its gates. Context changes
            // in the test must not compete with an observation still holding those gates.
            var pending = _pending;
            int before = Reads;
            var result = method.Invoke(Inner, args);
            return pending is not null && result is Task<JsonNode?> observation
                ? DelayObservationAsync(observation, pending.Task, before) : result;
        }
        if (method!.Name == "GetSectionAsync" && args is { Length: 4 } && args[2] is "sheetderived")
        {
            if (!Equals(args[0], Owner) || !Equals(args[1], Workspace))
                throw new InvalidOperationException("Sheet read escaped its selected owner/runner.");
            Reads++;
            if (Fail) return Task.FromException<JsonNode>(new IOException("Synthetic sheet I/O failure."));
            return Task.FromResult(Payload.DeepClone());
        }
        return method.Invoke(Inner, args);
    }

    private async Task<JsonNode?> DelayObservationAsync(Task<JsonNode?> observation, Task release, int before)
    {
        var payload = await observation;
        if (Reads == before) return payload;
        Started.TrySetResult();
        await release;
        return payload;
    }
    public static JsonNode SavedUses() => JsonNode.Parse("""
        {"drugDoseReview":[
          {"applicationId":"125d82f9-3ac2-44bc-9d79-75f364a50703","phase":0,"contributions":[{"target":"inactive-must-not-show","delta":9}]},
          {"applicationId":"7a940a43-7b09-4c66-8b78-996682f601bd","name":"Night shift","phase":1,"contributions":[{"target":"synthetic-active","delta":2}]},
          {"applicationId":"a82bd466-bfe7-48cf-bb58-439b429ae7b1","name":"a82bd466-bfe7-48cf-bb58-439b429ae7b1","phase":2,"contributions":[{"target":"inactive-must-not-show","delta":9}]}
        ]}
        """)!;
}
