using System.Globalization;
using Chummer.Contracts.Characters;
using Chummer.Contracts.LifeModules;

namespace Chummer.Android.Native;

internal enum LifeCompletionStep { Overview, Qualities, Talent, Attributes, Skills, Skill, Group, Resources, Gear, Lifestyles, Contacts, Contact, Magic, MagicCatalog, Review }

/// <summary>Life Modules input pages. All grants, costs, limits and the final write belong to Core.</summary>
internal sealed partial class LifeModuleCompletionPage : NativePageBase
{
    private readonly LifeModuleCompletionSession _session;
    private readonly LifeCompletionStep _step;
    private readonly string? _id, _kind, _instanceId;
    private readonly Func<Task>? _openBook;
    private readonly VerticalStackLayout _body = new() { Padding = new Thickness(20, 18, 20, 40), Spacing = 14 };
    private long _render;
    private string _search = "";
    private int _page;
    private Label? _pending;
    private bool _unreadStory;
    private const int PageSize = 20;
    private CharacterCreationFoundationFinalizationPreviewRequest Input => _session.Input!;
    private CharacterCreationFoundationFinalizationPreview? Quote => _session.Preview;

    internal LifeModuleCompletionPage(RunnerSessionCoordinator coordinator, Func<Task>? openBook = null,
        LifeModuleCompletionDraftStore? store = null)
        : this(coordinator, new LifeModuleCompletionSession(coordinator, store), LifeCompletionStep.Overview, openBook) { }

    private LifeModuleCompletionPage(RunnerSessionCoordinator coordinator, LifeModuleCompletionSession session,
        LifeCompletionStep step, Func<Task>? openBook, string? id = null, string? kind = null,
        string? instanceId = null) : base(coordinator)
    {
        _session = session; _step = step; _openBook = openBook; _id = id; _kind = kind; _instanceId = instanceId;
        Title = Caption(step); AutomationId = "life-completion-" + step.ToString().ToLowerInvariant();
        Content = new ScrollView { Content = _body };
    }

    private static string Caption(LifeCompletionStep step) => step switch
    {
        LifeCompletionStep.Qualities => CreationKarmaCopy.Qualities,
        LifeCompletionStep.Talent => CreationKarmaCopy.Talent,
        LifeCompletionStep.Attributes => CreationKarmaCopy.Attributes,
        LifeCompletionStep.Skills or LifeCompletionStep.Skill => CreationKarmaCopy.Skills,
        LifeCompletionStep.Group => CreationKarmaCopy.Groups,
        LifeCompletionStep.Resources => CreationKarmaCopy.Resources,
        LifeCompletionStep.Gear => CreationKarmaCopy.Gear,
        LifeCompletionStep.Lifestyles => CreationKarmaCopy.Lifestyles,
        LifeCompletionStep.Contacts or LifeCompletionStep.Contact => CreationKarmaCopy.Contacts,
        LifeCompletionStep.Magic or LifeCompletionStep.MagicCatalog => CreationKarmaCopy.Magic,
        LifeCompletionStep.Review => CreationKarmaCopy.Review,
        _ => LifeCopy("Title", "Complete Life Modules")
    };

    private static string LifeCopy(string key, string fallback) => CreationAllocationStrings.Get("LifeCompletion." + key, fallback);
    protected override void OnAppearing()
    {
        _body.IsEnabled = false;
        _body.Clear();
        _body.Add(new ActivityIndicator { IsRunning = true });
        _body.Add(NativeTheme.Body(CreationKarmaCopy.Loading));
        base.OnAppearing();
    }
    protected override void OnDisappearing() { _render++; _body.IsEnabled = false; base.OnDisappearing(); }
    protected override async Task PrepareForAppearanceRefreshAsync(CancellationToken ct)
    {
        long appearance = CaptureAppearanceGeneration();
        _unreadStory = false;
        await _session.OpenAsync(ct, () => IsCurrentAppearanceGeneration(appearance));
        if (!IsCurrentAppearanceGeneration(appearance)) return;
        // A Core-only completion without a book remains usable. An existing
        // Origin timeline must be presented before its grants/allocations.
        if (Coordinator.CanReadRetainedOriginBook())
        {
            _unreadStory = true;
            try
            {
                var loaded = await Coordinator.LoadOriginStoryReadinessAsync(ct,
                    () => IsCurrentAppearanceGeneration(appearance));
                if (IsCurrentAppearanceGeneration(appearance))
                    _unreadStory = loaded.SeedDigest is not null
                        ? !Coordinator.IsOriginStoryReadinessCurrent(loaded) || !loaded.HasReadCurrentStory
                        : !loaded.OpeningNotStarted || !Coordinator.IsOriginStoryReadinessCurrent(loaded);
            }
            catch (Exception error) when (error is IOException or InvalidOperationException
                or OperationCanceledException or UnauthorizedAccessException or System.Text.Json.JsonException) { }
        }
    }
    private bool Current(long render, long appearance) => _render == render && IsCurrentAppearanceGeneration(appearance) && _session.Ready;
    private Task Open(LifeCompletionStep step, string? id = null, string? kind = null, string? instanceId = null)
        => Navigation.PushAsync(new LifeModuleCompletionPage(Coordinator, _session, step, _openBook, id, kind, instanceId));
    private void Change(CharacterCreationFoundationFinalizationPreviewRequest input)
    {
        _session.Change(input);
        if (_pending is not null) _pending.Text = LifeCopy("Pending", "Input changed; not yet checked. The runner is unchanged.");
    }
    private async Task Review()
    {
        long appearance = CaptureAppearanceGeneration();
        _body.IsEnabled = false;
        await _session.ReviewAsync(default, () => IsCurrentAppearanceGeneration(appearance));
    }
    private async Task ChangeReview(CharacterCreationFoundationFinalizationPreviewRequest input) { Change(input); await Review(); }

