using System.Globalization;
using System.Reflection;
using System.Text.Json;
using Chummer.Android.Native;
using Chummer.Android.Platform;
using Chummer.Application.Characters;
using Chummer.Application.LifeModules;
using Chummer.Application.Owners;
using Chummer.Application.Session;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Owners;
using Chummer.Contracts.Session;
using Chummer.Contracts.Workspaces;
using Chummer.Desktop.Runtime;
using Chummer.Infrastructure.Workspaces;
using Chummer.Infrastructure.Files;
using Chummer.Presentation;
using Chummer.Presentation.Overview;
using Chummer.Presentation.OriginBooks;
using Chummer.Presentation.Shell;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Maui.Storage;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Internals;

public class CyberwareCommercePresenterProbe : DispatchProxy
{
    internal ICharacterOverviewPresenter Inner = null!;
    internal readonly List<CyberwareCommerceRequest> Requests = [];
    internal int Saves;
    internal Func<Task>? AfterSave;
    internal Task? SaveTransition;

    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        if (method!.Name == nameof(ICharacterOverviewPresenter.ApplyCyberwareCommerceEditAsync))
            Requests.Add((CyberwareCommerceRequest)args![0]!);
        if (method.Name == nameof(ICharacterOverviewPresenter.SaveAsync)) return SaveAsync(method, args);
        return method.Invoke(Inner, args);
    }

    private async Task SaveAsync(MethodInfo method, object?[]? args)
    {
        Saves++;
        await (Task)method.Invoke(Inner, args)!;
        RequireSaved();
        if (AfterSave is { } afterSave)
        {
            SaveTransition = afterSave();
            await SaveTransition;
        }
    }

    private void RequireSaved()
    {
        if (Inner.State.IsDirty || Inner.State.Error is not null || Inner.State.ContentRevision != Inner.State.SavedRevision)
            throw new InvalidOperationException("The cyberware fixture save failed.");
    }
}

public interface IAfterRunCalendarProjectionClient : IChummerClient, IOwnerBoundWorkspaceProjectionClient,
    IOwnerBoundWorkspaceDisplayObservationClient, IOwnerBoundWorkspaceRefreshObservationClient,
    IOwnerBoundShellStateClient, IOwnerBoundWorkspaceMutationClient, IOwnerBoundWorkspacePersistenceClient,
    IWorkspaceWizardMutationClient { }

public class AfterRunCalendarProjectionProxy : DispatchProxy
{
    internal IChummerClient Inner = null!;
    internal readonly TaskCompletionSource<CommandResult<WorkspaceDocumentSnapshot>> ReadCompleted =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal readonly TaskCompletionSource Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool _paused;
    internal bool PauseProjection = true;
    internal string? MutationFault;
    internal int ApplyCalls;
    internal int UnavailableInjuryReads;
    internal int InjuryReadCalls;
    internal WorkspaceWizardRequest? Pending;
    internal WorkspaceWizardResult? ApplyResult;
    internal OwnerContextStamp? PendingOwner;
    internal Func<WorkspaceWizardResult, Task<WorkspaceWizardResult>>? AfterLookup;

    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        if (method!.DeclaringType == typeof(IOwnerBoundWorkspaceProjectionClient)
            && method.Name == nameof(IOwnerBoundWorkspaceProjectionClient.GetSectionAsync)
            && (args?[2] as string) == "conditionmonitor")
        {
            InjuryReadCalls++;
            if (UnavailableInjuryReads > 0)
            {
                UnavailableInjuryReads--;
                return Task.FromResult<System.Text.Json.Nodes.JsonNode?>(null);
            }
        }
        if (method!.Name == nameof(IWorkspaceWizardMutationClient.ApplyWizardMutationAsync))
            return ApplyAsync(method, args!);
        if (method.Name == nameof(IWorkspaceWizardMutationClient.LookupWizardMutationAsync))
            return LookupAsync(method, args!);
        if (method.DeclaringType == typeof(IOwnerBoundWorkspacePersistenceClient)
            && method.Name == nameof(IOwnerBoundWorkspacePersistenceClient.SaveAsync))
            return SaveAsync(method, args!);
        if (PauseProjection && method.Name == nameof(IChummerClient.GetWorkspaceAsync) && !_paused)
        {
            _paused = true;
            return PauseReadAsync(method, args);
        }
        return Forward(method, args);
    }

    private async Task<WorkspaceWizardResult> ApplyAsync(MethodInfo method, object?[] args)
    {
        ApplyCalls++;
        PendingOwner = (OwnerContextStamp)args[0]!;
        Pending = (WorkspaceWizardRequest)args[1]!;
        if (MutationFault == "before-dispatch") throw new IOException("Calendar dispatch unavailable.");
        if (MutationFault == "queued")
        {
            ((Action)args[2]!)();
            return new(WorkspaceWizardOutcome.Unknown);
        }
        ApplyResult = await (Task<WorkspaceWizardResult>)Forward(method, args)!;
        if (ApplyResult.Applied && MutationFault == "lost-write-response")
            throw new IOException("Calendar response lost after Core commit.");
        return ApplyResult;
    }

    private async Task<CommandResult<WorkspaceSaveReceipt>> SaveAsync(MethodInfo method, object?[] args)
    {
        var result = await (Task<CommandResult<WorkspaceSaveReceipt>>)Forward(method, args)!;
        if (result.Success && MutationFault == "lost-write-response")
            throw new IOException("Calendar response lost after Core save.");
        return result;
    }

    private async Task<WorkspaceWizardResult> LookupAsync(MethodInfo method, object?[] args)
    {
        var result = await (Task<WorkspaceWizardResult>)Forward(method, args)!;
        if (MutationFault == "lost-response") throw new IOException("Calendar receipt response lost after save.");
        return AfterLookup is { } hook ? await hook(result) : result;
    }

    private object? Forward(MethodInfo method, object?[]? args)
    {
        try { return method.Invoke(Inner, args); }
        catch (TargetInvocationException error) when (error.InnerException is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error.InnerException).Throw();
            throw;
        }
    }

    private async Task<CommandResult<WorkspaceDocumentSnapshot>> PauseReadAsync(MethodInfo method, object?[]? args)
    {
        var result = await (Task<CommandResult<WorkspaceDocumentSnapshot>>)Forward(method, args)!;
        ReadCompleted.TrySetResult(result);
        await Release.Task;
        return result;
    }
}

internal static partial class AfterRunAuthorityHarness
{
    // Run in a separate process. Uncertain local ownership intentionally stays
    // blocked for the rest of the process, including subsequent page appearances.
    public static async Task RunCareerOwnerUnavailableAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            await using var runtime = new NativeRewardRuntime(contentRoot, beforeRunGear: true);
            var coordinator = runtime.Coordinator;
            await coordinator.InitializeAsync();
            await runtime.LoadRunnerAsync();
            await coordinator.SwitchWorkspaceAsync(coordinator.State.OpenWorkspaces.Single(x => x.Id == runtime.Id));

            var entry = coordinator.CaptureBeforeRunEntry()
                ?? throw new InvalidOperationException("Expected a saved Before Run entry.");
            var frame = new Sr5BeforeRunGearFrame(entry.Owner, entry.Runner, null, null, null);
            Require(coordinator.IsBeforeRunLoadoutIdentityCurrent(frame), "Expected an admitted loadout.");
            var career = new Sr5CareerWizardPage(coordinator);
            var navigation = new NavigationPage(career);
            async Task AppearAsync(NativePageBase page)
            {
                await ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
                await ui.DrainDispatchedAsyncVoidAsync();
            }

            await AppearAsync(career);
            Require(MinimalVisible(career).Any(v => v.AutomationId == "sr5-career-action-after-run"),
                "Expected Career before storage failure.");
            IssuedPageLifecycle(career, "OnDisappearing");
            const string key = "sr5.career.owner.v1";
            runtime.Settings.Set(key, "invalid-owner");
            await AppearAsync(career);
            Require(ReferenceEquals(navigation.CurrentPage, career)
                && MinimalVisible(career).Any(v => v.AutomationId == "sr5-career-wizard-storage-unavailable")
                && !MinimalVisible(career).Any(v => v.AutomationId is "sr5-career-wizard-retry" or "sr5-career-action-after-run"),
                "Do not offer a same-process retry or the old action after owner read failure.");
            IssuedPageLifecycle(career, "OnDisappearing");

