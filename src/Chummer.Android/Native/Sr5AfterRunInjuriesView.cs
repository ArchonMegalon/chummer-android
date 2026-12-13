using Chummer.Presentation.Overview;
using Chummer.Contracts.Presentation;
using System.Text.Json;
using static Chummer.Android.Native.Sr5CareerFlowStrings;

namespace Chummer.Android.Native;

/// <summary>
/// Saved injury review, independent of reward/settlement inputs. The existing
/// Playtime wizard owns any explicit correction, its confirmation and recovery.
/// This view never creates a quote, changes a journal or writes a condition track.
/// </summary>
internal sealed class Sr5AfterRunInjuriesView : VerticalStackLayout
{
    private readonly RunnerSessionCoordinator _coordinator;
    private readonly CareerSocialEntry? _admittedEntry;
    private CareerSocialEntry? _entry;
    private readonly Func<CancellationToken>? _pageLifetime;
    private CancellationToken _readLifetime;
    private readonly Func<bool> _canLeave;
    private readonly Func<Func<Task>, Task> _run;
    private readonly Func<Sr5PlaytimeDamageWizardPage, Task> _open;
    private readonly Sr5CareerMutationOwnerStore _mutations;
    private readonly bool _playtimeEntry;
    private long _render;
    private ConditionMonitorEditorState? _monitor;
    private bool _loading;
    private Task _readDrained = Task.CompletedTask;
    private bool _retry;
    private string? _notice;

    internal Sr5AfterRunInjuriesView(RunnerSessionCoordinator coordinator,
        Func<bool> canLeave, Func<Func<Task>, Task> run,
        Func<Sr5PlaytimeDamageWizardPage, Task> open,
        Sr5CareerMutationOwnerStore? mutations = null,
        Func<CancellationToken>? pageLifetime = null, bool playtimeEntry = false)
    {
        _coordinator = coordinator;
        _admittedEntry = coordinator.CaptureCareerSocialEntry();
        _pageLifetime = pageLifetime;
        _canLeave = canLeave;
        _run = run;
        _open = open;
        _mutations = mutations ?? Sr5CareerMutationOwnerStore.CreateDefault();
        _playtimeEntry = playtimeEntry;
        AutomationId = playtimeEntry ? "sr5-table-playtime-injuries" : "sr5-after-run-injuries";
        Spacing = 8;
    }

    // Canceling the page does not retire a synchronous Core observation or
    // release its credential lease. Play awaits this signal before admission;
    // canceling that wait must not release another reader's lease either.
    internal Task WaitForReadToDrainAsync(CancellationToken token)
        => _readDrained.WaitAsync(token);

    internal async Task LoadAsync(CancellationToken token)
    {
        // One observation at a time, including when a canceled appearance's
        // reader is still unwinding. Refresh starts the new window's read only
        // after that observation retires; it never replays a mutation.
        if (_loading || token.IsCancellationRequested) return;
        var entry = CaptureCurrentEntry();
        _entry = entry;
        _readLifetime = token;
        _monitor = null;
        _notice = null;
        _retry = false;
        var drained = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _readDrained = drained.Task;
        _loading = true;
        try
        {
            Refresh();
            // Read the saved Core section even when After Run was entered from
            // another tab. The existing helper checks required fields, live owner,
            // source authority and revision before and after the read.
            if (entry is null || !IsReadCurrent(entry, token)) return;
            var section = await _coordinator.LoadBeforeRunConditionMonitorAsync(entry,
                () => IsReadCurrent(entry, token), token);
            token.ThrowIfCancellationRequested();
            if (!IsReadCurrent(entry, token)) return;
            _monitor = section is null ? null : ConditionMonitorEditorProjector.TryProject(
                "conditionmonitor", JsonSerializer.SerializeToNode(section));
            _retry = _monitor is null;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            if (entry is not null && IsReadCurrent(entry, token)) _retry = true;
        }
        finally
        {
            _loading = false;
            drained.TrySetResult();
            if (_pageLifetime is not null ? !_pageLifetime().IsCancellationRequested
                : !token.IsCancellationRequested) Refresh();
        }
    }

