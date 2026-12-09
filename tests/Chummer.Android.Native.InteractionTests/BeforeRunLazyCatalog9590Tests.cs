using System.Xml.Linq;
using Chummer.Infrastructure.Workspaces;
using Microsoft.Extensions.DependencyInjection;
using System.Reflection;
using Chummer.Android.Native;
using Chummer.Application.Characters;
using Chummer.Application.Owners;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;
using Chummer.Presentation.Overview;
using Microsoft.Maui.Controls;

internal static partial class AfterRunAuthorityHarness
{
    // Managed MAUI lifecycle/input regression. Core reads the saved physical records;
    // the real page renders and handles Picker.SelectedIndexChanged (no emulator).
    public static async Task RunBeforeRunRccSavedCopyPickerAsync(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            Guid consoleId = Guid.Parse("10000000-0000-4000-8000-000000000001");
            Guid emptyConsoleId = Guid.Parse("10000000-0000-4000-8000-000000000002");
            Guid firstId = Guid.Parse("20000000-0000-4000-8000-000000000001");
            Guid secondId = Guid.Parse("20000000-0000-4000-8000-000000000002");
            foreach (bool withDrone in new[] { false, true })
            {
                using var gear = new LoadoutGear10819();
                await using var runtime = new NativeRewardRuntime(contentRoot,
                    retainedRuleSources: true, beforeRunGearService: gear);
                gear.Inner = runtime.Services.GetRequiredService<ICharacterCareerGearEquipmentService>();
                await runtime.Coordinator.InitializeAsync();
                await runtime.LoadRunnerAsync(RccSavedCopyFixture(withDrone));
                await runtime.Coordinator.SwitchWorkspaceAsync(runtime.Coordinator.State.OpenWorkspaces.Single(x => x.Id == runtime.Id));
                var store = new FileWorkspaceStore(runtime.StateDirectory);
                var before = store.Get(runtime.Id).Value!;

                // Use the existing parent loader and the page's ordinary appearance,
                // rather than invoking a replacement renderer or mocking MAUI controls.
                var parent = new Sr5TableWizardPage(runtime.Coordinator, Sr5TableWizardLane.BeforeRun);
                var parentNavigation = new NavigationPage(parent);
                var entry = runtime.Coordinator.CaptureBeforeRunEntry()!;
                await (Task)typeof(Sr5TableWizardPage).GetMethod("LoadBeforeRunConditionMonitorAsync",
                    BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(parent, [entry, 0L, CancellationToken.None])!;
                var frame = (Sr5BeforeRunGearFrame)typeof(Sr5TableWizardPage).GetField("_beforeRunGear",
                    BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(parent)!;
                var page = new Sr5BeforeRunAutosoftPage(runtime.Coordinator, frame);
                var navigation = new NavigationPage(page);
                await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
                object? Field(string name) => typeof(Sr5BeforeRunAutosoftPage).GetField(name,
                    BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page);
                Picker? Find(string id) => IssuedElements(page).OfType<Picker>()
                    .SingleOrDefault(p => p.AutomationId == "drone-autosoft-" + id);
                string Labels() => string.Join("|", IssuedElements(page).OfType<Label>().Select(l => l.Text));
                void Unchanged()
                {
                    Require(Field("_review") is null && Field("_rccReview") is null && gear.Commits == 0,
                        "Inspecting saved RCC copies must not create an equipment/applicability review or commit.");
                    RequireSameRewardDocument(before, store.Get(runtime.Id).Value!);
                }

                Find("task")!.SelectedIndex = 1;
                var current = ((Sr5BeforeRunGearFrame)Field("_frame")!).Catalog!.Autosofts!;
                var console = current.Consoles!.Single(c => c.Id == consoleId);
                Require(console.Blocker is null && console.DeviceRating == 5 && console.DataProcessing == 5 && console.ProgramSlots == 5
                    && console.Copies.Select(c => c.Id).SequenceEqual(new[] { firstId, secondId })
                    && console.Copies.All(c => c.Name == "Clearsight Autosoft" && c.Rating == 3),
                    "SETUP: Core must recognize a real RCC and both distinct saved copies of the same paid autosoft: "
                    + System.Text.Json.JsonSerializer.Serialize(console));
                Require(current.Drones.Count == (withDrone ? 1 : 0), "SETUP: Unexpected owned drone count.");
                foreach (int index in new[] { 1, 0 })
                {
                    var picker = Find("rcc-copy");
                    Require(picker is { IsEnabled: true } && picker.Items.Count == 2,
                        "Saved RCC copy picker must expose both physical copies even with zero owned drones.");
                    Require(picker!.Items[0].Contains(firstId.ToString("D"))
                        && picker.Items[1].Contains(secondId.ToString("D")),
                        "Identical-name copies must retain their complete physical IDs in the rendered picker.");
                    picker.SelectedIndex = index;
                    Guid expected = index == 0 ? firstId : secondId;
                    Require(Equals(Field("_consoleCopy"), expected) && Find("rcc-copy")!.SelectedIndex == index,
                        "The real picker callback must preserve the selected physical copy across refresh.");
                    Require((Find("rcc-drone") is not null) == withDrone
                        && IssuedElements(page).OfType<Button>().Any(b => b.AutomationId == "drone-autosoft-rcc-review" && b.IsEnabled) == withDrone,
                        "Applicability requires an owned drone; copies alone must not expose its selector/review action.");
                    if (!withDrone)
                        Require(Field("_selectedDrone") is null && Labels().Contains(Sr5CareerFlowStrings.Text("No owned drone is available.")),
                            "Copy inspection must preserve the localized no-drone guard.");
                    Unchanged();
                }
                Find("rcc")!.SelectedIndex = current.Consoles.ToList().FindIndex(c => c.Id == emptyConsoleId);
                Require(Find("rcc-copy") is null && Find("rcc-drone") is null
                    && Labels().Contains(Sr5CareerFlowStrings.Text("No autosoft is saved directly under this RCC. Inventory and drone-local copies are not shared copies. Manage RCC assignments on Windows.")),
                    "An empty saved console must keep its empty-copy message without exposing copy/drone controls.");
                Unchanged();
                IssuedPageLifecycle(page, "OnDisappearing");
                GC.KeepAlive(navigation);
                GC.KeepAlive(parentNavigation);
                Console.WriteLine($"PASS managed MAUI saved RCC copies: drones={current.Drones.Count}; both IDs selectable; empty console; zero reviews/commits; saved document unchanged.");
            }
        });
    }

