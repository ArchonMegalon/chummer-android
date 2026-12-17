using System.IO.Compression;
using System.Reflection;
using Chummer.Application.Owners;
using Chummer.Contracts.Workspaces;
using Microsoft.Maui.Controls;
using System.Text.Json;
using Chummer.Android.Native;
using Chummer.Application.Characters;
using Chummer.Application.LifeModules;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Characters;
using Chummer.Contracts.LifeModules;
using Chummer.Contracts.Owners;
using Chummer.Infrastructure.Workspaces;
using Chummer.Presentation.OriginBooks;
using Microsoft.Extensions.DependencyInjection;

internal static partial class AfterRunAuthorityHarness
{
    internal static async Task RunLocalRunnerAdoptionAsync(string contentRoot)
    {
        await RunLocalAdoptionRecoveryDisplayAsync(contentRoot);
        await RunOpeningStoryAfterLocalAdoptionAsync(contentRoot);
        await RunLocalAdoptionMetadataReviewAsync(contentRoot);
        await RunLocalAdoptionFrozenRulesUnsupportedAsync(contentRoot);
        await RunLocalAdoptionPageDepartureAsync(contentRoot);
        await RunLocalAdoptionCommittedDepartureAsync(contentRoot);
        foreach (bool partial in new[] { false, true })
        {
            var owners = new ControlledLinkedOwner();
            owners.Set(OwnerScope.LocalSingleUser);
            await using var runtime = new NativeRewardRuntime(contentRoot, creationBootstrap: true,
                productionCreationOverview: true, linkedOwners: owners,
                lifeCompletionDecorator: actual => actual, lifeModuleInputDrafts: true, localRunnerAdoption: true);
            await runtime.Coordinator.InitializeAsync();
            await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
            await runtime.Coordinator.CreateRunnerAsync();
            await runtime.Presenter.UpdateDialogFieldAsync("newCharacterName", "Local book traveller", default);
            await runtime.Presenter.UpdateDialogFieldAsync("newCharacterBuildMethod", CharacterCreationBuildMethods.LifeModules, default);
            await runtime.Coordinator.ExecuteDialogActionAsync("create_character");
            var id = runtime.Coordinator.State.WorkspaceId!.Value;
            await Task.Run(() => SeedNativeLifeStory(runtime, id, stopAfterDecisions: 2));
            await runtime.Presenter.LoadAsync(id, default);
            var store = new FileWorkspaceStore(runtime.StateDirectory);
            var before = store.Get(id).Value!;
            var origin = runtime.Services.GetRequiredService<IOwnerBoundLifeModuleOriginService>();
            var local = origin.Start(owners.Capture(), id.Value).Value
                ?? throw new InvalidOperationException("Local story fixture cannot resume.");
            var timeline = new FileOriginDossierDraftTimelineStore(runtime.StateDirectory);
            await timeline.SaveAsync(local);
            var readings = new OriginBookReadingStore(runtime.StateDirectory);
            var empty = readings.Load(OwnerScope.LocalSingleUser.NormalizedValue, id.Value);
            var profile = readings.Save(empty, empty with
            {
                StoryProfile = new(Gender: "female", Pronouns: "she/her", Tone: "hopeful")
            }, () => true, default);
            var retained = (await runtime.Coordinator.LoadRetainedOriginBookAsync(default, () => true))!;
            var chapter = retained.Chapters.Last();
            string prose = string.Join("\n\n", Enumerable.Range(1, 30).Select(i => $"Full retained paragraph {i}. Mira returned to Denver. 🌧️"));
            var source = retained.AuthoringSource(chapter);
            string requestId = Chummer.Run.Contracts.Community.OriginChapterSourceIdentity.RequestId(source);
            var draft = OriginBookProseDraft.Create(chapter, retained.Locale, requestId, new string('d', 64), prose);
            var edition = readings.Save(profile, profile with
            {
                Chapters = [new(chapter.ChapterId, draft, null) { AuthoringSource = source }]
            }, () => true, default);
            retained = (await runtime.Coordinator.LoadRetainedOriginBookAsync(default, () => true))!;
            Require(Chummer.Run.Contracts.Community.OriginChapterSourceIdentity.RequestId(retained.AuthoringSource(chapter)) == requestId,
                "The local fixture changed story preferences after its authoring request.");
            byte[] png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+ip1sAAAAASUVORK5CYII=");
            var scenes = new OriginBookSceneStore(runtime.StateDirectory);
            var picture = scenes.Save(scenes.Load(empty.Owner, id.Value), new(empty.Owner, id.Value,
                [OriginBookScene.ForChapter(retained, chapter, "Returning home", png)]), () => true, default);
            var inputs = new LifeModuleCompletionDraftStore(runtime.StateDirectory);
            var foundation = runtime.Services.GetRequiredService<ICharacterCreationFoundationService>().Load(new(id)).Value!;
            var input = new CharacterCreationFoundationFinalizationPreviewRequest(foundation.Binding, 0, "")
                { KarmaResourceInvestment = 12 };
            await inputs.SaveAsync(empty.Owner, input, default);

            Require(!runtime.Coordinator.CanAdoptLocalRunner, "Unlinked mode offered an account transfer.");
            owners.Set(ContactsOwnerA);
            await runtime.Coordinator.RetryLocalRunnerAdoptionsAsync();
            Require(store.Get(id).Success && !store.Get(ContactsOwnerA, id).Success,
                "Account initialization automatically claimed the local runner.");
            Require(runtime.Coordinator.State.Error is null && runtime.Coordinator.State.OpenWorkspaces.Count == 0,
                "A previous owner's selected-runner preference broke the empty account roster: " + runtime.Coordinator.State.Error);
            Require(runtime.Coordinator.CanAdoptLocalRunner,
                $"Account adoption unavailable: pending={runtime.Coordinator.HasPendingLocalRunnerAdoption}; "
                + $"owner={owners.Capture()}; overview={runtime.Coordinator.State.Session.OwnerContext}; "
                + $"shell={runtime.Shell.State.OwnerContext}; error={runtime.Coordinator.State.Error}; "
                + $"shellError={runtime.Shell.State.Error}; notice={runtime.Coordinator.Notice}");
            var candidate = (await runtime.Coordinator.ListLocalRunnerCandidatesAsync(default)).Single(c => c.WorkspaceId == id);
            var character = System.Xml.Linq.XDocument.Parse(before.Document.Content).Root!;
            string? expectedName = (string?)character.Element("alias");
            if (string.IsNullOrWhiteSpace(expectedName)) expectedName = (string?)character.Element("name");
            Require(!string.IsNullOrWhiteSpace(expectedName) && candidate.Name == expectedName && candidate.Name != id.Value,
                "Local runner list did not use the retained character's name or alias.");
            var review = await runtime.Coordinator.ReviewLocalRunnerAdoptionAsync(candidate)
                ?? throw new InvalidOperationException("The native adoption review is unavailable.");
            var abandonedJournal = review.Journal;
            Require(!await runtime.Coordinator.ConfirmLocalRunnerAdoptionAsync(review, false)
                && store.Get(id).Success, "Canceled review moved local data.");
            owners.Set(ContactsOwnerB); owners.Set(ContactsOwnerA);
            Require(!await runtime.Coordinator.ConfirmLocalRunnerAdoptionAsync(review, true) && store.Get(id).Success,
                "Owner A-B-A revived the transfer review.");
            await runtime.Coordinator.RetryLocalRunnerAdoptionsAsync();
            candidate = (await runtime.Coordinator.ListLocalRunnerCandidatesAsync(default)).Single(c => c.WorkspaceId == id);
            review = (await runtime.Coordinator.ReviewLocalRunnerAdoptionAsync(candidate))!;
            // Simulate process death after writing an older intention but before
            // its Core claim. A later, separately reviewed transfer must not leave
            // startup stuck on this superseded, never-admitted operation.
            string abandonedDirectory = Path.Combine(runtime.StateDirectory, "local-runner-book-adoptions",
                OriginAdoptionFiles.Digest(abandonedJournal.Owner));
            Directory.CreateDirectory(abandonedDirectory);
            OriginAdoptionFiles.CommitNewOrExact(Path.Combine(abandonedDirectory, abandonedJournal.Operation.ToString("N") + ".json"),
                JsonSerializer.SerializeToUtf8Bytes(abandonedJournal), () => true, default);
            Require(await runtime.LocalAdoption!.RecoverPendingAsync(owners.Capture()) && store.Get(id).Success,
                "An intention without a durable Core claim changed local ownership.");
            if (partial)
            {
                // Exact durable cut: the intention, real Core claim and first
                // private file exist; the process ended before the other files.
                var journal = review.Journal;
                string directory = Path.Combine(runtime.StateDirectory, "local-runner-book-adoptions", OriginAdoptionFiles.Digest(journal.Owner));
                Directory.CreateDirectory(directory);
                OriginAdoptionFiles.CommitNewOrExact(Path.Combine(directory, journal.Operation.ToString("N") + ".json"),
                    JsonSerializer.SerializeToUtf8Bytes(journal), () => true, default);
                // The real issuer must perform the claim. It has already issued
                // this review inside the Android service; no receipt is forged.
                var core = (WorkspaceLocalAdoptionService)typeof(AndroidLocalRunnerAdoptionService)
                    .GetField("_core", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                    .GetValue(runtime.LocalAdoption)!;
                Require(core.Confirm(owners.Capture(), review.Core, true).Outcome == WorkspaceLocalAdoptionOutcome.Applied,
                    "Partial placement fixture failed to commit its actual Core claim.");
                readings.AdoptLocalEdition(journal.Owner, id.Value, edition.Digest, () => true, default);
                // A real Core claim with mismatched private-book evidence remains
                // blocked and is distinguishable from an unreadable journal.
                string journalPath = Path.Combine(directory, journal.Operation.ToString("N") + ".json");
                byte[] originalJournal = File.ReadAllBytes(journalPath);
                File.WriteAllBytes(journalPath,
                    JsonSerializer.SerializeToUtf8Bytes(journal with { ReadingDigest = new string('0', 64) }));
                Require(await runtime.LocalAdoption!.RecoverPendingStateAsync(owners.Capture())
                    == NativeLocalRunnerAdoptionRecoveryState.PendingTransfer
                    && !await runtime.LocalAdoption.RecoverPendingAsync(owners.Capture()),
                    "An unfinished claimed move lost its pending evidence or passed the recovery gate.");
                await runtime.Coordinator.RetryLocalRunnerAdoptionsAsync();
                Require(runtime.Coordinator.HasPendingLocalRunnerAdoption
                    && runtime.Coordinator.LocalRunnerAdoptionRecoveryState == NativeLocalRunnerAdoptionRecoveryState.PendingTransfer
                    && !runtime.Coordinator.CanAdoptLocalRunner && !runtime.Coordinator.CanExportPortableRunner,
                    "A real unfinished move was not actionable and blocked before roster/export admission.");
                owners.Set(ContactsOwnerB);
                Require(runtime.Coordinator.HasPendingLocalRunnerAdoption
                    && runtime.Coordinator.LocalRunnerAdoptionRecoveryState == NativeLocalRunnerAdoptionRecoveryState.Unavailable,
                    "The old owner's unfinished move was presented as evidence for another owner.");
                owners.Set(ContactsOwnerA);
                Require(runtime.Coordinator.LocalRunnerAdoptionRecoveryState == NativeLocalRunnerAdoptionRecoveryState.Unavailable,
                    "A-B-A revived old transfer evidence without a fresh recovery read.");
                await runtime.Coordinator.RetryLocalRunnerAdoptionsAsync();
                Require(runtime.Coordinator.LocalRunnerAdoptionRecoveryState == NativeLocalRunnerAdoptionRecoveryState.PendingTransfer,
                    "A fresh owner-bound read did not restore real unfinished-move evidence.");
                // Restore only the test's deliberately changed journal bytes.
                File.WriteAllBytes(journalPath, originalJournal);
                var cold = new AndroidLocalRunnerAdoptionService(runtime.StateDirectory, store, owners, origin,
                    new(runtime.StateDirectory), new(runtime.StateDirectory), new(runtime.StateDirectory), new(runtime.StateDirectory),
                    runtime.Services.GetRequiredService<ICharacterFileQueries>());
                Require(await cold.RecoverPendingAsync(owners.Capture()), "Cold partial book placement did not recover.");
                await runtime.Coordinator.RetryLocalRunnerAdoptionsAsync();
                Require(!runtime.Coordinator.HasPendingLocalRunnerAdoption
                    && runtime.Coordinator.LocalRunnerAdoptionRecoveryState == NativeLocalRunnerAdoptionRecoveryState.None,
                    "A recovered move retained the transfer indicator.");
                Require(runtime.Coordinator.State.OpenWorkspaces.Any(item => item.Id == id),
                    $"Recovered runner missing from refreshed roster: core={store.Get(ContactsOwnerA, id).Success}; "
                    + $"overview={runtime.Coordinator.State.OpenWorkspaces.Count}; shell={runtime.Shell.State.OpenWorkspaces.Count}; "
                    + $"pending={runtime.Coordinator.HasPendingLocalRunnerAdoption}; error={runtime.Coordinator.State.Error}");
                var row = runtime.Coordinator.State.OpenWorkspaces.Single(item => item.Id == id);
                Require(await runtime.Coordinator.SwitchWorkspaceAsync(row) is not null, "Recovered runner cannot be opened.");
            }
            else
                Require(await runtime.Coordinator.ConfirmLocalRunnerAdoptionAsync(review, true),
                    "Native transfer did not activate the real account workspace: " + runtime.Coordinator.Notice
                    + $"; error={runtime.Coordinator.State.Error}; workspace={runtime.Coordinator.State.WorkspaceId}; "
                    + $"session={runtime.Coordinator.State.Session.ActiveWorkspaceId}; count={runtime.Coordinator.State.OpenWorkspaces.Count}");

            Require(!store.Get(id).Success && !store.Get(ContactsOwnerB, id).Success,
                "Adoption exposed a second or foreign runner.");
            var after = store.Get(ContactsOwnerA, id).Value!;
            Require(before.ContentRevision == after.ContentRevision && before.SavedRevision == after.SavedRevision
                && JsonSerializer.Serialize(before.Document) == JsonSerializer.Serialize(after.Document),
                "Native adoption recreated the runner or rewrote its rules/history.");
            var rebound = await timeline.LoadAsync(ContactsOwnerA.NormalizedValue, id.Value);
            Require(rebound is not null && origin.Restore(owners.Capture(), rebound).Value is not null
                && JsonSerializer.Serialize(rebound.Projection) == JsonSerializer.Serialize(local.Projection),
                "Native adoption lost the exact Core story timeline.");
            var continued = await runtime.Coordinator.OpenSr5LifeModuleOriginAsync();
            Require(continued.Outcome == LifeModuleOriginDossierOutcomes.Success && continued.State is not null,
                "The adopted runner cannot continue its story: " + string.Join(", ", continued.Blockers));
            Require(continued.State!.OwnerId == ContactsOwnerA.NormalizedValue
                && continued.State.BoundTurnSeedDigest == rebound!.Projection.CurrentTurn.SeedDigest,
                "The continued story changed custody or its original narrative identity.");
            var freshPhone = new OriginDossierLifeModulePhoneRuntime(origin,
                new FileOriginDossierDraftTimelineStore(runtime.StateDirectory));
            var reopened = await freshPhone.OpenAsync(owners.Capture(), id.Value);
            Require(reopened.IsSuccess && reopened.StoryCheckpoint?.CheckpointDigest == rebound!.CheckpointDigest,
                "Cold adopted-story projection did not retain the exact checkpoint.");
            Require(OriginAdoptionFiles.Digest(inputs.ReadForAdoption(ContactsOwnerA.NormalizedValue, id))
                == OriginAdoptionFiles.Digest(input), "Native adoption lost unfinished completion inputs.");
            var book = await runtime.Coordinator.LoadRetainedOriginBookAsync(default, () => true)
                ?? throw new InvalidOperationException("The adopted book cannot be read.");
            Require(book.ChapterText(chapter) == prose && book.Readings!.StoryProfile == edition.StoryProfile
                && Chummer.Run.Contracts.Community.OriginChapterSourceIdentity.RequestId(book.AuthoringSource(chapter)) == requestId,
                "The real account reader lost full prose, preferences or its original provider identity.");
            Require(scenes.Load(ContactsOwnerA.NormalizedValue, id.Value).Digest
                == new OriginBookScenes(ContactsOwnerA.NormalizedValue, id.Value, picture.Scenes).Digest,
                "Account illustrations differ from the originals.");
            using var epub = new ZipArchive(new MemoryStream(OriginBookEpub.Create(book, AndroidSurfaceStrings.Resolve("en-US"))), ZipArchiveMode.Read);
            Require(epub.Entries.Any(entry => entry.FullName.EndsWith(".png", StringComparison.Ordinal)),
                "The real account EPUB omitted retained illustrations.");
            Require(await runtime.LocalAdoption!.RecoverPendingAsync(owners.Capture())
                && (await runtime.Coordinator.ListLocalRunnerCandidatesAsync(default)).All(c => c.WorkspaceId != id),
                "A completed adoption stayed pending or adoptable.");
            Console.WriteLine("PASS native local runner adoption " + (partial ? "cold partial recovery" : "explicit coordinator handoff")
                + ": same identity/history, owner ABA, full chapter, illustration, EPUB, timeline and completion inputs");
        }
    }

    internal static async Task RunLocalAdoptionRecoveryDisplayAsync(string contentRoot)
    {
        var owners = new ControlledLinkedOwner();
        owners.Set(OwnerScope.LocalSingleUser);
        await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners, localRunnerAdoption: true);
        await runtime.LoadRunnerAsync();
        await runtime.Coordinator.InitializeAsync();
        await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
        var id = runtime.Id;
        var store = runtime.Services.GetRequiredService<IWorkspaceStore>();
        var before = store.Get(id).Value!;
        Require(!runtime.Coordinator.HasPendingLocalRunnerAdoption
            && runtime.Coordinator.LocalRunnerAdoptionRecoveryState == NativeLocalRunnerAdoptionRecoveryState.None,
            "Ordinary local startup invented a transfer.");
        owners.Set(ContactsOwnerA);
        await runtime.Coordinator.RetryLocalRunnerAdoptionsAsync();
        Require(!runtime.Coordinator.HasPendingLocalRunnerAdoption
            && runtime.Coordinator.LocalRunnerAdoptionRecoveryState == NativeLocalRunnerAdoptionRecoveryState.None
            && runtime.Coordinator.Notice != PhoneStrings.Get("LocalRunnerAdoptionRecovered", "Runner transfer finished. Your runners are ready."),
            "Account startup without a journal claimed a transfer had finished.");
        RequireLocalAdoptionReadOnly(runtime, store, id, before);

        string directory = Path.Combine(runtime.StateDirectory, "local-runner-book-adoptions",
            OriginAdoptionFiles.Digest(ContactsOwnerA.NormalizedValue));
        Directory.CreateDirectory(directory);
        string unreadable = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".json");
        File.WriteAllText(unreadable, "{");
        await runtime.Coordinator.RetryLocalRunnerAdoptionsAsync();
        Require(runtime.Coordinator.HasPendingLocalRunnerAdoption
            && runtime.Coordinator.LocalRunnerAdoptionRecoveryState == NativeLocalRunnerAdoptionRecoveryState.Unavailable
            && !runtime.Coordinator.CanAdoptLocalRunner && !runtime.Coordinator.CanExportPortableRunner,
            "Unreadable recovery evidence must remain actionable and fail closed without claiming an unfinished move.");
        Require(runtime.Coordinator.Notice != PhoneStrings.Get("LocalRunnerAdoptionPending",
            "Runner transfer is not finished. Your original data is kept. Retry to finish the same transfer."),
            "A failed journal read displayed a confirmed unfinished-transfer notice.");
        Require(File.ReadAllText(unreadable) == "{"
            && JsonSerializer.Serialize(store.Get(id).Value) == JsonSerializer.Serialize(before)
            && !store.Get(ContactsOwnerA, id).Success,
            "Failed recovery discarded the unreadable journal or claimed/changed the local runner.");

