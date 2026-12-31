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
    public static async Task RunOwnedWeaponSwap10858Async(string contentRoot, string fixture)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            var previousApplication = Application.Current;
            var app = new ReviewRouteApplication();
            Application.Current = app;
            try
            {
                var window = (Window)((Microsoft.Maui.IApplication)app).CreateWindow(null!);
                using var gear = new LoadoutGear10819();
                await using var runtime = new NativeRewardRuntime(contentRoot, retainedRuleSources: true, beforeRunGearService: gear);
                gear.Inner = runtime.Services.GetRequiredService<ICharacterCareerGearEquipmentService>();
                await runtime.Coordinator.InitializeAsync();
                var import = XDocument.Parse(fixture);
                // Supply the saved Career attributes read by the ordinary Before Run wizard.
                import.Root!.Add(new XElement("attributes",
                    new[] { "BOD", "AGI", "REA", "STR", "CHA", "INT", "LOG", "WIL", "EDG" }
                        .Select(name => new XElement("attribute", new XElement("name", name),
                            new XElement("base", 1), new XElement("karma", 0), new XElement("metatypemin", 1),
                            new XElement("metatypemax", 6), new XElement("metatypeaugmax", 9), new XElement("totalvalue", 2)))));
                import.Root.SetElementValue("edgeused", 0);
                import.Root.SetElementValue("physicalcm", 10);
                // Windows stores the calculated overflow limit separately from the saved damage counters.
                import.Root.SetElementValue("physicalcmfilled", 0);
                import.Root.SetElementValue("stuncm", 10);
                import.Root.SetElementValue("stuncmfilled", 0);
                await runtime.LoadRunnerAsync(import.ToString(SaveOptions.DisableFormatting));
                await runtime.Coordinator.SwitchWorkspaceAsync(runtime.Coordinator.State.OpenWorkspaces.Single(x => x.Id == runtime.Id));
                var before = new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!;
                async Task<(Sr5TableWizardPage Parent, NavigationPage Navigation)> OpenBeforeRun()
                {
                    var parent = new Sr5TableWizardPage(runtime.Coordinator, Sr5TableWizardLane.BeforeRun);
                    var navigation = new NavigationPage(parent);
                    window.Page = navigation;
                    await ui.DrainDispatchedAsyncVoidAsync();
                    IssuedPageLifecycle(parent, "OnDisappearing");
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(parent, "OnAppearing")));
                    await ui.DrainDispatchedAsyncVoidAsync();
                    return (parent, navigation);
                }

                const string tableCheckpoint = "chummer.android.sr5-before-run.review.v1";
                runtime.Settings.Set(tableCheckpoint, "unreadable test checkpoint");
                try
                {
                    var (blocked, _) = await OpenBeforeRun();
                    Require(!MinimalVisible(blocked).Any(v => v.AutomationId == "sr5-before-run-weapon-swap"),
                        "An unreadable prior table operation must block the weapon swap route.");
                    Require(gear.Commits == 0, "Opening Before Run must not alter equipment.");
                    IssuedPageLifecycle(blocked, "OnDisappearing");
                }
                finally
                {
                    runtime.Settings.Remove(tableCheckpoint);
                }

                async Task<(Sr5BeforeRunWeaponSwapPage Page, NavigationPage Nav, NavigationPage Parent)> Open()
                {
                    var (parent, navigation) = await OpenBeforeRun();
                    var entry = MinimalVisible(parent).OfType<Button>().SingleOrDefault(b =>
                        b.AutomationId == "sr5-before-run-weapon-swap");
                    Require(entry is { IsEnabled: true }, "The normal Before Run wizard must expose the mounted weapon swap. " +
                        string.Join(" | ", IssuedElements(parent).OfType<Label>().Select(x => x.Text)));
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)entry!).SendClicked()));
                    await ui.DrainDispatchedAsyncVoidAsync();
                    var page = navigation.Navigation.NavigationStack.LastOrDefault() as Sr5BeforeRunWeaponSwapPage;
                    Require(page is not null && navigation.Navigation.NavigationStack.Count == 2,
                        "The ordinary wizard button must open and load the real swap page.");
                    return (page!, navigation, navigation);
                }
                Button Button(Sr5BeforeRunWeaponSwapPage p, string action) => IssuedElements(p).OfType<Button>().SingleOrDefault(b => b.AutomationId == "weapon-swap-" + action)
                    ?? throw new InvalidOperationException("Missing " + action + ": " + string.Join(" | ", IssuedElements(p).OfType<Label>().Select(x => x.Text)));
                async Task Click(Sr5BeforeRunWeaponSwapPage p, string action) => await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)Button(p, action)).SendClicked()));
                var (page, navigation, parentNavigation) = await Open();
                Require(IssuedElements(page).OfType<Button>().Any(b => b.AutomationId == "weapon-swap-review" && b.IsEnabled),
                    "Swap route unavailable: " + string.Join(" | ", IssuedElements(page).OfType<Label>().Select(x => x.Text)));
                var frame = typeof(Sr5BeforeRunWeaponSwapPage).GetField("_frame", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!;
                var cat = (CharacterCareerGearEquipmentCatalog)frame.GetType().GetProperty("Catalog")!.GetValue(frame)!;
                var originalFrame = (Sr5BeforeRunGearFrame)frame;
                var swaps = cat.WeaponSwaps!;
                Picker SwapPicker(string kind) => IssuedElements(page).OfType<Picker>().Single(p => p.AutomationId == "weapon-swap-" + kind);
                void RefreshChoices() => typeof(Sr5BeforeRunWeaponSwapPage).GetMethod("Refresh", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, null);
                void ShowChoices(CharacterOwnedWeaponSwapCatalog choices, bool initial = true)
                {
                    typeof(Sr5BeforeRunWeaponSwapPage).GetField("_frame", BindingFlags.Instance | BindingFlags.NonPublic)!
                        .SetValue(page, originalFrame with { Catalog = cat with { WeaponSwaps = choices } });
                    if (initial) typeof(Sr5BeforeRunWeaponSwapPage).GetField("_hasShownChoices", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(page, false);
                    RefreshChoices();
                }
                bool Shows(string text) => IssuedElements(page).OfType<Label>().Any(label => label.Text == text);
                int readsBeforeChoices = gear.Reads, previewsBeforeChoices = gear.Previews, commitsBeforeChoices = gear.Commits;
                var eligibleInventory = swaps.Inventory[0];
                var mountedWeapon = swaps.Mounts[0].Weapons[0];
                var blockedMounted = mountedWeapon with { Id = Guid.NewGuid(), Blocker = "This weapon has separate dependent records; use desktop authoring." };
                var blockedInventory = eligibleInventory with { Id = Guid.NewGuid(), Blocker = "Unload ammunition before moving this weapon; loaded ammunition belongs to its current inventory." };
                var choiceMount = swaps.Mounts[0] with
                {
                    Capacity = 2, Weapons = [blockedMounted, mountedWeapon],
                    AllowedCategories = [eligibleInventory.Category], AllowedWeapons = [eligibleInventory.Name]
                };
                var laterMount = choiceMount with
                {
                    VehicleId = Guid.NewGuid(), MountId = Guid.NewGuid(), Weapons = [mountedWeapon with { Id = Guid.NewGuid() }]
                };
                var choices = swaps with
                {
                    Mounts = [choiceMount, laterMount],
                    Inventory = [blockedInventory,
                        eligibleInventory with { Id = Guid.NewGuid(), Category = "Not an allowed category" },
                        eligibleInventory with { Id = Guid.NewGuid(), Name = "Not an allowed model" },
                        eligibleInventory with { Id = mountedWeapon.Id }, eligibleInventory]
                };
                ShowChoices(choices);
                Require(SwapPicker("mounted").SelectedIndex == 1 && SwapPicker("inventory").SelectedIndex == 4
                    && Button(page, "review").IsEnabled,
                    "Initial choices must skip Core-blocked weapons, categories, models and identical IDs, even with duplicate names.");
                Require(SwapPicker("mounted").Items.Count == 3 && SwapPicker("inventory").Items.Count == 5,
                    "Choosing an eligible default must retain every mounted and inventory option.");
                foreach (var picker in new[] { SwapPicker("mounted"), SwapPicker("inventory") })
                    Require(picker.Items.Distinct(StringComparer.Ordinal).Count() == picker.Items.Count
                        && Equals(picker.SelectedItem, picker.Items[picker.SelectedIndex]),
                        "A repeated display name must not make the picker point to a different weapon than the review.");
                Require(!IssuedElements(page).OfType<Label>().Any(label => label.Text.StartsWith("Unload both weapons first.", StringComparison.Ordinal)),
                    "An eligible pair must not show unconditional unload/Windows guidance.");
                SwapPicker("inventory").SelectedIndex = 0;
                RefreshChoices();
                Require(SwapPicker("inventory").SelectedIndex == 0 && !Button(page, "review").IsEnabled && Shows(blockedInventory.Blocker!),
                    "Explicit blocked inventory choices must survive refresh with the original Core guidance.");
                ShowChoices(choices with { Mounts = choices.Mounts.Reverse().ToArray(), Inventory = choices.Inventory.Reverse().ToArray() }, initial: false);
                Require(SwapPicker("mounted").SelectedIndex == 2 && SwapPicker("inventory").SelectedIndex == 4
                    && !Button(page, "review").IsEnabled && Shows(blockedInventory.Blocker!),
                    "Catalog reorder must retain the exact mount, mounted weapon and blocked inventory IDs.");
                SwapPicker("mounted").SelectedIndex = 1;
                RefreshChoices();
                Require(SwapPicker("mounted").SelectedIndex == 1 && !Button(page, "review").IsEnabled && Shows(blockedMounted.Blocker!),
                    "An explicit blocked mounted weapon must retain Core's blocker precedence on refresh.");
                ShowChoices(choices with { Inventory = [eligibleInventory] }, initial: false);
                Require(SwapPicker("inventory").SelectedIndex == -1
                    && !IssuedElements(page).OfType<Button>().Any(b => b.AutomationId == "weapon-swap-review"),
                    "A missing selected ID must require a new choice rather than reseeding the default.");
                const string mountBlocker = "This mount has additional modifications or filters that need desktop authoring.";
                ShowChoices(choices with { Mounts = [choiceMount with { Blocker = mountBlocker }, laterMount] });
                Require(SwapPicker("mounted").SelectedIndex == 0 && SwapPicker("inventory").SelectedIndex == 0
                    && !Button(page, "review").IsEnabled && Shows(mountBlocker),
                    "The bounded initial search must keep the original first pair when the first mount is blocked.");
                SwapPicker("mounted").SelectedIndex = 2;
                SwapPicker("inventory").SelectedIndex = 4;
                Require(Button(page, "review").IsEnabled, "Later mounts must remain available for explicit eligible choices.");
                ShowChoices(swaps with { Inventory = [blockedInventory] });
                Require(SwapPicker("mounted").SelectedIndex == 0 && SwapPicker("inventory").SelectedIndex == 0
                    && !Button(page, "review").IsEnabled && Shows(blockedInventory.Blocker!),
                    "An all-blocked inventory must keep the original first pair and Core feedback.");
                foreach (var empty in new[] { swaps with { Mounts = [] }, swaps with { Inventory = [] } })
                {
                    ShowChoices(empty);
                    Require(!IssuedElements(page).OfType<Picker>().Any()
                        && Shows("A swap needs a weapon already in a mount and another owned weapon in character inventory. Author mount configurations in Windows first."),
                        "Empty mounted or inventory choices must retain the existing explanation.");
                }
                ShowChoices(swaps);
                Require(gear.Reads == readsBeforeChoices && gear.Previews == previewsBeforeChoices && gear.Commits == commitsBeforeChoices
                    && !IssuedElements(page).OfType<Button>().Any(b => b.AutomationId == "weapon-swap-confirm"),
                    "Initial choice, refresh and picker changes must not re-query, review or write.");
                RequireSameRewardDocument(before, new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!);
                Console.WriteLine("PASS eligible initial swap choice, exact-ID refresh, explicit blockers, bounded mount scope and empty choices without review/write");
                var limits = IssuedElements(page).OfType<Label>().Single(l => l.AutomationId == "weapon-swap-mount-limits");
                Require(cat.WeaponSwaps!.Mounts[0].AllowedCategories.All(limits.Text.Contains),
                    "The ordinary page must disclose the mount restrictions projected by Core.");
                var inventoryPicker = IssuedElements(page).OfType<Picker>().Single(p => p.AutomationId == "weapon-swap-inventory");
                inventoryPicker.SelectedIndex = 1;
                Require(!Button(page, "review").IsEnabled, "An incompatible owned weapon must not reach confirmation.");
                RequireSameRewardDocument(before, new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!);
                IssuedElements(page).OfType<Picker>().Single(p => p.AutomationId == "weapon-swap-inventory").SelectedIndex = 0;
                var owner = (OwnerContextStamp)frame.GetType().GetProperty("Owner")!.GetValue(frame)!;
                var choice = new CharacterOwnedWeaponSwapSelection(cat.WeaponSwaps!.Mounts[0].VehicleId, cat.WeaponSwaps.Mounts[0].MountId,
                    cat.WeaponSwaps.Mounts[0].Weapons[0].Id, cat.WeaponSwaps.Inventory[0].Id);
                var req = new CharacterCareerGearEquipmentRequest(runtime.Id, Guid.NewGuid(), new([]), "", false, WeaponSwap: choice);
                Require(CharacterCareerGearEquipmentTransaction.TryPlan(cat, req, out _), "Native source-bound plan unavailable.");
                Require(gear.Inner.Preview(owner, cat.Binding, req).Outcome == CharacterCareerGearEquipmentOutcome.Available, "Native source-bound preview unavailable.");
                var detachedReview = Button(page, "review");
                int previewsBeforeDetachedReview = gear.Previews;
                RefreshChoices();
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)detachedReview).SendClicked()));
                Require(gear.Previews == previewsBeforeDetachedReview
                    && !IssuedElements(page).OfType<Button>().Any(b => b.AutomationId == "weapon-swap-confirm"),
                    "A Review detached by an equivalent refresh must not preview or open confirmation.");
                await Click(page, "review");
                var detachedConfirm = Button(page, "confirm");
                int commitsBeforeDetachedConfirm = gear.Commits;
                RefreshChoices();
                var currentConfirm = Button(page, "confirm");
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)detachedConfirm).SendClicked()));
                Require(gear.Commits == commitsBeforeDetachedConfirm
                    && ReferenceEquals(Button(page, "confirm"), currentConfirm) && currentConfirm.IsEnabled,
                    "A Confirm detached by an equivalent refresh must not commit or invalidate the current review.");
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
                Require(!IssuedElements(page).OfType<Button>().Any(b => b.AutomationId == "weapon-swap-confirm"), "Stale review resurrected.");
                Console.WriteLine("PASS real Before Run stale confirmation invalidated before dispatch");
                await Click(page, "review");
                gear.LoseCommitReply = true;
                gear.HideLookup = true;
                await Click(page, "confirm");
                Require(gear.Commits == 1, "Confirmation must dispatch the swap exactly once.");
                Require(IssuedElements(page).OfType<Button>().Any(b => b.AutomationId == "weapon-swap-check"),
                    "A lost response must offer lookup instead of another confirmation.");
                Require(!IssuedElements(page).OfType<Label>().Any(label => label.AutomationId == "weapon-swap-confirmed-result"),
                    "An unknown outcome was shown as saved.");
                gear.HideLookup = false;
                await Click(page, "check");
                var confirmation = IssuedElements(page).OfType<Label>().Single(label => label.AutomationId == "weapon-swap-confirmed-result");
                Require(confirmation.Text.Contains(cat.WeaponSwaps!.Mounts[0].Weapons[0].Name)
                    && confirmation.Text.Contains(cat.WeaponSwaps.Inventory[0].Name),
                    "The saved result must identify both weapons from the original swap.");
                Require(!IssuedElements(page).OfType<Label>().Any(label =>
                    label.Text == Sr5CareerFlowStrings.Text("Your equipment changed. Choose the weapon again to review this swap.")),
                    "Refreshing the confirmed swap reported a stale choice.");
                Require(gear.Commits == 1, "Recovery must look up the original swap without replaying it.");
                Console.WriteLine("PASS normal wizard entry, incompatible choice, lost-response lookup and exactly one commit");
                var after = new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!;
                Require(after.ContentRevision == before.ContentRevision + 1 && after.SavedRevision == after.ContentRevision,
                    "Native swap did not persist once: " + string.Join(" | ", IssuedElements(page).OfType<Label>().Select(x => x.Text)));
                var beforeXml = XDocument.Parse(before.Document.Content); var afterXml = XDocument.Parse(after.Document.Content);
                var originalMounted = beforeXml.Descendants("weaponmount").Single().Element("weapons")!.Elements().Single();
                var incoming = beforeXml.Root!.Element("weapons")!.Elements().First();
                Require(XNode.DeepEquals(incoming, afterXml.Descendants("weaponmount").Single().Element("weapons")!.Elements().Single()), "Mounted subtree changed.");
                Require(XNode.DeepEquals(originalMounted, afterXml.Root!.Element("weapons")!.Elements().First()), "Returned subtree changed.");
                Require(beforeXml.Root!.Element("nuyen")!.Value == afterXml.Root!.Element("nuyen")!.Value, "Swap charged Nuyen.");
                IssuedPageLifecycle(page, "OnDisappearing");
                var reopened = await Open();
                Require(IssuedElements(reopened.Page).OfType<Picker>().First().Items.Any(x => x.Contains(incoming.Element("name")!.Value)), "Reopened page did not read the installed record.");
                RequireSameRewardDocument(after, new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!);
                Console.WriteLine("PASS real retained-rules Core journal confirm, single revision, unchanged costs, full records and page reopen");
                IssuedPageLifecycle(reopened.Page, "OnDisappearing");

                // Use the original eligible fixture; returning the previous weapon
                // need not be allowed by every mount's incoming-model restrictions.
                await runtime.LoadRunnerAsync(import.ToString(SaveOptions.DisableFormatting));
                await runtime.Coordinator.SwitchWorkspaceAsync(runtime.Coordinator.State.OpenWorkspaces.Single(x => x.Id == runtime.Id));
                var beforeSuccess = new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!;
                var successRoute = await Open();
                var successPage = successRoute.Page;
                var frameField = typeof(Sr5BeforeRunWeaponSwapPage).GetField("_frame", BindingFlags.Instance | BindingFlags.NonPublic)!;
                var successFrame = (Sr5BeforeRunGearFrame)frameField.GetValue(successPage)!;
                await Click(successPage, "review");
                var successReview = (CharacterCareerGearEquipmentCommand)typeof(Sr5BeforeRunWeaponSwapPage)
                    .GetField("_review", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(successPage)!;
                var successPlan = successReview.WeaponSwap!;
                var consumedConfirm = Button(successPage, "confirm");
                int commitsBeforeSuccess = gear.Commits, readsBeforeSuccess = gear.Reads;
                int immediateRepaints = 0, busyRepaints = 0;
                bool busyDisplaySafe = true;
                void RepaintDuringConfirm(object? sender, EventArgs args)
                {
                    if (runtime.Coordinator.IsBeforeRunGearCurrent(successFrame)) return;
                    // Exercise both the transient busy state and the clean successor
                    // synchronously inside Changed, before Commit returns to Confirm.
                    bool busy = runtime.Coordinator.State.IsBusy;
                    if (!busy && !runtime.Coordinator.IsBeforeRunGearCurrent(successFrame, requireRevision: false)) return;
                    typeof(Sr5BeforeRunWeaponSwapPage).GetMethod("Refresh", BindingFlags.Instance | BindingFlags.NonPublic)!
                        .Invoke(successPage, null);
                    if (busy)
                    {
                        busyRepaints++;
                        busyDisplaySafe &= IssuedElements(successPage).Any(x => x.AutomationId == "weapon-swap-progress")
                            && !IssuedElements(successPage).Any(x => x is Picker or Microsoft.Maui.Controls.Button
                                || x.AutomationId == "weapon-swap-confirmed-result");
                    }
                    else immediateRepaints++;
                }
                var body = (VerticalStackLayout)((ScrollView)successPage.Content!).Content!;
                bool immediateFeedback = false;
                void ObserveProgress(object? sender, ElementEventArgs args)
                {
                    if (args.Element is ActivityIndicator { AutomationId: "weapon-swap-progress", IsRunning: true }
                        && gear.Commits == commitsBeforeSuccess) immediateFeedback = true;
                }
                body.ChildAdded += ObserveProgress;
                runtime.Coordinator.Changed += RepaintDuringConfirm;
                try { await Click(successPage, "confirm"); }
                finally
                {
                    runtime.Coordinator.Changed -= RepaintDuringConfirm;
                    body.ChildAdded -= ObserveProgress;
                }
                Require(immediateFeedback, "Confirm must show progress before committing the swap.");
                await ui.DrainDispatchedAsyncVoidAsync();
                Require(busyRepaints > 0 && busyDisplaySafe,
                    "The busy overview must show progress with no action or result while Confirm reloads the same runner.");
                Require(immediateRepaints > 0, "SETUP: successful Confirm must repaint immediately after its own revision advances.");
                Require(gear.Commits == commitsBeforeSuccess + 1 && gear.Reads == readsBeforeSuccess + 1,
                    "Successful Confirm must commit once and automatically reload once without a Reload gesture.");
                var successResult = IssuedElements(successPage).OfType<Label>()
                    .Single(label => label.AutomationId == "weapon-swap-confirmed-result");
                Require(successResult.Text.Contains(successPlan.Mounted.Name) && successResult.Text.Contains(successPlan.Inventory.Name),
                    "Immediate Changed repaint must preserve the saved result and both reviewed weapon names.");
                var refreshedFrame = (Sr5BeforeRunGearFrame)frameField.GetValue(successPage)!;
                Require(refreshedFrame.Owner == successFrame.Owner && refreshedFrame.Selection.SameSelection(successFrame.Selection)
                    && runtime.Coordinator.IsBeforeRunGearCurrent(refreshedFrame)
                    && refreshedFrame.Retained is null && refreshedFrame.Blocker is null,
                    "Automatic reload must retain the exact owner and runner at the newly saved revision.");
                var refreshedSwaps = refreshedFrame.Catalog!.WeaponSwaps!;
                Require(refreshedSwaps.Mounts.Single(m => m.VehicleId == successPlan.Mount.VehicleId && m.MountId == successPlan.Mount.MountId)
                        .Weapons.Any(w => w.Id == successPlan.Inventory.Id)
                    && refreshedSwaps.Inventory.Any(w => w.Id == successPlan.Mounted.Id),
                    "Automatic reload must display the installed and returned owned records in their saved locations.");
                Require(!IssuedElements(successPage).OfType<Button>().Any(b => b.AutomationId is "weapon-swap-reload" or "weapon-swap-confirm" or "weapon-swap-check")
                    && !IssuedElements(successPage).OfType<Label>().Any(label =>
                        label.Text == Sr5CareerFlowStrings.Text("Your equipment changed. Choose the weapon again to review this swap.")),
                    "Successful Confirm must finish with its saved result, without stale-choice or manual-recovery guidance.");
                var successfulSave = new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!;
                Require(successfulSave.ContentRevision == beforeSuccess.ContentRevision + 1 && successfulSave.SavedRevision == successfulSave.ContentRevision,
                    "Successful Confirm must persist exactly one new saved revision.");
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)consumedConfirm).SendClicked()));
                Require(gear.Commits == commitsBeforeSuccess + 1 && gear.Reads == readsBeforeSuccess + 1
                    && IssuedElements(successPage).OfType<Label>().Any(label => label.AutomationId == "weapon-swap-confirmed-result"),
                    "The consumed Confirm must not replay, reload or discard its saved result.");
                RequireSameRewardDocument(successfulSave, new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!);
                Console.WriteLine("PASS immediate Changed during real Confirm preserves both names, exact runner, automatic reload and one saved swap");
                IssuedPageLifecycle(successPage, "OnDisappearing");
                GC.KeepAlive(navigation); GC.KeepAlive(parentNavigation); GC.KeepAlive(reopened); GC.KeepAlive(successRoute);
            }
            finally { Application.Current = previousApplication; }
        });
    }
}
