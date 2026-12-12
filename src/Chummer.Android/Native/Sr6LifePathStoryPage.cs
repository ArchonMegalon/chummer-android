using Chummer.Contracts.Characters;
using Chummer.Presentation;
using Chummer.Presentation.Overview;

namespace Chummer.Android.Native;

public sealed partial class RunnerSessionCoordinator
{
    // SR6 currently has a pending Life Path identity, not an accepted module
    // ledger. Only show the saved profile's own text. The SR5 retained-book
    // service and its automatic authoring reader are not an SR6 capability.
    internal bool IsCurrentSr6LifePathDraft(CharacterOverviewState? original = null)
    {
        original ??= State;
        return original.Profile is { Created: false, BuildMethod: Sr6CharacterCreationBuildMethods.LifePath }
            && string.Equals(original.Rules?.GameEdition, "SR6", StringComparison.OrdinalIgnoreCase)
            && string.Equals(State.Rules?.GameEdition, "SR6", StringComparison.OrdinalIgnoreCase)
            && Sr6CharacterCreationBootstrapProfiles.IsExactCanonicalTuple(original.Profile.BuildMethod, original.Rules?.Settings)
            && State.Rules?.Settings == original.Rules?.Settings
            // The offline roster can omit the edition label. The active profile and exact settings above bind the rules.
            && (string.IsNullOrWhiteSpace(original.ActiveWorkspace?.RulesetId)
                || string.Equals(original.ActiveWorkspace.RulesetId, "sr6", StringComparison.OrdinalIgnoreCase))
            && State.Session.ActiveWorkspaceId == original.WorkspaceId
            && IsNativeEditDisplayCurrent(original);
    }

    internal bool CanOpenSr6LifePathStory(CharacterOverviewState? original = null)
    {
        original ??= State;
        return IsCurrentSr6LifePathDraft(original)
            && !original.IsDirty && !State.IsDirty && original.ContentRevision == original.SavedRevision;
    }

    // Reuse the canonical player-metadata mutation, without opening the generic
    // Origin route or invoking any module/book/provider service. The presenter
    // captures the displayed owner, workspace and revision before its first wait.
    internal Task<bool> SaveSr6LifePathStoryAsync(CharacterOverviewState original,
        string concept, string description, string background, Func<bool> isCurrentEditor,
        CancellationToken cancellationToken = default)
        => WithWorkspaceActivationGateAsync(async () =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!CanOpenSr6LifePathStory(original) || !isCurrentEditor()
                || original.ContentRevision == long.MaxValue
                || original.WorkspaceId is not { } workspace
                || original.DisplayOwnerContext is not { IsValid: true } owner
                || _client is not IOwnerBoundWorkspaceMutationClient
                || _presenter is not IOwnerBoundWorkspacePersistencePresenter persistence)
                return false;

            var profile = original.Profile!;
            await _presenter.ApplyOriginDossierEditAsync(new(profile.Name, profile.Alias, profile.PlayerName,
                profile.Sex, profile.Age, profile.Height, profile.Weight, profile.Hair, profile.Eyes, profile.Skin,
                concept, description, background), cancellationToken);
            long revision = original.ContentRevision + 1;
            if (!IsNativeMutationObservationCurrent(original, revision)) return false;

            // Once dispatched, finish only the exact original save. Departure
            // retires the UI; it must never replay or redirect this mutation.
            var saved = await persistence.SaveAsync(owner, workspace, revision, CancellationToken.None);
            bool success = saved.Success && saved.Value is { } receipt
                && receipt.Id == workspace && receipt.ContentRevision == revision && receipt.SavedRevision == revision
                && IsNativeMutationObservationCurrent(original, revision)
                && State.ContentRevision == State.SavedRevision && !State.IsDirty;
            NotifyChanged();
            return success;
        }, cancellationToken);
}

