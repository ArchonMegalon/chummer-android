using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Application.Session;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Session;
using Chummer.Infrastructure.Workspaces;

namespace Chummer.Android.Native;

// Native transport only. All projection, transfer, recovery and continuation rules remain in Core.
public sealed record Sr5SessionRecoveryView(bool HasJournal, SessionPlayConditionState5412? Live = null,
    SessionPlayConditionState5412? Canonical = null, string? Blocker = null, long? CanonicalRevision = null)
{
    public SessionPlayAmmunition? LiveAmmunition { get; init; }
    public SessionPlayAmmunition? CanonicalAmmunition { get; init; }
    public bool AmmunitionCheckpointPending { get; init; }
    public CharacterSheetAiConditionValues? LiveAi { get; init; }
    public CharacterSheetAiConditionValues? CanonicalAi { get; init; }
    public bool NeedsTransfer => HasJournal && (LiveAi is not null && CanonicalAi is not null
        ? LiveAi != CanonicalAi : Live is not null && Canonical is not null
        && (Live != Canonical || AmmunitionCheckpointPending));
}

public interface ISr5SessionRecoveryBridge
{
    Sr5RecoveryActivity? ReadSavedOutcome(OwnerContextStamp owner, IOwnerContextLease lease,
        string characterId, long savedRevision) => null;
    SessionApiResult<SessionNaturalRecoveryAbsence> InspectUncommittedReservation(OwnerContextStamp owner,
        IOwnerContextLease lease, SessionNaturalRecoveryReview review) => throw new NotSupportedException();
    SessionApiResult<SessionNaturalRecoveryAbsence> ResolveInterruptedReservation(OwnerContextStamp owner,
        IOwnerContextLease lease, SessionNaturalRecoveryReview review) => throw new NotSupportedException();
    Sr5SessionRecoveryView Read(OwnerContextStamp owner, IOwnerContextLease lease, string characterId);
    Sr5SessionRecoveryView ReadAcknowledged(OwnerContextStamp owner, IOwnerContextLease lease, string characterId,
        Guid operationId, string expectedReceiptDigest);
    SessionApiResult<SessionConditionTransferAbsence> InspectUnpublishedTransfer(OwnerContextStamp owner,
        IOwnerContextLease lease, SessionConditionTransferReview review) => throw new NotSupportedException();
    SessionApiResult<SessionConditionTransferReview> ReviewTransfer(OwnerContextStamp owner, IOwnerContextLease lease, string characterId, string operationId);
    SessionApiResult<SessionConditionTransferReceipt> Transfer(OwnerContextStamp owner, IOwnerContextLease lease, SessionConditionTransferReview review);
    SessionApiResult<SessionConditionTransferReceipt> RecoverTransfer(OwnerContextStamp owner, IOwnerContextLease lease, string characterId, string operationId);
    SessionApiResult<SessionNaturalRecoveryReview> Review(OwnerContextStamp owner, IOwnerContextLease lease, Sr5RecoveryRequest request);
    SessionApiResult<SessionNaturalRecoveryReceipt> Execute(OwnerContextStamp owner, IOwnerContextLease lease, SessionNaturalRecoveryReview review, CancellationToken token);
    SessionApiResult<SessionNaturalRecoveryReceipt> Recover(OwnerContextStamp owner, IOwnerContextLease lease, string characterId, Guid operationId);
}