    private static LifeCompletionStep? NextStep(LifeCompletionStep step) => step switch
    {
        LifeCompletionStep.Qualities => LifeCompletionStep.Talent,
        LifeCompletionStep.Talent => LifeCompletionStep.Attributes,
        LifeCompletionStep.Attributes => LifeCompletionStep.Skills,
        LifeCompletionStep.Skills => LifeCompletionStep.Resources,
        LifeCompletionStep.Resources => LifeCompletionStep.Gear,
        LifeCompletionStep.Gear => LifeCompletionStep.Lifestyles,
        LifeCompletionStep.Lifestyles => LifeCompletionStep.Contacts,
        LifeCompletionStep.Contacts => LifeCompletionStep.Magic,
        LifeCompletionStep.Magic => LifeCompletionStep.Review,
        _ => null
    };

    // Core-issued section results, not client-side rule decisions. Later
    // unanswered sections may block finalization without blocking this step.
    // Explicit final confirmation still requires the complete admitted plan.
    private bool SectionAccepted(CharacterCreationFoundationFinalizationPreview quote) => _step switch
    {
        // The legacy compiler can retain runtime-authority markers even after
        // Core's complete write planner resolves them. Use that admitted plan.
        LifeCompletionStep.Qualities => quote.EffectWriteSummary is not null && quote.MetatypeWriteSummary is not null,
        LifeCompletionStep.Talent => quote.TalentWriteSummary is not null,
        LifeCompletionStep.Attributes => quote.AttributeQuote is { Blockers.Count: 0 },
        LifeCompletionStep.Skills => quote.SkillsQuote is { Blockers.Count: 0 },
        LifeCompletionStep.Resources => quote.ResourcesQuote is { Blockers.Count: 0 },
        LifeCompletionStep.Gear => quote.GearQuote is { Blockers.Count: 0 },
        LifeCompletionStep.Lifestyles => quote.LifestylesQuote is { Blockers.Count: 0 },
        LifeCompletionStep.Contacts => quote.ContactsQuote is { Blockers.Count: 0 },
        LifeCompletionStep.Magic => quote.MagicQuote is { Blockers.Count: 0 },
        _ => false
    };

    private Button? _continueAction;
    private void ContinueButton(string id, Func<Task>? action = null)
    {
        if (NextStep(_step) is not { } next) return;
        _continueAction = Button(CreationAllocationStrings.Format("LifeCompletion.ContinueTo", "Continue: {0}", Caption(next)),
            id, action ?? ContinueStep);
    }

    private async Task ContinueStep()
    {
        if (NextStep(_step) is not { } next) return;
        long render = _render, appearance = CaptureAppearanceGeneration();
        var navigation = Navigation;
        var stack = navigation.NavigationStack.ToArray();
        bool OwnsNavigation() => Current(render, appearance) && ReferenceEquals(stack.LastOrDefault(), this)
            && navigation.NavigationStack.SequenceEqual(stack) && navigation.ModalStack.Count == 0;
        if (!OwnsNavigation()) return;
        if (!_session.Reviewed || !_session.Saved)
        {
            _body.IsEnabled = false;
            if (_pending is not null) _pending.Text = CreationKarmaCopy.Loading;
            await _session.ReviewAsync(default, OwnsNavigation);
        }
        if (OwnsNavigation() && _session.Reviewed && _session.Saved && Quote is { } quote && SectionAccepted(quote))
            await Open(next);
    }
    private async Task ReviewInputAndReturn(CharacterCreationFoundationFinalizationPreviewRequest input,
        Func<CharacterCreationFoundationFinalizationPreview, bool> acceptsSelection)
    {
        long render = _render, appearance = CaptureAppearanceGeneration();
        var navigation = Navigation;
        var stack = navigation.NavigationStack.ToArray();
        bool OwnsNavigation() => Current(render, appearance) && ReferenceEquals(stack.LastOrDefault(), this)
            && navigation.NavigationStack.SequenceEqual(stack) && navigation.ModalStack.Count == 0;
        if (!OwnsNavigation()) return;
        Change(input);
        _body.IsEnabled = false;
        if (_pending is not null) _pending.Text = CreationKarmaCopy.Loading;
        await _session.ReviewAsync(default, OwnsNavigation);
        // Ready only describes the runner snapshot. Returning also needs the
        // exact saved-input review, its section's Core result and this page's
        // unchanged appearance/stack. Other unfinished sections are not a reason
        // to require finalization or to dismiss a rejected editor.
        if (OwnsNavigation() && _session.Reviewed && _session.Saved
            && Quote is { } reviewed && acceptsSelection(reviewed))
            await navigation.PopAsync();
    }