    private static string RccSavedCopyFixture(bool withDrone)
    {
        // Saved, individually paid records, not generated programs or a quantity stack.
        var root = XElement.Parse("""
            <character><name>RCC copy picker regression</name><gameedition>SR5</gameedition>
            <settings>223a11ff-80e0-428b-89a9-6ef1c243b8b6</settings><metatype>Human</metatype><buildmethod>Priority</buildmethod>
            <createdversion>5.225.0</createdversion><appversion>5.225.0</appversion><created>True</created><karma>30</karma><nuyen>1000</nuyen>
            <gears>
              <gear>
                <guid>10000000-0000-4000-8000-000000000001</guid><sourceid>c8642e4c-6d1e-4338-8a7b-dd63c866a485</sourceid>
                <name>Vulcan Liegelord</name><category>Rigger Command Consoles</category><rating>0</rating><qty>1</qty><cost>66000</cost>
                <devicerating>5</devicerating><dataprocessing>5</dataprocessing><programlimit>5</programlimit><equipped>True</equipped>
                <children>
                  <gear>
                    <guid>20000000-0000-4000-8000-000000000001</guid><sourceid>149a8dd2-dfef-473f-94a4-1bdd77e4f855</sourceid>
                    <name>Clearsight Autosoft</name><category>Autosofts</category><rating>3</rating><qty>1</qty><cost>1500</cost>
                    <equipped>False</equipped><extra/><notes>first paid physical copy</notes>
                  </gear>
                  <gear>
                    <guid>20000000-0000-4000-8000-000000000002</guid><sourceid>149a8dd2-dfef-473f-94a4-1bdd77e4f855</sourceid>
                    <name>Clearsight Autosoft</name><category>Autosofts</category><rating>3</rating><qty>1</qty><cost>1500</cost>
                    <equipped>False</equipped><extra/><notes>second paid physical copy</notes>
                  </gear>
                </children>
              </gear>
              <gear>
                <guid>10000000-0000-4000-8000-000000000002</guid><sourceid>c8642e4c-6d1e-4338-8a7b-dd63c866a485</sourceid>
                <name>Vulcan Liegelord</name><category>Rigger Command Consoles</category><rating>0</rating><qty>1</qty><cost>66000</cost>
                <devicerating>5</devicerating><dataprocessing>5</dataprocessing><programlimit>5</programlimit><equipped>True</equipped><children/>
              </gear>
            </gears>
            <vehicles/><contacts/><expenses/><improvements/><notes>Preserve unrelated runner data.</notes></character>
            """);
        if (withDrone) root.Element("vehicles")!.Add(XElement.Parse("""
            <vehicle><guid>30000000-0000-4000-8000-000000000001</guid><sourceid>d187e9f7-b308-426f-ac35-957ba601c70c</sourceid>
            <name>MCT Fly-Spy (Minidrone)</name><category>Drones: Mini</category><pilot>3</pilot><body>1</body><gears/><weapons/></vehicle>
            """));
        return root.ToString(SaveOptions.DisableFormatting);
    }

