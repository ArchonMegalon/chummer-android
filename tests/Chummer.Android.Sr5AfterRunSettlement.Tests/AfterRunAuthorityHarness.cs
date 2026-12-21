using System.Text.Json;
using Chummer.Android.Native;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Owners;
using Chummer.Contracts.Workspaces;
using System.Text.Json;

internal static partial class AfterRunAuthorityHarness
{
    private static readonly CharacterWorkspaceId WorkspaceId = new("33333333333333333333333333333333");
    private static readonly CharacterAfterRunSettlementIdentity Identity = new(
        Guid.Parse("11111111-1111-1111-1111-111111111111"),
        Guid.Parse("22222222-2222-2222-2222-222222222222"),
        Guid.Parse("33333333-3333-3333-3333-333333333333"));
    private static readonly Guid OwnerId =
        Guid.Parse("44444444-4444-4444-4444-444444444444");
    private static readonly Guid TransactionId =
        Guid.Parse("55555555-5555-5555-5555-555555555555");

    public static async Task<int> RunAsync()
    {
        var tests = new (string Name, Func<Task> Run)[]
        {
            (nameof(ExactDraftBindsProposalReviewsDigestsAndPlan),
                () => Sync(ExactDraftBindsProposalReviewsDigestsAndPlan)),
            (nameof(AcknowledgementsPersistExactlySixInputsAndIgnoreDerivedInjection),
                () => Sync(AcknowledgementsPersistExactlySixInputsAndIgnoreDerivedInjection)),
            (nameof(PendingReviewsAndUnavailableCompositionFailClosed),
                () => Sync(PendingReviewsAndUnavailableCompositionFailClosed)),
            (nameof(EntryGuardRejectsEveryNonCleanSavedBinding),
                () => Sync(EntryGuardRejectsEveryNonCleanSavedBinding)),
            (nameof(CheckpointCasRejectsTamperingAndMalformedPayloadLocks),
                () => Sync(CheckpointCasRejectsTamperingAndMalformedPayloadLocks)),
            (nameof(SharedMutationOwnerBlocksCrossLaneWhileOutcomeUnknownAsync),
                SharedMutationOwnerBlocksCrossLaneWhileOutcomeUnknownAsync),
            (nameof(ExactAtomicResultPersistsCoreReceiptAsync),
                ExactAtomicResultPersistsCoreReceiptAsync),
            (nameof(OwnedAppliedRecoverySurvivesSettledCatalogRevisionAsync),
                OwnedAppliedRecoverySurvivesSettledCatalogRevisionAsync),
            (nameof(AppliedAcknowledgementCannotOrphanUnreleasedOwnershipAsync),
                AppliedAcknowledgementCannotOrphanUnreleasedOwnershipAsync),
            (nameof(ReviewedCheckpointCanBeDiscardedAfterCatalogAndRevisionChange),
                () => Sync(ReviewedCheckpointCanBeDiscardedAfterCatalogAndRevisionChange)),
            (nameof(DiscardReviewRetainsOwnerPhaseAndCasBoundaries),
                () => Sync(DiscardReviewRetainsOwnerPhaseAndCasBoundaries)),
            (nameof(RestartLooksUpOnlyExactCommandAndRecoversReceiptAsync),
                RestartLooksUpOnlyExactCommandAndRecoversReceiptAsync),
            (nameof(LaterCleanSavesRecoverOriginalReceiptWithoutDispatchAsync),
                LaterCleanSavesRecoverOriginalReceiptWithoutDispatchAsync),
            (nameof(LaterRecoveryRejectsMissingMismatchedAndStaleResultsAsync),
                LaterRecoveryRejectsMissingMismatchedAndStaleResultsAsync),
            (nameof(LaterRecoveryBindsObservedRevisionAcrossPersistenceAsync),
                LaterRecoveryBindsObservedRevisionAcrossPersistenceAsync),
            (nameof(FailedResolutionRollbackRetainsCustodyAcrossReopenAsync),
                FailedResolutionRollbackRetainsCustodyAcrossReopenAsync),
#if !DURABILITY_MODEL
            (nameof(ManualProposalPublishesToBothSeamsAndSurvivesRestart),
                () => Sync(ManualProposalPublishesToBothSeamsAndSurvivesRestart)),
            (nameof(IncompleteStaleAndTamperedManualProposalsFailClosed),
                () => Sync(IncompleteStaleAndTamperedManualProposalsFailClosed)),
            (nameof(GuidedIntakeSelectsSavedRewardAndPublishesExactProposal),
                () => Sync(GuidedIntakeSelectsSavedRewardAndPublishesExactProposal)),
            (nameof(GuidedIntakeRejectsUnboundAndTamperedFacts),
                () => Sync(GuidedIntakeRejectsUnboundAndTamperedFacts)),
            (nameof(GuidedPublicationRejectsChangedRewardOwnerAndContext),
                () => Sync(GuidedPublicationRejectsChangedRewardOwnerAndContext)),
            (nameof(GuidedUnknownOutcomeObservesOriginalWithoutWriting),
                () => Sync(GuidedUnknownOutcomeObservesOriginalWithoutWriting)),
#endif
        };

        int failed = 0;
        foreach ((string name, Func<Task> run) in tests)
        {
            try
            {
                await run();
                Console.WriteLine($"PASS {name}");
            }
            catch (Exception exception)
            {
                failed++;
                Console.Error.WriteLine($"FAIL {name}: {exception.Message}");
            }
        }
        Console.WriteLine($"{tests.Length - failed}/{tests.Length} managed After Run authority tests passed.");
        return failed == 0 ? 0 : 1;
    }

    private static Task Sync(Action action)
    {
        action();
        return Task.CompletedTask;
    }

    private static void ExactDraftBindsProposalReviewsDigestsAndPlan()
    {
        Sr5AfterRunSettlementEditorState editor = Editor(Input());
        Sr5AfterRunSettlementDraft draft = Draft(editor);
        Require(draft.IsExact(), "Exact reviewed draft was rejected.");
        Require(draft.Binding.Identity == Identity, "Typed proposal/run/character identity changed.");
        Require(draft.Acknowledgements.AllReviewed, "All six explicit review acknowledgements were not retained.");
        Require(draft.Plan.GmReviewDigest == draft.Quote.GmReviewDigest, "GM review digest was lost.");
        Require(draft.Plan.OwnerReviewDigest == draft.Quote.OwnerReviewDigest, "Owner review digest was lost.");
        Require(draft.ToCommand().ExpectedBindingDigest == draft.Binding.BindingDigest, "Binding digest was lost.");
        Require(draft.ActionPlan.Kind == Sr5CareerActionKind.AfterRunSettlement, "Wrong action kind.");
        Require(draft.ActionPlan.IdempotencyKey.Length == 64, "Idempotency key is not canonical.");
        Require(draft.Candidate.RewardContext.IsExact(), "Reward context is not digest-bound.");
    }

    private static void AcknowledgementsPersistExactlySixInputsAndIgnoreDerivedInjection()
    {
        string[] expectedFields =
        [
            nameof(Sr5AfterRunReviewAcknowledgements.RunContextReviewed),
            nameof(Sr5AfterRunReviewAcknowledgements.RewardsReviewed),
            nameof(Sr5AfterRunReviewAcknowledgements.ConsequencesReviewed),
            nameof(Sr5AfterRunReviewAcknowledgements.ContactsReviewed),
            nameof(Sr5AfterRunReviewAcknowledgements.GmApprovalReviewed),
            nameof(Sr5AfterRunReviewAcknowledgements.OwnerApprovalReviewed)
        ];
        Sr5AfterRunReviewAcknowledgements reviewed = AllReviewed();
        string payload = JsonSerializer.Serialize(reviewed);
        using (JsonDocument document = JsonDocument.Parse(payload))
        {
            string[] actualFields = document.RootElement.EnumerateObject()
                .Select(static property => property.Name)
                .OrderBy(static name => name, StringComparer.Ordinal)
                .ToArray();
            Require(actualFields.SequenceEqual(
                    expectedFields.OrderBy(static name => name, StringComparer.Ordinal),
                    StringComparer.Ordinal),
                $"Review acknowledgements persisted fields outside the closed six-input schema: {payload}");
            Require(!document.RootElement.TryGetProperty(
                    nameof(Sr5AfterRunReviewAcknowledgements.AllReviewed),
                    out _),
                "Derived AllReviewed leaked into the durable checkpoint schema.");
        }

        Sr5AfterRunReviewAcknowledgements? roundTrip =
            JsonSerializer.Deserialize<Sr5AfterRunReviewAcknowledgements>(payload);
        Require(roundTrip == reviewed && roundTrip.AllReviewed,
            "Six-input review acknowledgements did not round-trip exactly.");

        Sr5AfterRunSettlementCheckpoint checkpoint =
            Sr5AfterRunSettlementCheckpoint.FromDraft(Draft(Editor(Input())));
        string checkpointPayload = JsonSerializer.Serialize(checkpoint);
        using (JsonDocument checkpointDocument = JsonDocument.Parse(checkpointPayload))
        {
            JsonElement persistedAcknowledgements = checkpointDocument.RootElement
                .GetProperty(nameof(Sr5AfterRunSettlementCheckpoint.Draft))
                .GetProperty(nameof(Sr5AfterRunSettlementDraft.Acknowledgements));
            string[] checkpointFields = persistedAcknowledgements.EnumerateObject()
                .Select(static property => property.Name)
                .OrderBy(static name => name, StringComparer.Ordinal)
                .ToArray();
            Require(checkpointFields.SequenceEqual(
                    expectedFields.OrderBy(static name => name, StringComparer.Ordinal),
                    StringComparer.Ordinal),
                "The actual durable checkpoint did not embed exactly six acknowledgement inputs.");
        }
        Sr5AfterRunSettlementCheckpoint? checkpointRoundTrip =
            JsonSerializer.Deserialize<Sr5AfterRunSettlementCheckpoint>(checkpointPayload);
        Require(checkpointRoundTrip is not null
                && checkpointRoundTrip.IsStructurallyValid()
                && checkpointRoundTrip.Draft.Acknowledgements == reviewed
                && checkpointRoundTrip.Draft.SemanticallyEquals(checkpoint.Draft),
            "The actual durable After Run checkpoint did not round-trip exactly.");

        string hostilePayload = payload[..^1]
            + $",\"{nameof(Sr5AfterRunReviewAcknowledgements.AllReviewed)}\":false}}";
        Sr5AfterRunReviewAcknowledgements? hostile =
            JsonSerializer.Deserialize<Sr5AfterRunReviewAcknowledgements>(hostilePayload);
        Require(hostile == reviewed && hostile.AllReviewed,
            "Injected derived AllReviewed changed the six authoritative review inputs.");
        string normalized = JsonSerializer.Serialize(hostile);
        Require(!normalized.Contains(
                $"\"{nameof(Sr5AfterRunReviewAcknowledgements.AllReviewed)}\"",
                StringComparison.Ordinal),
            "A hostile derived field survived acknowledgement normalization.");

        Sr5AfterRunReviewAcknowledgements pending = reviewed with
        {
            OwnerApprovalReviewed = false
        };
        Sr5AfterRunReviewAcknowledgements? pendingRoundTrip =
            JsonSerializer.Deserialize<Sr5AfterRunReviewAcknowledgements>(
                JsonSerializer.Serialize(pending));
        Require(pendingRoundTrip == pending && !pendingRoundTrip.AllReviewed,
            "Round-trip fabricated complete review from one false authoritative input.");
    }

