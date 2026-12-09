using System.Security.Cryptography;
using Chummer.Android.Platform;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;
using Chummer.Presentation;
using Chummer.Presentation.Overview;
using Chummer.Run.Contracts.Completion;

namespace Chummer.Android.Native;

internal sealed class ManualContactsReview(CharacterOverviewState display, CharacterCreationContactsRebasePreview preview)
{
    internal CharacterOverviewState Display { get; } = display;
    internal CharacterCreationContactsRebasePreview Preview { get; } = preview;
    internal string Key { get; } = Guid.NewGuid().ToString("N");
    internal bool Submitted { get; set; }
    internal bool Cancelled { get; set; }
}

public sealed partial class RunnerSessionCoordinator
{
    private readonly OwnerBoundCharacterCreationContactsRebaseService? _contactsRebaseService;

    internal Task<CharacterCreationContactResult<CharacterCreationContactsState>?> LoadContactsReplacementAsync(
        CharacterOverviewState display, CancellationToken ct)
        => WithWorkspaceActivationGateAsync(() => Task.Run<CharacterCreationContactResult<CharacterCreationContactsState>?>(() =>
        {
            if (_contactsRebaseService is null || display.DisplayOwnerContext is not { } owner
                || display.WorkspaceId is not { } workspace || !IsCreationCatalogDisplayCurrent(display)) return null;
            var result = _contactsRebaseService.Load(owner, new(workspace), ct);
            if (result.Outcome == OwnerBoundCharacterCreationContactsRebaseService.NotApplicable) return null;
            return IsCreationCatalogDisplayCurrent(display) ? result
                : new(CharacterCreationContactOutcomes.Conflict, null, [CharacterCreationContactsBlockers.StaleWorkspaceRevision]);
        }, ct), ct);

