using System.Security.Cryptography;
using Chummer.Android.Platform;
#if CHUMMER_API36_PROOF_INSTRUMENTATION
using Chummer.Android.Proof;
#endif
using Chummer.Application.Owners;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Workspaces;
using Chummer.Presentation;
using Chummer.Presentation.Overview;

namespace Chummer.Android.Native;

// Display-only boundaries of the existing export; no progress value grants authority.
internal enum NativePortableExportStage
{
    WaitingForRunner,
    PreparingRules,
    PreparingFile
}

// Display-only snapshot. The journal and Core original-operation proof remain
// authoritative; absence is published only after a successful current-owner read.
internal sealed record NativeSavedRestoreAvailability(
    OwnerContextStamp? Owner, WorkspaceSessionState Selection, bool? HasPending)
{
    internal IReadOnlyList<AndroidRuleEnvironmentTransferJournal.PendingRestore> SavedImports { get; init; } = [];

}

/// <summary>Issued local review; no file metadata or display DTO grants write authority.</summary>
public sealed class NativePortableRunnerReview : IDisposable
{
    private readonly CancellationToken _cancellation;
    internal CancellationToken Cancellation => _cancellation;
#if CHUMMER_API36_PROOF_INSTRUMENTATION
    internal Api36ProofStatePublisher.DocumentImportOperation? ProofOperation { get; init; }
#endif
    private int _retired;
    // Display-only phase of this single confirmation. It carries no write or
    // recovery authority and survives Home's modal/appearance transitions.
    internal string ConfirmationStatus { get; set; } = PhoneStrings.Get("PortableImportPreparing", "Preparing portable runner import…");
    // Display-only: set only after Core acceptance and journal retirement. This
    // never supplies activation authority; opening still validates the store.
    internal bool IsDurablySaved { get; set; }
    internal NativeWorkspaceContinuationReview Continuation { get; }
    internal IWorkspaceRuleEnvironmentReview Core => (IWorkspaceRuleEnvironmentReview)Continuation.CoreReview;
    public bool IsCurrent
    {
        get
        {
            if (_cancellation.IsCancellationRequested || !Continuation.Issuer.IsPortableReviewCurrent(this))
                Interlocked.Exchange(ref _retired, 1);
            return Volatile.Read(ref _retired) == 0;
        }
    }
    public bool CanConfirm => IsCurrent && Continuation.CanConfirm && Environment is not null && Core.Character is not null;
    public WorkspaceContinuationRestoreResult Result => Continuation.Result;
    public WorkspaceCurrentRuleEnvironmentBinding? Environment => Core.CurrentEnvironment;
    public string Ruleset => Continuation.Expected.Snapshot.Workspace.Document.RulesetId;
    public bool IsDeviceLocal => Continuation.Owner.Owner.IsLocalSingleUser;
    public long ContentRevision => Continuation.ContentRevision;
    public long SavedRevision => Continuation.SavedRevision;
    internal NativePortableRunnerReview(NativeWorkspaceContinuationReview continuation, CancellationToken cancellation)
        => (Continuation, _cancellation) = (continuation, cancellation);
    public void Dispose() { Interlocked.Exchange(ref _retired, 1); Continuation.Dispose(); }
}

public sealed partial class RunnerSessionCoordinator
{
    // Accessed only while holding _workspaceActivationGate. An unreadable or
    // missing disk journal cannot turn a same-session uncertain write into a new request.
    private readonly Dictionary<(string Owner, string Workspace), AndroidRuleEnvironmentTransferJournal.PendingRestore>
        _portablePendingRestores = new();

    private sealed record SavedRestoreCheckNotice(NativeSavedRestoreAvailability Binding, string Text);
    private SavedRestoreCheckNotice? _savedRestoreCheckNotice;

    private sealed record SavedImportCheckFeedback(NativeSavedRestoreAvailability Binding, string Text,
        bool NeedsRefreshValidation = false, bool CanResumeOriginal = false, bool CanAcknowledgeVerified = false);
    private Dictionary<AndroidRuleEnvironmentTransferJournal.PendingRestore, SavedImportCheckFeedback>? _savedImportCheckFeedback;

    internal string? SavedPortableImportCheckMessage(NativeSavedRestoreAvailability selection,
        AndroidRuleEnvironmentTransferJournal.PendingRestore original)
        => IsSavedRestoreAvailabilityCurrent(selection) && selection.SavedImports.Contains(original)
            && _savedImportCheckFeedback?.TryGetValue(original, out var feedback) == true
            && !feedback.NeedsRefreshValidation
            && IsSavedRestoreAvailabilityCurrent(feedback.Binding) ? feedback.Text : null;

    internal bool CanResumeSavedPortableImport(NativeSavedRestoreAvailability selection,
        AndroidRuleEnvironmentTransferJournal.PendingRestore original)
        => SavedPortableImportCheckMessage(selection, original) is not null
            && _savedImportCheckFeedback?.TryGetValue(original, out var feedback) == true
            && feedback.CanResumeOriginal;

    internal bool CanAcknowledgeSavedPortableImport(NativeSavedRestoreAvailability selection,
        AndroidRuleEnvironmentTransferJournal.PendingRestore original)
        => SavedPortableImportCheckMessage(selection, original) is not null
            && _savedImportCheckFeedback?.TryGetValue(original, out var feedback) == true
            && feedback.CanAcknowledgeVerified;

    private void RememberSavedImportCheck(NativeSavedRestoreAvailability selection,
        AndroidRuleEnvironmentTransferJournal.PendingRestore original, string message, bool canResumeOriginal = false,
        bool canAcknowledgeVerified = false)
    {
        if (!IsSavedRestoreAvailabilityCurrent(selection) || !selection.SavedImports.Contains(original)) return;
        _savedImportCheckFeedback ??= new();
        foreach (var stale in _savedImportCheckFeedback.Where(pair =>
            !IsSavedRestoreAvailabilityCurrent(pair.Value.Binding) || !selection.SavedImports.Contains(pair.Key))
            .Select(pair => pair.Key).ToArray()) _savedImportCheckFeedback.Remove(stale);
        // Presentation only: survive Home rebuilds without persisting a second
        // save authority. A new process must read the original receipt again.
        _savedImportCheckFeedback[original] = new(selection, message, CanResumeOriginal: canResumeOriginal,
            CanAcknowledgeVerified: canAcknowledgeVerified);
    }

    // A proven roster-only refresh replaces Session without replacing the loaded
    // runner. Carry presentation feedback to that session, but keep it hidden
    // until a fresh journal read confirms the exact original import. Action
    // authority still requires the original session reference everywhere else.
    private void RetainSavedImportChecksAfterRosterRefresh(WorkspaceSessionState previous,
        OwnerContextStamp owner, bool runnerReloaded = false)
    {
        if (_savedImportCheckFeedback is null) return;
        var current = CaptureSavedRestoreAvailability();
        if (!IsSavedRestoreAvailabilityCurrent(current) || current.Owner != owner
            || previous.OwnerContext != owner || current.Selection.OwnerContext != owner
            || previous.ActiveWorkspaceId != current.Selection.ActiveWorkspaceId) return;
        if (!runnerReloaded && (previous.ContentRevision != current.Selection.ContentRevision
            || previous.SavedRevision != current.Selection.SavedRevision
            || previous.IsDirty || current.Selection.IsDirty
            || previous.ConflictState is not null || current.Selection.ConflictState is not null)) return;
        foreach (var pair in _savedImportCheckFeedback.ToArray())
        {
            if (pair.Value.Binding.Owner != owner
                || !ReferenceEquals(pair.Value.Binding.Selection, previous))
                _savedImportCheckFeedback.Remove(pair.Key);
            else
                _savedImportCheckFeedback[pair.Key] = new(current, runnerReloaded
                    ? PhoneStrings.Get("SavedImportRecheckAfterReload", "Your runner was reloaded, so the earlier saved-import check is no longer current. Check this same import again. Do not import the file again.")
                    : pair.Value.Text,
                    NeedsRefreshValidation: true, CanResumeOriginal: !runnerReloaded && pair.Value.CanResumeOriginal,
                    CanAcknowledgeVerified: !runnerReloaded && pair.Value.CanAcknowledgeVerified);
        }
    }

    private void RevalidateSavedImportChecks(NativeSavedRestoreAvailability current,
        IReadOnlyList<AndroidRuleEnvironmentTransferJournal.PendingRestore> journalImports,
        IReadOnlyList<AndroidRuleEnvironmentTransferJournal.PendingRestore> resumableImports)
    {
        if (_savedImportCheckFeedback is null || !IsSavedRestoreAvailabilityCurrent(current)) return;
        foreach (var pair in _savedImportCheckFeedback.ToArray())
        {
            if (!IsSavedRestoreAvailabilityCurrent(pair.Value.Binding) || !journalImports.Contains(pair.Key))
                _savedImportCheckFeedback.Remove(pair.Key);
            else if (pair.Value.NeedsRefreshValidation || pair.Value.CanResumeOriginal && !resumableImports.Contains(pair.Key))
                _savedImportCheckFeedback[pair.Key] = new(current, pair.Value.Text,
                    CanResumeOriginal: pair.Value.CanResumeOriginal && resumableImports.Contains(pair.Key),
                    CanAcknowledgeVerified: pair.Value.CanAcknowledgeVerified);
        }
    }

    private NativeSavedRestoreAvailability CaptureSavedRestoreAvailability()
        => new(TryCaptureNativeDisplayOwner(out var owner) ? owner : null, State.Session, null);

    internal bool IsSavedRestoreAvailabilityCurrent(NativeSavedRestoreAvailability availability)
        => !_lifetime.IsCancellationRequested
            && (TryCaptureNativeDisplayOwner(out var owner) ? owner : null) == availability.Owner
            && ReferenceEquals(State.Session, availability.Selection);

    private bool HasStaleSavedRestoreCheckNotice => _savedRestoreCheckNotice is { } notice
        && ReferenceEquals(_notice, notice.Text) && !IsSavedRestoreAvailabilityCurrent(notice.Binding);