    private static void PendingReviewsAndUnavailableCompositionFailClosed()
    {
        Sr5AfterRunSettlementEditorState pending = Editor(Input() with
        {
            OwnerReview = null
        });
        bool created = Sr5AfterRunSettlementDraft.TryCreate(
            pending,
            pending.Candidates.Single(),
            OwnerId,
            TransactionId,
            AllReviewed(),
            out _,
            out string blocker);
        Require(!created, "Pending owner review became a settlement draft.");
        Require(blocker.Contains("owner", StringComparison.OrdinalIgnoreCase),
            "Pending owner review did not explain the blocker.");

        Sr5AfterRunSettlementEditorState unavailable =
            Sr5AfterRunSettlementEditorState.Unavailable(
                WorkspaceId,
                41,
                "workspace adapter unavailable");
        Require(unavailable.IsExact(), "Explicit unavailable projection is incoherent.");
        Require(!Sr5AfterRunSettlementDraft.TryCreate(
                unavailable,
                null,
                OwnerId,
                TransactionId,
                AllReviewed(),
                out _,
                out _),
            "Unavailable default composition fabricated a draft.");
    }

    private static void EntryGuardRejectsEveryNonCleanSavedBinding()
    {
        Sr5CareerRunnerBinding exact = Binding(41);
        Require(Sr5AfterRunSettlementEntryGuard.TryValidate(exact, out string blocker),
            blocker);

        Sr5CareerRunnerBinding[] hostile =
        [
            exact with { SavedRevision = 40 },
            exact with { IsDirty = true },
            exact with { Error = "workspace read failed" },
            exact with { Created = false },
            exact with { GameEdition = "SR6" },
            exact with { WorkspaceId = null }
        ];
        foreach (Sr5CareerRunnerBinding binding in hostile)
        {
            Require(!Sr5AfterRunSettlementEntryGuard.TryValidate(
                    binding,
                    out blocker),
                "A non-clean/saved runner binding opened After Run settlement.");
            Require(!string.IsNullOrWhiteSpace(blocker),
                "A rejected After Run binding did not expose a blocker.");
        }

        foreach (Sr5CareerRunnerBinding binding in hostile)
        {
            bool rejected = false;
            try
            {
                Sr5AfterRunSettlementEntryGuard.Require(binding);
            }
            catch (InvalidOperationException exception)
            {
                rejected = true;
                Require(!string.IsNullOrWhiteSpace(exception.Message),
                    "The throwing guard lost its explicit blocker.");
            }
            Require(rejected,
                "A hostile After Run binding bypassed the throwing guard.");
        }
    }

    private static void CheckpointCasRejectsTamperingAndMalformedPayloadLocks()
    {
        Sr5AfterRunSettlementEditorState editor = Editor(Input());
        Sr5AfterRunSettlementDraft draft = Draft(editor);
        var presenter = new FakePresenter(Binding(41));
        var owner = new TestOwner(OwnerId);
        var authority = new Sr5AfterRunSettlementLiveCheckpointAuthority(
            owner,
            editor,
            () => presenter.Binding);
        var backend = new MemoryBackend();
        var store = new Sr5AfterRunSettlementCheckpointStore(
            backend,
            authority,
            new Sr5CareerMutationOwnerStore(new MemoryBackend()));
        Sr5AfterRunSettlementCheckpoint reviewed =
            Sr5AfterRunSettlementCheckpoint.FromDraft(draft);
        Require(store.TryCreate(reviewed, out Sr5AfterRunSettlementCheckpoint stored, out string blocker), blocker);
        Sr5AfterRunSettlementCheckpointCas forged =
            Sr5AfterRunSettlementCheckpointCas.From(stored) with { Version = 999 };
        Require(!store.TryBeginApply(forged, out _, out blocker),
            "Forged CAS began settlement apply.");
        Require(store.TryDeleteReviewed(
            Sr5AfterRunSettlementCheckpointCas.From(stored), out blocker), blocker);

        backend.Payload = "{malformed";
        Require(!store.TryRead(out _, out blocker), "Malformed journal was readable.");
        Require(blocker.Contains("replay-blocking", StringComparison.Ordinal),
            "Malformed journal did not remain a replay-blocking lock.");
        Require(!store.TryCreate(reviewed, out _, out blocker),
            "Malformed prior journal was silently overwritten.");
    }

    private static async Task SharedMutationOwnerBlocksCrossLaneWhileOutcomeUnknownAsync()
    {
        Sr5AfterRunSettlementEditorState editor = Editor(Input());
        Sr5AfterRunSettlementDraft draft = Draft(editor);
        var presenter = new FakePresenter(Binding(41))
        {
            SettleHandler = _ => null
        };
        var owner = new TestOwner(OwnerId);
        var checkpointBackend = new MemoryBackend();
        var ownerBackend = new MemoryBackend();
        var mutationOwners = new Sr5CareerMutationOwnerStore(ownerBackend);
        var authority = new Sr5AfterRunSettlementLiveCheckpointAuthority(
            owner,
            editor,
            () => presenter.Binding);
        var store = new Sr5AfterRunSettlementCheckpointStore(
            checkpointBackend,
            authority,
            mutationOwners);
        Require(store.TryCreate(
            Sr5AfterRunSettlementCheckpoint.FromDraft(draft),
            out Sr5AfterRunSettlementCheckpoint reviewed,
            out string blocker), blocker);
        Require(store.TryBeginApply(
            Sr5AfterRunSettlementCheckpointCas.From(reviewed),
            out Sr5AfterRunSettlementCheckpoint applying,
            out blocker), blocker);

        var coordinator = new Sr5AfterRunSettlementCoordinator(presenter, owner);
        Sr5AfterRunSettlementApplyResult result = await coordinator.ApplyAsync(
            draft,
            applying,
            store);
        Require(result.Status == Sr5AfterRunSettlementApplyStatus.OutcomeUnknown,
            "Missing service result did not remain OutcomeUnknown.");
        Require(!store.TryRecordAuthoritativeResolution(
                Sr5AfterRunSettlementCheckpointCas.From(applying),
                result.Resolution,
                out _,
                out _),
            "OutcomeUnknown advanced the durable checkpoint.");

        var restartedOwners = new Sr5CareerMutationOwnerStore(ownerBackend);
        Require(!restartedOwners.TryRunWhenUnowned(
                () => (true, string.Empty),
                out blocker),
            "A foreign Career lane bypassed the unresolved After Run owner.");
        Require(blocker.Contains("unresolved", StringComparison.OrdinalIgnoreCase),
            "Cross-lane durable owner blocker was not visible.");
    }

    private static async Task ExactAtomicResultPersistsCoreReceiptAsync()
    {
        Sr5AfterRunSettlementEditorState editor = Editor(Input());
        Sr5AfterRunSettlementDraft draft = Draft(editor);
        CharacterAfterRunSettlementReceipt receipt = Receipt(draft);
        var presenter = new FakePresenter(Binding(41));
        presenter.SettleHandler = command =>
        {
            presenter.Binding = Binding(42);
            return SuccessResult(draft, receipt, command, replayed: false);
        };
        var owner = new TestOwner(OwnerId);
        var ownerBackend = new MemoryBackend();
        var authority = new Sr5AfterRunSettlementLiveCheckpointAuthority(
            owner,
            editor,
            () => presenter.Binding);
        var store = new Sr5AfterRunSettlementCheckpointStore(
            new MemoryBackend(),
            authority,
            new Sr5CareerMutationOwnerStore(ownerBackend));
        Require(store.TryCreate(
            Sr5AfterRunSettlementCheckpoint.FromDraft(draft),
            out Sr5AfterRunSettlementCheckpoint reviewed,
            out string blocker), blocker);
        Require(store.TryBeginApply(
            Sr5AfterRunSettlementCheckpointCas.From(reviewed),
            out Sr5AfterRunSettlementCheckpoint applying,
            out blocker), blocker);

        var coordinator = new Sr5AfterRunSettlementCoordinator(presenter, owner);
        Sr5AfterRunSettlementApplyResult result = await coordinator.ApplyAsync(
            draft,
            applying,
            store);
        Require(result.Status == Sr5AfterRunSettlementApplyStatus.Applied,
            result.Message);
        Require(store.TryRecordAuthoritativeResolution(
            Sr5AfterRunSettlementCheckpointCas.From(applying),
            result.Resolution,
            out Sr5AfterRunSettlementCheckpoint applied,
            out blocker), blocker);
        Require(applied.Phase == Sr5CareerCheckpointPhase.Applied,
            "Applied receipt was not durably journaled.");
        Require(applied.Receipt?.ReceiptDigest == receipt.ReceiptDigest,
            "Wrong Core receipt was stored.");
        Require(string.IsNullOrWhiteSpace(ownerBackend.Payload),
            "Resolved mutation owner was not retired.");
    }

