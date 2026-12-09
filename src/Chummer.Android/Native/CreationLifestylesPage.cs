using System.Globalization;
using Chummer.Contracts.Characters;
using Chummer.Presentation.Overview;

namespace Chummer.Android.Native;

/// <summary>Catalog and existing-Lifestyle entry point for SR5 creation.</summary>
public sealed class CreationLifestylesPage : NativePageBase
{
    private readonly VerticalStackLayout _body = new()
    {
        Padding = new Thickness(20, 18, 20, 40),
        Spacing = 14
    };
    private CharacterCreationLifestylesInteractionLoadResult? _loaded;
    private readonly CreationLifestyleChoicesRecovery _recovery = new();
    private readonly CharacterOverviewState _recoveryOrigin;
    private CancellationTokenSource? _choicesLifetime;
    private string? _recoveryNotice;

    private bool _loading = true;
    private readonly ActivityIndicator _choicesProgress = NativeTheme.WithColors(new ActivityIndicator()
    {
        AutomationId = "creation-lifestyles-loading", Color = NativeTheme.Signal,
        HeightRequest = 24
    }, global::Microsoft.Maui.Controls.ActivityIndicator.ColorProperty);
    private CharacterCreationLifestylesInteractionState? _authority;
    private CharacterOverviewState? _display;
    private VerticalStackLayout _technicalDetails = new() { Spacing = 6 };
    private CancellationTokenSource? _forwardLifetime;
    private bool _nextUnavailable;
    internal bool IsPreparedDisplayCurrent => _display is { } display
        && Coordinator.IsCreationCatalogDisplayCurrent(display)
        && _authority is { } state && CreationLifestylesPhoneAuthority.IsReady(state, display);

    public CreationLifestylesPage(RunnerSessionCoordinator coordinator) : this(coordinator, null, null) { }

    internal CreationLifestylesPage(RunnerSessionCoordinator coordinator,
        CharacterCreationLifestylesInteractionState? authority, CharacterOverviewState? display) : base(coordinator)
    {
        _authority = authority;
        _display = display;
        Title = CreationFlowStrings.Get("Lifestyles.PageTitle", "Creation lifestyles");
        _recoveryOrigin = coordinator.State;
        AutomationId = "creation-lifestyles-page";
        Content = WithReviewNavigation(new ScrollView { Content = _body });
    }

    protected override Task PrepareForAppearanceRefreshAsync(CancellationToken cancellationToken)
    {
        if (IsPreparedDisplayCurrent)
        {
            _loading = false;
            return Task.CompletedTask;
        }
        return ReloadChoicesAsync(startFresh: false, cancellationToken);
    }