        owners.Set(ContactsOwnerB);
        Require(runtime.Coordinator.LocalRunnerAdoptionRecoveryState == NativeLocalRunnerAdoptionRecoveryState.Unavailable,
            "An owner switch cleared the unresolved recovery gate without a fresh read.");
        await runtime.Coordinator.RetryLocalRunnerAdoptionsAsync();
        Require(!runtime.Coordinator.HasPendingLocalRunnerAdoption
            && runtime.Coordinator.LocalRunnerAdoptionRecoveryState == NativeLocalRunnerAdoptionRecoveryState.None,
            "A clean owner's completed recovery retained another owner's failed-read indicator.");
        owners.Set(ContactsOwnerA);
        await runtime.Coordinator.RetryLocalRunnerAdoptionsAsync();
        owners.AfterRead = () => throw new InvalidOperationException("Owner capture unavailable in fixture.");
        try
        {
            var recovery = (Task<bool>)typeof(RunnerSessionCoordinator)
                .GetMethod("RecoverLocalRunnerAdoptionsAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(runtime.Coordinator, [CancellationToken.None])!;
            Require(!await recovery && runtime.Coordinator.HasPendingLocalRunnerAdoption
                && runtime.Coordinator.LocalRunnerAdoptionRecoveryState == NativeLocalRunnerAdoptionRecoveryState.Unavailable,
                "Failed owner capture revived transfer evidence or cleared the recovery gate.");
        }
        finally { owners.AfterRead = null; }
        using (var canceled = new CancellationTokenSource())
        {
            canceled.Cancel();
            await RequireLocalAdoptionCanceledAsync(runtime.Coordinator.RetryLocalRunnerAdoptionsAsync(canceled.Token));
        }
        Require(File.ReadAllText(unreadable) == "{" && runtime.Coordinator.HasPendingLocalRunnerAdoption,
            "Canceled recovery removed evidence or admitted the blocked startup.");
        File.Delete(unreadable); // Only this test's malformed fixture; production never deletes recovery evidence.
        await runtime.Coordinator.RetryLocalRunnerAdoptionsAsync();
        Require(!runtime.Coordinator.HasPendingLocalRunnerAdoption
            && runtime.Coordinator.LocalRunnerAdoptionRecoveryState == NativeLocalRunnerAdoptionRecoveryState.None
            && runtime.Coordinator.Notice != PhoneStrings.Get("LocalRunnerAdoptionRecovered", "Runner transfer finished. Your runners are ready."),
            "A successful reread retained stale failure or claimed a never-established transfer finished.");

        Task staleRecovery;
        lock (LocalAdoptionServiceGate(runtime))
        {
            staleRecovery = runtime.Coordinator.RetryLocalRunnerAdoptionsAsync();
            Require(!staleRecovery.IsCompleted, "Recovery did not reach its asynchronous owner-bound read.");
            owners.Set(ContactsOwnerB);
            owners.Set(ContactsOwnerA);
        }
        await staleRecovery.WaitAsync(TimeSpan.FromSeconds(10));
        Require(runtime.Coordinator.HasPendingLocalRunnerAdoption
            && runtime.Coordinator.LocalRunnerAdoptionRecoveryState == NativeLocalRunnerAdoptionRecoveryState.Unavailable
            && !runtime.Coordinator.CanAdoptLocalRunner,
            "An owner change during recovery admitted stale startup or invented transfer evidence.");
        await runtime.Coordinator.RetryLocalRunnerAdoptionsAsync();
        Require(!runtime.Coordinator.HasPendingLocalRunnerAdoption
            && runtime.Coordinator.LocalRunnerAdoptionRecoveryState == NativeLocalRunnerAdoptionRecoveryState.None,
            "A clean fresh recovery did not retire the stale owner result.");
        RequireLocalAdoptionReadOnly(runtime, store, id, before);
        Console.WriteLine("PASS local adoption recovery display: no-evidence/read-failure distinction, real owner epochs, retry and unchanged local runner");
    }

