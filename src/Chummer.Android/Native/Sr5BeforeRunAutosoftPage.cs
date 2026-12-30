using Chummer.Contracts.Characters;
using Chummer.Contracts.Session;
using static Chummer.Android.Native.Sr5CareerFlowStrings;

namespace Chummer.Android.Native;

public sealed class Sr5BeforeRunAutosoftPage : NativePageBase
{
    private readonly VerticalStackLayout _body = new() { Padding = new Thickness(20, 18, 20, 40), Spacing = 14 };
    private Sr5BeforeRunGearFrame _frame;
    private CharacterCareerGearEquipmentCommand? _review;
    private Guid? _selectedDrone;
    private Guid? _inventoryCopy;
    private Guid? _assignedCopy;
    private Guid? _selectedWeapon;
    private bool _inspectRcc;
    private bool _configureRcc;
    private Sr5RccConfigurationPanel? _rccConfiguration;
    private Guid? _selectedConsole;
    private Guid? _consoleCopy;
    private CharacterRccAutosoftReview? _rccReview;
    private bool _working;
    private string? _workingStatus;
    private string? _workingActionId;
    private bool _loading;
    private bool _reloadFailed;
    private long _callbackVersion;
    private string? _message;
    private CancellationTokenSource? _pageLifetime;
    private readonly long _initialNavigationAppearance;
    private long _readAppearance;
    private Task? _appearanceRead;

    // A confirmed move reloads the presenter through a temporary busy state.
    // Keep that same-identity refresh from invalidating the completion callback;
    // all read/review/write admission still uses the stricter Gear guards.
    protected override bool TryDeferCoordinatorRefresh()
        => _working && Coordinator.IsBeforeRunLoadoutIdentityCurrent(_frame);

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

    internal Sr5BeforeRunAutosoftPage(RunnerSessionCoordinator coordinator, Sr5BeforeRunGearFrame frame,
        CharacterCareerGearEquipmentCommand? review = null) : base(coordinator)
    {
        _frame = frame;
        _initialNavigationAppearance = CaptureAppearanceGeneration() + 1;
        _review = review;
        Title = "Before run · drone autosofts";
        AutomationId = "sr5-before-run-drone-autosoft10888";
        Content = new ScrollView { Content = _body };
    }

    protected override void OnDisappearing()
    {
        Interlocked.Increment(ref _callbackVersion);
        _pageLifetime?.Cancel();
        _pageLifetime?.Dispose();
        _pageLifetime = null;
        _review = null;
        _rccReview = null;
        _rccConfiguration?.Dispose();
        _rccConfiguration = null;
        _working = false;
        _workingStatus = null;
        _workingActionId = null;
        _loading = false;
        // Leaving does not cancel or retire a potentially executed operation.
        base.OnDisappearing();
    }

