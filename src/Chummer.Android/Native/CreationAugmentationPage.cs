using System.Globalization;
using Chummer.Contracts.Characters;
using Chummer.Presentation.Overview;

namespace Chummer.Android.Native;

/// <summary>Native manual Create selection. All price, availability, Essence and effects come from Core.</summary>
public sealed class CreationAugmentationPage : NativePageBase
{
    private readonly VerticalStackLayout _body = new() { Padding = new Thickness(20, 18, 20, 40), Spacing = 14 };
    private CharacterOverviewState _display;
    private CharacterCreationAugmentationState? _state;
    private CharacterCreationAugmentationPreview? _preview;
    private CharacterAugmentationPurchaseCatalogEntry? _entry;
    private Guid _grade;
    private int _rating;
    private CharacterAugmentationKind _kind;
    private Guid? _submitted;
    private string _filter = string.Empty;
    private int _offset;
    private string? _feedback;
    private bool _busy;
    private bool _loading = true;
    private bool _reviewing;
    private long _generation;
    private CancellationTokenSource? _read;

    public CreationAugmentationPage(RunnerSessionCoordinator coordinator, CharacterOverviewState display) : base(coordinator)
    {
        _display = display;
        Title = CreationFlowStrings.Get("Augmentation.Title", "Augmentations");
        AutomationId = "creation-augmentation-page";
        Content = new ScrollView { Content = _body };
        Refresh();
    }

    protected override async Task PrepareForAppearanceRefreshAsync(CancellationToken cancellationToken)
        => await LoadAsync(cancellationToken);

    protected override void OnDisappearing()
    {
        _generation++;
        _read?.Cancel();
        if (_submitted is null)
        {
            if (_preview is { } preview) Coordinator.CancelCreationAugmentation(preview);
            _preview = null; _reviewing = false;
        }
        base.OnDisappearing();
    }

    private bool Current => Coordinator.IsCreationCatalogDisplayCurrent(_display);
    private static string Money(decimal value) => value.ToString("N2", CultureInfo.CurrentCulture) + " ¥";

