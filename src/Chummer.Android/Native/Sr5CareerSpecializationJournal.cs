using System.Text.Json;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Contracts.Workspaces;
using Chummer.Contracts.Characters;
using Microsoft.Maui.Storage;

namespace Chummer.Android.Native;

internal enum SpecializationJournalPhase { Applying, Resolved, Acknowledged }

// This journal is intent/custody only. A stored digest or result is not Core authority.
internal sealed record SpecializationJournalEntry(int SchemaVersion, long Version,
    Guid LocalOwnerId, CharacterCareerSpecializationCommand Command, string CommandDigest,
    SpecializationJournalPhase Phase, CharacterCareerSpecializationOutcome? Resolution = null)
{
    internal bool IsValid() => SchemaVersion == 2 && Version >= 2 && LocalOwnerId != Guid.Empty
        && CharacterCareerSpecializationTransaction.IsConfirmedCommand(Command)
        && CommandDigest == CharacterCareerSpecializationTransaction.CommandDigest(Command)
        && (Phase switch
        {
            SpecializationJournalPhase.Applying => Version == 2 && Resolution is null,
            SpecializationJournalPhase.Resolved => Version == 3 && IsTerminal(Resolution),
            SpecializationJournalPhase.Acknowledged => Version == 4 && IsTerminal(Resolution),
            _ => false
        });
    private static bool IsTerminal(CharacterCareerSpecializationOutcome? outcome)
        => outcome is CharacterCareerSpecializationOutcome.Applied or CharacterCareerSpecializationOutcome.NeverApplied
            or CharacterCareerSpecializationOutcome.Rejected;
    internal Sr5CareerMutationOwner MutationOwner => new(Sr5CareerMutationOwner.CurrentSchemaVersion,
        Sr5CareerMutationDomains.SkillSpecializationAdd, Command.Request.WorkspaceId.Value,
        LocalOwnerId, Command.Request.OperationId, 2, Command.Binding.ContentRevision, CommandDigest);
}

// One atomic document is the publication boundary. StorageVersion distinguishes it
// from the unshipped two-copy layout; old/mixed layouts are never guessed or merged.
internal sealed record SpecializationJournalDocument(int StorageVersion, SpecializationJournalEntry Entry);

internal sealed class SpecializationPreferenceBackend(string key) : ISr5CareerCheckpointBackend
{
    public string Read() => Sr5DurablePreferences.Get(key, string.Empty);
    public void Write(string payload) => Sr5DurablePreferences.Set(key, payload);
    public void Remove() => Sr5DurablePreferences.Remove(key);
}

public sealed class Sr5CareerSpecializationJournal
{
    private static readonly object Gate = new();
    private static readonly JsonSerializerOptions LegacyReadOptions = new()
    {
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow
    };
    private readonly ISr5CareerCheckpointBackend primary, witness, legacy;
    private readonly Sr5CareerMutationOwnerStore mutations;
    private string? _stateDirectory;
    internal Sr5CareerSpecializationJournal(ISr5CareerCheckpointBackend primary,
        ISr5CareerCheckpointBackend witness, ISr5CareerCheckpointBackend legacy, Sr5CareerMutationOwnerStore mutations)
    { this.primary = primary; this.witness = witness; this.legacy = legacy; this.mutations = mutations; }
    public static Sr5CareerSpecializationJournal CreateForStateDirectory(string stateDirectory) => new(
        new SpecializationFileBackend(stateDirectory, "sr5-specialization-command.v2.json"),
        new SpecializationFileBackend(stateDirectory, "sr5-specialization-command.v2.witness.json"),
        new PreferencesSr5CareerSpecializationCheckpointBackend(), Sr5CareerMutationOwnerStore.CreateDefault())
        { _stateDirectory = stateDirectory };

    internal Sr5CareerSpecializationJournal ForRunner(OwnerContextStamp owner, CharacterWorkspaceId workspace)
    {
        if (_stateDirectory is null) return this; // Existing injected fault backends are already scoped.
        if (!owner.IsValid || string.IsNullOrWhiteSpace(workspace.Value)) throw new InvalidOperationException();
        string key = CharacterCareerSpecializationTransaction.Hash(JsonSerializer.Serialize(new
            { Owner = owner.Owner.NormalizedValue, TrustedLocalOwner = owner.Owner.IsLocalSingleUser, Workspace = workspace.Value }));
        // Completed records remain scoped to their original account/runner. A different
        // runner cannot overwrite or inherit them; unresolved operations still hold the shared gate.
        return new(new SpecializationFileBackend(_stateDirectory, $"sr5-specialization-{key}.v2.json"),
            new SpecializationFileBackend(_stateDirectory, $"sr5-specialization-{key}.v2.witness.json"), legacy, mutations);
    }

