using Chummer.Application.Characters;
using Chummer.Contracts.Characters;

namespace Chummer.Android.Native;

public sealed class Sr5BeforeRunWeaponSwapPage : NativePageBase
{
    private readonly VerticalStackLayout _body = new() { Padding = new Thickness(20, 18, 20, 40), Spacing = 14 };
    private Sr5BeforeRunGearFrame _frame;
    private CharacterCareerGearEquipmentCommand? _review;
    private (Guid VehicleId, Guid MountId, Guid WeaponId)? _mountedSelection;
    private Guid? _inventorySelection;
    private bool _hasShownChoices;
    private bool _working;
    private bool _loading;
    private bool _reloadFailed;
    private long _callbackVersion;
    private long? _confirmingVersion;
    private string? _message;
    private string? _savedSwap;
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
        _working = true;
        Refresh();
        try { await ReloadSameSelectionAsync(); }
        finally
        {
            if (IsCurrentAppearanceGeneration(appearance))
            { _working = false; if (CanUsePage()) Refresh(); }
        }
    }

    internal Sr5BeforeRunWeaponSwapPage(RunnerSessionCoordinator coordinator, Sr5BeforeRunGearFrame frame,
        CharacterCareerGearEquipmentCommand? review = null) : base(coordinator)
    {
        _frame = frame;
        _initialNavigationAppearance = CaptureAppearanceGeneration() + 1;
        _review = review;
        Title = WizardStrings.Get("RunPrep.WeaponSwap.Title", "Swap owned mounted weapons");
        AutomationId = "sr5-before-run-weapon-swap10858";
        Content = new ScrollView { Content = _body };
    }

    protected override void OnDisappearing()
    {
        Interlocked.Increment(ref _callbackVersion);
        _pageLifetime?.Cancel();
        _pageLifetime?.Dispose();
        _pageLifetime = null;
        _review = null;
        _working = false;
        _loading = false;
        // Leaving does not cancel or retire a potentially executed operation.
        base.OnDisappearing();
    }

    protected override void Refresh()
    {
        _body.Clear();
        _body.Add(NativeTheme.Title(WizardStrings.Get("RunPrep.WeaponSwap.Title", "Swap owned mounted weapons")));
        _body.Add(NativeTheme.Body(WizardStrings.Get("RunPrep.WeaponSwap.Intro", "Choose a mount and an inventory weapon. Both weapons keep accessories and settings. Nuyen, Karma and expenses stay unchanged.")));
        // A confirmed change can publish both a busy overview and its new
        // revision before Commit returns. Keep only the issuing callback alive,
        // with no choices or result on screen until the full checks pass.
        if (_confirmingVersion == _callbackVersion && CanUsePage()
            && Coordinator.IsBeforeRunGearSelectionCurrent(_frame))
        {
            ShowLoading();
            return;
        }
        if (!Coordinator.IsBeforeRunGearCurrent(_frame, requireRevision: false))
        {
            InvalidateReview();
            _message = null;
            _savedSwap = null;
            _mountedSelection = null;
            _inventorySelection = null;
            _hasShownChoices = false;
            _body.Add(NativeTheme.Body(Sr5CareerFlowStrings.Text("The runner or account changed. Return to Before the run and reopen gear.")));
            return;
        }
        if (_savedSwap is not null)
        {
            var confirmation = NativeTheme.Body(_savedSwap);
            confirmation.AutomationId = "weapon-swap-confirmed-result";
            _body.Add(confirmation);
        }
        if (_loading)
        {
            ShowLoading();
            return;
        }
        if (_message is not null) _body.Add(NativeTheme.Body(_message));
        if (!Coordinator.IsBeforeRunGearCurrent(_frame))
        {
            // Confirm consumes the review before saving. Its own revision update
            // can repaint here before the result returns; keep that callback live.
            if (_review is not null) InvalidateReview();
            _body.Add(NativeTheme.Body(Sr5CareerFlowStrings.Text("This runner has changed. Refresh gear before reviewing another change.")));
            AddButton(Sr5CareerFlowStrings.Text("Reload"), "weapon-swap-reload", ReloadAsync, requireRevision: false);
            return;
        }
        if (_frame.Retained is { } retained)
        {
            var (description, checkLabel) = Sr5BeforeRunGearRecoveryText.Describe(retained.Command);
            _body.Add(NativeTheme.Body(description));
            _body.Add(NativeTheme.Body(Sr5CareerFlowStrings.Text("This check only reads the result of that earlier change. It cannot submit the change again. You can close this page and check later.")));
            AddButton(checkLabel, "weapon-swap-check", async () =>
            {
                long appearance = CaptureAppearanceGeneration();
                var result = await Coordinator.ResolveBeforeRunGearAsync(_frame, PageToken);
                if (!IsCurrentAppearanceGeneration(appearance) || !CanUsePage()
                    || !Coordinator.IsBeforeRunGearCurrent(_frame, requireRevision: false)) return;
                ShowResult(retained.Command, result, checkingSavedResult: true);
                await ReloadAsync();
            });
            return;
        }
        if (_reloadFailed)
        {
            AddButton(Sr5CareerFlowStrings.Text("Reload"), "weapon-swap-reload", ReloadAsync, requireRevision: false);
            return;
        }
        if (_frame.Blocker is not null || _frame.Catalog?.WeaponSwaps is not { } catalog)
        {
            _body.Add(NativeTheme.Body(_frame.Blocker ?? _frame.Catalog?.WeaponSwapError ?? "Loading owned mounts and weapons."));
            AddButton(Sr5CareerFlowStrings.Text("Reload"), "weapon-swap-reload", ReloadAsync, requireRevision: false);
            return;
        }
        if (_review?.WeaponSwap is { } plan)
        {
            _body.Add(NativeTheme.Body($"{plan.Mount.DisplayName}\nReturn to inventory: {plan.Mounted.Name}\nInstall: {plan.Inventory.Name}\nCost: 0 Nuyen, 0 Karma."));
            AddMountLimits(plan.Mount);
            _body.Add(NativeTheme.Body("Confirm saves both moves together. Cancel leaves the saved runner unchanged."));
            var command = _review;
            AddButton("Confirm and save swap", "weapon-swap-confirm", async () =>
            {
                _review = null;
                long version = _callbackVersion;
                _confirmingVersion = version;
                Sr5BeforeRunGearResolution result;
                try
                {
                    Refresh();
                    result = await Coordinator.CommitBeforeRunGearAsync(_frame, command, PageToken,
                        () => version == _callbackVersion && CanUsePage());
                }
                finally
                {
                    if (_confirmingVersion == version) _confirmingVersion = null;
                }
                if (!CanUsePage() || version != _callbackVersion
                    || !Coordinator.IsBeforeRunGearCurrent(_frame, requireRevision: false)) return;
                ShowResult(command, result);
                await ReloadAsync();
            });
            AddButton("Cancel review", "weapon-swap-cancel", () => { InvalidateReview(); return Task.CompletedTask; });
            return;
        }
        var options = catalog.Mounts.SelectMany(m => m.Weapons.Select(w => (Mount: m, Weapon: w))).ToArray();
        var inventoryWeapons = catalog.Inventory.ToArray();
        if (!_hasShownChoices && options.Length > 0 && inventoryWeapons.Length > 0)
        {
            _mountedSelection = (options[0].Mount.VehicleId, options[0].Mount.MountId, options[0].Weapon.Id);
            _inventorySelection = inventoryWeapons[0].Id;
            // Core projects mounted-side blockers and rejects owned ID aliases.
            // Check one movable record on the first mount with one inventory pass
            // through Core's allowed lists. Later refreshes retain explicit choices.
            var firstMount = options[0].Mount;
            var firstMovable = firstMount.Weapons.FirstOrDefault(weapon => weapon.Blocker is null);
            if (firstMount.Blocker is null && firstMovable is not null)
            {
                var eligible = inventoryWeapons.FirstOrDefault(weapon =>
                    CharacterOwnedWeaponSwapTransaction.Blocker(firstMount, firstMovable, weapon) is null);
                if (eligible is not null)
                {
                    _mountedSelection = (firstMount.VehicleId, firstMount.MountId, firstMovable.Id);
                    _inventorySelection = eligible.Id;
                }
            }
            _hasShownChoices = true;
        }
        int mountedIndex = Array.FindIndex(options, item =>
            (item.Mount.VehicleId, item.Mount.MountId, item.Weapon.Id) == _mountedSelection);
        int inventoryIndex = Array.FindIndex(inventoryWeapons, item => item.Id == _inventorySelection);
        if (mountedIndex < 0) _mountedSelection = null;
        if (inventoryIndex < 0) _inventorySelection = null;
        if (options.Length == 0 || inventoryWeapons.Length == 0)
        {
            _body.Add(NativeTheme.Body("A swap needs a weapon already in a mount and another owned weapon in character inventory. Author mount configurations in Windows first."));
            return;
        }
        var mounted = new Picker { Title = "Mounted weapon to return", AutomationId = "weapon-swap-mounted" };
        AddChoices(mounted, options.Select(option => option.Mount.DisplayName + " / " + option.Weapon.Name));
        mounted.SelectedIndex = mountedIndex;
        mounted.IsEnabled = !_working;
        mounted.SelectedIndexChanged += (_, _) =>
        {
            if (_working || !CanUsePage() || !Coordinator.IsBeforeRunGearCurrent(_frame)
                || !_body.Children.Contains(mounted) || mounted.SelectedIndex < 0 || mounted.SelectedIndex >= options.Length) return;
            var item = options[mounted.SelectedIndex];
            _mountedSelection = (item.Mount.VehicleId, item.Mount.MountId, item.Weapon.Id);
            InvalidateReview();
            Refresh();
        };
        _body.Add(mounted);
        var inventory = new Picker { Title = "Inventory weapon to install", AutomationId = "weapon-swap-inventory" };
        AddChoices(inventory, inventoryWeapons.Select(weapon => weapon.Name + " · " + weapon.Category));
        inventory.SelectedIndex = inventoryIndex;
        inventory.IsEnabled = !_working;
        inventory.SelectedIndexChanged += (_, _) =>
        {
            if (_working || !CanUsePage() || !Coordinator.IsBeforeRunGearCurrent(_frame)
                || !_body.Children.Contains(inventory) || inventory.SelectedIndex < 0 || inventory.SelectedIndex >= inventoryWeapons.Length) return;
            _inventorySelection = inventoryWeapons[inventory.SelectedIndex].Id;
            InvalidateReview();
            Refresh();
        };
        _body.Add(inventory);
        if (mountedIndex < 0 || inventoryIndex < 0)
        {
            if (_savedSwap is null)
                _body.Add(NativeTheme.Body(Sr5CareerFlowStrings.Text("Your equipment changed. Choose the weapon again to review this swap.")));
            return;
        }
        var selected = options[mountedIndex];
        var incoming = inventoryWeapons[inventoryIndex];
        AddMountLimits(selected.Mount);
        string? blocker = CharacterOwnedWeaponSwapTransaction.Blocker(selected.Mount, selected.Weapon, incoming);
        if (blocker is not null) _body.Add(NativeTheme.Body(blocker));
        AddButton("Review swap", "weapon-swap-review", async () =>
        {
            _savedSwap = null;
            long version = _callbackVersion;
            var command = await Coordinator.ReviewBeforeRunWeaponSwapAsync(_frame,
                new(selected.Mount.VehicleId, selected.Mount.MountId, selected.Weapon.Id, incoming.Id), PageToken);
            if (version == _callbackVersion && CanUsePage() && Coordinator.IsBeforeRunGearCurrent(_frame)) _review = command;
        }, enabled: blocker is null);
    }

    private static void AddChoices(Picker picker, IEnumerable<string> choices)
    {
        // MAUI can resolve a selected string back to the first identical row.
        // Number the list only when needed. The chosen IDs still survive a reorder.
        string[] labels = choices.ToArray();
        bool numberRows = labels.Distinct(StringComparer.Ordinal).Count() != labels.Length;
        for (int i = 0; i < labels.Length; ++i)
            picker.Items.Add(numberRows ? $"{i + 1}. {labels[i]}" : labels[i]);
    }

    private void ShowLoading()
    {
        string status = Sr5CareerFlowStrings.Text(_frame.Catalog is null ? "Loading owned gear." : "Refreshing owned gear.");
        _body.Add(NativeTheme.LoadingIndicator("weapon-swap-progress", status));
        _body.Add(NativeTheme.Body(status));
    }

    private void AddMountLimits(CharacterOwnedWeaponSwapMount mount)
    {
        // Display the retained Core projection; labels never decide admission.
        if (mount.Blocker is not null) return;
        var details = $"Mount capacity: {mount.Weapons.Count}/{mount.Capacity} weapons (unchanged).";
        if (mount.AllowedCategories.Count > 0)
            details += "\nAllowed categories: " + string.Join(", ", mount.AllowedCategories) + ".";
        if (mount.AllowedWeapons.Count > 0)
            details += "\nAllowed models: " + string.Join(", ", mount.AllowedWeapons) + ".";
        var label = NativeTheme.Body(details);
        label.AutomationId = "weapon-swap-mount-limits";
        _body.Add(label);
    }

    private void ShowResult(CharacterCareerGearEquipmentCommand command, Sr5BeforeRunGearResolution result, bool checkingSavedResult = false)
    {
        if (result.Resolved && result.Applied && command.WeaponSwap is not null)
        {
            var (description, _) = Sr5BeforeRunGearRecoveryText.Describe(command);
            _savedSwap = description + "\n" + Sr5BeforeRunGearRecoveryText.RecoveryResult(true, true, result.Message);
            _message = null;
        }
        else
        {
            _savedSwap = null;
            _message = checkingSavedResult
                ? Sr5BeforeRunGearRecoveryText.RecoveryResult(result.Resolved, result.Applied, result.Message)
                : result.Message;
        }
    }

    private Task ReloadAsync() => ReloadSameSelectionAsync();
    private async Task ReloadSameSelectionAsync()
    {
        if (_loading || !CanUsePage() || !Coordinator.IsBeforeRunGearCurrent(_frame, requireRevision: false)) return;
        InvalidateReview();
        long version = _callbackVersion;
        long appearance = CaptureAppearanceGeneration();
        if (_reloadFailed) _message = null;
        _reloadFailed = false;
        _loading = true;
        Refresh();
        try
        {
            var next = await Coordinator.PrepareBeforeRunGearAsync(PageToken);
            if (version == _callbackVersion && IsCurrentAppearanceGeneration(appearance) && CanUsePage()
                && next.Owner == _frame.Owner && next.Selection.SameSelection(_frame.Selection)
                && Coordinator.IsBeforeRunGearCurrent(next)) _frame = next;
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            if (version == _callbackVersion && IsCurrentAppearanceGeneration(appearance) && CanUsePage()
                && Coordinator.IsBeforeRunGearCurrent(_frame, requireRevision: false))
            {
                _reloadFailed = true;
                _message = Sr5CareerFlowStrings.Text("Gear could not be loaded. Try again.");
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
    private CancellationToken PageToken => _pageLifetime?.Token ?? new CancellationToken(canceled: true);
    private bool CanUsePage() => _pageLifetime is { IsCancellationRequested: false }
        && Navigation.ModalStack.Count == 0 && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this);
    private void AddButton(string title, string id, Func<Task> action, bool enabled = true, bool requireRevision = true)
    {
        var button = NativeTheme.SecondaryButton(title);
        button.AutomationId = id;
        button.HeightRequest = -1;
        button.MinimumHeightRequest = 48;
        button.MinimumWidthRequest = 48;
        button.FontAutoScalingEnabled = true;
        SemanticProperties.SetDescription(button, title);
        button.IsEnabled = enabled && !_working;
        long version = _callbackVersion;
        button.Clicked += async (_, _) =>
        {
            if (_working || !_body.Children.Contains(button) || version != _callbackVersion || !CanUsePage()) return;
            if (!Coordinator.IsBeforeRunGearCurrent(_frame, requireRevision))
            {
                InvalidateReview();
                Refresh();
                return;
            }
            long appearance = CaptureAppearanceGeneration();
            _working = true;
            Refresh();
            try { await action(); }
            catch (OperationCanceledException) when (!IsCurrentAppearanceGeneration(appearance) || !CanUsePage()) { }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                if (!IsCurrentAppearanceGeneration(appearance) || !CanUsePage()) return;
                InvalidateReview();
                _message = "The swap could not be reviewed or the previous change checked. Reload to inspect the saved result before making another change.";
                if (requireRevision) try { await ReloadSameSelectionAsync(); } catch (Exception failure) when (failure is not OutOfMemoryException) { }
            }
            finally
            {
                if (IsCurrentAppearanceGeneration(appearance))
                {
                    _working = false;
                    Interlocked.Increment(ref _callbackVersion);
                    if (CanUsePage()) Refresh();
                }
            }
        };
        _body.Add(button);
    }
}
