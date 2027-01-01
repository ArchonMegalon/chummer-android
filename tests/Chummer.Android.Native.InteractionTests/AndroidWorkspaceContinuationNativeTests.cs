using System.Globalization;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using Chummer.Android.Native;
using Chummer.Android.Platform;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Api;
using Chummer.Contracts.Workspaces;
using Chummer.Desktop.Runtime;
using Chummer.Infrastructure.Workspaces;
using Chummer.Presentation;
using Chummer.Presentation.Overview;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Networking;

internal static partial class AfterRunAuthorityHarness
{
    // Runs through the existing fresh-process saved-runner selector. Only the
    // sender imports XML; the receiving installation must use Account review.
    private static async Task RunReceivedAmendedRunnerProcessAsync(string contentRoot, string packet, string phase,
        bool lifestyleScenario = false, bool skillGroupScenario = false, bool returnConflict = false)
    {
        const string issuerId = "android-amended-receive-fixture";
        string statePath = Path.Combine(packet, "device");
        Directory.CreateDirectory(statePath);
        using var account = new NativeContinuationAccount();
        await account.LinkAsync("subject", "received-" + phase);
        var owner = account.Owner.Capture();
        if (phase == "save")
        {
            // Ephemeral test authority, following Core's origin-enrollment fixtures.
            // Only its public pin survives into the offline child processes.
            using var issuer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var configuration = new WorkspaceOriginTrustConfiguration(issuerId,
                Convert.ToBase64String(issuer.ExportSubjectPublicKeyInfo()), AndroidPrivateFileDurability.SyncDirectory);
            File.WriteAllText(Path.Combine(packet, "issuer-public-key"), configuration.IssuerPublicKey);
            var remote = new ReceivedAmendedTransport(issuer, configuration.IssuerId, owner);
            var source = await CreateReceivedAmendedSourceAsync(contentRoot, packet, account, configuration, remote,
                lifestyleScenario, skillGroupScenario);
            using var exported = source.Export;
            var id = exported.Continuation.Snapshot.Workspace.Id;
            File.WriteAllText(Path.Combine(packet, "workspace"), id.Value);
            // The receiver never has the original files, even during admission.
            Directory.Delete(Path.Combine(packet, "amended-sources"), recursive: true);
            Directory.Delete(Path.Combine(packet, "sender"), recursive: true);
            remote.Receive(exported, source.History);
            account.PrivateContinuationResponse = remote.Respond;
            var row = JsonSerializer.SerializeToNode(exported.Snapshot,
                new JsonSerializerOptions(JsonSerializerDefaults.Web))!.AsObject();
            row["remoteRevision"] = 1L;
            row["serverToken"] = new string('b', 64);
            account.Rows = new JsonArray(row);
            if (skillGroupScenario) File.WriteAllText(Path.Combine(packet, "received-remote.json"), row.ToJsonString());
            await using var runtime = CreateReceivedAmendedRuntime(contentRoot, statePath, account, configuration,
                lifestyleScenario, skillGroupScenario);
            await InitializeReceivedAmendedRuntimeAsync(runtime);
            await runtime.Coordinator.RefreshOnlineRunnersAsync();
            var selected = runtime.Coordinator.OnlineCharacters.Single(item => item.WorkspaceId == id.Value);
            Require(runtime.Coordinator.HasCompleteOnlineContinuation(selected), "The received amended pointer is not reviewable.");
            void NoTarget() => Require(!Directory.EnumerateFiles(statePath, id.Value + ".json", SearchOption.AllDirectories)
                .Any(path => Path.GetFileName(Path.GetDirectoryName(path)) == "workspaces"),
                "Review or cancellation wrote the received runner before explicit confirmation.");
            NoTarget();
            using (var canceled = await runtime.Coordinator.ReviewOnlineAsync(selected))
            {
                Require(canceled is { CanConfirm: true, IncludesRuleEnvironment: true }
                    && canceled.Result.Outcome == WorkspaceContinuationRestoreOutcome.Available,
                    "Actual amended receive review failed: " + JsonSerializer.Serialize(canceled?.Result));
                NoTarget();
                var result = await runtime.Coordinator.ConfirmOnlineAsync(canceled!, explicitlyConfirmed: false);
                Require(result.Restore.Outcome == WorkspaceContinuationRestoreOutcome.Canceled
                    && result.Restore.Receipt is null && result.Activation is null,
                    "Canceling the received rule review produced adoption authority.");
                Require((await runtime.Coordinator.ConfirmOnlineAsync(canceled!, explicitlyConfirmed: true)).Restore.Outcome
                    == WorkspaceContinuationRestoreOutcome.ReviewConsumed, "Canceled receive review was reusable.");
                NoTarget();
            }
            using var review = await runtime.Coordinator.ReviewOnlineAsync(selected);
            Require(review is { CanConfirm: true, IncludesRuleEnvironment: true }
                && review.Result.Outcome == WorkspaceContinuationRestoreOutcome.Available,
                "Fresh received rule review failed: " + JsonSerializer.Serialize(review?.Result));
            NoTarget();
            var restored = await runtime.Coordinator.ConfirmOnlineAsync(review!, explicitlyConfirmed: true);
            Require(restored.Restore.Outcome == WorkspaceContinuationRestoreOutcome.Applied
                && restored.Restore.Receipt is not null && restored.Activation is not null
                && restored.Restore.Receipt.SnapshotDigest == exported.Continuation.SnapshotDigest
                && restored.Restore.Receipt.ContentRevision == 3 && restored.Restore.Receipt.SavedRevision == 3
                && runtime.Coordinator.IsWorkspaceActivationCurrent(restored.Activation, NativeWorkspaceActivationKind.OnlineCharacter),
                "Received rules were not durably adopted and activated: " + JsonSerializer.Serialize(restored.Restore));
            Require(remote.Begins == 2 && remote.Proofs == 2 && remote.HistoryReads >= 2 && remote.ChunkReads > 0
                && account.UnexpectedContinuationWrites == 0,
                "Receive bypassed real possession, exact-history authorization or chunk download.");
            RequireReceivedAmendedEdit(runtime, account.Owner, owner, id, packet);
            byte[] saved = File.ReadAllBytes(RetainedSavedRunnerPath(statePath, id));
            File.WriteAllBytes(Path.Combine(packet, "retained-record.json"), saved);
            File.WriteAllText(Path.Combine(packet, "received-restore.json"), JsonSerializer.Serialize(restored.Restore.Receipt));
            Require((await runtime.Coordinator.ConfirmOnlineAsync(review!, explicitlyConfirmed: true)).Restore.Outcome
                == WorkspaceContinuationRestoreOutcome.ReviewConsumed
                && File.ReadAllBytes(RetainedSavedRunnerPath(statePath, id)).AsSpan().SequenceEqual(saved),
                "Repeated received confirmation changed the adopted checkpoint.");
            RequireReceivedAmendedReceipt(runtime, account.Owner, owner, id, packet);
            if (lifestyleScenario)
                await ExerciseReceivedLifestyle6085Async(runtime, account.Owner, owner, id, packet, "receive");
            if (skillGroupScenario)
                await ExerciseReceivedSkillGroupAsync(runtime, account.Owner, owner, id, packet, "receive");
            Console.WriteLine(skillGroupScenario
                ? "PASS simulated Account receive: real origin authority, canceled/explicit review, Core adoption and retained 21-Karma group quote"
                : lifestyleScenario
                ? "PASS simulated Account receive: real origin authority, canceled/explicit review, Core adoption and retained lifestyle read"
                : "PASS simulated Account receive: real origin authority, canceled/explicit review, Core adoption and retained 80-nuyen quote");
            return;
        }

        Require(phase is "reopen" or "purchase-reopen", "Unknown received-runner process phase.");
        Require(!Directory.Exists(Path.Combine(packet, "amended-sources")) && !Directory.Exists(Path.Combine(packet, "sender")),
            "Offline received reopen still has original source files or sender custody.");
        account.OfflineContinuation = true;
        var pin = new WorkspaceOriginTrustConfiguration(issuerId,
            File.ReadAllText(Path.Combine(packet, "issuer-public-key")), AndroidPrivateFileDurability.SyncDirectory);
        ReceivedSkillGroupReturnTransport? returnTransport = null;
        await using var reopened = CreateReceivedAmendedRuntime(contentRoot, statePath, account, pin,
            lifestyleScenario, skillGroupScenario, skillGroupScenario ? queries =>
                returnTransport = new ReceivedSkillGroupReturnTransport(account, queries, statePath) : null);
        await InitializeReceivedAmendedRuntimeAsync(reopened);
        bool offlineRefused = false;
        try { await reopened.Coordinator.RefreshOnlineRunnersAsync(); }
        catch (HttpRequestException) { offlineRefused = true; }
        Require(offlineRefused && !reopened.Coordinator.OnlineRunnersLoaded,
            "The cold receive fixture must have no online roster available.");
        var receivedId = new CharacterWorkspaceId(File.ReadAllText(Path.Combine(packet, "workspace")));
        var activation = await reopened.Coordinator.SwitchWorkspaceAsync(
            reopened.Coordinator.State.OpenWorkspaces.Single(item => item.Id == receivedId));
        await reopened.Coordinator.AutomaticSavedRunnerSync.WaitAsync(TimeSpan.FromSeconds(10));
        Require(activation is not null && reopened.Coordinator.State.WorkspaceId == receivedId,
            "The cold offline receiver could not open its admitted runner.");
        RequireReceivedAmendedReceipt(reopened, account.Owner, owner, receivedId, packet);
        if (skillGroupScenario)
            await ExerciseReceivedSkillGroupAsync(reopened, account.Owner, owner, receivedId, packet, phase);
        else if (lifestyleScenario)
        {
            if (phase == "reopen")
                await ExerciseReceivedLifestyle6085Async(reopened, account.Owner, owner, receivedId, packet, "reopen");
            else
                await ExerciseReceivedLifestyle6085Async(reopened, account.Owner, owner, receivedId, packet, "purchase-reopen");
        }
        else if (phase == "reopen")
        {
            RequireReceivedAmendedEdit(reopened, account.Owner, owner, receivedId, packet);
            var purchase = await PurchaseReceivedAmendedGearAsync(reopened, account.Owner, owner, receivedId, packet);
            await reopened.Coordinator.AutomaticSavedRunnerSync.WaitAsync(TimeSpan.FromSeconds(10));
            File.WriteAllText(Path.Combine(packet, "purchase.json"), JsonSerializer.Serialize(purchase));
            File.WriteAllBytes(Path.Combine(packet, "received-purchase-record.json"),
                File.ReadAllBytes(RetainedSavedRunnerPath(statePath, receivedId)));
        }
        else
        {
            var purchase = JsonSerializer.Deserialize<CharacterCareerGearPurchaseReceipt>(File.ReadAllText(Path.Combine(packet, "purchase.json")))
                ?? throw new InvalidDataException("Missing actual received-runner purchase receipt.");
            RequireReceivedAmendedPurchase(reopened, account.Owner, owner, receivedId, packet, purchase);
            Require(File.ReadAllBytes(RetainedSavedRunnerPath(statePath, receivedId)).AsSpan()
                .SequenceEqual(File.ReadAllBytes(Path.Combine(packet, "received-purchase-record.json"))),
                "The second cold reopen changed or repeated the received-runner purchase.");
        }
        Require(account.OfflineContinuationRequests > 0 && account.SignedLists == 0 && account.UnexpectedContinuationWrites == 0,
            "The offline receive scenario did not exercise transport refusal or admitted an online response.");
        if (skillGroupScenario && phase == "purchase-reopen")
            await CheckReceivedSkillGroupReturnAsync(reopened, account, owner, receivedId, packet, returnTransport!, returnConflict);
        Console.WriteLine(skillGroupScenario
            ? "PASS cold offline received runner: " + phase + "; retained skill-group advance/receipt, 40 to 19 Karma, rank 2 to 3, no duplicate"
            : lifestyleScenario
            ? "PASS cold offline received runner: " + phase + "; retained lifestyle maintenance/payment receipts, no source files"
            : "PASS cold offline received runner: " + phase + "; actual 80-nuyen purchase/receipt, 1000 to 920, no source files");
    }

    private static NativeRewardRuntime CreateReceivedAmendedRuntime(string contentRoot, string statePath,
        NativeContinuationAccount account, WorkspaceOriginTrustConfiguration configuration, bool careerLifestyles = false,
        bool careerSkillGroups = false,
        Func<ICharacterFileQueries, IAndroidWorkspaceContinuationTransport>? returnTransportFactory = null)
    {
        IOwnerBoundWorkspaceRuleEnvironmentClient? rules = null;
        var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: account.Owner, accountService: account.Service,
            retainedStateDirectory: statePath, retainedRuleSources: true, localRosterMetadata: true, careerGearPurchases: true,
            careerLifestyles: careerLifestyles, careerSkillGroups: careerSkillGroups,
            preferenceStore: careerSkillGroups ? new RestartPlayPreferences(Path.Combine(statePath, "skill-group-preferences.json")) : null,
            originTrustConfiguration: configuration, persistenceRoamingFactory: services =>
            {
                var store = services.GetRequiredService<IWorkspaceStore>();
                rules = new WorkspaceRuleEnvironmentClient(store, account.Owner,
                    services.GetRequiredService<ICharacterSourceDataResolver>(), services.GetRequiredService<ICharacterFileQueries>());
                return new AndroidWorkspaceContinuationRoamingSync(account.Owner,
                    new WorkspaceContinuationExportService(store, account.Owner),
                    returnTransportFactory?.Invoke(services.GetRequiredService<ICharacterFileQueries>()) ?? account.Service,
                    statePath, rules);
            }, ruleEnvironmentsFactory: _ => rules!);
        typeof(AndroidAccountLinkService).GetMethod("ConfigureRuleEnvironmentTransfers", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(account.Service, [statePath, (Func<FileWorkspaceStore>)(() => (FileWorkspaceStore)runtime.Services.GetRequiredService<IWorkspaceStore>()),
                (Func<IOwnerContextLeaseAccessor>)(() => account.Owner)]);
        return runtime;
    }

    private static async Task InitializeReceivedAmendedRuntimeAsync(NativeRewardRuntime runtime)
    {
        await runtime.Coordinator.InitializeAsync();
        if (typeof(RunnerSessionCoordinator).GetField("_accountInitialization", BindingFlags.Instance | BindingFlags.NonPublic)!
                .GetValue(runtime.Coordinator) is Task startup)
            await startup.WaitAsync(TimeSpan.FromSeconds(10));
    }

    private static void RequireReceivedAmendedReceipt(NativeRewardRuntime runtime, IOwnerContextLeaseAccessor owners,
        OwnerContextStamp owner, CharacterWorkspaceId id, string packet)
    {
        var saved = ReadRetainedSavedRunnerSources(runtime, owners, owner, id).Saved;
        Require(saved.LocalHistory?.LastRestore is not null
            && JsonSerializer.Serialize(saved.LocalHistory.LastRestore) == File.ReadAllText(Path.Combine(packet, "received-restore.json"))
            && new AndroidRuleEnvironmentTransferJournal(runtime.StateDirectory).ReadRestore(owner, id) is null
            && !new FileWorkspaceStore(runtime.StateDirectory).Get(id).Success,
            "Cold Core adoption lost its actual restore receipt, retained unfinished custody or leaked a local-owner copy.");
        Require(WorkspaceWizardTransaction.ValidLedger(id, saved.ContentRevision, saved.Document.AuxiliaryState.WorkspaceWizardReceipts)
            && saved.Document.AuxiliaryState.WorkspaceWizardReceipts?.Any(receipt =>
                JsonSerializer.Serialize(receipt) == File.ReadAllText(Path.Combine(packet, "received-preparation.json"))) == true,
            "The received runner lost the actual typed sender preparation receipt.");
    }

    private static async Task<(WorkspaceRoamingRuleEnvironmentExport Export, string History)>
        CreateReceivedAmendedSourceAsync(string contentRoot, string packet, NativeContinuationAccount account,
            WorkspaceOriginTrustConfiguration configuration, ReceivedAmendedTransport remote, bool lifestyleScenario = false,
            bool skillGroupScenario = false)
    {
        string finalized = await CreateRunContactImportAsync(contentRoot,
            Guid.Parse("68d13c30-c402-4c85-8e04-2ad87e6ccc01"), Guid.Parse("68d13c30-c402-4c85-8e04-2ad87e6ccc02"));
        var (sources, xml) = PrepareAmendedSyncImport(packet, finalized, lifestyleAmendments: lifestyleScenario);
        if (skillGroupScenario) xml = PrepareReceivedSkillGroupImport(sources, xml);
        await using var sender = new NativeRewardRuntime(sources, linkedOwners: account.Owner, accountService: account.Service,
            retainedStateDirectory: Path.Combine(packet, "sender"), retainedRuleSources: true, originTrustConfiguration: configuration);
        var owner = account.Owner.Capture();
        Require(owner.IsValid && !owner.Owner.IsLocalSingleUser, "Sender history requires a live account owner.");
        var store = (FileWorkspaceStore)sender.Services.GetRequiredService<IWorkspaceStore>();
        await WorkspaceOriginEnrollmentClient.EnrollAsync(store.WorkspaceOriginTrust, account.Owner, owner,
            "synthetic-sender", Guid.NewGuid(), remote);
        Require(remote.Begins == 1 && remote.Proofs == 1, "The sender did not complete actual origin possession enrollment.");
        var id = (await sender.Client.ImportAsync(new WorkspaceImportDocument(xml, "sr5"), default)).Id;
        Require(store.SaveCheckpoint(owner.Owner, id, 1).Success, "Sender's initial Career import was not saved.");
        await CaptureNativeRunnerRulesAsync(sender, id);
        await InitializeReceivedAmendedRuntimeAsync(sender);
        await sender.Coordinator.SwitchWorkspaceAsync(sender.Coordinator.State.OpenWorkspaces.Single(item => item.Id == id));

        // Enrollment and metadata cannot start authenticated history. Prepare one
        // real imported contact through Core's admitted typed SR5 transaction,
        // after source capture and under the live account owner. It spends no nuyen.
        var workspaces = (IWorkspaceWizardMutationCapability)sender.Services.GetRequiredService<IWorkspaceService>();
        Require(account.Owner.TryAcquire(owner, out var lease), "Sender preparation lost the original account owner.");
        CharacterRunContactsReadResult contacts;
        using (lease)
            contacts = workspaces.ReadWizardRunContacts(account.Owner, owner, lease!, id, 1, default);
        Require(contacts is { Outcome: WorkspaceWizardOutcome.Available, Snapshot: not null },
            "The captured sender could not read its real typed contact selection.");
        var selection = new WorkspaceRunContacts(Guid.NewGuid(), contacts.Snapshot!.Plan?.RewardId,
            contacts.Snapshot.Plan?.ContactIds.ToArray() ?? [], [Guid.Parse("68d13c30-c402-4c85-8e04-2ad87e6ccc01")]);
        var preparation = new WorkspaceWizardRequest(id, 1, Guid.NewGuid(), selection);
        bool dispatched = false;
        var prepared = await ((IWorkspaceWizardMutationClient)sender.Client).ApplyWizardMutationAsync(
            owner, preparation, () => dispatched = true, default);
        Require(dispatched && prepared.Outcome == WorkspaceWizardOutcome.Applied
            && Sr5WizardReceiptRecovery.Matches(prepared.Receipt, preparation, owner.Owner.NormalizedValue, id, 2),
            "The sender did not commit its exact typed preparation: " + JsonSerializer.Serialize(prepared));
        File.WriteAllText(Path.Combine(packet, "received-preparation.json"), JsonSerializer.Serialize(prepared.Receipt));
        var preparedSaved = ReadRetainedSavedRunnerSources(sender, account.Owner, owner, id).Saved;
        Require(preparedSaved.ContentRevision == 2 && preparedSaved.SavedRevision == 2
            && XElement.Parse(preparedSaved.Document.Content).Element("nuyen")?.Value == "1000",
            "The typed sender preparation did not save exactly one revision with unchanged nuyen.");
        await sender.Presenter.LoadAsync(id, default);
        var profile = sender.Coordinator.State.Profile!;
        var edited = await ((IOwnerBoundWorkspacePersistencePresenter)sender.Presenter).UpdateMetadataAsync(owner, id, 2,
            new UpdateWorkspaceMetadata(profile.Name, profile.Alias, "Offline original modification")
                { GameNotes = "Offline retained game notes", GroupNotes = "Offline retained group notes" }, default);
        Require(edited.Success && edited.Value is { ContentRevision: 3, SavedRevision: 2 },
            "Sender's actual retained metadata edit failed to create the next dirty revision.");
        await sender.Presenter.LoadAsync(id, default);
        await sender.Coordinator.SaveAsync();
        var retained = ReadRetainedSavedRunnerSources(sender, account.Owner, owner, id);
        Require(retained.Saved.ContentRevision == 3 && retained.Saved.SavedRevision == 3,
            "Sender did not establish the real saved revision expected by the existing purchase controls.");
        File.WriteAllText(Path.Combine(packet, "retained-sources.json"), retained.Sources);
        var exported = new WorkspaceRoamingRuleEnvironmentBridge(store, account.Owner, sender.SourceResolver,
            sender.Services.GetRequiredService<ICharacterFileQueries>()).Export(owner, id);
        string history = store.InspectOriginHistoryDigest(exported.Bytes, exported.Snapshot.RuleEnvironment.Binding)
            ?? throw new InvalidOperationException("The received fixture must carry real signed Core history.");
        return (exported, history);
    }