    private static async Task OwnedAppliedRecoverySurvivesSettledCatalogRevisionAsync()
    {
        Sr5AfterRunSettlementEditorState editor = Editor(Input());
        Sr5AfterRunSettlementDraft draft = Draft(editor);
        CharacterAfterRunSettlementReceipt receipt = Receipt(draft);
        var presenter = new FakePresenter(Binding(41));
        presenter.SettleHandler = command =>
        {
            presenter.Binding = Binding(42);
            return SuccessResult(draft, receipt, command, replayed: false);
        };
        var owner = new TestOwner(OwnerId);
        var checkpointBackend = new MemoryBackend();
        var authority = new Sr5AfterRunSettlementLiveCheckpointAuthority(
            owner,
            editor,
            () => presenter.Binding);
        var store = new Sr5AfterRunSettlementCheckpointStore(
            checkpointBackend,
            authority,
            new Sr5CareerMutationOwnerStore(new MemoryBackend()));
        Require(store.TryCreate(
            Sr5AfterRunSettlementCheckpoint.FromDraft(draft),
            out Sr5AfterRunSettlementCheckpoint reviewed,
            out string blocker), blocker);
        Require(store.TryBeginApply(
            Sr5AfterRunSettlementCheckpointCas.From(reviewed),
            out Sr5AfterRunSettlementCheckpoint applying,
            out blocker), blocker);
        var coordinator = new Sr5AfterRunSettlementCoordinator(presenter, owner);
        Sr5AfterRunSettlementApplyResult result = await coordinator.ApplyAsync(
            draft,
            applying,
            store);
        Require(store.TryRecordAuthoritativeResolution(
            Sr5AfterRunSettlementCheckpointCas.From(applying),
            result.Resolution,
            out Sr5AfterRunSettlementCheckpoint applied,
            out blocker), blocker);
        Require(applied.Phase == Sr5CareerCheckpointPhase.Applied,
            "Applied checkpoint was not durable before recovery routing.");
        Require(store.TryReadOwnedRecovery(
            out Sr5AfterRunSettlementCheckpoint recovered,
            out blocker), blocker);
        Require(recovered.Phase == Sr5CareerCheckpointPhase.Applied
            && recovered.Version == applied.Version
            && recovered.Draft.SemanticallyEquals(applied.Draft),
            "The exact Applied checkpoint was not recoverable at successor revision.");

        var foreignAuthority = new Sr5AfterRunSettlementLiveCheckpointAuthority(
            new TestOwner(Guid.Parse("66666666-6666-6666-6666-666666666666")),
            editor,
            () => presenter.Binding);
        var foreignStore = new Sr5AfterRunSettlementCheckpointStore(
            checkpointBackend,
            foreignAuthority,
            new Sr5CareerMutationOwnerStore(new MemoryBackend()));
        Require(!foreignStore.TryReadOwnedRecovery(out _, out blocker)
            && blocker.Contains("replay-blocking", StringComparison.Ordinal),
            "A foreign owner opened the durable Applied recovery checkpoint.");
        Require(!foreignStore.TryReadOwnedRecordedReceipt(out _, out _),
            "Historical display crossed the local owner boundary.");

        presenter.Binding = Binding(43);
        Require(!store.TryReadOwnedRecovery(out _, out blocker)
            && blocker.Contains("replay-blocking", StringComparison.Ordinal),
            "A later unrelated runner revision opened the stale Applied checkpoint.");
        Require(store.TryReadOwnedRecordedReceipt(out var recorded, out blocker), blocker);
        Require(recorded.Receipt?.ReceiptDigest == applied.Receipt?.ReceiptDigest
            && recorded.Draft.ExpectedWorkspaceRevision == 41,
            "Historical display rebound the old receipt to the new revision.");
        string retained = checkpointBackend.Payload;
        foreach (var invalid in new[]
        {
            Binding(41),
            Binding(43) with { IsDirty = true },
            Binding(43) with { SavedRevision = 42 },
            Binding(43) with { Error = "Reload failed" },
            Binding(43) with { Created = false },
            Binding(43) with { GameEdition = "SR6" },
            Binding(43) with { WorkspaceId = new CharacterWorkspaceId("foreign-runner") }
        })
        {
            presenter.Binding = invalid;
            Require(!store.TryReadOwnedRecordedReceipt(out _, out _),
                "An invalid runner admitted historical receipt display.");
            Require(!store.TryDeleteApplied(Sr5AfterRunSettlementCheckpointCas.From(applied), out _),
                "An invalid runner admitted receipt acknowledgment.");
            Require(checkpointBackend.Payload == retained, "Invalid history access changed the checkpoint.");
        }
        presenter.Binding = Binding(43);
        Require(!authority.OwnsRecordedReceipt(reviewed) && !authority.OwnsRecordedReceipt(applying),
            "Unresolved work was admitted as historical receipt authority.");
        Require(!store.TryDeleteApplied(Sr5AfterRunSettlementCheckpointCas.From(applied) with { Version = applied.Version + 1 }, out _),
            "A stale history action bypassed checkpoint CAS.");
        Require(store.TryDeleteApplied(Sr5AfterRunSettlementCheckpointCas.From(applied), out blocker), blocker);
        Require(checkpointBackend.Payload.Length == 0, "Later saved revisions stranded the acknowledged receipt.");
    }

    private static async Task RestartLooksUpOnlyExactCommandAndRecoversReceiptAsync()
    {
        Sr5AfterRunSettlementEditorState editor = Editor(Input());
        Sr5AfterRunSettlementDraft draft = Draft(editor);
        CharacterAfterRunSettlementReceipt receipt = Receipt(draft);
        var presenter = new FakePresenter(Binding(41));
        var owner = new TestOwner(OwnerId);
        var checkpointBackend = new MemoryBackend();
        var ownerBackend = new MemoryBackend();
        var authority = new Sr5AfterRunSettlementLiveCheckpointAuthority(
            owner,
            editor,
            () => presenter.Binding);
        var firstStore = new Sr5AfterRunSettlementCheckpointStore(
            checkpointBackend,
            authority,
            new Sr5CareerMutationOwnerStore(ownerBackend));
        Require(firstStore.TryCreate(
            Sr5AfterRunSettlementCheckpoint.FromDraft(draft),
            out Sr5AfterRunSettlementCheckpoint reviewed,
            out string blocker), blocker);
        Require(firstStore.TryBeginApply(
            Sr5AfterRunSettlementCheckpointCas.From(reviewed),
            out Sr5AfterRunSettlementCheckpoint applying,
            out blocker), blocker);

        var restartedStore = new Sr5AfterRunSettlementCheckpointStore(
            checkpointBackend,
            authority,
            new Sr5CareerMutationOwnerStore(ownerBackend));
        Require(restartedStore.TryRead(
            out Sr5AfterRunSettlementCheckpoint recoveredApplying,
            out blocker), blocker);
        Require(
            Sr5AfterRunSettlementCheckpointCas.From(recoveredApplying)
                .Matches(applying)
            && recoveredApplying.Draft.SemanticallyEquals(applying.Draft),
            "Restart did not recover the exact Applying command.");
        int calls = 0;
        int settlements = 0;
        presenter.SettleHandler = _ =>
        {
            settlements++;
            throw new InvalidOperationException("Recovery must never redispatch settlement.");
        };
        presenter.LookupHandler = command =>
        {
            calls++;
            Require(command == draft.ToCommand(), "Restart looked up a different command.");
            presenter.Binding = Binding(42);
            return SuccessResult(draft, receipt, command, replayed: true);
        };
        var coordinator = new Sr5AfterRunSettlementCoordinator(presenter, owner);
        Sr5AfterRunSettlementRecoveryResolution resolution = await coordinator.ResolveAsync(
            recoveredApplying,
            restartedStore);
        Require(calls == 1 && settlements == 0,
            "Restart recovery must issue exactly one read-only lookup and no settlement.");
        Require(resolution.Status == Sr5AfterRunSettlementRecoveryStatus.AppliedVerified,
            resolution.Message);
        Require(restartedStore.TryRecordAuthoritativeResolution(
            Sr5AfterRunSettlementCheckpointCas.From(recoveredApplying),
            resolution,
            out Sr5AfterRunSettlementCheckpoint applied,
            out blocker), blocker);
        Require(applied.Receipt?.ReceiptDigest == receipt.ReceiptDigest,
            "Restart recovery stored a different receipt.");
    }

    private static async Task LaterCleanSavesRecoverOriginalReceiptWithoutDispatchAsync()
    {
        foreach (long revision in new[] { 43L, 47L, long.MaxValue })
        {
            var f = new LaterRecoveryFixture();
            await f.LoseResponseAsync();
            f.Presenter.Binding = Binding(revision);
            // Restart with the persisted original command, even when today's
            // catalog no longer describes the reviewed proposal/revision.
            var authority = new Sr5AfterRunSettlementLiveCheckpointAuthority(
                f.Owner, f.Editor with { WorkspaceRevision = revision, Candidates = [] },
                () => f.Presenter.Binding);
            var restarted = new Sr5AfterRunSettlementCheckpointStore(
                f.Backend, authority, new Sr5CareerMutationOwnerStore(f.OwnerBackend));
            Require(restarted.TryReadOwnedRecovery(out var applying, out string blocker), blocker);
            Require(applying.Draft.SemanticallyEquals(f.Draft)
                && authority.OwnsRecoveryLookup(applying) && !authority.OwnsCurrentRunner(applying),
                "A later save changed original intent or broadened dispatch authority.");
            bool refused = false;
            try { await f.Coordinator.ApplyAsync(f.Draft, applying, restarted); }
            catch (InvalidOperationException) { refused = true; }
            Require(refused && f.Dispatches == 1, "A changed runner admitted repeated dispatch.");
            Require(!restarted.TryBeginApply(Sr5AfterRunSettlementCheckpointCas.From(applying), out _, out _)
                && !restarted.TryDeleteApplied(Sr5AfterRunSettlementCheckpointCas.From(applying), out _),
                "An unresolved checkpoint admitted fresh apply or deletion.");
            var resolution = await f.Coordinator.ResolveAsync(applying, restarted);
            Require(resolution.Status == Sr5AfterRunSettlementRecoveryStatus.AppliedVerified
                && resolution.ObservedWorkspaceRevision == revision, resolution.Message);
            Require(restarted.TryRecordAuthoritativeResolution(
                Sr5AfterRunSettlementCheckpointCas.From(applying), resolution, out var applied, out blocker), blocker);
            Require(applied.Receipt?.ReceiptDigest == f.Receipt.ReceiptDigest
                && applied.Draft.SemanticallyEquals(f.Draft) && f.OwnerBackend.Payload.Length == 0
                && restarted.TryReadOwnedRecordedReceipt(out _, out _)
                && f.Lookups == 1 && f.Dispatches == 1,
                "Later recovery lost the original receipt, custody, or dispatch boundary.");
        }
    }

