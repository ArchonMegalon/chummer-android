using System.Globalization;
using Chummer.Application.Characters;
using Chummer.Contracts.Characters;
using Chummer.Presentation.Overview;
using static Chummer.Android.Native.Sr5CareerFlowStrings;

namespace Chummer.Android.Native;

public sealed partial class Sr5DowntimeTrainingCompletionPage
{
    private bool IsSkillGroup => _plan.Subject == Sr5TrainingSubject.SkillGroup;
    private bool IsKnowledge => _plan.Subject == Sr5TrainingSubject.KnowledgeOrLanguage;
    private Picker? _knowledgeMode, _knowledgeCategory;
    private Entry? _knowledgeName;
    private Button? _knowledgeQuote;
    private sealed record KnowledgeChoice(CharacterCareerKnowledgeSkillAdvanceQuote Quote,
        CharacterCareerKnowledgeSkillLearningIntent? Intent);
    private KnowledgeChoice[] _knowledgeChoices = [];

    private void AddKnowledgeInputs(VerticalStackLayout body)
    {
        _knowledgeMode = NativeTheme.WithColors(new Picker
        {
            Title = Text("Choose learning or advancement"), AutomationId = "sr5-training-completion-mode",
            ItemsSource = new[] { Text("Advance a saved knowledge or language skill"), Text("Learn a knowledge skill"),
                Text("Learn a language"), Text("Enter a new name and category") },
            SelectedIndex = -1, MinimumHeightRequest = 52, BackgroundColor = NativeTheme.Surface, TextColor = NativeTheme.Text
        }, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty, global::Microsoft.Maui.Controls.Picker.TextColorProperty);
        _knowledgeName = Input("name", "New knowledge or language name", 256);
        _knowledgeCategory = NativeTheme.WithColors(new Picker
        {
            Title = Text("Choose the real category or language type"), AutomationId = "sr5-training-completion-category",
            SelectedIndex = -1, MinimumHeightRequest = 52, BackgroundColor = NativeTheme.Surface, TextColor = NativeTheme.Text
        }, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty, global::Microsoft.Maui.Controls.Picker.TextColorProperty);
        _knowledgeQuote = Button("quote", "Get Core learning quote", () =>
        {
            if (_plan.KnowledgeAdvancement is null && _knowledgeMode.SelectedIndex == 3 && _knowledgeEditor is not null
                && _binding is not null && CleanRevision(_binding)
                && _knowledgeEditor.TryCreateNamedLearning(_knowledgeName.Text ?? string.Empty,
                    _knowledgeCategory.SelectedItem as string ?? string.Empty, out var choice))
            {
                _knowledgeChoices = [new(choice.Quote, choice.Intent)];
                SetKnowledgeLabels();
                _status.Text = Text("Core quote ready. Select this exact target before reviewing; nothing has been charged.");
            }
            else _status.Text = Text("Core cannot quote that name and category in this saved source environment. The plan and character are unchanged.");
            return Task.CompletedTask;
        });
        _knowledgeMode.SelectedIndexChanged += (_, _) => SetKnowledgeChoices();
        _knowledgeName.TextChanged += (_, _) => ClearNamedKnowledgeChoice();
        _knowledgeCategory.SelectedIndexChanged += (_, _) => ClearNamedKnowledgeChoice();
        body.Add(_knowledgeMode); body.Add(_knowledgeName); body.Add(_knowledgeCategory); body.Add(_knowledgeQuote);
    }

    private void ClearNamedKnowledgeChoice()
    {
        if (_knowledgeMode?.SelectedIndex != 3) return;
        _knowledgeChoices = [];
        SetKnowledgeLabels();
    }

