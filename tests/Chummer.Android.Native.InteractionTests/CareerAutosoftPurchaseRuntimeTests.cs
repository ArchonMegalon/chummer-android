using System.Globalization;
using System.Reflection;
using System.Text.Json;
using Chummer.Android.Native;
using Chummer.Application.Characters;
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
        Action<CareerGearPurchaseReview>? verifyWrongOwner = null, bool sameNameReloadOnly = false)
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
        async Task VerifySameNameReload(CareerGearPurchaseScreen originalScreen, CharacterCareerGearPurchaseCatalogRow row)
        {
            // Both selectable source IDs come from Core. Only their display labels,
            // ordering and refreshed evidence are controlled for this UI-only case;
            // the first review uses the production service, and writes never forward.
            var serviceField = typeof(RunnerSessionCoordinator).GetField("_careerGearPurchases",
                BindingFlags.Instance | BindingFlags.NonPublic)!;
            var originalService = (ICharacterCareerGearPurchaseService)serviceField.GetValue(coordinator)!;
            var journal = (CareerGearPurchaseJournal)typeof(RunnerSessionCoordinator)
                .GetField("_careerGearPurchaseJournal", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(coordinator)!;
            var result = originalScreen.CatalogResult!;
            var catalog = result.Catalog!;
            var other = catalog.Rows.First(candidate => candidate.SourceId != row.SourceId && CareerGearPurchaseScreen.CanSelect(candidate))
                with { Name = row.Name, SourceBook = row.SourceBook };
            var otherId = other.SourceId;
            string ChangedDigest(string digest) => digest == new string('a', 64) ? new string('b', 64) : new string('a', 64);
            CharacterCareerGearPurchaseCatalogSelection FreshEvidence(CharacterCareerGearPurchaseCatalogSelection selection)
                => selection with { Binding = selection.Binding with { RuleStateDigest = ChangedDigest(selection.Binding.RuleStateDigest) } };
            var choice = row.AutosoftChoices![0];
            var host = row.AutosoftHosts![0];
            var freshChoice = choice with { AuthorityDigest = ChangedDigest(choice.AuthorityDigest) };
            var freshHost = host with { Fingerprint = ChangedDigest(host.Fingerprint) };
            var freshRow = row with { Selection = FreshEvidence(row.Selection!), AutosoftChoices = [freshChoice], AutosoftHosts = [freshHost] };
            var freshOther = other with { Selection = FreshEvidence(other.Selection!) };
            var firstCatalog = catalog with { Rows = [row, other] };
            var freshCatalog = catalog with
            {
                Snapshot = catalog.Snapshot with { RuleStateDigest = ChangedDigest(catalog.Snapshot.RuleStateDigest) },
                Rows = [freshOther, freshRow]
            };
            Need(row.SourceId != other.SourceId && row.Name == other.Name && row.SourceBook == other.SourceBook
                && CareerGearPurchaseScreen.CanSelect(row) && CareerGearPurchaseScreen.CanSelect(other),
                "Same-name reload fixture has two selectable source IDs with identical visible labels.");
            long contentRevision = coordinator.State.ContentRevision, savedRevision = coordinator.State.SavedRevision;
            int queries = 0, unexpectedPreviews = 0, commits = 0, lookups = 0;
            var service = DispatchProxy.Create<ICharacterCareerGearPurchaseService, SameNameReloadProbe>();
            ((SameNameReloadProbe)(object)service).Dispatch = (method, args) =>
            {
                if (method.Name == nameof(ICharacterCareerGearPurchaseService.QueryCatalog))
                {
                    ++queries;
                    return result with { Catalog = queries == 1 ? firstCatalog : freshCatalog };
                }
                if (method.Name == nameof(ICharacterCareerGearPurchaseService.Preview)) ++unexpectedPreviews;
                if (method.Name == nameof(ICharacterCareerGearPurchaseService.Commit)) ++commits;
                if (method.Name == nameof(ICharacterCareerGearPurchaseService.Lookup)) ++lookups;
                throw new InvalidOperationException("Unexpected same-name reload service call: " + method.Name);
            };
            serviceField.SetValue(coordinator, service);
            try
            {
                await Click("sr5-career-gear-reload");
                var firstScreen = (CareerGearPurchaseScreen)Field("_screen")!;
                Need(firstScreen.Input is null && firstScreen.CatalogResult!.Catalog!.Rows.Select(r => r.SourceId)
                    .SequenceEqual(new[] { row.SourceId, otherId }), "Initial same-name catalog keeps both rows in source order.");
                var retainedSelect = Find<Button>("sr5-career-gear-select-1");
                await Click("sr5-career-gear-select-0");
                Need(ReferenceEquals(firstScreen.Input!.Row, row), "The first same-name button selects its exact source row.");
                Find<Picker>("sr5-career-gear-autosoft-choice").SelectedIndex = 0;
                Find<Picker>("sr5-career-gear-autosoft-host").SelectedIndex = 0;
                var selected = firstScreen.Input!;
                long version = firstScreen.SelectionVersion;
                Need(selected.TryValues(out _, out _), "Same-name fixture enters complete production autosoft options.");
                // Production acquires a single non-reentrant owner lease. Routing
                // its preview through the catalog double would acquire twice.
                serviceField.SetValue(coordinator, originalService);
                try { await Click("sr5-career-gear-preview"); }
                finally { serviceField.SetValue(coordinator, service); }
                var review = (CareerGearPurchaseReview)Field("_review")!;
                Need(review is not null && review.Preview.Command.Request.SourceId == row.SourceId
                    && review.Preview.Command.Binding == row.Selection!.Binding
                    && review.Preview.Command.Request.Autosoft == choice
                    && review.Preview.Command.Request.ParentGearId == host.GearId,
                    "Same-name selection receives a real Core review for its exact row, target and device.");
                var quote = review.Preview.Quote;
                var request = review.Preview.Command.Request;
                void ReviewLabel(string id, string expected)
                {
                    var label = Find<Label>("sr5-career-gear-" + id);
                    Need(label.IsVisible && label.Text == expected, "Current real Core review displays " + id + " exactly.");
                }
                ReviewLabel("unit-cost", Sr5CareerFlowStrings.Format("Base unit cost: {0} Nuyen",
                    quote.UnitCost.ToString(CultureInfo.CurrentCulture)));
                ReviewLabel("cost", Sr5CareerFlowStrings.Format("Quoted cost: {0} Nuyen",
                    quote.TotalCost.ToString(CultureInfo.CurrentCulture)));
                ReviewLabel("confirm-options", Sr5CareerFlowStrings.Format("Rating {0}; quantity {1}; markup {2}%",
                    request.Rating, request.Quantity.ToString(CultureInfo.CurrentCulture), request.MarkupPercent.ToString(CultureInfo.CurrentCulture)));
                ReviewLabel("balance-before", Sr5CareerFlowStrings.Format("Nuyen before purchase: {0}",
                    quote.NuyenBefore.ToString(CultureInfo.CurrentCulture)));
                ReviewLabel("balance-after", Sr5CareerFlowStrings.Format("Projected Nuyen after purchase: {0}",
                    quote.NuyenAfter.ToString(CultureInfo.CurrentCulture)));
                var labels = Tree(navigation.CurrentPage).OfType<Label>().ToList();
                Need(labels.IndexOf(Find<Label>("sr5-career-gear-unit-cost")) < labels.IndexOf(Find<Label>("sr5-career-gear-cost")),
                    "Current real Core review shows the base unit cost before the authoritative total.");
                var retainedConfirm = Find<Button>("sr5-career-gear-confirm");
                await Click("sr5-career-gear-reload");
                var reloaded = (CareerGearPurchaseScreen)Field("_screen")!;
                var rebound = reloaded.Input!;
                Need(!ReferenceEquals(reloaded, firstScreen) && reloaded.CatalogResult!.Catalog!.Rows.Select(r => r.SourceId)
                    .SequenceEqual(new[] { otherId, row.SourceId }), "Reload reverses the two identical-name catalog rows.");
                Need(rebound is not null && rebound.Row.SourceId == row.SourceId && ReferenceEquals(rebound.Row, freshRow)
                    && ReferenceEquals(rebound.Row.Selection, freshRow.Selection)
                    && rebound.Row.Selection!.Binding.RuleStateDigest != selected.Row.Selection!.Binding.RuleStateDigest,
                    "Reload restores the selected source ID with fresh row evidence instead of its old position or label.");
                Need(ReferenceEquals(rebound.Autosoft, freshChoice) && ReferenceEquals(rebound.AutosoftHost, freshHost)
                    && rebound.Autosoft!.AuthorityDigest != selected.Autosoft!.AuthorityDigest
                    && rebound.AutosoftHost!.Fingerprint != selected.AutosoftHost!.Fingerprint
                    && rebound.Rating == selected.Rating && rebound.Quantity == selected.Quantity
                    && rebound.MarkupPercent == selected.MarkupPercent && rebound.BlackMarketDiscount == selected.BlackMarketDiscount,
                    "Reload preserves entered options and rebinds stable target/device IDs to the fresh catalog evidence.");
                Need(review.Canceled && Field("_review") is null
                    && !Tree(navigation.CurrentPage).OfType<Button>().Any(b => b.AutomationId == "sr5-career-gear-confirm")
                    && Find<Picker>("sr5-career-gear-autosoft-choice").SelectedIndex == 0
                    && Find<Picker>("sr5-career-gear-autosoft-host").SelectedIndex == 0,
                    "The actual reloaded form shows the rebound choices and requires a fresh review.");
                // Deliberately invoke detached controls, bypassing normal tap admission.
                ((IButtonController)retainedSelect).SendClicked();
                await drain();
                ((IButtonController)retainedConfirm).SendClicked();
                await drain();
                Need(ReferenceEquals(Field("_screen"), reloaded) && ReferenceEquals(reloaded.Input, rebound)
                    && ReferenceEquals(firstScreen.Input, selected) && firstScreen.SelectionVersion == version
                    && Field("_review") is null && Field("_completedPurchase") is null,
                    "Retained same-name Select and Confirm controls cannot mutate either screen or resurrect the old review.");
                Need(queries == 2 && unexpectedPreviews == 0 && commits == 0 && lookups == 0
                    && journal.Read(reloaded.Entry.Owner, reloaded.Entry.Runner.WorkspaceId) is null
                    && coordinator.State.ContentRevision == contentRevision && coordinator.State.SavedRevision == savedRevision,
                    "Same-name reload and stale callbacks create no commit, receipt lookup, pending purchase or runner revision.");
                Capture("same-name-reloaded");
            }
            finally { serviceField.SetValue(coordinator, originalService); }
        }
        try
        {
            Activate(); await drain();
            Need(coordinator.CanEnterCareerGearPurchase && coordinator.CanEnterCareerCommerce,
                "Gear-only wiring opens the real Career Commerce route.");
            await Click(Sr5CareerRunCapabilityCatalog.CyberwareCommerceRoute);
            await Click("sr5-career-purchase-gear");
            Need(navigation.CurrentPage is CareerGearPurchasePage, "Career reaches the production Buy gear page.");
            var screen = (CareerGearPurchaseScreen)Field("_screen")!;
            var catalog = screen.CatalogResult?.Catalog
                ?? throw new InvalidOperationException($"Gear catalog unavailable ({screen.CatalogResult?.Outcome}): "
                    + string.Join(", ", screen.CatalogResult?.Blockers ?? []));
            var row = catalog.Rows.Single(r => r.Name == product);
            VerifyInput(row);
            if (sameNameReloadOnly)
            {
                await VerifySameNameReload(screen, row);
                return;
            }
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

    public class SameNameReloadProbe : DispatchProxy
    {
        internal Func<MethodInfo, object?[]?, object?> Dispatch = null!;
        protected override object? Invoke(MethodInfo? method, object?[]? args)
            => Dispatch(method ?? throw new InvalidOperationException("Missing purchase method."), args);
    }
}

internal static partial class AfterRunAuthorityHarness
{
    internal static async Task RunCareerAutosoftSameNameReloadAsync(string contentRoot, string evidenceDirectory)
    {
        if (!Path.IsPathFullyQualified(contentRoot) || !Directory.Exists(Path.Combine(contentRoot, "data")))
            throw new ArgumentException("Supply the absolute production Core content root containing data/.", nameof(contentRoot));
        Directory.CreateDirectory(evidenceDirectory);
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            var owners = new ControlledLinkedOwner();
            await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners,
                retainedRuleSources: true, careerGearPurchases: true);
            await runtime.Coordinator.InitializeAsync();
            await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
            await runtime.LoadRunnerAsync(RccSavedCopyFixture(withDrone: false));
            await ActivateSavedOwnedRuntimeAsync(runtime, owners, revision: 1);
            await CareerAutosoftPurchaseRuntimeTests.RunJourneyAsync(runtime.Coordinator,
                ui.DrainDispatchedAsyncVoidAsync, evidenceDirectory, CharacterCareerGearPurchaseAutosoftKind.Weapon,
                sameNameReloadOnly: true);
            ui.AssertHealthy();
        });
    }
}