    private static async Task LaterRecoveryRejectsMissingMismatchedAndStaleResultsAsync()
    {
        foreach (string change in new[] { "missing", "lineage", "receipt", "other-receipt", "command", "quote", "other-intent", "digest",
            "result-revision", "applied", "owner", "runner", "dirty", "unsaved", "error", "not-career", "edition", "advanced" })
        {
            var f = new LaterRecoveryFixture();
            await f.LoseResponseAsync();
            f.Presenter.Binding = Binding(43);
            string journal = f.Backend.Payload;
            string custody = f.OwnerBackend.Payload;
            f.Presenter.LookupHandler = command =>
            {
                f.Lookups++;
                var result = SuccessResult(f.Draft, f.Receipt, command, replayed: true, observedRevision: 43);
                switch (change)
                {
                    case "missing": return null;
                    // Core uses IdempotencyConflict when the saved lineage cannot replay the receipt.
                    case "lineage": return result with { Outcome = CharacterAfterRunSettlementServiceOutcome.IdempotencyConflict, Receipt = null };
                    case "receipt": return result with { Receipt = null };
                    case "other-receipt": return SuccessResult(f.Draft,
                        Receipt(Draft(Editor(Input() with { CurrentHeat = 2 }))), command,
                        replayed: true, observedRevision: 43);
                    case "command": return result with { TransactionId = Guid.NewGuid() };
                    case "quote": return result with { ReviewedQuote = null };
                    case "other-intent":
                        var other = Draft(Editor(Input() with { HeatDelta = 3 }));
                        return SuccessResult(other, Receipt(other), other.ToCommand(), replayed: true, observedRevision: 43);
                    case "digest": return result with { ResultDigest = new string('0', 64) };
                    case "result-revision": return SuccessResult(f.Draft, f.Receipt, command, replayed: true, observedRevision: 42);
                    case "applied": return SuccessResult(f.Draft, f.Receipt, command, replayed: false, observedRevision: 43);
                    case "owner": f.Owner.CurrentOwnerId = Guid.NewGuid(); break;
                    case "runner": f.Presenter.Binding = Binding(43) with { WorkspaceId = new CharacterWorkspaceId("another-runner") }; break;
                    case "dirty": f.Presenter.Binding = Binding(43) with { IsDirty = true }; break;
                    case "unsaved": f.Presenter.Binding = Binding(43) with { SavedRevision = 42 }; break;
                    case "error": f.Presenter.Binding = Binding(43) with { Error = "Reload failed" }; break;
                    case "not-career": f.Presenter.Binding = Binding(43) with { Created = false }; break;
                    case "edition": f.Presenter.Binding = Binding(43) with { GameEdition = "SR6" }; break;
                    case "advanced": f.Presenter.Binding = Binding(44); break;
                }
                return result;
            };
            var resolution = await f.Coordinator.ResolveAsync(f.Applying, f.Store);
            Require(resolution.Status == Sr5AfterRunSettlementRecoveryStatus.OutcomeUnknown,
                $"Later recovery accepted {change}.");
            Require(!f.Store.TryRecordAuthoritativeResolution(
                Sr5AfterRunSettlementCheckpointCas.From(f.Applying), resolution, out _, out _)
                && f.Backend.Payload == journal && f.OwnerBackend.Payload == custody
                && f.Dispatches == 1 && f.Lookups == 1,
                $"Unresolved {change} lost custody or dispatched another command.");
        }
    }

    private static async Task LaterRecoveryBindsObservedRevisionAcrossPersistenceAsync()
    {
        foreach (string race in new[] { "before-persist", "owner-read", "journal-write" })
        {
            var f = new LaterRecoveryFixture();
            await f.LoseResponseAsync();
            f.Presenter.Binding = Binding(43);
            var resolution = await f.Coordinator.ResolveAsync(f.Applying, f.Store);
            Require(resolution.Status == Sr5AfterRunSettlementRecoveryStatus.AppliedVerified, resolution.Message);
            string journal = f.Backend.Payload;
            string custody = f.OwnerBackend.Payload;
            Action advance = () => f.Presenter.Binding = Binding(44);
            if (race == "before-persist") advance();
            else if (race == "owner-read")
                f.OwnerBackend.BeforeRead = () => { f.OwnerBackend.BeforeRead = null; advance(); };
            else
                f.Backend.BeforeWrite = () => { f.Backend.BeforeWrite = null; advance(); };
            Require(!f.Store.TryRecordAuthoritativeResolution(
                Sr5AfterRunSettlementCheckpointCas.From(f.Applying), resolution, out _, out _)
                && f.Backend.Payload == journal && f.OwnerBackend.Payload == custody,
                $"A {race} race persisted a receipt against an unobserved revision or released custody.");
            Require(!f.Store.TryRecordAuthoritativeResolution(
                Sr5AfterRunSettlementCheckpointCas.From(f.Applying),
                resolution with { ObservedWorkspaceRevision = 44 }, out _, out _),
                "Changing the observed revision bypassed the authority proof.");
            // Only another explicit lookup can authorize the newly saved revision.
            var fresh = await f.Coordinator.ResolveAsync(f.Applying, f.Store);
            Require(fresh.ObservedWorkspaceRevision == 44 && f.Store.TryRecordAuthoritativeResolution(
                Sr5AfterRunSettlementCheckpointCas.From(f.Applying), fresh, out _, out _)
                && f.Dispatches == 1 && f.Lookups == 2,
                "A rejected persistence race stranded recovery or caused redispatch.");
        }
    }

    private static async Task FailedResolutionRollbackRetainsCustodyAcrossReopenAsync()
    {
        var f = new LaterRecoveryFixture();
        await f.LoseResponseAsync();
        f.Presenter.Binding = Binding(43);
        var resolution = await f.Coordinator.ResolveAsync(f.Applying, f.Store);
        Require(resolution.Status == Sr5AfterRunSettlementRecoveryStatus.AppliedVerified, resolution.Message);
        string custody = f.OwnerBackend.Payload;
        int writes = 0;
        f.Backend.BeforeWrite = () =>
        {
            if (++writes == 1) f.Presenter.Binding = Binding(44);
            else throw new IOException("Injected rollback write failure.");
        };
        Require(!f.Store.TryRecordAuthoritativeResolution(
            Sr5AfterRunSettlementCheckpointCas.From(f.Applying), resolution, out _, out _)
            && writes == 2 && f.OwnerBackend.Payload == custody,
            "A failed authorization and rollback released custody or reported success.");
        string pending = f.Backend.Payload;
        // Old schema readers must also see the original Applying proof, while
        // the staged candidate retains the original receipt for inspection.
        var legacy = JsonSerializer.Deserialize<Sr5AfterRunSettlementCheckpoint>(pending)!;
        Require(legacy.IsStructurallyValid() && legacy.Phase == Sr5CareerCheckpointPhase.Applying
            && Sr5AfterRunSettlementCheckpointCas.From(f.Applying).Matches(legacy)
            && legacy.Draft.SemanticallyEquals(f.Draft),
            "The uncertain transition lost its original Applying checkpoint or schema compatibility.");
        using var document = JsonDocument.Parse(pending);
        var candidate = document.RootElement.GetProperty("PendingResolution")
            .Deserialize<Sr5AfterRunSettlementCheckpoint>()!;
        Require(candidate.IsStructurallyValid() && candidate.Receipt?.ReceiptDigest == f.Receipt.ReceiptDigest,
            "The uncertain transition lost the original candidate receipt.");

        var authority = new Sr5AfterRunSettlementLiveCheckpointAuthority(f.Owner, f.Editor, () => f.Presenter.Binding);
        var reopened = new Sr5AfterRunSettlementCheckpointStore(
            f.Backend, authority, new Sr5CareerMutationOwnerStore(f.OwnerBackend));
        Require(reopened.TryRead(out var applying, out string blocker)
            && applying.Phase == Sr5CareerCheckpointPhase.Applying
            && reopened.TryReadOwnedRecovery(out applying, out blocker), blocker);
        Require(!reopened.TryReadOwnedRecordedReceipt(out _, out _)
            && !reopened.TryBeginApply(Sr5AfterRunSettlementCheckpointCas.From(applying), out _, out _)
            && !reopened.TryDeleteApplied(Sr5AfterRunSettlementCheckpointCas.From(candidate), out _)
            && f.Backend.Payload == pending && f.OwnerBackend.Payload == custody
            && f.Lookups == 1 && f.Dispatches == 1,
            "Reopen exposed an unconfirmed receipt, released custody, or replayed the command.");
        // Even a return to the original revision cannot turn this guarded
        // Applying checkpoint into dispatch permission.
        f.Presenter.Binding = Binding(f.Draft.ExpectedWorkspaceRevision);
        bool refused = false;
        try { await f.Coordinator.ApplyAsync(f.Draft, applying, reopened); }
        catch (InvalidOperationException) { refused = true; }
        Require(refused && f.Dispatches == 1, "A pending resolution authorized a resend.");
        f.Presenter.Binding = Binding(44);
        f.Backend.BeforeWrite = null;
        Require(!reopened.TryRecordAuthoritativeResolution(
            Sr5AfterRunSettlementCheckpointCas.From(applying), resolution, out _, out _)
            && !reopened.TryRecordAuthoritativeResolution(
                Sr5AfterRunSettlementCheckpointCas.From(applying),
                resolution with { ObservedWorkspaceRevision = 44 }, out _, out _)
            && f.Backend.Payload == pending && f.OwnerBackend.Payload == custody,
            "Reopen reused a stale or altered authority proof.");
        var fresh = await f.Coordinator.ResolveAsync(applying, reopened);
        Require(fresh.ObservedWorkspaceRevision == 44, fresh.Message);
        Require(reopened.TryRecordAuthoritativeResolution(
            Sr5AfterRunSettlementCheckpointCas.From(applying), fresh, out var applied, out blocker), blocker);
        Require(applied.Receipt?.ReceiptDigest == f.Receipt.ReceiptDigest
            && applied.Draft.SemanticallyEquals(f.Draft) && f.OwnerBackend.Payload.Length == 0
            && reopened.TryReadOwnedRecordedReceipt(out _, out _)
            && f.Dispatches == 1 && f.Lookups == 2,
            "Fresh explicit recovery stranded the receipt or changed the original command.");
    }

