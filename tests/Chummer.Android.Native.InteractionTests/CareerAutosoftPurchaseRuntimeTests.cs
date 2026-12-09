using System.Globalization;
using System.Reflection;
using System.Text.Json;
using Chummer.Android.Native;
using Chummer.Contracts.Characters;
using Microsoft.Maui.Controls;

// Model cases are explicitly UI-only. RunJourneyAsync requires a real loaded
// Career runner and the production catalog/service; it never invents eligibility.
internal static class CareerAutosoftPurchaseRuntimeTests
{
    private static void Need([System.Diagnostics.CodeAnalysis.DoesNotReturnIf(false)] bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
        Console.WriteLine("PASS " + message);
    }

    internal static void VerifyInput(CharacterCareerGearPurchaseCatalogRow row)
    {
        var choice = row.AutosoftChoices!.First();
        var host = row.AutosoftHosts!.First();
        var empty = CareerGearPurchaseInput.From(row);
        Need(!empty.TryValues(out _, out _), "Typed input requires intentional target and device selections.");
        Need(!(empty with { Autosoft = choice }).TryValues(out _, out _), "Target alone does not choose an RCC implicitly.");
        var selected = empty with { Autosoft = choice, AutosoftHost = host };
        Need(selected.TryValues(out _, out _), "Exact current typed choices reach Core validation.");
        Need(!(selected with { AutosoftHost = host with { GearId = Guid.NewGuid() } }).TryValues(out _, out _),
            "A same-name unlisted device is rejected by input admission.");
        Need(!(selected with { Autosoft = choice with { SourceId = Guid.NewGuid() } }).TryValues(out _, out _),
            "A same-name unlisted target is rejected by input admission.");
        Need(!(selected with { Rating = row.Ratings!.Maximum + 1 }).TryValues(out _, out _),
            "A rating absent from Core's catalog is rejected.");
        var updatedHost = host with { Fingerprint = new string('a', 64) };
        var updatedChoice = choice with { AuthorityDigest = new string('b', 64) };
        var refreshed = row with { AutosoftChoices = [updatedChoice], AutosoftHosts = [updatedHost] };
        var rebound = selected.Rebind(refreshed);
        Need(rebound.Autosoft == updatedChoice && rebound.AutosoftHost == updatedHost,
            "Draft reopens with the same stable IDs and fresh catalog evidence.");
        Need(selected.Rebind(refreshed with { AutosoftHosts = [host with { GearId = Guid.NewGuid() }] }).AutosoftHost is null,
            "An absent device never falls back to another copy with the same label.");
        Need(selected.Rebind(refreshed with { AutosoftChoices = [choice with { SourceId = Guid.NewGuid() }] }).Autosoft is null,
            "An absent target never falls back to another entry with the same label.");
        Need(CareerGearPurchaseCopy.AutosoftHost(host) != CareerGearPurchaseCopy.AutosoftHost(host with { GearId = Guid.NewGuid() }),
            "Same-name device labels include distinct complete copy IDs.");
        Need(CareerGearPurchaseCopy.AutosoftChoice(choice) != CareerGearPurchaseCopy.AutosoftChoice(choice with { SourceId = Guid.NewGuid() }),
            "Same-name target labels include distinct complete entry IDs.");
    }

