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
    private CancellationTokenSource? _quickChoiceRead;
    private CancellationTokenSource? _quickRollRead;
    private Action? _quickRollReleased;
    private bool _quickExplanationBusy;
    private string? _quickNotice;
    private Sr5QuickRangedReview? _quickRangedReview;

    private void CancelQuickReads()
    {
        var choices = _quickChoiceRead;
        var roll = _quickRollRead;
        _quickChoiceRead = null;
        _quickRollRead = null;
        _quickRollReleased = null;
        choices?.Cancel();
        roll?.Cancel();
    }

    private async Task LoadQuickActionWeaponsAsync(Sr5LocalPlayPresenter presenter, CancellationToken token)
    {
        CancelQuickReads();
        _manageQuickFavorites = false;
        _quickWeapons = null;
        _quickWeaponsContext = null;
        _quickFreshSource = null;
        _quickFreshForFrame = null;
        _quickRangedReview = null;
        if (presenter.Screen.Pending is not null || presenter.Screen.Frame is not { } frame || !presenter.IsCurrent(frame)) return;
        try
        {
            // A runner with no loaded totals and no pinned weapon has no
            // equipment to render. Manage favorites can still request the list.
            if (frame.Snapshot.Play?.Weapons is not { Count: > 0 }
                && !_quickFavorites.Read(frame.Context).PrimaryPinned) return;
            var weapons = await coordinator.ReadQuickActionWeaponsAsync(frame.Context,
                () => _visible && ReferenceEquals(_presenter, presenter) && presenter.IsCurrent(frame), token);
            if (token.IsCancellationRequested || !_visible || !ReferenceEquals(_presenter, presenter)
                || !presenter.IsCurrent(frame)) return;
            _quickWeapons = weapons;
            _quickWeaponsContext = frame.Context;
        }
        catch (Exception e) when (e is IOException or InvalidDataException or InvalidOperationException or UnauthorizedAccessException or JsonException)
        { /* Equipment and ammo availability fail closed; skill pools remain independent. */ }
    }

    private void RenderQuickActions(Sr5LocalPlayPresenter presenter)
    {
        CancelQuickReads();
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
        catch (Exception e) when (e is IOException or InvalidDataException or InvalidOperationException or UnauthorizedAccessException or JsonException)
        {
            body.Add(NativeTheme.Body(Q.Text("Favorites could not be read or saved on this device."), NativeTheme.Muted));
            return;
        }
        if (_quickNotice is { } notice) body.Add(NativeTheme.Body(Q.Text(notice), NativeTheme.Muted));
        bool empty = !favorites.PerceptionPinned && !favorites.PrimaryPinned;
        if (empty) body.Add(NativeTheme.Body(Q.Text("No favorites yet. Pin Perception or choose an equipped primary weapon.")));
        if (favorites.PerceptionPinned) Card(Sr5QuickActionKind.Perception);
        if (favorites.PrimaryPinned) Card(Sr5QuickActionKind.PrimaryWeapon);
        var manage = QuickButton(Q.Text(_manageQuickFavorites ? "Done" : empty ? "Choose primary weapon" : "Manage favorites"), "sr5-quick-manage");
        manage.Clicked += async (_, _) =>
        {
            if (!Current() || _quickRoll.IsBusy || _quickChoiceRead is not null) return;
            if (!_manageQuickFavorites && source.Weapons is null)
            {
                using var read = new CancellationTokenSource();
                _quickChoiceRead = read;
                string original = manage.Text;
                manage.IsEnabled = false;
                manage.Text = Q.Text("Loading equipment…");
                SemanticProperties.SetDescription(manage, manage.Text);
                bool StillHere() => !read.IsCancellationRequested && ReferenceEquals(_quickChoiceRead, read)
                    && Current() && !_quickRoll.IsBusy;
                CharacterWeaponsSection? choices = null;
                try
                {
                    choices = await coordinator.ReadQuickActionWeaponsAsync(frame.Context, StillHere, read.Token);
                }
                catch (OperationCanceledException) when (read.IsCancellationRequested) { return; }
                catch (Exception e) when (e is IOException or InvalidDataException or InvalidOperationException
                    or UnauthorizedAccessException or JsonException or OperationCanceledException)
                { /* Keep saved favorites unchanged and allow an explicit retry. */ }
                finally
                {
                    if (ReferenceEquals(_quickChoiceRead, read))
                    {
                        _quickChoiceRead = null;
                        if (OwnsView())
                        {
                            manage.Text = original;
                            SemanticProperties.SetDescription(manage, original);
                            manage.IsEnabled = true;
                        }
                    }
                }
                if (read.IsCancellationRequested || !Current() || _quickRoll.IsBusy) return;
                if (choices is null)
                {
                    _quickNotice = "Equipment could not be loaded. Try again.";
                    Render();
                    return;
                }
                _quickWeapons = choices;
                _quickWeaponsContext = frame.Context;
                if (ReferenceEquals(_quickFreshForFrame, frame))
                    _quickFreshSource = source with { Weapons = choices };
                _quickNotice = null;
            }
            _manageQuickFavorites = !_manageQuickFavorites;
            Render();
        };
        body.Add(manage);
        if (!_manageQuickFavorites && !empty) return;
        if (!favorites.PerceptionPinned) PinControl(Sr5QuickActionKind.Perception);
        if (!_manageQuickFavorites) return;
        var choices = source.EquippedWeapons;
        if (choices.Count == 0)
        {
            body.Add(NativeTheme.Body(Q.Text("No equipped weapons available."), NativeTheme.Muted));
            return;
        }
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
                if (updated.PrimaryWeaponId != favorites.PrimaryWeaponId || updated.PrimaryPinned != favorites.PrimaryPinned)
                    _quickRangedReview = null;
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
            if (!pinned && action.Block is { } block) body.Add(NativeTheme.Body(Q.Block(block), NativeTheme.Muted));
        }

        void Card(Sr5QuickActionKind kind)
        {
            if (kind == Sr5QuickActionKind.PrimaryWeapon && source.RangedOptions(favorites) is { } options
                && favorites.PrimaryWeaponId is { } weaponId)
            {
                string key = source.ReviewKey;
                if (_quickRangedReview is not { } review || review.Key != key || review.WeaponId != weaponId)
                    _quickRangedReview = new(key, weaponId, new("", "", null, false, false, false));
                RenderRangedInputs(options, _quickRangedReview);
            }
            else if (kind == Sr5QuickActionKind.PrimaryWeapon) _quickRangedReview = null;
            var reviewed = kind == Sr5QuickActionKind.PrimaryWeapon ? _quickRangedReview : null;
            var action = source.Resolve(kind, favorites, reviewed?.Choice);
            string label = Q.Text(action.Label);
            string id = kind == Sr5QuickActionKind.Perception ? "sr5-quick-perception" : "sr5-quick-primary";
            var total = NativeTheme.Body(action.Pool is { } pool ? Q.Format("{0} · {1} dice", label, pool)
                : Q.Format("{0} · pool unavailable", label));
            total.AutomationId = id + "-pool";
            body.Add(total);
            if (action.Block is { } block) body.Add(NativeTheme.Body(Q.Block(block), NativeTheme.Muted));
            if (action.Block is not null && kind == Sr5QuickActionKind.PrimaryWeapon
                && action.Weapon is null && reviewed is null)
                body.Add(NativeTheme.Body(Q.Text("Review the shot inputs if offered. Otherwise equip a supported weapon and reload Play; use advanced dice for unsupported tests."), NativeTheme.Muted));
            var roll = QuickButton(Q.Format("Roll {0} · {1} dice", label, action.Pool?.ToString() ?? "—"), id + "-roll");
            roll.IsEnabled = action.CanRoll && !_quickRoll.IsBusy;
            // A new appearance may render before the previous read winds down.
            // Restore only the current buttons, without rendering the old result.
            if (action.CanRoll && _quickRoll.IsBusy)
                _quickRollReleased += () => { if (Current()) roll.IsEnabled = true; };
            roll.Clicked += async (_, _) =>
            {
                if (!Current() || !action.CanRoll || _quickRoll.IsBusy) return;
                using var read = new CancellationTokenSource();
                _quickRollRead = read;
                bool StillHere() => !read.IsCancellationRequested && Current();
                roll.IsEnabled = false;
                roll.Text = Q.Text("Checking dice pool…");
                SemanticProperties.SetDescription(roll, roll.Text);
                using var wait = CancellationTokenSource.CreateLinkedTokenSource(read.Token);
                var feedback = ShowRollWaitAsync(roll, () => ReferenceEquals(_quickRollRead, read) && OwnsView(), wait.Token);
                string? refusal = null;
                try
                {
                    bool rolled = await _quickRoll.RollAsync(StillHere, async () =>
                    {
                        var fresh = await coordinator.ReadQuickActionsAsync(frame.Context, StillHere, read.Token,
                            includeEquipment: kind == Sr5QuickActionKind.PrimaryWeapon || favorites.PrimaryPinned || _manageQuickFavorites);
                        if (!StillHere()) return null;
                        if (fresh is null)
                        {
                            if (action.RangedWeapon is not null) _quickRangedReview = null;
                            return null;
                        }
                        var latest = _quickFavorites.Read(frame.Context);
                        if (latest != favorites) return null;
                        _quickFreshSource = fresh;
                        _quickFreshForFrame = frame;
                        if (action.RangedWeapon is not null && (reviewed is null || _quickRangedReview != reviewed
                            || fresh.ReviewKey != reviewed.Key))
                        {
                            _quickRangedReview = null;
                            refusal = "The ranged attack context changed. Review the weapon and shot inputs again.";
                            return null;
                        }
                        var resolved = fresh.Resolve(kind, latest, reviewed?.Choice);
                        refusal = resolved.Block;
                        return resolved.Identity == action.Identity ? resolved : null;
                    }, (fresh, current) =>
                    {
                        wait.Cancel();
                        return Sr5QuickDiceRollView.ShowAsync(coordinator, fresh.Pool!.Value, Q.Text(fresh.Label),
                            () => current() && (reviewed is null || _quickRangedReview == reviewed));
                    });
                    if (!read.IsCancellationRequested && OwnsView())
                        _quickNotice = rolled ? null : refusal ?? "The runner or rules changed. Reload Play before rolling.";
                }
                catch (OperationCanceledException) { }
                catch (Exception e) when (e is IOException or InvalidOperationException or UnauthorizedAccessException or JsonException)
                { if (!read.IsCancellationRequested && OwnsView()) _quickNotice = "The runner or rules changed. Reload Play before rolling."; }
                finally
                {
                    wait.Cancel();
                    if (ReferenceEquals(_quickRollRead, read)) _quickRollRead = null;
                    var release = _quickRollReleased;
                    _quickRollReleased = null;
                    release?.Invoke();
                    await feedback;
                }
                // Retire this button even if the shared UI completed synchronously.
                if (!read.IsCancellationRequested && OwnsView()) Render();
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

        void RenderRangedInputs(Sr5QuickRangedOptions options, Sr5QuickRangedReview review)
        {
            var choice = review.Choice;
            body.Add(NativeTheme.Body(Q.Text("Review an ordinary single shot. These declarations do not confirm loaded ammunition."), NativeTheme.Muted));
            Pick("Fire mode", "sr5-quick-ranged-mode", options.FireModes, options.FireModes,
                choice.FireMode, value => choice with { FireMode = value });
            body.Add(NativeTheme.Body(Q.Format("Minimum range: {0} m.", options.MinimumMeters), NativeTheme.Muted));
            Pick("Range band", "sr5-quick-ranged-range", options.Ranges.Select(b => b.Name).ToArray(),
                options.Ranges.Select(b => Q.Format("{0} · up to {1} m · modifier {2}", Q.Text(b.Name), b.MaximumMeters, b.Modifier)).ToArray(),
                choice.RangeBand, value => choice with { RangeBand = value });
            Pick("Applicable specialization", "sr5-quick-ranged-specialization", options.Specializations,
                options.Specializations.Select(s => s.Length == 0 ? Q.Text("None") : s).ToArray(),
                choice.Specialization, value => choice with { Specialization = value });
            Declare("No prior recoil", "sr5-quick-ranged-recoil", choice.NoPriorRecoil,
                value => choice with { NoPriorRecoil = value });
            Declare("No ammunition test or range modifiers", "sr5-quick-ranged-ammunition", choice.NoAmmunitionTestModifiers,
                value => choice with { NoAmmunitionTestModifiers = value });
            Declare("No other situational modifiers", "sr5-quick-ranged-situation", choice.NoOtherSituationalModifiers,
                value => choice with { NoOtherSituationalModifiers = value });

            void Set(CharacterSr5RangedAttackChoice value)
            {
                if (!Current() || _quickRoll.IsBusy || _quickRangedReview != review) return;
                _quickRangedReview = review with { Choice = value };
                _quickNotice = null;
                Render();
            }
            void Pick(string title, string id, IReadOnlyList<string> values, IReadOnlyList<string> labels,
                string? selected, Func<string, CharacterSr5RangedAttackChoice> changed)
            {
                body.Add(NativeTheme.Body(Q.Text(title)));
                var input = new Picker { Title = Q.Text(title), AutomationId = id, MinimumHeightRequest = 48 };
                foreach (string label in labels) input.Items.Add(label);
                input.SelectedIndex = values.ToList().FindIndex(value => value == selected);
                SemanticProperties.SetDescription(input, Q.Text(title));
                input.SelectedIndexChanged += (_, _) =>
                {
                    if (input.SelectedIndex >= 0 && input.SelectedIndex < values.Count)
                        Set(changed(values[input.SelectedIndex]));
                };
                body.Add(input);
            }
            void Declare(string title, string id, bool selected, Func<bool, CharacterSr5RangedAttackChoice> changed)
            {
                body.Add(NativeTheme.Body(Q.Text(title)));
                var input = new CheckBox { IsChecked = selected, AutomationId = id, MinimumHeightRequest = 48 };
                SemanticProperties.SetDescription(input, Q.Text(title));
                input.CheckedChanged += (_, e) => Set(changed(e.Value));
                body.Add(input);
            }
        }
    }

    private static async Task ShowRollWaitAsync(Button roll, Func<bool> ownsButton, CancellationToken token)
    {
        var elapsed = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            while (true)
            {
                await Task.Delay(TimeSpan.FromSeconds(5), token);
                // Only check the view here. The pending read can hold the runner's authority lock.
                if (token.IsCancellationRequested || !ownsButton()) return;
                roll.Text = Q.Format("Checking dice pool… {0} s", (long)elapsed.Elapsed.TotalSeconds);
                SemanticProperties.SetDescription(roll, roll.Text);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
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
        if (action.Block is { } block) lines.Add(Q.Block(block));
        if (action.Pool is not null)
        {
            // Explain only this reviewed action and frame. Do not reconstruct a
            // pool, match a melee skill by name, or infer effects from annotations.
            var play = source.Frame.Snapshot.Play;
            if (action.Skill is { } skill)
            {
                var attributes = play?.Derived.Attributes.Where(a => a.Name == skill.Attribute).ToArray() ?? [];
                lines.Add(Q.Format("Pool source: {0}.", Q.Text(skill.Name)));
                lines.Add(Q.Format("Effective skill rating: {0}; attribute {1}: {2}.",
                    skill.EffectiveRating?.ToString() ?? Q.Text("Unavailable"), skill.Attribute,
                    attributes.Length == 1 ? attributes[0].Total.ToString() : Q.Text("Unavailable")));
            }
            else if (action.Weapon is { } melee)
            {
                lines.Add(Q.Format("Pool source: {0} attack.", melee.Skill));
                lines.Add(Q.Text("Skill rating and attribute contributions are unavailable for this weapon test."));
            }
            else lines.Add(Q.Text("Pool source attribution is unavailable for this action."));

            if (action.Weapon is { } weapon)
            {
                if (weapon.UnpenalizedDicePool is { } basis)
                    lines.Add(Q.Format("Attack pool before wounds and sustaining: {0} dice (includes weapon focus).", basis));
                lines.Add(Q.Format("Weapon focus dice: {0} (already included).", weapon.FocusDice));
                lines.Add(Q.Text("Specialization attribution is unavailable for this weapon test."));
            }
            else if (action.RangedWeapon is { } ranged && action.RangedChoice is { } choice)
            {
                if (ranged.UnpenalizedDicePool is { } basis)
                    lines.Add(Q.Format("Attack pool before wounds, sustaining, range and specialization: {0} dice.", basis));
                lines.Add(Q.Format("Fire mode: {0}; range: {1}; specialization: {2}.", choice.FireMode,
                    Q.Text(choice.RangeBand), choice.Specialization is { Length: > 0 } spec ? spec : Q.Text("None")));
                if (action.Specialization is { } specialization)
                    lines.Add(Q.Format("Applicable specialization bonus: {0} dice (already included).", specialization.Bonus));
                if (action.RangeBand is { } band)
                    lines.Add(Q.Format("Range modifier: {0} (already included).", band.Modifier));
            }
            else if (action.Kind == Sr5QuickActionKind.Perception)
                lines.Add(Q.Text("No specialization is applied to this ordinary Perception pool. Applicability needs a separate review."));

            // Ranged action facts take precedence over general condition/effect
            // values. Missing evidence is unknown, never a zero contribution.
            int? wounds = action.RangedWeapon?.WoundModifier
                ?? play?.Derived.Condition?.WoundModifier ?? play?.Derived.AiCondition?.WoundModifier;
            lines.Add(wounds is { } woundModifier
                ? Q.Format("Current wound modifier: {0} (already included).", woundModifier)
                : Q.Text("Wound modifier attribution is unavailable for this action."));
            int? sustaining = action.RangedWeapon?.SustainingModifier ?? play?.MechanicalEffects?.DicePoolPenalty;
            lines.Add(sustaining is { } sustainingModifier
                ? Q.Format("Current sustaining modifier: {0} (already included).", sustainingModifier)
                : Q.Text("Sustaining modifier attribution is unavailable for this action."));
            // Runtime/catalog digests identify an environment, not which amendment
            // changed this pool. The current contracts carry no per-amendment terms.
            lines.Add(Q.Text("Amendment attribution is unavailable: this action does not identify which amendments affected its pool or by how much."));
            lines.Add(Q.Text("Use the displayed total; do not add these contributions again. Limits and damage are handled separately."));
        }
        else lines.Add(Q.Text("Pool source, specialization, wounds and amendment attribution are unavailable until this action has a current pool."));
        if (action.Kind == Sr5QuickActionKind.PrimaryWeapon && action.Block is not null)
            lines.Add(Q.Text("Review the shot inputs if offered. Otherwise equip a supported weapon and reload Play; use advanced dice for unsupported tests."));
        return string.Join("\n\n", lines);
    }
}
