using System.Text.Json;
using Chummer.Contracts.Characters;
using Chummer.Presentation.Overview;
using Q = Chummer.Android.Native.Sr5QuickActionsText;

namespace Chummer.Android.Native;

internal sealed partial class Sr5LocalPlayPanel
{
    private readonly Sr5QuickActionStore _quickFavorites = new(
        key => Preferences.Default.Get<string?>(key, null),
        (key, value) => Preferences.Default.Set(key, value));
    private readonly Sr5QuickRollGate _quickRoll = new();
    private CharacterWeaponsSection? _quickWeapons;
    private Sr5LocalPlayContext? _quickWeaponsContext;
    private Sr5QuickActionsSource? _quickFreshSource;
    private Sr5LocalPlayFrame? _quickFreshForFrame;
    private bool _manageQuickFavorites;
    private bool _quickExplanationBusy;
    private string? _quickNotice;

    private async Task LoadQuickActionWeaponsAsync(Sr5LocalPlayPresenter presenter, CancellationToken token)
    {
        _quickWeapons = null;
        _quickWeaponsContext = null;
        _quickFreshSource = null;
        _quickFreshForFrame = null;
        if (presenter.Screen.Frame is not { } frame || !presenter.IsCurrent(frame)) return;
        try
        {
            var weapons = await coordinator.ReadQuickActionWeaponsAsync(frame.Context,
                () => _visible && ReferenceEquals(_presenter, presenter) && presenter.IsCurrent(frame), token);
            if (token.IsCancellationRequested || !_visible || !ReferenceEquals(_presenter, presenter)
                || !presenter.IsCurrent(frame)) return;
            _quickWeapons = weapons;
            _quickWeaponsContext = frame.Context;
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or UnauthorizedAccessException or JsonException)
        { /* Weapon availability fails closed; Perception remains independently usable. */ }
    }

