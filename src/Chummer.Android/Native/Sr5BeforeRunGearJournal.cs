using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;

namespace Chummer.Android.Native;

internal sealed record Sr5BeforeRunGearFrame(OwnerContextStamp Owner, Sr5AfterRunRewardRunnerBinding Selection,
    CharacterCareerGearEquipmentCatalog? Catalog, Sr5BeforeRunGearCheckpoint? Retained, string? Blocker)
{
    // Display only. Never return a dispatchable command for a settled operation.
    internal CharacterGearEquipmentIdentity? LastSavedEquipment { get; init; }

    internal static CharacterGearEquipmentIdentity? MatchSavedEquipment(
        CharacterCareerGearEquipmentCatalog catalog, CharacterCareerGearEquipmentReceipt? receipt)
    {
        if (receipt is not { Outcome: CharacterCareerGearEquipmentOutcome.Applied,
                Command: { Loadout: null, Autosoft: null, WeaponSwap: null, Before: not null } command }
            || !CharacterCareerGearEquipmentTransaction.IsCoherent(receipt)) return null;
        var current = catalog.Binding;
        var prior = command.Binding;
        if (prior.OwnerId != current.OwnerId || prior.TrustedLocalOwner != current.TrustedLocalOwner
            || prior.WorkspaceId != current.WorkspaceId || prior.IncarnationId != current.IncarnationId
            || prior.SlotGeneration != current.SlotGeneration || receipt.CommittedRevision != current.ContentRevision
            || current.ContentRevision != current.SavedRevision) return null;
        var node = catalog.Nodes.FirstOrDefault(item =>
            CharacterGearEquipmentRules.IdentityEquals(item.Identity, command.Request.Identity));
        return node is not null && node.Equipped == command.Request.Equipped ? node.Identity : null;
    }
}
internal sealed record Sr5BeforeRunGearResolution(bool Resolved, bool Applied, string Message);

internal sealed record Sr5BeforeRunGearCheckpoint(Guid CustodyId, CharacterCareerGearEquipmentCommand Command,
    string CommandDigest, CharacterCareerGearEquipmentOriginalOutcome? Resolution = null)
{
    internal Sr5CareerMutationOwner MutationOwner() => new(1, "before-run-gear-equipped", Command.Request.WorkspaceId.Value,
        CustodyId, Command.Request.OperationId, 2, Command.Binding.ContentRevision, CommandDigest);
    internal bool Matches(CharacterCareerGearEquipmentOriginalOutcome? original)
        => CharacterCareerGearEquipmentTransaction.MatchesOriginal(Command, original);
    internal bool IsExact() => CustodyId != Guid.Empty && CharacterCareerGearEquipmentTransaction.IsConfirmedCommand(Command)
        && CommandDigest == CharacterCareerGearEquipmentTransaction.CommandDigest(Command)
        && (Resolution is null || Matches(Resolution)
            && Resolution.Outcome is CharacterCareerGearEquipmentOutcome.Applied or CharacterCareerGearEquipmentOutcome.Rejected);
}

/// <summary>Typed original command custody. Restoring a journal never grants another dispatch.</summary>
public sealed class Sr5BeforeRunGearJournal
{
    private static readonly object Gate = new();
    private static readonly JsonSerializerOptions Options = new()
    { MaxDepth = 96, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };
    private readonly ISr5CareerCommandJournalBackend _backend;
    private readonly Sr5CareerMutationOwnerStore _owners;
    private readonly ICharacterCareerGearEquipmentService _core;
    private readonly HashSet<Guid> _undispatched = [];
    private sealed record RetiredCheckpoint(Guid CustodyId, CharacterCareerGearEquipmentOriginalOutcome Original)
    {
        internal Sr5CareerMutationOwner MutationOwner() => new(1, "before-run-gear-equipped", Original.WorkspaceId.Value,
            CustodyId, Original.OperationId, 2, Original.ExpectedRevision, Original.CommandDigest);
        internal bool IsExact() => CustodyId != Guid.Empty && CharacterCareerGearEquipmentTransaction.IsCoherentOriginal(Original)
            && Original.Outcome is CharacterCareerGearEquipmentOutcome.Applied or CharacterCareerGearEquipmentOutcome.Rejected;
    }
    private sealed record Journal(int SchemaVersion, IReadOnlyList<Sr5BeforeRunGearCheckpoint> Entries, string Digest,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<RetiredCheckpoint>? Retired = null);