    internal void Refresh()
    {
        // Only the read-only panel follows a legitimate saved revision. The
        // parent's reward model and any existing Playtime quote remain bound
        // to their original drafts/operations. Failed reads require a tap.
        if (_pageLifetime is not null && !_loading
            && _pageLifetime() is { IsCancellationRequested: false } lifetime
            && CaptureCurrentEntry() is { } current
            && (current != _entry || lifetime != _readLifetime))
        {
            _ = LoadAsync(lifetime);
            return;
        }
        long render = ++_render;
        Children.Clear();
        Add(NativeTheme.FieldLabel(Text("Current saved injuries")));
        Add(NativeTheme.Body(Text(_playtimeEntry
            ? "Review the runner's saved wounds. Changing damage requires a separate review and confirmation."
            : "Settlement does not apply damage again or heal wounds. Corrections use a separate Playtime review and confirmation."), NativeTheme.Muted));
        if (_loading)
        {
            Status("Loading current saved injuries…", "loading");
            return;
        }
        if (!IsCurrent())
        {
            Status(_playtimeEntry
                ? "The runner or account changed. Reopen Playtime to review current injuries. Saved wounds have not been changed."
                : "The runner or account changed. Reopen After Run to review current injuries. Your run entries have not been changed.", "stale");
            return;
        }

        AddTrack(WorkspaceConditionMonitorTrack.Physical, render);
        AddTrack(WorkspaceConditionMonitorTrack.Stun, render);
        if (_retry && _pageLifetime is not null)
        {
            Status("The saved injuries could not be read. Retry to check the saved tracks. Wounds and run entries have not been changed.", "read-failed");
            Button retry = NativeTheme.SecondaryButton(Text("Retry saved injury read"));
            retry.AutomationId = "sr5-after-run-injuries-retry";
            retry.Clicked += async (_, _) => await _run(async () =>
            {
                if (render != _render || _loading || !IsCurrent()) return;
                await LoadAsync(_pageLifetime());
            });
            Add(retry);
        }
        if (_notice is not null) Status(_notice, "notice");
        if (!CanCorrect())
            Status("Finish or resolve the pending action before correcting injuries. You can still review the saved wounds.", "blocked");
        Add(NativeTheme.Body(Text("After saving a correction, return here to review the updated saved injuries. Cancel or Back leaves wounds and run entries unchanged."), NativeTheme.Muted));
    }

    private CareerSocialEntry? CaptureCurrentEntry()
        => _admittedEntry is { } admitted
            && _coordinator.CaptureCareerSocialEntry() is { } current
            && current.Owner == admitted.Owner && current.Runner.SameSelection(admitted.Runner)
            ? current : null;

    private bool IsReadCurrent(CareerSocialEntry entry, CancellationToken token)
        => !token.IsCancellationRequested && ReferenceEquals(_entry, entry)
            && (_pageLifetime is null || _pageLifetime() == token)
            && _coordinator.IsCareerSocialEntryCurrent(entry);

    private bool IsCurrent() => _entry is { } entry && IsReadCurrent(entry, _readLifetime);

    private Sr5PlaytimeDamageSnapshot? Project(WorkspaceConditionMonitorTrack track)
        => IsCurrent() && _entry is { } entry
            && _monitor?.Tracks.Any(candidate =>
                candidate is not null && candidate.Track == track && candidate.TrackMaximum > 0) == true
            && Sr5PlaytimeDamageIntegrity.TryProject(entry.Owner.Owner, true, "SR5",
                entry.Runner.WorkspaceId, entry.Runner.ContentRevision, entry.Runner.SavedRevision,
                false, null, _monitor, track, out var snapshot) ? snapshot : null;

    private ConditionMonitorTrackState? SavedTrack(WorkspaceConditionMonitorTrack track)
    {
        if (!IsCurrent() || _monitor is not { CareerEditable: true } monitor) return null;
        var matches = monitor.Tracks.Where(candidate => candidate is not null && candidate.Track == track)
            .Take(2).ToArray();
        if (matches.Length != 1) return null;
        var saved = matches[0];
        // Core can supply authoritative display tracks while legacy editing is
        // disabled. Keep Project's separate correction admission unchanged.
        return !string.IsNullOrWhiteSpace(saved.Label) && !saved.ActsAsAlternateTrack
            && saved.TrackMaximum > 0 && saved.EditableMaximum > 0
            && saved.Filled >= 0 && saved.Filled <= saved.EditableMaximum ? saved : null;
    }