    private sealed class LaterRecoveryFixture
    {
        public readonly Sr5AfterRunSettlementEditorState Editor = AfterRunAuthorityHarness.Editor(Input());
        public readonly Sr5AfterRunSettlementDraft Draft;
        public readonly CharacterAfterRunSettlementReceipt Receipt;
        public readonly FakePresenter Presenter = new(Binding(41));
        public readonly TestOwner Owner = new(OwnerId);
        public readonly MemoryBackend Backend = new();
        public readonly MemoryBackend OwnerBackend = new();
        public readonly Sr5AfterRunSettlementCheckpointStore Store;
        public readonly Sr5AfterRunSettlementCoordinator Coordinator;
        public readonly Sr5AfterRunSettlementCheckpoint Applying;
        public int Dispatches;
        public int Lookups;

        public LaterRecoveryFixture()
        {
            Draft = AfterRunAuthorityHarness.Draft(Editor);
            Receipt = AfterRunAuthorityHarness.Receipt(Draft);
            var authority = new Sr5AfterRunSettlementLiveCheckpointAuthority(Owner, Editor, () => Presenter.Binding);
            Store = new(Backend, authority, new Sr5CareerMutationOwnerStore(OwnerBackend));
            Coordinator = new(Presenter, Owner);
            Require(Store.TryCreate(Sr5AfterRunSettlementCheckpoint.FromDraft(Draft), out var reviewed, out string blocker), blocker);
            Require(Store.TryBeginApply(Sr5AfterRunSettlementCheckpointCas.From(reviewed), out var applying, out blocker), blocker);
            Applying = applying;
            Presenter.SettleHandler = command =>
            {
                Require(command == Draft.ToCommand(), "Dispatch changed the original command.");
                Dispatches++;
                Presenter.Binding = Binding(42);
                throw new IOException("Injected lost response after n+1 committed.");
            };
            Presenter.LookupHandler = command =>
            {
                Require(command == Draft.ToCommand(), "Recovery changed the original command.");
                Lookups++;
                return SuccessResult(Draft, Receipt, command, replayed: true,
                    observedRevision: Presenter.Binding.ContentRevision);
            };
        }

        public async Task LoseResponseAsync()
        {
            var result = await Coordinator.ApplyAsync(Draft, Applying, Store);
            Require(result.Status == Sr5AfterRunSettlementApplyStatus.OutcomeUnknown && Dispatches == 1,
                "Lost acknowledgement did not retain an unknown Applying settlement.");
        }
    }

#if !DURABILITY_MODEL
    private static void ManualProposalPublishesToBothSeamsAndSurvivesRestart()
    {
        var snapshots = new ManualSnapshotSource(ManualSnapshot(41));
        var backend = new ManualProposalBackend();
        var source = new Sr5AfterRunManualProposalSource(snapshots, backend);
        Sr5AfterRunManualProposalSubmission submission = ManualSubmission();

        Sr5AfterRunManualProposalPublishResult published = source.Publish(submission);
        Require(published.Published && !published.Replayed, published.Blocker);
        Require(published.Proposal?.IsExact() == true,
            "Published manual proposal is not canonical and digest-bound.");
        Require(!string.IsNullOrWhiteSpace(backend.Payload),
            "Published manual proposal was not durable.");

        Sr5AfterRunProposalCatalogResult catalog = source.Load(WorkspaceId);
        Require(catalog.Status == Sr5AfterRunCatalogStatus.Available
            && catalog.Entries.Count == 1,
            "Published proposal did not enter the Android catalog exactly once.");
        CharacterAfterRunSettlementProposalProjectionResult projection = source.Read(
            new CharacterAfterRunSettlementProposalProjectionRequest(
                WorkspaceId,
                41,
                Identity,
                snapshots.Snapshot.CharacterProjectionDigest)
                { CurrentContextDigest = snapshots.Snapshot.CurrentContextDigest });
        Require(
            projection.Outcome
                == CharacterAfterRunSettlementProposalProjectionOutcome.Available
            && projection.Projection is not null,
            projection.Error ?? "Core projection seam remained unavailable.");
        CharacterAfterRunSettlementProposalProjection exactProjection =
            projection.Projection
            ?? throw new InvalidOperationException(
                "Available Core projection response omitted the projection.");
        Require(CombinedInputCreatesSettleableQuote(
                snapshots.Snapshot,
                exactProjection),
            "Published projection did not survive the same Core quote preflight.");

        var restarted = new Sr5AfterRunManualProposalSource(snapshots, backend);
        Require(restarted.Load(WorkspaceId).Status == Sr5AfterRunCatalogStatus.Available,
            "Process restart did not reopen the durable manual proposal.");
        Sr5AfterRunManualProposalPublishResult replay = restarted.Publish(submission);
        Require(replay.Published && replay.Replayed
            && replay.Proposal?.ProposalDigest == published.Proposal!.ProposalDigest,
            "Exact repeat publication was not a deterministic replay.");
    }

    private static void IncompleteStaleAndTamperedManualProposalsFailClosed()
    {
        var snapshots = new ManualSnapshotSource(ManualSnapshot(41));
        var backend = new ManualProposalBackend();
        var source = new Sr5AfterRunManualProposalSource(snapshots, backend);
        Sr5AfterRunManualProposalPublishResult pending = source.Publish(
            ManualSubmission() with { GmApproved = false });
        Require(!pending.Published && string.IsNullOrWhiteSpace(backend.Payload),
            "Missing explicit GM approval registered a proposal.");

        Sr5AfterRunManualProposalPublishResult exact = source.Publish(ManualSubmission());
        Require(exact.Published, exact.Blocker);
        string durable = backend.Payload;
        backend.Payload = durable.Replace(
            "\"KarmaAward\":8",
            "\"KarmaAward\":9",
            StringComparison.Ordinal);
        Require(source.Load(WorkspaceId).Status == Sr5AfterRunCatalogStatus.Corrupt,
            "Tampered durable proposal remained available.");

        backend.Payload = durable;
        snapshots.Snapshot = ManualSnapshot(42);
        Require(source.Load(WorkspaceId).Status == Sr5AfterRunCatalogStatus.Missing,
            "Proposal from an old saved revision remained discoverable.");
        CharacterAfterRunSettlementProposalProjectionResult stale = source.Read(
            new CharacterAfterRunSettlementProposalProjectionRequest(
                WorkspaceId,
                42,
                Identity,
                snapshots.Snapshot.CharacterProjectionDigest)
                { CurrentContextDigest = snapshots.Snapshot.CurrentContextDigest });
        Require(
            stale.Outcome
                == CharacterAfterRunSettlementProposalProjectionOutcome.Conflict,
            "Core projection accepted a stale workspace/revision binding.");
    }

    private static void GuidedIntakeSelectsSavedRewardAndPublishesExactProposal()
    {
        var snapshots = new ManualSnapshotSource(ManualSnapshot(41));
        var backend = new ManualProposalBackend();
        var source = new Sr5AfterRunManualProposalSource(snapshots, backend);
        Require(source.TryReadIntake(WorkspaceId, out var snapshot, out string blocker), blocker);
        var draft = new Sr5AfterRunGuidedDraft(snapshot);
        CharacterAfterRunRewardReceipt reward = snapshot.GuidedFacts!.Rewards.Single();
        Require(draft.Choices.Single() == reward && draft.Select(reward.RewardId),
            "Guided intake did not admit the exact saved reward.");
        Require(draft.Identity == Sr5AfterRunGuidedDraft.IdentityFor(snapshot, reward)
            && draft.Identity.RunId == reward.RewardId
            && draft.Identity.CharacterId == snapshot.GuidedFacts.LocalCharacterId,
            "Guided proposal identity was not linked to the saved runner and reward.");
        Sr5AfterRunManualProposalSubmission submission = GuidedSubmission(snapshot);
        Require(draft.GmReviewId == submission.GmReviewId
            && draft.OwnerReviewId == submission.OwnerReviewId
            && draft.IsCurrent(snapshot), "Guided review authority changed.");
        var result = source.Publish(draft.Freeze(submission));
        Require(result.Published && !result.Replayed && backend.Writes == 1, result.Blocker);
        var projection = source.Read(new(WorkspaceId, snapshot.ContentRevision,
            submission.Identity, snapshot.CharacterProjectionDigest)
            { CurrentContextDigest = snapshot.CurrentContextDigest });
        Require(projection.Outcome == CharacterAfterRunSettlementProposalProjectionOutcome.Available
            && projection.Projection is not null
            && CombinedInputCreatesSettleableQuote(snapshot, projection.Projection),
            "Guided proposal failed the production Core quote preflight.");
        Require(result.Proposal!.RewardContext.RewardReceiptDigest == reward.ReceiptDigest,
            "Guided reward digest was synthesized or lost.");
        var reopened = new Sr5AfterRunGuidedDraft(snapshot);
        Require(reopened.Select(reward.RewardId) && reopened.Identity == draft.Identity
            && reopened.GmReviewId == draft.GmReviewId && reopened.OwnerReviewId == draft.OwnerReviewId,
            "Reopening allocated replacement proposal/review identities.");
    }

    private static void GuidedIntakeRejectsUnboundAndTamperedFacts()
    {
        var exact = ManualSnapshot(41);
        var facts = exact.GuidedFacts!;
        var reward = facts.Rewards.Single();
        Sr5AfterRunWorkspaceSnapshot[] invalid =
        [
            exact with { GuidedFacts = null },
            exact with { GuidedFacts = facts with { Owner = default } },
            exact with { GuidedFacts = facts with { LocalCharacterId = Guid.NewGuid() } },
            exact with { CurrentContextDigest = "" },
            exact with { CurrentContextDigest = "sha256:invalid" },
            exact with { WorkspaceId = new("imported-alias") },
            exact with { SavedRevision = 40 },
            exact with { ContentRevision = 40, SavedRevision = 40 },
            exact with { GuidedFacts = facts with { Rewards = [reward, reward] } },
            exact with { GuidedFacts = facts with { Rewards = [reward with { KarmaAfter = reward.KarmaAfter + 1 }] } },
            exact with { GuidedFacts = facts with { Settlements = null! } }
        ];
        foreach (var snapshot in invalid)
        {
            var backend = new ManualProposalBackend();
            var source = new Sr5AfterRunManualProposalSource(new ManualSnapshotSource(snapshot), backend);
            Require(!source.TryReadIntake(snapshot.WorkspaceId, out _, out _),
                "Invalid owner/runner/reward facts entered guided intake.");
            bool rejected = false;
            try { _ = new Sr5AfterRunGuidedDraft(snapshot); }
            catch (ArgumentException) { rejected = true; }
            Require(rejected && backend.Writes == 0, "Invalid guided facts were repaired or persisted.");
        }
    }