    private void SetSavedRestoreCheckNotice(NativeSavedRestoreAvailability binding, string text)
    {
        if (!IsSavedRestoreAvailabilityCurrent(binding)) return;
        // ResourceManager may reuse a string instance for a later, unrelated
        // action. Only this exact publication belongs to the captured view.
        string ownedText = new(text.AsSpan());
        _savedRestoreCheckNotice = new(binding, ownedText);
        _notice = ownedText;
    }

    internal async Task<NativeSavedRestoreAvailability> ReadSavedRestoreAvailabilityAsync(CancellationToken ct = default)
    {
        var captured = CaptureSavedRestoreAvailability();
        if (captured.Owner is not { IsValid: true } owner) return captured;
        await _workspaceActivationGate.WaitAsync(ct);
        try
        {
            ct.ThrowIfCancellationRequested();
            if (!IsSavedRestoreAvailabilityCurrent(captured)) return captured;
            if (_ruleEnvironmentJournal is null || _ruleEnvironments is null) return captured;
            // A missing/unreadable disk record is not absence when the original
            // uncertain operation is still retained in this session.
            var pending = await Task.Run(() => _ruleEnvironmentJournal.ReadRestores(owner), ct);
            var journalImports = await Task.Run(() => _ruleEnvironmentJournal.ReadPortableImportSelections(owner), ct);
            var imports = journalImports;
            // Memory may retain an uncertain acknowledgement whose disk identity
            // is unavailable. Keep an exact selectable item; the check fails closed.
            imports = imports.Concat(_portablePendingRestores.Values.Where(p => p.Owner == owner.Owner.NormalizedValue
                && p.Decision is null && p.Roaming is null && !imports.Contains(p))).ToArray();
            if (imports.GroupBy(p => (p.Owner, p.Workspace, p.OperationId)).Any(group => group.Count() != 1))
                throw new InvalidOperationException("The saved import selection is ambiguous.");
            ct.ThrowIfCancellationRequested();
            if (!IsSavedRestoreAvailabilityCurrent(captured)) return captured;
            var current = captured with
            {
                HasPending = pending.Any(p => p.Decision is not null || p.Roaming is not null),
                SavedImports = imports
            };
            // Memory-only uncertain identities remain selectable, but cannot
            // validate a carried result when the journal identity is missing.
            var resumableImports = _savedImportCheckFeedback?.Values.Any(value => value.CanResumeOriginal) == true
                ? await Task.Run(() => journalImports.Where(p => _ruleEnvironmentJournal.CanResumeOriginalPortableImport(owner, p)).ToArray(), ct)
                : [];
            ct.ThrowIfCancellationRequested();
            if (!IsSavedRestoreAvailabilityCurrent(current)) return captured;
            RevalidateSavedImportChecks(current, journalImports, resumableImports);
            return current;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException
            or InvalidOperationException or System.Text.Json.JsonException)
        {
            // Unavailable is not empty. Never retire an identity during discovery.
            return captured;
        }
        finally { _workspaceActivationGate.Release(); }
    }

    internal bool IsPortableReviewCurrent(NativePortableRunnerReview review)
        => !_lifetime.IsCancellationRequested && ReferenceEquals(review.Continuation.Issuer, this)
            && IsContinuationSelectionCurrent(review.Continuation.Owner, review.Continuation.Selection);
    internal bool IsPortableOwnerCurrent(NativePortableRunnerReview review)
        => IsContinuationOwnerCurrent(review.Continuation.Owner);

    internal bool IsPortableSavedRunnerCurrent(NativePortableRunnerReview review)
    {
        if (!review.IsDurablySaved || _lifetime.IsCancellationRequested || !IsPortableOwnerCurrent(review)) return false;
        var expected = review.Continuation.Expected.Snapshot.Workspace;
        // During opening the old selection is still displayed. After publication,
        // only the exact accepted owner/workspace/revision may retain the row.
        return ReferenceEquals(State.Session, review.Continuation.Selection)
            || State.DisplayOwnerContext == review.Continuation.Owner
                && State.Session.OwnerContext == review.Continuation.Owner
                && State.WorkspaceId == expected.Id && State.Session.ActiveWorkspaceId == expected.Id
                && State.ContentRevision == expected.ContentRevision && State.SavedRevision == expected.SavedRevision;
    }

    // Display advice only. Export still takes the activation gate and validates
    // the owner, selected revision and Core's frozen-source binding before output.
    // Never repair availability by reloading a runner or discarding edits.
    public string? PortableRunnerExportUnavailableReason
    {
        get
        {
            try
            {
                if (PortableExportPending is { } pending)
                    return !CanAcknowledgePortableExport(pending)
                        ? PhoneStrings.Get("HomePortableOtherOwner", "Switch back to the local profile or account you used for this export to check the file.")
                        : pending.PickerStarted
                        ? PhoneStrings.Get("HomePortableCheckInterruptedFile", "Your runner is saved on this device. Open Files and check whether the export is complete. Close the file picker, then confirm below.")
                        : PhoneStrings.Get("HomePortablePreparationInterrupted", "The export stopped before Files opened. Your runner is saved on this device. Confirm below to export again.");
            }
            catch (IOException) { return PhoneStrings.Get("HomePortableStorageBusy", "Export storage is busy or unavailable. Your runner is saved on this device. Try again when the current operation finishes."); }
            catch (UnauthorizedAccessException) { return PhoneStrings.Get("HomePortableStorageUnavailable", "The app can’t access its export storage. Your runner is saved on this device."); }
            if (_localRunnerAdoptionRecoveryPending)
                return PhoneStrings.Get("HomePortableExportRecovery", "Use Finish runner transfer on the runner list to finish the pending transfer before exporting. Keep this device's saved data.");
            if (!TryCaptureWorkspaceOwner(out var owner) || owner is not { IsValid: true }
                || State.Session.OwnerContext != owner || _shellPresenter.State.OwnerContext != owner)
                return PhoneStrings.Get("HomePortableExportOwner", "Return to this runner's original local mode or account, then open its saved runner. Export cannot use another owner's data.");
            if (State.WorkspaceId is null)
                return PhoneStrings.Get("HomePortableExportOpenRunner", "Open a saved runner to export it with its rules.");
            if (State.DisplayOwnerContext != owner || State.Session.ActiveWorkspaceId != State.WorkspaceId
                || State.ActiveWorkspace is null || _shellPresenter.State.ActiveWorkspaceId != State.WorkspaceId)
                return PhoneStrings.Get("HomePortableExportSelection", "The saved runner selection is not ready. Check the current runner and its local mode or account before opening the saved runner again. Keep any unsaved changes.");
            if (State.ActiveWorkspace.ConflictState is not null)
                return PhoneStrings.Get("HomePortableExportConflict", "Open the current runner and resolve its sync conflict before exporting. Keep both versions until you have reviewed them.");
            if (State.IsDirty)
                return PhoneStrings.Get("HomePortableExportUnsaved", "Open the current runner and save your changes before exporting its frozen rules.");
            if (!IsWorkspaceOwnerInitialized())
                return PhoneStrings.Get("HomePortableExportStateUnavailable", "The current runner or local store has an unresolved error. Check the current runner and Settings, and finish recovery before exporting. Keep any unsaved changes.");
            if (_ruleEnvironments is null || _ruleEnvironmentJournal is null)
                return PhoneStrings.Get("HomePortableExportRulesUnavailable", "Frozen-rule export is unavailable in this app session. Keep the saved runner and its rule packages. Reopen the app after saving your changes, then try again.");
            return null;
        }
    }

    public bool CanExportPortableRunner => PortableRunnerExportUnavailableReason is null;

    public Task<bool> ExportPortableRunnerAsync(CancellationToken ct = default)
        => ExportPortableRunnerAsync(null, ct);

    internal async Task<bool> ExportPortableRunnerAsync(Action? openingPicker, CancellationToken ct,
        IProgress<NativePortableExportStage>? progress = null)
    {
        var selected = new NativePortableExportSelection(State);
        progress?.Report(NativePortableExportStage.WaitingForRunner);
        await _workspaceActivationGate.WaitAsync(ct);
        try
        {
            if (!CanExportPortableRunner || !TryCaptureWorkspaceOwner(out var captured)
                || captured is not { IsValid: true } owner || State.WorkspaceId is not { } id)
                throw new InvalidOperationException(PortableRunnerExportUnavailableReason
                    ?? "The saved runner selection is not ready. Reopen it before exporting.");
            if (!selected.Matches(State)) throw new InvalidOperationException("The saved runner changed. Reopen it before exporting.");
            using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(ct, _lifetime.Token);
            bool Current() => !lifetime.IsCancellationRequested && IsContinuationOwnerCurrent(owner)
                && selected.Matches(State) && !State.IsDirty && State.ActiveWorkspace?.ConflictState is null;
            progress?.Report(NativePortableExportStage.PreparingRules);
            using var operation = _ruleEnvironmentJournal!.BeginPortableExport(owner.Owner.NormalizedValue);
            await Task.Run(() => operation.PrepareAsync(
                () => _ruleEnvironments!.ExportAsync(owner, id, lifetime.Token),
                exported =>
                {
                    bool expected = Current() && exported.Transfer.Binding.OwnerId == owner.Owner.NormalizedValue
                        && exported.Transfer.Binding.WorkspaceId == id
                        && exported.Transfer.Binding.ContentRevision == selected.ContentRevision
                        && exported.Transfer.Binding.SavedRevision == selected.SavedRevision;
                    // Core has returned and the original selection still matches.
                    // PrepareAsync now frames the file; it still owns/disposes the export.
                    if (expected) progress?.Report(NativePortableExportStage.PreparingFile);
                    return expected;
                },
                lifetime.Token), lifetime.Token);
            // PrepareAsync has released and wiped its exported archive. Only the
            // private file and a weak session identity cross the Android picker.
            if (!Current()) throw new OperationCanceledException("The original export context changed.");
            openingPicker?.Invoke();
            lifetime.Token.ThrowIfCancellationRequested();
            operation.MarkPickerStarted();
            bool written = await _documents.SavePortableRunnerAsync(operation.RequestCode,
                "runner" + WorkspacePortableRunnerFile.Extension, WorkspacePortableRunnerFile.MediaType,
                operation.Content, Current, lifetime.Token);
            if (!Current()) throw new OperationCanceledException("The original export context changed.");
            operation.Settle();
            _notice = written
                ? PhoneStrings.Get("HomePortableFileExported", "Runner file exported with the character, settings and frozen rules. Keep the file private.")
                : PhoneStrings.Get("HomePortableFileCanceledChecked", "Export canceled. Check Files for an empty or incomplete file before trying again.");
            return written;
        }
        finally
        {
            _workspaceActivationGate.Release();
            NotifyChanged();
        }
    }

