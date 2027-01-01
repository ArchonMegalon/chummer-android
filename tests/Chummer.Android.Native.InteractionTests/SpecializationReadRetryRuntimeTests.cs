using Chummer.Infrastructure.Workspaces;
using Chummer.Android.Native;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Owners;
using Chummer.Contracts.Workspaces;
using Chummer.Presentation.Overview;
using Chummer.Application.Workspaces;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;
using System.Xml.Linq;

internal static partial class AfterRunAuthorityHarness
{
    internal static async Task RunSpecializationReadRetryAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            await VerifyCoreSpecializationRecoveryAsync(ui, contentRoot);
            await VerifyCoreSpecializationRecoveryAsync(ui, contentRoot, loseCommitResponse: false);
            await VerifyCoreSpecializationRuntimeReopenAsync(ui, contentRoot);
            var owners = new ControlledLinkedOwner();
            owners.Set(OwnerScope.LocalSingleUser);
            await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners);
            var coordinator = runtime.Coordinator;
            await coordinator.InitializeAsync();
            await AccountStartupTask(coordinator).WaitAsync(TimeSpan.FromSeconds(10));
            await runtime.LoadRunnerAsync($"""
                <character><name>Test specialist</name><gameedition>SR5</gameedition>
                <settings>{CharacterCreationBootstrapProfiles.PrioritySettingsProfileId}</settings>
                <metatype>Human</metatype><metatypeguid>a53d885d-a4a4-443d-b6a6-b0a55b0a96c7</metatypeguid>
                <buildmethod>Priority</buildmethod><createdversion>5.225.0</createdversion><appversion>5.225.0</appversion>
                <created>True</created><karma>20</karma><nuyen>1000</nuyen>
                <qualities/><improvements/><contacts/><expenses/></character>
                """);
            var host = new SpecializationReadHost(coordinator);
            var owner = host.DisplayOwner ?? throw new InvalidOperationException("Missing displayed owner.");
            var revision = coordinator.State.ContentRevision;
            var files = new FileWorkspaceStore(runtime.StateDirectory);
            var saved = files.Get(runtime.Id).Value ?? throw new InvalidOperationException("Missing saved runner.");
            await VerifySpecializationSelectionAsync(ui, runtime, host);
            await VerifySpecializationSelectionAsync(ui, runtime, host, sameNameSkills: true);
            RequireSameRewardDocument(saved, files.Get(runtime.Id).Value!);
            foreach (var scenario in new[] { "retry", "depart", "journal-before", "journal-during", "receipt",
                "receipt-covered", "receipt-retired", "receipt-pop-race", "receipt-notify-pop-race", "pending", "owner" })
            {
                bool receipt = scenario.StartsWith("receipt", StringComparison.Ordinal);
                var store = new MemoryBackend();
                var journal = new Sr5CareerSpecializationJournal(store, new MemoryBackend(), new MemoryBackend(),
                    new Sr5CareerMutationOwnerStore(new MemoryBackend()));
                var service = new DelayedSpecializationRead(revision);
                var authority = new Sr5CareerSpecializationDurableCoordinator(service, host, journal, owner, runtime.Id);
                Require(authority.IsCurrent, "The specialization page requires an admitted saved runner.");
                var page = new Sr5CareerSpecializationWizardPage(coordinator, authority);
                var navigation = new NavigationPage(new ContentPage());
                await navigation.PushAsync(page, false);
                var window = new Window(navigation);
                using var alerts = new IssuedPageAlerts(page, window);
                T Control<T>(string suffix) where T : Element => IssuedElements(page).OfType<T>()
                    .Single(element => element.AutomationId == "sr5-career-specialization-" + suffix);
                Task? pending = null;
                try
                {
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                    var retry = Control<Button>("retry-choices");
                    var picker = Control<Picker>("skill-picker");
                    var progress = Control<ActivityIndicator>("loading");
                    Require(service.Reads == 1 && retry.IsVisible && retry.IsEnabled && !picker.IsEnabled,
                        "A failed read must offer a retry without leaving the wizard.");
                    if (scenario == "journal-before") store.Write("unreadable pending record");
                    pending = ui.BeginAsyncVoid(() => ((IButtonController)retry).SendClicked());
                    if (scenario != "journal-before")
                    {
                        await service.Entered.Task.WaitAsync(TimeSpan.FromSeconds(20));
                        Require(!retry.IsEnabled && !picker.IsEnabled && progress.IsVisible && progress.IsRunning,
                            "The second read must show progress with no actions enabled.");
                        ((IButtonController)retry).SendClicked();
                        if (scenario == "journal-during") store.Write("unreadable pending record");
                        if (scenario == "depart")
                        {
                            IssuedPageLifecycle(page, "OnDisappearing");
                            await pending.WaitAsync(TimeSpan.FromSeconds(5));
                            Require(!service.ReadUnblocked.Task.IsCompleted && !picker.IsEnabled && !retry.IsEnabled,
                                "Leaving must retire the retry callback while the old catalog read is still held.");
                        }
                        if (scenario == "owner")
                        {
                            owners.Set(new OwnerScope("different-specialist"));
                            owners.Set(OwnerScope.LocalSingleUser);
                        }
                    }
                    service.Release.TrySetResult();
                    if (scenario == "depart")
                        Require(await service.ReadUnblocked.Task.WaitAsync(TimeSpan.FromSeconds(5)),
                            "The catalog read must exit its wait by explicit release, not timeout.");
                    await JoinIssuedPageAsync(pending);
                    pending = null;
                    Require(service.Reads == (scenario == "journal-before" ? 1 : 2) && service.OtherCalls == 0,
                        "A retry must never dispatch a purchase or recover a previous one.");
                    Require(!retry.IsVisible && !retry.IsEnabled && !Control<Button>("apply").IsEnabled,
                        "The retry or confirmation stayed active after completion.");
                    if (receipt || scenario == "pending")
                    {
                        // Recover a saved purchase on the real page, without performing a purchase.
                        var catalog = service.Catalog!;
                        var skill = catalog.Skills.Single() with
                        {
                            AvailableOptions = [],
                            Selection = new(scenario == "pending" ? "Alleys" : "Urban",
                                CharacterCareerSkillSpecializationOptionKind.Custom, null)
                        };
                        Require(CharacterCareerSkillSpecializationRules.TryCreateQuote(skill, out var quote) && quote.CanAdd,
                            "The specialization fixture needs an available quote.");
                        var request = new CharacterCareerSpecializationRequest(runtime.Id, Guid.NewGuid(), skill.Identity,
                            quote.Selection, Guid.NewGuid(), Guid.NewGuid(), new DateTime(2026, 12, 19, 9, 0, 0));
                        var command = new CharacterCareerSpecializationCommand(request, catalog.Binding, quote)
                            { ExplicitlyConfirmed = true };
                        Require(journal.TryBegin(command, host.LocalOwnerId, out var entry, out var blocker), blocker);
                        service.Expected = entry;
                        host.Recovering = true;
                        if (scenario == "pending")
                        {
                            var original = CharacterCareerSpecializationTransaction.Seal(command,
                                CharacterCareerSpecializationOutcome.Pending, command.Binding.ContentRevision);
                            service.Result = new(CharacterCareerSpecializationOutcome.Pending,
                                Original: CharacterCareerSpecializationTransaction.Original(original));
                            service.LookupEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
                            service.LookupRelease = new(TaskCreationOptions.RunContinuationsAsynchronously);
                        }
                        string? beforeLookup = store.Read();
                        IssuedPageLifecycle(page, "OnDisappearing");
                        pending = ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
                        if (scenario == "pending")
                        {
                            await service.LookupEntered!.Task.WaitAsync(TimeSpan.FromSeconds(20));
                            Require(progress.IsVisible && progress.IsRunning && !Control<VerticalStackLayout>("choices").IsVisible
                                && !Control<Button>("quote").IsVisible && string.IsNullOrEmpty(Control<Label>("current").Text)
                                && !Control<Button>("resolve").IsEnabled && !Control<Button>("receipt-acknowledge").IsVisible,
                                "Checking an original purchase showed unrelated current choices or enabled completion.");
                            service.LookupRelease!.TrySetResult();
                        }
                        await JoinIssuedPageAsync(pending);
                        pending = null;
                        var review = Control<Label>("review-status");
                        var status = Control<Label>("recovery");
                        var done = Control<Button>("receipt-acknowledge");
                        var resolve = Control<Button>("resolve");
                        string? retained = store.Read();
                        string expectedReview = scenario == "pending"
                            ? Sr5CareerFlowStrings.Format("{0}: {1}", quote.SkillName, quote.Selection.Name) + "\n"
                                + Sr5CareerFlowStrings.Format("Karma cost: {0}", quote.KarmaCost.ToString(System.Globalization.CultureInfo.InvariantCulture))
                            : Sr5CareerFlowStrings.Format("{0}: {1}\nKarma spent: {2} (charged once)", quote.SkillName,
                                quote.Selection.Name, quote.KarmaCost.ToString(System.Globalization.CultureInfo.InvariantCulture));
                        Require(done.IsVisible == receipt && done.IsEnabled == receipt
                            && review.Text == expectedReview && service.Lookups == 1 && retained is not null,
                            "The original review or verified receipt was missing or claimed an unverified charge.");
                        Require(!Control<VerticalStackLayout>("choices").IsVisible && !Control<Button>("quote").IsVisible
                            && !Control<Button>("apply").IsVisible && string.IsNullOrEmpty(Control<Label>("current").Text),
                            "An original purchase showed unrelated current choices.");
                        if (scenario.StartsWith("receipt-", StringComparison.Ordinal))
                        {
                            await VerifySpecializationReceiptNavigationAsync(ui, page, navigation, done, service, store,
                                journal, coordinator, scenario);
                            host.Recovering = false;
                            RequireSameRewardDocument(saved, files.Get(runtime.Id).Value!);
                            Console.WriteLine($"PASS specialization {scenario}: verified receipt navigation admission and late-pop guard.");
                            continue;
                        }
                        if (scenario == "pending")
                            Require(store.Read() == beforeLookup && resolve.IsEnabled && Control<Button>("cancel-unadmitted").IsEnabled,
                                "Pending review changed the journal or lost recovery/cancellation authority.");
                        string savedStatus = status.Text;
                        var notify = typeof(RunnerSessionCoordinator).GetMethod("NotifyChanged",
                            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
                        notify.Invoke(coordinator, null);
                        Require(review.Text == expectedReview && done.IsEnabled == (scenario == "receipt"),
                            "An unrelated notification retired a current result.");
                        foreach (bool changeRunner in new[] { false, true })
                        {
                            int lookups = service.Lookups;
                            host.OtherOwner = !changeRunner;
                            host.OtherRunner = changeRunner;
                            notify.Invoke(coordinator, null);
                            Require(string.IsNullOrEmpty(review.Text) && status.Text != savedStatus && !done.IsVisible
                                && !resolve.IsVisible && !Control<Button>("apply").IsEnabled, "A foreign result stayed visible.");
                            host.OtherOwner = host.OtherRunner = false;
                            notify.Invoke(coordinator, null);
                            Require(!done.IsVisible && string.IsNullOrEmpty(review.Text) && resolve.IsEnabled
                                && service.Lookups == lookups && store.Read() == retained, "A stale result returned without verification.");
                            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)resolve).SendClicked()));
                            Require(service.Lookups == lookups + 1 && done.IsEnabled == (scenario == "receipt")
                                && review.Text == expectedReview && status.Text == savedStatus && store.Read() == retained
                                && service.OtherCalls == 0, "Recovery changed or repeated the purchase.");
                        }
                        if (scenario == "pending")
                        {
                            var originalResult = service.Result!;
                            var otherCommand = command with { Request = request with { OperationId = Guid.NewGuid() } };
                            var otherOriginal = CharacterCareerSpecializationTransaction.Original(CharacterCareerSpecializationTransaction.Seal(
                                otherCommand, CharacterCareerSpecializationOutcome.Pending, command.Binding.ContentRevision));
                            foreach (var uncertain in new[]
                            {
                                originalResult with { Original = null },
                                originalResult with { Original = otherOriginal },
                                originalResult with { OriginalLocation = CharacterCareerSpecializationOriginalLocation.Missing },
                                originalResult with { OriginalLocation = CharacterCareerSpecializationOriginalLocation.DifferentIncarnation },
                                new CharacterCareerSpecializationResult(CharacterCareerSpecializationOutcome.NotFound)
                            })
                            {
                                service.Result = uncertain;
                                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)resolve).SendClicked()));
                                Require(string.IsNullOrEmpty(review.Text) && !done.IsVisible && resolve.IsEnabled
                                    && !Control<VerticalStackLayout>("choices").IsVisible && store.Read() == retained,
                                    "Unmatched original evidence exposed private review details or unlocked a purchase.");
                            }
                            string foreignRecord = System.Text.Json.JsonSerializer.Serialize(new SpecializationJournalDocument(1,
                                entry! with { LocalOwnerId = Guid.NewGuid() }));
                            store.Write(foreignRecord);
                            int previousLookups = service.Lookups;
                            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)resolve).SendClicked()));
                            Require(service.Lookups == previousLookups && string.IsNullOrEmpty(review.Text)
                                && !done.IsVisible && store.Read() == foreignRecord,
                                "A foreign journal exposed review details or dispatched a lookup.");
                            store.Write(retained!);
                            service.Result = originalResult;
                            service.LookupEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
                            service.LookupRelease = new(TaskCreationOptions.RunContinuationsAsynchronously);
                            pending = ui.BeginAsyncVoid(() => ((IButtonController)resolve).SendClicked());
                            await service.LookupEntered.Task.WaitAsync(TimeSpan.FromSeconds(20));
                            IssuedPageLifecycle(page, "OnDisappearing");
                            service.LookupRelease.TrySetResult();
                            await JoinIssuedPageAsync(pending);
                            pending = null;
                            await VerifySpecializationDepartedDialogAsync(ui, page, window, service, store);
                        }
                        else
                        {
                            int lookups = service.Lookups;
                            host.AfterAcquire = () => ReselectCareerRunner(coordinator);
                            try
                            {
                                Require(!authority.IsCurrent, "Reselection during lease acquisition kept an old page current.");
                            }
                            finally { host.AfterAcquire = null; }
                            notify.Invoke(coordinator, null);
                            Require(string.IsNullOrEmpty(review.Text) && !done.IsVisible
                                && !await authority.AcknowledgeAsync(() => true) && service.Lookups == lookups
                                && store.Read() == retained && service.OtherCalls == 0,
                                "An old selection could still display or acknowledge the saved purchase.");
                            IssuedPageLifecycle(page, "OnDisappearing");
                            var fresh = new Sr5CareerSpecializationDurableCoordinator(service, host, journal, owner, runtime.Id);
                            var recovered = await fresh.ResolveAsync();
                            Require(recovered.CanAcknowledge && service.Lookups == lookups + 1
                                && store.Read() == retained && service.OtherCalls == 0,
                                "The new selection could not verify the retained receipt without repeating the purchase.");
                        }
                        Require(string.IsNullOrEmpty(review.Text) && !done.IsVisible && store.Read() == retained,
                            "Leaving the page retained private receipt details or changed the saved operation.");
                        host.Recovering = false;
                        Require(service.OtherCalls == 0, "Displaying a result dispatched a purchase or cancellation.");
                        Console.WriteLine($"PASS specialization {scenario} review, owner/runner invalidation and recovery without repeat purchase.");
                    }
                    else if (scenario == "retry")
                    {
                        Require(picker.IsEnabled && picker.Items.Count == 1 && picker.SelectedIndex == 0
                            && Control<Button>("quote").IsEnabled, "Choices did not return on the current page.");
                        await VerifySpecializationLegacyAbandonAsync(runtime, host, service);
                    }
                    else
                        Require(!picker.IsEnabled && picker.Items.Count == 0, "A stale catalog was displayed.");
                    if (scenario.StartsWith("journal-", StringComparison.Ordinal))
                        Require(store.Read() == "unreadable pending record" && !Control<VerticalStackLayout>("choices").IsVisible
                            && !Control<Button>("quote").IsVisible && string.IsNullOrEmpty(Control<Label>("review-status").Text)
                            && string.IsNullOrEmpty(Control<Label>("current").Text),
                            "A blocked journal showed unrelated choices or changed a protected record.");
                    RequireSameRewardDocument(saved, files.Get(runtime.Id).Value!);
                    if (scenario != "owner")
                        Require(coordinator.State.ContentRevision == revision, $"Unexpected revision after {scenario}.");
                }
                finally
                {
                    service.Release.TrySetResult();
                    service.LookupRelease?.TrySetResult();
                    if (pending is not null) await JoinIssuedPageAsync(pending);
                    if (IssuedPageField<int>(page, "_subscribed") != 0) IssuedPageLifecycle(page, "OnDisappearing");
                    await ui.DrainDispatchedAsyncVoidAsync();
                }
            }
        });
        ui.AssertHealthy();
        Console.WriteLine("PASS specialization choices recovered in place, duplicate taps ignored, departure, journal and owner changes rejected.");
    }

    private static async Task<RetainedCoreSpecialization?> VerifyCoreSpecializationRecoveryAsync(
        IssuedPageUiContext ui, string contentRoot, bool loseCommitResponse = true,
        string? retainedStateDirectory = null, RuntimePreferences? preferences = null)
    {
        var owners = new ControlledLinkedOwner();
        owners.Set(OwnerScope.LocalSingleUser);
        await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners, retainedRuleSources: true,
            retainedStateDirectory: retainedStateDirectory, preferenceStore: preferences);
        await runtime.Coordinator.InitializeAsync();
        await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
        var sources = XDocument.Load(Path.Combine(contentRoot, "data", "skills.xml"));
        XElement SavedSkill(string name)
        {
            var source = sources.Root!.Element("skills")!.Elements("skill")
                .Single(skill => (string?)skill.Element("name") == name);
            return new XElement("skill", new XElement("guid", Guid.NewGuid()),
                new XElement("suid", source.Element("id")!.Value), new XElement("name", name),
                new XElement("skillcategory", source.Element("category")!.Value),
                new XElement("isknowledge", "False"), new XElement("base", 4), new XElement("karma", 0),
                new XElement("specs"));
        }
        await runtime.LoadRunnerAsync($"""
            <character><name>Core specialization recovery</name><gameedition>SR5</gameedition>
            <settings>{CharacterCreationBootstrapProfiles.PrioritySettingsProfileId}</settings>
            <metatype>Human</metatype><metatypeguid>a53d885d-a4a4-443d-b6a6-b0a55b0a96c7</metatypeguid>
            <buildmethod>Priority</buildmethod><createdversion>5.225.0</createdversion><appversion>5.225.0</appversion>
            <created>True</created><karma>30</karma><nuyen>1000</nuyen>
            <newskills><skills>{SavedSkill("Perception")}{SavedSkill("Sneaking")}</skills><knoskills/><groups/></newskills>
            <qualities/><improvements/><contacts/><expenses/><notes>Keep specialization recovery notes</notes></character>
            """);
        var files = (FileWorkspaceStore)runtime.Services.GetRequiredService<IWorkspaceStore>();
        var service = new CoreSpecializationRecoveryProbe(
            new WorkspaceCharacterCareerSpecializationService(files, runtime.SourceResolver, owners))
            { LoseCommitResponse = loseCommitResponse };
        var store = new MemoryBackend();
        var journal = new Sr5CareerSpecializationJournal(store, new MemoryBackend(), new MemoryBackend(),
            new Sr5CareerMutationOwnerStore(new MemoryBackend()));
        int savedRefreshes = 0;
        var host = new SpecializationReadHost(runtime.Coordinator)
        {
            LocalOwnerId = retainedStateDirectory is null ? Guid.NewGuid()
                : new PreferencesSr5CareerCheckpointOwnerAuthority().CurrentOwnerId,
            // This managed harness installs a dispatcher, not a platform MainThread.
            // Refresh the real presenter on that pump so a missing platform dispatcher
            // cannot be swallowed by recovery as an unverified receipt.
            RefreshSaved = token => Microsoft.Maui.Dispatching.DispatcherExtensions.DispatchAsync(ui, async () =>
            {
                Require(ReferenceEquals(SynchronizationContext.Current, ui),
                    "The saved specialization refresh must run on the managed UI pump.");
                await runtime.Presenter.LoadAsync(runtime.Id, token);
                savedRefreshes++;
            })
        };
        var owner = host.DisplayOwner ?? throw new InvalidOperationException("Missing Core specialization owner.");
        if (retainedStateDirectory is not null)
            journal = Sr5CareerSpecializationJournal.CreateForStateDirectory(runtime.StateDirectory).ForRunner(owner, runtime.Id);
        string? ReadJournalRecord()
        {
            if (retainedStateDirectory is null) return store.Read();
            Require(journal.TryRead(out var entry, out string blocker), blocker);
            return entry is null ? null : System.Text.Json.JsonSerializer.Serialize(entry);
        }
        var authority = new Sr5CareerSpecializationDurableCoordinator(service, host, journal, owner, runtime.Id);
        var page = new Sr5CareerSpecializationWizardPage(runtime.Coordinator, authority);
        var navigation = new NavigationPage(new ContentPage());
        await navigation.PushAsync(page, false);
        var window = new Window(navigation);
        using var alerts = new IssuedPageAlerts(page, window);
        T Control<T>(string suffix) where T : Element => IssuedElements(page).OfType<T>()
            .Single(element => element.AutomationId == "sr5-career-specialization-" + suffix);
        Task AppearAsync() => JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
        Task ClickAsync(string suffix) => JoinIssuedPageAsync(ui.BeginAsyncVoid(
            () => ((IButtonController)Control<Button>(suffix)).SendClicked()));
        void RequireNoChoices(string reason) => Require(!Control<VerticalStackLayout>("choices").IsVisible
            && Control<Picker>("skill-picker").Items.Count == 0 && Control<Picker>("option-picker").Items.Count == 0
            && string.IsNullOrEmpty(Control<Entry>("custom-name").Text)
            && string.IsNullOrEmpty(Control<Label>("current").Text)
            && !Control<Button>("quote").IsEnabled && !Control<Button>("apply").IsEnabled, reason);
        void RequireDeparted(string reason)
        {
            RequireNoChoices(reason);
            Require(string.IsNullOrEmpty(Control<Label>("review-status").Text)
                && string.IsNullOrEmpty(Control<Label>("recovery").Text)
                && !Control<Button>("receipt-acknowledge").IsVisible
                && !Control<Button>("resolve").IsEnabled && !Control<Button>("cancel-unadmitted").IsEnabled
                && !Control<ActivityIndicator>("loading").IsRunning, reason);
        }
        async Task ReviewCustomAsync()
        {
            var catalog = service.Catalog ?? throw new InvalidOperationException("Core returned no specialization catalog.");
            int index = catalog.Skills.ToList().FindIndex(skill => skill.SkillName == "Sneaking");
            Require(index >= 0, "The exact Core sources must admit the saved Sneaking skill.");
            Control<Picker>("skill-picker").SelectedIndex = index;
            Control<Picker>("option-picker").SelectedIndex = catalog.Skills[index].AvailableOptions.Count;
            Control<Entry>("custom-name").Text = "Rainfall";
            await ClickAsync("quote");
            Require(Control<Button>("apply").IsEnabled && service.LastPreview is { Quote.CanAdd: true } preview
                && preview.Request.SkillIdentity == catalog.Skills[index].Identity
                && preview.Request.Selection.Name == "Rainfall", "Core did not review the selected custom specialization.");
        }
        async Task SaveLaterRevisionAsync()
        {
            var saved = files.Get(runtime.Id).Value!;
            Require((await runtime.Client.UpdateMetadataAsync(runtime.Id, saved.SavedRevision,
                new UpdateWorkspaceMetadata($"Core specialization revision {saved.SavedRevision}", "PROBE", "Saved independently"),
                default)).Success, "The unrelated Core metadata update failed.");
            Require((await runtime.Client.SaveAsync(runtime.Id, default)).Success, "The unrelated Core save failed.");
            await runtime.Presenter.LoadAsync(runtime.Id, default);
            Require(runtime.Coordinator.State.ContentRevision == saved.ContentRevision + 1
                && runtime.Coordinator.State.SavedRevision == runtime.Coordinator.State.ContentRevision,
                "The unrelated save must advance the displayed saved revision exactly once.");
        }
        Task? pending = null;
        try
        {
            await AppearAsync();
            await ReviewCustomAsync();
            var original = files.Get(runtime.Id).Value!;
            IssuedPageLifecycle(page, "OnDisappearing");
            RequireDeparted("Leaving a reviewed specialization retained its choices or actions.");
            service.ReadEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
            service.ReadRelease = new(TaskCreationOptions.RunContinuationsAsynchronously);
            pending = AppearAsync();
            await service.ReadEntered.Task.WaitAsync(TimeSpan.FromSeconds(20));
            RequireNoChoices("A delayed Core read retained previously selected specialization controls.");
            Require(string.IsNullOrEmpty(Control<Label>("review-status").Text), "A delayed read retained the old cost review.");
            RequireSameRewardDocument(original, files.Get(runtime.Id).Value!);
            await SaveLaterRevisionAsync();
            service.ReadRelease.TrySetResult();
            await pending;
            pending = null;
            RequireNoChoices("A Core catalog from before the saved revision change became selectable.");
            Require(service.Previews == 1 && service.Confirms == 0 && service.Commits == 0 && string.IsNullOrEmpty(ReadJournalRecord()),
                "A delayed read replayed the previous review or purchase.");

            IssuedPageLifecycle(page, "OnDisappearing");
            service.ReadEntered = service.ReadRelease = null;
            await AppearAsync();
            Require(string.IsNullOrEmpty(Control<Entry>("custom-name").Text) && !Control<Button>("apply").IsEnabled,
                "Reopening the saved runner restored an earlier custom choice or confirmation.");
            await ReviewCustomAsync();
            var preview = service.LastPreview!;
            service.CommitEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
            service.CommitRelease = new(TaskCreationOptions.RunContinuationsAsynchronously);
            service.FailNextLookup = loseCommitResponse ? 1 : 0;
            pending = ClickAsync("apply");
            await service.CommitEntered.Task.WaitAsync(TimeSpan.FromSeconds(20));
            ((IButtonController)Control<Button>("apply")).SendClicked();
            Require(service.Committed is { Receipt.Outcome: CharacterCareerSpecializationOutcome.Applied },
                "The real Core purchase must be saved before its response is delivered.");
            Require(journal.TryRead(out var applying, out _) && applying is { Phase: SpecializationJournalPhase.Applying }
                && CharacterCareerSpecializationTransaction.Same(applying.Command, preview with { ExplicitlyConfirmed = true }),
                "Confirmation did not retain the exact original Core command before dispatch.");
            string? applyingRecord = ReadJournalRecord();
            var paid = files.Get(runtime.Id).Value!;
            var document = XDocument.Parse(paid.Document.Content);
            var skill = document.Descendants("skill").Single(item => (string?)item.Element("guid")
                == preview.Request.SkillIdentity.SkillId.ToString("D"));
            var specialization = skill.Element("specs")!.Elements("spec").Single();
            var expense = document.Root!.Element("expenses")!.Elements("expense").Single();
            Require((int)document.Root.Element("karma")! == preview.Quote.AvailableKarma - preview.Quote.KarmaCost
                && (string?)specialization.Element("guid") == preview.Request.SpecializationId.ToString("D")
                && (string?)specialization.Element("name") == preview.Request.Selection.Name
                && (string?)expense.Element("guid") == preview.Request.ExpenseId.ToString("D")
                && (decimal)expense.Element("amount")! == -preview.Quote.KarmaCost
                && paid.ContentRevision == preview.Binding.ContentRevision + 1 && paid.SavedRevision == paid.ContentRevision,
                "Core did not persist exactly one specialization and its quoted Karma expense.");
            IssuedPageLifecycle(page, "OnDisappearing");
            RequireDeparted("Leaving an admitted confirmation retained choices or actions before its response.");
            service.CommitRelease.TrySetResult();
            await pending;
            pending = null;
            RequireNoChoices("The departed confirmation restored old choices.");
            RequireDeparted("A late confirmation outcome restored private details or actions.");
            if (loseCommitResponse)
                Require(string.IsNullOrEmpty(Control<Label>("review-status").Text)
                    && !Control<Button>("receipt-acknowledge").IsVisible && journal.TryRead(out var unresolved, out _)
                    && unresolved is { Phase: SpecializationJournalPhase.Applying } && ReadJournalRecord() == applyingRecord,
                    "A lost commit/lookup response exposed a receipt or changed original custody.");
            else
                Require(journal.TryRead(out var completed, out _) && completed is { Phase: SpecializationJournalPhase.Resolved }
                    && completed.CommandDigest == applying!.CommandDigest && service.LastLookup is { } completedResult
                    && Sr5CareerSpecializationDurableCoordinator.IsTerminal(completed, completedResult),
                    "An admitted purchase did not retain its verified result after page departure.");
            RequireSameRewardDocument(paid, files.Get(runtime.Id).Value!);

            if (retainedStateDirectory is not null)
            {
                Require(loseCommitResponse && journal.TryRead(out var persistedEntry, out _)
                    && persistedEntry is { Phase: SpecializationJournalPhase.Applying }
                    && persistedEntry.CommandDigest == applying!.CommandDigest
                    && CharacterCareerSpecializationTransaction.Same(persistedEntry.Command, applying.Command),
                    "The file journal lost the exact unresolved command after Core saved the purchase.");
                owners.Set(new OwnerScope("departed-core-specialist"));
                typeof(RunnerSessionCoordinator).GetMethod("NotifyChanged",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(runtime.Coordinator, null);
                await ui.DrainDispatchedAsyncVoidAsync();
                RequireDeparted("Owner departure restored the lost-response purchase details.");
                Require(!authority.IsCurrent && journal.TryRead(out var departed, out _)
                    && System.Text.Json.JsonSerializer.Serialize(departed) == System.Text.Json.JsonSerializer.Serialize(applying)
                    && service.Reads == 3 && service.Previews == 2 && service.Confirms == 1 && service.Commits == 1
                    && service.Lookups == 1 && service.Cancellations == 0 && savedRefreshes == 0,
                    "Owner departure changed durable custody or repeated the paid specialization.");
                RequireSameRewardDocument(paid, files.Get(runtime.Id).Value!);
                return new(applying!, paid, service.Committed!, owner, service);
            }

            await SaveLaterRevisionAsync();
            var later = files.Get(runtime.Id).Value!;
            service.LookupEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
            service.LookupRelease = new(TaskCreationOptions.RunContinuationsAsynchronously);
            pending = AppearAsync();
            await service.LookupEntered.Task.WaitAsync(TimeSpan.FromSeconds(20));
            RequireNoChoices("Original-operation recovery showed earlier selected controls.");
            Require(Control<ActivityIndicator>("loading").IsRunning && string.IsNullOrEmpty(Control<Label>("review-status").Text)
                && !Control<Button>("receipt-acknowledge").IsEnabled, "Recovery enabled completion before Core lookup returned.");
            string? beforeDepartedLookup = store.Read();
            IssuedPageLifecycle(page, "OnDisappearing");
            RequireDeparted("Leaving an in-flight recovery retained choices or recovery actions.");
            service.LookupRelease.TrySetResult();
            await pending;
            pending = null;
            RequireDeparted("A late recovery outcome restored private details or actions.");
            Require(store.Read() == beforeDepartedLookup && service.Confirms == 1 && service.Commits == 1,
                "A departed recovery changed original custody or replayed the purchase.");
            RequireSameRewardDocument(later, files.Get(runtime.Id).Value!);
            await AppearAsync();
            string expected = Sr5CareerFlowStrings.Format("{0}: {1}\nKarma spent: {2} (charged once)",
                preview.Quote.SkillName, preview.Quote.Selection.Name,
                preview.Quote.KarmaCost.ToString(System.Globalization.CultureInfo.InvariantCulture));
            bool reviewMatches = Control<Label>("review-status").Text == expected;
            bool canAcknowledge = Control<Button>("receipt-acknowledge").IsEnabled;
            bool readable = journal.TryRead(out var resolved, out _);
            bool exactCommand = resolved is not null && resolved.CommandDigest == applying!.CommandDigest;
            bool terminal = resolved is not null && service.LastLookup is { } result
                && Sr5CareerSpecializationDurableCoordinator.IsTerminal(resolved, result);
            Require(reviewMatches && canAcknowledge && readable && resolved is { Phase: SpecializationJournalPhase.Resolved }
                && exactCommand && terminal && savedRefreshes == (loseCommitResponse ? 1 : 2),
                "The same runner did not recover its exact original paid receipt after a later saved revision. "
                + $"LostResponse={loseCommitResponse}; Refreshes={savedRefreshes}; Current={authority.IsCurrent}; "
                + $"Readable={readable}; Phase={resolved?.Phase}; ExactCommand={exactCommand}; "
                + $"Terminal={terminal}; ReviewMatches={reviewMatches}; CanAcknowledge={canAcknowledge}.");
            RequireSameRewardDocument(later, files.Get(runtime.Id).Value!);
            string? retained = store.Read();
            int lookups = service.Lookups;
            IssuedPageLifecycle(page, "OnDisappearing");
            await AppearAsync();
            Require(service.Lookups == lookups + 1 && store.Read() == retained
                && Control<Label>("review-status").Text == expected && Control<Button>("receipt-acknowledge").IsEnabled,
                "Retrying recovery changed the original operation or lost its verified receipt.");
            RequireSameRewardDocument(later, files.Get(runtime.Id).Value!);

            owners.Set(new OwnerScope("different-core-specialist"));
            typeof(RunnerSessionCoordinator).GetMethod("NotifyChanged",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(runtime.Coordinator, null);
            await ui.DrainDispatchedAsyncVoidAsync();
            Require(string.IsNullOrEmpty(Control<Label>("review-status").Text)
                && !Control<Button>("receipt-acknowledge").IsVisible && !Control<Button>("resolve").IsEnabled,
                "A stale Core owner retained purchase details or recovery actions.");
            Require(service.Reads == 3 && service.Previews == 2 && service.Confirms == 1 && service.Commits == 1
                && service.Lookups == lookups + 1 && service.Cancellations == 0 && store.Read() == retained,
                "Recovery or owner invalidation replayed the purchase, changed custody, or read unrelated choices.");
            RequireSameRewardDocument(later, files.Get(runtime.Id).Value!);
        }
        finally
        {
            service.ReadRelease?.TrySetResult();
            service.CommitRelease?.TrySetResult();
            service.LookupRelease?.TrySetResult();
            if (pending is not null) await pending;
            if (IssuedPageField<int>(page, "_subscribed") != 0) IssuedPageLifecycle(page, "OnDisappearing");
            await ui.DrainDispatchedAsyncVoidAsync();
        }
        Console.WriteLine($"PASS specialization Core recovery (lost response={loseCommitResponse}): stale choices and late outcomes retired; purchase charged once; later-revision retries and stale owner never replay.");
        return null;
    }

    private sealed record RetainedCoreSpecialization(SpecializationJournalEntry Entry, WorkspaceStoredDocument Saved,
        CharacterCareerSpecializationResult Result, OwnerContextStamp Owner, CoreSpecializationRecoveryProbe Service);

    private static async Task VerifyCoreSpecializationRuntimeReopenAsync(IssuedPageUiContext ui, string contentRoot)
    {
        string directory = Directory.CreateTempSubdirectory("chummer-specialization-runtime-reopen-").FullName;
        var preferences = new RuntimePreferences();
        preferences.Set("sr5.career.owner.v1", OwnerId.ToString("D"));
        try
        {
            var retained = await VerifyCoreSpecializationRecoveryAsync(ui, contentRoot,
                retainedStateDirectory: directory, preferences: preferences)
                ?? throw new InvalidOperationException("Missing retained Core specialization.");
            // The first runtime is disposed. Recreate managed services over its files/preferences;
            // this exercises runtime recreation, not a process restart.
            var owners = new ControlledLinkedOwner();
            owners.Set(OwnerScope.LocalSingleUser);
            await using var reopened = new NativeRewardRuntime(contentRoot, linkedOwners: owners,
                retainedRuleSources: true, retainedStateDirectory: directory, preferenceStore: preferences);
            await reopened.Coordinator.InitializeAsync();
            await AccountStartupTask(reopened.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
            reopened.Id = retained.Entry.Command.Request.WorkspaceId;
            await reopened.Presenter.LoadAsync(reopened.Id, default);
            await reopened.Coordinator.SwitchWorkspaceAsync(reopened.Coordinator.State.OpenWorkspaces.Single(x => x.Id == reopened.Id));
            var files = (FileWorkspaceStore)reopened.Services.GetRequiredService<IWorkspaceStore>();
            var service = new CoreSpecializationRecoveryProbe(
                new WorkspaceCharacterCareerSpecializationService(files, reopened.SourceResolver, owners));
            int refreshes = 0;
            var host = new SpecializationReadHost(reopened.Coordinator)
            {
                LocalOwnerId = new PreferencesSr5CareerCheckpointOwnerAuthority().CurrentOwnerId,
                RefreshSaved = token => Microsoft.Maui.Dispatching.DispatcherExtensions.DispatchAsync(ui, async () =>
                {
                    await reopened.Presenter.LoadAsync(reopened.Id, token);
                    refreshes++;
                })
            };
            var owner = host.DisplayOwner ?? throw new InvalidOperationException("Missing returning specialization owner.");
            var journal = Sr5CareerSpecializationJournal.CreateForStateDirectory(directory).ForRunner(owner, reopened.Id);
            Require(owner.Owner == retained.Owner.Owner && owner.AuthorityInstanceId != retained.Owner.AuthorityInstanceId
                && host.LocalOwnerId == retained.Entry.LocalOwnerId && journal.TryRead(out var pending, out _)
                && System.Text.Json.JsonSerializer.Serialize(pending) == System.Text.Json.JsonSerializer.Serialize(retained.Entry),
                "A fresh runtime did not retain the same owner's exact Applying command for the same runner.");
            RequireSameRewardDocument(retained.Saved, files.Get(reopened.Id).Value!);
            var authority = new Sr5CareerSpecializationDurableCoordinator(service, host, journal, owner, reopened.Id);
            var page = new Sr5CareerSpecializationWizardPage(reopened.Coordinator, authority);
            var navigation = new NavigationPage(new ContentPage());
            await navigation.PushAsync(page, false);
            var window = new Window(navigation);
            using var alerts = new IssuedPageAlerts(page, window);
            T Control<T>(string suffix) where T : Element => IssuedElements(page).OfType<T>()
                .Single(element => element.AutomationId == "sr5-career-specialization-" + suffix);
            try
            {
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                var command = retained.Entry.Command;
                string expected = Sr5CareerFlowStrings.Format("{0}: {1}\nKarma spent: {2} (charged once)",
                    command.Quote.SkillName, command.Quote.Selection.Name,
                    command.Quote.KarmaCost.ToString(System.Globalization.CultureInfo.InvariantCulture));
                Require(journal.TryRead(out var resolved, out _) && resolved is { Phase: SpecializationJournalPhase.Resolved }
                    && resolved.LocalOwnerId == retained.Entry.LocalOwnerId && resolved.CommandDigest == retained.Entry.CommandDigest
                    && CharacterCareerSpecializationTransaction.Same(resolved.Command, command)
                    && service.LastLookup is { } result && Sr5CareerSpecializationDurableCoordinator.IsTerminal(resolved, result)
                    && System.Text.Json.JsonSerializer.Serialize(result.Receipt) == System.Text.Json.JsonSerializer.Serialize(retained.Result.Receipt)
                    && Control<Label>("review-status").Text == expected && Control<Button>("receipt-acknowledge").IsEnabled
                    && !Control<VerticalStackLayout>("choices").IsVisible && !Control<Button>("apply").IsEnabled,
                    "The returning owner did not recover the exact original Core command and paid receipt.");
                Require(service.Lookups == 1 && refreshes == 1 && service.Reads == 0 && service.Previews == 0
                    && service.Confirms == 0 && service.Commits == 0 && service.Cancellations == 0
                    && retained.Service.Confirms == 1 && retained.Service.Commits == 1,
                    "Runtime recovery repeated confirmation, purchase, or unrelated catalog work.");
                var saved = files.Get(reopened.Id).Value!;
                RequireSameRewardDocument(retained.Saved, saved);
                var document = XDocument.Parse(saved.Document.Content);
                var specialization = document.Descendants("spec").Single();
                var expense = document.Root!.Element("expenses")!.Elements("expense").Single();
                Require((string?)specialization.Element("guid") == command.Request.SpecializationId.ToString("D")
                    && (string?)specialization.Element("name") == command.Request.Selection.Name
                    && (string?)expense.Element("guid") == command.Request.ExpenseId.ToString("D")
                    && (decimal)expense.Element("amount")! == -command.Quote.KarmaCost
                    && (int)document.Root.Element("karma")! == command.Quote.AvailableKarma - command.Quote.KarmaCost
                    && saved.ContentRevision == retained.Saved.ContentRevision && saved.SavedRevision == retained.Saved.SavedRevision,
                    "Reopening changed the single paid specialization, expense, exact Karma, or durable revision.");
            }
            finally
            {
                if (IssuedPageField<int>(page, "_subscribed") != 0) IssuedPageLifecycle(page, "OnDisappearing");
                await ui.DrainDispatchedAsyncVoidAsync();
            }
        }
        finally { Directory.Delete(directory, recursive: true); }
        Console.WriteLine("PASS specialization retained-directory runtime recreation: returning owner recovers the exact Core receipt without another confirmation, commit, charge or saved revision.");
    }

    private static async Task VerifySpecializationReceiptNavigationAsync(IssuedPageUiContext ui,
        Sr5CareerSpecializationWizardPage page, NavigationPage navigation, Button done,
        DelayedSpecializationRead service, MemoryBackend store, Sr5CareerSpecializationJournal journal,
        RunnerSessionCoordinator coordinator, string scenario)
    {
        string? retained = store.Read();
        int lookups = service.Lookups, reads = service.Reads, mutations = service.OtherCalls;
        long appearance = IssuedPageField<long>(page, "_appearanceGeneration");
        var root = navigation.Navigation.NavigationStack[0];
        var overlay = new ContentPage();
        Task ClickAsync() => JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)done).SendClicked()));
        void RequireStillAppeared() => Require(IssuedPageField<int>(page, "_subscribed") != 0
            && IssuedPageField<long>(page, "_appearanceGeneration") == appearance,
            "The navigation regression must keep the original appearance active.");
        void RequireNoDispatch() => Require(store.Read() == retained && service.Lookups == lookups
            && service.Reads == reads && service.OtherCalls == mutations,
            "A covered or retired Done changed the journal or dispatched a service call.");

        Task? pending = null;
        EventHandler? coverOnAcknowledgement = null;
        try
        {
            Require(done.IsVisible && done.IsEnabled, "Navigation regression requires a verified, actionable receipt.");
            if (scenario == "receipt-retired")
            {
                await navigation.PushAsync(overlay, false);
                navigation.Navigation.RemovePage(page);
                RequireStillAppeared();
                await ClickAsync();
                RequireNoDispatch();
                Require(navigation.Navigation.NavigationStack.Count == 2
                    && ReferenceEquals(navigation.Navigation.NavigationStack[0], root)
                    && ReferenceEquals(navigation.Navigation.NavigationStack[^1], overlay),
                    "A retired Done changed the remaining navigation stack.");
                return;
            }
            if (scenario is "receipt-pop-race" or "receipt-notify-pop-race")
            {
                Task? cover = null;
                if (scenario == "receipt-notify-pop-race")
                {
                    coverOnAcknowledgement = (_, _) =>
                    {
                        if (cover is not null || !journal.TryRead(out var entry, out _)
                            || entry is not { Phase: SpecializationJournalPhase.Acknowledged }) return;
                        Require(ReferenceEquals(SynchronizationContext.Current, ui),
                            "Acknowledgement navigation must run on the managed UI pump.");
                        cover = navigation.PushAsync(overlay, false);
                        Require(cover.IsCompletedSuccessfully, "The stack-only overlay push must finish before the pop check.");
                    };
                    coordinator.Changed += coverOnAcknowledgement;
                }
                service.LookupEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
                service.LookupRelease = new(TaskCreationOptions.RunContinuationsAsynchronously);
                pending = ClickAsync();
                await service.LookupEntered.Task.WaitAsync(TimeSpan.FromSeconds(20));
                if (scenario == "receipt-pop-race") await navigation.PushAsync(overlay, false);
                RequireStillAppeared();
                string review = IssuedElements(page).OfType<Label>()
                    .Single(label => label.AutomationId == "sr5-career-specialization-review-status").Text;
                service.LookupRelease.TrySetResult();
                await pending;
                pending = null;
                RequireStillAppeared();
                if (scenario == "receipt-notify-pop-race")
                    Require(cover is { IsCompletedSuccessfully: true }, "The acknowledgement notification did not install the overlay.");
                // This acknowledgement was admitted while uncovered. Only its late UI work is retired.
                Require(service.Lookups == lookups + 1 && service.Reads == reads && service.OtherCalls == mutations
                    && journal.TryRead(out var acknowledged, out _) && acknowledged is { Phase: SpecializationJournalPhase.Acknowledged },
                    "An admitted Done lost its acknowledgement or dispatched extra work.");
                Require(navigation.Navigation.NavigationStack.Count == 3
                    && ReferenceEquals(navigation.Navigation.NavigationStack[^1], overlay)
                    && IssuedElements(page).OfType<Label>()
                        .Single(label => label.AutomationId == "sr5-career-specialization-review-status").Text == review,
                    "A late Done popped the covering page or presented a different result.");
                return;
            }

            await navigation.PushAsync(overlay, false);
            RequireStillAppeared();
            await ClickAsync();
            RequireNoDispatch();
            Require(navigation.Navigation.NavigationStack.Count == 3
                && ReferenceEquals(navigation.Navigation.NavigationStack[^1], overlay),
                "A covered Done popped the overlay.");
            await navigation.PopAsync(false);
            RequireStillAppeared();
            await ClickAsync();
            Require(service.Lookups == lookups + 1 && service.Reads == reads && service.OtherCalls == mutations
                && journal.TryRead(out var saved, out _) && saved is { Phase: SpecializationJournalPhase.Acknowledged }
                && navigation.Navigation.NavigationStack.Count == 1
                && ReferenceEquals(navigation.Navigation.NavigationStack[0], root),
                "The uncovered control did not acknowledge exactly once and close only the specialization page.");
        }
        finally
        {
            if (coverOnAcknowledgement is not null) coordinator.Changed -= coverOnAcknowledgement;
            service.LookupRelease?.TrySetResult();
            if (pending is not null) await pending;
        }
    }

    private static async Task VerifySpecializationDepartedDialogAsync(IssuedPageUiContext ui,
        Sr5CareerSpecializationWizardPage page, Window window, DelayedSpecializationRead service, MemoryBackend store)
    {
        T Control<T>(string suffix) where T : Element => IssuedElements(page).OfType<T>()
            .Single(element => element.AutomationId == "sr5-career-specialization-" + suffix);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Action? accept = null;
        using var alerts = new IssuedPageAlerts(page, window, args =>
        {
            accept = () => args.SetResult(true);
            entered.TrySetResult();
        });
        Task? pending = null;
        try
        {
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
            var cancel = Control<Button>("cancel-unadmitted");
            Require(cancel.IsEnabled, "The pending original must offer the real cancellation dialog.");
            string? retained = store.Read();
            int lookups = service.Lookups, reads = service.Reads, mutations = service.OtherCalls;
            pending = ui.BeginAsyncVoid(() => ((IButtonController)cancel).SendClicked());
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(20));
            ((IButtonController)cancel).SendClicked();
            Require(alerts.Titles.Count == 1, "A duplicate cancellation tap opened another dialog.");
            IssuedPageLifecycle(page, "OnDisappearing");
            var reply = accept!;
            accept = null;
            reply();
            await JoinIssuedPageAsync(pending);
            pending = null;
            Require(string.IsNullOrEmpty(Control<Label>("review-status").Text)
                && string.IsNullOrEmpty(Control<Label>("current").Text)
                && !Control<VerticalStackLayout>("choices").IsVisible
                && !Control<Button>("resolve").IsEnabled && !cancel.IsEnabled
                && !Control<Button>("receipt-acknowledge").IsVisible
                && !Control<ActivityIndicator>("loading").IsRunning,
                "A late dialog acceptance restored departed purchase details or actions.");
            Require(service.Lookups == lookups && service.Reads == reads && service.OtherCalls == mutations
                && store.Read() == retained, "A departed dialog dispatched cancellation, recovery or a new purchase.");
        }
        finally
        {
            if (IssuedPageField<int>(page, "_subscribed") != 0) IssuedPageLifecycle(page, "OnDisappearing");
            accept?.Invoke();
            if (pending is not null) await JoinIssuedPageAsync(pending);
            await ui.DrainDispatchedAsyncVoidAsync();
        }
    }

    private static async Task VerifySpecializationSelectionAsync(IssuedPageUiContext ui,
        NativeRewardRuntime runtime, SpecializationReadHost host, bool sameNameSkills = false)
    {
        var owner = host.DisplayOwner ?? throw new InvalidOperationException("Missing displayed owner.");
        var store = new MemoryBackend();
        var journal = new Sr5CareerSpecializationJournal(store, new MemoryBackend(), new MemoryBackend(),
            new Sr5CareerMutationOwnerStore(new MemoryBackend()));
        var service = new DelayedSpecializationRead(runtime.Coordinator.State.ContentRevision)
            { SelectionChoices = true, SameNameChoices = sameNameSkills };
        service.Release.TrySetResult();
        var authority = new Sr5CareerSpecializationDurableCoordinator(service, host, journal, owner, runtime.Id);
        var page = new Sr5CareerSpecializationWizardPage(runtime.Coordinator, authority);
        var navigation = new NavigationPage(new ContentPage());
        await navigation.PushAsync(page, false);
        var window = new Window(navigation);
        using var alerts = new IssuedPageAlerts(page, window);
        T Control<T>(string suffix) where T : Element => IssuedElements(page).OfType<T>()
            .Single(element => element.AutomationId == "sr5-career-specialization-" + suffix);
        var skills = Control<Picker>("skill-picker");
        var options = Control<Picker>("option-picker");
        var custom = Control<Entry>("custom-name");
        var quote = Control<Button>("quote");
        var apply = Control<Button>("apply");
        var review = Control<Label>("review-status");
        var status = Control<Label>("recovery");
        string? catalogStatus = null;
        var expectedSkillLabels = new Dictionary<CharacterCareerSkillIdentity, string>();
        void RequireSameNameChoices()
        {
            Require(skills.Items.Count == expectedSkillLabels.Count, "The same-name skill choices changed count.");
            for (int i = 0; i < service.Catalog!.Skills.Count; i++)
            {
                var skill = service.Catalog.Skills[i];
                Require(expectedSkillLabels.TryGetValue(skill.Identity, out var label)
                    && skills.Items[i] == $"{label} · {skill.TotalBaseRating}",
                    "Same-name skills lost their category or saved-ID number in the picker.");
            }
        }
        void RequireNoReview(string reason) => Require(!apply.IsVisible && !apply.IsEnabled
            && string.IsNullOrEmpty(review.Text) && status.Text == catalogStatus, reason);
        async Task ReviewAsync()
        {
            Require(quote.IsEnabled, "The current specialization must be reviewable.");
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)quote).SendClicked()));
            var command = service.LastPreview ?? throw new InvalidOperationException("Missing specialization preview.");
            var skill = service.Catalog!.Skills[skills.SelectedIndex];
            var selection = options.SelectedIndex == skill.AvailableOptions.Count
                ? new CharacterCareerSkillSpecializationSelection(custom.Text ?? string.Empty, CharacterCareerSkillSpecializationOptionKind.Custom, null)
                : new CharacterCareerSkillSpecializationSelection(skill.AvailableOptions[options.SelectedIndex].Name,
                    skill.AvailableOptions[options.SelectedIndex].Kind, skill.AvailableOptions[options.SelectedIndex].OptionIdentity);
            Require(!string.IsNullOrEmpty(status.Text) && status.Text != catalogStatus,
                "A current cost review must explain how to save it.");
            Require(apply.IsVisible && apply.IsEnabled && command.Request.SkillIdentity == skill.Identity
                && command.Quote.Identity == skill.Identity && command.Request.Selection == selection
                && review.Text.Contains(selection.Name, StringComparison.Ordinal),
                "Review lost the selected skill or structured/custom specialization identity.");
            if (sameNameSkills)
                Require(review.Text.StartsWith(Sr5CareerFlowStrings.Format("{0}: {1}",
                    expectedSkillLabels[skill.Identity], selection.Name) + "\n", StringComparison.Ordinal),
                    "The review lost the selected same-name skill's category or saved-ID number.");
        }
        async Task RefreshAsync()
        {
            var notify = typeof(RunnerSessionCoordinator).GetMethod("NotifyChanged",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
            notify.Invoke(runtime.Coordinator, null);
            await ui.DrainDispatchedAsyncVoidAsync();
        }
        Task? pending = null;
        try
        {
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
            Require(skills.Items.Count == 3 && options.Items.Count == 3 && skills.SelectedIndex == 0,
                "The selection fixture needs structured options and two custom-only skills.");
            if (sameNameSkills)
            {
                var choices = service.Catalog!.Skills;
                expectedSkillLabels.Add(choices[0].Identity, "Sneaking · Physical Active (#2)");
                expectedSkillLabels.Add(choices[1].Identity, "Sneaking · Physical Active (#1)");
                expectedSkillLabels.Add(choices[2].Identity, "Sneaking · Technical Active");
                RequireSameNameChoices();
            }
            catalogStatus = status.Text;
            options.SelectedIndex = 1;
            await ReviewAsync();
            await RefreshAsync();
            Require(options.SelectedIndex == 1 && apply.IsEnabled && service.Previews == 1 && service.Reads == 1,
                "An ordinary refresh changed a structured selection or repeated its preview/read.");
            options.SelectedIndex = 2;
            RequireNoReview("Changing the option retained the previous review.");
            custom.Text = "Alleys";
            await ReviewAsync();
            custom.Text = "Rooftops";
            RequireNoReview("Editing custom text retained the previous review.");
            await ReviewAsync();
            await RefreshAsync();
            Require(options.SelectedIndex == 2 && custom.Text == "Rooftops" && apply.IsEnabled,
                "An ordinary refresh discarded the custom choice or its current review.");
            skills.SelectedIndex = 1;
            Require(options.Items.Count == 1 && options.SelectedIndex == 0 && string.IsNullOrEmpty(custom.Text)
                && custom.IsVisible && !quote.IsEnabled, "A custom name carried from a structured skill to another skill.");
            RequireNoReview("Changing the skill retained the previous review.");
            custom.Text = "Alleys";
            await ReviewAsync();
            skills.SelectedIndex = 2;
            Require(options.Items.Count == 1 && options.SelectedIndex == 0 && string.IsNullOrEmpty(custom.Text)
                && !quote.IsEnabled, "A custom name carried between two skills with no standard options.");
            RequireNoReview("Changing between custom-only skills retained the previous review.");
            custom.Text = "Rooftops";
            await ReviewAsync();
            await RefreshAsync();
            Require(skills.SelectedIndex == 2 && options.SelectedIndex == 0 && custom.Text == "Rooftops" && apply.IsEnabled,
                "An ordinary refresh discarded a custom-only skill selection.");

            foreach (string edit in sameNameSkills
                ? new[] { "skill", "same-category-skill", "option", "custom" }
                : new[] { "skill", "option", "custom" })
            foreach (bool restore in new[] { false, true })
            {
                skills.SelectedIndex = edit == "option" ? 0 : 1;
                options.SelectedIndex = 0;
                custom.Text = edit == "option" ? string.Empty : "Alleys";
                service.PreviewEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
                service.PreviewRelease = new(TaskCreationOptions.RunContinuationsAsynchronously);
                int previews = service.Previews;
                var requestedIdentity = service.Catalog!.Skills[skills.SelectedIndex].Identity;
                pending = ui.BeginAsyncVoid(() => ((IButtonController)quote).SendClicked());
                await service.PreviewEntered.Task.WaitAsync(TimeSpan.FromSeconds(20));
                Require(service.LastPreview is { } preview && preview.Request.SkillIdentity == requestedIdentity
                    && preview.Quote.Identity == requestedIdentity, "The delayed preview received a different saved skill identity.");
                Require(!quote.IsEnabled && !apply.IsEnabled && Control<ActivityIndicator>("loading").IsRunning,
                    "An in-flight preview must disable confirmation and show progress.");
                ((IButtonController)quote).SendClicked();
                // Deliver an edit that was queued before the controls became disabled.
                if (edit is "skill" or "same-category-skill")
                {
                    skills.SelectedIndex = edit == "skill" ? 2 : 0;
                    if (restore) skills.SelectedIndex = 1;
                    options.SelectedIndex = service.Catalog!.Skills[skills.SelectedIndex].AvailableOptions.Count;
                    custom.Text = "Alleys";
                }
                else if (edit == "option")
                {
                    options.SelectedIndex = 1;
                    if (restore) options.SelectedIndex = 0;
                }
                else
                {
                    custom.Text = "Rooftops";
                    if (restore) custom.Text = "Alleys";
                }
                service.PreviewRelease.TrySetResult();
                await JoinIssuedPageAsync(pending);
                pending = null;
                RequireNoReview($"A delayed preview restored the earlier {edit} choice (restored={restore}).");
                // A retired, disabled confirmation must not start another async handler.
                int starts = ui.AsyncVoidStarts;
                ((IButtonController)apply).SendClicked();
                Require(ui.AsyncVoidStarts == starts, "A retired confirmation started another operation after a selection edit.");
                Require(service.Previews == previews + 1 && service.Reads == 1 && service.OtherCalls == 0 && string.IsNullOrEmpty(store.Read()),
                    "An edited preview repeated a read/preview or dispatched/persisted a purchase.");
                service.PreviewEntered = service.PreviewRelease = null;
                await ReviewAsync();
            }
            if (sameNameSkills)
            {
                var identities = service.Catalog!.Skills.Select(skill => skill.Identity).ToArray();
                int previews = service.Previews;
                // Ordinary notifications do not reread the catalog; reopening does.
                IssuedPageLifecycle(page, "OnDisappearing");
                service.ReverseChoices = true;
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                Require(service.Reads == 2 && service.Previews == previews
                    && service.Catalog!.Skills.Select(skill => skill.Identity).SequenceEqual(identities.Reverse()),
                    "Reopening must reread the reordered catalog without previewing a purchase.");
                RequireSameNameChoices();
                RequireNoReview("Reopening retained an earlier same-name skill review.");
                Require(skills.SelectedIndex == 0 && string.IsNullOrEmpty(custom.Text) && !quote.IsEnabled,
                    "Reopening carried the earlier custom selection into the reordered catalog.");
                for (int i = 0; i < skills.Items.Count; i++)
                {
                    skills.SelectedIndex = i;
                    options.SelectedIndex = service.Catalog!.Skills[i].AvailableOptions.Count;
                    custom.Text = "Alleys";
                    await ReviewAsync();
                }
                Require(service.Reads == 2 && service.OtherCalls == 0 && string.IsNullOrEmpty(store.Read()),
                    "Reviewing reordered same-name skills dispatched or persisted a purchase.");
            }
            else
            {
                // A new appearance must be usable even while the old synchronous preview is blocked.
                int previews = service.Previews;
                skills.SelectedIndex = 1;
                custom.Text = "Alleys";
                service.PreviewEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
                var held = service.PreviewRelease = new(TaskCreationOptions.RunContinuationsAsynchronously);
                var unblocked = service.PreviewUnblocked = new(TaskCreationOptions.RunContinuationsAsynchronously);
                try
                {
                    pending = ui.BeginAsyncVoid(() => ((IButtonController)quote).SendClicked());
                    await service.PreviewEntered.Task.WaitAsync(TimeSpan.FromSeconds(20));
                    IssuedPageLifecycle(page, "OnDisappearing");
                    await pending.WaitAsync(TimeSpan.FromSeconds(5));
                    pending = null;
                    service.PreviewEntered = service.PreviewRelease = null;
                    service.PreviewUnblocked = null;
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                    RequireNoReview("Reopening restored a preview from the previous appearance.");
                    skills.SelectedIndex = 2;
                    custom.Text = "Rooftops";
                    await ReviewAsync();
                    string currentReview = review.Text;
                    Require(!unblocked.Task.IsCompleted && service.Previews == previews + 2 && service.Reads == 2,
                        "The previous preview blocked the new appearance or caused an extra read.");
                    held.TrySetResult();
                    Require(await unblocked.Task.WaitAsync(TimeSpan.FromSeconds(5)),
                        "The old preview must exit its wait by explicit release, not timeout.");
                    await ui.DrainDispatchedAsyncVoidAsync();
                    Require(apply.IsEnabled && review.Text == currentReview && custom.Text == "Rooftops"
                        && service.OtherCalls == 0 && string.IsNullOrEmpty(store.Read()),
                        "A retired preview replaced the current review or persisted a purchase.");
                    Console.WriteLine("PASS specialization reopens and reviews a new choice while an earlier preview is held.");
                }
                finally { held.TrySetResult(); }
            }
        }
        finally
        {
            service.PreviewRelease?.TrySetResult();
            if (pending is not null) await JoinIssuedPageAsync(pending);
            if (IssuedPageField<int>(page, "_subscribed") != 0) IssuedPageLifecycle(page, "OnDisappearing");
            await ui.DrainDispatchedAsyncVoidAsync();
        }
        Console.WriteLine(sameNameSkills
            ? "PASS same-name specialization skills retain category/saved-ID labels and exact preview identity after reorder; edited delayed previews cannot save."
            : "PASS specialization skill changes clear custom names; refresh preserves choices; completed and delayed previews retire on edits.");
    }

    private static async Task VerifySpecializationLegacyAbandonAsync(NativeRewardRuntime runtime,
        SpecializationReadHost host, DelayedSpecializationRead service)
    {
        var binding = host.Binding;
        var owner = host.DisplayOwner ?? throw new InvalidOperationException("Missing displayed owner.");
        // Keep the older clean revision positive so it reaches the journal's revision check.
        long reviewedRevision = binding.ContentRevision + 1;
        Require(CharacterCareerSkillSpecializationRules.TryCreateQuote(service.Catalog!.Skills.Single(), out var quote)
            && quote.CanAdd, "The legacy review fixture needs an available quote.");
        Require(CharacterCareerSkillSpecializationRules.TryPlanAdd(quote, quote.CharacterRevision, quote.SourceRevision,
            quote.RuleDigest, quote.LogicalRevision, confirmed: true, Guid.NewGuid(), Guid.NewGuid(),
            new DateTime(2026, 12, 19, 9, 0, 0), out var plan), "The legacy review fixture needs an exact plan.");
        var reviewed = Sr5CareerSpecializationCheckpoint.FromDraft(new(host.LocalOwnerId, runtime.Id,
            reviewedRevision, quote, plan));
        var legacy = new MemoryBackend();
        var legacyStore = new Sr5CareerSpecializationCheckpointStore(legacy);
        string directory = Path.Combine(runtime.StateDirectory, "specialization-legacy-review");
        Directory.CreateDirectory(directory);
        int reads = service.Reads, lookups = service.Lookups;
        try
        {
            string ambiguous = "{\"Phase\":" + (int)Sr5CareerCheckpointPhase.Applying + ","
                + System.Text.Json.JsonSerializer.Serialize(reviewed)[1..];
            legacy.Write(ambiguous);
            var invalid = new Sr5CareerSpecializationJournal(new MemoryBackend(), new MemoryBackend(),
                legacy, new Sr5CareerMutationOwnerStore(new MemoryBackend()));
            Require(!invalid.TryReadLegacy(out var parsed) && parsed is null && legacy.Read() == ambiguous,
                "A duplicate phase exposed an ambiguous legacy review for discard.");
            foreach (string scenario in new[] { "same", "newer", "runner", "owner", "display-owner", "dirty",
                "unsaved", "save-behind", "older", "error", "reviewed-again", "applying", "different-checkpoint",
                "primary", "witness", "mutation", "departed" })
            {
                var checkpoint = scenario switch
                {
                    "reviewed-again" => reviewed with { Version = 3 },
                    "applying" => reviewed with { Version = 2, Phase = Sr5CareerCheckpointPhase.Applying },
                    _ => reviewed
                };
                Require(checkpoint.IsStructurallyValid(), $"Invalid legacy fixture for {scenario}.");
                string payload = System.Text.Json.JsonSerializer.Serialize(checkpoint);
                legacy.Write(payload);
                var current = binding with { ContentRevision = reviewedRevision + 1, SavedRevision = reviewedRevision + 1 };
                current = scenario switch
                {
                    "same" => current with { ContentRevision = reviewedRevision, SavedRevision = reviewedRevision },
                    "runner" => current with { WorkspaceId = new CharacterWorkspaceId("different-specialist") },
                    "dirty" => current with { IsDirty = true },
                    "unsaved" => current with { SavedRevision = 0 },
                    "save-behind" => current with { SavedRevision = reviewedRevision },
                    "older" => current with { ContentRevision = reviewedRevision - 1, SavedRevision = reviewedRevision - 1 },
                    "error" => current with { Error = "Runner could not be saved." },
                    _ => current
                };
                var currentHost = new SpecializationReadHost(runtime.Coordinator)
                {
                    BindingOverride = current,
                    LocalOwnerId = scenario == "owner" ? Guid.NewGuid() : host.LocalOwnerId,
                    OtherOwner = scenario == "display-owner"
                };
                var primary = new SpecializationFileBackend(directory, scenario + ".command.json");
                var witness = new SpecializationFileBackend(directory, scenario + ".witness.json");
                var mutation = new MemoryBackend();
                if (scenario == "primary") primary.Write("unreadable pending record");
                if (scenario == "witness") witness.Write("earlier purchase witness");
                if (scenario == "mutation") mutation.Write("unreadable mutation owner");
                string primaryBefore = primary.Read(), witnessBefore = witness.Read(), mutationBefore = mutation.Read();
                var journal = new Sr5CareerSpecializationJournal(primary, witness, legacy,
                    new Sr5CareerMutationOwnerStore(mutation));
                var authority = new Sr5CareerSpecializationDurableCoordinator(service, currentHost, journal, owner, runtime.Id);
                Require(legacyStore.TryRead(out var stored, out var blocker) && stored == checkpoint, blocker);
                Require(!journal.TryRead(out _, out _) && journal.TryReadLegacy(out var pending) && pending == checkpoint
                    && legacy.Read() == payload, $"Reading {scenario} abandoned or changed the legacy record.");
                var expected = scenario == "different-checkpoint"
                    ? Sr5CareerSpecializationCheckpoint.FromDraft(reviewed.Draft with { ExpectedContentRevision = reviewedRevision + 1 })
                    : checkpoint;
                bool abandoned = await authority.AbandonLegacyReviewAsync(expected, () => scenario != "departed");
                bool allowed = scenario is "same" or "newer";
                Require(abandoned == allowed, $"Unexpected legacy review abandonment for {scenario}.");
                if (allowed)
                {
                    Require(journal.TryRead(out var entry, out blocker) && entry is null, blocker);
                    Require(!await authority.AbandonLegacyReviewAsync(expected, () => true),
                        "An abandoned legacy review was accepted a second time.");
                }
                Require(legacy.Read() == (allowed ? string.Empty : payload) && primary.Read() == primaryBefore
                    && witness.Read() == witnessBefore && mutation.Read() == mutationBefore,
                    $"Abandoning {scenario} changed protected custody or synthesized a purchase record.");
                Require(service.Reads == reads && service.Lookups == lookups && service.OtherCalls == 0,
                    $"Abandoning {scenario} dispatched a specialization operation or replay.");
            }
        }
        finally { legacy.Remove(); }
        Require(runtime.Coordinator.State.ContentRevision == binding.ContentRevision
            && runtime.Coordinator.State.SavedRevision == binding.SavedRevision && !runtime.Coordinator.State.IsDirty,
            "Abandoning a legacy review changed the saved runner.");
        Console.WriteLine("PASS legacy specialization review abandonment on same/newer saved revisions; unsafe records retained without replay.");
    }

    private sealed class SpecializationReadHost(RunnerSessionCoordinator coordinator) : ISpecializationNativeHost
    {
        public long RunnerSelectionGeneration => coordinator.RunnerSelectionGeneration;
        internal Action? AfterAcquire;
        internal Sr5CareerRunnerBinding? BindingOverride;
        public Sr5CareerRunnerBinding Binding => BindingOverride ?? (new RunnerSessionSr5CareerSpecializationPresenter(coordinator).Binding with
            { WorkspaceId = OtherRunner ? new CharacterWorkspaceId("different-specialist") : coordinator.State.WorkspaceId });
        public Guid LocalOwnerId { get; init; } = Guid.NewGuid();
        internal bool OtherOwner;
        internal bool OtherRunner;
        internal bool Recovering;
        internal Func<CancellationToken, Task>? RefreshSaved;
        public OwnerContextStamp? DisplayOwner => OtherOwner ? null : coordinator.State.DisplayOwnerContext;
        public bool TryAcquire(OwnerContextStamp expected, CharacterWorkspaceId workspace, out IDisposable? lease)
        {
            bool current = coordinator.TryAcquireDamageJournalOwner(expected, workspace, out var acquired);
            lease = acquired;
            if (current) AfterAcquire?.Invoke();
            return current;
        }
        public Task RefreshAsync(CharacterWorkspaceId workspace, OwnerContextStamp owner, long selection, CancellationToken token)
            => selection != RunnerSelectionGeneration ? throw new InvalidOperationException("Stale specialization refresh.")
                : owner == DisplayOwner && workspace == Binding.WorkspaceId && RefreshSaved is { } refresh ? refresh(token)
                : Recovering && owner == DisplayOwner && workspace == Binding.WorkspaceId ? Task.CompletedTask
                : throw new InvalidOperationException("Reading choices cannot refresh a committed purchase.");
    }

    // Only delays or drops delivery; every catalog, quote, commit and receipt comes from Core.
    private sealed class CoreSpecializationRecoveryProbe(ICharacterCareerSpecializationService inner)
        : ICharacterCareerSpecializationService
    {
        internal int Reads, Previews, Confirms, Commits, Lookups, Cancellations, FailNextLookup;
        internal bool LoseCommitResponse = true;
        internal CharacterCareerSpecializationCatalog? Catalog;
        internal CharacterCareerSpecializationCommand? LastPreview;
        internal CharacterCareerSpecializationResult? Committed, LastLookup;
        internal TaskCompletionSource? ReadEntered, ReadRelease, CommitEntered, CommitRelease, LookupEntered, LookupRelease;

        private static void Delay(TaskCompletionSource? entered, TaskCompletionSource? release)
        {
            entered?.TrySetResult();
            if (release is not null && !release.Task.Wait(TimeSpan.FromSeconds(30)))
                throw new TimeoutException("The specialization delivery gate was not released.");
        }
        public CharacterCareerSpecializationReadResult Read(OwnerContextStamp owner, CharacterWorkspaceId workspace)
        {
            Interlocked.Increment(ref Reads);
            var result = inner.Read(owner, workspace);
            Catalog = result.Catalog;
            Delay(ReadEntered, ReadRelease);
            return result;
        }
        public CharacterCareerSpecializationPreviewResult Preview(OwnerContextStamp owner,
            CharacterCareerSpecializationBinding displayed, CharacterCareerSpecializationRequest request)
        {
            Interlocked.Increment(ref Previews);
            var result = inner.Preview(owner, displayed, request);
            LastPreview = result.Command;
            return result;
        }
        public CharacterCareerSpecializationCommand Confirm(CharacterCareerSpecializationCommand preview)
        {
            Interlocked.Increment(ref Confirms);
            return inner.Confirm(preview);
        }
        public CharacterCareerSpecializationResult Commit(OwnerContextStamp owner, CharacterCareerSpecializationCommand command,
            CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref Commits);
            var result = inner.Commit(owner, command, cancellationToken);
            Committed = result;
            Delay(CommitEntered, CommitRelease);
            if (LoseCommitResponse) throw new IOException("Injected loss of an already saved specialization response.");
            return result;
        }
        public CharacterCareerSpecializationResult Lookup(OwnerContextStamp owner, string originalOwnerId, bool trustedLocalOwner,
            CharacterWorkspaceId workspace, Guid operationId, string commandDigest, string incarnationId, string slotGeneration)
        {
            Interlocked.Increment(ref Lookups);
            var result = inner.Lookup(owner, originalOwnerId, trustedLocalOwner, workspace, operationId,
                commandDigest, incarnationId, slotGeneration);
            LastLookup = result;
            if (Interlocked.Exchange(ref FailNextLookup, 0) != 0)
                throw new IOException("Injected loss of the first original-operation lookup response.");
            Delay(LookupEntered, LookupRelease);
            return result;
        }
        public CharacterCareerSpecializationResult CancelUnadmittedOriginal(OwnerContextStamp currentOwner,
            CharacterCareerSpecializationCommand originalCommand, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref Cancellations);
            return inner.CancelUnadmittedOriginal(currentOwner, originalCommand, cancellationToken);
        }
    }

    private sealed class DelayedSpecializationRead(long revision) : ICharacterCareerSpecializationService
    {
        internal readonly TaskCompletionSource Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal int Reads;
        internal int OtherCalls;
        internal CharacterCareerSpecializationCatalog? Catalog;
        internal bool SelectionChoices;
        internal bool SameNameChoices, ReverseChoices;
        internal int Previews;
        internal CharacterCareerSpecializationCommand? LastPreview;
        internal TaskCompletionSource? PreviewEntered, PreviewRelease;
        internal readonly TaskCompletionSource<bool> ReadUnblocked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource<bool>? PreviewUnblocked;

        public CharacterCareerSpecializationReadResult Read(OwnerContextStamp owner, CharacterWorkspaceId workspace)
        {
            if (Interlocked.Increment(ref Reads) == 1 && !SelectionChoices)
                return new(CharacterCareerSpecializationOutcome.Unavailable);
            Entered.TrySetResult();
            bool released = Release.Task.Wait(TimeSpan.FromSeconds(30));
            ReadUnblocked.TrySetResult(released);
            if (!released) throw new TimeoutException();
            string digest = new('a', 64), generation = Guid.NewGuid().ToString("N");
            var binding = new CharacterCareerSpecializationBinding(owner.Owner.NormalizedValue, owner.Owner.IsLocalSingleUser,
                workspace, revision, revision, digest, digest, digest, digest, generation, generation)
                { OwnerAuthorityInstanceId = owner.AuthorityInstanceId, OwnerTransitionRevision = owner.TransitionRevision };
            var option = new CharacterCareerSkillSpecializationOption(OptionIdentity: new string('b', CharacterCareerSkillSpecializationRules.RevisionHexLength), Name: "Urban",
                Kind: CharacterCareerSkillSpecializationOptionKind.SourceCatalog, SourceAnchor: "skills.xml:sneaking:urban");
            var skill = new CharacterCareerSkillSpecializationInput(
                new(Guid.NewGuid(), Guid.NewGuid(), CharacterCareerSkillKind.Active),
                Created: true, Enabled: true, IsExoticSkill: false, KarmaUnlocked: true, AllowUpgrade: true,
                IsNativeLanguage: false, SkillName: "Sneaking", SkillCategory: "Physical Active", DictionaryKey: "Sneaking",
                SkillGroup: "Stealth", TotalBaseRating: 4, ExistingSpecializationCount: 0, AvailableKarma: 20,
                EnabledSkillGroupMemberCount: 2, SkillSpecializationsBlocked: false, SkillCategorySpecializationsBlocked: false,
                new CharacterCareerSkillSpecializationSettings(7, 3, true), Modifiers: [], AvailableOptions: [option],
                new(option.Name, option.Kind, option.OptionIdentity), "character", "source", "rule");
            Catalog = SelectionChoices ? new(binding,
                [skill with { AvailableOptions = [option, option with { Name = "Rooftops",
                    OptionIdentity = new string('c', CharacterCareerSkillSpecializationRules.RevisionHexLength),
                    SourceAnchor = "skills.xml:sneaking:rooftops" }] },
                 skill with { Identity = new(Guid.NewGuid(), Guid.NewGuid(), CharacterCareerSkillKind.Active),
                     SkillName = "Tracking", DictionaryKey = "Tracking", AvailableOptions = [] },
                 skill with { Identity = new(Guid.NewGuid(), Guid.NewGuid(), CharacterCareerSkillKind.Active),
                     SkillName = "Survival", DictionaryKey = "Survival", AvailableOptions = [] }], 0)
                : new(binding, [skill], 0);
            if (SameNameChoices)
            {
                // Deliberately put the higher saved ID first; numbering must not follow catalog order.
                Guid[] savedIds = [Guid.Parse("10000000-0000-0000-0000-000000000002"),
                    Guid.Parse("10000000-0000-0000-0000-000000000001"),
                    Guid.Parse("10000000-0000-0000-0000-000000000003")];
                var sourceId = Guid.Parse("20000000-0000-0000-0000-000000000001");
                var choices = Catalog.Skills.Select((input, i) => input with
                {
                    Identity = new(savedIds[i], sourceId, CharacterCareerSkillKind.Active),
                    SkillName = "Sneaking", DictionaryKey = "Sneaking",
                    SkillCategory = i == 2 ? "Technical Active" : "Physical Active"
                }).ToArray();
                Catalog = new(binding, ReverseChoices ? choices.Reverse().ToArray() : choices, 0);
            }
            return new(CharacterCareerSpecializationOutcome.Available, Catalog);
        }

        private Exception Unexpected()
        {
            Interlocked.Increment(ref OtherCalls);
            return new InvalidOperationException("Unexpected specialization operation.");
        }
        public CharacterCareerSpecializationPreviewResult Preview(OwnerContextStamp owner, CharacterCareerSpecializationBinding displayed,
            CharacterCareerSpecializationRequest request)
        {
            if (!SelectionChoices) throw Unexpected();
            Interlocked.Increment(ref Previews);
            var skill = Catalog!.Skills.Single(input => input.Identity == request.SkillIdentity) with { Selection = request.Selection };
            Require(CharacterCareerSkillSpecializationRules.TryCreateQuote(skill, out var quote) && quote.CanAdd,
                "The selection fixture needs an available quote.");
            var command = new CharacterCareerSpecializationCommand(request, displayed, quote);
            LastPreview = command;
            var release = PreviewRelease;
            var unblocked = PreviewUnblocked;
            PreviewEntered?.TrySetResult();
            if (release is not null)
            {
                bool released = release.Task.Wait(TimeSpan.FromSeconds(30));
                unblocked?.TrySetResult(released);
                if (!released) throw new TimeoutException();
            }
            return new(CharacterCareerSpecializationOutcome.Available, command);
        }
        public CharacterCareerSpecializationCommand Confirm(CharacterCareerSpecializationCommand preview) => throw Unexpected();
        public CharacterCareerSpecializationResult Commit(OwnerContextStamp owner, CharacterCareerSpecializationCommand command,
            CancellationToken cancellationToken = default) => throw Unexpected();
        public CharacterCareerSpecializationResult CancelUnadmittedOriginal(OwnerContextStamp currentOwner,
            CharacterCareerSpecializationCommand originalCommand, CancellationToken cancellationToken = default) => throw Unexpected();
        internal SpecializationJournalEntry? Expected;
        internal CharacterCareerSpecializationResult? Result;
        internal TaskCompletionSource? LookupEntered, LookupRelease;
        internal int Lookups;
        public CharacterCareerSpecializationResult Lookup(OwnerContextStamp owner, string originalOwnerId, bool trustedLocalOwner,
            CharacterWorkspaceId workspace, Guid operationId, string commandDigest, string incarnationId, string slotGeneration)
        {
            if (Expected is not { } entry) throw Unexpected();
            var command = entry.Command;
            var binding = command.Binding;
            if (operationId != command.Request.OperationId || commandDigest != entry.CommandDigest
                || workspace != binding.WorkspaceId || incarnationId != binding.IncarnationId
                || slotGeneration != binding.SlotGeneration || originalOwnerId != binding.OwnerId
                || trustedLocalOwner != binding.TrustedLocalOwner || !CharacterCareerSpecializationTransaction.MatchesOwner(owner.Owner, binding))
                throw Unexpected();
            Interlocked.Increment(ref Lookups);
            LookupEntered?.TrySetResult();
            if (LookupRelease is { } release && !release.Task.Wait(TimeSpan.FromSeconds(30))) throw new TimeoutException();
            if (Result is { } result) return result;
            var receipt = CharacterCareerSpecializationTransaction.Seal(command, CharacterCareerSpecializationOutcome.Applied,
                binding.ContentRevision + 1, "saved-runner");
            return new(CharacterCareerSpecializationOutcome.Recorded, receipt, receipt.CommittedRevision,
                Original: CharacterCareerSpecializationTransaction.Original(receipt));
        }
    }
}
