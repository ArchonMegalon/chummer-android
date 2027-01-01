using System.Security.Cryptography;
using System.Globalization;
using System.Text.RegularExpressions;
using Chummer.Contracts.Characters;
using Chummer.Android.Platform;
using Chummer.Application.Owners;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Workspaces;
using Chummer.Presentation;
using Chummer.Presentation.Overview;

namespace Chummer.Android.Native;

/// <summary>A local, disposable review handle; visible metadata is not write authority.</summary>
public sealed class NativeWorkspaceContinuationReview : IDisposable
{
    private int _consumed;
    private int _displayRetired;
    internal bool IsDisplayCurrent
    {
        get
        {
            if (Volatile.Read(ref _consumed) != 0 || Volatile.Read(ref _displayRetired) != 0) return false;
            if (!Issuer.IsContinuationReviewCurrent(this)) Interlocked.Exchange(ref _displayRetired, 1);
            return Volatile.Read(ref _displayRetired) == 0 && Volatile.Read(ref _consumed) == 0;
        }
    }
    internal RunnerSessionCoordinator Issuer { get; }
    internal OwnerContextStamp Owner { get; }
    internal WorkspaceContinuationExport Expected { get; }
    internal WorkspaceSessionState Selection { get; }
    internal IWorkspaceContinuationReview CoreReview { get; }
    public WorkspaceContinuationRestoreResult Result => CoreReview.Result;
    public bool IncludesRuleEnvironment => CoreReview is IWorkspaceRuleEnvironmentReview;
    public WorkspaceRuleUpdatePreview? RuleUpdatePreview => (CoreReview as IWorkspaceRuleEnvironmentReview)?.UpdatePreview;
    internal AndroidWorkspaceContinuationItem? RemoteSelection { get; init; }
    internal AndroidAccountLinkService.RuleEnvironmentReviewAuthority? OriginAuthority { get; init; }
    internal Guid? SavedAlternativeOperation { get; init; }
    public bool CanConfirm => Volatile.Read(ref _consumed) == 0
        && Result.Outcome is WorkspaceContinuationRestoreOutcome.Available or WorkspaceContinuationRestoreOutcome.AlreadyCurrent;
    public long ContentRevision => Expected.Snapshot.Workspace.ContentRevision;
    public long SavedRevision => Expected.Snapshot.Workspace.SavedRevision;
    internal NativeWorkspaceContinuationReview(RunnerSessionCoordinator issuer, OwnerContextStamp owner,
        WorkspaceContinuationExport expected, WorkspaceSessionState selection, IWorkspaceContinuationReview coreReview)
        => (Issuer, Owner, Expected, Selection, CoreReview) = (issuer, owner, expected, selection, coreReview);
    internal bool TryClaim(RunnerSessionCoordinator issuer) => ReferenceEquals(Issuer, issuer)
        && Interlocked.CompareExchange(ref _consumed, 1, 0) == 0;
    public void Dispose()
    {
        Interlocked.Exchange(ref _consumed, 1); CoreReview.Dispose();
        if (RemoteSelection?.RuleEnvironment is { } transfer) Issuer.ReleaseEnvironmentReview(transfer);
    }
}

/// <summary>The Core result survives failure or cancellation of screen activation.</summary>
public sealed record NativeWorkspaceContinuationOpenResult(
    WorkspaceContinuationRestoreResult Restore,
    NativeWorkspaceActivationReceipt? Activation);

public sealed partial class RunnerSessionCoordinator
{
    private readonly IOwnerBoundWorkspaceRuleEnvironmentClient? _ruleEnvironments;
    private readonly AndroidRuleEnvironmentTransferJournal? _ruleEnvironmentJournal;
    private readonly AndroidWorkspaceContinuationRoamingSync? _continuationRoaming;

    private string? ContinuationSyncProgress
        => _syncDisplay is { ProgressIdentity: { } operation } display
            && IsSyncDisplayCurrent(display) && ReferenceEquals(_notice, display.Text)
            && TryCaptureWorkspaceOwner(out var captured) && captured is { IsValid: true } owner
            && State.WorkspaceId is { } workspaceId
            ? _continuationRoaming?.GetDisplayProgressMessage(owner, workspaceId, operation) : null;

    private void OnContinuationSyncProgressChanged(object? sender, EventArgs e) => NotifyChanged();
    private sealed record ContinuationCatalog(OwnerContextStamp Owner, IReadOnlyList<AndroidWorkspaceContinuationItem> Items)
    {
        internal long LoadedAt { get; } = Environment.TickCount64;
    }
    private ContinuationCatalog? _continuationCatalog;
    private long _continuationCatalogGeneration;
    private readonly SemaphoreSlim _linkedDataRefreshGate = new(1, 1);

    // Roster admission above still rejects duplicate refresh actions. This
    // narrower gate serializes signed catalog and Starter reads in either
    // order, including reloads that bypass the automatic roster shortcut.
    private readonly SemaphoreSlim _linkedAccountReadGate = new(1, 1);

