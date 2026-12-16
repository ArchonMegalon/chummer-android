using Chummer.Android.Native;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;
using Chummer.Presentation.Overview;
using System.Text.Json;

return KnowledgeSkillAuthorityHarness.Run();

internal static class KnowledgeSkillAuthorityHarness
{
    private static readonly CharacterWorkspaceId WorkspaceId = new("runner-alpha");
    private static readonly Guid OwnerId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid SkillId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid SourceId = Guid.Parse("33333333-3333-3333-3333-333333333333");
    private static readonly Guid ActionId = Guid.Parse("44444444-4444-4444-4444-444444444444");
    private static readonly DateTime ExpenseDate = new(2080, 5, 17, 20, 30, 0, DateTimeKind.Unspecified);

    public static int Run()
    {
        (string Name, Action Test)[] tests =
        [
            (nameof(PreviewShowsOnlyPossiblePurchases), PreviewShowsOnlyPossiblePurchases),
            (nameof(DraftKeepsKnowledgeIdentityAndAllCasDimensions), DraftKeepsKnowledgeIdentityAndAllCasDimensions),
            (nameof(ActionKindNumericIdentityIsStable), ActionKindNumericIdentityIsStable),
            (nameof(NativeLanguageCannotCreateReviewedDraft), NativeLanguageCannotCreateReviewedDraft),
            (nameof(TrainingReadsCareerJournalOnlyWhileEntryAndAccountAreCurrent), TrainingReadsCareerJournalOnlyWhileEntryAndAccountAreCurrent),
            (nameof(TrainingReconcilesOnlyAnExactSavedKnowledgeReceipt), TrainingReconcilesOnlyAnExactSavedKnowledgeReceipt),
            (nameof(DurableCheckpointCasMovesReviewedApplyingApplied), DurableCheckpointCasMovesReviewedApplyingApplied),
            (nameof(DurableOwnerSurvivesRestartAndReconcilesResolvedJournal), DurableOwnerSurvivesRestartAndReconcilesResolvedJournal),
            (nameof(LegacyApplyingWithoutSharedOwnerFailsClosed), LegacyApplyingWithoutSharedOwnerFailsClosed),
            (nameof(MalformedSharedOwnerRemainsReplayBlocking), MalformedSharedOwnerRemainsReplayBlocking),
            (nameof(RecoveryDistinguishesAppliedNotAppliedAndUnknown), RecoveryDistinguishesAppliedNotAppliedAndUnknown),
            (nameof(LaterRecoveryPreservesOriginalReceiptAndCas), LaterRecoveryPreservesOriginalReceiptAndCas),
            (nameof(LaterRecoveryRefusesMissingAmbiguousAndMismatchedReceipts), LaterRecoveryRefusesMissingAmbiguousAndMismatchedReceipts),
            (nameof(LaterRecoveryRequiresFreshCleanOwnerAndSession), LaterRecoveryRequiresFreshCleanOwnerAndSession),
            (nameof(OriginalRevisionStillRequiresTheExactUnchangedQuote), OriginalRevisionStillRequiresTheExactUnchangedQuote),
            (nameof(MalformedCheckpointRemainsReplayBlocking), MalformedCheckpointRemainsReplayBlocking)
        ];

        int failed = 0;
        foreach ((string name, Action test) in tests)
        {
            try
            {
                test();
                Console.WriteLine($"PASS {name}");
            }
            catch (Exception exception)
            {
                failed++;
                Console.Error.WriteLine($"FAIL {name}: {exception.Message}");
            }
        }

        Console.WriteLine($"{tests.Length - failed}/{tests.Length} managed Knowledge/Language authority tests passed.");
        return failed == 0 ? 0 : 1;
    }

    private static void ActionKindNumericIdentityIsStable()
    {
        Check((int)Sr5CareerActionKind.ActiveSkillAdvance == 0, "ActiveSkill persisted ordinal changed.");
        Check((int)Sr5CareerActionKind.AttributeAdvance == 1, "Attribute persisted ordinal changed.");
        Check((int)Sr5CareerActionKind.SkillGroupAdvance == 2, "SkillGroup persisted ordinal changed.");
        Check((int)Sr5CareerActionKind.QualityTransaction == 3, "Quality persisted ordinal changed.");
        Check((int)Sr5CareerActionKind.KnowledgeSkillAdvance == 4, "Knowledge must append at ordinal 4.");
        string payload = JsonSerializer.Serialize(Sr5CareerActionKind.KnowledgeSkillAdvance);
        Check(payload == "4", "Default durable JSON must encode Knowledge as numeric value 4.");
        Check(JsonSerializer.Deserialize<Sr5CareerActionKind>(payload)
                == Sr5CareerActionKind.KnowledgeSkillAdvance,
            "Knowledge numeric JSON did not round-trip.");
    }

    private static void PreviewShowsOnlyPossiblePurchases()
    {
        var capped = Quote(true, rating: 12, karmaPoints: 11);
        Check(capped.Blocker == CharacterCareerKnowledgeSkillAdvanceBlocker.AtMaximum && capped.KarmaCost == -1,
            "The capped fixture must exercise the Core no-price value.");
        Check(KnowledgeSkillPreview.From(capped) == new KnowledgeSkillPreview(null, null, null),
            "A capped skill has no price or possible next rating.");
        var native = Quote(true, skillType: "Language", nativeLanguage: true);
        Check(KnowledgeSkillPreview.From(native) == new KnowledgeSkillPreview(null, null, null),
            "A native language cannot be offered as a Karma purchase.");
        var shortfall = Quote(true, availableKarma: 3);
        Check(shortfall.Blocker == CharacterCareerKnowledgeSkillAdvanceBlocker.InsufficientKarma
            && KnowledgeSkillPreview.From(shortfall) == new KnowledgeSkillPreview(4, null, null),
            "Show the required cost without inventing a negative remaining balance.");
        Check(KnowledgeSkillPreview.From(Quote(true, availableKarma: 4)) == new KnowledgeSkillPreview(4, 4, 0),
            "An exact spend must show the successor rating and zero remaining Karma.");
        Check(KnowledgeSkillPreview.From(Quote(true, improvementCost: 0)) == new KnowledgeSkillPreview(0, 4, 50),
            "An affordable zero-cost improvement must remain visible.");
    }

