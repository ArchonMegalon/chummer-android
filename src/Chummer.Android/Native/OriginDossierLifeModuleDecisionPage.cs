using Chummer.Contracts.Characters;
using Chummer.Contracts.LifeModules;
using Chummer.Application.LifeModules;
using Chummer.Presentation.OriginBooks;
using Microsoft.Extensions.DependencyInjection;
using System.Xml.Linq;
using Chummer.Android.Platform;

namespace Chummer.Android.Native;

/// <summary>
/// Phone rendering for a Core-validated live Life Module decision. Callers own
/// prepare/confirm orchestration; this page never calculates or applies an
/// effect itself.
/// </summary>
internal sealed partial class OriginDossierLifeModuleDecisionPage : ContentPage
{
    private OriginDossierLifeModuleDecisionState _state;
    private CharacterCreationBudgetState _budget;
    private string _foundationSnapshotDigest;
    private string _boundContentDigest;
    private string _boundSourceDigest;
    private string _boundMechanicsSnapshotDigest;
    private readonly OriginDossierNarrativeLocaleBinding _locale;
    private readonly AndroidSurfaceCopy _copy;
    private Chummer.Contracts.LifeModules.LifeModuleOriginDossierDraftCheckpoint? _storyCheckpoint;
    private readonly Func<string, IReadOnlyDictionary<string, string>?, Task<OriginDossierLifeModulePhoneResult?>> _prepareChoice;
    private readonly Func<string, string, Task<OriginDossierLifeModulePhoneResult?>> _confirmChoice;
    private readonly Func<Task>? _openBook;
    private readonly Func<LifeModuleOriginDossierDraftCheckpoint, Func<bool>, Task<bool>>? _readStoryReady;
    private readonly Func<LifeModuleOriginDossierDraftCheckpoint, Func<bool>, Task>? _openStoryProgress;
    private bool _storyReady;
    private bool _checkingStory;
    private string? _presentedStoryDigest;
    private string? _selectedMetatypeOptionId;
    private string? _selectedMetavariantOptionId;
    private bool _choosingMetatype = true;
    private bool _choosingMetavariant;
    private bool _metatypeReviewDismissed;
    private int _renderGeneration;
    private bool _actionInFlight;
    private string? _editingChoiceId;
    private readonly Dictionary<string, string> _answers = new(StringComparer.Ordinal);
    private readonly HashSet<string> _explicitCityAnswers = new(StringComparer.Ordinal);
    private readonly HashSet<string> _explicitLanguageAnswers = new(StringComparer.Ordinal);
    private readonly HashSet<string> _reusableLanguagePickerIds = new(StringComparer.Ordinal);
    private readonly ILifeModulesCatalogService? _languageCatalog;
    private OriginBookReadingState? _openingDetails;
    private OriginStoryProfile _storyProfile = new();
    private bool _detailsExpanded;
    private readonly Func<OriginBookReadingState, OriginStoryProfile?, Func<bool>, Task<OriginBookReadingState?>>? _saveOpeningDetails;
    private readonly Func<LifeModuleOriginDossierDraftCheckpoint, Func<bool>, Task<OriginBookReadingState?>>? _loadOpeningDetails;
    private readonly Func<OriginBookReadingState, LifeModuleOriginDossierDraftCheckpoint,
        OriginChapterRefinement?, Func<bool>, Task<OriginBookReadingState?>>? _saveChapterRefinement;
    private string? _refinementPreview;
    private OriginChapterRefinement? _chapterBrief;
    private bool _refinementExpanded;
    private readonly OriginLifeModuleSuggestionSession? _lifeSuggestions;
    private readonly Func<Task>? _openAiPreference;

    public OriginDossierLifeModuleDecisionPage(
        OriginDossierLifeModulePhoneResult opened,
        string activeAppLocale,
        Func<string, IReadOnlyDictionary<string, string>?, Task<OriginDossierLifeModulePhoneResult?>> prepareChoice,
        Func<string, string, Task<OriginDossierLifeModulePhoneResult?>> confirmChoice,
        Func<Task>? openBook = null,
        Func<LifeModuleOriginDossierDraftCheckpoint, Func<bool>, Task<bool>>? readStoryReady = null,
        OriginBookReadingState? openingDetails = null,
        Func<OriginBookReadingState, OriginStoryProfile?, Func<bool>, Task<OriginBookReadingState?>>? saveOpeningDetails = null,
        Func<LifeModuleOriginDossierDraftCheckpoint, Func<bool>, Task>? openStoryProgress = null,
        Func<LifeModuleOriginDossierDraftCheckpoint, Func<bool>, Task<OriginBookReadingState?>>? loadOpeningDetails = null,
        Func<OriginBookReadingState, LifeModuleOriginDossierDraftCheckpoint, OriginChapterRefinement?,
            Func<bool>, Task<OriginBookReadingState?>>? saveChapterRefinement = null,
        ILifeModulesCatalogService? languageCatalog = null,
        OriginLifeModuleSuggestionSession? lifeSuggestions = null,
        Func<Task>? openAiPreference = null)
    {
        ArgumentNullException.ThrowIfNull(opened);
        if (!TryReadDisplayAuthority(
                opened,
                out OriginDossierLifeModuleDecisionState state,
                out CharacterCreationBudgetState budget))
        {
            throw new InvalidOperationException(
                "The Origin Dossier decision has no exact Life Modules budget authority.");
        }
        _state = state;
        _storyCheckpoint = opened.StoryCheckpoint;
        _budget = budget;
        _foundationSnapshotDigest = opened.FoundationSnapshotDigest!;
        _boundContentDigest = opened.BoundContentDigest!;
        _boundSourceDigest = opened.BoundSourceDigest!;
        _boundMechanicsSnapshotDigest = opened.BoundMechanicsSnapshotDigest!;
        OriginDossierNarrativeLocaleBinding locale =
            OriginDossierNarrativeLocalePolicy.Resolve(activeAppLocale);
        _copy = AndroidSurfaceStrings.Resolve(activeAppLocale);
        if (!locale.CanRenderNarrativeLocale(_state.Locale)
            || string.IsNullOrWhiteSpace(_state.BoundTurnSeedDigest))
        {
            throw new InvalidOperationException(
                "The Origin Dossier decision is not bound to the active app language.");
        }
        _locale = locale;
        _prepareChoice = prepareChoice ?? throw new ArgumentNullException(nameof(prepareChoice));
        _confirmChoice = confirmChoice ?? throw new ArgumentNullException(nameof(confirmChoice));
        _openBook = openBook;
        _readStoryReady = readStoryReady;
        _openStoryProgress = openStoryProgress;
        _openingDetails = openingDetails;
        _storyProfile = openingDetails?.StoryProfile ?? new();
        _saveOpeningDetails = saveOpeningDetails;
        _loadOpeningDetails = loadOpeningDetails;
        _saveChapterRefinement = saveChapterRefinement;
        _languageCatalog = languageCatalog;
        _lifeSuggestions = lifeSuggestions;
        _openAiPreference = openAiPreference;
        var selectedChoice = _state.Choices.SingleOrDefault(choice => choice.IsSelected);
        _selectedMetatypeOptionId = selectedChoice is null ? null : MetatypeEffect(selectedChoice)?.TargetId;
        _selectedMetavariantOptionId = selectedChoice is null ? null : MetavariantEffect(selectedChoice)?.TargetId;
        _choosingMetatype = _selectedMetatypeOptionId is null;
        Title = _copy["Origin.PageTitle"];
        // Review replaces the answer form; dismiss its keyboard on the tap
        // so it cannot cover the subsequent story choices and confirmation.
        HideSoftInputOnTapped = true;
        AutomationId = "origin-life-decision";
        // NativeTheme uses fixed dark text, including outside the white cards.
        // Match NativePageBase instead of inheriting the OS dark background.
        NativeTheme.BindColor(this, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty, NativeTheme.Paper);
        Content = new ScrollView { Content = BuildBody() };
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (await RefreshStoryReadinessAsync()) await LeadToUnreadStoryAsync();
        if (_refreshStorySuggestions is { } refresh) await refresh();
    }

    protected override void OnDisappearing()
    {
        ++_renderGeneration;
        _storyReady = false;
        base.OnDisappearing();
    }

    private bool NeedsStoryBeforeChoices => _storyCheckpoint?.Projection.CurrentTurn.JourneyId == "sr5-life-modules-foundation"
        && _state.StageOrder > LifeModuleJourneyStageOrders.FormativeYears;

