using System.Globalization;
using System.Xml.Linq;
using Chummer.Android.Native;
using Chummer.Application.Characters;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;
using Chummer.Infrastructure.Workspaces;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;

internal static class BeforeRunGearRecoveryTests
{
    internal static void Run()
    {
        var originalCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
            var workspace = new CharacterWorkspaceId("gear-recovery");
            Guid id = Guid.NewGuid();
            var identity = new CharacterGearEquipmentIdentity([id]);
            var request = new CharacterCareerGearEquipmentRequest(workspace, id, identity, "revision", true);
            var binding = new CharacterCareerGearEquipmentBinding("owner", true, workspace, 1, 1,
                "source", "aux", "environment", "runtime", "original", "slot");
            var command = new CharacterCareerGearEquipmentCommand(request, binding, null);
            var incoming = new CharacterOwnedWeaponSwapWeapon(id, "LMG {2}", "", "", null);
            var outgoing = new CharacterOwnedWeaponSwapWeapon(Guid.NewGuid(), "SMG", "", "", null);
            var mount = new CharacterOwnedWeaponSwapMount(id, id, "Roof", "", 1, [], [], [outgoing], null);
            var swap = new CharacterOwnedWeaponSwapPlan(new(id, id, outgoing.Id, incoming.Id), mount, outgoing, incoming);
            Expect(command with { WeaponSwap = swap }, "Weapon swap on Roof: SMG → LMG {2}", "Check weapon swap");

            var drone = new CharacterDroneAutosoftDrone(id, id, "Lynx", "", [], null);
            var copy = new CharacterDroneAutosoftCopy(id, id, "Targeting", "AK-97", 3, "", null);
            Expect(command with { Autosoft = new(new(id, id), drone, copy) },
                "Autosoft change: Lynx · Targeting", "Check autosoft change");

            var preset = new CharacterCareerLoadoutPlan(new(CharacterCareerLoadoutAction.Save, id, "Run"), [], [], []);
            Expect(command with { Loadout = preset }, "Was the preset saved?", "Check preset save");
            var armor = preset with { Selection = new(CharacterCareerLoadoutAction.ArmorEquipment, id) };
            Expect(command with { Loadout = armor }, "Was the armor change saved?", "Check armor change");

            var gear = new CharacterGearEquipmentState(identity, "Medkit", CharacterGearEquipmentPhase.Career,
                false, true, new(0, 0), "revision");
            Expect(command with { Before = gear }, "Was Medkit equipped?", "Check equipment change");
            Expect(command with { Before = gear, Request = request with { Equipped = false } },
                "Was Medkit unequipped?", "Check equipment change");
            Expect(command, "Was the equipment change saved?", "Check equipment change");
            Console.WriteLine("Passed 7 saved equipment descriptions and their read-only action labels.");
            AfterRunAuthorityHarness.RunBeforeRunGearColdRecoveryAsync().GetAwaiter().GetResult();
        }
        finally { CultureInfo.CurrentUICulture = originalCulture; }
    }

    private static void Expect(CharacterCareerGearEquipmentCommand command, string description, string label)
    {
        var actual = Sr5BeforeRunGearRecoveryText.Describe(command);
        if (actual.Description != description || actual.CheckLabel != label)
            throw new InvalidOperationException($"Unexpected recovery text: {actual}");
    }
}

