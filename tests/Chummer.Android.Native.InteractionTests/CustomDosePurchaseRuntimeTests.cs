using System.Globalization;
using System.Text.Json;
using System.Xml.Linq;
using Chummer.Android.Native;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Contracts.Owners;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;
using Chummer.Infrastructure.Workspaces;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;

internal static partial class AfterRunAuthorityHarness
{
    internal static async Task RunCustomDosePurchaseAsync(string contentRoot)
    {
        const string prefix = "sr5-career-custom-drug-purchase-";
        var priorCulture = CultureInfo.CurrentCulture;
        var priorUiCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("de-DE");
            using var ui = new IssuedPageUiContext();
            await ui.RunAsync(async () =>
            {
                using var release = new ManualResetEventSlim();
                var service = new DosePurchasePreview(release);
                await using var runtime = new NativeRewardRuntime(contentRoot, retainedRuleSources: true, dosePurchases: service);
                await runtime.Coordinator.InitializeAsync();
                await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
                const string runnerXml = """
                    <character><name>Dose purchase fixture</name><gameedition>SR5</gameedition>
                    <settings>223a11ff-80e0-428b-89a9-6ef1c243b8b6</settings>
                    <metatype>Human</metatype><buildmethod>Priority</buildmethod>
                    <createdversion>5.225.0</createdversion><appversion>5.225.0</appversion>
                    <created>True</created><karma>100</karma><nuyen>1000</nuyen>
                    <attributes><attribute><name>EDG</name><base>4</base><karma>0</karma><totalvalue>4</totalvalue></attribute></attributes>
                    <newskills><skills/></newskills><contacts/><expenses/><improvements/>
                    <notes>Retain unrelated data</notes></character>
                    """;
                await runtime.LoadRunnerAsync(runnerXml);
                await runtime.Coordinator.SwitchWorkspaceAsync(runtime.Coordinator.State.OpenWorkspaces.Single(x => x.Id == runtime.Id));
                var entry = runtime.Coordinator.CaptureCareerSocialEntry()
                    ?? throw new InvalidOperationException("SETUP: saved Career runner was not admitted.");
                var page = new Sr5CareerCustomDrugPurchasePage(runtime.Coordinator, entry);
                var rootPage = new ContentPage();
                var navigation = new NavigationPage(rootPage);
                await navigation.PushAsync(page, false);
                var window = new Window(navigation);
                var body = (VerticalStackLayout)((ScrollView)page.Content!).Content!;
                T Find<T>(string id) where T : View =>
                    body.Children.OfType<T>().Single(x => x.AutomationId == prefix + id);
                bool Has(string id) => body.Children.OfType<View>().Any(x => x.AutomationId == prefix + id);
                Task Tap(Button button) => ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked());
                async Task Click(string id)
                {
                    await JoinIssuedPageAsync(Tap(Find<Button>(id)));
                    await ui.DrainDispatchedAsyncVoidAsync();
                }
                Task? waiting = null;
                try
                {
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                    await page.CompleteInitialNavigationAsync();
                    await ui.DrainDispatchedAsyncVoidAsync();
                    Require(Has("reload") && service.Catalogs == 1, "A catalog load failure must offer a retry.");
                    var retiredReload = Find<Button>("reload");
                    service.CatalogUnavailable = false;
                    await Click("reload");
                    Require(!Has("reload") && service.Catalogs == 2, "A loaded catalog must not offer a destructive refresh.");
                    var quantitySummaries = body.Children.OfType<Label>().Where(x => x.AutomationId == prefix + "row")
                        .Select(x => x.Text).ToArray();
                    Require(quantitySummaries.Length == 3 && quantitySummaries[0] != quantitySummaries[1]
                        && quantitySummaries[0] == quantitySummaries[2], "Two namesakes also have identical saved quantities.");
                    bool Shows(string text) => body.Children.OfType<Label>().Any(l => l.IsVisible && l.Text == text);
                    Require(Shows("Saved recipe · 1/2") && Shows("Saved recipe · 2/2") && Shows("Other recipe"),
                        "Only namesakes need a visible distinction.");
                    Find<Entry>("search").Text = "saved";
                    await Click("find");
                    Require(Shows("Saved recipe · 1/2") && Shows("Saved recipe · 2/2") && !Shows("Other recipe"),
                        "Search must retain both namesakes.");
                    Find<Entry>("search").Text = "";
                    await Click("find");
                    await JoinIssuedPageAsync(Tap(Find<Button>("select-" + service.Target.ToString("N"))));
                    await ui.DrainDispatchedAsyncVoidAsync();
                    Require(Shows("Saved recipe · 2/2") && !Shows("Saved recipe · 1/2"),
                        "Quantity entry must identify the selected namesake independently of list order.");
                    Require(!Has("reload") && Has("change-item"), "Quantity entry needs a recipe chooser, not catalog reload.");
                    Require(Find<Label>("current-quantity").Text == quantitySummaries[0],
                        "Quantity entry must show the selected recipe's saved quantity from its catalog row.");
                    var amount = Find<Entry>("quantity");
                    var review = Find<Button>("preview");
                    var hint = Find<Label>("quantity-error");
                    foreach (var invalid in new[] { "", "0", "9", "0,99999999999999999999999999999999", "2.50" })
                    {
                        amount.Text = invalid;
                        Require(!review.IsEnabled && hint.IsVisible && amount.Text == invalid,
                            "An invalid dose must stay editable and disable review.");
                    }
                    amount.Text = "2,50";
                    Require(review.IsEnabled && !hint.IsVisible && service.Previews == 0, "A corrected quantity should allow review.");
                    waiting = Tap(review);
                    var request = await service.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                    var progress = Find<ActivityIndicator>("progress");
                    Require(request.TargetDrugId == service.Target && request.AdditionalQuantity == 2.50m,
                        "The reviewed quantity must match the selected recipe and localized input.");
                    Require(!body.IsEnabled && progress.IsRunning && review.Text == "Kaufpreis wird geprüft…"
                        && body.Children.IndexOf(progress) == body.Children.IndexOf(review) + 1,
                        "Show purchase progress next to the button that started the quote.");
                    ((IButtonController)review).SendClicked();
                    release.Set();
                    await JoinIssuedPageAsync(waiting);
                    waiting = null;
                    await ui.DrainDispatchedAsyncVoidAsync();
                    Require(service.Previews == 1 && service.OtherCalls == 0, "Review must request just one quote and never commit.");
                    Require(!progress.IsRunning && body.IsEnabled && Find<Button>("preview").IsEnabled
                        && Find<Entry>("quantity").Text == "2,50" && Find<Label>("notice").IsVisible,
                        "A refused quote must retain the user's entry and allow correction.");
                    Require(!Has("reload"), "A quantity or funds refusal must not offer a draft-discarding reload.");
                    var refusedAmount = Find<Entry>("quantity");
                    var refusedReview = Find<Button>("preview");
                    refusedAmount.Text = "invalid";
                    Require(!Has("notice") && Find<Label>("quantity-error").IsVisible && !refusedReview.IsEnabled
                        && !Has("cost") && !Has("confirm") && service.Previews == 1,
                        "Editing a refused quantity must replace the obsolete quote notice with the current input error without another quote.");
                    refusedAmount.Text = "2,50";
                    Require(ReferenceEquals(Find<Entry>("quantity"), refusedAmount) && refusedReview.IsEnabled
                        && !Find<Label>("quantity-error").IsVisible && !Has("notice") && service.Previews == 1,
                        "Correcting the quantity must clear obsolete errors without rebuilding the entry or quoting automatically.");

                    const string exactQuantity = " 02,500 ";
                    service.PreviewError = null;
                    foreach (var (originalQuantity, editedQuantity, finalQuantity, expectedDoses) in new[]
                    {
                        ("2,50", " 03,000 ", " 03,000 ", 3m),
                        ("2,50", exactQuantity, exactQuantity, 2.50m),
                        (exactQuantity, "3,00", exactQuantity, 2.50m)
                    })
                    {
                        var delayedAmount = Find<Entry>("quantity");
                        delayedAmount.Text = originalQuantity;
                        var delayedReview = Find<Button>("preview");
                        int previewsBeforeEdit = service.Previews;
                        service.HoldNextPreview();
                        waiting = Tap(delayedReview);
                        var supersededRequest = await service.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                        var supersededSelection = service.LastSelection!;
                        var delayedProgress = Find<ActivityIndicator>("progress");
                        delayedAmount.Text = editedQuantity;
                        if (finalQuantity != editedQuantity) delayedAmount.Text = finalQuantity;
                        Require(!body.IsEnabled && delayedProgress.IsRunning && !Has("confirm")
                            && delayedReview.Text == "Kaufpreis wird geprüft…",
                            "Delayed quantity edits must keep quote progress active without enabling confirmation.");
                        ((IButtonController)delayedReview).SendClicked();
                        release.Set();
                        await JoinIssuedPageAsync(waiting);
                        waiting = null;
                        await ui.DrainDispatchedAsyncVoidAsync();
                        Require(service.Previews == previewsBeforeEdit + 1 && service.Commits == 0 && service.OtherCalls == 0
                            && !Has("confirm") && !Has("cancel") && !Has("cost") && !Has("reload") && Has("quantity")
                            && Find<Entry>("quantity").Text == finalQuantity && Find<Button>("preview").IsEnabled
                            && !delayedProgress.IsRunning && body.IsEnabled,
                            "Any edit, including formatting or edit-then-revert, must retire the old price, preserve exact text and require fresh review with zero commits.");
                        delayedAmount.Text = "4,00";
                        await JoinIssuedPageAsync(Tap(delayedReview));
                        Require(Find<Entry>("quantity").Text == finalQuantity && service.Previews == previewsBeforeEdit + 1
                            && service.Commits == 0 && service.OtherCalls == 0,
                            "Detached quantity and preview controls must not replace the retained draft or request another quote.");
                        await Click("preview");
                        Require(Has("confirm") && service.Previews == previewsBeforeEdit + 2
                            && service.LastRequest!.AdditionalQuantity == expectedDoses
                            && service.LastRequest.OperationId != supersededRequest.OperationId
                            && ReferenceEquals(service.LastSelection, supersededSelection)
                            && service.Commits == 0 && service.OtherCalls == 0,
                            "A superseded quote needs a new review operation for the retained quantity and catalog selection before confirmation.");
                        await Click("cancel");
                        Require(Find<Entry>("quantity").Text == finalQuantity && service.Commits == 0 && service.OtherCalls == 0,
                            "Canceling a fresh review must retain the delayed edit without committing either price.");
                    }
                    Find<Entry>("quantity").Text = exactQuantity;
                    await Click("preview");
                    var firstRequest = service.LastRequest!;
                    var firstSelection = service.LastSelection!;
                    Require(Shows("Saved recipe · 2/2") && !Shows("Saved recipe · 1/2")
                        && Find<Label>("component").Text == Sr5CareerFlowStrings.Format("{0} · level {1} · {2} {3}",
                            "Smoothtalk", 2, "TEST", "17"),
                        "Review must identify the same saved recipe and show the actual quoted component and level.");
                    Require(Has("confirm") && Has("cancel") && !Has("reload") && !Has("quantity")
                        && service.OtherCalls == 0, "An offered quote requires explicit review without reload or dispatch.");
                    Require(Find<Label>("doses-before").Text == Sr5CareerFlowStrings.Format("Doses before purchase: {0}", "2")
                        && Find<Label>("doses-additional").Text == Sr5CareerFlowStrings.Format("Additional doses: {0}", "2,500")
                        && Find<Label>("doses-after").Text == Sr5CareerFlowStrings.Format("Doses after purchase: {0}", "4,500")
                        && Find<Label>("cost").Text == Sr5CareerFlowStrings.Format("Purchase cost: {0} Nuyen", "25,000"),
                        "Confirmation must display the selected recipe's quoted quantities and cost using the current culture.");
                    Require(firstRequest.TargetDrugId == service.Target && firstRequest.AdditionalQuantity == 2.50m
                        && firstSelection.Binding.OwnerId == entry.Owner.Owner.NormalizedValue
                        && firstSelection.Binding.WorkspaceId == entry.Runner.WorkspaceId
                        && firstSelection.Binding.WorkspaceRevision == entry.Runner.SavedRevision,
                        "The review must retain the selected owner, saved revision and recipe.");
                    var retiredConfirm = Find<Button>("confirm");
                    await Click("cancel");
                    Require(Find<Entry>("quantity").Text == exactQuantity && Has("change-item") && !Has("reload")
                        && service.Catalogs == 2 && service.OtherCalls == 0,
                        "Review cancellation must retain the exact quantity text without loading or sending a purchase.");
                    await JoinIssuedPageAsync(Tap(retiredConfirm));
                    await JoinIssuedPageAsync(Tap(retiredReload));
                    Require(Find<Entry>("quantity").Text == exactQuantity && service.Catalogs == 2 && service.OtherCalls == 0,
                        "Detached confirm/reload controls must not consume or replace the retained draft.");
                    await Click("preview");
                    Require(ReferenceEquals(service.LastSelection, firstSelection)
                        && service.LastRequest!.AdditionalQuantity == firstRequest.AdditionalQuantity
                        && service.LastRequest.TargetDrugId == firstRequest.TargetDrugId
                        && service.LastRequest.OperationId != firstRequest.OperationId,
                        "Re-review after Cancel must use the same catalog selection and quantity with a fresh operation.");
                    await Click("cancel");
                    await Click("change-item");
                    Require(Has("select-" + service.OtherTarget.ToString("N")) && !Has("quantity") && !Has("reload")
                        && !Has("notice") && service.Catalogs == 2,
                        "Choosing another recipe must return to the existing catalog without a cancellation notice or reload.");
                    await Click("select-" + service.OtherTarget.ToString("N"));
                    Require(Find<Entry>("quantity").Text == "1", "A different recipe must start with its own default quantity.");
                    Require(Find<Label>("current-quantity").Text == quantitySummaries[1],
                        "Choosing another recipe must replace the saved quantity summary with that recipe's own row.");
                    Find<Entry>("quantity").Text = "3,00";
                    service.PreviewError = "custom_drug_catalog_selection_stale";
                    await Click("preview");
                    Require(Find<Entry>("quantity").Text == "3,00" && !Has("reload") && service.OtherCalls == 0,
                        "A stale quote must keep the draft editable until the player leaves quantity entry.");
                    await Click("change-item");
                    Require(Has("reload") && !Has("select-" + service.Target.ToString("N")) && !Has("quantity"),
                        "A known stale catalog must offer reload after leaving the draft, without reusing stale rows.");
                    await Click("reload");
                    Require(service.Catalogs == 3 && !Has("reload"), "A successful stale-catalog reload must retire the retry.");
                    await Click("select-" + service.Target.ToString("N"));
                    Find<Entry>("quantity").Text = exactQuantity;
                    var retiredPreview = Find<Button>("preview");
                    var retiredChange = Find<Button>("change-item");
                    var retiredBack = Find<Button>("back");
                    int previewsBeforeSwitch = service.Previews;
                    await runtime.LoadRunnerAsync(runnerXml.Replace("Dose purchase fixture", "Other dose purchase fixture"));
                    await runtime.Coordinator.SwitchWorkspaceAsync(runtime.Coordinator.State.OpenWorkspaces.Single(x => x.Id == runtime.Id));
                    await ui.DrainDispatchedAsyncVoidAsync();
                    Require(!runtime.Coordinator.IsCareerCustomDrugPurchaseIdentityCurrent(entry)
                        && !Has("quantity") && !Has("confirm") && !Has("reload") && Has("back"),
                        "A runner switch must retire the old draft without offering a reload into the new runner.");
                    await JoinIssuedPageAsync(Tap(retiredPreview));
                    await JoinIssuedPageAsync(Tap(retiredChange));
                    await JoinIssuedPageAsync(Tap(retiredBack));
                    Require(ReferenceEquals(navigation.CurrentPage, page), "A detached Back button cannot close the current page.");
                    await Click("back");
                    Require(ReferenceEquals(navigation.CurrentPage, rootPage),
                        "The visible Back button must let the player leave purchases after changing runners.");
                    Require(service.Previews == previewsBeforeSwitch && service.Catalogs == 3 && service.OtherCalls == 0,
                        "Detached draft controls must not act for another runner.");

                    IssuedPageLifecycle(page, "OnDisappearing");
                    var otherEntry = runtime.Coordinator.CaptureCareerSocialEntry()
                        ?? throw new InvalidOperationException("SETUP: second saved Career runner was not admitted.");
                    page = new Sr5CareerCustomDrugPurchasePage(runtime.Coordinator, otherEntry);
                    await navigation.PushAsync(page, false);
                    body = (VerticalStackLayout)((ScrollView)page.Content!).Content!;
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                    await page.CompleteInitialNavigationAsync();
                    await ui.DrainDispatchedAsyncVoidAsync();
                    Require(!Has("quantity") && !Has("reload"), "A new runner must begin at recipe selection without the old draft.");
                    await Click("select-" + service.Target.ToString("N"));
                    Require(Find<Entry>("quantity").Text == "1", "Even a matching recipe identity on another runner cannot inherit quantity.");
                    service.PreviewError = null;
                    await Click("preview");
                    Require(service.OtherCalls == 0, "The new runner's review must not send a purchase before confirmation.");
                    await Click("confirm");
                    int catalogsBeforeRecovery = service.Catalogs;
                    Require(Has("recover") && Has("back") && !Has("reload") && !Has("confirm") && !Has("quantity")
                        && service.Commits == 1 && service.Lookups == 1,
                        "An uncertain purchase must expose only original-result recovery and navigation.");
                    await Click("recover");
                    Require(Has("recover") && !Has("reload") && service.Commits == 1 && service.Lookups == 2
                        && service.Catalogs == catalogsBeforeRecovery,
                        "Checking a pending purchase must look up the original command without reloading sources or resending it.");
                }
                finally
                {
                    release.Set();
                    if (waiting is not null) await JoinIssuedPageAsync(waiting);
                    IssuedPageLifecycle(page, "OnDisappearing");
                    window.Page = null;
                }
            });
            await ui.RunAsync(() => CustomDosePurchaseLostReceiptRecoveryAsync(contentRoot, ui));
            Console.WriteLine("PASS custom dose purchase quantity, review cancellation, contextual reload, runner retirement and pending recovery.");
        }
        finally
        {
            CultureInfo.CurrentCulture = priorCulture;
            CultureInfo.CurrentUICulture = priorUiCulture;
        }
    }

    private static async Task CustomDosePurchaseLostReceiptRecoveryAsync(string contentRoot, IssuedPageUiContext ui)
    {
        const string prefix = "sr5-career-custom-drug-purchase-";
        const decimal additional = 2.50m;
        string xml = await CreateRunContactImportAsync(contentRoot, Guid.NewGuid(), Guid.NewGuid());
        string directory = Directory.CreateTempSubdirectory("chummer-custom-dose-lost-reply-").FullName;
        var preferences = new RuntimePreferences();
        preferences.Set("sr5.career.owner.v1", OwnerId.ToString("D"));
        var first = new DosePurchaseLostReply { LoseReplies = true };
        var target = Guid.NewGuid();
        XElement Drug(XElement root) => root.Element("drugs")!.Elements("drug")
            .Single(x => Guid.Parse(x.Element("guid")!.Value) == target);
        T Find<T>(Sr5CareerCustomDrugPurchasePage page, string id) where T : View =>
            ((VerticalStackLayout)((ScrollView)page.Content!).Content!).Children.OfType<T>()
                .Single(x => x.AutomationId == prefix + id);
        bool Has(Sr5CareerCustomDrugPurchasePage page, string id) =>
            ((VerticalStackLayout)((ScrollView)page.Content!).Content!).Children.OfType<View>()
                .Any(x => x.AutomationId == prefix + id);
        async Task Click(Button button)
        {
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked()));
            await ui.DrainDispatchedAsyncVoidAsync();
        }
        async Task<(Sr5CareerCustomDrugPurchasePage Page, Window Window)> Open(NativeRewardRuntime runtime, CareerSocialEntry entry)
        {
            var page = new Sr5CareerCustomDrugPurchasePage(runtime.Coordinator, entry);
            var navigation = new NavigationPage(new ContentPage());
            await navigation.PushAsync(page, false);
            var window = new Window(navigation);
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
            await page.CompleteInitialNavigationAsync();
            await ui.DrainDispatchedAsyncVoidAsync();
            return (page, window);
        }

        try
        {
            CareerCustomDrugPurchasePending pending;
            CharacterCareerCustomDrugPurchaseReceipt receipt;
            string savedContent, savedAuxiliary;
            long savedRevision;
            Button originalConfirm;
            await using (var runtime = new NativeRewardRuntime(contentRoot, retainedRuleSources: true,
                retainedStateDirectory: directory, preferenceStore: preferences, dosePurchases: first))
            {
                first.Attach(runtime);
                await runtime.Coordinator.InitializeAsync();
                await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
                // Reuse the production Standard/Tank recipe fixture; Core owns the price and quantity policy.
                var authority = runtime.Services.GetRequiredService<ICharacterCustomDrugAuthority>();
                var prepared = authority.Prepare(xml, 1, CharacterCustomDrugContext.Career);
                var selection = new CharacterCustomDrugSelection("Windows Tank recipe",
                    new(Guid.Parse("b00a075a-2c2c-4816-bb4a-0d0a33d06370")), 1, false, false, 0,
                    [new(new(Guid.Parse("33ae6b1c-62f6-4824-967d-0e2b37c7d1b9")), 0)]);
                var quote = authority.Quote(prepared, selection);
                Require(prepared.Exact && quote.Exact, "SETUP: real dose recipe sources and quote are required.");
                var acquired = authority.Commit(xml, 1, CharacterCustomDrugContext.Career,
                    new(prepared.ContentRevision, prepared.CharacterDigest, prepared.CatalogDigest,
                        prepared.RulesDigest, quote.QuoteDigest, "native-purchase-recovery-recipe", selection,
                        new(target), [Guid.NewGuid()]));
                Require(acquired.Committed, "SETUP: real dose recipe was not authored: " + acquired.BlockReason);
                await runtime.LoadRunnerAsync(acquired.CharacterXml);
                await runtime.Coordinator.SwitchWorkspaceAsync(runtime.Coordinator.State.OpenWorkspaces.Single(x => x.Id == runtime.Id));
                var entry = runtime.Coordinator.CaptureCareerSocialEntry()
                    ?? throw new InvalidOperationException("SETUP: saved recipe runner is unavailable.");
                var original = ReadRunContactFixture(runtime);
                var before = XElement.Parse(original.Document.Content);
                var flow = await Open(runtime, entry);
                try
                {
                    await Click(Find<Button>(flow.Page, "select-" + target.ToString("N")));
                    Find<Entry>(flow.Page, "quantity").Text = additional.ToString(CultureInfo.CurrentCulture);
                    await Click(Find<Button>(flow.Page, "preview"));
                    var preview = first.Previewed
                        ?? throw new InvalidOperationException("SETUP: real sources must authorize the existing 2.50-dose purchase fixture.");
                    Require(preview.Command.Request.TargetDrugId == target && preview.Command.Request.AdditionalQuantity == additional
                        && preview.Quote.QuantityBefore == 1m && preview.Quote.QuantityAfter == 1m + additional
                        && preview.Quote.Price.ChargedCost == preview.Quote.Price.UnitCost * additional
                        && Find<Label>(flow.Page, "doses-additional").Text == Sr5CareerFlowStrings.Format("Additional doses: {0}", additional.ToString(CultureInfo.CurrentCulture))
                        && Find<Label>(flow.Page, "cost").Text == Sr5CareerFlowStrings.Format("Purchase cost: {0} Nuyen", preview.Quote.Price.ChargedCost.ToString(CultureInfo.CurrentCulture)),
                        "The real multi-dose review must retain the recipe, dose units and Core-authorized charge.");
                    originalConfirm = Find<Button>(flow.Page, "confirm");
                    await Click(originalConfirm);
                    pending = new CareerCustomDrugPurchaseJournal(Path.Combine(directory, "career-custom-drug-purchase"))
                        .Read(entry.Owner, runtime.Id) ?? throw new InvalidOperationException("Lost reply erased the pending purchase.");
                    receipt = first.Committed!.Receipt ?? throw new InvalidOperationException("Core did not save a purchase receipt.");
                    Require(first.Committed.Outcome == CharacterCareerCustomDrugPurchaseOutcome.Applied
                        && CharacterCareerCustomDrugPurchaseTransaction.IsCoherent(receipt)
                        && receipt.Command == pending.Command && receipt.CommandDigest == pending.CommandDigest
                        && first.Commits == 1 && first.Lookups == 1 && Has(flow.Page, "recover")
                        && !Has(flow.Page, "confirm") && !Has(flow.Page, "quantity"),
                        "Losing the real commit and lookup replies must leave only the original purchase pending.");
                    var saved = ReadRunContactFixture(runtime);
                    var after = XElement.Parse(saved.Document.Content);
                    Require(saved.ContentRevision == original.ContentRevision + 1 && saved.SavedRevision == saved.ContentRevision
                        && decimal.Parse(Drug(after).Element("quantity")!.Value, CultureInfo.InvariantCulture) == 1m + additional
                        && decimal.Parse(before.Element("nuyen")!.Value, CultureInfo.InvariantCulture)
                            - decimal.Parse(after.Element("nuyen")!.Value, CultureInfo.InvariantCulture) == preview.Quote.Price.ChargedCost
                        && after.Element("expenses")!.Elements().Count() == before.Element("expenses")!.Elements().Count() + 1,
                        "One purchase must add the reviewed doses and charge once in one saved revision and expense.");
                    // Everything besides stock, balance and the new expense must retain its authored identity and XML.
                    foreach (var root in new[] { before, after })
                    {
                        Drug(root).Element("quantity")!.Remove();
                        root.Element("nuyen")!.Remove();
                        root.Element("expenses")!.Remove();
                    }
                    Require(XNode.DeepEquals(before, after), "Buying doses must preserve the recipe GUID, components and unrelated runner XML.");
                    savedContent = saved.Document.Content;
                    savedAuxiliary = JsonSerializer.Serialize(saved.Document.AuxiliaryState);
                    savedRevision = saved.SavedRevision;
                }
                finally
                {
                    IssuedPageLifecycle(flow.Page, "OnDisappearing");
                    flow.Window.Page = null;
                    await ui.DrainDispatchedAsyncVoidAsync();
                }
            }

            var recovered = new DosePurchaseLostReply();
            await using var reopened = new NativeRewardRuntime(contentRoot, retainedRuleSources: true,
                retainedStateDirectory: directory, preferenceStore: preferences, dosePurchases: recovered);
            recovered.Attach(reopened);
            await reopened.Coordinator.InitializeAsync();
            await AccountStartupTask(reopened.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
            reopened.Id = pending.Command.Request.WorkspaceId;
            await reopened.Presenter.LoadAsync(reopened.Id, default);
            await reopened.Coordinator.SwitchWorkspaceAsync(reopened.Coordinator.State.OpenWorkspaces.Single(x => x.Id == reopened.Id));
            var freshEntry = reopened.Coordinator.CaptureCareerSocialEntry()
                ?? throw new InvalidOperationException("SETUP: cold saved recipe runner is unavailable.");
            var cold = await Open(reopened, freshEntry);
            try
            {
                var journal = new CareerCustomDrugPurchaseJournal(Path.Combine(directory, "career-custom-drug-purchase"));
                Require(journal.Read(freshEntry.Owner, reopened.Id) == pending && Has(cold.Page, "recover")
                    && !Has(cold.Page, "quantity") && !Has(cold.Page, "confirm") && !Has(cold.Page, "reload")
                    && recovered.Catalogs == 0 && recovered.Previews == 0 && recovered.Commits == 0 && recovered.Lookups == 0,
                    "A fresh runtime and page must retain the exact pending recipe/quantity without a catalog read or new purchase.");
                var recovery = Find<Button>(cold.Page, "recover");
                using var releaseCatalog = new ManualResetEventSlim();
                var catalogStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                recovered.OnCatalog = () =>
                {
                    catalogStarted.TrySetResult(true);
                    if (!releaseCatalog.Wait(TimeSpan.FromSeconds(20))) throw new TimeoutException("Catalog hold timed out.");
                    throw new IOException("Injected catalog failure after the original receipt was verified.");
                };
                var checking = Click(recovery);
                try
                {
                    await catalogStarted.Task.WaitAsync(TimeSpan.FromSeconds(15));
                    Require(Find<Label>(cold.Page, "notice").Text == Sr5CareerFlowStrings.Text("Dose purchase saved.")
                        && Find<ActivityIndicator>(cold.Page, "progress").IsRunning
                        && !Has(cold.Page, "recover") && !Has(cold.Page, "confirm"),
                        "Show the authenticated result while the next catalog is pending and retire purchase controls.");
                }
                finally
                {
                    releaseCatalog.Set();
                    await checking;
                    recovered.OnCatalog = null;
                }
                Require(recovered.LookedUp?.Receipt is { } found && found.Command == pending.Command
                    && found.CommandDigest == receipt.CommandDigest && found.CommittedWorkspaceRevision == receipt.CommittedWorkspaceRevision
                    && found.CharacterPayloadDigestAfter == receipt.CharacterPayloadDigestAfter
                    && recovered.LookupIdentity == (freshEntry.Owner.Owner, reopened.Id, pending.Command.Request.OperationId, pending.CommandDigest)
                    && journal.Read(freshEntry.Owner, reopened.Id) is null && !Has(cold.Page, "recover")
                    && Find<Label>(cold.Page, "notice").Text == Sr5CareerFlowStrings.Text("Dose purchase saved."),
                    "Cold recovery must authenticate the original saved receipt and clear only its resolved journal record.");
                Require(recovered.Catalogs == 1 && Has(cold.Page, "reload") && !Has(cold.Page, "progress")
                    && Find<Label>(cold.Page, "catalog-blocked").Text == Sr5CareerFlowStrings.Text("The saved recipes could not be loaded for this runner."),
                    "A failed next read must offer catalog reload and leave the verified purchase outcome intact.");
                await Click(Find<Button>(cold.Page, "reload"));
                Require(recovered.Catalogs == 2 && !Has(cold.Page, "reload") && !Has(cold.Page, "recover")
                    && !Has(cold.Page, "confirm"), "Retry must reload the catalog only.");
                await Click(originalConfirm);
                await Click(recovery);
                var unchanged = ReadRunContactFixture(reopened);
                Require(first.Commits == 1 && recovered.Commits == 0 && recovered.Previews == 0 && recovered.Lookups == 1
                    && unchanged.ContentRevision == savedRevision && unchanged.SavedRevision == savedRevision
                    && unchanged.Document.Content == savedContent && JsonSerializer.Serialize(unchanged.Document.AuxiliaryState) == savedAuxiliary,
                    "Receipt recovery and detached controls must not dispatch another purchase, charge or mutate saved receipt history.");
            }
            finally
            {
                IssuedPageLifecycle(cold.Page, "OnDisappearing");
                cold.Window.Page = null;
                await ui.DrainDispatchedAsyncVoidAsync();
            }
            Console.WriteLine("PASS real multi-dose purchase lost-reply recovery on a fresh runtime/page preserves recipe, units, charge and one commit.");
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    private sealed class DosePurchaseLostReply : ICharacterCareerCustomDrugPurchaseService
    {
        private WorkspaceCharacterCareerCustomDrugPurchaseService _inner = null!;
        private IOwnerContextLeaseAccessor _owners = null!;
        internal bool LoseReplies;
        internal Action? OnCatalog;
        internal int Catalogs, Previews, Commits, Lookups;
        internal CharacterCareerCustomDrugPurchasePreview? Previewed;
        internal CharacterCareerCustomDrugPurchaseResult? Committed, LookedUp;
        internal (OwnerScope Owner, CharacterWorkspaceId Workspace, Guid Operation, string Digest) LookupIdentity;
        internal void Attach(NativeRewardRuntime runtime)
        {
            _inner = (WorkspaceCharacterCareerCustomDrugPurchaseService)runtime.Services.GetRequiredService<ICharacterCareerCustomDrugPurchaseService>();
            _owners = (IOwnerContextLeaseAccessor)runtime.Services.GetRequiredService<IOwnerContextAccessor>();
        }
        private T WithOwner<T>(OwnerScope owner, Func<ICharacterCareerCustomDrugPurchaseService, T> action)
        {
            var stamp = _owners.Capture();
            Require(stamp.Owner == owner, "The reply-loss probe must retain the live purchase owner.");
            return _inner.RunWithOwnerLease(_owners, stamp, action);
        }
        public CharacterCareerCustomDrugPurchaseCatalogResult QueryCatalog(OwnerScope owner, CharacterCareerCustomDrugPurchaseCatalogQuery query)
        {
            ++Catalogs;
            OnCatalog?.Invoke();
            return WithOwner(owner, service => service.QueryCatalog(owner, query));
        }
        public CharacterCareerCustomDrugPurchasePreviewResult Preview(OwnerScope owner, CharacterCareerCustomDrugPurchaseRequest request,
            CharacterCareerCustomDrugPurchaseCatalogSelection selection)
        { ++Previews; var result = WithOwner(owner, service => service.Preview(owner, request, selection)); Previewed = result.Preview; return result; }
        public CharacterCareerCustomDrugPurchaseResult Commit(OwnerScope owner, CharacterCareerCustomDrugPurchaseCommand command,
            CancellationToken cancellationToken = default)
        {
            ++Commits;
            Committed = WithOwner(owner, service => service.Commit(owner, command, cancellationToken));
            if (LoseReplies) throw new IOException("Injected loss of the saved dose purchase response.");
            return Committed;
        }
        public CharacterCareerCustomDrugPurchaseResult Lookup(OwnerScope owner, CharacterWorkspaceId workspaceId,
            Guid operationId, string commandDigest)
        {
            ++Lookups;
            LookupIdentity = (owner, workspaceId, operationId, commandDigest);
            LookedUp = WithOwner(owner, service => service.Lookup(owner, workspaceId, operationId, commandDigest));
            if (LoseReplies) throw new IOException("Injected loss of the dose purchase lookup response.");
            return LookedUp;
        }
    }

    private sealed class DosePurchasePreview(ManualResetEventSlim release) : ICharacterCareerCustomDrugPurchaseService
    {
        internal TaskCompletionSource<CharacterCareerCustomDrugPurchaseRequest> Entered { get; private set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly Guid Target = new("00000000-0000-0000-0000-000000000002");
        private readonly Guid _namesake = new("00000000-0000-0000-0000-000000000001");
        internal readonly Guid OtherTarget = Guid.NewGuid();
        internal bool CatalogUnavailable = true;
        internal string? PreviewError = CharacterCustomDrugBlockers.InsufficientFunds;
        internal int Catalogs;
        internal int Previews;
        internal int OtherCalls;
        internal int Commits;
        internal int Lookups;
        internal CharacterCareerCustomDrugPurchaseRequest? LastRequest;
        internal CharacterCareerCustomDrugPurchaseCatalogSelection? LastSelection;
        private CharacterCareerCustomDrugPurchaseCommand? _confirmed;

        internal void HoldNextPreview()
        {
            release.Reset();
            Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        public CharacterCareerCustomDrugPurchaseCatalogResult QueryCatalog(OwnerScope owner, CharacterCareerCustomDrugPurchaseCatalogQuery query)
        {
            Interlocked.Increment(ref Catalogs);
            if (CatalogUnavailable)
                return new(CharacterCareerCustomDrugPurchaseOutcome.Unavailable, null, query.ExpectedWorkspaceRevision,
                    ["custom_drug_catalog_unresolved"]);
            string digest = new('a', 64);
            var binding = new CharacterCareerCustomDrugPurchaseBinding(owner.NormalizedValue, query.WorkspaceId,
                query.ExpectedWorkspaceRevision, digest, digest, digest, digest, digest, "profile", digest, digest);
            var row = new CharacterCareerCustomDrugPurchaseCatalogRow(Target, "Saved recipe", "Standard", 2m, true,
                new(CharacterCareerCustomDrugPurchaseQuantityUnit.Dose, 2, 0.01m, 8m, 0.01m, 1m, 10m), [], new(Target, binding));
            var other = row with { TargetDrugId = OtherTarget, Name = "Other recipe", CurrentQuantity = 5m, Selection = new(OtherTarget, binding) };
            var namesake = row with { TargetDrugId = _namesake, Selection = new(_namesake, binding) };
            return new(CharacterCareerCustomDrugPurchaseOutcome.Available, new(binding, [row, other, namesake]), query.ExpectedWorkspaceRevision, []);
        }

        public CharacterCareerCustomDrugPurchasePreviewResult Preview(OwnerScope owner, CharacterCareerCustomDrugPurchaseRequest request,
            CharacterCareerCustomDrugPurchaseCatalogSelection selection)
        {
            Interlocked.Increment(ref Previews);
            LastRequest = request;
            LastSelection = selection;
            Entered.TrySetResult(request);
            if (!release.Wait(TimeSpan.FromSeconds(20))) throw new TimeoutException("Dose preview was not released.");
            if (PreviewError is { } error) return new(CharacterCareerCustomDrugPurchaseOutcome.Unavailable, Error: error);
            // Synthetic service response for native interaction only; not a pricing or receipt-validity test.
            string digest = new('b', 64);
            var grade = new CharacterCustomDrugGradeId(Guid.Parse("11111111-1111-4111-8111-111111111111"));
            string name = request.TargetDrugId == OtherTarget ? "Other recipe" : "Saved recipe";
            var component = new CharacterCustomDrugSelectedComponent(new(Guid.NewGuid()),
                request.TargetDrugId == Target ? "Smoothtalk" : "Crush", CharacterCustomDrugComponentCategory.Block,
                2, 10m, 0, default, "TEST", "17", []);
            decimal cost = request.AdditionalQuantity * 10m;
            var price = new CharacterCustomDrugQuote(true, "", name, grade, "Standard", request.AdditionalQuantity,
                10m, 10m, cost, -cost, 0, default, 0, 0, new([], [], [], [], 0, 0, 0, 0, 0), [component], digest);
            var quote = new CharacterCareerCustomDrugPurchaseQuote(null!, "", "",
                new(name, grade, request.AdditionalQuantity, false, false, 0m, [new(component.ComponentId, component.Level)]), "", price,
                2m, 2m + request.AdditionalQuantity, 1000m, 1000m - cost, Guid.NewGuid());
            return new(CharacterCareerCustomDrugPurchaseOutcome.Available,
                new(new(request, selection.Binding, ExpectedPreviewDigest: digest), quote, digest));
        }

        public CharacterCareerCustomDrugPurchaseResult Commit(OwnerScope owner, CharacterCareerCustomDrugPurchaseCommand command,
            CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref OtherCalls);
            Interlocked.Increment(ref Commits);
            Require(command.ExplicitlyConfirmed && command.Binding.OwnerId == owner.NormalizedValue,
                "Only an explicitly confirmed owner-bound command may be sent.");
            _confirmed = command;
            return new(CharacterCareerCustomDrugPurchaseOutcome.UnknownOutcome);
        }

        public CharacterCareerCustomDrugPurchaseResult Lookup(OwnerScope owner, CharacterWorkspaceId workspaceId,
            Guid operationId, string commandDigest)
        {
            Interlocked.Increment(ref OtherCalls);
            Interlocked.Increment(ref Lookups);
            Require(_confirmed is { } command && command.Binding.OwnerId == owner.NormalizedValue
                && command.Request.WorkspaceId == workspaceId && command.Request.OperationId == operationId
                && CharacterCareerCustomDrugPurchaseTransaction.CommandDigest(command) == commandDigest,
                "Recovery must check the original confirmed command and owner.");
            return new(CharacterCareerCustomDrugPurchaseOutcome.UnknownOutcome);
        }
    }
}