    internal AndroidRuleEnvironmentTransferJournal.PortableExportPending? PortableExportPending
    {
        get
        {
            if (_ruleEnvironmentJournal is null) return null;
            return _ruleEnvironmentJournal.ReadPortableExportPending();
        }
    }

    internal bool CanAcknowledgePortableExport(AndroidRuleEnvironmentTransferJournal.PortableExportPending pending)
        => TryCaptureWorkspaceOwner(out var captured) && captured is { IsValid: true } owner
            && AndroidRuleEnvironmentTransferJournal.IsPortableExportOwner(pending, owner.Owner.NormalizedValue);

    internal async Task AcknowledgePortableExportAsync(AndroidRuleEnvironmentTransferJournal.PortableExportPending pending)
    {
        await _workspaceActivationGate.WaitAsync();
        try
        {
            if (!TryCaptureWorkspaceOwner(out var captured) || captured is not { IsValid: true } owner
                || !CanAcknowledgePortableExport(pending)) throw new InvalidOperationException("Return to the original export owner first.");
            _ruleEnvironmentJournal!.AcknowledgePortableExport(pending, owner.Owner.NormalizedValue);
            _notice = PhoneStrings.Get("HomePortableInterruptedAcknowledged", "File check confirmed. Your runner is saved on this device.");
        }
        finally { _workspaceActivationGate.Release(); NotifyChanged(); }
    }

    // InvalidDataException is sealed. Keep that existing public failure contract,
    // attaching typed, process-local presentation context instead of parsing text.
    // No document, incoming owner identifier or import authority is retained.
    private InvalidDataException PortableRunnerOwnerMismatch(
        OwnerContextStamp owner, WorkspaceSessionState selection, string incomingOwner)
    {
        var error = new InvalidDataException(PhoneStrings.Get("PortableImportWrongOwner", "This file belongs to a different owner. Open account-bound files with their original account. Open device-local files in local mode, then use Runners on this device for an explicit account adoption. The file will not be reassigned."));
        const string accountPrefix = "install-account-v1:";
        bool accountFile = incomingOwner.StartsWith(accountPrefix, StringComparison.Ordinal)
            && incomingOwner.Length == accountPrefix.Length + 64
            && incomingOwner.AsSpan(accountPrefix.Length).IndexOfAnyExcept("0123456789abcdef") < 0;
        var account = _account.Snapshot;
        if (owner.Owner.IsLocalSingleUser && accountFile
            && account.Status == AndroidAccountLinkStatus.Unlinked)
            error.Data[typeof(NativePortableRunnerAccountLink)] =
                new NativePortableRunnerAccountLink(this, owner, selection, account);
        return error;
    }

    internal bool TryGetPortableRunnerAccountLink(InvalidDataException error,
        out NativePortableRunnerAccountLink recovery)
    {
        recovery = error.Data[typeof(NativePortableRunnerAccountLink)] as NativePortableRunnerAccountLink ?? null!;
        return recovery is not null && ReferenceEquals(recovery.Issuer, this);
    }

    internal bool IsPortableRunnerAccountLinkCurrent(NativePortableRunnerAccountLink recovery)
    {
        if (recovery.Retired) return false;
        bool current = ReferenceEquals(recovery.Issuer, this)
            && ReferenceEquals(_account.Snapshot, recovery.Account)
            && _account.Snapshot.Status == AndroidAccountLinkStatus.Unlinked
            && recovery.Owner.Owner.IsLocalSingleUser
            && IsContinuationSelectionCurrent(recovery.Owner, recovery.Selection);
        if (!current) recovery.Retired = true;
        return current;
    }

    public Task<NativePortableRunnerReview?> ReviewPortableRunnerAsync(CancellationToken ct = default)
        => ReviewPortableRunnerAsync(ct, null);

    internal Task<NativePortableRunnerReview?> ReviewPortableRunnerAsync(CancellationToken ct, Action? fileSelected)
        => ReviewPortableRunnerAsync(ct, fileSelected, null);

    internal enum PortableRunnerReadStage { DecodingFile, ValidatingRulesAndRunner, ResolvingOriginal }

    internal async Task<NativePortableRunnerReview?> ReviewPortableRunnerAsync(CancellationToken ct, Action? fileSelected,
        Action<PortableRunnerReadStage>? stageChanged)
    {
        using var timings = new PortableImportTiming1810();
        using var totalTiming = PortableImportTiming1810.Begin("portable-review");
        using (PortableImportTiming1810.Begin("portable-activation-wait"))
            await _workspaceActivationGate.WaitAsync(ct);
        AndroidDocument? document = null;
        IWorkspaceRuleEnvironmentReview? core = null;
#if CHUMMER_API36_PROOF_INSTRUMENTATION
        using var proof = Api36ProofStatePublisher.TryObservePortableImport();
        void Mark(string stage, bool? result = null, IWorkspaceRuleEnvironmentReview? returnedCore = null)
            => Api36ProofStatePublisher.TryRecordPortableStage(proof?.Operation, stage, result, returnedCore);
#endif
        try
        {
            if (!IsWorkspaceOwnerInitialized() || !TryCaptureWorkspaceOwner(out var captured)
                || captured is not { IsValid: true } owner || _ruleEnvironments is null || _ruleEnvironmentJournal is null)
                throw new InvalidOperationException(PhoneStrings.Get("PortableImportStoreNotReady", "The local runner store is not ready. Reopen Home and try again."));
            var selection = State.Session;
            if (!IsContinuationSelectionCurrent(owner, selection))
                throw new InvalidOperationException(PhoneStrings.Get("PortableImportResolveCurrent", "Save or resolve the current runner before reviewing another file."));
            using (PortableImportTiming1810.Begin("portable-document-read"))
                document = await _documents.OpenPortableRunnerAsync(ct);
#if CHUMMER_API36_PROOF_INSTRUMENTATION
            Mark("document-return", document is not null);
#endif
            ct.ThrowIfCancellationRequested();
#if CHUMMER_API36_PROOF_INSTRUMENTATION
            Mark("document-cancellation-clear");
#endif
            if (document is null)
            {
#if CHUMMER_API36_PROOF_INSTRUMENTATION
                Mark("document-null");
#endif
                return null;
            }
            if (!IsContinuationSelectionCurrent(owner, selection))
            {
#if CHUMMER_API36_PROOF_INSTRUMENTATION
                Mark("selection-exit");
#endif
                return null;
            }
#if CHUMMER_API36_PROOF_INSTRUMENTATION
            Mark("selection-current");
            Mark("decode-start");
#endif
            fileSelected?.Invoke();
            stageChanged?.Invoke(PortableRunnerReadStage.DecodingFile);
            ct.ThrowIfCancellationRequested();
            WorkspacePortableRunnerPayload file;
            using (PortableImportTiming1810.Begin("portable-file-decode"))
                file = await Task.Run(() => WorkspacePortableRunnerFile.Decode(document.Content), ct);
            ct.ThrowIfCancellationRequested();
#if CHUMMER_API36_PROOF_INSTRUMENTATION
            Mark("decode-return");
#endif
            if (file.Transfer.Binding.OwnerId != owner.Owner.NormalizedValue)
            {
#if CHUMMER_API36_PROOF_INSTRUMENTATION
                Mark("owner-mismatch");
#endif
                throw PortableRunnerOwnerMismatch(owner, selection, file.Transfer.Binding.OwnerId);
            }
            if (await ReadPortableRestoreAsync(owner, file.Transfer.Binding.WorkspaceId, ct) is { } pending)
            {
#if CHUMMER_API36_PROOF_INSTRUMENTATION
                Mark("journal-branch", true);
#endif
                // Resolve only the journaled original operation. Opening today's
                // runner is separate; the newly selected file is not dispatched.
                ct.ThrowIfCancellationRequested();
                stageChanged?.Invoke(PortableRunnerReadStage.ResolvingOriginal);
                ct.ThrowIfCancellationRequested();
                var recovered = await RecoverPortableRestoreAsync(owner, pending, ct);
#if CHUMMER_API36_PROOF_INSTRUMENTATION
                Mark("recovery-return");
#endif
                if (!ct.IsCancellationRequested)
                {
                    if (IsContinuationSelectionCurrent(owner, selection))
                        _notice = PortableRunnerRecoveryPresentation.Message(recovered, afterConfirmation: true);
#if CHUMMER_API36_PROOF_INSTRUMENTATION
                    else Mark("selection-exit");
#endif
                }
#if CHUMMER_API36_PROOF_INSTRUMENTATION
                else Mark("cancellation-exit");
#endif
                return null;
            }
#if CHUMMER_API36_PROOF_INSTRUMENTATION
            Mark("journal-branch", false);
            Mark("core-start");
#endif
            stageChanged?.Invoke(PortableRunnerReadStage.ValidatingRulesAndRunner);
            ct.ThrowIfCancellationRequested();
            try { core = await _ruleEnvironments.ReviewAsync(owner, file.Bytes, file.Transfer, ct); }
            catch (Exception error) when (error is InvalidOperationException or InvalidDataException or NotSupportedException)
            {
                ct.ThrowIfCancellationRequested();
                throw new InvalidDataException(PhoneStrings.Get("PortableImportInvalid", "The portable runner cannot be admitted. Its character, edition, settings or frozen packages are invalid, incomplete or unsupported. Keep the original file, update both apps if needed, and export a complete bundle from the source device. No default rules were selected."));
            }
#if CHUMMER_API36_PROOF_INSTRUMENTATION
            Mark("core-return", returnedCore: core);
#endif
            ct.ThrowIfCancellationRequested();
#if CHUMMER_API36_PROOF_INSTRUMENTATION
            Mark("review-cancellation-clear");
#endif
            if (_lifetime.IsCancellationRequested)
            {
#if CHUMMER_API36_PROOF_INSTRUMENTATION
                Mark("lifetime-exit");
#endif
                return null;
            }
            if (!IsContinuationSelectionCurrent(owner, selection))
            {
#if CHUMMER_API36_PROOF_INSTRUMENTATION
                Mark("selection-exit");
#endif
                return null;
            }
            var review = new NativePortableRunnerReview(new(this, owner, core.Expected, selection, core), ct)
#if CHUMMER_API36_PROOF_INSTRUMENTATION
                { ProofOperation = proof?.Operation }
#endif
                ;
            core = null; // ownership passes to the disposable native review
#if CHUMMER_API36_PROOF_INSTRUMENTATION
            Mark("review-issued");
#endif
            return review;
        }
#if CHUMMER_API36_PROOF_INSTRUMENTATION
        catch (OperationCanceledException)
        {
            Mark("cancellation-exit");
            throw;
        }
        catch (Exception)
        {
            Mark("exception-exit");
            throw;
        }
#endif
        finally
        {
            core?.Dispose();
            if (document is not null) CryptographicOperations.ZeroMemory(document.Content);
            _workspaceActivationGate.Release();
            NotifyChanged();
        }
    }

