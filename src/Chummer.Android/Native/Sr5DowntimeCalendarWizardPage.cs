using Chummer.Contracts.Workspaces;
using System.Globalization;
using Chummer.Contracts.Characters;
using Chummer.Presentation.Overview;
using static Chummer.Android.Native.Sr5CareerFlowStrings;

namespace Chummer.Android.Native;

/// <summary>Governed native renderer for one exact SR5 Downtime Calendar mutation.</summary>
public partial class Sr5DowntimeCalendarWizardPage : NativePageBase
{
    // Match the shared native controls; allow text scaling to grow the fields.
    private const double InputMinimumHeight = 52;
    private readonly RunnerSessionSr5DowntimeCalendarAuthority _authority;
    private readonly Sr5DowntimeCalendarJournalStore _journalStore;
    private readonly Func<bool>? _entryStillCurrent;
    private readonly string? _checkJournalDigest;
    private readonly CharacterOverviewState? _checkEntryContext;
    private readonly long _checkEntryActivation;
    private Sr5DowntimeCalendarJournal? _checkOriginal;
    private readonly Guid _ownerId = Guid.NewGuid();
    private readonly Chummer.Application.Owners.OwnerContextStamp? _entryOwner;
    private readonly string? _entryWorkspaceId;
    private readonly CareerSocialEntry? _lifestyleEntry;
    private readonly SemaphoreSlim _loadGate = new(1, 1);
    private readonly SemaphoreSlim _calendarOperationGate = new(1, 1);
    private readonly Button _retryLoad;
    private readonly Button _leave;
    private readonly Button _lifestyles;
    private readonly ActivityIndicator _loadProgress;
    private readonly Label _binding;
    private readonly Label _status;
    private readonly Label _outcomeUnknownStatus;
    private readonly Label _receiptStatus;
    private readonly Label _receiptWeek;
    private readonly VerticalStackLayout _form = new() { Spacing = 12 };
    private readonly View _weekField;
    private readonly View _firstWeekFields;
    private readonly View _notesFields;
    private readonly Label _emptyWeeks;
    private readonly View _bindingCard;
    private readonly View _previewCard;
    private readonly View _statusCard;
    private readonly View _outcomeUnknownCard;
    private readonly View _receiptCard;
    private readonly Picker _operation;
    private readonly Picker _weekPicker;
    private readonly Entry _year;
    private readonly Entry _week;
    private readonly Editor _notes;
    private readonly Entry _notesColor;
    private readonly Label _preview;
    private readonly Button _review;
    private readonly Button _editReview;
    private readonly Button _apply;
    private readonly Button _clear;
    private readonly Button _discardReview;
    private Sr5DowntimeCalendarPhoneLoadResult? _load;
    private Chummer.Application.Owners.OwnerContextStamp? _loadOwner;
    private Sr5DowntimeCalendarDesktopSession? _session;
    private Sr5DowntimeCalendarJournal? _journal;
    private WorkspaceWizardResult? _recordedResult;
    private long _recordedAppearance;
    private bool _recordedRefreshFailed;
    private bool _loaded;
    private bool _loading;
    private bool _loadFailed;
    private bool _initializationFailed;
    private bool _canRetryRead;
    private bool _retainedReadBlocked;
    private bool _entryExpired;
    private bool _outcomeUnknown;
    private bool _staleReview;
    private bool _reviewCheckpointing;
    private bool _calendarOperationPending;
    private bool _returningFromDowntimeAction;
    private sealed record EditDraft(Sr5DowntimeCalendarPreview Preview,
        CharacterOverviewState Origin, long Activation, Sr5DowntimeCalendarPhoneLoadResult Load);
    private EditDraft? _editDraft;
    private sealed record ReceiptScope(Sr5DowntimeCalendarJournal Applying,
        CharacterOverviewState Origin, long Activation, long Appearance);
    private ReceiptScope? _receiptScope;
    private CharacterOverviewState? _receiptContext;

    public Sr5DowntimeCalendarWizardPage(RunnerSessionCoordinator coordinator)
        : this(coordinator, new RunnerSessionSr5DowntimeCalendarAuthority(coordinator),
            Sr5DowntimeCalendarJournalStore.CreateDefault()) { }

    internal Sr5DowntimeCalendarWizardPage(RunnerSessionCoordinator coordinator, Func<bool> entryStillCurrent)
        : this(coordinator, new RunnerSessionSr5DowntimeCalendarAuthority(coordinator),
            Sr5DowntimeCalendarJournalStore.CreateDefault(), entryStillCurrent, calendarWeekFirst: true) { }

