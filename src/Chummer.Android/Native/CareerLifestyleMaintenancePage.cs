using System.Globalization;
using Chummer.Contracts.Characters;

namespace Chummer.Android.Native;

/// <summary>Core-priced source-admitted maintenance. Payment is a separate typed action on the saved list.</summary>
public sealed partial class CareerLifestyleMaintenancePage : NativePageBase
{
    private CareerSocialEntry _entry;
    private readonly VerticalStackLayout _body = new() { Padding = new Thickness(20, 18, 20, 40), Spacing = 14 };
    private CareerLifestyleMaintenanceScreen? _screen;
    private CareerLifestyleMaintenanceDraft? _draft;
    // A tier change rebuilds the form. Keep the entered text, including unfinished
    // numbers, separate from the last successfully parsed values in the draft.
    private readonly Dictionary<string, (string Text, bool Valid)> _numberEdits = new();
    private CareerLifestyleMaintenanceReview? _review;
    private CancellationTokenSource? _lifetime;
    private readonly long _initialAppearance;
    private long _readAppearance, _render;
    private Task? _read;
    private bool _busy;
    private CareerLifestyleMaintenanceStatus? _completion;
    private string? _notice;
    private string? _readError;
    private readonly VerticalStackLayout _feedback = new() { Padding = new Thickness(20, 18, 20, 0), Spacing = 8 };
    private readonly ActivityIndicator _progress = NativeTheme.WithColors(new ActivityIndicator()
    {
        AutomationId = "sr5-career-lifestyle-maintenance-progress", Color = NativeTheme.Signal, HeightRequest = 24
    }, global::Microsoft.Maui.Controls.ActivityIndicator.ColorProperty);
    private readonly Label _loadingStatus = NativeTheme.Body(Sr5CareerFlowStrings.Text("Checking saved lifestyle changes…"), NativeTheme.Muted);
    private readonly Label _busyStatus = NativeTheme.Body("", NativeTheme.Muted);

