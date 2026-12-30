using System.Reflection;
using System.Xml.Linq;
using Chummer.Android.Native;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;
using Chummer.Infrastructure.Workspaces;
using Chummer.Presentation.Overview;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;

internal static partial class AfterRunAuthorityHarness
{
    public static async Task RunDroneAutosoft10888Async(string contentRoot, string fixture)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            using var gear = new LoadoutGear10819();
            await using var runtime = new NativeRewardRuntime(contentRoot, retainedRuleSources: true, beforeRunGearService: gear);
            gear.Inner = runtime.Services.GetRequiredService<ICharacterCareerGearEquipmentService>();
            await runtime.Coordinator.InitializeAsync();
            await runtime.LoadRunnerAsync(fixture);
            await runtime.Coordinator.SwitchWorkspaceAsync(runtime.Coordinator.State.OpenWorkspaces.Single(x => x.Id == runtime.Id));
            var before = new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!;
            async Task<(Sr5BeforeRunAutosoftPage Page, NavigationPage Nav, NavigationPage Parent)> Open()
            {
                var entry = typeof(RunnerSessionCoordinator).GetMethod("CaptureBeforeRunEntry", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(runtime.Coordinator, null)!;
                var parent = new Sr5TableWizardPage(runtime.Coordinator, Sr5TableWizardLane.BeforeRun);
                var parentNavigation = new NavigationPage(parent);
                await (Task)typeof(Sr5TableWizardPage).GetMethod("LoadBeforeRunConditionMonitorAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(parent, [entry, 0L, CancellationToken.None])!;
                object frame = typeof(Sr5TableWizardPage).GetField("_beforeRunGear", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(parent)!;
                var page = (Sr5BeforeRunAutosoftPage)Activator.CreateInstance(typeof(Sr5BeforeRunAutosoftPage),
                    BindingFlags.Instance | BindingFlags.NonPublic, null, [runtime.Coordinator, frame, null], null)!;
                var navigation = new NavigationPage(page);
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                return (page, navigation, parentNavigation);
            }
            Button Button(Sr5BeforeRunAutosoftPage p, string action) => IssuedElements(p).OfType<Button>().SingleOrDefault(b => b.AutomationId == "drone-autosoft-" + action)
                ?? throw new InvalidOperationException("Missing " + action + ": " + string.Join(" | ", IssuedElements(p).OfType<Label>().Select(x => x.Text)));
            async Task Click(Sr5BeforeRunAutosoftPage p, string action) => await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)Button(p, action)).SendClicked()));
            var (page, navigation, parentNavigation) = await Open();
            Require(IssuedElements(page).OfType<Button>().Any(b => b.AutomationId == "drone-autosoft-review" && b.IsEnabled),
                "Autosoft route unavailable: " + string.Join(" | ", IssuedElements(page).OfType<Label>().Select(x => x.Text)));
            var frame = typeof(Sr5BeforeRunAutosoftPage).GetField("_frame", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!;
            var cat = (CharacterCareerGearEquipmentCatalog)frame.GetType().GetProperty("Catalog")!.GetValue(frame)!;
            var owner = (OwnerContextStamp)frame.GetType().GetProperty("Owner")!.GetValue(frame)!;
            var choice = new CharacterDroneAutosoftSelection(cat.Autosofts!.Drones[0].Id, cat.Autosofts.Inventory[0].Id) { WeaponId = cat.Autosofts.Inventory[0].SourceId == CharacterDroneAutosoftTransaction.TargetingSourceId ? cat.Autosofts.Drones[0].Weapons!.First().Id : null };
            var req = new CharacterCareerGearEquipmentRequest(runtime.Id, Guid.NewGuid(), new([]), "", false, Autosoft: choice);
            Require(CharacterCareerGearEquipmentTransaction.TryPlan(cat, req, out _), "Native source-bound plan unavailable.");
            Require(gear.Inner.Preview(owner, cat.Binding, req).Outcome == CharacterCareerGearEquipmentOutcome.Available, "Native source-bound preview unavailable.");
            await Click(page, "review");
            var oldConfirm = Button(page, "confirm");
            await Click(page, "cancel");
            RequireSameRewardDocument(before, new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!);
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)oldConfirm).SendClicked()));
            RequireSameRewardDocument(before, new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!);
            Console.WriteLine("PASS real Before Run review, Cancel and detached confirmation leave XML/revision unchanged");
            await Click(page, "review");
            var staleConfirm = Button(page, "confirm");
            var currentState = runtime.Coordinator.State;
            SetLoadoutState10819(runtime, LoadoutRevision10819(currentState, currentState.ContentRevision + 1, currentState.SavedRevision + 1));
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)staleConfirm).SendClicked()));
            RequireSameRewardDocument(before, new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!);
            SetLoadoutState10819(runtime, currentState);
            await Click(page, "reload");
            Require(!IssuedElements(page).OfType<Button>().Any(b => b.AutomationId == "drone-autosoft-confirm"), "Stale review resurrected.");
            Console.WriteLine("PASS real Before Run stale confirmation invalidated before dispatch");
            await Click(page, "review");
            var once = Button(page, "confirm");
            await Click(page, "confirm");
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)once).SendClicked()));
            var after = new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!;
            Require(after.ContentRevision == before.ContentRevision + 1 && after.SavedRevision == after.ContentRevision,
                "Native assignment did not persist once: " + string.Join(" | ", IssuedElements(page).OfType<Label>().Select(x => x.Text)));
            var beforeXml = XDocument.Parse(before.Document.Content); var afterXml = XDocument.Parse(after.Document.Content);
            var incoming = beforeXml.Root!.Element("gears")!.Elements().Single();
            Require(XNode.DeepEquals(incoming, afterXml.Root!.Element("vehicles")!.Element("vehicle")!.Element("gears")!.Elements().Single()), "Assigned copy changed.");
            Require(!afterXml.Root!.Element("gears")!.HasElements, "Owned copy was duplicated.");
            Require(beforeXml.Root!.Element("nuyen")!.Value == afterXml.Root!.Element("nuyen")!.Value, "Swap charged Nuyen.");
            var assignedPicker = IssuedElements(page).OfType<Picker>().SingleOrDefault(p => p.AutomationId == "drone-autosoft-assigned");
            Require(assignedPicker is not null && assignedPicker.Items[assignedPicker.SelectedIndex].Contains(incoming.Element("guid")!.Value),
                "Confirmation must refresh the same page to the saved assigned-copy selector without reopening.");
            IssuedPageLifecycle(page, "OnDisappearing");
            var reopened = await Open();
            Require(IssuedElements(reopened.Page).OfType<Label>().Any(x => x.Text?.Contains(incoming.Element("name")!.Value) == true && x.Text.Contains("(assigned)")), "Reopened page did not read the installed record.");
            RequireSameRewardDocument(after, new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!);
            Require(Button(reopened.Page, "review-return").IsEnabled, "Empty inventory hid the return action.");
            await Click(reopened.Page, "review-return");
            await Click(reopened.Page, "cancel");
            RequireSameRewardDocument(after, new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!);
            await Click(reopened.Page, "review-return");
            await Click(reopened.Page, "confirm");
            var returned = new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!;
            Require(returned.ContentRevision == after.ContentRevision + 1 && returned.SavedRevision == returned.ContentRevision, "Return with empty inventory did not save.");
            var returnedXml = XDocument.Parse(returned.Document.Content);
            Require(XNode.DeepEquals(incoming, returnedXml.Root!.Element("gears")!.Elements().Single()), "Empty-inventory return changed the record.");
            Require(!returnedXml.Root!.Element("vehicles")!.Descendants("gear").Any(), "Empty-inventory return duplicated the record.");
            var inventoryPicker = IssuedElements(reopened.Page).OfType<Picker>().SingleOrDefault(p => p.AutomationId == "drone-autosoft-inventory");
            Require(inventoryPicker is not null && inventoryPicker.Items[inventoryPicker.SelectedIndex].Contains(incoming.Element("guid")!.Value),
                "Confirmed return must refresh the same page to the original owned inventory-copy selector.");
            Console.WriteLine("PASS real retained-rules Core journal assignment and empty-inventory return, cancel, single revisions, unchanged costs, full records and page reopen");
            IssuedPageLifecycle(reopened.Page, "OnDisappearing");
            GC.KeepAlive(navigation); GC.KeepAlive(parentNavigation); GC.KeepAlive(reopened);
        });
    }

    public static async Task RunDroneAutosoftLoadout10928Async(string contentRoot, string fixture)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            using var gear = new LoadoutGear10819();
            await using var runtime = new NativeRewardRuntime(contentRoot, retainedRuleSources: true, beforeRunGearService: gear);
            gear.Inner = runtime.Services.GetRequiredService<ICharacterCareerGearEquipmentService>();
            var root = XElement.Parse(fixture);
            var firstDrone = root.Element("vehicles")!.Element("vehicle")!;
            var target = new XElement(firstDrone);
            var targetId = Guid.Parse("40000000-0000-4000-8000-000000010928");
            var outgoingId = Guid.Parse("50000000-0000-4000-8000-000000010928");
            var incomingId = Guid.Parse("60000000-0000-4000-8000-000000010928");
            target.Element("guid")!.Value = targetId.ToString();
            foreach (var identity in target.Descendants().Elements("guid")) identity.Value = Guid.NewGuid().ToString();
            Guid? targetWeaponId = target.Descendants("weapon").Select(w => (Guid?)Guid.Parse(w.Element("guid")!.Value)).FirstOrDefault();
            var original = root.Element("gears")!.Element("gear")!;
            var outgoing = new XElement(original);
            outgoing.Element("guid")!.Value = outgoingId.ToString();
            outgoing.Element("rating")!.Value = "2";
            outgoing.Element("notes")!.Value = "preserve outgoing record";
            target.Element("gears")!.Add(outgoing);
            root.Element("vehicles")!.Add(target);
            var incompatible = new XElement(original);
            incompatible.Element("guid")!.Value = Guid.NewGuid().ToString();
            incompatible.Element("extra")!.Value = "A different drone model";
            var incoming = new XElement(original);
            incoming.Element("guid")!.Value = incomingId.ToString();
            incoming.Element("rating")!.Value = "4";
            incoming.Element("notes")!.Value = "preserve incoming record";
            var unsupported = new XElement(original);
            unsupported.Element("guid")!.Value = Guid.NewGuid().ToString();
            unsupported.Element("qty")!.Value = "2";
            root.Element("gears")!.Add(incompatible, incoming, unsupported);
            await runtime.Coordinator.InitializeAsync();
            await runtime.LoadRunnerAsync(root.ToString(SaveOptions.DisableFormatting));
            await runtime.Coordinator.SwitchWorkspaceAsync(runtime.Coordinator.State.OpenWorkspaces.Single(x => x.Id == runtime.Id));
            var store = new FileWorkspaceStore(runtime.StateDirectory);
            var before = store.Get(runtime.Id).Value!;
            async Task<(Sr5BeforeRunAutosoftPage Page, NavigationPage Nav, NavigationPage Parent)> Open()
            {
                var entry = typeof(RunnerSessionCoordinator).GetMethod("CaptureBeforeRunEntry", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(runtime.Coordinator, null)!;
                var parent = new Sr5TableWizardPage(runtime.Coordinator, Sr5TableWizardLane.BeforeRun);
                var parentNavigation = new NavigationPage(parent);
                await (Task)typeof(Sr5TableWizardPage).GetMethod("LoadBeforeRunConditionMonitorAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(parent, [entry, 0L, CancellationToken.None])!;
                var frame = typeof(Sr5TableWizardPage).GetField("_beforeRunGear", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(parent)!;
                var page = (Sr5BeforeRunAutosoftPage)Activator.CreateInstance(typeof(Sr5BeforeRunAutosoftPage), BindingFlags.Instance | BindingFlags.NonPublic, null, [runtime.Coordinator, frame, null], null)!;
                var navigation = new NavigationPage(page);
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                return (page, navigation, parentNavigation);
            }
            string Labels(Sr5BeforeRunAutosoftPage p) => string.Join(" | ", IssuedElements(p).OfType<Label>().Select(x => x.Text));
            Button Button(Sr5BeforeRunAutosoftPage p, string action) => IssuedElements(p).OfType<Button>().SingleOrDefault(b => b.AutomationId == "drone-autosoft-" + action)
                ?? throw new InvalidOperationException("Missing " + action + ": " + Labels(p));
            async Task Click(Sr5BeforeRunAutosoftPage p, string action) => await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)Button(p, action)).SendClicked()));
            Picker Picker(Sr5BeforeRunAutosoftPage p, string id) => IssuedElements(p).OfType<Picker>().Single(x => x.AutomationId == "drone-autosoft-" + id);
            CharacterCareerGearEquipmentCommand Review(Sr5BeforeRunAutosoftPage p) => (CharacterCareerGearEquipmentCommand)typeof(Sr5BeforeRunAutosoftPage).GetField("_review", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(p)!;
            void SelectTarget(Sr5BeforeRunAutosoftPage p) => Picker(p, "drone").SelectedIndex = 1;
            async Task HeldClick(Sr5BeforeRunAutosoftPage p, string action, LoadoutReadGate10819 held, string status)
            {
                var original = Button(p, action);
                var savedBefore = store.Get(runtime.Id).Value!;
                Task pending = ui.BeginAsyncVoid(() => ((IButtonController)original).SendClicked());
                try
                {
                    await held.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                    string localized = Sr5CareerFlowStrings.Text(status);
                    var spinner = IssuedElements(p).OfType<ActivityIndicator>().Single(x => x.AutomationId == "drone-autosoft-progress");
                    var label = IssuedElements(p).OfType<Label>().Single(x => x.AutomationId == "drone-autosoft-status");
                    Require(spinner.IsRunning && SemanticProperties.GetDescription(spinner) == localized
                        && label.Text == localized && SemanticProperties.GetDescription(label) == localized,
                        "Delayed " + action + " needs visible, accessible progress for that action.");
                    var busyButton = Button(p, action);
                    Require(busyButton.Text == localized && SemanticProperties.GetDescription(busyButton) == localized
                        && IssuedElements(p).OfType<Button>().All(x => !x.IsEnabled)
                        && IssuedElements(p).OfType<Picker>().All(x => !x.IsEnabled),
                        "Delayed " + action + " must explain progress at the tapped button and disable actions/choices.");
                    var calls = (gear.Previews, gear.Commits, gear.Lookups);
                    // The first callback still owns the UI harness's async-void
                    // admission. Guarded second taps must return synchronously.
                    ((IButtonController)original).SendClicked();
                    ((IButtonController)busyButton).SendClicked();
                    Require(calls == (gear.Previews, gear.Commits, gear.Lookups), "Second tap dispatched another " + action + ".");
                    RequireSameRewardDocument(savedBefore, store.Get(runtime.Id).Value!);
                }
                finally
                {
                    held.Release.Set();
                    await JoinIssuedPageAsync(pending);
                }
                Require(!IssuedElements(p).OfType<ActivityIndicator>().Any(), "Completed " + action + " retained progress.");
                var completedCalls = (gear.Previews, gear.Commits, gear.Lookups);
                var savedAfter = store.Get(runtime.Id).Value!;
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)original).SendClicked()));
                Require(completedCalls == (gear.Previews, gear.Commits, gear.Lookups), "Detached completed button replayed " + action + ".");
                RequireSameRewardDocument(savedAfter, store.Get(runtime.Id).Value!);
            }
            void RequireCopy(XElement document, string collection, Guid id, XElement expected)
            {
                var copies = document.Element(collection)!.Descendants("gear").Where(x => x.Element("guid")?.Value == id.ToString()).ToArray();
                Require(copies.Length == 1 && XNode.DeepEquals(expected, copies[0]), "Moved record changed or was duplicated.");
            }
            var opened = await Open();
            var page = opened.Page;
            var detachedDronePicker = Picker(page, "drone");
            SelectTarget(page);
            Require(Button(page, "review-return").IsEnabled, "Selected drone cannot return its owned copy.");
            Picker(page, "inventory").SelectedIndex = 3;
            Require(!Button(page, "review-replace").IsEnabled && Labels(page).Contains("Select one independent, unlocated autosoft copy without generated state."), "Unsupported owned record was enabled or its blocker was hidden.");
            Picker(page, "inventory").SelectedIndex = 1;
            Require(!Button(page, "review-replace").IsEnabled && (Labels(page).Contains("model") || Labels(page).Contains("specialization")), "Incompatible inventory copy allowed replacement without an explanation.");
            Picker(page, "inventory").SelectedIndex = 2;
            detachedDronePicker.SelectedIndex = 0;
            Require(Picker(page, "drone").SelectedIndex == 1, "Detached picker changed the selected drone.");
            await Click(page, "review-return");
            Require(Review(page).Autosoft!.Selection == new CharacterDroneAutosoftSelection(targetId, outgoingId) { Action = CharacterDroneAutosoftAction.ReturnToInventory }, "Return did not bind the selected assigned copy.");
            var canceledReturn = Button(page, "confirm");
            await Click(page, "cancel");
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)canceledReturn).SendClicked()));
            RequireSameRewardDocument(before, store.Get(runtime.Id).Value!);
            Require(Labels(page).Contains("canceled"), "Cancel had no visible outcome.");
            await Click(page, "review-replace");
            var selection = new CharacterDroneAutosoftSelection(targetId, incomingId) { Action = CharacterDroneAutosoftAction.Replace, ReplacedGearId = outgoingId, WeaponId = targetWeaponId };
            Require(Review(page).Autosoft!.Selection == selection, "Replacement did not bind selected drone, old copy and incoming copy.");
            Require(Labels(page).Contains("Old copy:") && Labels(page).Contains("New copy:") && Labels(page).Contains("Rating 2") && Labels(page).Contains("Rating 4") && Labels(page).Contains("0 Nuyen, 0 Karma"), "Replacement review omitted movement, ratings or zero costs.");
            var canceledReplacement = Button(page, "confirm");
            await Click(page, "cancel");
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)canceledReplacement).SendClicked()));
            RequireSameRewardDocument(before, store.Get(runtime.Id).Value!);
            Require(Picker(page, "drone").SelectedIndex == 1 && Picker(page, "inventory").SelectedIndex == 2,
                "Cancel must retain the selected drone and incoming copy.");
            await Click(page, "review-replace");
            var stale = Button(page, "confirm");
            var state = runtime.Coordinator.State;
            SetLoadoutState10819(runtime, LoadoutRevision10819(state, state.ContentRevision + 1, state.SavedRevision + 1));
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)stale).SendClicked()));
            RequireSameRewardDocument(before, store.Get(runtime.Id).Value!);
            Require(gear.Commits == 0, "Canceled or stale confirmation dispatched a write.");
            SetLoadoutState10819(runtime, state);
            await Click(page, "reload");
            Require(!IssuedElements(page).OfType<Button>().Any(x => x.AutomationId == "drone-autosoft-confirm"), "Stale replacement review returned after reload.");
            Console.WriteLine("PASS selected IDs across two drones; incompatible replacement blocked; real return/replace Cancel, detached controls and stale confirmation preserve XML/revision");

            using (var held = gear.HoldNextPreview())
                await HeldClick(page, "review-replace", held, "Reviewing the autosoft allocation…");
            Require(Review(page).Request.Autosoft == new CharacterDroneAutosoftSelection(targetId, incomingId)
                { Action = CharacterDroneAutosoftAction.Replace, ReplacedGearId = outgoingId, WeaponId = targetWeaponId },
                "Delayed review changed the selected drone, copies or installed weapon.");
            gear.LoseCommitReply = true;
            gear.HideLookup = true;
            using (var held = gear.HoldNextCommit())
                await HeldClick(page, "confirm", held, "Recording the confirmed autosoft change…");
            var replaced = store.Get(runtime.Id).Value!;
            Require(replaced.ContentRevision == before.ContentRevision + 1 && replaced.SavedRevision == replaced.ContentRevision && gear.Commits == 1, "Replacement was not saved exactly once.");
            var replacedRoot = XElement.Parse(replaced.Document.Content);
            RequireCopy(replacedRoot, "gears", outgoingId, outgoing);
            RequireCopy(replacedRoot, "vehicles", incomingId, incoming);
            Require(XNode.DeepEquals(firstDrone, replacedRoot.Element("vehicles")!.Elements("vehicle").First()), "Replacement touched the unselected drone.");
            Require(Button(page, "check").IsEnabled && !IssuedElements(page).OfType<Button>().Any(x => x.AutomationId == "drone-autosoft-review-replace"), "Unknown result permitted another write.");
            IssuedPageLifecycle(page, "OnDisappearing");
            var recovery = await Open();
            Require(Button(recovery.Page, "check").IsEnabled, "Reopened page lost unknown-result custody.");
            using (var held = gear.HoldNextLookup())
                await HeldClick(recovery.Page, "check", held, "Checking the earlier saved autosoft result…");
            Require(gear.Commits == 1 && Button(recovery.Page, "check").IsEnabled, "Unavailable receipt lookup replayed or cleared the operation.");
            gear.HideLookup = false;
            using (var held = gear.HoldNextLookup())
                await HeldClick(recovery.Page, "check", held, "Checking the earlier saved autosoft result…");
            Require(gear.Commits == 1, "Result recovery replayed replacement.");
            RequireSameRewardDocument(replaced, store.Get(runtime.Id).Value!);
            SelectTarget(recovery.Page);
            Require(IssuedElements(recovery.Page).OfType<Label>().Any(label => label.Text?.Contains("Rating 4") == true && label.Text.Contains("(assigned)")), "Reopened page did not show the replacement rating.");
            Console.WriteLine("PASS delayed review, confirm and unavailable/successful lookup show accessible progress; second and detached taps never redispatch; lost reply recovers saved full records without replay");

            var stockedPicker = Picker(recovery.Page, "inventory");
            int stockedIndex = stockedPicker.Items.ToList().FindIndex(item => item.Contains(outgoingId.ToString()));
            Require(stockedIndex >= 0, "Previously replaced copy is missing from inventory before return.");
            stockedPicker.SelectedIndex = stockedIndex;
            await Click(recovery.Page, "review-return");
            Require(Review(recovery.Page).Autosoft!.Selection == new CharacterDroneAutosoftSelection(targetId, incomingId)
                { Action = CharacterDroneAutosoftAction.ReturnToInventory },
                "Return must bind the assigned copy while a different owned copy is selected in inventory.");
            var canceledStockedReturn = Button(recovery.Page, "confirm");
            await Click(recovery.Page, "cancel");
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)canceledStockedReturn).SendClicked()));
            RequireSameRewardDocument(replaced, store.Get(runtime.Id).Value!);
            var canceledInventory = Picker(recovery.Page, "inventory");
            Require(canceledInventory.Items[canceledInventory.SelectedIndex].Contains(outgoingId.ToString()),
                "Canceled return must retain the previously selected inventory copy.");
            await Click(recovery.Page, "review-return");
            var returnedConfirm = Button(recovery.Page, "confirm");
            await Click(recovery.Page, "confirm");
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)returnedConfirm).SendClicked()));
            var returned = store.Get(runtime.Id).Value!;
            var returnedRoot = XElement.Parse(returned.Document.Content);
            Require(returned.ContentRevision == replaced.ContentRevision + 1 && returned.SavedRevision == returned.ContentRevision && gear.Commits == 2, "Return did not persist once.");
            RequireCopy(returnedRoot, "gears", outgoingId, outgoing);
            RequireCopy(returnedRoot, "gears", incomingId, incoming);
            Require(returnedRoot.Element("gears")!.Elements("gear").Count()
                == replacedRoot.Element("gears")!.Elements("gear").Count() + 1,
                "Confirmed return must add exactly one inventory copy alongside existing stock.");
            Require(!returnedRoot.Element("vehicles")!.Descendants("gear").Any(), "Return left an assigned copy.");
            var returnedInventory = Picker(recovery.Page, "inventory");
            Require(returnedInventory.Items[returnedInventory.SelectedIndex].Contains(incomingId.ToString()),
                "Confirmed return must select the returned copy rather than the previously selected inventory copy.");
            Require(Labels(recovery.Page).Contains("returned to inventory and saved"), "Successful return had no visible outcome.");
            Require(root.Element("nuyen")!.Value == returnedRoot.Element("nuyen")!.Value && root.Element("karma")!.Value == returnedRoot.Element("karma")!.Value, "Autosoft moves charged Nuyen or Karma.");
            IssuedPageLifecycle(recovery.Page, "OnDisappearing");
            var reopened = await Open();
            SelectTarget(reopened.Page);
            Require(!IssuedElements(reopened.Page).OfType<Button>().Any(x => x.AutomationId == "drone-autosoft-review-return"), "Reopened page resurrected returned copy.");
            RequireSameRewardDocument(returned, store.Get(runtime.Id).Value!);
            Console.WriteLine("PASS real return confirm saves one revision, preserves both records and zero costs, ignores detached confirm and reads inventory on reopen");
            IssuedPageLifecycle(reopened.Page, "OnDisappearing");
            GC.KeepAlive(opened); GC.KeepAlive(recovery); GC.KeepAlive(reopened);
        });
    }

}
