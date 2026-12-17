using System.Globalization;
using Chummer.Contracts.Workspaces;
using Chummer.Presentation.Overview;

namespace Chummer.Android.Native;

public sealed class QualityLevelPage : NativePageBase
{
    private readonly CharacterWorkspaceId _workspaceId;
    private readonly long _contentRevision;
    private readonly WorkspaceQualityLevelState _state;
    private readonly Entry _level;
    private readonly Button _save;

    public QualityLevelPage(
        RunnerSessionCoordinator coordinator,
        CharacterWorkspaceId workspaceId,
        long contentRevision,
        string qualityName,
        WorkspaceQualityLevelState state) : base(coordinator)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.QualityId == Guid.Empty || state.Level < 1 || state.MaximumLevel < state.Level)
        {
            throw new ArgumentException("Quality Level editing requires exact stable level semantics.", nameof(state));
        }

        _workspaceId = workspaceId;
        _contentRevision = contentRevision;
        _state = state;
        string token = state.QualityId.ToString("N");
        Title = PhoneStrings.Get("EditorUXQualityLevelTitle", "Quality level");
        AutomationId = $"quality-level-page-{token}";

        VerticalStackLayout body = new()
        {
            Padding = new Thickness(20, 18, 20, 40),
            Spacing = 14
        };
        body.Add(NativeTheme.Eyebrow(state.CareerMode ? PhoneStrings.Get("EditorUXCareerQuality", "Career quality") : PhoneStrings.Get("EditorUXCreationQuality", "Creation quality")));
        body.Add(NativeTheme.Title(string.IsNullOrWhiteSpace(qualityName) ? PhoneStrings.Get("EditorUXQuality", "Quality") : qualityName));
        Label currentLevel = NativeTheme.Body(
            PhoneStrings.Format("EditorUXQualityRange", "Current level: {0}. Available range: 1–{1}.", state.Level, state.MaximumLevel),
            NativeTheme.Muted);
        currentLevel.AutomationId = $"quality-level-current-{token}";
        body.Add(currentLevel);

        _level = NativeTheme.TextField(
            $"quality-level-value-{token}",
            state.Level.ToString(CultureInfo.InvariantCulture));
        _level.Keyboard = Keyboard.Numeric;
        body.Add(NativeTheme.FieldLabel(PhoneStrings.Get("EditorUXLevel", "Level")));
        body.Add(_level);

        _save = NativeTheme.PrimaryButton(PhoneStrings.Get("EditorUXSaveQualityLevel", "Save level"));
        _save.AutomationId = $"quality-level-save-{token}";
        _save.Clicked += async (_, _) => await RunAsync(SaveAsync);
        body.Add(_save);

        Content = new ScrollView { Content = body };
        RefreshEnabledState();
    }

    protected override void Refresh() => RefreshEnabledState();

    private void RefreshEnabledState()
    {
        bool current = Coordinator.State.WorkspaceId == _workspaceId
            && Coordinator.State.ContentRevision == _contentRevision;
        _level.IsEnabled = current;
        _save.IsEnabled = current;
    }

    private async Task SaveAsync()
    {
        if (!int.TryParse(_level.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int newLevel)
            || newLevel < 1
            || newLevel > _state.MaximumLevel)
        {
            throw new InvalidOperationException(
                PhoneStrings.Format("EditorUXQualityRangeError", "Enter a level from 1 to {0}.", _state.MaximumLevel));
        }
        if (newLevel == _state.Level)
        {
            await Navigation.PopAsync();
            return;
        }

        bool confirmed = true;
        if (_state.CareerMode && newLevel > _state.Level)
        {
            confirmed = await DisplayAlertAsync(
                PhoneStrings.Get("EditorUXQualityIncreaseTitle", "Increase quality level?"),
                PhoneStrings.Format("EditorUXQualityIncreasePrompt", "Add {0} level(s) to this {1} quality? This change costs no Karma or Nuyen.", newLevel - _state.Level, _state.QualityType.ToLowerInvariant() switch
                {
                    "positive" => PhoneStrings.Get("EditorUXPositiveQualityType", "positive"),
                    "negative" => PhoneStrings.Get("EditorUXNegativeQualityType", "negative"),
                    _ => _state.QualityType
                }),
                PhoneStrings.Get("EditorUXIncrease", "Increase"),
                PhoneStrings.Get("EditorUXCancel", "Cancel"));
            if (!confirmed)
            {
                return;
            }
        }

        await Coordinator.ApplyQualityLevelEditAsync(new QualityLevelEditRequest(
            _workspaceId,
            _contentRevision,
            _state.QualityId,
            _state.Level,
            _state.MaximumLevel,
            newLevel,
            confirmed));
        if (Coordinator.State.Error is null)
        {
            await Navigation.PopAsync();
        }
    }
}
