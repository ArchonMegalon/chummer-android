using System.Globalization;
using System.Text.Json;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Application.Session;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Session;
using Chummer.Presentation.Overview;

namespace Chummer.Android.Native;

public sealed partial class RunnerSessionCoordinator
{
    private readonly ISessionRccConfigurationService? _rccService;
    private readonly ISessionPlayStore? _rccPlayStore;
    private readonly Sr5RccConfigurationJournal? _rccJournal;

    internal Sr5RccConfigurationFlow? CreateRccConfigurationFlow(Sr5BeforeRunGearFrame frame,
        SessionRccConfigurationContext context, Func<bool> current)
    {
        if (_rccService is null || _rccPlayStore is null || _rccJournal is null || _localPlayRuntime is null) return null;
        bool Current() => current() && IsBeforeRunGearCurrent(frame) && frame.Catalog is not null;
        return new(context, Current,
            token => ReadRccConfigurationAsync(frame, Current, token),
            async (request, token) =>
            {
                var state = await ReadRccConfigurationAsync(frame, Current, token);
                if (state.Pending is not null || state.Snapshot is not { Play: { } play } snapshot)
                    throw new InvalidOperationException("Read or recover the original RCC setup first.");
                var selected = request.Selection;
                // Stable ordering only. Core remains the authority for all configuration rules.
                request = request with { Selection = selected with {
                    ConnectedDroneIds = selected.ConnectedDroneIds.Order().ToArray(),
                    RunningAutosofts = selected.RunningAutosofts.OrderBy(p => p.ProgramId).ToArray(),
                    LocalProgramIds = selected.LocalProgramIds.Order().ToArray() } };
                var review = await ReviewRccConfigurationAsync(frame, request, token);
                var previous = play.RccConfiguration?.Configurations.SingleOrDefault(c => c.Selection.ConsoleId == selected.ConsoleId);
                if (!Current() || (context == SessionRccConfigurationContext.Preparation && play.InitiativeScore is not null))
                    throw new InvalidOperationException("Preparation is available only outside initiative.");
                // The live route exposes only the allocation transition supported by the typed Core command.
                if (context == SessionRccConfigurationContext.ManualAllocation && (previous is null
                    || !SameRcc(previous.Selection with { Sharing = request.Selection.Sharing, NoiseReduction = request.Selection.NoiseReduction }, request.Selection)))
                    throw new InvalidOperationException("Prepare connections and programs in Before Run. Live Play changes allocation only.");
                if (previous is not null && SameRcc(previous.Selection, request.Selection))
                    throw new InvalidOperationException("This RCC setup is already saved.");
                return new(new(Guid.NewGuid().ToString("N"), "android-local", snapshot.OverlayId,
                    snapshot.BaseCharacterVersion, play.ReplicaCursor, previous?.Digest, request, context), review, previous);
            }, q => ApplyRccConfigurationAsync(frame, q, Current));
    }

    private static bool SameRcc<T>(T a, T b) => JsonSerializer.Serialize(a) == JsonSerializer.Serialize(b);

    private async Task<Sr5LocalPlayContext> RccContextAsync(Sr5BeforeRunGearFrame frame, Func<bool> current, CancellationToken token)
    {
        if (!current() || CaptureLocalPlayContext(0) is not { } first) throw new InvalidOperationException("Reload the saved runner.");
        await Task.Run(() => ReadLocalPlayRuntime(first), token);
        var context = CaptureLocalPlayContext(0);
        if (!current() || context is not { CleanSaved: true } || context.Owner != frame.Owner
            || context.CharacterId != frame.Selection.WorkspaceId.Value || string.IsNullOrWhiteSpace(context.RuntimeFingerprint))
            throw new InvalidOperationException("Reload the current saved runner and rules.");
        return context;
    }
    private static bool RccMatches(Sr5LocalPlayContext context, SessionOverlaySnapshot snapshot)
        => snapshot.BaseCharacterVersion.CharacterId == context.CharacterId && snapshot.BaseCharacterVersion.RulesetId == "sr5"
            && snapshot.BaseCharacterVersion.VersionId == context.Revision.ToString(CultureInfo.InvariantCulture)
            && snapshot.BaseCharacterVersion.RuntimeFingerprint == context.RuntimeFingerprint && snapshot.Play is not null;

