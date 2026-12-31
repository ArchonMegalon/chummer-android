using System.Text.Json;
using Chummer.Android.Native;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;
using Chummer.Presentation.Overview;

internal static class Program
{
    private static readonly CharacterWorkspaceId WorkspaceId = new("sr5-attribute-runner");
    private static readonly Guid OwnerId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid ActionId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly DateTime ExpenseDate =
        new(2081, 6, 3, 19, 30, 0, DateTimeKind.Unspecified);

    private static async Task Main()
    {
        Run(nameof(ExactDraftBindsTypedIdentityQuotePlanAndDigests),
            ExactDraftBindsTypedIdentityQuotePlanAndDigests);
        Run(nameof(BlockedQuotesNeverBecomeDrafts), BlockedQuotesNeverBecomeDrafts);
        Run(nameof(CheckpointRejectsTamperingAndPriorSchemaLocks),
            CheckpointRejectsTamperingAndPriorSchemaLocks);
        Run(nameof(SerializedCheckpointRetainsNestedTypedAuthority),
            SerializedCheckpointRetainsNestedTypedAuthority);
        Run(nameof(PhysicalDriverGoldenIdempotencyMatchesManagedAuthority),
            PhysicalDriverGoldenIdempotencyMatchesManagedAuthority);
        Run(nameof(PhysicalDriverGoldenReceiptDigestMatchesCoreAuthority),
            PhysicalDriverGoldenReceiptDigestMatchesCoreAuthority);
        await RunAsync(nameof(CoordinatorVerifiesOnlyFreshExactReceiptAsync),
            CoordinatorVerifiesOnlyFreshExactReceiptAsync);
        await RunAsync(nameof(ApplyingCrashResolvesWithoutReplayAsync),
            ApplyingCrashResolvesWithoutReplayAsync);
        Run(nameof(DurableSharedCareerMutationOwnerSurvivesStoreRestart),
            DurableSharedCareerMutationOwnerSurvivesStoreRestart);
        Run(nameof(CheckpointCasRejectsForgedResolutionAndWrongOwner),
            CheckpointCasRejectsForgedResolutionAndWrongOwner);
        Run(nameof(ImmediateRecoveryKeepsExactAttributeAndBalanceContracts),
            ImmediateRecoveryKeepsExactAttributeAndBalanceContracts);
        await RunAsync(nameof(LaterSaveRecoversAttributeAndBurnedEdgeWithoutReplayAsync),
            LaterSaveRecoversAttributeAndBurnedEdgeWithoutReplayAsync);
        Run(nameof(LaterRecoveryRejectsIncompleteOrMismatchedEvidence),
            LaterRecoveryRejectsIncompleteOrMismatchedEvidence);
        await RunAsync(nameof(RecoveryRechecksOwnerAfterLookupAsync),
            RecoveryRechecksOwnerAfterLookupAsync);
        Run(nameof(LaterAcknowledgementRequiresRetentionFreshAuthorityAndCas),
            LaterAcknowledgementRequiresRetentionFreshAuthorityAndCas);
        Run(nameof(RecoveryViewKeepsOriginalActionAndLiveBalance),
            RecoveryViewKeepsOriginalActionAndLiveBalance);
        Run(nameof(RecoveryViewBlocksUncertainOrForeignState),
            RecoveryViewBlocksUncertainOrForeignState);
        Run(nameof(RecoveryViewPreservesReviewedResumeAndEmptyRead),
            RecoveryViewPreservesReviewedResumeAndEmptyRead);
        await RunAsync(nameof(RecoveryViewKeepsJournalUntilExplicitActionAsync),
            RecoveryViewKeepsJournalUntilExplicitActionAsync);
        await RunAsync(nameof(InterruptedReviewRequiresFreshAbandonmentAsync),
            InterruptedReviewRequiresFreshAbandonmentAsync);
        Console.WriteLine("SR5 Career Attribute authority tests passed: 20");
    }

    private static void Run(string name, Action test)
    {
        Console.Error.WriteLine($"START {name}");
        test();
        Console.Error.WriteLine($"PASS  {name}");
    }

    private static async Task RunAsync(string name, Func<Task> test)
    {
        Console.Error.WriteLine($"START {name}");
        await test().WaitAsync(TimeSpan.FromSeconds(10));
        Console.Error.WriteLine($"PASS  {name}");
    }

    private static void DurableSharedCareerMutationOwnerSurvivesStoreRestart()
    {
        MemoryBackend backend = new();
        Sr5CareerMutationOwnerStore firstProcess = new(backend);
        Sr5CareerMutationOwner attribute = new(
            Sr5CareerMutationOwner.CurrentSchemaVersion,
            Sr5CareerMutationDomains.AttributeAdvance,
            WorkspaceId.Value,
            OwnerId,
            ActionId,
            ApplyingCheckpointVersion: 2,
            ExpectedContentRevision: 41,
            new string('a', 64));
        Sr5CareerMutationOwner quality = attribute with
        {
            Domain = Sr5CareerMutationDomains.QualityChange,
            ActionId = Guid.Parse("33333333-3333-3333-3333-333333333333"),
            IdempotencyKey = new string('b', 64)
        };
        Require(
            firstProcess.TryBegin(
                attribute,
                () => new Sr5CareerMutationBeginResult(true, false, string.Empty),
                out string beginBlocker),
            beginBlocker);

        Sr5CareerMutationOwnerStore restartedProcess = new(backend);
        Require(
            !restartedProcess.TryBegin(
                quality,
                () => new Sr5CareerMutationBeginResult(true, false, string.Empty),
                out string blocked)
            && blocked.Contains("attribute", StringComparison.Ordinal),
            "A different Career lane must remain blocked by the durable owner after store restart.");
        Require(
            restartedProcess.TryComplete(
                attribute,
                () => (true, string.Empty),
                out string completeBlocker),
            completeBlocker);
        Require(
            restartedProcess.TryBegin(
                quality,
                () => new Sr5CareerMutationBeginResult(true, false, string.Empty),
                out string qualityBlocker),
            qualityBlocker);
        Require(
            restartedProcess.TryComplete(
                quality,
                () => (true, string.Empty),
                out string qualityCompleteBlocker),
            qualityCompleteBlocker);
    }

    private static void ExactDraftBindsTypedIdentityQuotePlanAndDigests()
    {
        CharacterCareerAttributeAdvanceQuote quote = Quote();
        CareerAttributeAdvanceEditorState editor = Editor(41, quote);
        Require(Sr5CareerAttributeDraft.TryCreate(
            editor,
            quote,
            OwnerId,
            ActionId,
            ExpenseDate,
            out Sr5CareerAttributeDraft draft,
            out string blocker), blocker);
        Require(draft.IsExact(), "The reviewed draft must remain exact.");
        Require(draft.Quote.Identity == new CharacterCareerAttributeIdentity(
            "BOD",
            CharacterCareerAttributeKind.Normal), "Typed identity must remain exact.");
        Require(draft.Plan.Identity == draft.Quote.Identity, "Plan identity must match quote identity.");
        Require(draft.ActionPlan.Kind == Sr5CareerActionKind.AttributeAdvance, "Action kind must be typed.");
        Require(draft.ActionPlan.CostQuote.KarmaCost == 15, "Core quote must own Karma cost.");
        Require(draft.ActionPlan.IdempotencyKey.Length == 64, "Action must have a canonical idempotency key.");
        Require(draft.ToRequest().ExpectedLogicalRevision == quote.LogicalRevision, "Logical revision must remain bound.");
        Require(draft.ToRequest().ExpectedSourceRevision == quote.SourceRevision, "Source revision must remain bound.");
        Require(draft.ToRequest().ExpectedRuleDigest == quote.RuleDigest, "Rule digest must remain bound.");

        CharacterCareerAttributeAdvanceQuote forgedKind = quote with
        {
            Identity = quote.Identity with { Kind = CharacterCareerAttributeKind.Edge }
        };
        Require(!Sr5CareerAttributeDraft.TryCreate(
            editor,
            forgedKind,
            OwnerId,
            ActionId,
            ExpenseDate,
            out _,
            out _), "Changing only the typed kind must fail closed.");
        Require(!Sr5CareerAttributeDraft.TryCreate(
            editor,
            quote with { RuleDigest = new string('0', 64) },
            OwnerId,
            ActionId,
            ExpenseDate,
            out _,
            out _), "Changing the rule digest must fail closed.");
    }

