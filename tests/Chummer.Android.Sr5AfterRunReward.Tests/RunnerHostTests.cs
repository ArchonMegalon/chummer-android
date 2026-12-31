using System.Globalization;
using Chummer.Android.Native;
using Chummer.Android.Sr5AfterRunReward.Tests;
using Chummer.Application.Owners;
using Chummer.Contracts.Owners;
using Chummer.Contracts.Workspaces;
using Chummer.Presentation;

internal static partial class RewardPhoneTests
{
    internal static IEnumerable<(string Name, Func<Task> Run)> RunnerHostCases =>
    [
        (nameof(RealHostPartialReloadsCommittedRewardWithoutChangingSelection), RealHostPartialReloadsCommittedRewardWithoutChangingSelection),
        (nameof(RealHostPreparedRewardKeepsIdentityThroughSave), RealHostPreparedRewardKeepsIdentityThroughSave),
        (nameof(RealHostAdmissionObservesBlockerPublishedWhileWaiting), RealHostAdmissionObservesBlockerPublishedWhileWaiting),
        (nameof(RealHostBlockedOriginalCannotIssueNewReward), RealHostBlockedOriginalCannotIssueNewReward),
        (nameof(RealHostAdmissionRejectsStaleAndCancelledWaiters), RealHostAdmissionRejectsStaleAndCancelledWaiters),
        (nameof(RealHostAdmissionRequiresCurrentPersistenceOwner), RealHostAdmissionRequiresCurrentPersistenceOwner),
        (nameof(RealHostPersistenceOwnerChangeWhileWaitingRetainsOriginalReward), RealHostPersistenceOwnerChangeWhileWaitingRetainsOriginalReward),
        (nameof(RealHostOwnerBoundRefreshKeepsOriginalContext), RealHostOwnerBoundRefreshKeepsOriginalContext),
        (nameof(RealHostReloadNeedsCurrentCareerEntry), RealHostReloadNeedsCurrentCareerEntry),
        (nameof(RealHostDisplayOwnerChangePreventsHandoff), RealHostDisplayOwnerChangePreventsHandoff),
        (nameof(RealHostReloadErrorStillAllowsReadOnlyRecovery), RealHostReloadErrorStillAllowsReadOnlyRecovery),
        (nameof(RealHostCancelledReloadKeepsReadOnlyRecoveryAvailable), RealHostCancelledReloadKeepsReadOnlyRecoveryAvailable),
        (nameof(RealHostReloadErrorDoesNotPermitDirtyRecovery), RealHostReloadErrorDoesNotPermitDirtyRecovery),
        (nameof(RealHostShellSyncActivationChangePreventsHandoff), RealHostShellSyncActivationChangePreventsHandoff),
        (nameof(RealHostReloadGateRejectsNewRevision), RealHostReloadGateRejectsNewRevision),
        (nameof(RealHostExplicitActivationFencesSameWorkspaceReview), RealHostExplicitActivationFencesSameWorkspaceReview),
        (nameof(RealHostAwayAndBackFencesReview), RealHostAwayAndBackFencesReview),
        (nameof(RealHostRejectsWrongWorkspaceReload), RealHostRejectsWrongWorkspaceReload),
        (nameof(RealHostReloadRevalidatesAfterActivationGate), RealHostReloadRevalidatesAfterActivationGate),
        (nameof(RealHostOwnerSwitchDuringReloadPreventsHandoff), RealHostOwnerSwitchDuringReloadPreventsHandoff),
        (nameof(RealHostBusyAndDirtyFramesCannotOverwriteUnsavedState), RealHostBusyAndDirtyFramesCannotOverwriteUnsavedState),
        (nameof(RealHostUncomposedAndDisposedSessionsStayUnavailable), RealHostUncomposedAndDisposedSessionsStayUnavailable),
        (nameof(EntryRecoveryCannotBeHiddenByAnAvailableCatalog), EntryRecoveryCannotBeHiddenByAnAvailableCatalog),
        (nameof(EntryReleasedHistoryDoesNotReplaceAnAvailableCatalog), EntryReleasedHistoryDoesNotReplaceAnAvailableCatalog),
        (nameof(EntryMissingCatalogAllowsOrdinaryLocalReward), EntryMissingCatalogAllowsOrdinaryLocalReward),
        (nameof(EntryCorruptJournalCannotFallThroughToAnotherSettlement), EntryCorruptJournalCannotFallThroughToAnotherSettlement),
        (nameof(EntryReadRejectsAwayAndBackSelection), EntryReadRejectsAwayAndBackSelection),
        (nameof(EntryReadCancellationCannotChooseADestination), EntryReadCancellationCannotChooseADestination),
        (nameof(EntryRecoveryPreservesAppliedButUnreleasedOwner), EntryRecoveryPreservesAppliedButUnreleasedOwner)
    ];

    private static async Task RealHostPartialReloadsCommittedRewardWithoutChangingSelection()
    {
        using var fixture = new RealAfterRunRewardFixture();
        using var host = new Host(fixture);
        using var session = RewardSession(host, out var presenter, out var owner);
        var adapter = new RunnerSessionSr5AfterRunRewardHost(session, owner);
        var before = adapter.Current;
        var model = await SessionReview(session, owner);
        presenter.BeforeLoad = _ =>
        {
            Equal(1, session.RewardMutationAdmissions);
            Equal(1, session.RewardMutationReleases);
            return Task.CompletedTask;
        };
        await model.ConfirmAsync();
        Require(model.CanContinue, "The real reward partial could not reload after Commit.");
        Equal(before.ActivationGeneration, adapter.Current.ActivationGeneration);
        Equal(2L, adapter.Current.ContentRevision);
        Equal(1, presenter.Loads);
        Equal(1, session.Notifications);
        Equal(1, host.Service.CommitCalls);
    }