    public async Task<NativeWorkspaceContinuationOpenResult> ConfirmPortableRunnerAsync(
        NativePortableRunnerReview portable, bool explicitlyConfirmed, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(portable);
        var review = portable.Continuation;
        if (!review.TryClaim(this)) return new(new(WorkspaceContinuationRestoreOutcome.ReviewConsumed), null);
        if (explicitlyConfirmed && (portable.Environment is null || portable.Core.Character is null))
        { review.Dispose(); return new(new(WorkspaceContinuationRestoreOutcome.Rejected), null); }
        if (!explicitlyConfirmed) { review.Dispose(); return new(new(WorkspaceContinuationRestoreOutcome.Canceled), null); }
        WorkspaceContinuationRestoreResult result = new(WorkspaceContinuationRestoreOutcome.Unavailable);
        SetPortableConfirmationStatus(portable, PhoneStrings.Get("PortableImportWaiting", "Waiting to import the runner…"));
        try { await _workspaceActivationGate.WaitAsync(ct); }
        catch { review.Dispose(); throw; }
        try
        {
            if (!portable.IsCurrent || ct.IsCancellationRequested
                || _ruleEnvironments is null || _ruleEnvironmentJournal is null
                || _presenter is not IOwnerBoundWorkspaceRuleEnvironmentPresenter presenter)
                return new(new(WorkspaceContinuationRestoreOutcome.Conflict, ReopenRequired: true), null);
            var core = portable.Core;
            SetPortableConfirmationStatus(portable, PhoneStrings.Get("PortableImportCheckingEarlier", "Checking for an earlier import…"));
            if (await ReadPortableRestoreAsync(review.Owner, core.Transfer.Binding.WorkspaceId, ct) is { } pending)
            {
                SetPortableConfirmationStatus(portable, PhoneStrings.Get("PortableImportResolvingEarlier", "Resolving the earlier import…"));
                result = await RecoverPortableRestoreAsync(review.Owner, pending, ct);
                if (portable.IsCurrent && !ct.IsCancellationRequested)
                    _notice = PortableRunnerRecoveryPresentation.Message(result, afterConfirmation: true);
                return new(result, null);
            }
            // Shared native journal records the original operation BEFORE Core's
            // single confirmation. It works with the existing device-local owner lease.
            result = await ConfirmPortableRuleEnvironmentAsync(portable, ct);
            if (result.Outcome is not (WorkspaceContinuationRestoreOutcome.Applied
                or WorkspaceContinuationRestoreOutcome.Recovered or WorkspaceContinuationRestoreOutcome.AlreadyCurrent))
            {
                // A modal return can precede Home's next appearance. Retain the
                // actual outcome for that appearance even when Home cannot show
                // an immediate alert. Unknown writes still keep their journal.
                if (IsContinuationOwnerCurrent(review.Owner))
                    _notice = PortableRunnerRecoveryPresentation.Message(result, afterConfirmation: true);
                return new(result, null);
            }
            portable.IsDurablySaved = true;
            SetPortableConfirmationStatus(portable, PhoneStrings.Get("PortableImportOpening", "Runner saved on this device. Opening it with its frozen rules…"));
            if (ct.IsCancellationRequested || !portable.IsCurrent)
            {
                if (IsContinuationOwnerCurrent(review.Owner)) _notice = PortableStoredNotice;
                return new(result, null);
            }
            if (!await presenter.ActivateRuleEnvironmentAsync(review.Owner, core.Transfer, review.Expected, result.Receipt, ct)
                || !IsContinuationOwnerCurrent(review.Owner))
            {
                if (IsContinuationOwnerCurrent(review.Owner)) _notice = PortableStoredNotice;
                return new(result, null);
            }
            SetPortableConfirmationStatus(portable, PhoneStrings.Get("PortableImportUpdatingList", "Updating the runner list…"));
            await SyncShellAsync(ct);
            var expected = review.Expected.Snapshot.Workspace;
            if (ct.IsCancellationRequested || _lifetime.IsCancellationRequested
                || !IsContinuationOwnerCurrent(review.Owner) || State.WorkspaceId != expected.Id
                || State.ContentRevision != expected.ContentRevision || State.SavedRevision != expected.SavedRevision)
                return new(result, null);
            RestorePlayState();
            _notice = PhoneStrings.Get("PortableImportOpened", "Portable runner opened with the reviewed frozen rules.");
            return new(result, new(NativeWorkspaceActivationKind.LocalFile, expected.Id)
            {
                OriginalOwner = review.Owner,
                ExpectedContentRevision = expected.ContentRevision,
                ExpectedSavedRevision = expected.SavedRevision
            });
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // A thrown acknowledgement/display failure does not establish that the
            // write failed. Keep the original operation in memory and in its durable journal.
            if (IsContinuationOwnerCurrent(review.Owner)) _notice = result.Outcome is WorkspaceContinuationRestoreOutcome.Applied
                or WorkspaceContinuationRestoreOutcome.Recovered ? PortableStoredNotice
                : PortableRunnerRecoveryPresentation.Message(new(WorkspaceContinuationRestoreOutcome.Unavailable), true);
            return new(result, null);
        }
        finally
        {
            review.Dispose();
            _workspaceActivationGate.Release();
            try { NotifyChanged(); }
            catch (Exception error) when (error is not OutOfMemoryException) { /* Preserve the original result. */ }
        }
    }

    private void SetPortableConfirmationStatus(NativePortableRunnerReview portable, string status)
    {
        if (!IsPortableOwnerCurrent(portable)) return;
        portable.ConfirmationStatus = status;
        // A display subscriber must not prevent dispatch, lose an acknowledgement
        // or change journal retirement. Home reads the latest phase on appearance.
        try { NotifyChanged(); }
        catch (Exception error) when (error is not OutOfMemoryException) { }
    }

    private async Task<AndroidRuleEnvironmentTransferJournal.PendingRestore?> ReadPortableRestoreAsync(
        OwnerContextStamp owner, CharacterWorkspaceId id, CancellationToken ct)
    {
        using var timing = PortableImportTiming1810.Begin("portable-pending-lookup");
        var key = (owner.Owner.NormalizedValue, id.Value);
        if (_portablePendingRestores.TryGetValue(key, out var remembered)) return remembered;
        var pending = await Task.Run(() => _ruleEnvironmentJournal!.ReadRestore(owner, id), ct);
        if (pending is not null) _portablePendingRestores[key] = pending;
        return pending;
    }

    private async Task<WorkspaceContinuationRestoreResult> RecoverPortableRestoreAsync(OwnerContextStamp owner,
        AndroidRuleEnvironmentTransferJournal.PendingRestore pending, CancellationToken ct, NativeSavedRestoreAvailability? selection = null)
    {
        using var timing = PortableImportTiming1810.Begin("portable-pending-recovery");
        var key = (pending.Owner, pending.Workspace);
        _portablePendingRestores[key] = pending;
        try
        {
            var result = await RecoverSavedRestoreAsync(owner, pending, ct, selection is null ? null : () => IsSavedRestoreAvailabilityCurrent(selection));
            // Require both the original Core proof and successful durable retirement.
            // In particular, a deleted/corrupt journal must never enable a fresh review.
            bool terminal = result.Outcome == WorkspaceContinuationRestoreOutcome.Recovered
                || result.RuleUpdate?.State is WorkspaceRuleUpdateState.NoMutation or WorkspaceRuleUpdateState.PreservedBranchOnly;
            if (terminal && IsContinuationOwnerCurrent(owner)
                && await Task.Run(() => _ruleEnvironmentJournal!.ReadRestore(owner, new(pending.Workspace)), ct) is null)
                _portablePendingRestores.Remove(key);
            return result;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException)
        { return new(WorkspaceContinuationRestoreOutcome.Unavailable); }
    }