    private void SetKnowledgeChoices()
    {
        if (_knowledgeMode is null || _knowledgeEditor is null) return;
        _knowledgeCategory!.ItemsSource = _knowledgeEditor.CustomLearningCategories.ToArray();
        _knowledgeCategory.SelectedIndex = -1;
        _knowledgeChoices = _knowledgeMode.SelectedIndex switch
        {
            0 => _knowledgeEditor.Skills.Select(q => new KnowledgeChoice(q, null)).ToArray(),
            1 or 2 => _knowledgeEditor.LearningSkills.Where(c =>
                    (c.Quote.SkillType == "Language") == (_knowledgeMode.SelectedIndex == 2))
                .Select(c => new KnowledgeChoice(c.Quote, c.Intent)).ToArray(),
            _ => []
        };
        SetKnowledgeLabels();
        if (_knowledgeMode.SelectedIndex is >= 0 and <= 2 && _knowledgeChoices.Length == 0)
            _status.Text = Text("Core exposes no targets for this operation in the saved runner and source environment. The training plan is retained.");
        Refresh();
    }

    private void SetKnowledgeLabels()
    {
        _skills.ItemsSource = _knowledgeChoices.Select(c =>
            $"{c.Quote.Name} · {c.Quote.SkillType} · {c.Quote.TotalBaseRating} → "
            + $"{c.Quote.TotalBaseRating + 1} · "
            + (c.Quote.KarmaCost >= 0 ? $"{c.Quote.KarmaCost} Karma" : Text("Cost unavailable"))
            + $" · {c.Quote.Identity.SkillId:D}"
            + (c.Quote.CanAdvance ? string.Empty : " · " + Sr5CareerKnowledgeSkillDraft.BlockerText(c.Quote.Blocker))).ToArray();
        _skills.SelectedIndex = -1;
    }

    // Only the player supplies the completion date and GM decision. No duration or target inference.
    private bool TryCompletionDate(out DateOnly date)
    {
        int count = IsSkillGroup ? _groupEditor?.SkillGroups.Count ?? 0 : _knowledgeChoices.Length;
        bool valid = DateOnly.TryParseExact(_date.Text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date)
            && date >= _plan.StartsOn && date.Year <= CharacterCareerCalendarRules.FirstWeekMaximumYear
            && !string.IsNullOrWhiteSpace(_gm.Text) && _gm.Text.Trim().Length <= 1024 && !_gm.Text.Trim().Any(char.IsControl)
            && _skills.SelectedIndex >= 0 && _skills.SelectedIndex < count;
        if (!valid) _status.Text = Text("Select the exact Core target and type, enter a game date on or after the planned start, and record the GM's completion decision (including any changed end date).");
        return valid;
    }

    private void RefreshNamed(Sr5CareerWizardBinding? binding, bool linked, bool receipted, bool loaded, string detail)
    {
        _summary.Text = $"{_plan.Goal}\n{_plan.StartsOn:yyyy-MM-dd} to {_plan.EndsBefore:yyyy-MM-dd} (end exclusive)\n{_plan.SchedulingAuthority}" + detail;
        bool ready = EntryCurrent() && !_busy && loaded;
        _skills.IsVisible = _date.IsVisible = _gm.IsVisible = _review.IsVisible = !linked;
        _review.IsEnabled = ready && !linked && _binding is not null && CleanRevision(_binding);
        _apply.IsVisible = _cancel.IsVisible = linked && !receipted;
        _apply.IsEnabled = ready && !_attempted && linked && !receipted && binding is not null && CleanRevision(binding);
        _cancel.IsEnabled = ready;
        _recover.IsVisible = linked; _recover.IsEnabled = ready;
        if (IsKnowledge && _knowledgeMode is not null)
        {
            _knowledgeMode.IsVisible = !linked;
            bool custom = !linked && _knowledgeMode.SelectedIndex == 3;
            _knowledgeName!.IsVisible = _knowledgeCategory!.IsVisible = _knowledgeQuote!.IsVisible = custom;
            _knowledgeQuote.IsEnabled = ready && _binding is not null && CleanRevision(_binding);
        }
        if (_expired) _status.Text = Text("The account or runner changed. Reopen training for the intended runner.");
    }
}