/// <summary>
/// Method-owned reading of saved player text. This is not a generated book or
/// a Life Path rules editor. Keep the exact handoff instead of retargeting a
/// cached page when another runner, revision or account becomes current.
/// </summary>
internal sealed class Sr6LifePathStoryPage : NativePageBase
{
    private readonly CharacterOverviewState _display;
    private readonly VerticalStackLayout _body = new() { Padding = 20, Spacing = 14 };

    internal Sr6LifePathStoryPage(RunnerSessionCoordinator coordinator, CharacterOverviewState display) : base(coordinator)
    {
        _display = display;
        Title = PhoneStrings.Get("NewRunnerMethodLifePath", "Life Path");
        AutomationId = "sr6-life-path-story";
        Content = new ScrollView { Content = _body };
    }

    protected override void OnAppearing()
    {
        _body.Clear();
        base.OnAppearing();
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        _body.Clear();
    }

    protected override void Refresh()
    {
        _body.Clear();
        if (!Coordinator.CanOpenSr6LifePathStory(_display))
        {
            var stale = NativeTheme.Body(PhoneStrings.Get("LifePathStoryReopen",
                "Return to your runner and reopen Life Path to read its saved story."), NativeTheme.Muted);
            stale.AutomationId = "sr6-life-path-story-reopen";
            _body.Add(stale);
            return;
        }

        var profile = _display.Profile!;
        _body.Add(NativeTheme.Title(PhoneStrings.RunnerName(profile.Name, profile.Alias)));
        _body.Add(NativeTheme.Title(Title, 22));
        var scope = NativeTheme.Body(PhoneStrings.Get("LifePathStoryScope",
            "You can write and read your own story here. Life Path module choices and book generation are not available yet."), NativeTheme.Muted);
        scope.AutomationId = "sr6-life-path-story-scope";
        _body.Add(scope);
        bool any = AddSavedText("concept", "LifePathStoryConcept", "Concept", profile.Concept);
        any |= AddSavedText("description", "LifePathStoryDescription", "Description", profile.Description);
        any |= AddSavedText("background", "LifePathStoryBackground", "Background", profile.Background);
        if (!any)
        {
            var empty = NativeTheme.Body(PhoneStrings.Get("LifePathStoryEmpty",
                "No story details have been saved with this runner."), NativeTheme.Muted);
            empty.AutomationId = "sr6-life-path-story-empty";
            _body.Add(empty);
        }
        long appearance = CaptureAppearanceGeneration();
        var edit = NativeTheme.PrimaryButton(PhoneStrings.Get("LifePathStoryWrite", "Write your story"));
        edit.AutomationId = "sr6-life-path-story-edit";
        edit.Clicked += async (_, _) => await RunAsync(async () =>
        {
            if (IsCurrentAppearanceGeneration(appearance) && Coordinator.CanOpenSr6LifePathStory(_display))
                await Navigation.PushAsync(new Sr6LifePathStoryEditorPage(Coordinator, _display));
        });
        _body.Add(edit);
    }

    private bool AddSavedText(string id, string key, string fallback, string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        _body.Add(NativeTheme.Title(PhoneStrings.Get(key, fallback), 21));
        var prose = NativeTheme.BookProse(text);
        prose.AutomationId = "sr6-life-path-story-" + id;
        _body.Add(prose);
        return true;
    }
}

/// <summary>Player text only; no rules choices, generated chapters or paid jobs.</summary>
internal sealed class Sr6LifePathStoryEditorPage : NativePageBase
{
    private readonly CharacterOverviewState _display;
    private readonly VerticalStackLayout _body = new() { Padding = 20, Spacing = 14 };
    private readonly Dictionary<string, Editor> _fields = new();
    private bool _submitted;
    private bool _saving;
    private bool _saved;

    internal Sr6LifePathStoryEditorPage(RunnerSessionCoordinator coordinator, CharacterOverviewState display)
        : base(coordinator)
    {
        _display = display;
        Title = PhoneStrings.Get("LifePathStoryWrite", "Write your story");
        AutomationId = "sr6-life-path-story-editor";
        Content = new ScrollView { Content = _body };
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        // Retire this editing session, including held controls, on Back or a
        // route change. A later appearance cannot recover private input buffers.
        _submitted = true;
        ClearFields();
        _body.Clear();
    }

