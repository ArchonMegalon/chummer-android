using System.Globalization;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Presentation;
using Chummer.Presentation.Overview;
using Chummer.Presentation.Rulesets;

namespace Chummer.Android.Native;

// Display only. Keep the page's original selection, but read each amount from
// the current immutable overview so saved purchases/removals can advance it.
internal sealed class CareerGearNuyenDisplay
{
    private readonly CareerSocialEntry? _entry;
    private long _latestRevision;

    internal CareerGearNuyenDisplay(RunnerSessionCoordinator coordinator)
    {
        CharacterOverviewState state = coordinator.State;
        // Only the in-memory activation is needed; do not read a stored owner ID.
        if (state.DisplayOwnerContext is { IsValid: true } owner)
            _entry = new(owner, coordinator.CaptureAfterRunRewardBinding(Guid.Empty));
        _latestRevision = state.ContentRevision;
    }

    internal void AddTo(VerticalStackLayout body, RunnerSessionCoordinator coordinator)
    {
        if (_entry is not { } entry || !coordinator.IsCareerGearPurchaseIdentityCurrent(entry))
            return;
        CharacterOverviewState state = coordinator.State;
        var current = coordinator.CaptureAfterRunRewardBinding(entry.Runner.OwnerId);
        var surface = coordinator.Surface;
        if (!current.SameSelection(entry.Runner) || state.ContentRevision < _latestRevision)
            return;
        _latestRevision = state.ContentRevision;
        if (state.DisplayOwnerContext != entry.Owner || state.Session.OwnerContext != entry.Owner
            || state.WorkspaceId != entry.Runner.WorkspaceId || state.WorkspaceId != current.WorkspaceId
            || state.Session.ActiveWorkspaceId != state.WorkspaceId
            || state.ActiveWorkspace?.Id != state.WorkspaceId || !state.HasSavedWorkspace
            || state.ContentRevision <= 0 || state.SavedRevision != state.ContentRevision
            || current.ContentRevision != state.ContentRevision || current.SavedRevision != state.SavedRevision
            || state.Profile?.Created != true
            || !string.Equals(state.Rules?.GameEdition, "SR5", StringComparison.OrdinalIgnoreCase)
            || !string.Equals(state.ActiveSectionId, "gear", StringComparison.OrdinalIgnoreCase)
            || state.ActiveCollectionEditor?.Kind != WorkspaceCollectionKind.Gear
            || state.IsDirty || state.IsBusy || surface.IsBusy
            || state.Error is not null || surface.Error is not null || state.ConflictState is not null
            || state.Progress is not { } progress || !ReferenceEquals(state, coordinator.State)
            || !coordinator.IsCareerGearPurchaseIdentityCurrent(entry))
            return;

        string caption = PhoneStrings.Get("GearAvailableNuyen", "Available nuyen");
        Label amount = NativeTheme.Body($"{caption}: {progress.Nuyen.ToString(CultureInfo.CurrentCulture)}", NativeTheme.Muted);
        amount.AutomationId = "career-gear-available-nuyen";
        SemanticProperties.SetDescription(amount, amount.Text);
        body.Add(amount);
    }
}

public sealed class BuildSectionPage : NativePageBase
{
    private readonly string _tabId;
    private readonly string _title;
    private readonly CareerGearNuyenDisplay _nuyen;
    private readonly VerticalStackLayout _body = new()
    {
        Padding = new Thickness(20, 18, 20, 40),
        Spacing = 14
    };

    public BuildSectionPage(RunnerSessionCoordinator coordinator, string tabId, string title) : base(coordinator)
    {
        _tabId = tabId;
        _title = title;
        _nuyen = new(coordinator);
        Title = title;
        ToolbarItems.Add(new ToolbarItem
        {
            Text = "Save",
            Command = new Command(async () => await RunAsync(() => Coordinator.SaveAsync()))
        });
        Content = new ScrollView { Content = _body };
    }