    internal async Task<IDisposable> EnterLinkedAccountReadAsync(CancellationToken cancellationToken)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token, cancellationToken);
        if (!await _linkedAccountReadGate.WaitAsync(TimeSpan.FromSeconds(30), lifetime.Token).ConfigureAwait(false))
            throw new TimeoutException();
        return new LinkedAccountRead(_linkedAccountReadGate);
    }

    private sealed class LinkedAccountRead(SemaphoreSlim gate) : IDisposable
    {
        private SemaphoreSlim? _gate = gate;
        public void Dispose() => Interlocked.Exchange(ref _gate, null)?.Release();
    }

    public bool OnlineRunnersLoaded => Volatile.Read(ref _continuationCatalog) is { } catalog
        && IsContinuationOwnerCurrent(catalog.Owner);

    internal OwnerContextStamp? LinkedRosterOwner
        => _account.Snapshot.IsLinked && TryCaptureWorkspaceOwner(out var captured)
            && captured is { IsValid: true } owner && !owner.Owner.IsLocalSingleUser ? owner : null;

    // A recent signed list (including an empty one) also satisfies a tab switch.
    internal bool NeedsOnlineRoster(OwnerContextStamp owner)
        => Volatile.Read(ref _continuationCatalog) is not { } current
            || current.Owner != owner || Environment.TickCount64 - current.LoadedAt >= 60_000;

    internal Task LoadOnlineRosterAsync(OwnerContextStamp owner, CancellationToken ct)
        => RunAccountCatalogRefreshAsync(TimeSpan.FromSeconds(30), false, ct, owner);

    public Task RefreshOnlineRunnersAsync(CancellationToken cancellationToken = default)
        => RunAccountCatalogRefreshAsync(TimeSpan.FromSeconds(30), includeCampaigns: false, cancellationToken);

    private Task RefreshLinkedDataWithBudgetAsync(TimeSpan timeout, CancellationToken ct)
        => RunAccountCatalogRefreshAsync(timeout, includeCampaigns: true, ct);

    private async Task RunAccountCatalogRefreshAsync(TimeSpan timeout, bool includeCampaigns, CancellationToken ct,
        OwnerContextStamp? automaticOwner = null)
    {
        using var budget = new CancellationTokenSource(timeout);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(ct, _lifetime.Token, budget.Token);
        if (automaticOwner is not null)
            await _linkedDataRefreshGate.WaitAsync(cancellation.Token);
        else if (!await _linkedDataRefreshGate.WaitAsync(0, cancellation.Token))
            throw new InvalidOperationException(PhoneStrings.Get("AccountDataAlreadyLoading", "Account data is already loading."));
        try
        {
            if (automaticOwner is { } expected && (LinkedRosterOwner != expected || !NeedsOnlineRoster(expected))) return;
            // SecureStorage/Keystore and signed-response processing can execute
            // synchronously before their first await. Keep the whole chain, not
            // only the runner-list step, off the Android UI context. This is one
            // total budget, not a fresh allowance for each chained request.
            await RefreshContinuationCatalogAsync(cancellation.Token, includeCampaigns, automaticOwner);
        }
        catch (OperationCanceledException) when (budget.IsCancellationRequested && !ct.IsCancellationRequested
            && !_lifetime.IsCancellationRequested)
        {
            throw new TimeoutException(PhoneStrings.Get("AccountDataLoadTimedOut",
                "Account data could not be loaded in time. Local runners are unchanged. Please try again later."));
        }
        finally { _linkedDataRefreshGate.Release(); }
    }

    private bool IsContinuationOwnerCurrent(OwnerContextStamp original)
        => TryCaptureWorkspaceOwner(out OwnerContextStamp? current) && current == original && original.IsValid;

    public bool IsWorkspaceActivationCurrent(NativeWorkspaceActivationReceipt? receipt, NativeWorkspaceActivationKind kind)
        => receipt?.Matches(State, kind) == true
            && (receipt.OriginalOwner is not { } original || IsContinuationOwnerCurrent(original));

    public bool HasCompleteOnlineContinuation(AndroidOnlineCharacter character)
    {
        var catalog = Volatile.Read(ref _continuationCatalog);
        return catalog is not null && IsContinuationOwnerCurrent(catalog.Owner)
            && catalog.Items.Any(item => ReferenceEquals(item.Character, character) && (item.Continuation is not null || item.RuleEnvironment is not null));
    }

    private void RetireContinuationCatalogOnAccountChange()
    {
        var catalog = Volatile.Read(ref _continuationCatalog);
        if (catalog is not null && !IsContinuationOwnerCurrent(catalog.Owner))
        {
            Interlocked.Increment(ref _continuationCatalogGeneration);
            Interlocked.Exchange(ref _continuationCatalog, null);
            _onlineCharacters = [];
            _groups = [];
            _chronicles = [];
        }
        // A real credential transition must rebind the local Shell as well as
        // its online cards. It does not adopt or delete another owner's files.
        if (_initialized && !IsWorkspaceOwnerInitialized()) _workspaceOwnerInitializationPending = true;
    }

    private async Task RefreshContinuationCatalogAsync(CancellationToken ct, bool includeCampaigns,
        OwnerContextStamp? automaticOwner = null)
    {
        // Queue before dispatch so cancellation can drop a waiting read without
        // ever starting account work. Keep the signed chain off the UI thread.
        using var read = await EnterLinkedAccountReadAsync(ct).ConfigureAwait(false);
        await Task.Run(() => ReadContinuationCatalogAsync(ct, includeCampaigns, automaticOwner), ct).ConfigureAwait(false);
    }

    private async Task ReadContinuationCatalogAsync(CancellationToken ct, bool includeCampaigns,
        OwnerContextStamp? automaticOwner)
    {
        ct.ThrowIfCancellationRequested();
        if (automaticOwner is { } queued && LinkedRosterOwner != queued) return;
        if (_account is AndroidAccountLinkService linkedAccount)
            await linkedAccount.InitializeForAuthenticatedRequestAsync(ct);
        else
            await _account.InitializeAsync(ct);
        ct.ThrowIfCancellationRequested();
        if (automaticOwner is { } expected && LinkedRosterOwner != expected) return;
        long generation = Interlocked.Increment(ref _continuationCatalogGeneration);
        if (!_account.Snapshot.IsLinked || _account is not IAndroidWorkspaceContinuationTransport transport
            || !TryCaptureWorkspaceOwner(out OwnerContextStamp? captured) || captured is not { IsValid: true } original)
        {
            Interlocked.Exchange(ref _continuationCatalog, null);
            _onlineCharacters = [];
            _groups = [];
            _chronicles = [];
            NotifyChanged();
            return;
        }
        if (automaticOwner is not null && automaticOwner != original) return;
        // Core carrier validation may cover many bounded snapshots. Keep JSON,
        // history and digest work off the Android synchronization context.
        string? selectedGroupId = includeCampaigns
            ? Preferences.Default.Get(SelectedGroupPreferenceKey, string.Empty) : null;
        // Both signed reads durably admit an anti-replay packet at Hub. Parallel
        // requests compete for that store's commit gate and consume each other's
        // HTTP deadlines. Sequence them; this never retries a failed request.
        var characters = await Task.Run(() => transport.ListContinuationsAsync(original, ct), ct);
        if (!IsContinuationOwnerCurrent(original) || Volatile.Read(ref _continuationCatalogGeneration) != generation) return;
        ct.ThrowIfCancellationRequested();
        // Loading runners must not depend on campaign services. A slow group
        // or chronicle read must not discard a completed, admitted roster.
        // Campaign/account refresh keeps its existing complete-catalog behavior.
        IReadOnlyList<AndroidLinkedGroup> groups = includeCampaigns ? await _account.ListGroupsAsync(ct) : [];
        if (!IsContinuationOwnerCurrent(original) || Volatile.Read(ref _continuationCatalogGeneration) != generation) return;
        var catalog = new ContinuationCatalog(original, characters.ToArray());
        var selected = groups.FirstOrDefault(group => group.GroupId == selectedGroupId) ?? groups.FirstOrDefault();
        IReadOnlyList<AndroidChronicleProject> chronicles = selected is not null
            ? await _account.ListChroniclesAsync(selected.GroupId, ct) : [];
        ct.ThrowIfCancellationRequested();
        if (_account is not AndroidAccountLinkService actual) return;
        var authority = new AndroidAccountOwnerContextAccessor(actual);
        if (!authority.TryAcquire(original, out var lease)) return;
        using (lease)
        {
            ct.ThrowIfCancellationRequested();
            if (Volatile.Read(ref _continuationCatalogGeneration) != generation
                || (includeCampaigns && Preferences.Default.Get(SelectedGroupPreferenceKey, string.Empty) != selectedGroupId)) return;
            // One synchronous credential lease closes the account-transition
            // race at publication; no network or notification runs under it.
            if (includeCampaigns)
            {
                _groups = groups;
                _chronicles = chronicles;
            }
            Interlocked.Exchange(ref _continuationCatalog, catalog);
            _onlineCharacters = catalog.Items.Select(item => item.Character).ToArray();
        }
        NotifyChanged();
    }

    // Diagnostic overlay only; calls disappear unless Root enables this symbol.
    [System.Diagnostics.Conditional("CHUMMER_NATIVE_RULE_UPDATE_TIMING3120")]
    private static void TraceReviewStage3120(string stage)
    {
        try
        {
            foreach (System.Diagnostics.TraceListener listener in System.Diagnostics.Trace.Listeners)
                listener.WriteLine(stage, "Chummer.RuleUpdate3120");
        }
        catch (Exception)
        {
            // Observation must never prevent lease release or change a Core result.
            // Missing markers leave diagnosis incomplete; they are never a PASS.
        }
    }

    private long _onlineReviewGeneration;

    public Task<NativeWorkspaceContinuationReview?> ReviewOnlineAsync(
        AndroidOnlineCharacter character, CancellationToken ct = default)
        => ReviewOnlineAsync(character, ct, null);

    internal async Task<NativeWorkspaceContinuationReview?> ReviewOnlineAsync(
        AndroidOnlineCharacter character, CancellationToken ct, IProgress<OnlineRunnerReviewUpdate>? progress)
    {
        ArgumentNullException.ThrowIfNull(character);
        long operation = Interlocked.Increment(ref _onlineReviewGeneration);
        var catalog = Volatile.Read(ref _continuationCatalog);
        var item = catalog?.Items.SingleOrDefault(item => ReferenceEquals(item.Character, character));
        if (catalog is null || item is null || item.Continuation is null && item.RuleEnvironment is null
            || item.RuleEnvironment is not null && (_ruleEnvironments is null || _ruleEnvironmentJournal is null
                || _presenter is not IOwnerBoundWorkspaceRuleEnvironmentPresenter)
            || !IsContinuationOwnerCurrent(catalog.Owner)
            || _client is not IOwnerBoundWorkspaceContinuationClient continuation
            || _presenter is not IOwnerBoundWorkspaceContinuationPresenter)
        {
            _notice = PhoneStrings.Get("OnlineContinuationUnavailable", "This runner has no complete restorable workspace. Refresh or upload it from a supported client.");
            NotifyChanged();
            return null;
        }
        WorkspaceSessionState selection = State.Session;
        bool observing = true;
        bool Current() => Volatile.Read(ref observing) && !ct.IsCancellationRequested && !_lifetime.IsCancellationRequested
            && operation == Volatile.Read(ref _onlineReviewGeneration)
            && ReferenceEquals(Volatile.Read(ref _continuationCatalog), catalog)
            && IsContinuationSelectionCurrent(catalog.Owner, selection);
        void Observe(AndroidRuleEnvironmentReadProgress value)
        {
            if (Current()) progress?.Report(new(value, Current));
        }
        var observer = new RuleEnvironmentReadObserver(Observe);
        if (item.RuleEnvironment is { } downloading)
            Observe(new(AndroidRuleEnvironmentReadPhase.Downloading, 0, downloading.ByteLength, 0, downloading.ChunkCount));
        TraceReviewStage3120("review.activation-wait3120");
        await _workspaceActivationGate.WaitAsync(ct);
        TraceReviewStage3120("review.activation-acquired3120");
        byte[]? bytes = null;
        IWorkspaceContinuationReview? review = null;
        try
        {
            if (!Current()) return null;
            TraceReviewStage3120("review.restore-check3120");
            if (_ruleEnvironmentJournal is not null && _ruleEnvironments is not null
                && await Task.Run(() => _ruleEnvironmentJournal.ReadRestore(catalog.Owner, new(character.WorkspaceId)), ct) is { } pending)
            {
                var recovered = await RecoverSavedRestoreAsync(catalog.Owner, pending, ct);
                if (IsContinuationOwnerCurrent(catalog.Owner)) SetSavedRestoreNotice(recovered);
                return null;
            }
            TraceReviewStage3120("review.restore-checked3120");
            if (item.RuleEnvironment is { } environment)
            {
                if (_account is not IAndroidWorkspaceContinuationTransport transport) return null;
                TraceReviewStage3120("review.download3120");
                // Parsing chunks and checking the absolute digest/origin may be
                // synchronous. Keep Home's UI timer free while the same guarded
                // read operation runs; the transport still owns its four readers.
                bytes = await Task.Run(() => transport.DownloadRuleEnvironmentAsync(catalog.Owner, item, ct, observer), ct);
                TraceReviewStage3120("review.download-return3120");
                if (!Current()) return null;
                TraceReviewStage3120("review.private-client3120");
                Observe(new(AndroidRuleEnvironmentReadPhase.Verifying, environment.ByteLength, environment.ByteLength,
                    environment.ChunkCount, environment.ChunkCount));
                var privateReview = await _ruleEnvironments!.ReviewAsync(catalog.Owner, bytes, environment, ct);
                TraceReviewStage3120("review.private-client-return3120");
                review = privateReview;
                if (!Current()) return null;
                var privateHandle = new NativeWorkspaceContinuationReview(this, catalog.Owner, privateReview.Expected, selection, privateReview)
                {
                    RemoteSelection = item,
                    OriginAuthority = (_account as AndroidAccountLinkService)?.CaptureRuleEnvironmentReviewAuthority(catalog.Owner, item, bytes)
                };
                review = null;
                return privateHandle;
            }
            Observe(new(AndroidRuleEnvironmentReadPhase.Verifying, 0, 0, 0, 0));
            bytes = await Task.Run(() => WorkspaceContinuationTransport.Encode(item.Continuation!, WorkspaceContinuationTransport.MaximumWireBytes), ct);
            if (!Current()) return null;
            // A private decode prevents caller-mutable auxiliary/history arrays
            // from becoming the screen's expected state after confirmation.
            var expected = await Task.Run(() => WorkspaceContinuationTransport.TryDecodeCandidate(bytes, WorkspaceContinuationTransport.MaximumWireBytes, out var candidate)
                ? candidate : null, ct);
            if (expected is null || !Current()) return null;
            review = await continuation.ReviewContinuationAsync(catalog.Owner, bytes, ct);
            if (!Current()) return null;
            if (review.Result.Outcome == WorkspaceContinuationRestoreOutcome.Available
                && review.SnapshotDigest != expected!.SnapshotDigest) return null;
            if (review.Result.Outcome == WorkspaceContinuationRestoreOutcome.AlreadyCurrent
                && review.Result.Target?.SnapshotDigest != expected!.SnapshotDigest) return null;
            var handle = new NativeWorkspaceContinuationReview(this, catalog.Owner, expected, selection, review)
            { RemoteSelection = item };
            review = null;
            return handle;
        }
        finally
        {
            Volatile.Write(ref observing, false);
            review?.Dispose();
            if (bytes is not null) CryptographicOperations.ZeroMemory(bytes);
            TraceReviewStage3120("review.activation-release3120");
            _workspaceActivationGate.Release();
            TraceReviewStage3120("review.notify3120");
            NotifyChanged();
            TraceReviewStage3120("review.notify-return3120");
        }
    }

    public async Task<NativeWorkspaceContinuationOpenResult> ConfirmOnlineAsync(
        NativeWorkspaceContinuationReview review, bool explicitlyConfirmed, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(review);
        if (!review.TryClaim(this)) return new(new(WorkspaceContinuationRestoreOutcome.ReviewConsumed), null);
        if (!explicitlyConfirmed) { review.Dispose(); return new(new(WorkspaceContinuationRestoreOutcome.Canceled), null); }
        WorkspaceContinuationRestoreResult result = new(WorkspaceContinuationRestoreOutcome.Unavailable);
        try
        {
            await _workspaceActivationGate.WaitAsync(ct);
        }
        catch { review.Dispose(); throw; }
        try
        {
            if (!IsContinuationSelectionCurrent(review.Owner, review.Selection)
                || _client is not IOwnerBoundWorkspaceContinuationClient continuation
                || _presenter is not IOwnerBoundWorkspaceContinuationPresenter presenter)
                return new(new(WorkspaceContinuationRestoreOutcome.Conflict, ReopenRequired: true), null);
            if (review.CoreReview is IWorkspaceRuleEnvironmentReview privateReview)
            {
                if (_ruleEnvironments is null || _ruleEnvironmentJournal is null
                    || review.RemoteSelection is null && review.SavedAlternativeOperation is null)
                    return new(new(WorkspaceContinuationRestoreOutcome.Unavailable), null);
                if (await Task.Run(() => _ruleEnvironmentJournal.ReadRestore(review.Owner, privateReview.Transfer.Binding.WorkspaceId), ct) is { } pending)
                {
                    result = await RecoverSavedRestoreAsync(review.Owner, pending, ct);
                    if (IsContinuationOwnerCurrent(review.Owner)) SetSavedRestoreNotice(result);
                    return new(result, null);
                }
                if (review.RemoteSelection is { } selected)
                {
                    if (_account is not IAndroidWorkspaceContinuationTransport transport)
                        return new(new(WorkspaceContinuationRestoreOutcome.Unavailable), null);
                    if (_account is AndroidAccountLinkService linked
                        && privateReview.Result.Outcome == WorkspaceContinuationRestoreOutcome.Available)
                    {
                        try
                        {
                            // Fresh exact-history READ only, before the original restore journal or
                            // first mutation. Core still validates the same review at its final fence.
                            await linked.RefreshRuleEnvironmentReviewAuthorityAsync(review.Owner, selected, review.OriginAuthority, ct);
                        }
                        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException
                            or InvalidOperationException or System.Net.Http.HttpRequestException or System.Text.Json.JsonException)
                        {
                            return new(new(WorkspaceContinuationRestoreOutcome.Rejected,
                                Blockers: ["selected-origin-authority-unavailable"]), null);
                        }
                        if (!IsContinuationSelectionCurrent(review.Owner, review.Selection))
                            return new(new(WorkspaceContinuationRestoreOutcome.Conflict), null);
                    }
                    // Recheck the selected remote revision after any authority read.
                    var current = await transport.ListContinuationsAsync(review.Owner, ct);
                    if (!IsContinuationSelectionCurrent(review.Owner, review.Selection)
                        || !current.Any(item => item.Character.WorkspaceId == selected.Character.WorkspaceId
                            && item.RemoteRevision == selected.RemoteRevision && item.ServerToken == selected.ServerToken
                            && item.RuleEnvironment == selected.RuleEnvironment))
                        return new(new(WorkspaceContinuationRestoreOutcome.Conflict, Blockers: ["selected-remote-environment-changed"]), null);
                }
                else if (review.SavedAlternativeOperation is null
                    || privateReview.UpdatePreview?.RestoresSavedAlternative != true)
                    return new(new(WorkspaceContinuationRestoreOutcome.Conflict), null);
                if (!IsContinuationSelectionCurrent(review.Owner, review.Selection))
                    return new(new(WorkspaceContinuationRestoreOutcome.Conflict), null);
                result = await ConfirmRuleEnvironmentAsync(review.Owner, review.Selection, privateReview, ct, review.RemoteSelection);
            }
            else result = review.Result.Outcome == WorkspaceContinuationRestoreOutcome.AlreadyCurrent
                ? review.Result
                : await continuation.ConfirmContinuationAsync(review.Owner, review.CoreReview, true, ct);
            if (result.Outcome is not (WorkspaceContinuationRestoreOutcome.Applied
                or WorkspaceContinuationRestoreOutcome.Recovered or WorkspaceContinuationRestoreOutcome.AlreadyCurrent))
                return new(result, null);

            // Confirmed storage precedes display. Capture the exact remote base
            // now so the first phone edit can return through the existing CAS
            // transport, even if the subsequent display activation fails.
            bool syncBaseReady = true;
            if (_continuationRoaming is not null && review.RemoteSelection is { } adoptedRemote)
            {
                // Private Confirm journals the downloaded identity separately
                // from Core's proposed local revision and recovers its receipt.
                syncBaseReady = review.CoreReview is IWorkspaceRuleEnvironmentReview privateAdoption
                    && privateAdoption.OperationId != Guid.Empty
                    ? _ruleEnvironmentJournal?.ReadRestore(review.Owner, review.Expected.Snapshot.Workspace.Id) is null
                    : await _continuationRoaming.RecordAdoptedRemoteAsync(review.Owner, adoptedRemote, ct);
            }

            bool activated = review.CoreReview is IWorkspaceRuleEnvironmentReview environmentReview
                ? _presenter is IOwnerBoundWorkspaceRuleEnvironmentPresenter privatePresenter
                    && await privatePresenter.ActivateRuleEnvironmentAsync(review.Owner, environmentReview.Transfer, review.Expected, result.Receipt, ct)
                : await presenter.ActivateContinuationAsync(review.Owner, review.Expected, result.Receipt, ct);
            if (!activated || !IsContinuationOwnerCurrent(review.Owner))
            {
                _notice = PhoneStrings.Get("OnlineContinuationStored", "The workspace is stored locally. Reopen it to continue; do not repeat the restore.");
                return new(result, null);
            }
            var workspace = review.Expected.Snapshot.Workspace;
            await SyncShellAsync(ct);
            if (!IsContinuationOwnerCurrent(review.Owner) || State.WorkspaceId != workspace.Id
                || State.ContentRevision != workspace.ContentRevision || State.SavedRevision != workspace.SavedRevision)
                return new(result, null);
            RestorePlayState();
            if (!syncBaseReady)
                _notice = "The runner is stored locally. Check saved restores with the original account before syncing changes back; do not repeat the restore.";
            return new(result, new(NativeWorkspaceActivationKind.OnlineCharacter, workspace.Id)
            {
                OriginalOwner = review.Owner,
                ExpectedContentRevision = workspace.ContentRevision,
                ExpectedSavedRevision = workspace.SavedRevision
            });
        }
        catch (Exception ex) when (ex is not OutOfMemoryException
            && result.Outcome is WorkspaceContinuationRestoreOutcome.Applied or WorkspaceContinuationRestoreOutcome.Recovered)
        {
            // Postcommit display/cancellation failure cannot hide the durable
            // receipt, issue another write, or be reported as a failed restore.
            _notice = PhoneStrings.Get("OnlineContinuationStored", "The workspace is stored locally. Reopen it to continue; do not repeat the restore.");
            return new(result, null);
        }
        finally
        {
            review.Dispose();
            _workspaceActivationGate.Release();
            try { NotifyChanged(); }
            catch (Exception ex) when (ex is not OutOfMemoryException
                && result.Outcome is WorkspaceContinuationRestoreOutcome.Applied or WorkspaceContinuationRestoreOutcome.Recovered)
            {
                // A faulty view subscriber cannot replace the committed Core
                // result with an exception or make the caller replay a restore.
            }
        }
    }

    public static string DescribeRuleUpdate(WorkspaceRuleUpdatePreview preview)
        => RuleUpdateReviewPresentation.Revisions(preview) + "\n" + RuleUpdateReviewPresentation.Summary(preview)
            + "\n" + string.Join("\n", RuleUpdateReviewPresentation.SourceRows(preview)
                .Select(row => row.Title + "\n" + row.Detail));

    public async Task<IReadOnlyList<WorkspaceRuleUpdateAlternative>> ListSavedRuleAlternativesAsync(
        CharacterWorkspaceId id, CancellationToken ct = default)
    {
        if (_ruleEnvironments is null || !TryCaptureWorkspaceOwner(out var captured) || captured is not { IsValid: true }) return [];
        var owner = captured.Value;
        var result = await _ruleEnvironments.ListUpdateAlternativesAsync(owner, id, ct);
        return IsContinuationOwnerCurrent(owner) ? result : [];
    }

    public async Task<WorkspaceRuleUpdatePreview?> InspectSavedRuleAlternativeAsync(CharacterWorkspaceId id,
        Guid operation, CancellationToken ct = default)
    {
        if (_ruleEnvironments is null || !TryCaptureWorkspaceOwner(out var captured) || captured is not { IsValid: true }) return null;
        var owner = captured.Value;
        var preview = await _ruleEnvironments.InspectUpdateAlternativeAsync(owner, id, operation, ct);
        return IsContinuationOwnerCurrent(owner) ? preview : null;
    }

    public async Task<NativeWorkspaceContinuationReview?> ReviewSavedRuleAlternativeAsync(CharacterWorkspaceId id,
        Guid operation, CancellationToken ct = default)
    {
        if (_ruleEnvironments is null || _ruleEnvironmentJournal is null
            || _presenter is not IOwnerBoundWorkspaceRuleEnvironmentPresenter
            || !TryCaptureWorkspaceOwner(out var captured) || captured is not { IsValid: true }
            || State.WorkspaceId != id) return null;
        var owner = captured.Value;
        var selection = State.Session;
        await _workspaceActivationGate.WaitAsync(ct);
        IWorkspaceRuleEnvironmentReview? review = null;
        try
        {
            if (!IsContinuationSelectionCurrent(owner, selection)) return null;
            if (await Task.Run(() => _ruleEnvironmentJournal.ReadRestore(owner, id), ct) is { } pending)
            {
                var recovered = await RecoverSavedRestoreAsync(owner, pending, ct);
                if (IsContinuationOwnerCurrent(owner)) SetSavedRestoreNotice(recovered);
                return null;
            }
            review = await _ruleEnvironments.ReviewUpdateAlternativeAsync(owner, id, operation, ct);
            if (!IsContinuationSelectionCurrent(owner, selection) || review.WorkspaceId != id
                || review.UpdatePreview?.RestoresSavedAlternative != true) return null;
            var result = new NativeWorkspaceContinuationReview(this, owner, review.Expected, selection, review)
                { SavedAlternativeOperation = operation };
            review = null;
            return result;
        }
        finally { review?.Dispose(); _workspaceActivationGate.Release(); NotifyChanged(); }
    }

    private const string RuleUpdateDecision = "preserve-local-and-adopt-incoming/v1";
    private const string UnknownRuleUpdateMessage = "The update outcome is unknown. Use Check saved restore with the original account; do not repeat the update.";

    public static string RuleUpdateResultMessage(WorkspaceContinuationRestoreResult result)
        => result.RuleUpdate?.State switch
        {
            WorkspaceRuleUpdateState.Unknown => UnknownRuleUpdateMessage,
            WorkspaceRuleUpdateState.CommittedUpdate => "The incoming runner and rules were stored. The previous branch is preserved in Saved rule alternatives.",
            WorkspaceRuleUpdateState.PreservedBranchOnly => "The previous branch was preserved, but the update did not commit. Your current runner is unchanged. Review again before any new decision.",
            WorkspaceRuleUpdateState.NoMutation => "The update was not applied. Your current runner and rules are unchanged. Review the latest saved state before trying a new decision.",
            _ when result.Outcome is WorkspaceContinuationRestoreOutcome.Conflict or WorkspaceContinuationRestoreOutcome.Rejected
                or WorkspaceContinuationRestoreOutcome.ReviewExpired or WorkspaceContinuationRestoreOutcome.Canceled
                => "The saved runner, incoming selection, or account changed before the update. No update was applied. Review the latest state again.",
            _ => UnknownRuleUpdateMessage
        };

    // Both the update progress and the receipt are observations from Core. A
    // generic restore receipt alone cannot reconcile an update's durability.
    internal static WorkspaceContinuationRestoreResult ReconcileRuleUpdateResult(
        WorkspaceContinuationRestoreResult result, AndroidRuleEnvironmentTransferJournal.PendingRestore pending,
        WorkspaceRuleEnvironmentTransfer? reviewed, bool recovering)
    {
        if (pending.Decision == RuleUpdateDecision && result.RuleUpdate is { } progress
            && progress.OperationId == pending.OperationId && progress.AdmissionDigest == pending.AdmissionDigest
            && progress.Decision == pending.Decision)
        {
            // Core can propose a different local revision from the downloaded row.
            // Check that proposal when available. Even older restore journals retain
            // the exact source digest needed to reject a different rules closure.
            bool committed = progress.State == WorkspaceRuleUpdateState.CommittedUpdate
                && (result.Outcome == WorkspaceContinuationRestoreOutcome.Recovered
                    || !recovering && result.Outcome == WorkspaceContinuationRestoreOutcome.Applied)
                && result.Receipt is { } receipt && receipt.OperationId == pending.OperationId
                && receipt.AdmissionDigest == pending.AdmissionDigest
                && WorkspaceRuleEnvironmentTransfer.IsArchiveDigest(pending.ClosureDigest)
                && receipt.SourceDigest == pending.ClosureDigest
                && (reviewed is null ? recovering
                    : reviewed.IsValid(pending.Owner, pending.Workspace, receipt.SnapshotDigest)
                        && reviewed.Binding.ClosureDigest == pending.ClosureDigest
                        && reviewed.Binding.ContentRevision == receipt.ContentRevision
                        && reviewed.Binding.SavedRevision == receipt.SavedRevision);
            bool noReplacement = (progress.State is WorkspaceRuleUpdateState.NoMutation or WorkspaceRuleUpdateState.PreservedBranchOnly)
                && result.Receipt is null && (result.Outcome is WorkspaceContinuationRestoreOutcome.Conflict
                    or WorkspaceContinuationRestoreOutcome.Rejected or WorkspaceContinuationRestoreOutcome.Unavailable
                    or WorkspaceContinuationRestoreOutcome.ReviewConsumed or WorkspaceContinuationRestoreOutcome.ReviewExpired
                    or WorkspaceContinuationRestoreOutcome.RecoveryProofMissing or WorkspaceContinuationRestoreOutcome.Canceled);
            if (committed || noReplacement) return result;
        }
        // Preserve the original journal identity, never a contradictory response's
        // identity. Unknown is recovery-only and must not reach success/activation UI.
        return new(WorkspaceContinuationRestoreOutcome.Unavailable, Blockers: ["rule-update-outcome-requires-recovery"])
        {
            RuleUpdate = new(pending.OperationId, pending.AdmissionDigest, RuleUpdateDecision, WorkspaceRuleUpdateState.Unknown)
        };
    }

    // Only the thread that just created this entry can prove that Core has not
    // seen it yet. A restart, a missing receipt or a canceled Core task cannot.
    internal static Task<(AndroidRuleEnvironmentTransferJournal.PendingRestore? Identity, WorkspaceContinuationRestoreResult Result)>
        ConfirmAmendmentAsync(AndroidAccountLinkService account, AndroidRuleEnvironmentTransferJournal journal,
            OwnerContextStamp owner, WorkspaceRuleEnvironmentTransfer transfer, Guid operation, string admission,
            AndroidWorkspaceContinuationItem? remote, Func<bool> isCurrent,
            Func<AndroidRuleEnvironmentTransferJournal.PendingRestore, Task<WorkspaceContinuationRestoreResult>> confirm,
            CancellationToken ct)
    {
        return Task.Run(PrepareAndConfirmAsync, ct);

        async Task<(AndroidRuleEnvironmentTransferJournal.PendingRestore?, WorkspaceContinuationRestoreResult)> PrepareAndConfirmAsync()
        {
            var authority = new AndroidAccountOwnerContextAccessor(account);
            AndroidRuleEnvironmentTransferJournal.PendingRestore original;
            using (var wait = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                wait.CancelAfter(TimeSpan.FromSeconds(2));
                IOwnerContextLease? lease;
                try
                {
                    if (!authority.TryAcquireForImport(owner, wait.Token, out lease))
                        return (null, new(WorkspaceContinuationRestoreOutcome.Conflict, ReopenRequired: true));
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    return (null, new(WorkspaceContinuationRestoreOutcome.Unavailable, Blockers: ["restore-journal-owner-busy"]));
                }
                using (lease)
                {
                    if (!isCurrent() || ct.IsCancellationRequested)
                        return (null, new(WorkspaceContinuationRestoreOutcome.Canceled));
                    original = journal.RecordRestore(owner, transfer, operation, admission, RuleUpdateDecision, remote);
                    if (!isCurrent() || ct.IsCancellationRequested)
                    {
                        var canceled = new WorkspaceContinuationRestoreResult(WorkspaceContinuationRestoreOutcome.Canceled);
                        try { journal.CompleteRestore(owner, transfer.Binding.WorkspaceId, operation, admission, expected: original); }
                        catch (Exception error) when (error is not OutOfMemoryException)
                        { return (null, RestoreRetirementPending(canceled, ClassifyRestoreRetirementFailure(error))); }
                        return (null, canceled);
                    }
                }
            }

            // Release the synchronous credential lease on this thread. Core
            // acquires its own lease. Every outcome from here needs Core proof.
            return (original, await confirm(original).ConfigureAwait(false));
        }
    }

    private async Task<WorkspaceContinuationRestoreResult> ConfirmRuleEnvironmentAsync(OwnerContextStamp owner,
        WorkspaceSessionState selection, IWorkspaceRuleEnvironmentReview review, CancellationToken ct, AndroidWorkspaceContinuationItem? selected)
    {
        var pending = await Task.Run(() => _ruleEnvironmentJournal!.ReadRestore(owner, review.Transfer.Binding.WorkspaceId), ct);
        if (pending is not null) return await RecoverSavedRestoreAsync(owner, pending, ct);
        if (review.Result.Outcome == WorkspaceContinuationRestoreOutcome.AlreadyCurrent) return review.Result;
        Guid operation = review.OperationId;
        if (operation == Guid.Empty || review.AdmissionDigest is null) return review.Result;
        string? decision = review.UpdatePreview is null ? null : RuleUpdateDecision;
        var remote = _continuationRoaming is null ? null : selected;
        AndroidRuleEnvironmentTransferJournal.PendingRestore original;
        WorkspaceContinuationRestoreResult result;
        if (decision is not null)
        {
            if (_account is not AndroidAccountLinkService account) return new(WorkspaceContinuationRestoreOutcome.Unavailable);
            var attempt = await ConfirmAmendmentAsync(account, _ruleEnvironmentJournal!, owner, review.Transfer, operation,
                review.AdmissionDigest, remote, () => !_lifetime.IsCancellationRequested && IsContinuationSelectionCurrent(owner, selection),
                _ => _ruleEnvironments!.ConfirmAsync(owner, review, true, ct), ct);
            if (attempt.Identity is null) return attempt.Result;
            original = attempt.Identity;
            result = ReconcileRuleUpdateResult(attempt.Result, original, review.Transfer, recovering: false);
        }
        else
        {
            original = await Task.Run(() => _ruleEnvironmentJournal!.RecordRestore(owner, review.Transfer, operation,
                review.AdmissionDigest, remote: remote), ct);
            result = await _ruleEnvironments!.ConfirmAsync(owner, review, true, ct);
        }

        // Core's ordinary restore returns these explicit refusals only before
        // workspace publication. Keeping their journal forever would turn a
        // known conflict/rejection into RecoveryProofMissing on every later
        // review. Unavailable, ReviewConsumed and missing recovery proof do NOT
        // establish no mutation and must retain the original operation fence.
        bool knownUnapplied = result.Receipt is null && result.RuleUpdate is null
            && result.Outcome is WorkspaceContinuationRestoreOutcome.Conflict
                or WorkspaceContinuationRestoreOutcome.Rejected
                or WorkspaceContinuationRestoreOutcome.ReviewExpired
                or WorkspaceContinuationRestoreOutcome.Canceled;
        bool terminal = decision is null
            ? knownUnapplied || result.Outcome is WorkspaceContinuationRestoreOutcome.Applied or WorkspaceContinuationRestoreOutcome.Recovered
            : result.RuleUpdate?.State is WorkspaceRuleUpdateState.NoMutation or WorkspaceRuleUpdateState.PreservedBranchOnly
                or WorkspaceRuleUpdateState.CommittedUpdate;
        if (terminal)
        {
            try
            {
                RestoreJournalRetirement retirement;
                if (original.Roaming is not null && result.Receipt is not null)
                {
                    // Keep the remote/local join until its existing recovery path acknowledges it.
                    retirement = _continuationRoaming is not null
                        && await _continuationRoaming.RecordRecoveredAdoptionAsync(owner, original, CancellationToken.None)
                        ? RestoreJournalRetirement.Completed : RestoreJournalRetirement.Failed;
                }
                else retirement = await CompleteOriginalRestoreJournalAsync(owner, review.Transfer.Binding.WorkspaceId,
                    operation, review.AdmissionDigest, CancellationToken.None, ExactOrdinaryRestore(original), expected: original);
                if (retirement != RestoreJournalRetirement.Completed) return RestoreRetirementPending(result, retirement);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException) { return RestoreRetirementPending(result); }
        }
        return result;
    }

    // A saved identity authorizes only an owner-bound Core lookup. It does not
    // authorize a fresh download, admission, mutation, or activation of its old snapshot.
    public async Task CheckSavedRestoresAsync(CancellationToken ct = default)
    {
        if (!TryCaptureWorkspaceOwner(out var captured) || captured is not { IsValid: true })
        {
            _notice = PhoneStrings.Get("SavedRestoreOriginalAccount", "Link the account used for the restore, then check again.");
            NotifyChanged();
            return;
        }
        OwnerContextStamp owner = captured.Value;
        await _workspaceActivationGate.WaitAsync(ct);
        try
        {
            if (!IsContinuationOwnerCurrent(owner)) return;
            if (_ruleEnvironmentJournal is null || _ruleEnvironments is null)
            {
                SetSavedRestoreNotice(false);
                return;
            }
            var pending = await Task.Run(() => _ruleEnvironmentJournal.ReadRestores(owner), ct);
            if (!IsContinuationOwnerCurrent(owner)) return;
            if (pending.Count == 0)
            {
                _notice = _continuationRoaming?.GetRecoveryMessage(owner)
                    ?? PhoneStrings.Get("SavedRestoreNone", "No saved restore needs checking for this account.");
                return;
            }
            bool allRecorded = true;
            string? terminalUpdateNotice = null;
            foreach (var identity in pending)
            {
                var result = await RecoverSavedRestoreAsync(owner, identity, ct);
                if (!IsContinuationOwnerCurrent(owner)) return;
                if (identity.Decision is not null && result.RuleUpdate?.State is
                    WorkspaceRuleUpdateState.NoMutation or WorkspaceRuleUpdateState.PreservedBranchOnly)
                    terminalUpdateNotice = RuleUpdateResultMessage(result);
                else allRecorded &= result.Outcome == WorkspaceContinuationRestoreOutcome.Recovered;
            }
            // Leave the current view and all drafts untouched. Opening the local
            // runner normally reads today's revision, including saves after restore.
            if (allRecorded && terminalUpdateNotice is not null) _notice = terminalUpdateNotice;
            else SetSavedRestoreNotice(allRecorded);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            if (IsContinuationOwnerCurrent(owner)) SetSavedRestoreNotice(false);
        }
        finally
        {
            _workspaceActivationGate.Release();
            if (IsContinuationOwnerCurrent(owner)) NotifyChanged();
        }
    }

    private void SetSavedRestoreNotice(WorkspaceContinuationRestoreResult result)
    {
        if (result.RuleUpdate?.State is WorkspaceRuleUpdateState.NoMutation or WorkspaceRuleUpdateState.PreservedBranchOnly)
            _notice = RuleUpdateResultMessage(result);
        else SetSavedRestoreNotice(result.Outcome == WorkspaceContinuationRestoreOutcome.Recovered);
    }

    private void SetSavedRestoreNotice(bool recorded)
        => _notice = recorded
            ? PhoneStrings.Get("SavedRestoreRecorded", "The saved restore was completed. Open the local runner to continue with your latest saves. Your current draft is unchanged.")
            : PhoneStrings.Get("SavedRestorePending", "The saved restore outcome is still unknown. Keep this device's saved data and check again with the original account. Do not repeat the restore.");

    private async Task<WorkspaceContinuationRestoreResult> RecoverSavedRestoreAsync(OwnerContextStamp owner,
        AndroidRuleEnvironmentTransferJournal.PendingRestore pending, CancellationToken ct, Func<bool>? isSelectionCurrent = null)
    {
        var unavailable = new WorkspaceContinuationRestoreResult(WorkspaceContinuationRestoreOutcome.Unavailable);
        if (!IsContinuationOwnerCurrent(owner) || pending.Owner != owner.Owner.NormalizedValue
            || _ruleEnvironments is null || _ruleEnvironmentJournal is null) return unavailable;
        var id = new CharacterWorkspaceId(pending.Workspace);
        var result = await _ruleEnvironments.RecoverAsync(owner, id, pending.OperationId, pending.AdmissionDigest, ct);
        if (!IsContinuationOwnerCurrent(owner)) return unavailable;
        if (pending.Decision is null && pending.Roaming is null
            && result.Outcome == WorkspaceContinuationRestoreOutcome.RecoveryProofMissing && result.RuleUpdate is null
            && _ruleEnvironments is IOwnerBoundWorkspaceRuleEnvironmentResumeClient resume
            && pending.OriginalOwnerAuthorityInstanceId is { Length: > 0 } originalIssuer
            && pending.OriginalOwnerTransitionRevision is >= 0)
        {
            if (pending.PortableImport is not null)
            {
                if (result.Receipt is not null || result.Target is not null) return unavailable;
                if (isSelectionCurrent?.Invoke() == false) return unavailable;
                bool dispatch = await Task.Run(() =>
                {
                    ct.ThrowIfCancellationRequested();
                    if (_account is not AndroidAccountLinkService account) return false;
                    var authority = new AndroidAccountOwnerContextAccessor(account);
                    if (!authority.TryAcquire(owner, out var lease)) return false;
                    using (lease) return isSelectionCurrent?.Invoke() != false
                        && _ruleEnvironmentJournal.TryBeginOriginalPortableImportResume(owner, pending);
                }, ct);
                if (!dispatch || !IsContinuationOwnerCurrent(owner) || isSelectionCurrent?.Invoke() == false) return unavailable;
            }
            // The durable journal's original stamp is only a review-fingerprint
            // witness. Core acquires today's owner lease and validates fresh rules.
            var originalOwner = new OwnerContextStamp(owner.Owner, originalIssuer, pending.OriginalOwnerTransitionRevision.Value);
            _notice = PhoneStrings.Get("HomeImportRecoveryProgress", "Resuming the original interrupted import…");
            NotifyChanged();
            // A display subscriber can change selection synchronously. Check
            // again after notification, immediately before the Core boundary.
            ct.ThrowIfCancellationRequested();
            if (!IsContinuationOwnerCurrent(owner) || isSelectionCurrent?.Invoke() == false) return unavailable;
            result = await resume.ResumeOriginalMissingTargetAsync(owner, id, pending.OperationId,
                pending.AdmissionDigest, pending.ClosureDigest, originalOwner, ct);
            if (!IsContinuationOwnerCurrent(owner)) return unavailable;
        }
        if (pending.Decision is not null)
        {
            result = ReconcileRuleUpdateResult(result, pending, pending.Roaming?.Local.Environment, recovering: true);
            if (result.RuleUpdate?.State == WorkspaceRuleUpdateState.Unknown) return result;
        }
        else if (result.Outcome != WorkspaceContinuationRestoreOutcome.Recovered
            || result.Receipt?.OperationId != pending.OperationId || result.Receipt.AdmissionDigest != pending.AdmissionDigest
            || result.Receipt.SourceDigest != pending.ClosureDigest)
            return result.RuleUpdate is null ? unavailable with
            {
                // Preserve safe Core refusal codes for this original operation.
                // A failed/malformed recovery still cannot supply a save receipt.
                Blockers = result.Receipt is null && result.Target is null ? result.Blockers : null
            } : result;
        if (pending.Roaming is not null && result.Receipt is not null)
        {
            if (_continuationRoaming is null
                || !await _continuationRoaming.RecordRecoveredAdoptionAsync(owner, pending, ct))
                return unavailable with { Blockers = ["adopted-remote-base-recovery-required"] };
            return IsContinuationOwnerCurrent(owner) ? result : unavailable;
        }
        var retirement = await CompleteOriginalRestoreJournalAsync(owner, id, pending.OperationId, pending.AdmissionDigest, ct,
            ExactOrdinaryRestore(pending), expected: pending);
        if (retirement != RestoreJournalRetirement.Completed)
            return RestoreRetirementPending(result, retirement);
        return IsContinuationOwnerCurrent(owner) ? result : unavailable;
    }

    private static AndroidRuleEnvironmentTransferJournal.PendingRestore? ExactOrdinaryRestore(
        AndroidRuleEnvironmentTransferJournal.PendingRestore? pending)
        => pending is { Decision: null, Roaming: null, OriginalOwnerTransitionRevision: >= 0 }
            && !string.IsNullOrWhiteSpace(pending.OriginalOwnerAuthorityInstanceId) ? pending : null;

    private enum RestoreJournalRetirement { Completed, OwnerUnavailable, OwnerChanged, OwnerBusy, IdentityMismatch, StorageUnavailable, Failed }

    private static RestoreJournalRetirement ClassifyRestoreRetirementFailure(Exception error) => error switch
    {
        AndroidRuleEnvironmentTransferJournal.RestoreIdentityMismatchException or System.Text.Json.JsonException => RestoreJournalRetirement.IdentityMismatch,
        IOException or UnauthorizedAccessException or PlatformNotSupportedException => RestoreJournalRetirement.StorageUnavailable,
        _ => RestoreJournalRetirement.Failed
    };

    private static WorkspaceContinuationRestoreResult RestoreRetirementPending(WorkspaceContinuationRestoreResult result,
        RestoreJournalRetirement retirement = RestoreJournalRetirement.Failed)
        => result with
        {
            Outcome = WorkspaceContinuationRestoreOutcome.Unavailable,
            Blockers = (result.Blockers ?? []).Append("restore-journal-retirement-requires-recovery").Append(retirement switch
            {
                RestoreJournalRetirement.OwnerUnavailable => "restore-journal-owner-unavailable",
                RestoreJournalRetirement.OwnerChanged => "restore-journal-owner-changed",
                RestoreJournalRetirement.OwnerBusy => "restore-journal-owner-busy",
                RestoreJournalRetirement.IdentityMismatch => "restore-journal-identity-mismatch",
                RestoreJournalRetirement.StorageUnavailable => "restore-journal-storage-unavailable",
                _ => "restore-journal-retirement-failed"
            }).Distinct().ToArray(),
            // A terminal Core result alone cannot make an unfinished journal look retired.
            RuleUpdate = result.RuleUpdate is { } progress ? progress with { State = WorkspaceRuleUpdateState.Unknown } : null
        };

    private async Task<RestoreJournalRetirement> CompleteOriginalRestoreJournalAsync(OwnerContextStamp owner, CharacterWorkspaceId id,
        Guid operation, string admission, CancellationToken ct,
        AndroidRuleEnvironmentTransferJournal.PendingRestore? exactOriginal = null,
        AndroidRuleEnvironmentTransferJournal.PendingRestore? expected = null, bool acknowledgeVerified = false)
    {
        using var retirementPhase = RecoveryPhaseMeasurement.Begin(RecoveryPhase.JournalRetirement);
        // Credential changes and late responses cannot retire another owner's
        // journal. The synchronous lease covers only the local journal operation.
        var retired = await Task.Run(() =>
        {
            if (_account is not AndroidAccountLinkService account) return RestoreJournalRetirement.OwnerUnavailable;
            var authority = new AndroidAccountOwnerContextAccessor(account);
            // Core has released its lease before returning its receipt. A queued
            // read can own the same credential gate now. Wait once on this worker,
            // bounded independently of the UI; acquisition still checks the exact
            // original authority/revision under the gate. This never repeats Core.
            using var wait = CancellationTokenSource.CreateLinkedTokenSource(ct);
            wait.CancelAfter(TimeSpan.FromSeconds(2));
            try
            {
                if (!authority.TryAcquireForImport(owner, wait.Token, out var lease))
                    return RestoreJournalRetirement.OwnerChanged;
                using (lease)
                {
                    if (exactOriginal is null)
                        _ruleEnvironmentJournal!.CompleteRestore(owner, id, operation, admission, expected);
                    else
                    {
                        if (exactOriginal.Owner != owner.Owner.NormalizedValue
                            || exactOriginal.Workspace != id.Value || exactOriginal.OperationId != operation
                            || exactOriginal.AdmissionDigest != admission) return RestoreJournalRetirement.IdentityMismatch;
                        _ruleEnvironmentJournal!.CompleteRestore(owner, exactOriginal, acknowledgeVerified);
                    }
                }
                return RestoreJournalRetirement.Completed;
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                return IsContinuationOwnerCurrent(owner) ? RestoreJournalRetirement.OwnerBusy : RestoreJournalRetirement.OwnerChanged;
            }
            catch (Exception error) when (error is not OutOfMemoryException and not OperationCanceledException)
            {
                return ClassifyRestoreRetirementFailure(error);
            }
        }, ct);
        retirementPhase?.Returned();
        return retired;
    }

    internal void ReleaseEnvironmentReview(WorkspaceRuleEnvironmentTransfer transfer)
    {
        try { _ruleEnvironmentJournal?.RequestRelease(transfer); }
        catch (IOException) { /* Retain the reference if its durable release intent is uncertain. */ }
    }
    internal CancellationToken ContinuationLifetime => _lifetime.Token;

    internal bool IsContinuationReviewCurrent(NativeWorkspaceContinuationReview review)
        => !_lifetime.IsCancellationRequested && ReferenceEquals(this, review.Issuer)
            && IsContinuationSelectionCurrent(review.Owner, review.Selection);

    private bool IsContinuationSelectionCurrent(OwnerContextStamp original, WorkspaceSessionState selection)
        => IsContinuationOwnerCurrent(original) && ReferenceEquals(State.Session, selection)
            && State.Session.OwnerContext == original && !State.IsDirty && State.ActiveWorkspace?.ConflictState is null;
}