    private static bool AcceptsSkillInputs(CharacterCreationFoundationFinalizationPreview preview)
        => preview.SkillsQuote is { } skills && skills.Blockers.All(reason => reason == CharacterCreationSkillsBlockers.NativeLanguageRequired);
    private void Body(string text, string? id = null)
    { var label = NativeTheme.Body(text); label.AutomationId = id; _body.Add(label); }
    private Button Button(string text, string id, Func<Task> action, bool enabled = true, bool multiline = false)
    {
        long render = _render, appearance = CaptureAppearanceGeneration();
        var button = NativeTheme.SecondaryButton(text); button.AutomationId = id; button.IsEnabled = enabled;
        if (multiline)
        {
            button.LineBreakMode = LineBreakMode.WordWrap;
            button.MinimumHeightRequest = button.HeightRequest;
            button.HeightRequest = -1;
        }
        button.Clicked += async (_, _) => await RunAsync(async () =>
        { await Task.Yield(); if (enabled && Current(render, appearance)) await action(); });
        _body.Add(button);
        return button;
    }
    private void Number(string title, string id, int value, int maximum, Action<int> changed)
    {
        long render = _render, appearance = CaptureAppearanceGeneration();
        var label = NativeTheme.Body(CreationKarmaCopy.Levels(title, value));
        var input = new Stepper { Minimum = 0, Maximum = Math.Max(1, Math.Max(value, maximum)),
            Increment = 1, Value = value, AutomationId = id, IsEnabled = maximum > 0 || value > 0 };
        input.ValueChanged += (_, e) =>
        { if (!Current(render, appearance) || !input.IsEnabled) return; changed(checked((int)e.NewValue)); label.Text = CreationKarmaCopy.Levels(title, (int)e.NewValue); };
        _body.Add(label); _body.Add(input);
    }
    private Entry Text(string title, string id, string value, Action<string>? changed = null, bool numeric = false)
    {
        Body(title);
        long render = _render, appearance = CaptureAppearanceGeneration();
        var input = NativeTheme.TextField(id, value);
        input.Keyboard = numeric ? Keyboard.Numeric : Keyboard.Default;
        SemanticProperties.SetDescription(input, title);
        input.TextChanged += (_, e) => { if (Current(render, appearance)) changed?.Invoke(e.NewTextValue ?? ""); };
        _body.Add(input); return input;
    }
    private void Flag(string title, string id, bool value, Action<bool> changed)
    {
        Body(title);
        long render = _render, appearance = CaptureAppearanceGeneration();
        var input = new Switch { IsToggled = value, AutomationId = id };
        SemanticProperties.SetDescription(input, title);
        input.Toggled += (_, e) => { if (Current(render, appearance)) changed(e.Value); };
        _body.Add(input);
    }
    private void Search()
    {
        long render = _render, appearance = CaptureAppearanceGeneration();
        var input = NativeTheme.WithColors(new SearchBar { Text = _search, Placeholder = CreationKarmaCopy.Search, AutomationId = "life-search",
            BackgroundColor = NativeTheme.Surface, TextColor = NativeTheme.Text, PlaceholderColor = NativeTheme.Muted }, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty, global::Microsoft.Maui.Controls.SearchBar.TextColorProperty, global::Microsoft.Maui.Controls.SearchBar.PlaceholderColorProperty);
        SemanticProperties.SetDescription(input, CreationKarmaCopy.Search);
        input.TextChanged += (_, e) => { if (Current(render, appearance)) _search = e.NewTextValue ?? ""; };
        _body.Add(input);
        Button(CreationKarmaCopy.Search, "life-search-go", () => { _page = 0; return Task.CompletedTask; });
    }
    private IEnumerable<T> Page<T>(IEnumerable<T> rows)
    {
        var all = rows.ToArray(); _page = Math.Min(_page, Math.Max(0, (all.Length - 1) / PageSize));
        Button(CreationKarmaCopy.Previous, "life-previous", () => { _page--; return Task.CompletedTask; }, _page > 0);
        Button(CreationKarmaCopy.Next, "life-next", () => { _page++; return Task.CompletedTask; }, (_page + 1) * PageSize < all.Length);
        return all.Skip(_page * PageSize).Take(PageSize);
    }

    protected override void Refresh()
    {
        _render++; _body.Clear(); _continueAction = null; _body.IsEnabled = _session.FrameCurrent;
        _body.Add(NativeTheme.Title(Title));
        if (!_session.FrameCurrent) { Body(CreationKarmaCopy.Stale); return; }
        if (_session.Receipt is { } receipt)
        {
            Body(Coordinator.IsLifeModuleCompletionReceiptCurrent(receipt) ? CreationKarmaCopy.CareerReady : CreationKarmaCopy.CareerReopen,
                "life-completion-saved");
            long render = _render, appearance = CaptureAppearanceGeneration();
            var done = NativeTheme.PrimaryButton(CreationKarmaCopy.OpenCareer);
            done.AutomationId = "life-completion-open-career";
            done.IsEnabled = Coordinator.IsLifeModuleCompletionReceiptCurrent(receipt);
            done.Clicked += async (_, _) => await RunAsync(async () =>
            {
                if (render == _render && IsCurrentAppearanceGeneration(appearance)
                    && Coordinator.IsLifeModuleCompletionReceiptCurrent(receipt)) await Navigation.PopToRootAsync();
            });
            _body.Add(done);
            return;
        }
        if (!_session.Ready)
        {
            Body(CreationKarmaCopy.Stale); foreach (string reason in _session.Blockers) Body(reason);
            if (_session.CanDiscardInputDraft)
            {
                long render = _render, appearance = CaptureAppearanceGeneration();
                var reset = NativeTheme.SecondaryButton(LifeCopy("DiscardInputs", "Discard these input choices and start again. Confirmed modules and chapters are kept."));
                reset.AutomationId = "life-discard-inputs";
                reset.Clicked += async (_, _) => await RunAsync(async () =>
                {
                    if (render == _render && IsCurrentAppearanceGeneration(appearance))
                        await _session.DiscardInputDraftAsync(default, () => IsCurrentAppearanceGeneration(appearance));
                });
                _body.Add(reset);
            }
            return;
        }
        if (_unreadStory)
        {
            Body(AndroidSurfaceStrings.Resolve()["Origin.MechanicsAfterReading"], "life-completion-story-first");
            if (_openBook is not null) Button(LifeCopy("Book", "Read your book"), "life-open-book", _openBook);
            return;
        }
        if (NativeTheme.TechnicalDetailsEnabled) Body(CreationKarmaCopy.Binding(_session.State!.Binding.ContentRevision, _session.State.Binding.SavedRevision), "life-completion-binding");
        _pending = NativeTheme.Body(_session.Saved ? LifeCopy("Saved", "Input draft saved. The runner changes only after final confirmation.")
            : LifeCopy("Pending", "Input changed; not yet checked. The runner is unchanged."));
        _pending.AutomationId = "life-completion-input-status"; _body.Add(_pending);
        switch (_step)
        {
            case LifeCompletionStep.Overview: Overview(); break;
            case LifeCompletionStep.Qualities: Qualities(); break;
            case LifeCompletionStep.Talent: Talents(); break;
            case LifeCompletionStep.Attributes: Attributes(); break;
            case LifeCompletionStep.Skills: Skills(); break;
            case LifeCompletionStep.Skill: Skill(); break;
            case LifeCompletionStep.Group: Group(); break;
            case LifeCompletionStep.Resources: ResourceInputs(); break;
            case LifeCompletionStep.Gear: Gear(); break;
            case LifeCompletionStep.Lifestyles: Lifestyles(); break;
            case LifeCompletionStep.Contacts: Contacts(); break;
            case LifeCompletionStep.Contact: Contact(); break;
            case LifeCompletionStep.Magic: Magic(); break;
            case LifeCompletionStep.MagicCatalog: MagicCatalog(); break;
            case LifeCompletionStep.Review: CompletionReview(); break;
        }
        // Keep rejected-input guidance beside the action just used, not below
        // the remove action where the bottom navigation can hide it.
        var inputSubmit = _continueAction ?? _body.Children.OfType<Button>().FirstOrDefault(button =>
            button.AutomationId is "life-use-contact" or "life-use-skill");
        int blockerIndex = inputSubmit is null ? _body.Count : _body.Children.IndexOf(inputSubmit);
        foreach (string reason in _session.Blockers.Distinct())
        {
            var blocker = NativeTheme.Body(CreationKarmaCopy.Blocker(reason));
            blocker.AutomationId = "life-blocker-" + reason;
            _body.Insert(blockerIndex++, blocker);
        }
    }