    protected override void Refresh()
    {
        _body.Clear();
        string runner = Coordinator.State.Profile?.Alias
            ?? Coordinator.State.Profile?.Name
            ?? "Runner";
        _body.Add(NativeTheme.Eyebrow(runner));
        _body.Add(NativeTheme.Title(_title));

        if (string.Equals(_tabId, "gear", StringComparison.OrdinalIgnoreCase))
            _nuyen.AddTo(_body, Coordinator);

        AddLocationActions();

        if (Coordinator.State.ActiveCollectionEditor is not null)
        {
            AddValueGroups();
            AddQuickActions();
            AddSectionActions();
        }
        else
        {
            AddSectionActions();
            AddQuickActions();
            AddValueGroups();
        }

        if (!string.IsNullOrWhiteSpace(Coordinator.State.Error ?? Coordinator.Surface.Error))
        {
            _body.Add(NativeTheme.Body(Coordinator.State.Error ?? Coordinator.Surface.Error!, NativeTheme.Danger));
        }
    }

    private void AddLocationActions()
    {
        if (Coordinator.State.WorkspaceId is not { } workspaceId)
        {
            return;
        }

        long contentRevision = Coordinator.State.ContentRevision;
        switch (Coordinator.State.ActiveSectionId)
        {
            case "gearlocations":
                _body.Add(NativeTheme.Eyebrow("Edit"));
                _body.Add(NativeTheme.NavigationRow(
                    "Add gear location",
                    "Create a named container for this runner's gear",
                    () => Navigation.PushAsync(new GearLocationAddPage(
                        Coordinator,
                        workspaceId,
                        contentRevision)),
                    automationId: "gear-location-open-add"));
                break;
            case "weaponlocations":
                _body.Add(NativeTheme.Eyebrow("Edit"));
                _body.Add(NativeTheme.NavigationRow(
                    "Add weapon location",
                    "Create a named container for this runner's weapons",
                    () => Navigation.PushAsync(new WeaponLocationAddPage(
                        Coordinator,
                        workspaceId,
                        contentRevision)),
                    automationId: "weapon-location-open-add"));
                break;
            case "vehiclelocations":
                _body.Add(NativeTheme.Eyebrow("Edit"));
                _body.Add(NativeTheme.NavigationRow(
                    "Add vehicle location",
                    "Create a global location for this runner's vehicles",
                    () => Navigation.PushAsync(new VehicleLocationAddPage(
                        Coordinator,
                        workspaceId,
                        contentRevision,
                        vehicleId: null,
                        vehicleName: null)),
                    automationId: "vehicle-location-open-add-global"));
                break;
        }
    }

    private void AddSectionActions()
    {
        if (Coordinator.Surface.WorkspaceActions.Count == 0)
        {
            return;
        }

        _body.Add(NativeTheme.Eyebrow("Actions"));
        foreach (WorkspaceSurfaceActionDefinition action in Coordinator.Surface.WorkspaceActions)
        {
            _body.Add(NativeTheme.NavigationRow(
                action.Label,
                null,
                () => RunAsync(() => Coordinator.ExecuteWorkspaceActionAsync(action)),
                automationId: $"build-action-{NormalizeAutomationToken(action.Id)}"));
        }
    }

    private void AddValueGroups()
    {
        if (Coordinator.State.ActiveConditionMonitor is { } conditionMonitor)
        {
            AddConditionMonitorRows(conditionMonitor);
            return;
        }

        if (Coordinator.State.ActiveLocationEditor is { } locationEditor)
        {
            AddLocationRows(locationEditor);
            return;
        }

        if (AttributeWorkbenchProjector.IsAttributeSection(Coordinator.State.ActiveSectionId))
        {
            AddAttributeRows();
            return;
        }

        if (Coordinator.State.ActiveCollectionEditor is { } collectionEditor)
        {
            AddCollectionRows(collectionEditor);
            return;
        }

        IReadOnlyList<SectionRowState> rows = Coordinator.State.ActiveSectionRows;
        _body.Add(NativeTheme.Eyebrow("Details"));
        if (rows.Count == 0)
        {
            _body.Add(NativeTheme.Body("Nothing to show here yet.", NativeTheme.Muted));
            return;
        }

        foreach (IGrouping<string, SectionRowState> group in rows
            .GroupBy(static row => BuildNavigation.GroupKey(row.Path), StringComparer.Ordinal)
            .OrderBy(static group => group.Key, StringComparer.CurrentCultureIgnoreCase))
        {
            string groupKey = group.Key;
            int count = group.Count();
            _body.Add(NativeTheme.NavigationRow(
                RunnerSessionCoordinator.HumanizeId(groupKey),
                count == 1 ? "1 detail" : $"{count} details",
                () => Navigation.PushAsync(new BuildValueGroupPage(Coordinator, _tabId, _title, groupKey))));
        }
    }

