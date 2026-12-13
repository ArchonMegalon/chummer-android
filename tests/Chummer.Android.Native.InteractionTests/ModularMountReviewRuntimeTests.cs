using System.Xml.Linq;
using Chummer.Contracts.Owners;
using Chummer.Infrastructure.Workspaces;
using Chummer.Android.Native;
using Microsoft.Maui.Controls;

internal static partial class AfterRunAuthorityHarness
{
    internal static async Task RunModularMountReviewAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            var owners = new ControlledLinkedOwner();
            await using var runtime = new NativeRewardRuntime(contentRoot, linkedOwners: owners);
            const string handId = "e8c4de12-b685-47b6-a132-029b15823537";
            const string spareId = "10a28f27-9290-432a-ab3c-91b6f65214b5";
            const string mountId = "db1bc905-952b-4383-81df-9e7a70bedceb";
            string xml = $"""
                <character><name>Modular mount runner</name><gameedition>SR5</gameedition>
                <settings>497f868a-962a-45d6-8e1f-571088607fd7</settings>
                <metatype>Human</metatype><buildmethod>Priority</buildmethod>
                <createdversion>5.225.0</createdversion><appversion>5.225.0</appversion>
                <created>True</created><karma>30</karma><nuyen>1000</nuyen><improvements/>
                <cyberwares>
                  <cyberware><guid>{handId}</guid><sourceid>f34449f5-e7e4-4c73-ac0a-52629b25066e</sourceid>
                    <name>Obvious Hand, Modular</name><category>Cyberlimb</category><plugsintomodularmount>wrist</plugsintomodularmount>
                    <location>Left</location><grade>Standard</grade></cyberware>
                  <cyberware><guid>{spareId}</guid><sourceid>caab6000-8907-417d-acdb-8ba6cc2f6492</sourceid>
                    <name>Synthetic Hand, Modular</name><category>Cyberlimb</category><plugsintomodularmount>wrist</plugsintomodularmount>
                    <location>Left</location><grade>Standard</grade></cyberware>
                  <cyberware><guid>{mountId}</guid><sourceid>4f7794ce-fd49-48f2-bde7-3501b1799814</sourceid>
                    <name>Modular Connector, Wrist</name><category>Cyberlimb</category><hasmodularmount>wrist</hasmodularmount>
                    <blocksmounts>wrist,elbow,shoulder</blocksmounts>
                    <location>Left</location><grade>Standard</grade></cyberware>
                </cyberwares><contacts/><expenses/></character>
                """;
            await runtime.LoadRunnerAsync(xml);
            var store = new FileWorkspaceStore(runtime.StateDirectory);
            var original = store.Get(runtime.Id).Value!;
            var coordinator = runtime.Coordinator;
            var projected = Chummer.Application.Characters.CharacterModularCyberware.ReviewIncludingReplacements(
                original.Document.Content, Guid.Parse(handId), runtime.SourceResolver);
            Require(projected.Targets.Any(t => t.MountId == Guid.Parse(mountId)), "Core fixture has no compatible connector.");
            var editor = await coordinator.PrepareCyberwareModularMountAsync(Guid.Parse(handId));
            Require(editor is not null && editor.Review.Targets.Any(t => t.MountId == Guid.Parse(mountId)),
                "Core did not offer the owned wrist connector.");
            var navigation = new NavigationPage(new ContentPage());
            var window = new Window(navigation);
            async Task<CyberwareModularMountPage> Open(string moduleId = handId)
            {
                var current = await coordinator.PrepareCyberwareModularMountAsync(Guid.Parse(moduleId));
                Require(current is not null, "Current owned modular hand is unavailable.");
                var page = new CyberwareModularMountPage(coordinator, current!);
                await navigation.PushAsync(page, false);
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                return page;
            }
            Button Button(Page page, string id) => IssuedElements(page).OfType<Button>().Single(b => b.AutomationId == "cyberware-modular-mount-" + id);
            void Click(Button b) => ((IButtonController)b).SendClicked();