    private void Overview()
    {
        Body(LifeCopy("Help", "Review your module grants and choose additional allocations. Saved chapters stay attached. Costs and Career readiness are checked before confirmation."));
        if (_openBook is not null) Button(LifeCopy("Book", "Read your book"), "life-open-book", _openBook);
        foreach (var (step, available) in new[]
        {
            (LifeCompletionStep.Qualities, Quote?.ModuleSequence is not null),
            (LifeCompletionStep.Talent, Quote?.TalentCatalog is not null),
            (LifeCompletionStep.Attributes, Input.TalentSelection is not null),
            (LifeCompletionStep.Skills, Quote?.SkillsCatalog is not null),
            (LifeCompletionStep.Resources, Quote?.ResourcesPolicy is not null),
            (LifeCompletionStep.Gear, Quote?.GearAuthority is not null),
            (LifeCompletionStep.Lifestyles, Quote?.LifestylesAuthority is not null),
            (LifeCompletionStep.Contacts, Quote?.ContactsPolicy is not null),
            (LifeCompletionStep.Magic, Quote?.MagicCatalog is not null),
            (LifeCompletionStep.Review, true)
        }) Button(Caption(step), "life-open-" + step.ToString().ToLowerInvariant(), () => Open(step), available);
    }

    private void Qualities()
    {
        foreach (var row in Quote?.ModuleSequence?.QualityLevels ?? [])
        {
            Body(row.Group + " · " + row.Level.ToString(CultureInfo.CurrentCulture));
            if (row.InstancePrompt is not { } prompt) continue;
            QualityInput(prompt, row.InstanceValue);
        }
        foreach (var row in Quote?.ModuleSequence?.DependentQualityInstances ?? [])
            QualityInput(row.InstancePrompt, row.InstanceValue);
        ContinueButton("life-review-qualities");

        void QualityInput(LifeModuleFollowUpPromptDto prompt, string? currentValue)
        {
            string selected = Input.QualityInstanceValues?.GetValueOrDefault(prompt.PromptId) ?? currentValue ?? "";
            if (prompt.Options.Count == 0)
                Text(prompt.Label, "life-quality-" + prompt.PromptId, selected, value => Set(value));
            else foreach (var option in prompt.Options)
                Button(option.Label, "life-quality-option-" + option.OptionId,
                    () => { Set(option.SourceValue); return Review(); }, option.IsEnabled);
            void Set(string value)
            {
                var answers = (Input.QualityInstanceValues ?? new Dictionary<string, string>()).ToDictionary(p => p.Key, p => p.Value);
                answers[prompt.PromptId] = value; Change(Input with { QualityInstanceValues = answers });
            }
        }
    }

    private void Talents()
    {
        foreach (var talent in Quote?.TalentCatalog?.Options ?? [])
        {
            Body(CreationKarmaCopy.Cost(talent.Name, talent.KarmaCost));
            foreach (string reason in talent.Blockers) Body(CreationKarmaCopy.Blocker(reason));
            Button(talent.Name, "life-talent-" + talent.OptionId,
                () => ChangeReview(Input with { TalentSelection = new(talent.OptionId) }), talent.IsEnabled && talent.Blockers.Count == 0);
        }
        if (Input.TalentSelection is { } selected && Quote?.TalentCatalog?.SkillUnlockChoices.TryGetValue(selected.OptionId, out var unlocks) == true)
            foreach (string unlock in unlocks)
                Button(unlock, "life-talent-unlock-" + unlock, () => ChangeReview(Input with { TalentSelection = selected with { SkillUnlock = unlock } }));
        if (Input.TalentSelection is not { } selection
            || Quote?.TalentCatalog?.Options.SingleOrDefault(row => row.OptionId == selection.OptionId)?.Restrictions is not { } restrictions)
        { ContinueButton("life-continue-talent"); return; }

        Body(LifeCopy("TalentRestrictionsHelp", "Choose both categories for this talent, then continue. Nothing is chosen automatically."));
        var spells = restrictions.SpellCategories.ToArray();
        var spirits = restrictions.SpiritCategories.ToArray();
        Category(LifeCopy("SpellCategory", "Spell category"), "life-talent-spell-category",
            spells.Select(row => row.Label).ToArray(), Array.FindIndex(spells, row => row.Value == selection.Restrictions?.SpellCategory),
            index => Set(spells[index].Value, null));
        Category(LifeCopy("SpiritCategory", "Spirit category"), "life-talent-spirit-category",
            spirits.Select(row => row.Label).ToArray(), Array.FindIndex(spirits, row => row.SourceId == selection.Restrictions?.SpiritSourceId),
            index => Set(null, spirits[index].SourceId));
        ContinueButton("life-review-talent");

        void Set(string? spell, string? spirit)
        {
            if (Input.TalentSelection is not { } current || current.OptionId != selection.OptionId) return;
            Change(Input with { TalentSelection = current with { Restrictions = new(
                spell ?? current.Restrictions?.SpellCategory ?? "", spirit ?? current.Restrictions?.SpiritSourceId ?? "") } });
        }
        void Category(string title, string id, string[] labels, int selectedIndex, Action<int> changed)
        {
            Body(title);
            long render = _render, appearance = CaptureAppearanceGeneration();
            var picker = NativeTheme.WithColors(new Picker { Title = title, AutomationId = id, ItemsSource = labels, SelectedIndex = selectedIndex,
                BackgroundColor = NativeTheme.Surface, TextColor = NativeTheme.Text, TitleColor = NativeTheme.Muted }, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty, global::Microsoft.Maui.Controls.Picker.TextColorProperty, global::Microsoft.Maui.Controls.Picker.TitleColorProperty);
            SemanticProperties.SetDescription(picker, title);
            picker.SelectedIndexChanged += (_, _) =>
            {
                if (Current(render, appearance) && picker.SelectedIndex >= 0 && picker.SelectedIndex < labels.Length)
                    changed(picker.SelectedIndex);
            };
            _body.Add(picker);
        }
    }

