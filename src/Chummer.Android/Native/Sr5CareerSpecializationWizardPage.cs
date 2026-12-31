using System.Globalization;
using Chummer.Application.Characters;
using Chummer.Contracts.Characters;
using Chummer.Presentation.Overview;
using static Chummer.Android.Native.Sr5CareerFlowStrings;

namespace Chummer.Android.Native;

/// <summary>Native specialization flow; Core owns preview, commit and original-operation recovery.</summary>
public sealed class Sr5CareerSpecializationWizardPage : NativePageBase
{
    private readonly Sr5CareerSpecializationDurableCoordinator? _authority;
    private readonly Label _status;
    private readonly Label _review;
    private readonly Label _currentSpecializations;
    private readonly Picker _skills;
    private readonly Picker _options;
    private readonly Entry _custom;
    private readonly Button _previewButton;
    private readonly Button _confirm;
    private readonly Button _resolve;
    private readonly Button _exclude;
    private readonly Button _acknowledge;
    private readonly Button _abandon;
    private readonly Button _retryCatalog;
    private readonly VerticalStackLayout _choiceStep;
    private readonly VerticalStackLayout _reviewStep;
    private readonly VerticalStackLayout _receiptStep;
    private readonly ActivityIndicator _loading;
    private CharacterCareerSpecializationCatalog? _catalog;
    private string[] _skillNames = [];
    private CharacterCareerSpecializationCommand? _preview;
    private long _selectionRevision;
    private SpecializationNativeOutcome? _outcome;
    private Sr5CareerSpecializationCheckpoint? _legacy;
    private bool _busy;
    private bool _locked;
    private CancellationTokenSource? _operation;
    private Func<bool>? _catalogRetryContext;
    private bool _navigationObserved;

    private sealed record JournalRead(bool Readable, SpecializationJournalEntry? Saved, string Blocker,
        Sr5CareerSpecializationCheckpoint? Legacy);

    // Kept for source callers during composition. The Presentation editor is not authority.
    public Sr5CareerSpecializationWizardPage(RunnerSessionCoordinator coordinator,
        CareerSkillSpecializationEditorState editor) : this(coordinator) { }

    public Sr5CareerSpecializationWizardPage(RunnerSessionCoordinator coordinator)
        : this(coordinator, coordinator.CreateSpecializationCoordinator()) { }