    internal Sr5DowntimeCalendarWizardPage(
        RunnerSessionCoordinator coordinator,
        RunnerSessionSr5DowntimeCalendarAuthority authority,
        Sr5DowntimeCalendarJournalStore journalStore,
        Func<bool>? entryStillCurrent = null, bool calendarWeekFirst = false,
        string? checkJournalDigest = null) : base(coordinator)
    {
        _authority = authority ?? throw new ArgumentNullException(nameof(authority));
        _journalStore = journalStore ?? throw new ArgumentNullException(nameof(journalStore));
        _entryStillCurrent = entryStillCurrent;
        _checkJournalDigest = checkJournalDigest;
        _entryOwner = coordinator.State.DisplayOwnerContext;
        _entryWorkspaceId = coordinator.State.WorkspaceId?.Value;
        if (checkJournalDigest is not null)
        {
            _checkEntryContext = coordinator.State;
            _checkEntryActivation = coordinator.CaptureAfterRunRewardBinding(_ownerId).ActivationGeneration;
        }
        _lifestyleEntry = coordinator.CaptureCareerSocialEntry();
        Title = Text("Downtime calendar");
        AutomationId = "sr5-downtime-calendar-page";
        VerticalStackLayout body = new() { Padding = new Thickness(20, 18, 20, 40), Spacing = 14 };
        body.Add(NativeTheme.Title(Text(_checkJournalDigest is null ? "Downtime calendar and training" : "Check the original calendar save")));
        _loadProgress = new ActivityIndicator { AutomationId = "sr5-downtime-calendar-loading" };
        SemanticProperties.SetDescription(_loadProgress, Text("Loading calendar…"));
        body.Add(_loadProgress);
        _binding = NativeTheme.Body(string.Empty, NativeTheme.Muted);
        _binding.AutomationId = "sr5-downtime-calendar-binding";
        _bindingCard = NativeTheme.Card(_binding);
        body.Add(_bindingCard);
        _status = NativeTheme.Body(Text("Loading calendar…"), NativeTheme.Muted);
        _status.AutomationId = "sr5-downtime-calendar-status";
        _statusCard = NativeTheme.Card(_status);
        body.Add(_statusCard);
        _retryLoad = NativeTheme.SecondaryButton(Text("Try loading calendar again"));
        _retryLoad.AutomationId = "sr5-downtime-calendar-retry-load";
        SemanticProperties.SetDescription(_retryLoad, Text("Try loading calendar again"));
        // The read has its own gate and failure display. Keep ordinary exit
        // navigation available while a slow read is in flight.
        _retryLoad.Clicked += async (_, _) => await RetryLoadAsync();
        body.Add(_retryLoad);
        _leave = NativeTheme.SecondaryButton(Text("Leave calendar"));
        _leave.AutomationId = "sr5-downtime-calendar-leave";
        _leave.Clicked += async (_, _) => await RunAsync(async () =>
        {
            if (ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this))
                await Navigation.PopAsync();
        });
        body.Add(_leave);
        _discardReview = NativeTheme.PrimaryButton(Text("Discard preview and continue"));
        _discardReview.AutomationId = "sr5-downtime-calendar-discard-review";
        SemanticProperties.SetDescription(_discardReview, Text("Discard preview and continue"));
        _discardReview.Clicked += async (_, _) => await RunAsync(DiscardStaleReviewAsync);
        body.Add(_discardReview);
        _lifestyles = NativeTheme.SecondaryButton(Text("Review lifestyle payments"));
        _lifestyles.AutomationId = "sr5-downtime-lifestyles";
        _lifestyles.Clicked += async (_, _) => await RunAsync(OpenLifestylesAsync);
        body.Add(_lifestyles);
        if (!calendarWeekFirst && _checkJournalDigest is null) body.Add(CreateTrainingSection());
        _operation = NativeTheme.WithColors(new Picker
        {
            AutomationId = "sr5-downtime-calendar-operation", Title = Text("Calendar action"),
            ItemsSource = new[] { Text("Add next week"), Text("Edit week"), Text("Delete week") }, SelectedIndex = 0,
            MinimumHeightRequest = InputMinimumHeight,
            BackgroundColor = NativeTheme.Surface, TextColor = NativeTheme.Text
        }, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty, global::Microsoft.Maui.Controls.Picker.TextColorProperty);
        SemanticProperties.SetDescription(_operation, Text("Calendar action"));
        _operation.SelectedIndexChanged += (_, _) => RefreshEnabledState();
        _form.Add(Field("Action", _operation));
        _weekPicker = NativeTheme.WithColors(new Picker
        {
            AutomationId = "sr5-downtime-calendar-week", Title = Text("Saved week"),
            MinimumHeightRequest = InputMinimumHeight,
            BackgroundColor = NativeTheme.Surface, TextColor = NativeTheme.Text
        }, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty, global::Microsoft.Maui.Controls.Picker.TextColorProperty);
        SemanticProperties.SetDescription(_weekPicker, Text("Saved week"));
        _weekPicker.SelectedIndexChanged += (_, _) => SelectWeek();
        _weekField = Field("Saved week", _weekPicker);
        _form.Add(_weekField);
        _emptyWeeks = NativeTheme.Body(Text("No saved weeks yet. Add a week first."), NativeTheme.Muted);
        _form.Add(_emptyWeeks);
        _year = NativeTheme.WithColors(new Entry
        {
            AutomationId = "sr5-downtime-calendar-year", Keyboard = Keyboard.Numeric,
            MinimumHeightRequest = InputMinimumHeight,
            BackgroundColor = NativeTheme.Surface, TextColor = NativeTheme.Text,
            Text = Math.Clamp(DateTime.Today.Year + 62,
                    CharacterCareerCalendarRules.FirstWeekMinimumYear,
                    CharacterCareerCalendarRules.FirstWeekMaximumYear).ToString(CultureInfo.InvariantCulture)
        }, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty, global::Microsoft.Maui.Controls.Entry.TextColorProperty);
        SemanticProperties.SetDescription(_year, Text("First year (empty calendar only)"));
        _week = NativeTheme.WithColors(new Entry
        {
            AutomationId = "sr5-downtime-calendar-iso-week", Keyboard = Keyboard.Numeric,
            MinimumHeightRequest = InputMinimumHeight,
            BackgroundColor = NativeTheme.Surface, TextColor = NativeTheme.Text, Text = "1"
        }, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty, global::Microsoft.Maui.Controls.Entry.TextColorProperty);
        SemanticProperties.SetDescription(_week, Text("First ISO week"));
        _firstWeekFields = new VerticalStackLayout
        {
            Spacing = 12, Children = { Field("Year", _year), Field("First ISO week", _week) }
        };
        _form.Add(_firstWeekFields);
        _notes = NativeTheme.TextArea("sr5-downtime-calendar-notes", Text("Downtime notes"), Text("Downtime notes"));
        SemanticProperties.SetDescription(_notes, Text("Downtime notes"));
        _notesColor = NativeTheme.WithColors(new Entry
        {
            AutomationId = "sr5-downtime-calendar-notes-color", MaxLength = 64,
            MinimumHeightRequest = InputMinimumHeight,
            BackgroundColor = NativeTheme.Surface, TextColor = NativeTheme.Text,
            Text = CharacterCareerCalendarRules.DefaultNotesColor
        }, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty, global::Microsoft.Maui.Controls.Entry.TextColorProperty);
        SemanticProperties.SetDescription(_notesColor, Text("Notes color (edit only)"));
        _notesFields = new VerticalStackLayout
        {
            Spacing = 12, Children = { Field("Downtime notes", _notes), Field("Notes color", _notesColor) }
        };
        _form.Add(_notesFields);
        body.Add(_form);
        _review = NativeTheme.PrimaryButton(Text("Review change"));
        _review.AutomationId = "sr5-downtime-calendar-review";
        SemanticProperties.SetDescription(_review, Text("Review change"));
        _review.Clicked += async (_, _) => await RunAsync(ReviewAsync);
        body.Add(_review);
        _preview = NativeTheme.Body(string.Empty);
        _preview.AutomationId = "sr5-downtime-calendar-preview";
        _previewCard = NativeTheme.Card(_preview);
        body.Add(_previewCard);
        _editReview = NativeTheme.SecondaryButton(Text("Change preview"));
        _editReview.AutomationId = "sr5-downtime-calendar-edit-review";
        _editReview.Clicked += async (_, _) => await RunAsync(EditReviewAsync);
        body.Add(_editReview);
        _apply = NativeTheme.PrimaryButton(Text("Save change"));
        _apply.AutomationId = "sr5-downtime-calendar-apply";
        SemanticProperties.SetDescription(_apply, Text("Save change"));
        _apply.Clicked += async (_, _) => await RunAsync(SaveReviewedAsync);
        body.Add(_apply);
        _outcomeUnknownStatus = NativeTheme.Body(string.Empty, NativeTheme.Danger);
        _outcomeUnknownStatus.AutomationId = "sr5-downtime-calendar-outcome-unknown";
        _outcomeUnknownCard = NativeTheme.Card(_outcomeUnknownStatus);
        body.Add(_outcomeUnknownCard);
        _receiptStatus = NativeTheme.Body(string.Empty, NativeTheme.Success);
        _receiptStatus.AutomationId = "sr5-downtime-calendar-receipt";
        _receiptWeek = NativeTheme.Body(string.Empty, NativeTheme.Text);
        _receiptWeek.AutomationId = "sr5-downtime-calendar-receipt-week";
        _receiptCard = NativeTheme.Card(new VerticalStackLayout { Spacing = 4, Children = { _receiptStatus, _receiptWeek } });
        body.Add(_receiptCard);
        _clear = NativeTheme.SecondaryButton(Text("Start another calendar change"));
        _clear.AutomationId = "sr5-downtime-calendar-clear-applied";
        SemanticProperties.SetDescription(_clear, Text("Start another calendar change"));
        _clear.Clicked += async (_, _) => await RunAsync(ClearAppliedAsync);
        body.Add(_clear);
        if (calendarWeekFirst && _checkJournalDigest is null) body.Add(CreateTrainingSection());
        Content = new ScrollView { Content = body };
        RefreshEnabledState();
    }

    private static VerticalStackLayout Field(string label, View input)
        => new() { Spacing = 4, Children = { NativeTheme.FieldLabel(Text(label)), input } };

    private bool CanOpenLifestyles()
        => _checkJournalDigest is null && _lifestyleEntry is { } entry && EntryIsCurrent()
            && Coordinator.IsCareerLifestylePaymentIdentityCurrent(entry)
            && CurrentBindingMatches() && !_loading && !_loadFailed && !_reviewCheckpointing
            && _load is { IsReady: true } && !_outcomeUnknown && !_retainedReadBlocked
            && _journal is null && _trainingReview is null && _pendingTrainingButton is null;

    private async Task OpenLifestylesAsync()
    {
        if (!IsCurrentAppearanceGeneration(CaptureAppearanceGeneration())
            || Navigation.ModalStack.Count != 0
            || !ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this)
            || !CanOpenLifestyles() || Coordinator.CaptureCareerSocialEntry() is not { } entry
            || !Coordinator.IsCareerSocialEntryCurrent(entry)) return;
        _returningFromDowntimeAction = true;
        await Navigation.PushAsync(new CareerLifestylesPage(Coordinator, entry));
    }

    protected override async Task PrepareForAppearanceRefreshAsync(
        CancellationToken cancellationToken)
    {
        // Do not let a returning appearance overtake an admitted Calendar operation.
        // Take this gate before the read gate; independent training reads stay usable.
        await _calendarOperationGate.WaitAsync(cancellationToken);
        try { await PrepareCalendarAppearanceAsync(cancellationToken); }
        finally { _calendarOperationGate.Release(); }
    }

    private async Task PrepareCalendarAppearanceAsync(CancellationToken cancellationToken)
    {
        // A canceled appearance releases the gate before its successor loads.
        // An ordinary-route failure stays on screen until an explicit read retry.
        await _loadGate.WaitAsync(cancellationToken);
        try
        {
            // Lifestyle payments and training can advance the saved revision. Refresh this runner's
            // calendar on return without adopting a replacement owner/activation.
            if (_returningFromDowntimeAction)
            {
                if (_lifestyleEntry is { } entry && EntryIsCurrent()
                    && Coordinator.IsCareerLifestylePaymentIdentityCurrent(entry)
                    && _load?.Binding is { } binding
                    && binding.WorkspaceRevision != Coordinator.State.ContentRevision)
                    _loaded = false;
            }
            if (!_loaded || _checkJournalDigest is not null)
                await LoadCalendarAsync(cancellationToken, readOnly: false);
            else if (_trainingRefreshPending && _lifestyleEntry is { } trainingEntry
                && Coordinator.IsCareerLifestylePaymentIdentityCurrent(trainingEntry) && CurrentBindingMatches())
                await LoadTrainingPlansAsync(cancellationToken);
            // Completion reviews also change only the local plan. Keep the pending
            // refresh across a canceled appearance, without rereading/recovering Calendar.
            cancellationToken.ThrowIfCancellationRequested();
            _returningFromDowntimeAction = false;
            _trainingRefreshPending = false;
        }
        finally { _loadGate.Release(); }
    }

    protected override bool TryShowInitializationFailure()
    {
        _initializationFailed = true;
        _loaded = true;
        _ = ShowLoadFailureAsync();
        return true;
    }

    private async Task RetryLoadAsync()
    {
        if (!_loadFailed || !_canRetryRead || _loading || !EntryIsCurrent()
            || !IsCurrentAppearanceGeneration(CaptureAppearanceGeneration())
            || !await _loadGate.WaitAsync(0)) return;
        try { await LoadCalendarAsync(CancellationToken.None, readOnly: true); }
        finally { _loadGate.Release(); }
    }

    private async Task LoadCalendarAsync(CancellationToken cancellationToken, bool readOnly, bool loadTrainingPlans = true)
    {
        long appearance = CaptureAppearanceGeneration();
        _loading = true;
        _loaded = false;
        _loadFailed = false;
        _canRetryRead = false;
        _status.Text = Text("Loading calendar…");
        NativeTheme.BindColor(_status, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Muted);
        try
        {
            RefreshEnabledState();
            RequireCurrentEntry(cancellationToken);
            if (_initializationFailed)
            {
                await InitializeForAppearanceAsync(cancellationToken);
                RequireCurrentEntry(cancellationToken);
                if (!IsCurrentAppearanceGeneration(appearance)) return;
                _initializationFailed = false;
            }
            await LoadAndRecoverAsync(cancellationToken, readOnly, loadTrainingPlans);
            cancellationToken.ThrowIfCancellationRequested();
            if (!IsCurrentAppearanceGeneration(appearance)) return;
            RequireCurrentEntry(cancellationToken);
            _loaded = true;
            if (_load is not { IsReady: true }) await ShowLoadFailureAsync();
            else if (!_outcomeUnknown && _journal is null) _status.Text = string.Empty;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            _loaded = false;
            ClearRecoveryDisplay();
            throw;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            if (IsCurrentAppearanceGeneration(appearance))
            {
                _loaded = true;
                await ShowLoadFailureAsync();
            }
        }
        finally
        {
            _loading = false;
            if (!IsCurrentAppearanceGeneration(appearance)) _loaded = false;
            else RefreshEnabledState();
        }
    }

    private async Task<bool> CanRetryReadAsync()
    {
        // TryRead also reconciles mutation ownership. This inspection must not.
        // Once retained/unknown work is observed, leave recovery to a new entry.
        if (_checkJournalDigest is not null || _reviewCheckpointing || _journal is not null || _outcomeUnknown || _retainedReadBlocked) return false;
        var retained = await RunJournalAsync(() =>
        {
            bool found = _journalStore.TryReadRetained(out _, out string blocker);
            return (Found: found, Blocker: blocker);
        });
        if (retained.Found || !string.IsNullOrWhiteSpace(retained.Blocker))
        {
            _retainedReadBlocked = true;
            return false;
        }
        return true;
    }

    private async Task ShowLoadFailureAsync()
    {
        long appearance = CaptureAppearanceGeneration();
        _canRetryRead = false;
        _loadFailed = true;
        RefreshEnabledState();
        bool canRetryRead = false;
        try { canRetryRead = EntryIsCurrent() && await CanRetryReadAsync(); }
        catch (Exception exception) when (exception is not OutOfMemoryException) { }
        if (!IsCurrentAppearanceGeneration(appearance)) return;
        _load = null; _loadOwner = null; _session = null;
        _loadFailed = true;
        _canRetryRead = EntryIsCurrent() && canRetryRead;
        _binding.Text = string.Empty;
        _status.Text = !EntryIsCurrent()
            ? Text("The saved runner changed. Reopen Downtime before reviewing.")
            : _canRetryRead ? Text("Calendar could not be loaded. Try again to read it.")
            : Text("A retained calendar action needs recovery. Reopen Downtime to check its status.");
        NativeTheme.BindColor(_status, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Danger);
        RefreshEnabledState();
    }

    private async Task<T> RunJournalAsync<T>(Func<T> operation, CancellationToken cancellationToken = default)
    {
        RequireCurrentEntry(cancellationToken);
        long appearance = CaptureAppearanceGeneration();
        var context = Coordinator.State;
        // Android Commit is a synchronous disk fence. Finish an admitted fence even
        // on departure; never trust its cache or dispatch from a replacement entry.
        T result = await Task.Run(operation);
        RequireCurrentEntry(cancellationToken);
        if (!IsCurrentAppearanceGeneration(appearance)
            || !Coordinator.IsWizardRecoveryContextCurrent(context))
            throw new InvalidOperationException(Text("The saved runner changed. Reopen Downtime before reviewing."));
        return result;
    }

    private Task<(bool Success, Sr5DowntimeCalendarJournal Journal, string Blocker)> CompleteJournalAsync(
        Sr5DowntimeCalendarJournal applying, Sr5DowntimeCalendarPersistenceReceipt receipt,
        CancellationToken cancellationToken = default)
        => RunJournalAsync(() =>
        {
            bool success = _journalStore.TryComplete(applying, receipt, out var saved, out string blocker);
            return (success, saved, blocker);
        }, cancellationToken);

    private async Task<bool> ReturnJournalToReviewAsync(Sr5DowntimeCalendarJournal applying, long appearance)
    {
        var returned = await RunJournalAsync(() =>
        {
            if (!IsCurrentAppearanceGeneration(appearance) || !CurrentBindingMatches())
                throw new InvalidOperationException(Text("The saved runner changed. Reopen Downtime before reviewing."));
            bool success = _journalStore.TryReturnToReview(applying, out var saved, out string blocker);
            return (Success: success, Journal: saved, Blocker: blocker);
        });
        if (returned.Success) _journal = returned.Journal;
        return returned.Success;
    }

    protected override void Refresh() => RefreshEnabledState();

    private async Task LoadAndRecoverAsync(CancellationToken cancellationToken, bool readOnly = false, bool loadTrainingPlans = true)
    {
        // A contextual entry may expire while the destination attaches or its
        // projection is awaited. Do not publish a foreign/renewed entry's state.
        RequireCurrentEntry(cancellationToken);
        if (readOnly && !await CanRetryReadAsync()) { await ShowLoadFailureAsync(); return; }
        var recoveryContext = Coordinator.State;
        long appearance = CaptureAppearanceGeneration();
        var load = await _authority.LoadAsync(cancellationToken);
        RequireCurrentEntry(cancellationToken);
        if (!IsCurrentAppearanceGeneration(appearance)) return;
        if (!Coordinator.IsWizardRecoveryContextCurrent(recoveryContext))
        { ClearRecoveryDisplay(); return; }
        _load = load;
        _loadOwner = recoveryContext.DisplayOwnerContext;
        if (!_load.IsReady)
        {
            _binding.Text = _load.Blocker ?? Text("Exact Downtime Calendar authority is unavailable.");
            NativeTheme.BindColor(_binding, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Danger);
            return;
        }
        _binding.Text = string.Empty;
        NativeTheme.BindColor(_binding, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Text);
        if (_checkJournalDigest is { } expected)
        {
            // Revalidate after navigation and projection. Never fall through to
            // an empty form, another pending action, training or a new save.
            string workspace = _load.Binding!.WorkspaceId;
            if (_entryOwner is not { IsValid: true } entryOwner)
                throw new InvalidOperationException(Text("The saved runner changed. Reopen Downtime before reviewing."));
            string owner = entryOwner.Owner.NormalizedValue;
            var original = await RunJournalAsync(() =>
            {
                _journalStore.TryInspectOriginal(workspace, owner, expected, _checkOriginal, out var pending);
                return pending;
            }, cancellationToken);
            if (original is null)
            {
                // A rejected reread cannot retain the prior appearance's journal
                // or receipt display. Keep the original request and digest frozen.
                _journal = null; _session = null;
                _receiptScope = null; _receiptContext = null;
                _recordedResult = null; _recordedRefreshFailed = false;
                MarkOutcomeUnknown(Text("The saved receipt could not be verified for the current owner and runner."));
                return;
            }
            // Retain the exact admitted request before recovery can finish a disk
            // fence after this appearance departs. Never infer it from another journal.
            _checkOriginal ??= original;
            _journal = original;
            await RecoverJournalAsync(original, cancellationToken);
            return;
        }
        PopulateWeeks(_load.Editor!);
        if (readOnly)
        {
            if (loadTrainingPlans) await LoadTrainingPlansAsync(cancellationToken);
            // Recheck after the await: another page may have retained an action.
            // Never recover, clear, reconcile or replay it from a read retry.
            if (!await CanRetryReadAsync()) { await ShowLoadFailureAsync(); return; }
            _session = new Sr5DowntimeCalendarDesktopSession();
            _session.Bind(_load.Binding!, _load.Editor!);
            return;
        }
        (bool Found, Sr5DowntimeCalendarJournal? Journal, string Blocker) ReadJournal()
        {
            bool found = _journalStore.TryRead(out var journal, out string blocker);
            return (found, journal, blocker);
        }
        var retained = await RunJournalAsync(ReadJournal, cancellationToken);
        if (retained.Found || !string.IsNullOrWhiteSpace(retained.Blocker)) _editDraft = null;
        if (loadTrainingPlans)
        {
            if (retained.Found
                ? retained.Journal is { Phase: Sr5DowntimeCalendarJournalPhase.Review }
                : string.IsNullOrWhiteSpace(retained.Blocker))
            {
                await LoadTrainingPlansAsync(cancellationToken);
                // Training can yield while another page retains a Calendar action.
                // Recheck before restoring a review or exposing a new edit session.
                retained = await RunJournalAsync(ReadJournal, cancellationToken);
            }
            else
            {
                // Original unresolved/saved actions do not need the optional ledger.
                // Refresh it when an Applied receipt is explicitly cleared for editing.
                _trainingLoaded = false;
            }
        }
        _journal = retained.Journal;
        if (!retained.Found)
        {
            if (!string.IsNullOrWhiteSpace(retained.Blocker))
                MarkOutcomeUnknown(Text("A retained calendar action needs recovery. Reopen Downtime to check its status."));
            _session = new Sr5DowntimeCalendarDesktopSession();
            _session.Bind(_load.Binding!, _load.Editor!);
            var draft = _editDraft;
            _editDraft = null;
            if (draft is not null && string.IsNullOrWhiteSpace(retained.Blocker) && !_outcomeUnknown
                && CurrentBindingMatches() && Equals(draft.Load.Binding, _load.Binding)
                && Coordinator.IsWizardReceiptSelectionCurrent(draft.Origin, draft.Activation))
                RestoreForm(draft.Preview);
            return;
        }
        _editDraft = null;
        await RecoverJournalAsync(_journal!, cancellationToken);
    }

    private void RequireCurrentEntry(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!EntryIsCurrent())
            throw new InvalidOperationException(Text("The saved runner changed. Reopen Downtime before reviewing."));
    }

    private bool EntryIsCurrent()
    {
        if (_entryOwner is not { IsValid: true } || _entryOwner != Coordinator.State.DisplayOwnerContext
            || string.IsNullOrWhiteSpace(_entryWorkspaceId)
            || _entryWorkspaceId != Coordinator.State.WorkspaceId?.Value
            || _checkEntryContext is { } checkEntry
                && !Coordinator.IsWizardReceiptSelectionCurrent(checkEntry, _checkEntryActivation)
            || _entryStillCurrent?.Invoke() == false)
            _entryExpired = true;
        return !_entryExpired;
    }

    private async Task RecoverJournalAsync(Sr5DowntimeCalendarJournal journal, CancellationToken cancellationToken)
    {
        if (_load is not { IsReady: true }) return;
        if (journal.Review.WorkspaceId != _load.Binding!.WorkspaceId)
        { MarkOutcomeUnknown(Text("The saved calendar action belongs to another runner.")); return; }
        if ((journal.CoreRequest is not null || journal.CoreOwnerId is not null)
            && (string.IsNullOrWhiteSpace(journal.CoreOwnerId)
                || journal.CoreOwnerId != Coordinator.State.DisplayOwnerContext?.Owner.NormalizedValue))
        { MarkOutcomeUnknown(Text("Reopen this calendar operation under its original account owner.")); return; }
        var recoveryContext = Coordinator.State;
        var originalLoad = _load;
        RequireCurrentEntry(cancellationToken);
        WorkspaceWizardResult? durable = journal.Phase != Sr5DowntimeCalendarJournalPhase.Review && journal.CoreRequest is { } pending
            ? await Coordinator.LookupWizardMutationAsync(pending, cancellationToken, journal.CoreOwnerId) : null;
        if (cancellationToken.IsCancellationRequested || _entryStillCurrent?.Invoke() == false
            || !Coordinator.IsWizardRecoveryContextCurrent(recoveryContext) || !CurrentBindingMatches()
            || journal.Review.WorkspaceId != Coordinator.State.WorkspaceId?.Value)
        {
            if (ReferenceEquals(_load, originalLoad)) ClearRecoveryDisplay();
            cancellationToken.ThrowIfCancellationRequested();
            return;
        }
        if (!ReferenceEquals(_load, originalLoad) || _journal != journal) return;
        RequireCurrentEntry(cancellationToken);
        if (journal.Phase == Sr5DowntimeCalendarJournalPhase.Applied
            && journal.CoreRequest is not null
            && (durable?.Applied != true && (journal.CommittedReceipt is not null || durable?.Outcome != WorkspaceWizardOutcome.Legacy)
                || journal.CommittedReceipt is { } committed && durable?.Receipt?.ReceiptDigest != committed.ReceiptDigest))
        { MarkOutcomeUnknown(Text("The saved receipt could not be verified for the current owner and runner.")); return; }
        if (journal.Phase == Sr5DowntimeCalendarJournalPhase.Applied)
        {
            _outcomeUnknown = false;
            _status.Text = RecoveryReceiptText(journal);
            NativeTheme.BindColor(_status, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Success);
            _receiptStatus.Text = _status.Text;
            return;
        }
        if (journal.Phase == Sr5DowntimeCalendarJournalPhase.Review)
        {
            _session = new Sr5DowntimeCalendarDesktopSession();
            if (!_session.Bind(_load.Binding!, _load.Editor!, journal.Review).Resume.Restored)
            {
                // A Review has not dispatched a save. Keep it until an explicit
                // discard instead of labelling it as an uncertain Applying.
                _staleReview = true;
                _status.Text = Text("Your runner changed after this preview. Discard the preview to plan a new change. Nothing from this preview was saved.");
                NativeTheme.BindColor(_status, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Muted);
                return;
            }
            RestoreForm(journal.Review.Preview);
            _status.Text = Text("Reviewed preview restored. Confirm it again before saving.");
            return;
        }
        long current = _load.Binding!.WorkspaceRevision;
        if (durable?.Applied == true)
        {
            await RecoverCommittedJournalAsync(journal, durable, cancellationToken);
            return;
        }
        if (current == journal.Review.WorkspaceRevision)
        {
            MarkOutcomeUnknown(Text("The save is unresolved. Its retained identity can only be recovered by reading its receipt."));
            return;
        }
        if (current == journal.Review.WorkspaceRevision + 1
            && (journal.CoreRequest is null || durable?.Outcome == WorkspaceWizardOutcome.Legacy))
        {
            try
            {
                Sr5DowntimeCalendarPersistenceReceipt receipt = Sr5DowntimeCalendarPersistenceReceipt.Create(
                    journal, _load.Binding, _load.Editor!);
                var completed = await CompleteJournalAsync(journal, receipt, cancellationToken);
                if (completed.Success)
                {
                    _journal = completed.Journal;
                    _outcomeUnknown = false;
                    _status.Text = Text("Calendar change saved.");
                    _receiptStatus.Text = _status.Text;
                    NativeTheme.BindColor(_status, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Success);
                    return;
                }
                MarkOutcomeUnknown(completed.Blocker);
                return;
            }
            catch (InvalidOperationException exception) { MarkOutcomeUnknown(exception.Message); return; }
        }
        MarkOutcomeUnknown(Text("Runner revision moved outside the one-step Calendar CAS boundary."));
    }

    private async Task RecoverCommittedJournalAsync(Sr5DowntimeCalendarJournal journal,
        WorkspaceWizardResult durable, CancellationToken cancellationToken)
    {
        var load = _load!;
        var recovered = await RunJournalAsync(() =>
        {
            bool success = _journalStore.TryRecoverCommitted(journal, load.Binding!, load.Editor!, durable,
                journal.CoreOwnerId, out var applied, out string blocker);
            return (Success: success, Journal: applied, Blocker: blocker);
        }, cancellationToken);
        if (recovered.Success)
        {
            _journal = recovered.Journal;
            _session = null;
            _outcomeUnknown = false;
            _status.Text = RecoveryReceiptText(recovered.Journal);
            _receiptStatus.Text = _status.Text;
            NativeTheme.BindColor(_status, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Success);
        }
        else MarkOutcomeUnknown(recovered.Blocker);
    }

    private string RecoveryReceiptText(Sr5DowntimeCalendarJournal journal)
        => Text(_load!.Binding!.WorkspaceRevision > journal.Review.WorkspaceRevision + 1
            ? "Earlier calendar change saved. Your runner has later saved changes; this receipt does not describe the current calendar."
            : "Calendar change saved.");

    private void ClearRecoveryDisplay()
    {
        // A departed appearance can still finish its save. Reopening must read
        // the retained journal instead of treating this cleared display as loaded.
        _loaded = false;
        _load = null; _journal = null; _session = null;
        _receiptScope = null; _receiptContext = null;
        _recordedResult = null; _recordedRefreshFailed = false;
        _status.Text = string.Empty; _receiptStatus.Text = string.Empty;
    }

    private void PopulateWeeks(CareerCalendarEditorState editor)
    {
        _weekPicker.ItemsSource = editor.Weeks.Select(WeekLabel).ToArray();
        _weekPicker.SelectedIndex = editor.Weeks.Count > 0 ? 0 : -1;
        SelectWeek();
    }

    private void SelectWeek()
    {
        CharacterCareerCalendarWeekState? selected = SelectedWeek();
        _notes.Text = selected?.Notes ?? string.Empty;
        _notesColor.Text = selected?.NotesColor ?? CharacterCareerCalendarRules.DefaultNotesColor;
        RefreshEnabledState();
    }

    private CharacterCareerCalendarWeekState? SelectedWeek()
        => _load?.Editor is { } editor && _weekPicker.SelectedIndex >= 0
            && _weekPicker.SelectedIndex < editor.Weeks.Count ? editor.Weeks[_weekPicker.SelectedIndex] : null;

    private static string WeekLabel(CharacterCareerCalendarWeekState value)
        => Format("{0} · Week {1}", value.Year, value.Week.ToString("00", CultureInfo.InvariantCulture));

    private static string ReceiptWeekText(Sr5DowntimeCalendarPreview preview)
    {
        string week = preview.Week.ToString("00", CultureInfo.InvariantCulture);
        return preview.Operation switch
        {
            Sr5DowntimeCalendarOperation.Add => Format("{0} · Week {1} added", preview.Year, week),
            Sr5DowntimeCalendarOperation.Edit => Format("{0} · Week {1} edited", preview.Year, week),
            Sr5DowntimeCalendarOperation.Delete => Format("{0} · Week {1} deleted", preview.Year, week),
            _ => string.Empty
        };
    }

    private static string PreviewText(Sr5DowntimeCalendarPreview preview)
    {
        string action = preview.Operation switch
        {
            Sr5DowntimeCalendarOperation.Add => Text("Add next week"),
            Sr5DowntimeCalendarOperation.Edit => Text("Edit week"),
            Sr5DowntimeCalendarOperation.Delete => Text("Delete week"),
            _ => throw new InvalidOperationException("Unknown Calendar operation.")
        };
        string text = action + "\n" + Format("{0} · Week {1}", preview.Year,
            preview.Week.ToString("00", CultureInfo.InvariantCulture));
        if (preview.Operation != Sr5DowntimeCalendarOperation.Add)
            text += "\n" + (string.IsNullOrEmpty(preview.Notes) ? Text("No notes") : preview.Notes)
                + "\n" + Format("Notes color: {0}", preview.NotesColor);
        return text;
    }

    private void RestoreForm(Sr5DowntimeCalendarPreview preview)
    {
        _operation.SelectedIndex = (int)preview.Operation;
        _weekPicker.SelectedIndex = _load!.Editor!.Weeks.ToList().FindIndex(
            week => week.Identity.WeekId == preview.WeekId);
        _year.Text = preview.Year.ToString(CultureInfo.InvariantCulture);
        _week.Text = preview.Week.ToString(CultureInfo.InvariantCulture);
        _notes.Text = preview.Notes;
        _notesColor.Text = preview.NotesColor;
    }

    // Evaluate the visible route on the UI thread, never inside a disk fence.
    private bool IsCurrentCalendarScreen(long appearance)
    {
        if (!IsCurrentAppearanceGeneration(appearance) || Window?.Page is not { } root
            || Navigation.ModalStack.Count != 0) return false;
        return root switch
        {
            Shell shell => ReferenceEquals(shell.CurrentPage, this),
            NavigationPage navigation => ReferenceEquals(navigation.CurrentPage, this),
            _ => ReferenceEquals(root, this)
        };
    }

    private async Task RunCalendarOperationAsync(Func<long, Task> operation)
    {
        long appearance = CaptureAppearanceGeneration();
        if (!IsCurrentCalendarScreen(appearance) || !CurrentBindingMatches() || _calendarOperationPending) return;
        var context = Coordinator.State;
        long activation = Coordinator.CaptureAfterRunRewardBinding(_ownerId).ActivationGeneration;
        var session = _session;
        var journal = _journal;
        _calendarOperationPending = true;
        try
        {
            // An appearance may already own the gate. Retain the original entry
            // while waiting; duplicate taps must not queue another operation.
            await _calendarOperationGate.WaitAsync();
            try
            {
                if (!IsCurrentCalendarScreen(appearance)
                    || !Coordinator.IsWizardReceiptSelectionCurrent(context, activation)
                    || !ReferenceEquals(session, _session) || !ReferenceEquals(journal, _journal)
                    || !CurrentBindingMatches()) return;
                try { await operation(appearance); }
                finally
                {
                    // Finish admitted disk fences and receipt continuations before
                    // a successor appearance can decide whether it needs to load.
                    if (!IsCurrentAppearanceGeneration(appearance)) _loaded = false;
                }
            }
            finally { _calendarOperationGate.Release(); }
        }
        finally { _calendarOperationPending = false; }
    }

    private Task ReviewAsync() => RunCalendarOperationAsync(ReviewCurrentAsync);

    private async Task ReviewCurrentAsync(long appearance)
    {
        // An ordinary training reload reads a separate ledger. Only a stale
        // binding can replace the calendar session during that reload.
        if (!IsCurrentAppearanceGeneration(appearance) || !_loaded || _loadFailed || _outcomeUnknown
            || _reviewCheckpointing || _loading || (_trainingReading && _trainingAuthorityStale)
            || _pendingTrainingButton is not null
            || _session is null || _load is not { IsReady: true }) return;
        if (!CurrentBindingMatches())
            throw new InvalidOperationException(Text("The saved runner changed. Reopen Downtime before reviewing."));
        if (_staleReview)
            throw new InvalidOperationException(Text("Your runner changed after this preview. Discard the preview to plan a new change. Nothing from this preview was saved."));
        if (_journal is { Phase: Sr5DowntimeCalendarJournalPhase.Applying })
            throw new InvalidOperationException(Text("Resolve the interrupted Calendar save first."));
        if (_journal is not null)
            throw new InvalidOperationException(Text("Choose Change preview before editing this change."));
        bool previewed;
        string blocker;
        switch ((Sr5DowntimeCalendarOperation)_operation.SelectedIndex)
        {
            case Sr5DowntimeCalendarOperation.Add:
                previewed = _session.TryPreviewAdd(Guid.NewGuid(), ReadInt(_year.Text), ReadInt(_week.Text), out blocker);
                break;
            case Sr5DowntimeCalendarOperation.Edit when SelectedWeek() is { } edit:
                previewed = _session.TryPreviewEdit(edit.Identity.WeekId, _notes.Text, _notesColor.Text, out blocker);
                break;
            case Sr5DowntimeCalendarOperation.Delete when SelectedWeek() is { } delete:
                previewed = _session.TryPreviewDelete(delete.Identity.WeekId, out blocker);
                break;
            default: previewed = false; blocker = Text("Choose an exact saved week."); break;
        }
        if (!previewed) { await DisplayAlertAsync(Text("Preview unavailable"), blocker, Text("OK")); return; }
        var session = _session;
        var preview = session.State.Preview;
        var context = Coordinator.State;
        long activation = Coordinator.CaptureAfterRunRewardBinding(_ownerId).ActivationGeneration;
        string? previousStatus = _status.Text;
        string progress = Text("Preparing calendar preview…");
        _reviewCheckpointing = true;
        try
        {
            _status.Text = progress;
            RefreshEnabledState();
            var created = await RunJournalAsync(() =>
            {
                if (!IsCurrentAppearanceGeneration(appearance) || !CurrentBindingMatches()
                    || !Coordinator.IsWizardReceiptSelectionCurrent(context, activation))
                    throw new InvalidOperationException(Text("The saved runner changed. Reopen Downtime before reviewing."));
                bool success = _journalStore.TryWriteReview(session, _ownerId, out var journal, out string failure,
                    _entryOwner?.Owner.NormalizedValue);
                return (Success: success, Journal: journal, Blocker: failure);
            });
            if (!Coordinator.IsWizardReceiptSelectionCurrent(context, activation)
                || !CurrentBindingMatches() || !ReferenceEquals(session, _session)
                || !ReferenceEquals(preview, session.State.Preview))
                throw new InvalidOperationException(Text("The saved runner changed. Reopen Downtime before reviewing."));
            if (!created.Success)
            { await DisplayAlertAsync(Text("Review not checkpointed"), created.Blocker, Text("OK")); return; }
            if (!Equals(preview, created.Journal.Review.Preview))
                throw new InvalidOperationException(Text("The saved runner changed. Reopen Downtime before reviewing."));
            _journal = created.Journal;
            _outcomeUnknown = false;
            _status.Text = Text("Review your change, then save or change it.");
            NativeTheme.BindColor(_status, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Muted);
        }
        finally
        {
            _reviewCheckpointing = false;
            if (_status.Text == progress) _status.Text = previousStatus;
            // A completed disk fence is retained even after departure or a runner/owner
            // switch. Only a fresh entry may recover it; never adopt its late result.
            if (!Coordinator.IsWizardReceiptSelectionCurrent(context, activation)) _entryExpired = true;
            if (!IsCurrentAppearanceGeneration(appearance)) _loaded = false;
            else RefreshEnabledState();
        }
    }

    private async Task SaveReviewedAsync()
    {
        if (await ConfirmAsync()) await ApplyAsync();
    }

    private async Task<bool> ConfirmAsync()
    {
        long appearance = CaptureAppearanceGeneration();
        var context = Coordinator.State;
        long activation = Coordinator.CaptureAfterRunRewardBinding(_ownerId).ActivationGeneration;
        var session = _session;
        if (!IsCurrentCalendarScreen(appearance) || !_loaded || _loading || _loadFailed
            || session?.State.Preview is not { } preview || _staleReview || _outcomeUnknown
            || _reviewCheckpointing || _journal is not { Phase: Sr5DowntimeCalendarJournalPhase.Review } review
            || !Equals(preview, review.Review.Preview)) return false;
        RequireCurrentEntry(CancellationToken.None);
        if (!CurrentBindingMatches())
            throw new InvalidOperationException(Text("The saved runner changed. Reopen Downtime before confirming."));
        bool accepted = await DisplayAlertAsync(Text("Confirm Calendar change"),
            PreviewText(preview),
            Text("Confirm"),
            Text("Cancel"));
        if (!IsCurrentCalendarScreen(appearance)
            || !Coordinator.IsWizardReceiptSelectionCurrent(context, activation)) return false;
        RequireCurrentEntry(CancellationToken.None);
        if (!ReferenceEquals(session, _session) || !ReferenceEquals(preview, session.State.Preview)
            || !Equals(review, _journal) || !CurrentBindingMatches() || _staleReview || _outcomeUnknown)
            throw new InvalidOperationException(Text("The saved runner changed. Reopen Downtime before confirming."));
        if (!accepted) { session.TryConfirm(string.Empty); return false; }
        return session.TryConfirm(preview.PreviewDigest);
    }

    private Task ApplyAsync() => RunCalendarOperationAsync(ApplyCurrentAsync);

    private async Task ApplyCurrentAsync(long appearance)
    {
        var context = Coordinator.State;
        long activation = Coordinator.CaptureAfterRunRewardBinding(_ownerId).ActivationGeneration;
        bool SameEntry() => IsCurrentAppearanceGeneration(appearance) && CurrentBindingMatches()
            && Coordinator.IsWizardReceiptSelectionCurrent(context, activation);
        bool CanDispatch() => IsCurrentCalendarScreen(appearance) && SameEntry();
        if (!CanDispatch() || !_loaded || _loading || _loadFailed
            || _reviewCheckpointing || _staleReview || _outcomeUnknown) return;
        RequireCurrentEntry(CancellationToken.None);
        if (_session is null || !_session.State.CanApply
            || _journal is not { Phase: Sr5DowntimeCalendarJournalPhase.Review } review
            || _session.State.Preview is not { } preview || !Equals(preview, review.Review.Preview))
            throw new InvalidOperationException(Text("Review and explicitly confirm the exact preview first."));
        if (!CurrentBindingMatches())
            throw new InvalidOperationException(Text("The saved runner changed before Applying. Reopen Downtime."));
        CareerCalendarAddRequest? add = preview.Operation == Sr5DowntimeCalendarOperation.Add ? _session.CreateAddRequest() : null;
        CareerCalendarEditRequest? edit = preview.Operation == Sr5DowntimeCalendarOperation.Edit ? _session.CreateEditRequest() : null;
        CareerCalendarDeleteRequest? delete = preview.Operation == Sr5DowntimeCalendarOperation.Delete ? _session.CreateDeleteRequest() : null;
        WorkspaceWizardAction action = add is not null
            ? new WorkspaceCalendarAdd(add.ExpectedCalendarRevision,add.ExpectedSourceAuthorityDigest,add.NewIdentity,add.RequestedFirstYear,add.RequestedFirstWeek)
            : edit is not null
                ? new WorkspaceCalendarEdit(edit.ExpectedCalendarRevision,edit.ExpectedSourceAuthorityDigest,edit.ExpectedWeek,
                    edit.ExpectedLogicalRevision,edit.ExpectedSourceRevision,edit.Notes,edit.NotesColor)
                : new WorkspaceCalendarDelete(delete!.ExpectedCalendarRevision,delete.ExpectedSourceAuthorityDigest,delete.ExpectedWeek,
                    delete.ExpectedLogicalRevision,delete.ExpectedSourceRevision,delete.Confirmed);
        var id = new CharacterWorkspaceId(review.Review.WorkspaceId);
        var request = new WorkspaceWizardRequest(id,review.Review.WorkspaceRevision,
            Chummer.Application.Workspaces.WorkspaceWizardTransaction.OperationIdentity(id,review.Review.WorkspaceRevision,action),action);
        if (!CanDispatch()) return;
        var transition = await RunJournalAsync(() =>
        {
            if (!SameEntry())
                throw new InvalidOperationException(Text("The saved runner changed before Applying. Reopen Downtime."));
            bool success = _journalStore.TryBeginApplying(review, out var saved, out string failure, request, review.CoreOwnerId);
            return (Success: success, Journal: saved, Blocker: failure);
        });
        if (!transition.Success) throw new InvalidOperationException(transition.Blocker);
        Sr5DowntimeCalendarJournal applying = transition.Journal;
        _journal = applying;
        _recordedResult = null;
        _recordedRefreshFailed = false;
        _status.Text = Text("Saving calendar change…");
        NativeTheme.BindColor(_status, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Muted);
        RefreshEnabledState();
        Coordinator.ResetWizardMutationObservation();
        ReceiptScope? receiptScope = null;
        void ObserveRecordedResult(WorkspaceWizardRequest observedRequest, WorkspaceWizardResult result)
        {
            if (observedRequest.WorkspaceId != request.WorkspaceId || observedRequest.OperationId != request.OperationId)
                return;
            // RunAsync defers ordinary coordinator refreshes. Publish this receipt-only feedback
            // on the page dispatcher, without another read or releasing the action/journal gate.
            try
            {
                Dispatcher.Dispatch(() => TryShowRecordedChange(applying, request, result, appearance));
            }
            catch (Exception exception) when (exception is not OutOfMemoryException) { }
        }
        Coordinator.CalendarMutationResultObserved += ObserveRecordedResult;
        try
        {
            // An immediately granted lease still reads its durable owner before
            // yielding, so acquire it off the UI thread as well.
            using (await Task.Run(() => _journalStore.AcquireApplyingLeaseAsync(applying, CancellationToken.None)))
            {
                RequireCurrentEntry(CancellationToken.None);
                if (!CanDispatch())
                    throw new InvalidOperationException(Text("The saved runner changed before Applying. Reopen Downtime."));
                receiptScope = new(applying, Coordinator.State,
                    Coordinator.CaptureAfterRunRewardBinding(_ownerId).ActivationGeneration, appearance);
                _receiptScope = receiptScope;
                _ = preview.Operation switch
                {
                    Sr5DowntimeCalendarOperation.Add => await Coordinator.ApplySr5DowntimeCalendarAsync(add!),
                    Sr5DowntimeCalendarOperation.Edit => await Coordinator.ApplySr5DowntimeCalendarAsync(edit!),
                    Sr5DowntimeCalendarOperation.Delete => await Coordinator.ApplySr5DowntimeCalendarAsync(delete!),
                    _ => false
                };
            }
        }
        catch
        {
            TryShowRecordedChange(applying, request, Coordinator.LastWizardMutationResult, appearance);
            if (HasRecordedChange()) { ShowRecordedRefreshFailure(); return; }
            if (!Coordinator.WizardMutationDispatched
                && Coordinator.LastWizardMutationResult is { Outcome: WorkspaceWizardOutcome.Rejected }
                && IsCurrentAppearanceGeneration(appearance) && CurrentBindingMatches()
                && await ReturnJournalToReviewAsync(applying, appearance))
            { _status.Text = Text("The action did not reach dispatch. Reopen the review."); _outcomeUnknown = false; return; }
            // A lost response cannot authorize a retry. Only the original Core
            // receipt may resolve a dispatched operation.
            MarkOutcomeUnknown(Text("Calendar save was interrupted. Keep this identity for receipt recovery."));
        }
        finally { Coordinator.CalendarMutationResultObserved -= ObserveRecordedResult; }
        TryShowRecordedChange(applying, request, Coordinator.LastWizardMutationResult, appearance);
        if (Coordinator.LastWizardMutationResult is { Outcome: WorkspaceWizardOutcome.Rejected }
            && IsCurrentAppearanceGeneration(appearance) && CurrentBindingMatches()
            && await ReturnJournalToReviewAsync(applying, appearance))
        { _status.Text = Text("The action was rejected before saving. Reopen the review."); _outcomeUnknown = false; return; }
        _session = null;
        if (receiptScope is not null)
        {
            try { await ReconcileDispatchedAsync(receiptScope); }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                if (!ReceiptScopeIsCurrent(receiptScope)) ClearOrRetainRecordedChange(receiptScope);
                else MarkOutcomeUnknown(Text("Calendar save was interrupted. Keep this identity for receipt recovery."));
            }
        }
    }

    // The reward handoff authorizes a write at its original revision. Its own
    // commit expires that handoff. Receipt reads instead retain the admitted
    // operation and selection, then require fresh owner-bound authority.
    private bool ReceiptScopeIsCurrent(ReceiptScope scope)
        => IsCurrentAppearanceGeneration(scope.Appearance)
            && _entryOwner is { IsValid: true } && _entryOwner == scope.Origin.DisplayOwnerContext
            && Coordinator.State.DisplayOwnerContext == scope.Origin.DisplayOwnerContext
            && Coordinator.State.Session.OwnerContext == scope.Origin.Session.OwnerContext
            && Coordinator.State.WorkspaceId == scope.Origin.WorkspaceId
            && _entryWorkspaceId == scope.Applying.Review.WorkspaceId
            && scope.Applying.CoreOwnerId == Coordinator.State.DisplayOwnerContext?.Owner.NormalizedValue
            && Coordinator.IsWizardReceiptSelectionCurrent(scope.Origin, scope.Activation);

    private bool ReceiptContextIsCurrent(ReceiptScope scope, CharacterOverviewState context)
        => ReceiptScopeIsCurrent(scope) && Coordinator.IsWizardRecoveryContextCurrent(context);

    private async Task ReconcileDispatchedAsync(ReceiptScope scope)
    {
        // Finish the original read-only reload even after departure, so a queued
        // appearance can recover the same journal. The coordinator fences owner
        // and activation; only the current appearance may publish its receipt.
        if (ReferenceEquals(_journal, scope.Applying)
            && Coordinator.LastWizardMutationResult is { Outcome: WorkspaceWizardOutcome.Unknown, Receipt: null })
        {
            using var readBudget = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await Coordinator.ReloadUnknownSr5DowntimeCalendarAsync(
                scope.Applying, scope.Origin, scope.Activation, readBudget.Token);
        }
        if (!ReceiptScopeIsCurrent(scope)) { ClearOrRetainRecordedChange(scope); return; }
        var context = Coordinator.State;
        var refreshed = await _authority.LoadAfterApplyAsync(scope.Applying.CoreRequest!,
            Coordinator.LastWizardMutationResult, _entryOwner);
        if (!ReceiptContextIsCurrent(scope, context)) { ClearExpiredReceiptDisplay(scope); return; }
        if (!refreshed.IsReady)
        { MarkOutcomeUnknown(Text("The saved runner could not be projected after Calendar apply.")); return; }
        var applying = scope.Applying;
        var durable = refreshed.CommittedResult
            ?? await Coordinator.LookupWizardMutationAsync(applying.CoreRequest!, CancellationToken.None, applying.CoreOwnerId);
        if (!ReceiptContextIsCurrent(scope, context)) { ClearExpiredReceiptDisplay(scope); return; }
        _load = refreshed;
        _loadOwner = context.DisplayOwnerContext;
        if (durable.Applied)
        {
            var recovered = await RunReceiptJournalAsync(scope, context, () =>
            {
                bool success = _journalStore.TryRecoverCommitted(applying, refreshed.Binding!, refreshed.Editor!,
                    durable, applying.CoreOwnerId, out var saved, out string blocker);
                return (Success: success, Journal: saved, Blocker: blocker);
            });
            if (!ReceiptContextIsCurrent(scope, context)) { ClearExpiredReceiptDisplay(scope); return; }
            if (!recovered.Success) { MarkOutcomeUnknown(recovered.Blocker); return; }
            _journal = recovered.Journal;
        }
        else if (durable.Outcome == WorkspaceWizardOutcome.Legacy && LoadedBindingMatches()
            && refreshed.Binding!.WorkspaceRevision == applying.Review.WorkspaceRevision + 1)
        {
            // Unbound runners retain the existing exact expected+1 snapshot
            // receipt. Matching the entire reviewed postcondition is mandatory.
            Sr5DowntimeCalendarPersistenceReceipt receipt;
            try { receipt = Sr5DowntimeCalendarPersistenceReceipt.Create(applying, refreshed.Binding, refreshed.Editor!); }
            catch (InvalidOperationException exception) { MarkOutcomeUnknown(exception.Message); return; }
            var completed = await RunReceiptJournalAsync(scope, context, () =>
            {
                bool success = _journalStore.TryComplete(applying, receipt, out var saved, out string blocker);
                return (Success: success, Journal: saved, Blocker: blocker);
            });
            if (!ReceiptContextIsCurrent(scope, context)) { ClearExpiredReceiptDisplay(scope); return; }
            if (!completed.Success) { MarkOutcomeUnknown(completed.Blocker); return; }
            _journal = completed.Journal;
        }
        else
        { MarkOutcomeUnknown(Text("The save is unresolved. Its retained identity can only be recovered by reading its receipt.")); return; }
        _receiptScope = scope;
        _receiptContext = context;
        _outcomeUnknown = false;
        _loadFailed = false; _canRetryRead = false;
        _recordedResult = null; _recordedRefreshFailed = false;
        _status.Text = RecoveryReceiptText(_journal!);
        _receiptStatus.Text = _status.Text;
        NativeTheme.BindColor(_status, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Success);
    }

    private async Task<T> RunReceiptJournalAsync<T>(ReceiptScope scope, CharacterOverviewState context, Func<T> operation)
    {
        if (!ReceiptContextIsCurrent(scope, context))
            throw new InvalidOperationException(Text("The saved runner changed. Reopen Downtime before reviewing."));
        // Finish an admitted local fence even on departure; callers must check
        // the same fresh context again before displaying or clearing anything.
        return await Task.Run(operation);
    }

    private void TryShowRecordedChange(Sr5DowntimeCalendarJournal applying, WorkspaceWizardRequest request,
        WorkspaceWizardResult? result, long appearance)
    {
        try
        {
            if (!IsCurrentAppearanceGeneration(appearance) || !RecordedReceiptSelectionIsCurrent()
                || !ReferenceEquals(_journal, applying) || applying.Phase != Sr5DowntimeCalendarJournalPhase.Applying
                || ReferenceEquals(_recordedResult, result)
                || !ReferenceEquals(result, Coordinator.LastWizardMutationResult)
                || applying.CoreRequest is not { } retained
                || retained.OperationId != request.OperationId || retained.WorkspaceId != request.WorkspaceId
                || !Coordinator.IsRecordedCalendarMutationCurrent(retained, result, _entryOwner, applying.CoreOwnerId))
                return;
            _recordedResult = result;
            _recordedAppearance = appearance;
            _recordedRefreshFailed = false;
            _receiptStatus.Text = Text("Calendar change recorded.");
            _status.Text = Text("Loading updated runner and week…");
            NativeTheme.BindColor(_status, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Muted);
            RefreshEnabledState();
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // Feedback must never interrupt the admitted write or its authoritative rereads.
        }
    }

    // A recorded acknowledgement may arrive while the presenter reloads. Keep
    // the selected phone feedback, but bind it to the admitted activation rather
    // than the reward handoff that the successful Calendar commit expires.
    private bool RecordedReceiptSelectionIsCurrent()
        => _receiptScope is { } scope && ReferenceEquals(_journal, scope.Applying)
            && IsCurrentAppearanceGeneration(scope.Appearance)
            && _entryOwner is { IsValid: true } && _entryOwner == scope.Origin.DisplayOwnerContext
            && _entryOwner == scope.Origin.Session.OwnerContext
            && _entryWorkspaceId == scope.Origin.WorkspaceId?.Value
            && Coordinator.CaptureAfterRunRewardBinding(_ownerId).ActivationGeneration == scope.Activation;

    private bool HasRecordedChange()
        => _recordedResult is not null && IsCurrentAppearanceGeneration(_recordedAppearance) && RecordedReceiptSelectionIsCurrent()
            && _journal is { Phase: Sr5DowntimeCalendarJournalPhase.Applying, CoreRequest: { } request } journal
            && Coordinator.IsRecordedCalendarMutationCurrent(request, _recordedResult, _entryOwner, journal.CoreOwnerId);

    private void ClearExpiredReceiptDisplay(ReceiptScope scope)
    {
        ClearRecoveryDisplay();
        // Clearing the view does not start a read. A still-visible, expired
        // selection must offer a way out instead of spinning indefinitely.
        // A later appearance owns its own load and the retained journal.
        if (IsCurrentAppearanceGeneration(scope.Appearance))
        {
            _entryExpired = true;
            RefreshEnabledState();
        }
    }

    private void ClearOrRetainRecordedChange(ReceiptScope scope)
    {
        // A refresh error can block full receipt recovery while the original
        // owner/activation still holds an exact recorded acknowledgement.
        if (HasRecordedChange()) ShowRecordedRefreshFailure();
        else ClearExpiredReceiptDisplay(scope);
    }

    private void ShowRecordedRefreshFailure()
    {
        _recordedRefreshFailed = true;
        _loadFailed = true;
        _canRetryRead = false;
        _outcomeUnknown = false;
        _session = null;
        _receiptStatus.Text = Text("Calendar change recorded.");
        _status.Text = Text("Updated runner and week could not be loaded. Reopen Downtime to read the saved result.");
        NativeTheme.BindColor(_status, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Danger);
        RefreshEnabledState();
    }

    private bool VerifiedReceiptIsCurrent()
        => _receiptScope is { } scope && _receiptContext is { } context
            && ReceiptContextIsCurrent(scope, context) && LoadedBindingMatches()
            && _journal is { Phase: Sr5DowntimeCalendarJournalPhase.Applied } applied
            && applied.IsExact() && applied.CoreRequest == scope.Applying.CoreRequest
            && (applied.CommittedReceipt is not null
                ? Sr5WizardReceiptRecovery.Matches(applied.CommittedReceipt, applied.CoreRequest,
                    applied.CoreOwnerId, context.WorkspaceId!.Value, context.ContentRevision)
                : applied.Receipt is { } receipt && receipt.AppliedWorkspaceRevision == context.ContentRevision
                    && receipt.SourceDigestAfter == _load!.Binding!.SourceDigest
                    && receipt.ContentDigestAfter == _load.Binding.ContentDigest);

    private Task DiscardStaleReviewAsync() => DiscardReviewAsync(staleOnly: true);

    private Task EditReviewAsync() => DiscardReviewAsync(staleOnly: false);

    private Task DiscardReviewAsync(bool staleOnly)
        => RunCalendarOperationAsync(appearance => DiscardReviewCurrentAsync(staleOnly, appearance));

    private async Task DiscardReviewCurrentAsync(bool staleOnly, long appearance)
    {
        if (!IsCurrentAppearanceGeneration(appearance) || !_loaded || _loading || _loadFailed
            || _reviewCheckpointing) return;
        RequireCurrentEntry(CancellationToken.None);
        if (_load is not { IsReady: true } || !CurrentBindingMatches())
            throw new InvalidOperationException(Text("The saved runner changed. Reopen Downtime before reviewing."));
        string blocker = string.Empty;
        if (_staleReview != staleOnly || _outcomeUnknown
            || _journal is not { Phase: Sr5DowntimeCalendarJournalPhase.Review } review)
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(blocker)
                ? Text("Only an exact unapplied Downtime Calendar review can be discarded.") : blocker);
        var context = Coordinator.State;
        long activation = Coordinator.CaptureAfterRunRewardBinding(_ownerId).ActivationGeneration;
        var draft = staleOnly ? null : new EditDraft(review.Review.Preview, context, activation, _load);
        // Keep the result of the durable removal even when its appearance departs.
        // A failed/uncertain fence never authorizes resurrecting an editable draft.
        if (!IsCurrentCalendarScreen(appearance)) return;
        var removed = await Task.Run(() =>
        {
            if (!IsCurrentAppearanceGeneration(appearance) || !CurrentBindingMatches()
                || !Coordinator.IsWizardReceiptSelectionCurrent(context, activation))
                throw new InvalidOperationException(Text("The saved runner changed. Reopen Downtime before reviewing."));
            bool success = _journalStore.TryDiscardUnappliedReview(review, out string failure);
            return (Success: success, Blocker: failure);
        });
        if (!removed.Success) throw new InvalidOperationException(removed.Blocker);
        _editDraft = draft;
        if (!IsCurrentCalendarScreen(appearance) || !CurrentBindingMatches()
            || !Coordinator.IsWizardReceiptSelectionCurrent(context, activation))
        { _loaded = false; return; }
        _journal = null;
        _staleReview = false;
        if (!staleOnly) RestoreForm(review.Review.Preview);
        _editDraft = null;
        _session = new Sr5DowntimeCalendarDesktopSession();
        _session.Bind(_load.Binding!, _load.Editor!);
        _status.Text = Text("Preview discarded. Choose your new calendar change.");
        NativeTheme.BindColor(_status, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Muted);
    }

    private async Task ClearAppliedAsync()
    {
        long appearance = CaptureAppearanceGeneration();
        if (!IsCurrentAppearanceGeneration(appearance) || !_loaded || _loading || _loadFailed
            || _reviewCheckpointing) return;
        if (_checkJournalDigest is not null || !await _loadGate.WaitAsync(0)) return;
        try
        {
            if (!IsCurrentAppearanceGeneration(appearance)) return;
            bool receiptCurrent = VerifiedReceiptIsCurrent();
            if (_journal is not { Phase: Sr5DowntimeCalendarJournalPhase.Applied } applied
                || !(receiptCurrent || CurrentBindingMatches()) || _outcomeUnknown)
                throw new InvalidOperationException(Text("Only an exact Applied Calendar receipt can be cleared."));
            // Clearing and rebuilding the edit session are one load operation.
            // A successor appearance must wait, then reload if this one departed.
            _loaded = false;
            _loading = true;
            _session = null;
            RefreshEnabledState();
            (bool Success, string Blocker) Remove()
            {
                if (!IsCurrentAppearanceGeneration(appearance)
                    || !(receiptCurrent ? VerifiedReceiptIsCurrent() : CurrentBindingMatches()))
                    throw new InvalidOperationException(Text("Only an exact Applied Calendar receipt can be cleared."));
                bool success = _journalStore.TryClearResolved(applied, out string failure);
                return (success, failure);
            }
            var scope = _receiptScope;
            var context = _receiptContext;
            var removed = receiptCurrent
                ? await RunReceiptJournalAsync(scope!, context!, Remove)
                : await RunJournalAsync(Remove);
            if (receiptCurrent && !ReceiptContextIsCurrent(scope!, context!)) { ClearRecoveryDisplay(); return; }
            if (!removed.Success) throw new InvalidOperationException(removed.Blocker);
            _journal = null;
            _receiptScope = null; _receiptContext = null;
            _receiptStatus.Text = string.Empty;
            if (!EntryIsCurrent() || !IsCurrentAppearanceGeneration(appearance)) { ClearRecoveryDisplay(); return; }
            await LoadCalendarAsync(CancellationToken.None, readOnly: true, loadTrainingPlans: !_trainingLoaded);
            if (!IsCurrentAppearanceGeneration(appearance) || !_loaded || _loadFailed
                || _session is null || !CurrentBindingMatches()) return;
            _status.Text = Text("Choose your next calendar change.");
            NativeTheme.BindColor(_status, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Muted);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            if (IsCurrentAppearanceGeneration(appearance))
            {
                _loaded = true;
                await ShowLoadFailureAsync();
            }
            else ClearRecoveryDisplay();
            throw;
        }
        finally
        {
            _loading = false;
            if (!IsCurrentAppearanceGeneration(appearance)) _loaded = false;
            _loadGate.Release();
            if (IsCurrentAppearanceGeneration(appearance)) RefreshEnabledState();
        }
    }

    private void MarkOutcomeUnknown(string message)
    {
        if (HasRecordedChange()) { ShowRecordedRefreshFailure(); return; }
        _outcomeUnknown = true;
        _status.Text = Format("{0} The retained journal remains locked.", message);
        _receiptStatus.Text = string.Empty;
        _outcomeUnknownStatus.Text = _status.Text;
        NativeTheme.BindColor(_status, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Danger);
    }

    private void RefreshEnabledState()
    {
        RefreshTrainingState();
        if (_trainingCard is not null) _trainingCard.IsEnabled = !_reviewCheckpointing;
        bool entryCurrent = EntryIsCurrent();
        bool recorded = HasRecordedChange();
        bool receiptCurrent = VerifiedReceiptIsCurrent();
        _lifestyles.IsEnabled = CanOpenLifestyles();
        bool loading = entryCurrent && !_loadFailed && (_loading || !_loaded);
        bool saving = (entryCurrent || recorded) && !_loadFailed && !_outcomeUnknown
            && _journal?.Phase == Sr5DowntimeCalendarJournalPhase.Applying;
        bool checkpointing = entryCurrent && _reviewCheckpointing;
        // A late read can leave a valid binding after departure. Only a live,
        // completed appearance may offer writes; re-entry performs its own load.
        bool current = IsCurrentAppearanceGeneration(CaptureAppearanceGeneration())
            && _loaded && !_loading && !_loadFailed && entryCurrent
            && _load is { IsReady: true } && !_outcomeUnknown && CurrentBindingMatches();
        _retryLoad.IsVisible = _loadFailed && _canRetryRead && entryCurrent;
        _retryLoad.IsEnabled = _retryLoad.IsVisible && !_loading;
        if (!entryCurrent && !receiptCurrent && !recorded)
        {
            _status.Text = Text("The saved runner changed. Reopen Downtime before reviewing.");
            NativeTheme.BindColor(_status, global::Microsoft.Maui.Controls.Label.TextColorProperty, NativeTheme.Danger);
        }
        bool ready = current && !_staleReview && !_reviewCheckpointing;
        bool review = _journal?.Phase == Sr5DowntimeCalendarJournalPhase.Review;
        _lifestyles.IsVisible = _checkJournalDigest is null && _journal is null;
        bool applying = _journal?.Phase == Sr5DowntimeCalendarJournalPhase.Applying;
        bool applied = (current || receiptCurrent) && _journal?.Phase == Sr5DowntimeCalendarJournalPhase.Applied;
        _leave.IsVisible = loading || _loadFailed || !entryCurrent || _outcomeUnknown
            || (applied && Navigation.NavigationStack.Count > 1);
        bool editing = _checkJournalDigest is null && ready && !review && !applying && !applied;
        _bindingCard.IsVisible = entryCurrent && !loading && !_loadFailed && !string.IsNullOrWhiteSpace(_binding.Text);
        _discardReview.IsVisible = _staleReview && review && !_outcomeUnknown;
        _discardReview.IsEnabled = _discardReview.IsVisible && current && _entryStillCurrent?.Invoke() != false;
        bool targetRequired = _operation.SelectedIndex is 1 or 2;
        _form.IsVisible = _checkJournalDigest is null && current && !review && !applying && !applied;
        _form.IsEnabled = editing;
        _operation.IsEnabled = editing;
        _weekPicker.IsVisible = targetRequired;
        _weekField.IsVisible = targetRequired;
        _emptyWeeks.IsVisible = targetRequired && (_load?.Editor?.Weeks.Count ?? 0) == 0;
        _year.IsVisible = _operation.SelectedIndex == 0 && (_load?.Editor?.Weeks.Count ?? 0) == 0;
        _week.IsVisible = _year.IsVisible;
        _firstWeekFields.IsVisible = _year.IsVisible;
        _notes.IsVisible = _operation.SelectedIndex == 1; _notesColor.IsVisible = _notes.IsVisible;
        _notesFields.IsVisible = _notes.IsVisible;
        _year.IsEnabled = _week.IsEnabled = _notes.IsEnabled = _notesColor.IsEnabled = editing;
        _weekPicker.IsEnabled = editing && targetRequired;
        _review.IsVisible = _form.IsVisible;
        _review.IsEnabled = editing && _session is not null && !(_trainingReading && _trainingAuthorityStale)
            && _pendingTrainingButton is null && (!targetRequired || SelectedWeek() is not null);
        Sr5DowntimeCalendarPreview? preview = review ? _journal!.Review.Preview : _session?.State.Preview;
        _preview.Text = preview is null ? string.Empty : PreviewText(preview);
        _previewCard.IsVisible = current && review && !_staleReview && preview is not null;
        _editReview.IsVisible = _previewCard.IsVisible;
        _editReview.IsEnabled = _editReview.IsVisible && ready;
        _apply.IsVisible = _previewCard.IsVisible;
        _apply.IsEnabled = ready && _apply.IsVisible && Equals(preview, _session?.State.Preview);
        SemanticProperties.SetDescription(_loadProgress, Text(recorded && !_recordedRefreshFailed
            ? "Loading updated runner and week…" : saving ? "Saving calendar change…"
            : checkpointing ? "Preparing calendar preview…" : "Loading calendar…"));
        _loadProgress.IsVisible = loading || saving || checkpointing;
        _loadProgress.IsRunning = _loadProgress.IsVisible;
        _clear.IsVisible = applied && _checkJournalDigest is null; _clear.IsEnabled = _clear.IsVisible;
        _outcomeUnknownStatus.IsVisible = _outcomeUnknown;
        _receiptStatus.IsVisible = applied || recorded;
        // A later edit can change the calendar, and a deletion removes its row.
        // Only the verified receipt identifies the week this operation affected.
        _receiptWeek.Text = applied ? ReceiptWeekText(_journal!.Review.Preview) : string.Empty;
        _receiptWeek.IsVisible = !string.IsNullOrEmpty(_receiptWeek.Text);
        _outcomeUnknownCard.IsVisible = _outcomeUnknownStatus.IsVisible && !_loadFailed && entryCurrent;
        _receiptCard.IsVisible = applied || recorded;
        _statusCard.IsVisible = !applied && !_outcomeUnknownCard.IsVisible && !string.IsNullOrWhiteSpace(_status.Text)
            && (_loadFailed || !entryCurrent || current || _journal?.Phase != Sr5DowntimeCalendarJournalPhase.Applied);
    }

    private bool CurrentBindingMatches()
        => EntryIsCurrent() && LoadedBindingMatches();

    private bool LoadedBindingMatches()
        => _entryOwner is { IsValid: true } && _entryOwner == Coordinator.State.DisplayOwnerContext
            && _load?.Binding is { } binding
            && Coordinator.State.DisplayOwnerContext == _loadOwner
            && Coordinator.State.WorkspaceId is { } workspaceId
            && string.Equals(binding.WorkspaceId, workspaceId.Value, StringComparison.Ordinal)
            && binding.WorkspaceRevision == Coordinator.State.ContentRevision
            && binding.SavedRevision == Coordinator.State.SavedRevision
            && !Coordinator.State.IsDirty
            && Coordinator.State.Error is null;

    private static int ReadInt(string? value)
        => int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) ? parsed : 0;
}
