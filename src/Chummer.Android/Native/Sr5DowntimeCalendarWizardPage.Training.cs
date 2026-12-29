using System.Globalization;
using Chummer.Presentation.Overview;
using Microsoft.Maui.Storage;
using static Chummer.Android.Native.Sr5CareerFlowStrings;

namespace Chummer.Android.Native;

public partial class Sr5DowntimeCalendarWizardPage
{
    private Sr5DowntimeTrainingStore? _trainingStore;
    private IReadOnlyList<Sr5DowntimeTrainingPlan> _trainingPlans = [];
    private Sr5DowntimeTrainingPlan? _trainingReview;
    private Border _trainingCard = null!;
    private VerticalStackLayout _trainingForm = null!;
    private VerticalStackLayout _trainingCompletions = null!;
    private Sr5DowntimeTrainingPlan[] _trainingCompletionInputs = [];
    private Sr5CareerWizardBinding? _trainingCompletionBinding;
    private CultureInfo? _trainingCompletionCulture;
    private long _trainingCompletionAppearance;
    private Picker _trainingSubject = null!;
    private Entry _trainingGoal = null!, _trainingStart = null!, _trainingEnd = null!, _trainingAuthority = null!;
    private Label _trainingSummary = null!, _trainingPreview = null!, _trainingStatus = null!;
    private Button _trainingReviewButton = null!, _trainingSave = null!, _trainingCancel = null!;
    private Button _trainingRetryRead = null!;
    private readonly ActivityIndicator _trainingProgress = new() { AutomationId = "sr5-training-action-progress" };
    private Button? _pendingTrainingButton;
    private bool _trainingLoaded;
    private bool _trainingRefreshPending;
    private bool _trainingReading;
    private bool _trainingAuthorityStale;
    private string? _trainingError;

    private View CreateTrainingSection()
    {
        var section = new VerticalStackLayout { Spacing = 12, AutomationId = "sr5-downtime-training" };
        section.Add(NativeTheme.Title(Text("Training plans")));
        section.Add(NativeTheme.Body(WizardStrings.Get("Downtime.Training.Intro",
            "Enter dates agreed with your GM or based on a rule reference. Planning does not advance game time, spend Karma or raise ratings. Plans stay on this device for this runner and account, outside exports and sync."), NativeTheme.Muted));
        section.Add(NativeTheme.Body(Text(Sr5DowntimeTrainingPlan.CompletionBlocker), NativeTheme.Muted));
        _trainingSummary = NativeTheme.Body(string.Empty);
        _trainingSummary.AutomationId = "sr5-training-saved";
        section.Add(_trainingSummary);
        _trainingCompletions = new VerticalStackLayout { Spacing = 8 };
        section.Add(_trainingCompletions);
        _trainingForm = new VerticalStackLayout { Spacing = 10 };
        _trainingSubject = NativeTheme.WithColors(new Picker
        {
            AutomationId = "sr5-training-subject", Title = Text("Training subject"), MinimumHeightRequest = InputMinimumHeight,
            ItemsSource = new[] { Text("Attribute"), Text("Active skill"), Text("Knowledge or language"), Text("Skill group"), Text("Other training") },
            SelectedIndex = 0, BackgroundColor = NativeTheme.Surface, TextColor = NativeTheme.Text
        }, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty, global::Microsoft.Maui.Controls.Picker.TextColorProperty);
        _trainingForm.Add(Field("Training subject", _trainingSubject));
        _trainingGoal = TrainingEntry("goal", "Training goal (manually named)", 256);
        // Keep the entire pasted date for exact ISO validation before review.
        _trainingStart = TrainingEntry("start", "Starts on (YYYY-MM-DD, game date)");
        _trainingEnd = TrainingEntry("end", "Ends before (YYYY-MM-DD, game date)");
        _trainingAuthority = TrainingEntry("authority", "Scheduling authority (GM agreement or rule reference)", 1024);
        section.Add(_trainingForm);
        _trainingReviewButton = TrainingButton("review", Text("Review training plan"), ReviewTrainingAsync);
        section.Add(_trainingReviewButton);
        _trainingPreview = NativeTheme.Body(string.Empty);
        _trainingPreview.AutomationId = "sr5-training-preview";
        section.Add(_trainingPreview);
        section.Add(_trainingProgress);
        _trainingSave = TrainingButton("save", Text("Confirm and save training plan"), SaveTrainingAsync);
        _trainingCancel = TrainingButton("cancel", Text("Cancel training review"), CancelTrainingAsync);
        section.Add(_trainingSave);
        section.Add(_trainingCancel);
        _trainingStatus = NativeTheme.Body(string.Empty, NativeTheme.Muted);
        _trainingStatus.AutomationId = "sr5-training-status";
        section.Add(_trainingStatus);
        _trainingRetryRead = NativeTheme.SecondaryButton(Text("Reload training plans"));
        _trainingRetryRead.AutomationId = "sr5-training-retry-read";
        _trainingRetryRead.Clicked += async (_, _) => await RetryTrainingReadAsync();
        section.Add(_trainingRetryRead);
        _trainingCard = NativeTheme.Card(section);
        _trainingCard.AutomationId = "sr5-downtime-training-card";
        return _trainingCard;
    }

