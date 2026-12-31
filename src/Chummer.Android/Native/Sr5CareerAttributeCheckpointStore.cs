using System.Security.Cryptography;
using System.Text.Json;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Presentation.Overview;
using Microsoft.Maui.Storage;

namespace Chummer.Android.Native;

internal interface ISr5CareerAttributeCheckpointAuthority :
    ISr5CareerCheckpointOwnerAuthority
{
    Sr5CareerCheckpointScope? Scope => null;
    bool OwnsAccount(Sr5CareerAttributeCheckpoint checkpoint) => true;
    bool MayReconcileResolved(Sr5CareerAttributeCheckpoint checkpoint) => false;
    bool OwnsReviewed(Sr5CareerAttributeCheckpoint checkpoint);
    bool OwnsCurrentRunner(Sr5CareerAttributeCheckpoint checkpoint);
    bool OwnsResolution(
        Sr5CareerAttributeCheckpoint checkpoint,
        Sr5CareerAttributeRecoveryStatus status);
}

internal sealed class Sr5CareerAttributeLiveCheckpointAuthority(
    ISr5CareerCheckpointOwnerAuthority ownerAuthority,
    CareerAttributeAdvanceEditorState editor,
    Func<Sr5CareerRunnerBinding> currentBinding,
    RunnerSessionCoordinator? coordinator = null,
    OwnerContextStamp? account = null,
    Func<IDisposable?>? acquireOwner = null,
    Func<bool>? isAccountCurrent = null,
    bool standaloneReview = false,
    Func<long>? selectionGeneration = null) :
    ISr5CareerAttributeCheckpointAuthority
{
    private readonly ISr5CareerCheckpointOwnerAuthority _ownerAuthority =
        ownerAuthority ?? throw new ArgumentNullException(nameof(ownerAuthority));
    private readonly CareerAttributeAdvanceEditorState _editor =
        editor ?? throw new ArgumentNullException(nameof(editor));
    private readonly Func<Sr5CareerRunnerBinding> _currentBinding =
        currentBinding ?? throw new ArgumentNullException(nameof(currentBinding));

    private readonly Guid _boundOwner = ownerAuthority.CurrentOwnerId;
    private readonly string _boundWorkspace = editor.WorkspaceId.Value;
    private readonly long? _issuedSelection = selectionGeneration?.Invoke();
    private readonly OwnerContextStamp? _account = account ?? coordinator?.State.DisplayOwnerContext;
    private readonly Func<bool>? _accountIsCurrent = CaptureAccount(coordinator) ?? isAccountCurrent;

    // Stable across restarts, while the captured stamp below rejects retained
    // authorities after A -> B -> A. Never stamp a record while reading it.
    private string? ReviewOwner(Sr5CareerAttributeCheckpoint checkpoint)
        => _account is { IsValid: true } stamp
            ? Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
                { stamp.Owner.NormalizedValue, stamp.Owner.IsLocalSingleUser, checkpoint.IdempotencyKey })))
            : null;

    internal Sr5CareerAttributeCheckpoint BindStandaloneReview(Sr5CareerAttributeCheckpoint checkpoint)
        => checkpoint.StandaloneReviewOwner is null
            ? checkpoint with { StandaloneReviewOwner = ReviewOwner(checkpoint) } : checkpoint;

    public bool OwnsAccount(Sr5CareerAttributeCheckpoint checkpoint)
        => IsBoundCurrent() && (checkpoint.StandaloneReviewOwner is { } original
            ? original == ReviewOwner(checkpoint)
            // Training has a separate account-bound plan and guarded authority.
            // Standalone Career must never adopt an unbound legacy review.
            : !standaloneReview);

    internal bool CanDiscardSuperseded(Sr5CareerAttributeCheckpoint checkpoint)
    {
        if (!standaloneReview
            || checkpoint is not { Phase: Sr5CareerCheckpointPhase.Reviewed, Version: 1, StandaloneReviewOwner: not null }
            || acquireOwner is null || _accountIsCurrent?.Invoke() != true
            || coordinator is not null && !coordinator.IsCareerNavigationOwnerCurrent(_account)
            || !checkpoint.IsStructurallyValid() || !OwnsAccount(checkpoint)
            || CurrentOwnerId != checkpoint.Draft.OwnerId) return false;
        Sr5CareerRunnerBinding binding = _currentBinding();
        return Sr5CareerWizardCatalog.IsSr5CareerRunner(binding.Created, binding.GameEdition)
            && binding.WorkspaceId == checkpoint.Draft.WorkspaceId
            && binding.WorkspaceId == _editor.WorkspaceId
            && binding.ContentRevision == _editor.ContentRevision
            && binding.ContentRevision > checkpoint.Draft.ExpectedContentRevision
            && binding.SavedRevision == binding.ContentRevision && !binding.IsDirty
            && string.IsNullOrWhiteSpace(binding.Error);
    }

    internal IDisposable? AcquireDiscardOwner() => acquireOwner?.Invoke();

    // The issuing runner/account is immutable. Switching away never retargets a
    // retained page/store; reopening constructs fresh authority for that runner.
    private static Func<bool>? CaptureAccount(RunnerSessionCoordinator? coordinator)
    {
        if (coordinator is null) return null; // Explicit managed-test composition.
        var displayOwner = coordinator.State.DisplayOwnerContext;
        var sessionOwner = coordinator.State.Session.OwnerContext;
        return () => displayOwner is not null
            && coordinator.State.DisplayOwnerContext == displayOwner
            && coordinator.State.Session.OwnerContext == sessionOwner
            && coordinator.State.ConflictState is null;
    }

    private bool IsBoundCurrent()
        => _boundOwner != Guid.Empty && _ownerAuthority.CurrentOwnerId == _boundOwner
            && (!standaloneReview || _account is { IsValid: true })
            && (!standaloneReview || coordinator is null || coordinator.IsCareerNavigationOwnerCurrent(_account))
            && (_accountIsCurrent?.Invoke() ?? !standaloneReview)
            && selectionGeneration?.Invoke() == _issuedSelection
            && _currentBinding().WorkspaceId?.Value == _boundWorkspace;

    public Guid CurrentOwnerId => IsBoundCurrent() ? _boundOwner : Guid.Empty;
    public Sr5CareerCheckpointScope Scope => new(_boundOwner, _boundWorkspace, IsBoundCurrent);

    public bool MayReconcileResolved(Sr5CareerAttributeCheckpoint checkpoint)
    {
        if (!OwnsCurrentRunner(checkpoint) || checkpoint.Version < 3) return false;
        var applying = checkpoint with { Phase = Sr5CareerCheckpointPhase.Applying, Version = checkpoint.Version - 1 };
        var resolved = Sr5CareerAttributeCoordinator.Resolve(applying, _currentBinding(), _editor);
        return checkpoint.Phase == Sr5CareerCheckpointPhase.Reviewed
            ? OwnsReviewed(checkpoint) && resolved.Status == Sr5CareerAttributeRecoveryStatus.NotAppliedVerified
            : checkpoint.Phase == Sr5CareerCheckpointPhase.Applied
                && resolved.Status == Sr5CareerAttributeRecoveryStatus.AppliedVerified;
    }

    public bool OwnsReviewed(Sr5CareerAttributeCheckpoint checkpoint)
    {
        ArgumentNullException.ThrowIfNull(checkpoint);
        Sr5CareerRunnerBinding binding = _currentBinding();
        return OwnsAccount(checkpoint) && checkpoint.Phase == Sr5CareerCheckpointPhase.Reviewed
            && checkpoint.TryResume(_editor, out Sr5CareerAttributeDraft draft, out _)
            && checkpoint.MatchesActionDraft(draft)
            && CurrentOwnerId != Guid.Empty
            && CurrentOwnerId == draft.OwnerId
            && Sr5CareerWizardCatalog.IsSr5CareerRunner(binding.Created, binding.GameEdition)
            && binding.WorkspaceId == draft.WorkspaceId
            && binding.ContentRevision == draft.ExpectedContentRevision
            && binding.SavedRevision == draft.ExpectedContentRevision
            && !binding.IsDirty
            && string.IsNullOrWhiteSpace(binding.Error);
    }

    public bool OwnsCurrentRunner(Sr5CareerAttributeCheckpoint checkpoint)
    {
        ArgumentNullException.ThrowIfNull(checkpoint);
        Sr5CareerRunnerBinding binding = _currentBinding();
        if (!checkpoint.IsStructurallyValid()
            || !OwnsAccount(checkpoint)
            || CurrentOwnerId == Guid.Empty
            || checkpoint.Draft.OwnerId != CurrentOwnerId
            || !Sr5CareerWizardCatalog.IsSr5CareerRunner(binding.Created, binding.GameEdition)
            || binding.WorkspaceId != checkpoint.Draft.WorkspaceId
            || binding.IsDirty
            || !string.IsNullOrWhiteSpace(binding.Error))
        {
            return false;
        }

        long expected = checkpoint.Draft.ExpectedContentRevision;
        return checkpoint.Phase switch
        {
            Sr5CareerCheckpointPhase.Reviewed =>
                binding.ContentRevision == expected
                && binding.SavedRevision == expected,
            Sr5CareerCheckpointPhase.Applying =>
                binding.ContentRevision == expected
                    && binding.SavedRevision == expected
                || OwnsAppliedRevision(checkpoint, binding),
            Sr5CareerCheckpointPhase.Applied =>
                OwnsAppliedRevision(checkpoint, binding),
            _ => false
        };
    }

    public bool OwnsResolution(
        Sr5CareerAttributeCheckpoint checkpoint,
        Sr5CareerAttributeRecoveryStatus status)
    {
        ArgumentNullException.ThrowIfNull(checkpoint);
        Sr5CareerRunnerBinding binding = _currentBinding();
        if (checkpoint.Phase != Sr5CareerCheckpointPhase.Applying
            || !checkpoint.IsStructurallyValid()
            || !OwnsAccount(checkpoint)
            || CurrentOwnerId == Guid.Empty
            || checkpoint.Draft.OwnerId != CurrentOwnerId
            || !Sr5CareerWizardCatalog.IsSr5CareerRunner(binding.Created, binding.GameEdition)
            || binding.WorkspaceId != checkpoint.Draft.WorkspaceId
            || binding.IsDirty
            || !string.IsNullOrWhiteSpace(binding.Error))
        {
            return false;
        }

        long expected = checkpoint.Draft.ExpectedContentRevision;
        return status switch
        {
            Sr5CareerAttributeRecoveryStatus.AppliedVerified =>
                OwnsAppliedRevision(checkpoint, binding),
            Sr5CareerAttributeRecoveryStatus.NotAppliedVerified =>
                binding.ContentRevision == expected
                && binding.SavedRevision == expected,
            _ => false
        };
    }

    private bool OwnsAppliedRevision(
        Sr5CareerAttributeCheckpoint checkpoint,
        Sr5CareerRunnerBinding binding)
    {
        long expected = checkpoint.Draft.ExpectedContentRevision;
        return expected < long.MaxValue
            && binding.ContentRevision >= expected + 1
            && binding.SavedRevision == binding.ContentRevision
            // The issuing review can finish R+1. Later recovery/acknowledgement
            // must bind a fresh projection that proves the original operation.
            && (binding.ContentRevision == expected + 1
                || Sr5CareerAttributeCoordinator.Resolve(checkpoint, binding, _editor).Status
                    == Sr5CareerAttributeRecoveryStatus.AppliedVerified);
    }
}