    internal bool TryRead(out SpecializationJournalEntry? entry, out string blocker)
    {
        lock (Gate)
        {
            entry = null;
            blocker = string.Empty;
            try
            {
                // Never migrate or remove old pending evidence as a side effect of reading.
                if (!string.IsNullOrWhiteSpace(legacy.Read()))
                {
                    blocker = "An earlier specialization review or interrupted purchase needs attention. It has been kept unchanged.";
                    return false;
                }
                string a = primary.Read(), b = witness.Read();
                // The old witness is a blocker, never an alternative command to select.
                if (!string.IsNullOrEmpty(b))
                { blocker = "An earlier purchase record format needs recovery. Its records have been kept unchanged."; return false; }
                if (string.IsNullOrEmpty(a)) return true;
                var document = JsonSerializer.Deserialize<SpecializationJournalDocument>(a);
                if (document is { StorageVersion: 1, Entry: not null } && document.Entry.IsValid()
                    // Only our exact representation is accepted: duplicate/unknown fields,
                    // missing members and multiple-command documents remain blocked.
                    && JsonSerializer.Serialize(document) == a)
                { entry = document.Entry; return true; }
            }
            catch (Exception e) when (e is not OutOfMemoryException) { }
            entry = null;
            blocker = string.IsNullOrEmpty(blocker)
                ? "The saved purchase record could not be verified. It remains protected." : blocker;
            return false;
        }
    }

    internal bool TryReadLegacy(out Sr5CareerSpecializationCheckpoint? checkpoint)
    {
        lock (Gate)
        {
            checkpoint = null;
            try
            {
                var parsed = JsonSerializer.Deserialize<Sr5CareerSpecializationCheckpoint>(legacy.Read(), LegacyReadOptions);
                if (parsed is not { SchemaVersion: 1 } || !parsed.IsStructurallyValid()) return false;
                checkpoint = parsed;
                return true;
            }
            catch (Exception e) when (e is not OutOfMemoryException) { return false; }
        }
    }

    // Only an explicit UI decision, with a current native owner lease held by the caller.
    // No v1 command/receipt is synthesized, and pending shared ownership also blocks removal.
    internal bool TryAbandonLegacyReview(Sr5CareerSpecializationCheckpoint expected,
        Guid localOwner, Sr5CareerRunnerBinding binding, out string blocker)
        => mutations.TryRunWhenUnowned(() =>
        {
            lock (Gate)
            {
                if (!TryReadLegacy(out var current) || current != expected
                    || current.Phase != Sr5CareerCheckpointPhase.Reviewed
                    || current.Version != 1 // Later Reviewed may be a process-only recovery of Applying.
                    || current.Draft.OwnerId != localOwner
                    || binding.WorkspaceId != current.Draft.WorkspaceId
                    // A later save invalidates the quote, but a first review has never been submitted.
                    // This only permits discarding it. It cannot authorize applying the old quote.
                    || binding.ContentRevision < current.Draft.ExpectedContentRevision
                    || binding.SavedRevision != binding.ContentRevision || binding.IsDirty
                    || !string.IsNullOrWhiteSpace(binding.Error)
                    || !string.IsNullOrEmpty(primary.Read()) || !string.IsNullOrEmpty(witness.Read()))
                    return (false, "Only an unsubmitted review on its original saved runner can be discarded.");
                try
                {
                    legacy.Remove();
                    return (string.IsNullOrEmpty(legacy.Read()), "The earlier review could not be removed.");
                }
                catch (Exception e) when (e is not OutOfMemoryException)
                { return (false, "The earlier review could not be removed."); }
            }
        }, out blocker);