    private Entry TrainingEntry(string id, string label, int length = int.MaxValue)
    {
        var entry = NativeTheme.WithColors(new Entry
        {
            AutomationId = "sr5-training-" + id, Placeholder = Text(label), MaxLength = length,
            MinimumHeightRequest = InputMinimumHeight, BackgroundColor = NativeTheme.Surface, TextColor = NativeTheme.Text
        }, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty, global::Microsoft.Maui.Controls.Entry.TextColorProperty);
        SemanticProperties.SetDescription(entry, Text(label));
        _trainingForm.Add(Field(label, entry));
        return entry;
    }

    private bool TrainingActionIsCurrent(Button button, long appearance)
    {
        // Standalone pages can exercise non-navigation actions before their first appearance.
        // Once issued by a navigation host, a tap must still belong to its active appearance.
        if ((appearance != 0 || Navigation.NavigationStack.Count != 0)
                && !IsCurrentAppearanceGeneration(appearance)
            || Navigation.ModalStack.Count != 0
            || (Navigation.NavigationStack.LastOrDefault() is { } current && !ReferenceEquals(current, this)))
            return false;
        for (Element? element = button; element is not null; element = element.Parent)
        {
            if (element is VisualElement view && (!view.IsVisible || !view.IsEnabled)) return false;
            if (ReferenceEquals(element, this)) return true;
        }
        return false;
    }

    private Button TrainingButton(string id, string label, Func<Task> action, long? issuedAppearance = null)
    {
        var button = NativeTheme.PrimaryButton(label);
        button.AutomationId = "sr5-training-" + id;
        button.Clicked += async (_, _) =>
        {
            long appearance = issuedAppearance ?? CaptureAppearanceGeneration();
            if (!TrainingActionIsCurrent(button, appearance)) return;
            await RunAsync(async () =>
            {
                if (!TrainingActionIsCurrent(button, appearance)) return;
                try { await action(); }
                catch (Exception error) when (error is not OutOfMemoryException)
                {
                    // A failed durable write may already have landed. Only a subsequent read may
                    // resolve it; never create a replacement operation or silently discard history.
                    _trainingError = Text("Reload your training plans to check what was saved.");
                    _trainingLoaded = false;
                }
                finally
                {
                    if (ReferenceEquals(button, _pendingTrainingButton))
                    {
                        _pendingTrainingButton = null;
                        button.Text = label;
                    }
                    RefreshTrainingState();
                }
            });
        };
        return button;
    }

    private void ShowTrainingPlans(IReadOnlyList<Sr5DowntimeTrainingPlan> plans)
    {
        _trainingReview = plans.SingleOrDefault(p => p.Phase == Sr5TrainingPlanPhase.Review);
        _trainingPlans = plans;
        _trainingError = null;
        _trainingAuthorityStale = false;
        _trainingLoaded = true;
    }

    private Task<(Sr5DowntimeTrainingStore Store, IReadOnlyList<Sr5DowntimeTrainingPlan> Plans)> ReadTrainingPlansAsync(
        string owner, string workspace, CancellationToken cancellationToken)
    {
        var existing = _trainingStore;
        return RunJournalAsync(() =>
        {
            var store = existing ?? Sr5DowntimeTrainingStore.CreateDefault(FileSystem.Current.AppDataDirectory);
            return (store, store.Read(owner, workspace));
        }, cancellationToken);
    }