internal sealed class PreferencesSr5CareerAttributeCheckpointBackend(Sr5CareerCheckpointScope scope) :
    ISr5CareerCheckpointBackend
{
    private const string StorageKey = "sr5.career.attribute.draft.v1";

    private static Sr5CareerAttributeCheckpoint Parse(string payload)
    {
        var checkpoint = JsonSerializer.Deserialize<Sr5CareerAttributeCheckpoint>(payload);
        if (checkpoint is null || !checkpoint.IsStructurallyValid())
            throw new InvalidOperationException("The attribute checkpoint is unreadable and remains replay-blocking.");
        return checkpoint;
    }

    private void RequireScope(string payload)
    {
        var checkpoint = Parse(payload);
        if (!scope.Matches(checkpoint.Draft.OwnerId, checkpoint.Draft.WorkspaceId.Value))
            throw new InvalidOperationException("The attribute checkpoint belongs to another owner or runner.");
    }

    private string Key()
    {
        scope.RequireCurrent();
        string scopedKey = StorageKey + ".workspace." + scope.Key;
        string legacy = Sr5DurablePreferences.Get(StorageKey, string.Empty);
        string scoped = Sr5DurablePreferences.Get(scopedKey, string.Empty);
        // Established Creation checkpoint policy: no migration on a read or
        // navigation. Only the original runner continues the legacy slot.
        if (!string.IsNullOrEmpty(legacy))
        {
            var old = Parse(legacy); // Unknown ownership is a lock, never absence.
            if (scope.Matches(old.Draft.OwnerId, old.Draft.WorkspaceId.Value))
            {
                if (!string.IsNullOrEmpty(scoped))
                    throw new InvalidOperationException("Conflicting attribute checkpoints require recovery; neither was changed.");
                return StorageKey;
            }
        }
        if (!string.IsNullOrEmpty(scoped)) RequireScope(scoped);
        return scopedKey;
    }

    public string Read() => Sr5DurablePreferences.Get(Key(), string.Empty);
    public void Write(string payload)
    {
        RequireScope(payload);
        Sr5DurablePreferences.Set(Key(), payload);
    }
    public void Remove() => Sr5DurablePreferences.Remove(Key());
}

