using Chummer.Android.Native;
using Chummer.Application.Characters;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;
using System.Xml.Linq;

internal static class Program
{
    private static readonly CharacterWorkspaceId WorkspaceId = new("workspace-career-custom-drug");
    private static readonly CharacterCustomDrugGradeId GradeId = new(
        Guid.Parse("11111111-1111-4111-8111-111111111111"));
    private static readonly CharacterCustomDrugComponentId FoundationId = new(
        Guid.Parse("22222222-2222-4222-8222-222222222222"));
    private static readonly CharacterCustomDrugComponentId BlockId = new(
        Guid.Parse("33333333-3333-4333-8333-333333333333"));

    private static int Main()
    {
        try
        {
            ReviewCommitRestartAndUndo();
            PostCasCrashRecoversReceiptWithoutReplay();
            UnknownOutcomeNeverReplays();
            StaleReviewIsDiscarded();
            FixedRecipeDefinitionOptionsAndFoundationAreEnforced();
            SourceDriftRemovesUnavailableIdentity();
            InvalidCheckpointPhasesRecoverWithoutReplayingUncertainOutcomes();
            AppliedReceiptAfterLaterSaveCanFinishWithoutMutation();
            InvalidAppliedReceiptsStayLocked();
            ChangedRecipeProvenanceStaysLocked();
            PendingReceiptAtLaterRevisionStaysLocked();
            ConflictingCasCannotBecomeHistoricalReceipt();
            StaleUndoBetweenReadsNeverReachesCore();
            WrongWorkspaceAndUncleanRevisionsCannotFinish();
            Console.WriteLine("SR5 Career custom-drug Android orchestration tests passed (14 scenario groups).");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception);
            return 1;
        }
    }

    private static void PostCasCrashRecoversReceiptWithoutReplay()
    {
        FakeAuthority authority = new();
        FakeWorkspaceStore workspaces = new(CharacterXml(), revision: 17);
        FakeCheckpointStore checkpoints = new();
        Sr5CareerCustomDrugRecipeService first = new(authority, workspaces, checkpoints);
        _ = first.UpdateSelection(WorkspaceId, ValidSelection("Crash Window"));
        _ = first.Review(WorkspaceId);
        workspaces.CrashAfterNextWrite = true;

        try
        {
            _ = first.Confirm(WorkspaceId);
            throw new InvalidOperationException("Assertion failed: post-CAS crash must interrupt confirmation");
        }
        catch (SimulatedProcessDeathException)
        {
        }
        Assert(workspaces.Revision == 18 && workspaces.SavedRevision == 18,
            "workspace CAS completed before simulated process death");
        Assert(checkpoints.Current is
        {
            Phase: Sr5CareerCustomDrugRecipePhase.Applying,
            Receipt: not null
        }, "authoritative Core receipt remains in the Applying checkpoint");

        Sr5CareerCustomDrugRecipeService restarted = new(authority, workspaces, checkpoints);
        Sr5CareerCustomDrugRecipeSnapshot recovered = restarted.Load(WorkspaceId);
        Assert(recovered.HasAppliedReceipt
               && recovered.Notice == Sr5CareerCustomDrugRecipeNotices.CommitRecovered,
            "LookupReceipt resolves the exact post-CAS crash window");
        Assert(authority.CommitCalls == 1 && authority.LookupCalls > 0,
            "restart performs read-only receipt lookup without replaying commit");
    }

    private static void ReviewCommitRestartAndUndo()
    {
        FakeAuthority authority = new();
        FakeCheckpointStore checkpoints = new();
        FakeWorkspaceStore workspaces = new(CharacterXml(), revision: 7)
        {
            BeforeReplace = () => checkpoints.History.Any(checkpoint =>
                    checkpoint.Phase == Sr5CareerCustomDrugRecipePhase.Applying
                    && checkpoint.Receipt is null)
                && checkpoints.Current is
                {
                    Phase: Sr5CareerCustomDrugRecipePhase.Applying,
                    Receipt: not null
                }
        };
        Sr5CareerCustomDrugRecipeService first = new(authority, workspaces, checkpoints);
        CharacterCustomDrugSelection selected = ValidSelection("Jazz Plus");

        Sr5CareerCustomDrugRecipeSnapshot editing = first.UpdateSelection(WorkspaceId, selected);
        Assert(editing.Quote?.Exact == true && editing.Quote.ChargedCost == 0m,
            "Core quotes one free recipe-definition dose");
        Sr5CareerCustomDrugRecipeSnapshot reviewed = first.Review(WorkspaceId);
        Assert(reviewed.CanConfirm, "separate review is required");
        CharacterCustomDrugCommitCommand command = reviewed.Checkpoint!.Command!;
        Assert(command.Selection.Quantity == 1m
               && !command.Selection.Stolen
               && !command.Selection.FreeCost
               && command.Selection.MarkupPercent == 0m,
            "fixed recipe-definition options");
        Assert(command.NewDrugInstanceId.Value != Guid.Empty
               && command.NewComponentInstanceIds.Count == 2
               && command.NewComponentInstanceIds.Distinct().Count() == 2
               && !command.NewComponentInstanceIds.Contains(command.NewDrugInstanceId.Value),
            "new exact identities are stable and distinct");

        Sr5CareerCustomDrugRecipeSnapshot applied = first.Confirm(WorkspaceId);
        Assert(applied.HasAppliedReceipt, "applied receipt");
        Assert(workspaces.Revision == 8 && workspaces.SavedRevision == 8,
            "one atomic saved revision");
        Assert(authority.CommitCalls == 1, "one Core commit");
        Assert(workspaces.ObservedPreCasAuthority,
            "durable applying checkpoint and Core receipt both precede external CAS");
        ExpectInvalid(() => first.Confirm(WorkspaceId), "applied commit cannot replay");
        ExpectInvalid(() => first.Review(WorkspaceId), "applied receipt cannot be replaced by review");
        ExpectInvalid(() => first.UpdateSelection(WorkspaceId, selected), "applied receipt locks editing");
        Assert(authority.CommitCalls == 1, "blocked actions never replay Core commit");

        Sr5CareerCustomDrugRecipeService restarted = new(authority, workspaces, checkpoints);
        Sr5CareerCustomDrugRecipeSnapshot recovered = restarted.Load(WorkspaceId);
        Assert(recovered.HasAppliedReceipt, "LookupReceipt recovers after restart");
        Sr5CareerCustomDrugRecipeSnapshot undone = restarted.Undo(WorkspaceId);
        Assert(undone.Notice == Sr5CareerCustomDrugRecipeNotices.UndoApplied,
            "receipt-bound undo");
        Assert(workspaces.Revision == 9 && !XDocument.Parse(workspaces.Xml).Descendants("drug").Any(),
            "undo removes only the proven recipe in one saved revision");
        ExpectInvalid(() => restarted.Reopen(WorkspaceId), "only an applied receipt may be closed");
    }

    private static void UnknownOutcomeNeverReplays()
    {
        FakeAuthority authority = new();
        FakeWorkspaceStore workspaces = new(CharacterXml(), revision: 3) { AmbiguousWrite = true };
        FakeCheckpointStore checkpoints = new();
        Sr5CareerCustomDrugRecipeService service = new(authority, workspaces, checkpoints);
        _ = service.UpdateSelection(WorkspaceId, ValidSelection("Crash Guard"));
        _ = service.Review(WorkspaceId);
        Sr5CareerCustomDrugRecipeSnapshot result = service.Confirm(WorkspaceId);
        Assert(result.IsRecoveryUnknown && authority.CommitCalls == 1,
            "ambiguous CAS is locked after one Core commit");

        Sr5CareerCustomDrugRecipeService restarted = new(authority, workspaces, checkpoints);
        Sr5CareerCustomDrugRecipeSnapshot recovered = restarted.Load(WorkspaceId);
        Assert(recovered.CanConfirm
               && recovered.Notice == Sr5CareerCustomDrugRecipeNotices.CommitNotApplied,
            "unchanged pre-CAS revision recovers as not applied");
        ExpectInvalid(() => restarted.Review(WorkspaceId),
            "resolved reviewed recovery cannot be overwritten by another review");
        Assert(authority.CommitCalls == 1, "restart never replays recipe mutation");
    }

    private static void StaleReviewIsDiscarded()
    {
        FakeAuthority authority = new();
        FakeWorkspaceStore workspaces = new(CharacterXml(), revision: 11);
        FakeCheckpointStore checkpoints = new();
        Sr5CareerCustomDrugRecipeService service = new(authority, workspaces, checkpoints);
        _ = service.UpdateSelection(WorkspaceId, ValidSelection("Revision Test"));
        Assert(service.Review(WorkspaceId).CanConfirm, "review is initially fresh");
        workspaces.ExternalReplace(CharacterXml().Replace("100000", "99999", StringComparison.Ordinal));

        Sr5CareerCustomDrugRecipeSnapshot rebound = service.Load(WorkspaceId);
        Assert(!rebound.CanConfirm
               && rebound.Checkpoint?.Phase == Sr5CareerCustomDrugRecipePhase.Editing
               && rebound.Notice == Sr5CareerCustomDrugRecipeNotices.ReviewStale,
            "workspace change discards stale review");
    }

    private static void FixedRecipeDefinitionOptionsAndFoundationAreEnforced()
    {
        FakeAuthority authority = new();
        FakeWorkspaceStore workspaces = new(CharacterXml(), revision: 5);
        FakeCheckpointStore checkpoints = new();
        Sr5CareerCustomDrugRecipeService service = new(authority, workspaces, checkpoints);
        CharacterCustomDrugSelection hostile = ValidSelection("Bounded") with
        {
            Quantity = 99m,
            Stolen = true,
            FreeCost = true,
            MarkupPercent = 1000m,
            Components =
            [
                new(FoundationId, 1),
                new(FoundationId, 1)
            ]
        };
        Sr5CareerCustomDrugRecipeSnapshot normalized = service.UpdateSelection(WorkspaceId, hostile);
        Assert(normalized.Selection.Quantity == 1m
               && !normalized.Selection.Stolen
               && !normalized.Selection.FreeCost
               && normalized.Selection.MarkupPercent == 0m,
            "Android cannot widen recipe-definition options");
        Assert(normalized.Quote?.Exact == false
               && normalized.Quote.BlockReason == CharacterCustomDrugBlockers.DuplicateFoundation,
            "Core rejects duplicate Foundation");
        Sr5CareerCustomDrugRecipeCheckpoint structurallyHostile = normalized.Checkpoint! with
        {
            Phase = (Sr5CareerCustomDrugRecipePhase)999
        };
        Assert(!structurallyHostile.BelongsTo(WorkspaceId),
            "unknown checkpoint phase grants no local recipe authority");
        ExpectInvalid(() => service.Review(WorkspaceId), "invalid Foundation recipe cannot review");

        _ = service.UpdateSelection(WorkspaceId, ValidSelection("No Foundation") with
        {
            Components = [new(BlockId, 1)]
        });
        ExpectInvalid(() => service.Review(WorkspaceId), "missing Foundation cannot review");
        Sr5CareerCustomDrugRecipeSnapshot overLimit = service.UpdateSelection(
            WorkspaceId,
            ValidSelection("Block Limit") with
            {
                Components =
                [
                    new(FoundationId, 1),
                    new(BlockId, 1),
                    new(BlockId, 1),
                    new(BlockId, 1)
                ]
            });
        Assert(overLimit.Quote?.Exact == false
               && overLimit.Quote.BlockReason == CharacterCustomDrugBlockers.ComponentLimit,
            "Core owns the source-defined Block repeat limit");
        Sr5CareerCustomDrugRecipeSnapshot invalidLevel = service.UpdateSelection(
            WorkspaceId,
            ValidSelection("Exact Level") with
            {
                Components = [new(FoundationId, 1), new(BlockId, 63)]
            });
        Assert(invalidLevel.Selection.Components.Count == 1
               && invalidLevel.Selection.Components[0].ComponentId == FoundationId,
            "unavailable effect level is removed during exact catalog rebind");
        Assert(authority.CommitCalls == 0, "invalid recipes never reach commit");
    }

    private static void SourceDriftRemovesUnavailableIdentity()
    {
        FakeAuthority authority = new();
        FakeWorkspaceStore workspaces = new(CharacterXml(), revision: 13);
        FakeCheckpointStore checkpoints = new();
        Sr5CareerCustomDrugRecipeService service = new(authority, workspaces, checkpoints);
        _ = service.UpdateSelection(WorkspaceId, ValidSelection("Catalog Drift"));
        authority.IncludeBlock = false;
        workspaces.ExternalReplace(CharacterXml().Replace("100000", "99998", StringComparison.Ordinal));

        Sr5CareerCustomDrugRecipeSnapshot rebound = service.Load(WorkspaceId);
        Assert(rebound.Selection.Components.Count == 1
               && rebound.Selection.Components[0].ComponentId == FoundationId,
            "source drift removes an unavailable exact component identity");
        Assert(!rebound.CanConfirm, "source drift invalidates confirmation");
    }

    private static void InvalidCheckpointPhasesRecoverWithoutReplayingUncertainOutcomes()
    {
        FakeAuthority authority = new();
        FakeWorkspaceStore workspaces = new(CharacterXml(), revision: 23);
        FakeCheckpointStore checkpoints = new();
        Sr5CareerCustomDrugRecipeService service = new(authority, workspaces, checkpoints);
        _ = service.UpdateSelection(WorkspaceId, ValidSelection("Checkpoint Structure"));
        Sr5CareerCustomDrugRecipeCheckpoint reviewed = service.Review(WorkspaceId).Checkpoint!;

        checkpoints.Seed(reviewed with
        {
            Phase = Sr5CareerCustomDrugRecipePhase.Editing
        });
        Sr5CareerCustomDrugRecipeSnapshot recoveredEditing = service.Load(WorkspaceId);
        Assert(recoveredEditing.Checkpoint is null
               && recoveredEditing.Notice == Sr5CareerCustomDrugRecipeNotices.ReviewStale
               && checkpoints.ClearCount == 1,
            "malformed Editing payload is explicitly discarded without mutation");

        checkpoints.Seed(reviewed with { Command = null });
        Sr5CareerCustomDrugRecipeSnapshot recoveredReviewed = service.Load(WorkspaceId);
        Assert(recoveredReviewed.Checkpoint is null
               && recoveredReviewed.Notice == Sr5CareerCustomDrugRecipeNotices.ReviewStale
               && checkpoints.ClearCount == 2,
            "malformed Reviewed payload is explicitly discarded to a fresh non-authoritative draft");

        checkpoints.Seed(reviewed with
        {
            Phase = Sr5CareerCustomDrugRecipePhase.Applied,
            Receipt = null
        });
        Sr5CareerCustomDrugRecipeSnapshot recoveredApplied = service.Load(WorkspaceId);
        Assert(recoveredApplied.IsRecoveryUnknown
               && checkpoints.ClearCount == 2,
            "a missing finalized receipt stays locked instead of discarding evidence");
        ExpectInvalid(() => service.Reopen(WorkspaceId), "missing finalized receipt cannot be retired");
        ExpectInvalid(() => service.Confirm(WorkspaceId), "missing finalized receipt cannot replay");

        checkpoints.Seed(reviewed with
        {
            Phase = Sr5CareerCustomDrugRecipePhase.Applying,
            Command = null,
            Receipt = null
        });
        int clearsBeforeUncertain = checkpoints.ClearCount;
        Sr5CareerCustomDrugRecipeSnapshot protectedApplying = service.Load(WorkspaceId);
        Assert(protectedApplying.IsRecoveryUnknown
               && checkpoints.ClearCount == clearsBeforeUncertain,
            "malformed Applying payload becomes a hard recovery lock and is never cleared");
        ExpectInvalid(() => service.Reopen(WorkspaceId),
            "Applying recovery lock cannot reopen a fresh recipe");

        checkpoints.Seed(reviewed with
        {
            Phase = Sr5CareerCustomDrugRecipePhase.RecoveryUnknown,
            Command = null,
            Receipt = null
        });
        Sr5CareerCustomDrugRecipeSnapshot protectedUnknown = service.Load(WorkspaceId);
        Assert(protectedUnknown.IsRecoveryUnknown
               && checkpoints.ClearCount == clearsBeforeUncertain
               && authority.CommitCalls == 0,
            "unknown outcome stays locked without clear, retry, or commit");

        checkpoints.Seed(reviewed with
        {
            Phase = Sr5CareerCustomDrugRecipePhase.Applying,
            Command = reviewed.Command! with { Selection = null! },
            Receipt = null
        });
        int lookupsBeforeMalformedCommand = authority.LookupCalls;
        Sr5CareerCustomDrugRecipeSnapshot malformedCommand = service.Load(WorkspaceId);
        Assert(malformedCommand.IsRecoveryUnknown
               && checkpoints.ClearCount == clearsBeforeUncertain
               && authority.LookupCalls == lookupsBeforeMalformedCommand
               && authority.CommitCalls == 0,
            "malformed uncertain command stays locked without Core lookup, clear, or mutation");
    }

    private static void AppliedReceiptAfterLaterSaveCanFinishWithoutMutation()
    {
        foreach (bool buyDoses in new[] { false, true })
        {
            var (authority, workspaces, checkpoints, _) = AppliedRecipe();
            Sr5CareerCustomDrugRecipeCheckpoint receipt = checkpoints.Current!;
            XDocument later = XDocument.Parse(workspaces.Xml);
            if (buyDoses) later.Descendants("drug").Single().Element("quantity")!.Value = "4";
            else later.Root!.Element("nuyen")!.Value = "100500";
            workspaces.ExternalReplace(later.ToString(SaveOptions.DisableFormatting));
            string saved = workspaces.Xml;
            long revision = workspaces.Revision;
            int writes = workspaces.ReplaceCalls;
            int lookups = authority.LookupCalls;

            Sr5CareerCustomDrugRecipeService restarted = new(authority, workspaces, checkpoints);
            Sr5CareerCustomDrugRecipeSnapshot historical = restarted.Load(WorkspaceId);
            Assert(historical.HasAppliedReceipt && !historical.IsRecoveryUnknown && !historical.CanUndo
                   && historical.Notice == Sr5CareerCustomDrugRecipeNotices.HistoricalReceipt,
                "a finalized recipe remains finishable after a later reward or dose save");
            Assert(historical.Preparation!.ContentRevision == revision
                   && historical.Checkpoint == receipt && checkpoints.Current == receipt,
                "the view uses the current revision without rebinding the historical receipt");
            ExpectInvalid(() => restarted.Undo(WorkspaceId), "historical Undo is rejected before Core");
            ExpectInvalid(() => restarted.Confirm(WorkspaceId), "historical receipt cannot replay");
            Sr5CareerCustomDrugRecipeSnapshot reopened = restarted.Reopen(WorkspaceId);
            Assert(reopened.Checkpoint is { Phase: Sr5CareerCustomDrugRecipePhase.Editing, Command: null, Receipt: null }
                   && reopened.Checkpoint.BoundContentRevision == revision
                   && reopened.Selection.Name == string.Empty,
                "finish retires only the verified receipt and binds a fresh draft to the current revision");
            Assert(workspaces.Xml == saved && workspaces.Revision == revision
                   && workspaces.SavedRevision == revision && workspaces.ReplaceCalls == writes
                   && authority.CommitCalls == 1 && authority.UndoCalls == 0 && authority.LookupCalls == lookups,
                "historical load, blocked Undo and finish perform no Core mutation or fabricated historical lookup");
            _ = restarted.UpdateSelection(WorkspaceId, ValidSelection("Next Recipe"));
            Assert(restarted.Review(WorkspaceId).CanConfirm, "another recipe can now be reviewed");
        }
    }

    private static void InvalidAppliedReceiptsStayLocked()
    {
        static CharacterCustomDrugCommitReceipt Reseal(CharacterCustomDrugCommitReceipt receipt)
            => receipt with { ReceiptDigest = CharacterCustomDrugRules.ComputeReceiptDigest(receipt) };
        Func<Sr5CareerCustomDrugRecipeCheckpoint, Sr5CareerCustomDrugRecipeCheckpoint>[] corruptions =
        [
            c => c with { Receipt = null },
            c => c with { Command = null },
            c => c with { SchemaId = "foreign-schema" },
            c => c with { WorkspaceId = new("another-runner-workspace") },
            c => c with { Selection = null! },
            c => c with { BoundContentRevision = c.BoundContentRevision + 1 },
            c => c with { BoundCharacterDigest = new string('0', 64) },
            c => c with { Receipt = c.Receipt! with { ReceiptDigest = new string('0', 64) } },
            c => c with { Receipt = Reseal(c.Receipt! with { DrugInstanceId = new(Guid.NewGuid()) }) },
            c => c with { Receipt = Reseal(c.Receipt! with { ComponentInstanceIds = [Guid.NewGuid()] }) },
            c => c with { Receipt = Reseal(c.Receipt! with { IdempotencyKeyDigest = new string('0', 64) }) },
            c => c with { Receipt = Reseal(c.Receipt! with { DrugXmlDigest = new string('0', 64) }) },
            c => c with { Receipt = Reseal(c.Receipt! with { ContentRevision = c.Receipt!.ContentRevision + 1 }) },
            c => c with { Command = c.Command! with { ExpectedContentRevision = long.MaxValue } }
        ];
        foreach (var corrupt in corruptions)
        {
            var (authority, workspaces, checkpoints, service) = AppliedRecipe();
            workspaces.ExternalReplace(workspaces.Xml.Replace("100000", "100500", StringComparison.Ordinal));
            checkpoints.ReturnUnscopedCheckpoint = true;
            Sr5CareerCustomDrugRecipeCheckpoint invalid = corrupt(checkpoints.Current!);
            checkpoints.Seed(invalid);
            AssertLockedWithoutMutation(service, authority, workspaces, checkpoints);
            Assert(checkpoints.Current == invalid && checkpoints.ClearCount == 0,
                "invalid receipt and scope evidence is retained under the original checkpoint");
        }
    }

    private static void ChangedRecipeProvenanceStaysLocked()
    {
        Action<XElement>[] corruptions =
        [
            root => root.Element("drugs")!.Elements("drug").Single().Remove(),
            root => root.Element("drugs")!.Add(new XElement(root.Element("drugs")!.Element("drug")!)),
            root => root.Add(new XElement("drugs")),
            root => root.Descendants("drug").Single().Element("name")!.Value = "Different Recipe",
            root => root.Descendants("drugcomponent").First().Element("guid")!.Value = Guid.NewGuid().ToString("D"),
            root => root.Descendants("drug").Single().Element("quantity")!.Value = "-1",
            root => root.Descendants("drug").Single().Add(new XElement("quantity", "2")),
            root => root.Add(new XElement("unrelated", new XElement("guid", root.Descendants("guid").First().Value)))
        ];
        foreach (var corrupt in corruptions)
        {
            var (authority, workspaces, checkpoints, service) = AppliedRecipe();
            XDocument later = XDocument.Parse(workspaces.Xml);
            corrupt(later.Root!);
            workspaces.ExternalReplace(later.ToString(SaveOptions.DisableFormatting));
            AssertLockedWithoutMutation(service, authority, workspaces, checkpoints);
        }
        var (malformedAuthority, malformedWorkspace, malformedCheckpoints, malformedService) = AppliedRecipe();
        malformedWorkspace.ExternalReplace("<character>");
        AssertLockedWithoutMutation(malformedService, malformedAuthority, malformedWorkspace, malformedCheckpoints);
    }

    private static void PendingReceiptAtLaterRevisionStaysLocked()
    {
        foreach (var phase in new[] { Sr5CareerCustomDrugRecipePhase.Applying, Sr5CareerCustomDrugRecipePhase.RecoveryUnknown })
        {
            var (authority, workspaces, checkpoints, service) = AppliedRecipe();
            checkpoints.Seed(checkpoints.Current! with { Phase = phase });
            workspaces.ExternalReplace(workspaces.Xml.Replace("100000", "100500", StringComparison.Ordinal));
            AssertLockedWithoutMutation(service, authority, workspaces, checkpoints);
        }
    }

    private static void StaleUndoBetweenReadsNeverReachesCore()
    {
        var (authority, workspaces, checkpoints, service) = AppliedRecipe();
        Assert(service.Load(WorkspaceId).CanUndo, "fresh receipt initially allows exact Undo");
        int reads = 0;
        workspaces.BeforeRead = () =>
        {
            if (++reads == 2)
                workspaces.ExternalReplace(workspaces.Xml.Replace("100000", "100500", StringComparison.Ordinal));
        };
        ExpectInvalid(() => service.Undo(WorkspaceId), "a save between Load and Undo rejects the stale receipt");
        Assert(authority.UndoCalls == 0 && workspaces.ReplaceCalls == 1 && authority.CommitCalls == 1,
            "stale Undo never reaches Core or the workspace CAS");
        workspaces.BeforeRead = null;
        Assert(service.Load(WorkspaceId).HasAppliedReceipt, "stale Undo does not poison a verified historical receipt");
    }

    private static void ConflictingCasCannotBecomeHistoricalReceipt()
    {
        FakeAuthority authority = new();
        FakeWorkspaceStore workspaces = new(CharacterXml(), revision: 41) { ConflictOnNextWrite = true };
        FakeCheckpointStore checkpoints = new();
        Sr5CareerCustomDrugRecipeService service = new(authority, workspaces, checkpoints);
        _ = service.UpdateSelection(WorkspaceId, ValidSelection("Conflicted Recipe"));
        _ = service.Review(WorkspaceId);
        Assert(service.Confirm(WorkspaceId).IsRecoveryUnknown, "a conflicting CAS never finalizes the recipe");
        workspaces.ExternalReplace(workspaces.Xml.Replace("100500", "100600", StringComparison.Ordinal));
        AssertLockedWithoutMutation(service, authority, workspaces, checkpoints);
    }

    private static void WrongWorkspaceAndUncleanRevisionsCannotFinish()
    {
        foreach (int scenario in Enumerable.Range(0, 4))
        {
            var (authority, workspaces, checkpoints, service) = AppliedRecipe();
            if (scenario == 0) workspaces.ReturnedWorkspaceId = new("another-runner-workspace");
            if (scenario == 1) workspaces.SetRevisions(workspaces.Revision + 1, workspaces.Revision);
            if (scenario == 2) workspaces.SetRevisions(workspaces.Revision - 1, workspaces.Revision - 1);
            if (scenario == 3)
            {
                workspaces.ExternalReplace(workspaces.Xml.Replace("100000", "100500", StringComparison.Ordinal));
                workspaces.SetRevisions(workspaces.Revision - 1, workspaces.Revision - 1);
            }
            Sr5CareerCustomDrugRecipeSnapshot result = service.Load(WorkspaceId);
            Assert(!result.HasAppliedReceipt && !result.CanUndo, "wrong workspace, dirty, rolled-back or changed same revision is locked");
            ExpectInvalid(() => service.Reopen(WorkspaceId), "invalid workspace revision cannot finish");
            ExpectInvalid(() => service.Undo(WorkspaceId), "invalid workspace revision cannot Undo");
            Assert(workspaces.ReplaceCalls == 1 && authority.CommitCalls == 1 && authority.UndoCalls == 0,
                "invalid workspace revisions cannot mutate or replay");
        }
    }

    private static (FakeAuthority, FakeWorkspaceStore, FakeCheckpointStore, Sr5CareerCustomDrugRecipeService) AppliedRecipe()
    {
        FakeAuthority authority = new();
        FakeWorkspaceStore workspaces = new(CharacterXml(), revision: 31);
        FakeCheckpointStore checkpoints = new();
        Sr5CareerCustomDrugRecipeService service = new(authority, workspaces, checkpoints);
        _ = service.UpdateSelection(WorkspaceId, ValidSelection("Historical Recipe"));
        _ = service.Review(WorkspaceId);
        Assert(service.Confirm(WorkspaceId).CanUndo, "ordinary successful recipe starts with an exact Undo receipt");
        return (authority, workspaces, checkpoints, service);
    }

    private static void AssertLockedWithoutMutation(Sr5CareerCustomDrugRecipeService service,
        FakeAuthority authority, FakeWorkspaceStore workspaces, FakeCheckpointStore checkpoints)
    {
        string xml = workspaces.Xml;
        long revision = workspaces.Revision;
        int writes = workspaces.ReplaceCalls;
        int checkpointWrites = checkpoints.History.Count;
        Assert(service.Load(WorkspaceId).IsRecoveryUnknown, "unverified historical receipt remains locked");
        ExpectInvalid(() => service.Reopen(WorkspaceId), "unverified historical receipt cannot finish");
        ExpectInvalid(() => service.Undo(WorkspaceId), "unverified historical receipt cannot Undo");
        ExpectInvalid(() => service.Confirm(WorkspaceId), "unverified historical receipt cannot replay");
        ExpectInvalid(() => service.UpdateSelection(WorkspaceId, ValidSelection("Blocked")), "unverified history cannot be edited");
        Assert(workspaces.Xml == xml && workspaces.Revision == revision && workspaces.ReplaceCalls == writes
               && authority.CommitCalls == 1 && authority.UndoCalls == 0
               && checkpoints.History.Count == checkpointWrites,
            "unverified history preserves the runner and checkpoint evidence");
    }

    private static CharacterCustomDrugSelection ValidSelection(string name)
        => new(
            name,
            GradeId,
            Quantity: 1m,
            Stolen: false,
            FreeCost: false,
            MarkupPercent: 0m,
            Components: [new(FoundationId, 1), new(BlockId, 1)]);

    private static string CharacterXml()
        => "<character><created>True</created><nuyen>100000</nuyen><drugs/></character>";

    private static void ExpectInvalid(Action action, string name)
    {
        try
        {
            action();
            throw new InvalidOperationException($"Assertion failed: {name}");
        }
        catch (InvalidOperationException exception) when (!exception.Message.StartsWith("Assertion failed", StringComparison.Ordinal))
        {
        }
    }

    private static void Assert(bool condition, string name)
    {
        if (!condition)
            throw new InvalidOperationException($"Assertion failed: {name}");
    }

    private sealed class FakeCheckpointStore : ISr5CareerCustomDrugRecipeCheckpointStore
    {
        private Sr5CareerCustomDrugRecipeCheckpoint? _checkpoint;
        public List<Sr5CareerCustomDrugRecipeCheckpoint> History { get; } = [];
        public Sr5CareerCustomDrugRecipeCheckpoint? Current => _checkpoint;
        public int ClearCount { get; private set; }
        public bool ReturnUnscopedCheckpoint { get; set; }
        public Sr5CareerCustomDrugRecipeCheckpoint? Read(CharacterWorkspaceId workspaceId)
            => ReturnUnscopedCheckpoint || _checkpoint?.WorkspaceId == workspaceId ? _checkpoint : null;
        public void Write(Sr5CareerCustomDrugRecipeCheckpoint checkpoint)
        {
            _checkpoint = checkpoint;
            History.Add(checkpoint);
        }
        public void Clear(CharacterWorkspaceId workspaceId)
        {
            _checkpoint = null;
            ClearCount++;
        }
        public void Seed(Sr5CareerCustomDrugRecipeCheckpoint checkpoint) => _checkpoint = checkpoint;
    }

    private sealed class FakeWorkspaceStore(string xml, long revision) : ISr5CareerCustomDrugWorkspaceStore
    {
        public string Xml { get; private set; } = xml;
        public long Revision { get; private set; } = revision;
        public long SavedRevision { get; private set; } = revision;
        public bool AmbiguousWrite { get; init; }
        public bool CrashAfterNextWrite { get; set; }
        public bool ConflictOnNextWrite { get; set; }
        public Func<bool>? BeforeReplace { get; init; }
        public bool ObservedPreCasAuthority { get; private set; }
        public int ReplaceCalls { get; private set; }
        public Action? BeforeRead { get; set; }
        public CharacterWorkspaceId? ReturnedWorkspaceId { get; set; }
        private bool _crashOnNextRead;

        public Sr5CareerCustomDrugWorkspaceSnapshot? Read(CharacterWorkspaceId workspaceId)
        {
            BeforeRead?.Invoke();
            if (_crashOnNextRead)
            {
                _crashOnNextRead = false;
                throw new SimulatedProcessDeathException();
            }
            return workspaceId == WorkspaceId
                ? new(ReturnedWorkspaceId ?? workspaceId, Revision, SavedRevision, new WorkspaceDocument(Xml))
                : null;
        }

        public Sr5CareerCustomDrugWorkspaceWriteResult ReplaceAndCheckpoint(
            Sr5CareerCustomDrugWorkspaceSnapshot expected,
            string characterXml)
        {
            if (ReplaceCalls++ == 0)
                ObservedPreCasAuthority = BeforeReplace?.Invoke() ?? true;
            if (ReplaceCalls == 1 && !ObservedPreCasAuthority)
                throw new InvalidOperationException("pre-CAS authority checkpoint missing");
            if (AmbiguousWrite)
                return new(false, false, Revision, SavedRevision, "write-outcome-unknown");
            if (ConflictOnNextWrite)
            {
                ConflictOnNextWrite = false;
                ExternalReplace(Xml.Replace("100000", "100500", StringComparison.Ordinal));
                return new(false, true, Revision, SavedRevision, "revision-conflict");
            }
            if (expected.ContentRevision != Revision)
                return new(false, true, Revision, SavedRevision, "revision-conflict");
            Xml = characterXml;
            Revision++;
            SavedRevision = Revision;
            if (CrashAfterNextWrite)
            {
                CrashAfterNextWrite = false;
                _crashOnNextRead = true;
            }
            return new(true, false, Revision, SavedRevision, string.Empty);
        }

        public void ExternalReplace(string replacement)
        {
            Xml = replacement;
            Revision++;
            SavedRevision = Revision;
        }

        public void SetRevisions(long content, long saved)
        {
            Revision = content;
            SavedRevision = saved;
        }
    }

    private sealed class FakeAuthority : ICharacterCustomDrugAuthority
    {
        private readonly Dictionary<string, CharacterCustomDrugCommitReceipt> _receipts = new(StringComparer.Ordinal);
        public int CommitCalls { get; private set; }
        public int LookupCalls { get; private set; }
        public int UndoCalls { get; private set; }
        public bool IncludeBlock { get; set; } = true;

        public CharacterCustomDrugPreparation Prepare(
            string characterXml,
            long contentRevision,
            CharacterCustomDrugContext context)
        {
            CharacterCustomDrugComponentSource[] components = IncludeBlock
                ? [Component(FoundationId, CharacterCustomDrugComponentCategory.Foundation, 1),
                   Component(BlockId, CharacterCustomDrugComponentCategory.Block, 2)]
                : [Component(FoundationId, CharacterCustomDrugComponentCategory.Foundation, 1)];
            return new(
                Exact: context == CharacterCustomDrugContext.Career,
                Blockers: context == CharacterCustomDrugContext.Career ? [] : [CharacterCustomDrugBlockers.NotCareer],
                context,
                CharacterCustomDrugQuotePurpose.RecipeDefinition,
                contentRevision,
                CharacterCustomDrugRules.ComputeCharacterDigest(characterXml),
                CatalogDigest: IncludeBlock ? new string('a', 64) : new string('b', 64),
                RulesDigest: new string('c', 64),
                SettingsProfileId: "sr5-test",
                AvailableNuyen: 100000m,
                new CharacterCustomDrugCalculationPolicy(true, false, false, 8, 100m, 2),
                Grades: [new(GradeId, "Standard", 1m, 0, "SR5", new string('d', 64), ["grade-standard"])],
                Components: components);
        }

        public CharacterCustomDrugQuote Quote(
            CharacterCustomDrugPreparation preparation,
            CharacterCustomDrugSelection selection)
            => CharacterCustomDrugRules.Quote(preparation, selection);

        public CharacterCustomDrugCommitResult Commit(
            string characterXml,
            long currentContentRevision,
            CharacterCustomDrugContext context,
            CharacterCustomDrugCommitCommand command)
        {
            CommitCalls++;
            CharacterCustomDrugPreparation preparation = Prepare(characterXml, currentContentRevision, context);
            CharacterCustomDrugQuote quote = Quote(preparation, command.Selection);
            if (!quote.Exact
                || command.ExpectedContentRevision != currentContentRevision
                || command.ExpectedCharacterDigest != preparation.CharacterDigest
                || command.ExpectedCatalogDigest != preparation.CatalogDigest
                || command.ExpectedRulesDigest != preparation.RulesDigest
                || command.ExpectedQuoteDigest != quote.QuoteDigest)
                return Blocked(characterXml, currentContentRevision, "stale");

            XElement drug = new("drug",
                new XElement("guid", command.NewDrugInstanceId.Value.ToString("D")),
                new XElement("name", command.Selection.Name),
                new XElement("quantity", "1"),
                new XElement("drugcomponents", command.NewComponentInstanceIds.Select(id =>
                    new XElement("drugcomponent", new XElement("guid", id.ToString("D"))))));
            XDocument document = XDocument.Parse(characterXml);
            document.Root!.Element("drugs")!.Add(drug);
            string output = document.ToString(SaveOptions.DisableFormatting);
            string outputDigest = CharacterCustomDrugRules.ComputeCharacterDigest(output);
            var unsigned = new CharacterCustomDrugCommitReceipt(
                currentContentRevision,
                currentContentRevision + 1,
                preparation.CharacterDigest,
                outputDigest,
                preparation.CatalogDigest,
                preparation.RulesDigest,
                quote.QuoteDigest,
                CharacterCustomDrugRules.ComputeCommandDigest(command),
                CharacterCustomDrugRules.ComputeIdempotencyKeyDigest(command.IdempotencyKey),
                command.NewDrugInstanceId,
                command.NewComponentInstanceIds,
                CharacterCustomDrugRules.ComputeCharacterDigest(drug.ToString(SaveOptions.DisableFormatting)),
                ReceiptDigest: string.Empty);
            CharacterCustomDrugCommitReceipt receipt = unsigned with
            {
                ReceiptDigest = CharacterCustomDrugRules.ComputeReceiptDigest(unsigned)
            };
            _receipts[command.IdempotencyKey] = receipt;
            return new(true, false, string.Empty, currentContentRevision, currentContentRevision + 1,
                preparation.CharacterDigest, outputDigest, output, receipt);
        }

        public CharacterCustomDrugCommitResult LookupReceipt(
            string characterXml,
            long currentContentRevision,
            CharacterCustomDrugContext context,
            CharacterCustomDrugCommitCommand command)
        {
            LookupCalls++;
            bool hasReceipt = _receipts.TryGetValue(
                command.IdempotencyKey,
                out CharacterCustomDrugCommitReceipt? receipt);
            bool present = hasReceipt
                           && currentContentRevision == command.ExpectedContentRevision + 1
                           && receipt!.CharacterDigest == CharacterCustomDrugRules.ComputeCharacterDigest(characterXml)
                           && characterXml.Contains(
                               command.NewDrugInstanceId.Value.ToString("D"),
                               StringComparison.Ordinal);
            return present && receipt is not null
                ? new CharacterCustomDrugCommitResult(true, true, string.Empty,
                    receipt.PreviousContentRevision, currentContentRevision,
                    receipt.PreviousCharacterDigest,
                    CharacterCustomDrugRules.ComputeCharacterDigest(characterXml),
                    characterXml,
                    receipt)
                : Blocked(characterXml, currentContentRevision, "not-applied");
        }

        public CharacterCustomDrugCommitResult Undo(
            string characterXml,
            long currentContentRevision,
            CharacterCustomDrugContext context,
            CharacterCustomDrugUndoCommand command)
        {
            UndoCalls++;
            CharacterCustomDrugCommitReceipt? receipt = command.Receipt;
            if (receipt is null
                || receipt.ContentRevision != currentContentRevision
                || receipt.CharacterDigest != CharacterCustomDrugRules.ComputeCharacterDigest(characterXml)
                || receipt.ReceiptDigest != CharacterCustomDrugRules.ComputeReceiptDigest(receipt))
                return Blocked(characterXml, currentContentRevision, "stale-undo");
            XDocument document = XDocument.Parse(characterXml);
            XElement? drug = document.Root!.Element("drugs")!.Elements("drug").SingleOrDefault(node =>
                node.Element("guid")!.Value == receipt.DrugInstanceId.Value.ToString("D"));
            if (drug is null)
                return Blocked(characterXml, currentContentRevision, "missing-receipt-node");
            drug.Remove();
            string output = document.ToString(SaveOptions.DisableFormatting);
            return new(true, false, string.Empty, currentContentRevision, currentContentRevision + 1,
                receipt.CharacterDigest,
                CharacterCustomDrugRules.ComputeCharacterDigest(output),
                output,
                Receipt: null);
        }

        private static CharacterCustomDrugComponentSource Component(
            CharacterCustomDrugComponentId id,
            CharacterCustomDrugComponentCategory category,
            int limit)
            => new(
                id,
                category == CharacterCustomDrugComponentCategory.Foundation ? "Foundation A" : "Block A",
                category,
                limit,
                AvailabilityModifier: 2,
                CharacterCustomDrugLegality.Restricted,
                CostPerLevel: 100m,
                AddictionRating: 1,
                AddictionThreshold: 1,
                SourceBook: "SR5",
                Page: "414",
                SourceNodeDigest: new string(category == CharacterCustomDrugComponentCategory.Foundation ? 'f' : '1', 64),
                SourceAnchorIds: ["source-anchor"],
                Effects: [new(1, [], [], [], [], 0, 0, 0, 0, 1)]);

        private static CharacterCustomDrugCommitResult Blocked(string xml, long revision, string reason)
        {
            string digest = CharacterCustomDrugRules.ComputeCharacterDigest(xml);
            return new(false, false, reason, revision, revision, digest, digest, xml, null);
        }
    }

    private sealed class SimulatedProcessDeathException : Exception;
}