// Presentation only: align supplied scalars; do not calculate effects or infer mutation permission.
internal sealed record RuleUpdateReviewRow(string Title, Func<string> Describe)
{
    internal string Detail => Describe();
}

internal static class RuleUpdateReviewPresentation
{
    internal static string ChosenTitle(WorkspaceRuleUpdatePreview preview)
        => preview.RestoresSavedAlternative ? "Chosen saved runner" : "Incoming runner";

    internal static string Revisions(WorkspaceRuleUpdatePreview preview)
    {
        string text = $"Current saved runner: content revision {preview.Current.ContentRevision}; saved revision {preview.Current.SavedRevision}.\n"
            + $"{ChosenTitle(preview)}: content revision {preview.Incoming.ContentRevision}; saved revision {preview.Incoming.SavedRevision}.";
        if (preview.Calculated is { } calculated)
            text += $"\nCalculated current input: content revision {calculated.Before.Binding.ContentRevision}; saved revision {calculated.Before.Binding.SavedRevision}."
                + $"\nCalculated chosen input: content revision {calculated.After.Binding.ContentRevision}; saved revision {calculated.After.Binding.SavedRevision}.";
        if (preview.NewLocalRevision is { } revision)
            text += $"\nProposed new local revision after confirmation: {revision}. The chosen source revision stays preserved; it is not this new revision.";
        return text;
    }