    private static readonly Guid ReceivedSkillGroupId = Guid.Parse("aaaaaaaa-1111-2222-3333-bbbbbbbbbbbb");

    private static string PrepareReceivedSkillGroupImport(string sources, string xml)
    {
        // Change only synthetic inputs before sender admission. Resolve identities
        // from the installed SR5 sources; the receiver never gets these files.
        var character = XElement.Parse(xml);
        string profileId = character.Element("settings")!.Value;
        Require(profileId == CharacterCreationBootstrapProfiles.PrioritySettingsProfileId,
            "The skill-group sender must use the current Priority profile.");
        string settingsFile = CharacterCreationBootstrapProfiles.SettingsSourceFile(profileId);
        var profile = XElement.Load(Path.Combine(sources, "data", settingsFile))
            .Descendants("setting").Single(row => row.Element("id")?.Value == profileId);
        Require(profile.Element("karmacost")?.Element("karmaimproveskillgroup")?.Value == "5",
            "The received skill-group fixture requires the real default improve multiplier 5.");
        foreach (var (directory, multiplier) in new[] { ("First", 6), ("Second", 7) })
        {
            string path = Path.Combine(sources, "customdata", directory, "amend_" + settingsFile);
            Require(Directory.Exists(Path.GetDirectoryName(path)!) && !File.Exists(path),
                "Expected an existing ordered overlay without a settings amendment.");
            new XElement("chummer", new XElement("settings", new XElement("setting",
                new XElement("id", profileId), new XElement("karmacost",
                    new XElement("karmaimproveskillgroup", new XAttribute("amendoperation", "replace"), multiplier)))))
                .Save(path);
        }
        var members = XElement.Load(Path.Combine(sources, "data", "skills.xml")).Element("skills")!
            .Elements("skill").Where(row => row.Element("skillgroup")?.Value == "Electronics").ToArray();
        Require(members.Select(row => row.Element("name")!.Value).OrderBy(name => name, StringComparer.Ordinal)
                .SequenceEqual(new[] { "Computer", "Hardware", "Software" })
            && members.All(row => Guid.TryParse(row.Element("id")?.Value, out var id) && id != Guid.Empty),
            "The received skill-group fixture requires all three canonical Electronics members.");
        character.SetElementValue("karma", 40);
        character.Elements("newskills").Remove();
        character.Add(new XElement("newskills", new XElement("skills", members.Select(member =>
            new XElement("skill", new XElement("guid", Guid.NewGuid()), new XElement("suid", member.Element("id")!.Value),
                new XElement("name", member.Element("name")!.Value), new XElement("isknowledge", "False"),
                new XElement("skillcategory", member.Element("category")!.Value),
                new XElement("base", 0), new XElement("karma", 0), new XElement("specs")))),
            new XElement("knoskills"), new XElement("groups", new XElement("group",
                new XElement("id", ReceivedSkillGroupId), new XElement("name", "Electronics"),
                new XElement("base", 2), new XElement("karma", 0), new XElement("isbroken", "False")))));
        return character.ToString(SaveOptions.DisableFormatting);
    }

    private static async Task ExerciseReceivedSkillGroupAsync(NativeRewardRuntime runtime,
        IOwnerContextLeaseAccessor owners, OwnerContextStamp owner, CharacterWorkspaceId id, string packet, string phase)
    {
        Require(phase is "receive" or "reopen" or "purchase-reopen", "Unknown received skill-group phase.");
        var coordinator = runtime.Coordinator;
        bool Current() => owners.Capture() == owner && coordinator.State.WorkspaceId == id
            && coordinator.IsCareerNavigationOwnerCurrent(owner) && coordinator.State.ConflictState is null;
        Require(Current() && owner.IsValid && !owner.Owner.IsLocalSingleUser,
            "Received skill groups require the current authenticated runner.");
        await coordinator.AutomaticSavedRunnerSync.WaitAsync(TimeSpan.FromSeconds(10));
        string recordPath = RetainedSavedRunnerPath(runtime.StateDirectory, id);
        byte[] before = File.ReadAllBytes(recordPath);
        var presenter = new RunnerSessionSr5CareerSkillGroupPresenter(coordinator);
        var ownerAuthority = coordinator.CreateSkillGroupCheckpointOwnerAuthority();
        var authority = new Sr5CareerSkillGroupCoordinator(presenter, ownerAuthority);
        var editor = await authority.PrepareAsync()
            ?? throw new InvalidOperationException("PrepareCurrentCareerSkillGroupsAsync did not admit the received retained runner.");
        Require(editor.WorkspaceId == id && editor.OmittedSkillGroupCount == 0 && editor.SkillGroups.Count == 1,
            "ReadCurrentSkillGroups must admit the exact retained Electronics group without omitted targets.");
        var quote = editor.SkillGroups.Single();
        Require(quote.Identity.InternalId == ReceivedSkillGroupId && quote.Name == "Electronics",
            "The received quote selected a different saved group.");
        var live = new Sr5CareerSkillGroupLiveCheckpointAuthority(ownerAuthority, editor, () => presenter.Binding,
            Current, () => coordinator.TryAcquireDamageJournalOwner(owner, id, out var lease) ? lease : null);
        var checkpoints = Sr5CareerSkillGroupCheckpointStore.CreateDefault(live);
        string receiptPath = Path.Combine(packet, "received-skill-group-receipt.json");
        string appliedPath = Path.Combine(packet, "received-skill-group-checkpoint.json");
        string savedPath = Path.Combine(packet, "received-skill-group-record.json");
        if (phase == "purchase-reopen")
        {
            Require(File.ReadAllText(Path.Combine(packet, "received-skill-group-writer-pid")) != Environment.ProcessId.ToString(),
                "Skill-group recovery must run in another process.");
            Require(before.AsSpan().SequenceEqual(File.ReadAllBytes(savedPath)),
                "The second offline reopen changed the saved skill-group operation.");
            Require(checkpoints.TryRead(out var applied, out var blocker)
                && applied.Phase == Sr5CareerCheckpointPhase.Applied
                && JsonSerializer.Serialize(applied) == File.ReadAllText(appliedPath),
                "Cold skill-group recovery lost its exact durable checkpoint: " + blocker);
            var recovery = await authority.ResolveAsync(applied, checkpoints);
            Require(recovery.Status == Sr5CareerSkillGroupRecoveryStatus.AppliedVerified
                && JsonSerializer.Serialize(recovery.Receipt) == File.ReadAllText(receiptPath),
                "Cold current-authority lookup did not recover the exact saved skill-group receipt.");
            var replay = await coordinator.AdvanceCurrentCareerSkillGroupAsync(applied.Draft.ToCommand());
            Require(replay?.Outcome == CharacterCareerSkillGroupAdvanceServiceOutcome.Replayed
                && JsonSerializer.Serialize(replay.Receipt) == File.ReadAllText(receiptPath),
                "Repeating the exact received skill-group command did not resolve as Replayed.");
            await RequireSavedAsync();
            NoWrite(before, "Cold receipt lookup or repeated confirmation charged the group again.");
            return;
        }

        RequireReceivedAmendedEdit(runtime, owners, owner, id, packet);
        Require(editor.ContentRevision == 3 && quote.GroupRating == 2 && quote.TargetGroupRating == 3
            && quote.AvailableKarma == 40 && quote.KarmaCost == 21 && quote.CanAdvance,
            "Retained ordered settings must quote 3 x 7 = 21 Karma, not default 15 or reversed-overlay 18.");
        Require(!checkpoints.TryRead(out _, out _), "A new received runner unexpectedly has a skill-group checkpoint.");
        NoWrite(before, "Loading the received skill-group quote changed the saved runner.");
        if (phase == "receive") return;

        Require(Sr5CareerSkillGroupDraft.TryCreate(editor, quote, ownerAuthority.CurrentOwnerId, Guid.NewGuid(),
            new DateTime(2081, 6, 3, 19, 30, 0, DateTimeKind.Unspecified), out var draft, out var draftBlocker),
            "Could not bind the exact current skill-group review: " + draftBlocker);
        Require(draft.IsExact() && draft.Plan.SavedCharacterKarma == 19 && draft.ActionPlan.CostQuote.KarmaCost == 21,
            "The reviewed skill-group plan lost the amended cost or projected balance.");
        Require(checkpoints.TryCreate(Sr5CareerSkillGroupCheckpoint.FromDraft(draft), out var reviewed, out var error),
            "Could not persist Reviewed skill-group checkpoint: " + error);
        NoWrite(before, "Reviewing the received skill-group advance wrote the runner before apply.");
        Require(checkpoints.TryBeginApply(Sr5CareerSkillGroupCheckpointCas.From(reviewed), out var applying, out error),
            "Could not persist Applying skill-group checkpoint: " + error);
        NoWrite(before, "Beginning the received skill-group apply changed the runner before dispatch.");
        var originalXml = XElement.Parse(ReadRetainedSavedRunnerSources(runtime, owners, owner, id).Saved.Document.Content);
        int expensesBefore = originalXml.Element("expenses")?.Elements("expense").Count() ?? 0;
        File.WriteAllText(Path.Combine(packet, "received-skill-group-expenses-before"), expensesBefore.ToString(CultureInfo.InvariantCulture));
        File.WriteAllText(Path.Combine(packet, "received-skill-group-members.xml"),
            originalXml.Element("newskills")!.Element("skills")!.ToString(SaveOptions.DisableFormatting));
        var result = await authority.ApplyAsync(draft, applying, checkpoints);
        Require(result.Status == Sr5CareerSkillGroupApplyStatus.Applied && result.SavedContentRevision == 4 && result.Receipt is not null,
            "The actual current retained skill-group apply did not resolve Applied: " + result.Message);
        Require(checkpoints.TryRecordAuthoritativeResolution(Sr5CareerSkillGroupCheckpointCas.From(applying),
            result.Resolution, out var completed, out error), "Could not persist Applied skill-group receipt: " + error);
        File.WriteAllText(receiptPath, JsonSerializer.Serialize(result.Receipt));
        File.WriteAllText(appliedPath, JsonSerializer.Serialize(completed));
        File.WriteAllText(Path.Combine(packet, "received-skill-group-writer-pid"), Environment.ProcessId.ToString());
        await coordinator.AutomaticSavedRunnerSync.WaitAsync(TimeSpan.FromSeconds(10));
        byte[] saved = File.ReadAllBytes(recordPath);
        var duplicate = await coordinator.AdvanceCurrentCareerSkillGroupAsync(draft.ToCommand());
        Require(duplicate?.Outcome == CharacterCareerSkillGroupAdvanceServiceOutcome.Replayed
            && JsonSerializer.Serialize(duplicate.Receipt) == File.ReadAllText(receiptPath),
            "Same-process received skill-group confirmation did not resolve as Replayed.");
        await RequireSavedAsync();
        NoWrite(saved, "A duplicate skill-group confirmation or fresh quote changed the saved operation.");
        File.WriteAllBytes(savedPath, saved);

        void NoWrite(byte[] expected, string message) => Require(File.ReadAllBytes(recordPath).AsSpan().SequenceEqual(expected), message);
        async Task RequireSavedAsync()
        {
            var (savedRunner, sources) = ReadRetainedSavedRunnerSources(runtime, owners, owner, id);
            var next = await authority.PrepareAsync();
            var nextQuote = next?.SkillGroups.Single();
            var xml = XElement.Parse(savedRunner.Document.Content);
            var group = xml.Element("newskills")!.Element("groups")!.Elements("group").Single();
            Require(Current() && savedRunner.ContentRevision == 4 && savedRunner.SavedRevision == 4
                && coordinator.State.ContentRevision == 4 && coordinator.State.SavedRevision == 4
                && sources == File.ReadAllText(Path.Combine(packet, "retained-sources.json"))
                && next is { ContentRevision: 4, OmittedSkillGroupCount: 0 }
                && nextQuote is { GroupRating: 3, TargetGroupRating: 4, AvailableKarma: 19, KarmaCost: 28 }
                && nextQuote.Identity.InternalId == ReceivedSkillGroupId
                && (int?)xml.Element("karma") == 19 && (decimal?)xml.Element("nuyen") == 1000m
                && (Guid?)group.Element("id") == ReceivedSkillGroupId
                && (int?)group.Element("base") == 2 && (int?)group.Element("karma") == 1
                && XNode.DeepEquals(xml.Element("newskills")!.Element("skills"),
                    XElement.Parse(File.ReadAllText(Path.Combine(packet, "received-skill-group-members.xml"))))
                && xml.Element("expenses")!.Elements("expense").Count() == 1 + int.Parse(
                    File.ReadAllText(Path.Combine(packet, "received-skill-group-expenses-before")), CultureInfo.InvariantCulture)
                && xml.Element("notes")?.Value == "Offline original modification"
                && xml.Element("gamenotes")?.Value == "Offline retained game notes"
                && xml.Element("groupnotes")?.Value == "Offline retained group notes",
                "The received skill-group operation lost rank 3, 19 Karma, its single expense, metadata or retained rules.");
            RequireReceivedAmendedReceipt(runtime, owners, owner, id, packet);
        }
    }

    private static async Task CheckReceivedSkillGroupReturnAsync(NativeRewardRuntime runtime,
        NativeContinuationAccount account, OwnerContextStamp owner, CharacterWorkspaceId id, string packet,
        ReceivedSkillGroupReturnTransport transport, bool conflict = false)
    {
        byte[] before = File.ReadAllBytes(RetainedSavedRunnerPath(runtime.StateDirectory, id));
        var saved = ReadRetainedSavedRunnerSources(runtime, account.Owner, owner, id).Saved;
        using var record = JsonDocument.Parse(before);
        transport.ExpectedDocument = saved.Document;
        transport.ExpectedEnvironment = record.RootElement.GetProperty("RetainedRuleSources")
            .GetProperty("CurrentEnvironment").Deserialize<WorkspaceCurrentRuleEnvironmentBinding>()!;
        account.Rows = new JsonArray(JsonNode.Parse(File.ReadAllText(Path.Combine(packet, "received-remote.json"))));
        account.OfflineContinuation = false;
        transport.Remote = (await ((IAndroidWorkspaceContinuationTransport)account.Service).ListContinuationsAsync(owner)).Single();
        Require(transport.Remote.RemoteRevision == 1 && transport.Remote.ServerToken == new string('b', 64)
            && transport.Remote.Character.WorkspaceId == id.Value,
            "Return sync lost the received remote baseline.");
        var journal = new AndroidRuleEnvironmentTransferJournal(runtime.StateDirectory);
        var baseline = journal.ReadRoamingBase(owner, id)
            ?? throw new InvalidDataException("The cold received runner lost its durable baseline.");
        Require(baseline.Revision == transport.Remote.RemoteRevision && baseline.Token == transport.Remote.ServerToken
            && baseline.AdoptionReceipt is not null && baseline.AdoptionTransfer == transport.Remote.RuleEnvironment,
            "Return sync must begin with the original received baseline and adoption lineage.");
        string baselineBefore = JsonSerializer.Serialize(baseline);
        // A competing writer republishes the received snapshot at a newer CAS.
        // Keep its complete retained rules/content distinct from our rank-3 edit.
        if (conflict) transport.CompetingRemote = transport.Remote with { RemoteRevision = 2, ServerToken = new string('d', 64) };
        string competingBefore = JsonSerializer.Serialize(transport.CompetingRemote);
        transport.Enabled = true;
        var sync = (AndroidWorkspaceContinuationRoamingSync)runtime.Services.GetRequiredService<IDesktopWorkspaceRoamingSync>();
        await runtime.Coordinator.SyncSavedRunnerAsync();
        if (conflict)
        {
            RequireConflictPreserved();
            // Prove the retained rules, applied checkpoint and exact receipt still
            // support the actual skill-group route after the CAS refusal.
            await ExerciseReceivedSkillGroupAsync(runtime, account.Owner, owner, id, packet, "purchase-reopen");
            int reads = transport.ListReads;
            await runtime.Coordinator.SyncSavedRunnerAsync();
            Require(transport.ListReads > reads, "Repeated Sync did not inspect the competing remote state.");
            RequireConflictPreserved();
            Console.WriteLine("PASS cold received skill-group return: matching roster then CAS conflict; local lineage/rules/receipt retained, no overwrite or retry");
            return;
        }

        void RequireConflictPreserved()
        {
            Require(transport.Attempts == 1 && transport.Conflicts == 1 && transport.ListReads >= 2
                && transport.Recoveries == 0 && transport.LegacyAttempts == 0
                && JsonSerializer.Serialize(transport.Remote) == competingBefore
                && JsonSerializer.Serialize(journal.ReadRoamingBase(owner, id)) == baselineBefore
                && sync.ReadPendingSync(owner, id) == false && journal.ReadRoamingWrite(owner, id) is null
                && runtime.Coordinator.ShouldOfferSavedRunnerSync
                && runtime.Coordinator.CurrentSavedRunnerSyncConflict is not null
                && runtime.Coordinator.Notice == PhoneStrings.Get("SyncSavedConflict",
                    "Saved on this device. The online copy conflicts with this runner. Keep both copies and review the online runner.")
                && File.ReadAllBytes(RetainedSavedRunnerPath(runtime.StateDirectory, id)).AsSpan().SequenceEqual(before)
                && account.UnexpectedContinuationWrites == 0,
                "A received return conflict claimed success, lost local lineage, advanced its base or overwrote/retried the competing remote.");
            // Refusal retires the pending write. Use the original that the
            // transport verified against the journal while the write was live.
            var original = transport.DispatchedOriginal
                ?? throw new InvalidDataException("The refused received return lost its original request.");
            Require(original.ExpectedRevision == baseline.Revision && original.ExpectedToken == baseline.Token
                && journal.ReadOriginalOutcome(owner, original) is
                    { Status: "conflicted", RejectionStatusCode: 409, Revision: null, Token: null },
                "The received return must retain a definitive CAS refusal, never a successful publication receipt.");
            RequireReceivedAmendedReceipt(runtime, account.Owner, owner, id, packet);
        }
        Require(transport.Attempts == 1 && transport.Recoveries == 0 && transport.LegacyAttempts == 0
            && transport.Remote.RemoteRevision == 2 && transport.Remote.ServerToken == new string('c', 64)
            && sync.ReadPendingSync(owner, id) == false && !runtime.Coordinator.ShouldOfferSavedRunnerSync
            && File.ReadAllBytes(RetainedSavedRunnerPath(runtime.StateDirectory, id)).AsSpan().SequenceEqual(before),
            "Return sync did not confirm the real skill-group operation once against its received base: " + sync.RecoveryMessage);
        await runtime.Coordinator.SyncSavedRunnerAsync();
        Require(transport.Attempts == 1 && transport.Recoveries == 0 && transport.LegacyAttempts == 0
            && sync.ReadPendingSync(owner, id) == false && !runtime.Coordinator.ShouldOfferSavedRunnerSync
            && File.ReadAllBytes(RetainedSavedRunnerPath(runtime.StateDirectory, id)).AsSpan().SequenceEqual(before)
            && account.UnexpectedContinuationWrites == 0,
            "The confirmed skill-group return failed to advance its baseline or replayed a publication.");
        Console.WriteLine("PASS simulated skill-group return: actual retained archive/content, received CAS 1 to 2, repeated sync does not publish");
    }