    private static void BlockedQuotesNeverBecomeDrafts()
    {
        (string Name, CharacterCareerAttributeAdvanceQuote Quote, CharacterCareerAttributeAdvanceBlocker Blocker)[] cases =
        [
            ("karma", Quote(availableKarma: 0), CharacterCareerAttributeAdvanceBlocker.InsufficientKarma),
            ("maximum", Quote(effectiveValue: 6, naturalMaximum: 6), CharacterCareerAttributeAdvanceBlocker.AtNaturalMaximum),
            ("special", Quote(
                abbreviation: "MAG",
                kind: CharacterCareerAttributeKind.Magic,
                magicEnabled: false), CharacterCareerAttributeAdvanceBlocker.SpecialAttributeDisabled)
        ];
        foreach ((string name, CharacterCareerAttributeAdvanceQuote quote, CharacterCareerAttributeAdvanceBlocker expected) in cases)
        {
            Require(quote.Blocker == expected && !quote.CanAdvance, $"{name} quote must have the exact blocker.");
            Require(!Sr5CareerAttributeDraft.TryCreate(
                Editor(41, quote),
                quote,
                OwnerId,
                ActionId,
                ExpenseDate,
                out _,
                out string blocker), $"{name} blocker must prevent a draft.");
            Require(!string.IsNullOrWhiteSpace(blocker), $"{name} blocker must be explainable.");
        }
    }

    private static void CheckpointRejectsTamperingAndPriorSchemaLocks()
    {
        Sr5CareerAttributeDraft draft = Draft();
        Sr5CareerAttributeCheckpoint checkpoint = Sr5CareerAttributeCheckpoint.FromDraft(draft);
        Require(checkpoint.IsStructurallyValid(), "Exact reviewed checkpoint must be valid.");
        Require(!(checkpoint with { IdempotencyKey = new string('0', 64) }).IsStructurallyValid(),
            "Forged idempotency must invalidate the checkpoint.");
        Require(!(checkpoint with
        {
            Draft = draft with { Plan = draft.Plan with { ExpenseAmount = draft.Plan.ExpenseAmount + 1 } }
        }).IsStructurallyValid(), "Tampered expense plan must invalidate the checkpoint.");

        MemoryBackend backend = new(JsonSerializer.Serialize(checkpoint with
        {
            SchemaVersion = Sr5CareerAttributeCheckpoint.CurrentSchemaVersion - 1
        }));
        Sr5CareerAttributeCheckpointStore store = new(backend);
        Require(!store.TryRead(out _, out string blocker)
            && blocker.Contains("replay-blocking", StringComparison.Ordinal),
            "Prior schema must remain an explicit replay-blocking lock.");
        Require(!store.TryCreate(checkpoint, out _, out _), "Unreadable lock must prevent overwrite/replay.");
        Require(!string.IsNullOrWhiteSpace(backend.Read()), "Unreadable lock must remain durable.");
    }

    private static void SerializedCheckpointRetainsNestedTypedAuthority()
    {
        Sr5CareerAttributeCheckpoint checkpoint =
            Sr5CareerAttributeCheckpoint.FromDraft(Draft());
        using JsonDocument document = JsonDocument.Parse(
            JsonSerializer.Serialize(checkpoint));
        JsonElement root = document.RootElement;
        Require(PropertyNames(root).SetEquals([
            "SchemaVersion", "Version", "RouteId", "Phase", "Draft", "IdempotencyKey"
        ]), "The serialized checkpoint must keep one exact nested top-level schema.");
        Require(root.GetProperty("SchemaVersion").GetInt32() == 1
            && root.GetProperty("Version").GetInt64() == 1
            && root.GetProperty("Phase").GetInt32() == 0,
            "Serialized schema/version/phase must remain numeric CAS authority.");

        JsonElement draft = root.GetProperty("Draft");
        Require(PropertyNames(draft).SetEquals([
            "OwnerId", "WorkspaceId", "ExpectedContentRevision", "Quote", "Plan", "ActionPlan"
        ]), "The serialized draft fields must remain exact.");
        Require(PropertyNames(draft.GetProperty("WorkspaceId")).SetEquals(["Value"]),
            "Workspace identity must remain a nested typed record.");
        JsonElement quote = draft.GetProperty("Quote");
        JsonElement plan = draft.GetProperty("Plan");
        JsonElement actionPlan = draft.GetProperty("ActionPlan");
        Require(quote.GetProperty("Identity").GetProperty("Abbreviation").GetString() == "BOD"
            && quote.GetProperty("Identity").GetProperty("Kind").GetInt32() == 0
            && plan.GetProperty("Identity").GetProperty("Abbreviation").GetString() == "BOD"
            && plan.GetProperty("Identity").GetProperty("Kind").GetInt32() == 0,
            "Quote and plan must serialize the same typed Attribute identity.");
        Require(actionPlan.GetProperty("Kind").GetInt32()
                == (int)Sr5CareerActionKind.AttributeAdvance
            && actionPlan.GetProperty("ActionId").GetGuid()
                == plan.GetProperty("ExpenseId").GetGuid()
            && actionPlan.GetProperty("IdempotencyKey").GetString()
                == root.GetProperty("IdempotencyKey").GetString()
            && actionPlan.GetProperty("CostQuote").GetProperty("RuleDigest").GetString()
                == quote.GetProperty("RuleDigest").GetString(),
            "Serialized action plan must retain kind, action, idempotency and digest authority.");
        Require(quote.GetProperty("ApplicationDuration").GetString() == "00:00:00",
            "Immediate persistence duration must remain exact JSON authority.");
        Require(plan.GetProperty("ExpectedLogicalRevision").GetString()
                == quote.GetProperty("LogicalRevision").GetString()
            && plan.GetProperty("ExpectedSourceRevision").GetString()
                == quote.GetProperty("SourceRevision").GetString()
            && plan.GetProperty("ExpectedRuleDigest").GetString()
                == quote.GetProperty("RuleDigest").GetString(),
            "Serialized plan must bind all three reviewed revisions.");
    }

    private static HashSet<string> PropertyNames(JsonElement element)
        => element.EnumerateObject()
            .Select(static property => property.Name)
            .ToHashSet(StringComparer.Ordinal);

    private static void PhysicalDriverGoldenIdempotencyMatchesManagedAuthority()
    {
        string actual = Sr5CareerActionPlan.ComputeAttributeIdempotencyKey(
            Guid.Parse("33333333-3333-3333-3333-333333333333"),
            "workspace-e2e",
            7,
            Guid.Parse("44444444-4444-4444-4444-444444444444"),
            "BOD",
            CharacterCareerAttributeKind.Normal,
            new string('1', 64),
            new string('2', 64),
            new string('3', 64),
            "BOD",
            0,
            1,
            2,
            3,
            6,
            1,
            35,
            15,
            false,
            0,
            2,
            20,
            0,
            new DateTime(2081, 5, 2, 9, 30, 0, DateTimeKind.Unspecified),
            -15,
            "Attribute BOD 2 -> 3",
            "ImproveAttribute",
            "AddCyberware",
            "BOD",
            0m,
            string.Empty);
        Require(actual == "c4e9021ef2f9b419a6c47d314c91c8c893c225a2fe5c71c04def1951c7073b9a",
            "The physical driver golden idempotency must match managed authority byte-for-byte.");
    }

    private static void PhysicalDriverGoldenReceiptDigestMatchesCoreAuthority()
    {
        Guid actionId = Guid.Parse("44444444-4444-4444-4444-444444444444");
        CharacterCareerAttributeAdvanceReceipt receipt = new(
            actionId,
            new CharacterCareerAttributeIdentity(
                "BOD",
                CharacterCareerAttributeKind.Normal),
            RepairsBurnedEdge: false,
            AttributeKarmaBefore: 1,
            AttributeKarmaAfter: 2,
            CharacterKarmaBefore: 35,
            CharacterKarmaAfter: 20,
            BurnedEdgePointsBefore: 0,
            BurnedEdgePointsAfter: 0,
            actionId,
            ExpenseAmount: -15,
            new string('1', 64),
            new string('2', 64),
            new string('3', 64),
            "d9d2ab3db56d20039ad24adbb63f1812f5ccf9648037fb891341718905b83b66");
        Require(CharacterCareerAttributeAdvanceRules.IsCoherent(receipt),
            "The physical driver golden receipt digest must match Core authority byte-for-byte.");
    }