            var page = await Open();
            Click(Button(page, "review"));
            Require(IssuedElements(page).OfType<Label>().Any(l => l.Text?.Contains("Modular Connector, Wrist") == true),
                "Review omitted the chosen connector.");
            Click(Button(page, "cancel"));
            RequireSameRewardDocument(original, store.Get(runtime.Id).Value!);
            Click(Button(page, "review"));
            var confirm = Button(page, "confirm");
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => Click(confirm)));
            var saved = new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!;
            var character = XDocument.Parse(saved.Document.Content).Root!;
            var connector = character.Element("cyberwares")!.Elements("cyberware").Single(w => w.Element("guid")?.Value == mountId);
            Require(connector.Element("children")?.Elements("cyberware").Single().Element("guid")?.Value == handId
                && saved.ContentRevision == original.ContentRevision + 1 && saved.SavedRevision == saved.ContentRevision
                && character.Element("nuyen")?.Value == "1000", "Confirmed mount failed durable single-revision reopen.");
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => Click(confirm)));
            RequireSameRewardDocument(saved, store.Get(runtime.Id).Value!);

            page = await Open(spareId);
            var picker = IssuedElements(page).OfType<Picker>().Single();
            Require(picker.SelectedIndex == -1, "An occupied connector was selected without player input.");
            picker.SelectedIndex = 0;
            Click(Button(page, "review"));
            Require(IssuedElements(page).OfType<Label>().Any(l => l.Text?.Contains("Obvious Hand, Modular") == true),
                "Replacement review did not identify the hand returning to inventory.");
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => Click(Button(page, "confirm"))));
            var swapped = new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!;
            XElement Inventory(string content) => XDocument.Parse(content).Root!.Element("cyberwares")!;
            bool Owned(XElement inventory, string id) => inventory.Elements("cyberware").Any(item => item.Element("guid")?.Value == id);
            var inventory = Inventory(swapped.Document.Content);
            Require(Owned(inventory, handId) && !Owned(inventory, spareId)
                && inventory.Elements("cyberware").Single(w => w.Element("guid")?.Value == mountId)
                    .Element("children")?.Elements("cyberware").Single().Element("guid")?.Value == spareId
                && swapped.ContentRevision == saved.ContentRevision + 1 && swapped.SavedRevision == swapped.ContentRevision,
                "Reopened workspace lost the installed or displaced hand.");

            page = await Open(spareId);
            Click(Button(page, "review"));
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => Click(Button(page, "confirm"))));
            var detached = new FileWorkspaceStore(runtime.StateDirectory).Get(runtime.Id).Value!;
            inventory = Inventory(detached.Document.Content);
            Require(Owned(inventory, handId) && Owned(inventory, spareId)
                && detached.ContentRevision == swapped.ContentRevision + 1 && detached.SavedRevision == detached.ContentRevision
                && XDocument.Parse(detached.Document.Content).Root?.Element("nuyen")?.Value == "1000",
                "Detaching failed to return the same hand to inventory without charging the runner.");

            page = await Open();
            Click(Button(page, "review"));
            var staleConfirm = Button(page, "confirm");
            owners.Set(new OwnerScope("different-modular-fixture-owner"));
            coordinator.SelectGroup(null);
            await Task.Yield();
            Require(!IssuedElements(page).OfType<Picker>().Any()
                && !IssuedElements(page).OfType<Button>().Any(b => b.AutomationId == "cyberware-modular-mount-confirm")
                && !IssuedElements(page).OfType<Label>().Any(l => l.Text?.Contains("Obvious Hand, Modular") == true),
                "The old runner remained visible after changing the active owner.");
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => Click(staleConfirm)));
            RequireSameRewardDocument(detached, store.Get(runtime.Id).Value!);
            window.Page = null;
        });
        Console.WriteLine("PASS modular mount: review, cancel, mount/replace/detach, save/reopen, repeated confirmation and account change");
    }
}
