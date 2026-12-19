using System.Globalization;
using System.Reflection;
using Chummer.Android.Native;
using Chummer.Application.Characters;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;
using Chummer.Infrastructure.Workspaces;
using Chummer.Presentation.Overview;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui;
using Microsoft.Maui.Controls;

internal static partial class AfterRunAuthorityHarness
{
    internal static async Task RunGearBasketRenderingAsync(string contentRoot)
    {
        await VerifyGearBasketAsync(contentRoot, saved: false);
        await VerifyGearBasketAsync(contentRoot, saved: true);
        foreach (string locale in new[] { "en-GB", "de-AT", "es-MX" })
            Require(CreationFlowStrings.Get("Gear.AvailableCatalog", "missing", CultureInfo.GetCultureInfo(locale)) != "missing",
                "Missing available-catalog resource: " + locale);
        Console.WriteLine("PASS Gear basket rendering: fresh and saved, filtered Micro-Transceiver, quantities, explicit review, stable catalog, no writes and stale-owner rejection");
    }

    private static async Task VerifyGearBasketAsync(string contentRoot, bool saved)
    {
        var owners = new ControlledLinkedOwner();
        await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners,
            creationFinalization: true, productionCreationOverview: true);
        var before = PrepareActualFinalizationReadyContext(runtime, stopBeforeGear: !saved);
        await HydrateFinalizationOwnerAsync(runtime, owners, before);
        var store = new FileWorkspaceStore(runtime.StateDirectory);
        var gear = new CharacterCreationGearInteractionPresenter(
            runtime.Services.GetRequiredService<ICharacterCreationGearService>(),
            runtime.Services.GetRequiredService<IOwnerBoundCharacterCreationGearService>());
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            var page = new CreationGearPage(runtime.Coordinator, gear, runtime.Presenter);
            var type = typeof(CreationGearPage);
            _ = new NavigationPage(page);
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
            var load = (CharacterCreationGearInteractionLoadResult)type.GetField("_loaded", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!;
            var state = load.State ?? throw new InvalidOperationException("Actual Gear authority unavailable.");
            const string flashlight = "gear:c49a893a-d445-4aac-bec0-c8501cba4c2c";
            const string prefix = "creation-gear-basket-gear-c49a893a-d445-4aac-bec0-c8501cba4c2c";
            Button Button(string id) => MinimalVisible(page).OfType<Button>().Single(item => item.AutomationId == id);
            var copy = AndroidSurfaceStrings.Resolve();
            string[] BudgetText()
            {
                var header = MinimalVisible(page).OfType<Border>().Single(x => x.AutomationId == "creation-gear-saved-draft");
                return MinimalVisible(header).OfType<Label>().Select(label => label.Text ?? "").ToArray();
            }
            var openingBudget = BudgetText();
            Require(openingBudget.Contains(copy["Gear.BasketCost"]), "The initial basket price is missing.");
            void CheckPendingBudget(int lines)
            {
                string[] header = BudgetText();
                int index = Array.IndexOf(header, copy["Common.Lines"]);
                Require(index >= 0 && index + 1 < header.Length && header[index + 1] == lines.ToString(copy.DisplayCulture)
                    && header.Contains(copy["Gear.CoreWillCalculate"])
                    && !header.Contains(copy["Gear.BasketCost"]) && !header.Contains(copy["Common.Remaining"])
                    && !header.Contains(CreationFlowStrings.Get("Gear.SavedBasket", "missing")),
                    "The budget must count draft lines and withhold saved amounts until review.");
            }
            SearchBar Search() => MinimalVisible(page).OfType<SearchBar>().Single(item => item.AutomationId == "creation-gear-search");
            var search = Search();
            var catalog = MinimalVisible(page).OfType<Button>()
                .Where(item => item.AutomationId?.StartsWith("creation-gear-catalog-", StringComparison.Ordinal) == true).ToArray();
            const int pageSize = 12;
            string CatalogId(CharacterCreationGearCatalogOption option) => "creation-gear-catalog-"
                + new string(option.OptionId.Select(c => char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : '-').ToArray());
            bool Available(CharacterCreationGearCatalogOption option) => option.IsSelectable && option.PricingIsExact
                && option.AvailabilityIsExact && option.Blockers.Count == 0;
            var eligible = state.Authority.Options.Where(Available)
                .OrderBy(option => CreationFlowStrings.Get("Gear.Type." + option.Category, option.Category),
                    StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(option => option.Name, StringComparer.Ordinal)
                .ThenBy(option => option.OptionId, StringComparer.Ordinal).ToArray();
            Require(state.Authority.Options.Any(option => !Available(option)), "SETUP: real catalog has no blocked options.");
            Require(eligible.Length > pageSize && Button("creation-gear-catalog-next").IsEnabled,
                "The full equipment catalog must have another page.");
            Require(catalog.Where(button => button.AutomationId is not
                    ("creation-gear-catalog-next" or "creation-gear-catalog-previous"))
                .Select(button => button.AutomationId).SequenceEqual(eligible.Take(pageSize).Select(CatalogId)),
                "Catalog does not show exactly the first page of Core-eligible equipment.");
            Require(!MinimalVisible(page).OfType<Label>().Any(label => label.Text?.Contains("creation-gear-", StringComparison.Ordinal) == true),
                "Catalog exposes internal rejection codes.");
            var availableCheck = type.GetMethod("IsCatalogOptionAvailable", BindingFlags.Static | BindingFlags.NonPublic)!;
            var valid = eligible.First();
            foreach (var unavailable in new[] { valid with { IsSelectable = false }, valid with { PricingIsExact = false },
                         valid with { AvailabilityIsExact = false }, valid with { Blockers = [CharacterCreationGearBlockers.AvailabilityExceeded] } })
                Require(!(bool)availableCheck.Invoke(null, [unavailable])!, "Catalog admitted an ineligible or inexact row.");
            void Set(int quantity) => type.GetMethod("UpdateQuantity", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(page, [state, flashlight, quantity]);
            void StableCatalog()
            {
                Require(ReferenceEquals(search, Search())
                    && catalog.SequenceEqual(MinimalVisible(page).OfType<Button>()
                        .Where(item => item.AutomationId?.StartsWith("creation-gear-catalog-", StringComparison.Ordinal) == true)),
                    "Basket-only change rebuilt the catalog/search native controls.");
                Require(FinalizationDocumentDigest(store.Get(runtime.Id).Value!) == FinalizationDocumentDigest(before),
                    "Browsing or quantity edits wrote a workspace without confirmation.");
            }
            Set(1);
            StableCatalog();
            var oldIncrement = Button(prefix + "-increment");
            ((IButtonController)oldIncrement).SendClicked();
            StableCatalog();
            var basket = (Dictionary<string, int>)type.GetField("_basket", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!;
            Require(basket[flashlight] == 2 && Button("creation-gear-preview").IsEnabled,
                "Increment did not update the pending basket and preview admission.");
            Set(state.Authority.MaximumQuantityPerLine);
            StableCatalog();
            Require(!Button(prefix + "-increment").IsEnabled, "Maximum quantity left increment enabled.");
            ((IButtonController)oldIncrement).SendClicked();
            Require(((Dictionary<string, int>)type.GetField("_basket", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!)[flashlight]
                == state.Authority.MaximumQuantityPerLine, "Detached quantity control overwrote a newer basket.");
            var retained = Button(prefix + "-remove");
            ((IButtonController)retained).SendClicked();
            StableCatalog();
            void EmptyBasket()
            {
                Require(BudgetText().SequenceEqual(openingBudget), "Undoing an edit lost the original budget.");
                Require(MinimalVisible(page).Any(item => item.AutomationId == "creation-gear-basket-empty"),
                    "Removing the last item did not restore the empty basket.");
                if (!saved)
                {
                    Require(Button("creation-gear-preview").IsEnabled,
                        "A new runner must be able to review an empty basket.");
                    return;
                }
                var next = page.ToolbarItems.Single(item => item.AutomationId == "creation-review-next-action");
                Require(next.Text == CreationFlowStrings.Get("Gear.ContinueNext", "missing")
                    && next.Command?.CanExecute(next.CommandParameter) == true
                    && !MinimalVisible(page).Any(item => item.AutomationId == "creation-gear-preview"),
                    "An unchanged saved basket must offer Continue without another review.");
            }
            EmptyBasket();
            var selectable = catalog.First(button => button.IsEnabled
                && button.AutomationId is not ("creation-gear-catalog-next" or "creation-gear-catalog-previous"));
            var option = state.Authority.Options.Single(option => selectable.AutomationId
                == "creation-gear-catalog-" + new string(option.OptionId.Select(c => char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : '-').ToArray()));
            type.GetMethod("UpdateQuantity", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(page, [state, option.OptionId, state.Authority.MaximumQuantityPerLine]);
            StableCatalog();
            Require(!selectable.IsEnabled, "Retained catalog row ignored its quantity limit.");
            type.GetMethod("UpdateQuantity", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(page, [state, option.OptionId, 0]);
            StableCatalog();
            Require(selectable.IsEnabled, "Removing a line did not re-enable its catalog row.");
            var applyFilter = type.GetMethod("ApplyFilter", BindingFlags.Instance | BindingFlags.NonPublic)!;
            applyFilter.Invoke(page, ["not-a-real-gear-item-7cf"]);
            Require(!MinimalVisible(page).OfType<Button>().Any(button => button.AutomationId?.StartsWith("creation-gear-catalog-", StringComparison.Ordinal) == true
                && button.AutomationId is not ("creation-gear-catalog-next" or "creation-gear-catalog-previous")),
                "Empty filtered catalog invented a selectable row.");
            applyFilter.Invoke(page, [string.Empty]);
            Require(MinimalVisible(page).OfType<Button>().Where(button => button.AutomationId?.StartsWith("creation-gear-catalog-", StringComparison.Ordinal) == true
                    && button.AutomationId is not ("creation-gear-catalog-next" or "creation-gear-catalog-previous"))
                .Select(button => button.AutomationId).SequenceEqual(eligible.Take(pageSize).Select(CatalogId)),
                "Clearing the search lost eligible rows or restored unavailable rows.");
            // Exercise the same search and catalog button a player uses, without saving.
            const string searchTerm = "Micro-Transceiver";
            var transceiver = eligible.Single(item => item.Name == searchTerm);
            string catalogId = CatalogId(transceiver);
            string line = catalogId.Replace("creation-gear-catalog-", "creation-gear-basket-", StringComparison.Ordinal);
            search.Text = searchTerm;
            await page.SearchRefresh;
            ((ISearchBarController)search).OnSearchButtonPressed();
            var add = MinimalVisible(page).OfType<Button>().Single(item =>
                item.AutomationId?.StartsWith("creation-gear-catalog-gear-", StringComparison.Ordinal) == true);
            Require(add.AutomationId == catalogId && add.IsEnabled,
                "The Micro-Transceiver search must return the actual available catalog row.");
            string Marker() => MinimalVisible(page).OfType<Label>().Single(item =>
                item.AutomationId == add.AutomationId + "-value").Text!;
            string initialDescription = SemanticProperties.GetDescription(add)!;
            Require(Marker() == "+" && initialDescription.Contains(searchTerm),
                "Unselected equipment needs an add affordance and its original accessible name.");
            void CheckLine(int expected)
            {
                CheckPendingBudget(1);
                var card = MinimalVisible(page).OfType<Border>().Single(item => item.AutomationId == line);
                Require(MinimalVisible(card).OfType<Label>().Any(label => label.Text == expected.ToString(CultureInfo.InvariantCulture))
                    && !MinimalVisible(page).Any(item => item.AutomationId == "creation-gear-basket-empty")
                    && Button("creation-gear-preview").IsEnabled
                    && Marker() == "×" + expected.ToString(CultureInfo.InvariantCulture)
                    && SemanticProperties.GetDescription(add) ==
                        $"{initialDescription}. {AndroidSurfaceStrings.Resolve()["Gear.Quantity"]} {expected}"
                    && ReferenceEquals(search, Search()) && ReferenceEquals(add, Button(add.AutomationId!)),
                    "Editing a filtered item lost its quantity, review action, search field or catalog row.");
            }
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)add).SendClicked()));
            CheckLine(1);
            ((IButtonController)Button(line + "-increment")).SendClicked();
            CheckLine(2);
            ((IButtonController)Button(line + "-decrement")).SendClicked();
            CheckLine(1);
            ((IButtonController)Button(line + "-remove")).SendClicked();
            EmptyBasket();
            Require(Marker() == "+" && SemanticProperties.GetDescription(add) == initialDescription,
                "Removing equipment left an old quantity in the catalog or accessibility description.");
            if (!saved)
            {
                var category = MinimalVisible(page).OfType<Button>().FirstOrDefault(item =>
                    item.AutomationId?.StartsWith("creation-loadout-category-", StringComparison.Ordinal) == true);
                if (category is not null) ((IButtonController)category).SendClicked();
                var weapon = MinimalVisible(page).OfType<Button>().First(item => item.IsEnabled
                    && item.AutomationId?.StartsWith("creation-loadout-add-", StringComparison.Ordinal) == true);
                ((IButtonController)weapon).SendClicked();
                CheckPendingBudget(0);
                ((IButtonController)Button(weapon.AutomationId!.Replace("loadout-add-", "loadout-remove-", StringComparison.Ordinal))).SendClicked();
                EmptyBasket();
            }
            RequireSameRewardDocument(before, store.Get(runtime.Id).Value!);
            owners.Set(ContactsOwnerA);
            owners.Set(ContactsOwnerB);
            Set(1);
            Require(!((Dictionary<string, int>)type.GetField("_basket", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!).ContainsKey(flashlight),
                "A stale account display edited the replacement account's basket.");
            IssuedPageLifecycle(page, "OnDisappearing");
        });
    }

    internal static async Task RunGearSaveFeedbackAsync(string contentRoot)
    {
        foreach (string scenario in new[] { "local", "linked", "owner-aba", "lost-reply", "failed-refresh" })
        {
            var owners = new ControlledLinkedOwner();
            await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners,
                creationFinalization: true, productionCreationOverview: true);
            var before = PrepareActualFinalizationReadyContext(runtime);
            var store = new FileWorkspaceStore(runtime.StateDirectory);
            bool linked = scenario != "local";
            if (linked)
            {
                CloneFinalizationRecordFixture(runtime, ContactsOwnerA, before);
                Require(store.Delete(runtime.Id, before.ContentRevision).Success,
                    "SETUP: temporary legacy fixture could not be removed.");
                owners.Set(ContactsOwnerA);
            }
            await HydrateFinalizationOwnerAsync(runtime, owners, before);
            WorkspaceStoredDocument Read() => (linked ? store.Get(ContactsOwnerA, runtime.Id) : store.Get(runtime.Id)).Value!;
            var actual = new CharacterCreationGearInteractionPresenter(
                runtime.Services.GetRequiredService<ICharacterCreationGearService>(),
                runtime.Services.GetRequiredService<IOwnerBoundCharacterCreationGearService>());
            var original = runtime.Coordinator.State;
            var prepared = actual.Prepare(original, [new("gear:c49a893a-d445-4aac-bec0-c8501cba4c2c", 1)]).PreparedPreview
                ?? throw new InvalidOperationException("SETUP: actual Flashlight preview unavailable.");
            using var release = new ManualResetEventSlim();
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var probe = new GearSaveFeedbackProbe(actual, scenario, () =>
            {
                entered.TrySetResult();
                Require(release.Wait(TimeSpan.FromSeconds(10)), "Test did not release Gear confirmation.");
            });
            using var ui = new IssuedPageUiContext();
            await ui.RunAsync(async () =>
            {
                probe.UiThread = Environment.CurrentManagedThreadId;
                var page = new CreationGearPreviewPage(runtime.Coordinator, probe, runtime.Presenter,
                    prepared, AndroidSurfaceStrings.Resolve(), original);
                var navigation = new NavigationPage(page);
                var window = new Window(navigation);
                var type = typeof(CreationGearPreviewPage);
                void Render() => type.GetMethod("Refresh", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, null);
                var body = (VerticalStackLayout)((ScrollView)page.Content!).Content!;
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                Render();
                var button = body.Children.OfType<Button>().Single(row => row.AutomationId == "creation-gear-confirm");
                var authority = body.Children.OfType<Label>().Single(row => row.AutomationId == "creation-gear-confirm-authority");
                Require(button.IsEnabled, "Actual issued Gear preview cannot confirm.");
                var controls = body.Children.ToArray();
                Task pending = ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked());
                ActivityIndicator? progress = null;
                try
                {
                    await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                    Require(!button.IsEnabled && body.Children.SequenceEqual(controls),
                        "Pending Gear save replaced its issued controls or left Confirm enabled.");
                    Require(button.Text == CreationFlowStrings.Get("Gear.Saving", "Saving gear…")
                        && authority.Text == CreationFlowStrings.Get("Gear.SavingDetail", "Saving your equipment choices. Please wait…")
                        && authority.TextColor == NativeTheme.Muted,
                        "Pending Gear save is falsely presented as stale or failed.");
                    progress = body.Children.OfType<ActivityIndicator>().Single(row => row.AutomationId == "creation-gear-save-progress");
                    Require(progress.IsVisible && progress.IsRunning, "Pending Gear save has no visible activity indicator.");
                    var heartbeat = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    ui.Post(_ => heartbeat.SetResult(), null);
                    await heartbeat.Task.WaitAsync(TimeSpan.FromSeconds(2));
                    Render();
                    Require(body.Children.SequenceEqual(controls), "Coordinator refresh rebuilt a valid pending preview.");
                    ((IButtonController)button).SendClicked();
                    Require(probe.ConfirmCalls == 1, "Duplicate tap dispatched a second save.");
                    if (scenario == "owner-aba")
                    {
                        owners.Set(ContactsOwnerB);
                        Render();
                        Require(!body.Children.OfType<Border>().Any() && !body.Children.OfType<Button>().Any(),
                            "Pending display exposed the original account's preview after owner change.");
                        owners.Set(ContactsOwnerA);
                        Render();
                        Require(!body.Children.OfType<Border>().Any(), "Owner A→B→A revived the original preview.");
                    }
                }
                finally
                {
                    release.Set();
                    await pending.WaitAsync(TimeSpan.FromSeconds(20));
                }
                Render();
                Require(progress is { IsRunning: false, IsVisible: false }, "Completed save left its spinner active.");
                ((IButtonController)button).SendClicked();
                await ui.DrainDispatchedAsyncVoidAsync();
                Require(probe.ConfirmCalls == 1, "Retained button replayed a terminal save.");
                var after = Read();
                if (scenario == "owner-aba")
                {
                    Require(FinalizationDocumentDigest(after) == FinalizationDocumentDigest(before)
                        && !body.Children.OfType<Border>().Any(), "Stale owner saved or exposed a result.");
                }
                else
                {
                    Require(after.ContentRevision == before.ContentRevision + 1 && after.SavedRevision == after.ContentRevision
                        && after.Document.Content == before.Document.Content && owners.ActiveLeases == 0,
                        "Gear did not persist exactly one auxiliary checkpoint.");
                    bool hasReceipt = body.Children.OfType<Border>().Any(row => row.AutomationId == "creation-gear-confirm-receipt");
                    Require(hasReceipt == (scenario != "lost-reply"), "Known/uncertain receipt display is incorrect.");
                    MinimalRequireNoMachineValues(page);
                    if (scenario == "failed-refresh")
                        Require(((VerticalStackLayout)body.Children.OfType<Border>().Single(row => row.AutomationId == "creation-gear-confirm-receipt").Content!)
                            .Children.OfType<Label>().Any(row => row.Text == CreationFlowStrings.Get("Purchases.SavedReopen", "Saved. Reopen the character to refresh this view.")),
                            "Known commit with failed refresh lost its reopen guidance.");
                    if (scenario == "lost-reply")
                        Require(body.Children.OfType<Button>().All(row => !row.IsEnabled)
                            && body.Children.OfType<Border>().Any(row => row.Content is Label label
                                && label.AutomationId == "creation-gear-confirm-failed"),
                            "Uncertain reply permitted retry or hid its warning.");
                    await HydrateFinalizationOwnerAsync(runtime, owners, after);
                    var cold = actual.LookupReceipt(runtime.Coordinator.State, prepared.IdempotencyKey);
                    Require(cold.Receipt is { } receipt && CreationGearPhoneAuthority.ReceiptMatches(prepared, receipt)
                        && CreationGearPhoneAuthority.RefreshedStateMatches(prepared, receipt, actual.Load(runtime.Coordinator.State).State!)
                        && FinalizationDocumentDigest(Read()) == FinalizationDocumentDigest(after),
                        "Cold reopen failed to recover exact saved Gear without another mutation.");
                }
                Require(!linked || !store.Get(runtime.Id).Success, "Scoped save created a hidden legacy workspace.");
            });
            Console.WriteLine("PASS Gear save feedback " + scenario + ": real Core, UI heartbeat, stable controls, one submission and cold recovery");
        }
        foreach (string locale in new[] { "en-GB", "de-AT", "es-MX" })
            foreach (string key in new[] { "Gear.Saving", "Gear.SavingDetail" })
                Require(CreationFlowStrings.Get(key, "missing", CultureInfo.GetCultureInfo(locale)) != "missing",
                    "Missing save-feedback resource: " + locale + "/" + key);
    }

    private sealed class GearSaveFeedbackProbe(ICharacterCreationGearInteractionPresenter inner, string scenario,
        Action wait) : ICharacterCreationGearInteractionPresenter
    {
        public int UiThread { get; set; }
        public int ConfirmCalls { get; private set; }
        public CharacterCreationGearInteractionLoadResult Load(CharacterOverviewState overview)
        {
            if (ConfirmCalls > 0 && scenario == "failed-refresh") throw new IOException("Synthetic post-commit read failure.");
            return inner.Load(overview);
        }
        public CharacterCreationGearInteractionPrepareResult Prepare(CharacterOverviewState overview,
            IReadOnlyList<CharacterCreationGearSelection> basket) => inner.Prepare(overview, basket);
        public CharacterCreationGearInteractionConfirmResult Confirm(CharacterOverviewState overview,
            CharacterCreationGearConfirmation confirmation)
        {
            Require(Environment.CurrentManagedThreadId != UiThread, "Gear persistence ran on the UI thread.");
            ConfirmCalls++;
            wait();
            var result = inner.Confirm(overview, confirmation);
            if (scenario == "lost-reply") throw new IOException("Synthetic lost reply after actual commit.");
            return result;
        }
        public CharacterCreationGearInteractionReceiptLookupResult LookupReceipt(CharacterOverviewState overview,
            string idempotencyKey) => inner.LookupReceipt(overview, idempotencyKey);
    }
}