    private static void DraftKeepsKnowledgeIdentityAndAllCasDimensions()
    {
        CharacterCareerKnowledgeSkillAdvanceQuote quote = Quote(sourceBacked: false);
        CareerKnowledgeSkillAdvanceEditorState editor = Editor(41, [quote]);

        Check(Sr5CareerKnowledgeSkillDraft.TryCreate(
            editor,
            quote,
            OwnerId,
            ActionId,
            ExpenseDate,
            out Sr5CareerKnowledgeSkillDraft draft,
            out string blocker), blocker);

        Check(draft.Quote.Identity.SourceSkillId is null, "Custom knowledge identity gained a fake source GUID.");
        Check(draft.ActionPlan.Kind == Sr5CareerActionKind.KnowledgeSkillAdvance, "Wrong action kind.");
        Check(draft.ActionPlan.RouteId == Sr5CareerWizardRoutes.KnowledgeSkillReview, "Wrong review route.");
        Check(draft.ActionPlan.DomainIdentity == $"{SkillId:D}:custom", "Custom identity was not explicit.");
        CareerKnowledgeSkillAdvanceRequest request = draft.ToRequest();
        Check(request.ExpectedCharacterRevision == quote.CharacterRevision, "Character revision CAS was dropped.");
        Check(request.ExpectedLogicalRevision == quote.LogicalRevision, "Logical revision CAS was dropped.");
        Check(request.ExpectedSourceRevision == quote.SourceRevision, "Source revision CAS was dropped.");
        Check(request.ExpectedRuleDigest == quote.RuleDigest, "Rule digest CAS was dropped.");
        Check(draft.ActionPlan.IdempotencyKey.Length == 64, "Idempotency key is not SHA-256 shaped.");
    }

    private static void NativeLanguageCannotCreateReviewedDraft()
    {
        CharacterCareerKnowledgeSkillAdvanceQuote quote = Quote(
            sourceBacked: true,
            skillType: "Language",
            nativeLanguage: true);
        Check(!quote.CanAdvance, "Native language quote unexpectedly advances.");
        Check(quote.Blocker == CharacterCareerKnowledgeSkillAdvanceBlocker.NativeLanguage,
            "Native language did not retain its specialized blocker.");

        bool created = Sr5CareerKnowledgeSkillDraft.TryCreate(
            Editor(41, [quote]),
            quote,
            OwnerId,
            ActionId,
            ExpenseDate,
            out _,
            out string blocker);
        Check(!created, "Native language produced a reviewed draft.");
        Check(blocker.Contains("native language", StringComparison.OrdinalIgnoreCase),
            "Native-language blocker text was lost.");
    }

    private static void TrainingReadsCareerJournalOnlyWhileEntryAndAccountAreCurrent()
    {
        var quote = Quote(sourceBacked: true, skillType: "Language");
        var reviewed = Sr5CareerKnowledgeSkillCheckpoint.FromDraft(Draft(quote));
        var session = new RunnerSessionCoordinator();
        session.State.DisplayOwnerContext = new object();
        session.State.Session = (new object(), true);
        var editor = Editor(41, [quote]);
        var live = new Sr5CareerKnowledgeSkillLiveCheckpointAuthority(
            new MutableAuthority(OwnerId), editor, () => Binding(41), session);
        var career = Sr5CareerKnowledgeSkillCheckpointStore.CreateDefault(live);
        Check(career.TryCreate(reviewed, out var stored, out var blocker), blocker);
        bool open = true;
        var guarded = new Sr5TrainingKnowledgeSkillAuthority(live, () => open);
        var training = Sr5CareerKnowledgeSkillCheckpointStore.CreateDefault(guarded);
        Check(training.TryRead(out var found, out blocker), blocker);
        Check(found.MatchesActionDraft(stored.Draft), "Training selected another Career action.");
        open = false;
        Check(!training.TryRead(out _, out blocker) && !string.IsNullOrWhiteSpace(blocker),
            "An expired page could read the saved journal or mistake it for an absent one.");
        Check(guarded.CurrentOwnerId == Guid.Empty && !guarded.OwnsReviewed(stored),
            "The expired page could still authorize a review.");
        open = true;
        session.State.ConflictState = new object();
        Check(!training.TryRead(out _, out blocker) && !string.IsNullOrWhiteSpace(blocker),
            "A conflict did not block the retained scope.");
        session.State.ConflictState = null;
        session.State.Session = (new object(), true);
        Check(!training.TryRead(out _, out blocker) && !string.IsNullOrWhiteSpace(blocker),
            "The previous account's training scope survived a session transition.");
        var reopened = Sr5CareerKnowledgeSkillCheckpointStore.CreateDefault(
            new Sr5CareerKnowledgeSkillLiveCheckpointAuthority(new MutableAuthority(OwnerId), editor, () => Binding(41)));
        Check(reopened.TryRead(out found, out blocker) && found.MatchesActionDraft(stored.Draft), blocker);
        Check(reopened.TryDeleteReviewed(Sr5CareerKnowledgeSkillCheckpointCas.From(found), out blocker), blocker);
    }

    private static void TrainingReconcilesOnlyAnExactSavedKnowledgeReceipt()
    {
        var draft = Draft(Quote(sourceBacked: true));
        var checkpoint = Sr5CareerKnowledgeSkillCheckpoint.FromDraft(draft) with
        {
            Version = 3,
            Phase = Sr5CareerCheckpointPhase.Applied
        };
        var updated = Quote(sourceBacked: true, rating: 4, karmaPoints: 3, availableKarma: 46,
            rawCharacterState: "runner-after");
        bool open = true;
        Sr5TrainingKnowledgeSkillAuthority Training(CareerKnowledgeSkillAdvanceEditorState editor) =>
            new(new Sr5CareerKnowledgeSkillLiveCheckpointAuthority(
                new MutableAuthority(OwnerId), editor, () => Binding(42)), () => open);
        var verified = Training(Editor(42, [updated], [Receipt(draft)]));
        Check(verified.MayReconcileResolved(checkpoint), "An exact receipt could not resolve the shared owner.");
        Check(!Training(Editor(42, [updated])).MayReconcileResolved(checkpoint),
            "A rating without its receipt would release a pending operation.");
        open = false;
        Check(!verified.MayReconcileResolved(checkpoint), "An expired page could release another session's operation.");
    }