    private static async Task CoordinatorVerifiesOnlyFreshExactReceiptAsync()
    {
        Sr5CareerAttributeDraft draft = Draft();
        FakePresenter presenter = FakePresenter.Before(draft);
        (Sr5CareerAttributeCheckpointStore store, Sr5CareerAttributeCheckpoint applying) =
            ApplyingStore(draft, presenter);
        TaskCompletionSource<bool> applyEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<bool> allowApply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        presenter.ApplyHandler = async _ =>
        {
            applyEntered.TrySetResult(true);
            await allowApply.Task;
            presenter.PublishApplied(draft);
            return true;
        };
        Sr5CareerAttributeCoordinator coordinator = new(
            presenter,
            new FixedOwner(OwnerId));
        Task<Sr5CareerAttributeApplyResult> pendingApply = coordinator.ApplyAsync(
            draft,
            applying,
            store);
        Task first = await Task.WhenAny(applyEntered.Task, pendingApply);
        if (first == pendingApply)
        {
            await pendingApply;
            throw new InvalidOperationException(
                "The coordinator completed before entering the presenter apply boundary.");
        }
        Sr5CareerAttributeRecoveryResolution prematureNotApplied =
            Sr5CareerAttributeCoordinator.Resolve(applying, presenter.Binding, presenter.Editor);
        Require(prematureNotApplied.Status == Sr5CareerAttributeRecoveryStatus.NotAppliedVerified,
            "The pre-mutation projection should otherwise look not-applied.");
        Require(!store.TryRecordAuthoritativeResolution(
            Sr5CareerAttributeCheckpointCas.From(applying),
            prematureNotApplied,
            out _,
            out string activeBlocker)
            && activeBlocker.Contains("still running", StringComparison.Ordinal),
            "A concurrent recovery must not clear Applying while mutation owns its lease.");
        allowApply.TrySetResult(true);
        Sr5CareerAttributeApplyResult result = await pendingApply;
        Require(result.Status == Sr5CareerAttributeApplyStatus.Applied, result.Message);
        Require(result.Receipt is not null
            && Sr5CareerAttributeCoordinator.ReceiptMatchesDraft(draft, result.Receipt),
            "Receipt must match every reviewed quote and plan value.");
        Require(presenter.ApplyCalls == 1, "Apply must execute exactly once.");

        CharacterCareerAttributeAdvanceReceipt exact = result.Receipt!;
        CharacterCareerAttributeAdvanceReceipt[] forgeries =
        [
            exact with { Identity = new CharacterCareerAttributeIdentity("AGI", CharacterCareerAttributeKind.Normal) },
            exact with { TransactionId = Guid.NewGuid(), ExpenseId = Guid.NewGuid() },
            exact with { LogicalRevision = new string('0', 64) },
            exact with { SourceRevision = new string('0', 64) },
            exact with { RuleDigest = new string('0', 64) },
            exact with { ReceiptDigest = new string('0', 64) }
        ];
        foreach (CharacterCareerAttributeAdvanceReceipt forged in forgeries)
        {
            Require(!Sr5CareerAttributeCoordinator.ReceiptMatchesDraft(draft, forged),
                "Every forged receipt identity or digest must fail closed.");
        }

        FakePresenter partial = FakePresenter.Before(draft);
        partial.BindingValue = partial.BindingValue with
        {
            ContentRevision = 42,
            SavedRevision = 42
        };
        partial.Editor = Editor(42, Successor(draft), recoverable: []);
        Sr5CareerAttributeRecoveryResolution partialResolution =
            await new Sr5CareerAttributeCoordinator(partial, new FixedOwner(OwnerId))
                .ResolveAsync(applying);
        Require(partialResolution.Status == Sr5CareerAttributeRecoveryStatus.OutcomeUnknown,
            "A changed attribute without the exact recoverable receipt must be outcome-unknown.");
    }

    private static async Task ApplyingCrashResolvesWithoutReplayAsync()
    {
        Sr5CareerAttributeDraft draft = Draft();
        FakePresenter presenter = FakePresenter.Before(draft);
        (Sr5CareerAttributeCheckpointStore store, Sr5CareerAttributeCheckpoint applying) =
            ApplyingStore(draft, presenter);
        presenter.ApplyHandler = _ =>
        {
            presenter.PublishApplied(draft);
            throw new InvalidOperationException("simulated process death after durable save");
        };
        Sr5CareerAttributeCoordinator first = new(presenter, new FixedOwner(OwnerId));
        await RequireThrowsAsync<InvalidOperationException>(
            () => first.ApplyAsync(draft, applying, store),
            "The simulated crash must escape with the Applying checkpoint intact.");
        Require(presenter.ApplyCalls == 1, "First process must call apply exactly once.");

        Sr5CareerAttributeCoordinator restarted = new(presenter, new FixedOwner(OwnerId));
        Sr5CareerAttributeRecoveryResolution recovered = await restarted.ResolveAsync(applying);
        Require(recovered.Status == Sr5CareerAttributeRecoveryStatus.AppliedVerified,
            recovered.Message);
        Require(presenter.ApplyCalls == 1, "Restart resolution must never replay the mutation.");
    }

    private static void CheckpointCasRejectsForgedResolutionAndWrongOwner()
    {
        Sr5CareerAttributeDraft draft = Draft();
        MutableOwner authority = new(OwnerId);
        Sr5CareerRunnerBinding binding = FakePresenter.Before(draft).Binding;
        Sr5CareerAttributeLiveCheckpointAuthority liveAuthority = new(
            authority,
            Editor(draft.ExpectedContentRevision, draft.Quote),
            () => binding);
        MemoryBackend backend = new();
        Sr5CareerAttributeCheckpointStore store = new(backend, liveAuthority);
        Require(store.TryCreate(
            Sr5CareerAttributeCheckpoint.FromDraft(draft),
            out Sr5CareerAttributeCheckpoint reviewed,
            out string blocker), blocker);
        Require(store.TryBeginApply(
            Sr5CareerAttributeCheckpointCas.From(reviewed),
            out Sr5CareerAttributeCheckpoint applying,
            out blocker), blocker);

        CharacterCareerAttributeAdvanceReceipt receipt = Receipt(draft);
        Sr5CareerAttributeRecoveryResolution exact = Sr5CareerAttributeRecoveryProof.Create(
            applying,
            Sr5CareerAttributeRecoveryStatus.AppliedVerified,
            receipt,
            "exact");
        Require(!store.TryRecordAuthoritativeResolution(
            Sr5CareerAttributeCheckpointCas.From(applying),
            exact with { Message = "forged" },
            out _,
            out _), "Forged signed resolution fields must fail closed.");
        Require(!store.TryRecordAuthoritativeResolution(
            Sr5CareerAttributeCheckpointCas.From(applying),
            exact,
            out _,
            out _), "AppliedVerified must fail while the live runner remains at the original revision.");
        authority.OwnerId = Guid.NewGuid();
        Require(!store.TryRecordAuthoritativeResolution(
            Sr5CareerAttributeCheckpointCas.From(applying),
            exact,
            out _,
            out _), "A foreign owner must not finalize the checkpoint.");
        authority.OwnerId = OwnerId;
        binding = binding with
        {
            ContentRevision = checked(draft.ExpectedContentRevision + 1),
            SavedRevision = checked(draft.ExpectedContentRevision + 1)
        };
        Require(store.TryRecordAuthoritativeResolution(
            Sr5CareerAttributeCheckpointCas.From(applying),
            exact,
            out Sr5CareerAttributeCheckpoint applied,
            out blocker), blocker);
        Require(applied.Phase == Sr5CareerCheckpointPhase.Applied,
            "Exact resolution must advance Applying to Applied.");

        bool retained = false;
        Require(!store.TryDeleteApplied(Sr5CareerAttributeCheckpointCas.From(applied),
                receipt, out _, () => { retained = true; return false; }) && retained
            && store.TryRead(out var pending, out _) && pending.Phase == Sr5CareerCheckpointPhase.Applied,
            "An interrupted training link must preserve the applied attribute receipt.");

        DeleteReadFailureBackend deleteFailure = new(JsonSerializer.Serialize(applied));
        Sr5CareerAttributeCheckpointStore deleteStore = new(deleteFailure, liveAuthority);
        Require(!deleteStore.TryDeleteApplied(
            Sr5CareerAttributeCheckpointCas.From(applied),
            receipt,
            out _, () => true), "A failed delete read-back must not claim acknowledgement.");
        Require(deleteStore.TryRead(
            out Sr5CareerAttributeCheckpoint restored,
            out blocker)
            && restored.Phase == Sr5CareerCheckpointPhase.Applied,
            "A failed delete read-back must restore the exact replay-blocking Applied checkpoint.");
    }