    private static void GuidedPublicationRejectsChangedRewardOwnerAndContext()
    {
        var snapshot = ManualSnapshot(41);
        var exact = GuidedSubmission(snapshot);
        Sr5AfterRunManualProposalSubmission[] invalid =
        [
            exact with { RecordedRewardId = Guid.NewGuid() },
            exact with { RecordedRewardId = null },
            exact with { Identity = exact.Identity with { ProposalId = Guid.NewGuid() } },
            exact with { KarmaAward = exact.KarmaAward + 1 },
            exact with { NuyenAward = exact.NuyenAward + 1 },
            exact with { RewardReceiptDigest = new string('0', 64) },
            exact with { ExpectedOwner = null },
            exact with { ExpectedOwner = IntakeOwner with { TransitionRevision = 8 } },
            exact with { ExpectedCurrentContextDigest = "sha256:" + new string('0', 64) },
            exact with { ExpectedWorkspaceRevision = 42 },
            exact with { GmApproved = false },
            exact with { OwnerApproved = false }
        ];
        foreach (var submission in invalid)
        {
            var backend = new ManualProposalBackend();
            var source = new Sr5AfterRunManualProposalSource(new ManualSnapshotSource(snapshot), backend);
            Require(!source.Publish(submission).Published && backend.Writes == 0,
                "Changed saved reward/owner/context or missing approval published a guided proposal.");
        }
        var draft = new Sr5AfterRunGuidedDraft(snapshot);
        Require(draft.Select(exact.RecordedRewardId!.Value), "Saved reward selection failed.");
        Sr5AfterRunWorkspaceSnapshot[] changed =
        [
            snapshot with { GuidedFacts = snapshot.GuidedFacts! with
                { Owner = IntakeOwner with { TransitionRevision = 8 } } },
            snapshot with { CurrentContextDigest = "sha256:" + new string('0', 64) },
            ManualSnapshot(42)
        ];
        foreach (var current in changed)
        {
            var backend = new ManualProposalBackend();
            var source = new Sr5AfterRunManualProposalSource(new ManualSnapshotSource(current), backend);
            Require(!draft.IsCurrent(current) && !source.Publish(exact).Published && backend.Writes == 0,
                "A stale guided draft survived a changed authority or saved runner.");
        }
    }

    private static void GuidedUnknownOutcomeObservesOriginalWithoutWriting()
    {
        var snapshots = new ManualSnapshotSource(ManualSnapshot(41));
        var backend = new ManualProposalBackend { ThrowAfterWrite = true };
        var source = new Sr5AfterRunManualProposalSource(snapshots, backend);
        var draft = new Sr5AfterRunGuidedDraft(snapshots.Snapshot);
        var submission = GuidedSubmission(snapshots.Snapshot);
        Require(draft.Select(submission.RecordedRewardId!.Value), "Saved reward selection failed.");
        var frozen = draft.Freeze(submission);
        var unknown = source.Publish(frozen);
        Require(!unknown.Published && unknown.OutcomeUnknown && backend.Writes == 1,
            "Lost publication acknowledgement was not retained as uncertain.");
        draft.Observe(unknown);
        Require(ReferenceEquals(draft.Dispatched, frozen) && !draft.Select(Guid.NewGuid())
            && ReferenceEquals(draft.Freeze(submission with { KarmaAward = 99 }), frozen),
            "Unknown publication permitted replacement of the frozen submission.");
        string original = backend.Payload;
        var restarted = new Sr5AfterRunManualProposalSource(snapshots, backend);
        var observed = restarted.ObservePublished(frozen);
        Require(observed.Published && observed.Replayed && backend.Writes == 1
            && backend.Payload == original && observed.Proposal!.Projection.Identity == frozen.Identity,
            "Read-only observation did not find the exact original publication.");
        snapshots.Snapshot = snapshots.Snapshot with
            { CurrentContextDigest = "sha256:" + new string('0', 64) };
        var stale = restarted.ObservePublished(frozen);
        Require(!stale.Published && stale.OutcomeUnknown && backend.Writes == 1
            && backend.Payload == original, "Stale observation rewrote the uncertain publication.");
    }

    private static Sr5AfterRunManualProposalSubmission GuidedSubmission(Sr5AfterRunWorkspaceSnapshot snapshot)
    {
        var reward = snapshot.GuidedFacts!.Rewards.Single();
        var draft = new Sr5AfterRunGuidedDraft(snapshot);
        Require(draft.Select(reward.RewardId), "Saved reward selection failed.");
        return ManualSubmission() with
        {
            Identity = draft.Identity!, RecordedRewardId = reward.RewardId,
            ExpectedOwner = snapshot.GuidedFacts.Owner,
            ExpectedWorkspaceRevision = snapshot.ContentRevision,
            ExpectedCurrentContextDigest = snapshot.CurrentContextDigest,
            RewardReceiptDigest = reward.ReceiptDigest,
            KarmaAward = reward.Command.KarmaAmount, NuyenAward = reward.Command.NuyenAmount,
            GmReviewId = draft.GmReviewId, OwnerReviewId = draft.OwnerReviewId,
            ExpectedGmActorId = Sr5AfterRunGuidedDraft.ManualActor(draft.GmReviewId),
            ExpectedOwnerActorId = Sr5AfterRunGuidedDraft.ManualActor(draft.OwnerReviewId)
        };
    }

    private static Sr5AfterRunManualProposalSubmission ManualSubmission()
        => new(
            WorkspaceId,
            ExpectedWorkspaceRevision: 41,
            Identity,
            RunTitle: "Operation Glass Harbor",
            CompletedAt: new DateTimeOffset(2026, 8, 26, 20, 0, 0, TimeSpan.Zero),
            KarmaAward: 8,
            NuyenAward: 12_500m,
            RewardReceiptDigest: SavedReward(41).ReceiptDigest,
            TargetOwnedByCharacter: true,
            RunCompleted: true,
            CurrentHeat: 1,
            HeatDelta: 2,
            StreetCredDelta: 2,
            NotorietyDelta: 1,
            PublicAwarenessDelta: 1,
            Settings: Input().Settings,
            ContactProposals: Input().ContactProposals,
            ExpectedGmActorId: "gm-17",
            GmReviewId: Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc"),
            GmReviewReason: "Run settlement approved",
            GmApproved: true,
            ExpectedOwnerActorId: "owner-23",
            OwnerReviewId: Guid.Parse("dddddddd-dddd-dddd-dddd-dddddddddddd"),
            OwnerReviewReason: "Complete proposal accepted",
            OwnerApproved: true);

    private static readonly OwnerContextStamp IntakeOwner = new(
        OwnerScope.LocalSingleUser, "settlement-test-authority", 7);

    private static CharacterAfterRunRewardReceipt SavedReward(long committedRevision)
    {
        var document = new WorkspaceDocument(
            "<character><created>True</created><karma>22</karma><nuyen>1000</nuyen>"
            + "<contacts/><expenses/><notes>Synthetic saved runner</notes></character>", "sr5");
        var saved = new WorkspaceStoredDocument(WorkspaceId, document,
            committedRevision - 1, committedRevision - 1, DateTimeOffset.UnixEpoch);
        Require(CharacterAfterRunRewardProjector.TryRead(saved, out var before, out string error), error);
        var command = new CharacterAfterRunRewardCommand(
            WorkspaceId, Guid.Parse("eeeeeeee-eeee-eeee-eeee-eeeeeeeeeeee"), Identity.RunId,
            saved.ContentRevision, before.SourceDigest, before.AuxiliaryStateDigest,
            8, 12_500, new DateTime(2026, 8, 26, 20, 0, 0, DateTimeKind.Unspecified),
            "Operation Glass Harbor");
        Require(CharacterAfterRunRewardProjector.TryPreview(saved, command, out var preview, out error), error);
        command = command with { ExplicitlyConfirmed = true, ExpectedPreviewDigest = preview.PreviewDigest };
        Require(CharacterAfterRunRewardProjector.TryBuild(saved, command, out _, out var receipt, out error), error);
        Require(CharacterAfterRunRewardReceiptLedgerIntegrity.IsCoherent(WorkspaceId, receipt),
            "Synthetic saved reward must pass the production receipt integrity rules.");
        return receipt;
    }

    private static Sr5AfterRunWorkspaceSnapshot ManualSnapshot(long revision)
    {
        CharacterAfterRunRewardReceipt receipt = SavedReward(revision);
        return new(
            WorkspaceId, revision, revision, CharacterAfterRunSettlementRules.RulesetId,
            Created: true, CurrentStreetCred: 10, CurrentNotoriety: 4,
            CurrentPublicAwareness: 6, CurrentKarma: receipt.KarmaAfter,
            receipt.CharacterPayloadDigestAfter)
        {
            // Synthetic host context, not an issued store lease or account token.
            CurrentContextDigest = "sha256:" + CharacterAfterRunRewardProjector.PayloadDigest(
                $"settlement-fixture/{IntakeOwner}/{revision}/{receipt.ReceiptDigest}"),
            GuidedFacts = new(IntakeOwner, Identity.CharacterId, [receipt], [])
                { RunnerName = "Synthetic runner" }
        };
    }

