using System.Text.Json;
using Chummer.Application.Owners;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;
using Chummer.Presentation;
using Chummer.Presentation.Overview;

namespace Chummer.Android.Native;

public sealed partial class RunnerSessionCoordinator
{
    private readonly IWorkspaceCurrentWeaponsCapability? _quickActionWeapons;

    // A presenter refresh can invalidate the working state even if the owner,
    // revision and visible Play frame are unchanged when recovery finishes.
    internal long EquipmentWorkspaceEpoch
    {
        get { lock (_workspaceAuthoritySync) return _workspaceAuthorityEpoch; }
    }

    internal async Task<IPlayEquipmentDisplay?> ObservePlayOpeningAsync(Sr5LocalPlayContext context,
        Func<Task> load, CancellationToken token)
    {
        if (_quickActionWeapons is not null && _localPlayClient is { } session
            && _client is IOwnerBoundPlayEquipmentDisplayClient display
                and IOwnerBoundWorkspaceProjectionClient and IOwnerBoundWorkspaceMutationClient
                and IOwnerBoundWorkspaceWeaponsSnapshotDisplayClient)
            return await display.ObservePlayOpeningAsync(session, context.Owner, new CharacterWorkspaceId(context.CharacterId),
                load, token);
        await load();
        return null;
    }

    internal async Task<CharacterWeaponsSection?> ReadQuickActionWeaponsAsync(Sr5LocalPlayContext context,
        Func<bool> isCurrent, CancellationToken token, IPlayEquipmentDisplay? opening = null)
    {
        long epoch = EquipmentWorkspaceEpoch;
        bool Current() => !token.IsCancellationRequested && isCurrent()
            && CaptureLocalPlayContext(context.Appearance) == context && EquipmentWorkspaceEpoch == epoch;
        if (!Current() || _client is not IOwnerBoundWorkspaceProjectionClient client) return null;
        var workspace = new CharacterWorkspaceId(context.CharacterId);
        async Task<CharacterWeaponsSection?> Read(CancellationToken ct)
        {
            if (!Current()) return null;
            if (_quickActionWeapons is not null
                && client is IOwnerBoundWorkspaceWeaponsSnapshotDisplayClient paired
                && (opening is not null || paired.SupportsCurrentWeaponsSnapshot)
                && client is IOwnerBoundWorkspaceMutationClient ownerClient)
            {
                // Core checks the actual owner, complete record and rules again
                // after projection under the same lease. This pair is display-only.
                // Do not publish it as an Android authority proof for other actions.
                using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(ct, _lifetime.Token);
                var execution = await _workspaceOperationCoordinator.RunCurrentAsync(workspace,
                    inner => opening is null
                        ? paired.GetCurrentWeaponsSnapshotAsync(context.Owner, workspace, inner)
                        : opening.ReadAsync(context.Owner, workspace, inner),
                    lifetime.Token);
                if (lifetime.IsCancellationRequested || !execution.CanPublish || !execution.HasValue
                    || execution.Value is not { Success: true, Outcome: WorkspaceOperationOutcome.Success,
                        Value: { Snapshot: { } snapshot, Weapons: { } equipment } }
                    || snapshot.Id != workspace || snapshot.Document.RulesetId != "sr5"
                    || !Current() || ownerClient.CaptureOwnerContext() != context.Owner)
                    return null;
                lock (_workspaceAuthoritySync)
                {
                    var state = State;
                    if (_disposed || lifetime.IsCancellationRequested || epoch != _workspaceAuthorityEpoch
                        || state.DisplayOwnerContext != context.Owner || state.WorkspaceId != workspace
                        || snapshot.ContentRevision != state.ContentRevision || snapshot.SavedRevision != state.SavedRevision)
                        return null;
                }
                return equipment;
            }
            if (opening is not null) return null;
            var before = await TryRefreshWorkspaceAuthorityAsync(workspace, expectedPayloadSha256: null, ct,
                allowReadOnlyProductCapture: true, expectedOwner: context.Owner);
            if (before is null || !before.Matches(State) || !Current()) return null;
            CharacterWeaponsSection? weapons;
            if (_quickActionWeapons is not null
                && client is IOwnerBoundWorkspaceWeaponsDisplayClient { SupportsCurrentWeaponsDisplay: true } observed)
            {
                var result = await observed.GetCurrentWeaponsAsync(context.Owner, workspace, ct);
                if (!result.Success || result.Outcome != WorkspaceOperationOutcome.Success || result.Value is null)
                    return null;
                weapons = result.Value;
            }
            else if (_quickActionWeapons is { } currentWeapons)
            {
                if (_damageJournalOwnerAccessor is not IOwnerContextLeaseAccessor owners) return null;
                // The first Play read can bind a private rules environment. Ask Core
                // for this owner's saved equipment under those rules. A failed
                // admission must never fall back to the ordinary section reader.
                weapons = await Task.Run(() =>
                {
                    ct.ThrowIfCancellationRequested();
                    if (!owners.TryAcquire(context.Owner, out var lease)) return null;
                    using (lease)
                    {
                        if (lease.Stamp != context.Owner) return null;
                        var result = currentWeapons.GetCurrentDisplayWeapons(owners, context.Owner, lease, workspace, ct);
                        return result.Success && result.Outcome == WorkspaceOperationOutcome.Success
                            ? result.Value : null;
                    }
                }, ct);
                if (weapons is null) return null;
            }
            else
            {
                var json = await client.GetSectionAsync(context.Owner, workspace, "weapons", ct);
                weapons = json?.Deserialize<CharacterWeaponsSection>(new JsonSerializerOptions(JsonSerializerDefaults.Web));
            }
            if (!Current()) return null;
            var after = await TryRefreshWorkspaceAuthorityAsync(workspace, expectedPayloadSha256: null, ct,
                allowReadOnlyProductCapture: true, expectedOwner: context.Owner);
            if (before != after || !before.Matches(State) || !Current()) return null;
            return weapons;
        }
        var result = opening is null && _client is IOwnerBoundWorkspaceDisplayObservationClient display
            ? await display.ObserveWorkspaceDisplayAsync(context.Owner, workspace, Read, token)
            : await Read(token);
        return Current() ? result : null;
    }

