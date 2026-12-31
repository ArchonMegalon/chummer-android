using System.Text.Json;
using Microsoft.Maui.Storage;

namespace Chummer.Android.Native;

internal static class Sr5CareerMutationDomains
{
    public const string ActiveSkillAdvance = "active-skill-advance";
    public const string AttributeAdvance = "attribute-advance";
    public const string SkillGroupAdvance = "skill-group-advance";
    public const string KnowledgeSkillAdvance = "knowledge-skill-advance";
    public const string QualityChange = "quality-change";
    public const string SkillSpecializationAdd = "skill-specialization-add";
    public const string AfterRunSettlement = "after-run-settlement";
    public const string DowntimeCalendar = "downtime-calendar";
    public const string PlaytimeDamage = "playtime-damage";
}

/// <summary>
/// Durable, cross-lane ownership for the single runner mutation that may be
/// unresolved at a time. Domain journals keep their exact typed payloads; this
/// record only binds the common ownership and applying-version boundary.
/// </summary>
internal sealed record Sr5CareerMutationOwner(
    int SchemaVersion,
    string Domain,
    string WorkspaceId,
    Guid OwnerId,
    Guid ActionId,
    long ApplyingCheckpointVersion,
    long ExpectedContentRevision,
    string IdempotencyKey)
{
    public const int CurrentSchemaVersion = 1;

    public bool IsStructurallyValid()
        => SchemaVersion == CurrentSchemaVersion
            && !string.IsNullOrWhiteSpace(Domain)
            && !string.IsNullOrWhiteSpace(WorkspaceId)
            && OwnerId != Guid.Empty
            && ActionId != Guid.Empty
            && ApplyingCheckpointVersion >= 2
            && ExpectedContentRevision > 0
            && IdempotencyKey is { Length: 64 };
}

internal sealed record Sr5CareerMutationBeginResult(
    bool Success,
    bool ExactReviewedStateWasRestored,
    string Blocker);

// Same owner/runner identity used by the domain CAS journals. Rules and revisions
// remain in their exact commands: a rule change must not open a second slot.
internal sealed record Sr5CareerCheckpointScope(Guid OwnerId, string WorkspaceId, Func<bool> IsCurrent)
{
    public string Key => KeyFor(OwnerId, WorkspaceId);
    public static string KeyFor(Guid owner, string workspace) => Convert.ToHexString(
        System.Security.Cryptography.SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { owner, workspace })))
        .ToLowerInvariant();
    public bool Matches(Guid owner, string workspace) => OwnerId == owner
        && string.Equals(WorkspaceId, workspace, StringComparison.Ordinal);
    public void RequireCurrent()
    {
        if (OwnerId == Guid.Empty || string.IsNullOrWhiteSpace(WorkspaceId) || !IsCurrent())
            throw new InvalidOperationException("The original Career checkpoint owner and runner are no longer current.");
    }
}

// Shared mutation ownership, settlement and normal advancement journals use this store. MAUI's
// Android Preferences writes use Apply(): a subsequent Get sees memory, not a
// completed disk write. Keep the same default SharedPreferences and existing keys.
internal static class Sr5DurablePreferences
{
    private static readonly object Gate = new();
    // A view must be able to check this while a disk commit holds Gate.
    // Once set, only a new process may trust the preferences again.
    private static volatile bool _uncertain;
    internal static bool RequiresRestart => _uncertain;

    public static string Get(string key, string defaultValue)
    {
        lock (Gate)
        {
            RequireCertain();
#if ANDROID
            return DefaultPreferences.GetString(key, defaultValue) ?? defaultValue;
#else
            return Preferences.Default.Get(key, defaultValue);
#endif
        }
    }

    public static void Set(string key, string value) => Change(key, value);
    public static void Remove(string key) => Change(key, null);

    private static void Change(string key, string? value)
    {
        lock (Gate)
        {
            RequireCertain();
            try
            {
#if ANDROID
                using var editor = DefaultPreferences.Edit()
                    ?? throw new InvalidOperationException("The Career preference editor is unavailable.");
                if (value is null) editor.Remove(key);
                else editor.PutString(key, value);
                if (!editor.Commit())
                    throw new InvalidOperationException("The Career preference disk commit failed.");
#else
                // Preserve ordinary managed/test host composition.
                if (value is null) Preferences.Default.Remove(key);
                else Preferences.Default.Set(key, value);
#endif
            }
            catch
            {
                // Commit can change memory even when disk completion fails. No
                // read-back, rollback, new backend instance or other lane may
                // interpret that cache as durable ownership (or its absence).
                // Reopen the process to recover from the persisted journals.
                _uncertain = true;
                throw;
            }
        }
    }

