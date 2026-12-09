using System.Globalization;
using System.Reflection;
using Chummer.Android.Native;
using Chummer.Contracts.Workspaces;
using Chummer.Infrastructure.Workspaces;
using Chummer.Presentation.Overview;
using Microsoft.Maui.Controls;

internal static partial class AfterRunAuthorityHarness
{
    public static async Task RunDamagePickerRefresh10813Async(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            // Use the real, isolated offline account service. The strict page
            // proxy deliberately rejects Snapshot reads in normal activation.
            using var account = new ActualAccountFixture();
            var owners = new ControlledLinkedOwner();
            owners.Set(ContactsOwnerA);
            await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners,
                accountService: account.Account, retainedRuleSources: true);
            await runtime.Coordinator.InitializeAsync();
            await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
            await SeedJournalAccountRuntimeAsync(runtime, owners, contentRoot);
            var state = runtime.Coordinator.State;
            var originalRows = ReadJournalAccountRows(runtime);
            Console.WriteLine("DAMAGE_PICKER_SETUP " + System.Text.Json.JsonSerializer.Serialize(new
            {
                workspace = state.WorkspaceId == runtime.Id,
                active = state.Session.ActiveWorkspaceId == runtime.Id,
                displayOwner = state.DisplayOwnerContext == owners.Capture(),
                sessionOwner = state.Session.OwnerContext == owners.Capture(),
                shellOwner = runtime.Shell.State.OwnerContext == owners.Capture(),
                state.ContentRevision, state.SavedRevision,
                editable = state.ActiveConditionMonitor?.CareerEditable,
                offline = !account.Account.Snapshot.IsLinked && account.Requests == 0
            }));
            var original = new FileWorkspaceStore(runtime.StateDirectory).Get(ContactsOwnerA, runtime.Id).Value!;
            var store = JournalAccountStore(ContactsOwnerA, runtime.Id);
            var page = new Sr5PlaytimeDamageWizardPage(runtime.Coordinator,
                WorkspaceConditionMonitorTrack.Physical, runtime.Id, store);

            await DamagePickerLoad10813(page);
            var picker = DamagePickerControl10813(page, "physical");
            Require(picker.SelectedIndex == 2, "SETUP: expected two saved physical boxes.");
            picker.SelectedIndex = 7;
            DamagePickerRefresh10813(page);
            var refreshed = DamagePickerControl10813(page, "physical");
            Require(refreshed.SelectedIndex == 7,
                "REGRESSION: ordinary Refresh lost unsaved physical box selection (7 -> "
                + refreshed.SelectedIndex + ").");
            Require(!ReferenceEquals(picker, refreshed), "SETUP: production control was not reconstructed.");
            picker.SelectedIndex = 9;
            DamagePickerRefresh10813(page);
            Require(DamagePickerControl10813(page, "physical").SelectedIndex == 7,
                "A removed picker's delayed callback changed the live selection.");
            await DamagePickerLoad10813(page);
            Require(DamagePickerControl10813(page, "physical").SelectedIndex == 7,
                "Same-context appearance/loading refresh lost the draft.");
            Require(refreshed.MinimumHeightRequest >= 48 && refreshed.MinimumWidthRequest >= 48,
                "The real damage picker is smaller than a 48dp accessible target.");
            Require(!string.IsNullOrWhiteSpace(SemanticProperties.GetDescription(refreshed)),
                "The real damage picker has no accessible label.");
            RequireSameRewardDocument(original,
                new FileWorkspaceStore(runtime.StateDirectory).Get(ContactsOwnerA, runtime.Id).Value!);
            Require(!store.TryRead(out var untouched, out var emptyBlocker) && untouched is null
                    && string.IsNullOrEmpty(emptyBlocker),
                "Selecting/refreshing boxes unexpectedly wrote a damage journal.");
            Console.WriteLine("PASS actual physical picker: same-context Refresh/loading retains 7; detached callbacks ignored; 48dp label; no save/journal.");