public sealed record Sr5CareerAttributeCheckpointCas(
    string WorkspaceId,
    Guid OwnerId,
    Guid ActionId,
    long Version,
    Sr5CareerCheckpointPhase Phase,
    string IdempotencyKey)
{
    public static Sr5CareerAttributeCheckpointCas From(
        Sr5CareerAttributeCheckpoint checkpoint)
        => new(
            checkpoint.Draft.WorkspaceId.Value,
            checkpoint.Draft.OwnerId,
            checkpoint.Draft.Plan.ExpenseId,
            checkpoint.Version,
            checkpoint.Phase,
            checkpoint.IdempotencyKey);

    public bool Matches(Sr5CareerAttributeCheckpoint checkpoint)
        => string.Equals(WorkspaceId, checkpoint.Draft.WorkspaceId.Value, StringComparison.Ordinal)
            && OwnerId == checkpoint.Draft.OwnerId
            && ActionId == checkpoint.Draft.Plan.ExpenseId
            && Version == checkpoint.Version
            && Phase == checkpoint.Phase
            && string.Equals(IdempotencyKey, checkpoint.IdempotencyKey, StringComparison.Ordinal);
}

/// <summary>
/// Durable single-action CAS journal. A malformed or prior-schema payload is a
/// replay-blocking lock and is never silently removed.
/// </summary>
public sealed class Sr5CareerAttributeCheckpointStore
{
    private static readonly object Gate = new();
    private readonly ISr5CareerCheckpointBackend _backend;
    private readonly ISr5CareerAttributeCheckpointAuthority? _authority;
    private readonly Sr5CareerMutationOwnerStore _mutationOwners;

