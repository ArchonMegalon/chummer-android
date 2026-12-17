using Chummer.Contracts.Characters;

namespace Chummer.Android.Native;

public sealed partial class CareerMagicPage
{
    private static string PowerLabel(CharacterCareerMagicPowerChoice power)
    {
        string name = MagicCatalogStrings.OptionName("adept-power",
            power.Targets.FirstOrDefault()?.Plan.Command.Identity.SourceId.ToString("D") ?? "", power.Name);
        return string.IsNullOrWhiteSpace(power.ChoiceLabel) ? name : $"{name} · {power.ChoiceLabel}";
    }

    private void RenderPowers(CareerMagicScreen screen, Func<bool> selectionCurrent, bool allowChanges = true)
    {
        var catalog = screen.Catalog!;
        _body.Add(NativeTheme.Title(S("Adept powers"), 20));
        _body.Add(NativeTheme.Body(catalog.RemainingPowerPoints is { } remaining
            ? F("Remaining PP: {0}", remaining) : S("The remaining PP cannot be verified. Existing powers are kept.")));
        foreach (var owned in catalog.OwnedPowers)
        {
            string name = MagicCatalogStrings.OptionName("adept-power", owned.SourceId?.ToString("D") ?? "", owned.Name);
            _body.Add(NativeTheme.Body(string.IsNullOrWhiteSpace(owned.ChoiceLabel) ? name : $"{name} · {owned.ChoiceLabel}"));
            if (owned.TotalRating is { } rating) _body.Add(NativeTheme.Body(F("Level {0}", rating)));
            Effects(owned.Effects);
            if (owned.Blockers.Count > 0)
                _body.Add(NativeTheme.Body(S("Kept on your character. Current sources or restrictions prevent changing this power."), NativeTheme.Muted));
        }
        if (!allowChanges) return;
        var choices = catalog.Choices.Where(x => x.Targets.Any(t => t.Plan.Quote.HasEnoughPoints)).ToArray();
        if (choices.Length == 0)
        {
            _body.Add(NativeTheme.Body(S("No legal power increase is available with the current PP and sources.")));
            return;
        }
        var picker = new Picker { Title = S("Choose a power"), AutomationId = "career-magic-power", MinimumHeightRequest = 48 };
        SemanticProperties.SetDescription(picker, S("Choose a power"));
        foreach (var choice in choices) picker.Items.Add(PowerLabel(choice));
        picker.SelectedIndex = _power is null ? -1 : Array.IndexOf(choices, _power);
        picker.SelectedIndexChanged += (_, _) =>
        {
            if (_busy || !selectionCurrent() || picker.SelectedIndex < 0 || picker.SelectedIndex >= choices.Length) return;
            _power = choices[picker.SelectedIndex]; _target = null; _review = null; Refresh();
        };
        _body.Add(picker);
        if (_power is null || !choices.Contains(_power)) return;
        var targets = _power.Targets.Where(t => t.Plan.Quote.HasEnoughPoints).ToArray();
        // Discrete source-admitted options, including gaps and explicit Way variants. No inferred slider interval.
        var ratings = new Picker { Title = S("Choose a target level"), AutomationId = "career-magic-rating", MinimumHeightRequest = 48 };
        SemanticProperties.SetDescription(ratings, S("Choose a target level"));
        foreach (var target in targets)
            ratings.Items.Add(F("Level {0} · {1} PP{2}", target.Plan.Quote.Proposed.TotalRating,
                target.Plan.Quote.IncrementalCost, WaySuffix(target.Plan)));
        ratings.SelectedIndex = _target is null ? -1 : Array.IndexOf(targets, _target);
        ratings.SelectedIndexChanged += (_, _) =>
        {
            if (_busy || !selectionCurrent() || ratings.SelectedIndex < 0 || ratings.SelectedIndex >= targets.Length) return;
            _target = targets[ratings.SelectedIndex]; _review = null; Refresh();
        };
        _body.Add(ratings);
        if (_target is not { } selected || !targets.Contains(selected)) return;
        PowerQuote(selected.Plan); Effects(selected.Effects);
        AddButton("Review power", "career-magic-review-power", () => ActAsync(async (current, token) =>
        {
            if (!selectionCurrent()) return;
            var review = await Coordinator.ReviewCareerPowerAsync(screen, selected, current, token);
            if (!current()) return;
            _review = review;
            if (review is null) _message = S("This choice changed. Reload and review the current cost.");
        }, read: true), selectionCurrent);
    }

    private static string WaySuffix(CharacterCareerPowerPlan plan)
        => plan.Command.ApplyWayDiscount ? S(" · Way discount") : "";

    private void PowerQuote(CharacterCareerPowerPlan plan)
    {
        _body.Add(NativeTheme.Body(F("Level {0} → {1} · spend {2} PP", plan.Quote.Current.TotalRating,
            plan.Quote.Proposed.TotalRating, plan.Quote.IncrementalCost) + WaySuffix(plan)));
        _body.Add(NativeTheme.Body(F("Remaining PP {0} → {1}", plan.Quote.CurrentRemainingPoints, plan.Quote.ProposedRemainingPoints)));
    }

    private void Effects(IReadOnlyList<CharacterCareerMagicEffect> effects)
    {
        foreach (var effect in effects)
        {
            string label = effect.Kind switch
            {
                "dodge" => "Dodge", "armor" => "Armor", "intentiondefense" => "Judge intentions defense",
                "damageresistance" => "Damage resistance", "composure" => "Composure", "memory" => "Memory",
                "physicalrecovery" => "Physical recovery", "stunrecovery" => "Stun recovery",
                "skill" => "Skill", "attribute" => "Attribute", _ => "Effect unavailable"
            };
            _body.Add(NativeTheme.Body(F("{0} {1}: {2}", S(label), effect.Target, effect.Value), NativeTheme.Muted));
        }
    }
}