    private async Task LoadTrainingPlansAsync(CancellationToken cancellationToken)
    {
        _trainingLoaded = false;
        _trainingReview = null;
        _trainingPlans = [];
        _trainingError = null;
        RequireCurrentEntry(cancellationToken);
        var owner = _entryOwner!.Value.Owner.NormalizedValue;
        var workspace = _entryWorkspaceId!;
        long appearance = CaptureAppearanceGeneration();
        var context = Coordinator.State;
        try
        {
            var loaded = await ReadTrainingPlansAsync(owner, workspace, cancellationToken);
            _trainingStore = loaded.Store;
            ShowTrainingPlans(loaded.Plans);
        }
        catch (Exception error) when (error is not OutOfMemoryException && !cancellationToken.IsCancellationRequested
            && IsCurrentAppearanceGeneration(appearance) && EntryIsCurrent() && Coordinator.IsWizardRecoveryContextCurrent(context))
        {
            TrainingReadUnavailable(bindingChanged: !CurrentBindingMatches());
        }
    }

    private async Task<bool> UpdateTrainingPlansAsync(
        Func<Sr5DowntimeTrainingStore, string, Sr5CareerWizardBinding, Sr5DowntimeTrainingPlan> change)
    {
        if (!CurrentBindingMatches() || !_trainingLoaded || _trainingReading || _loading
            || _journal is not null || _outcomeUnknown || _trainingStore is not { } store) return false;
        var binding = _load!.Binding!;
        var owner = _entryOwner!.Value.Owner.NormalizedValue;
        var context = Coordinator.State;
        long appearance = CaptureAppearanceGeneration();
        // Keep the original owner, runner and reviewed input for the whole disk operation.
        // Once admitted, a write must finish its readback even if the page closes.
        var plans = await RunJournalAsync(() =>
        {
            if (!IsCurrentAppearanceGeneration(appearance) || !Coordinator.IsWizardRecoveryContextCurrent(context))
                throw new InvalidOperationException("Training selection changed.");
            var saved = change(store, owner, binding);
            var observed = store.Read(owner, binding.WorkspaceId);
            if (!observed.Any(plan => plan.OperationId == saved.OperationId && plan.Digest == saved.Digest))
                throw new IOException("Training operation changed during readback.");
            return observed;
        });
        if (!CurrentBindingMatches() || _load?.Binding != binding)
        {
            TrainingReadUnavailable(bindingChanged: true);
            return false;
        }
        ShowTrainingPlans(plans);
        return true;
    }