    private static void RequireCertain()
    {
        if (_uncertain)
            throw new InvalidOperationException(
                "Career journal storage is uncertain. Reopen the app to recover the saved action; do not retry it here.");
    }

#if ANDROID
#pragma warning disable CS0618 // This is the existing MAUI default store, not a new named store.
    private static global::Android.Content.ISharedPreferences DefaultPreferences =>
        global::Android.Preferences.PreferenceManager.GetDefaultSharedPreferences(
            global::Android.App.Application.Context)
        ?? throw new InvalidOperationException("The default Career preference store is unavailable.");
#pragma warning restore CS0618
#endif
}

internal sealed class PreferencesSr5CareerMutationOwnerBackend(Sr5CareerCheckpointScope? scope = null) :
    ISr5CareerCheckpointBackend
{
    private const string StorageKey = "sr5.career.mutation-owner.v1";
    private const string ScopedStorageKey = "sr5.career.mutation-owner.v2";

    public PreferencesSr5CareerMutationOwnerBackend For(Sr5CareerMutationOwner owner)
    {
        if (scope is not null)
        {
            scope.RequireCurrent();
            if (!scope.Matches(owner.OwnerId, owner.WorkspaceId))
                throw new InvalidOperationException("The shared mutation belongs to another bound runner.");
            return this;
        }
        return new(new(owner.OwnerId, owner.WorkspaceId, () => true));
    }

    private static Sr5CareerMutationOwner Parse(string payload)
    {
        var owner = JsonSerializer.Deserialize<Sr5CareerMutationOwner>(payload);
        if (owner is null || !owner.IsStructurallyValid())
            throw new InvalidOperationException("The shared mutation owner is unreadable and remains replay-blocking.");
        return owner;
    }

    private (string Legacy, Dictionary<string, string> Records, bool UsesLegacy) ReadState()
    {
        scope?.RequireCurrent();
        string legacy = Sr5DurablePreferences.Get(StorageKey, string.Empty);
        var old = string.IsNullOrEmpty(legacy) ? null : Parse(legacy);
        string payload = Sr5DurablePreferences.Get(ScopedStorageKey, string.Empty);
        var records = string.IsNullOrEmpty(payload) ? new Dictionary<string, string>()
            : JsonSerializer.Deserialize<Dictionary<string, string>>(payload)
                ?? throw new InvalidOperationException("The partitioned mutation journal is unreadable.");
        foreach (var pair in records)
        {
            var owner = Parse(pair.Value);
            if (pair.Key != Sr5CareerCheckpointScope.KeyFor(owner.OwnerId, owner.WorkspaceId))
                throw new InvalidOperationException("A shared mutation has a foreign runner key.");
        }
        if (old is not null && records.ContainsKey(Sr5CareerCheckpointScope.KeyFor(old.OwnerId, old.WorkspaceId)))
            throw new InvalidOperationException("Conflicting shared mutation journals require recovery; neither was changed.");
        return (legacy, records, old is not null && scope?.Matches(old.OwnerId, old.WorkspaceId) == true);
    }

    public string Read()
    {
        var state = ReadState();
        if (scope is not null)
            return state.UsesLegacy ? state.Legacy : state.Records.GetValueOrDefault(scope.Key, string.Empty);
        // Old callers with no bound runner retain conservative cross-lane
        // inspection. Mutating methods select the exact supplied owner below.
        var all = state.Records.Values.ToList();
        if (!string.IsNullOrEmpty(state.Legacy)) all.Add(state.Legacy);
        return all.Count switch { 0 => string.Empty, 1 => all[0],
            _ => throw new InvalidOperationException("Several runners have pending mutations; a bound runner is required.") };
    }

    public void Write(string payload)
    {
        if (scope is null) throw new InvalidOperationException("A bound mutation owner is required.");
        var owner = Parse(payload);
        if (!scope.Matches(owner.OwnerId, owner.WorkspaceId))
            throw new InvalidOperationException("The mutation payload belongs to another runner.");
        var state = ReadState();
        if (state.UsesLegacy) Sr5DurablePreferences.Set(StorageKey, payload);
        else
        {
            state.Records[scope.Key] = payload;
            Sr5DurablePreferences.Set(ScopedStorageKey, JsonSerializer.Serialize(state.Records));
        }
    }

    public void Remove()
    {
        if (scope is null) throw new InvalidOperationException("A bound mutation owner is required.");
        var state = ReadState();
        if (state.UsesLegacy) Sr5DurablePreferences.Remove(StorageKey);
        else if (state.Records.Remove(scope.Key))
        {
            if (state.Records.Count == 0) Sr5DurablePreferences.Remove(ScopedStorageKey);
            else Sr5DurablePreferences.Set(ScopedStorageKey, JsonSerializer.Serialize(state.Records));
        }
    }
}

