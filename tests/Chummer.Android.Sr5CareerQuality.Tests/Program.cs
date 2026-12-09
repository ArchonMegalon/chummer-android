using Chummer.Android.Native;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;
using Chummer.Presentation;
using Chummer.Presentation.Overview;

namespace Chummer.Android.Sr5CareerQuality.Tests;

internal static partial class Program
{
    private const string CoreOwner = "local-single-user";
    private static readonly Guid OwnerId = Sr5CareerQualityDraft.CheckpointOwnerId(CoreOwner);
    private static readonly string CoreRuntime = new('a', 64);
    private static readonly string CoreContent = new('b', 64);
    private static readonly Guid InternalId = Guid.Parse("bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb");
    private static readonly Guid SourceId = Guid.Parse("cccccccc-cccc-4ccc-8ccc-cccccccccccc");
    private static readonly CharacterWorkspaceId WorkspaceId = new("quality-workspace");

    public static async Task Main(string[] args)
    {
#if DURABILITY_MODEL
        if (args.Length != 0) { UiPump.Run(() => CheckDurabilityAsync(args)); return; }
#endif
        await ExactReviewBindsAllAuthorityAsync();
        await OwnerScopeAndCoreAuthorityRemainDistinctAsync();
        await AtomicApplyAndRestartRecoveryNeverReplayAsync();
        await UnknownTransportOutcomesResolveWithoutRetryAsync();
        await UnsupportedAmbiguousAndDriftedAuthorityFailsClosedAsync();
        await CompensatingCorrectionRestoresAndRetiresAsync();
        await CorrectionResponseDoesNotReviveRetiredOwnerAsync();
        await LostCorrectionResponseRecoversWithoutReplayAsync();
        await RegisteredTypedPersistenceSeamFailsClosedOnAuthorityDriftAsync();
        await DurableQualityOwnerSurvivesRestartAndReconcilesResolvedJournalAsync();
        MalformedSchemaAndCasConflictsRemainReplayLocks();
        Console.WriteLine("PASS: 11 SR5 Career quality phone authority behavior groups");
    }

    private static async Task ExactReviewBindsAllAuthorityAsync()
    {
        FakeAtomicWorkspace workspace = new();
        TestPresenter presenter = new(workspace);
        OwnerAuthority owner = new();
        Sr5CareerQualityCoordinator coordinator = new(presenter, owner);
        CareerQualityEditorState editor = await coordinator.PrepareAsync()
            ?? throw new InvalidOperationException("editor unavailable");
        CharacterCareerQualityQuote quote = editor.Quotes.Single();
        Guid transactionId = Guid.Parse("10000000-0000-4000-8000-000000000001");
        Sr5CareerQualityDraft draft = await coordinator.ReviewAsync(
            editor,
            quote,
            transactionId,
            new DateTime(2026, 8, 25, 20, 45, 12));

        Require(draft.IsExact(), "reviewed draft must be exact");
        Require(draft.OwnerId == OwnerId, "typed owner");
        Require(draft.Review.Quote.Identity == new CharacterCareerQualityIdentity(InternalId, SourceId), "typed InternalId/SourceId");
        Require(draft.Review.Quote.Authority.GmAllows, "GM legality");
        Require(draft.Review.Quote.Authority.Effects.IsExact, "effect exactness");
        Require(draft.Review.Quote.Authority.Effects.UnsupportedFamilies.Count == 0, "no unsupported effects");
        Require(draft.Review.Quote.Definition.SourceEnabled, "source enabled");
        Require(draft.ExpectedWorkspaceRevision == 41 && draft.ExpectedSavedRevision == 41, "both revisions");
        Require(draft.RuntimeAuthority.ContentDigest == Sr5CareerQualityRuntimeAuthority.CurrentContentDigest, "content digest");
        Require(draft.RuntimeAuthority.RuntimeDigest == Sr5CareerQualityRuntimeAuthority.CurrentRuntimeDigest, "runtime digest");
        // A valid hash cannot authorize an older engine or a content checkout
        // substituted for the runtime, even when the packaged data is unchanged.
        foreach ((string core, string presentation) in new[]
        {
            ("880e5df8ace981e9a60264d835329dd32f54a158", "399cc0b4e0b70f678ebeb6a2fcc9d0e0659bf61d"),
            ("976619868661166a151cefc986951f169e139044", Sr5CareerQualityRuntimeAuthority.CurrentPresentationRevision)
        })
        {
            Sr5CareerQualityRuntimeAuthority stale = draft.RuntimeAuthority with
            {
                CoreRevision = core,
                PresentationRevision = presentation
            };
            stale = stale with
            {
                RuntimeDigest = Sr5CareerQualityRuntimeAuthority.ComputeRuntimeDigest(
                    stale.ContractName, stale.CoreRevision,
                    stale.PresentationRevision, stale.ContentDigest)
            };
            Require(!stale.IsCurrent(), "Self-consistent stale runtime authority must be rejected.");
            Require(!(draft with { RuntimeAuthority = stale }).IsExact(),
                "A rehashed stale generation must not authorize a reviewed mutation.");
        }

        Require(draft.ActionPlan.IdempotencyKey.Length == 64, "idempotency digest");
        Require(draft.ActionPlan.DomainIdentity.Contains(InternalId.ToString("D"), StringComparison.Ordinal), "identity in action");
        Require(draft.ActionPlan.DomainIdentity.Contains(SourceId.ToString("D"), StringComparison.Ordinal), "source identity in action");

        MemoryBackend backend = new();
        Sr5CareerQualityLiveCheckpointAuthority authority = new(owner, editor, () => presenter.Binding);
        Sr5CareerQualityCheckpointStore store = new(backend, authority);
        Sr5CareerQualityCheckpoint checkpoint = Sr5CareerQualityCheckpoint.FromDraft(draft);
        Require(store.TryCreate(checkpoint, out Sr5CareerQualityCheckpoint stored, out string blocker), blocker);
        Require(stored.IsStructurallyValid(), "checkpoint exact");
        Require(backend.Payload.Length > 0, "durable checkpoint payload");
    }