    private void RenderQuickActions(Sr5LocalPlayPresenter presenter)
    {
        if (presenter.Screen.Frame is not { } frame || !presenter.IsCurrent(frame)
            || presenter.Screen.Pending is not null) return;
        long generation = _renderGeneration;
        bool OwnsView() => _visible && generation == _renderGeneration && ReferenceEquals(_presenter, presenter);
        bool Current() => _visible && !_working && !_quickExplanationBusy && !presenter.IsBusy && generation == _renderGeneration
            && ReferenceEquals(_presenter, presenter) && presenter.IsCurrent(frame)
            && presenter.Screen.Pending is null && Capture() == frame.Context;
        var source = ReferenceEquals(_quickFreshForFrame, frame) && _quickFreshSource is { } freshSource
            ? freshSource : new Sr5QuickActionsSource(frame, _quickWeaponsContext == frame.Context ? _quickWeapons : null);
        body.Add(NativeTheme.Eyebrow(Q.Text("Favorites")));
        body.Add(NativeTheme.Body(Q.Text("Rolls do not spend ammunition or Edge and do not apply damage."), NativeTheme.Muted));
        Sr5QuickActionFavorites favorites;
        try { favorites = _quickFavorites.Read(frame.Context); }
        catch (Exception e) when (e is IOException or InvalidOperationException or UnauthorizedAccessException or JsonException)
        {
            body.Add(NativeTheme.Body(Q.Text("Favorites could not be read or saved on this device."), NativeTheme.Muted));
            return;
        }
        if (_quickNotice is { } notice) body.Add(NativeTheme.Body(Q.Text(notice), NativeTheme.Muted));
        bool empty = !favorites.PerceptionPinned && !favorites.PrimaryPinned;
        if (empty) body.Add(NativeTheme.Body(Q.Text("No favorites yet. Pin Perception or choose an equipped primary weapon.")));
        if (favorites.PerceptionPinned) Card(Sr5QuickActionKind.Perception);
        if (favorites.PrimaryPinned) Card(Sr5QuickActionKind.PrimaryWeapon);
        var manage = QuickButton(Q.Text(_manageQuickFavorites ? "Done" : "Manage favorites"), "sr5-quick-manage");
        manage.Clicked += (_, _) => { if (!Current()) return; _manageQuickFavorites = !_manageQuickFavorites; Render(); };
        body.Add(manage);
        if (!_manageQuickFavorites && !empty) return;
        if (!favorites.PerceptionPinned) PinControl(Sr5QuickActionKind.Perception);
        var choices = source.EquippedWeapons;
        var picker = new Picker { Title = Q.Text("Choose primary weapon"), AutomationId = "sr5-quick-primary-picker", MinimumHeightRequest = 48 };
        foreach (var weapon in choices)
            picker.Items.Add((string.IsNullOrWhiteSpace(weapon.CustomName) ? weapon.Name : weapon.CustomName + " · " + weapon.Name)
                + " · " + Guid.Parse(weapon.Guid).ToString("D")[..8]);
        picker.SelectedIndex = choices.ToList().FindIndex(w => Guid.Parse(w.Guid) == favorites.PrimaryWeaponId);
        SemanticProperties.SetDescription(picker, Q.Text("Choose primary weapon"));
        picker.SelectedIndexChanged += (_, _) =>
        {
            if (!Current() || _quickRoll.IsBusy || picker.SelectedIndex < 0 || picker.SelectedIndex >= choices.Count) return;
            Save(favorites with { PrimaryWeaponId = Guid.Parse(choices[picker.SelectedIndex].Guid) });
        };
        body.Add(picker);
        if (!favorites.PrimaryPinned) PinControl(Sr5QuickActionKind.PrimaryWeapon);

        void Save(Sr5QuickActionFavorites updated)
        {
            if (!Current() || _quickRoll.IsBusy) return;
            try
            {
                if (!_quickFavorites.Write(frame.Context, updated, Current)) return;
                _quickNotice = null;
            }
            catch (Exception e) when (e is IOException or InvalidOperationException or UnauthorizedAccessException or JsonException)
            { _quickNotice = "Favorites could not be read or saved on this device."; }
            if (Current()) Render();
        }

        void PinControl(Sr5QuickActionKind kind)
        {
            var action = source.Resolve(kind, favorites);
            bool pinned = kind == Sr5QuickActionKind.Perception ? favorites.PerceptionPinned : favorites.PrimaryPinned;
            string label = Q.Text(kind == Sr5QuickActionKind.Perception ? "Perception" : "Primary weapon");
            var pin = QuickButton(Q.Format(pinned ? "Unpin {0}" : "Pin {0}", label),
                kind == Sr5QuickActionKind.Perception ? "sr5-quick-perception-pin" : "sr5-quick-primary-pin");
            pin.IsEnabled = pinned || (kind == Sr5QuickActionKind.Perception ? action.Skill is not null : favorites.PrimaryWeaponId is not null);
            pin.Clicked += (_, _) => Save(kind == Sr5QuickActionKind.Perception
                ? favorites with { PerceptionId = pinned ? null : action.Identity, PerceptionPinned = !pinned }
                : favorites with { PrimaryPinned = !pinned });
            body.Add(pin);
            if (!pinned && action.Block is { } block) body.Add(NativeTheme.Body(Q.Text(block), NativeTheme.Muted));
        }

        void Card(Sr5QuickActionKind kind)
        {
            var action = source.Resolve(kind, favorites);
            string label = Q.Text(action.Label);
            string id = kind == Sr5QuickActionKind.Perception ? "sr5-quick-perception" : "sr5-quick-primary";
            var total = NativeTheme.Body(action.Pool is { } pool ? Q.Format("{0} · {1} dice", label, pool)
                : Q.Format("{0} · pool unavailable", label));
            total.AutomationId = id + "-pool";
            body.Add(total);
            if (action.Block is { } block) body.Add(NativeTheme.Body(Q.Text(block), NativeTheme.Muted));
            var roll = QuickButton(Q.Format("Roll {0} · {1} dice", label, action.Pool?.ToString() ?? "—"), id + "-roll");
            roll.IsEnabled = action.CanRoll && !_quickRoll.IsBusy;
            roll.Clicked += async (_, _) =>
            {
                if (!Current() || !action.CanRoll || _quickRoll.IsBusy) return;
                roll.IsEnabled = false;
                string? refusal = null;
                try
                {
                    bool rolled = await _quickRoll.RollAsync(Current, async () =>
                    {
                        var fresh = await coordinator.ReadQuickActionsAsync(frame.Context, Current, CancellationToken.None);
                        if (!Current() || fresh is null) return null;
                        var latest = _quickFavorites.Read(frame.Context);
                        if (latest != favorites) return null;
                        _quickFreshSource = fresh;
                        _quickFreshForFrame = frame;
                        var resolved = fresh.Resolve(kind, latest);
                        refusal = resolved.Block;
                        return resolved.Identity == action.Identity ? resolved : null;
                    }, (fresh, current) => Sr5QuickDiceRollView.ShowAsync(coordinator, fresh.Pool!.Value, Q.Text(fresh.Label), current));
                    if (OwnsView()) _quickNotice = rolled ? null : refusal ?? "The runner or rules changed. Reload Play before rolling.";
                }
                catch (OperationCanceledException) { }
                catch (Exception e) when (e is IOException or InvalidOperationException or UnauthorizedAccessException or JsonException)
                { if (OwnsView()) _quickNotice = "The runner or rules changed. Reload Play before rolling."; }
                // Retire this button even if the shared UI completed synchronously.
                if (OwnsView()) Render();
            };
            body.Add(roll);
            var why = QuickButton(Q.Format("Why {0}?", label), id + "-why");
            why.Clicked += async (_, _) =>
            {
                if (!Current() || _quickRoll.IsBusy || showQuickActionExplanation is null) return;
                _quickExplanationBusy = true;
                try { await showQuickActionExplanation(Q.Format("Why {0}?", label), ExplainQuickAction(source, action)); }
                catch (Exception e) when (e is InvalidOperationException or OperationCanceledException) { }
                finally { _quickExplanationBusy = false; }
            };
            body.Add(why);
            PinControl(kind);
        }
    }

