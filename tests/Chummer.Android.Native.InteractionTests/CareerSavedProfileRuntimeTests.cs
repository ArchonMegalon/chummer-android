using System.Text.Json;
using System.Reflection;
using System.Xml.Linq;
using Chummer.Android.Native;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Owners;
using Chummer.Infrastructure.Workspaces;
using Chummer.Presentation.Overview;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Storage;

internal static partial class AfterRunAuthorityHarness
{
    // A retained synthetic, app-finalized runner exercises the same Core source
    // resolver as MauiProgram. Never seed the legacy UI settings catalog: doing
    // so would hide the exact-profile regression this route is meant to detect.
    internal static async Task RunCareerSavedProfileAsync(string contentRoot, string? fixture)
    {
        string xml;
        if (fixture is null)
        {
            xml = await RunLifeModuleCompletionScenariosAsync(contentRoot, ["save-career-reopen"]);
        }
        else
        {
            using var json = JsonDocument.Parse(await File.ReadAllTextAsync(fixture));
            xml = json.RootElement.GetProperty("Envelope").GetProperty("Payload").GetString()!;
        }
        Require(bool.TryParse(XDocument.Parse(xml).Root!.Element("created")!.Value, out var created) && created,
            "This route requires an app-finalized synthetic Career fixture.");
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            // Group quoting borrows the coordinator's same-operation lease through
            // the concrete Android accessor. Keep this saved-profile route on that
            // production boundary, including the credential writer used for owner ABA.
            var account = new Chummer.Android.Platform.AndroidAccountLinkService(null!, null!, null!, null!);
            var owners = new AndroidAccountOwnerContextAccessor(account);
            var credentials = (SemaphoreSlim)account.GetType()
                .GetField("_credentialCommitGate", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(account)!;
            void SwitchAccount(bool local)
            {
                Require(credentials.Wait(0), "Cannot change the saved-profile owner while an operation holds its lease.");
                try
                {
                    if (local) account.OwnerAuthority.PublishLocal();
                    else account.OwnerAuthority.PublishLinked("fixture", "saved-profile-grant", "family-navigation-other",
                        DateTimeOffset.UtcNow.AddHours(1));
                }
                finally { credentials.Release(); }
            }
            SwitchAccount(local: true);
            ObservedCareerQualityWorkspace? quality = null;
            await using var runtime = new NativeRewardRuntime(contentRoot,
                linkedOwners: owners,
                productionCreationOverview: true,
                careerQualityWorkspaceFactory: client => quality = new(new AndroidCareerQualityAtomicWorkspace(client)),
                careerSkillGroups: true);
            await runtime.Coordinator.InitializeAsync();
            await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
            await runtime.LoadRunnerAsync(xml);
            var store = new FileWorkspaceStore(runtime.StateDirectory);
            var before = store.Get(runtime.Id).Value!;
            var c = runtime.Coordinator;
            foreach (var (name, read, minimum) in new (string, Func<Task<int?>>, int)[]
            {
                ("attributes", async () => (await c.PrepareCareerAttributeAdvanceAsync())?.Attributes.Count, 8),
                ("active-skills", async () => (await c.PrepareCareerActiveSkillAdvanceAsync())?.Skills.Count, 1),
                ("skill-groups", async () => (await c.PrepareCareerSkillGroupAdvanceAsync())?.SkillGroups.Count, 1),
                ("specializations", async () => (await c.PrepareCareerSkillSpecializationAsync())?.Skills.Count, 2),
                ("knowledge-skills", async () => (await c.PrepareCareerKnowledgeSkillAdvanceAsync())?.Skills.Count, 0),
                ("karma", async () => await c.PrepareCareerManualKarmaEditAsync() is null ? null : 1, 1),
                ("nuyen", async () => await c.PrepareCareerManualNuyenEditAsync() is null ? null : 1, 1),
                ("calendar", async () => await c.PrepareCareerCalendarEditAsync() is null ? null : 1, 1)
            })
            {
                var count = await read();
                Require(count is not null && count >= minimum,
                    $"Career {name} did not resolve the saved Core profile: {c.State.Error}");
                RequireSameRewardDocument(before, store.Get(runtime.Id).Value!);
                Console.WriteLine($"PASS saved-profile read: {name}, {count} projected entries, no mutation");
            }
            var attributes = (await c.PrepareCareerAttributeAdvanceAsync())!;
            var body = attributes.Attributes.Single(row => row.Identity.Abbreviation == "BOD");
            Require(body.EffectiveValue == 2 && body.KarmaPoints == 0 && body.KarmaCost == 15
                && body.AvailableKarma == 7 && !body.CanAdvance,
                "Life Modules granted Body must count toward the Career price, not paid allocation.");

            var hub = await new RunnerSessionSr5CareerWizardPhoneAuthority(c).LoadAsync();
            Require(hub.IsReady, "Career hub could not admit the finalized fixture.");
            var originalSession = new Sr5CareerWizardDesktopSession();
            originalSession.Bind(hub.Snapshot!);
            var checkpoints = new Sr5CareerWizardPhoneCheckpointStore(
                new PreferencesSr5CareerWizardPhoneCheckpointBackend());
            Require(originalSession.TrySelectAction(Sr5CareerWizardActionIds.AdjustKarma)
                && checkpoints.TryWrite(originalSession), "SETUP: navigation checkpoint not saved.");
            var family = new Sr5CareerActionFamilyPage(c, originalSession, checkpoints,
                Sr5CareerWizardFamilyIds.Economy, c.State.DisplayOwnerContext);
            int reads = quality!.Reads;
            await MinimalPrepareAsync(family);
            await MinimalPrepareAsync(family);
            Require(quality.Reads == reads && quality.Writes == 0,
                "An unchanged family appearance repeated its projection or wrote a mutation.");
            Require(!MinimalVisible(family).OfType<Label>().Any(x =>
                x.AutomationId == "sr5-career-family-navigation-boundary"),
                "Technical family details must start collapsed.");

            var income = (await c.PrepareCareerManualKarmaEditAsync())!;
            await c.ApplyCareerManualKarmaEditAsync(new CareerManualKarmaEditRequest(
                income.WorkspaceId, income.ContentRevision, income.Karma,
                CharacterCareerManualKarmaAction.Gain, 30, "Synthetic Career route award",
                new DateTime(2026, 10, 14, 12, 0, 0), false, false, false));
            Require(c.State.Error is null && !c.State.IsDirty,
                "Career award did not save: " + c.State.Error);
            var award = store.Get(runtime.Id).Value!;
            await MinimalPrepareAsync(family);
            Require(quality.Reads == reads + 1 && quality.Writes == 0
                && originalSession.State.Snapshot.Binding.WorkspaceRevision == before.ContentRevision
                && checkpoints.Read().Status == Sr5CareerWizardPhoneCheckpointReadStatus.Empty,
                "Returning after an award must replace only the family projection and invalidate its old checkpoint.");
            RequireFamilyActionsReady(family);
            await MinimalPrepareAsync(family);
            Require(quality.Reads == reads + 1, "Fresh family was unnecessarily reloaded.");
            RequireSameRewardDocument(award, store.Get(runtime.Id).Value!);
            attributes = (await c.PrepareCareerAttributeAdvanceAsync())!;
            body = attributes.Attributes.Single(row => row.Identity.Abbreviation == "BOD");
            Require(body.CanAdvance && body.AvailableKarma == 37 && body.KarmaCost == 15,
                "Fresh attribute quote did not observe the saved award.");
            var request = new CareerAttributeAdvanceRequest(attributes.WorkspaceId,
                attributes.ContentRevision, body, body.LogicalRevision, body.SourceRevision,
                body.RuleDigest, true, Guid.NewGuid(), new DateTime(2026, 10, 14, 12, 1, 0));
            await RunSavedSkillReviewDiscardAsync(runtime, ui, async () =>
            {
                Require(await c.ApplyCareerAttributeAdvanceAsync(request),
                    "Actual native attribute handler failed to persist: " + c.State.Error);
            });
            var saved = new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!;
            var result = XElement.Parse(saved.Document.Content);
            var savedBody = result.Element("attributes")!.Elements("attribute")
                .Single(row => row.Element("name")!.Value == "BOD");
            Require(saved.ContentRevision == 3 && saved.SavedRevision == 3
                && result.Element("karma")!.Value == "22" && savedBody.Element("karma")!.Value == "1"
                && savedBody.Element("totalvalue")!.Value == "3"
                && result.Element("improvements")!.ToString(SaveOptions.DisableFormatting)
                    == XElement.Parse(before.Document.Content).Element("improvements")!.ToString(SaveOptions.DisableFormatting)
                && result.Element("expenses")!.Elements("expense").Count() == 2,
                "Advancement changed granted effects, paid levels, budget or expense count incorrectly.");
            bool replayRejected = false;
            try { await c.ApplyCareerAttributeAdvanceAsync(request); }
            catch (InvalidOperationException) { replayRejected = true; }
            Require(replayRejected, "Stale attribute request was accepted after its save.");
            await runtime.Presenter.LoadAsync(runtime.Id, default);
            var reopened = (await c.PrepareCareerAttributeAdvanceAsync())!;
            var reopenedBody = reopened.Attributes.Single(row => row.Identity.Abbreviation == "BOD");
            Require(reopenedBody.EffectiveValue == 3 && reopenedBody.KarmaPoints == 1
                && reopenedBody.AvailableKarma == 22
                && reopened.RecoverableReceipts.Any(row => row.ExpenseId == request.ExpenseId),
                "Saved Career profile failed to reopen its exact attribute and receipt.");
            RequireSameRewardDocument(saved, new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!);

            await MinimalPrepareAsync(family);
            RequireFamilyActionsReady(family);
            Require(quality.Reads == reads + 2 && quality.Writes == 0,
                "Returning after attribute advancement must read once without another mutation.");
            var currentSession = (Sr5CareerWizardDesktopSession)typeof(Sr5CareerActionFamilyPage)
                .GetField("_session", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(family)!;
            Require(currentSession.State.Snapshot.Binding.WorkspaceRevision == saved.ContentRevision,
                "Family did not bind the persisted advancement revision.");
            saved = await RunSavedFreeSkillsAsync(runtime, ui);
            // Equal account names after an intervening owner are not the same
            // navigation authority, even if stale overview IDs still match.
            OwnerScope originalOwner = owners.Current;
            var originalStamp = owners.Capture();
            SwitchAccount(local: false);
            Require(owners.Current != originalOwner, "The saved-profile owner did not change.");
            SwitchAccount(local: true);
            Require(owners.Current == originalOwner && owners.Capture() != originalStamp,
                "The original saved-profile owner must return with a different authority stamp.");
            await MinimalPrepareAsync(family);
            Require(quality.Reads == reads + 2 && quality.Writes == 0
                && MinimalVisible(family).OfType<Label>().Any(x => x.AutomationId == "sr5-career-family-stale")
                && !MinimalVisible(family).OfType<Button>().Any(x => x.AutomationId == "sr5-career-action-karma"),
                "Owner ABA revived a retained Career page or probed the new account.");
            RequireSameRewardDocument(saved, store.Get(runtime.Id).Value!);
            IssuedPageLifecycle(family, "OnDisappearing");
            quality.Dispose();
            ui.AssertHealthy();
            Console.WriteLine("PASS saved Life Modules Career: award 7→37, Body 2→3 for15 Karma, balance22, grants unchanged, stale replay rejected, exact receipt reopened.");
            Console.WriteLine("PASS actual Core/native-handler saved-profile route; not an Android process-restart or full Career mutation test.");
            Console.WriteLine("PASS Career family: cached unchanged entry, fresh actions after award/advancement, no mutation replay, original session unchanged, exact owner ABA rejected.");
        });
    }

    private static void RequireFamilyActionsReady(Sr5CareerActionFamilyPage page)
    {
        Require(!MinimalVisible(page).OfType<Label>().Any(x => x.AutomationId == "sr5-career-family-stale")
            && MinimalVisible(page).OfType<Button>().Any(x => x.AutomationId == "sr5-career-action-karma" && x.IsEnabled),
            "Career family remained stale instead of offering the freshly saved runner's actions.");
        MinimalRequireNoMachineValues(page);
    }

    internal static async Task RunCareerSkillDiscardAsync(string contentRoot, string? fixture)
    {
        string xml = fixture is null
            ? await RunLifeModuleCompletionScenariosAsync(contentRoot, ["save-career-reopen"])
            : await File.ReadAllTextAsync(fixture);
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            var owners = new ControlledLinkedOwner();
            await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners);
            var c = runtime.Coordinator;
            await c.InitializeAsync();
            await AccountStartupTask(c).WaitAsync(TimeSpan.FromSeconds(10));
            await runtime.LoadRunnerAsync(xml);
            var older = (await c.PrepareCareerActiveSkillAdvanceAsync())!;
            await RunSavedSkillReviewDiscardAsync(runtime, ui, SaveUnrelatedAdvancementAsync);
            var previous = (await c.PrepareCareerActiveSkillAdvanceAsync())!;
            await SaveUnrelatedAdvancementAsync();
            await RunSavedSkillRetainedRecoveryAsync(runtime, ui, previous, older);

