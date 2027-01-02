using Chummer.Android.Native;
using Chummer.Application.Characters;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;

internal static class Program
{
    private static readonly CharacterWorkspaceId WorkspaceId = new("vehicle-workshop-test");
    private static readonly CharacterVehicleChassisSourceId VehicleId = new(
        Guid.Parse("11111111-1111-4111-8111-111111111111"));
    private static readonly CharacterVehicleChassisSourceId DroneId = new(
        Guid.Parse("22222222-2222-4222-8222-222222222222"));
    private static readonly CharacterVehicleModificationSourceId ModId = new(
        Guid.Parse("33333333-3333-4333-8333-333333333333"));
    private static readonly CharacterVehicleWeaponMountComponentSourceId SizeId = new(
        Guid.Parse("44444444-4444-4444-8444-444444444444"));
    private static readonly CharacterVehicleWeaponMountComponentSourceId VisibilityId = new(
        Guid.Parse("55555555-5555-4555-8555-555555555555"));
    private static readonly CharacterVehicleWeaponMountComponentSourceId FlexibilityId = new(
        Guid.Parse("66666666-6666-4666-8666-666666666666"));
    private static readonly CharacterVehicleWeaponMountComponentSourceId ControlId = new(
        Guid.Parse("77777777-7777-4777-8777-777777777777"));
    private static readonly CharacterVehicleWeaponMountComponentSourceId ConflictControlId = new(
        Guid.Parse("88888888-8888-4888-8888-888888888888"));

