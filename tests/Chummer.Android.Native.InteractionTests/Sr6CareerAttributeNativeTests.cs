using System.Xml.Linq;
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
    public static async Task RunSr6CareerAttributeAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            foreach (int body in new[] { 5, 6 })
            {
                Sr6CareerAttributeProbe? probe = null;
                await using var runtime = new NativeRewardRuntime(contentRoot, creationBootstrap: true,
                    productionCreationOverview: true, sr6CareerAttributeDecorator: service => probe = new(service));
                var id = await SeedSr6CareerAttributes(runtime, body, body == 6 ? 2 : 0);
                var store = new FileWorkspaceStore(runtime.StateDirectory);
                var before = store.Get(id).Value!;
                var landing = new BuildPage(runtime.Coordinator);
                CompleteSr6CareerAttributeLandingScroll(landing);
                var navigation = new NavigationPage(landing);
                var window = new Window(navigation);
                using var landingAlerts = new IssuedPageAlerts(landing, window);
                await landingAlerts.PreflightAsync();
                await Sr6CareerAttributeStepAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(landing, "OnAppearing")),
                    $"Body {body}: landing appearance");
                var entry = IssuedElements(landing).OfType<Button>().Single(x => x.AutomationId == "build-sr6-career-attributes");
                Require(entry.IsEnabled, "Ordinary saved SR6 runner has no attribute route.");
                await Sr6CareerAttributeStepAsync(ui.BeginAsyncVoid(() => ((IButtonController)entry).SendClicked()),
                    $"Body {body}: open Career attributes");
                IssuedPageLifecycle(landing, "OnDisappearing");
                var page = (Sr6CareerAttributePage)navigation.Navigation.NavigationStack.Last();
                using var alerts = new IssuedPageAlerts(page, window);
                await alerts.PreflightAsync();
                await Sr6CareerAttributeStepAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")),
                    $"Body {body}: Career attributes appearance");
                Button Button(string idSuffix) => IssuedElements(page).OfType<Button>().Single(x => x.AutomationId == "sr6-career-attribute-" + idSuffix);
                Task Click(Button button) => Sr6CareerAttributeStepAsync(
                    ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked()), $"Body {body}: {button.AutomationId}");
                if (body == 6)
                {
                    Require(!IssuedElements(page).OfType<Button>().Any(x => x.AutomationId == "sr6-career-attribute-select-Body"),
                        "Higher augmented ceiling offered an illegal natural purchase.");
                    Require(probe!.Quotes.Last(x => x.AttributeId == "Body") is
                        { NaturalRating: 6, NaturalMaximum: 6, AugmentationBonus: 2, EffectiveRating: 8, CanAdvance: false },
                        "Native choices did not use Core's natural limit and separate bonus.");
                    RequireSameRewardDocument(before, store.Get(id).Value!);
                }
                else
                {
                    await Click(Button("select-Body"));
                    var cancelledConfirm = Button("confirm");
                    await Click(Button("cancel"));
                    cancelledConfirm.IsEnabled = true;
                    await Click(cancelledConfirm);
                    Require(probe!.Advances == 0, "Cancelled review dispatched a purchase.");
                    RequireSameRewardDocument(before, store.Get(id).Value!);
                    await Click(Button("select-Body"));
                    var confirm = Button("confirm");
                    await Click(confirm);
                    confirm.IsEnabled = true;
                    await Click(confirm);
                    Require(probe.Advances == 1, "Duplicate confirmation dispatched again.");
                    var saved = new FileWorkspaceStore(runtime.StateDirectory).Get(id).Value!;
                    var receipt = saved.Document.AuxiliaryState.Sr6CareerAttributeReceipts!.Single();
                    Require(receipt.KarmaAfter == 70 && receipt.Command.Quote.NaturalRating == 5
                        && receipt.Command.Quote.TargetNaturalRating == 6 && receipt.Command.Quote.KarmaCost == 30
                        && saved.ContentRevision == before.ContentRevision + 1 && saved.ContentRevision == saved.SavedRevision,
                        "Real atomic workspace result differs from the reviewed quote.");
                    Require(IssuedElements(page).OfType<Label>().Any(x => x.AutomationId == "sr6-career-attribute-saved"
                        && x.Text.Contains("70")), "Committed balance was not shown.");
                    Require(XDocument.Parse(saved.Document.Content).Descendants("expense").Count() == 1,
                        "One purchase must persist exactly one expense.");
                    await runtime.Presenter.LoadAsync(id, default);
                    var reopened = await runtime.Coordinator.LoadSr6CareerAttributesAsync(runtime.Coordinator.State, () => true);
                    Require(reopened!.Options.Single(x => x.Quote?.AttributeId == "Body").Quote is
                        { NaturalRating: 6, AvailableKarma: 70, CanAdvance: false }, "Saved advancement failed ordinary reopen.");
                }
                IssuedPageLifecycle(page, "OnDisappearing");
            }

            foreach (bool ownerChange in new[] { false, true })
            {
                var owners = new ControlledLinkedOwner();
                Sr6CareerAttributeProbe? probe = null;
                await using var runtime = new NativeRewardRuntime(contentRoot, creationBootstrap: true,
                    productionCreationOverview: true, linkedOwners: owners, sr6CareerAttributeDecorator: service => probe = new(service));
                var id = await SeedSr6CareerAttributes(runtime, 5);
                var coordinator = runtime.Coordinator;
                var screen = (await coordinator.LoadSr6CareerAttributesAsync(coordinator.State, () => true))!;
                var review = coordinator.ReviewSr6CareerAttribute(screen, screen.Options.Single(x => x.Quote?.AttributeId == "Body").Quote!)!;
                if (ownerChange) { owners.Set(ContactsOwnerB); owners.Set(OwnerScope.LocalSingleUser); }
                else
                {
                    EditSr6Career(runtime.StateDirectory, id, root => root.Element("karma")!.Value = "101");
                    await runtime.Presenter.LoadAsync(id, default);
                }
                Require(await coordinator.ConfirmSr6CareerAttributeAsync(review, () => true) is null && probe!.Advances == 0,
                    "Stale owner/revision review reached the service.");
                Require(new FileWorkspaceStore(runtime.StateDirectory).Get(id).Value!.Document.AuxiliaryState.Sr6CareerAttributeReceipts is null,
                    "Stale review changed the durable workspace.");
            }

            await using (var imported = new NativeRewardRuntime(contentRoot, creationBootstrap: true, productionCreationOverview: true))
            {
                var seedId = await SeedSr6CareerAttributes(imported, 5);
                // Import only canonical character XML. Retain its real SR6 settings
                // identity, but do not transfer the seed's workspace auxiliary archive.
                var xml = new FileWorkspaceStore(imported.StateDirectory).Get(seedId).Value!.Document.Content;
                var import = await imported.Client.ImportAsync(new WorkspaceImportDocument(
                    xml, "sr6"), default);
                Require((await imported.Client.SaveAsync(import.Id, default)).Success, "SR6 import did not save.");
                await imported.Presenter.LoadAsync(import.Id, default);
                Require(imported.Presenter.State.WorkspaceId == import.Id && imported.Presenter.State.Error is null,
                    "Archive-free SR6 import failed presenter load: " + imported.Presenter.State.Error);
                var screen = await imported.Coordinator.LoadSr6CareerAttributesAsync(imported.Coordinator.State, () => true);
                Require(screen is not null, "Archive-free SR6 import has no Career screen: "
                    + $"created={imported.Coordinator.State.Profile?.Created}, edition={imported.Coordinator.State.Rules?.GameEdition}, "
                    + $"dirty={imported.Coordinator.State.IsDirty}, revisions={imported.Coordinator.State.ContentRevision}/{imported.Coordinator.State.SavedRevision}.");
                Require(screen!.Options.All(x => x.Quote is null) && screen.Pending is null,
                    "An archive-free import acquired invented advancement eligibility: "
                    + string.Join(", ", screen.Options.Select(x => $"{x.Outcome}/{x.Quote?.AttributeId}/{x.Quote?.CanAdvance}")));
            }

            Sr6CareerAttributeProbe? absentProbe = null;
            await using (var runtime = new NativeRewardRuntime(contentRoot, creationBootstrap: true,
                productionCreationOverview: true, sr6CareerAttributeDecorator: service =>
                    absentProbe = new(service) { ThrowBeforeAdvance = true }))
            {
                await SeedSr6CareerAttributes(runtime, 5);
                var coordinator = runtime.Coordinator;
                var screen = (await coordinator.LoadSr6CareerAttributesAsync(coordinator.State, () => true))!;
                var review = coordinator.ReviewSr6CareerAttribute(screen, screen.Options.Single(x => x.Quote?.AttributeId == "Body").Quote!)!;
                Require((await coordinator.ConfirmSr6CareerAttributeAsync(review, () => true))?.Receipt is null,
                    "Unknown absent operation was reported saved.");
                var pendingScreen = (await coordinator.LoadSr6CareerAttributesAsync(coordinator.State, () => true))!;
                Require((await coordinator.RecoverSr6CareerAttributeAsync(pendingScreen, () => true))?.Receipt is null,
                    "NotFound became a successful mutation.");
                var retained = (await coordinator.LoadSr6CareerAttributesAsync(coordinator.State, () => true))!;
                Require(retained.Pending?.OperationId == review.Command.OperationId && retained.Options.Count == 0
                    && absentProbe!.Advances == 1, "Uncertain NotFound discarded or replayed the command.");
            }

            string directory = Directory.CreateTempSubdirectory("sr6-attribute-reopen-").FullName;
            try
            {
                CharacterWorkspaceId id;
                Sr6CareerAttributeCommand pending;
                await using (var runtime = new NativeRewardRuntime(contentRoot, creationBootstrap: true,
                    productionCreationOverview: true, retainedStateDirectory: directory,
                    sr6CareerAttributeDecorator: service => new Sr6CareerAttributeProbe(service) { LoseAdvance = true, FailLookup = true }))
                {
                    id = await SeedSr6CareerAttributes(runtime, 5);
                    var coordinator = runtime.Coordinator;
                    var screen = (await coordinator.LoadSr6CareerAttributesAsync(coordinator.State, () => true))!;
                    var review = coordinator.ReviewSr6CareerAttribute(screen, screen.Options.Single(x => x.Quote?.AttributeId == "Body").Quote!)!;
                    pending = review.Command;
                    var result = await coordinator.ConfirmSr6CareerAttributeAsync(review, () => true);
                    Require(result?.Receipt is null, "Lost response and failed lookup announced a successful save.");
                    var retained = (await coordinator.LoadSr6CareerAttributesAsync(coordinator.State, () => true))!;
                    Require(retained.Pending?.OperationId == pending.OperationId && retained.Options.Count == 0,
                        "Uncertain write lost its exact recovery command or offered another purchase.");
                }
                Sr6CareerAttributeProbe? coldProbe = null;
                await using (var cold = new NativeRewardRuntime(contentRoot, productionCreationOverview: true,
                    retainedStateDirectory: directory, sr6CareerAttributeDecorator: service => coldProbe = new(service)))
                {
                    await cold.Coordinator.InitializeAsync();
                    await AccountStartupTask(cold.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
                    await cold.Presenter.LoadAsync(id, default);
                    var coordinator = cold.Coordinator;
                    var landing = new BuildPage(coordinator);
                    CompleteSr6CareerAttributeLandingScroll(landing);
                    var window = new Window(new NavigationPage(landing));
                    using var alerts = new IssuedPageAlerts(landing, window);
                    await alerts.PreflightAsync();
                    await Sr6CareerAttributeStepAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(landing, "OnAppearing")),
                        "cold reopen: landing appearance");
                    Require(IssuedElements(landing).OfType<Button>().Any(x => x.AutomationId == "build-sr6-career-attributes" && x.IsEnabled),
                        "A new process/session did not expose the ordinary SR6 Career entry.");
                    var screen = (await coordinator.LoadSr6CareerAttributesAsync(coordinator.State, () => true))!;
                    Require(screen.Pending?.OperationId == pending.OperationId, "Cold reopen replaced the uncertain operation ID.");
                    var recovered = await coordinator.RecoverSr6CareerAttributeAsync(screen, () => true);
                    Require(recovered is { Receipt.KarmaAfter: 70, Refreshed: true } && coldProbe!.Advances == 0 && coldProbe.Lookups == 1,
                        "Cold recovery did not use only authoritative lookup and presenter refresh.");
                    Require(new FileWorkspaceStore(directory).Get(id).Value!.Document.AuxiliaryState.Sr6CareerAttributeReceipts!.Count == 1,
                        "Cold recovery duplicated the purchase.");
                    IssuedPageLifecycle(landing, "OnDisappearing");
                }
            }
            finally { Directory.Delete(directory, recursive: true); }
            await RunSr6CareerAttributeInFlightVisibilityAsync(contentRoot, ui);
            ui.AssertHealthy();
            Console.WriteLine("PASS SR6 Career attribute native entry, legal save, natural ceiling, cancel, stale review, duplicate, cold recovery and in-flight visibility");
        });
    }

    private static async Task RunSr6CareerAttributeInFlightVisibilityAsync(string contentRoot, IssuedPageUiContext ui)
    {
        foreach (bool lookup in new[] { false, true })
        foreach (bool ownerChange in new[] { false, true })
        {
            string scenario = $"{(lookup ? "receipt lookup" : "confirmation")}/{(ownerChange ? "owner" : "workspace")}";
            var owners = new ControlledLinkedOwner();
            var gate = new Sr6CareerAttributeCallGate();
            Sr6CareerAttributeProbe? probe = null;
            // A lost confirmation response keeps the reviewed attribute/Karma on screen during receipt lookup.
            await using var runtime = new NativeRewardRuntime(contentRoot, creationBootstrap: true,
                productionCreationOverview: true, linkedOwners: owners, sr6CareerAttributeDecorator: service =>
                    probe = new(service) { AdvanceGate = lookup ? null : gate, LookupGate = lookup ? gate : null,
                        LoseAdvance = lookup });
            var id = await SeedSr6CareerAttributes(runtime, 5);
            var coordinator = runtime.Coordinator;
            var original = coordinator.State;
            var otherXml = XDocument.Parse(new FileWorkspaceStore(runtime.StateDirectory).Get(id).Value!.Document.Content);
            otherXml.Root!.SetElementValue("name", "Other runner");
            otherXml.Root.SetElementValue("karma", 7);
            var other = await runtime.Client.ImportAsync(new WorkspaceImportDocument(
                otherXml.ToString(SaveOptions.DisableFormatting), "sr6"), default);
            Require((await runtime.Client.SaveAsync(other.Id, default)).Success, scenario + ": SETUP: other workspace did not save.");
            var page = new Sr6CareerAttributePage(coordinator);
            var window = new Window(new NavigationPage(page));
            using var alerts = new IssuedPageAlerts(page, window);
            await alerts.PreflightAsync();
            Button Button(string suffix) => IssuedElements(page).OfType<Button>().Single(x => x.AutomationId == "sr6-career-attribute-" + suffix);
            Task Click(Button button) => Sr6CareerAttributeStepAsync(
                ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked()), $"{scenario}: {button.AutomationId}");
            Task? action = null;
            try
            {
                await Sr6CareerAttributeStepAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")),
                    scenario + ": Career attributes appearance");
                await Click(Button("select-Body"));
                var displayedQuote = IssuedElements(page).OfType<Label>().Single(x => x.AutomationId == "sr6-career-attribute-quote-Body");
                Require(probe!.Quotes.Last(x => x.AttributeId == "Body") is { NaturalRating: 5, AvailableKarma: 100 },
                    scenario + ": SETUP: original attribute and Karma were not quoted.");
                string quoteText = displayedQuote.Text;
                action = Click(Button("confirm"));
                var command = await Sr6CareerAttributeStepAsync(gate.Entered.Task, scenario + ": service suspension");
                Require(!action.IsCompleted && !gate.Resumed.Task.IsCompleted && IssuedElements(page).Contains(displayedQuote),
                    scenario + ": SETUP: service did not suspend with the reviewed data displayed.");
                Require(probe.AdvanceCommand is { } dispatched
                    && Sr6CareerAttributeIntegrity.Digest(dispatched) == Sr6CareerAttributeIntegrity.Digest(command),
                    scenario + ": receipt lookup changed the originally dispatched command.");

                var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                EventHandler observeChange = (_, _) => changed.TrySetResult();
                coordinator.Changed += observeChange;
                try
                {
                    if (ownerChange)
                    {
                        owners.Set(ContactsOwnerB);
                        // Raise an ordinary coordinator event; do not invoke page refresh or its stale handler.
                        coordinator.SelectGroup(null);
                    }
                    else
                    {
                        await Sr6CareerAttributeStepAsync(runtime.Presenter.LoadAsync(other.Id, default),
                            scenario + ": switch workspace while suspended");
                        Require(coordinator.State.WorkspaceId == other.Id && coordinator.State.Error is null,
                            scenario + ": SETUP: other runner failed to load: " + coordinator.State.Error);
                    }
                    await Sr6CareerAttributeStepAsync(changed.Task, scenario + ": coordinator change notification");
                    await Sr6CareerAttributeUiTurnAsync(ui, scenario + ": conceal suspended data");
                    Require(!coordinator.IsSr6CareerAttributeOwnerVisible(new(original, [], null)),
                        scenario + ": SETUP: original owner/workspace remained visible.");
                    Require(!action.IsCompleted && !gate.Release.Task.IsCompleted && !gate.Resumed.Task.IsCompleted,
                        scenario + ": stale display assertion ran after the service resumed.");
                    RequireSr6CareerAttributeDataHidden(page, quoteText, scenario + " while suspended");
                }
                finally { coordinator.Changed -= observeChange; }

                gate.Release.TrySetResult();
                await action;
                action = null;
                await Sr6CareerAttributeUiTurnAsync(ui, scenario + ": completion refresh");
                RequireSr6CareerAttributeDataHidden(page, quoteText, scenario + " after completion");
                Require(probe.Advances == 1 && probe.Lookups == (lookup ? 1 : 0),
                    scenario + ": a retired page dispatched another operation or lookup.");

                probe.AdvanceGate = probe.LookupGate = null;
                if (ownerChange)
                {
                    owners.Set(OwnerScope.LocalSingleUser);
                    // The controlled owner has no account-change event. Use the
                    // native owner-initialization order for both actual presenters
                    // before reopening; loading only the overview leaves Shell stale.
                    await Sr6CareerAttributeStepAsync(runtime.Shell.InitializeAsync(default), scenario + ": restore Shell owner");
                    await Sr6CareerAttributeStepAsync(runtime.Presenter.InitializeAsync(default), scenario + ": restore overview owner");
                }
                await Sr6CareerAttributeStepAsync(runtime.Presenter.LoadAsync(id, default), scenario + ": reopen original runner");
                Require(coordinator.State.WorkspaceId == id && coordinator.State.Error is null,
                    scenario + ": SETUP: original runner failed to reopen: " + coordinator.State.Error);
                Require(coordinator.State.DisplayOwnerContext == owners.Capture() && runtime.Shell.State.OwnerContext == owners.Capture(),
                    scenario + ": SETUP: overview and Shell did not restore the current owner.");
                await Sr6CareerAttributeUiTurnAsync(ui, scenario + ": return to original runner");
                RequireSr6CareerAttributeDataHidden(page, quoteText, scenario + " after returning to the runner");
                var pending = await Sr6CareerAttributeStepAsync(coordinator.LoadSr6CareerAttributesAsync(coordinator.State, () => true),
                    scenario + ": load pending recovery");
                Require(pending is not null, scenario + ": SETUP: original runner has no recovery screen after reopening.");
                Require(pending!.Pending?.OperationId == command.OperationId && pending.Options.Count == 0
                    && Sr6CareerAttributeIntegrity.Digest(pending.Pending) == Sr6CareerAttributeIntegrity.Digest(command),
                    scenario + ": invalidation replaced or discarded the original recovery command.");
                var recovered = await Sr6CareerAttributeStepAsync(coordinator.RecoverSr6CareerAttributeAsync(pending, () => true),
                    scenario + ": recover original command");
                Require(recovered is { Receipt.KarmaAfter: 70, Refreshed: true }
                    && recovered.Receipt.Command.OperationId == command.OperationId
                    && Sr6CareerAttributeIntegrity.Digest(recovered.Receipt.Command) == Sr6CareerAttributeIntegrity.Digest(command)
                    && probe.Advances == 1 && probe.Lookups == (lookup ? 2 : 1)
                    && probe.LookupCommands.All(x => Sr6CareerAttributeIntegrity.Digest(x) == Sr6CareerAttributeIntegrity.Digest(command)),
                    scenario + ": recovery replayed or changed the original operation.");
                await Sr6CareerAttributeUiTurnAsync(ui, scenario + ": recovery refresh");
                RequireSr6CareerAttributeDataHidden(page, quoteText, scenario + " after recovery");
                var saved = new FileWorkspaceStore(runtime.StateDirectory).Get(id).Value!;
                Require(saved.Document.AuxiliaryState.Sr6CareerAttributeReceipts!.Single().Command.OperationId == command.OperationId
                    && XDocument.Parse(saved.Document.Content).Descendants("expense").Count() == 1,
                    scenario + ": recovery duplicated the durable purchase.");
                Console.WriteLine("PASS SR6 Career attribute in-flight " + scenario);
            }
            finally
            {
                gate.Release.TrySetResult();
                try { if (action is not null) await action; }
                finally { IssuedPageLifecycle(page, "OnDisappearing"); }
            }
        }
    }

    private static void CompleteSr6CareerAttributeLandingScroll(BuildPage page)
    {
        // BuildPage dispatches an actual async-void scroll reset on appearance.
        // Supply only the missing platform completion, as in the SR6 foundation
        // route harness, so the managed pump can join that callback too.
        var scroll = (IScrollViewController)(ScrollView)page.Content!;
        scroll.ScrollToRequested += (_, _) => scroll.SendScrollFinished();
    }

    private static async Task Sr6CareerAttributeStepAsync(Task task, string step)
    {
        try { await task.WaitAsync(TimeSpan.FromSeconds(10)); }
        catch (TimeoutException error)
        {
            throw new IssuedPageUnjoinedException("SR6 Career attributes did not finish: " + step, error);
        }
    }

    private static async Task<T> Sr6CareerAttributeStepAsync<T>(Task<T> task, string step)
    {
        await Sr6CareerAttributeStepAsync((Task)task, step);
        return await task;
    }

    private static async Task Sr6CareerAttributeUiTurnAsync(IssuedPageUiContext ui, string step)
    {
        var dispatched = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        ui.Post(_ => dispatched.TrySetResult(), null);
        await Sr6CareerAttributeStepAsync(dispatched.Task, step);
    }

    private static void RequireSr6CareerAttributeDataHidden(Sr6CareerAttributePage page, string quoteText, string scenario)
    {
        var elements = IssuedElements(page).ToArray();
        Require(!elements.OfType<Label>().Any(x => x.AutomationId?.StartsWith("sr6-career-attribute-quote-", StringComparison.Ordinal) == true
                || x.AutomationId == "sr6-career-attribute-saved" || x.Text == quoteText
                || x.Text?.Contains(Sr6CreationCopy.Label("Body"), StringComparison.Ordinal) == true
                || x.Text?.Contains("100", StringComparison.Ordinal) == true || x.Text?.Contains("70", StringComparison.Ordinal) == true)
            && !elements.OfType<Button>().Any(x => x.AutomationId == "sr6-career-attribute-confirm"
                || x.AutomationId?.StartsWith("sr6-career-attribute-select-", StringComparison.Ordinal) == true),
            scenario + ": original quotes, attribute ratings, Karma or purchase actions remained displayed.");
    }

    private sealed class Sr6CareerAttributeCallGate
    {
        internal readonly TaskCompletionSource<Sr6CareerAttributeCommand> Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource Resumed = new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal void Suspend(Sr6CareerAttributeCommand command)
        {
            Entered.TrySetResult(command);
            try { Release.Task.WaitAsync(TimeSpan.FromSeconds(30)).GetAwaiter().GetResult(); }
            finally { Resumed.TrySetResult(); }
        }
    }

    private static async Task<CharacterWorkspaceId> SeedSr6CareerAttributes(NativeRewardRuntime runtime, int body, int bonus = 0)
    {
        var coordinator = runtime.Coordinator;
        await coordinator.InitializeAsync();
        await AccountStartupTask(coordinator).WaitAsync(TimeSpan.FromSeconds(10));
        await coordinator.CreateRunnerAsync();
        await runtime.Presenter.UpdateDialogFieldAsync("newCharacterRulesetId", "sr6", default);
        await runtime.Presenter.UpdateDialogFieldAsync("newCharacterName", "SR6 advancement", default);
        await runtime.Presenter.UpdateDialogFieldAsync("newCharacterBuildMethod", "Priority", default);
        await coordinator.ExecuteDialogActionAsync("create_character");
        Require(!coordinator.CanOpenSr6CareerAttributes(coordinator.State), "SR6 Creation entered Career advancement.");
        var initial = (await coordinator.LoadSr6FoundationAsync()).Value!;
        var selection = new Sr6CreationFoundationSelection("human", bonus > 0 ? "adept" : "mundane",
            [new("heritage", bonus > 0 ? "E" : "D"), new("talent", bonus > 0 ? "B" : "E"), new("attributes", "A"),
             new("skills", bonus > 0 ? "C" : "B"), new("resources", bonus > 0 ? "D" : "C")])
        {
            Attributes = new(Sr6CreationAttributeIds.Ordered.Select(id => new Sr6CreationAttributeSpend(id, id == "Body" ? body - 1 : 0, 0)).ToArray()),
            Skills = new([new("Athletics", 1, [])]), Karma = new([], [], 0),
            Knowledge = new("German", [new(Guid.NewGuid(), "Seattle")], []), Contacts = new([]), Gear = new([]), Lifestyle = new("street", 1),
            TalentAllocation = bonus > 0 ? new(0) : null,
            AdeptPowers = bonus > 0 ? new([new("improved-attribute-body", bonus)]) : null
        };
        var preview = await coordinator.PreviewSr6FoundationAsync(initial, selection);
        Require(preview.Value is not null, "SR6 seed failed: " + string.Join(",", preview.Blockers));
        Require((await coordinator.ConfirmSr6FoundationAsync(preview.Value!, true)).Commit is not null, "SR6 creation choices did not persist.");
        var foundation = (await coordinator.LoadSr6FoundationAsync()).Value!;
        var review = (await coordinator.ReviewSr6FinalizationAsync(foundation, () => true)).Value!;
        Require((await coordinator.ConfirmSr6FinalizationAsync(review, true, true, () => true)).Receipt is not null, "SR6 finalization did not persist.");
        var id = coordinator.State.WorkspaceId!.Value;
        // Fixture setup only: the production path never edits XML or manufactures eligibility.
        EditSr6Career(runtime.StateDirectory, id, root =>
        {
            root.Element("karma")!.Value = "100";
            root.Element("attributes")!.Elements().Single(x => x.Element("sr6id")?.Value == "Body")
                .SetElementValue("metatypeaugmax", 10);
        });
        await runtime.Presenter.LoadAsync(id, default);
        return id;
    }

    private static void EditSr6Career(string directory, CharacterWorkspaceId id, Action<XElement> edit)
    {
        var store = new FileWorkspaceStore(directory);
        var saved = store.Get(id).Value!;
        var root = XDocument.Parse(saved.Document.Content).Root!;
        edit(root);
        Require(store.ReplaceWorkspaceDocumentAndCheckpoint(id, saved.ContentRevision,
            saved.Document with { State = saved.Document.State with { Payload = root.ToString(SaveOptions.DisableFormatting) } }).Success,
            "SR6 fixture setup did not persist.");
    }

    private sealed class Sr6CareerAttributeProbe(ISr6CareerAttributeAdvancementService actual) : ISr6CareerAttributeAdvancementService
    {
        internal int Advances, Lookups;
        internal bool LoseAdvance, FailLookup, ThrowBeforeAdvance;
        internal Sr6CareerAttributeCommand? AdvanceCommand;
        internal Sr6CareerAttributeCallGate? AdvanceGate, LookupGate;
        internal readonly List<Sr6CareerAttributeQuote> Quotes = [];
        internal readonly List<Sr6CareerAttributeCommand> LookupCommands = [];
        public Sr6CareerAttributeResult Quote(OwnerContextStamp owner, CharacterWorkspaceId id, string attribute)
        {
            var result = actual.Quote(owner, id, attribute);
            if (result.Quote is { } quote) Quotes.Add(quote);
            return result;
        }
        public Sr6CareerAttributeResult Advance(OwnerContextStamp owner, Sr6CareerAttributeCommand command)
        {
            Advances++;
            AdvanceCommand = command;
            if (ThrowBeforeAdvance) throw new IOException("Uncertain dispatch failure");
            var result = actual.Advance(owner, command);
            // Suspend the service response after Core has released its storage/owner leases.
            AdvanceGate?.Suspend(command);
            if (LoseAdvance) throw new IOException("Lost result after Core returned");
            return result;
        }
        public Sr6CareerAttributeResult Lookup(OwnerContextStamp owner, Sr6CareerAttributeCommand command)
        {
            Lookups++;
            LookupCommands.Add(command);
            if (FailLookup) throw new IOException("Lookup unavailable");
            var result = actual.Lookup(owner, command);
            LookupGate?.Suspend(command);
            return result;
        }
    }
}
