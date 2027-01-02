using Chummer.Contracts.Characters;

namespace Chummer.Android.Native;

public sealed class Sr5BeforeRunGearPage : NativePageBase
{
    private sealed record Option(CharacterGearEquipmentState Node, string Label);
    private readonly VerticalStackLayout _body = new() { Padding = new Thickness(20, 18, 20, 40), Spacing = 14 };
    private readonly bool _showArmor;
    private Sr5BeforeRunGearFrame _frame;
    private CharacterCareerGearEquipmentCommand? _review;
    private CharacterGearEquipmentIdentity? _selectedIdentity;
    private int _selected;
    private bool _working;
    private string? _workingStatus;
    private bool _loading;
    private bool _reloadFailed;
    private long _callbackVersion;
    private long _pickerVersion;
    private string? _message;
    private CancellationTokenSource? _pageLifetime;
    private readonly long _initialNavigationAppearance;
    private long _readAppearance;
    private Task? _appearanceRead;

    protected override Task PrepareForAppearanceRefreshAsync(CancellationToken cancellationToken)
    {
        _pageLifetime?.Cancel();
        _pageLifetime?.Dispose();
        _pageLifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        Interlocked.Increment(ref _callbackVersion);
        _readAppearance = CaptureAppearanceGeneration();
        _appearanceRead = null;
        return EnsureAppearanceReadAsync(_readAppearance);
    }

    // PushAsync can invoke OnAppearing before this page is the stack top.
    // Share the first read with navigation completion; returning reads normally.
    internal async Task CompleteInitialNavigationAsync()
    {
        long appearance = _initialNavigationAppearance;
        if (!IsCurrentAppearanceGeneration(appearance)) return;
        await EnsureAppearanceReadAsync(appearance);
        if (IsCurrentAppearanceGeneration(appearance) && CanUsePage()
            && Coordinator.IsBeforeRunGearCurrent(_frame, requireRevision: false))
            await RefreshAfterBackgroundReadAsync(appearance);
    }

    private Task EnsureAppearanceReadAsync(long appearance)
    {
        if (appearance != _readAppearance || !CanUsePage()
            || !Coordinator.IsBeforeRunGearCurrent(_frame, requireRevision: false)) return Task.CompletedTask;
        if (_review is not null && !Coordinator.IsBeforeRunGearCurrent(_frame))
            InvalidateReview();
        // A reconstructed/reopened page reads retained custody, never a permit.
        return _appearanceRead ??= _review is null ? ReadAppearanceAsync() : Task.CompletedTask;
    }

    private async Task ReadAppearanceAsync()
    {
        long appearance = CaptureAppearanceGeneration();
        _message = null;
        _workingStatus = null;
        _working = true;
        Refresh();
        try { await ReloadSameSelectionAsync(); }
        finally
        {
            if (IsCurrentAppearanceGeneration(appearance))
            { _working = false; if (CanUsePage()) Refresh(); }
        }
    }

    internal Sr5BeforeRunGearPage(RunnerSessionCoordinator coordinator, Sr5BeforeRunGearFrame frame,
        CharacterCareerGearEquipmentCommand? review = null, bool showArmor = false) : base(coordinator)
    {
        _frame = frame;
        _initialNavigationAppearance = CaptureAppearanceGeneration() + 1;
        _review = review;
        _selectedIdentity = review?.Before?.Identity ?? frame.Retained?.Command.Before?.Identity
            ?? (showArmor ? null : frame.LastSavedEquipment);
        _showArmor = showArmor;
        Title = showArmor ? Sr5CareerFlowStrings.Text("Armor") : WizardStrings.Get("RunPrep.Gear.Title", "Owned gear");
        AutomationId = showArmor ? "sr5-before-run-armor-list" : "sr5-before-run-gear1946";
        Content = new ScrollView { Content = _body };
    }

    protected override void OnDisappearing()
    {
        Interlocked.Increment(ref _callbackVersion);
        _pageLifetime?.Cancel();
        _pageLifetime?.Dispose();
        _pageLifetime = null;
        _review = null;
        _loading = false;
        _working = false;
        _workingStatus = null;
        // Leaving does not cancel or retire a potentially executed operation.
        base.OnDisappearing();
    }