    private static bool CombinedInputCreatesSettleableQuote(
        Sr5AfterRunWorkspaceSnapshot snapshot,
        CharacterAfterRunSettlementProposalProjection projection)
    {
        var input = new CharacterAfterRunSettlementInput(
            projection.Identity,
            snapshot.Created,
            snapshot.RulesetId,
            projection.TargetOwnedByCharacter,
            projection.ProjectionIsExact,
            projection.RunCompleted,
            ProposalAlreadySettled: false,
            projection.ExpectedGmActorId,
            projection.ExpectedOwnerActorId,
            projection.CurrentHeat,
            snapshot.CurrentStreetCred,
            snapshot.CurrentNotoriety,
            snapshot.CurrentPublicAwareness,
            snapshot.CurrentKarma,
            projection.HeatDelta,
            projection.StreetCredDelta,
            projection.NotorietyDelta,
            projection.PublicAwarenessDelta,
            projection.Settings,
            projection.ContactProposals,
            projection.GmReview,
            projection.OwnerReview,
            projection.RawSourceState,
            projection.RawCustomDataState,
            projection.RawGmPolicyState,
            projection.RawRuntimeState);
        return CharacterAfterRunSettlementRules.TryCreateQuote(
                input,
                out CharacterAfterRunSettlementQuote quote)
            && quote.CanSettle;
    }

#endif
    private static Sr5AfterRunSettlementEditorState Editor(
        CharacterAfterRunSettlementInput input)
    {
        Require(CharacterAfterRunSettlementRules.TryCreateQuote(
            input,
            out CharacterAfterRunSettlementQuote quote),
            "Could not create Core quote.");
        Require(CharacterAfterRunSettlementServiceIntegrity.TryComputeBindingDigest(
            WorkspaceId,
            41,
            quote,
            out string bindingDigest),
            "Could not bind Core quote.");
        var binding = new CharacterAfterRunSettlementQuoteBinding(
            CharacterAfterRunSettlementServiceSchemas.QuoteV1,
            WorkspaceId,
            41,
            quote.Identity,
            quote,
            bindingDigest);
        Sr5AfterRunRewardContext reward = Sr5AfterRunRewardContext.Create(
            Identity,
            "Operation Glass Harbor",
            new DateTimeOffset(2026, 8, 26, 20, 0, 0, TimeSpan.Zero),
            karmaAward: 8,
            nuyenAward: 12_500m,
            rewardReceiptDigest: new string('a', 64));
        var editor = new Sr5AfterRunSettlementEditorState(
            WorkspaceId,
            41,
            Sr5AfterRunCatalogStatus.Available,
            [new Sr5AfterRunSettlementCandidate(reward, binding)],
            OmittedProposalCount: 0,
            Blockers: []);
        Require(editor.IsExact(), "Editor fixture is not exact.");
        return editor;
    }

    private static Sr5AfterRunSettlementDraft Draft(
        Sr5AfterRunSettlementEditorState editor)
    {
        Require(Sr5AfterRunSettlementDraft.TryCreate(
            editor,
            editor.Candidates.Single(),
            OwnerId,
            TransactionId,
            AllReviewed(),
            out Sr5AfterRunSettlementDraft draft,
            out string blocker), blocker);
        return draft;
    }

    private static Sr5AfterRunReviewAcknowledgements AllReviewed()
        => new(true, true, true, true, true, true);

    private static CharacterAfterRunSettlementInput Input()
        => new(
            Identity,
            Created: true,
            RulesetId: CharacterAfterRunSettlementRules.RulesetId,
            TargetOwnedByCharacter: true,
            ProjectionIsExact: true,
            RunCompleted: true,
            ProposalAlreadySettled: false,
            ExpectedGmActorId: "gm-17",
            ExpectedOwnerActorId: "owner-23",
            CurrentHeat: 1,
            CurrentStreetCred: 10,
            CurrentNotoriety: 4,
            CurrentPublicAwareness: 6,
            CurrentKarma: 30,
            HeatDelta: 2,
            StreetCredDelta: 2,
            NotorietyDelta: 1,
            PublicAwarenessDelta: 1,
            new CharacterAfterRunSettlementSettings(
                MaximumHeat: 20,
                MaximumReputation: 100,
                MaximumConnection: 12,
                MaximumLoyalty: 6,
                KarmaPerContactPoint: 1,
                AllowRunRewardContacts: true,
                AllowKarmaPurchasedContacts: true,
                UseCalculatedPublicAwareness: false),
            ContactProposals:
            [
                new(
                    Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"),
                    "Fixer Jane",
                    "Fixer",
                    "Seattle",
                    4,
                    3,
                    CharacterAfterRunContactProposalKind.RunReward),
                new(
                    Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb"),
                    "Doc Red",
                    "Street Doc",
                    "Tacoma",
                    6,
                    5,
                    CharacterAfterRunContactProposalKind.KarmaPurchase)
            ],
            GmReview: new CharacterAfterRunReview(
                Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc"),
                CharacterAfterRunReviewRole.GameMaster,
                "gm-17",
                CharacterAfterRunReviewDecision.Approved,
                "Run settlement approved"),
            OwnerReview: new CharacterAfterRunReview(
                Guid.Parse("dddddddd-dddd-dddd-dddd-dddddddddddd"),
                CharacterAfterRunReviewRole.CharacterOwner,
                "owner-23",
                CharacterAfterRunReviewDecision.Approved,
                "Complete proposal accepted"),
            RawSourceState: "source:v1",
            RawCustomDataState: "custom:v1",
            RawGmPolicyState: "gm-policy:v1",
            RawRuntimeState: "runtime:v1");

    private static CharacterAfterRunSettlementReceipt Receipt(
        Sr5AfterRunSettlementDraft draft)
    {
        CharacterAfterRunSettlementPlan plan = draft.Plan;
        var observation = new CharacterAfterRunSettlementObservation(
            MatchingTransactionCount: 1,
            plan.TargetHeat,
            plan.TargetStreetCred,
            plan.TargetNotoriety,
            plan.TargetPublicAwareness,
            plan.TargetKarma,
            plan.ContactsToAdd,
            new CharacterAfterRunExpenseObservation(
                plan.ContactKarmaCost == 0 ? 0 : 1,
                plan.ExpenseId,
                plan.ExpenseAmount,
                plan.ExpenseReason,
                plan.ContactKarmaCost == 0 ? string.Empty : "Karma",
                Refund: false),
            plan.ExpectedSourceDigest,
            plan.ExpectedCustomDataDigest,
            plan.ExpectedGmPolicyDigest,
            plan.ExpectedRuntimeDigest);
        Require(CharacterAfterRunSettlementRules.TryCreateReceipt(
            plan.TransactionId,
            draft.Quote,
            plan,
            observation,
            out CharacterAfterRunSettlementReceipt receipt),
            "Could not create exact receipt.");
        return receipt;
    }

    private static CharacterAfterRunSettlementResult SuccessResult(
        Sr5AfterRunSettlementDraft draft,
        CharacterAfterRunSettlementReceipt receipt,
        CharacterAfterRunSettlementCommand command,
        bool replayed,
        long? observedRevision = null)
    {
        Require(CharacterAfterRunSettlementServiceIntegrity.TryComputeCommandDigest(
            command,
            out string commandDigest), "Could not compute command digest.");
        var unsigned = new CharacterAfterRunSettlementResult(
            CharacterAfterRunSettlementServiceSchemas.ResultV1,
            replayed
                ? CharacterAfterRunSettlementServiceOutcome.Replayed
                : CharacterAfterRunSettlementServiceOutcome.Applied,
            draft.WorkspaceId,
            draft.ExpectedWorkspaceRevision,
            observedRevision ?? draft.ExpectedWorkspaceRevision + 1,
            draft.Quote.Identity,
            draft.Plan.TransactionId,
            commandDigest,
            draft.Quote,
            receipt,
            [],
            string.Empty);
        Require(CharacterAfterRunSettlementServiceIntegrity.TryComputeResultDigest(
            unsigned,
            out string resultDigest), "Could not compute result digest.");
        return unsigned with { ResultDigest = resultDigest };
    }

    private static Sr5CareerRunnerBinding Binding(long revision)
        => new(
            Created: true,
            GameEdition: "SR5",
            WorkspaceId,
            ContentRevision: revision,
            SavedRevision: revision,
            IsDirty: false,
            Error: null);

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    private static void ReviewedCheckpointCanBeDiscardedAfterCatalogAndRevisionChange()
    {
        var editor = Editor(Input());
        var draft = Draft(editor);
        var owner = new TestOwner(OwnerId);
        var backend = new MemoryBackend();
        var ownerBackend = new MemoryBackend();
        var originalAuthority = new Sr5AfterRunSettlementLiveCheckpointAuthority(owner, editor, () => Binding(41));
        var originalStore = new Sr5AfterRunSettlementCheckpointStore(backend, originalAuthority,
            new Sr5CareerMutationOwnerStore(ownerBackend));
        Require(originalStore.TryCreate(Sr5AfterRunSettlementCheckpoint.FromDraft(draft),
            out var reviewed, out var blocker), blocker);
        string retained = backend.Payload;
        var missingCatalog = Sr5AfterRunSettlementEditorState.Unavailable(WorkspaceId, 42, "Catalog changed.");
        var authority = new Sr5AfterRunSettlementLiveCheckpointAuthority(owner, missingCatalog, () => Binding(42));
        var store = new Sr5AfterRunSettlementCheckpointStore(backend, authority,
            new Sr5CareerMutationOwnerStore(ownerBackend));
        Require(!authority.OwnsReviewed(reviewed) && !authority.OwnsCurrentRunner(reviewed),
            "An old review became current apply authority.");
        Require(!store.TryReadOwnedRecovery(out _, out _), "A stale review became resumable.");
        Require(!store.TryBeginApply(Sr5AfterRunSettlementCheckpointCas.From(reviewed), out _, out _),
            "A changed catalog admitted the old command for application.");
        Require(backend.Payload == retained && ownerBackend.Payload.Length == 0,
            "Rejected stale apply changed the journal or reserved ownership.");
        Require(store.TryReadOwnedDiscardableReview(out var discardable, out blocker), blocker);
        Require(discardable.Draft.SemanticallyEquals(reviewed.Draft) && backend.Payload == retained,
            "Discard projection changed the durable review.");
        Require(store.TryDeleteReviewed(Sr5AfterRunSettlementCheckpointCas.From(reviewed), out blocker),
            "An unapplied owned review became impossible to discard after a later saved revision: " + blocker);
        Require(backend.Payload.Length == 0 && ownerBackend.Payload.Length == 0,
            "Discard did not remove only the local review.");
    }