    internal Sr5CareerAttributeCheckpointStore(ISr5CareerCheckpointBackend backend)
        : this(
            backend,
            authority: null,
            Sr5CareerMutationOwnerStore.CreateIsolated())
    {
    }

    internal Sr5CareerAttributeCheckpointStore(
        ISr5CareerCheckpointBackend backend,
        ISr5CareerAttributeCheckpointAuthority? authority)
        : this(
            backend,
            authority,
            Sr5CareerMutationOwnerStore.CreateIsolated())
    {
    }

    internal Sr5CareerAttributeCheckpointStore(
        ISr5CareerCheckpointBackend backend,
        ISr5CareerAttributeCheckpointAuthority? authority,
        Sr5CareerMutationOwnerStore mutationOwners)
    {
        _backend = backend ?? throw new ArgumentNullException(nameof(backend));
        _authority = authority;
        _mutationOwners = mutationOwners ?? throw new ArgumentNullException(nameof(mutationOwners));
    }

    internal static Sr5CareerAttributeCheckpointStore CreateDefault(
        ISr5CareerAttributeCheckpointAuthority authority)
        => new(
            new PreferencesSr5CareerAttributeCheckpointBackend(RequireScope(authority)),
            authority ?? throw new ArgumentNullException(nameof(authority)),
            Sr5CareerMutationOwnerStore.CreateDefault(RequireScope(authority)));

    private static Sr5CareerCheckpointScope RequireScope(ISr5CareerAttributeCheckpointAuthority authority)
        => authority?.Scope ?? throw new InvalidOperationException("A bound attribute checkpoint authority is required.");

    public bool TryRead(
        out Sr5CareerAttributeCheckpoint checkpoint,
        out string blocker)
    {
        bool found;
        lock (Gate)
        {
            found = TryReadLocked(out checkpoint, out blocker);
        }
        if (found)
        {
            TryReconcileResolvedOwner(checkpoint);
        }
        return found;
    }

    // Display-only inspection must not reconcile (and remove) a resolved
    // mutation-owner journal as the ordinary recovery read intentionally does.
    internal bool TryReadForDisplay(out Sr5CareerAttributeCheckpoint checkpoint, out string blocker)
    {
        lock (Gate) return TryReadLocked(out checkpoint, out blocker);
    }

    internal async Task<IDisposable> AcquireDurableApplyingLeaseAsync(
        Sr5CareerAttributeCheckpoint checkpoint,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(checkpoint);
        Sr5CareerMutationOwner owner = MutationOwnerFromApplying(checkpoint);
        IDisposable mutationLease =
            await _mutationOwners.AcquireExecutionLeaseAsync(owner, cancellationToken)
                .ConfigureAwait(false);
        try
        {
            lock (Gate)
            {
                if (checkpoint.Phase != Sr5CareerCheckpointPhase.Applying
                    || !checkpoint.IsStructurallyValid()
                    || !TryReadLocked(out Sr5CareerAttributeCheckpoint current, out _)
                    || !DurablyEquivalent(current, checkpoint)
                    || _authority is null
                    || !_authority.OwnsCurrentRunner(current))
                {
                    throw new InvalidOperationException(
                        "The exact durable Applying checkpoint no longer owns this runner.");
                }
            }
            return mutationLease;
        }
        catch
        {
            mutationLease.Dispose();
            throw;
        }
    }

    public bool TryCreate(
        Sr5CareerAttributeCheckpoint checkpoint,
        out Sr5CareerAttributeCheckpoint stored,
        out string blocker)
    {
        ArgumentNullException.ThrowIfNull(checkpoint);
        stored = null!;
        lock (Gate)
        {
            if (!checkpoint.IsStructurallyValid()
                || checkpoint.Version != 1
                || checkpoint.Phase != Sr5CareerCheckpointPhase.Reviewed
                || _authority is null
                || !_authority.OwnsReviewed(checkpoint))
            {
                blocker = "A new attribute checkpoint must be an authenticated exact Reviewed action at version 1.";
                return false;
            }
            if (TryReadLocked(out Sr5CareerAttributeCheckpoint existing, out string readBlocker))
            {
                blocker = Sr5CareerAttributeCheckpointCas.From(existing).Matches(checkpoint)
                    ? "This exact attribute action already owns the checkpoint. Resume it."
                    : "Another owner, workspace, revision, or attribute action owns the checkpoint.";
                return false;
            }
            if (!string.IsNullOrWhiteSpace(readBlocker))
            {
                blocker = readBlocker;
                return false;
            }
            return TryWriteAndReadBackLocked(checkpoint, rollback: null, out stored, out blocker);
        }
    }

