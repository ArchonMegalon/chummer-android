using System.Text.Json;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Presentation;

namespace Chummer.Android.Native;

// Read/navigation admission only. Neither record grants payment authority.
internal sealed record CareerSocialEntry(
    OwnerContextStamp Owner, Sr5AfterRunRewardRunnerBinding Runner);

internal sealed record CareerLifestylesScreen(
    CareerSocialEntry Entry, CharacterLifestylesSection Section);

public sealed partial class RunnerSessionCoordinator
{
    private Sr5AfterRunRewardRunnerBinding? CaptureCareerNavigationBinding()
        => PreferencesSr5CareerCheckpointOwnerAuthority.TryReadForNavigation() is Guid id
            ? CaptureAfterRunRewardBinding(id)
            : null;

    // Before-run navigation is independent of legacy action-probe errors (for
    // example a saved runner with no EDG attribute). Keep the error intact; this
    // admission is not mutation authority. Destinations must read their exact
    // owner-bound Core projection and retain their operation/journal gates.
    internal CareerSocialEntry? CaptureBeforeRunEntry()
    {
        if (State.DisplayOwnerContext is not { IsValid: true } owner) return null;
        if (CaptureCareerNavigationBinding() is not { } runner) return null;
        var entry = new CareerSocialEntry(owner, runner);
        return IsBeforeRunEntryCurrent(entry) ? entry : null;
    }

    internal bool IsBeforeRunEntryCurrent(CareerSocialEntry entry, bool requireRevision = true)
    {
        if (CaptureCareerNavigationBinding() is not { } current) return false;
        return !_disposed && entry.Owner.IsValid
            && IsSavedBeforeRunSelection(entry.Runner) && IsSavedBeforeRunSelection(current)
            && current.SameSelection(entry.Runner)
            && (!requireRevision || current.ContentRevision == entry.Runner.ContentRevision
                && current.SavedRevision == entry.Runner.SavedRevision)
            && State.ConflictState is null && IsCareerNavigationOwnerCurrent(entry.Owner)
            && _shellPresenter.State.OwnerContext == entry.Owner;
    }

    private static bool IsSavedBeforeRunSelection(Sr5AfterRunRewardRunnerBinding runner)
        => runner.OwnerId != Guid.Empty && runner.ActivationGeneration > 0
            && CharacterAfterRunRewardProjector.IsValidWorkspaceId(runner.WorkspaceId)
            && runner.Created && string.Equals(runner.GameEdition, "SR5", StringComparison.OrdinalIgnoreCase)
            && runner.ContentRevision > 0 && runner.SavedRevision == runner.ContentRevision
            && !runner.IsDirty && !runner.IsBusy;

    internal CareerSocialEntry? CaptureCareerSocialEntry()
    {
        if (State.DisplayOwnerContext is not { IsValid: true } owner) return null;
        if (CaptureCareerNavigationBinding() is not { } runner) return null;
        var entry = new CareerSocialEntry(owner, runner);
        return IsCareerSocialEntryCurrent(entry) ? entry : null;
    }

    internal bool IsCareerSocialEntryCurrent(CareerSocialEntry entry)
    {
        if (CaptureCareerNavigationBinding() is not { } current) return false;
        return !_disposed && entry.Runner.IsCleanSavedSr5() && current.IsCleanSavedSr5()
            && current.SameSelection(entry.Runner)
            && current.ContentRevision == entry.Runner.ContentRevision
            && current.SavedRevision == entry.Runner.SavedRevision
            && State.ConflictState is null
            && IsCareerNavigationOwnerCurrent(entry.Owner);
    }

    internal async Task<CareerLifestylesScreen?> LoadCareerLifestylesAsync(
        CareerSocialEntry entry, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!IsCareerSocialEntryCurrent(entry)) return null;
        var before = await CaptureSr5CareerWizardWorkspaceAuthorityAsync(token);
        if (before is null || !IsCareerSocialEntryCurrent(entry)) return null;