    internal Sr5BeforeRunGearJournal(ISr5CareerCommandJournalBackend backend, Sr5CareerMutationOwnerStore owners,
        ICharacterCareerGearEquipmentService core) => (_backend, _owners, _core) = (backend, owners, core);
    public static Sr5BeforeRunGearJournal CreateDefault(string directory, ICharacterCareerGearEquipmentService core)
        => new(new FileSr5CareerCommandJournalBackend(directory, Sr5CareerCommandJournalDomain.BeforeRunGear),
            Sr5CareerMutationOwnerStore.CreateDefault(), core);

    internal bool TryInspect(OwnerContextStamp owner, CharacterWorkspaceId workspace,
        out Sr5BeforeRunGearCheckpoint? retained, out string error)
        => TryInspect(owner, workspace, out retained, out _, out error);

    internal bool TryInspect(OwnerContextStamp owner, CharacterWorkspaceId workspace,
        out Sr5BeforeRunGearCheckpoint? retained, out CharacterCareerGearEquipmentReceipt? saved, out string error)
    {
        saved = null;
        Sr5BeforeRunGearCheckpoint? observed = null;
        RetiredCheckpoint? retiredOwner = null;
        bool restoreSharedOwner = false;
        if (!TryCompactResolved(owner, null, workspace, out var latest, out var recoveryOnly, out error))
        { retained = null; return false; }
        bool success = _owners.TryInspectCurrent(active =>
        {
            lock (Gate)
            {
                if (!TryRead(out var ledger)) return (false, "Gear custody is unreadable. Preserve the original operation.");
                var pending = ledger.Entries.SingleOrDefault(e => e.Resolution is null);
                if (recoveryOnly is not null && (pending is null
                    || !CharacterCareerGearEquipmentTransaction.Same(pending, recoveryOnly)))
                    return (false, "Gear custody changed. Reopen Gear to check the original change.");
                if (active is not null)
                {
                    var owned = ledger.Entries.SingleOrDefault(e => e.MutationOwner() == active);
                    if (owned is null)
                    {
                        retiredOwner = ledger.Retired?.SingleOrDefault(e => e.MutationOwner() == active);
                        if (retiredOwner is null) return (false, "Another Career operation retains mutation custody.");
                        if (!SameOwner(owner, retiredOwner.Original)) return (false, "Resolve Gear custody in its original account.");
                    }
                    pending ??= owned;
                }
                if (pending is not null && !CharacterCareerGearEquipmentTransaction.MatchesOwner(owner.Owner, pending.Command.Binding))
                    return (false, "Resolve the original Gear operation in its original account.");
                if (pending is not null && retiredOwner is not null)
                    return (false, "Gear custody has conflicting retained owners; preserve recovery evidence.");
                if (latest is not null && !ledger.Entries.Any(e => e.Resolution?.ReceiptDigest == latest.ReceiptDigest
                    && e.Command.Request.OperationId == latest.Command.Request.OperationId))
                    latest = null;
                observed = pending;
                restoreSharedOwner = pending is not null && active is null;
                return (true, "");
            }
        }, out error);
        if (success && retiredOwner is { } compact)
            success = _owners.TryReconcileResolved(compact.MutationOwner(), () => Require(compact), out error);
        if (success && restoreSharedOwner && observed is { } original)
            success = _owners.TryBegin(original.MutationOwner(), () =>
                new(Require(original), false, "Restore the exact retained Gear owner before another Career mutation."), out error);
        retained = observed;
        if (success && observed is null) saved = latest;
        return success;
    }