    private async Task RetryTrainingReadAsync()
    {
        // A stale runner can still ask why reload is blocked. CanRetryReadAsync
        // rejects the retained calendar action before any plan read or write.
        if (_journal is not null && !_trainingAuthorityStale) return;
        long appearance = CaptureAppearanceGeneration();
        if (_trainingReading || _pendingTrainingButton is not null || _loading
            || !EntryIsCurrent() || !IsCurrentAppearanceGeneration(appearance)
            || (_trainingLoaded && !_trainingAuthorityStale && CurrentBindingMatches())
            || !await _loadGate.WaitAsync(0)) return;
        string owner = _entryOwner!.Value.Owner.NormalizedValue;
        string workspace = _entryWorkspaceId!;
        bool EntryIsStillCurrent() => IsCurrentAppearanceGeneration(appearance) && EntryIsCurrent();
        _trainingReading = true;
        _trainingLoaded = false;
        _trainingError = null;
        try
        {
            RefreshTrainingState();
            if (_trainingAuthorityStale || !CurrentBindingMatches())
            {
                // Use the normal read-only Calendar path for this entry. It refuses
                // retained/unknown calendar work; training retry must never recover it.
                _trainingAuthorityStale = true;
                bool canReload = await CanRetryReadAsync();
                if (!EntryIsStillCurrent()) return;
                if (!canReload)
                {
                    _trainingError = Text("A retained calendar action needs recovery. Reopen Downtime to check its status.");
                    return;
                }
                await LoadCalendarAsync(CancellationToken.None, readOnly: true, loadTrainingPlans: false);
                if (!EntryIsStillCurrent()) return;
                if (_loadFailed || !CurrentBindingMatches())
                {
                    _trainingError = _retainedReadBlocked || _journal is not null || _outcomeUnknown
                        ? _status.Text : Text("Your saved training plans could not be loaded.");
                    return;
                }
                _trainingAuthorityStale = false;
            }
            var binding = _load!.Binding;
            bool BindingIsStillCurrent() => CurrentBindingMatches() && _load?.Binding == binding;
            var fresh = await _authority.LoadAsync();
            if (!EntryIsStillCurrent()) return;
            if (!BindingIsStillCurrent() || (fresh.IsReady && fresh.Binding != binding))
            {
                TrainingReadUnavailable(bindingChanged: true);
                return;
            }
            if (!fresh.IsReady)
            {
                TrainingReadUnavailable(bindingChanged: false);
                return;
            }
            // A previous write may have landed. Retry only the original owner's read.
            var loaded = await ReadTrainingPlansAsync(owner, workspace, CancellationToken.None);
            if (!EntryIsStillCurrent()) return;
            if (!BindingIsStillCurrent())
            {
                TrainingReadUnavailable(bindingChanged: true);
                return;
            }
            _trainingStore = loaded.Store;
            ShowTrainingPlans(loaded.Plans);
            _trainingStatus.Text = Text("Training plans loaded.");
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // Keep the original ledger and inputs. A corrupt read must never become an empty save.
            if (EntryIsStillCurrent()) TrainingReadUnavailable(bindingChanged: !CurrentBindingMatches());
        }
        finally
        {
            _trainingReading = false;
            _loadGate.Release();
            // Release the shared Calendar review guard as well as training read availability,
            // even if a successor appearance is already visible.
            // Results above still require the original appearance, entry and binding.
            RefreshEnabledState();
        }
    }

    private void TrainingReadUnavailable(bool bindingChanged)
    {
        _trainingLoaded = false;
        _trainingAuthorityStale |= bindingChanged;
        _trainingError = bindingChanged
            ? Text("The saved runner changed. Reload training plans before reviewing training.")
            : Text("Your saved training plans could not be loaded.");
    }

    private async Task<bool> RequireFreshTrainingBindingAsync(Button action, string progressText)
    {
        RequireCurrentEntry(CancellationToken.None);
        if (!CurrentBindingMatches() || !_trainingLoaded || _trainingReading || _loading || _loadFailed
            || _outcomeUnknown || _journal is not null || _retainedReadBlocked) return false;
        long appearance = CaptureAppearanceGeneration();
        var original = _load!.Binding;
        _pendingTrainingButton = action;
        action.Text = Text(progressText);
        _trainingStatus.Text = string.Empty;
        RefreshTrainingState();
        var fresh = await _authority.LoadAsync();
        if (!IsCurrentAppearanceGeneration(appearance) || !EntryIsCurrent()) return false;
        if (!CurrentBindingMatches() || (fresh.IsReady && fresh.Binding != original))
        {
            TrainingReadUnavailable(bindingChanged: true);
            return false;
        }
        if (!fresh.IsReady)
        {
            TrainingReadUnavailable(bindingChanged: false);
            return false;
        }
        return true;
    }

    private async Task ReviewTrainingAsync()
    {
        if (_trainingReview is not null || !CurrentBindingMatches()) return;
        var goal = _trainingGoal.Text;
        var authority = _trainingAuthority.Text;
        int subject = _trainingSubject.SelectedIndex;
        if (!DateOnly.TryParseExact(_trainingStart.Text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var start)
            || !DateOnly.TryParseExact(_trainingEnd.Text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var end))
        {
            _trainingStatus.Text = Text("Enter each complete game date exactly as YYYY-MM-DD (for example 2080-04-05). Correct the full value before reviewing.");
            return;
        }
        if (end <= start || start.Year < Chummer.Contracts.Characters.CharacterCareerCalendarRules.FirstWeekMinimumYear
            || end.Year > Chummer.Contracts.Characters.CharacterCareerCalendarRules.FirstWeekMaximumYear
            || string.IsNullOrWhiteSpace(goal) || string.IsNullOrWhiteSpace(authority)
            || subject is < 0 or > 4)
        {
            _trainingStatus.Text = Text("Enter a goal, scheduling authority and valid game dates, with the end after the start.");
            return;
        }
        if (!await RequireFreshTrainingBindingAsync(_trainingReviewButton, "Checking training plan…")) return;
        if (!await UpdateTrainingPlansAsync((store, owner, binding) =>
            store.Review(owner, binding, (Sr5TrainingSubject)subject, goal, start, end, authority))) return;
        _trainingStatus.Text = Text("Review the complete plan. Confirm saves it; Cancel discards this review without scheduling training.");
    }

