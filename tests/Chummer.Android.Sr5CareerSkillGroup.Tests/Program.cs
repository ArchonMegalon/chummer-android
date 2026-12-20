using System.Text.Json;
using Chummer.Application.Characters;
using Chummer.Android.Native;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;
using Chummer.Presentation.Overview;

internal static class Program
{
    private static readonly CharacterWorkspaceId WorkspaceId = new("sr5-skill-group-runner");
    private static readonly Guid GroupId = Guid.Parse("aaaaaaaa-1111-2222-3333-bbbbbbbbbbbb");
    private static readonly Guid OwnerId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid ActionId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly DateTime ExpenseDate =
        new(2081, 6, 3, 19, 30, 0, DateTimeKind.Unspecified);
    private static readonly Sr5CareerSkillGroupRuntimeAuthority PriorAuthority = new(
        "chummer.android.sr5-career-skill-group-runtime/v2",
        "d007b96b62244eb3a96dfbe6b9c16cbb0bbb12c7",
        "2258f103226d51ecb7f4d8f2bb71e4bbda70c5e3",
        "c6d94edc7657b0e1fac6d6f89c901eb4805909dbb5d539e14d44a9206ef9f59f",
        "91f9a02f2fbbdb5d2217ee7e37960e5b6eb904ed8ae7f6229b4f9fd1893c2548");

    private static async Task Main(string[] args)
    {
        if (args is ["--reopen", var directory])
        {
            await AmendedSettingsRouteTests.ReopenAsync(directory);
            return;
        }
        Console.WriteLine("1 exact draft");
        ExactDraftBindsTypedIdentityQuotePlanAndDigests();
        Console.WriteLine("2 blockers");
        BlockedQuotesNeverBecomeDrafts();
        Console.WriteLine("3 shared runner guard");
        SharedRunnerGuardIsDomainNeutral();
        Console.WriteLine("4 checkpoint tampering");
        CheckpointRejectsTamperingAndPriorSchemaLocks();
        Console.WriteLine("5 atomic apply verification");
        await CoordinatorVerifiesOnlyAtomicCoreResultAsync();
        Console.WriteLine("6 idempotent restart recovery");
        await ApplyingCrashResolvesByExactCommandReplayAsync();
        Console.WriteLine("7 CAS and shared mutation owner");
        CheckpointCasRejectsForgedResolutionAndWrongOwner();
        SharedMutationOwnerBlocksCrossLaneApply();
        Console.WriteLine("8 prior authority recovery boundaries");
        PriorIdentityAndBindingsRemainExact();
        await PriorReviewedOnlyAllowsDiscardAsync();
        await PriorApplyingRecoveryIsLookupOnlyAsync();
        await PriorAbsenceRequiresExactProofAsync();
        await AmendedSettingsRouteTests.RunAsync();
        Console.WriteLine("SR5 Career SkillGroup authority tests passed: 12 plus amended settings route");
    }