    private async Task ReloadChoicesAsync(bool startFresh, CancellationToken cancellationToken = default)
    {
        if (_choicesLifetime is not null) return;
        if (!Coordinator.CanDisplayCreationPurchase(_recoveryOrigin))
        {
            _loading = false;
            _loaded = null; _display = null; _authority = null;
            _recoveryNotice = CreationLifestyleChoicesRecovery.Reopen;
            return;
        }
        long appearance = CaptureAppearanceGeneration();
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _choicesLifetime = lifetime;
        var display = Coordinator.State;
        bool Current() => IsCurrentAppearanceGeneration(appearance)
            && ReferenceEquals(_choicesLifetime, lifetime)
            && Coordinator.IsCreationCatalogDisplayCurrent(display);
        void RetireChangedDisplay(object? sender, EventArgs args)
        {
            try { if (!Coordinator.IsCreationCatalogDisplayCurrent(display)) lifetime.Cancel(); }
            catch (ObjectDisposedException) { } // A notification captured before unsubscribe may arrive late.
        }
        Coordinator.Changed += RetireChangedDisplay;
        _loading = true;
        _recoveryNotice = null;
        _recovery.Close();
        Refresh(); // Render feedback before scheduling Core or taking its read gate.
        try
        {
            var loaded = await Coordinator.LoadCreationLifestylesForDisplayAsync(display, lifetime.Token)
                .WaitAsync(lifetime.Token);
            if (!Current() || lifetime.IsCancellationRequested) return;
            _loaded = loaded;
            _display = display;
            _authority = loaded.State;
            bool ready = loaded.Outcome == CharacterCreationLifestyleOutcomes.Available
                && loaded.Blockers.Count == 0 && loaded.State is { } authority
                && CreationLifestylesPhoneAuthority.IsReady(authority, display);
            if (ready) _recoveryNotice = CreationLifestyleChoicesRecovery.Reloaded;
            if (!ready) _recoveryNotice = CreationLifestyleChoicesRecovery.Unavailable;
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // Never expose provider exception text, or treat a failed read as empty authority.
            if (Current())
            {
                _loaded = null;
                _authority = null;
                _recoveryNotice = CreationLifestyleChoicesRecovery.Unavailable;
            }
        }
        finally
        {
            Coordinator.Changed -= RetireChangedDisplay;
            if (ReferenceEquals(_choicesLifetime, lifetime))
            {
                _choicesLifetime = null;
                _loading = false;
                if (!Coordinator.IsCreationCatalogDisplayCurrent(display))
                {
                    _loaded = null; _display = null; _authority = null;
                    _recoveryNotice = CreationLifestyleChoicesRecovery.Reopen;
                }
                if (IsCurrentAppearanceGeneration(appearance)) Refresh();
            }
        }
    }