    private static void DurableCheckpointCasMovesReviewedApplyingApplied()
    {
        CharacterCareerKnowledgeSkillAdvanceQuote quote = Quote(sourceBacked: true);
        Sr5CareerKnowledgeSkillDraft draft = Draft(quote);
        Sr5CareerKnowledgeSkillCheckpoint reviewed = Sr5CareerKnowledgeSkillCheckpoint.FromDraft(draft);
        MemoryBackend backend = new();
        MutableAuthority authority = new(OwnerId);
        Sr5CareerKnowledgeSkillCheckpointStore store = new(backend, authority);

        Check(store.TryCreate(reviewed, out Sr5CareerKnowledgeSkillCheckpoint stored, out string blocker), blocker);
        Sr5CareerKnowledgeSkillCheckpointCas reviewedCas = Sr5CareerKnowledgeSkillCheckpointCas.From(stored);
        Check(store.TryBeginApply(reviewedCas, out Sr5CareerKnowledgeSkillCheckpoint applying, out blocker), blocker);
        Check(applying.Version == 2 && applying.Phase == Sr5CareerCheckpointPhase.Applying,
            "Reviewed-to-Applying CAS did not advance exactly once.");
        Check(!store.TryBeginApply(reviewedCas, out _, out _), "Stale Reviewed CAS replay succeeded.");

        CharacterCareerKnowledgeSkillAdvanceReceipt receipt = Receipt(draft);
        authority.AllowedResolution = Sr5CareerKnowledgeSkillRecoveryStatus.AppliedVerified;
        Sr5CareerKnowledgeSkillRecoveryResolution resolution = Sr5CareerKnowledgeSkillRecoveryProof.Create(
            applying,
            Sr5CareerKnowledgeSkillRecoveryStatus.AppliedVerified,
            receipt,
            "Verified by the fresh saved projection.");
        Check(store.TryRecordAuthoritativeResolution(
            Sr5CareerKnowledgeSkillCheckpointCas.From(applying),
            resolution,
            out Sr5CareerKnowledgeSkillCheckpoint applied,
            out blocker), blocker);
        Check(applied.Version == 3 && applied.Phase == Sr5CareerCheckpointPhase.Applied,
            "Applying-to-Applied CAS did not advance exactly once.");
        bool retained = false;
        Check(!store.TryDeleteApplied(Sr5CareerKnowledgeSkillCheckpointCas.From(applied),
                receipt, out _, () => { retained = true; return false; }) && retained
            && store.TryRead(out var pending, out _) && pending.Phase == Sr5CareerCheckpointPhase.Applied,
            "An interrupted training link cleared the applied Knowledge receipt.");
        Check(store.TryDeleteApplied(
            Sr5CareerKnowledgeSkillCheckpointCas.From(applied),
            receipt,
            out blocker), blocker);
        Check(string.IsNullOrEmpty(backend.Read()), "Acknowledged receipt left a durable replay lock.");
    }

    private static void DurableOwnerSurvivesRestartAndReconcilesResolvedJournal()
    {
        Sr5CareerKnowledgeSkillDraft draft = Draft(Quote(sourceBacked: true));
        Sr5CareerKnowledgeSkillCheckpoint reviewed = Sr5CareerKnowledgeSkillCheckpoint.FromDraft(draft);
        MemoryBackend checkpointBackend = new();
        MemoryBackend ownerBackend = new();
        MutableAuthority authority = new(OwnerId);
        Sr5CareerMutationOwnerStore owners = new(ownerBackend);
        Sr5CareerKnowledgeSkillCheckpointStore store = new(
            checkpointBackend,
            authority,
            owners);

        Check(store.TryCreate(reviewed, out Sr5CareerKnowledgeSkillCheckpoint stored, out string blocker), blocker);
        Check(store.TryBeginApply(
            Sr5CareerKnowledgeSkillCheckpointCas.From(stored),
            out Sr5CareerKnowledgeSkillCheckpoint applying,
            out blocker), blocker);
        Check(!string.IsNullOrWhiteSpace(ownerBackend.Payload),
            "Knowledge must reserve the durable shared owner before Applying is observable.");
        Sr5CareerMutationOwner persistedOwner =
            JsonSerializer.Deserialize<Sr5CareerMutationOwner>(ownerBackend.Payload)
            ?? throw new InvalidOperationException("Shared Knowledge owner did not deserialize.");
        Check(persistedOwner.Domain == Sr5CareerMutationDomains.KnowledgeSkillAdvance,
            "Knowledge used the wrong shared mutation domain.");
        Check(persistedOwner.ApplyingCheckpointVersion == applying.Version,
            "Shared owner lost the exact Applying version.");

        Sr5CareerMutationOwnerStore restartedOwners = new(ownerBackend);
        Sr5CareerKnowledgeSkillCheckpointStore restartedStore = new(
            checkpointBackend,
            authority,
            restartedOwners);
        Sr5CareerMutationOwner otherLane = new(
            Sr5CareerMutationOwner.CurrentSchemaVersion,
            Sr5CareerMutationDomains.AttributeAdvance,
            WorkspaceId.Value,
            OwnerId,
            Guid.Parse("88888888-8888-4888-8888-888888888888"),
            ApplyingCheckpointVersion: 2,
            ExpectedContentRevision: 41,
            new string('8', 64));
        Check(!restartedOwners.TryBegin(
                otherLane,
                () => new Sr5CareerMutationBeginResult(true, false, string.Empty),
                out string otherLaneBlocker)
            && otherLaneBlocker.Contains("knowledge-skill-advance", StringComparison.Ordinal),
            "A restarted process did not block another Career lane behind Knowledge.");

        using (restartedStore.AcquireDurableApplyingLeaseAsync(
            applying,
            CancellationToken.None).GetAwaiter().GetResult())
        {
            Check(true, "Restarted store acquired the exact Knowledge execution lease.");
        }

        Sr5CareerKnowledgeSkillRecoveryResolution unknown =
            Sr5CareerKnowledgeSkillRecoveryProof.Create(
                applying,
                Sr5CareerKnowledgeSkillRecoveryStatus.OutcomeUnknown,
                receipt: null,
                "Fresh authority is still ambiguous.");
        authority.AllowedResolution = Sr5CareerKnowledgeSkillRecoveryStatus.OutcomeUnknown;
        Check(!restartedStore.TryRecordAuthoritativeResolution(
                Sr5CareerKnowledgeSkillCheckpointCas.From(applying),
                unknown,
                out _,
                out _),
            "An unknown outcome advanced the Knowledge journal.");
        Check(!string.IsNullOrWhiteSpace(ownerBackend.Payload),
            "Unknown outcome released the shared Knowledge owner.");

        Sr5CareerKnowledgeSkillRecoveryResolution notApplied =
            Sr5CareerKnowledgeSkillRecoveryProof.Create(
                applying,
                Sr5CareerKnowledgeSkillRecoveryStatus.NotAppliedVerified,
                receipt: null,
                "Fresh authority proves no mutation or receipt was saved.");
        authority.AllowedResolution = Sr5CareerKnowledgeSkillRecoveryStatus.NotAppliedVerified;
        ownerBackend.FailNextRemove = true;
        Check(!restartedStore.TryRecordAuthoritativeResolution(
                Sr5CareerKnowledgeSkillCheckpointCas.From(applying),
                notApplied,
                out _,
                out string releaseBlocker)
            && releaseBlocker.Contains("domain outcome is durable", StringComparison.OrdinalIgnoreCase),
            "Interrupted owner release did not report the already-durable Knowledge outcome.");
        Check(!string.IsNullOrWhiteSpace(ownerBackend.Payload),
            "Interrupted release silently discarded the shared owner.");

        Sr5CareerMutationOwnerStore reconciledOwners = new(ownerBackend);
        Sr5CareerKnowledgeSkillCheckpointStore reconciledStore = new(
            checkpointBackend,
            authority,
            reconciledOwners);
        Check(reconciledStore.TryRead(
            out Sr5CareerKnowledgeSkillCheckpoint resolved,
            out blocker), blocker);
        Check(resolved.Phase == Sr5CareerCheckpointPhase.Reviewed && resolved.Version == 3,
            "Authoritative NotApplied journal did not survive interrupted owner release.");
        Check(string.IsNullOrWhiteSpace(ownerBackend.Payload),
            "Restart reconciliation did not retire the exact resolved Knowledge owner.");
        Check(reconciledOwners.TryBegin(
            otherLane,
            () => new Sr5CareerMutationBeginResult(true, false, string.Empty),
            out blocker), blocker);
        Check(reconciledOwners.TryComplete(
            otherLane,
            () => (true, string.Empty),
            out blocker), blocker);
    }

