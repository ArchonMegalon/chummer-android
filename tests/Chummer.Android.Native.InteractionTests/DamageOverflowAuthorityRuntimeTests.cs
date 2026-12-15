using System.Globalization;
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
            CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
            // BOD 4 with no overflow modifiers has nonterminal capacity 4.
            // Missing/zero declarations remain supported; 3 contradicts current
            // authority and 5 is the legacy calculated-values death-marker limit.
            (int? Declaration, int Filled, bool Supported)[] cases = ambiguousOnly
                ? [(3, 2, false)]
                : [(null, 2, true), (0, 2, true), (4, 2, true), (4, 10, true), (4, 12, true), (4, 14, true), (3, 2, false), (5, 2, false)];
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
        string? expectedPhysical = supported ? filled switch
        {
            2 => "Physical: 2/10 · Overflow 0/4",
            10 => "Physical: 10/10 · Overflow 0/4",
            12 => "Physical: 10/10 · Overflow 2/4",
            14 => "Physical: 10/10 · Overflow 4/4",
            _ => throw new InvalidOperationException("Unexpected overflow display fixture.")
        } : null;
        if (supported)
        {
            var injuries = new Sr5AfterRunInjuriesView(runtime.Coordinator, () => true,
                action => action(), _ => Task.CompletedTask);
            await injuries.LoadAsync(default);
            Require(DamagePickerElements10813(injuries).OfType<Label>().Single(label =>
                    label.AutomationId == "sr5-after-run-injuries-physical").Text == expectedPhysical
                && DamagePickerElements10813(injuries).OfType<Label>().Single(label =>
                    label.AutomationId == "sr5-after-run-injuries-stun").Text == "Stun: 4 filled boxes / 10 maximum",
                "Saved injuries did not separate the ordinary Physical monitor and overflow or changed Stun.");
            if (declaration is null) await VerifyDamageOverflowDisplayFallbacksAsync(runtime, injuries);
        }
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
                    string? expected = track == WorkspaceConditionMonitorTrack.Physical
                        ? expectedPhysical
                        : "Saved damage: 4 / 10 boxes";
                    Require(elements.OfType<Label>().Single(label => label.Text == expected).IsVisible,
                        "Damage correction lost the exact saved monitor/overflow summary.");
                    var snapshot = JournalAccountField<Sr5PlaytimeDamageSnapshot>(page, "_snapshot")!;
                    int requested = track == WorkspaceConditionMonitorTrack.Physical ? (filled == 12 ? 2 : 12) : 6;
                    picker.SelectedIndex = requested;
                    DamagePickerRefresh10813(page);
                    Require(DamagePickerControl10813(page, Sr5PlaytimeDamageWizardPage.Token(track)).SelectedIndex == requested
                        && Sr5PlaytimeDamageIntegrity.TryQuote(snapshot, requested, Guid.NewGuid(), out var quote)
                        && quote.FilledAfter == requested
                        && Sr5PlaytimeDamageWizardPage.Detail(quote) == (track == WorkspaceConditionMonitorTrack.Physical
                            ? $"Physical boxes {filled} → {requested} · total maximum 14"
                            : "Stun boxes 4 → 6 · maximum 10"),
                        "Display splitting changed the exact total selection/quote or mislabeled its aggregate limit.");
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

    private static async Task VerifyDamageOverflowDisplayFallbacksAsync(NativeRewardRuntime runtime,
        Sr5AfterRunInjuriesView injuries)
    {
        var frame = runtime.Coordinator.State;
        var monitor = frame.ActiveConditionMonitor!;
        var physical = monitor.Tracks.Single(track => track.Track == WorkspaceConditionMonitorTrack.Physical);
        const string unavailable = "Physical: saved injury track unavailable. No healthy state is assumed.";
        // Exercise admitted display data with absent or unusable split capacities;
        // these frames do not change the runner, rules, snapshot contract or journal.
        (ConditionMonitorTrackState? Track, string Saved, string? Wizard)[] cases =
        [
            (physical with { Filled = 3, Overflow = 0, EditableMaximum = 10 },
                "Physical: 3 filled boxes / 10 maximum", "Saved damage: 3 / 10 boxes"),
            (physical with { TrackMaximum = 0 }, unavailable, "Saved damage: 2 / 14 boxes"),
            (physical with { Overflow = 3 }, "Physical: 2 filled boxes / 14 maximum", "Saved damage: 2 / 14 boxes"),
            (physical with { ActsAsAlternateTrack = true }, unavailable, null),
            (null, unavailable, null)
        ];
        try
        {
            foreach (var scenario in cases)
            {
                var display = monitor with { Tracks = monitor.Tracks
                    .Where(candidate => candidate.Track != WorkspaceConditionMonitorTrack.Physical)
                    .Concat(scenario.Track is { } saved ? new[] { saved } : Array.Empty<ConditionMonitorTrackState>()).ToArray() };
                DamagePickerSetFrame10813(runtime, frame with { ActiveConditionMonitor = display });
                typeof(Sr5AfterRunInjuriesView).GetField("_monitor", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .SetValue(injuries, display);
                injuries.Refresh();
                Require(DamagePickerElements10813(injuries).OfType<Label>().Single(label =>
                        label.AutomationId == "sr5-after-run-injuries-physical").Text == scenario.Saved
                    && DamagePickerElements10813(injuries).OfType<Label>().Single(label =>
                        label.AutomationId == "sr5-after-run-injuries-stun").Text == "Stun: 4 filled boxes / 10 maximum",
                    "Saved injuries invented a split from unavailable capacities or changed an alternate/Stun track.");
                var page = new Sr5PlaytimeDamageWizardPage(runtime.Coordinator,
                    WorkspaceConditionMonitorTrack.Physical, runtime.Id);
                await DamagePickerLoad10813(page);
                var elements = DamagePickerElements10813(page).ToArray();
                Require(scenario.Wizard is { } expected
                    ? elements.OfType<Label>().Single(label => label.Text == expected).IsVisible
                        && elements.OfType<Picker>().Single().SelectedIndex == scenario.Track!.Filled
                    : !elements.OfType<Picker>().Any() && elements.OfType<Label>().Single(label =>
                        label.AutomationId == "sr5-playtime-damage-physical-unavailable").IsVisible,
                    "Damage correction invented normal/overflow capacity from missing or alternate track data.");
            }
        }
        finally
        {
            DamagePickerSetFrame10813(runtime, frame);
            typeof(Sr5AfterRunInjuriesView).GetField("_monitor", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(injuries, monitor);
            injuries.Refresh();
        }
    }
}