    internal bool TryStart(CharacterCareerGearEquipmentCommand command, Func<bool> owns,
        out Sr5BeforeRunGearCheckpoint? checkpoint, out string error)
    {
        checkpoint = null;
        var candidate = new Sr5BeforeRunGearCheckpoint(Guid.NewGuid(), command,
            CharacterCareerGearEquipmentTransaction.CommandDigest(command));
        if (!candidate.IsExact()) { error = "Review an exact eligible desired value first."; return false; }
        bool success = _owners.TryBegin(candidate.MutationOwner(), () =>
        {
            lock (Gate)
            {
                if (!owns() || !TryRead(out var ledger)
                    || ledger.Entries.Count + (ledger.Retired?.Count ?? 0) >= CharacterCareerGearEquipmentTransaction.MaximumReceipts
                    || ledger.Entries.Any(e => e.Resolution is null || e.Command.Request.OperationId == command.Request.OperationId)
                    || ledger.Retired?.Any(e => e.Original.OperationId == command.Request.OperationId) == true)
                    return new(false, true, "Resolve retained Gear custody before starting another operation.");
                var admitted = Seal(ledger.Entries.Append(candidate).ToArray(), ledger.Retired);
                // Reserve enough bytes for either terminal outcome before any custody
                // write. A proven pre-write capacity failure can release the reservation.
                if (!CanRetainTerminal(admitted, candidate))
                    return new(false, true, "Gear custody capacity is full; no new command was retained or dispatched.");
                bool persisted = TryWrite(admitted, out bool writeAttempted);
                if (persisted) _undispatched.Add(command.Request.OperationId);
                return new(persisted, !writeAttempted, persisted ? "" : writeAttempted
                    ? "Original Gear custody write is uncertain. Keep recovery open."
                    : "Gear custody was rejected before any write or dispatch.");
            }
        }, out error);
        if (success) checkpoint = candidate;
        return success;
    }

    internal async Task DispatchOnceAsync(Sr5BeforeRunGearCheckpoint entry, OwnerContextStamp currentOwner,
        Func<bool> owns, CancellationToken token)
    {
        using var execution = await _owners.AcquireExecutionLeaseAsync(entry.MutationOwner(), token).ConfigureAwait(false);
        lock (Gate)
        {
            if (!_undispatched.Remove(entry.Command.Request.OperationId) || !owns() || !Require(entry))
                throw new InvalidOperationException("This retained operation permits lookup only; it cannot be dispatched again.");
        }
        // No await while the Core service holds its current owner lease. Lost responses are
        // deliberately ignored here; only independently observed original lookup can resolve custody.
        try { _ = _core.Commit(currentOwner, entry.Command, token); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or OperationCanceledException) { }
    }

    internal bool TryResolve(Sr5BeforeRunGearCheckpoint entry, OwnerContextStamp currentOwner, Func<bool> owns,
        out CharacterCareerGearEquipmentResult result, out string error)
    {
        var b = entry.Command.Binding;
        result = _core.Lookup(currentOwner, b.OwnerId, b.TrustedLocalOwner, b.WorkspaceId,
            entry.Command.Request.OperationId, entry.CommandDigest, b.IncarnationId, b.SlotGeneration);
        if (!owns() || !entry.Matches(result.Original)
            || result.Outcome is not (CharacterCareerGearEquipmentOutcome.Recorded or CharacterCareerGearEquipmentOutcome.Rejected))
        { error = "The original Gear outcome is unresolved. Keep this operation; Apply and replacement writes remain fenced."; return false; }
        var receipt = result.Original!;
        bool originalGone = result.OriginalLocation is CharacterCareerGearEquipmentOriginalLocation.Missing
            or CharacterCareerGearEquipmentOriginalLocation.DifferentIncarnation;
        if (entry.Resolution is not null)
        {
            lock (Gate)
                if (!Require(entry) || !CharacterCareerGearEquipmentTransaction.Same(entry.Resolution, receipt))
                { error = "Gear custody changed."; return false; }
            if (originalGone)
            {
                if (!TryCompactResolved(currentOwner, entry.Command.Request.WorkspaceId, out error)) return false;
                var compact = new RetiredCheckpoint(entry.CustodyId, receipt);
                return _owners.TryReconcileResolved(entry.MutationOwner(), () => owns() && Require(compact), out error);
            }
            return _owners.TryReconcileResolved(entry.MutationOwner(), () => owns() && Require(entry), out error);
        }
        return _owners.TryComplete(entry.MutationOwner(), () =>
        {
            lock (Gate)
            {
                if (!owns() || !TryRead(out var ledger) || !Require(entry)) return (false, "Gear custody changed.");
                var next = originalGone
                    ? Seal(ledger.Entries.Where(e => e.CustodyId != entry.CustodyId).ToArray(),
                        (ledger.Retired ?? []).Append(new RetiredCheckpoint(entry.CustodyId, receipt)).ToArray())
                    : Seal(ledger.Entries.Select(e => e.CustodyId == entry.CustodyId
                        ? entry with { Resolution = receipt } : e).ToArray(), ledger.Retired);
                return TryWrite(next) ? (true, "") : (false, "Gear resolution could not be retained; custody remains.");
            }
        }, out error);
    }

