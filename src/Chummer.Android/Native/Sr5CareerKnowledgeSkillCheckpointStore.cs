using System.Security.Cryptography;
using System.Text.Json;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Presentation.Overview;
using Microsoft.Maui.Storage;

namespace Chummer.Android.Native;

internal interface ISr5CareerKnowledgeSkillCheckpointAuthority :
    ISr5CareerCheckpointOwnerAuthority
{
    Sr5CareerCheckpointScope? Scope => null;
    bool MayReconcileResolved(Sr5CareerKnowledgeSkillCheckpoint checkpoint) => false;
    bool OwnsReviewed(Sr5CareerKnowledgeSkillCheckpoint checkpoint);
    bool OwnsCurrentRunner(Sr5CareerKnowledgeSkillCheckpoint checkpoint);
    bool OwnsResolution(
        Sr5CareerKnowledgeSkillCheckpoint checkpoint,
        Sr5CareerKnowledgeSkillRecoveryStatus status);
}

// Training and Career must open the same owner/runner journal. Keep the
// page lifetime in the retained scope so a later account switch revokes reads.
internal sealed class Sr5TrainingKnowledgeSkillAuthority(ISr5CareerKnowledgeSkillCheckpointAuthority inner, Func<bool> current)
    : ISr5CareerKnowledgeSkillCheckpointAuthority
{
    public Guid CurrentOwnerId => current() ? inner.CurrentOwnerId : Guid.Empty;
    public Sr5CareerCheckpointScope? Scope => inner.Scope is { } scope
        ? scope with { IsCurrent = () => current() && scope.IsCurrent() } : null;
    public bool MayReconcileResolved(Sr5CareerKnowledgeSkillCheckpoint checkpoint)
        => current() && inner.MayReconcileResolved(checkpoint);

    public bool OwnsReviewed(Sr5CareerKnowledgeSkillCheckpoint checkpoint) => current() && inner.OwnsReviewed(checkpoint);
    public bool OwnsCurrentRunner(Sr5CareerKnowledgeSkillCheckpoint checkpoint) => current() && inner.OwnsCurrentRunner(checkpoint);
    public bool OwnsResolution(Sr5CareerKnowledgeSkillCheckpoint checkpoint, Sr5CareerKnowledgeSkillRecoveryStatus status)
        => current() && inner.OwnsResolution(checkpoint, status);
}