    // A successful return is the only dispatch ticket. Reading an Applying entry
    // never issues a ticket, even when Lookup says NotFound.
    internal bool TryBegin(CharacterCareerSpecializationCommand confirmed, Guid localOwner,
        out SpecializationJournalEntry? entry, out string blocker, SpecializationJournalEntry? acknowledged = null)
    {
        entry = null;
        if (!TryRead(out var before, out blocker)) return false;
        if (before is not null && (before.Phase != SpecializationJournalPhase.Acknowledged
            || acknowledged is null || !Same(before, acknowledged)
            || before.Command.Request.OperationId == confirmed.Request.OperationId))
        { blocker = "The earlier purchase must be verified before starting another."; return false; }
        var frozen = CharacterCareerSpecializationTransaction.FreezeConfirmedCommand(confirmed);
        if (frozen is null || localOwner == Guid.Empty)
        { blocker = "Review this purchase again before confirming."; return false; }
        var next = new SpecializationJournalEntry(2, 2, localOwner, frozen,
            CharacterCareerSpecializationTransaction.CommandDigest(frozen), SpecializationJournalPhase.Applying);
        // Under the shared process gate, publish the complete command BEFORE reserving
        // ownership. A crash can leave command-only custody, never owner-only custody.
        bool began = mutations.TryPublishAndBegin(next.MutationOwner, () =>
        {
            lock (Gate)
            {
                if (!TryRead(out var current, out string readBlocker)
                    || (before is null ? current is not null : current is null || !Same(current, before)))
                    return (false, string.IsNullOrEmpty(readBlocker)
                        ? "A purchase is already awaiting recovery or acknowledgement." : readBlocker);
                bool wrote = WriteExact(next, out string writeBlocker);
                return (wrote, writeBlocker);
            }
        }, out blocker);
        if (began) entry = next;
        return began;
    }

    // This only restores custody for the same durable command. It NEVER grants a
    // dispatch ticket, even when the owner was absent or Core returns NotFound.
    internal bool TryEnsureApplyingOwner(SpecializationJournalEntry expected, out string blocker)
    {
        bool missingOwner = false;
        bool ExactApplying()
        {
            lock (Gate)
                return expected.Phase == SpecializationJournalPhase.Applying
                    && TryRead(out var current, out _) && current is not null && Same(current, expected);
        }
        // Inspect before reserving. A stale callback after resolution/acknowledgement
        // must not recreate an owner that the finished command can no longer release.
        if (!mutations.TryInspectCurrent(owner =>
        {
            if (!ExactApplying() || (owner is not null && owner != expected.MutationOwner))
                return (false, "The saved purchase changed or another action needs recovery.");
            missingOwner = owner is null;
            return (true, string.Empty);
        }, out blocker)) return false;
        if (!missingOwner) return true;
        // Recheck under the shared gate BEFORE creating ownership. Another transition
        // may have completed between inspection and this call. No callback re-enters
        // the shared store, and neither success path issues a dispatch ticket.
        return mutations.TryPublishAndBegin(expected.MutationOwner, () =>
            (ExactApplying(), "The saved purchase changed. Check its original result."), out blocker);
    }