    private static void ExactDraftBindsTypedIdentityQuotePlanAndDigests()
    {
        CharacterCareerSkillGroupAdvanceQuote quote = Quote();
        CareerSkillGroupAdvanceEditorState editor = Editor(41, quote);
        Require(Sr5CareerSkillGroupDraft.TryCreate(
            editor,
            quote,
            OwnerId,
            ActionId,
            ExpenseDate,
            out Sr5CareerSkillGroupDraft draft,
            out string blocker), blocker);
        Require(draft.IsExact(), "The reviewed draft must remain exact.");
        Require(draft.Quote.Identity == new CharacterCareerSkillGroupIdentity(GroupId),
            "Typed InternalId must remain exact.");
        Require(draft.Plan.Identity == draft.Quote.Identity, "Plan identity must match quote identity.");
        Require(draft.ActionPlan.Kind == Sr5CareerActionKind.SkillGroupAdvance, "Action kind must be typed.");
        Require(draft.ActionPlan.CostQuote.KarmaCost == 20, "Core quote must own Karma cost.");
        Require(draft.ActionPlan.IdempotencyKey.Length == 64, "Action must have a canonical idempotency key.");
        Require(draft.RuntimeAuthority.IsCurrent(), "Content and runtime authority must match the exact product graph.");
        Require(draft.RuntimeAuthority.ContentDigest == Sr5CareerSkillGroupRuntimeAuthority.CurrentContentDigest,
            "The verified bundled-content digest must remain bound.");
        Require(draft.RuntimeAuthority.RuntimeDigest == Sr5CareerSkillGroupRuntimeAuthority.CurrentRuntimeDigest,
            "The exact Core/Presentation/content runtime digest must remain bound.");
        Require(draft.RuntimeAuthority.ContentDigest == "97eb868ebc4b33e5f351767b9409dbaeedc20d67d644fabee1459b0b0d755869"
            && draft.RuntimeAuthority.RuntimeDigest == "28bee590c4027b55786b0b560bfbd101466987078d6da6e808937acf1087b6cb",
            "New reviews must use the shipped manifest generation and recomputed runtime digest.");
        // A valid hash cannot authorize an older engine or a content checkout
        // substituted for the runtime, even when the packaged data is unchanged.
        foreach ((string core, string presentation) in new[]
        {
            ("880e5df8ace981e9a60264d835329dd32f54a158", "399cc0b4e0b70f678ebeb6a2fcc9d0e0659bf61d"),
            ("976619868661166a151cefc986951f169e139044", Sr5CareerSkillGroupRuntimeAuthority.CurrentPresentationRevision)
        })
        {
            Sr5CareerSkillGroupRuntimeAuthority stale = draft.RuntimeAuthority with
            {
                CoreRevision = core,
                PresentationRevision = presentation
            };
            stale = stale with
            {
                RuntimeDigest = Sr5CareerSkillGroupRuntimeAuthority.ComputeRuntimeDigest(
                    stale.ContractName, stale.CoreRevision,
                    stale.PresentationRevision, stale.ContentDigest)
            };
            Require(!stale.IsCurrent(), "Self-consistent stale runtime authority must be rejected.");
            Require(!(draft with { RuntimeAuthority = stale }).IsExact(),
                "A rehashed stale generation must not authorize a reviewed mutation.");
        }

        CareerSkillGroupAdvanceRequest compatibility = draft.ToRequest();
        Require(compatibility.ExpectedSkillGroup == quote
            && compatibility.ExpectedRuleDigest == quote.RuleDigest,
            "The Presentation compatibility projection must retain its actual seven-field contract.");
        CharacterCareerSkillGroupAdvanceCommand command = draft.ToCommand();
        Require(command.ContractName == CharacterCareerSkillGroupAdvanceServiceSchemas.CommandV1,
            "Mutation must use the atomic Core command contract.");
        Require(command.Identity == quote.Identity
            && command.ExpectedLogicalRevision == quote.LogicalRevision
            && command.ExpectedSourceRevision == quote.SourceRevision
            && command.ExpectedRuleDigest == quote.RuleDigest
            && command.ExpectedBindingDigest == draft.Binding.BindingDigest,
            "Identity and every quote/binding revision must remain bound into the Core command.");
        Require(CharacterCareerSkillGroupAdvanceServiceIntegrity.TryComputeCommandDigest(command, out _),
            "The exact Core command must have a canonical digest.");

        CharacterCareerSkillGroupAdvanceQuote forgedIdentity = quote with
        {
            Identity = new CharacterCareerSkillGroupIdentity(Guid.NewGuid())
        };
        Require(!Sr5CareerSkillGroupDraft.TryCreate(
            editor,
            forgedIdentity,
            OwnerId,
            ActionId,
            ExpenseDate,
            out _,
            out _), "Changing only the typed InternalId must fail closed.");
        Require(!Sr5CareerSkillGroupDraft.TryCreate(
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
        (string Name, CharacterCareerSkillGroupAdvanceQuote Quote, CharacterCareerSkillGroupAdvanceBlocker Blocker)[] cases =
        [
            ("karma", Quote(availableKarma: 0), CharacterCareerSkillGroupAdvanceBlocker.InsufficientKarma),
            ("maximum", Quote(ratingMaximum: 3), CharacterCareerSkillGroupAdvanceBlocker.AtMaximum),
            ("members", Quote(memberProjectionIsExact: false), CharacterCareerSkillGroupAdvanceBlocker.InvalidMemberProjection),
            ("broken", Quote(broken: true), CharacterCareerSkillGroupAdvanceBlocker.Broken),
            ("disabled", Quote(disabled: true), CharacterCareerSkillGroupAdvanceBlocker.Disabled)
        ];
        foreach ((string name, CharacterCareerSkillGroupAdvanceQuote quote, CharacterCareerSkillGroupAdvanceBlocker expected) in cases)
        {
            Require(quote.Blocker == expected && !quote.CanAdvance, $"{name} quote must have the exact blocker.");
            Require(!Sr5CareerSkillGroupDraft.TryCreate(
                Editor(41, quote),
                quote,
                OwnerId,
                ActionId,
                ExpenseDate,
                out _,
                out string blocker), $"{name} blocker must prevent a draft.");
            Require(!string.IsNullOrWhiteSpace(blocker), $"{name} blocker must be explainable.");
        }
        CharacterCareerSkillGroupAdvanceQuote wrongRulesetQuote = Quote(rulesetId: "sr6");
        CareerSkillGroupAdvanceEditorState wrongRuleset = Editor(41, wrongRulesetQuote);
        Require(!Sr5CareerSkillGroupDraft.TryCreate(
            wrongRuleset,
            wrongRulesetQuote,
            OwnerId,
            ActionId,
            ExpenseDate,
            out _,
            out _), "A non-SR5 editor must never become an SR5 skill-group draft.");
    }

    private static void SharedRunnerGuardIsDomainNeutral()
    {
        Sr5CareerRunnerBinding exact = new(
            Created: true,
            GameEdition: "SR5",
            WorkspaceId,
            ContentRevision: 41,
            SavedRevision: 41,
            IsDirty: false,
            Error: null);
        Sr5CareerRunnerGuard.RequireCreated(exact);
        foreach (Sr5CareerRunnerBinding invalid in new[]
        {
            exact with { Created = false },
            exact with { GameEdition = "SR6" },
            exact with { WorkspaceId = null },
            exact with { ContentRevision = 0 }
        })
        {
            RequireThrows<InvalidOperationException>(
                () => Sr5CareerRunnerGuard.RequireCreated(invalid),
                "The shared runner guard accepted a foreign creation/ruleset/identity/revision context.");
        }
    }

    private static void CheckpointRejectsTamperingAndPriorSchemaLocks()
    {
        Sr5CareerSkillGroupDraft draft = Draft();
        Sr5CareerSkillGroupCheckpoint checkpoint = Sr5CareerSkillGroupCheckpoint.FromDraft(draft);
        Require(checkpoint.IsStructurallyValid(), "Exact reviewed checkpoint must be valid.");
        Require(!(checkpoint with { IdempotencyKey = new string('0', 64) }).IsStructurallyValid(),
            "Forged idempotency must invalidate the checkpoint.");
        Require(!(checkpoint with
        {
            Draft = draft with { Plan = draft.Plan with { ExpenseAmount = draft.Plan.ExpenseAmount + 1 } }
        }).IsStructurallyValid(), "Tampered expense plan must invalidate the checkpoint.");
        Require(!(checkpoint with
        {
            Draft = draft with
            {
                RuntimeAuthority = draft.RuntimeAuthority with { ContentDigest = new string('0', 64) }
            }
        }).IsStructurallyValid(), "Tampered content authority must invalidate the checkpoint.");
        Require(!(checkpoint with
        {
            Draft = draft with
            {
                RuntimeAuthority = draft.RuntimeAuthority with { RuntimeDigest = new string('0', 64) }
            }
        }).IsStructurallyValid(), "Tampered runtime authority must invalidate the checkpoint.");

        MemoryBackend backend = new(JsonSerializer.Serialize(checkpoint with
        {
            SchemaVersion = Sr5CareerSkillGroupCheckpoint.CurrentSchemaVersion - 1
        }));
        Sr5CareerSkillGroupCheckpointStore store = new(backend);
        Require(!store.TryRead(out _, out string blocker)
            && blocker.Contains("replay-blocking", StringComparison.Ordinal),
            "Prior schema must remain an explicit replay-blocking lock.");
        Require(!store.TryCreate(checkpoint, out _, out _), "Unreadable lock must prevent overwrite/replay.");
        Require(!string.IsNullOrWhiteSpace(backend.Read()), "Unreadable lock must remain durable.");
    }

    private static async Task CoordinatorVerifiesOnlyAtomicCoreResultAsync()
    {
        Sr5CareerSkillGroupDraft draft = Draft();
        FakePresenter presenter = FakePresenter.Before(draft);
        (Sr5CareerSkillGroupCheckpointStore store, Sr5CareerSkillGroupCheckpoint applying) =
            ApplyingStore(draft, presenter);
        presenter.AdvanceHandler = command =>
        {
            presenter.PublishApplied(draft);
            return Task.FromResult<CharacterCareerSkillGroupAdvanceResult?>(
                SuccessResult(draft, command, CharacterCareerSkillGroupAdvanceServiceOutcome.Applied));
        };
        Sr5CareerSkillGroupCoordinator coordinator = new(
            presenter,
            new FixedOwner(OwnerId));
        Sr5CareerSkillGroupApplyResult result = await coordinator.ApplyAsync(
            draft,
            applying,
            store);
        Require(result.Status == Sr5CareerSkillGroupApplyStatus.Applied, result.Message);
        Require(result.Receipt is not null
            && Sr5CareerSkillGroupCoordinator.ReceiptMatchesDraft(draft, result.Receipt),
            "Receipt must match every reviewed quote and plan value.");
        Require(presenter.AdvanceCalls == 1, "The atomic Core command must execute exactly once.");

        CharacterCareerSkillGroupAdvanceReceipt exact = result.Receipt!;
        CharacterCareerSkillGroupAdvanceReceipt[] forgeries =
        [
            exact with { Identity = new CharacterCareerSkillGroupIdentity(Guid.NewGuid()) },
            exact with { TransactionId = Guid.NewGuid(), ExpenseId = Guid.NewGuid() },
            exact with { LogicalRevisionBefore = new string('0', 64) },
            exact with { SourceRevisionBefore = new string('0', 64) },
            exact with { RuleDigestBefore = new string('0', 64) },
            exact with { ReceiptDigest = new string('0', 64) }
        ];
        foreach (CharacterCareerSkillGroupAdvanceReceipt forged in forgeries)
        {
            Require(!Sr5CareerSkillGroupCoordinator.ReceiptMatchesDraft(draft, forged),
                "Every forged receipt identity or digest must fail closed.");
        }

        Sr5CareerSkillGroupCheckpoint applyingForForgery = applying with
        {
            Version = applying.Version + 2
        };
        CharacterCareerSkillGroupAdvanceResult success = SuccessResult(
            draft,
            draft.ToCommand(),
            CharacterCareerSkillGroupAdvanceServiceOutcome.Applied);
        Require(Sr5CareerSkillGroupCoordinator.ResolveServiceResult(
                applyingForForgery,
                presenter.Binding,
                success with { CommandDigest = new string('0', 64) }).Status
            == Sr5CareerSkillGroupRecoveryStatus.OutcomeUnknown,
            "A result for another command digest must fail closed.");
    }

    private static async Task ApplyingCrashResolvesByExactCommandReplayAsync()
    {
        Sr5CareerSkillGroupDraft draft = Draft();
        FakePresenter presenter = FakePresenter.Before(draft);
        (Sr5CareerSkillGroupCheckpointStore store, Sr5CareerSkillGroupCheckpoint applying) =
            ApplyingStore(draft, presenter);
        CharacterCareerSkillGroupAdvanceCommand? firstCommand = null;
        presenter.AdvanceHandler = command =>
        {
            firstCommand = command;
            presenter.PublishApplied(draft);
            throw new InvalidOperationException("simulated transport loss after durable save");
        };
        presenter.LookupHandler = command =>
        {
            Require(command == firstCommand,
                "Restart recovery must submit the byte-equivalent typed command and transaction identity.");
            return Task.FromResult<CharacterCareerSkillGroupAdvanceResult?>(
                SuccessResult(draft, command, CharacterCareerSkillGroupAdvanceServiceOutcome.Replayed));
        };
        Sr5CareerSkillGroupCoordinator first = new(presenter, new FixedOwner(OwnerId));
        Sr5CareerSkillGroupApplyResult unresolved = await first.ApplyAsync(draft, applying, store);
        Require(unresolved.Status == Sr5CareerSkillGroupApplyStatus.OutcomeUnknown,
            "Transport loss after commit must retain an unresolved Applying checkpoint.");
        Require(presenter.AdvanceCalls == 1, "First process must submit the command exactly once.");

        Sr5CareerSkillGroupCoordinator restarted = new(presenter, new FixedOwner(OwnerId));
        Sr5CareerSkillGroupRecoveryResolution recovered = await restarted.ResolveAsync(applying, store);
        Require(recovered.Status == Sr5CareerSkillGroupRecoveryStatus.AppliedVerified,
            recovered.Message);
        Require(presenter.AdvanceCalls == 1 && presenter.LookupCalls == 1,
            "Restart resolution must look up the exact transaction once without redispatching advancement.");
        Require(store.TryRecordAuthoritativeResolution(
            Sr5CareerSkillGroupCheckpointCas.From(applying),
            recovered,
            out Sr5CareerSkillGroupCheckpoint applied,
            out string blocker), blocker);
        Require(applied.Receipt == recovered.Receipt,
            "The validated Core receipt must survive in the durable Applied checkpoint.");

        // Acknowledge in Career before Downtime reopens the original training plan.
        var linkedReview = Sr5CareerSkillGroupCheckpoint.FromDraft(draft);
        Require(store.TryDeleteApplied(Sr5CareerSkillGroupCheckpointCas.From(applied),
            recovered.Receipt!, out blocker), blocker);
        Require(!store.TryRead(out _, out blocker) && string.IsNullOrEmpty(blocker), blocker);
        var owner = new MutableOwner(OwnerId);
        var training = new Sr5CareerSkillGroupCoordinator(presenter, owner);
        Require(await training.LookupTrainingReceiptAsync(linkedReview) == recovered.Receipt,
            "The reviewed training command must recover the original acknowledged receipt.");
        Require(presenter.LookupCalls == 2 && presenter.AdvanceCalls == 1,
            "Training recovery must be read-only.");
        owner.OwnerId = Guid.NewGuid();
        Require(await training.LookupTrainingReceiptAsync(linkedReview) is null && presenter.LookupCalls == 2,
            "A different account may not look up the original training command.");
        owner.OwnerId = OwnerId;
        Require(await training.LookupTrainingReceiptAsync(applying) is null && presenter.LookupCalls == 2,
            "Applying checkpoints must use the leased recovery path.");
        var saved = presenter.BindingValue;
        presenter.BindingValue = FakePresenter.Before(draft).Binding;
        Require(await training.LookupTrainingReceiptAsync(linkedReview) is null && presenter.LookupCalls == 2,
            "The unchanged runner cannot provide a saved training receipt.");
        presenter.BindingValue = saved;
        presenter.LookupHandler = command => Task.FromResult<CharacterCareerSkillGroupAdvanceResult?>(
            SuccessResult(draft, command, CharacterCareerSkillGroupAdvanceServiceOutcome.Replayed)
                with { CommandDigest = new string('0', 64) });
        Require(await training.LookupTrainingReceiptAsync(linkedReview) is null,
            "A result for a different command cannot fill the training receipt.");
        presenter.LookupHandler = command =>
        {
            owner.OwnerId = Guid.NewGuid();
            return Task.FromResult<CharacterCareerSkillGroupAdvanceResult?>(
                SuccessResult(draft, command, CharacterCareerSkillGroupAdvanceServiceOutcome.Replayed));
        };
        Require(await training.LookupTrainingReceiptAsync(linkedReview) is null,
            "Do not attach a receipt after the active owner changes.");
        Require(presenter.AdvanceCalls == 1 && presenter.LookupCalls == 4 && !store.TryRead(out _, out _),
            "No recovery attempt may buy again or recreate the acknowledged checkpoint.");
    }

    private static void CheckpointCasRejectsForgedResolutionAndWrongOwner()
    {
        Sr5CareerSkillGroupDraft draft = Draft();
        MutableOwner authority = new(OwnerId);
        Sr5CareerRunnerBinding binding = FakePresenter.Before(draft).Binding;
        Sr5CareerSkillGroupLiveCheckpointAuthority liveAuthority = new(
            authority,
            Editor(draft.ExpectedContentRevision, draft.Quote),
            () => binding);
        MemoryBackend backend = new();
        Sr5CareerSkillGroupCheckpointStore store = new(backend, liveAuthority);
        Require(store.TryCreate(
            Sr5CareerSkillGroupCheckpoint.FromDraft(draft),
            out Sr5CareerSkillGroupCheckpoint reviewed,
            out string blocker), blocker);
        Require(store.TryBeginApply(
            Sr5CareerSkillGroupCheckpointCas.From(reviewed),
            out Sr5CareerSkillGroupCheckpoint applying,
            out blocker), blocker);

        CharacterCareerSkillGroupAdvanceReceipt receipt = Receipt(draft);
        Sr5CareerSkillGroupRecoveryResolution exact = Sr5CareerSkillGroupRecoveryProof.Create(
            applying,
            Sr5CareerSkillGroupRecoveryStatus.AppliedVerified,
            receipt,
            "exact");
        Require(!store.TryRecordAuthoritativeResolution(
            Sr5CareerSkillGroupCheckpointCas.From(applying),
            exact with { Message = "forged" },
            out _,
            out _), "Forged signed resolution fields must fail closed.");
        Require(!store.TryRecordAuthoritativeResolution(
            Sr5CareerSkillGroupCheckpointCas.From(applying),
            exact,
            out _,
            out _), "AppliedVerified must fail while the live runner remains at the original revision.");
        authority.OwnerId = Guid.NewGuid();
        Require(!store.TryRecordAuthoritativeResolution(
            Sr5CareerSkillGroupCheckpointCas.From(applying),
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
            Sr5CareerSkillGroupCheckpointCas.From(applying),
            exact,
            out Sr5CareerSkillGroupCheckpoint applied,
            out blocker), blocker);
        Require(applied.Phase == Sr5CareerCheckpointPhase.Applied,
            "Exact resolution must advance Applying to Applied.");

        DeleteReadFailureBackend deleteFailure = new(JsonSerializer.Serialize(applied));
        Sr5CareerSkillGroupCheckpointStore deleteStore = new(deleteFailure, liveAuthority);
        Require(!deleteStore.TryDeleteApplied(
            Sr5CareerSkillGroupCheckpointCas.From(applied),
            receipt,
            out _), "A failed delete read-back must not claim acknowledgement.");
        Require(deleteStore.TryRead(
            out Sr5CareerSkillGroupCheckpoint restored,
            out blocker)
            && restored.Phase == Sr5CareerCheckpointPhase.Applied,
            "A failed delete read-back must restore the exact replay-blocking Applied checkpoint.");

        Require(CharacterCareerSkillGroupAdvanceRules.TryPlanCorrection(
            receipt,
            Successor(draft),
            Expense(draft),
            Guid.Parse("33333333-3333-3333-3333-333333333333"),
            "User-requested correction",
            correctionIdAlreadyExists: false,
            originalTransactionAlreadyCorrected: false,
            receipt.ReceiptDigest,
            out CharacterCareerSkillGroupCorrectionPlan correction),
            "Core must create one exact compensating correction.");
        Require(!store.TryDeleteCorrected(
            Sr5CareerSkillGroupCheckpointCas.From(applied),
            receipt,
            correction,
            out _), "Correction acknowledgement must fail before the clean corrected revision exists.");
        binding = binding with
        {
            ContentRevision = checked(draft.ExpectedContentRevision + 2),
            SavedRevision = checked(draft.ExpectedContentRevision + 2)
        };
        Require(store.TryDeleteCorrected(
            Sr5CareerSkillGroupCheckpointCas.From(applied),
            receipt,
            correction,
            out blocker), blocker);
    }

    private static void SharedMutationOwnerBlocksCrossLaneApply()
    {
        Sr5CareerSkillGroupDraft draft = Draft();
        Sr5CareerRunnerBinding binding = FakePresenter.Before(draft).Binding;
        Sr5CareerSkillGroupLiveCheckpointAuthority authority = new(
            new FixedOwner(OwnerId),
            Editor(draft.ExpectedContentRevision, draft.Quote),
            () => binding);
        MemoryBackend mutationBackend = new();
        Sr5CareerMutationOwnerStore owners = new(mutationBackend);
        Sr5CareerSkillGroupCheckpointStore store = new(
            new MemoryBackend(),
            authority,
            owners);
        Require(store.TryCreate(
            Sr5CareerSkillGroupCheckpoint.FromDraft(draft),
            out Sr5CareerSkillGroupCheckpoint reviewed,
            out string blocker), blocker);

        Sr5CareerMutationOwner foreign = new(
            Sr5CareerMutationOwner.CurrentSchemaVersion,
            Sr5CareerMutationDomains.ActiveSkillAdvance,
            draft.WorkspaceId.Value,
            draft.OwnerId,
            Guid.Parse("44444444-4444-4444-4444-444444444444"),
            ApplyingCheckpointVersion: 2,
            draft.ExpectedContentRevision,
            new string('a', 64));
        Require(owners.TryBegin(
            foreign,
            () => new Sr5CareerMutationBeginResult(true, false, string.Empty),
            out blocker), blocker);
        Require(!store.TryBeginApply(
            Sr5CareerSkillGroupCheckpointCas.From(reviewed),
            out _,
            out blocker)
            && blocker.Contains("already owns", StringComparison.Ordinal),
            "A durable foreign lane owner must block skill-group apply.");
        Require(owners.TryComplete(foreign, () => (true, string.Empty), out blocker), blocker);
        Require(store.TryBeginApply(
            Sr5CareerSkillGroupCheckpointCas.From(reviewed),
            out Sr5CareerSkillGroupCheckpoint applying,
            out blocker), blocker);
        Require(applying.Phase == Sr5CareerCheckpointPhase.Applying,
            "Skill-group apply may begin after the foreign owner is durably released.");
    }

    private static void PriorIdentityAndBindingsRemainExact()
    {
        Sr5CareerSkillGroupCheckpoint prior = PriorCheckpoint();
        Require(PriorAuthority.RuntimeDigest == Sr5CareerSkillGroupRuntimeAuthority.ComputeRuntimeDigest(
            PriorAuthority.ContractName, PriorAuthority.CoreRevision,
            PriorAuthority.PresentationRevision, PriorAuthority.ContentDigest),
            "The historical fixture must carry the complete original runtime identity.");
        Require(prior.IsValidForRecovery() && !prior.IsStructurallyValid()
            && !prior.Draft.IsExact() && prior.Draft.IsRecoverable(),
            "The exact historical identity is recovery authority only.");
        Require(prior.IdempotencyKey == prior.Draft.ActionPlan.IdempotencyKey
            && prior.IdempotencyKey != Draft().ActionPlan.IdempotencyKey,
            "Recovery must retain the historical key, never substitute the new generation key.");
        Require(!prior.TryResume(Editor(41, prior.Draft.Quote), out _, out _)
            && !prior.MatchesActionDraft(prior.Draft) && prior.MatchesRecoveryDraft(prior.Draft),
            "An old review must not be resumed into a current action.");

        foreach (Sr5CareerSkillGroupRuntimeAuthority invalid in new[]
        {
            PriorAuthority with { ContractName = PriorAuthority.ContractName + "-unknown" },
            PriorAuthority with { CoreRevision = new string('a', 40) },
            PriorAuthority with { PresentationRevision = new string('b', 40) },
            PriorAuthority with { ContentDigest = Sr5CareerSkillGroupRuntimeAuthority.CurrentContentDigest },
            PriorAuthority with { RuntimeDigest = Sr5CareerSkillGroupRuntimeAuthority.CurrentRuntimeDigest },
            PriorAuthority with { ContentDigest = new string('c', 64) }
        })
        {
            AssertLocked(Sr5CareerSkillGroupCheckpoint.FromDraft(prior.Draft with { RuntimeAuthority = invalid }));
            // A self-consistent hash of an unknown identity is still not authority.
            var rehashed = invalid with
            {
                RuntimeDigest = Sr5CareerSkillGroupRuntimeAuthority.ComputeRuntimeDigest(
                    invalid.ContractName, invalid.CoreRevision, invalid.PresentationRevision, invalid.ContentDigest)
            };
            if (rehashed != PriorAuthority && rehashed != Sr5CareerSkillGroupRuntimeAuthority.Embedded)
                AssertLocked(Sr5CareerSkillGroupCheckpoint.FromDraft(prior.Draft with { RuntimeAuthority = rehashed }));
        }
        foreach (Sr5CareerSkillGroupCheckpoint invalid in new[]
        {
            prior with { IdempotencyKey = Draft().ActionPlan.IdempotencyKey },
            prior with { RouteId = "unknown" },
            prior with { SchemaVersion = prior.SchemaVersion - 1 },
            prior with { Draft = prior.Draft with { OwnerId = Guid.NewGuid() } },
            prior with { Draft = prior.Draft with { ExpectedContentRevision = 42 } },
            prior with { Draft = prior.Draft with { Binding = prior.Draft.Binding with { BindingDigest = new string('0', 64) } } },
            prior with { Draft = prior.Draft with { Plan = prior.Draft.Plan with { ExpenseAmount = -1 } } },
            prior with { Draft = prior.Draft with { Plan = prior.Draft.Plan with { TransactionId = Guid.NewGuid() } } },
            prior with { Phase = Sr5CareerCheckpointPhase.Applied, Receipt = Receipt(prior.Draft) with { ReceiptDigest = new string('0', 64) } }
        }) AssertLocked(invalid);

        static void AssertLocked(Sr5CareerSkillGroupCheckpoint invalid)
        {
            Require(!invalid.IsValidForRecovery(), "Unknown identities and broken historical bindings must remain locked.");
            string payload = JsonSerializer.Serialize(invalid);
            MemoryBackend backend = new(payload);
            Sr5CareerSkillGroupCheckpointStore store = new(backend);
            Require(!store.TryRead(out _, out string blocker) && !string.IsNullOrEmpty(blocker),
                "Invalid historical payloads must not be readable recovery authority.");
            Require(!store.TryDeleteReviewed(Sr5CareerSkillGroupCheckpointCas.From(invalid), out _)
                && backend.Read() == payload, "Corruption must not be silently removed.");
        }
    }

    private static async Task PriorReviewedOnlyAllowsDiscardAsync()
    {
        var prior = PriorCheckpoint();
        var presenter = FakePresenter.Before(prior.Draft);
        var owner = new MutableOwner(OwnerId);
        var (store, backend, mutationBackend) = PersistedStore(prior, presenter, owner);
        string payload = backend.Read();
        Require(store.TryRead(out var read, out string blocker) && read.IdempotencyKey == prior.IdempotencyKey,
            "The old review must remain readable with its exact historical key.");
        Require(backend.Read() == payload, "Reading recovery state must not migrate or delete it.");
        Require(!store.TryBeginApply(Sr5CareerSkillGroupCheckpointCas.From(read), out _, out _),
            "An old Reviewed checkpoint cannot enter Applying.");
        var empty = new Sr5CareerSkillGroupCheckpointStore(new MemoryBackend(),
            new Sr5CareerSkillGroupLiveCheckpointAuthority(owner, presenter.Editor, () => presenter.Binding));
        Require(!empty.TryCreate(prior, out _, out _), "Old authority cannot admit a new review.");
        var coordinator = new Sr5CareerSkillGroupCoordinator(presenter, owner);
        await RequireThrowsAsync<InvalidOperationException>(
            () => coordinator.ApplyAsync(prior.Draft, prior with { Phase = Sr5CareerCheckpointPhase.Applying }, store),
            "An old review cannot bypass admission through direct apply.");
        await RequireThrowsAsync<InvalidOperationException>(() => coordinator.ResolveAsync(prior, store),
            "A Reviewed checkpoint is not a pending command to resolve.");
        owner.OwnerId = Guid.NewGuid();
        Require(!store.TryDeleteReviewed(Sr5CareerSkillGroupCheckpointCas.From(prior), out _),
            "A different owner cannot discard the old review.");
        owner.OwnerId = OwnerId;
        var clean = presenter.Binding;
        foreach (var invalid in new[] { clean with { IsDirty = true }, clean with { WorkspaceId = new("foreign") } })
        {
            presenter.BindingValue = invalid;
            Require(!store.TryDeleteReviewed(Sr5CareerSkillGroupCheckpointCas.From(prior), out _),
                "Discard requires the original clean runner binding.");
        }
        presenter.BindingValue = clean;
        mutationBackend.Write(JsonSerializer.Serialize(MutationOwner(prior with { Version = 2 })));
        Require(!store.TryDeleteReviewed(Sr5CareerSkillGroupCheckpointCas.From(prior), out _)
            && backend.Read() == payload, "An unresolved mutation prevents claiming the review was unsubmitted.");
        mutationBackend.Remove(); // Restore the original unsubmitted fixture.
        Require(store.TryDeleteReviewed(Sr5CareerSkillGroupCheckpointCas.From(prior), out blocker), blocker);
        Require(presenter.AdvanceCalls == 0 && presenter.LookupCalls == 0 && backend.Read() == string.Empty,
            "Cancelling an unsubmitted prior review must not call Core.");

        var current = Draft();
        Require(store.TryCreate(Sr5CareerSkillGroupCheckpoint.FromDraft(current), out var review, out blocker), blocker);
        Require(store.TryBeginApply(Sr5CareerSkillGroupCheckpointCas.From(review), out var applying, out blocker), blocker);
        presenter.AdvanceHandler = command =>
        {
            presenter.PublishApplied(current);
            return Task.FromResult<CharacterCareerSkillGroupAdvanceResult?>(
                SuccessResult(current, command, CharacterCareerSkillGroupAdvanceServiceOutcome.Applied));
        };
        var applied = await coordinator.ApplyAsync(current, applying, store);
        Require(applied.Status == Sr5CareerSkillGroupApplyStatus.Applied && presenter.AdvanceCalls == 1,
            "A fresh current-authority review must still apply normally after discard.");
    }

    private static async Task PriorApplyingRecoveryIsLookupOnlyAsync()
    {
        var prior = PriorCheckpoint(Sr5CareerCheckpointPhase.Applying);
        var presenter = FakePresenter.Before(prior.Draft);
        var owner = new MutableOwner(OwnerId);
        var (store, backend, mutationBackend) = PersistedStore(prior, presenter, owner);
        string payload = backend.Read();
        string ownerPayload = mutationBackend.Read();
        var coordinator = new Sr5CareerSkillGroupCoordinator(presenter, owner);
        await RequireThrowsAsync<InvalidOperationException>(() => coordinator.ApplyAsync(prior.Draft, prior, store),
            "Prior Applying authority must never replay advancement.");
        await RequireThrowsAsync<InvalidOperationException>(() => coordinator.ApplyAsync(Draft(), prior, store),
            "A current draft cannot borrow the historical Applying checkpoint.");
        foreach (var invalid in new[]
        {
            MutationOwner(prior) with { IdempotencyKey = Draft().ActionPlan.IdempotencyKey },
            MutationOwner(prior) with { OwnerId = Guid.NewGuid() },
            MutationOwner(prior) with { ActionId = Guid.NewGuid() },
            MutationOwner(prior) with { ApplyingCheckpointVersion = 4 }
        })
        {
            mutationBackend.Write(JsonSerializer.Serialize(invalid));
            await RequireThrowsAsync<InvalidOperationException>(() => coordinator.ResolveAsync(prior, store),
                "Recovery must acquire the exact historical owner, action, version and key.");
        }
        mutationBackend.Write(ownerPayload);
        owner.OwnerId = Guid.NewGuid();
        await RequireThrowsAsync<InvalidOperationException>(() => coordinator.ResolveAsync(prior, store),
            "A foreign account must not query the historical command.");
        owner.OwnerId = OwnerId;
        Require(presenter.LookupCalls == 0 && presenter.AdvanceCalls == 0, "Failed admission must not dispatch.");
        presenter.PublishApplied(prior.Draft); // Represents the saved result before the upgrade.
        var success = SuccessResult(prior.Draft, prior.Draft.ToCommand(), CharacterCareerSkillGroupAdvanceServiceOutcome.Replayed);
        foreach (var invalid in new CharacterCareerSkillGroupAdvanceResult?[]
        {
            null,
            success with { CommandDigest = new string('0', 64) },
            success with { ResultDigest = new string('0', 64) },
            success with { TransactionId = Guid.NewGuid() },
            success with { Identity = new(Guid.NewGuid()) },
            success with { WorkspaceId = new("foreign") },
            success with { Receipt = success.Receipt! with { ReceiptDigest = new string('0', 64) } }
        })
        {
            presenter.LookupHandler = _ => Task.FromResult(invalid);
            var unresolved = await coordinator.ResolveAsync(prior, store);
            Require(unresolved.Status == Sr5CareerSkillGroupRecoveryStatus.OutcomeUnknown
                && !store.TryRecordAuthoritativeResolution(Sr5CareerSkillGroupCheckpointCas.From(prior), unresolved, out _, out _)
                && backend.Read() == payload && mutationBackend.Read() == ownerPayload,
                "Absent, foreign or damaged results must retain both historical locks.");
        }
        presenter.LookupHandler = _ =>
        {
            owner.OwnerId = Guid.NewGuid();
            return Task.FromResult<CharacterCareerSkillGroupAdvanceResult?>(success);
        };
        Require((await coordinator.ResolveAsync(prior, store)).Status == Sr5CareerSkillGroupRecoveryStatus.OutcomeUnknown,
            "Changing the owner during lookup must invalidate recovery.");
        owner.OwnerId = OwnerId;
        presenter.LookupHandler = command =>
        {
            Require(command == prior.Draft.ToCommand(), "Lookup must retain the complete original typed command.");
            return Task.FromResult<CharacterCareerSkillGroupAdvanceResult?>(success);
        };
        var resolution = await coordinator.ResolveAsync(prior, store);
        Require(resolution.Status == Sr5CareerSkillGroupRecoveryStatus.AppliedVerified, resolution.Message);
        Require(!store.TryRecordAuthoritativeResolution(Sr5CareerSkillGroupCheckpointCas.From(prior),
            resolution with { Message = "forged" }, out _, out _), "Historical recovery still requires a signed proof.");
        Require(store.TryRecordAuthoritativeResolution(Sr5CareerSkillGroupCheckpointCas.From(prior),
            resolution, out var applied, out string blocker), blocker);
        Require(applied.IdempotencyKey == prior.IdempotencyKey && applied.Draft.RuntimeAuthority == PriorAuthority
            && applied.Receipt == resolution.Receipt && string.IsNullOrEmpty(mutationBackend.Read()),
            "Verified recovery must preserve the old identity and release only its original owner.");
        // Reopen the Applied checkpoint and verify acknowledgement after process restart.
        var (reopened, _, _) = PersistedStore(applied, presenter, owner);
        Require(reopened.TryRead(out var saved, out blocker), blocker);
        Require((await coordinator.ResolveAsync(saved, reopened)).Status == Sr5CareerSkillGroupRecoveryStatus.AppliedVerified,
            "A prior Applied checkpoint must remain recoverable.");
        Require(!reopened.TryDeleteApplied(Sr5CareerSkillGroupCheckpointCas.From(saved),
            resolution.Receipt! with { ReceiptDigest = new string('0', 64) }, out _),
            "A forged receipt cannot acknowledge historical work.");
        Require(reopened.TryDeleteApplied(Sr5CareerSkillGroupCheckpointCas.From(saved), resolution.Receipt!, out blocker), blocker);
        Require(!reopened.TryRead(out _, out blocker) && string.IsNullOrEmpty(blocker), blocker);
        Require(await coordinator.LookupTrainingReceiptAsync(PriorCheckpoint()) == resolution.Receipt,
            "An acknowledged historical training command may recover its positive receipt only.");
        Require(presenter.AdvanceCalls == 0, "No historical recovery or acknowledgement may buy again.");
    }

    private sealed class AbsentGroupWorkspace(CharacterCareerSkillGroupAdvanceCommand expected)
        : ICharacterCareerSkillGroupAdvanceWorkspace
    {
        public CharacterCareerSkillGroupWorkspaceLookupResult Lookup(
            CharacterWorkspaceId workspaceId, Guid transactionId, string commandDigest)
        {
            Require(workspaceId == expected.WorkspaceId && transactionId == expected.TransactionId
                && CharacterCareerSkillGroupAdvanceServiceIntegrity.TryComputeCommandDigest(expected, out var digest)
                && commandDigest == digest, "Lookup must use the original operation.");
            return new(CharacterCareerSkillGroupWorkspaceOutcome.NotFound, expected.ExpectedWorkspaceRevision);
        }

        public CharacterCareerSkillGroupWorkspaceReadResult Read(
            CharacterWorkspaceId workspaceId, CharacterCareerSkillGroupIdentity identity) =>
            throw new InvalidOperationException("Receipt recovery must not request a new quote.");

        public CharacterCareerSkillGroupWorkspaceCommitResult Commit(
            CharacterCareerSkillGroupWorkspaceCommitRequest request) =>
            throw new InvalidOperationException("Receipt recovery must not dispatch another commit.");
    }

    private static async Task PriorAbsenceRequiresExactProofAsync()
    {
        var prior = PriorCheckpoint(Sr5CareerCheckpointPhase.Applying);
        var presenter = FakePresenter.Before(prior.Draft);
        var owner = new FixedOwner(OwnerId);
        var (store, backend, mutationBackend) = PersistedStore(prior, presenter, owner);
        var coordinator = new Sr5CareerSkillGroupCoordinator(presenter, owner);
        var command = prior.Draft.ToCommand();
        var service = new CharacterCareerSkillGroupAdvanceService(new AbsentGroupWorkspace(command));
        var absence = service.Lookup(command);
        Require(absence.Outcome == CharacterCareerSkillGroupAdvanceServiceOutcome.Conflict
            && absence.Blockers.SequenceEqual(new[] { "skill_group_not_applied" })
            && absence.ResultDigest == string.Empty, "Expected the production lookup-only absence contract.");
        foreach (var invalid in new[]
        {
            absence with { ResultDigest = new string('0', 64) },
            absence with { CommandDigest = new string('0', 64) },
            absence with { ReviewedQuote = prior.Draft.Quote },
            absence with { CurrentWorkspaceRevision = prior.Draft.ExpectedContentRevision + 1 },
            absence with { Outcome = CharacterCareerSkillGroupAdvanceServiceOutcome.Missing, Blockers = [] }
        })
        {
            presenter.LookupHandler = _ => Task.FromResult<CharacterCareerSkillGroupAdvanceResult?>(invalid);
            Require((await coordinator.ResolveAsync(prior, store)).Status == Sr5CareerSkillGroupRecoveryStatus.OutcomeUnknown,
                "A rejection or damaged absence proof must not unlock an old pending command.");
        }
        presenter.LookupHandler = _ => Task.FromResult<CharacterCareerSkillGroupAdvanceResult?>(absence);
        var resolution = await coordinator.ResolveAsync(prior, store);
        Require(resolution.Status == Sr5CareerSkillGroupRecoveryStatus.NotAppliedVerified, resolution.Message);
        Require(store.TryRecordAuthoritativeResolution(Sr5CareerSkillGroupCheckpointCas.From(prior),
            resolution, out var review, out string blocker), blocker);
        Require(review.Phase == Sr5CareerCheckpointPhase.Reviewed && review.IdempotencyKey == prior.IdempotencyKey
            && mutationBackend.Read() == string.Empty, "Proven absence must preserve the old review and retire its owner.");
        Require(!store.TryBeginApply(Sr5CareerSkillGroupCheckpointCas.From(review), out _, out _),
            "Even proven absence cannot authorize replay under prior authority.");
        Require(store.TryDeleteReviewed(Sr5CareerSkillGroupCheckpointCas.From(review), out blocker), blocker);
        Require(backend.Read() == string.Empty && presenter.AdvanceCalls == 0,
            "Verified prior absence permits explicit discard with zero advances.");
    }

    private static Sr5CareerSkillGroupCheckpoint PriorCheckpoint(
        Sr5CareerCheckpointPhase phase = Sr5CareerCheckpointPhase.Reviewed)
    {
        // Reconstruct the original action with ALL old identity fields before
        // computing its key. Changing only a new checkpoint's digest is invalid.
        var draft = Draft() with { RuntimeAuthority = PriorAuthority };
        return Sr5CareerSkillGroupCheckpoint.FromDraft(draft, phase) with
        {
            Version = phase == Sr5CareerCheckpointPhase.Reviewed ? 1 : 2
        };
    }

    private static Sr5CareerMutationOwner MutationOwner(Sr5CareerSkillGroupCheckpoint checkpoint)
        => new(Sr5CareerMutationOwner.CurrentSchemaVersion, Sr5CareerMutationDomains.SkillGroupAdvance,
            checkpoint.Draft.WorkspaceId.Value, checkpoint.Draft.OwnerId, checkpoint.Draft.Plan.TransactionId,
            checkpoint.Version, checkpoint.Draft.ExpectedContentRevision, checkpoint.IdempotencyKey);

    private static (Sr5CareerSkillGroupCheckpointStore Store, MemoryBackend Backend, MemoryBackend MutationBackend)
        PersistedStore(Sr5CareerSkillGroupCheckpoint checkpoint, FakePresenter presenter,
            ISr5CareerCheckpointOwnerAuthority owner)
    {
        MemoryBackend backend = new(JsonSerializer.Serialize(checkpoint));
        MemoryBackend mutationBackend = new(checkpoint.Phase == Sr5CareerCheckpointPhase.Applying
            ? JsonSerializer.Serialize(MutationOwner(checkpoint)) : string.Empty);
        var authority = new Sr5CareerSkillGroupLiveCheckpointAuthority(
            owner, presenter.Editor, () => presenter.Binding,
            acquireOwner: () => owner.CurrentOwnerId == OwnerId ? new MemoryStream() : null);
        return (new Sr5CareerSkillGroupCheckpointStore(backend, authority, new(mutationBackend)), backend, mutationBackend);
    }

    private static Sr5CareerSkillGroupDraft Draft()
    {
        CharacterCareerSkillGroupAdvanceQuote quote = Quote();
        Require(Sr5CareerSkillGroupDraft.TryCreate(
            Editor(41, quote),
            quote,
            OwnerId,
            ActionId,
            ExpenseDate,
            out Sr5CareerSkillGroupDraft draft,
            out string blocker), blocker);
        return draft;
    }

    private static (
        Sr5CareerSkillGroupCheckpointStore Store,
        Sr5CareerSkillGroupCheckpoint Applying) ApplyingStore(
            Sr5CareerSkillGroupDraft draft,
            FakePresenter presenter)
    {
        Sr5CareerSkillGroupLiveCheckpointAuthority liveAuthority = new(
            new FixedOwner(OwnerId),
            Editor(draft.ExpectedContentRevision, draft.Quote),
            () => presenter.Binding);
        Sr5CareerSkillGroupCheckpointStore store = new(new MemoryBackend(), liveAuthority);
        Require(store.TryCreate(
            Sr5CareerSkillGroupCheckpoint.FromDraft(draft),
            out Sr5CareerSkillGroupCheckpoint reviewed,
            out string blocker), blocker);
        Require(store.TryBeginApply(
            Sr5CareerSkillGroupCheckpointCas.From(reviewed),
            out Sr5CareerSkillGroupCheckpoint applying,
            out blocker), blocker);
        return (store, applying);
    }

    private static CharacterCareerSkillGroupAdvanceQuote Quote(
        int availableKarma = 40,
        int ratingMaximum = 6,
        bool memberProjectionIsExact = true,
        bool broken = false,
        bool disabled = false,
        string? rulesetId = null)
    {
        CharacterCareerSkillGroupAdvanceInput input = new(
            new CharacterCareerSkillGroupIdentity(GroupId),
            Created: true,
            RulesetId: rulesetId ?? CharacterCareerSkillGroupAdvanceRules.RulesetId,
            TargetOwnedByCharacter: true,
            MemberProjectionIsExact: memberProjectionIsExact,
            Name: "Stealth",
            BasePoints: 2,
            KarmaPoints: 1,
            RatingMaximum: ratingMaximum,
            AvailableKarma: availableKarma,
            Disabled: disabled,
            Broken: broken,
            Settings: new CharacterCareerSkillGroupAdvanceSettings(5, 5),
            Members:
            [
                new(Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"), 3, true, "Physical Active"),
                new(Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb"), 3, true, "Physical Active")
            ],
            Modifiers: [],
            RawSourceState: "<skills><group name='Stealth' /></skills>",
            RawRuleState: "<settings karmanewskillgroup='5' karmaimproveskillgroup='5' />");
        Require(CharacterCareerSkillGroupAdvanceRules.TryCreateQuote(input, out var quote),
            "Test quote must be coherent.");
        return quote;
    }

    private static CareerSkillGroupAdvanceEditorState Editor(
        long revision,
        CharacterCareerSkillGroupAdvanceQuote quote)
        => new(
            WorkspaceId,
            revision,
            [quote],
            0);

    private static CharacterCareerSkillGroupAdvanceQuote Successor(Sr5CareerSkillGroupDraft draft)
    {
        CharacterCareerSkillGroupAdvanceInput input = new(
            draft.Quote.Identity,
            Created: true,
            RulesetId: CharacterCareerSkillGroupAdvanceRules.RulesetId,
            TargetOwnedByCharacter: true,
            MemberProjectionIsExact: true,
            Name: draft.Quote.Name,
            BasePoints: draft.Quote.BasePoints,
            KarmaPoints: draft.Plan.SavedGroupKarmaPoints,
            RatingMaximum: draft.Quote.RatingMaximum,
            AvailableKarma: draft.Plan.SavedCharacterKarma,
            Disabled: draft.Quote.Disabled,
            Broken: draft.Quote.Broken,
            Settings: new CharacterCareerSkillGroupAdvanceSettings(5, 5),
            Members:
            [
                new(Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"), draft.Plan.TargetCostRating, true, "Physical Active"),
                new(Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb"), draft.Plan.TargetCostRating, true, "Physical Active")
            ],
            Modifiers: [],
            RawSourceState: "<skills><group name='Stealth' karma='2' /></skills>",
            RawRuleState: "<settings karmanewskillgroup='5' karmaimproveskillgroup='5' />");
        Require(CharacterCareerSkillGroupAdvanceRules.TryCreateQuote(input, out var quote),
            "Successor quote must be coherent.");
        return quote;
    }

    private static CharacterCareerSkillGroupAdvanceReceipt Receipt(Sr5CareerSkillGroupDraft draft)
    {
        CharacterCareerSkillGroupAdvanceQuote after = Successor(draft);
        CharacterCareerSkillGroupExpenseObservation expense = Expense(draft);
        Require(CharacterCareerSkillGroupAdvanceRules.TryCreateReceipt(
            draft.Plan.ExpenseId,
            draft.Quote,
            draft.Plan,
            after,
            expense,
            out CharacterCareerSkillGroupAdvanceReceipt receipt),
            "Test receipt must be coherent.");
        return receipt;
    }

    private static CharacterCareerSkillGroupAdvanceResult SuccessResult(
        Sr5CareerSkillGroupDraft draft,
        CharacterCareerSkillGroupAdvanceCommand command,
        CharacterCareerSkillGroupAdvanceServiceOutcome outcome)
    {
        Require(CharacterCareerSkillGroupAdvanceServiceIntegrity.TryComputeCommandDigest(
            command,
            out string commandDigest), "Test command must have a canonical digest.");
        CharacterCareerSkillGroupAdvanceResult unsigned = new(
            CharacterCareerSkillGroupAdvanceServiceSchemas.ResultV1,
            outcome,
            draft.WorkspaceId,
            draft.ExpectedContentRevision,
            checked(draft.ExpectedContentRevision + 1),
            draft.Quote.Identity,
            draft.Plan.TransactionId,
            commandDigest,
            draft.Quote,
            Receipt(draft),
            [],
            string.Empty);
        Require(CharacterCareerSkillGroupAdvanceServiceIntegrity.TryComputeResultDigest(
            unsigned,
            out string resultDigest), "Test Core result must have a canonical digest.");
        return unsigned with { ResultDigest = resultDigest };
    }

    private static CharacterCareerSkillGroupExpenseObservation Expense(
        Sr5CareerSkillGroupDraft draft)
        => new(
            MatchingEntryCount: 1,
            draft.Plan.ExpenseId,
            draft.Plan.ExpenseDateLocal,
            draft.Plan.ExpenseAmount,
            draft.Plan.ExpenseReason,
            ExpenseType: "Karma",
            Refund: false,
            ForceCareerVisible: true,
            draft.Plan.KarmaUndoType,
            draft.Plan.NuyenUndoType,
            draft.Plan.UndoObjectId,
            draft.Plan.UndoQuantity,
            draft.Plan.UndoExtra);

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

    private static void RequireThrows<TException>(
        Action action,
        string message) where TException : Exception
    {
        try
        {
            action();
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

    private sealed class FakePresenter : ISr5CareerSkillGroupPresenter
    {
        public required Sr5CareerRunnerBinding BindingValue { get; set; }
        public required CareerSkillGroupAdvanceEditorState Editor { get; set; }
        public Func<CharacterCareerSkillGroupAdvanceCommand,
            Task<CharacterCareerSkillGroupAdvanceResult?>>? AdvanceHandler { get; set; }
        public Func<CharacterCareerSkillGroupAdvanceCommand,
            Task<CharacterCareerSkillGroupAdvanceResult?>>? LookupHandler { get; set; }
        public int AdvanceCalls { get; private set; }
        public int LookupCalls { get; private set; }
        public Sr5CareerRunnerBinding Binding => BindingValue;

        public static FakePresenter Before(Sr5CareerSkillGroupDraft draft)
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

        public Task<CareerSkillGroupAdvanceEditorState?> LoadSkillGroupsAsync(
            CancellationToken cancellationToken)
            => Task.FromResult<CareerSkillGroupAdvanceEditorState?>(Editor);

        public Task<CharacterCareerSkillGroupAdvanceResult?> AdvanceAsync(
            CharacterCareerSkillGroupAdvanceCommand command,
            CancellationToken cancellationToken)
        {
            AdvanceCalls++;
            return AdvanceHandler?.Invoke(command)
                ?? Task.FromResult<CharacterCareerSkillGroupAdvanceResult?>(null);
        }

        public Task<CharacterCareerSkillGroupAdvanceResult?> LookupAsync(
            CharacterCareerSkillGroupAdvanceCommand command, CancellationToken cancellationToken)
        {
            LookupCalls++;
            return LookupHandler?.Invoke(command)
                ?? Task.FromResult<CharacterCareerSkillGroupAdvanceResult?>(null);
        }

        public void PublishApplied(Sr5CareerSkillGroupDraft draft)
        {
            CharacterCareerSkillGroupAdvanceReceipt receipt = Program.Receipt(draft);
            BindingValue = BindingValue with
            {
                ContentRevision = checked(draft.ExpectedContentRevision + 1),
                SavedRevision = checked(draft.ExpectedContentRevision + 1),
                IsDirty = false,
                Error = null
            };
            Editor = Program.Editor(BindingValue.ContentRevision, Program.Successor(draft));
        }
    }
}