    // Exercise the real base appearance before the child is the stack top. The
    // existing direct Prepare test does not model Android's PushAsync ordering.
    public static async Task RunBeforeRunNavigation9597Async(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            using var sustained = new DelayedSustainedRead9590();
            var gear = new CountingGearRead9590();
            await using var runtime = new NativeRewardRuntime(contentRoot,
                sustainedSpellService: sustained, beforeRunGearService: gear);
            await runtime.Coordinator.InitializeAsync();
            await runtime.LoadRunnerAsync();
            await runtime.Coordinator.SwitchWorkspaceAsync(runtime.Coordinator.State.OpenWorkspaces.Single(x => x.Id == runtime.Id));
            var entry = typeof(RunnerSessionCoordinator).GetMethod("CaptureBeforeRunEntry", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(runtime.Coordinator, null) ?? throw new InvalidOperationException("Saved Before Run entry unavailable.");
            var parent = new Sr5TableWizardPage(runtime.Coordinator, Sr5TableWizardLane.BeforeRun);
            var parentNavigation = new NavigationPage(parent);
            await (Task)typeof(Sr5TableWizardPage).GetMethod("LoadBeforeRunConditionMonitorAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(parent, [entry, 0L, CancellationToken.None])!;
            object Frame(string name) => typeof(Sr5TableWizardPage).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(parent)!;
            foreach (Type pageType in new[] { typeof(Sr5BeforeRunGearPage), typeof(Sr5BeforeRunLoadoutsPage), typeof(Sr5BeforeRunSustainedSpellsPage) })
            {
                object[] arguments = pageType == typeof(Sr5BeforeRunGearPage)
                    ? [runtime.Coordinator, Frame("_beforeRunGear"), null!]
                    : [runtime.Coordinator, Frame(pageType == typeof(Sr5BeforeRunLoadoutsPage) ? "_beforeRunGear" : "_beforeRunSustainedSpells")];
                var page = (NativePageBase)Activator.CreateInstance(pageType, BindingFlags.Instance | BindingFlags.NonPublic, null, arguments, null)!;
                var navigation = new NavigationPage(page);
                // Navigation is not yet published to this destination when appearance runs.
                await navigation.PushAsync(new ContentPage());
                int Reads() => pageType == typeof(Sr5BeforeRunSustainedSpellsPage) ? sustained.Reads : gear.Reads;
                int before = Reads();
                Task Appear() => ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing"));
                Task Complete() => (Task?)pageType.GetMethod("CompleteInitialNavigationAsync", BindingFlags.Instance | BindingFlags.NonPublic)
                    ?.Invoke(page, null) ?? Task.CompletedTask;
                try
                {
                    await JoinIssuedPageAsync(Appear());
                    Require(Reads() == before, "A child that is not top must not read another page's catalog.");
                    long appearance = IssuedPageField<long>(page, "_appearanceGeneration");
                    Require(appearance == 1, "SETUP: expected one actual appearance before stack publication.");
                    await navigation.PopAsync();
                    Require(IssuedPageField<long>(page, "_appearanceGeneration") == appearance,
                        "SETUP: publishing the stack must not synthesize another appearance.");
                    if (pageType == typeof(Sr5BeforeRunSustainedSpellsPage)) sustained.BlockNextRead();
                    Task completion = Complete();
                    Task duplicate = Complete();
                    if (pageType == typeof(Sr5BeforeRunSustainedSpellsPage))
                    {
                        await sustained.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                        Require(Reads() == before + 1, "Pending navigation completions must share one read.");
                        Button cancel = IssuedElements(page).OfType<Button>().Single(x => x.AutomationId == "sustained5111-cancel-work");
                        ((IButtonController)cancel).SendClicked();
                        await Task.WhenAll(completion, duplicate).WaitAsync(TimeSpan.FromSeconds(1));
                        Require(!sustained.Returned.Task.IsCompleted, "Navigation completion must not wait for canceled Core read.");
                        string labels = string.Join("|", IssuedElements(page).OfType<Label>().Select(x => x.Text));
                        sustained.Release();
                        await sustained.Returned.Task.WaitAsync(TimeSpan.FromSeconds(5));
                        await Task.Yield(); await Task.Yield();
                        Require(labels == string.Join("|", IssuedElements(page).OfType<Label>().Select(x => x.Text)),
                            "A late initial read must not repaint the canceled page.");
                    }
                    else await Task.WhenAll(completion, duplicate);
                    Require(Reads() == before + 1,
                        "Initial navigation must load exactly one destination catalog after stack publication: " + pageType.Name);
                    await Complete();
                    Require(Reads() == before + 1, "Repeated completion must not reload, including after cancellation.");
                    IssuedPageLifecycle(page, "OnDisappearing");
                    await Complete();
                    Require(Reads() == before + 1, "A departed initial completion must not read.");
                    await JoinIssuedPageAsync(Appear());
                    Require(Reads() == before + 2, "An ordinary return must perform its new appearance read.");
                    await Complete();
                    Require(Reads() == before + 2, "Old navigation completion must not reload a new appearance.");
                    Require(!IssuedElements(page).OfType<Button>().Any(x => x.AutomationId is "gear1946-confirm" or "sustained5111-confirm"),
                        "Navigation must not issue a mutation permit.");
                    Console.WriteLine("PASS navigation ordering: " + pageType.Name + "; one read, stale/duplicate completion refused, normal return reloads.");
                }
                finally
                {
                    sustained.Release();
                    IssuedPageLifecycle(page, "OnDisappearing");
                    GC.KeepAlive(navigation);
                }
            }
            Require(gear.Mutations == 0 && sustained.Mutations == 0
                && runtime.Coordinator.State.ContentRevision == 1 && runtime.Coordinator.State.SavedRevision == 1,
                "Navigation and canceled reads must preserve the saved runner.");
            GC.KeepAlive(parentNavigation);
            Console.WriteLine("PASS Before Run navigation: real appearance ordering, deduplicated reads, cancellation and unchanged saved state.");
        });
    }

