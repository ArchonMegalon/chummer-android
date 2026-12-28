using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using Chummer.Android.Native;
using Chummer.Android.Platform;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Session;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;
using Chummer.Infrastructure.Files;
using Chummer.Infrastructure.Workspaces;
using Chummer.Presentation;
using Chummer.Presentation.Overview;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Storage;

internal static partial class AfterRunAuthorityHarness
{
    private static string ExpectedSavedInjuryLabel(ConditionMonitorTrackState track)
        => track.Track == WorkspaceConditionMonitorTrack.Physical && track.Overflow > 0
            ? $"Physical: {Math.Min(track.Filled, track.TrackMaximum)}/{track.TrackMaximum} · Overflow {Math.Max(0, track.Filled - track.TrackMaximum)}/{track.Overflow}"
            : $"{Sr5PlaytimeDamageWizardPage.TrackLabel(track.Track)}: {track.Filled} filled boxes / {track.EditableMaximum} maximum";

    // Managed MAUI only. Each phase is a separate OS process, with production
    // workspace, outbox and ledger files. No presenter screen/result is supplied.
    public static async Task RunLocalPlayRestartAsync(string contentRoot, string output)
    {
        Require(Directory.Exists(Path.Combine(contentRoot, "data")), "Content root must be Core/Chummer, containing data/.");
        output = Path.GetFullPath(output);
        Require(!Directory.Exists(output), "Use a fresh private output directory for restart evidence.");
        Directory.CreateDirectory(output);
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(output, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        File.WriteAllText(Path.Combine(output, "binaries.json"), JsonSerializer.Serialize(new[]
            { typeof(AfterRunAuthorityHarness).Assembly, typeof(Sr5TableWizardPage).Assembly,
                typeof(Sr5LocalPlayPresenter).Assembly, typeof(FileSessionLedgerStore).Assembly }
            .ToDictionary(a => a.GetName().Name!, a => new { a.Location,
                sha256 = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(a.Location))) })));
        foreach (string phase in new[] { "commit-and-exit", "unavailable", "recover", "cold-read", "cold-render", "cold-owner-change",
            "wounds-save", "wounds-reopen" })
        {
            string phaseOutput = phase.StartsWith("wounds-", StringComparison.Ordinal)
                ? Path.Combine(output, "nonzero-wounds") : output;
            Directory.CreateDirectory(phaseOutput);
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(phaseOutput,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            var start = new ProcessStartInfo(Environment.ProcessPath!)
            { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
            if (Path.GetFileNameWithoutExtension(Environment.ProcessPath) == "dotnet")
                start.ArgumentList.Add(typeof(AfterRunAuthorityHarness).Assembly.Location);
            foreach (string argument in new[] { "--local-play-restart-phase", Path.GetFullPath(contentRoot), phaseOutput, phase })
                start.ArgumentList.Add(argument);
            using var child = Process.Start(start) ?? throw new InvalidOperationException("Restart child could not start.");
            Task<string> stdout = child.StandardOutput.ReadToEndAsync(), stderr = child.StandardError.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(120));
            try { await child.WaitForExitAsync(timeout.Token); }
            catch (OperationCanceledException)
            {
                child.Kill(entireProcessTree: true);
                await child.WaitForExitAsync();
                throw new TimeoutException($"Restart phase {phase} exceeded 120 seconds; owned process tree terminated.");
            }
            finally
            {
                File.WriteAllText(Path.Combine(output, phase + ".log"), await stdout + await stderr);
            }
            Require(child.ExitCode == (phase == "commit-and-exit" ? 73 : 0),
                $"Restart phase {phase} failed ({child.ExitCode}); see {Path.Combine(output, phase + ".log")}.");
            Console.WriteLine($"PASS restart phase {phase}: process={child.Id}, exit={child.ExitCode}");
        }
        Console.WriteLine("LOCAL_PLAY_RESTART_SUMMARY total=7 passed=7 failed=0: unavailable retains custody; original recovery exactly once; cold runner usable; saved injuries follow Play admission and current owner; reviewed nonzero wounds survive cold Play entry and account invalidation. Managed Linux MAUI; no native Android/device evidence.");
        File.WriteAllText(Path.Combine(output, "summary.json"), JsonSerializer.Serialize(new
        { total = 7, passed = 7, failed = 0, processes = 8, nativeDeviceTests = 0, boundary = "managed MAUI with durable local Core storage" }));
    }