    private static void ImmediateRecoveryKeepsExactAttributeAndBalanceContracts()
    {
        Sr5CareerAttributeDraft draft = Draft();
        var applying = Sr5CareerAttributeCheckpoint.FromDraft(draft) with
        {
            Phase = Sr5CareerCheckpointPhase.Applying,
            Version = 2
        };
        FakePresenter presenter = FakePresenter.Before(draft);
        Require(Sr5CareerAttributeCoordinator.Resolve(applying, presenter.Binding, presenter.Editor).Status
                == Sr5CareerAttributeRecoveryStatus.NotAppliedVerified,
            "R must still prove non-application from the exact original quote and absent receipt.");
        Require(Sr5CareerAttributeCoordinator.Resolve(applying, presenter.Binding,
                Editor(41, Quote(availableKarma: 36))).Status
                == Sr5CareerAttributeRecoveryStatus.OutcomeUnknown,
            "A changed original balance must not prove non-application at R.");
        Require(Sr5CareerAttributeCoordinator.Resolve(applying, presenter.Binding,
                Editor(41, draft.Quote, [Receipt(draft)])).Status
                == Sr5CareerAttributeRecoveryStatus.OutcomeUnknown,
            "A receipt at R must not prove either outcome.");

        presenter.PublishApplied(draft);
        Require(Sr5CareerAttributeCoordinator.Resolve(applying, presenter.Binding, presenter.Editor).Status
                == Sr5CareerAttributeRecoveryStatus.AppliedVerified,
            "The exact receipt, attribute and original resulting balance must still verify R+1.");
        foreach (var quote in new[] { draft.Quote, Successor(draft, availableKarma: 5) })
            Require(Sr5CareerAttributeCoordinator.Resolve(applying, presenter.Binding,
                    Editor(42, quote, [Receipt(draft)])).Status
                    == Sr5CareerAttributeRecoveryStatus.OutcomeUnknown,
                "R+1 must still require the exact saved attribute and original resulting balance.");
    }

    private static async Task LaterSaveRecoversAttributeAndBurnedEdgeWithoutReplayAsync()
    {
        foreach (Sr5CareerAttributeDraft draft in RecoveryDrafts())
        {
            FakePresenter presenter = FakePresenter.Before(draft);
            MemoryBackend backend = new();
            MemoryBackend ownerBackend = new();
            var (originalStore, applying) = ApplyingStore(draft, presenter,
                backend, new Sr5CareerMutationOwnerStore(ownerBackend));
            string applyingOwnerPayload = ownerBackend.Read();
            Require(!string.IsNullOrWhiteSpace(applyingOwnerPayload), "Applying must retain a durable mutation owner.");
            presenter.PublishApplied(draft);
            presenter.BindingValue = presenter.BindingValue with { ContentRevision = 44, SavedRevision = 44 };
            presenter.Editor = Editor(44, Successor(draft, availableKarma: 5), [Receipt(draft)]);
            Sr5CareerAttributeCoordinator coordinator = new(presenter, new FixedOwner(OwnerId));
            var resolution = await coordinator.ResolveAsync(applying);
            Require(resolution.Status == Sr5CareerAttributeRecoveryStatus.AppliedVerified
                && resolution.Receipt == Receipt(draft),
                "A later unrelated save must recover the exact original receipt despite a changed current balance.");
            Require(!originalStore.TryRecordAuthoritativeResolution(
                    Sr5CareerAttributeCheckpointCas.From(applying), resolution, out _, out _),
                "The original review projection must not authorize recovery at a later revision.");

            Sr5CareerAttributeLiveCheckpointAuthority live = new(
                new FixedOwner(OwnerId), presenter.Editor, () => presenter.Binding);
            Sr5CareerAttributeCheckpointStore reopened = new(backend, live,
                new Sr5CareerMutationOwnerStore(ownerBackend));
            Require(live.OwnsCurrentRunner(applying)
                && live.OwnsResolution(applying, Sr5CareerAttributeRecoveryStatus.AppliedVerified)
                && !live.OwnsResolution(applying, Sr5CareerAttributeRecoveryStatus.NotAppliedVerified)
                && !live.OwnsReviewed(Sr5CareerAttributeCheckpoint.FromDraft(draft)),
                "Later authority must permit only positive recovery, never a new mutation or negative outcome.");
            await RequireThrowsAsync<InvalidOperationException>(
                () => coordinator.ApplyAsync(draft, applying, reopened),
                "Later recovery authority must not widen ApplyAsync's original-revision precondition.");
            Require(presenter.ApplyCalls == 0, "Recovery must never call ApplyAndSaveAsync.");
            Require(!reopened.TryBeginApply(Sr5CareerAttributeCheckpointCas.From(applying), out _, out _),
                "An Applying action must not become another attempt.");
            Require(!reopened.TryRecordAuthoritativeResolution(
                    Sr5CareerAttributeCheckpointCas.From(applying) with { Version = 1 }, resolution, out _, out _)
                && !reopened.TryRecordAuthoritativeResolution(
                    Sr5CareerAttributeCheckpointCas.From(applying), resolution with { Message = "forged" }, out _, out _),
                "Later recovery must still require the exact CAS and signed proof.");
            Require(reopened.TryRecordAuthoritativeResolution(
                    Sr5CareerAttributeCheckpointCas.From(applying), resolution, out var applied, out string blocker), blocker);
            Require(applied.Phase == Sr5CareerCheckpointPhase.Applied && applied.Version == applying.Version + 1,
                "Positive later recovery must durably advance Applying exactly once.");
            Require(!reopened.TryRecordAuthoritativeResolution(
                    Sr5CareerAttributeCheckpointCas.From(applying), resolution, out _, out _),
                "A consumed recovery proof must not advance the journal twice.");

            // Reopen an already Applied checkpoint after yet another unrelated save.
            presenter.BindingValue = presenter.BindingValue with { ContentRevision = 45, SavedRevision = 45 };
            presenter.Editor = Editor(45, Successor(draft, availableKarma: 8), [Receipt(draft)]);
            Require(!live.OwnsCurrentRunner(applied), "A retained page must lose authority when its projection becomes stale.");
            live = new(new FixedOwner(OwnerId), presenter.Editor, () => presenter.Binding);
            // Simulate process death after Applied was durable but before its
            // shared mutation owner was released.
            ownerBackend.Write(applyingOwnerPayload);
            reopened = new(backend, live, new Sr5CareerMutationOwnerStore(ownerBackend));
            var appliedResolution = await coordinator.ResolveAsync(applied);
            Require(appliedResolution.Status == Sr5CareerAttributeRecoveryStatus.AppliedVerified
                && live.MayReconcileResolved(applied),
                "An already Applied journal must also recover from a current exact historical receipt.");
            Require(reopened.TryRead(out var recoveredApplied, out string readBlocker)
                && Sr5CareerAttributeCheckpointCas.From(applied).Matches(recoveredApplied)
                && ownerBackend.Read() == string.Empty,
                "A fresh exact Applied recovery must reconcile the stranded mutation owner: " + readBlocker);
            bool retained = false;
            Require(reopened.TryDeleteApplied(Sr5CareerAttributeCheckpointCas.From(applied),
                appliedResolution.Receipt!, out blocker, () =>
                {
                    retained = appliedResolution.Receipt == Receipt(draft);
                    return retained;
                }), blocker);
            Require(retained && backend.Read() == string.Empty && presenter.ApplyCalls == 0,
                "Acknowledgement must retain the original receipt before clearing the exact checkpoint without replay.");
        }
    }

