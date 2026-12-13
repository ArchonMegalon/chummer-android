using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;
using Chummer.Presentation.Overview;

namespace Chummer.Android.Native;

public sealed class SpiritFetteredPage : NativePageBase
{
    private readonly CharacterWorkspaceId _workspaceId;
    private readonly long _contentRevision;
    private readonly CharacterSpiritFetteringState _state;
    private readonly Switch _fettered;
    private readonly Button _save;
    private readonly SpiritFetteredEditorBinding _binding;
    private readonly VerticalStackLayout _details;
    private readonly ActivityIndicator _activity = new() { IsVisible = false };
    private readonly Label _status = NativeTheme.Body("");
    private bool _saving;
    private bool _attempted;
    private bool _departed;
    private int _contextEnded;

    private static string Text(string name, string fallback) => PhoneStrings.Get("SpiritFettered" + name, fallback);

    public SpiritFetteredPage(
        RunnerSessionCoordinator coordinator,
        CharacterWorkspaceId workspaceId,
        long contentRevision,
        string displayName,
        CharacterSpiritFetteringState state)
        : this(coordinator, workspaceId, contentRevision, displayName, state,
            coordinator.CaptureSpiritFetteredEditorBinding()) { }

    internal SpiritFetteredPage(
        RunnerSessionCoordinator coordinator,
        CharacterWorkspaceId workspaceId,
        long contentRevision,
        string displayName,
        CharacterSpiritFetteringState state,
        SpiritFetteredEditorBinding binding) : base(coordinator)
    {
        if (state.SpiritId == Guid.Empty || state.EntityType is not ("Spirit" or "Sprite"))
        {
            throw new ArgumentException(
                "Fettered/Pet editing requires one stable Spirit or Sprite identity.",
                nameof(state));
        }

        _workspaceId = workspaceId;
        _contentRevision = contentRevision;
        _state = state;
        _binding = binding;
        string targetToken = state.SpiritId.ToString("N");
        bool sprite = state.EntityType == "Sprite";
        string controlLabel = sprite ? Text("Pet", "Pet") : Text("Fettered", "Fettered");
        Title = sprite ? Text("SpriteTitle", "Sprite Pet") : Text("SpiritTitle", "Fettered Spirit");
        AutomationId = $"spirit-fettered-page-{targetToken}";

        VerticalStackLayout body = new()
        {
            Padding = new Thickness(20, 18, 20, 40),
            Spacing = 14
        };
        _details = body;
        body.Add(NativeTheme.Eyebrow(sprite ? Text("SelectedSprite", "Selected sprite") : Text("SelectedSpirit", "Selected spirit")));
        body.Add(NativeTheme.Title(string.IsNullOrWhiteSpace(displayName) ? state.EntityType : displayName));
        body.Add(NativeTheme.Body(
            sprite
                ? Text("SpriteHelp", "Pet is available only when the saved runner has the Sprite Pet improvement.")
                : Text("SpiritHelp", "Review this spirit's Fettered state. Saved runner rules determine whether it can change."),
            NativeTheme.Muted));

        _fettered = NativeTheme.WithColors(new Switch
        {
            IsToggled = state.Fettered,
            AutomationId = $"spirit-fettered-toggle-{targetToken}",
            OnColor = NativeTheme.Signal
        }, global::Microsoft.Maui.Controls.Switch.OnColorProperty);
        SemanticProperties.SetDescription(_fettered, controlLabel);
        _fettered.Toggled += (_, _) => RefreshEnabledState();
        Grid row = new()
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto)
            }
        };
        row.Add(NativeTheme.FieldLabel(controlLabel), 0, 0);
        row.Add(_fettered, 1, 0);
        body.Add(NativeTheme.Card(row));

        if (!state.Fettered && state.Created && state.ActivationCostExact)
        {
            body.Add(NativeTheme.Body(
                PhoneStrings.Format("SpiritFetteredCost", "Fettering spends {0} Karma; {1} available.",
                    state.ActivationKarmaCost, state.AvailableKarma),
                NativeTheme.Muted));
        }
        else if (!state.Fettered && state.Created && !state.ActivationCostExact)
        {
            body.Add(NativeTheme.Body(
                Text("CostUnavailable", "Read-only: the fettering Karma cost is not saved with this runner."),
                NativeTheme.Danger));
        }

        string saveLabel = !state.Fettered && state.Created && state.ActivationCostExact
            ? PhoneStrings.Format("SpiritFetteredSpendSave", "Spend {0} Karma & Save", state.ActivationKarmaCost)
            : Text("Save", "Save Fettered/Pet State");
        _save = NativeTheme.PrimaryButton(saveLabel);
        _save.AutomationId = $"spirit-fettered-save-{targetToken}";
        _save.Clicked += async (_, _) => await RunAsync(SaveAsync);
        body.Add(_save);
        _activity.AutomationId = $"spirit-fettered-saving-{targetToken}";
        _status.AutomationId = $"spirit-fettered-status-{targetToken}";
        Content = new ScrollView { Content = new VerticalStackLayout
        {
            Children = { _details, _activity, _status }
        } };
        RefreshEnabledState();
    }

    protected override void Refresh() => RefreshEnabledState();
    protected override void OnPageActionAvailabilityChanged() => RefreshEnabledState();

    protected override void OnAppearing()
    {
        Coordinator.Changed += OnContextChanged;
        base.OnAppearing();
    }

    protected override void OnDisappearing()
    {
        _departed = true;
        Coordinator.Changed -= OnContextChanged;
        RefreshEnabledState();
        base.OnDisappearing();
    }

    private void OnContextChanged(object? sender, EventArgs args)
    {
        // NativePageBase coalesces ordinary refreshes until the action joins.
        // Privacy invalidation must also run while the save response is pending.
        if (Coordinator.IsSpiritFetteredOwnerCurrent(_binding)) return;
        Interlocked.Exchange(ref _contextEnded, 1);
        if (Dispatcher.IsDispatchRequired) Dispatcher.Dispatch(RefreshEnabledState);
        else RefreshEnabledState();
    }

    private bool SameContext() => !_departed && Volatile.Read(ref _contextEnded) == 0
        && Coordinator.IsSpiritFetteredOwnerCurrent(_binding);

    private bool CurrentPage(long appearance) => SameContext()
        && IsCurrentAppearanceGeneration(appearance) && Navigation.ModalStack.Count == 0
        && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this);

    private void RefreshEnabledState()
    {
        bool sameContext = SameContext();
        if (!sameContext)
        {
            Interlocked.Exchange(ref _contextEnded, 1);
            _details.Clear();
            _status.Text = Text("Changed", "The runner or account changed. Reopen Spirits and sprites. Check any previous save before trying again.");
        }
        bool revisionMatches = sameContext && Coordinator.IsSpiritFetteredEditorCurrent(_binding)
            && Coordinator.State.WorkspaceId == _workspaceId && Coordinator.State.ContentRevision == _contentRevision;
        bool directionEnabled = _state.Fettered ? _state.CanUnfetter : _state.CanFetter;
        bool editable = revisionMatches && directionEnabled && !_attempted && !IsPageActionRunning;
        _fettered.IsEnabled = editable;
        _save.IsEnabled = editable && _fettered.IsToggled != _state.Fettered;
        bool busy = sameContext && _saving;
        _activity.IsVisible = _activity.IsRunning = busy;
        if (busy) _status.Text = Text("Saving", "Saving Fettered/Pet state…");
        else if (sameContext && !revisionMatches && !_attempted)
            _status.Text = Text("Changed", "The runner or account changed. Reopen Spirits and sprites. Check any previous save before trying again.");
        SemanticProperties.SetDescription(_activity, busy ? _status.Text : "");
        SemanticProperties.SetDescription(_status, _status.Text);
        _status.IsVisible = !string.IsNullOrEmpty(_status.Text);
    }

    private async Task SaveAsync()
    {
        long appearance = CaptureAppearanceGeneration();
        if (_attempted || !CurrentPage(appearance) || !Coordinator.IsSpiritFetteredEditorCurrent(_binding)
            || _fettered.IsToggled == _state.Fettered) return;
        bool desired = _fettered.IsToggled;
        _attempted = true;
        _saving = true;
        RefreshEnabledState();
        bool saved = false;
        try
        {
            try { Microsoft.Maui.Accessibility.SemanticScreenReader.Default.Announce(_status.Text); }
            catch (NotImplementedException) { }
            catch (FeatureNotSupportedException) { }
            await Task.Yield();
            saved = await Coordinator.TryApplyBoundSpiritFetteredEditAsync(_binding,
                new(_workspaceId, _contentRevision, _state, desired),
                () => CurrentPage(appearance));
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // A missing response cannot authorize another dispatch or a pop.
        }
        finally
        {
            _saving = false;
            if (SameContext())
                _status.Text = saved && Coordinator.IsSpiritFetteredSaveCurrent(_binding)
                    ? Text("Saved", "Fettered/Pet state saved.")
                    : Text("Unverified", "The save result could not be verified. Reopen the original runner and check its Fettered/Pet state before trying again.");
            RefreshEnabledState();
        }
        if (saved && CurrentPage(appearance) && Coordinator.IsSpiritFetteredSaveCurrent(_binding))
        {
            await Navigation.PopAsync();
        }
    }
}
