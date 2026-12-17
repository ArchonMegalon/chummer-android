using Chummer.Android.Platform;
using System.Globalization;
using System.Reflection;
using Chummer.Android.Native;
using Chummer.Application.Characters;
using Chummer.Contracts.Characters;
using Chummer.Application.Owners;
using Chummer.Contracts.Owners;
using Chummer.Contracts.Workspaces;
using Chummer.Infrastructure.Workspaces;
using Chummer.Presentation.Creation;
using Chummer.Presentation.Overview;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;

internal static partial class AfterRunAuthorityHarness
{
    // Reopen an actual saved conversion through current Core and dashboard entry policy.
    internal static async Task CheckSavedResourcesDashboardRecordAsync(string contentRoot, string fixtureDirectory,
        string observedRecord, string output)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            Require(!File.Exists(output) && !Directory.Exists(output), "Fresh cold-check receipt required.");
            using var manifest = System.Text.Json.JsonDocument.Parse(
                File.ReadAllBytes(Path.Combine(fixtureDirectory, "RESULT.json")));
            var expected = manifest.RootElement;
            var owners = new ControlledLinkedOwner();
            await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners,
                creationCompletion: true, creationFinalization: true, creationPrerequisite: true,
                creationAttributes: true, creationSkills: true, productionCreationOverview: true);
            await runtime.Coordinator.InitializeAsync();
            await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
            runtime.Id = new CharacterWorkspaceId(expected.GetProperty("workspaceId").GetString()!);
            byte[] observed = File.ReadAllBytes(observedRecord);
            Require(observed.Length is > 0 and <= 16777216, "Unbounded native record.");
            string target = Path.Combine(runtime.StateDirectory, "workspaces", runtime.Id.Value + ".json");
            Require(!File.Exists(target), "Observed fixture ID collides with harness workspace.");
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            await File.WriteAllBytesAsync(target, observed);
            var stored = new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!;
            await HydrateFinalizationOwnerAsync(runtime, owners, stored);
            var state = runtime.Services.GetRequiredService<ICharacterCreationResourcesService>().Load(new(runtime.Id)).Value!;
            var completion = await runtime.Coordinator.LoadCreationCompletionInputsAsync();
            int karma = expected.GetProperty("selectedOption").GetProperty("KarmaInvestment").GetInt32();
            string option = expected.GetProperty("selectedOption").GetProperty("OptionId").GetString()!;
            Require(state.PendingDraft?.SelectedOptionId == option && state.Budget.KarmaInvestment == karma
                && completion.Value?.Skills.CompositeBaseline?.Selections.TotalKarmaInvestment == karma,
                "Fresh Core did not recover both Resources and retained composite selections.");
            Require(System.Text.Json.JsonSerializer.Serialize(state.Budget) ==
                System.Text.Json.JsonSerializer.Serialize(expected.GetProperty("corePreview").GetProperty("BudgetAfter")),
                "Native/cold Core budget differs from exact fixture preview.");
            Require(stored.ContentRevision == expected.GetProperty("contentRevision").GetInt64() + 1
                && stored.SavedRevision == stored.ContentRevision
                && (stored.Document.AuxiliaryState.CharacterCreationResourcesReceipts?.Count ?? 0) ==
                    expected.GetProperty("resourcesReceiptCount").GetInt32() + 1,
                "Native conversion did not have one exact durable revision and receipt.");
            var overview = runtime.Coordinator.State;
            var presenter = new CharacterCreationResourcesInteractionPresenter(
                runtime.Services.GetRequiredService<ICharacterCreationResourcesService>(),
                runtime.Services.GetRequiredService<IOwnerBoundCharacterCreationResourcesService>());
            var typed = presenter.Load(overview);
            var stage = overview.CreationWizard!.Steps.Single(row =>
                row.StepId == CharacterCreationWizardStepIds.Resources);
            bool typedReady = BuildPageUiProjection.HasExactTypedResourcesAuthority(typed, overview);
            bool canOpen = BuildPageUiProjection.CanOpenExactTypedCreationStage(
                stage, CharacterCreationWizardStepIds.Resources, typedReady);
            await File.WriteAllTextAsync(output, System.Text.Json.JsonSerializer.Serialize(new
            {
                status = "SAVED_RESOURCES_RECORD_AND_ROUTE_OBSERVED",
                stage, typedReady, canOpen, coreCanEdit = state.CanEdit, coreBlockers = state.Blockers,
                observedRecordSha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(observed)).ToLowerInvariant(),
                fixtureResultSha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                    File.ReadAllBytes(Path.Combine(fixtureDirectory, "RESULT.json")))).ToLowerInvariant(),
                state.Binding, state.Budget, state.PendingDraft, karma, nativeAccepted = false
            }, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }) + "\n");
            Require(typedReady, "Captured saved record did not produce exact typed Resources authority.");
            Require(canOpen, "SAVED_RESOURCES_REOPEN_ROUTE_DISABLED: " + string.Join(",", stage.Blockers));
            Require(File.ReadAllBytes(target).SequenceEqual(observed), "Dashboard entry evaluation changed the saved record.");
            Console.WriteLine("PASS captured saved Resources record can reopen through current dashboard projection");
        });
    }

    internal static Task RunCompositeResourcesSaveAsync(string contentRoot)
        => RunCreationCompletionDraftPageAsync(contentRoot, "draft-resources-save");

    private static async Task RunCreationCompletionDraftPageAsync(string contentRoot, string scenario)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            var previousApp = Application.Current;
            var culture = CultureInfo.CurrentUICulture;
            var app = new ReviewRouteApplication();
            Application.Current = app;
            var window = (Window)((Microsoft.Maui.IApplication)app).CreateWindow(null!);
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(scenario switch
            {
                "draft-de" => "de-AT", "draft-es" => "es-ES", _ => "en-GB"
            });
            var owners = new ControlledLinkedOwner();
            CompletionServiceProbe? service = null;
            DraftReopenReaderProbe? reader = null;
            var account = CreationPageAccount.For(AndroidAccountLinkStatus.Linked);
            await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners,
                accountService: account,
                creationCompletion: true, creationFinalization: true, creationPrerequisite: true,
                creationAttributes: true, creationSkills: true, productionCreationOverview: true,
                completionReaderDecorator: actual => reader = new(actual),
                completionServiceDecorator: actual =>
                {
                    service = new(actual, ui)
                    {
                        ThrowAfterDraftApply = scenario is "draft-lost-reply" or "draft-page-recovery"
                            or "draft-retention-recovery" or "draft-retention-owner",
                        DraftLookupUnavailable = scenario is "draft-lost-reply" or "draft-page-recovery"
                            or "draft-retention-recovery" or "draft-retention-owner",
                        TamperDraftReceipt = scenario == "draft-tampered-receipt"
                    };
                    return scenario == "draft-cash-unavailable" ? new ThrowingCompletionCashService(service) : service;
                });
            try
            {
                await runtime.Coordinator.InitializeAsync();
                await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
                var before = PrepareActualFinalizationReadyContext(runtime, stopBeforeAttributes: true);
                await HydrateFinalizationOwnerAsync(runtime, owners, before);
                var coordinator = runtime.Coordinator;
                var files = CompletionFiles(runtime);
                var root = new BuildPage(coordinator);
                var scroll = (IScrollViewController)(ScrollView)root.Content!;
                scroll.ScrollToRequested += (_, _) => scroll.SendScrollFinished();
                var shell = new Shell();
                shell.Items.Add(new ShellContent { Content = root });
                window.Page = shell;
                await ui.DrainDispatchedAsyncVoidAsync();
                IssuedPageLifecycle(root, "OnDisappearing");
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(root, "OnAppearing")));
                await ui.DrainDispatchedAsyncVoidAsync();
                await ClickCompletionControlAsync(ui, CompletionPageControl<Button>(root, "creation-completion-open"));
                var page = (CreationCompletionPage)root.Navigation.NavigationStack.Last();
                IssuedPageLifecycle(root, "OnDisappearing");
                using var alerts = new IssuedPageAlerts(page, window, confirmation => confirmation.SetResult(true));
                await alerts.PreflightAsync();
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                var archetype = CompletionPageControl<Picker>(page, "creation-completion-archetype");
                archetype.SelectedIndex = archetype.ItemsSource.Cast<string>().ToList().IndexOf(
                    CreationCompletionPage.Copy("Archetype.General", "General survivor"));
                var language = MinimalVisible(page).OfType<Picker>()
                    .SingleOrDefault(x => x.AutomationId == "creation-completion-native-language");
                if (language is not null) language.SelectedIndex = 0;
                await ClickCompletionControlAsync(ui, CompletionPageControl<Button>(page, "creation-completion-preview"));
                var proposal = DraftPageField<CompletionAssistantProposal>(page, "_proposal");
                var draft = DraftPageField<CharacterCreationCompletionDraftReview>(page, "_draftReview");
                Require(service!.DraftReviewCalls == 1 && service.DraftApplyCalls == 0 && service.ApplyCalls == 0
                    && coordinator.IsCreationCompletionDraftReviewCurrent(draft),
                    "The real Preview handler must obtain an independent cash-free review without saving.");
                Require((await coordinator.ApplyCreationCompletionDraftAsync(draft with { }, "unissued-clone", true)).Value is null
                    && service.DraftApplyCalls == 0, "A copied review bypassed the actual issued-review registry.");
                AssertCompletionFilesUnchanged(runtime, files);
                MinimalRequireNoMachineValues(page);

                CharacterCreationCompletionApplyReview? career = null;
                if (scenario != "draft-cash-unavailable")
                {
                    var source = (await coordinator.LoadCreationCompletionStartingCashAsync(proposal)).Value!;
                    CompletionPageControl<Entry>(page, "creation-completion-cash-roll").Text =
                        (source.Dice * 3).ToString(CultureInfo.InvariantCulture); // Synthetic explicit player input.
                    await ClickCompletionControlAsync(ui, CompletionPageControl<Button>(page, "creation-completion-review"));
                    career = DraftPageField<CharacterCreationCompletionApplyReview>(page, "_review");
                    AssertCompletionAvailableActionLabels(page);
                }
                else
                {
                    Require(service.ReviewCalls == 0
                        && !MinimalVisible(page).Any(x => x.AutomationId == "creation-completion-cash-roll"),
                        "Draft admission depended on successful Career cash setup.");
                }
                if (scenario == "draft-cash-unavailable")
                {
                    // Simulate losing the page's initial review while the original proposal remains valid.
                    // The real Core reviewer must reissue the review before the player can save it.
                    typeof(CreationCompletionPage).GetField("_draftReview", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(page, null);
                    typeof(CreationCompletionPage).GetMethod("Refresh", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, null);
                    var recheck = CompletionPageControl<Button>(page, "creation-completion-review-draft");
                    Require(recheck.IsEnabled && recheck.Parent is VerticalStackLayout actions && ReferenceEquals(actions.Children[0], recheck),
                        "A transiently unavailable draft review left the player with only Discard.");
                    await ClickCompletionControlAsync(ui, recheck);
                    draft = DraftPageField<CharacterCreationCompletionDraftReview>(page, "_draftReview");
                    Require(service.DraftReviewCalls == 2 && service.DraftApplyCalls == 0 && coordinator.IsCreationCompletionDraftReviewCurrent(draft),
                        "Checking suggestions must freshly review the exact proposal without saving it.");
                }
                var apply = CompletionPageControl<Button>(page, "creation-completion-apply-draft");
                Require(apply.Parent is VerticalStackLayout footer && ReferenceEquals(footer.Children[0], apply) && apply.IsEnabled,
                    "The reviewed starter suggestions must offer Apply as the first footer action.");
                Require(apply.IsEnabled, "The editable-draft action is a placeholder instead of an admitted handler.");
                AssertCompletionFilesUnchanged(runtime, files);

                if (scenario == "draft-retention-capacity")
                {
                    // Synthetic unresolved custody fills the real admission seam;
                    // the attempted save below uses the actual issued UI/Core review.
                    object[] retained = SeedUnresolvedCompletionCustody(coordinator, draft, career!,
                        RunnerSessionCoordinator.PendingCreationCompletionCapacity);
                    await ClickCompletionControlAsync(ui, apply);
                    var refused = DraftPageField<CharacterCreationFoundationResult<CharacterCreationCompletionDraftReceipt>>(
                        page, "_draftCompletion");
                    var careerRefused = await coordinator.ApplyCreationCompletionAsync(career!, "capacity-career", true);
                    Require(refused.Value is null && careerRefused.Value is null
                        && service.DraftApplyCalls == 0 && service.ApplyCalls == 0
                        && coordinator.IsCreationCompletionDraftReviewCurrent(draft)
                        && coordinator.IsCreationCompletionReviewCurrent(career!)
                        && coordinator.IsCreationCompletionProposalCurrent(proposal),
                        "Saturation dispatched or consumed a new draft/Career proposal.");
                    Require(SameCompletionCustody(retained, CompletionCustody(coordinator)),
                        "Saturation evicted or replaced unresolved operation identities.");
                    AssertCompletionFilesUnchanged(runtime, files);
                    return;
                }
                object[] seeded = scenario == "draft-retention-recovery"
                    ? SeedUnresolvedCompletionCustody(coordinator, draft, career!,
                        RunnerSessionCoordinator.PendingCreationCompletionCapacity - 1) : [];

                if (scenario == "draft-discard")
                {
                    await ClickCompletionControlAsync(ui, CompletionPageControl<Button>(page, "creation-completion-cancel"));
                    ((IButtonController)apply).SendClicked();
                    await ui.DrainDispatchedAsyncVoidAsync();
                    Require(root.Navigation.NavigationStack.Count == 1
                        && !coordinator.IsCreationCompletionProposalCurrent(proposal)
                        && !coordinator.IsCreationCompletionDraftReviewCurrent(draft)
                        && (await coordinator.ApplyCreationCompletionDraftAsync(draft, "discarded-draft", true)).Value is null,
                        "Discard retained usable draft authority or failed to return to Creation.");
                    Require(service.DraftApplyCalls == 0 && service.ApplyCalls == 0, "Discard wrote the runner.");
                    AssertCompletionFilesUnchanged(runtime, files);
                    return;
                }

                if (scenario is "draft-discard-return-owner" or "draft-discard-return-aba")
                {
                    var cancel = CompletionPageControl<Button>(page, "creation-completion-cancel");
                    var originalOwner = owners.Capture();
                    var originalDisplay = coordinator.State;
                    var gate = (SemaphoreSlim)typeof(RunnerSessionCoordinator)
                        .GetField("_workspaceActivationGate", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(coordinator)!;
                    int interleavings = 0;
                    Task dispatched;
                    await gate.WaitAsync();
                    try
                    {
                        dispatched = ui.BeginAsyncVoid(() => ((IButtonController)cancel).SendClicked());
                        Require(!dispatched.IsCompleted, "SETUP: discard did not await the real workspace gate.");
                        ui.BeforeNextPostedCallback(() =>
                        {
                            // Run after real retirement, before the page resumes its await.
                            // No authority/receipt is forged and no timing delay is used.
                            Require(!coordinator.IsCreationCompletionProposalCurrent(proposal)
                                && coordinator.CanReturnFromCreationCompletion(originalDisplay),
                                "SETUP: owner interleaving did not follow successful original-owner retirement.");
                            owners.Set(ContactsOwnerB);
                            if (scenario == "draft-discard-return-aba") owners.Set(originalOwner.Owner);
                            Require(owners.Capture() != originalOwner, "SETUP: owner transition stamp did not change.");
                            interleavings++;
                        });
                    }
                    finally { gate.Release(); }
                    await JoinIssuedPageAsync(dispatched);
                    Require(interleavings == 1 && root.Navigation.NavigationStack.Count == 2
                        && ReferenceEquals(page, root.Navigation.NavigationStack.Last())
                        && ReferenceEquals(proposal, DraftPageField<CompletionAssistantProposal>(page, "_proposal"))
                        && ReferenceEquals(draft, DraftPageField<CharacterCreationCompletionDraftReview>(page, "_draftReview"))
                        && !cancel.IsEnabled,
                        "Discard resumed an obsolete owner page, replaced its state or navigated away.");
                    ((IButtonController)apply).SendClicked();
                    await ui.DrainDispatchedAsyncVoidAsync();
                    Require(service.DraftApplyCalls == 0 && service.ApplyCalls == 0,
                        "A stale post-discard action wrote the runner.");
                    AssertCompletionFilesUnchanged(runtime, files);
                    return;
                }

                if (scenario is "draft-owner-aba" or "draft-departed" or "draft-queued-page" or "draft-queued-owner")
                {
                    SemaphoreSlim? gate = null;
                    Task? dispatched = null;
                    if (scenario.StartsWith("draft-queued-", StringComparison.Ordinal))
                    {
                        gate = (SemaphoreSlim)typeof(RunnerSessionCoordinator)
                            .GetField("_workspaceActivationGate", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(coordinator)!;
                        await gate.WaitAsync();
                        dispatched = ui.BeginAsyncVoid(() => ((IButtonController)apply).SendClicked());
                    }
                    try
                    {
                        if (scenario is "draft-owner-aba" or "draft-queued-owner")
                        {
                            var original = owners.Capture();
                            owners.Set(ContactsOwnerB);
                            owners.Set(original.Owner);
                            Require(owners.Capture() != original, "SETUP: owner ABA did not change its transition stamp.");
                        }
                        else IssuedPageLifecycle(page, "OnDisappearing");
                        if (dispatched is null)
                            await ClickCompletionControlAsync(ui, apply);
                    }
                    finally { gate?.Release(); }
                    if (dispatched is not null) await JoinIssuedPageAsync(dispatched);
                    Require(service.DraftApplyCalls == 0 && service.ApplyCalls == 0, "A stale page or owner wrote after queuing.");
                    AssertCompletionFilesUnchanged(runtime, files);
                    return;
                }

                if (scenario == "draft-career-consumes")
                {
                    await ClickCompletionControlAsync(ui, CompletionPageControl<Button>(page, "creation-completion-apply"));
                    Require(service.ApplyCalls == 1 && coordinator.State.Profile?.Created == true,
                        "The existing Career route did not finalize exactly once.");
                    var old = await coordinator.ApplyCreationCompletionDraftAsync(draft,
                        service.LastApplyRequest!.IdempotencyKey, true);
                    Require(old.Value is null && service.DraftApplyCalls == 0
                        && !coordinator.IsCreationCompletionProposalCurrent(proposal),
                        "A Career-consumed proposal switched to editable draft.");
                    return;
                }

                if (scenario == "draft-reload-fault") service.AfterDraftApply = () => reader!.FailReads = true;
                if (scenario == "draft-navigation-fault")
                {
                    var proxy = page.Navigation;
                    var inner = proxy.GetType().GetProperty("Inner", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                        ?? throw new InvalidOperationException("SETUP: actual MAUI navigation proxy has no Inner seam.");
                    var original = (INavigation)inner.GetValue(proxy)!;
                    inner.SetValue(proxy, new FailDraftReturnOnce(original));
                }
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() =>
                {
                    ((IButtonController)apply).SendClicked();
                    ((IButtonController)apply).SendClicked(); // Retained control; must never dispatch twice.
                }));
                Require(service.DraftApplyCalls == 1 && service.ApplyCalls == 0,
                    "Repeated draft taps dispatched more than one save or entered Career.");
                Require(!coordinator.IsCreationCompletionProposalCurrent(proposal)
                    && !coordinator.IsCreationCompletionDraftReviewCurrent(draft)
                    && (career is null || !coordinator.IsCreationCompletionReviewCurrent(career)),
                    "A dispatched draft left either old review mode active.");
                if (career is not null)
                {
                    var switched = await coordinator.ApplyCreationCompletionAsync(career, service.LastDraftCommand!.IdempotencyKey, true);
                    Require(switched.Value is null && service.ApplyCalls == 0, "The consumed draft proposal switched to Career.");
                }
                var crossKey = await coordinator.ApplyCreationCompletionDraftAsync(draft, "different-draft-key", true);
                Require(crossKey.Value is null && service.DraftApplyCalls == 1, "Recovery accepted a new command key.");

                if (scenario == "draft-retention-owner")
                {
                    var originalOwner = owners.Capture();
                    object[] custody = CompletionCustody(coordinator);
                    Require(custody.Length == 1
                        && coordinator.TryGetPendingCreationCompletion(out var pending, out _, out var key)
                        && ReferenceEquals(pending, draft) && key == service.LastDraftCommand!.IdempotencyKey,
                        "The real unknown draft lost its original custody.");
                    int lookups = service.DraftLookupCalls;
                    owners.Set(ContactsOwnerB);
                    Require(!coordinator.TryGetPendingCreationCompletion(out _, out _, out _)
                        && coordinator.RetainedDraftCompletion(draft) is null,
                        "Another owner could display the pending draft.");
                    await coordinator.ApplyCreationCompletionDraftAsync(draft, service.LastDraftCommand!.IdempotencyKey, true);
                    coordinator.CompleteCreationCompletionNavigation(draft);
                    owners.Set(originalOwner.Owner);
                    Require(owners.Capture() != originalOwner
                        && !coordinator.TryGetPendingCreationCompletion(out _, out _, out _)
                        && coordinator.RetainedDraftCompletion(draft) is null,
                        "An A-to-B-to-A transition rebound the original pending stamp.");
                    await coordinator.ApplyCreationCompletionDraftAsync(draft, service.LastDraftCommand.IdempotencyKey, true);
                    coordinator.CompleteCreationCompletionNavigation(draft);
                    Require(service.DraftApplyCalls == 1 && service.DraftLookupCalls == lookups
                        && SameCompletionCustody(custody, CompletionCustody(coordinator)),
                        "Stale-owner recovery looked up, redispatched or retired the original operation.");
                    return;
                }

                if (scenario is "draft-lost-reply" or "draft-page-recovery" or "draft-retention-recovery")
                {
                    var unknown = DraftPageField<CharacterCreationFoundationResult<CharacterCreationCompletionDraftReceipt>>(page, "_draftCompletion");
                    Require(unknown.Outcome == "outcome-unknown" && unknown.Value is null,
                        "An unavailable lookup was represented as a confirmed save.");
                    Require(service.LastDraftLookup?.IdempotencyKey == service.LastDraftCommand!.IdempotencyKey
                        && service.LastDraftLookup.CommandDigest == CharacterCreationCompletionDraftRules.CommandDigest(service.LastDraftCommand),
                        "Lost acknowledgement recovery changed its exact key or command identity.");
                    if (scenario == "draft-page-recovery")
                    {
                        IssuedPageLifecycle(page, "OnDisappearing");
                        ((CreationPageAccount)(object)account).Status = AndroidAccountLinkStatus.Unlinked;
                        await root.Navigation.PopAsync(false);
                        await ui.DrainDispatchedAsyncVoidAsync();
                        IssuedPageLifecycle(root, "Refresh");
                        Require(!MinimalVisible(root).Any(x => x.AutomationId == "creation-completion-open"),
                            "A pending save exposed new suggestions on an unlinked device.");
                        await ClickCompletionControlAsync(ui, CompletionPageControl<Button>(root, "creation-completion-pending-open"));
                        page = (CreationCompletionPage)root.Navigation.NavigationStack.Last();
                        IssuedPageLifecycle(root, "OnDisappearing");
                        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                        Require(ReferenceEquals(draft, DraftPageField<CharacterCreationCompletionDraftReview>(page, "_draftReview")),
                            "Page replacement regenerated a pending operation instead of retaining the issued review.");
                    }
                    if (scenario == "draft-retention-recovery")
                    {
                        object[] full = CompletionCustody(coordinator);
                        Require(full.Length == RunnerSessionCoordinator.PendingCreationCompletionCapacity
                            && SameCompletionCustody(seeded, full.Take(seeded.Length).ToArray())
                            && coordinator.TryGetPendingCreationCompletion(out var pending, out _, out var key)
                            && ReferenceEquals(pending, draft) && key == service.LastDraftCommand!.IdempotencyKey,
                            "The last slot displaced unresolved custody or changed its exact pending identity.");
                        coordinator.CompleteCreationCompletionNavigation(draft);
                        Require(SameCompletionCustody(full, CompletionCustody(coordinator)),
                            "An unknown operation was retired to make capacity.");
                    }
                    service.DraftLookupUnavailable = false;
                    await ClickCompletionControlAsync(ui, CompletionPageControl<Button>(page, "creation-completion-check-result"));
                }

                var result = DraftPageField<CharacterCreationFoundationResult<CharacterCreationCompletionDraftReceipt>>(page, "_draftCompletion");
                Require(result is { Outcome: CharacterCreationFoundationOutcomes.Success, Value: not null },
                    "Actual draft Apply/Lookup did not retain a confirmed Core receipt.");
                var receipt = result.Value!;
                Require(receipt.CommandDigest == CharacterCreationCompletionDraftRules.CommandDigest(service.LastDraftCommand!)
                    && receipt.ReceiptDigest == CharacterCreationCompletionDraftRules.ReceiptDigest(receipt),
                    "The handler accepted a mismatched draft receipt.");
                // Read through a fresh Core store. No in-memory service stub stands in for durability.
                var coldStore = new FileWorkspaceStore(runtime.StateDirectory);
                var coldOwner = owners.Current;
                // Core reserves the owner overload for non-local scopes.
                var coldRead = coldOwner.IsLocalSingleUser
                    ? coldStore.Get(runtime.Id) : coldStore.Get(coldOwner, runtime.Id);
                Require(coldRead.Success && coldRead.Value is not null,
                    $"Fresh Core draft read failed: {coldRead.Outcome}.");
                var cold = coldRead.Value!;
                Require(cold.ContentRevision == before.ContentRevision + 1 && cold.SavedRevision == cold.ContentRevision
                    && cold.Document.Content == before.Document.Content
                    && coordinator.State.Profile?.Created == false,
                    "The actual editable draft did not save one Creation revision.");
                if (scenario == "draft-reopen-edit-finish")
                {
                    var expected = proposal.Request.QualityOptionIds.Order(StringComparer.Ordinal).ToArray();
                    Require(expected.Length > 0, "Test setup proposed no qualities before Apply.");
                    var reopened = await coordinator.LoadCreationCompletionInputsAsync();
                    var savedIds = reopened.Value?.Skills.CompositeBaseline?.Selections.QualityOptionIds;
                    Require(savedIds is not null && savedIds.Order(StringComparer.Ordinal).SequenceEqual(expected),
                        "The saved character does not contain every reviewed quality after Apply.");
                    var freshQualities = coordinator.LoadCreationQualities().Value!;
                    var editorOnReturn = CreationQualitiesPhoneAuthority.ProjectEditor(freshQualities, coordinator.State);
                    var onReturn = new CreationQualitiesPhoneDraft();
                    Require(onReturn.Bind(freshQualities, coordinator.State)
                        && onReturn.SelectedOptionIds.Order(StringComparer.Ordinal).SequenceEqual(expected)
                        && editorOnReturn.SelectedOptionIds.Order(StringComparer.Ordinal).SequenceEqual(expected),
                        "The reopened Qualities page did not select the exact reviewed qualities.");
                    var choices = freshQualities.Preview.Selections;
                    var summary = BuildPage.QualitiesStageDetail(freshQualities);
                    Require(choices.Count == expected.Length && choices.Take(2).All(choice =>
                            summary.Contains(QualityCatalogStrings.Name(choice.SourceId, choice.Name), StringComparison.Ordinal))
                        && (choices.Count <= 2 || summary.EndsWith($"+{choices.Count - 2}", StringComparison.Ordinal)),
                        "The Creation overview lost the applied quality names or count.");
                    var spent = new CharacterCreationQualitiesBudget(25, 25, 0, false, []);
                    var exhausted = freshQualities.Preview with
                    {
                        PositiveQualityBudget = spent, NegativeQualityBudget = spent, KarmaRemaining = 0,
                        MetagenicPositiveKarma = 0, MetagenicNegativeKarma = 0
                    };
                    Require(CreationQualitiesPage.BudgetCard(exhausted) is null,
                        "The quality editor left an empty or fully spent budget card.");
                    var partial = CreationQualitiesPage.BudgetCard(exhausted with
                    {
                        NegativeQualityBudget = spent with { Used = 24, Remaining = 1 }
                    });
                    Require(partial?.Content is VerticalStackLayout rows && rows.Children.Count == 1
                        && rows.Children[0] is Grid { AutomationId: "creation-qualities-budget-negative" },
                        "The quality editor should show only the remaining budget.");
                    var blocked = CreationQualitiesPage.BudgetCard(exhausted with
                    {
                        PositiveQualityBudget = spent with { Blockers = ["blocked"] }, KarmaRemaining = -1
                    });
                    Require(blocked?.Content is VerticalStackLayout warnings && warnings.Children.Count == 2,
                        "A blocking budget or Karma deficit disappeared.");
                    // Return through the real Creation entry and read the accepted draft
                    // without preparing a new suggestion or attempting another save.
                    var persisted = CompletionFiles(runtime);
                    int reviewCount = service.DraftReviewCalls;
                    IssuedPageLifecycle(root, "Refresh");
                    await ClickCompletionControlAsync(ui, CompletionPageControl<Button>(root, "creation-completion-open"));
                    var savedPage = (CreationCompletionPage)root.Navigation.NavigationStack.Last();
                    IssuedPageLifecycle(root, "OnDisappearing");
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(savedPage, "OnAppearing")));
                    const string qualityPrefix = "creation-completion-saved-quality:";
                    var labels = MinimalVisible(savedPage).OfType<Label>()
                        .Where(x => x.AutomationId?.StartsWith(qualityPrefix, StringComparison.Ordinal) == true).ToArray();
                    Require(labels.Select(x => x.AutomationId![qualityPrefix.Length..]).Order(StringComparer.Ordinal)
                            .SequenceEqual(expected),
                        "The saved Starter suggestions page did not show every accepted quality exactly once.");
                    foreach (var label in labels)
                    {
                        var id = label.AutomationId![qualityPrefix.Length..];
                        var option = reopened.Value!.Lifestyles.Qualities.Authority.Options.Single(x => x.OptionId == id);
                        Require(label.Text == string.Format(CultureInfo.CurrentCulture,
                                CreationCompletionPage.Copy("Draft.SavedQuality", "{0} · Rating {1}"), option.Name, option.Rating),
                            "A saved quality lost its reviewed name or rating on return.");
                    }
                    Require(!MinimalVisible(savedPage).OfType<Label>().Any(x => x.TextColor == NativeTheme.Danger)
                        && service.DraftReviewCalls == reviewCount && service.DraftApplyCalls == 1,
                        "Reopening an accepted draft displayed an error or repeated the original review or save.");
                    IssuedPageLifecycle(savedPage, "OnDisappearing");
                    await root.Navigation.PopAsync(false);
                    await ui.DrainDispatchedAsyncVoidAsync();
                    AssertCompletionFilesUnchanged(runtime, persisted);
                    Console.WriteLine("PASS exact quality IDs on saved runner and Qualities editor after Apply, count=" + expected.Length);
                }
                var savedFiles = CompletionFiles(runtime);
                if (scenario is "draft-navigation-fault" or "draft-reload-fault")
                {
                    Require(ReferenceEquals(root.Navigation.NavigationStack.Last(), page)
                        && MinimalVisible(page).Any(x => x.AutomationId == "creation-completion-continue-draft"),
                        "A failed post-save step erased the confirmed receipt or offered a new Apply.");
                    Require(coordinator.TryGetPendingCreationCompletion(out var pending, out _, out var key)
                        && ReferenceEquals(pending, draft) && key == service.LastDraftCommand!.IdempotencyKey
                        && coordinator.RetainedDraftCompletion(draft)?.Value?.ReceiptDigest == receipt.ReceiptDigest,
                        "Failed draft reload/navigation did not preserve the original confirmed custody.");
                    reader!.FailReads = false;
                    await ClickCompletionControlAsync(ui, CompletionPageControl<Button>(page, "creation-completion-continue-draft"));
                    Require(DraftPageField<CharacterCreationFoundationResult<CharacterCreationCompletionDraftReceipt>>(
                        page, "_draftCompletion").Value?.ReceiptDigest == receipt.ReceiptDigest,
                        "Reopening changed the confirmed receipt.");
                    AssertCompletionFilesUnchanged(runtime, savedFiles);
                }
                Require(root.Navigation.NavigationStack.Count == 1 && service.DraftApplyCalls == 1
                    && coordinator.IsCreationCompletionDraftReceiptCurrent(receipt) && alerts.Titles.Count == 0,
                    "Draft save failed to reopen Creation, repeated Apply, or requested Career loss consent.");

                Require(SameCompletionCustody(seeded, CompletionCustody(coordinator))
                    && !coordinator.TryGetPendingCreationCompletion(out _, out _, out _),
                    "A successful draft exit leaked custody or evicted another unresolved operation.");
                if (scenario == "draft-retention-recovery")
                    Require(service.LastDraftLookup?.IdempotencyKey == service.LastDraftCommand!.IdempotencyKey
                        && service.LastDraftLookup.CommandDigest == CharacterCreationCompletionDraftRules.CommandDigest(service.LastDraftCommand),
                        "Full-capacity recovery changed the original lookup identity.");

                if (scenario is "draft-reopen-edit-finish" or "draft-resources-save")
                {
                    var authority = coordinator.LoadCreationAttributes().Value!;
                    var editor = new CreationAttributesPhoneDraft();
                    editor.Bind(authority, coordinator.State);
                    var chosen = editor.Allocations(authority).First(row => row.PriorityPoints > 0);
                    var changed = editor.ChangedAllocations(authority, chosen.AttributeId, -1, 0)!;
                    var preview = coordinator.PreviewCreationAttributes(authority.Binding, changed,
                        editor.PlayerChosenIdsForChoice(chosen.AttributeId)).Value!;
                    var edited = await coordinator.ConfirmCreationAttributesAsync(preview, changed);
                    Require(edited.Receipt is not null && edited.RefreshedState is not null,
                        "A saved composite Creation draft could not be manually edited through the real native handler.");
                    if (scenario == "draft-resources-save")
                    {
                        await AssertCompositeResourcesConversionAsync(ui, runtime, root, window);
                        return;
                    }
                    var editFiles = CompletionFiles(runtime);
                    Require((await coordinator.ApplyCreationCompletionDraftAsync(draft, service.LastDraftCommand!.IdempotencyKey, true))
                        .Value?.ReceiptDigest == receipt.ReceiptDigest && service.DraftApplyCalls == 1,
                        "Later editing resaved the consumed draft.");
                    AssertCompletionFilesUnchanged(runtime, editFiles);
                    var fresh = await coordinator.LoadCreationCompletionInputsAsync();
                    Require(fresh.Value is not null && fresh.Value.Skills.Binding.ContentRevision > receipt.ContentRevision,
                        "Fresh Finish could not read the manually edited saved draft.");
                    var next = await coordinator.BuildCreationCompletionProposalAsync(fresh.Value!,
                        CompletionIntent(owners.Capture(), fresh.Value!));
                    Require(next.Value is not null && coordinator.IsCreationCompletionProposalCurrent(next.Value),
                        "Fresh Finish could not issue a new proposal after the saved draft was edited.");
                    var retained = fresh.Value!.Skills.CompositeBaseline!.Selections;
                    var reviewedIds = proposal.Request.QualityOptionIds.Order(StringComparer.Ordinal).ToArray();
                    var retainedIds = retained.QualityOptionIds.Order(StringComparer.Ordinal).ToArray();
                    var proposedIds = next.Value!.Request.QualityOptionIds;
                    var retainedContacts = retained.Contacts.Count(before => next.Value!.Request.Contacts.Any(after =>
                        System.Text.Json.JsonSerializer.Serialize(before) == System.Text.Json.JsonSerializer.Serialize(after)));
                    Require(retainedIds.SequenceEqual(reviewedIds),
                        $"Attribute edit changed the {reviewedIds.Length} reviewed qualities to {retainedIds.Length}.");
                    Require(retainedIds.All(id => proposedIds.Contains(id)),
                        $"Fresh Finish dropped {retainedIds.Count(id => !proposedIds.Contains(id))} of {retainedIds.Length} qualities. Kept {retainedContacts} of {retained.Contacts.Count()} contact records.");
                    Require(retainedContacts == retained.Contacts.Count(),
                        $"Fresh Finish retained the qualities but matched only {retainedContacts} of {retained.Contacts.Count()} contacts.");
                    Require(next.Value!.Evaluation.Value is not null,
                        $"Fresh Finish proposal has no evaluated plan: {next.Outcome}; blockers="
                        + string.Join(",", next.Blockers.Concat(next.Value.Evaluation.Blockers).Take(8))
                        + "; remaining=" + string.Join(",", next.Value.RemainingTasks.Take(8)));
                    Require(CharacterCreationCompletionPreservationRules.Check(fresh.Value,
                            next.Value.Evaluation.Value!.Selections).Count == 0,
                        "Fresh Finish lost applied selections while planning the new purchase basket.");
                    var cashResult = await coordinator.LoadCreationCompletionStartingCashAsync(next.Value!);
                    Require(cashResult is { Outcome: CharacterCreationFoundationOutcomes.Success, Value: not null },
                        $"Fresh Finish starting cash unavailable: {cashResult.Outcome}; blockers="
                        + string.Join(",", cashResult.Blockers.Take(8)));
                    var cash = cashResult.Value!;
                    var reviewed = await coordinator.ReviewCreationCompletionAsync(next.Value!, new(cash.AuthorityDigest, cash.Dice * 3));
                    Require(reviewed.Value is not null, "Fresh Finish could not review Career after a draft edit.");
                    var finished = await coordinator.ApplyCreationCompletionAsync(reviewed.Value!, "fresh-finish-after-draft", true);
                    Require(finished.Value is not null && coordinator.State.Profile?.Created == true
                        && service.ApplyCalls == 1 && service.DraftApplyCalls == 1,
                        "A fresh proposal on the edited draft could not finalize normally.");
                }
                ui.AssertHealthy();
                Console.WriteLine("PASS actual native/Core three-action scenario: " + scenario);
            }
            finally
            {
                window.Page = null;
                Application.Current = previousApp;
                CultureInfo.CurrentUICulture = culture;
            }
        });
    }

    private static object[] CompletionCustody(RunnerSessionCoordinator coordinator)
        => ((System.Collections.IEnumerable)typeof(RunnerSessionCoordinator)
            .GetField("_completionPending", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(coordinator)!)
            .Cast<object>().ToArray();

    private static bool SameCompletionCustody(object[] expected, object[] actual)
        => expected.Length == actual.Length && expected.Zip(actual).All(pair => ReferenceEquals(pair.First, pair.Second));

    private static object[] SeedUnresolvedCompletionCustody(RunnerSessionCoordinator coordinator,
        CharacterCreationCompletionDraftReview draft, CharacterCreationCompletionApplyReview career, int count)
    {
        // Setup only: distinct abandoned workspace/transition identities, no fake
        // receipt or Core result. Production admission and real dispatch are exercised.
        var retain = typeof(RunnerSessionCoordinator).GetMethod(
            "RetainCompletionOperation", BindingFlags.NonPublic | BindingFlags.Instance)!;
        Type mode = retain.GetParameters()[1].ParameterType;
        var original = coordinator.State;
        for (int index = 0; index < count; index++)
        {
            var owner = new OwnerContextStamp(original.DisplayOwnerContext!.Value.Owner,
                "completion-retention-test", index);
            var workspace = new CharacterWorkspaceId("completion-retained-workspace-" + index);
            var display = original with
            {
                WorkspaceId = workspace,
                DisplayOwnerContext = owner,
                Session = original.Session with { OwnerContext = owner, ActiveWorkspaceId = workspace }
            };
            bool draftMode = index % 2 == 0;
            object review = draftMode ? draft with { } : career with { };
            Require((bool)retain.Invoke(coordinator,
                [display, Enum.Parse(mode, draftMode ? "Draft" : "Career"), review, "retained-key-" + index])!,
                "SETUP: capacity was exhausted before the configured bound.");
            coordinator.CompleteCreationCompletionNavigation(review);
        }
        object[] retained = CompletionCustody(coordinator);
        Require(retained.Length == count, "Unresolved custody was silently retired.");
        return retained;
    }

    private static T DraftPageField<T>(CreationCompletionPage page, string name) where T : class
        => (T?)typeof(CreationCompletionPage).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(page)
            ?? throw new InvalidOperationException("Missing actual page state: " + name);

    private sealed class DraftReopenReaderProbe(IOwnerBoundCharacterCreationCompletionReader actual)
        : IOwnerBoundCharacterCreationCompletionReader
    {
        public volatile bool FailReads;
        public CharacterCreationFoundationResult<CharacterCreationCompletionReviewInputs> LoadCompletionInputs(
            OwnerContextStamp owner, CharacterCreationSkillsLoadRequest request, CancellationToken cancellationToken = default)
            => actual.LoadCompletionInputs(owner, request, cancellationToken);
        public CharacterCreationFoundationResult<CharacterCreationCompletionReviewInputs> LoadCompletionInputsWithLoadout(
            OwnerContextStamp owner, CharacterCreationSkillsLoadRequest request, CancellationToken cancellationToken = default)
        {
            if (FailReads) throw new IOException("Synthetic post-save draft reopen failure.");
            return actual.LoadCompletionInputsWithLoadout(owner, request, cancellationToken);
        }
    }

    private sealed class FailDraftReturnOnce(INavigation inner) : INavigation
    {
        private bool _fail = true;
        public IReadOnlyList<Page> NavigationStack => inner.NavigationStack;
        public IReadOnlyList<Page> ModalStack => inner.ModalStack;
        public void InsertPageBefore(Page page, Page before) => inner.InsertPageBefore(page, before);
        public void RemovePage(Page page) => inner.RemovePage(page);
        public Task PushAsync(Page page) => inner.PushAsync(page);
        public Task PushAsync(Page page, bool animated) => inner.PushAsync(page, animated);
        public Task<Page> PopAsync() => inner.PopAsync();
        public Task<Page> PopAsync(bool animated) => inner.PopAsync(animated);
        public Task PushModalAsync(Page page) => inner.PushModalAsync(page);
        public Task PushModalAsync(Page page, bool animated) => inner.PushModalAsync(page, animated);
        public Task<Page> PopModalAsync() => inner.PopModalAsync();
        public Task<Page> PopModalAsync(bool animated) => inner.PopModalAsync(animated);
        public Task PopToRootAsync() => PopToRootAsync(true);
        public Task PopToRootAsync(bool animated)
        {
            if (_fail) { _fail = false; throw new IOException("Synthetic saved-draft navigation failure."); }
            return inner.PopToRootAsync(animated);
        }
    }
    private static async Task AssertCompositeResourcesConversionAsync(IssuedPageUiContext ui,
        NativeRewardRuntime runtime, BuildPage root, Window window)
    {
        var coordinator = runtime.Coordinator;
        var original = coordinator.State;
        var store = new FileWorkspaceStore(runtime.StateDirectory);
        var before = store.Get(runtime.Id).Value!;
        var beforeFiles = CompletionFiles(runtime);
        Require(before.Document.AuxiliaryState.CharacterCreationCompletionDrafts is not null,
            "SETUP: Resources regression must edit an actually saved composite draft.");
        var actual = new CharacterCreationResourcesInteractionPresenter(
            runtime.Services.GetRequiredService<ICharacterCreationResourcesService>(),
            runtime.Services.GetRequiredService<IOwnerBoundCharacterCreationResourcesService>());
        var state = actual.Load(original).State
            ?? throw new InvalidOperationException("Saved composite Resources authority unavailable.");
        var option = state.Options.FirstOrDefault(row => row.IsEnabled && row.KarmaInvestment > 0
            && row.KarmaInvestment != state.Budget.KarmaInvestment)
            ?? throw new InvalidOperationException("SETUP: no different affordable nonzero conversion.");
        var core = runtime.Services.GetRequiredService<ICharacterCreationResourcesService>()
            .Preview(new(state.Binding, option.OptionId));
        Require(core.Outcome == CharacterCreationResourcesOutcomes.Available
            && core.Value is { CanConfirm: true } corePreview
            && CharacterCreationResourcesRules.IsCanonicalDigest(corePreview.CompositeReviewDigest),
            "SETUP: Core must issue an exact confirmable composite conversion.");
        var prepared = actual.Prepare(original, option.OptionId).PreparedPreview
            ?? throw new InvalidOperationException("Presentation lost the Core composite preview.");
        Require(prepared.CompositeReviewDigest == core.Value!.CompositeReviewDigest
            && CreationResourcesPhoneAuthority.PreparedMatches(prepared, state, original),
            "Android discarded the composite review binding and rejected Core's valid conversion.");
        Require(!CreationResourcesPhoneAuthority.PreparedMatches(prepared with { CompositeReviewDigest = null }, state, original)
            && !CreationResourcesPhoneAuthority.PreparedMatches(prepared with
                { CompositeReviewDigest = "sha256:" + new string('0', 64) }, state, original),
            "Missing or altered composite review binding was accepted by Android.");
        AssertCompletionFilesUnchanged(runtime, beforeFiles);

        var gear = new CharacterCreationGearInteractionPresenter(
            runtime.Services.GetRequiredService<ICharacterCreationGearService>(),
            runtime.Services.GetRequiredService<IOwnerBoundCharacterCreationGearService>());
        var editor = new CreationResourcesPage(coordinator, actual, runtime.Presenter, gear);
        await root.Navigation.PushAsync(editor, false);
        using var editorAlerts = new IssuedPageAlerts(editor, window);
        await editorAlerts.PreflightAsync();
        await ui.DrainDispatchedAsyncVoidAsync();
        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(editor, "OnAppearing")));
        var slider = MinimalVisible(editor).OfType<Slider>().Single(row =>
            row.AutomationId == "creation-resources-karma-slider");
        slider.Value = option.KarmaInvestment;
        await ui.DrainDispatchedAsyncVoidAsync();
        Require(slider.Value == option.KarmaInvestment, "The selected conversion does not match the Core option.");
        AssertCompletionFilesUnchanged(runtime, beforeFiles);
        var choose = MinimalVisible(editor).OfType<Button>().Single(row =>
            row.AutomationId == "creation-resources-option-karma-" + option.KarmaInvestment);
        Require(choose.IsEnabled, "The real Resources route disabled an affordable conversion.");
        await ClickCompletionControlAsync(ui, choose);
        var review = root.Navigation.NavigationStack.Last() as CreationResourcesPreviewPage
            ?? throw new InvalidOperationException("Selecting valid Resources never opened its review page.");
        IssuedPageLifecycle(editor, "OnDisappearing");
        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(review, "OnAppearing")));
        var confirm = MinimalVisible(review).OfType<Button>().Single(row => row.AutomationId == "creation-resources-confirm");
        Require(confirm.IsEnabled, "The exact Core composite preview cannot be saved on Android.");
        var confirmStarted = System.Diagnostics.Stopwatch.StartNew();
        await ClickCompletionControlAsync(ui, confirm);
        Console.WriteLine("RESOURCES_CONFIRM_HANDLER_MS " + confirmStarted.ElapsedMilliseconds.ToString(CultureInfo.InvariantCulture));
        var after = new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!;
        var saved = after.Document.AuxiliaryState.CharacterCreationResourcesDraft;
        Require(after.ContentRevision == before.ContentRevision + 1 && after.SavedRevision == after.ContentRevision
            && after.Document.Content == before.Document.Content && saved is not null
            && saved.SelectedOptionId == option.OptionId && saved.KarmaInvestment == option.KarmaInvestment
            && saved.Budget.TotalStartingNuyen == option.TotalStartingNuyen
            && after.Document.AuxiliaryState.CharacterCreationResourcesReceipts?.Count
                == (before.Document.AuxiliaryState.CharacterCreationResourcesReceipts?.Count ?? 0) + 1,
            "The actual Resources handler did not checkpoint exactly the chosen nonzero conversion.");
        Require(ReferenceEquals(root.Navigation.NavigationStack.Last(), review)
            && MinimalVisible(review).OfType<Border>().Any(row => row.AutomationId == "creation-resources-confirm-receipt"),
            "The actual Resources save did not acknowledge its durable receipt before loading Gear.");
        var next = MinimalVisible(review).OfType<Button>().Single(row => row.AutomationId == "creation-resources-continue-next");
        Require(next.IsEnabled, "The saved Resources receipt has no explicit Continue action.");
        // Back after the saved receipt must refresh the actual newer
        // workspace, not leave the original Resources page on its old revision.
        await root.Navigation.PopAsync(animated: false);
        // Pop dispatches the real page lifecycle. Join it instead of injecting
        // another appearance while that asynchronous refresh is still running.
        await ui.DrainDispatchedAsyncVoidAsync();
        Require(ReferenceEquals(root.Navigation.NavigationStack.Last(), editor),
            "Back after the saved receipt did not return to Resources.");
        Require(coordinator.State.ContentRevision == after.ContentRevision
            && coordinator.State.SavedRevision == after.SavedRevision,
            "Back after Save retained the pre-commit overview revision.");
        var savedNext = MinimalVisible(editor).OfType<Button>().Single(row => row.AutomationId == "creation-resources-open-gear");
        Require(savedNext.IsEnabled, "The reopened saved budget lost its next-step route.");
        await ClickCompletionControlAsync(ui, savedNext);
        Require(root.Navigation.NavigationStack.Last() is CreationGearPage,
            "Explicit Continue did not perform the fresh-authority reads and open Gear.");
        var files = CompletionFiles(runtime);
        ((IButtonController)confirm).SendClicked();
        await ui.DrainDispatchedAsyncVoidAsync();
        var stale = await coordinator.ConfirmCreationResourcesPurchaseAsync(actual, original, prepared);
        Require(stale.Receipt is null, "The consumed original Resources display dispatched another save.");
        AssertCompletionFilesUnchanged(runtime, files);

        var reopened = new CharacterCreationResourcesService(new FileWorkspaceStore(runtime.StateDirectory),
            runtime.Services.GetRequiredService<ICharacterSourceDataResolver>(),
            runtime.Services.GetRequiredService<ICharacterFileQueries>()).Load(new(runtime.Id));
        Require(reopened.Value is { PendingDraft: { } restored }
            && restored.SelectedOptionId == option.OptionId && restored.KarmaInvestment == option.KarmaInvestment
            && reopened.Value.Budget.TotalStartingNuyen == option.TotalStartingNuyen,
            "A fresh file-backed Core service lost the composite conversion.");
        var completion = await coordinator.LoadCreationCompletionInputsAsync();
        Require(completion.Value?.Skills.CompositeBaseline?.Selections.TotalKarmaInvestment == option.KarmaInvestment,
            "The conversion receipt did not atomically update the retained completion selections.");
        Require(editorAlerts.Titles.Count == 0, "A valid Resources selection showed a failure alert.");
        Console.WriteLine("PASS actual composite Resources nonzero review/save/reopen and stale-submit refusal");
    }

}