    private static async Task RealHostAdmissionObservesBlockerPublishedWhileWaiting()
    {
        using var fixture = new RealAfterRunRewardFixture();
        using var host = new Host(fixture);
        var context = new OwnerContextStamp(OwnerScope.LocalSingleUser, "reward-admission-test", 1);
        using var session = RewardSession(host, out var presenter, out var owner, context);
        var adapter = new RunnerSessionSr5AfterRunRewardHost(session, owner);
        var coordinator = new Sr5AfterRunRewardCoordinator(host.Service, adapter, host.Store);
        var preparation = await coordinator.PreviewAsync(Request(fixture));
        Require(preparation.Review is not null, "Missing review before the transfer was published.");
        var requested = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        session.BeforeRewardMutationAdmission = () => requested.TrySetResult();
        await session.HoldActivationForTest();
        Task<Sr5AfterRunRewardResolution> confirmation;
        const string blocker = "The original Play save is still unconfirmed.";
        try
        {
            confirmation = coordinator.ConfirmAsync(preparation.Review!);
            await requested.Task.WaitAsync(TimeSpan.FromSeconds(15));
            Require(!confirmation.IsCompleted, "Confirmation bypassed workspace admission.");
            Equal(0, host.Journal.Writes);
            Equal(0, host.Service.CommitCalls);
            session.ConditionTransferBlocker = (expectedOwner, workspace) =>
            {
                Equal(context, expectedOwner!.Value);
                Equal(fixture.WorkspaceId, workspace);
                return blocker;
            };
        }
        finally { session.ReleaseActivationForTest(); }
        var result = await confirmation.WaitAsync(TimeSpan.FromSeconds(15));
        Equal(Sr5AfterRunRewardResolutionStatus.Blocked, result.Status);
        Equal(blocker, result.Message);
        Require(result.Checkpoint is null, "A blocked fresh reward acquired durable intent.");
        Equal(0, host.Journal.Writes);
        Equal(string.Empty, host.OwnerBackend.Read());
        Equal(0, host.Service.CommitCalls);
        Equal(0, host.Service.LookupCalls);
        Equal(0, presenter.Loads);
        Equal(1, session.RewardMutationAdmissions);
        Equal(1, session.RewardMutationReleases);
    }

    private static async Task RealHostBlockedOriginalCannotIssueNewReward()
    {
        using var fixture = new RealAfterRunRewardFixture();
        using var host = new Host(fixture);
        using var session = RewardSession(host, out _, out var owner);
        var adapter = new RunnerSessionSr5AfterRunRewardHost(session, owner);
        var coordinator = new Sr5AfterRunRewardCoordinator(host.Service, adapter, host.Store);
        var original = (await coordinator.PreviewAsync(Request(fixture))).Review!;
        var another = (await coordinator.PreviewAsync(Request(fixture))).Review!;
        Require(original is not null && another is not null, "Missing independent pre-existing reviews.");
        host.Service.BeforeCommit = _ => throw new IOException("Interrupted before Core received the original.");
        Unknown(await coordinator.ConfirmAsync(original!));
        host.Service.BeforeCommit = null;
        var checkpoint = (await coordinator.ReadHistoryAsync()).Single();
        Equal(Sr5AfterRunRewardCheckpointPhase.Applying, checkpoint.Phase);
        string journal = host.Journal.Read();
        int commits = host.Service.CommitCalls;
        string sharedOwner = host.OwnerBackend.Read();
        Require(sharedOwner.Length > 0, "The interrupted original lost shared custody.");
        const string blocker = "Check the original Play save before another reward.";
        session.ConditionTransferBlocker = (_, _) => blocker;

        var retry = await coordinator.RetryAsync(checkpoint.Command.OperationId).WaitAsync(TimeSpan.FromSeconds(15));
        Unknown(retry);
        Equal(blocker, retry.Message);
        Equal(checkpoint, retry.Checkpoint!);
        // A duplicate Confirm uses the same admission and persisted command.
        var duplicate = await coordinator.ConfirmAsync(original!).WaitAsync(TimeSpan.FromSeconds(15));
        Unknown(duplicate);
        Equal(blocker, duplicate.Message);
        Equal(checkpoint, duplicate.Checkpoint!);
        var replacement = await coordinator.ConfirmAsync(another!).WaitAsync(TimeSpan.FromSeconds(15));
        Equal(Sr5AfterRunRewardResolutionStatus.Blocked, replacement.Status);
        Require(replacement.Checkpoint is null, "Another review replaced the blocked original.");
        // Explicit retries may re-acknowledge the same Applying bytes for
        // durability; they must preserve the command and shared custody.
        Equal(journal, host.Journal.Read());
        Equal(sharedOwner, host.OwnerBackend.Read());
        Equal(commits, host.Service.CommitCalls);
        Equal(checkpoint, (await coordinator.ReadHistoryAsync()).Single());

        int admissions = session.RewardMutationAdmissions;
        int lookups = host.Service.LookupCalls;
        int writes = host.Journal.Writes;
        await session.HoldActivationForTest();
        try
        {
            // Read-only inspection must remain possible while admission is held.
            Unknown(await coordinator.RecoverAsync(checkpoint.Command.OperationId).WaitAsync(TimeSpan.FromSeconds(15)));
        }
        finally { session.ReleaseActivationForTest(); }
        Equal(lookups + 1, host.Service.LookupCalls);
        Equal(admissions, session.RewardMutationAdmissions);
        Equal(writes, host.Journal.Writes);
        Equal(sharedOwner, host.OwnerBackend.Read());
        Equal(commits, host.Service.CommitCalls);
        var entry = await session.PrepareAfterRunRewardEntryAsync(true, owner: owner);
        Require(entry is not null && entry.HasRetainedIntent && !entry.CanEdit && entry.CanRecover,
            "A blocked original exposed a new editable reward.");
        Equal(checkpoint.Command.OperationId, entry!.OperationId);
        Equal(checkpoint.Command.RewardId, entry.RewardId);
        Equal(journal, host.Journal.Read());
        Equal(sharedOwner, host.OwnerBackend.Read());
        Equal(writes, host.Journal.Writes);
        Equal(commits, host.Service.CommitCalls);

        session.ConditionTransferBlocker = null;
        var completed = await coordinator.RetryAsync(checkpoint.Command.OperationId).WaitAsync(TimeSpan.FromSeconds(15));
        Recorded(completed);
        Equal(checkpoint.Command, completed.Checkpoint!.Command);
        Equal(commits + 1, host.Service.CommitCalls);
        Require(host.Service.Commands.All(command => command == checkpoint.Command),
            "Unblocking the original allocated a different reward command.");
        Equal(38, fixture.Service.Read(fixture.WorkspaceId).Snapshot!.AvailableKarma);
        Equal(string.Empty, host.OwnerBackend.Read());
        Equal(session.RewardMutationAdmissions, session.RewardMutationReleases);
    }

