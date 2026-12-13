using System.Text.Json;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;
using Chummer.Presentation;
using Chummer.Presentation.Overview;

namespace Chummer.Android.Native;

public sealed partial class RunnerSessionCoordinator
{
    internal async Task<CharacterWeaponsSection?> ReadQuickActionWeaponsAsync(Sr5LocalPlayContext context,
        Func<bool> isCurrent, CancellationToken token)
    {
        bool Current() => !token.IsCancellationRequested && isCurrent()
            && CaptureLocalPlayContext(context.Appearance) == context;
        if (!Current() || _client is not IOwnerBoundWorkspaceProjectionClient client) return null;
        var workspace = new CharacterWorkspaceId(context.CharacterId);
        async Task<CharacterWeaponsSection?> Read(CancellationToken ct)
        {
            if (!Current()) return null;
            var before = await TryRefreshWorkspaceAuthorityAsync(workspace, expectedPayloadSha256: null, ct,
                allowReadOnlyProductCapture: true, expectedOwner: context.Owner);
            if (before is null || !before.Matches(State) || !Current()) return null;
            var json = await client.GetSectionAsync(context.Owner, workspace, "weapons", ct);
            if (!Current()) return null;
            var after = await TryRefreshWorkspaceAuthorityAsync(workspace, expectedPayloadSha256: null, ct,
                allowReadOnlyProductCapture: true, expectedOwner: context.Owner);
            if (before != after || !before.Matches(State) || !Current()) return null;
            return json?.Deserialize<CharacterWeaponsSection>(new JsonSerializerOptions(JsonSerializerDefaults.Web));
        }
        return _client is IOwnerBoundWorkspaceDisplayObservationClient display
            ? await display.ObserveWorkspaceDisplayAsync(context.Owner, workspace, Read, token)
            : await Read(token);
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
            || !confirmation.IsCurrent(confirmed)
            || new Sr5QuickActionsSource(frame, weapons).ReviewKey != new Sr5QuickActionsSource(confirmed, weapons).ReviewKey)
            return null;
        if (!Current() || !await Task.Run(() => ReadLocalPlayRuntime(original), token) || !Current()) return null;
        return new(confirmed, weapons);
    }
}
