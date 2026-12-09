using System.Security.Cryptography;
using System.Text.Json;
using Chummer.Application.Owners;
using Chummer.Application.Workspaces;
using Chummer.Presentation.Overview;

namespace Chummer.Android.Native;

internal sealed record Sr5CareerWizardPhoneLoadResult(
    Sr5CareerWizardSnapshot? Snapshot,
    string? Blocker)
{
    public bool IsReady => Snapshot is not null && Blocker is null;
}

/// <summary>
/// Collects read-only typed Career presenter projections under a double-read workspace proof.
/// It never quotes, reviews, confirms, applies, or repairs an action.
/// </summary>
internal sealed class RunnerSessionSr5CareerWizardPhoneAuthority
{
    private const int MaximumProjectionBytes = 8 * 1024 * 1024;
    private readonly RunnerSessionCoordinator _coordinator;

    public RunnerSessionSr5CareerWizardPhoneAuthority(RunnerSessionCoordinator coordinator)
    {
        _coordinator = coordinator ?? throw new ArgumentNullException(nameof(coordinator));
    }

    // The menu carries navigation admission only. Prepare exactly the selected
    // editor inside a fresh observation, and publish it only after the final
    // document/source proof. No editor or observation survives this invocation.
    internal async Task<T?> PrepareSelectedAsync<T>(
        string actionId, CareerSocialEntry entry, Func<CancellationToken, Task<T?>> prepare,
        Func<bool> isPageCurrent, CancellationToken cancellationToken) where T : class
    {
        _ = Sr5CareerWizardPhoneCatalog.RequireAction(actionId);
        bool Current() => !cancellationToken.IsCancellationRequested && isPageCurrent()
            && _coordinator.IsSr5CareerWizardNavigationCurrent(entry);
        cancellationToken.ThrowIfCancellationRequested();
        if (!Current()) return null;
        try
        {
            return await _coordinator.ObserveSr5CareerWizardDisplayAsync(async token =>
            {
                if (!Current()) return null;
                using var firstTiming = RecoveryPhaseMeasurement.Begin(RecoveryPhase.CareerFirstProof);
                var first = await _coordinator.CaptureSr5CareerWizardWorkspaceAuthorityAsync(token, entry.Owner);
                firstTiming?.Returned();
                token.ThrowIfCancellationRequested();
                if (first is null || !first.Matches(_coordinator.State) || !Current()) return null;

                using var actionTiming = RecoveryPhaseMeasurement.Begin(ProbePhase(actionId));
                T? prepared = await prepare(token);
                actionTiming?.Returned();
                token.ThrowIfCancellationRequested();
                if (prepared is null || !Current()) return null;

                using var finalTiming = RecoveryPhaseMeasurement.Begin(RecoveryPhase.CareerFinalProof);
                var final = await _coordinator.CaptureSr5CareerWizardWorkspaceAuthorityAsync(token, entry.Owner);
                finalTiming?.Returned();
                token.ThrowIfCancellationRequested();
                return final == first && first.Matches(_coordinator.State) && Current() ? prepared : null;
            }, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return null;
        }
    }

    public async Task<Sr5CareerWizardPhoneLoadResult> LoadAsync(
        CancellationToken cancellationToken = default)
    {
        try
        {
            return await _coordinator.ObserveSr5CareerWizardDisplayAsync(LoadObservedAsync, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return new(null, Sr5CareerWizardPhoneBlockers.WorkspaceChangedDuringProjection);
        }
    }

    private async Task<Sr5CareerWizardPhoneLoadResult> LoadObservedAsync(CancellationToken cancellationToken)
    {
        if (!IsCreatedSr5(_coordinator.State))
        {
            return new(null, Sr5CareerWizardPhoneBlockers.WorkspaceAuthorityUnavailable);
        }

        // Capture before the first await; quality admission must not substitute
        // a later owner (including an A -> B -> A transition) during probing.
        OwnerContextStamp? qualityOwner = _coordinator.State.DisplayOwnerContext;
        CareerSocialEntry? beforeRunEntry = _coordinator.CaptureBeforeRunEntry();
        using var firstProofTiming = RecoveryPhaseMeasurement.Begin(RecoveryPhase.CareerFirstProof);
        NativeWorkspaceAuthoritySnapshot? first =
            await _coordinator.CaptureSr5CareerWizardWorkspaceAuthorityAsync(cancellationToken)
                .ConfigureAwait(false);
        firstProofTiming?.Returned();
        if (first is null || !first.Matches(_coordinator.State))
        {
            return new(null, Sr5CareerWizardPhoneBlockers.WorkspaceAuthorityUnavailable);
        }

        try
        {
            List<Sr5CareerWizardPhoneAuthorityProbe> probes = [];
            // Quality requires a clean owner/session admission. Read it before
            // legacy presenter probes, which publish per-action errors (for
            // example, no expense to edit) into the shared overview state.
            // An unavailable unrelated action must not hide a valid quality route.
            foreach (Sr5CareerWizardPhoneActionDefinition action in Sr5CareerWizardPhoneCatalog.Actions
                .OrderBy(static action => action.ActionId == Sr5CareerWizardActionIds.ChangeQuality ? 0 : 1))
            {
                cancellationToken.ThrowIfCancellationRequested();
                RequireCurrent(first);
                using var probeTiming = RecoveryPhaseMeasurement.Begin(ProbePhase(action.ActionId));
                Sr5CareerWizardPhoneAuthorityProbe? probe =
                    await LoadProbeAsync(action.ActionId, first, qualityOwner, beforeRunEntry, cancellationToken)
                        .ConfigureAwait(false);
                probeTiming?.Returned(); // Null/unavailable is also a returned probe.
                if (probe is not null)
                    probes.Add(probe);
            }

            using var finalProofTiming = RecoveryPhaseMeasurement.Begin(RecoveryPhase.CareerFinalProof);
            NativeWorkspaceAuthoritySnapshot? verified =
                await _coordinator.CaptureSr5CareerWizardWorkspaceAuthorityAsync(cancellationToken)
                    .ConfigureAwait(false);
            finalProofTiming?.Returned();
            if (verified is null || verified != first || !verified.Matches(_coordinator.State)
                || (beforeRunEntry is not null && !_coordinator.IsBeforeRunEntryCurrent(beforeRunEntry)))
            {
                return new(null, Sr5CareerWizardPhoneBlockers.WorkspaceChangedDuringProjection);
            }

            var workspace = new Sr5CareerWizardPhoneWorkspaceAuthority(
                first.WorkspaceId,
                first.ContentRevision,
                first.SavedRevision,
                "sr5",
                first.PayloadSha256,
                first.DocumentSha256);
            using var projectionTiming = RecoveryPhaseMeasurement.Begin(RecoveryPhase.CareerProjection);
            var result = new Sr5CareerWizardPhoneLoadResult(Sr5CareerWizardPhoneProjection.Project(workspace, probes), null);
            projectionTiming?.Returned();
            return result;
        }
        catch (Sr5CareerWizardPhoneStaleProjectionException)
        {
            return new(null, Sr5CareerWizardPhoneBlockers.WorkspaceChangedDuringProjection);
        }
    }

    // Only the fixed catalog selects a numeric phase; the action string is never recorded.
    private static RecoveryPhase ProbePhase(string actionId) => actionId switch
    {
        Sr5CareerWizardActionIds.AdjustKarma => RecoveryPhase.CareerKarma,
        Sr5CareerWizardActionIds.AdjustNuyen => RecoveryPhase.CareerNuyen,
        Sr5CareerWizardActionIds.EditKarmaExpense => RecoveryPhase.CareerKarmaExpense,
        Sr5CareerWizardActionIds.EditNuyenExpense => RecoveryPhase.CareerNuyenExpense,
        Sr5CareerWizardActionIds.AdvanceAttribute => RecoveryPhase.CareerAttribute,
        Sr5CareerWizardActionIds.AdvanceActiveSkill => RecoveryPhase.CareerActiveSkill,
        Sr5CareerWizardActionIds.AdvanceKnowledgeSkill => RecoveryPhase.CareerKnowledgeSkill,
        Sr5CareerWizardActionIds.AdvanceSkillGroup => RecoveryPhase.CareerSkillGroup,
        Sr5CareerWizardActionIds.LearnSpecialization => RecoveryPhase.CareerSpecialization,
        Sr5CareerWizardActionIds.ChangeQuality => RecoveryPhase.CareerQuality,
        Sr5CareerWizardActionIds.BeforeRun => RecoveryPhase.CareerBeforeRun,
        Sr5CareerWizardActionIds.Playtime => RecoveryPhase.CareerPlaytime,
        Sr5CareerWizardActionIds.ManageCalendarEntry => RecoveryPhase.CareerCalendar,
        _ => (RecoveryPhase)0 // Existing LoadProbeAsync remains the authority for unknown actions.
    };

    private Task<Sr5CareerWizardPhoneAuthorityProbe?> LoadProbeAsync(
        string actionId,
        NativeWorkspaceAuthoritySnapshot expected,
        OwnerContextStamp? qualityOwner,
        CareerSocialEntry? beforeRunEntry,
        CancellationToken cancellationToken)
        => actionId switch
        {
            Sr5CareerWizardActionIds.AdjustKarma => LoadTypedAsync(
                actionId,
                _coordinator.PrepareCareerManualKarmaEditAsync,
                static state => state.WorkspaceId.Value,
                static state => state.ContentRevision,
                static _ => true,
                expected,
                cancellationToken),
            Sr5CareerWizardActionIds.AdjustNuyen => LoadTypedAsync(
                actionId,
                _coordinator.PrepareCareerManualNuyenEditAsync,
                static state => state.WorkspaceId.Value,
                static state => state.ContentRevision,
                static _ => true,
                expected,
                cancellationToken),
            Sr5CareerWizardActionIds.EditKarmaExpense => LoadTypedAsync(
                actionId,
                _coordinator.PrepareCareerKarmaExpenseEditAsync,
                static state => state.WorkspaceId.Value,
                static state => state.ContentRevision,
                static state => state.Expenses.Count > 0,
                expected,
                cancellationToken),
            Sr5CareerWizardActionIds.EditNuyenExpense => LoadTypedAsync(
                actionId,
                _coordinator.PrepareCareerNuyenExpenseEditAsync,
                static state => state.WorkspaceId.Value,
                static state => state.ContentRevision,
                static state => state.Expenses.Count > 0,
                expected,
                cancellationToken),
            Sr5CareerWizardActionIds.AdvanceAttribute => LoadTypedAsync(
                actionId,
                _coordinator.PrepareCareerAttributeAdvanceAsync,
                static state => state.WorkspaceId.Value,
                static state => state.ContentRevision,
                static state => state.Attributes.Count > 0,
                expected,
                cancellationToken),
            Sr5CareerWizardActionIds.AdvanceActiveSkill => LoadTypedAsync(
                actionId,
                _coordinator.PrepareCareerActiveSkillAdvanceAsync,
                static state => state.WorkspaceId.Value,
                static state => state.ContentRevision,
                static state => state.Skills.Count > 0,
                expected,
                cancellationToken),
            Sr5CareerWizardActionIds.AdvanceKnowledgeSkill => LoadTypedAsync(
                actionId,
                _coordinator.PrepareCareerKnowledgeSkillAdvanceAsync,
                static state => state.WorkspaceId.Value,
                static state => state.ContentRevision,
                static state => state.Skills.Count > 0 || state.LearningSkills.Count > 0,
                expected,
                cancellationToken),
            Sr5CareerWizardActionIds.AdvanceSkillGroup => LoadTypedAsync(
                actionId,
                _coordinator.PrepareCareerSkillGroupAdvanceAsync,
                static state => state.WorkspaceId.Value,
                static state => state.ContentRevision,
                static state => state.SkillGroups.Count > 0,
                expected,
                cancellationToken),
            Sr5CareerWizardActionIds.LearnSpecialization => LoadTypedAsync(
                actionId,
                _coordinator.PrepareCareerSkillSpecializationAsync,
                static state => state.WorkspaceId.Value,
                static state => state.ContentRevision,
                static state => state.Skills.Count > 0,
                expected,
                cancellationToken),
            Sr5CareerWizardActionIds.ChangeQuality => LoadQualityAsync(
                actionId,
                expected,
                qualityOwner,
                cancellationToken),
            Sr5CareerWizardActionIds.BeforeRun => Task.FromResult(
                LoadBeforeRunNavigation(actionId, expected, beforeRunEntry)),
            Sr5CareerWizardActionIds.Playtime => LoadTypedAsync(
                actionId,
                token => new RunnerSessionSr5TableWizardPhoneAuthority(_coordinator)
                    .LoadAsync(Sr5TableWizardLane.Playtime, token),
                static state => state.WorkspaceId.Value,
                static state => state.WorkspaceRevision,
                static state => state.Actions.Count > 0,
                expected,
                cancellationToken),
            Sr5CareerWizardActionIds.ManageCalendarEntry => LoadTypedAsync(
                actionId,
                _coordinator.PrepareCareerCalendarEditAsync,
                static state => state.WorkspaceId.Value,
                static state => state.ContentRevision,
                static _ => true,
                expected,
                cancellationToken),
            _ => throw new InvalidOperationException("Unknown SR5 Career action probe.")
        };

    private Sr5CareerWizardPhoneAuthorityProbe? LoadBeforeRunNavigation(
        string actionId, NativeWorkspaceAuthoritySnapshot expected, CareerSocialEntry? entry)
    {
        // Opening preparation is read-only. Wounds and owned gear do not depend on
        // an available Edge editor; each destination still obtains its own authority.
        RequireCurrent(expected);
        if (entry is null) return null;
        if (!_coordinator.IsBeforeRunEntryCurrent(entry))
            throw new Sr5CareerWizardPhoneStaleProjectionException();
        return CreateProbe(actionId, entry.Runner, entry.Runner.WorkspaceId.Value,
            entry.Runner.ContentRevision, available: true, expected);
    }

    private async Task<Sr5CareerWizardPhoneAuthorityProbe?> LoadQualityAsync(
        string actionId,
        NativeWorkspaceAuthoritySnapshot expected,
        OwnerContextStamp? expectedOwner,
        CancellationToken cancellationToken)
    {
        CareerQualityEditorState? state;
        try
        {
            state = await _coordinator.PrepareCareerQualityAsync(cancellationToken, expectedOwner)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return null;
        }
        if (state is null)
            return null;
        if (!string.Equals(state.RulesetId, "sr5", StringComparison.Ordinal)
            || state.SavedRevision != expected.SavedRevision)
        {
            throw new Sr5CareerWizardPhoneStaleProjectionException();
        }
        return CreateProbe(
            actionId,
            state,
            state.WorkspaceId.Value,
            state.WorkspaceRevision,
            state.Quotes.Count > 0,
            expected);
    }

    private async Task<Sr5CareerWizardPhoneAuthorityProbe?> LoadTypedAsync<T>(
        string actionId,
        Func<CancellationToken, Task<T?>> loader,
        Func<T, string> workspaceId,
        Func<T, long> workspaceRevision,
        Func<T, bool> hasEligibleTarget,
        NativeWorkspaceAuthoritySnapshot expected,
        CancellationToken cancellationToken)
        where T : class
    {
        T? state;
        try
        {
            state = await loader(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return null;
        }
        if (state is null)
            return null;
        return CreateProbe(
            actionId,
            state,
            workspaceId(state),
            workspaceRevision(state),
            hasEligibleTarget(state),
            expected);
    }

    private static Sr5CareerWizardPhoneAuthorityProbe CreateProbe<T>(
        string actionId,
        T state,
        string workspaceId,
        long workspaceRevision,
        bool available,
        NativeWorkspaceAuthoritySnapshot expected)
    {
        if (!string.Equals(workspaceId, expected.WorkspaceId, StringComparison.Ordinal)
            || workspaceRevision != expected.ContentRevision)
        {
            throw new Sr5CareerWizardPhoneStaleProjectionException();
        }

        byte[] payload = JsonSerializer.SerializeToUtf8Bytes(state);
        try
        {
            if (payload.Length is 0 or > MaximumProjectionBytes)
                throw new InvalidOperationException("A typed Career projection exceeded its bounded digest input.");
            return new Sr5CareerWizardPhoneAuthorityProbe(
                actionId,
                available,
                available ? [] : [Sr5CareerWizardPhoneBlockers.NoEligibleTarget],
                SourceAnchorIds: [],
                Sr5CareerWizardPhoneProjection.DigestProjection(payload));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(payload);
        }
    }

    private void RequireCurrent(NativeWorkspaceAuthoritySnapshot expected)
    {
        if (!expected.Matches(_coordinator.State) || !IsCreatedSr5(_coordinator.State))
            throw new Sr5CareerWizardPhoneStaleProjectionException();
    }

    private static bool IsCreatedSr5(CharacterOverviewState state)
        => state.Profile?.Created == true
           && Sr5CareerWizardCatalog.IsSr5CareerRunner(
               characterCreated: true,
               state.Rules?.GameEdition);

    private sealed class Sr5CareerWizardPhoneStaleProjectionException : Exception
    {
    }
}

internal sealed class PreferencesSr5CareerWizardPhoneCheckpointBackend :
    ISr5CareerWizardPhoneCheckpointBackend
{
    internal const string StorageKey = "chummer.android.sr5-career-wizard.navigation.v1";

    public string Read() => Preferences.Default.Get(StorageKey, string.Empty);
    public void Write(string payload) => Preferences.Default.Set(StorageKey, payload);
    public void Remove() => Preferences.Default.Remove(StorageKey);
}

public sealed partial class RunnerSessionCoordinator
{
    // Navigation does not assert source freshness, eligible targets or a clean
    // saved revision. Each typed destination retains those action-specific gates.
    internal CareerSocialEntry? CaptureSr5CareerWizardNavigation()
    {
        if (State.DisplayOwnerContext is not { IsValid: true } owner) return null;
        var runner = CaptureAfterRunRewardBinding(
            new PreferencesSr5CareerCheckpointOwnerAuthority().CurrentOwnerId);
        var entry = new CareerSocialEntry(owner, runner);
        return IsSr5CareerWizardNavigationCurrent(entry) ? entry : null;
    }

    internal bool IsSr5CareerWizardNavigationCurrent(CareerSocialEntry entry)
    {
        var current = CaptureAfterRunRewardBinding(
            new PreferencesSr5CareerCheckpointOwnerAuthority().CurrentOwnerId);
        return !_disposed && entry.Owner.IsValid && current.OwnerId != Guid.Empty
            && State.WorkspaceId is { } workspace && workspace == current.WorkspaceId
            && current.ActivationGeneration > 0 && current.Created && !current.IsBusy
            && Sr5CareerWizardCatalog.IsSr5CareerRunner(true, current.GameEdition)
            && current.ContentRevision > 0 && current.SavedRevision >= 0
            && current.SameSelection(entry.Runner)
            && current.ContentRevision == entry.Runner.ContentRevision
            && current.SavedRevision == entry.Runner.SavedRevision
            && State.ConflictState is null && IsCareerNavigationOwnerCurrent(entry.Owner)
            && _shellPresenter.State.OwnerContext == entry.Owner;
    }

    internal Task<T> ObserveSr5CareerWizardDisplayAsync<T>(
        Func<CancellationToken, Task<T>> project, CancellationToken cancellationToken)
    {
        // Capture the original stamp before the callback's first authority read.
        // Alternate clients keep the existing fresh-read contract.
        var state = State;
        return state.DisplayOwnerContext is { IsValid: true } owner && state.WorkspaceId is { } workspaceId
            && _client is Chummer.Presentation.IOwnerBoundWorkspaceDisplayObservationClient observations
                ? observations.ObserveWorkspaceDisplayAsync(owner, workspaceId, project, cancellationToken)
                : project(cancellationToken);
    }
}