    internal Sr5CareerSpecializationWizardPage(RunnerSessionCoordinator coordinator,
        Sr5CareerSpecializationDurableCoordinator? authority) : base(coordinator)
    {
        _authority = authority;
        Title = Text("Add specialization");
        AutomationId = Sr5CareerWizardRoutes.SpecializationChoose;
        var body = new VerticalStackLayout { Padding = new Thickness(20, 18, 20, 40), Spacing = 14 };
        body.Add(NativeTheme.Title(Text("Learn a specialization")));
        _status = NativeTheme.Body(string.Empty, NativeTheme.Muted);
        _status.AutomationId = "sr5-career-specialization-recovery";
        body.Add(_status);
        _loading = new ActivityIndicator { AutomationId = "sr5-career-specialization-loading", IsVisible = false };
        body.Add(_loading);
        _choiceStep = new VerticalStackLayout { AutomationId = "sr5-career-specialization-choices", Spacing = 14 };
        _choiceStep.Add(NativeTheme.Body(Text("Choose a skill and specialization, then review the Karma cost before confirming."), NativeTheme.Muted));
        _skills = NativeTheme.WithColors(new Picker { Title = Text("Skill"), AutomationId = "sr5-career-specialization-skill-picker",
            TextColor = NativeTheme.Text, BackgroundColor = NativeTheme.Surface }, global::Microsoft.Maui.Controls.Picker.TextColorProperty, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty);
        _options = NativeTheme.WithColors(new Picker { Title = Text("Specialization"), AutomationId = "sr5-career-specialization-option-picker",
            TextColor = NativeTheme.Text, BackgroundColor = NativeTheme.Surface }, global::Microsoft.Maui.Controls.Picker.TextColorProperty, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty);
        _custom = NativeTheme.TextField("sr5-career-specialization-custom-name", value: null, placeholder: Text("Custom specialization"));
        _skills.SelectedIndexChanged += (_, _) => SelectSkill();
        _options.SelectedIndexChanged += (_, _) => { InvalidatePreview(); Refresh(); };
        _custom.TextChanged += (_, _) => { InvalidatePreview(); Refresh(); };
        _choiceStep.Add(_skills);
        _choiceStep.Add(NativeTheme.Title(Text("Current specializations")));
        _currentSpecializations = NativeTheme.Body(string.Empty, NativeTheme.Text);
        _currentSpecializations.AutomationId = "sr5-career-specialization-current";
        _choiceStep.Add(_currentSpecializations);
        var configure = new VerticalStackLayout { AutomationId = Sr5CareerWizardRoutes.SpecializationConfigure, Spacing = 14 };
        configure.Add(_options); configure.Add(_custom);
        _choiceStep.Add(configure);
        body.Add(_choiceStep);
        _review = NativeTheme.Body(string.Empty, NativeTheme.Text);
        _review.AutomationId = "sr5-career-specialization-review-status";
        body.Add(_review);
        _previewButton = Button(Text("Review cost"), "sr5-career-specialization-quote", PreviewAsync);
        _confirm = Button(Text("Confirm and save"), "sr5-career-specialization-apply", ConfirmAsync,
            Text("Saving specialization…"));
        _resolve = Button(Text("Check result"), "sr5-career-specialization-resolve", ResolveAsync,
            Text("Checking saved purchase…"));
        _exclude = Button(Text("Cancel if not submitted"), "sr5-career-specialization-cancel-unadmitted", ExcludeAsync);
        _acknowledge = Button(Text("Done"), "sr5-career-specialization-receipt-acknowledge", AcknowledgeAsync,
            Text("Closing result…"));
        _abandon = Button(Text("Abandon earlier review"), "sr5-career-specialization-abandon", AbandonAsync);
        _retryCatalog = Button(Text("Try again"),
            "sr5-career-specialization-retry-choices", RetryCatalogAsync, Text("Loading current specializations…"));
        SemanticProperties.SetDescription(_retryCatalog, _retryCatalog.Text);
        // MAUI Element.AutomationId is immutable after its first assignment. Keep
        // the page identity and each step identity on their own stable elements.
        _reviewStep = new VerticalStackLayout { AutomationId = Sr5CareerWizardRoutes.SpecializationReview, IsVisible = false };
        _reviewStep.Add(_confirm);
        _receiptStep = new VerticalStackLayout { AutomationId = Sr5CareerWizardRoutes.SpecializationReceipt, IsVisible = false };
        _receiptStep.Add(_acknowledge);
        body.Add(_previewButton); body.Add(_reviewStep); body.Add(_resolve); body.Add(_exclude);
        body.Add(_receiptStep); body.Add(_abandon);
        body.Add(_retryCatalog);
        Content = new ScrollView { Content = body };
        Refresh();
    }

    private Button Button(string title, string automationId, Func<Func<bool>, CancellationToken, Task> action,
        string? progressText = null)
    {
        var button = NativeTheme.PrimaryButton(title); button.AutomationId = automationId;
        button.Clicked += async (_, _) =>
        {
            long appearance = CaptureAppearanceGeneration();
            // The durable coordinator also invokes this predicate off the UI thread.
            bool Current() => IsCurrentAppearanceGeneration(appearance);
            if (_busy || !IsCurrentPresentation(Current) || _authority?.IsCurrent != true) return;
            await RunAsync(async () =>
            {
                if (_busy || !IsCurrentPresentation(Current) || _authority?.IsCurrent != true) return;
                _busy = true;
                using var operation = new CancellationTokenSource();
                _operation = operation;
                string previousStatus = _status.Text;
                if (progressText is not null) _status.Text = progressText;
                Refresh();
                try { await action(Current, operation.Token); }
                finally
                {
                    if (ReferenceEquals(_operation, operation)) _operation = null;
                    if (Current())
                    {
                        _busy = false;
                        if (IsCurrentPresentation(Current))
                        {
                            // Keep verified outcomes/errors; retire only this action's pending copy.
                            if (progressText is not null && _status.Text == progressText) _status.Text = previousStatus;
                            Refresh();
                        }
                    }
                }
            });
        };
        return button;
    }

