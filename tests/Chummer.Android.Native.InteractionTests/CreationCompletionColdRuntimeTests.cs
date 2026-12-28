using System.Reflection;
using Chummer.Android.Native;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;
using Chummer.Infrastructure.Workspaces;
using Chummer.Presentation;
using Chummer.Presentation.Overview;
using Microsoft.Maui.Controls;

public interface IColdCompletionRefreshPresenter : ICharacterOverviewPresenter, IOwnerBoundWorkspaceRefreshPresenter { }

// Keep real Core/presenter reads; control only the refresh boundary and observed selection.
public class ColdCompletionRefreshProbe : DispatchProxy
{
    internal ICharacterOverviewPresenter Inner = null!;
    internal Func<CancellationToken, Task>? BeforeRefresh;
    internal Action? AfterRefresh;
    internal Func<CharacterOverviewState, CharacterOverviewState>? ObserveState;
    internal int RefreshCalls;

    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        if (method!.DeclaringType == typeof(IOwnerBoundWorkspaceRefreshPresenter)
            && method.Name == nameof(IOwnerBoundWorkspaceRefreshPresenter.LoadAsync))
            return RefreshAsync(method, args!);
        var result = method.Invoke(Inner, args);
        return result is CharacterOverviewState state && ObserveState is { } observe ? observe(state) : result;
    }

    private async Task RefreshAsync(MethodInfo method, object?[] args)
    {
        RefreshCalls++;
        if (BeforeRefresh is { } before) await before((CancellationToken)args[^1]!);
        await (Task)method.Invoke(Inner, args)!;
        AfterRefresh?.Invoke();
    }
}

internal static partial class AfterRunAuthorityHarness
{
    internal static async Task RunCreationCompletionPaidDraftColdAsync(string contentRoot)
    {
        foreach (string scenario in new[] { "cold-draft-commit", "cold-draft-unknown", "cold-owner-switch",
            "cold-tampered", "cold-navigation-failure", "cold-navigation-lifetime" })
            await RunCreationCompletionColdAsync(contentRoot, scenario, paidDraft: true);
    }

    private static VerticalStackLayout ColdRecoveryBody(CreationCompletionRecoveryPage page)
        => page.Content is ScrollView { Content: VerticalStackLayout body }
            ? body : throw new InvalidOperationException("The saved-result page has no scrollable recovery controls.");