    private async Task LoadAsync(CancellationToken ct = default)
    {
        long generation = ++_generation;
        _read?.Cancel();
        using var read = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _read = read;
        _loading = true;
        _feedback = null;
        Refresh();
        try
        {
            var loaded = await Coordinator.LoadCreationAugmentationAsync(_display, _kind, read.Token);
            if (generation != _generation || read.IsCancellationRequested || !Current) return;
            _state = loaded.Value;
            _submitted ??= _state?.PendingOperationId;
            if (_submitted is null)
            {
                if (_preview is { } oldPreview) Coordinator.CancelCreationAugmentation(oldPreview);
                _preview = null;
                _reviewing = false;
                if (_entry is { } selected)
                {
                    _entry = _state?.Catalog.Entries.SingleOrDefault(e => e.SourceId == selected.SourceId);
                    if (_entry is { Grades.Count: > 0 } current && !current.Grades.Any(g => g.Id == _grade))
                        _grade = current.Grades[0].Id;
                }
            }
            if (_state is null)
                _feedback = LoadFailure(loaded.Blockers);
        }
        catch (OperationCanceledException) when (read.IsCancellationRequested) { }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            if (generation != _generation || !Current) return;
            _state = null;
            _feedback = LoadFailure([]);
        }
        finally
        {
            if (ReferenceEquals(_read, read)) _read = null;
            if (generation == _generation)
            {
                _loading = false;
                Refresh();
            }
        }
    }

    private static string LoadFailure(IReadOnlyList<string> reasons)
    {
        if (reasons.Any(reason => reason.Contains("preceding manual choices", StringComparison.Ordinal)
            || reason == CharacterCreationGearBlockers.ResourcesDraftRequired))
            return CreationFlowStrings.Get("Augmentation.Prerequisites",
                "Save your creation choices and Resources first. You can leave weapons and armor empty.");
        if (reasons.Any(reason => reason.Contains("Imported or existing implants", StringComparison.Ordinal)))
            return CreationFlowStrings.Get("Augmentation.Existing",
                "This runner already has imported implants. You can keep them, but cannot add more here.");
        return CreationFlowStrings.Get("Augmentation.LoadFailed",
            "Couldn’t load augmentations. Try again or reopen this runner.");
    }

    protected override void Refresh()
    {
        _body.Clear();
        _body.Add(NativeTheme.Title(CreationFlowStrings.Get("Augmentation.Title", "Augmentations")));
        if (_loading)
        {
            string loading = CreationFlowStrings.Get("Augmentation.Loading", "Loading augmentations…");
            _body.Add(NativeTheme.LoadingIndicator("creation-augmentation-loading", loading));
            AddText(loading, "creation-augmentation-loading-text");
            return;
        }
        if (_busy)
        {
            string working = CreationFlowStrings.Get("Augmentation.Working", "Checking your purchase…");
            _body.Add(NativeTheme.LoadingIndicator("creation-augmentation-busy", working));
            AddText(working, "creation-augmentation-working");
            return;
        }
        if (_feedback is not null && Coordinator.CanDisplayCreationPurchase(_display))
            AddText(_feedback, "creation-augmentation-feedback");
        if (_submitted is { } operation)
        {
            AddText(CreationFlowStrings.Get("Augmentation.Pending", "This purchase was submitted. Check its saved status before making another purchase."), "creation-augmentation-pending");
            AddButton(CreationFlowStrings.Get("Augmentation.Recover", "Check saved purchase"), "creation-augmentation-recover", () => RecoverAsync(operation),
                Coordinator.CanDisplayCreationPurchase(_display));
            return;
        }
        if (!Current) { AddText(CreationFlowStrings.Get("Augmentation.Stale", "Reopen this runner to refresh its saved choices."), "creation-augmentation-stale"); return; }
        if (_state is not { } state)
        {
            AddButton(CreationFlowStrings.Get("Augmentation.Retry", "Try again"), "creation-augmentation-load", () => LoadAsync());
            return;
        }
        AddText(CreationFlowStrings.Format("Augmentation.Funds", "Starting funds: {0}\nOther purchases: {1}\nAugmentations: {2}\nRemaining: {3}",
                Money(state.TotalStartingNuyen), Money(state.OtherPurchases), Money(state.ReservedAugmentations), Money(state.RemainingNuyen)),
            "creation-augmentation-funds");
        foreach (var line in state.Draft?.Lines ?? [])
            AddText(CreationFlowStrings.Format("Augmentation.SavedLine", "Saved: {0}\n{1} · rating {2}\nCost: {3} · Essence: {4}",
                    line.Name, line.Quote.GradeName, line.Selection.Rating, Money(line.Quote.ChargedCost), line.Quote.InstalledEssence),
                "creation-augmentation-saved-" + line.InstanceId.ToString("N"));
        if (_reviewing && _preview is { } preview)
        {
            AddText(CreationFlowStrings.Get("Augmentation.ContextLock", "Confirming locks your current build method, attributes, skills, qualities and Magic choices. Equipment, contacts and lifestyles can still use the remaining shared funds."), "creation-augmentation-context-lock");
            AddText(CreationFlowStrings.Format("Augmentation.ReviewChoice", "{0}\n{1} · rating {2}", preview.Draft.Lines[^1].Name, preview.Quote.GradeName, preview.Request.Selection.Rating), "creation-augmentation-review-choice");
            AddText(CreationFlowStrings.Format("Augmentation.ReviewMoney", "Cost: {0}\nShared funds after purchase: {1}", Money(preview.Quote.ChargedCost), Money(preview.RemainingNuyen)), "creation-augmentation-review-money");
            AddText(CreationFlowStrings.Format("Augmentation.ReviewEssence", "Essence: {0} → {1}", preview.Quote.PreviousEssence, preview.Quote.NewEssence), "creation-augmentation-review-essence");
            var special = preview.Quote.Effects.Where(e => e.ImprovementSource == "EssenceLossChargen").ToArray();
            AddText(special.Length == 0 ? CreationFlowStrings.Get("Augmentation.SpecialUnchanged", "Magic / Resonance: no change.")
                : string.Join("\n", special.Select(e => CreationFlowStrings.Format("Augmentation.SpecialAdjustment",
                    "Creation limits for {0}: minimum adjustment {1:+0;-0;0} · maximum adjustment {2:+0;-0;0}",
                    e.ImprovedName switch
                    {
                        "MAG" => CreationFlowStrings.Get("Augmentation.Magic", "Magic"),
                        "RES" => CreationFlowStrings.Get("Augmentation.Resonance", "Resonance"),
                        _ => e.ImprovedName
                    }, e.Minimum, e.Maximum))),
                "creation-augmentation-review-special");
            AddButton(CreationFlowStrings.Get("Augmentation.Confirm", "Confirm purchase"), "creation-augmentation-confirm", () => ConfirmAsync(preview));
            AddButton(CreationFlowStrings.Get("Augmentation.Back", "Back to choices"), "creation-augmentation-cancel", () =>
            { Coordinator.CancelCreationAugmentation(preview); _preview = null; _reviewing = false; Refresh(); return Task.CompletedTask; });
            return;
        }
        long appearance = CaptureAppearanceGeneration();
        bool ActiveField(View control) => !_busy && !_loading && Current && ReferenceEquals(state, _state)
            && IsCurrentAppearanceGeneration(appearance)
            && control.Parent is VerticalStackLayout field && _body.Contains(field);

        var kind = NativeTheme.WithColors(new Picker
        {
            Title = CreationFlowStrings.Get("Augmentation.Kind", "Implant type"), AutomationId = "creation-augmentation-kind",
            ItemsSource = new[] { CreationFlowStrings.Get("Augmentation.Cyberware", "Cyberware"), CreationFlowStrings.Get("Augmentation.Bioware", "Bioware") },
            SelectedIndex = (int)_kind, TextColor = NativeTheme.Text, TitleColor = NativeTheme.Muted, BackgroundColor = NativeTheme.Surface
        }, Picker.TextColorProperty, Picker.TitleColorProperty, VisualElement.BackgroundColorProperty);
        SemanticProperties.SetDescription(kind, kind.Title);
        kind.SelectedIndexChanged += async (_, _) =>
        {
            if (!ActiveField(kind) || kind.SelectedIndex is < 0 or > 1 || kind.SelectedIndex == (int)_kind) return;
            _filter = string.Empty;
            _kind = (CharacterAugmentationKind)kind.SelectedIndex; _entry = null; _preview = null; _state = null; _offset = 0;
            await RunAsync(() => LoadAsync());
        };
        AddField(kind.Title, kind);
        if (!state.Catalog.Exact)
        {
            AddText(LoadFailure(state.Catalog.Blockers), "creation-augmentation-unavailable");
            AddButton(CreationFlowStrings.Get("Augmentation.Retry", "Try again"), "creation-augmentation-load", () => LoadAsync());
            return;
        }
        if (_entry is { } entry)
        {
            AddText(entry.Name + " · " + entry.SourceBook + " " + entry.Page, "creation-augmentation-selected");
            var grades = entry.Grades.ToArray();
            var grade = NativeTheme.WithColors(new Picker
            {
                Title = CreationFlowStrings.Get("Augmentation.Grade", "Grade"), AutomationId = "creation-augmentation-grade",
                ItemsSource = grades.Select(g => g.Name).ToArray(), SelectedIndex = Array.FindIndex(grades, g => g.Id == _grade),
                TextColor = NativeTheme.Text, TitleColor = NativeTheme.Muted, BackgroundColor = NativeTheme.Surface
            }, Picker.TextColorProperty, Picker.TitleColorProperty, VisualElement.BackgroundColorProperty);
            SemanticProperties.SetDescription(grade, grade.Title);
            grade.SelectedIndexChanged += (_, _) =>
            {
                if (!ActiveField(grade) || grade.SelectedIndex < 0 || grade.SelectedIndex >= grades.Length) return;
                _grade = grades[grade.SelectedIndex].Id;
                _preview = null;
            };
            AddField(grade.Title, grade);
            var rating = NativeTheme.TextField("creation-augmentation-rating", _rating.ToString(CultureInfo.InvariantCulture),
                CreationFlowStrings.Format("Augmentation.RatingRange", "Rating {0}–{1}", entry.MinimumRating, entry.MaximumRating));
            rating.Keyboard = Keyboard.Numeric;
            SemanticProperties.SetDescription(rating, rating.Placeholder);
            rating.TextChanged += (_, _) =>
            {
                if (!ActiveField(rating)) return;
                _preview = null;
                _rating = int.TryParse(rating.Text, NumberStyles.None, CultureInfo.InvariantCulture, out int value) ? value : -1;
            };
            AddField(CreationFlowStrings.Get("Augmentation.Rating", "Rating"), rating);
            AddText(CreationFlowStrings.Format("Augmentation.Inputs", "Available rating: {0}–{1}. One implant at the listed price; no negotiated or Essence discounts.", entry.MinimumRating, entry.MaximumRating), "creation-augmentation-inputs");
            AddButton(CreationFlowStrings.Get("Augmentation.Review", "Review augmentation"), "creation-augmentation-preview", PreviewAsync);
        }
        var search = NativeTheme.TextField("creation-augmentation-search", _filter, CreationFlowStrings.Get("Augmentation.Search", "Search augmentations"));
        SemanticProperties.SetDescription(search, search.Placeholder);
        search.Completed += (_, _) =>
        {
            if (!ActiveField(search)) return;
            _filter = search.Text?.Trim() ?? string.Empty;
            _offset = 0;
            Refresh();
        };
        AddField(search.Placeholder, search);
        var options = state.Catalog.Entries.Where(e => e.Name.Contains(_filter, StringComparison.OrdinalIgnoreCase))
            .OrderBy(e => e.Name, StringComparer.CurrentCulture).ToArray();
        if (options.Length == 0)
            AddText(CreationFlowStrings.Get("Augmentation.Empty", "No matches. Try another implant type or search term."),
                "creation-augmentation-empty");
        foreach (var option in options.Skip(_offset).Take(12))
            AddButton(option.Name, "creation-augmentation-option-" + option.SourceId.ToString("N"), () =>
            { _entry = option; _grade = option.Grades[0].Id; _rating = option.MinimumRating; _preview = null; _feedback = null; Refresh(); return Task.CompletedTask; }, option.Grades.Count != 0);
        if (_offset > 0) AddButton(CreationFlowStrings.Get("Augmentation.Previous", "Previous results"), "creation-augmentation-previous", () => { _offset -= 12; Refresh(); return Task.CompletedTask; });
        if (_offset + 12 < options.Length) AddButton(CreationFlowStrings.Get("Augmentation.More", "More results"), "creation-augmentation-more", () => { _offset += 12; Refresh(); return Task.CompletedTask; });
        if (string.IsNullOrWhiteSpace(_filter)) return;
        foreach (var excluded in state.Catalog.Exclusions.Where(e => e.Name.Contains(_filter, StringComparison.OrdinalIgnoreCase)).Take(12))
        {
            AddButton(excluded.Name, "creation-augmentation-disabled-" + excluded.SourceId.ToString("N"), () => Task.CompletedTask, false);
            AddText(excluded.Reason, "creation-augmentation-exclusion-" + excluded.SourceId.ToString("N"));
        }
    }

    private async Task PreviewAsync()
    {
        if (_busy || !Current || _entry is not { } entry || _state is not { } state || _submitted is not null) return;
        long generation = _generation;
        var selection = new CharacterAugmentationPurchaseSelection(_kind, entry.SourceId, _grade, _rating, 1, 0, false, 0, false);
        _busy = true; Refresh();
        try
        {
            var result = await Coordinator.PreviewCreationAugmentationAsync(_display,
                new(state.Binding, selection, Guid.NewGuid(), Guid.NewGuid()), CancellationToken.None);
            if (generation != _generation || !Current) return;
            _preview = result.Value; _reviewing = _preview is not null;
            _feedback = result.Value is null ? string.Join("\n", result.Blockers) : null;
        }
        finally { _busy = false; Refresh(); }
    }

    private async Task ConfirmAsync(CharacterCreationAugmentationPreview preview)
    {
        if (_busy || _submitted is not null || !Current || !ReferenceEquals(preview, _preview)) return;
        long appearance = CaptureAppearanceGeneration();
        _submitted = preview.Request.OperationId; _busy = true; Refresh();
        CharacterCreationFoundationResult<CharacterCreationAugmentationReceipt> result;
        try { result = await Coordinator.ConfirmCreationAugmentationAsync(_display, preview, CancellationToken.None); }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            _feedback = CreationFlowStrings.Get("Augmentation.Unknown", "Purchase outcome unknown. Check its saved status; do not repeat it.");
            _busy = false;
            Refresh();
            return;
        }
        await ObserveAsync(result, appearance);
    }

    private async Task RecoverAsync(Guid operation)
    {
        if (_busy || !Coordinator.CanDisplayCreationPurchase(_display)) return;
        _busy = true; Refresh();
        long appearance = CaptureAppearanceGeneration();
        try { await ObserveAsync(await Coordinator.RecoverCreationAugmentationAsync(_display, operation, CancellationToken.None), appearance); }
        finally { _busy = false; Refresh(); }
    }

    private async Task ObserveAsync(CharacterCreationFoundationResult<CharacterCreationAugmentationReceipt> result, long appearance)
    {
        _busy = false;
        try
        {
            Observe(result);
            if (result.Value is not null && Current && IsCurrentAppearanceGeneration(appearance))
            {
                _filter = string.Empty;
                _offset = 0;
                await LoadAsync();
            }
        }
        finally { Refresh(); }
    }

    private void Observe(CharacterCreationFoundationResult<CharacterCreationAugmentationReceipt> result)
    {
        if (!Coordinator.CanDisplayCreationPurchase(_display)) return;
        if (result.Value is not { } receipt)
        {
            _feedback = string.Join("\n", result.Blockers);
            if (result.Outcome == CharacterCreationFoundationOutcomes.Blocked)
            { _submitted = null; _preview = null; _reviewing = false; _state = null; }
            return;
        }
        _feedback = CreationFlowStrings.Get("Augmentation.Saved", "Saved. This implant will be installed when you finish creation.");
        _submitted = null; _preview = null; _reviewing = false; _entry = null; _state = null;
        var current = Coordinator.State;
        if (current.WorkspaceId == receipt.WorkspaceId && current.DisplayOwnerContext == _display.DisplayOwnerContext
            && current.ContentRevision == receipt.ContentRevision) _display = current;
    }

    private void AddText(string text, string id)
    { var label = NativeTheme.Body(text, NativeTheme.Muted); label.AutomationId = id; _body.Add(label); }
    private void AddField(string label, View control)
    { _body.Add(new VerticalStackLayout { Spacing = 6, Children = { NativeTheme.FieldLabel(label), control } }); }
    private void AddButton(string text, string id, Func<Task> action, bool enabled = true)
    {
        var button = NativeTheme.SecondaryButton(text); button.AutomationId = id; button.IsEnabled = enabled && !_busy;
        long appearance = CaptureAppearanceGeneration();
        button.Clicked += async (_, _) =>
        {
            if (!_loading && !_busy && button.IsEnabled && _body.Contains(button)
                && IsCurrentAppearanceGeneration(appearance)) await RunAsync(action);
        };
        _body.Add(button);
    }
}