    public bool TryBeginApply(
        Sr5CareerAttributeCheckpointCas expected,
        out Sr5CareerAttributeCheckpoint stored,
        out string blocker)
    {
        ArgumentNullException.ThrowIfNull(expected);
        stored = null!;
        blocker = string.Empty;
        Sr5CareerMutationOwner owner;
        lock (Gate)
        {
            if (expected.Phase != Sr5CareerCheckpointPhase.Reviewed
                || !TryRequireCasLocked(expected, out Sr5CareerAttributeCheckpoint current, out blocker)
                || _authority is null
                || !_authority.OwnsReviewed(current))
            {
                blocker = string.IsNullOrWhiteSpace(blocker)
                    ? "Only the exact authenticated Reviewed attribute action may begin apply."
                    : blocker;
                return false;
            }
            owner = MutationOwnerForNextApplying(current);
        }

        Sr5CareerAttributeCheckpoint? durable = null;
        bool began = _mutationOwners.TryBegin(
            owner,
            () =>
            {
                lock (Gate)
                {
                    if (!TryRequireCasLocked(
                            expected,
                            out Sr5CareerAttributeCheckpoint current,
                            out string casBlocker)
                        || _authority is null
                        || !_authority.OwnsReviewed(current))
                    {
                        return new Sr5CareerMutationBeginResult(
                            false,
                            false,
                            string.IsNullOrWhiteSpace(casBlocker)
                                ? "Only the exact authenticated Reviewed attribute action may begin apply."
                                : casBlocker);
                    }
                    Sr5CareerAttributeCheckpoint next = current with
                    {
                        Version = checked(current.Version + 1),
                        Phase = Sr5CareerCheckpointPhase.Applying
                    };
                    bool wrote = TryWriteAndReadBackLocked(
                        next,
                        current,
                        out Sr5CareerAttributeCheckpoint written,
                        out string writeBlocker);
                    if (wrote)
                    {
                        durable = written;
                        return new Sr5CareerMutationBeginResult(true, false, string.Empty);
                    }
                    bool restored = TryReadLocked(out Sr5CareerAttributeCheckpoint readBack, out _)
                        && expected.Matches(readBack);
                    return new Sr5CareerMutationBeginResult(false, restored, writeBlocker);
                }
            },
            out blocker);
        if (began && durable is not null)
        {
            stored = durable;
            return true;
        }
        if (began)
        {
            blocker = "The shared owner was acquired without an exact durable Applying attribute checkpoint.";
        }
        return false;
    }

    public bool TryRecordAuthoritativeResolution(
        Sr5CareerAttributeCheckpointCas expected,
        Sr5CareerAttributeRecoveryResolution resolution,
        out Sr5CareerAttributeCheckpoint stored,
        out string blocker)
    {
        ArgumentNullException.ThrowIfNull(expected);
        ArgumentNullException.ThrowIfNull(resolution);
        stored = null!;
        blocker = string.Empty;
        Sr5CareerMutationOwner owner;
        lock (Gate)
        {
            if (expected.Phase != Sr5CareerCheckpointPhase.Applying
                || !TryRequireCasLocked(
                    expected,
                    out Sr5CareerAttributeCheckpoint current,
                    out blocker))
            {
                blocker = string.IsNullOrWhiteSpace(blocker)
                    ? "Only the exact Applying attribute checkpoint may record an outcome."
                    : blocker;
                return false;
            }
            owner = MutationOwnerFromApplying(current);
        }
        Sr5CareerAttributeCheckpoint? durable = null;
        bool completed = _mutationOwners.TryComplete(
            owner,
            () =>
            {
                lock (Gate)
                {
                    string casBlocker = string.Empty;
                    if (expected.Phase != Sr5CareerCheckpointPhase.Applying
                        || !TryRequireCasLocked(
                            expected,
                            out Sr5CareerAttributeCheckpoint current,
                            out casBlocker)
                        || _authority is null
                        || !_authority.OwnsResolution(current, resolution.Status)
                        || !ResolutionMatches(current, resolution))
                    {
                        return (false, string.IsNullOrWhiteSpace(casBlocker)
                            ? "Only a fresh signed exact outcome may advance this Applying attribute checkpoint."
                            : casBlocker);
                    }

                    Sr5CareerCheckpointPhase nextPhase = resolution.Status switch
                    {
                        Sr5CareerAttributeRecoveryStatus.AppliedVerified when resolution.Receipt is not null =>
                            Sr5CareerCheckpointPhase.Applied,
                        Sr5CareerAttributeRecoveryStatus.NotAppliedVerified when resolution.Receipt is null =>
                            Sr5CareerCheckpointPhase.Reviewed,
                        _ => throw new InvalidOperationException(
                            "Unknown or inconsistent attribute outcomes cannot change the checkpoint.")
                    };
                    Sr5CareerAttributeCheckpoint next = current with
                    {
                        Version = checked(current.Version + 1),
                        Phase = nextPhase
                    };
                    bool wrote = TryWriteAndReadBackLocked(
                        next,
                        current,
                        out Sr5CareerAttributeCheckpoint written,
                        out string writeBlocker);
                    if (wrote)
                    {
                        durable = written;
                    }
                    return (wrote, writeBlocker);
                }
            },
            out blocker);
        if (completed && durable is not null)
        {
            stored = durable;
            return true;
        }
        return false;
    }

