using Chummer.Application.Characters;
using Chummer.Contracts.Characters;
using Chummer.Presentation.Creation;
using Chummer.Presentation.Overview;

namespace Chummer.Android.Native;

public sealed partial class CreationCompletionPage
{
    // New-request setup only. Recovery uses the original captured shared intent,
    // never these controls. No account/profile preference is read or written.
    private string? _primarySkillSourceId;
    private CharacterOverviewState? _primarySkillDisplay;

    private void ResetPrimarySkillPreference()
    {
        _primarySkillSourceId = null;
        _primarySkillDisplay = null;
    }

    private static CharacterCreationSkillCatalogEntry[] PrimarySkillOptions(CharacterCreationCompletionReviewInputs inputs)
        => inputs.Skills.Authority.ActiveSkills.Where(skill =>
            CharacterCreationSkillsAccessRules.IsSkillAvailable(inputs.Skills.Authority, skill.SourceSkillId)
            && (!skill.RequiresGroundMovement || inputs.Skills.MovementCapability.Ground)
            && (!skill.RequiresSwimMovement || inputs.Skills.MovementCapability.Swim)
            && (!skill.RequiresFlyMovement || inputs.Skills.MovementCapability.Fly)).ToArray();

    private static CharacterCreationSkillCatalogEntry[] RolePrimarySkillOptions(
        CharacterCreationCompletionReviewInputs inputs, string archetype)
    {
        var roleSkills = CompletionOodaRoleGoals.ForArchetype(archetype.Trim().ToLowerInvariant())
            .SelectMany(goal => goal.AlternativeSkillIds)
            .ToHashSet(StringComparer.Ordinal);
        return PrimarySkillOptions(inputs).Where(skill => roleSkills.Contains(skill.SourceSkillId)).ToArray();
    }

    private bool PrimarySkillPreferenceCurrent(CharacterCreationCompletionReviewInputs inputs)
        => _primarySkillSourceId is null || ReferenceEquals(_primarySkillDisplay, _display)
           && RolePrimarySkillOptions(inputs, _archetypeId).Any(skill => skill.SourceSkillId == _primarySkillSourceId);

    private void RenderPrimarySkillPreference(long appearance, long render)
    {
        // Share the existing new-request gate; do not expose an incomplete Finish
        // route or offer edits to an already dispatched/pending request.
        if (!CanStartHostedRequest() || _inputs is not { } inputs || _display is not { } display) return;
        var options = RolePrimarySkillOptions(inputs, _archetypeId);
        if (options.Length == 0)
        {
            ResetPrimarySkillPreference();
            return;
        }
        string title = PrimarySkillCopy("Title", "Primary skill");
        var picker = CreatePrimarySkillPicker(options, title);
        SemanticProperties.SetDescription(picker, title);
        picker.SelectedIndexChanged += (_, _) =>
        {
            if (!Current(appearance, render) || !CanStartHostedRequest()
                || !ReferenceEquals(picker.Parent, _body) || !ReferenceEquals(_inputs, inputs)
                || !ReferenceEquals(_display, display) || picker.SelectedIndex < 0 || picker.SelectedIndex > options.Length) return;
            _primarySkillSourceId = picker.SelectedIndex == 0 ? null : options[picker.SelectedIndex - 1].SourceSkillId;
            _primarySkillDisplay = _primarySkillSourceId is null ? null : display;
            InvalidateProposal();
        };
        _body.Add(NativeTheme.FieldLabel(title));
        _body.Add(picker);
        _body.Add(NativeTheme.Body(PrimarySkillCopy("Help",
            "Optional focus for AI suggestions. Your existing choices and the rules take priority."), NativeTheme.Muted));
    }

    private Picker CreatePrimarySkillPicker(CharacterCreationSkillCatalogEntry[] options, string title)
    {
        // A redraw can restore a preference only for its original display and
        // an available source ID, independently of labels or catalog ordering.
        if (_primarySkillSourceId is not null && (!ReferenceEquals(_primarySkillDisplay, _display)
            || !options.Any(skill => skill.SourceSkillId == _primarySkillSourceId)))
            ResetPrimarySkillPreference();
        return NativeTheme.WithColors(new Picker
        {
            Title = title, AutomationId = "creation-completion-primary-skill",
            ItemsSource = new[] { PrimarySkillCopy("None", "No preference") }
                .Concat(options.Select(skill => SkillCatalogStrings.SkillName(skill.Kind, skill.SourceSkillId, skill.Name))).ToArray(),
            SelectedIndex = _primarySkillSourceId is null ? 0
                : Array.FindIndex(options, skill => skill.SourceSkillId == _primarySkillSourceId) + 1,
            TextColor = NativeTheme.Text, TitleColor = NativeTheme.Muted, BackgroundColor = NativeTheme.Surface
        }, global::Microsoft.Maui.Controls.Picker.TextColorProperty,
            global::Microsoft.Maui.Controls.Picker.TitleColorProperty, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty);
    }

    private static string PrimarySkillPreferenceLabel(CharacterCreationCompletionReviewInputs inputs, CompletionRolePriority? priority)
        => priority is { Kind: CompletionRolePriorityKind.PrimarySkill }
           && PrimarySkillOptions(inputs).FirstOrDefault(skill => skill.SourceSkillId == priority.SourceSkillId) is { } source
            ? SkillCatalogStrings.SkillName(source.Kind, source.SourceSkillId, source.Name)
            : PrimarySkillCopy("None", "No preference");

    private static string PrimarySkillCopy(string key, string fallback)
        => CreationAllocationStrings.Get("Completion.PrimarySkill." + key, fallback);
}