    private string? ConditionTab()
    {
        var tabs = _coordinator.State.NavigationTabs.Where(tab => tab.SectionId == "conditionmonitor"
            && string.Equals(tab.RulesetId, "sr5", StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
        if (tabs.Length == 1) return tabs[0].Id;
        // Stock SR5 exposes Condition Monitor as a Combat section action, not
        // a top-level tab. Resolve that existing action after selecting its tab.
        var combat = _coordinator.State.NavigationTabs.Where(tab => tab.Id == "tab-combat"
            && string.Equals(tab.RulesetId, "sr5", StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
        return tabs.Length == 0 && combat.Length == 1 ? combat[0].Id : null;
    }

    // Navigation admission only. The damage journal rechecks the shared owner
    // atomically when entering Applying; this read never reserves that owner.
    private bool CanCorrect() => !_loading && IsCurrent() && _canLeave()
        && _mutations.TryInspectCurrent(owner => (owner is null, string.Empty), out _);

    private void AddTrack(WorkspaceConditionMonitorTrack track, long render)
    {
        string token = Sr5PlaytimeDamageWizardPage.Token(track);
        string label = Sr5PlaytimeDamageWizardPage.TrackLabel(track);
        Sr5PlaytimeDamageSnapshot? snapshot = Project(track);
        CareerSocialEntry? entry = _entry;
        ConditionMonitorTrackState? saved = SavedTrack(track);
        Label value = NativeTheme.Body(saved is null
            ? Format("{0}: saved injury track unavailable. No healthy state is assumed.", label)
            : Format("{0}: {1} filled boxes / {2} maximum", label, saved.Filled, saved.EditableMaximum));
        value.AutomationId = "sr5-after-run-injuries-" + token;
        Add(value);
        Button correction = NativeTheme.SecondaryButton(Format(_playtimeEntry
            ? "Set {0} damage" : "Review {0} correction in Playtime", label));
        correction.AutomationId = _playtimeEntry ? "sr5-table-playtime-damage-" + token
            : "sr5-after-run-injuries-" + token + "-review";
        bool HasDestination() => snapshot is not null && entry is not null
            && (ConditionTab() is not null || Sr5PlaytimeDamageWizardPage.ProjectForOriginalOwner(
                _coordinator, entry.Owner, entry.Runner.WorkspaceId, track) == snapshot);
        correction.IsEnabled = HasDestination() && CanCorrect();
        correction.Clicked += async (_, _) => await _run(async () =>
        {
            if (render != _render || snapshot is null || !CanCorrect() || !HasDestination() || Project(track) != snapshot) return;
            if (Sr5PlaytimeDamageWizardPage.ProjectForOriginalOwner(_coordinator,
                entry!.Owner, snapshot.WorkspaceId, track) != snapshot && ConditionTab() is { } tab)
                await _coordinator.SelectTabAsync(tab);
            if (render != _render || !CanCorrect() || Project(track) != snapshot) return;
            if (Sr5PlaytimeDamageWizardPage.ProjectForOriginalOwner(_coordinator,
                    entry!.Owner, snapshot.WorkspaceId, track) != snapshot)
            {
                var actions = _coordinator.Surface.WorkspaceActions.Where(action =>
                    action.Kind == WorkspaceSurfaceActionKind.Section && action.TargetId == "conditionmonitor"
                    && string.Equals(action.RulesetId, "sr5", StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
                if (actions.Length == 1) await _coordinator.ExecuteWorkspaceActionAsync(actions[0]);
            }
            if (render != _render || !CanCorrect() || Project(track) != snapshot) return;
            if (Sr5PlaytimeDamageWizardPage.ProjectForOriginalOwner(_coordinator,
                entry!.Owner, snapshot.WorkspaceId, track) != snapshot)
            {
                _notice = _playtimeEntry
                    ? "The current injury correction could not be opened. Reopen Playtime to review the saved runner."
                    : "The current injury correction could not be opened. Reopen After Run to review the saved runner.";
                Refresh();
                return;
            }
            var destination = new Sr5PlaytimeDamageWizardPage(_coordinator, track, snapshot.WorkspaceId,
                preserveDraftOnContextChange: true);
            if (render != _render || !CanCorrect() || Project(track) != snapshot) return;
            await _open(destination);
        });
        Add(correction);
    }

    private void Status(string message, string token)
    {
        Label status = NativeTheme.Body(Text(message), NativeTheme.Muted);
        status.AutomationId = "sr5-after-run-injuries-" + token;
        Add(status);
    }
}