    // UI continuations check navigation separately from the thread-safe durable predicate.
    private bool IsCurrentPresentation(Func<bool> current)
    {
        if (!current()) return false;
        var stack = Navigation.NavigationStack;
        // The stack may be empty before presentation. Once attached, a page
        // that loses its stack has been removed and cannot act again.
        if (stack.Count > 0) _navigationObserved = true;
        return Navigation.ModalStack.Count == 0
            && (stack.Count == 0 ? !_navigationObserved : ReferenceEquals(stack[^1], this));
    }

    protected override void OnDisappearing()
    {
        Coordinator.Changed -= OnCurrentViewBindingChanged;
        // Retire this appearance before cancellation can resume an awaited action.
        base.OnDisappearing();
        _operation?.Cancel();
        RetireDisplayedResult();
        ClearCatalog();
        // Clearing an already empty picker need not raise a selection event.
        Refresh();
    }
    protected override async Task PrepareForAppearanceRefreshAsync(CancellationToken token)
    {
        Coordinator.Changed -= OnCurrentViewBindingChanged;
        Coordinator.Changed += OnCurrentViewBindingChanged;
        long appearance = CaptureAppearanceGeneration();
        bool Current() => IsCurrentAppearanceGeneration(appearance);
        if (!IsCurrentPresentation(Current)) return;
        if (_authority is null) { _status.Text = Text("Specialization purchases are unavailable in this build."); return; }
        _busy = true; ClearCatalog(); Refresh();
        try
        {
            var loaded = await ReadJournalAsync(token);
            if (token.IsCancellationRequested || !IsCurrentPresentation(Current) || !_authority.IsCurrent) return;
            if (!RestoreJournalState(loaded)) return;
            if (_locked)
            {
                _status.Text = Text("Checking saved purchase…");
                var outcome = await _authority.ResolveAsync(token, Current);
                if (!token.IsCancellationRequested && IsCurrentPresentation(Current) && _authority.IsCurrent) ShowOutcome(outcome);
                return;
            }
            await ReadCatalogAsync(Current, token);
        }
        finally
        {
            if (IsCurrentAppearanceGeneration(appearance)) { _busy = false; Refresh(); }
        }
    }

    private Task<JournalRead> ReadJournalAsync(CancellationToken token) => Task.Run(() =>
    {
        bool readable = _authority!.Journal.TryRead(out var saved, out var blocker);
        Sr5CareerSpecializationCheckpoint? legacy = null;
        if (!readable) _authority.Journal.TryReadLegacy(out legacy);
        return new JournalRead(readable, saved, blocker, legacy);
    }, token);

    private bool RestoreJournalState(JournalRead loaded)
    {
        _legacy = loaded.Legacy;
        _locked = !loaded.Readable || loaded.Saved is { Phase: not SpecializationJournalPhase.Acknowledged };
        if (loaded.Readable) return true;
        _status.Text = _legacy is { Version: > 1 } || _legacy?.Phase is Sr5CareerCheckpointPhase.Applying or Sr5CareerCheckpointPhase.Applied
            ? Text("An earlier purchase has no recoverable receipt. Its original record is protected and cannot be retried or cleared here.")
            : loaded.Blocker;
        return false;
    }

    private bool CanRetryCatalog => _catalogRetryContext?.Invoke() == true && !_locked && _legacy is null
        && _catalog is null && _preview is null && _outcome is null;

    private async Task RetryCatalogAsync(Func<bool> current, CancellationToken token)
    {
        var retryContext = _catalogRetryContext;
        if (!CanRetryCatalog || retryContext is null) return;
        bool Current() => current() && retryContext();
        ClearCatalog();
        if (await RevalidateCatalogJournalAsync(Current, token))
            await ReadCatalogAsync(Current, token);
    }

    private async Task<bool> RevalidateCatalogJournalAsync(Func<bool> current, CancellationToken token)
    {
        if (token.IsCancellationRequested || !IsCurrentPresentation(current) || _authority?.IsCurrent != true) return false;
        var loaded = await ReadJournalAsync(token);
        if (token.IsCancellationRequested || !IsCurrentPresentation(current) || _authority?.IsCurrent != true) return false;
        if (!RestoreJournalState(loaded)) return false;
        if (!_locked) return true;
        _status.Text = Text("The result is still pending. Do not buy this specialization again. Check the result later.");
        return false;
    }