    // Only an untouched standalone review can be discarded after later saves.
    // The account lease encloses the final synchronous CAS and durable readback.
    internal bool TryDiscardSuperseded(Sr5CareerAttributeCheckpoint expected, out string blocker)
    {
        const string changed = "The runner revision, owner, quote, or durable checkpoint changed. This preview cannot apply.";
        blocker = changed;
        if (_authority is not Sr5CareerAttributeLiveCheckpointAuthority live
            || !live.CanDiscardSuperseded(expected)) return false;
        using var owner = live.AcquireDiscardOwner();
        if (owner is null) return false;
        return _mutationOwners.TryRunWhenUnowned(() =>
        {
            lock (Gate)
            {
                try
                {
                    if (!TryRequireCasLocked(Sr5CareerAttributeCheckpointCas.From(expected), out _, out _)
                        || _backend.Read() != JsonSerializer.Serialize(expected)
                        || !live.CanDiscardSuperseded(expected)) return (false, changed);
                }
                catch (Exception error) when (error is not OutOfMemoryException)
                {
                    return (false, changed);
                }
                bool deleted = TryDeleteAndReadBackLocked(expected, out string deleteBlocker);
                return (deleted, deleteBlocker);
            }
        }, out blocker);
    }

    // A crash between reserving the shared owner and writing Applying can
    // leave the first review intact. Only an explicit Abandon may reconcile it.
    internal long? CaptureReviewReservation(Sr5CareerAttributeCheckpoint review)
    {
        if (review is not { Phase: Sr5CareerCheckpointPhase.Reviewed, Version: 1, StandaloneReviewOwner: not null }
            || _authority is not Sr5CareerAttributeLiveCheckpointAuthority live
            || !live.OwnsReviewed(review)) return null;

        long? generation = null;
        _mutationOwners.TryInspectCurrent(owner =>
        {
            if (owner == MutationOwnerForNextApplying(review))
            {
                generation = Sr5CareerMutationOwnerStore.ExecutionGeneration;
            }
            return (true, string.Empty);
        }, out _);
        return generation;
    }

    internal bool TryAbandonReservedReview(
        Sr5CareerAttributeCheckpoint review,
        long generation,
        Sr5CareerAttributeRecoveryResolution resolution,
        out string blocker)
    {
        const string changed = "The runner revision, owner, quote, or durable checkpoint changed. This preview cannot apply.";
        blocker = changed;
        if (review is not { Phase: Sr5CareerCheckpointPhase.Reviewed, Version: 1, StandaloneReviewOwner: not null }
            || _authority is not Sr5CareerAttributeLiveCheckpointAuthority live
            || resolution.Status != Sr5CareerAttributeRecoveryStatus.NotAppliedVerified
            || !ResolutionMatches(review, resolution)) return false;

        using var lease = live.AcquireDiscardOwner();
        if (lease is null) return false;
        bool verified = false;
        bool released = _mutationOwners.TryReconcileResolved(MutationOwnerForNextApplying(review), () =>
        {
            lock (Gate)
            {
                // A lease may have started and finished during the fresh read.
                verified = generation == Sr5CareerMutationOwnerStore.ExecutionGeneration
                    && TryReadLocked(out var current, out _)
                    && DurablyEquivalent(current, review)
                    && live.OwnsReviewed(current);
                return verified;
            }
        }, out blocker);
        if (!released || !verified)
        {
            if (string.IsNullOrWhiteSpace(blocker)) blocker = changed;
            return false;
        }

        // If interrupted here, the review is unowned and can be abandoned normally.
        // Another reservation or a change to the review must still block deletion.
        return TryDeleteReviewed(Sr5CareerAttributeCheckpointCas.From(review), out blocker, review);
    }

    internal bool TryDeleteReviewed(
        Sr5CareerAttributeCheckpointCas expected,
        out string blocker,
        Sr5CareerAttributeCheckpoint? original = null)
    {
        ArgumentNullException.ThrowIfNull(expected);
        return _mutationOwners.TryRunWhenUnowned(
            () =>
            {
                lock (Gate)
                {
                    string casBlocker = string.Empty;
                    if (expected.Phase != Sr5CareerCheckpointPhase.Reviewed
                        || !TryRequireCasLocked(
                            expected,
                            out Sr5CareerAttributeCheckpoint current,
                            out casBlocker)
                        || original is not null && !DurablyEquivalent(current, original)
                        || _authority is null
                        || !_authority.OwnsReviewed(current))
                    {
                        return (false, string.IsNullOrWhiteSpace(casBlocker)
                            ? "Only the exact current owner may abandon this Reviewed attribute checkpoint."
                            : casBlocker);
                    }
                    bool deleted = TryDeleteAndReadBackLocked(current, out string deleteBlocker);
                    return (deleted, deleteBlocker);
                }
            },
            out blocker);
    }

