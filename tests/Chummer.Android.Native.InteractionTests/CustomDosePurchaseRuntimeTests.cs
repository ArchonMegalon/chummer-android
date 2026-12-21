using System.Globalization;
using Chummer.Android.Native;
using Chummer.Application.Characters;
using Chummer.Contracts.Owners;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;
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
                var navigation = new NavigationPage(new ContentPage());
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
                    Require(quantitySummaries.Length == 2 && quantitySummaries[0] != quantitySummaries[1],
                        "The saved recipes must have distinct quantity summaries for selection checks.");
                    await JoinIssuedPageAsync(Tap(Find<Button>("select-" + service.Target.ToString("N"))));
                    await ui.DrainDispatchedAsyncVoidAsync();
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
                    int previewsBeforeSwitch = service.Previews;
                    await runtime.LoadRunnerAsync(runnerXml.Replace("Dose purchase fixture", "Other dose purchase fixture"));
                    await runtime.Coordinator.SwitchWorkspaceAsync(runtime.Coordinator.State.OpenWorkspaces.Single(x => x.Id == runtime.Id));
                    await ui.DrainDispatchedAsyncVoidAsync();
                    Require(!runtime.Coordinator.IsCareerCustomDrugPurchaseIdentityCurrent(entry)
                        && !Has("quantity") && !Has("confirm") && !Has("reload") && Has("back"),
                        "A runner switch must retire the old draft without offering a reload into the new runner.");
                    await JoinIssuedPageAsync(Tap(retiredPreview));
                    await JoinIssuedPageAsync(Tap(retiredChange));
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
            Console.WriteLine("PASS custom dose purchase quantity, review cancellation, contextual reload, runner retirement and pending recovery.");
        }
        finally
        {
            CultureInfo.CurrentCulture = priorCulture;
            CultureInfo.CurrentUICulture = priorUiCulture;
        }
    }

    private sealed class DosePurchasePreview(ManualResetEventSlim release) : ICharacterCareerCustomDrugPurchaseService
    {
        internal TaskCompletionSource<CharacterCareerCustomDrugPurchaseRequest> Entered { get; private set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly Guid Target = Guid.NewGuid();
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
            var other = row with { TargetDrugId = OtherTarget, Name = "Other saved recipe", CurrentQuantity = 5m, Selection = new(OtherTarget, binding) };
            return new(CharacterCareerCustomDrugPurchaseOutcome.Available, new(binding, [row, other]), query.ExpectedWorkspaceRevision, []);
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
            string name = request.TargetDrugId == Target ? "Saved recipe" : "Other saved recipe";
            decimal cost = request.AdditionalQuantity * 10m;
            var price = new CharacterCustomDrugQuote(true, "", name, grade, "Standard", request.AdditionalQuantity,
                10m, 10m, cost, -cost, 0, default, 0, 0, new([], [], [], [], 0, 0, 0, 0, 0), [], digest);
            var quote = new CharacterCareerCustomDrugPurchaseQuote(null!, "", "",
                new(name, grade, request.AdditionalQuantity, false, false, 0m, []), "", price,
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