    protected override void Refresh()
    {
        _body.Clear();
        _body.Add(NativeTheme.Title(Text("Drone autosoft loadout")));
        _body.Add(NativeTheme.Body(Text("Evasion, Maneuvering and Stealth must match the drone model. Clearsight and Electronic Warfare can move to any supported drone. Moving a copy preserves its rating and equipped setting.")));
        _body.Add(NativeTheme.Body(Text("Targeting must match the exact source name of an installed ranged weapon on the selected drone. Choose the owned weapon and program copies below.")));
        if (!Coordinator.IsBeforeRunGearCurrent(_frame, requireRevision: false))
        {
            InvalidateReview();
            _message = null;
            _selectedDrone = _inventoryCopy = _assignedCopy = _selectedWeapon = _selectedConsole = _consoleCopy = null;
            _inspectRcc = _configureRcc = false;
            _body.Add(NativeTheme.Body(Text("The runner or account changed. Return to Before the run and reopen gear.")));
            return;
        }
        string? status = _workingStatus ?? (_loading
            ? Text(_frame.Catalog is null ? "Loading owned gear." : "Refreshing owned gear.") : null);
        if (status is not null)
        {
            _body.Add(NativeTheme.LoadingIndicator("drone-autosoft-progress", status));
            var label = NativeTheme.Body(status);
            label.AutomationId = "drone-autosoft-status";
            SemanticProperties.SetDescription(label, status);
            _body.Add(label);
        }
        if (_loading) return;
        if (_workingStatus is null && _message is not null) _body.Add(NativeTheme.Body(_message));
        if (!Coordinator.IsBeforeRunGearCurrent(_frame))
        {
            InvalidateReview();
            _body.Add(NativeTheme.Body(Text("This runner has changed. Refresh gear before reviewing another change.")));
            AddButton(Text("Reload"), "drone-autosoft-reload", ReloadAsync, requireRevision: false);
            return;
        }
        if (_frame.Retained is { } retained)
        {
            var (description, checkLabel) = Sr5BeforeRunGearRecoveryText.Describe(retained.Command);
            _body.Add(NativeTheme.Body(description));
            _body.Add(NativeTheme.Body(Sr5CareerFlowStrings.Text("This check only reads the result of that earlier change. It cannot submit the change again. You can close this page and check later.")));
            AddButton(checkLabel, "drone-autosoft-check", async () =>
            {
                long appearance = CaptureAppearanceGeneration();
                var result = await Coordinator.ResolveBeforeRunGearAsync(_frame, PageToken);
                if (!IsCurrentAppearanceGeneration(appearance) || !CanUsePage()
                    || !Coordinator.IsBeforeRunGearCurrent(_frame, requireRevision: false)) return;
                _message = Sr5BeforeRunGearRecoveryText.RecoveryResult(result.Resolved, result.Applied, result.Message);
                await ReloadAsync();
            }, workingStatus: "Checking the earlier saved autosoft result…");
            return;
        }
        if (_reloadFailed)
        {
            AddButton(Text("Reload"), "drone-autosoft-reload", ReloadAsync, requireRevision: false);
            return;
        }
        if (_frame.Blocker is not null || _frame.Catalog?.Autosofts is not { } catalog)
        {
            _body.Add(NativeTheme.Body(_frame.Blocker ?? _frame.Catalog?.AutosoftError ?? "Loading owned drones and autosofts."));
            AddButton(Text("Reload"), "drone-autosoft-reload", ReloadAsync, requireRevision: false);
            return;
        }
        if (_review is null)
        {
            AddPicker(Text("Autosoft task"), "drone-autosoft-task",
                [Text("Local drone loadout"), Text("Inspect saved RCC autosofts"), Text("Review RCC play configuration")], _configureRcc ? 2 : _inspectRcc ? 1 : 0,
                index => { _inspectRcc = index == 1; _configureRcc = index == 2; });
            if (_configureRcc)
            {
                var frame = _frame;
                bool CurrentRcc() => CanUsePage() && ReferenceEquals(_frame, frame) && Coordinator.IsBeforeRunGearCurrent(frame);
                _rccConfiguration ??= new(frame.Catalog!,
                    (request, token) => Coordinator.ReviewRccConfigurationAsync(frame, request, token),
                    CurrentRcc, Refresh, Coordinator.CreateRccConfigurationFlow(frame, SessionRccConfigurationContext.Preparation, CurrentRcc));
                _rccConfiguration.Render(_body);
                return;
            }
            if (_inspectRcc) { RenderRccInspection(catalog); return; }
        }
        if (_review?.Autosoft is { } plan)
        {
            _body.Add(NativeTheme.Body(Format("Drone: {0} · {1}", plan.Drone.Name, ShortId(plan.Drone.Id))));
            if (plan.Selection.WeaponId is Guid weaponId && plan.Drone.Weapons?.SingleOrDefault(w => w.Id == weaponId) is { } weapon)
                _body.Add(NativeTheme.Body(Format("Installed weapon: {0} · {1}\nWeapon source: {2}", weapon.Name, ShortId(weapon.Id), weapon.SourceId)));
            switch (plan.Selection.Action)
            {
                case CharacterDroneAutosoftAction.ReturnToInventory:
                    _body.Add(NativeTheme.Body(Format("Return: {0}\nFrom: this drone’s local gear\nTo: character inventory", CopyLabel(plan.Copy))));
                    break;
                case CharacterDroneAutosoftAction.Replace:
                    var reviewedOutgoing = plan.Drone.Assigned.FirstOrDefault(copy => copy.Id == plan.Selection.ReplacedGearId);
                    if (reviewedOutgoing is null)
                    {
                        InvalidateReview();
                        _body.Add(NativeTheme.Body(Text("The reviewed assigned copy is unavailable. Reload before reviewing a replacement.")));
                        AddButton(Text("Reload"), "drone-autosoft-reload", ReloadAsync, requireRevision: false);
                        return;
                    }
                    _body.Add(NativeTheme.Body(Format("Old copy: {0}\nFrom: this drone’s local gear\nTo: character inventory\nNew copy: {1}\nFrom: character inventory\nTo: this drone’s local gear", CopyLabel(reviewedOutgoing), CopyLabel(plan.Copy))));
                    break;
                default:
                    _body.Add(NativeTheme.Body(Format("Assign: {0}\nFrom: character inventory\nTo: this drone’s local gear", CopyLabel(plan.Copy))));
                    break;
            }
            _body.Add(NativeTheme.Body(Text("Cost: 0 Nuyen, 0 Karma. Confirm saves this move. Cancel leaves the saved runner unchanged. This does not activate RCC sharing or recalculate running pools.")));
            var command = _review;
            AddButton(Text(plan.Selection.Action switch
            {
                CharacterDroneAutosoftAction.ReturnToInventory => "Confirm and save return",
                CharacterDroneAutosoftAction.Replace => "Confirm and save replacement",
                _ => "Confirm and save assignment"
            }), "drone-autosoft-confirm", async () =>
            {
                _review = null;
                long version = _callbackVersion;
                var result = await Coordinator.CommitBeforeRunGearAsync(_frame, command, PageToken,
                    () => version == _callbackVersion && CanUsePage());
                if (!CanUsePage() || version != _callbackVersion) return;
                if (result.Resolved && result.Applied
                    && plan.Selection.Action == CharacterDroneAutosoftAction.ReturnToInventory)
                    _inventoryCopy = plan.Copy.Id;
                _message = result.Resolved && result.Applied ? Text(plan.Selection.Action switch
                {
                    CharacterDroneAutosoftAction.ReturnToInventory => "Autosoft returned to inventory and saved. Nuyen and Karma are unchanged.",
                    CharacterDroneAutosoftAction.Replace => "Autosoft replaced and saved. The old copy is in inventory. Nuyen and Karma are unchanged.",
                    _ => "Autosoft assigned and saved. Nuyen and Karma are unchanged."
                }) : result.Message;
                await ReloadAsync();
            }, workingStatus: "Recording the confirmed autosoft change…");
            AddButton(Text("Cancel review"), "drone-autosoft-cancel", () =>
            {
                InvalidateReview();
                _message = Text("Review canceled. The saved runner is unchanged.");
                return Task.CompletedTask;
            });
            return;
        }
        foreach (var drone in catalog.Drones)
        foreach (var assigned in drone.Assigned)
            _body.Add(NativeTheme.Body(Format("{0} · {1} (assigned)", drone.Name, CopyLabel(assigned))));
        var options = catalog.Drones;
        if (options.Count == 0)
        {
            _body.Add(NativeTheme.Body(Text("No owned drone is available for an autosoft move.")));
            return;
        }
        var selected = options.FirstOrDefault(drone => drone.Id == _selectedDrone) ?? options[0];
        _selectedDrone = selected.Id;
        AddPicker(Text("Owned drone"), "drone-autosoft-drone",
            options.Select(drone => Format("{0} · {1}", drone.Name, ShortId(drone.Id))).ToArray(),
            options.ToList().IndexOf(selected), index =>
            {
                _selectedDrone = options[index].Id;
                _assignedCopy = null;
                _selectedWeapon = null;
            });
        if (selected.Blocker is not null) _body.Add(NativeTheme.Body(selected.Blocker));

        CharacterDroneAutosoftCopy? outgoing = null;
        if (selected.Assigned.Count > 0)
        {
            outgoing = selected.Assigned.FirstOrDefault(copy => copy.Id == _assignedCopy) ?? selected.Assigned[0];
            _assignedCopy = outgoing.Id;
            AddPicker(Text("Assigned copy to return or replace"), "drone-autosoft-assigned",
                selected.Assigned.Select(CopyLabel).ToArray(), selected.Assigned.ToList().IndexOf(outgoing),
                index => _assignedCopy = selected.Assigned[index].Id);
            AddReview(selected, outgoing, new(selected.Id, outgoing.Id)
            {
                Action = CharacterDroneAutosoftAction.ReturnToInventory
            }, Text("Review return to inventory"), "drone-autosoft-review-return");
        }
        else _body.Add(NativeTheme.Body(Text("This drone has no assigned autosoft copy to return or replace.")));

        if (catalog.Inventory.Count == 0)
        {
            _body.Add(NativeTheme.Body(Text("No owned autosoft copy is in inventory. You can return an assigned copy above.")));
            return;
        }
        var incoming = catalog.Inventory.FirstOrDefault(copy => copy.Id == _inventoryCopy) ?? catalog.Inventory[0];
        _inventoryCopy = incoming.Id;
        AddPicker(Text("Owned autosoft copy in inventory"), "drone-autosoft-inventory",
            catalog.Inventory.Select(CopyLabel).ToArray(), catalog.Inventory.ToList().IndexOf(incoming),
            index => _inventoryCopy = catalog.Inventory[index].Id);
        Guid? weaponChoice = null;
        if (incoming.SourceId == Chummer.Application.Characters.CharacterDroneAutosoftTransaction.TargetingSourceId)
        {
            var weapons = selected.Weapons ?? [];
            var weapon = weapons.FirstOrDefault(w => w.Id == _selectedWeapon) ?? weapons.FirstOrDefault();
            _selectedWeapon = weapon?.Id;
            weaponChoice = weapon?.Id;
            if (weapon is null)
                _body.Add(NativeTheme.Body(Text("No supported installed ranged weapon is available on this drone.")));
            else
            {
                AddPicker(Text("Installed weapon for Targeting"), "drone-autosoft-weapon",
                    weapons.Select(w => Format("{0} · {1}", w.Name, ShortId(w.Id))).ToArray(),
                    weapons.ToList().IndexOf(weapon), index => _selectedWeapon = weapons[index].Id);
                if (weapon.Blocker is not null) _body.Add(NativeTheme.Body(weapon.Blocker));
            }
        }
        AddReview(selected, incoming, new(selected.Id, incoming.Id) { WeaponId = weaponChoice }, Text("Review assignment"), "drone-autosoft-review");
        if (outgoing is not null)
            AddReview(selected, incoming, new(selected.Id, incoming.Id)
            {
                Action = CharacterDroneAutosoftAction.Replace,
                ReplacedGearId = outgoing.Id,
                WeaponId = weaponChoice
            }, Text("Review replacement"), "drone-autosoft-review-replace");
    }

