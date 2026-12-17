using Chummer.Presentation.Overview;

namespace Chummer.Android.Native;

public sealed class RosterFavoritesPage : NativePageBase
{
    private readonly VerticalStackLayout _body = new()
    {
        Padding = new Thickness(20, 20, 20, 36),
        Spacing = 16
    };

    public RosterFavoritesPage(RunnerSessionCoordinator coordinator) : base(coordinator)
    {
        Title = PhoneStrings.Get("RosterMetadata", "Favorites and recent runners");
        Content = new ScrollView { Content = _body };
    }

    protected override void Refresh()
    {
        _body.Clear();
        Label marker = NativeTheme.Eyebrow(Title);
        marker.AutomationId = "roster-favorites-page";
        _body.Add(marker);
        _body.Add(NativeTheme.Body(PhoneStrings.Get("FavoriteRecent", "Removing a favorite moves it to the top of Recent."), NativeTheme.Muted));

        OpenWorkspaceState? workspace = Coordinator.State.OpenWorkspaces.FirstOrDefault(item =>
            item.Id == Coordinator.State.WorkspaceId);
        if (workspace is null)
        {
            _body.Add(NativeTheme.Body(PhoneStrings.Get("FavoriteNeedsRunner", "Open a runner to manage favorites."), NativeTheme.Muted));
            return;
        }

        string name = !string.IsNullOrWhiteSpace(workspace.Alias)
            ? workspace.Alias
            : !string.IsNullOrWhiteSpace(workspace.Name) ? workspace.Name : "Runner";
        Switch favorite = new()
        {
            AutomationId = "roster-favorite-toggle",
            IsToggled = Coordinator.IsRosterFavorite(workspace)
        };
        favorite.Toggled += async (_, args) => await RunAsync(() => Coordinator.ToggleRosterFavoriteAsync(
            workspace,
            args.Value,
            Coordinator.RosterFavorites.Revision));

        Grid row = new()
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto)
            },
            ColumnSpacing = 12
        };
        VerticalStackLayout labels = new() { Spacing = 3 };
        labels.Add(NativeTheme.Title(name, 20));
        labels.Add(NativeTheme.Body(PhoneStrings.Get("FavoriteRunner", "Favorite"), NativeTheme.Muted));
        row.Add(labels);
        row.Add(favorite, 1);
        _body.Add(NativeTheme.Card(row));

        Button sortFavorites = NativeTheme.SecondaryButton(PhoneStrings.Get("FavoriteSort", "Sort favorites"));
        sortFavorites.AutomationId = "roster-sort-favorites";
        sortFavorites.Clicked += async (_, _) => await RunAsync(() => Coordinator.SortRosterAsync(
            Chummer.Contracts.Api.CharacterRosterSortTarget.Favorites,
            Coordinator.RosterFavorites.Revision));
        _body.Add(sortFavorites);

        Button sortRecent = NativeTheme.SecondaryButton(PhoneStrings.Get("RecentSort", "Sort recent runners"));
        sortRecent.AutomationId = "roster-sort-recent";
        sortRecent.Clicked += async (_, _) => await RunAsync(() => Coordinator.SortRosterAsync(
            Chummer.Contracts.Api.CharacterRosterSortTarget.Recent,
            Coordinator.RosterFavorites.Revision));
        _body.Add(sortRecent);

        _body.Add(NativeTheme.Body(PhoneStrings.Get("KeepRunner", "Removing a runner from a list keeps the saved character."), NativeTheme.Muted));

        Button removeFavorite = NativeTheme.SecondaryButton(PhoneStrings.Get("RemoveFavorite", "Remove from favorites"));
        removeFavorite.AutomationId = "roster-remove-favorite";
        removeFavorite.IsEnabled = Coordinator.IsRosterEntry(
            workspace,
            Chummer.Contracts.Api.CharacterRosterRemoveTarget.Favorites);
        removeFavorite.Clicked += async (_, _) => await RunAsync(() => Coordinator.RemoveRosterEntryAsync(
            workspace,
            Chummer.Contracts.Api.CharacterRosterRemoveTarget.Favorites,
            Coordinator.RosterFavorites.Revision));
        _body.Add(removeFavorite);

        Button removeRecent = NativeTheme.SecondaryButton(PhoneStrings.Get("RemoveRecent", "Remove from recent"));
        removeRecent.AutomationId = "roster-remove-recent";
        removeRecent.IsEnabled = Coordinator.IsRosterEntry(
            workspace,
            Chummer.Contracts.Api.CharacterRosterRemoveTarget.Recent);
        removeRecent.Clicked += async (_, _) => await RunAsync(() => Coordinator.RemoveRosterEntryAsync(
            workspace,
            Chummer.Contracts.Api.CharacterRosterRemoveTarget.Recent,
            Coordinator.RosterFavorites.Revision));
        _body.Add(removeRecent);
    }
}