    private void Attributes()
    {
        if (Input.AttributePurchases is null)
        {
            Button(LifeCopy("ReviewGrants", "Review granted values before adding purchases"), "life-begin-attributes",
                () => ChangeReview(Input with { AttributePurchases = [] })); return;
        }
        foreach (var row in Quote?.AttributeQuote?.Attributes ?? [])
        {
            Body(CreationAllocationStrings.Format("LifeCompletion.AttributeValue", "{0}: {1} · module levels {2} · purchase cost {3} Karma",
                CreationAllocationStrings.AttributeName(row.AttributeId), row.Current, row.AppliedModuleLevels, row.KarmaCost));
            int selected = Input.AttributePurchases.SingleOrDefault(x => x.AttributeId == row.AttributeId)?.KarmaLevels ?? 0;
            Number(CreationKarmaCopy.KarmaLevels, "life-attribute-" + row.AttributeId, selected,
                Math.Max(0, row.Maximum - row.Minimum - row.AppliedModuleLevels), value => Change(Input with
                { AttributePurchases = Input.AttributePurchases.Where(x => x.AttributeId != row.AttributeId)
                    .Concat(value > 0 ? [new CharacterCreationLifeModuleAttributePurchase(row.AttributeId, value)] : []).ToArray() }));
        }
        ContinueButton("life-review-attributes");
    }

    private void Skills()
    {
        if (Input.SkillSelection is null)
        { Button(LifeCopy("ReviewGrants", "Review granted values before adding purchases"), "life-begin-skills", () => ChangeReview(Input with { SkillSelection = new([], []) })); return; }
        if (Quote?.SkillsQuote is not { } quote || Quote.SkillsCatalog is not { } catalog) return;
        Body(CreationKarmaCopy.KnowledgeBudget(quote.KnowledgePointsUsed, quote.KnowledgePointsTotal));
        foreach (var selected in Input.SkillSelection.Skills)
        {
            var source = catalog.ActiveSkills.Concat(catalog.KnowledgeSkills).SingleOrDefault(x => x.SourceSkillId == selected.SourceSkillId && x.Kind == selected.Kind);
            var specialization = source?.Specializations.SingleOrDefault(x => x.OptionId == selected.SpecializationOptionId);
            string name = source?.Name ?? selected.SourceSkillId;
            if (specialization is not null) name += " · " + specialization.Name;
            Button(name, "life-selected-skill-" + selected.Kind + "-" + selected.SourceSkillId + "-" + selected.SpecializationOptionId,
                () => Open(LifeCompletionStep.Skill, selected.SourceSkillId, selected.Kind, selected.SpecializationOptionId), multiline: true);
        }
        ContinueButton("life-continue-skills");
        Search();
        foreach (var row in Page(catalog.ActiveSkills.Concat(catalog.KnowledgeSkills)
                     .Where(x => x.Name.Contains(_search, StringComparison.CurrentCultureIgnoreCase))))
            Button(row.Name, "life-skill-" + row.SourceSkillId, () => Open(LifeCompletionStep.Skill, row.SourceSkillId, row.Kind),
                row.Kind == CharacterCreationSkillKinds.Knowledge || quote.AllowedActiveSkillSourceIds.Contains(row.SourceSkillId));
        foreach (var group in catalog.SkillGroups.Where(x => x.Name.Contains(_search, StringComparison.CurrentCultureIgnoreCase)))
            Button(group.Name, "life-group-" + group.GroupId, () => Open(LifeCompletionStep.Group, group.GroupId),
                quote.AllowedSkillGroupIds.Contains(group.GroupId));
    }