    private static async Task RunCreationCompletionColdAsync(string contentRoot, string scenario, bool paidDraft = false)
    {
        string[] allowed = ["cold-draft-commit", "cold-career-commit", "cold-draft-unknown", "cold-career-unknown",
            "cold-owner-switch", "cold-corrupt", "cold-capacity", "cold-tampered", "cold-navigation-failure",
            "cold-private-storage", "cold-discard", "cold-career-owner", "cold-career-tampered", "cold-career-navigation-failure",
            "cold-missing", "cold-factory-fault", "cold-page-generation", "cold-navigation-lifetime",
            "cold-career-navigation-lifetime"];
        Require(allowed.Contains(scenario), "Unknown cold completion scenario.");
        var stages = new ColdCompletionStages(scenario, paidDraft);
        using var ui = new IssuedPageUiContext();
        string directory = Directory.CreateTempSubdirectory("chummer-cold-completion-").FullName;
        await stages.RunAsync("scenario", () => ui.RunAsync(async () =>
        {
            string privateDirectory = Path.Combine(directory, "completion-private");
            string journalFile = Path.Combine(privateDirectory, CreationCompletionCustodyJournal.FileName);
            bool draft = !scenario.StartsWith("cold-career-", StringComparison.Ordinal);
            bool noCommit = scenario.EndsWith("unknown", StringComparison.Ordinal)
                || scenario is "cold-corrupt" or "cold-capacity" or "cold-missing" or "cold-factory-fault";
            bool discard = scenario == "cold-discard";
            var firstOwner = new ControlledLinkedOwner();
            var originalOwner = default(OwnerContextStamp);
            CompletionCustody? original = null;
            CharacterWorkspaceId workspace = default;
            CompletionServiceProbe? firstProbe = null;
            var priorApp = Application.Current;
            try
            {
                // Dispose the complete first graph. Only files and immutable expected identities cross this boundary.
                stages.Mark("first-runtime.create");
                await using (var first = new NativeRewardRuntime(contentRoot, linkedOwners: firstOwner,
                    retainedStateDirectory: directory, creationCompletion: true, creationFinalization: true,
                    productionCreationOverview: true,
                    finalizationDecorator: actual => new ColdFinalizationProbe(actual) { Unavailable = true },
                    completionServiceDecorator: actual => firstProbe = new(actual, ui)
                    {
                        ThrowBeforeDraftApply = noCommit, ThrowAfterDraftApply = !noCommit, DraftLookupUnavailable = true,
                        ThrowBeforeApply = noCommit, ThrowAfterApply = !noCommit
                    }))
                {
                    stages.Mark("first-runtime.prepare");
                    var before = PrepareActualFinalizationReadyContext(first, stopBeforeAttributes: true);
                    CloneFinalizationRecordFixture(first, ContactsOwnerA, before);
                    firstOwner.Set(ContactsOwnerA);
                    originalOwner = firstOwner.Capture();
                    await stages.RunAsync("first-runtime.hydrate", () => HydrateFinalizationOwnerAsync(first, firstOwner, before));
                    workspace = first.Id;
                    var (_, proposal, careerReview) = await stages.RunAsync("first-runtime.prepare-review", () => PrepareCompletionReviewAsync(first, firstOwner, ui));
                    var draftReview = (await stages.RunAsync("first-runtime.draft-review", () => first.Coordinator.ReviewCreationCompletionDraftAsync(proposal))).Value!;
                    Require(draftReview is not null, "SETUP: canonical draft review unavailable.");
                    if (paidDraft)
                    {
                        // Attach a synthetic settled-transport witness to the real
                        // issued proposal. Core Apply, lost reply, process restart,
                        // receipt lookup and navigation all use production paths.
                        var seed = RoundCustody();
                        var open = seed.Original with { Open = seed.Original.Open! with
                            { Selection = seed.Original.Open.Selection with { WorkspaceId = workspace.Value } } };
                        var round = seed with { Owner = originalOwner.Owner.Value, Authority = originalOwner.AuthorityInstanceId,
                            Transition = originalOwner.TransitionRevision, Workspace = workspace.Value,
                            ContentRevision = draftReview.Binding.ContentRevision, SavedRevision = draftReview.Binding.SavedRevision,
                            Original = open, LastCommand = open };
                        Require(first.CompletionCustody.BeginRound(round), "SETUP paid draft fence unavailable.");
                        var paid = RoundDispatch(first.CompletionCustody, round);
                        var witness = CompletionRoundSettlement.Observe(paid, originalOwner, RoundSettled(paid));
                        Require(witness is not null, "SETUP synthetic paid settlement was not witnessed.");
                        var table = typeof(RunnerSessionCoordinator).GetField("_completionProposals",
                            BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(first.Coordinator)!;
                        object?[] arguments = [proposal, null];
                        Require((bool)table.GetType().GetMethod("TryGetValue")!.Invoke(table, arguments)!,
                            "SETUP real issued proposal is missing.");
                        arguments[1]!.GetType().GetProperty("Settlement")!.SetValue(arguments[1], witness);
                    }
                    var files = CompletionFiles(first);
                    if (discard)
                    {
                        Require(first.Coordinator.DiscardCreationCompletion(proposal), "Undispatched discard failed.");
                        Require((await stages.RunAsync("discard.refuse-draft", () => first.Coordinator.ApplyCreationCompletionDraftAsync(draftReview, "discard-cold", true))).Value is null
                            && (await stages.RunAsync("discard.refuse-career", () => first.Coordinator.ApplyCreationCompletionAsync(careerReview, "discard-cold", true))).Value is null,
                            "Discard left either mode authorized.");
                    }
                    else if (draft)
                    {
                        var result = await stages.RunAsync("first-runtime.apply-draft", () => first.Coordinator.ApplyCreationCompletionDraftAsync(draftReview, "cold-completion-draft", true));
                        Require(result.Outcome == "outcome-unknown" && result.Value is null, "SETUP: draft outcome was not hidden.");
                    }
                    else
                    {
                        var result = await stages.RunAsync("first-runtime.apply-career", () => first.Coordinator.ApplyCreationCompletionAsync(careerReview, "cold-completion-career", true));
                        Require(result.Outcome == "outcome-unknown" && result.Value is null, "SETUP: Career outcome was not hidden.");
                    }
                    var journal = new CreationCompletionCustodyJournal(privateDirectory);
                    var rows = journal.Read();
                    Require(rows.Length == (discard ? 0 : 1), "Mutation identity was not durably retained exactly once.");
                    if (discard || noCommit) AssertCompletionFilesUnchanged(first, files);
                    if (!discard)
                    {
                        original = rows.Single();
                        if (paidDraft)
                            Require(original.DraftRound is { } link && original.CareerRound is null
                                && link.CustodyDigest == CharacterCreationFinalizationDigest.Compute(first.CompletionCustody.ReadActiveRounds().Single())
                                && link.ObservedOwnerDigest == CharacterCreationFinalizationDigest.Compute(originalOwner),
                                "Draft dispatch did not durably bind its exact witnessed paid operation before Core.");
                        Require(original.Authority == originalOwner.AuthorityInstanceId && original.Transition == originalOwner.TransitionRevision
                            && original.OwnerStampDigest == CharacterCreationFinalizationDigest.Compute(originalOwner)
                            && original.Workspace == workspace.Value && original.Draft == draft,
                            "Journal lost the original mutation authorization binding.");
                        first.Coordinator.CompleteCreationCompletionNavigation(draft ? draftReview : careerReview);
                        Require(journal.Read().Single() == original, "Unknown custody was retired.");
                    }
                    Require(firstProbe!.DraftApplyCalls + firstProbe.ApplyCalls == (discard ? 0 : 1), "First graph dispatched more than once.");
                    stages.Mark("first-runtime.dispose.begin");
                }
                stages.Mark("first-runtime.dispose.end");

                firstProbe = null; // No old service/review graph participates in recovery.

                // Synthetic pressure entries are never represented as Core commits.
                if (scenario is "cold-capacity" or "cold-corrupt")
                {
                    var journal = new CreationCompletionCustodyJournal(privateDirectory);
                    for (int i = 1; i < RunnerSessionCoordinator.PendingCreationCompletionCapacity; i++)
                        Require(journal.Add(original! with { Id = Guid.NewGuid(), Workspace = "unresolved-pressure-" + i }, 0),
                            "SETUP: unresolved custody pressure failed.");
                    byte[] full = File.ReadAllBytes(journalFile);
                    Require(!new CreationCompletionCustodyJournal(privateDirectory).Add(original! with
                        { Id = Guid.NewGuid(), Workspace = "overflow" }, 0) && full.SequenceEqual(File.ReadAllBytes(journalFile)),
                        "Capacity pressure changed existing custody.");
                    if (scenario == "cold-corrupt") File.AppendAllText(journalFile, "corrupt");
                }
                if (scenario == "cold-private-storage")
                {
                    AssertColdCompletionPrivateFailures(privateDirectory, original!);
                    return;
                }
                string expectedFile = privateDirectory + CreationCompletionCustodyJournal.ExpectedSuffix;
                byte[] expectedBytes = File.ReadAllBytes(expectedFile);
                byte[]? retainedBytes = File.Exists(journalFile) ? File.ReadAllBytes(journalFile) : null;
                if (scenario == "cold-missing")
                {
                    var surviving = new CreationCompletionCustodyJournal(privateDirectory);
                    Require(surviving.Read().Single() == original, "SETUP: surviving journal lost custody.");
                    // Move only the envelope aside as fixture evidence; leave the independent marker intact.
                    File.Move(journalFile, journalFile + ".held");
                    try { surviving.Read(); throw new InvalidOperationException("Missing state became empty in a surviving graph."); }
                    catch (IOException) { }
                    Require(!surviving.IsAvailable && !File.Exists(journalFile), "Missing custody was recreated.");
                }
                if (scenario == "cold-factory-fault")
                    File.SetUnixFileMode(privateDirectory, UnixFileMode.UserRead | UnixFileMode.UserWrite
                        | UnixFileMode.UserExecute | UnixFileMode.GroupRead);
                var freshOwner = new ControlledLinkedOwner();
                freshOwner.Set(ContactsOwnerA);
                Require(freshOwner.Capture().AuthorityInstanceId != originalOwner.AuthorityInstanceId,
                    "SETUP: restart did not create a fresh authority.");
                CompletionServiceProbe? freshProbe = null;
                ColdFinalizationProbe? freshFinalizer = null;
                stages.Mark("cold-runtime.create");
                await using var cold = new NativeRewardRuntime(contentRoot, linkedOwners: freshOwner,
                    retainedStateDirectory: directory, creationCompletion: true, creationFinalization: true,
                    productionCreationOverview: true,
                    finalizationDecorator: actual => freshFinalizer = new(actual),
                    completionServiceDecorator: actual => freshProbe = new(actual, ui));
                if (scenario is "cold-missing" or "cold-factory-fault")
                    Require(!cold.CompletionCustody.IsAvailable, "Production custody factory did not expose a faulted service.");
                cold.Id = workspace;
                var stored = new FileWorkspaceStore(directory).Get(ContactsOwnerA, workspace).Value!;
                await stages.RunAsync("cold-runtime.hydrate", () => HydrateFinalizationOwnerAsync(cold, freshOwner, stored, expectedCreated: !draft && !noCommit && !discard));
                var unchanged = CompletionFiles(cold);
                Require(!cold.Coordinator.TryGetPendingCreationCompletion(out _, out _, out _),
                    "Fresh coordinator unexpectedly retained issued reviews in memory.");
                var recovered = await stages.RunAsync("cold-runtime.readback", () => cold.Coordinator.RecoverColdCompletionAsync());
                if (discard)
                {
                    Require(recovered is null && !cold.Coordinator.HasColdCompletionCustody(), "Discard became a pending mutation after restart.");
                }
                else if (noCommit)
                {
                    Require(recovered is null && cold.Coordinator.HasColdCompletionCustody(), "Missing receipt was treated as no attempt.");
                    await stages.RunAsync("unknown.readback-again", () => cold.Coordinator.RecoverColdCompletionAsync());
                    // New proposals cannot bypass same-workspace custody or global capacity/corruption.
                    if (scenario is "cold-capacity" or "cold-corrupt")
                    {
                        freshOwner.Set(Chummer.Contracts.Owners.OwnerScope.LocalSingleUser);
                        var newBefore = PrepareActualFinalizationReadyContext(cold, stopBeforeAttributes: true);
                        CloneFinalizationRecordFixture(cold, ContactsOwnerA, newBefore);
                        freshOwner.Set(ContactsOwnerA);
                        await stages.RunAsync("unknown.hydrate", () => HydrateFinalizationOwnerAsync(cold, freshOwner, newBefore));
                    }
                    var (_, proposal, careerReview) = await stages.RunAsync("unknown.prepare-review", () => PrepareCompletionReviewAsync(cold, freshOwner, ui));
                    var draftReview = (await stages.RunAsync("unknown.draft-review", () => cold.Coordinator.ReviewCreationCompletionDraftAsync(proposal))).Value!;
                    var beforeRefusal = CompletionFiles(cold);
                    Require((await stages.RunAsync("unknown.refuse-draft", () => cold.Coordinator.ApplyCreationCompletionDraftAsync(draftReview, "cold-retry-draft", true))).Value is null
                        && (await stages.RunAsync("unknown.refuse-career", () => cold.Coordinator.ApplyCreationCompletionAsync(careerReview, "cold-retry-career", true))).Value is null,
                        "Unresolved custody allowed another mutation.");
                    AssertCompletionFilesUnchanged(cold, beforeRefusal);
                    string evidence = scenario == "cold-missing" ? journalFile + ".held" : journalFile;
                    Require(retainedBytes!.SequenceEqual(File.ReadAllBytes(evidence))
                        && expectedBytes.SequenceEqual(File.ReadAllBytes(expectedFile)),
                        "Refusal lost unresolved private bytes or the independent expectation.");
                    if (scenario == "cold-missing")
                        Require(!File.Exists(journalFile), "Fresh graph recreated missing custody as empty.");
                    if (scenario is "cold-missing" or "cold-factory-fault")
                    {
                        // Hydration and actual review reads above remain usable with the faulted singleton.
                        Require(cold.Coordinator.State.Profile is not null, "Custody fault prevented read-only workbench use.");
                        var recovery = new CreationCompletionRecoveryPage(cold.Coordinator);
                        await stages.RunAsync("faulted.OnAppearing.join", () => JoinIssuedPageAsync(ui.BeginAsyncVoid(() => typeof(CreationCompletionRecoveryPage)
                            .GetMethod("OnAppearing", BindingFlags.Instance | BindingFlags.NonPublic,
                                binder: null, types: Type.EmptyTypes, modifiers: null)!.Invoke(recovery, null))));
                        var body = ColdRecoveryBody(recovery);
                        Require(body.Children.OfType<Label>().Single().Text == CreationCompletionPage.Copy("Unknown",
                            "The save result needs checking. Do not submit another completion.")
                            && body.Children.OfType<Button>().Single().Text == CreationCompletionPage.Copy("CheckResult", "Check saved result"),
                            "Faulted custody bypassed the localized recovery admission UI.");
                        typeof(CreationCompletionRecoveryPage).GetMethod("OnDisappearing",
                            BindingFlags.Instance | BindingFlags.NonPublic,
                            binder: null, types: Type.EmptyTypes, modifiers: null)!.Invoke(recovery, null);
                    }
                }
                else
                {
                    Require(recovered is not null && recovered.Custody == original && recovered.ReadOwner == freshOwner.Capture(),
                        "Fresh graph did not obtain exact owner-admitted Core readback.");
                    Require(draft
                        ? freshProbe!.LastDraftLookup is { } lookup && lookup.WorkspaceId == workspace
                            && lookup.IdempotencyKey == original!.Key && lookup.CommandDigest == original.CommandDigest
                        : freshFinalizer!.LastLookup is { } careerLookup && careerLookup.WorkspaceId == workspace && careerLookup.IdempotencyKey == original!.Key,
                        "Cold lookup changed the original exact key/command binding.");
                    Require(new CreationCompletionCustodyJournal(privateDirectory).Read().Single() == original,
                        "Readback alone retired pending navigation.");
                    AssertCompletionFilesUnchanged(cold, unchanged);
                    if (scenario is "cold-owner-switch" or "cold-career-owner")
                    {
                        int reads = freshProbe!.DraftLookupCalls;
                        bool navigated = false;
                        using var pageLifetime = new CancellationTokenSource();
                        Require(!await stages.RunAsync("navigation.owner-changes-before-ack", () => cold.Coordinator.NavigateColdCompletionAsync(recovered!, () =>
                        {
                            navigated = true;
                            freshOwner.Set(ContactsOwnerB);
                            pageLifetime.Cancel();
                            return Task.CompletedTask;
                        }, pageLifetime: pageLifetime.Token)) && navigated, "Owner change after navigation acknowledged stale custody.");
                        Require(await stages.RunAsync("owner-changed.readback", () => cold.Coordinator.RecoverColdCompletionAsync()) is null
                            && !cold.Coordinator.CanDisplayColdCompletion(recovered!) && freshProbe.DraftLookupCalls == reads,
                            "Another account performed lookup or displayed retained receipt.");
                        freshOwner.Set(ContactsOwnerA);
                        navigated = false;
                        Require(!await stages.RunAsync("navigation.stale-owner", () => cold.Coordinator.NavigateColdCompletionAsync(recovered!, () =>
                        {
                            navigated = true;
                            return Task.CompletedTask;
                        })) && !navigated,
                            "ABA rebound captured readback authorization.");
                        Require(retainedBytes!.SequenceEqual(File.ReadAllBytes(journalFile)), "Owner switch retired original custody.");
                    }
                    else if (scenario is "cold-tampered" or "cold-career-tampered")
                    {
                        freshProbe!.TamperDraftLookup = true;
                        freshFinalizer!.TamperReceipt = true;
                        Require(await stages.RunAsync("tampered.readback", () => cold.Coordinator.RecoverColdCompletionAsync()) is null,
                            "Altered exact Core readback was accepted despite a valid recomputed receipt digest.");
                        freshProbe.TamperDraftLookup = false;
                        freshFinalizer.TamperReceipt = false;
                        var forged = recovered! with { };
                        bool navigated = false;
                        Require(!cold.Coordinator.CanDisplayColdCompletion(forged)
                            && !await stages.RunAsync("navigation.forged-readback", () => cold.Coordinator.NavigateColdCompletionAsync(forged, () =>
                            {
                                navigated = true;
                                return Task.CompletedTask;
                            })) && !navigated,
                            "Copied/tampered receipt obtained navigation or retirement.");
                        Require(retainedBytes!.SequenceEqual(File.ReadAllBytes(journalFile)), "Tampering changed original custody.");
                    }
                    else
                    {
                        var app = new ReviewRouteApplication();
                        Application.Current = app;
                        var window = (Window)((Microsoft.Maui.IApplication)app).CreateWindow(null!);
                        ContentPage root = scenario == "cold-draft-commit" ? new BuildPage(cold.Coordinator) : new ContentPage();
                        if (root is BuildPage build)
                        {
                            var scroll = (IScrollViewController)(ScrollView)build.Content!;
                            scroll.ScrollToRequested += (_, _) => scroll.SendScrollFinished();
                        }
                        var shell = new Shell();
                        shell.Navigating += (_, _) => stages.Mark("shell.navigation.begin");
                        shell.Navigated += (_, _) => stages.Mark("shell.navigation.end");
                        shell.Items.Add(new ShellContent { Content = root });
                        await using var lifetime = new ColdPageLifetime(root, ui, stages);
                        window.Page = shell;
                        if (scenario is "cold-navigation-lifetime" or "cold-career-navigation-lifetime")
                        {
                            await AssertColdNavigationLifetimeAsync(cold, recovered!, root, ui, journalFile, retainedBytes!, stages,
                                () => freshProbe!.DraftLookupCalls + freshFinalizer!.LookupCalls);
                        }
                        else if (scenario is "cold-draft-commit" or "cold-career-commit" or "cold-page-generation")
                        {
                            CreationCompletionRecoveryPage actualPage;
                            if (root is BuildPage dashboard)
                            {
                                await stages.RunAsync("dashboard.initial-dispatch.join", ui.DrainDispatchedAsyncVoidAsync);
                                stages.Mark("dashboard.Refresh");
                                IssuedPageLifecycle(dashboard, "Refresh");
                                Require(!cold.Coordinator.Account.IsLinked &&
                                    !MinimalVisible(dashboard).Any(x => x.AutomationId == "creation-completion-open"),
                                    "Cold recovery must not offer new suggestions to an unlinked device.");
                                await stages.RunAsync("dashboard.open-recovery.navigation.join", () => ClickCompletionControlAsync(ui, CompletionPageControl<Button>(dashboard, "creation-completion-cold-open")));
                                actualPage = (CreationCompletionRecoveryPage)root.Navigation.NavigationStack.Last();
                            }
                            else
                            {
                                actualPage = new CreationCompletionRecoveryPage(cold.Coordinator);
                                await stages.RunAsync("recovery.PushAsync", () => root.Navigation.PushAsync(actualPage));
                            }
                            // PushAsync dispatches the first real appearance. Join it
                            // before arranging the controlled disappear/reappear case.
                            await stages.RunAsync("recovery.initial-OnAppearing.dispatch.join", ui.DrainDispatchedAsyncVoidAsync);
                            typeof(CreationCompletionRecoveryPage).GetMethod("OnDisappearing",
                                BindingFlags.Instance | BindingFlags.NonPublic,
                                binder: null, types: Type.EmptyTypes, modifiers: null)!.Invoke(actualPage, null);
                            if (scenario == "cold-page-generation")
                                await AssertColdPageGenerationAsync(actualPage, freshProbe!, ui, journalFile, retainedBytes!, stages);
                            else
                                await stages.RunAsync("recovery.OnAppearing.join", () => JoinIssuedPageAsync(ui.BeginAsyncVoid(() => typeof(CreationCompletionRecoveryPage)
                                    .GetMethod("OnAppearing", BindingFlags.Instance | BindingFlags.NonPublic,
                                        binder: null, types: Type.EmptyTypes, modifiers: null)!.Invoke(actualPage, null))));
                            await stages.RunAsync("recovery.OnAppearing.dispatch.join", ui.DrainDispatchedAsyncVoidAsync);
                            var button = ColdRecoveryBody(actualPage).Children.OfType<Button>().Single();
                            Require(button.IsEnabled, "Actual cold recovery control is unavailable.");
                            await stages.RunAsync("recovery.Continue.navigation-ack.join", () => ClickCompletionControlAsync(ui, button));
                            Require(root.Navigation.NavigationStack.Count == 1
                                && new CreationCompletionCustodyJournal(privateDirectory).Read().Length == 0,
                                "Actual recovery page failed receipt-only navigation/acknowledgement.");
                        }
                        else
                        {
                            var recoveryPage = new ContentPage();
                            await stages.RunAsync("navigation.PushAsync", () => root.Navigation.PushAsync(recoveryPage));
                            if (scenario is "cold-navigation-failure" or "cold-career-navigation-failure")
                            {
                                Require(!await stages.RunAsync("navigation.injected-failure", () => cold.Coordinator.NavigateColdCompletionAsync(recovered!,
                                    () => throw new IOException("Injected navigation failure"))), "Failed navigation retired custody.");
                                Require(retainedBytes!.SequenceEqual(File.ReadAllBytes(journalFile)), "Failed navigation lost original custody.");
                            }
                            Require(await stages.RunAsync("navigation.PopToRootAsync.ack", () => cold.Coordinator.NavigateColdCompletionAsync(recovered!, () => recoveryPage.Navigation.PopToRootAsync()))
                                && root.Navigation.NavigationStack.Count == 1
                                && new CreationCompletionCustodyJournal(privateDirectory).Read().Length == 0,
                                "Successful actual navigation did not acknowledge exact confirmed custody.");
                        }
                        AssertCompletionFilesUnchanged(cold, unchanged);
                    }
                }
                Require(freshProbe!.DraftApplyCalls == 0 && freshProbe.ApplyCalls == 0 && freshFinalizer!.ConfirmCalls == 0,
                    "Cold recovery replayed a paid/character mutation.");
                if (paidDraft)
                {
                    var history = cold.CompletionCustody.ReadRounds().Single();
                    var link = original!.DraftRound!;
                    bool unresolved = noCommit || scenario is "cold-owner-switch" or "cold-tampered";
                    Require(history.Original.OpenId == link.OpenId
                        && CharacterCreationFinalizationDigest.Compute(history with { Retirement = null }) == link.CustodyDigest
                        && (unresolved ? history.Retirement is null && cold.CompletionCustody.Read().Length == 1
                            : history.Retirement == new CompletionRoundRetirement(CompletionRoundDisposition.AppliedDraft,
                                link.Version, link.NextRound, link.ResponseDigest, link.ObservedOwnerDigest)
                                && cold.CompletionCustody.Read().Length == 0),
                        "Cold Draft retirement did not preserve the exact paid fence or distinguish proven and uncertain saves.");
                }
                Require(freshOwner.ActiveLeases == 0, "Recovery leaked an owner lease.");
                stages.Mark("cold-runtime.dispose.begin");
            }
            finally
            {
                stages.Mark("scenario.cleanup");
                Application.Current = priorApp;
            }
        }));
        // A failed join leaves its private fixture intact. Never remove state
        // underneath a runtime that may still own a reader or a writer.
        Directory.Delete(directory, recursive: true);
        Console.WriteLine("PASS actual Core/MAUI save-status recovery: " + scenario + (paidDraft ? " (linked paid Draft)" : ""));
    }

    private sealed class ColdPageLifetime(ContentPage root, IssuedPageUiContext ui, ColdCompletionStages stages)
        : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            stages.Mark("shell.departure.begin");
            await JoinColdPageLifetimePhasesAsync(
                () =>
                {
                    if (root.Navigation.NavigationStack.LastOrDefault() is CreationCompletionRecoveryPage recovery)
                        ((IPageController)recovery).SendDisappearing();
                    return Task.CompletedTask;
                },
                () =>
                {
                    if (root is BuildPage dashboard) IssuedPageLifecycle(dashboard, "OnDisappearing");
                    return Task.CompletedTask;
                },
                () => root is BuildPage dashboard
                    ? dashboard.JoinCreationProjectionQueuesAsync(CancellationToken.None) : Task.CompletedTask,
                () => root is NativePageBase page ? page.JoinPageWorkAsync() : Task.CompletedTask,
                ui.DrainDispatchedAsyncVoidAsync,
                ui.DrainTimersAsync,
                ui.DrainDispatchedAsyncVoidAsync);
            stages.Mark("shell.departure.joined");
        }
    }

    private static async Task JoinColdPageLifetimePhasesAsync(params Func<Task>[] phases)
    {
        List<Exception> failures = [];
        foreach (Func<Task> phase in phases)
        {
            Task? pending = null;
            try { pending = phase(); await pending; }
            catch (Exception error)
            {
                // Await unwraps a faulted aggregate; retain every original failure.
                if (pending?.Exception is { } aggregate) failures.AddRange(aggregate.InnerExceptions);
                else failures.Add(error);
            }
        }
        // All phases finish while the enclosing runtime and UI pump are alive.
        ThrowIssuedPageFailures(failures);
    }

    private sealed class ColdCompletionStages(string scenario, bool paidDraft)
    {
        private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
        private int _next;

        // Only fixed fixture phases, elapsed times and exception types: no owner, runner,
        // receipt, path, command, or exception-message data is emitted here.
        internal void Mark(string phase) => Console.WriteLine(
            $"COLD_STAGE scenario={scenario} paid_draft={paidDraft} phase={phase} elapsed_ms={_clock.ElapsedMilliseconds}");

        internal Task RunAsync(string phase, Func<Task> action)
            => RunAsync(phase, async () => { await action(); return true; });

        internal async Task<T> RunAsync<T>(string phase, Func<Task<T>> action)
        {
            int stage = ++_next;
            long start = _clock.ElapsedMilliseconds;
            Write("begin");
            try
            {
                T result = await action();
                Write("pass");
                return result;
            }
            catch (Exception error)
            {
                Write("fault", error.GetType().Name);
                throw;
            }
            void Write(string outcome, string error = "none") => Console.WriteLine(
                $"COLD_STAGE scenario={scenario} paid_draft={paidDraft} stage={stage} phase={phase} outcome={outcome} elapsed_ms={_clock.ElapsedMilliseconds} duration_ms={_clock.ElapsedMilliseconds - start} error={error}");
        }
    }

    private static async Task AssertColdNavigationLifetimeAsync(NativeRewardRuntime runtime,
        ColdCompletionReadback observed, ContentPage root, IssuedPageUiContext ui,
        string journalFile, byte[] retainedBytes, ColdCompletionStages stages, Func<int> receiptReads)
    {
        var coordinator = runtime.Coordinator;
        var presenterField = typeof(RunnerSessionCoordinator).GetField("_presenter", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var originalPresenter = presenterField.GetValue(coordinator);
        var presenter = DispatchProxy.Create<IColdCompletionRefreshPresenter, ColdCompletionRefreshProbe>();
        var probe = (ColdCompletionRefreshProbe)(object)presenter;
        probe.Inner = runtime.Presenter;
        presenterField.SetValue(coordinator, presenter);
        var timeout = TimeSpan.FromSeconds(30);
        var page = new CreationCompletionRecoveryPage(coordinator);
        var appearing = typeof(CreationCompletionRecoveryPage).GetMethod("OnAppearing",
            BindingFlags.Instance | BindingFlags.NonPublic, binder: null, types: Type.EmptyTypes, modifiers: null)!;
        var disappearing = typeof(CreationCompletionRecoveryPage).GetMethod("OnDisappearing",
            BindingFlags.Instance | BindingFlags.NonPublic, binder: null, types: Type.EmptyTypes, modifiers: null)!;
        var lifetimeField = typeof(CreationCompletionRecoveryPage).GetField("_operationLifetime", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task? pending = null;
        bool failed = false;
        int navigations = 0;
        Task Navigate() { navigations++; return Task.CompletedTask; }
        void Retained() => Require(retainedBytes.SequenceEqual(File.ReadAllBytes(journalFile)),
            "Interrupted cold navigation changed retained custody.");
        try
        {
            using (var cancelled = new CancellationTokenSource())
            {
                cancelled.Cancel();
                Require(!await stages.RunAsync("race.pre-cancelled-caller", () => coordinator.NavigateColdCompletionAsync(observed, Navigate, cancelled.Token))
                    && !await stages.RunAsync("race.pre-cancelled-page", () => coordinator.NavigateColdCompletionAsync(observed, Navigate, pageLifetime: cancelled.Token))
                    && navigations == 0 && probe.RefreshCalls == 0,
                    "Pre-cancelled navigation reached refresh or navigation.");
                Retained();
            }
            using (var departed = new CancellationTokenSource())
            {
                // Cancellation arrives after the real refresh has returned successfully.
                probe.AfterRefresh = departed.Cancel;
                Require(!await stages.RunAsync("race.cancel-after-refresh", () => coordinator.NavigateColdCompletionAsync(observed, Navigate, pageLifetime: departed.Token))
                    && departed.IsCancellationRequested && navigations == 0 && probe.RefreshCalls == 1,
                    "A completed refresh ignored cancellation before navigation.");
                probe.AfterRefresh = null;
                Retained();
            }
            probe.AfterRefresh = () => probe.ObserveState = state => state with { WorkspaceId = new("cold-other-selection") };
            Require(!await stages.RunAsync("race.selection-during-refresh", () => coordinator.NavigateColdCompletionAsync(observed, Navigate))
                && probe.ObserveState is not null && navigations == 0, "A changed selection navigated after refresh.");
            probe.AfterRefresh = null;
            probe.ObserveState = null;
            Retained();

            using (var caller = new CancellationTokenSource())
            {
                Require(!await stages.RunAsync("race.caller-cancels-before-ack", () => coordinator.NavigateColdCompletionAsync(observed, () =>
                {
                    navigations++;
                    Retained();
                    caller.Cancel();
                    return Task.CompletedTask;
                }, caller.Token)) && navigations == 1,
                    "Standalone caller cancellation was lost during acknowledgement.");
                Retained();
            }
            foreach (bool changeSelection in new[] { true, false })
            {
                using var pageLifetime = new CancellationTokenSource();
                int before = navigations;
                Require(!await stages.RunAsync(changeSelection ? "race.selection-before-ack" : "race.content-before-ack",
                    () => coordinator.NavigateColdCompletionAsync(observed, () =>
                    {
                        navigations++;
                        Retained();
                        probe.ObserveState = state =>
                        {
                            if (changeSelection)
                                return state with { WorkspaceId = new("cold-other-selection") };
                            var workspaces = state.Session.OpenWorkspaces.Select(item =>
                                item == state.ActiveWorkspace
                                    ? item with { ContentRevision = item.ContentRevision + 1 }
                                    : item).ToArray();
                            var changed = state with
                            {
                                OpenWorkspaces = workspaces,
                                Session = state.Session with { OpenWorkspaces = workspaces }
                            };
                            Require(changed.ContentRevision == state.ContentRevision + 1,
                                "SETUP: failed to change the active revision before acknowledgement.");
                            return changed;
                        };
                        pageLifetime.Cancel();
                        return Task.CompletedTask;
                    }, pageLifetime: pageLifetime.Token)) && navigations == before + 1, "Changed selection/content acknowledged cold custody.");
                probe.ObserveState = null;
                Retained();
            }

            await AssertColdReadContextAsync(coordinator, observed, probe, ui, receiptReads, Retained, stages);

            await stages.RunAsync("race.page.PushAsync", () => root.Navigation.PushAsync(page));
            await stages.RunAsync("race.page.initial-OnAppearing.dispatch.join", ui.DrainDispatchedAsyncVoidAsync);
            var staleButton = ColdRecoveryBody(page).Children.OfType<Button>().Single();
            Require(staleButton.IsEnabled, "SETUP: cold Continue is unavailable.");
            var entered = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
            probe.BeforeRefresh = async token =>
            {
                entered.TrySetResult(token);
                await release.Task.WaitAsync(token);
            };
            stages.Mark("race.page.Continue.begin");
            pending = ui.BeginAsyncVoid(() => ((IButtonController)staleButton).SendClicked());
            var refreshToken = await stages.RunAsync("race.page.refresh.enter", () => entered.Task.WaitAsync(timeout));
            Require(refreshToken.CanBeCanceled && !pending.IsCompleted, "SETUP: Continue did not enter cancellable pending refresh.");
            disappearing.Invoke(page, null);
            // Cancellation can finish Continue inline. Join the returning
            // appearance in its own callback group in that case, or attach
            // it to the still-running Continue without losing its completion.
            var reappeared = pending.IsCompleted
                ? ui.BeginAsyncVoid(() => appearing.Invoke(page, null))
                : ui.AttachAsyncVoid(pending, () => appearing.Invoke(page, null));
            await stages.RunAsync("race.page.departed-Continue.join", () => JoinIssuedPageAsync(pending));
            await stages.RunAsync("race.page.returned-OnAppearing.join", () => JoinIssuedPageAsync(reappeared));
            await stages.RunAsync("race.page.returned-OnAppearing.dispatch.join", ui.DrainDispatchedAsyncVoidAsync);
            Require(refreshToken.IsCancellationRequested && !release.Task.IsCompleted
                && root.Navigation.NavigationStack.Count == 2,
                "Page departure did not cancel pending reopen before navigation.");
            Retained();
            probe.BeforeRefresh = null;
            release.TrySetResult();
            int refreshes = probe.RefreshCalls;
            await stages.RunAsync("race.page.stale-Continue.join", () => ClickCompletionControlAsync(ui, staleButton));
            Require(probe.RefreshCalls == refreshes && root.Navigation.NavigationStack.Count == 2,
                "A stale page-generation control reopened or navigated.");
            Retained();

            // Same owner and runner after A -> B -> A cannot revive a confirmed
            // control from the previous selection, even before Changed is delivered.
            var selectionAdvance = typeof(RunnerSessionCoordinator).GetMethod("AdvanceAfterRunRewardSelection",
                BindingFlags.Instance | BindingFlags.NonPublic)!;
            var previousSelectionButton = ColdRecoveryBody(page).Children.OfType<Button>().Single();
            selectionAdvance.Invoke(coordinator, null);
            selectionAdvance.Invoke(coordinator, null);
            await stages.RunAsync("race.page.selection-aba-Continue.join",
                () => ClickCompletionControlAsync(ui, previousSelectionButton));
            Require(probe.RefreshCalls == refreshes && root.Navigation.NavigationStack.Count == 2,
                "A previous selection's Continue reopened or navigated after A -> B -> A.");
            Retained();

            disappearing.Invoke(page, null);
            await stages.RunAsync("race.page.current-OnAppearing.join", () => JoinIssuedPageAsync(ui.BeginAsyncVoid(() => appearing.Invoke(page, null))));
            await stages.RunAsync("race.page.current-OnAppearing.dispatch.join", ui.DrainDispatchedAsyncVoidAsync);
            var currentButton = ColdRecoveryBody(page).Children.OfType<Button>().Single();
            Require(currentButton.IsEnabled, "Current recovery generation did not offer Continue.");
            pending = ui.BeginAsyncVoid(() => ((IButtonController)currentButton).SendClicked());
            var pageToken = ((CancellationTokenSource)lifetimeField.GetValue(page)!).Token;
            await stages.RunAsync("race.page.successful-Continue.navigation-ack.join", () => JoinIssuedPageAsync(pending));
            Require(pageToken.IsCancellationRequested && root.Navigation.NavigationStack.Count == 1
                && runtime.CompletionCustody.Read().Length == 0,
                "Successful PopToRootAsync cancelled the original owner/content-bound acknowledgement.");
        }
        catch { failed = true; throw; }
        finally
        {
            disappearing.Invoke(page, null);
            release.TrySetResult();
            try
            {
                if (pending is not null)
                    await stages.RunAsync("race.page.cleanup-Continue.join", () => JoinIssuedPageAsync(pending));
            }
            catch when (failed) { stages.Mark("race.page.cleanup-fault-preserved-original"); }
            finally { presenterField.SetValue(coordinator, originalPresenter); }
        }
    }

    private static async Task AssertColdReadContextAsync(RunnerSessionCoordinator coordinator,
        ColdCompletionReadback observed, ColdCompletionRefreshProbe probe, IssuedPageUiContext ui,
        Func<int> receiptReads, Action retained, ColdCompletionStages stages)
    {
        var appearing = typeof(CreationCompletionRecoveryPage).GetMethod("OnAppearing",
            BindingFlags.Instance | BindingFlags.NonPublic, binder: null, types: Type.EmptyTypes, modifiers: null)!;
        var disappearing = typeof(CreationCompletionRecoveryPage).GetMethod("OnDisappearing",
            BindingFlags.Instance | BindingFlags.NonPublic, binder: null, types: Type.EmptyTypes, modifiers: null)!;
        var changed = typeof(CreationCompletionRecoveryPage).GetMethod("Changed",
            BindingFlags.Instance | BindingFlags.NonPublic)!;
        var lifetime = typeof(CreationCompletionRecoveryPage).GetField("_operationLifetime",
            BindingFlags.Instance | BindingFlags.NonPublic)!;
        var selectionAdvance = typeof(RunnerSessionCoordinator).GetMethod("AdvanceAfterRunRewardSelection",
            BindingFlags.Instance | BindingFlags.NonPublic)!;
        foreach (string context in new[] { "owner", "workspace", "active-workspace", "selection-aba" })
        foreach (bool notify in new[] { false, true })
        {
            var page = new CreationCompletionRecoveryPage(coordinator);
            int before = receiptReads();
            var pending = ui.BeginAsyncVoid(() => appearing.Invoke(page, null));
            var token = ((CancellationTokenSource)lifetime.GetValue(page)!).Token;
            try
            {
                // Change only the observed read boundary during the page's paint
                // delay. Withhold Changed in half the cases to expose queued UI work.
                probe.ObserveState = state => context switch
                {
                    "owner" => state with { Session = state.Session with { OwnerContext = new OwnerContextStamp(
                        observed.ReadOwner.Owner, observed.ReadOwner.AuthorityInstanceId,
                        observed.ReadOwner.TransitionRevision + 1) } },
                    "workspace" => state with { WorkspaceId = new("cold-other-selection") },
                    "active-workspace" => state with { Session = state.Session with
                        { ActiveWorkspaceId = new("cold-other-selection") } },
                    _ => state
                };
                if (context == "selection-aba")
                {
                    // Exercise the coordinator's real selection epoch while the
                    // observed owner/workspace have already returned to their originals.
                    selectionAdvance.Invoke(coordinator, null);
                    selectionAdvance.Invoke(coordinator, null);
                }
                if (notify) changed.Invoke(page, new object?[] { null, EventArgs.Empty });
                await stages.RunAsync("read-context." + context + (notify ? ".notified" : ".queued"),
                    () => JoinIssuedPageAsync(pending));
                await ui.DrainDispatchedAsyncVoidAsync();
                var button = ColdRecoveryBody(page).Children.OfType<Button>().Single();
                Require(receiptReads() == before && button.IsEnabled
                    && button.Text == CreationCompletionPage.Copy("CheckResult", "Check save status")
                    && (!notify || token.IsCancellationRequested)
                    && !ColdRecoveryBody(page).Children.OfType<ActivityIndicator>().Any(x => x.IsRunning),
                    "A changed cold-read context performed lookup, rendered a receipt or retained busy UI: " + context);
                retained();
            }
            finally
            {
                disappearing.Invoke(page, null);
                try { await JoinIssuedPageAsync(pending); }
                finally { probe.ObserveState = null; }
            }
        }
    }

    private static async Task AssertColdPageGenerationAsync(CreationCompletionRecoveryPage page,
        CompletionServiceProbe probe, IssuedPageUiContext ui, string journalFile, byte[] retainedBytes, ColdCompletionStages stages)
    {
        using var stale = new CompletionReviewPause();
        using var current = new CompletionReviewPause();
        var timeout = TimeSpan.FromSeconds(30);
        int reads = 0;
        probe.BeforeDraftLookup = () =>
        {
            int read = Interlocked.Increment(ref reads);
            Require(read <= 2, "Reappearance started an extra lookup.");
            var pause = read == 1 ? stale : current;
            pause.Entered.TrySetResult(true);
            Require(pause.Release.Wait(timeout), "Controlled cold lookup was not released.");
        };
        var appearing = typeof(CreationCompletionRecoveryPage).GetMethod("OnAppearing",
            BindingFlags.Instance | BindingFlags.NonPublic, binder: null, types: Type.EmptyTypes, modifiers: null)!;
        var disappearing = typeof(CreationCompletionRecoveryPage).GetMethod("OnDisappearing",
            BindingFlags.Instance | BindingFlags.NonPublic, binder: null, types: Type.EmptyTypes, modifiers: null)!;
        var firstAppearance = ui.BeginAsyncVoid(() => appearing.Invoke(page, null));
        try
        {
            await stages.RunAsync("generation.stale-OnAppearing.enter", () => stale.Entered.Task.WaitAsync(timeout));
            var body = ColdRecoveryBody(page);
            Require(!body.Children.OfType<Button>().Single().IsEnabled, "Paused lookup did not disable recovery.");
            disappearing.Invoke(page, null);
            // The first BeginAsyncVoid already tracks the in-flight callback. A
            // nested Begin would reject this intentional overlap of lifecycle callbacks.
            int starts = ui.AsyncVoidStarts;
            appearing.Invoke(page, null);
            Require(ui.AsyncVoidStarts == starts + 1 && Volatile.Read(ref reads) == 1,
                "Reappearance overlapped the active lookup.");
            stale.Release.Set();
            await stages.RunAsync("generation.current-OnAppearing.enter", () => current.Entered.Task.WaitAsync(timeout));
            Require(!body.Children.OfType<Button>().Single().IsEnabled
                && body.Children.OfType<Label>().Single(label => label.AutomationId != "creation-completion-cold-loading-status").Text
                    == CreationCompletionPage.Copy("Unknown", "We haven’t confirmed whether your last changes were saved. Check save status to find out."),
                "Stale completion rendered a receipt before the current generation checked.");
            Require(retainedBytes.SequenceEqual(File.ReadAllBytes(journalFile)),
                "Stale generation changed retained command custody.");
            current.Release.Set();
            await stages.RunAsync("generation.OnAppearing.join", () => JoinIssuedPageAsync(firstAppearance));
            await stages.RunAsync("generation.dispatch.join", ui.DrainDispatchedAsyncVoidAsync);
            Require(Volatile.Read(ref reads) == 2 && body.Children.OfType<Button>().Single().IsEnabled
                && body.Children.OfType<Button>().Single().Text == CreationCompletionPage.Copy("Draft.Continue", "Continue editing saved draft"),
                "Current visible generation did not receive a fresh confirmed render.");
            Require(retainedBytes.SequenceEqual(File.ReadAllBytes(journalFile)),
                "Page checks retired custody before actual navigation.");
        }
        finally
        {
            stale.Release.Set();
            current.Release.Set();
            await stages.RunAsync("generation.cleanup-OnAppearing.join", () => JoinIssuedPageAsync(firstAppearance));
            probe.BeforeDraftLookup = null;
        }
    }

    private static void AssertColdCompletionPrivateFailures(string directory, CompletionCustody original)
    {
        string path = Path.Combine(directory, CreationCompletionCustodyJournal.FileName);
        byte[] valid = File.ReadAllBytes(path);
        string expectedPath = directory + CreationCompletionCustodyJournal.ExpectedSuffix;
        byte[] expected = File.ReadAllBytes(expectedPath);
        void RefusePreserving(Action arrange, Action restore)
        {
            arrange();
            try
            {
                bool refused = false;
                try { new CreationCompletionCustodyJournal(directory).Read(); }
                catch (IOException) { refused = true; }
                catch (System.Text.Json.JsonException) { refused = true; }
                Require(refused, "Unsafe private state was accepted.");
                bool hadDirectory = Directory.Exists(directory);
                var evidence = (hadDirectory ? Directory.EnumerateFiles(directory) : Enumerable.Empty<string>())
                    .Append(expectedPath).Where(File.Exists).ToDictionary(p => p, File.ReadAllBytes);
                Require(!CreationCompletionCustodyJournal.CreateForPrivateDirectory(() => directory).IsAvailable,
                    "Production factory accepted unsafe custody or threw out of startup.");
                Require(Directory.Exists(directory) == hadDirectory
                    && evidence.All(pair => File.Exists(pair.Key) && pair.Value.SequenceEqual(File.ReadAllBytes(pair.Key))),
                    "Faulted production factory changed unsafe evidence.");
            }
            finally { restore(); }
            Require(new CreationCompletionCustodyJournal(directory).Read().Single() == original,
                "Unsafe-state refusal destroyed remaining custody.");
        }
        RefusePreserving(() => File.Move(path, path + ".missing"), () => File.Move(path + ".missing", path));
        RefusePreserving(() => File.Move(expectedPath, expectedPath + ".held"),
            () => File.Move(expectedPath + ".held", expectedPath));
        RefusePreserving(() => File.WriteAllBytes(expectedPath, [0]), () => File.WriteAllBytes(expectedPath, expected));
        RefusePreserving(() => File.SetUnixFileMode(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite
                | UnixFileMode.UserExecute | UnixFileMode.GroupRead),
            () => File.SetUnixFileMode(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute));
        RefusePreserving(() => Directory.Move(directory, directory + ".held"),
            () => Directory.Move(directory + ".held", directory));
        AssertColdCompletionProvisioning(directory);
        RefusePreserving(() => File.WriteAllBytes(path, new byte[CreationCompletionCustodyJournal.MaximumBytes + 1]),
            () => File.WriteAllBytes(path, valid));
        RefusePreserving(() => File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.OtherRead),
            () => File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite));
        string held = path + ".held";
        RefusePreserving(() => { File.Move(path, held); File.CreateSymbolicLink(path, held); },
            () => { File.Delete(path); File.Move(held, path); });
        RefusePreserving(() => File.WriteAllText(path + ".pending", "interrupted"), () => File.Delete(path + ".pending"));
        var failedSync = new CreationCompletionCustodyJournal(directory, _ => throw new IOException("Injected directory sync failure"));
        bool failed = false;
        try { failedSync.Add(original with { Id = Guid.NewGuid(), Workspace = "sync-uncertain" }, 0); }
        catch (IOException) { failed = true; }
        Require(failed && new CreationCompletionCustodyJournal(directory).Read().Length == 2,
            "Post-rename sync failure discarded old or newly uncertain custody.");
        try { failedSync.Read(); throw new InvalidOperationException("Failed sync was silently acknowledged."); }
        catch (IOException) { }
    }

    private static void AssertColdCompletionProvisioning(string directory)
    {
        string freshDirectory = directory + "-first-use";
        var fresh = CreationCompletionCustodyJournal.CreateForPrivateDirectory(() => freshDirectory);
        Require(fresh.IsAvailable && fresh.Read().Length == 0
            && File.Exists(freshDirectory + CreationCompletionCustodyJournal.ExpectedSuffix)
            && File.Exists(Path.Combine(freshDirectory, CreationCompletionCustodyJournal.FileName)),
            "Explicit first use did not durably provision empty custody.");
        Require(CreationCompletionCustodyJournal.CreateForPrivateDirectory(() => freshDirectory).Read().Length == 0,
            "Ordinary fresh graph could not open provisioned empty custody.");

        // This fixture links the actual non-Android Native.CompileCheck build:
        // even its public production entry must return a faulted service, not throw.
        Require(!CreationCompletionCustodyJournal.CreateForCurrentApplication().IsAvailable,
            "Public factory threw or admitted custody without an Android private root.");
        var unavailable = CreationCompletionCustodyJournal.CreateForPrivateDirectory(
            () => throw new IOException("Injected private-path resolution failure"));
        Require(!unavailable.IsAvailable, "Path resolution failure escaped the production boundary.");
        try { unavailable.Read(); throw new InvalidOperationException("Unavailable custody returned empty state."); }
        catch (IOException) { }

        void Interrupted(string candidate, int failOnSync)
        {
            int syncs = 0;
            var failed = CreationCompletionCustodyJournal.CreateForPrivateDirectory(() => candidate, parent =>
            {
                if (++syncs == failOnSync) throw new IOException("Injected provisioning interruption");
                Chummer.Android.Platform.AndroidPrivateFileDurability.SyncDirectory(parent);
            });
            string marker = candidate + CreationCompletionCustodyJournal.ExpectedSuffix;
            string envelope = Path.Combine(candidate, CreationCompletionCustodyJournal.FileName);
            Require(!failed.IsAvailable && File.Exists(marker + ".pending") && !File.Exists(marker),
                "Interrupted provisioning was acknowledged as ready.");
            bool hadDirectory = Directory.Exists(candidate);
            var evidence = new[] { marker + ".pending", envelope }.Where(File.Exists)
                .ToDictionary(path => path, File.ReadAllBytes);
            var restart = CreationCompletionCustodyJournal.CreateForPrivateDirectory(() => candidate);
            Require(!restart.IsAvailable && Directory.Exists(candidate) == hadDirectory && !File.Exists(marker)
                && evidence.All(pair => pair.Value.SequenceEqual(File.ReadAllBytes(pair.Key))),
                "Fresh factory repaired or erased interrupted provisioning.");
        }
        // Both concrete windows: marker only, and envelope present before readiness.
        Interrupted(directory + "-marker-interrupted", 1);
        Interrupted(directory + "-envelope-interrupted", 3);
    }

    private sealed class ColdFinalizationProbe(IOwnerBoundCharacterCreationFinalizationService actual)
        : IOwnerBoundCharacterCreationFinalizationService
    {
        internal bool Unavailable, TamperReceipt;
        internal int ConfirmCalls, LookupCalls;
        internal CharacterCreationFinalizationReceiptLookupRequest? LastLookup;
        public CharacterCreationFinalizationResult<CharacterCreationFinalizationState> Load(OwnerContextStamp owner,
            CharacterCreationFinalizationLoadRequest request) => actual.Load(owner, request);
        public CharacterCreationFinalizationResult<CharacterCreationFinalizationReview> Review(OwnerContextStamp owner,
            CharacterCreationFinalizationReviewRequest request) => actual.Review(owner, request);
        public CharacterCreationFinalizationResult<CharacterCreationFinalizationReceipt> Confirm(OwnerContextStamp owner,
            CharacterCreationFinalizationConfirmRequest request)
        { ConfirmCalls++; return actual.Confirm(owner, request); }
        public CharacterCreationFinalizationResult<CharacterCreationFinalizationReceipt> LookupReceipt(OwnerContextStamp owner,
            CharacterCreationFinalizationReceiptLookupRequest request)
        {
            LookupCalls++;
            LastLookup = request;
            if (Unavailable) throw new IOException("Injected receipt-read outage.");
            var result = actual.LookupReceipt(owner, request);
            if (TamperReceipt && result.Value is { } receipt)
            {
                receipt = receipt with { CommandDigest = new string('a', 64) };
                return result with { Value = receipt with { ReceiptDigest = CharacterCreationFinalizationDigest.ComputeReceiptDigest(receipt) } };
            }
            return result;
        }
    }
}
