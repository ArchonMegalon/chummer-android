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
            foreach (string phase in new[] { "preview", "confirm", "recover", "return-after-reload", "stale-without-journal", "confirmed-list" })
            {
                bool returningAfterReload = phase == "return-after-reload";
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
                var service = (returningAfterReload || phase == "confirmed-list")
                    ? DispatchProxy.Create<ICharacterCareerSpiritFetteringService, SpiritCareerReturnProbe>()
                    : DispatchProxy.Create<ICharacterCareerSpiritFetteringService, SpiritCareerFeedbackProbe>();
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
                    if (phase == "stale-without-journal")
                    {
                        Require(await runtime.Coordinator.ApplyCharacterNotesEditAsync(new(runtime.Id, entry.Runner.ContentRevision,
                            "Later ordinary save", string.Empty, string.Empty) { OriginalOwner = entry.Owner }),
                            "SETUP: ordinary save did not advance the runner revision.");
                        var fresh = runtime.Coordinator.CaptureCareerSocialEntry()
                            ?? throw new InvalidOperationException("SETUP: current Career entry unavailable after save.");
                        Require(entry.Runner.IsCleanSavedSr5() && fresh.Runner.IsCleanSavedSr5()
                            && fresh.Owner == entry.Owner && fresh.Runner.SameSelection(entry.Runner)
                            && fresh.Runner.SavedRevision > entry.Runner.SavedRevision
                            && !runtime.Coordinator.IsCareerSocialEntryCurrent(entry)
                            && journal.Read(entry.Owner, entry.Runner.WorkspaceId) is null,
                            "SETUP: refusal requires a clean stale entry in the same owner/activation without recovery evidence.");
                        var files = new FileWorkspaceStore(runtime.StateDirectory);
                        var before = files.Get(ContactsOwnerA, runtime.Id).Value!;
                        int lists = probe.Lists;
                        Require(await runtime.Coordinator.LoadCareerSpiritFetteringAsync(entry, () => true, default) is null
                            && probe.Lists == lists && probe.Commits == 0 && probe.Lookups == 0 && probe.Finalizes == 0,
                            "A stale entry without a journal listed a newer revision or dispatched work.");
                        var current = await runtime.Coordinator.LoadCareerSpiritFetteringAsync(fresh, () => true, default);
                        Require(current is { Pending: null, Spirits.Count: 1 } && current.Entry == fresh
                            && probe.Lists == lists + 1 && probe.Commits == 0 && probe.Lookups == 0 && probe.Finalizes == 0
                            && journal.Read(entry.Owner, entry.Runner.WorkspaceId) is null,
                            "The exact current entry must remain listable without creating a recovery operation.");
                        RequireSameRewardDocument(before, files.Get(ContactsOwnerA, runtime.Id).Value!);
                        Console.WriteLine($"PASS Career {entity} stale without journal: refused before listing, exact current revision admitted.");
                        continue;
                    }
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => SpiritFeedbackLifecycle(page, "OnAppearing")));
                    await ui.DrainDispatchedAsyncVoidAsync();
                    if (phase != "preview") await Tap(Find(page, reviewId));
                    if (phase == "confirmed-list")
                    {
                        var direct = (SpiritCareerReturnProbe)probe;
                        var confirm = Find(page, confirmId);
                        direct.Release.Set();
                        direct.HoldList = true;
                        waiting = ui.BeginAsyncVoid(() => ((IButtonController)confirm).SendClicked());
                        await direct.ListEntered.Task.WaitAsync(TimeSpan.FromSeconds(20));
                        Require(!waiting.IsCompleted && direct.Commits == 1 && direct.Lookups == 2
                            && journal.Read(entry.Owner, entry.Runner.WorkspaceId) is null
                            && IssuedElements(page).OfType<Label>().Any(label => label.IsVisible
                                && label.AutomationId == "sr5-career-spirit-fettering-notice")
                            && !IssuedElements(page).Any(item => item.AutomationId is confirmId or recoverId or reviewId),
                            "A verified direct save must retire Confirm before its next List returns.");
                        ((IButtonController)Find(page, closeId)).SendClicked();
                        Require(ReferenceEquals(navigation.CurrentPage, root), "Close did not leave the held choices.");
                        SpiritFeedbackLifecycle(page, "OnDisappearing");
                        await waiting.WaitAsync(TimeSpan.FromSeconds(5));
                        Require(!direct.ListRelease.IsSet, "Close waited for the held choices.");
                        direct.ListRelease.Set();
                        await direct.ListReturned.Task.WaitAsync(TimeSpan.FromSeconds(20));
                        await ui.DrainDispatchedAsyncVoidAsync();
                        await Tap(confirm);
                        Require(!IssuedElements(page).Any(item => item.AutomationId == "sr5-career-spirit-fettering-notice")
                            && ReferenceEquals(navigation.CurrentPage, root) && direct.Commits == 1 && direct.Lookups == 2
                            && direct.Finalizes == 0 && alerts.Titles.Count == 0 && runtime.Coordinator.State.SavedRevision == 2,
                            "Late choices revived an old receipt or repeated the paid save.");
                        Console.WriteLine($"PASS Career {entity} Close during post-confirm choices, one save.");
                        continue;
                    }
                    if (phase == "recover" || returningAfterReload)
                    {
                        probe.Scenario = returningAfterReload ? "lost-reply" : "stop-recovery";
                        probe.Release.Set();
                        await Tap(Find(page, confirmId));
                        Require(journal.Read(entry.Owner, entry.Runner.WorkspaceId) is not null && probe.Commits == 1,
                            "SETUP: the missing first lookup must retain the original commit for recovery.");
                        probe.Release.Reset();
                        probe.Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
                        if (!returningAfterReload) probe.PendingRead = "Lookup";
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
                    // Return-after-reload holds the second recovery lookup, after
                    // the lost commit reply and failed initial receipt lookup.
                    int lookups = returningAfterReload ? 3 : phase == "recover" ? 2 : 0;
                    Require(probe.Lookups == (returningAfterReload ? 2 : phase == "recover" ? 1 : 0),
                        "Unexpected lookup before Close.");
                    if (returningAfterReload)
                        Require(runtime.Coordinator.State.SavedRevision == 2
                            && !runtime.Coordinator.IsCareerSocialEntryCurrent(entry),
                            "SETUP: recovery must load the paid revision before leaving the original page.");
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
                        if (returningAfterReload)
                        {
                            // Recreate the readers: recovery must use disk evidence,
                            // not a retained service result or journal instance.
                            journal = new CareerSpiritFetteringJournal(Path.Combine(runtime.StateDirectory, "spirit-close"));
                            SetMagicDependency(runtime.Coordinator, "_careerSpiritFetteringJournal", journal);
                            probe.Inner = new CharacterCareerSpiritFetteringService(
                                new FileWorkspaceStore(runtime.StateDirectory), runtime.SourceResolver, owners);
                            Require(journal.Read(entry.Owner, entry.Runner.WorkspaceId) == pending,
                                "Reopening lost the durable original operation.");
                        }
                        reopened = returningAfterReload ? page : new CareerSpiritFetteringPage(runtime.Coordinator, entry);
                        await navigation.PushAsync(reopened, false);
                        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => SpiritFeedbackLifecycle(reopened, "OnAppearing")));
                        await ui.DrainDispatchedAsyncVoidAsync();
                        Require(!IssuedElements(reopened).OfType<Button>().Any(x => x.AutomationId == reviewId || x.AutomationId == confirmId),
                            "Reopening an uncertain operation offered another review or confirmation.");
                        Require(IssuedElements(reopened).OfType<Button>().SingleOrDefault(x => x.AutomationId == recoverId)
                            is { IsEnabled: true },
                            "Returning after a saved reload did not admit recovery of the original operation.");
                        var recover = Find(reopened, recoverId);
                        if (probe is SpiritCareerReturnProbe gate)
                        {
                            const string reloadId = "sr5-career-spirit-fettering-reload";
                            var paid = saved.Document.AuxiliaryState.CharacterCareerSpiritFetteringReceipts!.Single();
                            string savedNotice = string.Format(System.Globalization.CultureInfo.CurrentCulture,
                                Sr5CareerFlowStrings.Text("Saved. Karma: {0}."), paid.Quote!.KarmaAfter);
                            int listsBefore = gate.Lists;
                            void RequireSettled()
                            {
                                Require(journal.Read(entry.Owner, entry.Runner.WorkspaceId) is null
                                    && gate.Commits == 1 && gate.Lookups == lookups + 2 && gate.Finalizes == finalizes
                                    && IssuedElements(reopened).OfType<Label>().Count(label =>
                                        label.AutomationId == "sr5-career-spirit-fettering-notice" && label.IsVisible
                                        && label.Text == savedNotice) == 1
                                    && !IssuedElements(reopened).Any(item => item.AutomationId is confirmId or recoverId or reviewId),
                                    "Loading choices must preserve the paid receipt and retire old recovery and review controls.");
                            }

                            gate.HoldList = true;
                            waiting = ui.BeginAsyncVoid(() => ((IButtonController)recover).SendClicked());
                            await gate.ListEntered.Task.WaitAsync(TimeSpan.FromSeconds(20));
                            RequireSettled();
                            Require(!waiting.IsCompleted && gate.Lists == listsBefore + 1
                                && Find(reopened, stopId) is { IsVisible: true, IsEnabled: true }
                                && Find(reopened, closeId) is { IsVisible: true, IsEnabled: true }
                                && IssuedElements(reopened).OfType<Label>().Any(label =>
                                    label.AutomationId == "sr5-career-spirit-fettering-saving-status" && label.IsVisible
                                    && label.Text == Sr5CareerFlowStrings.Text("Loading…")),
                                "The saved Karma must be visible while the next List is still held.");
                            ((IButtonController)Find(reopened, stopId)).SendClicked();
                            await waiting.WaitAsync(TimeSpan.FromSeconds(5));
                            RequireSettled();
                            Require(!gate.ListRelease.IsSet && Find(reopened, reloadId).IsEnabled
                                && !Find(reopened, stopId).IsVisible, "Stop waited for List or hid the read-only retry.");
                            gate.ListRelease.Set();
                            await gate.ListReturned.Task.WaitAsync(TimeSpan.FromSeconds(20));
                            gate.HoldList = false;
                            await ui.DrainDispatchedAsyncVoidAsync();
                            await Tap(recover);
                            RequireSettled();
                            gate.FailNextList = true;
                            await Tap(Find(reopened, reloadId));
                            RequireSettled();
                            Require(!gate.FailNextList && gate.Lists == listsBefore + 2 && Find(reopened, reloadId).IsEnabled
                                && IssuedElements(reopened).OfType<Label>().Any(label =>
                                    label.AutomationId == "sr5-career-spirit-fettering-list-status" && label.IsVisible
                                    && label.Text == Sr5CareerFlowStrings.Text("Choices could not be loaded.")),
                                "A failed refresh must keep the original receipt and offer a list-only retry.");
                            await Tap(Find(reopened, reloadId));
                            Require(gate.Lists == listsBefore + 3 && Find(reopened, reviewId).IsEnabled
                                && !IssuedElements(reopened).Any(item => item.AutomationId is reloadId or confirmId or recoverId),
                                "Retry did not load fresh choices for the settled revision.");
                            Console.WriteLine($"PASS Career {entity} receipt before choices, Stop and list-only retry.");
                        }
                        else await Tap(recover);
                        // Recovery looks up the original receipt, then checks it again
                        // after reloading the saved runner before clearing the journal.
                        Require(journal.Read(entry.Owner, entry.Runner.WorkspaceId) is null && probe.Commits == 1
                            && probe.Lookups == lookups + 2 && probe.Finalizes == finalizes && runtime.Coordinator.State.SavedRevision == 2,
                            "Reopening failed to reconcile the original saved operation without another dispatch.");
                        RequireSameRewardDocument(saved, store.Get(ContactsOwnerA, runtime.Id).Value!);
                        if (returningAfterReload)
                        {
                            var persisted = new FileWorkspaceStore(runtime.StateDirectory).Get(ContactsOwnerA, runtime.Id).Value!;
                            var receipt = persisted.Document.AuxiliaryState.CharacterCareerSpiritFetteringReceipts?.Single();
                            var graph = XElement.Parse(persisted.Document.Content);
                            var expenses = graph.Element("expenses")!.Elements("expense").ToArray();
                            Require(receipt is { NeverApplied: false, Quote: { KarmaCost: > 0 } quote }
                                && receipt.Command == pending.Command && receipt.CommandDigest == pending.CommandDigest
                                && receipt.Command.Binding.OwnerId == ContactsOwnerA.NormalizedValue
                                && !receipt.Command.Binding.LocalSingleUser
                                && CharacterCareerSpiritFetteringTransaction.IsCoherent(receipt)
                                && (int?)xml.Element("karma") == quote.KarmaBefore
                                && (int?)graph.Element("karma") == quote.KarmaAfter
                                && expenses.Length == xml.Element("expenses")!.Elements("expense").Count() + 1
                                && expenses.Count(expense => (string?)expense.Element("guid") == receipt.ExpenseId?.ToString("D")
                                    && (int?)expense.Element("amount") == -quote.KarmaCost) == 1,
                                "Reopening did not preserve exactly one paid fettering receipt and Karma charge for the saved owner.");
                            Require(string.Equals((string?)graph.Element("spirits")!.Elements("spirit").Single().Element("fettered"),
                                    "True", StringComparison.OrdinalIgnoreCase)
                                && graph.Element("improvements")!.Elements("improvement").Count(improvement =>
                                    (string?)improvement.Element("improvementsource") == "SpiritFettering") == (sprite ? 0 : 1)
                                && runtime.Coordinator.CaptureCareerSocialEntry() is { } current
                                && current.Owner == entry.Owner && current.Runner.SameSelection(entry.Runner)
                                && current.Runner.SavedRevision == persisted.SavedRevision
                                && Find(reopened, reviewId).IsEnabled,
                                "Returning did not show the saved bond and effects for the original owner and runner.");
                        }
                    }
                    else Require(probe.Commits == 0 && probe.Lookups == 0 && probe.Finalizes == 0,
                        "Closing a preview performed a mutation or recovery.");
                }
                finally
                {
                    probe.Release.Set();
                    if (probe is SpiritCareerReturnProbe held) held.ListRelease.Set();
                    if (waiting is not null) await JoinIssuedPageAsync(waiting);
                    SpiritFeedbackLifecycle(page, "OnDisappearing");
                    if (reopened is not null && !ReferenceEquals(reopened, page)) SpiritFeedbackLifecycle(reopened, "OnDisappearing");
                    probe.Release.Dispose();
                    if (probe is SpiritCareerReturnProbe stopped) stopped.ListRelease.Dispose();
                }
                Console.WriteLine($"PASS Career {entity} Close during {phase}: late reply fenced, original operation retained.");
            }
        });
    }

    public class SpiritCareerReturnProbe : SpiritCareerFeedbackProbe
    {
        public bool HoldList;
        public ManualResetEventSlim ListRelease = new();
        public TaskCompletionSource ListEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ListReturned = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool FailNextList;

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            if (method?.Name == "List" && FailNextList)
            {
                FailNextList = false;
                Lists++;
                throw new IOException("Simulated unavailable spirit list.");
            }
            if (method?.Name == "List" && HoldList)
            {
                var response = base.Invoke(method, args);
                ListEntered.TrySetResult();
                try
                {
                    Require(ListRelease.Wait(TimeSpan.FromSeconds(20)), "Post-save choices were not released.");
                    return response;
                }
                finally { ListReturned.TrySetResult(); }
            }
            if (method?.Name == "Lookup" && Lookups == 2)
            {
                Entered.TrySetResult();
                Require(Release.Wait(TimeSpan.FromSeconds(15)), "Post-reload receipt check was not released.");
            }
            return base.Invoke(method, args);
        }
    }
}