    private void AddLocationRows(WorkspaceLocationEditorState editor)
    {
        _body.Add(NativeTheme.Eyebrow("Locations"));
        if (editor.Items.Count == 0)
        {
            _body.Add(NativeTheme.Body("No locations are defined.", NativeTheme.Muted));
            return;
        }

        if (Coordinator.State.WorkspaceId is not { } workspaceId)
        {
            _body.Add(NativeTheme.Body("Location editing requires an active runner.", NativeTheme.Danger));
            return;
        }

        long contentRevision = Coordinator.State.ContentRevision;
        foreach (WorkspaceLocationItemState location in editor.Items)
        {
            string title = string.IsNullOrEmpty(location.Name) ? "Unnamed location" : location.Name;
            _body.Add(NativeTheme.NavigationRow(
                title,
                $"{HumanizeLocationKind(editor.Kind)} location",
                () => Navigation.PushAsync(new LocationRenamePage(
                    Coordinator,
                    workspaceId,
                    contentRevision,
                    editor.Kind,
                    location)),
                automationId: $"location-rename-open-{NormalizeAutomationToken(editor.Kind.ToString())}-{location.Id:N}"));
        }
    }

    private void AddConditionMonitorRows(ConditionMonitorEditorState editor)
    {
        _body.Add(NativeTheme.Eyebrow("Damage tracks"));
        foreach (ConditionMonitorTrackState track in editor.Tracks)
        {
            _body.Add(NativeTheme.NavigationRow(
                track.Label,
                $"{track.Filled} of {track.EditableMaximum} filled",
                () => Navigation.PushAsync(new ConditionMonitorEditPage(Coordinator, track.Track)),
                automationId: $"condition-monitor-{ConditionMonitorEditPage.Token(track.Track)}"));
        }

        if (!editor.CareerEditable)
        {
            _body.Add(NativeTheme.Body(
                "Damage is read-only until this runner enters career mode.",
                NativeTheme.Muted));
        }
    }

    private void AddQuickActions()
    {
        IReadOnlyList<SectionQuickActionDefinition> actions = SectionQuickActionCatalog.ForSection(
            Coordinator.Surface.ActiveRulesetId,
            Coordinator.State.ActiveSectionId);
        if (actions.Count == 0)
        {
            return;
        }

        _body.Add(NativeTheme.Eyebrow("Edit"));
        foreach (SectionQuickActionDefinition action in actions)
        {
            _body.Add(NativeTheme.NavigationRow(
                action.Label,
                action.IsPrimary ? "Primary action" : null,
                () => RunAsync(() => Coordinator.HandleUiControlAsync(action.ControlId)),
                automationId: $"section-quick-{NormalizeAutomationToken(action.ControlId)}"));
        }
    }

    private void AddCollectionRows(WorkspaceCollectionEditorState editor)
    {
        _body.Add(NativeTheme.Eyebrow("Entries"));
        if (editor.Items.Count == 0)
        {
            _body.Add(NativeTheme.Body("No entries yet. Use an action above to add one.", NativeTheme.Muted));
            return;
        }

        foreach (WorkspaceCollectionItemEditorState item in editor.Items)
        {
            string title = CollectionItemTitle(item.Label);
            string detail = item.Rating is { } rating
                ? $"Rating {rating.Value}"
                : item.Quantity is { } quantity
                    ? $"Quantity {quantity.Value}"
                    : $"Entry {item.Index + 1}";
            _body.Add(NativeTheme.NavigationRow(
                title,
                detail,
                () => Navigation.PushAsync(new CollectionItemEditorPage(Coordinator, item.Target)),
                automationId: $"collection-item-{NormalizeAutomationToken(editor.Kind.ToString())}-{NormalizeAutomationToken(item.Target.NestedItemId ?? item.Target.ItemId)}"));
        }
    }