    // Only the remote publication response is controlled. Reuse the existing
    // private archive importer and production journal to inspect the real request.
    private sealed class ReceivedSkillGroupReturnTransport(NativeContinuationAccount account,
        ICharacterFileQueries queries, string stateDirectory) : IAndroidWorkspaceContinuationTransport
    {
        private readonly RetainedSyncInterruptedTransport _capture = new(account.Service, queries, stateDirectory);
        internal bool Enabled;
        internal AndroidWorkspaceContinuationItem? Remote, CompetingRemote;
        private AndroidWorkspaceContinuationItem? _listed;
        internal AndroidRuleEnvironmentTransferJournal.OriginalPublication? DispatchedOriginal;
        internal int ListReads, Conflicts;
        internal WorkspaceDocument? ExpectedDocument;
        internal WorkspaceCurrentRuleEnvironmentBinding? ExpectedEnvironment;
        internal int Attempts, Recoveries, LegacyAttempts;

        public Task<IReadOnlyList<AndroidWorkspaceContinuationItem>> ListContinuationsAsync(
            OwnerContextStamp owner, CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();
            Require(account.Owner.Capture() == owner, "Received skill-group return changed its account owner.");
            if (!Enabled) return ((IAndroidWorkspaceContinuationTransport)account.Service).ListContinuationsAsync(owner, ct);
            ListReads++;
            _listed = Remote;
            return Task.FromResult<IReadOnlyList<AndroidWorkspaceContinuationItem>>([Remote!]);
        }

        public async Task<AndroidWorkspaceContinuationWriteResult> PublishOriginalContinuationAsync(
            OwnerContextStamp owner, Guid operation, WorkspaceContinuationExport continuation,
            WorkspaceRuleEnvironmentTransfer? transfer, ReadOnlyMemory<byte> bytes,
            long expectedRevision, string? expectedToken, CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();
            Require(Enabled && account.Owner.Capture() == owner && ++Attempts == 1 && Recoveries == 0
                && operation != Guid.Empty && Remote is { RemoteRevision: 1 }
                && ListReads >= 2 && ReferenceEquals(_listed, Remote)
                && expectedRevision == 1 && expectedToken == new string('b', 64)
                && Remote.ServerToken == expectedToken && Remote.Character.WorkspaceId == continuation.Snapshot.Workspace.Id.Value
                && continuation.Snapshot.OwnerId == owner.Owner.NormalizedValue
                && ExpectedDocument is not null && ExpectedEnvironment is not null
                && JsonSerializer.Serialize(continuation.Snapshot.Workspace.Document) == JsonSerializer.Serialize(ExpectedDocument),
                "Return publication changed the original received baseline, owner or actual saved skill-group content.");
            await _capture.CaptureInterruptedPublicationAsync(owner, operation, continuation, transfer, bytes,
                expectedRevision, expectedToken, ct);
            Require(_capture.LegacyAttempts == 0 && _capture.Attempts == 1
                && _capture.Environment is { ContentRevision: 4, SavedRevision: 4 }
                && JsonSerializer.Serialize(_capture.Environment) == JsonSerializer.Serialize(ExpectedEnvironment),
                "Return publication omitted the real retained operation revision or changed its full rule binding.");
            var journal = new AndroidRuleEnvironmentTransferJournal(stateDirectory);
            using var writer = journal.Enter();
            var original = journal.ReadOriginalPublication(owner, continuation.Snapshot.Workspace.Id, operation)
                ?? throw new InvalidDataException("The real skill-group return request was not retained.");
            Require(journal.OriginalWasDispatched(owner, operation) && original.ExpectedRevision == expectedRevision
                && original.ExpectedToken == expectedToken && original.Submitted.Environment == transfer
                && original.Submitted.Digest == continuation.SnapshotDigest && journal.ReadOriginalOutcome(owner, original) is null,
                "The skill-group return journal does not own the exact dispatched request.");
            DispatchedOriginal = original;
            // Change the remote only after the authoritative list and real archive
            // preparation. Apply the server's CAS against this competing state.
            if (CompetingRemote is not null)
            {
                Require(CompetingRemote.RuleEnvironment is not null && CompetingRemote.RuleEnvironment != transfer,
                    "The competing remote must retain content/rules distinct from the local skill-group edit.");
                Remote = CompetingRemote;
            }
            if (Remote!.RemoteRevision != expectedRevision || Remote.ServerToken != expectedToken)
            {
                Conflicts++;
                journal.RecordOriginalOutcome(owner, original, new(original.Digest, "conflicted", null, null, 409));
                return new(AndroidWorkspaceContinuationWriteOutcome.Conflict, OriginalOperationId: operation,
                    DefinitivePublicationRefusal: true);
            }
            string token = new('c', 64);
            journal.RecordOriginalOutcome(owner, original, new(original.Digest, "committed", 2, token, null));
            Remote = Remote! with { Continuation = null, RemoteRevision = 2, ServerToken = token, RuleEnvironment = transfer };
            return new(AndroidWorkspaceContinuationWriteOutcome.Applied, 2, token, OriginalOperationId: operation);
        }

        public Task<AndroidWorkspaceContinuationWriteResult> RecoverOriginalContinuationAsync(
            OwnerContextStamp owner, CharacterWorkspaceId id, Guid operation, CancellationToken ct = default)
        {
            Recoveries++;
            throw new InvalidOperationException("A confirmed skill-group return must not recover or repeat a publication.");
        }

        public Task<AndroidWorkspaceContinuationWriteResult> UpsertContinuationAsync(
            OwnerContextStamp owner, WorkspaceContinuationExport continuation, long expectedRevision, string? expectedToken,
            CancellationToken ct = default)
        {
            LegacyAttempts++;
            throw new InvalidOperationException("A retained skill-group return must not publish without its rules.");
        }
    }