    private void RenderRccInspection(CharacterDroneAutosoftCatalog catalog)
    {
        _body.Add(NativeTheme.Body(Text("Inspect the saved console, its autosoft copies and their applicability. This does not activate sharing or change saved gear.")));
        var consoles = catalog.Consoles ?? [];
        var console = consoles.FirstOrDefault(c => c.Id == _selectedConsole) ?? consoles.FirstOrDefault();
        if (console is null)
        {
            _body.Add(NativeTheme.Body(Text("No owned RCC is available in saved gear. Add or edit the console on Windows, then sync and reopen this runner.")));
            return;
        }
        _selectedConsole = console.Id;
        AddPicker(Text("Owned RCC"), "drone-autosoft-rcc", consoles.Select(c => $"{c.Name} · {c.Id:D}").ToArray(),
            consoles.ToList().IndexOf(console), index => { _selectedConsole = consoles[index].Id; _consoleCopy = null; });
        _body.Add(NativeTheme.Body($"{console.Name} · Source {console.SourceId:D}\n"
            + $"Device Rating {console.DeviceRating?.ToString() ?? "unavailable"} · Data Processing {console.DataProcessing?.ToString() ?? "unavailable"} · Program slots {console.ProgramSlots?.ToString() ?? "unavailable"}"));
        if (console.Blocker is not null) _body.Add(NativeTheme.Body(Text(console.Blocker)));
        _body.Add(NativeTheme.Body(Text(Chummer.Application.Characters.CharacterRccAutosoftQuery.SharingUnavailable)));
        var copy = console.Copies.FirstOrDefault(c => c.Id == _consoleCopy) ?? console.Copies.FirstOrDefault();
        if (copy is null)
        {
            _body.Add(NativeTheme.Body(Text("No autosoft is saved directly under this RCC. Inventory and drone-local copies are not shared copies. Manage RCC assignments on Windows.")));
            return;
        }
        // Inspect owned copies even when this runner has no drone. Applicability
        // still needs a real drone and never establishes sharing or running state.
        _consoleCopy = copy.Id;
        AddPicker(Text("Saved RCC autosoft copy"), "drone-autosoft-rcc-copy", console.Copies.Select(CopyLabel).ToArray(),
            console.Copies.ToList().IndexOf(copy), index => _consoleCopy = console.Copies[index].Id);
        var drone = catalog.Drones.FirstOrDefault(d => d.Id == _selectedDrone) ?? catalog.Drones.FirstOrDefault();
        if (drone is null)
        {
            _body.Add(NativeTheme.Body(Text("No owned drone is available.")));
            return;
        }
        _selectedDrone = drone.Id;
        AddPicker(Text("Owned drone"), "drone-autosoft-rcc-drone", catalog.Drones.Select(d => $"{d.Name} · {d.Id:D}").ToArray(),
            catalog.Drones.ToList().IndexOf(drone), index => { _selectedDrone = catalog.Drones[index].Id; _selectedWeapon = null; });
        Guid? weaponId = null;
        if (copy.SourceId == Chummer.Application.Characters.CharacterDroneAutosoftTransaction.TargetingSourceId)
        {
            var weapons = drone.Weapons ?? [];
            var weapon = weapons.FirstOrDefault(w => w.Id == _selectedWeapon) ?? weapons.FirstOrDefault();
            weaponId = weapon?.Id;
            if (weapon is not null)
                AddPicker(Text("Installed weapon for Targeting"), "drone-autosoft-rcc-weapon", weapons.Select(w => $"{w.Name} · {w.Id:D}").ToArray(),
                    weapons.ToList().IndexOf(weapon), index => _selectedWeapon = weapons[index].Id);
        }
        AddButton(Text("Review RCC applicability"), "drone-autosoft-rcc-review", async () =>
        {
            long version = _callbackVersion;
            var review = await Coordinator.ReviewBeforeRunRccAsync(_frame, new(console.Id, drone.Id, copy.Id, weaponId), PageToken);
            if (version == _callbackVersion && CanUsePage() && Coordinator.IsBeforeRunGearCurrent(_frame)) _rccReview = review;
        }, workingStatus: "Reviewing saved RCC autosoft applicability…");
        if (_rccReview is { } reviewed)
        {
            var label = NativeTheme.Body(Text(reviewed.CompatibilityBlocker
                ?? "This saved RCC copy matches the selected drone or installed weapon. Applicability does not establish sharing or a running program."));
            label.AutomationId = "drone-autosoft-rcc-result";
            _body.Add(label);
        }
    }