    private void AddAttributeRows()
    {
        IReadOnlyList<AttributeWorkbenchRow> rows = AttributeWorkbenchProjector.BuildRows(
            Coordinator.State.ActiveSectionId,
            Coordinator.State.ActiveSectionJson ?? string.Empty);
        _body.Add(NativeTheme.Eyebrow("Attributes"));
        if (rows.Count == 0)
        {
            _body.Add(NativeTheme.Body("No attributes are available for this runner.", NativeTheme.Muted));
            return;
        }

        foreach (AttributeWorkbenchRow row in rows)
        {
            string detail = $"{row.TotalValue} · {row.MetatypeMin}-{row.MetatypeMax} · Aug {row.MetatypeAugMax}";
            _body.Add(NativeTheme.NavigationRow(
                row.DisplayName,
                detail,
                () => Navigation.PushAsync(new AttributeEditPage(Coordinator, row)),
                automationId: $"attribute-{NormalizeAutomationToken(row.AttributeName)}"));
        }
    }

    private static string NormalizeAutomationToken(string value)
        => new(value.Trim().ToLowerInvariant().Select(character => char.IsLetterOrDigit(character) ? character : '-').ToArray());

    private static string HumanizeLocationKind(WorkspaceLocationKind kind)
        => kind switch
        {
            WorkspaceLocationKind.Gear => "Gear",
            WorkspaceLocationKind.Weapon => "Weapon",
            WorkspaceLocationKind.Armor => "Armor",
            WorkspaceLocationKind.Vehicle => "Vehicle",
            _ => "Runner"
        };

    private static string CollectionItemTitle(string label)
    {
        int separator = label.IndexOf(" · ", StringComparison.Ordinal);
        return separator > 0 ? label[..separator] : label;
    }
}

public sealed class BuildValueGroupPage : NativePageBase
{
    private readonly string _tabId;
    private readonly string _groupKey;
    private readonly VerticalStackLayout _body = new()
    {
        Padding = new Thickness(20, 18, 20, 40),
        Spacing = 14
    };

    public BuildValueGroupPage(
        RunnerSessionCoordinator coordinator,
        string tabId,
        string sectionTitle,
        string groupKey) : base(coordinator)
    {
        _tabId = tabId;
        _groupKey = groupKey;
        Title = RunnerSessionCoordinator.HumanizeId(groupKey);
        ToolbarItems.Add(new ToolbarItem
        {
            Text = "Save",
            Command = new Command(async () => await RunAsync(() => Coordinator.SaveAsync()))
        });
        Content = new ScrollView { Content = _body };
        SemanticProperties.SetDescription(this, $"{sectionTitle}, {Title}");
    }

    protected override void Refresh()
    {
        _body.Clear();
        _body.Add(NativeTheme.Eyebrow(RunnerSessionCoordinator.HumanizeId(_tabId)));
        _body.Add(NativeTheme.Title(RunnerSessionCoordinator.HumanizeId(_groupKey)));

        SectionRowState[] rows = Coordinator.State.ActiveSectionRows
            .Where(row => string.Equals(BuildNavigation.GroupKey(row.Path), _groupKey, StringComparison.Ordinal))
            .ToArray();
        if (rows.Length == 0)
        {
            _body.Add(NativeTheme.Body("Nothing to show here yet.", NativeTheme.Muted));
            return;
        }

        VerticalStackLayout values = new() { Spacing = 13 };
        foreach (SectionRowState row in rows)
        {
            values.Add(NativeTheme.Metric(BuildNavigation.RowLabel(row.Path), row.Value));
        }
        _body.Add(NativeTheme.Card(values));
    }
}

internal static class BuildNavigation
{
    public static string GroupKey(string path)
    {
        string[] segments = (path ?? string.Empty)
            .Split('.', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return segments.Length > 1 ? segments[0] : "details";
    }

    public static string RowLabel(string path)
    {
        string[] segments = (path ?? string.Empty)
            .Split('.', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return RunnerSessionCoordinator.HumanizeId(segments.LastOrDefault() ?? "detail");
    }
}