/// <summary>
/// Combines a process-wide exclusion gate with a durable owner record. The
/// process lease may end after the API call, but the owner remains until the
/// exact domain journal has durably recorded an authoritative resolution.
/// </summary>
internal sealed class Sr5CareerMutationOwnerStore
{
    private static readonly SemaphoreSlim ProcessGate = new(1, 1);
    private static long _executionGeneration;

    // Recovery must not hold the mutation gate over a workspace read. A lease
    // that finishes during that read can leave the same durable owner behind
    // when its response was lost. Compare again inside TryComplete's callback.
    internal static long ExecutionGeneration => Interlocked.Read(ref _executionGeneration);

    internal static long? CaptureIdleExecutionGeneration()
    {
        if (!ProcessGate.Wait(0)) return null;
        try { return ExecutionGeneration; }
        finally { ProcessGate.Release(); }
    }

    private readonly ISr5CareerCheckpointBackend _backend;

    public Sr5CareerMutationOwnerStore(ISr5CareerCheckpointBackend backend)
    {
        _backend = backend ?? throw new ArgumentNullException(nameof(backend));
    }

    public static Sr5CareerMutationOwnerStore CreateDefault(Sr5CareerCheckpointScope? scope = null)
        => new(new PreferencesSr5CareerMutationOwnerBackend(scope));

    private ISr5CareerCheckpointBackend BackendFor(Sr5CareerMutationOwner? owner = null)
        => owner is not null && _backend is PreferencesSr5CareerMutationOwnerBackend preferences
            ? preferences.For(owner) : _backend;

    public static Sr5CareerMutationOwnerStore CreateIsolated()
        => new(new VolatileBackend());

