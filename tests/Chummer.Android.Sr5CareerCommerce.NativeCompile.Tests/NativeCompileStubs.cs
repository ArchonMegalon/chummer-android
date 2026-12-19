using Chummer.Contracts.Characters;
using Chummer.Contracts.Presentation;
using Chummer.Contracts.Workspaces;

namespace Chummer.Contracts.Workspaces
{
    public readonly record struct CharacterWorkspaceId(string Value);
    public sealed record WorkspaceDocument(string Content);
}

namespace Chummer.Contracts.Presentation
{
    public sealed record NavigationTabDefinition(
        string Id,
        string Label,
        string SectionId,
        string Scope,
        bool IsVisible,
        bool IsEnabled,
        string RulesetId);
}

namespace Chummer.Android.Native
{
    public sealed record CareerSocialEntry;
    public sealed record CompileProfile(bool Created);
    public sealed record CompileRules(string GameEdition);
    public sealed record CompileState(
        CompileProfile? Profile,
        CompileRules? Rules,
        CharacterWorkspaceId? WorkspaceId,
        bool IsDirty,
        long ContentRevision,
        long SavedRevision,
        string? ActiveSectionId,
        string? Error);
    public sealed record CompileSurface(IReadOnlyList<NavigationTabDefinition> NavigationTabs);

    public sealed class RunnerSessionCoordinator
    {
        public CompileState State { get; } = new(null, null, null, false, 0, 0, null, null);
        public CompileSurface Surface { get; } = new([]);
        public bool CanEnterCareerCyberwarePurchase => false;
        public bool CanEnterCareerCustomDrugRecipe => false;
        public bool CanEnterCareerVehicleWorkshop => false;
        public bool IsTabEnabled(NavigationTabDefinition tab) => tab.IsEnabled;
        public Task SelectTabAsync(string tabId) => Task.CompletedTask;
        internal Task<Sr5CareerCyberwarePurchaseSnapshot> LoadCareerCyberwarePurchaseAsync(CancellationToken token, Func<bool> current)
            => Task.FromResult(LoadCareerCyberwarePurchase());
        internal Task<Sr5CareerCustomDrugRecipeSnapshot> LoadCareerCustomDrugRecipeAsync(CancellationToken token, Func<bool> current)
            => Task.FromResult(LoadCareerCustomDrugRecipe());
        public Sr5CareerCyberwarePurchaseSnapshot LoadCareerCyberwarePurchase()
            => Sr5CareerCyberwarePurchaseSnapshot.Blocked(
                default,
                CharacterCyberwarePurchaseBlockers.SourceAuthorityUnavailable);
        public Sr5CareerCyberwarePurchaseSnapshot UpdateCareerCyberwarePurchaseSelection(
            Sr5CareerCyberwarePurchaseSnapshot expected,
            CharacterCyberwarePurchaseSelection selection) => LoadCareerCyberwarePurchase();
        public Sr5CareerCyberwarePurchaseSnapshot ReviewCareerCyberwarePurchase(Sr5CareerCyberwarePurchaseSnapshot expected)
            => LoadCareerCyberwarePurchase();
        public Task<Sr5CareerCyberwarePurchaseSnapshot> ConfirmCareerCyberwarePurchaseAsync(Sr5CareerCyberwarePurchaseSnapshot expected)
            => Task.FromResult(LoadCareerCyberwarePurchase());
        public Task<Sr5CareerCyberwarePurchaseSnapshot> UndoCareerCyberwarePurchaseAsync(Sr5CareerCyberwarePurchaseSnapshot expected)
            => Task.FromResult(LoadCareerCyberwarePurchase());
        public Sr5CareerCyberwarePurchaseSnapshot ReopenCareerCyberwarePurchase(Sr5CareerCyberwarePurchaseSnapshot expected)
            => LoadCareerCyberwarePurchase();
        public Sr5CareerCustomDrugRecipeSnapshot LoadCareerCustomDrugRecipe()
            => Sr5CareerCustomDrugRecipeSnapshot.Blocked(
                default,
                CharacterCustomDrugBlockers.AuthorityUnavailable);
        public Sr5CareerCustomDrugRecipeSnapshot UpdateCareerCustomDrugRecipeSelection(
            Sr5CareerCustomDrugRecipeSnapshot expected,
            CharacterCustomDrugSelection selection) => LoadCareerCustomDrugRecipe();
        public Sr5CareerCustomDrugRecipeSnapshot ReviewCareerCustomDrugRecipe(Sr5CareerCustomDrugRecipeSnapshot expected)
            => LoadCareerCustomDrugRecipe();
        public Task<Sr5CareerCustomDrugRecipeSnapshot> ConfirmCareerCustomDrugRecipeAsync(Sr5CareerCustomDrugRecipeSnapshot expected)
            => Task.FromResult(LoadCareerCustomDrugRecipe());
        public Task<Sr5CareerCustomDrugRecipeSnapshot> UndoCareerCustomDrugRecipeAsync(Sr5CareerCustomDrugRecipeSnapshot expected)
            => Task.FromResult(LoadCareerCustomDrugRecipe());
        public Sr5CareerCustomDrugRecipeSnapshot ReopenCareerCustomDrugRecipe(Sr5CareerCustomDrugRecipeSnapshot expected)
            => LoadCareerCustomDrugRecipe();
        public CareerSocialEntry? CaptureCareerSocialEntry() => null;
        public bool IsCareerSocialEntryCurrent(CareerSocialEntry entry) => false;
        public Sr5CareerVehicleWorkshopSnapshot UpdateCareerVehicleWorkshopName(
            Sr5CareerVehicleWorkshopSnapshot displayed, string? name, CareerSocialEntry? entry,
            Func<bool> currentPage) => LoadCareerVehicleWorkshop();
        public Sr5CareerVehicleWorkshopSnapshot ReviewCareerVehicleWorkshop(
            Sr5CareerVehicleWorkshopSnapshot displayed, string? name, CareerSocialEntry? entry,
            Func<bool> currentPage) => LoadCareerVehicleWorkshop();
        public Sr5CareerVehicleWorkshopSnapshot EditCareerVehicleWorkshopReview(
            Sr5CareerVehicleWorkshopSnapshot displayed, CareerSocialEntry? entry,
            Func<bool> currentPage) => LoadCareerVehicleWorkshop();
        public Task<Sr5CareerVehicleWorkshopSnapshot> ConfirmCareerVehicleWorkshopAsync(
            Sr5CareerVehicleWorkshopSnapshot displayed, CareerSocialEntry entry, Func<bool> currentPage)
            => Task.FromResult(LoadCareerVehicleWorkshop());
        public Sr5CareerVehicleWorkshopSnapshot LoadCareerVehicleWorkshop()
            => Sr5CareerVehicleWorkshopSnapshot.Blocked(
                default,
                CharacterVehicleWorkshopBlockers.SourceAuthorityUnavailable);
        public Sr5CareerVehicleWorkshopSnapshot UpdateCareerVehicleWorkshopSelection(
            CharacterVehicleWorkshopSelection selection) => LoadCareerVehicleWorkshop();
        public Sr5CareerVehicleWorkshopSnapshot ReviewCareerVehicleWorkshop()
            => LoadCareerVehicleWorkshop();
        public Task<Sr5CareerVehicleWorkshopSnapshot> ConfirmCareerVehicleWorkshopAsync()
            => Task.FromResult(LoadCareerVehicleWorkshop());
        public Task<Sr5CareerVehicleWorkshopSnapshot> UndoCareerVehicleWorkshopAsync()
            => Task.FromResult(LoadCareerVehicleWorkshop());
        public Sr5CareerVehicleWorkshopSnapshot ReopenCareerVehicleWorkshop()
            => LoadCareerVehicleWorkshop();
    }

