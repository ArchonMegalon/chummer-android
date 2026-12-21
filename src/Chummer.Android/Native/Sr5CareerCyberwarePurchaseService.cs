using Chummer.Application.Characters;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;
using System.Xml;
using System.Xml.Linq;

namespace Chummer.Android.Native;

/// <summary>
/// Restart-safe Android orchestration for Core's bounded Career Cyberware
/// purchase authority. Gear purchase, Bioware, descendants, generated rows,
/// prompts, mounts, and modular cyberlimbs deliberately receive no mutation
/// seam here.
/// </summary>
public sealed class Sr5CareerCyberwarePurchaseService(
    ICharacterCyberwarePurchaseAuthority authority,
    ISr5CareerCyberwareWorkspaceStore workspaces,
    ISr5CareerCyberwarePurchaseCheckpointStore checkpoints)
{
    private readonly object _gate = new();

    public static CharacterCyberwarePurchaseSelection EmptySelection { get; } = new(
        new CharacterCyberwareSourceId(Guid.Empty),
        new CharacterCyberwareGradeId(Guid.Empty),
        Rating: 0,
        EssenceDiscountPercent: 0,
        BlackMarketDiscount: false,
        MarkupPercent: 0m,
        FreeCost: false);

    public Sr5CareerCyberwarePurchaseSnapshot Load(CharacterWorkspaceId workspaceId)
    {
        lock (_gate)
        {
            return LoadLocked(workspaceId);
        }
    }

    // Three separate steps: capture on the admitted owner thread, pure Core
    // preparation on a worker, and checkpoint reconciliation only after the
    // caller has reacquired that exact owner and page/revision authority.
    internal Sr5CareerCyberwareWorkspaceSnapshot? CaptureLoad(CharacterWorkspaceId workspaceId)
    {
        lock (_gate) return workspaces.Read(workspaceId);
    }

    internal CharacterCyberwarePurchasePreparation PrepareLoad(Sr5CareerCyberwareWorkspaceSnapshot captured)
        => authority.Prepare(captured.Document.Content, captured.ContentRevision);

    internal Sr5CareerCyberwarePurchaseSnapshot CompleteLoad(
        Sr5CareerCyberwareWorkspaceSnapshot captured, CharacterCyberwarePurchasePreparation preparation)
    {
        lock (_gate)
        {
            var current = workspaces.Read(captured.WorkspaceId);
            if (current is null || preparation.ContentRevision != captured.ContentRevision
                || current.WorkspaceId != captured.WorkspaceId
                || current.WorkspaceIncarnationId != captured.WorkspaceIncarnationId
                || current.ContentRevision != captured.ContentRevision
                || current.SavedRevision != captured.SavedRevision
                || current.ContentRevision != current.SavedRevision
                || current.Document.Content != captured.Document.Content)
                return Sr5CareerCyberwarePurchaseSnapshot.Blocked(captured.WorkspaceId,
                    CharacterCyberwarePurchaseBlockers.StaleRevision);
            return CompleteLoadLocked(current, preparation);
        }
    }

    public Sr5CareerCyberwarePurchaseSnapshot UpdateSelection(
        CharacterWorkspaceId workspaceId,
        CharacterCyberwarePurchaseSelection selection)
        => UpdateSelection(workspaceId, selection, expected: null);

    public Sr5CareerCyberwarePurchaseSnapshot UpdateSelection(
        Sr5CareerCyberwarePurchaseSnapshot expected,
        CharacterCyberwarePurchaseSelection selection)
        => UpdateSelection(expected.WorkspaceId, selection, expected);

    private Sr5CareerCyberwarePurchaseSnapshot UpdateSelection(
        CharacterWorkspaceId workspaceId,
        CharacterCyberwarePurchaseSelection selection,
        Sr5CareerCyberwarePurchaseSnapshot? expected)
    {
        ArgumentNullException.ThrowIfNull(selection);
        lock (_gate)
        {
            Sr5CareerCyberwarePurchaseSnapshot live = RequireReady(LoadLocked(workspaceId));
            // A selector belongs to the catalog and draft actually shown. Check
            // inside the same gate as the write, not just when the page opens.
            if (expected is not null
                && (!expected.IsReady
                    || expected.Preparation!.ContentRevision != live.Preparation!.ContentRevision
                    || expected.Preparation.CharacterDigest != live.Preparation.CharacterDigest
                    || expected.Preparation.CatalogDigest != live.Preparation.CatalogDigest
                    || expected.Selection != live.Selection
                    || expected.Checkpoint?.Phase != live.Checkpoint?.Phase))
            {
                throw new InvalidOperationException(
                    "The Cyberware selection changed. Open the selector again.");
            }
            if (live.Checkpoint?.Phase is Sr5CareerCyberwarePurchasePhase.Applying
                    or Sr5CareerCyberwarePurchasePhase.Applied
                    or Sr5CareerCyberwarePurchasePhase.RecoveryUnknown)
            {
                throw new InvalidOperationException(
                    "Resolve or explicitly reopen the durable Cyberware purchase before editing.");
            }
            // Explicit input must be admitted as entered. Rebinding on a
            // changed catalog may clamp a saved draft, never a user's input.
            if (!Sr5CareerCyberwarePurchaseSelectionModel.IsAdmitted(live.Preparation!, selection))
                throw new InvalidOperationException("The selected Cyberware source, grade or rating is unavailable.");
            CharacterCyberwarePurchaseSelection rebound = RebindSelection(
                live.Preparation!,
                selection);
            Sr5CareerCyberwarePurchaseCheckpoint editing = EditingCheckpoint(
                workspaceId,
                live.Preparation!,
                rebound);
            checkpoints.Write(editing);
            return Snapshot(
                workspaceId,
                live.Preparation!,
                editing,
                Sr5CareerCyberwarePurchaseNotices.DraftUpdated);
        }
    }

    public Sr5CareerCyberwarePurchaseSnapshot Review(CharacterWorkspaceId workspaceId)
    {
        lock (_gate)
        {
            Sr5CareerCyberwarePurchaseSnapshot live = RequireReady(LoadLocked(workspaceId));
            if (!live.CanReview)
                throw new InvalidOperationException("The Cyberware preview is stale. Update the exact quote before review.");
            CharacterCyberwarePurchasePreparation preparation = live.Preparation!;
            CharacterCyberwarePurchaseQuote quote = authority.Quote(preparation, live.Selection);
            if (quote != live.Quote)
                throw new InvalidOperationException("The Cyberware quote changed before review.");

            CharacterCyberwareInstanceId instanceId = NewDistinctInstanceId(live.Selection);
            Guid expenseId = NewDistinctExpenseId(live.Selection, instanceId);
            var command = new CharacterCyberwarePurchaseCommand(
                preparation.ContentRevision,
                preparation.CharacterDigest,
                preparation.CatalogDigest,
                quote.QuoteDigest,
                live.Selection,
                instanceId,
                expenseId,
                DateTimeOffset.UtcNow);
            var reviewed = new Sr5CareerCyberwarePurchaseCheckpoint(
                Sr5CareerCyberwarePurchaseSchemas.CheckpointV1,
                workspaceId,
                preparation.ContentRevision,
                preparation.CharacterDigest,
                preparation.CatalogDigest,
                live.Selection,
                Sr5CareerCyberwarePurchasePhase.Reviewed,
                command,
                Receipt: null);
            checkpoints.Write(reviewed);
            return Snapshot(
                workspaceId,
                preparation,
                reviewed,
                Sr5CareerCyberwarePurchaseNotices.ReviewReady);
        }
    }

    public Sr5CareerCyberwarePurchaseSnapshot Confirm(CharacterWorkspaceId workspaceId)
    {
        lock (_gate)
        {
            Sr5CareerCyberwarePurchaseSnapshot live = RequireReady(LoadLocked(workspaceId));
            if (!live.CanConfirm || live.Checkpoint?.Command is not { } command)
                throw new InvalidOperationException("The reviewed Cyberware purchase is stale.");

            Sr5CareerCyberwarePurchaseCheckpoint applying = live.Checkpoint with
            {
                Phase = Sr5CareerCyberwarePurchasePhase.Applying,
                Receipt = null
            };
            checkpoints.Write(applying);
            Sr5CareerCyberwareWorkspaceSnapshot current = RequireCleanWorkspace(workspaceId);
            CharacterCyberwarePurchaseCommitResult committed = authority.Commit(
                current.Document.Content,
                current.ContentRevision,
                command);
            if (!committed.Committed || committed.UndoReceipt is null)
            {
                Sr5CareerCyberwarePurchaseCheckpoint reviewed = applying with
                {
                    Phase = Sr5CareerCyberwarePurchasePhase.Reviewed
                };
                checkpoints.Write(reviewed);
                CharacterCyberwarePurchasePreparation latest = authority.Prepare(
                    current.Document.Content,
                    current.ContentRevision);
                return Snapshot(
                    workspaceId,
                    latest,
                    reviewed,
                    Sr5CareerCyberwarePurchaseNotices.CommitNotApplied,
                    committed.BlockReason);
            }

            // Persist the Core receipt before crossing the external CAS boundary.
            // This makes a post-write process death recoverable without replay.
            applying = applying with
            {
                Receipt = committed.UndoReceipt,
                WorkspaceIncarnationId = current.WorkspaceIncarnationId
            };
            checkpoints.Write(applying);
            _ = workspaces.ReplaceAndCheckpoint(current, committed.CharacterXml);
            Sr5CareerCyberwareWorkspaceSnapshot? after = workspaces.Read(workspaceId);
            if (after is not null && ReceiptProvesApplied(after, committed.UndoReceipt))
            {
                return AppliedCheckpoint(
                    after,
                    applying,
                    committed.UndoReceipt,
                    Sr5CareerCyberwarePurchaseNotices.CommitApplied);
            }

            Sr5CareerCyberwarePurchaseCheckpoint unknown = applying with
            {
                Phase = Sr5CareerCyberwarePurchasePhase.RecoveryUnknown
            };
            checkpoints.Write(unknown);
            CharacterCyberwarePurchasePreparation unresolvedPreparation = after is null
                ? authority.Prepare(current.Document.Content, current.ContentRevision)
                : authority.Prepare(after.Document.Content, after.ContentRevision);
            return Snapshot(
                workspaceId,
                unresolvedPreparation,
                unknown,
                Sr5CareerCyberwarePurchaseNotices.RecoveryUnknown);
        }
    }

    public Sr5CareerCyberwarePurchaseSnapshot Undo(CharacterWorkspaceId workspaceId)
    {
        lock (_gate)
        {
            Sr5CareerCyberwarePurchaseSnapshot live = LoadLocked(workspaceId);
            if (live.IsUndoExpired)
                throw new InvalidOperationException("A later saved change ended Undo for this Cyberware purchase.");
            if (!live.HasAppliedReceipt || live.Checkpoint?.Receipt is not { } receipt)
                throw new InvalidOperationException("No exact Cyberware purchase receipt is available to undo.");
            Sr5CareerCyberwareWorkspaceSnapshot current = RequireCleanWorkspace(workspaceId);
            CharacterCyberwarePurchaseCommitResult undone = authority.Undo(
                current.Document.Content,
                current.ContentRevision,
                new CharacterCyberwarePurchaseUndoCommand(receipt));
            if (!undone.Committed
                || undone.NewContentRevision != checked(current.ContentRevision + 1))
            {
                return RecoveryUnknown(live, undone.BlockReason);
            }

            Sr5CareerCyberwareWorkspaceWriteResult write =
                workspaces.ReplaceAndCheckpoint(current, undone.CharacterXml);
            Sr5CareerCyberwareWorkspaceSnapshot? verified = workspaces.Read(workspaceId);
            bool exact = write.Applied
                && verified is not null
                && verified.ContentRevision == undone.NewContentRevision
                && verified.SavedRevision == verified.ContentRevision
                && string.Equals(
                    CharacterCyberwarePurchaseRules.ComputeCharacterDigest(verified.Document.Content),
                    undone.NewCharacterDigest,
                    StringComparison.Ordinal);
            if (!exact)
                return RecoveryUnknown(live, write.Error);

            CharacterCyberwarePurchasePreparation rebound = authority.Prepare(
                verified!.Document.Content,
                verified.ContentRevision);
            Sr5CareerCyberwarePurchaseCheckpoint editing = EditingCheckpoint(
                workspaceId,
                rebound,
                RebindSelection(rebound, live.Selection));
            checkpoints.Write(editing);
            return Snapshot(
                workspaceId,
                rebound,
                editing,
                Sr5CareerCyberwarePurchaseNotices.UndoApplied);
        }
    }

    public Sr5CareerCyberwarePurchaseSnapshot Reopen(CharacterWorkspaceId workspaceId)
    {
        lock (_gate)
        {
            Sr5CareerCyberwarePurchaseSnapshot live = LoadLocked(workspaceId);
            if (live.IsRecoveryUnknown)
                throw new InvalidOperationException(
                    "An unknown Cyberware purchase outcome cannot be discarded or replayed on this phone.");
            Sr5CareerCyberwarePurchaseSnapshot ready = RequireReady(live);
            if (!ready.CanReopen)
                throw new InvalidOperationException("Only a verified Cyberware purchase receipt can be closed.");
            Sr5CareerCyberwarePurchaseCheckpoint editing = EditingCheckpoint(
                workspaceId,
                ready.Preparation!,
                RebindSelection(ready.Preparation!, ready.Selection));
            checkpoints.Write(editing);
            return Snapshot(
                workspaceId,
                ready.Preparation!,
                editing,
                Sr5CareerCyberwarePurchaseNotices.Reopened);
        }
    }

    private Sr5CareerCyberwarePurchaseSnapshot LoadLocked(CharacterWorkspaceId workspaceId)
    {
        Sr5CareerCyberwareWorkspaceSnapshot? stored = workspaces.Read(workspaceId);
        if (stored is null || stored.WorkspaceId != workspaceId)
            return Sr5CareerCyberwarePurchaseSnapshot.Blocked(
                workspaceId,
                CharacterCyberwarePurchaseBlockers.SourceAuthorityUnavailable);
        if (stored.ContentRevision != stored.SavedRevision)
            return Sr5CareerCyberwarePurchaseSnapshot.Blocked(
                workspaceId,
                "The Cyberware purchase lane requires one clean saved Career revision.");

        CharacterCyberwarePurchasePreparation preparation = authority.Prepare(
            stored.Document.Content,
            stored.ContentRevision);
        return CompleteLoadLocked(stored, preparation);
    }

    private Sr5CareerCyberwarePurchaseSnapshot CompleteLoadLocked(
        Sr5CareerCyberwareWorkspaceSnapshot stored, CharacterCyberwarePurchasePreparation preparation)
    {
        CharacterWorkspaceId workspaceId = stored.WorkspaceId;
        Sr5CareerCyberwarePurchaseCheckpoint? checkpoint = checkpoints.Read(workspaceId);
        if (checkpoint is not null && !checkpoint.BelongsTo(workspaceId))
        {
            // Do not clear, rebind or write a malformed/foreign durable record.
            return Snapshot(workspaceId, preparation,
                checkpoint with { Phase = Sr5CareerCyberwarePurchasePhase.RecoveryUnknown },
                Sr5CareerCyberwarePurchaseNotices.RecoveryUnknown);
        }
        if (checkpoint?.Phase is Sr5CareerCyberwarePurchasePhase.Applying
                or Sr5CareerCyberwarePurchasePhase.Applied
                or Sr5CareerCyberwarePurchasePhase.RecoveryUnknown)
        {
            return ResolveLocked(stored, preparation, checkpoint);
        }
        if (!preparation.Exact)
        {
            return new Sr5CareerCyberwarePurchaseSnapshot(
                workspaceId,
                preparation,
                checkpoint?.Selection ?? DefaultSelection(preparation),
                null,
                checkpoint,
                string.Empty,
                preparation.Blockers);
        }
        if (checkpoint is null)
        {
            return Snapshot(
                workspaceId,
                preparation,
                checkpoint: null,
                notice: string.Empty,
                selection: DefaultSelection(preparation));
        }
        if (!checkpoint.Matches(preparation))
        {
            Sr5CareerCyberwarePurchaseCheckpoint rebound = EditingCheckpoint(
                workspaceId,
                preparation,
                RebindSelection(preparation, checkpoint.Selection));
            checkpoints.Write(rebound);
            return Snapshot(
                workspaceId,
                preparation,
                rebound,
                Sr5CareerCyberwarePurchaseNotices.ReviewStale);
        }
        return Snapshot(
            workspaceId,
            preparation,
            checkpoint,
            Sr5CareerCyberwarePurchaseNotices.DraftRestored);
    }

    private Sr5CareerCyberwarePurchaseSnapshot ResolveLocked(
        Sr5CareerCyberwareWorkspaceSnapshot stored,
        CharacterCyberwarePurchasePreparation preparation,
        Sr5CareerCyberwarePurchaseCheckpoint checkpoint)
    {
        CharacterCyberwarePurchaseUndoReceipt? receipt = checkpoint.Receipt;
        bool attributable = receipt is not null && ReceiptMatchesCommand(checkpoint, receipt);
        bool completedIdentity = attributable && checkpoint.Phase == Sr5CareerCyberwarePurchasePhase.Applied
            && checkpoint.BoundContentRevision == receipt!.ContentRevision
            && checkpoint.BoundCharacterDigest == receipt.CharacterDigest;
        bool completed = completedIdentity && checkpoint.BoundCatalogDigest == receipt!.CatalogDigest;
        // Older Android loads recorded the current catalog after Core verified a
        // legacy receipt. Accept only that exact binding for re-verification;
        // it cannot authorize later-save expiry until Core has normalized it.
        bool legacyBinding = completedIdentity && receipt!.Selection.Rating == 0
            && preparation.Exact && checkpoint.BoundCatalogDigest == preparation.CatalogDigest;
        if (completed && CanExpireUndo(stored, preparation, checkpoint, receipt!, out var historicalQuote))
        {
            // Completion was already verified before this later ordinary save.
            // Retain the original receipt/binding, never project or rebind Undo.
            var expired = checkpoint with { UndoExpired = true };
            if (expired != checkpoint) checkpoints.Write(expired);
            return Snapshot(stored.WorkspaceId, preparation, expired,
                Sr5CareerCyberwarePurchaseNotices.UndoExpired) with
            {
                ReceiptInstalledEssence = ReceiptInstalledEssence(stored, preparation, expired, historicalQuote)
            };
        }

        if (attributable && !checkpoint.UndoExpired
            && (checkpoint.Phase != Sr5CareerCyberwarePurchasePhase.Applied || completed || legacyBinding)
            && (checkpoint.WorkspaceIncarnationId is null
                || checkpoint.WorkspaceIncarnationId == stored.WorkspaceIncarnationId)
            && ReceiptProvesApplied(stored, receipt!))
        {
            return AppliedCheckpoint(
                stored,
                checkpoint,
                receipt!,
                checkpoint.Phase == Sr5CareerCyberwarePurchasePhase.Applied
                    ? Sr5CareerCyberwarePurchaseNotices.DraftRestored
                    : Sr5CareerCyberwarePurchaseNotices.CommitRecovered,
                preparation);
        }

        CharacterCyberwarePurchaseCommand? command = checkpoint.Command;
        if (checkpoint.Phase != Sr5CareerCyberwarePurchasePhase.Applied
            && !checkpoint.UndoExpired
            && (receipt is null || attributable)
            && command is not null && command.Selection is not null
            && checkpoint.Selection == command.Selection
            && checkpoint.BoundContentRevision == command.ExpectedContentRevision
            && checkpoint.BoundCharacterDigest == command.ExpectedCharacterDigest
            && checkpoint.BoundCatalogDigest == command.ExpectedCatalogDigest
            && (checkpoint.WorkspaceIncarnationId is null
                || checkpoint.WorkspaceIncarnationId == stored.WorkspaceIncarnationId)
            && preparation.Exact
            && stored.ContentRevision == command.ExpectedContentRevision
            && string.Equals(preparation.CharacterDigest, command.ExpectedCharacterDigest, StringComparison.Ordinal)
            && string.Equals(preparation.CatalogDigest, command.ExpectedCatalogDigest, StringComparison.Ordinal))
        {
            CharacterCyberwarePurchaseQuote quote = authority.Quote(preparation, command.Selection);
            if (quote.Exact
                && string.Equals(quote.QuoteDigest, command.ExpectedQuoteDigest, StringComparison.Ordinal))
            {
                Sr5CareerCyberwarePurchaseCheckpoint reviewed = checkpoint with
                {
                    BoundContentRevision = preparation.ContentRevision,
                    BoundCharacterDigest = preparation.CharacterDigest,
                    BoundCatalogDigest = preparation.CatalogDigest,
                    Selection = command.Selection,
                    Phase = Sr5CareerCyberwarePurchasePhase.Reviewed,
                    Receipt = null
                };
                checkpoints.Write(reviewed);
                return Snapshot(
                    checkpoint.WorkspaceId,
                    preparation,
                    reviewed,
                    Sr5CareerCyberwarePurchaseNotices.CommitNotApplied);
            }
        }

        Sr5CareerCyberwarePurchaseCheckpoint unknown = checkpoint with
        {
            Phase = Sr5CareerCyberwarePurchasePhase.RecoveryUnknown
        };
        // A later unsupported or divergent document does not erase the earlier
        // verified completion. Keep its evidence for a subsequent exact read.
        if (checkpoint.Phase != Sr5CareerCyberwarePurchasePhase.Applied && unknown != checkpoint)
            checkpoints.Write(unknown);
        return Snapshot(
            checkpoint.WorkspaceId,
            preparation,
            unknown,
            Sr5CareerCyberwarePurchaseNotices.RecoveryUnknown,
            preparation.Exact ? null : preparation.Blockers.FirstOrDefault());
    }

    private static bool ReceiptMatchesCommand(
        Sr5CareerCyberwarePurchaseCheckpoint checkpoint, CharacterCyberwarePurchaseUndoReceipt receipt)
    {
        if (checkpoint.Command is not { Selection: { } selection } command
            || receipt.Selection is null || checkpoint.Selection != selection || receipt.Selection != selection
            || receipt.ContentRevision <= 0 || receipt.ContentRevision == long.MaxValue
            || receipt.PreviousContentRevision != receipt.ContentRevision - 1
            || receipt.PreviousContentRevision != command.ExpectedContentRevision
            || receipt.PreviousCharacterDigest != command.ExpectedCharacterDigest
            || receipt.CatalogDigest != command.ExpectedCatalogDigest
            || receipt.QuoteDigest != command.ExpectedQuoteDigest
            || receipt.SourceId != selection.SourceId || receipt.GradeId != selection.GradeId
            || receipt.InstanceId != command.NewInstanceId || receipt.ExpenseId != command.NewExpenseId
            || receipt.ExpenseDate != command.ExpenseDate || receipt.ExpenseDate.Offset != TimeSpan.Zero
            || command.ExpenseDate.Offset != TimeSpan.Zero
            || receipt.PreviousAvailableNuyen < 0 || receipt.NuyenDelta > 0
            || receipt.NuyenDelta < -receipt.PreviousAvailableNuyen)
            return false;

        Guid[] identities = [receipt.SourceId.Value, receipt.GradeId.Value, receipt.InstanceId.Value, receipt.ExpenseId];
        string[] digests = [receipt.CharacterDigest, receipt.PreviousCharacterDigest, receipt.CatalogDigest,
            receipt.QuoteDigest, receipt.CyberwareXmlDigest, receipt.ExpenseXmlDigest, receipt.ReceiptDigest];
        return identities.All(id => id != Guid.Empty) && identities.Distinct().Count() == identities.Length
            && digests.All(CharacterCyberwarePurchaseRules.IsCanonicalDigest)
            && receipt.ReceiptDigest == CharacterCyberwarePurchaseRules.ComputeUndoReceiptDigest(receipt);
    }

    private bool CanExpireUndo(
        Sr5CareerCyberwareWorkspaceSnapshot stored, CharacterCyberwarePurchasePreparation preparation,
        Sr5CareerCyberwarePurchaseCheckpoint checkpoint, CharacterCyberwarePurchaseUndoReceipt receipt,
        out CharacterCyberwarePurchaseQuote? historicalQuote)
    {
        historicalQuote = null;
        if (!checkpoint.BelongsTo(stored.WorkspaceId)
            || string.IsNullOrWhiteSpace(checkpoint.WorkspaceIncarnationId)
            || checkpoint.WorkspaceIncarnationId != stored.WorkspaceIncarnationId
            || stored.ContentRevision != stored.SavedRevision || stored.ContentRevision <= receipt.ContentRevision
            || !preparation.Exact || preparation.ContentRevision != stored.ContentRevision
            || preparation.CharacterDigest != CharacterCyberwarePurchaseRules.ComputeCharacterDigest(stored.Document.Content)
            || preparation.CharacterDigest == receipt.PreviousCharacterDigest
            || preparation.CatalogDigest != receipt.CatalogDigest)
            return false;

        // Let Core check historical price/selection consistency. Current funds
        // and Essence can have changed; the receipt's totals are historical.
        CharacterCyberwarePurchaseQuote quote = QuoteReceipt(preparation, receipt);
        bool verified = quote.Exact && quote.QuoteDigest == receipt.QuoteDigest && quote.NuyenDelta == receipt.NuyenDelta
            && ContainsCompletedEvidence(stored.Document.Content, receipt);
        if (verified) historicalQuote = quote;
        return verified;
    }

    private CharacterCyberwarePurchaseQuote QuoteReceipt(
        CharacterCyberwarePurchasePreparation preparation, CharacterCyberwarePurchaseUndoReceipt receipt)
        => authority.Quote(preparation with
        {
            ContentRevision = receipt.PreviousContentRevision,
            CharacterDigest = receipt.PreviousCharacterDigest,
            AvailableNuyen = receipt.PreviousAvailableNuyen,
            EssenceHoleRating = receipt.PreviousEssenceHoleRating,
            EssenceAntiHoleRating = receipt.PreviousEssenceAntiHoleRating
        }, receipt.Selection);

    // Call only after the existing runner/receipt proof. These extra display
    // checks must not change completion, recovery or Undo eligibility.
    private decimal? ReceiptInstalledEssence(
        Sr5CareerCyberwareWorkspaceSnapshot stored,
        CharacterCyberwarePurchasePreparation preparation, Sr5CareerCyberwarePurchaseCheckpoint checkpoint,
        CharacterCyberwarePurchaseQuote? historicalQuote = null)
    {
        if (checkpoint is not { Phase: Sr5CareerCyberwarePurchasePhase.Applied, Receipt: { } receipt }
            || !checkpoint.BelongsTo(stored.WorkspaceId) || !ReceiptMatchesCommand(checkpoint, receipt)
            || checkpoint.BoundContentRevision != receipt.ContentRevision
            || checkpoint.BoundCharacterDigest != receipt.CharacterDigest
            || checkpoint.BoundCatalogDigest != receipt.CatalogDigest
            || checkpoint.WorkspaceIncarnationId != stored.WorkspaceIncarnationId
            || stored.ContentRevision != stored.SavedRevision || stored.ContentRevision < receipt.ContentRevision
            || preparation.ContentRevision != stored.ContentRevision
            || (stored.ContentRevision == receipt.ContentRevision && preparation.CharacterDigest != receipt.CharacterDigest)
            || !preparation.Exact || preparation.CatalogDigest != receipt.CatalogDigest
            || !Sr5CareerCyberwarePurchaseSelectionModel.IsAdmitted(preparation, receipt.Selection))
            return null;

        try
        {
            var quote = historicalQuote ?? QuoteReceipt(preparation, receipt);
            return quote.Exact && quote.QuoteDigest == receipt.QuoteDigest
                && quote.SourceId == receipt.Selection.SourceId && quote.GradeId == receipt.Selection.GradeId
                && quote.Rating == receipt.Selection.Rating && quote.NuyenDelta == receipt.NuyenDelta
                && quote.ChargedCost == -receipt.NuyenDelta && quote.InstalledEssence >= 0m
                    ? quote.InstalledEssence : null;
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException
            or ArithmeticException or FormatException or NotSupportedException)
        {
            // Unsupported historical display data cannot prevent receipt actions.
            return null;
        }
    }

    private static bool ContainsCompletedEvidence(string xml, CharacterCyberwarePurchaseUndoReceipt receipt)
    {
        try
        {
            XElement? root = XDocument.Parse(xml, LoadOptions.None).Root;
            return root?.Name == "character"
                && Matches("cyberwares", "cyberware", receipt.InstanceId.Value, receipt.CyberwareXmlDigest)
                && Matches("expenses", "expense", receipt.ExpenseId, receipt.ExpenseXmlDigest);

            bool Matches(string container, string element, Guid id, string digest)
            {
                XElement[] containers = root!.Elements(container).Take(2).ToArray();
                XElement[] identities = root.Descendants("guid").Where(node =>
                    Guid.TryParse(node.Value, out Guid value) && value == id).Take(2).ToArray();
                return containers.Length == 1 && identities is [var identity]
                    && identity.Parent is { } row && row.Name == element && row.Parent == containers[0]
                    && row.Elements("guid").Count() == 1
                    && CharacterCyberwarePurchaseRules.ComputeCharacterDigest(
                        row.ToString(SaveOptions.DisableFormatting)) == digest;
            }
        }
        catch (XmlException)
        {
            return false;
        }
    }

    private bool ReceiptProvesApplied(
        Sr5CareerCyberwareWorkspaceSnapshot stored,
        CharacterCyberwarePurchaseUndoReceipt receipt)
    {
        if (receipt.ContentRevision != stored.ContentRevision
            || !string.Equals(
                receipt.CharacterDigest,
                CharacterCyberwarePurchaseRules.ComputeCharacterDigest(stored.Document.Content),
                StringComparison.Ordinal)
            || !string.Equals(
                receipt.ReceiptDigest,
                CharacterCyberwarePurchaseRules.ComputeUndoReceiptDigest(receipt),
                StringComparison.Ordinal))
        {
            return false;
        }

        // Core's Undo is a pure XML projection. Running it without persisting
        // the returned XML proves the exact instance/expense/source binding.
        CharacterCyberwarePurchaseCommitResult lookup = authority.Undo(
            stored.Document.Content,
            stored.ContentRevision,
            new CharacterCyberwarePurchaseUndoCommand(receipt));
        return lookup.Committed
               && lookup.PreviousContentRevision == stored.ContentRevision
               && lookup.NewContentRevision == checked(stored.ContentRevision + 1);
    }

    private Sr5CareerCyberwarePurchaseSnapshot AppliedCheckpoint(
        Sr5CareerCyberwareWorkspaceSnapshot stored,
        Sr5CareerCyberwarePurchaseCheckpoint checkpoint,
        CharacterCyberwarePurchaseUndoReceipt receipt,
        string notice,
        CharacterCyberwarePurchasePreparation? prepared = null)
    {
        CharacterCyberwarePurchasePreparation preparation = prepared ?? authority.Prepare(
            stored.Document.Content,
            stored.ContentRevision);
        Sr5CareerCyberwarePurchaseCheckpoint applied = checkpoint with
        {
            BoundContentRevision = receipt.ContentRevision,
            BoundCharacterDigest = receipt.CharacterDigest,
            BoundCatalogDigest = receipt.CatalogDigest,
            Phase = Sr5CareerCyberwarePurchasePhase.Applied,
            Receipt = receipt,
            WorkspaceIncarnationId = stored.WorkspaceIncarnationId
        };
        checkpoints.Write(applied);
        return Snapshot(checkpoint.WorkspaceId, preparation, applied, notice) with
        {
            ReceiptInstalledEssence = ReceiptInstalledEssence(stored, preparation, applied)
        };
    }

    private Sr5CareerCyberwarePurchaseSnapshot RecoveryUnknown(
        Sr5CareerCyberwarePurchaseSnapshot live,
        string? blocker)
    {
        Sr5CareerCyberwarePurchaseCheckpoint unknown = live.Checkpoint! with
        {
            Phase = Sr5CareerCyberwarePurchasePhase.RecoveryUnknown
        };
        checkpoints.Write(unknown);
        return Snapshot(
            live.WorkspaceId,
            live.Preparation!,
            unknown,
            Sr5CareerCyberwarePurchaseNotices.RecoveryUnknown,
            blocker);
    }

    private Sr5CareerCyberwareWorkspaceSnapshot RequireCleanWorkspace(
        CharacterWorkspaceId workspaceId)
    {
        Sr5CareerCyberwareWorkspaceSnapshot current = workspaces.Read(workspaceId)
            ?? throw new InvalidOperationException("The Cyberware purchase workspace is unavailable.");
        if (current.ContentRevision != current.SavedRevision)
            throw new InvalidOperationException("The Cyberware purchase workspace is not durably saved.");
        return current;
    }

    private static Sr5CareerCyberwarePurchaseSnapshot RequireReady(
        Sr5CareerCyberwarePurchaseSnapshot snapshot)
    {
        if (!snapshot.IsReady)
            throw new InvalidOperationException(
                snapshot.Blockers.FirstOrDefault()
                ?? CharacterCyberwarePurchaseBlockers.SourceAuthorityUnavailable);
        return snapshot;
    }

    private Sr5CareerCyberwarePurchaseSnapshot Snapshot(
        CharacterWorkspaceId workspaceId,
        CharacterCyberwarePurchasePreparation preparation,
        Sr5CareerCyberwarePurchaseCheckpoint? checkpoint,
        string notice,
        string? blocker = null,
        CharacterCyberwarePurchaseSelection? selection = null)
    {
        CharacterCyberwarePurchaseSelection selected = RebindSelection(
            preparation,
            selection ?? checkpoint?.Selection ?? DefaultSelection(preparation));
        CharacterCyberwarePurchaseQuote quote = authority.Quote(preparation, selected);
        string[] blockers = string.IsNullOrWhiteSpace(blocker) ? [] : [blocker];
        return new Sr5CareerCyberwarePurchaseSnapshot(
            workspaceId,
            preparation,
            selected,
            quote,
            checkpoint,
            notice,
            blockers);
    }

    private static Sr5CareerCyberwarePurchaseCheckpoint EditingCheckpoint(
        CharacterWorkspaceId workspaceId,
        CharacterCyberwarePurchasePreparation preparation,
        CharacterCyberwarePurchaseSelection selection)
        => new(
            Sr5CareerCyberwarePurchaseSchemas.CheckpointV1,
            workspaceId,
            preparation.ContentRevision,
            preparation.CharacterDigest,
            preparation.CatalogDigest,
            RebindSelection(preparation, selection),
            Sr5CareerCyberwarePurchasePhase.Editing,
            Command: null,
            Receipt: null);

    private static CharacterCyberwarePurchaseSelection DefaultSelection(
        CharacterCyberwarePurchasePreparation preparation)
    {
        CharacterCyberwarePurchaseCatalogEntry? source = preparation.Entries.FirstOrDefault();
        CharacterCyberwarePurchaseGrade? grade = source?.Grades.FirstOrDefault();
        return source is null || grade is null
            ? EmptySelection
            : Sr5CareerCyberwarePurchaseSelectionModel.ForSource(source);
    }

    private static CharacterCyberwarePurchaseSelection RebindSelection(
        CharacterCyberwarePurchasePreparation preparation,
        CharacterCyberwarePurchaseSelection selection)
    {
        CharacterCyberwarePurchaseCatalogEntry? source = preparation.Entries.SingleOrDefault(candidate =>
            candidate.SourceId == selection.SourceId);
        if (source is null)
            return DefaultSelection(preparation);
        CharacterCyberwarePurchaseGrade? grade = source.Grades.SingleOrDefault(candidate =>
            candidate.Id == selection.GradeId) ?? source.Grades.FirstOrDefault();
        if (grade is null)
            return DefaultSelection(preparation);
        return selection with
        {
            SourceId = source.SourceId,
            GradeId = grade.Id,
            Rating = source.MinimumRating >= 0 && source.MaximumRating >= source.MinimumRating
                ? Math.Clamp(selection.Rating, source.MinimumRating, source.MaximumRating)
                : selection.Rating,
            EssenceDiscountPercent = preparation.Settings.AllowEssenceDiscounts
                ? selection.EssenceDiscountPercent
                : 0,
            BlackMarketDiscount = source.BlackMarketEligible && selection.BlackMarketDiscount
        };
    }

    private static CharacterCyberwareInstanceId NewDistinctInstanceId(
        CharacterCyberwarePurchaseSelection selection)
    {
        Guid value;
        do value = Guid.NewGuid();
        while (value == selection.SourceId.Value || value == selection.GradeId.Value);
        return new CharacterCyberwareInstanceId(value);
    }

    private static Guid NewDistinctExpenseId(
        CharacterCyberwarePurchaseSelection selection,
        CharacterCyberwareInstanceId instanceId)
    {
        Guid value;
        do value = Guid.NewGuid();
        while (value == selection.SourceId.Value
               || value == selection.GradeId.Value
               || value == instanceId.Value);
        return value;
    }
}