    public static async Task RunBeforeRunLazyCatalog9590Async(string contentRoot)
    {
        using var ui = new IssuedPageUiContext();
        await ui.RunAsync(async () =>
        {
            using var sustained = new DelayedSustainedRead9590();
            var gear = new CountingGearRead9590();
            await using var runtime = new NativeRewardRuntime(contentRoot,
                sustainedSpellService: sustained, beforeRunGearService: gear);
            await runtime.Coordinator.InitializeAsync();
            await runtime.LoadRunnerAsync();
            await runtime.Coordinator.SwitchWorkspaceAsync(runtime.Coordinator.State.OpenWorkspaces.Single(x => x.Id == runtime.Id));
            var entry = typeof(RunnerSessionCoordinator).GetMethod("CaptureBeforeRunEntry", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(runtime.Coordinator, null) ?? throw new InvalidOperationException("Saved Before Run entry unavailable.");
            var parent = new Sr5TableWizardPage(runtime.Coordinator, Sr5TableWizardLane.BeforeRun);
            var parentNavigation = new NavigationPage(parent);
            await (Task)typeof(Sr5TableWizardPage).GetMethod("LoadBeforeRunConditionMonitorAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(parent, [entry, 0L, CancellationToken.None])!;
            Require(gear.Reads == 0 && sustained.Reads == 0,
                "Before Run must not load destination catalogs before the user opens them.");
            object Frame(string name) => typeof(Sr5TableWizardPage).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!
                .GetValue(parent) ?? throw new InvalidOperationException("Missing navigation frame: " + name);
            var gearFrame = Frame("_beforeRunGear");
            var sustainedFrame = Frame("_beforeRunSustainedSpells");
            foreach (object frame in new[] { gearFrame, sustainedFrame })
                Require(frame.GetType().GetProperty("Catalog")!.GetValue(frame) is null,
                    "Navigation frames must carry no preloaded catalog or mutation authority.");
            foreach (Type pageType in new[] { typeof(Sr5BeforeRunGearPage), typeof(Sr5BeforeRunLoadoutsPage), typeof(Sr5BeforeRunSustainedSpellsPage) })
            {
                object[] arguments = pageType == typeof(Sr5BeforeRunGearPage)
                    ? [runtime.Coordinator, gearFrame, null!]
                    : [runtime.Coordinator, pageType == typeof(Sr5BeforeRunLoadoutsPage) ? gearFrame : sustainedFrame];
                var destination = (Page)Activator.CreateInstance(pageType, BindingFlags.Instance | BindingFlags.NonPublic,
                    null, arguments, null)!;
                var navigation = new NavigationPage(destination);
                try
                {
                    await (Task)pageType.GetMethod("PrepareForAppearanceRefreshAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
                        .Invoke(destination, [CancellationToken.None])!;
                    Require(!IssuedElements(destination).OfType<Button>().Any(x => x.AutomationId is
                        "gear1946-confirm" or "sustained5111-confirm" or "sustained5111-preview"),
                        "Unavailable destination reads must not expose confirmation or preview.");
                }
                finally
                {
                    pageType.GetMethod("OnDisappearing", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(destination, null);
                    GC.KeepAlive(navigation);
                }
            }
            Require(gear.Reads == 2 && sustained.Reads == 1,
                "Each destination must read its current catalog exactly when opened.");
            Require(gear.Mutations == 0 && sustained.Mutations == 0
                && runtime.Coordinator.State.ContentRevision == 1 && runtime.Coordinator.State.SavedRevision == 1,
                "Read-only navigation must preserve the saved runner.");
            typeof(Sr5TableWizardPage).GetMethod("OnDisappearing", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(parent, null);
            GC.KeepAlive(parentNavigation);
            Console.WriteLine("PASS Before Run: no eager catalog reads; all three destinations load on appearance; no mutation.");
        });
    }

    private sealed class CountingGearRead9590 : ICharacterCareerGearEquipmentService
    {
        public int Reads;
        public int Mutations;
        public CharacterCareerGearEquipmentReadResult Read(OwnerContextStamp owner, CharacterWorkspaceId workspace)
        {
            Interlocked.Increment(ref Reads);
            return new(CharacterCareerGearEquipmentOutcome.Unavailable);
        }
        public CharacterCareerGearEquipmentPreviewResult Preview(OwnerContextStamp owner,
            CharacterCareerGearEquipmentBinding displayed, CharacterCareerGearEquipmentRequest request)
            => throw new InvalidOperationException("Unexpected gear preview.");
        public CharacterCareerGearEquipmentResult Commit(OwnerContextStamp owner, CharacterCareerGearEquipmentCommand command,
            CancellationToken cancellationToken = default)
        {
            Mutations++;
            throw new InvalidOperationException("Unexpected gear commit.");
        }
        public CharacterCareerGearEquipmentResult Lookup(OwnerContextStamp owner, string originalOwnerId, bool trustedLocalOwner,
            CharacterWorkspaceId workspace, Guid operationId, string commandDigest, string incarnationId, string slotGeneration)
            => throw new InvalidOperationException("Unexpected gear lookup.");
    }
}