    public static class Sr5CareerCyberwarePurchaseService
    {
        public static CharacterCyberwarePurchaseSelection EmptySelection { get; } = new(
            new CharacterCyberwareSourceId(Guid.Empty),
            new CharacterCyberwareGradeId(Guid.Empty),
            0,
            0,
            false,
            0m,
            false);
    }

    public static class Sr5CareerCustomDrugRecipeService
    {
        public static CharacterCustomDrugSelection EmptySelection { get; } = new(
            string.Empty,
            new CharacterCustomDrugGradeId(Guid.Empty),
            1m,
            false,
            false,
            0m,
            []);
    }

    public static class Sr5CareerVehicleWorkshopService
    {
        public static CharacterVehicleWorkshopSelection EmptySelection { get; } = new(
            new CharacterVehicleChassisSourceId(Guid.Empty),
            new CharacterVehicleInstanceId(Guid.Empty),
            string.Empty,
            string.Empty,
            [],
            []);
    }

    public abstract class NativePageBase : ContentPage
    {
        protected NativePageBase(RunnerSessionCoordinator coordinator)
            => Coordinator = coordinator;
        protected RunnerSessionCoordinator Coordinator { get; }
        protected abstract void Refresh();
        protected long CaptureAppearanceGeneration() => 1;
        protected bool IsCurrentAppearanceGeneration(long generation) => generation == 1;
        protected async Task RunAsync(Func<Task> action) => await action();
        protected async Task RunWithConditionalRefreshAsync(Func<Task<bool>> action) => await action();
        protected new Task<bool> DisplayAlertAsync(
            string title,
            string message,
            string accept,
            string cancel) => Task.FromResult(false);
        protected new Task DisplayAlertAsync(string title, string message, string cancel)
            => Task.CompletedTask;
    }

    public sealed class BuildSectionPage : ContentPage
    {
        public BuildSectionPage(
            RunnerSessionCoordinator coordinator,
            string tabId,
            string title)
        {
            _ = coordinator;
            _ = tabId;
            Title = title;
        }
    }
}
