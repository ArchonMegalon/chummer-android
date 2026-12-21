using System.Reflection;
using System.Xml.Linq;
using Chummer.Android.Native;
using Chummer.Application.Characters;
using Chummer.Application.Workspaces;
using Chummer.Infrastructure.Workspaces;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;

internal static partial class AfterRunAuthorityHarness
{
    internal static async Task RunCareerSpiritFetteringRuntimeAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            foreach (bool sprite in new[] { false, true })
            foreach (string phase in new[] { "preview", "confirm", "recover" })
            {
                var owners = new ControlledLinkedOwner();
                owners.Set(ContactsOwnerA);
                await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners);
                await runtime.Coordinator.InitializeAsync();
                await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
                var xml = XElement.Parse(sprite ? MagicCoreTechnomancerRunner(contentRoot) : MagicCoreRunner(contentRoot));
                xml.SetElementValue("magician", sprite ? "False" : "True");
                xml.SetElementValue("adept", "False");
                string entity = sprite ? "Sprite" : "Spirit";
                xml.Add(XElement.Parse($"""
                    <spirits><spirit><guid>94152f07-a615-480f-bf10-c83c0c1077fd</guid><name>{(sprite ? "Machine Sprite" : "Air")}</name>
                    <type>{entity}</type><force>3</force><services>2</services><bound>True</bound>
                    <fettered>False</fettered></spirit></spirits>
                    """));
                if (sprite) xml.Element("improvements")!.Add(XElement.Parse("""
                    <improvement><improvementttype>AllowSpriteFettering</improvementttype><enabled>True</enabled></improvement>
                    """));
                await runtime.LoadRunnerAsync(xml.ToString(SaveOptions.DisableFormatting));
                var service = DispatchProxy.Create<ICharacterCareerSpiritFetteringService, SpiritCareerFeedbackProbe>();
                var probe = (SpiritCareerFeedbackProbe)(object)service;
                probe.Inner = new CharacterCareerSpiritFetteringService(
                    runtime.Services.GetRequiredService<IWorkspaceStore>(), runtime.SourceResolver, owners);
                var journal = new CareerSpiritFetteringJournal(Path.Combine(runtime.StateDirectory, "spirit-close"));
                SetMagicDependency(runtime.Coordinator, "_careerSpiritFettering", service);
                SetMagicDependency(runtime.Coordinator, "_careerSpiritFetteringJournal", journal);
                var entry = runtime.Coordinator.CaptureCareerSocialEntry()
                    ?? throw new InvalidOperationException("SETUP: Career entry unavailable.");
                var page = new CareerSpiritFetteringPage(runtime.Coordinator, entry);
                var root = new ContentPage();
                var navigation = new NavigationPage(root);
                await navigation.PushAsync(page, false);
                using var alerts = new IssuedPageAlerts(page, new Window(navigation));
                await alerts.PreflightAsync();
                Task? waiting = null;
                CareerSpiritFetteringPage? reopened = null;
                const string reviewId = "spirit-fettering-review-94152f07a615480fbf10c83c0c1077fd";
                const string confirmId = "sr5-career-spirit-fettering-confirm";
                const string recoverId = "sr5-career-spirit-fettering-recover";
                const string stopId = "sr5-career-spirit-fettering-stop";
                const string closeId = "sr5-career-spirit-fettering-close";
                Button Find(CareerSpiritFetteringPage target, string id)
                    => IssuedElements(target).OfType<Button>().Single(button => button.AutomationId == id);
                async Task Tap(Button button)
                {
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked()));
                    await ui.DrainDispatchedAsyncVoidAsync();
                }
                try
                {
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => SpiritFeedbackLifecycle(page, "OnAppearing")));
                    await ui.DrainDispatchedAsyncVoidAsync();
                    if (phase != "preview") await Tap(Find(page, reviewId));
                    if (phase == "recover")
                    {
                        probe.Scenario = "stop-recovery";
                        probe.Release.Set();
                        await Tap(Find(page, confirmId));
                        Require(journal.Read(entry.Owner, entry.Runner.WorkspaceId) is not null && probe.Commits == 1,
                            "SETUP: the missing first lookup must retain the original commit for recovery.");
                        probe.Release.Reset();
                        probe.Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
                        probe.PendingRead = "Lookup";
                    }
                    else if (phase == "preview") probe.PendingRead = "Preview";

                    var action = Find(page, phase == "preview" ? reviewId : phase == "confirm" ? confirmId : recoverId);
                    var close = Find(page, closeId);
                    waiting = ui.BeginAsyncVoid(() => ((IButtonController)action).SendClicked());
                    await probe.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                    Require(!waiting.IsCompleted && close.IsVisible && close.IsEnabled,
                        $"Close must remain available during Career {entity} {phase}.");
                    Require(Find(page, stopId) is { IsVisible: true, IsEnabled: true }
                        && IssuedElements(page).OfType<Button>()
                            .Where(button => button.AutomationId != closeId && button.AutomationId != stopId)
                            .All(button => !button.IsEnabled),
                        "Waiting must keep exit/cancellation reachable while disabling review and confirmation actions.");
                    var pending = journal.Read(entry.Owner, entry.Runner.WorkspaceId);
                    Require((pending is null) == (phase == "preview"), "Unexpected journal state at the held operation.");
                    var store = new FileWorkspaceStore(runtime.StateDirectory);
                    var saved = store.Get(ContactsOwnerA, runtime.Id).Value
                        ?? throw new InvalidOperationException("SETUP: linked runner was not saved.");
                    int commits = probe.Commits, finalizes = probe.Finalizes;
                    // The probe counts a held lookup only when Release lets it return.
                    // Recovery has one failed lookup followed by exactly one held read.
                    int lookups = phase == "recover" ? 2 : 0;
                    Require(probe.Lookups == (phase == "recover" ? 1 : 0), "Unexpected lookup before Close.");
                    var operation = (CancellationTokenSource)typeof(CareerSpiritFetteringPage)
                        .GetField("_operation", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!;
                    // Observe the actual stack while the original service reply is still held.
                    // Both async-void handlers share the pending action's UI admission.
                    ((IButtonController)close).SendClicked();
                    await Task.Yield();
                    Require(operation.IsCancellationRequested, "Close did not request cancellation.");
                    Require(navigation.Navigation.NavigationStack.Count == 1
                            && ReferenceEquals(navigation.Navigation.NavigationStack[0], root)
                            && ReferenceEquals(navigation.CurrentPage, root)
                            && !waiting.IsCompleted, "Close did not leave before the service reply returned.");
                    SpiritFeedbackLifecycle(page, "OnDisappearing");
                    var departed = IssuedElements(page).ToArray();
                    probe.Release.Set();
                    await JoinIssuedPageAsync(waiting);
                    await ui.DrainDispatchedAsyncVoidAsync();
                    Require(IssuedElements(page).SequenceEqual(departed)
                        && !IssuedElements(page).OfType<ActivityIndicator>().Any(x => x.IsVisible || x.IsRunning)
                        && alerts.Titles.Count == 0, "A late reply repopulated or alerted on the departed page.");
                    Require(journal.Read(entry.Owner, entry.Runner.WorkspaceId) == pending
                        && probe.Commits == commits && probe.Lookups == lookups && probe.Finalizes == finalizes,
                        "Close or the late reply changed the original operation, dispatched, or continued recovery.");
                    RequireSameRewardDocument(saved, store.Get(ContactsOwnerA, runtime.Id).Value!);
                    ((IButtonController)action).SendClicked();
                    await ui.DrainDispatchedAsyncVoidAsync();
                    await Tap(close);
                    Require(ReferenceEquals(navigation.CurrentPage, root)
                        && probe.Commits == commits && probe.Lookups == lookups && probe.Finalizes == finalizes,
                        "A stale page action dispatched work or navigated after departure.");

                    if (pending is not null)
                    {
                        probe.PendingRead = null;
                        reopened = new CareerSpiritFetteringPage(runtime.Coordinator, entry);
                        await navigation.PushAsync(reopened, false);
                        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => SpiritFeedbackLifecycle(reopened, "OnAppearing")));
                        await ui.DrainDispatchedAsyncVoidAsync();
                        Require(!IssuedElements(reopened).OfType<Button>().Any(x => x.AutomationId == reviewId || x.AutomationId == confirmId),
                            "Reopening an uncertain operation offered another review or confirmation.");
                        await Tap(Find(reopened, recoverId));
                        // Recovery looks up the original receipt, then checks it again
                        // after reloading the saved runner before clearing the journal.
                        Require(journal.Read(entry.Owner, entry.Runner.WorkspaceId) is null && probe.Commits == 1
                            && probe.Lookups == lookups + 2 && probe.Finalizes == finalizes && runtime.Coordinator.State.SavedRevision == 2,
                            "Reopening failed to reconcile the original saved operation without another dispatch.");
                        RequireSameRewardDocument(saved, store.Get(ContactsOwnerA, runtime.Id).Value!);
                    }
                    else Require(probe.Commits == 0 && probe.Lookups == 0 && probe.Finalizes == 0,
                        "Closing a preview performed a mutation or recovery.");
                }
                finally
                {
                    probe.Release.Set();
                    if (waiting is not null) await JoinIssuedPageAsync(waiting);
                    SpiritFeedbackLifecycle(page, "OnDisappearing");
                    if (reopened is not null) SpiritFeedbackLifecycle(reopened, "OnDisappearing");
                    probe.Release.Dispose();
                }
                Console.WriteLine($"PASS Career {entity} Close during {phase}: late reply fenced, original operation retained.");
            }
        });
    }
}