    private static void LegacyApplyingWithoutSharedOwnerFailsClosed()
    {
        Sr5CareerKnowledgeSkillCheckpoint applying =
            Sr5CareerKnowledgeSkillCheckpoint.FromDraft(Draft(Quote(sourceBacked: true))) with
            {
                Version = 2,
                Phase = Sr5CareerCheckpointPhase.Applying
            };
        MemoryBackend checkpointBackend = new()
        {
            Payload = JsonSerializer.Serialize(applying)
        };
        Sr5CareerKnowledgeSkillCheckpointStore store = new(
            checkpointBackend,
            new MutableAuthority(OwnerId),
            new Sr5CareerMutationOwnerStore(new MemoryBackend()));
        bool failedClosed = false;
        try
        {
            store.AcquireDurableApplyingLeaseAsync(applying, CancellationToken.None)
                .GetAwaiter().GetResult().Dispose();
        }
        catch (InvalidOperationException)
        {
            failedClosed = true;
        }
        Check(failedClosed,
            "A legacy Knowledge Applying checkpoint without a shared owner was replayable.");
        Check(checkpointBackend.Payload == JsonSerializer.Serialize(applying),
            "Legacy Applying checkpoint was silently changed or cleared.");
    }

    private static void MalformedSharedOwnerRemainsReplayBlocking()
    {
        Sr5CareerKnowledgeSkillCheckpoint reviewed =
            Sr5CareerKnowledgeSkillCheckpoint.FromDraft(Draft(Quote(sourceBacked: true)));
        MemoryBackend checkpointBackend = new();
        MemoryBackend ownerBackend = new() { Payload = "{not-json" };
        Sr5CareerKnowledgeSkillCheckpointStore store = new(
            checkpointBackend,
            new MutableAuthority(OwnerId),
            new Sr5CareerMutationOwnerStore(ownerBackend));
        Check(store.TryCreate(reviewed, out Sr5CareerKnowledgeSkillCheckpoint stored, out string blocker), blocker);
        Check(!store.TryBeginApply(
                Sr5CareerKnowledgeSkillCheckpointCas.From(stored),
                out _,
                out blocker)
            && blocker.Contains("replay-blocking", StringComparison.OrdinalIgnoreCase),
            "Malformed shared owner did not block Knowledge apply.");
        Check(ownerBackend.Payload == "{not-json",
            "Malformed shared owner was silently deleted.");
        Check(checkpointBackend.Payload == JsonSerializer.Serialize(stored),
            "Malformed shared owner changed the Reviewed Knowledge journal.");
    }

