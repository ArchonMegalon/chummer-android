using Chummer.Android.Native;
using Chummer.Application.Characters;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;

internal static class Program
{
    private static readonly CharacterWorkspaceId WorkspaceId = new("workspace-career-cyberware");
    private static readonly CharacterCyberwareSourceId SourceId = new(
        Guid.Parse("11111111-1111-4111-8111-111111111111"));
    private static readonly CharacterCyberwareGradeId GradeId = new(
        Guid.Parse("22222222-2222-4222-8222-222222222222"));

    private static int Main()
    {
        try
        {
            DraftEditsAndRestartRestore();
            ReviewCommitRestartAndUndo();
            UnknownOutcomeNeverReplays();
            StaleReviewIsDiscarded();
            AppliedReceiptExpiresAfterOrdinarySave();
            UncertainOrDivergentPurchaseStaysLocked();
            MalformedCompletionStaysLocked();
            ExpiredUndoCannotBeRestored();
            LegacyCompletionRequiresExactVerification();
            ProductionCheckpointStorePreservesInvalidRecords();
            LegacyCatalogBindingSurvivesConsecutiveLoads();
            LegacyCatalogBindingRequiresExactVerification();
            ReceiptEssenceSurvivesColdReopen();
            UnverifiedReceiptEssenceStaysUnknown();
            Console.WriteLine("SR5 Career Cyberware purchase Android orchestration tests passed (14 scenarios).");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception);
            return 1;
        }
    }

    private static void DraftEditsAndRestartRestore()
    {
        FakeAuthority authority = new();
        FakeWorkspaceStore workspaces = new(CharacterXml(), revision: 5);
        FakeCheckpointStore checkpoints = new();
        Sr5CareerCyberwarePurchaseService first = new(authority, workspaces, checkpoints);

        Sr5CareerCyberwarePurchaseSnapshot loaded = first.Load(WorkspaceId);
        Assert(loaded.CanReview && loaded.Checkpoint is null && loaded.Notice == string.Empty,
            "new purchase has an exact preview and no restored progress notice");
        Sr5CareerCyberwarePurchaseSnapshot selected = first.UpdateSelection(loaded,
            Sr5CareerCyberwarePurchaseSelectionModel.ForSource(loaded.Preparation!.Entries.Single()));
        Assert(selected.Notice == Sr5CareerCyberwarePurchaseNotices.DraftUpdated
            && selected.Notice != Sr5CareerCyberwarePurchaseNotices.DraftRestored,
            "ordinary source selection is a draft update");
        Assert(selected.CanReview && !selected.CanConfirm,
            "source selection previews without reviewing or purchasing");

        CharacterCyberwarePurchaseSelection adjustment = selected.Selection with { MarkupPercent = 10m };
        Sr5CareerCyberwarePurchaseSnapshot adjusted = first.UpdateSelection(selected, adjustment);
        Assert(adjusted.Notice == Sr5CareerCyberwarePurchaseNotices.DraftUpdated,
            "ordinary adjustment is a draft update");
        Assert(adjusted.Selection == adjustment && adjusted.HasMatchingQuote
            && adjusted.Quote!.ChargedCost != selected.Quote!.ChargedCost,
            "adjustment refreshes the exact quote");
        Assert(adjusted.Checkpoint is { Phase: Sr5CareerCyberwarePurchasePhase.Editing,
            Command: null, Receipt: null } && !adjusted.CanConfirm,
            "draft edits persist selection without a reviewed command or receipt");
        Assert(checkpoints.Read(WorkspaceId) == adjusted.Checkpoint, "edited draft is checkpointed");

        Sr5CareerCyberwarePurchaseService restarted = new(authority, workspaces, checkpoints);
        Sr5CareerCyberwarePurchaseSnapshot restored = restarted.Load(WorkspaceId);
        Assert(restored.Notice == Sr5CareerCyberwarePurchaseNotices.DraftRestored,
            "a new service restores genuine saved progress");
        Assert(restored.NoticeAfterEdit(adjusted.Checkpoint) == Sr5CareerCyberwarePurchaseNotices.DraftUpdated,
            "refreshing the exact edit does not announce a restoration");
        Assert(restored.NoticeAfterEdit(null) == restored.Notice
            && restored.NoticeAfterEdit(selected.Checkpoint) == restored.Notice
            && restored.NoticeAfterEdit(adjusted.Checkpoint! with { BoundContentRevision = 42 }) == restored.Notice,
            "reentry, a different selection or another revision must not suppress restoration");
        var stale = restored with { Notice = Sr5CareerCyberwarePurchaseNotices.ReviewStale };
        Assert(stale.NoticeAfterEdit(adjusted.Checkpoint) == stale.Notice,
            "an ordinary edit cannot hide a recovery notice");
        Assert(restored.Selection == adjustment && restored.Checkpoint == adjusted.Checkpoint
            && restored.Quote == adjusted.Quote && restored.CanReview && !restored.CanConfirm,
            "restart preserves the exact draft without treating it as reviewed");
        Assert(authority.CommitCalls == 0 && workspaces.Xml == CharacterXml()
            && workspaces.Revision == 5 && workspaces.SavedRevision == 5,
            "draft edits and restoration do not purchase or change the runner");
    }

    private static void ReviewCommitRestartAndUndo()
    {
        FakeAuthority authority = new();
        FakeWorkspaceStore workspaces = new(CharacterXml(), revision: 7);
        FakeCheckpointStore checkpoints = new();
        Sr5CareerCyberwarePurchaseService first = new(authority, workspaces, checkpoints);

        Sr5CareerCyberwarePurchaseSnapshot loaded = first.Load(WorkspaceId);
        Assert(loaded.IsReady && loaded.Quote?.Exact == true, "initial exact quote");
        Sr5CareerCyberwarePurchaseSnapshot reviewed = first.Review(WorkspaceId);
        Assert(reviewed.CanConfirm, "separate reviewed confirmation");
        CharacterCyberwarePurchaseCommand command = reviewed.Checkpoint!.Command!;
        Assert(command.NewInstanceId.Value != Guid.Empty, "stable new instance identity");
        Assert(command.NewExpenseId != Guid.Empty, "stable new expense identity");

        Sr5CareerCyberwarePurchaseSnapshot applied = first.Confirm(WorkspaceId);
        Assert(applied.HasAppliedReceipt, "applied receipt");
        try
        {
            _ = first.Confirm(WorkspaceId);
            throw new InvalidOperationException("repeated confirmation must fail closed");
        }
        catch (InvalidOperationException exception)
            when (exception.Message.Contains("stale", StringComparison.OrdinalIgnoreCase))
        {
            // The applied checkpoint cannot become a fresh review again.
        }
        Assert(authority.CommitCalls == 1,
            "repeated confirmation must never replay the authority call");
        Assert(workspaces.Revision == 8 && workspaces.SavedRevision == 8, "atomic saved revision");
        Assert(workspaces.Xml.Contains(command.NewInstanceId.Value.ToString("D"), StringComparison.Ordinal),
            "saved exact instance");

        Sr5CareerCyberwarePurchaseService restarted = new(authority, workspaces, checkpoints);
        Sr5CareerCyberwarePurchaseSnapshot recovered = restarted.Load(WorkspaceId);
        Assert(recovered.HasAppliedReceipt, "restart receipt lookup");
        Sr5CareerCyberwarePurchaseSnapshot undone = restarted.Undo(WorkspaceId);
        Assert(undone.Notice == Sr5CareerCyberwarePurchaseNotices.UndoApplied, "receipt-bound undo");
        Assert(workspaces.Revision == 9
            && !workspaces.Xml.Contains(command.NewInstanceId.Value.ToString("D"), StringComparison.Ordinal),
            "undo exact persisted nodes");
    }

    private static void UnknownOutcomeNeverReplays()
    {
        FakeAuthority authority = new();
        FakeWorkspaceStore workspaces = new(CharacterXml(), revision: 3)
        {
            AmbiguousWrite = true
        };
        FakeCheckpointStore checkpoints = new();
        Sr5CareerCyberwarePurchaseService service = new(authority, workspaces, checkpoints);
        _ = service.Review(WorkspaceId);
        Sr5CareerCyberwarePurchaseSnapshot result = service.Confirm(WorkspaceId);
        Assert(result.IsRecoveryUnknown, "ambiguous CAS is locked");
        Assert(authority.CommitCalls == 1, "one commit invocation");

        Sr5CareerCyberwarePurchaseService restarted = new(authority, workspaces, checkpoints);
        Sr5CareerCyberwarePurchaseSnapshot recovered = restarted.Load(WorkspaceId);
        Assert(recovered.CanConfirm, "unchanged pre-commit revision resolves to not applied");
        Assert(recovered.Notice == Sr5CareerCyberwarePurchaseNotices.CommitNotApplied,
            "deterministic not-applied recovery");
        Assert(authority.CommitCalls == 1, "restart never replays commit");
    }

    private static void StaleReviewIsDiscarded()
    {
        FakeAuthority authority = new();
        FakeWorkspaceStore workspaces = new(CharacterXml(), revision: 11);
        FakeCheckpointStore checkpoints = new();
        Sr5CareerCyberwarePurchaseService service = new(authority, workspaces, checkpoints);
        Sr5CareerCyberwarePurchaseSnapshot reviewed = service.Review(WorkspaceId);
        Assert(reviewed.CanConfirm, "review is current");
        workspaces.ExternalReplace(CharacterXml().Replace("100000", "99999", StringComparison.Ordinal));

        Sr5CareerCyberwarePurchaseSnapshot rebound = service.Load(WorkspaceId);
        Assert(!rebound.CanConfirm, "stale review discarded");
        Assert(rebound.Checkpoint?.Phase == Sr5CareerCyberwarePurchasePhase.Editing,
            "rebound editing checkpoint");
        Assert(rebound.Notice == Sr5CareerCyberwarePurchaseNotices.ReviewStale,
            "stale review notice");
    }

    private static string CharacterXml()
        => "<character><created>True</created><nuyen>100000</nuyen><cyberwares/><expenses/></character>";

    private sealed record PurchaseFixture(FakeAuthority Authority, FakeWorkspaceStore Workspaces,
        FakeCheckpointStore Checkpoints, Sr5CareerCyberwarePurchaseSnapshot Applied)
    {
        public Sr5CareerCyberwarePurchaseService FreshService() => new(Authority, Workspaces, Checkpoints);
    }

    private static PurchaseFixture CompletedPurchase()
    {
        FakeAuthority authority = new();
        FakeWorkspaceStore workspaces = new(CharacterXml(), revision: 7);
        FakeCheckpointStore checkpoints = new();
        Sr5CareerCyberwarePurchaseService service = new(authority, workspaces, checkpoints);
        _ = service.Review(WorkspaceId);
        var applied = service.Confirm(WorkspaceId);
        Assert(applied.HasAppliedReceipt && applied.CanUndo && applied.CanReopen,
            "fixture starts with an original verified purchase, not a fabricated completion");
        return new(authority, workspaces, checkpoints, applied);
    }

    private static void LaterOrdinarySave(PurchaseFixture fixture)
        => fixture.Workspaces.ExternalReplace(EditXml(fixture.Workspaces.Xml, root =>
        {
            root.Element("nuyen")!.Value = "94000";
            root.Add(new XElement("notes", "A later ordinary saved edit"));
        }));

    private static string EditXml(string xml, Action<XElement> edit)
    {
        XDocument document = XDocument.Parse(xml);
        edit(document.Root!);
        return document.ToString(SaveOptions.DisableFormatting);
    }

    private static void AppliedReceiptExpiresAfterOrdinarySave()
    {
        var fixture = CompletedPurchase();
        var original = fixture.Applied.Checkpoint!;
        var receipt = original.Receipt!;
        LaterOrdinarySave(fixture);
        string savedXml = fixture.Workspaces.Xml;
        long savedRevision = fixture.Workspaces.Revision;
        int undoCalls = fixture.Authority.UndoCalls;
        var restarted = fixture.FreshService();
        var expired = restarted.Load(WorkspaceId);
        Assert(expired.HasAppliedReceipt && expired.IsUndoExpired && expired.CanReopen
            && !expired.IsRecoveryUnknown && !expired.CanUndo && !expired.CanEditSelection
            && !expired.CanConfirm && !expired.CanReview && !expired.HasMatchingQuote,
            "a later saved change retains completion, expires Undo and requires explicit reopening");
        Assert(expired.Notice == Sr5CareerCyberwarePurchaseNotices.UndoExpired
            && expired.Checkpoint == (original with { UndoExpired = true })
            && expired.Preparation!.ContentRevision == savedRevision
            && expired.Preparation.AvailableNuyen == 94000m
            && receipt.PreviousAvailableNuyen + receipt.NuyenDelta == 95000m,
            "current funds and preparation are separate from the unchanged historical receipt");
        AssertRefused(() => restarted.Undo(WorkspaceId), "expired Undo");
        AssertRefused(() => restarted.Confirm(WorkspaceId), "repeated confirmation");
        AssertRefused(() => restarted.Review(WorkspaceId), "review before closing receipt");
        AssertRefused(() => restarted.UpdateSelection(WorkspaceId, expired.Selection), "selection before closing receipt");
        Assert(fixture.Checkpoints.Read(WorkspaceId) == expired.Checkpoint,
            "refused actions retain the completed receipt");

        // Exercise the same JSON persistence shape as the actual preferences store.
        fixture.Checkpoints.Write(JsonSerializer.Deserialize<Sr5CareerCyberwarePurchaseCheckpoint>(
            JsonSerializer.Serialize(expired.Checkpoint))!);
        restarted = fixture.FreshService();
        Assert(restarted.Load(WorkspaceId).IsUndoExpired, "Undo expiry survives another fresh service");
        var captured = restarted.CaptureLoad(WorkspaceId)!;
        var pageLoad = restarted.CompleteLoad(captured, restarted.PrepareLoad(captured));
        Assert(pageLoad.IsUndoExpired && pageLoad.CanReopen && !pageLoad.CanUndo
            && pageLoad.Checkpoint == expired.Checkpoint,
            "the page's capture/prepare/complete load path exposes the same safe actions");
        AssertRefused(() => restarted.Undo(WorkspaceId), "persisted expired Undo");
        var next = restarted.Reopen(WorkspaceId);
        Assert(next.CanReview && next.CanEditSelection && next.Checkpoint!.Receipt is null
            && next.Preparation!.ContentRevision == savedRevision,
            "explicit reopening creates a current draft");
        var reviewed = restarted.Review(WorkspaceId);
        Assert(reviewed.CanConfirm && reviewed.Checkpoint!.Command!.NewInstanceId != receipt.InstanceId
            && reviewed.Checkpoint.Command.NewExpenseId != receipt.ExpenseId
            && reviewed.Checkpoint.Command.ExpectedContentRevision == savedRevision,
            "next purchase reviews with new identities against the later saved revision");
        Assert(fixture.Authority.CommitCalls == 1 && fixture.Authority.UndoCalls == undoCalls
            && fixture.Workspaces.Xml == savedXml && fixture.Workspaces.Revision == savedRevision
            && fixture.Workspaces.SavedRevision == savedRevision,
            "expiry, stale Undo refusal and next review never replay, undo or rewrite the purchase");
    }

    private static void UncertainOrDivergentPurchaseStaysLocked()
    {
        (string Name, Action<PurchaseFixture> Change)[] cases =
        [
            ("Applying is not completed", f => f.Checkpoints.Write(f.Applied.Checkpoint! with
            {
                Phase = Sr5CareerCyberwarePurchasePhase.Applying,
                BoundContentRevision = f.Applied.Checkpoint.Command!.ExpectedContentRevision,
                BoundCharacterDigest = f.Applied.Checkpoint.Command.ExpectedCharacterDigest
            })),
            ("unknown outcome is not completed", f => f.Checkpoints.Write(f.Applied.Checkpoint! with
                { Phase = Sr5CareerCyberwarePurchasePhase.RecoveryUnknown })),
            ("dirty later revision", f => f.Workspaces.SavedRevision--),
            ("same revision with divergent content", f =>
                f.Workspaces.SavedRevision = f.Workspaces.Revision = f.Applied.Checkpoint!.Receipt!.ContentRevision),
            ("older pre-purchase revision cannot reopen Applied as Reviewed", f =>
            {
                f.Workspaces.ExternalReplace(CharacterXml());
                f.Workspaces.SavedRevision = f.Workspaces.Revision = f.Applied.Checkpoint!.Command!.ExpectedContentRevision;
            }),
            ("later pre-purchase content", f => f.Workspaces.ExternalReplace(CharacterXml())),
            ("replacement workspace", f => f.Workspaces.Incarnation = "replacement"),
            ("missing incarnation", f => f.Workspaces.Incarnation = null),
            ("foreign workspace response", f => f.Workspaces.ReturnedWorkspaceId = new("other-workspace")),
            ("unavailable preparation", f => f.Authority.ExactPreparation = false),
            ("changed catalog", f => f.Authority.CatalogDigest = new string('e', 64)),
            ("missing implant", f => f.Workspaces.ExternalReplace(EditXml(f.Workspaces.Xml,
                root => root.Element("cyberwares")!.RemoveNodes()))),
            ("altered implant", f => f.Workspaces.ExternalReplace(EditXml(f.Workspaces.Xml,
                root => root.Element("cyberwares")!.Element("cyberware")!.Add(new XElement("changed", true))))),
            ("duplicate implant", f => f.Workspaces.ExternalReplace(EditXml(f.Workspaces.Xml,
                root => root.Element("cyberwares")!.Add(new XElement(root.Element("cyberwares")!.Element("cyberware")!))))),
            ("missing expense", f => f.Workspaces.ExternalReplace(EditXml(f.Workspaces.Xml,
                root => root.Element("expenses")!.RemoveNodes()))),
            ("altered expense", f => f.Workspaces.ExternalReplace(EditXml(f.Workspaces.Xml,
                root => root.Element("expenses")!.Element("expense")!.Element("amount")!.Value = "-1"))),
            ("duplicate expense", f => f.Workspaces.ExternalReplace(EditXml(f.Workspaces.Xml,
                root => root.Element("expenses")!.Add(new XElement(root.Element("expenses")!.Element("expense")!)))))
        ];
        foreach (var (name, change) in cases)
        {
            var fixture = CompletedPurchase();
            LaterOrdinarySave(fixture);
            change(fixture);
            AssertLocked(fixture, name);
        }
    }

    private static void MalformedCompletionStaysLocked()
    {
        (string Name, Func<Sr5CareerCyberwarePurchaseCheckpoint, Sr5CareerCyberwarePurchaseCheckpoint> Change)[] cases =
        [
            ("foreign checkpoint", c => c with { WorkspaceId = new("other-workspace") }),
            ("wrong schema", c => c with { SchemaId = "unknown" }),
            ("unknown phase", c => c with { Phase = (Sr5CareerCyberwarePurchasePhase)999 }),
            ("receipt in Editing", c => c with { Phase = Sr5CareerCyberwarePurchasePhase.Editing }),
            ("missing checkpoint selection", c => c with { Selection = null! }),
            ("missing command", c => c with { Command = null }),
            ("missing receipt", c => c with { Receipt = null }),
            ("legacy completion without incarnation", c => c with { WorkspaceIncarnationId = null }),
            ("wrong completed revision", c => c with { BoundContentRevision = c.BoundContentRevision + 1 }),
            ("wrong completed character", c => c with { BoundCharacterDigest = new string('e', 64) }),
            ("wrong completed catalog", c => c with { BoundCatalogDigest = new string('e', 64) }),
            ("unattributed command", c => c with { Command = c.Command! with { NewExpenseId = Guid.NewGuid() } }),
            ("missing receipt selection", c => c with { Receipt = c.Receipt! with { Selection = null! } }),
            ("bad receipt digest", c => c with { Receipt = c.Receipt! with { ReceiptDigest = new string('0', 64) } }),
            ("invalid receipt revision", c => c with { Receipt = Seal(c.Receipt! with { PreviousContentRevision = -1 }) }),
            ("changed receipt price with valid digest", c => c with { Receipt = Seal(c.Receipt! with { NuyenDelta = -1m }) }),
            ("noncanonical evidence digest", c => c with { Receipt = Seal(c.Receipt! with { CyberwareXmlDigest = "invalid" }) }),
            ("invalid instance identity", c => c with
            {
                Command = c.Command! with { NewInstanceId = new(Guid.Empty) },
                Receipt = Seal(c.Receipt! with { InstanceId = new(Guid.Empty) })
            })
        ];
        foreach (var (name, change) in cases)
        {
            var fixture = CompletedPurchase();
            LaterOrdinarySave(fixture);
            fixture.Checkpoints.ReturnCheckpointForAnyWorkspace = true;
            fixture.Checkpoints.Write(change(fixture.Applied.Checkpoint!));
            AssertLocked(fixture, name);
        }

        static CharacterCyberwarePurchaseUndoReceipt Seal(CharacterCyberwarePurchaseUndoReceipt receipt)
            => receipt with { ReceiptDigest = CharacterCyberwarePurchaseRules.ComputeUndoReceiptDigest(receipt) };
    }

    private static void ExpiredUndoCannotBeRestored()
    {
        var fixture = CompletedPurchase();
        string appliedXml = fixture.Workspaces.Xml;
        LaterOrdinarySave(fixture);
        Assert(fixture.FreshService().Load(WorkspaceId).IsUndoExpired, "expiry recorded");
        fixture.Workspaces.ExternalReplace(appliedXml);
        fixture.Workspaces.SavedRevision = fixture.Workspaces.Revision = fixture.Applied.Checkpoint!.Receipt!.ContentRevision;
        AssertLocked(fixture, "a rollback to the exact old XML/revision cannot restore expired Undo");
        Assert(fixture.Checkpoints.Read(WorkspaceId)!.UndoExpired, "expired receipt remains durable after rollback refusal");
    }

    private static void LegacyCompletionRequiresExactVerification()
    {
        var fixture = CompletedPurchase();
        fixture.Checkpoints.Write(fixture.Applied.Checkpoint! with { WorkspaceIncarnationId = null });
        var verified = fixture.FreshService().Load(WorkspaceId);
        Assert(verified.CanUndo && !verified.IsUndoExpired
            && verified.Checkpoint!.WorkspaceIncarnationId == fixture.Workspaces.Incarnation,
            "an exact receipt read can bind a legacy completion to this workspace incarnation");
        LaterOrdinarySave(fixture);
        var expired = fixture.FreshService().Load(WorkspaceId);
        Assert(expired.IsUndoExpired && expired.CanReopen && !expired.CanUndo,
            "the verified legacy completion can later expire Undo without locking another purchase");
    }

    private static PreferencesSr5CareerCyberwarePurchaseCheckpointStore ProductionStore()
    {
        Preferences.Default = new MemoryPreferences();
        return new(new CareerCommerceOwnerAdmission());
    }

    private static string PreferenceKey => new CareerCommerceOwnerAdmission().CheckpointKey(
        "chummer.android.sr5-career-cyberware-purchase.v1.", WorkspaceId);

    private static void ProductionCheckpointStorePreservesInvalidRecords()
    {
        var fixture = CompletedPurchase();
        var applied = fixture.Applied.Checkpoint!;
        var editing = applied with
        {
            Phase = Sr5CareerCyberwarePurchasePhase.Editing, Receipt = null, Command = null
        };
        var store = ProductionStore();
        var service = new Sr5CareerCyberwarePurchaseService(fixture.Authority, fixture.Workspaces, store);
        Assert(store.Read(WorkspaceId) is null && service.Load(WorkspaceId).CanReview,
            "only an absent preference is a fresh draft");
        store.Write(editing);
        Assert(store.Read(WorkspaceId) == editing && service.Load(WorkspaceId).CanReview,
            "production adapter still restores a valid draft");
        var reviewed = service.Review(WorkspaceId);
        Assert(service.Load(WorkspaceId).CanConfirm, "production adapter retains a valid review");
        var captured = service.CaptureLoad(WorkspaceId)!;
        var prepared = service.PrepareLoad(captured);

        (string Name, string Payload)[] cases =
        [
            ("empty", ""), ("whitespace", " \r\n\t"), ("malformed JSON", "{broken"),
            ("JSON null", "null"), ("array", "[]"), ("missing object fields", "{}"),
            ("foreign workspace", JsonSerializer.Serialize(applied with { WorkspaceId = new("other-workspace") })),
            ("wrong schema", JsonSerializer.Serialize(applied with { SchemaId = "unknown" })),
            ("null selection", JsonSerializer.Serialize(applied with { Selection = null! })),
            ("unknown phase", JsonSerializer.Serialize(applied with { Phase = (Sr5CareerCyberwarePurchasePhase)999 })),
            ("receipt in Editing", JsonSerializer.Serialize(applied with { Phase = Sr5CareerCyberwarePurchasePhase.Editing })),
            ("missing command", JsonSerializer.Serialize(applied with { Command = null })),
            ("missing receipt", JsonSerializer.Serialize(applied with { Receipt = null })),
            ("invalid binding", JsonSerializer.Serialize(editing with { BoundCatalogDigest = null! })),
            ("malformed unknown outcome", JsonSerializer.Serialize(applied with { Phase = Sr5CareerCyberwarePurchasePhase.RecoveryUnknown, Command = null, Receipt = null })),
            ("unresolved unknown outcome", JsonSerializer.Serialize(applied with { Phase = Sr5CareerCyberwarePurchasePhase.RecoveryUnknown, Receipt = null })),
            .. new[] { "SchemaId", "WorkspaceId", "BoundContentRevision", "BoundCharacterDigest",
                "BoundCatalogDigest", "Selection", "Phase", "Command", "Receipt" }
                .Select(field => ("omitted " + field, WithoutField(editing, field)))
        ];
        int commitCalls = fixture.Authority.CommitCalls;
        int undoCalls = fixture.Authority.UndoCalls;
        string xml = fixture.Workspaces.Xml;
        long revision = fixture.Workspaces.Revision;
        long savedRevision = fixture.Workspaces.SavedRevision;
        foreach (var (name, payload) in cases)
        {
            Preferences.Default.Set(PreferenceKey, payload);
            int writes = Preferences.Default.Writes;
            int removes = Preferences.Default.Removes;
            Assert(store.Read(WorkspaceId) is not null, name + " is not an absent preference");
            var fresh = new Sr5CareerCyberwarePurchaseService(fixture.Authority, fixture.Workspaces, store);
            AssertBlocked(fresh.Load(WorkspaceId), name);
            AssertBlocked(fresh.Load(WorkspaceId), name + " repeated read");
            AssertBlocked(service.CompleteLoad(captured, prepared), name + " page completion");
            AssertRefused(() => fresh.Review(WorkspaceId), name + " review");
            AssertRefused(() => fresh.Confirm(WorkspaceId), name + " confirm");
            AssertRefused(() => fresh.Undo(WorkspaceId), name + " Undo");
            AssertRefused(() => fresh.Reopen(WorkspaceId), name + " reopen");
            AssertRefused(() => fresh.UpdateSelection(WorkspaceId, applied.Selection), name + " selection");
            AssertRefused(() => service.UpdateSelection(reviewed, applied.Selection), name + " retained selector");
            Assert(Preferences.Default.ContainsKey(PreferenceKey)
                && Preferences.Default.Get(PreferenceKey, "missing") == payload
                && Preferences.Default.Writes == writes && Preferences.Default.Removes == removes,
                name + " preserves the exact preference bytes without a write or clear");
        }
        Assert(fixture.Authority.CommitCalls == commitCalls && fixture.Authority.UndoCalls == undoCalls
            && fixture.Workspaces.Xml == xml && fixture.Workspaces.Revision == revision
            && fixture.Workspaces.SavedRevision == savedRevision,
            "invalid production records cause no commit, undo projection or workspace write");

        static string WithoutField(Sr5CareerCyberwarePurchaseCheckpoint checkpoint, string field)
        {
            var json = JsonSerializer.SerializeToNode(checkpoint)!.AsObject();
            json.Remove(field);
            return json.ToJsonString();
        }

        static void AssertBlocked(Sr5CareerCyberwarePurchaseSnapshot snapshot, string name)
            => Assert(snapshot.IsRecoveryUnknown && !snapshot.IsReady && !snapshot.CanEditSelection
                && !snapshot.CanReview && !snapshot.CanConfirm && !snapshot.CanUndo && !snapshot.CanReopen,
                name + " blocks the coordinator readiness check and all page actions");
    }

    private static void LegacyCatalogBindingSurvivesConsecutiveLoads()
    {
        // The authority double issues the receipt before the catalog changes.
        // This tests Android orchestration, not Core's frozen v1 catalog projection.
        foreach (bool previouslyRebound in new[] { false, true })
        foreach (bool undo in new[] { false, true })
        {
            var fixture = CompletedPurchase();
            var receipt = fixture.Applied.Checkpoint!.Receipt!;
            fixture.Authority.LegacyCatalogDigest = receipt.CatalogDigest;
            fixture.Authority.CatalogDigest = new string('e', 64);
            var store = ProductionStore();
            store.Write(fixture.Applied.Checkpoint with
            {
                BoundCatalogDigest = previouslyRebound ? fixture.Authority.CatalogDigest : receipt.CatalogDigest
            });
            var service = new Sr5CareerCyberwarePurchaseService(fixture.Authority, fixture.Workspaces, store);
            string xml = fixture.Workspaces.Xml;
            long revision = fixture.Workspaces.Revision;
            var verified = service.Load(WorkspaceId);
            string normalized = Preferences.Default.Get(PreferenceKey, "missing");
            Assert(verified.CanUndo && verified.CanReopen && !verified.IsUndoExpired
                && verified.Preparation!.CatalogDigest != receipt.CatalogDigest
                && verified.ReceiptInstalledEssence is null
                && verified.Checkpoint!.BoundCatalogDigest == receipt.CatalogDigest
                && verified.Checkpoint.BoundContentRevision == receipt.ContentRevision
                && verified.Checkpoint.BoundCharacterDigest == receipt.CharacterDigest,
                "exact verification retains all receipt-bound completion fields");
            int verifiedCalls = fixture.Authority.UndoCalls;
            var restarted = new Sr5CareerCyberwarePurchaseService(fixture.Authority, fixture.Workspaces, store);
            var next = restarted.Load(WorkspaceId);
            var captured = restarted.CaptureLoad(WorkspaceId)!;
            var page = restarted.CompleteLoad(captured, restarted.PrepareLoad(captured));
            Assert(next.CanUndo && next.CanReopen && page.CanUndo && page.CanReopen
                && next.ReceiptInstalledEssence is null && page.ReceiptInstalledEssence is null
                && next.Checkpoint == verified.Checkpoint && page.Checkpoint == verified.Checkpoint
                && Preferences.Default.Get(PreferenceKey, "missing") == normalized
                && fixture.Authority.UndoCalls == verifiedCalls + 2,
                "consecutive loads reverify without changing the coordinator's checkpoint identity");
            Assert(fixture.Authority.CommitCalls == 1 && fixture.Workspaces.Xml == xml
                && fixture.Workspaces.Revision == revision && fixture.Workspaces.SavedRevision == revision,
                "legacy verification neither replays the purchase nor writes projected Undo XML");
            if (undo)
                Assert(restarted.Undo(WorkspaceId).Notice == Sr5CareerCyberwarePurchaseNotices.UndoApplied,
                    "explicit Undo still works after the coordinator and service reloads");
            else
                Assert(restarted.Reopen(WorkspaceId).CanReview && fixture.Workspaces.Xml == xml
                    && fixture.Workspaces.Revision == revision,
                    "explicit Reopen still works after the coordinator and service reloads");
        }
    }

    private static void LegacyCatalogBindingRequiresExactVerification()
    {
        foreach (string change in new[] { "Core refused", "wrong catalog binding", "wrong revision binding", "wrong character binding", "later save", "foreign incarnation" })
        {
            var fixture = CompletedPurchase();
            var receipt = fixture.Applied.Checkpoint!.Receipt!;
            fixture.Authority.LegacyCatalogDigest = receipt.CatalogDigest;
            fixture.Authority.CatalogDigest = new string('e', 64);
            var checkpoint = fixture.Applied.Checkpoint with { BoundCatalogDigest = fixture.Authority.CatalogDigest };
            switch (change)
            {
                case "Core refused": fixture.Authority.RejectUndo = true; break;
                case "wrong catalog binding": checkpoint = checkpoint with { BoundCatalogDigest = new string('f', 64) }; break;
                case "wrong revision binding": checkpoint = checkpoint with { BoundContentRevision = checkpoint.BoundContentRevision + 1 }; break;
                case "wrong character binding": checkpoint = checkpoint with { BoundCharacterDigest = new string('f', 64) }; break;
                case "later save": LaterOrdinarySave(fixture); break;
                case "foreign incarnation": fixture.Workspaces.Incarnation = "replacement"; break;
            }
            var store = ProductionStore();
            store.Write(checkpoint);
            string payload = Preferences.Default.Get(PreferenceKey, "missing");
            int writes = Preferences.Default.Writes;
            string xml = fixture.Workspaces.Xml;
            long revision = fixture.Workspaces.Revision;
            var service = new Sr5CareerCyberwarePurchaseService(fixture.Authority, fixture.Workspaces, store);
            Assert(service.Load(WorkspaceId).IsRecoveryUnknown, change + " cannot normalize a legacy binding");
            AssertRefused(() => service.Reopen(WorkspaceId), change + " legacy reopen");
            AssertRefused(() => service.Undo(WorkspaceId), change + " legacy Undo");
            AssertRefused(() => service.Confirm(WorkspaceId), change + " legacy confirm");
            Assert(Preferences.Default.Get(PreferenceKey, "missing") == payload
                && Preferences.Default.Writes == writes && Preferences.Default.Removes == 0
                && fixture.Workspaces.Xml == xml && fixture.Workspaces.Revision == revision
                && fixture.Authority.CommitCalls == 1,
                change + " retains original binding and does not replay or mutate");
        }
    }

    private static void AssertLocked(PurchaseFixture fixture, string name)
    {
        var retained = fixture.Checkpoints.Read(WorkspaceId);
        string xml = fixture.Workspaces.Xml;
        long revision = fixture.Workspaces.Revision;
        long savedRevision = fixture.Workspaces.SavedRevision;
        int undoCalls = fixture.Authority.UndoCalls;
        var service = fixture.FreshService();
        var loaded = service.Load(WorkspaceId);
        Assert(!loaded.CanReopen && !loaded.CanUndo && !loaded.CanReview && !loaded.CanConfirm
            && !loaded.CanEditSelection && !loaded.IsUndoExpired && loaded.ReceiptInstalledEssence is null,
            name + " stays locked without an unverified Essence display");
        AssertRefused(() => service.Reopen(WorkspaceId), name + " reopen");
        AssertRefused(() => service.Undo(WorkspaceId), name + " Undo");
        AssertRefused(() => service.Review(WorkspaceId), name + " review");
        AssertRefused(() => service.Confirm(WorkspaceId), name + " confirm");
        AssertRefused(() => service.UpdateSelection(WorkspaceId, fixture.Applied.Selection), name + " selection");
        Assert(fixture.Checkpoints.Read(WorkspaceId)?.Receipt == retained?.Receipt
            && fixture.Checkpoints.Read(WorkspaceId)?.Command == retained?.Command,
            name + " retains unresolved evidence");
        Assert(fixture.Authority.CommitCalls == 1 && fixture.Authority.UndoCalls == undoCalls
            && fixture.Workspaces.Xml == xml && fixture.Workspaces.Revision == revision
            && fixture.Workspaces.SavedRevision == savedRevision, name + " performs no replay or write");
    }

    private static void ReceiptEssenceSurvivesColdReopen()
    {
        foreach (bool laterSave in new[] { false, true })
        foreach (bool pageLoad in new[] { false, true })
        {
            var fixture = CompletedPurchase();
            var receipt = fixture.Applied.Checkpoint!.Receipt!;
            var originalPreparation = fixture.Authority.QuoteRequests.First().Preparation;
            var originalQuote = CharacterCyberwarePurchaseRules.Quote(originalPreparation, receipt.Selection);
            Assert(originalQuote.Exact && originalQuote.QuoteDigest == receipt.QuoteDigest
                && fixture.Applied.ReceiptInstalledEssence == originalQuote.InstalledEssence,
                "the immediate receipt displays only the verified original Core Essence");
            if (laterSave) LaterOrdinarySave(fixture);

            // Persist only the existing checkpoint schema; no snapshot or quote
            // survives into the new service, authority or workspace store.
            var store = ProductionStore();
            store.Write(fixture.Applied.Checkpoint);
            string payload = Preferences.Default.Get(PreferenceKey, "missing");
            Assert(!payload.Contains("ReceiptInstalledEssence", StringComparison.Ordinal),
                "display data is not added to durable receipt storage");
            FakeAuthority authority = new() { EssenceHoleRating = 50, EssenceAntiHoleRating = 20 };
            FakeWorkspaceStore workspaces = new(fixture.Workspaces.Xml, fixture.Workspaces.Revision);
            var restarted = new Sr5CareerCyberwarePurchaseService(authority, workspaces,
                new PreferencesSr5CareerCyberwarePurchaseCheckpointStore(new CareerCommerceOwnerAdmission()));
            var loaded = LoadReceipt(restarted, pageLoad);
            Assert(loaded.ReceiptInstalledEssence == originalQuote.InstalledEssence
                && loaded.HasAppliedReceipt && loaded.CanReopen && loaded.IsUndoExpired == laterSave
                && loaded.CanUndo == !laterSave && !loaded.CanConfirm && !loaded.CanReview,
                "cold reopen retains historical Essence without changing receipt actions");
            var historical = authority.QuoteRequests.Single(request =>
                request.Preparation.ContentRevision == receipt.PreviousContentRevision);
            Assert(historical.Selection == receipt.Selection
                && historical.Preparation.CharacterDigest == receipt.PreviousCharacterDigest
                && historical.Preparation.CatalogDigest == receipt.CatalogDigest
                && historical.Preparation.AvailableNuyen == receipt.PreviousAvailableNuyen
                && historical.Preparation.EssenceHoleRating == receipt.PreviousEssenceHoleRating
                && historical.Preparation.EssenceAntiHoleRating == receipt.PreviousEssenceAntiHoleRating
                && loaded.Preparation!.AvailableNuyen != receipt.PreviousAvailableNuyen
                && loaded.Preparation.EssenceHoleRating != receipt.PreviousEssenceHoleRating
                && loaded.Preparation.EssenceAntiHoleRating != receipt.PreviousEssenceAntiHoleRating
                && loaded.Quote!.QuoteDigest != receipt.QuoteDigest,
                "Core receives the exact historical selection, balances and holes, never the current quote");
            Assert(authority.PrepareCalls == 1 && authority.QuoteRequests.Count == 2
                && authority.UndoCalls == (laterSave ? 0 : 1) && authority.CommitCalls == 0
                && workspaces.Xml == fixture.Workspaces.Xml && workspaces.Revision == fixture.Workspaces.Revision,
                "receipt display adds no duplicate preparation, historical quote, Undo proof or workspace write");

            var again = LoadReceipt(restarted, pageLoad);
            Assert(again.ReceiptInstalledEssence == loaded.ReceiptInstalledEssence
                && again.Checkpoint == loaded.Checkpoint && authority.PrepareCalls == 2
                && authority.QuoteRequests.Count == 4 && authority.UndoCalls == (laterSave ? 0 : 2),
                "consecutive loads reverify the display while reusing each load's receipt proof");
        }
    }

    private static Sr5CareerCyberwarePurchaseSnapshot LoadReceipt(
        Sr5CareerCyberwarePurchaseService service, bool pageLoad)
    {
        if (!pageLoad) return service.Load(WorkspaceId);
        var captured = service.CaptureLoad(WorkspaceId)!;
        return service.CompleteLoad(captured, service.PrepareLoad(captured));
    }

    private static void UnverifiedReceiptEssenceStaysUnknown()
    {
        (string Name, Func<CharacterCyberwarePurchaseQuote, CharacterCyberwarePurchaseQuote> Change)[] cases =
        [
            ("inexact history", quote => quote with { Exact = false }),
            ("wrong quote digest", quote => quote with { QuoteDigest = new string('f', 64) }),
            ("wrong source", quote => quote with { SourceId = new(Guid.NewGuid()) }),
            ("wrong grade", quote => quote with { GradeId = new(Guid.NewGuid()) }),
            ("wrong rating", quote => quote with { Rating = quote.Rating + 1 }),
            ("wrong nuyen delta", quote => quote with { NuyenDelta = -1m }),
            ("wrong charged amount", quote => quote with { ChargedCost = quote.ChargedCost + 1m }),
            ("invalid Essence", quote => quote with { InstalledEssence = -1m }),
            ("unsupported history", _ => throw new NotSupportedException("historical quote unavailable")),
            ("malformed history", _ => throw new FormatException("invalid historical value"))
        ];
        foreach (var (name, change) in cases)
        {
            var fixture = CompletedPurchase();
            var checkpoint = fixture.Applied.Checkpoint!;
            fixture.Authority.QuoteOverride = (preparation, quote) =>
                preparation.ContentRevision == checkpoint.Receipt!.PreviousContentRevision ? change(quote) : quote;
            var loaded = fixture.FreshService().Load(WorkspaceId);
            Assert(loaded.ReceiptInstalledEssence is null && loaded.Quote is { Exact: true }
                && loaded.HasAppliedReceipt && loaded.CanUndo && loaded.CanReopen && !loaded.IsUndoExpired
                && loaded.Checkpoint == checkpoint && fixture.Workspaces.Revision == checkpoint.Receipt!.ContentRevision
                && fixture.Authority.CommitCalls == 1,
                name + " keeps the unknown display despite a current quote, without changing receipt actions");
        }

        // Expiry's existing decision must not be tightened by display-only
        // selection/amount checks, and its historical quote must be reused.
        foreach (var (name, change) in cases.Where(test => test.Name is
            "wrong source" or "wrong grade" or "wrong rating" or "wrong charged amount" or "invalid Essence"))
        {
            var fixture = CompletedPurchase();
            LaterOrdinarySave(fixture);
            var receipt = fixture.Applied.Checkpoint!.Receipt!;
            fixture.Authority.QuoteRequests.Clear();
            fixture.Authority.QuoteOverride = (preparation, quote) =>
                preparation.ContentRevision == receipt.PreviousContentRevision ? change(quote) : quote;
            var loaded = fixture.FreshService().Load(WorkspaceId);
            Assert(loaded.IsUndoExpired && loaded.CanReopen && !loaded.CanUndo
                && loaded.ReceiptInstalledEssence is null
                && fixture.Authority.QuoteRequests.Count(request =>
                    request.Preparation.ContentRevision == receipt.PreviousContentRevision) == 1,
                name + " cannot change Undo expiry or trigger a second historical quote");
        }
    }

    private static void AssertRefused(Action action, string name)
    {
        try { action(); }
        catch (InvalidOperationException) { return; }
        throw new InvalidOperationException("Expected refusal: " + name);
    }

    private static void Assert(bool condition, string name)
    {
        if (!condition)
            throw new InvalidOperationException($"Assertion failed: {name}");
    }

    private sealed class FakeCheckpointStore : ISr5CareerCyberwarePurchaseCheckpointStore
    {
        private Sr5CareerCyberwarePurchaseCheckpoint? _checkpoint;
        public bool ReturnCheckpointForAnyWorkspace { get; set; }
        public Sr5CareerCyberwarePurchaseCheckpoint? Read(CharacterWorkspaceId workspaceId)
            => ReturnCheckpointForAnyWorkspace || _checkpoint?.WorkspaceId == workspaceId ? _checkpoint : null;
        public void Write(Sr5CareerCyberwarePurchaseCheckpoint checkpoint) => _checkpoint = checkpoint;
        public void Clear(CharacterWorkspaceId workspaceId) => _checkpoint = null;
    }

    private sealed class FakeWorkspaceStore(string xml, long revision) : ISr5CareerCyberwareWorkspaceStore
    {
        public string Xml { get; private set; } = xml;
        public long Revision { get; set; } = revision;
        public long SavedRevision { get; set; } = revision;
        public string? Incarnation { get; set; } = "original-workspace";
        public CharacterWorkspaceId ReturnedWorkspaceId { get; set; } = WorkspaceId;
        public bool AmbiguousWrite { get; init; }

        public Sr5CareerCyberwareWorkspaceSnapshot? Read(CharacterWorkspaceId workspaceId)
            => workspaceId == WorkspaceId
                ? new(ReturnedWorkspaceId, Revision, SavedRevision, Document(Xml)) { WorkspaceIncarnationId = Incarnation }
                : null;

        public Sr5CareerCyberwareWorkspaceWriteResult ReplaceAndCheckpoint(
            Sr5CareerCyberwareWorkspaceSnapshot expected,
            string characterXml)
        {
            if (AmbiguousWrite)
                return new(false, false, Revision, SavedRevision, "write-outcome-unknown");
            if (expected.ContentRevision != Revision)
                return new(false, true, Revision, SavedRevision, "revision-conflict");
            Xml = characterXml;
            Revision++;
            SavedRevision = Revision;
            return new(true, false, Revision, SavedRevision, string.Empty);
        }

        public void ExternalReplace(string replacement)
        {
            Xml = replacement;
            Revision++;
            SavedRevision = Revision;
        }

        private static WorkspaceDocument Document(string content) => new(content);
    }

    private sealed class FakeAuthority : ICharacterCyberwarePurchaseAuthority
    {
        public int PrepareCalls { get; private set; }
        public List<(CharacterCyberwarePurchasePreparation Preparation, CharacterCyberwarePurchaseSelection Selection)>
            QuoteRequests { get; } = [];
        public Func<CharacterCyberwarePurchasePreparation, CharacterCyberwarePurchaseQuote,
            CharacterCyberwarePurchaseQuote>? QuoteOverride { get; set; }
        public int? EssenceHoleRating { get; init; }
        public int? EssenceAntiHoleRating { get; init; }
        public int CommitCalls { get; private set; }
        public int UndoCalls { get; private set; }
        public bool ExactPreparation { get; set; } = true;
        public string CatalogDigest { get; set; } = new string('a', 64);
        public string? LegacyCatalogDigest { get; set; }
        public bool RejectUndo { get; set; }

        public CharacterCyberwarePurchasePreparation Prepare(string characterXml, long contentRevision)
        {
            PrepareCalls++;
            decimal nuyen = decimal.Parse(XDocument.Parse(characterXml).Root!.Element("nuyen")!.Value,
                CultureInfo.InvariantCulture);
            return new(
                Exact: ExactPreparation,
                Blockers: ExactPreparation ? [] : ["preparation-unavailable"],
                contentRevision,
                CharacterCyberwarePurchaseRules.ComputeCharacterDigest(characterXml),
                CatalogDigest: CatalogDigest,
                SettingsProfileId: "sr5-test",
                CyberwareXmlDigest: new string('b', 64),
                AvailableNuyen: nuyen,
                ExCon: false,
                EssenceHoleRating: EssenceHoleRating,
                EssenceAntiHoleRating: EssenceAntiHoleRating,
                new CharacterCyberwarePurchaseSettings(false, false, 1m, false, 1m, 2, false, []),
                Entries:
                [
                    new CharacterCyberwarePurchaseCatalogEntry(
                        SourceId,
                        "Simrig",
                        "Headware",
                        "0.1",
                        "[0]",
                        "6",
                        "5000",
                        "SR5",
                        "452",
                        true,
                        string.Empty,
                        [],
                        [new CharacterCyberwarePurchaseGrade(GradeId, "Standard", 1m, 1m, 0)])
                ],
                Exclusions: []);
        }

        public CharacterCyberwarePurchaseQuote Quote(
            CharacterCyberwarePurchasePreparation preparation,
            CharacterCyberwarePurchaseSelection selection)
        {
            QuoteRequests.Add((preparation, selection));
            var quote = CharacterCyberwarePurchaseRules.Quote(preparation, selection);
            return QuoteOverride is null ? quote : QuoteOverride(preparation, quote);
        }

        public CharacterCyberwarePurchaseCommitResult Commit(
            string characterXml,
            long currentContentRevision,
            CharacterCyberwarePurchaseCommand command)
        {
            CommitCalls++;
            CharacterCyberwarePurchasePreparation preparation = Prepare(characterXml, currentContentRevision);
            CharacterCyberwarePurchaseQuote quote = Quote(preparation, command.Selection);
            if (!quote.Exact
                || command.ExpectedContentRevision != currentContentRevision
                || command.ExpectedCharacterDigest != preparation.CharacterDigest
                || command.ExpectedCatalogDigest != preparation.CatalogDigest
                || command.ExpectedQuoteDigest != quote.QuoteDigest)
            {
                return Blocked(characterXml, currentContentRevision, "stale");
            }

            // Evidence-shaped test nodes, not a second rules implementation.
            XElement ware = new("cyberware", new XElement("guid", command.NewInstanceId.Value.ToString("D")),
                new XElement("sourceid", command.Selection.SourceId.Value.ToString("D")));
            XElement expense = new("expense", new XElement("guid", command.NewExpenseId.ToString("D")),
                new XElement("amount", quote.NuyenDelta.ToString(CultureInfo.InvariantCulture)),
                new XElement("instance", command.NewInstanceId.Value.ToString("D")));
            string output = EditXml(characterXml, root =>
            {
                root.Element("cyberwares")!.Add(ware);
                root.Element("expenses")!.Add(expense);
                root.Element("nuyen")!.Value = (preparation.AvailableNuyen + quote.NuyenDelta).ToString(CultureInfo.InvariantCulture);
            });
            string outputDigest = CharacterCyberwarePurchaseRules.ComputeCharacterDigest(output);
            var unsigned = new CharacterCyberwarePurchaseUndoReceipt(
                currentContentRevision + 1,
                outputDigest,
                currentContentRevision,
                preparation.CharacterDigest,
                preparation.AvailableNuyen,
                null,
                null,
                preparation.CatalogDigest,
                quote.QuoteDigest,
                command.Selection.SourceId,
                command.Selection.GradeId,
                command.Selection,
                command.NewInstanceId,
                command.NewExpenseId,
                command.ExpenseDate,
                quote.NuyenDelta,
                CharacterCyberwarePurchaseRules.ComputeCharacterDigest(ware.ToString(SaveOptions.DisableFormatting)),
                CharacterCyberwarePurchaseRules.ComputeCharacterDigest(expense.ToString(SaveOptions.DisableFormatting)),
                string.Empty);
            CharacterCyberwarePurchaseUndoReceipt receipt = unsigned with
            {
                ReceiptDigest = CharacterCyberwarePurchaseRules.ComputeUndoReceiptDigest(unsigned)
            };
            return new(
                true,
                string.Empty,
                currentContentRevision,
                currentContentRevision + 1,
                preparation.CharacterDigest,
                outputDigest,
                output,
                command.NewInstanceId,
                command.NewExpenseId,
                quote.NuyenDelta,
                0m,
                preparation.CatalogDigest,
                quote.QuoteDigest,
                receipt);
        }

        public CharacterCyberwarePurchaseCommitResult Undo(
            string characterXml,
            long currentContentRevision,
            CharacterCyberwarePurchaseUndoCommand command)
        {
            UndoCalls++;
            CharacterCyberwarePurchaseUndoReceipt? receipt = command.Receipt;
            if (RejectUndo || receipt is null
                || receipt.CatalogDigest != CatalogDigest && receipt.CatalogDigest != LegacyCatalogDigest
                || receipt.ContentRevision != currentContentRevision
                || receipt.CharacterDigest != CharacterCyberwarePurchaseRules.ComputeCharacterDigest(characterXml)
                || receipt.ReceiptDigest != CharacterCyberwarePurchaseRules.ComputeUndoReceiptDigest(receipt))
            {
                return Blocked(characterXml, currentContentRevision, "stale-undo");
            }
            XDocument document = XDocument.Parse(characterXml);
            XElement? ware = document.Root!.Element("cyberwares")!.Elements("cyberware").SingleOrDefault(node =>
                node.Element("guid")?.Value == receipt.InstanceId.Value.ToString("D"));
            XElement? expense = document.Root.Element("expenses")!.Elements("expense").SingleOrDefault(node =>
                node.Element("guid")?.Value == receipt.ExpenseId.ToString("D"));
            if (ware is null || expense is null
                || CharacterCyberwarePurchaseRules.ComputeCharacterDigest(ware.ToString(SaveOptions.DisableFormatting)) != receipt.CyberwareXmlDigest
                || CharacterCyberwarePurchaseRules.ComputeCharacterDigest(expense.ToString(SaveOptions.DisableFormatting)) != receipt.ExpenseXmlDigest)
                return Blocked(characterXml, currentContentRevision, "missing-receipt-nodes");
            ware.Remove();
            expense.Remove();
            document.Root.Element("nuyen")!.Value = receipt.PreviousAvailableNuyen.ToString(CultureInfo.InvariantCulture);
            string output = document.ToString(SaveOptions.DisableFormatting);
            return new(
                true,
                string.Empty,
                currentContentRevision,
                currentContentRevision + 1,
                receipt.CharacterDigest,
                CharacterCyberwarePurchaseRules.ComputeCharacterDigest(output),
                output,
                receipt.InstanceId,
                receipt.ExpenseId,
                -receipt.NuyenDelta,
                0m,
                receipt.CatalogDigest,
                receipt.QuoteDigest,
                null);
        }

        private static CharacterCyberwarePurchaseCommitResult Blocked(
            string xml,
            long revision,
            string reason)
        {
            string digest = CharacterCyberwarePurchaseRules.ComputeCharacterDigest(xml);
            return new(
                false,
                reason,
                revision,
                revision,
                digest,
                digest,
                xml,
                new CharacterCyberwareInstanceId(Guid.Empty),
                Guid.Empty,
                0m,
                0m,
                string.Empty,
                string.Empty,
                null);
        }
    }
}