    private void AddRecovery()
    {
        long appearance = CaptureAppearanceGeneration();
        bool Current() => IsCurrentAppearanceGeneration(appearance)
            && Navigation.ModalStack.Count == 0 && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this)
            && Coordinator.CanDisplayCreationPurchase(_recoveryOrigin);
        _body.Add(_recovery.Controls("creation-lifestyles", _loading, Current,
            fresh => RunAsync(() => ReloadChoicesAsync(fresh)), Refresh, _recoveryNotice, hasForm: false));
    }

    protected override void Refresh()
    {
        _choicesProgress.IsRunning = _loading;
        _body.Clear();
        _technicalDetails = new() { Spacing = 6 };
        _body.Add(NativeTheme.Eyebrow(CreationFlowStrings.Get(
            "Lifestyles.Eyebrow",
            "Character creation · Contacts/Lifestyles")));
        _body.Add(NativeTheme.Title(CreationFlowStrings.Get("Lifestyles.Heading", "Lifestyles")));
        _body.Add(NativeTheme.Body(
            CreationFlowStrings.Get(
                "Lifestyles.Intro",
                "Choose where your runner lives, review the cost, then continue to starting cash."),
            NativeTheme.Muted));

        AddRecovery();
        if (_loading)
        {
            _body.Add(NativeTheme.Body(CreationLifestyleChoicesRecovery.Loading, NativeTheme.Muted));
            SemanticProperties.SetDescription(_choicesProgress, CreationLifestyleChoicesRecovery.Loading);
            _body.Add(_choicesProgress);
            return;
        }
        var load = _loaded;
        if (_authority is not { } state || _display is not { } display
            || !Coordinator.IsCreationCatalogDisplayCurrent(display)
            || !CreationLifestylesPhoneAuthority.IsBound(state, display))
        {
            AddBlockers(
                CreationFlowStrings.Get(
                    "Lifestyles.AuthorityUnavailable",
                    "Creation Lifestyles authority unavailable"),
                load?.Blockers ?? [CharacterCreationLifestylesBlockers.AuthorityUnavailable],
                "creation-lifestyles-unavailable");
            return;
        }

        AddBinding(state);
        AddBudget(state.Budget, "creation-lifestyles-budget");
        if (!CreationLifestylesPhoneAuthority.IsReady(state, Coordinator.State))
        {
            AddBlockers(
                CreationFlowStrings.Get(
                    "Lifestyles.AuthorityBlocked",
                    "Creation Lifestyles authority blocked"),
                state.Blockers.DefaultIfEmpty(CharacterCreationLifestylesBlockers.AuthorityUnavailable).ToArray(),
                "creation-lifestyles-blockers");
            return;
        }

        AddExisting(state);
        AddContinue(state, display);
        AddCatalog(state);
        AddAuthority(state);
        long appearance = CaptureAppearanceGeneration();
        _body.Add(NativeTheme.TechnicalDetails(_technicalDetails, "creation-lifestyles-details",
            () => Current(state, display, appearance)));
    }

    protected override void OnDisappearing()
    {
        _choicesLifetime?.Cancel();
        _choicesLifetime = null;
        _loading = false;
        _choicesProgress.IsRunning = false;
        _recovery.Close();
        _forwardLifetime?.Cancel();
        base.OnDisappearing();
    }

    private bool Current(CharacterCreationLifestylesInteractionState state, CharacterOverviewState display, long appearance)
        => !_loading && IsCurrentAppearanceGeneration(appearance) && ReferenceEquals(_authority, state)
            && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this)
            && Coordinator.IsCreationCatalogDisplayCurrent(display)
            && CreationLifestylesPhoneAuthority.IsReady(state, display);

    private void AddContinue(CharacterCreationLifestylesInteractionState state, CharacterOverviewState display)
    {
        if (_nextUnavailable) _body.Add(NativeTheme.Body(CreationFlowStrings.Get("Finalization.Blocked",
            "Finish the required steps and resolve the warnings before reviewing your runner."), NativeTheme.Danger));
        var next = NativeTheme.PrimaryButton(CreationFlowStrings.Get("Lifestyles.ContinueCash", "Continue to starting cash"));
        next.AutomationId = "creation-lifestyles-continue-starting-cash";
        long appearance = CaptureAppearanceGeneration();
        next.Clicked += async (_, _) => await RunAsync(async () =>
        {
            if (_forwardLifetime is not null || !Current(state, display, appearance)) return;
            using var lifetime = new CancellationTokenSource();
            _forwardLifetime = lifetime;
            next.IsEnabled = false;
            next.Text = CreationFlowStrings.Get("Lifestyles.OpeningCash", "Opening starting cash…");
            try
            {
                var loaded = await Task.Run(() => Coordinator.LoadCreationFinalizationInBackground(display, lifetime.Token));
                if (!Current(state, display, appearance) || lifetime.IsCancellationRequested) return;
                if (loaded is { Outcome: CharacterCreationFinalizationOutcomes.Available, Value.CanReview: true }
                    && Coordinator.IsCreationFinalizationStateCurrent(loaded.Value))
                    await Navigation.PushAsync(new CreationStartingCashPage(Coordinator, loaded.Value), animated: false);
                else _nextUnavailable = true;
            }
            catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
            finally
            {
                if (ReferenceEquals(_forwardLifetime, lifetime)) _forwardLifetime = null;
            }
        });
        SetReviewNavigationNext(next);
        _body.Add(next);
    }

    private void AddBinding(CharacterCreationLifestylesInteractionState state)
    {
        Label binding = NativeTheme.Body(
            CreationFlowStrings.Format(
                "Common.Binding",
                "Revision {0} · saved {1} · snapshot {2} · source {3}",
                state.Binding.ContentRevision,
                state.Binding.SavedRevision,
                ShortDigest(state.SnapshotDigest),
                ShortDigest(state.Binding.SourceDigest)),
            NativeTheme.Muted);
        binding.AutomationId = "creation-lifestyles-binding";
        _technicalDetails.Add(binding);
    }

    private void AddBudget(CharacterCreationLifestyleBudget budget, string automationId)
    {
        VerticalStackLayout card = new() { Spacing = 7 };
        card.Add(NativeTheme.Eyebrow(CreationFlowStrings.Get("Lifestyles.Budget", "Starting nuyen budget")));
        card.Add(NativeTheme.Metric(CreationFlowStrings.Get("Common.Total", "Total"), budget.Total.ToString(CultureInfo.InvariantCulture)));
        card.Add(NativeTheme.Metric(CreationFlowStrings.Get("Common.Used", "Used"), budget.Used.ToString(CultureInfo.InvariantCulture)));
        card.Add(NativeTheme.Metric(CreationFlowStrings.Get("Common.Remaining", "Remaining"), budget.Remaining.ToString(CultureInfo.InvariantCulture)));
        card.Add(NativeTheme.Metric(CreationFlowStrings.Get("Lifestyles.Overspend", "Overspend"), budget.Overspend.ToString(CultureInfo.InvariantCulture)));
        card.Add(NativeTheme.Body(
            budget.IsExact
                ? CreationFlowStrings.Get("Common.ExactCoreBudget", "Exact Core budget")
                : CreationFlowStrings.Get("Common.BudgetInexact", "Budget authority is not exact"),
            budget.IsExact ? NativeTheme.Muted : NativeTheme.Danger));
        Border border = NativeTheme.Card(card);
        border.AutomationId = automationId;
        SemanticProperties.SetDescription(
            border,
            CreationFlowStrings.Format(
                "Lifestyles.BudgetSemantic",
                "Starting nuyen. Total {0}. Used {1}. Remaining {2}.",
                budget.Total,
                budget.Used,
                budget.Remaining));
        _body.Add(border);
    }

    private void AddExisting(CharacterCreationLifestylesInteractionState state)
    {
        _body.Add(NativeTheme.Eyebrow(CreationFlowStrings.Get("Lifestyles.Current", "Current Lifestyles")));
        if (state.Lifestyles.Count == 0)
        {
            Label empty = NativeTheme.Body(
                CreationFlowStrings.Get("Lifestyles.Empty", "No Lifestyle selected yet."),
                NativeTheme.Muted);
            empty.AutomationId = "creation-lifestyles-empty";
            _body.Add(NativeTheme.Card(empty));
            return;
        }

        var display = _display!;
        long appearance = CaptureAppearanceGeneration();
        foreach (CharacterCreationLifestyleProjection lifestyle in state.Lifestyles
                     .OrderBy(item => item.Configuration.Name, StringComparer.Ordinal))
        {
            _body.Add(NativeTheme.NavigationRow(
                lifestyle.Configuration.Name,
                CreationFlowStrings.Format(
                    "Lifestyles.ExistingDetail",
                    "{0} · {1} nuyen",
                    lifestyle.BaseLifestyleName,
                    lifestyle.Economics.TotalCost.ToString(CultureInfo.InvariantCulture)),
                () => Current(state, display, appearance)
                    ? RunAsync(() => Navigation.PushAsync(new CreationLifestyleEditPage(
                        Coordinator, lifestyle.Configuration.LifestyleId, optionId: null, isCreate: false)))
                    : Task.CompletedTask,
                automationId: $"creation-lifestyle-item-{lifestyle.Configuration.LifestyleId:N}"));
        }
    }

    private void AddCatalog(CharacterCreationLifestylesInteractionState state)
    {
        _body.Add(NativeTheme.Eyebrow(CreationFlowStrings.Get(
            "Lifestyles.AddFromCatalog",
            "Add from exact Core catalog")));
        var display = _display!;
        long appearance = CaptureAppearanceGeneration();
        foreach (CharacterCreationLifestyleCatalogOption option in state.Authority.LifestyleOptions
                     .OrderBy(item => item.BaseCost)
                     .ThenBy(item => item.Name, StringComparer.Ordinal))
        {
            bool enabled = option.IsSelectable && option.EligibilityIsExact && option.Blockers.Count == 0;
            string detail = enabled
                ? CreationFlowStrings.Format(
                    "Lifestyles.CatalogDetail",
                    "{0} per {1} · {2} {3}",
                    option.BaseCost.ToString(CultureInfo.InvariantCulture),
                    option.DefaultIncrementId,
                    option.SourceBook,
                    option.Page)
                : CreationLifestyleDisplay.Blocker(option.Blockers.FirstOrDefault()
                    ?? CharacterCreationLifestylesBlockers.UnsupportedSemantics, state.Authority);
            Guid lifestyleId = Guid.NewGuid();
            _body.Add(NativeTheme.NavigationRow(
                option.Name,
                detail,
                () => enabled && Current(state, display, appearance)
                    ? RunAsync(() => Navigation.PushAsync(new CreationLifestyleEditPage(
                        Coordinator, lifestyleId, option.OptionId, isCreate: true)))
                    : Task.CompletedTask,
                enabled: enabled,
                automationId: $"creation-lifestyle-catalog-{Token(option.OptionId)}"));
        }
    }

    private void AddAuthority(CharacterCreationLifestylesInteractionState state)
    {
        VerticalStackLayout card = new() { Spacing = 6 };
        card.Add(NativeTheme.Eyebrow(CreationFlowStrings.Get("Common.AuthorityBinding", "Authority binding")));
        card.Add(NativeTheme.Metric(CreationFlowStrings.Get("Lifestyles.Profile", "Profile"), state.Authority.SettingsProfileId));
        card.Add(NativeTheme.Metric(CreationFlowStrings.Get("Lifestyles.Options", "Lifestyle options"), state.Authority.LifestyleOptions.Count.ToString(CultureInfo.InvariantCulture)));
        card.Add(NativeTheme.Metric(CreationFlowStrings.Get("Lifestyles.QualityOptions", "Quality options"), state.Authority.QualityOptions.Count.ToString(CultureInfo.InvariantCulture)));
        card.Add(NativeTheme.Metric(CreationFlowStrings.Get("Common.Rules", "Rules"), state.Binding.RulesDigest));
        card.Add(NativeTheme.Metric(CreationFlowStrings.Get("Common.Runtime", "Runtime"), state.Binding.RuntimeDigest));
        Border border = NativeTheme.Card(card);
        border.AutomationId = "creation-lifestyles-authority";
        _technicalDetails.Add(border);
    }

    private void AddBlockers(string title, IReadOnlyList<string> blockers, string automationId)
    {
        VerticalStackLayout card = new() { Spacing = 6 };
        card.Add(NativeTheme.Eyebrow(title));
        foreach (string blocker in blockers.DefaultIfEmpty(
                     CharacterCreationLifestylesBlockers.AuthorityUnavailable).Distinct(StringComparer.Ordinal))
        {
            card.Add(NativeTheme.Body(CreationLifestyleDisplay.Blocker(blocker, _authority?.Authority), NativeTheme.Danger));
        }
        // Preserve exact typed authority/source reasons without exposing provider exception text.
        var reasons = new VerticalStackLayout { Spacing = 6 };
        foreach (string code in blockers.Distinct(StringComparer.Ordinal))
            reasons.Add(NativeTheme.Body(code, NativeTheme.Muted));
        long appearance = CaptureAppearanceGeneration();
        card.Add(NativeTheme.TechnicalDetails(reasons, automationId + "-details",
            () => IsCurrentAppearanceGeneration(appearance) && Coordinator.CanDisplayCreationPurchase(_recoveryOrigin)));
        Border border = NativeTheme.Card(card);
        border.AutomationId = automationId;
        _body.Add(border);
    }

    private static string Token(string value)
        => new string(value.Select(character => char.IsLetterOrDigit(character)
            ? char.ToLowerInvariant(character)
            : '-').ToArray()).Trim('-');

    private static string ShortDigest(string value)
        => string.IsNullOrWhiteSpace(value)
            ? CreationFlowStrings.Get("Common.Unavailable", "unavailable")
            : value[..Math.Min(19, value.Length)];
}