    private bool Require(Sr5BeforeRunGearCheckpoint entry)
    {
        lock (Gate) return TryRead(out var ledger) && ledger.Entries.Any(e => CharacterCareerGearEquipmentTransaction.Same(e, entry));
    }
    private bool Require(RetiredCheckpoint entry)
    {
        lock (Gate) return TryRead(out var ledger) && ledger.Retired?.Any(e => CharacterCareerGearEquipmentTransaction.Same(e, entry)) == true;
    }
    private static bool SameOwner(OwnerContextStamp owner, CharacterCareerGearEquipmentOriginalOutcome proof)
        => owner.Owner.NormalizedValue == proof.OwnerId && owner.Owner.IsLocalSingleUser == proof.TrustedLocalOwner;

    // Called after confirmed native deletion and on journal inspection after restart.
    // Deletion receipts or missing files alone are insufficient: independently read
    // each exact Core original and its observed incarnation location before compaction.
    internal bool TryCompactResolved(OwnerContextStamp owner, CharacterWorkspaceId? workspace, out string error)
        => TryCompactResolved(owner, workspace, null, out _, out _, out error);

    private bool TryCompactResolved(OwnerContextStamp owner, CharacterWorkspaceId? workspace,
        CharacterWorkspaceId? displayWorkspace, out CharacterCareerGearEquipmentReceipt? saved,
        out Sr5BeforeRunGearCheckpoint? recoveryOnly, out string error)
    {
        saved = null;
        recoveryOnly = null;
        lock (Gate)
        {
            error = "Resolved Gear history could not be compacted; recovery evidence remains retained.";
            if (!TryRead(out var ledger)) return false;
            // An earlier receipt may be offline too. A pending change only
            // needs its own lookup. TryInspect rechecks this exact checkpoint
            // and its owner before returning it, without exposing a catalog.
            if (displayWorkspace is not null
                && ledger.Entries.SingleOrDefault(e => e.Resolution is null) is { } pending)
            {
                recoveryOnly = pending;
                error = "";
                return true;
            }
            var entries = ledger.Entries.ToList();
            var retired = (ledger.Retired ?? []).ToList();
            bool unknown = false;
            foreach (var entry in ledger.Entries.Where(e => e.Resolution is not null
                && SameOwner(owner, e.Resolution) && (workspace is null || e.Command.Request.WorkspaceId == workspace)))
            {
                var b = entry.Command.Binding;
                CharacterCareerGearEquipmentResult observed;
                try { observed = _core.Lookup(owner, b.OwnerId, b.TrustedLocalOwner, b.WorkspaceId,
                    entry.Command.Request.OperationId, entry.CommandDigest, b.IncarnationId, b.SlotGeneration); }
                catch (Exception e) when (e is not OutOfMemoryException) { unknown = true; continue; }
                if (!entry.Matches(observed.Original) || !CharacterCareerGearEquipmentTransaction.Same(entry.Resolution, observed.Original)
                    || observed.Outcome is not (CharacterCareerGearEquipmentOutcome.Recorded or CharacterCareerGearEquipmentOutcome.Rejected))
                { unknown = true; continue; }
                // Reuse the live lookup already required by compaction. A journal entry
                // alone, a deleted runner or an archived proof cannot supply this result.
                if (b.WorkspaceId == displayWorkspace
                    && observed.OriginalLocation == CharacterCareerGearEquipmentOriginalLocation.LiveOriginal
                    && observed.Outcome == CharacterCareerGearEquipmentOutcome.Recorded
                    && observed.Receipt is { Outcome: CharacterCareerGearEquipmentOutcome.Applied } receipt
                    && receipt.CommittedRevision == observed.CurrentRevision
                    && entry.Resolution!.ReceiptDigest == receipt.ReceiptDigest
                    && entry.CommandDigest == receipt.CommandDigest)
                    saved = receipt;
                if (observed.OriginalLocation is not (CharacterCareerGearEquipmentOriginalLocation.Missing
                    or CharacterCareerGearEquipmentOriginalLocation.DifferentIncarnation)) continue;
                entries.Remove(entry);
                retired.Add(new(entry.CustodyId, observed.Original!));
            }
            if (entries.Count != ledger.Entries.Count && !TryWrite(Seal(entries, retired))) return false;
            if (unknown) return false;
            error = "";
            return true;
        }
    }
    private bool TryRead(out Journal ledger)
    {
        ledger = null!;
        try
        {
            string payload = _backend.Read();
            if (payload.Length == 0) { ledger = Seal([]); return true; }
            if (Encoding.UTF8.GetByteCount(payload) > FileSr5CareerCommandJournalBackend.MaximumBytes) return false;
            using var json = JsonDocument.Parse(payload, new JsonDocumentOptions { MaxDepth = 96 });
            Unique(json.RootElement);
            ledger = JsonSerializer.Deserialize<Journal>(payload, Options)!;
            return ledger is { SchemaVersion: 1, Entries: not null }
                && ledger.Entries.Count + (ledger.Retired?.Count ?? 0) <= CharacterCareerGearEquipmentTransaction.MaximumReceipts
                && ledger.Entries.All(e => e is not null && e.IsExact()) && ledger.Entries.Count(e => e.Resolution is null) <= 1
                && (ledger.Retired?.All(e => e is not null && e.IsExact()) ?? true)
                && ledger.Entries.Select(e => e.Command.Request.OperationId).Concat((ledger.Retired ?? []).Select(e => e.Original.OperationId))
                    .Distinct().Count() == ledger.Entries.Count + (ledger.Retired?.Count ?? 0)
                && ledger.Digest == Seal(ledger.Entries, ledger.Retired).Digest;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or ArgumentException)
        { return false; }
    }
    private static bool CanRetainTerminal(Journal ledger, Sr5BeforeRunGearCheckpoint original)
    {
        // These values are size estimates only, never persistence or completion evidence.
        var applied = CharacterCareerGearEquipmentTransaction.Original(CharacterCareerGearEquipmentTransaction.Seal(original.Command,
            CharacterCareerGearEquipmentOutcome.Applied, original.Command.Binding.ContentRevision + 1, ""));
        var rejected = CharacterCareerGearEquipmentTransaction.Original(CharacterCareerGearEquipmentTransaction.Seal(original.Command,
            CharacterCareerGearEquipmentOutcome.Rejected, long.MaxValue, rejection: "gear_review_not_current"));
        bool Fits(CharacterCareerGearEquipmentOriginalOutcome terminal) => Encoding.UTF8.GetByteCount(JsonSerializer.Serialize(
            Seal(ledger.Entries.Select(e => e.Command.Request.OperationId == original.Command.Request.OperationId
                ? e with { Resolution = terminal } : e).ToArray(), ledger.Retired), Options)) <= FileSr5CareerCommandJournalBackend.MaximumBytes;
        return Fits(applied) && Fits(rejected);
    }
    private bool TryWrite(Journal ledger) => TryWrite(ledger, out _);
    private bool TryWrite(Journal ledger, out bool writeAttempted)
    {
        writeAttempted = false;
        try
        {
            string payload = JsonSerializer.Serialize(ledger, Options);
            if (Encoding.UTF8.GetByteCount(payload) > FileSr5CareerCommandJournalBackend.MaximumBytes) return false;
            writeAttempted = true;
            _backend.Write(payload);
            return TryRead(out var observed) && CharacterCareerGearEquipmentTransaction.Same(observed, ledger);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or NotSupportedException)
        { return false; }
    }
    private static Journal Seal(IReadOnlyList<Sr5BeforeRunGearCheckpoint> entries, IReadOnlyList<RetiredCheckpoint>? retired = null)
    {
        var ledger = new Journal(1, entries, "", retired is { Count: > 0 } ? retired : null);
        return ledger with { Digest = CharacterCareerGearEquipmentTransaction.Hash(JsonSerializer.Serialize(ledger, Options)) };
    }
    private static void Unique(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            HashSet<string> names = new(StringComparer.Ordinal);
            foreach (var p in element.EnumerateObject())
            { if (!names.Add(p.Name)) throw new JsonException("Duplicate custody field."); Unique(p.Value); }
        }
        else if (element.ValueKind == JsonValueKind.Array) foreach (var child in element.EnumerateArray()) Unique(child);
    }
}