    public static async Task RunLocalPlayRestartPhaseAsync(string contentRoot, string output, string phase)
    {
        bool woundsPhase = phase is "wounds-save" or "wounds-reopen";
        string woundsPath = Path.Combine(output, "accepted-wounds.json");
        if (phase == "wounds-save")
            Require(!File.Exists(woundsPath) && !Directory.Exists(Path.Combine(output, "state")),
                "Saving the wound fixture requires a new private state directory.");
        var acceptedWounds = phase == "wounds-reopen"
            ? JsonSerializer.Deserialize<RestartPlayWounds>(File.ReadAllText(woundsPath))! : null;
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            void Progress(string message) => File.AppendAllText(Path.Combine(output, phase + "-progress.log"),
                DateTimeOffset.UtcNow.ToString("O") + " " + message + Environment.NewLine);
            File.WriteAllText(Path.Combine(output, phase + "-binaries.json"), JsonSerializer.Serialize(new[]
                { typeof(AfterRunAuthorityHarness).Assembly, typeof(Sr5TableWizardPage).Assembly,
                    typeof(FileSessionLedgerStore).Assembly }
                .ToDictionary(a => a.GetName().Name!, a => new { a.Location,
                    sha256 = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(a.Location))) })));
            CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
            using var application = new LoadedDroneApplication();
            ProductionApplicationResources.Apply(Application.Current!);
            var preferences = new RestartPlayPreferences(Path.Combine(output, "preferences.json"));
            using var account = new ActualAccountFixture(); // Synthetic local account service; no external provider.
            var client = DispatchProxy.Create<ISessionClient, RestartPlaySessionObserver>();
            var observer = (RestartPlaySessionObserver)client;
            observer.Trace = Progress;
            observer.ReadbackUnavailable = phase == "unavailable";
            await using var runtime = new NativeRewardRuntime(contentRoot, retainedRuleSources: true,
                retainedStateDirectory: Path.Combine(output, "state"), durablePlay: true, beforeRunGear: true, creationFinalization: true,
                accountService: account.Account, linkedOwners: account.Owner, preferenceStore: preferences,
                localPlayClientDecorator: inner => { observer.Inner = inner; return client; });
            Progress("Runtime constructed; initializing normal startup");
            await runtime.Coordinator.InitializeAsync();
            await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(15));
            string manifestPath = Path.Combine(output, "original.json");
            RestartPlayOriginal? original = phase == "commit-and-exit" || woundsPhase ? null
                : JsonSerializer.Deserialize<RestartPlayOriginal>(File.ReadAllText(manifestPath))!;
            if (original is null && acceptedWounds is null)
            {
                // Reuse the canonical synthetic fixture from the existing
                // ConditionReceipt5412 tests. Core creates/finalizes its own
                // trusted runner; no imported authority or Play result is forged.
                Progress("Preparing existing canonical finalization fixture");
                PrepareActualFinalizationReadyContext(runtime, includePerception: woundsPhase);
                await runtime.Shell.InitializeAsync(default);
                await runtime.Presenter.InitializeAsync(default);
                await runtime.Presenter.LoadAsync(runtime.Id, default);
                var ready = runtime.Coordinator.LoadCreationFinalization().Value!;
                var review = await runtime.Coordinator.ReviewCreationFinalizationAsync(ready.Binding, FinalizationFixtureCash(ready));
                Require(review.Value is { CanConfirm: true }, "Canonical fixture finalization review failed.");
                var finalized = await runtime.Coordinator.ConfirmCreationFinalizationAsync(review.Value!, "restart-play-fixture-finalization");
                Require(finalized.Outcome == CharacterCreationFinalizationOutcomes.Applied, "Core did not finalize the synthetic runner.");
                Progress("Activating finalized saved runner");
                await runtime.Coordinator.SwitchWorkspaceAsync(runtime.Coordinator.State.OpenWorkspaces.Single(x => x.Id == runtime.Id));
            }
            // Restart uses ordinary startup restoration of the persisted selection.
            // Never import, activate a different runner, or supply a display state.
            var state = runtime.Coordinator.State;
            Require(state.WorkspaceId is not null && state.DisplayOwnerContext is { IsValid: true }
                && state.Session.ActiveWorkspaceId == state.WorkspaceId && state.Session.OwnerContext == state.DisplayOwnerContext
                && runtime.Shell.State.OwnerContext == state.DisplayOwnerContext && state.Profile?.Created == true
                && state.Rules?.GameEdition == "SR5" && state.ContentRevision == state.SavedRevision
                && !state.IsDirty && !state.IsBusy && state.Error is null, "Normal startup did not restore a clean current SR5 owner/runner.");
            string workspace = state.WorkspaceId!.Value.Value;
            var owner = state.DisplayOwnerContext!.Value;
            var workspaceStore = (FileWorkspaceStore)runtime.Services.GetRequiredService<IWorkspaceStore>();
            bool admittedSources = original is not null || acceptedWounds is not null;
            WorkspaceStoredDocument ReadSaved() => admittedSources
                ? workspaceStore.WithCurrentRuleEnvironment(account.Owner, owner, new(workspace), (document, _) => document)
                : workspaceStore.Get(new(workspace)).Value
                    ?? throw new InvalidOperationException("The synthetic native runner could not be read before Play admission.");
            string Saved() => JsonSerializer.Serialize(ReadSaved());
            string savedXml = ReadSaved().Document.Content;
            var journal = new Sr5LocalPlayJournal(Path.Combine(runtime.StateDirectory, "sr5-local-play-requests"));
            var ledger = runtime.Services.GetRequiredService<FileSessionLedgerStore>();
            SessionPlayStoredOperation[] Operations() => ledger.Inspect(owner.Owner, workspace,
                reader => reader?.ReadOperations().ToArray() ?? []);
            string saved = Saved();
            if (original is not null)
            {
                Require(original.Workspace == workspace && original.Owner == owner.Owner.NormalizedValue,
                    "Restart changed the owner partition or selected runner.");
                Require(original.SavedDocument == saved, "Restart changed the canonical saved runner.");
                Require(original.ProcessId != Environment.ProcessId, "Recovery did not cross an OS process boundary.");
            }

            // Runner is the normal selected-runner tab. Its actual Career rows
            // issue the Play page; the test never constructs or injects that page.
            var root = new BuildPage(runtime.Coordinator);
            Progress("Attaching normal Runner page");
            var navigation = new NavigationPage(root);
            application.Window.Page = navigation;
            var pageAlerts = new List<IssuedPageAlerts>();
            void AttachAlerts(Page page)
            {
                // The Linux controls have no native scroll handler. Acknowledge
                // presentation completion, as the existing issued-page tests do.
                foreach (var scroll in IssuedElements(page).OfType<ScrollView>())
                    scroll.ScrollToRequested += (_, _) => scroll.SendScrollFinished();
                pageAlerts.Add(new IssuedPageAlerts(page, application.Window,
                    page is Sr5TableWizardPage ? args => { Progress("Accepting rendered confirmation: " + args.Title); args.SetResult(true); } : null));
            }
            AttachAlerts(root);
            navigation.Pushed += (_, args) => AttachAlerts(args.Page);
            if (phase is "cold-render" or "cold-owner-change")
                observer.BeforeProjection = async () =>
                {
                    var rendered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    Require(root.Dispatcher.Dispatch(() =>
                    {
                        try
                        {
                            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
                            var current = (Sr5TableWizardPage)navigation.CurrentPage;
                            var currentPanel = (Sr5LocalPlayPanel)typeof(Sr5TableWizardPage)
                                .GetField("_durablePlay", flags)!.GetValue(current)!;
                            currentPanel.Render(); // A normal refresh may arrive before Core projection starts.
                            var injuries = typeof(Sr5TableWizardPage).GetField("_playDamageEntry", flags)!.GetValue(current)!;
                            Require(!currentPanel.CanRefreshSavedDamage && !currentPanel.CanReviewSavedDamage,
                                "Opening Play admitted an auxiliary injury read or correction.");
                            // A canceled prior reader's cleanup also calls Refresh directly.
                            // The page lifetime must fence this path, not only panel rendering.
                            ((Sr5AfterRunInjuriesView)injuries).Refresh();
                            var readToken = (CancellationToken)injuries.GetType().GetField("_readLifetime", flags)!.GetValue(injuries)!;
                            var pageToken = (CancellationToken)typeof(Sr5TableWizardPage)
                                .GetField("_playDamageLifetime", flags)!.GetValue(current)!;
                            Progress("Opening render read check: sameLifetime=" + (readToken == pageToken)
                                + "; pageCanceled=" + pageToken.IsCancellationRequested);
                            Require(readToken != pageToken,
                                "Opening Play started a competing saved-injury Core read.");
                            Progress("Opening render deferred the saved-injury read");
                            rendered.SetResult();
                        }
                        catch (Exception error)
                        {
                            Progress("Opening render check failed: " + error);
                            rendered.SetException(error);
                        }
                    }), "The opening refresh could not reach the UI dispatcher.");
                    await rendered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                };
            // Navigation already issued OnAppearing. Join that actual entry;
            // forcing a second appearance here measures hot reentry instead.
            async Task JoinNavigationAsync(NativePageBase page)
            {
                await ui.DrainDispatchedAsyncVoidAsync();
                var actualAppearance = typeof(NativePageBase).GetField("_appearanceRefreshActive",
                    BindingFlags.Instance | BindingFlags.NonPublic)!;
                var opening = Stopwatch.StartNew();
                while ((int)actualAppearance.GetValue(page)! != 0)
                {
                    Require(opening.Elapsed < TimeSpan.FromSeconds(45), $"{page.GetType().Name} entry did not finish.");
                    await Task.Delay(20);
                    await ui.DrainDispatchedAsyncVoidAsync();
                }
                Require(ReferenceEquals(navigation.CurrentPage, page)
                    && pageAlerts.All(a => a.Messages.Count == 0), $"{page.GetType().Name} entry left its page or reported an alert.");
            }
            async Task Appear(NativePageBase page)
            {
                Progress("Joining attached appearance: " + page.GetType().Name);
                await ui.DrainDispatchedAsyncVoidAsync();
                Require(pageAlerts.All(a => a.Messages.Count == 0), "Attached page reported: "
                    + string.Join(" | ", pageAlerts.SelectMany(a => a.Messages)));
                IssuedPageLifecycle(page, "OnDisappearing");
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                await ui.DrainDispatchedAsyncVoidAsync();
                Require(pageAlerts.All(a => a.Messages.Count == 0), "Normal page reported: "
                    + string.Join(" | ", pageAlerts.SelectMany(a => a.Messages)));
            }
            Button Find(Page page, string id) => IssuedElements(page).OfType<Button>().SingleOrDefault(b => b.AutomationId == id)
                ?? throw new InvalidOperationException("Missing rendered control " + id + ": "
                    + string.Join(" | ", IssuedElements(page).OfType<Label>().Select(l => l.Text)));
            string[] lastActionTitles = [], lastActionMessages = [];
            async Task Click(Page page, Button button)
            {
                Require(button.IsEnabled && button.IsVisible && IssuedElements(page).Contains(button)
                    && ReferenceEquals(page.GetParentWindow(), application.Window)
                    && ReferenceEquals(navigation.CurrentPage, page), "Action must use an enabled control on the current attached page.");
                // Headless navigation can reset platform enablement. Install
                // the alert adapter for every click, including actions expected to stay silent.
                using var actionAlerts = new IssuedPageAlerts(page, application.Window, args =>
                    { Progress("Accepting rendered confirmation: " + args.Title); args.SetResult(true); },
                    informationalDismiss: button.AutomationId == "sr5-quick-perception-why" ? "Close" : null);
                Progress("Clicking " + button.AutomationId);
                try
                {
                    var click = ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked());
                    if (button.AutomationId == "sr5-local-play-open-all-actions")
                    {
                        Require(!click.IsCompleted && !button.IsEnabled
                                && button.Text == Sr5CareerFlowStrings.Text("Preparing runner actions…"),
                            "Play expansion must acknowledge the tap before loading the full set of actions.");
                    }
                    if (button.AutomationId is "sr5-playtime-damage-physical-confirm" or "sr5-playtime-damage-stun-confirm")
                        await click.WaitAsync(TimeSpan.FromSeconds(110));
                    else
                        await JoinIssuedPageAsync(click);
                }
                catch (Exception error)
                {
                    object Field(object target, string name) => target.GetType().GetField(name,
                        BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(target)!;
                    Progress("Click failed: " + error + "; workspaceGate=" + ((SemaphoreSlim)Field(runtime.Coordinator, "_workspaceActivationGate")).CurrentCount
                        + "; readGate=" + ((SemaphoreSlim)Field(account.Owner, "_scheduledReadGate")).CurrentCount
                        + "; credentialGate=" + ((SemaphoreSlim)Field(Field(account.Owner, "_authority"), "_credentialGate")).CurrentCount
                        + "; platformEnabled=" + ((IVisualElementController)page).IsPlatformEnabled);
                    throw;
                }
                await ui.DrainDispatchedAsyncVoidAsync();
                lastActionTitles = actionAlerts.Titles.ToArray();
                lastActionMessages = actionAlerts.Messages.ToArray();
            }
            await Appear(root);
            Progress("Opening Career through rendered row");
            await Click(root, Find(root, "build-sr5-career-wizard"));
            var career = navigation.CurrentPage as Sr5CareerWizardPage ?? throw new InvalidOperationException("Runner did not issue Career.");
            await JoinNavigationAsync(career);
            Progress("Opening action family through rendered row");
            var route = Sr5CareerWizardPhoneCatalog.Actions.Single(a => a.ActionId == Sr5CareerWizardActionIds.Playtime);
            var family = Sr5CareerWizardPhoneCatalog.Families.Single(f => f.FamilyId == route.FamilyId);
            await Click(career, Find(career, family.RouteId));
            var familyPage = (NativePageBase)navigation.CurrentPage;
            await JoinNavigationAsync(familyPage);
            Progress("Opening Play through rendered row");
            await Click(familyPage, Find(familyPage, route.AutomationId));
            var play = navigation.CurrentPage as Sr5TableWizardPage ?? throw new InvalidOperationException("Career did not issue Play.");
            await JoinNavigationAsync(play);
            Progress("Normal Play entry loaded");
            await pageAlerts.Last().PreflightAsync();
            // Preflight verified this informational transport message. Later
            // issued damage pages must still reject any new unexpected alert.
            pageAlerts.Last().Messages.Clear();
            pageAlerts.Last().Titles.Clear();
            const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
            var panel = (Sr5LocalPlayPanel)typeof(Sr5TableWizardPage).GetField("_durablePlay", fields)!.GetValue(play)!;
            Sr5LocalPlayPresenter Presenter() => (Sr5LocalPlayPresenter)typeof(Sr5LocalPlayPanel)
                .GetField("_presenter", fields)!.GetValue(panel)!;
            void SaveEvidence(string name, object value) => File.WriteAllText(Path.Combine(output, phase + "-" + name + ".json"), JsonSerializer.Serialize(value));
            SaveEvidence("entry", new { context = runtime.Coordinator.CaptureLocalPlayContext(1), screen = Presenter()?.Screen });
            async Task WaitForSavedInjuriesAsync()
            {
                await ui.DrainDispatchedAsyncVoidAsync();
                // LoadAsync is an asynchronous read, not an async-void
                // click. Wait for its rendered loading state to retire.
                var deadline = Stopwatch.StartNew();
                while (IssuedElements(play).Any(e => e.AutomationId == "sr5-after-run-injuries-loading"))
                {
                    Require(deadline.Elapsed < TimeSpan.FromSeconds(20), "Saved injury read did not finish.");
                    await Task.Delay(20);
                    await ui.DrainDispatchedAsyncVoidAsync();
                }
            }
            try
            {
                if (woundsPhase)
                {
                    // This route uses the issued Play damage picker, review and
                    // confirmation. Accepted expectations come from its receipts,
                    // never from editing a saved document or supplying a screen.
                    async Task ReadWounds()
                    {
                        await WaitForSavedInjuriesAsync();
                        var retry = IssuedElements(play).OfType<Button>().SingleOrDefault(b =>
                            b.AutomationId == "sr5-after-run-injuries-retry");
                        if (retry is not null)
                        {
                            Require(IssuedElements(play).OfType<Label>().Count(l =>
                                l.Text?.Contains("No healthy state is assumed.") == true) == 2,
                                "An unavailable injury observation substituted healthy zeroes.");
                            await Click(play, retry);
                        }
                    }
                    if (acceptedWounds is null)
                    {
                        // This fresh, unpinned runner has no pending recovery. Both
                        // saved tracks must be usable before expanding full Play.
                        await ReadWounds();
                        Require(Find(play, "sr5-table-playtime-damage-physical").IsEnabled
                            && Find(play, "sr5-table-playtime-damage-stun").IsEnabled,
                            "The initial Play view did not admit saved injury review.");
                        object SavedMonitor()
                        {
                            var injuries = typeof(Sr5TableWizardPage).GetField("_playDamageEntry", fields)!.GetValue(play);
                            return typeof(Sr5AfterRunInjuriesView).GetField("_monitor", fields)!.GetValue(injuries)
                                ?? throw new InvalidOperationException("The saved injury observation is missing.");
                        }
                        object initialMonitor = SavedMonitor();
                        await Click(play, Find(play, "sr5-local-play-open-all-actions"));
                        Require(!IssuedElements(play).OfType<Label>().Any(l => l.AutomationId == "sr5-local-play-expanding"),
                            "Play expansion left a loading status attached to the completed page.");
                        await ReadWounds();
                        Require(!ReferenceEquals(initialMonitor, SavedMonitor()),
                            "Full Play reused the initial injury observation across admission.");
                    }
                    var ordinaryFrame = Presenter()?.Screen.Frame
                        ?? throw new InvalidOperationException("Ordinary Play entry has no current frame.");
                    Require(Presenter().IsCurrent(ordinaryFrame), "Ordinary Play entry returned a stale frame.");
                    var perception = new Sr5QuickActionsSource(ordinaryFrame, null)
                        .Resolve(Sr5QuickActionKind.Perception, new Sr5QuickActionFavorites());
                    Require(perception.Skill is not null,
                        "The callback fixture requires a current source-backed Perception skill.");
                    async Task VerifyWounds(RestartPlayWounds expected)
                    {
                        await ReadWounds();
                        var entry = runtime.Coordinator.CaptureCareerSocialEntry()!;
                        var section = await runtime.Coordinator.LoadBeforeRunConditionMonitorAsync(entry,
                            () => runtime.Coordinator.IsCareerSocialEntryCurrent(entry), default);
                        var monitor = section is null ? null : ConditionMonitorEditorProjector.TryProject(
                            "conditionmonitor", JsonSerializer.SerializeToNode(section));
                        Require(monitor is { CareerEditable: true }, "Core did not supply the saved nonzero tracks.");
                        Require(expected.Receipts.Length == 2 && expected.Receipts.All(r => r.IsExact()
                            && r.FilledAfter > 0 && r.WorkspaceId.Value == workspace && r.AccountOwner == owner.Owner)
                            && expected.Receipts.Select(r => r.Track).Distinct().Count() == 2,
                            "Accepted nonzero evidence lacks two exact original-owner receipts.");
                        foreach (var receipt in expected.Receipts)
                        {
                            var track = monitor!.Tracks.Single(t => t.Track == receipt.Track);
                            string token = Sr5PlaytimeDamageWizardPage.Token(receipt.Track);
                            var label = IssuedElements(play).OfType<Label>().Single(l =>
                                l.AutomationId == "sr5-after-run-injuries-" + token);
                            Require(track.Filled == receipt.FilledAfter && track.EditableMaximum == receipt.EditableMaximum
                                && label.Text == ExpectedSavedInjuryLabel(track),
                                "Cold Play did not display the accepted nonzero " + token + " values: " + label.Text);
                        }
                        SaveEvidence("injuries", new { section, expected.Receipts,
                            displayed = IssuedElements(play).OfType<Label>().Where(l =>
                                l.AutomationId is "sr5-after-run-injuries-physical" or "sr5-after-run-injuries-stun")
                                .Select(l => new { l.AutomationId, l.Text }).ToArray() });
                    }
                    // The Playtime constructor must retain both optional callbacks:
                    // the actual Why action opens its dialog while the saved-damage
                    // renderer still issues its loaded tracks and correction controls.
                    await ReadWounds();
                    if (!IssuedElements(play).OfType<Button>().Any(b =>
                        b.AutomationId == "sr5-quick-perception-why"))
                    {
                        var pin = Find(play, "sr5-quick-perception-pin");
                        Require(pin.IsEnabled && pin.IsVisible && IssuedElements(play).Contains(pin)
                            && ReferenceEquals(play.GetParentWindow(), application.Window)
                            && ReferenceEquals(navigation.CurrentPage, play), "Pin must be actionable on the attached Play page.");
                        ((IButtonController)pin).SendClicked();
                        Require(IssuedElements(play).OfType<Button>().Any(b =>
                            b.AutomationId == "sr5-quick-perception-why" && b.IsVisible && b.IsEnabled),
                            "Pinning Perception must immediately expose its explanation.");
                    }
                    await Click(play, Find(play, "sr5-quick-perception-why"));
                    Require(lastActionTitles.SequenceEqual(new[] { "Why Perception?" })
                        && lastActionMessages.Length == 1
                        && lastActionMessages[0].Contains("Perception", StringComparison.Ordinal),
                        "Ordinary Playtime lost its quick-dice explanation callback.");
                    await ReadWounds();
                    bool physicalReviewEnabled = Find(play, "sr5-table-playtime-damage-physical").IsEnabled;
                    bool stunReviewEnabled = Find(play, "sr5-table-playtime-damage-stun").IsEnabled;
                    bool canStartCorrection = acceptedWounds is null;
                    Require(IssuedElements(play).OfType<Label>().Count(l => l.AutomationId is
                        "sr5-after-run-injuries-physical" or "sr5-after-run-injuries-stun") == 2
                        && physicalReviewEnabled == canStartCorrection && stunReviewEnabled == canStartCorrection,
                        "Playtime must display both tracks and reserve corrections while the original outcome is pending.");
                    SaveEvidence("merged-callbacks", new { explanation = lastActionMessages[0],
                        physicalReview = physicalReviewEnabled, stunReview = stunReviewEnabled });
                    Console.WriteLine("PASS merged Playtime callbacks: actual Why dialog and saved-damage controls coexist.");
                    if (acceptedWounds is null)
                    {
                        Require(Operations().Length == 0 && observer.Requests.Count == 0,
                            "The nonzero fixture already has session effects.");
                        await ReadWounds();
                        long beforeRevision = runtime.Coordinator.State.SavedRevision;
                        var receipts = new List<Sr5PlaytimeDamageReceipt>();
                        foreach (var (track, filled) in new[] {
                            (WorkspaceConditionMonitorTrack.Physical, 3), (WorkspaceConditionMonitorTrack.Stun, 2) })
                        {
                            string token = Sr5PlaytimeDamageWizardPage.Token(track);
                            await Click(play, Find(play, "sr5-table-playtime-damage-" + token));
                            var damage = navigation.CurrentPage as Sr5PlaytimeDamageWizardPage
                                ?? throw new InvalidOperationException("Play did not issue the saved damage wizard.");
                            await JoinNavigationAsync(damage);
                            var picker = IssuedElements(damage).OfType<Picker>().Single(p =>
                                p.AutomationId == "sr5-playtime-damage-" + token + "-filled");
                            string openId = "sr5-playtime-damage-" + token + "-open-review";
                            picker.SelectedIndex = filled;
                            Button detached = Find(damage, openId);
                            typeof(Sr5PlaytimeDamageWizardPage).GetMethod("Refresh", fields)!.Invoke(damage, null);
                            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)detached).SendClicked()));
                            Require(ReferenceEquals(navigation.CurrentPage, damage)
                                && !IssuedElements(damage).Any(e => e.AutomationId == "sr5-playtime-damage-" + token + "-resume"),
                                "A detached editor opened or persisted a damage review.");
                            picker = IssuedElements(damage).OfType<Picker>().Single(p =>
                                p.AutomationId == "sr5-playtime-damage-" + token + "-filled");
                            Require(picker.SelectedIndex == filled, "The active editor lost the chosen box count.");
                            Button openReview = Find(damage, openId);
                            ActivityIndicator preparing = IssuedElements(damage).OfType<ActivityIndicator>().Single(indicator =>
                                indicator.AutomationId == "sr5-playtime-damage-" + token + "-preparing");
                            Label boundary = IssuedElements(damage).OfType<Label>().Single(label =>
                                label.AutomationId == "sr5-playtime-damage-" + token + "-boundary");
                            string preparingText = Sr5CareerFlowStrings.Text("Preparing damage review…");
                            string expectedSummary = Sr5CareerFlowStrings.Format(
                                "{0} · {1} to {2} filled boxes. Awaiting confirmation.",
                                Sr5PlaytimeDamageWizardPage.TrackLabel(track), 0, filled);
                            bool observedPreparing = false;
                            preparing.PropertyChanged += (_, change) =>
                            {
                                if (change.PropertyName == nameof(ActivityIndicator.IsRunning) && preparing.IsRunning)
                                    observedPreparing = preparing.IsVisible && !picker.IsEnabled && !openReview.IsEnabled
                                        && picker.SelectedIndex == filled && openReview.Text == preparingText
                                        && boundary.Text == expectedSummary
                                        && SemanticProperties.GetDescription(preparing) == expectedSummary;
                            };
                            await Click(damage, openReview);
                            Require(observedPreparing && !preparing.IsRunning && !preparing.IsVisible
                                && SemanticProperties.GetDescription(preparing) == preparingText,
                                "The damage editor must announce review preparation and freeze the selected boxes.");
                            var review = navigation.CurrentPage as Sr5PlaytimeDamageReviewPage
                                ?? throw new InvalidOperationException("The damage picker did not issue review.");
                            await JoinNavigationAsync(review);
                            string prefix = "sr5-playtime-damage-" + token;
                            Button confirm = Find(review, prefix + "-confirm");
                            Button cancel = Find(review, prefix + "-cancel");
                            bool observedSaving = false;
                            ActivityIndicator? saving = null;
                            confirm.Clicked += (_, _) =>
                            {
                                saving = IssuedElements(review).OfType<ActivityIndicator>()
                                    .SingleOrDefault(control => control.AutomationId == prefix + "-saving");
                                observedSaving = saving is { IsRunning: true, IsVisible: true }
                                                 && !confirm.IsEnabled && !cancel.IsEnabled
                                                 && confirm.Text == PhoneStrings.Get("SavingRunnerSync", "Saving runner…");
                            };
                            bool previousDetails = NativeTheme.TechnicalDetailsEnabled;
                            try
                            {
                                NativeTheme.TechnicalDetailsEnabled = false;
                                await Click(review, confirm);
                                Require(lastActionTitles.Length == 0 && lastActionMessages.Length == 0,
                                    "A saved change should not require OK before Done.");
                                Require(ReferenceEquals(navigation.CurrentPage, damage),
                                    "Damage confirmation did not return to its wizard.");
                                await JoinNavigationAsync(damage);
                                Button done = Find(damage, prefix + "-receipt-acknowledge");
                                Require(done.IsVisible && done.IsEnabled && done.Text == Sr5CareerFlowStrings.Text("Done")
                                    && !IssuedElements(damage).Any(e => e.AutomationId == prefix + "-receipt-digest"),
                                    "The player must see one Done action without a technical receipt.");
                            }
                            finally
                            {
                                NativeTheme.TechnicalDetailsEnabled = previousDetails;
                            }
                            Require(observedSaving && saving is { IsRunning: false, IsVisible: false },
                                "The damage review must show saving until confirmation completes.");
                            var applied = (Sr5PlaytimeDamageJournal)typeof(Sr5PlaytimeDamageReviewPage)
                                .GetField("_journal", fields)!.GetValue(review)!;
                            Require(applied is { Phase: Sr5PlaytimeDamageTransactionPhase.Applied, Receipt: { } }
                                && applied.IsExact() && applied.Receipt.IsExact() && applied.Receipt.FilledBefore == 0
                                && applied.Receipt.FilledAfter == filled && applied.Receipt.Track == track
                                && applied.Receipt.AppliedWorkspaceRevision == beforeRevision + receipts.Count + 1,
                                $"Damage receipt mismatch: track={track}, phase={applied.Phase}, "
                                + $"journalExact={applied.IsExact()}, receiptExact={applied.Receipt?.IsExact()}, "
                                + $"before={applied.Receipt?.FilledBefore == 0}, after={applied.Receipt?.FilledAfter == filled}, "
                                + $"trackMatches={applied.Receipt?.Track == track}, "
                                + $"revisionMatches={applied.Receipt?.AppliedWorkspaceRevision == beforeRevision + receipts.Count + 1}, "
                                + $"busy={runtime.Coordinator.State.IsBusy}, conflict={runtime.Coordinator.State.ConflictState is not null}, "
                                + $"display={runtime.Coordinator.State.DisplayOwnerContext is not null}, "
                                + $"monitor={runtime.Coordinator.State.ActiveConditionMonitor is not null}.");
                            receipts.Add(applied.Receipt!);
                            SaveEvidence(token + "-accepted", applied);
                            string savedChange = Sr5PlaytimeDamageWizardPage.SavedChange(applied.Receipt!);
                            Require(IssuedElements(damage).OfType<Label>().Count(label =>
                                label.IsVisible && label.Text == savedChange) == 1,
                                "The player must see the exact saved change once on the returning page.");
                            SaveEvidence(token + "-confirmation", new { savedChange, titles = lastActionTitles, messages = lastActionMessages });
                            Require(ReferenceEquals(navigation.CurrentPage, damage), "Damage confirmation did not return to its wizard.");
                            await navigation.PopAsync();
                            Require(ReferenceEquals(navigation.CurrentPage, play), "Damage review did not return to the same Play page.");
                            // Pop already issued Play's appearance. A second forced
                            // departure and entry would run a redundant projection.
                            await JoinNavigationAsync(play);
                            await ReadWounds();
                        }
                        // Initial Edge entry has not yet retained the full Play
                        // source environment. Admit the saved nonzero revision
                        // through the normal action before recording that state.
                        var open = IssuedElements(play).OfType<Button>().SingleOrDefault(b =>
                            b.AutomationId == "sr5-local-play-open-all-actions");
                        if (open is not null) await Click(play, open);
                        Require(Presenter().Screen.Frame is { } savedFrame && Presenter().IsCurrent(savedFrame),
                            "Saved nonzero Play did not issue a current frame.");
                        await ReadWounds();
                        admittedSources = true;
                        acceptedWounds = new(workspace, owner.Owner.NormalizedValue,
                            await account.Owner.RunReadAsync(owner, Saved, default), receipts.ToArray(), Environment.ProcessId);
                        Require(runtime.Coordinator.State is { IsDirty: false } current
                            && current.ContentRevision == beforeRevision + 2 && current.SavedRevision == current.ContentRevision,
                            "Two confirmations did not produce exactly two saved revisions.");
                        await VerifyWounds(acceptedWounds);
                        File.WriteAllText(woundsPath, JsonSerializer.Serialize(acceptedWounds));
                        // End this process while the review is still open. Popping back through
                        // the damage picker would run its legitimate appearance-time reconciliation.
                        await Click(play, Find(play, "sr5-table-playtime-damage-physical"));
                        var pickerPage = (Sr5PlaytimeDamageWizardPage)navigation.CurrentPage;
                        await ui.DrainDispatchedAsyncVoidAsync();
                        var damageBody = (VerticalStackLayout)((ScrollView)pickerPage.Content!).Content!;
                        var receiptCards = new HashSet<Element>(ReferenceEqualityComparer.Instance);
                        void CountReceipt(object? sender, ElementEventArgs args)
                        {
                            if (args.Element is { AutomationId: "sr5-playtime-damage-physical-receipt" } card)
                                receiptCards.Add(card);
                        }
                        damageBody.ChildAdded += CountReceipt;
                        try { await Appear(pickerPage); }
                        finally { damageBody.ChildAdded -= CountReceipt; }
                        Require(receiptCards.Count == 1, $"Expected one saved damage receipt per appearance, got {receiptCards.Count}.");
                        await Click(pickerPage, Find(pickerPage, "sr5-playtime-damage-physical-receipt-acknowledge"));
                        var fillPicker = IssuedElements(pickerPage).OfType<Picker>()
                            .Single(p => p.AutomationId == "sr5-playtime-damage-physical-filled");
                        int savedPhysical = acceptedWounds.Receipts.Single(r => r.Track == WorkspaceConditionMonitorTrack.Physical).FilledAfter;
                        Require(fillPicker.SelectedIndex == savedPhysical, "Acknowledging the receipt lost the saved damage value.");
                        fillPicker.SelectedIndex = savedPhysical + 1;
                        await Click(pickerPage, Find(pickerPage, "sr5-playtime-damage-physical-open-review"));
                        var pendingReview = (Sr5PlaytimeDamageReviewPage)navigation.CurrentPage;
                        var reviewed = (Sr5PlaytimeDamageJournal)typeof(Sr5PlaytimeDamageReviewPage)
                            .GetField("_journal", fields)!.GetValue(pendingReview)!;
                        var damageStore = Sr5PlaytimeDamageJournalStore.CreateDefault(owner.Owner,
                            WorkspaceConditionMonitorTrack.Physical, reviewed.Quote.Original.WorkspaceId);
                        Require(damageStore.TryBeginApplying(reviewed, out var intent, out var pendingBlocker),
                            "Could not stage an interrupted damage confirmation: " + pendingBlocker);
                        SaveEvidence("pending-intent", intent);
                    }
                    else
                    {
                        Require(acceptedWounds.ProcessId != Environment.ProcessId
                            && acceptedWounds.Workspace == workspace && acceptedWounds.Owner == owner.Owner.NormalizedValue
                            && saved == acceptedWounds.SavedDocument,
                            "Cold startup did not restore the same accepted nonzero runner in a fresh process.");
                        await VerifyWounds(acceptedWounds);
                        // Opening full actions is still read-only and supplies a
                        // real frame whose invalidation can be checked below.
                        var open = IssuedElements(play).OfType<Button>().SingleOrDefault(b =>
                            b.AutomationId == "sr5-local-play-open-all-actions");
                        if (open is not null) await Click(play, open);
                        var admittedPresenter = Presenter();
                        var frame = admittedPresenter.Screen.Frame
                            ?? throw new InvalidOperationException("Cold Play has no current frame.");
                        Require(admittedPresenter.IsCurrent(frame), "Cold Play frame is stale.");
                        Require(await account.Owner.RunReadAsync(owner, Saved, default) == acceptedWounds.SavedDocument,
                            "Nonzero reopen changed the canonical saved runner.");
                        var intent = JsonSerializer.Deserialize<Sr5PlaytimeDamageJournal>(
                            File.ReadAllText(Path.Combine(output, "wounds-save-pending-intent.json")))!;
                        var damageStore = Sr5PlaytimeDamageJournalStore.CreateDefault(owner.Owner,
                            WorkspaceConditionMonitorTrack.Physical, intent.Quote.Original.WorkspaceId);
                        Require(damageStore.TryRead(out var pending, out _) && pending is not null
                            && pending == intent && pending.Phase == Sr5PlaytimeDamageTransactionPhase.Applying,
                            "Fresh Play did not retain the interrupted damage confirmation.");
                        Require(!Find(play, "sr5-table-playtime-damage-physical").IsEnabled,
                            "A second correction was enabled while the original outcome was pending.");
                        const string recoveryId = "sr5-after-run-injuries-recover-damage";
                        // Simulate only an unavailable view observation. Do not edit the
                        // saved runner, the real pending journal or the operation owner.
                        var injuryView = (Sr5AfterRunInjuriesView)typeof(Sr5TableWizardPage)
                            .GetField("_playDamageEntry", fields)!.GetValue(play)!;
                        var monitorField = typeof(Sr5AfterRunInjuriesView).GetField("_monitor", fields)!;
                        var observedMonitor = monitorField.GetValue(injuryView)
                            ?? throw new InvalidOperationException("Missing the original saved injury observation.");
                        try
                        {
                            monitorField.SetValue(injuryView, null);
                            await Click(play, Find(play, recoveryId));
                            Require(ReferenceEquals(navigation.CurrentPage, play)
                                && IssuedElements(play).OfType<Label>().Any(l =>
                                    l.AutomationId == "sr5-after-run-injuries-notice"
                                    && l.Text == Sr5CareerFlowStrings.Text("The saved damage track is unavailable. Reopen this runner in Playtime to check its pending result. No action was sent."))
                                && Find(play, recoveryId).IsEnabled
                                && damageStore.TryRead(out var unchanged, out _) && unchanged == intent,
                                "An unavailable damage track silently ignored recovery or changed the pending operation.");
                        }
                        finally
                        {
                            monitorField.SetValue(injuryView, observedMonitor);
                            injuryView.Refresh();
                        }

                        // Hold the real journal read gate while the issued action
                        // starts. The UI must dispatch before that gate is released.
                        var damageGate = typeof(Sr5PlaytimeDamageJournalStore).GetField("Gate",
                            BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
                        var gateHeld = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                        using var releaseJournal = new ManualResetEventSlim();
                        var heldJournal = Task.Run(() =>
                        {
                            lock (damageGate)
                            {
                                gateHeld.SetResult();
                                return releaseJournal.Wait(TimeSpan.FromSeconds(10));
                            }
                        });
                        Task recoveryClick;
                        try
                        {
                            await gateHeld.Task.WaitAsync(TimeSpan.FromSeconds(5));
                            int uiThread = Environment.CurrentManagedThreadId;
                            var recoveryButton = Find(play, recoveryId);
                            recoveryClick = Click(play, recoveryButton);
                            var heartbeat = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
                            Require(play.Dispatcher.Dispatch(() => heartbeat.SetResult(Environment.CurrentManagedThreadId)),
                                "The pending damage UI heartbeat could not be dispatched.");
                            Require(await heartbeat.Task.WaitAsync(TimeSpan.FromSeconds(5)) == uiThread
                                && !heldJournal.IsCompleted && !recoveryClick.IsCompleted,
                                "Pending damage journal inspection blocked the UI or bypassed the held journal gate.");
                            Require(ReferenceEquals(recoveryButton, Find(play, recoveryId))
                                && !recoveryButton.IsEnabled
                                && recoveryButton.Text == Sr5CareerFlowStrings.Text("Checking the saved result…"),
                                "Pending damage recovery did not show progress and prevent a second tap.");
                            injuryView.Refresh();
                            var repainted = Find(play, recoveryId);
                            Require(!ReferenceEquals(recoveryButton, repainted) && !repainted.IsEnabled
                                && repainted.Text == Sr5CareerFlowStrings.Text("Checking the saved result…")
                                && !heldJournal.IsCompleted && !recoveryClick.IsCompleted,
                                "A repaint exposed an idle recovery button during the pending lookup.");
                            injuryView.Refresh();
                            var repeated = Find(play, recoveryId);
                            Require(!repeated.IsEnabled && repeated.Text == repainted.Text
                                && !Find(play, "sr5-table-playtime-damage-physical").IsEnabled
                                && !Find(play, "sr5-table-playtime-damage-stun").IsEnabled
                                && !IssuedElements(play).OfType<Label>().Any(l =>
                                    l.AutomationId is "sr5-after-run-injuries-notice" or "sr5-after-run-injuries-blocked")
                                && !heldJournal.IsCompleted && !recoveryClick.IsCompleted,
                                "A repeated refresh treated the active journal read as an error or allowed a correction.");
                        }
                        finally
                        {
                            releaseJournal.Set();
                            Require(await heldJournal,
                                "Pending damage recovery did not yield the UI before the journal wait expired.");
                        }
                        await recoveryClick;
                        var recoveryPage = navigation.CurrentPage as Sr5PlaytimeDamageWizardPage
                            ?? throw new InvalidOperationException("The pending action did not open its damage track.");
                        await JoinNavigationAsync(recoveryPage);
                        Require(damageStore.TryRead(out var returned, out _) && returned is not null
                            && returned.Phase == Sr5PlaytimeDamageTransactionPhase.Reviewed
                            && returned.Quote == intent.Quote && returned.IdempotencyKey == intent.IdempotencyKey
                            && await account.Owner.RunReadAsync(owner, Saved, default) == acceptedWounds.SavedDocument,
                            "Checking the pending result must return the original unchanged quote for explicit review.");
                        await navigation.PopAsync();
                        await JoinNavigationAsync(play);
                        SaveEvidence("pending-damage", new { returnedToReview = true, savedDocumentUnchanged = true });

                        await account.LinkAsync("nonzero-reopen-owner-b", "nonzero-reopen-grant-b");
                        await ui.DrainDispatchedAsyncVoidAsync();
                        Require(!IssuedElements(play).Any(e => e.AutomationId == "sr5-table-playtime-injuries")
                            && account.Owner.Capture() != owner && !admittedPresenter.IsCurrent(frame),
                            "Account change retained the previous nonzero injuries or Play frame.");
                        bool leased = account.Owner.TryAcquire(owner, out var staleLease);
                        staleLease?.Dispose();
                        bool rejected = false;
                        try { await observer.Inner.GetLocalCharacterProjectionAsync(owner, workspace, default); }
                        catch (InvalidOperationException) { rejected = true; }
                        await admittedPresenter.LoadAsync(default);
                        Require(!leased && rejected && admittedPresenter.Screen.Frame is null,
                            "The old wound owner retained projection or lease authority.");
                        SaveEvidence("owner-change", new { rejected, staleLeaseRejected = !leased, frameRejected = true });
                    }
                    Require(observer.Requests.Count == 0 && Operations().Length == 0,
                        "Saving or reopening wounds duplicated a session mutation.");
                    SaveEvidence("result", new { phase, processId = Environment.ProcessId, workspace,
                        owner = owner.Owner.NormalizedValue, applies = observer.Requests.Count, passed = true });
                    Console.WriteLine("PASS " + phase + ": issued Play controls, accepted nonzero saved tracks, no session mutation.");
                    return;
                }
                if (original is null)
                {
                    Require(Operations().Length == 0, "Fixture already has Play effects.");
                    // Enter full durable Play using the ordinary rendered action.
                    // Recovery must bypass this Initial Edge entry on restart.
                    await Click(play, Find(play, "sr5-local-play-open-all-actions"));
                    Require(Presenter().Screen.Frame is { } current && Presenter().IsCurrent(current),
                        "Opening all Play actions did not issue a current frame: " + Presenter().Screen.Message);
                    // First Play admission retains its source authority. Baseline
                    // that storage before the action, while independently checking
                    // that admission itself preserved the canonical character XML.
                    // Opening Play also refreshes the saved injury panel. Join that read
                    // before this independent synchronous probe requests the same owner lease.
                    await runtime.Coordinator.WaitForConditionMonitorReadsAsync(default)
                        .WaitAsync(TimeSpan.FromSeconds(110));
                    admittedSources = true;
                    Require(ReadSaved().Document.Content == savedXml,
                        "Opening Play changed the canonical character XML.");
                    saved = Saved();
                    var spend = Find(play, "sr5-local-play-edge-spend");
                    observer.AfterCommit = result =>
                    {
                        var pending = journal.ReadPending(owner.Owner.NormalizedValue, workspace);
                        Require(pending is not null && observer.Requests.Count == 1 && result.Payload is not null,
                            "Crash boundary lacks the real persisted request and Core acknowledgement.");
                        var operation = Operations().Single();
                        Require(operation.Intent.Events.Single().EventType == SessionEventTypes.ResourceSpend
                            && operation.Intent.Events.Single().Payload["trackerId"].StringValue == "edge"
                            && operation.Result!.Snapshot!.Trackers.Single(t => t.Definition.TrackerId == "edge") is { } edge
                            && edge.CurrentValue == edge.Definition.MaximumValue - 1,
                            "Rendered action did not spend exactly one Edge.");
                        Require(operation.Intent.OperationId == observer.Requests.Single().OperationId
                            && operation.Result?.Snapshot is not null && operation.Result.Failure is null,
                            "Core did not durably commit the original operation before exit.");
                        var evidence = new RestartPlayOriginal(workspace, owner.Owner.NormalizedValue, saved,
                            pending!.RequestJson, operation, Environment.ProcessId);
                        File.WriteAllText(manifestPath, JsonSerializer.Serialize(evidence));
                        Require(Saved() == saved, "Session action changed canonical runner bytes.");
                        Console.WriteLine("CRASH after real Core commit, before the actual page receives acknowledgement: " + operation.Intent.OperationId);
                        Console.Out.Flush();
                        Environment.Exit(73); // No coordinator/presenter disposal or manufactured recovery notice.
                    };
                    await Click(play, spend);
                    throw new InvalidOperationException("The rendered Edge action never reached the durable crash boundary: " + Presenter()?.Screen.Message);
                }

                Require(!IssuedElements(play).Any(e => e.AutomationId == "sr5-local-play-initial-edge-spend"),
                    "Restart hid the original request behind Initial Edge.");
                if (phase is not ("cold-read" or "cold-render" or "cold-owner-change"))
                {
                    var pending = journal.ReadPending(owner.Owner.NormalizedValue, workspace);
                    Require(pending?.RequestJson == original.RequestJson && Presenter().Screen.Pending?.RequestJson == original.RequestJson,
                        "Normal entry did not retain the exact original request.");
                    int reads = observer.Recoveries.Count;
                    var recover = Find(play, "sr5-local-play-recover");
                    await Click(play, recover);
                    Require(observer.Recoveries.Count > reads && observer.Recoveries.Skip(reads).All(r =>
                        r.Owner == owner && r.Workspace == workspace && r.Operation == original.Operation.Intent.OperationId),
                        "Rendered recovery did not reread the same operation under the current owner/runner.");
                    Require(observer.Requests.Count == 0, "Recovery resubmitted a mutation.");
                    if (phase == "unavailable")
                    {
                        Require(journal.ReadPending(owner.Owner.NormalizedValue, workspace)?.RequestJson == original.RequestJson
                            && Presenter().Screen.Pending is not null && Presenter().Screen.Frame is null,
                            "Unavailable readback cleared custody or authorized new effects.");
                        Require(Find(play, "sr5-local-play-recover").IsEnabled, "Pending recovery cannot be checked again.");
                        var savedChanges = Find(play, "sr5-local-play-save-condition");
                        Require(savedChanges.IsVisible && savedChanges.IsEnabled,
                            "Pending Play blocked the saved-change recovery entry.");
                        string[] recoveryCheckLabels = ["Check reservation", "Check rest start", "Check roll result",
                            "Check recovery completion", "Check cancellation", "Check recovery result"];
                        foreach (string language in new[] { "en-US", "de-DE", "es-ES" })
                        {
                            var culture = CultureInfo.GetCultureInfo(language);
                            string guidance = Sr5CareerFlowStrings.Text(RunnerSessionCoordinator.NaturalRecoveryPendingPlayBlock, culture);
                            Require(guidance.Contains(Sr5CareerFlowStrings.Text(savedChanges.Text!, culture), StringComparison.Ordinal)
                                && !recoveryCheckLabels.Any(label => guidance.Contains(
                                    Sr5CareerFlowStrings.Text(label, culture), StringComparison.OrdinalIgnoreCase)),
                                "Natural-recovery Play guidance must name the recovery entry without guessing a check label (" + language + ").");
                        }
                    }
                    else
                    {
                        Require(journal.ReadPending(owner.Owner.NormalizedValue, workspace) is null && Presenter().Screen.Pending is null,
                            "Successful original readback did not clear the pending request.");
                        Require(observer.Results.Last().Payload is { } result
                            && result.OperationId == original.Operation.Intent.OperationId
                            && JsonSerializer.Serialize(result) == JsonSerializer.Serialize(original.Operation.Result),
                            "Recovery did not return the original persisted result.");
                        // Readback can publish the original before the independent injury
                        // panel finishes. Observe its visible result without replaying recovery.
                        await WaitForSavedInjuriesAsync();
                        var savedInjuries = typeof(Sr5TableWizardPage).GetField("_playDamageEntry", fields)!.GetValue(play)!;
                        Require(savedInjuries.GetType().GetField("_monitor", fields)!.GetValue(savedInjuries) is not null
                            || IssuedElements(play).OfType<Button>().Any(b => b.AutomationId == "sr5-after-run-injuries-retry"
                                && b.IsVisible && b.IsEnabled),
                            "Recovery left saved injuries unavailable without a read retry.");
                        await Click(play, Find(play, "sr5-local-play-reload"));
                        Require(Presenter().Screen.Frame is { } frame && Presenter().IsCurrent(frame), "Recovered runner has no usable current frame.");
                        Require(IssuedElements(play).Count(e => e.AutomationId == "sr5-local-play-overview-edge") == 1
                            && !IssuedElements(play).Any(e => e.AutomationId is "sr5-local-play-note" or "sr5-local-play-accepted-edge"),
                            "A recovered runner must show only the current Edge in compact Play.");
                        // This only switches the displayed controls. It has a
                        // synchronous handler, unlike the recovery and save commands.
                        var expand = Find(play, "sr5-local-play-all-actions");
                        Require(expand.IsEnabled && expand.IsVisible && ReferenceEquals(navigation.CurrentPage, play)
                            && ReferenceEquals(play.GetParentWindow(), application.Window),
                            "Recovered Play did not offer the full action list.");
                        ((IButtonController)expand).SendClicked();
                        await ui.DrainDispatchedAsyncVoidAsync();
                        Require(observer.Requests.Count == 0, "Opening the full action list dispatched a mutation.");
                        var entry = IssuedElements(play).OfType<Entry>().Single(e => e.AutomationId == "sr5-local-play-note");
                        entry.Text = "Usable after original restart recovery";
                        bool? injuryReadDrained = null;
                        observer.BeforeApply = () =>
                            injuryReadDrained = runtime.Coordinator.WaitForConditionMonitorReadsAsync(default).IsCompleted;
                        await Click(play, Find(play, "sr5-local-play-note-save"));
                        Require(injuryReadDrained == true, "The follow-up write raced a saved injury read.");
                        Require(Presenter().Screen.Pending is null && journal.ReadPending(owner.Owner.NormalizedValue, workspace) is null,
                            "The follow-up note did not receive a verified result.");
                        Require(observer.Requests.Count == 1 && observer.Requests[0].OperationId != original.Operation.Intent.OperationId
                            && observer.Requests[0].Events.Single().EventType == SessionEventTypes.NoteAppend,
                            "Follow-up rendered action failed or reused the original identity.");
                    }
                }
                else
                {
                    Require(journal.ReadPending(owner.Owner.NormalizedValue, workspace) is null && Presenter().Screen.Pending is null,
                        "Completed recovery returned to pending after another process restart.");
                    Require(Presenter().Screen.Frame is { } frame && Presenter().IsCurrent(frame)
                        && frame.Snapshot.Play!.History.Count(e => e.EventType == SessionEventTypes.NoteAppend
                            && e.Payload.TryGetValue("text", out var text) && text.StringValue == "Usable after original restart recovery") == 1,
                        "Cold normal entry did not retain the one subsequent action.");
                    Require(observer.Requests.Count == 0, "Cold entry repeated a mutation.");
                }
                var operations = Operations();
                Require(operations.Count(o => o.Intent.OperationId == original.Operation.Intent.OperationId) == 1
                    && JsonSerializer.Serialize(operations.Single(o => o.Intent.OperationId == original.Operation.Intent.OperationId))
                        == JsonSerializer.Serialize(original.Operation), "Original operation/result changed or duplicated.");
                Require(operations.Length == (phase == "unavailable" ? 1 : 2), "Unexpected effects in the durable ledger.");
                Require(operations.SelectMany(o => o.Intent.Events).Count(e => e.EventType == SessionEventTypes.ResourceSpend) == 1
                    && operations.Last().Result!.Snapshot!.Trackers.Single(t => t.Definition.TrackerId == "edge").CurrentValue
                        == original.Operation.Result!.Snapshot!.Trackers.Single(t => t.Definition.TrackerId == "edge").CurrentValue,
                    "Recovery or subsequent use spent Edge again.");
                // The optional saved-injury reader can still be returning. Use
                // the same scheduled, exact-owner read boundary as the host;
                // a synchronous UI probe must not treat a busy lease as drift.
                string savedAfter = await account.Owner.RunReadAsync(owner, Saved, default);
                Require(savedAfter == original.SavedDocument, "Recovery or subsequent Play changed canonical saved runner bytes.");
                if (phase is "cold-render" or "cold-owner-change")
                {
                    var injuries = typeof(Sr5TableWizardPage).GetField("_playDamageEntry", fields)!.GetValue(play)!;
                    var readToken = (CancellationToken)injuries.GetType().GetField("_readLifetime", fields)!.GetValue(injuries)!;
                    var pageToken = (CancellationToken)typeof(Sr5TableWizardPage)
                        .GetField("_playDamageLifetime", fields)!.GetValue(play)!;
                    Require(readToken == pageToken,
                        "Saved injuries were never refreshed after Play admission completed.");
                    await ui.DrainDispatchedAsyncVoidAsync();
                    // The view deliberately requires a user retry after an unavailable
                    // observation; it must never substitute healthy zeroes or retry a mutation.
                    var retry = IssuedElements(play).OfType<Button>().SingleOrDefault(b =>
                        b.AutomationId == "sr5-after-run-injuries-retry");
                    if (retry is not null)
                    {
                        Require(IssuedElements(play).OfType<Label>().Count(l =>
                            l.Text?.Contains("No healthy state is assumed.") == true) == 2,
                            "An unavailable injury read invented a healthy saved track.");
                        await Click(play, retry);
                    }
                    var entry = runtime.Coordinator.CaptureCareerSocialEntry()!;
                    var section = await runtime.Coordinator.LoadBeforeRunConditionMonitorAsync(entry,
                        () => runtime.Coordinator.IsCareerSocialEntryCurrent(entry), default);
                    var monitor = section is null ? null : ConditionMonitorEditorProjector.TryProject(
                        "conditionmonitor", JsonSerializer.SerializeToNode(section));
                    Require(monitor is { CareerEditable: true }, "Core did not supply the saved injury tracks.");
                    SaveEvidence("injuries", new { section, displayed = IssuedElements(play).OfType<Label>()
                        .Where(l => l.AutomationId?.StartsWith("sr5-after-run-injuries-") == true)
                        .Select(l => new { l.AutomationId, l.Text }).ToArray(),
                        loading = injuries.GetType().GetField("_loading", fields)!.GetValue(injuries),
                        retriedThroughControl = retry is not null,
                        retry = injuries.GetType().GetField("_retry", fields)!.GetValue(injuries) });
                    foreach (var track in monitor!.Tracks)
                    {
                        string token = Sr5PlaytimeDamageWizardPage.Token(track.Track);
                        var label = IssuedElements(play).OfType<Label>().Single(l =>
                            l.AutomationId == "sr5-after-run-injuries-" + token);
                        Require(label.Text == ExpectedSavedInjuryLabel(track),
                            "Play did not display Core's authoritative saved " + token + " injuries: " + label.Text);
                        Require(!Find(play, "sr5-table-playtime-damage-" + token).IsEnabled,
                            "Existing Play history allowed a conflicting saved damage correction.");
                    }
                    Require(observer.Requests.Count == 0
                        && await account.Owner.RunReadAsync(owner, Saved, default) == original.SavedDocument
                        && JsonSerializer.Serialize(Operations()) == JsonSerializer.Serialize(operations),
                        "Reviewing saved injuries changed the runner or session ledger.");
                }
                if (phase == "cold-owner-change")
                {
                    var admittedPresenter = Presenter();
                    var admittedFrame = admittedPresenter.Screen.Frame!;
                    string ledgerBefore = JsonSerializer.Serialize(Operations());
                    observer.BeforeProjection = null;
                    await account.LinkAsync("cold-entry-owner-b", "cold-entry-grant-b");
                    await ui.DrainDispatchedAsyncVoidAsync();
                    Require(!IssuedElements(play).Any(e => e.AutomationId == "sr5-table-playtime-injuries"),
                        "Changing account retained the previous runner's saved injuries.");
                    Require(account.Owner.Capture() != owner && !admittedPresenter.IsCurrent(admittedFrame),
                        "Changing the real account owner retained the old Play frame.");
                    bool leased = account.Owner.TryAcquire(owner, out var staleLease);
                    staleLease?.Dispose();
                    Require(!leased, "The old Play owner acquired a lease after account change.");
                    bool rejected = false;
                    try { await observer.Inner.GetLocalCharacterProjectionAsync(owner, workspace, default); }
                    catch (InvalidOperationException) { rejected = true; }
                    Require(rejected, "The session consumer accepted a projection for the previous owner.");
                    await admittedPresenter.LoadAsync(default);
                    Require(admittedPresenter.Screen.Frame is null && observer.Requests.Count == 0
                        && JsonSerializer.Serialize(Operations()) == ledgerBefore,
                        "Owner change retained a frame or modified the original session ledger.");
                    SaveEvidence("owner-change", new { rejected, staleLeaseRejected = !leased,
                        frameRejected = true, applies = observer.Requests.Count, ledgerUnchanged = true });
                }
                SaveEvidence("ledger", operations);
                SaveEvidence("readbacks", observer.Recoveries);
                SaveEvidence("screen", Presenter().Screen);
                SaveEvidence("result", new { phase, processId = Environment.ProcessId, workspace, owner = owner.Owner.NormalizedValue,
                    original = original.Operation.Intent.OperationId, applies = observer.Requests.Count, passed = true });
                Console.WriteLine("PASS " + phase + ": real issued page, current owner/runner, durable original identity; no duplicated effect.");
            }
            finally
            {
                IssuedPageLifecycle(play, "OnDisappearing");
                await runtime.Coordinator.WaitForConditionMonitorReadsAsync(default).WaitAsync(TimeSpan.FromSeconds(110));
                await ui.DrainDispatchedAsyncVoidAsync();
                foreach (var alerts in pageAlerts.AsEnumerable().Reverse()) alerts.Dispose();
            }
        });
    }

    private sealed record RestartPlayOriginal(string Workspace, string Owner, string SavedDocument,
        string RequestJson, SessionPlayStoredOperation Operation, int ProcessId);

    private sealed record RestartPlayWounds(string Workspace, string Owner, string SavedDocument,
        Sr5PlaytimeDamageReceipt[] Receipts, int ProcessId);
}