            // A fresh ordinary page for the other immutable track must use its own saved count.
            var stun = new Sr5PlaytimeDamageWizardPage(runtime.Coordinator,
                WorkspaceConditionMonitorTrack.Stun, runtime.Id,
                Sr5PlaytimeDamageJournalStore.CreateDefault(ContactsOwnerA,
                    WorkspaceConditionMonitorTrack.Stun, runtime.Id));
            await DamagePickerLoad10813(stun);
            var stunPicker = DamagePickerControl10813(stun, "stun");
            Require(stunPicker.SelectedIndex == 4, "Physical draft leaked to Stun.");
            stunPicker.SelectedIndex = 6;
            DamagePickerRefresh10813(stun);
            Require(DamagePickerControl10813(stun, "stun").SelectedIndex == 6
                    && DamagePickerControl10813(page, "physical").SelectedIndex == 7,
                "Track-local selections were lost or mixed.");

            // Change the real presenter's exposed frame, then use the ordinary load/refresh path.
            DamagePickerSetFrame10813(runtime, DamagePickerFrameRevision10813(state, 2, 2));
            await DamagePickerLoad10813(page);
            Require(DamagePickerControl10813(page, "physical").SelectedIndex == 2,
                "A new saved revision inherited the previous revision's draft.");
            DamagePickerControl10813(page, "physical").SelectedIndex = 8;
            DamagePickerSetFrame10813(runtime, state with { WorkspaceId = new CharacterWorkspaceId("different-runner-10813") });
            DamagePickerRefresh10813(page);
            Require(!DamagePickerElements10813(page).OfType<Picker>().Any()
                    && DamagePickerElements10813(page).OfType<Label>().Any(label =>
                        label.AutomationId == "sr5-playtime-damage-physical-unavailable"),
                "Refreshing after switching runners must hide the previous track immediately.");
            await DamagePickerLoad10813(page);
            Require(!DamagePickerElements10813(page).OfType<Picker>().Any(),
                "A different workspace exposes the original runner's picker.");
            DamagePickerSetFrame10813(runtime, state);
            await DamagePickerLoad10813(page);
            Require(DamagePickerControl10813(page, "physical").SelectedIndex == 2,
                "Returning from a different workspace resurrected a discarded draft.");

            DamagePickerControl10813(page, "physical").SelectedIndex = 8;
            DamagePickerSetFrame10813(runtime, DamagePickerFrameRevision10813(state, 2, 1));
            await DamagePickerLoad10813(page);
            DamagePickerSetFrame10813(runtime, state);
            await DamagePickerLoad10813(page);
            Require(DamagePickerControl10813(page, "physical").SelectedIndex == 2,
                "An unavailable/dirty snapshot retained a draft for later adoption.");
            Console.WriteLine("PASS actual production refresh: track isolation and reset after revision/workspace/unavailable snapshot changes.");

            DamagePickerControl10813(page, "physical").SelectedIndex = 7;
            owners.Set(ContactsOwnerB);
            await DamagePickerLoad10813(page);
            Require(!DamagePickerElements10813(page).OfType<Picker>().Any(),
                "An old page exposed its draft under a different owner.");
            owners.Set(ContactsOwnerA);
            await HydrateJournalAccountRuntimeAsync(runtime, owners, 1);
            await DamagePickerLoad10813(page);
            Require(!DamagePickerElements10813(page).OfType<Picker>().Any(),
                "An old page survived a changed owner epoch (A -> B -> A).");
            var fresh = new Sr5PlaytimeDamageWizardPage(runtime.Coordinator,
                WorkspaceConditionMonitorTrack.Physical, runtime.Id, store);
            await DamagePickerLoad10813(fresh);
            Require(DamagePickerControl10813(fresh, "physical").SelectedIndex == 2,
                "A new original-owner page adopted the old epoch's draft.");
            Console.WriteLine("PASS original owner/epoch fencing: B and A-B-A cannot reuse the old page; fresh page starts saved.");

