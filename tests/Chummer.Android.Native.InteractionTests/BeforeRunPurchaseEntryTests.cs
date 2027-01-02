using System.Reflection;
using System.Text.Json;
using System.Xml.Linq;
using Chummer.Android.Native;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Infrastructure.Workspaces;
using Chummer.Presentation.Overview;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;

internal static partial class AfterRunAuthorityHarness
{
    private static void VerifyGearAmounts(CareerGearPurchaseInput input)
    {
        var original = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            foreach (var (culture, point, group) in new[] { ("en-US", ".", ","), ("de-DE", ",", ".") })
            {
                System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo(culture);
                var local = input with { Quantity = "2", MarkupPercent = "-2" + point + "50" };
                Require(local.TryValues(out var count, out var markup) && count == 2m && markup == -2.50m,
                    "Use the entered local price adjustment including its sign.");
                foreach (string invalid in new[] { "2" + group + "5", "1" + group + "000" + point + "5",
                    "3" + point + new string('0', 29) + "1", "5-", "1\0" })
                {
                    Require(!(local with { Quantity = invalid }).TryValues(out _, out _)
                            && !(local with { MarkupPercent = invalid }).TryValues(out _, out _),
                        "Do not silently remove separators or round user-entered gear amounts.");
                }
            }
        }
        finally { System.Globalization.CultureInfo.CurrentCulture = original; }
    }

    private static async Task VerifyNotAppliedGearDraftAsync(NativeRewardRuntime runtime,
        IssuedPageUiContext ui, CareerGearPurchasePage shop)
    {
        var coordinator = runtime.Coordinator;
        object? Field(string name) => typeof(CareerGearPurchasePage)
            .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(shop);
        T Find<T>(string id) where T : Element => IssuedElements(shop).OfType<T>().Single(x => x.AutomationId == id);
        bool Has(string id) => IssuedElements(shop).Any(x => x.AutomationId == id);
        async Task Click(Button button)
        {
            await ui.DrainDispatchedAsyncVoidAsync();
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked()));
            await ui.DrainDispatchedAsyncVoidAsync();
        }
        Task ClickId(string id) => Click(Find<Button>(id));
        CareerGearPurchaseScreen Screen() => (CareerGearPurchaseScreen)Field("_screen")!;
        var entry = Screen().Entry;
        var store = new FileWorkspaceStore(runtime.StateDirectory);
        Require(entry.Owner.Owner.IsLocalSingleUser && entry.Runner.WorkspaceId == runtime.Id,
            "The failed-purchase fixture requires the original local runner.");
        var before = store.Get(runtime.Id).Value
            ?? throw new InvalidOperationException("The saved local gear fixture is missing.");
        var journal = new CareerGearPurchaseJournal(Path.Combine(runtime.StateDirectory, "career-gear-purchases"));
        var serviceField = typeof(RunnerSessionCoordinator).GetField("_careerGearPurchases",
            BindingFlags.Instance | BindingFlags.NonPublic)!;
        var originalService = serviceField.GetValue(coordinator);

        void EnterAmmunition()
        {
            var screen = Screen();
            var row = screen.CatalogResult!.Catalog!.Rows.First(row => CareerGearPurchaseScreen.CanSelect(row)
                && row.AmmunitionChoices is { Count: > 0 }
                && row.Quantity!.Increment > 0 && row.Quantity.DefaultValue + row.Quantity.Increment <= row.Quantity.Maximum
                && row.Options.MarkupPercent.Increment > 0
                && row.Options.MarkupPercent.DefaultValue + row.Options.MarkupPercent.Increment <= row.Options.MarkupPercent.Maximum);
            Require(coordinator.SelectCareerGearPurchase(screen, row), "SETUP: select actual catalog ammunition.");
            typeof(CareerGearPurchasePage).GetMethod("Refresh", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(shop, null);
            var culture = System.Globalization.CultureInfo.CurrentCulture;
            Find<Picker>("sr5-career-gear-ammunition-category").SelectedIndex = row.AmmunitionChoices!.Count - 1;
            Find<Entry>("sr5-career-gear-quantity").Text = (row.Quantity!.DefaultValue + row.Quantity.Increment).ToString(culture);
            Find<Entry>("sr5-career-gear-markup").Text =
                (row.Options.MarkupPercent.DefaultValue + row.Options.MarkupPercent.Increment).ToString(culture);
            if (row.Options.BlackMarketDiscount.Supported) Find<CheckBox>("sr5-career-gear-discount").IsChecked = true;
            Require(screen.Input!.TryValues(out _, out _), "SETUP: real ammunition form has complete eligible input.");
        }

        async Task<CareerGearPurchaseReview> FailConfirmation(CharacterCareerGearPurchaseOutcome lookupOutcome,
            Action? beforeLookup = null)
        {
            await ClickId("sr5-career-gear-preview");
            var review = (CareerGearPurchaseReview?)Field("_review")
                ?? throw new InvalidOperationException("The entered ammunition options must receive a real Core review.");
            var command = review.Preview.Command with { ExplicitlyConfirmed = true };
            string digest = CharacterCareerGearPurchaseTransaction.CommandDigest(command);
            int commits = 0, lookups = 0;
            bool exactCommit = false, exactLookup = false;
            var service = DispatchProxy.Create<ICharacterCareerGearPurchaseService, GearPurchaseFailureProbe>();
            ((GearPurchaseFailureProbe)(object)service).Dispatch = (method, args) =>
            {
                if (method.Name == nameof(ICharacterCareerGearPurchaseService.Commit))
                {
                    commits++;
                    exactCommit = Equals(args![0], entry.Owner.Owner) && Equals(args[1], command);
                    // Fail before invoking the real service or changing the workspace.
                    throw new IOException("Injected gear purchase failure before write.");
                }
                if (method.Name == nameof(ICharacterCareerGearPurchaseService.Lookup))
                {
                    lookups++;
                    exactLookup = args is { Length: 4 } && Equals(args[0], entry.Owner.Owner)
                        && Equals(args[1], entry.Runner.WorkspaceId) && Equals(args[2], command.Request.OperationId)
                        && Equals(args[3], digest);
                    Require(exactLookup, "Failure reconciliation must look up the exact confirmed command.");
                    beforeLookup?.Invoke();
                    // Subsequent refresh/catalog and recovery use the production service.
                    serviceField.SetValue(coordinator, originalService);
                    return new CharacterCareerGearPurchaseResult(lookupOutcome);
                }
                throw new InvalidOperationException("Unexpected failure-probe call: " + method.Name);
            };
            var confirm = Find<Button>("sr5-career-gear-confirm");
            // Observe the actual intermediate controls. A check after Click alone would
            // also pass if the page kept saying Saving throughout the catalog read.
            var body = (VerticalStackLayout)((ScrollView)shop.Content!).Content!;
            bool showedOutcome = false;
            void ObserveWait(object? sender, ElementEventArgs args)
            {
                if (args.Element is not Button { AutomationId: "sr5-career-gear-back", IsEnabled: true }
                    || !Has("sr5-career-gear-opening-progress")) return;
                var outcomeText = lookupOutcome == CharacterCareerGearPurchaseOutcome.NotFound
                    ? "No purchase was saved."
                    : "The purchase result is not yet known. Check its result before starting another purchase.";
                showedOutcome = exactLookup && body.IsEnabled
                    && Find<Label>("sr5-career-gear-notice").Text == Sr5CareerFlowStrings.Text(outcomeText)
                    && Find<ActivityIndicator>("sr5-career-gear-opening-progress").IsRunning
                    && Find<Entry>("sr5-career-gear-opening-search").IsEnabled
                    && !Has("sr5-career-gear-operation-status") && !Has("sr5-career-gear-confirm")
                    && !Has("sr5-career-gear-recover") && !Has("sr5-career-gear-preview");
            }
            serviceField.SetValue(coordinator, service);
            body.ChildAdded += ObserveWait;
            try { await Click(confirm); }
            finally
            {
                body.ChildAdded -= ObserveWait;
                serviceField.SetValue(coordinator, originalService);
            }
            Require(showedOutcome && !Has("sr5-career-gear-opening-progress") && Field("_catalogWait") is null,
                "Show the purchase result and usable Back during reload, then retire the opening controls.");
            Require(commits == 1 && exactCommit && lookups == 1 && exactLookup,
                "A failed confirmed write must dispatch once and reconcile only its exact receipt lookup.");
            Require(await coordinator.ConfirmCareerGearPurchaseAsync(review, () => true, default) is null,
                "A failed confirmation is consumed and cannot be reused.");
            await Click(confirm);
            RequireSameRewardDocument(before, store.Get(runtime.Id).Value!);
            return review;
        }

        void RequireRestored(CareerGearPurchaseInput entered)
        {
            var screen = Screen();
            var restored = screen.Input;
            Require(screen.Entry == entry && screen.Pending is null && restored is not null
                && screen.CatalogResult!.Catalog!.Rows.Any(row => ReferenceEquals(row, restored.Row))
                && restored.Row.SourceId == entered.Row.SourceId && restored.Rating == entered.Rating
                && restored.Quantity == entered.Quantity && restored.MarkupPercent == entered.MarkupPercent
                && restored.BlackMarketDiscount == entered.BlackMarketDiscount
                && restored.Ammunition?.WeaponCategory == entered.Ammunition!.WeaponCategory
                && ReferenceEquals(restored.Ammunition, restored.Row.AmmunitionChoices!
                    .Single(choice => choice.WeaponCategory == entered.Ammunition!.WeaponCategory)),
                "NotApplied must rebind the complete entered draft to the current catalog at the same revision.");
            Require(Field("_review") is null && Field("_completedPurchase") is null
                && !Has("sr5-career-gear-confirm") && Find<Button>("sr5-career-gear-preview").IsEnabled
                && Find<Entry>("sr5-career-gear-quantity").Text == entered.Quantity
                && Find<Entry>("sr5-career-gear-markup").Text == entered.MarkupPercent
                && Find<Picker>("sr5-career-gear-ammunition-category").SelectedItem?.ToString() == entered.Ammunition!.WeaponCategory
                && Find<Label>("sr5-career-gear-notice").Text == Sr5CareerFlowStrings.Text("No purchase was saved.")
                && journal.Read(entry.Owner, entry.Runner.WorkspaceId) is null,
                "The failed purchase must show its editable form and require a new review, with no pending command.");
        }

        EnterAmmunition();
        // A price read has no uncertain write to reconcile and must not reload the catalog.
        var previewScreen = Screen();
        var previewInput = previewScreen.Input!;
        await ClickId("sr5-career-gear-preview");
        var previousReview = (CareerGearPurchaseReview)Field("_review")!;
        var previousConfirm = Find<Button>("sr5-career-gear-confirm");
        await ClickId("sr5-career-gear-cancel");
        int catalogReads = 0, previews = 0, previewCommits = 0, previewLookups = 0;
        bool failPreview = true;
        Action? duringPreview = null;
        var previewService = DispatchProxy.Create<ICharacterCareerGearPurchaseService, GearPurchaseFailureProbe>();
        ((GearPurchaseFailureProbe)(object)previewService).Dispatch = (method, args) =>
        {
            if (method.Name == nameof(ICharacterCareerGearPurchaseService.QueryCatalog)) catalogReads++;
            if (method.Name == nameof(ICharacterCareerGearPurchaseService.Preview))
            {
                previews++;
                if (failPreview)
                {
                    duringPreview?.Invoke();
                    throw new IOException("Injected private Core price preview failure.");
                }
            }
            if (method.Name == nameof(ICharacterCareerGearPurchaseService.Commit))
            {
                previewCommits++;
                throw new InvalidOperationException("A price preview must not commit.");
            }
            if (method.Name == nameof(ICharacterCareerGearPurchaseService.Lookup))
            {
                previewLookups++;
                throw new InvalidOperationException("A price preview must not reconcile a purchase.");
            }
            return method.Invoke(originalService, args);
        };
        serviceField.SetValue(coordinator, previewService);
        try
        {
            await ClickId("sr5-career-gear-preview");
            Require(catalogReads == 0 && previews == 1 && previewCommits == 0 && previewLookups == 0
                && ReferenceEquals(Screen(), previewScreen) && ReferenceEquals(Screen().Input, previewInput)
                && Field("_review") is null && Field("_completedPurchase") is null
                && !Has("sr5-career-gear-confirm") && Find<Button>("sr5-career-gear-preview").IsEnabled
                && Find<Button>("sr5-career-gear-reload").IsEnabled
                && Find<Entry>("sr5-career-gear-quantity").Text == previewInput.Quantity
                && Find<Entry>("sr5-career-gear-markup").Text == previewInput.MarkupPercent
                && Find<Picker>("sr5-career-gear-ammunition-category").SelectedItem?.ToString()
                    == previewInput.Ammunition!.WeaponCategory
                && (!previewInput.Row.Options.BlackMarketDiscount.Supported
                    || Find<CheckBox>("sr5-career-gear-discount").IsChecked == previewInput.BlackMarketDiscount)
                && Find<Label>("sr5-career-gear-notice").Text == Sr5CareerFlowStrings.Text(
                    "This purchase could not be quoted. Reopen the catalog or choose another item.")
                && journal.Read(entry.Owner, entry.Runner.WorkspaceId) is null,
                "A failed preview must retain all current edits, discard the quote, show safe localized copy, and offer explicit retry or reload without reads or writes.");
            await Click(previousConfirm);
            Require(await coordinator.ConfirmCareerGearPurchaseAsync(previousReview, () => true, default) is null,
                "An earlier review cannot confirm after the failed price check.");
            Require(catalogReads == 0 && previews == 1 && previewCommits == 0 && previewLookups == 0,
                "A failed price check must not automatically retry, reload, reconcile, or commit.");
            RequireSameRewardDocument(before, store.Get(runtime.Id).Value!);

            failPreview = false;
            await ClickId("sr5-career-gear-preview");
            var retriedReview = (CareerGearPurchaseReview)Field("_review")!;
            Require(catalogReads == 0 && previews == 2 && previewCommits == 0 && previewLookups == 0
                && ReferenceEquals(retriedReview.Screen, previewScreen)
                && retriedReview.SelectionVersion == previewScreen.SelectionVersion
                && retriedReview.Preview.Command.Request.OperationId != previousReview.Preview.Command.Request.OperationId
                && !retriedReview.Preview.Command.ExplicitlyConfirmed && Has("sr5-career-gear-confirm"),
                "Only an explicit new Core preview may offer confirmation, using a fresh unconfirmed command and the retained selection.");
            await ClickId("sr5-career-gear-cancel");

            failPreview = true;
            duringPreview = () => Require(coordinator.ConfigureCareerGearPurchase(previewScreen,
                previewInput.Rating, previewInput.Quantity, previewInput.MarkupPercent,
                previewInput.BlackMarketDiscount, previewInput.Ammunition),
                "SETUP: change the selection version during the failed preview, even with equal values.");
            await ClickId("sr5-career-gear-preview");
            Require(catalogReads == 0 && previews == 3 && previewCommits == 0 && previewLookups == 0
                && Field("_screen") is null && Field("_review") is null
                && Has("sr5-career-gear-unavailable") && !Has("sr5-career-gear-preview")
                && !Has("sr5-career-gear-confirm") && Find<Button>("sr5-career-gear-reload").IsEnabled,
                "A selection change during a failed preview must fail closed until an explicit reload.");
            RequireSameRewardDocument(before, store.Get(runtime.Id).Value!);
            await ClickId("sr5-career-gear-reload");
            Require(catalogReads == 1 && previews == 3 && previewCommits == 0 && previewLookups == 0
                && Screen().Input is not null && Field("_review") is null && !Has("sr5-career-gear-confirm"),
                "Only an explicit reload may reread the catalog; it must not review or dispatch a purchase.");
        }
        finally { serviceField.SetValue(coordinator, originalService); }
        Console.WriteLine("PASS failed gear price preview: no catalog reread or dispatch, edits retained, explicit fresh Core review, selection fence, explicit reload.");

        var entered = Screen().Input!;
        var failed = await FailConfirmation(CharacterCareerGearPurchaseOutcome.NotFound);
        Require(!ReferenceEquals(Screen(), failed.Screen), "NotApplied must load a fresh catalog screen.");
        RequireRestored(entered);
        await ClickId("sr5-career-gear-preview");
        var freshReview = (CareerGearPurchaseReview)Field("_review")!;
        Require(freshReview.Preview.Command.Request.OperationId != failed.Preview.Command.Request.OperationId
            && !freshReview.Preview.Command.ExplicitlyConfirmed,
            "Reviewing a retained draft must create a new unconfirmed command, without retrying the failed one.");
        await ClickId("sr5-career-gear-cancel");

        var editedScreen = Screen();
        var edited = editedScreen.Input! with { MarkupPercent = "0" };
        await FailConfirmation(CharacterCareerGearPurchaseOutcome.NotFound, () =>
            Require(coordinator.ConfigureCareerGearPurchase(editedScreen, edited.Rating, edited.Quantity,
                edited.MarkupPercent, edited.BlackMarketDiscount, edited.Ammunition),
                "SETUP: intentionally edit the live draft during reconciliation."));
        RequireRestored(edited);
        var clearedScreen = Screen();
        await FailConfirmation(CharacterCareerGearPurchaseOutcome.NotFound,
            () => coordinator.ClearCareerGearPurchaseSelection(clearedScreen));
        Require(Screen().Input is null && Has("sr5-career-gear-search") && !Has("sr5-career-gear-preview"),
            "An intentional clear during reconciliation must not resurrect the confirmed draft.");

        EnterAmmunition();
        await FailConfirmation(CharacterCareerGearPurchaseOutcome.Conflict);
        Require(Screen() is { Pending: not null, CatalogResult: null, Input: null }
            && journal.Read(entry.Owner, entry.Runner.WorkspaceId) is not null
            && Has("sr5-career-gear-recover") && !Has("sr5-career-gear-preview") && !Has("sr5-career-gear-confirm"),
            "An uncertain receipt must keep the purchase fenced instead of restoring an editable form.");
        // A later unrelated save must not restore the old-revision draft on recovery.
        Require((await runtime.Client.UpdateMetadataAsync(runtime.Id, entry.Runner.SavedRevision,
            PersistenceMetadata(), CancellationToken.None)).Success, "SETUP: unrelated metadata update.");
        Require((await runtime.Client.SaveAsync(runtime.Id, CancellationToken.None)).Success, "SETUP: unrelated save.");
        var later = store.Get(runtime.Id).Value!;
        Require(later.SavedRevision == entry.Runner.SavedRevision + 1, "SETUP: advance the actual saved revision once.");
        await ClickId("sr5-career-gear-recover");
        Require(Screen().Entry.Runner.SavedRevision == later.SavedRevision && Screen().Input is null
            && Screen().Pending is null && Field("_review") is null && Field("_completedPurchase") is null
            && Has("sr5-career-gear-search") && !Has("sr5-career-gear-confirm")
            && journal.Read(entry.Owner, entry.Runner.WorkspaceId) is null,
            "A real NotFound after an unrelated save must clear recovery without restoring a stale-revision draft.");
        RequireSameRewardDocument(later, store.Get(runtime.Id).Value!);
        Console.WriteLine("PASS failed gear purchase: exact lookup, retained ammunition form, fresh review, intentional changes, uncertain fence, revision boundary.");
    }

    public class GearPurchaseFailureProbe : DispatchProxy
    {
        internal Func<MethodInfo, object?[]?, object?> Dispatch = null!;
        protected override object? Invoke(MethodInfo? method, object?[]? args)
            => Dispatch(method ?? throw new InvalidOperationException("Missing purchase method."), args);
    }

    // Managed navigation with the existing isolated Core runtime. Native Android
    // lifecycle/input acceptance remains a separate downstream check.
    public static async Task RunBeforeRunPurchaseEntryAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            foreach (var (linked, provider, interruptShellSync) in new[]
                { (false, false, false), (false, true, false), (true, true, false), (true, true, true) })
            {
                using var account = linked ? new ActualAccountFixture() : null;
                if (account is not null)
                {
                    await account.Account.InitializeAsync();
                    await account.LinkAsync("before-run-purchase-A", "before-run-purchase-grant-A");
                }
                Action? beforeShellWorkspaceList = null;
                await using var runtime = new NativeRewardRuntime(contentRoot,
                    linkedOwners: account?.Owner, accountService: account?.Account,
                    careerGearPurchases: provider, beforeRunGear: linked,
                    beforeShellWorkspaceList: interruptShellSync ? () => beforeShellWorkspaceList?.Invoke() : null);
                await runtime.Coordinator.InitializeAsync();
                if (account is not null)
                    await AwaitNativeAccountOwnerInitializationAsync(runtime, account, account.Owner.Capture());
                // No owned/equipped inventory. The local case also omits the equipment service.
                await runtime.LoadRunnerAsync("""
                    <character><name>Before Run shop</name><gameedition>SR5</gameedition>
                    <settings>223a11ff-80e0-428b-89a9-6ef1c243b8b6</settings>
                    <metatype>Human</metatype><buildmethod>Priority</buildmethod>
                    <createdversion>5.225.0</createdversion><appversion>5.225.0</appversion>
                    <created>True</created><karma>30</karma><nuyen>1000</nuyen>
                    <attributes><attribute><name>EDG</name><base>4</base><karma>0</karma><totalvalue>4</totalvalue></attribute></attributes>
                    <edgeused>1</edgeused><gears/><contacts/><expenses/><improvements/>
                    <notes>Preserve unrelated preparation data</notes></character>
                    """);
                await runtime.Coordinator.SwitchWorkspaceAsync(runtime.Coordinator.State.OpenWorkspaces.Single(x => x.Id == runtime.Id));
                var parent = new Sr5TableWizardPage(runtime.Coordinator, Sr5TableWizardLane.BeforeRun);
                var navigation = new NavigationPage(parent);
                NativePageBase appeared = parent;
                Task Appear(NativePageBase page) => JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                async Task Click(Button button)
                {
                    await ui.DrainDispatchedAsyncVoidAsync();
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked()));
                    if (navigation.CurrentPage is CareerGearPurchasePage gear
                        && Field(gear, "_catalogPreparationWork") is Task preparation)
                        await JoinIssuedPageAsync(preparation);
                    await ui.DrainDispatchedAsyncVoidAsync();
                }
                Button Find(Page page, string id) => IssuedElements(page).OfType<Button>().Single(x => x.AutomationId == id);
                object? Field(object target, string name) => target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(target);
                void Refresh() => typeof(Sr5TableWizardPage).GetMethod("Refresh", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(parent, null);
                bool HasRoute() => IssuedElements(parent).Any(x => x.AutomationId == "sr5-before-run-purchase-gear");
                void AssertCapability(bool available)
                {
                    string rows = string.Join("|", IssuedElements(parent).OfType<Label>().Select(x => x.Text));
                    Require(rows.Contains(Sr5CareerFlowStrings.Format("{0} · {1} · {2}",
                        Sr5CareerFlowStrings.Text("Buy gear"), Sr5CareerFlowStrings.Text(available ? "available" : "unavailable"),
                        Sr5CareerFlowStrings.Text("Choose gear, review its cost, and confirm a purchase."))),
                        "Before Run capability must agree with the usable purchase route.");
                }
                try
                {
                    await Appear(parent);
                    Require(HasRoute() == provider, "Empty inventory must allow entry exactly when purchases are wired.");
                    AssertCapability(provider);
                    if (!provider) continue;
                    var originalEntry = (CareerSocialEntry)Field(parent, "_beforeRunEntry")!;
                    var originalButton = Find(parent, "sr5-before-run-purchase-gear");
                    var session = (Sr5TableWizardSession)Field(parent, "_session")!;
                    Require(session.TrySelect(session.State.Snapshot.Actions.First(x => x.Identity.Kind == Sr5TableWizardActionKind.SpendEdge).Identity),
                        "SETUP: fixture needs a supported Edge review.");
                    var transactions = (Sr5TableWizardTransactionStore)Field(parent, "_transactionStore")!;
                    Require(transactions.TryWriteReview(session, originalEntry.Runner.OwnerId, Guid.NewGuid(), out var review),
                        "SETUP: durable pending table review.");
                    await Click(originalButton); // Journal changed since this button was rendered.
                    Require(ReferenceEquals(navigation.CurrentPage, parent), "A newly pending review must block a retained purchase callback.");
                    Refresh(); Require(!HasRoute(), "A table review must suppress Buy gear."); AssertCapability(false);
                    Require(transactions.TryBeginApplying(review!, out _), "SETUP: pending table write.");
                    Refresh(); Require(!HasRoute(), "An unresolved table write must suppress Buy gear."); AssertCapability(false);
                    runtime.Settings.Set("chummer.android.sr5-before-run.review.v1", "invalid checkpoint");
                    Refresh(); Require(!HasRoute(), "An unreadable table operation must fail closed.");
                    runtime.Settings.Remove("chummer.android.sr5-before-run.review.v1");
                    Refresh();
                    await Click(Find(parent, "sr5-before-run-purchase-gear"));
                    Require(navigation.CurrentPage is CareerGearPurchasePage, "Before Run must open the shipping Career gear shop.");
                    var shop = (CareerGearPurchasePage)navigation.CurrentPage;
                    Require(ReferenceEquals(Field(shop, "_entry"), originalEntry), "The shop must receive the exact displayed entry.");
                    IssuedPageLifecycle(parent, "OnDisappearing");
                    appeared = shop;
                    async Task CancelReadWait(string? buttonId)
                    {
                        var activation = (SemaphoreSlim)Field(runtime.Coordinator, "_workspaceActivationGate")!;
                        await activation.WaitAsync();
                        Button back;
                        try
                        {
                            if (buttonId == "sr5-career-gear-reload")
                                IssuedElements(shop).OfType<Entry>().Single(x => x.AutomationId == "sr5-career-gear-search")
                                    .Text = "  Flashlight  ";
                            Task loading = buttonId is not null
                                ? ui.BeginAsyncVoid(() => ((IButtonController)Find(shop, buttonId)).SendClicked())
                                : ui.BeginAsyncVoid(() => IssuedPageLifecycle(shop, "OnAppearing"));
                            Require(!loading.IsCompleted, "The gear read must wait for workspace activation.");
                            if (buttonId is null or "sr5-career-gear-reload")
                            {
                                var filter = IssuedElements(shop).OfType<Entry>()
                                    .Single(x => x.AutomationId == "sr5-career-gear-opening-search");
                                Require(filter.IsEnabled && Field(shop, "_catalogWait") is not null,
                                    "The catalog wait must allow typing and keep its progress feedback live.");
                                if (buttonId == "sr5-career-gear-reload")
                                    Require(filter.Text == "Flashlight",
                                        "Reload discarded the typed filter before Find was pressed.");
                                filter.Text = "discard on departure";
                            }
                            else
                                Require(Field(shop, "_openingSearch") is null,
                                    "An item price preview must not offer a catalog filter.");
                            back = Find(shop, "sr5-career-gear-back");
                            Require(back.IsEnabled && ((ScrollView)shop.Content!).Content!.IsEnabled
                                && IssuedElements(shop).OfType<ActivityIndicator>().Any(x => x.IsRunning)
                                && !IssuedElements(shop).Any(x => x.AutomationId is "sr5-career-gear-confirm" or "sr5-career-gear-reload"
                                        or "sr5-career-gear-preview" or "sr5-career-gear-change-item"),
                                "While the gear read waits, offer Back without a duplicate load or purchase.");
                            // The loading callback still owns the UI pump. Join both callbacks after leaving.
                            ((IButtonController)back).SendClicked();
                            await Task.Yield();
                            Require(ReferenceEquals(navigation.CurrentPage, parent), "Back must leave without waiting for the gear read.");
                            IssuedPageLifecycle(shop, "OnDisappearing");
                            await loading.WaitAsync(TimeSpan.FromSeconds(5));
                            Require(Field(shop, "_screen") is null && !(bool)Field(shop, "_busy")!
                                && Field(shop, "_openingSearch") is null && Field(shop, "_catalogWait") is null
                                && Field(shop, "_catalogPresentation") is null
                                && ((VerticalStackLayout)((ScrollView)shop.Content!).Content!).Children.Count == 0,
                                "Leaving must discard the waiting screen and release its controls.");
                        }
                        finally { activation.Release(); }
                        await ui.DrainDispatchedAsyncVoidAsync();
                        await navigation.PushAsync(shop);
                        await Appear(shop);
                        if (buttonId is null or "sr5-career-gear-reload")
                            Require(string.IsNullOrEmpty(IssuedElements(shop).OfType<Entry>()
                                .Single(x => x.AutomationId == "sr5-career-gear-search").Text),
                                "A canceled catalog filter leaked into a later appearance.");
                        await Click(back);
                        Require(ReferenceEquals(navigation.CurrentPage, shop) && Find(shop, "sr5-career-gear-reload").IsEnabled,
                            "A detached Back button cannot leave or disable the next appearance.");
                    }
                    if (!linked)
                    {
                        // A former activation or revision can no longer reload this catalog.
                        // Leave the actual selection untouched and present the stale entries.
                        var runner = originalEntry.Runner;
                        foreach (var staleBinding in new[]
                        {
                            runner with { ActivationGeneration = runner.ActivationGeneration + 1 },
                            runner with { ContentRevision = runner.ContentRevision + 1, SavedRevision = runner.SavedRevision + 1 }
                        })
                        {
                            var expired = new CareerGearPurchasePage(runtime.Coordinator, originalEntry with { Runner = staleBinding });
                            await navigation.PushAsync(expired);
                            await Appear(expired);
                            Require(Field(expired, "_screen") is null
                                && Field(expired, "_catalogPresentation") is null
                                && IssuedElements(expired).Any(x => x.AutomationId == "sr5-career-gear-unavailable")
                                && !IssuedElements(expired).Any(x => x.AutomationId is "sr5-career-gear-reload"
                                    or "sr5-career-gear-preview" or "sr5-career-gear-confirm"),
                                "A stale catalog entry must offer no reload or purchase.");
                            var leave = Find(expired, "sr5-career-gear-back");
                            await Click(leave);
                            Require(ReferenceEquals(navigation.CurrentPage, shop),
                                "Back must close an expired catalog even after the runner selection changes.");
                            IssuedPageLifecycle(expired, "OnDisappearing");
                            await Click(leave);
                            Require(ReferenceEquals(navigation.CurrentPage, shop)
                                && runtime.Coordinator.IsCareerSocialEntryCurrent(originalEntry),
                                "A detached Back cannot pop the underlying page or change the runner.");
                        }
                        await CancelReadWait(null);
                        await CancelReadWait("sr5-career-gear-reload");

                        await Click(Find(shop, "sr5-career-gear-next"));
                        Require((int)Field(shop, "_catalogPage")! == 1,
                            "SETUP: an opening search must reset a real later catalog page.");
                        var draftStore = new FileWorkspaceStore(runtime.StateDirectory);
                        var beforeDraftSearch = draftStore.Get(runtime.Id).Value!;
                        var originalShop = (CareerGearPurchaseScreen)Field(shop, "_screen")!;
                        var chooseDraft = IssuedElements(shop).OfType<Button>().First(button =>
                            button.AutomationId?.StartsWith("sr5-career-gear-select-", StringComparison.Ordinal) == true);
                        await Click(chooseDraft);
                        IssuedElements(shop).OfType<Entry>().Single(x => x.AutomationId == "sr5-career-gear-markup").Text = "17";
                        var draftItem = originalShop.Input!.Row;
                        Require(originalShop.Input.MarkupPercent == "17", "SETUP: change options before reloading the catalog.");
                        var activation = (SemaphoreSlim)Field(runtime.Coordinator, "_workspaceActivationGate")!;
                        await activation.WaitAsync();
                        Task loading;
                        try
                        {
                            var reload = Find(shop, "sr5-career-gear-reload");
                            loading = ui.BeginAsyncVoid(() => ((IButtonController)reload).SendClicked());
                            var search = IssuedElements(shop).OfType<Entry>()
                                .Single(x => x.AutomationId == "sr5-career-gear-opening-search");
                            search.Text = "  no-such-gear-in-stock  ";
                            Require(!loading.IsCompleted && Field(shop, "_screen") is null
                                && Field(shop, "_catalogPresentation") is null
                                && !IssuedElements(shop).Any(x => x.AutomationId?.StartsWith("sr5-career-gear-select-", StringComparison.Ordinal) == true),
                                "Filtering during reload must not show or select a stale item.");
                        }
                        finally { activation.Release(); }
                        await JoinIssuedPageAsync(loading);
                        Require(IssuedElements(shop).OfType<Entry>().Single(x => x.AutomationId == "sr5-career-gear-search")
                                .Text == "no-such-gear-in-stock"
                            && IssuedElements(shop).Any(x => x.AutomationId == "sr5-career-gear-empty")
                            && Field(shop, "_catalogWait") is null && Field(shop, "_openingSearch") is null
                            && (int)Field(shop, "_catalogPage")! == 0
                            && Field(shop, "_screen") is CareerGearPurchaseScreen { Input: null, Pending: null },
                            "The first verified catalog must apply the waiting filter without selecting or buying anything.");
                        var searched = (CareerGearPurchaseScreen)Field(shop, "_screen")!;
                        var resumeDraft = Find(shop, "sr5-career-gear-resume-draft");
                        Require(searched.PausedDraft?.Row.SourceId == draftItem.SourceId
                            && !IssuedElements(shop).Any(x => x.AutomationId is "sr5-career-gear-preview" or "sr5-career-gear-confirm"),
                            "A waiting search must take precedence over a restored draft without making it actionable as a purchase.");
                        await Click(resumeDraft);
                        Require(searched.PausedDraft is null && searched.Input is { MarkupPercent: "17" } restoredDraft
                            && restoredDraft.Row.SourceId == draftItem.SourceId
                            && searched.CatalogResult!.Catalog!.Rows.Any(row => ReferenceEquals(row, restoredDraft.Row))
                            && IssuedElements(shop).OfType<Entry>().Single(x => x.AutomationId == "sr5-career-gear-markup").Text == "17"
                            && !IssuedElements(shop).Any(x => x.AutomationId == "sr5-career-gear-confirm"),
                            "Explicit resume must use the current catalog row and retain the draft without restoring a quote.");
                        await Click(Find(shop, "sr5-career-gear-change-item"));
                        await Click(resumeDraft);
                        Require(searched.Input is null && searched.PausedDraft is null
                            && IssuedElements(shop).Any(x => x.AutomationId == "sr5-career-gear-empty"),
                            "A detached Resume button cannot restore an abandoned draft or remove the filter.");
                        RequireSameRewardDocument(beforeDraftSearch, draftStore.Get(runtime.Id).Value!);
                        Console.WriteLine("PASS gear draft search, explicit resume and no stale quote or write.");
                        Console.WriteLine("PASS gear search during catalog load and cancellation.");
                    }
                    else await Appear(shop);
                    var screen = (CareerGearPurchaseScreen)Field(shop, "_screen")!;
                    Require(screen.Entry == originalEntry && screen.CatalogResult?.Catalog is not null,
                        "The real catalog must bind the original saved owner, runner and revision.");
                    if (!linked)
                    {
                        // Hold preparation admission, not a timer: Back must work before the gate opens.
                        var preparing = new CareerGearPurchasePage(runtime.Coordinator, originalEntry);
                        await navigation.PushAsync(preparing);
                        await Appear(preparing);
                        var preparingScreen = (CareerGearPurchaseScreen)Field(preparing, "_screen")!;
                        var preparationVersion = preparingScreen.SelectionVersion;
                        var preparationStore = new FileWorkspaceStore(runtime.StateDirectory);
                        var beforePreparation = preparationStore.Get(runtime.Id).Value!;
                        var retainedChoice = IssuedElements(preparing).OfType<Button>().First(button =>
                            button.AutomationId?.StartsWith("sr5-career-gear-select-", StringComparison.Ordinal) == true);
                        var preparationGate = (SemaphoreSlim)Field(preparing, "_catalogPreparationGate")!;
                        await preparationGate.WaitAsync();
                        try
                        {
                            IssuedElements(preparing).OfType<Entry>().Single(x => x.AutomationId == "sr5-career-gear-search")
                                .Text = "Flashlight";
                            ((IButtonController)retainedChoice).SendClicked();
                            Require(preparingScreen.Input is null && !retainedChoice.IsVisible,
                                "Editing a query must immediately hide and reject choices for the previous query.");
                            ((IButtonController)Find(preparing, "sr5-career-gear-find")).SendClicked();
                            var preparation = (Task)Field(preparing, "_catalogPreparationWork")!;
                            await Task.Yield();
                            var preparationCancellation = (CancellationTokenSource)Field(preparing, "_catalogPreparationCancellation")!;
                            for (int request = 0; request < 16; request++)
                            {
                                var pendingSearch = IssuedElements(preparing).OfType<Entry>()
                                    .Single(x => x.AutomationId == "sr5-career-gear-search");
                                pendingSearch.Text = "pending gear " + request;
                                ((IButtonController)Find(preparing, "sr5-career-gear-find")).SendClicked();
                                Require(ReferenceEquals(Field(preparing, "_catalogPreparationWork"), preparation)
                                    && pendingSearch.IsEnabled && ((ScrollView)preparing.Content!).Content!.IsEnabled,
                                    "Repeated Find and typing must replace one request while leaving search enabled.");
                            }
                            Require(preparationCancellation.IsCancellationRequested && !preparation.IsCompleted
                                && Field(preparing, "_catalogPresentation") is null
                                && !IssuedElements(preparing).Any(x => x.AutomationId?.StartsWith("sr5-career-gear-select-", StringComparison.Ordinal) == true),
                                "Pending searches must cancel superseded work without publishing mismatched rows.");
                            Require(Field(preparing, "_search") is "pending gear 15",
                                "The departing page must have an active gear query.");
                            var back = Find(preparing, "sr5-career-gear-back");
                            Require(back.IsEnabled && !(bool)Field(preparing, "_busy")!,
                                "Catalog preparation must leave Back available outside the purchase action gate.");
                            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)back).SendClicked()));
                            Require(ReferenceEquals(navigation.CurrentPage, shop), "Back must leave pending catalog preparation.");
                            IssuedPageLifecycle(preparing, "OnDisappearing");
                            var departedBody = (VerticalStackLayout)((ScrollView)preparing.Content!).Content!;
                            Require(departedBody.Children.Count == 0 && Field(preparing, "_search") is "",
                                "Leaving must detach the search, options and callbacks immediately.");
                            await JoinIssuedPageAsync(preparation.WaitAsync(TimeSpan.FromSeconds(5)));
                            Require(departedBody.Children.Count == 0 && Field(preparing, "_search") is "",
                                "Canceled catalog work must not restore the departed query or controls.");
                            Require(Field(preparing, "_catalogPresentation") is null
                                && Field(preparing, "_catalogRequest") is null && Field(preparing, "_screen") is null
                                && preparingScreen.Input is null && preparingScreen.SelectionVersion == preparationVersion,
                                "Cancellation must finish before admission resumes, with no selection or stale publication.");
                            ((IButtonController)retainedChoice).SendClicked();
                            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)back).SendClicked()));
                            Require(ReferenceEquals(navigation.CurrentPage, shop), "Detached preparation controls must remain inert.");
                            RequireSameRewardDocument(beforePreparation, preparationStore.Get(runtime.Id).Value!);
                        }
                        finally { preparationGate.Release(); }
                        Console.WriteLine("PASS pending gear preparation: bounded replacement, query guard, cancellation and Back without mutation.");

                        var catalogRows = screen.CatalogResult!.Catalog!.Rows
                            .OrderByDescending(row => CareerGearPurchaseScreen.CanSelect(row))
                            .ThenBy(row => row.Name, StringComparer.CurrentCultureIgnoreCase)
                            .ThenBy(row => row.SourceBook, StringComparer.CurrentCultureIgnoreCase).ToArray();
                        Require(catalogRows.Length > 80, "SETUP: browse the actual full Core catalog across multiple pages.");
                        object Presentation() => Field(shop, "_catalogPresentation")
                            ?? throw new InvalidOperationException("The current catalog must have a prepared presentation.");
                        void RefreshShop() => typeof(CareerGearPurchasePage)
                            .GetMethod("Refresh", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(shop, null);
                        async Task AwaitCatalog()
                        {
                            if (Field(shop, "_catalogPreparationWork") is Task preparation)
                                await JoinIssuedPageAsync(preparation);
                        }
                        var openingPresentation = Presentation();
                        RefreshShop();
                        Require(ReferenceEquals(Presentation(), openingPresentation),
                            "The first refresh must reuse the presentation prepared during catalog loading.");
                        void RequireCatalogPage(int page)
                        {
                            var buttons = IssuedElements(shop).OfType<Button>()
                                .Where(button => button.AutomationId?.StartsWith("sr5-career-gear-select-", StringComparison.Ordinal) == true)
                                .Select(button => button.AutomationId).ToArray();
                            var expected = Enumerable.Range(page * 40, Math.Min(40, catalogRows.Length - page * 40))
                                .Where(index => CareerGearPurchaseScreen.CanSelect(catalogRows[index]))
                                .Select(index => "sr5-career-gear-select-" + index).ToArray();
                            Require(buttons.Length <= 40 && buttons.SequenceEqual(expected)
                                && (int)Field(shop, "_catalogPage")! == page,
                                "Each page must render only its original sorted Core row indices, with at most forty choices.");
                        }
                        var storeBeforeBrowsing = new FileWorkspaceStore(runtime.StateDirectory);
                        var beforeBrowsing = storeBeforeBrowsing.Get(runtime.Id).Value!;
                        var versionBeforeBrowsing = screen.SelectionVersion;
                        var search = IssuedElements(shop).OfType<Entry>().Single(x => x.AutomationId == "sr5-career-gear-search");
                        Require(search.Text == "no-such-gear-in-stock", "SETUP: clear the real opening-search empty result.");
                        search.Text = "";
                        ((IEntryController)search).SendCompleted();
                        await AwaitCatalog();
                        RequireCatalogPage(0);
                        var allPresentation = Presentation();
                        Require(!ReferenceEquals(allPresentation, openingPresentation),
                            "Changing the opening filter must replace its prepared result.");
                        RefreshShop();
                        await Click(Find(shop, "sr5-career-gear-find"));
                        Require(ReferenceEquals(Presentation(), allPresentation),
                            "Refresh and an unchanged Find must reuse the same prepared full catalog.");
                        Require(!IssuedElements(shop).Any(x => x.AutomationId == "sr5-career-gear-previous"),
                            "The first page must not offer a previous page.");
                        var firstChoice = IssuedElements(shop).OfType<Button>()
                            .First(button => button.AutomationId?.StartsWith("sr5-career-gear-select-", StringComparison.Ordinal) == true);
                        var next = Find(shop, "sr5-career-gear-next");
                        var firstScroll = shop.Content;
                        await Click(next);
                        RequireCatalogPage(1);
                        search.Text = "no-such-gear-in-stock";
                        ((IEntryController)search).SendCompleted();
                        await AwaitCatalog();
                        RequireCatalogPage(1);
                        Require(ReferenceEquals(screen, Field(shop, "_screen")) && screen.Input is null
                            && screen.SelectionVersion == versionBeforeBrowsing && Field(shop, "_review") is null,
                            "A detached keyboard search must not replace the catalog, select an item or issue a review.");
                        Require(ReferenceEquals(Presentation(), allPresentation),
                            "Next must page through the prepared catalog without filtering or sorting again.");
                        Require(ReferenceEquals(shop.Content, firstScroll)
                            && Find(shop, "sr5-career-gear-previous").Text == Sr5CareerFlowStrings.Text("Previous results")
                            && Find(shop, "sr5-career-gear-next").Text == Sr5CareerFlowStrings.Text("Next results"),
                            "A result change must reuse the scroll container and offer localized controls.");
                        await Click(firstChoice);
                        await Click(next);
                        RequireCatalogPage(1);
                        Require(screen.Input is null && screen.SelectionVersion == versionBeforeBrowsing
                            && ReferenceEquals(Field(shop, "_screen"), screen) && Field(shop, "_review") is null,
                            "Retained row and paging buttons must not select, advance, reload, or review the catalog.");
                        var laterChoice = IssuedElements(shop).OfType<Button>()
                            .First(button => button.AutomationId?.StartsWith("sr5-career-gear-select-", StringComparison.Ordinal) == true);
                        var previous = Find(shop, "sr5-career-gear-previous-bottom");
                        await Click(previous);
                        RequireCatalogPage(0);
                        Require(ReferenceEquals(Presentation(), allPresentation),
                            "Previous must reuse the same presentation and its original Core row indices.");
                        await Click(laterChoice);
                        await Click(previous);
                        RequireCatalogPage(0);
                        Require(screen.Input is null && screen.SelectionVersion == versionBeforeBrowsing,
                            "A retained later row and Previous button must remain stale on the first page.");
                        RequireSameRewardDocument(beforeBrowsing, storeBeforeBrowsing.Get(runtime.Id).Value!);
                        await Click(Find(shop, "sr5-career-gear-next-bottom"));
                        int laterIndex = Enumerable.Range(40, 40).First(index => CareerGearPurchaseScreen.CanSelect(catalogRows[index]));
                        await Click(Find(shop, "sr5-career-gear-select-" + laterIndex));
                        Require(ReferenceEquals(screen.Input?.Row, catalogRows[laterIndex])
                            && Field(shop, "_review") is null && screen.Pending is null,
                            "A later-page button must select its exact Core row without reviewing or purchasing.");
                        await Click(Find(shop, "sr5-career-gear-change-item"));
                        RequireCatalogPage(1);
                        Require(ReferenceEquals(Presentation(), allPresentation),
                            "Returning from item options must reuse this screen's unchanged catalog presentation.");
                        IssuedElements(shop).OfType<Entry>().Single(x => x.AutomationId == "sr5-career-gear-search").Text = "no-such-gear-in-stock";
                        await Click(Find(shop, "sr5-career-gear-find"));
                        Require((int)Field(shop, "_catalogPage")! == 0
                            && IssuedElements(shop).Any(x => x.AutomationId == "sr5-career-gear-empty")
                            && !IssuedElements(shop).Any(x => x.AutomationId is "sr5-career-gear-next" or "sr5-career-gear-previous"),
                            "Searching from a later page must reset empty results and remove paging controls.");
                        var emptyPresentation = Presentation();
                        Require(!ReferenceEquals(emptyPresentation, allPresentation),
                            "A changed filter must replace the full catalog presentation, even for an empty result.");
                        IssuedElements(shop).OfType<Entry>().Single(x => x.AutomationId == "sr5-career-gear-search").Text = "";
                        await Click(Find(shop, "sr5-career-gear-find"));
                        RequireCatalogPage(0);
                        var rebuiltPresentation = Presentation();
                        Require(!ReferenceEquals(rebuiltPresentation, emptyPresentation)
                            && !ReferenceEquals(rebuiltPresentation, allPresentation),
                            "Returning to All must prepare anew rather than retaining past filter lists.");
                        var presentationCulture = System.Globalization.CultureInfo.CurrentCulture;
                        var cultureGate = (SemaphoreSlim)Field(shop, "_catalogPreparationGate")!;
                        try
                        {
                            System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo(
                                presentationCulture.Name == "tr-TR" ? "en-US" : "tr-TR");
                            await cultureGate.WaitAsync();
                            try
                            {
                                RefreshShop();
                                var preparation = (Task)Field(shop, "_catalogPreparationWork")!;
                                await Task.Yield();
                                Require(!preparation.IsCompleted && Field(shop, "_catalogPresentation") is null
                                    && Find(shop, "sr5-career-gear-back").IsEnabled
                                    && ((ScrollView)shop.Content!).Content!.IsEnabled
                                    && !IssuedElements(shop).Any(x => x.AutomationId?.StartsWith("sr5-career-gear-select-", StringComparison.Ordinal) == true),
                                    "A culture cache miss must return immediately with cancellable preparation and no old choices.");
                                RefreshShop();
                                Require(ReferenceEquals(Field(shop, "_catalogPreparationWork"), preparation),
                                    "Repeated refreshes during a cache miss must share one preparation.");
                                var pendingSearch = IssuedElements(shop).OfType<Entry>()
                                    .Single(x => x.AutomationId == "sr5-career-gear-search");
                                pendingSearch.Text = "Flashlight";
                                pendingSearch.Text = "";
                                Require(Field(shop, "_catalogPresentation") is null
                                    && ReferenceEquals(Field(shop, "_catalogPreparationWork"), preparation),
                                    "Changing the pending query must replace the request without exposing intermediate choices.");
                            }
                            finally { cultureGate.Release(); }
                            await AwaitCatalog();
                            Require(!ReferenceEquals(Presentation(), rebuiltPresentation),
                                "A culture change must not reuse ordering prepared with the previous comparer.");
                            Require(Equals(Presentation().GetType().GetProperty("Culture")!.GetValue(Presentation()),
                                System.Globalization.CultureInfo.CurrentCulture), "Only the requested culture may publish.");
                            Require((string)Presentation().GetType().GetProperty("Search")!.GetValue(Presentation())! == ""
                                && IssuedElements(shop).OfType<Entry>().Single(x => x.AutomationId == "sr5-career-gear-search").Text == "",
                                "Only the latest pending query may publish after the preparation gate opens.");
                            var culturePresentation = Presentation();
                            RefreshShop();
                            Require(ReferenceEquals(Presentation(), culturePresentation),
                                "Repeated refreshes in the new culture must reuse its prepared ordering.");
                        }
                        finally
                        {
                            System.Globalization.CultureInfo.CurrentCulture = presentationCulture;
                            RefreshShop();
                            await AwaitCatalog();
                        }
                        var originalScreenPresentation = Presentation();
                        var screenField = typeof(CareerGearPurchasePage).GetField("_screen", BindingFlags.Instance | BindingFlags.NonPublic)!;
                        try
                        {
                            screenField.SetValue(shop, new CareerGearPurchaseScreen(screen.Entry, screen.Pending, screen.CatalogResult));
                            RefreshShop();
                            await AwaitCatalog();
                            Require(!ReferenceEquals(Presentation(), originalScreenPresentation),
                                "Even the same catalog and query must not reuse a former screen's presentation.");
                            RequireCatalogPage(0);
                        }
                        finally
                        {
                            screenField.SetValue(shop, screen);
                            RefreshShop();
                            await AwaitCatalog();
                        }
                        Require(!ReferenceEquals(Presentation(), originalScreenPresentation),
                            "Replacing the screen must discard its old presentation rather than cache it by runner.");
                        // Exercise clamping when a refreshed result set no longer has the old page.
                        typeof(CareerGearPurchasePage).GetField("_catalogPage", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(shop, int.MaxValue);
                        typeof(CareerGearPurchasePage).GetMethod("Refresh", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(shop, null);
                        RequireCatalogPage((catalogRows.Length - 1) / 40);
                        Require(!IssuedElements(shop).Any(x => x.AutomationId == "sr5-career-gear-next"),
                            "An out-of-range page must clamp to the last bounded result page.");
                        typeof(CareerGearPurchasePage).GetField("_search", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(shop, "no-such-gear-in-stock");
                        typeof(CareerGearPurchasePage).GetMethod("Refresh", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(shop, null);
                        await AwaitCatalog();
                        Require((int)Field(shop, "_catalogPage")! == 0
                            && IssuedElements(shop).Any(x => x.AutomationId == "sr5-career-gear-empty")
                            && !IssuedElements(shop).Any(x => x.AutomationId is "sr5-career-gear-next" or "sr5-career-gear-previous"),
                            "A result set that shrinks without a search action must clamp the existing page to zero.");
                        RequireSameRewardDocument(beforeBrowsing, storeBeforeBrowsing.Get(runtime.Id).Value!);
                        Require(ReferenceEquals(Field(shop, "_screen"), screen) && screen.Input is null
                            && screen.Pending is null && Field(shop, "_review") is null,
                            "Browsing and clamping must reuse the catalog without a query, quote, or purchase.");
                        Console.WriteLine("PASS Before Run gear catalog paging: forty-row bounds, next/previous, exact later Core selection, stale taps, search reset, clamp, unchanged workspace.");
                        Console.WriteLine("PASS gear presentation reuse: load, refresh, unchanged search, paging, options return; filter, culture, screen and lifetime invalidation.");
                        var stock = screen.CatalogResult!.Catalog!.Rows.Single(row =>
                            row.Name == "Flashlight" && row.SourceBook == "SR5");
                        var variant = screen.CatalogResult.Catalog.Rows.Single(row =>
                            row.Name == "Flashlight, Infrared" && row.SourceBook == "SR5");
                        IssuedElements(shop).OfType<Entry>().Single(x => x.AutomationId == "sr5-career-gear-search").Text =
                            "  flashlight  ";
                        await Click(Find(shop, "sr5-career-gear-find"));
                        Require(screen.Input is null, "Searching must not select or buy an item.");
                        var labels = IssuedElements(shop).OfType<Label>().Select(label => label.Text).ToList();
                        int first = labels.IndexOf(stock.Name);
                        int second = labels.IndexOf(variant.Name);
                        Require(first >= 0 && second > first && labels[first + 1] == stock.SourceBook
                            && labels[second + 1] == variant.SourceBook, "Show exact gear first and keep each book visible.");
                        await Click(Find(shop, "sr5-career-gear-select-1"));
                        Require(ReferenceEquals(screen.Input?.Row, variant), "The second button must select the infrared variant.");
                        await Click(Find(shop, "sr5-career-gear-change-item"));
                        await Click(Find(shop, "sr5-career-gear-select-0"));
                        Require(ReferenceEquals(screen.Input?.Row, stock), "The first button must select the standard flashlight.");
                    var options = ((VerticalStackLayout)((ScrollView)shop.Content!).Content).Children;
                    var details = options.OfType<VerticalStackLayout>().Single(v => v.AutomationId == "sr5-career-gear-details");
                    var toggle = Find(shop, "sr5-career-gear-toggle-details");
                    var quantity = options.OfType<Entry>().Single(e => e.AutomationId == "sr5-career-gear-quantity");
                    var markup = options.OfType<Entry>().Single(e => e.AutomationId == "sr5-career-gear-markup");
                    Require(!details.IsVisible && !options.OfType<Picker>().Any(p => p.AutomationId == "sr5-career-gear-rating")
                            && options.IndexOf(Find(shop, "sr5-career-gear-preview")) < options.IndexOf(toggle),
                        "An unrated item must offer review without an empty rating choice or expanded limits.");
                    quantity.Text = "2";
                    markup.Text = "-5";
                    var edited = screen.Input!;
                    Require(toggle.IsEnabled, "Item details must be accessible.");
                    ((IButtonController)toggle).SendClicked();
                    Require(details.IsVisible && details.Children.OfType<Label>().Any(l => l.AutomationId == "sr5-career-gear-quantity-limits")
                            && details.Children.OfType<Label>().Any(l => l.AutomationId == "sr5-career-gear-markup-limits"),
                        "The catalog limits must be available on demand.");
                    Require(toggle.IsEnabled, "Item details must be accessible.");
                    ((IButtonController)toggle).SendClicked();
                    Require(!details.IsVisible && ReferenceEquals(edited, screen.Input) && edited.Quantity == "2"
                            && edited.MarkupPercent == "-5" && quantity.Text == "2" && markup.Text == "-5",
                        "Viewing the limits must preserve the current quantity and signed markup.");
                        VerifyGearAmounts(edited);
                        await CancelReadWait("sr5-career-gear-preview");
                        var reopened = (CareerGearPurchaseScreen)Field(shop, "_screen")!;
                        Require(!ReferenceEquals(reopened, screen) && reopened.Entry == originalEntry
                            && reopened.Input is { Quantity: "2", MarkupPercent: "-5" } restored
                            && restored.Row.SourceId == stock.SourceId && reopened.Pending is null
                            && Field(shop, "_review") is null && Find(shop, "sr5-career-gear-preview").IsEnabled
                            && runtime.Coordinator.State.SavedRevision == originalEntry.Runner.SavedRevision,
                            "Leaving a price check must restore the edited draft without a review or a purchase.");
                        await Click(Find(shop, "sr5-career-gear-change-item"));
                        Require(reopened.Input is null && runtime.Coordinator.State.SavedRevision == originalEntry.Runner.SavedRevision,
                            "Switching items without confirming must not purchase either item.");
                        await VerifyNotAppliedGearDraftAsync(runtime, ui, shop);
                        // The regression ends after an unrelated save; use the new displayed baseline below.
                        originalEntry = (CareerSocialEntry)Field(shop, "_entry")!;
                    }
                    IssuedElements(shop).OfType<Entry>().Single(x => x.AutomationId == "sr5-career-gear-search").Text = "Flashlight";
                    await Click(Find(shop, "sr5-career-gear-find"));
                    await Click(Find(shop, "sr5-career-gear-select-0"));
                    await Click(Find(shop, "sr5-career-gear-preview"));
                    var canceled = (CareerGearPurchaseReview)Field(shop, "_review")!;
                    await Click(Find(shop, "sr5-career-gear-cancel"));
                    Require(await runtime.Coordinator.ConfirmCareerGearPurchaseAsync(canceled, () => true, default) is null
                        && runtime.Coordinator.State.SavedRevision == originalEntry.Runner.SavedRevision,
                        "Cancel must send no purchase, and its old review cannot confirm.");
                    await Click(Find(shop, "sr5-career-gear-preview"));
                    var purchase = (CareerGearPurchaseReview)Field(shop, "_review")!;
                    CareerGearPurchaseResolution? completed;
                    if (interruptShellSync)
                    {
                        var entry = purchase.Screen.Entry;
                        var command = purchase.Preview.Command with { ExplicitlyConfirmed = true };
                        var pending = new CareerGearPurchasePending(command,
                            CharacterCareerGearPurchaseTransaction.CommandDigest(command), entry.Owner.Owner.IsLocalSingleUser);
                        var journal = new CareerGearPurchaseJournal(Path.Combine(runtime.StateDirectory, "career-gear-purchases"));
                        var store = new FileWorkspaceStore(runtime.StateDirectory);
                        int interruptions = 0;
                        beforeShellWorkspaceList = () =>
                        {
                            if (runtime.Coordinator.State.SavedRevision != entry.Runner.SavedRevision + 1) return;
                            beforeShellWorkspaceList = null;
                            interruptions++;
                            // Interrupt only the shell refresh following the committed purchase.
                            throw new IOException("Injected post-purchase roster failure.");
                        };
                        try { await Click(Find(shop, "sr5-career-gear-confirm")); }
                        finally { beforeShellWorkspaceList = null; }
                        Require(interruptions == 1, "SETUP: interrupt the actual shell sync once at r+1.");
                        var purchases = (WorkspaceCharacterCareerGearPurchaseService)runtime.Services
                            .GetRequiredService<ICharacterCareerGearPurchaseService>();
                        var owners = (IOwnerContextLeaseAccessor)runtime.Services.GetRequiredService<IOwnerContextAccessor>();
                        var retained = journal.Read(entry.Owner, entry.Runner.WorkspaceId);
                        var committed = store.Get(entry.Owner.Owner, entry.Runner.WorkspaceId).Value!;
                        var originalReceipt = purchases.RunWithOwnerLease(owners, entry.Owner, current => current.Lookup(
                            entry.Owner.Owner, entry.Runner.WorkspaceId, command.Request.OperationId, pending.CommandDigest)).Receipt;
                        Require(originalReceipt is not null && originalReceipt.Command == command
                            && originalReceipt.CommandDigest == pending.CommandDigest
                            && CharacterCareerGearPurchaseTransaction.IsCoherent(originalReceipt)
                            && originalReceipt.CommittedWorkspaceRevision == entry.Runner.SavedRevision + 1
                            && committed.ContentRevision == originalReceipt.CommittedWorkspaceRevision
                            && committed.SavedRevision == committed.ContentRevision,
                            "The interruption must follow the exact real purchase receipt and its single saved revision.");
                        var reloaded = (CareerGearPurchaseScreen?)Field(shop, "_screen");
                        Require(ReferenceEquals(navigation.CurrentPage, shop) && retained == pending
                            && reloaded is { CatalogResult: null } && reloaded.Pending == pending
                            && reloaded.Entry.Owner == entry.Owner && reloaded.Entry.Runner.SameSelection(entry.Runner)
                            && reloaded.Entry.Runner.SavedRevision == originalReceipt!.CommittedWorkspaceRevision
                            && runtime.Coordinator.IsCareerSocialEntryCurrent(reloaded.Entry)
                            && !IssuedElements(shop).Any(c => c.AutomationId == "sr5-career-gear-confirm"),
                            "After interruption the shop must offer recovery for the pending purchase at the new revision.");
                        RequireSameRewardDocument(committed, store.Get(entry.Owner.Owner, entry.Runner.WorkspaceId).Value!);
                        var check = Find(shop, "sr5-career-gear-recover");
                        Require(check.IsEnabled, "The player must be able to check the original result.");
                        await Click(check);
                        completed = (CareerGearPurchaseResolution?)Field(shop, "_completedPurchase");
                        Require(completed is { Status: CareerGearPurchaseStatus.Saved, Pending: null, Receipt: not null }
                            && completed.Entry == reloaded!.Entry
                            && JsonSerializer.Serialize(completed.Receipt) == JsonSerializer.Serialize(originalReceipt)
                            && journal.Read(entry.Owner, entry.Runner.WorkspaceId) is null
                            && ReferenceEquals(navigation.CurrentPage, shop)
                            && runtime.Coordinator.IsCareerSocialEntryCurrent(completed.Entry),
                            "Recovery must return the original exact receipt and clear only its pending command on the same selection.");
                        await Click(check);
                        Require(ReferenceEquals(Field(shop, "_completedPurchase"), completed),
                            "A retained recovery button cannot resolve the cleared purchase again.");
                        var after = store.Get(entry.Owner.Owner, entry.Runner.WorkspaceId).Value!;
                        RequireSameRewardDocument(committed, after);
                        var xml = XElement.Parse(after.Document.Content);
                        Require((decimal?)xml.Element("nuyen") == originalReceipt!.Quote.NuyenAfter
                            && xml.Element("gears")!.Elements("gear").Count() == 1
                            && (string?)xml.Element("gears")!.Element("gear")!.Element("guid") == originalReceipt.Quote.GearId.ToString("D"),
                            "Recovery must not debit more money, save another revision, or purchase a second item.");
                    }
                    else
                    {
                        await Click(Find(shop, "sr5-career-gear-confirm"));
                        completed = (CareerGearPurchaseResolution?)Field(shop, "_completedPurchase");
                    }
                    Require(completed is { Status: CareerGearPurchaseStatus.Saved, Receipt: not null },
                        "The existing Core purchase must save and reconcile its exact receipt.");
                    Require(await runtime.Coordinator.ConfirmCareerGearPurchaseAsync(purchase, () => true, default) is null,
                        "The confirmed review cannot debit twice.");
                    if (!linked)
                    {
                        await Click(Find(shop, "sr5-career-gear-reload"));
                        Require(((CareerGearPurchaseScreen)Field(shop, "_screen")!).Input is null
                            && Field(shop, "_review") is null,
                            "A saved purchase must clear the draft before shopping for more gear.");
                    }
                    await Click(Find(shop, "sr5-career-gear-back"));
                    Require(ReferenceEquals(navigation.CurrentPage, parent), "Shop Back must return to Before Run.");
                    IssuedPageLifecycle(shop, "OnDisappearing"); appeared = parent; await Appear(parent);
                    var refreshed = (CareerSocialEntry)Field(parent, "_beforeRunEntry")!;
                    Require(refreshed.Owner == originalEntry.Owner && refreshed.Runner.WorkspaceId == originalEntry.Runner.WorkspaceId
                        && refreshed.Runner.SavedRevision == completed!.Receipt!.CommittedWorkspaceRevision
                        && refreshed.Runner.SavedRevision > originalEntry.Runner.SavedRevision,
                        "Return must bind Before Run to the actual postpurchase saved revision.");
                    Require(HasRoute(), "A resolved purchase must permit a new reviewed purchase.");
                    if (linked)
                    {
                        await Click(Find(parent, "sr5-before-run-owned-gear"));
                        Require(navigation.CurrentPage is Sr5BeforeRunGearPage, "Return must expose the actual owned inventory route.");
                        var owned = (Sr5BeforeRunGearPage)navigation.CurrentPage;
                        IssuedPageLifecycle(parent, "OnDisappearing"); appeared = owned; await Appear(owned);
                        var inventory = (Sr5BeforeRunGearFrame)Field(owned, "_frame")!;
                        Require(inventory.Catalog?.Binding.SavedRevision == refreshed.Runner.SavedRevision
                            && inventory.Catalog.Nodes.Any(node => node.DisplayPath.Contains(completed!.Receipt!.Quote.Source.Name, StringComparison.Ordinal)),
                            "Owned gear must load the purchased item from the new saved revision, not a pre-shop catalog.");
                        await navigation.PopAsync();
                        IssuedPageLifecycle(owned, "OnDisappearing"); appeared = parent; await Appear(parent);
                    }
                    await Click(originalButton);
                    Require(ReferenceEquals(navigation.CurrentPage, parent), "The pre-purchase callback must stay stale after return.");
                    var stale = Find(parent, "sr5-before-run-purchase-gear");
                    if (account is not null)
                    {
                        await account.Account.UnlinkAsync();
                        await account.LinkAsync("before-run-purchase-B", "before-run-purchase-grant-B");
                    }
                    else
                    {
                        await runtime.LoadRunnerAsync();
                        await runtime.Coordinator.SwitchWorkspaceAsync(runtime.Coordinator.State.OpenWorkspaces.Single(x => x.Id == runtime.Id));
                    }
                    await Click(stale);
                    Require(ReferenceEquals(navigation.CurrentPage, parent), "An owner or runner change must reject the retained route.");
                    Refresh(); Require(!HasRoute(), "Stale runner state must not advertise Buy gear."); AssertCapability(false);
                    Console.WriteLine($"PASS Before Run purchase: linked={linked}, interrupted shell={interruptShellSync}, empty inventory, pending/stale entry, cancel, confirm once, saved-revision return.");
                }
                finally
                {
                    IssuedPageLifecycle(appeared, "OnDisappearing");
                    GC.KeepAlive(navigation);
                }
            }
        });
    }
}