    private static string ShortId(Guid id) => id.ToString("D");
    private static string CopyLabel(CharacterDroneAutosoftCopy copy)
        => (copy.Model.Length == 0
            ? Format("{0} · Rating {1} · Copy {2}", copy.Name, copy.Rating, ShortId(copy.Id))
            : Format("{0} · {1} · Rating {2} · Copy {3}", copy.Name, copy.Model, copy.Rating, ShortId(copy.Id)))
            + (copy.Equipped is bool equipped ? Text(equipped ? " · Equipped" : " · Unequipped") : "");

    private void AddPicker(string title, string id, string[] items, int selected, Action<int> select)
    {
        var picker = new Picker { Title = title, AutomationId = id, IsEnabled = !_working };
        foreach (var item in items) picker.Items.Add(item);
        picker.SelectedIndex = selected;
        SemanticProperties.SetDescription(picker, title);
        long version = _callbackVersion;
        picker.SelectedIndexChanged += (_, _) =>
        {
            if (_working || version != _callbackVersion || !CanUsePage()
                || !Coordinator.IsBeforeRunGearCurrent(_frame) || picker.SelectedIndex < 0
                || picker.SelectedIndex >= items.Length) return;
            select(picker.SelectedIndex);
            InvalidateReview();
            _message = null;
            Refresh();
        };
        _body.Add(picker);
    }

