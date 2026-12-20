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
                            Task loading = buttonId is not null
                                ? ui.BeginAsyncVoid(() => ((IButtonController)Find(shop, buttonId)).SendClicked())
                                : ui.BeginAsyncVoid(() => IssuedPageLifecycle(shop, "OnAppearing"));
                            Require(!loading.IsCompleted, "The gear read must wait for workspace activation.");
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
                            Require(Field(shop, "_screen") is null && !(bool)Field(shop, "_busy")!,
                                "Leaving must discard the waiting screen and release its controls.");
                        }
                        finally { activation.Release(); }
                        await ui.DrainDispatchedAsyncVoidAsync();
                        await navigation.PushAsync(shop);
                        await Appear(shop);
                        await Click(back);
                        Require(ReferenceEquals(navigation.CurrentPage, shop) && Find(shop, "sr5-career-gear-reload").IsEnabled,
                            "A detached Back button cannot leave or disable the next appearance.");
                    }
                    if (!linked)
                    {
                        await CancelReadWait(null);
                        await CancelReadWait("sr5-career-gear-reload");
                    }
                    else await Appear(shop);
                    var screen = (CareerGearPurchaseScreen)Field(shop, "_screen")!;
                    Require(screen.Entry == originalEntry && screen.CatalogResult?.Catalog is not null,
                        "The real catalog must bind the original saved owner, runner and revision.");
                    if (!linked)
                    {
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