    protected override void Refresh()
    {
        long pickerVersion = Interlocked.Increment(ref _pickerVersion);
        _body.Clear();
        _body.Add(NativeTheme.Title(_showArmor ? Sr5CareerFlowStrings.Text("Armor") : WizardStrings.Get("RunPrep.Gear.Title", "Owned gear")));
        _body.Add(NativeTheme.Body(_showArmor
            ? Sr5CareerFlowStrings.Text("Choose worn armor and review the change before saving.")
            : WizardStrings.Get("RunPrep.Gear.Intro", "Choose gear to equip, then review before saving. Nuyen, Karma and expenses stay unchanged.")));
        // Never render retained runner data after owner/workspace admission ends.
        if (!Coordinator.IsBeforeRunGearCurrent(_frame, requireRevision: false))
        {
            _body.Add(NativeTheme.Body(Sr5CareerFlowStrings.Text("The runner or account changed. Return to Before the run and reopen gear.")));
            return;
        }
        // The operation result and the following inventory read can succeed independently.
        if (_message is not null) _body.Add(NativeTheme.Body(_message));
        if (_reloadFailed && !_loading)
            _body.Add(NativeTheme.Body(Sr5CareerFlowStrings.Text("Gear could not be loaded. Try again.")));
        if (_loading)
        {
            string status = Sr5CareerFlowStrings.Text(_showArmor
                ? (_frame.Catalog is null ? "Loading armor." : "Refreshing armor.")
                : (_frame.Catalog is null ? "Loading owned gear." : "Refreshing owned gear."));
            _body.Add(NativeTheme.LoadingIndicator("gear1946-progress", status));
            _body.Add(NativeTheme.Body(status));
            if (_frame.Catalog is null) return;
        }
        if (!Coordinator.IsBeforeRunGearCurrent(_frame))
        {
            if (_review is not null) InvalidateReview();
            if (Coordinator.IsBeforeRunGearCurrent(_frame, requireRevision: false))
            {
                var message = NativeTheme.Body(Sr5CareerFlowStrings.Text("This runner has changed. Refresh gear before reviewing another change."));
                message.AutomationId = "gear1946-revision-changed";
                _body.Add(message);
                AddButton(Sr5CareerFlowStrings.Text("Refresh gear"), "gear1946-refresh", ReloadAsync,
                    requireRevision: false, requiresFreshRead: false);
            }
            else
                _body.Add(NativeTheme.Body("The runner or account changed. Return to Before the run and reopen gear."));
            return;
        }
        if (_working && !_loading && _workingStatus is { } progress && CanUsePage())
        {
            _body.Add(NativeTheme.LoadingIndicator("gear1946-action-progress", progress));
            _body.Add(NativeTheme.Body(progress));
        }
        if (_reloadFailed)
        {
            var readOnly = NativeTheme.Body(Sr5CareerFlowStrings.Text("Gear is read-only until a refresh succeeds."));
            readOnly.AutomationId = "gear1946-read-only";
            _body.Add(readOnly);
            AddButton(Sr5CareerFlowStrings.Text("Refresh gear"), "gear1946-refresh", ReloadAsync,
                requireRevision: false, requiresFreshRead: false);
            // The prior frame can still hold an already settled command or the pre-save equipment.
            if (_frame.Catalog is null || _message is not null) return;
        }
        if (_frame.Blocker is { } blocker)
        {
            _body.Add(NativeTheme.Body(blocker));
            AddButton(Sr5CareerFlowStrings.Text("Refresh gear"), "gear1946-read-status", ReloadAsync, requiresFreshRead: false);
            return;
        }
        if (_frame.Retained is { } retained)
        {
            var (description, checkLabel) = Sr5BeforeRunGearRecoveryText.Describe(retained.Command);
            _body.Add(NativeTheme.Body(description));
            _body.Add(NativeTheme.Body(Sr5CareerFlowStrings.Text("This check only reads the result of that earlier change. It cannot submit the change again. You can close this page and check later.")));
            AddButton(checkLabel, "gear1946-check-original", async () =>
            {
                long appearance = CaptureAppearanceGeneration();
                var result = await Coordinator.ResolveBeforeRunGearAsync(_frame, PageToken);
                if (!IsCurrentAppearanceGeneration(appearance) || !CanUsePage()
                    || !Coordinator.IsBeforeRunGearCurrent(_frame, requireRevision: false)) return;
                _message = Sr5BeforeRunGearRecoveryText.RecoveryResult(result.Resolved, result.Applied, result.Message);
                await ReloadSameSelectionAsync();
            }, progress: Sr5CareerFlowStrings.Text("Checking the earlier gear change."), requiresFreshRead: false);
            return;
        }
        if (_review is { } review)
        {
            string label = CreateOptions(_frame.Catalog?.Nodes ?? [review.Before!])
                .FirstOrDefault(option => CharacterGearEquipmentRules.IdentityEquals(option.Node.Identity, review.Before!.Identity))
                ?.Label ?? review.Before!.DisplayPath;
            _body.Add(NativeTheme.Title("Review gear change"));
            _body.Add(NativeTheme.Body($"{label}\nEquipped: {(review.Before!.Equipped ? "Yes" : "No")} → {(review.Request.Equipped ? "Yes" : "No")}\nNuyen: unchanged · Karma: unchanged · Expenses: unchanged"));
            AddButton("Confirm and save", "gear1946-confirm", async () =>
            {
                // Freeze the actual reviewed command before awaiting custody/dispatch.
                _review = null;
                long version = Volatile.Read(ref _callbackVersion);
                long appearance = CaptureAppearanceGeneration();
                var result = await Coordinator.CommitBeforeRunGearAsync(_frame, review, PageToken,
                    () => version == Volatile.Read(ref _callbackVersion));
                if (!IsCurrentAppearanceGeneration(appearance) || !CanUsePage()
                    || !Coordinator.IsBeforeRunGearCurrent(_frame, requireRevision: false)) return;
                _message = result.Message;
                await ReloadSameSelectionAsync();
            }, progress: Sr5CareerFlowStrings.Text("Saving the gear change."));
            AddButton("Cancel review", "gear1946-cancel-review", () => { _review = null; return Task.CompletedTask; });
            return;
        }
        if (_showArmor)
        {
            AddArmorChoices();
            return;
        }
        if (_frame.Catalog is not { Nodes.Count: > 0 } catalog)
        { _body.Add(NativeTheme.Body(Sr5CareerFlowStrings.Text("No gear is available to equip for this runner."))); return; }
        var options = CreateOptions(catalog.Nodes);
        if (_selectedIdentity is { } identity)
            _selected = Array.FindIndex(options, option => CharacterGearEquipmentRules.IdentityEquals(option.Node.Identity, identity));
        else if (_selected >= 0 && _selected < options.Length)
            // Once shown, even the default first row belongs to this identity.
            _selectedIdentity = options[_selected].Node.Identity;
        else
            _selected = -1;
        var picker = new Picker { Title = WizardStrings.Get("RunPrep.Gear.Title", "Owned gear"), ItemsSource = options, ItemDisplayBinding = new Binding(nameof(Option.Label)),
            SelectedIndex = _selected, AutomationId = "gear1946-chooser", IsEnabled = !_working && !_loading && !_reloadFailed,
            FontAutoScalingEnabled = true, MinimumHeightRequest = 48 };
        long callbackVersion = _callbackVersion;
        picker.SelectedIndexChanged += (_, _) =>
        {
            if (_working || _loading || _reloadFailed || pickerVersion != _pickerVersion || callbackVersion != _callbackVersion
                || picker.SelectedIndex < 0 || picker.SelectedIndex >= options.Length
                || !CanUsePage() || !Coordinator.IsBeforeRunGearCurrent(_frame)) return;
            _selected = picker.SelectedIndex;
            _selectedIdentity = options[_selected].Node.Identity;
            Interlocked.Increment(ref _callbackVersion);
            _review = null;
            Refresh();
        };
        _body.Add(picker);
        if (_selected < 0)
        {
            _body.Add(NativeTheme.Body(Sr5CareerFlowStrings.Text("Choose an item from the updated gear list.")));
            return;
        }
        var selected = options[_selected].Node;
        if (!_working && !_loading && !_reloadFailed && _message is null && _frame.LastSavedEquipment is { } saved
            && CharacterGearEquipmentRules.IdentityEquals(saved, selected.Identity))
        {
            var status = NativeTheme.Body(Sr5CareerFlowStrings.Text(selected.Equipped
                ? "Saved · Equipped" : "Saved · Unequipped"));
            status.AutomationId = "gear1946-saved-result";
            _body.Add(status);
        }
        else
            _body.Add(NativeTheme.Body($"Currently equipped: {(selected.Equipped ? "Yes" : "No")}"));
        if (!selected.CanChangeEquip)
            _body.Add(NativeTheme.Body("Included gear and gear loaded into a weapon cannot be equipped or unequipped here."));
        AddButton("Review equipping", "gear1946-review-yes",
            () => ReviewAsync(selected, true), selected.CanChangeEquip && !selected.Equipped,
            progress: Sr5CareerFlowStrings.Text("Reviewing the gear change."));
        AddButton("Review unequipping", "gear1946-review-no",
            () => ReviewAsync(selected, false), selected.CanChangeEquip && selected.Equipped,
            progress: Sr5CareerFlowStrings.Text("Reviewing the gear change."));
    }