            var presets = new Sr5BeforeRunLoadoutsPage(coordinator, frame);
            var presetsNavigation = new NavigationPage(presets);
            await AppearAsync(presets);
            Require(ReferenceEquals(presetsNavigation.CurrentPage, presets)
                && MinimalVisible(presets).OfType<Label>().Any(l => l.Text == WizardStrings.CareerStorageUnavailable)
                && !coordinator.IsBeforeRunLoadoutIdentityCurrent(frame) && !coordinator.IsBeforeRunEntryCurrent(entry)
                && coordinator.CaptureCareerSocialEntry() is null && coordinator.CaptureBeforeRunEntry() is null
                && runtime.Settings.Get(key, "") == "invalid-owner",
                "Preset refresh must block the old frame and leave the saved owner untouched.");
            IssuedPageLifecycle(presets, "OnDisappearing");
            Console.WriteLine("PASS Career and loadout navigation block uncertain owner without replacing it.");
        });
    }

    public static async Task RunImplantRecoveryAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            await using var runtime = new NativeRewardRuntime(contentRoot, implantCommerce: true);
            await runtime.Coordinator.InitializeAsync();
            // A runner with no implant catalog is distinct from a resolved, empty catalog.
            const string emptyInventory = """
                <character><name>Installed implant draft fixture</name><gameedition>SR5</gameedition>
                <settings>223a11ff-80e0-428b-89a9-6ef1c243b8b6</settings><metatype>Human</metatype><buildmethod>Priority</buildmethod>
                <createdversion>5.225.0</createdversion><appversion>5.225.0</appversion><created>True</created>
                <excon>False</excon><karma>30</karma><nuyen>100000</nuyen><magenabled>False</magenabled><resenabled>False</resenabled><depenabled>False</depenabled>
                <attributes><attribute><name>ESS</name><metatypemax>6</metatypemax></attribute></attributes>
                <customdatadirectorynames/><improvements/><cyberwares/><contacts/><expenses/></character>
                """;
            await runtime.LoadRunnerAsync(emptyInventory);
            await runtime.Coordinator.SwitchWorkspaceAsync(runtime.Coordinator.State.OpenWorkspaces.Single(x => x.Id == runtime.Id));
            var entry = runtime.Coordinator.CaptureCareerSocialEntry()
                ?? throw new InvalidOperationException("Expected a saved SR5 Career runner.");
            var service = runtime.Services.GetRequiredService<ICharacterCareerImplantCommerceService>();
            var store = runtime.Services.GetRequiredService<IWorkspaceStore>();
            var original = store.Get(runtime.Id).Value!;
            var journal = new CareerImplantCommerceJournal(Path.Combine(runtime.StateDirectory, "career-implant-commerce"));

            // Simulate process loss after the intent was recorded, before an economic dispatch.
            var request = new CharacterCareerImplantCommerceRequest(runtime.Id, Guid.NewGuid(), Guid.NewGuid(),
                "sell", 25m, Guid.NewGuid(), DateTimeOffset.UnixEpoch);
            string digest = CharacterCareerImplantCommerceTransaction.Hash("unsubmitted implant sale");
            var binding = CharacterCareerImplantCommerceTransaction.Bind(entry.Owner, original,
                new(true, [], digest, "profile", digest, [], []), digest);
            var command = new CharacterCareerImplantCommerceCommand(request, binding, digest, ExplicitlyConfirmed: true);
            var pending = new CareerImplantCommercePending(command, CharacterCareerImplantCommerceTransaction.CommandDigest(command));
            journal.Create(pending);

            var page = new CareerImplantCommercePage(runtime.Coordinator, entry);
            var navigation = new NavigationPage(page);
            const string recover = "sr5-career-implant-commerce-recover";
            const string saved = "sr5-career-implant-commerce-saved";
            string notApplied = Sr5CareerFlowStrings.Text("This action did not change your implant or Nuyen.");
            bool HasMessage(string text) => IssuedElements(page).OfType<Label>().Any(label => label.Text == text);
            async Task CheckAsync()
            {
                var check = IssuedElements(page).OfType<Button>().Single(button => button.AutomationId == recover);
                Require(check.IsEnabled, "An unresolved implant action must be checkable.");
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)check).SendClicked()));
                await ui.DrainDispatchedAsyncVoidAsync();
            }
            try
            {
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                await page.CompleteInitialNavigationAsync();
                await ui.DrainDispatchedAsyncVoidAsync();
                // A missing receipt on entry must leave the exact intent available for reconciliation.
                var missing = service.Lookup(entry.Owner, runtime.Id, request.OperationId, pending.CommandDigest);
                Require(missing.Receipt is null && journal.Read(entry.Owner, runtime.Id) == pending && !HasMessage(notApplied)
                    && !IssuedElements(page).Any(e => e.AutomationId == saved)
                    && store.Get(runtime.Id).Value!.ContentRevision == original.ContentRevision,
                    "An unanswered lookup cannot be shown as success or proof of no change.");

                // The user checks once. Only Core can serialize and fence this exact command.
                await CheckAsync();
                var closed = service.Lookup(entry.Owner, runtime.Id, request.OperationId, pending.CommandDigest);
                Require(closed.Outcome == CharacterCareerImplantCommerceOutcome.NeverApplied
                    && closed.Receipt is { NeverApplied: true, Quote: null }, "Core must resolve the unsubmitted action.");
                var latest = store.Get(runtime.Id).Value!;
                Require(HasMessage(notApplied) && !IssuedElements(page).Any(e => e.AutomationId is saved or recover)
                    && journal.Read(entry.Owner, runtime.Id) is null && latest.Document.Content == original.Document.Content
                    && latest.ContentRevision == closed.Receipt!.CommittedRevision,
                    "A resolved no-effect action needs visible feedback without a success, retry, or economic change.");
                Require(IssuedElements(page).Any(e => e.AutomationId == "sr5-career-implant-commerce-empty"),
                    "Expected the resolved implant catalog to contain zero installations. " +
                    IssuedElements(page).OfType<Label>().FirstOrDefault(e =>
                        e.AutomationId == "sr5-career-implant-commerce-blocker")?.Text);
                Require(!IssuedElements(page).Any(e => e.AutomationId is "sr5-career-implant-commerce-refund"
                        or "sr5-career-implant-commerce-refund-error" or "sr5-career-implant-commerce-refund-limits")
                    && !HasMessage(Sr5CareerFlowStrings.Text("Refund percentage"))
                    && !IssuedElements(page).OfType<Button>().Single(button =>
                        button.AutomationId == "sr5-career-implant-commerce-stop").IsVisible,
                    "Empty inventory must hide refund controls, limits and idle Stop waiting.");
                ui.AssertHealthy();
            }
            finally
            {
                IssuedPageLifecycle(page, "OnDisappearing");
                GC.KeepAlive(navigation);
            }

            // Import two same-name implants materialized by Core, without fixture acquisition receipts.
            var authority = runtime.Services.GetRequiredService<ICharacterAugmentationPurchaseAuthority>();
            string implanted = emptyInventory;
            for (int i = 0; i < 2; i++)
            {
                var preparation = authority.PrepareAugmentation(implanted, 1, CharacterAugmentationKind.Cyberware);
                Require(preparation.Exact, string.Join("; ", preparation.Blockers));
                var source = preparation.Entries.Single(candidate => candidate.Name == "Simrig");
                var selection = Sr5CareerAugmentationSelection.ForSource(source) with
                {
                    GradeId = source.Grades.Single(grade => grade.Name == "Alphaware").Id
                };
                var quote = authority.QuoteAugmentation(preparation, selection);
                Require(quote.Allowed, quote.BlockReason ?? "Implant fixture quote refused.");
                var purchase = new CharacterAugmentationPurchaseCommand(new("local", "implant-draft-fixture", Guid.NewGuid()),
                    1, preparation.CharacterDigest, preparation.CatalogDigest, quote.QuoteDigest, preparation.SettingsProfileId,
                    selection, [Guid.NewGuid()], Guid.NewGuid(), new DateTimeOffset(2081, 5, 6, 7, 8, 9, TimeSpan.Zero));
                var result = authority.MaterializeAugmentation(implanted, 1, purchase);
                Require(result.Applied, result.BlockReason ?? "Implant fixture purchase refused.");
                var imported = System.Xml.Linq.XElement.Parse(result.CharacterXml);
                imported.Element("augmentationpurchases")?.Remove();
                implanted = imported.ToString(System.Xml.Linq.SaveOptions.DisableFormatting);
            }
            // Keep the ordinary success case and exercise the lost response on a separate runner.
            foreach (bool loseSaleResponse in new[] { false, true })
            {
                await runtime.LoadRunnerAsync(implanted);
                await runtime.Coordinator.SwitchWorkspaceAsync(runtime.Coordinator.State.OpenWorkspaces.Single(x => x.Id == runtime.Id));
                await CommerceSelectionRuntimeTests.VerifyInstalledImplantDraftAsync(ui, runtime.Coordinator, async () =>
                {
                    var reward = await runtime.PrepareRewardAsync();
                    await reward.ConfirmAsync();
                }, runtime.StateDirectory, loseSaleResponse);
            }
            // The collections editor requires a simple, source-priced item. Keep the
            // two installed Simrigs above for the separate implant ledger route.
            const string dataLock = """
                <cyberwares><cyberware>
                <guid>71111111-1111-1111-1111-111111111111</guid>
                <sourceid>eb9e691a-8002-4138-ac8d-d9714d398b1e</sourceid><name>Data Lock</name>
                <improvementsource>Cyberware</improvementsource><grade>Standard</grade><rating>2</rating>
                <minrating>1</minrating><maxrating>12</maxrating><cost>Rating * 1000</cost><ess>0.1</ess>
                <capacity>[1]</capacity><discountedcost>False</discountedcost>
                <addtoparentess>False</addtoparentess><children />
                </cyberware>
                <cyberware>
                <guid>73333333-3333-3333-3333-333333333333</guid>
                <sourceid>b57eadaa-7c3b-4b80-8d79-cbbd922c1196</sourceid>
                <name>Essence Hole</name><rating>10</rating>
                </cyberware></cyberwares>
                """;
            await VerifyCyberwareCommerceReviewsAsync(ui, contentRoot,
                emptyInventory.Replace("<cyberwares/>", dataLock, StringComparison.Ordinal));
        });
        Console.WriteLine("PASS installed implant recovery preserves unknown outcomes and explains confirmed no change.");
    }

    private static async Task VerifyCyberwareCommerceReviewsAsync(IssuedPageUiContext ui,
        string contentRoot, string implanted)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var presenterField = typeof(RunnerSessionCoordinator).GetField("_presenter", flags)!;
        var propagate = typeof(Button).Assembly.GetType("Microsoft.Maui.Controls.Internals.IButtonElement", true)!
            .GetMethod("PropagateUpClicked")!;
        Guid implantId = Guid.Parse(System.Xml.Linq.XElement.Parse(implanted)
            .Element("cyberwares")!.Elements("cyberware").Single(item => (string?)item.Element("name") == "Data Lock")
            .Element("guid")!.Value);
        var linked = new OwnerScope("cyberware-review-linked");
        var local = OwnerScope.LocalSingleUser;
        foreach (string action in new[] { "upgrade", "sell" })
        foreach (var (owner, scenario) in new[]
        {
            (local, "confirm"), (linked, "confirm"), (local, "cancel"),
            (linked, "before-owner"), (local, "before-departure"),
            (local, "review-owner"), (linked, "review-owner-aba"), (local, "review-revision"),
            (linked, "review-workspace-aba"), (local, "review-reappearance"), (linked, "review-navigation"),
            (local, "review-input"), (linked, "review-input-aba"),
            (linked, "save-owner-aba"), (local, "save-navigation"), (linked, "save-revision")
        })
        {
            // Each shell must start under the same owner as the runner it opens.
            var owners = new ControlledLinkedOwner();
            owners.Set(owner);
            bool characterizeSave = owner == local && action == "sell" && scenario == "confirm";
            Action? observeShellRefresh = null;
            // The post-save revision case also writes an independent linked reward.
            await using var runtime = new NativeRewardRuntime(contentRoot, implantCommerce: true,
                ownerBoundRewards: owner == linked && scenario == "save-revision",
                beforeShellWorkspaceList: characterizeSave ? () => observeShellRefresh?.Invoke() : null,
                linkedOwners: owner == linked || scenario.Contains("owner", StringComparison.Ordinal) ? owners : null);
            await runtime.Coordinator.InitializeAsync();
            await runtime.LoadRunnerAsync(implanted);
            var store = new FileWorkspaceStore(runtime.StateDirectory);
            var coordinator = runtime.Coordinator;
            var originalId = runtime.Id;
            await coordinator.SwitchWorkspaceAsync(coordinator.State.OpenWorkspaces.Single(x => x.Id == originalId));
            WorkspaceStoredDocument ReadOriginal() =>
                (owner == local ? store.Get(originalId) : store.Get(owner, originalId)).Value
                ?? throw new InvalidOperationException("Expected the original runner in the current owner's store.");
            var editor = await coordinator.PrepareCyberwareCommerceEditAsync(implantId)
                ?? throw new InvalidOperationException("Core did not prepare the installed cyberware editor.");
            var snapshot = editor.Semantics.Snapshot!;
            Require(editor.Semantics.UpgradeExact && editor.Semantics.SellExact,
                $"Data Lock unavailable. Upgrade {editor.Semantics.UpgradeBlockReason} Sell {editor.Semantics.SellBlockReason}");
            var originalOwner = coordinator.State.DisplayOwnerContext;
            var startActivation = coordinator.CaptureAfterRunRewardBinding(Guid.Empty).ActivationGeneration;
            var page = new CyberwareCommercePage(coordinator, editor);
            var root = new ContentPage();
            var navigation = new NavigationPage(root);
            await navigation.PushAsync(page, false);
            var window = new Window(navigation);
            var reviews = new List<AlertArguments>();
            using var alerts = new IssuedPageAlerts(page, window, reviews.Add);
            await alerts.PreflightAsync();
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
            await ui.DrainDispatchedAsyncVoidAsync();
            var body = (VerticalStackLayout)((ScrollView)page.Content!).Content!;
            var refund = body.Children.OfType<Entry>().Single(e => e.AutomationId!.Contains("refund-percent"));
            Require(CyberwareCommercePage.TryReadPercentage(refund.Text, out decimal displayedRefund)
                && displayedRefund == CharacterCyberwareCommerceRules.DefaultRefundPercentage, "Unexpected refund amount.");
            var grade = body.Children.OfType<Picker>().Single();
            if (action == "upgrade")
                grade.SelectedIndex = snapshot.GradeOptions.ToList().FindIndex(option => option.Id != snapshot.CurrentGradeId
                    && CharacterCyberwareCommerceRules.QuoteUpgrade(editor.Semantics, option.Id, snapshot.CurrentRating,
                        displayedRefund, false).Exact);
            Require(action != "upgrade" || grade.SelectedIndex >= 0, "Fixture needs an exact different upgrade grade.");
            var quote = action == "upgrade"
                ? CharacterCyberwareCommerceRules.QuoteUpgrade(editor.Semantics, snapshot.GradeOptions[grade.SelectedIndex].Id,
                    snapshot.CurrentRating, displayedRefund, false)
                : CharacterCyberwareCommerceRules.QuoteSale(editor.Semantics, displayedRefund);
            var button = body.Children.OfType<Button>().Single(b => b.AutomationId == $"cyberware-commerce-{action}-{implantId:N}");
            Require(button.IsEnabled, "Current local/linked runner lost the original commerce action.");
            // Deliver the original registered handler even when MAUI disables the Button.
            // This models a retained callback, not an ordinary Android disabled tap.
            void Deliver() => propagate.Invoke(button, null);
            var presenter = DispatchProxy.Create<ICharacterOverviewPresenter, CyberwareCommercePresenterProbe>();
            var probe = (CyberwareCommercePresenterProbe)presenter;
            probe.Inner = runtime.Presenter;
            presenterField.SetValue(coordinator, presenter);
            Page expectedTop = page;
            Task? pending = null;
            bool reviewAnswered = false;
            const string savedNotice = "Cyberware commerce saved.";
            bool saveCompleted = false, shellRefreshedAfterSave = false, successNotified = false;
            void ObserveChanged(object? sender, EventArgs args)
            {
                if (shellRefreshedAfterSave && coordinator.Notice == savedNotice) successNotified = true;
            }
            try
            {
                async Task ChangeAsync(string change)
                {
                    switch (change)
                    {
                        case "owner":
                        case "owner-aba":
                            var other = new OwnerScope("cyberware-review-other");
                            owners.Set(other);
                            if (change == "owner-aba") owners.Set(owner);
                            else
                                Require(store.CreateWorkspaceDocument(other, originalId, ReadOriginal().Document).Success
                                    && store.SaveCheckpoint(other, originalId, 1).Success,
                                    "Could not prepare the same workspace ID in another owner namespace.");
                            await runtime.Presenter.LoadAsync(originalId, default);
                            Require(coordinator.State.WorkspaceId == originalId
                                && coordinator.State.DisplayOwnerContext != originalOwner,
                                "Owner transition did not retain the workspace with a different stamp.");
                            if (!scenario.StartsWith("save-", StringComparison.Ordinal))
                                Require(coordinator.State.ContentRevision == editor.ContentRevision,
                                    "Owner regression must defeat workspace/revision-only checks.");
                            break;
                        case "revision":
                            var priorRevision = ReadOriginal().ContentRevision;
                            var reward = await runtime.PrepareRewardAsync();
                            await reward.ConfirmAsync();
                            Require(ReadOriginal().ContentRevision == priorRevision + 1,
                                $"Expected one saved reward. {reward.Status}");
                            await runtime.Presenter.LoadAsync(originalId, default);
                            Require(coordinator.State.ContentRevision == priorRevision + 1,
                                "The open runner did not reload the new revision.");
                            break;
                        case "workspace-aba":
                            await runtime.LoadRunnerAsync(implanted);
                            await runtime.Presenter.LoadAsync(originalId, default);
                            break;
                        case "departure": IssuedPageLifecycle(page, "OnDisappearing"); break;
                        case "reappearance":
                            IssuedPageLifecycle(page, "OnDisappearing");
                            IssuedPageLifecycle(page, "OnAppearing");
                            break;
                        case "navigation":
                            expectedTop = new ContentPage();
                            await navigation.PushAsync(expectedTop, false);
                            break;
                        case "input":
                            if (action == "upgrade") IssuedElements(page).OfType<Switch>().Single().IsToggled = true;
                            else refund.Text = "40";
                            break;
                        case "input-aba":
                            string original = refund.Text;
                            refund.Text = "40";
                            refund.Text = original;
                            break;
                        default: throw new InvalidOperationException(change);
                    }
                }

                if (characterizeSave)
                {
                    probe.AfterSave = () =>
                    {
                        Require(coordinator.Notice != savedNotice, "Commerce success was announced before save completed.");
                        saveCompleted = true;
                        return Task.CompletedTask;
                    };
                    observeShellRefresh = () =>
                    {
                        if (!saveCompleted) return;
                        Require(coordinator.Notice == savedNotice, "Shell refresh did not observe the saved commerce notice.");
                        shellRefreshedAfterSave = true;
                    };
                    coordinator.Changed += ObserveChanged;
                }
                if (scenario.StartsWith("save-", StringComparison.Ordinal))
                    probe.AfterSave = () => ChangeAsync(scenario[5..]);
                if (scenario.StartsWith("before-", StringComparison.Ordinal))
                    await ChangeAsync(scenario[7..]);
                var before = ReadOriginal();
                pending = ui.BeginAsyncVoid(Deliver);
                if (scenario.StartsWith("before-", StringComparison.Ordinal))
                    Require(reviews.Count == 0, "A retained stale action opened a review.");
                else
                {
                    Require(reviews.Count == 1 && !pending.IsCompleted && probe.Requests.Count == 0,
                        "Confirmation must precede all commerce dispatch.");
                    Require(!grade.IsEnabled && !refund.IsEnabled && body.Children.OfType<Button>().All(b => !b.IsEnabled),
                        "Confirmation left commerce inputs or another action enabled.");
                    Deliver();
                    Require(reviews.Count == 1 && probe.Requests.Count == 0, "Repeated callback escaped the page action gate.");
                    if (scenario.StartsWith("review-", StringComparison.Ordinal)) await ChangeAsync(scenario[7..]);
                    before = ReadOriginal();
                    reviewAnswered = true;
                    reviews.Single().SetResult(scenario != "cancel");
                }
                await JoinIssuedPageAsync(pending);
                if (probe.AfterSave is not null)
                    await (probe.SaveTransition ?? throw new InvalidOperationException("Missing post-save transition."));
                await ui.DrainDispatchedAsyncVoidAsync();
                if (characterizeSave)
                    Require(saveCompleted && shellRefreshedAfterSave && successNotified && coordinator.Notice == savedNotice,
                        "Successful commerce must save, publish its notice, refresh the shell and notify observers.");
                bool submitted = scenario == "confirm" || scenario.StartsWith("save-", StringComparison.Ordinal);
                Require(probe.Requests.Count == (submitted ? 1 : 0) && probe.Saves == (submitted ? 1 : 0),
                    $"{owner}/{action}/{scenario}: wrong dispatch/save count.");
                Require(ReferenceEquals(navigation.Navigation.NavigationStack.LastOrDefault(), scenario == "confirm" ? root : expectedTop),
                    $"{owner}/{action}/{scenario}: unexpected page after commerce. " +
                    $"Revision {editor.ContentRevision} → {coordinator.State.ContentRevision}, saved {coordinator.State.SavedRevision}, " +
                    $"stored {ReadOriginal().ContentRevision}, dirty {coordinator.State.IsDirty}, " +
                    $"owner current {coordinator.IsCareerNavigationOwnerCurrent(originalOwner)}, " +
                    $"activation {startActivation} → {coordinator.CaptureAfterRunRewardBinding(Guid.Empty).ActivationGeneration}, " +
                    $"error {coordinator.State.Error ?? "<none>"}, alerts {reviews.Count}, " +
                    $"top {navigation.Navigation.NavigationStack.LastOrDefault()?.GetType().Name}.");
                if (!submitted) RequireSameRewardDocument(before, ReadOriginal());
                else
                {
                    Require(probe.Requests.Single().QuoteDigest == quote.QuoteDigest,
                        $"{owner}/{action}/{scenario}: commerce did not use the reviewed quote.");
                    Require(ReadOriginal().ContentRevision == before.ContentRevision + (scenario == "save-revision" ? 2 : 1),
                        $"{owner}/{action}/{scenario}: unexpected revision in the original workspace.");
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(Deliver));
                    Require(probe.Requests.Count == 1 && probe.Saves == 1 && reviews.Count == 1
                        && ReferenceEquals(navigation.Navigation.NavigationStack.LastOrDefault(), scenario == "confirm" ? root : expectedTop),
                        "A retained completed action repeated review, dispatch or navigation.");
                }
                ui.AssertHealthy();
            }
            finally
            {
                coordinator.Changed -= ObserveChanged;
                observeShellRefresh = null;
                if (!reviewAnswered) foreach (var review in reviews) review.SetResult(false);
                if (pending is not null) await JoinIssuedPageAsync(pending);
                IssuedPageLifecycle(page, "OnDisappearing");
                presenterField.SetValue(coordinator, runtime.Presenter);
                GC.KeepAlive(window);
            }
            Console.WriteLine($"PASS cyberware retained action: {owner}/{action}/{scenario}");
        }
    }

    public static async Task RunRewardWizardStagesAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            await NativeRewardWizardStagesAsync(contentRoot, ui);
            await NativeRewardViewportTransitionsAsync(contentRoot, ui);
            await NativeRewardStaleReviewCanChangeAsync(contentRoot, ui);
            await NativeRewardRefreshFailureRecoversWithoutCreditAsync(contentRoot, cancel: false);
            await NativeRewardRefreshFailureRecoversWithoutCreditAsync(contentRoot, cancel: false, returning: ui);
            await NativeRewardRefreshFailureRecoversWithoutCreditAsync(contentRoot, cancel: true);
            await NativeRewardLostCommitResponseRecoversAfterRestartAsync(contentRoot, ui);
            await NativeRewardDoneReturnsToCareerAsync(contentRoot, ui);
            await NativeRewardConsequencesContinuationIsReadOnlyOnUiAsync(contentRoot, ui);
            ui.AssertHealthy();
        });
        Console.WriteLine("PASS actual reward wizard staging, Change/review/save, continuation disclosure, lifetime/busy denial and retained-result recovery");
    }

    private static async Task NativeRewardViewportTransitionsAsync(string contentRoot, IssuedPageUiContext ui)
    {
        await using var runtime = new NativeRewardRuntime(contentRoot);
        await runtime.LoadRunnerAsync();
        var model = runtime.Coordinator.CreateAfterRunRewardModel(new DateTime(2026, 9, 7), runtime.Owner);
        await model.InitializeAsync();
        var page = new Sr5AfterRunRewardWizardPage(runtime.Coordinator, model);
        var navigation = new NavigationPage(page);
        var view = (Sr5AfterRunRewardView)typeof(Sr5AfterRunRewardWizardPage)
            .GetField("_view", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!;
        var scroll = (ScrollView)page.Content!;
        var controller = (IScrollViewController)scroll;
        var requests = new List<(double X, double Y)>();
        void Depart() => typeof(Sr5AfterRunRewardWizardPage)
            .GetMethod("OnDisappearing", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, null);
        bool detachDuringScroll = false;
        controller.ScrollToRequested += (_, request) =>
        {
            requests.Add((request.ScrollX, request.ScrollY));
            if (detachDuringScroll)
            {
                // No native completion arrives after detachment. Cancellation
                // must still retire the dispatched async-void presentation work.
                ui.Dispatch(Depart);
                return;
            }
            controller.SetScrolledPosition(request.ScrollX, request.ScrollY);
            controller.SendScrollFinished();
        };
        void Admit()
        {
            // Managed appearance authority, as in the other page fixtures;
            // this does not assert an Android handler or OS lifecycle.
            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(NativePageBase).GetField("_appearanceGeneration", flags)!
                .SetValue(page, IssuedPageField<long>(page, "_appearanceGeneration") + 1);
            typeof(NativePageBase).GetField("_subscribed", flags)!.SetValue(page, 1);
            var lifetimeField = typeof(Sr5AfterRunRewardWizardPage).GetField("_lifetime", flags)!;
            if (lifetimeField.GetValue(page) is CancellationTokenSource previous)
            {
                previous.Cancel();
                previous.Dispose();
            }
            var lifetime = new CancellationTokenSource();
            lifetimeField.SetValue(page, lifetime);
            view.SetLifetime(lifetime.Token);
            MinimalRender(page);
        }
        Button Button(string id) => RewardElement<Button>(view, "sr5-reward-" + id);
        bool Visible(string id) => MinimalVisible(view).Any(item => item.AutomationId == "sr5-reward-" + id);
        void Offset()
        {
            ((IView)scroll).Arrange(new Microsoft.Maui.Graphics.Rect(0, 0, 400, 600));
            typeof(ScrollView).GetProperty(nameof(ScrollView.ContentSize))!.SetValue(scroll,
                new Microsoft.Maui.Graphics.Size(400, 3000));
            controller.SetScrolledPosition(0, 735);
        }
        async Task ClickAsync(string id)
        {
            var button = Button(id);
            Require(Visible(id) && button.IsEnabled, "Viewport fixture action unavailable: " + id);
            await ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked());
            await ui.DrainDispatchedAsyncVoidAsync();
        }
        void AtTop(int count, string section)
            => Require(requests.Count == count && requests[^1] == (0d, 0d)
                && scroll.ScrollY == 0 && Visible(section),
                "Reward transition did not expose its current section at the top: " + section);

        Admit();
        try
        {
            var karma = RewardElement<Entry>(view, "sr5-reward-karma");
            Offset();
            karma.Text = "invalid";
            MinimalRender(page);
            await ClickAsync("preview");
            Require(requests.Count == 0 && scroll.ScrollY == 735 && Visible("input-section"),
                "Entry, an ordinary render or an unsuccessful preview moved the reward viewport.");
            karma.Text = "8";
            RewardElement<Entry>(view, "sr5-reward-nuyen").Text = "12500";
            RewardElement<Microsoft.Maui.Controls.Editor>(view, "sr5-reward-reason").Text = "Reward viewport regression";
            await ClickAsync("preview");
            AtTop(1, "review-section");
            Require(Button("confirm").IsEnabled, "Viewport reset disabled the exact reward confirmation.");
            Offset();
            MinimalRender(page);
            await ui.DrainDispatchedAsyncVoidAsync();
            Require(requests.Count == 1 && scroll.ScrollY == 735, "An unchanged review render moved the viewport.");
            var draft = model.Draft;
            var operationId = model.OperationId;
            await ClickAsync("change");
            AtTop(2, "input-section");
            Require(model.Draft == draft && model.OperationId == operationId && !model.HasRetainedIntent,
                "Returning to editing changed the reward intent.");

            var input = RewardElement<VerticalStackLayout>(view, "sr5-reward-input-section");
            foreach (string change in new[] { "departure", "return", "page", "content", "entry", "entry-return" })
            {
                await ClickAsync("preview");
                Offset();
                int before = requests.Count;
                Task navigationChange = Task.CompletedTask;
                void Invalidate()
                {
                    if (change is "departure" or "return") Depart();
                    if (change == "return") Admit();
                    if (change == "page") navigationChange = navigation.PushAsync(new ContentPage(), animated: false);
                    if (change == "content") page.Content = new VerticalStackLayout();
                    if (change == "entry") karma.Text = "9";
                    if (change == "entry-return")
                    {
                        string? original = karma.Text;
                        karma.Text = "10";
                        karma.Text = original;
                    }
                }
                System.ComponentModel.PropertyChangedEventHandler handler = (_, args) =>
                {
                    if (args.PropertyName == nameof(VisualElement.IsVisible) && input.IsVisible)
                        ui.Dispatch(Invalidate); // Before the transition's queued scroll, without a delay.
                };
                input.PropertyChanged += handler;
                try { await ClickAsync("change"); }
                finally { input.PropertyChanged -= handler; }
                Require(requests.Count == before && scroll.ScrollY == 735,
                    "Queued reward scroll survived invalidation: " + change);
                if (change == "departure") Admit();
                if (change == "page") { await navigationChange; await navigation.PopAsync(animated: false); Admit(); }
                if (change == "content") page.Content = scroll;
            }

            Offset();
            detachDuringScroll = true;
            await ClickAsync("preview");
            detachDuringScroll = false;
            // Complete the retired native request only after its observation has
            // canceled; it must not affect a subsequent appearance.
            controller.SendScrollFinished();
            Admit();
            Offset();
            int savedRequests = requests.Count + 1;
            await ClickAsync("confirm");
            AtTop(savedRequests, "saved-section");
            Require(model.CanContinue && Visible("receipt") && !Visible("input-section") && !Visible("review-section"),
                "Saved reward receipt is not the visible reward phase.");
            var saved = new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!;
            MinimalRender(page);
            await ui.DrainDispatchedAsyncVoidAsync();
            Require(requests.Count == savedRequests
                && saved.Document.AuxiliaryState.CharacterAfterRunRewardReceipts?.Count == 1,
                "Rendering the saved viewport scrolled again or duplicated the reward.");
            RequireSameRewardDocument(saved, new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!);
            ui.AssertHealthy();
        }
        finally { Depart(); }
        Console.WriteLine("PASS reward viewport transitions, unchanged entry/render and stale/detached async scroll rejection (managed MAUI)");
    }

    private static async Task NativeRewardWizardStagesAsync(string contentRoot, IssuedPageUiContext ui)
    {
        await using var runtime = new NativeRewardRuntime(contentRoot);
        await runtime.LoadRunnerAsync();
        var store = new FileWorkspaceStore(runtime.StateDirectory);
        var original = store.Get(runtime.Id).Value!;
        var model = runtime.Coordinator.CreateAfterRunRewardModel(new DateTime(2026, 9, 7, 12, 0, 0), runtime.Owner);
        await model.InitializeAsync();
        Task pending = Task.CompletedTask;
        TaskCompletionSource? planning = null;
        int done = 0, plans = 0, proposals = 0, reputations = 0;
        var view = new Sr5AfterRunRewardView(model, action => pending = action(),
            () => { done++; return Task.CompletedTask; },
            _ => { proposals++; return Task.CompletedTask; },
            _ => { plans++; return planning?.Task ?? Task.CompletedTask; },
            _ => { reputations++; return Task.CompletedTask; });
        using var firstLifetime = new CancellationTokenSource();
        using var currentLifetime = new CancellationTokenSource();
        using var returnedLifetime = new CancellationTokenSource();
        view.SetLifetime(firstLifetime.Token);


        var dateInput = RewardElement<DatePicker>(view, "sr5-reward-date");
        var timeInput = RewardElement<TimePicker>(view, "sr5-reward-time");
        var noAwardInput = RewardElement<CheckBox>(view, "sr5-reward-no-award");
        var historyInput = RewardElement<Picker>(view, "sr5-reward-history");
        foreach (View field in new View[] { dateInput, timeInput, noAwardInput, historyInput })
        {
            Require(field.MinimumHeightRequest >= 48, $"Reward touch target is too short: {field.AutomationId}");
            Require(field.HeightRequest < 0, $"Reward field cannot grow: {field.AutomationId}");
        }
        Require(noAwardInput.MinimumWidthRequest >= 48, "No-reward checkbox is too narrow.");
        Require(dateInput.Date == model.Draft.Date && timeInput.Time == model.Draft.Time,
            "Reward date or time changed during presentation.");
        Console.WriteLine("PASS four real MAUI reward controls meet the touch minimum and preserve the draft.");

        Button Button(string id) => RewardElement<Button>(view, id);
        bool Visible(string id) => MinimalVisible(view).Any(item => item.AutomationId == id);
        void Stages(bool input, bool review, bool saved)
        {
            Require(Visible("sr5-reward-input-section") == input
                && Visible("sr5-reward-review-section") == review
                && Visible("sr5-reward-saved-section") == saved,
                $"Reward stages differ: expected input={input}, review={review}, saved={saved}.");
            if (!input)
                Require(!MinimalVisible(view).Any(item => item is Entry or Microsoft.Maui.Controls.Editor or DatePicker or TimePicker or CheckBox),
                    "A completed or retained reward stage still exposes its input form.");
        }
        async Task ClickAsync(string id)
        {
            var button = Button(id);
            Require(Visible(id) && button.IsEnabled, "Reward action is not visibly available: " + id);
            await ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked());
            await pending;
            await ui.DrainDispatchedAsyncVoidAsync();
        }
        async Task RetainedClickAsync(Button button)
        {
            // Deliver the registered handler even if the old control has since
            // become hidden/disabled; do not enable it or call private actions.
            await ui.BeginAsyncVoid(() => RewardPropagateClick(button));
            await pending;
            await ui.DrainDispatchedAsyncVoidAsync();
        }

        Stages(input: true, review: false, saved: false);
        Require(!Visible("sr5-reward-options") && !Visible("sr5-reward-options-toggle"),
            "An uncommitted reward exposes saved-result continuations.");
        RewardElement<Entry>(view, "sr5-reward-karma").Text = "8";
        RewardElement<Entry>(view, "sr5-reward-nuyen").Text = "12500";
        RewardElement<Microsoft.Maui.Controls.Editor>(view, "sr5-reward-reason").Text = "Native wizard reward";
        await ClickAsync("sr5-reward-preview");
        Stages(input: false, review: true, saved: false);
        Require(model.CanConfirm && Button("sr5-reward-change").IsEnabled,
            "An exact uncommitted review cannot return to its inputs.");
        var reviewed = model.Review;
        var draft = model.Draft;
        Guid operationId = model.OperationId, rewardId = model.RewardId;
        var retainedConfirm = Button("sr5-reward-confirm");
        var retainedChange = Button("sr5-reward-change");
        RequireSameRewardDocument(original, store.Get(runtime.Id).Value!);

        firstLifetime.Cancel();
        view.SetLifetime(firstLifetime.Token);
        await RetainedClickAsync(retainedChange);
        Require(ReferenceEquals(model.Review, reviewed) && model.Draft == draft && !model.HasRetainedIntent,
            "A departed Change callback altered the reviewed reward.");
        view.SetLifetime(currentLifetime.Token);
        view.Refresh();
        await ClickAsync("sr5-reward-change");
        Stages(input: true, review: false, saved: false);
        Require(model.Review is null && !model.CanConfirm && model.CanEdit
            && model.Draft == draft && model.OperationId == operationId && model.RewardId == rewardId
            && !model.HasRetainedIntent && model.Checkpoint is null,
            "Change must retire only the uncommitted preview, preserving draft and operation identities.");
        await RetainedClickAsync(retainedConfirm);
        Require(!model.HasRetainedIntent && model.Checkpoint is null,
            "A retained Confirm accepted the discarded review.");
        RequireSameRewardDocument(original, store.Get(runtime.Id).Value!);

        RewardElement<Entry>(view, "sr5-reward-karma").Text = "9";
        await ClickAsync("sr5-reward-preview");
        Stages(input: false, review: true, saved: false);
        Require(model.CanConfirm && !ReferenceEquals(model.Review, reviewed)
            && model.Review!.Preview.Command.KarmaAmount == 9,
            "Re-review retained the old reward amount or preview.");
        await ClickAsync("sr5-reward-confirm");
        Stages(input: false, review: false, saved: true);
        Require(model.CanContinue && model.Handoff!.Snapshot.AvailableKarma == 39
            && model.Handoff.Snapshot.AvailableNuyen == 13500,
            "The actual Confirm handler did not save and reload the revised reward.");
        var saved = store.Get(runtime.Id).Value!;
        Require(saved.ContentRevision == original.ContentRevision + 1 && saved.SavedRevision == saved.ContentRevision
            && saved.Document.AuxiliaryState.CharacterAfterRunRewardReceipts?.Count == 1,
            "The revised reward did not produce exactly one saved successor and receipt.");
        var checkpoint = model.Checkpoint;
        Require(!Visible("sr5-reward-options") && Visible("sr5-reward-done")
            && Visible("sr5-reward-options-toggle")
            && !Visible("sr5-reward-downtime") && !Visible("sr5-reward-reputation")
            && !Visible("sr5-reward-consequences"),
            "Saved reward should show its primary completion action and initially folded optional actions.");
        await RetainedClickAsync(retainedConfirm);
        await RetainedClickAsync(retainedChange);
        Require(ReferenceEquals(model.Checkpoint, checkpoint) && model.HasRetainedIntent && !model.CanEdit,
            "Old Change/Confirm callbacks replaced or unlocked the committed reward.");
        RequireSameRewardDocument(saved, store.Get(runtime.Id).Value!);

        await RetainedClickAsync(Button("sr5-reward-downtime"));
        Require(plans == 0, "A hidden optional continuation ran before expansion.");
        await ClickAsync("sr5-reward-options-toggle");
        Require(Visible("sr5-reward-options") && Visible("sr5-reward-downtime")
            && Visible("sr5-reward-reputation") && Visible("sr5-reward-consequences"),
            "Further actions did not disclose the available saved-result continuations.");
        view.Refresh();
        Require(Visible("sr5-reward-options"), "An unchanged render unexpectedly folded the chosen continuation panel.");

        planning = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task navigation = ui.BeginAsyncVoid(() => ((IButtonController)Button("sr5-reward-downtime")).SendClicked());
        try
        {
            Require(plans == 1 && !navigation.IsCompleted && !pending.IsCompleted
                && Visible("sr5-reward-options") && !Button("sr5-reward-downtime").IsEnabled
                && !Button("sr5-reward-options-toggle").IsEnabled && !Button("sr5-reward-done").IsEnabled,
                "Awaited continuation did not preserve disclosure while rejecting overlapping actions.");
            // Keep the original pending callback as the UI pump's completion
            // owner. These overlapping handlers must reject synchronously.
            int starts = ui.AsyncVoidStarts;
            RewardPropagateClick(Button("sr5-reward-options-toggle"));
            Require(pending.IsCompletedSuccessfully, "Busy disclosure did not reject synchronously.");
            RewardPropagateClick(Button("sr5-reward-consequences"));
            Require(pending.IsCompletedSuccessfully, "Busy consequences did not reject synchronously.");
            RewardPropagateClick(Button("sr5-reward-done"));
            Require(pending.IsCompletedSuccessfully && ui.AsyncVoidStarts == starts + 3,
                "Busy completion did not reject through the actual handlers.");
            Require(Visible("sr5-reward-options") && plans == 1 && proposals == 0 && done == 0,
                "Busy callbacks changed disclosure or entered another continuation.");
        }
        finally
        {
            planning.TrySetResult();
            await navigation;
            await ui.DrainDispatchedAsyncVoidAsync();
        }
        Require(Button("sr5-reward-downtime").IsEnabled && Visible("sr5-reward-options"),
            "Joined continuation did not restore its existing saved-result controls.");

        var handoff = model.Handoff;
        await model.RecoverAsync();
        view.Refresh();
        Require(model.CanContinue && !ReferenceEquals(model.Handoff, handoff) && !Visible("sr5-reward-options"),
            "A replaced saved-result handoff inherited the prior expanded options.");
        RequireSameRewardDocument(saved, store.Get(runtime.Id).Value!);
        await ClickAsync("sr5-reward-options-toggle");
        currentLifetime.Cancel();
        view.SetLifetime(currentLifetime.Token);
        Require(!Visible("sr5-reward-options"), "A departed appearance retained its expanded optional actions.");
        await RetainedClickAsync(Button("sr5-reward-downtime"));
        await RetainedClickAsync(Button("sr5-reward-options-toggle"));
        await RetainedClickAsync(Button("sr5-reward-done"));
        Require(plans == 1 && proposals == 0 && reputations == 0 && done == 0 && !Visible("sr5-reward-options"),
            "A canceled appearance navigated, completed or reopened optional actions.");
        view.SetLifetime(returnedLifetime.Token);
        view.Refresh();
        Stages(input: false, review: false, saved: true);
        Require(!Visible("sr5-reward-options"), "A new appearance inherited the old expanded panel.");
        await ClickAsync("sr5-reward-done");
        Require(done == 1 && plans == 1 && proposals == 0 && reputations == 0,
            "Primary Done did not finish exactly once without entering an optional destination.");
        RequireSameRewardDocument(saved, store.Get(runtime.Id).Value!);
        Console.WriteLine("PASS actual reward view buttons: staged input/review/saved, safe Change, fresh amount, one receipt, folded continuations, busy and departed callbacks");
    }

    private static async Task NativeRewardLostCommitResponseRecoversAfterRestartAsync(string contentRoot,
        IssuedPageUiContext ui)
    {
        string directory = Directory.CreateTempSubdirectory("chummer-reward-lost-response-").FullName;
        var preferences = new RuntimePreferences();
        preferences.Set("sr5.career.owner.v1", OwnerId.ToString("D"));
        RewardDoneService? firstService = null, recoveredService = null;

        async Task<(NavigationPage Navigation, Sr5AfterRunRewardWizardPage Page, PhoneTablePage Table)> OpenAsync(
            NativeRewardRuntime runtime, Sr5AfterRunRewardPhoneModel model)
        {
            var table = new PhoneTablePage(runtime.Coordinator);
            var navigation = new NavigationPage(table);
            var page = new Sr5AfterRunRewardWizardPage(runtime.Coordinator, model);
            await navigation.PushAsync(page, animated: false);
            await ui.DrainDispatchedAsyncVoidAsync();
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
            await ui.DrainDispatchedAsyncVoidAsync();
            return (navigation, page, table);
        }
        async Task ClickAsync(Sr5AfterRunRewardWizardPage page, string action)
        {
            var button = RewardElement<Button>(RewardPageView(page), "sr5-reward-" + action);
            Require(button.IsVisible && button.IsEnabled, "Reward action unavailable: " + action);
            await ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked());
            await ui.DrainDispatchedAsyncVoidAsync();
        }

        try
        {
            Sr5AfterRunRewardCheckpoint original;
            WorkspaceStoredDocument saved;
            await using (var runtime = new NativeRewardRuntime(contentRoot, governedConsequences: true,
                retainedStateDirectory: directory, preferenceStore: preferences,
                rewardDecorator: inner => firstService = new RewardDoneService(inner, loseCommitResponse: true)))
            {
                await runtime.Coordinator.InitializeAsync();
                await runtime.LoadRunnerAsync();
                var model = runtime.Coordinator.CreateAfterRunRewardModel(new DateTime(2026, 9, 7), runtime.Owner);
                var flow = await OpenAsync(runtime, model);
                try
                {
                    var view = RewardPageView(flow.Page);
                    RewardElement<Entry>(view, "sr5-reward-karma").Text = "8";
                    RewardElement<Entry>(view, "sr5-reward-nuyen").Text = "12500";
                    RewardElement<Microsoft.Maui.Controls.Editor>(view, "sr5-reward-reason").Text = "Lost reward reply";
                    await ClickAsync(flow.Page, "preview");
                    await ClickAsync(flow.Page, "confirm");
                    original = model.Checkpoint ?? throw new InvalidOperationException("Missing original reward intent.");
                    Require(firstService!.CommitCalls == 1 && original.Phase == Sr5AfterRunRewardCheckpointPhase.Applying
                        && model.HasRetainedIntent && model.CanRecover && !model.CanConfirm && !model.CanContinue
                        && original.OwnerId == runtime.Owner.CurrentOwnerId && original.Command.WorkspaceId == runtime.Id
                        && original.Command.OperationId == model.OperationId
                        && CharacterAfterRunRewardProjector.CanonicalEquals(original.Command, firstService.CommittedCommand!),
                        "A lost real Commit response must retain the exact Applying command before receipt acknowledgement.");
                    saved = new FileWorkspaceStore(directory).Get(runtime.Id).Value!;
                    Require(saved.ContentRevision == 2 && saved.SavedRevision == 2
                        && saved.Document.AuxiliaryState.CharacterAfterRunRewardReceipts?.Count == 1,
                        "Core must have saved exactly one reward before its response was lost.");
                }
                finally
                {
                    IssuedPageLifecycle(flow.Page, "OnDisappearing");
                    await ui.DrainDispatchedAsyncVoidAsync();
                }
            }

            // Recreate the client, presenter, coordinator and page over the retained files/preferences.
            await using var reopened = new NativeRewardRuntime(contentRoot, governedConsequences: true,
                retainedStateDirectory: directory, preferenceStore: preferences,
                rewardDecorator: inner => recoveredService = new RewardDoneService(inner));
            await reopened.Coordinator.InitializeAsync();
            reopened.Id = original.Command.WorkspaceId;
            await reopened.Presenter.LoadAsync(reopened.Id, default);
            var recovered = await reopened.Coordinator.PrepareAfterRunRewardEntryAsync(allowNewReward: false)
                ?? throw new InvalidOperationException("Restart lost the pending reward entry.");
            var recovery = await OpenAsync(reopened, recovered);
            try
            {
                void SameIntent()
                {
                    Require(recovered.OperationId == original.Command.OperationId
                        && recovered.Checkpoint is { } checkpoint && checkpoint.OwnerId == original.OwnerId
                        && checkpoint.CommandDigest == original.CommandDigest
                        && CharacterAfterRunRewardProjector.CanonicalEquals(checkpoint.Command, original.Command)
                        && firstService!.CommitCalls == 1 && recoveredService!.CommitCalls == 0,
                        "Restart/recovery/Done replaced the original identity or dispatched a second Commit.");
                    RequireSameRewardDocument(saved, new FileWorkspaceStore(directory).Get(reopened.Id).Value!);
                }
                SameIntent();
                Require(recovered.Checkpoint!.Phase == Sr5AfterRunRewardCheckpointPhase.Applying
                    && recovered.CanRecover && !recovered.CanContinue && recoveredService!.Lookups.Count == 0,
                    "Reopening must retain Applying and wait for explicit receipt recovery.");
                var retry = RewardElement<Button>(RewardPageView(recovery.Page), "sr5-reward-retry");
                await ClickAsync(recovery.Page, "recover");
                Require(recovered.CanContinue && recovered.Checkpoint!.Phase == Sr5AfterRunRewardCheckpointPhase.Applied
                    && recovered.Handoff?.Snapshot is { AvailableKarma: 38, AvailableNuyen: 13500 }
                    && reopened.Presenter.State.Progress?.Karma == 38 && reopened.Presenter.State.SavedRevision == 2
                    && reopened.Shell.State.ActiveWorkspaceId == reopened.Id
                    && recoveredService!.Lookups.Count > 0 && recoveredService.Lookups.All(lookup =>
                        lookup.WorkspaceId == original.Command.WorkspaceId
                        && lookup.OperationId == original.Command.OperationId && lookup.Digest == original.CommandDigest),
                    "The actual recovery control must look up the original receipt and reload its exact saved balances.");
                Require(!recovered.CanRetry && (!retry.IsVisible || !retry.IsEnabled),
                    "An acknowledged reward must not offer an explicit retry.");
                // Deliver a retained Retry handler without granting permission or enabling its control.
                await ui.BeginAsyncVoid(() => RewardPropagateClick(retry));
                await ui.DrainDispatchedAsyncVoidAsync();
                SameIntent();
                await ClickAsync(recovery.Page, "done");
                Require(recovery.Navigation.CurrentPage is BuildPage career && career.UsesCoordinator(reopened.Coordinator)
                    && recovery.Navigation.Navigation.NavigationStack.SequenceEqual(new Page[] { recovery.Table, career }),
                    "Recovered lost-response Done must retire the reward page and open Career from Table.");
                SameIntent();
                Console.WriteLine("PASS lost real reward Commit response: cold host recovery, original identity, one receipt/credit, denied retry and Career Done");
            }
            finally
            {
                IssuedPageLifecycle(recovery.Page, "OnDisappearing");
                await ui.DrainDispatchedAsyncVoidAsync();
            }
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    private static async Task NativeRewardDoneReturnsToCareerAsync(string contentRoot, IssuedPageUiContext ui)
    {
        RewardDoneService? service = null;
        await using var runtime = new NativeRewardRuntime(contentRoot,
            rewardDecorator: inner => service = new RewardDoneService(inner));
        var probe = service ?? throw new InvalidOperationException("SETUP: reward service decorator unavailable.");
        await runtime.LoadRunnerAsync();
        var workspaceId = runtime.Id;
        var owner = new RewardDoneOwner(runtime.Owner.CurrentOwnerId);
        var model = runtime.Coordinator.CreateAfterRunRewardModel(new DateTime(2026, 9, 7), owner);
        await model.InitializeAsync();
        Require(model.UpdateDraft(model.Draft with { Karma = "8", Nuyen = "12500", Reason = "Reward Done routing" }),
            "SETUP: reward draft unavailable.");
        await model.PreviewAsync(CultureInfo.InvariantCulture);
        Require(model.CanConfirm, "SETUP: reward preview unavailable.");
        var pages = new List<Sr5AfterRunRewardWizardPage>();

        Sr5AfterRunRewardView View(Sr5AfterRunRewardWizardPage page)
            => (Sr5AfterRunRewardView)typeof(Sr5AfterRunRewardWizardPage)
                .GetField("_view", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!;
        async Task<(NavigationPage Navigation, Sr5AfterRunRewardWizardPage Page)> OpenAsync(Page? origin,
            bool appeared = true)
        {
            var page = new Sr5AfterRunRewardWizardPage(runtime.Coordinator, model);
            pages.Add(page);
            var navigation = new NavigationPage(origin ?? page);
            if (origin is not null) await navigation.PushAsync(page, animated: false);
            await ui.DrainDispatchedAsyncVoidAsync();
            // Managed appearance authority only; this does not assert Android
            // handler attachment or OS lifecycle behavior.
            if (appeared)
            {
                var lifetime = new CancellationTokenSource();
                typeof(Sr5AfterRunRewardWizardPage).GetField("_lifetime", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .SetValue(page, lifetime);
                View(page).SetLifetime(lifetime.Token);
            }
            return (navigation, page);
        }
        async Task ClickAsync(Sr5AfterRunRewardWizardPage page, string action, bool retained = false)
        {
            var button = RewardElement<Button>(View(page), "sr5-reward-" + action);
            if (!retained) Require(button.IsVisible && button.IsEnabled, "Reward action unavailable: " + action);
            await ui.BeginAsyncVoid(() =>
            {
                if (retained) RewardPropagateClick(button);
                else ((IButtonController)button).SendClicked();
            });
            await ui.DrainDispatchedAsyncVoidAsync();
        }
        async Task DeniedAsync((NavigationPage Navigation, Sr5AfterRunRewardWizardPage Page) flow, string scenario)
        {
            var stack = flow.Navigation.Navigation.NavigationStack.ToArray();
            var modals = flow.Navigation.Navigation.ModalStack.ToArray();
            await ClickAsync(flow.Page, "done", retained: true);
            Require(flow.Navigation.Navigation.NavigationStack.SequenceEqual(stack)
                && flow.Navigation.Navigation.ModalStack.SequenceEqual(modals), scenario + " changed navigation.");
        }

        try
        {
            var table = new PhoneTablePage(runtime.Coordinator);
            var flow = await OpenAsync(table);
            var store = new FileWorkspaceStore(runtime.StateDirectory);
            var original = store.Get(workspaceId).Value!;
            var originalDraft = model.Draft;
            var originalReview = model.Review;
            var originalOperation = model.OperationId;
            var originalReward = model.RewardId;
            var originalCheckpoint = model.Checkpoint;
            var originalHandoff = model.Handoff;
            var admittedLifetime = (CancellationTokenSource)typeof(Sr5AfterRunRewardWizardPage)
                .GetField("_lifetime", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(flow.Page)!;
            var retainedConfirm = RewardElement<Button>(View(flow.Page), "sr5-reward-confirm");
            Require(retainedConfirm.IsVisible && retainedConfirm.IsEnabled,
                "SETUP: real Confirm handler unavailable before navigation cover.");
            async Task DeniedConfirmationAsync(string scenario)
            {
                Require(!admittedLifetime.IsCancellationRequested && ReferenceEquals(admittedLifetime,
                        typeof(Sr5AfterRunRewardWizardPage).GetField("_lifetime", BindingFlags.Instance | BindingFlags.NonPublic)!
                            .GetValue(flow.Page)),
                    "SETUP: navigation cover must preserve the admitted lifetime: " + scenario);
                var stack = flow.Navigation.Navigation.NavigationStack.ToArray();
                var modals = flow.Navigation.Navigation.ModalStack.ToArray();
                await ui.BeginAsyncVoid(() => RewardPropagateClick(retainedConfirm));
                await ui.DrainDispatchedAsyncVoidAsync();
                Require(probe.CommitCalls == 0 && probe.Lookups.Count == 0 && runtime.Settings.RejectedWrites == 0,
                    scenario + " dispatched reward work or attempted a presenter write.");
                Require(model.CanConfirm && !model.HasRetainedIntent && model.Draft == originalDraft
                    && ReferenceEquals(model.Review, originalReview) && model.OperationId == originalOperation
                    && model.RewardId == originalReward && ReferenceEquals(model.Checkpoint, originalCheckpoint)
                    && ReferenceEquals(model.Handoff, originalHandoff),
                    scenario + " replaced the original review or reward operation.");
                Require(flow.Navigation.Navigation.NavigationStack.SequenceEqual(stack)
                    && flow.Navigation.Navigation.ModalStack.SequenceEqual(modals), scenario + " changed navigation.");
                RequireSameRewardDocument(original, store.Get(workspaceId).Value!);
            }
            runtime.Settings.FailSelectedWorkspaceWrite = true;
            try
            {
                await flow.Navigation.Navigation.PushModalAsync(new ContentPage(), animated: false);
                await DeniedConfirmationAsync("Modal-covered retained Confirm");
                await flow.Navigation.Navigation.PopModalAsync(animated: false);
                await flow.Navigation.PushAsync(new ContentPage(), animated: false);
                await DeniedConfirmationAsync("Stack-covered retained Confirm");
                await flow.Navigation.PopAsync(animated: false);
                await ClickAsync(flow.Page, "confirm");
            }
            finally { runtime.Settings.FailSelectedWorkspaceWrite = false; }
            Require(model.Status == Sr5AfterRunRewardPhoneStatus.RefreshRequired && !model.CanContinue
                && model.Checkpoint?.Phase == Sr5AfterRunRewardCheckpointPhase.Applied && probe.CommitCalls == 1
                && runtime.Settings.RejectedWrites == 1 && model.OperationId == originalOperation
                && model.RewardId == originalReward,
                "SETUP: real reward must be committed with its presenter refresh interrupted.");
            var saved = store.Get(runtime.Id).Value!;
            var operation = model.OperationId;
            var digest = model.Checkpoint!.CommandDigest;
            await DeniedAsync(flow, "Unrecovered saved result");
            await ClickAsync(flow.Page, "recover");
            Require(model.CanContinue && probe.CommitCalls == 1, "Recovery did not verify the original reward read-only.");
            var checkpoint = model.Checkpoint;
            void Unchanged()
            {
                Require(probe.CommitCalls == 1 && model.OperationId == operation
                    && model.Checkpoint!.CommandDigest == digest && ReferenceEquals(model.Checkpoint, checkpoint),
                    "Done dispatched again or replaced the recovered operation/checkpoint.");
                RequireSameRewardDocument(saved, store.Get(workspaceId).Value!);
            }

            await ClickAsync(flow.Page, "done");
            Require(flow.Navigation.CurrentPage is BuildPage career && career.UsesCoordinator(runtime.Coordinator)
                && flow.Navigation.Navigation.NavigationStack.SequenceEqual(new Page[] { table, career }),
                "Recovered reward Done must open the real Career destination and retire the wizard.");
            await DeniedAsync(flow, "Repeated Done");
            await flow.Navigation.PopAsync(animated: false);
            Require(ReferenceEquals(flow.Navigation.CurrentPage, table)
                && flow.Navigation.Navigation.NavigationStack.SequenceEqual(new Page[] { table }),
                "Back from Career returned to the completed reward or lost Table.");
            Unchanged();

            foreach (Page? origin in new Page?[] { null, new BuildPage(runtime.Coordinator), new Sr5CareerWizardPage(runtime.Coordinator) })
            {
                var direct = await OpenAsync(origin);
                await ClickAsync(direct.Page, "done");
                Require(direct.Navigation.Navigation.NavigationStack.Count == 1
                    && (origin is null ? direct.Navigation.CurrentPage is BuildPage
                        : ReferenceEquals(direct.Navigation.CurrentPage, origin)),
                    "Done failed to replace a standalone root or reuse the adjacent Career page.");
                await DeniedAsync(direct, "Repeated direct/root Done");
                Unchanged();
            }

            var unopened = await OpenAsync(new PhoneTablePage(runtime.Coordinator), appeared: false);
            await DeniedAsync(unopened, "Unappeared Done");
            var departed = await OpenAsync(new PhoneTablePage(runtime.Coordinator));
            IssuedPageLifecycle(departed.Page, "OnDisappearing");
            await DeniedAsync(departed, "Departed Done");
            var covered = await OpenAsync(new PhoneTablePage(runtime.Coordinator));
            await covered.Navigation.PushAsync(new ContentPage(), animated: false);
            await DeniedAsync(covered, "Covered Done");
            var modal = await OpenAsync(new PhoneTablePage(runtime.Coordinator));
            await modal.Navigation.Navigation.PushModalAsync(new ContentPage(), animated: false);
            await DeniedAsync(modal, "Modal-covered Done");
            await modal.Navigation.Navigation.PopModalAsync(animated: false);
            var stale = await OpenAsync(new PhoneTablePage(runtime.Coordinator));
            owner.CurrentOwnerId = Guid.NewGuid();
            Require(!model.CanContinue, "SETUP: owner switch retained continuation authority.");
            await DeniedAsync(stale, "Changed owner Done");
            owner.CurrentOwnerId = runtime.Owner.CurrentOwnerId;
            Unchanged();
            await runtime.LoadRunnerAsync(); // A different actual selected workspace retires this handoff.
            Require(!model.CanContinue, "SETUP: selection switch retained continuation authority.");
            await DeniedAsync(stale, "Changed runner Done");
            Unchanged();
            Console.WriteLine("PASS actual reward Done: retained Confirm refused under modal/stack cover, recovered Table-to-Career, safe Back, adjacent Career/root, stale/departed/covered/modal/repeated refusal, one Core commit and retained operation");
        }
        finally
        {
            foreach (var page in pages) IssuedPageLifecycle(page, "OnDisappearing");
            await ui.DrainDispatchedAsyncVoidAsync();
        }
    }

    private sealed class RewardDoneOwner(Guid ownerId) : ISr5CareerCheckpointOwnerAuthority
    {
        public Guid CurrentOwnerId { get; set; } = ownerId;
    }

    private sealed class RewardDoneService(ICharacterAfterRunRewardService inner, bool loseCommitResponse = false)
        : ICharacterAfterRunRewardService
    {
        internal int CommitCalls;
        internal Action? BeforeLookup;
        internal CharacterAfterRunRewardCommand? CommittedCommand;
        internal readonly List<(CharacterWorkspaceId WorkspaceId, Guid OperationId, string Digest)> Lookups = [];
        public CharacterAfterRunRewardReadResult Read(CharacterWorkspaceId id) => inner.Read(id);
        public CharacterAfterRunRewardPreviewResult Preview(CharacterAfterRunRewardPreviewRequest request) => inner.Preview(request);
        public CharacterAfterRunRewardResult Commit(CharacterAfterRunRewardCommand command, CancellationToken token = default)
        {
            Interlocked.Increment(ref CommitCalls);
            CommittedCommand = command;
            var result = inner.Commit(command, token);
            if (loseCommitResponse && result.Outcome == CharacterAfterRunRewardOutcome.Applied && result.Receipt is not null)
                throw new IOException("Reward response lost after Core commit.");
            return result;
        }
        public CharacterAfterRunRewardResult Lookup(CharacterWorkspaceId id, Guid operation, string digest)
        {
            BeforeLookup?.Invoke();
            Lookups.Add((id, operation, digest));
            return inner.Lookup(id, operation, digest);
        }
    }

    private static async Task NativeRewardStaleReviewCanChangeAsync(string contentRoot, IssuedPageUiContext ui)
    {
        await using var runtime = new NativeRewardRuntime(contentRoot);
        await runtime.LoadRunnerAsync();
        var model = await runtime.PrepareRewardAsync();
        var draft = model.Draft;
        var oldReview = model.Review;
        Guid operationId = model.OperationId, rewardId = model.RewardId;
        Task pending = Task.CompletedTask;
        var view = new Sr5AfterRunRewardView(model, action => pending = action(),
            () => throw new InvalidOperationException("An uncommitted stale review invoked Done."));

        // Advance the same runner through a second, real Core-owned reward.
        // This is not an injected revision or replacement of the UI's model.
        var unrelatedReward = await runtime.PrepareRewardAsync();
        await unrelatedReward.ConfirmAsync();
        var store = new FileWorkspaceStore(runtime.StateDirectory);
        var advanced = store.Get(runtime.Id).Value!;
        view.Refresh();
        Require(model.CanEdit && !model.CanConfirm && advanced.SavedRevision == oldReview!.Runner.SavedRevision + 1,
            "Fixture failed to produce a same-selection stale reward preview.");
        var change = RewardElement<Button>(view, "sr5-reward-change");
        var confirm = RewardElement<Button>(view, "sr5-reward-confirm");
        Require(MinimalVisible(view).Contains(change) && change.IsEnabled && !confirm.IsEnabled,
            "A stale same-runner preview cannot be saved but must still allow Change.");
        await ui.BeginAsyncVoid(() => RewardPropagateClick(confirm));
        await pending;
        Require(ReferenceEquals(model.Review, oldReview) && !model.HasRetainedIntent,
            "A stale confirmation consumed or replaced the uncommitted preview.");
        await ui.BeginAsyncVoid(() => ((IButtonController)change).SendClicked());
        await pending;
        Require(model.Review is null && model.CanEdit && !model.CanConfirm && model.Draft == draft
            && model.OperationId == operationId && model.RewardId == rewardId && !model.HasRetainedIntent
            && MinimalVisible(view).Any(item => item.AutomationId == "sr5-reward-input-section"),
            "Changing a stale preview lost its draft/identity or failed to reopen the inputs.");
        RequireSameRewardDocument(advanced, store.Get(runtime.Id).Value!);
        var preview = RewardElement<Button>(view, "sr5-reward-preview");
        await ui.BeginAsyncVoid(() => ((IButtonController)preview).SendClicked());
        await pending;
        await ui.DrainDispatchedAsyncVoidAsync();
        Require(model.CanConfirm && model.Review!.Runner.SavedRevision == advanced.SavedRevision
            && !ReferenceEquals(model.Review, oldReview) && model.OperationId == operationId,
            "A changed stale preview did not require a fresh current-revision review.");
        RequireSameRewardDocument(advanced, store.Get(runtime.Id).Value!);
        Console.WriteLine("PASS same-runner saved-revision change: stale Confirm denied, Change preserves draft/IDs/files, fresh review required");
    }

    private static IEnumerable<View> RewardElements(IView view)
    {
        if (view is View control) yield return control;
        if (view is Layout layout)
            foreach (var child in layout.Children)
                foreach (var nested in RewardElements(child)) yield return nested;
        if (view is ContentView { Content: { } content })
            foreach (var nested in RewardElements(content)) yield return nested;
    }

    private static Sr5AfterRunRewardView RewardPageView(Sr5AfterRunRewardWizardPage page)
        => LogicalElements(page).OfType<Sr5AfterRunRewardView>().Single();

    private static T RewardElement<T>(Sr5AfterRunRewardView view, string automationId) where T : View
        => RewardElements(view).OfType<T>().Single(control => control.AutomationId == automationId);

    private static void RewardPropagateClick(Button button)
        => typeof(Button).Assembly.GetType("Microsoft.Maui.Controls.Internals.IButtonElement", throwOnError: true)!
            .GetMethod("PropagateUpClicked")!.Invoke(button, null);

    private static async Task ShowSavedRewardOptionsAsync(
        Sr5AfterRunRewardWizardPage page, IssuedPageUiContext ui)
    {
        // A newly constructed page keeps its taps cancelled until it appears.
        await ui.DrainDispatchedAsyncVoidAsync();
        await ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
        await ui.DrainDispatchedAsyncVoidAsync();
        var view = RewardPageView(page);
        var button = RewardElement<Button>(view, "sr5-reward-options-toggle");
        Require(button.IsVisible && button.IsEnabled, "Saved reward has no further-actions button.");
        await ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked());
        await ui.DrainDispatchedAsyncVoidAsync();
        Require(RewardElement<View>(view, "sr5-reward-options").IsVisible,
            "The live reward page did not expand its saved-result panel.");
    }

    private static async Task ExpandRewardOptionsAsync(Sr5AfterRunRewardView view)
    {
        var button = RewardElement<Button>(view, "sr5-reward-options-toggle");
        Require(button.IsVisible && button.IsEnabled, "Saved reward has no available further-actions disclosure.");
        ((IButtonController)button).SendClicked();
        // Expansion has no awaited provider/navigation work, but its actual
        // callback must have synchronously disclosed the retained saved result.
        Require(RewardElement<View>(view, "sr5-reward-options").IsVisible,
            "The actual further-actions button did not expand its saved-result panel.");
        await Task.CompletedTask;
    }

    public static async Task RunNativeRuntimeCasesAsync(string contentRoot)
    {
        if (!Path.IsPathFullyQualified(contentRoot) || !Directory.Exists(Path.Combine(contentRoot, "data")))
            throw new ArgumentException("Supply an explicit Core directory containing data/.", nameof(contentRoot));
        await NativeRewardCommitReloadsRealPresenterAndShellAsync(contentRoot);
        await NativeAfterRunPendingTransferRestartAsync(contentRoot);
        await NativeRewardRefreshFailureRecoversWithoutCreditAsync(contentRoot, cancel: false);
        await NativeRewardRefreshFailureRecoversWithoutCreditAsync(contentRoot, cancel: true);
        await NativeRewardConsequencesContinuationIsReadOnlyAsync(contentRoot);
        await NativeRewardGovernedConsequencesPersistOnceAsync(contentRoot);
        await NativeRewardDowntimePlansWithoutRecreditAsync(contentRoot);
        Console.WriteLine("PASS 7 actual native/runtime/file-store integration cases");
        await RunRewardCalendarReceiptFencesAsync(contentRoot);
        await RunNativeReputationCasesAsync(contentRoot);
    }

    public static async Task RunNativeReputationCasesAsync(string contentRoot)
    {
        await NativeReputationContinuationPersistsAndReturnsAsync(contentRoot);
        await NativeReputationEntryLifecycleFencesAsync(contentRoot);
        await NativeReputationRefreshInterruptionRecoversAsync(contentRoot, cancel: false);
        await NativeReputationRefreshInterruptionRecoversAsync(contentRoot, cancel: true);
        await NativeReputationOverlappingAppearancesAsync(contentRoot);
        Console.WriteLine("PASS 5 actual reputation/native/runtime/file-store integration cases");
    }

    private static async Task NativeRewardDowntimePlansWithoutRecreditAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(() => NativeRewardDowntimePlansOnUiAsync(contentRoot, ui));
    }

    private static async Task NativeRewardDowntimePlansOnUiAsync(string contentRoot, IssuedPageUiContext ui)
    {
        await using var runtime = new NativeRewardRuntime(contentRoot);
        await runtime.Coordinator.InitializeAsync();
        await runtime.LoadRunnerAsync();
        var reward = await runtime.PrepareRewardAsync();
        var page = new Sr5AfterRunRewardWizardPage(runtime.Coordinator, reward);
        var navigation = new NavigationPage(page);
        var view = RewardPageView(page);
        var button = RewardElement<Button>(view, "sr5-reward-downtime");
        Require(button is not null, "Saved rewards have no ordinary local Downtime planning continuation.");
        Require(!button!.IsEnabled && !button.IsVisible, "An uncommitted reward enabled Downtime continuation.");
        await ExpectConsequencesRejectedAsync(() => InvokeTokenPageActionAsync(page, "OpenDowntimeAsync", default));
        Require(navigation.Navigation.NavigationStack.Count == 1, "Unconfirmed continuation changed navigation.");
        await reward.ConfirmAsync();
        await ShowSavedRewardOptionsAsync(page, ui);
        Require(button.IsEnabled && button.IsVisible && reward.CanContinue, "Saved reward did not enable local planning.");
        var store = new FileWorkspaceStore(runtime.StateDirectory);
        var rewarded = store.Get(runtime.Id).Value!;
        using (var canceled = new CancellationTokenSource())
        {
            canceled.Cancel();
            await ExpectConsequencesRejectedAsync(() => InvokeTokenPageActionAsync(page, "OpenDowntimeAsync", canceled.Token), canceled: true);
            Require(navigation.Navigation.NavigationStack.Count == 1, "Canceled continuation pushed a calendar.");
        }
        await NativeRewardDowntimeClickGateAsync(reward);
        IssuedPageLifecycle(page, "OnDisappearing");
        var expiredEntry = new Sr5AfterRunRewardWizardPage(runtime.Coordinator, reward);
        var expiredNavigation = new NavigationPage(expiredEntry);
        await InvokeTokenPageActionAsync(expiredEntry, "OpenDowntimeAsync", default);
        var expiredCalendar = (Sr5DowntimeCalendarWizardPage)expiredNavigation.CurrentPage;
        await reward.RecoverAsync(); // Same revision, a separately verified handoff.
        await ui.BeginAsyncVoid(() => IssuedPageLifecycle(expiredCalendar, "OnAppearing"));
        RefreshCalendar(expiredCalendar);
        Require(CalendarField<Sr5DowntimeCalendarPhoneLoadResult?>(expiredCalendar, "_load") is null
                && !PageButton(expiredCalendar, "sr5-downtime-calendar-review").IsEnabled,
            "A replaced reward handoff was silently renewed while Calendar attached.");
        IssuedPageLifecycle(expiredCalendar, "OnDisappearing");
        await NativeRewardDowntimeProjectionExpirationAsync(runtime, reward, rewarded, ui);
        RequireSameRewardDocument(rewarded, store.Get(runtime.Id).Value!);
        // Recovery replaced the handoff. Reopen options for that saved result.
        await ShowSavedRewardOptionsAsync(page, ui);
        Require(button.IsEnabled && button.IsVisible, "Reopened reward did not offer Downtime.");
        await ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked());
        await ui.DrainDispatchedAsyncVoidAsync();
        Require(navigation.CurrentPage is Sr5DowntimeCalendarWizardPage, "Local continuation did not reuse the governed Calendar wizard.");
        IssuedPageLifecycle(page, "OnDisappearing");
        var calendar = (Sr5DowntimeCalendarWizardPage)navigation.CurrentPage;
        await ui.BeginAsyncVoid(() => IssuedPageLifecycle(calendar, "OnAppearing"));
        RefreshCalendar(calendar);
        Require(PageButton(calendar, "sr5-downtime-calendar-review").IsEnabled,
            "Real Calendar authority is unavailable for the freshly rewarded runner: "
            + CalendarField<Label>(calendar, "_binding").Text + " / " + CalendarField<Label>(calendar, "_status").Text);
        var load = CalendarField<Sr5DowntimeCalendarPhoneLoadResult>(calendar, "_load");
        Require(load.IsReady && load.Binding!.WorkspaceId == runtime.Id.Value
                && load.Binding.WorkspaceRevision == rewarded.SavedRevision && load.Editor!.Weeks.Count == 0,
            "Calendar did not bind the exact saved reward revision.");
        CalendarField<Entry>(calendar, "_year").Text = "2078";
        CalendarField<Entry>(calendar, "_week").Text = "12";
        await InvokePageActionAsync(calendar, "ReviewAsync");
        RefreshCalendar(calendar);
        var session = CalendarField<Sr5DowntimeCalendarDesktopSession>(calendar, "_session");
        Require(session.State.Preview is not null && !session.State.CanApply,
            "Calendar preview is missing or implicitly confirmed.");
        RequireSameRewardDocument(rewarded, store.Get(runtime.Id).Value!);
        await ExpectConsequencesRejectedAsync(() => InvokePageActionAsync(calendar, "ApplyAsync"));
        RequireSameRewardDocument(rewarded, store.Get(runtime.Id).Value!);
        // Managed test supplies the explicit user decision to the real session.
        // This does not exercise the native Android confirmation dialog.
        Require(session.TryConfirm(session.State.Preview!.PreviewDigest), "Exact Calendar preview could not be confirmed.");
        RefreshCalendar(calendar);
        Require(PageButton(calendar, "sr5-downtime-calendar-apply").IsEnabled, "Confirmed Calendar save is disabled.");
        await InvokePageActionAsync(calendar, "ApplyAsync");
        RefreshCalendar(calendar);
        var planned = store.Get(runtime.Id).Value!;
        var projected = await runtime.Coordinator.PrepareCareerCalendarEditAsync();
        Require(planned.ContentRevision == rewarded.ContentRevision + 1 && planned.SavedRevision == planned.ContentRevision
                && projected?.Weeks.Count == 1 && projected.Weeks[0].Year == 2078 && projected.Weeks[0].Week == 12,
            "Calendar did not save the user's chosen week exactly once.");
        var document = System.Xml.Linq.XDocument.Parse(planned.Document.Content).Root!;
        Require(document.Element("karma")?.Value == "38" && document.Element("nuyen")?.Value == "13500"
                && document.Element("contacts")?.Elements("contact").Count() == 0
                && planned.Document.AuxiliaryState.CharacterAfterRunRewardReceipts?.Count == 1
                && (planned.Document.AuxiliaryState.CharacterAfterRunSettlementReceipts?.Count ?? 0) == 0,
            "Local Downtime re-credited a reward or invented governed run consequences.");
        Require(PageButton(calendar, "sr5-downtime-calendar-clear-applied").IsVisible,
            "Successful Calendar save did not retain its verified receipt: "
            + CalendarField<Label>(calendar, "_status").Text + " / "
            + CalendarField<Sr5DowntimeCalendarJournal?>(calendar, "_journal")?.Phase + " / "
            + CalendarField<Label>(calendar, "_outcomeUnknownStatus").Text);
        await ExpectConsequencesRejectedAsync(() => InvokePageActionAsync(calendar, "ApplyAsync"));
        RequireSameRewardDocument(planned, store.Get(runtime.Id).Value!);
        IssuedPageLifecycle(calendar, "OnDisappearing");
        var reopened = new Sr5DowntimeCalendarWizardPage(runtime.Coordinator);
        await ui.BeginAsyncVoid(() => IssuedPageLifecycle(reopened, "OnAppearing"));
        RefreshCalendar(reopened);
        Require(PageButton(reopened, "sr5-downtime-calendar-clear-applied").IsVisible
                && !PageButton(reopened, "sr5-downtime-calendar-apply").IsEnabled,
            "Reconstructed Calendar lost its receipt or restored save permission.");
        Require(!reward.CanContinue, "Calendar mutation left an old reward handoff current.");
        await ExpectConsequencesRejectedAsync(() => InvokeTokenPageActionAsync(page, "OpenDowntimeAsync", default));
        await reward.RecoverAsync();
        Require(reward.CanContinue && reward.Handoff?.Snapshot.AvailableKarma == 38
                && reward.Handoff.Snapshot.AvailableNuyen == 13500,
            "Reward recovery after Calendar save lost the current balance.");
        RequireSameRewardDocument(planned, store.Get(runtime.Id).Value!);
        IssuedPageLifecycle(reopened, "OnDisappearing");
        await ui.DrainDispatchedAsyncVoidAsync();
        Console.WriteLine("PASS actual saved reward → local Calendar review/confirmed save/reopen without a proposal or duplicate reward");
    }

    internal static async Task RunRewardCalendarReceiptFencesAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        foreach (string scenario in new[] { "same", "owner", "owner-aba", "activation", "external-before",
            "external-after", "foreign-owner-receipt", "foreign-runner-receipt", "before-dispatch",
            "lost-response", "lost-write-response", "queued" })
        {
            await ui.RunAsync(() => RunRewardCalendarReceiptFenceAsync(contentRoot, ui, scenario));
            Console.WriteLine("PASS real reward Calendar receipt fence: " + scenario);
        }
        ui.AssertHealthy();
    }

    private static async Task RunRewardCalendarReceiptFenceAsync(string contentRoot, IssuedPageUiContext ui, string scenario)
    {
        var owners = new ControlledLinkedOwner();
        await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners, retainedRuleSources: true);
        await runtime.Coordinator.InitializeAsync();
        await runtime.LoadRunnerAsync();
        var reward = await runtime.PrepareRewardAsync();
        await reward.ConfirmAsync();
        var store = new FileWorkspaceStore(runtime.StateDirectory);
        var rewarded = store.Get(runtime.Id).Value!;
        var entry = new Sr5AfterRunRewardWizardPage(runtime.Coordinator, reward);
        var navigation = new NavigationPage(entry);
        await InvokeTokenPageActionAsync(entry, "OpenDowntimeAsync", default);
        var calendar = (Sr5DowntimeCalendarWizardPage)navigation.CurrentPage;
        await ui.BeginAsyncVoid(() => IssuedPageLifecycle(calendar, "OnAppearing"));
        CalendarField<Entry>(calendar, "_year").Text = "2078";
        CalendarField<Entry>(calendar, "_week").Text = "12";
        await InvokePageActionAsync(calendar, "ReviewAsync");
        var session = CalendarField<Sr5DowntimeCalendarDesktopSession>(calendar, "_session");
        Require(session.TryConfirm(session.State.Preview!.PreviewDigest), "Calendar explicit confirmation unavailable.");
        var client = DispatchProxy.Create<IAfterRunCalendarProjectionClient, AfterRunCalendarProjectionProxy>();
        var probe = (AfterRunCalendarProjectionProxy)(object)client;
        probe.Inner = runtime.Client;
        probe.PauseProjection = false;
        probe.MutationFault = scenario;
        var clientField = typeof(CharacterOverviewPresenter).GetField("_client", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var originalClient = clientField.GetValue(runtime.Presenter);
        async Task ExternalSaveAsync()
        {
            Require((await runtime.Client.UpdateMetadataAsync(runtime.Id, runtime.Coordinator.State.ContentRevision,
                PersistenceMetadata(), default)).Success, "External Core metadata update failed.");
            Require((await runtime.Client.SaveAsync(runtime.Id, default)).Success, "External Core save failed.");
            await runtime.Presenter.LoadAsync(runtime.Id, default);
        }
        probe.AfterLookup = async result =>
        {
            probe.AfterLookup = null;
            if (scenario is "owner" or "owner-aba")
            {
                owners.Set(ContactsOwnerB);
                if (scenario == "owner-aba") owners.Set(Chummer.Contracts.Owners.OwnerScope.LocalSingleUser);
            }
            if (scenario == "activation")
                await runtime.Coordinator.SwitchWorkspaceAsync(runtime.Coordinator.State.OpenWorkspaces.Single(x => x.Id == runtime.Id));
            if (scenario == "external-after") await ExternalSaveAsync();
            if (scenario.StartsWith("foreign-", StringComparison.Ordinal))
            {
                var receipt = result.Receipt ?? new WorkspaceWizardReceipt(runtime.Id, owners.Capture().Owner.NormalizedValue,
                    probe.Pending!.OperationId, WorkspaceWizardTransaction.RequestDigest(probe.Pending),
                    rewarded.ContentRevision, rewarded.ContentRevision + 1, new string('a', 64), null, new string('b', 64));
                return new(WorkspaceWizardOutcome.Applied, Receipt: scenario == "foreign-owner-receipt"
                    ? receipt with { OwnerId = ContactsOwnerB.NormalizedValue }
                    : receipt with { WorkspaceId = new("another-runner") });
            }
            return result;
        };
        try
        {
            clientField.SetValue(runtime.Presenter, client);
            if (scenario == "external-before")
            {
                await ExternalSaveAsync();
                var external = store.Get(runtime.Id).Value!;
                await ExpectConsequencesRejectedAsync(() => InvokePageActionAsync(calendar, "ApplyAsync"));
                Require(probe.ApplyCalls == 0, "An externally changed runner reached Calendar dispatch.");
                RequireSameRewardDocument(external, store.Get(runtime.Id).Value!);
                return;
            }
            await InvokePageActionAsync(calendar, "ApplyAsync");
            RefreshCalendar(calendar);
            var saved = store.Get(runtime.Id).Value!;
            long expectedWrites = scenario is "before-dispatch" or "queued" ? 0 : scenario == "external-after" ? 2 : 1;
            Require(probe.ApplyCalls == 1 && saved.ContentRevision == rewarded.ContentRevision + expectedWrites
                && saved.SavedRevision == saved.ContentRevision,
                "Calendar dispatched again or did not preserve the exact saved revision in " + scenario);
            bool receiptVisible = PageButton(calendar, "sr5-downtime-calendar-clear-applied").IsVisible;
            Require(receiptVisible == (scenario == "same"), "Receipt escaped its original scope in " + scenario + ": "
                + CalendarField<Label>(calendar, "_outcomeUnknownStatus").Text + " / "
                + CalendarField<Sr5DowntimeCalendarJournal?>(calendar, "_journal")?.Phase);
            if (scenario == "before-dispatch")
            {
                Require(Sr5DowntimeCalendarJournalStore.CreateDefault().TryReadRetained(out var retained, out _)
                    && retained is { Phase: not Sr5DowntimeCalendarJournalPhase.Applied },
                    "A failure before dispatch lost the original unresolved journal.");
                RequireSameRewardDocument(rewarded, saved);
                return;
            }
            await ExpectConsequencesRejectedAsync(() => InvokePageActionAsync(calendar, "ApplyAsync"));
            Require(probe.ApplyCalls == 1, "A retained Calendar operation was dispatched twice.");
            RequireSameRewardDocument(saved, store.Get(runtime.Id).Value!);
            if (scenario == "same")
            {
                Require(CalendarField<Sr5DowntimeCalendarJournal>(calendar, "_journal").IsExact(),
                    "Successful Calendar completion did not retain its exact verified receipt.");
                await InvokePageActionAsync(calendar, "ClearAppliedAsync");
                RefreshCalendar(calendar);
                Require(!PageButton(calendar, "sr5-downtime-calendar-review").IsEnabled
                    && !PageButton(calendar, "sr5-downtime-calendar-clear-applied").IsVisible,
                    "Clearing a receipt renewed the expired reward entry.");
                RequireSameRewardDocument(saved, store.Get(runtime.Id).Value!);
                return;
            }
            clientField.SetValue(runtime.Presenter, originalClient);
            if (scenario is "owner" or "owner-aba") owners.Set(Chummer.Contracts.Owners.OwnerScope.LocalSingleUser);
            await runtime.Presenter.LoadAsync(runtime.Id, default);
            IssuedPageLifecycle(calendar, "OnDisappearing");
            async Task<Sr5DowntimeCalendarWizardPage> ReopenAsync()
            {
                var reopened = new Sr5DowntimeCalendarWizardPage(runtime.Coordinator);
                await ui.BeginAsyncVoid(() => IssuedPageLifecycle(reopened, "OnAppearing"));
                RefreshCalendar(reopened);
                return reopened;
            }
            var recovery = await ReopenAsync();
            if (scenario == "queued")
            {
                Require(!PageButton(recovery, "sr5-downtime-calendar-clear-applied").IsVisible
                    && !PageButton(recovery, "sr5-downtime-calendar-apply").IsEnabled,
                    "An unresolved queued operation acquired a receipt or retry.");
                RequireSameRewardDocument(rewarded, store.Get(runtime.Id).Value!);
                var completion = await ((IWorkspaceWizardMutationClient)runtime.Client).ApplyWizardMutationAsync(
                    probe.PendingOwner!.Value, probe.Pending!, () => { }, default);
                if (completion.Outcome == WorkspaceWizardOutcome.Legacy)
                {
                    var add = (WorkspaceCalendarAdd)probe.Pending!.Action;
                    Require(await runtime.Coordinator.ApplyCareerCalendarAddAsync(new(runtime.Id,
                        probe.Pending.ExpectedContentRevision, add.CalendarRevision, add.SourceAuthorityDigest,
                        add.NewIdentity, add.FirstYear, add.FirstWeek)), "Queued compatibility completion failed.");
                }
                else Require(completion.Applied, "Queued Calendar completion did not commit its original request.");
                IssuedPageLifecycle(recovery, "OnDisappearing");
                await runtime.Presenter.LoadAsync(runtime.Id, default);
                saved = store.Get(runtime.Id).Value!;
                Require(saved.ContentRevision == rewarded.ContentRevision + 1, "Queued completion wrote more than once.");
                recovery = await ReopenAsync();
            }
            bool canProveHistoricalReceipt = scenario != "external-after" || probe.ApplyResult?.Applied == true;
            Require(PageButton(recovery, "sr5-downtime-calendar-clear-applied").IsVisible == canProveHistoricalReceipt
                && !PageButton(recovery, "sr5-downtime-calendar-apply").IsEnabled,
                "Fresh standalone recovery did not verify the original receipt in " + scenario);
            RequireSameRewardDocument(saved, store.Get(runtime.Id).Value!);
            IssuedPageLifecycle(recovery, "OnDisappearing");
        }
        finally
        {
            clientField.SetValue(runtime.Presenter, originalClient);
            IssuedPageLifecycle(calendar, "OnDisappearing");
            await ui.DrainDispatchedAsyncVoidAsync();
        }
    }

    private static async Task NativeRewardDowntimeProjectionExpirationAsync(NativeRewardRuntime runtime,
        Sr5AfterRunRewardPhoneModel reward, WorkspaceStoredDocument rewarded, IssuedPageUiContext ui)
    {
        var entry = new Sr5AfterRunRewardWizardPage(runtime.Coordinator, reward);
        var navigation = new NavigationPage(entry);
        await InvokeTokenPageActionAsync(entry, "OpenDowntimeAsync", default);
        var calendar = (Sr5DowntimeCalendarWizardPage)navigation.CurrentPage;
        var handoff = reward.Handoff;
        Require(handoff is not null && reward.CanContinue, "Projection must start from a current saved reward.");
        var form = CalendarField<View>(calendar, "_form");
        var preview = CalendarField<View>(calendar, "_previewCard");
        var review = PageButton(calendar, "sr5-downtime-calendar-review");
        var apply = PageButton(calendar, "sr5-downtime-calendar-apply");
        bool staleOffered = false;
        void ObserveOffer(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
        {
            if (!ReferenceEquals(handoff, reward.Handoff)
                && (form.IsVisible || preview.IsVisible || review.IsEnabled || apply.IsEnabled))
                staleOffered = true;
        }
        foreach (var control in new View[] { form, preview, review, apply })
            control.PropertyChanged += ObserveOffer;

        // Saved Calendar projects between two owner-bound coordinator reads.
        // Pause the first read after it returns, before the screen sees its result.
        var client = DispatchProxy.Create<IAfterRunCalendarProjectionClient, AfterRunCalendarProjectionProxy>();
        var probe = (AfterRunCalendarProjectionProxy)(object)client;
        probe.Inner = runtime.Client;
        var clientField = typeof(RunnerSessionCoordinator).GetField("_client", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var originalClient = clientField.GetValue(runtime.Coordinator);
        Task? loading = null;
        try
        {
            clientField.SetValue(runtime.Coordinator, client);
            loading = ui.BeginAsyncVoid(() => IssuedPageLifecycle(calendar, "OnAppearing"));
            await Task.WhenAny(probe.ReadCompleted.Task, loading).WaitAsync(TimeSpan.FromSeconds(30));
            Require(probe.ReadCompleted.Task.IsCompletedSuccessfully && !loading.IsCompleted,
                "Calendar did not await its actual projection read.");
            var read = await probe.ReadCompleted.Task;
            Require(read.Success && read.Value?.Id == runtime.Id
                    && read.Value.ContentRevision == rewarded.ContentRevision,
                "The paused projection did not read the actual rewarded runner.");
            Require(ReferenceEquals(handoff, reward.Handoff) && reward.CanContinue
                    && CalendarField<Sr5DowntimeCalendarPhoneLoadResult?>(calendar, "_load") is null
                    && !review.IsEnabled && !apply.IsEnabled,
                "Calendar offered a projection before its read completed.");

            // Same saved document, but a newly verified reward handoff: the entry
            // captured by the ordinary continuation must expire during the await.
            await reward.RecoverAsync();
            Require(reward.CanContinue && !ReferenceEquals(handoff, reward.Handoff),
                "Reward recovery did not replace the entry's actual handoff.");
            RequireSameRewardDocument(rewarded, new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!);
            probe.Release.TrySetResult();
            await loading.WaitAsync(TimeSpan.FromSeconds(30));
            RefreshCalendar(calendar);
            Require(!staleOffered && !form.IsVisible && !preview.IsVisible
                    && !review.IsEnabled && !apply.IsEnabled
                    && CalendarField<Sr5DowntimeCalendarPhoneLoadResult?>(calendar, "_load") is null
                    && CalendarField<Sr5DowntimeCalendarDesktopSession?>(calendar, "_session") is null
                    && CalendarField<bool>(calendar, "_entryExpired")
                    && string.IsNullOrEmpty(CalendarField<Label>(calendar, "_preview").Text),
                "An expired reward entry offered the late Calendar projection or review/save authority.");
            await InvokePageActionAsync(calendar, "ReviewAsync");
            await ExpectConsequencesRejectedAsync(() => InvokePageActionAsync(calendar, "ApplyAsync"));
            var journalStore = CalendarField<Sr5DowntimeCalendarJournalStore>(calendar, "_journalStore");
            Require(CalendarField<Sr5DowntimeCalendarJournal?>(calendar, "_journal") is null
                    && !journalStore.TryRead(out _, out var blocker) && string.IsNullOrEmpty(blocker),
                "The expired projection retained a Calendar review or save.");
            RequireSameRewardDocument(rewarded, new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!);
            Console.WriteLine("PASS real reward handoff expiration during Calendar projection: no stale offer, review, save, journal or runner change");
        }
        finally
        {
            probe.Release.TrySetResult();
            try { if (loading is not null) await loading.WaitAsync(TimeSpan.FromSeconds(30)); }
            finally
            {
                clientField.SetValue(runtime.Coordinator, originalClient);
                IssuedPageLifecycle(calendar, "OnDisappearing");
                foreach (var control in new View[] { form, preview, review, apply })
                    control.PropertyChanged -= ObserveOffer;
            }
        }
    }

    private static async Task NativeRewardDowntimeClickGateAsync(Sr5AfterRunRewardPhoneModel model)
    {
        Task pending = Task.CompletedTask;
        int plans = 0, proposals = 0;
        var response = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var view = new Sr5AfterRunRewardView(model, action => pending = action(),
            () => throw new InvalidOperationException("Planning invoked Done."),
            _ => { proposals++; return Task.CompletedTask; },
            _ => { plans++; return response.Task; });
        await ExpandRewardOptionsAsync(view);
        var buttons = RewardElements(view).OfType<Button>().ToArray();
        var plan = buttons.Single(button => button.AutomationId == "sr5-reward-downtime");
        var consequences = buttons.Single(button => button.AutomationId == "sr5-reward-consequences");
        ((IButtonController)plan).SendClicked();
        Task first = pending;
        Require(plans == 1 && !first.IsCompleted && !plan.IsEnabled && !consequences.IsEnabled,
            "Local planning did not retain the shared action gate while navigating.");
        ((IButtonController)plan).SendClicked();
        ((IButtonController)consequences).SendClicked();
        Require(plans == 1 && proposals == 0, "Overlapping clicks entered another After Run destination.");
        response.SetResult();
        await first;
        Require(plan.IsEnabled, "Planning remained disabled after navigation drained.");
        using var lifetime = new CancellationTokenSource();
        view.SetLifetime(lifetime.Token);
        lifetime.Cancel();
        ((IButtonController)plan).SendClicked();
        await pending;
        Require(plans == 1, "A departed reward page issued a Calendar navigation.");
    }

    private static T CalendarField<T>(Sr5DowntimeCalendarWizardPage page, string field)
        => (T)typeof(Sr5DowntimeCalendarWizardPage).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!;

    private static void RefreshCalendar(Sr5DowntimeCalendarWizardPage page)
        => typeof(Sr5DowntimeCalendarWizardPage).GetMethod("Refresh", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, null);

    private static Task InvokeTokenPageActionAsync(Page page, string name, CancellationToken token)
    {
        var method = page.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("Missing actual page action: " + name);
        try { return ((Task)method.Invoke(page, [token])!).WaitAsync(TimeSpan.FromSeconds(20)); }
        catch (TargetInvocationException exception) when (exception.InnerException is not null)
        { return Task.FromException(exception.InnerException); }
    }

    private static async Task NativeRewardGovernedConsequencesPersistOnceAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(() => NativeRewardGovernedConsequencesOnUiAsync(contentRoot, ui));
    }

    private static async Task NativeRewardGovernedConsequencesOnUiAsync(string contentRoot, IssuedPageUiContext ui)
    {
        await using var runtime = new NativeRewardRuntime(contentRoot, governedConsequences: true);
        await runtime.Coordinator.InitializeAsync();
        // The receipt reads source-derived injury tracks from the saved runner.
        await runtime.LoadRunnerAsync(JournalAccountCareerRunner(contentRoot));
        var reward = await runtime.PrepareRewardAsync();
        await reward.ConfirmAsync();
        Require(reward.CanContinue, "Real reward did not reach the saved handoff.");
        var store = new FileWorkspaceStore(runtime.StateDirectory);
        var rewarded = store.Get(runtime.Id).Value!;
        // Explicit synthetic actor/review fixtures, not an authenticated live GM.
        // The production publisher and Core still validate every submitted field.
        var submission = ManualSubmission() with
        {
            WorkspaceId = runtime.Id,
            ExpectedWorkspaceRevision = rewarded.SavedRevision,
            RewardReceiptDigest = reward.Checkpoint!.Receipt!.ReceiptDigest
        };
        var rejected = await runtime.Coordinator.PublishManualAfterRunProposalAsync(submission with { GmApproved = false });
        Require(!rejected.Published, "A manual proposal without the separate GM review was accepted.");
        var published = await runtime.Coordinator.PublishManualAfterRunProposalAsync(submission);
        Require(published.Published && published.Proposal?.IsExact() == true, published.Blocker);
        var owners = runtime.Services.GetRequiredService<IOwnerContextAccessor>();
        var coldSource = new Sr5AfterRunManualProposalSource(new AndroidAfterRunWorkspaceSnapshotSource(store, owners),
            new FileSr5AfterRunManualProposalBackend(runtime.StateDirectory));
        Require(coldSource.Load(runtime.Id).Entries.Single().Identity == submission.Identity,
            "The file-backed proposal did not survive reconstruction.");
        RequireSameRewardDocument(rewarded, store.Get(runtime.Id).Value!);

        var rewardPage = new Sr5AfterRunRewardWizardPage(runtime.Coordinator, reward);
        var editor = await rewardPage.PrepareConsequencesAsync(default);
        Require(editor.Status == Sr5AfterRunCatalogStatus.Available && editor.Candidates.Count == 1
                && editor.Candidates[0].Quote.CanSettle && editor.Candidates[0].Quote.KarmaBefore == 38,
            "The real Core service did not quote the registered proposal against the rewarded character.");
        var navigation = new NavigationPage(rewardPage);
        // Join real lifecycle callbacks before exercising appearance-guarded review actions.
        async Task AppearReviewPageAsync(NativePageBase page, string stage)
        {
            Require(ReferenceEquals(SynchronizationContext.Current, ui) && !ui.IsDispatchRequired,
                "Review lifecycle left the managed UI context: " + stage);
            await ui.DrainDispatchedAsyncVoidAsync();
            Require(navigation.Navigation.ModalStack.Count == 0
                    && ReferenceEquals(navigation.Navigation.NavigationStack.LastOrDefault(), page),
                "Review page is not the active navigation top: " + stage);
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
            await ui.DrainDispatchedAsyncVoidAsync();
            Require(IssuedPageField<int>(page, "_subscribed") != 0,
                "Review page has no live appearance: " + stage);
        }
        async Task AdvanceReviewPageAsync(NativePageBase page, string action, string stage)
        {
            Require(ReferenceEquals(SynchronizationContext.Current, ui) && !ui.IsDispatchRequired,
                "Review action left the managed UI context: " + stage);
            try
            {
                await InvokePageActionAsync(page, action);
                await ui.DrainDispatchedAsyncVoidAsync();
                Require(!ReferenceEquals(navigation.CurrentPage, page),
                    "Native review did not advance after " + action + ": " + stage);
            }
            finally
            {
                IssuedPageLifecycle(page, "OnDisappearing");
                await ui.DrainDispatchedAsyncVoidAsync();
            }
        }
        await rewardPage.OpenConsequencesAsync(default);
        Require(navigation.CurrentPage is Sr5AfterRunSettlementWizardPage, "No governed proposal page.");
        var proposalPage = (Sr5AfterRunSettlementWizardPage)navigation.CurrentPage;
        await AppearReviewPageAsync(proposalPage, "proposal");
        Require(PageButton(navigation.CurrentPage, "sr5-after-run-open-rewards").IsEnabled,
            "The exact available proposal cannot be selected.");
        Require((bool)typeof(Sr5AfterRunSettlementWizardPage)
                .GetMethod("CanOpenReview", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(proposalPage, null)!,
            "The live proposal failed review admission; check current owner and captured review origin.");
        await AdvanceReviewPageAsync(proposalPage, "OpenRewardsAsync", "proposal");
        bool claimedSigned = DescendantLabels(((ScrollView)((ContentPage)navigation.CurrentPage).Content!).Content)
            .Any(label => label.Text?.Contains("signed run context", StringComparison.Ordinal) == true);
        foreach (string stage in new[] { "rewards", "consequences", "contacts", "gm", "owner" })
        {
            Require(navigation.CurrentPage is Sr5AfterRunSettlementStagePage,
                "Missing native review stage: " + stage);
            var stagePage = (Sr5AfterRunSettlementStagePage)navigation.CurrentPage;
            await AppearReviewPageAsync(stagePage, stage);
            var button = ((VerticalStackLayout)((ScrollView)((ContentPage)navigation.CurrentPage).Content!).Content).Children
                .OfType<Button>().Single(control => control.AutomationId?.StartsWith("sr5-after-run-acknowledge-", StringComparison.Ordinal) == true);
            string stageToken = stage switch { "gm" => "gm-review", "owner" => "owner-review", _ => stage };
            Require(button.AutomationId == "sr5-after-run-acknowledge-" + stageToken,
                "Unexpected native review stage: " + stage + " (" + button.AutomationId + ")");
            Require(button.IsEnabled, "Exact governed review is disabled: " + stage);
            RequireSameRewardDocument(rewarded, store.Get(runtime.Id).Value!);
            await AdvanceReviewPageAsync(stagePage, "ContinueAsync", stage);
        }
        Require(navigation.CurrentPage is Sr5AfterRunSettlementReviewPage, "The six acknowledgements did not lead to final review.");
        var reviewPage = (Sr5AfterRunSettlementReviewPage)navigation.CurrentPage;
        await AppearReviewPageAsync(reviewPage, "final review");
        var draft = (Sr5AfterRunSettlementDraft)typeof(Sr5AfterRunSettlementReviewPage)
            .GetField("_draft", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(reviewPage)!;
        Require(draft.Acknowledgements.AllReviewed && draft.IsExact(), "Final review lost typed acknowledgements or plan identity.");
        Require(PageButton(reviewPage, "sr5-after-run-confirm").IsEnabled, "Exact final review is not confirmable.");
        RequireSameRewardDocument(rewarded, store.Get(runtime.Id).Value!);
        try
        {
            await CheckPendingTransferSettlementAdmissionAsync(runtime, reward, draft, reviewPage);
            await InvokePageActionAsync(reviewPage, "ApplyAsync");
        }
        finally
        {
            IssuedPageLifecycle(reviewPage, "OnDisappearing");
            await ui.DrainDispatchedAsyncVoidAsync();
        }
        Require(navigation.CurrentPage is Sr5AfterRunSettlementReceiptPage, "Atomic settlement did not reach its receipt page.");
        var settled = store.Get(runtime.Id).Value!;
        Require(settled.ContentRevision == rewarded.ContentRevision + 1 && settled.SavedRevision == settled.ContentRevision
                && runtime.Presenter.State.SavedRevision == settled.SavedRevision,
            "Settlement and native reload did not agree on one saved revision.");
        var document = System.Xml.Linq.XDocument.Parse(settled.Document.Content).Root!;
        Require(document.Element("nuyen")?.Value == "13500"
                && document.Element("karma")?.Value == draft.Plan.TargetKarma.ToString(CultureInfo.InvariantCulture)
                && draft.Plan.ContactKarmaCost == 11 && draft.Plan.TargetKarma == 27,
            "Consequences credited the reward again or lost the real Core contact cost.");
        Require(document.Element("contacts")?.Elements("contact").Count() == 2
                && settled.Document.AuxiliaryState.CharacterAfterRunRewardReceipts?.Count == 1
                && settled.Document.AuxiliaryState.CharacterAfterRunSettlementReceipts?.Count == 1,
            "Atomic settlement duplicated contacts or changed the independent reward receipt count.");

        var receiptPage = (Sr5AfterRunSettlementReceiptPage)navigation.CurrentPage;
        var client = DispatchProxy.Create<IAfterRunCalendarProjectionClient, AfterRunCalendarProjectionProxy>();
        var probe = (AfterRunCalendarProjectionProxy)(object)client;
        probe.Inner = runtime.Client;
        probe.PauseProjection = false;
        probe.UnavailableInjuryReads = 1;
        var clientField = typeof(RunnerSessionCoordinator).GetField("_client", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var originalClient = clientField.GetValue(runtime.Coordinator);
        Label InjuryTrack(string track) => IssuedElements(receiptPage).OfType<Label>()
            .Single(label => label.AutomationId == "sr5-after-run-injuries-" + track);
        try
        {
            await ui.BeginAsyncVoid(() => IssuedPageLifecycle(receiptPage, "OnAppearing"));
            string[] tracks = ["physical", "stun"];
            var savedInjuries = tracks.Select(track => InjuryTrack(track).Text).ToArray();
            Require(savedInjuries.All(text => !string.IsNullOrWhiteSpace(text)
                    && !text.Contains("unavailable", StringComparison.Ordinal)),
                "The receipt did not initially show both saved Core injury tracks.");
            IssuedPageLifecycle(receiptPage, "OnDisappearing");
            clientField.SetValue(runtime.Coordinator, client);
            await ui.BeginAsyncVoid(() => IssuedPageLifecycle(receiptPage, "OnAppearing"));
            Require(probe.InjuryReadCalls == 1 && probe.UnavailableInjuryReads == 0
                    && runtime.Coordinator.State.WorkspaceId == runtime.Id
                    && runtime.Coordinator.State.SavedRevision == settled.SavedRevision
                    && InjuryTrack("physical").Text?.Contains("No healthy state is assumed.", StringComparison.Ordinal) == true
                    && InjuryTrack("stun").Text?.Contains("No healthy state is assumed.", StringComparison.Ordinal) == true,
                "The receipt did not retain an unavailable injury read for the current saved runner.");
            var retry = IssuedElements(receiptPage).OfType<Button>()
                .Single(button => button.AutomationId == "sr5-after-run-injuries-retry");
            Require(retry.IsVisible && retry.IsEnabled, "The saved settlement receipt has no usable injury retry.");
            RequireSameRewardDocument(settled, store.Get(runtime.Id).Value!);
            await ui.BeginAsyncVoid(() => ((IButtonController)retry).SendClicked());
            Require(tracks.Select(track => InjuryTrack(track).Text).SequenceEqual(savedInjuries),
                "The actual receipt retry did not recover both saved Core injury tracks.");
            Require(probe.InjuryReadCalls == 2 && ReferenceEquals(navigation.CurrentPage, receiptPage)
                    && !IssuedElements(receiptPage).Any(element => element.AutomationId == "sr5-after-run-injuries-retry"),
                "Receipt injury recovery reread unexpectedly or retained the failed-read action.");
            await ui.BeginAsyncVoid(() => RewardPropagateClick(retry));
            Require(probe.InjuryReadCalls == 2, "A retained injury retry reread after its render expired.");
        }
        finally
        {
            IssuedPageLifecycle(receiptPage, "OnDisappearing");
            await ui.DrainDispatchedAsyncVoidAsync();
            clientField.SetValue(runtime.Coordinator, originalClient);
        }
        var retried = store.Get(runtime.Id).Value!;
        RequireSameRewardDocument(settled, retried);
        Require(retried.Document.AuxiliaryState.CharacterAfterRunRewardReceipts?.Count == 1
                && retried.Document.AuxiliaryState.CharacterAfterRunSettlementReceipts?.Count == 1,
            "Receipt injury retry applied another reward or settlement.");

        var command = draft.ToCommand();
        // This runner has advanced. Only the original receipt lookup is valid now.
        Require(settled.SavedRevision > command.ExpectedWorkspaceRevision,
            "Settlement did not advance beyond the proposal revision.");
        bool staleRefused = false;
        try
        {
            await runtime.Coordinator.SettleAfterRunAsync(command);
        }
        catch (InvalidOperationException ex) when (ex.Message ==
            "The atomic After Run command does not own this exact clean saved runner revision.")
        {
            staleRefused = true;
        }
        Require(staleRefused, "A stale settlement was admitted as a new mutation.");
        RequireSameRewardDocument(settled, store.Get(runtime.Id).Value!);
        var replay = await runtime.Coordinator.LookupAfterRunAsync(command);
        Require(replay?.Outcome == CharacterAfterRunSettlementServiceOutcome.Replayed
                && replay.TransactionId == command.TransactionId,
            "The native lookup did not recover the original Core receipt.");
        var coldService = new CharacterAfterRunSettlementService(new WorkspaceCharacterAfterRunSettlementWorkspace(
            new FileWorkspaceStore(runtime.StateDirectory), coldSource, owners));
        Require(coldService.Settle(command).Outcome == CharacterAfterRunSettlementServiceOutcome.Replayed,
            "Cold Core lookup did not recover the exact recorded settlement.");
        RequireSameRewardDocument(settled, store.Get(runtime.Id).Value!);
        Require(!reward.CanContinue, "The old reward handoff survived a later settlement revision.");
        await reward.RecoverAsync();
        Require(reward.CanContinue && reward.Handoff?.Snapshot.AvailableKarma == 27
                && reward.Handoff.Snapshot.AvailableNuyen == 13500
                && reward.Checkpoint?.Receipt?.ReceiptDigest == submission.RewardReceiptDigest,
            "Returning to the reward confused its historical receipt with current post-settlement balances.");
        RequireSameRewardDocument(settled, store.Get(runtime.Id).Value!);
        Require(!claimedSigned, "A manually entered proposal was presented as a signed run context.");
        Console.WriteLine("PASS actual manual proposal, Core quote, native review stages, atomic settlement, receipt injury retry and duplicate/cold receipt recovery");
    }

    private static Button PageButton(Page page, string automationId)
        => ((VerticalStackLayout)((ScrollView)((ContentPage)page).Content!).Content).Children
            .OfType<Button>().Single(button => button.AutomationId == automationId);

    private static async Task InvokePageActionAsync(Page page, string name)
    {
        var method = page.GetType().GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance)
            ?? throw new InvalidOperationException("Missing actual page action: " + name);
        await ((Task)method.Invoke(page, null)!).WaitAsync(TimeSpan.FromSeconds(20));
    }

    private static IEnumerable<Label> DescendantLabels(IView view)
    {
        if (view is Label label) yield return label;
        if (view is Layout layout)
            foreach (var child in layout.Children)
                foreach (var nested in DescendantLabels(child)) yield return nested;
        if (view is ContentView { Content: { } content })
            foreach (var nested in DescendantLabels(content)) yield return nested;
    }

    private static async Task NativeRewardConsequencesContinuationIsReadOnlyAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(() => NativeRewardConsequencesContinuationIsReadOnlyOnUiAsync(contentRoot, ui));
    }

    private static async Task NativeRewardConsequencesContinuationIsReadOnlyOnUiAsync(
        string contentRoot, IssuedPageUiContext ui)
    {
        await using var runtime = new NativeRewardRuntime(contentRoot);
        await runtime.LoadRunnerAsync();
        var model = await runtime.PrepareRewardAsync();
        var page = new Sr5AfterRunRewardWizardPage(runtime.Coordinator, model);
        var navigation = new NavigationPage(page);
        var view = RewardPageView(page);
        var button = RewardElement<Button>(view, "sr5-reward-consequences");
        Require(button is not null, "The saved local reward has no continuation to independently reviewed run consequences.");
        Require(!button!.IsEnabled, "Uncommitted reward enabled run-consequence navigation.");
        int queries = 0;
        var unconfirmed = new Sr5AfterRunRewardWizardPage(runtime.Coordinator, model, token =>
        {
            queries++;
            return runtime.Coordinator.PrepareAfterRunSettlementAsync(token);
        });
        await ExpectConsequencesRejectedAsync(() => unconfirmed.PrepareConsequencesAsync(default));
        Require(queries == 0, "Unconfirmed reward queried governed proposals.");
        await model.ConfirmAsync();
        await ShowSavedRewardOptionsAsync(page, ui);
        Require(model.CanContinue && button.IsEnabled && button.IsVisible,
            "Fresh saved reward did not enable the explicit read-only consequence query.");
        var stored = new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!;
        var editor = await page.PrepareConsequencesAsync(default);
        Require(editor.WorkspaceId == runtime.Id && editor.WorkspaceRevision == stored.SavedRevision
                && editor.Status == Sr5AfterRunCatalogStatus.Unavailable && editor.Candidates.Count == 0,
            "Missing governed proposal authority was replaced by a fabricated run or consequence quote.");
        await ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked()).WaitAsync(TimeSpan.FromSeconds(10));
        await ui.DrainDispatchedAsyncVoidAsync();
        IssuedPageLifecycle(page, "OnDisappearing");
        Require(navigation.Navigation.NavigationStack.Count == 2
                && navigation.CurrentPage is Sr5AfterRunSettlementWizardPage,
            "Read-only continuation did not reach the existing governed proposal page.");
        RequireSameRewardDocument(stored, new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!);
        await NativeRewardConsequenceClickGateAsync(model);
        foreach (var invalid in new[]
        {
            editor with { WorkspaceId = new("another-runner") },
            editor with { WorkspaceRevision = stored.SavedRevision - 1 },
            editor with { Status = Sr5AfterRunCatalogStatus.Available },
            editor with { Blockers = null! },
            null!
        })
        {
            var hostile = new Sr5AfterRunRewardWizardPage(runtime.Coordinator, model,
                _ => Task.FromResult(invalid));
            await ExpectConsequencesRejectedAsync(() => hostile.PrepareConsequencesAsync(default));
        }

        using (var canceled = new CancellationTokenSource())
        {
            canceled.Cancel();
            await ExpectConsequencesRejectedAsync(() => unconfirmed.PrepareConsequencesAsync(canceled.Token), canceled: true);
            Require(queries == 0, "Canceled entry queried governed proposals.");
        }

        // A push can cover the reward page before MAUI delivers Disappearing.
        // Keep the handoff and token current to isolate navigation ownership.
        foreach (bool modal in new[] { false, true })
        {
            var response = new TaskCompletionSource<Sr5AfterRunSettlementEditorState>(TaskCreationOptions.RunContinuationsAsynchronously);
            var delayed = new Sr5AfterRunRewardWizardPage(runtime.Coordinator, model, _ => response.Task);
            var delayedNavigation = new NavigationPage(delayed);
            var originalHandoff = model.Handoff;
            Task pending = delayed.OpenConsequencesAsync(default);
            Require(!pending.IsCompleted, "Consequence read did not wait for the governed proposal.");
            var cover = new ContentPage();
            if (modal) await delayedNavigation.Navigation.PushModalAsync(cover, animated: false);
            else await delayedNavigation.PushAsync(cover, animated: false);

            bool CoverIsCurrent() => modal
                ? ReferenceEquals(delayed.Navigation.ModalStack.LastOrDefault(), cover)
                    && ReferenceEquals(delayedNavigation.CurrentPage, delayed)
                : ReferenceEquals(delayedNavigation.CurrentPage, cover);
            Require(CoverIsCurrent(), "The delayed reward page was not covered.");
            response.SetResult(editor);
            await pending;
            Require(CoverIsCurrent() && delayed.Navigation.NavigationStack.Count == (modal ? 1 : 2)
                    && model.CanContinue && ReferenceEquals(originalHandoff, model.Handoff),
                "A delayed reward continuation navigated past the new page or changed the saved handoff.");
            if (modal) await delayedNavigation.Navigation.PopModalAsync(animated: false);
        }
        RequireSameRewardDocument(stored, new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!);

        foreach (string change in new[] { "cancellation", "handoff-replaced", "selection-roundtrip" })
        {
            var response = new TaskCompletionSource<Sr5AfterRunSettlementEditorState>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var lifetime = new CancellationTokenSource();
            var delayed = new Sr5AfterRunRewardWizardPage(runtime.Coordinator, model, _ => response.Task);
            var delayedNavigation = new NavigationPage(delayed);
            var originalHandoff = model.Handoff;
            Task pending = delayed.OpenConsequencesAsync(lifetime.Token);
            Require(!pending.IsCompleted, "Consequence query did not reach its controlled read boundary.");
            if (change == "cancellation") lifetime.Cancel();
            else if (change == "handoff-replaced")
            {
                await model.RecoverAsync();
                Require(model.CanContinue && !ReferenceEquals(originalHandoff, model.Handoff),
                    "Fixture failed to replace a handoff via real read-only recovery.");
            }
            else
            {
                var originalId = runtime.Id;
                await runtime.LoadRunnerAsync();
                await runtime.Presenter.LoadAsync(originalId, default);
                runtime.Id = originalId;
                Require(!model.CanContinue, "A→B→A did not invalidate the original reward selection generation.");
            }
            response.SetResult(editor);
            await ExpectConsequencesRejectedAsync(() => pending, canceled: change == "cancellation");
            Require(delayedNavigation.Navigation.NavigationStack.Count == 1
                    && ReferenceEquals(delayedNavigation.CurrentPage, delayed),
                "Rejected consequence response still pushed a destination page.");
            RequireSameRewardDocument(stored, new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!);
        }
        Console.WriteLine("PASS native reward consequence entry preserves saved reward and reports missing proposal authority");
    }

    private static async Task NativeRewardConsequenceClickGateAsync(Sr5AfterRunRewardPhoneModel model)
    {
        Task pending = Task.CompletedTask;
        int queries = 0;
        var response = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var view = new Sr5AfterRunRewardView(model, action => pending = action(),
            () => throw new InvalidOperationException("Consequence click invoked Done."),
            _ => { queries++; return response.Task; });
        await ExpandRewardOptionsAsync(view);
        var button = RewardElement<Button>(view, "sr5-reward-consequences");
        ((IButtonController)button).SendClicked();
        Task first = pending;
        Require(!first.IsCompleted && queries == 1 && !button.IsEnabled,
            "Consequence button did not disable during its awaited query.");
        ((IButtonController)button).SendClicked();
        Require(queries == 1, "A double tap issued another consequence query.");
        response.SetResult();
        await first;
        Require(button.IsEnabled, "Consequence button remained busy after query completion.");
        using var lifetime = new CancellationTokenSource();
        view.SetLifetime(lifetime.Token);
        lifetime.Cancel();
        ((IButtonController)button).SendClicked();
        await pending;
        Require(queries == 1, "A departed page click issued a consequence query.");
    }

    private static async Task ExpectConsequencesRejectedAsync(Func<Task> action, bool canceled = false)
    {
        try { await action(); }
        catch (OperationCanceledException) when (canceled) { return; }
        catch (InvalidOperationException) when (!canceled) { return; }
        throw new InvalidOperationException("Stale, unconfirmed or canceled reward accepted consequence navigation.");
    }

    private static Sr5NaturalRecoveryJournal InstallAfterRunTransferJournal(NativeRewardRuntime runtime)
    {
        var journal = new Sr5NaturalRecoveryJournal(Path.Combine(runtime.StateDirectory, "natural-recovery"));
        typeof(RunnerSessionCoordinator).GetField("_naturalRecoveryJournal", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(runtime.Coordinator, journal);
        return journal;
    }

    private static Sr5ConditionTransferPending AfterRunTransferIntent(NativeRewardRuntime runtime,
        string? runner = null, string? owner = null)
    {
        var stamp = runtime.Coordinator.State.DisplayOwnerContext
            ?? throw new InvalidOperationException("Transfer fixture requires a displayed owner.");
        var review = JsonSerializer.Deserialize<SessionConditionTransferReview>(JsonSerializer.Serialize(new
        {
            OwnerId = owner ?? stamp.Owner.NormalizedValue,
            CharacterId = runner ?? runtime.Id.Value,
            OperationId = Guid.NewGuid().ToString("D"), Digest = ""
        }))!;
        return new(review with { Digest = SessionPlayEncoding.Digest(review) }, stamp.Owner.IsLocalSingleUser);
    }

    private static async Task NativeAfterRunPendingTransferRestartAsync(string contentRoot)
    {
        string directory = Directory.CreateTempSubdirectory("chummer-after-run-transfer-restart-").FullName;
        var preferences = new RuntimePreferences();
        preferences.Set("sr5.career.owner.v1", OwnerId.ToString("D"));
        try
        {
            CharacterWorkspaceId originalId;
            Sr5ConditionTransferPending pending;
            WorkspaceStoredDocument saved;
            string path, bytes;
            await using (var first = new NativeRewardRuntime(contentRoot,
                retainedStateDirectory: directory, preferenceStore: preferences))
            {
                await first.Coordinator.InitializeAsync();
                await first.LoadRunnerAsync();
                originalId = first.Id;
                saved = new FileWorkspaceStore(directory).Get(originalId).Value!;
                pending = AfterRunTransferIntent(first);
                InstallAfterRunTransferJournal(first).CreateTransfer(pending);
                path = Directory.GetFiles(Path.Combine(directory, "natural-recovery"), "*.condition").Single();
                bytes = File.ReadAllText(path);
            }

            RewardDoneService? service = null;
            await using var reopened = new NativeRewardRuntime(contentRoot,
                retainedStateDirectory: directory, preferenceStore: preferences,
                rewardDecorator: inner => service = new RewardDoneService(inner));
            var rewardService = service ?? throw new InvalidOperationException("Missing reward observation service.");
            await reopened.Coordinator.InitializeAsync();
            reopened.Id = originalId;
            await reopened.Presenter.LoadAsync(originalId, default);
            var journal = InstallAfterRunTransferJournal(reopened);
            var owner = reopened.Coordinator.State.DisplayOwnerContext
                ?? throw new InvalidOperationException("Restart lost the fixture owner.");
            var model = await reopened.PrepareRewardAsync();
            await model.ConfirmAsync();
            Require(rewardService.CommitCalls == 0 && !model.HasRetainedIntent && model.Checkpoint is null
                && pending.SameOriginal(journal.ReadTransfer(owner, originalId)) && File.ReadAllText(path) == bytes,
                "Restart with a current revision and pending transfer must refuse a new reward before intent or Core dispatch.");
            RequireSameRewardDocument(saved, new FileWorkspaceStore(directory).Get(originalId).Value!);

            // A different runner remains usable while the first original waits.
            await reopened.LoadRunnerAsync(saved.Document.Content.Replace("Native reward runner", "Unrelated transfer runner", StringComparison.Ordinal));
            Require(reopened.Id != originalId, "The unrelated-runner control must select a distinct workspace.");
            var otherReward = await reopened.PrepareRewardAsync();
            await otherReward.ConfirmAsync();
            Require(otherReward.CanContinue && rewardService.CommitCalls == 1 && File.ReadAllText(path) == bytes,
                "A pending transfer must not block an unrelated runner or change the original.");

            // Explicit fixture resolution plus an unrelated owner's record must
            // allow the original runner again; no blocker may be cached.
            reopened.Id = originalId;
            await reopened.Presenter.LoadAsync(originalId, default);
            journal.ClearTransfer(pending);
            var unrelatedOwner = AfterRunTransferIntent(reopened, owner: pending.Review.OwnerId + "-other");
            journal.CreateTransfer(unrelatedOwner);
            var allowed = await reopened.PrepareRewardAsync();
            await allowed.ConfirmAsync();
            Require(allowed.CanContinue && rewardService.CommitCalls == 2 && journal.ReadTransfer(owner, originalId) is null,
                "Resolved transfers and another owner's intent must allow a fresh reward for the original runner.");

            // Exercise the final Commit fence independently of the first read:
            // a transfer appearing during Core lookup must retain both originals.
            await reopened.LoadRunnerAsync(saved.Document.Content.Replace("Native reward runner", "Late transfer runner", StringComparison.Ordinal));
            var lateReward = await reopened.PrepareRewardAsync();
            var lateTransfer = AfterRunTransferIntent(reopened);
            var beforeLate = new FileWorkspaceStore(directory).Get(reopened.Id).Value!;
            rewardService.BeforeLookup = () => { rewardService.BeforeLookup = null; journal.CreateTransfer(lateTransfer); };
            await lateReward.ConfirmAsync();
            var retainedReward = lateReward.Checkpoint;
            Require(rewardService.CommitCalls == 2 && retainedReward?.Phase == Sr5AfterRunRewardCheckpointPhase.Applying
                && lateTransfer.SameOriginal(journal.ReadTransfer(owner, reopened.Id)),
                "A fresh pre-Commit read must stop dispatch and retain the already prepared reward and transfer.");
            int lookups = rewardService.Lookups.Count;
            await lateReward.RecoverAsync();
            Require(rewardService.CommitCalls == 2 && rewardService.Lookups.Count == lookups + 1
                && lateReward.Checkpoint?.CommandDigest == retainedReward!.CommandDigest
                && lateTransfer.SameOriginal(journal.ReadTransfer(owner, reopened.Id)),
                "Original reward inspection must remain read-only while the late transfer waits.");
            RequireSameRewardDocument(beforeLate, new FileWorkspaceStore(directory).Get(reopened.Id).Value!);
            Console.WriteLine("PASS cold host pending transfer: zero reward dispatch, original bytes retained, unrelated runner/owner and resolved controls");
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    public interface ITransferGuardSettlementService : ICharacterAfterRunSettlementService,
        ICharacterAfterRunSettlementRecoveryService { }

    public class TransferGuardSettlementProbe : DispatchProxy
    {
        internal ICharacterAfterRunSettlementService Inner = null!;
        internal int Settles, Lookups;
        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            if (method!.Name == nameof(ICharacterAfterRunSettlementService.Settle)) Settles++;
            if (method.Name == nameof(ICharacterAfterRunSettlementRecoveryService.Lookup)) Lookups++;
            return method.Invoke(Inner, args);
        }
    }

    private static async Task CheckPendingTransferSettlementAdmissionAsync(NativeRewardRuntime runtime,
        Sr5AfterRunRewardPhoneModel originalReward, Sr5AfterRunSettlementDraft draft,
        Sr5AfterRunSettlementReviewPage page)
    {
        var journal = InstallAfterRunTransferJournal(runtime);
        var pending = AfterRunTransferIntent(runtime);
        journal.CreateTransfer(pending);
        string path = Directory.GetFiles(Path.Combine(runtime.StateDirectory, "natural-recovery"), "*.condition").Single();
        string bytes = File.ReadAllText(path);
        var saved = new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!;
        var field = typeof(RunnerSessionCoordinator).GetField("_afterRunSettlementService", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var originalService = (ICharacterAfterRunSettlementService)field.GetValue(runtime.Coordinator)!;
        var service = DispatchProxy.Create<ITransferGuardSettlementService, TransferGuardSettlementProbe>();
        var probe = (TransferGuardSettlementProbe)(object)service;
        probe.Inner = originalService;
        field.SetValue(runtime.Coordinator, service);
        try
        {
            bool refused = false;
            try { await runtime.Coordinator.SettleAfterRunAsync(draft.ToCommand()); }
            catch (Sr5AfterRunMutationBlockedException ex)
            {
                refused = ex.Message.Contains(Sr5CareerFlowStrings.Text("Review recorded Play ammunition and wounds"), StringComparison.Ordinal);
            }
            Require(refused && probe.Settles == 0, "Current revision must not admit settlement dispatch over an unresolved transfer.");
            await InvokePageActionAsync(page, "ApplyAsync");
            var checkpoint = (Sr5AfterRunSettlementCheckpoint)typeof(Sr5AfterRunSettlementReviewPage)
                .GetField("_checkpoint", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!;
            Require(checkpoint.Phase == Sr5CareerCheckpointPhase.Reviewed && probe.Settles == 0
                && IssuedElements(page).OfType<Label>().Single(label => label.AutomationId == "sr5-after-run-review-status")
                    .Text?.Contains(Sr5CareerFlowStrings.Text("Review recorded Play ammunition and wounds"), StringComparison.Ordinal) == true,
                "The page must refuse before Applying custody, preserve review, and show the specific Play recovery route.");
            Require(await runtime.Coordinator.LookupAfterRunAsync(draft.ToCommand()) is not null && probe.Lookups == 1,
                "An unresolved transfer must retain original settlement inspection.");
            await originalReward.RecoverAsync();
            Require(originalReward.CanContinue && File.ReadAllText(path) == bytes
                && pending.SameOriginal(journal.ReadTransfer(runtime.Coordinator.State.DisplayOwnerContext
                    ?? throw new InvalidOperationException("Fixture owner changed."), runtime.Id)),
                "Acknowledged reward inspection must preserve the transfer's exact original.");
            RequireSameRewardDocument(saved, new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!);

            File.WriteAllText(path, "invalid transfer fixture");
            try
            {
                refused = false;
                try { await runtime.Coordinator.SettleAfterRunAsync(draft.ToCommand()); }
                catch (Sr5AfterRunMutationBlockedException) { refused = true; }
                Require(refused && probe.Settles == 0, "Unreadable transfer intent must fail closed without dispatch.");
            }
            finally { File.WriteAllText(path, bytes); }

            journal.ClearTransfer(pending); // Explicit fixture resolution, never application cleanup.
            journal.CreateTransfer(AfterRunTransferIntent(runtime, runner: Guid.NewGuid().ToString("D")));
            Require(runtime.Coordinator.ReadAfterRunConditionTransferBlocker(
                    runtime.Coordinator.State.DisplayOwnerContext, runtime.Id) is null,
                "An unrelated runner's intent must leave the following real settlement control usable.");
            Console.WriteLine("PASS pending transfer settlement host/page refusal, zero dispatch, original inspection and corrupt-journal guard");
        }
        finally { field.SetValue(runtime.Coordinator, originalService); }
    }

    private static async Task NativeRewardCommitReloadsRealPresenterAndShellAsync(string contentRoot)
    {
        await using var runtime = new NativeRewardRuntime(contentRoot);
        await runtime.LoadRunnerAsync();
        var initialReward = new WorkspaceCharacterAfterRunRewardService(new FileWorkspaceStore(runtime.StateDirectory))
            .Read(runtime.Id);
        Require(initialReward.Outcome == CharacterAfterRunRewardOutcome.Available,
            $"Imported canonical runtime document is unavailable to Core rewards: {initialReward.Outcome}; {initialReward.Error}");
        var model = await runtime.PrepareRewardAsync();
        await model.ConfirmAsync();
        Require(model.CanContinue && model.Handoff is not null,
            $"Real native presenter/shell reload did not produce a handoff: {model.Status}; {runtime.Presenter.State.Error}");
        Require(runtime.Coordinator.State.ContentRevision == 2 && runtime.Coordinator.State.SavedRevision == 2
                && runtime.Presenter.State.Progress?.Karma == 38,
            "Actual presenter did not load the committed saved revision and Karma.");
        Require(model.Handoff!.Snapshot.AvailableKarma == 38 && model.Handoff.Snapshot.AvailableNuyen == 13500,
            "Fresh Core balances differ from the committed reward.");
        Require(runtime.Shell.State.ActiveWorkspaceId == runtime.Id,
            "Actual shell did not follow the reloaded runner.");
        var cold = new WorkspaceCharacterAfterRunRewardService(new FileWorkspaceStore(runtime.StateDirectory));
        Require(cold.Read(runtime.Id).Snapshot?.AvailableKarma == 38
                && cold.Lookup(runtime.Id, model.OperationId, model.Checkpoint!.CommandDigest).Receipt is not null,
            "Cold Core file-store read did not find the exact committed reward.");
        var beforeResume = new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!;
        var reopened = runtime.Coordinator.CreateAfterRunRewardModel(DateTime.Now, runtime.Owner);
        await reopened.InitializeAsync();
        Require(reopened.RecordedRewards.Any(r => r.Command.OperationId == model.OperationId),
            "A new native model could not discover the recorded reward.");
        await reopened.ResumeRecordedRewardAsync(model.OperationId);
        Require(reopened.CanContinue && reopened.OperationId == model.OperationId
                && reopened.Checkpoint!.CommandDigest == model.Checkpoint!.CommandDigest,
            "Explicit history resume did not retain the exact original command.");
        RequireSameRewardDocument(beforeResume, new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!);
        Console.WriteLine("PASS native reward commit, actual presenter/shell reload and recorded-history resume");
    }

    private static async Task NativeRewardRefreshFailureRecoversWithoutCreditAsync(string contentRoot, bool cancel,
        IssuedPageUiContext? returning = null)
    {
        await using var runtime = new NativeRewardRuntime(contentRoot);
        // In the app, startup finishes before a player can save a reward.
        // Initializing on the returning page would load the runner from scratch.
        if (returning is not null)
        {
            // The page reads its owner from preferences. Use the same selection
            // as the reward model instead of generating a second test owner.
            runtime.Settings.Set("sr5.career.owner.v1", runtime.Owner.CurrentOwnerId.ToString("D"));
            await runtime.Coordinator.InitializeAsync();
        }
        await runtime.LoadRunnerAsync();
        var model = await runtime.PrepareRewardAsync();
        using var cancellation = new CancellationTokenSource();
        int interruptions = 0;
        EventHandler observer = (_, _) =>
        {
            if (cancel && runtime.Presenter.State.IsBusy && interruptions == 0)
            {
                interruptions++;
                cancellation.Cancel();
            }
        };
        runtime.Presenter.StateChanged += observer;
        runtime.Settings.FailSelectedWorkspaceWrite = !cancel;
        try { await model.ConfirmAsync(cancellation.Token); }
        finally
        {
            runtime.Presenter.StateChanged -= observer;
            runtime.Settings.FailSelectedWorkspaceWrite = false;
        }
        Require(cancel ? interruptions == 1 : runtime.Settings.RejectedWrites == 1,
            "The real native refresh did not reach its controlled interruption boundary.");
        Require(model.Status == Sr5AfterRunRewardPhoneStatus.RefreshRequired && model.Handoff is null
                && model.Checkpoint?.Phase == Sr5AfterRunRewardCheckpointPhase.Applied
                && model.CanRecover && !model.CanRetry && !model.CanConfirm,
            $"Interrupted post-commit refresh lost recovery safety: {model.Status}; {runtime.Presenter.State.Error}");
        var cold = new FileWorkspaceStore(runtime.StateDirectory);
        var committed = cold.Get(runtime.Id).Value!;
        Require(committed.ContentRevision == 2 && committed.SavedRevision == 2
                && committed.Document.AuxiliaryState.CharacterAfterRunRewardReceipts?.Count == 1,
            "The reward was not durably committed before refresh was interrupted.");
        string digest = model.Checkpoint!.CommandDigest;
        Guid operationId = model.OperationId;
        if (returning is not null)
        {
            Require(runtime.Coordinator.CaptureAfterRunReload() is not null,
                "The failed shell refresh must stay recoverable even when the presenter is clean.");
            // Leave Table while its read is queued. It must finish cancellation
            // before the gate opens, preserving recovery for the next page.
            var table = new PhoneTablePage(runtime.Coordinator);
            var stack = new NavigationPage(table);
            await returning.BeginAsyncVoid(() => IssuedPageLifecycle(table, "OnAppearing"));
            await returning.DrainDispatchedAsyncVoidAsync();
            var tableReload = MinimalVisible(table).OfType<Button>()
                .Single(b => b.AutomationId == "sr5-after-run-reload-saved");
            Require(ReferenceEquals(stack.CurrentPage, table) && tableReload.IsEnabled
                && !MinimalVisible(table).Single(v => v.AutomationId == "phone-table-after-run").IsEnabled,
                "Table should offer the saved runner instead of a new reward.");
            var activation = (SemaphoreSlim)typeof(RunnerSessionCoordinator)
                .GetField("_workspaceActivationGate", BindingFlags.Instance | BindingFlags.NonPublic)!
                .GetValue(runtime.Coordinator)!;
            await activation.WaitAsync();
            try
            {
                var reloadWait = returning.BeginAsyncVoid(() => ((IButtonController)tableReload).SendClicked());
                Require(!reloadWait.IsCompleted, "Table reload did not wait for workspace activation.");
                IssuedPageLifecycle(table, "OnDisappearing");
                await reloadWait.WaitAsync(TimeSpan.FromSeconds(5));
            }
            finally
            {
                activation.Release();
            }
            await returning.DrainDispatchedAsyncVoidAsync();
            Require(runtime.Coordinator.CaptureAfterRunReload() is not null,
                "Leaving Table consumed the saved runner reload.");
            RequireSameRewardDocument(committed, cold.Get(runtime.Id).Value!);
            Console.WriteLine("PASS Table departure cancels queued reward reload and preserves recovery");

            // Leave the original model behind and open an independent Career page.
            var page = new Sr5CareerWizardPage(runtime.Coordinator);
            var navigation = new NavigationPage(page);
            await returning.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
            await returning.DrainDispatchedAsyncVoidAsync();
            Button ButtonFor(string id) => MinimalVisible(page).OfType<Button>().Single(b => b.AutomationId == id);
            Require(!ButtonFor("sr5-career-action-after-run").IsEnabled
                && !ButtonFor("sr5-career-action-after-run-governed").IsEnabled,
                "A failed refresh must not enable new rewards.");
            var reload = ButtonFor("sr5-after-run-reload-saved");
            var choices = MinimalVisible(page).OfType<Button>().ToList();
            Require(reload.IsEnabled && choices.IndexOf(reload) < choices.IndexOf(ButtonFor("sr5-career-action-after-run")),
                "Show saved runner recovery before the disabled reward action.");
            await returning.BeginAsyncVoid(() => ((IButtonController)reload).SendClicked());
            await returning.DrainDispatchedAsyncVoidAsync();
            Require(ReferenceEquals(navigation.CurrentPage, page) && runtime.Presenter.State.Error is null
                && runtime.Presenter.State.SavedRevision == 2 && runtime.Presenter.State.Progress?.Karma == 38
                && ButtonFor("sr5-career-action-after-run").IsEnabled
                && !MinimalVisible(page).Any(v => v.AutomationId == "sr5-after-run-reload-saved"),
                "Reload did not restore the clean original selection.");
            RequireSameRewardDocument(committed, cold.Get(runtime.Id).Value!);
            IssuedPageLifecycle(page, "OnDisappearing");
            await returning.BeginAsyncVoid(() => RewardPropagateClick(reload));
            var reopened = await runtime.Coordinator.PrepareAfterRunRewardEntryAsync(allowNewReward: true);
            Require(reopened is not null, "Reopening After Run did not find the reward model.");
            if (reopened!.HasRetainedIntent) await reopened.RecoverAsync();
            else await reopened.ResumeRecordedRewardAsync(operationId);
            Require(reopened.CanContinue && reopened.OperationId == operationId
                && reopened.Checkpoint!.CommandDigest == digest && !reopened.CanConfirm,
                "Reopening After Run lost the original operation.");
            RequireSameRewardDocument(committed, cold.Get(runtime.Id).Value!);
            Console.WriteLine("PASS After Run reopen after interrupted reward refresh, no second credit");
            return;
        }
        Task pending = Task.CompletedTask;
        var view = new Sr5AfterRunRewardView(model, action => pending = action(),
            () => throw new InvalidOperationException("Recovery invoked Done."),
            _ => throw new InvalidOperationException("Recovery entered consequences."),
            _ => throw new InvalidOperationException("Recovery entered Calendar."));
        Require(!RewardElement<View>(view, "sr5-reward-input-section").IsVisible
            && !RewardElement<View>(view, "sr5-reward-review-section").IsVisible
            && !RewardElement<View>(view, "sr5-reward-saved-section").IsVisible
            && !RewardElement<View>(view, "sr5-reward-options").IsVisible
            && RewardElement<Button>(view, "sr5-reward-recover") is { IsVisible: true, IsEnabled: true },
            "Retained-result recovery exposes new inputs/review/success or hides its recovery action.");
        var retained = model.Checkpoint;
        RewardPropagateClick(RewardElement<Button>(view, "sr5-reward-change"));
        await pending;
        Require(ReferenceEquals(model.Checkpoint, retained) && model.HasRetainedIntent && !model.CanEdit
            && model.OperationId == operationId && model.Checkpoint!.CommandDigest == digest,
            "A retained Change callback cleared or replaced the uncertain saved-result intent.");
        RequireSameRewardDocument(committed, cold.Get(runtime.Id).Value!);
        ((IButtonController)RewardElement<Button>(view, "sr5-reward-recover")).SendClicked();
        await pending;
        Require(model.CanContinue && model.Status == Sr5AfterRunRewardPhoneStatus.Recorded
                && runtime.Presenter.State.Error is null && runtime.Presenter.State.Progress?.Karma == 38
                && runtime.Presenter.State.SavedRevision == 2 && runtime.Shell.State.ActiveWorkspaceId == runtime.Id
                && model.OperationId == operationId && model.Checkpoint!.CommandDigest == digest,
            $"Real reload/lookup did not recover the committed reward: {model.Status}; {runtime.Presenter.State.Error}");
        Require(RewardElement<View>(view, "sr5-reward-saved-section").IsVisible
            && !RewardElement<View>(view, "sr5-reward-input-section").IsVisible
            && !RewardElement<View>(view, "sr5-reward-review-section").IsVisible
            && !RewardElement<View>(view, "sr5-reward-options").IsVisible,
            "Read-only recovery did not lead to the saved stage with fresh folded continuations.");
        RequireSameRewardDocument(committed, new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!);
        Console.WriteLine($"PASS native reward refresh {(cancel ? "cancellation" : "preferences failure")} and exact read-only recovery");
    }

    private static void RequireSameRewardDocument(WorkspaceStoredDocument before, WorkspaceStoredDocument after)
    {
        Require(before.ContentRevision == after.ContentRevision && before.SavedRevision == after.SavedRevision
                && before.Document.Content == after.Document.Content
                && before.Document.AuxiliaryStateDigest == after.Document.AuxiliaryStateDigest,
            "Native refresh/recovery changed the persisted character or reward ledger.");
    }

    public class CreationPageAccount : StrictPageProxy, IAndroidAccountAiPreferenceTransport
    {
        internal AndroidAccountAiPreferenceResult AiRead = new("ready", new(true, 0, Guid.Empty));
        internal int AiReads;
        public Task<AndroidAccountAiPreferenceResult> ReadAiPreferenceAsync(OwnerContextStamp owner,
            Func<bool> current, CancellationToken cancellationToken = default)
        {
            AiReads++;
            return Task.FromResult(current() && !cancellationToken.IsCancellationRequested
                ? AiRead : new AndroidAccountAiPreferenceResult("stale"));
        }

        public Task<AndroidAccountAiPreferenceResult> UpdateAiPreferenceAsync(OwnerContextStamp owner,
            Chummer.Run.Contracts.Community.UpdateAccountAiPreferenceRequest update, Func<bool> current,
            CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("The creation dashboard cannot write account preferences.");

        private AndroidAccountLinkSnapshot _snapshot = new(AndroidAccountLinkStatus.Unlinked, "Test device");
        public AndroidAccountLinkStatus Status
        {
            get => _snapshot.Status;
            set => _snapshot = _snapshot with { Status = value };
        }

        public static IAndroidAccountLinkService For(AndroidAccountLinkStatus status)
        {
            var service = DispatchProxy.Create<IAndroidAccountLinkService, CreationPageAccount>();
            ((CreationPageAccount)(object)service).Status = status;
            return service;
        }

        protected override object? Invoke(MethodInfo? method, object?[]? args)
            => method?.Name == "get_Snapshot" ? _snapshot : base.Invoke(method, args);
    }

    private sealed class NativeRewardRuntime : IAsyncDisposable
    {
        private readonly Dictionary<string, string?> _environment = new();
        private readonly IPreferences _priorPreferences;
        private readonly MethodInfo _setPreferences;
        private readonly ServiceProvider _provider;
        private readonly bool _preserveState;
        public readonly CreationCompletionCustodyJournal CompletionCustody;
        public string StateDirectory { get; }
        public readonly TestOwner Owner = new(OwnerId);
        public readonly RuntimePreferences Settings = new();
        public readonly IChummerClient Client;
        public ICharacterSourceDataResolver SourceResolver => _provider.GetRequiredService<ICharacterSourceDataResolver>();
        public readonly CharacterOverviewPresenter Presenter;
        public readonly ShellPresenter Shell;
        public readonly RunnerSessionCoordinator Coordinator;
        public AndroidLinkedCharacterIntentJournal LinkedJournal { get; }
        internal AndroidLocalRunnerAdoptionService? LocalAdoption { get; }
        internal IServiceProvider Services => _provider;
        public ICharacterCareerReputationService ReputationService => _provider.GetRequiredService<ICharacterCareerReputationService>();
        public CharacterWorkspaceId Id;

        public NativeRewardRuntime(string contentRoot, bool governedConsequences = false, bool reputation = false,
            Func<ICharacterCareerReputationService, ICharacterCareerReputationService>? reputationDecorator = null,
            Action<string>? creationSkillsSeed = null,
            Func<IOwnerBoundCharacterCreationSkillsService, IOwnerBoundCharacterCreationSkillsService>? skillsDecorator = null,
            IAndroidLinkedCharacterFileService? linkedCharacters = null,
            Func<IAndroidLinkedWorkspaceReader, IAndroidLinkedWorkspaceReader>? linkedReaderDecorator = null,
            Func<string, AndroidLinkedCharacterIntentJournal>? linkedJournalFactory = null,
            Chummer.Application.Owners.IOwnerContextAccessor? linkedOwners = null,
            bool creationContacts = false,
            Func<IOwnerBoundCharacterCreationContactsService, IOwnerBoundCharacterCreationContactsService>? contactsDecorator = null,
            bool creationBootstrap = false,
            Func<IOwnerBoundCharacterCreationBootstrapService, IOwnerBoundCharacterCreationBootstrapService?>? bootstrapDecorator = null,
            IOverviewCommandDispatcher? bootstrapCommandDispatcher = null,
            IDesktopWorkspaceRoamingSync? persistenceRoaming = null,
            IAndroidDocumentService? outputDocuments = null,
            IAndroidSystemService? outputSystem = null,
            IAndroidAccountLinkService? accountService = null,
            bool creationFinalization = false,
            Func<IOwnerBoundCharacterCreationFinalizationService, IOwnerBoundCharacterCreationFinalizationService>? finalizationDecorator = null,
            Func<Chummer.Application.Owners.IOwnerContextAccessor, Chummer.Application.Owners.IOwnerContextAccessor?>? damageJournalAccessorDecorator = null,
            bool creationPrerequisite = false,
            Func<IOwnerBoundCharacterCreationPrerequisiteService, IOwnerBoundCharacterCreationPrerequisiteService?>? prerequisiteDecorator = null,
            bool productionCreationOverview = false,
            Func<IOwnerBoundCharacterCreationQualitiesService, IOwnerBoundCharacterCreationQualitiesService>? qualitiesDecorator = null,
            Func<IOwnerBoundCharacterCreationKarmaMetatypeService, IOwnerBoundCharacterCreationKarmaMetatypeService>? karmaDecorator = null,
            Func<IOwnerBoundCharacterCreationMagicResonanceService, IOwnerBoundCharacterCreationMagicResonanceService>? magicDecorator = null,
            Func<ISr6CreationFoundationService, ISr6CreationFoundationService>? sr6Decorator = null,
            Func<IOwnerBoundCharacterCreationLifeModuleFinalizationService, IOwnerBoundCharacterCreationLifeModuleFinalizationService>? lifeCompletionDecorator = null,
            Action? beforeShellWorkspaceList = null,
            IAndroidImageDocumentService? originSceneDocuments = null,
            bool creationAttributes = false,
            Func<IOwnerBoundCharacterCreationAttributesService, IOwnerBoundCharacterCreationAttributesService>? attributesDecorator = null,
            bool creationSkills = false,
            bool lifeModuleInputDrafts = false,
            Func<Chummer.Application.LifeModules.IOwnerBoundLifeModuleBookService,
                Chummer.Application.LifeModules.IOwnerBoundLifeModuleBookService>? lifeBookDecorator = null,
            bool localRunnerAdoption = false,
            Func<IOwnerBoundLifeModuleOriginService, IOwnerBoundLifeModuleOriginService>? lifeOriginDecorator = null,
            Func<IOwnerBoundCharacterCreationLifeModuleFinalizationService,
                IOwnerBoundCharacterCreationLifeModuleFinalizationService>? foundationReaderDecorator = null,
            Func<IChummerClient, ICareerQualityAtomicWorkspace>? careerQualityWorkspaceFactory = null,
            Func<ICharacterCreationResourcesInteractionPresenter, ICharacterCreationResourcesInteractionPresenter>? resourcesDecorator = null,
            Func<ICharacterCreationGearInteractionPresenter, ICharacterCreationGearInteractionPresenter>? gearDecorator = null,
            bool creationLifestyles = false,
            Func<IOwnerBoundCharacterCreationLifestylesService,
                IOwnerBoundCharacterCreationLifestylesService>? lifestylesDecorator = null,
            bool careerSkillGroups = false,
            bool creationCompletion = false,
            Func<IOwnerBoundCharacterCreationCompletionReader,
                IOwnerBoundCharacterCreationCompletionReader>? completionReaderDecorator = null,
            Func<IOwnerBoundCharacterCreationCompletionService,
                IOwnerBoundCharacterCreationCompletionService>? completionServiceDecorator = null,
            Func<IOwnerBoundCharacterCreationLoadoutService, IOwnerBoundCharacterCreationLoadoutService>? loadoutDecorator = null,
            string? retainedStateDirectory = null, bool retainedRuleSources = false,
            ICharacterSustainedSpellService? sustainedSpellService = null, bool durablePlay = false, Func<ISessionClient, ISessionClient>? localPlayClientDecorator = null,
            ICharacterCareerGearEquipmentService? beforeRunGearService = null,
            bool localRosterMetadata = false,
            bool careerGearPurchases = false, bool beforeRunGear = false, bool runContacts = false,
            bool careerAugmentationPurchases = false,
            ISr5SessionRecoveryBridge? sessionRecovery = null, IPreferences? preferenceStore = null,
            IAndroidPdfShareService? pdfShare = null,
            Func<ISr6CareerAttributeAdvancementService, ISr6CareerAttributeAdvancementService>? sr6CareerAttributeDecorator = null,
            bool realNaturalRecovery = false,
            Func<ICharacterAfterRunRewardService, ICharacterAfterRunRewardService>? rewardDecorator = null,
            Func<ISr5CareerAugmentationWorkspaceStore, ISr5CareerAugmentationWorkspaceStore>? augmentationStoreDecorator = null,
            Func<ISr5CareerAugmentationPurchaseJournal, ISr5CareerAugmentationPurchaseJournal>? augmentationJournalDecorator = null,
            Func<ICharacterCareerMartialAcquisitionService, ICharacterCareerMartialAcquisitionService>? martialAcquisitionDecorator = null,
            ICharacterCareerFocusBondingService? focusBonding = null,
            ICharacterCareerCustomDrugPurchaseService? dosePurchases = null, bool implantCommerce = false,
            Func<IServiceProvider, IDesktopWorkspaceRoamingSync>? persistenceRoamingFactory = null,
            bool ownerBoundRewards = false,
            ICharacterCareerSpellLearningService? spellLearning = null,
            ICharacterCareerComplexFormLearningService? complexFormLearning = null,
            Func<IShellPresenter, IShellPresenter>? coordinatorShell = null,
            Func<IServiceProvider, IOwnerBoundWorkspaceRuleEnvironmentClient>? ruleEnvironmentsFactory = null,
            WorkspaceOriginTrustConfiguration? originTrustConfiguration = null, bool careerLifestyles = false)
        {
            Require(!realNaturalRecovery || durablePlay && retainedRuleSources && sessionRecovery is null,
                "Real recovery requires durable Play, retained rules and the production bridge.");
            _priorPreferences = Preferences.Default;
            _setPreferences = typeof(Preferences).GetMethod("SetDefault",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
                ?? throw new InvalidOperationException("MAUI Preferences test adapter entry is unavailable.");
            _preserveState = retainedStateDirectory is not null;
            StateDirectory = retainedStateDirectory ?? Directory.CreateTempSubdirectory("chummer-native-reward-runtime-").FullName;
            try
            {
                _setPreferences.Invoke(null, [preferenceStore ?? Settings]);
                SetEnvironment("CHUMMER_STATE_PATH", StateDirectory);
                SetEnvironment("CHUMMER_WORKSPACE_STORE_PATH", StateDirectory);
                SetEnvironment("CHUMMER_CLIENT_MODE", "local");
                SetEnvironment("CHUMMER_DESKTOP_CLIENT_MODE", "local");
                creationSkillsSeed?.Invoke(StateDirectory);
                var services = new ServiceCollection();
                if (careerSkillGroups)
                {
                    // Match the actual MauiProgram atomic workspace composition.
                    services.AddSingleton<IAndroidCareerSkillGroupSettingsCatalog,
                        PreferencesAndroidCareerSkillGroupSettingsCatalog>();
                    services.AddSingleton<ICharacterCareerSkillGroupAdvanceWorkspace,
                        AndroidCharacterCareerSkillGroupAdvanceWorkspace>();
                }
                services.AddChummerLocalRuntimeClient(contentRoot, contentRoot, useLocalRosterMetadata: localRosterMetadata);
                services.Replace(retainedRuleSources
                    ? ServiceDescriptor.Singleton<IWorkspaceStore>(provider => FileWorkspaceStore.CreateWithRetainedRuleSources(
                        StateDirectory, provider.GetRequiredService<ICharacterFileQueries>(),
                        originTrustConfiguration?.Create(Path.Combine(StateDirectory, "app-no-backup", "workspace-origin-custody"))
                            ?? new FileWorkspaceStore.OriginTrustDomain(Path.Combine(StateDirectory, "app-no-backup", "workspace-origin-custody"))))
                    : ServiceDescriptor.Singleton<IWorkspaceStore>(new FileWorkspaceStore(StateDirectory)));
                if (linkedOwners is not null)
                    services.Replace(ServiceDescriptor.Singleton(linkedOwners));
                if (martialAcquisitionDecorator is not null || dosePurchases is not null || careerLifestyles)
                {
                    // Match MauiProgram by taking the lease from the same owner accessor.
                    services.Replace(ServiceDescriptor.Singleton<IOwnerContextLeaseAccessor>(provider =>
                        (IOwnerContextLeaseAccessor)provider.GetRequiredService<IOwnerContextAccessor>()));
                }
                if (persistenceRoaming is not null)
                    services.Replace(ServiceDescriptor.Singleton(persistenceRoaming));
                if (persistenceRoamingFactory is not null)
                    services.Replace(ServiceDescriptor.Singleton<IDesktopWorkspaceRoamingSync>(persistenceRoamingFactory));
                if (reputation)
                {
                    Settings.Set("sr5.career.owner.v1", OwnerId.ToString("D"));
                    services.AddSingleton(provider => Sr5CareerReputationJournal.CreateDefault(StateDirectory,
                        provider.GetRequiredService<ICharacterCareerReputationService>()));
                }
                if (governedConsequences)
                {
                    Settings.Set("sr5.career.owner.v1", OwnerId.ToString("D"));
                    services.AddSingleton(provider => new Sr5AfterRunManualProposalSource(
                        // Match MauiProgram's owner-bound snapshot/context used by Core quotes.
                        new AndroidAfterRunWorkspaceSnapshotSource(provider.GetRequiredService<IWorkspaceStore>(),
                            provider.GetRequiredService<IOwnerContextAccessor>()),
                        new FileSr5AfterRunManualProposalBackend(StateDirectory)));
                    services.Replace(ServiceDescriptor.Singleton<ICharacterAfterRunSettlementProposalProjectionSource>(
                        provider => provider.GetRequiredService<Sr5AfterRunManualProposalSource>()));
                }
                services.AddSingleton<ICommandAvailabilityEvaluator, DefaultCommandAvailabilityEvaluator>();
                services.AddSingleton<IShellSurfaceResolver, ShellSurfaceResolver>();
                // Match MauiProgram: presenter and native host share one real
                // session coordinator. Separate instances leave native reads
                // without an active workspace and must fail closed.
                services.AddSingleton<IWorkspaceOperationCoordinator, WorkspaceOperationCoordinator>();
                services.AddChummerWorkspaceRecovery();
                if (careerLifestyles)
                {
                    // Same Core services and app-private durable journals as MauiProgram.
                    services.AddSingleton(new CareerLifestyleMaintenanceJournal(
                        Path.Combine(StateDirectory, "career-lifestyle-maintenance")));
                    services.AddSingleton(new CareerLifestylePaymentJournal(
                        Path.Combine(StateDirectory, "career-lifestyle-payments")));
                }
                if (durablePlay)
                {
                    services.RemoveAll<FileSessionLedgerStore>();
                    services.AddSingleton(_ => new FileSessionLedgerStore(StateDirectory));
                }
                if (realNaturalRecovery)
                {
                    // Same recovery composition as MauiProgram, scoped to this fixture's private state.
                    services.AddSingleton<ICharacterSr5NaturalRecoveryService>(provider => new CharacterSr5NaturalRecoveryService(
                        provider.GetRequiredService<IWorkspaceStore>(), provider.GetRequiredService<ICharacterSourceDataResolver>(),
                        new Sr5NaturalRecoveryOwnerAdmission((IOwnerContextLeaseAccessor)provider.GetRequiredService<IOwnerContextAccessor>())));
                    services.AddSingleton<ISr5SessionRecoveryBridge>(provider => new Sr5SessionRecoveryBridge(
                        (FileWorkspaceStore)provider.GetRequiredService<IWorkspaceStore>(),
                        (Chummer.Application.Session.WorkspaceSessionPlayAuthorityResolver)provider.GetRequiredService<Chummer.Application.Session.ISessionPlayAuthorityResolver>(),
                        provider.GetRequiredService<ICharacterSourceDataResolver>(),
                        (IOwnerContextLeaseAccessor)provider.GetRequiredService<IOwnerContextAccessor>(),
                        provider.GetRequiredService<Chummer.Application.Session.ISessionPlayStore>(),
                        provider.GetRequiredService<Chummer.Application.Session.DurableSessionPlayService>()));
                    services.AddSingleton(new Sr5NaturalRecoveryJournal(Path.Combine(StateDirectory, "natural-recovery")));
                }

                if (careerAugmentationPurchases)
                {
                    services.AddSingleton(provider => new CareerCommerceOwnerAdmission(
                        (IOwnerContextLeaseAccessor)provider.GetRequiredService<IOwnerContextAccessor>()));
                    services.AddSingleton<ISr5CareerAugmentationWorkspaceStore>(provider =>
                    {
                        var augmentationStore = new AndroidSr5CareerCyberwareWorkspaceStore(
                            provider.GetRequiredService<IWorkspaceStore>(), provider.GetRequiredService<CareerCommerceOwnerAdmission>());
                        return augmentationStoreDecorator?.Invoke(augmentationStore) ?? augmentationStore;
                    });
                    services.AddSingleton<ISr5CareerCyberwareWorkspaceStore, AndroidSr5CareerCyberwareWorkspaceStore>();
                    services.AddSingleton<ISr5CareerCyberwarePurchaseCheckpointStore, PreferencesSr5CareerCyberwarePurchaseCheckpointStore>();
                    services.AddSingleton<Sr5CareerCyberwarePurchaseService>();
                    services.AddSingleton<ISr5CareerAugmentationOwnerContext, AndroidSr5CareerAugmentationOwnerContext>();
                    services.AddSingleton<ISr5CareerAugmentationPurchaseJournal>(_ =>
                    {
                        var augmentationJournal = new Sr5CareerAugmentationPurchaseJournal(Path.Combine(StateDirectory, "career-bioware-purchases"));
                        return augmentationJournalDecorator?.Invoke(augmentationJournal) ?? augmentationJournal;
                    });
                    services.AddSingleton<Sr5CareerAugmentationPurchaseService>();
                }
                _provider = services.BuildServiceProvider();
                // Persistence and the native coordinator must share the sync
                // built from this runtime's retained store and rule services.
                if (persistenceRoamingFactory is not null)
                    persistenceRoaming = _provider.GetRequiredService<IDesktopWorkspaceRoamingSync>();
                if (beforeRunGear)
                    beforeRunGearService ??= _provider.GetRequiredService<ICharacterCareerGearEquipmentService>();
                Client = _provider.GetRequiredService<IChummerClient>();
                Require(Client is InProcessChummerClient, "Runtime integration must never use a network client.");
                Shell = new ShellPresenter(beforeShellWorkspaceList is null ? Client
                    : ObservedShellClientProxy.Wrap(Client, beforeShellWorkspaceList));
                var operations = _provider.GetRequiredService<IWorkspaceOperationCoordinator>();
                var boundBootstrap = creationBootstrap ? _provider.GetRequiredService<IOwnerBoundCharacterCreationBootstrapService>() : null;
                var productionFinalization = productionCreationOverview
                    ? finalizationDecorator?.Invoke(_provider.GetRequiredService<IOwnerBoundCharacterCreationFinalizationService>())
                        ?? _provider.GetRequiredService<IOwnerBoundCharacterCreationFinalizationService>()
                    : null;
                Presenter = new CharacterOverviewPresenter(Client, shellPresenter: Shell,
                    // MauiProgram resolves the presenter through DI. The fallback
                    // catalog has no Combat condition monitor to restore.
                    shellCatalogResolver: realNaturalRecovery
                        ? _provider.GetRequiredService<Chummer.Contracts.Rulesets.IRulesetShellCatalogResolver>()
                        : null,
                    characterSourceDataResolver: _provider.GetRequiredService<ICharacterSourceDataResolver>(),
                    workspaceOverviewLoader: _provider.GetRequiredService<IWorkspaceOverviewLoader>(),
                    commandDispatcher: bootstrapCommandDispatcher,
                    workspaceOperationCoordinator: operations,
                    workspaceOverviewStateFactory: productionCreationOverview ? new WorkspaceOverviewStateFactory(
                        _provider.GetRequiredService<ICharacterCreationFoundationService>(),
                        _provider.GetService<ICharacterCreationContactsService>(),
                        _provider.GetService<ICharacterCreationQualitiesService>(),
                        _provider.GetService<ICharacterCreationMagicResonanceService>(),
                        ownerBoundCreationContactsService: _provider.GetRequiredService<IOwnerBoundCharacterCreationContactsService>(),
                        ownerBoundCreationFinalizationService: productionFinalization,
                        ownerBoundCreationLifestylesReader: _provider.GetRequiredService<IOwnerBoundCharacterCreationLifestylesReader>(),
                        ownerBoundFoundationReader: foundationReaderDecorator?.Invoke(
                            _provider.GetRequiredService<IOwnerBoundCharacterCreationLifeModuleFinalizationService>())
                            ?? _provider.GetRequiredService<IOwnerBoundCharacterCreationLifeModuleFinalizationService>(),
                        ownerBoundCreationQualitiesService: _provider.GetRequiredService<IOwnerBoundCharacterCreationQualitiesService>(),
                        ownerBoundCreationMagicResonanceService: _provider.GetRequiredService<IOwnerBoundCharacterCreationMagicResonanceService>())
                        : creationContacts ? new WorkspaceOverviewStateFactory(
                        creationContactsService: _provider.GetRequiredService<ICharacterCreationContactsService>(),
                        ownerBoundCreationContactsService: _provider.GetRequiredService<IOwnerBoundCharacterCreationContactsService>()) : null,
                    characterCreationBootstrapService: creationBootstrap ? _provider.GetRequiredService<ICharacterCreationBootstrapService>() : null,
                    characterCreationBootstrapActivationService: creationBootstrap ? _provider.GetRequiredService<ICharacterCreationBootstrapActivationService>() : null,
                    ownerBoundCharacterCreationBootstrapService: boundBootstrap is null ? null
                        : bootstrapDecorator is null ? boundBootstrap : bootstrapDecorator(boundBootstrap),
                    sr6CareerAttributeRecoveryStore: _provider.GetService<ISr6CareerAttributeRecoveryStore>());
                ICharacterCreationContactsInteractionPresenter? contactsPresenter = null;
                if (creationContacts)
                {
                    var boundContacts = _provider.GetRequiredService<IOwnerBoundCharacterCreationContactsService>();
                    contactsPresenter = new CharacterCreationContactsInteractionPresenter(
                        _provider.GetRequiredService<ICharacterCreationContactsService>(),
                        contactsDecorator?.Invoke(boundContacts) ?? boundContacts);
                }
                var store = _provider.GetRequiredService<IWorkspaceStore>();
                var reputationService = reputation ? _provider.GetRequiredService<ICharacterCareerReputationService>() : null;
                if (reputationService is not null && reputationDecorator is not null)
                    reputationService = reputationDecorator(reputationService);
                ICharacterAfterRunRewardService rewardService = runContacts || ownerBoundRewards
                    ? new WorkspaceCharacterAfterRunRewardService(store,
                        (IOwnerContextLeaseAccessor)_provider.GetRequiredService<IOwnerContextAccessor>())
                    : new WorkspaceCharacterAfterRunRewardService(store);
                if (rewardDecorator is not null) rewardService = rewardDecorator(rewardService);
                var checkpoints = governedConsequences || reputation ? Sr5AfterRunRewardCheckpointStore.CreateDefault(StateDirectory)
                    : new Sr5AfterRunRewardCheckpointStore(
                    new FileSr5AfterRunRewardJournalBackend(StateDirectory),
                    new Sr5CareerMutationOwnerStore(new MemoryBackend()));
                LinkedJournal = linkedJournalFactory?.Invoke(StateDirectory)
                    ?? new AndroidLinkedCharacterIntentJournal(StateDirectory);
                IAndroidLinkedWorkspaceReader linkedReader = new AndroidLinkedWorkspaceReader(Client, store,
                    _provider.GetRequiredService<Chummer.Application.Owners.IOwnerContextAccessor>(),
                    _provider.GetRequiredService<IRulesetWorkspaceCodecResolver>());
                if (linkedReaderDecorator is not null) linkedReader = linkedReaderDecorator(linkedReader);
                var originReadings = new OriginBookReadingStore(StateDirectory);
                var originScenes = new OriginBookSceneStore(StateDirectory);
                var originTimeline = new FileOriginDossierDraftTimelineStore(StateDirectory);
                var completionDrafts = new LifeModuleCompletionDraftStore(StateDirectory);
                if (localRunnerAdoption)
                    LocalAdoption = new AndroidLocalRunnerAdoptionService(StateDirectory, store,
                        _provider.GetRequiredService<Chummer.Application.Owners.IOwnerContextAccessor>(),
                        _provider.GetRequiredService<IOwnerBoundLifeModuleOriginService>(), originReadings,
                        originScenes, originTimeline, completionDrafts, _provider.GetRequiredService<ICharacterFileQueries>());
                string custodyDirectory = Path.Combine(StateDirectory, "completion-private");
                CompletionCustody = CreationCompletionCustodyJournal.CreateForPrivateDirectory(() => custodyDirectory);
                Coordinator = new RunnerSessionCoordinator(Presenter, Client, operations,
                    new CharacterCreationFoundationInteractionPresenter(
                        _provider.GetRequiredService<ICharacterCreationFoundationService>()),
                    contactsPresenter!, creationLifestyles ? new CharacterCreationLifestylesInteractionPresenter(
                        _provider.GetRequiredService<ICharacterCreationLifestylesService>(),
                        lifestylesDecorator?.Invoke(_provider.GetRequiredService<IOwnerBoundCharacterCreationLifestylesService>())
                            ?? _provider.GetRequiredService<IOwnerBoundCharacterCreationLifestylesService>()) : null!, null!,
                    coordinatorShell?.Invoke(Shell) ?? Shell,
                    _provider.GetRequiredService<IShellSurfaceResolver>(),
                    _provider.GetRequiredService<ICommandAvailabilityEvaluator>(),
                    outputDocuments!, linkedCharacters!, outputSystem!, accountService ?? CreationPageAccount.For(AndroidAccountLinkStatus.Unlinked),
                    new CharacterRosterFavoritePresenter(new FileCharacterRosterFavoriteStore(StateDirectory)),
                    new ApplicationDeleteConfirmationPresenter(new FileApplicationDeleteConfirmationStore(StateDirectory, new Version(0, 1))),
                    creationResourcesPresenter: resourcesDecorator?.Invoke(new CharacterCreationResourcesInteractionPresenter(
                        _provider.GetRequiredService<ICharacterCreationResourcesService>(),
                        _provider.GetRequiredService<IOwnerBoundCharacterCreationResourcesService>()))
                        ?? new CharacterCreationResourcesInteractionPresenter(
                            _provider.GetRequiredService<ICharacterCreationResourcesService>(),
                            _provider.GetRequiredService<IOwnerBoundCharacterCreationResourcesService>()),
                    creationGearPresenter: gearDecorator?.Invoke(new CharacterCreationGearInteractionPresenter(
                        _provider.GetRequiredService<ICharacterCreationGearService>(),
                        _provider.GetRequiredService<IOwnerBoundCharacterCreationGearService>())) ?? new CharacterCreationGearInteractionPresenter(
                        _provider.GetRequiredService<ICharacterCreationGearService>(),
                        _provider.GetRequiredService<IOwnerBoundCharacterCreationGearService>()),
                    creationAugmentationService: _provider.GetRequiredService<CharacterCreationAugmentationService>(),
                    creationLoadoutPresenter: new CharacterCreationLoadoutInteractionPresenter(
                        loadoutDecorator?.Invoke(_provider.GetRequiredService<IOwnerBoundCharacterCreationLoadoutService>())
                            ?? _provider.GetRequiredService<IOwnerBoundCharacterCreationLoadoutService>()),
                    afterRunSettlementService: governedConsequences ? _provider.GetRequiredService<ICharacterAfterRunSettlementService>() : null,
                    afterRunProposalCatalog: governedConsequences ? _provider.GetRequiredService<Sr5AfterRunManualProposalSource>() : null,
                    // Contacts retain private rule sources and may use a linked owner.
                    // Match MauiProgram's guarded reward service for that journey.
                    afterRunRewardService: rewardService,
                    afterRunRewardCheckpoints: checkpoints,
                    ownerBoundCreationAttributesService: creationAttributes
                        ? attributesDecorator?.Invoke(_provider.GetRequiredService<IOwnerBoundCharacterCreationAttributesService>())
                            ?? _provider.GetRequiredService<IOwnerBoundCharacterCreationAttributesService>() : null,
                    creationSkillsService: creationSkillsSeed is null ? null
                        : _provider.GetRequiredService<ICharacterCreationSkillsService>(),
                    ownerBoundCreationSkillsService: creationSkills || creationSkillsSeed is not null
                        ? skillsDecorator?.Invoke(_provider.GetRequiredService<IOwnerBoundCharacterCreationSkillsService>())
                            ?? _provider.GetRequiredService<IOwnerBoundCharacterCreationSkillsService>() : null,
                    creationFinalizationService: creationFinalization || productionCreationOverview
                        ? _provider.GetRequiredService<ICharacterCreationFinalizationService>() : null,
                    ownerBoundCreationQualitiesService: productionCreationOverview
                        ? qualitiesDecorator?.Invoke(_provider.GetRequiredService<IOwnerBoundCharacterCreationQualitiesService>())
                            ?? _provider.GetRequiredService<IOwnerBoundCharacterCreationQualitiesService>() : null,
                    ownerBoundCreationMagicResonanceService: magicDecorator?.Invoke(
                        _provider.GetRequiredService<IOwnerBoundCharacterCreationMagicResonanceService>())
                        ?? _provider.GetRequiredService<IOwnerBoundCharacterCreationMagicResonanceService>(),
                    careerReputationService: reputationService,
                    careerReputationJournal: reputation ? _provider.GetRequiredService<Sr5CareerReputationJournal>() : null,
                    linkedCharacterJournal: LinkedJournal,
                    linkedWorkspaceReader: linkedReader,
                    ownerBoundCreationFinalizationService: productionCreationOverview ? productionFinalization : creationFinalization
                        ? finalizationDecorator?.Invoke(_provider.GetRequiredService<IOwnerBoundCharacterCreationFinalizationService>())
                            ?? _provider.GetRequiredService<IOwnerBoundCharacterCreationFinalizationService>() : null,
                    naturalRecovery: realNaturalRecovery ? _provider.GetRequiredService<ICharacterSr5NaturalRecoveryService>() : null,
                    naturalRecoveryJournal: realNaturalRecovery ? _provider.GetRequiredService<Sr5NaturalRecoveryJournal>() : null,
                    sessionRecovery: realNaturalRecovery ? _provider.GetRequiredService<ISr5SessionRecoveryBridge>() : sessionRecovery,
                    pdfShareService: pdfShare,
                    damageJournalOwnerAccessor: damageJournalAccessorDecorator is null
                        ? _provider.GetRequiredService<Chummer.Application.Owners.IOwnerContextAccessor>()
                        : damageJournalAccessorDecorator(_provider.GetRequiredService<Chummer.Application.Owners.IOwnerContextAccessor>()),
                    ownerBoundCreationPrerequisiteService: !creationPrerequisite ? null
                        : prerequisiteDecorator is null
                            ? _provider.GetRequiredService<IOwnerBoundCharacterCreationPrerequisiteService>()
                            : prerequisiteDecorator(_provider.GetRequiredService<IOwnerBoundCharacterCreationPrerequisiteService>()),
                    ownerBoundCreationKarmaService: karmaDecorator?.Invoke(
                        _provider.GetRequiredService<IOwnerBoundCharacterCreationKarmaMetatypeService>()),
                    sr6CreationFoundationService: sr6Decorator?.Invoke(_provider.GetRequiredService<ISr6CreationFoundationService>())
                        ?? _provider.GetRequiredService<ISr6CreationFoundationService>(),
                    sr6CareerAttributes: sr6CareerAttributeDecorator?.Invoke(_provider.GetRequiredService<ISr6CareerAttributeAdvancementService>())
                        ?? _provider.GetService<ISr6CareerAttributeAdvancementService>(),
                    sr6CareerAttributePending: new Sr6CareerAttributePendingStore(Path.Combine(StateDirectory, "sr6-career-attributes")),
                    lifeModuleFinalizationService: lifeCompletionDecorator?.Invoke(
                        _provider.GetRequiredService<IOwnerBoundCharacterCreationLifeModuleFinalizationService>()),
                    lifeModuleBookService: lifeBookDecorator?.Invoke(
                        _provider.GetRequiredService<Chummer.Application.LifeModules.IOwnerBoundLifeModuleBookService>())
                        ?? _provider.GetRequiredService<Chummer.Application.LifeModules.IOwnerBoundLifeModuleBookService>(),
                    lifeModuleInputDrafts: lifeModuleInputDrafts ? completionDrafts : null,
                    originLifeModuleRuntime: lifeCompletionDecorator is null && lifeOriginDecorator is null ? null : new OriginDossierLifeModulePhoneRuntime(
                        lifeOriginDecorator?.Invoke(_provider.GetRequiredService<IOwnerBoundLifeModuleOriginService>())
                            ?? _provider.GetRequiredService<IOwnerBoundLifeModuleOriginService>(),
                        originTimeline),
                    originBookReadings: originReadings,
                    originBookScenes: originScenes,
                    originSceneDocuments: originSceneDocuments,
                    localRunnerAdoptionService: LocalAdoption,
                    careerQualityWorkspace: careerQualityWorkspaceFactory?.Invoke(Client),
                    careerSkillGroupService: careerSkillGroups
                        ? _provider.GetRequiredService<ICharacterCareerSkillGroupAdvanceService>() : null,
                    creationCompletionReader: creationCompletion
                        ? completionReaderDecorator?.Invoke(_provider.GetRequiredService<IOwnerBoundCharacterCreationCompletionReader>())
                            ?? _provider.GetRequiredService<IOwnerBoundCharacterCreationCompletionReader>() : null,
                    creationCompletionService: creationCompletion
                        ? completionServiceDecorator?.Invoke(_provider.GetRequiredService<IOwnerBoundCharacterCreationCompletionService>())
                            ?? _provider.GetRequiredService<IOwnerBoundCharacterCreationCompletionService>() : null,
                    completionCustody: CompletionCustody,
                    ruleEnvironments: ruleEnvironmentsFactory?.Invoke(_provider),
                    ruleEnvironmentJournal: originTrustConfiguration is null ? null : new AndroidRuleEnvironmentTransferJournal(StateDirectory),
                    continuationRoaming: persistenceRoaming as AndroidWorkspaceContinuationRoamingSync,
                    careerAugmentationPurchaseService: careerAugmentationPurchases
                        ? _provider.GetRequiredService<Sr5CareerAugmentationPurchaseService>() : null,
                    careerCyberwarePurchaseService: careerAugmentationPurchases
                        ? _provider.GetRequiredService<Sr5CareerCyberwarePurchaseService>() : null,
                    commerceOwnerAdmission: careerAugmentationPurchases
                        ? _provider.GetRequiredService<CareerCommerceOwnerAdmission>() : null,
                    careerImplantCommerce: implantCommerce
                        ? _provider.GetRequiredService<ICharacterCareerImplantCommerceService>() : null,
                    careerImplantCommerceJournal: implantCommerce
                        ? new CareerImplantCommerceJournal(Path.Combine(StateDirectory, "career-implant-commerce")) : null,
                    careerLifestyleMaintenance: careerLifestyles
                        ? _provider.GetRequiredService<ICharacterCareerLifestyleMaintenanceService>() : null,
                    careerLifestyleMaintenanceJournal: careerLifestyles
                        ? _provider.GetRequiredService<CareerLifestyleMaintenanceJournal>() : null,
                    careerLifestylePayments: careerLifestyles
                        ? _provider.GetRequiredService<ICharacterCareerLifestylePaymentService>() : null,
                    careerLifestylePaymentJournal: careerLifestyles
                        ? _provider.GetRequiredService<CareerLifestylePaymentJournal>() : null,
                    careerGearPurchases: careerGearPurchases
                        ? _provider.GetRequiredService<ICharacterCareerGearPurchaseService>() : null,
                    careerGearPurchaseJournal: careerGearPurchases
                        ? new CareerGearPurchaseJournal(Path.Combine(StateDirectory, "career-gear-purchases")) : null,
                    careerGearEquipmentService: beforeRunGearService,
                    beforeRunGearJournal: beforeRunGearService is null ? null
                        : Sr5BeforeRunGearJournal.CreateDefault(StateDirectory, beforeRunGearService),
                    localPlayClient: durablePlay ? localPlayClientDecorator?.Invoke(_provider.GetRequiredService<ISessionClient>()) ?? _provider.GetRequiredService<ISessionClient>() : null,
                    localPlayRuntime: durablePlay ? _provider.GetRequiredService<Chummer.Application.Content.IActiveRuntimeStatusService>() : null,
                    localPlayJournal: durablePlay ? new Sr5LocalPlayJournal(Path.Combine(StateDirectory, "sr5-local-play-requests")) : null,
                    rccPlayStore: durablePlay ? _provider.GetRequiredService<Chummer.Application.Session.ISessionPlayStore>() : null,
                    sustainedSpellService: sustainedSpellService,
                    sustainedSpellJournal: sustainedSpellService is null ? null
                        : Sr5BeforeRunSustainedSpellJournal.CreateDefault(StateDirectory, sustainedSpellService),
                    completionContinuationExporter: creationCompletion
                        ? ActivatorUtilities.CreateInstance<Chummer.Application.Workspaces.WorkspaceContinuationExportService>(_provider) : null,
                    nativeCompletionReader: creationCompletion
                        ? ActivatorUtilities.CreateInstance<Chummer.Application.Workspaces.WorkspaceContinuationCompletionReader>(_provider) : null,
                    runContactWorkspaces: runContacts ? _provider.GetRequiredService<IWorkspaceService>() : null,
                    runContactsJournal: runContacts ? new Sr5RunContactsJournal(Path.Combine(StateDirectory, "run-contact-plan")) : null,
                    careerMartialAcquisition: martialAcquisitionDecorator?.Invoke(_provider.GetRequiredService<ICharacterCareerMartialAcquisitionService>()),
                    careerMartialAcquisitionJournal: martialAcquisitionDecorator is null ? null
                        : new CareerMartialAcquisitionJournal(Path.Combine(StateDirectory, "career-martial-acquisition")),
                    careerCustomDrugPurchases: dosePurchases,
                    careerCustomDrugPurchaseJournal: dosePurchases is null ? null
                        : new CareerCustomDrugPurchaseJournal(Path.Combine(StateDirectory, "career-custom-drug-purchase")),
                    careerSpellLearning: spellLearning,
                    careerSpellLearningJournal: spellLearning is null ? null
                        : new CareerSpellLearningJournal(Path.Combine(StateDirectory, "career-spell-learning")),
                    careerComplexFormLearning: complexFormLearning,
                    careerComplexFormLearningJournal: complexFormLearning is null ? null
                        : new CareerComplexFormLearningJournal(Path.Combine(StateDirectory, "career-complex-form-learning")),
                    careerFocusBonding: focusBonding,
                    careerFocusBondingJournal: focusBonding is null ? null
                        : new CareerFocusBondingJournal(Path.Combine(StateDirectory, "career-focus-bonding")));
            }
            catch
            {
                try { _provider?.Dispose(); }
                finally { RestoreHost(); }
                throw;
            }
        }

        public async Task LoadRunnerAsync(string? runnerXml = null)
        {
            var imported = await Client.ImportAsync(new WorkspaceImportDocument(
                runnerXml ?? """
                <character><name>Native reward runner</name><gameedition>SR5</gameedition>
                <settings>223a11ff-80e0-428b-89a9-6ef1c243b8b6</settings>
                <metatype>Human</metatype><buildmethod>Priority</buildmethod>
                <createdversion>5.225.0</createdversion><appversion>5.225.0</appversion>
                <created>True</created><karma>30</karma><nuyen>1000</nuyen>
                <streetcred>10</streetcred><notoriety>4</notoriety><publicawareness>6</publicawareness>
                <burntstreetcred>0</burntstreetcred><improvements/>
                <contacts/><expenses/><notes>Retain unrelated data</notes></character>
                """, "sr5"), default);
            Id = imported.Id;
            Require((await Client.SaveAsync(Id, default)).Success, "Imported runtime runner could not be saved.");
            var validation = await Client.ValidateAsync(Id, default);
            Require(validation.IsValid, "Runtime fixture failed canonical validation: "
                + System.Text.Json.JsonSerializer.Serialize(validation.Issues));
            await Presenter.LoadAsync(Id, default);
            Require(Presenter.State.WorkspaceId == Id && Presenter.State.ContentRevision == 1
                    && Presenter.State.SavedRevision == 1 && Presenter.State.Profile?.Created == true
                    && Presenter.State.Rules?.GameEdition == "SR5" && Presenter.State.Error is null,
                $"Actual presenter failed to load initial saved SR5 runner: {Presenter.State.Error}");
        }

        public async Task<Sr5AfterRunRewardPhoneModel> PrepareRewardAsync()
        {
            var model = Coordinator.CreateAfterRunRewardModel(new DateTime(2026, 9, 7, 12, 0, 0), Owner);
            await model.InitializeAsync();
            Require(model.UpdateDraft(model.Draft with { Karma = "8", Nuyen = "12500", Reason = "Native integration run" }),
                "The current native reward draft was not editable.");
            await model.PreviewAsync(CultureInfo.InvariantCulture);
            Require(model.CanConfirm, $"Real runtime preview unavailable: {model.Status}");
            return model;
        }

        private void SetEnvironment(string name, string? value)
        {
            _environment.Add(name, Environment.GetEnvironmentVariable(name));
            Environment.SetEnvironmentVariable(name, value);
        }

        private void RestoreHost()
        {
            try { _setPreferences.Invoke(null, [_priorPreferences]); }
            finally
            {
                foreach (var pair in _environment) Environment.SetEnvironmentVariable(pair.Key, pair.Value);
                if (!_preserveState) Directory.Delete(StateDirectory, recursive: true);
            }
        }

        public async ValueTask DisposeAsync()
        {
            // The process-scoped coordinator cancels on Dispose, but intentionally
            // does not synchronously join its account/owner reinitialization. A
            // temporary store cannot be removed until those real workers finish.
            Coordinator.Dispose();
            const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
            Type coordinatorType = typeof(RunnerSessionCoordinator);
            if (coordinatorType.GetField("_accountInitialization", fields)!.GetValue(Coordinator) is Task startup)
                await startup.WaitAsync(TimeSpan.FromSeconds(30));

            FieldInfo scheduled = coordinatorType.GetField("_workspaceOwnerInitializationScheduled", fields)!;
            using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30)))
            {
                // This task is not retained by production. Its completion flag is
                // cleared in finally, after its last store/presenter access. All
                // test account mutations and startup are joined; Dispose removes
                // subscriptions and refuses further scheduling/re-scheduling.
                try
                {
                    while ((int)scheduled.GetValue(Coordinator)! != 0)
                        await Task.Delay(TimeSpan.FromMilliseconds(10), timeout.Token);
                }
                catch (OperationCanceledException exception) when (timeout.IsCancellationRequested)
                {
                    throw new TimeoutException("Native fixture owner initialization did not finish after disposal.", exception);
                }
            }

            await Presenter.DisposeAsync();
            foreach (string name in new[] { "_initializeGate", "_workspaceActivationGate", "_shellSyncGate", "_outputGate" })
            {
                var gate = (SemaphoreSlim)coordinatorType.GetField(name, fields)!.GetValue(Coordinator)!;
                if (!await gate.WaitAsync(TimeSpan.FromSeconds(30)))
                    throw new TimeoutException($"Native fixture teardown could not drain {name}.");
                gate.Release();
            }

            // Presenter disposal joins its producers (including roster watching).
            // Join the actual serialized Core queue, not another owner read that
            // could itself recreate a partition or be rejected after owner change.
            object queue = typeof(InProcessChummerClient).GetField("_workspaceOperations", fields)!.GetValue(Client)!;
            object queueGate = queue.GetType().GetField("_queueGate", fields)!.GetValue(queue)!;
            FieldInfo tailField = queue.GetType().GetField("_tail", fields)!;
            Task tail;
            lock (queueGate) tail = (Task)tailField.GetValue(queue)!;
            await tail.WaitAsync(TimeSpan.FromSeconds(30));
            lock (queueGate)
                Require(ReferenceEquals(tail, tailField.GetValue(queue)),
                    "Native fixture teardown still has an unjoined Core queue producer.");

            // If quiescence fails, leave the store intact for diagnosis; never
            // race a still-running worker with deletion or mask that failure.
            try { await _provider.DisposeAsync(); }
            finally { RestoreHost(); }
        }
    }

    internal sealed class RuntimePreferences : IPreferences, ISr5CareerCyberwareCheckpointKeys
    {
        private readonly Dictionary<(string?, string), object> _values = new();
        public IEnumerable<string> CyberwareCheckpointKeys()
        {
            lock (_values) return _values.Keys.Where(key => key.Item1 is null
                && key.Item2.StartsWith("chummer.android.sr5-career-cyberware-purchase.v1.", StringComparison.Ordinal))
                .Select(key => key.Item2).ToArray();
        }
        public bool FailSelectedWorkspaceWrite { get; set; }
        public bool FailSettlementWrite { get; set; }
        public int RejectedWrites { get; private set; }
        public bool ContainsKey(string key, string? sharedName = null)
        { lock (_values) return _values.ContainsKey((sharedName, key)); }
        public void Remove(string key, string? sharedName = null)
        { lock (_values) _values.Remove((sharedName, key)); }
        public void Clear(string? sharedName = null)
        { lock (_values) foreach (var key in _values.Keys.Where(k => k.Item1 == sharedName).ToArray()) _values.Remove(key); }
        public void Set<T>(string key, T value, string? sharedName = null)
        {
            lock (_values)
            {
                if (FailSelectedWorkspaceWrite && key == "chummer.android.selected-workspace.v1")
                {
                    RejectedWrites++;
                    throw new IOException("Controlled selected-workspace preference failure after reward commit.");
                }
                _values[(sharedName, key)] = value!;
                if (FailSettlementWrite && key == "sr5.after-run.settlement.checkpoint.v1")
                {
                    RejectedWrites++;
                    throw new IOException("Controlled settlement failure after updating the preference cache.");
                }
            }
        }
        public T Get<T>(string key, T defaultValue, string? sharedName = null)
        { lock (_values) return _values.TryGetValue((sharedName, key), out var value) ? (T)value : defaultValue; }
    }
}