    internal static string Summary(WorkspaceRuleUpdatePreview preview)
    {
        if (preview.Calculated is not { } calculated)
            return "Calculated preview unavailable. Source and catalog metadata are available below. This display does not change the issued review's permission to apply.";
        string text = calculated.Changes.Count == 0
            ? "No changed rows were supplied. Available values match; this does not establish that every effect is unchanged."
            : $"{calculated.Changes.Count} calculated comparison rows supplied. Inspect current and chosen values by section.";
        return text + (calculated.IsComplete
            ? "\nBoth projections report complete coverage for their declared sections."
            : "\nCoverage is incomplete. Unknown or uncomputed effects may differ. Inspect Coverage and reasons for both revisions, including equal sections.");
    }

    internal static string Coverage(CharacterRuleEffectCoverage coverage) => coverage switch
    {
        CharacterRuleEffectCoverage.Calculated => "Calculated values available",
        CharacterRuleEffectCoverage.Partial => "Partial — some effects are unknown",
        CharacterRuleEffectCoverage.NotSelected => "Not selected",
        CharacterRuleEffectCoverage.NotApplicable => "Not applicable",
        _ => "Unavailable — effects are unknown"
    };

    internal static string SectionCoverage(WorkspaceRuleUpdatePreview preview, CharacterRuleEffectSection section)
    {
        if (preview.Calculated is not { } calculated) return "Calculated preview unavailable.";
        var before = calculated.Before.Sections.Single(row => row.Section == section);
        var after = calculated.After.Sections.Single(row => row.Section == section);
        return $"{Humanize(section.ToString())}\nCurrent: {Coverage(before.Coverage)} ({before.Reasons.Count} reasons).\n"
            + $"Chosen: {Coverage(after.Coverage)} ({after.Reasons.Count} reasons).\nOpen Coverage and reasons to inspect every explanation.";
    }

