using Chummer.Contracts.Characters;
using Chummer.Presentation.Overview;
using static Chummer.Android.Native.Sr5CareerFlowStrings;

namespace Chummer.Android.Native;

internal sealed partial class Sr5LocalPlayPanel
{
    private Guid? _meleeWeapon;
    private CharacterMeleeWeaponTest? _meleeReview;

    private void RenderMelee(Sr5LocalPlayPresenter presenter, Sr5LocalPlayFrame frame)
    {
        if (frame.Snapshot.Play?.Derived.MeleeWeaponTests is not { Count: > 0 } choices) return;
        body.Add(NativeTheme.Eyebrow(Text("Melee dice")));
        var picker = new Picker { Title = Text("Owned melee weapon"), AutomationId = "sr5-local-play-melee-weapon" };
        foreach (var choice in choices) picker.Items.Add(choice.WeaponName);
        picker.SelectedIndex = choices.ToList().FindIndex(c => c.WeaponId == _meleeWeapon);
        var generation = _renderGeneration;
        picker.SelectedIndexChanged += (_, _) =>
        {
            if (_working || generation != _renderGeneration || !presenter.IsCurrent(frame)) return;
            _meleeWeapon = picker.SelectedIndex >= 0 && picker.SelectedIndex < choices.Count
                ? choices[picker.SelectedIndex].WeaponId : null;
            _meleeReview = null;
            Render();
        };
        body.Add(picker);
        var selected = choices.SingleOrDefault(c => c.WeaponId == _meleeWeapon);
        if (selected is null) return;
        if (selected.UnavailableReason is not null || selected.UnpenalizedDicePool is null)
        {
            body.Add(NativeTheme.Body(Text(selected.UnavailableReason ?? "This session has no captured melee dice authority."), NativeTheme.Muted));
            return;
        }
        ButtonAction("Review melee dice", "sr5-local-play-melee-review", () =>
        {
            if (presenter.IsCurrent(frame)) _meleeReview = selected;
            return Task.CompletedTask;
        });
        if (_meleeReview != selected) return;
        var label = NativeTheme.Body($"{selected.WeaponName} · {selected.Skill}: {selected.DicePool} dice · focus +{selected.FocusDice}");
        label.AutomationId = "sr5-local-play-melee-pool";
        body.Add(label);
        body.Add(NativeTheme.Body(Text("Ordinary dice only. Limits, defense, damage and situational modifiers are handled separately."), NativeTheme.Muted));
        if (selected.DicePool is >= 1 and <= 100)
            ButtonAction("Roll and save dice", "sr5-local-play-melee-roll", async () =>
            {
                if (!presenter.IsCurrent(frame) || _meleeReview != selected) return;
                _meleeReview = null;
                await presenter.RollMeleeTestAsync(frame, selected, CancellationToken.None);
            });
    }
}