    private async Task SaveTrainingAsync()
    {
        var review = _trainingReview;
        if (review is null) return;
        if (review.Binding != _load?.Binding)
        {
            _trainingStatus.Text = Text("The saved runner changed. Cancel this review and review a new plan.");
            return;
        }
        if (!await RequireFreshTrainingBindingAsync(_trainingSave, "Saving training plan…")) return;
        if (!await UpdateTrainingPlansAsync((store, owner, binding) => store.Confirm(review, owner, binding))) return;
        _trainingStatus.Text = Text("Training plan saved on this device. Karma, ratings and game time are unchanged.");
        _trainingGoal.Text = _trainingStart.Text = _trainingEnd.Text = _trainingAuthority.Text = string.Empty;
    }

    private async Task CancelTrainingAsync()
    {
        RequireCurrentEntry(CancellationToken.None);
        if (_trainingReview is not { } review || !_trainingLoaded || _pendingTrainingButton is not null) return;
        _pendingTrainingButton = _trainingCancel;
        RefreshTrainingState();
        if (!await UpdateTrainingPlansAsync((store, owner, binding) => store.Cancel(review, owner, binding.WorkspaceId))) return;
        _trainingStatus.Text = Text("Training review cancelled. No training was scheduled.");
    }

    // The local schedule stays Planned even after its linked Career purchase is saved.
    private static bool HasTrainingReceipt(Sr5DowntimeTrainingPlan plan) =>
        plan.Advancement?.Receipt is not null || plan.AttributeAdvancement?.Receipt is not null
        || plan.SkillGroupAdvancement?.Receipt is not null || plan.KnowledgeAdvancement?.Receipt is not null;

    private static bool HasTrainingAdvancement(Sr5DowntimeTrainingPlan plan) =>
        plan.Advancement is not null || plan.AttributeAdvancement is not null
        || plan.SkillGroupAdvancement is not null || plan.KnowledgeAdvancement is not null;

    private static string TrainingAction(Sr5DowntimeTrainingPlan plan)
    {
        if (HasTrainingReceipt(plan)) return Format("View saved advancement for {0}", plan.Goal);
        if (HasTrainingAdvancement(plan)) return Format("Review original advancement for {0}", plan.Goal);

        return Format(plan.Subject switch
        {
            Sr5TrainingSubject.Attribute => "Choose an attribute for {0}",
            Sr5TrainingSubject.SkillGroup => "Choose a skill group for {0}",
            Sr5TrainingSubject.KnowledgeOrLanguage => "Choose a knowledge skill or language for {0}",
            _ => "Choose an active skill for {0}"
        }, plan.Goal);
    }