    private void Skill()
    {
        if (Input.SkillSelection is not { } skills || Quote?.SkillsCatalog is not { } catalog || Quote.SkillsQuote is not { } quote) return;
        var source = catalog.ActiveSkills.Concat(catalog.KnowledgeSkills).SingleOrDefault(x => x.SourceSkillId == _id && x.Kind == _kind);
        if (source is null) return;
        Body(source.Name);
        // Exotic weapon variants are separate skills, not interchangeable +2
        // specializations. Choose an exact source identity before editing its
        // levels; catalog and selected-row navigation reach that same instance.
        if (source.IsExotic && _instanceId is null)
        {
            Search();
            foreach (var option in Page(source.Specializations.Where(x => x.Name.Contains(_search, StringComparison.CurrentCultureIgnoreCase))))
                Button(option.Name, "life-specialization-" + option.OptionId,
                    () => Open(LifeCompletionStep.Skill, source.SourceSkillId, source.Kind, option.OptionId), multiline: true);
            return;
        }
        var variant = source.IsExotic ? source.Specializations.SingleOrDefault(x => x.OptionId == _instanceId) : null;
        if (source.IsExotic && variant is null) { Body(CreationKarmaCopy.Stale); return; }
        var original = skills.Skills.SingleOrDefault(x => x.SourceSkillId == _id && x.Kind == _kind
            && (!source.IsExotic || x.SpecializationOptionId == _instanceId));
        var edit = original ?? new CharacterCreationKarmaSkillAllocation(source.SourceSkillId, source.Kind, 0,
            SpecializationOptionId: variant?.OptionId,
            SpecializationPayment: variant is null ? null : CharacterCreationKarmaSpecializationPayments.ExoticIdentity);
        if (variant is not null) Body(variant.Name, "life-exotic-variant-name");
        int maximum = source.Kind == CharacterCreationSkillKinds.Active ? quote.Policy.MaxActiveSkillRatingCreate : quote.Policy.MaxKnowledgeSkillRatingCreate;
        Number(CreationKarmaCopy.KarmaLevels, "life-skill-levels", edit.KarmaLevels, maximum, value => edit = edit with { KarmaLevels = value });
        if (source.Kind == CharacterCreationSkillKinds.Knowledge)
            Number(CreationKarmaCopy.KnowledgeLevels, "life-knowledge-levels", edit.KnowledgePointLevels, maximum, value => edit = edit with { KnowledgePointLevels = value });
        if (source.CanBeNativeLanguage)
            Flag(CreationKarmaCopy.NativeLanguage, "life-native-language", edit.IsNativeLanguage, value => edit = edit with { IsNativeLanguage = value });
        foreach (var option in source.IsExotic ? [] : source.Specializations)
            Button(option.Name, "life-specialization-" + option.OptionId, () =>
            {
                edit = edit with { SpecializationOptionId = option.OptionId,
                    SpecializationPayment = source.IsExotic ? CharacterCreationKarmaSpecializationPayments.ExoticIdentity : CharacterCreationKarmaSpecializationPayments.Karma };
                Change(Input with { SkillSelection = skills with { Skills = skills.Skills.Where(x => x != original).Append(edit).ToArray() } });
                return Review();
            });
        if (!source.IsExotic && edit.SpecializationOptionId is not null)
        {
            if (source.Kind == CharacterCreationSkillKinds.Knowledge)
                Flag(CreationKarmaCopy.KnowledgeLevels, "life-specialization-knowledge", edit.SpecializationPayment == CharacterCreationKarmaSpecializationPayments.KnowledgePoint,
                    value => edit = edit with { SpecializationPayment = value ? CharacterCreationKarmaSpecializationPayments.KnowledgePoint : CharacterCreationKarmaSpecializationPayments.Karma });
            Button(LifeCopy("RemoveSpecialization", "Remove specialization"), "life-remove-specialization", () => ChangeReview(Input with
            { SkillSelection = skills with { Skills = skills.Skills.Where(x => x != original).Append(edit with { SpecializationOptionId = null, SpecializationPayment = null }).ToArray() } }), multiline: true);
        }
        Button(CreationKarmaCopy.UseSelection, "life-use-skill", () => ReviewInputAndReturn(
            Input with { SkillSelection = skills with { Skills = skills.Skills.Where(x => x != original).Append(edit).ToArray() } },
            AcceptsSkillInputs));
        if (original is not null)
            Body(LifeCopy("RemoveSkillHelp", "Only your added choices for this skill are removed. Life Module grants stay."), "life-remove-skill-help");
        Button(LifeCopy("RemoveSkill", "Remove skill choices"), "life-remove-skill", () => ReviewInputAndReturn(
            Input with { SkillSelection = skills with { Skills = skills.Skills.Where(x => x != original).ToArray() } },
            // Removing a saved input may leave other blockers. Show them on the
            // list; only final confirmation can mutate the canonical runner.
            static _ => true), original is not null, multiline: true);
    }

    private void Group()
    {
        if (Input.SkillSelection is not { } skills || Quote?.SkillsQuote is not { } quote
            || Quote.SkillsCatalog?.SkillGroups.SingleOrDefault(x => x.GroupId == _id) is not { } source) return;
        int levels = skills.Groups.SingleOrDefault(x => x.GroupId == source.GroupId)?.KarmaLevels ?? 0;
        Number(source.Name, "life-group-levels", levels, quote.Policy.MaxSkillGroupRatingCreate, value => Change(Input with
        { SkillSelection = Input.SkillSelection! with { Groups = Input.SkillSelection!.Groups.Where(x => x.GroupId != source.GroupId)
            .Concat(value > 0 ? [new CharacterCreationKarmaSkillGroupAllocation(source.GroupId, value)] : []).ToArray() } }));
        Button(LifeCopy("SaveReview", "Save inputs and review"), "life-review-group", Review);
    }

    private void ResourceInputs()
    {
        if (Quote?.ResourcesPolicy is not { } policy) return;
        // The settings ceiling excludes source-bound bonuses such as Born Rich.
        // Only the Core quote supplies the effective limit; Core also validates
        // the first amount, before a spending quote exists.
        if (Quote.ResourcesQuote is { } resources)
            Body(CreationKarmaCopy.ResourceLimit(resources.MaximumKarmaInvestment));
        Body(policy.FundingExpression);
        var amount = Text(CreationKarmaCopy.ResourceInvestment, "life-resource-investment", Input.KarmaResourceInvestment?.ToString(CultureInfo.CurrentCulture) ?? "", numeric: true);
        long render = _render, appearance = CaptureAppearanceGeneration();
        CreationKarmaPage.AddConversionSlider(_body, amount,
            Quote.ResourcesQuote?.MaximumKarmaInvestment ?? policy.MaximumKarmaInvestment,
            () => Current(render, appearance));
        ContinueButton("life-use-resources", async () =>
        {
            if (decimal.TryParse(amount.Text, NumberStyles.AllowDecimalPoint, CultureInfo.CurrentCulture, out decimal value) && value >= 0)
            {
                if (Input.KarmaResourceInvestment != value) Change(Input with { KarmaResourceInvestment = value });
                await ContinueStep();
            }
            else await DisplayAlertAsync(Title, CreationKarmaCopy.InvalidNumber, "OK");
        });
    }