    private static async Task RunOpeningStoryAfterLocalAdoptionAsync(string contentRoot)
    {
        var owners = new ControlledLinkedOwner();
        owners.Set(OwnerScope.LocalSingleUser);
        await using var runtime = new NativeRewardRuntime(contentRoot, creationBootstrap: true,
            productionCreationOverview: true, linkedOwners: owners,
            lifeCompletionDecorator: actual => actual, lifeModuleInputDrafts: true, localRunnerAdoption: true);
        await runtime.Coordinator.InitializeAsync();
        await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
        await runtime.Coordinator.CreateRunnerAsync();
        await runtime.Presenter.UpdateDialogFieldAsync("newCharacterName", "Opening after adoption", default);
        await runtime.Presenter.UpdateDialogFieldAsync("newCharacterBuildMethod", CharacterCreationBuildMethods.LifeModules, default);
        await runtime.Coordinator.ExecuteDialogActionAsync("create_character");
        var id = runtime.Coordinator.State.WorkspaceId!.Value;
        var local = await runtime.Coordinator.OpenSr5LifeModuleOriginAsync();
        Require(local.IsSuccess && local.State?.Timeline.Count == 0,
            "The local opening fixture is not an undecided Life Modules runner.");
        owners.Set(ContactsOwnerA);
        await runtime.Coordinator.RetryLocalRunnerAdoptionsAsync();
        var candidate = (await runtime.Coordinator.ListLocalRunnerCandidatesAsync(default)).Single(c => c.WorkspaceId == id);
        var review = (await runtime.Coordinator.ReviewLocalRunnerAdoptionAsync(candidate))!;
        Require(await runtime.Coordinator.ConfirmLocalRunnerAdoptionAsync(review, true),
            "The empty local story could not be adopted through the real coordinator.");
        var opened = await runtime.Coordinator.OpenSr5LifeModuleOriginAsync();
        Require(opened.IsSuccess && opened.State?.Choices.Count > 0 && opened.State.Timeline.Count == 0,
            "The adopted opening cannot present metatype choices: " + string.Join(", ", opened.Blockers));
        var checkpoint = opened.StoryCheckpoint!;
        Require(checkpoint.OwnerId == ContactsOwnerA.NormalizedValue
            && checkpoint.Projection.CurrentTurn.OwnerId == OwnerScope.LocalSingleUser.NormalizedValue
            && JsonSerializer.Serialize(checkpoint.Projection) == JsonSerializer.Serialize(local.StoryCheckpoint!.Projection),
            "Rendering rewrote the immutable original narrative owner or history.");
        var owner = owners.Capture();
        foreach (Action rejectedProjection in new Action[]
        {
            () => OriginDossierLifeModuleInteractionProjector.Project(checkpoint),
            () => OriginDossierLifeModuleInteractionProjector.ProjectAdmitted(checkpoint, default),
            () => OriginDossierLifeModuleInteractionProjector.ProjectAdmitted(checkpoint, owner with { Owner = ContactsOwnerB }),
            () => OriginDossierLifeModuleInteractionProjector.ProjectAdmitted(checkpoint with { WorkspaceRevision = checkpoint.WorkspaceRevision + 1 }, owner)
        })
        {
            bool rejected = false;
            try { rejectedProjection(); }
            catch (InvalidOperationException) { rejected = true; }
            Require(rejected, "Raw, wrong-owner or structurally inconsistent projection was accepted.");
        }
        var service = runtime.Services.GetRequiredService<IOwnerBoundLifeModuleOriginService>();
        Require(service.Restore(owner, checkpoint with { CheckpointDigest = new string('0', 64) }).Value is null
            && service.Restore(owner, checkpoint with { OwnerId = ContactsOwnerB.NormalizedValue }).Value is null,
            "Core admitted a corrupt or foreign custody checkpoint.");
        var choice = checkpoint.Projection.CurrentTurn.LegalChoices.First(row => row.Label.StartsWith("Human ·", StringComparison.Ordinal));
        var answers = choice.FollowUps?.ToDictionary(prompt => prompt.PromptId,
            prompt => prompt.Options.FirstOrDefault(option => option.IsEnabled)?.SourceValue ?? "Denver");
        var prepared = await runtime.Coordinator.PrepareSr5LifeModuleOriginAsync(choice.ChoiceId, followUpValues: answers);
        Require(prepared.IsSuccess && prepared.State?.PendingPreviewDigest is not null,
            "The adopted opening choice cannot be reviewed: " + string.Join(", ", prepared.Blockers));
        var phone = new OriginDossierLifeModulePhoneRuntime(service, new FileOriginDossierDraftTimelineStore(runtime.StateDirectory));
        owners.Set(ContactsOwnerB);
        Require(!(await phone.OpenAsync(owners.Capture(), id.Value)).IsSuccess
            && service.Restore(owners.Capture(), prepared.StoryCheckpoint!).Value is null,
            "Another account opened the adopted story.");
        owners.Set(ContactsOwnerA);
        Require(!(await phone.ConfirmAsync(owner, id.Value, choice.ChoiceId, prepared.State!.PendingPreviewDigest!)).IsSuccess,
            "Owner A-B-A revived the captured story confirmation.");
        var restored = await phone.OpenAsync(owners.Capture(), id.Value);
        Require(restored.IsSuccess && restored.State?.PendingPreviewDigest == prepared.State.PendingPreviewDigest,
            "Fresh owner admission did not reopen the exact pending adopted decision.");
        var confirmed = await phone.ConfirmAsync(owners.Capture(), id.Value, choice.ChoiceId, restored.State!.PendingPreviewDigest!);
        Require(confirmed.IsSuccess && confirmed.State?.Timeline.Count == 1,
            "Adopted opening commit failed: " + string.Join(", ", confirmed.Blockers));
        var cold = new OriginDossierLifeModulePhoneRuntime(service, new FileOriginDossierDraftTimelineStore(runtime.StateDirectory));
        var reopened = await cold.OpenAsync(owners.Capture(), id.Value);
        Require(reopened.IsSuccess && reopened.StoryCheckpoint?.CheckpointDigest == confirmed.StoryCheckpoint!.CheckpointDigest
            && reopened.State?.Timeline.Count == 1,
            "Disk reopen lost or duplicated the first adopted story decision.");
        Console.WriteLine("PASS adopted opening: actual Core custody, unchanged narrative, prepare/confirm, cold reopen, raw/foreign/corrupt rejection and ABA");
    }