        CharacterLifestylesSection? section = null;
        if (_client is IOwnerBoundWorkspaceProjectionClient client)
        {
            try
            {
                // Preserve the authoritative ordinary/legacy read. Core refuses
                // this generic read when a retained current environment is required.
                var payload = await client.GetSectionAsync(entry.Owner, entry.Runner.WorkspaceId,
                    "lifestyles", token);
                section = payload.Deserialize<CharacterLifestylesSection>(
                    new JsonSerializerOptions(JsonSerializerDefaults.Web));
            }
            catch (InvalidOperationException)
            {
                // Missing section/current-environment refusal: use only the typed
                // current route below, never an ambient or unleased retry.
            }
        }
        token.ThrowIfCancellationRequested();
        if (!IsCareerSocialEntryCurrent(entry)) return null;
        if (section?.Lifestyles is null)
        {
            if (_careerLifestyleMaintenance is null) return null;
            var loaded = await Task.Run(() => WithLifestyleMaintenanceOwner(entry, true,
                lease => _careerLifestyleMaintenance.LoadCurrent(_damageJournalOwnerAccessor!,
                    entry.Owner, lease, entry.Runner.WorkspaceId)), token);
            token.ThrowIfCancellationRequested();
            if (!IsCareerSocialEntryCurrent(entry)
                || loaded.Outcome != CharacterCareerLifestyleMaintenanceOutcome.Available
                || loaded.CurrentWorkspaceRevision != entry.Runner.SavedRevision
                || loaded.DisplaySection?.Lifestyles is null) return null;
            section = loaded.DisplaySection;
        }
        var after = await CaptureSr5CareerWizardWorkspaceAuthorityAsync(token);
        token.ThrowIfCancellationRequested();
        if (before != after || !before.Matches(State)
            || !IsCareerSocialEntryCurrent(entry)) return null;

