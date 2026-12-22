using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;
using Tx = Chummer.Application.Characters.CharacterSustainedSpellTransaction;
using Gear = Chummer.Application.Characters.CharacterCareerGearEquipmentTransaction;

namespace Chummer.Android.Native;

internal sealed record Sr5BeforeRunSustainedSpellFrame(OwnerContextStamp Owner,
    Sr5AfterRunRewardRunnerBinding Selection, CharacterSustainedSpellCatalog? Catalog = null,
    Sr5BeforeRunSustainedSpellCheckpoint? Retained = null, string? Blocker = null);
internal sealed record Sr5BeforeRunSustainedSpellResolution(bool Resolved, string Message);

internal sealed record Sr5BeforeRunSustainedSpellCheckpoint(Guid CustodyId,
    CharacterSustainedSpellCommand Command, string CommandDigest, CharacterSustainedSpellReceipt? Resolution = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    CharacterSustainedSpellCancellationReceipt? CancellationResolution = null)
{
    internal Sr5CareerMutationOwner MutationOwner() => new(1, "before-run-sustained-spell",
        Command.Binding.Preparation.WorkspaceId.Value, CustodyId, Command.OperationId, 2,
        Command.Binding.Preparation.ContentRevision, CommandDigest);
    internal bool Matches(CharacterSustainedSpellReceipt? receipt) => receipt is not null
        && Gear.Same(receipt.Command, Command) && receipt.CommandDigest == CommandDigest
        && Tx.IsValidLedger(Command.Binding.Preparation.WorkspaceId, receipt.CommittedRevision, [receipt]);
    internal bool IsResolved => Resolution is not null || CancellationResolution is not null;
    internal bool Matches(CharacterSustainedSpellCancellationReceipt? receipt) => receipt is not null
        && Tx.ValidCancellation(receipt) && Gear.Same(receipt.Command, Command) && receipt.CommandDigest == CommandDigest;
    internal bool IsExact() => CustodyId != Guid.Empty && Tx.ValidCommand(Command)
        && CommandDigest == Tx.CommandDigest(Command) && (Resolution is null || Matches(Resolution))
        && (CancellationResolution is null || Resolution is null && Matches(CancellationResolution));
}

/// <summary>Durable original-command custody, shared Career exclusion and a volatile one-use dispatch permit.</summary>
public sealed class Sr5BeforeRunSustainedSpellJournal
{
    private static readonly object Gate = new();
    private static readonly JsonSerializerOptions Options = new()
    { MaxDepth = 96, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };
    private sealed record Ledger(int SchemaVersion, IReadOnlyList<Sr5BeforeRunSustainedSpellCheckpoint> Entries, string Digest);
    private readonly ISr5CareerCommandJournalBackend _backend;
    private readonly Sr5CareerMutationOwnerStore _owners;
    private readonly ICharacterSustainedSpellService _core;
    private readonly HashSet<Guid> _undispatched = [];

    internal Sr5BeforeRunSustainedSpellJournal(ISr5CareerCommandJournalBackend backend,
        Sr5CareerMutationOwnerStore owners, ICharacterSustainedSpellService core)
        => (_backend, _owners, _core) = (backend, owners, core);
    public static Sr5BeforeRunSustainedSpellJournal CreateDefault(string directory, ICharacterSustainedSpellService core)
        => new(new FileSr5CareerCommandJournalBackend(directory, Sr5CareerCommandJournalDomain.BeforeRunSustainedSpell),
            Sr5CareerMutationOwnerStore.CreateDefault(), core);

