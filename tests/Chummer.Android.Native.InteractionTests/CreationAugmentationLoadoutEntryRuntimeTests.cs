using System.Globalization;
using Chummer.Android.Native;
using Chummer.Application.Characters;
using Chummer.Contracts.Characters;
using Chummer.Infrastructure.Workspaces;
using Chummer.Presentation.Overview;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;

internal static partial class AfterRunAuthorityHarness
{
    internal static async Task RunCreationAugmentationLoadoutEntryAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            var priorCulture = CultureInfo.CurrentUICulture;
            Window? window = null;
            CreationGearPage? page = null;
            var owners = new ControlledLinkedOwner();
            ManualLoadoutServiceProbe? purchases = null;
            await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners,
                creationFinalization: true, productionCreationOverview: true,
                loadoutDecorator: actual => purchases = new(actual, ui));
            try
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-GB");
                await runtime.Coordinator.InitializeAsync();
                await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
                PrepareActualFinalizationReadyContext(runtime, stopBeforeGear: true);

                // Complete ordinary Gear using the same real Core fixture lane
                // as Gear-forward tests; manual equipment is purchased below.
                var gear = runtime.Services.GetRequiredService<ICharacterCreationGearService>();
                var gearState = gear.Load(new(runtime.Id)).Value!;
                CharacterCreationGearSelection[] ordinaryGear =
                    [new("gear:c49a893a-d445-4aac-bec0-c8501cba4c2c", 1)];
                var gearPreview = gear.Preview(new(gearState.Binding, ordinaryGear)).Value!;
                var gearReceipt = gear.Confirm(new(gearPreview.Binding, ordinaryGear,
                    gearPreview.PreviewDigest, "augmentation-loadout-entry-gear", true));
                Require(gearReceipt.Outcome == CharacterCreationGearOutcomes.Applied,
                    "SETUP: actual ordinary Gear did not save.");
                var store = new FileWorkspaceStore(runtime.StateDirectory);
                var before = store.Get(runtime.Id).Value!;
                Require(before.Document.AuxiliaryState.CharacterCreationGearDraft?.Lines.Count == 1,
                    "SETUP: the saved fixture must contain ordinary Gear.");
                await HydrateFinalizationOwnerAsync(runtime, owners, before);

                var anchor = new ContentPage { AutomationId = "augmentation-loadout-entry-root" };
                var navigation = new NavigationPage(anchor);
                window = new Window(navigation);
                var presenter = new CharacterCreationGearInteractionPresenter(gear,
                    runtime.Services.GetRequiredService<IOwnerBoundCharacterCreationGearService>());

                async Task<CreationGearPage> OpenGearAsync()
                {
                    var opened = new CreationGearPage(runtime.Coordinator, presenter, runtime.Presenter);
                    await navigation.PushAsync(opened, animated: false);
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(opened, "OnAppearing")));
                    await ui.DrainDispatchedAsyncVoidAsync();
                    return opened;
                }

                page = await OpenGearAsync();
                var actualLoadout = runtime.Services.GetRequiredService<IOwnerBoundCharacterCreationLoadoutService>();
                var available = actualLoadout.Prepare(owners.Capture(), runtime.Id).Value!;
                CharacterCreationLoadoutCatalogOption Pick(string kind) => available.Inputs.Authority.Options
                    .Where(option => option.Kind == kind && option.IsSelectable && option.PricingIsExact
                        && option.AvailabilityIsExact && option.Blockers.Count == 0 && option.UnitCost > 0)
                    .OrderBy(option => option.UnitCost).ThenBy(option => option.OptionId, StringComparer.Ordinal).First();
                var weapon = Pick(CharacterCreationLoadoutKinds.Weapon);
                var armor = Pick(CharacterCreationLoadoutKinds.Armor);
                string Token(string id) => new(id.Select(c => char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : '-').ToArray());
                Button Control(string id) => CompletionPageControl<Button>(page!, id);
                void Select(CharacterCreationLoadoutCatalogOption option, int index, int quantity)
                {
                    CompletionPageControl<Picker>(page!, "creation-loadout-type").SelectedIndex = index;
                    var search = CompletionPageControl<SearchBar>(page!, "creation-loadout-search");
                    search.Text = option.Name;
                    ((ISearchBarController)search).OnSearchButtonPressed();
                    for (int count = 0; count < quantity; count++)
                        ((IButtonController)Control("creation-loadout-add-" + Token(option.OptionId))).SendClicked();
                }

                var setupFiles = CompletionFiles(runtime);
                // Category browsing must stay local and leave exact-name search available.
                var weaponOptions = available.Inputs.Authority.Options.Where(option =>
                    option.Kind == CharacterCreationLoadoutKinds.Weapon && option.IsSelectable
                    && option.PricingIsExact && option.AvailabilityIsExact && option.Blockers.Count == 0).ToArray();
                var categories = weaponOptions.GroupBy(option => option.Category, StringComparer.Ordinal).ToArray();
                Require(categories.Length > 1, "SETUP: category navigation needs multiple supported weapon categories.");
                Button[] CatalogButtons(string prefix) => MinimalVisible(page).OfType<Button>()
                    .Where(button => button.AutomationId?.StartsWith(prefix, StringComparison.Ordinal) == true).ToArray();
                void SearchLoadout(string text)
                {
                    var search = CompletionPageControl<SearchBar>(page!, "creation-loadout-search");
                    search.Text = text;
                    ((ISearchBarController)search).OnSearchButtonPressed();
                }
                void AssertCategoryRoot() => Require(
                    CatalogButtons("creation-loadout-category-").Length == categories.Length
                    && CatalogButtons("creation-loadout-add-").Length == 0,
                    "Weapon browsing must show categories instead of a flat item list.");
                AssertCategoryRoot();
                var category = categories.First(group => group.Key != weapon.Category);
                string categoryId = "creation-loadout-category-" + Token(category.Key);
                var categoryButton = Control(categoryId);
                Require(categoryButton.Text == $"{category.Key} · {category.Count()}",
                    "A category must show its supported item count.");
                ((IButtonController)categoryButton).SendClicked();
                var categoryItems = category.Select(option => "creation-loadout-add-" + Token(option.OptionId)).ToHashSet(StringComparer.Ordinal);
                var displayedItems = CatalogButtons("creation-loadout-add-");
                Require(displayedItems.Length > 0 && displayedItems.All(button => categoryItems.Contains(button.AutomationId!))
                    && CompletionPageControl<Label>(page!, "creation-loadout-count").Text == $"Items: {category.Count()}",
                    "Opening a category must show only its items and the full result count.");
                ((IButtonController)Control("creation-loadout-back-categories")).SendClicked();
                ((IButtonController)categoryButton).SendClicked();
                AssertCategoryRoot(); // A retained callback must not reopen an old category.
                ((IButtonController)Control(categoryId)).SendClicked();
                SearchLoadout(weapon.Name);
                Require(Control("creation-loadout-add-" + Token(weapon.OptionId)).IsEnabled
                    && CatalogButtons("creation-loadout-category-").Length == 0,
                    "Exact-name search must bypass the current category.");
                SearchLoadout("no-loadout-match-9d87c2");
                Require(CompletionPageControl<Label>(page!, "creation-loadout-empty").IsVisible
                    && CompletionPageControl<Label>(page!, "creation-loadout-count").Text == "Items: 0"
                    && CatalogButtons("creation-loadout-add-").Length == 0,
                    "An unmatched search must show an explicit empty result.");
                CompletionPageControl<SearchBar>(page!, "creation-loadout-search").Text = string.Empty;
                AssertCategoryRoot();
                ((IButtonController)Control(categoryId)).SendClicked();
                CompletionPageControl<Picker>(page!, "creation-loadout-type").SelectedIndex = 1;
                CompletionPageControl<Picker>(page!, "creation-loadout-type").SelectedIndex = 0;
                AssertCategoryRoot();
                SearchLoadout(weapon.Name);
                CompletionPageControl<Picker>(page!, "creation-loadout-type").SelectedIndex = 1;
                Require(string.IsNullOrEmpty(CompletionPageControl<SearchBar>(page!, "creation-loadout-search").Text),
                    "Switching equipment type must clear the search.");
                CompletionPageControl<Picker>(page!, "creation-loadout-type").SelectedIndex = 0;
                AssertCategoryRoot();
                Require(purchases!.ConfirmCalls == 0, "Category navigation must not dispatch a purchase.");
                AssertCompletionFilesUnchanged(runtime, setupFiles);
                Select(weapon, 0, 2);
                Select(armor, 1, 1);
                await ClickCompletionControlAsync(ui, Control("creation-loadout-preview"));
                Require(purchases!.ConfirmCalls == 0 && Control("creation-loadout-confirm").IsEnabled,
                    "SETUP: the combined weapon/armor preview must not dispatch a purchase.");
                AssertCompletionFilesUnchanged(runtime, setupFiles);
                await ClickCompletionControlAsync(ui, Control("creation-loadout-confirm"));
                await ui.DrainDispatchedAsyncVoidAsync();
                var saved = store.Get(runtime.Id).Value!;
                var draft = saved.Document.AuxiliaryState.CharacterCreationLoadoutDraft;
                Require(purchases.ConfirmCalls == 1 && saved.ContentRevision == before.ContentRevision + 1
                    && saved.SavedRevision == saved.ContentRevision && saved.Document.Content == before.Document.Content
                    && saved.Document.AuxiliaryState.CharacterCreationGearDraft?.Lines.Count == 1
                    && saved.Document.AuxiliaryState.CharacterCreationLoadoutReceipts?.Count == 1
                    && draft?.Selections.Weapons.Single().OptionId == weapon.OptionId
                    && draft.Selections.Weapons.Single().Quantity == 2
                    && draft.Selections.Armor.Single().OptionId == armor.OptionId
                    && draft.Selections.Armor.Single().Quantity == 1,
                    "SETUP: native confirmation must persist one receipt-owned weapon/armor basket.");

                IssuedPageLifecycle(page, "OnDisappearing");
                await navigation.PopAsync(animated: false);
                await HydrateFinalizationOwnerAsync(runtime, owners, saved);
                page = await OpenGearAsync();
                var correction = actualLoadout.Prepare(owners.Capture(), runtime.Id).Value;
                Require(correction?.Correction is not null,
                    "SETUP: the real saved manual loadout must support correction.");
                var savedFiles = CompletionFiles(runtime);
                string savedDigest = FinalizationDocumentDigest(saved);

                void AssertNoPurchaseOrMutation()
                {
                    Require(purchases.ConfirmCalls == 1
                        && FinalizationDocumentDigest(store.Get(runtime.Id).Value!) == savedDigest,
                        "A staged edit, canceled review or navigation dispatched a purchase or changed the character.");
                    AssertCompletionFilesUnchanged(runtime, savedFiles);
                }

                var savedEntry = Control("creation-gear-augmentations");
                Require(savedEntry.IsEnabled
                    && MinimalVisible(page).Count(row => row.AutomationId?.StartsWith("creation-loadout-remove-", StringComparison.Ordinal) == true) == 2
                    && Control("creation-loadout-reduce-" + Token(weapon.OptionId)).IsEnabled,
                    "An unchanged saved weapon/armor basket must enable Choose augmentations.");

                async Task AssertEntryBlockedAsync(string stage)
                {
                    var entry = Control("creation-gear-augmentations");
                    Require(!entry.IsEnabled, stage + ": unsaved weapon/armor choices enabled augmentations.");
                    // Controllers can deliver retained callbacks even after a
                    // re-render. Both the current and old entry must recheck.
                    ((IButtonController)entry).SendClicked();
                    ((IButtonController)savedEntry).SendClicked();
                    await ui.DrainDispatchedAsyncVoidAsync();
                    Require(navigation.Navigation.NavigationStack.Count == 2
                        && ReferenceEquals(navigation.Navigation.NavigationStack.Last(), page),
                        stage + ": an unsaved basket navigated to augmentations.");
                    AssertNoPurchaseOrMutation();
                }

                ((IButtonController)Control("creation-loadout-reduce-" + Token(weapon.OptionId))).SendClicked();
                await AssertEntryBlockedAsync("reduced-quantity");
                await ClickCompletionControlAsync(ui, Control("creation-loadout-preview"));
                var canceledConfirm = Control("creation-loadout-confirm");
                Require(canceledConfirm.IsEnabled && !Control("creation-gear-augmentations").IsEnabled,
                    "A prepared correction must keep augmentation entry disabled.");
                await ClickCompletionDisclosureAsync(ui, Control("creation-loadout-cancel"));
                await ClickCompletionControlAsync(ui, canceledConfirm);
                await AssertEntryBlockedAsync("canceled-review");

                ((IButtonController)Control("creation-loadout-remove-" + Token(armor.OptionId))).SendClicked();
                await AssertEntryBlockedAsync("removed-armor");
                ((IButtonController)Control("creation-loadout-remove-" + Token(weapon.OptionId))).SendClicked();
                Require(!MinimalVisible(page).Any(row => row.AutomationId?.StartsWith("creation-loadout-remove-", StringComparison.Ordinal) == true),
                    "Remove-all did not empty the displayed manual basket.");
                await AssertEntryBlockedAsync("removed-all");

                // Leave through the real Previous command without confirming;
                // a new page must reopen the persisted selections, not the edits.
                var previous = page.ToolbarItems.Single(item => item.AutomationId == "creation-review-previous-action");
                Require(previous.Command.CanExecute(null), "The saved ordinary Gear route cannot be left.");
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => previous.Command.Execute(null)));
                await ui.DrainDispatchedAsyncVoidAsync();
                Require(navigation.Navigation.NavigationStack.Count == 1 && ReferenceEquals(navigation.Navigation.NavigationStack.Last(), anchor),
                    "Previous did not discard the local page and return to its parent.");
                IssuedPageLifecycle(page, "OnDisappearing");
                AssertNoPurchaseOrMutation();
                page = await OpenGearAsync();
                Require(Control("creation-gear-augmentations").IsEnabled
                    && Control("creation-loadout-remove-" + Token(armor.OptionId)).IsEnabled
                    && Control("creation-loadout-reduce-" + Token(weapon.OptionId)).IsEnabled,
                    "Discard/reopen must restore saved quantities and augmentation entry.");
                await ClickCompletionControlAsync(ui, Control("creation-gear-augmentations"));
                Require(navigation.Navigation.NavigationStack.Count == 3
                    && navigation.Navigation.NavigationStack.Last() is CreationAugmentationPage,
                    "The restored Choose augmentations control did not open the real augmentation page.");
                AssertNoPurchaseOrMutation();
                IssuedPageLifecycle((CreationAugmentationPage)navigation.Navigation.NavigationStack.Last(), "OnDisappearing");
            }
            finally
            {
                if (page is not null) IssuedPageLifecycle(page, "OnDisappearing");
                if (window is not null) window.Page = null;
                CultureInfo.CurrentUICulture = priorCulture;
            }
        });
    }
}