    private static int Main()
    {
        try
        {
            ReviewCommitRestartAndUndo();
            DelayedConfirmationRefreshesRecoveredPurchase();
            PresenterRecoveryRequiresExactSavedReceipt();
            OrdinaryConfirmationRetainsOnlyUnchangedSavedReceipt();
            DelayedReceiptActionsCannotTargetAnotherPurchase();
            ReceiptActionsRequireAnExactSavedCommand();
            UndoRestartRestoresExactCompletedSave();
            UndoRestartPreservesUnchangedPurchase();
            UndoRestartRefusesMismatches();
            StableTypedIdentitiesSurviveDraftAndCatalogRebind();
            CoreOwnedLegalitySlotsAndProfilePriceRemainAuthoritative();
            CoreOwnedWeaponMountCompositionRejectsHostileDrafts();
            AppliedMountReceiptCanCloseAndReopenFreshWorkshop();
            UncertainOutcomeNeverReplays();
            FormNameIsReviewedAndRestored();
            FormNameUpdatePreservesComposition();
            MountedReviewCanBeEditedAfterRestart();
            EditsCannotUnlockOtherPurchaseStates();
            StaleFormsCannotReplaceNewerSelectionOrReview();
            ChangedAuthorityAndRunnerRefuseFormEdits();
            PickerActionsAreSingleUseAndPreserveNewerDrafts();
            PickerActionsRejectLockedAndUnboundSelections();
            PickerActionsExpireWhenCoreAuthorityChanges();
            PickerWriteRejectsSelectionChangedAfterAdmission();
            PickerWriteRejectsPreparationChangedAfterAdmission();
            PickerWritePreservesLockedPurchases();
            PickerWriteAcceptsCurrentSelectionAndReset();
            Console.WriteLine("SR5 Career vehicle workshop Android tests passed (27 scenarios).");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception);
            return 1;
        }
    }

    private static void PickerActionsAreSingleUseAndPreserveNewerDrafts()
    {
        FakeAuthority authority = new();
        FakeWorkspaceStore workspaces = new(CharacterXml(), 20);
        FakeCheckpointStore checkpoints = new();
        Sr5CareerVehicleWorkshopService service = new(
            authority, new FakeSourceData(Catalog()), workspaces, checkpoints);
        var displayed = service.UpdateSelection(WorkspaceId, service.Load(WorkspaceId).Selection with
        {
            Modifications = [new(ModId, new CharacterVehicleModificationInstanceId(Guid.NewGuid()), 1)],
            WeaponMounts = [CompleteMount()]
        });
        checkpoints.Reload();
        var restored = service.ReadSelection(WorkspaceId);
        var action = new Sr5CareerVehicleWorkshopSelectionAction(displayed);
        Assert(restored.CanEditSelection && action.TryUse(restored),
            "the exact serialized draft retains selection admission including mount/component identities");
        Assert(!action.TryUse(restored),
            "a repeated picker callback is rejected even when its first action left the selection unchanged");

        var stale = new Sr5CareerVehicleWorkshopSelectionAction(displayed);
        var newer = service.UpdateSelection(WorkspaceId,
            restored.Selection with { ChassisSourceId = DroneId, CustomName = "Newer drone" });
        var retained = checkpoints.Current;
        Assert(!stale.TryUse(newer) && ReferenceEquals(retained, checkpoints.Current)
            && service.Load(WorkspaceId).Selection.CustomName == "Newer drone",
            "a retained picker cannot overwrite a later chassis/name or its checkpoint");
        var returned = service.UpdateSelection(WorkspaceId, displayed.Selection);
        Assert(!stale.TryUse(returned) && authority.CommitCalls == 0 && workspaces.Revision == 20,
            "a rejected callback stays retired even if the original choices are later restored");
    }

    private static void PickerActionsRejectLockedAndUnboundSelections()
    {
        FakeAuthority authority = new();
        FakeWorkspaceStore workspaces = new(CharacterXml(), 20);
        FakeCheckpointStore checkpoints = new();
        Sr5CareerVehicleWorkshopService service = new(
            authority, new FakeSourceData(Catalog()), workspaces, checkpoints);
        var displayed = service.Load(WorkspaceId);
        var reviewed = service.Review(WorkspaceId);
        var savedReview = checkpoints.Current!;
        checkpoints.Write(savedReview with { Phase = Sr5CareerVehicleWorkshopPhase.Applying });
        int pendingWrites = checkpoints.WriteCalls;
        Assert(!service.ReadSelection(WorkspaceId).CanEditSelection
            && checkpoints.Current?.Phase == Sr5CareerVehicleWorkshopPhase.Applying
            && checkpoints.WriteCalls == pendingWrites && authority.RecoverCalls == 0
            && authority.CommitCalls == 0 && workspaces.WriteCalls == 0,
            "a stale picker check cannot recover or replay a purchase");
        checkpoints.Write(savedReview);
        foreach (var phase in new[] { Sr5CareerVehicleWorkshopPhase.Reviewed,
                     Sr5CareerVehicleWorkshopPhase.Applying, Sr5CareerVehicleWorkshopPhase.RecoveryUnknown,
                     Sr5CareerVehicleWorkshopPhase.Applied })
        {
            var locked = reviewed with { Checkpoint = reviewed.Checkpoint! with { Phase = phase } };
            Assert(!locked.CanEditSelection
                && !new Sr5CareerVehicleWorkshopSelectionAction(displayed).TryUse(locked),
                $"a retained picker cannot edit {phase} even when the selection and Core quote are unchanged");
        }
        foreach (var invalid in new[]
        {
            displayed with { WorkspaceId = new("another-runner") },
            displayed with { Blockers = ["blocked"] },
            displayed with { Preparation = displayed.Preparation! with { Exact = false } },
            displayed with { Checkpoint = null },
            displayed with { Selection = displayed.Selection with { NewVehicleInstanceId = new(Guid.NewGuid()) } },
            displayed with { Quote = displayed.Quote! with { QuoteDigest = Digest("different quote") } }
        })
        {
            Assert(!new Sr5CareerVehicleWorkshopSelectionAction(displayed).TryUse(invalid),
                "selection admission requires the same ready runner, checkpoint, instance and quoted choices");
            Assert(!new Sr5CareerVehicleWorkshopSelectionAction(invalid).TryUse(displayed),
                "an invalid displayed selection cannot acquire a valid live draft");
        }
        Assert(ReferenceEquals(reviewed.Checkpoint, checkpoints.Current)
            && authority.CommitCalls == 0 && workspaces.Revision == 20,
            "rejected picker callbacks preserve the reviewed command without a character write");
    }

    private static void PickerActionsExpireWhenCoreAuthorityChanges()
    {
        FakeAuthority authority = new();
        FakeWorkspaceStore workspaces = new(CharacterXml(), 20);
        FakeSourceData source = new(Catalog());
        FakeCheckpointStore checkpoints = new();
        Sr5CareerVehicleWorkshopService service = new(authority, source, workspaces, checkpoints);
        Assert(!service.ReadSelection(WorkspaceId).CanEditSelection && checkpoints.WriteCalls == 0,
            "a picker check cannot create a missing draft");
        var displayed = service.Load(WorkspaceId);
        var original = checkpoints.Current;
        int writes = checkpoints.WriteCalls;
        workspaces.ExternalReplace(CharacterXml().Replace("100000", "90000", StringComparison.Ordinal));
        Assert(!service.ReadSelection(WorkspaceId).CanEditSelection
            && ReferenceEquals(original, checkpoints.Current) && checkpoints.WriteCalls == writes,
            "a stale picker cannot rebind the draft to a different revision");
        var changedRunner = service.Load(WorkspaceId);
        Assert(changedRunner.CanEditSelection
            && !new Sr5CareerVehicleWorkshopSelectionAction(displayed).TryUse(changedRunner),
            "unchanged choices on a newer saved runner cannot authorize a retained picker");
        source.Catalog = Rehashed(source.Catalog with
        {
            Chassis = source.Catalog.Chassis.Select(row => row with { Cost = row.Cost + 1m }).ToArray()
        });
        var beforeReprice = checkpoints.Current;
        writes = checkpoints.WriteCalls;
        Assert(!service.ReadSelection(WorkspaceId).CanEditSelection
            && ReferenceEquals(beforeReprice, checkpoints.Current) && checkpoints.WriteCalls == writes,
            "a picker check must preserve a draft on catalog change");
        var changedCatalog = service.Load(WorkspaceId);
        Assert(changedCatalog.CanEditSelection
            && !new Sr5CareerVehicleWorkshopSelectionAction(changedRunner).TryUse(changedCatalog)
            && authority.CommitCalls == 0 && workspaces.Revision == 21,
            "a changed Core catalog and price require fresh picker controls without replaying a purchase");
    }

    private static void PickerWriteRejectsSelectionChangedAfterAdmission()
    {
        FakeAuthority authority = new();
        FakeWorkspaceStore workspaces = new(CharacterXml(), 20);
        FakeCheckpointStore checkpoints = new();
        Sr5CareerVehicleWorkshopService service = new(
            authority, new FakeSourceData(Catalog()), workspaces, checkpoints);
        var displayed = service.Load(WorkspaceId);
        var action = new Sr5CareerVehicleWorkshopSelectionAction(displayed);
        Assert(action.TryUse(service.Load(WorkspaceId)), "picker passes its initial live check");

        var newer = service.UpdateSelection(WorkspaceId, displayed.Selection with
        {
            ChassisSourceId = DroneId, CustomName = "Newer draft", WeaponMounts = [CompleteMount()]
        });
        var retained = checkpoints.Current;
        int writes = checkpoints.WriteCalls;
        var refused = service.UpdateSelection(displayed, displayed.Selection with
        {
            Modifications = [new(ModId, new CharacterVehicleModificationInstanceId(Guid.NewGuid()), 1)]
        });
        Assert(refused.Notice == Sr5CareerVehicleWorkshopNotices.ConfirmationExpired
            && ReferenceEquals(retained, checkpoints.Current) && checkpoints.WriteCalls == writes
            && checkpoints.ClearCalls == 0
            && Sr5CareerVehicleWorkshopSelections.Equal(refused.Selection, newer.Selection),
            "final service validation preserves a draft changed after the page admitted its callback");
        Assert(!action.TryUse(newer) && authority.CommitCalls == 0 && authority.RecoverCalls == 0
            && workspaces.WriteCalls == 0 && workspaces.Revision == 20,
            "a refused picker remains single use and never mutates or recovers the runner");
    }

    private static void PickerWriteRejectsPreparationChangedAfterAdmission()
    {
        foreach (bool changeCatalog in new[] { false, true })
        {
            FakeAuthority authority = new();
            FakeWorkspaceStore workspaces = new(CharacterXml(), 20);
            FakeCheckpointStore checkpoints = new();
            FakeSourceData source = new(Catalog());
            Sr5CareerVehicleWorkshopService service = new(authority, source, workspaces, checkpoints);
            var displayed = service.Load(WorkspaceId);
            Assert(new Sr5CareerVehicleWorkshopSelectionAction(displayed).TryUse(service.Load(WorkspaceId)),
                "the displayed preparation passes initial picker admission");
            if (changeCatalog)
                source.Catalog = Rehashed(source.Catalog with
                {
                    Chassis = source.Catalog.Chassis.Select(row => row with { Cost = row.Cost + 1m }).ToArray()
                });
            else
                workspaces.ExternalReplace(CharacterXml().Replace("100000", "90000", StringComparison.Ordinal));

            var retained = checkpoints.Current;
            int writes = checkpoints.WriteCalls;
            var refused = service.UpdateSelection(displayed, displayed.Selection with { ChassisSourceId = DroneId });
            Assert(refused.Notice == Sr5CareerVehicleWorkshopNotices.ConfirmationExpired
                && ReferenceEquals(retained, checkpoints.Current) && checkpoints.WriteCalls == writes
                && checkpoints.ClearCalls == 0 && workspaces.WriteCalls == 0
                && authority.CommitCalls == 0 && authority.RecoverCalls == 0,
                "a changed runner or catalog after admission cannot trigger even a draft rebind write");

            var refreshed = service.Load(WorkspaceId);
            var accepted = service.UpdateSelection(refreshed, refreshed.Selection with { ChassisSourceId = DroneId });
            Assert(accepted.CanEditSelection && accepted.Selection.ChassisSourceId == DroneId
                && accepted.Notice != Sr5CareerVehicleWorkshopNotices.ConfirmationExpired,
                "an explicit refresh permits a new selection against the changed preparation");
        }
    }

    private static void PickerWritePreservesLockedPurchases()
    {
        foreach (var phase in new[] { Sr5CareerVehicleWorkshopPhase.Reviewed,
                     Sr5CareerVehicleWorkshopPhase.Applying, Sr5CareerVehicleWorkshopPhase.RecoveryUnknown,
                     Sr5CareerVehicleWorkshopPhase.Applied })
        {
            FakeAuthority authority = new();
            FakeWorkspaceStore workspaces = new(CharacterXml(), 20);
            FakeCheckpointStore checkpoints = new();
            Sr5CareerVehicleWorkshopService service = new(
                authority, new FakeSourceData(Catalog()), workspaces, checkpoints);
            var displayed = service.Load(WorkspaceId);
            Assert(new Sr5CareerVehicleWorkshopSelectionAction(displayed).TryUse(service.Load(WorkspaceId)),
                "picker is admitted before the purchase is locked");
            var reviewed = service.Review(WorkspaceId);
            if (phase == Sr5CareerVehicleWorkshopPhase.Applied)
                _ = service.Confirm(WorkspaceId);
            else
                checkpoints.Write(reviewed.Checkpoint! with { Phase = phase });
            var retained = checkpoints.Current;
            int writes = checkpoints.WriteCalls;
            int workspaceWrites = workspaces.WriteCalls, commits = authority.CommitCalls,
                recoveries = authority.RecoverCalls;
            var refused = service.UpdateSelection(displayed, displayed.Selection with { ChassisSourceId = DroneId });
            Assert(refused.Notice == Sr5CareerVehicleWorkshopNotices.ConfirmationExpired
                && ReferenceEquals(retained, checkpoints.Current) && checkpoints.WriteCalls == writes
                && checkpoints.ClearCalls == 0 && workspaces.WriteCalls == workspaceWrites
                && authority.CommitCalls == commits && authority.RecoverCalls == recoveries,
                $"a selection cannot write or invoke recovery after the purchase enters {phase}");
        }
    }

    private static void PickerWriteAcceptsCurrentSelectionAndReset()
    {
        FakeWorkspaceStore workspaces = new(CharacterXml(), 20);
        FakeCheckpointStore checkpoints = new();
        Sr5CareerVehicleWorkshopService service = new(
            new FakeAuthority(), new FakeSourceData(Catalog()), workspaces, checkpoints);
        var displayed = service.Load(WorkspaceId);
        var composed = service.UpdateSelection(displayed, displayed.Selection with
        {
            CustomName = "My vehicle",
            Modifications = [new(ModId, new CharacterVehicleModificationInstanceId(Guid.NewGuid()), 1)],
            WeaponMounts = [CompleteMount()]
        });
        Assert(composed.CanEditSelection && composed.Selection.Modifications.Count == 1
            && composed.Selection.WeaponMounts.Count == 1, "current picker can compose a vehicle");
        checkpoints.Reload();
        int writes = checkpoints.WriteCalls;
        var reset = service.UpdateSelection(composed, composed.Selection with
        {
            ChassisSourceId = DroneId, Modifications = [], WeaponMounts = []
        });
        Assert(reset.CanEditSelection && reset.Selection.ChassisSourceId == DroneId
            && reset.Selection.CustomName == "My vehicle" && reset.Selection.Modifications.Count == 0
            && reset.Selection.WeaponMounts.Count == 0
            && reset.Selection.NewVehicleInstanceId == displayed.Selection.NewVehicleInstanceId
            && checkpoints.WriteCalls == writes + 1,
            "serialized current inputs authorize exactly one chassis change and composition reset");
        var standalone = service.UpdateSelection(WorkspaceId, Sr5CareerVehicleWorkshopService.EmptySelection);
        Assert(standalone.CanEditSelection && standalone.Selection.NewVehicleInstanceId.Value != Guid.Empty
            && workspaces.WriteCalls == 0, "standalone reset retains its existing rebind behavior");
    }

    private static void FormNameIsReviewedAndRestored()
    {
        FakeAuthority authority = new();
        FakeSourceData source = new(Catalog());
        FakeWorkspaceStore workspaces = new(CharacterXml(), 7);
        FakeCheckpointStore checkpoints = new();
        Sr5CareerVehicleWorkshopService service = new(authority, source, workspaces, checkpoints);
        Sr5CareerVehicleWorkshopSnapshot displayed = service.Load(WorkspaceId);
        checkpoints.Reload();
        Sr5CareerVehicleWorkshopService restarted = new(authority, source, workspaces, checkpoints);
        Assert(restarted.Load(WorkspaceId).Selection.NewVehicleInstanceId
            == displayed.Selection.NewVehicleInstanceId,
            "the first displayed vehicle identity survives checkpoint reload without Update");

        Sr5CareerVehicleWorkshopSnapshot reviewed = restarted.Review(displayed, "  Road Ghost  ");
        CharacterVehicleWorkshopCommitCommand command = reviewed.Checkpoint!.Command!;
        CharacterVehicleWorkshopQuote expected = authority.Quote(displayed.Preparation!,
            displayed.Selection with { CustomName = "Road Ghost" });
        Assert(reviewed.CanConfirm && reviewed.Selection.CustomName == "Road Ghost"
            && command.Selection.CustomName == "Road Ghost"
            && reviewed.Quote!.DisplayName == expected.DisplayName
            && reviewed.Quote.QuoteDigest == expected.QuoteDigest
            && command.ExpectedQuoteDigest == expected.QuoteDigest
            && command.ExpectedContentRevision == displayed.Preparation!.ContentRevision
            && command.ExpectedCharacterDigest == displayed.Preparation.CharacterDigest
            && command.ExpectedCatalogDigest == displayed.Preparation.CatalogDigest
            && command.Selection.NewVehicleInstanceId == displayed.Selection.NewVehicleInstanceId,
            "Lock review includes the just-typed name and the exact displayed Core authority");

        string commandDigest = CharacterVehicleWorkshopRules.ComputeCommandDigest(command);
        checkpoints.Reload();
        Sr5CareerVehicleWorkshopSnapshot restored = new Sr5CareerVehicleWorkshopService(
            authority, source, workspaces, checkpoints).Load(WorkspaceId);
        Assert(restored.CanConfirm && restored.Selection.CustomName == "Road Ghost"
            && restored.Quote!.DisplayName == expected.DisplayName
            && CharacterVehicleWorkshopRules.ComputeCommandDigest(restored.Checkpoint!.Command!) == commandDigest
            && workspaces.Revision == 7 && authority.CommitCalls == 0,
            "serialized review reload retains the name, quote and command without a purchase");
    }

    private static void FormNameUpdatePreservesComposition()
    {
        FakeAuthority authority = new();
        FakeSourceData source = new(Catalog());
        FakeWorkspaceStore workspaces = new(CharacterXml(), 10);
        FakeCheckpointStore checkpoints = new();
        Sr5CareerVehicleWorkshopService service = new(authority, source, workspaces, checkpoints);
        CharacterVehicleWorkshopSelection initial = service.Load(WorkspaceId).Selection;
        Sr5CareerVehicleWorkshopSnapshot displayed = service.UpdateSelection(WorkspaceId,
            initial with
            {
                Modifications = [new(ModId, new CharacterVehicleModificationInstanceId(Guid.NewGuid()), 2)],
                WeaponMounts = [CompleteMount()]
            });
        checkpoints.Reload();
        Sr5CareerVehicleWorkshopSnapshot updated = service.UpdateCustomName(displayed, "  First name  ");
        Assert(updated.Selection.CustomName == "First name" && !updated.CanConfirm,
            "Update retains the form name without reviewing or saving a purchase");
        checkpoints.Reload();
        Sr5CareerVehicleWorkshopService restarted = new(authority, source, workspaces, checkpoints);
        Sr5CareerVehicleWorkshopSnapshot restored = restarted.Load(WorkspaceId);
        Assert(restored.Selection.CustomName == "First name"
            && restored.Checkpoint?.Phase == Sr5CareerVehicleWorkshopPhase.Editing,
            "updated form name survives checkpoint reload as an editable draft");
        Sr5CareerVehicleWorkshopSnapshot reviewed = restarted.Review(updated, "Final name");
        Assert(reviewed.CanConfirm && reviewed.Checkpoint!.Command!.Selection.CustomName == "Final name"
            && reviewed.Selection.NewVehicleInstanceId == displayed.Selection.NewVehicleInstanceId
            && reviewed.Selection.Modifications.SequenceEqual(displayed.Selection.Modifications)
            && reviewed.Selection.WeaponMounts.Single().InstanceId == displayed.Selection.WeaponMounts.Single().InstanceId
            && reviewed.Selection.WeaponMounts.Single().Components.SequenceEqual(
                displayed.Selection.WeaponMounts.Single().Components)
            && reviewed.Quote!.TotalCost == displayed.Quote!.TotalCost
            && authority.CommitCalls == 0 && workspaces.Revision == 10,
            "review captures the latest typed name while preserving all composition identities and Core cost");
    }

    private static void MountedReviewCanBeEditedAfterRestart()
    {
        FakeAuthority authority = new();
        FakeSourceData source = new(Catalog());
        FakeWorkspaceStore workspaces = new(CharacterXml(), 10);
        FakeCheckpointStore checkpoints = new();
        Sr5CareerVehicleWorkshopService service = new(authority, source, workspaces, checkpoints);
        var selected = service.UpdateSelection(WorkspaceId, service.Load(WorkspaceId).Selection with
        {
            Modifications = [new(ModId, new CharacterVehicleModificationInstanceId(Guid.NewGuid()), 2)],
            WeaponMounts = [CompleteMount()]
        });
        var review = service.Review(selected, "Road Ghost");
        var old = review.Checkpoint!.Command!;
        checkpoints.Reload();
        var saved = checkpoints.Current!;
        Assert(saved.BelongsTo(WorkspaceId), "the saved mount components must survive a JSON round trip");

        var mount = saved.Selection.WeaponMounts.Single();
        var changed = mount.Components.ToArray();
        changed[0] = changed[0] with { InstanceId = new CharacterVehicleWeaponMountComponentInstanceId(Guid.NewGuid()) };
        var mismatch = saved with { Selection = saved.Selection with { WeaponMounts = [mount with { Components = changed }] } };
        Assert(!mismatch.BelongsTo(WorkspaceId), "a different component instance must invalidate a reviewed purchase");

        Sr5CareerVehicleWorkshopService restarted = new(authority, source, workspaces, checkpoints);
        var restored = restarted.Load(WorkspaceId);
        Assert(restored.CanConfirm && restored.Quote!.QuoteDigest == old.ExpectedQuoteDigest,
            "reopening the review must preserve the original price and command");
        var editing = restarted.EditReview(restored);
        Assert(editing.CanReview && !editing.CanConfirm
            && editing.Checkpoint is { Phase: Sr5CareerVehicleWorkshopPhase.Editing, Command: null, Receipt: null }
            && Sr5CareerVehicleWorkshopSelections.Equal(old.Selection, editing.Selection),
            "edit keeps the name, vehicle, modifications and all mount components but discards confirmation");
        checkpoints.Reload();
        var draft = restarted.Load(WorkspaceId);
        Assert(draft.CanReview && !draft.CanConfirm && Sr5CareerVehicleWorkshopSelections.Equal(old.Selection, draft.Selection),
            "closing while editing must not restore the retired review");
        var replacement = restarted.Review(draft, "Road Ghost");
        var retained = checkpoints.Current;
        Assert(replacement.CanConfirm && restarted.EditReview(restored).Notice == Sr5CareerVehicleWorkshopNotices.ConfirmationExpired
            && restarted.Confirm(WorkspaceId, old).Notice == Sr5CareerVehicleWorkshopNotices.ConfirmationExpired
            && ReferenceEquals(retained, checkpoints.Current) && authority.CommitCalls == 0 && workspaces.Revision == 10,
            "an older review cannot edit or confirm a newer review even with unchanged choices");

        var renamed = restarted.EditReview(replacement);
        var final = restarted.Review(renamed, "Night Ferry");
        checkpoints.Reload();
        var applied = restarted.Confirm(WorkspaceId, final.Checkpoint!.Command!);
        Assert(applied.HasAppliedReceipt && applied.Selection.CustomName == "Night Ferry"
            && authority.CommitCalls == 1 && workspaces.Revision == 11,
            "only confirming the newly reviewed purchase may charge the runner");
        var after = checkpoints.Current;
        Assert(restarted.EditReview(final).Notice == Sr5CareerVehicleWorkshopNotices.ConfirmationExpired
            && ReferenceEquals(after, checkpoints.Current) && authority.CommitCalls == 1,
            "a delayed Edit must preserve the purchase receipt");
    }

    private static void EditsCannotUnlockOtherPurchaseStates()
    {
        FakeAuthority authority = new();
        FakeSourceData source = new(Catalog());
        FakeWorkspaceStore workspaces = new(CharacterXml(), 20);
        FakeCheckpointStore checkpoints = new();
        Sr5CareerVehicleWorkshopService service = new(authority, source, workspaces, checkpoints);
        var review = service.Review(WorkspaceId);
        var saved = checkpoints.Current!;
        foreach (var phase in new[] { Sr5CareerVehicleWorkshopPhase.Applying, Sr5CareerVehicleWorkshopPhase.RecoveryUnknown })
        {
            var pending = saved with { Phase = phase };
            checkpoints.Write(pending);
            Assert(service.EditReview(review).Notice == Sr5CareerVehicleWorkshopNotices.ConfirmationExpired
                && ReferenceEquals(checkpoints.Current, pending), "editing must never resolve or discard pending work");
        }
        checkpoints.Write(saved);
        Assert(service.EditReview(review with { WorkspaceId = new("another-runner") }).Notice
            == Sr5CareerVehicleWorkshopNotices.ConfirmationExpired && ReferenceEquals(checkpoints.Current, saved),
            "Edit must remain bound to the displayed runner");
        var originalCatalog = source.Catalog;
        source.Catalog = Rehashed(originalCatalog with
        {
            Chassis = originalCatalog.Chassis.Select(row => row with { Cost = row.Cost + 1m }).ToArray()
        });
        Assert(service.EditReview(review).Notice == Sr5CareerVehicleWorkshopNotices.ConfirmationExpired
            && ReferenceEquals(checkpoints.Current, saved), "Edit must not act on a different catalog");
        source.Catalog = originalCatalog;
        workspaces.ExternalReplace(CharacterXml().Replace("100000", "90000", StringComparison.Ordinal));
        Assert(service.EditReview(review).Notice == Sr5CareerVehicleWorkshopNotices.ConfirmationExpired
            && ReferenceEquals(checkpoints.Current, saved) && workspaces.Revision == 21 && authority.CommitCalls == 0,
            "Edit must not replace the review after a runner change");
    }

    private static void StaleFormsCannotReplaceNewerSelectionOrReview()
    {
        FakeAuthority authority = new();
        FakeWorkspaceStore workspaces = new(CharacterXml(), 20);
        FakeCheckpointStore checkpoints = new();
        Sr5CareerVehicleWorkshopService service = new(
            authority, new FakeSourceData(Catalog()), workspaces, checkpoints);
        Sr5CareerVehicleWorkshopSnapshot displayed = service.Load(WorkspaceId);
        Sr5CareerVehicleWorkshopSnapshot later = service.UpdateSelection(WorkspaceId,
            displayed.Selection with { ChassisSourceId = DroneId, CustomName = "Later drone" });
        Sr5CareerVehicleWorkshopCheckpoint retained = checkpoints.Current!;
        Assert(service.UpdateCustomName(displayed, "Old Update").Notice
                == Sr5CareerVehicleWorkshopNotices.ConfirmationExpired
            && service.Review(displayed, "Old review").Notice
                == Sr5CareerVehicleWorkshopNotices.ConfirmationExpired
            && ReferenceEquals(checkpoints.Current, retained),
            "stale Update and Lock review leave a later chassis and name untouched");

        Sr5CareerVehicleWorkshopSnapshot reviewed = service.Review(later, "Reviewed drone");
        string commandDigest = CharacterVehicleWorkshopRules.ComputeCommandDigest(reviewed.Checkpoint!.Command!);
        Assert(service.Review(later, "Double click").Notice
                == Sr5CareerVehicleWorkshopNotices.ConfirmationExpired
            && service.UpdateCustomName(later, "Late Update").Notice
                == Sr5CareerVehicleWorkshopNotices.ConfirmationExpired
            && service.Load(WorkspaceId).Selection.CustomName == "Reviewed drone"
            && CharacterVehicleWorkshopRules.ComputeCommandDigest(checkpoints.Current!.Command!) == commandDigest
            && authority.CommitCalls == 0 && workspaces.Revision == 20,
            "old form callbacks cannot replace an existing review or replay a purchase");
    }

    private static void ChangedAuthorityAndRunnerRefuseFormEdits()
    {
        FakeAuthority authority = new();
        FakeSourceData source = new(Catalog());
        FakeWorkspaceStore workspaces = new(CharacterXml(), 30);
        FakeCheckpointStore checkpoints = new();
        Sr5CareerVehicleWorkshopService service = new(authority, source, workspaces, checkpoints);
        Sr5CareerVehicleWorkshopSnapshot displayed = service.Load(WorkspaceId);
        Sr5CareerVehicleWorkshopCheckpoint original = checkpoints.Current!;
        Sr5CareerVehicleWorkshopSnapshot other = displayed with { WorkspaceId = new("another-runner") };
        Assert(service.Review(other, "Wrong runner").Notice == Sr5CareerVehicleWorkshopNotices.ConfirmationExpired
            && service.UpdateCustomName(other, "Wrong runner").Notice == Sr5CareerVehicleWorkshopNotices.ConfirmationExpired
            && ReferenceEquals(checkpoints.Current, original),
            "a form cannot retarget its edit or review to another workspace");

        workspaces.ExternalReplace(CharacterXml().Replace("100000", "90000", StringComparison.Ordinal));
        Assert(service.Review(displayed, "Old revision").Notice == Sr5CareerVehicleWorkshopNotices.ConfirmationExpired
            && checkpoints.Current is { Phase: Sr5CareerVehicleWorkshopPhase.Editing, Command: null }
            && checkpoints.Current.Selection.CustomName == string.Empty,
            "changed saved character bytes expire the form instead of reviewing its name");

        Sr5CareerVehicleWorkshopSnapshot current = service.Load(WorkspaceId);
        source.Catalog = Rehashed(source.Catalog with
        {
            Chassis = source.Catalog.Chassis.Select(chassis => chassis with { Cost = chassis.Cost + 1m }).ToArray()
        });
        Assert(service.UpdateCustomName(current, "Old catalog").Notice == Sr5CareerVehicleWorkshopNotices.ConfirmationExpired
            && service.Review(current, "Old catalog").Notice == Sr5CareerVehicleWorkshopNotices.ConfirmationExpired
            && checkpoints.Current is { Phase: Sr5CareerVehicleWorkshopPhase.Editing, Command: null }
            && checkpoints.Current.Selection.CustomName == string.Empty
            && authority.CommitCalls == 0 && workspaces.Revision == 31,
            "changed Core catalog expires both form actions without replacing the retained name");
    }

    private static void ReviewCommitRestartAndUndo()
    {
        CharacterVehicleWorkshopCatalog catalog = Catalog();
        FakeAuthority authority = new();
        FakeSourceData source = new(catalog);
        FakeWorkspaceStore workspaces = new(CharacterXml(), 7);
        FakeCheckpointStore checkpoints = new();
        Sr5CareerVehicleWorkshopService service = new(authority, source, workspaces, checkpoints);
        Sr5CareerVehicleWorkshopSnapshot initial = service.Load(WorkspaceId);
        CharacterVehicleWorkshopModificationSelection modification = new(
            ModId, new CharacterVehicleModificationInstanceId(Guid.NewGuid()), 2);
        CharacterVehicleWeaponMountSelection mount = CompleteMount();
        Sr5CareerVehicleWorkshopSnapshot editing = service.UpdateSelection(
            WorkspaceId,
            initial.Selection with
            {
                CustomName = "Road Ghost",
                Modifications = [modification],
                WeaponMounts = [mount]
            });
        Assert(editing.Quote is { Exact: true, TotalCost: 17000m, SlotsUsed: 4 }
            && editing.Quote.Lines.Count(line => line.Kind == "weapon-mount-component") == 4,
            "Core vehicle and four-component weapon-mount quote is preserved by Android");
        Sr5CareerVehicleWorkshopSnapshot reviewed = service.Review(WorkspaceId);
        Assert(reviewed.CanConfirm, "review is separate from mutation");
        Guid stableVehicle = reviewed.Selection.NewVehicleInstanceId.Value;
        Guid stableModification = reviewed.Selection.Modifications.Single().InstanceId.Value;
        Guid stableMount = reviewed.Selection.WeaponMounts.Single().InstanceId.Value;
        Guid[] stableComponents = reviewed.Selection.WeaponMounts.Single().Components
            .Select(component => component.InstanceId.Value).ToArray();
        Assert(stableVehicle != Guid.Empty && stableModification != Guid.Empty
            && stableMount != Guid.Empty && stableComponents.Length == 4
            && stableComponents.Distinct().Count() == 4
            && new[] { stableVehicle, stableModification, stableMount }
                .Concat(stableComponents).Distinct().Count() == 7,
            "vehicle, modification, mount, and component typed stable identities are distinct");
        Assert(reviewed.Checkpoint!.Command!.Selection.WeaponMounts.Single().InstanceId.Value
            == stableMount, "review command binds the exact mount identity");

        Sr5CareerVehicleWorkshopSnapshot applied = service.Confirm(WorkspaceId);
        Assert(applied.HasAppliedReceipt && workspaces.Revision == 8 && authority.CommitCalls == 1,
            "one commit and one saved revision");
        var legacy = System.Text.Json.Nodes.JsonNode.Parse(
            System.Text.Json.JsonSerializer.Serialize(checkpoints.Current))!.AsObject();
        legacy.Remove(nameof(Sr5CareerVehicleWorkshopCheckpoint.PendingUndo));
        checkpoints.Write(System.Text.Json.JsonSerializer.Deserialize<Sr5CareerVehicleWorkshopCheckpoint>(
            legacy.ToJsonString())!);
        Sr5CareerVehicleWorkshopService restarted = new(authority, source, workspaces, checkpoints);
        Sr5CareerVehicleWorkshopSnapshot recovered = restarted.Load(WorkspaceId);
        Assert(recovered.HasAppliedReceipt && authority.RecoverCalls > 0,
            "legacy v1 checkpoint without Undo evidence uses Core recovery rather than replay");
        Sr5CareerVehicleWorkshopSnapshot undone = restarted.Undo(recovered);
        Assert(undone.NeedsWorkspaceRefresh && undone.Notice == Sr5CareerVehicleWorkshopNotices.UndoApplied
            && undone.CanEditSelection && undone.Checkpoint!.PendingUndo is null
            && workspaces.Revision == 9 && workspaces.Xml == CharacterXml(),
            "receipt-bound undo creates one saved revision");
    }

    private static void DelayedConfirmationRefreshesRecoveredPurchase()
    {
        FakeAuthority authority = new();
        FakeWorkspaceStore workspaces = new(CharacterXml(), 7);
        FakeCheckpointStore checkpoints = new();
        Sr5CareerVehicleWorkshopService service = new(
            authority, new FakeSourceData(Catalog()), workspaces, checkpoints);
        var review = service.Review(WorkspaceId);
        var command = review.Checkpoint!.Command!;
        workspaces.InterruptAfterWrite = true;
        ExpectInvalid(() => service.Confirm(WorkspaceId, command), "interrupted after saving the purchase");
        Assert(checkpoints.Current?.Phase == Sr5CareerVehicleWorkshopPhase.Applying
            && workspaces.Revision == 8, "one purchase reached storage without a reply");

        var recovered = service.Confirm(WorkspaceId, command);
        Assert(recovered.HasAppliedReceipt && recovered.NeedsWorkspaceRefresh
            && recovered.Notice == Sr5CareerVehicleWorkshopNotices.ConfirmationExpired
            && recovered.Preparation!.ContentRevision == 8
            && recovered.Preparation.AvailableNuyen == 100000m + recovered.Checkpoint!.Receipt!.NuyenDelta
            && workspaces.WriteCalls == 1 && authority.CommitCalls == 1,
            "refresh the saved purchase and balance without committing the expired tap");
    }

    private static void PresenterRecoveryRequiresExactSavedReceipt()
    {
        foreach (bool checkpointFailure in new[] { false, true })
        {
            FakeAuthority authority = new();
            FakeWorkspaceStore workspaces = new(CharacterXml(), 7);
            FakeCheckpointStore checkpoints = new();
            Sr5CareerVehicleWorkshopService service = new(
                authority, new FakeSourceData(Catalog()), workspaces, checkpoints);
            var review = service.Review(WorkspaceId);
            workspaces.InterruptAfterWrite = !checkpointFailure;
            checkpoints.FailAppliedWrite = checkpointFailure;
            ExpectInvalid(() => service.Confirm(WorkspaceId, review.Checkpoint!.Command), "post-write failure");
            Assert(workspaces.Revision == 8 && checkpoints.Current?.Phase == Sr5CareerVehicleWorkshopPhase.Applying,
                "the character save survives either post-write failure");
            checkpoints.FailAppliedWrite = false;
            var recovery = service.Load(WorkspaceId) with { RequiresPresenterRefresh = true };
            Assert(!recovery.IsReady && !recovery.CanEditSelection && !recovery.CanConfirm
                && service.IsCurrentAppliedPurchase(recovery),
                "a verified interrupted save grants only presenter recovery, never a mutation");
            int writes = checkpoints.WriteCalls;
            Assert(service.IsCurrentAppliedPurchase(recovery) && checkpoints.WriteCalls == writes
                && authority.CommitCalls == 1 && workspaces.WriteCalls == 1,
                "recovery admission rechecks Core without another checkpoint or character write");
            Assert(!service.IsCurrentAppliedPurchase(recovery with { WorkspaceId = new("other-runner") }),
                "a receipt cannot refresh another workspace");
            workspaces.SavedRevisionOverride = 7;
            Assert(!service.IsCurrentAppliedPurchase(recovery), "unsaved storage refuses recovery");
            workspaces.SavedRevisionOverride = null;
            workspaces.ExternalReplace(workspaces.Xml);
            Assert(!service.IsCurrentAppliedPurchase(recovery), "a later saved revision expires recovery");
        }
    }

    private static void OrdinaryConfirmationRetainsOnlyUnchangedSavedReceipt()
    {
        foreach (string change in new[] { "receipt", "command", "selection", "phase", "dirty", "revision", "bytes", "workspace" })
        {
            FakeAuthority authority = new();
            FakeSourceData source = new(Catalog());
            FakeWorkspaceStore workspaces = new(CharacterXml(), 7);
            FakeCheckpointStore checkpoints = new();
            Sr5CareerVehicleWorkshopService service = new(authority, source, workspaces, checkpoints);
            var review = service.Review(WorkspaceId);
            var applied = service.Confirm(WorkspaceId, review.Checkpoint!.Command);
            Assert(applied.Notice == Sr5CareerVehicleWorkshopNotices.CommitApplied && authority.RecoverCalls == 1,
                "ordinary confirmation verifies its saved receipt once through Core");
            var calls = (source.ResolveCalls, authority.PrepareCalls, authority.RecoverCalls,
                WorkspaceReads: workspaces.ReadCalls, CheckpointReads: checkpoints.ReadCalls,
                WorkspaceWrites: workspaces.WriteCalls, CheckpointWrites: checkpoints.WriteCalls);
            checkpoints.Reload();
            Assert(service.IsUnchangedConfirmedPurchase(applied) && service.IsUnchangedConfirmedPurchase(applied),
                "both post-await checks retain an identical serialized receipt");
            Assert((source.ResolveCalls, authority.PrepareCalls, authority.RecoverCalls,
                workspaces.ReadCalls, checkpoints.ReadCalls, workspaces.WriteCalls, checkpoints.WriteCalls)
                == (calls.ResolveCalls, calls.PrepareCalls, calls.RecoverCalls,
                    calls.WorkspaceReads + 2, calls.CheckpointReads + 2, calls.WorkspaceWrites, calls.CheckpointWrites),
                "two freshness checks read each store twice without resolving authority or writing");
            Assert(!service.IsUnchangedConfirmedPurchase(applied with { RequiresPresenterRefresh = true })
                && !service.IsUnchangedConfirmedPurchase(applied with { Notice = Sr5CareerVehicleWorkshopNotices.CommitRecovered }),
                "explicit recovery cannot use ordinary confirmation freshness");
            var saved = checkpoints.Current!;
            switch (change)
            {
                case "receipt": checkpoints.Write(saved with { Receipt = saved.Receipt! with { NuyenDelta = -1 } }); break;
                case "command": checkpoints.Write(saved with { Command = saved.Command! with { IdempotencyKey = "another-command" } }); break;
                case "selection": checkpoints.Write(saved with { Selection = saved.Selection with { CustomName = "changed" } }); break;
                case "phase": checkpoints.Write(saved with { Phase = Sr5CareerVehicleWorkshopPhase.RecoveryUnknown }); break;
                case "dirty": workspaces.SavedRevisionOverride = 7; break;
                case "revision": workspaces.ExternalReplace(workspaces.Xml); break;
                case "bytes": workspaces.ReplaceBytesAtSameRevision(workspaces.Xml.Replace(
                    "</character>", "<changed/></character>", StringComparison.Ordinal)); break;
                case "workspace": applied = applied with { WorkspaceId = new("another-runner") }; break;
            }
            Assert(!service.IsUnchangedConfirmedPurchase(applied), $"changed {change} expires the completed operation");
            Assert(authority.CommitCalls == 1 && authority.UndoCalls == 0 && workspaces.WriteCalls == 1,
                "freshness failure never repeats or reverses a mutation");
        }
    }

    private static void DelayedReceiptActionsCannotTargetAnotherPurchase()
    {
        FakeAuthority authority = new();
        FakeWorkspaceStore workspaces = new(CharacterXml(), 7);
        FakeCheckpointStore checkpoints = new();
        Sr5CareerVehicleWorkshopService service = new(
            authority, new FakeSourceData(Catalog()), workspaces, checkpoints);
        _ = service.Review(WorkspaceId);
        var first = service.Confirm(WorkspaceId);
        _ = service.Reopen(first);
        _ = service.Review(WorkspaceId);
        var second = service.Confirm(WorkspaceId);
        Assert(first.HasAppliedReceipt && second.HasAppliedReceipt
            && first.Checkpoint!.Receipt != second.Checkpoint!.Receipt,
            "two distinct workshop receipts are required for the delayed actions");

        var saved = checkpoints.Current;
        string xml = workspaces.Xml;
        int reads = authority.RecoverCalls;
        Assert(service.Undo(first).Notice == Sr5CareerVehicleWorkshopNotices.ConfirmationExpired
            && service.Reopen(first).Notice == Sr5CareerVehicleWorkshopNotices.ConfirmationExpired
            && ReferenceEquals(saved, checkpoints.Current)
            && authority.RecoverCalls == reads && authority.UndoCalls == 0
            && workspaces.Xml == xml && workspaces.Revision == 9 && workspaces.WriteCalls == 2,
            "a stale receipt cannot undo, discard or reprocess a newer purchase");
        Assert(service.Reopen(second).CanEditSelection && workspaces.WriteCalls == 2,
            "the displayed current receipt can still be closed");
    }

    private static void ReceiptActionsRequireAnExactSavedCommand()
    {
        FakeAuthority authority = new();
        FakeWorkspaceStore workspaces = new(CharacterXml(), 7);
        FakeCheckpointStore checkpoints = new();
        Sr5CareerVehicleWorkshopService service = new(
            authority, new FakeSourceData(Catalog()), workspaces, checkpoints);
        _ = service.Review(WorkspaceId);
        var shown = service.Confirm(WorkspaceId);
        var purchase = shown.Checkpoint!;
        var changed = purchase.Receipt! with { NuyenDelta = -1m };
        var otherCommand = purchase.Command! with { NewExpenseId = Guid.NewGuid() };

        void Reject(Sr5CareerVehicleWorkshopSnapshot screen)
        {
            var before = checkpoints.Current;
            Assert(service.Undo(screen).Notice == Sr5CareerVehicleWorkshopNotices.ConfirmationExpired
                && service.Reopen(screen).Notice == Sr5CareerVehicleWorkshopNotices.ConfirmationExpired
                && ReferenceEquals(before, checkpoints.Current)
                && authority.UndoCalls == 0 && workspaces.WriteCalls == 1,
                "stale or in-flight receipt stays untouched");
        }
        Reject(shown with { WorkspaceId = new CharacterWorkspaceId("another-runner") });
        Reject(shown with { Checkpoint = purchase with { Command = otherCommand } });
        Reject(shown with { Checkpoint = purchase with { Receipt = changed } });
        checkpoints.Write(purchase with { Phase = Sr5CareerVehicleWorkshopPhase.Applying });
        Reject(shown);
        checkpoints.Write(purchase with { Receipt = changed });
        Reject(shown with { Checkpoint = checkpoints.Current });
        checkpoints.Write(purchase);
        workspaces.ExternalReplace(workspaces.Xml);
        Reject(shown);
    }

    private static void UndoRestartRestoresExactCompletedSave()
    {
        var (authority, workspaces, checkpoints, applied) = InterruptUndoAfterSave();
        Sr5CareerVehicleWorkshopPendingUndo pending = checkpoints.Current!.PendingUndo!;
        Assert(pending.WorkspaceId == WorkspaceId
            && pending.ExpectedContentRevision == 8 && pending.ExpectedSavedRevision == 8
            && pending.ExpectedCharacterDigest == applied.Preparation!.CharacterDigest
            && pending.CommandDigest == CharacterVehicleWorkshopRules.ComputeCommandDigest(applied.Checkpoint!.Command!)
            && pending.ReceiptDigest == applied.Checkpoint.Receipt!.ReceiptDigest
            && pending.NewContentRevision == 9 && pending.NewCharacterDigest == Digest(workspaces.Xml)
            && authority.CommitCalls == 1 && authority.UndoCalls == 1 && workspaces.WriteCalls == 2,
            "durable Undo evidence binds the saved purchase, operation, receipt, and exact Core target");

        // Fresh stores and authority carry only persisted XML/revisions and checkpoint JSON.
        FakeWorkspaceStore saved = new(workspaces.Xml, workspaces.Revision);
        FakeCheckpointStore restored = checkpoints.Restart();
        FakeAuthority freshAuthority = new();
        Sr5CareerVehicleWorkshopService restarted = new(
            freshAuthority, new FakeSourceData(Catalog()), saved, restored);
        Sr5CareerVehicleWorkshopSnapshot recovered = restarted.Load(WorkspaceId);
        Assert(recovered.Notice == Sr5CareerVehicleWorkshopNotices.UndoApplied
            && recovered.CanEditSelection && recovered.CanReview && !recovered.CanConfirm
            && recovered.Checkpoint is { Phase: Sr5CareerVehicleWorkshopPhase.Editing,
                Command: null, Receipt: null, PendingUndo: null }
            && recovered.Preparation!.ContentRevision == 9
            && recovered.Preparation.CharacterDigest == pending.NewCharacterDigest
            && recovered.Preparation.AvailableNuyen == 100000m
            && saved.Revision == 9 && saved.Xml == CharacterXml()
            && Sr5CareerVehicleWorkshopSelections.Equal(recovered.Selection, applied.Selection),
            "completed Undo restarts as an editable draft with the exact refund, XML, revision, and composition");
        Assert(restarted.Undo(applied).Notice == Sr5CareerVehicleWorkshopNotices.ConfirmationExpired,
            "completed Undo cannot execute again");
        ExpectInvalid(() => restarted.Confirm(WorkspaceId), "completed Undo requires a new review");
        Assert(restarted.Load(WorkspaceId).CanEditSelection
            && saved.WriteCalls == 0 && freshAuthority.CommitCalls == 0
            && freshAuthority.UndoCalls == 0 && freshAuthority.RecoverCalls == 0,
            "repeated recovery neither charges nor replays a Core mutation or saved write");
    }

    private static void UndoRestartPreservesUnchangedPurchase()
    {
        FakeAuthority authority = new();
        FakeWorkspaceStore workspaces = new(CharacterXml(), 7);
        FakeCheckpointStore checkpoints = new();
        Sr5CareerVehicleWorkshopService service = new(
            authority, new FakeSourceData(Catalog()), workspaces, checkpoints);
        _ = service.Review(WorkspaceId);
        var applied = service.Confirm(WorkspaceId);
        string appliedXml = workspaces.Xml;
        workspaces.AmbiguousWrite = true;
        var unknown = service.Undo(applied);
        Assert(unknown.IsRecoveryUnknown && checkpoints.Current!.PendingUndo is not null
            && workspaces.WriteCalls == 2 && authority.UndoCalls == 1,
            "an unconfirmed Undo save retains evidence without retrying the write");

        FakeAuthority freshAuthority = new();
        FakeWorkspaceStore saved = new(appliedXml, workspaces.Revision);
        var restored = checkpoints.Restart();
        var recovered = new Sr5CareerVehicleWorkshopService(
            freshAuthority, new FakeSourceData(Catalog()), saved, restored).Load(WorkspaceId);
        Assert(recovered.HasAppliedReceipt && !recovered.CanEditSelection
            && recovered.Checkpoint!.PendingUndo is null
            && recovered.Checkpoint.Receipt!.ReceiptDigest == applied.Checkpoint!.Receipt!.ReceiptDigest
            && Sr5CareerVehicleWorkshopSelections.Equal(recovered.Selection, applied.Selection)
            && saved.Xml == appliedXml && saved.Revision == 8 && saved.WriteCalls == 0
            && freshAuthority.CommitCalls == 0 && freshAuthority.UndoCalls == 0 && freshAuthority.RecoverCalls == 1,
            "exact unchanged saved purchase restores the original applied receipt through Core recovery");
    }

    private static void UndoRestartRefusesMismatches()
    {
        var (_, workspaces, checkpoints, _) = InterruptUndoAfterSave();
        var original = checkpoints.Current!;
        var pending = original.PendingUndo!;
        var collisions = new[]
        {
            original with { PendingUndo = pending with { WorkspaceId = new("another-runner") } },
            original with { WorkspaceId = new("another-runner") },
            original with { SchemaId = "unknown-schema" },
            original with { Phase = Sr5CareerVehicleWorkshopPhase.Editing },
            original with { PendingUndo = pending with { ExpectedSavedRevision = 7 } },
            original with { BoundContentRevision = 7 },
            original with { BoundCharacterDigest = Digest("different saved purchase") },
            original with { PendingUndo = pending with { NewContentRevision = 10 } },
            original with { PendingUndo = pending with { NewCharacterDigest = Digest("different Core target") } },
            // Same idempotency key with a different operation must not authorize Undo recovery.
            original with { Command = original.Command! with { NewExpenseId = Guid.NewGuid() } },
            original with { Receipt = original.Receipt! with { ExpenseId = Guid.NewGuid() } },
            original with { Selection = original.Selection with { CustomName = "Different draft" } }
        };
        foreach (var collision in collisions)
            Refuse(collision, workspaces.Xml, workspaces.Revision);
        Refuse(original, workspaces.Xml.Replace("100000", "99000", StringComparison.Ordinal), workspaces.Revision);
        Refuse(original, workspaces.Xml, workspaces.Revision + 1);
        Refuse(original, workspaces.Xml, workspaces.Revision - 1);
        Refuse(original, workspaces.Xml, workspaces.Revision, savedRevision: workspaces.Revision - 1);
        // Original pre-purchase bytes are not proof that Undo completed at the target revision.
        Refuse(original, CharacterXml(), 7);

        static void Refuse(Sr5CareerVehicleWorkshopCheckpoint checkpoint, string xml, long revision,
            long? savedRevision = null)
        {
            FakeAuthority authority = new();
            FakeWorkspaceStore saved = new(xml, revision) { SavedRevisionOverride = savedRevision };
            FakeCheckpointStore persisted = new();
            persisted.Write(checkpoint);
            persisted = persisted.Restart();
            var retained = persisted.Current!;
            Sr5CareerVehicleWorkshopService service = new(authority, new FakeSourceData(Catalog()), saved, persisted);
            var refused = service.Load(WorkspaceId);
            Assert((refused.IsRecoveryUnknown || !refused.IsReady)
                && !refused.CanEditSelection && !refused.CanConfirm && !refused.HasAppliedReceipt,
                "mismatched or unsaved Undo evidence cannot unlock the workshop");
            Assert(service.Undo(refused).Notice == Sr5CareerVehicleWorkshopNotices.ConfirmationExpired,
                "mismatched Undo cannot retry");
            Assert(service.Reopen(refused).Notice == Sr5CareerVehicleWorkshopNotices.ConfirmationExpired,
                "mismatched Undo cannot discard evidence");
            Assert(persisted.Current!.PendingUndo == checkpoint.PendingUndo
                && ReferenceEquals(persisted.Current.Command, retained.Command)
                && ReferenceEquals(persisted.Current.Receipt, retained.Receipt)
                && saved.Xml == xml && saved.Revision == revision && saved.WriteCalls == 0
                && authority.CommitCalls == 0 && authority.UndoCalls == 0 && authority.RecoverCalls == 0,
                "mismatch refusal preserves evidence and character bytes without purchase recovery or writes");
        }
    }

    private static (FakeAuthority, FakeWorkspaceStore, FakeCheckpointStore, Sr5CareerVehicleWorkshopSnapshot)
        InterruptUndoAfterSave()
    {
        FakeAuthority authority = new();
        FakeWorkspaceStore workspaces = new(CharacterXml(), 7);
        FakeCheckpointStore checkpoints = new();
        Sr5CareerVehicleWorkshopService service = new(
            authority, new FakeSourceData(Catalog()), workspaces, checkpoints);
        _ = service.UpdateSelection(WorkspaceId, service.Load(WorkspaceId).Selection with
        {
            CustomName = "Road Ghost",
            Modifications = [new(ModId, new CharacterVehicleModificationInstanceId(Guid.NewGuid()), 2)],
            WeaponMounts = [CompleteMount()]
        });
        _ = service.Review(WorkspaceId);
        var applied = service.Confirm(WorkspaceId);
        workspaces.InterruptAfterWrite = true;
        ExpectInvalid(() => service.Undo(applied), "interrupt after Undo save before editing checkpoint");
        Assert(!workspaces.InterruptAfterWrite && workspaces.Revision == 9
            && checkpoints.Current is { Phase: Sr5CareerVehicleWorkshopPhase.Applying, PendingUndo: { } },
            "interruption leaves the exact undone saved XML and its pending evidence");
        return (authority, workspaces, checkpoints, applied);
    }

    private static void StableTypedIdentitiesSurviveDraftAndCatalogRebind()
    {
        CharacterVehicleWorkshopCatalog catalog = Catalog();
        FakeAuthority authority = new();
        FakeSourceData source = new(catalog);
        FakeWorkspaceStore workspaces = new(CharacterXml(), 10);
        FakeCheckpointStore checkpoints = new();
        Sr5CareerVehicleWorkshopService service = new(authority, source, workspaces, checkpoints);
        CharacterVehicleWorkshopSelection baseSelection = service.Load(WorkspaceId).Selection;
        CharacterVehicleModificationInstanceId instance = new(Guid.NewGuid());
        CharacterVehicleWeaponMountSelection mount = CompleteMount();
        Sr5CareerVehicleWorkshopSnapshot saved = service.UpdateSelection(WorkspaceId,
            baseSelection with
            {
                ChassisSourceId = DroneId,
                Modifications = [new(ModId, instance, 1)],
                WeaponMounts = [mount]
            });
        Assert(saved.Selection.NewVehicleInstanceId == baseSelection.NewVehicleInstanceId
            && saved.Selection.Modifications.Single().InstanceId == instance
            && saved.Selection.WeaponMounts.Single().InstanceId == mount.InstanceId
            && saved.Selection.WeaponMounts.Single().Components
                .Select(component => component.InstanceId)
                .SequenceEqual(mount.Components.Select(component => component.InstanceId)),
            "draft preserves vehicle, modification, mount, and component typed identities");

        source.Catalog = Rehashed(catalog with
        {
            Modifications = [],
            WeaponMountComponents = catalog.WeaponMountComponents
                .Where(component => component.SourceId != ControlId).ToArray()
        });
        workspaces.ExternalReplace(CharacterXml().Replace("100000", "99999", StringComparison.Ordinal));
        Sr5CareerVehicleWorkshopSnapshot rebound = service.Load(WorkspaceId);
        Assert(rebound.Selection.NewVehicleInstanceId == baseSelection.NewVehicleInstanceId
            && rebound.Selection.Modifications.Count == 0
            && rebound.Selection.WeaponMounts.Single().InstanceId == mount.InstanceId
            && rebound.Selection.WeaponMounts.Single().Components.Count == 3
            && !rebound.CanConfirm,
            "catalog drift removes unavailable modification/component sources and invalidates review without changing stable parent identities");
    }

    private static void CoreOwnedLegalitySlotsAndProfilePriceRemainAuthoritative()
    {
        CharacterVehicleWorkshopCatalog catalog = Catalog();
        FakeAuthority authority = new();
        Sr5CareerVehicleWorkshopService service = new(
            authority, new FakeSourceData(catalog),
            new FakeWorkspaceStore(CharacterXml(), 4), new FakeCheckpointStore());
        Sr5CareerVehicleWorkshopSnapshot initial = service.Load(WorkspaceId);
        Sr5CareerVehicleWorkshopSnapshot quote = service.UpdateSelection(
            WorkspaceId,
            initial.Selection with
            {
                Modifications =
                [
                    new(ModId, new CharacterVehicleModificationInstanceId(Guid.NewGuid()), 3),
                    new(ModId, new CharacterVehicleModificationInstanceId(Guid.NewGuid()), 3)
                ]
            });
        Assert(quote.Quote is { Exact: false }
            && quote.Quote.Blockers.Contains(CharacterVehicleWorkshopBlockers.SlotsExceeded),
            "Android cannot bypass Core slot validation");
        ExpectInvalid(() => service.Review(WorkspaceId), "blocked quote cannot review");
        Assert(authority.CommitCalls == 0, "invalid composition never commits");

        CharacterVehicleWorkshopSelection forbidden = initial.Selection with { ChassisSourceId = DroneId };
        Sr5CareerVehicleWorkshopSnapshot adjusted = service.UpdateSelection(WorkspaceId, forbidden);
        Assert(adjusted.Quote is { Exact: true, TotalCost: 24000m }
            && adjusted.Preparation!.Binding.MultiplyForbiddenCost
            && adjusted.Preparation.Binding.ForbiddenCostMultiplier == 1.2m,
            "Core's saved-profile forbidden multiplier produces the adjusted quote");
    }

    private static void UncertainOutcomeNeverReplays()
    {
        FakeAuthority authority = new();
        FakeWorkspaceStore workspaces = new(CharacterXml(), 20) { AmbiguousWrite = true };
        FakeCheckpointStore checkpoints = new();
        Sr5CareerVehicleWorkshopService service = new(
            authority, new FakeSourceData(Catalog()), workspaces, checkpoints);
        _ = service.Review(WorkspaceId);
        Sr5CareerVehicleWorkshopSnapshot result = service.Confirm(WorkspaceId);
        Assert(result.IsRecoveryUnknown && authority.CommitCalls == 1,
            "ambiguous CAS becomes recovery lock after one mutation");
        Sr5CareerVehicleWorkshopSnapshot restarted = new Sr5CareerVehicleWorkshopService(
            authority, new FakeSourceData(Catalog()), workspaces, checkpoints).Load(WorkspaceId);
        Assert(restarted.CanConfirm && authority.CommitCalls == 1,
            "unchanged pre-CAS bytes recover as reviewed without replay");
    }

    private static void CoreOwnedWeaponMountCompositionRejectsHostileDrafts()
    {
        CharacterVehicleWorkshopCatalog catalog = Catalog();
        FakeAuthority authority = new();
        Sr5CareerVehicleWorkshopService service = new(
            authority, new FakeSourceData(catalog),
            new FakeWorkspaceStore(CharacterXml(), 30), new FakeCheckpointStore());
        CharacterVehicleWorkshopSelection initial = service.Load(WorkspaceId).Selection;
        CharacterVehicleWeaponMountSelection complete = CompleteMount();

        Sr5CareerVehicleWorkshopSnapshot incomplete = service.UpdateSelection(
            WorkspaceId,
            initial with
            {
                WeaponMounts =
                [
                    complete with
                    {
                        Components = complete.Components
                            .Where(component => component.SourceId != ControlId).ToArray()
                    }
                ]
            });
        Assert(incomplete.Quote is { Exact: false }
            && incomplete.Quote.Blockers.Contains(
                "A weapon mount requires one exact Size, Visibility, Flexibility, and Control component."),
            "Core blocks an incomplete four-kind mount");
        ExpectInvalid(() => service.Review(WorkspaceId),
            "an incomplete weapon mount cannot cross review");

        CharacterVehicleWeaponMountComponentSelection visibility = complete.Components.Single(
            component => component.SourceId == VisibilityId);
        CharacterVehicleWeaponMountComponentSelection control = complete.Components.Single(
            component => component.SourceId == ControlId);
        Sr5CareerVehicleWorkshopSnapshot forbidden = service.UpdateSelection(
            WorkspaceId,
            initial with
            {
                WeaponMounts =
                [
                    complete with
                    {
                        Components = complete.Components
                            .Where(component => component.SourceId != ControlId)
                            .Append(new CharacterVehicleWeaponMountComponentSelection(
                                ConflictControlId, control.InstanceId))
                            .ToArray()
                    }
                ]
            });
        Assert(forbidden.Quote is { Exact: false }
            && forbidden.Quote.Blockers.Contains(
                "The weapon-mount composition contains a forbidden component."),
            "Core blocks a source-declared component conflict");

        Sr5CareerVehicleWorkshopSnapshot duplicateIdentity = service.UpdateSelection(
            WorkspaceId,
            initial with
            {
                WeaponMounts =
                [
                    complete with
                    {
                        Components = complete.Components.Select(component =>
                            component.SourceId == ControlId
                                ? component with { InstanceId = visibility.InstanceId }
                                : component).ToArray()
                    }
                ]
            });
        Assert(duplicateIdentity.Quote is { Exact: false }
            && duplicateIdentity.Quote.Blockers.Contains(CharacterVehicleWorkshopBlockers.IdentityInvalid),
            "Core blocks repeated component instance identity");
        Assert(authority.CommitCalls == 0,
            "no hostile mount draft reaches mutation");
    }

    private static void AppliedMountReceiptCanCloseAndReopenFreshWorkshop()
    {
        CharacterVehicleWorkshopCatalog catalog = Catalog();
        FakeAuthority authority = new();
        FakeWorkspaceStore workspaces = new(CharacterXml(), 40);
        FakeCheckpointStore checkpoints = new();
        Sr5CareerVehicleWorkshopService service = new(
            authority, new FakeSourceData(catalog), workspaces, checkpoints);
        CharacterVehicleWorkshopSelection initial = service.Load(WorkspaceId).Selection;
        CharacterVehicleWeaponMountSelection mount = CompleteMount();
        Sr5CareerVehicleWorkshopSnapshot editing = service.UpdateSelection(
            WorkspaceId, initial with { WeaponMounts = [mount] });
        CharacterVehicleInstanceId purchasedVehicle = editing.Selection.NewVehicleInstanceId;
        _ = service.Review(WorkspaceId);
        Sr5CareerVehicleWorkshopSnapshot applied = service.Confirm(WorkspaceId);
        Assert(applied.HasAppliedReceipt && applied.Checkpoint!.Receipt!.UndoReady,
            "mount purchase produces one verified undo-ready receipt");

        Sr5CareerVehicleWorkshopService restarted = new(
            authority, new FakeSourceData(catalog), workspaces, checkpoints);
        Sr5CareerVehicleWorkshopSnapshot reopened = restarted.Reopen(applied);
        Assert(reopened.Notice == Sr5CareerVehicleWorkshopNotices.Reopened
            && reopened.Checkpoint is { Phase: Sr5CareerVehicleWorkshopPhase.Editing }
            && reopened.Selection.NewVehicleInstanceId != purchasedVehicle
            && reopened.Selection.WeaponMounts.Count == 0
            && workspaces.Revision == 41,
            "closing the recovered receipt starts a fresh workshop without another character mutation");
    }

    private static CharacterVehicleWorkshopCatalog Catalog()
    {
        CharacterVehicleWorkshopSourceBinding binding = new(
            "SR5", "standard", CharacterVehicleWorkshopRules.SemanticsVersion,
            Digest("profile"), Digest("vehicles"), Digest("weapons"), Digest("gear"), Digest("overlay"),
            true, 1.1m, true, 1.2m, true);
        CharacterVehicleWorkshopAvailability legal = new(6, CharacterVehicleWorkshopLegality.Legal, false);
        CharacterVehicleWorkshopAvailability forbidden = new(12, CharacterVehicleWorkshopLegality.Forbidden, false);
        CharacterVehicleWorkshopCatalog unsigned = new(
            binding,
            [
                Chassis(VehicleId, CharacterVehicleChassisKind.Vehicle, "Roadmaster", 10000m, 4, legal),
                Chassis(DroneId, CharacterVehicleChassisKind.Drone, "Steel Lynx", 20000m, 4, forbidden)
            ],
            [new CharacterVehicleWorkshopModificationEntry(
                ModId, "Armor", "Protection", 1, 3, 1000m, 2000m, 0, 1, 0, 1,
                legal, "R5", "123", [], CharacterVehicleWorkshopProjectionStatus.Exact, string.Empty)],
            [
                MountComponent(SizeId, CharacterVehicleWeaponMountComponentKind.Size,
                    "Standard mount", 1000m, 2, 1, legal),
                MountComponent(VisibilityId, CharacterVehicleWeaponMountComponentKind.Visibility,
                    "Internal", 200m, 0, 0, legal),
                MountComponent(FlexibilityId, CharacterVehicleWeaponMountComponentKind.Flexibility,
                    "Fixed", 500m, 0, 0, legal, required: [ControlId]),
                MountComponent(ControlId, CharacterVehicleWeaponMountComponentKind.Control,
                    "Manual", 300m, 0, 0, legal),
                MountComponent(ConflictControlId, CharacterVehicleWeaponMountComponentKind.Control,
                    "Remote only", 600m, 0, 0, legal, forbidden: [VisibilityId])
            ],
            string.Empty);
        return Rehashed(unsigned);
    }

    private static CharacterVehicleWorkshopCatalog Rehashed(CharacterVehicleWorkshopCatalog catalog)
        => catalog with { DeclaredCatalogDigest = CharacterVehicleWorkshopRules.ComputeCatalogDigest(catalog) };

    private static CharacterVehicleWorkshopChassisEntry Chassis(
        CharacterVehicleChassisSourceId id,
        CharacterVehicleChassisKind kind,
        string name,
        decimal cost,
        int slots,
        CharacterVehicleWorkshopAvailability availability)
        => new(id, kind, CharacterVehicleChassisPosture.Stock, name, "Groundcraft",
            4, 3, 2, 2, 100, 80, 3, 10, 4, 8, 3, slots, slots,
            cost, availability, "R5", "100", string.Empty,
            CharacterVehicleWorkshopProjectionStatus.Exact, string.Empty, [], [])
        {
            SourceDroneModificationSlots = slots,
            SourceAdditionalModificationSlots = 0,
            SourceCategoryModificationSlots = new(0, 0, 0, 0, 0, 0, false)
        };

    private static CharacterVehicleWeaponMountComponentEntry MountComponent(
        CharacterVehicleWeaponMountComponentSourceId id,
        CharacterVehicleWeaponMountComponentKind kind,
        string name,
        decimal cost,
        int slots,
        int capacity,
        CharacterVehicleWorkshopAvailability availability,
        IReadOnlyList<CharacterVehicleWeaponMountComponentSourceId>? required = null,
        IReadOnlyList<CharacterVehicleWeaponMountComponentSourceId>? forbidden = null)
        => new(id, kind, name, cost, slots, capacity, availability, "R5", "162", [],
            required ?? [], forbidden ?? [], CharacterVehicleWorkshopProjectionStatus.Exact,
            string.Empty);

    private static CharacterVehicleWeaponMountSelection CompleteMount()
        => new(
            new CharacterVehicleWeaponMountInstanceId(Guid.NewGuid()),
            [
                new(SizeId, new CharacterVehicleWeaponMountComponentInstanceId(Guid.NewGuid())),
                new(VisibilityId, new CharacterVehicleWeaponMountComponentInstanceId(Guid.NewGuid())),
                new(FlexibilityId, new CharacterVehicleWeaponMountComponentInstanceId(Guid.NewGuid())),
                new(ControlId, new CharacterVehicleWeaponMountComponentInstanceId(Guid.NewGuid()))
            ]);

    private static string CharacterXml()
        => "<character><created>True</created><nuyen>100000</nuyen><vehicles></vehicles><expenses></expenses></character>";

    private static string Digest(string value)
        => CharacterVehicleWorkshopRules.ComputeCharacterDigest(value);

    private static void ExpectInvalid(Action action, string name)
    {
        try { action(); throw new InvalidOperationException($"Assertion failed: {name}"); }
        catch (InvalidOperationException exception) when (!exception.Message.StartsWith("Assertion failed", StringComparison.Ordinal)) { }
    }

    private static void Assert(bool condition, string name)
    {
        if (!condition) throw new InvalidOperationException($"Assertion failed: {name}");
    }

    private sealed class FakeSourceData(CharacterVehicleWorkshopCatalog catalog)
        : ICharacterSourceDataResolver, ICharacterSourceDataContext
    {
        public CharacterVehicleWorkshopCatalog Catalog { get; set; } = catalog;
        public int ResolveCalls { get; private set; }
        public ICharacterSourceDataContext? TryCreateContext(string characterXml) => this;
        public bool TryResolveVehicleWorkshopCatalog(out CharacterVehicleWorkshopCatalog catalog)
        {
            ResolveCalls++;
            catalog = Catalog;
            return true;
        }
    }

    private sealed class FakeCheckpointStore : ISr5CareerVehicleWorkshopCheckpointStore
    {
        public bool FailAppliedWrite { get; set; }
        public Sr5CareerVehicleWorkshopCheckpoint? Current { get; private set; }
        public int WriteCalls { get; private set; }
        public int ClearCalls { get; private set; }
        public int ReadCalls { get; private set; }
        public Sr5CareerVehicleWorkshopCheckpoint? Read(CharacterWorkspaceId workspaceId)
        { ReadCalls++; return Current; }
        public void Write(Sr5CareerVehicleWorkshopCheckpoint checkpoint)
        {
            if (FailAppliedWrite && checkpoint.Phase == Sr5CareerVehicleWorkshopPhase.Applied)
                throw new InvalidOperationException("Simulated post-save checkpoint failure.");
            WriteCalls++;
            Current = checkpoint;
        }
        public void Clear(CharacterWorkspaceId workspaceId)
        {
            ClearCalls++;
            Current = null;
        }
        public void Reload() => Current = Restart().Current;
        public FakeCheckpointStore Restart() => new()
        {
            Current = System.Text.Json.JsonSerializer.Deserialize<Sr5CareerVehicleWorkshopCheckpoint>(
                System.Text.Json.JsonSerializer.Serialize(Current))
        };
    }

    private sealed class FakeWorkspaceStore(string xml, long revision)
        : ISr5CareerVehicleWorkshopWorkspaceStore
    {
        public string Xml { get; private set; } = xml;
        public long Revision { get; private set; } = revision;
        public long? SavedRevisionOverride { get; set; }
        public int WriteCalls { get; private set; }
        public bool AmbiguousWrite { get; set; }
        public bool InterruptAfterWrite { get; set; }
        public int ReadCalls { get; private set; }

        public Sr5CareerVehicleWorkshopWorkspaceSnapshot? Read(CharacterWorkspaceId workspaceId)
        {
            ReadCalls++;
            return workspaceId == WorkspaceId
                ? new(workspaceId, Revision, SavedRevisionOverride ?? Revision, new WorkspaceDocument(Xml))
                : null;
        }

        public void ReplaceBytesAtSameRevision(string xml) => Xml = xml;

        public Sr5CareerVehicleWorkshopWorkspaceWriteResult ReplaceAndCheckpoint(
            Sr5CareerVehicleWorkshopWorkspaceSnapshot expected,
            string characterXml)
        {
            WriteCalls++;
            if (AmbiguousWrite)
                return new(false, false, Revision, Revision, "ambiguous");
            Xml = characterXml;
            Revision++;
            if (InterruptAfterWrite)
            {
                InterruptAfterWrite = false;
                throw new InvalidOperationException("Simulated interruption after saved workspace write.");
            }
            return new(true, false, Revision, Revision, string.Empty);
        }

        public void ExternalReplace(string characterXml)
        {
            Xml = characterXml;
            Revision++;
        }
    }

    private sealed class FakeAuthority : ICharacterVehicleWorkshopAuthority
    {
        public int CommitCalls { get; private set; }
        public int RecoverCalls { get; private set; }
        public int UndoCalls { get; private set; }
        public int PrepareCalls { get; private set; }

        public CharacterVehicleWorkshopPreparation Prepare(
            string characterXml, long contentRevision, CharacterVehicleWorkshopCatalog catalog)
        {
            PrepareCalls++;
            return new(true, [], contentRevision,
                CharacterVehicleWorkshopRules.ComputeCharacterDigest(characterXml),
                decimal.Parse(characterXml.Split("<nuyen>")[1].Split("</nuyen>")[0]),
                catalog.Binding, catalog.DeclaredCatalogDigest, catalog.Chassis,
                catalog.Modifications, catalog.WeaponMountComponents, []);
        }

        public CharacterVehicleWorkshopQuote Quote(
            CharacterVehicleWorkshopPreparation preparation,
            CharacterVehicleWorkshopSelection selection)
            => CharacterVehicleWorkshopRules.Quote(preparation, selection);

        public CharacterVehicleWorkshopCommitResult Commit(
            string characterXml, long revision, CharacterVehicleWorkshopCatalog catalog,
            CharacterVehicleWorkshopCommitCommand command)
        {
            CommitCalls++;
            CharacterVehicleWorkshopPreparation preparation = Prepare(characterXml, revision, catalog);
            CharacterVehicleWorkshopQuote quote = Quote(preparation, command.Selection);
            if (!quote.Exact)
                return Blocked(characterXml, revision, command, quote.Blockers.First());
            string output = characterXml.Replace("</vehicles>",
                $"<workshop-purchase key=\"{CharacterVehicleWorkshopRules.ComputeIdempotencyKeyDigest(command.IdempotencyKey)}\" command=\"{CharacterVehicleWorkshopRules.ComputeCommandDigest(command)}\"/></vehicles>",
                StringComparison.Ordinal).Replace("<nuyen>100000</nuyen>",
                $"<nuyen>{100000m + quote.NuyenDelta}</nuyen>", StringComparison.Ordinal);
            string outputDigest = CharacterVehicleWorkshopRules.ComputeCharacterDigest(output);
            CharacterVehicleWorkshopCommitReceipt unsigned = new(
                revision + 1, outputDigest, revision, preparation.CharacterDigest, preparation.AvailableNuyen,
                preparation.CatalogDigest, quote.QuoteDigest,
                CharacterVehicleWorkshopRules.ComputeIdempotencyKeyDigest(command.IdempotencyKey),
                CharacterVehicleWorkshopRules.ComputeCommandDigest(command),
                command.Selection.NewVehicleInstanceId, command.NewExpenseId, quote.NuyenDelta,
                Digest("vehicle"), Digest("expense"), true, string.Empty);
            CharacterVehicleWorkshopCommitReceipt receipt = unsigned with
            {
                ReceiptDigest = CharacterVehicleWorkshopRules.ComputeReceiptDigest(unsigned)
            };
            return new(CharacterVehicleWorkshopCommitStatus.Committed, string.Empty,
                revision, revision + 1, preparation.CharacterDigest, outputDigest, output,
                command.Selection.NewVehicleInstanceId, command.NewExpenseId, quote.NuyenDelta, receipt);
        }

        public CharacterVehicleWorkshopCommitResult Recover(
            string characterXml, long revision, CharacterVehicleWorkshopCatalog catalog,
            CharacterVehicleWorkshopCommitCommand command)
        {
            RecoverCalls++;
            string key = CharacterVehicleWorkshopRules.ComputeIdempotencyKeyDigest(command.IdempotencyKey);
            if (!characterXml.Contains($"key=\"{key}\"", StringComparison.Ordinal))
                return Blocked(characterXml, revision, command, "not found");
            CharacterVehicleWorkshopPreparation current = Prepare(characterXml, revision, catalog);
            CharacterVehicleWorkshopQuote quote = Quote(current with
            {
                ContentRevision = command.ExpectedContentRevision,
                CharacterDigest = command.ExpectedCharacterDigest,
                AvailableNuyen = 100000m
            }, command.Selection);
            CharacterVehicleWorkshopCommitReceipt unsigned = new(
                revision, current.CharacterDigest, command.ExpectedContentRevision,
                command.ExpectedCharacterDigest, current.AvailableNuyen - quote.NuyenDelta,
                current.CatalogDigest, command.ExpectedQuoteDigest,
                key, CharacterVehicleWorkshopRules.ComputeCommandDigest(command),
                command.Selection.NewVehicleInstanceId, command.NewExpenseId, quote.NuyenDelta,
                Digest("vehicle"), Digest("expense"), true, string.Empty);
            CharacterVehicleWorkshopCommitReceipt receipt = unsigned with
            {
                ReceiptDigest = CharacterVehicleWorkshopRules.ComputeReceiptDigest(unsigned)
            };
            return new(CharacterVehicleWorkshopCommitStatus.Recovered, string.Empty,
                command.ExpectedContentRevision, revision, command.ExpectedCharacterDigest,
                current.CharacterDigest, characterXml, command.Selection.NewVehicleInstanceId,
                command.NewExpenseId, quote.NuyenDelta, receipt);
        }

        public CharacterVehicleWorkshopCommitResult Undo(
            string characterXml, long revision, CharacterVehicleWorkshopCatalog catalog,
            CharacterVehicleWorkshopUndoCommand command)
        {
            UndoCalls++;
            CharacterVehicleWorkshopCommitReceipt receipt = command.Receipt!;
            string nuyen = characterXml.Split("<nuyen>")[1].Split("</nuyen>")[0];
            string output = characterXml.Replace(
                characterXml[characterXml.IndexOf("<workshop-purchase", StringComparison.Ordinal)..
                    (characterXml.IndexOf("/>", characterXml.IndexOf("<workshop-purchase", StringComparison.Ordinal), StringComparison.Ordinal) + 2)],
                string.Empty, StringComparison.Ordinal).Replace($"<nuyen>{nuyen}</nuyen>",
                    $"<nuyen>{decimal.Parse(nuyen) - receipt.NuyenDelta}</nuyen>", StringComparison.Ordinal);
            return new(CharacterVehicleWorkshopCommitStatus.Undone, string.Empty,
                revision, revision + 1,
                CharacterVehicleWorkshopRules.ComputeCharacterDigest(characterXml),
                CharacterVehicleWorkshopRules.ComputeCharacterDigest(output), output,
                receipt.VehicleInstanceId, receipt.ExpenseId, -receipt.NuyenDelta, null);
        }

        private static CharacterVehicleWorkshopCommitResult Blocked(
            string xml, long revision, CharacterVehicleWorkshopCommitCommand command, string reason)
        {
            string digest = CharacterVehicleWorkshopRules.ComputeCharacterDigest(xml);
            return new(CharacterVehicleWorkshopCommitStatus.Blocked, reason, revision, revision,
                digest, digest, xml, command.Selection.NewVehicleInstanceId,
                command.NewExpenseId, 0m, null);
        }
    }
}
