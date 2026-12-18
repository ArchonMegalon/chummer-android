using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Chummer.Android.Native;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Owners;
using Chummer.Contracts.Workspaces;
using Chummer.Infrastructure.Workspaces;
using Microsoft.Maui.Controls;

internal static partial class AfterRunAuthorityHarness
{
    // Controlled pre-TalentAccess serialized fixtures from actual catalogs. This
    // is NOT an exported historical Play build or an Android Activity/alert test.
    public static async Task RunSkillsReReviewCasesAsync(string contentRoot, string sourceDirectory,
        ICharacterSourceDataResolver resolver, CharacterWorkspaceId id, CharacterCreationSkillsState sourceState,
        CharacterCreationSkillsPreview sourcePreview, CharacterCreationSkillsReceipt sourceReceipt)
    {
        // Pure dashboard projection cases; these do not claim a native Activity
        // journey or fabricate saved history from a stage's position/readiness.
        var freshSkills = new CharacterCreationFoundationResult<CharacterCreationSkillsState>(
            CharacterCreationFoundationOutcomes.Success,
            sourceState with { PendingDraft = null, AttributesDraft = null, CanEdit = false,
                Blockers = [CharacterCreationSkillsBlockers.AttributesDraftRequired] },
            [CharacterCreationSkillsBlockers.AttributesDraftRequired]);
        var freshRecovery = BuildPageUiProjection.SkillsRecovery(freshSkills);
        Require(freshRecovery.HasSavedDraft == false && !freshRecovery.CanCheck(false),
            "An authoritative fresh blocked snapshot offered saved Skills recovery.");
        Require(BuildPageUiProjection.SkillsRecovery(null) is { HasSavedDraft: null } unknown
            && unknown.CanCheck(false) && unknown.CheckResourceKey == "Skills.CheckAvailability",
            "Unloaded Skills asserted a saved draft or lost its neutral check.");
        var failedSkills = new CharacterCreationFoundationResult<CharacterCreationSkillsState>(
            CharacterCreationFoundationOutcomes.Blocked, null, [CharacterCreationSkillsBlockers.WorkspaceUnavailable]);
        Require(BuildPageUiProjection.SkillsRecovery(failedSkills).HasSavedDraft is null,
            "Failed loading was confused with authoritative absence or saved history.");
        foreach (var locale in new[] { "de-AT", "en-GB", "es-MX" })
            foreach (var key in new[] { "Title", "Intro", "ConfirmBody", "Removed", "Restore", "Check", "Unavailable", "CheckSave" })
                Require(CreationAllocationStrings.Get("SkillsReReview." + key, "missing", CultureInfo.GetCultureInfo(locale)) != "missing",
                    "Missing real re-review satellite resource: " + locale + "/" + key);
        foreach (var (obsolete, failCommittedRead, linked, uncertain) in new[]
                     { (false, false, false, false), (false, false, true, false), (true, false, true, false),
                       (false, true, true, false), (false, false, true, true) })
        {
            string? path = null;
            SkillsReReviewReadProbe? entryProbe = null;
            AttributesCommitProbe? attributesProbe = null;
            FailedCommittedSkillsRead? failedSave = null;
            var owners = new ControlledLinkedOwner();
            var owner = linked ? ContactsOwnerA : OwnerScope.LocalSingleUser;
            owners.Set(owner);
            await using var runtime = new NativeRewardRuntime(contentRoot, creationSkillsSeed: target =>
                path = SeedHistoricalSkills(target, sourceDirectory, resolver, id, sourceState, sourcePreview, sourceReceipt, obsolete, owner),
                skillsDecorator: inner => failCommittedRead || uncertain ? failedSave = new FailedCommittedSkillsRead(inner, uncertain)
                    : entryProbe = new SkillsReReviewReadProbe(inner), linkedOwners: owners, creationAttributes: true,
                attributesDecorator: inner => attributesProbe = new(inner));
            runtime.Id = id;
            await runtime.Coordinator.InitializeAsync();
            await runtime.Presenter.LoadAsync(id, default);
            Require(runtime.Coordinator.State.Profile?.Created == false && runtime.Coordinator.State.WorkspaceId == id,
                "Real Presentation did not load the historical Creation runner.");
            byte[] before = File.ReadAllBytes(path!);
            var store = new FileWorkspaceStore(runtime.StateDirectory);
            WorkspaceStoreReadResult ReadCurrent() => linked ? store.Get(owner, id) : store.Get(id);
            var original = ReadCurrent().Value!;
            if (linked) Require(!store.Get(id).Success, "A legacy copy masked a wrong-partition review.");
            var originalReceipt = original.Document.AuxiliaryState.CharacterCreationSkillsReceipts!.Single();
            Require(runtime.Coordinator.LoadCreationSkills().Value is null,
                "Ordinary phone Skills editing was silently unlocked for pre-policy history.");
            var loaded = runtime.Coordinator.LoadCreationSkillsReReview();
            Require(loaded.Value is not null, "Actual native re-review unavailable: " + string.Join(",", loaded.Blockers));
            var state = loaded.Value!;
            var savedSkills = new CharacterCreationFoundationResult<CharacterCreationSkillsState>(
                CharacterCreationFoundationOutcomes.Success,
                state.CurrentState with { PendingDraft = state.HistoricalDraft }, state.CurrentState.Blockers);
            var savedRecovery = BuildPageUiProjection.SkillsRecovery(savedSkills);
            Require(savedRecovery.HasSavedDraft == true && savedRecovery.CanCheck(false)
                && !savedRecovery.CanCheck(true) && savedRecovery.CheckResourceKey == "SkillsReReview.Check",
                "A real historical draft lost guarded re-review or replaced an editable Skills route.");
            if (entryProbe is not null)
            {
                await SkillsReReviewDashboardEntryAsync(runtime.Coordinator, entryProbe, obsolete);
                await SkillsReReviewBudgetEntryAsync(runtime.Coordinator);
            }
            Require(File.ReadAllBytes(path!).SequenceEqual(before), "Opening or leaving the actual dashboard recovery route changed history.");
            if (linked && !failCommittedRead && !obsolete)
            {
                owners.Set(ContactsOwnerB);
                owners.Set(owner);
                Require(!runtime.Coordinator.IsCreationSkillsReReviewStateCurrent(state)
                    && runtime.Coordinator.LoadCreationSkillsReReview().Value is null
                    && runtime.Coordinator.PreviewCreationSkillsReReview(state.Binding,
                        state.HistoricalDraft.Allocations, state.HistoricalDraft.GroupAllocations).Value is null,
                    "A→B→A revived a retained review or silently rebound it to a new owner lifetime.");
                Require((await runtime.Coordinator.ConfirmCreationSkillsReReviewAsync(state.InitialPreview,
                    state.HistoricalDraft.Allocations, state.HistoricalDraft.GroupAllocations, true)).Receipt is null,
                    "A stale owner-lifetime review committed.");
                Require(File.ReadAllBytes(path!).SequenceEqual(before), "Rejected owner review changed the workspace.");
                await HydrateFinalizationOwnerAsync(runtime, owners, original);
                state = runtime.Coordinator.LoadCreationSkillsReReview().Value
                    ?? throw new InvalidOperationException("An explicit fresh owner-bound reopen failed.");
            }
            var draft = new CreationSkillsReReviewPhoneDraft();
            Require(draft.Bind(state, runtime.Coordinator.State) && !state.CurrentState.CanEdit,
                "Re-review forged ordinary editable authority.");
            Require(draft.CanConfirm(runtime.Coordinator.State) == !obsolete, "Historical choices were confused with current legality.");
            Require(!draft.Bind(state with { SnapshotDigest = "invented" }, runtime.Coordinator.State), "Accepted invented review hash.");
            Require(!draft.Bind(state, Program.NewCreationOverview(id, state.Binding.Current.ContentRevision + 1, state.Binding.Current.SavedRevision)),
                "Re-review accepted a stale overview.");
            var page = new CreationSkillsReReviewPage(runtime.Coordinator, state);
            RefreshSkillsReReview(page);
            Require(!SkillsReviewButton(page).IsEnabled, "A detached native page enabled confirmation.");
            // Managed appearance stand-in only; no Activity attachment claim.
            typeof(CreationSkillsReReviewPage).GetField("_attached", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(page, true);
            ((VerticalStackLayout)((ScrollView)page.Content!).Content).IsEnabled = true;
            RefreshSkillsReReview(page);
            var body = (VerticalStackLayout)((ScrollView)page.Content!).Content;
            Require(body.Children.OfType<Border>().Any(row => row.AutomationId?.StartsWith("creation-skills-rereview-change-", StringComparison.Ordinal) == true),
                "Actual native page omitted the historical/current comparison.");
            Require(SkillsReviewButton(page).IsEnabled == !obsolete, "Native Apply ignored Core blockers.");
            CultureInfo previousLanguage = CultureInfo.CurrentUICulture;
            try
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("de-AT");
                string digestBeforeDisplay = state.InitialPreview.PreviewDigest;
                RefreshSkillsReReview(page);
                foreach (var change in state.InitialPreview.Changes)
                {
                    string expected = change.Kind == "skill-group" ? SkillCatalogStrings.GroupName(change.Name)
                        : SkillCatalogStrings.SkillName(change.Kind, change.SourceId, change.Name);
                    Require(SkillsReviewVisibleLabels(body).Any(label => label.Text == expected),
                        "Historical review bypassed localized catalog names: " + change.Name);
                }
                Require(state.InitialPreview.PreviewDigest == digestBeforeDisplay && File.ReadAllBytes(path!).SequenceEqual(before),
                    "Displaying German catalog names changed review identity or persisted runner bytes.");
            }
            finally
            {
                CultureInfo.CurrentUICulture = previousLanguage;
                RefreshSkillsReReview(page);
            }
            var details = SkillsReviewTechnicalContent(page);
            Require(!details.IsVisible && details.Children.OfType<Label>()
                .Any(label => label.AutomationId == "creation-skills-rereview-binding"),
                "Historical review exposed technical binding or discarded diagnostic data.");
            Require(!SkillsReviewVisibleLabels(body).Any(label => state.InitialPreview.Changes
                .SelectMany(change => change.SourceAnchorIds).Any(anchor => label.Text?.Contains(anchor, StringComparison.Ordinal) == true)),
                "Exact source anchors were visible outside the collapsed diagnostic panel.");
            if (obsolete)
                Require(SkillsReviewVisibleLabels(body).Any(label => label.Text ==
                    CreationAllocationStrings.SkillBlocker(CharacterCreationSkillsBlockers.TalentAccessRequired)),
                    "Historical Talent conflict did not display actionable localized guidance.");
            var nativeDraft = (CreationSkillsReReviewPhoneDraft)typeof(CreationSkillsReReviewPage)
                .GetField("_draft", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!;
            Require((await runtime.Coordinator.ConfirmCreationSkillsReReviewAsync(draft.Preview!, draft.Skills, draft.Groups, false)).Receipt is null,
                "Coordinator saved without explicit historical review.");
            if (obsolete)
            {
                foreach (string name in new[] { "Compiling", "Decompiling" })
                {
                    string sourceId = state.CurrentState.Authority.ActiveSkills.Single(row => row.Name == name).SourceSkillId;
                    var proposed = nativeDraft.Skills.Where(row => row.SourceSkillId != sourceId).ToArray();
                    await (Task)typeof(CreationSkillsReReviewPage).GetMethod("ProposeAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
                        .Invoke(page, [proposed, nativeDraft.Groups])!;
                    RefreshSkillsReReview(page);
                    Require(nativeDraft.Preview!.Changes.Single(row => row.SourceId == sourceId).Removed,
                        "Native correction erased rather than displayed the removed historical row.");
                    Require(SkillsReviewButton(page).IsEnabled == (name == "Decompiling"),
                        "An intermediate blocked proposal was discarded or became saveable.");
                }
                // Explicit restoration is a proposal, not a history mutation.
                string compiling = state.CurrentState.Authority.ActiveSkills.Single(row => row.Name == "Compiling").SourceSkillId;
                var restore = nativeDraft.Skills.Concat(state.HistoricalDraft.Allocations.Where(row => row.SourceSkillId == compiling)).ToArray();
                var restored = runtime.Coordinator.PreviewCreationSkillsReReview(state.Binding, restore, nativeDraft.Groups);
                Require(restored.Value is { CurrentPreview.CanConfirm: false } && restored.Value.Changes.Single(row => row.SourceId == compiling).Removed == false,
                    "Restoring an obsolete choice bypassed current Core rules.");
            }
            var preview = nativeDraft.Preview!;
            var skills = nativeDraft.Skills.ToArray();
            var groups = nativeDraft.Groups.ToArray();
            var hostile = preview with { Changes = preview.Changes.Select((row, index) => index == 0 ? row with { CandidatePointCost = 0, Name = "invented" } : row).ToArray(), PreviewDigest = string.Empty };
            hostile = hostile with { PreviewDigest = CharacterCreationSkillsDigest.Compute(hostile) };
            Require((await runtime.Coordinator.ConfirmCreationSkillsReReviewAsync(hostile, skills, groups, true)).Receipt is null,
                "Self-rehashed comparison bypassed authoritative Core reprojection.");
            Require(File.ReadAllBytes(path!).SequenceEqual(before), "Load, preview, cancel or rejected confirmation changed history.");
            typeof(CreationSkillsReReviewPage).GetMethod("OnDisappearing", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, null);
            await (Task)typeof(CreationSkillsReReviewPage).GetMethod("ProposeAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(page, [Array.Empty<CharacterCreationSkillAllocation>(), groups])!;
            Require(nativeDraft.Preview!.PreviewDigest == preview.PreviewDigest,
                "A queued action changed the proposal after page departure.");
            var confirmed = await ConfirmSkillsReReviewThroughPageAsync(runtime, page,
                expectForward: !failCommittedRead && !uncertain, departAfterCommit: !linked ? entryProbe : null,
                attributesProbe!);
            if (uncertain)
            {
                Require(confirmed.Outcome == "outcome-unknown" && confirmed.Receipt is null && failedSave!.ConfirmCalls == 1,
                    "An unobserved save was reported as a confirmed failure or success.");
                typeof(CreationSkillsReReviewPage).GetField("_confirmation", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(page, confirmed);
                RefreshSkillsReReview(page);
                Require(!body.Children.OfType<Button>().Any(button => button.AutomationId == "creation-skills-rereview-confirm")
                    && !body.Children.OfType<Label>().Any(label => label.Text == CreationAllocationStrings.Get("SkillsReReview.Intro", "missing"))
                    && body.Children.OfType<Label>().Any(label => label.Text == CreationAllocationStrings.Get("SkillsReReview.CheckSave", "missing")),
                    "An uncertain native save invited automatic reapplication or claimed nothing changed.");
                Require((await runtime.Coordinator.ConfirmCreationSkillsReReviewAsync(preview, skills, groups, true)).Receipt is null
                    && failedSave!.ConfirmCalls == 1, "An uncertain admitted save was automatically replayed.");
                var observed = new OwnerBoundCharacterCreationSkillsService(new FileWorkspaceStore(runtime.StateDirectory), owners, resolver)
                    .Load(owners.Capture(), new(id)).Value!;
                var actual = ReadCurrent().Value!;
                Require(actual.ContentRevision == original.ContentRevision + 1
                    && actual.Document.AuxiliaryState.CharacterCreationSkillsReceipts is { Count: 2 } history
                    && CreationSkillsReReviewPhoneAuthority.ReceiptMatches(history[1], preview, observed,
                        CreationSkillsReReviewPhoneAuthority.IdempotencyKey(preview)),
                    "Cold observation did not preserve the once-committed uncertain save.");
                Console.WriteLine("PASS linked Skills uncertain save → no automatic retry → cold observation finds one exact receipt (managed)");
                continue;
            }
            Require(confirmed.Outcome == CharacterCreationFoundationOutcomes.Success && confirmed.Receipt is not null,
                "Actual coordinator commit lost its durable receipt: " + string.Join(",", confirmed.Blockers));
            if (failCommittedRead)
            {
                Require(confirmed.RefreshedState is null && confirmed.Blockers.Contains(CharacterCreationSkillsBlockers.PostCommitRefreshRequired),
                    "A failed post-commit read hid the save or claimed fresh state.");
                typeof(CreationSkillsReReviewPage).GetField("_confirmation", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(page, confirmed);
                RefreshSkillsReReview(page);
                Require(!body.Children.OfType<Button>().Any(button => button.AutomationId == "creation-skills-rereview-confirm")
                    && SkillsReviewTechnicalContent(page).Children.OfType<Label>().Any(label =>
                        label.AutomationId == "creation-skills-rereview-receipt" && label.Text == confirmed.Receipt!.ReceiptDigest)
                    && !SkillsReviewTechnicalContent(page).IsVisible,
                    "The native receipt-bearing failure view offered another apply.");
                await runtime.Presenter.LoadAsync(id, default); // Explicit reopen, not a retry of the mutation.
            }
            else Require(confirmed.RefreshedState is not null && confirmed.Blockers.Count == 0,
                "Actual presenter/shell refresh failed: " + string.Join(",", confirmed.Blockers));
            var current = new OwnerBoundCharacterCreationSkillsService(new FileWorkspaceStore(runtime.StateDirectory), owners, resolver)
                .Load(owners.Capture(), new(id)).Value!;
            var coldPhone = new CreationSkillsPhoneDraft();
            coldPhone.Bind(current, runtime.Coordinator.State);
            Require(coldPhone.Matches(current, runtime.Coordinator.State), "Cold ordinary Skills phone did not reopen after explicit re-review.");
            string key = CreationSkillsReReviewPhoneAuthority.IdempotencyKey(preview);
            Require(CreationSkillsReReviewPhoneAuthority.ReceiptMatches(confirmed.Receipt!, preview, current, key),
                "Phone receipt did not match the exact reviewed projections and prior receipt.");
            var wrongHistory = confirmed.Receipt! with { PreviousReceiptDigest = sourceReceipt.ReceiptDigest, ReceiptDigest = string.Empty };
            wrongHistory = wrongHistory with { ReceiptDigest = CharacterCreationSkillsDigest.ComputeReceipt(wrongHistory) };
            Require(!CreationSkillsReReviewPhoneAuthority.ReceiptMatches(wrongHistory, preview, current, key),
                "An independently rehashed receipt lost the historical chain binding.");
            var after = ReadCurrent().Value!;
            Require(after.ContentRevision == original.ContentRevision + 1
                && after.Document.Content == original.Document.Content
                && CreationSkillsReReviewPhoneAuthority.Equal(after.Document.AuxiliaryState.CharacterCreationPrerequisiteDraft,
                    original.Document.AuxiliaryState.CharacterCreationPrerequisiteDraft)
                && CreationSkillsReReviewPhoneAuthority.Equal(after.Document.AuxiliaryState.CharacterCreationAttributesDraft,
                    original.Document.AuxiliaryState.CharacterCreationAttributesDraft),
                "Re-review changed unrelated source choices, attributes or character XML.");
            Require(after.Document.AuxiliaryState.CharacterCreationSkillsReceipts is { Count: 2 } receipts
                && receipts[0].ReceiptDigest == originalReceipt.ReceiptDigest
                && receipts[1].PreviousReceiptDigest == originalReceipt.ReceiptDigest,
                "Explicit re-review failed to append to immutable history.");
            var replay = new OwnerBoundCharacterCreationSkillsService(new FileWorkspaceStore(runtime.StateDirectory), owners, resolver).ConfirmReReview(owners.Capture(),
                new(preview.Binding, skills, groups, preview.PreviewDigest, CreationSkillsReReviewPhoneAuthority.IdempotencyKey(preview), true, true));
            Require(replay.Value?.ReceiptDigest == confirmed.Receipt!.ReceiptDigest
                && ReadCurrent().Value!.ContentRevision == after.ContentRevision, "Exact cold retry produced another mutation.");
            Require(runtime.Coordinator.LoadCreationSkillsReReview().Value is null,
                "A completed migration remained eligible for automatic reapplication.");
            if (linked)
            {
                var retainedAttributes = runtime.Coordinator.LoadCreationAttributes().Value!;
                owners.Set(ContactsOwnerB);
                Require(!runtime.Coordinator.CanDisplayCreationSkillsReReviewReceipt(confirmed.Receipt!),
                    "A receipt remained visible to another account.");
                Require(runtime.Coordinator.ReloadCreationAttributesForPage(retainedAttributes, default).Value is null,
                    "Attributes re-entry changed to a different account.");
                owners.Set(owner);
                Require(!runtime.Coordinator.CanDisplayCreationSkillsReReviewReceipt(confirmed.Receipt!),
                    "A→B→A revived a receipt retained by an old display lifetime.");
                await HydrateFinalizationOwnerAsync(runtime, owners, after);
                Require(runtime.Coordinator.LoadCreationAttributes().Value is not null
                    && runtime.Coordinator.ReloadCreationAttributesForPage(retainedAttributes, default).Value is null,
                    "A fresh owner-A display rehabilitated an old Attributes page after owner A→B→A.");
            }
            Console.WriteLine("PASS native historical Skills review → " + (obsolete ? "two incremental repairs" : "unchanged legal choices")
                + (failCommittedRead ? " → failed committed read retains receipt → explicit reopen" : " → real presenter/shell")
                + " → cold reopen/replay (managed; no Activity proof)");
        }
    }

    private static async Task<CreationSkillsPhoneConfirmResult> ConfirmSkillsReReviewThroughPageAsync(
        NativeRewardRuntime runtime, CreationSkillsReReviewPage page, bool expectForward,
        SkillsReReviewReadProbe? departAfterCommit, AttributesCommitProbe attributesProbe)
    {
        using var ui = new IssuedPageUiContext();
        CreationSkillsPhoneConfirmResult? result = null;
        await ui.RunAsync(async () =>
        {
            var attributes = runtime.Coordinator.LoadCreationAttributes().Value
                ?? throw new InvalidOperationException("SETUP: real Attributes parent is unavailable.");
            Require(runtime.Coordinator.ReloadCreationAttributesForPage(attributes with { }, default).Value is null,
                "Attributes re-entry accepted an unissued lookalike snapshot.");
            var prior = new CreationAttributesPage(runtime.Coordinator, attributes);
            var nav = new NavigationPage(prior);
            var window = new Window(nav);
            CreationIntegerSlider? retiredSlider = null;
            try
            {
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => SkillsReReviewPageLifecycle(prior, "OnAppearing")));
                Require(MinimalVisible(prior).OfType<Slider>().Any(),
                    "SETUP: real Attributes parent did not render allocation sliders.");
                retiredSlider = MinimalVisible(prior).OfType<CreationIntegerSlider>().First(x => x.IsEnabled);
                await RetireSkillsReReviewTestPageAsync(prior);
                await nav.PushAsync(page, animated: false);
                using var alerts = new IssuedPageAlerts(page, window, args => args.SetResult(true));
                await alerts.PreflightAsync();
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => SkillsReReviewPageLifecycle(page, "OnAppearing")));
                var confirm = SkillsReviewButton(page);
                Require(confirm.IsEnabled, "SETUP: current reviewed Skills cannot be confirmed through the actual page.");
                if (departAfterCommit is not null)
                    departAfterCommit.AfterConfirm = () =>
                    {
                        var departed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                        ui.Post(_ =>
                        {
                            try { SkillsReReviewPageLifecycle(page, "OnDisappearing"); departed.SetResult(); }
                            catch (Exception error) { departed.SetException(error); }
                        }, null);
                        departed.Task.WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
                    };
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)confirm).SendClicked()));
                result = (CreationSkillsPhoneConfirmResult?)typeof(CreationSkillsReReviewPage)
                    .GetField("_confirmation", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page);
                Require(result is not null && alerts.Titles.Count == 1,
                    "Skills review did not obtain one explicit confirmation and retain its outcome.");
                var nextAction = page.ToolbarItems.Single(item => item.AutomationId == "creation-review-next-action");
                var command = nextAction.Command ?? throw new InvalidOperationException("Missing Skills continuation command.");
                if (departAfterCommit is not null)
                {
                    departAfterCommit.AfterConfirm = null;
                    Require(ReferenceEquals(nav.Navigation.NavigationStack.Last(), page),
                        "A completed save stole navigation after the review departed.");
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => SkillsReReviewPageLifecycle(page, "OnAppearing")));
                    Require(nextAction.IsEnabled && command.CanExecute(nextAction.CommandParameter)
                        && nextAction.Text == PhoneStrings.Get("CreationAutosaveContinue", "Continue"),
                        "A fresh appearance cannot continue the already-saved exact review.");
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => command.Execute(nextAction.CommandParameter)));
                }
                if (expectForward)
                {
                    Require(nav.Navigation.NavigationStack.Last() is CreationSkillsPage
                        && !nav.Navigation.NavigationStack.Contains(page),
                        "Saved Skills re-review stranded the user on its receipt instead of the editable Skills page.");
                    var next = (CreationSkillsPage)nav.Navigation.NavigationStack.Last();
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => SkillsReReviewPageLifecycle(next, "OnAppearing")));
                    Require(MinimalVisible(next).OfType<SearchBar>().Any(x => x.AutomationId == "creation-skills-search")
                        && runtime.Coordinator.IsCreationSkillsStateCurrent(result!.RefreshedState!),
                        "Forward navigation discarded the exact fresh Skills state or did not render the editor.");
                    await RetireSkillsReReviewTestPageAsync(next);
                    await nav.PopAsync(animated: false);
                    Require(ReferenceEquals(nav.Navigation.NavigationStack.Last(), prior),
                        "Back returned to a consumed historical review.");
                    int attributeReads = attributesProbe.LoadCalls;
                    attributesProbe.BeforeRead = () => Require(!ReferenceEquals(SynchronizationContext.Current, ui),
                        "Returning to Attributes performed its Core read on the UI context.");
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => SkillsReReviewPageLifecycle(prior, "OnAppearing")));
                    attributesProbe.BeforeRead = null;
                    Require(MinimalVisible(prior).OfType<Slider>().Any()
                        && !MinimalVisible(prior).Any(x => x.AutomationId == "creation-attributes-unavailable"),
                        "Back from saved Skills stranded the real Attributes parent on stale authority blockers.");
                    Require(attributesProbe.LoadCalls == attributeReads + 1
                        && !runtime.Coordinator.IsCreationAttributesStateCurrent(attributes),
                        "Re-entry reread repeatedly or revived the retired Attributes snapshot.");
                    long revision = runtime.Coordinator.State.ContentRevision;
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => retiredSlider.Value = retiredSlider.Value < retiredSlider.Maximum
                        ? retiredSlider.Value + 1 : retiredSlider.Value - 1));
                    await prior.FlushAutosaveAsync();
                    Require(runtime.Coordinator.State.ContentRevision == revision && attributesProbe.ConfirmCalls == 0,
                        "Retired allocation controls changed the freshly reopened Attributes draft.");
                    await RetireSkillsReReviewTestPageAsync(prior);
                }
                else
                    Require(ReferenceEquals(nav.Navigation.NavigationStack.Last(), page)
                        && !command.CanExecute(nextAction.CommandParameter)
                        && !MinimalVisible(page).OfType<Button>().Any(x =>
                            x.AutomationId == "creation-skills-rereview-continue" && x.IsEnabled),
                        "An uncertain or unrefreshed save allowed forward editing.");
                ((IButtonController)confirm).SendClicked();
                await ui.DrainDispatchedAsyncVoidAsync();
                Require(alerts.Titles.Count == 1, "A retired confirmation invited another mutation.");
                SkillsReReviewPageLifecycle(page, "OnDisappearing");
                await ui.DrainDispatchedAsyncVoidAsync();
            }
            catch (Exception error)
            {
                Console.Error.WriteLine("Skills re-review page assertion: " + error);
                throw;
            }
            finally
            {
                // Retire and join real derived-page work even when an assertion
                // fails, before disposing the managed UI synchronization context.
                foreach (var pending in nav.Navigation.NavigationStack.OfType<NativePageBase>()
                    .Append(prior).Append(page).Distinct())
                    await RetireSkillsReReviewTestPageAsync(pending);
                await ui.DrainDispatchedAsyncVoidAsync();
                if (retiredSlider is not null)
                {
                    // The intentionally invoked old ValueChanged also queues a
                    // projection on that detached control. Join its affordance
                    // work; it is no longer part of the current page tree.
                    retiredSlider.RetireScale();
                    await retiredSlider.ScalePreparation.WaitAsync(TimeSpan.FromSeconds(20));
                }
            }
        });
        return result!;
    }

    // Invoke the actual derived lifecycle, including draft/slider retirement;
    // NativePageBase alone does not represent an Attributes/Skills departure.
    private static void SkillsReReviewPageLifecycle(NativePageBase page, string method)
        => page.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic,
            binder: null, types: Type.EmptyTypes, modifiers: null)!.Invoke(page, null);

    private static async Task RetireSkillsReReviewTestPageAsync(NativePageBase page)
    {
        var sliders = MinimalVisible(page).OfType<CreationIntegerSlider>().ToArray();
        SkillsReReviewPageLifecycle(page, "OnDisappearing");
        await Task.WhenAll(sliders.Select(x => x.ScalePreparation)).WaitAsync(TimeSpan.FromSeconds(20));
    }

    private static VerticalStackLayout SkillsReviewTechnicalContent(CreationSkillsReReviewPage page) =>
        ((VerticalStackLayout)((ScrollView)page.Content!).Content).Children.OfType<VerticalStackLayout>()
            .Single(panel => panel.AutomationId == "creation-skills-rereview-details")
            .Children.OfType<VerticalStackLayout>().Single();

    private static IEnumerable<Label> SkillsReviewVisibleLabels(View view)
    {
        if (!view.IsVisible) yield break;
        if (view is Label label) yield return label;
        if (view is Layout layout)
            foreach (var child in layout.Children.OfType<View>())
                foreach (var nested in SkillsReviewVisibleLabels(child)) yield return nested;
        if (view is Border { Content: View content })
            foreach (var nested in SkillsReviewVisibleLabels(content)) yield return nested;
    }

    private static void RefreshSkillsReReview(CreationSkillsReReviewPage page) => typeof(CreationSkillsReReviewPage)
        .GetMethod("Refresh", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(page, null);
    private static Button SkillsReviewButton(CreationSkillsReReviewPage page) =>
        ((VerticalStackLayout)((ScrollView)page.Content!).Content).Children.OfType<Button>()
            .Single(button => button.AutomationId == "creation-skills-rereview-confirm");

    private static async Task SkillsReReviewDashboardEntryAsync(RunnerSessionCoordinator coordinator,
        SkillsReReviewReadProbe probe, bool exerciseLateRead)
    {
        Require(coordinator.State.CreationWizard is { } wizard
            && wizard.Steps.Any(step => step.StepId == CharacterCreationWizardStepIds.Skills),
            "The real historical runner has no Creation dashboard/Skills stage.");
        var build = new BuildPage(coordinator);
        var navigation = new NavigationPage(build);
        var open = typeof(BuildPage).GetMethod("OpenCreationSkillsReReviewAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var disappear = typeof(BuildPage).GetMethod("OnDisappearing", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var lifetimeField = typeof(BuildPage).GetField("_creationDashboardRouteReadyLifetime", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var generationField = typeof(BuildPage).GetField("_creationDashboardAppearanceGeneration", BindingFlags.Instance | BindingFlags.NonPublic)!;
        int beforeReads = probe.ReadCount;
        await ((Task)open.Invoke(build, null)!).WaitAsync(TimeSpan.FromSeconds(20));
        Require(probe.ReadCount == beforeReads && navigation.Navigation.NavigationStack.Count == 1,
            "An unattached dashboard scheduled Core reads or navigation.");
        using var lifetime = new CancellationTokenSource();
        lifetimeField.SetValue(build, lifetime);
        generationField.SetValue(build, 1L); // Managed appearance, not Activity proof.
        try
        {
            typeof(BuildPage).GetMethod("AddLegalNextSteps", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(build,
                [coordinator.State.CreationWizard,
                    new CreationDashboardRenderReadiness(() => false, () => false, () => false,
                        () => false, () => false, () => false),
                    new Dictionary<string, CreationBudgetRoute>(),
                    new CreationBudgetRoute("Method", "Blocked", false, () => Task.CompletedTask, [])]);
            var body = (VerticalStackLayout)((ScrollView)build.Content!).Content;
            var recovery = body.Children.OfType<Border>().SelectMany(border => border.Content is Grid grid
                    ? grid.Children.OfType<Button>() : Enumerable.Empty<Button>())
                .Single(button => button.AutomationId == "creation-skills-rereview-open");
            Require(recovery.IsEnabled, "The real dashboard omitted the separate recovery route for blocked Skills.");
            await ((Task)open.Invoke(build, null)!).WaitAsync(TimeSpan.FromSeconds(20));
            Require(navigation.CurrentPage is CreationSkillsReReviewPage && navigation.Navigation.NavigationStack.Count == 2,
                "Dashboard recovery did not reach the comparison page or used the ordinary invalid Skills editor.");
            var target = (CreationSkillsReReviewPage)navigation.CurrentPage;
            RefreshSkillsReReview(target);
            Require(SkillsReviewTechnicalContent(target).Children.OfType<Label>()
                .Any(label => label.AutomationId == "creation-skills-rereview-binding")
                && !SkillsReviewTechnicalContent(target).IsVisible,
                "The dashboard-created destination did not retain the exact Core review binding.");
        }
        finally { disappear.Invoke(build, null); }
        if (!exerciseLateRead) return;

        var departed = new BuildPage(coordinator);
        var departedNavigation = new NavigationPage(departed);
        using var departedLifetime = new CancellationTokenSource();
        using var returnedLifetime = new CancellationTokenSource();
        lifetimeField.SetValue(departed, departedLifetime);
        generationField.SetValue(departed, 1L);
        probe.PauseNextRead();
        Task pending = (Task)open.Invoke(departed, null)!;
        try
        {
            await probe.ReadEntered.Task.WaitAsync(TimeSpan.FromSeconds(20));
            disappear.Invoke(departed, null);
            // Reappearing on the same runner must not rehabilitate the old
            // response merely because there is now another active lifetime.
            lifetimeField.SetValue(departed, returnedLifetime);
            generationField.SetValue(departed, 3L);
            probe.ReleaseRead.TrySetResult();
            await pending.WaitAsync(TimeSpan.FromSeconds(20));
            Require(departedNavigation.Navigation.NavigationStack.Count == 1
                && ReferenceEquals(departedNavigation.CurrentPage, departed),
                "A late Core response reopened a wizard after dashboard departure.");
            await ((Task)open.Invoke(departed, null)!).WaitAsync(TimeSpan.FromSeconds(20));
            Require(departedNavigation.CurrentPage is CreationSkillsReReviewPage,
                "Rejecting an old response stranded a fresh explicit dashboard entry.");
        }
        finally
        {
            probe.ReleaseRead.TrySetResult();
            await pending.WaitAsync(TimeSpan.FromSeconds(20));
            disappear.Invoke(departed, null);
        }
        Console.WriteLine("PASS actual historical dashboard recovery entry → native comparison; departed/reappearing late read remains inert; fresh entry succeeds (managed navigation)");
    }

    private static async Task SkillsReReviewBudgetEntryAsync(RunnerSessionCoordinator coordinator)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            var page = new BuildPage(coordinator);
            var previous = Application.Current;
            var app = new ReviewRouteApplication();
            Application.Current = app;
            try
            {
                var window = (Window)((Microsoft.Maui.IApplication)app).CreateWindow(null!);
                var nav = new Shell();
                var scroll = (IScrollViewController)(ScrollView)page.Content!;
                scroll.ScrollToRequested += (_, _) => scroll.SendScrollFinished();
                nav.Items.Add(new ShellContent { Content = page });
                window.Page = nav;
                await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(TimeSpan.FromSeconds(30));
                IssuedPageLifecycle(page, "OnDisappearing");
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));

                // Returning from each comparison renders a new dashboard. Tap a current row each time.
                for (int index = 0; index < 3; index++)
                {
                    var snapshot = coordinator.State.CreationWizard!;
                    // Isolate the actual Skills rows for this managed route test;
                    // no ordinary Skills state or exact budget is manufactured.
                    string[] ids = [CharacterCreationBudgetIds.ActiveSkills,
                        CharacterCreationBudgetIds.SkillGroups, CharacterCreationBudgetIds.KnowledgeSkills];
                    snapshot = snapshot with
                    {
                        Steps = snapshot.Steps.Where(row => row.StepId == CharacterCreationWizardStepIds.Skills).ToArray(),
                        Budgets = snapshot.Budgets.Where(row => ids.Contains(row.BudgetId)).ToArray()
                    };
                    Require(snapshot.Budgets.Count == 3 && snapshot.Budgets.All(row => !row.IsExact),
                        "SETUP: historical Skills must have three inexact budget rows.");
                    var stages = typeof(BuildPage).GetMethod("AddWizardStages", BindingFlags.Instance | BindingFlags.NonPublic)!;
                    var pending = new CreationDashboardRenderReadiness(
                        () => false, () => false, () => false, () => false, () => false, () => false);
                    var blocked = (IReadOnlyDictionary<string, CreationBudgetRoute>)stages.Invoke(page,
                        [snapshot, null, null, null, null, null, null, pending])!;
                    Require(!blocked[CharacterCreationWizardStepIds.Skills].CanOpen,
                        "Skills stage opened without current Attributes readiness.");
                    var readiness = new CreationDashboardRenderReadiness(
                        () => true, () => false, () => false, () => false, () => false, () => false);
                    var routes = (IReadOnlyDictionary<string, CreationBudgetRoute>)stages.Invoke(page,
                        [snapshot, null, null, null, null, null, null, readiness])!;
                    Require(routes[CharacterCreationWizardStepIds.Skills].CanOpen && !readiness.Skills,
                        "Blocked Skills did not expose a separate re-review route or falsely became ready.");
                    typeof(BuildPage).GetMethod("AddLegalNextSteps", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page,
                        [snapshot, readiness, routes, new CreationBudgetRoute("Method", "Blocked", false, () => Task.CompletedTask, [])]);
                    typeof(BuildPage).GetMethod("AddBudgetRibbon", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page,
                        [snapshot, null, null, readiness, routes, null, null]);
                    var body = (VerticalStackLayout)((ScrollView)page.Content!).Content!;
                    Require(!body.Children.OfType<Border>().SelectMany(border => border.Content is Grid grid
                        ? grid.Children.OfType<Button>() : Enumerable.Empty<Button>())
                        .Any(button => button.AutomationId == "creation-skills-rereview-open"),
                        "Dashboard duplicated the recovery action despite its canonical Skills route.");
                    var budgetRows = CreationBudgetRows(body).ToArray();
                    Require(budgetRows.Length == 3, "Historical Skills lost an inexact budget recovery row.");
                    var grid = (Grid)budgetRows[index].Content!;
                    var label = grid.Children.OfType<VerticalStackLayout>().Single().Children.OfType<Label>().First();
                    Require(label.Text.EndsWith("Not exact", StringComparison.Ordinal),
                        "A recovery link fabricated an exact budget.");
                    await ui.BeginAsyncVoid(() => ((IButtonController)grid.Children.OfType<Button>().Single()).SendClicked());
                    Require(nav.Navigation.NavigationStack.Last() is CreationSkillsReReviewPage,
                        "Not exact Skills tap failed to open the actual comparison page.");
                    await nav.Navigation.PopAsync(false);
                    await ui.DrainDispatchedAsyncVoidAsync().WaitAsync(TimeSpan.FromSeconds(30));
                }
                ui.AssertHealthy();
            }
            finally
            {
                IssuedPageLifecycle(page, "OnDisappearing");
                Application.Current = previous;
            }
        });
        Console.WriteLine("PASS actual inexact Skills budget taps → guarded read-only comparison; no false readiness or duplicate recovery link");
    }

    private sealed class SkillsReReviewReadProbe(IOwnerBoundCharacterCreationSkillsService inner)
        : IOwnerBoundCharacterCreationSkillsService, IOwnerBoundCharacterCreationSkillsReReviewService
    {
        private readonly IOwnerBoundCharacterCreationSkillsReReviewService _review = (IOwnerBoundCharacterCreationSkillsReReviewService)inner;
        private int _pause, _reads;
        public int ReadCount => Volatile.Read(ref _reads);
        public Action? AfterConfirm;
        public TaskCompletionSource ReadEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseRead { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public void PauseNextRead() => Interlocked.Exchange(ref _pause, 1);
        public CharacterCreationFoundationResult<CharacterCreationSkillsState> Load(OwnerContextStamp owner, CharacterCreationSkillsLoadRequest request) => inner.Load(owner, request);
        public CharacterCreationFoundationResult<CharacterCreationSkillsPreview> Preview(OwnerContextStamp owner, CharacterCreationSkillsPreviewRequest request) => inner.Preview(owner, request);
        public CharacterCreationFoundationResult<CharacterCreationSkillsReceipt> Confirm(OwnerContextStamp owner, CharacterCreationSkillsConfirmRequest request) => inner.Confirm(owner, request);
        public CharacterCreationFoundationResult<CharacterCreationSkillsReReviewState> LoadReReview(OwnerContextStamp owner, CharacterCreationSkillsLoadRequest request)
        {
            Interlocked.Increment(ref _reads);
            var result = _review.LoadReReview(owner, request);
            if (Interlocked.Exchange(ref _pause, 0) != 0)
            {
                ReadEntered.TrySetResult();
                ReleaseRead.Task.WaitAsync(TimeSpan.FromSeconds(20)).GetAwaiter().GetResult();
            }
            return result;
        }
        public CharacterCreationFoundationResult<CharacterCreationSkillsReReviewPreview> PreviewReReview(OwnerContextStamp owner, CharacterCreationSkillsReReviewPreviewRequest request) => _review.PreviewReReview(owner, request);
        public CharacterCreationFoundationResult<CharacterCreationSkillsReceipt> ConfirmReReview(OwnerContextStamp owner, CharacterCreationSkillsReReviewConfirmRequest request)
        {
            var result = _review.ConfirmReReview(owner, request);
            AfterConfirm?.Invoke();
            return result;
        }
    }

    private sealed class FailedCommittedSkillsRead(IOwnerBoundCharacterCreationSkillsService inner, bool uncertain = false)
        : IOwnerBoundCharacterCreationSkillsService, IOwnerBoundCharacterCreationSkillsReReviewService
    {
        private readonly IOwnerBoundCharacterCreationSkillsReReviewService _review = (IOwnerBoundCharacterCreationSkillsReReviewService)inner;
        private bool _committed;
        public int ConfirmCalls { get; private set; }
        public CharacterCreationFoundationResult<CharacterCreationSkillsState> Load(OwnerContextStamp owner, CharacterCreationSkillsLoadRequest request) =>
            _committed ? throw new IOException("Injected post-commit observation failure") : inner.Load(owner, request);
        public CharacterCreationFoundationResult<CharacterCreationSkillsPreview> Preview(OwnerContextStamp owner, CharacterCreationSkillsPreviewRequest request) => inner.Preview(owner, request);
        public CharacterCreationFoundationResult<CharacterCreationSkillsReceipt> Confirm(OwnerContextStamp owner, CharacterCreationSkillsConfirmRequest request) => inner.Confirm(owner, request);
        public CharacterCreationFoundationResult<CharacterCreationSkillsReReviewState> LoadReReview(OwnerContextStamp owner, CharacterCreationSkillsLoadRequest request) => _review.LoadReReview(owner, request);
        public CharacterCreationFoundationResult<CharacterCreationSkillsReReviewPreview> PreviewReReview(OwnerContextStamp owner, CharacterCreationSkillsReReviewPreviewRequest request) => _review.PreviewReReview(owner, request);
        public CharacterCreationFoundationResult<CharacterCreationSkillsReceipt> ConfirmReReview(OwnerContextStamp owner, CharacterCreationSkillsReReviewConfirmRequest request)
        {
            ConfirmCalls++;
            var result = _review.ConfirmReReview(owner, request);
            _committed = result.Outcome == CharacterCreationFoundationOutcomes.Success && result.Value is not null;
            if (uncertain && _committed) throw new IOException("Injected loss of save reply after commit");
            return result;
        }
    }

    private static string SeedHistoricalSkills(string target, string sourceDirectory, ICharacterSourceDataResolver resolver,
        CharacterWorkspaceId id, CharacterCreationSkillsState state, CharacterCreationSkillsPreview preview,
        CharacterCreationSkillsReceipt saved, bool obsolete, OwnerScope owner)
    {
        var workspace = new FileWorkspaceStore(sourceDirectory).Get(id).Value!;
        Require(resolver.TryCreateContext(workspace.Document.Content)!.TryResolveCreationSkillsAuthority(out var catalog)
            && catalog.TalentAccess is null, "The historical fixture requires a recognized pre-policy catalog.");
        var old = workspace.Document.AuxiliaryState.CharacterCreationSkillsDraft!;
        var rows = old.Skills.ToList();
        if (obsolete)
            foreach (string name in new[] { "Compiling", "Decompiling" })
            {
                var source = catalog.ActiveSkills.Single(row => row.Name == name);
                rows.Add(new(source.SourceSkillId, source.Kind, source.Name, source.Category, source.DefaultAttribute,
                    source.SkillGroup, 1, 1, 1, null, null, false, true, [], source.SourceAnchorIds));
            }
        var historicalRows = rows.OrderBy(row => row.Kind, StringComparer.Ordinal).ThenBy(row => row.SourceSkillId, StringComparer.Ordinal).ToArray();
        var choices = historicalRows.Select(row => new CharacterCreationSkillAllocation(row.SourceSkillId, row.Kind, row.Rating,
            row.SpecializationOptionId, row.IsNativeLanguage)).ToArray();
        // Pre-policy history has no later choice-provenance metadata. Keeping the
        // current ChoiceCommand would bind this receipt to the wrong authority
        // and command, even after recomputing the historical receipt digest.
        var historicalPreview = preview with { Binding = preview.Binding with { SkillsAuthorityDigest = catalog.AuthorityDigest },
            Skills = historicalRows, ActiveSkillPointBudget = preview.ActiveSkillPointBudget with
            { Used = preview.ActiveSkillPointBudget.Used + (obsolete ? 2 : 0), Remaining = preview.ActiveSkillPointBudget.Remaining - (obsolete ? 2 : 0) },
            ChoiceOriginsDigest = null, PreviewDigest = string.Empty };
        historicalPreview = historicalPreview with { PreviewDigest = CharacterCreationSkillsDigest.Compute(historicalPreview) };
        string command = CharacterCreationSkillsDigest.Compute(new
        {
            Schema = "chummer.character_creation_skills_command.v1", historicalPreview.Binding,
            Allocations = choices, GroupAllocations = old.GroupAllocations.OrderBy(row => row.GroupId, StringComparer.Ordinal).ToArray(),
            historicalPreview.PreviewDigest, ExplicitlyConfirmed = true
        });
        old = old with { SkillsAuthorityDigest = catalog.AuthorityDigest, Skills = historicalRows, Allocations = choices,
            ChoiceOrigins = null,
            ActivePointUsed = (int)historicalPreview.ActiveSkillPointBudget.Used,
            SourceAnchorIds = state.PrerequisiteDraft!.SourceAnchorIds.Concat(catalog.SourceAnchorIds).Distinct(StringComparer.Ordinal)
                .OrderBy(value => value, StringComparer.Ordinal).ToArray(), LastPreviewDigest = historicalPreview.PreviewDigest,
            LastCommandDigest = command, DraftDigest = string.Empty };
        old = old with { DraftDigest = CharacterCreationSkillsDraftIntegrity.ComputeDigest(old) };
        var receipt = saved with { SkillsAuthorityDigest = catalog.AuthorityDigest, DraftDigest = old.DraftDigest,
            PreviewDigest = old.LastPreviewDigest, CommandDigest = command, ActivePointsRemaining = old.ActivePointTotal - old.ActivePointUsed,
            ChoiceCommand = null, ReceiptDigest = string.Empty };
        receipt = receipt with { ReceiptDigest = CharacterCreationSkillsDigest.ComputeReceipt(receipt) };
        Require(CharacterCreationSkillsDraftIntegrity.IsValidReceiptLedger([receipt], id, workspace.ContentRevision),
            "Historical Skills fixture receipt ledger is invalid.");
        var historicalState = workspace.Document.AuxiliaryState with
            { CharacterCreationSkillsDraft = old, CharacterCreationSkillsReceipts = [receipt] };
        Require(WorkspaceAuxiliaryStateIntegrity.IsValidShape(id, workspace.ContentRevision, historicalState),
            "Historical Skills fixture auxiliary state is invalid.");
        string sourcePath = Directory.GetFiles(sourceDirectory, id.Value + ".json", SearchOption.AllDirectories).Single();
        var record = JsonNode.Parse(File.ReadAllText(sourcePath))!.AsObject();
        record["AuxiliaryState"] = JsonSerializer.SerializeToNode(historicalState);
        var targetStore = new FileWorkspaceStore(target);
        // Create only the secured partition; the controlled historical fixture
        // is installed below, not admitted through a production import shortcut.
        var empty = new WorkspaceDocument(workspace.Document.Content, workspace.Document.RulesetId, workspace.Document.Format);
        var created = owner.IsLocalSingleUser
            ? targetStore.CreateWorkspaceDocument(id, empty)
            : targetStore.CreateWorkspaceDocument(owner, id, empty);
        Require(created.Success, "Could not seed scoped history: " + created.Error);
        string ownerDirectory = (string)typeof(FileWorkspaceStore).GetMethod("GetWorkspaceDirectory",
            BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(targetStore, [owner])!;
        string path = Path.Combine(ownerDirectory, id.Value + ".json");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, record.ToJsonString());
        var coldStore = new FileWorkspaceStore(target);
        var reopened = owner.IsLocalSingleUser ? coldStore.Get(id) : coldStore.Get(owner, id);
        Require(reopened.Success, "Historical Skills fixture failed cold read: " + reopened.Error);
        return path;
    }
}
