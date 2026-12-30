using System.Globalization;
using Chummer.Contracts.Characters;

namespace Chummer.Android.Native;

public sealed class CareerFocusBondingPage : NativePageBase
{
    private CareerSocialEntry _entry;
    private readonly Guid? _selectedFocus;
    private readonly VerticalStackLayout _body = new() { Padding = new Thickness(20, 18, 20, 40), Spacing = 14 };
    private CareerFocusBondingScreen? _screen;
    private CareerFocusBondingReview? _review;
    private CancellationTokenSource? _lifetime;
    private CancellationTokenSource? _operation;
    private string? _notice;
    private readonly List<View> _editable = [];
    // Choices carry no review/command authority and never leave this page's live screen.
    private sealed record FocusChoice(Guid? WeaponId = null, Guid? PowerId = null, string? SpiritType = null);
    private readonly Dictionary<Guid, FocusChoice> _choices = [];
    private CareerFocusBondingScreen? _choiceScreen;
    private bool IsBusyWithFocus => _operation is not null;
    private long _render;
    internal CareerFocusBondingPage(RunnerSessionCoordinator coordinator, CareerSocialEntry entry, Guid? selectedFocus = null) : base(coordinator)
    {
        _entry = entry; _selectedFocus = selectedFocus;
        Title = Text("Career · Focus bonding"); AutomationId = "sr5-career-focus-bonding-page";
        Content = new ScrollView { Content = _body };
        ShowLoading();
    }
    private static string Text(string text) => Sr5CareerFlowStrings.Text(text);
    private void ShowLoading()
    {
        if (_review is { } review) Coordinator.CancelCareerFocusBonding(review);
        _review = null;
        ClearChoices();
        _render++; _screen = null; _notice = null; _editable.Clear(); _body.Clear();
        _body.Add(new ActivityIndicator { IsRunning = true, IsVisible = true, AutomationId = "sr5-career-focus-bonding-loading-busy" });
        Notice(Text("Loading…"), "sr5-career-focus-bonding-loading");
    }
    protected override void OnAppearing()
    {
        ShowLoading();
        base.OnAppearing();
    }
    private Func<bool> CurrentPage()
    {
        long appearance = CaptureAppearanceGeneration(), render = _render;
        return () => IsCurrentAppearanceGeneration(appearance) && render == _render
            && Coordinator.IsCareerFocusBondingIdentityCurrent(_entry) && Navigation.ModalStack.Count == 0
            && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this);
    }
    protected override async Task PrepareForAppearanceRefreshAsync(CancellationToken token)
    {
        _lifetime?.Cancel(); _lifetime?.Dispose(); _lifetime = new();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, _lifetime.Token);
        // Appearance can precede navigation-stack promotion; actions still require CurrentPage().
        long appearance = CaptureAppearanceGeneration(), render = _render;
        bool CurrentLoad() => IsCurrentAppearanceGeneration(appearance) && render == _render
            && Coordinator.IsCareerFocusBondingIdentityCurrent(_entry);
        // A departed receipt check may have advanced this selection's saved revision.
        if (CurrentLoad() && !linked.IsCancellationRequested
            && Coordinator.CaptureCareerSocialEntry() is { } fresh
            && fresh.Owner == _entry.Owner && fresh.Runner.SameSelection(_entry.Runner)
            && Coordinator.IsCareerSocialEntryCurrent(fresh))
            _entry = fresh;
        var screen = await Coordinator.LoadCareerFocusBondingAsync(_entry, CurrentLoad, linked.Token);
        if (CurrentLoad() && !linked.IsCancellationRequested) _screen = screen;
    }
    protected override void OnDisappearing()
    {
        _operation?.Cancel(); _lifetime?.Cancel(); _lifetime?.Dispose(); _lifetime = null;
        if (_review is { } review) Coordinator.CancelCareerFocusBonding(review);
        ClearChoices();
        _review = null; _screen = null; _notice = null;
        base.OnDisappearing();
    }
    protected override void Refresh()
    {
        ReconcileChoices();
        _render++; var current = CurrentPage(); _editable.Clear(); _body.Clear();
        if (_notice is not null) Notice(_notice, "sr5-career-focus-bonding-notice");
        if (!Coordinator.IsCareerSocialEntryCurrent(_entry) || _screen is null)
        {
            Notice(Text("Focus bonding is unavailable. Reopen this saved runner to check its state."), "sr5-career-focus-bonding-unavailable");
        }
        else if (_screen.Pending is not null)
        {
            Notice(Text("A focus bonding result is pending. Check the original operation before making another change."), "sr5-career-focus-bonding-pending");
            AddAction("Check focus bond", "sr5-career-focus-bonding-recover", "Checking the saved result…", current, async token =>
                await CompleteAsync(await Coordinator.RecoverCareerFocusBondingAsync(_screen, current, token), current, token));
        }
        else if (_review is { } review)
        {
            var q = review.Preview.Quote;
            Notice(q.State.Name + " · " + q.State.Force.ToString(CultureInfo.CurrentCulture), "sr5-career-focus-bonding-review");
            if (CharacterSpiritFocusRules10937.Skill(q.State.Name) is { } skill)
            {
                Notice(Text("Spirit type") + ": " + q.State.Extra, "sr5-career-focus-bonding-spirit-review");
                Notice(string.Format(CultureInfo.CurrentCulture,
                    Text("Force {0} applies only to {1} tests involving {2}. Only one focus contributes to a test; this does not add to Drain."),
                    q.State.Force, skill, q.State.Extra), "sr5-career-focus-bonding-spirit-effect");
                Notice(Text("The spirit type is retained when this focus is unbonded."), "sr5-career-focus-bonding-spirit-retained");
            }
            else if (q.State.Name == "Banishing Focus")
            {
                Notice(Text("Spirit type") + ": " + q.State.Extra, "sr5-career-focus-bonding-spirit-review");
                Notice(Text("The spirit type is retained when this focus is unbonded."), "sr5-career-focus-bonding-spirit-retained");
                Notice(Text(CharacterSpiritFocusRules10937.BanishingEffectUnavailable), "sr5-career-focus-bonding-effect-unavailable");
            }
            if (q.PowerEffect is { } powerEffect)
            {
                Notice(q.State.Extra, "sr5-career-focus-bonding-power-review");
                Notice(string.Format(CultureInfo.CurrentCulture,
                    Text("Power rating: {0} → {1}. Power points used: {2} → {3}. Qi grant while active: {4} PP."),
                    powerEffect.CurrentRating, powerEffect.ProposedRating, powerEffect.CurrentUsedPoints,
                    powerEffect.ProposedUsedPoints, powerEffect.GrantedPoints), "sr5-career-focus-bonding-power-effect");
                Notice(string.Format(CultureInfo.CurrentCulture, Text("Profile bonding price: Force {0} × {1} + {2} Karma."),
                    q.State.Force, q.EffectiveMultiplier, q.Addition), "sr5-career-focus-bonding-power-price");
            }
            if (q.State.WeaponId is not null)
                Notice(q.State.Extra, "sr5-career-focus-bonding-weapon-review");
            Notice(Text(review.Preview.Command.Request.Bonded ? "Bond focus" : "Unbond focus"), "sr5-career-focus-bonding-target");
            Notice(string.Format(CultureInfo.CurrentCulture, Text("Karma: {0} → {1} (cost {2})."), q.KarmaBefore, q.KarmaAfter, q.KarmaCost), "sr5-career-focus-bonding-cost");
            Notice(Text(!review.Preview.Command.Request.Bonded ? "Unbonding removes this focus's effects. No Karma is refunded."
                : q.State.Name == "Banishing Focus" ? "The bond and selected spirit type will be saved. No Banishing bonus is calculated."
                : q.State.Equipped ? "The bonded focus's effects will be active."
                : "The focus stays unequipped; its effects remain inactive."), "sr5-career-focus-bonding-effects");
            AddAction("Confirm focus change", "sr5-career-focus-bonding-confirm", "Saving entry…", current, async token =>
            {
                ClearChoices();
                _review = null;
                await CompleteAsync(await Coordinator.ConfirmCareerFocusBondingAsync(review, current, token), current, token);
            });
            var cancel = NativeTheme.SecondaryButton(Text("Cancel review")); cancel.AutomationId = "sr5-career-focus-bonding-cancel";
            cancel.Clicked += (_, _) => { if (current() && !IsBusyWithFocus) { Coordinator.CancelCareerFocusBonding(review); _review = null; Refresh(); } };
            AddInput(cancel);
        }
        else if (_screen.Blocker is not null)
        {
            Notice(Text("The saved entity, selected settings, or effect authority could not be verified. No change was submitted."), "sr5-career-focus-bonding-blocker");
        }
        else
        {
            var screen = _screen;
            var rows = _screen.Foci?.Where(x => _selectedFocus is null || x.GearId == _selectedFocus).ToArray() ?? [];
            if (rows.Length == 0) Notice(Text("No owned focus is available."), "sr5-career-focus-bonding-empty");
            foreach (var row in rows)
            {
                var selected = row;
                _choices.TryGetValue(row.GearId, out var choice);
                Notice(row.Name + " · " + row.Force.ToString(CultureInfo.CurrentCulture), "focus-bonding-name-" + row.GearId.ToString("N"));
                if (row.Name == "Banishing Focus")
                    Notice(Text(CharacterSpiritFocusRules10937.BanishingEffectUnavailable), "focus-bonding-effect-unavailable-" + row.GearId.ToString("N"));
                if (row.UnsupportedReason is { } unsupported)
                {
                    Notice(Text(unsupported), "focus-bonding-unsupported-" + row.GearId.ToString("N"));
                    continue;
                }
                Picker? weaponPicker = null;
                if (row.Name == "Weapon Focus")
                {
                    weaponPicker = new Picker { Title = Text("Weapon"),
                        AutomationId = "focus-bonding-weapon-picker-" + row.GearId.ToString("N"),
                        ItemsSource = row.Weapons?.ToArray() ?? [], SelectedIndex = -1,
                        IsEnabled = !row.Bonded };
                    if (row.Bonded) weaponPicker.SelectedItem = row.Weapons?.SingleOrDefault(x => x.WeaponId == row.WeaponId);
                    else if (choice?.WeaponId is { } weaponId)
                        weaponPicker.SelectedItem = row.Weapons?.SingleOrDefault(x => x.WeaponId == weaponId);
                    var picker = weaponPicker;
                    AddChoice(picker, screen, row, current,
                        () => new(WeaponId: (picker.SelectedItem as CharacterCareerFocusBondingWeapon)?.WeaponId));
                }
                Picker? spiritPicker = null;
                Picker? powerPicker = null;
                if (row.Name == "Qi Focus")
                {
                    powerPicker = new Picker { Title = Text("Choose an owned adept power"),
                        AutomationId = "focus-bonding-power-picker-" + row.GearId.ToString("N"),
                        ItemsSource = row.Powers?.ToArray() ?? [], SelectedIndex = -1, IsEnabled = !row.Bonded };
                    if (row.Bonded) powerPicker.SelectedItem = row.Powers?.SingleOrDefault(x => x.PowerId == row.PowerId);
                    else if (choice?.PowerId is { } powerId)
                        powerPicker.SelectedItem = row.Powers?.SingleOrDefault(x => x.PowerId == powerId);
                    var picker = powerPicker;
                    AddChoice(picker, screen, row, current,
                        () => new(PowerId: (picker.SelectedItem as CharacterCareerFocusBondingPower)?.PowerId));
                }
                if (CharacterSpiritFocusRules10937.RequiresSpiritType(row.Name))
                {
                    if (row.SpiritType is { Length: > 0 } retained)
                        Notice(Text("Spirit type") + ": " + retained, "focus-bonding-spirit-" + row.GearId.ToString("N"));
                    else
                    {
                        spiritPicker = new Picker { Title = Text("Choose the focus's spirit type"),
                            AutomationId = "focus-bonding-spirit-picker-" + row.GearId.ToString("N"),
                            ItemsSource = CharacterSpiritFocusRules10937.SpiritTypes.ToArray(), SelectedIndex = -1,
                            IsEnabled = !row.Bonded };
                        if (!row.Bonded && choice?.SpiritType is { } spiritType) spiritPicker.SelectedItem = spiritType;
                        var picker = spiritPicker;
                        AddChoice(picker, screen, row, current, () => new(SpiritType: picker.SelectedItem as string));
                    }
                }
                AddAction(row.Bonded ? "Review unbonding" : "Review bonding",
                    "focus-bonding-review-" + row.GearId.ToString("N"), "Checking eligibility and Karma cost…", current, async token =>
                    {
                        string? type = spiritPicker?.SelectedItem as string ?? selected.SpiritType;
                        if (CharacterSpiritFocusRules10937.RequiresSpiritType(selected.Name) && !CharacterSpiritFocusRules10937.IsSpiritType(type))
                        { _notice = Text("Choose the focus's spirit type before reviewing bonding."); return; }
                        Guid? weapon = (weaponPicker?.SelectedItem as CharacterCareerFocusBondingWeapon)?.WeaponId;
                        Guid? power = (powerPicker?.SelectedItem as CharacterCareerFocusBondingPower)?.PowerId;
                        var result = await Coordinator.PreviewCareerFocusBondingAsync(screen, selected, current, token, type, weapon, power);
                        if (!current() || token.IsCancellationRequested) return;
                        _review = result?.Review;
                        if (_review is null) _notice = Text("This focus cannot be changed with its current source, effects, Magic limits, or available Karma. No change was submitted.");
                    });
            }
        }
        var close = NativeTheme.SecondaryButton(PhoneStrings.Get("CommonClose", "Close"));
        close.AutomationId = "sr5-career-focus-bonding-close";
        close.Clicked += async (_, _) => { if (current()) { _operation?.Cancel(); await Navigation.PopAsync(); } }; _body.Add(close);
    }
    private void ClearChoices()
    {
        _choices.Clear();
        _choiceScreen = null;
    }
    private void ReconcileChoices()
    {
        if (_screen is not { Pending: null, Blocker: null, Foci: { } foci } screen
            || screen.Entry != _entry || !Coordinator.IsCareerSocialEntryCurrent(_entry))
        {
            if (_review is { } review) Coordinator.CancelCareerFocusBonding(review);
            _review = null;
            ClearChoices();
            return;
        }
        if (_review is { } staleReview && !ReferenceEquals(staleReview.Screen, screen))
        {
            Coordinator.CancelCareerFocusBonding(staleReview);
            _review = null;
        }
        if (!ReferenceEquals(_choiceScreen, screen)) ClearChoices();
        _choiceScreen = screen;
        foreach (var (focusId, choice) in _choices.ToArray())
        {
            var rows = foci.Where(x => x.GearId == focusId).ToArray();
            if (rows.Length != 1 || !IsCurrentChoice(rows[0], choice)) _choices.Remove(focusId);
        }
    }
    private static bool IsCurrentChoice(CharacterCareerFocusBondingEntry row, FocusChoice choice)
        => !row.Bonded && row.UnsupportedReason is null && (row.Name switch
        {
            "Weapon Focus" => choice.WeaponId is { } weapon && row.Weapons?.Count(x => x.WeaponId == weapon) == 1,
            "Qi Focus" => choice.PowerId is { } power && row.Powers?.Count(x => x.PowerId == power) == 1,
            // These are canonical spirit-type keys, not localized display labels.
            _ => CharacterSpiritFocusRules10937.RequiresSpiritType(row.Name) && string.IsNullOrEmpty(row.SpiritType)
                && choice.SpiritType is { } spirit && CharacterSpiritFocusRules10937.SpiritTypes.Contains(spirit, StringComparer.Ordinal)
        });
    private void AddChoice(Picker picker, CareerFocusBondingScreen screen, CharacterCareerFocusBondingEntry row,
        Func<bool> current, Func<FocusChoice> readChoice)
    {
        picker.SelectedIndexChanged += (_, _) =>
        {
            if (!current() || IsBusyWithFocus || !picker.IsEnabled || !ReferenceEquals(_screen, screen)
                || !ReferenceEquals(_choiceScreen, screen) || !Coordinator.IsCareerSocialEntryCurrent(screen.Entry)) return;
            var choice = readChoice();
            if (IsCurrentChoice(row, choice)) _choices[row.GearId] = choice;
            else _choices.Remove(row.GearId);
        };
        AddInput(picker);
    }
    private void Notice(string message, string id) => _body.Add(new Label { Text = message, AutomationId = id });
    private void AddInput(View input)
    {
        // Bonded weapon and power pickers must stay read-only after a wait.
        if (input.IsEnabled)
        {
            _editable.Add(input);
            input.IsEnabled = !IsBusyWithFocus;
        }
        _body.Add(input);
    }

    private void AddAction(string label, string id, string progress, Func<bool> current, Func<CancellationToken, Task> action)
    {
        var button = NativeTheme.SecondaryButton(Text(label));
        button.AutomationId = id;
        button.Clicked += async (_, _) =>
        {
            if (!current() || IsBusyWithFocus || _lifetime is null) return;
            await RunAsync(async () =>
            {
                if (!current() || IsBusyWithFocus || _lifetime is null) return;
                using var operation = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
                _operation = operation;
                _notice = null;
                foreach (var input in _editable) input.IsEnabled = false;
                button.Text = Text(progress);
                var stop = NativeTheme.SecondaryButton(Text("Stop waiting"));
                stop.AutomationId = "sr5-career-focus-bonding-stop";
                stop.Clicked += (_, _) =>
                {
                    if (!current() || !ReferenceEquals(_operation, operation) || !stop.IsVisible) return;
                    stop.IsVisible = false;
                    operation.Cancel();
                };
                _body.Insert(_body.Children.IndexOf(button) + 1, stop);
                try { await action(operation.Token); }
                catch (OperationCanceledException) when (operation.IsCancellationRequested) { }
                catch (Exception error) when (error is not OutOfMemoryException)
                {
                    if (current())
                    {
                        ClearChoices();
                        _notice = Text("The result could not be checked. Reopen this page to recover the original operation.");
                    }
                }
                finally
                {
                    stop.IsVisible = false;
                    // Reconcile any pending journal entry even when the user stopped waiting.
                    if (current() && _review is null && _lifetime is { IsCancellationRequested: false } lifetime)
                    {
                        button.Text = Text("Loading…");
                        var priorScreen = _screen;
                        _screen = null;
                        try
                        {
                            var screen = await Coordinator.LoadCareerFocusBondingAsync(_entry, current, lifetime.Token);
                            if (current() && !lifetime.IsCancellationRequested)
                            {
                                _screen = screen;
                                // Only this operation's reload may transfer choices to a replacement catalog.
                                if (ReferenceEquals(_choiceScreen, priorScreen) && screen?.Entry == priorScreen?.Entry)
                                    _choiceScreen = screen;
                                ReconcileChoices();
                            }
                        }
                        catch (Exception error) when (error is not OutOfMemoryException)
                        {
                            if (current() && !lifetime.IsCancellationRequested)
                            {
                                ClearChoices();
                                // Keep only an issued pending check for this exact entry. Recovery
                                // revalidates the journal before lookup and never replays the command.
                                if (priorScreen is { Pending: not null } && priorScreen.Entry == _entry
                                    && Coordinator.IsCareerSocialEntryCurrent(_entry))
                                    _screen = priorScreen;
                            }
                        }
                    }
                    button.Text = Text(label);
                    _operation = null;
                    foreach (var input in _editable) input.IsEnabled = true;
                }
            });
        };
        AddInput(button);
    }
    private Task CompleteAsync(CareerFocusBondingResolution? result, Func<bool> current, CancellationToken token)
    {
        if (!current() || _lifetime is not { IsCancellationRequested: false } || result is null
            || result.Entry.Owner != _entry.Owner || !result.Entry.Runner.SameSelection(_entry.Runner)
            || !Coordinator.IsCareerSocialEntryCurrent(result.Entry)
            || token.IsCancellationRequested && result.Status != CareerFocusBondingStatus.Pending) return Task.CompletedTask;
        // A stopped operation may still carry an admitted post-load entry.
        // The lifetime-token reload in finally exposes only the original pending check.
        ClearChoices();
        _entry = result.Entry; _review = null;
        _notice = result.Status == CareerFocusBondingStatus.NotStarted
            ? Text("Could not start the focus change. Check available storage and unfinished focus changes.")
            : result.Status == CareerFocusBondingStatus.NotApplied
            ? Text("The original operation was not applied. A new review is required.")
            : result.Status == CareerFocusBondingStatus.Saved && result.Receipt is { NeverApplied: false, Quote: { } quote }
                ? string.Format(CultureInfo.CurrentCulture, Text("Saved. Karma: {0}."), quote.KarmaAfter)
            : Text("A focus bonding result is pending. Check the original operation before making another change.");
        return Task.CompletedTask;
    }
}