    internal static async Task RunJourneyAsync(RunnerSessionCoordinator coordinator, Func<Task> drain,
        string evidenceDirectory, CharacterCareerGearPurchaseAutosoftKind kind,
        Action<CareerGearPurchaseReview>? verifyWrongOwner = null)
    {
        string prefix = kind == CharacterCareerGearPurchaseAutosoftKind.Weapon ? "targeting" : "maneuvering";
        string product = kind == CharacterCareerGearPurchaseAutosoftKind.Weapon ? "[Weapon] Targeting Autosoft" : "[Model] Maneuvering Autosoft";
        var career = new Sr5CareerWizardPage(coordinator);
        var navigation = new NavigationPage(career);
        Page? appeared = null;
        void Lifecycle(Page page, string method) => page.GetType().GetMethod(method,
            BindingFlags.NonPublic | BindingFlags.Instance, Type.EmptyTypes)!.Invoke(page, null);
        void Activate()
        {
            if (ReferenceEquals(appeared, navigation.CurrentPage)) return;
            if (appeared is not null) Lifecycle(appeared, "OnDisappearing");
            appeared = navigation.CurrentPage;
            Lifecycle(appeared, "OnAppearing");
        }
        navigation.Pushed += (_, _) => Activate();
        navigation.Popped += (_, _) => Activate();
        IEnumerable<Element> Tree(Element element)
        {
            yield return element;
            IEnumerable<Element> children = element switch
            {
                ContentPage p => p.Content is null ? [] : [p.Content],
                ScrollView s => s.Content is null ? [] : [s.Content],
                Border b => b.Content is null ? [] : [b.Content],
                ContentView v => v.Content is null ? [] : [v.Content],
                Layout l => l.Children.OfType<Element>(), _ => []
            };
            foreach (var child in children) foreach (var descendant in Tree(child)) yield return descendant;
        }
        T Find<T>(string id) where T : Element => Tree(navigation.CurrentPage).OfType<T>().SingleOrDefault(e => e.AutomationId == id)
            ?? throw new InvalidOperationException("Missing " + id + " on " + navigation.CurrentPage.GetType().Name + ": "
                + string.Join(" | ", Tree(navigation.CurrentPage).OfType<Label>().Select(l => l.Text)));
        async Task Click(string id)
        {
            var button = Find<Button>(id);
            Need(button.IsEnabled && button.IsVisible, "Visible enabled route " + id);
            ((IButtonController)button).SendClicked();
            await drain();
            // Managed controls have no Android navigation handler to deliver
            // every stack-change lifecycle event. Deliver it exactly once.
            Activate();
            await drain();
        }
        object? Field(string name) => navigation.CurrentPage.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(navigation.CurrentPage);
        void Capture(string stage) => File.WriteAllText(Path.Combine(evidenceDirectory, prefix + "-" + stage + ".json"), JsonSerializer.Serialize(new
        {
            page = navigation.CurrentPage.GetType().Name,
            labels = Tree(navigation.CurrentPage).OfType<Label>().Select(x => new { x.AutomationId, x.Text }),
            pickers = Tree(navigation.CurrentPage).OfType<Picker>().Select(x => new { x.AutomationId, x.SelectedIndex, x.SelectedItem })
        }));
        try
        {
            Activate(); await drain();
            Need(coordinator.CanEnterCareerGearPurchase && coordinator.CanEnterCareerCommerce,
                "Gear-only wiring opens the real Career Commerce route.");
            await Click(Sr5CareerRunCapabilityCatalog.CyberwareCommerceRoute);
            await Click("sr5-career-purchase-gear");
            Need(navigation.CurrentPage is CareerGearPurchasePage, "Career reaches the production Buy gear page.");
            var screen = (CareerGearPurchaseScreen)Field("_screen")!;
            var catalog = screen.CatalogResult!.Catalog!;
            var row = catalog.Rows.Single(r => r.Name == product);
            VerifyInput(row);
            // Ordinary and ammunition inputs remain in the same live catalog.
            var ordinary = catalog.Rows.First(r => CareerGearPurchaseScreen.CanSelect(r) && r.AutosoftChoices is null && r.AmmunitionChoices is null);
            Need(CareerGearPurchaseInput.From(ordinary).TryValues(out _, out _), "Ordinary purchases require no typed selectors.");
            var ammunition = catalog.Rows.First(r => CareerGearPurchaseScreen.CanSelect(r) && r.AmmunitionChoices is { Count: > 0 });
            Need((CareerGearPurchaseInput.From(ammunition) with { Ammunition = ammunition.AmmunitionChoices![0] }).TryValues(out _, out _),
                "Existing ammunition choice still reaches normal Core preview.");
            Find<Entry>("sr5-career-gear-search").Text = product;
            await Click("sr5-career-gear-find");
            await Click("sr5-career-gear-select-0");
            Need(Find<Picker>("sr5-career-gear-autosoft-choice").SelectedIndex == -1
                && Find<Picker>("sr5-career-gear-autosoft-host").SelectedIndex == -1, "No target or RCC is auto-selected, even with one owned RCC.");
            Need(Find<Entry>("sr5-career-gear-quantity").IsReadOnly && Find<Entry>("sr5-career-gear-quantity").Text == "1",
                "The UI presents Core's fixed one-copy quantity without offering an illegal amount.");
            await Click("sr5-career-gear-preview");
            Need(Field("_review") is null, "Missing selectors cannot open a confirmable review.");
            var targetPicker = Find<Picker>("sr5-career-gear-autosoft-choice");
            int selectedIndex = kind == CharacterCareerGearPurchaseAutosoftKind.Weapon
                ? row.AutosoftChoices!.ToList().FindIndex(c => c.Name == "AK-97")
                : row.AutosoftChoices!.ToList().FindIndex(c => c.Name == "AGC Resilient");
            Need(selectedIndex >= 0, "Requested target exists in actual source-backed product catalog.");
            targetPicker.SelectedIndex = (selectedIndex + 1) % targetPicker.Items.Count;
            targetPicker.SelectedIndex = selectedIndex;
            Find<Picker>("sr5-career-gear-autosoft-host").SelectedIndex = 0;
            var selected = screen.Input!;
            Need(selected.Autosoft == row.AutosoftChoices![selectedIndex] && selected.AutosoftHost == row.AutosoftHosts![0],
                "Changed picker selection retains the exact catalog records.");
            Capture("options");
            await Click("sr5-career-gear-preview");
            var review = (CareerGearPurchaseReview)Field("_review")!;
            Need(review is not null, "Core offered a review through production coordinator.");
            Need(review.Preview.Command.Request.Autosoft == selected.Autosoft
                && review.Preview.Command.Request.ParentGearId == selected.AutosoftHost!.GearId
                && review.Preview.Quote.Host == selected.AutosoftHost, "Review retains the exact typed target and RCC.");
            verifyWrongOwner?.Invoke(review);
            Need(Find<Label>("sr5-career-gear-confirm-autosoft-choice").Text.Contains(selected.Autosoft!.SourceId.ToString("D"))
                && Find<Label>("sr5-career-gear-confirm-autosoft-host").Text.Contains(selected.AutosoftHost!.GearId.ToString("D")),
                "Human review shows stable target and device identity.");
            foreach (string id in new[] { "cost", "balance-before", "balance-after" })
                Need(!string.IsNullOrWhiteSpace(Find<Label>("sr5-career-gear-" + id).Text), "Core review displays " + id);
            Capture("review-canceled");
            await Click("sr5-career-gear-cancel");
            Need(screen.Input == selected && review.Canceled, "Explicit cancel preserves the complete draft and invalidates the review.");
            Need(await coordinator.ConfirmCareerGearPurchaseAsync(review, () => true, default) is null, "Canceled review cannot dispatch.");
            // Pop and re-enter through the real menu; a fresh query must restore intent, not the old quote.
            await Click("sr5-career-gear-back");
            await Click("sr5-career-purchase-gear");
            screen = (CareerGearPurchaseScreen)Field("_screen")!;
            Need(screen.Input!.Autosoft!.SourceId == selected.Autosoft!.SourceId
                && screen.Input.AutosoftHost!.GearId == selected.AutosoftHost!.GearId, "Reopened shop retains the chosen target and owned device.");
            Need(Field("_review") is null, "Reopened shop requires a new review.");
            await Click("sr5-career-gear-preview");
            review = (CareerGearPurchaseReview)Field("_review")!;
            Need(review is not null, "Fresh review available after reopen.");
            // Even returning to the same selection invalidates a held review.
            var active = screen.Input!;
            coordinator.ConfigureCareerGearPurchase(screen, active.Rating, active.Quantity, active.MarkupPercent, active.BlackMarketDiscount,
                active.Ammunition, active.Autosoft, active.AutosoftHost);
            Need(await coordinator.ConfirmCareerGearPurchaseAsync(review, () => true, default) is null, "Changed selection rejects the stale reviewed command.");
            navigation.CurrentPage.GetType().GetMethod("Refresh", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(navigation.CurrentPage, null);
            await Click("sr5-career-gear-preview");
            review = (CareerGearPurchaseReview)Field("_review")!;
            Need(review is not null, "Changed selection requires another actual Core review.");
            Capture("review-confirmed");
            string intent = Path.Combine(evidenceDirectory, prefix + "-confirm-dispatched");
            using (var fence = new FileStream(intent, FileMode.CreateNew, FileAccess.Write)) fence.WriteByte(1);
            await Click("sr5-career-gear-confirm");
            var completed = Field("_completedPurchase") as CareerGearPurchaseResolution;
            Need(completed is { Status: CareerGearPurchaseStatus.Saved, Receipt: not null }, "Normal confirm reconciles one saved Core receipt.");
            var receipt = completed!.Receipt!;
            Need(receipt.Command.Request.Autosoft == review!.Preview.Command.Request.Autosoft
                && receipt.Command.Request.ParentGearId == review.Preview.Command.Request.ParentGearId,
                "Confirmed receipt retains the exact reviewed typed selection.");
            File.WriteAllText(Path.Combine(evidenceDirectory, prefix + "-receipt.json"), JsonSerializer.Serialize(receipt));
            Capture("saved");
            Need(await coordinator.ConfirmCareerGearPurchaseAsync(review, () => true, default) is null, "Repeated confirmation does not dispatch again.");
        }
        finally { if (appeared is not null) Lifecycle(appeared, "OnDisappearing"); await drain(); }
    }
}