// Failure injection is exclusively at the session transport boundary. Successful
// results always come from the actual local Core service and its private ledger.
public class RestartPlaySessionObserver : DispatchProxy
{
    public ISessionClient Inner = null!;
    public bool ReadbackUnavailable;
    public Action? BeforeApply;
    public Action<SessionApiResult<SessionOverlaySnapshot>>? AfterCommit;
    public Action<string>? Trace;
    public Func<Task>? BeforeProjection;
    public List<SessionPatchRequest> Requests = [];
    public List<RestartPlayReadback> Recoveries = [];
    public List<SessionApiResult<SessionPlayOperationResult>> Results = [];
    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        Trace?.Invoke("Session client: " + method!.Name);
        if (method!.Name == "GetLocalCharacterProjectionAsync" && BeforeProjection is not null)
            return ObserveProjection(method, args);
        if (method!.Name == "RecoverCharacterOperationAsync")
        {
            Recoveries.Add(new((OwnerContextStamp)args![0]!, (string)args[1]!, (string)args[2]!));
            if (ReadbackUnavailable)
                return Task.FromException<SessionApiResult<SessionPlayOperationResult>>(new IOException("Synthetic private storage read interruption."));
            return ObserveRecovery((Task<SessionApiResult<SessionPlayOperationResult>>)method.Invoke(Inner, args)!);
        }
        if (method.Name == "ApplyLocalCharacterPatchesAsync")
        {
            BeforeApply?.Invoke();
            Requests.Add(args!.OfType<SessionPatchRequest>().Single());
            return ObserveApply((Task<SessionApiResult<SessionOverlaySnapshot>>)method.Invoke(Inner, args)!);
        }
        return method.Invoke(Inner, args);
    }
    private async Task<SessionApiResult<SessionDashboardProjection>> ObserveProjection(MethodInfo method, object?[]? args)
    {
        await BeforeProjection!();
        return await (Task<SessionApiResult<SessionDashboardProjection>>)method.Invoke(Inner, args)!;
    }
    private async Task<SessionApiResult<SessionOverlaySnapshot>> ObserveApply(Task<SessionApiResult<SessionOverlaySnapshot>> task)
    {
        var result = await task;
        try { AfterCommit?.Invoke(result); }
        catch (Exception error) { Trace?.Invoke("Commit boundary assertion failed: " + error); throw; }
        return result;
    }
    private async Task<SessionApiResult<SessionPlayOperationResult>> ObserveRecovery(Task<SessionApiResult<SessionPlayOperationResult>> task)
    { var result = await task; Results.Add(result); return result; }
}

