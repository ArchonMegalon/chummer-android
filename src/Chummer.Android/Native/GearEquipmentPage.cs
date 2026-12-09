using Chummer.Contracts.Characters;
using Chummer.Presentation.Overview;

namespace Chummer.Android.Native;

public sealed class GearEquipmentPage : NativePageBase
{
    private sealed record NodeOption(CharacterGearEquipmentState State, string Label);

    private readonly GearEquipmentEditorState _editor;
    private readonly IReadOnlyList<NodeOption> _options;
    private readonly Picker _target;
    private readonly Switch _equipped;
    private readonly Button _save;
    private readonly CareerSocialEntry? _careerEntry;
    private bool _departed;
    private long _selectionVersion;

    public GearEquipmentPage(
        RunnerSessionCoordinator coordinator,
        GearEquipmentEditorState editor) : base(coordinator)
    {
        _editor = editor ?? throw new ArgumentNullException(nameof(editor));
        if (editor.Nodes.FirstOrDefault()?.Phase == CharacterGearEquipmentPhase.Career)
            _careerEntry = Coordinator.CaptureCareerSocialEntry();
        if (editor.RootGearId == Guid.Empty
            || editor.Nodes.Count == 0
            || editor.Nodes.Any(node =>
                !CharacterGearEquipmentRules.IsValidIdentity(node.Identity)
                || node.Identity.GearPath[0] != editor.RootGearId
                || node.Economics is not { NuyenDelta: 0m, KarmaDelta: 0 }))
        {
            throw new ArgumentException(
                "Gear Equipped editing requires exact zero-economic nodes under one stable root Gear.",
                nameof(editor));
        }

        string rootToken = editor.RootGearId.ToString("N");
        Title = "Gear Equipped";
        AutomationId = $"gear-equipment-page-{rootToken}";
        VerticalStackLayout body = new()
        {
            Padding = new Thickness(20, 18, 20, 40),
            Spacing = 14
        };
        body.Add(NativeTheme.Eyebrow("Selected Gear tree"));
        body.Add(NativeTheme.Title("Equipped"));
        body.Add(NativeTheme.Body(
            "Choose the exact saved Gear node. This Create/Career state change has no Nuyen or Karma cost.",
            NativeTheme.Muted));

        _options = editor.Nodes.Select(node => new NodeOption(
            node,
            $"{node.DisplayPath} · {node.Identity.GearPath[^1].ToString("N")[..8]}"))
            .ToArray();
        _target = NativeTheme.WithColors(new Picker
        {
            Title = "Gear node",
            ItemsSource = (System.Collections.IList)_options,
            ItemDisplayBinding = new Binding(nameof(NodeOption.Label)),
            SelectedIndex = 0,
            AutomationId = $"gear-equipment-target-{rootToken}",
            BackgroundColor = NativeTheme.Surface,
            TextColor = NativeTheme.Text
        }, global::Microsoft.Maui.Controls.VisualElement.BackgroundColorProperty, global::Microsoft.Maui.Controls.Picker.TextColorProperty);
        _target.SelectedIndexChanged += (_, _) => LoadSelectedState();
        body.Add(NativeTheme.FieldLabel("Selected Gear"));
        body.Add(_target);

        _equipped = NativeTheme.WithColors(new Switch
        {
            AutomationId = $"gear-equipment-toggle-{rootToken}",
            OnColor = NativeTheme.Signal
        }, global::Microsoft.Maui.Controls.Switch.OnColorProperty);
        SemanticProperties.SetDescription(_equipped, "Equipped");
        Grid row = new()
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto)
            }
        };
        row.Add(NativeTheme.FieldLabel("Equipped"), 0, 0);
        row.Add(_equipped, 1, 0);
        body.Add(NativeTheme.Card(row));

        _save = NativeTheme.PrimaryButton(editor.Nodes[0].Phase == CharacterGearEquipmentPhase.Career
            ? "Review gear change" : "Save Equipped state");
        _save.AutomationId = $"gear-equipment-save-{rootToken}";
        _equipped.Toggled += (_, _) => { _selectionVersion++; RefreshEnabledState(); };
        _save.Clicked += async (_, _) => await RunAsync(SaveAsync);
        body.Add(_save);
        Content = new ScrollView { Content = body };
        LoadSelectedState();
        RefreshEnabledState();
    }

    protected override void Refresh() => RefreshEnabledState();

    protected override Task PrepareForAppearanceRefreshAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Interlocked.Increment(ref _selectionVersion);
        // Resume only this original editor; earlier appearances cannot publish a preview.
        _departed = false;
        return Task.CompletedTask;
    }

    protected override void OnDisappearing()
    {
        Interlocked.Increment(ref _selectionVersion);
        _departed = true;
        RefreshEnabledState();
        base.OnDisappearing();
    }

    private bool IsEditorCurrent() => !_departed
        && Coordinator.State.WorkspaceId == _editor.WorkspaceId
        && Coordinator.State.ContentRevision == _editor.ContentRevision
        && Coordinator.State.DisplayOwnerContext == _editor.OriginalOwner
        && (_editor.Nodes[0].Phase != CharacterGearEquipmentPhase.Career
            || _careerEntry is { } entry && Coordinator.IsCareerSocialEntryCurrent(entry)
                && entry.Owner == _editor.OriginalOwner && entry.Runner.WorkspaceId == _editor.WorkspaceId
                && entry.Runner.ContentRevision == _editor.ContentRevision);

    private CharacterGearEquipmentState? SelectedState
        => _target.SelectedIndex >= 0 && _target.SelectedIndex < _options.Count
            ? _options[_target.SelectedIndex].State
            : null;

    private void LoadSelectedState()
    {
        _selectionVersion++;
        if (SelectedState is { } selected)
        {
            _equipped.IsToggled = selected.Equipped;
        }
        RefreshEnabledState();
    }

    private void RefreshEnabledState()
    {
        bool current = IsEditorCurrent();
        _target.IsEnabled = current;
        _equipped.IsEnabled = current && SelectedState?.CanChangeEquip == true;
        _save.IsEnabled = current && SelectedState is { CanChangeEquip: true } selected
            && _equipped.IsToggled != selected.Equipped;
    }

    private async Task SaveAsync()
    {
        if (!IsEditorCurrent() || Navigation.ModalStack.Count != 0
            || !ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this)) return;
        if (SelectedState is not { } selected)
        {
            await DisplayAlertAsync(
                "Gear required",
                "Choose one exact saved Gear node before saving.",
                "OK");
            return;
        }
        if (!selected.CanChangeEquip)
        {
            await DisplayAlertAsync(
                "Equipped state is fixed",
                "Included or clip-loaded Gear cannot change equipped state.",
                "OK");
            return;
        }
        if (_equipped.IsToggled == selected.Equipped)
        {
            await Navigation.PopAsync();
            return;
        }

        if (selected.Phase == CharacterGearEquipmentPhase.Career)
        {
            long version = _selectionVersion;
            bool desired = _equipped.IsToggled;
            if (_careerEntry is not { } entry) return;
            var frame = await Coordinator.PrepareBeforeRunGearAsync(entry);
            if (!IsEditorCurrent() || version != _selectionVersion) return;
            if (frame.Owner != _editor.OriginalOwner || frame.Selection.WorkspaceId != _editor.WorkspaceId
                || frame.Selection.ContentRevision != _editor.ContentRevision)
                throw new InvalidOperationException("The runner or account changed. Reopen gear to review the change.");
            var review = await Coordinator.ReviewBeforeRunGearAsync(frame, selected, desired);
            if (IsEditorCurrent() && version == _selectionVersion && Coordinator.IsBeforeRunGearCurrent(frame)
                && Navigation.ModalStack.Count == 0 && ReferenceEquals(Navigation.NavigationStack.LastOrDefault(), this))
                await Navigation.PushAsync(new Sr5BeforeRunGearPage(Coordinator, frame, review));
            return;
        }

        await Coordinator.ApplyGearEquipmentEditAsync(new GearEquipmentEditRequest(
            _editor.WorkspaceId,
            _editor.ContentRevision,
            selected.Identity,
            selected.Revision,
            _equipped.IsToggled) { OriginalOwner = _editor.OriginalOwner });
        if (Coordinator.State.Error is null)
        {
            await Navigation.PopAsync();
        }
    }
}