    private Func<bool> CaptureCatalogContext()
    {
        long appearance = CaptureAppearanceGeneration();
        var revision = Coordinator.State.ContentRevision;
        return () => IsCurrentAppearanceGeneration(appearance) && _authority?.IsCurrent == true
            && Coordinator.State.ContentRevision == revision;
    }

    private async Task ReadCatalogAsync(Func<bool> current, CancellationToken token)
    {
        _catalogRetryContext = null;
        var context = CaptureCatalogContext();
        bool Current() => current() && context();
        if (token.IsCancellationRequested || !IsCurrentPresentation(Current)) return;
        CharacterCareerSpecializationCatalog? catalog;
        try { catalog = await _authority!.ReadAsync(token); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
        catch (Exception error) when (error is not OutOfMemoryException) { catalog = null; }
        if (!await RevalidateCatalogJournalAsync(Current, token)) return;
        if (catalog is not null && !_authority!.IsCatalogCurrent(catalog)) return;
        if (catalog is null)
        {
            _catalogRetryContext = context;
            _status.Text = Text("Choices could not be loaded.");
            return;
        }
        _catalog = catalog;
        _skillNames = SkillNames(catalog.Skills);
        _skills.ItemsSource = catalog.Skills.Select((x, i) => $"{_skillNames[i]} · {x.TotalBaseRating}").ToArray();
        _skills.SelectedIndex = catalog.Skills.Count > 0 ? 0 : -1;
        SelectSkill();
        _status.Text = CatalogStatus;
    }

    private string CatalogStatus => _catalog is { OmittedSkillCount: > 0 } catalog
        ? Format("{0} skill(s) are unavailable with the current sources.", catalog.OmittedSkillCount) : string.Empty;
    private static string SkillName(string name, string category, CharacterCareerSkillKind kind)
    {
        string detail = !string.IsNullOrWhiteSpace(category) ? category
            : kind == CharacterCareerSkillKind.Active ? Text("Active skill") : Text("Knowledge or language");
        return $"{name} · {detail}";
    }

    private static string[] SkillNames(IReadOnlyList<CharacterCareerSkillSpecializationInput> skills)
    {
        var labels = skills.Select(skill => skill.SkillName).ToArray();
        foreach (var names in Enumerable.Range(0, skills.Count)
                     .GroupBy(i => skills[i].SkillName, StringComparer.OrdinalIgnoreCase))
        {
            if (names.Count() == 1 && skills[names.First()].Identity.Kind == CharacterCareerSkillKind.Active) continue;
            foreach (int i in names)
            {
                var skill = skills[i];
                labels[i] = SkillName(skill.SkillName, skill.SkillCategory, skill.Identity.Kind);
            }

            // Keep the catalog order and use the saved identity only to number identical entries.
            foreach (var same in names.GroupBy(i => labels[i], StringComparer.OrdinalIgnoreCase))
            {
                if (same.Count() == 1) continue;
                int ordinal = 0;
                foreach (int i in same.OrderBy(i => skills[i].Identity.SkillId))
                    labels[i] += $" (#{++ordinal})";
            }
        }
        return labels;
    }

    private string ReviewedSkill(CharacterCareerSkillSpecializationQuote quote)
    {
        if (_catalog is { } catalog)
        {
            for (int i = 0; i < catalog.Skills.Count; i++)
            {
                var skill = catalog.Skills[i];
                if (skill.Identity == quote.Identity && skill.SkillName == quote.SkillName
                    && skill.SkillCategory == quote.SkillCategory)
                    return _skillNames[i];
            }
        }
        // A recovered receipt may be shown before a new catalog has been loaded.
        return quote.Identity.Kind == CharacterCareerSkillKind.Active ? quote.SkillName
            : SkillName(quote.SkillName, quote.SkillCategory, quote.Identity.Kind);
    }

    private CharacterCareerSkillSpecializationInput? Selected => _catalog is not null
        && _skills.SelectedIndex >= 0 && _skills.SelectedIndex < _catalog.Skills.Count ? _catalog.Skills[_skills.SelectedIndex] : null;
    private bool Custom => Selected is { } skill && _options.SelectedIndex == skill.AvailableOptions.Count;
    private void OnCurrentViewBindingChanged(object? sender, EventArgs args)
    {
        long appearance = CaptureAppearanceGeneration();
        void Invalidate()
        {
            if (!IsCurrentAppearanceGeneration(appearance)) return;
            bool staleCatalog = _catalog is not null && _authority?.IsCatalogCurrent(_catalog) != true;
            bool staleRetry = _catalogRetryContext is { } retryContext && !retryContext();
            if (staleCatalog || staleRetry || _locked || _outcome is not null) Refresh();
        }
        // Retire stale saved names even while the base page defers its normal action refresh.
        if (Dispatcher.IsDispatchRequired) Dispatcher.Dispatch(Invalidate);
        else Invalidate();
    }

    private void RetireDisplayedResult()
    {
        // Keep the durable operation and purchase lock. Only a fresh lookup may
        // put the receipt back on screen, even if the original runner returns.
        _outcome = null;
        _review.Text = string.Empty;
        _status.Text = string.Empty;
        _acknowledge.IsVisible = _acknowledge.IsEnabled = false;
        _receiptStep.IsVisible = false;
    }

    private void InvalidatePreview()
    {
        // Returning to the earlier value still requires a new review.
        _selectionRevision++;
        if (_preview is not null && !_locked)
            _status.Text = CatalogStatus;
        _preview = null;
    }

    private void ClearCatalog()
    {
        _catalogRetryContext = null;
        _catalog = null;
        _skillNames = [];
        InvalidatePreview();
        _skills.ItemsSource = null;
        _options.ItemsSource = null;
        if (!string.IsNullOrEmpty(_custom.Text)) _custom.Text = string.Empty;
        _currentSpecializations.Text = string.Empty;
    }

    private void SelectSkill()
    {
        InvalidatePreview();
        _custom.Text = string.Empty;
        _options.ItemsSource = Selected?.AvailableOptions.Select(x => x.Name).Append(Text("Custom…")).ToArray() ?? [];
        _options.SelectedIndex = Selected is null ? -1 : 0;
        Refresh();
    }
    protected override void Refresh()
    {
        if (_loading is null) return;
        bool appeared = IsCurrentAppearanceGeneration(CaptureAppearanceGeneration());
        if (appeared && !IsCurrentPresentation(() => appeared)) return;
        bool bound = appeared && _authority?.IsCurrent == true;
        if (!bound && (_locked || _outcome is not null)) RetireDisplayedResult();
        if (_catalog is not null && _authority?.IsCatalogCurrent(_catalog) != true) ClearCatalog();
        if (_catalogRetryContext is { } retryContext && !retryContext())
        {
            ClearCatalog();
            _status.Text = Text("Current specializations have not been loaded. Reopen this runner to try again.");
        }
        bool hasVerifiedResult = _outcome is { } outcome && HasVerifiedResult(outcome);
        bool retryChoices = !_busy && CanRetryCatalog;
        _choiceStep.IsVisible = bound && !_locked && _catalog is not null && !hasVerifiedResult && !retryChoices;
        _currentSpecializations.Text = !_choiceStep.IsVisible || _catalog is null ? string.Empty
            : _catalog.Skills.Count == 0 ? Text("No skills are available with the current sources.")
            : Selected is not { } selected ? Text("Choose a skill to view its current specializations.")
            : selected.CurrentSpecializations.Count != selected.ExistingSpecializationCount
                ? Text("Current specializations could not be loaded. Reopen this runner to try again.")
            : selected.CurrentSpecializations.Count == 0 ? Text("No saved specializations for this skill.")
            : string.Join("\n", selected.CurrentSpecializations.Select(name => $"• {name}"));
        _loading.IsRunning = appeared && _busy; _loading.IsVisible = _loading.IsRunning;
        bool current = !_busy && bound;
        _retryCatalog.IsVisible = retryChoices;
        _retryCatalog.IsEnabled = current && _retryCatalog.IsVisible;
        bool choose = current && !_locked && _catalog is not null;
        _skills.IsEnabled = choose; _options.IsEnabled = choose;
        _custom.IsVisible = Custom; _custom.IsEnabled = choose && Custom;
        _previewButton.IsVisible = _choiceStep.IsVisible;
        _previewButton.IsEnabled = choose && Selected is not null && _options.SelectedIndex >= 0
            && (!Custom || !string.IsNullOrWhiteSpace(_custom.Text));
        _confirm.IsVisible = _preview is not null && !_locked;
        _reviewStep.IsVisible = _confirm.IsVisible;
        _confirm.IsEnabled = choose && _preview is not null;
        _resolve.IsVisible = bound && _locked && _legacy is null && !hasVerifiedResult;
        _resolve.IsEnabled = current && _resolve.IsVisible;
        _exclude.IsVisible = _locked && _outcome?.Journal?.Phase == SpecializationJournalPhase.Applying;
        _exclude.IsEnabled = current && _exclude.IsVisible;
        _acknowledge.IsVisible = hasVerifiedResult; _acknowledge.IsEnabled = current && _acknowledge.IsVisible;
        _receiptStep.IsVisible = _acknowledge.IsVisible;
        _abandon.IsVisible = bound && _legacy is { Phase: Sr5CareerCheckpointPhase.Reviewed, Version: 1 };
        _abandon.IsEnabled = current && _abandon.IsVisible;
        if (!_locked && _preview is null) _review.Text = string.Empty;
    }
    private async Task PreviewAsync(Func<bool> current, CancellationToken token)
    {
        if (_catalog is null || Selected is not { } skill) return;
        var selection = Custom ? new CharacterCareerSkillSpecializationSelection(_custom.Text ?? "",
            CharacterCareerSkillSpecializationOptionKind.Custom, null)
            : skill.AvailableOptions[_options.SelectedIndex] is { } option
                ? new CharacterCareerSkillSpecializationSelection(option.Name, option.Kind, option.OptionIdentity) : null;
        if (selection is null) return;
        long selectionRevision = _selectionRevision;
        var preview = await _authority!.PreviewAsync(_catalog, skill.Identity, selection, token);
        if (token.IsCancellationRequested || !IsCurrentPresentation(current) || !_authority.IsCurrent || selectionRevision != _selectionRevision) return;
        _preview = preview;
        if (preview is null) { _status.Text = Text("This purchase is unavailable or the runner changed. Reload the choices."); return; }
        var q = preview.Quote;
        _review.Text = Format("{0}: {1}\nKarma cost: {2}\nRunner Karma: {3} → {4}\nSpecializations: {5} → {6}",
            ReviewedSkill(q), q.Selection.Name, q.KarmaCost.ToString(CultureInfo.InvariantCulture), q.AvailableKarma,
            q.AvailableKarma - q.KarmaCost, q.ExistingSpecializationCount, q.ExistingSpecializationCount + 1)
            + (q.WillBreakSkillGroup ? "\n" + Text("This purchase breaks the skill group.") : "");
        _status.Text = Text("Confirm and save before closing the app. Otherwise, review the cost again next time.");
    }
    private async Task ConfirmAsync(Func<bool> current, CancellationToken token)
    {
        if (_preview is null || !IsCurrentPresentation(current)) return;
        var preview = _preview; _preview = null;
        var outcome = await _authority!.ConfirmAndCommitAsync(preview, current, token);
        if (!token.IsCancellationRequested && IsCurrentPresentation(current) && _authority.IsCurrent) ShowOutcome(outcome);
    }
    private async Task ResolveAsync(Func<bool> current, CancellationToken token)
    {
        var outcome = await _authority!.ResolveAsync(token, current);
        if (!token.IsCancellationRequested && IsCurrentPresentation(current) && _authority.IsCurrent) ShowOutcome(outcome);
    }
    private async Task ExcludeAsync(Func<bool> current, CancellationToken token)
    {
        bool cancel = await DisplayAlertAsync(Text("Cancel this purchase?"),
            Text("Chummer will cancel only if it can safely prevent the original purchase from being submitted. Otherwise its saved result will be checked."), Text("Check and cancel"), Text("Keep"));
        if (!cancel || token.IsCancellationRequested || !IsCurrentPresentation(current) || !_authority!.IsCurrent) return;
        var outcome = await _authority.ExcludeUnadmittedAsync(current, token);
        if (!token.IsCancellationRequested && IsCurrentPresentation(current) && _authority.IsCurrent) ShowOutcome(outcome);
    }
    private async Task AcknowledgeAsync(Func<bool> current, CancellationToken token)
    {
        if (await _authority!.AcknowledgeAsync(current, token) && !token.IsCancellationRequested
            && IsCurrentPresentation(current) && _authority.IsCurrent)
        {
            await Coordinator.NotifySpecializationAcknowledgedAsync(_authority);
            if (!token.IsCancellationRequested && IsCurrentPresentation(current) && _authority.IsCurrent) await Navigation.PopAsync();
        }
        else if (!token.IsCancellationRequested && IsCurrentPresentation(current)) _status.Text = Text("Could not close this result. Reopen this runner and check the result.");
    }
    private async Task AbandonAsync(Func<bool> current, CancellationToken token)
    {
        var legacy = _legacy;
        bool abandon = await DisplayAlertAsync(Text("Abandon earlier review?"), Text("No purchase will be submitted. You will need to choose and review a new quote."), Text("Abandon"), Text("Keep"));
        if (!abandon || token.IsCancellationRequested || !IsCurrentPresentation(current) || legacy is null) return;
        if (await _authority!.AbandonLegacyReviewAsync(legacy, current))
        {
            if (!token.IsCancellationRequested && IsCurrentPresentation(current) && _authority.IsCurrent) await Navigation.PopAsync();
        }
        else if (!token.IsCancellationRequested && IsCurrentPresentation(current)) _status.Text = Text("Review kept. Open the original runner and save any changes before discarding it.");
    }
    internal static bool HasVerifiedResult(SpecializationNativeOutcome outcome)
        => outcome.CanAcknowledge && outcome.Journal is { } journal && outcome.Authority is { } authority
            && Sr5CareerSpecializationDurableCoordinator.IsTerminal(journal, authority);

    internal static CharacterCareerSpecializationReceipt? VerifiedReceipt(SpecializationNativeOutcome outcome)
        => HasVerifiedResult(outcome) ? outcome.Authority!.Receipt : null;

    private static CharacterCareerSkillSpecializationQuote? OriginalReview(SpecializationNativeOutcome outcome)
        // A lookup result is returned only after the coordinator checks the native owner.
        // Require Core's exact live original as well; journal custody alone is not proof
        // that these names belong to the displayed runner. This does not prove a charge.
        => outcome.Journal is { Phase: not SpecializationJournalPhase.Acknowledged } journal
            && journal.IsValid() && outcome.Authority is { } authority
            && authority.OriginalLocation == CharacterCareerSpecializationOriginalLocation.LiveOriginal
            && CharacterCareerSpecializationTransaction.MatchesOriginal(journal.Command, authority.Original)
                ? journal.Command.Quote : null;

    private void ShowOutcome(SpecializationNativeOutcome outcome)
    {
        _outcome = outcome;
        _preview = null;
        // Outcome rendering must not read disk or wait on another page's commit.
        // Missing/uncertain authority stays locked until a fresh background load.
        _locked = outcome.Journal is not { Phase: SpecializationJournalPhase.Acknowledged };
        if (HasVerifiedResult(outcome))
        {
            var receipt = VerifiedReceipt(outcome);
            var quote = receipt?.Command.Quote ?? outcome.Journal!.Command.Quote;
            bool applied = receipt?.Outcome == CharacterCareerSpecializationOutcome.Applied;
            _status.Text = applied ? Text("Specialization saved")
                : outcome.Authority!.Outcome == CharacterCareerSpecializationOutcome.NeverApplied
                    ? Text("Specialization purchase canceled.") : Text("Specialization purchase rejected.");
            _review.Text = applied
                ? Format("{0}: {1}\nKarma spent: {2} (charged once)", ReviewedSkill(quote), quote.Selection.Name,
                    quote.KarmaCost.ToString(CultureInfo.InvariantCulture))
                : Format("{0}: {1}\nNo specialization added. No Karma spent.", ReviewedSkill(quote), quote.Selection.Name);
        }
        else
        {
            _status.Text = outcome.Authority?.Outcome == CharacterCareerSpecializationOutcome.Pending
                ? Text("The result is still pending. Do not buy this specialization again. Check the result later.")
                : Text("The result could not be verified. Do not buy this specialization again. Reopen this runner with the same account and check the result.");
            var quote = OriginalReview(outcome);
            _review.Text = quote is null ? string.Empty
                : Format("{0}: {1}", ReviewedSkill(quote), quote.Selection.Name) + "\n"
                    + Format("Karma cost: {0}", quote.KarmaCost.ToString(CultureInfo.InvariantCulture));
        }
        Refresh();
    }
}