    private static void RecoveryDistinguishesAppliedNotAppliedAndUnknown()
    {
        CharacterCareerKnowledgeSkillAdvanceQuote quote = Quote(sourceBacked: true);
        Sr5CareerKnowledgeSkillDraft draft = Draft(quote);
        Sr5CareerKnowledgeSkillCheckpoint applying = Sr5CareerKnowledgeSkillCheckpoint.FromDraft(draft) with
        {
            Version = 2,
            Phase = Sr5CareerCheckpointPhase.Applying
        };
        CharacterCareerKnowledgeSkillAdvanceReceipt receipt = Receipt(draft);

        Sr5CareerKnowledgeSkillRecoveryResolution applied = Sr5CareerKnowledgeSkillCoordinator.Resolve(
            applying,
            Binding(42),
            Editor(42, [Quote(sourceBacked: true, rating: 4, karmaPoints: 3, availableKarma: 46,
                rawCharacterState: "runner-after")], [receipt]));
        Check(applied.Status == Sr5CareerKnowledgeSkillRecoveryStatus.AppliedVerified,
            "Exact post-save receipt was not recognized.");

        Sr5CareerKnowledgeSkillRecoveryResolution notApplied = Sr5CareerKnowledgeSkillCoordinator.Resolve(
            applying,
            Binding(41),
            Editor(41, [quote]));
        Check(notApplied.Status == Sr5CareerKnowledgeSkillRecoveryStatus.NotAppliedVerified,
            "Exact unchanged quote was not recognized.");

        Sr5CareerKnowledgeSkillRecoveryResolution unknown = Sr5CareerKnowledgeSkillCoordinator.Resolve(
            applying,
            Binding(42),
            Editor(42, [Quote(sourceBacked: true, rating: 4, karmaPoints: 3, availableKarma: 46,
                rawCharacterState: "runner-after")]));
        Check(unknown.Status == Sr5CareerKnowledgeSkillRecoveryStatus.OutcomeUnknown,
            "Missing receipt at the advanced revision did not fail closed.");
    }

    private static void LaterRecoveryPreservesOriginalReceiptAndCas()
    {
        foreach (var (skillType, phase) in RecoveryCases())
        {
            var (checkpoint, journal, owners) = PendingCheckpoint(skillType, phase);
            var draft = checkpoint.Draft;
            var receipt = Receipt(draft);
            var binding = Binding(43);
            var laterQuote = Quote(sourceBacked: true, skillType: skillType, rating: 4,
                karmaPoints: 3, availableKarma: 19, rawCharacterState: "runner-after-unrelated-edit");
            Check(laterQuote.AvailableKarma != receipt.CharacterKarmaAfter,
                "The fixture must exercise a subsequent change to Karma.");
            var editor = Editor(43, [laterQuote], [receipt]);
            var owner = new MutableAuthority(OwnerId);
            var authority = new Sr5CareerKnowledgeSkillLiveCheckpointAuthority(owner, editor, () => binding);
            if (phase == Sr5CareerCheckpointPhase.Applied)
                Check(authority.MayReconcileResolved(checkpoint),
                    "A fresh exact later receipt could not reconcile an already Applied journal.");
            var store = Reopen(journal, owners, authority);
            var presenter = new RecoveryPresenter(() => binding, editor);
            var coordinator = new Sr5CareerKnowledgeSkillCoordinator(presenter, authority);
            var resolution = coordinator.ResolveAsync(checkpoint).GetAwaiter().GetResult();
            Check(resolution.Status == Sr5CareerKnowledgeSkillRecoveryStatus.AppliedVerified
                && resolution.Receipt == receipt,
                "A later saved edit did not recover the exact original Core receipt.");
            string pending = journal.Payload;
            bool replayRefused = false;
            try
            {
                coordinator.ApplyAsync(draft, checkpoint, store).GetAwaiter().GetResult();
            }
            catch (InvalidOperationException)
            {
                replayRefused = true;
            }
            Check(replayRefused && presenter.ApplyCalls == 0 && journal.Payload == pending,
                "A later recovery context allowed the original purchase to be reapplied.");

            foreach (long staleRevision in new long[] { 41, 42 })
            {
                var stale = new Sr5CareerKnowledgeSkillLiveCheckpointAuthority(owner,
                    Editor(staleRevision, [draft.Quote], [receipt]), () => binding);
                Check(!stale.OwnsCurrentRunner(checkpoint), "A stale page owned later recovery.");
                var staleStore = Reopen(journal, owners, stale);
                Check(!staleStore.TryRecordAuthoritativeResolution(
                    Sr5CareerKnowledgeSkillCheckpointCas.From(checkpoint), resolution, out _, out _),
                    "A stale page recorded a later outcome.");
                Check(!staleStore.TryDeleteApplied(
                    Sr5CareerKnowledgeSkillCheckpointCas.From(checkpoint), receipt, out _),
                    "A stale page acknowledged a later receipt.");
            }

            var expected = Sr5CareerKnowledgeSkillCheckpointCas.From(checkpoint);
            Check(!store.TryRecordAuthoritativeResolution(expected with { Version = expected.Version + 1 },
                resolution, out _, out _), "Later recovery bypassed the exact checkpoint CAS.");
            if (phase == Sr5CareerCheckpointPhase.Applying)
            {
                Check(store.TryRecordAuthoritativeResolution(expected, resolution, out checkpoint, out var blocker), blocker);
                Check(checkpoint.Version == expected.Version + 1,
                    "Later recovery did not advance Applying exactly once.");
                Check(!store.TryRecordAuthoritativeResolution(expected, resolution, out _, out _),
                    "A recovered Applying resolution was consumed twice.");
            }
            Check(checkpoint.Phase == Sr5CareerCheckpointPhase.Applied
                && JsonSerializer.Serialize(checkpoint.Draft) == JsonSerializer.Serialize(draft)
                && checkpoint.Draft.ExpectedContentRevision + 1 == 42
                && resolution.Receipt!.TransactionId == draft.Plan.ExpenseId
                && resolution.Receipt.CharacterKarmaAfter == draft.Plan.SavedCharacterKarma,
                "Recovery rewrote the original R+1 identity, draft or Karma.");
            Check(!store.TryBeginApply(Sr5CareerKnowledgeSkillCheckpointCas.From(checkpoint), out _, out _),
                "A recovered operation became replayable.");
            Check(string.IsNullOrEmpty(owners.Payload), "The exact resolved mutation owner was not released.");

            expected = Sr5CareerKnowledgeSkillCheckpointCas.From(checkpoint);
            string retained = journal.Payload;
            bool retentionCalled = false;
            Check(!store.TryDeleteApplied(expected, receipt, out _, () =>
                { retentionCalled = true; return false; }) && retentionCalled && journal.Payload == retained,
                "Retention refusal deleted the later recovered receipt.");
            Check(!store.TryDeleteApplied(expected, receipt, out _, () =>
                { binding = Binding(44); return true; }) && journal.Payload == retained,
                "A saved edit during retention allowed a stale acknowledgement.");
            Check(!store.TryDeleteApplied(expected, receipt, out _) && journal.Payload == retained,
                "The page retained authority after a third saved edit.");
            var reopened = Reopen(journal, owners, new Sr5CareerKnowledgeSkillLiveCheckpointAuthority(
                owner, Editor(44, [laterQuote], [receipt]), () => binding));
            Check(!reopened.TryDeleteApplied(expected with { ActionId = Guid.NewGuid() }, receipt, out _)
                && journal.Payload == retained, "Acknowledgement ignored the action CAS.");
            Check(reopened.TryDeleteApplied(expected, receipt, out var failure, () => true), failure);
            Check(string.IsNullOrEmpty(journal.Payload) && presenter.ApplyCalls == 0,
                "Recovery left the receipt pending or reapplied the purchase.");
        }
    }