    // Reuse the local presenter's owner/revision/runtime/overlay admission. This
    // is a projection read only: no dice event, outbox, ammo, damage or Edge write.
    internal async Task<Sr5QuickActionsSource?> ReadQuickActionsAsync(Sr5LocalPlayContext original,
        Func<bool> isCurrent, CancellationToken token, bool includeEquipment = true)
    {
        bool Current() => !token.IsCancellationRequested && isCurrent()
            && CaptureLocalPlayContext(original.Appearance) == original;
        if (!Current()) return null;
        var reader = CreateLocalPlayPresenter(() => Current() ? original : null);
        if (reader is null) return null;
        await reader.LoadAsync(token);
        if (!Current() || reader.Screen.Pending is not null || reader.Screen.Frame is not { } frame
            || frame.Context != original || !reader.IsCurrent(frame)) return null;
        var weapons = includeEquipment ? await ReadQuickActionWeaponsAsync(original, Current, token) : null;
        if (!Current()) return null;
        // Live conditions can change without a saved workspace revision. Always
        // confirm the Play projection, even for an equipment-free Perception roll.
        var confirmation = CreateLocalPlayPresenter(() => Current() ? original : null);
        if (confirmation is null) return null;
        await confirmation.LoadAsync(token);
        if (!Current() || confirmation.Screen.Pending is not null
            || confirmation.Screen.Frame is not { } confirmed || confirmed.Context != original
            || !confirmation.IsCurrent(confirmed) || !Current()) return null;
        var source = new Sr5QuickActionsSource(confirmed, weapons);
        // Keep both full snapshot serializations off the UI thread, alongside the runtime read.
        bool verified = await Task.Run(() =>
        {
            if (new Sr5QuickActionsSource(frame, weapons).ReviewKey != source.ReviewKey) return false;
            token.ThrowIfCancellationRequested();
            return ReadLocalPlayRuntime(original);
        }, token);
        return verified && Current() ? source : null;
    }
}