    private static Option[] CreateOptions(IReadOnlyList<CharacterGearEquipmentState> nodes)
    {
        // Keep Core's descriptive hierarchy. Only identical visible paths need a
        // copy number; neither equipment state nor catalog ordering identifies a copy.
        var options = nodes.Select(node => new Option(node, node.LabelFor(node.DisplayPath))).ToArray();
        foreach (var group in options.Select((option, index) => (option, index))
            .GroupBy(item => item.option.Label, StringComparer.Ordinal))
        {
            if (group.Count() < 2) continue;
            var copies = group.OrderBy(item => string.Join("/", item.option.Node.Identity.GearPath
                .Select(id => id.ToString("N"))), StringComparer.Ordinal).ToArray();
            for (int copy = 0; copy < copies.Length; copy++)
                options[copies[copy].index] = copies[copy].option with
                { Label = Sr5CareerFlowStrings.Format("{0} · Copy {1} of {2}", group.Key, copy + 1, copies.Length) };
        }
        return options;
    }

    private async Task ReviewAsync(CharacterGearEquipmentState node, bool desired)
    {
        long version = _callbackVersion;
        var command = await Coordinator.ReviewBeforeRunGearAsync(_frame, node, desired, PageToken);
        if (version == _callbackVersion && CanUsePage() && Coordinator.IsBeforeRunGearCurrent(_frame)) _review = command;
    }
    private Task ReloadAsync() => ReloadSameSelectionAsync();
    private async Task ReloadSameSelectionAsync()
    {
        if (_loading || !CanUsePage() || !Coordinator.IsBeforeRunGearCurrent(_frame, requireRevision: false)) return;
        InvalidateReview();
        long version = _callbackVersion;
        long appearance = CaptureAppearanceGeneration();
        // Retained operations and unavailable reads can omit the catalog. Keep
        // the selected Core identity until a fresh catalog can locate it again.
        _selectedIdentity ??= _frame.Catalog?.Nodes.ElementAtOrDefault(_selected)?.Identity;
        _loading = true;
        Refresh();
        try
        {
            var next = await Coordinator.PrepareBeforeRunGearAsync(PageToken);
            if (version == _callbackVersion && IsCurrentAppearanceGeneration(appearance) && CanUsePage()
                && next.Owner == _frame.Owner && next.Selection.SameSelection(_frame.Selection)
                && Coordinator.IsBeforeRunGearCurrent(next))
            {
                _frame = next;
                _reloadFailed = false;
                if (!_showArmor) _selectedIdentity ??= next.LastSavedEquipment;
                if (_selectedIdentity is not null)
                    _selected = next.Catalog?.Nodes.ToList().FindIndex(node =>
                        CharacterGearEquipmentRules.IdentityEquals(node.Identity, _selectedIdentity)) ?? -1;
            }
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            if (version == _callbackVersion && IsCurrentAppearanceGeneration(appearance) && CanUsePage()
                && Coordinator.IsBeforeRunGearCurrent(_frame, requireRevision: false))
            {
                _reloadFailed = true;
            }
        }
        finally
        {
            if (IsCurrentAppearanceGeneration(appearance))
            {
                _loading = false;
                if (CanUsePage()) Refresh();
            }
        }
    }
    private void InvalidateReview()
    {
        _review = null;
        Interlocked.Increment(ref _callbackVersion);
    }
    private void AddArmorChoices()
    {
        if (_frame.Catalog?.Loadouts is not { } loadouts)
        {
            _body.Add(NativeTheme.Body(_frame.Catalog?.LoadoutError ?? Sr5CareerFlowStrings.Text("Armor could not be loaded.")));
            AddButton(Sr5CareerFlowStrings.Text("Refresh gear"), "armor-before-run-reload", ReloadAsync, requiresFreshRead: false);
            return;
        }
        var items = loadouts.Inventory.Where(node => node.ArmorId.HasValue).ToArray();
        if (items.Length == 0)
        {
            _body.Add(NativeTheme.Body(Sr5CareerFlowStrings.Text("This runner has no armor.")));
            return;
        }
        var armors = items.Select(node => new CharacterArmorEquipmentBasis(node.ArmorId!.Value,
            node.Item.Equipped == true, node.Item.Equipped.HasValue)).ToArray();
        foreach (var node in items)
        {
            Guid id = node.ArmorId!.Value;
            AddButton(node.DisplayPath, $"armor-before-run-item-{id:N}", async () =>
            {
                if (!CharacterArmorEquipmentRules.TryProject(id, armors, out var state) || state is null)
                {
                    _message = Sr5CareerFlowStrings.Text("Armor could not be loaded.");
                    return;
                }
                await Navigation.PushAsync(new ArmorEquipmentPage(Coordinator, _frame.Selection.WorkspaceId,
                    _frame.Selection.ContentRevision, node.DisplayPath, state));
            });
        }
    }