    internal static string Value(CharacterRuleEffectValue? value, CharacterRuleEffectCoverage coverage)
    {
        if (value is null)
            return coverage switch
            {
                CharacterRuleEffectCoverage.Calculated => "Not present in this calculation",
                CharacterRuleEffectCoverage.NotSelected => "Not selected — no value supplied",
                CharacterRuleEffectCoverage.NotApplicable => "Not applicable — no value supplied",
                _ => "Unknown — no value supplied under " + (coverage == CharacterRuleEffectCoverage.Partial ? "partial" : "unavailable") + " coverage"
            };
        if (value.State != CharacterRuleEffectValueState.Known)
            return "Unavailable — " + Readable(value.UnavailableReason ?? "No calculation reason was supplied");
        if (value.Number is { } number) return number.ToString("0.############################", CultureInfo.CurrentCulture);
        if (value.Text is { } text) return text;
        if (value.Flag is { } flag) return flag ? "Yes" : "No";
        return "Unknown — no scalar value supplied";
    }

    internal static IEnumerable<RuleUpdateReviewRow> Rows(WorkspaceRuleUpdatePreview preview, int view, CharacterRuleEffectSection section)
    {
        if (view == 3) return SourceRows(preview);
        if (preview.Calculated is not { } calculated)
            return [new("Calculated preview unavailable", () => "This legacy review contains source metadata only. No calculated values or coverage were supplied.")];
        if (view == 2) return CoverageRows(calculated);
        if (view == 1) return ValueRows(calculated, section);
        return calculated.Changes.Where(row => row.Section == section).Select(row => ComparisonRow(
            row.Before, row.After, row.BeforeCoverage, row.AfterCoverage, row.AmbiguousIdentity));
    }

