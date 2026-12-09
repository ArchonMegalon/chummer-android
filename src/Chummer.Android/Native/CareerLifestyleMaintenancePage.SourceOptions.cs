using System.Globalization;
using Chummer.Contracts.Characters;

namespace Chummer.Android.Native;

public sealed partial class CareerLifestyleMaintenancePage
{
    private void AddSourceConfiguration(CharacterCareerLifestyleMaintenanceState state, Func<bool> current)
    {
        if (_draft is not { } draft || state.Authority is not { } authority
            || state.Options.SingleOrDefault(o => o.OptionId == draft.OptionId) is not { } option) return;
        var configuration = draft.Configuration ?? new(draft.LifestyleId, draft.OptionId, draft.Name,
            CharacterCreationLifestyleStyleIds.Standard, option.DefaultIncrementId, 1, draft.Percentage,
            draft.Roommates, draft.Split, draft.TrustFund, 0, 0, 0, 0, "", "", "", []);
        _draft = draft with { Configuration = configuration };
        void Change(Func<CharacterCreationLifestyleConfiguration, CharacterCreationLifestyleConfiguration> edit)
        {
            if (current() && !_busy && _draft?.Configuration is { } value)
                _draft = _draft with { Configuration = edit(value) };
        }
        _body.Add(NativeTheme.Body($"Period: {option.DefaultIncrementId}. Saved intervals stay at {configuration.Increments}; renew using Payments."));
        var styles = CharacterCreationLifestyleStyleIds.All.ToArray();
        var style = new Picker { Title = "Lifestyle style", AutomationId = "sr5-career-lifestyle-style" };
        foreach (string value in styles) style.Items.Add(value);
        style.SelectedIndex = Array.IndexOf(styles, configuration.StyleId);
        style.SelectedIndexChanged += (_, _) =>
        {
            if (style.SelectedIndex >= 0 && style.SelectedIndex < styles.Length)
                Change(value => value with { StyleId = styles[style.SelectedIndex] });
        };
        _body.Add(style);
        Number("Area increase", "area", configuration.Area, (value, number) => value with { Area = number });
        Number("Comforts increase", "comforts", configuration.Comforts, (value, number) => value with { Comforts = number });
        Number("Security increase", "security", configuration.Security, (value, number) => value with { Security = number });
        Number("Bonus lifestyle points", "bonus-lp", configuration.BonusLifestylePoints, (value, number) => value with { BonusLifestylePoints = number });
        Text("City", "city", configuration.City, (value, text) => value with { City = text });
        Text("District", "district", configuration.District, (value, text) => value with { District = text });
        Text("Borough", "borough", configuration.Borough, (value, text) => value with { Borough = text });
        _body.Add(NativeTheme.Body("Review checks source requirements, conflicts, aspect limits and lifestyle points. Existing qualities keep their identities and text."));
        foreach (var selected in configuration.Qualities)
        {
            var quality = authority.QualityOptions.SingleOrDefault(q => q.OptionId == selected.OptionId);
            _body.Add(NativeTheme.FieldLabel(quality?.Name ?? selected.OptionId));
            if (selected.IsBuiltIn)
            {
                _body.Add(NativeTheme.Body("Included by the selected source lifestyle.", NativeTheme.Muted));
                continue;
            }
            if (quality?.Mechanics?.Prompt is { } prompt)
            {
                var choices = new Picker { Title = "Source text choice", AutomationId = "sr5-career-lifestyle-text-choice-" + selected.InstanceId };
                foreach (var choice in prompt.Choices) choices.Items.Add(choice.Text);
                if (prompt.AllowCustom) choices.Items.Add("Custom text");
                choices.SelectedIndex = selected.TextSelection?.Kind == "custom" ? prompt.Choices.Count
                    : prompt.Choices.ToList().FindIndex(choice => choice.ChoiceId == selected.TextSelection?.ChoiceId);
                choices.SelectedIndexChanged += (_, _) =>
                {
                    int index = choices.SelectedIndex;
                    if (index < 0 || index > prompt.Choices.Count || index == prompt.Choices.Count && !prompt.AllowCustom) return;
                    Change(value => value with { Qualities = value.Qualities.Select(q => q.InstanceId != selected.InstanceId ? q
                        : index == prompt.Choices.Count ? q with { TextSelection = new("custom", null) }
                        : q with { Extra = prompt.Choices[index].Text, TextSelection = new("catalogue", prompt.Choices[index].ChoiceId) }).ToArray() });
                    if (current() && !_busy) Refresh();
                };
                _body.Add(choices);
            }
            if (quality?.Mechanics?.Prompt is null || selected.TextSelection?.Kind == "custom")
            {
                var extra = new Entry { Text = selected.Extra, Placeholder = "Selected text", MaxLength = 32767,
                    AutomationId = "sr5-career-lifestyle-extra-" + selected.InstanceId };
                extra.TextChanged += (_, _) => Change(value => value with { Qualities = value.Qualities.Select(q =>
                    q.InstanceId == selected.InstanceId ? q with { Extra = extra.Text ?? "" } : q).ToArray() });
                _body.Add(extra);
            }
            else _body.Add(NativeTheme.Body(selected.Extra));
            var lp = new Switch { IsToggled = selected.UseLifestylePoints, AutomationId = "sr5-career-lifestyle-quality-lp-" + selected.InstanceId };
            _body.Add(NativeTheme.FieldLabel("Use lifestyle points where allowed by the source"));
            lp.Toggled += (_, _) => Change(value => value with { Qualities = value.Qualities.Select(q =>
                q.InstanceId == selected.InstanceId ? q with { UseLifestylePoints = lp.IsToggled } : q).ToArray() });
            _body.Add(lp);
            AddAction("Remove " + (quality?.Name ?? "quality"), "sr5-career-lifestyle-remove-quality-" + selected.InstanceId, current, _ =>
            {
                if (_draft?.Configuration is { } value) _draft = _draft with
                { Configuration = value with { Qualities = value.Qualities.Where(q => q.InstanceId != selected.InstanceId).ToArray() } };
                return Task.CompletedTask;
            });
        }
        var options = authority.QualityOptions.Where(q => q.IsSelectable && q.EligibilityIsExact && q.Blockers.Count == 0).ToArray();
        var add = new Picker { Title = "Add source quality", AutomationId = "sr5-career-lifestyle-quality-option" };
        foreach (var quality in options) add.Items.Add($"{quality.Name} · {quality.SourceBook} {quality.Page}");
        _body.Add(add);
        AddAction("Add selected quality", "sr5-career-lifestyle-add-quality", current, _ =>
        {
            if (add.SelectedIndex < 0 || add.SelectedIndex >= options.Length || _draft?.Configuration is not { } value) return Task.CompletedTask;
            var selected = options[add.SelectedIndex];
            if (value.Qualities.Count >= 128) { _notice = "This editor supports at most 128 selected qualities."; return Task.CompletedTask; }
            var choice = selected.Mechanics?.Prompt?.Choices.FirstOrDefault();
            var selection = new CharacterCreationLifestyleQualitySelection(Guid.NewGuid(), selected.OptionId,
                choice?.Text ?? "", false, false, false)
                { TextSelection = choice is null ? null : new("catalogue", choice.ChoiceId) };
            _draft = _draft with { Configuration = value with { Qualities = value.Qualities.Append(selection).ToArray() } };
            return Task.CompletedTask;
        });

        void Number(string label, string id, int initial,
            Func<CharacterCreationLifestyleConfiguration, int, CharacterCreationLifestyleConfiguration> edit)
        {
            _body.Add(NativeTheme.FieldLabel(label));
            var field = new Entry { Text = initial.ToString(CultureInfo.CurrentCulture), Keyboard = Keyboard.Numeric,
                AutomationId = "sr5-career-lifestyle-" + id };
            field.TextChanged += (_, _) => Change(value => edit(value,
                int.TryParse(field.Text, NumberStyles.Integer, CultureInfo.CurrentCulture, out int number) ? number : -1));
            _body.Add(field);
        }
        void Text(string label, string id, string initial,
            Func<CharacterCreationLifestyleConfiguration, string, CharacterCreationLifestyleConfiguration> edit)
        {
            var field = new Entry { Text = initial, Placeholder = label, MaxLength = 32767, AutomationId = "sr5-career-lifestyle-" + id };
            field.TextChanged += (_, _) => Change(value => edit(value, field.Text ?? ""));
            _body.Add(field);
        }
    }

    private void AddProjection(CharacterCreationLifestyleProjection projection, CharacterCreationLifestylesAuthority? authority)
    {
        var economics = projection.Economics;
        _body.Add(NativeTheme.Body($"Lifestyle points: {economics.LifestylePointsRemaining} remaining of {economics.LifestylePointsTotal}."));
        if (projection.Aspects is { } aspects)
            _body.Add(NativeTheme.Body($"Area {aspects.Area}, comforts {aspects.Comforts}, security {aspects.Security}. "
                + $"Maximum increases: {aspects.MaximumAreaIncrease}, {aspects.MaximumComfortsIncrease}, {aspects.MaximumSecurityIncrease}."));
        foreach (var quality in projection.Configuration.Qualities)
        {
            var source = authority?.QualityOptions.SingleOrDefault(q => q.OptionId == quality.OptionId);
            _body.Add(NativeTheme.Body($"{source?.Name ?? quality.OptionId}: {quality.Extra}"
                + (quality.TextSelection is { } selection ? $" ({selection.Kind})" : "")
                + (source is null ? "" : $" · {source.SourceBook} {source.Page}")));
        }
    }
}
