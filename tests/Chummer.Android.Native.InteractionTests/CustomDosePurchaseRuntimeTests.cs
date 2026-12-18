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
                await runtime.LoadRunnerAsync("""
                    <character><name>Dose purchase fixture</name><gameedition>SR5</gameedition>
                    <settings>223a11ff-80e0-428b-89a9-6ef1c243b8b6</settings>
                    <metatype>Human</metatype><buildmethod>Priority</buildmethod>
                    <createdversion>5.225.0</createdversion><appversion>5.225.0</appversion>
                    <created>True</created><karma>100</karma><nuyen>1000</nuyen>
                    <attributes><attribute><name>EDG</name><base>4</base><karma>0</karma><totalvalue>4</totalvalue></attribute></attributes>
                    <newskills><skills/></newskills><contacts/><expenses/><improvements/>
                    <notes>Retain unrelated data</notes></character>
                    """);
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
                Task Tap(Button button) => ui.BeginAsyncVoid(() => ((IButtonController)button).SendClicked());
                Task? waiting = null;
                try
                {
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                    await page.CompleteInitialNavigationAsync();
                    await ui.DrainDispatchedAsyncVoidAsync();
                    await JoinIssuedPageAsync(Tap(Find<Button>("select-" + service.Target.ToString("N"))));
                    await ui.DrainDispatchedAsyncVoidAsync();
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
                }
                finally
                {
                    release.Set();
                    if (waiting is not null) await JoinIssuedPageAsync(waiting);
                    IssuedPageLifecycle(page, "OnDisappearing");
                    window.Page = null;
                }
            });
            Console.WriteLine("PASS custom dose purchase localized quantity, inline correction, wait feedback and single preview.");
        }
        finally
        {
            CultureInfo.CurrentCulture = priorCulture;
            CultureInfo.CurrentUICulture = priorUiCulture;
        }
    }

    private sealed class DosePurchasePreview(ManualResetEventSlim release) : ICharacterCareerCustomDrugPurchaseService
    {
        internal readonly TaskCompletionSource<CharacterCareerCustomDrugPurchaseRequest> Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly Guid Target = Guid.NewGuid();
        internal int Previews;
        internal int OtherCalls;

        public CharacterCareerCustomDrugPurchaseCatalogResult QueryCatalog(OwnerScope owner, CharacterCareerCustomDrugPurchaseCatalogQuery query)
        {
            string digest = new('a', 64);
            var binding = new CharacterCareerCustomDrugPurchaseBinding(owner.NormalizedValue, query.WorkspaceId,
                query.ExpectedWorkspaceRevision, digest, digest, digest, digest, digest, "profile", digest, digest);
            var row = new CharacterCareerCustomDrugPurchaseCatalogRow(Target, "Saved recipe", "Standard", 2m, true,
                new(CharacterCareerCustomDrugPurchaseQuantityUnit.Dose, 2, 0.01m, 8m, 0.01m, 1m, 10m), [], new(Target, binding));
            return new(CharacterCareerCustomDrugPurchaseOutcome.Available, new(binding, [row]), query.ExpectedWorkspaceRevision, []);
        }

        public CharacterCareerCustomDrugPurchasePreviewResult Preview(OwnerScope owner, CharacterCareerCustomDrugPurchaseRequest request,
            CharacterCareerCustomDrugPurchaseCatalogSelection selection)
        {
            Interlocked.Increment(ref Previews);
            Entered.TrySetResult(request);
            if (!release.Wait(TimeSpan.FromSeconds(20))) throw new TimeoutException("Dose preview was not released.");
            return new(CharacterCareerCustomDrugPurchaseOutcome.Unavailable, Error: CharacterCustomDrugBlockers.InsufficientFunds);
        }

        private CharacterCareerCustomDrugPurchaseResult Unexpected()
        {
            Interlocked.Increment(ref OtherCalls);
            throw new InvalidOperationException("Preview must not dispatch or recover a change.");
        }

        public CharacterCareerCustomDrugPurchaseResult Commit(OwnerScope owner, CharacterCareerCustomDrugPurchaseCommand command,
            CancellationToken cancellationToken = default) => Unexpected();
        public CharacterCareerCustomDrugPurchaseResult Lookup(OwnerScope owner, CharacterWorkspaceId workspaceId,
            Guid operationId, string commandDigest) => Unexpected();
    }
}