    // The received fixture has a real typed preparation before its metadata edit.
    // Keep its revision-3 / revision-4 controls separate from the revision-2 /
    // revision-3 checks used by the original retained-runner scenarios.
    private static async Task<CharacterCareerGearPurchaseReceipt> PurchaseReceivedAmendedGearAsync(
        NativeRewardRuntime runtime, IOwnerContextLeaseAccessor owners, OwnerContextStamp owner,
        CharacterWorkspaceId id, string packet)
    {
        var coordinator = runtime.Coordinator;
        bool Current() => owners.Capture() == owner && coordinator.State.WorkspaceId == id;
        CharacterCareerGearPurchaseReceipt? receipt = null;
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            var career = new Sr5CareerWizardPage(coordinator);
            var navigation = new NavigationPage(career);
            NativePageBase? appeared = null;
            async Task ActivateAsync()
            {
                if (ReferenceEquals(appeared, navigation.CurrentPage)) return;
                if (appeared is not null) IssuedPageLifecycle(appeared, "OnDisappearing");
                var page = (NativePageBase)navigation.CurrentPage;
                appeared = page;
                // Managed navigation has no Android handler to deliver lifecycle events.
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                await ui.DrainDispatchedAsyncVoidAsync();
            }
            T Find<T>(string automationId) where T : Element => IssuedElements(navigation.CurrentPage).OfType<T>()
                .SingleOrDefault(element => element.AutomationId == automationId)
                ?? throw new InvalidOperationException("Missing " + automationId + " on " + navigation.CurrentPage.GetType().Name
                    + ": " + string.Join(" | ", IssuedElements(navigation.CurrentPage).OfType<Label>().Select(label => label.Text)));
            object? Field(string name) => navigation.CurrentPage.GetType()
                .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(navigation.CurrentPage);
            async Task Click(Button button)
            {
                Require(button.IsEnabled && button.IsVisible, "The received-runner route is unavailable: " + button.AutomationId);
                await ui.DrainDispatchedAsyncVoidAsync();
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked()));
                await ui.DrainDispatchedAsyncVoidAsync();
                await ActivateAsync();
            }
            Task ClickId(string automationId) => Click(Find<Button>(automationId));
            void RequireAmount(string automationId, string format, decimal amount)
            {
                var label = Find<Label>(automationId);
                Require(label.IsVisible && label.Text == Sr5CareerFlowStrings.Format(format, amount.ToString(CultureInfo.CurrentCulture)),
                    "The received-runner gear page did not render the expected amount: " + automationId + "; " + label.Text);
            }
            try
            {
                Require(Current() && coordinator.CanEnterCareerGearPurchase && coordinator.CanEnterCareerCommerce,
                    "The cold retained Career runner cannot enter native Buy gear.");
                await ActivateAsync();
                await ClickId(Sr5CareerRunCapabilityCatalog.CyberwareCommerceRoute);
                Require(navigation.CurrentPage is Sr5CareerCommerceHubPage, "Career did not navigate to the actual commerce hub.");
                await ClickId("sr5-career-purchase-gear");
                Require(navigation.CurrentPage is CareerGearPurchasePage && navigation.Navigation.NavigationStack.Count == 3,
                    "The received runner did not reach the actual Buy gear page through Career navigation.");
                var screen = Field("_screen") as CareerGearPurchaseScreen
                    ?? throw new InvalidOperationException("Native retained gear page loading returned no screen.");
                Require(screen.Entry.Owner == owner && screen.Entry.Runner.WorkspaceId == id
                    && screen.Entry.Runner.ContentRevision == 3 && screen.Entry.Runner.SavedRevision == 3
                    && screen.Pending is null && screen.CatalogResult is
                        { Outcome: CharacterCareerGearPurchaseOutcome.Available, Blockers.Count: 0, Catalog: not null },
                    $"Native retained gear catalog unavailable or incorrectly bound: {screen.CatalogResult?.Outcome}; {JsonSerializer.Serialize(screen.CatalogResult?.Blockers)}");
                var sourceId = Guid.Parse("22222222-2222-2222-2222-222222222222");
                var row = screen.CatalogResult!.Catalog!.Rows.Single(candidate => candidate.SourceId == sourceId);
                Find<Entry>("sr5-career-gear-search").Text = row.Name;
                await ClickId("sr5-career-gear-find");
                Require(screen.Input is null && IssuedElements(navigation.CurrentPage).OfType<Label>()
                    .Any(label => label.IsVisible && label.Text == row.Name), "Search must show the amended item without selecting it.");
                await ClickId("sr5-career-gear-select-0");
                Require(ReferenceEquals(screen.Input?.Row, row), "The rendered item button did not select the actual amended catalog row.");
                // TextChanged must configure the real screen before returning to no markup.
                var quantity = Find<Entry>("sr5-career-gear-quantity");
                var markup = Find<Entry>("sr5-career-gear-markup");
                Require(quantity.IsVisible && quantity.IsEnabled && quantity.Text == "1"
                    && markup.IsVisible && markup.IsEnabled && !markup.IsReadOnly,
                    "The amended gear page must show one item and an editable markup entry.");
                markup.Text = "5";
                Require(screen.Input is { Quantity: "1", MarkupPercent: "5" }, "Rendered gear inputs did not update the actual draft.");
                markup.Text = "0";
                Require(screen.Input is { Rating: 0, Quantity: "1", MarkupPercent: "0", BlackMarketDiscount: false },
                    "The amended native gear options were not restored through their rendered controls.");
                await ClickId("sr5-career-gear-preview");
                var review = Field("_review") as CareerGearPurchaseReview
                    ?? throw new InvalidOperationException("Native retained gear page did not offer an explicit review.");
                Require(ReferenceEquals(review.Screen, screen) && review.Preview.Quote.Source.SourceId == sourceId
                    && review.Preview.Quote.TotalCost == 80m && review.Preview.Quote.NuyenBefore == 1000m
                    && review.Preview.Quote.NuyenAfter == 920m && review.Preview.Command.Request.Quantity == 1m
                    && !review.Preview.Command.ExplicitlyConfirmed,
                    "Native Buy gear did not quote the ordered retained amendments at 80 instead of 50.");
                RequireAmount("sr5-career-gear-cost", "Quoted cost: {0} Nuyen", 80m);
                RequireAmount("sr5-career-gear-balance-before", "Nuyen before purchase: {0}", 1000m);
                RequireAmount("sr5-career-gear-balance-after", "Projected Nuyen after purchase: {0}", 920m);
                Require(Find<Button>("sr5-career-gear-cancel").IsEnabled && Field("_completedPurchase") is null,
                    "The actual purchase review must allow cancellation before anything is saved.");
                RequireReceivedAmendedEdit(runtime, owners, owner, id, packet);
                Require(File.ReadAllBytes(RetainedSavedRunnerPath(runtime.StateDirectory, id)).AsSpan()
                    .SequenceEqual(File.ReadAllBytes(Path.Combine(packet, "retained-record.json"))),
                    "Loading or reviewing native gear changed the saved runner before confirmation.");
                var before = ReadRetainedSavedRunnerSources(runtime, owners, owner, id).Saved;
                Require(XElement.Parse(before.Document.Content).Element("gears")?.Elements("gear")
                    .Any(gear => (string?)gear.Element("sourceid") == sourceId.ToString("D")) != true,
                    "The amended purchase fixture already owns this item.");

                var confirm = Find<Button>("sr5-career-gear-confirm");
                Require(confirm.IsVisible && confirm.IsEnabled, "The actual gear review has no usable confirmation button.");
                Task<CareerGearPurchaseResolution?>? duplicate = null;
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() =>
                {
                    ((IButtonController)confirm).SendClicked();
                    ((IButtonController)confirm).SendClicked();
                    // Retain the coordinator's queued, same-review replay check as well as the real double tap.
                    duplicate = coordinator.ConfirmCareerGearPurchaseAsync(review, Current, default);
                }));
                Require(await duplicate! is null, "A repeated native confirmation dispatched the purchase again.");
                await ui.DrainDispatchedAsyncVoidAsync();
                var result = Field("_completedPurchase") as CareerGearPurchaseResolution;
                Require(result is { Status: CareerGearPurchaseStatus.Saved, Pending: null, Receipt: not null },
                    $"Native retained gear confirmation did not resolve Saved: {result?.Status}; {coordinator.Notice}");
                receipt = result!.Receipt!;
                Require(receipt.Command == (review.Preview.Command with { ExplicitlyConfirmed = true })
                    && receipt.CommittedWorkspaceRevision == before.ContentRevision + 1,
                    "The native purchase receipt is not the exact confirmed command and next actual revision.");
                Require(Find<Label>("sr5-career-gear-notice").Text == Sr5CareerFlowStrings.Text("Gear purchase saved.")
                    && Find<Label>("sr5-career-gear-saved-item").Text == row.Name
                    && !IssuedElements(navigation.CurrentPage).Any(element => element.AutomationId == "sr5-career-gear-confirm"),
                    "The real gear page did not replace confirmation with the saved item and outcome.");
                RequireAmount("sr5-career-gear-saved-cost", "Paid: {0} Nuyen", 80m);
                RequireAmount("sr5-career-gear-saved-balance", "Nuyen after purchase: {0}", 920m);
                RequireReceivedAmendedPurchase(runtime, owners, owner, id, packet, receipt);
                byte[] saved = File.ReadAllBytes(RetainedSavedRunnerPath(runtime.StateDirectory, id));
                await Click(confirm); // A retained callback from the previous render cannot purchase again.
                Require(ReferenceEquals(Field("_completedPurchase"), result)
                    && File.ReadAllBytes(RetainedSavedRunnerPath(runtime.StateDirectory, id)).AsSpan().SequenceEqual(saved),
                    "The detached gear confirmation changed the saved outcome or repeated the transaction.");
            }
            finally
            {
                if (appeared is not null) IssuedPageLifecycle(appeared, "OnDisappearing");
                await ui.DrainDispatchedAsyncVoidAsync();
            }
        });
        return receipt ?? throw new InvalidOperationException("The actual received-runner gear page produced no purchase receipt.");
    }

    private static void RequireReceivedAmendedPurchase(NativeRewardRuntime runtime, IOwnerContextLeaseAccessor owners,
        OwnerContextStamp owner, CharacterWorkspaceId id, string packet, CharacterCareerGearPurchaseReceipt receipt)
    {
        byte[] record = File.ReadAllBytes(RetainedSavedRunnerPath(runtime.StateDirectory, id));
        var (saved, sources) = ReadRetainedSavedRunnerSources(runtime, owners, owner, id);
        Require(sources == File.ReadAllText(Path.Combine(packet, "retained-sources.json"))
            && receipt.CommittedWorkspaceRevision == 4 && saved.ContentRevision == 4 && saved.SavedRevision == 4
            && runtime.Coordinator.State.WorkspaceId == id
            && runtime.Coordinator.State.ContentRevision == 4 && runtime.Coordinator.State.SavedRevision == 4,
            "The actual native purchase lost its saved revision or original ordered retained sources.");
        RequireRetainedPurchasedGear(saved.Document.Content, receipt);
        var purchases = (WorkspaceCharacterCareerGearPurchaseService)runtime.Services
            .GetRequiredService<ICharacterCareerGearPurchaseService>();
        var lookup = purchases.RunWithOwnerLease(owners, owner, current => current.Lookup(owner.Owner, id,
            receipt.Command.Request.OperationId, receipt.CommandDigest));
        Require(lookup.Outcome is CharacterCareerGearPurchaseOutcome.Applied or CharacterCareerGearPurchaseOutcome.Replayed
            && lookup.Receipt is not null && CharacterCareerGearPurchaseTransaction.IsCoherent(lookup.Receipt)
            && JsonSerializer.Serialize(lookup.Receipt) == JsonSerializer.Serialize(receipt)
            && new CareerGearPurchaseJournal(Path.Combine(runtime.StateDirectory, "career-gear-purchases")).Read(owner, id) is null
            && File.ReadAllBytes(RetainedSavedRunnerPath(runtime.StateDirectory, id)).AsSpan().SequenceEqual(record),
            "Durable native purchase lookup lost the exact receipt, left pending custody or changed the runner.");
    }

    private static void RequireReceivedAmendedEdit(NativeRewardRuntime runtime, IOwnerContextLeaseAccessor owners,
        OwnerContextStamp owner, CharacterWorkspaceId id, string packet)
    {
        var (saved, sources) = ReadRetainedSavedRunnerSources(runtime, owners, owner, id);
        Require(sources == File.ReadAllText(Path.Combine(packet, "retained-sources.json")),
            "Offline edit/save or process restart replaced the captured SR5 source identities.");
        var xml = XElement.Parse(saved.Document.Content);
        Require(saved.ContentRevision == 3 && saved.SavedRevision == 3
            && runtime.Coordinator.State.WorkspaceId == id
            && runtime.Coordinator.State.ContentRevision == 3 && runtime.Coordinator.State.SavedRevision == 3
            && xml.Element("nuyen")?.Value == "1000"
            && xml.Element("customdatadirectorynames")?.Elements("directoryname").Select(item => item.Value)
                .SequenceEqual(new[] { "Seed9967", "First", "Second" }) == true
            && xml.Element("notes")?.Value == "Offline original modification"
            && xml.Element("gamenotes")?.Value == "Offline retained game notes"
            && xml.Element("groupnotes")?.Value == "Offline retained group notes",
            "The admitted retained runner lost the native notes edit or exact durable revision on reopen.");
    }

    // Isolated remote endpoint only. Core verifies the issuer pin, actual origin
    // possession, history, downloaded bytes and restore; no receipt is fabricated.
    private sealed class ReceivedAmendedTransport(ECDsa issuer, string issuerId, OwnerContextStamp owner)
        : IWorkspaceOriginEnrollmentTransport
    {
        private readonly object _gate = new();
        private readonly Guid _epoch = Guid.NewGuid();
        private readonly Dictionary<Guid, WorkspaceOriginOperation> _operations = new();
        private readonly Dictionary<string, WorkspaceOriginBinding> _origins = new(StringComparer.Ordinal);
        private readonly HashSet<string> _references = new(StringComparer.Ordinal);
        private WorkspaceRoamingRuleEnvironmentExport? _exported;
        private string? _history, _senderOrigin;
        internal int Begins, Proofs, HistoryReads, ChunkReads;

        internal void Receive(WorkspaceRoamingRuleEnvironmentExport exported, string history)
        {
            lock (_gate)
            {
                Require(_exported is null && _origins.Count == 1 && WorkspaceOriginProtocol.Hash(history),
                    "Receive requires the enrolled sender and its actual exported history.");
                _senderOrigin = _origins.Keys.Single();
                _exported = exported;
                _history = history;
            }
        }

        // The sender uses Core's public enrollment client. Both installations
        // enter the issuer snapshot only after proving their own private origin.
        public Task<T> SendAsync<T>(string action, WorkspaceOriginRequest request, WorkspaceOriginProof? proof,
            CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            lock (_gate) return Task.FromResult((T)OriginResponse(action, request, proof));
        }

        private object OriginResponse(string action, WorkspaceOriginRequest request, WorkspaceOriginProof? proof)
        {
            Require(WorkspaceOriginProtocol.Valid(request) && request.OriginId != _senderOrigin,
                "Invalid or repeated sender origin request.");
            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            if (action == "begin")
            {
                Require(!_operations.ContainsKey(request.OperationId) && !_origins.ContainsKey(request.OriginId)
                    && !_origins.Values.Any(origin => origin.InstallationId == request.InstallationId)
                    && request.HistoryDigest == "", "Replayed origin enrollment.");
                var challenge = new WorkspaceOriginChallenge(request, owner.Owner.NormalizedValue, _epoch,
                    WorkspaceOriginProtocol.Digest(Encoding.UTF8.GetBytes(request.InstallationId)), now,
                    now + WorkspaceOriginProtocol.LifetimeSeconds, WorkspaceOriginProtocol.NewNonce());
                var operation = new WorkspaceOriginOperation(Sign("challenge", challenge), false);
                _operations.Add(request.OperationId, operation); Begins++;
                return operation;
            }
            if (action is "prove" or "recover")
            {
                Require(_operations.TryGetValue(request.OperationId, out var operation)
                    && operation.Challenge.Payload.Request == request, "Unknown original origin operation.");
                if (action == "prove")
                {
                    Require(!operation!.Completed && proof is not null && proof.Challenge == operation.Challenge.Payload
                        && WorkspaceOriginProtocol.Fresh(proof.Challenge.IssuedAt, proof.Challenge.ExpiresAt, now)
                        && WorkspaceOriginProtocol.Verify(request.PublicKey, "possession", proof.Challenge, proof.Signature),
                        "The installation did not prove possession of its actual private origin.");
                    _origins.Add(request.OriginId, new(request.OriginId, request.PublicKey, request.InstallationId,
                        proof!.Challenge.InstallationEpoch, true));
                    _operations[request.OperationId] = operation = operation with { Completed = true }; Proofs++;
                }
                return operation!;
            }
            Require(action == "snapshot" && _origins.TryGetValue(request.OriginId, out var binding)
                && request.PublicKey == binding.PublicKey && request.InstallationId == binding.InstallationId
                && (request.HistoryDigest == "" || request.HistoryDigest == _history), "Unenrolled or changed history request.");
            if (request.HistoryDigest == _history) HistoryReads++;
            return Sign("snapshot", new WorkspaceOriginSnapshot(request, owner.Owner.NormalizedValue, _epoch,
                _origins.Count, now, now + WorkspaceOriginProtocol.LifetimeSeconds, false, _origins.Values.ToArray()));
        }

        internal HttpResponseMessage Respond(string path, JsonElement body)
        {
            lock (_gate)
            {
                if (path.StartsWith("/api/v2/install-linking/origins/", StringComparison.Ordinal))
                {
                    var request = body.GetProperty("request").Deserialize<WorkspaceOriginRequest>(WorkspaceOriginProtocol.Json)!;
                    Require(request.InstallationId == body.GetProperty("installationId").GetString(),
                        "The origin request changed its authenticated installation.");
                    string action = path[(path.LastIndexOf('/') + 1)..];
                    var proof = action == "prove"
                        ? body.GetProperty("proof").Deserialize<WorkspaceOriginProof>(WorkspaceOriginProtocol.Json) : null;
                    return Response(OriginResponse(action, request, proof));
                }
                var exported = _exported ?? throw new InvalidOperationException("The sender has not exported the receive fixture.");
                var transfer = exported.Snapshot.RuleEnvironment;
                Require(body.GetProperty("transfer").Deserialize<WorkspaceRuleEnvironmentTransfer>(WorkspaceOriginProtocol.Json) == transfer
                    && body.GetProperty("remoteRevision").GetInt64() == 1
                    && body.GetProperty("serverToken").GetString() == new string('b', 64), "Changed received archive selection.");
                string reference = body.GetProperty("referenceId").GetString()!;
                Require(!string.IsNullOrEmpty(reference), "Missing received archive reference.");
                if (path.EndsWith("/environments/reference", StringComparison.Ordinal))
                {
                    if (!body.TryGetProperty("inspectOnly", out var inspect) || !inspect.GetBoolean())
                        Require(_references.Add(reference), "Repeated original reference mutation.");
                    return Response(new { retained = _references.Contains(reference), maxReadChunks = WorkspaceRuleEnvironmentReadProtocol.MaxChunks });
                }
                Require(_references.Contains(reference) && (path.EndsWith("/environments/chunk/read", StringComparison.Ordinal)
                    || path.EndsWith("/environments/chunks/read", StringComparison.Ordinal)), "Unexpected receive mutation or unpinned read.");
                int index = body.GetProperty("index").GetInt32();
                int count = body.TryGetProperty("count", out var batch) ? batch.GetInt32() : 1;
                int length = WorkspaceRuleEnvironmentReadProtocol.ByteLength(transfer, index, count);
                ChunkReads++;
                return Response(new { found = true, readIndex = index, readCount = count,
                    bytes = exported.Bytes.AsSpan(index * WorkspaceRuleEnvironmentTransfer.ChunkBytes, length).ToArray() });
            }
        }

        private WorkspaceOriginSigned<T> Sign<T>(string purpose, T payload) => new(issuerId, payload,
            Convert.ToBase64String(issuer.SignData(WorkspaceOriginProtocol.Bytes(purpose, payload),
                HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation)));
        private static HttpResponseMessage Response<T>(T value)
            => ContinuationJsonResponse(JsonSerializer.SerializeToNode(value, WorkspaceOriginProtocol.Json)!);
    }

    public static async Task RunAndroidContinuationNativeCasesAsync(string contentRoot)
    {
        await RunNativeContinuationCanceledAsync(contentRoot);
        await RunNativeContinuationRestoreAsync(contentRoot);
        await RunNativeContinuationLegacyAsync(contentRoot);
        foreach (bool returnToOwner in new[] { false, true })
            await RunNativeContinuationDialogOwnerAsync(contentRoot, returnToOwner);
        foreach (bool cancel in new[] { false, true })
            await RunNativeContinuationPostcommitAsync(contentRoot, cancel);
        await RunNativeContinuationActivationOwnerAsync(contentRoot);
        await RunNativeAmendmentRestoreBeforeConfirmRestartAsync(contentRoot);
        await RunOnlineRunnerReviewCasesAsync(contentRoot);
        await RunAndroidCatalogSequencingCasesAsync(contentRoot);
        Console.WriteLine("PASS 15 actual native/Core continuation review, restore, receipt, sequencing and owner cases");
    }

    public static async Task RunOnlineRunnerReviewCasesAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            await using var fixture = await NativeContinuationFixture.CreateAsync(contentRoot);
            using var review = await fixture.ReviewAsync();
            var navigation = new NavigationPage(new ContentPage()).Navigation;
            const string privateName = "Private runner from the first account";
            async Task<(Task<bool> Decision, OnlineRunnerReviewPage Page)> OpenAsync()
            {
                var decision = OnlineRunnerReviewPage.ShowAsync(navigation, review, privateName);
                await ui.DrainDispatchedAsyncVoidAsync();
                var page = navigation.ModalStack.OfType<OnlineRunnerReviewPage>().Single();
                Require(!decision.IsCompleted && IssuedElements(page).OfType<Label>().Any(label =>
                    label.AutomationId == "online-runner-review-summary" && label.Text?.Contains(privateName) == true),
                    "The open review did not display the selected runner.");
                return (decision, page);
            }
            Button Action(Page page, string id) => IssuedElements(page).OfType<Button>().Single(b => b.AutomationId == id);
            Task Click(Button button) => ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked());
            foreach (bool confirm in new[] { false, true })
            {
                var prompt = await OpenAsync();
                await Click(Action(prompt.Page, confirm ? "online-runner-confirm" : "online-runner-cancel"));
                Require(await prompt.Decision.WaitAsync(TimeSpan.FromSeconds(5)) == confirm && navigation.ModalStack.Count == 0,
                    "The ordinary restore decision was lost or the review stayed open.");
                fixture.AssertNoTarget();
            }
            var active = await OpenAsync();
            var staleConfirm = Action(active.Page, "online-runner-confirm");
            await fixture.Account.LinkAsync("native-continuation-B", "native-continuation-B");
            await ui.DrainDispatchedAsyncVoidAsync();
            void RequireCleared()
            {
                Require(!IssuedElements(active.Page).OfType<Label>().Any(l => l.Text?.Contains(privateName) == true)
                    && !IssuedElements(active.Page).Any(e => e.AutomationId is "online-runner-confirm" or "online-runner-review-summary"),
                    "An account change left the original runner or a usable restore action on screen.");
            }
            RequireCleared();
            Require(!await active.Decision.WaitAsync(TimeSpan.FromSeconds(5)), "An expired review returned approval.");
            var other = fixture.Account.Owner.Capture();
            Require(!new FileWorkspaceStore(fixture.Runtime.StateDirectory).Get(other.Owner, fixture.Id).Success,
                "A review created a runner for the other account.");
            await fixture.Account.LinkAsync("subject", "native-continuation-A2");
            await ui.DrainDispatchedAsyncVoidAsync();
            RequireCleared();
            await Click(staleConfirm);
            Require(!review.IsDisplayCurrent && !await active.Decision, "A stale button revived an earlier review.");
            fixture.AssertNoTarget();
            Console.WriteLine("PASS online restore review, explicit decisions and visible account retirement across A-B-A");
        });
        await ui.RunAsync(async () =>
        {
            // PopModalAsync can complete before Home reappears. Drive the real row,
            // then hold back the next appearance until the restore has finished.
            await using var fixture = await NativeContinuationFixture.CreateAsync(contentRoot);
            var home = new RunnersPage(fixture.Runtime.Coordinator);
            await ui.BeginAsyncVoid(() => IssuedPageLifecycle(home, "OnAppearing"));
            var row = IssuedElements(home).OfType<Button>().Single(b =>
                b.AutomationId == "home-online-rule-review-" + fixture.Character.WorkspaceId);
            Task opened = ui.BeginAsyncVoid(() => ((IButtonController)row).SendClicked());
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            while (!opened.IsCompleted && home.Navigation.ModalStack.Count == 0)
                await Task.Delay(10, timeout.Token);
            var page = home.Navigation.ModalStack.OfType<OnlineRunnerReviewPage>().Single();
            IssuedPageLifecycle(home, "OnDisappearing");
            var confirm = IssuedElements(page).OfType<Button>().Single(b => b.AutomationId == "online-runner-confirm");
            ((IButtonController)confirm).SendClicked();
            await opened.WaitAsync(timeout.Token);
            await ui.DrainDispatchedAsyncVoidAsync();
            var restored = new FileWorkspaceStore(fixture.Runtime.StateDirectory).Get(fixture.Owner.Owner, fixture.Id).Value;
            Require(restored is { ContentRevision: 2, SavedRevision: 1, LocalHistory.LastRestore: not null }
                && restored.Document.AuxiliaryState.CharacterCreationBootstrapBinding is not null,
                "The approved restore was discarded while Home was waiting to reappear.");
            string saved = fixture.TargetBytes();
            await ui.BeginAsyncVoid(() => ((IButtonController)confirm).SendClicked());
            Require(fixture.TargetBytes() == saved && home.Navigation.ModalStack.Count == 0,
                "The detached action repeated a restore or reopened the comparison.");
            Console.WriteLine("PASS restore from the real online row before Home reappears, with one saved receipt");
        });
    }

    public static async Task RunAndroidCatalogSequencingCasesAsync(string contentRoot)
    {
        await RunNativeCatalogSingleAuthenticationAsync(contentRoot);
        await RunNativeCatalogUiLoadingAsync(contentRoot);
        await RunNativeCatalogEmptyUiAsync(contentRoot);
        await RunNativeRosterRetryUiAsync(contentRoot);
        await RunNativeRosterReconnectUiAsync(contentRoot);
        await RunNativeRosterReconnectManualUiAsync(contentRoot);
        await RunNativeRosterReconnectLifetimeUiAsync(contentRoot);
        await RunNativeRosterConnectivityUnavailableUiAsync(contentRoot);
        await RunNativeUnlinkOffUiAsync(contentRoot);
        await RunNativeCatalogDeadlineAsync(contentRoot);
        await RunNativeCatalogCredentialQueueCancellationAsync(contentRoot);
        await RunNativeCatalogCredentialReadCancellationAsync(contentRoot);
        await RunNativeCatalogRecoveryProbeCancellationAsync(contentRoot);
        foreach (bool runnersOnly in new[] { false, true })
        foreach (string ending in new[] { "complete", "cancel", "failure", "owner-b", "owner-aba" })
            await RunNativeCatalogSequencingAsync(contentRoot, ending, runnersOnly);
        Console.WriteLine("PASS 10 full-account/runner-only catalog sequencing cases");
    }

    private static async Task RunNativeCatalogSingleAuthenticationAsync(string contentRoot)
    {
        foreach (HttpStatusCode outcome in new[] { HttpStatusCode.OK, HttpStatusCode.Unauthorized,
                     HttpStatusCode.Forbidden, HttpStatusCode.Conflict })
        {
            await using var fixture = await NativeContinuationFixture.CreateAsync(contentRoot);
            int statuses = fixture.Account.SignedStatuses;
            int lists = fixture.Account.SignedLists;
            int groups = fixture.Account.SignedGroupLists;
            var previous = fixture.Runtime.Coordinator.OnlineCharacters.ToArray();
            fixture.Account.ListStatus = outcome;
            bool rejected = false;
            try { await fixture.Runtime.Coordinator.RefreshOnlineRunnersAsync(); }
            catch (Exception error) when (error is UnauthorizedAccessException or InvalidDataException)
            { rejected = true; }
            Require(fixture.Account.SignedStatuses == statuses && fixture.Account.SignedLists == lists + 1
                && fixture.Account.SignedGroupLists == groups,
                "A ready, owner-bound runner catalog issued a redundant grant-status preflight or skipped signed authentication.");
            Require(rejected == (outcome != HttpStatusCode.OK), "A rejected signed roster was presented as loaded.");
            if (outcome == HttpStatusCode.Unauthorized)
                Require(!fixture.Account.Service.Snapshot.IsLinked
                    && !fixture.Runtime.Coordinator.OnlineRunnersLoaded,
                    "A revoked exact grant left an authorized linked catalog.");
            else
                Require(fixture.Account.Service.Snapshot.IsLinked && fixture.Account.Owner.Capture() == fixture.Owner,
                    "A successful read, scope denial or data conflict cleared the current account.");
            if (outcome is HttpStatusCode.Forbidden or HttpStatusCode.Conflict)
                Require(fixture.Runtime.Coordinator.OnlineCharacters.SequenceEqual(previous),
                    "A denied read replaced the previously admitted catalog.");
        }
        Console.WriteLine("PASS catalog uses one signed read; exact revocation clears, scope/CAS rejection preserves credentials");
    }

    private static async Task RunNativeCatalogUiLoadingAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            await using var fixture = await NativeContinuationFixture.CreateAsync(contentRoot);
            fixture.Account.ForbiddenContext = ui;
            foreach (string entry in new[] { "runners", "campaign-button", "campaign-toolbar" })
            foreach (string ending in entry == "runners"
                ? new[] { "cancel", "departure", "complete" }
                : new[] { "cancel", "other-control", "departure", "complete" })
            {
                NativePageBase page = entry == "runners"
                    ? new RunnersPage(fixture.Runtime.Coordinator)
                    : new CampaignPage(fixture.Runtime.Coordinator);
                await ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
                var button = IssuedElements(page).OfType<Button>()
                    .Single(item => entry == "runners"
                        ? item.AutomationId == "home-load-online-runners"
                        : item.Text == "Load groups");
                ToolbarItem? toolbar = page.ToolbarItems.SingleOrDefault();
                string originalLabel = button.Text;
                string? originalToolbarLabel = toolbar?.Text;
                void TapButton() => ((IButtonController)button).SendClicked();
                void TapToolbar() => toolbar!.Command.Execute(null);
                Action start = entry == "campaign-toolbar" ? TapToolbar : TapButton;
                var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                fixture.Account.ListEntered = entered;
                fixture.Account.ReleaseList = release;
                fixture.Account.FailGroups = entry == "runners";
                int groups = fixture.Account.SignedGroupLists;
                int lists = fixture.Account.SignedLists;
                var previousCharacters = fixture.Runtime.Coordinator.OnlineCharacters.ToArray();
                Task load = ui.BeginAsyncVoid(start);
                try
                {
                    await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                    Require(fixture.Account.UiReads == 0, "Manual account refresh performed credential/HTTP work on the UI context.");
                    Require(button.IsEnabled && button.Text.Contains("Cancel", StringComparison.Ordinal),
                        "An in-flight account load has no enabled cancellation affordance.");
                    Require(toolbar is null || toolbar.IsEnabled
                        && toolbar.Text.Contains("Cancel", StringComparison.Ordinal),
                        "Campaign toolbar does not expose the same cancel action as its page button.");
                    if (ending == "cancel") start();
                    else if (ending == "other-control")
                    {
                        if (entry == "campaign-toolbar") TapButton();
                        else TapToolbar();
                    }
                    else if (ending == "departure") IssuedPageLifecycle(page, "OnDisappearing");
                    else release.TrySetResult();
                    await load.WaitAsync(TimeSpan.FromSeconds(5));
                    Require(button.Text == originalLabel && button.IsEnabled,
                        "The account button stayed loading after completion/cancellation/departure.");
                    Require(toolbar is null || toolbar.Text == originalToolbarLabel && toolbar.IsEnabled,
                        "Campaign toolbar stayed loading after completion/cancellation/departure.");
                    Require(fixture.Account.SignedGroupLists == groups + (ending == "complete" && entry != "runners" ? 1 : 0),
                        "Runner-only, canceled or departed loading dispatched unrelated account requests.");
                    Require(fixture.Account.SignedLists == lists + 1,
                        "Loading runners skipped or replayed the actual signed roster read.");
                    if (ending == "complete")
                        Require(fixture.Runtime.Coordinator.OnlineCharacters.Count == previousCharacters.Length
                            && !ReferenceEquals(fixture.Runtime.Coordinator.OnlineCharacters[0], previousCharacters[0]),
                            "A successful roster read left the previous catalog instead of publishing the new one.");
                    bool actionRan = false;
                    await (Task)typeof(NativePageBase).GetMethod("RunAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
                        .Invoke(page, new object[] { (Func<Task>)(() => { actionRan = true; return Task.CompletedTask; }) })!;
                    Require(actionRan, "Account loading left the page action gate stuck.");
                }
                finally
                {
                    release.TrySetResult();
                    await load.WaitAsync(TimeSpan.FromSeconds(5));
                    IssuedPageLifecycle(page, "OnDisappearing");
                }
                Console.WriteLine("PASS actual MAUI account loading: " + entry + "/" + ending);
            }
        });
    }

    private static async Task RunNativeRosterRetryUiAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            await using var fixture = await NativeContinuationFixture.CreateAsync(contentRoot, preloadRoster: false);
            var page = new RunnersPage(fixture.Runtime.Coordinator);
            Button Refresh() => IssuedElements(page).OfType<Button>().Single(b => b.AutomationId == "home-load-online-runners");
            string retry = PhoneStrings.Get("HomeOnlineRetry", "Retry online runners");
            fixture.Account.ListStatus = HttpStatusCode.ServiceUnavailable;
            await ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
            await page.AutomaticRosterLoad.WaitAsync(TimeSpan.FromSeconds(5));
            Require(fixture.Account.SignedLists == 1 && !fixture.Runtime.Coordinator.OnlineRunnersLoaded
                && Refresh().Text == retry, "A failed online read offered no retry.");
            fixture.Account.ListStatus = HttpStatusCode.OK;
            fixture.Account.Rows = new JsonArray();
            await ui.BeginAsyncVoid(((IButtonController)Refresh()).SendClicked).WaitAsync(TimeSpan.FromSeconds(5));
            Require(fixture.Runtime.Coordinator.OnlineRunnersLoaded && Refresh().Text == PhoneStrings.Get("Refresh", "Refresh"),
                "A successful empty online retry still displayed failure.");
            IssuedPageLifecycle(page, "OnDisappearing");

            await using var other = await NativeContinuationFixture.CreateAsync(contentRoot, preloadRoster: false);
            page = new RunnersPage(other.Runtime.Coordinator);
            other.Account.ListEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
            other.Account.ReleaseList = new(TaskCreationOptions.RunContinuationsAsynchronously);
            try
            {
                await ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
                await other.Account.ListEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                Require(Refresh().Text != retry, "Retry appeared before the first read finished.");
                await ui.BeginAsyncVoid(((IButtonController)Refresh()).SendClicked);
                await page.AutomaticRosterLoad.WaitAsync(TimeSpan.FromSeconds(5));
                Require(Refresh().Text == PhoneStrings.Get("Refresh", "Refresh"), "Cancellation was displayed as a failure.");
            }
            finally
            {
                other.Account.ReleaseList.TrySetResult();
                IssuedPageLifecycle(page, "OnDisappearing");
            }
        });
        Console.WriteLine("PASS Home online roster retry follows failure only.");
    }

    private static async Task RunNativeRosterReconnectUiAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        foreach (bool succeeds in new[] { false, true })
        await ui.RunAsync(async () =>
        {
            await using var fixture = await NativeContinuationFixture.CreateAsync(contentRoot, preloadRoster: false);
            var connectivity = new NativeRosterConnectivity { Access = NetworkAccess.Internet };
            var page = new HomePage(fixture.Runtime.Coordinator, connectivity);
            fixture.Account.ListStatus = HttpStatusCode.ServiceUnavailable;
            try
            {
                await ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
                await page.AutomaticRosterLoad.WaitAsync(TimeSpan.FromSeconds(5));
                connectivity.Raise(NetworkAccess.Internet);
                connectivity.Raise(NetworkAccess.Unknown);
                connectivity.Raise(NetworkAccess.Internet);
                IssuedPageLifecycle(page, "Refresh");
                await ui.DrainDispatchedAsyncVoidAsync();
                Require(fixture.Account.SignedLists == 1 && connectivity.Subscribers == 1 && connectivity.Adds == 1,
                    "Rendering, repeated Internet or unknown connectivity retried or subscribed again.");

                fixture.Account.ListStatus = succeeds ? HttpStatusCode.OK : HttpStatusCode.ServiceUnavailable;
                fixture.Account.Rows = new JsonArray();
                connectivity.Raise(NetworkAccess.None);
                connectivity.Raise(NetworkAccess.Internet);
                connectivity.Raise(NetworkAccess.Internet);
                await ui.DrainDispatchedAsyncVoidAsync();
                await page.AutomaticRosterLoad.WaitAsync(TimeSpan.FromSeconds(5));
                await ui.DrainDispatchedAsyncVoidAsync();
                Button refresh = IssuedElements(page).OfType<Button>().Single(b => b.AutomationId == "home-load-online-runners");
                Require(fixture.Account.SignedLists == 2 && fixture.Runtime.Coordinator.OnlineRunnersLoaded == succeeds
                    && refresh.Text == (succeeds ? PhoneStrings.Get("Refresh", "Refresh")
                        : PhoneStrings.Get("HomeOnlineRetry", "Retry online runners")),
                    "Restored Internet did not make exactly one bounded roster retry with the correct result.");
                connectivity.Raise(NetworkAccess.Local);
                connectivity.Raise(NetworkAccess.Internet);
                connectivity.Raise(NetworkAccess.ConstrainedInternet);
                connectivity.Raise(NetworkAccess.Internet);
                IssuedPageLifecycle(page, "Refresh");
                await ui.DrainDispatchedAsyncVoidAsync();
                await page.AutomaticRosterLoad.WaitAsync(TimeSpan.FromSeconds(5));
                Require(fixture.Account.SignedLists == 2 && fixture.Account.SignedGroupLists == 0
                    && connectivity.Subscribers == 1 && connectivity.Adds == 1,
                    "A connectivity flap, failed retry or render repeated the roster read or read campaigns.");
                fixture.AssertNoTarget();
            }
            finally
            {
                IssuedPageLifecycle(page, "OnDisappearing");
                Require(connectivity.Subscribers == 0, "Home retained its connectivity subscription after departure.");
            }
        });
        Console.WriteLine("PASS Home reconnect retries a failed roster once, with no render/event/flap duplicates.");
    }

    private static async Task RunNativeRosterReconnectManualUiAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        foreach (bool initiallyLoading in new[] { false, true })
        await ui.RunAsync(async () =>
        {
            await using var fixture = await NativeContinuationFixture.CreateAsync(contentRoot, preloadRoster: false);
            var connectivity = new NativeRosterConnectivity();
            var page = new HomePage(fixture.Runtime.Coordinator, connectivity);
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            fixture.Account.ListEntered = entered;
            fixture.Account.ReleaseList = release;
            fixture.Account.ListStatus = initiallyLoading ? HttpStatusCode.OK : HttpStatusCode.ServiceUnavailable;
            Task manual = Task.CompletedTask;
            try
            {
                await ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
                if (initiallyLoading)
                {
                    await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                    connectivity.Raise(NetworkAccess.Internet);
                    await Task.Yield();
                    Require(fixture.Account.SignedLists == 1, "Restoration duplicated an unfinished initial roster read.");
                    connectivity.Raise(NetworkAccess.None);
                }
                else await page.AutomaticRosterLoad.WaitAsync(TimeSpan.FromSeconds(5));
                fixture.Account.ListStatus = HttpStatusCode.OK;
                // Queue restoration before the user's tap; the manual refresh or
                // cancellation must own recovery even when the callback runs later.
                connectivity.Raise(NetworkAccess.Internet);
                Button refresh = IssuedElements(page).OfType<Button>().Single(b => b.AutomationId == "home-load-online-runners");
                manual = ui.BeginAsyncVoid(((IButtonController)refresh).SendClicked);
                if (!initiallyLoading) await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                connectivity.Raise(NetworkAccess.None);
                connectivity.Raise(NetworkAccess.Internet);
                await Task.Yield();
                release.TrySetResult();
                await manual.WaitAsync(TimeSpan.FromSeconds(5));
                await page.AutomaticRosterLoad.WaitAsync(TimeSpan.FromSeconds(5));
                await ui.DrainDispatchedAsyncVoidAsync();
                connectivity.Raise(NetworkAccess.None);
                connectivity.Raise(NetworkAccess.Internet);
                await ui.DrainDispatchedAsyncVoidAsync();
                Require(fixture.Account.SignedLists == (initiallyLoading ? 1 : 2)
                    && fixture.Runtime.Coordinator.OnlineRunnersLoaded == !initiallyLoading,
                    "Restoration duplicated a manual retry or restarted an explicitly canceled read.");
            }
            finally
            {
                release.TrySetResult();
                await manual.WaitAsync(TimeSpan.FromSeconds(5));
                IssuedPageLifecycle(page, "OnDisappearing");
            }
        });
        Console.WriteLine("PASS queued reconnect yields to manual roster refresh and cancellation.");
    }

    private static async Task RunNativeRosterReconnectLifetimeUiAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        foreach (bool changeOwner in new[] { false, true })
        await ui.RunAsync(async () =>
        {
            await using var fixture = await NativeContinuationFixture.CreateAsync(contentRoot, preloadRoster: false);
            var connectivity = new NativeRosterConnectivity();
            var page = new HomePage(fixture.Runtime.Coordinator, connectivity);
            fixture.Account.ListStatus = HttpStatusCode.ServiceUnavailable;
            try
            {
                await ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
                await page.AutomaticRosterLoad.WaitAsync(TimeSpan.FromSeconds(5));
                Action stale = connectivity.Capture(NetworkAccess.Internet);
                if (changeOwner)
                {
                    foreach (string subject in new[] { "native-reconnect-B", "subject" })
                    {
                        await fixture.Account.LinkAsync(subject, "native-reconnect-" + subject);
                        await fixture.Runtime.Coordinator.InitializeAsync();
                        IssuedPageLifecycle(page, "Refresh");
                        await page.AutomaticRosterLoad.WaitAsync(TimeSpan.FromSeconds(5));
                        await ui.DrainDispatchedAsyncVoidAsync();
                        int lists = fixture.Account.SignedLists;
                        stale();
                        await ui.DrainDispatchedAsyncVoidAsync();
                        Require(fixture.Account.SignedLists == lists && connectivity.Subscribers == 1,
                            "A departed owner's connectivity callback retried after an owner switch or ABA return.");
                    }
                    Require(connectivity.Removes == connectivity.Adds - 1,
                        "Switching roster owner retained an earlier connectivity subscription.");
                }
                else
                {
                    connectivity.Raise(NetworkAccess.Internet);
                    IssuedPageLifecycle(page, "OnDisappearing");
                    stale();
                    await ui.DrainDispatchedAsyncVoidAsync();
                    Require(fixture.Account.SignedLists == 1 && connectivity.Subscribers == 0,
                        "A queued or detached callback retried after Home departed.");
                    await ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
                    await page.AutomaticRosterLoad.WaitAsync(TimeSpan.FromSeconds(5));
                    stale();
                    await ui.DrainDispatchedAsyncVoidAsync();
                    Require(fixture.Account.SignedLists == 2 && connectivity.Subscribers == 1 && connectivity.Adds == 2,
                        "A new appearance duplicated subscriptions or revived an old callback.");
                }
                int before = fixture.Account.SignedLists;
                connectivity.Raise(NetworkAccess.None);
                connectivity.Raise(NetworkAccess.Internet);
                await ui.DrainDispatchedAsyncVoidAsync();
                await page.AutomaticRosterLoad.WaitAsync(TimeSpan.FromSeconds(5));
                Require(fixture.Account.SignedLists == before + 1,
                    "A new owner/appearance did not receive its own bounded reconnect recovery.");
            }
            finally
            {
                IssuedPageLifecycle(page, "OnDisappearing");
                Require(connectivity.Subscribers == 0 && connectivity.Adds == connectivity.Removes,
                    "Home leaked a connectivity subscription across lifetimes.");
            }
        });
        Console.WriteLine("PASS reconnect callbacks are fenced and detached across departure, return and owner ABA.");
    }

    private static async Task RunNativeRosterConnectivityUnavailableUiAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        foreach (bool unavailableOnSubscribe in new[] { false, true })
        await ui.RunAsync(async () =>
        {
            await using var fixture = await NativeContinuationFixture.CreateAsync(contentRoot, preloadRoster: false);
            var connectivity = new NativeRosterConnectivity
            {
                UnavailableOnRead = !unavailableOnSubscribe, UnavailableOnSubscribe = unavailableOnSubscribe
            };
            var page = new HomePage(fixture.Runtime.Coordinator, connectivity);
            fixture.Account.ListStatus = HttpStatusCode.ServiceUnavailable;
            try
            {
                await ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
                await page.AutomaticRosterLoad.WaitAsync(TimeSpan.FromSeconds(5));
                fixture.Account.ListStatus = HttpStatusCode.OK;
                Button refresh = IssuedElements(page).OfType<Button>().Single(b => b.AutomationId == "home-load-online-runners");
                await ui.BeginAsyncVoid(((IButtonController)refresh).SendClicked).WaitAsync(TimeSpan.FromSeconds(5));
                Require(fixture.Account.SignedLists == 2 && fixture.Runtime.Coordinator.OnlineRunnersLoaded
                    && connectivity.Subscribers == 0, "Unavailable MAUI connectivity broke initial loading or manual retry.");
            }
            finally { IssuedPageLifecycle(page, "OnDisappearing"); }
        });
        Console.WriteLine("PASS unavailable managed-host connectivity preserves initial roster load and manual retry.");
    }

    private sealed class NativeRosterConnectivity : IConnectivity
    {
        private EventHandler<ConnectivityChangedEventArgs>? _changed;
        internal NetworkAccess Access = NetworkAccess.None;
        internal bool UnavailableOnRead;
        internal bool UnavailableOnSubscribe;
        internal int Adds;
        internal int Removes;
        internal int Subscribers => _changed?.GetInvocationList().Length ?? 0;
        public NetworkAccess NetworkAccess => UnavailableOnRead
            ? throw new NotImplementedException() : Access;
        public IEnumerable<ConnectionProfile> ConnectionProfiles => [];
        public event EventHandler<ConnectivityChangedEventArgs> ConnectivityChanged
        {
            add
            {
                _changed += value;
                Adds++;
                if (UnavailableOnSubscribe) throw new PlatformNotSupportedException();
            }
            remove { _changed -= value; Removes++; }
        }
        internal Action Capture(NetworkAccess access)
        {
            var handlers = _changed;
            return () => handlers?.Invoke(this, new ConnectivityChangedEventArgs(access, []));
        }
        internal void Raise(NetworkAccess access)
        {
            Access = access;
            Capture(access)();
        }
    }

    private static async Task RunNativeCatalogEmptyUiAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            await using var fixture = await NativeContinuationFixture.CreateAsync(contentRoot, preloadRoster: false);
            fixture.Account.Rows = new JsonArray();
            fixture.Account.FailGroups = true;
            fixture.Account.ForbiddenContext = ui;
            var page = new RunnersPage(fixture.Runtime.Coordinator);
            int before = fixture.Account.SignedLists;
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            fixture.Account.ListEntered = entered;
            fixture.Account.ReleaseList = release;
            await ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")).WaitAsync(TimeSpan.FromSeconds(5));
            try
            {
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                var buttons = IssuedElements(page).OfType<Button>().ToArray();
                Require(buttons.Any(item => item.AutomationId == "home-new-runner" && item.IsEnabled)
                    && buttons.All(item => item.AutomationId != "home-check-pending-sync"),
                    "Automatic loading blocked local runners or asked the player to check an upload.");
                Require(buttons.Single(item => item.AutomationId == "home-load-online-runners").Text.Contains("Cancel"),
                    "The automatic roster read did not offer cancellation.");
                release.TrySetResult();
                await page.AutomaticRosterLoad.WaitAsync(TimeSpan.FromSeconds(5));
                await (Task)typeof(NativePageBase).GetMethod("RunAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(page, new object[] { (Func<Task>)(() => Task.CompletedTask) })!;
                fixture.AssertNoTarget();
                Require(fixture.Account.UiReads == 0 && fixture.Account.SignedGroupLists == 0,
                    "Roster loading used the UI context or requested campaign data.");
                Require(fixture.Account.SignedLists == before + 1
                    && fixture.Runtime.Coordinator.OnlineCharacters.Count == 0,
                    "Empty-roster check did not complete the real signed list read.");
                Require(IssuedElements(page).OfType<Label>().Any(item =>
                        item.AutomationId == "home-online-runners-empty" && !string.IsNullOrWhiteSpace(item.Text))
                    && IssuedElements(page).OfType<Button>().Single(item =>
                        item.AutomationId == "home-load-online-runners").Text == "Refresh",
                    "A completed empty account roster looks like loading did nothing.");
                fixture.Account.ForbiddenContext = null;
                fixture.Account.ListEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
                fixture.Account.ReleaseList = new(TaskCreationOptions.RunContinuationsAsynchronously);
                await fixture.Account.LinkAsync("other-subject", "other-empty-roster-grant");
                await (Task)typeof(NativePageBase).GetMethod("RunAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(page, new object[] { (Func<Task>)(() => Task.CompletedTask) })!;
                Require(!IssuedElements(page).OfType<Label>().Any(item =>
                        item.AutomationId == "home-online-runners-empty"),
                    "An old account's empty-roster result survived an owner transition.");
                await fixture.Account.ListEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                IssuedPageLifecycle(page, "OnDisappearing");
                await page.AutomaticRosterLoad.WaitAsync(TimeSpan.FromSeconds(5));
                Require(!fixture.Runtime.Coordinator.OnlineRunnersLoaded
                    && fixture.Account.SignedLists == before + 2, "A departed page published or repeated its signed read.");
            }
            finally
            {
                release.TrySetResult();
                fixture.Account.ReleaseList?.TrySetResult();
                IssuedPageLifecycle(page, "OnDisappearing");
            }
            Console.WriteLine("PASS automatic linked roster, local availability, owner transition and departure");
        });
    }

    private static async Task RunNativeUnlinkOffUiAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            await using var fixture = await NativeContinuationFixture.CreateAsync(contentRoot);
            fixture.Account.ForbiddenContext = ui;
            await fixture.Runtime.Coordinator.UnlinkAccountAsync();
            Require(fixture.Account.SignedRevokes == 1 && fixture.Account.RevokeDisposals == 1,
                "Unlink skipped or replayed the signed revoke or failed to dispose its response.");
            Require(fixture.Account.UiReads == 0 && fixture.Account.UiRevokeDisposals == 0,
                "Unlink performed credential/HTTP work or native response disposal on the UI context.");
            Require(fixture.Runtime.Coordinator.Account.Status == AndroidAccountLinkStatus.Unlinked
                && fixture.Runtime.Coordinator.OnlineCharacters.Count == 0,
                "Successful unlink did not publish the unlinked state and clear the old catalog.");
            Require(ReferenceEquals(SynchronizationContext.Current, ui),
                "The native unlink caller did not resume on its UI context.");
            Console.WriteLine("PASS native unlink off-UI signed request/disposal and owner cleanup");
        });
    }

    private static async Task RunNativeCatalogDeadlineAsync(string contentRoot)
    {
        await using var fixture = await NativeContinuationFixture.CreateAsync(contentRoot);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Account.ListEntered = entered;
        fixture.Account.ReleaseList = release;
        var before = fixture.Runtime.Coordinator.OnlineCharacters.ToArray();
        int groups = fixture.Account.SignedGroupLists;
        var method = typeof(RunnerSessionCoordinator).GetMethod("RefreshLinkedDataWithBudgetAsync",
            BindingFlags.Instance | BindingFlags.NonPublic)!;
        Task refresh = (Task)method.Invoke(fixture.Runtime.Coordinator,
            new object[] { TimeSpan.FromMilliseconds(500), CancellationToken.None })!;
        Exception? failure = null;
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            bool duplicateRejected = false;
            try { await fixture.Runtime.Coordinator.RefreshLinkedDataAsync(); }
            catch (InvalidOperationException) { duplicateRejected = true; }
            Require(duplicateRejected, "Overlapping account loads were allowed to compete for signed reads.");
            try { await refresh.WaitAsync(TimeSpan.FromSeconds(5)); }
            catch (Exception error) { failure = error; }
            Require(failure is TimeoutException && failure.Message.Contains("Local runners", StringComparison.Ordinal),
                "Account deadline did not return a bounded, usable offline error.");
            Require(fixture.Account.SignedGroupLists == groups
                && fixture.Runtime.Coordinator.OnlineCharacters.SequenceEqual(before),
                "Timed-out loading dispatched another request or replaced the prior catalog.");
        }
        finally { release.TrySetResult(); }
        // A new explicit request, not automatic replay, must still work.
        await fixture.Runtime.Coordinator.RefreshLinkedDataAsync();
        Require(fixture.Account.SignedGroupLists == groups + 1, "Timeout leaked the account refresh gate.");
        Console.WriteLine("PASS bounded account refresh deadline, retained catalog and explicit retry");
    }

    private static async Task RunNativeCatalogCredentialQueueCancellationAsync(string contentRoot)
    {
        await using var fixture = await NativeContinuationFixture.CreateAsync(contentRoot);
        var gate = (SemaphoreSlim)typeof(AndroidAccountLinkService).GetField("_credentialCommitGate",
            BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(fixture.Account.Service)!;
        using var canceled = new CancellationTokenSource();
        await gate.WaitAsync();
        Task? pending = null;
        bool canceledBeforeWriterFinished = false;
        int before = fixture.Account.SignedLists;
        try
        {
            pending = ((IAndroidWorkspaceContinuationTransport)fixture.Account.Service)
                .ListContinuationsAsync(fixture.Owner, canceled.Token);
            Require(!pending.IsCompleted, "Credential queue cancellation did not actually wait for a writer.");
            canceled.Cancel();
            try { await pending.WaitAsync(TimeSpan.FromSeconds(2)); }
            catch (OperationCanceledException) { canceledBeforeWriterFinished = true; }
            catch (TimeoutException) { }
        }
        finally { gate.Release(); }
        try { await pending!; } catch (OperationCanceledException) { }
        Require(canceledBeforeWriterFinished && fixture.Account.Owner.Capture() == fixture.Owner
            && fixture.Account.Service.Snapshot.IsLinked && fixture.Account.SignedLists == before,
            "Canceled credential admission waited indefinitely, invalidated its owner, or dispatched a request.");
        Console.WriteLine("PASS cancellation leaves credential wait without clearing or changing the linked owner");
    }

    private static async Task RunNativeCatalogCredentialReadCancellationAsync(string contentRoot)
    {
        await using var fixture = await NativeContinuationFixture.CreateAsync(contentRoot);
        using var canceled = new CancellationTokenSource();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Account.Metadata.BeforeReadAsync = async key =>
        {
            if (key != "chummer.account.installation-id.v1") return;
            entered.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, canceled.Token);
        };
        int before = fixture.Account.SignedLists;
        Task pending = ((IAndroidWorkspaceContinuationTransport)fixture.Account.Service)
            .ListContinuationsAsync(fixture.Owner, canceled.Token);
        try { await entered.Task.WaitAsync(TimeSpan.FromSeconds(5)); }
        finally { canceled.Cancel(); }
        try { await pending; } catch (OperationCanceledException) { }
        Require(fixture.Account.Owner.Capture() == fixture.Owner && fixture.Account.Service.Snapshot.IsLinked
            && fixture.Account.SignedLists == before,
            "Canceling a credential read revoked the known owner or dispatched a signed request.");
        fixture.Account.Metadata.BeforeReadAsync = null;
        await fixture.Runtime.Coordinator.RefreshLinkedDataAsync();
        Console.WriteLine("PASS canceled credential read retains owner and permits an explicit later load");
    }

    private static async Task RunNativeCatalogRecoveryProbeCancellationAsync(string contentRoot)
    {
        foreach (string entry in new[] { "refresh-cancel", "refresh-deadline", "local-identity", "continuations" })
        {
            await using var fixture = await NativeContinuationFixture.CreateAsync(contentRoot);
            using var canceled = new CancellationTokenSource();
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var before = fixture.Account.Metadata.Rows.ToDictionary(item => item.Key, item => item.Value);
            int requests = fixture.Account.SignedLists + fixture.Account.SignedGroupLists;
            fixture.Account.Metadata.BeforeReadWithCancellationAsync = async (key, token) =>
            {
                if (key != "chummer.account.staged-grant-commit.v1") return;
                entered.TrySetResult();
                await release.Task.WaitAsync(token);
            };
            Task pending = entry switch
            {
                "local-identity" => ((IAndroidAccountLocalIdentityInitializer)fixture.Account.Service)
                    .InitializeLocalIdentityAsync(canceled.Token),
                "continuations" => ((IAndroidWorkspaceContinuationTransport)fixture.Account.Service)
                    .ListContinuationsAsync(fixture.Owner, canceled.Token),
                "refresh-deadline" => (Task)typeof(RunnerSessionCoordinator)
                    .GetMethod("RefreshLinkedDataWithBudgetAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(fixture.Runtime.Coordinator, new object[] { TimeSpan.FromMilliseconds(500), canceled.Token })!,
                _ => fixture.Runtime.Coordinator.RefreshLinkedDataAsync(canceled.Token)
            };
            Exception? failure = null;
            bool returnedBeforeStorageReleased;
            try
            {
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                if (entry != "refresh-deadline") canceled.Cancel();
                try { await pending.WaitAsync(TimeSpan.FromSeconds(2)); }
                catch (Exception error) { failure = error; }
                returnedBeforeStorageReleased = pending.IsCompleted;
            }
            finally
            {
                release.TrySetResult();
                try { await pending.WaitAsync(TimeSpan.FromSeconds(5)); }
                catch (OperationCanceledException) { }
                catch (TimeoutException) { }
                fixture.Account.Metadata.BeforeReadWithCancellationAsync = null;
            }
            Require(returnedBeforeStorageReleased
                && (entry == "refresh-deadline" ? failure is TimeoutException : failure is OperationCanceledException),
                "Read-only staged-credential probe ignored account cancellation/deadline: " + entry);
            Require(fixture.Account.Owner.Capture() == fixture.Owner && fixture.Account.Service.Snapshot.IsLinked
                && fixture.Account.Metadata.Rows.Count == before.Count
                && before.All(item => fixture.Account.Metadata.Rows.GetValueOrDefault(item.Key) == item.Value)
                && fixture.Account.SignedLists + fixture.Account.SignedGroupLists == requests,
                "Canceled recovery probe changed credentials/owner or dispatched follow-on requests: " + entry);
            await fixture.Runtime.Coordinator.RefreshLinkedDataAsync();
            Require(fixture.Account.SignedLists + fixture.Account.SignedGroupLists == requests + 2,
                "Canceled recovery probe leaked an account gate: " + entry);
            Console.WriteLine("PASS read-only recovery probe cancellation preserves owner and later explicit load: " + entry);
        }
    }

    private static async Task RunNativeCatalogSequencingAsync(string contentRoot, string ending, bool runnersOnly)
    {
        await using var fixture = await NativeContinuationFixture.CreateAsync(contentRoot);
        using var cancellation = new CancellationTokenSource();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Account.ListEntered = entered;
        fixture.Account.ReleaseList = release;
        fixture.Account.FailList = ending == "failure";
        int groupsBefore = fixture.Account.SignedGroupLists;
        Task refresh = runnersOnly
            ? fixture.Runtime.Coordinator.RefreshOnlineRunnersAsync(cancellation.Token)
            : fixture.Runtime.Coordinator.RefreshLinkedDataAsync(cancellation.Token);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Require(fixture.Account.SignedGroupLists == groupsBefore,
                "Group admission overlapped the in-flight continuation read.");
            if (ending == "cancel") cancellation.Cancel();
            if (ending.StartsWith("owner-", StringComparison.Ordinal))
            {
                await fixture.Account.LinkAsync("sequence-B", "sequence-B");
                if (ending == "owner-aba") await fixture.Account.LinkAsync("subject", "sequence-A2");
            }
        }
        finally { release.TrySetResult(); }

        Exception? failure = null;
        try { await refresh.WaitAsync(TimeSpan.FromSeconds(10)); }
        catch (Exception error) { failure = error; }
        Require(ending switch
        {
            "cancel" => failure is OperationCanceledException,
            "failure" => failure is HttpRequestException,
            "owner-b" or "owner-aba" => failure is UnauthorizedAccessException,
            _ => failure is null
        }, "Catalog sequencing lost the expected failure/cancellation contract: " + failure?.GetType().Name);
        Require(fixture.Account.SignedGroupLists == groupsBefore + (ending == "complete" && !runnersOnly ? 1 : 0),
            "A failed, cancelled or retired-owner continuation dispatched a follow-on signed group request.");
        if (ending == "complete")
            Require(fixture.Runtime.Coordinator.OnlineCharacters.Count == 2,
                "Successful sequential reads did not publish the complete native catalog.");
        if (ending.StartsWith("owner-", StringComparison.Ordinal))
            Require(!fixture.Runtime.Coordinator.HasCompleteOnlineContinuation(fixture.Character),
                "Old-owner catalog survived a credential transition during the sequential read.");
        Console.WriteLine("PASS native catalog sequencing: " + (runnersOnly ? "runners/" : "account/") + ending);
    }

    private static async Task RunNativeContinuationCanceledAsync(string contentRoot)
    {
        await using var fixture = await NativeContinuationFixture.CreateAsync(contentRoot);
        using var review = await fixture.ReviewAsync();
        fixture.AssertNoTarget();
        var canceled = await fixture.Runtime.Coordinator.ConfirmOnlineAsync(review, explicitlyConfirmed: false);
        Require(canceled.Restore.Outcome == WorkspaceContinuationRestoreOutcome.Canceled
            && canceled.Restore.Receipt is null && canceled.Activation is null && !review.CanConfirm,
            "An unconfirmed native continuation review mutated state or retained a reusable admission.");
        fixture.AssertNoTarget();
        var reused = await fixture.Runtime.Coordinator.ConfirmOnlineAsync(review, explicitlyConfirmed: true);
        Require(reused.Restore.Outcome == WorkspaceContinuationRestoreOutcome.ReviewConsumed,
            "A canceled native review could be reused to restore the workspace.");
        fixture.AssertNoTarget();
        Console.WriteLine("PASS actual native continuation review/cancel remains read-only and consumes its opaque handle");
    }

    private static async Task RunNativeContinuationRestoreAsync(string contentRoot)
    {
        await using var fixture = await NativeContinuationFixture.CreateAsync(contentRoot);
        using var review = await fixture.ReviewAsync();
        var restored = await fixture.Runtime.Coordinator.ConfirmOnlineAsync(review, explicitlyConfirmed: true);
        fixture.AssertRestored(restored.Restore);
        Require(restored.Activation is not null
            && fixture.Runtime.Coordinator.IsWorkspaceActivationCurrent(restored.Activation, NativeWorkspaceActivationKind.OnlineCharacter)
            && fixture.Runtime.Coordinator.State.ContentRevision == 2
            && fixture.Runtime.Coordinator.State.SavedRevision == 1,
            "The actual native/Core restore did not activate the exact owner-scoped dirty Bootstrap workspace.");
        string after = fixture.TargetBytes();
        var reused = await fixture.Runtime.Coordinator.ConfirmOnlineAsync(review, explicitlyConfirmed: true);
        Require(reused.Restore.Outcome == WorkspaceContinuationRestoreOutcome.ReviewConsumed
            && fixture.TargetBytes() == after, "A consumed native handle repeated the canonical restore.");
        Console.WriteLine("PASS actual native owner-scoped restore preserves full Bootstrap auxiliary state, dirty revisions and exact snapshot identity");
    }

    private static async Task RunNativeContinuationLegacyAsync(string contentRoot)
    {
        await using var fixture = await NativeContinuationFixture.CreateAsync(contentRoot);
        var coordinator = fixture.Runtime.Coordinator;
        AndroidOnlineCharacter legacy = coordinator.OnlineCharacters.Single(item => item.WorkspaceId == "native-legacy-runner");
        Require(coordinator.OnlineCharacters.Count == 2
            && !coordinator.HasCompleteOnlineContinuation(legacy)
            && coordinator.HasCompleteOnlineContinuation(fixture.Character),
            "The actual catalog hid legacy rows or enabled their XML as a complete restore source.");
        Require(await coordinator.ReviewOnlineAsync(legacy) is null
            && await coordinator.OpenOnlineAsync(legacy) is null,
            "A legacy XML-only row reached either review admission or the retired automatic importer.");
        fixture.AssertNoTarget();
        Require(new FileWorkspaceStore(fixture.Runtime.StateDirectory).List(fixture.Owner.Owner).Count == 0,
            "The legacy compatibility entry point imported a different workspace identity.");
        Console.WriteLine("PASS actual signed catalog shows but disables XML-only rows; old online import is non-mutating");
    }

    private static async Task RunNativeContinuationDialogOwnerAsync(string contentRoot, bool returnToOwner)
    {
        await using var fixture = await NativeContinuationFixture.CreateAsync(contentRoot);
        using var review = await fixture.ReviewAsync();
        await fixture.Account.LinkAsync("native-continuation-B", "native-continuation-B");
        if (returnToOwner) await fixture.Account.LinkAsync("subject", "native-continuation-A2");
        var result = await fixture.Runtime.Coordinator.ConfirmOnlineAsync(review, explicitlyConfirmed: true);
        Require(result.Restore.Outcome == WorkspaceContinuationRestoreOutcome.Conflict && result.Restore.Receipt is null
            && result.Activation is null && !fixture.Runtime.Coordinator.HasCompleteOnlineContinuation(fixture.Character),
            "A real account change during the confirmation dialog retained an old native restore admission.");
        fixture.AssertNoTarget();
        var current = fixture.Account.Owner.Capture();
        Require(!new FileWorkspaceStore(fixture.Runtime.StateDirectory).Get(current.Owner, fixture.Id).Success,
            "The old confirmation was rebound to the replacement account's workspace partition.");
        Console.WriteLine("PASS actual native continuation dialog owner " + (returnToOwner ? "A-to-B-to-A" : "A-to-B") + " refuses restore");
    }

    private static async Task RunNativeContinuationPostcommitAsync(string contentRoot, bool cancel)
    {
        await using var fixture = await NativeContinuationFixture.CreateAsync(contentRoot);
        using var review = await fixture.ReviewAsync();
        using var cancellation = new CancellationTokenSource();
        int afterCommitCallbacks = 0;
        EventHandler observer = (_, _) =>
        {
            var observed = new FileWorkspaceStore(fixture.Runtime.StateDirectory).Get(fixture.Owner.Owner, fixture.Id);
            if (observed.Value?.LocalHistory?.LastRestore is null) return;
            Interlocked.Increment(ref afterCommitCallbacks);
            if (cancel) cancellation.Cancel();
            else throw new InvalidOperationException("Synthetic native view failure after actual Core restore commit.");
        };
        fixture.Runtime.Coordinator.Changed += observer;
        NativeWorkspaceContinuationOpenResult restored;
        try
        {
            restored = await fixture.Runtime.Coordinator.ConfirmOnlineAsync(review, explicitlyConfirmed: true, cancellation.Token);
        }
        finally { fixture.Runtime.Coordinator.Changed -= observer; }
        Require(afterCommitCallbacks > 0,
            "The postcommit native failure injection never observed an actual persisted Core restore receipt.");
        fixture.AssertRestored(restored.Restore);
        Require(restored.Restore.Receipt is not null,
            "Display failure or cancellation replaced the successful native restore result with a retryable failure.");
        string bytes = fixture.TargetBytes();
        Require((await fixture.Runtime.Coordinator.ConfirmOnlineAsync(review, true)).Restore.Outcome
                == WorkspaceContinuationRestoreOutcome.ReviewConsumed && fixture.TargetBytes() == bytes,
            "A view failure permitted a second native restore attempt.");
        Console.WriteLine("PASS actual native committed receipt survives " + (cancel ? "postcommit cancellation" : "throwing Changed subscriber"));
    }

    private static async Task RunNativeContinuationActivationOwnerAsync(string contentRoot)
    {
        await using var fixture = await NativeContinuationFixture.CreateAsync(contentRoot);
        using var review = await fixture.ReviewAsync();
        var restored = await fixture.Runtime.Coordinator.ConfirmOnlineAsync(review, true);
        fixture.AssertRestored(restored.Restore);
        var activation = restored.Activation
            ?? throw new InvalidOperationException("The successful native restore did not return an activation.");
        Require(fixture.Runtime.Coordinator.IsWorkspaceActivationCurrent(activation, NativeWorkspaceActivationKind.OnlineCharacter),
            "The stale-owner activation fixture never established a genuine successful current activation.");
        var activationGate = (SemaphoreSlim)typeof(RunnerSessionCoordinator).GetField("_workspaceActivationGate",
            BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(fixture.Runtime.Coordinator)!;
        await activationGate.WaitAsync();
        try
        {
            // Pause only the native selection/rebind queue, not the credential
            // lease. The real account transition must still complete normally.
            await fixture.Account.LinkAsync("native-activation-B", "native-activation-B");
            Require(activation.Matches(fixture.Runtime.Presenter.State, NativeWorkspaceActivationKind.OnlineCharacter),
                "The blocked presenter did not retain the original selection for this test.");
            Require(!activation.Matches(fixture.Runtime.Coordinator.State, NativeWorkspaceActivationKind.OnlineCharacter)
                && fixture.Runtime.Coordinator.State.WorkspaceId is null
                && !fixture.Runtime.Coordinator.IsWorkspaceActivationCurrent(activation, NativeWorkspaceActivationKind.OnlineCharacter),
                "The runner list exposed the retired owner while the presenter was waiting to switch.");
        }
        finally { activationGate.Release(); }
        Require(restored.Restore.Receipt is not null, "A later owner change discarded the completed restore receipt.");
        Console.WriteLine("PASS native routing rejects live-owner mismatch while genuine old-owner presenter state awaits rebind");
    }

    private static async Task CheckNativeAmendmentCancellationAsync(NativeContinuationFixture fixture,
        WorkspaceRuleEnvironmentTransfer transfer, string admission, string decision, string before)
    {
        string boundaryDirectory = Directory.CreateDirectory(
            Path.Combine(fixture.Runtime.StateDirectory, "amendment-confirm-boundary")).FullName;
        var boundaryJournal = new AndroidRuleEnvironmentTransferJournal(boundaryDirectory);
        int confirmations = 0;
        Task<WorkspaceContinuationRestoreResult> UnexpectedConfirmation(
            AndroidRuleEnvironmentTransferJournal.PendingRestore pending)
        {
            confirmations++;
            return Task.FromResult(new WorkspaceContinuationRestoreResult(WorkspaceContinuationRestoreOutcome.Canceled));
        }

        Guid canceledOperation = Guid.NewGuid();
        using (var cancellation = new CancellationTokenSource())
        {
            bool checkedBeforeWrite = false;
            bool canceledAfterWrite = false;
            var canceled = await RunnerSessionCoordinator.ConfirmAmendmentAsync(fixture.Account.Service,
                boundaryJournal, fixture.Owner, transfer, canceledOperation, admission, null, () =>
                {
                    var pending = boundaryJournal.ReadRestore(fixture.Owner, fixture.Id);
                    if (pending is null) checkedBeforeWrite = true;
                    else
                    {
                        Require(pending.OperationId == canceledOperation,
                            "Cancellation must observe the exact fresh amendment journal.");
                        canceledAfterWrite = true;
                        cancellation.Cancel();
                    }
                    return true;
                }, UnexpectedConfirmation, cancellation.Token);
            Require(checkedBeforeWrite && canceledAfterWrite && canceled.Identity is null
                && canceled.Result.Outcome == WorkspaceContinuationRestoreOutcome.Canceled && confirmations == 0
                && fixture.TargetBytes() == before
                && new AndroidRuleEnvironmentTransferJournal(boundaryDirectory).ReadRestore(fixture.Owner, fixture.Id) is null,
                "Cancellation after recording but before Core must retire the fresh journal without confirming or changing the runner.");
        }

        bool selectionBecameStale = false;
        var staleSelection = await RunnerSessionCoordinator.ConfirmAmendmentAsync(fixture.Account.Service,
            boundaryJournal, fixture.Owner, transfer, Guid.NewGuid(), admission, null, () =>
            {
                if (boundaryJournal.ReadRestore(fixture.Owner, fixture.Id) is null) return true;
                selectionBecameStale = true;
                return false;
            }, UnexpectedConfirmation, CancellationToken.None);
        Require(selectionBecameStale && staleSelection.Identity is null
            && staleSelection.Result.Outcome == WorkspaceContinuationRestoreOutcome.Canceled && confirmations == 0
            && fixture.TargetBytes() == before
            && new AndroidRuleEnvironmentTransferJournal(boundaryDirectory).ReadRestore(fixture.Owner, fixture.Id) is null,
            "A selection retired after recording must cancel before Core and leave no fresh pending amendment.");

        string staleOwnerDirectory = Directory.CreateDirectory(Path.Combine(boundaryDirectory, "stale-owner")).FullName;
        var staleOwner = new OwnerContextStamp(fixture.Owner.Owner, fixture.Owner.AuthorityInstanceId,
            fixture.Owner.TransitionRevision - 1);
        Require(staleOwner.IsValid && staleOwner != fixture.Owner, "The stale-owner case requires a valid retired owner stamp.");
        var ownerConflict = await RunnerSessionCoordinator.ConfirmAmendmentAsync(fixture.Account.Service,
            new AndroidRuleEnvironmentTransferJournal(staleOwnerDirectory), staleOwner, transfer, Guid.NewGuid(),
            admission, null, () => true, UnexpectedConfirmation, CancellationToken.None);
        Require(ownerConflict.Identity is null && ownerConflict.Result.Outcome == WorkspaceContinuationRestoreOutcome.Conflict
            && confirmations == 0 && fixture.TargetBytes() == before
            && new AndroidRuleEnvironmentTransferJournal(staleOwnerDirectory).ReadRestore(fixture.Owner, fixture.Id) is null,
            "A stale owner stamp must block recording and dispatch.");

        // A successor with the same operation and admission still cannot be
        // retired using a different decision. Reopen to check its full identity.
        var changedJournal = new AndroidRuleEnvironmentTransferJournal(staleOwnerDirectory);
        var sharedOperation = Guid.NewGuid();
        AndroidRuleEnvironmentTransferJournal.PendingRestore? successor = null;
        var mismatch = await RunnerSessionCoordinator.ConfirmAmendmentAsync(fixture.Account.Service,
            changedJournal, fixture.Owner, transfer, sharedOperation, admission, null, () =>
            {
                if (changedJournal.ReadRestore(fixture.Owner, fixture.Id) is not { } recorded) return true;
                changedJournal.CompleteRestore(fixture.Owner, fixture.Id, sharedOperation, admission, expected: recorded);
                successor = changedJournal.RecordRestore(fixture.Owner, transfer, sharedOperation, admission);
                return false;
            }, UnexpectedConfirmation, CancellationToken.None);
        Require(mismatch.Identity is null && mismatch.Result.Outcome == WorkspaceContinuationRestoreOutcome.Unavailable
            && mismatch.Result.Blockers?.Contains("restore-journal-identity-mismatch") == true && confirmations == 0
            && successor is not null && successor.Decision is null && fixture.TargetBytes() == before
            && new AndroidRuleEnvironmentTransferJournal(staleOwnerDirectory).ReadRestore(fixture.Owner, fixture.Id) == successor,
            "Cancellation must preserve a replacement entry with a different decision.");

        string dispatchedDirectory = Directory.CreateDirectory(Path.Combine(boundaryDirectory, "dispatched")).FullName;
        Guid dispatchedOperation = Guid.NewGuid();
        AndroidRuleEnvironmentTransferJournal.PendingRestore? dispatchedIdentity = null;
        bool confirmationCanceled = false;
        using (var cancellation = new CancellationTokenSource())
        {
            try
            {
                await RunnerSessionCoordinator.ConfirmAmendmentAsync(fixture.Account.Service,
                    new AndroidRuleEnvironmentTransferJournal(dispatchedDirectory), fixture.Owner, transfer,
                    dispatchedOperation, admission, null, () => true, pending =>
                    {
                        confirmations++;
                        Require(fixture.Account.Owner.TryAcquire(fixture.Owner, out var coreLease),
                            "Confirmation must enter Core after releasing the preparation lease.");
                        coreLease!.Dispose();
                        dispatchedIdentity = pending;
                        cancellation.Cancel();
                        return Task.FromCanceled<WorkspaceContinuationRestoreResult>(cancellation.Token);
                    }, cancellation.Token);
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
            {
                confirmationCanceled = true;
            }
        }
        Require(confirmationCanceled && confirmations == 1 && dispatchedIdentity is not null
            && dispatchedIdentity.OperationId == dispatchedOperation && dispatchedIdentity.AdmissionDigest == admission
            && dispatchedIdentity.Decision == decision
            && new AndroidRuleEnvironmentTransferJournal(dispatchedDirectory).ReadRestore(fixture.Owner, fixture.Id) == dispatchedIdentity
            && fixture.TargetBytes() == before,
            "Cancellation thrown after Core handoff must retain the exact pending amendment on reopen without changing the runner.");
        Console.WriteLine("PASS native amendment cancellation before Core retires only its exact fresh journal and retains dispatched uncertainty");
    }

    private static async Task RunNativeAmendmentRestoreBeforeConfirmRestartAsync(string contentRoot)
    {
        using var issuer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var configuration = new WorkspaceOriginTrustConfiguration("native-pre-confirm-recovery-fixture",
            Convert.ToBase64String(issuer.ExportSubjectPublicKeyInfo()), AndroidPrivateFileDurability.SyncDirectory);
        await using var fixture = await NativeContinuationFixture.CreateAsync(contentRoot,
            recoveryConfiguration: configuration);
        var originalOwner = fixture.Owner;
        const string decision = "preserve-local-and-adopt-incoming/v1";
        var workspace = fixture.Exported.Snapshot.Workspace;
        var binding = new WorkspacePrivateRuleSourceClosureBinding(WorkspacePrivateRuleSourceClosureBinding.SchemaV2,
            fixture.Owner.Owner.NormalizedValue, fixture.Id, workspace.ContentRevision, workspace.SavedRevision,
            fixture.Exported.SnapshotDigest, "sha256:" + new string('a', 64), 1, 1024, 0)
            { CurrentEnvironmentDigest = "sha256:" + new string('b', 64) };
        var transfer = new WorkspaceRuleEnvironmentTransfer(WorkspaceRuleEnvironmentTransfer.SchemaV1, binding, 4096);
        Guid operation = Guid.NewGuid();
        // Match Core's unprefixed admission digest. Only closure and environment digests use sha256:.
        string admission = new string('c', 64);
        string before = fixture.TargetBytes();
        var local = new FileWorkspaceStore(fixture.Runtime.StateDirectory).Get(fixture.Owner.Owner, fixture.Id).Value;
        Require(local is { ContentRevision: 2, SavedRevision: 1 } && local.LocalHistory?.LastRestore is null,
            "The isolated crash-cut fixture must start with a real dirty local runner and no restore proof.");

        await CheckNativeAmendmentCancellationAsync(fixture, transfer, admission, decision, before);

        // Model the durable Android boundary only: no rule review, amendment
        // authorization or Core ConfirmAsync has been issued for these identities.
        // The synthetic closure is never downloaded or admitted as rule content.
        var journal = new AndroidRuleEnvironmentTransferJournal(fixture.Runtime.StateDirectory);
        journal.RecordRestore(fixture.Owner, transfer, operation, admission, decision);
        var original = journal.ReadRestore(fixture.Owner, fixture.Id)!;
        int privateRequests = 0;
        fixture.Account.PrivateContinuationResponse = (_, _) =>
        {
            Interlocked.Increment(ref privateRequests);
            throw new InvalidOperationException("A saved amendment decision cannot authorize a private source request.");
        };
        await fixture.RestartRestoreRecoveryAsync(contentRoot);
        Require(fixture.Owner.IsValid && fixture.Owner.Owner == originalOwner.Owner,
            "Restart recovery must remain in the original account's workspace partition.");
        Require(fixture.Account.Owner.Capture() == fixture.Owner
            && fixture.Runtime.Services.GetRequiredService<IOwnerContextAccessor>() is IOwnerContextLeaseAccessor liveOwners
            && liveOwners.Capture() == fixture.Owner
            && fixture.Runtime.Coordinator.State.Session.OwnerContext == fixture.Owner,
            "Restart recovery must use the current account, runtime and session owner stamp.");
        var restarted = new AndroidRuleEnvironmentTransferJournal(fixture.Runtime.StateDirectory);
        Require(restarted.ReadRestore(fixture.Owner, fixture.Id) == original && original.Decision == decision
            && fixture.TargetBytes() == before,
            "Restart did not retain the exact pre-confirm amendment operation and decision.");
        string? selectedWorkspace = fixture.Runtime.Coordinator.State.WorkspaceId?.Value;

        var proof = await fixture.RecoveryRules!.RecoverAsync(fixture.Owner, fixture.Id, operation, admission, default);
        Require(proof.Outcome == WorkspaceContinuationRestoreOutcome.RecoveryProofMissing
            && proof.Receipt is null && proof.RuleUpdate is null,
            "The real client must forward missing Core proof without inventing amendment progress or authority. "
            + $"Outcome={proof.Outcome}; ownerCurrent={fixture.Account.Owner.Capture() == fixture.Owner}; "
            + $"ruleUpdateState={proof.RuleUpdate?.State.ToString() ?? "None"}; "
            + $"receiptPresent={proof.Receipt is not null}; ruleUpdatePresent={proof.RuleUpdate is not null}.");
        int lists = fixture.Account.SignedLists;
        int statuses = fixture.Account.SignedStatuses;
        int groups = fixture.Account.SignedGroupLists;
        fixture.Account.OfflineContinuation = true;
        for (int attempt = 0; attempt < 2; attempt++)
        {
            await fixture.Runtime.Coordinator.CheckSavedRestoresAsync();
            Require(await fixture.Runtime.Coordinator.ReviewOnlineAsync(fixture.Character) is null,
                "A pending amendment with missing proof silently admitted a replacement review.");
            Require(await fixture.Runtime.Coordinator.OpenOnlineAsync(fixture.Character) is null,
                "A pending amendment with missing proof inferred activation authority.");
            Require(new AndroidRuleEnvironmentTransferJournal(fixture.Runtime.StateDirectory)
                    .ReadRestore(fixture.Owner, fixture.Id) == original
                && fixture.TargetBytes() == before,
                "Missing proof retired/replaced the original amendment fence or changed the local branch.");
            Require(new FileWorkspaceStore(fixture.Runtime.StateDirectory).List(fixture.Owner.Owner).Count == 1,
                "Missing proof silently created a replacement or preserved branch.");
        }
        // Keep the real missing-proof checks above. A contradictory success from the
        // client must also leave the original journal and local branch untouched.
        var spy = (NativeRecoveryResumeSpy)fixture.RecoveryRules!;
        var wrongSource = new WorkspaceContinuationRestoreReceipt(operation, admission, binding.ContinuationDigest,
            "sha256:" + new string('d', 64), Guid.NewGuid().ToString("N"), binding.ContentRevision,
            binding.SavedRevision, DateTimeOffset.UtcNow);
        spy.ControlledRecovery = new(WorkspaceContinuationRestoreOutcome.Recovered, wrongSource)
            { RuleUpdate = new(operation, admission, decision, WorkspaceRuleUpdateState.CommittedUpdate) };
        try { await fixture.Runtime.Coordinator.CheckSavedRestoresAsync(); }
        finally { spy.ControlledRecovery = null; }
        Require(spy.ControlledReads == 1
            && new AndroidRuleEnvironmentTransferJournal(fixture.Runtime.StateDirectory)
                .ReadRestore(fixture.Owner, fixture.Id) == original && fixture.TargetBytes() == before,
            "A different source closure retired the restarted amendment or changed the runner.");
        Console.WriteLine("PASS restarted amendment retains its journal on a contradictory source receipt");
        Require(fixture.ResumeOriginalMissingTargetCalls == 0,
            "A pre-confirm amendment attempted missing-target resume during restart or recovery retries.");
        Require(fixture.Account.SignedLists == lists && fixture.Account.SignedStatuses == statuses
            && fixture.Account.SignedGroupLists == groups && fixture.Account.OfflineContinuationRequests == 0
            && fixture.Account.UnexpectedContinuationWrites == 0 && privateRequests == 0,
            "Recovery of a pre-confirm amendment automatically dispatched account or continuation work.");
        Require(fixture.Runtime.Coordinator.State.WorkspaceId?.Value == selectedWorkspace,
            "A saved amendment decision alone selected or activated the unconfirmed runner.");
        Console.WriteLine("PASS restarted pre-confirm amendment retains original pending identity and local branch without proof, dispatch or replacement review");
    }

    private sealed class NativeContinuationFixture : IAsyncDisposable
    {
        private readonly DirectoryInfo _sourceDirectory = Directory.CreateTempSubdirectory("android-native-continuation-source-");
        internal readonly NativeContinuationAccount Account = new();
        internal NativeRewardRuntime Runtime { get; private set; } = null!;
        internal OwnerContextStamp Owner { get; private set; }
        internal WorkspaceContinuationExport Exported { get; private set; } = null!;
        internal CharacterWorkspaceId Id => Exported.Snapshot.Workspace.Id;
        internal AndroidOnlineCharacter Character { get; private set; } = null!;
        private DirectoryInfo? _recoveryDirectory;
        private WorkspaceOriginTrustConfiguration? _recoveryConfiguration;
        private int _resumeOriginalMissingTargetCalls;
        internal int ResumeOriginalMissingTargetCalls => Volatile.Read(ref _resumeOriginalMissingTargetCalls);
        internal IOwnerBoundWorkspaceRuleEnvironmentClient? RecoveryRules { get; private set; }

        internal static async Task<NativeContinuationFixture> CreateAsync(string contentRoot, bool preloadRoster = true,
            WorkspaceOriginTrustConfiguration? recoveryConfiguration = null)
        {
            var fixture = new NativeContinuationFixture();
            try
            {
                await fixture.Account.LinkAsync("subject", "native-continuation-A");
                fixture.Owner = fixture.Account.Owner.Capture();
                fixture._recoveryConfiguration = recoveryConfiguration;
                if (recoveryConfiguration is not null)
                    fixture._recoveryDirectory = Directory.CreateTempSubdirectory("android-native-restore-restart-");
                fixture.Runtime = fixture.CreateRuntime(contentRoot);
                await fixture.Runtime.Coordinator.InitializeAsync();
                // Finish the genuine deferred account hydration before the
                // synchronous Core Bootstrap lease competes with credential IO.
                if (typeof(RunnerSessionCoordinator).GetField("_accountInitialization",
                        BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(fixture.Runtime.Coordinator) is Task startup)
                    await startup.WaitAsync(TimeSpan.FromSeconds(10));
                var source = recoveryConfiguration is null
                    ? new FileWorkspaceStore(fixture._sourceDirectory.FullName)
                    : (FileWorkspaceStore)fixture.Runtime.Services.GetRequiredService<IWorkspaceStore>();
                IServiceProvider services = fixture.Runtime.Services;
                var bootstrap = new OwnerBoundCharacterCreationBootstrapService(new CharacterCreationBootstrapService(source,
                    services.GetRequiredService<IRulesetWorkspaceCodecResolver>(),
                    services.GetRequiredService<ICharacterFileQueries>(),
                    services.GetRequiredService<ICharacterSourceDataResolver>()), fixture.Account.Owner);
                Require(CharacterCreationBootstrapProfiles.TryResolveCanonicalSettingsProfileId(
                    CharacterCreationBuildMethods.Priority, out string profile), "The canonical Priority Bootstrap profile is missing.");
                var created = bootstrap.Create(fixture.Owner, new(CharacterCreationBootstrapSchemas.RequestV1,
                    CharacterCreationBootstrapStages.AwaitingFoundationSelection, "sr5", "Native full continuation", "Restore",
                    CharacterCreationBuildMethods.Priority, profile));
                Require(created.Outcome == CharacterCreationBootstrapOutcomes.Success && created.Value is not null,
                    "Actual owner-scoped source Bootstrap failed: " + string.Join(",", created.Blockers));
                CharacterWorkspaceId id = created.Value!.WorkspaceId;
                var initial = source.Get(fixture.Owner.Owner, id).Value!;
                Require(source.SaveCheckpoint(fixture.Owner.Owner, id, initial.ContentRevision).Success
                    && source.ReplaceWorkspaceDocument(fixture.Owner.Owner, id, initial.ContentRevision, initial.Document).Success,
                    "The actual Bootstrap source could not establish dirty content revision 2 / checkpoint 1.");
                var exported = new WorkspaceContinuationExportService(source, fixture.Account.Owner).Export(fixture.Owner, id);
                Require(exported.Success && exported.Value is not null, "Actual owner-leased source export failed.");
                fixture.Exported = exported.Value!;
                Require(fixture.Exported.Snapshot.Workspace.Document.AuxiliaryState.CharacterCreationBootstrapBinding is not null,
                    "Native full-history fixture must carry real Core-issued auxiliary Bootstrap state.");
                JsonObject full = ContinuationRow(fixture.Exported);
                JsonObject legacy = (JsonObject)full.DeepClone();
                legacy["workspaceId"] = "native-legacy-runner";
                legacy.Remove("workspaceContinuation");
                legacy.Remove("workspaceContinuationDigest");
                fixture.Account.Rows = new JsonArray(full, legacy);
                if (!preloadRoster) return fixture;
                await fixture.Runtime.Coordinator.RefreshLinkedDataAsync();
                fixture.Character = fixture.Runtime.Coordinator.OnlineCharacters.Single(item => item.WorkspaceId == id.Value);
                Require(fixture.Runtime.Coordinator.HasCompleteOnlineContinuation(fixture.Character)
                    && fixture.Runtime.Coordinator.State.Session.OwnerContext == fixture.Owner
                    && !fixture.Runtime.Coordinator.State.IsDirty && fixture.Account.SignedLists > 0,
                    "The real signed catalog did not publish into the actual original-owner native session.");
                if (recoveryConfiguration is null) fixture.AssertNoTarget();
                return fixture;
            }
            catch { await fixture.DisposeAsync(); throw; }
        }

        private NativeRewardRuntime CreateRuntime(string contentRoot)
            => new(contentRoot, linkedOwners: Account.Owner, creationBootstrap: true, accountService: Account.Service,
                retainedRuleSources: _recoveryConfiguration is not null,
                retainedStateDirectory: _recoveryDirectory?.FullName, originTrustConfiguration: _recoveryConfiguration,
                ruleEnvironmentsFactory: _recoveryConfiguration is null ? null : services => RecoveryRules =
                    NativeRecoveryResumeSpy.Wrap(
                        new WorkspaceRuleEnvironmentClient(services.GetRequiredService<IWorkspaceStore>(), Account.Owner,
                            services.GetRequiredService<ICharacterSourceDataResolver>(), services.GetRequiredService<ICharacterFileQueries>()),
                        () => Interlocked.Increment(ref _resumeOriginalMissingTargetCalls)));

        internal async Task RestartRestoreRecoveryAsync(string contentRoot)
        {
            Require(_recoveryDirectory is not null, "Restart requires an isolated retained fixture directory.");
            await Runtime.DisposeAsync();
            Runtime = CreateRuntime(contentRoot);
            await InitializeReceivedAmendedRuntimeAsync(Runtime);
            await Runtime.Coordinator.RefreshLinkedDataAsync();
            // Hydration may replace the stamp even for the same account. Keep
            // the account partition fixed, then use its current lease identity.
            var currentOwner = Account.Owner.Capture();
            Require(currentOwner.IsValid && currentOwner.Owner == Owner.Owner,
                "Restart changed the recovery fixture's account partition.");
            Owner = currentOwner;
            Character = Runtime.Coordinator.OnlineCharacters.Single(item => item.WorkspaceId == Id.Value);
        }

        internal async Task<NativeWorkspaceContinuationReview> ReviewAsync()
        {
            var review = await Runtime.Coordinator.ReviewOnlineAsync(Character);
            Require(review is { CanConfirm: true } && review.Result.Outcome == WorkspaceContinuationRestoreOutcome.Available,
                "The actual Core candidate evaluator rejected the real Bootstrap continuation: "
                + JsonSerializer.Serialize(review?.Result));
            return review!;
        }

        internal void AssertNoTarget()
            => Require(!new FileWorkspaceStore(Runtime.StateDirectory).Get(Owner.Owner, Id).Success,
                "The native review-only or rejected path unexpectedly persisted the original owner's target.");

        internal void AssertRestored(WorkspaceContinuationRestoreResult result)
        {
            Require(result.Outcome is WorkspaceContinuationRestoreOutcome.Applied or WorkspaceContinuationRestoreOutcome.Recovered
                && result.Receipt is not null, "Native Core restore did not return a durable receipt: " + JsonSerializer.Serialize(result));
            var coldStore = new FileWorkspaceStore(Runtime.StateDirectory);
            var cold = coldStore.Get(Owner.Owner, Id).Value;
            Require(cold is { ContentRevision: 2, SavedRevision: 1 }
                && cold.LocalHistory is { ImportedThroughRevision: 2 } history && history.LastRestore == result.Receipt
                && cold.Document.AuxiliaryState.CharacterCreationBootstrapBinding is not null,
                "Cold native restore lost dirty revisions, imported-history boundary, Bootstrap state or its actual receipt.");
            var snapshot = coldStore.ReadContinuation(Owner.Owner, Id);
            Require(snapshot.Success && snapshot.Value is not null
                && WorkspaceContinuationCodec.Encode(new(snapshot.Value, WorkspaceContinuationSnapshotDigest.Compute(snapshot.Value)), 512 * 1024)
                    .SequenceEqual(WorkspaceContinuationCodec.Encode(Exported, 512 * 1024)),
                "Cold owner-scoped restore changed the complete snapshot, exact timestamp or auxiliary/history bytes.");
            Require(!coldStore.Get(Id).Success, "The owner-scoped restore also wrote a trusted-local copy.");
        }

        internal string TargetBytes() => JsonSerializer.Serialize(new FileWorkspaceStore(Runtime.StateDirectory).Get(Owner.Owner, Id).Value);
        public async ValueTask DisposeAsync()
        {
            if (Runtime is not null) await Runtime.DisposeAsync();
            Account.Dispose();
            _sourceDirectory.Delete(recursive: true);
            _recoveryDirectory?.Delete(recursive: true);
        }
    }

    // Keep the resume capability visible to the coordinator. Forward to the real
    // client except for the explicit wrong-source control. The fixture owns the count
    // so replacing the client on restart cannot reset the observation.
    public interface INativeRecoveryRuleEnvironmentClient : IOwnerBoundWorkspaceRuleEnvironmentClient,
        IOwnerBoundWorkspaceRuleEnvironmentResumeClient
    {
    }

    public class NativeRecoveryResumeSpy : DispatchProxy
    {
        private IOwnerBoundWorkspaceRuleEnvironmentClient _inner = null!;
        private Action _onResume = null!;
        internal WorkspaceContinuationRestoreResult? ControlledRecovery { get; set; }
        internal int ControlledReads { get; private set; }

        internal static IOwnerBoundWorkspaceRuleEnvironmentClient Wrap(
            IOwnerBoundWorkspaceRuleEnvironmentClient inner, Action onResume)
        {
            Require(inner is IOwnerBoundWorkspaceRuleEnvironmentResumeClient,
                "The real recovery client must support missing-target resume for this regression.");
            var client = Create<INativeRecoveryRuleEnvironmentClient, NativeRecoveryResumeSpy>();
            var spy = (NativeRecoveryResumeSpy)client;
            spy._inner = inner;
            spy._onResume = onResume;
            return client;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            ArgumentNullException.ThrowIfNull(targetMethod);
            if (targetMethod.Name == nameof(IOwnerBoundWorkspaceRuleEnvironmentResumeClient.ResumeOriginalMissingTargetAsync))
                _onResume();
            if (targetMethod.Name == nameof(IOwnerBoundWorkspaceRuleEnvironmentClient.RecoverAsync)
                && ControlledRecovery is { } reply)
            {
                ControlledReads++;
                return Task.FromResult(reply);
            }
            try { return targetMethod.Invoke(_inner, args); }
            catch (TargetInvocationException error) when (error.InnerException is not null)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error.InnerException).Throw();
                throw;
            }
        }
    }

    // Real service/key authority/HTTP transport, with only the remote endpoint
    // replaced. Source evaluation, restore admission and FileStore commits are real.
    private sealed class NativeContinuationAccount : IDisposable
    {
        private readonly IDisposable _http;
        private readonly AccountMetadata _metadata = new();
        internal AccountMetadata Metadata => _metadata;
        private readonly AccountDeviceKeys _keys = new();
        private readonly AccountClock _clock = new();
        private string _subject = "subject";
        private string _grant = "native-continuation-A";
        internal AndroidAccountLinkService Service { get; }
        internal AndroidAccountOwnerContextAccessor Owner { get; }
        internal JsonArray Rows = new();
        internal int SignedLists;
        internal int SignedStatuses;
        internal HttpStatusCode ListStatus = HttpStatusCode.OK;
        internal int SignedGroupLists;
        internal TaskCompletionSource? ListEntered;
        internal TaskCompletionSource? ReleaseList;
        internal bool FailList;
        internal bool FailGroups;
        internal SynchronizationContext? ForbiddenContext;
        internal int UiReads;
        internal int SignedRevokes;
        internal int RevokeDisposals;
        internal int UiRevokeDisposals;
        internal Func<string, JsonElement, HttpResponseMessage>? PrivateContinuationResponse;
        internal bool OfflineContinuation;
        internal int OfflineContinuationRequests;
        internal int UnexpectedContinuationWrites;

        internal NativeContinuationAccount()
        {
            Type httpType = typeof(AndroidAccountLinkService).Assembly.GetType(
                "Chummer.Android.Platform.AndroidAccountLinkHttpTransport", throwOnError: true)!;
            object http = Activator.CreateInstance(httpType, BindingFlags.Instance | BindingFlags.NonPublic, null,
                new object?[] { new AccountHandler(RespondAsync), TimeSpan.FromSeconds(10) }, null)!;
            _http = (IDisposable)http;
            Service = (AndroidAccountLinkService)Activator.CreateInstance(typeof(AndroidAccountLinkService),
                BindingFlags.Instance | BindingFlags.NonPublic, null, new object?[] { http, new AccountSystem(),
                    new AndroidAccountLinkKeyAuthority(_keys, _metadata), _metadata,
                    (Func<string>)(() => "native-continuation"), (Func<string>)(() => "test-only"),
                    (Func<string>)(() => "x64"), _clock }, null)!;
            Owner = new(Service);
        }

        internal async Task LinkAsync(string subject, string grant)
        {
            _subject = subject; _grant = grant;
            await Service.BeginLinkAsync();
            await Service.ResumePendingLinkAsync();
            Require(Service.Snapshot.IsLinked, "The actual native account fixture failed to commit its grant.");
        }

        private async Task<HttpResponseMessage> RespondAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (ForbiddenContext is not null && ReferenceEquals(SynchronizationContext.Current, ForbiddenContext))
                Interlocked.Increment(ref UiReads);
            using JsonDocument document = JsonDocument.Parse(await request.Content!.ReadAsByteArrayAsync(ct));
            string installation = document.RootElement.GetProperty("installationId").GetString()!;
            string path = request.RequestUri!.AbsolutePath;
            if ((PrivateContinuationResponse is not null || OfflineContinuation)
                && (path.StartsWith("/api/v2/install-linking/continuation/workspaces/", StringComparison.Ordinal)
                        && !path.EndsWith("/list", StringComparison.Ordinal)
                    || path.StartsWith("/api/v2/install-linking/continuation/environments/", StringComparison.Ordinal)
                        && !path.EndsWith("/reference", StringComparison.Ordinal) && !path.EndsWith("/read", StringComparison.Ordinal)))
            {
                Interlocked.Increment(ref UnexpectedContinuationWrites);
                throw new InvalidOperationException("The receive-only fixture must not publish a continuation.");
            }
            if (OfflineContinuation && (path.Contains("/continuation/", StringComparison.Ordinal)
                || path.StartsWith("/api/v2/install-linking/origins/", StringComparison.Ordinal)))
            {
                Interlocked.Increment(ref OfflineContinuationRequests);
                throw new HttpRequestException("Synthetic offline received runner.");
            }
            if (PrivateContinuationResponse is not null
                && (path.StartsWith("/api/v2/install-linking/continuation/environments/", StringComparison.Ordinal)
                    || path.StartsWith("/api/v2/install-linking/origins/", StringComparison.Ordinal)))
            {
                Require(request.Headers.Authorization?.Scheme == "Bearer"
                    && request.Headers.Contains("X-Chummer-Packet-Signature")
                    && request.Headers.GetValues("X-Chummer-Installation").Single() == installation
                    && request.Headers.GetValues("X-Chummer-Grant").Single() == _grant
                    && !document.RootElement.TryGetProperty("accessToken", out _),
                    "Private receive bypassed the actual owner-bound signed transport.");
                return PrivateContinuationResponse(path, document.RootElement);
            }
            if (path.EndsWith("/status", StringComparison.Ordinal))
            {
                Interlocked.Increment(ref SignedStatuses);
                return ContinuationJsonResponse(JsonSerializer.SerializeToNode(new
                {
                    installationId = installation, grantId = request.Headers.GetValues("X-Chummer-Grant").Single(),
                    status = "active", subjectId = _subject, issuedAtUtc = DateTimeOffset.UtcNow.AddMinutes(-1),
                    expiresAtUtc = DateTimeOffset.Parse(_metadata.Rows["chummer.account.installation-grant-expiry.v1"],
                        System.Globalization.CultureInfo.InvariantCulture), observedAtUtc = DateTimeOffset.UtcNow
                })!);
            }
            if (path.EndsWith("/continuation/workspaces/list", StringComparison.Ordinal))
            {
                Require(request.Headers.Authorization?.Scheme == "Bearer"
                    && request.Headers.Contains("X-Chummer-Packet-Signature")
                    && !document.RootElement.TryGetProperty("accessToken", out _),
                    "The native catalog bypassed the actual signed credential-free-body transport.");
                Interlocked.Increment(ref SignedLists);
                if (ListStatus != HttpStatusCode.OK) return new HttpResponseMessage(ListStatus);
                if (ListEntered is not null && ReleaseList is not null)
                {
                    ListEntered.TrySetResult();
                    await ReleaseList.Task.WaitAsync(ct);
                    if (FailList) throw new IOException("Synthetic continuation network failure.");
                }
                return ContinuationJsonResponse(new JsonObject { ["snapshots"] = Rows.DeepClone() });
            }
            if (path.EndsWith("/linked/groups", StringComparison.Ordinal))
            {
                Require(ReleaseList is null || ReleaseList.Task.IsCompleted,
                    "Signed catalog reads overlapped before the first response completed.");
                Interlocked.Increment(ref SignedGroupLists);
                if (FailGroups) throw new IOException("Synthetic unavailable campaign service.");
                return ContinuationJsonResponse(new JsonObject { ["groups"] = new JsonArray() });
            }
            if (path.EndsWith("/revoke", StringComparison.Ordinal))
            {
                Require(request.Headers.Authorization?.Scheme == "Bearer"
                    && request.Headers.Contains("X-Chummer-Packet-Signature")
                    && !document.RootElement.TryGetProperty("accessToken", out _),
                    "Unlink bypassed the signed, credential-free-body transport.");
                Interlocked.Increment(ref SignedRevokes);
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new RevokeContent(this) };
            }
            string operation = document.RootElement.GetProperty("operationId").GetString()!;
            var response = ContinuationJsonResponse(JsonSerializer.SerializeToNode(new
            {
                installation = new { installationId = installation, grantId = _grant, subjectId = _subject, status = "active" },
                grant = new { installationId = installation, grantId = _grant, status = "active",
                    issuedAtUtc = DateTimeOffset.UtcNow, expiresAtUtc = DateTimeOffset.UtcNow.AddDays(30) },
                alreadyClaimed = false, rotated = true, operationId = operation, grantTransport = "android-linked-v2"
            })!);
            response.Headers.TryAddWithoutValidation("Authorization", "Bearer native-continuation-test-token");
            response.Headers.TryAddWithoutValidation("X-Chummer-Grant", _grant);
            return response;
        }

        public void Dispose() { _http.Dispose(); _keys.Dispose(); }

        private sealed class RevokeContent(NativeContinuationAccount account) : StringContent("{}")
        {
            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    Interlocked.Increment(ref account.RevokeDisposals);
                    if (account.ForbiddenContext is not null
                        && ReferenceEquals(SynchronizationContext.Current, account.ForbiddenContext))
                        Interlocked.Increment(ref account.UiRevokeDisposals);
                }
                base.Dispose(disposing);
            }
        }
    }
}