    private static string TrainingText(Sr5DowntimeTrainingPlan plan) =>
        Format("{0}: {1}\n{2} to {3} (end exclusive); {4} scheduled days\nManual scheduling authority: {5}\nStatus: {6}\n{7}",
            Text(plan.Subject switch { Sr5TrainingSubject.ActiveSkill => "Active skill", Sr5TrainingSubject.KnowledgeOrLanguage => "Knowledge or language",
                Sr5TrainingSubject.SkillGroup => "Skill group", Sr5TrainingSubject.Other => "Other training", _ => "Attribute" }),
            plan.Goal, plan.StartsOn.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), plan.EndsBefore.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            plan.EndsBefore.DayNumber - plan.StartsOn.DayNumber, plan.SchedulingAuthority,
            Text(HasTrainingReceipt(plan) ? "Advancement saved"
                : HasTrainingAdvancement(plan) ? "Review advancement"
                : plan.Phase == Sr5TrainingPlanPhase.Planned ? "Planned" : "Review — not yet scheduled"),
            plan.SkillGroupAdvancement?.Receipt is { } groupReceipt
                ? Format("Original saved skill-group advancement: {0} → {1}; {2} Karma expense; {3:D}", groupReceipt.GroupRatingBefore, groupReceipt.GroupRatingAfter, groupReceipt.ExpenseAmount, groupReceipt.ExpenseId)
                : plan.KnowledgeAdvancement?.Receipt is { } knowledgeReceipt
                ? Format("Original saved knowledge/language advancement: {0} Karma expense; {1:D}", knowledgeReceipt.ExpenseAmount, knowledgeReceipt.ExpenseId)
                : plan.SkillGroupAdvancement is not null || plan.KnowledgeAdvancement is not null
                ? Text("Original advancement review or outcome needs attention; reopen it, do not start another advancement.")
                : plan.AttributeAdvancement?.Receipt is { } attributeReceipt
                ? Format("Original saved advancement: {0} ({1}); {2} Karma expense; {3:D}", attributeReceipt.Identity.Abbreviation, attributeReceipt.Identity.Kind, attributeReceipt.ExpenseAmount, attributeReceipt.ExpenseId)
                : plan.AttributeAdvancement is not null ? Text("Original attribute advancement review or outcome needs attention; reopen it, do not start another advancement.")
                : plan.Advancement?.Receipt is { } receipt
                ? Format("Saved advancement: {0} {1} → {2}; {3} Karma; original receipt {4:D}", receipt.SkillName, receipt.PreviousRating, receipt.SavedRating, receipt.KarmaCost, receipt.ExpenseId)
                : plan.Advancement is not null ? Text("Advancement review retained — read its original outcome before doing anything else.")
                : Text("Karma: unchanged · Rating: unchanged · No automatic completion"));

    private void RefreshTrainingState()
    {
        if (_trainingCard is null) return;
        bool entry = EntryIsCurrent();
        if (!entry)
        {
            _trainingPlans = [];
            _trainingReview = null;
            _trainingLoaded = false;
            _trainingGoal.Text = _trainingStart.Text = _trainingEnd.Text = _trainingAuthority.Text = string.Empty;
            _trainingStatus.Text = string.Empty;
            _trainingError = null;
            _trainingAuthorityStale = false;
        }
        bool current = entry && !_loading && !_loadFailed && _load is { IsReady: true } && CurrentBindingMatches();
        if (entry && !_loading && !_trainingAuthorityStale && _load is { IsReady: true } && !CurrentBindingMatches())
            TrainingReadUnavailable(bindingChanged: true);
        _trainingCard.IsVisible = entry && !_loading
            && (_trainingAuthorityStale || (_journal is null && _load is { IsReady: true }));
        bool ready = current && !_trainingAuthorityStale && _trainingLoaded && !_outcomeUnknown && _journal is null;
        bool busy = _trainingReading || _pendingTrainingButton is not null;
        bool canAct = ready && !busy;
        bool review = current && !_trainingAuthorityStale && _trainingLoaded && _trainingReview is not null;
        _trainingRetryRead.IsVisible = _trainingCard.IsVisible && (!_trainingLoaded || _trainingAuthorityStale);
        _trainingRetryRead.IsEnabled = _trainingRetryRead.IsVisible && !busy && !_loading;
        _trainingRetryRead.Text = Text(_trainingReading ? "Loading training plans…" : "Reload training plans");
        SemanticProperties.SetDescription(_trainingRetryRead, _trainingRetryRead.Text);
        _trainingForm.IsVisible = ready && !review;
        _trainingForm.IsEnabled = canAct && !review;
        _trainingReviewButton.IsVisible = ready && !review;
        _trainingReviewButton.IsEnabled = canAct && !review;
        _trainingPreview.IsVisible = review;
        _trainingPreview.Text = review ? TrainingText(_trainingReview!) : string.Empty;
        _trainingSave.IsVisible = review;
        _trainingSave.IsEnabled = canAct && review && _trainingReview!.Binding == _load?.Binding;
        _trainingCancel.IsVisible = review;
        _trainingCancel.IsEnabled = canAct;
        _trainingProgress.IsVisible = entry && busy;
        _trainingProgress.IsRunning = _trainingProgress.IsVisible;
        if (_pendingTrainingButton is { } pending) SemanticProperties.SetDescription(_trainingProgress, pending.Text);
        if (_trainingReading) SemanticProperties.SetDescription(_trainingProgress, Text("Loading training plans…"));
        _trainingSummary.Text = !current ? string.Empty : !_trainingLoaded ? Text("Saved training plans have not been loaded.") : _trainingPlans.Any(p => p.Phase == Sr5TrainingPlanPhase.Planned)
            ? string.Join("\n\n", _trainingPlans.Where(p => p.Phase == Sr5TrainingPlanPhase.Planned)
                .OrderBy(p => p.StartsOn).Select(TrainingText)) : Text("No saved training plans for this runner on this device.");
        RefreshTrainingCompletions(current, canAct);
        if (_trainingReading && entry) _trainingStatus.Text = Text("Loading training plans…");
        else if (_trainingError is not null) _trainingStatus.Text = _trainingError;
        else if (review && _trainingReview!.Binding != _load?.Binding)
            _trainingStatus.Text = Text("The saved runner changed. Cancel this review and review a new plan.");
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        ClearTrainingCompletions();
    }

    private void ClearTrainingCompletions()
    {
        _trainingCompletions?.Clear();
        _trainingCompletionInputs = [];
        _trainingCompletionBinding = null;
        _trainingCompletionCulture = null;
        _trainingCompletionAppearance = 0;
    }

    private void RefreshTrainingCompletions(bool current, bool canAct)
    {
        long appearance = CaptureAppearanceGeneration();
        if (!current || !_trainingLoaded || !_trainingCard.IsVisible
            || (appearance != 0 && !IsCurrentAppearanceGeneration(appearance)))
        {
            ClearTrainingCompletions();
            return;
        }

        var binding = _load!.Binding;
        var culture = CultureInfo.CurrentUICulture;
        var plans = _trainingPlans.Where(p => p.Phase == Sr5TrainingPlanPhase.Planned);
        // Reuse only this appearance's exact immutable planned inputs. Do not retain
        // reviews or reuse handlers after a new read, binding or language selection.
        if (_trainingCompletionAppearance == appearance
            && ReferenceEquals(_trainingCompletionBinding, binding)
            && ReferenceEquals(_trainingCompletionCulture, culture)
            && _trainingCompletionInputs.SequenceEqual<Sr5DowntimeTrainingPlan>(plans, ReferenceEqualityComparer.Instance))
        {
            foreach (var button in _trainingCompletions.Children.OfType<Button>()) button.IsEnabled = canAct;
            return;
        }

        ClearTrainingCompletions();
        var inputs = plans.ToArray();
        foreach (var plan in inputs)
        {
            if (plan.Subject == Sr5TrainingSubject.Other)
            {
                _trainingCompletions.Add(NativeTheme.Body(Format("{0}: completion for this target is not connected yet. Keep this plan and use its applicable Career workflow separately.", plan.Goal), NativeTheme.Muted));
                continue;
            }
            var button = TrainingButton("complete-" + plan.OperationId.ToString("D"),
                TrainingAction(plan),
                async () =>
                {
                    if (!IsCurrentAppearanceGeneration(appearance) || Navigation.ModalStack.Count != 0
                        || !ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this)
                        || !CurrentBindingMatches()) return;
                    RequireCurrentEntry(CancellationToken.None);
                    _trainingRefreshPending = true;
                    _returningFromDowntimeAction = true;
                    await Navigation.PushAsync(new Sr5DowntimeTrainingCompletionPage(Coordinator, _trainingStore!, plan));
                }, issuedAppearance: appearance);
            button.IsEnabled = canAct;
            _trainingCompletions.Add(button);
        }
        _trainingCompletionInputs = inputs;
        _trainingCompletionBinding = binding;
        _trainingCompletionCulture = culture;
        _trainingCompletionAppearance = appearance;
    }
}