    internal bool TryDeleteApplied(
        Sr5CareerAttributeCheckpointCas expected,
        CharacterCareerAttributeAdvanceReceipt receipt,
        out string blocker,
        Func<bool>? retainTrainingReceipt = null)
    {
        ArgumentNullException.ThrowIfNull(expected);
        ArgumentNullException.ThrowIfNull(receipt);
        return _mutationOwners.TryRunWhenUnowned(
            () =>
            {
                lock (Gate)
                {
                    string casBlocker = string.Empty;
                    if (expected.Phase != Sr5CareerCheckpointPhase.Applied
                        || !TryRequireCasLocked(
                            expected,
                            out Sr5CareerAttributeCheckpoint current,
                            out casBlocker)
                        || _authority is null
                        || !_authority.OwnsCurrentRunner(current)
                        || !Sr5CareerAttributeCoordinator.ReceiptMatchesDraft(current.Draft, receipt))
                    {
                        return (false, string.IsNullOrWhiteSpace(casBlocker)
                            ? "Only the exact current owner and saved receipt may acknowledge this Applied attribute checkpoint."
                            : casBlocker);
                    }
                    // Keep the Applied checkpoint until the corresponding device-local
                    // training plan, if any, has durably accepted the same receipt.
                    if (retainTrainingReceipt is null
                        || !retainTrainingReceipt() || !_authority.OwnsCurrentRunner(current))
                        return (false, "The receipt is still saved in Career. Reopen the original runner and check its training plan.");
                    // Retention is an external callback. Recheck the journal as
                    // well as live authority before deleting the Applied payload.
                    if (!TryRequireCasLocked(expected, out var retained, out casBlocker)
                        || !DurablyEquivalent(current, retained))
                        return (false, string.IsNullOrWhiteSpace(casBlocker)
                            ? "The attribute checkpoint changed while retaining its training receipt."
                            : casBlocker);
                    bool deleted = TryDeleteAndReadBackLocked(current, out string deleteBlocker);
                    return (deleted, deleteBlocker);
                }
            },
            out blocker);
    }

    private bool TryRequireCasLocked(
        Sr5CareerAttributeCheckpointCas expected,
        out Sr5CareerAttributeCheckpoint current,
        out string blocker)
    {
        if (!TryReadLocked(out current, out blocker))
        {
            blocker = string.IsNullOrWhiteSpace(blocker)
                ? "The expected attribute checkpoint no longer exists."
                : blocker;
            return false;
        }
        if (!expected.Matches(current))
        {
            blocker = "Attribute checkpoint CAS failed: owner, workspace, action, version, or phase changed.";
            return false;
        }
        return true;
    }

    private static bool DurablyEquivalent(
        Sr5CareerAttributeCheckpoint left,
        Sr5CareerAttributeCheckpoint right)
    {
        // Record equality is not deep for the quote's IReadOnlyList of
        // prerequisites. The durable authority is the exact JSON payload, so
        // compare deterministic serializations after validating both graphs.
        try
        {
            return left.IsStructurallyValid()
                && right.IsStructurallyValid()
                && string.Equals(
                    JsonSerializer.Serialize(left),
                    JsonSerializer.Serialize(right),
                    StringComparison.Ordinal);
        }
        catch (Exception exception) when (exception is JsonException
            or NotSupportedException)
        {
            return false;
        }
    }

    private bool TryReadLocked(
        out Sr5CareerAttributeCheckpoint checkpoint,
        out string blocker)
    {
        checkpoint = null!;
        string payload;
        try
        {
            payload = _backend.Read();
        }
        catch (Exception exception)
        {
            blocker = $"The attribute checkpoint could not be read: {exception.Message}";
            return false;
        }
        if (string.IsNullOrWhiteSpace(payload))
        {
            blocker = string.Empty;
            return false;
        }
        try
        {
            Sr5CareerAttributeCheckpoint? parsed =
                JsonSerializer.Deserialize<Sr5CareerAttributeCheckpoint>(payload);
            if (parsed is null || !parsed.IsStructurallyValid())
            {
                blocker = "The durable attribute checkpoint is unreadable and remains a replay-blocking lock.";
                return false;
            }
            checkpoint = parsed;
            blocker = string.Empty;
            return true;
        }
        catch (JsonException)
        {
            blocker = "The durable attribute checkpoint is unreadable and remains a replay-blocking lock.";
            return false;
        }
    }

    private bool TryWriteAndReadBackLocked(
        Sr5CareerAttributeCheckpoint value,
        Sr5CareerAttributeCheckpoint? rollback,
        out Sr5CareerAttributeCheckpoint stored,
        out string blocker)
    {
        stored = null!;
        string payload = JsonSerializer.Serialize(value);
        string rollbackPayload = rollback is null ? string.Empty : JsonSerializer.Serialize(rollback);
        try
        {
            _backend.Write(payload);
            string readBack = _backend.Read();
            Sr5CareerAttributeCheckpoint? parsed =
                JsonSerializer.Deserialize<Sr5CareerAttributeCheckpoint>(readBack);
            if (!string.Equals(readBack, payload, StringComparison.Ordinal)
                || parsed is null
                || !parsed.IsStructurallyValid()
                || !Sr5CareerAttributeCheckpointCas.From(value).Matches(parsed))
            {
                RestoreLocked(rollbackPayload);
                blocker = "The attribute checkpoint write was not durable on exact read-back.";
                return false;
            }
            stored = parsed;
            blocker = string.Empty;
            return true;
        }
        catch (Exception exception)
        {
            RestoreLocked(rollbackPayload);
            blocker = $"The attribute checkpoint could not be written: {exception.Message}";
            return false;
        }
    }