internal static partial class AfterRunAuthorityHarness
{
    internal static async Task RunCreationDashboardSaveContentionAsync(string contentRoot)
    {
        await VerifyScheduledReadPauseAsync();
        foreach (string scenario in new[] { "normal", "owner-aba", "page-leave", "refresh-during-save",
                     "other-page-reader", "other-page-owner-aba", "other-page-page-leave" })
            await RunCreationDashboardSaveContentionCaseAsync(contentRoot, scenario);
    }

    private static async Task VerifyScheduledReadPauseAsync()
    {
        var account = new AndroidAccountLinkService(null!, null!, null!, null!);
        var owners = new AndroidAccountOwnerContextAccessor(account);
        var credentials = (SemaphoreSlim)typeof(AndroidAccountLinkService)
            .GetField("_credentialCommitGate", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(account)!;
        credentials.Wait();
        try { account.OwnerAuthority.PublishLocal(); }
        finally { credentials.Release(); }
        var owner = owners.Capture();
        int NestedRead() => owners.RunScheduledRead(owner, () => owners.RunScheduledRead(owner, () =>
        {
            Require(owners.TryAcquire(owner, out var lease), "Nested scheduled read lost original owner admission.");
            using (lease) return 17;
        }, default), default);
        Require(await Task.Run(NestedRead).WaitAsync(TimeSpan.FromSeconds(5)) == 17,
            "Nested scheduled reads did not complete.");
        using var canceled = new CancellationTokenSource();
        int ran = 0;
        using (var pause = await owners.PauseScheduledReadsAsync(default))
        {
            Task queued = Task.Run(() => owners.RunScheduledRead(owner,
                () => Interlocked.Increment(ref ran), canceled.Token));
            await Task.Delay(50);
            Require(!queued.IsCompleted && Volatile.Read(ref ran) == 0,
                "A new scheduled reader entered while Save paused reads.");
            canceled.Cancel();
            try
            {
                await queued.WaitAsync(TimeSpan.FromSeconds(5));
                throw new InvalidOperationException("Canceled scheduled read was allowed to run.");
            }
            catch (OperationCanceledException) { }
            Require(Volatile.Read(ref ran) == 0, "Canceled queued reader executed.");
            Require(owners.TryAcquire(owner, out var lease), "Read pause replaced or weakened Core owner admission.");
            lease.Dispose();
        }
        Require(await Task.Run(NestedRead).WaitAsync(TimeSpan.FromSeconds(5)) == 17,
            "Releasing the Save pause did not restore scheduled reads.");
        Console.WriteLine("PASS scheduled-read pause preserves nested reads, cancellation and Core owner admission");
    }

    private static async Task RunCreationDashboardSaveContentionCaseAsync(string contentRoot, string scenario)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            var previousApp = Application.Current;
            var app = new ReviewRouteApplication();
            Application.Current = app;
            var window = (Window)((Microsoft.Maui.IApplication)app).CreateWindow(null!);
            // Exactly the production Android owner admission, with synthetic
            // local identity and no credential/network dependencies invoked.
            var account = new AndroidAccountLinkService(null!, null!, null!, null!);
            var owners = new AndroidAccountOwnerContextAccessor(account);
            var credentialGate = (SemaphoreSlim)typeof(AndroidAccountLinkService)
                .GetField("_credentialCommitGate", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(account)!;
            credentialGate.Wait();
            try { account.OwnerAuthority.PublishLocal(); }
            finally { credentialGate.Release(); }
            await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners,
                creationPrerequisite: true, creationAttributes: true, creationSkills: true,
                creationFinalization: true, productionCreationOverview: true);
            using var release = new ManualResetEventSlim();
            Task? otherReader = null;
            try
            {
                var coordinator = runtime.Coordinator;
                await coordinator.InitializeAsync();
                await AccountStartupTask(coordinator).WaitAsync(TimeSpan.FromSeconds(10));
                var ready = PrepareActualFinalizationReadyContext(runtime, stopBeforeAttributes: true);
                await runtime.Shell.InitializeAsync(default);
                await runtime.Presenter.InitializeAsync(default);
                await runtime.Presenter.LoadAsync(ready.Id, default);
                Require(coordinator.State.DisplayOwnerContext == owners.Capture()
                    && coordinator.State.Session.OwnerContext == owners.Capture()
                    && coordinator.State.WorkspaceId == ready.Id && coordinator.State.Error is null,
                    "Android owner fixture was not loaded correctly.");
                var root = new BuildPage(coordinator);
                var scroll = (IScrollViewController)(ScrollView)root.Content!;
                scroll.ScrollToRequested += (_, _) => scroll.SendScrollFinished();
                var shell = new Shell();
                shell.Items.Add(new ShellContent { Content = root });
                window.Page = shell;
                await ui.DrainDispatchedAsyncVoidAsync();
                IssuedPageLifecycle(root, "OnDisappearing");
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(root, "OnAppearing")));
                await ui.DrainDispatchedAsyncVoidAsync();
                var projectionField = typeof(BuildPage).GetField("_creationProjection", BindingFlags.NonPublic | BindingFlags.Instance)!;
                for (int wait = 0; wait < 1000 && (projectionField.GetValue(root) as CreationDashboardAuthorityProjection)?.Progress.HasLoading != false; wait++)
                    await Task.Delay(20);
                Require((projectionField.GetValue(root) as CreationDashboardAuthorityProjection)?.Progress.HasLoading == false,
                    "Dashboard setup did not finish its initial projections.");
                var original = coordinator.State;
                var owner = owners.Capture();
                var loaded = await Task.Run(() => owners.RunScheduledRead(owner,
                    () => coordinator.LoadCreationPrerequisiteInBackground(original), default));
                Require(CreationDashboardProjectionBinding.TryCreate(original, original.CreationWizard!, out var binding)
                    && binding is not null, "Current dashboard binding missing.");
                var queue = (LatestBackgroundProjectionQueue<CreationDashboardProjectionBinding, CreationPrerequisitePhoneLoad>)
                    typeof(BuildPage).GetField("_creationPrerequisiteQueue", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(root)!;
                queue.Cancel();
                var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                CreationPrerequisitePhoneLoad ReadWhileHoldingOwner(CancellationToken ct) => owners.RunScheduledRead(owner, () =>
                {
                    Require(owners.TryAcquire(owner, out var lease), "Background reader did not acquire the real Android owner.");
                    using (lease)
                    {
                        entered.TrySetResult();
                        Require(release.Wait(TimeSpan.FromSeconds(15)), "Held reader was not released.");
                    }
                    if (scenario is "owner-aba" or "other-page-owner-aba")
                    {
                        credentialGate.Wait();
                        try
                        {
                            account.OwnerAuthority.PublishLinked("fixture-install", "fixture-grant", "fixture-owner", DateTimeOffset.UtcNow.AddHours(1));
                            account.OwnerAuthority.PublishLocal();
                        }
                        finally { credentialGate.Release(); }
                    }
                    return loaded;
                }, ct);
                // Model an in-flight scheduled read owned by a departed child
                // page. It shares Android admission but is not a BuildPage queue.
                if (scenario.StartsWith("other-page-", StringComparison.Ordinal))
                    otherReader = Task.Run(() => ReadWhileHoldingOwner(default));
                else
                    Require(queue.TryRequest(binding!, (_, ct) => ReadWhileHoldingOwner(ct), out _),
                        "Background read was not scheduled.");
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                var save = root.ToolbarItems.Single(item => item.AutomationId == "build-save-runner");
                Require(save.IsEnabled, "Main Save was unavailable before the gesture.");
                var beforeSaveFiles = CompletionFiles(runtime);
                Require(!coordinator.HasDurableSaveNotice, "Setup unexpectedly had a Save acknowledgement.");
                Task pending = ui.BeginAsyncVoid(() => save.Command.Execute(null));
                try
                {
                    await Task.Delay(250);
                    Require(!pending.IsCompleted && !save.IsEnabled && coordinator.State.Error is null,
                        "Save attempted mutation admission before the scheduled reader released its owner lease. Error=" + coordinator.State.Error);
                    var heartbeat = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    ui.Post(_ => heartbeat.SetResult(), null);
                    await heartbeat.Task.WaitAsync(TimeSpan.FromSeconds(2));
                    save.Command.Execute(null);
                    Require(!pending.IsCompleted, "Duplicate Save replaced the pending gesture.");
                    if (scenario == "refresh-during-save")
                    {
                        // Reproduce a queued native completion arriving after
                        // Save has joined its original readers. It must not
                        // restart dashboard reads or re-enable duplicate Save.
                        typeof(BuildPage).GetMethod("RequestCreationAuthorityRefresh",
                            BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(root, null);
                        await Task.Delay(250);
                        Require(projectionField.GetValue(root) is null && !save.IsEnabled,
                            "Queued refresh restarted readers while Save was awaiting owner admission.");
                    }
                    if (scenario is "page-leave" or "other-page-page-leave") IssuedPageLifecycle(root, "OnDisappearing");
                }
                finally { release.Set(); }
                await pending.WaitAsync(TimeSpan.FromSeconds(30));
                await ui.DrainDispatchedAsyncVoidAsync();
                Require(coordinator.State.Error is null, "Save failed during Android dashboard read contention: " + coordinator.State.Error);
                if (scenario is "normal" or "refresh-during-save" or "other-page-reader")
                {
                    Require(coordinator.HasDurableSaveNotice && coordinator.State.ContentRevision == coordinator.State.SavedRevision,
                        "Joined Save did not acknowledge durable storage.");
                }
                else
                {
                    Require(!coordinator.HasDurableSaveNotice, "Departed or changed-owner gesture was saved.");
                    AssertCompletionFilesUnchanged(runtime, beforeSaveFiles);
                }
                Console.WriteLine("PASS main Save joins dashboard reads with real Android owner admission: " + scenario);
            }
            finally
            {
                release.Set();
                if (otherReader is not null) await otherReader.WaitAsync(TimeSpan.FromSeconds(10));
                window.Page = null;
                Application.Current = previousApp;
            }
        });
    }
}