public sealed class Sr5SessionRecoveryBridge(FileWorkspaceStore workspace,
    WorkspaceSessionPlayAuthorityResolver resolver, ICharacterSourceDataResolver sources,
    IOwnerContextLeaseAccessor owners, ISessionPlayStore journal, DurableSessionPlayService service) : ISr5SessionRecoveryBridge
{
    public Sr5RecoveryActivity? ReadSavedOutcome(OwnerContextStamp owner, IOwnerContextLease lease,
        string characterId, long savedRevision)
    {
        if (owners.Capture() != owner || lease.Stamp != owner) throw new InvalidOperationException("Recovery owner changed.");
        return workspace.ReadSavedNaturalRecoveryOutcome(owners, lease, new(characterId), savedRevision);
    }

    private DurableSessionPlayService Bound(OwnerContextStamp owner, IOwnerContextLease lease)
        => service.WithOwnerLease(owners, owner, lease);
    private WorkspaceSessionConditionTransferStore TransferStore(OwnerContextStamp owner, IOwnerContextLease lease)
        => new(workspace, resolver, owners, owner, lease);
    private WorkspaceSessionNaturalRecoveryStore RecoveryStore(OwnerContextStamp owner, IOwnerContextLease lease)
        => new(workspace, resolver, sources, owners, owner, lease);

    public Sr5SessionRecoveryView Read(OwnerContextStamp owner, IOwnerContextLease lease, string characterId)
        => ReadCurrent(owner, lease, characterId, null);

    public Sr5SessionRecoveryView ReadAcknowledged(OwnerContextStamp owner, IOwnerContextLease lease, string characterId,
        Guid operationId, string expectedReceiptDigest)
        => ReadCurrent(owner, lease, characterId, (operationId, expectedReceiptDigest));

    private Sr5SessionRecoveryView ReadCurrent(OwnerContextStamp owner, IOwnerContextLease lease, string characterId,
        (Guid OperationId, string Digest)? expected)
    {
        if (owners.Capture() != owner || lease.Stamp != owner) throw new InvalidOperationException("Recovery owner changed.");
        // Inspect first: opening canonical-only recovery must never manufacture a live origin.
        var origin = journal.Inspect(owner.Owner, characterId, reader => reader?.ReadOrigin());
        if (origin is null) return new(false);
        var projection = Bound(owner, lease).GetCharacterRecoveryProjection(owner.Owner, characterId, out var binding);
        if (projection.Failure is not null || projection.Payload?.Overlay.Play is not { } play)
            return Unavailable(owner, lease, characterId, origin, projection.Failure);
        if (binding is null)
            return new(true, Blocker: "Saved condition authority is unavailable. Reopen the saved runner.");
        // The recovery observation includes the transfer display's condition checks
        // and checkpoint. Reviews and writes still use TransferStore afresh.
        if (play.AiCondition10904 is { } ai)
            return new(true, CanonicalRevision: binding.SavedRevision) { LiveAi = ai.Current, CanonicalAi = binding.Authority.AiCondition10904?.Initial };
        if (play.Condition5412 is not { } live)
            return new(true, Blocker: "Saved condition authority is unavailable.");
        var values = binding.Authority.Trackers.ToDictionary(t => t.TrackerId, t => t.DefaultValue);
        SessionPlayConditionRecovery5412.Seed(binding.Authority, values);
        var canonical = SessionPlayConditionRecovery5412.Project(binding.Authority, values)?.Current;
        bool ammunitionPending = journal.Inspect(owner.Owner, characterId, reader =>
        {
            // Check the exact durable receipt in the same live read that checks
            // ammunition. A returned response alone never clears the pending save.
            if (expected is { } proof)
            {
                var saved = reader?.ReadNaturalRecoveries().SingleOrDefault(item =>
                    item.Intent.Command.Request.OperationId == proof.OperationId)?.Receipt;
                if (saved is null || SessionPlayEncoding.Digest(saved) != proof.Digest)
                    throw new InvalidOperationException("The saved recovery receipt changed.");
            }
            return SessionAmmunitionSettlementRules5712.RequiresSettlement(reader, binding.PlayCheckpoint5712);
        });
        return new(true, live.Current, canonical, canonical is null ? "Saved condition authority is unavailable. Reopen the saved runner." : null, binding.SavedRevision) {
            LiveAmmunition = projection.Payload!.Overlay.Play!.Ammunition,
            CanonicalAmmunition = binding.Authority.Ammunition, AmmunitionCheckpointPending = ammunitionPending
        };
    }

    private Sr5SessionRecoveryView Unavailable(OwnerContextStamp owner, IOwnerContextLease lease,
        string characterId, SessionPlayOrigin origin, SessionPlayFailure? failure)
    {
        // A legacy Play journal can have readable counters without the retained
        // initial-condition authority needed for canonical transfer. Never turn
        // those counters (including a default zero) into saved condition facts.
        if (failure?.Code == "session-continuation-custody-unavailable"
            && origin.Authority.InitialCondition5412 is null && origin.Authority.AiCondition10904 is null)
        {
            string counters = "";
            // Use the ordinary admitted Play read: it still checks the owner,
            // current version, journal replay and every uncertain-outcome fence.
            // This is display only; Live/Canonical remain null and save is blocked.
            var observed = Bound(owner, lease).GetCharacterProjection(owner.Owner, characterId);
            if (observed.Failure is { } blocked)
                return new(true, Blocker: FailureExplanation(blocked));
            if (observed.Failure is null && observed.Payload is { } dashboard)
            {
                var physical = dashboard.Overlay.Trackers.SingleOrDefault(t => t.Definition.TrackerId == "physical");
                var stun = dashboard.Overlay.Trackers.SingleOrDefault(t => t.Definition.TrackerId == "stun");
                if (physical?.Definition.MaximumValue is { } physicalMaximum && stun?.Definition.MaximumValue is { } stunMaximum)
                    counters = $"Recorded Play counters: Physical {physical.CurrentValue}/{physicalMaximum}; Stun {stun.CurrentValue}/{stunMaximum}. ";
            }
            return new(true, Blocker: counters
                + "This Play journal began without retained saved-condition authority. Its counters cannot establish the saved wounds, and reopening Play cannot supply that authority. "
                + "Keep this journal. Reconcile its changes with the actual wounds in the source character, then import a separate corrected runner with retained rules for future Play and recovery. Do not record the same damage again.");
        }
        return new(true, Blocker: FailureExplanation(failure));
    }

    private static string FailureExplanation(SessionPlayFailure? failure) => failure?.OperationId is not null
        ? "An earlier Play save or recovery action needs its original result checked. Return to the original action and check its result before reviewing recovery. Do not record the action again."
        : "Live condition is unavailable. Check the original pending result or reopen Play before reviewing recovery.";

    public SessionApiResult<SessionConditionTransferAbsence> InspectUnpublishedTransfer(OwnerContextStamp owner,
        IOwnerContextLease lease, SessionConditionTransferReview review)
        => Bound(owner, lease).InspectUnpublishedConditionTransfer(owner.Owner, review.CharacterId, review, TransferStore(owner, lease));
    public SessionApiResult<SessionConditionTransferReview> ReviewTransfer(OwnerContextStamp owner, IOwnerContextLease lease, string characterId, string operationId)
        => Bound(owner, lease).ReviewConditionTransfer(owner.Owner, characterId, operationId, TransferStore(owner, lease));
    public SessionApiResult<SessionConditionTransferReceipt> Transfer(OwnerContextStamp owner, IOwnerContextLease lease, SessionConditionTransferReview review)
        => Bound(owner, lease).TransferCondition(owner.Owner, review.CharacterId, review, true, TransferStore(owner, lease));
    public SessionApiResult<SessionConditionTransferReceipt> RecoverTransfer(OwnerContextStamp owner, IOwnerContextLease lease, string characterId, string operationId)
    {
        var bound = Bound(owner, lease);
        var original = bound.InspectConditionTransfer(owner.Owner, characterId, operationId);
        return original.Failure is null && original.Payload is not null ? original
            : bound.RecoverConditionTransfer(owner.Owner, characterId, operationId, TransferStore(owner, lease));
    }
    public SessionApiResult<SessionNaturalRecoveryAbsence> InspectUncommittedReservation(OwnerContextStamp owner,
        IOwnerContextLease lease, SessionNaturalRecoveryReview review)
        => Bound(owner, lease).InspectUncommittedNaturalRecoveryReservation(owner.Owner, review.CharacterId,
            review, RecoveryStore(owner, lease));
    public SessionApiResult<SessionNaturalRecoveryAbsence> ResolveInterruptedReservation(OwnerContextStamp owner,
        IOwnerContextLease lease, SessionNaturalRecoveryReview review)
    {
        var command = review.Recovery.Command with { ExplicitlyConfirmed = true };
        var result = Bound(owner, lease).ResolveInterruptedNaturalRecoveryReservation(owner.Owner, review.CharacterId,
            command.Request.OperationId, review, RecoveryStore(owner, lease));
        if (result.Failure is { } failure) return SessionApiResult<SessionNaturalRecoveryAbsence>.Failed(failure);
        if (!result.IsImplemented || result.Payload is not { } noEffect || noEffect.OperationId != command.Request.OperationId)
            return SessionApiResult<SessionNaturalRecoveryAbsence>.Failed(SessionPlayFailures.Unavailable("recovery-no-effect-proof-unavailable"));
        // Only Core's exact-review resolution can grant this proof. A read-only
        // NoEffect lookup cannot authorize dismissal, and this is never a recovery receipt.
        return SessionApiResult<SessionNaturalRecoveryAbsence>.Implemented(new(noEffect.OperationId,
            CharacterSr5NaturalRecoveryTransaction.Digest(command)));
    }
    internal SessionApiResult<SessionNaturalRecoveryReview> ReviewExisting(OwnerContextStamp owner,
        IOwnerContextLease lease, Sr5RecoveryRequest request, long savedRevision)
        => Bound(owner, lease).ReviewExistingNaturalRecovery(owner.Owner, request.WorkspaceId.Value, request,
            RecoveryStore(owner, lease), savedRevision);

    public SessionApiResult<SessionNaturalRecoveryReview> Review(OwnerContextStamp owner, IOwnerContextLease lease, Sr5RecoveryRequest request)
        => Bound(owner, lease).ReviewNaturalRecovery(owner.Owner, request.WorkspaceId.Value, request, RecoveryStore(owner, lease));
    public SessionApiResult<SessionNaturalRecoveryReceipt> Execute(OwnerContextStamp owner, IOwnerContextLease lease, SessionNaturalRecoveryReview review, CancellationToken token)
        => Bound(owner, lease).ExecuteNaturalRecovery(owner.Owner, review.CharacterId, review, true, RecoveryStore(owner, lease), token);
    public SessionApiResult<SessionNaturalRecoveryReceipt> Recover(OwnerContextStamp owner, IOwnerContextLease lease, string characterId, Guid operationId)
    {
        var bound = Bound(owner, lease);
        // Original recovery also repairs 5485's missing durable acknowledgement marker.
        // It never executes a new command or draws entropy, even when the journal already has the receipt.
        return bound.RecoverNaturalRecovery(owner.Owner, characterId, operationId, RecoveryStore(owner, lease));
    }
}
