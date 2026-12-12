using Chummer.Application.Characters;
using Chummer.Contracts.Characters;
using Chummer.Presentation;
using Chummer.Presentation.Overview;

namespace Chummer.Android.Native;

public sealed partial class RunnerSessionCoordinator
{
    // The pending SR6 method owns profile text and Core player chapters.
    // The SR5 retained-book service is not an SR6 capability.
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

    // One explicit save owns one immutable command. Core checkpoints the prose,
    // bootstrap binding and interleaved profile/chapter history atomically.
    internal Task<bool> SaveSr6LifePathStoryAsync(CharacterOverviewState original,
        string concept, string description, string background, Func<bool> isCurrentEditor,
        CancellationToken cancellationToken = default)
    {
        var profile = new Sr6LifePathProfile(concept, description, background);
        var operationId = Guid.NewGuid();
        return WithWorkspaceActivationGateAsync(async () =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!CanOpenSr6LifePathStory(original) || !isCurrentEditor()
                || original.ContentRevision == long.MaxValue || original.WorkspaceId is not { } workspace
                || original.DisplayOwnerContext is not { IsValid: true } owner
                || _client is not IOwnerBoundWorkspaceMutationClient client
                || _presenter is not IOwnerBoundWorkspaceRefreshPresenter refresh
                || _sr6FoundationService is not { } service) return false;
            var loaded = await Task.Run(() => service.LoadLifePath(owner, workspace), cancellationToken);
            if (cancellationToken.IsCancellationRequested || !CanOpenSr6LifePathStory(original) || !isCurrentEditor()
                || loaded is not { Outcome: CharacterCreationFoundationOutcomes.Success, Value: { } state }
                || !Sr6CreationFoundationIntegrity.ValidBinding(state.Binding)
                || state.Binding.WorkspaceId != workspace || state.Binding.ContentRevision != original.ContentRevision
                || state.Binding.SavedRevision != original.SavedRevision) return false;
            var command = new Sr6LifePathProfileConfirmRequest(state.Binding, profile, operationId, ExplicitlyConfirmed: true);
            if (!Sr6LifePathIntegrity.IsProfileConfirmed(command)) return false;
            try
            {
                // Once dispatched, never replay on cancellation, departure or an
                // uncertain response. Reopening reads Core's durable history.
                var result = await Task.Run(() => service.ConfirmLifePathProfile(owner, command), CancellationToken.None);
                if (result is not { Outcome: CharacterCreationFoundationOutcomes.Success, Value.Receipt: { } receipt }
                    || receipt.Schema != Sr6LifePathProfileReceipt.SchemaV1 || receipt.Command != command
                    || receipt.CommittedContentRevision != original.ContentRevision + 1
                    || receipt.ReceiptDigest != Sr6LifePathIntegrity.ProfileReceiptDigest(receipt)) return false;
                if (cancellationToken.IsCancellationRequested || !isCurrentEditor() || !CanOpenSr6LifePathStory(original)) return false;
                await refresh.LoadAsync(owner, workspace, cancellationToken);
                if (cancellationToken.IsCancellationRequested || !isCurrentEditor() || !IsPrerequisiteOriginalOwnerVisible(original)) return false;
                await SyncShellAsync(cancellationToken);
                var reloaded = await ReadSr6LifePathChaptersAsync(State, isCurrentEditor, cancellationToken);
                if (reloaded.Value is not { } story || story.Binding.ContentRevision != receipt.CommittedContentRevision
                    || story.Binding.SavedRevision != receipt.CommittedContentRevision) return false;
                var saved = await client.GetWorkspaceAsync(owner, workspace, cancellationToken);
                return !cancellationToken.IsCancellationRequested && isCurrentEditor() && IsPrerequisiteOriginalOwnerVisible(original)
                    && IsSr6LifePathStoryCurrent(story) && saved.Success && saved.Value is { } snapshot
                    && snapshot.Id == workspace && snapshot.ContentRevision == receipt.CommittedContentRevision
                    && snapshot.SavedRevision == receipt.CommittedContentRevision
                    && snapshot.Document.AuxiliaryState.Sr6LifePathProfileReceipts?.Any(r => r.Command == command
                        && r.ReceiptDigest == receipt.ReceiptDigest && r.Schema == Sr6LifePathProfileReceipt.SchemaV1
                        && r.ReceiptDigest == Sr6LifePathIntegrity.ProfileReceiptDigest(r)) == true
                    && State.Profile is { } current && current.Concept == concept && current.Description == description
                    && current.Background == background;
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            { return false; }
        }, cancellationToken);
    }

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
    private Sr6LifePathStoryProjection? _story;
    private bool _chapterBindingUnavailable;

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
        _story = null;
        _body.Clear();
    }

    protected override async Task PrepareForAppearanceRefreshAsync(CancellationToken cancellationToken)
    {
        _story = null;
        _chapterBindingUnavailable = false;
        long appearance = CaptureAppearanceGeneration();
        bool Current() => IsCurrentAppearanceGeneration(appearance) && Coordinator.CanOpenSr6LifePathStory(_display);
        if (!Current()) return;
        var result = await Coordinator.LoadSr6LifePathChaptersAsync(_display, Current, cancellationToken);
        if (Current())
        {
            _story = result.Value;
            _chapterBindingUnavailable = result.Blockers.Contains(Sr6CreationFoundationBlockers.StaleBinding);
        }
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
        if (!any && _story?.PlayerChapters.Count is not > 0)
        {
            var empty = NativeTheme.Body(PhoneStrings.Get("LifePathStoryEmpty",
                "No story details have been saved with this runner."), NativeTheme.Muted);
            empty.AutomationId = "sr6-life-path-story-empty";
            _body.Add(empty);
        }
        long appearance = CaptureAppearanceGeneration();
        var edit = NativeTheme.PrimaryButton(PhoneStrings.Get("LifePathStoryWrite", "Write your story"));
        edit.AutomationId = "sr6-life-path-story-edit";
        edit.IsEnabled = _story is { } editable && Coordinator.IsSr6LifePathStoryCurrent(editable);
        edit.Clicked += async (_, _) => await RunAsync(async () =>
        {
            if (IsCurrentAppearanceGeneration(appearance) && _story is { } current && Coordinator.IsSr6LifePathStoryCurrent(current))
                await Navigation.PushAsync(new Sr6LifePathStoryEditorPage(Coordinator, _display));
        });
        _body.Add(edit);
        AddChapters(appearance);
    }

    private void AddChapters(long appearance)
    {
        _body.Add(NativeTheme.Title(PhoneStrings.Get("LifePathChapters", "Your chapters"), 22));
        _body.Add(NativeTheme.Body(PhoneStrings.Get("LifePathChapterScope",
            "These are your own words. Licensed Life Path rules and module choices are not available."), NativeTheme.Muted));
        if (_story is not { } story || !Coordinator.IsSr6LifePathStoryCurrent(story))
        {
            var unavailable = NativeTheme.Body(_chapterBindingUnavailable
                ? PhoneStrings.Get("LifePathChapterBindingUnavailable", "Chapters are unavailable for this saved draft. Your saved profile text is still available.")
                : PhoneStrings.Get("LifePathChaptersUnavailable",
                "Chapters could not be loaded. Reopen Life Path to try again."), NativeTheme.Muted);
            unavailable.AutomationId = "sr6-life-path-chapters-unavailable";
            _body.Add(unavailable);
            return;
        }
        foreach (var accepted in story.PlayerChapters)
        {
            _body.Add(NativeTheme.Title(accepted.Chapter.Title, 21));
            var prose = NativeTheme.BookProse(accepted.Chapter.Text);
            prose.AutomationId = "sr6-life-path-chapter-text-" + accepted.Chapter.ChapterId;
            _body.Add(prose);
            AddChapterButton("LifePathChapterEdit", "Edit chapter", accepted.Chapter);
        }
        AddChapterButton("LifePathChapterNew", "Write a chapter", null);

        void AddChapterButton(string key, string fallback, Sr6LifePathPlayerChapter? chapter)
        {
            var button = NativeTheme.SecondaryButton(PhoneStrings.Get(key, fallback));
            button.AutomationId = chapter is null ? "sr6-life-path-chapter-new" : "sr6-life-path-chapter-edit-" + chapter.ChapterId;
            button.Clicked += async (_, _) => await RunAsync(async () =>
            {
                if (IsCurrentAppearanceGeneration(appearance) && Coordinator.IsSr6LifePathStoryCurrent(story))
                    await Navigation.PushAsync(new Sr6LifePathChapterEditorPage(Coordinator, story, chapter));
            });
            _body.Add(button);
        }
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
    private bool _attempted;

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
                : _attempted ? PhoneStrings.Get("LifePathStoryUnknown", "The save could not be verified. Return to your runner and reopen Life Path to read what was saved.")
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
            _attempted = true;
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