    private async Task<WorkspaceContinuationRestoreResult> ConfirmPortableRuleEnvironmentAsync(
        NativePortableRunnerReview portable, CancellationToken ct)
    {
        var owner = portable.Continuation.Owner;
        var core = portable.Core;
        ct.ThrowIfCancellationRequested();
        if (!portable.IsCurrent) return new(WorkspaceContinuationRestoreOutcome.Conflict, ReopenRequired: true);
        if (core.Result.Outcome == WorkspaceContinuationRestoreOutcome.AlreadyCurrent) return core.Result;
        if (core.OperationId == Guid.Empty || core.AdmissionDigest is null)
            return new(WorkspaceContinuationRestoreOutcome.Rejected);
        string? decision = core.UpdatePreview is null ? null : RuleUpdateDecision;
        var key = (owner.Owner.NormalizedValue, core.Transfer.Binding.WorkspaceId.Value);
        var selection = decision is null && portable.Ruleset == "sr5"
            ? new AndroidRuleEnvironmentTransferJournal.PortableImportSelection(
                AndroidRuleEnvironmentTransferJournal.PortableImportSelection.SchemaV1, "sr5",
                PhoneStrings.RunnerName(core.Character?.Name, core.Character?.Alias), core.Transfer) : null;
        // Recheck within the queued journal work, then again before dispatch. Core
        // still owns owner leases, target/revision checks and the single publication.
        SetPortableConfirmationStatus(portable, PhoneStrings.Get("PortableImportPreparingSave", "Preparing to save the runner…"));
        AndroidRuleEnvironmentTransferJournal.PendingRestore identity;
        WorkspaceContinuationRestoreResult result;
        if (decision is not null)
        {
            if (_account is not AndroidAccountLinkService account) return new(WorkspaceContinuationRestoreOutcome.Unavailable);
            SetPortableConfirmationStatus(portable, PhoneStrings.Get("PortableImportCheckingSaving", "Checking frozen rules and saving the runner locally…"));
            var attempt = await ConfirmAmendmentAsync(account, _ruleEnvironmentJournal!, owner, core.Transfer, core.OperationId,
                core.AdmissionDigest, null, () => portable.IsCurrent, original =>
                {
                    _portablePendingRestores[key] = original;
                    return _ruleEnvironments!.ConfirmAsync(owner, core, true, ct);
                }, ct);
            if (attempt.Identity is null) return attempt.Result;
            identity = attempt.Identity;
            result = ReconcileRuleUpdateResult(attempt.Result, identity, core.Transfer, recovering: false);
        }
        else
        {
            identity = await Task.Run(() =>
            {
                ct.ThrowIfCancellationRequested();
                if (!portable.IsCurrent) throw new OperationCanceledException();
                return _ruleEnvironmentJournal!.RecordRestore(owner, core.Transfer, core.OperationId, core.AdmissionDigest, portableImport: selection);
            }, ct);
            _portablePendingRestores[key] = identity;
            SetPortableConfirmationStatus(portable, PhoneStrings.Get("PortableImportCheckingSaving", "Checking frozen rules and saving the runner locally…"));
            if (ct.IsCancellationRequested || !portable.IsCurrent)
            {
                // We have not called Core: this is a known non-dispatch, not an unknown result.
                var canceled = new WorkspaceContinuationRestoreResult(WorkspaceContinuationRestoreOutcome.Canceled);
                var retirement = await RetirePortableRestoreAsync(owner, identity);
                return retirement == RestoreJournalRetirement.Completed ? canceled : RestoreRetirementPending(canceled, retirement);
            }
            result = await _ruleEnvironments!.ConfirmAsync(owner, core, true, ct);
        }
        bool knownUnapplied = result.Receipt is null && result.RuleUpdate is null
            && result.Outcome is WorkspaceContinuationRestoreOutcome.Conflict or WorkspaceContinuationRestoreOutcome.Rejected
                or WorkspaceContinuationRestoreOutcome.ReviewExpired or WorkspaceContinuationRestoreOutcome.Canceled;
        bool terminal = decision is null
            ? knownUnapplied || result.Outcome is WorkspaceContinuationRestoreOutcome.Applied or WorkspaceContinuationRestoreOutcome.Recovered
            : result.RuleUpdate?.State is WorkspaceRuleUpdateState.NoMutation or WorkspaceRuleUpdateState.PreservedBranchOnly
                or WorkspaceRuleUpdateState.CommittedUpdate;
        if (terminal)
        {
            SetPortableConfirmationStatus(portable, PhoneStrings.Get("PortableImportFinishing", "Finishing the local import…"));
            var retirement = await RetirePortableRestoreAsync(owner, identity);
            if (retirement != RestoreJournalRetirement.Completed) return RestoreRetirementPending(result, retirement);
        }
        return result;
    }

    private async Task<RestoreJournalRetirement> RetirePortableRestoreAsync(OwnerContextStamp owner,
        AndroidRuleEnvironmentTransferJournal.PendingRestore identity)
    {
        try
        {
            var id = new CharacterWorkspaceId(identity.Workspace);
            var retirement = await CompleteOriginalRestoreJournalAsync(owner, id, identity.OperationId, identity.AdmissionDigest,
                CancellationToken.None, ExactOrdinaryRestore(identity), expected: identity);
            if (retirement != RestoreJournalRetirement.Completed) return retirement;
            if (!IsContinuationOwnerCurrent(owner)) return RestoreJournalRetirement.OwnerChanged;
            if (await Task.Run(() => _ruleEnvironmentJournal!.ReadRestore(owner, id)) is not null)
                return RestoreJournalRetirement.IdentityMismatch;
            _portablePendingRestores.Remove((identity.Owner, identity.Workspace));
            return RestoreJournalRetirement.Completed;
        }
        catch (Exception error) when (error is not OutOfMemoryException) { return ClassifyRestoreRetirementFailure(error); }
    }

    // Explicit navigation, separate from original-operation recovery. A restore
    // can commit without activation, after this session's roster was loaded.
    public Task RefreshLocalRunnersAsync(CancellationToken ct = default)
        => RefreshLocalRunnersAsync(null, ct);