    private static async Task AtomicApplyAndRestartRecoveryNeverReplayAsync()
    {
        Fixture fixture = await Fixture.CreateAsync("20000000-0000-4000-8000-000000000002");
        Require(fixture.Store.TryBeginApply(
            Sr5CareerQualityCheckpointCas.From(fixture.Checkpoint),
            out Sr5CareerQualityCheckpoint applying,
            out string blocker), blocker);
        Sr5CareerQualityApplyResult result = await fixture.Coordinator.ApplyAsync(
            fixture.Draft,
            applying,
            fixture.Store);
        Require(result.Status == Sr5CareerQualityApplyStatus.Applied, result.Message);
        Require(result.Receipt is not null, "receipt required");
        Require(fixture.Workspace.CommitCount == 1, "single atomic commit");
        Require(fixture.Presenter.Binding.ContentRevision == 42, "target workspace revision");
        Require(fixture.Presenter.Binding.SavedRevision == 42, "target saved revision");
        Require(Sr5CareerQualityCoordinator.ReceiptMatchesDraft(fixture.Draft, result.Receipt!), "receipt binding");
        Require(fixture.Store.TryRecordAuthoritativeResolution(
            Sr5CareerQualityCheckpointCas.From(applying),
            result.Resolution,
            out Sr5CareerQualityCheckpoint applied,
            out blocker), blocker);

        Sr5CareerQualityLiveCheckpointAuthority restartedAuthority = new(
            fixture.Owner,
            fixture.Editor,
            () => fixture.Presenter.Binding);
        Sr5CareerQualityCheckpointStore restartedStore = new(fixture.Backend, restartedAuthority);
        Require(restartedStore.TryRead(out Sr5CareerQualityCheckpoint recovered, out blocker), blocker);
        Require(recovered.Phase == Sr5CareerCheckpointPhase.Applied, "applied phase survives restart");
        Sr5CareerQualityRecoveryResolution resolution = await fixture.Coordinator.ResolveAsync(recovered);
        Require(resolution.Status == Sr5CareerQualityRecoveryStatus.AppliedVerified, resolution.Message);
        Require(resolution.Receipt?.TransactionId == fixture.Draft.TransactionId, "recovered exact receipt");
        Require(fixture.Workspace.CommitCount == 1, "restart lookup never replays mutation");
        Require(applied.Version == recovered.Version, "exact persisted CAS version");
    }

    private static async Task UnknownTransportOutcomesResolveWithoutRetryAsync()
    {
        Fixture committed = await Fixture.CreateAsync("30000000-0000-4000-8000-000000000003");
        committed.Presenter.ThrowAfterCommit = true;
        Require(committed.Store.TryBeginApply(
            Sr5CareerQualityCheckpointCas.From(committed.Checkpoint),
            out Sr5CareerQualityCheckpoint applying,
            out string blocker), blocker);
        Sr5CareerQualityApplyResult committedResult = await committed.Coordinator.ApplyAsync(
            committed.Draft,
            applying,
            committed.Store);
        Require(committedResult.Status == Sr5CareerQualityApplyStatus.Applied, "commit-then-transport-failure must recover applied");
        Require(committed.Workspace.CommitCount == 1, "commit-then-failure no retry");

        Fixture rejected = await Fixture.CreateAsync("30000000-0000-4000-8000-000000000004");
        rejected.Presenter.ThrowBeforeCommit = true;
        Require(rejected.Store.TryBeginApply(
            Sr5CareerQualityCheckpointCas.From(rejected.Checkpoint),
            out applying,
            out blocker), blocker);
        Sr5CareerQualityApplyResult rejectedResult = await rejected.Coordinator.ApplyAsync(
            rejected.Draft,
            applying,
            rejected.Store);
        Require(rejectedResult.Status == Sr5CareerQualityApplyStatus.RejectedBeforeMutation, "pre-commit failure must prove not applied");
        Require(rejected.Workspace.CommitCount == 0, "pre-commit failure no mutation");
    }

    private static async Task UnsupportedAmbiguousAndDriftedAuthorityFailsClosedAsync()
    {
        FakeAtomicWorkspace unsupported = new();
        unsupported.SetCandidate(unsupported.Candidate with
        {
            Effects = unsupported.Candidate.Effects with
            {
                UnsupportedFamilies = [CharacterCareerQualityEffectFamily.ChoiceSelection]
            }
        });
        CareerQualityEditorState unsupportedEditor =
            await new Sr5CareerQualityCoordinator(new TestPresenter(unsupported), new OwnerAuthority()).PrepareAsync()
            ?? throw new InvalidOperationException();
        CharacterCareerQualityQuote unsupportedQuote = unsupportedEditor.Quotes.Single();
        Require(!unsupportedQuote.CanApply, "unsupported effect blocked");
        Require(unsupportedQuote.Blocker == CharacterCareerQualityBlocker.UnsupportedEffectFamily, "unsupported effect blocker");

        FakeAtomicWorkspace gmRestricted = new();
        gmRestricted.SetCandidate(gmRestricted.Candidate with { GmAllows = false });
        CharacterCareerQualityQuote gmQuote = (await new Sr5CareerQualityCoordinator(
            new TestPresenter(gmRestricted),
            new OwnerAuthority()).PrepareAsync())!.Quotes.Single();
        Require(gmQuote.Blocker == CharacterCareerQualityBlocker.GmRestricted, "GM restriction blocker");

        FakeAtomicWorkspace ambiguous = new() { DuplicateCandidate = true };
        await RequireThrowsAsync<InvalidOperationException>(
            async () => _ = await new Sr5CareerQualityCoordinator(
                new TestPresenter(ambiguous),
                new OwnerAuthority()).PrepareAsync(),
            "ambiguous duplicate candidates must close entire lane");

        FakeAtomicWorkspace runtimeDrift = new();
        Sr5CareerQualityCoordinator runtimeCoordinator = new(new TestPresenter(runtimeDrift), new OwnerAuthority());
        var originalRuntime = (await runtimeCoordinator.PrepareAsync())!;
        runtimeDrift.SetCandidate(runtimeDrift.Candidate with
        {
            Binding = runtimeDrift.Candidate.Binding with { RuntimeFingerprint = new string('d', 64) }
        });
        await RequireThrowsAsync<InvalidOperationException>(
            async () => _ = await runtimeCoordinator.ReviewAsync(originalRuntime, originalRuntime.Quotes.Single(),
                Guid.NewGuid(), DateTime.Now),
            "runtime drift after selection must fail closed");

        Fixture stale = await Fixture.CreateAsync("40000000-0000-4000-8000-000000000004");
        stale.Presenter.OverrideBinding = stale.Presenter.Binding with { ContentRevision = 42, SavedRevision = 42 };
        await RequireThrowsAsync<InvalidOperationException>(
            async () => _ = await stale.Coordinator.ReviewAsync(
                stale.Editor,
                stale.Editor.Quotes.Single(),
                Guid.NewGuid(),
                DateTime.Now),
            "revision drift must block review");
    }