    private void CompletionReview()
    {
        Body(CreationKarmaCopy.CompletionHelp);
        if (Quote?.StartingCashSource is { } cash)
            Body(CreationKarmaCopy.StartingCash(cash.Name, cash.Dice, cash.Multiplier));
        Body(CreationKarmaCopy.DiceTotalHelp, "life-starting-dice-help");
        var dice = Text(CreationKarmaCopy.DiceTotal, "life-starting-dice", Input.StartingNuyenDiceTotal?.ToString(CultureInfo.CurrentCulture) ?? "",
            value => Change(Input with { StartingNuyenDiceTotal = int.TryParse(value, NumberStyles.None, CultureInfo.CurrentCulture, out int total) ? total : null }), numeric: true);
        Button(CreationKarmaCopy.PreviewCompletion, "life-review-completion", async () =>
        {
            if (int.TryParse(dice.Text, NumberStyles.None, CultureInfo.CurrentCulture, out int value))
                await ChangeReview(Input with { StartingNuyenDiceTotal = value });
            else await DisplayAlertAsync(Title, CreationKarmaCopy.InvalidNumber, "OK");
        });
        if (!_session.Reviewed || Quote is null) return;
        if (Quote.FinalizationBudget is { } budget)
            Body(CreationAllocationStrings.Format("LifeCompletion.Carryover", "Career: {0} Karma, {1:N2} ¥. Discarded: {2} Karma, {3:N2} ¥.",
                budget.KarmaCarried, budget.CareerNuyen, budget.KarmaDiscarded, budget.NuyenDiscarded));
        CompletionChanges(Quote);
        bool confirmed = false, saving = false;
        var acknowledgement = new Switch { AutomationId = "life-completion-confirmed" };
        SemanticProperties.SetDescription(acknowledgement, LifeCopy("Confirm", "Apply this reviewed runner once and enter Career? Your confirmed chapters remain attached."));
        Body(LifeCopy("Confirm", "Apply this reviewed runner once and enter Career? Your confirmed chapters remain attached."));
        _body.Add(acknowledgement);
        var progress = new ActivityIndicator
        {
            AutomationId = "life-completion-saving", IsVisible = false,
            WidthRequest = 24, HeightRequest = 24,
            HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center
        };
        var confirmButton = NativeTheme.PrimaryButton(CreationKarmaCopy.ConfirmCompletion);
        confirmButton.AutomationId = "life-confirm-completion";
        confirmButton.IsEnabled = false;
        // Reserve the indicator beside the button. Showing it during a save
        // must not insert a new row and push the tapped action below the viewport.
        var confirmationRow = new Grid
        {
            HeightRequest = confirmButton.HeightRequest,
            ColumnSpacing = 10,
            ColumnDefinitions = { new(GridLength.Star), new(new GridLength(32)) }
        };
        confirmationRow.Add(confirmButton, 0);
        confirmationRow.Add(progress, 1);
        _body.Add(confirmationRow);
        long render = _render, currentAppearance = CaptureAppearanceGeneration();
        confirmButton.Clicked += async (_, _) => await RunAsync(async () =>
        {
            if (saving || !confirmed || !confirmButton.IsEnabled || !Current(render, currentAppearance) || !_session.CanConfirm) return;
            var navigation = Navigation;
            var originalStack = navigation.NavigationStack.ToArray();
            bool OwnsNavigation() => _render == render && IsCurrentAppearanceGeneration(currentAppearance)
                && ReferenceEquals(originalStack.LastOrDefault(), this)
                && navigation.NavigationStack.SequenceEqual(originalStack) && navigation.ModalStack.Count == 0;
            if (!OwnsNavigation()) return;
            // Update the actual tapped controls before yielding to the Core write.
            // RunAsync already prevents overlapping actions, but that alone does
            // not show Android users that a lengthy save is in progress.
            saving = true;
            _body.IsEnabled = false;
            confirmButton.IsEnabled = false;
            acknowledgement.IsEnabled = false;
            dice.IsEnabled = false;
            confirmButton.Text = LifeCopy("Saving", "Saving runner…");
            progress.IsVisible = true;
            progress.IsRunning = true;
            try
            {
                await Task.Yield();
                if (Current(render, currentAppearance) && OwnsNavigation())
                    await _session.ConfirmAsync(default, () => IsCurrentAppearanceGeneration(currentAppearance));
                // ConfirmAsync retains the once-applied receipt before this
                // optional navigation. Only the exact restored Career may retire
                // the wizard; a late result must not redirect a different screen.
                if (OwnsNavigation() && _session.FrameCurrent && _session.Blockers.Count == 0
                    && _session.Receipt is { } receipt && Coordinator.IsLifeModuleCompletionReceiptCurrent(receipt))
                {
                    try { await navigation.PopToRootAsync(animated: false); }
                    catch (Exception error) when (error is not OutOfMemoryException)
                    {
                        // Keep the known receipt and its read-only Open Career
                        // fallback. A navigation failure is never a write retry.
                    }
                }
            }
            finally
            {
                progress.IsRunning = false;
                progress.IsVisible = false;
                saving = false;
                // Never rearm a consumed confirmation or restore a departed page.
                // The normal refresh shows the receipt, blockers or a fresh review.
                if (_render == render && IsCurrentAppearanceGeneration(currentAppearance))
                {
                    _body.IsEnabled = _session.FrameCurrent;
                    dice.IsEnabled = _session.Ready;
                    acknowledgement.IsEnabled = false;
                    confirmButton.Text = CreationKarmaCopy.ConfirmCompletion;
                }
            }
        });
        acknowledgement.Toggled += (_, args) =>
        { if (!saving && acknowledgement.IsEnabled && Current(render, currentAppearance)) { confirmed = args.Value; confirmButton.IsEnabled = confirmed && _session.CanConfirm; } };
        dice.TextChanged += (_, _) =>
        {
            if (saving || !Current(render, currentAppearance)) return;
            // Change has retired the quote. Retire its visible consent as well;
            // restoring the old total still requires a fresh review and acknowledgement.
            confirmed = false;
            acknowledgement.IsToggled = false;
            acknowledgement.IsEnabled = false;
            confirmButton.IsEnabled = false;
        };
    }