    internal bool TryInspect(OwnerContextStamp owner, CharacterWorkspaceId workspace,
        out Sr5BeforeRunSustainedSpellCheckpoint? retained, out string error, long? refreshRevision = null)
    {
        Sr5BeforeRunSustainedSpellCheckpoint? observed = null, completed = null;
        bool restore = false;
        bool success = _owners.TryInspectCurrent(active =>
        {
            lock (Gate)
            {
                if (!TryRead(out var ledger)) return (false, "The sustained spell journal is unreadable. Preserve it for recovery.");
                var pending = ledger.Entries.SingleOrDefault(e => !e.IsResolved);
                if (pending is not null) _undispatched.Remove(pending.CustodyId);
                if (pending is not null && (!Tx.MatchesOwner(owner.Owner, pending.Command.Binding.Preparation)
                    || pending.Command.Binding.Preparation.WorkspaceId != workspace))
                    return (false, "Open the original runner and account to check the previous registration.");
                if (active is not null)
                {
                    var owned = ledger.Entries.SingleOrDefault(e => e.MutationOwner() == active);
                    if (owned is null) return (false, "Another Career operation retains mutation custody.");
                    if (!Tx.MatchesOwner(owner.Owner, owned.Command.Binding.Preparation)
                        || owned.Command.Binding.Preparation.WorkspaceId != workspace)
                        return (false, "Open the original runner and account to check the previous registration.");
                    if (owned.IsResolved) completed = owned;
                    else if (pending != owned) return (false, "The original registration journal changed.");
                }
                observed = pending;
                restore = pending is not null && active is null;
                // A page may disappear after the receipt is durable but before its
                // presenter reload. Keep that exact saved revision lookup-only;
                // an already refreshed runner must not recover historical receipts.
                if (observed is null && refreshRevision is { } revision)
                    observed = ledger.Entries.LastOrDefault(e => e.Resolution is { } receipt
                        && receipt.CommittedRevision > revision
                        && Tx.MatchesOwner(owner.Owner, e.Command.Binding.Preparation)
                        && e.Command.Binding.OwnerAuthorityInstanceId == owner.AuthorityInstanceId
                        && e.Command.Binding.OwnerTransitionRevision == owner.TransitionRevision
                        && e.Command.Binding.Preparation.WorkspaceId == workspace
                        && e.Command.Binding.Preparation.ContentRevision == revision
                        && e.Command.Binding.Preparation.SavedRevision == revision);
                return (true, "");
            }
        }, out error);
        if (success && completed is { } resolved)
            success = _owners.TryReconcileResolved(resolved.MutationOwner(), () => Require(resolved), out error);
        if (success && restore && observed is { } original)
            success = _owners.TryBegin(original.MutationOwner(), () =>
                new(Require(original), false, "Restore the original registration custody; lookup only."), out error);
        // Restoration deliberately never grants a dispatch permit.
        retained = success ? observed : null;
        return success;
    }

    internal bool TryStart(CharacterSustainedSpellCommand command, Func<bool> current,
        out Sr5BeforeRunSustainedSpellCheckpoint? retained, out string error)
    {
        retained = null;
        // Freeze the confirmed intent, ID and digest before any durable write or dispatch.
        var candidate = new Sr5BeforeRunSustainedSpellCheckpoint(Guid.NewGuid(), command, Tx.CommandDigest(command));
        if (!candidate.IsExact()) { error = "Review an eligible sustained spell before confirming."; return false; }
        bool started = _owners.TryPublishAndBegin(candidate.MutationOwner(), () =>
        {
            lock (Gate)
            {
                if (!current() || !TryRead(out var ledger) || ledger.Entries.Count >= Tx.MaximumReceipts
                    || ledger.Entries.Any(e => !e.IsResolved || e.Command.OperationId == command.OperationId))
                    return (false, "Resolve the earlier registration before starting another operation.");
                var next = Seal(ledger.Entries.Append(candidate).ToArray());
                // Reserve space for a full receipt before retaining an operation that may execute.
                var estimate = new CharacterSustainedSpellReceipt(command, candidate.CommandDigest,
                    command.Binding.Preparation.ContentRevision + 1, new string('0', 64), new string('0', 64));
                if (!Fits(Seal(next.Entries.Select(e => e.CustodyId == candidate.CustodyId
                    ? e with { Resolution = estimate } : e).ToArray())))
                    return (false, "Registration journal capacity is full. No operation was dispatched.");
                return TryWrite(next) ? (true, "")
                    : (false, "Original registration custody may have been written. Reopen and check; do not resubmit.");
            }
        }, out error);
        if (!started) return false;
        lock (Gate) _undispatched.Add(candidate.CustodyId);
        retained = candidate;
        return true;
    }