internal static partial class AfterRunAuthorityHarness
{
    internal static async Task RunBeforeRunGearColdRecoveryAsync()
    {
        // The existing selector takes no content-root argument. Reuse the real
        // base rules already copied by this project's sync fixture.
        string contentRoot = Chummer.Tests.AppliedAmendFixtureData.RequireBaseSources(
            Path.Combine(AppContext.BaseDirectory, "sync-inputs", "base"));
        const string firstId = "1b446ed5-a640-b523-aa8d-8eb276a0dca2";
        const string selectedId = "5f0a3e02-888a-1568-f2fe-dacaaeec7dd6";
        var firstIdentity = new CharacterGearEquipmentIdentity([Guid.Parse(firstId)]);
        var selectedIdentity = new CharacterGearEquipmentIdentity([Guid.Parse(selectedId)]);
        var xml = XElement.Parse(LoadoutRunnerXml10819);
        foreach (string id in new[] { firstId, selectedId })
            xml.Element("gears")!.Add(XElement.Parse($"""
                <gear><guid>{id}</guid><sourceid>c49a893a-d445-4aac-bec0-c8501cba4c2c</sourceid>
                <name>Medkit Supplies</name><source>SR5</source><page>449</page><category>Survival Gear</category>
                <rating>0</rating><qty>3</qty><equipped>True</equipped><extra/>
                <location>{(id == selectedId ? "Locker" : "Go bag")}</location><notes>Retain this copy's details</notes></gear>
                """));

        T Control<T>(NativePageBase page, string suffix) where T : Element
        {
            var elements = IssuedElements(page).ToArray();
            string id = "gear1946-" + suffix;
            var matches = elements.OfType<T>().Where(element => element.AutomationId == id).ToArray();
            if (matches.Length != 1)
            {
                // Only fixed control IDs and counts are safe failure diagnostics;
                // never include runner text, picker contents or retained commands.
                string[] known = ["chooser", "review-yes", "review-no", "confirm", "cancel-review",
                    "check-original", "refresh", "read-status", "progress", "action-progress",
                    "revision-changed", "read-only", "saved-result"];
                string state = string.Join(", ", known.Select(control =>
                    $"{control}={elements.Count(element => element.AutomationId == "gear1946-" + control)}"));
                throw new InvalidOperationException($"Expected one {id}; found {matches.Length}. Fixed Gear controls: {state}.");
            }
            return matches[0];
        }
        Picker Picker(NativePageBase page) => Control<Picker>(page, "chooser");
        object[] Options(NativePageBase page) => Picker(page).ItemsSource!.Cast<object>().ToArray();
        CharacterGearEquipmentState Node(object option) => (CharacterGearEquipmentState)option.GetType()
            .GetProperty("Node")!.GetValue(option)!;
        Button Button(NativePageBase page, string suffix) => Control<Button>(page, suffix);
        void RequireSelectedCopy(NativePageBase page)
        {
            var options = Options(page);
            Require(options.Length == 2 && Picker(page).SelectedIndex >= 0
                && CharacterGearEquipmentRules.IdentityEquals(Node(options[Picker(page).SelectedIndex]).Identity, selectedIdentity)
                && !Node(options[Picker(page).SelectedIndex]).Equipped
                && options.Select(Node).Single(n => CharacterGearEquipmentRules.IdentityEquals(n.Identity, firstIdentity)).Equipped,
                "Cold recovery must select the saved instance by its complete identity, leaving the identical first copy equipped.");
        }

        string directory = Directory.CreateTempSubdirectory("chummer-gear-copy-cold-recovery-").FullName;
        var preferences = new RuntimePreferences();
        preferences.Set("sr5.career.owner.v1", OwnerId.ToString("D"));
        using var ui = new IssuedPageUiContext();
        async Task AppearAsync(Sr5BeforeRunGearPage page)
        {
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
            await JoinIssuedPageAsync(page.CompleteInitialNavigationAsync());
            await ui.DrainDispatchedAsyncVoidAsync();
        }
        using var firstService = new LoadoutGear10819 { HideLookup = true, LoseCommitReply = true };
        bool completed = false;
        try
        {
            await ui.RunAsync(async () =>
            {
                Sr5BeforeRunGearCheckpoint original;
                WorkspaceStoredDocument saved;
                string receiptDigest;
                await using (var runtime = new NativeRewardRuntime(contentRoot, beforeRunGearService: firstService,
                    retainedRuleSources: true, retainedStateDirectory: directory, preferenceStore: preferences))
                {
                    firstService.Inner = runtime.Services.GetRequiredService<ICharacterCareerGearEquipmentService>();
                    await runtime.Coordinator.InitializeAsync();
                    await runtime.LoadRunnerAsync(xml.ToString(SaveOptions.DisableFormatting));
                    await runtime.Coordinator.SwitchWorkspaceAsync(runtime.Coordinator.State.OpenWorkspaces.Single(w => w.Id == runtime.Id));
                    var (page, navigation, parent) = await LoadoutPage10819(runtime, ui, ownedGear: true);
                    try
                    {
                        var before = new FileWorkspaceStore(directory).Get(runtime.Id).Value!;
                        var options = Options(page);
                        Require(options.Length == 2 && options.Select(Node).All(n => n.Equipped)
                            && options.Select(o => o.GetType().GetProperty("Label")!.GetValue(o)).Distinct().Count() == 2,
                            "SETUP: two identical equipped stacks must have distinct visible copy labels.");
                        Picker(page).SelectedIndex = Array.FindIndex(options,
                            o => CharacterGearEquipmentRules.IdentityEquals(Node(o).Identity, selectedIdentity));
                        await ClickLoadout10819(ui, Button(page, "review-no"));
                        Require(firstService.Commits == 0, "Reviewing a duplicate must not dispatch a write.");
                        await ClickLoadout10819(ui, Button(page, "confirm"));
                        Require(firstService.Commits == 1 && firstService.LastResult is
                            { Outcome: CharacterCareerGearEquipmentOutcome.Recorded, Receipt: not null }
                            && CharacterGearEquipmentRules.IdentityEquals(firstService.LastCommand!.Request.Identity, selectedIdentity),
                            "SETUP: Core must save exactly the selected copy before losing its response.");
                        var pending = await runtime.Coordinator.PrepareBeforeRunGearAsync();
                        original = pending.Retained ?? throw new InvalidOperationException("Lost reply did not retain the original Gear command.");
                        Require(pending.Catalog is null && pending.LastSavedEquipment is null
                            && CharacterGearEquipmentRules.IdentityEquals(original.Command.Before!.Identity, selectedIdentity),
                            "An unknown result must retain its selected identity without exposing another Gear review.");
                        receiptDigest = firstService.LastResult!.Receipt!.ReceiptDigest;
                        saved = new FileWorkspaceStore(directory).Get(runtime.Id).Value!;
                        Require(saved.ContentRevision == before.ContentRevision + 1 && saved.SavedRevision == saved.ContentRevision,
                            "The selected equipment change must save exactly one revision.");
                        var savedXml = XElement.Parse(saved.Document.Content);
                        var changed = savedXml.Element("gears")!.Elements("gear").Single(g => g.Element("guid")?.Value == selectedId);
                        Require(changed.Element("equipped")?.Value == "False", "The selected stack was not saved unequipped.");
                        changed.Element("equipped")!.Value = "True";
                        Require(XNode.DeepEquals(XElement.Parse(before.Document.Content), savedXml),
                            "Only the selected instance's equipped field may change; quantities, the other copy and unrelated data must survive.");
                    }
                    finally
                    {
                        IssuedPageLifecycle(page, "OnDisappearing");
                        await ui.DrainDispatchedAsyncVoidAsync();
                        GC.KeepAlive(navigation);
                        GC.KeepAlive(parent);
                    }
                }

                // Each pass recreates Core, the presenter, coordinator and journal;
                // no in-memory dispatch permit survives the previous runtime.
                // First recover the unknown result; then cold-open its settled receipt.
                foreach (bool settled in new[] { false, true })
                {
                    using var service = new LoadoutGear10819 { HideLookup = !settled, ReverseNodes = !settled };
                    await using var runtime = new NativeRewardRuntime(contentRoot, beforeRunGearService: service,
                        retainedRuleSources: true, retainedStateDirectory: directory, preferenceStore: preferences);
                    service.Inner = runtime.Services.GetRequiredService<ICharacterCareerGearEquipmentService>();
                    runtime.Id = original.Command.Request.WorkspaceId;
                    await runtime.Coordinator.InitializeAsync();
                    await runtime.Presenter.LoadAsync(runtime.Id, default);
                    await runtime.Coordinator.SwitchWorkspaceAsync(runtime.Coordinator.State.OpenWorkspaces.Single(w => w.Id == runtime.Id));
                    var frame = await runtime.Coordinator.PrepareBeforeRunGearAsync();
                    if (settled)
                        Require(frame is { Retained: null, Blocker: null, LastSavedEquipment: not null }
                            && CharacterGearEquipmentRules.IdentityEquals(frame.LastSavedEquipment, selectedIdentity),
                            "A second cold start must recover the verified saved identity without pending mutation custody.");
                    else
                        Require(frame is { Catalog: null, Blocker: null, Retained: not null, LastSavedEquipment: null }
                            && frame.Retained.CustodyId == original.CustodyId
                            && frame.Retained.CommandDigest == original.CommandDigest
                            && CharacterCareerGearEquipmentTransaction.Same(frame.Retained.Command, original.Command),
                            "Cold recovery must retain the exact original command, never replace it with a duplicate's command.");
                    var page = new Sr5BeforeRunGearPage(runtime.Coordinator,
                        frame with { Catalog = null, LastSavedEquipment = null });
                    var navigation = new NavigationPage(page);
                    try
                    {
                        await AppearAsync(page);
                        if (!settled)
                        {
                            Require(!IssuedElements(page).OfType<Picker>().Any()
                                && !IssuedElements(page).OfType<Button>().Any(b => b.AutomationId is "gear1946-confirm" or "gear1946-review-no"),
                                "An unresolved cold operation must offer only original-result recovery.");
                            var check = Button(page, "check-original");
                            await ClickLoadout10819(ui, check);
                            Require((await runtime.Coordinator.PrepareBeforeRunGearAsync()).Retained?.CommandDigest == original.CommandDigest,
                                "An unavailable cold lookup must keep the original operation fenced.");
                            RequireSameRewardDocument(saved, new FileWorkspaceStore(directory).Get(runtime.Id).Value!);
                            service.HideLookup = false;
                            service.FailNextRead = true;
                            await ClickLoadout10819(ui, Button(page, "check-original"));
                            var feedback = IssuedElements(page).OfType<Label>().Select(label => label.Text).ToArray();
                            string completedText = Sr5CareerFlowStrings.Text("The previous change was completed. Nuyen and Karma are unchanged.");
                            Require(!service.FailNextRead && feedback.Any(text => text?.StartsWith(completedText, StringComparison.Ordinal) == true)
                                && feedback.Contains(Sr5CareerFlowStrings.Text("Gear could not be loaded. Try again."))
                                && !feedback.Any(text => text?.Contains("Private test read detail", StringComparison.Ordinal) == true)
                                && !IssuedElements(page).Any(e => e.AutomationId is "gear1946-check-original" or "gear1946-confirm")
                                && Button(page, "refresh").IsEnabled,
                                "A failed list refresh must retain the verified result and offer a read without reviving the original action.");
                            int lookups = service.Lookups;
                            service.FailNextRead = true;
                            await ClickLoadout10819(ui, Button(page, "refresh"));
                            Require(!service.FailNextRead && IssuedElements(page).OfType<Label>().Any(label =>
                                    label.Text?.StartsWith(completedText, StringComparison.Ordinal) == true),
                                "Retrying a still unavailable list must keep the original result visible.");
                            await ClickLoadout10819(ui, Button(page, "refresh"));
                            Require(service.Lookups == lookups && service.Commits == 0 && service.Previews == 0,
                                "Refreshing the list must not look up or submit the settled operation again.");
                            RequireSelectedCopy(page);
                            await ClickLoadout10819(ui, check);
                        }
                        RequireSelectedCopy(page);
                        var previousOrder = Options(page).Select(option => Node(option).Identity).ToArray();
                        service.ReverseNodes = !service.ReverseNodes;
                        // Healthy Gear has no refresh button: returning to the page
                        // performs the real appearance read of the reordered catalog.
                        IssuedPageLifecycle(page, "OnDisappearing");
                        await ui.DrainDispatchedAsyncVoidAsync();
                        await AppearAsync(page);
                        RequireSelectedCopy(page);
                        Require(Options(page).Select(Node).Zip(previousOrder.Reverse(), (node, identity) =>
                                CharacterGearEquipmentRules.IdentityEquals(node.Identity, identity)).All(matches => matches),
                            "Returning to Gear must read the reversed catalog while retaining the exact selected copy.");
                        Require(Control<Label>(page, "saved-result").Text
                                == "Saved · Unequipped"
                            && !IssuedElements(page).OfType<Button>().Any(b => b.AutomationId == "gear1946-check-original"),
                            "Verified save and reordered reload must attribute the saved status only to the selected duplicate.");
                        var journal = Sr5BeforeRunGearJournal.CreateDefault(directory, service);
                        Require(journal.TryInspect(frame.Owner, runtime.Id, out var retained, out var receipt, out _)
                            && retained is null && receipt?.ReceiptDigest == receiptDigest,
                            "Cold recovery and reload must settle the same receipt without a new operation.");
                        Require(firstService.Commits == 1 && service.Commits == 0 && service.Previews == 0,
                            "Cold lookup, stale recovery controls, verified save and reload must never preview or dispatch another change.");
                        RequireSameRewardDocument(saved, new FileWorkspaceStore(directory).Get(runtime.Id).Value!);
                    }
                    finally
                    {
                        IssuedPageLifecycle(page, "OnDisappearing");
                        await ui.DrainDispatchedAsyncVoidAsync();
                        GC.KeepAlive(navigation);
                    }
                }
                Console.WriteLine("PASS duplicate Gear cold recovery: exact pending identity, one selected-instance save, verified receipt and two runtime restarts without replay.");
            });
            completed = true;
        }
        // A failed fixture teardown deliberately preserves its files for diagnosis.
        finally { if (completed) Directory.Delete(directory, recursive: true); }
    }
}