    private static void LaterRecoveryRefusesMissingAmbiguousAndMismatchedReceipts()
    {
        foreach (var (skillType, phase) in RecoveryCases())
        {
            var (checkpoint, journal, owners) = PendingCheckpoint(skillType, phase);
            var receipt = Receipt(checkpoint.Draft);
            var otherIdentity = Receipt(Draft(Quote(sourceBacked: false, skillType: skillType)));
            var otherRevision = Receipt(Draft(Quote(sourceBacked: true, skillType: skillType,
                rawCharacterState: "another-reviewed-revision")));
            var otherAction = Receipt(Draft(checkpoint.Draft.Quote, Guid.NewGuid()));
            CharacterCareerKnowledgeSkillAdvanceReceipt[][] refused =
            [
                [], [receipt, receipt], [receipt, otherIdentity], [otherIdentity], [otherRevision],
                [otherAction], [receipt with { CharacterKarmaAfter = receipt.CharacterKarmaAfter + 1 }]
            ];
            var staleProof = Sr5CareerKnowledgeSkillCoordinator.Resolve(checkpoint,
                Binding(42), Editor(42, [], [receipt]));
            Check(staleProof.Status == Sr5CareerKnowledgeSkillRecoveryStatus.AppliedVerified,
                "The fixture needs an authentic earlier receipt proof.");
            string journalBefore = journal.Payload;
            string ownerBefore = owners.Payload;
            foreach (var receipts in refused)
            {
                // Matching ratings and expenses do not identify the original operation.
                var editor = Editor(43, [Quote(sourceBacked: true, skillType: skillType,
                    rating: 4, karmaPoints: 3, availableKarma: 46, rawCharacterState: "runner-later")], receipts);
                var resolution = Sr5CareerKnowledgeSkillCoordinator.Resolve(checkpoint, Binding(43), editor);
                Check(resolution.Status == Sr5CareerKnowledgeSkillRecoveryStatus.OutcomeUnknown,
                    "Absent, ambiguous or mismatched later receipt resolved an operation.");
                var authority = new Sr5CareerKnowledgeSkillLiveCheckpointAuthority(
                    new MutableAuthority(OwnerId), editor, () => Binding(43));
                Check(!authority.OwnsCurrentRunner(checkpoint) && !authority.MayReconcileResolved(checkpoint),
                    "Unverified later receipts authorized acknowledgement or owner reconciliation.");
                var store = Reopen(journal, owners, authority);
                Check(store.TryRead(out _, out var blocker), blocker);
                Check(!store.TryRecordAuthoritativeResolution(Sr5CareerKnowledgeSkillCheckpointCas.From(checkpoint),
                    staleProof, out _, out _), "An earlier proof bypassed the current receipt projection.");
                Check(!store.TryDeleteApplied(Sr5CareerKnowledgeSkillCheckpointCas.From(checkpoint), receipt, out _),
                    "A supplied original receipt bypassed the missing or ambiguous current projection.");
                Check(journal.Payload == journalBefore && owners.Payload == ownerBefore,
                    "Refused later recovery changed the checkpoint or shared mutation owner.");
            }
        }
    }

    private static void LaterRecoveryRequiresFreshCleanOwnerAndSession()
    {
        foreach (var (skillType, phase) in RecoveryCases())
        {
            var (checkpoint, journal, owners) = PendingCheckpoint(skillType, phase);
            var receipt = Receipt(checkpoint.Draft);
            var binding = Binding(43);
            var editor = Editor(43, [], [receipt]);
            var session = new RunnerSessionCoordinator();
            session.State.DisplayOwnerContext = new object();
            session.State.Session = (new object(), true);
            var owner = new MutableAuthority(OwnerId);
            var authority = new Sr5CareerKnowledgeSkillLiveCheckpointAuthority(owner, editor, () => binding, session);
            var store = Reopen(journal, owners, authority);
            var proof = Sr5CareerKnowledgeSkillCoordinator.Resolve(checkpoint, binding, editor);
            var wrongEditor = editor with { WorkspaceId = new CharacterWorkspaceId("runner-other") };
            Check(Sr5CareerKnowledgeSkillCoordinator.Resolve(checkpoint, binding, wrongEditor).Status
                == Sr5CareerKnowledgeSkillRecoveryStatus.OutcomeUnknown,
                "Another runner's projection resolved the original operation.");
            var wrongDraft = checkpoint with { Draft = checkpoint.Draft with { ExpectedContentRevision = 42 } };
            Check(!authority.OwnsCurrentRunner(wrongDraft), "A changed draft retained recovery authority.");
            string journalBefore = journal.Payload;
            string ownerBefore = owners.Payload;
            void Refuses(string reason)
            {
                Check(!authority.OwnsCurrentRunner(checkpoint) && !authority.MayReconcileResolved(checkpoint), reason);
                Check(!store.TryRecordAuthoritativeResolution(Sr5CareerKnowledgeSkillCheckpointCas.From(checkpoint),
                    proof, out _, out _), reason);
                Check(!store.TryDeleteApplied(Sr5CareerKnowledgeSkillCheckpointCas.From(checkpoint), receipt, out _), reason);
                Check(journal.Payload == journalBefore && owners.Payload == ownerBefore, reason);
            }

            foreach (var invalid in new[]
            {
                binding with { IsDirty = true }, binding with { SavedRevision = 42 },
                binding with { Error = "save failed" }, binding with { ContentRevision = 44, SavedRevision = 44 },
                binding with { WorkspaceId = new CharacterWorkspaceId("runner-other") },
                binding with { Created = false }, binding with { GameEdition = "sr6" }
            })
            {
                binding = invalid;
                Refuses("A stale, dirty, unsaved or wrong runner authorized later recovery.");
            }
            binding = Binding(43);
            owner.CurrentOwnerId = Guid.NewGuid();
            Refuses("A changed local owner authorized later recovery.");
            owner.CurrentOwnerId = OwnerId;
            session.State.ConflictState = new object();
            Refuses("An account conflict authorized later recovery.");
            session.State.ConflictState = null;
            var displayOwner = session.State.DisplayOwnerContext;
            session.State.DisplayOwnerContext = new object();
            Refuses("A changed display owner authorized later recovery.");
            session.State.DisplayOwnerContext = displayOwner;

            // Expiration during the authoritative load must not mint a usable outcome.
            var presenter = new RecoveryPresenter(() => binding, editor)
            {
                OnLoad = () => session.State.Session = (new object(), true)
            };
            var resolution = new Sr5CareerKnowledgeSkillCoordinator(presenter, authority)
                .ResolveAsync(checkpoint).GetAwaiter().GetResult();
            Check(resolution.Status == Sr5CareerKnowledgeSkillRecoveryStatus.OutcomeUnknown && presenter.ApplyCalls == 0,
                "An expired session produced a recovery proof or replayed the action.");
            Refuses("An expired session authorized later recovery or acknowledgement.");
        }
    }