    internal async Task DispatchOnceAsync(Sr5BeforeRunSustainedSpellCheckpoint entry,
        OwnerContextStamp owner, Func<bool> current, CancellationToken token)
    {
        // Consume before the lease await too: cancellation while waiting never leaves a reusable permit.
        lock (Gate)
            if (!_undispatched.Remove(entry.CustodyId) || !Require(entry))
                throw new InvalidOperationException("This retained operation permits lookup only.");
        using var execution = await _owners.AcquireExecutionLeaseAsync(entry.MutationOwner(), token).ConfigureAwait(false);
        lock (Gate)
        {
            if (token.IsCancellationRequested || !current()
                || !Require(entry) || !Tx.MatchesOwner(owner.Owner, entry.Command.Binding.Preparation)
                || owner.AuthorityInstanceId != entry.Command.Binding.OwnerAuthorityInstanceId
                || owner.TransitionRevision != entry.Command.Binding.OwnerTransitionRevision)
                throw new InvalidOperationException("This retained operation permits lookup only.");
        }
        // Only an independent exact Lookup can resolve custody, including when Confirm returns normally.
        try { _ = _core.Confirm(owner, entry.Command, entry.CommandDigest, token); }
        catch (Exception e) when (e is not OutOfMemoryException) { }
    }

    internal bool TryResolve(Sr5BeforeRunSustainedSpellCheckpoint entry, OwnerContextStamp owner,
        Func<bool> current, out string error)
        => TryResolve(entry, owner, current, out _, out error);

    internal bool TryResolve(Sr5BeforeRunSustainedSpellCheckpoint entry, OwnerContextStamp owner,
        Func<bool> current, out CharacterSustainedSpellReceipt? receipt, out string error)
        => TryResolve(entry, owner, current, out receipt, out _, out error);

    internal async Task CancelOriginalAsync(Sr5BeforeRunSustainedSpellCheckpoint entry,
        OwnerContextStamp currentOwner, Func<bool> current, CancellationToken token)
    {
        lock (Gate) _undispatched.Remove(entry.CustodyId);
        using var execution = await _owners.AcquireExecutionLeaseAsync(entry.MutationOwner(), token).ConfigureAwait(false);
        lock (Gate)
        {
            if (token.IsCancellationRequested || !current() || !Require(entry) || entry.IsResolved
                || !Tx.MatchesOwner(currentOwner.Owner, entry.Command.Binding.Preparation))
                throw new InvalidOperationException("Open the original runner and account to cancel this registration.");
        }
        // Explicit cancellation may only exclude this exact original. The response itself never releases custody.
        try { _ = _core.Cancel(currentOwner, entry.Command, entry.CommandDigest, token); }
        catch (Exception e) when (e is not OutOfMemoryException) { }
    }