    private CancellationToken PageToken => _pageLifetime?.Token ?? new CancellationToken(canceled: true);
    private bool CanUsePage() => _pageLifetime is { IsCancellationRequested: false }
        && Navigation.ModalStack.Count == 0 && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this);
    private void AddButton(string title, string id, Func<Task> action, bool enabled = true, bool requireRevision = true,
        string? progress = null, bool requiresFreshRead = true)
    {
        var button = NativeTheme.SecondaryButton(title);
        button.AutomationId = id;
        button.HeightRequest = -1;
        button.MinimumHeightRequest = 48;
        button.MinimumWidthRequest = 48;
        button.FontAutoScalingEnabled = true;
        button.IsEnabled = enabled && !_working && !_loading && (!requiresFreshRead || !_reloadFailed);
        long version = _callbackVersion;
        button.Clicked += async (_, _) =>
        {
            if (_working || _loading || (requiresFreshRead && _reloadFailed)
                || version != _callbackVersion || !CanUsePage()) return;
            if (!Coordinator.IsBeforeRunGearCurrent(_frame, requireRevision))
            {
                InvalidateReview();
                Refresh();
                return;
            }
            long appearance = CaptureAppearanceGeneration();
            if (!_reloadFailed) _message = null;
            _workingStatus = progress;
            _working = true;
            Refresh();
            try { await action(); }
            catch (OperationCanceledException) when (!IsCurrentAppearanceGeneration(appearance) || !CanUsePage()) { }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                if (!IsCurrentAppearanceGeneration(appearance) || !CanUsePage()
                    || !Coordinator.IsBeforeRunGearCurrent(_frame, requireRevision: false)) return;
                InvalidateReview();
                _message = "Gear could not be reviewed or the previous change checked. Reopen gear to review what is equipped or check a previous change.";
                if (requireRevision) try { await ReloadSameSelectionAsync(); } catch (Exception failure) when (failure is not OutOfMemoryException) { }
            }
            finally
            {
                if (IsCurrentAppearanceGeneration(appearance))
                {
                    _working = false;
                    _workingStatus = null;
                    Interlocked.Increment(ref _callbackVersion);
                    if (CanUsePage()) Refresh();
                }
            }
        };
        _body.Add(button);
    }
}