    private static void OriginalRevisionStillRequiresTheExactUnchangedQuote()
    {
        foreach (string skillType in new[] { "Academic", "Language" })
        {
            var (checkpoint, journal, owners) = PendingCheckpoint(skillType, Sr5CareerCheckpointPhase.Applying);
            var quote = checkpoint.Draft.Quote;
            var exact = Sr5CareerKnowledgeSkillCoordinator.Resolve(checkpoint, Binding(41), Editor(41, [quote]));
            Check(exact.Status == Sr5CareerKnowledgeSkillRecoveryStatus.NotAppliedVerified,
                "The exact unchanged original revision lost not-applied recovery.");
            foreach (var changed in new[]
            {
                Quote(sourceBacked: true, skillType: skillType, availableKarma: 49),
                Quote(sourceBacked: true, skillType: skillType, rawCharacterState: "changed-at-original-revision"),
                Quote(sourceBacked: false, skillType: skillType)
            })
            {
                var unknown = Sr5CareerKnowledgeSkillCoordinator.Resolve(checkpoint, Binding(41), Editor(41, [changed]));
                Check(unknown.Status == Sr5CareerKnowledgeSkillRecoveryStatus.OutcomeUnknown,
                    "A changed original quote was treated as an unchanged action.");
            }
            var later = Sr5CareerKnowledgeSkillCoordinator.Resolve(checkpoint, Binding(43), Editor(43, [quote]));
            Check(later.Status == Sr5CareerKnowledgeSkillRecoveryStatus.OutcomeUnknown,
                "Receipt absence at R+2 was treated as not applied.");
            Check(!string.IsNullOrEmpty(journal.Payload) && !string.IsNullOrEmpty(owners.Payload),
                "Outcome lookup removed the original Applying checkpoint or owner.");
        }
    }

    private static IEnumerable<(string SkillType, Sr5CareerCheckpointPhase Phase)> RecoveryCases()
    {
        foreach (string skillType in new[] { "Academic", "Language" })
        foreach (var phase in new[] { Sr5CareerCheckpointPhase.Applying, Sr5CareerCheckpointPhase.Applied })
            yield return (skillType, phase);
    }

    private static (Sr5CareerKnowledgeSkillCheckpoint Checkpoint, MemoryBackend Journal, MemoryBackend Owners)
        PendingCheckpoint(string skillType, Sr5CareerCheckpointPhase phase)
    {
        var draft = Draft(Quote(sourceBacked: true, skillType: skillType));
        var journal = new MemoryBackend();
        var owners = new MemoryBackend();
        var binding = Binding(41);
        var authority = new Sr5CareerKnowledgeSkillLiveCheckpointAuthority(
            new MutableAuthority(OwnerId), Editor(41, [draft.Quote]), () => binding);
        var store = Reopen(journal, owners, authority);
        Check(store.TryCreate(Sr5CareerKnowledgeSkillCheckpoint.FromDraft(draft), out var reviewed, out var blocker), blocker);
        Check(store.TryBeginApply(Sr5CareerKnowledgeSkillCheckpointCas.From(reviewed), out var checkpoint, out blocker), blocker);
        if (phase == Sr5CareerCheckpointPhase.Applied)
        {
            binding = Binding(42);
            var resolution = Sr5CareerKnowledgeSkillCoordinator.Resolve(checkpoint, binding, Editor(42, [], [Receipt(draft)]));
            Check(store.TryRecordAuthoritativeResolution(Sr5CareerKnowledgeSkillCheckpointCas.From(checkpoint),
                resolution, out var applied, out blocker), blocker);
            checkpoint = applied;
        }
        return (checkpoint, journal, owners);
    }

    private static Sr5CareerKnowledgeSkillCheckpointStore Reopen(MemoryBackend journal, MemoryBackend owners,
        ISr5CareerKnowledgeSkillCheckpointAuthority authority)
        => new(journal, authority, new Sr5CareerMutationOwnerStore(owners));

    private static void MalformedCheckpointRemainsReplayBlocking()
    {
        MemoryBackend backend = new() { Payload = "{not-json" };
        MutableAuthority authority = new(OwnerId);
        Sr5CareerKnowledgeSkillCheckpointStore store = new(backend, authority);
        Check(!store.TryRead(out _, out string blocker), "Malformed checkpoint parsed successfully.");
        Check(blocker.Contains("replay-blocking", StringComparison.Ordinal),
            "Malformed payload was not described as replay-blocking.");
        Check(backend.Read() == "{not-json", "Malformed durable payload was silently cleared.");
    }