    private static void LaterRecoveryRejectsIncompleteOrMismatchedEvidence()
    {
        foreach (Sr5CareerAttributeDraft draft in RecoveryDrafts())
        {
            var applying = Sr5CareerAttributeCheckpoint.FromDraft(draft) with
            {
                Phase = Sr5CareerCheckpointPhase.Applying,
                Version = 2
            };
            var binding = FakePresenter.Before(draft).Binding with { ContentRevision = 44, SavedRevision = 44 };
            var receipt = Receipt(draft);
            var editor = Editor(44, Successor(draft, availableKarma: 5), [receipt]);

            void Reject(string name, CareerAttributeAdvanceEditorState? projection,
                Sr5CareerRunnerBinding? current = null, Sr5CareerAttributeCheckpoint? checkpoint = null)
            {
                foreach (var phase in new[] { Sr5CareerCheckpointPhase.Applying, Sr5CareerCheckpointPhase.Applied })
                {
                    var candidate = checkpoint ?? applying with { Phase = phase, Version = phase == Sr5CareerCheckpointPhase.Applying ? 2 : 3 };
                    Require(Sr5CareerAttributeCoordinator.Resolve(candidate, current ?? binding, projection).Status
                            == Sr5CareerAttributeRecoveryStatus.OutcomeUnknown,
                        $"{name} must remain unresolved for {phase}.");
                    if (projection is null) continue;
                    Sr5CareerAttributeLiveCheckpointAuthority live = new(
                        new FixedOwner(OwnerId), projection, () => current ?? binding);
                    Require(!live.OwnsCurrentRunner(candidate)
                        && !live.OwnsResolution(candidate, Sr5CareerAttributeRecoveryStatus.AppliedVerified)
                        && !live.MayReconcileResolved(candidate),
                        $"{name} must not grant live recovery, acknowledgement or owner reconciliation authority.");
                }
            }

            Reject("missing projection", null);
            Reject("missing receipt", editor with { RecoverableReceipts = [] });
            Reject("duplicate receipt", editor with { RecoverableReceipts = [receipt, receipt] });
            Reject("duplicate expense alias", editor with
            {
                RecoverableReceipts = [receipt, receipt with { TransactionId = Guid.NewGuid() }]
            });
            Reject("incomplete receipt ledger", editor with { OmittedReceiptCount = 1 });
            Reject("incomplete attribute projection", editor with { OmittedAttributeCount = 1 });
            Reject("stale projection", editor with { ContentRevision = 42 });
            Reject("foreign projection", editor with { WorkspaceId = new("another-runner") });
            Reject("missing attribute", editor with { Attributes = [] });
            Reject("duplicate attribute", editor with { Attributes = [editor.Attributes[0], editor.Attributes[0]] });
            Reject("unsaved original attribute or unrepaired Edge", editor with { Attributes = [draft.Quote] });
            Reject("dirty runner", editor, binding with { IsDirty = true });
            Reject("save error", editor, binding with { Error = "save failed" });
            Reject("unconfirmed saved revision", editor, binding with { SavedRevision = 43 });
            Reject("foreign runner", editor, binding with { WorkspaceId = new CharacterWorkspaceId("another-runner") });
            Reject("creation runner", editor, binding with { Created = false });
            Reject("wrong edition", editor, binding with { GameEdition = "SR6" });
            Reject("unconfirmed Reviewed checkpoint", editor, checkpoint: Sr5CareerAttributeCheckpoint.FromDraft(draft));
            Reject("unknown phase", editor, checkpoint: applying with { Phase = (Sr5CareerCheckpointPhase)99 });
            Reject("tampered checkpoint", editor, checkpoint: applying with { IdempotencyKey = new string('0', 64) });

            CharacterCareerAttributeAdvanceReceipt[] mismatches =
            [
                receipt with { TransactionId = Guid.NewGuid() },
                receipt with { ExpenseId = Guid.NewGuid() },
                receipt with { Identity = new("AGI", CharacterCareerAttributeKind.Normal) },
                receipt with { RepairsBurnedEdge = !receipt.RepairsBurnedEdge },
                receipt with { AttributeKarmaBefore = receipt.AttributeKarmaBefore + 1 },
                receipt with { AttributeKarmaAfter = receipt.AttributeKarmaAfter + 1 },
                receipt with { CharacterKarmaBefore = receipt.CharacterKarmaBefore + 1 },
                receipt with { CharacterKarmaAfter = receipt.CharacterKarmaAfter + 1 },
                receipt with { BurnedEdgePointsBefore = receipt.BurnedEdgePointsBefore + 1 },
                receipt with { BurnedEdgePointsAfter = receipt.BurnedEdgePointsAfter + 1 },
                receipt with { ExpenseAmount = receipt.ExpenseAmount - 1 },
                receipt with { LogicalRevision = new string('0', 64) },
                receipt with { SourceRevision = new string('0', 64) },
                receipt with { RuleDigest = new string('0', 64) },
                receipt with { ReceiptDigest = new string('0', 64) }
            ];
            foreach (var mismatch in mismatches)
                Reject("mismatched historical receipt", editor with { RecoverableReceipts = [mismatch] });
        }

        // A coherent receipt for a different reviewed balance still is not this action's receipt.
        var normal = Draft();
        var normalApplying = Sr5CareerAttributeCheckpoint.FromDraft(normal) with { Phase = Sr5CareerCheckpointPhase.Applying, Version = 2 };
        var normalBinding = FakePresenter.Before(normal).Binding with { ContentRevision = 44, SavedRevision = 44 };
        foreach (var foreign in new[] { Draft(Quote(availableKarma: 36)), Draft(Quote(abbreviation: "AGI")) })
            Require(Sr5CareerAttributeCoordinator.Resolve(normalApplying, normalBinding,
                    Editor(44, Successor(normal, availableKarma: 5), [Receipt(foreign)])).Status
                    == Sr5CareerAttributeRecoveryStatus.OutcomeUnknown,
                "A coherent receipt for another balance or attribute must not verify the original action.");
    }

    private static async Task RecoveryRechecksOwnerAfterLookupAsync()
    {
        Sr5CareerAttributeDraft draft = Draft();
        var applying = Sr5CareerAttributeCheckpoint.FromDraft(draft) with { Phase = Sr5CareerCheckpointPhase.Applying, Version = 2 };
        FakePresenter presenter = FakePresenter.Before(draft);
        presenter.BindingValue = presenter.BindingValue with { ContentRevision = 44, SavedRevision = 44 };
        presenter.Editor = Editor(44, Successor(draft, availableKarma: 5), [Receipt(draft)]);
        MutableOwner owner = new(OwnerId);
        Sr5CareerAttributeCoordinator coordinator = new(presenter, owner);
        presenter.OnLoad = () => owner.OwnerId = Guid.NewGuid();
        Require((await coordinator.ResolveAsync(applying)).Status == Sr5CareerAttributeRecoveryStatus.OutcomeUnknown,
            "An owner switch during lookup must not mint a positive recovery proof.");
        await RequireThrowsAsync<InvalidOperationException>(() => coordinator.ResolveAsync(applying),
            "A foreign owner must be refused before lookup.");
        Require(presenter.ApplyCalls == 0, "Failed recovery must never replay the action.");
    }