    private void CompletionChanges(CharacterCreationFoundationFinalizationPreview quote)
    {
        var deltas = quote.FinalizationPlan?.OrderedDeltas ?? [];
        foreach (var delta in deltas)
        {
            Body(ReviewChange(quote, delta), "life-change-" + delta.Order);
            if (delta.KarmaCost != 0 || delta.NuyenCost != 0)
                Body(CreationKarmaCopy.DeltaCost(delta.KarmaCost, delta.NuyenCost), "life-cost-" + delta.Order);
        }

        // Presentation only: never request another preview or rebuild this page
        // just to inspect sources. The acknowledgement remains a separate action.
        var details = new VerticalStackLayout { AutomationId = "life-calculation-details", IsVisible = false, Spacing = 10 };
        var toggle = NativeTheme.SecondaryButton(LifeCopy("ShowDetails", "Show calculation details and sources"));
        toggle.AutomationId = "life-toggle-calculation-details";
        long render = _render, appearance = CaptureAppearanceGeneration();
        toggle.Clicked += (_, _) =>
        {
            if (!toggle.IsEnabled || !_body.IsEnabled || !Current(render, appearance)
                || !_session.Reviewed || !ReferenceEquals(_session.Preview, quote)) return;
            if (details.Children.Count == 0)
                foreach (var delta in deltas)
                {
                    var line = NativeTheme.Body(delta.Kind + " · " + delta.TargetId + ": " + delta.BeforeValue + " → " + delta.AfterValue
                        + "\n" + CreationKarmaCopy.DeltaCost(delta.KarmaCost, delta.NuyenCost)
                        + "\n" + string.Join(" · ", delta.SourceAnchorIds));
                    line.AutomationId = "life-calculation-" + delta.Order;
                    details.Add(line);
                }
            details.IsVisible = !details.IsVisible;
            toggle.Text = details.IsVisible ? LifeCopy("HideDetails", "Hide calculation details and sources")
                : LifeCopy("ShowDetails", "Show calculation details and sources");
        };
        _body.Add(toggle);
        _body.Add(details);
    }

    internal static string ReviewChange(CharacterCreationFoundationFinalizationPreview quote, CharacterCreationFinalizationDelta delta)
    {
        string label = !string.IsNullOrWhiteSpace(delta.TargetName) ? delta.TargetName : delta.Kind switch
        {
            CharacterCreationFinalizationDeltaKinds.Attribute => CreationAllocationStrings.AttributeName(delta.TargetId),
            CharacterCreationFinalizationDeltaKinds.Metatype => CreationKarmaCopy.Metatype,
            CharacterCreationFinalizationDeltaKinds.Skill => SkillLabel(),
            CharacterCreationFinalizationDeltaKinds.SkillGroup => quote.SkillsQuote?.Groups
                .SingleOrDefault(row => row.Allocation.GroupId == delta.TargetId)?.Name ?? delta.TargetId,
            CharacterCreationFinalizationDeltaKinds.Gear => quote.GearQuote?.Lines
                .SingleOrDefault(row => "gear:" + row.OptionId == delta.DeltaId)?.Name ?? delta.TargetId,
            CharacterCreationFinalizationDeltaKinds.Quality => delta.TargetId == "qualities-karma-adjustment"
                ? LifeCopy("QualityKarma", "Quality Karma adjustment") : CreationKarmaCopy.Qualities,
            CharacterCreationFinalizationDeltaKinds.MagicResonance => delta.TargetId == "magic-karma"
                ? LifeCopy("MagicKarma", "Magic / Resonance Karma") : CreationKarmaCopy.Magic,
            CharacterCreationFinalizationDeltaKinds.Build => delta.TargetId == "contacts-karma"
                ? LifeCopy("ContactKarma", "Contact Karma") : delta.DeltaId.StartsWith("contact:", StringComparison.Ordinal)
                    ? CreationKarmaCopy.Contacts : delta.TargetId,
            CharacterCreationFinalizationDeltaKinds.Resources => delta.TargetId switch
            {
                "startingnuyen" => LifeCopy("CreationFunding", "Creation funds"),
                "resource-karma-rounding" => LifeCopy("ResourceRounding", "Resource Karma rounding"),
                "karma" => LifeCopy("CareerKarma", "Karma carried into Career"),
                "nuyen-carried" => LifeCopy("NuyenCarried", "Unspent nuyen carried into Career"),
                "lifestyle-starting-nuyen" => LifeCopy("StartingCash", "Rolled starting cash"),
                _ => delta.DeltaId.StartsWith("lifestyle:", StringComparison.Ordinal) ? CreationKarmaCopy.Lifestyles : delta.TargetId
            },
            _ => delta.TargetId
        };
        if (delta.Kind == CharacterCreationFinalizationDeltaKinds.Lifecycle && delta.TargetId == "created"
            && delta.BeforeValue == "False" && delta.AfterValue == "True")
            return LifeCopy("EnterCareer", "Creation → Career");
        string? after = delta.Kind == CharacterCreationFinalizationDeltaKinds.Skill && delta.AfterValue == "native"
            ? LifeCopy("NativeLanguage", "Native language") : delta.AfterValue;
        return string.IsNullOrEmpty(delta.BeforeValue)
            ? label + ": " + after : label + ": " + delta.BeforeValue + " → " + after;

        string SkillLabel()
        {
            foreach (var row in quote.SkillsQuote?.Skills ?? [])
            {
                var source = quote.SkillsCatalog?.ActiveSkills.Concat(quote.SkillsCatalog.KnowledgeSkills)
                    .SingleOrDefault(option => option.Kind == row.Allocation.Kind && option.SourceSkillId == row.Allocation.SourceSkillId);
                if (source is null) continue;
                string identity = $"life-module-skill:{source.Kind}:{source.SourceSkillId}"
                    + (source.IsExotic ? ":" + row.Allocation.SpecializationOptionId : "");
                if (identity != delta.TargetId) continue;
                string? specialization = source.Specializations.SingleOrDefault(option => option.OptionId == row.Allocation.SpecializationOptionId)?.Name;
                return specialization is null ? row.Name : row.Name + " (" + specialization + ")";
            }
            // Unknown identities stay explicit; a similar source is not a match.
            return delta.TargetId;
        }
    }
}
