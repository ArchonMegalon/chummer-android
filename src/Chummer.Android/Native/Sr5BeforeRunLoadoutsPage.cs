using Chummer.Contracts.Characters;

namespace Chummer.Android.Native;

public sealed class Sr5BeforeRunLoadoutsPage : NativePageBase
{
    private const int PageSize = 30;
    private readonly VerticalStackLayout _body = new() { Padding = new Thickness(20, 18, 20, 40), Spacing = 24 };
    private Sr5BeforeRunGearFrame _frame;
    private Sr5BeforeRunLoadoutReview? _review;
    private Guid? _selected;
    private string _name = "";
    private string? _message;
    private bool _working;
    private int _offset;
    private long _version;
    // Presenter refreshes can rebuild controls without changing the draft or its review.
    private long _renderVersion;
    private CancellationTokenSource? _pageLifetime;
    private readonly long _initialNavigationAppearance;
    private long _readAppearance;
    private Task? _appearanceRead;

    internal Sr5BeforeRunLoadoutsPage(RunnerSessionCoordinator coordinator, Sr5BeforeRunGearFrame frame) : base(coordinator)
    {
        _frame = frame;
        _initialNavigationAppearance = CaptureAppearanceGeneration() + 1;
        Title = WizardStrings.Get("RunPrep.Loadouts.PageTitle", "Before run · loadout presets");
        AutomationId = "sr5-before-run-loadouts2510";
        Content = new ScrollView { Content = _body };
    }
    protected override Task PrepareForAppearanceRefreshAsync(CancellationToken cancellationToken)
    {
        _pageLifetime?.Cancel(); _pageLifetime?.Dispose();
        _pageLifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        ResetDraft();
        _readAppearance = CaptureAppearanceGeneration();
        _appearanceRead = null;
        return EnsureAppearanceReadAsync(_readAppearance);
    }

    // Appearance may precede stack publication. Both paths join one initial read.
    internal async Task CompleteInitialNavigationAsync()
    {
        long appearance = _initialNavigationAppearance;
        if (!IsCurrentAppearanceGeneration(appearance)) return;
        await EnsureAppearanceReadAsync(appearance);
        if (IsCurrentAppearanceGeneration(appearance) && Current()
            && Coordinator.IsBeforeRunGearCurrent(_frame, requireRevision: false))
            await RefreshAfterBackgroundReadAsync(appearance);
    }

    private Task EnsureAppearanceReadAsync(long appearance)
    {
        if (appearance != _readAppearance || !Current()
            || !Coordinator.IsBeforeRunGearCurrent(_frame, requireRevision: false)) return Task.CompletedTask;
        return _appearanceRead ??= ReadAppearanceAsync();
    }