/// <summary>Read-only recovery controls shared by the creation Lifestyle list and form.</summary>
internal sealed class CreationLifestyleChoicesRecovery
{
    private bool _expanded;
    private long _render;

    internal static string Copy(string key, string fallback) => WizardStrings.Get("Lifestyles.Recovery." + key, fallback);
    internal static string Loading => Copy("Loading", "Loading lifestyle choices… You can go back while they load.");
    internal static string Unavailable => Copy("Unavailable", "Some lifestyle choices could not be loaded. Use Fix it to try again. Unavailable choices stay blocked.");
    internal static string Reopen => Copy("Reopen", "This runner or account changed. Reopen Lifestyles from the current runner. Saved data has not been changed.");
    internal static string SaveFirst => Copy("SaveFirst", "Save the current runner before starting a new draft. Your local form choices have been kept.");
    internal static string RestartUnavailable => Copy("RestartUnavailable", "This form cannot be restarted because its saved lifestyle or source choice is unavailable. Reload choices or return to the list. Your local choices have been kept.");
    internal static string Fresh => Copy("Fresh", "A fresh local form was loaded from the saved runner. Saved lifestyles and payments are unchanged.");
    internal static string Reloaded => Copy("Reloaded", "Choices reloaded. Matching local choices were kept. Review any unavailable choices below before continuing.");