    private static void DiscardReviewRetainsOwnerPhaseAndCasBoundaries()
    {
        var editor = Editor(Input());
        var owner = new TestOwner(OwnerId);
        var backend = new MemoryBackend();
        var ownerBackend = new MemoryBackend();
        Sr5CareerRunnerBinding current = Binding(41);
        var authority = new Sr5AfterRunSettlementLiveCheckpointAuthority(owner, editor, () => current);
        var store = new Sr5AfterRunSettlementCheckpointStore(backend, authority,
            new Sr5CareerMutationOwnerStore(ownerBackend));
        Require(store.TryCreate(Sr5AfterRunSettlementCheckpoint.FromDraft(Draft(editor)),
            out var reviewed, out var blocker), blocker);
        var expected = Sr5AfterRunSettlementCheckpointCas.From(reviewed);
        string retained = backend.Payload;
        foreach (var invalid in new[]
        {
            Binding(40),
            Binding(42) with { IsDirty = true },
            Binding(42) with { SavedRevision = 41 },
            Binding(42) with { Error = "Reload failed" },
            Binding(42) with { WorkspaceId = new CharacterWorkspaceId("another-runner") },
            Binding(42) with { Created = false },
            Binding(42) with { GameEdition = "SR6" }
        })
        {
            current = invalid;
            Require(!store.TryReadOwnedDiscardableReview(out _, out _)
                && !store.TryDeleteReviewed(expected, out _),
                "An invalid runner admitted review discard.");
            Require(backend.Payload == retained, "Rejected discard changed the review.");
        }
        current = Binding(42);
        foreach (Guid foreign in new[] { Guid.Empty, Guid.NewGuid() })
        {
            var foreignStore = new Sr5AfterRunSettlementCheckpointStore(backend,
                new Sr5AfterRunSettlementLiveCheckpointAuthority(new TestOwner(foreign), editor, () => current),
                new Sr5CareerMutationOwnerStore(ownerBackend));
            Require(!foreignStore.TryReadOwnedDiscardableReview(out _, out _)
                && !foreignStore.TryDeleteReviewed(expected, out _),
                "A foreign owner could discard another owner's review.");
        }
        foreach (string active in new[]
        {
            "{}",
            JsonSerializer.Serialize(new Sr5CareerMutationOwner(1, "after-run-reward", WorkspaceId.Value,
                OwnerId, Guid.NewGuid(), 2, 42, new string('a', 64)))
        })
        {
            ownerBackend.Payload = active;
            Require(store.TryReadOwnedDiscardableReview(out _, out blocker), blocker);
            Require(ownerBackend.Payload == active, "Discard observation released another lane's owner.");
            Require(!store.TryDeleteReviewed(expected, out _), "Active or corrupt ownership admitted discard.");
            Require(backend.Payload == retained && ownerBackend.Payload == active,
                "Blocked discard changed either journal.");
        }
        ownerBackend.Payload = string.Empty;
        Require(!store.TryDeleteReviewed(expected with { Version = expected.Version + 1 }, out _),
            "A stale confirmation bypassed checkpoint CAS.");
        current = Binding(41);
        Require(store.TryBeginApply(expected, out var applying, out blocker), blocker);
        string applyingPayload = backend.Payload;
        string applyingOwner = ownerBackend.Payload;
        Require(!authority.OwnsDiscardableReview(applying)
            && !store.TryReadOwnedDiscardableReview(out _, out _)
            && !store.TryDeleteReviewed(expected, out _),
            "A review that began applying while confirmation was open could be discarded.");
        Require(backend.Payload == applyingPayload && ownerBackend.Payload == applyingOwner,
            "The stale confirmation erased an Applying checkpoint or owner.");
    }

    private static async Task AppliedAcknowledgementCannotOrphanUnreleasedOwnershipAsync()
    {
        var editor = Editor(Input());
        var draft = Draft(editor);
        var receipt = Receipt(draft);
        var presenter = new FakePresenter(Binding(41));
        presenter.SettleHandler = command =>
        {
            presenter.Binding = Binding(42);
            return SuccessResult(draft, receipt, command, replayed: false);
        };
        var owner = new TestOwner(OwnerId);
        var backend = new MemoryBackend();
        var ownerBackend = new MemoryBackend();
        var authority = new Sr5AfterRunSettlementLiveCheckpointAuthority(owner, editor, () => presenter.Binding);
        var sharedOwners = new Sr5CareerMutationOwnerStore(ownerBackend);
        var store = new Sr5AfterRunSettlementCheckpointStore(backend, authority, sharedOwners);
        Require(store.TryCreate(Sr5AfterRunSettlementCheckpoint.FromDraft(draft), out var reviewed, out var blocker), blocker);
        Require(store.TryBeginApply(Sr5AfterRunSettlementCheckpointCas.From(reviewed), out var applying, out blocker), blocker);
        var result = await new Sr5AfterRunSettlementCoordinator(presenter, owner).ApplyAsync(draft, applying, store);
        ownerBackend.FailRemove = true;
        Require(!store.TryRecordAuthoritativeResolution(Sr5AfterRunSettlementCheckpointCas.From(applying),
            result.Resolution, out _, out blocker), "Unacknowledged owner release was reported successful.");
        var applied = JsonSerializer.Deserialize<Sr5AfterRunSettlementCheckpoint>(backend.Payload)!;
        Require(applied.Phase == Sr5CareerCheckpointPhase.Applied && applied.IsStructurallyValid(),
            "Fixture did not retain the applied receipt after release failure.");
        string retained = backend.Payload;
        string shared = ownerBackend.Payload;
        Require(store.TryReadOwnedRecordedReceipt(out _, out blocker), blocker);
        Require(ownerBackend.Payload == shared && backend.Payload == retained,
            "Historical receipt observation silently released shared ownership.");
        Require(!store.TryDeleteApplied(Sr5AfterRunSettlementCheckpointCas.From(applied), out blocker),
            "Acknowledging the receipt deleted the only recovery checkpoint while its shared owner remained.");
        Require(backend.Payload == retained && ownerBackend.Payload == shared,
            "Failed acknowledgment altered recovery authority.");
        ownerBackend.FailRemove = false;
        Require(store.TryReadOwnedRecovery(out applied, out blocker), blocker);
        Require(ownerBackend.Payload.Length == 0, "Exact resolved owner did not reconcile.");
        foreach (string foreign in new[]
        {
            "{}",
            JsonSerializer.Serialize(new Sr5CareerMutationOwner(1, "active-skill-advance",
                WorkspaceId.Value, OwnerId, Guid.NewGuid(), 2, 42, new string('a', 64)))
        })
        {
            ownerBackend.Payload = foreign;
            Require(!store.TryDeleteApplied(Sr5AfterRunSettlementCheckpointCas.From(applied), out _),
                "Corrupt or foreign ownership admitted receipt acknowledgment.");
            Require(backend.Payload == retained && ownerBackend.Payload == foreign,
                "Acknowledgment altered another lane's authority.");
        }
        ownerBackend.Payload = string.Empty;
        bool gateWasHeld = false;
        backend.BeforeRemove = () => gateWasHeld = !sharedOwners.TryRunWhenUnowned(
            () => (true, string.Empty), out _);
        Require(store.TryDeleteApplied(Sr5AfterRunSettlementCheckpointCas.From(applied), out blocker), blocker);
        Require(backend.Payload.Length == 0, "Acknowledged checkpoint was not retired.");
        Require(gateWasHeld, "Another Career transition could race the checkpoint removal.");
    }

    private sealed class TestOwner(Guid ownerId) : ISr5CareerCheckpointOwnerAuthority
    {
        public Guid CurrentOwnerId { get; set; } = ownerId;
    }

    private sealed class MemoryBackend : ISr5CareerCheckpointBackend
    {
        public string Payload { get; set; } = string.Empty;
        public bool FailRemove { get; set; }
        public Action? BeforeRemove { get; set; }
        public Action? BeforeRead { get; set; }
        public Action? BeforeWrite { get; set; }
        public string Read() { BeforeRead?.Invoke(); return Payload; }
        public void Write(string payload) { BeforeWrite?.Invoke(); Payload = payload; }
        public void Remove()
        {
            if (FailRemove) throw new IOException("Injected owner release failure.");
            BeforeRemove?.Invoke();
            Payload = string.Empty;
        }
    }

#if !DURABILITY_MODEL
    private sealed class ManualProposalBackend : ISr5AfterRunManualProposalBackend
    {
        public string Payload { get; set; } = string.Empty;
        public int Writes { get; private set; }
        public bool ThrowAfterWrite { get; init; }
        public string Read() => Payload;
        public void Write(string payload)
        {
            Writes++;
            Payload = payload;
            if (ThrowAfterWrite) throw new IOException("Injected lost publication acknowledgement.");
        }
    }

    private sealed class ManualSnapshotSource(Sr5AfterRunWorkspaceSnapshot snapshot) :
        IAndroidAfterRunWorkspaceSnapshotSource
    {
        public Sr5AfterRunWorkspaceSnapshot Snapshot { get; set; } = snapshot;

        public bool TryRead(
            CharacterWorkspaceId workspaceId,
            out Sr5AfterRunWorkspaceSnapshot snapshotValue,
            out string blocker)
        {
            snapshotValue = Snapshot;
            blocker = string.Empty;
            return workspaceId == Snapshot.WorkspaceId;
        }
    }

#endif
    private sealed class FakePresenter(Sr5CareerRunnerBinding binding) :
        ISr5AfterRunSettlementPresenter
    {
        public Sr5CareerRunnerBinding Binding { get; set; } = binding;
        public Func<CharacterAfterRunSettlementCommand,
            CharacterAfterRunSettlementResult?>? SettleHandler { get; set; }

        public Func<CharacterAfterRunSettlementCommand,
            CharacterAfterRunSettlementResult?>? LookupHandler { get; set; }

        public Task<CharacterAfterRunSettlementResult?> LookupAsync(
            CharacterAfterRunSettlementCommand command,
            CancellationToken cancellationToken)
            => Task.FromResult(LookupHandler?.Invoke(command));

        public Func<CharacterAfterRunSettlementCommand, Task<CharacterAfterRunSettlementResult?>>? SettleAsyncHandler { get; init; }

        public Task<Sr5AfterRunSettlementEditorState> LoadAsync(
            CancellationToken cancellationToken)
            => Task.FromResult(Editor(Input()));

        public Task<CharacterAfterRunSettlementResult?> SettleAsync(
            CharacterAfterRunSettlementCommand command,
            CancellationToken cancellationToken)
            => SettleAsyncHandler?.Invoke(command) ?? Task.FromResult(SettleHandler?.Invoke(command));
    }
}