    private static RuleUpdateReviewRow ComparisonRow(CharacterRuleEffectValue? before, CharacterRuleEffectValue? after,
        CharacterRuleEffectCoverage beforeCoverage, CharacterRuleEffectCoverage afterCoverage, bool ambiguousIdentity = false)
    {
        CharacterRuleEffectValue? value = after ?? before;
        string title = value is null ? "Unspecified comparison" : Readable(value.Label) + " · " + Humanize(value.Metric.ToString());
        if (ambiguousIdentity)
            title += " · Unpaired " + (before is not null && after is null ? $"current occurrence {before.Occurrence}"
                : before is null && after is not null ? $"chosen occurrence {after.Occurrence}" : "duplicate occurrences");
        return new(title, () =>
        {
            string qualifier = string.IsNullOrWhiteSpace(value?.Qualifier) ? string.Empty : "\nContext: " + Readable(value!.Qualifier);
            if (before is not null && after is not null && before.Qualifier != after.Qualifier)
                qualifier = "\nCurrent context: " + Readable(before.Qualifier) + "\nChosen context: " + Readable(after.Qualifier);
            if (before is not null && after is not null && before.Label != after.Label)
                qualifier += "\nCurrent label: " + Readable(before.Label) + "; chosen label: " + Readable(after.Label);
            if (ambiguousIdentity)
                return "No known one-to-one match between duplicate occurrences."
                    + (before is null ? string.Empty : $"\nCurrent occurrence {before.Occurrence}: {Value(before, beforeCoverage)}")
                    + (after is null ? string.Empty : $"\nChosen occurrence {after.Occurrence}: {Value(after, afterCoverage)}") + qualifier;
            return $"Current: {Value(before, beforeCoverage)}\nChosen: {Value(after, afterCoverage)}"
                + (before is null ? string.Empty : $"\nCurrent occurrence: {before.Occurrence}")
                + (after is null ? string.Empty : $"\nChosen occurrence: {after.Occurrence}") + qualifier;
        });
    }

