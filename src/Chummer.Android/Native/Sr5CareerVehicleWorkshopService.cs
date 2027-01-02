using Chummer.Application.Characters;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;

namespace Chummer.Android.Native;

/// <summary>
/// Restart-safe phone orchestration around Core's typed SR5 vehicle/drone workshop.
/// Android owns only draft/review UX and durable handoff; Core owns the catalog,
/// price, legality, availability, slot/capacity, commit, recovery, and undo decisions.
/// </summary>
public sealed class Sr5CareerVehicleWorkshopService(
    ICharacterVehicleWorkshopAuthority authority,
    ICharacterSourceDataResolver sourceData,
    ISr5CareerVehicleWorkshopWorkspaceStore workspaces,
    ISr5CareerVehicleWorkshopCheckpointStore checkpoints)
{
    private readonly object _gate = new();

    public static CharacterVehicleWorkshopSelection EmptySelection { get; } = new(
        new CharacterVehicleChassisSourceId(Guid.Empty),
        new CharacterVehicleInstanceId(Guid.Empty),
        string.Empty,
        string.Empty,
        [],
        []);

    public Sr5CareerVehicleWorkshopSnapshot Load(CharacterWorkspaceId workspaceId)
    {
        lock (_gate)
            return LoadLocked(workspaceId);
    }

    public Sr5CareerVehicleWorkshopSnapshot UpdateSelection(
        CharacterWorkspaceId workspaceId,
        CharacterVehicleWorkshopSelection selection)
    {
        ArgumentNullException.ThrowIfNull(selection);
        lock (_gate)
        {
            Sr5CareerVehicleWorkshopSnapshot live = RequireReady(LoadLocked(workspaceId));
            if (live.Checkpoint?.Phase is not (null or Sr5CareerVehicleWorkshopPhase.Editing))
                throw new InvalidOperationException("Resolve or reopen the durable vehicle workshop before editing.");
            return UpdateSelectionLocked(live, selection);
        }
    }

    public Sr5CareerVehicleWorkshopSnapshot UpdateSelection(
        Sr5CareerVehicleWorkshopSnapshot displayed,
        CharacterVehicleWorkshopSelection selection)
    {
        ArgumentNullException.ThrowIfNull(displayed);
        ArgumentNullException.ThrowIfNull(selection);
        lock (_gate)
        {
            Sr5CareerVehicleWorkshopSnapshot Expired() => Sr5CareerVehicleWorkshopSnapshot.Blocked(
                displayed.WorkspaceId, CharacterVehicleWorkshopBlockers.StaleRevision) with
                { Notice = Sr5CareerVehicleWorkshopNotices.ConfirmationExpired };
            if (!displayed.CanEditSelection)
                return Expired();
            var current = ReadSelectionLocked(displayed.WorkspaceId);
            if (current is null)
                return Expired();
            if (!displayed.IsCurrentEditableSelection(current))
                return current with { Notice = Sr5CareerVehicleWorkshopNotices.ConfirmationExpired };
            return UpdateSelectionLocked(current, selection);
        }
    }

    // A delayed tap must never initiate recovery or create, prune or rebind a
    // checkpoint. Only an ordinary page load may perform those transitions.
    internal Sr5CareerVehicleWorkshopSnapshot ReadSelection(CharacterWorkspaceId workspaceId)
    {
        lock (_gate)
            return ReadSelectionLocked(workspaceId) ?? Sr5CareerVehicleWorkshopSnapshot.Blocked(
                workspaceId, CharacterVehicleWorkshopBlockers.StaleRevision);
    }

    private Sr5CareerVehicleWorkshopSnapshot? ReadSelectionLocked(CharacterWorkspaceId workspaceId)
    {
        LiveAuthority live;
        try { live = RequireLiveAuthority(workspaceId); }
        catch (InvalidOperationException) { return null; }
        var saved = checkpoints.Read(workspaceId);
        if (!live.Preparation.Exact
            || saved is not { Phase: Sr5CareerVehicleWorkshopPhase.Editing }
            || !saved.BelongsTo(workspaceId) || !saved.Matches(live.Preparation))
            return null;
        return Snapshot(workspaceId, live.Preparation, saved, string.Empty);
    }

    private Sr5CareerVehicleWorkshopSnapshot UpdateSelectionLocked(
        Sr5CareerVehicleWorkshopSnapshot live, CharacterVehicleWorkshopSelection selection)
    {
        CharacterVehicleWorkshopSelection rebound = RebindSelection(live.Preparation!, selection);
        Sr5CareerVehicleWorkshopCheckpoint editing = EditingCheckpoint(
            live.WorkspaceId, live.Preparation!, rebound);
        checkpoints.Write(editing);
        return Snapshot(live.WorkspaceId, live.Preparation!, editing,
            Sr5CareerVehicleWorkshopNotices.DraftRestored);
    }

    public Sr5CareerVehicleWorkshopSnapshot Review(CharacterWorkspaceId workspaceId)
    {
        lock (_gate)
        {
            Sr5CareerVehicleWorkshopSnapshot live = RequireReady(LoadLocked(workspaceId));
            return ReviewLocked(live);
        }
    }

    public Sr5CareerVehicleWorkshopSnapshot UpdateCustomName(
        Sr5CareerVehicleWorkshopSnapshot displayed, string? customName)
        => ApplyForm(displayed, customName, review: false);

    public Sr5CareerVehicleWorkshopSnapshot Review(
        Sr5CareerVehicleWorkshopSnapshot displayed, string? customName)
        => ApplyForm(displayed, customName, review: true);

    private Sr5CareerVehicleWorkshopSnapshot ApplyForm(
        Sr5CareerVehicleWorkshopSnapshot displayed, string? customName, bool review)
    {
        ArgumentNullException.ThrowIfNull(displayed);
        lock (_gate)
        {
            Sr5CareerVehicleWorkshopSnapshot live = LoadLocked(displayed.WorkspaceId);
            if (!displayed.IsReady || !live.IsReady
                || displayed.Checkpoint is not { Phase: Sr5CareerVehicleWorkshopPhase.Editing } expected
                || live.Checkpoint?.Phase != Sr5CareerVehicleWorkshopPhase.Editing
                || !expected.BelongsTo(live.WorkspaceId)
                || !expected.Matches(live.Preparation!)
                || !Sr5CareerVehicleWorkshopSelections.Equal(displayed.Selection, live.Selection)
                || !string.Equals(displayed.Quote?.QuoteDigest, live.Quote?.QuoteDigest,
                    StringComparison.Ordinal))
                return live with { Notice = Sr5CareerVehicleWorkshopNotices.ConfirmationExpired };

            CharacterVehicleWorkshopSelection selection = live.Selection with
            {
                CustomName = (customName ?? string.Empty).Trim()
            };
            Sr5CareerVehicleWorkshopCheckpoint editing = EditingCheckpoint(
                live.WorkspaceId, live.Preparation!, selection);
            Sr5CareerVehicleWorkshopSnapshot updated = Snapshot(
                live.WorkspaceId, live.Preparation!, editing,
                Sr5CareerVehicleWorkshopNotices.DraftRestored);
            if (review && updated.CanReview)
                return ReviewLocked(updated);
            checkpoints.Write(editing);
            return updated;
        }
    }

    public Sr5CareerVehicleWorkshopSnapshot EditReview(Sr5CareerVehicleWorkshopSnapshot displayed)
    {
        ArgumentNullException.ThrowIfNull(displayed);
        CharacterWorkspaceId id = displayed.WorkspaceId;
        Sr5CareerVehicleWorkshopSnapshot Expired() => Sr5CareerVehicleWorkshopSnapshot.Blocked(
            id, CharacterVehicleWorkshopBlockers.StaleRevision) with
            { Notice = Sr5CareerVehicleWorkshopNotices.ConfirmationExpired };

        lock (_gate)
        {
            // Editing must never recover, replace or discard an in-flight purchase.
            if (!displayed.IsReady || !displayed.CanConfirm
                || displayed.Checkpoint is not { Command: { } expected } shown
                || !shown.BelongsTo(id)
                || checkpoints.Read(id) is not { Phase: Sr5CareerVehicleWorkshopPhase.Reviewed,
                    Command: { } current } saved
                || !saved.BelongsTo(id)
                || !string.Equals(CharacterVehicleWorkshopRules.ComputeCommandDigest(expected),
                    CharacterVehicleWorkshopRules.ComputeCommandDigest(current), StringComparison.Ordinal))
                return Expired();

            LiveAuthority live;
            try { live = RequireLiveAuthority(id); }
            catch (InvalidOperationException) { return Expired(); }
            if (!live.Preparation.Exact || !saved.Matches(live.Preparation))
                return Expired();

            var editing = EditingCheckpoint(id, live.Preparation, saved.Selection);
            var draft = Snapshot(id, live.Preparation, editing, string.Empty);
            if (!draft.CanReview || !saved.HasFreshReview(draft.Quote!))
                return Expired();

            checkpoints.Write(editing);
            return draft;
        }
    }

    private Sr5CareerVehicleWorkshopSnapshot ReviewLocked(Sr5CareerVehicleWorkshopSnapshot live)
    {
        CharacterWorkspaceId workspaceId = live.WorkspaceId;
        if (live.Checkpoint?.Phase is not (null or Sr5CareerVehicleWorkshopPhase.Editing))
            throw new InvalidOperationException("The vehicle workshop is already reviewed or locked.");
        CharacterVehicleWorkshopQuote quote = authority.Quote(live.Preparation!, live.Selection);
        if (!quote.Exact)
            throw new InvalidOperationException(quote.Blockers.FirstOrDefault()
                ?? CharacterVehicleWorkshopBlockers.SourceAuthorityUnavailable);
        CharacterVehicleWorkshopCommitCommand command = NewCommand(
            live.Preparation!, live.Selection, quote);
        var reviewed = new Sr5CareerVehicleWorkshopCheckpoint(
            Sr5CareerVehicleWorkshopSchemas.CheckpointV1,
            workspaceId,
            live.Preparation!.ContentRevision,
            live.Preparation.CharacterDigest,
            live.Preparation.CatalogDigest,
            live.Selection,
            Sr5CareerVehicleWorkshopPhase.Reviewed,
            command,
            null);
        checkpoints.Write(reviewed);
        return Snapshot(workspaceId, live.Preparation, reviewed,
            Sr5CareerVehicleWorkshopNotices.ReviewReady);
    }

    public Sr5CareerVehicleWorkshopSnapshot Confirm(CharacterWorkspaceId workspaceId,
        CharacterVehicleWorkshopCommitCommand? expectedCommand = null)
    {
        lock (_gate)
        {
            Sr5CareerVehicleWorkshopSnapshot live = LoadLocked(workspaceId);
            if (expectedCommand is not null
                && (!live.IsReady || !live.CanConfirm || live.Checkpoint?.Command is not { } currentCommand
                    || !string.Equals(CharacterVehicleWorkshopRules.ComputeCommandDigest(expectedCommand),
                        CharacterVehicleWorkshopRules.ComputeCommandDigest(currentCommand), StringComparison.Ordinal)))
                return live with { Notice = Sr5CareerVehicleWorkshopNotices.ConfirmationExpired };
            live = RequireReady(live);
            if (!live.CanConfirm || live.Checkpoint?.Command is not { } command)
                throw new InvalidOperationException("The reviewed vehicle workshop quote is stale.");

            Sr5CareerVehicleWorkshopCheckpoint applying = live.Checkpoint with
            {
                Phase = Sr5CareerVehicleWorkshopPhase.Applying,
                Receipt = null
            };
            checkpoints.Write(applying);
            LiveAuthority current = RequireLiveAuthority(workspaceId);
            CharacterVehicleWorkshopCommitResult committed = authority.Commit(
                current.Stored.Document.Content,
                current.Stored.ContentRevision,
                current.Catalog,
                command);
            if (committed.Status != CharacterVehicleWorkshopCommitStatus.Committed
                || committed.Receipt is null)
            {
                Sr5CareerVehicleWorkshopCheckpoint reviewed = applying with
                {
                    Phase = Sr5CareerVehicleWorkshopPhase.Reviewed
                };
                checkpoints.Write(reviewed);
                return Snapshot(workspaceId, current.Preparation, reviewed,
                    Sr5CareerVehicleWorkshopNotices.CommitNotApplied, committed.BlockReason);
            }

            applying = applying with { Receipt = committed.Receipt };
            checkpoints.Write(applying);
            _ = workspaces.ReplaceAndCheckpoint(current.Stored, committed.CharacterXml);
            Sr5CareerVehicleWorkshopWorkspaceSnapshot? after = workspaces.Read(workspaceId);
            if (after is not null
                && after.ContentRevision == committed.NewContentRevision
                && after.SavedRevision == after.ContentRevision
                && string.Equals(
                    CharacterVehicleWorkshopRules.ComputeCharacterDigest(after.Document.Content),
                    committed.NewCharacterDigest,
                    StringComparison.Ordinal))
            {
                CharacterVehicleWorkshopCommitResult recovered = authority.Recover(
                    after.Document.Content, after.ContentRevision, current.Catalog, command);
                if (recovered.Status == CharacterVehicleWorkshopCommitStatus.Recovered
                    && recovered.Receipt is not null)
                {
                    return AppliedCheckpoint(after, current.Catalog, applying,
                        recovered.Receipt, Sr5CareerVehicleWorkshopNotices.CommitApplied);
                }
            }
            return RecoveryUnknown(workspaceId, after ?? current.Stored, current.Catalog, applying);
        }
    }

    // A delayed tap must not recover or close a different purchase. Verify the
    // displayed receipt against the saved checkpoint and Core before any write.
    private Sr5CareerVehicleWorkshopCheckpoint? ReadDisplayedPurchaseCheckpoint(
        Sr5CareerVehicleWorkshopSnapshot displayed)
    {
        CharacterWorkspaceId id = displayed.WorkspaceId;
        if (!displayed.IsReady
            || displayed.Checkpoint is not { Phase: Sr5CareerVehicleWorkshopPhase.Applied,
                Command: { } expected, Receipt: { } receipt } shown
            || !shown.BelongsTo(id) || !shown.Matches(displayed.Preparation!)
            || checkpoints.Read(id) is not { Phase: Sr5CareerVehicleWorkshopPhase.Applied,
                Command: { } command } saved
            || !saved.BelongsTo(id) || !saved.Matches(displayed.Preparation!)
            || saved.Receipt != receipt
            || !Sr5CareerVehicleWorkshopSelections.Equal(displayed.Selection, saved.Selection)
            || !Sr5CareerVehicleWorkshopSelections.Equal(command.Selection, saved.Selection)
            || !string.Equals(CharacterVehicleWorkshopRules.ComputeCommandDigest(expected),
                CharacterVehicleWorkshopRules.ComputeCommandDigest(command), StringComparison.Ordinal))
            return null;

        return saved;
    }

    private (LiveAuthority Live, Sr5CareerVehicleWorkshopCheckpoint Saved)? ResolveDisplayedPurchase(
        Sr5CareerVehicleWorkshopSnapshot displayed)
    {
        if (ReadDisplayedPurchaseCheckpoint(displayed) is not { Command: { } command } saved)
            return null;

        LiveAuthority live;
        try { live = RequireLiveAuthority(displayed.WorkspaceId); }
        catch (InvalidOperationException) { return null; }
        if (!live.Preparation.Exact || !saved.Matches(live.Preparation))
            return null;
        CharacterVehicleWorkshopCommitResult recovered = authority.Recover(
            live.Stored.Document.Content, live.Stored.ContentRevision, live.Catalog, command);
        if (recovered.Status != CharacterVehicleWorkshopCommitStatus.Recovered
            || recovered.Receipt != displayed.Checkpoint!.Receipt)
            return null;
        return (live, saved);
    }

    private static Sr5CareerVehicleWorkshopSnapshot ExpiredPurchase(CharacterWorkspaceId id)
        => Sr5CareerVehicleWorkshopSnapshot.Blocked(id, CharacterVehicleWorkshopBlockers.StaleRevision)
            with { Notice = Sr5CareerVehicleWorkshopNotices.ConfirmationExpired };

    // Read-only admission for an explicit presenter reload. Revalidate the exact
    // receipt against the saved bytes through Core; never replay the purchase.
    internal bool IsCurrentAppliedPurchase(Sr5CareerVehicleWorkshopSnapshot displayed)
    {
        lock (_gate)
            return ResolveDisplayedPurchase(displayed with { RequiresPresenterRefresh = false }) is not null;
    }

    // Only retain the result of this operation's successful Confirm. Core has
    // already recovered its receipt from these saved bytes. After an await,
    // check that the durable receipt and bytes are unchanged without resolving
    // the catalog or repeating Prepare/Recover. This is not mutation admission.
    internal bool IsUnchangedConfirmedPurchase(Sr5CareerVehicleWorkshopSnapshot confirmed)
    {
        lock (_gate)
        {
            if (confirmed.Notice != Sr5CareerVehicleWorkshopNotices.CommitApplied
                || ReadDisplayedPurchaseCheckpoint(confirmed) is null
                || workspaces.Read(confirmed.WorkspaceId) is not { } stored
                || stored.WorkspaceId != confirmed.WorkspaceId
                || stored.ContentRevision != confirmed.Preparation!.ContentRevision
                || stored.SavedRevision != stored.ContentRevision)
                return false;
            return string.Equals(CharacterVehicleWorkshopRules.ComputeCharacterDigest(stored.Document.Content),
                confirmed.Preparation.CharacterDigest, StringComparison.Ordinal);
        }
    }

    public Sr5CareerVehicleWorkshopSnapshot Undo(Sr5CareerVehicleWorkshopSnapshot displayed)
    {
        ArgumentNullException.ThrowIfNull(displayed);
        CharacterWorkspaceId workspaceId = displayed.WorkspaceId;
        lock (_gate)
        {
            if (displayed.Checkpoint?.Receipt?.UndoReady != true
                || ResolveDisplayedPurchase(displayed) is not { } purchase)
                return ExpiredPurchase(workspaceId);
            var (current, saved) = purchase;
            var receipt = saved.Receipt!;
            var command = saved.Command!;
            CharacterVehicleWorkshopCommitResult undone = authority.Undo(
                current.Stored.Document.Content,
                current.Stored.ContentRevision,
                current.Catalog,
                new CharacterVehicleWorkshopUndoCommand(receipt));
            if (undone.Status != CharacterVehicleWorkshopCommitStatus.Undone
                || undone.NewContentRevision != checked(current.Stored.ContentRevision + 1)
                || !string.Equals(CharacterVehicleWorkshopRules.ComputeCharacterDigest(undone.CharacterXml),
                    undone.NewCharacterDigest, StringComparison.Ordinal))
                return RecoveryUnknown(workspaceId, current.Stored, current.Catalog, saved);

            // Persist Core's exact target before the character CAS. A restart can prove
            // either saved outcome without repeating Undo or a workspace write.
            Sr5CareerVehicleWorkshopCheckpoint pending = saved with
            {
                Phase = Sr5CareerVehicleWorkshopPhase.Applying,
                PendingUndo = new(
                    workspaceId, current.Stored.ContentRevision, current.Stored.SavedRevision,
                    current.Preparation.CharacterDigest,
                    CharacterVehicleWorkshopRules.ComputeCommandDigest(command),
                    CharacterVehicleWorkshopRules.ComputeReceiptDigest(receipt),
                    undone.NewContentRevision, undone.NewCharacterDigest)
            };
            checkpoints.Write(pending);
            Sr5CareerVehicleWorkshopWorkspaceWriteResult write =
                workspaces.ReplaceAndCheckpoint(current.Stored, undone.CharacterXml);
            Sr5CareerVehicleWorkshopWorkspaceSnapshot? verified = workspaces.Read(workspaceId);
            if (!write.Applied || verified is null
                || verified.WorkspaceId != workspaceId
                || verified.ContentRevision != undone.NewContentRevision
                || verified.SavedRevision != verified.ContentRevision
                || !string.Equals(
                    CharacterVehicleWorkshopRules.ComputeCharacterDigest(verified.Document.Content),
                    undone.NewCharacterDigest,
                    StringComparison.Ordinal))
            {
                return RecoveryUnknown(workspaceId, verified ?? current.Stored,
                    current.Catalog, pending);
            }

            return ResolvePendingUndo(ResolveAuthority(verified), pending);
        }
    }

    public Sr5CareerVehicleWorkshopSnapshot Reopen(Sr5CareerVehicleWorkshopSnapshot displayed)
    {
        ArgumentNullException.ThrowIfNull(displayed);
        CharacterWorkspaceId workspaceId = displayed.WorkspaceId;
        lock (_gate)
        {
            if (ResolveDisplayedPurchase(displayed) is not { } purchase)
                return ExpiredPurchase(workspaceId);
            var preparation = purchase.Live.Preparation;
            Sr5CareerVehicleWorkshopCheckpoint editing = EditingCheckpoint(
                workspaceId, preparation, DefaultSelection(preparation));
            checkpoints.Write(editing);
            return Snapshot(workspaceId, preparation, editing, Sr5CareerVehicleWorkshopNotices.Reopened);
        }
    }

    private Sr5CareerVehicleWorkshopSnapshot LoadLocked(CharacterWorkspaceId workspaceId)
    {
        Sr5CareerVehicleWorkshopWorkspaceSnapshot? stored = workspaces.Read(workspaceId);
        if (stored is null || stored.WorkspaceId != workspaceId)
            return Sr5CareerVehicleWorkshopSnapshot.Blocked(
                workspaceId, CharacterVehicleWorkshopBlockers.SourceAuthorityUnavailable);
        if (stored.ContentRevision != stored.SavedRevision)
            return Sr5CareerVehicleWorkshopSnapshot.Blocked(
                workspaceId, "The vehicle workshop requires one clean saved Career revision.");

        LiveAuthority live;
        try
        {
            live = ResolveAuthority(stored);
        }
        catch (InvalidOperationException exception)
        {
            return Sr5CareerVehicleWorkshopSnapshot.Blocked(workspaceId, exception.Message);
        }

        Sr5CareerVehicleWorkshopCheckpoint? checkpoint = checkpoints.Read(workspaceId);
        if (checkpoint?.PendingUndo is not null
            || checkpoint?.Phase is Sr5CareerVehicleWorkshopPhase.Applying
                or Sr5CareerVehicleWorkshopPhase.RecoveryUnknown
                or Sr5CareerVehicleWorkshopPhase.Applied)
            return ResolvePending(live, checkpoint);
        if (checkpoint is not null && !checkpoint.BelongsTo(workspaceId))
        {
            checkpoints.Clear(workspaceId);
            checkpoint = null;
        }
        if (!live.Preparation.Exact)
        {
            string notice = string.Empty;
            if (checkpoint is not null && !checkpoint.Matches(live.Preparation))
            {
                // A removed source can also make the catalog structurally incomplete.
                // Prune only draft choices; never substitute a chassis or repair authority.
                // Pending commands/receipts were routed to recovery above and stay intact.
                CharacterVehicleWorkshopSelection selection = checkpoint.Selection with
                {
                    Modifications = checkpoint.Selection.Modifications.Where(selected =>
                        live.Preparation.Modifications.Any(candidate => candidate.SourceId == selected.SourceId
                            && candidate.ProjectionStatus == CharacterVehicleWorkshopProjectionStatus.Exact)).ToArray(),
                    WeaponMounts = checkpoint.Selection.WeaponMounts.Select(mount => mount with
                    {
                        Components = (mount.Components ?? []).Where(selected =>
                            live.Preparation.WeaponMountComponents.Any(candidate => candidate.SourceId == selected.SourceId
                                && candidate.ProjectionStatus == CharacterVehicleWorkshopProjectionStatus.Exact)).ToArray()
                    }).ToArray()
                };
                checkpoint = EditingCheckpoint(workspaceId, live.Preparation, selection);
                checkpoints.Write(checkpoint);
                notice = Sr5CareerVehicleWorkshopNotices.ReviewStale;
            }
            return new Sr5CareerVehicleWorkshopSnapshot(
                workspaceId, live.Preparation,
                checkpoint?.Selection ?? DefaultSelection(live.Preparation),
                null, checkpoint, notice, live.Preparation.Blockers);
        }
        if (checkpoint is null)
        {
            // The first form must retain the exact identities that a later callback compares.
            checkpoint = EditingCheckpoint(
                workspaceId, live.Preparation, DefaultSelection(live.Preparation));
            checkpoints.Write(checkpoint);
            return Snapshot(workspaceId, live.Preparation, checkpoint, string.Empty);
        }
        if (!checkpoint.Matches(live.Preparation))
        {
            Sr5CareerVehicleWorkshopCheckpoint rebound = EditingCheckpoint(
                workspaceId, live.Preparation,
                RebindSelection(live.Preparation, checkpoint.Selection));
            checkpoints.Write(rebound);
            return Snapshot(workspaceId, live.Preparation, rebound,
                Sr5CareerVehicleWorkshopNotices.ReviewStale);
        }
        return Snapshot(workspaceId, live.Preparation, checkpoint,
            Sr5CareerVehicleWorkshopNotices.DraftRestored);
    }

    private Sr5CareerVehicleWorkshopSnapshot ResolvePending(
        LiveAuthority live,
        Sr5CareerVehicleWorkshopCheckpoint checkpoint)
    {
        if (checkpoint.PendingUndo is not null)
            return ResolvePendingUndo(live, checkpoint);
        if (checkpoint.Command is { } command)
        {
            CharacterVehicleWorkshopCommitResult recovered = authority.Recover(
                live.Stored.Document.Content,
                live.Stored.ContentRevision,
                live.Catalog,
                command);
            if (recovered.Status == CharacterVehicleWorkshopCommitStatus.Recovered
                && recovered.Receipt is not null)
            {
                return AppliedCheckpoint(live.Stored, live.Catalog, checkpoint,
                    recovered.Receipt, Sr5CareerVehicleWorkshopNotices.CommitRecovered);
            }
            // The exact pre-commit bytes prove that no CAS mutation happened. A reviewed
            // command may be restored without replaying the mutation.
            if (live.Stored.ContentRevision == command.ExpectedContentRevision
                && string.Equals(live.Preparation.CharacterDigest,
                    command.ExpectedCharacterDigest, StringComparison.Ordinal)
                && (string.Equals(live.Preparation.CatalogDigest,
                        command.ExpectedCatalogDigest, StringComparison.Ordinal)
                    || string.Equals(CharacterVehicleWorkshopRules.ComputeLegacySlotCatalogDigest(live.Catalog),
                        command.ExpectedCatalogDigest, StringComparison.Ordinal)
                    || string.Equals(CharacterVehicleWorkshopRules.ComputeLegacyVariantCatalogDigest(live.Catalog),
                        command.ExpectedCatalogDigest, StringComparison.Ordinal)))
            {
                if (!string.Equals(live.Preparation.CatalogDigest, command.ExpectedCatalogDigest, StringComparison.Ordinal))
                {
                    // Exact pre-commit bytes prove no write. The upgraded catalog needs a fresh review,
                    // so do not retain or replay the previous command.
                    Sr5CareerVehicleWorkshopCheckpoint editing = EditingCheckpoint(
                        live.Stored.WorkspaceId, live.Preparation,
                        RebindSelection(live.Preparation, checkpoint.Selection));
                    checkpoints.Write(editing);
                    return Snapshot(live.Stored.WorkspaceId, live.Preparation, editing,
                        Sr5CareerVehicleWorkshopNotices.ReviewStale);
                }
                Sr5CareerVehicleWorkshopCheckpoint reviewed = checkpoint with
                {
                    Phase = Sr5CareerVehicleWorkshopPhase.Reviewed,
                    Receipt = null
                };
                checkpoints.Write(reviewed);
                return Snapshot(live.Stored.WorkspaceId, live.Preparation, reviewed,
                    Sr5CareerVehicleWorkshopNotices.CommitNotApplied);
            }
        }
        return RecoveryUnknown(live.Stored.WorkspaceId, live.Stored, live.Catalog, checkpoint);
    }

    private Sr5CareerVehicleWorkshopSnapshot ResolvePendingUndo(
        LiveAuthority live,
        Sr5CareerVehicleWorkshopCheckpoint checkpoint)
    {
        CharacterWorkspaceId workspaceId = live.Stored.WorkspaceId;
        if (!checkpoint.BelongsTo(workspaceId))
        {
            // Preserve malformed/misfiled evidence verbatim. It cannot authorize a
            // draft or be normalized into evidence for a different saved operation.
            return new(workspaceId, live.Preparation, EmptySelection, null,
                checkpoint with { Phase = Sr5CareerVehicleWorkshopPhase.RecoveryUnknown },
                Sr5CareerVehicleWorkshopNotices.RecoveryUnknown,
                [CharacterVehicleWorkshopBlockers.SourceAuthorityUnavailable]);
        }
        if (checkpoint.PendingUndo is not { } pending
            || checkpoint.Command is not { } command
            || checkpoint.Receipt is not { } receipt
            || pending.WorkspaceId != workspaceId
            || pending.ExpectedContentRevision < 0
            || pending.ExpectedContentRevision != checkpoint.BoundContentRevision
            || pending.ExpectedSavedRevision != pending.ExpectedContentRevision
            || pending.ExpectedContentRevision == long.MaxValue
            || pending.NewContentRevision != pending.ExpectedContentRevision + 1
            || string.IsNullOrWhiteSpace(pending.ExpectedCharacterDigest)
            || !string.Equals(pending.ExpectedCharacterDigest, checkpoint.BoundCharacterDigest, StringComparison.Ordinal)
            || string.IsNullOrWhiteSpace(pending.NewCharacterDigest)
            || !Sr5CareerVehicleWorkshopSelections.Equal(command.Selection, checkpoint.Selection)
            || !string.Equals(pending.CommandDigest,
                CharacterVehicleWorkshopRules.ComputeCommandDigest(command), StringComparison.Ordinal)
            || !string.Equals(pending.ReceiptDigest, receipt.ReceiptDigest, StringComparison.Ordinal)
            || !string.Equals(pending.ReceiptDigest,
                CharacterVehicleWorkshopRules.ComputeReceiptDigest(receipt), StringComparison.Ordinal))
            return RecoveryUnknown(workspaceId, live.Stored, live.Catalog, checkpoint);

        string savedDigest = CharacterVehicleWorkshopRules.ComputeCharacterDigest(live.Stored.Document.Content);
        if (live.Stored.ContentRevision == pending.NewContentRevision
            && live.Stored.SavedRevision == pending.NewContentRevision
            && string.Equals(savedDigest, pending.NewCharacterDigest, StringComparison.Ordinal))
        {
            Sr5CareerVehicleWorkshopCheckpoint editing = EditingCheckpoint(
                workspaceId, live.Preparation, RebindSelection(live.Preparation, checkpoint.Selection));
            checkpoints.Write(editing);
            return Snapshot(workspaceId, live.Preparation, editing,
                Sr5CareerVehicleWorkshopNotices.UndoApplied);
        }
        if (live.Stored.ContentRevision == pending.ExpectedContentRevision
            && live.Stored.SavedRevision == pending.ExpectedSavedRevision
            && string.Equals(savedDigest, pending.ExpectedCharacterDigest, StringComparison.Ordinal))
        {
            CharacterVehicleWorkshopCommitResult recovered = authority.Recover(
                live.Stored.Document.Content, live.Stored.ContentRevision, live.Catalog, command);
            if (recovered.Status == CharacterVehicleWorkshopCommitStatus.Recovered
                && recovered.Receipt is { } recoveredReceipt)
                return AppliedCheckpoint(live.Stored, live.Catalog, checkpoint with { PendingUndo = null },
                    recoveredReceipt, Sr5CareerVehicleWorkshopNotices.CommitRecovered);
        }
        return RecoveryUnknown(workspaceId, live.Stored, live.Catalog, checkpoint);
    }

    private LiveAuthority RequireLiveAuthority(CharacterWorkspaceId workspaceId)
    {
        Sr5CareerVehicleWorkshopWorkspaceSnapshot stored = workspaces.Read(workspaceId)
            ?? throw new InvalidOperationException(CharacterVehicleWorkshopBlockers.SourceAuthorityUnavailable);
        if (stored.WorkspaceId != workspaceId)
            throw new InvalidOperationException(CharacterVehicleWorkshopBlockers.SourceAuthorityUnavailable);
        if (stored.ContentRevision != stored.SavedRevision)
            throw new InvalidOperationException("The vehicle workshop requires one clean saved Career revision.");
        return ResolveAuthority(stored);
    }

    private LiveAuthority ResolveAuthority(Sr5CareerVehicleWorkshopWorkspaceSnapshot stored)
    {
        ICharacterSourceDataContext context = sourceData.TryCreateContext(stored.Document.Content)
            ?? throw new InvalidOperationException(CharacterVehicleWorkshopBlockers.SourceAuthorityUnavailable);
        if (!context.TryResolveVehicleWorkshopCatalog(out CharacterVehicleWorkshopCatalog catalog))
            throw new InvalidOperationException(CharacterVehicleWorkshopBlockers.SourceAuthorityUnavailable);
        CharacterVehicleWorkshopPreparation preparation = authority.Prepare(
            stored.Document.Content, stored.ContentRevision, catalog);
        return new LiveAuthority(stored, catalog, preparation);
    }

    private Sr5CareerVehicleWorkshopSnapshot AppliedCheckpoint(
        Sr5CareerVehicleWorkshopWorkspaceSnapshot stored,
        CharacterVehicleWorkshopCatalog catalog,
        Sr5CareerVehicleWorkshopCheckpoint checkpoint,
        CharacterVehicleWorkshopCommitReceipt receipt,
        string notice)
    {
        CharacterVehicleWorkshopPreparation preparation = authority.Prepare(
            stored.Document.Content, stored.ContentRevision, catalog);
        Sr5CareerVehicleWorkshopCheckpoint applied = checkpoint with
        {
            BoundContentRevision = preparation.ContentRevision,
            BoundCharacterDigest = preparation.CharacterDigest,
            BoundCatalogDigest = preparation.CatalogDigest,
            Phase = Sr5CareerVehicleWorkshopPhase.Applied,
            Receipt = receipt
        };
        checkpoints.Write(applied);
        return Snapshot(stored.WorkspaceId, preparation, applied, notice);
    }

    private Sr5CareerVehicleWorkshopSnapshot RecoveryUnknown(
        CharacterWorkspaceId workspaceId,
        Sr5CareerVehicleWorkshopWorkspaceSnapshot stored,
        CharacterVehicleWorkshopCatalog catalog,
        Sr5CareerVehicleWorkshopCheckpoint checkpoint)
    {
        CharacterVehicleWorkshopPreparation preparation = authority.Prepare(
            stored.Document.Content, stored.ContentRevision, catalog);
        Sr5CareerVehicleWorkshopCheckpoint unknown = checkpoint with
        {
            Phase = Sr5CareerVehicleWorkshopPhase.RecoveryUnknown
        };
        checkpoints.Write(unknown);
        return Snapshot(workspaceId, preparation, unknown,
            Sr5CareerVehicleWorkshopNotices.RecoveryUnknown);
    }

    private Sr5CareerVehicleWorkshopSnapshot Snapshot(
        CharacterWorkspaceId workspaceId,
        CharacterVehicleWorkshopPreparation preparation,
        Sr5CareerVehicleWorkshopCheckpoint? checkpoint,
        string notice,
        string extraBlocker = "",
        CharacterVehicleWorkshopSelection? selection = null)
    {
        CharacterVehicleWorkshopSelection selected = selection
            ?? checkpoint?.Selection
            ?? DefaultSelection(preparation);
        CharacterVehicleWorkshopQuote quote = authority.Quote(preparation, selected);
        string[] blockers = preparation.Blockers
            .Concat(string.IsNullOrWhiteSpace(extraBlocker) ? [] : [extraBlocker])
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        return new Sr5CareerVehicleWorkshopSnapshot(
            workspaceId, preparation, selected, quote, checkpoint, notice, blockers);
    }

    private static Sr5CareerVehicleWorkshopSnapshot RequireReady(
        Sr5CareerVehicleWorkshopSnapshot snapshot)
    {
        if (!snapshot.IsReady)
            throw new InvalidOperationException(snapshot.Blockers.FirstOrDefault()
                ?? CharacterVehicleWorkshopBlockers.SourceAuthorityUnavailable);
        return snapshot;
    }

    private static Sr5CareerVehicleWorkshopCheckpoint EditingCheckpoint(
        CharacterWorkspaceId workspaceId,
        CharacterVehicleWorkshopPreparation preparation,
        CharacterVehicleWorkshopSelection selection)
        => new(
            Sr5CareerVehicleWorkshopSchemas.CheckpointV1,
            workspaceId,
            preparation.ContentRevision,
            preparation.CharacterDigest,
            preparation.CatalogDigest,
            selection,
            Sr5CareerVehicleWorkshopPhase.Editing,
            null,
            null);

    private static CharacterVehicleWorkshopCommitCommand NewCommand(
        CharacterVehicleWorkshopPreparation preparation,
        CharacterVehicleWorkshopSelection selection,
        CharacterVehicleWorkshopQuote quote)
        => new(
            preparation.ContentRevision,
            preparation.CharacterDigest,
            preparation.CatalogDigest,
            quote.QuoteDigest,
            $"android-vehicle-workshop:{Guid.NewGuid():N}",
            Guid.NewGuid(),
            DateTimeOffset.UtcNow,
            selection);

    private static CharacterVehicleWorkshopSelection DefaultSelection(
        CharacterVehicleWorkshopPreparation preparation)
    {
        CharacterVehicleWorkshopChassisEntry? chassis = preparation.Chassis.FirstOrDefault(static candidate =>
            candidate.ProjectionStatus == CharacterVehicleWorkshopProjectionStatus.Exact);
        return chassis is null
            ? EmptySelection
            : new CharacterVehicleWorkshopSelection(
                chassis.SourceId,
                new CharacterVehicleInstanceId(Guid.NewGuid()),
                string.Empty,
                chassis.Posture == CharacterVehicleChassisPosture.GmApprovedCustom
                    ? chassis.GmAuthorityDigest
                    : string.Empty,
                [],
                []);
    }

    private static CharacterVehicleWorkshopSelection RebindSelection(
        CharacterVehicleWorkshopPreparation preparation,
        CharacterVehicleWorkshopSelection selection)
    {
        CharacterVehicleWorkshopChassisEntry? chassis = preparation.Chassis.SingleOrDefault(candidate =>
            candidate.SourceId == selection.ChassisSourceId
            && candidate.ProjectionStatus == CharacterVehicleWorkshopProjectionStatus.Exact);
        chassis ??= preparation.Chassis.FirstOrDefault(static candidate =>
            candidate.ProjectionStatus == CharacterVehicleWorkshopProjectionStatus.Exact);
        if (chassis is null)
            return EmptySelection;

        CharacterVehicleWorkshopModificationSelection[] modifications =
            (selection.Modifications ?? [])
            .Where(selected => preparation.Modifications.Any(candidate =>
                candidate.SourceId == selected.SourceId
                && candidate.ProjectionStatus == CharacterVehicleWorkshopProjectionStatus.Exact
                && selected.Rating >= candidate.MinimumRating
                && selected.Rating <= candidate.MaximumRating
                && (candidate.AllowedChassis.Count == 0
                    || candidate.AllowedChassis.Contains(chassis.SourceId))))
            .Select(selected => selected.InstanceId.Value == Guid.Empty
                ? selected with { InstanceId = new CharacterVehicleModificationInstanceId(Guid.NewGuid()) }
                : selected)
            .ToArray();
        CharacterVehicleWeaponMountSelection[] weaponMounts = (selection.WeaponMounts ?? [])
            .Select(mount => RebindWeaponMount(preparation, chassis, mount))
            .ToArray();
        return selection with
        {
            ChassisSourceId = chassis.SourceId,
            NewVehicleInstanceId = selection.NewVehicleInstanceId.Value == Guid.Empty
                ? new CharacterVehicleInstanceId(Guid.NewGuid())
                : selection.NewVehicleInstanceId,
            CustomName = (selection.CustomName ?? string.Empty).Trim(),
            GmAuthorityDigest = chassis.Posture == CharacterVehicleChassisPosture.GmApprovedCustom
                ? chassis.GmAuthorityDigest
                : string.Empty,
            Modifications = modifications,
            WeaponMounts = weaponMounts
        };
    }

    private static CharacterVehicleWeaponMountSelection RebindWeaponMount(
        CharacterVehicleWorkshopPreparation preparation,
        CharacterVehicleWorkshopChassisEntry chassis,
        CharacterVehicleWeaponMountSelection mount)
    {
        CharacterVehicleWeaponMountComponentSelection[] components = (mount.Components ?? [])
            .Where(selected => preparation.WeaponMountComponents.Any(candidate =>
                candidate.SourceId == selected.SourceId
                && candidate.ProjectionStatus == CharacterVehicleWorkshopProjectionStatus.Exact
                && (candidate.AllowedChassis.Count == 0
                    || candidate.AllowedChassis.Contains(chassis.SourceId))))
            .Select(selected => selected.InstanceId.Value == Guid.Empty
                ? selected with
                {
                    InstanceId = new CharacterVehicleWeaponMountComponentInstanceId(Guid.NewGuid())
                }
                : selected)
            .ToArray();
        return mount with
        {
            InstanceId = mount.InstanceId.Value == Guid.Empty
                ? new CharacterVehicleWeaponMountInstanceId(Guid.NewGuid())
                : mount.InstanceId,
            Components = components
        };
    }

    private sealed record LiveAuthority(
        Sr5CareerVehicleWorkshopWorkspaceSnapshot Stored,
        CharacterVehicleWorkshopCatalog Catalog,
        CharacterVehicleWorkshopPreparation Preparation);
}