    internal bool TryResolve(Sr5BeforeRunSustainedSpellCheckpoint entry, OwnerContextStamp owner,
        Func<bool> current, out CharacterSustainedSpellReceipt? receipt,
        out CharacterSustainedSpellCancellationReceipt? cancellation, out string error)
    {
        receipt = null; cancellation = null;
        error = "The original registration is unresolved. Check again; do not submit it again.";
        if (!current() || !Tx.MatchesOwner(owner.Owner, entry.Command.Binding.Preparation)) return false;
        var result = _core.Lookup(owner, Tx.Original(entry.Command));
        if (!current()) return false;
        bool applied = result.Outcome == CharacterSustainedSpellOutcome.Recorded
            && result.Cancellation is null && entry.Matches(result.Receipt);
        bool cancelled = result.Outcome == CharacterSustainedSpellOutcome.Cancelled
            && result.Receipt is null && entry.Matches(result.Cancellation);
        if (!applied && !cancelled)
        {
            if (result.Outcome == CharacterSustainedSpellOutcome.NotFound)
                error = "Core has no terminal receipt for the original registration. Check again or explicitly cancel this original; checking never resubmits it.";
            return false;
        }
        receipt = result.Receipt; cancellation = result.Cancellation;
        if (entry.IsResolved)
            return Gear.Same(entry.Resolution, receipt) && Gear.Same(entry.CancellationResolution, cancellation)
                && _owners.TryReconcileResolved(entry.MutationOwner(), () => current() && Require(entry), out error);
        return _owners.TryComplete(entry.MutationOwner(), () =>
        {
            lock (Gate)
            {
                if (!current() || !Require(entry) || !TryRead(out var ledger))
                    return (false, "Registration custody changed; preserve the original operation.");
                return TryWrite(Seal(ledger.Entries.Select(e => e.CustodyId == entry.CustodyId
                    ? e with { Resolution = result.Receipt, CancellationResolution = result.Cancellation } : e).ToArray()))
                    ? (true, "") : (false, "The receipt could not be retained. Keep the original registration for checking.");
            }
        }, out error);
    }

    private bool Require(Sr5BeforeRunSustainedSpellCheckpoint entry)
    {
        lock (Gate) return TryRead(out var ledger) && ledger.Entries.Any(e => Gear.Same(e, entry));
    }
    private static Ledger Seal(IReadOnlyList<Sr5BeforeRunSustainedSpellCheckpoint> entries)
    {
        var value = new Ledger(1, entries, "");
        return value with { Digest = Gear.Hash(JsonSerializer.Serialize(value, Options)) };
    }
    private static bool Fits(Ledger ledger)
        => Encoding.UTF8.GetByteCount(JsonSerializer.Serialize(ledger, Options)) <= FileSr5CareerCommandJournalBackend.MaximumBytes;
    private bool TryRead(out Ledger ledger)
    {
        ledger = null!;
        try
        {
            string payload = _backend.Read();
            if (payload.Length == 0) { ledger = Seal([]); return true; }
            if (Encoding.UTF8.GetByteCount(payload) > FileSr5CareerCommandJournalBackend.MaximumBytes) return false;
            using var json = JsonDocument.Parse(payload, new JsonDocumentOptions { MaxDepth = 96 });
            Unique(json.RootElement);
            ledger = JsonSerializer.Deserialize<Ledger>(payload, Options)!;
            return ledger is { SchemaVersion: 1, Entries: not null } && ledger.Entries.Count <= Tx.MaximumReceipts
                && ledger.Entries.All(e => e is not null && e.IsExact())
                && ledger.Entries.Count(e => !e.IsResolved) <= 1
                && ledger.Entries.Select(e => e.CustodyId).Distinct().Count() == ledger.Entries.Count
                && ledger.Entries.Select(e => e.Command.OperationId).Distinct().Count() == ledger.Entries.Count
                && ledger.Digest == Seal(ledger.Entries).Digest;
        }
        catch (Exception e) when (e is not OutOfMemoryException) { return false; }
    }
    private bool TryWrite(Ledger ledger)
    {
        try
        {
            if (!Fits(ledger)) return false;
            _backend.Write(JsonSerializer.Serialize(ledger, Options));
            return TryRead(out var observed) && Gear.Same(observed, ledger);
        }
        catch (Exception e) when (e is not OutOfMemoryException) { return false; }
    }
    private static void Unique(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Object)
        {
            HashSet<string> names = new(StringComparer.Ordinal);
            foreach (var p in value.EnumerateObject())
            { if (!names.Add(p.Name)) throw new JsonException("Duplicate custody field."); Unique(p.Value); }
        }
        else if (value.ValueKind == JsonValueKind.Array) foreach (var child in value.EnumerateArray()) Unique(child);
    }
}