    private async Task RefreshLocalRunnersAsync(OwnerContextStamp? expectedOwner, CancellationToken ct,
        NativeRunnerDeletionRequest? deletionRetry = null, Func<bool>? current = null)
    {
        using var idleBudget = deletionRetry is null ? null
            : new CancellationTokenSource(TimeSpan.FromSeconds(5), RunnerDeletionTimeProvider);
        using var waitCancellation = idleBudget is null ? null
            : CancellationTokenSource.CreateLinkedTokenSource(ct, idleBudget.Token);
        CancellationToken waitToken = waitCancellation?.Token ?? ct;
        var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int invalidated = 0;
        bool entered = false;
        bool watching = deletionRetry is not null;
        void ObserveDeletionTarget(object? sender, EventArgs args)
        {
            // Observe every publication, including changes reverted before the UI
            // continuation runs. Never invoke the page-lifetime callback here.
            if (!IsDeletionRetryTargetCurrent(deletionRetry!, State))
                Interlocked.Exchange(ref invalidated, 1);
            Interlocked.Exchange(ref changed,
                new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)).TrySetResult();
        }
        if (watching) _presenter.StateChanged += ObserveDeletionTarget;
        try
        {
            await _workspaceActivationGate.WaitAsync(waitToken);
            entered = true;
            if (deletionRetry is not null)
            {
                while (true)
                {
                    // Capture the signal before reading state so an idle event
                    // between the read and await cannot be lost.
                    Task signal = Volatile.Read(ref changed).Task;
                    waitToken.ThrowIfCancellationRequested();
                    if (!current!()) return;
                    var observed = State;
                    if (Volatile.Read(ref invalidated) != 0
                        || !IsDeletionRetryTargetCurrent(deletionRetry, observed)) throw new StaleDeletion();
                    if (!observed.IsBusy) break;
                    await signal.WaitAsync(waitToken);
                }
                _presenter.StateChanged -= ObserveDeletionTarget;
                watching = false;
                idleBudget!.CancelAfter(Timeout.InfiniteTimeSpan);
            }
            var original = State;
            if (deletionRetry is not null
                && (Volatile.Read(ref invalidated) != 0
                    || !IsDeletionRetryTargetCurrent(deletionRetry, original))) throw new StaleDeletion();
            if (!IsWorkspaceOwnerInitialized() || original.IsBusy
                || original.Session.OwnerContext is not { IsValid: true } owner
                || (expectedOwner is not null && expectedOwner != owner)
                || !IsContinuationOwnerCurrent(owner)) return;
            // A deletion review can still verify a dirty row without refreshing
            // away its draft, just as the original stale-row retry did.
            if (deletionRetry is not null && (original.IsDirty || original.ConflictState is not null)) return;
            if (original.IsDirty || original.ConflictState is not null)
                throw new InvalidOperationException("Save or resolve the current runner before refreshing the local runner list.");
            var refresh = _presenter as IOwnerBoundWorkspaceRefreshPresenter;
            if (original.WorkspaceId is not null && (original.DisplayOwnerContext != owner || refresh is null)) return;
            // Shell performs the Core roster read under the original owner;
            // the presenter restores those issued rows without loading a runner.
            await _shellPresenter.SyncWorkspaceContextAsync(owner, original.Session.ActiveWorkspaceId, ct);
            ct.ThrowIfCancellationRequested();
            if (!IsContinuationOwnerCurrent(owner) || !ReferenceEquals(State, original)) return;
            if (original.WorkspaceId is not null
                && _presenter is IOwnerBoundWorkspaceRosterRefreshPresenter roster
                && await roster.TryRefreshRosterAsync(owner, original, ct))
            {
                RetainSavedImportChecksAfterRosterRefresh(original.Session, owner);
                return;
            }
            ct.ThrowIfCancellationRequested();
            if (!IsContinuationOwnerCurrent(owner) || !ReferenceEquals(State, original)) return;
            await _presenter.InitializeAsync(ct);
            // Startup roster rows carry saved-status summaries, not authoritative
            // revision counters. If current Core authority could not prove the
            // real view unchanged, retain the original full refresh behavior.
            if (original.WorkspaceId is { } selected && State.WorkspaceId == selected
                && IsContinuationOwnerCurrent(owner))
            {
                await refresh!.LoadAsync(owner, selected, ct);
                // A reloaded document is a new view. Explain the invalidation
                // beside the same import instead of silently dropping its result.
                RetainSavedImportChecksAfterRosterRefresh(original.Session, owner, runnerReloaded: true);
            }
            // With no loaded runner there is no document to replace; retain
            // only when the owner and empty selection still match after discovery.
            if (original.WorkspaceId is null && State.WorkspaceId is null)
                RetainSavedImportChecksAfterRosterRefresh(original.Session, owner);
        }
        catch (OperationCanceledException) when (idleBudget?.IsCancellationRequested == true && !ct.IsCancellationRequested)
        {
            throw new StaleDeletion();
        }
        finally
        {
            if (watching) _presenter.StateChanged -= ObserveDeletionTarget;
            if (entered) { _workspaceActivationGate.Release(); NotifyChanged(); }
        }
    }

    internal Task<WorkspaceContinuationRestoreResult> CheckSavedPortableImportAsync(
        NativeSavedRestoreAvailability selection, AndroidRuleEnvironmentTransferJournal.PendingRestore original,
        CancellationToken ct = default)
        => CheckSavedPortableImportCoreAsync(selection, original, resumeOriginal: false, ct);

    internal Task<WorkspaceContinuationRestoreResult> ResumeSavedPortableImportAsync(
        NativeSavedRestoreAvailability selection, AndroidRuleEnvironmentTransferJournal.PendingRestore original,
        CancellationToken ct = default)
        => CheckSavedPortableImportCoreAsync(selection, original, resumeOriginal: true, ct);

    internal Task<WorkspaceContinuationRestoreResult> AcknowledgeSavedPortableImportAsync(
        NativeSavedRestoreAvailability selection, AndroidRuleEnvironmentTransferJournal.PendingRestore original,
        CancellationToken ct = default)
        => CheckSavedPortableImportCoreAsync(selection, original, resumeOriginal: false, ct, acknowledgeVerified: true);

    private async Task<WorkspaceContinuationRestoreResult> CheckSavedPortableImportCoreAsync(
        NativeSavedRestoreAvailability selection, AndroidRuleEnvironmentTransferJournal.PendingRestore original,
        bool resumeOriginal, CancellationToken ct, bool acknowledgeVerified = false)
    {
        var unavailable = new WorkspaceContinuationRestoreResult(WorkspaceContinuationRestoreOutcome.Unavailable);
        bool canResumeOriginal = false;
        bool originalMatched = false;
        WorkspaceContinuationRestoreResult? resumeObservation = null;
        await _workspaceActivationGate.WaitAsync(ct);
        try
        {
            if (!IsSavedRestoreAvailabilityCurrent(selection) || !selection.SavedImports.Contains(original)
                || selection.Owner is not { IsValid: true } owner) return unavailable;
            if (resumeOriginal && !CanResumeSavedPortableImport(selection, original)) return unavailable;
            if (acknowledgeVerified && !CanAcknowledgeSavedPortableImport(selection, original)) return unavailable;
            // Consume presentation eligibility before any await. Durable dispatch
            // fencing below remains authoritative across processes and refreshes.
            _savedImportCheckFeedback?.Remove(original);
            SetSavedRestoreCheckNotice(selection, acknowledgeVerified
                ? PhoneStrings.Get("SavedImportAcknowledging", "Acknowledging this verified import…")
                : resumeOriginal
                ? PhoneStrings.Get("SavedImportResuming", "Resuming only this original import…")
                : PhoneStrings.Get("SavedImportChecking", "Checking whether this runner was saved on this device…"));
            NotifyChanged();
            if (original.PortableImport is not { } proof || !proof.Matches(original)
                || _ruleEnvironments is null || _ruleEnvironmentJournal is null)
                return Finish(unavailable);
            bool exact = await Task.Run(() =>
            {
                if (_account is not AndroidAccountLinkService account) return false;
                var authority = new AndroidAccountOwnerContextAccessor(account);
                if (!authority.TryAcquire(owner, out var lease)) return false;
                using (lease)
                {
                    canResumeOriginal = _ruleEnvironments is IOwnerBoundWorkspaceRuleEnvironmentResumeClient
                        && _ruleEnvironmentJournal.CanResumeOriginalPortableImport(owner, original);
                    return _ruleEnvironmentJournal.HasExactPortableImport(owner, original);
                }
            }, ct);
            if (!IsSavedRestoreAvailabilityCurrent(selection)) return unavailable;
            originalMatched = exact;
            if (!exact) return Finish(unavailable);
            if (resumeOriginal)
            {
                if (!canResumeOriginal) return Finish(unavailable);
                canResumeOriginal = false;
                // Exactly one selected identity. Never call the all-imports loop.
                // Core reconstructs the original staged input under current owner
                // authority; it never reviews or imports the user's file again.
                resumeObservation = await RecoverPortableRestoreAsync(owner, original, ct, selection);
                ct.ThrowIfCancellationRequested();
                if (!IsSavedRestoreAvailabilityCurrent(selection)) return unavailable;
            }
            // A resume return is not a saved claim. Require the same read-only
            // original-operation proof used by the status action, including after
            // an uncertain return. No readback can dispatch another continuation.
            var result = await _ruleEnvironments.ReadCompletedPortableImportAsync(owner, proof.Transfer,
                original.OperationId, original.AdmissionDigest, ct);
            ct.ThrowIfCancellationRequested();
            if (!IsSavedRestoreAvailabilityCurrent(selection)) return unavailable;
            // Missing proof is a read result, never permission to replay the import.
            if (result.Outcome == WorkspaceContinuationRestoreOutcome.RecoveryProofMissing
                && result.Receipt is null && result.RuleUpdate is null && result.Target is null)
                return Finish(result with { Blockers = [.. result.Blockers ?? [], .. resumeObservation?.Blockers ?? []] });
            var receipt = result.Receipt;
            if (result.Outcome != WorkspaceContinuationRestoreOutcome.Recovered || result.RuleUpdate is not null
                || receipt?.OperationId != original.OperationId || receipt.AdmissionDigest != original.AdmissionDigest
                || receipt.SourceDigest != original.ClosureDigest || receipt.SnapshotDigest != proof.Transfer.Binding.ContinuationDigest
                || receipt.ContentRevision != proof.Transfer.Binding.ContentRevision || receipt.SavedRevision != proof.Transfer.Binding.SavedRevision
                || result.Target is not { Exists: true } target || target.OwnerId != original.Owner || target.WorkspaceId.Value != original.Workspace)
                return Finish(unavailable);
            // Status remains read-only. Acknowledgement rechecks Core's original
            // receipt above; display eligibility never grants retirement authority.
            if (!resumeOriginal && !acknowledgeVerified) return Finish(result);
            // Only local bookkeeping may change. Reuse the exact atomic retirement
            // under a newly acquired owner lease; never open/save/activate the runner.
            var retirement = await CompleteOriginalRestoreJournalAsync(owner, new(original.Workspace), original.OperationId,
                original.AdmissionDigest, ct, original, acknowledgeVerified: acknowledgeVerified);
            if (!IsSavedRestoreAvailabilityCurrent(selection)) return unavailable;
            if (retirement != RestoreJournalRetirement.Completed) return Finish(RestoreRetirementPending(result, retirement));
            if (_portablePendingRestores.TryGetValue((original.Owner, original.Workspace), out var remembered)
                && remembered == original) _portablePendingRestores.Remove((original.Owner, original.Workspace));
            return Finish(result);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException or System.Text.Json.JsonException)
        { return Finish(unavailable); }
        finally { _workspaceActivationGate.Release(); if (IsSavedRestoreAvailabilityCurrent(selection)) NotifyChanged(); }

        WorkspaceContinuationRestoreResult Finish(WorkspaceContinuationRestoreResult result)
        {
            string message = acknowledgeVerified
                ? result.Outcome == WorkspaceContinuationRestoreOutcome.Recovered
                    ? PhoneStrings.Get("SavedImportAcknowledged", "Verified import acknowledged and removed from the pending list. Your runner and its latest saves are unchanged.")
                    : PhoneStrings.Get("SavedImportAcknowledgeFailed", "Acknowledgement could not finish. Keep this device's data. Check this same import again before acknowledging it; do not import the file again.")
                : result.Outcome == WorkspaceContinuationRestoreOutcome.Recovered
                ? !resumeOriginal
                    ? PhoneStrings.Get("SavedImportReadOnlyVerified", "Saved copy verified. Acknowledge this verified import below to clear it from the pending list. This check changed no saved data or import records. Your runner keeps its latest saves.")
                    : PhoneStrings.Get("SavedImportVerified", "This original import is verified. Use More runner actions → Refresh device list if the runner is missing, then open it to continue with its latest saves. Your current runner and draft are unchanged.")
                : result.Outcome == WorkspaceContinuationRestoreOutcome.RecoveryProofMissing ? SavedImportMissingProofMessage(result)
                : result.Receipt is not null
                    ? PhoneStrings.Get("SavedImportRetirementPending", "The original saved import was verified, but local recovery could not finish. Keep this device’s data and check this same import again in the original local mode or account. Do not import the file again.")
                    : PhoneStrings.Get("SavedImportUnavailable", "This exact saved import cannot be verified. Keep this device’s data and return to the original local mode or account to check again. If it still cannot be verified, retain the original file for support. Do not import it again.");
            if (!resumeOriginal && !acknowledgeVerified && result.Outcome != WorkspaceContinuationRestoreOutcome.Recovered)
                message = (originalMatched
                    ? PhoneStrings.Get("SavedImportReadOnlyMatched", "Original import record matched. A saved copy is not verified.")
                    : PhoneStrings.Get("SavedImportReadOnlyUnverified", "The original import record could not be matched or read. The saved result is unknown; unreadable data does not mean that a runner is absent.")) + " " + message;
            bool eligible = !resumeOriginal && !acknowledgeVerified && canResumeOriginal
                && result.Outcome == WorkspaceContinuationRestoreOutcome.RecoveryProofMissing
                && result.Receipt is null && result.RuleUpdate is null && result.Target is null
                && result.Blockers?.Contains("restore-original-stage-present-requires-validation") == true;
            if (eligible) message += " " + PhoneStrings.Get("SavedImportResumeEligible", "You can try resuming only this original import below. Other pending imports will not be resumed.");
            else if (!resumeOriginal && !acknowledgeVerified && result.Blockers?.Contains("restore-original-stage-present-requires-validation") == true)
                message += " " + PhoneStrings.Get("SavedImportReadOnlyRetained", "The original attempt is retained, but a safe continuation is not available. Keep this device's data and the original file for support; do not import it again.");
            SetSavedRestoreCheckNotice(selection, message);
            RememberSavedImportCheck(selection, original, message, eligible,
                canAcknowledgeVerified: !resumeOriginal && !acknowledgeVerified && originalMatched
                    && result.Outcome == WorkspaceContinuationRestoreOutcome.Recovered);
            return result;
        }
    }

    private static string SavedImportMissingProofMessage(WorkspaceContinuationRestoreResult result)
    {
        var blockers = result.Blockers ?? [];
        string? detail = blockers.Contains("restore-staged-record-unavailable")
            ? PhoneStrings.Get("SavedImportStageAbsent", "No exact staged record remains for this import on this device. It cannot be resumed from the archived data. This does not prove that it was never saved.")
            : blockers.Contains("restore-target-present-requires-reconciliation")
            ? PhoneStrings.Get("SavedImportCurrentRunnerUnproven", "A local runner exists, but it does not prove this original import. Recovery will not replace that runner or its later edits.")
            : blockers.Contains("restore-staged-original-identity-mismatch") || blockers.Contains("restore-original-absent-target-review-unproven")
            ? PhoneStrings.Get("SavedImportStageIdentityMismatch", "The archived record does not match this original import's identity, revisions, or original review. Recovery cannot use it to replace your runner.")
            : blockers.Contains("restore-staged-selection-ambiguous") || blockers.Contains("restore-staged-slot-unproven-or-target-changed")
            ? PhoneStrings.Get("SavedImportStageConflict", "The archived import cannot be safely matched to an unchanged destination. Keep the existing runner and the original import record.")
            : blockers.Contains("restore-retained-source-unavailable") || blockers.Contains("restore-staged-validation-unavailable")
                || blockers.Contains("restore-original-closure-reconstruction-mismatch") || blockers.Contains("restore-current-canonical-admission-unavailable")
            ? PhoneStrings.Get("SavedImportStageRulesUnavailable", "The original import's retained rules or exact archived data cannot be validated. Recovery cannot substitute today's rules or create a save receipt.")
            : blockers.Contains("restore-original-stage-present-requires-validation")
            ? PhoneStrings.Get("SavedImportStageRetained", "Archived data for this original import remains, but there is still no matching save proof. Any continuation must validate the original review and current owner. An earlier continuation is never repeated automatically.")
            : null;
        if (detail is null)
            return PhoneStrings.Get("SavedImportProofMissing", "No matching save receipt was found for this import on this device. This does not prove that the runner was not saved. Keep this device’s data and the original file, and check this same import again later. Do not import the file again.");
        return detail + " " + PhoneStrings.Get("SavedImportPreserveAndContinue", "Use More runner actions → Refresh device list and continue with any existing runner's latest save. Keep this device's data, this unresolved import record, and the original file for support; do not import it again. To start separately, save any current work, then choose New runner on Home. This does not resolve or replace the original import.");
    }

    public async Task CheckSavedPortableImportsAsync(CancellationToken ct = default)
    {
        using var recoveryAttempt = RecoveryPhaseMeasurement.BeginAttempt();
        using var activationPhase = RecoveryPhaseMeasurement.Begin(RecoveryPhase.ActivationWait);
        var binding = CaptureSavedRestoreAvailability();
        await _workspaceActivationGate.WaitAsync(ct);
        activationPhase?.Returned();
        try
        {
            ct.ThrowIfCancellationRequested();
            if (!IsSavedRestoreAvailabilityCurrent(binding) || binding.Owner is not { IsValid: true } owner
                || _ruleEnvironmentJournal is null || _ruleEnvironments is null) return;
            var durable = await Task.Run(() => _ruleEnvironmentJournal.ReadRestores(owner), ct);
            var pending = _portablePendingRestores.Values.Where(p => p.Owner == owner.Owner.NormalizedValue)
                .Concat(durable).DistinctBy(p => p.Workspace).ToArray();
            ct.ThrowIfCancellationRequested();
            if (!IsSavedRestoreAvailabilityCurrent(binding)) return;
            if (pending.Length == 0)
            {
                SetSavedRestoreCheckNotice(binding, PhoneStrings.Get("HomeImportRecoveryNone", "No interrupted import or restore needs recovery."));
                return;
            }
            SetSavedRestoreCheckNotice(binding, PhoneStrings.Get("HomeImportRecoveryProgress", "Resuming the original interrupted import…"));
            NotifyChanged();
            int recorded = 0, kept = 0, unresolved = 0;
            WorkspaceContinuationRestoreResult? retirementPending = null;
            foreach (var identity in pending)
            {
                var result = await RecoverPortableRestoreAsync(owner, identity, ct);
                ct.ThrowIfCancellationRequested();
                if (!IsSavedRestoreAvailabilityCurrent(binding)) return;
                if (result.Outcome == WorkspaceContinuationRestoreOutcome.Recovered) recorded++;
                else if (result.RuleUpdate?.State is WorkspaceRuleUpdateState.NoMutation or WorkspaceRuleUpdateState.PreservedBranchOnly) kept++;
                else
                {
                    unresolved++;
                    if (result.Blockers?.Contains("restore-journal-retirement-requires-recovery", StringComparer.Ordinal) == true)
                        retirementPending ??= result;
                }
            }
            string message = PortableRunnerRecoveryPresentation.BatchMessage(recorded, kept, unresolved);
            if (retirementPending is not null) message += "\n\n" + PortableRunnerRecoveryPresentation.RetirementDetail(retirementPending);
            SetSavedRestoreCheckNotice(binding, message);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException
            or System.Text.Json.JsonException)
        {
            SetSavedRestoreCheckNotice(binding, PhoneStrings.Get("HomeImportRecoveryFailed",
                "Recovery could not finish. Keep this device's saved data and try recovery again in the original local mode or account."));
        }
        finally { _workspaceActivationGate.Release(); NotifyChanged(); }
    }

    private static string PortableStoredNotice => PhoneStrings.Get("PortableImportStored", "The runner is stored locally. Open it from Home to continue with its latest save; do not repeat the import.");
}

