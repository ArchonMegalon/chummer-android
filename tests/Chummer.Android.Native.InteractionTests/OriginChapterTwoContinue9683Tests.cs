using System.Globalization;
using System.Reflection;
using Chummer.Android.Native;
using Chummer.Android.Platform;
using Chummer.Contracts.Characters;
using Chummer.Infrastructure.Workspaces;
using Chummer.Presentation.OriginBooks;
using Chummer.Run.Contracts.Community;
using Microsoft.Maui.Controls;

// Use the real Shell route required by BuildPage's current-page guard.
// This overlay has not been compiled/run; it is not device or provider evidence.
internal static partial class AfterRunAuthorityHarness
{
    internal static async Task RunOriginChapterTwoContinue9683Async(string contentRoot)
    {
        var previousCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = new("en-US");
            foreach (bool legacyOpening in new[] { true, false })
            {
                using var ui = new IssuedPageUiContext();
                await ui.RunAsync(async () =>
                {
                    var owners = new ControlledLinkedOwner();
                    var account = DispatchProxy.Create<IAndroidAccountLinkService, OriginIllustrationAcceptanceAccount>();
                    var remote = (OriginIllustrationAcceptanceAccount)account;
                    // Deliberately retain a local selection whose server acknowledgement fails.
                    remote.FailAcceptance = true;
                    await using var runtime = new NativeRewardRuntime(contentRoot, creationBootstrap: true,
                        productionCreationOverview: true, linkedOwners: owners, accountService: account,
                        lifeCompletionDecorator: actual => actual);
                    await runtime.Coordinator.InitializeAsync();
                    await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
                    await runtime.Coordinator.CreateRunnerAsync();
                    await runtime.Presenter.UpdateDialogFieldAsync("newCharacterName", "Chapter two continuation fixture", default);
                    await runtime.Presenter.UpdateDialogFieldAsync("newCharacterBuildMethod", CharacterCreationBuildMethods.LifeModules, default);
                    await runtime.Coordinator.ExecuteDialogActionAsync("create_character");
                    await runtime.Coordinator.SaveAsync();
                    var id = runtime.Coordinator.State.WorkspaceId!.Value;
                    await Task.Run(() => SeedNativeLifeStory(runtime, id, stopAfterDecisions: legacyOpening ? 2 : 3, locale: "en-US"));
                    await runtime.Presenter.LoadAsync(id, default);
                    var before = new FileWorkspaceStore(runtime.StateDirectory).Get(id).Value!;
                    var book = (await runtime.Coordinator.LoadRetainedOriginBookAsync(default, () => true))!;
                    var chapters = book.Chapters.Where(c => legacyOpening || !book.IsOpeningSetup(c)).ToArray();
                    Require(chapters.Length == 2, "SETUP: exactly two retained prose chapters are required.");
                    var first = chapters[0];
                    var second = chapters[1];
                    var firstProse = OriginBookProseDraft.Create(first, book.Locale,
                        OriginChapterSourceIdentity.RequestId(book.AuthoringSource(first)), new string('a', 64),
                        "Synthetic first chapter, explicitly selected before chapter two.");
                    book = (await runtime.Coordinator.StageOriginBookProseDraftAsync(book, firstProse, () => true, default))!;
                    book = (await runtime.Coordinator.ReviewOriginBookProseDraftAsync(book, firstProse, true, true, () => true, default))!;
                    var secondSource = book.AuthoringSource(second);
                    var secondProse = OriginBookProseDraft.Create(second, book.Locale,
                        OriginChapterSourceIdentity.RequestId(secondSource), new string('b', 64),
                        "Synthetic second chapter. The complete selected text must survive Back and Continue.");
                    remote.Seed(secondSource, secondProse);
                    book = (await runtime.Coordinator.StageOriginBookProseDraftAsync(book, secondProse, () => true, default))!;
                    Require(!book.HasReadCurrentStory, "SETUP: displaying chapter two must not acknowledge it.");
                    var retiredUnreadBook = book;
                    string originalReadingDigest = book.Readings!.Digest;
                    Require(remote.Acceptances == 0,
                        "SETUP: local first-chapter selection unexpectedly started remote acknowledgement.");

                    var root = new BuildPage(runtime.Coordinator);
                    ((ScrollView)root.Content!).ScrollToRequested += (_, _) => ((ScrollView)root.Content!).SendScrollFinished();
                    void Lifecycle(Page page, string method) => page.GetType().GetMethod(method,
                        BindingFlags.Instance | BindingFlags.NonPublic, binder: null, types: Type.EmptyTypes, modifiers: null)!.Invoke(page, null);
                    var previousApp = Application.Current;
                    var app = new ReviewRouteApplication();
                    Application.Current = app;
                    var window = (Window)((Microsoft.Maui.IApplication)app).CreateWindow(null!);
                    try
                    {
                        var shell = new Shell();
                        shell.Items.Add(new ShellContent { Content = root });
                        window.Page = shell;
                        await ui.DrainDispatchedAsyncVoidAsync();
                        Require(ReferenceEquals(Shell.Current?.CurrentPage, root),
                            "SETUP: actual Shell must display the chapter-two dashboard.");
                        var navigation = root.Navigation;
                        using var alerts = new IssuedPageAlerts(root, window);
                        await alerts.PreflightAsync();
                        alerts.Messages.Clear(); // The adapter preflight is not a product alert.
                        // Match the existing Shell-backed Creation lifecycle harness:
                        // drain attachment work, then join one fresh real appearance.
                        Leave(root);
                        await Appear(root);
                        await ui.DrainDispatchedAsyncVoidAsync();
                        await Click("creation-life-module-continue");
                        var decision = navigation.NavigationStack.OfType<OriginDossierLifeModuleDecisionPage>().SingleOrDefault();
                        Require(decision is not null, "Continue did not open the current decision: "
                            + RouteState()
                            + "; " + string.Join("; ", alerts.Messages));
                        if (ReferenceEquals(Current(), decision)) await Appear(decision);
                        Require(Current() is RetainedOriginBookPage && !Choices(decision),
                            "Continue must lead to unread chapter two before offering a legal next decision.");
                        Leave(decision);
                        var reader = Current();
                        await Appear(reader);
                        Require(IssuedElements(reader).OfType<Label>().Single(e => e.AutomationId == $"origin-retained-chapter-{second.Sequence}").Text == secondProse.Text,
                            "The existing second chapter was not shown intact.");
                        var notYetRead = new OriginBookReadingStore(runtime.StateDirectory).Load(owners.Capture().Owner.Value, id.Value);
                        Require(notYetRead.Digest == originalReadingDigest && notYetRead.Chapters.Single(c => c.ChapterId == second.ChapterId).Selected is null,
                            "Continue or reader entry manufactured a reading acknowledgement.");
                        await Click($"origin-chapter-read-{second.Sequence}");
                        await Click("origin-book-return-to-runner");
                        Require(ReferenceEquals(Current(), decision), "Reader Return lost the existing decision page.");
                        await Appear(decision);
                        Require(ReferenceEquals(Current(), decision) && Choices(decision),
                            "Chapter two read/Back did not expose the next legal Core decision.");
                        var cold = new OriginBookReadingStore(runtime.StateDirectory).Load(owners.Capture().Owner.Value, id.Value);
                        Require(cold.Chapters.Single(c => c.ChapterId == first.ChapterId).Selected?.DraftDigest == firstProse.DraftDigest
                            && cold.Chapters.Single(c => c.ChapterId == second.ChapterId).Selected?.DraftDigest == secondProse.DraftDigest
                            && cold.Chapters.All(c => c.Pending is null),
                            "The exact two selected editions were not durably preserved.");

                        // Pop the decision and exercise the actual dashboard row a second time.
                        Leave(decision);
                        await navigation.PopAsync(false);
                        await ui.DrainDispatchedAsyncVoidAsync();
                        await Appear(root);
                        await Click("creation-life-module-continue");
                        var reopened = Current();
                        Require(reopened is OriginDossierLifeModuleDecisionPage, "Dashboard Continue after chapter two reopened the wrong page.");
                        await Appear(reopened);
                        Require(ReferenceEquals(Current(), reopened) && Choices(reopened),
                            "Dashboard re-entry reopened the already-read book or lost next choices.");
                        Require(remote.Requests == 0 && remote.ImageRequests == 0 && remote.SceneReads == 0,
                            "Read/Back/Continue dispatched chapter or image work without a new decision/illustration consent.");
                        RequireSameRewardDocument(before, new FileWorkspaceStore(runtime.StateDirectory).Get(id).Value!);
                        Require(alerts.Titles.Count == 0, "The valid continuation unexpectedly displayed an error.");

                        var opened = await runtime.Coordinator.OpenSr5LifeModuleOriginAsync();
                        var checkpoint = opened.StoryCheckpoint!;
                        Require(await runtime.Coordinator.HasReadCurrentLifeModuleStoryAsync(checkpoint, () => true),
                            "Current exact checkpoint did not recognize durable local selections.");
                        var stale = checkpoint with { Projection = checkpoint.Projection with { SeedDigest = "stale-9683" } };
                        Require(!await runtime.Coordinator.HasReadCurrentLifeModuleStoryAsync(stale, () => true),
                            "A changed story seed borrowed reading authority from the current book.");
                        Require(await runtime.Coordinator.ReviewOriginBookProseDraftAsync(retiredUnreadBook, secondProse, true, true, () => true, default) is null,
                            "A retired reading edition accepted an old reader callback.");

                        // A second, real decision-page lifecycle covers the demonstrated silent catch.
                        // The injected failure represents BuildPage's exact seed-mismatch rejection;
                        // readiness still comes from the real coordinator, not a fake true boolean.
                        var recovery = new OriginDossierLifeModuleDecisionPage(opened with { StoryCheckpoint = stale }, "en-US",
                            (_, _) => throw new InvalidOperationException("Recovery may not prepare a decision."),
                            (_, _) => throw new InvalidOperationException("Recovery may not confirm a decision."),
                            readStoryReady: (cp, current) => runtime.Coordinator.HasReadCurrentLifeModuleStoryAsync(cp, current),
                            openStoryProgress: (_, _) => throw new InvalidOperationException("The saved story changed while checking chapter progress."));
                        Leave(reopened);
                        await navigation.PushAsync(recovery, false);
                        using (var recoveryAlerts = new IssuedPageAlerts(recovery, window))
                        {
                            await ui.DrainDispatchedAsyncVoidAsync(); // Join the real appearance already raised by Shell.PushAsync.
                            Require(!Choices(recovery) && recoveryAlerts.Titles.Count == 1
                                && recoveryAlerts.Messages.Single() == AndroidSurfaceStrings.Resolve()["Origin.StoryReadUnavailable"],
                                "A stale source must refuse continuation and explain how to reopen the current saved story.");
                        }
                        Leave(recovery);
                        await navigation.PopAsync(false);
                        await ui.DrainDispatchedAsyncVoidAsync();

                        var retained = (await runtime.Coordinator.LoadRetainedOriginBookAsync(default, () => true))!;
                        var originalOwner = owners.Capture().Owner;
                        owners.Set(ContactsOwnerB);
                        owners.Set(originalOwner);
                        Require(!runtime.Coordinator.IsRetainedOriginBookCurrent(retained)
                            && await runtime.Coordinator.ReviewOriginBookProseDraftAsync(retained, secondProse, true, true, () => true, default) is null,
                            "Owner A/B/A reused old book authority.");
                        Require(remote.Requests == 0 && remote.ImageRequests == 0,
                            "Stale-source or owner refusal dispatched generation.");
                        Require(new OriginBookReadingStore(runtime.StateDirectory).Load(originalOwner.Value, id.Value).Digest == cold.Digest,
                            "Recovery changed an earlier edition or lost the local selected-edition outbox.");
                        Leave(root);
                        await ui.DrainDispatchedAsyncVoidAsync();
                        ui.AssertHealthy();
                        Console.WriteLine("PASS chapter-two Continue: actual dashboard/reader/decision, durable selections with failed acknowledgement, stale seed/edition/owner refusal, no chapter/image dispatch; legacy=" + legacyOpening);

                        Page Current() => Shell.Current?.CurrentPage
                        ?? throw new InvalidOperationException("SETUP: no current Shell page: " + RouteState());
                        string RouteState() => "shell=" + (Shell.Current?.CurrentPage?.GetType().Name ?? "null")
                            + "; dashboardCurrent=" + ReferenceEquals(Shell.Current?.CurrentPage, root)
                            + "; stack=" + string.Join(" -> ", navigation.NavigationStack.Select(p => p?.GetType().Name ?? "<Shell root>"));
                        bool Choices(Page page) => IssuedElements(page).OfType<Button>()
                            .Any(b => b.IsEnabled && b.AutomationId?.StartsWith("origin-life-choice-", StringComparison.Ordinal) == true);
                        void Leave(Page page) => Lifecycle(page, "OnDisappearing");
                        Task Appear(Page page) => page is NativePageBase native && IssuedPageField<int>(native, "_subscribed") != 0
                            ? Task.CompletedTask : ui.BeginAsyncVoid(() => Lifecycle(page, "OnAppearing")).WaitAsync(TimeSpan.FromSeconds(30));
                        async Task Click(string key)
                        {
                            var page = Current();
                            if (ReferenceEquals(page, root))
                            {
                                await ui.DrainDispatchedAsyncVoidAsync(); // Join Shell-triggered appearance before querying controls.
                                Require(ReferenceEquals(Shell.Current?.CurrentPage, root),
                                    "SETUP: Continue requires the visible dashboard: " + RouteState());
                                Console.WriteLine("CHAPTER_TWO_CONTINUE before " + RouteState());
                            }
                            var button = IssuedElements(page).OfType<Button>().Single(e => e.AutomationId == key);
                            Require(button.IsEnabled, "Disabled chapter-two action: " + key);
                            using var actionAlerts = new IssuedPageAlerts(page, window);
                            await ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked()).WaitAsync(TimeSpan.FromSeconds(30));
                            if (ReferenceEquals(page, root))
                                Console.WriteLine("CHAPTER_TWO_CONTINUE after " + RouteState());
                            Require(actionAlerts.Titles.Count == 0, "Chapter-two action failed: " + key + ": " + string.Join("; ", actionAlerts.Messages));
                            if (!ReferenceEquals(page, Current())) Leave(page);
                        }
                    }
                    finally
                    {
                        try
                        {
                            // Retire pending page work even when an assertion fails.
                            Lifecycle(root, "OnDisappearing");
                            app.CloseWindow(window);
                        }
                        finally { Application.Current = previousApp!; }
                    }
                });
            }
        }
        finally { CultureInfo.CurrentUICulture = previousCulture; }
    }
}