    private static void LaterAcknowledgementRequiresRetentionFreshAuthorityAndCas()
    {
        Sr5CareerAttributeDraft draft = Draft();
        var applied = Sr5CareerAttributeCheckpoint.FromDraft(draft) with { Phase = Sr5CareerCheckpointPhase.Applied, Version = 3 };
        var receipt = Receipt(draft);
        var expected = Sr5CareerAttributeCheckpointCas.From(applied);
        var binding = FakePresenter.Before(draft).Binding with { ContentRevision = 44, SavedRevision = 44 };
        var editor = Editor(44, Successor(draft, availableKarma: 5), [receipt]);
        MutableOwner owner = new(OwnerId);
        Sr5CareerAttributeLiveCheckpointAuthority live = new(owner, editor, () => binding);
        string payload = JsonSerializer.Serialize(applied);
        MemoryBackend backend = new(payload);
        Sr5CareerAttributeCheckpointStore store = new(backend, live);
        Require(!store.TryDeleteApplied(expected, receipt, out _)
            && !store.TryDeleteApplied(expected, receipt, out _, () => false)
            && backend.Read() == payload,
            "Absent or failed training retention must preserve the exact Applied checkpoint.");
        bool retained = false;
        bool Retain() { retained = true; return true; }
        Require(!store.TryDeleteApplied(expected with { Version = 4 }, receipt, out _, Retain)
            && !store.TryDeleteApplied(expected, receipt with { ReceiptDigest = new string('0', 64) }, out _, Retain)
            && !retained && backend.Read() == payload,
            "Wrong CAS or receipt must be refused before training retention.");
        owner.OwnerId = Guid.NewGuid();
        Require(!store.TryDeleteApplied(expected, receipt, out _, Retain) && !retained,
            "A foreign owner must not acknowledge or retain the receipt.");
        owner.OwnerId = OwnerId;
        Require(!store.TryDeleteApplied(expected, receipt, out _, () => { owner.OwnerId = Guid.NewGuid(); return true; })
            && backend.Read() == payload,
            "An owner change during retention must prevent acknowledgement.");
        owner.OwnerId = OwnerId;
        Require(!store.TryDeleteApplied(expected, receipt, out _, () =>
            {
                binding = binding with { ContentRevision = 45, SavedRevision = 45 };
                return true;
            }) && backend.Read() == payload,
            "A projection that becomes stale during retention must prevent acknowledgement.");
        binding = binding with { ContentRevision = 44, SavedRevision = 44 };
        string changed = JsonSerializer.Serialize(applied with { Version = 4 });
        Require(!store.TryDeleteApplied(expected, receipt, out _, () => { backend.Write(changed); return true; })
            && backend.Read() == changed,
            "A checkpoint changed during retention must survive the final CAS check.");
        backend.Write(payload);
        Sr5CareerAttributeLiveCheckpointAuthority unboundSession = new(owner, editor, () => binding,
            new RunnerSessionCoordinator());
        Sr5CareerAttributeCheckpointStore unboundStore = new(backend, unboundSession);
        Require(!unboundStore.TryDeleteApplied(expected, receipt, out _, Retain)
            && !retained && backend.Read() == payload,
            "A missing live session owner context must not authorize acknowledgement.");
    }

    private static Sr5CareerAttributeRecoveryView RecoveryView(
        Sr5CareerRunnerBinding binding,
        CareerAttributeAdvanceEditorState editor,
        Sr5CareerAttributeCheckpoint? checkpoint,
        bool checkpointReady = true,
        Guid? owner = null)
    {
        var authority = new Sr5CareerAttributeLiveCheckpointAuthority(
            new FixedOwner(owner ?? OwnerId), editor, () => binding);
        return Sr5CareerAttributeRecoveryView.Create(checkpointReady, authority.CurrentOwnerId,
            binding, editor, checkpoint,
            checkpoint is not null && authority.OwnsReviewed(checkpoint),
            checkpoint is not null && authority.OwnsCurrentRunner(checkpoint));
    }

    private static void RecoveryViewKeepsOriginalActionAndLiveBalance()
    {
        foreach (var draft in RecoveryDrafts())
        foreach (var phase in new[] { Sr5CareerCheckpointPhase.Applying, Sr5CareerCheckpointPhase.Applied })
        {
            var checkpoint = Sr5CareerAttributeCheckpoint.FromDraft(draft) with
                { Phase = phase, Version = phase == Sr5CareerCheckpointPhase.Applying ? 2 : 3 };
            var binding = FakePresenter.Before(draft).Binding with { ContentRevision = 44, SavedRevision = 44 };
            var next = Successor(draft, availableKarma: 5);
            var other = Quote(availableKarma: 5, abbreviation: "AGI");
            var editor = Editor(44, next, [Receipt(draft)]) with { Attributes = [other, next] };
            var view = RecoveryView(binding, editor, checkpoint);
            Require(view.CanCheck && !view.CanChoose && !view.CanResume,
                "Applying and Applied must expose only the original outcome check, never fresh choices or review.");
            Require(view.ReviewedQuote is { } reviewed && ReferenceEquals(reviewed, draft.Quote)
                && reviewed != other && reviewed != next
                && reviewed.KarmaCost == draft.Quote.AvailableKarma - draft.Plan.SavedCharacterKarma
                && reviewed.RepairsBurnedEdge == draft.Quote.RepairsBurnedEdge,
                "Recovery must retain the exact reviewed attribute, ratings, cost and burned Edge repair.");
            Require(view.AvailableKarma == 5 && view.AvailableKarma != draft.Quote.AvailableKarma
                && view.AvailableKarma != draft.Plan.SavedCharacterKarma,
                "The live balance must be separate from both historical balances; never subtract the old cost again.");

            // Returning from a child apply may leave the chooser's editor at R.
            // Its balance must disappear, while the existing R+1 recovery stays reachable.
            var atNextRevision = binding with { ContentRevision = 42, SavedRevision = 42 };
            var retained = RecoveryView(atNextRevision, Editor(41, draft.Quote), checkpoint);
            Require(retained.CanCheck && retained.ReviewedQuote == draft.Quote && retained.AvailableKarma is null,
                "A retained chooser can recover at R+1 without presenting its stale balance as current.");
        }
    }

    private static void RecoveryViewBlocksUncertainOrForeignState()
    {
        var draft = Draft();
        var presenter = FakePresenter.Before(draft);
        var applying = Sr5CareerAttributeCheckpoint.FromDraft(draft) with
            { Phase = Sr5CareerCheckpointPhase.Applying, Version = 2 };
        void Locked(Sr5CareerAttributeRecoveryView view, string scenario)
            => Require(!view.CanChoose && !view.CanResume && !view.CanCheck
                && view.ReviewedQuote is null && view.AvailableKarma is null,
                scenario + " must hide private recovery details and block every advancement route.");

        foreach (var checkpoint in new Sr5CareerAttributeCheckpoint?[]
            { null, Sr5CareerAttributeCheckpoint.FromDraft(draft), applying,
                applying with { Phase = Sr5CareerCheckpointPhase.Applied, Version = 3 } })
        {
            // Pending, failed, canceled and superseded reads all deny readiness.
            Locked(RecoveryView(presenter.Binding, presenter.Editor, checkpoint, checkpointReady: false),
                "An unconfirmed checkpoint read");
            Locked(RecoveryView(presenter.Binding, presenter.Editor, checkpoint, owner: Guid.Empty),
                "An unauthorized page");
        }
        Locked(RecoveryView(presenter.Binding, presenter.Editor, applying, owner: Guid.NewGuid()), "A foreign owner");
        foreach (var binding in new[]
        {
            presenter.Binding with { WorkspaceId = new CharacterWorkspaceId("another-runner") },
            presenter.Binding with { ContentRevision = 44, SavedRevision = 44 },
            presenter.Binding with { SavedRevision = 40 },
            presenter.Binding with { IsDirty = true },
            presenter.Binding with { Error = "read failed" },
            presenter.Binding with { Created = false },
            presenter.Binding with { GameEdition = "SR6" }
        }) Locked(RecoveryView(binding, presenter.Editor, applying), "A changed runner context");
        Locked(RecoveryView(presenter.Binding, presenter.Editor,
            applying with { Phase = (Sr5CareerCheckpointPhase)99 }), "An unsupported saved phase");
        Locked(RecoveryView(presenter.Binding, presenter.Editor,
            applying with { IdempotencyKey = new string('0', 64) }), "An invalid saved action");
    }

    private static void RecoveryViewPreservesReviewedResumeAndEmptyRead()
    {
        var draft = Draft();
        var presenter = FakePresenter.Before(draft);
        var reviewed = Sr5CareerAttributeCheckpoint.FromDraft(draft);
        var empty = RecoveryView(presenter.Binding, presenter.Editor, null);
        Require(empty.CanChoose && !empty.CanResume && !empty.CanCheck && empty.ReviewedQuote is null,
            "Only a confirmed empty checkpoint read may expose fresh choices.");
        var resume = RecoveryView(presenter.Binding, presenter.Editor, reviewed);
        Require(resume.CanResume && !resume.CanChoose && !resume.CanCheck,
            "The exact Reviewed action must remain resumable and abandonable without creating another review.");
        foreach (var editor in new[] { Editor(40, draft.Quote), Editor(41, Quote(abbreviation: "AGI")) })
        {
            var stale = RecoveryView(presenter.Binding, editor, reviewed);
            Require(!stale.CanChoose && !stale.CanResume && !stale.CanCheck && stale.ReviewedQuote is null,
                "A stale or mismatched review must remain locked instead of falling back to fresh choices.");
        }
        var staleEmpty = RecoveryView(presenter.Binding, Editor(40, draft.Quote), null);
        Require(!staleEmpty.CanChoose, "An empty read cannot authorize a stale editor.");
    }