            async Task SaveUnrelatedAdvancementAsync()
            {
                var income = (await c.PrepareCareerManualKarmaEditAsync())!;
                await c.ApplyCareerManualKarmaEditAsync(new CareerManualKarmaEditRequest(
                    income.WorkspaceId, income.ContentRevision, income.Karma, CharacterCareerManualKarmaAction.Gain,
                    1, "Unrelated award", new DateTime(2081, 6, 1, 12, 0, 0), false, false, false));
                Require(c.State.Error is null && !c.State.IsDirty, "The unrelated award did not save.");
            }
        });
    }

    internal static async Task RunCareerSkillGroupDiscardAsync(string contentRoot, string? fixture)
    {
        string xml = fixture is null
            ? await RunLifeModuleCompletionScenariosAsync(contentRoot, ["save-career-reopen"])
            : await File.ReadAllTextAsync(fixture);
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            // Group quoting borrows a synchronous lease from the enclosing coordinator
            // operation. Exercise the actual Android accessor and credential gate.
            var account = new Chummer.Android.Platform.AndroidAccountLinkService(null!, null!, null!, null!);
            var owners = new AndroidAccountOwnerContextAccessor(account);
            var credentials = (SemaphoreSlim)account.GetType()
                .GetField("_credentialCommitGate", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(account)!;
            void SwitchAccount(bool local)
            {
                Require(credentials.Wait(0), "Cannot publish a different identity while a group operation holds its lease.");
                try
                {
                    if (local) account.OwnerAuthority.PublishLocal();
                    else account.OwnerAuthority.PublishLinked("fixture", "group-grant", "skill-group-discard-other",
                        DateTimeOffset.UtcNow.AddHours(1));
                }
                finally { credentials.Release(); }
            }
            SwitchAccount(local: true);
            await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners, careerSkillGroups: true);
            var c = runtime.Coordinator;
            await c.InitializeAsync();
            await AccountStartupTask(c).WaitAsync(TimeSpan.FromSeconds(10));
            await runtime.LoadRunnerAsync(xml);
            // Establish a saved baseline and fund the synthetic review without changing group ratings.
            await AwardAsync(100);
            var documents = new FileWorkspaceStore(runtime.StateDirectory);
            var before = documents.Get(runtime.Id).Value!;
            var editor = (await c.PrepareCareerSkillGroupAdvanceAsync())!;
            var group = editor.SkillGroups.First(row => row.CanAdvance);
            var backend = new PreferencesSr5CareerSkillGroupCheckpointBackend();
            Require(backend.Read() == "", "SETUP: an unrelated group checkpoint already exists.");
            var navigation = new NavigationPage(new ContentPage());
            var choose = new Sr5CareerSkillGroupWizardPage(c, editor);
            await navigation.PushAsync(choose, false);
            var window = new Window(navigation);
            using (var alerts = new IssuedPageAlerts(choose, window))
            {
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(choose, "OnAppearing")));
                MinimalVisible(choose).OfType<Picker>().Single().SelectedIndex = editor.SkillGroups.ToList().IndexOf(group);
                var review = MinimalVisible(choose).OfType<Button>().Single(x => x.AutomationId == "sr5-career-skill-group-review");
                Require(review.IsEnabled, "SETUP: the saved skill group cannot be reviewed.");
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)review).SendClicked()));
                Require(alerts.Titles.Count == 0 && navigation.CurrentPage is Sr5CareerSkillGroupReviewPage,
                    "SETUP: the real chooser did not checkpoint the review.");
            }
            IssuedPageLifecycle(choose, "OnDisappearing");
            string reviewed = backend.Read();
            Require(reviewed.Length > 0, "SETUP: the unsubmitted review is not durable.");
            await navigation.PopAsync(false);
            Button resume;
            using (var alerts = new IssuedPageAlerts(choose, window))
            {
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(choose, "OnAppearing")));
                resume = MinimalVisible(choose).OfType<Button>().Single(x => x.AutomationId == "sr5-career-skill-group-resume");
                Require(resume.IsEnabled && backend.Read() == reviewed, "SETUP: the original reviewed group cannot resume.");

                IssuedPageLifecycle(choose, "OnDisappearing");
                await RequireIgnoredResumeAsync(alerts, before);
                await navigation.PopAsync(false);
                await RequireIgnoredResumeAsync(alerts, before);
                await navigation.PushAsync(choose, false);
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(choose, "OnAppearing")));
                // Keep the appearance active to exercise actual route visibility separately.
                await navigation.PushAsync(new ContentPage(), false);
                await RequireIgnoredResumeAsync(alerts, before);
                await navigation.PopAsync(false);

                var proxy = (Microsoft.Maui.Controls.Internals.NavigationProxy)choose.Navigation;
                var originalNavigation = proxy.Inner;
                var modal = new ContentPage();
                try
                {
                    proxy.Inner = new QualityResumeModalNavigation(navigation.Navigation.NavigationStack, modal);
                    var stack = choose.Navigation.NavigationStack.ToArray();
                    var modals = choose.Navigation.ModalStack.ToArray();
                    Require(resume.IsEnabled && ReferenceEquals(navigation.CurrentPage, choose)
                        && stack.Length > 0 && ReferenceEquals(stack[^1], choose)
                        && modals.Length == 1 && ReferenceEquals(modals[0], modal),
                        "SETUP: group Resume must have a top chooser covered by a modal.");
                    await RequireIgnoredResumeAsync(alerts, before);
                    Require(ReferenceEquals(navigation.CurrentPage, choose)
                        && choose.Navigation.NavigationStack.SequenceEqual(stack)
                        && choose.Navigation.ModalStack.SequenceEqual(modals),
                        "A modal-covered group Resume changed its chooser or modal stack.");
                }
                finally
                {
                    proxy.Inner = originalNavigation;
                }

                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)resume).SendClicked()));
                Require(alerts.Titles.Count == 0 && navigation.CurrentPage is Sr5CareerSkillGroupReviewPage
                    && navigation.Navigation.NavigationStack.Count == 3 && backend.Read() == reviewed,
                    "A current reviewed group did not resume exactly once without rewriting its checkpoint.");
                RequireSameRewardDocument(before, documents.Get(runtime.Id).Value!);
            }
            IssuedPageLifecycle(choose, "OnDisappearing");
            var reviewPage = (Sr5CareerSkillGroupReviewPage)navigation.CurrentPage;
            using (var alerts = new IssuedPageAlerts(reviewPage, window))
            {
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(reviewPage, "OnAppearing")));
                var apply = MinimalVisible(reviewPage).OfType<Button>().Single(x => x.AutomationId == "sr5-career-skill-group-apply");
                Require(apply.IsEnabled, "SETUP: the actual unsubmitted review cannot be confirmed.");
                RequireSameRewardDocument(before, documents.Get(runtime.Id).Value!);
                await AwardAsync(1);
                var savedAfterAward = documents.Get(runtime.Id).Value!;
                await MinimalPrepareAsync(reviewPage);
                Require(!apply.IsEnabled, "A displayed review survived a later saved runner revision.");
                // Force the retained callback even though the displayed button is disabled.
                await DeliverStaleClickAsync(apply);
                Require(alerts.Titles.Count == 1 && backend.Read() == reviewed,
                    "A stale apply callback changed the durable review or replayed the advancement.");
                RequireSameRewardDocument(savedAfterAward, documents.Get(runtime.Id).Value!);
            }
            IssuedPageLifecycle(reviewPage, "OnDisappearing");
            await navigation.PopAsync(false);
            using (var alerts = new IssuedPageAlerts(choose, window))
            {
                var savedAfterAward = documents.Get(runtime.Id).Value!;
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(choose, "OnAppearing")));
                await navigation.PushAsync(new ContentPage(), false);
                await RequireIgnoredResumeAsync(alerts, savedAfterAward);
                await navigation.PopAsync(false);
                IssuedPageLifecycle(choose, "OnDisappearing");
                await RequireIgnoredResumeAsync(alerts, savedAfterAward);
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(choose, "OnAppearing")));
                Require(!resume.IsEnabled, "A later saved revision revived Resume.");
                await DeliverStaleClickAsync(resume);
                Require(alerts.Titles.Count == 1 && alerts.Titles[0] == Sr5CareerFlowStrings.Text("Draft cannot resume")
                    && ReferenceEquals(navigation.CurrentPage, choose) && navigation.Navigation.NavigationStack.Count == 2
                    && backend.Read() == reviewed,
                    "The visible stale review did not refuse Resume without navigation or checkpoint changes.");
                RequireSameRewardDocument(savedAfterAward, documents.Get(runtime.Id).Value!);
            }
            IssuedPageLifecycle(choose, "OnDisappearing");
            await navigation.PopAsync(false);
            var saved = documents.Get(runtime.Id).Value!;
            var fresh = (await c.PrepareCareerSkillGroupAdvanceAsync())!;
            var freshGroup = fresh.SkillGroups.Single(row => row.Identity == group.Identity);
            Require(fresh.ContentRevision > editor.ContentRevision && freshGroup.GroupRating == group.GroupRating,
                "An unrelated award submitted the group review.");
            CheckSkillGroupDiscardGuards(editor, fresh, group);

            // The account and saved document stay identical while the user leaves
            // and returns during the confirmation. Only a new chooser may discard.
            var departed = new Sr5CareerSkillGroupWizardPage(c, fresh);
            await navigation.PushAsync(departed, false);
            using (var alerts = new IssuedPageAlerts(departed, window, confirm: args =>
            {
                Require(credentials.CurrentCount == 1, "The original chooser held a lease during confirmation.");
                ReselectCareerRunner(c);
                args.SetResult(true);
            }))
            {
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(departed, "OnAppearing")));
                var discard = RequireDiscardOnly(departed);
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)discard).SendClicked()));
                Require(alerts.Titles.Count == 2 && alerts.Titles[1] == Sr5CareerFlowStrings.Text("Checkpoint not deleted")
                    && backend.Read() == reviewed, "Reselecting the same runner discarded its unsubmitted review.");
                await MinimalPrepareAsync(departed);
                Require(!discard.IsEnabled, "An old discard button revived on the same saved revision.");
                await DeliverStaleClickAsync(discard);
                Require(alerts.Titles.Count == 3 && alerts.Titles[2] == Sr5CareerFlowStrings.Text("Cannot abandon")
                    && backend.Read() == reviewed, "A stale discard callback removed the retained review.");
                RequireSameRewardDocument(saved, documents.Get(runtime.Id).Value!);
            }
            IssuedPageLifecycle(departed, "OnDisappearing");
            await navigation.PopAsync(false);

            foreach (bool abaDuringConfirmation in new[] { false, true })
            {
                var current = new Sr5CareerSkillGroupWizardPage(c, fresh);
                await navigation.PushAsync(current, false);
                var originalOwner = owners.Current;
                using (var alerts = new IssuedPageAlerts(current, window, confirm: args =>
                {
                    Require(credentials.CurrentCount == 1, "An owner lease crossed the confirmation UI.");
                    SwitchAccount(local: false);
                    Require(owners.Current != originalOwner, "The review owner did not change.");
                    if (abaDuringConfirmation) SwitchAccount(local: true);
                    args.SetResult(true);
                }))
                {
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(current, "OnAppearing")));
                    var discard = RequireDiscardOnly(current);
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)discard).SendClicked()));
                    Require(alerts.Titles.Count == 2 && alerts.Titles[1] == Sr5CareerFlowStrings.Text("Checkpoint not deleted")
                        && backend.Read() == reviewed && credentials.CurrentCount == 1,
                        "An account transition during confirmation removed the original review.");
                    SwitchAccount(local: true);
                    Require(owners.Current == originalOwner, "The original review owner did not return.");
                    // Reload both projections under the new account generation. The old
                    // chooser must stay retired even once the runner is current again.
                    await runtime.Shell.InitializeAsync(CancellationToken.None);
                    await runtime.Presenter.LoadAsync(runtime.Id, CancellationToken.None);
                    Require(runtime.Shell.State.OwnerContext == owners.Capture()
                        && c.State.DisplayOwnerContext == owners.Capture() && c.State.Session.OwnerContext == owners.Capture(),
                        "The shell and runner did not rejoin the returning account.");
                    await MinimalPrepareAsync(current);
                    Require(!discard.IsEnabled && !MinimalVisible(current).OfType<Picker>().Any(),
                        "Owner ABA revived the retained chooser's controls.");
                    await DeliverStaleClickAsync(discard);
                    Require(alerts.Titles.Count == 3 && alerts.Titles[2] == Sr5CareerFlowStrings.Text("Cannot abandon")
                        && backend.Read() == reviewed, "Owner ABA revived a retained discard callback.");
                    RequireSameRewardDocument(saved, documents.Get(runtime.Id).Value!);
                }
                IssuedPageLifecycle(current, "OnDisappearing");
                await navigation.PopAsync(false);
            }

            fresh = (await c.PrepareCareerSkillGroupAdvanceAsync())!;
            freshGroup = fresh.SkillGroups.Single(row => row.Identity == group.Identity);
            Require(fresh.ContentRevision == saved.ContentRevision && freshGroup.GroupRating == group.GroupRating,
                "Switching accounts changed the reviewed runner.");
            foreach (bool confirm in new[] { false, true })
            {
                var current = new Sr5CareerSkillGroupWizardPage(c, fresh);
                await navigation.PushAsync(current, false);
                using (var alerts = new IssuedPageAlerts(current, window, confirm: args =>
                {
                    Require(args.Accept == Sr5CareerFlowStrings.Text("Abandon")
                        && args.Cancel == Sr5CareerFlowStrings.Text("Keep") && credentials.CurrentCount == 1,
                        "Discard must ask for Abandon/Keep without retaining an owner lease.");
                    args.SetResult(confirm);
                }))
                {
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(current, "OnAppearing")));
                    Require(alerts.Titles.Count == 0 && backend.Read() == reviewed,
                        "Reopening an unsubmitted review attempted recovery or changed its original IDs.");
                    var discard = RequireDiscardOnly(current);
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)discard).SendClicked()));
                    Require(alerts.Titles.Count == 1,
                        $"Expected one discard decision for {confirm}, received {alerts.Titles.Count}: "
                        + string.Join(" / ", alerts.Titles) + " — " + string.Join(" / ", alerts.Messages));
                    Require(ReferenceEquals(navigation.CurrentPage, current),
                        $"Discard ({confirm}) left the chooser for {navigation.CurrentPage?.GetType().Name}.");
                    if (!confirm)
                    {
                        RequireDiscardOnly(current);
                        Require(backend.Read() == reviewed, "Keep changed the durable review.");
                    }
                    else
                    {
                        Require(backend.Read() == "", "Abandon did not remove the durable review.");
                        MinimalVisible(current).OfType<Picker>().Single().SelectedIndex = fresh.SkillGroups.ToList().IndexOf(freshGroup);
                        var visible = MinimalVisible(current).ToArray();
                        Require(visible.OfType<Button>().Single(x => x.AutomationId == "sr5-career-skill-group-review").IsEnabled
                            && !visible.Any(x => x.AutomationId is "sr5-career-skill-group-abandon-reviewed"
                                or "sr5-career-skill-group-resume" or "sr5-career-skill-group-pending")
                            && visible.OfType<Label>().Single(x => x.AutomationId == "sr5-career-skill-group-cost").Text
                                == Sr5CareerFlowStrings.Format("Cost {0} Karma · available {1} · after {2}",
                                    Number(freshGroup.KarmaCost), Number(freshGroup.AvailableKarma),
                                    Number(freshGroup.AvailableKarma - freshGroup.KarmaCost)),
                            "Confirmed removal did not reveal the current saved choices and costs.");
                        await MinimalPrepareAsync(current);
                        Require(backend.Read() == "", "Reopening after discard recreated or replayed the old review.");
                    }
                    RequireSameRewardDocument(saved, documents.Get(runtime.Id).Value!);
                    Require(credentials.CurrentCount == 1, "Discard leaked an owner lease.");
                }
                IssuedPageLifecycle(current, "OnDisappearing");
                await navigation.PopAsync(false);
            }
            await RunDepartedGroupConfirmAsync(runtime, ui);
            ui.AssertHealthy();
            Console.WriteLine("PASS skill-group review: departed/covered Resume ignored, current Resume/refusal, stale display/apply, Keep/Abandon, direct account switch and ABA, unchanged runner/Karma, fresh choices after removal, no journal replay.");

            async Task DeliverRetainedResumeAsync()
            {
                int started = ui.AsyncVoidStarts;
                var element = typeof(Button).Assembly.GetType("Microsoft.Maui.Controls.Internals.IButtonElement", true)!;
                var propagate = element.GetMethod("PropagateUpClicked")!;
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => propagate.Invoke(resume, null)));
                Require(ui.AsyncVoidStarts > started, "The retained Resume callback was not exercised.");
            }

            async Task RequireIgnoredResumeAsync(IssuedPageAlerts alerts,
                Chummer.Application.Workspaces.WorkspaceStoredDocument expected)
            {
                var stack = navigation.Navigation.NavigationStack.ToArray();
                var modals = navigation.Navigation.ModalStack.ToArray();
                int alertCount = alerts.Titles.Count;
                await DeliverRetainedResumeAsync();
                Require(alerts.Titles.Count == alertCount && stack.SequenceEqual(navigation.Navigation.NavigationStack)
                    && modals.SequenceEqual(navigation.Navigation.ModalStack) && backend.Read() == reviewed
                    && credentials.CurrentCount == 1,
                    "A departed or covered Resume callback alerted, navigated, changed its checkpoint or leaked an owner lease.");
                RequireSameRewardDocument(expected, documents.Get(runtime.Id).Value!);
            }

            async Task AwardAsync(int amount)
            {
                var income = (await c.PrepareCareerManualKarmaEditAsync())!;
                await c.ApplyCareerManualKarmaEditAsync(new CareerManualKarmaEditRequest(
                    income.WorkspaceId, income.ContentRevision, income.Karma, CharacterCareerManualKarmaAction.Gain,
                    amount, "Unrelated synthetic award", new DateTime(2081, 6, 1, 12, 0, 0), false, false, false));
                Require(c.State.Error is null && !c.State.IsDirty, "The unrelated award did not save.");
            }

            async Task DeliverStaleClickAsync(Button button)
            {
                int started = ui.AsyncVoidStarts;
                ((IButtonController)button).SendClicked();
                Require(!button.IsEnabled && ui.AsyncVoidStarts == started,
                    "Ordinary disabled-button delivery must not enter the action.");
                // Invoke the registered MAUI handler without enabling the stale control.
                // This models a queued callback, not an Android disabled tap.
                var element = typeof(Button).Assembly.GetType("Microsoft.Maui.Controls.Internals.IButtonElement", true)!;
                var propagate = element.GetMethod("PropagateUpClicked")!;
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => propagate.Invoke(button, null)));
                Require(ui.AsyncVoidStarts > started, "The retained callback was not exercised.");
            }

            Button RequireDiscardOnly(Sr5CareerSkillGroupWizardPage page)
            {
                var visible = MinimalVisible(page).ToArray();
                var buttons = visible.OfType<Button>().ToArray();
                Require(ReferenceEquals(navigation.CurrentPage, page) && !visible.OfType<Picker>().Any()
                    && !visible.Any(x => x.AutomationId is "sr5-career-skill-group-rating" or "sr5-career-skill-group-cost"
                        or "sr5-career-skill-group-pending" or "sr5-career-skill-group-blocker")
                    && buttons.Length == 1 && buttons[0].AutomationId == "sr5-career-skill-group-abandon-reviewed"
                    && buttons[0].IsEnabled
                    && visible.OfType<Label>().Single(x => x.AutomationId == "sr5-career-skill-group-recovery").Text
                        == Sr5CareerFlowStrings.Text("The runner changed. Discard this review to choose a skill group again."),
                    "An obsolete unsubmitted review must show only explicit discard and accurate guidance.");
                return buttons[0];
            }
            string Number(int value) => value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        });
    }

    private static void ReselectCareerRunner(RunnerSessionCoordinator coordinator)
    {
        var state = coordinator.State;
        var selection = coordinator.CaptureAfterRunRewardBinding(Guid.Empty);
        typeof(RunnerSessionCoordinator).GetMethod("AdvanceAfterRunRewardSelection",
            BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(coordinator, null);
        Require(coordinator.CaptureAfterRunRewardBinding(Guid.Empty).ActivationGeneration > selection.ActivationGeneration
            && ReferenceEquals(state, coordinator.State), "Reselection must change only the activation in this control.");
    }

    private static void CheckSkillGroupDiscardGuards(CareerSkillGroupAdvanceEditorState editor,
        CareerSkillGroupAdvanceEditorState fresh, CharacterCareerSkillGroupAdvanceQuote group)
    {
        var local = new RewardDoneOwner(Guid.NewGuid());
        var owners = new ControlledLinkedOwner();
        owners.Set(new OwnerScope("skill-group-review-owner"));
        var original = owners.Capture();
        var stable = new Sr5CareerSkillGroupOwnerAuthority(owners, local);
        Require(Sr5CareerSkillGroupDraft.TryCreate(editor, group, stable.CurrentOwnerId, Guid.NewGuid(),
            new DateTime(2026, 12, 1, 12, 0, 0), out var draft, out var blocker), blocker);
        var review = Sr5CareerSkillGroupCheckpoint.FromDraft(draft);
        var expected = Sr5CareerSkillGroupCheckpointCas.From(review);
        var clean = new Sr5CareerRunnerBinding(true, "SR5", fresh.WorkspaceId,
            fresh.ContentRevision, fresh.ContentRevision, false, null);
        var current = clean;
        var backend = new MemoryBackend();
        var mutations = new MemoryBackend();
        var gate = new Sr5CareerMutationOwnerStore(mutations);
        bool deny = false;
        Sr5CareerSkillGroupLiveCheckpointAuthority Authority()
        {
            var stamp = owners.Capture();
            return new(new Sr5CareerSkillGroupOwnerAuthority(owners, local), fresh, () => current,
                () => owners.Capture() == stamp,
                () => !deny && owners.TryAcquire(stamp, out var lease) ? lease : null);
        }
        var authority = Authority();
        var store = new Sr5CareerSkillGroupCheckpointStore(backend, authority, gate);
        string saved = JsonSerializer.Serialize(review);
        backend.Write(saved);
        Require(authority.OwnsCurrentRunner(review) && !authority.OwnsReviewed(review)
            && !store.TryBeginApply(expected, out _, out _) && backend.Read() == saved,
            "An obsolete review must never enter Applying.");

        void Refuse(Sr5CareerSkillGroupCheckpointCas cas, Sr5CareerSkillGroupCheckpointStore journal)
        {
            string prior = backend.Read();
            Require(!journal.TryDeleteReviewed(cas, out _) && prior.Length > 0 && backend.Read() == prior
                && owners.ActiveLeases == 0, "Rejected discard changed the durable record or leaked a lease.");
        }
        foreach (var other in new[]
        {
            review with { Version = 2 }, review with { SchemaVersion = review.SchemaVersion + 1 },
            review with { Phase = Sr5CareerCheckpointPhase.Applying, Version = 2 },
            review with { Phase = Sr5CareerCheckpointPhase.Applied, Version = 3 },
            review with { Phase = (Sr5CareerCheckpointPhase)99 }, review with { IdempotencyKey = new string('0', 64) }
        })
        {
            backend.Write(JsonSerializer.Serialize(other));
            Refuse(expected, store);
            if (other.Phase != Sr5CareerCheckpointPhase.Reviewed) Refuse(Sr5CareerSkillGroupCheckpointCas.From(other), store);
        }
        backend.Write("unreadable pending outcome");
        Refuse(expected, store);
        backend.Write(saved);
        foreach (var stale in new[]
        {
            expected with { OwnerId = Guid.NewGuid() }, expected with { ActionId = Guid.NewGuid() },
            expected with { WorkspaceId = "other-runner" }, expected with { IdempotencyKey = new string('0', 64) }
        }) Refuse(stale, store);
        Refuse(expected, new(backend, new Sr5CareerSkillGroupLiveCheckpointAuthority(stable, fresh, () => current), gate));
        foreach (var wrong in new[]
        {
            clean with { WorkspaceId = new Chummer.Contracts.Workspaces.CharacterWorkspaceId("different-runner") },
            clean with { ContentRevision = editor.ContentRevision - 1, SavedRevision = editor.ContentRevision - 1 },
            clean with { SavedRevision = editor.ContentRevision }, clean with { IsDirty = true },
            clean with { GameEdition = "SR6" }, clean with { Error = "Save failed" }, clean with { Created = false }
        })
        {
            current = wrong;
            Refuse(expected, store);
        }
        current = clean;
        deny = true;
        Refuse(expected, store);
        deny = false;
        owners.AfterAcquire = () => current = clean with { IsDirty = true };
        Refuse(expected, store);
        owners.AfterAcquire = null;
        current = clean;
        mutations.Write(JsonSerializer.Serialize(new Sr5CareerMutationOwner(Sr5CareerMutationOwner.CurrentSchemaVersion,
            Sr5CareerMutationDomains.ActiveSkillAdvance, review.Draft.WorkspaceId.Value, review.Draft.OwnerId,
            Guid.NewGuid(), 2, review.Draft.ExpectedContentRevision, review.IdempotencyKey)));
        Refuse(expected, store);
        mutations.Remove();
        backend.FailRemove = true;
        Refuse(expected, store);
        backend.FailRemove = false;
        owners.Set(new OwnerScope("other-group-owner"));
        Refuse(expected, store);
        Refuse(expected, new(backend, Authority(), gate));
        owners.Set(original.Owner);
        Require(stable.CurrentOwnerId == review.Draft.OwnerId && authority.CurrentOwnerId == Guid.Empty,
            "Stable checkpoint identity must survive ABA without reviving the original display authority.");
        Refuse(expected, store);
        var reopened = new Sr5CareerSkillGroupCheckpointStore(backend, Authority(), gate);
        backend.BeforeRemove = () => Require(owners.ActiveLeases == 1, "Removal must hold the original display owner's live lease.");
        Require(reopened.TryDeleteReviewed(expected, out _) && backend.Read() == "" && owners.ActiveLeases == 0,
            "A newly opened original account could not discard the unchanged checkpoint IDs.");

        // A new accessor/session must recover the same durable account identity, not a persisted epoch.
        var restarted = new ControlledLinkedOwner();
        restarted.Set(original.Owner);
        Require(new Sr5CareerSkillGroupOwnerAuthority(restarted, local).CurrentOwnerId == review.Draft.OwnerId,
            "A restart rekeyed legitimate account checkpoints.");
        var restartedStamp = restarted.Capture();
        var restartedAuthority = new Sr5CareerSkillGroupLiveCheckpointAuthority(
            new Sr5CareerSkillGroupOwnerAuthority(restarted, local), editor,
            () => clean with { ContentRevision = editor.ContentRevision, SavedRevision = editor.ContentRevision },
            () => restarted.Capture() == restartedStamp,
            () => restarted.TryAcquire(restartedStamp, out var lease) ? lease : null);
        backend.Write(saved);
        backend.BeforeRemove = () => Require(restarted.ActiveLeases == 1, "Restart removal must acquire its own live lease.");
        var restartedStore = new Sr5CareerSkillGroupCheckpointStore(backend, restartedAuthority, gate);
        Require(restartedStore.TryRead(out var recovered, out _) && expected.Matches(recovered)
            && backend.Read() == saved && restartedAuthority.OwnsReviewed(recovered)
            && restartedStore.TryDeleteReviewed(expected, out _) && backend.Read() == "" && restarted.ActiveLeases == 0,
            "Restart could not resume/remove a legitimate original checkpoint without rekeying it.");
        restarted.Set(OwnerScope.LocalSingleUser);
        Require(new Sr5CareerSkillGroupOwnerAuthority(restarted, local).CurrentOwnerId == local.CurrentOwnerId,
            "Local checkpoints lost their original mobile owner identity.");
        Console.WriteLine("PASS skill-group discard guards: exact CAS, lease denial/recheck, mutation owner, pending/unknown bytes retained, restart identity, owner switch and ABA.");
    }

    private static void CheckSkillDiscardGuards(CareerActiveSkillAdvanceEditorState editor,
        CareerActiveSkillAdvanceEditorState fresh, CharacterCareerActiveSkillAdvanceQuote skill)
    {
        var local = new RewardDoneOwner(Guid.NewGuid());
        var owners = new ControlledLinkedOwner();
        owners.Set(new OwnerScope("skill-review-owner"));
        var original = owners.Capture();
        Require(Sr5CareerActiveSkillDraft.TryCreate(editor, skill, local.CurrentOwnerId, Guid.NewGuid(),
            new DateTime(2026, 12, 1, 12, 0, 0), out var draft, out var blocker), blocker);
        var clean = new Sr5CareerRunnerBinding(true, "SR5", fresh.WorkspaceId,
            fresh.ContentRevision, fresh.ContentRevision, false, null);
        var current = clean;
        var backend = new MemoryBackend();
        var mutations = new MemoryBackend();
        var gate = new Sr5CareerMutationOwnerStore(mutations);
        bool deny = false;
        Sr5CareerLiveReviewedCheckpointAuthority Authority()
        {
            var stamp = owners.Capture();
            return new(local, fresh, () => current, () => owners.Capture() == stamp, stamp,
                () => !deny && owners.TryAcquire(stamp, out var lease) ? lease : null);
        }
        var authority = Authority();
        var review = authority.BindStandaloneReview(Sr5CareerDraftCheckpoint.FromDraft(draft));
        var store = new Sr5CareerDraftCheckpointStore(backend, authority, gate);
        var saved = JsonSerializer.Serialize(review);
        backend.Write(saved);
        Require(authority.CanDiscardSuperseded(review) && !authority.Owns(review)
            && !store.TryBeginApply(Sr5CareerCheckpointCas.From(review), out _, out _)
            && !store.TryDeleteReviewed(Sr5CareerCheckpointCas.From(review), out _)
            && backend.Read() == saved && !saved.Contains(original.Owner.NormalizedValue, StringComparison.Ordinal),
            "Only explicit discard may handle a superseded review. No account data may appear in it.");

        void Refuse(Sr5CareerDraftCheckpoint expected, Sr5CareerDraftCheckpointStore journal)
        {
            var prior = backend.Read();
            Require(!journal.TryDiscardSuperseded(expected, out _) && prior.Length > 0
                && backend.Read() == prior && owners.ActiveLeases == 0, "Invalid discard changed the review or leaked a lease.");
        }
        foreach (var other in new[]
        {
            review with { StandaloneReviewOwner = null }, review with { Version = 3 },
            review with { Phase = Sr5CareerCheckpointPhase.Applying, Version = 2 },
            review with { Phase = Sr5CareerCheckpointPhase.Applied, Version = 3 }
        })
        {
            backend.Write(JsonSerializer.Serialize(other));
            Refuse(other, store);
            Refuse(review, store);
        }
        backend.Write(saved.Insert(1, "\"Phase\":1,"));
        Refuse(review, store);
        backend.Write(saved);
        foreach (var wrong in new[]
        {
            clean with { WorkspaceId = new Chummer.Contracts.Workspaces.CharacterWorkspaceId("different-runner") },
            clean with { ContentRevision = editor.ContentRevision, SavedRevision = editor.ContentRevision },
            clean with { SavedRevision = editor.ContentRevision }, clean with { IsDirty = true },
            clean with { GameEdition = "SR6" }, clean with { Error = "Save failed" }, clean with { Created = false }
        })
        {
            current = wrong;
            Refuse(review, store);
        }
        current = clean;
        deny = true;
        Refuse(review, store);
        deny = false;
        mutations.Write(JsonSerializer.Serialize(new Sr5CareerMutationOwner(Sr5CareerMutationOwner.CurrentSchemaVersion,
            Sr5CareerMutationDomains.ActiveSkillAdvance, review.WorkspaceId, review.OwnerId, Guid.NewGuid(), 2,
            review.ExpectedContentRevision, review.IdempotencyKey)));
        Refuse(review, store);
        mutations.Remove();
        backend.FailRemove = true;
        Refuse(review, store);
        backend.FailRemove = false;
        local.CurrentOwnerId = Guid.NewGuid();
        Refuse(review, store);
        local.CurrentOwnerId = review.OwnerId;
        owners.Set(new OwnerScope("other-skill-owner"));
        Refuse(review, new(backend, Authority(), gate));
        owners.Set(original.Owner);
        Refuse(review, store);
        var reopened = new Sr5CareerDraftCheckpointStore(backend, Authority(), gate);
        backend.BeforeRemove = () => Require(owners.ActiveLeases == 1, "The delete must hold the original owner's lease.");
        Require(reopened.TryDiscardSuperseded(review, out _) && backend.Read() == "" && owners.ActiveLeases == 0,
            "The original account could not discard after reopening.");
        Console.WriteLine("PASS skill discard guards, account switch, lease, mutation owner and durable journal checks");
    }

    private sealed class RetainedSkillRecoveryPresenter(Sr5CareerRunnerBinding binding) : ISr5CareerActiveSkillPresenter
    {
        public Sr5CareerRunnerBinding Binding => binding;
        public int Reads;
        public int Dispatches;
        public Task<CareerActiveSkillAdvanceEditorState?> LoadActiveSkillsAsync(CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Reads);
            return Task.FromResult<CareerActiveSkillAdvanceEditorState?>(null);
        }
        public Task<CareerKarmaExpenseEditorState?> LoadKarmaExpensesAsync(CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Reads);
            return Task.FromResult<CareerKarmaExpenseEditorState?>(null);
        }
        public Task<bool> ApplyAndSaveAsync(CareerActiveSkillAdvanceRequest request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Dispatches);
            return Task.FromResult(false);
        }
    }

    private static async Task RunSavedSkillRetainedRecoveryAsync(NativeRewardRuntime runtime,
        IssuedPageUiContext ui, CareerActiveSkillAdvanceEditorState previous, CareerActiveSkillAdvanceEditorState older)
    {
        var c = runtime.Coordinator;
        var workspace = new FileWorkspaceStore(runtime.StateDirectory);
        var before = workspace.Get(runtime.Id).Value!;
        var current = (await c.PrepareCareerActiveSkillAdvanceAsync())!;
        Require(previous.ContentRevision + 1 == current.ContentRevision
            && older.ContentRevision + 1 < current.ContentRevision,
            "SETUP: recovery needs both the saved successor and an older saved advancement.");
        foreach (var (source, phase) in new[]
        {
            (current, Sr5CareerCheckpointPhase.Reviewed),
            (current, Sr5CareerCheckpointPhase.Applying), (previous, Sr5CareerCheckpointPhase.Applied),
            (older, Sr5CareerCheckpointPhase.Applying), (older, Sr5CareerCheckpointPhase.Applied)
        })
        {
            bool laterSave = source.ContentRevision + 1 < current.ContentRevision;
            var owner = new RewardDoneOwner(Guid.NewGuid());
            var presenter = new RetainedSkillRecoveryPresenter(new RunnerSessionSr5CareerActiveSkillPresenter(c).Binding);
            var authority = new Sr5CareerLiveReviewedCheckpointAuthority(owner, current, () => presenter.Binding);
            Require(Sr5CareerActiveSkillDraft.TryCreate(source, source.Skills.First(row => row.CanAdvance),
                owner.CurrentOwnerId, Guid.NewGuid(), new DateTime(2026, 12, 1, 12, 0, 0), out var draft, out var blocker), blocker);
            var checkpoint = Sr5CareerDraftCheckpoint.FromDraft(draft) with
            {
                Phase = phase, Version = phase == Sr5CareerCheckpointPhase.Reviewed ? 1
                    : phase == Sr5CareerCheckpointPhase.Applying ? 2 : 3
            };
            if (phase == Sr5CareerCheckpointPhase.Reviewed)
                checkpoint = authority.BindStandaloneReview(checkpoint);
            int journalReads = 0;
            var journal = new MemoryBackend
            {
                Payload = JsonSerializer.Serialize(checkpoint),
                BeforeRead = () => Interlocked.Increment(ref journalReads)
            };
            var custody = new MemoryBackend();
            var store = new Sr5CareerDraftCheckpointStore(journal, authority, new Sr5CareerMutationOwnerStore(custody));
            if (phase == Sr5CareerCheckpointPhase.Reviewed)
            {
                var reviewRoot = new ContentPage();
                var reviewNavigation = new NavigationPage(reviewRoot);
                var reviewPage = new Sr5CareerActiveSkillReviewPage(c, draft, checkpoint,
                    new(presenter, authority), store, authority);
                await reviewNavigation.PushAsync(reviewPage, false);
                var reviewWindow = new Window(reviewNavigation);
                using var reviewAlerts = new IssuedPageAlerts(reviewPage, reviewWindow);
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(reviewPage, "OnAppearing")));
                var confirm = MinimalVisible(reviewPage).OfType<Button>().Single(x =>
                    x.AutomationId == "sr5-career-active-skill-apply");
                Require(confirm.IsEnabled, "SETUP: retained skill confirmation must start enabled.");
                string reviewed = journal.Payload;
                string mutationOwner = custody.Payload;
                var binding = presenter.Binding;
                IssuedPageLifecycle(reviewPage, "OnDisappearing");
                await reviewNavigation.PopAsync(false);
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)confirm).SendClicked()));
                Require(presenter.Dispatches == 0 && presenter.Reads == 0
                    && CareerPageField<int>(reviewPage, "_attempted") == 0
                    && journal.Payload == reviewed && custody.Payload == mutationOwner
                    && presenter.Binding == binding && authority.Owns(checkpoint)
                    && ReferenceEquals(reviewNavigation.CurrentPage, reviewRoot) && reviewAlerts.Titles.Count == 0,
                    "A departed skill confirmation consumed its attempt, dispatched or changed the checkpoint.");
                RequireSameRewardDocument(before, workspace.Get(runtime.Id).Value!);
                await reviewNavigation.PushAsync(reviewPage, false);
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(reviewPage, "OnAppearing")));
                Require(confirm.IsEnabled, "Returning to the skill review lost its unsubmitted confirmation.");
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)confirm).SendClicked()));
                Require(presenter.Dispatches == 1 && CareerPageField<int>(reviewPage, "_attempted") == 1
                    && store.TryRead(out var applying, out _) && applying.Phase == Sr5CareerCheckpointPhase.Applying,
                    "Returning to the skill review did not admit exactly one visible confirmation.");
                RequireSameRewardDocument(before, workspace.Get(runtime.Id).Value!);
                IssuedPageLifecycle(reviewPage, "OnDisappearing");
                continue;
            }
            var page = new Sr5CareerActiveSkillWizardPage(c, current, new(presenter, authority), store, authority);
            var window = new Window(new NavigationPage(page));
            using var alerts = new IssuedPageAlerts(page, window);
            // Attaching the window installs MAUI's navigation proxy. Connect the
            // controlled stack afterwards so visibility changes reach the page.
            var navigation = new SettlementEntryNavigation(page);
            ((Microsoft.Maui.Controls.Internals.NavigationProxy)page.Navigation).Inner = navigation;
            Require(checkpoint.IsStructurallyValid() && (laterSave || authority.OwnsCurrentRunner(checkpoint)),
                $"SETUP: invalid {phase} recovery checkpoint (older save: {laterSave}).");

            // A covered appearance must not consume the one automatic recovery attempt.
            navigation.Stack.Add(new ContentPage());
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
            Require(journalReads == 0 && presenter.Reads == 0, "A covered skill chooser started automatic recovery.");
            IssuedPageLifecycle(page, "OnDisappearing");
            navigation.Stack.RemoveAt(navigation.Stack.Count - 1);
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
            Require(ReferenceEquals(page.Navigation.NavigationStack.LastOrDefault(), page)
                && page.Navigation.ModalStack.Count == 0 && journalReads > 0,
                $"Visible {phase} skill page did not read its checkpoint (older save: {laterSave}).");
            Require(CareerPageField<Sr5CareerDraftCheckpoint>(page, "_checkpoint") == checkpoint,
                $"Visible {phase} recovery did not retain the checkpoint (older save: {laterSave}).");
            var resolve = MinimalVisible(page).OfType<Button>().Single(x => x.AutomationId == "sr5-career-active-skill-resolve-outcome");
            Require(resolve.IsEnabled && journalReads > 0 && (laterSave || presenter.Reads == 2),
                "Visible current skill recovery did not retain its automatic lookup and explicit recovery button.");
            int reads = journalReads;
            int lookups = presenter.Reads;
            await ClickAsync();
            Require(laterSave ? journalReads > reads : presenter.Reads == lookups + 2,
                "The current explicit skill recovery button did not start its authorized read.");

            string retained = journal.Payload;
            foreach (string change in new[] { "covered", "modal", "departed" })
            {
                if (change == "covered") navigation.Stack.Add(new ContentPage());
                if (change == "modal") navigation.Modals.Add(new ContentPage());
                if (change == "departed")
                {
                    IssuedPageLifecycle(page, "OnDisappearing");
                    navigation.Stack.Clear();
                }
                reads = journalReads;
                lookups = presenter.Reads;
                await ClickAsync();
                Require(journalReads == reads && presenter.Reads == lookups,
                    $"A retained {phase} skill recovery button started a read after {change} (older save: {laterSave}).");
                if (change == "covered") navigation.Stack.RemoveAt(navigation.Stack.Count - 1);
                if (change == "modal") navigation.Modals.Clear();
            }
            Require(journal.Payload == retained && custody.Payload.Length == 0 && presenter.Dispatches == 0
                && navigation.Pushes == 0 && alerts.Titles.Count == 0,
                "Retained skill recovery changed the checkpoint, resent a purchase or presented stale UI.");
            RequireSameRewardDocument(before, workspace.Get(runtime.Id).Value!);

            Task ClickAsync() => JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)resolve).SendClicked()));
        }
        Console.WriteLine("PASS active skill retained recovery: departed Confirm preserves its attempt and checkpoint, return admits one dispatch; visible automatic/explicit reads preserved; covered, modal and departed buttons cannot read current or older Applying/Applied locks or resend a purchase.");
    }

    private static async Task RunSavedSkillReviewDiscardAsync(NativeRewardRuntime runtime,
        IssuedPageUiContext ui, Func<Task> saveUnrelatedAdvancement)
    {
        var c = runtime.Coordinator;
        var store = new FileWorkspaceStore(runtime.StateDirectory);
        var before = store.Get(runtime.Id).Value!;
        var editor = (await c.PrepareCareerActiveSkillAdvanceAsync())!;
        var skill = editor.Skills.First(row => row.CanAdvance);
        var root = new ContentPage();
        var navigation = new NavigationPage(root);
        var choose = new Sr5CareerActiveSkillWizardPage(c, editor);
        await navigation.PushAsync(choose, false);
        var window = new Window(navigation);
        using (var alerts = new IssuedPageAlerts(choose, window))
        {
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(choose, "OnAppearing")));
            MinimalVisible(choose).OfType<Picker>().Single().SelectedIndex = editor.Skills.ToList().IndexOf(skill);
            var review = MinimalVisible(choose).OfType<Button>().Single(x => x.AutomationId == "sr5-career-active-skill-review");
            Require(review.IsEnabled, "SETUP: the optional saved skill review is unavailable.");
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)review).SendClicked()));
            Require(alerts.Titles.Count == 0 && navigation.CurrentPage is Sr5CareerActiveSkillReviewPage,
                "SETUP: the optional review was not checkpointed through the real chooser.");
        }
        IssuedPageLifecycle(choose, "OnDisappearing");
        var reviewPage = (Sr5CareerActiveSkillReviewPage)navigation.CurrentPage;
        using (var alerts = new IssuedPageAlerts(reviewPage, window))
        {
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(reviewPage, "OnAppearing")));
            Require(alerts.Titles.Count == 0 && MinimalVisible(reviewPage).OfType<Button>().Single(x =>
                x.AutomationId == "sr5-career-active-skill-apply").IsEnabled,
                "SETUP: the unsubmitted review did not offer actual confirmation.");
            RequireSameRewardDocument(before, store.Get(runtime.Id).Value!);
        }
        // Back out without confirming. An unrelated save should leave only the discard option.
        IssuedPageLifecycle(reviewPage, "OnDisappearing");
        await navigation.PopAsync(false);
        await navigation.PopAsync(false);
        await saveUnrelatedAdvancement();
        var saved = store.Get(runtime.Id).Value!;
        var fresh = (await c.PrepareCareerActiveSkillAdvanceAsync())!;
        var freshSkill = fresh.Skills.Single(row => row.Identity == skill.Identity);
        Require(fresh.ContentRevision == saved.ContentRevision && fresh.ContentRevision > editor.ContentRevision
            && freshSkill.TotalBaseRating == skill.TotalBaseRating && freshSkill.KarmaPoints == skill.KarmaPoints,
            "The unrelated save must leave the optional skill purchase unsubmitted.");

        CheckSkillDiscardGuards(editor, fresh, skill);
        var backend = new PreferencesSr5CareerCheckpointBackend();
        string reviewed = backend.Read();
        Require(!string.IsNullOrEmpty(reviewed), "SETUP: expected a durable skill review.");
        foreach (var (confirm, reselect) in new[] { (false, false), (true, true), (true, false) })
        {
            // Only a new chooser may discard the review after reselection.
            var current = new Sr5CareerActiveSkillWizardPage(c, fresh);
            await navigation.PushAsync(current, false);
            using (var alerts = new IssuedPageAlerts(current, window, confirm: args =>
            {
                Require(args.Accept == Sr5CareerFlowStrings.Text("Abandon")
                    && args.Cancel == Sr5CareerFlowStrings.Text("Keep"),
                    "Discard must ask for an explicit Abandon/Keep decision.");
                if (reselect) ReselectCareerRunner(c);
                args.SetResult(confirm);
            }))
            {
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(current, "OnAppearing")));
                Require(alerts.Titles.Count == 0, "Reopening an unsubmitted review attempted a purchase or recovery.");
                var discard = RequireDiscardOnly(current);
                RequireSameRewardDocument(saved, store.Get(runtime.Id).Value!);
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)discard).SendClicked()));
                Require(alerts.Titles.Count == 1 && ReferenceEquals(navigation.CurrentPage, current),
                    "Discard did not remain on the chooser after exactly one explicit decision.");
                if (reselect)
                {
                    Require(backend.Read() == reviewed, "The stale chooser discarded the saved active skill review.");
                    Require(!discard.IsVisible || !discard.IsEnabled, "The stale chooser still offers Abandon.");
                }
                else if (!confirm)
                    RequireDiscardOnly(current);
                else
                {
                    MinimalVisible(current).OfType<Picker>().Single().SelectedIndex = fresh.Skills.ToList().IndexOf(freshSkill);
                    var visible = MinimalVisible(current).ToArray();
                    Require(visible.OfType<Button>().Single(x => x.AutomationId == "sr5-career-active-skill-review").IsEnabled
                        && !visible.Any(x => x.AutomationId is "sr5-career-active-skill-abandon-reviewed"
                            or "sr5-career-active-skill-resume" or "sr5-career-active-skill-pending-summary")
                        && visible.OfType<Label>().Single(x => x.AutomationId == "sr5-career-active-skill-cost").Text
                            == Sr5CareerFlowStrings.Format("Cost {0} Karma · available {1} · after {2}",
                                Number(freshSkill.KarmaCost), Number(freshSkill.AvailableKarma),
                                Number(freshSkill.AvailableKarma - freshSkill.KarmaCost)),
                        "Confirmed discard did not clear the review and reveal the current saved skill choices.");
                }
                RequireSameRewardDocument(saved, store.Get(runtime.Id).Value!);
            }
            IssuedPageLifecycle(current, "OnDisappearing");
            await navigation.PopAsync(false);
        }
        Console.WriteLine("PASS optional skill review: backed out before unrelated save, stale review cannot resume/apply, only discard offered, Keep retained it, Abandon restored fresh choices without a document write.");

        string Number(int value) => value.ToString(System.Globalization.CultureInfo.InvariantCulture);

        Button RequireDiscardOnly(Sr5CareerActiveSkillWizardPage page)
        {
            var visible = MinimalVisible(page).ToArray();
            var buttons = visible.OfType<Button>().ToArray();
            Require(ReferenceEquals(navigation.CurrentPage, page) && !visible.OfType<Picker>().Any()
                && buttons.Length == 1 && buttons[0].AutomationId == "sr5-career-active-skill-abandon-reviewed"
                && buttons[0].IsEnabled,
                "A stale unsubmitted review must hide choices, resume and apply, offering only explicit discard.");
            return buttons[0];
        }
    }

    private static async Task RunCompactCareerSkillUiAsync(NativeRewardRuntime runtime,
        IssuedPageUiContext ui, CareerActiveSkillAdvanceEditorState editor,
        CharacterCareerActiveSkillAdvanceQuote skill)
    {
        // Actual saved Core quote, production phone journal and button handlers.
        // The compact view must not replace admission or persistence with a UI-only result.
        var store = new FileWorkspaceStore(runtime.StateDirectory);
        var before = store.Get(runtime.Id).Value!;
        var root = new ContentPage();
        var navigation = new NavigationPage(root);
        var choose = new Sr5CareerActiveSkillWizardPage(runtime.Coordinator, editor);
        Require(!MinimalVisible(choose).OfType<Picker>().Any()
            && !MinimalVisible(choose).Any(x => x.AutomationId == "sr5-career-active-skill-review"),
            "A new advancement was offered before checking for saved purchases.");
        await navigation.PushAsync(choose, false);
        var window = new Window(navigation);
        using (var alerts = new IssuedPageAlerts(choose, window))
        {
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(choose, "OnAppearing")));
            MinimalVisible(choose).OfType<Picker>().Single().SelectedIndex = editor.Skills.ToList().IndexOf(skill);
            var review = MinimalVisible(choose).OfType<Button>().Single(x => x.AutomationId == "sr5-career-active-skill-review");
            Require(review.IsEnabled, "The saved granted skill cannot be reviewed.");
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)review).SendClicked()));
            Require(alerts.Titles.Count == 0, "Skill choose failed: " + string.Join("; ", alerts.Messages));
        }
        Require(navigation.CurrentPage is Sr5CareerActiveSkillReviewPage, "Skill review did not advance.");
        var reviewPage = (Sr5CareerActiveSkillReviewPage)navigation.CurrentPage;
        IssuedPageLifecycle(choose, "OnDisappearing");
        await navigation.PopAsync(false);
        using (var alerts = new IssuedPageAlerts(choose, window))
        {
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(choose, "OnAppearing")));
            var resume = MinimalVisible(choose).OfType<Button>().Single(x => x.AutomationId == "sr5-career-active-skill-resume");
            var backend = new PreferencesSr5CareerCheckpointBackend();
            string reviewed = backend.Read();
            var checkpoint = CareerPageField<Sr5CareerDraftCheckpoint>(choose, "_checkpoint");
            var authority = CareerPageField<ISr5CareerReviewedCheckpointAuthority>(choose, "_reviewedAuthority");
            Require(resume.IsEnabled && reviewed.Length != 0 && authority.Owns(checkpoint)
                && checkpoint == CareerPageField<Sr5CareerDraftCheckpoint>(reviewPage, "_checkpoint"),
                "SETUP: Resume must retain the same owned Reviewed checkpoint.");
            var proxy = (Microsoft.Maui.Controls.Internals.NavigationProxy)choose.Navigation;
            var originalNavigation = proxy.Inner;
            var modal = new ContentPage();
            try
            {
                proxy.Inner = new QualityResumeModalNavigation(navigation.Navigation.NavigationStack, modal);
                var stack = choose.Navigation.NavigationStack.ToArray();
                var modals = choose.Navigation.ModalStack.ToArray();
                Require(resume.IsEnabled && ReferenceEquals(navigation.CurrentPage, choose)
                    && stack.Length > 0 && ReferenceEquals(stack[^1], choose)
                    && modals.Length == 1 && ReferenceEquals(modals[0], modal),
                    "SETUP: skill Resume must have a top chooser covered by a modal.");
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)resume).SendClicked()));
                Require(ReferenceEquals(navigation.CurrentPage, choose)
                    && choose.Navigation.NavigationStack.SequenceEqual(stack)
                    && choose.Navigation.ModalStack.SequenceEqual(modals)
                    && alerts.Titles.Count == 0 && backend.Read() == reviewed
                    && CareerPageField<Sr5CareerDraftCheckpoint>(choose, "_checkpoint") == checkpoint
                    && authority.Owns(checkpoint),
                    "A modal-covered skill Resume navigated, alerted or changed its still-owned review.");
                RequireSameRewardDocument(before, store.Get(runtime.Id).Value!);
            }
            finally
            {
                proxy.Inner = originalNavigation;
            }
            // Retain the real button callback while its chooser loses visibility.
            foreach (string change in new[] { "covered", "hidden", "departed" })
            {
                if (change == "covered") await navigation.PushAsync(new ContentPage(), false);
                if (change == "hidden") IssuedPageLifecycle(choose, "OnDisappearing");
                if (change == "departed") await navigation.PopAsync(false);
                var current = navigation.CurrentPage;
                var stack = choose.Navigation.NavigationStack.ToArray();
                var modals = choose.Navigation.ModalStack.ToArray();
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)resume).SendClicked()));
                Require(ReferenceEquals(navigation.CurrentPage, current)
                    && choose.Navigation.NavigationStack.SequenceEqual(stack)
                    && choose.Navigation.ModalStack.SequenceEqual(modals)
                    && alerts.Titles.Count == 0 && backend.Read() == reviewed
                    && CareerPageField<Sr5CareerDraftCheckpoint>(choose, "_checkpoint") == checkpoint
                    && authority.Owns(checkpoint),
                    $"A {change} skill Resume navigated, alerted or changed its still-owned review.");
                RequireSameRewardDocument(before, store.Get(runtime.Id).Value!);
                if (change == "covered") await navigation.PopAsync(false);
            }
            await navigation.PushAsync(choose, false);
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(choose, "OnAppearing")));
            Require(resume.IsEnabled, "Rejected stale callbacks stranded the current skill Resume.");
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)resume).SendClicked()));
            Require(alerts.Titles.Count == 0 && navigation.CurrentPage is Sr5CareerActiveSkillReviewPage resumed
                && backend.Read() == reviewed
                && CareerPageField<Sr5CareerDraftCheckpoint>(resumed, "_checkpoint") == checkpoint,
                "The current skill Resume did not reopen the same Reviewed checkpoint.");
            RequireSameRewardDocument(before, store.Get(runtime.Id).Value!);
            reviewPage = (Sr5CareerActiveSkillReviewPage)navigation.CurrentPage;
            IssuedPageLifecycle(choose, "OnDisappearing");
        }
        RequireCareerDetailsModes(() => new Sr5CareerActiveSkillReviewPage(runtime.Coordinator,
                CareerPageField<Sr5CareerActiveSkillDraft>(reviewPage, "_draft"),
                CareerPageField<Sr5CareerDraftCheckpoint>(reviewPage, "_checkpoint"),
                CareerPageField<Sr5CareerActiveSkillCoordinator>(reviewPage, "_authority"),
                CareerPageField<Sr5CareerDraftCheckpointStore>(reviewPage, "_store"),
                CareerPageField<ISr5CareerReviewedCheckpointAuthority>(reviewPage, "_reviewedAuthority")),
            "sr5-career-active-skill-review-details", "sr5-career-active-skill-apply",
            skill.Identity.SkillId.ToString("D"), "Computer", "5 → 6", "22 → 10", "12");
        using (var alerts = new IssuedPageAlerts(reviewPage, window))
        {
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(reviewPage, "OnAppearing")));
            RequireCompactCareerDetails(reviewPage, "sr5-career-active-skill-review-details",
                "sr5-career-active-skill-apply", skill.Identity.SkillId.ToString("D"));
            var labels = MinimalVisible(reviewPage).OfType<Label>().Select(x => x.Text).ToArray();
            Require(labels.Contains("Computer") && labels.Contains("5 → 6") && labels.Contains("22 → 10")
                && labels.Contains("12"), "Compact review lost the name, real rating, cost or remaining Karma.");
            RequireSameRewardDocument(before, store.Get(runtime.Id).Value!);
            var apply = MinimalVisible(reviewPage).OfType<Button>().Single(x => x.AutomationId == "sr5-career-active-skill-apply");
            Require(apply.IsEnabled, "Compact review disabled a valid exact advancement.");
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)apply).SendClicked()));
            Require(alerts.Titles.Count == 0, "Skill apply failed: " + string.Join("; ", alerts.Messages));
        }
        Require(navigation.CurrentPage is Sr5CareerActiveSkillReceiptPage, "Skill purchase did not reach its verified receipt.");
        var receiptPage = (Sr5CareerActiveSkillReceiptPage)navigation.CurrentPage;
        var saved = store.Get(runtime.Id).Value!;
        // A new chooser gets the next quote while the previous receipt is still pending.
        var fresh = (await runtime.Coordinator.PrepareCareerActiveSkillAdvanceAsync())!;
        Require(fresh.Skills.Single(row => row.Identity == skill.Identity).TotalBaseRating == 6,
            "The live editor did not advance beyond the original quote.");
        var reopened = new Sr5CareerActiveSkillWizardPage(runtime.Coordinator, fresh);
        // Continue belongs to the receipt recovered by the current chooser.
        // Leave the previous navigation stack before re-entering the wizard.
        IssuedPageLifecycle(receiptPage, "OnDisappearing");
        var recoveryRoot = new ContentPage();
        var recovery = new NavigationPage(recoveryRoot);
        await recovery.PushAsync(reopened, false);
        var recoveryWindow = new Window(recovery);
        using (var alerts = new IssuedPageAlerts(reopened, recoveryWindow))
        {
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(reopened, "OnAppearing")));
            var visible = MinimalVisible(reopened).ToArray();
            Require(visible.OfType<Label>().Single(x => x.AutomationId == "sr5-career-active-skill-pending-summary")
                    .Text == "Computer · 5 → 6 · 12 Karma"
                && !visible.OfType<Picker>().Any()
                && !visible.Any(x => x.AutomationId is "sr5-career-active-skill-cost"
                    or "sr5-career-active-skill-rating" or "sr5-career-active-skill-review"),
                "Recovery showed a fresh skill or price instead of the original purchase.");
            Require(alerts.Titles.Count == 0 && recovery.CurrentPage is Sr5CareerActiveSkillReceiptPage,
                "Reopening an unacknowledged purchase did not recover its receipt.");
            RequireSameRewardDocument(saved, store.Get(runtime.Id).Value!);
            IssuedPageLifecycle(reopened, "OnDisappearing");
        }
        receiptPage = (Sr5CareerActiveSkillReceiptPage)recovery.CurrentPage;
        RequireCareerDetailsModes(() => new Sr5CareerActiveSkillReceiptPage(runtime.Coordinator,
                CareerPageField<Sr5CareerActiveSkillReceipt>(receiptPage, "_receipt"),
                CareerPageField<Sr5CareerDraftCheckpoint>(receiptPage, "_checkpoint"),
                CareerPageField<Sr5CareerDraftCheckpointStore>(receiptPage, "_store"),
                CareerPageField<ISr5CareerReviewedCheckpointAuthority>(receiptPage, "_checkpointAuthority")),
            "sr5-career-active-skill-receipt-details", "sr5-career-active-skill-receipt-acknowledge",
            skill.Identity.SkillId.ToString("D"), "Computer", "5 → 6", "12", "10");
        using (var alerts = new IssuedPageAlerts(receiptPage, recoveryWindow))
        {
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(receiptPage, "OnAppearing")));
            RequireCompactCareerDetails(receiptPage, "sr5-career-active-skill-receipt-details",
                "sr5-career-active-skill-receipt-acknowledge", skill.Identity.SkillId.ToString("D"));
            var labels = MinimalVisible(receiptPage).OfType<Label>().Select(x => x.Text).ToArray();
            Require(labels.Contains("Computer") && labels.Contains("5 → 6")
                && labels.Contains("12") && labels.Contains("10"), "Compact receipt lost saved values.");
            RequireSameRewardDocument(saved, store.Get(runtime.Id).Value!);
            var next = MinimalVisible(receiptPage).OfType<Button>().Single(x =>
                x.AutomationId == "sr5-career-active-skill-receipt-acknowledge");
            Require(next.Text == "Continue", "Receipt still asks the player to acknowledge technical evidence.");
            var backend = new PreferencesSr5CareerCheckpointBackend();
            string applied = backend.Read();
            var checkpoint = CareerPageField<Sr5CareerDraftCheckpoint>(receiptPage, "_checkpoint");
            var authority = CareerPageField<ISr5CareerReviewedCheckpointAuthority>(receiptPage, "_checkpointAuthority");
            Require(applied.Length != 0 && checkpoint.Phase == Sr5CareerCheckpointPhase.Applied
                && authority.OwnsCurrentRunner(checkpoint), "SETUP: receipt must own its saved Applied checkpoint.");
            var receiptBody = (VerticalStackLayout)((ScrollView)receiptPage.Content!).Content!;
            var summary = receiptBody.Children.OfType<View>().Single(x =>
                x.AutomationId == "sr5-career-active-skill-receipt-summary");
            var details = receiptBody.Children.OfType<VerticalStackLayout>().Single(x =>
                x.AutomationId == "sr5-career-active-skill-receipt-details");
            ((IButtonController)MinimalVisible(details).OfType<Button>().Single()).SendClicked();
            string skillId = skill.Identity.SkillId.ToString("D");
            Require(summary.IsVisible && details.IsVisible && MinimalVisibleText(receiptPage).Contains(skillId),
                "SETUP: open the saved skill details before leaving.");
            IssuedPageLifecycle(receiptPage, "OnDisappearing");
            Require(!summary.IsVisible && !details.IsVisible && !next.IsEnabled
                && !MinimalVisibleText(receiptPage).Contains(skillId)
                && !MinimalVisibleText(receiptPage).Contains("Computer"),
                "Leaving the active skill receipt exposed private summary or expanded technical details.");
            await recovery.PopToRootAsync(false);
            await WithCareerAppDataAsync(runtime.StateDirectory,
                () => JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)next).SendClicked())));
            Require(backend.Read() == applied && authority.OwnsCurrentRunner(checkpoint)
                && ReferenceEquals(recovery.CurrentPage, recoveryRoot) && alerts.Titles.Count == 0,
                "A departed Continue acknowledged the receipt or presented stale UI with the same owner and runner.");
            RequireSameRewardDocument(saved, store.Get(runtime.Id).Value!);
            await recovery.PushAsync(receiptPage, false);
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(receiptPage, "OnAppearing")));
            Require(next.IsEnabled && summary.IsVisible && details.IsVisible
                && MinimalVisibleText(receiptPage).Contains("Computer"),
                "Returning to the owned receipt did not restore the saved skill and Continue.");
            // Continue checks for a linked Downtime plan before clearing the receipt.
            // Use the real store under this test runner's private directory.
            await WithCareerAppDataAsync(runtime.StateDirectory,
                () => JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)next).SendClicked())));
            Require(alerts.Titles.Count == 0 && ReferenceEquals(recovery.CurrentPage, recoveryRoot),
                "Continue failed to finish the saved advancement. " + string.Join(" / ", alerts.Messages));
            Require(backend.Read().Length == 0, "Visible Continue did not acknowledge the retained receipt after return.");
        }
        RequireSameRewardDocument(saved, store.Get(runtime.Id).Value!);
        foreach (var page in new NativePageBase[] { choose, reviewPage, receiptPage })
            IssuedPageLifecycle(page, "OnDisappearing");
        Console.WriteLine("PASS compact Career skill: real choose/review/save/Continue, visible rating/cost/balance, IDs collapsed, exact expandable details, no write on disclosure/acknowledgement.");
    }

    private static async Task WithCareerAppDataAsync(string directory, Func<Task> acknowledge)
    {
        var prior = FileSystem.Current;
        var setCurrent = typeof(FileSystem).GetMethod("SetCurrent",
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new InvalidOperationException("MAUI file system adapter unavailable.");
        try
        {
            setCurrent.Invoke(null, [new SkillTestFileSystem(directory)]);
            await acknowledge();
        }
        finally
        {
            setCurrent.Invoke(null, [prior]);
        }
    }

    private sealed class SkillTestFileSystem(string directory) : IFileSystem
    {
        public string AppDataDirectory => directory;
        public string CacheDirectory => throw new NotSupportedException();
        public Task<Stream> OpenAppPackageFileAsync(string filename) => throw new NotSupportedException();
        public Task<bool> AppPackageFileExistsAsync(string filename) => throw new NotSupportedException();
    }

    private static T CareerPageField<T>(ContentPage page, string name)
        => (T)page.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!;

    private static void RequireCareerDetailsModes(Func<ContentPage> createPage,
        string detailsId, string primaryId, string exactIdentity, params string[] expectedVisibleValues)
    {
        bool prior = NativeTheme.TechnicalDetailsEnabled;
        try
        {
            NativeTheme.TechnicalDetailsEnabled = false;
            var compact = createPage();
            Require(!IssuedElements(compact).Any(x => x.AutomationId == detailsId),
                $"Disabled diagnostics constructed {detailsId}, including hidden elements.");
            Require(MinimalVisible(compact).OfType<Button>().Single(x => x.AutomationId == primaryId).IsEnabled,
                "Disabled diagnostics removed or disabled the ordinary confirmation/Continue action.");
            MinimalRequireNoMachineValues(compact);
            var compactLabels = MinimalVisible(compact).OfType<Label>().Select(x => x.Text).ToArray();
            Require(expectedVisibleValues.All(value => compactLabels.Contains(value)),
                "Disabled diagnostics lost the expected saved skill name, rating, cost or Karma.");
            NativeTheme.TechnicalDetailsEnabled = true;
            var diagnostic = createPage();
            Require(MinimalVisible(compact).OfType<Label>().Select(x => x.Text)
                    .SequenceEqual(MinimalVisible(diagnostic).OfType<Label>().Select(x => x.Text))
                && MinimalVisible(compact).OfType<Button>().Select(x => (x.AutomationId, x.Text, x.IsEnabled))
                    .SequenceEqual(MinimalVisible(diagnostic).OfType<Button>()
                        .Where(x => x.AutomationId != detailsId + "-toggle")
                        .Select(x => (x.AutomationId, x.Text, x.IsEnabled))),
                "Diagnostic mode changed the visible review/receipt summary or ordinary controls.");
            RequireCompactCareerDetails(diagnostic, detailsId, primaryId, exactIdentity);
        }
        finally { NativeTheme.TechnicalDetailsEnabled = prior; }
    }

    private static void RequireCompactCareerDetails(ContentPage page, string detailsId, string primaryId, string exactIdentity)
    {
        MinimalRequireNoMachineValues(page);
        var body = (VerticalStackLayout)((ScrollView)page.Content!).Content!;
        var primary = body.Children.OfType<Button>().Single(x => x.AutomationId == primaryId);
        var details = body.Children.OfType<VerticalStackLayout>().Single(x => x.AutomationId == detailsId);
        Require(body.Children.IndexOf(primary) < body.Children.IndexOf(details),
            "Technical disclosure displaced the ordinary confirmation/Continue action.");
        var toggle = MinimalVisible(details).OfType<Button>().Single();
        string compactText = MinimalVisibleText(page);
        ((IButtonController)toggle).SendClicked();
        Require(MinimalVisibleText(page).Contains(exactIdentity, StringComparison.Ordinal),
            "Expanded details no longer contain the exact underlying identity.");
        ((IButtonController)toggle).SendClicked();
        Require(MinimalVisibleText(page) == compactText, "Collapsing details changed the player-facing result.");
        MinimalRequireNoMachineValues(page);
    }

    private static async Task RunDepartedGroupConfirmAsync(NativeRewardRuntime runtime, IssuedPageUiContext ui)
    {
        var c = runtime.Coordinator;
        var documents = new FileWorkspaceStore(runtime.StateDirectory);
        var before = documents.Get(runtime.Id).Value!;
        var editor = (await c.PrepareCareerSkillGroupAdvanceAsync())!;
        var chooser = new Sr5CareerSkillGroupWizardPage(c, editor);
        var checkpointAuthority = CareerPageField<ISr5CareerSkillGroupCheckpointAuthority>(chooser, "_checkpointAuthority");
        var backend = new MemoryBackend();
        var mutations = new MemoryBackend();
        var store = new Sr5CareerSkillGroupCheckpointStore(backend, checkpointAuthority,
            new Sr5CareerMutationOwnerStore(mutations));
        Require(Sr5CareerSkillGroupDraft.TryCreate(editor, editor.SkillGroups.First(row => row.CanAdvance),
            checkpointAuthority.CurrentOwnerId, Guid.NewGuid(), new DateTime(2081, 6, 1, 12, 0, 0),
            out var draft, out var blocker), blocker);
        Require(store.TryCreate(Sr5CareerSkillGroupCheckpoint.FromDraft(draft), out var checkpoint, out blocker), blocker);
        string reviewed = backend.Read(), ledger = mutations.Read();
        var presenter = new DelayedGroupAdvancePresenter(new RunnerSessionSr5CareerSkillGroupPresenter(c));
        var authority = new Sr5CareerSkillGroupCoordinator(presenter, checkpointAuthority);
        var page = new Sr5CareerSkillGroupReviewPage(c, draft, checkpoint, authority, store, checkpointAuthority);
        var root = new ContentPage();
        var navigation = new NavigationPage(root);
        await navigation.PushAsync(page, false);
        var window = new Window(navigation);
        using var alerts = new IssuedPageAlerts(page, window);
        Task? pending = null;
        try
        {
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
            var apply = MinimalVisible(page).OfType<Button>().Single(x => x.AutomationId == "sr5-career-skill-group-apply");
            Require(apply.IsEnabled, "SETUP: group Confirm is not enabled.");
            IssuedPageLifecycle(page, "OnDisappearing");
            for (int departure = 0; departure < 2; departure++)
            {
                if (departure == 1) await navigation.PopAsync(false);
                int started = ui.AsyncVoidStarts;
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)apply).SendClicked()));
                Require(ui.AsyncVoidStarts > started && CareerPageField<int>(page, "_attempted") == 0
                    && apply.IsEnabled && backend.Read() == reviewed && mutations.Read() == ledger
                    && presenter.Advances == 0 && presenter.Lookups == 0 && alerts.Titles.Count == 0
                    && ReferenceEquals(navigation.CurrentPage, departure == 0 ? page : root),
                    "A hidden or popped Confirm consumed its attempt, dispatched work, or changed checkpoint/ledger/UI.");
                RequireSameRewardDocument(before, documents.Get(runtime.Id).Value!);
            }
            await navigation.PushAsync(page, false);
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
            Require(apply.IsEnabled, "Rejected departed callbacks stranded the current Confirm.");
            presenter.AdmitAdvance = true;
            pending = ui.BeginAsyncVoid(() => ((IButtonController)apply).SendClicked());
            await presenter.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            IssuedPageLifecycle(page, "OnDisappearing");
            await navigation.PopAsync(false);
            presenter.Release.TrySetResult();
            await JoinIssuedPageAsync(pending);
            Require(presenter.Advances == 1 && presenter.Lookups == 0
                && store.TryRead(out var applied, out _) && applied.Phase == Sr5CareerCheckpointPhase.Applied
                && applied.MatchesActionDraft(draft) && applied.Receipt is not null
                && documents.Get(runtime.Id).Value!.ContentRevision == before.ContentRevision + 1
                && ReferenceEquals(navigation.CurrentPage, root) && alerts.Titles.Count == 0,
                "A visible Confirm did not finish its original durable advancement after departure, or presented stale UI.");
        }
        finally
        {
            presenter.Release.TrySetResult();
            if (pending is not null) await JoinIssuedPageAsync(pending);
            IssuedPageLifecycle(page, "OnDisappearing");
        }
        Console.WriteLine("PASS group Confirm: hidden/popped callbacks leave attempt, checkpoint, ledger and runner untouched; visible admission survives departure exactly once.");
    }

    private sealed class DelayedGroupAdvancePresenter(ISr5CareerSkillGroupPresenter inner) : ISr5CareerSkillGroupPresenter
    {
        internal readonly TaskCompletionSource Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal int Advances, Lookups;
        internal bool AdmitAdvance;
        public Sr5CareerRunnerBinding Binding => inner.Binding;
        public Task<CareerSkillGroupAdvanceEditorState?> LoadSkillGroupsAsync(CancellationToken token)
            => inner.LoadSkillGroupsAsync(token);
        public async Task<CharacterCareerSkillGroupAdvanceResult?> AdvanceAsync(CharacterCareerSkillGroupAdvanceCommand command,
            CancellationToken token)
        {
            Advances++;
            Require(AdmitAdvance, "A departed Confirm dispatched advancement.");
            Entered.TrySetResult();
            await Release.Task.WaitAsync(token);
            return await inner.AdvanceAsync(command, token);
        }
        public Task<CharacterCareerSkillGroupAdvanceResult?> LookupAsync(CharacterCareerSkillGroupAdvanceCommand command,
            CancellationToken token)
        {
            Lookups++;
            return inner.LookupAsync(command, token);
        }
    }

    private static async Task RunSavedGroupRecoveryReturnAsync(NativeRewardRuntime runtime,
        IssuedPageUiContext ui, Sr5CareerSkillGroupCheckpoint checkpoint,
        ISr5CareerSkillGroupCheckpointAuthority checkpointAuthority)
    {
        string Number(int value) => value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var documents = new FileWorkspaceStore(runtime.StateDirectory);
        var saved = documents.Get(runtime.Id).Value!;
        var editor = (await runtime.Coordinator.PrepareCareerSkillGroupAdvanceAsync())!;
        var backend = new MemoryBackend();
        string appliedBytes = JsonSerializer.Serialize(checkpoint);
        backend.Write(appliedBytes);
        var mutations = new MemoryBackend();
        var store = new Sr5CareerSkillGroupCheckpointStore(backend, checkpointAuthority,
            new Sr5CareerMutationOwnerStore(mutations));
        var presenter = new DelayedSavedGroupLookupPresenter(
            new RunnerSessionSr5CareerSkillGroupPresenter(runtime.Coordinator), checkpoint.Draft.ToCommand());
        var authority = new Sr5CareerSkillGroupCoordinator(presenter, checkpointAuthority);
        var page = new Sr5CareerSkillGroupWizardPage(runtime.Coordinator, editor, authority, store, checkpointAuthority);
        var navigation = new NavigationPage(new ContentPage());
        await navigation.PushAsync(page, false);
        var window = new Window(navigation);
        using var alerts = new IssuedPageAlerts(page, window);
        Task? pending = null;
        try
        {
            pending = ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
            await presenter.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            var check = MinimalVisible(page).OfType<Button>().Single(
                x => x.AutomationId == "sr5-career-skill-group-resolve-outcome");
            Require(!check.IsEnabled && presenter.Lookups == 1,
                "SETUP: the original saved group lookup did not remain outstanding.");
            var returned = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            void OnVisibilityChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
            {
                if (args.PropertyName == nameof(Button.IsVisible) && check.IsVisible) returned.TrySetResult();
            }
            check.PropertyChanged += OnVisibilityChanged;
            try
            {
                IssuedPageLifecycle(page, "OnDisappearing");
                pending = ui.AttachAsyncVoid(pending, () => IssuedPageLifecycle(page, "OnAppearing"));
                await returned.Task.WaitAsync(TimeSpan.FromSeconds(10));
                Require(!check.IsEnabled && presenter.Lookups == 1 && backend.Read() == appliedBytes,
                    "Returning during a group lookup repeated recovery or released the original lock.");
            }
            finally { check.PropertyChanged -= OnVisibilityChanged; }
            presenter.Release.TrySetResult();
            await JoinIssuedPageAsync(pending);
            pending = null;
            Require(ReferenceEquals(navigation.CurrentPage, page) && check.IsEnabled
                && check.Text == Sr5CareerFlowStrings.Text("Check whether the group advanced")
                && presenter.Lookups == 1 && backend.Read() == appliedBytes
                && !MinimalVisible(page).OfType<Picker>().Any()
                && MinimalVisible(page).OfType<Label>().Single(x => x.AutomationId == "sr5-career-skill-group-pending")
                    .Text == Sr5CareerFlowStrings.Format("{0} · {1} → {2} · {3} Karma", checkpoint.Draft.Quote.Name,
                        Number(checkpoint.Draft.Quote.GroupRating), Number(checkpoint.Draft.Quote.TargetGroupRating),
                        Number(checkpoint.Draft.Quote.KarmaCost)),
                "The departed lookup opened a receipt or stranded retry after returning to the same group page.");

            // A retained enabled control can deliver a queued click after departure.
            IssuedPageLifecycle(page, "OnDisappearing");
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)check).SendClicked()));
            Require(presenter.Lookups == 1 && ReferenceEquals(navigation.CurrentPage, page),
                "A departed group page dispatched an obsolete checkpoint lookup.");
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
            Require(check.IsEnabled && presenter.Lookups == 1, "Returning automatically replayed the saved group lookup.");
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)check).SendClicked()));
            Require(navigation.CurrentPage is Sr5CareerSkillGroupReceiptPage receipt
                && CareerPageField<CharacterCareerSkillGroupAdvanceReceipt>(receipt, "_receipt") == checkpoint.Receipt
                && presenter.Lookups == 2 && presenter.Advances == 0 && alerts.Titles.Count == 0
                && backend.Read() == appliedBytes,
                "Explicit group retry failed to recover the original receipt without resending advancement.");
            RequireSameRewardDocument(saved, documents.Get(runtime.Id).Value!);

            var receiptPage = (Sr5CareerSkillGroupReceiptPage)navigation.CurrentPage;
            using var receiptAlerts = new IssuedPageAlerts(receiptPage, window);
            IssuedPageLifecycle(page, "OnDisappearing");
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(receiptPage, "OnAppearing")));
            var acknowledge = MinimalVisible(receiptPage).OfType<Button>().Single(
                x => x.AutomationId == "sr5-career-skill-group-receipt-acknowledge");
            Require(acknowledge.IsEnabled, "SETUP: recovered group receipt cannot be acknowledged.");
            string ledger = mutations.Read();
            IssuedPageLifecycle(receiptPage, "OnDisappearing");
            for (int departure = 0; departure < 2; departure++)
            {
                if (departure == 1) await navigation.PopAsync(false);
                int started = ui.AsyncVoidStarts;
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)acknowledge).SendClicked()));
                Require(ui.AsyncVoidStarts > started && backend.Read() == appliedBytes && mutations.Read() == ledger
                    && presenter.Advances == 0 && presenter.Lookups == 2 && receiptAlerts.Titles.Count == 0
                    && alerts.Titles.Count == 0
                    && ReferenceEquals(navigation.CurrentPage, departure == 0 ? receiptPage : page),
                    "A hidden or popped Continue changed the receipt/ledger, dispatched work or navigated.");
                RequireSameRewardDocument(saved, documents.Get(runtime.Id).Value!);
            }
            await navigation.PushAsync(receiptPage, false);
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(receiptPage, "OnAppearing")));
            Require(acknowledge.IsEnabled, "Rejected departed callbacks stranded the current Continue.");
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)acknowledge).SendClicked()));
            Require(backend.Read() == "" && mutations.Read() == ledger && navigation.Navigation.NavigationStack.Count == 1
                && presenter.Advances == 0 && presenter.Lookups == 2 && receiptAlerts.Titles.Count == 0,
                "The current Continue did not acknowledge the exact receipt without replaying advancement.");
            RequireSameRewardDocument(saved, documents.Get(runtime.Id).Value!);
            IssuedPageLifecycle(receiptPage, "OnDisappearing");
        }
        finally
        {
            presenter.Release.TrySetResult();
            if (pending is not null) await JoinIssuedPageAsync(pending);
            IssuedPageLifecycle(page, "OnDisappearing");
            if (navigation.CurrentPage is Sr5CareerSkillGroupReceiptPage receipt)
                IssuedPageLifecycle(receipt, "OnDisappearing");
        }
        Console.WriteLine("PASS saved group recovery: delayed result ignored after leave/return, retry restored, departed clicks denied, exact receipt recovered and acknowledged without advancement replay.");
    }

    private sealed class DelayedSavedGroupLookupPresenter(ISr5CareerSkillGroupPresenter inner,
        CharacterCareerSkillGroupAdvanceCommand original) : ISr5CareerSkillGroupPresenter
    {
        internal readonly TaskCompletionSource Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal int Lookups, Advances;
        public Sr5CareerRunnerBinding Binding => inner.Binding;
        public Task<CareerSkillGroupAdvanceEditorState?> LoadSkillGroupsAsync(CancellationToken token)
            => inner.LoadSkillGroupsAsync(token);
        public Task<CharacterCareerSkillGroupAdvanceResult?> AdvanceAsync(CharacterCareerSkillGroupAdvanceCommand command,
            CancellationToken token)
        {
            Advances++;
            throw new InvalidOperationException("Saved group recovery must never submit advancement.");
        }
        public async Task<CharacterCareerSkillGroupAdvanceResult?> LookupAsync(CharacterCareerSkillGroupAdvanceCommand command,
            CancellationToken token)
        {
            Require(command == original, "Group recovery replaced the original saved command with a fresh quote.");
            int lookup = ++Lookups;
            var result = await inner.LookupAsync(command, token);
            if (lookup == 1)
            {
                Entered.TrySetResult();
                await Release.Task.WaitAsync(token);
            }
            return result;
        }
    }

    private static async Task<Chummer.Application.Workspaces.WorkspaceStoredDocument> RunSavedFreeSkillsAsync(
        NativeRewardRuntime runtime, IssuedPageUiContext ui)
    {
        var c = runtime.Coordinator;
        var store = new FileWorkspaceStore(runtime.StateDirectory);
        var before = XElement.Parse(store.Get(runtime.Id).Value!.Document.Content);
        var active = (await c.PrepareCareerActiveSkillAdvanceAsync())!;
        var computer = active.Skills.Single(row => row.Name == "Computer");
        Require(computer.TotalBaseRating == 5 && computer.KarmaPoints == 0 && computer.KarmaCost == 12
            && computer.CanAdvance && computer.AvailableKarma == 22,
            "Computer must price its two module levels plus three Electronics levels exactly.");
        var skillRequest = new CareerActiveSkillAdvanceRequest(active.WorkspaceId, active.ContentRevision,
            computer, computer.RuleDigest, true, Guid.NewGuid(), new DateTime(2026, 10, 14, 12, 2, 0));
        await RunCompactCareerSkillUiAsync(runtime, ui, active, computer);
        var skillSaved = store.Get(runtime.Id).Value!;
        var skillXml = XElement.Parse(skillSaved.Document.Content);
        Require(skillSaved.ContentRevision == 4 && skillSaved.SavedRevision == 4
            && skillXml.Element("karma")!.Value == "10"
            && XNode.DeepEquals(before.Element("improvements"), skillXml.Element("improvements")),
            "Skill purchase must change paid allocation and budget, never module grants.");
        bool replayRejected = false;
        try { await c.ApplyCareerActiveSkillAdvanceAsync(skillRequest); }
        catch (InvalidOperationException) { replayRejected = true; }
        Require(replayRejected, "A stale skill request was applied twice.");

        var groups = (await c.PrepareCareerSkillGroupAdvanceAsync())!;
        var closeCombat = groups.SkillGroups.Single(row => row.Name == "Close Combat");
        Require(closeCombat.CanAdvance && closeCombat.GroupRating == 1 && closeCombat.CostRating == 1
            && closeCombat.KarmaPoints == 0 && closeCombat.KarmaCost == 10 && closeCombat.AvailableKarma == 10,
            "Close Combat's free level must remain separate from the first paid group point.");
        Require(CharacterCareerSkillGroupAdvanceServiceIntegrity.TryComputeBindingDigest(
            groups.WorkspaceId, groups.ContentRevision, closeCombat, out string binding),
            "UI group quote did not bind to the exact atomic Core transaction.");
        var groupExpenseId = Guid.NewGuid();
        var groupExpenseDate = new DateTime(2026, 10, 14, 12, 3, 0);
        // The confirmation control requires a durable, owner-matched review.
        // Discard only this test review before exercising the direct Core command.
        var groupPage = new Sr5CareerSkillGroupWizardPage(c, groups);
        var groupAuthority = CareerPageField<Sr5CareerSkillGroupCoordinator>(groupPage, "_authority");
        var groupStore = CareerPageField<Sr5CareerSkillGroupCheckpointStore>(groupPage, "_store");
        var groupCheckpointAuthority = CareerPageField<ISr5CareerSkillGroupCheckpointAuthority>(groupPage, "_checkpointAuthority");
        Require(Sr5CareerSkillGroupDraft.TryCreate(groups, closeCombat, groupCheckpointAuthority.CurrentOwnerId,
            groupExpenseId, groupExpenseDate, out var groupDraft, out var groupBlocker), groupBlocker);
        Require(groupStore.TryCreate(Sr5CareerSkillGroupCheckpoint.FromDraft(groupDraft),
            out var groupReview, out var createFailure), createFailure);
        try
        {
            RequireCareerDetailsModes(() => new Sr5CareerSkillGroupReviewPage(c, groupDraft, groupReview,
                    groupAuthority, groupStore, groupCheckpointAuthority),
                "sr5-career-skill-group-review-details", "sr5-career-skill-group-apply",
                groupDraft.Plan.TransactionId.ToString("D"), "Close Combat", "1 → 2", "10 → 0", "10");
        }
        finally
        {
            Require(groupStore.TryDeleteReviewed(Sr5CareerSkillGroupCheckpointCas.From(groupReview),
                out var discardFailure), discardFailure);
        }
        var command = new CharacterCareerSkillGroupAdvanceCommand(
            CharacterCareerSkillGroupAdvanceServiceSchemas.CommandV1, groups.WorkspaceId,
            groups.ContentRevision, closeCombat.Identity, closeCombat.LogicalRevision,
            closeCombat.SourceRevision, closeCombat.RuleDigest, binding, groupExpenseId,
            groupExpenseDate, true);
        var result = await c.AdvanceCareerSkillGroupAsync(command);
        Require(result?.Outcome == CharacterCareerSkillGroupAdvanceServiceOutcome.Applied,
            "Actual atomic skill-group handler did not apply the reviewed UI quote: "
                + result?.Outcome + " " + string.Join(",", result?.Blockers ?? []));
        var groupReceipt = Sr5CareerSkillGroupCheckpoint.FromDraft(groupDraft, Sr5CareerCheckpointPhase.Applied)
            with { Receipt = result!.Receipt };
        RequireCareerDetailsModes(() => new Sr5CareerSkillGroupReceiptPage(c, result!.Receipt!, groupReceipt,
                groupAuthority, groupStore, groupCheckpointAuthority),
            "sr5-career-skill-group-receipt-details", "sr5-career-skill-group-receipt-acknowledge",
            groupDraft.Plan.TransactionId.ToString("D"), "Close Combat", "1 → 2", "10 → 0", "-10");
        var saved = store.Get(runtime.Id).Value!;
        var savedXml = XElement.Parse(saved.Document.Content);
        Require(saved.ContentRevision == 5 && saved.SavedRevision == 5
            && savedXml.Element("karma")!.Value == "0"
            && XNode.DeepEquals(before.Element("improvements"), savedXml.Element("improvements"))
            && XNode.DeepEquals(skillXml.Element("newskills")!.Element("skills"), savedXml.Element("newskills")!.Element("skills")),
            "Atomic group save must retain grants and individual allocations with the exact budget.");
        await RunSavedGroupRecoveryReturnAsync(runtime, ui, groupReceipt, groupCheckpointAuthority);
        // A receipt can outlive a runner selection without any change to the owner
        // or saved bytes. Reuse the real receipt with an isolated checkpoint.
        var receiptBackend = new MemoryBackend();
        string appliedBytes = JsonSerializer.Serialize(groupReceipt);
        receiptBackend.Write(appliedBytes);
        var mutationGate = new Sr5CareerMutationOwnerStore(new MemoryBackend());
        var appliedStore = new Sr5CareerSkillGroupCheckpointStore(receiptBackend, groupCheckpointAuthority, mutationGate);
        var issuedReceipt = new Sr5CareerSkillGroupReceiptPage(c, result!.Receipt!, groupReceipt,
            groupAuthority, appliedStore, groupCheckpointAuthority);
        var acknowledge = MinimalVisible(issuedReceipt).OfType<Button>().Single(
            x => x.AutomationId == "sr5-career-skill-group-receipt-acknowledge");
        var groupBody = (VerticalStackLayout)((ScrollView)issuedReceipt.Content!).Content!;
        var groupSummary = groupBody.Children.OfType<View>().Single(x =>
            x.AutomationId == "sr5-career-skill-group-receipt-summary");
        Require(groupSummary.IsVisible && MinimalVisibleText(issuedReceipt).Contains("Close Combat"),
            "SETUP: the issuing runner must see the skill group.");
        var appliedCas = Sr5CareerSkillGroupCheckpointCas.From(groupReceipt);
        Require(acknowledge.IsEnabled && appliedStore.TryRead(out var pendingGroup, out _) && appliedCas.Matches(pendingGroup),
            "The saved group receipt must start as a current, readable Applied checkpoint.");
        ReselectCareerRunner(c);
        typeof(Sr5CareerSkillGroupReceiptPage).GetMethod("Refresh",
            BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(issuedReceipt, null);
        Require(!groupSummary.IsVisible && !MinimalVisibleText(issuedReceipt).Contains("Close Combat")
            && !MinimalVisibleText(issuedReceipt).Contains("1 → 2")
            && !groupBody.Children.OfType<View>().Any(x =>
                x.AutomationId == "sr5-career-skill-group-receipt-details" && x.IsVisible),
            "Selecting the same runner again exposed a previous activation's group receipt.");
        Require(!acknowledge.IsEnabled && !appliedStore.TryDeleteApplied(appliedCas, result.Receipt!, out _)
            && receiptBackend.Read() == appliedBytes, "A stale group receipt acknowledged a later activation.");
        var replay = await c.AdvanceCareerSkillGroupAsync(command);
        Require(replay?.Outcome == CharacterCareerSkillGroupAdvanceServiceOutcome.Replayed
            && replay.Receipt == result!.Receipt, "Group recovery must return its exact original receipt.");
        await runtime.Presenter.LoadAsync(runtime.Id, default);
        var finalSkill = (await c.PrepareCareerActiveSkillAdvanceAsync())!.Skills.Single(row => row.Name == "Computer");
        var reopenedGroups = (await c.PrepareCareerSkillGroupAdvanceAsync())!;
        var finalGroup = reopenedGroups.SkillGroups.Single(row => row.Name == "Close Combat");
        var reopenedPage = new Sr5CareerSkillGroupWizardPage(c, reopenedGroups);
        var reopenedOwner = CareerPageField<ISr5CareerSkillGroupCheckpointAuthority>(reopenedPage, "_checkpointAuthority");
        var reopenedStore = new Sr5CareerSkillGroupCheckpointStore(receiptBackend, reopenedOwner, mutationGate);
        Require(reopenedStore.TryDeleteApplied(appliedCas, result.Receipt!, out _) && receiptBackend.Read() == "",
            "A fresh group wizard could not acknowledge the original receipt.");
        Require(finalSkill.TotalBaseRating == 6 && finalSkill.KarmaPoints == 1
            && finalGroup.GroupRating == 2 && finalGroup.KarmaPoints == 1
            && finalSkill.AvailableKarma == 0 && finalGroup.AvailableKarma == 0,
            "Saved free/paid skill/group ratings did not reopen exactly.");
        RequireSameRewardDocument(saved, store.Get(runtime.Id).Value!);
        Console.WriteLine("PASS saved Life Modules: Computer5→6 for12, Close Combat1→2 for10, balance0, grants retained, atomic receipt recovered, saved state reopened.");

        var award = (await c.PrepareCareerManualKarmaEditAsync())!;
        await c.ApplyCareerManualKarmaEditAsync(new CareerManualKarmaEditRequest(
            award.WorkspaceId, award.ContentRevision, award.Karma, CharacterCareerManualKarmaAction.Gain,
            7, "Synthetic specialization award", new DateTime(2026, 10, 14, 12, 4, 0), false, false, false));
        Require(c.State.Error is null && !c.State.IsDirty, "Specialization award did not persist.");
        var specs = (await c.PrepareCareerSkillSpecializationAsync())!;
        var target = specs.Skills.Single(row => row.SkillName == "Computer");
        var option = target.AvailableOptions.First(row => row.Kind == CharacterCareerSkillSpecializationOptionKind.SourceCatalog);
        var selection = new CharacterCareerSkillSpecializationSelection(option.Name, option.Kind, option.OptionIdentity);
        var quote = (await c.PrepareCareerSkillSpecializationQuoteAsync(new(specs.WorkspaceId,
            specs.ContentRevision, target.Identity, selection)))!;
        Require(quote.CanAdd && quote.TotalBaseRating == 6 && quote.KarmaCost == 7 && quote.AvailableKarma == 7,
            "Saved module-granted Computer specialization must price the exact current rating and source option.");
        var specRequest = new CareerSkillSpecializationRequest(specs.WorkspaceId, specs.ContentRevision,
            quote, quote.CharacterRevision, quote.SourceRevision, quote.RuleDigest, quote.LogicalRevision,
            true, Guid.NewGuid(), Guid.NewGuid(), new DateTime(2026, 10, 14, 12, 5, 0));
        Require(await c.ApplyCareerSkillSpecializationAsync(specRequest) is not null,
            "Actual native specialization handler did not persist the exact free-rating purchase.");
        var specialized = store.Get(runtime.Id).Value!;
        var specializedXml = XElement.Parse(specialized.Document.Content);
        Require(specialized.ContentRevision == 7 && specialized.SavedRevision == 7
            && specializedXml.Element("karma")!.Value == "0"
            && XNode.DeepEquals(before.Element("improvements"), specializedXml.Element("improvements"))
            && XNode.DeepEquals(savedXml.Element("newskills")!.Element("groups"),
                specializedXml.Element("newskills")!.Element("groups")),
            "Specialization must retain free grants, paid group allocation and exact budget.");
        replayRejected = false;
        try { await c.ApplyCareerSkillSpecializationAsync(specRequest); }
        catch (InvalidOperationException) { replayRejected = true; }
        Require(replayRejected, "A stale specialization request was applied twice.");
        await runtime.Presenter.LoadAsync(runtime.Id, default);
        var reopenedSpec = (await c.PrepareCareerSkillSpecializationAsync())!.Skills.Single(row => row.Identity == target.Identity);
        var reopenedActive = (await c.PrepareCareerActiveSkillAdvanceAsync())!.Skills.Single(row => row.Name == "Computer");
        Require(reopenedSpec.TotalBaseRating == 6 && reopenedSpec.ExistingSpecializationCount == target.ExistingSpecializationCount + 1
            && reopenedActive.KarmaPoints == 1 && reopenedActive.AvailableKarma == 0,
            "Specialization did not reopen with the identical skill allocation and one added specialization.");
        RequireSameRewardDocument(specialized, store.Get(runtime.Id).Value!);
        Console.WriteLine("PASS saved Life Modules Computer specialization: exact source option, cost7, balance0, unchanged grants/paid levels, stale replay rejected, cold store reopen.");
        return specialized;
    }
}