    private void ClearFields()
    {
        foreach (var field in _fields.Values) field.Text = string.Empty;
        _fields.Clear();
    }

    protected override void Refresh()
    {
        if (_saving) return;
        if (_submitted || !Coordinator.CanOpenSr6LifePathStory(_display))
        {
            ClearFields();
            _body.Clear();
            var status = NativeTheme.Body(_saved
                ? PhoneStrings.Get("LifePathStorySaved", "Story saved. Return to your runner and reopen Life Path to read it.")
                : PhoneStrings.Get("LifePathStoryReopen", "Return to your runner and reopen Life Path to read its saved story."), NativeTheme.Muted);
            status.AutomationId = _saved ? "sr6-life-path-story-saved" : "sr6-life-path-story-reopen";
            _body.Add(status);
            return;
        }
        if (_fields.Count > 0) return; // Unrelated refreshes must preserve typed text.
        _body.Clear();
        _body.Add(NativeTheme.Title(PhoneStrings.RunnerName(_display.Profile!.Name, _display.Profile.Alias)));
        _body.Add(NativeTheme.Body(PhoneStrings.Get("LifePathStoryPlayerText",
            "Write your own concept, description and background. This does not select Life Path modules or generate a book."), NativeTheme.Muted));
        AddField("concept", "LifePathStoryConcept", "Concept", _display.Profile.Concept);
        AddField("description", "LifePathStoryDescription", "Description", _display.Profile.Description);
        AddField("background", "LifePathStoryBackground", "Background", _display.Profile.Background);
        long appearance = CaptureAppearanceGeneration();
        var save = NativeTheme.PrimaryButton(PhoneStrings.Get("LifePathStorySave", "Save story"));
        save.AutomationId = "sr6-life-path-story-save";
        save.Clicked += async (_, _) => await RunAsync(async () =>
        {
            if (_submitted || !IsCurrentAppearanceGeneration(appearance)
                || !Coordinator.CanOpenSr6LifePathStory(_display)) return;
            string concept = _fields["concept"].Text ?? string.Empty;
            string description = _fields["description"].Text ?? string.Empty;
            string background = _fields["background"].Text ?? string.Empty;
            _submitted = true;
            _saving = true;
            save.IsEnabled = false;
            // Keep only neutral progress visible while the bound mutation is
            // in flight, including if the account changes before it returns.
            ClearFields();
            _body.Clear();
            _body.Add(NativeTheme.Body(PhoneStrings.Get("SavingRunnerSync", "Saving runner…"), NativeTheme.Muted));
            try
            {
                _saved = await Coordinator.SaveSr6LifePathStoryAsync(_display, concept, description, background,
                    () => IsCurrentAppearanceGeneration(appearance));
            }
            finally
            {
                _saving = false;
                ClearFields();
                if (IsCurrentAppearanceGeneration(appearance)) Refresh();
            }
        });
        _body.Add(save);
        var cancel = NativeTheme.SecondaryButton(PhoneStrings.Get("LifePathStoryCancel", "Cancel"));
        cancel.AutomationId = "sr6-life-path-story-cancel";
        cancel.Clicked += async (_, _) => await RunAsync(async () =>
        {
            if (_submitted || !IsCurrentAppearanceGeneration(appearance)) return;
            _submitted = true;
            ClearFields();
            await Navigation.PopAsync();
        });
        _body.Add(cancel);
    }

    private void AddField(string id, string key, string fallback, string text)
    {
        _body.Add(NativeTheme.FieldLabel(PhoneStrings.Get(key, fallback)));
        var field = NativeTheme.TextArea("sr6-life-path-story-" + id + "-input", text);
        _fields.Add(id, field);
        _body.Add(field);
    }
}
