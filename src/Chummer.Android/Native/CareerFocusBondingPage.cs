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
    private bool _busy;
    private long _render;
    internal CareerFocusBondingPage(RunnerSessionCoordinator coordinator, CareerSocialEntry entry, Guid? selectedFocus = null) : base(coordinator)
    {
        _entry = entry; _selectedFocus = selectedFocus;
        Title = Text("Career · Focus bonding"); AutomationId = "sr5-career-focus-bonding-page";
        Content = new ScrollView { Content = _body };
    }
    private static string Text(string text) => Sr5CareerFlowStrings.Text(text);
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
        _screen = await Coordinator.LoadCareerFocusBondingAsync(_entry, CurrentLoad, linked.Token);
    }
    protected override void OnDisappearing()
    {
        _operation?.Cancel(); _lifetime?.Cancel(); _lifetime?.Dispose(); _lifetime = null;
        if (_review is { } review) Coordinator.CancelCareerFocusBonding(review);
        _review = null; _screen = null; _notice = null;
        base.OnDisappearing();
    }
    protected override void Refresh()
    {
        _render++; var current = CurrentPage(); _body.Clear(); _body.Add(NativeTheme.Title(Title));
        if (_notice is not null) Notice(_notice, "sr5-career-focus-bonding-notice");
        if (!Coordinator.IsCareerSocialEntryCurrent(_entry) || _screen is null)
        {
            Notice(Text("Focus bonding is unavailable. Reopen this saved runner to check its state."), "sr5-career-focus-bonding-unavailable");
        }
        else if (_screen.Pending is not null)
        {
            Notice(Text("A focus bonding result is pending. Check the original operation before making another change."), "sr5-career-focus-bonding-pending");
            AddAction("Check focus bond", "sr5-career-focus-bonding-recover", current, async token =>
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
            AddAction("Confirm focus change", "sr5-career-focus-bonding-confirm", current, async token =>
            {
                _review = null;
                await CompleteAsync(await Coordinator.ConfirmCareerFocusBondingAsync(review, current, token), current, token);
            });
            var cancel = NativeTheme.SecondaryButton(Text("Cancel review")); cancel.AutomationId = "sr5-career-focus-bonding-cancel";
            cancel.Clicked += (_, _) => { if (current() && !_busy) { Coordinator.CancelCareerFocusBonding(review); _review = null; Refresh(); } };
            _body.Add(cancel);
        }
        else if (_screen.Blocker is not null)
        {
            Notice(Text("The saved entity, selected settings, or effect authority could not be verified. No change was submitted."), "sr5-career-focus-bonding-blocker");
        }
        else
        {
            var rows = _screen.Foci?.Where(x => _selectedFocus is null || x.GearId == _selectedFocus).ToArray() ?? [];
            if (rows.Length == 0) Notice(Text("No owned focus is available."), "sr5-career-focus-bonding-empty");
            foreach (var row in rows)
            {
                var selected = row;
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
                    _body.Add(weaponPicker);
                }
                Picker? spiritPicker = null;
                Picker? powerPicker = null;
                if (row.Name == "Qi Focus")
                {
                    powerPicker = new Picker { Title = Text("Choose an owned adept power"),
                        AutomationId = "focus-bonding-power-picker-" + row.GearId.ToString("N"),
                        ItemsSource = row.Powers?.ToArray() ?? [], SelectedIndex = -1, IsEnabled = !row.Bonded };
                    if (row.Bonded) powerPicker.SelectedItem = row.Powers?.SingleOrDefault(x => x.PowerId == row.PowerId);
                    _body.Add(powerPicker);
                }
                if (CharacterSpiritFocusRules10937.RequiresSpiritType(row.Name))
                {
                    if (row.SpiritType is { Length: > 0 } retained)
                        Notice(Text("Spirit type") + ": " + retained, "focus-bonding-spirit-" + row.GearId.ToString("N"));
                    else
                    {
                        spiritPicker = new Picker { Title = Text("Choose the focus's spirit type"),
                            AutomationId = "focus-bonding-spirit-picker-" + row.GearId.ToString("N"),
                            ItemsSource = CharacterSpiritFocusRules10937.SpiritTypes.ToArray(), SelectedIndex = -1 };
                        _body.Add(spiritPicker);
                    }
                }
                AddAction(row.Bonded ? "Review unbonding" : "Review bonding",
                    "focus-bonding-review-" + row.GearId.ToString("N"), current, async token =>
                    {
                        string? type = spiritPicker?.SelectedItem as string ?? selected.SpiritType;
                        if (CharacterSpiritFocusRules10937.RequiresSpiritType(selected.Name) && !CharacterSpiritFocusRules10937.IsSpiritType(type))
                        { _notice = Text("Choose the focus's spirit type before reviewing bonding."); return; }
                        Guid? weapon = (weaponPicker?.SelectedItem as CharacterCareerFocusBondingWeapon)?.WeaponId;
                        Guid? power = (powerPicker?.SelectedItem as CharacterCareerFocusBondingPower)?.PowerId;
                    var result = await Coordinator.PreviewCareerFocusBondingAsync(_screen, selected, current, token, type, weapon, power);
                        if (!current()) return;
                        _review = result?.Review;
                    if (_review is null) _notice = Text("This focus cannot be changed with its current source, effects, Magic limits, or available Karma. No change was submitted.");
                    });
            }
        }
        var stop = NativeTheme.SecondaryButton(Text("Stop waiting")); stop.AutomationId = "sr5-career-focus-bonding-stop";
        stop.Clicked += (_, _) => { if (current()) _operation?.Cancel(); }; _body.Add(stop);
        var close = NativeTheme.SecondaryButton(PhoneStrings.Get("CommonClose", "Close"));
        close.Clicked += async (_, _) => { if (current()) { _operation?.Cancel(); await Navigation.PopAsync(); } }; _body.Add(close);
    }
    private void Notice(string message, string id) => _body.Add(new Label { Text = message, AutomationId = id });
    private void AddAction(string label, string id, Func<bool> current, Func<CancellationToken, Task> action)
    {
        var button = NativeTheme.SecondaryButton(Text(label)); button.AutomationId = id; button.IsEnabled = !_busy;
        button.Clicked += async (_, _) => await RunAsync(async () =>
        {
            if (!current() || _busy || _lifetime is null) return;
            _busy = true; button.IsEnabled = false;
            using var operation = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token); _operation = operation;
            try { await action(operation.Token); }
            catch (Exception error) when (error is not OutOfMemoryException)
            { if (current()) _notice = Text("The result could not be checked. Reopen this page to recover the original operation."); }
            finally
            {
                if (current() && _review is null && _lifetime is { IsCancellationRequested: false } lifetime)
                {
                    _screen = null;
                    try { _screen = await Coordinator.LoadCareerFocusBondingAsync(_entry, current, lifetime.Token); }
                    catch (Exception error) when (error is not OutOfMemoryException) { }
                }
                _busy = false; _operation = null;
            }
        });
        _body.Add(button);
    }
    private Task CompleteAsync(CareerFocusBondingResolution? result, Func<bool> current, CancellationToken token)
    {
        if (!current() || token.IsCancellationRequested || result is null) return Task.CompletedTask;
        _entry = result.Entry; _review = null;
        _notice = result.Status == CareerFocusBondingStatus.NotApplied
            ? Text("The original operation was not applied. A new review is required.")
            : result.Status == CareerFocusBondingStatus.Saved && result.Receipt is { NeverApplied: false, Quote: { } quote }
                ? string.Format(CultureInfo.CurrentCulture, Text("Saved. Karma: {0}."), quote.KarmaAfter)
            : Text("A focus bonding result is pending. Check the original operation before making another change.");
        return Task.CompletedTask;
    }
}