    private static IEnumerable<RuleUpdateReviewRow> ValueRows(CharacterRuleEffectComparisonDisplay calculated, CharacterRuleEffectSection section)
    {
        var before = calculated.Before.Sections.Single(row => row.Section == section);
        var after = calculated.After.Sections.Single(row => row.Section == section);
        var oldValues = before.Values.ToLookup(Key);
        var newValues = after.Values.ToLookup(Key);
        // Occurrence identifies rows only within one projection. Even disjoint metric rows
        // from duplicate entities must not acquire a cross-projection match by ordinal.
        var duplicateEntities = before.Values.GroupBy(value => value.Entity)
            .Concat(after.Values.GroupBy(value => value.Entity))
            .Where(group => group.Select(value => value.Occurrence).Distinct().Skip(1).Any())
            .Select(group => group.Key).ToHashSet(StringComparer.Ordinal);
        foreach (var key in oldValues.Select(group => group.Key).Concat(newValues.Select(group => group.Key)).Distinct())
        {
            var oldRows = oldValues[key].ToArray();
            var newRows = newValues[key].ToArray();
            if (!duplicateEntities.Contains(key.Item1) && oldRows.Length <= 1 && newRows.Length <= 1)
                yield return ComparisonRow(oldRows.SingleOrDefault(), newRows.SingleOrDefault(), before.Coverage, after.Coverage);
            else
            {
                foreach (var row in oldRows)
                    yield return ComparisonRow(row, null, before.Coverage, after.Coverage, ambiguousIdentity: true);
                foreach (var row in newRows)
                    yield return ComparisonRow(null, row, before.Coverage, after.Coverage, ambiguousIdentity: true);
            }
        }
        static (string, CharacterRuleEffectMetric, string) Key(CharacterRuleEffectValue value)
            => (value.Entity, value.Metric, value.Qualifier);
    }

