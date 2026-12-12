using System.Globalization;
using System.Reflection;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using Chummer.Android.Native;
using Chummer.Application.Owners;
using Chummer.Contracts.Workspaces;
using Chummer.Presentation;
using Chummer.Presentation.Overview;
using Chummer.Presentation.Shell;
using Microsoft.Maui.Controls;

internal static partial class AfterRunAuthorityHarness
{
    public static async Task RunSavedDrugDosePageAsync(string contentRoot)
    {
        DrugDosePlayDisplayTests.Run();
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            var priorCulture = CultureInfo.CurrentUICulture;
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
            try
            {
                await using var runtime = new NativeRewardRuntime(contentRoot, durablePlay: true, runContacts: true);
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
                        Require(probe.Reads == 0 && !Labels(page).Contains("Saved dose uses"),
                            "An earlier review-only Core must not expose saved status support.");
                        return;
                    }
                    probe.Defer();
                    Task appearance = Appear(page);
                    await probe.Started.Task.WaitAsync(TimeSpan.FromSeconds(15));
                    Require(IssuedElements(page).Any(x => x.AutomationId == "sr5-play-drug-dose-loading"),
                        "Actual sheet I/O must show loading.");
                    probe.Complete();
                    await appearance;
                    await ui.DrainDispatchedAsyncVoidAsync();
                    var labels = Labels(page);
                    Require(labels.Contains("Saved dose 1 · Scheduled") && labels.Contains("Night shift · Active")
                        && labels.Contains("Saved dose 3 · Expired") && labels.Contains("synthetic-active: +2"),
                        "Zero stock must not hide Core-projected saved phases, names or active contributions.");
                    Require(!labels.Any(x => x.Contains("inactive-must-not-show") || x.Contains(SavedDoseProjectionProbe.OperationId)),
                        "Inactive contributions and operation IDs must not become displayed effects or dose names.");
                    Require(labels.Contains("Source stock recipes"), "Stock inspection must remain separate.");
                    foreach (string phase in new[] { "Scheduled", "Active", "Expired" })
                        Require(labels.Contains(Sr5DrugDosePlayDisplay.PhaseExplanation(phase)),
                            "Each saved phase must explain its current scope without claiming applied Play totals.");
                    Require(labels.Contains("For current dice pools and limits, open Local play."),
                        "Saved status must point to the separately authoritative Play sheet.");

                    probe.Fail = true;
                    await Click(Find(page, "sr5-play-drug-dose-reload"));
                    Require(IssuedElements(page).Any(x => x.AutomationId == "sr5-play-drug-dose-status-retry")
                        && !Labels(page).Contains("Night shift · Active"), "Failed I/O must clear old status and offer reload.");
                    probe.Fail = false;
                    // The optional projection is absent on old characters, not a read failure.
                    probe.Payload = new JsonObject();
                    await Click(Find(page, "sr5-play-drug-dose-reload"));
                    Require(Labels(page).Contains("No saved dose uses.")
                        && !IssuedElements(page).Any(x => x.AutomationId == "sr5-play-drug-dose-status-retry"),
                        "An old character without lifecycle state must still load.");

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
                }
                finally { clientField.SetValue(runtime.Coordinator, originalClient); }
            }
            finally { CultureInfo.CurrentUICulture = priorCulture; }
        });
    }
}

public interface ISavedDoseProjectionClient : IChummerClient, IOwnerBoundWorkspaceMutationClient,
    IOwnerBoundWorkspaceProjectionClient, IOwnerBoundShellStateClient, IOwnerBoundWorkspaceDisplayObservationClient { }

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
    private TaskCompletionSource<JsonNode>? _pending;
    public void Defer()
    {
        Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
    public void Complete()
    {
        var pending = _pending!;
        _pending = null;
        pending.SetResult(Payload.DeepClone());
    }
    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        if (method!.Name == "GetSectionAsync" && args is { Length: 4 } && args[2] is "sheetderived")
        {
            if (!Equals(args[0], Owner) || !Equals(args[1], Workspace))
                throw new InvalidOperationException("Sheet read escaped its selected owner/runner.");
            Reads++;
            Started.TrySetResult();
            if (Fail) return Task.FromException<JsonNode>(new IOException("Synthetic sheet I/O failure."));
            return _pending?.Task ?? Task.FromResult(Payload.DeepClone());
        }
        return method.Invoke(Inner, args);
    }
    public static JsonNode SavedUses() => JsonNode.Parse("""
        {"drugDoseReview":[
          {"applicationId":"125d82f9-3ac2-44bc-9d79-75f364a50703","phase":0,"contributions":[{"target":"inactive-must-not-show","delta":9}]},
          {"applicationId":"7a940a43-7b09-4c66-8b78-996682f601bd","name":"Night shift","phase":1,"contributions":[{"target":"synthetic-active","delta":2}]},
          {"applicationId":"a82bd466-bfe7-48cf-bb58-439b429ae7b1","name":"a82bd466-bfe7-48cf-bb58-439b429ae7b1","phase":2,"contributions":[{"target":"inactive-must-not-show","delta":9}]}
        ]}
        """)!;
}
