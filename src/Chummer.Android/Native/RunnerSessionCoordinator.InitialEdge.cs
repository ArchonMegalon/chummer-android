using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Application.Session;
using Chummer.Contracts.Workspaces;
using Chummer.Presentation;
using Chummer.Presentation.Overview;

namespace Chummer.Android.Native;

public sealed partial class RunnerSessionCoordinator
{
    // Only the two eligibility reads and their awaited saved-condition display
    // share this evaluation. Each read still checks live authority and journals;
    // no observation reaches Edge, full Play admission or a later action.
    internal async Task<bool> ObserveOpeningSavedDamageAsync(Sr5LocalPlayContext context,
        Func<CancellationToken, Task<bool>> read, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        // The inner condition read can finish before the outer observation.
        // A new appearance must drain both, even if its predecessor canceled.
        // The unsupported-client path also has eligibility reads on either
        // side of that condition read; join its entire callback as well.
        var drained = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_conditionMonitorReadsGate) _conditionMonitorReads.Add(drained.Task);
        try
        {
            bool observed = _client is IOwnerBoundWorkspaceDisplayObservationClient
                { SupportsNestedDisplayObservations: true } display
                ? await display.ObserveWorkspaceDisplayAsync(context.Owner,
                    new CharacterWorkspaceId(context.CharacterId), read, token)
                : await read(token);
            token.ThrowIfCancellationRequested();
            return observed && CaptureLocalPlayContext(context.Appearance) == context;
        }
        finally
        {
            lock (_conditionMonitorReadsGate) _conditionMonitorReads.Remove(drained.Task);
            drained.TrySetResult();
        }
    }

    // Display eligibility only. An unused origin is allowed; initial Edge has
    // deliberately stricter authority and must not be used to admit this read.
    internal async Task<NativeWorkspaceAuthoritySnapshot?> ReadOpeningSavedDamageEligibilityAsync(
        Sr5LocalPlayContext context, CancellationToken token)
    {
        bool Current() => !token.IsCancellationRequested && context.CleanSaved && context.Revision > 0
            && !string.IsNullOrWhiteSpace(context.RuntimeFingerprint)
            && CaptureLocalPlayContext(context.Appearance) == context;
        if (!Current() || _localPlayClient is not { SupportsDurableLocalPlay: true }
            || _rccPlayStore is null || _localPlayJournal is null
            || _damageJournalOwnerAccessor is not IOwnerContextLeaseAccessor owners
            || _client is not IOwnerBoundWorkspaceMutationClient client) return null;
        try
        {
            bool Inspect(string? source)
            {
                token.ThrowIfCancellationRequested();
                if (!owners.TryAcquire(context.Owner, out var lease) || lease is null) return false;
                using (lease)
                {
                    if (lease.Stamp != context.Owner || !Current()
                        || _localPlayJournal.ReadPending(context.Owner.Owner.NormalizedValue, context.CharacterId) is not null)
                        return false;
                    return _rccPlayStore.Inspect(context.Owner.Owner, context.CharacterId, reader =>
                    {
                        if (reader is null) return true;
                        // Any history, including a failed or uncertain intent,
                        // belongs to full Play/recovery rather than this preview.
                        if (reader.ReadOperations().Count != 0 || reader.ReadConditionTransfers().Count != 0
                            || reader.ReadNaturalRecoveries().Count != 0 || reader.ReadCalendarContinuations().Count != 0
                            || reader.ReadFocusContinuations7490().Count != 0) return false;
                        var origin = reader.ReadOrigin();
                        return origin is null || origin.Authority.Binding is { } binding
                            && binding.OwnerId == context.Owner.Owner.NormalizedValue
                            && binding.Version.CharacterId == context.CharacterId
                            && binding.Version.VersionId == context.Revision.ToString(System.Globalization.CultureInfo.InvariantCulture)
                            && binding.Version.RulesetId == "sr5"
                            && binding.Version.RuntimeFingerprint == context.RuntimeFingerprint
                            && (source is null || binding.SourceDigest == source);
                    });
                }
            }
            Task<bool> InspectAsync(string? source) =>
                _damageJournalOwnerAccessor is AndroidAccountOwnerContextAccessor androidOwner
                    ? androidOwner.RunReadAsync(context.Owner, () => Inspect(source), token)
                    : Task.Run(() => Inspect(source), token);

            // Reject known stale origins and pending/history before loading the
            // workspace. This read only rejects; final admission repeats every
            // journal fence and also compares the exact saved source digest.
            if (!await InspectAsync(null) || !Current()) return null;
            if (await ReadLocalPlayRecoveryBlockAsync(context, token) is not null || !Current()) return null;
            var read = await client.GetWorkspaceAsync(context.Owner, new CharacterWorkspaceId(context.CharacterId), token);
            if (!Current() || !read.Success || read.Value is not { } saved
                || saved.Id.Value != context.CharacterId || saved.ContentRevision != context.Revision
                || saved.SavedRevision != context.Revision || saved.Document.RulesetId != "sr5") return null;
            string source = SessionPlayEncoding.Digest(saved.Document.State);
            bool eligible = await InspectAsync(source);
            return eligible && Current()
                ? new(saved.Id.Value, saved.ContentRevision, saved.SavedRevision,
                    Sha256Hex(saved.Document.Content), ComputeDocumentAuthoritySha256(saved.Document)) : null;
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException
            or InvalidOperationException or System.Text.Json.JsonException or SessionPlayException)
        {
            // Inspection is optional and never repairs or recovers a journal.
            // Full Play retains its own admission and failure reporting.
            return null;
        }
    }

    internal async Task<CharacterInitialEdgeReview?> ReadInitialPlayEdgeAsync(Sr5LocalPlayContext context,
        CancellationToken token)
    {
        if (_localPlayClient is not { SupportsDurableLocalPlay: true } || !context.CleanSaved || CaptureLocalPlayContext(context.Appearance) != context
            || _careerGearEquipmentService is not ICharacterInitialEdgeService edge) return null;
        if (await ReadLocalPlayRecoveryBlockAsync(context, token) is not null) return null;
        CharacterInitialEdgeReview? Read()
        {
            try
            {
                if (_localPlayJournal is null || _localPlayJournal.ReadPending(context.Owner.Owner.NormalizedValue,
                    context.CharacterId) is not null) return null;
            }
            catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException
                or InvalidOperationException or System.Text.Json.JsonException) { return null; }
            return edge.ReadInitialEdge(context.Owner, new(context.CharacterId), context.Revision, token);
        }
        var result = _damageJournalOwnerAccessor is AndroidAccountOwnerContextAccessor androidOwner
            ? await androidOwner.RunReadAsync(context.Owner, Read, token)
            : await Task.Run(Read, token);
        return CaptureLocalPlayContext(context.Appearance) == context ? result : null;
    }

}
