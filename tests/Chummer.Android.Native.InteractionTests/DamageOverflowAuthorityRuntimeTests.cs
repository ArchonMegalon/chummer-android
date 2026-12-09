using System.Reflection;
using System.Xml.Linq;
using Chummer.Android.Native;
using Chummer.Application.Characters;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;
using Chummer.Infrastructure.Workspaces;
using Chummer.Presentation.Overview;
using Microsoft.Maui.Controls;

internal static partial class AfterRunAuthorityHarness
{
    public static async Task RunDamageOverflowAuthorityCasesAsync(string contentRoot, bool ambiguousOnly = false)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            // BOD 4 with no overflow modifiers has nonterminal capacity 4.
            // Missing/zero declarations remain supported; 3 contradicts current
            // authority and 5 is the legacy calculated-values death-marker limit.
            (int? Declaration, int Filled, bool Supported)[] cases = ambiguousOnly
                ? [(3, 2, false)]
                : [(null, 2, true), (0, 2, true), (4, 2, true), (4, 12, true), (3, 2, false), (5, 2, false)];
            foreach (var scenario in cases)
                await RunDamageOverflowAuthorityCaseAsync(contentRoot, ui, scenario.Declaration, scenario.Filled, scenario.Supported);
            Console.WriteLine($"DAMAGE_OVERFLOW_AUTHORITY total={cases.Length} passed={cases.Length} failed=0");
        });
    }

    private static async Task RunDamageOverflowAuthorityCaseAsync(string contentRoot, IssuedPageUiContext ui,
        int? declaration, int filled, bool supported)
    {
        using var account = new ActualAccountFixture();
        var owners = new ControlledLinkedOwner();
        owners.Set(ContactsOwnerA);
        await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners,
            accountService: account.Account, retainedRuleSources: true);
        await runtime.Coordinator.InitializeAsync();
        await AccountStartupTask(runtime.Coordinator).WaitAsync(TimeSpan.FromSeconds(10));
        var xml = XDocument.Parse(JournalAccountCareerRunner(contentRoot));
        xml.Root!.SetElementValue("physicalcmoverflow", declaration);
        xml.Root.SetElementValue("physicalcmfilled", filled);
        await runtime.LoadRunnerAsync(xml.ToString(SaveOptions.DisableFormatting));
        var store = new FileWorkspaceStore(runtime.StateDirectory);
        var original = store.Get(ContactsOwnerA, runtime.Id).Value!;
        Require(store.CreateWorkspaceDocument(ContactsOwnerB, runtime.Id, original.Document).Success
                && store.SaveCheckpoint(ContactsOwnerB, runtime.Id, 1).Success,
            "SETUP: overflow fixture B clone/checkpoint unavailable.");
        var before = ReadJournalAccountRows(runtime);
        var journals = (from owner in new[] { ContactsOwnerA, ContactsOwnerB }
            from track in new[] { WorkspaceConditionMonitorTrack.Physical, WorkspaceConditionMonitorTrack.Stun }
            select new PreferencesSr5PlaytimeDamageJournalBackend(owner, track, runtime.Id)).ToArray();
        if (!supported)
        {
            // Deliberately opaque retained bytes must survive refusal before any
            // journal admission. Valid Applying/Applied histories are covered by
            // the other account-isolation cases; this is never a usable receipt.
            for (int index = 0; index < journals.Length; index++)
                journals[index].Write($"retained-unadmitted-overflow-journal-{index}");
        }
        string[] journalBytes = journals.Select(backend => backend.Read()).ToArray();
        var reservation = new PreferencesSr5CareerMutationOwnerBackend();
        string reservationBefore = reservation.Read();
        var ownerBefore = owners.Capture();

        // Inspect the actual selected Core's display result. A generic projection
        // failure is insufficient: this fixture must fail for this exact reason.
        var display = (CharacterSheetDerivedSection)typeof(CharacterSheetDerivedQuery)
            .GetMethod("ParseConditionDisplay9590", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, [original, runtime.SourceResolver, null])!;
        const string capacityReason = "sheet:saved-overflow-capacity-unavailable:condition/physicalcmoverflow";
        if (supported)
        {
            Require(display.UnavailableReason is null && display.AuthorityDigest is not null,
                "Supported current overflow declaration lost source authority: " + display.UnavailableReason);
            var monitor = CharacterCurrentConditionMonitorQuery.Project(original, runtime.SourceResolver);
            Require(monitor is { PhysicalTrack: 10, PhysicalOverflow: 4, StunTrack: 10, StunFilled: 4,
                    SourceDerivedEditAvailable: true } && monitor.PhysicalFilled == filled,
                "Supported projection replaced cumulative wounds or current capacity.");
        }
        else
        {
            Require(display.UnavailableReason == capacityReason && display.AuthorityDigest is null,
                "Contradictory overflow was refused for the wrong reason: " + display.UnavailableReason);
            bool refused = false;
            try { _ = CharacterCurrentConditionMonitorQuery.Project(original, runtime.SourceResolver); }
            catch (InvalidDataException error) when (error.Message == "Current condition calculation unavailable.")
            { refused = true; }
            Require(refused, "Contradictory overflow was admitted by the current condition projection.");
        }

        await ActivateSavedOwnedRuntimeAsync(runtime, owners, 1);
        // Capture the real admitted owner at entry. A failed subsequent display
        // read may retire that owner from the live display; constructing a new
        // page after retirement would correctly fail its constructor guard.
        var pages = new[] { WorkspaceConditionMonitorTrack.Physical, WorkspaceConditionMonitorTrack.Stun }
            .Select(track => (Track: track, Page: new Sr5PlaytimeDamageWizardPage(runtime.Coordinator, track, runtime.Id,
                Sr5PlaytimeDamageJournalStore.CreateDefault(ContactsOwnerA, track, runtime.Id)))).ToArray();
        await OpenJournalAccountMonitorAsync(runtime);
        Require(supported
                ? runtime.Coordinator.State.ActiveConditionMonitor is { SourceDerivedEditAvailable: true }
                    && runtime.Presenter.State.Error is null
                : runtime.Coordinator.State.ActiveConditionMonitor is null && runtime.Presenter.State.Error is not null,
            "The real owner-bound condition display disagreed with current Core authority.");
        foreach (var (track, page) in pages)
        {
            var root = new ContentPage { Title = "Playtime" };
            var navigation = new NavigationPage(root);
            await navigation.PushAsync(page, animated: false);
            var window = new Window(navigation);
            using var alerts = new IssuedPageAlerts(page, window);
            await alerts.PreflightAsync();
            try
            {
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                ui.AssertHealthy();
                var elements = DamagePickerElements10813(page).ToArray();
                if (supported)
                {
                    var picker = elements.OfType<Picker>().Single();
                    Require(picker.SelectedIndex == (track == WorkspaceConditionMonitorTrack.Physical ? filled : 4)
                            && picker.ItemsSource.Count == (track == WorkspaceConditionMonitorTrack.Physical ? 15 : 11)
                            && elements.OfType<Button>().Any(button => button.IsEnabled
                                && button.AutomationId?.EndsWith("-open-review", StringComparison.Ordinal) == true),
                        "Supported real wizard lost saved wounds, current limits or its review action.");
                }
                else
                {
                    Require(JournalAccountField<Sr5PlaytimeDamageSnapshot>(page, "_snapshot") is null
                            && JournalAccountField<Sr5PlaytimeDamageJournal>(page, "_journal") is null
                            && !elements.OfType<Picker>().Any() && !elements.OfType<Button>().Any(),
                        "Unsupported overflow exposed a snapshot, journal or invalid action.");
                    Require(elements.OfType<Label>().Any(label => label.IsVisible
                            && label.AutomationId?.EndsWith("-unavailable", StringComparison.Ordinal) == true
                            && label.Text.Contains("Playtime", StringComparison.Ordinal)
                            && label.Text.Contains("Windows", StringComparison.Ordinal)
                            && label.Text.Contains("sync", StringComparison.Ordinal)),
                        "Unavailable damage track did not provide visible actionable recovery feedback.");
                }
                Require(alerts.Titles.Count == 0 && !IssuedPageField<NativePageActionGate>(page, "_actionGate").IsClaimed,
                    "Damage appearance hid a failure in an alert or left the action gate claimed.");
                Require(!(bool)typeof(Page).GetMethod("OnBackButtonPressed", BindingFlags.Instance | BindingFlags.NonPublic)!
                        .Invoke(page, null)!, "Damage refusal intercepted Back navigation.");
                IssuedPageLifecycle(page, "OnDisappearing");
                Require(ReferenceEquals(await navigation.PopAsync(animated: false), page)
                        && ReferenceEquals(navigation.CurrentPage, root),
                    "Leaving the damage screen did not return to Playtime.");
            }
            finally
            {
                if (IssuedPageField<int>(page, "_subscribed") != 0) IssuedPageLifecycle(page, "OnDisappearing");
            }
        }
        var after = ReadJournalAccountRows(runtime);
        Require(before.All(pair => after[pair.Key].Complete == pair.Value.Complete)
                && journals.Select(backend => backend.Read()).SequenceEqual(journalBytes)
                && reservationBefore == reservation.Read() && owners.Capture() == ownerBefore
                && owners.ActiveLeases == 0,
            "Overflow display/navigation changed complete account rows, journals, reservation or owner.");
        Require(!account.Account.Snapshot.IsLinked && account.Requests == 0,
            "Offline overflow fixture accessed account transport.");
        Console.WriteLine($"PASS damage overflow authority: root={declaration?.ToString() ?? "missing"} filled={filled} supported={supported} reason={display.UnavailableReason ?? "none"} bothTracks=true back=true bothRowsUnchanged=true allJournalsUnchanged=true reservationUnchanged=true ownerUnchanged=true accountRequests=0");
    }
}
