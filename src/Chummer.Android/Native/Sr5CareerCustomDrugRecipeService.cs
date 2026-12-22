using Chummer.Application.Characters;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;
using System.Globalization;
using System.Xml;
using System.Xml.Linq;

namespace Chummer.Android.Native;

/// <summary>
/// Restart-safe Android orchestration for Core's Career-only custom-drug recipe
/// authority. It defines one recipe and the rule-owned free initial dose; later
/// quantity purchases and Creation finalization deliberately have no seam here.
/// </summary>
public sealed class Sr5CareerCustomDrugRecipeService(
    ICharacterCustomDrugAuthority authority,
    ISr5CareerCustomDrugWorkspaceStore workspaces,
    ISr5CareerCustomDrugRecipeCheckpointStore checkpoints)
{
    private readonly object _gate = new();

    public static CharacterCustomDrugSelection EmptySelection { get; } = new(
        Name: string.Empty,
        new CharacterCustomDrugGradeId(Guid.Empty),
        Quantity: 1m,
        Stolen: false,
        FreeCost: false,
        MarkupPercent: 0m,
        Components: []);

    public Sr5CareerCustomDrugRecipeSnapshot Load(CharacterWorkspaceId workspaceId)
    {
        lock (_gate)
        {
            return LoadLocked(workspaceId);
        }
    }

    internal Sr5CareerCustomDrugWorkspaceSnapshot? CaptureLoad(CharacterWorkspaceId workspaceId)
    {
        lock (_gate) return workspaces.Read(workspaceId);
    }

    // No workspace/checkpoint access on the background thread.
    internal CharacterCustomDrugPreparation PrepareLoad(Sr5CareerCustomDrugWorkspaceSnapshot captured)
        => authority.Prepare(captured.Document.Content, captured.ContentRevision, CharacterCustomDrugContext.Career);

    internal Sr5CareerCustomDrugRecipeSnapshot CompleteLoad(
        Sr5CareerCustomDrugWorkspaceSnapshot captured, CharacterCustomDrugPreparation preparation)
    {
        lock (_gate)
        {
            var current = workspaces.Read(captured.WorkspaceId);
            if (current is null || current.WorkspaceId != captured.WorkspaceId
                || preparation.ContentRevision != captured.ContentRevision
                || preparation.Context != CharacterCustomDrugContext.Career
                || preparation.Purpose != CharacterCustomDrugQuotePurpose.RecipeDefinition
                || current.ContentRevision != captured.ContentRevision
                || current.SavedRevision != captured.SavedRevision
                || current.ContentRevision != current.SavedRevision
                || current.Document.Content != captured.Document.Content)
                return Sr5CareerCustomDrugRecipeSnapshot.Blocked(captured.WorkspaceId,
                    CharacterCustomDrugBlockers.StaleRevision);
            return CompleteLoadLocked(current, preparation);
        }
    }

    public Sr5CareerCustomDrugRecipeSnapshot UpdateSelection(
        CharacterWorkspaceId workspaceId,
        CharacterCustomDrugSelection selection)
        => UpdateSelection(workspaceId, selection, expected: null);

    public Sr5CareerCustomDrugRecipeSnapshot UpdateSelection(
        Sr5CareerCustomDrugRecipeSnapshot expected,
        CharacterCustomDrugSelection selection)
        => UpdateSelection(expected.WorkspaceId, selection, expected);

    private Sr5CareerCustomDrugRecipeSnapshot UpdateSelection(
        CharacterWorkspaceId workspaceId,
        CharacterCustomDrugSelection selection,
        Sr5CareerCustomDrugRecipeSnapshot? expected)
    {
        ArgumentNullException.ThrowIfNull(selection);
        lock (_gate)
        {
            Sr5CareerCustomDrugRecipeSnapshot live = RequireReady(LoadLocked(workspaceId));
            // Components are value selections; a deserialized list is not the
            // same object as the list captured by the selector.
            if (expected is not null
                && (!expected.IsReady
                    || expected.Preparation!.ContentRevision != live.Preparation!.ContentRevision
                    || expected.Preparation.CharacterDigest != live.Preparation.CharacterDigest
                    || expected.Preparation.CatalogDigest != live.Preparation.CatalogDigest
                    || expected.Preparation.RulesDigest != live.Preparation.RulesDigest
                    || !Sr5CareerCustomDrugRecipeSelections.Equal(expected.Selection, live.Selection)
                    || expected.Checkpoint?.Phase != live.Checkpoint?.Phase))
            {
                throw new InvalidOperationException(
                    "The custom-drug selection changed. Open the selector again.");
            }
            if (live.Checkpoint?.Phase is Sr5CareerCustomDrugRecipePhase.Reviewed
                    or Sr5CareerCustomDrugRecipePhase.Applying
                    or Sr5CareerCustomDrugRecipePhase.Applied
                    or Sr5CareerCustomDrugRecipePhase.RecoveryUnknown)
            {
                throw new InvalidOperationException(
                    "Resolve or explicitly reopen the durable custom-drug recipe before editing.");
            }
            CharacterCustomDrugSelection rebound = RebindSelection(live.Preparation!, selection);
            Sr5CareerCustomDrugRecipeCheckpoint editing = EditingCheckpoint(
                workspaceId,
                live.Preparation!,
                rebound);
            checkpoints.Write(editing);
            return Snapshot(
                workspaceId,
                live.Preparation!,
                editing,
                Sr5CareerCustomDrugRecipeNotices.DraftRestored);
        }
    }

    public Sr5CareerCustomDrugRecipeSnapshot Review(CharacterWorkspaceId workspaceId)
    {
        lock (_gate)
        {
            Sr5CareerCustomDrugRecipeSnapshot live = RequireReady(LoadLocked(workspaceId));
            if (live.Checkpoint?.Phase is Sr5CareerCustomDrugRecipePhase.Reviewed
                    or Sr5CareerCustomDrugRecipePhase.Applying
                    or Sr5CareerCustomDrugRecipePhase.Applied
                    or Sr5CareerCustomDrugRecipePhase.RecoveryUnknown)
                throw new InvalidOperationException(
                    "The custom-drug recipe is already reviewed, applying, applied, or recovery-locked.");
            CharacterCustomDrugPreparation preparation = live.Preparation!;
            CharacterCustomDrugQuote quote = authority.Quote(preparation, live.Selection);
            if (!quote.Exact)
                throw new InvalidOperationException(quote.BlockReason);

            CharacterCustomDrugCommitCommand command = NewCommand(preparation, live.Selection, quote);
            var reviewed = new Sr5CareerCustomDrugRecipeCheckpoint(
                Sr5CareerCustomDrugRecipeSchemas.CheckpointV1,
                workspaceId,
                preparation.ContentRevision,
                preparation.CharacterDigest,
                preparation.CatalogDigest,
                preparation.RulesDigest,
                live.Selection,
                Sr5CareerCustomDrugRecipePhase.Reviewed,
                command,
                Receipt: null);
            checkpoints.Write(reviewed);
            return Snapshot(
                workspaceId,
                preparation,
                reviewed,
                Sr5CareerCustomDrugRecipeNotices.ReviewReady);
        }
    }

    public Sr5CareerCustomDrugRecipeSnapshot Confirm(CharacterWorkspaceId workspaceId)
    {
        lock (_gate)
        {
            Sr5CareerCustomDrugRecipeSnapshot live = RequireReady(LoadLocked(workspaceId));
            if (!live.CanConfirm || live.Checkpoint?.Command is not { } command)
                throw new InvalidOperationException("The reviewed custom-drug recipe is stale.");

            Sr5CareerCustomDrugRecipeCheckpoint applying = live.Checkpoint with
            {
                Phase = Sr5CareerCustomDrugRecipePhase.Applying,
                Receipt = null
            };
            checkpoints.Write(applying);
            Sr5CareerCustomDrugWorkspaceSnapshot current = RequireCleanWorkspace(workspaceId);
            CharacterCustomDrugCommitResult committed = authority.Commit(
                current.Document.Content,
                current.ContentRevision,
                CharacterCustomDrugContext.Career,
                command);
            if (!committed.Committed || committed.Receipt is null)
            {
                Sr5CareerCustomDrugRecipeCheckpoint reviewed = applying with
                {
                    Phase = Sr5CareerCustomDrugRecipePhase.Reviewed
                };
                checkpoints.Write(reviewed);
                CharacterCustomDrugPreparation latest = authority.Prepare(
                    current.Document.Content,
                    current.ContentRevision,
                    CharacterCustomDrugContext.Career);
                return Snapshot(
                    workspaceId,
                    latest,
                    reviewed,
                    Sr5CareerCustomDrugRecipeNotices.CommitNotApplied,
                    committed.BlockReason);
            }

            // Persist the Core receipt before crossing the external CAS boundary.
            // A process death after the write can then be resolved by LookupReceipt
            // without ever replaying the recipe mutation.
            applying = applying with { Receipt = committed.Receipt };
            checkpoints.Write(applying);
            _ = workspaces.ReplaceAndCheckpoint(current, committed.CharacterXml);
            Sr5CareerCustomDrugWorkspaceSnapshot? after = workspaces.Read(workspaceId);
            if (after is not null && after.WorkspaceId == workspaceId
                && ReceiptProvesApplied(after, command, committed.Receipt))
            {
                return AppliedCheckpoint(
                    after,
                    applying,
                    committed.Receipt,
                    Sr5CareerCustomDrugRecipeNotices.CommitApplied);
            }

            Sr5CareerCustomDrugRecipeCheckpoint unknown = applying with
            {
                Phase = Sr5CareerCustomDrugRecipePhase.RecoveryUnknown
            };
            checkpoints.Write(unknown);
            CharacterCustomDrugPreparation unresolvedPreparation = after is null
                ? authority.Prepare(current.Document.Content, current.ContentRevision, CharacterCustomDrugContext.Career)
                : authority.Prepare(after.Document.Content, after.ContentRevision, CharacterCustomDrugContext.Career);
            return Snapshot(
                workspaceId,
                unresolvedPreparation,
                unknown,
                Sr5CareerCustomDrugRecipeNotices.RecoveryUnknown);
        }
    }

    public Sr5CareerCustomDrugRecipeSnapshot Undo(CharacterWorkspaceId workspaceId)
    {
        lock (_gate)
        {
            Sr5CareerCustomDrugRecipeSnapshot live = LoadLocked(workspaceId);
            if (!live.CanUndo || live.Checkpoint?.Receipt is not { } receipt)
                throw new InvalidOperationException("No exact custom-drug recipe receipt is available to undo.");
            Sr5CareerCustomDrugWorkspaceSnapshot current = RequireCleanWorkspace(workspaceId);
            // Recheck after the second read: a reward or dose save may have landed
            // since Load. Never send a historical receipt to Core Undo.
            if (current.ContentRevision != receipt.ContentRevision
                || !string.Equals(CharacterCustomDrugRules.ComputeCharacterDigest(current.Document.Content),
                    receipt.CharacterDigest, StringComparison.Ordinal))
                throw new InvalidOperationException("The custom-drug recipe undo revision changed.");
            CharacterCustomDrugCommitResult undone = authority.Undo(
                current.Document.Content,
                current.ContentRevision,
                CharacterCustomDrugContext.Career,
                new CharacterCustomDrugUndoCommand(receipt));
            if (!undone.Committed
                || undone.NewContentRevision != checked(current.ContentRevision + 1))
            {
                return RecoveryUnknown(live, undone.BlockReason);
            }

            Sr5CareerCustomDrugWorkspaceWriteResult write =
                workspaces.ReplaceAndCheckpoint(current, undone.CharacterXml);
            Sr5CareerCustomDrugWorkspaceSnapshot? verified = workspaces.Read(workspaceId);
            bool exact = write.Applied
                && verified is not null
                && verified.WorkspaceId == workspaceId
                && verified.ContentRevision == undone.NewContentRevision
                && verified.SavedRevision == verified.ContentRevision
                && string.Equals(
                    CharacterCustomDrugRules.ComputeCharacterDigest(verified.Document.Content),
                    undone.NewCharacterDigest,
                    StringComparison.Ordinal);
            if (!exact)
                return RecoveryUnknown(live, write.Error);

            CharacterCustomDrugPreparation rebound = authority.Prepare(
                verified!.Document.Content,
                verified.ContentRevision,
                CharacterCustomDrugContext.Career);
            Sr5CareerCustomDrugRecipeCheckpoint editing = EditingCheckpoint(
                workspaceId,
                rebound,
                RebindSelection(rebound, live.Selection));
            checkpoints.Write(editing);
            return Snapshot(
                workspaceId,
                rebound,
                editing,
                Sr5CareerCustomDrugRecipeNotices.UndoApplied);
        }
    }

    public Sr5CareerCustomDrugRecipeSnapshot Reopen(CharacterWorkspaceId workspaceId)
    {
        lock (_gate)
        {
            Sr5CareerCustomDrugRecipeSnapshot live = LoadLocked(workspaceId);
            if (live.IsRecoveryUnknown)
                throw new InvalidOperationException(
                    "An unknown custom-drug recipe outcome cannot be discarded or replayed on this phone.");
            if (!live.HasAppliedReceipt)
                throw new InvalidOperationException(
                    "Only an exact applied custom-drug recipe receipt can be closed.");
            Sr5CareerCustomDrugRecipeSnapshot ready = RequireReady(live);
            Sr5CareerCustomDrugRecipeCheckpoint editing = EditingCheckpoint(
                workspaceId,
                ready.Preparation!,
                DefaultSelection(ready.Preparation!));
            checkpoints.Write(editing);
            return Snapshot(
                workspaceId,
                ready.Preparation!,
                editing,
                Sr5CareerCustomDrugRecipeNotices.Reopened);
        }
    }

    private Sr5CareerCustomDrugRecipeSnapshot LoadLocked(CharacterWorkspaceId workspaceId)
    {
        Sr5CareerCustomDrugWorkspaceSnapshot? stored = workspaces.Read(workspaceId);
        if (stored is null || stored.WorkspaceId != workspaceId)
            return Sr5CareerCustomDrugRecipeSnapshot.Blocked(
                workspaceId,
                CharacterCustomDrugBlockers.AuthorityUnavailable);
        if (stored.ContentRevision != stored.SavedRevision)
            return Sr5CareerCustomDrugRecipeSnapshot.Blocked(
                workspaceId,
                "The custom-drug recipe lane requires one clean saved Career revision.");

        CharacterCustomDrugPreparation preparation = authority.Prepare(
            stored.Document.Content,
            stored.ContentRevision,
            CharacterCustomDrugContext.Career);
        return CompleteLoadLocked(stored, preparation);
    }

    private Sr5CareerCustomDrugRecipeSnapshot CompleteLoadLocked(
        Sr5CareerCustomDrugWorkspaceSnapshot stored, CharacterCustomDrugPreparation preparation)
    {
        CharacterWorkspaceId workspaceId = stored.WorkspaceId;
        Sr5CareerCustomDrugRecipeCheckpoint? checkpoint = checkpoints.Read(workspaceId);
        bool discardedInvalidCheckpoint = false;
        if (checkpoint?.Phase is Sr5CareerCustomDrugRecipePhase.Applied
                or Sr5CareerCustomDrugRecipePhase.Applying
                or Sr5CareerCustomDrugRecipePhase.RecoveryUnknown)
        {
            return ResolveLocked(stored, preparation, checkpoint);
        }
        if (checkpoint is not null && !checkpoint.BelongsTo(workspaceId))
        {
            checkpoints.Clear(workspaceId);
            checkpoint = null;
            discardedInvalidCheckpoint = true;
        }
        if (!preparation.Exact)
        {
            return new Sr5CareerCustomDrugRecipeSnapshot(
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
                notice: discardedInvalidCheckpoint
                    ? Sr5CareerCustomDrugRecipeNotices.ReviewStale
                    : string.Empty,
                selection: DefaultSelection(preparation));
        }
        if (!checkpoint.Matches(preparation))
        {
            Sr5CareerCustomDrugRecipeCheckpoint rebound = EditingCheckpoint(
                workspaceId,
                preparation,
                RebindSelection(preparation, checkpoint.Selection));
            checkpoints.Write(rebound);
            return Snapshot(
                workspaceId,
                preparation,
                rebound,
                Sr5CareerCustomDrugRecipeNotices.ReviewStale);
        }
        return Snapshot(
            workspaceId,
            preparation,
            checkpoint,
            Sr5CareerCustomDrugRecipeNotices.DraftRestored);
    }

    private Sr5CareerCustomDrugRecipeSnapshot ResolveLocked(
        Sr5CareerCustomDrugWorkspaceSnapshot stored,
        CharacterCustomDrugPreparation preparation,
        Sr5CareerCustomDrugRecipeCheckpoint checkpoint)
    {
        bool validScope = checkpoint.BelongsTo(stored.WorkspaceId);
        if (validScope && checkpoint.Phase == Sr5CareerCustomDrugRecipePhase.Applied
            && checkpoint.AppliedReceiptIsValid()
            && stored.ContentRevision > checkpoint.Receipt!.ContentRevision
            && HistoricalRecipeMatches(stored, checkpoint.Receipt))
        {
            // This checkpoint was finalized at the receipt's exact revision. Keep
            // that binding intact; only the view is prepared at the newer revision.
            // Core LookupReceipt deliberately cannot prove historical revisions.
            return Snapshot(stored.WorkspaceId, preparation, checkpoint,
                Sr5CareerCustomDrugRecipeNotices.HistoricalReceipt);
        }

        bool validReceipt = validScope && checkpoint.ReceiptMatchesCommand()
            && (checkpoint.Phase != Sr5CareerCustomDrugRecipePhase.Applied
                || checkpoint.AppliedReceiptIsValid());
        if (validReceipt && checkpoint.Command is { } command
            && CommandCanResolve(command)
            && ReceiptProvesApplied(stored, command, checkpoint.Receipt))
        {
            return AppliedCheckpoint(
                stored,
                checkpoint,
                checkpoint.Receipt!,
                checkpoint.Phase == Sr5CareerCustomDrugRecipePhase.Applied
                    ? Sr5CareerCustomDrugRecipeNotices.DraftRestored
                    : Sr5CareerCustomDrugRecipeNotices.CommitRecovered);
        }

        if (validReceipt
            && checkpoint.Phase is Sr5CareerCustomDrugRecipePhase.Applying or Sr5CareerCustomDrugRecipePhase.RecoveryUnknown
            && checkpoint.Command is { } pending
            && CommandCanResolve(pending)
            && preparation.Exact
            && stored.ContentRevision == pending.ExpectedContentRevision
            && string.Equals(preparation.CharacterDigest, pending.ExpectedCharacterDigest, StringComparison.Ordinal)
            && string.Equals(preparation.CatalogDigest, pending.ExpectedCatalogDigest, StringComparison.Ordinal)
            && string.Equals(preparation.RulesDigest, pending.ExpectedRulesDigest, StringComparison.Ordinal))
        {
            CharacterCustomDrugQuote quote = authority.Quote(preparation, pending.Selection);
            if (quote.Exact
                && string.Equals(quote.QuoteDigest, pending.ExpectedQuoteDigest, StringComparison.Ordinal))
            {
                Sr5CareerCustomDrugRecipeCheckpoint reviewed = checkpoint with
                {
                    BoundContentRevision = preparation.ContentRevision,
                    BoundCharacterDigest = preparation.CharacterDigest,
                    BoundCatalogDigest = preparation.CatalogDigest,
                    BoundRulesDigest = preparation.RulesDigest,
                    Selection = pending.Selection,
                    Phase = Sr5CareerCustomDrugRecipePhase.Reviewed,
                    Receipt = null
                };
                checkpoints.Write(reviewed);
                return Snapshot(
                    checkpoint.WorkspaceId,
                    preparation,
                    reviewed,
                    Sr5CareerCustomDrugRecipeNotices.CommitNotApplied);
            }
        }

        Sr5CareerCustomDrugRecipeCheckpoint unknown = checkpoint with
        {
            Phase = Sr5CareerCustomDrugRecipePhase.RecoveryUnknown
        };
        // Retain the original evidence, including invalid scope and a finalized
        // phase. Rewriting it could allow a later load to reclassify it as pending.
        return Snapshot(
            stored.WorkspaceId,
            preparation,
            unknown,
            Sr5CareerCustomDrugRecipeNotices.RecoveryUnknown,
            preparation.Exact ? null : preparation.Blockers.FirstOrDefault());
    }

    private static bool HistoricalRecipeMatches(
        Sr5CareerCustomDrugWorkspaceSnapshot stored, CharacterCustomDrugCommitReceipt receipt)
    {
        try
        {
            XElement? root = XDocument.Parse(stored.Document.Content, LoadOptions.None).Root;
            if (root?.Name != "character") return false;
            XElement[] containers = root.Elements("drugs").Take(2).ToArray();
            if (containers.Length != 1) return false;
            bool IsIdentity(XElement node, Guid id)
                => !node.HasElements && Guid.TryParse(node.Value, out Guid value) && value == id;
            XElement[] matches = containers[0].Elements("drug").Where(drug =>
                drug.Elements("guid").Any(node => IsIdentity(node, receipt.DrugInstanceId.Value)))
                .Take(2).ToArray();
            if (matches.Length != 1) return false;
            foreach (Guid id in receipt.ComponentInstanceIds.Append(receipt.DrugInstanceId.Value))
            {
                if (root.Descendants().Count(node =>
                        (node.Name.LocalName is "guid" or "internalid") && IsIdentity(node, id)) != 1)
                    return false;
            }
            // Later dose purchases change quantity. Compare a detached copy with
            // the original initial-dose quantity; every other saved recipe byte,
            // including component identities/content, must match Core's digest.
            XElement original = new(matches[0]);
            XElement[] quantities = original.Elements("quantity").Take(2).ToArray();
            if (quantities.Length != 1 || quantities[0].HasElements
                || !decimal.TryParse(quantities[0].Value, NumberStyles.Number,
                    CultureInfo.InvariantCulture, out decimal quantity) || quantity < 0m)
                return false;
            quantities[0].Value = "1";
            return string.Equals(receipt.DrugXmlDigest,
                CharacterCustomDrugRules.ComputeCharacterDigest(original.ToString(SaveOptions.DisableFormatting)),
                StringComparison.Ordinal);
        }
        catch (Exception exception) when (exception is XmlException or InvalidOperationException or ArgumentException)
        {
            return false;
        }
    }

    private static bool CommandCanResolve(CharacterCustomDrugCommitCommand command)
        => command.ExpectedContentRevision >= 0
           && command.ExpectedCharacterDigest is not null
           && command.ExpectedCatalogDigest is not null
           && command.ExpectedRulesDigest is not null
           && command.ExpectedQuoteDigest is not null
           && !string.IsNullOrWhiteSpace(command.IdempotencyKey)
           && command.Selection is { Components: not null } selection
           && selection.Components.All(static component => component is not null)
           && command.NewComponentInstanceIds is not null;

    private bool ReceiptProvesApplied(
        Sr5CareerCustomDrugWorkspaceSnapshot stored,
        CharacterCustomDrugCommitCommand command,
        CharacterCustomDrugCommitReceipt? expectedReceipt)
    {
        CharacterCustomDrugCommitResult lookup = authority.LookupReceipt(
            stored.Document.Content,
            stored.ContentRevision,
            CharacterCustomDrugContext.Career,
            command);
        CharacterCustomDrugCommitReceipt? receipt = lookup.Receipt;
        return expectedReceipt is not null
               && stored.ContentRevision == stored.SavedRevision
               && lookup.Committed
               && lookup.AlreadyCommitted
               && receipt is not null
               && receipt.ContentRevision == stored.ContentRevision
               && string.Equals(
                   receipt.CharacterDigest,
                   CharacterCustomDrugRules.ComputeCharacterDigest(stored.Document.Content),
                   StringComparison.Ordinal)
               && string.Equals(
                   receipt.ReceiptDigest,
                   CharacterCustomDrugRules.ComputeReceiptDigest(receipt),
                   StringComparison.Ordinal)
               && string.Equals(expectedReceipt.ReceiptDigest, receipt.ReceiptDigest, StringComparison.Ordinal);
    }

    private Sr5CareerCustomDrugRecipeSnapshot AppliedCheckpoint(
        Sr5CareerCustomDrugWorkspaceSnapshot stored,
        Sr5CareerCustomDrugRecipeCheckpoint checkpoint,
        CharacterCustomDrugCommitReceipt receipt,
        string notice)
    {
        CharacterCustomDrugPreparation preparation = authority.Prepare(
            stored.Document.Content,
            stored.ContentRevision,
            CharacterCustomDrugContext.Career);
        Sr5CareerCustomDrugRecipeCheckpoint applied = checkpoint with
        {
            BoundContentRevision = preparation.ContentRevision,
            BoundCharacterDigest = preparation.CharacterDigest,
            BoundCatalogDigest = preparation.CatalogDigest,
            BoundRulesDigest = preparation.RulesDigest,
            Phase = Sr5CareerCustomDrugRecipePhase.Applied,
            Receipt = receipt
        };
        checkpoints.Write(applied);
        return Snapshot(checkpoint.WorkspaceId, preparation, applied, notice);
    }

    private Sr5CareerCustomDrugRecipeSnapshot RecoveryUnknown(
        Sr5CareerCustomDrugRecipeSnapshot live,
        string? blocker)
    {
        Sr5CareerCustomDrugRecipeCheckpoint unknown = live.Checkpoint! with
        {
            Phase = Sr5CareerCustomDrugRecipePhase.RecoveryUnknown
        };
        checkpoints.Write(unknown);
        return Snapshot(
            live.WorkspaceId,
            live.Preparation!,
            unknown,
            Sr5CareerCustomDrugRecipeNotices.RecoveryUnknown,
            blocker);
    }

    private Sr5CareerCustomDrugWorkspaceSnapshot RequireCleanWorkspace(
        CharacterWorkspaceId workspaceId)
    {
        Sr5CareerCustomDrugWorkspaceSnapshot current = workspaces.Read(workspaceId)
            ?? throw new InvalidOperationException("The custom-drug recipe workspace is unavailable.");
        if (current.WorkspaceId != workspaceId || current.ContentRevision != current.SavedRevision)
            throw new InvalidOperationException("The custom-drug recipe workspace is not durably saved.");
        return current;
    }

    private static Sr5CareerCustomDrugRecipeSnapshot RequireReady(
        Sr5CareerCustomDrugRecipeSnapshot snapshot)
    {
        if (!snapshot.IsReady)
            throw new InvalidOperationException(
                snapshot.Blockers.FirstOrDefault()
                ?? CharacterCustomDrugBlockers.AuthorityUnavailable);
        return snapshot;
    }

    private Sr5CareerCustomDrugRecipeSnapshot Snapshot(
        CharacterWorkspaceId workspaceId,
        CharacterCustomDrugPreparation preparation,
        Sr5CareerCustomDrugRecipeCheckpoint? checkpoint,
        string notice,
        string? blocker = null,
        CharacterCustomDrugSelection? selection = null)
    {
        CharacterCustomDrugSelection selected = RebindSelection(
            preparation,
            selection ?? checkpoint?.Selection ?? DefaultSelection(preparation));
        CharacterCustomDrugQuote quote = authority.Quote(preparation, selected);
        string[] blockers = string.IsNullOrWhiteSpace(blocker) ? [] : [blocker];
        return new Sr5CareerCustomDrugRecipeSnapshot(
            workspaceId,
            preparation,
            selected,
            quote,
            checkpoint,
            notice,
            blockers);
    }

    private static Sr5CareerCustomDrugRecipeCheckpoint EditingCheckpoint(
        CharacterWorkspaceId workspaceId,
        CharacterCustomDrugPreparation preparation,
        CharacterCustomDrugSelection selection)
        => new(
            Sr5CareerCustomDrugRecipeSchemas.CheckpointV1,
            workspaceId,
            preparation.ContentRevision,
            preparation.CharacterDigest,
            preparation.CatalogDigest,
            preparation.RulesDigest,
            RebindSelection(preparation, selection),
            Sr5CareerCustomDrugRecipePhase.Editing,
            Command: null,
            Receipt: null);

    private static CharacterCustomDrugSelection DefaultSelection(
        CharacterCustomDrugPreparation preparation)
        => EmptySelection with
        {
            GradeId = preparation.Grades.FirstOrDefault()?.Id
                      ?? new CharacterCustomDrugGradeId(Guid.Empty)
        };

    private static CharacterCustomDrugSelection RebindSelection(
        CharacterCustomDrugPreparation preparation,
        CharacterCustomDrugSelection selection)
    {
        CharacterCustomDrugGradeId gradeId = preparation.Grades.Any(candidate =>
            candidate.Id == selection.GradeId)
            ? selection.GradeId
            : preparation.Grades.FirstOrDefault()?.Id
              ?? new CharacterCustomDrugGradeId(Guid.Empty);
        Dictionary<CharacterCustomDrugComponentId, CharacterCustomDrugComponentSource> components =
            preparation.Components
                .GroupBy(static component => component.Id)
                .Where(static group => group.Count() == 1)
                .ToDictionary(static group => group.Key, static group => group.Single());
        CharacterCustomDrugComponentSelection[] rebound = (selection.Components ?? [])
            .Where(selected => selected is not null
                               && components.TryGetValue(selected.ComponentId, out CharacterCustomDrugComponentSource? source)
                               && source.Effects.Count(effect => effect.Level == selected.Level) == 1)
            .Take(Math.Max(0, preparation.Policy.MaximumComponents))
            .ToArray();
        return selection with
        {
            GradeId = gradeId,
            Quantity = 1m,
            Stolen = false,
            FreeCost = false,
            MarkupPercent = 0m,
            Components = rebound
        };
    }

    private static CharacterCustomDrugCommitCommand NewCommand(
        CharacterCustomDrugPreparation preparation,
        CharacterCustomDrugSelection selection,
        CharacterCustomDrugQuote quote)
    {
        var occupied = new HashSet<Guid>(selection.Components.Select(component => component.ComponentId.Value))
        {
            selection.GradeId.Value
        };
        Guid drugId = NewDistinctGuid(occupied);
        occupied.Add(drugId);
        Guid[] componentIds = selection.Components.Select(_ =>
        {
            Guid value = NewDistinctGuid(occupied);
            occupied.Add(value);
            return value;
        }).ToArray();
        return new CharacterCustomDrugCommitCommand(
            preparation.ContentRevision,
            preparation.CharacterDigest,
            preparation.CatalogDigest,
            preparation.RulesDigest,
            quote.QuoteDigest,
            $"custom-drug-recipe:{Guid.NewGuid():N}",
            selection,
            new CharacterCustomDrugInstanceId(drugId),
            componentIds);
    }

    private static Guid NewDistinctGuid(IReadOnlySet<Guid> occupied)
    {
        Guid value;
        do value = Guid.NewGuid();
        while (value == Guid.Empty || occupied.Contains(value));
        return value;
    }
}