    private void RestoreLocked(string rollbackPayload)
    {
        try
        {
            if (string.IsNullOrEmpty(rollbackPayload))
            {
                _backend.Remove();
            }
            else
            {
                _backend.Write(rollbackPayload);
            }
        }
        catch
        {
            // The caller receives a fail-closed result; a surviving payload remains a lock.
        }
    }

    private bool TryDeleteAndReadBackLocked(
        Sr5CareerAttributeCheckpoint rollback,
        out string blocker)
    {
        string rollbackPayload = JsonSerializer.Serialize(rollback);
        try
        {
            _backend.Remove();
            string readBack = _backend.Read();
            if (!string.IsNullOrWhiteSpace(readBack))
            {
                if (!string.Equals(readBack, rollbackPayload, StringComparison.Ordinal))
                {
                    RestoreExactLocked(rollbackPayload);
                }
                blocker = "The attribute checkpoint delete was not durable on read-back.";
                return false;
            }
            blocker = string.Empty;
            return true;
        }
        catch (Exception exception)
        {
            bool restored = RestoreExactLocked(rollbackPayload);
            blocker = restored
                ? $"The attribute checkpoint could not be deleted and was restored: {exception.Message}"
                : $"The attribute checkpoint delete outcome is unknown and remains replay-blocked: {exception.Message}";
            return false;
        }
    }

    private bool RestoreExactLocked(string payload)
    {
        try
        {
            _backend.Write(payload);
            return string.Equals(_backend.Read(), payload, StringComparison.Ordinal);
        }
        catch
        {
            return false;
        }
    }

    private static bool ResolutionMatches(
        Sr5CareerAttributeCheckpoint checkpoint,
        Sr5CareerAttributeRecoveryResolution resolution)
        => resolution.Status != Sr5CareerAttributeRecoveryStatus.OutcomeUnknown
            && string.Equals(
                resolution.WorkspaceId,
                checkpoint.Draft.WorkspaceId.Value,
                StringComparison.Ordinal)
            && resolution.OwnerId == checkpoint.Draft.OwnerId
            && resolution.ActionId == checkpoint.Draft.Plan.ExpenseId
            && resolution.CheckpointVersion == checkpoint.Version
            && Sr5CareerAttributeRecoveryProof.Verifies(checkpoint, resolution)
            && (resolution.Status == Sr5CareerAttributeRecoveryStatus.AppliedVerified
                ? resolution.Receipt is not null
                    && Sr5CareerAttributeCoordinator.ReceiptMatchesDraft(
                        checkpoint.Draft,
                        resolution.Receipt)
                : resolution.Receipt is null);

    private static Sr5CareerMutationOwner MutationOwnerForNextApplying(
        Sr5CareerAttributeCheckpoint checkpoint)
        => new(
            Sr5CareerMutationOwner.CurrentSchemaVersion,
            Sr5CareerMutationDomains.AttributeAdvance,
            checkpoint.Draft.WorkspaceId.Value,
            checkpoint.Draft.OwnerId,
            checkpoint.Draft.Plan.ExpenseId,
            checked(checkpoint.Version + 1),
            checkpoint.Draft.ExpectedContentRevision,
            checkpoint.IdempotencyKey);

    private static Sr5CareerMutationOwner MutationOwnerFromApplying(
        Sr5CareerAttributeCheckpoint checkpoint)
    {
        ArgumentNullException.ThrowIfNull(checkpoint);
        if (checkpoint.Phase != Sr5CareerCheckpointPhase.Applying)
        {
            throw new InvalidOperationException(
                "Only an Applying attribute checkpoint has a shared mutation owner.");
        }
        return new Sr5CareerMutationOwner(
            Sr5CareerMutationOwner.CurrentSchemaVersion,
            Sr5CareerMutationDomains.AttributeAdvance,
            checkpoint.Draft.WorkspaceId.Value,
            checkpoint.Draft.OwnerId,
            checkpoint.Draft.Plan.ExpenseId,
            checkpoint.Version,
            checkpoint.Draft.ExpectedContentRevision,
            checkpoint.IdempotencyKey);
    }

    private void TryReconcileResolvedOwner(Sr5CareerAttributeCheckpoint checkpoint)
    {
        if (_authority is null || !_authority.MayReconcileResolved(checkpoint)
            || checkpoint.Version < 3
            || checkpoint.Phase is not (Sr5CareerCheckpointPhase.Reviewed
                or Sr5CareerCheckpointPhase.Applied))
        {
            return;
        }
        Sr5CareerMutationOwner owner = new(
            Sr5CareerMutationOwner.CurrentSchemaVersion,
            Sr5CareerMutationDomains.AttributeAdvance,
            checkpoint.Draft.WorkspaceId.Value,
            checkpoint.Draft.OwnerId,
            checkpoint.Draft.Plan.ExpenseId,
            checkpoint.Version - 1,
            checkpoint.Draft.ExpectedContentRevision,
            checkpoint.IdempotencyKey);
        _ = _mutationOwners.TryReconcileResolved(
            owner,
            () =>
            {
                lock (Gate)
                {
                    return TryReadLocked(out Sr5CareerAttributeCheckpoint current, out _)
                        && DurablyEquivalent(current, checkpoint)
                        && _authority.MayReconcileResolved(current);
                }
            },
            out _);
    }

}