    private static async Task RecoveryViewKeepsJournalUntilExplicitActionAsync()
    {
        foreach (bool saved in new[] { false, true })
        {
            var draft = Draft();
            var presenter = FakePresenter.Before(draft);
            var backend = new MemoryBackend();
            var (store, applying) = ApplyingStore(draft, presenter, backend);
            if (saved) presenter.PublishApplied(draft);
            var coordinator = new Sr5CareerAttributeCoordinator(presenter, new FixedOwner(OwnerId));
            var resolution = await coordinator.ResolveAsync(applying);
            Require(store.TryRecordAuthoritativeResolution(Sr5CareerAttributeCheckpointCas.From(applying),
                resolution, out var resolved, out var blocker), blocker);
            string retained = backend.Read();
            for (int refresh = 0; refresh < 3; refresh++)
            {
                Require(store.TryRead(out var checkpoint, out blocker), blocker);
                var view = RecoveryView(presenter.Binding, presenter.Editor, checkpoint);
                Require(!view.CanChoose && view.CanCheck == saved && view.CanResume == !saved,
                    "Refresh must preserve recovery or the original resume, never offer a fresh action.");
            }
            Require(backend.Read() == retained && presenter.ApplyCalls == 0,
                "Reading and displaying a resolution must neither replay nor acknowledge the saved action.");
            if (saved)
            {
                Require(!store.TryBeginApply(Sr5CareerAttributeCheckpointCas.From(resolved), out _, out _)
                    && !store.TryDeleteReviewed(Sr5CareerAttributeCheckpointCas.From(resolved), out _)
                    && backend.Read() == retained,
                    "A recovered receipt must remain pending explicit acknowledgement, without replay or abandon.");
            }
            else
            {
                Require(store.TryDeleteReviewed(Sr5CareerAttributeCheckpointCas.From(resolved), out blocker), blocker);
                Require(!store.TryRead(out _, out blocker) && string.IsNullOrWhiteSpace(blocker)
                    && RecoveryView(presenter.Binding, presenter.Editor, null).CanChoose && presenter.ApplyCalls == 0,
                    "Explicitly abandoning a verified unsaved review may restore fresh choices without applying it.");
            }
        }
    }

    private static async Task InterruptedReviewRequiresFreshAbandonmentAsync()
    {
        foreach (var draft in RecoveryDrafts())
        {
            var presenter = FakePresenter.Before(draft);
            var account = new Chummer.Application.Owners.OwnerContextStamp(
                new Chummer.Contracts.Owners.OwnerScope("account"), "session", 1);
            long selection = 1;
            bool available = true;
            var live = new Sr5CareerAttributeLiveCheckpointAuthority(
                new FixedOwner(OwnerId), presenter.Editor, () => presenter.Binding,
                account: account, acquireOwner: () => available ? new MemoryStream() : null,
                isAccountCurrent: () => true, standaloneReview: true, selectionGeneration: () => selection);
            var journal = new MemoryBackend();
            var shared = new MemoryBackend();
            var owners = new Sr5CareerMutationOwnerStore(shared);
            var store = new Sr5CareerAttributeCheckpointStore(journal, live, owners);
            var coordinator = new Sr5CareerAttributeCoordinator(presenter, live);
            var original = live.BindStandaloneReview(Sr5CareerAttributeCheckpoint.FromDraft(draft));
            Require(store.TryCreate(original, out var review, out var blocker), blocker);
            var expected = Sr5CareerAttributeCheckpointCas.From(review);
            Require(store.CaptureReviewReservation(review) is null, "A normal review needs no owner recovery.");
            var owner = new Sr5CareerMutationOwner(
                Sr5CareerMutationOwner.CurrentSchemaVersion, Sr5CareerMutationDomains.AttributeAdvance,
                draft.WorkspaceId.Value, draft.OwnerId, draft.Plan.ExpenseId,
                review.Version + 1, draft.ExpectedContentRevision, review.IdempotencyKey);
            Require(!owners.TryBegin(owner, () => throw new IOException("Stopped before Applying."), out _),
                "A failed journal transition must not allow dispatch.");

            var restarted = new Sr5CareerAttributeCheckpointStore(journal, live, new Sr5CareerMutationOwnerStore(shared));
            string retained = journal.Read(), reserved = shared.Read();
            Require(reserved.Length > 0 && restarted.TryRead(out _, out _)
                && !restarted.TryDeleteReviewed(expected, out _),
                "Reading or ordinary abandonment cannot remove a reserved review.");
            long Capture() => restarted.CaptureReviewReservation(review)
                ?? throw new InvalidOperationException("The exact reserved first review should be recognized.");
            long generation = Capture();
            var exact = await coordinator.ResolveAsync(review);
            void Reject(Sr5CareerAttributeRecoveryResolution proof)
            {
                Require(!restarted.TryAbandonReservedReview(review, generation, proof, out _)
                    && shared.Read() == reserved && journal.Read() == retained && presenter.ApplyCalls == 0,
                    "Uncertain recovery must keep both journals without dispatch.");
            }
            Reject(exact with { Message = "altered" });
            available = false;
            Reject(exact);
            available = true;
            var editor = presenter.Editor;
            var alias = Receipt(draft) with { TransactionId = Guid.NewGuid() };
            foreach (var incomplete in new[]
            {
                editor with { OmittedAttributeCount = 1 },
                editor with { OmittedReceiptCount = 1 },
                editor with { RecoverableReceipts = [alias] }
            })
            {
                presenter.Editor = incomplete;
                Reject(await coordinator.ResolveAsync(review));
            }
            presenter.Editor = editor;
            using (await owners.AcquireExecutionLeaseAsync(owner, CancellationToken.None))
            {
                Require(restarted.CaptureReviewReservation(review) is null, "Active execution must exclude recovery.");
                Reject(exact);
            }
            Reject(exact);
            generation = Capture();
            var fresh = await coordinator.ResolveAsync(review);
            available = false;
            Reject(fresh);
            available = true;
            selection++;
            Reject(fresh);

            // Reopening under a new selection must resolve the action again.
            var reopened = new Sr5CareerAttributeLiveCheckpointAuthority(
                new FixedOwner(OwnerId), editor, () => presenter.Binding,
                account: account, acquireOwner: () => new MemoryStream(), isAccountCurrent: () => true,
                standaloneReview: true, selectionGeneration: () => selection);
            restarted = new Sr5CareerAttributeCheckpointStore(journal, reopened, new Sr5CareerMutationOwnerStore(shared));
            generation = Capture();
            var verified = await new Sr5CareerAttributeCoordinator(presenter, reopened).ResolveAsync(review);
            Require(restarted.TryAbandonReservedReview(review, generation, verified, out blocker), blocker);
            Require(shared.Read().Length == 0 && journal.Read().Length == 0 && presenter.ApplyCalls == 0,
                "Explicit abandonment must clear only the matching unsaved review without an apply.");
        }
    }

    private static Sr5CareerAttributeDraft[] RecoveryDrafts()
    {
        var edge = Draft(Quote(abbreviation: "EDG", kind: CharacterCareerAttributeKind.Edge,
            burnedEdgePoints: 1, burnedEdgeRepairValue: 3));
        Require(edge.Quote.RepairsBurnedEdge && edge.Plan.SavedBurnedEdgePoints == 0,
            "The recovery fixture must exercise an actual burned Edge repair.");
        return [Draft(), edge];
    }

    private static Sr5CareerAttributeDraft Draft(CharacterCareerAttributeAdvanceQuote? quote = null)
    {
        quote ??= Quote();
        Require(Sr5CareerAttributeDraft.TryCreate(
            Editor(41, quote),
            quote,
            OwnerId,
            ActionId,
            ExpenseDate,
            out Sr5CareerAttributeDraft draft,
            out string blocker), blocker);
        return draft;
    }