    private static async Task OwnerScopeAndCoreAuthorityRemainDistinctAsync()
    {
        Fixture f = await Fixture.CreateAsync("a0000000-0000-4000-8000-000000000001");
        Require(f.Draft.Review.Draft.ExpectedOwnerId == CoreOwner, "Core owner scope must never become a device GUID.");
        Require(f.Draft.Review.Quote.Binding.RuntimeFingerprint == CoreRuntime
            && CoreRuntime != f.Draft.RuntimeAuthority.RuntimeDigest, "Core runtime and packaged app identities are separate.");
        Require(f.Draft.Review.Quote.Binding.ContentDigest == CoreContent
            && CoreContent != f.Draft.RuntimeAuthority.ContentDigest, "Source policy and packaged content identities are separate.");
        Require(!f.Checkpoint.TryResume(f.Editor with { ContentDigest = new string('c', 64) }, out _, out _),
            "A changed live Core policy must not resume an old review.");
        Require(Sr5CareerQualityCoordinator.Resolve(f.Checkpoint, f.Presenter.Binding,
            f.Editor with { RuntimeFingerprint = new string('c', 64) }).Status == Sr5CareerQualityRecoveryStatus.OutcomeUnknown,
            "A changed live Core runtime must not clear a replay fence.");
        foreach (string foreign in new[] { "install-account:other", " local-single-user ", "LOCAL-SINGLE-USER", "" })
        {
            FakeAtomicWorkspace workspace = new();
            workspace.SetCandidate(workspace.Candidate with { Binding = workspace.Candidate.Binding with { OwnerId = foreign } });
            await RequireThrowsAsync<InvalidOperationException>(async () =>
                _ = await new Sr5CareerQualityCoordinator(new TestPresenter(workspace), new OwnerAuthority()).PrepareAsync(),
                "A foreign/noncanonical Core owner must be rejected.");
        }
    }

    private static async Task CompensatingCorrectionRestoresAndRetiresAsync()
    {
        Fixture fixture = await Fixture.CreateAsync("50000000-0000-4000-8000-000000000005");
        Require(fixture.Store.TryBeginApply(
            Sr5CareerQualityCheckpointCas.From(fixture.Checkpoint),
            out Sr5CareerQualityCheckpoint applying,
            out string blocker), blocker);
        Sr5CareerQualityApplyResult result = await fixture.Coordinator.ApplyAsync(
            fixture.Draft,
            applying,
            fixture.Store);
        Require(fixture.Store.TryRecordAuthoritativeResolution(
            Sr5CareerQualityCheckpointCas.From(applying),
            result.Resolution,
            out Sr5CareerQualityCheckpoint applied,
            out blocker), blocker);
        CharacterCareerQualityReceipt receipt = result.Receipt!;
        Guid correctionId = Guid.Parse("50000000-0000-4000-8000-000000000006");
        CharacterCareerQualityCorrectionPlan correction = await fixture.Coordinator.CorrectAsync(
            applied,
            receipt,
            correctionId,
            "Test correction");
        Require(correction.CorrectionId == correctionId, "correction identity");
        Require(correction.RestoreInstances.SequenceEqual(receipt.InstancesBefore), "restored exact instances");
        Require(correction.SavedCharacterKarma == receipt.CharacterKarmaBefore, "restored Karma");
        Require(correction.RemoveExpense == receipt.CreatesExpense, "expense removal binding");
        Require(fixture.Presenter.Binding.ContentRevision == 43, "correction target workspace revision");
        Require(fixture.Presenter.Binding.SavedRevision == 43, "correction target saved revision");
        Require(fixture.Store.TryDeleteCorrected(
            Sr5CareerQualityCheckpointCas.From(applied),
            receipt,
            correction,
            out blocker), blocker);
        Require(string.IsNullOrEmpty(fixture.Backend.Payload), "corrected checkpoint retired");
        Require(fixture.Workspace.CommitCount == 1, "correction does not replay original");
        Require(fixture.Workspace.CorrectionCount == 1, "single compensation");
    }