    private static async Task<CharacterWorkspaceId> CreateLocalAdoptionReviewRunnerAsync(NativeRewardRuntime runtime)
    {
        await runtime.Coordinator.InitializeAsync();
        await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
        await runtime.Coordinator.CreateRunnerAsync();
        await runtime.Presenter.UpdateDialogFieldAsync("newCharacterName", "Metadata review traveller", default);
        await runtime.Presenter.UpdateDialogFieldAsync("newCharacterBuildMethod", CharacterCreationBuildMethods.LifeModules, default);
        await runtime.Coordinator.ExecuteDialogActionAsync("create_character");
        return runtime.Coordinator.State.WorkspaceId
            ?? throw new InvalidOperationException("The local metadata fixture did not create a runner.");
    }

    private static async Task RunLocalAdoptionMetadataReviewAsync(string contentRoot)
    {
        var owners = new ControlledLinkedOwner();
        owners.Set(OwnerScope.LocalSingleUser);
        await using var runtime = new NativeRewardRuntime(contentRoot, creationBootstrap: true,
            productionCreationOverview: true, linkedOwners: owners,
            lifeCompletionDecorator: actual => actual, localRunnerAdoption: true);
        var id = await CreateLocalAdoptionReviewRunnerAsync(runtime);
        var store = runtime.Services.GetRequiredService<IWorkspaceStore>();
        var before = store.Get(id).Value!;
        var readings = new OriginBookReadingStore(runtime.StateDirectory);
        var emptyReading = readings.Load(OwnerScope.LocalSingleUser.NormalizedValue, id.Value);
        var localReading = readings.Save(emptyReading, emptyReading with
        {
            StoryProfile = new(Gender: "female", Pronouns: "she/her", Tone: "hopeful")
        }, () => true, default);
        var emptyAccountReading = readings.Load(ContactsOwnerA.NormalizedValue, id.Value);
        Require(store is IWorkspaceLocalAdoptionReadCapability,
            "The runtime store does not expose the selected local-adoption metadata capability.");
        Require((await runtime.Coordinator.ListLocalRunnerCandidatesAsync(default)).Count == 0,
            "Unlinked mode listed account-adoption candidates.");
        owners.Set(ContactsOwnerA);
        await runtime.Coordinator.RetryLocalRunnerAdoptionsAsync();
        Require(runtime.Coordinator.CanAdoptLocalRunner, "The metadata fixture did not initialize owner A.");

        // Exercise the real metadata reader with the real owner's lease. Any
        // document read, inventory fallback or write through this probe fails.
        var observedStore = DispatchProxy.Create<ILocalAdoptionMetadataReadProbeStore, LocalAdoptionMetadataReadProbe>();
        var probe = (LocalAdoptionMetadataReadProbe)(object)observedStore;
        probe.Inner = store;
        var metadataOnly = new AndroidLocalRunnerAdoptionService(runtime.StateDirectory, observedStore, owners,
            runtime.Services.GetRequiredService<IOwnerBoundLifeModuleOriginService>(),
            new(runtime.StateDirectory), new(runtime.StateDirectory), new(runtime.StateDirectory), new(runtime.StateDirectory),
            StrictPageProxy.Create<ICharacterFileQueries>());
        var metadataCandidate = (await metadataOnly.ListAsync(owners.Capture())).Single(row => row.WorkspaceId == id);
        var summary = runtime.Services.GetRequiredService<ICharacterFileQueries>()
            .ParseSummary(new CharacterDocument(before.Document.Content));
        string expectedName = string.IsNullOrWhiteSpace(summary.Alias) ? summary.Name : summary.Alias;
        Require(probe.MetadataCalls == 1 && probe.OtherCalls == 0
            && metadataCandidate.Owner == owners.Capture() && metadataCandidate.Name == expectedName,
            "Metadata listing hydrated the document, lost its display name, or changed the captured owner stamp.");

        var candidate = (await runtime.Coordinator.ListLocalRunnerCandidatesAsync(default)).Single(row => row.WorkspaceId == id);
        Require(candidate == metadataCandidate, "Coordinator listing changed the metadata candidate.");
        var check = await runtime.Coordinator.CheckLocalRunnerAdoptionAsync(candidate);
        Require(check.Availability == NativeLocalRunnerAdoptionAvailability.ReviewRequired && check.Review is not null,
            "An ordinary local runner did not receive an actual adoption review.");
        var review = check.Review!;
        Require(ReferenceEquals(review.Issuer, runtime.LocalAdoption) && review.Owner == candidate.Owner
            && review.Core.WorkspaceId == id && review.Journal.Owner == ContactsOwnerA.NormalizedValue
            && review.Journal.ReadingDigest == localReading.Digest,
            "The metadata check did not retain the actual Core review and private-book custodian.");
        RequireLocalAdoptionReadOnly(runtime, store, id, before);
        Require(!await runtime.Coordinator.ConfirmLocalRunnerAdoptionAsync(review, false),
            "The metadata review bypassed explicit confirmation.");
        RequireLocalAdoptionReadOnly(runtime, store, id, before);

        // Hold only the service's scheduling gate: never an owner lease, and
        // never across an await. The check enters while A is admitted, then its
        // worker observes the actual A -> B -> A transition before it can read.
        Task<NativeLocalRunnerAdoptionCheck> pending;
        lock (LocalAdoptionServiceGate(runtime))
        {
            pending = runtime.Coordinator.CheckLocalRunnerAdoptionAsync(candidate);
            Require(!pending.IsCompleted, "The adoption check did not reach its asynchronous read.");
            owners.Set(ContactsOwnerB);
            owners.Set(ContactsOwnerA);
        }
        var stale = await pending.WaitAsync(TimeSpan.FromSeconds(10));
        Require(stale.Availability == NativeLocalRunnerAdoptionAvailability.Suppressed && stale.Review is null,
            "An A-B-A transition published a stale review or a result belonging to the former owner stamp.");
        Require(!await runtime.Coordinator.ConfirmLocalRunnerAdoptionAsync(review, true),
            "An A-B-A transition revived the previously issued metadata review.");
        RequireLocalAdoptionReadOnly(runtime, store, id, before);

        await runtime.Coordinator.RetryLocalRunnerAdoptionsAsync();
        var fresh = (await runtime.Coordinator.ListLocalRunnerCandidatesAsync(default)).Single(row => row.WorkspaceId == id);
        Require(fresh.Owner != candidate.Owner && fresh.Owner == owners.Capture(),
            "Reload reused the owner stamp from before A-B-A.");
        var stillStale = await runtime.Coordinator.CheckLocalRunnerAdoptionAsync(candidate);
        Require(stillStale.Availability == NativeLocalRunnerAdoptionAvailability.Suppressed && stillStale.Review is null,
            "Reinitializing owner A revived a stale candidate.");
        var current = await runtime.Coordinator.CheckLocalRunnerAdoptionAsync(fresh);
        Require(current.Availability == NativeLocalRunnerAdoptionAvailability.ReviewRequired && current.Review is not null,
            "Fresh owner admission could not review the unchanged local runner.");

        // A departure token must also cancel an approved transfer still waiting
        // for workspace activation. No durable claim has started at this point.
        var activation = (SemaphoreSlim)typeof(RunnerSessionCoordinator)
            .GetField("_workspaceActivationGate", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(runtime.Coordinator)!;
        using var lifetime = new CancellationTokenSource();
        await activation.WaitAsync();
        try
        {
            var confirmation = runtime.Coordinator.ConfirmLocalRunnerAdoptionAsync(current.Review!, true, lifetime.Token);
            Require(!confirmation.IsCompleted, "Confirmation did not wait for workspace activation.");
            lifetime.Cancel();
            await RequireLocalAdoptionCanceledAsync(confirmation);
        }
        finally { activation.Release(); }
        RequireLocalAdoptionReadOnly(runtime, store, id, before);

        Require(readings.Load(OwnerScope.LocalSingleUser.NormalizedValue, id.Value).Digest == localReading.Digest
            && readings.Load(ContactsOwnerA.NormalizedValue, id.Value).Digest == emptyAccountReading.Digest,
            "An abandoned metadata review changed private reading preferences or placed an account edition.");

        // Canceling the wait must not consume Core's review or poison the next
        // explicit action. This uses the same service-issued review, not a DTO.
        Require(await runtime.Coordinator.ConfirmLocalRunnerAdoptionAsync(current.Review!, true),
            "The unconsumed fresh review could not complete its explicit account adoption.");
        Require(!store.Get(id).Success && !store.Get(ContactsOwnerB, id).Success,
            "Metadata review left a duplicate local or foreign-account runner.");
        var adopted = store.Get(ContactsOwnerA, id).Value!;
        Require(adopted.ContentRevision == before.ContentRevision && adopted.SavedRevision == before.SavedRevision
            && JsonSerializer.Serialize(adopted.Document) == JsonSerializer.Serialize(before.Document)
            && runtime.Coordinator.State.WorkspaceId == id,
            "The metadata review recreated the runner, changed history, or failed to activate it.");
        Require(readings.Load(ContactsOwnerA.NormalizedValue, id.Value).StoryProfile == localReading.StoryProfile,
            "The metadata review path lost the runner's retained private reading preferences.");
        Require((await runtime.Coordinator.ListLocalRunnerCandidatesAsync(default)).All(row => row.WorkspaceId != id),
            "The metadata list still offered an already adopted runner.");
        Console.WriteLine("PASS local adoption metadata: real reader, Core review, explicit confirmation, ABA suppression and canceled activation wait");
    }

    // The caller supplies its runner and the normal NativeRewardRuntime configured
    // with retainedRuleSources: true. Calendar fixtures can use this same capture
    // step after creating their own eligible Career runner. No source files or
    // persisted manifests are copied, synthesized or relabelled here.
    private static Task CaptureNativeRunnerRulesAsync(NativeRewardRuntime runtime, CharacterWorkspaceId id)
        => Task.Run(() =>
        {
            var store = runtime.Services.GetRequiredService<IWorkspaceStore>() as FileWorkspaceStore
                ?? throw new InvalidOperationException("Native rule capture requires the registered FileWorkspaceStore.");
            var owners = runtime.Services.GetRequiredService<IOwnerContextAccessor>() as IOwnerContextLeaseAccessor
                ?? throw new InvalidOperationException("Native rule capture requires the registered owner lease authority.");
            var owner = owners.Capture();
            var bridge = new WorkspaceRoamingRuleEnvironmentBridge(store, owners, runtime.SourceResolver,
                runtime.Services.GetRequiredService<ICharacterFileQueries>());
            // These are the ordinary bridge's capture operations. The restore
            // service's internal ReviewLocalCapture is deliberately not called.
            using var exported = bridge.Export(owner, id);
            using var review = bridge.ReviewLocalCapture(owner, exported);
            Require(review.Result.Outcome == WorkspaceContinuationRestoreOutcome.Available,
                "Native retained-rule capture could not be reviewed: " + string.Join(", ", review.Result.Blockers ?? []));
            var captured = bridge.ConfirmLocalCapture(review);
            Require(captured.Outcome == WorkspaceContinuationRestoreOutcome.Applied,
                "Native retained-rule capture did not apply: " + string.Join(", ", captured.Blockers ?? []));
        });

    private static async Task RunLocalAdoptionFrozenRulesUnsupportedAsync(string contentRoot)
    {
        var owners = new ControlledLinkedOwner();
        owners.Set(OwnerScope.LocalSingleUser);
        await using var runtime = new NativeRewardRuntime(contentRoot, creationBootstrap: true,
            productionCreationOverview: true, linkedOwners: owners,
            lifeCompletionDecorator: actual => actual, localRunnerAdoption: true,
            retainedRuleSources: true, localRosterMetadata: true);
        // Use the existing native bootstrap and its real contentRoot-backed
        // source binding, rather than importing a sparse XML stand-in.
        var id = await CreateLocalAdoptionReviewRunnerAsync(runtime);
        var store = runtime.Services.GetRequiredService<IWorkspaceStore>();
        var original = store.Get(id).Value
            ?? throw new InvalidOperationException("The local retained-rule fixture was not created.");
        var summary = runtime.Services.GetRequiredService<ICharacterFileQueries>()
            .ParseSummary(new CharacterDocument(original.Document.Content));
        string expectedName = string.IsNullOrWhiteSpace(summary.Alias) ? summary.Name : summary.Alias;
        Require(owners.Capture().Owner.IsLocalSingleUser, "Rule capture must start with an actual local-only runner.");
        await CaptureNativeRunnerRulesAsync(runtime, id);
        Require(!store.Get(id).Success,
            "The capture did not require retained-rule admission for an ordinary document read.");

        string path = Path.Combine(runtime.StateDirectory, "workspaces", id.Value + ".json");
        byte[] before = File.ReadAllBytes(path);
        DateTime written = File.GetLastWriteTimeUtc(path);
        using (var record = JsonDocument.Parse(before))
        {
            Require(record.RootElement.TryGetProperty("RetainedRuleSources", out var retained)
                && retained.ValueKind == JsonValueKind.Object
                && retained.GetProperty("OwnerId").GetString() == OwnerScope.LocalSingleUser.NormalizedValue
                && retained.GetProperty("WorkspaceId").GetString() == id.Value,
                "Production capture did not persist the local runner's retained-rule manifest.");
        }
        void RequireUnchanged()
        {
            Require(before.AsSpan().SequenceEqual(File.ReadAllBytes(path)) && File.GetLastWriteTimeUtc(path) == written,
                "Frozen-rule adoption changed the original local runner's bytes or modification time.");
            Require(store.Get(ContactsOwnerA, id).Outcome == WorkspaceOperationOutcome.Missing,
                "Frozen-rule adoption created an account copy or could not prove its absence.");
            string journals = Path.Combine(runtime.StateDirectory, "local-runner-book-adoptions");
            Require(!Directory.Exists(journals) || !Directory.EnumerateFiles(journals, "*", SearchOption.AllDirectories).Any(),
                "Frozen-rule adoption wrote an intention or completion journal.");
        }
        RequireUnchanged();
        owners.Set(ContactsOwnerA);
        await runtime.Coordinator.RetryLocalRunnerAdoptionsAsync();
        Require(runtime.Coordinator.CanAdoptLocalRunner && !runtime.Coordinator.HasPendingLocalRunnerAdoption,
            "The linked owner did not initialize the production adoption check.");
        RequireUnchanged();
        var candidate = (await runtime.Coordinator.ListLocalRunnerCandidatesAsync(default))
            .Single(row => row.WorkspaceId == id);
        Require(candidate.Owner == owners.Capture() && candidate.Name == expectedName,
            "The retained runner was hidden, relabelled or listed for a stale owner.");
        var check = await runtime.Coordinator.CheckLocalRunnerAdoptionAsync(candidate);
        Require(check.Availability == NativeLocalRunnerAdoptionAvailability.FrozenRulesUnsupported && check.Review is null,
            $"An actual retained local runner returned {check.Availability}; expected FrozenRulesUnsupported without a review.");
        RequireUnchanged();
        Console.WriteLine("PASS local adoption frozen rules: real native capture, linked-owner check, no review/journal/account copy, unchanged local bytes");
    }

    private static async Task RunLocalAdoptionCommittedDepartureAsync(string contentRoot)
    {
        var owners = new ControlledLinkedOwner();
        owners.Set(OwnerScope.LocalSingleUser);
        await using var runtime = new NativeRewardRuntime(contentRoot, creationBootstrap: true,
            productionCreationOverview: true, linkedOwners: owners,
            lifeCompletionDecorator: actual => actual, localRunnerAdoption: true);
        var id = await CreateLocalAdoptionReviewRunnerAsync(runtime);
        var store = runtime.Services.GetRequiredService<IWorkspaceStore>();
        var original = store.Get(id).Value!;
        owners.Set(ContactsOwnerA);
        await runtime.Coordinator.RetryLocalRunnerAdoptionsAsync();
        var candidate = (await runtime.Coordinator.ListLocalRunnerCandidatesAsync(default))
            .Single(row => row.WorkspaceId == id);
        var check = await runtime.Coordinator.CheckLocalRunnerAdoptionAsync(candidate);
        var review = check.Review ?? throw new InvalidOperationException("The local runner must be reviewable.");
        var journal = review.Journal;
        string directory = Path.Combine(runtime.StateDirectory, "local-runner-book-adoptions",
            OriginAdoptionFiles.Digest(journal.Owner));
        var committed = Path.Combine(directory, journal.Operation.ToString("N") + ".json.complete");
        using var lifetime = new CancellationTokenSource();
        // Cancel only on the first owner read after the real Core claim and book placement.
        owners.AfterRead = () =>
        {
            if (File.Exists(committed)) lifetime.Cancel();
        };
        bool activated;
        try { activated = await runtime.Coordinator.ConfirmLocalRunnerAdoptionAsync(review, true, lifetime.Token); }
        finally { owners.AfterRead = null; }
        Require(lifetime.IsCancellationRequested && !activated && !runtime.Coordinator.HasPendingLocalRunnerAdoption
            && runtime.Coordinator.State.OpenWorkspaces.Count(row => row.Id == id) == 1
            && runtime.Shell.State.OpenWorkspaces.Count(row => row.Id == id) == 1,
            "The committed transfer must refresh both rosters without continuing the departed page's activation.");
        Require(!store.Get(id).Success && !store.Get(ContactsOwnerB, id).Success
            && Directory.GetFiles(directory, "*.json.complete").Length == 1
            && !(await runtime.Coordinator.ListLocalRunnerCandidatesAsync(default)).Any(row => row.WorkspaceId == id),
            "The committed transfer left a duplicate, a foreign copy or a repeatable local claim.");
        var after = store.Get(ContactsOwnerA, id).Value!;
        Require(original.ContentRevision == after.ContentRevision && original.SavedRevision == after.SavedRevision
                && original.Document.Content == after.Document.Content,
            "The committed transfer changed the runner during roster refresh.");
        Console.WriteLine("PASS local adoption committed departure: one claim, both rosters refreshed, no page activation.");
    }

    private static async Task RunLocalAdoptionPageDepartureAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            var owners = new ControlledLinkedOwner();
            owners.Set(OwnerScope.LocalSingleUser);
            await using var runtime = new NativeRewardRuntime(contentRoot, creationBootstrap: true,
                productionCreationOverview: true, linkedOwners: owners,
                lifeCompletionDecorator: actual => actual, localRunnerAdoption: true);
            var id = await CreateLocalAdoptionReviewRunnerAsync(runtime);
            var store = runtime.Services.GetRequiredService<IWorkspaceStore>();
            var before = store.Get(id).Value!;
            owners.Set(ContactsOwnerA);
            await runtime.Coordinator.RetryLocalRunnerAdoptionsAsync();
            var page = new LocalRunnerAdoptionPage(runtime.Coordinator, "unused-adoption-test-route");
            var navigation = new NavigationPage(page);
            await ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
            try
            {
                var candidate = LocalAdoptionPageField<IReadOnlyList<NativeLocalRunnerCandidate>>(page, "_runners")
                    .Single(row => row.WorkspaceId == id);
                Task reviewing;
                lock (LocalAdoptionServiceGate(runtime))
                {
                    reviewing = (Task)typeof(LocalRunnerAdoptionPage)
                        .GetMethod("AdoptAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
                        .Invoke(page, [candidate])!;
                    Require(!reviewing.IsCompleted, "The page did not await its candidate check.");
                    IssuedPageLifecycle(page, "OnDisappearing");
                }
                await RequireLocalAdoptionCanceledAsync(reviewing);
                Require(LocalAdoptionPageField<string?>(page, "_status") is null
                    && LocalAdoptionPageField<OwnerContextStamp?>(page, "_statusOwner") is null
                    && LocalAdoptionPageField<IReadOnlyList<NativeLocalRunnerCandidate>>(page, "_runners").Count == 0
                    && !LocalAdoptionPageField<bool>(page, "_busy") && !LocalAdoptionPageField<bool>(page, "_loaded")
                    && ReferenceEquals(navigation.CurrentPage, page),
                    "A departed review published status, retained candidates or navigated after cancellation.");
                RequireLocalAdoptionReadOnly(runtime, store, id, before);

                await ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
                Require(LocalAdoptionPageField<bool>(page, "_loaded") && !LocalAdoptionPageField<bool>(page, "_busy")
                    && LocalAdoptionPageField<IReadOnlyList<NativeLocalRunnerCandidate>>(page, "_runners")
                        .Any(row => row.WorkspaceId == id && row.Owner == owners.Capture()),
                    "A departed check poisoned the next appearance's local-runner list.");
                Console.WriteLine("PASS local adoption page: departure cancels pending review without write; reappearance reloads");
            }
            finally
            {
                IssuedPageLifecycle(page, "OnDisappearing");
                await ui.DrainDispatchedAsyncVoidAsync();
            }
        });
        ui.AssertHealthy();
    }

    private static T LocalAdoptionPageField<T>(LocalRunnerAdoptionPage page, string field)
        => (T)typeof(LocalRunnerAdoptionPage)
            .GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!;

    private static object LocalAdoptionServiceGate(NativeRewardRuntime runtime)
        => typeof(AndroidLocalRunnerAdoptionService)
            .GetField("_gate", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(runtime.LocalAdoption)!;

    private static async Task RequireLocalAdoptionCanceledAsync(Task operation)
    {
        bool canceled = false;
        try { await operation.WaitAsync(TimeSpan.FromSeconds(10)); }
        catch (OperationCanceledException) { canceled = true; }
        Require(canceled, "The abandoned adoption operation did not observe cancellation.");
    }

    private static void RequireLocalAdoptionReadOnly(NativeRewardRuntime runtime, IWorkspaceStore store,
        CharacterWorkspaceId id, WorkspaceStoredDocument before)
    {
        var current = store.Get(id);
        Require(current.Success && JsonSerializer.Serialize(current.Value) == JsonSerializer.Serialize(before)
            && !store.Get(ContactsOwnerA, id).Success && !store.Get(ContactsOwnerB, id).Success,
            "Listing, review, rejection or cancellation changed the local runner or created an account copy.");
        string journals = Path.Combine(runtime.StateDirectory, "local-runner-book-adoptions");
        Require(!Directory.Exists(journals) || !Directory.EnumerateFiles(journals, "*", SearchOption.AllDirectories).Any(),
            "A read or abandoned review wrote an adoption intention or completion record.");
    }
}


// A read-only instrumentation seam, not an owner authority or a fabricated
// metadata response. The production FileWorkspaceStore validates the same
// owner accessor, full stamp and live lease supplied by the Android service.
public interface ILocalAdoptionMetadataReadProbeStore : IWorkspaceStore, IWorkspaceLocalAdoptionReadCapability { }

public class LocalAdoptionMetadataReadProbe : DispatchProxy
{
    internal IWorkspaceStore Inner = null!;
    internal int MetadataCalls;
    internal int OtherCalls;

    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        if (method!.DeclaringType != typeof(IWorkspaceLocalAdoptionReadCapability))
        {
            Interlocked.Increment(ref OtherCalls);
            throw new InvalidOperationException("Metadata listing attempted a document read or mutation.");
        }
        Interlocked.Increment(ref MetadataCalls);
        try { return method.Invoke(Inner, args); }
        catch (TargetInvocationException error) when (error.InnerException is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error.InnerException).Throw();
            throw;
        }
    }
}