    // Signed roster and current local export are comparison inputs. The account
    // operation independently re-observes live campaign authority for this phase.
    // This path never opens, resumes or submits an AI request.
    private async Task<AndroidAccountLinkService.NativeCampaignOperation?> AdmitContactsReplacementAsync(
        CharacterOverviewState display, CharacterCreationCampaignPhase phase, Func<bool> current, CancellationToken ct)
    {
        if (_account is not AndroidAccountLinkService account || display.DisplayOwnerContext is not { } owner
            || display.WorkspaceId is not { } workspace || _completionContinuationExporter is null
            || _nativeCompletionReader is null || !current()
            || await ReadNativePendingCompletionAsync(owner, ct).ConfigureAwait(false)) return null;
        await RefreshContinuationCatalogAsync(ct, includeCampaigns: false).ConfigureAwait(false);
        var catalog = Volatile.Read(ref _continuationCatalog);
        var matches = catalog?.Items.Where(row => row.Character.WorkspaceId == workspace.Value).ToArray();
        if (!current() || catalog?.Owner != owner || matches is not { Length: 1 }
            || matches[0] is not { Continuation: { } remote, RemoteRevision: >= 1, ServerToken: { } token } selected)
            return null;
        var exported = _completionContinuationExporter.Export(owner, workspace);
        if (!exported.Success || exported.Value?.SnapshotDigest != remote.SnapshotDigest
            || remote.Snapshot.Workspace.ContentRevision != display.ContentRevision
            || remote.Snapshot.Workspace.SavedRevision != display.SavedRevision || !current()) return null;
        var bytes = WorkspaceContinuationCodec.Encode(exported.Value!, WorkspaceContinuationTransport.MaximumCanonicalBytes);
        WorkspaceContinuationCompletionResult observed;
        try
        {
            observed = _nativeCompletionReader.EvaluateCompletionInputs(owner, bytes,
                WorkspaceContinuationTransport.MaximumCanonicalBytes, CharacterCreationCompletionReviewSchemas.RuleSourceExecutionV4,
                static (loaded, _) => loaded, ct, sourcebookSelection: true);
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
        if (!observed.Success || observed.Identity is not { } identity || !current()) return null;
        var selection = new CompletionRoundSelection(selected.Character.WorkspaceId,
            selected.RemoteRevision!.Value, token, remote.SnapshotDigest);
        return await account.AdmitNativeCampaignOperationAsync(owner, selection, identity, current, ct,
            admittedPhase: phase, purchaseExecution: true, sourcebookSelection: true,
            nativeResultSchema: CompletionNativeCampaignProtocol.ResultSchema).ConfigureAwait(false);
    }

    internal Task<(ManualContactsReview? Review, IReadOnlyList<string> Blockers)> PreviewContactsReplacementAsync(
        CharacterOverviewState display, CharacterCreationContactPreviewRequest request, Func<bool> pageCurrent, CancellationToken ct)
        => WithWorkspaceActivationGateAsync(async () =>
        {
            bool Current() => !ct.IsCancellationRequested && pageCurrent() && IsCreationCatalogDisplayCurrent(display);
            if (_contactsRebaseService is null || display.DisplayOwnerContext is not { } owner || !Current())
                return ((ManualContactsReview?)null, (IReadOnlyList<string>)[CharacterCreationContactsBlockers.StaleWorkspaceRevision]);
            // Resolve selections/sources before minting the short-lived campaign
            // operation. No review or write authority exists in this preparation.
            var selected = await Task.Run(() => _contactsRebaseService.PrepareRebase(owner, request, ct), ct);
            if (selected.Value is not { } selection || selected.Blockers.Count != 0 || !Current())
                return ((ManualContactsReview?)null, selected.Blockers);
            CharacterCreationContactsRebasePreparation calculation;
            using (var operation = await AdmitContactsReplacementAsync(display, CharacterCreationCampaignPhase.Review, Current, ct))
            {
                if (operation is null) return ((ManualContactsReview?)null,
                    (IReadOnlyList<string>)[CharacterCreationCampaignExecutionContext.Blocker]);
                var prepared = await Task.Run(() => Current() ? _contactsRebaseService.PrepareRebaseReview(owner, selection, operation, ct)
                    : new(CharacterCreationFoundationOutcomes.Blocked, null, [CharacterCreationContactsBlockers.StaleWorkspaceRevision]), ct);
                if (prepared.Value is not { } value || prepared.Blockers.Count != 0 || !Current())
                    return ((ManualContactsReview?)null, prepared.Blockers);
                calculation = value;
            }
            // Publish only after a new operation re-observes live authority.
            using var publication = await AdmitContactsReplacementAsync(display, CharacterCreationCampaignPhase.Review, Current, ct);
            if (publication is null) return ((ManualContactsReview?)null,
                (IReadOnlyList<string>)[CharacterCreationCampaignExecutionContext.Blocker]);
            var result = await Task.Run(() => Current() ? _contactsRebaseService.CompleteRebase(owner, calculation, publication, ct)
                : new(CharacterCreationFoundationOutcomes.Blocked, null, [CharacterCreationContactsBlockers.StaleWorkspaceRevision]), ct);
            return (result.Value is { } preview && result.Blockers.Count == 0 && Current()
                ? new ManualContactsReview(display, preview) : null, result.Blockers);
        }, ct);

    internal Task<CharacterCreationFoundationResult<CharacterCreationCompletionDraftReceipt>> ConfirmContactsReplacementAsync(
        ManualContactsReview handle, bool explicitlyConfirmed, Func<bool> pageCurrent, CancellationToken ct)
        => WithWorkspaceActivationGateAsync(async () =>
        {
            bool Current() => !ct.IsCancellationRequested && pageCurrent() && !handle.Cancelled
                && IsCreationCatalogDisplayCurrent(handle.Display);
            if (!explicitlyConfirmed || handle.Submitted || !Current() || _contactsRebaseService is null
                || handle.Display.DisplayOwnerContext is not { } owner)
                return CompletionUnavailable<CharacterCreationCompletionDraftReceipt>();
            handle.Submitted = true; // one dispatch; uncertainty uses the durable receipt-only recovery route
            CharacterCreationCompletionDraftApplyComputation calculation;
            using (var preparation = await AdmitContactsReplacementAsync(handle.Display, CharacterCreationCampaignPhase.Review, Current, ct))
            {
                if (preparation is null) return CompletionUnavailable<CharacterCreationCompletionDraftReceipt>(CharacterCreationCampaignExecutionContext.Blocker);
                var prepared = await Task.Run(() => Current()
                    ? _contactsRebaseService.PrepareConfirmRebase(owner, handle.Preview, handle.Key, true, preparation, ct)
                    : CompletionUnavailable<CharacterCreationCompletionDraftApplyComputation>(), ct);
                if (prepared.Value is not { } value || prepared.Blockers.Count != 0 || !Current())
                    return new(prepared.Outcome, null, prepared.Blockers);
                calculation = value;
            }
            using var operation = await AdmitContactsReplacementAsync(handle.Display, CharacterCreationCampaignPhase.Apply, Current, ct);
            if (operation is null) return CompletionUnavailable<CharacterCreationCompletionDraftReceipt>(CharacterCreationCampaignExecutionContext.Blocker);
            var review = handle.Preview.Review;
            var command = new CharacterCreationCompletionDraftApplyRequest(CharacterCreationCompletionDraftApplyRequest.SchemaV1,
                review, handle.Key, true);
            var custody = CaptureCompletionCustody(owner, command);
            if (!Current() || !RetainDurableCompletionOperation(handle.Display, CompletionOperationMode.Draft, review, handle.Key, custody))
                return CompletionUnavailable<CharacterCreationCompletionDraftReceipt>();
            try
            {
                var result = await Task.Run(() => Current()
                    ? _contactsRebaseService.ConfirmRebasePrepared(owner, handle.Preview, handle.Key, true, calculation, operation, ct)
                    : CompletionUnavailable<CharacterCreationCompletionDraftReceipt>(), ct);
                if (result.Value is not { } receipt) return result;
                if (!ColdDraftMatches(custody, receipt)) return DraftOutcomeUnknown();
                if (_presenter is not IOwnerBoundWorkspaceRefreshPresenter refresh)
                    return result with { Blockers = [CharacterCreationFinalizationBlockers.PostCommitReopenRequired] };
                await refresh.LoadAsync(owner, receipt.WorkspaceId, ct);
                if (State.DisplayOwnerContext != owner || State.WorkspaceId != receipt.WorkspaceId
                    || State.ContentRevision != receipt.ContentRevision || State.SavedRevision != receipt.SavedRevision)
                    return result with { Blockers = [CharacterCreationFinalizationBlockers.PostCommitReopenRequired] };
                await SyncShellAsync(ct);
                if (_damageJournalOwnerAccessor is IOwnerContextLeaseAccessor authority && authority.TryAcquire(owner, out var lease))
                    using (lease)
                        if (lease?.Stamp == owner) _completionCustody!.Retire(custody);
                return result;
            }
            catch (Exception error) when (error is not OutOfMemoryException) { return DraftOutcomeUnknown(); }
            finally
            {
                // Unresolved durable custody becomes visible to ordinary cold receipt
                // recovery immediately; no hidden in-process handle can cause replay.
                lock (_completionPendingSync) _completionPending.RemoveAll(row => ReferenceEquals(row.Review, review));
            }
        }, ct);
}
