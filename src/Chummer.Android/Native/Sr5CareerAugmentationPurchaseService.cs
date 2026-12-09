using Chummer.Application.Characters;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;

namespace Chummer.Android.Native;

/// <summary>
/// Call only inside the coordinator's existing workspace serialization and commerce owner lease.
/// Core produces a candidate; only a durable reload and original-command lookup establish success.
/// This route never changes the genuine Cyberware v1 journal or authority.
/// </summary>
public sealed class Sr5CareerAugmentationPurchaseService(
    ICharacterAugmentationPurchaseAuthority authority,
    ISr5CareerAugmentationWorkspaceStore workspaces,
    ISr5CareerAugmentationPurchaseJournal journal,
    ISr5CareerAugmentationOwnerContext owners)
{
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<Sr5CareerAugmentationPurchaseSnapshot, Issuance> _issued = new();
    private readonly Dictionary<(Sr5CareerAugmentationOwner Owner, CharacterWorkspaceId Workspace), long> _generations = new();
    private sealed record Issuance(string Identity, Sr5CareerAugmentationOwner Owner, long Generation);

    public Sr5CareerAugmentationLoad CaptureLoad(CharacterWorkspaceId workspace)
    {
        var owner = owners.RequireOwner(workspace);
        var captured = new Sr5CareerAugmentationLoad(ReadClean(workspace), journal.Read(owner, workspace));
        return owners.BindSnapshot(workspace, captured);
    }

    // Pure preparation may run without a live owner lease; pending recovery never loads source data.
    public CharacterAugmentationPurchasePreparation? PrepareLoad(Sr5CareerAugmentationLoad captured)
        => captured.Pending is null
            ? authority.PrepareAugmentation(captured.Workspace.Document.Content,
                captured.Workspace.ContentRevision, CharacterAugmentationKind.Bioware)
            : null;

    public Sr5CareerAugmentationPurchaseSnapshot CompleteLoad(Sr5CareerAugmentationLoad captured,
        CharacterAugmentationPurchasePreparation? preparation)
    {
        var workspace = captured.Workspace.WorkspaceId;
        owners.RequireSnapshot(workspace, captured);
        var current = ReadClean(workspace);
        if (!SameWorkspace(current, captured.Workspace)) throw Stale();
        var pending = journal.Read(owners.RequireOwner(workspace), workspace);
        if (!Sr5CareerAugmentationIdentity.Same(pending, captured.Pending)) throw Stale();
        if (pending is not null) return Recover(current, pending);
        if (preparation is null || preparation.ContentRevision != current.ContentRevision
            || preparation.CharacterXml != current.Document.Content) throw Stale();
        var first = preparation.Entries.FirstOrDefault(row => row.Kind == CharacterAugmentationKind.Bioware
            && row.Grades.Count > 0 && row.MinimumRating <= row.MaximumRating);
        return Draft(current, preparation, first is null ? null : Sr5CareerAugmentationSelection.ForSource(first));
    }

    public Sr5CareerAugmentationPurchaseSnapshot Load(CharacterWorkspaceId workspace)
    {
        var captured = CaptureLoad(workspace);
        return CompleteLoad(captured, PrepareLoad(captured));
    }

    public Sr5CareerAugmentationPurchaseSnapshot Select(Sr5CareerAugmentationPurchaseSnapshot expected,
        CharacterAugmentationPurchaseSelection selection)
    {
        var (current, preparation) = RequireCurrentDraft(expected);
        if (!Sr5CareerAugmentationSelection.IsAdmitted(preparation, selection))
            throw new InvalidOperationException("Choose an available Bioware source, grade, rating and quantity.");
        return Draft(current, preparation, selection);
    }

    public Sr5CareerAugmentationPurchaseSnapshot Review(Sr5CareerAugmentationPurchaseSnapshot expected)
    {
        if (!expected.CanReview) throw Stale();
        var (current, preparation) = RequireCurrentDraft(expected);
        var quote = authority.QuoteAugmentation(preparation, expected.Selection!);
        if (!quote.Allowed || !Sr5CareerAugmentationIdentity.Same(quote, expected.Quote)) throw Stale();
        var owner = owners.RequireOwner(expected.WorkspaceId);
        // Allocate identities once, before the separate explicit confirmation. Never regenerate on recovery.
        var used = new HashSet<Guid> { Guid.Empty, expected.Selection!.SourceId, expected.Selection.GradeId };
        Guid Next() { Guid id; do { id = Guid.NewGuid(); } while (!used.Add(id)); return id; }
        var operation = Next();
        var instances = Enumerable.Range(0, expected.Selection.Quantity).Select(_ => Next()).ToArray();
        var command = new CharacterAugmentationPurchaseCommand(
            new(owner.OwnerId, expected.WorkspaceId.Value, operation), current.ContentRevision,
            preparation.CharacterDigest, preparation.CatalogDigest, quote.QuoteDigest,
            preparation.SettingsProfileId, expected.Selection, instances, Next(), DateTimeOffset.UtcNow);
        return Bind(expected with { Preparation = preparation, Quote = quote, Command = command,
            Status = Sr5CareerAugmentationPurchaseStatus.Reviewed,
            Notice = "Review the cost and effects, then confirm the purchase." });
    }

    public Sr5CareerAugmentationPurchaseSnapshot CancelReview(Sr5CareerAugmentationPurchaseSnapshot expected)
    {
        var (current, preparation) = RequireCurrentDraft(expected);
        return Draft(current, preparation, expected.Selection);
    }

    public Sr5CareerAugmentationPurchaseSnapshot Confirm(Sr5CareerAugmentationPurchaseSnapshot expected,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!expected.CanConfirm || expected.Command is not { } command) throw Stale();
        var (current, preparation) = RequireCurrentDraft(expected);
        var owner = owners.RequireOwner(expected.WorkspaceId);
        var quote = authority.QuoteAugmentation(preparation, expected.Selection!);
        if (!quote.Allowed || !Sr5CareerAugmentationIdentity.Same(quote, expected.Quote)
            || command.Selection != expected.Selection || command.ExpectedQuoteDigest != quote.QuoteDigest
            || command.ExpectedContentRevision != current.ContentRevision
            || command.ExpectedCharacterDigest != preparation.CharacterDigest
            || command.ExpectedCatalogDigest != preparation.CatalogDigest
            || command.ExpectedSettingsProfileId != preparation.SettingsProfileId) throw Stale();
        var pending = new Sr5CareerAugmentationPending(command, owner.IsLocalSingleUser);
        if (!pending.Matches(owner, current.WorkspaceId)) throw Stale();
        cancellationToken.ThrowIfCancellationRequested();
        journal.Create(pending); // Full command, fsync, atomic rename, directory fsync, exact readback.
        if (!Sr5CareerAugmentationIdentity.Same(journal.Read(owner, current.WorkspaceId), pending))
            throw new IOException("The Bioware purchase intent could not be verified. Reopen recovery.");
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var committed = workspaces.CommitAugmentation(current, command, authority, cancellationToken);
            if (committed.RejectedBeforeWrite)
            {
                // An explicit rejection before storage is a known non-transaction, unlike an exception.
                var reason = committed.RejectionReason ?? "The saved runner no longer permits this purchase.";
                journal.MarkRejected(pending, reason);
                return Recover(ReadClean(current.WorkspaceId), pending with { Rejection = reason });
            }
            // Only the original-command receipt in a fresh saved read establishes success.
            return Recover(ReadClean(current.WorkspaceId), pending);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // Includes cancellation/ambiguous save. Never call materialization again for this intent.
            try { return Recover(ReadClean(current.WorkspaceId), pending); }
            catch (Exception recoveryException) when (recoveryException is not OutOfMemoryException)
            { return Pending(current, pending, "The purchase result is unknown. Reopen recovery to check the saved runner."); }
        }
    }

    public Sr5CareerAugmentationPurchaseSnapshot Acknowledge(Sr5CareerAugmentationPurchaseSnapshot expected)
    {
        RequireIssued(expected);
        if (!expected.CanAcknowledge || expected.Pending is null) throw Stale();
        var pending = journal.Read(owners.RequireOwner(expected.WorkspaceId), expected.WorkspaceId);
        if (!Sr5CareerAugmentationIdentity.Same(pending, expected.Pending)) throw Stale();
        var resolved = Recover(ReadClean(expected.WorkspaceId), pending!);
        if (!resolved.CanAcknowledge) return resolved;
        journal.ClearResolved(pending!);
        return Load(expected.WorkspaceId);
    }

    private (Sr5CareerCyberwareWorkspaceSnapshot Workspace, CharacterAugmentationPurchasePreparation Preparation)
        RequireCurrentDraft(Sr5CareerAugmentationPurchaseSnapshot expected)
    {
        RequireIssued(expected);
        if (expected.Status is not (Sr5CareerAugmentationPurchaseStatus.Editing or Sr5CareerAugmentationPurchaseStatus.Reviewed)
            || expected.Preparation is not { Exact: true } original
            || journal.Read(owners.RequireOwner(expected.WorkspaceId), expected.WorkspaceId) is not null) throw Stale();
        var current = ReadClean(expected.WorkspaceId);
        if (current.ContentRevision != expected.ContentRevision || current.SavedRevision != expected.SavedRevision
            || current.Document.Content != original.CharacterXml) throw Stale();
        var preparation = authority.PrepareAugmentation(current.Document.Content, current.ContentRevision, CharacterAugmentationKind.Bioware);
        if (!preparation.Exact || preparation.Kind != original.Kind
            || preparation.ContentRevision != original.ContentRevision
            || preparation.CharacterDigest != original.CharacterDigest || preparation.CatalogDigest != original.CatalogDigest
            || preparation.SourceXmlDigest != original.SourceXmlDigest || preparation.SettingsProfileId != original.SettingsProfileId)
            throw Stale();
        return (current, preparation);
    }

    private Sr5CareerAugmentationPurchaseSnapshot Recover(Sr5CareerCyberwareWorkspaceSnapshot current,
        Sr5CareerAugmentationPending pending)
    {
        if (!pending.Matches(owners.RequireOwner(current.WorkspaceId), current.WorkspaceId)) throw Stale();
        var result = authority.LookupAugmentation(current.Document.Content, pending.Command);
        if (result.AlreadyApplied && ReceiptMatches(result.Receipt, pending.Command)
            && current.ContentRevision >= result.Receipt!.NewContentRevision)
            return Bind(new(current.WorkspaceId, current.ContentRevision, current.SavedRevision, null,
                pending.Command.Selection, null, pending.Command, pending, result.Receipt,
                Sr5CareerAugmentationPurchaseStatus.Applied, "Bioware purchase verified in the saved runner.", []));
        if (pending.Rejection is not null && !result.Applied && !result.AlreadyApplied)
            return Bind(new(current.WorkspaceId, current.ContentRevision, current.SavedRevision, null,
                pending.Command.Selection, null, pending.Command, pending, null,
                Sr5CareerAugmentationPurchaseStatus.NotApplied, "The purchase was not saved.", [pending.Rejection]));
        return Pending(current, pending, "The purchase result is unknown. Check the saved result again. The purchase will not be repeated.");
    }

    private Sr5CareerAugmentationPurchaseSnapshot Pending(Sr5CareerCyberwareWorkspaceSnapshot current,
        Sr5CareerAugmentationPending pending, string notice)
        => Bind(new(current.WorkspaceId, current.ContentRevision, current.SavedRevision, null,
            pending.Command.Selection, null, pending.Command, pending, null,
            Sr5CareerAugmentationPurchaseStatus.Pending, notice, []));

    private Sr5CareerAugmentationPurchaseSnapshot Draft(Sr5CareerCyberwareWorkspaceSnapshot current,
        CharacterAugmentationPurchasePreparation preparation, CharacterAugmentationPurchaseSelection? selection)
    {
        var quote = selection is not null && preparation.Exact
            ? authority.QuoteAugmentation(preparation, selection) : null;
        return Bind(new(current.WorkspaceId, current.ContentRevision, current.SavedRevision, preparation,
            selection, quote, null, null, null, Sr5CareerAugmentationPurchaseStatus.Editing,
            string.Empty, preparation.Blockers));
    }

    private Sr5CareerAugmentationPurchaseSnapshot Bind(Sr5CareerAugmentationPurchaseSnapshot snapshot)
    {
        var owner = owners.RequireOwner(snapshot.WorkspaceId);
        var key = (owner, snapshot.WorkspaceId);
        long generation = checked(_generations.GetValueOrDefault(key) + 1);
        _generations[key] = generation;
        _issued.Add(snapshot, new(Sr5CareerAugmentationIdentity.Value(snapshot), owner, generation));
        return owners.BindSnapshot(snapshot.WorkspaceId, snapshot);
    }

    private void RequireIssued(Sr5CareerAugmentationPurchaseSnapshot snapshot)
    {
        owners.RequireSnapshot(snapshot.WorkspaceId, snapshot);
        if (!_issued.TryGetValue(snapshot, out var issued)
            || issued.Owner != owners.RequireOwner(snapshot.WorkspaceId)
            || _generations.GetValueOrDefault((issued.Owner, snapshot.WorkspaceId)) != issued.Generation
            || issued.Identity != Sr5CareerAugmentationIdentity.Value(snapshot)) throw Stale();
    }

    private Sr5CareerCyberwareWorkspaceSnapshot ReadClean(CharacterWorkspaceId workspace)
    {
        _ = owners.RequireOwner(workspace);
        var current = workspaces.Read(workspace)
            ?? throw new InvalidOperationException("The saved runner is unavailable.");
        if (current.ContentRevision != current.SavedRevision) throw Stale();
        return current;
    }

    private static bool SameWorkspace(Sr5CareerCyberwareWorkspaceSnapshot left, Sr5CareerCyberwareWorkspaceSnapshot right)
        => left.WorkspaceId == right.WorkspaceId && left.ContentRevision == right.ContentRevision
            && left.SavedRevision == right.SavedRevision && left.Document.Content == right.Document.Content;

    private static bool ReceiptMatches(CharacterAugmentationPurchaseReceipt? receipt, CharacterAugmentationPurchaseCommand command)
        => receipt is not null && receipt.Schema == CharacterAugmentationPurchaseSchemas.ReceiptV1
            && receipt.Command is not null && Sr5CareerAugmentationIdentity.Same(receipt.Command, command)
            && receipt.Binding == command.Binding && receipt.Kind == command.Selection.Kind
            && receipt.SourceId == command.Selection.SourceId && receipt.GradeId == command.Selection.GradeId
            && receipt.SettingsProfileId == command.ExpectedSettingsProfileId
            && receipt.PreviousContentRevision == command.ExpectedContentRevision
            && receipt.NewContentRevision == command.ExpectedContentRevision + 1
            && receipt.PreviousCharacterDigest == command.ExpectedCharacterDigest
            && receipt.CatalogDigest == command.ExpectedCatalogDigest && receipt.QuoteDigest == command.ExpectedQuoteDigest
            && receipt.InstanceIds.SequenceEqual(command.NewInstanceIds) && receipt.ExpenseId == command.NewExpenseId;

    private static InvalidOperationException Stale()
        => new("The Bioware selection, owner, source or saved runner changed. Reload before reviewing again.");
}