    internal void Close() { _expanded = false; ++_render; }

    internal View Controls(string prefix, bool busy, Func<bool> current,
        Func<bool, Task> reload, Action refresh, string? notice, bool hasForm = true)
    {
        long render = ++_render;
        bool Active() => render == _render && !busy && current();
        var card = new VerticalStackLayout { Spacing = 8, AutomationId = prefix + "-recovery" };
        if (notice is not null)
        {
            var status = NativeTheme.Body(notice, NativeTheme.Muted);
            status.AutomationId = prefix + "-recovery-status";
            SemanticProperties.SetDescription(status, notice);
            card.Add(status);
        }
        var fix = NativeTheme.SecondaryButton(Copy("Fix", "Fix it"));
        fix.AutomationId = prefix + "-fix";
        fix.IsEnabled = !busy; // Retired pages can still explain why recovery requires reopening.
        SemanticProperties.SetDescription(fix, Copy("FixLabel", "Fix lifestyle choices"));
        fix.Clicked += (_, _) =>
        {
            if (render != _render || busy) return;
            _expanded = !_expanded;
            refresh();
        };
        card.Add(fix);
        if (!_expanded) return NativeTheme.Card(card);
        card.Add(NativeTheme.Body(Copy("Scope", "Start a new draft clears only unsaved choices in this form. Your saved lifestyles and character stay unchanged."), NativeTheme.Muted));
        if (!hasForm) card.Add(NativeTheme.Body(Copy("ChooseForm", "Choose a lifestyle to add or edit before starting a new local draft. This list can reload choices."), NativeTheme.Muted));
        if (!current()) card.Add(NativeTheme.Body(Reopen, NativeTheme.Danger));
        Add("Reload", "Reload choices", false);
        Add("New", "Start a new draft", true);
        var cancel = NativeTheme.SecondaryButton(Copy("Cancel", "Cancel"));
        cancel.AutomationId = prefix + "-recovery-cancel";
        cancel.Clicked += (_, _) =>
        {
            if (render != _render || busy) return;
            Close(); refresh();
        };
        card.Add(cancel);
        return NativeTheme.Card(card);

        void Add(string key, string fallback, bool fresh)
        {
            var button = NativeTheme.SecondaryButton(Copy(key, fallback));
            button.AutomationId = prefix + (fresh ? "-new-draft" : "-reload-choices");
            button.IsEnabled = Active() && (!fresh || hasForm);
            button.Clicked += async (_, _) =>
            {
                if (!Active() || fresh && !hasForm) return;
                // Invalidate this rendered menu before invoking any asynchronous work.
                Close();
                button.IsEnabled = false;
                await reload(fresh);
            };
            card.Add(button);
        }
    }
}