    private void AddReview(CharacterDroneAutosoftDrone drone, CharacterDroneAutosoftCopy copy,
        CharacterDroneAutosoftSelection selection, string title, string id)
    {
        string? blocker = Chummer.Application.Characters.CharacterDroneAutosoftTransaction.Blocker(drone, copy, selection);
        if (blocker is not null) _body.Add(NativeTheme.Body(title + ": " + blocker));
        AddButton(title, id, async () =>
        {
            long version = _callbackVersion;
            var command = await Coordinator.ReviewBeforeRunAutosoftAsync(_frame, selection, PageToken);
            if (version == _callbackVersion && CanUsePage() && Coordinator.IsBeforeRunGearCurrent(_frame))
                _review = command;
        }, enabled: blocker is null, workingStatus: "Reviewing the autosoft allocation…");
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
                _message = Text("Gear could not be loaded. Try again.");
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
        _rccConfiguration?.Dispose();
        _rccConfiguration = null;
        _review = null;
        _rccReview = null;
        Interlocked.Increment(ref _callbackVersion);
    }
    private CancellationToken PageToken => _pageLifetime?.Token ?? new CancellationToken(canceled: true);
    private bool CanUsePage() => _pageLifetime is { IsCancellationRequested: false }
        && Navigation.ModalStack.Count == 0 && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this);
    private void AddButton(string title, string id, Func<Task> action, bool enabled = true, bool requireRevision = true,
        string? workingStatus = null)
    {
        if (id == _workingActionId && _workingStatus is not null) title = _workingStatus;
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
            if (_working || version != _callbackVersion || !CanUsePage()) return;
            if (!Coordinator.IsBeforeRunGearCurrent(_frame, requireRevision))
            {
                InvalidateReview();
                Refresh();
                return;
            }
            long appearance = CaptureAppearanceGeneration();
            _working = true;
            _workingStatus = workingStatus is null ? null : Text(workingStatus);
            _workingActionId = id;
            Refresh();
            try { await action(); }
            catch (OperationCanceledException) when (!IsCurrentAppearanceGeneration(appearance) || !CanUsePage()) { }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                if (!IsCurrentAppearanceGeneration(appearance) || !CanUsePage()) return;
                InvalidateReview();
                _message = Text("The autosoft change could not be reviewed or the previous change checked. Reload to inspect the saved result before making another change.");
                if (requireRevision) try { await ReloadSameSelectionAsync(); } catch (Exception failure) when (failure is not OutOfMemoryException) { }
            }
            finally
            {
                if (IsCurrentAppearanceGeneration(appearance))
                {
                    _working = false;
                    _workingStatus = null;
                    _workingActionId = null;
                    Interlocked.Increment(ref _callbackVersion);
                    if (CanUsePage()) Refresh();
                }
            }
        };
        _body.Add(button);
    }
}
