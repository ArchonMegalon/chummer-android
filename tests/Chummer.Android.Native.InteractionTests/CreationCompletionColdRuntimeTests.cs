using System.Reflection;
using Chummer.Android.Native;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;
using Chummer.Infrastructure.Workspaces;
using Microsoft.Maui.Controls;

internal static partial class AfterRunAuthorityHarness
{
    private static VerticalStackLayout ColdRecoveryBody(CreationCompletionRecoveryPage page)
        => page.Content is ScrollView { Content: VerticalStackLayout body }
            ? body : throw new InvalidOperationException("The saved-result page has no scrollable recovery controls.");

    private static async Task RunCreationCompletionColdAsync(string contentRoot, string scenario)
    {
        string[] allowed = ["cold-draft-commit", "cold-career-commit", "cold-draft-unknown", "cold-career-unknown",
            "cold-owner-switch", "cold-corrupt", "cold-capacity", "cold-tampered", "cold-navigation-failure",
            "cold-private-storage", "cold-discard", "cold-career-owner", "cold-career-tampered", "cold-career-navigation-failure",
            "cold-missing", "cold-factory-fault", "cold-page-generation"];
        Require(allowed.Contains(scenario), "Unknown cold completion scenario.");
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            string directory = Directory.CreateTempSubdirectory("chummer-cold-completion-").FullName;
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
                    var before = PrepareActualFinalizationReadyContext(first, stopBeforeAttributes: true);
                    CloneFinalizationRecordFixture(first, ContactsOwnerA, before);
                    firstOwner.Set(ContactsOwnerA);
                    originalOwner = firstOwner.Capture();
                    await HydrateFinalizationOwnerAsync(first, firstOwner, before);
                    workspace = first.Id;
                    var (_, proposal, careerReview) = await PrepareCompletionReviewAsync(first, firstOwner, ui);
                    var draftReview = (await first.Coordinator.ReviewCreationCompletionDraftAsync(proposal)).Value!;
                    Require(draftReview is not null, "SETUP: canonical draft review unavailable.");
                    var files = CompletionFiles(first);
                    if (discard)
                    {
                        Require(first.Coordinator.DiscardCreationCompletion(proposal), "Undispatched discard failed.");
                        Require((await first.Coordinator.ApplyCreationCompletionDraftAsync(draftReview, "discard-cold", true)).Value is null
                            && (await first.Coordinator.ApplyCreationCompletionAsync(careerReview, "discard-cold", true)).Value is null,
                            "Discard left either mode authorized.");
                    }
                    else if (draft)
                    {
                        var result = await first.Coordinator.ApplyCreationCompletionDraftAsync(draftReview, "cold-completion-draft", true);
                        Require(result.Outcome == "outcome-unknown" && result.Value is null, "SETUP: draft outcome was not hidden.");
                    }
                    else
                    {
                        var result = await first.Coordinator.ApplyCreationCompletionAsync(careerReview, "cold-completion-career", true);
                        Require(result.Outcome == "outcome-unknown" && result.Value is null, "SETUP: Career outcome was not hidden.");
                    }
                    var journal = new CreationCompletionCustodyJournal(privateDirectory);
                    var rows = journal.Read();
                    Require(rows.Length == (discard ? 0 : 1), "Mutation identity was not durably retained exactly once.");
                    if (discard || noCommit) AssertCompletionFilesUnchanged(first, files);
                    if (!discard)
                    {
                        original = rows.Single();
                        Require(original.Authority == originalOwner.AuthorityInstanceId && original.Transition == originalOwner.TransitionRevision
                            && original.OwnerStampDigest == CharacterCreationFinalizationDigest.Compute(originalOwner)
                            && original.Workspace == workspace.Value && original.Draft == draft,
                            "Journal lost the original mutation authorization binding.");
                        first.Coordinator.CompleteCreationCompletionNavigation(draft ? draftReview : careerReview);
                        Require(journal.Read().Single() == original, "Unknown custody was retired.");
                    }
                    Require(firstProbe!.DraftApplyCalls + firstProbe.ApplyCalls == (discard ? 0 : 1), "First graph dispatched more than once.");
                }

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
                await using var cold = new NativeRewardRuntime(contentRoot, linkedOwners: freshOwner,
                    retainedStateDirectory: directory, creationCompletion: true, creationFinalization: true,
                    productionCreationOverview: true,
                    finalizationDecorator: actual => freshFinalizer = new(actual),
                    completionServiceDecorator: actual => freshProbe = new(actual, ui));
                if (scenario is "cold-missing" or "cold-factory-fault")
                    Require(!cold.CompletionCustody.IsAvailable, "Production custody factory did not expose a faulted service.");
                cold.Id = workspace;
                var stored = new FileWorkspaceStore(directory).Get(ContactsOwnerA, workspace).Value!;
                await HydrateFinalizationOwnerAsync(cold, freshOwner, stored, expectedCreated: !draft && !noCommit && !discard);
                var unchanged = CompletionFiles(cold);
                Require(!cold.Coordinator.TryGetPendingCreationCompletion(out _, out _, out _),
                    "Fresh coordinator unexpectedly retained issued reviews in memory.");
                var recovered = await cold.Coordinator.RecoverColdCompletionAsync();
                if (discard)
                {
                    Require(recovered is null && !cold.Coordinator.HasColdCompletionCustody(), "Discard became a pending mutation after restart.");
                }
                else if (noCommit)
                {
                    Require(recovered is null && cold.Coordinator.HasColdCompletionCustody(), "Missing receipt was treated as no attempt.");
                    await cold.Coordinator.RecoverColdCompletionAsync();
                    // New proposals cannot bypass same-workspace custody or global capacity/corruption.
                    if (scenario is "cold-capacity" or "cold-corrupt")
                    {
                        freshOwner.Set(Chummer.Contracts.Owners.OwnerScope.LocalSingleUser);
                        var newBefore = PrepareActualFinalizationReadyContext(cold, stopBeforeAttributes: true);
                        CloneFinalizationRecordFixture(cold, ContactsOwnerA, newBefore);
                        freshOwner.Set(ContactsOwnerA);
                        await HydrateFinalizationOwnerAsync(cold, freshOwner, newBefore);
                    }
                    var (_, proposal, careerReview) = await PrepareCompletionReviewAsync(cold, freshOwner, ui);
                    var draftReview = (await cold.Coordinator.ReviewCreationCompletionDraftAsync(proposal)).Value!;
                    var beforeRefusal = CompletionFiles(cold);
                    Require((await cold.Coordinator.ApplyCreationCompletionDraftAsync(draftReview, "cold-retry-draft", true)).Value is null
                        && (await cold.Coordinator.ApplyCreationCompletionAsync(careerReview, "cold-retry-career", true)).Value is null,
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
                        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => typeof(CreationCompletionRecoveryPage)
                            .GetMethod("OnAppearing", BindingFlags.Instance | BindingFlags.NonPublic,
                                binder: null, types: Type.EmptyTypes, modifiers: null)!.Invoke(recovery, null)));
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
                        freshOwner.Set(ContactsOwnerB);
                        Require(await cold.Coordinator.RecoverColdCompletionAsync() is null
                            && !cold.Coordinator.CanDisplayColdCompletion(recovered!) && freshProbe.DraftLookupCalls == reads,
                            "Another account performed lookup or displayed retained receipt.");
                        freshOwner.Set(ContactsOwnerA);
                        Require(!await cold.Coordinator.NavigateColdCompletionAsync(recovered!, () => throw new Exception("Must not navigate")),
                            "ABA rebound captured readback authorization.");
                        Require(retainedBytes!.SequenceEqual(File.ReadAllBytes(journalFile)), "Owner switch retired original custody.");
                    }
                    else if (scenario is "cold-tampered" or "cold-career-tampered")
                    {
                        freshProbe!.TamperDraftLookup = true;
                        freshFinalizer!.TamperReceipt = true;
                        Require(await cold.Coordinator.RecoverColdCompletionAsync() is null,
                            "Altered exact Core readback was accepted despite a valid recomputed receipt digest.");
                        freshProbe.TamperDraftLookup = false;
                        freshFinalizer.TamperReceipt = false;
                        var forged = recovered! with { };
                        Require(!cold.Coordinator.CanDisplayColdCompletion(forged)
                            && !await cold.Coordinator.NavigateColdCompletionAsync(forged, () => throw new Exception("Must not navigate")),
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
                        shell.Items.Add(new ShellContent { Content = root });
                        window.Page = shell;
                        if (scenario is "cold-draft-commit" or "cold-career-commit" or "cold-page-generation")
                        {
                            CreationCompletionRecoveryPage actualPage;
                            if (root is BuildPage dashboard)
                            {
                                await ui.DrainDispatchedAsyncVoidAsync();
                                IssuedPageLifecycle(dashboard, "Refresh");
                                Require(!cold.Coordinator.Account.IsLinked &&
                                    !MinimalVisible(dashboard).Any(x => x.AutomationId == "creation-completion-open"),
                                    "Cold recovery must not offer new suggestions to an unlinked device.");
                                await ClickCompletionControlAsync(ui, CompletionPageControl<Button>(dashboard, "creation-completion-cold-open"));
                                actualPage = (CreationCompletionRecoveryPage)root.Navigation.NavigationStack.Last();
                            }
                            else
                            {
                                actualPage = new CreationCompletionRecoveryPage(cold.Coordinator);
                                await root.Navigation.PushAsync(actualPage);
                            }
                            // PushAsync dispatches the first real appearance. Join it
                            // before arranging the controlled disappear/reappear case.
                            await ui.DrainDispatchedAsyncVoidAsync();
                            typeof(CreationCompletionRecoveryPage).GetMethod("OnDisappearing",
                                BindingFlags.Instance | BindingFlags.NonPublic,
                                binder: null, types: Type.EmptyTypes, modifiers: null)!.Invoke(actualPage, null);
                            if (scenario == "cold-page-generation")
                                await AssertColdPageGenerationAsync(actualPage, freshProbe!, ui, journalFile, retainedBytes!);
                            else
                                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => typeof(CreationCompletionRecoveryPage)
                                    .GetMethod("OnAppearing", BindingFlags.Instance | BindingFlags.NonPublic,
                                        binder: null, types: Type.EmptyTypes, modifiers: null)!.Invoke(actualPage, null)));
                            await ui.DrainDispatchedAsyncVoidAsync();
                            var button = ColdRecoveryBody(actualPage).Children.OfType<Button>().Single();
                            Require(button.IsEnabled, "Actual cold recovery control is unavailable.");
                            await ClickCompletionControlAsync(ui, button);
                            Require(root.Navigation.NavigationStack.Count == 1
                                && new CreationCompletionCustodyJournal(privateDirectory).Read().Length == 0,
                                "Actual recovery page failed receipt-only navigation/acknowledgement.");
                        }
                        else
                        {
                            var recoveryPage = new ContentPage();
                            await root.Navigation.PushAsync(recoveryPage);
                            if (scenario is "cold-navigation-failure" or "cold-career-navigation-failure")
                            {
                                Require(!await cold.Coordinator.NavigateColdCompletionAsync(recovered!,
                                    () => throw new IOException("Injected navigation failure")), "Failed navigation retired custody.");
                                Require(retainedBytes!.SequenceEqual(File.ReadAllBytes(journalFile)), "Failed navigation lost original custody.");
                            }
                            Require(await cold.Coordinator.NavigateColdCompletionAsync(recovered!, () => recoveryPage.Navigation.PopToRootAsync())
                                && root.Navigation.NavigationStack.Count == 1
                                && new CreationCompletionCustodyJournal(privateDirectory).Read().Length == 0,
                                "Successful actual navigation did not acknowledge exact confirmed custody.");
                        }
                        AssertCompletionFilesUnchanged(cold, unchanged);
                    }
                }
                Require(freshProbe!.DraftApplyCalls == 0 && freshProbe.ApplyCalls == 0 && freshFinalizer!.ConfirmCalls == 0,
                    "Cold recovery replayed a paid/character mutation.");
                Require(freshOwner.ActiveLeases == 0, "Recovery leaked an owner lease.");
                Console.WriteLine("PASS actual Core/MAUI save-status recovery: " + scenario);
            }
            finally
            {
                Application.Current = priorApp;
                Directory.Delete(directory, recursive: true);
            }
        });
    }

    private static async Task AssertColdPageGenerationAsync(CreationCompletionRecoveryPage page,
        CompletionServiceProbe probe, IssuedPageUiContext ui, string journalFile, byte[] retainedBytes)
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
            await stale.Entered.Task.WaitAsync(timeout);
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
            await current.Entered.Task.WaitAsync(timeout);
            Require(!body.Children.OfType<Button>().Single().IsEnabled
                && body.Children.OfType<Label>().Single(label => label.AutomationId != "creation-completion-cold-loading-status").Text
                    == CreationCompletionPage.Copy("Unknown", "We haven’t confirmed whether your last changes were saved. Check save status to find out."),
                "Stale completion rendered a receipt before the current generation checked.");
            Require(retainedBytes.SequenceEqual(File.ReadAllBytes(journalFile)),
                "Stale generation changed retained command custody.");
            current.Release.Set();
            await JoinIssuedPageAsync(firstAppearance);
            await ui.DrainDispatchedAsyncVoidAsync();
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
            await JoinIssuedPageAsync(firstAppearance);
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
        internal int ConfirmCalls;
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