    private async Task<Sr5RccRead> ReadRccConfigurationAsync(Sr5BeforeRunGearFrame frame, Func<bool> current, CancellationToken token)
    {
        var context = await RccContextAsync(frame, current, token);
        // Fresh gear read checks current retained rule environment as well as owner, runner and revision.
        var gear = await PrepareBeforeRunGearAsync(token);
        if (!current() || gear.Catalog is null || gear.Retained is not null || gear.Blocker is not null
            || !SameRcc(CharacterRccConfigurationQuery.Parent(gear.Catalog), CharacterRccConfigurationQuery.Parent(frame.Catalog!)))
            throw new InvalidOperationException("Equipment or rules changed. Reload the RCC setup.");
        return await Task.Run(() =>
        {
            if (_damageJournalOwnerAccessor is not IOwnerContextLeaseAccessor owners
                || !owners.TryAcquire(context.Owner, out var lease) || lease is null) throw new IOException("RCC owner changed.");
            using (lease)
            {
                if (!current() || CaptureLocalPlayContext(0) != context || !ReadLocalPlayRuntime(context)) throw new IOException("RCC context changed.");
                var pending = _rccJournal!.ReadPending(context.Owner.Owner.NormalizedValue, context.CharacterId);
                if (pending is not null)
                {
                    var command = pending.Command;
                    if (command.BaseCharacterVersion.CharacterId != context.CharacterId
                        || command.BaseCharacterVersion.VersionId != context.Revision.ToString(CultureInfo.InvariantCulture)
                        || command.BaseCharacterVersion.RuntimeFingerprint != context.RuntimeFingerprint
                        || !SameRcc(command.Configuration.ExpectedParent, CharacterRccConfigurationQuery.Parent(gear.Catalog)))
                        return new Sr5RccRead(null, pending, null, "The original RCC setup belongs to a different saved runner or rule environment. It has not been resent.");
                    // Inspect is the read-only store API. Never call Recover: Core Recover can finish a prepared write.
                    var result = _rccPlayStore!.Inspect(context.Owner.Owner, context.CharacterId, reader =>
                    {
                        var original = reader?.ReadOperations().SingleOrDefault(o => o.Intent.OperationId == command.OperationId);
                        if (original is null) return null;
                        if (reader!.ReadOrigin()?.OverlayId != command.OverlayId || original.Intent.OverlayId != command.OverlayId
                            || original.Intent.BaseCharacterVersion != command.BaseCharacterVersion || original.Intent.Events.Count != 1)
                            throw new IOException("The original RCC session changed.");
                        var e = original.Intent.Events[0];
                        if (e.ActorId != context.Owner.Owner.NormalizedValue || e.OverlayId != command.OverlayId
                            || e.BaseCharacterVersion != command.BaseCharacterVersion || e.EventType != "rcc.configuration.apply" || !e.Payload.TryGetValue("rcc", out var value)
                            || value.StringValue is null) throw new IOException("The original operation is not an RCC setup.");
                        // Decode only the stored typed command; never reconstruct a rule result or a replay event.
                        using var json = JsonDocument.Parse(value.StringValue);
                        var node = json.RootElement.EnumerateObject().Single(p => string.Equals(p.Name, "command", StringComparison.OrdinalIgnoreCase));
                        var stored = node.Value.Deserialize<SessionRccConfigurationCommand>(new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                        if (!SameRcc(stored, command)) throw new IOException("The original RCC command changed.");
                        return original.Result;
                    });
                    if (result is null) return new Sr5RccRead(null, pending, null, "The original RCC outcome is still unknown. Check again; no action was resent.");
                    if (result.OperationId != command.OperationId || result.Snapshot is { } snapshot
                        && (snapshot.OverlayId != command.OverlayId || !RccMatches(context, snapshot))) throw new IOException("The RCC result binding changed.");
                    if (!current() || owners.Capture() != context.Owner || !ReadLocalPlayRuntime(context)) throw new IOException("RCC context changed.");
                    _rccJournal.Complete(pending);
                    return new Sr5RccRead(result.Snapshot, null, result);
                }
                if (_localPlayJournal?.ReadPending(context.Owner.Owner.NormalizedValue, context.CharacterId) is not null)
                    return new Sr5RccRead(null, null, null, "Resolve the original pending local Play action before reviewing RCC setup.");
            }
            // A normal open may create the Core journal origin. Recovery above never does so.
            var read = _rccService!.Read(context.Owner, context.CharacterId);
            if (!current() || CaptureLocalPlayContext(0) != context || !ReadLocalPlayRuntime(context)) throw new IOException("RCC context changed.");
            return read.Payload is { } dashboard && dashboard.RuntimeFingerprint == context.RuntimeFingerprint
                && RccMatches(context, dashboard.Overlay)
                ? new Sr5RccRead(dashboard.Overlay, null, null)
                : new Sr5RccRead(null, null, null, "RCC setup is unavailable. Reload current Play and resolve any original pending action.");
        }, token);
    }

    private async Task<Sr5RccRead> ApplyRccConfigurationAsync(Sr5BeforeRunGearFrame frame, Sr5RccQuote quote, Func<bool> current)
    {
        await _localPlayMutations.WaitAsync();
        Sr5RccPending? pending = null;
        try
        {
            var context = await RccContextAsync(frame, current, CancellationToken.None);
            Sr5RccRead? outcome = null;
            var blocker = await RunLocalPlayMutationAsync(context, current, async () =>
            {
                // Re-read the exact session before durable custody and dispatch. Core validates again under its workspace lease.
                var now = await ReadRccConfigurationAsync(frame, current, CancellationToken.None);
                if (now.Pending is not null || now.Snapshot is not { Play: { } play } snapshot
                    || snapshot.OverlayId != quote.Command.OverlayId || snapshot.BaseCharacterVersion != quote.Command.BaseCharacterVersion
                    || play.ReplicaCursor != quote.Command.ExpectedCursor || !current())
                    throw new InvalidOperationException("The session changed. Read and review the RCC setup again.");
                await Task.Run(() =>
                {
                    if (!current() || CaptureLocalPlayContext(0) != context || !ReadLocalPlayRuntime(context)) throw new IOException("RCC context changed.");
                    pending = _rccJournal!.Prepare(context.Owner.Owner.NormalizedValue, context.CharacterId, quote.Command);
                    // No cancellation after custody: Back hides the page, never cancels or resends this operation.
                    var applied = _rccService!.Apply(context.Owner, context.CharacterId, pending.Command);
                    if (applied.Payload is { } result && result.OperationId == pending.Command.OperationId
                        && (result.Failure is not null || result.Snapshot is not null)
                        && (result.Snapshot is null || (result.Snapshot.OverlayId == quote.Command.OverlayId && RccMatches(context, result.Snapshot))))
                    {
                        _rccJournal.Complete(pending); outcome = new(result.Snapshot, null, result);
                    }
                    else if (applied.Failure is { Kind: "validation" or "conflict" } failure
                        && failure.Code != "session-owner-lease-changed")
                    {
                        // A definite typed refusal is terminal. Unavailable/transport/owner uncertainty retains custody.
                        _rccJournal.Complete(pending);
                        outcome = new(null, null, null, "Core rejected this RCC setup; no configuration was applied. Read the current setup and review again.");
                    }
                    else outcome = new(null, pending, null, "The original RCC outcome needs read-only recovery. No new request will be sent.");
                });
            }, CancellationToken.None);
            return outcome ?? new(null, pending, null, blocker ?? "The RCC setup was not sent. Reload and review again.");
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            return new(null, pending, null, pending is null ? "The session changed. Reload and review again; no RCC setup was sent."
                : "The original RCC outcome is unknown. Use read-only recovery; do not send a replacement.");
        }
        finally { _localPlayMutations.Release(); }
    }
}
