using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;
using Chummer.Presentation.Overview;

namespace Chummer.Android.Native;

public sealed class SpiritNameChoicePage : NativePageBase
{
    private readonly CharacterWorkspaceId _workspaceId;
    private readonly long _contentRevision;
    private readonly CharacterSpiritNameChoiceState _state;
    private readonly Picker _name;
    private readonly Button _save;

    public SpiritNameChoicePage(
        RunnerSessionCoordinator coordinator,
        CharacterWorkspaceId workspaceId,
        long contentRevision,
        string displayName,
        CharacterSpiritNameChoiceState state) : base(coordinator)
    {
        if (!CharacterSpiritNameChoiceRules.IsValidState(state))
        {
            throw new ArgumentException(
                "Spirit/Sprite metatype editing requires exact typed selector state.",
                nameof(state));
        }

        _workspaceId = workspaceId;
        _contentRevision = contentRevision;
        _state = state;
        string token = state.SpiritId.ToString("N");
        Title = $"{state.EntityType} metatype";
        AutomationId = $"spirit-name-choice-page-{token}";

        VerticalStackLayout body = new()
        {
            Padding = new Thickness(20, 18, 20, 40),
            Spacing = 14
        };
        body.Add(NativeTheme.Eyebrow($"Selected {state.EntityType.ToLowerInvariant()}"));
        body.Add(NativeTheme.Title(
            string.IsNullOrWhiteSpace(displayName) ? state.EntityType : displayName));
        body.Add(NativeTheme.Body(
            "Choose from the exact Chummer5 tradition/stream DropDownList. This changes the "
            + "Spirit/Sprite metatype, not its personal name or linked runner.",
            NativeTheme.Muted));
        body.Add(NativeTheme.FieldLabel("Spirit/Sprite metatype"));

        string[] options = state.AllowedNames.ToArray();
        _name = NativeTheme.WithColors(new Picker
        {
            Title = "Spirit/Sprite metatype",
            ItemsSource = options,
            SelectedItem = options.FirstOrDefault(value => string.Equals(
                value,
                state.CurrentName,
                StringComparison.Ordinal)),
            AutomationId = $"spirit-name-choice-picker-{token}",
            BackgroundColor = NativeTheme.Surface,
            TextColor = NativeTheme.Text
        }, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty, global::Microsoft.Maui.Controls.Picker.TextColorProperty);
        _name.SelectedIndexChanged += (_, _) => RefreshEnabledState();
        body.Add(_name);

        _save = NativeTheme.PrimaryButton("Save Spirit/Sprite metatype");
        _save.AutomationId = $"spirit-name-choice-save-{token}";
        _save.Clicked += async (_, _) => await RunAsync(SaveAsync);
        body.Add(_save);
        Content = new ScrollView { Content = body };
        RefreshEnabledState();
    }

    protected override void Refresh() => RefreshEnabledState();

    private void RefreshEnabledState()
    {
        bool revisionMatches = Coordinator.State.WorkspaceId == _workspaceId
            && Coordinator.State.ContentRevision == _contentRevision;
        bool validChoice = _name.SelectedItem is string selected
            && CharacterSpiritNameChoiceRules.CanSet(_state, selected);
        _name.IsEnabled = revisionMatches;
        _save.IsEnabled = revisionMatches && validChoice;
    }

    private async Task SaveAsync()
    {
        if (_name.SelectedItem is not string selected
            || !CharacterSpiritNameChoiceRules.CanSet(_state, selected))
        {
            await DisplayAlertAsync(
                "Spirit/Sprite metatype unavailable",
                "Choose a value from the exact Chummer5 tradition/stream list.",
                "OK");
            return;
        }
        if (string.Equals(selected, _state.CurrentName, StringComparison.Ordinal))
        {
            await Navigation.PopAsync();
            return;
        }

        if (Coordinator.State.Profile?.Created != false)
        {
            if (Coordinator.CaptureCareerSocialEntry() is not { } career)
            {
                await DisplayAlertAsync("Spirit/Sprite metatype unavailable", "Reopen the saved Career runner before changing its spirit.", "OK");
                return;
            }
            bool Current() => Navigation.NavigationStack.LastOrDefault() == this;
            if (career.Runner.WorkspaceId != _workspaceId || career.Runner.SavedRevision != _contentRevision) return;
            var screen = await Coordinator.LoadCareerSpiritFetteringAsync(career, Current, default);
            var entity = screen?.Spirits?.SingleOrDefault(s => s.SpiritId == _state.SpiritId);
            if (!Current()) return;
            if (screen is null || screen.Pending is not null || entity is null)
            {
                await DisplayAlertAsync("Spirit/Sprite metatype unavailable",
                    screen?.Pending is not null ? "Check the original saved result in Career · Spirits and sprites."
                        : "The saved spirit and its selected sources could not be verified.", "OK");
                return;
            }
            var preview = await Coordinator.PreviewCareerSpiritName5724Async(screen, entity, selected, Current, default);
            if (!Current()) return;
            if (preview?.Review is not { } review)
            {
                await DisplayAlertAsync("Spirit/Sprite metatype unavailable", preview?.Blocker
                    ?? "The selected name could not be verified against the saved tradition or stream.", "OK");
                return;
            }
            if (!await DisplayAlertAsync("Confirm Spirit/Sprite metatype", review.Preview.Quote.Name + " → "
                + review.Preview.Quote.TargetName + ". Karma and services stay the same.", "Confirm", "Cancel"))
            { Coordinator.CancelCareerSpiritFettering(review); return; }
            var saved = await Coordinator.ConfirmCareerSpiritFetteringAsync(review, Current, default);
            if (!Current()) return;
            if (saved?.Status == CareerSpiritFetteringStatus.Saved) await Navigation.PopAsync();
            else if (saved?.Status == CareerSpiritFetteringStatus.NotStarted)
                await DisplayAlertAsync(Sr5CareerFlowStrings.Text("Career · Spirits and sprites"),
                    CareerSpiritFetteringPage.NotStartedNotice, Sr5CareerFlowStrings.Text("OK"));
            else await DisplayAlertAsync("Saved result pending", "Check the original saved result in Career · Spirits and sprites.", "OK");
            return;
        }

        await Coordinator.ApplySpiritNameChoiceEditAsync(new SpiritNameChoiceEditRequest(
            _workspaceId,
            _contentRevision,
            _state,
            selected));
        if (Coordinator.State.Error is null)
        {
            await Navigation.PopAsync();
        }
    }
}