    internal CareerLifestyleMaintenancePage(RunnerSessionCoordinator coordinator, CareerSocialEntry entry) : base(coordinator)
    {
        _entry = entry;
        _initialAppearance = CaptureAppearanceGeneration() + 1;
        Title = Sr5CareerFlowStrings.Text("Manage lifestyles");
        AutomationId = "sr5-career-lifestyle-maintenance-page";
        _loadingStatus.AutomationId = "sr5-career-lifestyle-maintenance-loading";
        _busyStatus.AutomationId = "sr5-career-lifestyle-maintenance-busy";
        _feedback.Add(_progress); _feedback.Add(_loadingStatus); _feedback.Add(_busyStatus);
        var close = NativeTheme.SecondaryButton(Sr5CareerFlowStrings.Text("Back to lifestyles"));
        close.AutomationId = "sr5-career-lifestyle-maintenance-close";
        close.Margin = new Thickness(20, 0, 20, 20);
        bool closing = false;
        close.Clicked += async (_, _) =>
        {
            long appearance = CaptureAppearanceGeneration();
            // A retired page can still be closed. Edits require a current entry.
            if (closing || !IsCurrentAppearanceGeneration(appearance) || !Top()) return;
            closing = true;
            try { await Navigation.PopAsync(); }
            finally { closing = false; }
        };
        var layout = new Grid
        {
            RowDefinitions = { new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star), new RowDefinition(GridLength.Auto) }
        };
        layout.Add(_feedback, 0, 0);
        layout.Add(new ScrollView { Content = _body }, 0, 1);
        layout.Add(close, 0, 2);
        _body.Add(NativeTheme.Title(Title));
        Content = layout;
        SetFeedback(loading: true);
    }

    private bool Top() => Navigation.ModalStack.Count == 0 && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this);
    protected override Task PrepareForAppearanceRefreshAsync(CancellationToken token)
    {
        SetFeedback(loading: true);
        _lifetime?.Cancel(); _lifetime?.Dispose();
        _lifetime = CancellationTokenSource.CreateLinkedTokenSource(token);
        ClearState();
        if (Coordinator.IsCareerLifestyleMaintenanceIdentityCurrent(_entry) && Coordinator.CaptureCareerSocialEntry() is { } fresh)
            _entry = fresh;
        _read = null;
        _readAppearance = CaptureAppearanceGeneration();
        return EnsureReadAsync(_readAppearance);
    }

    internal async Task CompleteInitialNavigationAsync()
    {
        if (!IsCurrentAppearanceGeneration(_initialAppearance)) return;
        await EnsureReadAsync(_initialAppearance);
        if (IsCurrentAppearanceGeneration(_initialAppearance) && Top())
            await RefreshAfterBackgroundReadAsync(_initialAppearance);
    }

    private Task EnsureReadAsync(long appearance)
    {
        if (appearance != _readAppearance || !IsCurrentAppearanceGeneration(appearance) || !Top()
            || !Coordinator.IsCareerSocialEntryCurrent(_entry) || _lifetime is not { IsCancellationRequested: false })
            return Task.CompletedTask;
        return _read ??= LoadAsync(() => IsCurrentAppearanceGeneration(appearance) && Top()
            && Coordinator.IsCareerLifestyleMaintenanceIdentityCurrent(_entry), _lifetime.Token);
    }

    private async Task LoadAsync(Func<bool> current, CancellationToken token)
    {
        if (!current() || token.IsCancellationRequested) return;
        var entry = _entry;
        _screen = null;
        _readError = null;
        try
        {
            var screen = await Coordinator.LoadCareerLifestyleMaintenanceAsync(entry, current, token);
            if (!current() || token.IsCancellationRequested) return;
            if (!Coordinator.IsCareerSocialEntryCurrent(entry)) { ClearState(); return; }
            _screen = screen;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (current() && !token.IsCancellationRequested && Coordinator.IsCareerSocialEntryCurrent(entry))
                _readError = PhoneStrings.Get("CareerLifestylesLoadFailed", "The saved lifestyles could not be loaded.");
        }
    }

    private void ClearState()
    {
        if (_review is { } review) Coordinator.CancelCareerLifestyleMaintenance(review);
        _review = null; DiscardDraft(); _screen = null;
        _completion = null; _notice = null; _readError = null;
    }

    protected override void OnDisappearing()
    {
        SetFeedback();
        _lifetime?.Cancel();
        ClearState();
        _body.Clear(); ++_render;
        base.OnDisappearing();
    }

    protected override void Refresh()
    {
        SetFeedback();
        long render = ++_render, appearance = CaptureAppearanceGeneration();
        var entry = _entry;
        bool Current() => IsCurrentAppearanceGeneration(appearance) && render == _render && Top()
            && Coordinator.IsCareerLifestyleMaintenanceIdentityCurrent(entry);
        _body.Clear(); _body.Add(NativeTheme.Title(Title));
        if (!Coordinator.IsCareerSocialEntryCurrent(entry))
        {
            ClearState();
            var changed = NativeTheme.Body(PhoneStrings.Get("CareerLifestyleMaintenanceChanged",
                "The runner or account changed. Go back and reopen Lifestyles to check your saved changes."), NativeTheme.Muted);
            changed.AutomationId = "sr5-career-lifestyle-maintenance-changed";
            _body.Add(changed);
            return;
        }
        var status = _screen?.Pending is null ? _completion : CareerLifestyleMaintenanceStatus.Pending;
        if (status is { } completion)
        {
            var outcome = NativeTheme.Body(completion switch
            {
                CareerLifestyleMaintenanceStatus.Saved => PhoneStrings.Get("CareerLifestyleMaintenanceSaved", "Lifestyle saved. Nuyen and expenses are unchanged."),
                CareerLifestyleMaintenanceStatus.NotApplied => PhoneStrings.Get("CareerLifestyleMaintenanceNotApplied", "No lifestyle change was saved."),
                _ => PhoneStrings.Get("CareerLifestyleMaintenancePending", "The original change is pending. Check its result before making another change.")
            }, NativeTheme.Muted);
            outcome.AutomationId = completion switch
            {
                CareerLifestyleMaintenanceStatus.Saved => "sr5-career-lifestyle-maintenance-saved",
                CareerLifestyleMaintenanceStatus.NotApplied => "sr5-career-lifestyle-maintenance-not-applied",
                _ => "sr5-career-lifestyle-maintenance-pending"
            };
            _body.Add(outcome);
        }
        if (_notice is not null) _body.Add(NativeTheme.Body(_notice, NativeTheme.Muted));
        if (_readError is not null)
        {
            var error = NativeTheme.Body(_readError, NativeTheme.Muted);
            error.AutomationId = "sr5-career-lifestyle-maintenance-read-error";
            _body.Add(error);
        }
        if (_screen?.Pending is not null)
        {
            var screen = _screen;
            AddAction("Check saved change", "sr5-career-lifestyle-maintenance-recover", Current,
                async token => await CompleteAsync(await Coordinator.RecoverCareerLifestyleMaintenanceAsync(screen, Current, token), Current, token),
                "Checking the saved lifestyle change…");
        }
        else if (_review is { Preview: { } preview } review)
        {
            var q = preview.Quote;
            var original = review.Screen.State is { } saved
                ? DuplicateLabels(saved).GetValueOrDefault(preview.Command.Request.LifestyleId) : null;
            if (original is not null) _body.Add(NativeTheme.FieldLabel(original));
            _body.Add(NativeTheme.FieldLabel(q.Name));
            _body.Add(NativeTheme.Body($"{q.BaseLifestyleName} · {q.SourceBook} {q.Page}"));
            _body.Add(NativeTheme.Body($"Cost per {q.Projection?.Configuration.IncrementId ?? "month"}: {q.CostPerInterval.ToString(CultureInfo.CurrentCulture)} Nuyen"));
            if (q.PreviousCostPerInterval is { } old)
                _body.Add(NativeTheme.Body($"Previous interval cost: {old.ToString(CultureInfo.CurrentCulture)} Nuyen"));
            _body.Add(NativeTheme.Body($"Saved intervals: {q.Increments}. This change does not spend Nuyen or add an expense. Pay separately from Lifestyles."));
            if (q.Projection is { } projection) AddProjection(projection, _screen?.State?.Authority);
            if (preview.Command.Request.Kind == CharacterCareerLifestyleMaintenanceKind.Delete)
                _body.Add(NativeTheme.Body("Delete only this lifestyle. Past payments and expenses remain; there is no refund."));
            AddAction("Confirm lifestyle change", "sr5-career-lifestyle-maintenance-confirm", Current,
                async token => await CompleteAsync(await Coordinator.ConfirmCareerLifestyleMaintenanceAsync(review, Current, token), Current, token),
                "Saving lifestyle change…");
            AddAction("Cancel", "sr5-career-lifestyle-maintenance-cancel", Current, _ =>
            { Coordinator.CancelCareerLifestyleMaintenance(review); _review = null; return Task.CompletedTask; });
        }
        else if (_screen is { State: { } state } screen)
        {
            if (_draft is not null) AddForm(screen, state, Current);
            else
            {
                _body.Add(NativeTheme.Body(Sr5CareerFlowStrings.Text("Review the price before saving. Payments are separate.")));
                AddAction(Sr5CareerFlowStrings.Text("Add lifestyle"), "sr5-career-lifestyle-maintenance-add", Current, _ =>
                {
                    _draft = new(Guid.NewGuid(), CharacterCareerLifestyleMaintenanceKind.Create, "", "", 100m, 0, false, false);
                    return Task.CompletedTask;
                });
                var duplicates = DuplicateLabels(state);
                foreach (var row in state.Entries)
                {
                    string caption = duplicates.GetValueOrDefault(row.LifestyleId, row.Name);
                    _body.Add(NativeTheme.FieldLabel(caption));
                    if (row.Configuration is { } config)
                    {
                        if (duplicates.ContainsKey(row.LifestyleId))
                        {
                            var tier = state.Options.FirstOrDefault(o => o.OptionId == config.BaseLifestyleOptionId)?.Name;
                            string details = string.Join(" · ", new[] { tier, config.City, config.District, config.Borough }
                                .Where(value => !string.IsNullOrWhiteSpace(value)));
                            if (details.Length != 0) _body.Add(NativeTheme.Body(details, NativeTheme.Muted));
                        }
                        _body.Add(NativeTheme.Body($"Cost per {config.IncrementId}: {row.CostPerInterval?.ToString(CultureInfo.CurrentCulture)} Nuyen · Saved intervals: {config.Increments}"));
                        AddAction("Edit " + caption, "sr5-career-lifestyle-maintenance-edit-" + row.LifestyleId.ToString("D"), Current, _ =>
                        {
                            _draft = new(row.LifestyleId, CharacterCareerLifestyleMaintenanceKind.Edit, config.BaseLifestyleOptionId,
                                config.Name, config.Percentage, config.Roommates, config.SplitCostWithRoommates, config.TrustFund) { Configuration = config };
                            return Task.CompletedTask;
                        });
                        AddAction("Review deletion of " + caption, "sr5-career-lifestyle-maintenance-delete-" + row.LifestyleId.ToString("D"), Current, async token =>
                        {
                            var deletion = new CareerLifestyleMaintenanceDraft(row.LifestyleId, CharacterCareerLifestyleMaintenanceKind.Delete,
                                config.BaseLifestyleOptionId, config.Name, config.Percentage, config.Roommates,
                                config.SplitCostWithRoommates, config.TrustFund) { Configuration = config };
                            var result = await Coordinator.PreviewCareerLifestyleMaintenanceAsync(screen, deletion, Current, token);
                            if (!Current()) return;
                            _review = result?.Preview is not null ? result : null;
                            _notice = _review is null ? Message(result?.Error) : null;
                        }, "Reviewing lifestyle deletion…");
                    }
                    else _body.Add(NativeTheme.Body(Message(row.UnavailableReason), NativeTheme.Muted));
                }
            }
        }
        else if (_read is { IsCompleted: false })
            SetFeedback(loading: true);
        else
        {
            if (_readError is null)
                _body.Add(NativeTheme.Body(Message(_screen?.Error ?? Coordinator.CareerLifestyleMaintenanceUnavailableReason), NativeTheme.Muted));
            AddAction(PhoneStrings.Get("CareerLifestylesReload", "Reload lifestyles"), "sr5-career-lifestyle-maintenance-reload", Current,
                token => LoadAsync(Current, token), PhoneStrings.Get("CareerLifestylesReloading", "Loading saved lifestyles…"), preserveCompletion: true);
        }
    }

    private void DiscardDraft()
    {
        _draft = null;
        _numberEdits.Clear();
    }

    private void AddNumber(string label, string id, string initial, Func<bool> current,
        Func<CareerLifestyleMaintenanceDraft, string, CareerLifestyleMaintenanceDraft?> parse)
    {
        _body.Add(NativeTheme.FieldLabel(Sr5CareerFlowStrings.Text(label)));
        var field = new Entry
        {
            Text = _numberEdits.TryGetValue(id, out var edit) ? edit.Text : initial,
            Keyboard = Keyboard.Numeric,
            AutomationId = "sr5-career-lifestyle-" + id
        };
        field.TextChanged += (_, _) =>
        {
            if (!current() || _busy || _draft is not { } draft) return;
            string text = field.Text ?? "";
            var parsed = parse(draft, text);
            _numberEdits[id] = (text, parsed is not null);
            if (parsed is not null) _draft = parsed;
        };
        _body.Add(field);
    }

    private static Dictionary<Guid, string> DuplicateLabels(CharacterCareerLifestyleMaintenanceState state)
        => CareerLifestyleLabels.Duplicates(state.Entries.Select(row => (row.LifestyleId, row.Name)));

    private void AddForm(CareerLifestyleMaintenanceScreen screen, CharacterCareerLifestyleMaintenanceState state, Func<bool> current)
    {
        var draft = _draft!;
        if (DuplicateLabels(state).TryGetValue(draft.LifestyleId, out var original))
            _body.Add(NativeTheme.FieldLabel(original));
        var options = state.Options.ToArray();
        var picker = new Picker { Title = "Source lifestyle", AutomationId = "sr5-career-lifestyle-maintenance-tier" };
        foreach (var option in options) picker.Items.Add($"{option.Name} · base {option.BaseCost.ToString(CultureInfo.CurrentCulture)} Nuyen/{option.DefaultIncrementId} · {option.SourceBook} {option.Page}");
        picker.SelectedIndex = Array.FindIndex(options, o => o.OptionId == draft.OptionId);
        picker.SelectedIndexChanged += (_, _) =>
        {
            if (!current() || _busy || _draft is null || picker.SelectedIndex < 0 || picker.SelectedIndex >= options.Length) return;
            var selected = options[picker.SelectedIndex];
            _draft = _draft with { OptionId = selected.OptionId, Configuration = _draft.Configuration is { } configuration
                ? configuration with { BaseLifestyleOptionId = selected.OptionId, IncrementId = selected.DefaultIncrementId,
                    Qualities = configuration.Qualities.Where(q => !q.IsBuiltIn).ToArray() } : null };
            Refresh();
        };
        _body.Add(picker);
        var name = new Entry { Text = draft.Name, MaxLength = 200, Placeholder = "Lifestyle name", AutomationId = "sr5-career-lifestyle-maintenance-name" };
        name.TextChanged += (_, _) => { if (current() && !_busy && _draft is not null) _draft = _draft with { Name = name.Text ?? "" }; };
        _body.Add(name);
        AddNumber("Cost percentage", "maintenance-percentage", draft.Percentage.ToString(CultureInfo.CurrentCulture), current,
            (value, text) => Sr5PlayDecimalInput.TryParse(text, out var number) ? value with { Percentage = number } : null);
        AddNumber("Roommates", "maintenance-roommates", draft.Roommates.ToString(CultureInfo.CurrentCulture), current,
            (value, text) => int.TryParse(text, NumberStyles.Integer, CultureInfo.CurrentCulture, out var count)
                ? value with { Roommates = count } : null);
        _body.Add(NativeTheme.FieldLabel(Sr5CareerFlowStrings.Text("Split cost with roommates")));
        var split = new Switch { IsToggled = draft.Split, AutomationId = "sr5-career-lifestyle-maintenance-split" }; _body.Add(split);
        _body.Add(NativeTheme.FieldLabel(Sr5CareerFlowStrings.Text("Use trust fund")));
        var trust = new Switch { IsToggled = draft.TrustFund, AutomationId = "sr5-career-lifestyle-maintenance-trust" }; _body.Add(trust);
        split.Toggled += (_, _) => { if (current() && !_busy && _draft is not null) _draft = _draft with { Split = split.IsToggled }; };
        trust.Toggled += (_, _) => { if (current() && !_busy && _draft is not null) _draft = _draft with { TrustFund = trust.IsToggled }; };
        AddSourceConfiguration(state, current);
        _body.Add(NativeTheme.Body("Review calculates the current interval cost from sources, settings and supported character effects. Nothing is saved until confirmation."));
        AddAction("Review lifestyle change", "sr5-career-lifestyle-maintenance-review", current, async token =>
        {
            if (_numberEdits.Any(pair => !pair.Value.Valid))
            {
                _notice = Sr5CareerFlowStrings.Text(_numberEdits.Any(pair => !pair.Value.Valid &&
                    pair.Key is "maintenance-percentage" or "maintenance-roommates")
                    ? "Enter a valid percentage and whole number of roommates."
                    : "Enter whole numbers for area, comforts, security and bonus lifestyle points.");
                return;
            }
            if (_draft is null) return;
            var result = await Coordinator.PreviewCareerLifestyleMaintenanceAsync(screen, _draft, current, token);
            if (!current()) return;
            _review = result?.Preview is not null ? result : null;
            _notice = _review is null ? Message(result?.Error) : null;
        }, "Reviewing lifestyle change…");
        AddAction("Cancel", "sr5-career-lifestyle-maintenance-draft-cancel", current, _ => { DiscardDraft(); return Task.CompletedTask; });
    }

    private void AddAction(string title, string id, Func<bool> current, Func<CancellationToken, Task> action,
        string? busyText = null, bool preserveCompletion = false)
    {
        var button = NativeTheme.SecondaryButton(title); button.AutomationId = id;
        button.Clicked += async (_, _) =>
        {
            if (!current() || _busy || _lifetime is not { IsCancellationRequested: false } lifetime) return;
            _busy = true;
            // Disable the form without rebuilding it or changing individual control
            // settings. Feedback and Back live outside this container.
            bool bodyEnabled = _body.IsEnabled;
            _body.IsEnabled = false;
            try { await RunAsync(async () =>
            {
                try
                {
                    if (current())
                    {
                        if (!preserveCompletion) _completion = null;
                        _notice = null; _readError = null;
                        if (busyText is not null) SetFeedback(busyText: busyText);
                        await action(lifetime.Token);
                    }
                }
                catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    if (current())
                    {
                        SetFeedback(busyText: "Checking the saved lifestyle change…");
                        _review = null;
                        _notice = PhoneStrings.Get("CareerLifestyleMaintenanceUnverified", "The result could not be checked. Check the original change before making another change.");
                        await LoadAsync(current, lifetime.Token);
                    }
                }
                finally { _busy = false; if (current()) SetFeedback(); }
            }); }
            finally { _busy = false; _body.IsEnabled = bodyEnabled; }
        };
        _body.Add(button);
    }

    // Display-only updates must not call Refresh: that would retire the action's Current callback.
    private void SetFeedback(bool loading = false, string? busyText = null)
    {
        _loadingStatus.IsVisible = loading;
        _busyStatus.Text = busyText ?? "";
        _busyStatus.IsVisible = busyText is not null;
        _feedback.IsVisible = _progress.IsRunning = loading || busyText is not null;
    }

    private async Task CompleteAsync(CareerLifestyleMaintenanceResolution? result, Func<bool> current, CancellationToken token)
    {
        if (!current() || token.IsCancellationRequested) return;
        if (result is null || !Coordinator.IsCareerSocialEntryCurrent(result.Entry)) { ClearState(); return; }
        _entry = result.Entry; _review = null; DiscardDraft();
        _completion = result.Status;
        _notice = null;
        SetFeedback(busyText: "Loading saved lifestyles…");
        await LoadAsync(current, token);
    }

    private static string Message(string? reason) => Sr5CareerFlowStrings.Text(reason switch
    {
        "lifestyle_maintenance_custom_or_advanced_read_only" or "lifestyle_maintenance_saved_mechanics_unresolved" =>
            "This saved lifestyle can only be viewed here because its options cannot be checked against the runner's current sources.",
        "lifestyle_maintenance_identity_ambiguous" => "This saved lifestyle cannot be safely selected for editing. It can only be viewed here.",
        "lifestyle_maintenance_source_or_effect_authority_unavailable" or "lifestyle_maintenance_conditional_cost_effect_read_only"
            or "lifestyle_maintenance_cost_effect_shape_unresolved" =>
            "The lifestyle price cannot be checked. Review the runner's rules, sources and cost modifiers. The saved lifestyle is unchanged.",
        "lifestyle_maintenance_standard_source_option_unavailable" or "lifestyle_maintenance_source_option_unavailable" =>
            "This lifestyle option is unavailable with the runner's current sources. Choose an available option.",
        "lifestyle_maintenance_no_change" => "The selected lifestyle options are unchanged.",
        "lifestyle_maintenance_service_unavailable" => "Lifestyle changes are unavailable in this installation.",
        "lifestyle_maintenance_journal_unavailable" => "Lifestyle changes are unavailable because this device cannot safely track saved changes.",
        "lifestyle_maintenance_metatype_or_trust_fund_source_unresolved" =>
            "The lifestyle price cannot be checked for this runner's metatype or trust fund. Review their sources. The saved lifestyle is unchanged.",
        "lifestyle_maintenance_source_changed" => "The runner's sources changed. Reopen this page to review the current price.",
        "lifestyle_current_write_admission_unavailable" or "lifestyle_current_route_unavailable" =>
            "Lifestyle changes are unavailable with this runner's current rules.",
        "lifestyle_current_mechanics_not_admitted" => "These lifestyle options are not supported by this runner's current rules. No change was saved.",
        "lifestyle_maintenance_source_period_unresolved" => "This lifestyle's payment period cannot be checked here.",
        "lifestyle_maintenance_interval_count_read_only" =>
            "To renew this lifestyle, use the payment action in Lifestyles. Editing keeps the number of saved intervals unchanged.",
        _ when reason?.StartsWith("creation-lifestyles-", StringComparison.Ordinal) == true =>
            "The lifestyle could not be reviewed. Check the name, source, percentage, roommates and trust fund eligibility.",
        _ => "This lifestyle change could not be reviewed. Reopen Lifestyles to check the current runner and saved changes."
    });
}