    public bool TryBegin(
        Sr5CareerMutationOwner owner,
        Func<Sr5CareerMutationBeginResult> persistApplying,
        out string blocker)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(persistApplying);
        return TryBegin(owner, _ => persistApplying(), out blocker);
    }

    // Reservation provenance is observed under the same gate as the callback.
    // Existing callers keep their original begin and rollback behavior.
    public bool TryBegin(
        Sr5CareerMutationOwner owner,
        Func<bool, Sr5CareerMutationBeginResult> persistApplying,
        out string blocker)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(persistApplying);
        blocker = string.Empty;
        if (!owner.IsStructurallyValid())
        {
            blocker = "The shared Career mutation owner is incomplete or invalid.";
            return false;
        }
        if (!ProcessGate.Wait(0))
        {
            blocker = "Another Career mutation transition is running.";
            return false;
        }

        try
        {
            if (!TryReserveLocked(owner, out bool newlyReserved, out blocker))
            {
                return false;
            }

            Sr5CareerMutationBeginResult result;
            try
            {
                result = persistApplying(newlyReserved);
            }
            catch (Exception exception)
            {
                blocker = $"The domain Applying journal failed: {exception.Message}";
                return false;
            }

            if (result.Success)
            {
                blocker = string.Empty;
                return true;
            }

            blocker = string.IsNullOrWhiteSpace(result.Blocker)
                ? "The exact domain journal did not enter Applying."
                : result.Blocker;
            if (result.ExactReviewedStateWasRestored)
            {
                if (TryReleaseLocked(owner, out string releaseBlocker))
                {
                    return false;
                }
                if (!string.IsNullOrWhiteSpace(releaseBlocker))
                {
                    blocker += $" {releaseBlocker}";
                }
            }
            else if (!result.ExactReviewedStateWasRestored || !newlyReserved)
            {
                blocker += " The shared owner remains durable until the state is reconciled.";
            }
            return false;
        }
        finally
        {
            ProcessGate.Release();
        }
    }

    /// <summary>
    /// Publish a complete recoverable domain command under the shared gate before
    /// reserving its owner. Unlike TryBegin, failure can leave a published command
    /// without ownership; that domain must recover it without redispatching it.
    /// The callback must not re-enter this store. Existing callers retain TryBegin.
    /// </summary>
    public bool TryPublishAndBegin(
        Sr5CareerMutationOwner owner,
        Func<(bool Success, string Blocker)> publishApplying,
        out string blocker)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(publishApplying);
        blocker = string.Empty;
        if (!owner.IsStructurallyValid())
        { blocker = "The shared Career mutation owner is incomplete or invalid."; return false; }
        if (!ProcessGate.Wait(0))
        { blocker = "Another Career mutation transition is running."; return false; }
        try
        {
            bool present = TryReadLocked(out _, out string readBlocker, owner);
            if (present || !string.IsNullOrWhiteSpace(readBlocker))
            { blocker = "Another saved Career action needs recovery before this purchase."; return false; }
            // Even an equal existing owner is not a new dispatch opportunity. Recovery
            // must already have the full command and use TryBegin only to verify custody.
            var published = publishApplying();
            if (!published.Success) { blocker = published.Blocker; return false; }
            return TryReserveLocked(owner, out _, out blocker);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        { blocker = "The saved Career action could not be reserved. Check its result."; return false; }
        finally { ProcessGate.Release(); }
    }

    public async Task<IDisposable> AcquireExecutionLeaseAsync(
        Sr5CareerMutationOwner owner,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(owner);
        await ProcessGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!TryReadLocked(out Sr5CareerMutationOwner current, out string blocker, owner)
                || current != owner)
            {
                throw new InvalidOperationException(
                    string.IsNullOrWhiteSpace(blocker)
                        ? "The exact durable Career mutation owner no longer exists."
                        : blocker);
            }
            return new ProcessLease();
        }
        catch
        {
            ProcessGate.Release();
            throw;
        }
    }

    public bool TryComplete(
        Sr5CareerMutationOwner owner,
        Func<(bool Success, string Blocker)> persistResolution,
        out string blocker)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(persistResolution);
        blocker = string.Empty;
        if (!ProcessGate.Wait(0))
        {
            blocker = "The owning Career mutation is still running.";
            return false;
        }

        try
        {
            if (!TryReadLocked(out Sr5CareerMutationOwner current, out blocker, owner)
                || current != owner)
            {
                blocker = string.IsNullOrWhiteSpace(blocker)
                    ? "Only the exact durable Career mutation owner may record its resolution."
                    : blocker;
                return false;
            }

            (bool success, string persistBlocker) = persistResolution();
            if (!success)
            {
                blocker = persistBlocker;
                return false;
            }
            if (!TryReleaseLocked(owner, out blocker))
            {
                blocker = string.IsNullOrWhiteSpace(blocker)
                    ? "The domain outcome is durable, but its shared mutation owner could not be released."
                    : $"The domain outcome is durable, but {blocker}";
                return false;
            }
            return true;
        }
        finally
        {
            ProcessGate.Release();
        }
    }

    /// <summary>
    /// Observe a domain journal together with the shared owner under the same
    /// process gate used by transitions. The callback must only read state and
    /// must not re-enter this store. No owner is reserved, resolved or released.
    /// This is a point-in-time observation, not permission for a later mutation.
    /// </summary>
    public bool TryInspectCurrent(
        Func<Sr5CareerMutationOwner?, (bool Success, string Blocker)> inspect,
        out string blocker)
    {
        ArgumentNullException.ThrowIfNull(inspect);
        blocker = string.Empty;
        if (!ProcessGate.Wait(0))
        {
            blocker = "Another Career mutation transition is running.";
            return false;
        }
        try
        {
            bool present = TryReadLocked(out var owner, out string readBlocker);
            if (!present && !string.IsNullOrWhiteSpace(readBlocker))
            {
                blocker = readBlocker;
                return false;
            }
            (bool success, string inspectionBlocker) = inspect(present ? owner : null);
            blocker = inspectionBlocker;
            return success;
        }
        finally { ProcessGate.Release(); }
    }

    public bool TryRunWhenUnowned(
        Func<(bool Success, string Blocker)> action,
        out string blocker)
    {
        ArgumentNullException.ThrowIfNull(action);
        blocker = string.Empty;
        if (!ProcessGate.Wait(0))
        {
            blocker = "Another Career mutation transition is running.";
            return false;
        }
        try
        {
            if (TryReadLocked(out _, out string readBlocker))
            {
                blocker = "An unresolved Career mutation owns the runner.";
                return false;
            }
            if (!string.IsNullOrWhiteSpace(readBlocker))
            {
                blocker = readBlocker;
                return false;
            }
            (bool success, string actionBlocker) = action();
            blocker = actionBlocker;
            return success;
        }
        finally
        {
            ProcessGate.Release();
        }
    }

    public bool TryReconcileResolved(
        Sr5CareerMutationOwner owner,
        Func<bool> exactResolvedDomainStateStillExists,
        out string blocker)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(exactResolvedDomainStateStillExists);
        blocker = string.Empty;
        if (!ProcessGate.Wait(0))
        {
            blocker = "Another Career mutation transition is running.";
            return false;
        }
        try
        {
            if (!TryReadLocked(out Sr5CareerMutationOwner current, out string readBlocker, owner))
            {
                blocker = readBlocker;
                return string.IsNullOrWhiteSpace(readBlocker);
            }
            if (current != owner || !exactResolvedDomainStateStillExists())
            {
                blocker = "The durable mutation owner does not match an exact resolved domain journal.";
                return false;
            }
            return TryReleaseLocked(owner, out blocker);
        }
        finally
        {
            ProcessGate.Release();
        }
    }

    private bool TryReserveLocked(
        Sr5CareerMutationOwner owner,
        out bool newlyReserved,
        out string blocker)
    {
        newlyReserved = false;
        if (TryReadLocked(out Sr5CareerMutationOwner existing, out string readBlocker, owner))
        {
            if (existing == owner)
            {
                blocker = string.Empty;
                return true;
            }
            blocker = $"Career mutation '{existing.Domain}' already owns this runner transition.";
            return false;
        }
        if (!string.IsNullOrWhiteSpace(readBlocker))
        {
            blocker = readBlocker;
            return false;
        }

        try
        {
            BackendFor(owner).Write(JsonSerializer.Serialize(owner));
            if (!TryReadLocked(out Sr5CareerMutationOwner readBack, out blocker, owner)
                || readBack != owner)
            {
                blocker = string.IsNullOrWhiteSpace(blocker)
                    ? "The shared Career mutation owner write did not survive exact read-back."
                    : blocker;
                return false;
            }
            newlyReserved = true;
            blocker = string.Empty;
            return true;
        }
        catch (Exception exception)
        {
            blocker = $"The shared Career mutation owner could not be written: {exception.Message}";
            return false;
        }
    }

    private bool TryReleaseLocked(
        Sr5CareerMutationOwner expected,
        out string blocker)
    {
        if (!TryReadLocked(out Sr5CareerMutationOwner current, out blocker, expected)
            || current != expected)
        {
            blocker = string.IsNullOrWhiteSpace(blocker)
                ? "The shared Career mutation owner changed before release."
                : blocker;
            return false;
        }
        try
        {
            BackendFor(expected).Remove();
            if (!string.IsNullOrWhiteSpace(BackendFor(expected).Read()))
            {
                blocker = "The shared Career mutation owner release was not durable on read-back.";
                return false;
            }
            blocker = string.Empty;
            return true;
        }
        catch (Exception exception)
        {
            blocker = $"The shared Career mutation owner could not be released: {exception.Message}";
            return false;
        }
    }

    private bool TryReadLocked(
        out Sr5CareerMutationOwner owner,
        out string blocker,
        Sr5CareerMutationOwner? scope = null)
    {
        owner = null!;
        try
        {
            string payload = BackendFor(scope).Read();
            if (string.IsNullOrWhiteSpace(payload))
            {
                blocker = string.Empty;
                return false;
            }
            owner = JsonSerializer.Deserialize<Sr5CareerMutationOwner>(payload)!;
            if (owner is null || !owner.IsStructurallyValid())
            {
                owner = null!;
                blocker = "The shared Career mutation owner is unreadable; it remains replay-blocking.";
                return false;
            }
            blocker = string.Empty;
            return true;
        }
        catch (Exception exception)
        {
            blocker = $"The shared Career mutation owner is unreadable and replay-blocking: {exception.Message}";
            return false;
        }
    }

    private sealed class ProcessLease : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                Interlocked.Increment(ref _executionGeneration);
                ProcessGate.Release();
            }
        }
    }

    private sealed class VolatileBackend : ISr5CareerCheckpointBackend
    {
        private string _payload = string.Empty;

        public string Read() => _payload;
        public void Write(string payload) => _payload = payload;
        public void Remove() => _payload = string.Empty;
    }
}