    private static (
        Sr5CareerAttributeCheckpointStore Store,
        Sr5CareerAttributeCheckpoint Applying) ApplyingStore(
            Sr5CareerAttributeDraft draft,
            FakePresenter presenter,
            MemoryBackend? backend = null,
            Sr5CareerMutationOwnerStore? mutationOwners = null)
    {
        Sr5CareerAttributeLiveCheckpointAuthority liveAuthority = new(
            new FixedOwner(OwnerId),
            Editor(draft.ExpectedContentRevision, draft.Quote),
            () => presenter.Binding);
        Sr5CareerAttributeCheckpointStore store = new(backend ?? new MemoryBackend(), liveAuthority,
            mutationOwners ?? Sr5CareerMutationOwnerStore.CreateIsolated());
        Require(store.TryCreate(
            Sr5CareerAttributeCheckpoint.FromDraft(draft),
            out Sr5CareerAttributeCheckpoint reviewed,
            out string blocker), blocker);
        Require(store.TryBeginApply(
            Sr5CareerAttributeCheckpointCas.From(reviewed),
            out Sr5CareerAttributeCheckpoint applying,
            out blocker), blocker);
        return (store, applying);
    }

    private static CharacterCareerAttributeAdvanceQuote Quote(
        int availableKarma = 35,
        int effectiveValue = 2,
        int naturalMaximum = 6,
        string abbreviation = "BOD",
        CharacterCareerAttributeKind kind = CharacterCareerAttributeKind.Normal,
        bool magicEnabled = true,
        int burnedEdgePoints = 0,
        int? burnedEdgeRepairValue = null)
    {
        CharacterCareerAttributeAdvanceInput input = new(
            new CharacterCareerAttributeIdentity(abbreviation, kind),
            Created: true,
            RulesetId: CharacterCareerAttributeAdvanceRules.RulesetId,
            DisplayName: abbreviation == "BOD" ? "Body" : abbreviation,
            BasePoints: 1,
            KarmaPoints: Math.Max(0, effectiveValue - 1) + burnedEdgePoints,
            EffectiveValue: effectiveValue,
            NaturalMaximum: naturalMaximum,
            MetatypeMinimum: 1,
            AvailableKarma: availableKarma,
            MagicEnabled: magicEnabled,
            MysticAdept: false,
            MysticAdeptSecondMagicAttributeEnabled: false,
            ResonanceEnabled: true,
            BurnedEdgePoints: burnedEdgePoints,
            Settings: new CharacterCareerAttributeAdvanceSettings(
                5,
                AlternateMetatypeAttributeKarma: false),
            Modifiers: [],
            RawSourceState: $"<attribute name='{abbreviation}' effective='{effectiveValue}' />",
            RawRuleState: "<settings karmaattribute='5' />")
        {
            BurnedEdgeRepairValue = burnedEdgeRepairValue
        };
        Require(CharacterCareerAttributeAdvanceRules.TryCreateQuote(input, out var quote),
            "Test quote must be coherent.");
        return quote;
    }

    private static CareerAttributeAdvanceEditorState Editor(
        long revision,
        CharacterCareerAttributeAdvanceQuote quote,
        IReadOnlyList<CharacterCareerAttributeAdvanceReceipt>? recoverable = null)
        => new(
            WorkspaceId,
            revision,
            [quote],
            OmittedAttributeCount: 0,
            recoverable ?? [],
            OmittedReceiptCount: 0);

    private static CharacterCareerAttributeAdvanceQuote Successor(Sr5CareerAttributeDraft draft, int? availableKarma = null)
    {
        CharacterCareerAttributeAdvanceInput input = new(
            draft.Quote.Identity,
            Created: true,
            RulesetId: CharacterCareerAttributeAdvanceRules.RulesetId,
            DisplayName: draft.Quote.DisplayName,
            BasePoints: draft.Quote.BasePoints,
            KarmaPoints: draft.Plan.SavedAttributeKarmaPoints,
            EffectiveValue: draft.Quote.TargetValue,
            NaturalMaximum: draft.Quote.NaturalMaximum,
            MetatypeMinimum: draft.Quote.MetatypeMinimum,
            AvailableKarma: availableKarma ?? draft.Plan.SavedCharacterKarma,
            MagicEnabled: true,
            MysticAdept: false,
            MysticAdeptSecondMagicAttributeEnabled: false,
            ResonanceEnabled: true,
            BurnedEdgePoints: draft.Plan.SavedBurnedEdgePoints,
            Settings: new CharacterCareerAttributeAdvanceSettings(
                5,
                AlternateMetatypeAttributeKarma: false),
            Modifiers: [],
            RawSourceState: "<attribute successor='true' />",
            RawRuleState: "<settings karmaattribute='5' />");
        Require(CharacterCareerAttributeAdvanceRules.TryCreateQuote(input, out var quote),
            "Successor quote must be coherent.");
        return quote;
    }

    private static CharacterCareerAttributeAdvanceReceipt Receipt(Sr5CareerAttributeDraft draft)
    {
        Require(CharacterCareerAttributeAdvanceRules.TryCreateReceipt(
            draft.Plan.ExpenseId,
            draft.Quote,
            draft.Plan,
            draft.Plan.SavedAttributeKarmaPoints,
            draft.Plan.SavedCharacterKarma,
            draft.Plan.SavedBurnedEdgePoints,
            expenseExistsExactlyOnce: true,
            out CharacterCareerAttributeAdvanceReceipt receipt),
            "Test receipt must be coherent.");
        return receipt;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    private static async Task RequireThrowsAsync<TException>(
        Func<Task> action,
        string message) where TException : Exception
    {
        try
        {
            await action();
        }
        catch (TException)
        {
            return;
        }
        throw new InvalidOperationException(message);
    }

    private sealed record FixedOwner(Guid CurrentOwnerId) :
        ISr5CareerCheckpointOwnerAuthority;

    private sealed class MutableOwner(Guid ownerId) :
        ISr5CareerCheckpointOwnerAuthority
    {
        public Guid OwnerId { get; set; } = ownerId;
        public Guid CurrentOwnerId => OwnerId;
    }

    private sealed class MemoryBackend(string payload = "") :
        ISr5CareerCheckpointBackend
    {
        private string _payload = payload;
        public string Read() => _payload;
        public void Write(string value) => _payload = value;
        public void Remove() => _payload = string.Empty;
    }

    private sealed class DeleteReadFailureBackend(string payload) :
        ISr5CareerCheckpointBackend
    {
        private string _payload = payload;
        private bool _failNextRead;

        public string Read()
        {
            if (_failNextRead)
            {
                _failNextRead = false;
                throw new IOException("simulated delete read-back failure");
            }
            return _payload;
        }

        public void Write(string value)
        {
            _payload = value;
            _failNextRead = false;
        }

        public void Remove()
        {
            _payload = string.Empty;
            _failNextRead = true;
        }
    }

    private sealed class FakePresenter : ISr5CareerAttributePresenter
    {
        public required Sr5CareerRunnerBinding BindingValue { get; set; }
        public required CareerAttributeAdvanceEditorState Editor { get; set; }
        public Action? OnLoad { get; set; }
        public Func<CareerAttributeAdvanceRequest, Task<bool>>? ApplyHandler { get; set; }
        public int ApplyCalls { get; private set; }
        public Sr5CareerRunnerBinding Binding => BindingValue;

        public static FakePresenter Before(Sr5CareerAttributeDraft draft)
            => new()
            {
                BindingValue = new(
                    Created: true,
                    GameEdition: "SR5",
                    draft.WorkspaceId,
                    draft.ExpectedContentRevision,
                    draft.ExpectedContentRevision,
                    IsDirty: false,
                    Error: null),
                Editor = Program.Editor(draft.ExpectedContentRevision, draft.Quote)
            };

        public Task<CareerAttributeAdvanceEditorState?> LoadAttributesAsync(
            CancellationToken cancellationToken)
        {
            OnLoad?.Invoke();
            return Task.FromResult<CareerAttributeAdvanceEditorState?>(Editor);
        }

        public Task<bool> ApplyAndSaveAsync(
            CareerAttributeAdvanceRequest request,
            CancellationToken cancellationToken)
        {
            ApplyCalls++;
            return ApplyHandler?.Invoke(request) ?? Task.FromResult(false);
        }

        public void PublishApplied(Sr5CareerAttributeDraft draft)
        {
            CharacterCareerAttributeAdvanceReceipt receipt = Program.Receipt(draft);
            BindingValue = BindingValue with
            {
                ContentRevision = checked(draft.ExpectedContentRevision + 1),
                SavedRevision = checked(draft.ExpectedContentRevision + 1),
                IsDirty = false,
                Error = null
            };
            Editor = Program.Editor(
                BindingValue.ContentRevision,
                Program.Successor(draft),
                [receipt]);
        }
    }
}