internal static class PortableRunnerRecoveryPresentation
{
    // Fixed, localized reasons only. No exception text, paths, owner or operation
    // identifiers enter the notice. These details grant no recovery authority.
    internal static string RetirementDetail(WorkspaceContinuationRestoreResult result)
    {
        bool Has(string code) => result.Blockers?.Contains(code, StringComparer.Ordinal) == true;
        if (Has("restore-journal-owner-busy"))
            return PhoneStrings.Get("HomeImportRetirementBusy", "Another local action is still running. Wait for it to finish, then check saved imports. Do not import the file again.");
        if (Has("restore-journal-owner-changed") || Has("restore-journal-owner-unavailable"))
            return PhoneStrings.Get("HomeImportRetirementOwner", "The original local mode or account is no longer available. Return to it and check saved imports. Do not import the file again.");
        if (Has("restore-journal-identity-mismatch"))
            return PhoneStrings.Get("HomeImportRetirementIdentity", "The saved recovery record does not match this import. Keep this device's saved data and the original file. Do not import it again.");
        if (Has("restore-journal-storage-unavailable"))
            return PhoneStrings.Get("HomeImportRetirementStorage", "This device could not finish saving the recovery record. Keep its saved data and check saved imports again. Do not import the file again.");
        return PhoneStrings.Get("HomeImportRetirementFailed", "The local recovery check could not finish. Keep this device's saved data and check saved imports again. Do not import the file again.");
    }

    // Only known Core decision codes may be exposed in an accessibility identifier.
    internal static string ReviewDecisionIdentity(WorkspaceContinuationRestoreResult result)
        => "portable-runner-review-decision-" + result.Outcome + "-"
            + string.Join("-", (result.Blockers ?? []).Select(DecisionCodeForDisplay).Distinct().Take(8));

    private static string DecisionCodeForDisplay(string code)
        => code switch
        {
            "continuation-final-fence-rejected"
                or "current-rule-environment-canonical-admission-unavailable"
                or "current-rule-environment-canonical-consumption-unavailable"
                or "current-rule-environment-display-observation-changed"
                or "current-rule-environment-interpretation-mismatch"
                or "current-rule-environment-local-store-unavailable"
                or "current-rule-environment-reopen-required"
                or "private-closure-admission-no-longer-live"
                or "private-closure-already-current"
                or "private-closure-authority-unavailable"
                or "private-closure-canceled"
                or "private-closure-common-base-unproven"
                or "private-closure-current-source-admission-required"
                or "private-closure-invalid-or-unavailable"
                or "private-closure-local-capture-changed"
                or "private-closure-recovery-capacity"
                or "private-closure-review-expired"
                or "private-closure-target-revision-conflict"
                or "private-closure-target-unavailable"
                or "restore-journal-retirement-requires-recovery"
                or "restore-outcome-requires-recovery" => code,
            _ => "nonstandard-code"
        };

    internal static string BatchMessage(int recorded, int kept, int unresolved)
    {
        if (unresolved > 0)
            return PhoneStrings.Get("HomeImportRecoveryUnresolved", "The earlier import or restore is still unresolved. Keep this device's saved data and retry recovery in the original local mode or account. Do not import the file again.");
        if (kept > 0)
            return recorded > 0
                ? PhoneStrings.Get("HomeImportRecoveryMixed", "Recovery checks are complete. Some imports were recorded; other operations kept the current runner. Open local runners from Home for their latest saves.")
                : PhoneStrings.Get("HomeImportRecoveryKept", "Recovery checks are complete. The current runner was kept; no incoming replacement was applied.");
        return PhoneStrings.Get("HomeImportRecoveryRecorded", "The original import or restore was recorded. Open the local runner from Home for its latest save; do not import the file again.");
    }