    private static async Task RealHostAdmissionRejectsStaleAndCancelledWaiters()
    {
        using var fixture = new RealAfterRunRewardFixture();
        using var host = new Host(fixture);
        using var session = RewardSession(host, out _, out var owner);
        var adapter = new RunnerSessionSr5AfterRunRewardHost(session, owner);
        await session.HoldActivationForTest();
        var stale = adapter.AdmitMutationAsync(adapter.Current, default);
        Require(!stale.IsCompleted, "The admission did not wait for workspace activation.");
        session.AdvanceSelectionForTest();
        session.ReleaseActivationForTest();
        await MustReject(async () => { using var lease = await stale.WaitAsync(TimeSpan.FromSeconds(15)); });
        Equal(0, session.RewardMutationAdmissions);

        using var cancellation = new CancellationTokenSource();
        await session.HoldActivationForTest();
        try
        {
            var canceled = adapter.AdmitMutationAsync(adapter.Current, cancellation.Token);
            cancellation.Cancel();
            try
            {
                using var lease = await canceled.WaitAsync(TimeSpan.FromSeconds(15));
                throw new InvalidOperationException("Canceled admission returned a mutation lease.");
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        }
        finally { session.ReleaseActivationForTest(); }
        using (await adapter.AdmitMutationAsync(adapter.Current, default).WaitAsync(TimeSpan.FromSeconds(15)))
            Equal(1, session.RewardMutationAdmissions);
        Equal(1, session.RewardMutationReleases);
        Equal(0, host.Service.CommitCalls);
        Equal(0, host.Journal.Writes);
    }

    private static async Task RealHostAdmissionRequiresCurrentPersistenceOwner()
    {
        using var fixture = new RealAfterRunRewardFixture();
        using var host = new Host(fixture);
        using var session = RewardSession(host, out var presenter, out var owner);
        var adapter = new RunnerSessionSr5AfterRunRewardHost(session, owner);
        var saved = presenter.State;
        var context = saved.DisplayOwnerContext!.Value;
        session.CurrentPersistenceOwner = null;
        await MustReject(async () =>
        {
            using var lease = await adapter.AdmitMutationAsync(adapter.Current, default)
                .WaitAsync(TimeSpan.FromSeconds(15));
        });
        foreach (var (display, persistence) in new (OwnerContextStamp?, OwnerContextStamp?)[]
        {
            (context, null),
            (context, context with { TransitionRevision = context.TransitionRevision + 1 }),
            (null, null),
            (default(OwnerContextStamp), default(OwnerContextStamp))
        })
        {
            presenter.Publish(saved with { DisplayOwnerContext = display, Session = new(display) });
            session.CurrentPersistenceOwner = () => persistence;
            Require(adapter.Current.IsCleanSavedSr5(), "The owner test lost its otherwise valid saved runner.");
            await MustReject(async () =>
            {
                using var lease = await adapter.AdmitMutationAsync(adapter.Current, default)
                    .WaitAsync(TimeSpan.FromSeconds(15));
            });
        }
        Equal(0, session.RewardMutationAdmissions);
        Equal(0, session.RewardMutationReleases);
        presenter.Publish(saved);
        session.CurrentPersistenceOwner = () => context;
        // A valid acquisition proves every rejected attempt released the gate.
        using (await adapter.AdmitMutationAsync(adapter.Current, default).WaitAsync(TimeSpan.FromSeconds(15)))
        {
            Equal(1, session.RewardMutationAdmissions);
            Equal(0, session.RewardMutationReleases);
        }
        Equal(1, session.RewardMutationReleases);
        Equal(0, host.Service.CommitCalls);
        Equal(0, host.Service.LookupCalls);
        Equal(0, host.Journal.Writes);
        Equal(string.Empty, host.OwnerBackend.Read());
        Equal(0, presenter.Loads);
    }

    private static async Task RealHostPersistenceOwnerChangeWhileWaitingRetainsOriginalReward()
    {
        using var fixture = new RealAfterRunRewardFixture();
        using var host = new Host(fixture);
        using var session = RewardSession(host, out var presenter, out var owner);
        var adapter = new RunnerSessionSr5AfterRunRewardHost(session, owner);
        var coordinator = new Sr5AfterRunRewardCoordinator(host.Service, adapter, host.Store);
        var original = (await coordinator.PreviewAsync(Request(fixture))).Review!;
        Require(original is not null, "Missing review before preparing retained reward evidence.");
        host.Service.BeforeCommit = _ => throw new IOException("Interrupted before Core received the original.");
        Unknown(await coordinator.ConfirmAsync(original!));
        host.Service.BeforeCommit = null;
        var checkpoint = (await coordinator.ReadHistoryAsync()).Single();
        Equal(Sr5AfterRunRewardCheckpointPhase.Applying, checkpoint.Phase);
        var displayed = presenter.State;
        var before = adapter.Current;
        var context = displayed.DisplayOwnerContext!.Value;
        OwnerContextStamp? persistenceOwner = context;
        session.CurrentPersistenceOwner = () => persistenceOwner;
        string journal = host.Journal.Read();
        string sharedOwner = host.OwnerBackend.Read();
        Require(sharedOwner.Length > 0, "The original reward has no retained shared custody.");
        int commits = host.Service.CommitCalls;
        int lookups = host.Service.LookupCalls;
        int writes = host.Journal.Writes;
        int admissions = session.RewardMutationAdmissions;
        Equal(admissions, session.RewardMutationReleases);
        int karma = fixture.Service.Read(fixture.WorkspaceId).Snapshot!.AvailableKarma;
        var requested = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        session.RewardMutationAdmissionQueued = requested;
        await session.HoldActivationForTest();
        Task<Sr5AfterRunRewardResolution> retry;
        try
        {
            retry = coordinator.RetryAsync(checkpoint.Command.OperationId);
            await requested.Task.WaitAsync(TimeSpan.FromSeconds(15));
            Require(!retry.IsCompleted, "Retry bypassed workspace admission.");
            persistenceOwner = context with { TransitionRevision = context.TransitionRevision + 1 };
            Equal(displayed, presenter.State);
            Equal(before, adapter.Current);
        }
        finally { session.ReleaseActivationForTest(); }
        var rejected = await retry.WaitAsync(TimeSpan.FromSeconds(15));
        Unknown(rejected);
        Equal(checkpoint, rejected.Checkpoint!);
        Equal(checkpoint, (await coordinator.ReadHistoryAsync()).Single());
        Equal(journal, host.Journal.Read());
        Equal(sharedOwner, host.OwnerBackend.Read());
        Equal(writes, host.Journal.Writes);
        Equal(commits, host.Service.CommitCalls);
        Equal(lookups, host.Service.LookupCalls);
        Equal(karma, fixture.Service.Read(fixture.WorkspaceId).Snapshot!.AvailableKarma);
        Equal(0, presenter.Loads);
        Equal(displayed, presenter.State);
        Equal(before, adapter.Current);
        Equal(admissions, session.RewardMutationAdmissions);
        Equal(admissions, session.RewardMutationReleases);

        // Restore only the test persistence owner. The same saved runner and
        // durable command must succeed, proving rejection released the gate.
        persistenceOwner = context;
        var completed = await coordinator.RetryAsync(checkpoint.Command.OperationId)
            .WaitAsync(TimeSpan.FromSeconds(15));
        Recorded(completed);
        Equal(checkpoint.Command, completed.Checkpoint!.Command);
        Require(host.Service.Commands.All(command => command == checkpoint.Command),
            "The valid control replaced the original reward command.");
        Equal(commits + 1, host.Service.CommitCalls);
        Equal(38, fixture.Service.Read(fixture.WorkspaceId).Snapshot!.AvailableKarma);
        Equal(string.Empty, host.OwnerBackend.Read());
        Equal(admissions + 1, session.RewardMutationAdmissions);
        Equal(admissions + 1, session.RewardMutationReleases);
    }

    private static async Task RealHostPreparedRewardKeepsIdentityThroughSave()
    {
        using var fixture = new RealAfterRunRewardFixture();
        using var host = new Host(fixture);
        using var session = RewardSession(host, out _, out var owner);
        Guid preparedReward = Guid.NewGuid();
        session.PreparedRunRewardId = token =>
        {
            token.ThrowIfCancellationRequested();
            return Task.FromResult<Guid?>(preparedReward);
        };
        var model = await SessionReview(session, owner);
        Equal(preparedReward, model.RewardId);
        await model.ConfirmAsync();
        Require(model.CanContinue, "The prepared reward could not reload its saved runner.");
        Equal(preparedReward, model.RewardId);
        Equal(1, host.Service.CommitCalls);
    }

    private static async Task RealHostOwnerBoundRefreshKeepsOriginalContext()
    {
        using var fixture = new RealAfterRunRewardFixture();
        using var host = new Host(fixture);
        var context = new OwnerContextStamp(OwnerScope.LocalSingleUser, "reward-host-test", 1);
        var observations = new RewardRefreshObservationProbe(context, fixture.WorkspaceId);
        using var session = RewardSession(host, out var presenter, out var owner, context, observations);
        session.CurrentPersistenceOwner = () => context;
        session.ShellSync = () =>
        {
            Require(observations.IsActive, "Shell synchronization escaped the original refresh observation.");
            Equal(context, presenter.State.DisplayOwnerContext!.Value);
            return Task.CompletedTask;
        };
        var model = await SessionReview(session, owner);
        await model.ConfirmAsync();
        Require(model.CanContinue, "Owner-bound refresh did not reload the saved runner.");
        Equal(1, observations.Calls);
        Equal(1, presenter.OwnerBoundLoads);
        Equal(1, presenter.LoadsBeforeShellSync);
        Equal(1, presenter.Loads);
        Equal(1, session.Notifications);
        Equal(1, host.Service.CommitCalls);
        Equal(PhoneStrings.Get("SyncSavedLocal", "Saved on this device."),
            session.AfterRunSavedSyncHint(fixture.WorkspaceId, context)!);
        session.CurrentPersistenceOwner = () => context with { TransitionRevision = 2 };
        Require(session.AfterRunSavedSyncHint(fixture.WorkspaceId, context) is null,
            "The saved hint crossed a persistence-owner transition.");
    }

    private static async Task RealHostReloadNeedsCurrentCareerEntry()
    {
        using var fixture = new RealAfterRunRewardFixture();
        using var host = new Host(fixture);
        var context = new OwnerContextStamp(OwnerScope.LocalSingleUser, "reward-host-test", 1);
        using var session = RewardSession(host, out var presenter, out var owner, context);
        CareerSocialEntry Current() => new(context, session.CaptureAfterRunRewardBinding(owner.CurrentOwnerId));
        session.CurrentCareerNavigation = Current;
        Require(session.CaptureAfterRunReload() is null, "A fresh page offered to reload a reward.");
        var model = await SessionReview(session, owner);
        presenter.BeforeLoad = _ => throw new IOException("Unable to refresh this runner.");
        await model.ConfirmAsync();
        Equal(1, host.Service.CommitCalls);
        var original = session.CaptureAfterRunReload() ?? throw new InvalidOperationException("Missing reload action.");
        presenter.BeforeLoad = null;
        int reads = presenter.Loads;
        session.CurrentCareerNavigation = null;
        await MustReject(() => session.ReloadAfterRunRewardWorkspaceAsync(original.Runner, default, original));
        Equal(reads, presenter.Loads);
        session.CurrentCareerNavigation = Current;
        await session.ReloadAfterRunRewardWorkspaceAsync(original.Runner, default, original);
        Equal(reads + 1, presenter.Loads);
        Require(session.CaptureAfterRunReload() is null, "Reload stayed visible after a successful refresh.");
        Equal(1, host.Service.CommitCalls);
    }

    private static async Task RealHostDisplayOwnerChangePreventsHandoff()
    {
        using var fixture = new RealAfterRunRewardFixture();
        using var host = new Host(fixture);
        var context = new OwnerContextStamp(OwnerScope.LocalSingleUser, "reward-host-test", 1);
        using var session = RewardSession(host, out var presenter, out var owner, context);
        session.ShellSync = () =>
        {
            var changed = context with { TransitionRevision = 2 };
            presenter.Publish(presenter.State with { DisplayOwnerContext = changed, Session = new(changed) });
            return Task.CompletedTask;
        };
        var model = await SessionReview(session, owner);
        await model.ConfirmAsync();
        Require(!model.CanContinue && model.Handoff is null, "Refresh crossed the original display owner.");
        Equal(0, session.Notifications);
        Equal(1, host.Service.CommitCalls);
    }

    private static async Task RealHostReloadErrorStillAllowsReadOnlyRecovery()
    {
        using var fixture = new RealAfterRunRewardFixture();
        using var host = new Host(fixture);
        using var session = RewardSession(host, out var presenter, out var owner);
        var model = await SessionReview(session, owner);
        presenter.BeforeLoad = _ => throw new IOException("Presenter reload unavailable.");
        await model.ConfirmAsync();
        Equal(Sr5AfterRunRewardPhoneStatus.RefreshRequired, model.Status);
        Require(session.State.Error is not null && model.CanRecover && !model.CanEdit && !model.CanContinue,
            "Presenter error permanently stranded a durably recorded reward.");
        presenter.BeforeLoad = null;
        await model.RecoverAsync();
        Require(model.CanContinue, "Read-only refresh and lookup did not recover.");
        Equal(1, host.Service.CommitCalls);
        Equal(38, model.Handoff!.Snapshot.AvailableKarma);
    }

    private static async Task RealHostExplicitActivationFencesSameWorkspaceReview()
    {
        using var fixture = new RealAfterRunRewardFixture();
        using var host = new Host(fixture);
        using var session = RewardSession(host, out _, out var owner);
        var model = await SessionReview(session, owner);
        session.AdvanceSelectionForTest();
        Require(!model.CanConfirm, "Explicit same-workspace activation retained an old review.");
        await model.ConfirmAsync();
        Equal(0, host.Service.CommitCalls);
    }

    private static async Task RealHostCancelledReloadKeepsReadOnlyRecoveryAvailable()
    {
        using var fixture = new RealAfterRunRewardFixture();
        using var host = new Host(fixture);
        using var session = RewardSession(host, out var presenter, out var owner);
        var model = await SessionReview(session, owner);
        using var cancellation = new CancellationTokenSource();
        presenter.BeforeLoad = token => { cancellation.Cancel(); throw new OperationCanceledException(token); };
        await model.ConfirmAsync(cancellation.Token);
        Require(model.CanRecover && !model.CanRetry && !model.CanContinue,
            "Cancellation during presenter reload discarded read-only recovery.");
        presenter.BeforeLoad = null;
        await model.RecoverAsync();
        Require(model.CanContinue, "Recorded reward did not recover after canceled reload.");
        Equal(1, host.Service.CommitCalls);
    }

    private static async Task RealHostReloadErrorDoesNotPermitDirtyRecovery()
    {
        using var fixture = new RealAfterRunRewardFixture();
        using var host = new Host(fixture);
        using var session = RewardSession(host, out var presenter, out var owner);
        var model = await SessionReview(session, owner);
        presenter.BeforeLoad = _ => throw new IOException("Reload unavailable.");
        await model.ConfirmAsync();
        presenter.Publish(presenter.State with { IsDirty = true, ContentRevision = 2 });
        int loads = presenter.Loads;
        Require(!model.CanRecover && !model.CanRetry, "Recovery could overwrite unsaved UI changes.");
        await model.RecoverAsync();
        Equal(loads, presenter.Loads);
        Equal(1, host.Service.CommitCalls);
    }

    private static async Task RealHostShellSyncActivationChangePreventsHandoff()
    {
        using var fixture = new RealAfterRunRewardFixture();
        using var host = new Host(fixture);
        using var session = RewardSession(host, out _, out var owner);
        var model = await SessionReview(session, owner);
        session.ShellSync = () => { session.AdvanceSelectionForTest(); return Task.CompletedTask; };
        await model.ConfirmAsync();
        Require(!model.CanContinue && model.Handoff is null, "Selection change during shell sync escaped fencing.");
        Equal(0, session.Notifications);
        Equal(1, host.Service.CommitCalls);
    }

    private static async Task RealHostReloadGateRejectsNewRevision()
    {
        using var fixture = new RealAfterRunRewardFixture();
        using var host = new Host(fixture);
        using var session = RewardSession(host, out var presenter, out var owner);
        var adapter = new RunnerSessionSr5AfterRunRewardHost(session, owner);
        await session.HoldActivationForTest();
        Task pending;
        try
        {
            pending = adapter.ReloadAsync(fixture.WorkspaceId, default);
            presenter.Publish(presenter.State with { ContentRevision = 2, SavedRevision = 2 });
        }
        finally { session.ReleaseActivationForTest(); }
        await MustReject(() => pending);
        Equal(0, presenter.Loads);
    }

    private static async Task RealHostAwayAndBackFencesReview()
    {
        using var fixture = new RealAfterRunRewardFixture();
        using var host = new Host(fixture);
        using var session = RewardSession(host, out var presenter, out var owner);
        var model = await SessionReview(session, owner);
        var before = presenter.State;
        presenter.Publish(before with { WorkspaceId = new CharacterWorkspaceId("other-runner") });
        presenter.Publish(before);
        Require(!model.CanConfirm, "A -> B -> A reused the original selection generation.");
        await model.ConfirmAsync();
        Equal(0, host.Service.CommitCalls);
    }

    private static async Task RealHostRejectsWrongWorkspaceReload()
    {
        using var fixture = new RealAfterRunRewardFixture();
        using var host = new Host(fixture);
        using var session = RewardSession(host, out var presenter, out var owner);
        var adapter = new RunnerSessionSr5AfterRunRewardHost(session, owner);
        await MustReject(() => adapter.ReloadAsync(new("not-selected"), default));
        Equal(0, presenter.Loads);
    }

    private static async Task RealHostReloadRevalidatesAfterActivationGate()
    {
        using var fixture = new RealAfterRunRewardFixture();
        using var host = new Host(fixture);
        using var session = RewardSession(host, out var presenter, out var owner);
        var adapter = new RunnerSessionSr5AfterRunRewardHost(session, owner);
        await session.HoldActivationForTest();
        Task pending;
        try
        {
            pending = adapter.ReloadAsync(fixture.WorkspaceId, default);
            session.AdvanceSelectionForTest();
        }
        finally { session.ReleaseActivationForTest(); }
        await MustReject(() => pending);
        Equal(0, presenter.Loads);
    }

    private static async Task RealHostOwnerSwitchDuringReloadPreventsHandoff()
    {
        using var fixture = new RealAfterRunRewardFixture();
        using var host = new Host(fixture);
        using var session = RewardSession(host, out var presenter, out var owner);
        var model = await SessionReview(session, owner);
        presenter.BeforeLoad = _ => { owner.CurrentOwnerId = Guid.NewGuid(); return Task.CompletedTask; };
        await model.ConfirmAsync();
        Require(!model.CanContinue && model.Handoff is null, "Reload crossed owner identity.");
        Equal(1, host.Service.CommitCalls);
    }

    private static async Task RealHostBusyAndDirtyFramesCannotOverwriteUnsavedState()
    {
        using var fixture = new RealAfterRunRewardFixture();
        using var host = new Host(fixture);
        using var session = RewardSession(host, out var presenter, out var owner);
        var adapter = new RunnerSessionSr5AfterRunRewardHost(session, owner);
        var saved = presenter.State;
        foreach (var forbidden in new[]
        {
            saved with { IsBusy = true },
            saved with { IsDirty = true, ContentRevision = 2 },
            saved with { Profile = new(false) },
            saved with { Rules = new("SR6") }
        })
        {
            presenter.Publish(forbidden);
            Require(!adapter.Current.IsCleanSavedSr5(), "An invalid runner frame admitted mutations.");
            await MustReject(() => adapter.ReloadAsync(fixture.WorkspaceId, default));
        }
        Equal(0, presenter.Loads);
    }

    private static async Task RealHostUncomposedAndDisposedSessionsStayUnavailable()
    {
        using var fixture = new RealAfterRunRewardFixture();
        using var host = new Host(fixture);
        using var session = RewardSession(host, out var presenter, out var owner);
        using var missing = new RunnerSessionCoordinator(presenter, null, null);
        Require(!missing.SupportsAfterRunRewardEntry, "Missing Core composition was enabled.");
        await MustReject(() => { missing.CreateAfterRunRewardModel(DateTime.Now, owner); return Task.CompletedTask; });
        session.Dispose();
        Require(!session.SupportsAfterRunRewardEntry, "Disposed session retained entry capability.");
        var adapter = new RunnerSessionSr5AfterRunRewardHost(session, owner);
        await MustReject(() => adapter.ReloadAsync(fixture.WorkspaceId, default));
        Equal(0, presenter.Loads);
    }

    private static RunnerSessionCoordinator RewardSession(Host host,
        out RewardHostPresenterProbe presenter, out RewardHostOwner owner,
        OwnerContextStamp? displayOwner = null, IOwnerBoundWorkspaceRefreshObservationClient? observations = null)
    {
        // Legacy host cases also need an explicitly current persistence owner;
        // a missing owner must never serve as a successful admission fixture.
        displayOwner ??= new OwnerContextStamp(OwnerScope.LocalSingleUser, "reward-host-test", 1);
        RewardHostTestState ReadSaved(CharacterWorkspaceId id)
        {
            var saved = host.Fixture.Store.Get(id).Value ?? throw new IOException("Missing saved runner.");
            return new(id, saved.ContentRevision, saved.SavedRevision, false, false, null, new(true), new("SR5"))
            { DisplayOwnerContext = displayOwner, Session = new(displayOwner) };
        }
        presenter = new(ReadSaved(host.Fixture.WorkspaceId), ReadSaved);
        owner = new() { CurrentOwnerId = host.Authority.Current.OwnerId };
        return new(presenter, host.Service, host.Store, observations)
        { CurrentPersistenceOwner = () => displayOwner };
    }

    private static async Task EntryRecoveryCannotBeHiddenByAnAvailableCatalog()
    {
        using var fixture = new RealAfterRunRewardFixture();
        using var host = new Host(fixture);
        using var session = RewardSession(host, out _, out var owner);
        var original = await SessionReview(session, owner);
        host.Service.BeforeCommit = _ => throw new IOException("Interrupted before Core Commit.");
        await original.ConfirmAsync();
        int commits = host.Service.CommitCalls;
        int lookups = host.Service.LookupCalls;
        int writes = host.Journal.Writes;
        string sharedOwner = host.OwnerBackend.Read();
        var entry = await session.PrepareAfterRunRewardEntryAsync(allowNewReward: false, owner: owner);
        Require(entry is not null && entry.HasRetainedIntent && !entry.CanEdit && entry.CanRecover,
            "An available or unavailable catalog stranded the original pending local reward.");
        Equal(original.OperationId, entry!.OperationId);
        Equal(original.RewardId, entry.RewardId);
        Equal(commits, host.Service.CommitCalls);
        Equal(lookups, host.Service.LookupCalls);
        Equal(writes, host.Journal.Writes);
        Equal(sharedOwner, host.OwnerBackend.Read());
        var besideReceipt = await session.PrepareAfterRunRewardEntryAsync(false, owner: owner,
            allowRecordedReceiptFallback: true);
        Require(besideReceipt?.OperationId == original.OperationId && besideReceipt.HasRetainedIntent,
            "A previously recorded settlement hid the local recovery owner.");
        Equal(commits, host.Service.CommitCalls);
        Equal(lookups, host.Service.LookupCalls);
        Equal(writes, host.Journal.Writes);
    }

    private static async Task EntryReleasedHistoryDoesNotReplaceAnAvailableCatalog()
    {
        using var fixture = new RealAfterRunRewardFixture();
        using var host = new Host(fixture);
        using var session = RewardSession(host, out _, out var owner);
        Require(await session.PrepareAfterRunRewardEntryAsync(false, owner: owner) is null,
            "An empty journal displaced the governed catalog.");
        var original = await SessionReview(session, owner);
        await original.ConfirmAsync();
        Require(original.CanContinue, "Fixture reward was not recorded and reloaded.");
        int lookups = host.Service.LookupCalls;
        int writes = host.Journal.Writes;
        Require(await session.PrepareAfterRunRewardEntryAsync(false, owner: owner) is null,
            "Released historical receipts were mistaken for unfinished recovery.");
        Equal(1, host.Service.CommitCalls);
        Equal(lookups, host.Service.LookupCalls);
        Equal(writes, host.Journal.Writes);
    }

    private static async Task EntryMissingCatalogAllowsOrdinaryLocalReward()
    {
        using var fixture = new RealAfterRunRewardFixture();
        using var host = new Host(fixture);
        using var session = RewardSession(host, out _, out var owner);
        var entry = await session.PrepareAfterRunRewardEntryAsync(true, owner: owner);
        Require(entry is not null && entry.CanEdit && !entry.HasRetainedIntent,
            "A missing catalog blocked ordinary local rewards.");
        Equal(0, host.Service.CommitCalls);
        Equal(0, host.Service.LookupCalls);
        Equal(0, host.Journal.Writes);
    }

    private static async Task EntryCorruptJournalCannotFallThroughToAnotherSettlement()
    {
        using var fixture = new RealAfterRunRewardFixture();
        using var host = new Host(fixture);
        using var session = RewardSession(host, out _, out var owner);
        host.OwnerBackend.Write("{}");
        await MustReject(() => session.PrepareAfterRunRewardEntryAsync(false, owner: owner));
        Equal("{}", host.OwnerBackend.Read());
        Require(await session.PrepareAfterRunRewardEntryAsync(false, owner: owner,
                allowRecordedReceiptFallback: true) is null,
            "An unavailable reward journal enabled an editable page beside a historical receipt.");
        Equal("{}", host.OwnerBackend.Read());
        var blocked = await session.PrepareAfterRunRewardEntryAsync(true, owner: owner);
        Require(blocked is not null && !blocked.CanEdit && !blocked.CanRecover
            && blocked.Status == Sr5AfterRunRewardPhoneStatus.JournalUnavailable,
            "A corrupt owner admitted a new local award.");
        Equal(0, host.Service.CommitCalls);
        Equal(0, host.Journal.Writes);
    }

    private static async Task EntryReadRejectsAwayAndBackSelection()
    {
        using var fixture = new RealAfterRunRewardFixture();
        using var host = new Host(fixture);
        using var session = RewardSession(host, out _, out var owner);
        host.Journal.BeforeRead = () => session.AdvanceSelectionForTest();
        await MustReject(() => session.PrepareAfterRunRewardEntryAsync(true, owner: owner));
        Equal(0, host.Service.CommitCalls);
        Equal(0, host.Journal.Writes);
    }

    private static async Task EntryReadCancellationCannotChooseADestination()
    {
        using var fixture = new RealAfterRunRewardFixture();
        using var host = new Host(fixture);
        using var session = RewardSession(host, out _, out var owner);
        using var cancellation = new CancellationTokenSource();
        host.Journal.BeforeRead = cancellation.Cancel;
        try
        {
            await session.PrepareAfterRunRewardEntryAsync(true, cancellation.Token, owner);
            throw new InvalidOperationException("Canceled route preparation selected a destination.");
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        Equal(0, host.Service.CommitCalls);
        Equal(0, host.Journal.Writes);
    }

    private static async Task EntryRecoveryPreservesAppliedButUnreleasedOwner()
    {
        using var fixture = new RealAfterRunRewardFixture();
        using var host = new Host(fixture);
        using var session = RewardSession(host, out _, out var owner);
        var original = await SessionReview(session, owner);
        host.OwnerBackend.FailRemove = true;
        await original.ConfirmAsync();
        int writes = host.Journal.Writes;
        string sharedOwner = host.OwnerBackend.Read();
        var entry = await session.PrepareAfterRunRewardEntryAsync(false, owner: owner);
        Require(entry is not null && entry.HasRetainedIntent && entry.CanRecover && !entry.CanRetry,
            "An Applied receipt with unresolved shared ownership fell through to another settlement.");
        Equal(original.OperationId, entry!.OperationId);
        Equal(sharedOwner, host.OwnerBackend.Read());
        Equal(writes, host.Journal.Writes);
        Equal(1, host.Service.CommitCalls);
    }

    private static async Task<Sr5AfterRunRewardPhoneModel> SessionReview(
        RunnerSessionCoordinator session, RewardHostOwner owner)
    {
        var model = session.CreateAfterRunRewardModel(new DateTime(2078, 9, 6, 18, 30, 0), owner);
        await model.InitializeAsync();
        Require(model.UpdateDraft(model.Draft with { Karma = "8", Nuyen = "12500", Reason = "Local reward" }), "Draft unavailable.");
        await model.PreviewAsync(CultureInfo.InvariantCulture);
        Require(model.CanConfirm, "Real host could not prepare a review.");
        return model;
    }

    private static async Task MustReject(Func<Task> action)
    {
        try { await action(); }
        catch (InvalidOperationException) { return; }
        throw new InvalidOperationException("Expected operation to fail closed.");
    }

    private sealed class RewardHostOwner : ISr5CareerCheckpointOwnerAuthority
    {
        public Guid CurrentOwnerId { get; set; }
    }

    private sealed class RewardRefreshObservationProbe(OwnerContextStamp expectedOwner,
        CharacterWorkspaceId expectedWorkspace) : IOwnerBoundWorkspaceRefreshObservationClient
    {
        internal int Calls;
        internal bool IsActive;

        public async Task<T> ObserveWorkspaceRefreshAsync<T>(OwnerContextStamp owner, CharacterWorkspaceId workspaceId,
            Func<CancellationToken, Task<T>> refresh, CancellationToken cancellationToken)
        {
            Equal(expectedOwner, owner);
            Equal(expectedWorkspace, workspaceId);
            cancellationToken.ThrowIfCancellationRequested();
            Calls++;
            IsActive = true;
            try { return await refresh(cancellationToken); }
            finally { IsActive = false; }
        }
    }
}