    private static async Task CorrectionResponseDoesNotReviveRetiredOwnerAsync()
    {
        Fixture fixture = await Fixture.CreateAsync("50000000-0000-4000-8000-000000000007");
        Require(fixture.Store.TryBeginApply(Sr5CareerQualityCheckpointCas.From(fixture.Checkpoint),
            out var applying, out string blocker), blocker);
        var result = await fixture.Coordinator.ApplyAsync(fixture.Draft, applying, fixture.Store);
        Require(fixture.Store.TryRecordAuthoritativeResolution(Sr5CareerQualityCheckpointCas.From(applying),
            result.Resolution, out var applied, out blocker), blocker);
        fixture.Presenter.AfterCorrection = () => fixture.Owner.CurrentOwnerId = Guid.Empty;
        await RequireThrowsAsync<InvalidOperationException>(async () =>
            _ = await fixture.Coordinator.CorrectAsync(applied, result.Receipt!, Guid.NewGuid(), "Accidental selection"),
            "A durable correction must not be presented or retire the journal after its owner session ends.");
        Require(fixture.Workspace.CorrectionCount == 1, "The original owner's committed correction is not replayed.");
        Require(!string.IsNullOrEmpty(fixture.Backend.Payload), "Keep unresolved journal custody for its original owner.");
    }

    private static async Task LostCorrectionResponseRecoversWithoutReplayAsync()
    {
        Fixture f = await Fixture.CreateAsync("50000000-0000-4000-8000-000000000008");
        Require(f.Store.TryBeginApply(Sr5CareerQualityCheckpointCas.From(f.Checkpoint),
            out var applying, out string blocker), blocker);
        var result = await f.Coordinator.ApplyAsync(f.Draft, applying, f.Store);
        Require(f.Store.TryRecordAuthoritativeResolution(Sr5CareerQualityCheckpointCas.From(applying),
            result.Resolution, out var applied, out blocker), blocker);
        Require(await f.Coordinator.ResolveCorrectionAsync(applied) is null, "An uncorrected purchase is never retired.");
        f.Presenter.AfterCorrection = () => throw new IOException("Lost correction response");
        await RequireThrowsAsync<IOException>(async () =>
            _ = await f.Coordinator.CorrectAsync(applied, result.Receipt!, Guid.NewGuid(), "Accidental selection"),
            "The simulated lost response must remain visible.");
        string retained = System.Text.Json.JsonSerializer.Serialize(f.Workspace.Snapshot);
        var reopenedPresenter = new TestPresenter(f.Workspace);
        var reopened = new Sr5CareerQualityCoordinator(reopenedPresenter, f.Owner);
        var editor = (await reopened.PrepareAsync())!;
        var live = new Sr5CareerQualityLiveCheckpointAuthority(f.Owner, editor, () => reopenedPresenter.Binding);
        var store = new Sr5CareerQualityCheckpointStore(f.Backend, live, new Sr5CareerMutationOwnerStore(f.OwnerBackend));
        Require(store.TryRead(out var restored, out blocker), blocker);
        Require(live.OwnsCurrentRunner(restored), "Corrected target revision must admit read-only reconciliation.");
        var corrected = await reopened.ResolveCorrectionAsync(restored);
        Require(corrected is not null, "Actual retained correction must resolve after restart.");
        Require(store.TryDeleteCorrected(Sr5CareerQualityCheckpointCas.From(restored),
            corrected!.Receipt, corrected.Correction, out blocker), blocker);
        Require(f.Backend.Payload.Length == 0 && f.Workspace.CorrectionCount == 1 && f.Workspace.CommitCount == 1,
            "Read-only recovery retires only the verified journal without replay.");
        Require(retained == System.Text.Json.JsonSerializer.Serialize(f.Workspace.Snapshot), "Recovery must leave saved state unchanged.");
    }

    private static async Task RegisteredTypedPersistenceSeamFailsClosedOnAuthorityDriftAsync()
    {
        FakeAtomicWorkspace backend = new();
        CareerQualityAuthoritySnapshot initial = backend.Snapshot;
        CareerQualityEditorState state = CareerQualityWorkflow.Project(initial);
        CharacterCareerQualityQuote quote = state.Quotes.Single();
        CareerQualityDraft draft = CareerQualityWorkflow.CreateDraft(state, quote);
        CareerQualityReview review = CareerQualityWorkflow.Review(initial, draft);
        CharacterCareerQualityPlan plan = CareerQualityWorkflow.PlanConfirmation(
            initial,
            review,
            confirmed: true,
            Guid.Parse("70000000-0000-4000-8000-000000000007"),
            new DateTime(2026, 8, 26, 10, 15, 0));

        using AndroidCareerQualityAtomicWorkspace unavailable = new(new PlainClient());
        Require(await unavailable.ReadAsync(WorkspaceId, CancellationToken.None) is null,
            "a client without the typed atomic capability must be unavailable");
        Require(await unavailable.CommitAsync(plan, CancellationToken.None) is null,
            "an unsupported client must never fall back to document mutation");
        Require(backend.CommitCount == 0, "unsupported client cannot reach persistence");

        using AndroidCareerQualityAtomicWorkspace registered = new(
            new TypedPersistenceClient(backend));
        CareerQualityAuthoritySnapshot? loaded = await registered.ReadAsync(
            WorkspaceId,
            CancellationToken.None);
        Require(loaded is not null && loaded.Binding == initial.Binding,
            "registered adapter delegates the exact typed authority snapshot");

        CharacterCareerQualityPlan staleDigest = plan with
        {
            ExpectedContentDigest = new string('0', 64)
        };
        CareerQualityAtomicCommitResult? staleDigestResult = null;
        try
        {
            staleDigestResult = await registered.CommitAsync(
                staleDigest,
                CancellationToken.None);
        }
        catch (InvalidOperationException)
        {
            // A coherent-but-drifted payload must throw; an internally incoherent
            // payload may return unavailable. Both paths are fail closed.
        }
        Require(staleDigestResult is null, "content-digest drift must fail closed");
        Require(backend.CommitCount == 0, "digest drift rejected before persistence");

        backend.SetCandidate(backend.Candidate with
        {
            Binding = backend.Candidate.Binding with
            {
                WorkspaceRevision = 42,
                SavedRevision = 42
            }
        });
        await RequireThrowsAsync<InvalidOperationException>(
            async () => _ = await registered.CommitAsync(plan, CancellationToken.None),
            "workspace and saved revision drift must throw before persistence");
        Require(backend.CommitCount == 0, "revision drift rejected before persistence");

        backend.SetCandidate(backend.Candidate with { Binding = initial.Binding });
        CareerQualityAtomicCommitResult committed = await registered.CommitAsync(
                plan,
                CancellationToken.None)
            ?? throw new InvalidOperationException("typed atomic commit unavailable");
        Require(backend.CommitCount == 1, "exact plan delegated exactly once");
        Require(committed.Receipt.TransactionId == plan.TransactionId,
            "exact receipt returned through registration seam");

        CareerQualityAuthoritySnapshot correctionSnapshot = backend.Snapshot;
        CharacterCareerQualityReceipt original = committed.Receipt;
        CareerQualityCorrectionRequest correctionRequest = new(
            WorkspaceId,
            correctionSnapshot.Binding.OwnerId,
            correctionSnapshot.Binding.WorkspaceRevision,
            correctionSnapshot.Binding.SavedRevision,
            correctionSnapshot.RulesetId,
            original,
            original.ReceiptDigest,
            Confirmed: true,
            Guid.Parse("70000000-0000-4000-8000-000000000008"),
            "Registered seam correction");
        CharacterCareerQualityCorrectionPlan correction =
            CareerQualityWorkflow.PlanCorrection(correctionSnapshot, correctionRequest);
        CareerQualityAtomicCorrectionResult corrected = await registered.CorrectAsync(
                correction,
                CancellationToken.None)
            ?? throw new InvalidOperationException("typed atomic correction unavailable");
        Require(backend.CorrectionCount == 1, "exact correction delegated exactly once");
        Require(corrected.Correction.CorrectionId == correction.CorrectionId,
            "exact correction returned through registration seam");
    }