    private static CharacterCareerKnowledgeSkillAdvanceQuote Quote(
        bool sourceBacked,
        string skillType = "Academic",
        bool nativeLanguage = false,
        int rating = 3,
        int karmaPoints = 2,
        int availableKarma = 50,
        string rawCharacterState = "runner-before",
        int improvementCost = 1)
    {
        CharacterCareerKnowledgeSkillAdvanceInput input = new(
            new CharacterCareerKnowledgeSkillIdentity(SkillId, sourceBacked ? SourceId : null),
            Created: true,
            CharacterCareerKnowledgeSkillAdvanceRules.RulesetId,
            IsKnowledgeSkill: true,
            AllowUpgrade: true,
            IsNativeLanguage: nativeLanguage,
            Name: skillType == "Language" ? "Sperethiel" : "Matrix Security",
            SkillType: skillType,
            SkillCategory: skillType == "Language" ? "Language" : "Academic",
            DictionaryKey: skillType == "Language" ? "Sperethiel" : "Matrix Security",
            BasePoints: 1,
            KarmaPoints: karmaPoints,
            TotalBaseRating: rating,
            RatingMaximum: 12,
            AvailableKarma: availableKarma,
            new CharacterCareerKnowledgeSkillAdvanceSettings(
                KarmaNewKnowledgeSkill: 2,
                KarmaImproveKnowledgeSkill: improvementCost),
            Array.Empty<CharacterCareerKnowledgeSkillKarmaModifier>(),
            RawCharacterState: rawCharacterState,
            RawSourceState: sourceBacked ? "source-backed-skill" : "custom-skill",
            RawRuleState: "sr5-knowledge-settings");
        Check(CharacterCareerKnowledgeSkillAdvanceRules.TryCreateQuote(input, out CharacterCareerKnowledgeSkillAdvanceQuote quote),
            "Core refused the test Knowledge/Language input.");
        return quote;
    }

    private static Sr5CareerKnowledgeSkillDraft Draft(CharacterCareerKnowledgeSkillAdvanceQuote quote, Guid? actionId = null)
    {
        Check(Sr5CareerKnowledgeSkillDraft.TryCreate(
            Editor(41, [quote]), quote, OwnerId, actionId ?? ActionId, ExpenseDate,
            out Sr5CareerKnowledgeSkillDraft draft, out string blocker), blocker);
        return draft;
    }

    private static CharacterCareerKnowledgeSkillAdvanceReceipt Receipt(Sr5CareerKnowledgeSkillDraft draft)
    {
        Check(CharacterCareerKnowledgeSkillAdvanceRules.TryCreateReceipt(
            draft.Plan.ExpenseId,
            draft.Quote,
            draft.Plan,
            draft.Plan.SavedSkillKarmaPoints,
            draft.Plan.SavedCharacterKarma,
            expenseExistsExactlyOnce: true,
            out CharacterCareerKnowledgeSkillAdvanceReceipt receipt),
            "Core refused the exact observed receipt.");
        return receipt;
    }

    private static CareerKnowledgeSkillAdvanceEditorState Editor(
        long revision,
        IReadOnlyList<CharacterCareerKnowledgeSkillAdvanceQuote> skills,
        IReadOnlyList<CharacterCareerKnowledgeSkillAdvanceReceipt>? receipts = null)
        => new(WorkspaceId, revision, skills, 0, receipts ?? [], 0);

    private static Sr5CareerRunnerBinding Binding(long revision)
        => new(true, "sr5", WorkspaceId, revision, revision, false, null);

    private static void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(message) ? "Assertion failed." : message);
        }
    }

    private sealed class RecoveryPresenter(Func<Sr5CareerRunnerBinding> binding,
        CareerKnowledgeSkillAdvanceEditorState editor) : ISr5CareerKnowledgeSkillPresenter
    {
        public Sr5CareerRunnerBinding Binding => binding();
        public int ApplyCalls { get; private set; }
        public Action? OnLoad { get; init; }
        public Task<CareerKnowledgeSkillAdvanceEditorState?> LoadKnowledgeSkillsAsync(CancellationToken cancellationToken)
        {
            OnLoad?.Invoke();
            return Task.FromResult<CareerKnowledgeSkillAdvanceEditorState?>(editor);
        }
        public Task<bool> ApplyAndSaveAsync(CareerKnowledgeSkillAdvanceRequest request, CancellationToken cancellationToken)
        {
            ApplyCalls++;
            throw new InvalidOperationException("Receipt recovery must never apply a purchase.");
        }
    }

    private sealed class MemoryBackend : ISr5CareerCheckpointBackend
    {
        public string Payload { get; set; } = string.Empty;
        public bool FailNextRemove { get; set; }
        public string Read() => Payload;
        public void Write(string payload) => Payload = payload;
        public void Remove()
        {
            if (FailNextRemove)
            {
                FailNextRemove = false;
                throw new IOException("simulated interrupted durable owner release");
            }
            Payload = string.Empty;
        }
    }

    private sealed class MutableAuthority(Guid currentOwnerId) : ISr5CareerKnowledgeSkillCheckpointAuthority
    {
        public Guid CurrentOwnerId { get; set; } = currentOwnerId;
        public Sr5CareerKnowledgeSkillRecoveryStatus? AllowedResolution { get; set; }

        public bool MayReconcileResolved(Sr5CareerKnowledgeSkillCheckpoint checkpoint)
            => OwnsCurrentRunner(checkpoint);

        public bool OwnsReviewed(Sr5CareerKnowledgeSkillCheckpoint checkpoint)
            => checkpoint.Draft.OwnerId == CurrentOwnerId
                && checkpoint.Phase == Sr5CareerCheckpointPhase.Reviewed;

        public bool OwnsCurrentRunner(Sr5CareerKnowledgeSkillCheckpoint checkpoint)
            => checkpoint.Draft.OwnerId == CurrentOwnerId
                && checkpoint.Phase is Sr5CareerCheckpointPhase.Reviewed
                    or Sr5CareerCheckpointPhase.Applying
                    or Sr5CareerCheckpointPhase.Applied;

        public bool OwnsResolution(
            Sr5CareerKnowledgeSkillCheckpoint checkpoint,
            Sr5CareerKnowledgeSkillRecoveryStatus status)
            => checkpoint.Draft.OwnerId == CurrentOwnerId
                && checkpoint.Phase == Sr5CareerCheckpointPhase.Applying
                && AllowedResolution == status;
    }
}