public sealed record RestartPlayReadback(OwnerContextStamp Owner, string Workspace, string Operation);

// Linux has no Android Preferences implementation. Persist only this test's
// platform preferences; authority, workspace/outbox/ledger storage stay real.
internal sealed class RestartPlayPreferences(string path) : IPreferences
{
    private readonly Dictionary<string, JsonElement> values = File.Exists(path)
        ? JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(File.ReadAllText(path))! : [];
    private static string Key(string key, string? shared) => JsonSerializer.Serialize(new[] { shared, key });
    public bool ContainsKey(string key, string? sharedName = null) { lock (values) return values.ContainsKey(Key(key, sharedName)); }
    public T Get<T>(string key, T defaultValue, string? sharedName = null)
    { lock (values) return values.TryGetValue(Key(key, sharedName), out var value) ? value.Deserialize<T>()! : defaultValue; }
    public void Set<T>(string key, T value, string? sharedName = null)
    { lock (values) { values[Key(key, sharedName)] = JsonSerializer.SerializeToElement(value); Save(); } }
    public void Remove(string key, string? sharedName = null)
    { lock (values) { values.Remove(Key(key, sharedName)); Save(); } }
    public void Clear(string? sharedName = null)
    { lock (values) { foreach (string key in values.Keys.Where(k => JsonSerializer.Deserialize<string?[]>(k)![0] == sharedName).ToArray()) values.Remove(key); Save(); } }
    private void Save()
    {
        var options = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        using (var stream = new FileStream(path + ".tmp", options))
        { JsonSerializer.Serialize(stream, values); stream.Flush(flushToDisk: true); }
        File.Move(path + ".tmp", path, overwrite: true);
    }
}