            var snapshot = Sr5PlaytimeDamageWizardPage.ProjectForOriginalOwner(
                runtime.Coordinator, owners.Capture(), runtime.Id, WorkspaceConditionMonitorTrack.Physical)!;
            Require(Sr5PlaytimeDamageIntegrity.TryQuote(snapshot, 7, Guid.NewGuid(), out var quote)
                    && store.TryWriteReview(quote, Guid.NewGuid(), out var review, out _),
                "SETUP: damage review unavailable.");
            store.TryRead(out var reviewed, out _);
            var reviewPage = new Sr5PlaytimeDamageReviewPage(runtime.Coordinator, store, reviewed!);
            DamagePickerRefresh10813(reviewPage);
            var labels = DamagePickerElements10813(reviewPage).OfType<Label>().ToArray();
            Require(labels.Any(l => l.Text == Sr5PlaytimeDamageWizardPage.Detail(quote)),
                "Review no longer shows the user-relevant before/after box change.");
            Require(labels.Any(l => l.AutomationId == "sr5-playtime-damage-review-identity"),
                "Review identity automation anchor was removed.");
            foreach (var p in new ContentPage[] { fresh, reviewPage })
            {
                var copy = string.Join("\n", DamagePickerElements10813(p).OfType<Label>().Select(l => l.Text));
                Require(!copy.Contains(runtime.Id.Value, StringComparison.Ordinal)
                        && !copy.Contains("durable", StringComparison.OrdinalIgnoreCase)
                        && !copy.Contains("Playtime leaf", StringComparison.OrdinalIgnoreCase)
                        && !copy.Contains("Digest-bound", StringComparison.OrdinalIgnoreCase)
                        && !copy.Contains(quote.ActionId.ToString(), StringComparison.OrdinalIgnoreCase),
                    "Initial/review screen still exposes implementation details.");
            }
            Console.WriteLine("PASS initial/review copy: before/after preserved, automation identity retained, implementation prose removed.");
            owners.Set(ContactsOwnerB);
            DamagePickerRefresh10813(fresh);
            DamagePickerRefresh10813(reviewPage);
            Require(!DamagePickerElements10813(fresh).OfType<Picker>().Any()
                    && !DamagePickerElements10813(reviewPage).OfType<Label>().Any(label =>
                        label.Text == Sr5PlaytimeDamageWizardPage.Detail(quote))
                    && DamagePickerElements10813(reviewPage).OfType<Label>().Any(label =>
                        label.AutomationId == "sr5-playtime-damage-review-stale")
                    && !DamagePickerElements10813(reviewPage).OfType<Button>().Single(button =>
                        button.AutomationId == "sr5-playtime-damage-physical-confirm").IsEnabled,
                "An account switch must clear the previous runner's picker and quoted box counts.");
            Require(store.TryRead(out var retained, out _) && retained == reviewed,
                "Refreshing the display changed the saved review.");
            var finalRows = ReadJournalAccountRows(runtime);
            Require(originalRows.All(pair => finalRows[pair.Key].Complete == pair.Value.Complete),
                "Refreshing or changing owner/epoch changed a retained account row.");
            Require(!account.Account.Snapshot.IsLinked && account.Requests == 0,
                "The synthetic offline runner unexpectedly contacted account transport.");
            Console.WriteLine("PASS changing runner or account clears the previous damage display and preserves the review.");
        });
        ui.AssertHealthy();
    }

    private static Task DamagePickerLoad10813(Sr5PlaytimeDamageWizardPage page)
        => DamageJournalLoadAsync(page);

    private static void DamagePickerRefresh10813(ContentPage page)
        => page.GetType().GetMethod("Refresh", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, null);

    private static void DamagePickerSetFrame10813(NativeRewardRuntime runtime, CharacterOverviewState frame)
        => typeof(CharacterOverviewPresenter).GetProperty("State")!.SetValue(runtime.Presenter, frame);

    private static CharacterOverviewState DamagePickerFrameRevision10813(
        CharacterOverviewState frame, long content, long saved)
        => frame with
        {
            Session = frame.Session with
            {
                OpenWorkspaces = frame.Session.OpenWorkspaces.Select(w => w.Id == frame.WorkspaceId
                    ? w with { ContentRevision = content, SavedRevision = saved }
                    : w).ToArray()
            }
        };

    private static Picker DamagePickerControl10813(ContentPage page, string track)
        => DamagePickerElements10813(page).OfType<Picker>()
            .Single(p => p.AutomationId == $"sr5-playtime-damage-{track}-filled");

    private static IEnumerable<Element> DamagePickerElements10813(Element root)
    {
        yield return root;
        if (root is Microsoft.Maui.IVisualTreeElement tree)
            foreach (var child in tree.GetVisualChildren().OfType<Element>())
                foreach (var element in DamagePickerElements10813(child)) yield return element;
    }
}