    private async Task ReadAppearanceAsync()
    {
        long appearance = CaptureAppearanceGeneration();
        _working = true;
        Refresh();
        try { await ReloadAsync(); }
        finally
        {
            if (IsCurrentAppearanceGeneration(appearance))
            { _working = false; if (Current()) Refresh(); }
        }
    }
    protected override void OnDisappearing()
    {
        ResetDraft();
        _pageLifetime?.Cancel(); _pageLifetime?.Dispose(); _pageLifetime = null;
        _working = false;
        base.OnDisappearing();
    }
    private CancellationToken PageToken => _pageLifetime?.Token ?? new CancellationToken(true);
    private bool Current() => _pageLifetime is { IsCancellationRequested: false }
        && Navigation.ModalStack.Count == 0 && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this);

    protected override void Refresh()
    {
        long render = ++_renderVersion;
        _body.Clear();
        var title = NativeTheme.Title(WizardStrings.Get("RunPrep.Loadouts.Title", "Loadout presets"));
        SemanticProperties.SetHeadingLevel(title, SemanticHeadingLevel.Level1);
        _body.Add(new VerticalStackLayout
        {
            Spacing = 8,
            Children = { title, NativeTheme.Body(WizardStrings.Get("RunPrep.Loadouts.Intro", "Save this runner’s equipment as a preset, or review and confirm a saved preset. Nuyen and Karma stay unchanged.")) }
        });
        if (!Coordinator.IsBeforeRunLoadoutIdentityCurrent(_frame))
        {
            ResetDraft();
            _body.Add(NativeTheme.Body(PreferencesSr5CareerCheckpointOwnerAuthority.IsUnavailable
                ? WizardStrings.CareerStorageUnavailable
                : Sr5CareerFlowStrings.Text("The runner or account changed. Return to Before the run and reopen gear.")));
            return;
        }
        if (_working || _message is not null)
        {
            var status = new VerticalStackLayout { Spacing = 8 };
            if (_working)
            {
                string progress = Sr5CareerFlowStrings.Text("Loading or saving…");
                status.Add(NativeTheme.LoadingIndicator("loadouts2510-progress", progress));
                status.Add(NativeTheme.Body(progress));
            }
            if (_message is not null) status.Add(NativeTheme.Body(_message));
            _body.Add(status);
        }
        // A blocked catalog exposes only retry; retained operations still need the revision gate.
        if (!Coordinator.IsBeforeRunGearCurrent(_frame)
            && (_frame.Blocker is null || _frame.Retained is not null))
        {
            if (_review is not null) InvalidateReview();
            var message = NativeTheme.Body(Sr5CareerFlowStrings.Text(
                "This runner has changed. Refresh presets, then review your changes again before saving."));
            message.AutomationId = "loadouts2510-revision-changed";
            message.FontAutoScalingEnabled = true;
            _body.Add(message);
            AddButton(Sr5CareerFlowStrings.Text("Refresh presets"), "loadouts2510-refresh",
                ReloadAsync, requireRevision: false);
            return;
        }
        if (_frame.Retained is { } retained)
        {
            var (question, checkAction) = Sr5BeforeRunGearRecoveryText.Describe(retained.Command);
            var recovery = new VerticalStackLayout { Spacing = 8 };
            recovery.Add(SectionHeading(question));
            string? presetDescription = null;
            string? newNameDescription = null;
            if (retained.Command.Loadout is { } plan)
            {
                string? previousName = plan.BeforePresets.FirstOrDefault(p => p.Id == plan.Selection.PresetId)?.Name;
                string? presetName = plan.Selection.Action == CharacterCareerLoadoutAction.Rename
                    ? previousName : plan.Selection.Name ?? previousName;
                if (!string.IsNullOrEmpty(presetName))
                    recovery.Add(NativeTheme.Body(presetDescription = Sr5CareerFlowStrings.Format("Preset: {0}", presetName)));
                if (plan.Selection.Action == CharacterCareerLoadoutAction.Rename && !string.IsNullOrEmpty(plan.Selection.Name))
                    recovery.Add(NativeTheme.Body(newNameDescription = Sr5CareerFlowStrings.Format("New preset name: {0}", plan.Selection.Name)));
            }
            recovery.Add(NativeTheme.Body(Sr5CareerFlowStrings.Text("Check whether this earlier change completed before making another change.")));
            recovery.Add(NativeTheme.Body(Sr5CareerFlowStrings.Text("This check only reads the result of that earlier change. It cannot submit the change again. You can close this page and check later.")));
            AddButton(checkAction, "loadouts2510-check-original", async () =>
            {
                long version = _version;
                var result = await Coordinator.ResolveBeforeRunGearAsync(_frame, PageToken);
                if (!Current() || version != _version
                    || !Coordinator.IsBeforeRunGearCurrent(_frame, requireRevision: false)) return;
                _message = string.Join("\n", new[] { question, presetDescription, newNameDescription,
                    Sr5BeforeRunGearRecoveryText.RecoveryResult(result.Resolved, result.Applied, result.Message) }
                    .Where(line => line is not null));
                await ReloadAsync();
            }, container: recovery);
            _body.Add(recovery);
            return;
        }
        if (_working && _frame.Catalog?.Loadouts is null)
        {
            return;
        }
        if (_frame.Blocker is not null || _frame.Catalog?.Loadouts is not { } catalog)
        {
            var recovery = new VerticalStackLayout { Spacing = 8 };
            recovery.Add(SectionHeading(Sr5CareerFlowStrings.Text("Presets unavailable")));
            recovery.Add(NativeTheme.Body(_frame.Blocker ?? _frame.Catalog?.LoadoutError ?? Sr5CareerFlowStrings.Text("Equipment could not be loaded. Reload the presets to try again.")));
            AddButton(Sr5CareerFlowStrings.Text("Reload presets"), "loadouts2510-reload", ReloadAsync, container: recovery, requireRevision: false);
            _body.Add(recovery);
            return;
        }
        var inventoryLabels = CreateInventoryLabels(catalog);
        var options = CreateOptions(catalog, inventoryLabels);
        if (_review is { } review)
        {
            _body.Add(SectionHeading("Review preset changes"));
            if (review.Review.Plan is { } plan)
            {
                if (plan.Selection.Action == CharacterCareerLoadoutAction.Rename
                    && options.FirstOrDefault(p => p.Preset.Id == plan.Selection.PresetId) is { } renamed)
                    _body.Add(PresetSummary("Selected preset", renamed.Label));
                _body.Add(PresetSummary("Preset change", $"{plan.Selection.Action}: {plan.Selection.Name ?? options.FirstOrDefault(p => p.Preset.Id == plan.Selection.PresetId)?.Label}\n{plan.Changes.Count} equipment changes. All listed changes will be saved together."));
                AddReviewBlockers(review.Review.Blockers);
                AddLines(plan.Changes.Select(c => $"{inventoryLabels.GetValueOrDefault(c.Before.Item.Identity, c.Before.DisplayPath)}: {(c.Before.Item.Equipped == true ? "equipped" : "unequipped")} → {(c.Equipped ? "equipped" : "unequipped")}").ToArray());
            }
            else AddReviewBlockers(review.Review.Blockers);
            if (review.Review.NoOp) _body.Add(NativeTheme.Body("This preset already matches your equipment."));
            var actions = new VerticalStackLayout { Spacing = 8 };
            actions.Add(NativeTheme.Body("Confirm and save submits the reviewed preset changes. Cancel review returns to the preset choices without submitting them."));
            if (review.Command is { } command)
                AddButton("Confirm and save", "loadouts2510-confirm", async () =>
                {
                    _review = null;
                    long version = _version;
                    var result = await Coordinator.CommitBeforeRunGearAsync(_frame, command, PageToken,
                        () => version == Volatile.Read(ref _version) && Current());
                    if (!Current() || version != _version
                        || !Coordinator.IsBeforeRunGearCurrent(_frame, requireRevision: false)) return;
                    _message = result.Resolved && result.Applied ? Sr5CareerFlowStrings.Text("Preset saved. Nuyen and Karma are unchanged.") : result.Message;
                    await ReloadAsync();
                }, primary: true, container: actions);
            AddButton("Cancel review", "loadouts2510-cancel", () => { _review = null; _offset = 0; return Task.CompletedTask; }, container: actions);
            _body.Add(actions);
            return;
        }
        int selectedIndex = Array.FindIndex(options, p => p.Preset.Id == _selected);
        if (selectedIndex < 0) _selected = null;
        long controlVersion = _version;
        if (options.Length > 0)
        {
            var selection = new VerticalStackLayout { Spacing = 8 };
            selection.Add(SectionHeading("Choose a preset"));
            selection.Add(NativeTheme.FieldLabel("Saved loadout preset"));
            var picker = new Picker { Title = "Saved loadout presets", AutomationId = "loadouts2510-presets",
                ItemsSource = options, ItemDisplayBinding = new Binding(nameof(PresetOption.Label)),
                SelectedIndex = selectedIndex, IsEnabled = !_working,
                FontSize = 16, FontAutoScalingEnabled = true, MinimumHeightRequest = 52 };
            picker.SetAppThemeColor(Picker.BackgroundColorProperty, NativeTheme.Surface, NativeTheme.DarkSurface);
            picker.SetAppThemeColor(Picker.TextColorProperty, NativeTheme.Text, NativeTheme.DarkText);
            picker.SetAppThemeColor(Picker.TitleColorProperty, NativeTheme.Muted, NativeTheme.DarkMuted);
            SemanticProperties.SetDescription(picker, selectedIndex >= 0
                ? Sr5CareerFlowStrings.Format("Saved loadout preset: {0}", options[selectedIndex].Label)
                : Sr5CareerFlowStrings.Text("Saved loadout preset"));
            SemanticProperties.SetHint(picker, "Selecting a preset fills its name. Review an action before confirming any change.");
            picker.SelectedIndexChanged += (_, _) =>
            {
                if (_working || render != _renderVersion || controlVersion != _version
                    || !Current() || !Coordinator.IsBeforeRunGearCurrent(_frame)) return;
                _selected = picker.SelectedIndex >= 0 ? options[picker.SelectedIndex].Preset.Id : null;
                _name = picker.SelectedIndex >= 0 ? options[picker.SelectedIndex].Preset.Name : "";
                _offset = 0; Interlocked.Increment(ref _version); Refresh();
            };
            selection.Add(picker);
            _body.Add(selection);
            _body.Add(PresetSummary("Selected preset", selectedIndex >= 0 ? options[selectedIndex].Label : "No preset selected"));
        }
        var nameField = new VerticalStackLayout { Spacing = 4 };
        nameField.Add(NativeTheme.FieldLabel("Loadout preset name"));
        var name = NativeTheme.TextField("loadouts2510-name", _name, "Preset name (1–80 characters)");
        name.MaxLength = 80;
        name.IsEnabled = !_working;
        name.ClearButtonVisibility = ClearButtonVisibility.Never;
        name.FontAutoScalingEnabled = true;
        SemanticProperties.SetDescription(name, "Loadout preset name");
        SemanticProperties.SetHint(name, "1 to 80 characters. Used when saving current equipment or renaming the selected preset.");
        name.TextChanged += (_, e) =>
        {
            if (!_working && render == _renderVersion && controlVersion == _version
                && Current() && Coordinator.IsBeforeRunGearCurrent(_frame))
                _name = e.NewTextValue ?? "";
        };
        nameField.Add(name);
        _body.Add(nameField);
        var saveActions = new VerticalStackLayout { Spacing = 8 };
        saveActions.Add(NativeTheme.FieldLabel("Save current equipment as a preset"));
        AddButton("Review saving current equipment", "loadouts2510-save", () => ReviewAsync(new(CharacterCareerLoadoutAction.Save, Guid.NewGuid(), _name.Trim())), container: saveActions);
        _body.Add(saveActions);
        if (options.Length > 0)
        {
            var presetActions = new VerticalStackLayout { Spacing = 8 };
            presetActions.Add(NativeTheme.FieldLabel("Selected preset actions"));
            if (!_selected.HasValue) presetActions.Add(NativeTheme.Body("Select a saved preset to apply, rename or delete it."));
            AddButton("Review applying selected preset", "loadouts2510-apply", () => ReviewAsync(new(CharacterCareerLoadoutAction.Apply, _selected!.Value)), _selected.HasValue, container: presetActions);
            AddButton("Review renaming selected preset", "loadouts2510-rename", () => ReviewAsync(new(CharacterCareerLoadoutAction.Rename, _selected!.Value, _name.Trim())), _selected.HasValue, container: presetActions);
            AddButton("Review deleting selected preset", "loadouts2510-delete", () => ReviewAsync(new(CharacterCareerLoadoutAction.Delete, _selected!.Value)), _selected.HasValue, container: presetActions);
            _body.Add(presetActions);
        }
        _body.Add(SectionHeading($"Current inventory ({catalog.Inventory.Count})"));
        AddLines(catalog.Inventory.Select(n => $"{inventoryLabels[n.Item.Identity]}: {(n.Item.Equipped is null ? "equipment changes unavailable" : n.Item.Equipped.Value ? "equipped" : "unequipped")}{(n.Limitation is null ? "" : ". " + n.Limitation)}").ToArray());
    }

    private static Dictionary<string, string> CreateInventoryLabels(CharacterCareerLoadoutCatalog catalog)
    {
        var labels = catalog.Inventory.ToDictionary(node => node.Item.Identity,
            node => node.Gear?.LabelFor(node.DisplayPath) ?? node.DisplayPath, StringComparer.Ordinal);
        foreach (var group in catalog.Inventory.GroupBy(node => labels[node.Item.Identity], StringComparer.Ordinal))
        {
            if (group.Count() < 2) continue;
            // Canonical identities keep copy numbers independent of state and incoming row order.
            var copies = group.OrderBy(node => node.Item.Identity, StringComparer.Ordinal).ToArray();
            for (int copy = 0; copy < copies.Length; copy++)
                labels[copies[copy].Item.Identity] = Sr5CareerFlowStrings.Format(
                    "{0} · Copy {1} of {2}", group.Key, copy + 1, copies.Length);
        }
        return labels;
    }

    private sealed record PresetOption(CharacterCareerLoadoutPreset Preset, string Label);

    private static PresetOption[] CreateOptions(CharacterCareerLoadoutCatalog catalog,
        IReadOnlyDictionary<string, string> inventoryLabels)
    {
        var options = catalog.Presets.Select(preset => new PresetOption(preset, preset.Name)).ToArray();
        foreach (var names in options.Select((option, index) => (option, index))
            .GroupBy(item => item.option.Preset.Name.Trim(), StringComparer.OrdinalIgnoreCase))
        {
            if (names.Count() < 2) continue;
            // Prefer a difference between the presets over a shared equipped item.
            var differences = names.SelectMany(item => item.option.Preset.Items)
                .Where(item => item.Equipped.HasValue)
                .GroupBy(item => item.Identity, StringComparer.Ordinal)
                .Where(group => group.Any(i => i.Equipped == true) && group.Any(i => i.Equipped == false))
                .Select(group => group.Key).ToHashSet(StringComparer.Ordinal);
            foreach (var cues in names.Select(item => (item.option, item.index, Cue: EquipmentCue(item.option.Preset, inventoryLabels, differences)))
                .GroupBy(item => item.Cue, StringComparer.OrdinalIgnoreCase))
            {
                // Stable IDs order indistinguishable cues, never the incoming catalog order.
                var copies = cues.OrderBy(item => item.option.Preset.Id).ToArray();
                for (int copy = 0; copy < copies.Length; copy++)
                {
                    var (option, index, cue) = copies[copy];
                    string label = cue.Length == 0 ? option.Label : $"{option.Label} · {cue}";
                    if (copies.Length > 1)
                        label = Sr5CareerFlowStrings.Format("{0} · Preset {1} of {2}", label, copy + 1, copies.Length);
                    options[index] = option with { Label = label };
                }
            }
        }
        return options;

        static string EquipmentCue(CharacterCareerLoadoutPreset preset,
            IReadOnlyDictionary<string, string> displayPaths, HashSet<string> differences)
        {
            var equipment = preset.Items.Where(item => item.Equipped.HasValue)
                .Select(item => (item.Equipped, Path: displayPaths.GetValueOrDefault(item.Identity), Differs: differences.Contains(item.Identity)))
                .Where(item => !string.IsNullOrWhiteSpace(item.Path))
                .OrderByDescending(item => item.Differs).ThenByDescending(item => item.Equipped)
                .ThenBy(item => item.Path, StringComparer.Ordinal).FirstOrDefault();
            return equipment.Path is null ? "" : Sr5CareerFlowStrings.Format(
                equipment.Equipped == true ? "Equipped: {0}" : "Unequipped: {0}", equipment.Path);
        }
    }

    private void AddLines(IReadOnlyList<string> lines)
    {
        var group = new VerticalStackLayout { Spacing = 8 };
        _body.Add(group);
        _offset = Math.Clamp(_offset, 0, Math.Max(0, lines.Count - 1));
        foreach (var line in lines.Skip(_offset).Take(PageSize))
        {
            var row = NativeTheme.Body(line);
            row.LineBreakMode = LineBreakMode.CharacterWrap;
            group.Add(row);
        }
        if (lines.Count <= PageSize) return;
        group.Add(NativeTheme.Body($"Showing {_offset + 1}–{Math.Min(_offset + PageSize, lines.Count)} of {lines.Count}"));
        AddButton("Previous items", "loadouts2510-previous", () => { _offset = Math.Max(0, _offset - PageSize); return Task.CompletedTask; }, _offset > 0, container: group);
        AddButton("Next items", "loadouts2510-next", () => { _offset += PageSize; return Task.CompletedTask; }, _offset + PageSize < lines.Count, container: group);
    }
    private static Label SectionHeading(string text)
    {
        var heading = NativeTheme.Title(text, 20);
        SemanticProperties.SetHeadingLevel(heading, SemanticHeadingLevel.Level2);
        return heading;
    }
    private static Border PresetSummary(string label, string description)
    {
        var name = NativeTheme.Body(description);
        name.LineBreakMode = LineBreakMode.CharacterWrap;
        var details = new VerticalStackLayout { Spacing = 8 };
        details.Add(NativeTheme.FieldLabel(label));
        details.Add(name);
        var costs = new VerticalStackLayout { Spacing = 4, Margin = new Thickness(0, 8, 0, 0) };
        costs.Add(NativeTheme.FieldLabel("Cost of preset changes"));
        costs.Add(NativeTheme.Body("Nuyen: unchanged\nKarma: unchanged"));
        details.Add(costs);
        return NativeTheme.Card(details);
    }
    private void AddReviewBlockers(IReadOnlyList<string> blockers)
    {
        if (blockers.Count == 0) return;
        var group = new VerticalStackLayout { Spacing = 8 };
        group.Add(SectionHeading("Changes unavailable"));
        foreach (var blocker in blockers)
        {
            var message = NativeTheme.Body(blocker);
            message.LineBreakMode = LineBreakMode.CharacterWrap;
            group.Add(message);
        }
        _body.Add(group);
    }
    private async Task ReviewAsync(CharacterCareerLoadoutSelection selection)
    {
        long version = _version;
        _message = null;
        try
        {
            var review = await Coordinator.ReviewBeforeRunLoadoutAsync(_frame, selection, PageToken);
            if (Current() && version == _version && Coordinator.IsBeforeRunGearCurrent(_frame))
            {
                _review = review;
                _offset = 0;
            }
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // This gesture cannot commit. Retire the failed preview without making
            // another automatic read or replacing the user's draft with a stale one.
            if (!Current() || version != _version || !Coordinator.IsBeforeRunGearCurrent(_frame)) return;
            InvalidateReview();
            _frame = _frame with
            {
                Catalog = null,
                Blocker = Sr5CareerFlowStrings.Text("Couldn’t review this preset. Nothing was saved. Reload presets and try again.")
            };
        }
    }
    private async Task ReloadAsync()
    {
        if (!Current() || !Coordinator.IsBeforeRunGearCurrent(_frame, requireRevision: false)) return;
        // The requested revision may be newer than the cached frame; keep its own authority through completion.
        var request = Coordinator.CaptureBeforeRunEntry();
        if (request is null || request.Owner != _frame.Owner
            || !request.Runner.SameSelection(_frame.Selection)) return;
        // A read may adopt a newer revision, but never an earlier review or its controls.
        InvalidateReview();
        long version = _version;
        long appearance = CaptureAppearanceGeneration();
        try
        {
            var frame = await Coordinator.PrepareBeforeRunGearAsync(request, PageToken);
            if (Current() && version == _version && IsCurrentAppearanceGeneration(appearance)
                && frame.Owner == _frame.Owner && frame.Selection.SameSelection(_frame.Selection)
                && Coordinator.IsBeforeRunGearCurrent(frame))
            {
                _frame = frame;
                if (frame.Blocker is not null || (frame.Retained is null && frame.Catalog?.Loadouts is null))
                    _message = null;
            }
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // The coordinator also throws for stale reads. Only a still-current request may publish a failure.
            if (Current() && version == _version && IsCurrentAppearanceGeneration(appearance)
                && Coordinator.IsBeforeRunEntryCurrent(request)
                && Coordinator.IsBeforeRunGearCurrent(_frame, requireRevision: false))
            {
                // Keep original-operation recovery, but never expose the previous catalog after a failed read.
                _frame = _frame with { Catalog = null, Blocker = Sr5CareerFlowStrings.Text("Equipment could not be loaded. Reload the presets to try again.") };
                _message = null;
            }
        }
    }
    private void InvalidateReview()
    {
        _review = null;
        _offset = 0;
        Interlocked.Increment(ref _version);
    }
    private void ResetDraft()
    {
        InvalidateReview();
        _message = null;
        _selected = null;
        _name = "";
    }
    private void AddButton(string title, string id, Func<Task> action, bool enabled = true,
        bool primary = false, VerticalStackLayout? container = null, bool requireRevision = true)
    {
        var button = primary ? NativeTheme.PrimaryButton(title) : NativeTheme.SecondaryButton(title);
        button.AutomationId = id; button.IsEnabled = enabled && !_working;
        button.FontAutoScalingEnabled = true;
        button.MinimumWidthRequest = 48;
        SemanticProperties.SetDescription(button, title);
        long version = _version;
        long render = _renderVersion;
        button.Clicked += async (_, _) =>
        {
            if (!enabled || _working || render != _renderVersion || version != _version || !Current()) return;
            if (!Coordinator.IsBeforeRunGearCurrent(_frame, requireRevision))
            {
                InvalidateReview();
                Refresh();
                return;
            }
            long appearance = CaptureAppearanceGeneration();
            _working = true; Refresh();
            try { await action(); }
            catch (OperationCanceledException) when (!Current() || !IsCurrentAppearanceGeneration(appearance)) { }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                if (Current() && IsCurrentAppearanceGeneration(appearance))
                {
                    InvalidateReview();
                    _message = Sr5CareerFlowStrings.Text("The review or result is unavailable. Reload to inspect the original operation before trying another change.");
                    if (requireRevision)
                        try { await ReloadAsync(); } catch (Exception failure) when (failure is not OutOfMemoryException) { }
                }
            }
            finally
            {
                if (IsCurrentAppearanceGeneration(appearance))
                {
                    _working = false; Interlocked.Increment(ref _version); if (Current()) Refresh();
                }
            }
        };
        (container ?? _body).Add(button);
    }
}