    private static async Task DurableQualityOwnerSurvivesRestartAndReconcilesResolvedJournalAsync()
    {
        Fixture fixture = await Fixture.CreateAsync("80000000-0000-4000-8000-000000000008");
        Require(fixture.Store.TryBeginApply(
            Sr5CareerQualityCheckpointCas.From(fixture.Checkpoint),
            out Sr5CareerQualityCheckpoint applying,
            out string blocker), blocker);
        Require(!string.IsNullOrWhiteSpace(fixture.OwnerBackend.Payload),
            "Quality must reserve the durable shared owner before Applying is observable.");

        Sr5CareerMutationOwnerStore restartedOwners = new(fixture.OwnerBackend);
        Sr5CareerQualityLiveCheckpointAuthority restartedAuthority = new(
            fixture.Owner,
            fixture.Editor,
            () => fixture.Presenter.Binding);
        Sr5CareerQualityCheckpointStore restartedStore = new(
            fixture.Backend,
            restartedAuthority,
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
        Require(!restartedOwners.TryBegin(
                otherLane,
                () => new Sr5CareerMutationBeginResult(true, false, string.Empty),
                out string otherLaneBlocker)
            && otherLaneBlocker.Contains("quality", StringComparison.Ordinal),
            "A restarted process must keep every other Career lane blocked by Quality.");

        using (await restartedStore.AcquireDurableApplyingLeaseAsync(
            applying,
            CancellationToken.None))
        {
            Require(true, "The restarted store must acquire only the exact Quality execution lease.");
        }
        Sr5CareerQualityRecoveryResolution resolution =
            await fixture.Coordinator.ResolveAsync(applying);
        Require(resolution.Status == Sr5CareerQualityRecoveryStatus.NotAppliedVerified,
            "A crash before mutation must resolve from fresh authority without replay.");

        fixture.OwnerBackend.FailNextRemove = true;
        Require(!restartedStore.TryRecordAuthoritativeResolution(
                Sr5CareerQualityCheckpointCas.From(applying),
                resolution,
                out _,
                out string releaseBlocker)
            && releaseBlocker.Contains("domain outcome is durable", StringComparison.OrdinalIgnoreCase),
            "An interrupted owner release must report the already-durable domain outcome.");
        Require(!string.IsNullOrWhiteSpace(fixture.OwnerBackend.Payload),
            "The unresolved shared owner must remain durable after interrupted release.");

        Sr5CareerMutationOwnerStore reconciledOwners = new(fixture.OwnerBackend);
        Sr5CareerQualityCheckpointStore reconciledStore = new(
            fixture.Backend,
            restartedAuthority,
            reconciledOwners);
        Require(reconciledStore.TryRead(out Sr5CareerQualityCheckpoint resolved, out blocker), blocker);
        Require(resolved.Phase == Sr5CareerCheckpointPhase.Reviewed && resolved.Version == 3,
            "The authoritative NotApplied journal must survive the interrupted owner release.");
        Require(string.IsNullOrWhiteSpace(fixture.OwnerBackend.Payload),
            "Restart reconciliation must retire the exact leftover resolved Quality owner.");
        Require(reconciledOwners.TryBegin(
            otherLane,
            () => new Sr5CareerMutationBeginResult(true, false, string.Empty),
            out blocker), blocker);
        Require(reconciledOwners.TryComplete(otherLane, () => (true, string.Empty), out blocker), blocker);
        Require(fixture.Workspace.CommitCount == 0,
            "Crash recovery and owner reconciliation must never replay the Quality mutation.");
    }

    private static void MalformedSchemaAndCasConflictsRemainReplayLocks()
    {
        MemoryBackend malformedBackend = new() { Payload = "{not-json" };
        Sr5CareerQualityCheckpointStore malformed = new(malformedBackend);
        Require(!malformed.TryRead(out _, out string malformedBlocker), "malformed payload rejected");
        Require(malformedBlocker.Contains("replay-blocking", StringComparison.Ordinal), "malformed remains lock");
        Require(malformedBackend.Payload == "{not-json", "malformed payload not silently deleted");

        MemoryBackend priorBackend = new() { Payload = "{\"SchemaVersion\":0}" };
        Sr5CareerQualityCheckpointStore prior = new(priorBackend);
        Require(!prior.TryRead(out _, out string priorBlocker), "prior schema rejected");
        Require(priorBlocker.Contains("replay-blocking", StringComparison.Ordinal), "prior schema remains lock");

        Fixture fixture = Fixture.CreateAsync("60000000-0000-4000-8000-000000000006")
            .GetAwaiter().GetResult();
        Sr5CareerQualityCheckpointCas wrong = Sr5CareerQualityCheckpointCas.From(fixture.Checkpoint) with
        {
            Version = 99
        };
        Require(!fixture.Store.TryBeginApply(wrong, out _, out string blocker), "wrong CAS rejected");
        Require(blocker.Contains("CAS failed", StringComparison.Ordinal), "CAS explanation");
        Require(fixture.Backend.Payload.Length > 0, "CAS failure retains exact review lock");
    }

    private static void Require(bool value, string message)
    {
        if (!value)
        {
            throw new InvalidOperationException(message);
        }
    }

    private static async Task RequireThrowsAsync<T>(Func<Task> action, string message)
        where T : Exception
    {
        try
        {
            await action();
        }
        catch (T)
        {
            return;
        }
        throw new InvalidOperationException(message);
    }

    private sealed class OwnerAuthority : ISr5CareerCheckpointOwnerAuthority
    {
        public Guid CurrentOwnerId { get; set; } = OwnerId;
    }

    private sealed class PlainClient : IChummerClient
    {
    }

    private sealed class TypedPersistenceClient : IChummerClient,
        ICareerQualityAtomicWorkspace
    {
        private readonly FakeAtomicWorkspace _workspace;

        public TypedPersistenceClient(FakeAtomicWorkspace workspace)
        {
            _workspace = workspace;
        }

        public Task<CareerQualityAuthoritySnapshot?> ReadAsync(
            CharacterWorkspaceId workspaceId,
            CancellationToken ct)
            => _workspace.ReadAsync(workspaceId, ct);

        public Task<CareerQualityAtomicCommitResult?> CommitAsync(
            CharacterCareerQualityPlan plan,
            CancellationToken ct)
            => _workspace.CommitAsync(plan, ct);

        public Task<CareerQualityAtomicCorrectionResult?> CorrectAsync(
            CharacterCareerQualityCorrectionPlan correction,
            CancellationToken ct)
            => _workspace.CorrectAsync(correction, ct);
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

    private sealed record Fixture(
        FakeAtomicWorkspace Workspace,
        TestPresenter Presenter,
        OwnerAuthority Owner,
        Sr5CareerQualityCoordinator Coordinator,
        CareerQualityEditorState Editor,
        Sr5CareerQualityDraft Draft,
        MemoryBackend Backend,
        MemoryBackend OwnerBackend,
        Sr5CareerQualityCheckpointStore Store,
        Sr5CareerQualityCheckpoint Checkpoint)
    {
        public static async Task<Fixture> CreateAsync(string transactionId)
        {
            FakeAtomicWorkspace workspace = new();
            TestPresenter presenter = new(workspace);
            OwnerAuthority owner = new();
            Sr5CareerQualityCoordinator coordinator = new(presenter, owner);
            CareerQualityEditorState editor = await coordinator.PrepareAsync()
                ?? throw new InvalidOperationException();
            Sr5CareerQualityDraft draft = await coordinator.ReviewAsync(
                editor,
                editor.Quotes.Single(),
                Guid.Parse(transactionId),
                new DateTime(2026, 8, 25, 21, 0, 0));
            MemoryBackend backend = new();
            Sr5CareerQualityLiveCheckpointAuthority authority = new(
                owner,
                editor,
                () => presenter.Binding);
            MemoryBackend ownerBackend = new();
            Sr5CareerQualityCheckpointStore store = new(
                backend,
                authority,
                new Sr5CareerMutationOwnerStore(ownerBackend));
            Sr5CareerQualityCheckpoint checkpoint = Sr5CareerQualityCheckpoint.FromDraft(draft);
            Require(store.TryCreate(checkpoint, out checkpoint, out string blocker), blocker);
            return new(
                workspace,
                presenter,
                owner,
                coordinator,
                editor,
                draft,
                backend,
                ownerBackend,
                store,
                checkpoint);
        }
    }

    private sealed class TestPresenter : ISr5CareerQualityPresenter
    {
        private readonly FakeAtomicWorkspace _workspace;
        private readonly CareerQualityInteractionPresenter _interaction;

        public TestPresenter(FakeAtomicWorkspace workspace)
        {
            _workspace = workspace;
            _interaction = new CareerQualityInteractionPresenter(workspace);
        }

        public bool ThrowBeforeCommit { get; set; }
        public bool ThrowAfterCommit { get; set; }
        public Action? AfterCorrection { get; set; }
#if DURABILITY_MODEL
        public Action? BeforeConfirm { get; set; }
        public Action? AfterConfirm { get; set; }
#endif
        public Sr5CareerRunnerBinding? OverrideBinding { get; set; }

        public Sr5CareerRunnerBinding Binding => OverrideBinding ?? new(
            Created: true,
            GameEdition: "SR5",
            WorkspaceId,
            _workspace.Snapshot.Binding.WorkspaceRevision,
            _workspace.Snapshot.Binding.SavedRevision,
            IsDirty: false,
            Error: null);

        public async Task<CareerQualityEditorState?> LoadAsync(CancellationToken cancellationToken)
            => await _interaction.ProjectAsync(WorkspaceId, cancellationToken);

        public Task<CareerQualityAuthoritySnapshot?> ReadRecoverySnapshotAsync(CancellationToken cancellationToken)
            => _workspace.ReadAsync(WorkspaceId, cancellationToken);

        public Task<CareerQualityReview> ReviewAsync(
            CareerQualityDraft draft,
            CancellationToken cancellationToken)
            => _interaction.ReviewAsync(draft, cancellationToken);

        public async Task<CareerQualityConfirmation> ConfirmAndRefreshAsync(
            CareerQualityReview review,
            Guid transactionId,
            DateTime expenseDateLocal,
            CancellationToken cancellationToken)
        {
#if DURABILITY_MODEL
            BeforeConfirm?.Invoke();
#endif
            if (ThrowBeforeCommit)
            {
                throw new IOException("transport failed before commit");
            }
            CareerQualityConfirmation confirmation = await _interaction.ConfirmAsync(
                review,
                confirmed: true,
                transactionId,
                expenseDateLocal,
                cancellationToken);
#if DURABILITY_MODEL
            AfterConfirm?.Invoke();
#endif
            if (ThrowAfterCommit)
            {
                throw new IOException("transport failed after commit");
            }
            return confirmation;
        }

        public async Task<CareerQualityCorrectionConfirmation> CorrectAndRefreshAsync(
            CareerQualityCorrectionRequest request,
            CancellationToken cancellationToken)
        {
            var result = await _interaction.CorrectAsync(request, cancellationToken);
            AfterCorrection?.Invoke();
            return result;
        }
    }

    private sealed class FakeAtomicWorkspace : ICareerQualityAtomicWorkspace
    {
        private CharacterCareerQualityInput _candidate = CreateInput();
        private readonly List<CareerQualityPersistedReceiptProjection> _receipts = [];
        private readonly List<CareerQualityPersistedCorrectionProjection> _corrections = [];

        public int CommitCount { get; private set; }
        public int CorrectionCount { get; private set; }
        public bool DuplicateCandidate { get; set; }
        public CharacterCareerQualityInput Candidate => _candidate;

        public CareerQualityAuthoritySnapshot Snapshot => new(
            CharacterCareerQualityRules.RulesetId,
            _candidate.Binding,
            DuplicateCandidate ? [_candidate, _candidate] : [_candidate],
            _receipts.ToArray(),
            _corrections.ToArray(),
            []);

        public void SetCandidate(CharacterCareerQualityInput candidate) => _candidate = candidate;
#if DURABILITY_MODEL
        public void Restore(CareerQualityAuthoritySnapshot snapshot)
        {
            _candidate = snapshot.Candidates.Single();
            _receipts.Clear(); _receipts.AddRange(snapshot.PersistedReceipts);
            _corrections.Clear(); _corrections.AddRange(snapshot.PersistedCorrections);
        }
#endif

        public Task<CareerQualityAuthoritySnapshot?> ReadAsync(
            CharacterWorkspaceId workspaceId,
            CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            Require(workspaceId == WorkspaceId, "workspace read identity");
            return Task.FromResult<CareerQualityAuthoritySnapshot?>(Snapshot);
        }

        public Task<CareerQualityAtomicCommitResult?> CommitAsync(
            CharacterCareerQualityPlan plan,
            CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            CommitCount++;
            Require(CharacterCareerQualityRules.TryCreateQuote(_candidate, out CharacterCareerQualityQuote reviewed), "fresh quote");
            Require(reviewed.LogicalRevision == plan.ExpectedLogicalRevision, "atomic CAS logical revision");
            Require(!_receipts.Any(value => value.Receipt.TransactionId == plan.TransactionId), "unique transaction");
            CharacterCareerQualityExecutionBinding targetBinding = _candidate.Binding with
            {
                WorkspaceRevision = plan.TargetWorkspaceRevision,
                SavedRevision = plan.TargetSavedRevision
            };
            Require(CharacterCareerQualityRules.TryCreateStateObservation(
                plan.Identity,
                plan.Definition,
                plan.Extra,
                plan.SourceName,
                plan.InstancesAfter,
                plan.SavedCharacterKarma,
                targetBinding,
                _candidate.RawSourceState,
                reviewed.RuleDigest,
                out CharacterCareerQualityStateObservation observed), "post state");
            CharacterCareerQualityExpenseObservation expense = Expense(plan);
            Require(CharacterCareerQualityRules.TryCreateReceipt(
                plan.TransactionId,
                reviewed,
                plan,
                observed,
                expense,
                out CharacterCareerQualityReceipt receipt), "receipt");
            _candidate = _candidate with
            {
                Operation = CharacterCareerQualityOperation.RemoveAllLevels,
                Identity = plan.Identity,
                ProposedInternalIdUnused = false,
                TargetOwnedByCharacter = true,
                AvailableKarma = plan.SavedCharacterKarma,
                MatchingInstances = plan.InstancesAfter,
                Binding = targetBinding
            };
#if DURABILITY_MODEL
            if (plan.InstancesAfter.Count == 0)
                _candidate = _candidate with { Operation = CharacterCareerQualityOperation.AcquireLevel,
                    ProposedInternalIdUnused = true, TargetOwnedByCharacter = false };
#endif
            _receipts.Add(new CareerQualityPersistedReceiptProjection(receipt, observed, expense));
            return Task.FromResult<CareerQualityAtomicCommitResult?>(new(
                plan,
                receipt,
                observed,
                expense,
                Snapshot));
        }

        public Task<CareerQualityAtomicCorrectionResult?> CorrectAsync(
            CharacterCareerQualityCorrectionPlan correction,
            CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            CorrectionCount++;
            CareerQualityPersistedReceiptProjection persisted = _receipts.Single(
                value => value.Receipt.TransactionId == correction.OriginalTransactionId);
            CharacterCareerQualityReceipt receipt = persisted.Receipt;
            CharacterCareerQualityExecutionBinding targetBinding = _candidate.Binding with
            {
                WorkspaceRevision = correction.TargetWorkspaceRevision,
                SavedRevision = correction.TargetSavedRevision
            };
            Require(CharacterCareerQualityRules.TryCreateStateObservation(
                receipt.Identity,
                receipt.Definition,
                receipt.Extra,
                receipt.SourceName,
                receipt.InstancesBefore,
                receipt.CharacterKarmaBefore,
                targetBinding,
                _candidate.RawSourceState,
                correction.ExpectedRuleDigest,
                out CharacterCareerQualityStateObservation restored), "restored state");
            CharacterCareerQualityExpenseObservation noExpense = NoExpense();
            _candidate = _candidate with
            {
                Operation = CharacterCareerQualityOperation.AcquireLevel,
                Identity = receipt.Identity,
                ProposedInternalIdUnused = true,
                TargetOwnedByCharacter = false,
                AvailableKarma = receipt.CharacterKarmaBefore,
                MatchingInstances = receipt.InstancesBefore,
                Binding = targetBinding
            };
#if DURABILITY_MODEL
            if (receipt.InstancesBefore.Count > 0)
                _candidate = _candidate with { Operation = CharacterCareerQualityOperation.RemoveAllLevels,
                    ProposedInternalIdUnused = false, TargetOwnedByCharacter = true };
#endif
            _corrections.Add(new CareerQualityPersistedCorrectionProjection(
                correction,
                receipt,
                restored,
                noExpense));
            return Task.FromResult<CareerQualityAtomicCorrectionResult?>(new(
                correction,
                restored,
                noExpense,
                Snapshot));
        }

        private static CharacterCareerQualityInput CreateInput()
            => new(
                CharacterCareerQualityOperation.AcquireLevel,
                new CharacterCareerQualityIdentity(InternalId, SourceId),
                Created: true,
                RulesetId: CharacterCareerQualityRules.RulesetId,
                DefinitionProjectionIsExact: true,
                IdentityProjectionIsExact: true,
                ProposedInternalIdUnused: true,
                TargetOwnedByCharacter: false,
                GmAllows: true,
                GmFreeCostApproved: false,
                HasMentorSpiritWay: false,
                MetagenicLimit: 0,
                AvailableKarma: 100,
                Extra: string.Empty,
                SourceName: "SR5 Core",
                Definition: new CharacterCareerQualityDefinition(
                    SourceId,
                    "Test Quality",
                    CharacterCareerQualityType.Positive,
                    BaseKarma: 5,
                    Implemented: true,
                    SourceEnabled: true,
                    CareerOnly: false,
                    ChargenOnly: false,
                    OnlyPriorityGiven: false,
                    DoubleCostCareer: true,
                    StagedPurchase: false,
                    RefundKarmaOnRemove: false,
                    NoLevels: false,
                    LimitIsUnlimited: false,
                    LevelLimit: 3,
                    Metagenic: false,
                    ContributeToBp: true,
                    CostDiscountDefined: false,
                    CostDiscountProjectionIsExact: true,
                    CostDiscountRequirementsMet: false,
                    CostDiscountValue: 0),
                Settings: new CharacterCareerQualitySettings(1, false, false),
                Eligibility: new CharacterCareerQualityEligibilityProjection(
                    IsExact: true,
                    GeneralRequirementsMet: true,
                    RequiredOneOfQualityMet: true,
                    RequiredOneOfMetatypeMet: true,
                    RequiredAllQualitiesMet: true,
                    ForbiddenQualitiesClear: true,
                    ConflictingQualityInternalIds: [],
                    MissingRequirementIds: [],
                    ProjectionDigest: new string('e', 64)),
                Effects: new CharacterCareerQualityEffectProjection(
                    IsExact: true,
                    AppliedFamilies: [],
                    UnsupportedFamilies: [],
                    MutationCount: 0,
                    DeltaDigest: new string('f', 64)),
                MatchingInstances: [],
                Binding: new CharacterCareerQualityExecutionBinding(
                    CoreOwner,
                    WorkspaceId.Value,
                    WorkspaceRevision: 41,
                    SavedRevision: 41,
                    CoreRuntime,
                    CoreContent),
                RawSourceState: "source-state",
                RawRuleState: "rule-state");

        private static CharacterCareerQualityExpenseObservation Expense(
            CharacterCareerQualityPlan plan)
            => plan.CreatesExpense
                ? new CharacterCareerQualityExpenseObservation(
                    MatchingEntryCount: 1,
                    plan.ExpenseId,
                    plan.ExpenseDateLocal,
                    plan.ExpenseAmount,
                    plan.ExpenseReason,
                    plan.ExpenseType,
                    plan.ExpenseRefund,
                    plan.ForceCareerVisible,
                    plan.KarmaUndoType,
                    plan.NuyenUndoType,
                    plan.UndoObjectId,
                    plan.UndoQuantity,
                    plan.UndoExtra)
                : NoExpense();

        private static CharacterCareerQualityExpenseObservation NoExpense()
            => new(
                MatchingEntryCount: 0,
                Guid.Empty,
                DateTime.MinValue,
                Amount: 0,
                Reason: string.Empty,
                ExpenseType: string.Empty,
                Refund: false,
                ForceCareerVisible: false,
                KarmaUndoType: string.Empty,
                NuyenUndoType: string.Empty,
                UndoObjectId: string.Empty,
                UndoQuantity: 0m,
                UndoExtra: string.Empty);
    }
}