    private async Task LeadToUnreadStoryAsync()
    {
        if (_storyReady || !NeedsStoryBeforeChoices || _storyCheckpoint is not { } checkpoint
            || _openStoryProgress is null || _presentedStoryDigest == checkpoint.Projection.SeedDigest) return;
        int generation = _renderGeneration;
        bool Current() => generation == _renderGeneration && ReferenceEquals(_storyCheckpoint, checkpoint);
        // Once per saved chapter, not on every Back/appearance. Returning from
        // an unfinished chapter must never trap the reader in a navigation loop.
        _presentedStoryDigest = checkpoint.Projection.SeedDigest;
        try { await _openStoryProgress(checkpoint, Current); }
        catch (Exception error) when (error is IOException or InvalidOperationException
            or OperationCanceledException or UnauthorizedAccessException)
        {
            if (!Current()) return;
            _presentedStoryDigest = null;
            if (ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this))
                await DisplayAlertAsync(_copy["Origin.PageTitle"], _copy["Origin.StoryReadUnavailable"], _copy["Common.Ok"]);
        }
    }

    private async Task<bool> RefreshStoryReadinessAsync()
    {
        using var diagnostic = IPlatformApplication.Current?.Services.GetService<NativeProblemLog>()
            ?.Begin(NativeProblemArea.LifeModules, NativeProblemOperation.StoryReadiness);
        _storyReady = false;
        _checkingStory = NeedsStoryBeforeChoices;
        Content = new ScrollView { Content = BuildBody() };
        int generation = _renderGeneration;
        var checkpoint = _storyCheckpoint;
        bool Current() => generation == _renderGeneration && ReferenceEquals(_storyCheckpoint, checkpoint);
        if (_loadOpeningDetails is not null && checkpoint is not null)
        {
            // A confirmed module advances the workspace revision; returning
            // from the reader may also freeze the first authoring source.
            // Reacquire edit authority instead of keeping a stale picker alive.
            bool wasInFlight = _actionInFlight;
            _actionInFlight = true;
            OriginBookReadingState? details = null;
            try { details = await _loadOpeningDetails(checkpoint, Current); }
            catch (Exception error) when (error is IOException or InvalidOperationException or OperationCanceledException
                or UnauthorizedAccessException or System.Text.Json.JsonException) { diagnostic?.Fail(error); }
            finally { _actionInFlight = wasInFlight; }
            if (!Current()) { diagnostic?.Finish(NativeProblemOutcome.Canceled); return false; }
            if (_openingDetails?.Digest != details?.Digest) _storyProfile = details?.StoryProfile ?? new();
            _openingDetails = details;
            Content = new ScrollView { Content = BuildBody() };
            generation = _renderGeneration;
        }
        if (!_checkingStory) { diagnostic?.Finish(); return false; }
        bool ready = false;
        try
        {
            if (checkpoint is not null && _readStoryReady is not null)
                ready = await _readStoryReady(checkpoint, Current);
        }
        catch (Exception error) when (error is OperationCanceledException or IOException or InvalidOperationException)
        {
            diagnostic?.Fail(error);
            // No reading proof is no permission to advance. Keep the book and
            // explicit refresh available; never manufacture a read acceptance.
        }
        if (!Current()) { diagnostic?.Finish(NativeProblemOutcome.Canceled); return false; }
        _checkingStory = false;
        _storyReady = ready;
        diagnostic?.Finish(ready ? NativeProblemOutcome.Completed : NativeProblemOutcome.NotReady);
        Content = new ScrollView { Content = BuildBody() };
        return true;
    }

    private VerticalStackLayout BuildBody()
    {
        int generation = ++_renderGeneration;
        var body = new VerticalStackLayout
        {
            Padding = new Thickness(20, 18, 20, 40),
            Spacing = 14
        };
        body.Add(NativeTheme.Title(_state.RunnerDisplayName));
        string localeCopy = _openingDetails is not null
            ? _copy.Format("Origin.BookLanguage", _storyProfile.StoryLanguage ?? _state.Locale)
            : _locale.UsesEnglishFallback
            ? _copy.Format("Origin.LocaleFallback", _locale.FormattingLocale)
            : _copy.Format("Origin.Locale", _locale.ResourceLanguage.ToUpperInvariant(), _locale.FormattingLocale);
        Label locale = NativeTheme.Body(localeCopy, NativeTheme.Muted);
        locale.AutomationId = "origin-life-locale";
        SemanticProperties.SetDescription(
            locale,
            _openingDetails is not null ? localeCopy : _copy.Format(
                "Origin.LocaleSemantic",
                _locale.ResourceLanguage,
                _locale.FormattingLocale,
                _copy[_locale.UsesEnglishFallback ? "Common.Yes" : "Common.No"]));
        body.Add(locale);
        AddStoryLanguage(body, generation, locale);
        AddOpeningDetails(body, generation);
        AddStorySuggestionConsent(body, generation);

        if (_storyCheckpoint?.Projection.VisibleChapters.Count > 0)
        {
            Button readBook = NativeTheme.SecondaryButton(_copy["Origin.ReadBook"]);
            readBook.AutomationId = "origin-life-read-book";
            readBook.Clicked += async (_, _) =>
            {
                if (_actionInFlight || generation != _renderGeneration) return;
                if (_openBook is not null) await _openBook();
                else await Navigation.PushAsync(new OriginDossierBookPage(_storyCheckpoint, _locale.FormattingLocale));
            };
            body.Add(readBook);
        }

        if (NeedsStoryBeforeChoices && !_storyReady)
        {
            var waiting = NativeTheme.Body(_checkingStory ? _copy["Origin.StoryReadChecking"]
                : _copy.Format("Origin.StoryReadRequired", _copy["Origin.ChapterRead"]));
            waiting.AutomationId = "origin-life-story-wait";
            body.Add(NativeTheme.Card(waiting));
            if (_checkingStory)
                body.Add(new ActivityIndicator { IsRunning = true, AutomationId = "origin-life-story-checking" });
            else
            {
                var refresh = NativeTheme.ReadingButton(_copy["Origin.StoryReadRefresh"]);
                refresh.AutomationId = "origin-life-story-refresh";
                refresh.Clicked += async (_, _) =>
                {
                    if (_actionInFlight || generation != _renderGeneration) return;
                    _actionInFlight = true;
                    try
                    {
                        if (!await RefreshStoryReadinessAsync() || _storyReady
                            || _storyCheckpoint is not { } checkpoint || _openStoryProgress is null) return;
                        int readingGeneration = _renderGeneration;
                        bool Current() => readingGeneration == _renderGeneration
                            && ReferenceEquals(_storyCheckpoint, checkpoint);
                        // The reader observes or starts the exact saved chapter;
                        // it never marks prose as read just by opening it.
                        await _openStoryProgress(checkpoint, Current);
                    }
                    catch (Exception error) when (error is IOException or InvalidOperationException
                        or OperationCanceledException or UnauthorizedAccessException)
                    {
                        if (!_checkingStory && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this))
                            await DisplayAlertAsync(_copy["Origin.PageTitle"],
                                _copy["Origin.StoryReadUnavailable"], _copy["Common.Ok"]);
                    }
                    finally { _actionInFlight = false; }
                };
                body.Add(refresh);
            }
            return body;
        }

        // The canonical wizard lead-in is not an authored chapter. Once the
        // reader returns from the full chapter, ask the next story question
        // without reintroducing the source template or its mechanics prompt.
        // Keep the current task above language, optional setup and book links.
        var choicesPanel = new VerticalStackLayout { Spacing = 12, AutomationId = "origin-life-choices" };
        body.Insert(1, choicesPanel);
        Label prompt = NativeTheme.Title(OriginStoryDecisionText.Prompt(_state), 21);
        prompt.AutomationId = "origin-life-prompt";
        choicesPanel.Add(prompt);
        if (!_state.Choices.Any(IsAffordable))
            choicesPanel.Add(NativeTheme.Body(_copy["Origin.NoStoryChoices"], NativeTheme.Danger));

        // This is a view filter over Core's exact composite Foundation choices.
        // Parent/child identities come from source-bound effects; only the later
        // nationality confirmation applies the complete Foundation choice.
        bool hasMetatypeChoices = _state.Choices.Any(choice =>
            MetatypeEffect(choice) is not null || MetavariantEffect(choice) is not null);
        var availableMetatypeChoices = _state.Choices.Where(IsAffordable)
            .Where(choice => MetatypeEffect(choice) is { } parent
                && (MetavariantEffect(choice) is not { } variant || variant.ParentOptionId == parent.TargetId))
            .ToArray();
        OriginDossierLifeModuleEffectState[] metatypes = availableMetatypeChoices
            .Select(MetatypeEffect).OfType<OriginDossierLifeModuleEffectState>()
            .GroupBy(effect => effect.TargetId, StringComparer.Ordinal)
            .Select(group => group.First()).OrderBy(effect => effect.AfterValue, StringComparer.Ordinal)
            .ToArray();
        if (metatypes.Length > 0)
        {
            var selectedParent = metatypes.FirstOrDefault(parent => parent.TargetId == _selectedMetatypeOptionId);
            var variants = availableMetatypeChoices
                .Where(choice => MetatypeEffect(choice)?.TargetId == _selectedMetatypeOptionId)
                .Select(MetavariantEffect).OfType<OriginDossierLifeModuleEffectState>()
                .GroupBy(effect => effect.TargetId, StringComparer.Ordinal)
                .Select(group => group.First()).OrderBy(effect => effect.AfterValue, StringComparer.Ordinal)
                .ToArray();
            if (!_choosingMetatype && selectedParent is not null)
            {
                var selectedVariant = variants.FirstOrDefault(variant => variant.TargetId == _selectedMetavariantOptionId);
                string selectedLabel = selectedVariant is null ? selectedParent.AfterValue
                    : selectedParent.AfterValue + " → " + selectedVariant.AfterValue;
                choicesPanel.Add(NativeTheme.NavigationRow(selectedLabel, _copy["Origin.ChangeMetatype"], () =>
                {
                    if (!_actionInFlight && generation == _renderGeneration)
                    {
                        _choosingMetatype = true;
                        _choosingMetavariant = false;
                        ClearMetatypeAnswers();
                        Content = new ScrollView { Content = BuildBody() };
                    }
                    return Task.CompletedTask;
                }, automationId: "origin-life-change-metatype"));
                if (_choosingMetavariant)
                {
                    choicesPanel.Add(NativeTheme.Eyebrow(_copy["Origin.ChooseMetavariant"]));
                    void AddVariant(string? variantId, string label, string automationId)
                    {
                        var select = NativeTheme.SecondaryButton(label);
                        select.AutomationId = automationId;
                        select.Clicked += (_, _) =>
                        {
                            if (_actionInFlight || generation != _renderGeneration) return;
                            _selectedMetavariantOptionId = variantId;
                            _choosingMetavariant = false;
                            ClearMetatypeAnswers();
                            Content = new ScrollView { Content = BuildBody() };
                        };
                        choicesPanel.Add(select);
                    }
                    if (availableMetatypeChoices.Any(choice => MatchesMetatype(choice, selectedParent.TargetId, null)))
                        AddVariant(null, selectedParent.AfterValue, "origin-life-metavariant-base-" + selectedParent.TargetId);
                    foreach (var variant in variants)
                        AddVariant(variant.TargetId, variant.AfterValue, "origin-life-metavariant-" + variant.TargetId);
                }
            }
            else
            {
                choicesPanel.Add(NativeTheme.Eyebrow(_copy["Origin.ChooseMetatype"]));
                foreach (OriginDossierLifeModuleEffectState metatype in metatypes)
                {
                    Button selectMetatype = _selectedMetatypeOptionId == metatype.TargetId
                        ? NativeTheme.PrimaryButton(metatype.AfterValue)
                        : NativeTheme.SecondaryButton(metatype.AfterValue);
                    selectMetatype.AutomationId = "origin-life-metatype-" + metatype.TargetId;
                    selectMetatype.Clicked += (_, _) =>
                    {
                        if (_actionInFlight || generation != _renderGeneration) return;
                        _selectedMetatypeOptionId = metatype.TargetId;
                        _selectedMetavariantOptionId = null;
                        _choosingMetatype = false;
                        _choosingMetavariant = availableMetatypeChoices.Any(choice =>
                            MetatypeEffect(choice)?.TargetId == metatype.TargetId && MetavariantEffect(choice) is not null);
                        ClearMetatypeAnswers();
                        Content = new ScrollView { Content = BuildBody() };
                    };
                    choicesPanel.Add(selectMetatype);
                }
            }
            if (!_choosingMetatype && !_choosingMetavariant)
                choicesPanel.Add(NativeTheme.Eyebrow(_copy["Origin.ChooseNationality"]));
        }

        // A selection replaces the scroll content. Put its questions/review
        // immediately below the runner name, ahead of the long setup header as
        // well as alternatives, so the new top viewport exposes the next action.
        // Keep the stable choice identities and the whole-body save guard.
        foreach (int choiceIndex in Enumerable.Range(0, _state.Choices.Count)
                     .Where(index => IsAffordable(_state.Choices[index]))
                     .OrderByDescending(index => _state.Choices[index].ChoiceId == _editingChoiceId)
                     .ThenByDescending(index => _state.Choices[index].IsSelected)
                     .ThenByDescending(index => IsSelectionFinish(_state.Choices[index])))
        {
            OriginDossierLifeModuleChoiceState choice = _state.Choices[choiceIndex];
            if (hasMetatypeChoices && (_choosingMetatype || _choosingMetavariant
                || !MatchesMetatype(choice, _selectedMetatypeOptionId, _selectedMetavariantOptionId)))
                continue;
            var card = new VerticalStackLayout { Spacing = 8 };
            // Keep the exact issued choice label; narrative prefixes repeat the question.
            string storyChoice = choice.Label;
            Button select = choice.IsSelected
                ? NativeTheme.PrimaryButton(storyChoice)
                : NativeTheme.SecondaryButton(storyChoice);
            select.HeightRequest = -1;
            select.MinimumHeightRequest = 50;
            select.LineBreakMode = LineBreakMode.WordWrap;
            select.AutomationId = $"origin-life-choice-{choiceIndex}";
            string choiceId = choice.ChoiceId;
            select.Clicked += async (_, _) =>
            {
                if (_actionInFlight || generation != _renderGeneration)
                    return;
                if (FollowUps(choiceId).Count > 0)
                {
                    BeginEditing(choiceId);
                    Content = new ScrollView { Content = BuildBody() };
                    return;
                }
                _editingChoiceId = null;
                _actionInFlight = true;
                select.IsEnabled = false;
                select.Text = _copy["Origin.PreparingChoice"];
                try
                {
                    OriginDossierLifeModulePhoneResult? prepared = await _prepareChoice(choiceId, null);
                    if (prepared is not null && generation == _renderGeneration && TryAdoptPrepared(prepared))
                        Content = new ScrollView { Content = BuildBody() };
                }
                finally { _actionInFlight = false; select.Text = storyChoice; select.IsEnabled = true; }
            };
            card.Add(select);

            if (choiceId == _editingChoiceId)
            {
                AddInputForm(card, choiceId, generation);
                body.Insert(1, NativeTheme.Card(card));
                continue;
            }
            if (!choice.IsSelected || _editingChoiceId is not null || _metatypeReviewDismissed)
            {
                // No inert outer card/padding that looks like a second tap target.
                card.Remove(select);
                choicesPanel.Add(select);
                continue;
            }
            if (_storyCheckpoint?.PendingPreview?.InputResolution is { } answers)
                foreach (var question in FollowUps(choiceId))
                    if (answers.Values.TryGetValue(question.PromptId, out string? answer))
                        card.Add(NativeTheme.Body((question.DisplayLabel ?? question.Label) + ": " + answer));

            // Text-only is the Origin product surface, not a preference. Keep
            // the exact compiler review as confirmation authority underneath;
            // never render its costs, ratings or source anchors as story prose.
            var review = _storyCheckpoint?.PendingPreview?.EffectReview;
            if (review is null)
                card.Add(NativeTheme.Body(_copy["Origin.StoryChoiceReviewRequired"], NativeTheme.Muted));
            body.Insert(1, NativeTheme.Card(card));
            AddConfirmation(body, generation);
        }

        return body;
    }

    private bool IsOpeningDecision => _storyCheckpoint?.Projection.CurrentTurn.JourneyId == "sr5-life-modules-foundation"
        && _storyCheckpoint.Projection.CanonicalLayer.AcceptedDecisionIds.Count == 0;

    private void AddStoryLanguage(VerticalStackLayout body, int generation, Label languageLabel)
    {
        if (_openingDetails is not { } initial || _saveOpeningDetails is null) return;
        if (initial.Chapters.Count != 0)
        {
            body.Add(NativeTheme.Body(_copy["Origin.StoryLanguageFrozen"], NativeTheme.Muted));
            return;
        }
        string[] languages = ["de-DE", "en-US", "es-ES"];
        var picker = NativeTheme.WithColors(new Picker { Title = _copy["Origin.StoryLanguageChoose"], TextColor = NativeTheme.Ink,
            TitleColor = NativeTheme.Muted, BackgroundColor = NativeTheme.Paper,
            AutomationId = "origin-story-language" }, global::Microsoft.Maui.Controls.Picker.TextColorProperty, global::Microsoft.Maui.Controls.Picker.TitleColorProperty, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty);
        picker.Items.Add(_copy.Format("Origin.StoryLanguageDefault", _state.Locale));
        foreach (string name in new[] { "Deutsch", "English", "Español" }) picker.Items.Add(name);
        picker.SelectedIndex = Array.IndexOf(languages, _storyProfile.StoryLanguage!) + 1;
        var status = NativeTheme.Body(_copy["Origin.StoryLanguageDetail"], NativeTheme.Muted);
        status.AutomationId = "origin-story-language-status";
        bool Current() => generation == _renderGeneration;
        picker.SelectedIndexChanged += async (_, _) =>
        {
            if (!Current() || _actionInFlight || picker.SelectedIndex < 0 || picker.SelectedIndex > languages.Length
                || _openingDetails is not { Chapters.Count: 0 } expected) return;
            string? language = picker.SelectedIndex == 0 ? null : languages[picker.SelectedIndex - 1];
            if (language == expected.StoryProfile?.StoryLanguage) return;
            _actionInFlight = true;
            body.IsEnabled = false;
            status.Text = _copy["Origin.StoryLanguageSaving"];
            OriginBookReadingState? saved = null;
            try
            {
                // Selecting a language does not silently commit other, still
                // unconfirmed opening details or submit a chapter request.
                var profile = (expected.StoryProfile ?? new OriginStoryProfile()) with { StoryLanguage = language };
                saved = await _saveOpeningDetails(expected, profile.IsEmpty ? null : profile, Current);
                if (!Current()) return;
                if (saved is not null)
                {
                    _openingDetails = saved;
                    _storyProfile = _storyProfile with { StoryLanguage = language };
                    languageLabel.Text = _copy.Format("Origin.BookLanguage", language ?? _state.Locale);
                    SemanticProperties.SetDescription(languageLabel, languageLabel.Text);
                }
            }
            catch (Exception error) when (error is IOException or InvalidOperationException or OperationCanceledException
                or UnauthorizedAccessException or System.Text.Json.JsonException) { }
            finally
            {
                if (Current())
                {
                    if (saved is null) picker.SelectedIndex = Array.IndexOf(languages, expected.StoryProfile?.StoryLanguage!) + 1;
                    status.Text = _copy[saved is null ? "Origin.StoryLanguageSaveFailed" : "Origin.StoryLanguageSaved"];
                    body.IsEnabled = true;
                }
                _actionInFlight = false;
            }
        };
        body.Add(picker);
        body.Add(status);
    }

    private void AddOpeningDetails(VerticalStackLayout body, int generation)
    {
        if (!IsOpeningDecision || _openingDetails is not { Chapters.Count: 0 } || _saveOpeningDetails is null) return;
        var section = new VerticalStackLayout { Spacing = 10, IsVisible = _detailsExpanded,
            AutomationId = "origin-story-details" };
        var toggle = NativeTheme.SecondaryButton(_copy[_detailsExpanded ? "Origin.SetupCollapse" : "Origin.SetupExpand"]);
        toggle.AutomationId = "origin-story-details-expand";
        bool Current() => generation == _renderGeneration && !_actionInFlight;
        toggle.Clicked += (_, _) =>
        {
            if (!Current()) return;
            _detailsExpanded = !_detailsExpanded;
            section.IsVisible = _detailsExpanded;
            toggle.Text = _copy[_detailsExpanded ? "Origin.SetupCollapse" : "Origin.SetupExpand"];
        };
        body.Add(toggle);
        section.Add(NativeTheme.Body(_copy["Origin.SetupDetail"], NativeTheme.Muted));
        void Select(string id, string key, string prefix, string[] values, string? selected, Action<string?> changed)
        {
            section.Add(NativeTheme.Body(_copy[key]));
            var picker = NativeTheme.WithColors(new Picker { Title = _copy[key], TextColor = NativeTheme.Ink,
                TitleColor = NativeTheme.Muted, BackgroundColor = NativeTheme.Paper, AutomationId = id }, global::Microsoft.Maui.Controls.Picker.TextColorProperty, global::Microsoft.Maui.Controls.Picker.TitleColorProperty, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty);
            picker.Items.Add(_copy["Origin.SetupUnspecified"]);
            foreach (var value in values) picker.Items.Add(_copy[prefix + value]);
            picker.SelectedIndex = Array.IndexOf(values, selected!) + 1;
            picker.SelectedIndexChanged += (_, _) =>
            { if (Current()) changed(picker.SelectedIndex > 0 ? values[picker.SelectedIndex - 1] : null); };
            section.Add(picker);
        }
        void Text(string id, string key, string? value, int max, Action<string?> changed,
            string[] suggestions, string? hint = null)
        {
            section.Add(NativeTheme.Body(_copy[key]));
            if (hint is not null) section.Add(NativeTheme.Body(_copy[hint], NativeTheme.Muted));
            string[] options = suggestions.Select(s => _copy["Origin.Suggestion." + s]).ToArray();
            int selected = Array.IndexOf(options, value!);
            int customIndex = options.Length + 1;
            var picker = NativeTheme.WithColors(new Picker { Title = _copy[key], TextColor = NativeTheme.Ink,
                TitleColor = NativeTheme.Muted, BackgroundColor = NativeTheme.Paper, AutomationId = id + "-suggestions" }, global::Microsoft.Maui.Controls.Picker.TextColorProperty, global::Microsoft.Maui.Controls.Picker.TitleColorProperty, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty);
            picker.Items.Add(_copy["Origin.SetupUnspecified"]);
            foreach (string option in options) picker.Items.Add(option);
            picker.Items.Add(_copy["Origin.SetupCustom"]);
            // Existing free text remains editable; merely rendering a suggestion
            // must never replace it or invent a detail for an unspecified field.
            picker.SelectedIndex = value is null ? 0 : selected >= 0 ? selected + 1 : customIndex;
            var entry = NativeTheme.WithColors(new Entry { Text = value, MaxLength = max, TextColor = NativeTheme.Ink,
                BackgroundColor = NativeTheme.Paper, AutomationId = id,
                Placeholder = _copy["Origin.SetupCustom"], IsVisible = picker.SelectedIndex == customIndex }, global::Microsoft.Maui.Controls.Entry.TextColorProperty, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty);
            entry.TextChanged += (_, args) =>
            { if (Current() && picker.SelectedIndex == customIndex)
                changed(string.IsNullOrWhiteSpace(args.NewTextValue) ? null : args.NewTextValue.Trim()); };
            picker.SelectedIndexChanged += (_, _) =>
            {
                if (!Current()) return;
                entry.IsVisible = picker.SelectedIndex == customIndex;
                changed(entry.IsVisible
                    ? (string.IsNullOrWhiteSpace(entry.Text) ? null : entry.Text.Trim())
                    : picker.SelectedIndex > 0 ? options[picker.SelectedIndex - 1] : null);
            };
            section.Add(picker);
            section.Add(entry);
        }
        Select("origin-story-gender", "Origin.SetupGender", "Origin.Gender.", ["male", "female", "other"],
            _storyProfile.Gender, value => _storyProfile = _storyProfile with { Gender = value });
        Text("origin-story-pronouns", "Origin.SetupPronouns", _storyProfile.Pronouns, 120,
            value => _storyProfile = _storyProfile with { Pronouns = value }, ["she", "he", "they"]);
        Select("origin-story-tone", "Origin.SetupTone", "Origin.Tone.", ["dark", "cheerful", "hopeful", "epic", "mixed"],
            _storyProfile.Tone, value => _storyProfile = _storyProfile with { Tone = value });
        Text("origin-story-motivation", "Origin.SetupMotivation", _storyProfile.Motivation, 512,
            value => _storyProfile = _storyProfile with { Motivation = value }, ["belonging", "freedom", "protect"]);
        Text("origin-story-person", "Origin.SetupPerson", _storyProfile.ImportantPerson, 512,
            value => _storyProfile = _storyProfile with { ImportantPerson = value }, ["friend", "sibling", "mentor"]);
        section.Add(NativeTheme.Body(_copy["Origin.BackgroundDetail"], NativeTheme.Muted));
        var background = _storyProfile.Background ?? new OriginStoryBackground();
        void Background(Func<OriginStoryBackground, OriginStoryBackground> change)
        {
            var next = change(_storyProfile.Background ?? new OriginStoryBackground());
            _storyProfile = _storyProfile with { Background = next.IsEmpty ? null : next };
        }
        Text("origin-story-family", "Origin.BackgroundFamily", background.BirthplaceFamily, 256,
            value => Background(b => b with { BirthplaceFamily = value }),
            ["distant-parent", "chosen-family", "relatives", "supportive-family"], "Origin.BackgroundFamilyHint");
        Select("origin-story-period", "Origin.BackgroundWhen", "Origin.Period.", ["childhood", "teen", "adult"],
            background.Period, value => Background(b => b with { Period = value }));
        Text("origin-story-chronology", "Origin.BackgroundChronology", background.Chronology, 256,
            value => Background(b => b with { Chronology = value }),
            ["early-memory", "after-school", "adult-recovery"], "Origin.BackgroundChronologyHint");
        Text("origin-story-experiences", "Origin.BackgroundExperiences", background.Experiences, 256,
            value => Background(b => b with { Experiences = value }),
            ["haunted", "betrayal", "safety"], "Origin.BackgroundExperiencesHint");
        Text("origin-story-addiction", "Origin.BackgroundAddiction", background.AddictionHistory, 256,
            value => Background(b => b with { AddictionHistory = value }),
            ["gambling", "shopping", "alcohol", "substances", "btl"], "Origin.BackgroundAddictionHint");
        Select("origin-story-addiction-status", "Origin.BackgroundStatus", "Origin.Addiction.",
            ["current", "abstinent", "recovery"], background.AddictionStatus,
            value => Background(b => b with { AddictionStatus = value }));
        Text("origin-story-turning-points", "Origin.BackgroundTurningPoints", background.TurningPoints, 256,
            value => Background(b => b with { TurningPoints = value }),
            ["missing-sibling", "promise", "secret"], "Origin.BackgroundTurningPointsHint");
        Text("origin-story-anchors", "Origin.BackgroundAnchors", background.PositiveAnchors, 256,
            value => Background(b => b with { PositiveAnchors = value }),
            ["loyal-friend", "humour", "ritual"], "Origin.BackgroundAnchorsHint");
        body.Add(section);
    }

    private IReadOnlyList<LifeModuleFollowUpPromptDto> FollowUps(string choiceId)
        => _storyCheckpoint?.Projection.CurrentTurn.LegalChoices
            .SingleOrDefault(choice => choice.ChoiceId == choiceId)?.FollowUps ?? [];

    private void BeginEditing(string choiceId)
    {
        _editingChoiceId = choiceId;
        _answers.Clear();
        _explicitCityAnswers.Clear();
        _explicitLanguageAnswers.Clear();
        _reusableLanguagePickerIds.Clear();
        if (CompatibleLanguagePicker(choiceId) is { } pickerId) _reusableLanguagePickerIds.Add(pickerId);
        if (!_metatypeReviewDismissed && _storyCheckpoint?.PendingPreview?.InputResolution is { } pending
            && pending.ChoiceId == choiceId)
            foreach (var answer in pending.Values)
            {
                _answers.Add(answer.Key, answer.Value);
                _explicitCityAnswers.Add(answer.Key);
                _explicitLanguageAnswers.Add(answer.Key);
            }
        string? city = LastConfirmedCity(_storyCheckpoint?.Projection);
        if (city is not null)
            foreach (var prompt in FollowUps(choiceId).Where(IsCityPrompt))
                _answers.TryAdd(prompt.PromptId, city);
        if (HasCurrentAnswerHistory())
            foreach (var prompt in FollowUps(choiceId))
                if (LastConfirmedLanguage(_storyCheckpoint!.Projection, prompt) is { } answer)
                    _answers.TryAdd(prompt.PromptId, answer);
        // Use exact source values, never a displayed translation or picker index.
        foreach (var picker in FollowUps(choiceId).Where(prompt => _reusableLanguagePickerIds.Contains(prompt.PromptId)))
        {
            var known = FollowUps(choiceId).Where(prompt => TextLanguageReuseKey(prompt) is not null)
                .Select(prompt => _answers.GetValueOrDefault(prompt.PromptId)).Where(value => !string.IsNullOrWhiteSpace(value))
                .Distinct(StringComparer.Ordinal).ToArray();
            if (known.Length == 1 && AcceptsLanguageAnswer(picker, known[0])) _answers.TryAdd(picker.PromptId, known[0]!);
        }
    }

    internal static bool IsCityPrompt(LifeModuleFollowUpPromptDto prompt)
        => prompt.InputKind == "text" && IsCityLabel(prompt.Label);

    private static bool IsCityLabel(string label)
        => label.Trim().Trim('[', ']').Trim().ToLowerInvariant() is "city" or "stadt" or "ciudad";

    internal static string? LastConfirmedCity(OriginStoryArcSeed? story)
    {
        if (story is null) return null;
        // This is an editable presentation suggestion, never a new rule fact.
        // Read only Core's admitted answers, in decision order, so cold reopen
        // needs no device-global city cache and cannot borrow another runner's city.
        foreach (string decision in story.CanonicalLayer.AcceptedDecisionIds.Reverse())
            foreach (var fact in story.CanonicalLayer.Facts.Reverse())
            {
                if (fact.AcceptedDecisionId != decision || fact.FactKind != "accepted-life-module-answer"
                    || !story.AllowedCanonicalFactIds.Contains(fact.FactId)) continue;
                int separator = fact.LocalizedSummary.IndexOf(": ", StringComparison.Ordinal);
                if (separator < 0 || !IsCityLabel(fact.LocalizedSummary[..separator])) continue;
                string city = fact.LocalizedSummary[(separator + 2)..].Trim();
                if (city.Length is > 0 and <= 1024 && !city.Any(char.IsControl)) return city;
            }
        return null;
    }

    private bool HasCurrentAnswerHistory()
        => _storyCheckpoint is { } checkpoint
            && checkpoint.BoundSourceDigest == _boundSourceDigest
            && checkpoint.BoundContentDigest == _boundContentDigest
            && checkpoint.BoundMechanicsSnapshotDigest == _boundMechanicsSnapshotDigest
            && checkpoint.Projection.CurrentTurn.WorkspaceId == _state.WorkspaceId
            && checkpoint.Projection.CurrentTurn.WorkspaceRevision == _state.WorkspaceRevision
            // Custody can be transferred by Core without rewriting the immutable
            // narrative owner. Match the admitted checkpoint owner, not lineage.
            && checkpoint.OwnerId == _state.OwnerId
            && checkpoint.WorkspaceId == _state.WorkspaceId
            && checkpoint.WorkspaceRevision == _state.WorkspaceRevision
            && checkpoint.Projection.CurrentTurn.SeedDigest == _state.BoundTurnSeedDigest;

    private static string? TextLanguageReuseKey(LifeModuleFollowUpPromptDto prompt)
        => prompt.InputKind == "text" && prompt.Options.Count == 0 && prompt.Label == "Language"
            && prompt.AnswerReuse is { Key: "spoken-language" } reuse
            && reuse.Sources.Any(source => source.PromptId == prompt.PromptId && source.Label == prompt.Label
                && source.SourceAnchorIds.SequenceEqual(prompt.SourceAnchorIds)) ? reuse.Key : null;

    private string? LanguageReuseKey(LifeModuleFollowUpPromptDto prompt)
        => TextLanguageReuseKey(prompt) ?? (_reusableLanguagePickerIds.Contains(prompt.PromptId) ? "spoken-language" : null);

    private static bool AcceptsLanguageAnswer(LifeModuleFollowUpPromptDto prompt, string? answer)
        => string.IsNullOrWhiteSpace(answer) || (answer.Length <= 1024 && !answer.Any(char.IsControl)
            && (prompt.InputKind == "text" || prompt.Options.Any(option => option.IsEnabled && option.SourceValue == answer)));

    private string? CompatibleLanguagePicker(string choiceId)
    {
        var prompts = FollowUps(choiceId);
        if (!HasCurrentAnswerHistory()
            || !prompts.Any(prompt => TextLanguageReuseKey(prompt) is not null)) return null;
        // Multiple option grants may require different languages. This is an
        // information bridge for one picker, never an allocation rule.
        var pickers = prompts.Where(prompt => prompt.InputKind == "single-select" && prompt.Label == "Language").ToArray();
        if (pickers.Length != 1) return null;
        var picker = pickers[0];
        // The constrained question leads; do not hide a required picker behind
        // an earlier free-text answer that might not be one of its legal values.
        if (prompts.TakeWhile(prompt => prompt.PromptId != picker.PromptId)
            .Any(prompt => TextLanguageReuseKey(prompt) is not null)) return null;
        int separator = picker.EffectId.IndexOf(":effect:", StringComparison.Ordinal);
        if (separator <= 0) return null;
        try
        {
            var catalog = _languageCatalog ?? IPlatformApplication.Current?.Services.GetService<ILifeModulesCatalogService>();
            if (catalog is null) return null;
            var modules = catalog.GetFoundationOptionProjections([picker.EffectId[..separator]]);
            var sourcePrompts = modules.SelectMany(module => module.FollowUps.Concat(module.Versions.SelectMany(version => version.FollowUps)))
                .Where(prompt => prompt.PromptId == picker.PromptId).ToArray();
            var sourceEffects = modules.SelectMany(module => module.Effects.Concat(module.Versions.SelectMany(version => version.Effects)))
                .Where(effect => effect.EffectId == picker.EffectId).ToArray();
            var boundEffects = _state.Choices.Single(choice => choice.ChoiceId == choiceId).Effects
                .Where(effect => effect.EffectId == picker.EffectId).ToArray();
            if (sourcePrompts.Length != 1 || sourceEffects.Length != 1 || boundEffects.Length != 1) return null;
            var source = sourcePrompts[0];
            var effect = sourceEffects[0];
            var bound = boundEffects[0];
            if (source.InputKind != picker.InputKind || source.Label != picker.Label || source.EffectId != picker.EffectId
                || source.ValuePath != picker.ValuePath || source.IsRequired != picker.IsRequired
                || !source.SourceAnchorIds.SequenceEqual(picker.SourceAnchorIds)
                || !effect.SourceAnchorIds.SequenceEqual(picker.SourceAnchorIds)
                || effect.Domain != "knowledge-skill" || effect.TargetId != "Language"
                || bound.Domain != effect.Domain || bound.TargetId != effect.TargetId
                || bound.BeforeValue != (effect.BeforeValue ?? string.Empty) || bound.AfterValue != (effect.AfterValue ?? string.Empty)
                || bound.BudgetDelta != effect.BudgetDelta || !bound.SourceAnchorIds.SequenceEqual(effect.SourceAnchorIds)
                || picker.Options.Count == 0 || source.Options.Count != picker.Options.Count
                || picker.Options.Select(option => option.SourceValue).Distinct(StringComparer.Ordinal).Count() != picker.Options.Count
                || !source.Options.Zip(picker.Options).All(pair => pair.First.OptionId == pair.Second.OptionId
                    && pair.First.SourceValue == pair.Second.SourceValue)) return null;
            var xml = XElement.Parse(effect.RawXml);
            var children = xml.Elements().ToArray();
            var options = xml.Element("options");
            // A label can also originate from a name/spec called Language.
            // Require the flat Language group and its actual source options.
            if (xml.Name != "knowledgeskilllevel" || xml.HasAttributes || options is null
                || children.GroupBy(child => child.Name).Any(group => group.Count() != 1)
                || children.Any(child => child.Name.NamespaceName.Length != 0 || child.HasAttributes
                    || child.Name.LocalName is not ("options" or "group" or "id" or "val")
                    || (child != options && (child.HasElements || child.Value.Contains('['))))
                || xml.Element("group")?.Value.Trim() != "Language"
                || options.Elements().Any(option => option.HasElements || option.HasAttributes
                    || option.Name.NamespaceName.Length != 0 || option.Value.Contains('['))
                || !options.Elements().Select(option => option.Value.Trim()).SequenceEqual(source.Options.Select(option => option.SourceValue))) return null;
            return picker.PromptId;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException or System.Xml.XmlException)
        {
            // Missing/stale source evidence leaves the normal required inputs.
            return null;
        }
    }

    internal static string? LastConfirmedLanguage(OriginStoryArcSeed? story, LifeModuleFollowUpPromptDto prompt)
    {
        if (story is null || TextLanguageReuseKey(prompt) is null) return null;
        foreach (string decision in story.CanonicalLayer.AcceptedDecisionIds.Reverse())
        {
            var answers = new HashSet<string>(StringComparer.Ordinal);
            foreach (var fact in story.CanonicalLayer.Facts)
            {
                if (fact.AcceptedDecisionId != decision || fact.FactKind != "accepted-life-module-answer"
                    || !story.AllowedCanonicalFactIds.Contains(fact.FactId)) continue;
                var matches = prompt.AnswerReuse!.Sources.Where(source =>
                    fact.FactId.EndsWith(source.AnswerFactIdSuffix, StringComparison.Ordinal)
                    && source.SourceAnchorIds.SequenceEqual(fact.SourceAnchorIds)).Take(2).ToArray();
                if (matches.Length != 1) continue;
                var source = matches[0];
                if (!fact.LocalizedSummary.StartsWith(source.Label + ": ", StringComparison.Ordinal)) continue;
                string answer = fact.LocalizedSummary[(source.Label.Length + 2)..].Trim();
                if (answer.Length is > 0 and <= 1024 && !answer.Any(char.IsControl)) answers.Add(answer);
            }
            // Explicitly different answers in the same accepted module are not
            // one shared fact. Ask again rather than silently selecting one.
            if (answers.Count > 0) return answers.Count == 1 ? answers.Single() : null;
        }
        return null;
    }

    private void AddInputForm(VerticalStackLayout card, string choiceId, int generation)
    {
        var prompts = FollowUps(choiceId);
        var cityFields = new List<Entry>();
        var editedCities = new HashSet<Entry>();
        bool copyingCity = false;
        bool copyingLanguage = false;
        var languageFields = new Dictionary<string, Action<string?>>(StringComparer.Ordinal);
        var languageSummaries = new List<Action>();
        void CopyLanguageAnswer(LifeModuleFollowUpPromptDto prompt, string? value)
        {
            if (copyingLanguage || LanguageReuseKey(prompt) is not { } key) return;
            _explicitLanguageAnswers.Add(prompt.PromptId);
            copyingLanguage = true;
            try
            {
                foreach (var other in prompts.Where(other => other.PromptId != prompt.PromptId
                    && LanguageReuseKey(other) == key && !_explicitLanguageAnswers.Contains(other.PromptId)
                    && AcceptsLanguageAnswer(other, value)))
                {
                    if (string.IsNullOrWhiteSpace(value)) _answers.Remove(other.PromptId);
                    else _answers[other.PromptId] = value;
                    if (languageFields.TryGetValue(other.PromptId, out var setValue)) setValue(value);
                }
            }
            finally { copyingLanguage = false; }
        }
        var review = NativeTheme.PrimaryButton(_copy["Origin.ReviewAnswers"]);
        review.AutomationId = "origin-life-review-answers";
        review.HeightRequest = -1;
        review.MinimumHeightRequest = 50;
        review.LineBreakMode = LineBreakMode.WordWrap;
        var fields = new Dictionary<string, View>(StringComparer.Ordinal);
        var guidance = NativeTheme.Body(string.Empty, NativeTheme.Muted);
        guidance.AutomationId = "origin-life-answer-guidance";
        LifeModuleFollowUpPromptDto? Missing() => prompts.FirstOrDefault(prompt => prompt.IsRequired
            && (!_answers.TryGetValue(prompt.PromptId, out var answer) || string.IsNullOrWhiteSpace(answer)));
        void UpdateReady()
        {
            var missing = Missing();
            // Missing answers are navigable, not a dead disabled button.
            review.IsEnabled = !_actionInFlight;
            review.Text = _actionInFlight ? _copy["Origin.PreparingChoice"] : missing is null
                ? _copy["Origin.ReviewAnswers"] : _copy.Format("Origin.MissingAnswer", AnswerCopy(missing, _copy).Question);
            guidance.Text = missing is null ? _copy["Origin.StoryChoiceReview"] : review.Text;
            foreach (var update in languageSummaries) update();
        }
        void AddField(Label label, Label hint, View field, string id)
        {
            field.MinimumHeightRequest = 48;
            SemanticProperties.SetDescription(field, label.Text + ". " + hint.Text);
            fields.Add(id, field);
            label.MinimumHeightRequest = 40;
            label.VerticalTextAlignment = TextAlignment.Center;
            var tap = new TapGestureRecognizer();
            tap.Tapped += (_, _) =>
            {
                if (!_actionInFlight && generation == _renderGeneration) field.Focus();
            };
            label.GestureRecognizers.Add(tap);
            card.Add(label);
            card.Add(hint);
            card.Add(field);
        }
        card.Add(NativeTheme.Body(_copy["Origin.AnswersDetail"], NativeTheme.Muted));
        foreach (var prompt in prompts)
        {
            var answerCopy = AnswerCopy(prompt, _copy);
            var label = NativeTheme.Body(answerCopy.Question + (prompt.IsRequired ? " *" : string.Empty));
            label.AutomationId = "origin-life-question-" + prompt.PromptId;
            var hint = NativeTheme.Body(answerCopy.Hint, NativeTheme.Muted);
            hint.AutomationId = "origin-life-answer-hint-" + prompt.PromptId;
            string promptId = prompt.PromptId;
            _answers.TryGetValue(promptId, out var previous);
            View answerField;
            if (prompt.InputKind == "single-select")
            {
                var options = prompt.Options.Where(option => option.IsEnabled).ToArray();
                var picker = NativeTheme.WithColors(new Picker
                {
                    Title = answerCopy.Question,
                    TextColor = NativeTheme.Text,
                    TitleColor = NativeTheme.Muted,
                    BackgroundColor = NativeTheme.Surface,
                    AutomationId = "origin-life-answer-" + promptId,
                    ItemsSource = options,
                    ItemDisplayBinding = new Binding(nameof(LifeModuleFollowUpOptionDto.Label)),
                    SelectedIndex = Array.FindIndex(options, option => option.SourceValue == previous)
                }, global::Microsoft.Maui.Controls.Picker.TextColorProperty, global::Microsoft.Maui.Controls.Picker.TitleColorProperty, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty);
                picker.SelectedIndexChanged += (_, _) =>
                {
                    if (_actionInFlight || generation != _renderGeneration) return;
                    if (picker.SelectedIndex >= 0 && picker.SelectedIndex < options.Length)
                        _answers[promptId] = options[picker.SelectedIndex].SourceValue;
                    else _answers.Remove(promptId);
                    CopyLanguageAnswer(prompt, _answers.GetValueOrDefault(promptId));
                    UpdateReady();
                };
                if (LanguageReuseKey(prompt) is not null)
                    languageFields.Add(promptId, value => picker.SelectedIndex = Array.FindIndex(options, option => option.SourceValue == value));
                AddField(label, hint, picker, promptId);
                answerField = picker;
            }
            else
            {
                var entry = NativeTheme.WithColors(new Entry
                {
                    AutomationId = "origin-life-answer-" + promptId,
                    TextColor = NativeTheme.Text,
                    PlaceholderColor = NativeTheme.Muted,
                    BackgroundColor = NativeTheme.Surface,
                    Text = previous, MaxLength = 1024, Placeholder = answerCopy.Question
                }, global::Microsoft.Maui.Controls.Entry.TextColorProperty, global::Microsoft.Maui.Controls.Entry.PlaceholderColorProperty, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty);
                entry.TextChanged += (_, _) =>
                {
                    if (_actionInFlight || generation != _renderGeneration) return;
                    _answers[promptId] = entry.Text?.Trim() ?? string.Empty;
                    CopyLanguageAnswer(prompt, _answers[promptId]);
                    if (!copyingCity && IsCityPrompt(prompt))
                    {
                        _explicitCityAnswers.Add(promptId);
                        editedCities.Add(entry);
                        copyingCity = true;
                        try
                        {
                            foreach (var other in cityFields.Where(other => other != entry && !editedCities.Contains(other)))
                                other.Text = entry.Text;
                        }
                        finally { copyingCity = false; }
                    }
                    UpdateReady();
                };
                if (IsCityPrompt(prompt))
                {
                    cityFields.Add(entry);
                    if (_explicitCityAnswers.Contains(promptId)) editedCities.Add(entry);
                }
                if (LanguageReuseKey(prompt) is not null) languageFields.Add(promptId, value => entry.Text = value);
                var suggestions = prompt.InputKind == "text" && prompt.Options.Count == 0
                    ? SuggestedAnswers(prompt.Label, _locale.ResourceLanguage) : [];
                if (_lifeSuggestions is not null && OriginLifeModuleSuggestionProjection.IsOpen(prompt)
                    && LanguageReuseKey(prompt) is null)
                {
                    AddContextSuggestions(card, choiceId, prompt, label, hint, entry, previous, suggestions,
                        generation, AddField, field => fields[promptId] = field, UpdateReady);
                }
                else if (suggestions.Length > 0 || OriginLifeModuleSuggestionProjection.IsOpen(prompt)
                    && LanguageReuseKey(prompt) is null)
                {
                    int customIndex = suggestions.Length;
                    int selected = Array.IndexOf(suggestions, previous);
                    string? customAnswer = selected < 0 ? previous : null;
                    bool choosingSuggestion = false;
                    var picker = NativeTheme.WithColors(new Picker
                    {
                        Title = answerCopy.Question,
                        TextColor = NativeTheme.Text,
                        TitleColor = NativeTheme.Muted,
                        BackgroundColor = NativeTheme.Surface,
                        AutomationId = "origin-life-answer-suggestions-" + promptId
                    }, global::Microsoft.Maui.Controls.Picker.TextColorProperty,
                        global::Microsoft.Maui.Controls.Picker.TitleColorProperty,
                        global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty);
                    foreach (var suggestion in suggestions) picker.Items.Add(suggestion);
                    picker.Items.Add(_copy["Origin.SetupCustom"]);
                    picker.SelectedIndex = string.IsNullOrWhiteSpace(previous) ? -1
                        : selected >= 0 ? selected : customIndex;
                    var customLabel = NativeTheme.Body(label.Text + " · " + _copy["Origin.SetupCustom"]);
                    customLabel.AutomationId = "origin-life-answer-custom-label-" + promptId;
                    customLabel.IsVisible = entry.IsVisible = picker.SelectedIndex == customIndex;
                    entry.TextChanged += (_, _) =>
                    {
                        if (!_actionInFlight && generation == _renderGeneration
                            && !choosingSuggestion && picker.SelectedIndex == customIndex)
                            customAnswer = entry.Text;
                    };
                    picker.SelectedIndexChanged += (_, _) =>
                    {
                        if (_actionInFlight || generation != _renderGeneration) return;
                        choosingSuggestion = true;
                        try
                        {
                            customLabel.IsVisible = entry.IsVisible = picker.SelectedIndex == customIndex;
                            entry.Text = entry.IsVisible ? customAnswer
                                : picker.SelectedIndex >= 0 && picker.SelectedIndex < suggestions.Length
                                    ? suggestions[picker.SelectedIndex] : null;
                            if (string.IsNullOrWhiteSpace(entry.Text)) _answers.Remove(promptId);
                            else _answers[promptId] = entry.Text.Trim();
                            fields[promptId] = entry.IsVisible ? entry : picker;
                        }
                        finally { choosingSuggestion = false; }
                        UpdateReady();
                        if (entry.IsVisible) entry.Focus();
                    };
                    AddField(label, hint, picker, promptId);
                    SemanticProperties.SetDescription(entry, customLabel.Text + ". " + hint.Text);
                    card.Add(customLabel); card.Add(entry);
                    if (entry.IsVisible) fields[promptId] = entry;
                }
                else AddField(label, hint, entry, promptId);
                answerField = entry;
            }
            bool repeatedLanguage = LanguageReuseKey(prompt) is { } reuseKey
                && prompts.TakeWhile(other => other.PromptId != promptId).Any(other => LanguageReuseKey(other) == reuseKey);
            if (LanguageReuseKey(prompt) is not null && !_explicitLanguageAnswers.Contains(promptId)
                && (repeatedLanguage || !string.IsNullOrWhiteSpace(previous)))
            {
                // Every exact prompt still has an answer and an edit control.
                // Collapse only reused information, never a new option slot.
                label.IsVisible = hint.IsVisible = answerField.IsVisible = false;
                var summary = NativeTheme.SecondaryButton(string.Empty);
                summary.AutomationId = "origin-life-reuse-" + promptId;
                summary.HeightRequest = -1;
                summary.MinimumHeightRequest = 48;
                summary.LineBreakMode = LineBreakMode.WordWrap;
                languageSummaries.Add(() => summary.Text = answerCopy.Question + ": "
                    + (_answers.TryGetValue(promptId, out var value) && !string.IsNullOrWhiteSpace(value) ? value : answerCopy.Hint));
                summary.Clicked += (_, _) =>
                {
                    if (_actionInFlight || generation != _renderGeneration) return;
                    _explicitLanguageAnswers.Add(promptId);
                    summary.IsVisible = false;
                    label.IsVisible = hint.IsVisible = answerField.IsVisible = true;
                    answerField.Focus();
                };
                card.Add(summary);
            }
        }
        UpdateReady();
        review.Clicked += async (_, _) =>
        {
            if (_actionInFlight || generation != _renderGeneration) return;
            if (Missing() is { } missing && fields.TryGetValue(missing.PromptId, out var field))
            {
                field.Focus();
                if (Content is ScrollView scroll) await scroll.ScrollToAsync(field, ScrollToPosition.Center, false);
                return;
            }
            _actionInFlight = true;
            UpdateReady();
            try
            {
                var answers = new Dictionary<string, string>(_answers, StringComparer.Ordinal);
                var prepared = await _prepareChoice(choiceId, answers);
                if (generation == _renderGeneration && prepared is not null && TryAdoptPrepared(prepared))
                {
                    _editingChoiceId = null;
                    Content = new ScrollView { Content = BuildBody() };
                }
            }
            finally { _actionInFlight = false; UpdateReady(); }
        };
        card.Add(guidance);
        card.Add(review);
    }

    internal static (string Question, string Hint) AnswerCopy(LifeModuleFollowUpPromptDto prompt, AndroidSurfaceCopy copy)
    {
        string context = string.IsNullOrWhiteSpace(prompt.DisplayLabel) ? prompt.Label : prompt.DisplayLabel;
        if (prompt.InputKind == "single-select")
            return (copy.Format("Origin.AnswerChoose", context), copy["Origin.AnswerOptionHint"]);

        string semantic = prompt.Label.Trim().Trim('[', ']').Trim().ToLowerInvariant();
        // Category context distinguishes e.g. Language · Any from Interests · Any.
        string? subject = semantic switch
        {
            "anarchist city" => "AnarchistCity",
            "city" or "stadt" or "ciudad" => "City",
            "vehicle models" => "VehicleModels",
            "vehicle parts" => "VehicleParts",
            "language" => "Language",
            "otherlanguage" => "OtherLanguage",
            _ => context.StartsWith("Language · ", StringComparison.OrdinalIgnoreCase) ? "Language" : null
        };
        string question = subject is null ? copy.Format("Origin.AnswerEnter", context)
            : copy["Origin.Answer" + subject + "Question"];
        string hint = subject is null ? copy["Origin.AnswerTextHint"]
            : copy["Origin.Answer" + (subject == "OtherLanguage" ? "Language" : subject) + "Hint"];
        if (prompt.InputKind == "text" && prompt.Options.Count == 0 && TextLanguageReuseKey(prompt) is null)
            hint += " " + copy.Format("Origin.AnswerSuggestionHint", copy["Origin.SetupCustom"]);
        return (question, copy.Format("Origin.AnswerHintContext", context, hint));
    }

    // Offline static examples, never AI output. Contextual requests replace only
    // these advisory examples; Core options remain authoritative.
    // These editable free-text examples create no catalog options or grants.
    internal static string[] SuggestedAnswers(string label, string language)
    {
        int locale = language.StartsWith("de", StringComparison.OrdinalIgnoreCase) ? 1
            : language.StartsWith("es", StringComparison.OrdinalIgnoreCase) ? 2 : 0;
        string[][] choices = label.Trim().ToLowerInvariant() switch
        {
            "vehicle models" => [["Street motorcycles", "Straßenmotorräder", "Motocicletas de carretera"],
                ["Family cars", "Familienautos", "Coches familiares"], ["Delivery vans", "Lieferwagen", "Furgonetas de reparto"]],
            "vehicle parts" => [["Engines", "Motoren", "Motores"], ["Transmissions", "Getriebe", "Transmisiones"],
                ["Vehicle electronics", "Fahrzeugelektronik", "Electrónica del automóvil"]],
            "machine parts" => [["Electric motors", "Elektromotoren", "Motores eléctricos"],
                ["Hydraulic systems", "Hydrauliksysteme", "Sistemas hidráulicos"], ["Industrial sensors", "Industriesensoren", "Sensores industriales"]],
            "practical mechanics" => [["Engine repair", "Motorreparatur", "Reparación de motores"],
                ["Welding", "Schweißen", "Soldadura"], ["Electrical repairs", "Elektroreparaturen", "Reparaciones eléctricas"]],
            "hobby" => [["Photography", "Fotografie", "Fotografía"], ["Cooking", "Kochen", "Cocina"],
                ["Music", "Musik", "Música"]],
            "sports" or "chosen sport" => [["Football", "Fußball", "Fútbol"], ["Basketball", "Basketball", "Baloncesto"],
                ["Boxing", "Boxen", "Boxeo"]],
            "job" or "profession" => [["Mechanic", "Mechaniker", "Mecánico"], ["Courier", "Kurier", "Mensajero"],
                ["Cook", "Koch", "Cocinero"]],
            "major" => [["Engineering", "Ingenieurwesen", "Ingeniería"], ["Medicine", "Medizin", "Medicina"],
                ["History", "Geschichte", "Historia"]],
            "matrix related" or "matrix-related" => [["Online communities", "Online-Gemeinschaften", "Comunidades en línea"],
                ["Matrix games", "Matrixspiele", "Juegos de la Matriz"], ["Data havens", "Datenhäfen", "Refugios de datos"]],
            _ => []
        };
        return choices.Select(choice => choice[locale]).ToArray();
    }

    // Only render confirmation for the selected metatype-filtered Core preview.
    private void AddConfirmation(VerticalStackLayout body, int generation)
    {
        if (_state.SelectedChoiceId is { } selectedChoiceId
            && _state.PendingPreviewDigest is { } previewDigest)
        {
            Label preview = NativeTheme.Body(
                _copy["Origin.StoryChoiceReview"] + "\n" + _copy["Origin.AutomaticStoryNotice"],
                NativeTheme.Ink);
            preview.AutomationId = "origin-life-preview";
            body.Insert(2, preview);
            var refinement = BuildChapterRefinement(generation, previewDigest);
            if (refinement is not null) body.Insert(3, refinement);
            Button confirm = NativeTheme.PrimaryButton(_copy["Origin.Confirm"]);
            confirm.AutomationId = "origin-life-confirm";
            confirm.IsEnabled = CanConfirmReviewed;
            var progress = new ActivityIndicator
            {
                AutomationId = "origin-life-saving", IsVisible = false,
                WidthRequest = 24, HeightRequest = 24,
                HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center
            };
            // Reserve space so showing feedback does not move the tapped action.
            var confirmationRow = new Grid
            {
                HeightRequest = confirm.HeightRequest, ColumnSpacing = 10,
                ColumnDefinitions = { new(GridLength.Star), new(new GridLength(32)) }
            };
            confirmationRow.Add(confirm, 0);
            confirmationRow.Add(progress, 1);
            confirm.Clicked += async (_, _) =>
            {
                if (_actionInFlight || generation != _renderGeneration || !CanConfirmReviewed)
                    return;
                _actionInFlight = true;
                confirm.IsEnabled = false;
                body.IsEnabled = false;
                confirm.Text = _copy["Origin.SavingDecision"];
                progress.IsVisible = progress.IsRunning = true;
                try
                {
                    if (IsOpeningDecision && _openingDetails is { } expected
                        && _storyProfile != (expected.StoryProfile ?? new OriginStoryProfile()))
                    {
                        OriginBookReadingState? saved = null;
                        try
                        {
                            if (_storyProfile.IsValid && _saveOpeningDetails is not null)
                                saved = await _saveOpeningDetails(expected, _storyProfile.IsEmpty ? null : _storyProfile,
                                    () => generation == _renderGeneration);
                        }
                        catch (Exception error) when (error is IOException or InvalidOperationException or OperationCanceledException
                            or UnauthorizedAccessException or System.Text.Json.JsonException) { }
                        if (generation != _renderGeneration) return;
                        if (saved is null)
                        {
                            await DisplayAlertAsync(_copy["Origin.PageTitle"], _copy["Origin.SetupSaveFailed"], _copy["Common.Ok"]);
                            return;
                        }
                        _openingDetails = saved;
                    }
                    // Persist narrative wishes before mechanics commit. The
                    // runtime binds them to Core's accepted chapter receipt
                    // before retiring the recoverable confirmation checkpoint.
                    if (_storyCheckpoint is { } story && _openingDetails is { } reading
                        && (_chapterBrief is { IsEmpty: false } || reading.PendingRefinement is not null))
                    {
                        var brief = refinement is null || _chapterBrief?.IsEmpty != false ? null : _chapterBrief;
                        OriginBookReadingState? saved = null;
                        if ((brief is null || brief.IsValid) && _saveChapterRefinement is not null)
                            saved = await _saveChapterRefinement(reading, story, brief,
                                () => generation == _renderGeneration);
                        if (generation != _renderGeneration) return;
                        if (saved is null)
                        {
                            await DisplayAlertAsync(_copy["Origin.PageTitle"], _copy["Origin.RefineSaveFailed"], _copy["Common.Ok"]);
                            return;
                        }
                        _openingDetails = saved;
                    }
                    var confirmed = await _confirmChoice(selectedChoiceId, previewDigest);
                    if (generation != _renderGeneration || confirmed?.IsSuccess != true)
                        return;
                    if (confirmed.Completed)
                    {
                        // The terminal chapter still belongs before completion.
                        // Pop this decision first, then present its full reader.
                        await Navigation.PopAsync();
                        if (_openBook is not null) await _openBook();
                    }
                    else if (TryAdoptConfirmed(confirmed))
                    {
                        if (await RefreshStoryReadinessAsync()) await LeadToUnreadStoryAsync();
        if (_refreshStorySuggestions is { } refresh) await refresh();
                    }
                }
                catch (Exception error) when (error is IOException or InvalidOperationException
                    or OperationCanceledException or UnauthorizedAccessException or System.Text.Json.JsonException)
                {
                    if (generation == _renderGeneration)
                        await DisplayAlertAsync(_copy["Origin.PageTitle"], _copy["Origin.RefineSaveFailed"], _copy["Common.Ok"]);
                }
                finally
                {
                    _actionInFlight = false;
                    progress.IsRunning = progress.IsVisible = false;
                    body.IsEnabled = true;
                    confirm.Text = _copy["Origin.Confirm"];
                    confirm.IsEnabled = generation == _renderGeneration && CanConfirmReviewed;
                }
            };
            body.Insert(refinement is null ? 3 : 4, confirmationRow);
        }

    }

    private View? BuildChapterRefinement(int generation, string previewDigest)
    {
        if (IsOpeningDecision || _openingDetails is null || _saveChapterRefinement is null
            || _storyCheckpoint?.PendingPreview is not { EffectReview: not null } preview
            || _state.Choices.SingleOrDefault(c => c.IsSelected) is not { } choice || IsSelectionFinish(choice))
            return null;
        if (_refinementPreview != previewDigest)
        {
            _refinementPreview = previewDigest;
            _refinementExpanded = false;
            _chapterBrief = _openingDetails.PendingRefinement is { } pending
                && pending.PreviewDigest == previewDigest && pending.ChoiceId == choice.ChoiceId
                && pending.TurnSeedDigest == _state.BoundTurnSeedDigest
                ? pending.Brief : new(RunnerSessionCoordinator.ChapterRefinementModule(preview.SelectedChoice.Label));
        }
        var brief = _chapterBrief!;
        var container = new VerticalStackLayout { Spacing = 8 };
        var section = new VerticalStackLayout { Spacing = 8, IsVisible = _refinementExpanded,
            AutomationId = "origin-chapter-refinement" };
        var toggle = NativeTheme.SecondaryButton(_copy[_refinementExpanded ? "Origin.RefineCollapse" : "Origin.RefineExpand"]);
        toggle.AutomationId = "origin-chapter-refine";
        bool Current() => generation == _renderGeneration && !_actionInFlight && _refinementPreview == previewDigest;
        toggle.Clicked += (_, _) =>
        {
            if (!Current()) return;
            section.IsVisible = _refinementExpanded = !_refinementExpanded;
            toggle.Text = _copy[_refinementExpanded ? "Origin.RefineCollapse" : "Origin.RefineExpand"];
        };
        container.Add(toggle);
        section.Add(NativeTheme.Body(_copy["Origin.RefineDetail"], NativeTheme.Muted));
        void Question(string id, string key, string? value, string[] options, Action<string?> changed)
        {
            string question = _copy.Format(key, brief.Module);
            section.Add(NativeTheme.Body(question));
            var picker = NativeTheme.WithColors(new Picker { Title = question, TextColor = NativeTheme.Ink,
                TitleColor = NativeTheme.Muted, BackgroundColor = NativeTheme.Paper,
                AutomationId = "origin-chapter-" + id + "-suggestions" }, global::Microsoft.Maui.Controls.Picker.TextColorProperty, global::Microsoft.Maui.Controls.Picker.TitleColorProperty, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty);
            picker.Items.Add(_copy["Origin.SetupUnspecified"]);
            foreach (string option in options) picker.Items.Add(_copy["Origin.RefineAnswer." + option]);
            picker.Items.Add(_copy["Origin.SetupCustom"]);
            int custom = picker.Items.Count - 1;
            int selected = value is null ? 0 : picker.Items.IndexOf(value);
            picker.SelectedIndex = selected >= 0 ? selected : custom;
            var entry = NativeTheme.WithColors(new Entry { Text = value, MaxLength = 256, TextColor = NativeTheme.Ink,
                BackgroundColor = NativeTheme.Paper, Placeholder = _copy["Origin.SetupCustom"],
                AutomationId = "origin-chapter-" + id, IsVisible = picker.SelectedIndex == custom }, global::Microsoft.Maui.Controls.Entry.TextColorProperty, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty);
            string? Text() => string.IsNullOrWhiteSpace(entry.Text) ? null : entry.Text.Trim();
            entry.TextChanged += (_, _) => { if (Current() && picker.SelectedIndex == custom) changed(Text()); };
            picker.SelectedIndexChanged += (_, _) =>
            {
                if (!Current()) return;
                entry.IsVisible = picker.SelectedIndex == custom;
                changed(entry.IsVisible ? Text() : picker.SelectedIndex > 0 ? picker.Items[picker.SelectedIndex] : null);
            };
            section.Add(picker);
            section.Add(entry);
        }
        // Narrative turn IDs need not equal the creation-wizard stage IDs.
        // Core's journey order supplies the shared, typed stage authority.
        string[] motives = _state.StageOrder switch {
            LifeModuleJourneyStageOrders.FormativeYears => ["curiosity", "family", "belong"],
            LifeModuleJourneyStageOrders.TeenYears => ["belong", "independence", "expectations"],
            LifeModuleJourneyStageOrders.FurtherEducation => ["ambition", "escape", "expectations"],
            _ => ["belong", "escape", "expectations"] };
        string[] people = _state.StageOrder == LifeModuleJourneyStageOrders.FormativeYears
            ? ["family", "friend", "mentor"] : ["friend", "mentor", "rival"];
        string[] turns = _state.StageOrder == LifeModuleJourneyStageOrders.FurtherEducation
            ? ["letter", "loyalty", "discovery"] : ["loyalty", "new-start", "discovery"];
        Question("motivation", "Origin.RefineMotivation", brief.Motivation, motives,
            value => _chapterBrief = _chapterBrief! with { Motivation = value });
        Question("relationship", "Origin.RefineRelationship", brief.Relationship, people,
            value => _chapterBrief = _chapterBrief! with { Relationship = value });
        Question("turning-point", "Origin.RefineTurningPoint", brief.TurningPoint, turns,
            value => _chapterBrief = _chapterBrief! with { TurningPoint = value });
        container.Add(section);
        return container;
    }

    private bool CanConfirmReviewed => _state.CanConfirm && _storyCheckpoint?.PendingPreview?.EffectReview is not null;

    // Both operands are exact Core projections from the same display authority.
    // This only hides unaffordable rows; prepare/confirm still enforce all rules.
    private bool IsAffordable(OriginDossierLifeModuleChoiceState choice)
        => choice.KarmaCost >= 0 && choice.KarmaCost <= _budget.Remaining;

    private static OriginDossierLifeModuleEffectState? MetatypeEffect(OriginDossierLifeModuleChoiceState choice)
        => choice.Effects.SingleOrDefault(effect => effect.Domain == "metatype-choice");

    private static OriginDossierLifeModuleEffectState? MetavariantEffect(OriginDossierLifeModuleChoiceState choice)
        => choice.Effects.SingleOrDefault(effect => effect.Domain == "metavariant-choice");

    private static bool MatchesMetatype(OriginDossierLifeModuleChoiceState choice, string? parentId, string? variantId)
    {
        if (parentId is null || MetatypeEffect(choice)?.TargetId != parentId) return false;
        var variant = MetavariantEffect(choice);
        return variant is null ? variantId is null
            : variant.TargetId == variantId && variant.ParentOptionId == parentId;
    }

    private void ClearMetatypeAnswers()
    {
        // A dismissed review may still exist in the saved checkpoint. Require a
        // fresh explicit preview before showing its answers or confirmation again.
        _metatypeReviewDismissed = true;
        _editingChoiceId = null;
        _answers.Clear();
        _explicitCityAnswers.Clear();
        _explicitLanguageAnswers.Clear();
        _reusableLanguagePickerIds.Clear();
    }

    // Core determines whether finishing is available. Only promote an already
    // admitted typed action; never infer permission from stage, cost or label.
    private static bool IsSelectionFinish(OriginDossierLifeModuleChoiceState choice)
        => choice.Effects.Any(effect => effect.Domain == "creation-stage"
            && effect.TargetId == CharacterCreationLifeModuleStageIds.SelectionFinished
            && effect.AfterValue == "true");

    private bool TryAdoptPrepared(OriginDossierLifeModulePhoneResult prepared)
    {
        if (!TryReadDisplayAuthority(
                prepared,
                out OriginDossierLifeModuleDecisionState state,
                out CharacterCreationBudgetState budget)
            || !string.Equals(state.WorkspaceId, _state.WorkspaceId, StringComparison.Ordinal)
            || state.WorkspaceRevision != _state.WorkspaceRevision
            || state.OwnerId != _state.OwnerId || state.Locale != _state.Locale
            || state.TurnSequence != _state.TurnSequence || state.BoundTurnSeedDigest != _state.BoundTurnSeedDigest
            || !string.Equals(
                prepared.FoundationSnapshotDigest,
                _foundationSnapshotDigest,
                StringComparison.Ordinal)
            || !string.Equals(prepared.BoundContentDigest, _boundContentDigest, StringComparison.Ordinal)
            || !string.Equals(prepared.BoundSourceDigest, _boundSourceDigest, StringComparison.Ordinal)
            || !string.Equals(
                prepared.BoundMechanicsSnapshotDigest,
                _boundMechanicsSnapshotDigest,
                StringComparison.Ordinal)
            || budget.Total != _budget.Total
            || budget.Used != _budget.Used
            || budget.Remaining != _budget.Remaining
            || !string.Equals(budget.Unit, _budget.Unit, StringComparison.Ordinal))
        {
            return false;
        }

        _state = state;
        _budget = budget;
        _storyCheckpoint = prepared.StoryCheckpoint;
        _metatypeReviewDismissed = false;
        return true;
    }

    private bool TryAdoptConfirmed(OriginDossierLifeModulePhoneResult confirmed)
    {
        if (!TryReadDisplayAuthority(confirmed, out var state, out var budget)
            || confirmed.StoryCheckpoint is not { } checkpoint
            || state.WorkspaceId != _state.WorkspaceId || state.OwnerId != _state.OwnerId
            || state.Locale != _state.Locale || state.WorkspaceRevision != _state.WorkspaceRevision + 1
            || state.TurnSequence != _state.TurnSequence + 1 || state.StageOrder < _state.StageOrder
            || state.CanConfirm || checkpoint.PendingPreview is not null
            || checkpoint.Projection.CurrentTurn.PreviousTurnDigest != _state.BoundTurnSeedDigest
            || confirmed.BoundSourceDigest != _boundSourceDigest
            || budget.Total != _budget.Total || budget.Unit != _budget.Unit)
            return false;

        _state = state;
        _budget = budget;
        _storyCheckpoint = checkpoint;
        _foundationSnapshotDigest = confirmed.FoundationSnapshotDigest!;
        _boundContentDigest = confirmed.BoundContentDigest!;
        _boundSourceDigest = confirmed.BoundSourceDigest!;
        _boundMechanicsSnapshotDigest = confirmed.BoundMechanicsSnapshotDigest!;
        _selectedMetatypeOptionId = null;
        _selectedMetavariantOptionId = null;
        _choosingMetatype = true;
        _choosingMetavariant = false;
        _metatypeReviewDismissed = false;
        _editingChoiceId = null;
        _refinementPreview = null;
        _chapterBrief = null;
        _refinementExpanded = false;
        _answers.Clear();
        _explicitCityAnswers.Clear();
        _explicitLanguageAnswers.Clear();
        _reusableLanguagePickerIds.Clear();
        return true;
    }

    private static bool TryReadDisplayAuthority(
        OriginDossierLifeModulePhoneResult result,
        out OriginDossierLifeModuleDecisionState state,
        out CharacterCreationBudgetState budget)
    {
        state = result.State!;
        budget = result.LifeModuleBudget!;
        return result.IsSuccess
               && result.State is not null
               && result.LifeModuleBudget is not null
               && string.Equals(
                   result.LifeModuleBudget.BudgetId,
                   CharacterCreationBudgetIds.LifeModules,
                   StringComparison.Ordinal)
               && result.LifeModuleBudget.IsExact
               && result.LifeModuleBudget.Blockers.Count == 0
               && !string.IsNullOrWhiteSpace(result.LifeModuleBudget.Unit)
               && !string.IsNullOrWhiteSpace(result.FoundationSnapshotDigest)
               && !string.IsNullOrWhiteSpace(result.BoundContentDigest)
               && !string.IsNullOrWhiteSpace(result.BoundSourceDigest)
               && !string.IsNullOrWhiteSpace(result.BoundMechanicsSnapshotDigest);
    }
}