internal sealed class Sr5CareerKnowledgeSkillLiveCheckpointAuthority(
    ISr5CareerCheckpointOwnerAuthority ownerAuthority,
    CareerKnowledgeSkillAdvanceEditorState editor,
    Func<Sr5CareerRunnerBinding> currentBinding,
    RunnerSessionCoordinator? coordinator = null,
    OwnerContextStamp? account = null,
    Func<IDisposable?>? acquireOwner = null,
    Func<bool>? isAccountCurrent = null,
    Func<long>? selectionGeneration = null) :
    ISr5CareerKnowledgeSkillCheckpointAuthority
{
    private readonly ISr5CareerCheckpointOwnerAuthority _ownerAuthority =
        ownerAuthority ?? throw new ArgumentNullException(nameof(ownerAuthority));
    private readonly CareerKnowledgeSkillAdvanceEditorState _editor =
        editor ?? throw new ArgumentNullException(nameof(editor));
    private readonly Func<Sr5CareerRunnerBinding> _currentBinding =
        currentBinding ?? throw new ArgumentNullException(nameof(currentBinding));

    private readonly Guid _boundOwner = ownerAuthority.CurrentOwnerId;
    private readonly string _boundWorkspace = editor.WorkspaceId.Value;
    private readonly long? _issuedSelection = selectionGeneration?.Invoke();
    private readonly OwnerContextStamp? _account = account ?? coordinator?.State.DisplayOwnerContext;
    private readonly Func<bool>? _accountIsCurrent = CaptureAccount(coordinator) ?? isAccountCurrent;

    // Persist the original stable account bound to this review, never a session
    // epoch or today's account inferred from an existing unbound checkpoint.
    private string? ReviewOwner(Sr5CareerKnowledgeSkillCheckpoint checkpoint)
        => _account is { IsValid: true } stamp
            ? Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
                { stamp.Owner.NormalizedValue, stamp.Owner.IsLocalSingleUser, checkpoint.IdempotencyKey })))
            : null;

    internal Sr5CareerKnowledgeSkillCheckpoint BindStandaloneReview(Sr5CareerKnowledgeSkillCheckpoint checkpoint)
        => checkpoint with { StandaloneReviewOwner = ReviewOwner(checkpoint) };

    private bool MatchesAccount(Sr5CareerKnowledgeSkillCheckpoint checkpoint)
        => checkpoint.StandaloneReviewOwner is null || checkpoint.StandaloneReviewOwner == ReviewOwner(checkpoint);

    internal bool CanDiscardSuperseded(Sr5CareerKnowledgeSkillCheckpoint checkpoint)
    {
        if (checkpoint is not { Phase: Sr5CareerCheckpointPhase.Reviewed, Version: 1, StandaloneReviewOwner: not null }
            || acquireOwner is null || _accountIsCurrent?.Invoke() != true
            || coordinator is not null && !coordinator.IsCareerNavigationOwnerCurrent(_account)
            || !checkpoint.IsStructurallyValid() || !MatchesAccount(checkpoint)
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
            && (_accountIsCurrent?.Invoke() ?? true)
            && selectionGeneration?.Invoke() == _issuedSelection
            && _currentBinding().WorkspaceId?.Value == _boundWorkspace;

    public Guid CurrentOwnerId => IsBoundCurrent() ? _boundOwner : Guid.Empty;
    public Sr5CareerCheckpointScope Scope => new(_boundOwner, _boundWorkspace, IsBoundCurrent);

    public bool MayReconcileResolved(Sr5CareerKnowledgeSkillCheckpoint checkpoint)
    {
        if (!OwnsCurrentRunner(checkpoint) || checkpoint.Version < 3) return false;
        var applying = checkpoint with { Phase = Sr5CareerCheckpointPhase.Applying, Version = checkpoint.Version - 1 };
        var resolved = Sr5CareerKnowledgeSkillCoordinator.Resolve(applying, _currentBinding(), _editor);
        return checkpoint.Phase == Sr5CareerCheckpointPhase.Reviewed
            ? OwnsReviewed(checkpoint) && resolved.Status == Sr5CareerKnowledgeSkillRecoveryStatus.NotAppliedVerified
            : checkpoint.Phase == Sr5CareerCheckpointPhase.Applied
                && resolved.Status == Sr5CareerKnowledgeSkillRecoveryStatus.AppliedVerified;
    }

    public bool OwnsReviewed(Sr5CareerKnowledgeSkillCheckpoint checkpoint)
    {
        ArgumentNullException.ThrowIfNull(checkpoint);
        Sr5CareerRunnerBinding binding = _currentBinding();
        return MatchesAccount(checkpoint) && checkpoint.Phase == Sr5CareerCheckpointPhase.Reviewed
            && checkpoint.TryResume(_editor, out Sr5CareerKnowledgeSkillDraft draft, out _)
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

    public bool OwnsCurrentRunner(Sr5CareerKnowledgeSkillCheckpoint checkpoint)
    {
        ArgumentNullException.ThrowIfNull(checkpoint);
        Sr5CareerRunnerBinding binding = _currentBinding();
        if (!checkpoint.IsStructurallyValid()
            || !MatchesAccount(checkpoint)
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
        Sr5CareerKnowledgeSkillCheckpoint checkpoint,
        Sr5CareerKnowledgeSkillRecoveryStatus status)
    {
        ArgumentNullException.ThrowIfNull(checkpoint);
        Sr5CareerRunnerBinding binding = _currentBinding();
        if (checkpoint.Phase != Sr5CareerCheckpointPhase.Applying
            || !checkpoint.IsStructurallyValid()
            || !MatchesAccount(checkpoint)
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
            Sr5CareerKnowledgeSkillRecoveryStatus.AppliedVerified =>
                OwnsAppliedRevision(checkpoint, binding),
            Sr5CareerKnowledgeSkillRecoveryStatus.NotAppliedVerified =>
                binding.ContentRevision == expected
                && binding.SavedRevision == expected,
            _ => false
        };
    }

    private bool OwnsAppliedRevision(
        Sr5CareerKnowledgeSkillCheckpoint checkpoint,
        Sr5CareerRunnerBinding binding)
    {
        long expected = checkpoint.Draft.ExpectedContentRevision;
        return expected < long.MaxValue
            && binding.ContentRevision >= expected + 1
            && binding.SavedRevision == binding.ContentRevision
            // The issuing review can finish its immediate save. After another
            // edit, reopening must bind a current projection containing exactly
            // one original receipt before resolving or acknowledging the journal.
            && (binding.ContentRevision == expected + 1
                || Sr5CareerKnowledgeSkillCoordinator.Resolve(checkpoint, binding, _editor).Status
                    == Sr5CareerKnowledgeSkillRecoveryStatus.AppliedVerified);
    }
}

internal sealed class PreferencesSr5CareerKnowledgeSkillCheckpointBackend(Sr5CareerCheckpointScope scope) :
    ISr5CareerCheckpointBackend
{
    private const string StorageKey = "sr5.career.knowledge-language.draft.v1";

    private static Sr5CareerKnowledgeSkillCheckpoint Parse(string payload)
    {
        var checkpoint = JsonSerializer.Deserialize<Sr5CareerKnowledgeSkillCheckpoint>(payload);
        if (checkpoint is null || !checkpoint.IsStructurallyValid())
            throw new InvalidOperationException("The knowledge skill checkpoint is unreadable and remains replay-blocking.");
        return checkpoint;
    }

    private void RequireScope(string payload)
    {
        var checkpoint = Parse(payload);
        if (!scope.Matches(checkpoint.Draft.OwnerId, checkpoint.Draft.WorkspaceId.Value))
            throw new InvalidOperationException("The knowledge skill checkpoint belongs to another owner or runner.");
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
                    throw new InvalidOperationException("Conflicting knowledge skill checkpoints require recovery; neither was changed.");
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

public sealed record Sr5CareerKnowledgeSkillCheckpointCas(
    string WorkspaceId,
    Guid OwnerId,
    Guid ActionId,
    long Version,
    Sr5CareerCheckpointPhase Phase,
    string IdempotencyKey)
{
    public static Sr5CareerKnowledgeSkillCheckpointCas From(
        Sr5CareerKnowledgeSkillCheckpoint checkpoint)
        => new(
            checkpoint.Draft.WorkspaceId.Value,
            checkpoint.Draft.OwnerId,
            checkpoint.Draft.Plan.ExpenseId,
            checkpoint.Version,
            checkpoint.Phase,
            checkpoint.IdempotencyKey);

    public bool Matches(Sr5CareerKnowledgeSkillCheckpoint checkpoint)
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
public sealed class Sr5CareerKnowledgeSkillCheckpointStore
{
    private static readonly object Gate = new();
    private readonly ISr5CareerCheckpointBackend _backend;
    private readonly ISr5CareerKnowledgeSkillCheckpointAuthority? _authority;
    private readonly Sr5CareerMutationOwnerStore _mutationOwners;

    internal Sr5CareerKnowledgeSkillCheckpointStore(ISr5CareerCheckpointBackend backend)
        : this(
            backend,
            authority: null,
            Sr5CareerMutationOwnerStore.CreateIsolated())
    {
    }

    internal Sr5CareerKnowledgeSkillCheckpointStore(
        ISr5CareerCheckpointBackend backend,
        ISr5CareerKnowledgeSkillCheckpointAuthority? authority)
        : this(
            backend,
            authority,
            Sr5CareerMutationOwnerStore.CreateIsolated())
    {
    }

    internal Sr5CareerKnowledgeSkillCheckpointStore(
        ISr5CareerCheckpointBackend backend,
        ISr5CareerKnowledgeSkillCheckpointAuthority? authority,
        Sr5CareerMutationOwnerStore mutationOwners)
    {
        _backend = backend ?? throw new ArgumentNullException(nameof(backend));
        _authority = authority;
        _mutationOwners = mutationOwners ?? throw new ArgumentNullException(nameof(mutationOwners));
    }

    internal static Sr5CareerKnowledgeSkillCheckpointStore CreateDefault(
        ISr5CareerKnowledgeSkillCheckpointAuthority authority)
        => new(
            new PreferencesSr5CareerKnowledgeSkillCheckpointBackend(RequireScope(authority)),
            authority ?? throw new ArgumentNullException(nameof(authority)),
            Sr5CareerMutationOwnerStore.CreateDefault(RequireScope(authority)));

    private static Sr5CareerCheckpointScope RequireScope(ISr5CareerKnowledgeSkillCheckpointAuthority authority)
        => authority?.Scope ?? throw new InvalidOperationException("A bound knowledge skill checkpoint authority is required.");

    public bool TryRead(
        out Sr5CareerKnowledgeSkillCheckpoint checkpoint,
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

    internal async Task<IDisposable> AcquireDurableApplyingLeaseAsync(
        Sr5CareerKnowledgeSkillCheckpoint checkpoint,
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
                    || !TryReadLocked(out Sr5CareerKnowledgeSkillCheckpoint current, out _)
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
        Sr5CareerKnowledgeSkillCheckpoint checkpoint,
        out Sr5CareerKnowledgeSkillCheckpoint stored,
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
                blocker = "A new knowledge skill checkpoint must be an authenticated exact Reviewed action at version 1.";
                return false;
            }
            if (TryReadLocked(out Sr5CareerKnowledgeSkillCheckpoint existing, out string readBlocker))
            {
                blocker = Sr5CareerKnowledgeSkillCheckpointCas.From(existing).Matches(checkpoint)
                    ? "This exact knowledge skill action already owns the checkpoint. Resume it."
                    : "Another owner, workspace, revision, or knowledge skill action owns the checkpoint.";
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
        Sr5CareerKnowledgeSkillCheckpointCas expected,
        out Sr5CareerKnowledgeSkillCheckpoint stored,
        out string blocker)
    {
        ArgumentNullException.ThrowIfNull(expected);
        stored = null!;
        blocker = string.Empty;
        Sr5CareerMutationOwner owner;
        lock (Gate)
        {
            if (expected.Phase != Sr5CareerCheckpointPhase.Reviewed
                || !TryRequireCasLocked(expected, out Sr5CareerKnowledgeSkillCheckpoint current, out blocker)
                || _authority is null
                || !_authority.OwnsReviewed(current))
            {
                blocker = string.IsNullOrWhiteSpace(blocker)
                    ? "Only the exact authenticated Reviewed knowledge skill action may begin apply."
                    : blocker;
                return false;
            }
            owner = MutationOwnerForNextApplying(current);
        }

        Sr5CareerKnowledgeSkillCheckpoint? durable = null;
        bool began = _mutationOwners.TryBegin(
            owner,
            () =>
            {
                lock (Gate)
                {
                    if (!TryRequireCasLocked(
                            expected,
                            out Sr5CareerKnowledgeSkillCheckpoint current,
                            out string casBlocker)
                        || _authority is null
                        || !_authority.OwnsReviewed(current))
                    {
                        return new Sr5CareerMutationBeginResult(
                            false,
                            false,
                            string.IsNullOrWhiteSpace(casBlocker)
                                ? "Only the exact authenticated Reviewed knowledge skill action may begin apply."
                                : casBlocker);
                    }
                    Sr5CareerKnowledgeSkillCheckpoint next = current with
                    {
                        Version = checked(current.Version + 1),
                        Phase = Sr5CareerCheckpointPhase.Applying
                    };
                    bool wrote = TryWriteAndReadBackLocked(
                        next,
                        current,
                        out Sr5CareerKnowledgeSkillCheckpoint written,
                        out string writeBlocker);
                    if (wrote)
                    {
                        durable = written;
                        return new Sr5CareerMutationBeginResult(true, false, string.Empty);
                    }
                    bool restored = TryReadLocked(out Sr5CareerKnowledgeSkillCheckpoint readBack, out _)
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
            blocker = "The shared owner was acquired without an exact durable Applying knowledge skill checkpoint.";
        }
        return false;
    }

    public bool TryRecordAuthoritativeResolution(
        Sr5CareerKnowledgeSkillCheckpointCas expected,
        Sr5CareerKnowledgeSkillRecoveryResolution resolution,
        out Sr5CareerKnowledgeSkillCheckpoint stored,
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
                    out Sr5CareerKnowledgeSkillCheckpoint current,
                    out blocker))
            {
                blocker = string.IsNullOrWhiteSpace(blocker)
                    ? "Only the exact Applying knowledge skill checkpoint may record an outcome."
                    : blocker;
                return false;
            }
            owner = MutationOwnerFromApplying(current);
        }
        Sr5CareerKnowledgeSkillCheckpoint? durable = null;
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
                            out Sr5CareerKnowledgeSkillCheckpoint current,
                            out casBlocker)
                        || _authority is null
                        || !_authority.OwnsResolution(current, resolution.Status)
                        || !ResolutionMatches(current, resolution))
                    {
                        return (false, string.IsNullOrWhiteSpace(casBlocker)
                            ? "Only a fresh signed exact outcome may advance this Applying knowledge skill checkpoint."
                            : casBlocker);
                    }

                    Sr5CareerCheckpointPhase nextPhase = resolution.Status switch
                    {
                        Sr5CareerKnowledgeSkillRecoveryStatus.AppliedVerified when resolution.Receipt is not null =>
                            Sr5CareerCheckpointPhase.Applied,
                        Sr5CareerKnowledgeSkillRecoveryStatus.NotAppliedVerified when resolution.Receipt is null =>
                            Sr5CareerCheckpointPhase.Reviewed,
                        _ => throw new InvalidOperationException(
                            "Unknown or inconsistent knowledge skill outcomes cannot change the checkpoint.")
                    };
                    Sr5CareerKnowledgeSkillCheckpoint next = current with
                    {
                        Version = checked(current.Version + 1),
                        Phase = nextPhase
                    };
                    bool wrote = TryWriteAndReadBackLocked(
                        next,
                        current,
                        out Sr5CareerKnowledgeSkillCheckpoint written,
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

    // Discard is separate from resume/apply and verified not-applied recovery.
    // Only the original untouched review may use a newer saved runner revision.
    internal bool TryDiscardSuperseded(Sr5CareerKnowledgeSkillCheckpoint expected, out string blocker)
    {
        const string changed = "This runner changed. Reopen knowledge skill advancement.";
        blocker = changed;
        if (_authority is not Sr5CareerKnowledgeSkillLiveCheckpointAuthority live
            || !live.CanDiscardSuperseded(expected)) return false;
        using var owner = live.AcquireDiscardOwner();
        if (owner is null) return false;
        return _mutationOwners.TryRunWhenUnowned(
            () =>
            {
                lock (Gate)
                {
                    // Require both CAS and the exact durable record, including
                    // its account binding; duplicate JSON fields are not proof.
                    try
                    {
                        if (!TryRequireCasLocked(Sr5CareerKnowledgeSkillCheckpointCas.From(expected), out _, out _)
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
            },
            out blocker);
    }

    internal bool TryDeleteReviewed(
        Sr5CareerKnowledgeSkillCheckpointCas expected,
        out string blocker)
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
                            out Sr5CareerKnowledgeSkillCheckpoint current,
                            out casBlocker)
                        || _authority is null
                        || !_authority.OwnsReviewed(current))
                    {
                        return (false, string.IsNullOrWhiteSpace(casBlocker)
                            ? "Only the exact current owner may abandon this Reviewed knowledge skill checkpoint."
                            : casBlocker);
                    }
                    bool deleted = TryDeleteAndReadBackLocked(current, out string deleteBlocker);
                    return (deleted, deleteBlocker);
                }
            },
            out blocker);
    }

    internal bool TryDeleteApplied(
        Sr5CareerKnowledgeSkillCheckpointCas expected,
        CharacterCareerKnowledgeSkillAdvanceReceipt receipt,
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
                            out Sr5CareerKnowledgeSkillCheckpoint current,
                            out casBlocker)
                        || _authority is null
                        || !_authority.OwnsCurrentRunner(current)
                        || !Sr5CareerKnowledgeSkillCoordinator.ReceiptMatchesDraft(current.Draft, receipt))
                    {
                        return (false, string.IsNullOrWhiteSpace(casBlocker)
                            ? "Only the exact current owner and saved receipt may acknowledge this Applied knowledge skill checkpoint."
                            : casBlocker);
                    }
                    // Keep the Applied checkpoint until the corresponding device-local
                    // training plan, if any, has durably accepted the same receipt.
                    if (retainTrainingReceipt is not null
                        && (!retainTrainingReceipt() || !_authority.OwnsCurrentRunner(current)))
                        return (false, "The receipt is still saved in Career. Reopen the original runner and check its training plan.");
                    bool deleted = TryDeleteAndReadBackLocked(current, out string deleteBlocker);
                    return (deleted, deleteBlocker);
                }
            },
            out blocker);
    }

    private bool TryRequireCasLocked(
        Sr5CareerKnowledgeSkillCheckpointCas expected,
        out Sr5CareerKnowledgeSkillCheckpoint current,
        out string blocker)
    {
        if (!TryReadLocked(out current, out blocker))
        {
            blocker = string.IsNullOrWhiteSpace(blocker)
                ? "The expected knowledge skill checkpoint no longer exists."
                : blocker;
            return false;
        }
        if (!expected.Matches(current))
        {
            blocker = "Knowledge/Language checkpoint CAS failed: owner, workspace, action, version, or phase changed.";
            return false;
        }
        return true;
    }

    private static bool DurablyEquivalent(
        Sr5CareerKnowledgeSkillCheckpoint left,
        Sr5CareerKnowledgeSkillCheckpoint right)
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
        out Sr5CareerKnowledgeSkillCheckpoint checkpoint,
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
            blocker = $"The knowledge skill checkpoint could not be read: {exception.Message}";
            return false;
        }
        if (string.IsNullOrWhiteSpace(payload))
        {
            blocker = string.Empty;
            return false;
        }
        try
        {
            Sr5CareerKnowledgeSkillCheckpoint? parsed =
                JsonSerializer.Deserialize<Sr5CareerKnowledgeSkillCheckpoint>(payload);
            if (parsed is null || !parsed.IsStructurallyValid())
            {
                blocker = "The durable knowledge skill checkpoint is unreadable and remains a replay-blocking lock.";
                return false;
            }
            checkpoint = parsed;
            blocker = string.Empty;
            return true;
        }
        catch (JsonException)
        {
            blocker = "The durable knowledge skill checkpoint is unreadable and remains a replay-blocking lock.";
            return false;
        }
    }

    private bool TryWriteAndReadBackLocked(
        Sr5CareerKnowledgeSkillCheckpoint value,
        Sr5CareerKnowledgeSkillCheckpoint? rollback,
        out Sr5CareerKnowledgeSkillCheckpoint stored,
        out string blocker)
    {
        stored = null!;
        string payload = JsonSerializer.Serialize(value);
        string rollbackPayload = rollback is null ? string.Empty : JsonSerializer.Serialize(rollback);
        try
        {
            _backend.Write(payload);
            string readBack = _backend.Read();
            Sr5CareerKnowledgeSkillCheckpoint? parsed =
                JsonSerializer.Deserialize<Sr5CareerKnowledgeSkillCheckpoint>(readBack);
            if (!string.Equals(readBack, payload, StringComparison.Ordinal)
                || parsed is null
                || !parsed.IsStructurallyValid()
                || !Sr5CareerKnowledgeSkillCheckpointCas.From(value).Matches(parsed))
            {
                RestoreLocked(rollbackPayload);
                blocker = "The knowledge skill checkpoint write was not durable on exact read-back.";
                return false;
            }
            stored = parsed;
            blocker = string.Empty;
            return true;
        }
        catch (Exception exception)
        {
            RestoreLocked(rollbackPayload);
            blocker = $"The knowledge skill checkpoint could not be written: {exception.Message}";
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
        Sr5CareerKnowledgeSkillCheckpoint rollback,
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
                blocker = "The knowledge skill checkpoint delete was not durable on read-back.";
                return false;
            }
            blocker = string.Empty;
            return true;
        }
        catch (Exception exception)
        {
            bool restored = RestoreExactLocked(rollbackPayload);
            blocker = restored
                ? $"The knowledge skill checkpoint could not be deleted and was restored: {exception.Message}"
                : $"The knowledge skill checkpoint delete outcome is unknown and remains replay-blocked: {exception.Message}";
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
        Sr5CareerKnowledgeSkillCheckpoint checkpoint,
        Sr5CareerKnowledgeSkillRecoveryResolution resolution)
        => resolution.Status != Sr5CareerKnowledgeSkillRecoveryStatus.OutcomeUnknown
            && string.Equals(
                resolution.WorkspaceId,
                checkpoint.Draft.WorkspaceId.Value,
                StringComparison.Ordinal)
            && resolution.OwnerId == checkpoint.Draft.OwnerId
            && resolution.ActionId == checkpoint.Draft.Plan.ExpenseId
            && resolution.CheckpointVersion == checkpoint.Version
            && Sr5CareerKnowledgeSkillRecoveryProof.Verifies(checkpoint, resolution)
            && (resolution.Status == Sr5CareerKnowledgeSkillRecoveryStatus.AppliedVerified
                ? resolution.Receipt is not null
                    && Sr5CareerKnowledgeSkillCoordinator.ReceiptMatchesDraft(
                        checkpoint.Draft,
                        resolution.Receipt)
                : resolution.Receipt is null);

    private static Sr5CareerMutationOwner MutationOwnerForNextApplying(
        Sr5CareerKnowledgeSkillCheckpoint checkpoint)
        => new(
            Sr5CareerMutationOwner.CurrentSchemaVersion,
            Sr5CareerMutationDomains.KnowledgeSkillAdvance,
            checkpoint.Draft.WorkspaceId.Value,
            checkpoint.Draft.OwnerId,
            checkpoint.Draft.Plan.ExpenseId,
            checked(checkpoint.Version + 1),
            checkpoint.Draft.ExpectedContentRevision,
            checkpoint.IdempotencyKey);

    private static Sr5CareerMutationOwner MutationOwnerFromApplying(
        Sr5CareerKnowledgeSkillCheckpoint checkpoint)
    {
        ArgumentNullException.ThrowIfNull(checkpoint);
        if (checkpoint.Phase != Sr5CareerCheckpointPhase.Applying)
        {
            throw new InvalidOperationException(
                "Only an Applying knowledge skill checkpoint has a shared mutation owner.");
        }
        return new Sr5CareerMutationOwner(
            Sr5CareerMutationOwner.CurrentSchemaVersion,
            Sr5CareerMutationDomains.KnowledgeSkillAdvance,
            checkpoint.Draft.WorkspaceId.Value,
            checkpoint.Draft.OwnerId,
            checkpoint.Draft.Plan.ExpenseId,
            checkpoint.Version,
            checkpoint.Draft.ExpectedContentRevision,
            checkpoint.IdempotencyKey);
    }

    private void TryReconcileResolvedOwner(Sr5CareerKnowledgeSkillCheckpoint checkpoint)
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
            Sr5CareerMutationDomains.KnowledgeSkillAdvance,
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
                    return TryReadLocked(out Sr5CareerKnowledgeSkillCheckpoint current, out _)
                        && DurablyEquivalent(current, checkpoint)
                        && _authority.MayReconcileResolved(current);
                }
            },
            out _);
    }
}
