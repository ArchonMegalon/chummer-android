using System.Globalization;
using System.Reflection;
using System.Xml.Linq;
using Chummer.Android.Native;
using Chummer.Application.Characters;
using Chummer.Contracts.Characters;
using Chummer.Infrastructure.Workspaces;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;

internal static partial class AfterRunAuthorityHarness
{
    public static async Task RunBeforeRunGearCopiesAsync(string contentRoot, string? gearSourceXml = null)
    {
        var originalCulture = CultureInfo.CurrentUICulture;
        try
        {
            // Sr5CareerFlowStrings.Format selects presentation copy from the UI
            // culture, independently of Core-projected item names.
            foreach (var (culture, firstCopy, secondCopy) in new[]
            {
                ("en-US", "Medkit Supplies · Copy 1 of 2", "Medkit Supplies · Copy 2 of 2"),
                ("de-DE", "Medkit Supplies · Exemplar 1 von 2", "Medkit Supplies · Exemplar 2 von 2"),
                ("es-ES", "Medkit Supplies · Copia 1 de 2", "Medkit Supplies · Copia 2 de 2")
            })
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
                foreach (bool reconstruct in new[] { false, true })
                    await RunBeforeRunGearCopiesForCultureAsync(contentRoot, gearSourceXml, culture, firstCopy, secondCopy, reconstruct);
            }
        }
        finally { CultureInfo.CurrentUICulture = originalCulture; }
    }

    private static async Task RunBeforeRunGearCopiesForCultureAsync(
        string contentRoot, string? gearSourceXml, string culture, string firstCopy, string secondCopy, bool reconstruct)
    {
        const string firstId = "1b446ed5-a640-b523-aa8d-8eb276a0dca2";
        const string secondId = "5f0a3e02-888a-1568-f2fe-dacaaeec7dd6";
        XElement Gear(string id, string name, int qty = 1) => XElement.Parse($"""
            <gear><guid>{id}</guid><sourceid>c49a893a-d445-4aac-bec0-c8501cba4c2c</sourceid>
            <name>{name}</name><source>SR5</source><page>449</page><category>Survival Gear</category>
            <rating>0</rating><qty>{qty}</qty><equipped>True</equipped><extra/>
            <location>{(id == secondId ? "Locker" : "Go bag")}</location><notes>Preserve amended gear details</notes></gear>
            """);
        // Reuse the isolated rules fixture; optional source data supplies the exact
        // owned gear records without importing an unrelated runner's rule custody.
        var xml = XElement.Parse(LoadoutRunnerXml10819);
        if (gearSourceXml is not null)
            xml.Element("gears")!.ReplaceWith(XElement.Parse(gearSourceXml).Element("gears")!);
        var gears = xml.Element("gears")!;
        if (gearSourceXml is null) gears.Add(Gear(firstId, "Medkit Supplies", 3), Gear(secondId, "Medkit Supplies", reconstruct ? 3 : 7));
        gears.Add(Gear("f2450b1c-1678-4f71-8a4c-a0f6ea7c4cba", "Flashlight"));
        // A different quantity distinguishes two stacks by itself. Equal stacks
        // still need localized copy numbers ordered by their saved identities.
        string ExpectedStack(string id)
        {
            var item = gears.Elements("gear").Single(g => g.Element("guid")?.Value == id);
            return item.Element("qty")?.Value switch
            {
                null or "1" => "Medkit Supplies",
                "3" => "Medkit Supplies (×3)",
                "7" => "Medkit Supplies (×7)",
                _ => throw new InvalidOperationException("Unrecognized gear-copy fixture quantity.")
            };
        }
        var firstStack = ExpectedStack(firstId);
        var secondStack = ExpectedStack(secondId);
        firstCopy = firstStack == secondStack ? firstCopy.Replace("Medkit Supplies", firstStack, StringComparison.Ordinal) : firstStack;
        secondCopy = firstStack == secondStack ? secondCopy.Replace("Medkit Supplies", secondStack, StringComparison.Ordinal) : secondStack;
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            using var service = new LoadoutGear10819();
            await using var runtime = new NativeRewardRuntime(contentRoot, beforeRunGearService: service, retainedRuleSources: true);
            service.Inner = runtime.Services.GetRequiredService<ICharacterCareerGearEquipmentService>();
            await runtime.Coordinator.InitializeAsync();
            await runtime.LoadRunnerAsync(xml.ToString(SaveOptions.DisableFormatting));
            await runtime.Coordinator.SwitchWorkspaceAsync(runtime.Coordinator.State.OpenWorkspaces.Single(x => x.Id == runtime.Id));
            var (page, navigation, parent) = await LoadoutPage10819(runtime, ui, ownedGear: true);
            try
            {
                Picker Picker() => IssuedElements(page).OfType<Picker>().Single(p => p.AutomationId == "gear1946-chooser");
                object[] Options() => Picker().ItemsSource!.Cast<object>().ToArray();
                string Label(object option) => (string)option.GetType().GetProperty("Label")!.GetValue(option)!;
                CharacterGearEquipmentState Node(object option) => (CharacterGearEquipmentState)option.GetType().GetProperty("Node")!.GetValue(option)!;
                Button Button(string suffix) => IssuedElements(page).OfType<Button>().Single(b => b.AutomationId == "gear1946-" + suffix);
                string Review() => IssuedElements(page).OfType<Label>().Single(l => l.Text?.Contains("Equipped:") == true).Text;
                var before = new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!;
                Require(Options().Select(Label).SequenceEqual(new[] { firstCopy, secondCopy, "Flashlight" }),
                    culture + ": show the exact stack count and number only identical labels.");
                Require(Picker().FontAutoScalingEnabled && Picker().MinimumHeightRequest >= 48, "Copy picker must support large text and touch targets.");
                var firstIdentity = Node(Options()[0]).Identity;
                await AssertBeforeRunGearInitialSelectionAsync(page, runtime, service);
                var located = Options().Take(2).Select((option, index) => Node(option) with
                { DisplayPath = (index == 0 ? "Go bag > " : "Locker > ") + Node(option).DisplayPath }).ToArray();
                var described = ((System.Collections.IEnumerable)typeof(Sr5BeforeRunGearPage)
                    .GetMethod("CreateOptions", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, [located])!).Cast<object>();
                Require(described.Select(Label).SequenceEqual(new[] { "Go bag > " + firstStack, "Locker > " + secondStack }),
                    "Existing descriptive paths must remain intact and need no copy suffix when they distinguish the items.");
                Picker().SelectedIndex = Array.FindIndex(Options(), o => Label(o) == firstCopy);
                await ClickLoadout10819(ui, Button("review-no"));
                Require(Review().StartsWith(firstCopy + "\nEquipped: Yes → No", StringComparison.Ordinal), culture + ": confirmation must also name the first localized copy.");
                await ClickLoadout10819(ui, Button("cancel-review"));
                Require(service.Commits == 0 && service.LastCommand is null, "Canceling the first copy must not dispatch a write.");
                RequireSameRewardDocument(before, new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!);
                Picker().SelectedIndex = Array.FindIndex(Options(), o => Label(o) == secondCopy);
                Require(Node(Options()[Picker().SelectedIndex]).Identity.GearPath.Last() == Guid.Parse(secondId), "Visible copy 2 must bind to the purchased instance.");
                await ClickLoadout10819(ui, Button("review-no"));
                Require(Review().StartsWith(secondCopy + "\nEquipped: Yes → No", StringComparison.Ordinal), culture + ": confirmation must name the same localized visible copy.");
                Button cancelledConfirm = Button("confirm");
                Require(service.Commits == 0 && service.LastCommand is null, "Review must not dispatch a write.");
                RequireSameRewardDocument(before, new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!);
                await ClickLoadout10819(ui, Button("cancel-review"));
                Require(service.Commits == 0 && service.LastCommand is null, "Cancel must not dispatch a write.");
                RequireSameRewardDocument(before, new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!);
                IssuedPageLifecycle(page, "OnDisappearing");
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                await ClickLoadout10819(ui, cancelledConfirm);
                Require(service.Commits == 0 && !IssuedElements(page).OfType<Button>().Any(b => b.AutomationId == "gear1946-confirm")
                    && Node(Options()[Picker().SelectedIndex]).Identity.GearPath.Last() == Guid.Parse(secondId),
                    "Reopening a canceled review must retain selection without restoring or dispatching its staged change.");

                service.FailNextRead = true;
                await (Task)typeof(Sr5BeforeRunGearPage).GetMethod("ReloadSameSelectionAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, null)!;
                Require(IssuedElements(page).OfType<Label>().Any(l => l.Text == Sr5CareerFlowStrings.Text("Gear could not be loaded. Try again.")),
                    culture + ": failed refresh must offer actionable feedback.");
                service.ReverseNodes = true;
                await ClickLoadout10819(ui, Button("refresh"));
                Require(service.Commits == 0 && Label(Options()[Picker().SelectedIndex]) == secondCopy
                    && Node(Options()[Picker().SelectedIndex]).Identity.GearPath.Last() == Guid.Parse(secondId),
                    "Retry after an unavailable read must preserve the chosen copy without dispatching a change.");
                await ClickLoadout10819(ui, Button("review-no"));
                Require(Review().StartsWith(secondCopy + "\nEquipped: Yes → No", StringComparison.Ordinal), culture + ": the fresh confirmation must retain the localized copy name.");
                service.ReverseNodes = true;
                Button oldConfirm = Button("confirm");
                service.HideLookup = true;
                service.LoseCommitReply = true;
                await ClickLoadout10819(ui, oldConfirm);
                Require(service.Commits == 1 && service.LastCommand!.Before!.Identity.GearPath.Last() == Guid.Parse(secondId), "Actual confirmation must save the reviewed identity exactly once.");
                Require(service.LastResult?.Outcome == CharacterCareerGearEquipmentOutcome.Recorded,
                    "SETUP: lose the reply after Core saves the selected duplicate.");
                var uncertain = new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!;
                await ClickLoadout10819(ui, Button("check-original"));
                Require(IssuedElements(page).OfType<Label>().Any(l => l.Text == Sr5CareerFlowStrings.Text(
                    "The previous result is still unknown. Check again before making another change.")),
                    culture + ": an unavailable lookup must give actionable check-again feedback.");
                IssuedPageLifecycle(page, "OnDisappearing");
                if (reconstruct)
                {
                    // A fresh route has no previous picker or catalog; the
                    // retained original command still identifies the saved copy,
                    // ahead of a conflicting earlier saved-identity hint.
                    var pending = await runtime.Coordinator.PrepareBeforeRunGearAsync();
                    page = new Sr5BeforeRunGearPage(runtime.Coordinator, pending with { LastSavedEquipment = firstIdentity });
                    navigation = new NavigationPage(page);
                }
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                await ClickLoadout10819(ui, oldConfirm);
                Require(service.Commits == 1, "Returning or a retained confirm must never replay the uncertain operation.");
                service.HideLookup = false;
                await ClickLoadout10819(ui, Button("check-original"));
                Require(Picker().SelectedIndex >= 0 && Label(Options()[Picker().SelectedIndex]) == secondCopy
                    && Node(Options()[Picker().SelectedIndex]).Identity.GearPath.Last() == Guid.Parse(secondId)
                    && !Node(Options()[Picker().SelectedIndex]).Equipped,
                    culture + ": read-only recovery after reopening must retain the selected duplicate identity, even with reordered Core nodes.");
                Require(service.Commits == 1, "Checking the original must not dispatch another write.");
                if (reconstruct)
                {
                    // Recreate the file journal and UI after resolution without using
                    // the success message. No page state or dispatch permit survives.
                    IssuedPageLifecycle(page, "OnDisappearing");
                    var fresh = await runtime.Coordinator.PrepareBeforeRunGearAsync();
                    Require(fresh is { Retained: null, Blocker: null, Catalog: not null, LastSavedEquipment: not null }
                        && fresh.LastSavedEquipment.GearPath.Last() == Guid.Parse(secondId),
                        "The settled change must remain visible without pending custody.");
                    var catalog = fresh.Catalog!;
                    var reopened = Sr5BeforeRunGearJournal.CreateDefault(runtime.StateDirectory, service);
                    Require(reopened.TryInspect(fresh.Owner, runtime.Id, out var pending, out var receipt, out _)
                        && pending is null && receipt is not null
                        && receipt.ReceiptDigest == service.LastResult!.Receipt!.ReceiptDigest
                        && Sr5BeforeRunGearFrame.MatchSavedEquipment(catalog, receipt)?.GearPath.Last() == Guid.Parse(secondId),
                        "A new file journal must expose the same saved copy without reacquiring a mutation.");
                    Require(Sr5BeforeRunGearFrame.MatchSavedEquipment(catalog with { Nodes = [] }, receipt) is null,
                        "A missing item must suppress the saved status.");
                    var otherWorkspace = new Chummer.Contracts.Workspaces.CharacterWorkspaceId(Guid.NewGuid().ToString("N"));
                    Require(reopened.TryInspect(fresh.Owner, otherWorkspace, out var otherPending, out var otherResult, out _)
                        && otherPending is null && otherResult is null, "Another runner must not inherit saved equipment feedback.");
                    foreach (var other in new[] {
                        catalog.Binding with { OwnerId = "another-owner" },
                        catalog.Binding with { TrustedLocalOwner = !catalog.Binding.TrustedLocalOwner },
                        catalog.Binding with { WorkspaceId = otherWorkspace },
                        catalog.Binding with { ContentRevision = catalog.Binding.ContentRevision + 1,
                            SavedRevision = catalog.Binding.SavedRevision + 1 },
                        catalog.Binding with { SlotGeneration = "another-slot" },
                        catalog.Binding with { IncarnationId = "another-incarnation" } })
                        Require(Sr5BeforeRunGearFrame.MatchSavedEquipment(catalog with { Binding = other }, receipt) is null,
                            "Prior equipment feedback must not cross accounts, runners, slots or revisions.");
                    // Before Run navigates with a shell frame. The appearance
                    // read must select the saved identity, even with no previous picker.
                    page = new Sr5BeforeRunGearPage(runtime.Coordinator,
                        fresh with { Catalog = null, LastSavedEquipment = null });
                    navigation = new NavigationPage(page);
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                    string expected = culture switch
                    {
                        "de-DE" => "Gespeichert · Nicht ausgerüstet",
                        "es-ES" => "Guardado · Sin equipar",
                        _ => "Saved · Unequipped"
                    };
                    Require(Picker().SelectedIndex >= 0 && Label(Options()[Picker().SelectedIndex]) == secondCopy
                        && IssuedElements(page).OfType<Label>().Single(l => l.AutomationId == "gear1946-saved-result").Text == expected
                        && !IssuedElements(page).OfType<Button>().Any(b => b.AutomationId == "gear1946-check-original")
                        && service.Commits == 1, "A new page must show the exact saved copy and status without another action.");
                }
                RequireSameRewardDocument(uncertain, new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!);
                var after = new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!;
                var savedXml = XElement.Parse(after.Document.Content);
                var changed = savedXml.Element("gears")!.Elements("gear").Single(g => g.Element("guid")?.Value == secondId);
                Require(changed.Element("equipped")?.Value == "False", "Selected instance must be saved unequipped.");
                changed.Element("equipped")!.Value = "True";
                Require(XNode.DeepEquals(xml, savedXml), "Only the selected equipped field may change; the complete isolated character must survive.");
                service.ReverseNodes = false;
                await (Task)typeof(Sr5BeforeRunGearPage).GetMethod("ReloadSameSelectionAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, null)!;
                Require(Label(Options()[Picker().SelectedIndex]) == secondCopy
                    && Node(Options()[Picker().SelectedIndex]).Identity.GearPath.Last() == Guid.Parse(secondId), "Explicit refresh must retain the selected copy when ordering changes again.");
                Picker().SelectedIndex = Array.FindIndex(Options(), o => Label(o) == "Flashlight");
                Require(!IssuedElements(page).Any(e => e.AutomationId == "gear1946-saved-result"),
                    "Changing selection must not attribute the result to the next item.");
                await ClickLoadout10819(ui, Button("review-no"));
                Require(Review().StartsWith("Flashlight\nEquipped:", StringComparison.Ordinal), "A unique name must remain unchanged in confirmation too.");
                await ClickLoadout10819(ui, Button("cancel-review"));
                Require(service.Commits == 1, "Refresh and canceling a unique item review must leave exactly one intended write.");
                RequireSameRewardDocument(after, new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!);

                Console.WriteLine($"PASS copies {culture}, reconstruct={reconstruct}: cancel unchanged; one Core save; unknown-result check and reopen retain the selected copy; reordered refresh and complete amended gear preserved.");
            }
            finally
            {
                IssuedPageLifecycle(page, "OnDisappearing");
                GC.KeepAlive(navigation);
                GC.KeepAlive(parent);
            }
        });
    }

    private static async Task AssertBeforeRunGearInitialSelectionAsync(
        NativePageBase page, NativeRewardRuntime runtime, LoadoutGear10819 service)
    {
        var frameField = typeof(Sr5BeforeRunGearPage).GetField("_frame", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var refresh = typeof(Sr5BeforeRunGearPage).GetMethod("Refresh", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var frame = (Sr5BeforeRunGearFrame)frameField.GetValue(page)!;
        var catalog = frame.Catalog!;
        Picker PickerOn(NativePageBase target) => IssuedElements(target).OfType<Picker>().Single(p => p.AutomationId == "gear1946-chooser");
        CharacterGearEquipmentState Selected(NativePageBase target)
        {
            var picker = PickerOn(target);
            object option = picker.ItemsSource!.Cast<object>().ElementAt(picker.SelectedIndex);
            return (CharacterGearEquipmentState)option.GetType().GetProperty("Node")!.GetValue(option)!;
        }
        void Render(CharacterCareerGearEquipmentCatalog next)
        {
            frameField.SetValue(page, frame with { Catalog = next });
            refresh.Invoke(page, null);
        }

        var firstPicker = PickerOn(page);
        var first = Selected(page).Identity;
        Require(CharacterGearEquipmentRules.IdentityEquals(first, catalog.Nodes[0].Identity),
            "SETUP: the first owned item must be displayed before any picker event or review.");
        var reordered = catalog with { Nodes = catalog.Nodes.Reverse().ToArray() };
        Render(reordered);
        Require(CharacterGearEquipmentRules.IdentityEquals(first, Selected(page).Identity),
            "An initially displayed item must follow its identity when a rebuilt catalog changes order before manual selection.");
        firstPicker.SelectedIndex = 1;
        Require(CharacterGearEquipmentRules.IdentityEquals(first, Selected(page).Identity),
            "A detached picker event must not replace the identity displayed by the rebuilt picker.");

        var beforeRemoval = PickerOn(page);
        Render(reordered with { Nodes = reordered.Nodes.Where(node => !CharacterGearEquipmentRules.IdentityEquals(first, node.Identity)).ToArray() });
        Require(PickerOn(page).SelectedIndex == -1
            && !IssuedElements(page).Any(e => e.AutomationId is "gear1946-review-yes" or "gear1946-review-no"),
            "Removing the initially displayed item must require a new selection instead of reviewing slot zero.");
        beforeRemoval.SelectedIndex = 0;
        Require(PickerOn(page).SelectedIndex == -1,
            "A stale rebuilt picker must not select a replacement after the displayed item is removed.");
        Render(reordered);
        Require(CharacterGearEquipmentRules.IdentityEquals(first, Selected(page).Identity),
            "The displayed identity must survive a missing catalog entry and be restored when that item returns.");

        Render(catalog);
        service.ReverseNodes = true;
        try
        {
            await (Task)typeof(Sr5BeforeRunGearPage).GetMethod("ReloadSameSelectionAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, null)!;
            Require(CharacterGearEquipmentRules.IdentityEquals(first, Selected(page).Identity),
                "A service refresh must retain the initially displayed identity without a picker event or review.");
        }
        finally { service.ReverseNodes = false; }
        Render(catalog);

        var savedPage = new Sr5BeforeRunGearPage(runtime.Coordinator, frame with { LastSavedEquipment = catalog.Nodes[1].Identity });
        refresh.Invoke(savedPage, null);
        Require(CharacterGearEquipmentRules.IdentityEquals(catalog.Nodes[1].Identity, Selected(savedPage).Identity),
            "A saved identity must take precedence over the default first row on its initial render.");
        Require(service.Commits == 0 && service.Previews == 0,
            "Initial selection, stale picker events and reordered refresh must not review or save equipment.");
    }
}