    private static Button QuickButton(string label, string id)
    {
        var button = NativeTheme.SecondaryButton(label);
        button.AutomationId = id;
        button.MinimumHeightRequest = 48;
        SemanticProperties.SetDescription(button, label);
        return button;
    }

    private static string ExplainQuickAction(Sr5QuickActionsSource source, Sr5QuickAction action)
    {
        var lines = new List<string> { action.Pool is { } pool
            ? Q.Format("{0} · {1} dice", Q.Text(action.Label), pool)
            : Q.Format("{0} · pool unavailable", Q.Text(action.Label)) };
        if (action.Block is { } block) lines.Add(Q.Text(block));
        if (action.Pool is not null && action.Skill is { } skill)
            lines.Add(Q.Format("Effective skill rating: {0}; attribute: {1}.", skill.EffectiveRating?.ToString() ?? "—", skill.Attribute));
        var play = source.Frame.Snapshot.Play;
        int? wounds = play?.Derived.Condition?.WoundModifier ?? play?.Derived.AiCondition?.WoundModifier;
        if (action.Pool is not null && wounds is { } modifier)
            lines.Add(Q.Format("Current wound modifier: {0} (already included).", modifier));
        if (action.Pool is not null && play?.MechanicalEffects is { } effects)
            lines.Add(Q.Format("Current sustaining modifier: {0} (already included).", effects.DicePoolPenalty));
        if (action.Pool is not null && action.Weapon is { } weapon)
            lines.Add(Q.Format("Weapon focus dice: {0} (already included).", weapon.FocusDice));
        if (action.Pool is not null)
            lines.Add(Q.Text("Current rules total; wounds and supported effects are already included. Situational choices, limits and damage are handled separately."));
        if (action.Kind == Sr5QuickActionKind.PrimaryWeapon && action.Block is not null)
            lines.Add(Q.Text("Only source-backed ordinary melee pools are currently available here. Other weapon tests need additional rules support."));
        return string.Join("\n\n", lines);
    }
}