        return new(entry, section);
    }

    private readonly object _conditionMonitorReadsGate = new();
    private readonly HashSet<Task> _conditionMonitorReads = [];

    // The coordinator outlives issued pages. A newly issued Play page must also
    // drain an old page's canceled observation before attempting session admission.
    internal Task WaitForConditionMonitorReadsAsync(CancellationToken token)
    {
        Task drained;
        lock (_conditionMonitorReadsGate)
            drained = Task.WhenAll(_conditionMonitorReads);
        return drained.WaitAsync(token);
    }

    // Display admission only; alternate Core/Matrix tracks do not require damage-edit permission.
    internal async Task<CharacterConditionMonitorSection?> LoadBeforeRunConditionMonitorAsync(
        CareerSocialEntry entry, Func<bool> isPageCurrent, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!isPageCurrent() || !IsBeforeRunEntryCurrent(entry))
            return null;
        // Reuse only immutable evaluation across these three awaited display reads.
        // Each read retains its live owner/record/source fences. Return detached
        // tracks only after the observation has completed and retired.
        var drained = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_conditionMonitorReadsGate) _conditionMonitorReads.Add(drained.Task);
        try
        {
            return await (_client is IOwnerBoundWorkspaceDisplayObservationClient display
                ? display.ObserveWorkspaceDisplayAsync(entry.Owner, entry.Runner.WorkspaceId,
                    current => ReadBeforeRunConditionMonitorAsync(entry, isPageCurrent, current), token)
                : ReadBeforeRunConditionMonitorAsync(entry, isPageCurrent, token));
        }
        finally
        {
            // Completion, not cancellation of a waiter, retires the observation.
            // Its original caller still owns errors and stale-result handling.
            lock (_conditionMonitorReadsGate) _conditionMonitorReads.Remove(drained.Task);
            drained.TrySetResult();
        }
    }

    private async Task<CharacterConditionMonitorSection?> ReadBeforeRunConditionMonitorAsync(
        CareerSocialEntry entry, Func<bool> isPageCurrent, CancellationToken token)
    {
        bool IsCurrent() => !token.IsCancellationRequested && isPageCurrent()
            && IsBeforeRunEntryCurrent(entry);
        token.ThrowIfCancellationRequested();
        if (!IsCurrent() || _client is not IOwnerBoundWorkspaceProjectionClient client) return null;
        var before = await TryRefreshWorkspaceAuthorityAsync(
            entry.Runner.WorkspaceId, expectedPayloadSha256: null, token,
            allowReadOnlyProductCapture: true, expectedOwner: entry.Owner);
        if (before is null || !before.Matches(State) || !IsCurrent()) return null;
        var payload = await client.GetSectionAsync(
            entry.Owner, entry.Runner.WorkspaceId, "conditionmonitor", token);
        token.ThrowIfCancellationRequested();
        if (!IsCurrent()) return null;
        // A missing field must not deserialize into a healthy zero or an ordinary-track alias.
        if (payload is not System.Text.Json.Nodes.JsonObject fields) return null;
        if (!HasInt("physicalTrack") || !HasInt("physicalFilled") || !HasInt("physicalOverflow")
            || !HasInt("stunTrack") || !HasInt("stunFilled")
            || !HasBool("physicalActsAsCore") || !HasBool("stunActsAsMatrix") || !HasBool("created"))
            return null;
        var section = payload.Deserialize<CharacterConditionMonitorSection>(
            new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var after = await TryRefreshWorkspaceAuthorityAsync(
            entry.Runner.WorkspaceId, expectedPayloadSha256: null, token,
            allowReadOnlyProductCapture: true, expectedOwner: entry.Owner);
        token.ThrowIfCancellationRequested();
        if (section is not { Created: true } || before != after || !before.Matches(State) || !IsCurrent())
            return null;
        return section;

        bool HasInt(string name) => fields[name] is System.Text.Json.Nodes.JsonValue value
            && value.TryGetValue<int>(out _);
        bool HasBool(string name) => fields[name] is System.Text.Json.Nodes.JsonValue value
            && value.TryGetValue<bool>(out _);
    }

    // The saved-dose page uses the same owner-bound display observation and exact
    // persisted revision fences as the other before-run reads. Read the actual
    // sheet: stock and recipe previews cannot describe a saved active use.
    internal Task<System.Text.Json.Nodes.JsonNode?> LoadBeforeRunSavedDoseSheetAsync(
        CareerSocialEntry entry, Func<bool> isPageCurrent, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!isPageCurrent() || !IsDrugDoseCurrent(entry))
            return Task.FromResult<System.Text.Json.Nodes.JsonNode?>(null);
        return _client is IOwnerBoundWorkspaceDisplayObservationClient display
            ? display.ObserveWorkspaceDisplayAsync(entry.Owner, entry.Runner.WorkspaceId,
                current => ReadBeforeRunSavedDoseSheetAsync(entry, isPageCurrent, current), token)
            : ReadBeforeRunSavedDoseSheetAsync(entry, isPageCurrent, token);
    }

    private async Task<System.Text.Json.Nodes.JsonNode?> ReadBeforeRunSavedDoseSheetAsync(
        CareerSocialEntry entry, Func<bool> isPageCurrent, CancellationToken token)
    {
        bool IsCurrent() => !token.IsCancellationRequested && isPageCurrent() && IsDrugDoseCurrent(entry);
        token.ThrowIfCancellationRequested();
        if (!IsCurrent() || _client is not IOwnerBoundWorkspaceProjectionClient client) return null;
        var before = await TryRefreshWorkspaceAuthorityAsync(
            entry.Runner.WorkspaceId, expectedPayloadSha256: null, token,
            allowReadOnlyProductCapture: true, expectedOwner: entry.Owner);
        if (before is null || !before.Matches(State) || !IsCurrent()) return null;
        var payload = await client.GetSectionAsync(entry.Owner, entry.Runner.WorkspaceId, "sheetderived", token);
        token.ThrowIfCancellationRequested();
        if (!IsCurrent()) return null;
        var after = await TryRefreshWorkspaceAuthorityAsync(
            entry.Runner.WorkspaceId, expectedPayloadSha256: null, token,
            allowReadOnlyProductCapture: true, expectedOwner: entry.Owner);
        token.ThrowIfCancellationRequested();
        return before == after && before.Matches(State) && IsCurrent() ? payload : null;
    }

    // Payment uses the dedicated CareerLifestylePayment partial and Core's typed
    // atomic command/receipt API. This list never grants generic XML edit authority.
}