    internal static string Message(WorkspaceContinuationRestoreResult result, bool afterConfirmation = false)
    {
        bool Has(string part) => result.Blockers?.Any(code => code.Contains(part, StringComparison.Ordinal)) == true;
        bool HasBlocker(string code) => result.Blockers?.Contains(code, StringComparer.Ordinal) == true;
        if (HasBlocker("restore-journal-retirement-requires-recovery"))
            return (result.Receipt is not null
                ? PhoneStrings.Get("HomeImportRecordedRecoveryPending", "The import was recorded locally, but its recovery check is unfinished. Resume interrupted import from Home before importing again.")
                : PhoneStrings.Get("HomeImportKeptRecoveryPending", "The current runner was kept, but the recovery check is unfinished. Resume interrupted import from Home before importing again."))
                + "\n\n" + RetirementDetail(result);
        if (result.RuleUpdate?.State == WorkspaceRuleUpdateState.Unknown || Has("requires-recovery")
            || result.Outcome is WorkspaceContinuationRestoreOutcome.RecoveryProofMissing or WorkspaceContinuationRestoreOutcome.ReviewConsumed
            || afterConfirmation && result.Outcome == WorkspaceContinuationRestoreOutcome.Unavailable)
            return PhoneStrings.Get("HomeImportRecoveryUnresolved", "The earlier import or restore is still unresolved. Keep this device's saved data and retry recovery in the original local mode or account. Do not import the file again.");
        if (result.Outcome is WorkspaceContinuationRestoreOutcome.Recovered or WorkspaceContinuationRestoreOutcome.Applied)
            return PhoneStrings.Get("HomeImportRecorded", "The original import was recorded. Open the local runner from Home for its latest save; do not import the file again.");
        if (result.Outcome == WorkspaceContinuationRestoreOutcome.Rejected && result.Blockers is ["current-rule-environment-interpretation-mismatch"])
            return PhoneStrings.Get("HomeImportRuleInterpretationChanged", "This device could not reproduce the rules saved in the export. Keep the file and your local runner. Update Chummer on both devices. On the device that exported the runner, open the original, check its enabled rule packages and export a new copy.");
        if (Has("profile") || Has("interpretation") || Has("unsupported") || Has("edition"))
            return PhoneStrings.Get("HomeImportRulesUnsupported", "This app cannot use the file's retained rules or edition. Update both apps to a compatible version and export again. No default rules will be substituted.");
        if (result.Outcome == WorkspaceContinuationRestoreOutcome.ReviewExpired || HasBlocker("private-closure-review-expired"))
            return PhoneStrings.Get("HomeImportReviewExpired", "The review expired. Review the same file again before confirming.");
        if (result.Outcome == WorkspaceContinuationRestoreOutcome.Conflict || Has("conflict"))
        {
            // Conflict also covers admission/final-fence refusals on a NEW target.
            // Only a recorded blocker can establish a saved-runner conflict.
            if (HasBlocker("continuation-target-changed") || HasBlocker("private-closure-target-revision-conflict"))
                return PhoneStrings.Get("HomeImportTargetChanged", "The local runner changed after this review. Keep the file and local runner. Return to Home, refresh the runner list and check the latest saved runner before reviewing the file again.");
            if (HasBlocker("private-closure-common-base-unproven"))
                return PhoneStrings.Get("HomeImportRuleHistory", "This file and the local runner do not have a verified common rule history. Keep both. Review the supported rule update comparison before choosing which branch to keep.");
            if (HasBlocker("continuation-final-fence-rejected"))
                return PhoneStrings.Get("HomeImportFinalCheck", "The import stopped at its final safety check. Keep the file and this device's saved data. Return to Home, check the current local mode or account and refresh the runner list before reviewing the file again.");
            return PhoneStrings.Get("HomeImportUnconfirmed", "The import could not be confirmed. Keep the file and this device's saved data. Return to Home and refresh the runner list before reviewing the file again.");
        }
        if (HasBlocker("current-rule-environment-canonical-consumption-unavailable"))
            return PhoneStrings.Get("HomeImportRulesUnverified", "The app can read this runner but cannot verify which rules apply to this character. Keep the file. Open the original character on the device that exported it, check the enabled rule packages there, then export the portable runner again.");
        if (HasBlocker("private-closure-invalid-or-unavailable"))
            return PhoneStrings.Get("HomeImportIncompletePackages", "The file's character or frozen rule packages are incomplete, incompatible, or unavailable. On the source device, restore the exact missing packages and settings, then export a complete portable runner again. Keep the original file; defaults are never substituted.");
        // An unclassified refusal is not evidence of missing source packages.
        return PhoneStrings.Get("HomeImportUnconfirmed", "The import could not be confirmed. Keep the file and this device's saved data. Return to Home and refresh the runner list before reviewing the file again.");
    }
}

// A one-use UI recovery prompt, never a prepared review or a restore receipt.
internal sealed class NativePortableRunnerAccountLink(
    RunnerSessionCoordinator issuer, OwnerContextStamp owner, WorkspaceSessionState selection,
    AndroidAccountLinkSnapshot account)
{
    internal RunnerSessionCoordinator Issuer { get; } = issuer;
    internal OwnerContextStamp Owner { get; } = owner;
    internal WorkspaceSessionState Selection { get; } = selection;
    internal AndroidAccountLinkSnapshot Account { get; } = account;
    internal bool Retired { get; set; }
}

// Uses the existing local Android diagnostic log, never the provider or report
// transport. Fixed stage names and monotonic durations only; no Activity tags,
// trace IDs, file paths, hashes, owners, character fields or exception payloads.
internal sealed class PortableImportTiming1810 : IDisposable
{
    private static readonly System.Diagnostics.ActivitySource Activities = new("Chummer.Workspaces.PortableReview");
    private readonly System.Diagnostics.Activity root = new("portable-import-scope");
    private readonly System.Diagnostics.ActivityListener listener;
    private readonly long started = System.Diagnostics.Stopwatch.GetTimestamp();
    private readonly System.Threading.Channels.Channel<Detail> pending =
        System.Threading.Channels.Channel.CreateBounded<Detail>(128);
    private sealed record Detail(string Stage, long ElapsedMs, long OffsetMs);
    private int events, disposed;
    internal Task FlushTask { get; }

    internal PortableImportTiming1810()
    {
        root.Start();
#if !ANDROID
        var output = Console.Out;
#endif
        // Drain while review is still running: a stuck await must leave its begin
        // marker visible. No logging, I/O, subscriber wait or unbounded allocation
        // runs in an Activity callback on the measured/owner-bound business path.
        FlushTask = Task.Run(async () =>
        {
            await foreach (var detail in pending.Reader.ReadAllAsync().ConfigureAwait(false))
            {
                try
                {
                    string payload = FormattableString.Invariant(
                        $"CHUMMER_PORTABLE_IMPORT_STAGE {{\"schema\":\"chummer.android.portable-import-stage-timing/v1\",\"stage\":\"{detail.Stage}\",\"elapsedMs\":{detail.ElapsedMs},\"offsetMs\":{detail.OffsetMs}}}");
#if ANDROID
                    global::Android.Util.Log.Info("ChummerBootstrap", payload);
#else
                    output.WriteLine(payload);
#endif
                }
                catch { } // Diagnostic sink failure cannot change admission.
            }
        });
        listener = new System.Diagnostics.ActivityListener
        {
            ShouldListenTo = source => source.Name is "Chummer.Workspaces.PortableReview"
                or "Chummer.Startup.Shell8910",
            Sample = (ref System.Diagnostics.ActivityCreationOptions<System.Diagnostics.ActivityContext> options) => Sample(options.Name),
            SampleUsingParentId = (ref System.Diagnostics.ActivityCreationOptions<string> options) => Sample(options.Name),
            ActivityStarted = activity => Emit(activity, false),
            ActivityStopped = activity => Emit(activity, true)
        };
        System.Diagnostics.ActivitySource.AddActivityListener(listener);
    }

    internal static System.Diagnostics.Activity? Begin(string stage) => Activities.StartActivity(stage);

    private bool InScope(System.Diagnostics.Activity? current)
    {
        for (; current is not null; current = current.Parent)
            if (ReferenceEquals(current, root)) return true;
        return false;
    }

    private System.Diagnostics.ActivitySamplingResult Sample(string stage)
        => Volatile.Read(ref disposed) == 0 && Known(stage) && InScope(System.Diagnostics.Activity.Current)
            ? System.Diagnostics.ActivitySamplingResult.PropagationData : System.Diagnostics.ActivitySamplingResult.None;

    private static bool Known(string stage) => stage is
        "portable-review" or "portable-activation-wait" or "portable-document-read" or "portable-file-decode"
        or "portable-pending-lookup" or "portable-pending-recovery"
        or "portable-runtime-review" or "portable-runtime-execute" or "portable-runtime-prepare"
        or "portable-core-review" or "portable-core-decode" or "portable-core-preview" or "portable-core-admission" or "portable-core-target"
        or "admission-evaluate" or "admission-context" or "admission-scope-open"
        or "admission-catalog-profile" or "admission-execute-profile"
        or "admission-catalog-metatypes" or "admission-execute-metatypes"
        or "admission-catalog-priorities" or "admission-execute-priorities"
        or "admission-catalog-skills" or "admission-execute-skills"
        or "admission-catalog-qualities" or "admission-execute-qualities"
        or "admission-catalog-traditions" or "admission-execute-traditions"
        or "admission-catalog-streams" or "admission-execute-streams"
        or "admission-catalog-powers" or "admission-execute-powers"
        or "admission-catalog-spells" or "admission-execute-spells"
        or "admission-catalog-complex-forms" or "admission-execute-complex-forms"
        or "admission-catalog-gear" or "admission-execute-gear"
        or "admission-catalog-lifestyles" or "admission-execute-lifestyles"
        or "admission-catalog-weapons" or "admission-execute-weapons"
        or "admission-catalog-armor" or "admission-execute-armor"
        or "admission-scope-retire" or "admission-final-fences" or "admission-issue";

    private void Emit(System.Diagnostics.Activity activity, bool stopped)
    {
        try
        {
            if (Volatile.Read(ref disposed) != 0 || !Known(activity.OperationName) || !InScope(activity.Parent)) return;
            int index = Interlocked.Increment(ref events);
            if (index > 128) return;
            long offset = (long)System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            pending.Writer.TryWrite(new(index == 128 ? "portable-timing-truncated"
                : activity.OperationName + (stopped ? "-end" : "-begin"),
                stopped && index < 128 ? (long)activity.Duration.TotalMilliseconds : 0, offset));
        }
        catch { } // Observation is never import or recovery authority.
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        try
        {
            listener.Dispose();
            root.Dispose();
        }
        catch { } // An unrelated observer must not turn disposal into a refusal.
        finally { pending.Writer.TryComplete(); }
        // Production never waits for the sink; managed diagnostics tests can.
    }
}

// Identity and revision only: no retained display/continuation/workspace graph.
internal sealed class NativePortableExportSelection
{
    private readonly WeakReference<WorkspaceSessionState> _session;
    private readonly CharacterWorkspaceId? _id;
    internal long ContentRevision { get; }
    internal long SavedRevision { get; }
    internal NativePortableExportSelection(CharacterOverviewState state)
    {
        _session = new(state.Session);
        _id = state.WorkspaceId;
        ContentRevision = state.ContentRevision;
        SavedRevision = state.SavedRevision;
    }
    internal bool Matches(CharacterOverviewState state)
        => _session.TryGetTarget(out var session) && ReferenceEquals(session, state.Session)
            && _id == state.WorkspaceId && ContentRevision == state.ContentRevision && SavedRevision == state.SavedRevision;
}
