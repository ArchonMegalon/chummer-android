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
    private readonly Func<long>? _playAdmission;
    private readonly Func<bool>? _canRefresh;
    private readonly Func<bool>? _openingObservation;
    private long? _readAdmission;
    private readonly Func<bool> _canLeave;
    private readonly Func<Func<Task>, Task> _run;
    private readonly Func<Sr5PlaytimeDamageWizardPage, Task> _open;
    private readonly Sr5CareerMutationOwnerStore _mutations;
    private readonly bool _playtimeEntry;
    private long _render;
    private ConditionMonitorEditorState? _monitor;
    private bool _loading;
    private bool _retry;
    private bool _openingRead;
    private DamageLookup? _openingRecovery;

    private sealed class DamageLookup(CareerSocialEntry entry,
        ConditionMonitorEditorState? monitor, CancellationToken lifetime, long render)
    {
        public CareerSocialEntry Entry { get; } = entry;
        public ConditionMonitorEditorState? Monitor { get; } = monitor;
        public CancellationToken Lifetime { get; } = lifetime;
        public long Render { get; set; } = render;
    }

    private string? _notice;

    internal Sr5AfterRunInjuriesView(RunnerSessionCoordinator coordinator,
        Func<bool> canLeave, Func<Func<Task>, Task> run,
        Func<Sr5PlaytimeDamageWizardPage, Task> open,
        Sr5CareerMutationOwnerStore? mutations = null,
        Func<CancellationToken>? pageLifetime = null, bool playtimeEntry = false,
        Func<long>? playAdmission = null, Func<bool>? canRefresh = null,
        Func<bool>? openingObservation = null)
    {
        _coordinator = coordinator;
        _admittedEntry = coordinator.CaptureCareerSocialEntry();
        _pageLifetime = pageLifetime;
        _playAdmission = playAdmission;
        _canRefresh = canRefresh;
        _openingObservation = openingObservation;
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
        => _coordinator.WaitForConditionMonitorReadsAsync(token);

    internal void Invalidate()
    {
        ++_render;
        _entry = null;
        _monitor = null;
        _openingRead = false;
        _readAdmission = null;
        Children.Clear();
    }

    internal async Task<bool> LoadOpeningAsync(CancellationToken token)
    {
        if (_openingObservation?.Invoke() != true || !OpeningMutationOwnerClear()) return false;
        if (_openingRead && !_loading && _readLifetime == token && IsCurrent()) return true;
        await LoadAsync(token, opening: true);
        // A current failed observation retains the ordinary explicit retry;
        // completing Play must not silently issue the same failed read again.
        return IsCurrent() && OpeningMutationOwnerClear();
    }

    private bool OpeningMutationOwnerClear()
        => _mutations.TryInspectCurrent(owner => (owner is null, string.Empty), out _);

    internal void ReconcileOpeningObservation()
    {
        // This is a non-waiting journal inspection, with no Core owner lease.
        // Uncertain custody also retires the read-only cached values.
        if (_openingRead && !OpeningMutationOwnerClear()) Invalidate();
    }

    internal async Task LoadAsync(CancellationToken token, bool opening = false)
    {
        // One observation at a time, including when a canceled appearance's
        // reader is still unwinding. Refresh starts the new window's read only
        // after that observation retires; it never replays a mutation.
        if (_loading || token.IsCancellationRequested) return;
        var entry = CaptureCurrentEntry();
        _entry = entry;
        _openingRead = opening;
        _readLifetime = token;
        _readAdmission = _playAdmission?.Invoke();
        _monitor = null;
        _notice = null;
        _retry = false;
        _loading = true;
        Refresh();
        try
        {
            // Read the saved Core section even when After Run was entered from
            // another tab. The existing helper checks required fields, live owner,
            // source authority and revision before and after the read.
            if (entry is null || !IsReadCurrent(entry, token)) return;
            var section = await _coordinator.LoadBeforeRunConditionMonitorAsync(entry,
                () => IsReadCurrent(entry, token), token);
            token.ThrowIfCancellationRequested();
            if (!IsReadCurrent(entry, token)) return;
            if (opening && (_openingObservation?.Invoke() != true || !OpeningMutationOwnerClear())) return;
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
            // A Play action can temporarily suspend the display while a read
            // drains. If it discarded the result, let the current view offer
            // the same explicit retry as a failed read. Never replay a write.
            if (_playtimeEntry && _monitor is null && !token.IsCancellationRequested)
                _retry = true;
            if (_pageLifetime is not null ? !_pageLifetime().IsCancellationRequested
                : !token.IsCancellationRequested) Refresh();
        }
    }

    internal void Refresh()
    {
        ReconcileOpeningObservation();
        // Only the explicit, awaited opening observation can populate this
        // view before full Play. Repaints use published view fences, never a
        // live owner capture or another Core read during projection.
        if (_openingObservation?.Invoke() == true)
        {
            ++_render;
            Children.Clear();
            Add(NativeTheme.FieldLabel(Text("Current saved injuries")));
            if (_loading) Status("Loading current saved injuries…", "loading");
            else if (!_readLifetime.IsCancellationRequested && _readAdmission == _playAdmission?.Invoke()
                && (_pageLifetime is null || _pageLifetime() == _readLifetime))
            {
                AddSavedTrackLabel(WorkspaceConditionMonitorTrack.Physical, ValidatedSavedTrack(WorkspaceConditionMonitorTrack.Physical));
                AddSavedTrackLabel(WorkspaceConditionMonitorTrack.Stun, ValidatedSavedTrack(WorkspaceConditionMonitorTrack.Stun));
            }
            return;
        }
        if (_canRefresh?.Invoke() == false)
        {
            Invalidate();
            return;
        }
        _openingRead = false;
        // Only the read-only panel follows a legitimate saved revision. The
        // parent's reward model and any existing Playtime quote remain bound
        // to their original drafts/operations. Failed reads require a tap.
        if (_pageLifetime is not null && !_loading
            && _pageLifetime() is { IsCancellationRequested: false } lifetime
            && CaptureCurrentEntry() is { } current
            && (current != _entry || lifetime != _readLifetime || _readAdmission != _playAdmission?.Invoke()))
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
        if (!CanCorrect()) AddPendingAction(render);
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
            && _readAdmission == _playAdmission?.Invoke()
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
        => IsCurrent() ? ValidatedSavedTrack(track) : null;

    private ConditionMonitorTrackState? ValidatedSavedTrack(WorkspaceConditionMonitorTrack track)
    {
        if (_monitor is not { CareerEditable: true } monitor) return null;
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

    private WorkspaceSurfaceActionDefinition? ConditionAction()
        => _coordinator.ResolveSr5ConditionMonitorAction();

    // Navigation admission only. The damage journal rechecks the shared owner
    // atomically when entering Applying; this read never reserves that owner.
    private bool CanCorrect() => _openingRecovery is null && !_loading && IsCurrent() && _canLeave()
        && _mutations.TryInspectCurrent(owner => (owner is null, string.Empty), out _);

    private bool CanRecover(Sr5CareerMutationOwner expected)
        => !_loading && IsCurrent() && _canLeave()
            && _entry?.Runner.WorkspaceId.Value == expected.WorkspaceId
            && expected.Domain == Sr5CareerMutationDomains.PlaytimeDamage
            && _mutations.TryInspectCurrent(owner => (owner == expected, string.Empty), out _);

    private void AddPendingAction(long render)
    {
        // The outstanding lookup can hold the mutation gate while reading the
        // journal. Project only disabled progress here. The result still needs
        // a fresh owner and journal check before opening the review.
        if (_notice is null && _openingRecovery is { } lookup && lookup.Render + 1 == render
            && ReferenceEquals(lookup.Entry, _entry) && ReferenceEquals(lookup.Monitor, _monitor)
            && lookup.Lifetime == _readLifetime && IsCurrent() && _canLeave())
        {
            var progress = NativeTheme.SecondaryButton(Text("Checking the saved result…"));
            progress.AutomationId = "sr5-after-run-injuries-recover-damage";
            progress.IsEnabled = false;
            lookup.Render = render;
            Add(progress);
            return;
        }

        Sr5CareerMutationOwner? pending = null;
        if (!_mutations.TryInspectCurrent(owner => { pending = owner; return (true, string.Empty); }, out _))
        {
            Status("Pending action ownership could not be read. Reopen this runner and check its pending action before correcting injuries.", "blocked");
            return;
        }
        if (pending is null)
        {
            Status("Finish or resolve the pending action before correcting injuries. Use After Run to review and save Play changes first.", "blocked");
            return;
        }
        if (pending.WorkspaceId != _entry?.Runner.WorkspaceId.Value)
        {
            Status("A pending action belongs to another runner. Open that runner and resolve its pending action before correcting injuries.", "blocked");
            return;
        }
        if (pending.Domain != Sr5CareerMutationDomains.PlaytimeDamage)
        {
            string destination = pending.Domain switch
            {
                Sr5CareerMutationDomains.AfterRunSettlement => "After Run",
                Sr5CareerMutationDomains.DowntimeCalendar => Text("Calendar"),
                Sr5CareerMutationDomains.AttributeAdvance => Advancement("Advance an attribute"),
                Sr5CareerMutationDomains.QualityChange => Advancement("Change quality"),
                Sr5CareerMutationDomains.ActiveSkillAdvance => Advancement("Advance an active skill"),
                Sr5CareerMutationDomains.SkillGroupAdvance => Advancement("Advance skill group"),
                Sr5CareerMutationDomains.KnowledgeSkillAdvance => Advancement("Advance Knowledge or Language"),
                Sr5CareerMutationDomains.SkillSpecializationAdd => Advancement("Add specialization"),
                _ => "Career"
            };
            Status(Format("Open {0} in Career to resolve the pending action before correcting injuries.", Text(destination)), "blocked");
            return;
        }
        Status("A saved damage confirmation is pending. Check its saved result before making another correction. This does not send damage again.", "blocked");
        Button recovery = NativeTheme.SecondaryButton(Text("Check whether the damage was saved"));
        recovery.AutomationId = "sr5-after-run-injuries-recover-damage";
        recovery.IsEnabled = CanRecover(pending);
        recovery.Clicked += async (_, _) => await _run(() => OpenRecoveryAsync(pending, render, recovery));
        Add(recovery);
    }

    private static string Advancement(string action) => Text("Advancement") + " → " + Text(action);

    private async Task OpenRecoveryAsync(Sr5CareerMutationOwner pending, long render, Button recovery)
    {
        if (_openingRecovery?.Render == render || render != _render || !CanRecover(pending) || _entry is not { } entry) return;
        var lifetime = _readLifetime;
        var lookup = new DamageLookup(entry, _monitor, lifetime, render);
        bool ViewCurrent() => ReferenceEquals(_openingRecovery, lookup) && lookup.Render == _render
            && ReferenceEquals(_entry, entry) && ReferenceEquals(_monitor, lookup.Monitor)
            && _readLifetime == lifetime && CanRecover(pending);
        void ShowUnavailableTrack()
        {
            _openingRecovery = null;
            _notice = "The saved damage track is unavailable. Reopen this runner in Playtime to check its pending result. No action was sent.";
            Refresh();
        }
        void ShowUnmatchedConfirmation()
        {
            _openingRecovery = null;
            _notice = "The pending damage confirmation could not be matched to one saved track. No action was sent. Keep the saved runner and resolve its pending result before trying another correction.";
            Refresh();
        }

        var idleText = recovery.Text;
        _notice = null;
        _openingRecovery = lookup;
        try
        {
            recovery.IsEnabled = false;
            recovery.Text = Text("Checking the saved result…");
            var matches = new List<(WorkspaceConditionMonitorTrack Track, Sr5PlaytimeDamageJournalStore Store, Sr5PlaytimeDamageJournal Journal)>();
            // Keep lease acquisition/disposal inside this synchronous worker.
            // UI checks and callbacks resume on the captured UI context.
            bool inspected = await Task.Run(() => Sr5PlaytimeDamageWizardPage.TryJournalOperation(_coordinator, entry.Owner,
                entry.Runner.WorkspaceId, _ =>
                {
                    foreach (var track in new[] { WorkspaceConditionMonitorTrack.Physical, WorkspaceConditionMonitorTrack.Stun })
                    {
                        var store = Sr5PlaytimeDamageJournalStore.CreateDefault(entry.Owner.Owner, track, entry.Runner.WorkspaceId);
                        if (store.TryInspectRecovery(pending, out var journal) && journal is not null)
                            matches.Add((track, store, journal));
                    }
                    return true;
                }), lifetime);
            if (!ViewCurrent()) return;
            if (!inspected || matches.Count != 1)
            {
                ShowUnmatchedConfirmation();
                return;
            }
            var match = matches[0];
            var snapshot = Project(match.Track);
            if (snapshot is null)
            {
                ShowUnavailableTrack();
                return;
            }

            bool Current() => ViewCurrent() && Project(match.Track) == snapshot;
            async Task<bool> CurrentAsync()
            {
                if (!Current()) return false;
                bool exact = await Task.Run(() => Sr5PlaytimeDamageWizardPage.TryJournalOperation(_coordinator, entry.Owner,
                    entry.Runner.WorkspaceId, _ => match.Store.TryInspectRecovery(pending, out var journal)
                        && journal == match.Journal), lifetime);
                if (!Current()) return false;
                if (!exact) ShowUnmatchedConfirmation();
                return exact;
            }
            if (!await CurrentAsync()) return;
            if (Sr5PlaytimeDamageWizardPage.ProjectForOriginalOwner(_coordinator, entry.Owner,
                    snapshot.WorkspaceId, match.Track) != snapshot && ConditionAction() is { } action)
                await _coordinator.ExecuteWorkspaceActionAsync(action);
            if (!await CurrentAsync()) return;
            if (Sr5PlaytimeDamageWizardPage.ProjectForOriginalOwner(_coordinator, entry.Owner, snapshot.WorkspaceId, match.Track) != snapshot)
            {
                ShowUnavailableTrack();
                return;
            }
            await _open(new Sr5PlaytimeDamageWizardPage(_coordinator, match.Track, snapshot.WorkspaceId,
                match.Store, preserveDraftOnContextChange: true, recoveryOwner: pending, recoveryJournal: match.Journal));
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        finally
        {
            if (ReferenceEquals(_openingRecovery, lookup))
            {
                _openingRecovery = null;
                if (lookup.Render == _render && render != _render)
                {
                    // A progress-only repaint has no handler. Rebuild the live
                    // controls from the current owner after the read finishes.
                    if (IsReadCurrent(entry, lifetime)) Refresh();
                }
                else if (render == _render)
                {
                    recovery.Text = idleText;
                    recovery.IsEnabled = IsReadCurrent(entry, lifetime) && CanRecover(pending);
                }
            }
        }
    }

    private void AddTrack(WorkspaceConditionMonitorTrack track, long render)
    {
        string token = Sr5PlaytimeDamageWizardPage.Token(track);
        string label = Sr5PlaytimeDamageWizardPage.TrackLabel(track);
        Sr5PlaytimeDamageSnapshot? snapshot = Project(track);
        CareerSocialEntry? entry = _entry;
        AddSavedTrackLabel(track, SavedTrack(track));
        Button correction = NativeTheme.SecondaryButton(Format(_playtimeEntry
            ? "Set {0} damage" : "Review {0} correction in Playtime", label));
        correction.AutomationId = _playtimeEntry ? "sr5-table-playtime-damage-" + token
            : "sr5-after-run-injuries-" + token + "-review";
        bool HasDestination() => snapshot is not null && entry is not null
            && (ConditionAction() is not null || Sr5PlaytimeDamageWizardPage.ProjectForOriginalOwner(
                _coordinator, entry.Owner, entry.Runner.WorkspaceId, track) == snapshot);
        correction.IsEnabled = HasDestination() && CanCorrect();
        correction.Clicked += async (_, _) => await _run(async () =>
        {
            if (render != _render || snapshot is null || !CanCorrect() || !HasDestination() || Project(track) != snapshot) return;
            if (Sr5PlaytimeDamageWizardPage.ProjectForOriginalOwner(_coordinator,
                entry!.Owner, snapshot.WorkspaceId, track) != snapshot && ConditionAction() is { } action)
                await _coordinator.ExecuteWorkspaceActionAsync(action);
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

    private void AddSavedTrackLabel(WorkspaceConditionMonitorTrack track, ConditionMonitorTrackState? saved)
    {
        string label = Sr5PlaytimeDamageWizardPage.TrackLabel(track);
        Label value = NativeTheme.Body(saved is null
            ? Format("{0}: saved injury track unavailable. No healthy state is assumed.", label)
            : Sr5PlaytimeDamageWizardPage.PhysicalOverflowSummary(saved)
                ?? Format("{0}: {1} filled boxes / {2} maximum", label, saved.Filled, saved.EditableMaximum));
        value.AutomationId = "sr5-after-run-injuries-" + Sr5PlaytimeDamageWizardPage.Token(track);
        Add(value);
    }

    private void Status(string message, string token)
    {
        Label status = NativeTheme.Body(Text(message), NativeTheme.Muted);
        status.AutomationId = "sr5-after-run-injuries-" + token;
        Add(status);
    }
}