    internal async Task<IDisposable> AcquireApplyingAsync(SpecializationJournalEntry expected,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!TryEnsureApplyingOwner(expected, out string blocker)) throw new InvalidOperationException(blocker);
        var lease = await mutations.AcquireExecutionLeaseAsync(expected.MutationOwner, token).ConfigureAwait(false);
        try
        {
            lock (Gate)
                if (!TryRead(out var current, out _) || current is null
                    || current.Phase != SpecializationJournalPhase.Applying || !Same(current, expected))
                    throw new InvalidOperationException("The saved purchase changed. Use recovery to check its result.");
            return lease;
        }
        catch { lease.Dispose(); throw; }
    }

    internal bool TryResolve(SpecializationJournalEntry expected, CharacterCareerSpecializationResult authority,
        out SpecializationJournalEntry? resolved, out string blocker)
    {
        resolved = null;
        if (!Sr5CareerSpecializationDurableCoordinator.IsTerminal(expected, authority))
        { blocker = "The original purchase is not yet verified."; return false; }
        CharacterCareerSpecializationOutcome outcome = authority.Outcome == CharacterCareerSpecializationOutcome.Recorded
            ? CharacterCareerSpecializationOutcome.Applied : authority.Outcome;
        if (expected.Phase == SpecializationJournalPhase.Acknowledged)
        { blocker = "This purchase has already been acknowledged."; return false; }
        var next = expected with { Version = 3, Phase = SpecializationJournalPhase.Resolved, Resolution = outcome };
        if (expected.Phase == SpecializationJournalPhase.Resolved)
        {
            // A previous crash may have persisted resolution before releasing the shared owner.
            // Reconcile only after a fresh real Core lookup, never merely by reading this record.
            if (!TryRead(out var retained, out blocker) || retained is null || !Same(retained, next)) return false;
            bool reconciled = mutations.TryReconcileResolved(expected.MutationOwner, () =>
                TryRead(out var current, out _) && current is not null && Same(current, next), out blocker);
            if (reconciled) resolved = next;
            return reconciled;
        }
        bool ok = mutations.TryComplete(expected.MutationOwner, () =>
        {
            lock (Gate)
            {
                if (!TryRead(out var current, out string error) || current is null || !Same(current, expected))
                    return (false, string.IsNullOrEmpty(error) ? "The purchase record changed." : error);
                return (WriteExact(next, out error), error);
            }
        }, out blocker);
        if (ok) resolved = next;
        return ok;
    }

    internal bool TryAcknowledge(SpecializationJournalEntry expected, out string blocker)
        => mutations.TryRunWhenUnowned(() =>
        {
            lock (Gate)
            {
                if (expected.Phase != SpecializationJournalPhase.Resolved
                    || !TryRead(out var current, out string error) || current is null || !Same(current, expected))
                    return (false, "The saved purchase changed. Check its result again.");
                // Keep an acknowledged tombstone instead of a two-key deletion window.
                bool wrote = WriteExact(expected with { Version = 4, Phase = SpecializationJournalPhase.Acknowledged }, out error);
                return (wrote, error);
            }
        }, out blocker);

    private bool WriteExact(SpecializationJournalEntry entry, out string blocker)
    {
        try
        {
            if (!entry.IsValid() || !string.IsNullOrEmpty(witness.Read())) throw new InvalidDataException();
            string payload = JsonSerializer.Serialize(new SpecializationJournalDocument(1, entry));
            // Production backend flushes the temp file, atomically replaces this one
            // document, then syncs its directory. A failed call may have published it;
            // recovery reads the old or new whole document and asks Core again.
            primary.Write(payload);
            if (primary.Read() == payload && string.IsNullOrEmpty(witness.Read()))
            { blocker = string.Empty; return true; }
        }
        catch (Exception e) when (e is not OutOfMemoryException) { }
        // No rollback, replay, clearing, or authority inference after uncertain persistence.
        blocker = "The purchase record could not be saved safely. Check its saved result before confirming another purchase.";
        return false;
    }
    internal static bool Same(SpecializationJournalEntry a, SpecializationJournalEntry b)
        => CharacterCareerSpecializationTransaction.Same(a, b);
}

// Domain-specific v2 custody. Preferences remains the unchanged v1 migration source
// and shared mutation gate; new confirmed command bytes are flushed to local files.
internal sealed class SpecializationFileBackend(string directory, string name) : ISr5CareerCheckpointBackend
{
    private string PathName => Path.Combine(directory, name);
    public string Read()
    {
        try
        {
            using var stream = new FileStream(PathName, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length is <= 0 or > 1048576) throw new InvalidDataException();
            using var reader = new StreamReader(stream, new System.Text.UTF8Encoding(false, true));
            return reader.ReadToEnd();
        }
        catch (FileNotFoundException) { return string.Empty; }
    }
    public void Write(string payload)
    {
        if (!Directory.Exists(directory) || System.Text.Encoding.UTF8.GetByteCount(payload) > 1048576)
            throw new InvalidDataException();
        string temp = Path.Combine(directory, $".{name}.{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            {
                using var writer = new StreamWriter(stream, new System.Text.UTF8Encoding(false), leaveOpen: true);
                writer.Write(payload); writer.Flush(); stream.Flush(flushToDisk: true);
            }
            File.Move(temp, PathName, overwrite: true);
            Chummer.Android.Platform.AndroidPrivateFileDurability.SyncDirectory(directory);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
    public void Remove() => throw new InvalidOperationException("Specialization command history is retained.");
}