    private static IEnumerable<RuleUpdateReviewRow> CoverageRows(CharacterRuleEffectComparisonDisplay calculated)
    {
        foreach (var before in calculated.Before.Sections)
        {
            var after = calculated.After.Sections.Single(row => row.Section == before.Section);
            string section = Humanize(before.Section.ToString());
            yield return new(section, () => $"Current: {Coverage(before.Coverage)}\nChosen: {Coverage(after.Coverage)}");
            foreach (string reason in before.Reasons)
                yield return new(section + " · current reason", () => Readable(reason));
            foreach (string reason in after.Reasons)
                yield return new(section + " · chosen reason", () => Readable(reason));
        }
    }

    internal static IEnumerable<RuleUpdateReviewRow> SourceRows(WorkspaceRuleUpdatePreview preview)
    {
        foreach (var row in BindingRows("Current saved runner", preview.Current)) yield return row;
        foreach (var row in BindingRows(ChosenTitle(preview), preview.Incoming)) yield return row;
        foreach (string effect in preview.Effects)
            yield return new("Source / catalog comparison", () => Readable(effect));
        if (preview.Calculated is { } calculated)
            foreach (string source in calculated.SourceChanges)
                yield return new("Calculated projection · source / catalog metadata", () => Readable(source));
    }

    private static IEnumerable<RuleUpdateReviewRow> BindingRows(string title, WorkspaceCurrentRuleEnvironmentBinding binding)
    {
        yield return new(title, () => $"Content revision {binding.ContentRevision}; saved revision {binding.SavedRevision}\n"
            + $"Profile: {Readable(binding.ChosenRuleProfileId)}\nSource order policy: {Humanize(binding.SourceOrder.ToString())}\n"
            + "Capture digest: recorded in the saved binding\nPackage set digest: recorded in the saved binding");
        for (int index = 0; index < binding.RequiredRulePacks.Count; index++)
        {
            var pack = binding.RequiredRulePacks[index];
            yield return new(title + $" · package {index + 1}", () => Readable(pack.Id) + "\nVersion: " + Readable(pack.Version));
        }
        if (binding.RequiredRulePacks.Count == 0)
            yield return new(title + " · packages", () => "No named package versions were recorded. Saved fingerprints identify the inputs.");
        for (int index = 0; index < binding.RequiredAssets.Count; index++)
        {
            var source = binding.RequiredAssets[index];
            yield return new(title + $" · required source {index + 1}", () => Readable(source.RelativePath) + "\nMode: " + Humanize(source.Mode.ToString()));
        }
        for (int index = 0; index < binding.OrderedCustomSources.Count; index++)
        {
            var source = binding.OrderedCustomSources[index];
            yield return new(title + $" · custom source order {index + 1}", () => Readable(source.RelativePath) + "\nMode: " + Humanize(source.Mode.ToString()));
        }
    }

    internal static string Humanize(string value)
        => Regex.Replace(Regex.Replace(value, "([a-z0-9])([A-Z])", "$1 $2"), "[-_]", " ");

    internal static string Readable(string value)
        => Regex.Replace(SafeText(value), @"(?<=[A-Za-z])[-_](?=[A-Za-z])", " ");

    private static string SafeText(string value)
    {
        string text = value.Trim();
        if (text.StartsWith('{') || text.StartsWith('['))
            return "Structured technical metadata was supplied. Review the named sources and catalog entries in this section.";
        text = Regex.Replace(text, @"\b[0-9a-fA-F]{64}\b", "recorded fingerprint");
        return text;
    }
}
