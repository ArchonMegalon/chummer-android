using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Xml.Linq;
using Chummer.Android.Native;
using Chummer.Application.Characters;
using Chummer.Application.Content;
using Chummer.Application.Owners;
using Chummer.Application.Session;
using Chummer.Application.Workspaces;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Session;
using Chummer.Contracts.Workspaces;
using Chummer.Infrastructure.Workspaces;
using Chummer.Presentation;
using Chummer.Presentation.Overview;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Internals;
using Chummer.Android.Platform;

// Exercises actual MAUI controls and production coordinator/presenter. The optional
// harness assembly lets the bounded compiler recipe reuse the existing UI pump/runtime.
internal static class DroneAttackPreviewRuntimeTests
{
    private const BindingFlags Members = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
    public static async Task RunAsync(string contentRoot, string runnerXml, Assembly runtimeHarness)
    {
        string nativeBinary = typeof(Sr5TableWizardPage).Assembly.Location;
        Console.WriteLine("NATIVE BINARY " + nativeBinary + " SHA256 " + Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(nativeBinary))).ToLowerInvariant());
        runnerXml = WithCompatibleRcc(contentRoot, runnerXml);
        var harness = runtimeHarness.GetType("AfterRunAuthorityHarness", true)!;
        using var ui = (IDisposable)Activator.CreateInstance(harness.GetNestedType("IssuedPageUiContext", BindingFlags.NonPublic)!)!;
        await (Task)Call(ui, "RunAsync", (Func<Task>)(async () =>
        {
            foreach (string language in new[] { "en", "de", "es" })
            {
                var previousUi = CultureInfo.CurrentUICulture;
                var previousCulture = CultureInfo.CurrentCulture;
                try
                {
                    CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
                    CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(language);
                    await RunCaseAsync(harness, ui, contentRoot, runnerXml, language);
                }
                finally { CultureInfo.CurrentUICulture = previousUi; CultureInfo.CurrentCulture = previousCulture; }
            }
        }));
    }

    private static string WithCompatibleRcc(string contentRoot, string runnerXml)
    {
        var root = XElement.Parse(runnerXml);
        // This synthetic mundane runner owns no qualities. Career's exact graph
        // reader requires the saved declaration, including an explicit empty one.
        if (root.Element("qualities") is null) root.Add(new XElement("qualities"));
        foreach (string flag in new[] { "magenabled", "resenabled" })
            if (root.Element(flag) is null) root.Add(new XElement(flag, false));
        // The borrowed swap fixture also owns Fichetti/Ares source shapes outside
        // the current loadout grammar. This UI control fixture uses its existing,
        // source-supported Colt (Accuracy 7) in the Standard mount instead.
        // Original Ares refusal evidence is retained separately, not called a pass.
        var mounted = root.Element("vehicles")!.Element("vehicle")!.Element("weaponmounts")!.Element("weaponmount")!.Element("weapons")!;
        var ownedColt = root.Element("weapons")!.Elements("weapon")
            .Single(weapon => weapon.Element("sourceid")?.Value == "676660a2-3320-4b4a-acaf-f645f2ba6cd7");
        mounted.ReplaceNodes(new XElement(ownedColt));
        root.Element("weapons")!.RemoveNodes();
        var catalog = XDocument.Load(Path.Combine(contentRoot, "Chummer", "data", "gear.xml")).Root!.Element("gears")!;
        var source = catalog.Elements("gear").First(e => e.Element("category")?.Value == "Rigger Command Consoles");
        var settings = XDocument.Load(Path.Combine(contentRoot, "Chummer", "data", "settings.xml")).Root!.Element("settings")!
            .Elements("setting").Single(e => e.Element("id")?.Value == root.Element("settings")!.Value);
        string settingsXml = new XElement("settings", settings.Nodes()).ToString(SaveOptions.DisableFormatting);
        // Core's pure XML writers author the controlled saved inventory. The real
        // source review/confirmation below still establishes current Play authority.
        XElement SavedScalarGear(XElement definition, Guid id, int rating)
        {
            var request = new CharacterCareerGearPurchaseRequest(new CharacterWorkspaceId("synthetic-drone-preview"),
                Guid.Empty, Guid.Parse(definition.Element("id")!.Value), rating, 1, DateTime.UnixEpoch);
            object?[] arguments = [definition, request, settingsXml, null, id, null, null, null, null, null, null];
            bool built = (bool)typeof(CharacterCreationLegacySourceProjector).GetMethod("TryBuildCareerGearFromSource", BindingFlags.Static | BindingFlags.NonPublic)!
                .Invoke(null, arguments)!;
            Check(built, "Core could not author the synthetic saved gear row: " + arguments[10]);
            return XElement.Parse((string)arguments[5]!);
        }
        var savedTargeting = root.Element("vehicles")!.Element("vehicle")!.Element("gears")!.Elements("gear")
            .Single(e => e.Element("name")?.Value == "[Weapon] Targeting Autosoft");
        savedTargeting.SetElementValue("extra", ownedColt.Element("name")!.Value);
        // The source catalog's acquisition prompt is not a saved model selection.
        // Keep the answered extra/source identity; leave catalog bytes untouched.
        savedTargeting.Element("bonus")?.Element("selecttext")?.Remove();
        var targetingSource = new XElement(catalog.Elements("gear").Single(e => e.Element("id")?.Value == savedTargeting.Element("sourceid")!.Value));
        targetingSource.Element("bonus")!.Remove(); // The fixture already answered this catalog selector.
        var copy = SavedScalarGear(targetingSource, Guid.Parse("13333333-3333-4333-8333-333333333333"),
            int.Parse(savedTargeting.Element("rating")!.Value, CultureInfo.InvariantCulture));
        copy.SetElementValue("extra", savedTargeting.Element("extra")!.Value);
        copy.SetElementValue("parentid", "14444444-4444-4444-8444-444444444444");
        Check(CharacterCreationLegacySourceProjector.TryResolveIncludedGearSources(source.ToString(SaveOptions.DisableFormatting),
            catalog.Elements("gear"), out var included) && included is not null, "Core could not resolve the RCC's generated equipment.");
        object?[] treeArguments = [source, included, "14444444-4444-4444-8444-444444444444", 1, null, null];
        bool treeBuilt = (bool)typeof(CharacterCreationLegacySourceProjector).GetMethod("TryBuildIncludedTree", BindingFlags.Static | BindingFlags.NonPublic)!
            .Invoke(null, treeArguments)!;
        Check(treeBuilt, "Core could not author the saved RCC package.");
        var console = (XElement)treeArguments[4]!;
        console.Element("children")!.Add(copy);
        root.Element("gears")!.Add(console);
        return root.ToString(SaveOptions.DisableFormatting);
    }

    private static async Task RunCaseAsync(Type harness, object ui, string contentRoot, string runnerXml, string language)
    {
        using var application = new DronePreviewApplication();
        var accountType = harness.GetNestedType("ActualAccountFixture", BindingFlags.NonPublic)!;
        await using var accountOwner = new AsyncAccountOwner((IDisposable)accountType.GetConstructors(Members).Single().Invoke([null, null]));
        var accountService = DispatchProxy.Create<IAndroidAccountLinkService, DronePreviewAccountProxy>();
        var account = (DronePreviewAccountProxy)accountService;
        account.Inner = (IAndroidAccountLinkService)Get(accountOwner.Value, "Account");
        var owners = Activator.CreateInstance(harness.GetNestedType("ControlledLinkedOwner", BindingFlags.NonPublic)!)!;
        var client = DispatchProxy.Create<ISessionClient, DronePreviewSessionProxy>();
        var session = (DronePreviewSessionProxy)client;
        var gearService = DispatchProxy.Create<ICharacterCareerGearEquipmentService, DronePreviewGearProxy>();
        var gear = (DronePreviewGearProxy)gearService;
        var runtimeType = harness.GetNestedType("NativeRewardRuntime", BindingFlags.NonPublic)!;
        var constructor = runtimeType.GetConstructors().Single();
        var arguments = constructor.GetParameters().Select(p => p.Name switch
        {
            "contentRoot" => (object)contentRoot,
            "retainedRuleSources" => true,
            "beforeRunGearService" => gearService,
            "accountService" => accountService,
            "linkedOwners" => owners,
            "durablePlay" => true,
            "localPlayClientDecorator" => (Func<ISessionClient, ISessionClient>)(inner => { session.Inner = inner; return client; }),
            _ => p.DefaultValue
        }).ToArray();
        await using var runtime = (IAsyncDisposable)constructor.Invoke(arguments);
        var services = (IServiceProvider)Get(runtime, "Services");
        gear.Inner = services.GetRequiredService<ICharacterCareerGearEquipmentService>();
        var coordinator = (RunnerSessionCoordinator)Get(runtime, "Coordinator");
        Check(services.GetRequiredService<ISessionClient>().SupportsDurableLocalPlay,
            "Production durable Play service is missing.");
        await coordinator.InitializeAsync();
        await ((Task)harness.GetMethod("AccountStartupTask", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, [coordinator])!).WaitAsync(TimeSpan.FromSeconds(10));
        await (Task)Call(runtime, "LoadRunnerAsync", runnerXml);
        var id = (CharacterWorkspaceId)Get(runtime, "Id");
        await (Task)harness.GetMethod("ActivateSavedOwnedRuntimeAsync", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, [runtime, owners, 1L])!;
        var store = (FileWorkspaceStore)services.GetRequiredService<IWorkspaceStore>();
        var before = store.Get(id).Value!;
        var page = new Sr5TableWizardPage(coordinator, Sr5TableWizardLane.Playtime);
        application.Window.Page = new NavigationPage(page);
        var body = (VerticalStackLayout)Get(page, "_body");
        var panel = Get(page, "_durablePlay");
        Check(ReferenceEquals(page.GetParentWindow(), application.Window)
            && ReferenceEquals(application.Window.Parent, Application.Current)
            && ReferenceEquals(body.Dispatcher, ui), "Panel is not attached to its real application/window/dispatcher.");
        using var alerts = (IDisposable)Activator.CreateInstance(harness.GetNestedType("IssuedPageAlerts", BindingFlags.NonPublic)!,
            [page, application.Window, (Action<AlertArguments>)(args => args.SetResult(true))])!;
        await (Task)Call(alerts, "PreflightAsync");
        try
        {
            // Attaching the real Window can start MAUI appearance callbacks.
            // Join them before the isolated cancellation cases; never overlap an
            // unobserved page opening with a second explicit panel appearance.
            await (Task)Call(ui, "DrainDispatchedAsyncVoidAsync");
            Call(page, "OnDisappearing");
            await (Task)Call(ui, "DrainDispatchedAsyncVoidAsync");
            if (language == "en") await RunLifecycleRegressionAsync(panel, account, session);
            // Use the ordinary attached production page lifecycle, including initial Edge.
            Call(page, "OnDisappearing");
            await (Task)Call(ui, "BeginAsyncVoid", (Action)(() => Call(page, "OnAppearing")));
            await (Task)Call(ui, "DrainDispatchedAsyncVoidAsync");
            void Render() => Call(panel, "Render");
            void Diagnose(string stage)
            {
                var presenter = Field(panel, "_presenter") as Sr5LocalPlayPresenter;
                var screen = presenter?.Screen;
                Console.WriteLine($"UI DIAGNOSTIC {language} {stage}: visible={Field(panel, "_visible")}; working={Field(panel, "_working")}; context={Call(panel, "Capture") is not null}; presenter={presenter is not null}; busy={presenter?.IsBusy}; frame={screen?.Frame is not null}; current={screen?.Frame is { } frame && presenter!.IsCurrent(frame)}; play={screen?.Frame?.Snapshot.Play is not null}; pending={screen?.Pending is not null}; initialEdge={Field(panel, "_initialEdgeReview") is not null}");
                Console.WriteLine("UI MESSAGE " + screen?.Message);
                Console.WriteLine("UI SAFE PROJECTION " + screen?.ProjectionFailure?.Kind + ":" + screen?.ProjectionFailure?.Code);
                Console.WriteLine("UI CONTROLS " + string.Join(" | ", body.Children.OfType<VisualElement>().Select(v => $"{v.GetType().Name}:{v.AutomationId}:enabled={v.IsEnabled}")));
                Console.WriteLine("UI SYNTHETIC LABELS " + string.Join(" | ", body.Children.OfType<Label>().Select(l => l.Text)));
            }
            Button Button(string suffix)
            {
                var matches = body.Children.OfType<Button>().Where(b => b.AutomationId == "sr5-local-play-" + suffix).ToArray();
                if (matches.Length != 1)
                {
                    Diagnose("missing " + suffix);
                    throw new InvalidOperationException($"Expected one production control sr5-local-play-{suffix}; found {matches.Length}.");
                }
                return matches[0];
            }
            Picker Picker(string suffix) => body.Children.OfType<Picker>().Single(p => p.AutomationId == "sr5-local-play-drone-" + suffix);
            string Label(string suffix) => body.Children.OfType<Label>().Single(l => l.AutomationId == "sr5-local-play-drone-" + suffix).Text;
            bool Has(string suffix) => body.Children.OfType<VisualElement>().Any(v => v.AutomationId == "sr5-local-play-drone-" + suffix);
            async Task Click(Button button)
            {
                await (Task)Call(ui, "BeginAsyncVoid", (Action)(() => ((IButtonController)button).SendClicked()));
                await (Task)Call(ui, "DrainDispatchedAsyncVoidAsync");
            }
            void NoPreview() => Check(!Has("attack-preview") && !Has("roll"), "Unvalidated evidence exposed a preview or roll.");
            async Task ReadAndSelect()
            {
                await Click(Button("drone-read"));
                Picker("running").SelectedIndex = 1;
                Picker("range").SelectedIndex = 1;
            }

            var openAll = body.Children.OfType<Button>().SingleOrDefault(b => b.AutomationId == "sr5-local-play-open-all-actions");
            if (openAll is not null) await Click(openAll);
            Render(); NoPreview(); Diagnose("plain XML import");
            var refused = (Sr5LocalPlayPresenter)Get(panel, "_presenter");
            Check(refused.Screen.Frame is null
                && refused.Screen.ProjectionFailure?.Code == "session-initial-native-finalization-required"
                && !Has("read") && !body.Children.OfType<Button>().Any(b => b.AutomationId == "sr5-local-play-armor-load")
                && gear.Reads == 0 && session.Applies == 0,
                "A plain XML import invented native finalization or exposed current Play controls.");
            Check(store.Get(id).Value!.Document.Content == before.Document.Content
                && store.Get(id).Value!.ContentRevision == before.ContentRevision,
                "Refused Play initialization changed the saved runner.");
            Console.WriteLine($"PASS {language}: plain XML import refused with typed native-finalization reason, no current controls or mutation");

            // This is an imported fixture, not a natively finalized runner. Select,
            // capture, review and confirm its actual installed sources through the
            // production portable-rules path. Never forge finalization/history or
            // replace the projection returned by the real local session service.
            Call(page, "OnDisappearing");
            var sourceStore = (FileWorkspaceStore)services.GetRequiredService<IWorkspaceStore>();
            var ownerContext = (IOwnerContextLeaseAccessor)owners;
            var stamp = ownerContext.Capture();
            var sourceBridge = new WorkspaceRoamingRuleEnvironmentBridge(sourceStore, ownerContext,
                services.GetRequiredService<ICharacterSourceDataResolver>(), services.GetRequiredService<ICharacterFileQueries>());
            WorkspaceRoamingRuleEnvironmentExport CaptureSources()
            {
                try { return sourceBridge.Export(stamp, id); }
                catch (WorkspaceCurrentRuleEnvironmentUnavailableException error)
                {
                    throw new InvalidOperationException("Synthetic fixture source capture refused: " + string.Join(",", error.Blockers));
                }
            }
            string? admissionStage = null;
            using var admissionObserver = new System.Diagnostics.ActivityListener
            {
                ShouldListenTo = source => source.Name == "Chummer.Startup.Shell8910",
                Sample = (ref System.Diagnostics.ActivityCreationOptions<System.Diagnostics.ActivityContext> _) => System.Diagnostics.ActivitySamplingResult.AllData,
                ActivityStarted = activity => { if (activity.OperationName.StartsWith("admission-", StringComparison.Ordinal)) admissionStage = activity.OperationName; }
            };
            System.Diagnostics.ActivitySource.AddActivityListener(admissionObserver);
            using (var exported = CaptureSources())
            using (var review = sourceBridge.ReviewLocalCapture(stamp, exported))
            {
                // Read-only synthetic failure detail; it never substitutes for
                // the real review/confirmation result below or grants UI authority.
                if (review.Result.Outcome != WorkspaceContinuationRestoreOutcome.Available)
                {
                    string stage = (admissionStage ?? "profile").Replace("admission-execute-", "", StringComparison.Ordinal).Replace("-", "", StringComparison.Ordinal);
                    var domain = Enum.TryParse<CharacterCurrentRuleDomain>(stage, true, out var failedDomain) ? failedDomain : CharacterCurrentRuleDomain.Profile;
                    var selectedSources = services.GetRequiredService<ICharacterSourceDataResolver>();
                    var exportSources = selectedSources is ICharacterRetainedSettingsExportSource producer ? producer.ForCompleteSourceExport() : selectedSources;
                    if (exportSources is ICharacterCreationRuleSourceCapture collector
                        && collector.TryCaptureChummer5aRuleSources(before.Document.Content, Chummer5aLegacyImportCompatibility.ProfileV2, out var capture, out _) && capture is not null
                        && CharacterCurrentRuleEnvironmentAdmission.CreateCurrentEnvironmentContext(before, capture, services.GetRequiredService<ICharacterFileQueries>()) is { } context
                        && capture.CreateCurrentEnvironmentResolution(context.SemanticsProfile, context.SemanticsFingerprint) is { } resolution
                        && resolution.Resolver.TryCreateContext(before.Document.Content) is { } source
                        && resolution.ValidateCurrentRuleCatalog(context, domain) is { } profileCatalog)
                    {
                        var execution = domain switch
                        {
                            CharacterCurrentRuleDomain.Profile or CharacterCurrentRuleDomain.Metatypes or CharacterCurrentRuleDomain.Priorities or CharacterCurrentRuleDomain.Lifestyles
                                => CharacterCurrentRuleEnvironmentConsumers.ExecuteCreation(context, profileCatalog, source),
                            CharacterCurrentRuleDomain.Gear or CharacterCurrentRuleDomain.Qualities => CharacterCurrentRuleEnvironmentConsumers.ExecutePurchases(context, profileCatalog, source),
                            CharacterCurrentRuleDomain.Skills => CharacterCurrentRuleEnvironmentConsumers.ExecuteSkills(context, profileCatalog, source),
                            _ => CharacterCurrentRuleEnvironmentConsumers.ExecuteTalentsLoadout(context, profileCatalog, source)
                        };
                        Console.WriteLine("SYNTHETIC DOMAIN BLOCKERS " + domain + ":" + string.Join(",", execution?.Blockers ?? ["domain-execution-unavailable"]));
                        if (domain == CharacterCurrentRuleDomain.Weapons)
                        {
                            var ids = XElement.Parse(before.Document.Content).Descendants("weapon")
                                .Select(weapon => Guid.TryParse(weapon.Element("sourceid")?.Value, out var id) ? id : Guid.Empty).ToHashSet();
                            foreach (var entry in profileCatalog.Entries.Where(entry => entry.Key != "$global"
                                && Guid.TryParse(XElement.Parse(entry.Xml).Element("id")?.Value, out var id) && ids.Contains(id)))
                                Console.WriteLine($"SYNTHETIC SELECTED CATALOG {entry.Name}: {entry.State}; {entry.UnavailableReason}");
                            if (source.TryResolveCreationLoadoutAuthority(out var loadout))
                                foreach (var option in loadout.Options.Where(option => ids.Contains(option.SourceId)))
                                    Console.WriteLine($"SYNTHETIC SELECTED OPTION {option.Name}: selectable={option.IsSelectable}; priceExact={option.PricingIsExact}; availabilityExact={option.AvailabilityIsExact}; blockers={string.Join(",", option.Blockers)}");
                        }
                    }
                }
                Check(review.Result.Outcome == WorkspaceContinuationRestoreOutcome.Available,
                    "Fixture source review failed: " + review.Result.Outcome + ":" + string.Join(",", review.Result.Blockers ?? []) + "; stage=" + admissionStage);
                var result = sourceBridge.ConfirmLocalCapture(review);
                Check(result.Outcome == WorkspaceContinuationRestoreOutcome.Applied,
                    "Fixture source confirmation failed: " + result.Outcome + ":" + string.Join(",", result.Blockers ?? []));
            }
            // Bare legacy Get cannot read a retained current record. Use Core's
            // live owner lease and current-source admission for these observations.
            before = sourceStore.WithCurrentRuleEnvironment(ownerContext, ownerContext.Capture(), id, (saved, _) => saved);
            await (Task)harness.GetMethod("ActivateSavedOwnedRuntimeAsync", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null,
                [runtime, owners, before.ContentRevision])!;
            await (Task)Call(ui, "BeginAsyncVoid", (Action)(() => Call(page, "OnAppearing")));
            await (Task)Call(ui, "DrainDispatchedAsyncVoidAsync");
            openAll = body.Children.OfType<Button>().SingleOrDefault(b => b.AutomationId == "sr5-local-play-open-all-actions");
            if (openAll is not null) await Click(openAll);
            Render(); NoPreview(); Diagnose("verified imported sources");
            var admitted = (Sr5LocalPlayPresenter)Get(panel, "_presenter");
            Check(admitted.Screen.Frame is { } currentFrame && admitted.IsCurrent(currentFrame)
                && currentFrame.Snapshot.Play is not null && admitted.Screen.ProjectionFailure is null,
                "Verified imported fixture has no current production Play frame.");
            if (language == "en")
            {
                var armorButton = Button("armor-load");
                bool injected = false;
                var armorChanges = new List<string?>();
                var armorGeneration = Field(panel, "_renderGeneration");
                System.ComponentModel.PropertyChangedEventHandler failSetup = (_, change) =>
                {
                    armorChanges.Add(change.PropertyName);
                    if (!injected && change.PropertyName == nameof(VisualElement.IsEnabled))
                    { injected = true; throw new InvalidOperationException("Controlled synchronous armor button setup failure"); }
                };
                armorButton.PropertyChanged += failSetup;
                try { await Click(armorButton); }
                finally { armorButton.PropertyChanged -= failSetup; }
                Console.WriteLine($"ARMOR SETUP injected={injected}; detached={Field(panel, "_armorResistanceLifetime") is null}; enabled={armorButton.IsEnabled}; attached={body.Children.Contains(armorButton)}; generation={armorGeneration}->{Field(panel, "_renderGeneration")}; changes={string.Join(",", armorChanges)}");
                Check(injected && Field(panel, "_armorResistanceLifetime") is null && session.Applies == 0,
                    "Synchronous armor setup retained its disposed source or dispatched an action.");
                // Throwing from a MAUI value notification interrupts that value
                // setter. Recover through the real Reload action and retire the
                // affected control; never force-enable its interrupted setter.
                await Click(Button("reload"));
                var renewedArmor = Button("armor-load");
                Check(!ReferenceEquals(renewedArmor, armorButton) && renewedArmor.IsEnabled,
                    "Real Reload did not replace the faulted armor control.");
                armorButton = renewedArmor;
                gear.FailArmorRead = true;
                try { await Click(armorButton); }
                finally { gear.FailArmorRead = false; }
                Check(gear.ArmorFailures == 1 && Field(panel, "_armorResistanceLifetime") is null
                    && armorButton.IsEnabled && session.Applies == 0,
                    "Armor service failure retained its source, disabled the current button or dispatched an action.");
                Console.WriteLine("PASS armor lifecycle: synchronous setup failure; actual Reload recovery; service failure; detached sources; current button restored; zero actions");
                await Click(armorButton);
                Console.WriteLine($"ARMOR NORMAL reads={gear.ArmorReads}; detached={Field(panel, "_armorResistanceLifetime") is null}; enabled={armorButton.IsEnabled}; display={Field(panel, "_armorResistanceDisplay") is not null}; bound={Equals(Field(panel, "_armorResistanceContext"), Call(panel, "Capture"))}");
                Check(Field(panel, "_armorResistanceLifetime") is null && armorButton.IsEnabled
                    && gear.ArmorReads == 2 && Field(panel, "_armorResistanceContext") is not null
                    && Equals(Field(panel, "_armorResistanceContext"), Call(panel, "Capture")) && session.Applies == 0,
                    "Normal armor read did not recover after the setup failure.");
                Console.WriteLine("PASS armor normal read: actual nullable backend result bound to the current view; detached source; enabled control; zero actions");
            }
            Check(gear.Reads == 0, "Ordinary render unexpectedly read equipment.");
            await Click(Button("drone-read")); NoPreview();
            await Click(Button("drone-review")); NoPreview();
            var staleReview = Button("drone-review");
            Picker("running").SelectedIndex = 1;
            Picker("range").SelectedIndex = 1;
            await Click(staleReview); NoPreview();
            Check(session.Applies == 0 && Field(panel, "_droneAttackReview") is null,
                "A retired review control gained current review or mutation authority.");
            await Click(Button("drone-review"));
            var reviewed = (SessionDroneAttackLoadoutReview)Get(panel, "_droneAttackReview");
            Check(reviewed.DicePool == 6 && reviewed.Source?.Accuracy == 7 && !reviewed.CanRoll,
                "Real empty-magazine review did not retain the validated 6/7 preview.");
            Check(reviewed.Source?.Readiness == SessionDroneAttackReadiness.EmptyMagazine, "Fixture is not an empty magazine.");
            string previewKey = "Autonomous attack preview: {0} Pilot + {1} Targeting with range modifier = {2} dice [Accuracy {3}].";
            Check(Label("attack-preview") == string.Format(CultureInfo.CurrentCulture,
                PhoneStrings.Get("PlayPanel." + previewKey, previewKey), 3, 3, 6, 7), "Preview localization or returned numbers changed.");
            Check(Label("attack-blocker").Contains(PhoneStrings.Get("PlayPanel.The mounted weapon has an empty magazine.",
                "The mounted weapon has an empty magazine.")), "Readiness reason was lost.");
            if (language == "de") Check(Label("attack-preview").Contains("Würfel") && Label("attack-blocker").Contains("leer"), "German fell back to English.");
            if (language == "es") Check(Label("attack-preview").Contains("dados") && Label("attack-blocker").Contains("vacío"), "Spanish fell back to English.");
            Check(!Has("roll") && session.Applies == 0, "Empty magazine offered or dispatched a roll.");
            var fire = body.Children.OfType<Button>().FirstOrDefault(b => b.AutomationId == "sr5-local-play-drone-ammo-review");
            if (fire is not null)
            {
                await Click(fire);
                Check(!body.Children.OfType<Button>().Any(b => b.AutomationId == "sr5-local-play-ammo-confirm")
                    && session.Applies == 0, "Empty magazine permitted a fire action.");
                await ReadAndSelect();
                await Click(Button("drone-review"));
            }
            Render(); Check(Has("attack-preview") && !Has("roll"), "Ordinary re-render hid the reviewed empty preview.");
            Picker("range").SelectedIndex = 2;
            await Click(Button("drone-review"));
            Check(((SessionDroneAttackLoadoutReview)Get(panel, "_droneAttackReview")).DicePool == 5,
                "Medium preview did not use Core's range-adjusted pool.");
            Picker("range").SelectedIndex = 0;
            await Click(Button("drone-review")); NoPreview();
            Set(panel, "_attackRange", "unknown-range");
            await Click(Button("drone-review")); NoPreview();
            foreach (string mode in new[] { "missing-source", "wrong-model" })
            {
                gear.Mode = mode;
                await ReadAndSelect();
                await Click(Button("drone-review")); NoPreview();
            }
            gear.Mode = "wrong-owner";
            await Click(Button("drone-read")); NoPreview();
            Check(!Has("program"), "Mismatched owner was admitted to equipment review.");

            gear.Mode = "actual";
            await Click(Button("drone-read"));
            Picker("source").SelectedIndex = 1;
            // This fixture contains an owned compatible RCC copy but no confirmed Play configuration.
            Picker("range").SelectedIndex = 1;
            await Click(Button("drone-review")); NoPreview();
            var rcc = (SessionDroneAttackLoadoutReview)Get(panel, "_droneAttackReview");
            Check(rcc.RccInspection is { CompatibilityBlocker: null } && rcc.DicePool is null && rcc.AttackBlocker is not null,
                "Compatible RCC inspection invented confirmed sharing authority.");

            // A controlled source-ready DTO checks the existing ready path. It does not
            // claim that current mounted-ammunition capture issues readiness authority.
            gear.Mode = "ready-control";
            await Click(Button("drone-read"));
            Picker("source").SelectedIndex = 0;
            Picker("running").SelectedIndex = 1;
            Picker("range").SelectedIndex = 1;
            await Click(Button("drone-review"));
            Check(((SessionDroneAttackLoadoutReview)Get(panel, "_droneAttackReview")).CanRoll && Has("attack-preview"), "Ready control lost its roll.");
            var roll = Button("drone-roll");
            await Click(roll);
            roll.IsEnabled = true;
            await Click(roll);
            Check(session.Applies == 1, "Ready control dispatched more or less than once.");
            var presenter = (Chummer.Presentation.Overview.Sr5LocalPlayPresenter)Get(panel, "_presenter");
            Check(presenter.Screen.Frame?.Snapshot.Notes.Any(n => n.Contains("pool 6; Accuracy 7") && n.Contains("Dice [")) == true,
                "Production presenter did not record the real roll.");
            var after = sourceStore.WithCurrentRuleEnvironment(ownerContext, ownerContext.Capture(), id, (saved, _) => saved);
            Check(after.Document.Content == before.Document.Content
                && after.ContentRevision == before.ContentRevision, "Preview/test changed the saved runner.");
            Console.WriteLine($"PASS {language}: real MAUI empty 6/7 and medium 5/7 preview; readiness; missing evidence; compatible unconfirmed RCC; ready DTO actual roll once");
        }
        catch (Exception error) { Console.Error.WriteLine("FIRST ACCEPTANCE FAILURE: " + error); throw; }
        finally { Call(page, "OnDisappearing"); }
    }

    private static async Task RunLifecycleRegressionAsync(object panel, DronePreviewAccountProxy account, DronePreviewSessionProxy session)
    {
        // The exact observed synchronous account failure must remain the original error.
        account.FailSnapshot = true;
        try
        {
            await (Task)Call(panel, "AppearAsync", CancellationToken.None, null, true, false, false);
            throw new InvalidOperationException("Synchronous setup failure was not exercised.");
        }
        catch (InvalidOperationException error) when (error.Message == DronePreviewAccountProxy.Failure) { }
        finally { account.FailSnapshot = false; }
        Check(Field(panel, "_appearanceLifetime") is null, "Failed setup retained its disposed source.");
        Call(panel, "Disappear");
        Call(panel, "Disappear");

        var firstRelease = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        session.Pause = firstRelease.Task;
        session.Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task first = (Task)Call(panel, "AppearAsync", CancellationToken.None, null, true, false, false);
        await Task.WhenAny(first, session.Entered.Task).WaitAsync(TimeSpan.FromSeconds(30));
        if (first.IsCompleted)
        {
            await first;
            throw new InvalidOperationException("First lifecycle load finished before a read gate: "
                + string.Join(" | ", panel.GetType().GetFields(Members).Where(f => f.FieldType == typeof(VerticalStackLayout)).Select(f => f.GetValue(panel)).OfType<VerticalStackLayout>().SelectMany(v => v.Children.OfType<Label>()).Select(l => l.Text)));
        }
        var firstSource = (CancellationTokenSource)Field(panel, "_appearanceLifetime")!;
        Task second = (Task)Call(panel, "AppearAsync", CancellationToken.None, null, true, false, false);
        try
        {
            // Production presenters share a nonblocking mutation/load gate. A newer
            // appearance can finish while the canceled older read is still unwinding.
            await second.WaitAsync(TimeSpan.FromSeconds(30));
            var successor = Field(panel, "_presenter");
            var appearance = Field(panel, "_appearance");
            Check(firstSource.IsCancellationRequested, "New appearance did not cancel its predecessor.");
            firstRelease.TrySetResult();
            await JoinCanceled(first);
            Check(ReferenceEquals(Field(panel, "_presenter"), successor)
                && Equals(Field(panel, "_appearance"), appearance) && (bool)Field(panel, "_visible")!,
                "Older appearance invalidated its successor's view.");
            Check(Field(panel, "_appearanceLifetime") is null, "Completed successor retained a disposed source.");
        }
        finally
        {
            firstRelease.TrySetResult();
            await JoinCanceled(first);
            await JoinCanceled(second);
            Call(panel, "Disappear");
        }
        Check(Field(panel, "_appearanceLifetime") is null && session.Applies == 0, "Lifecycle test retained a token or dispatched an action.");
        Console.WriteLine("PASS lifecycle: synchronous account failure; repeat disappearance; overlapping appearance ownership; cancel/join cleanup; zero actions");
    }
    private static async Task JoinCanceled(Task task)
    {
        try { await task.WaitAsync(TimeSpan.FromSeconds(30)); }
        catch (OperationCanceledException) { }
    }
    private static object? Field(object target, string name) => target.GetType().GetField(name, Members)!.GetValue(target);
    private static object Call(object target, string name, params object?[] arguments)
        => target.GetType().GetMethods(Members).Single(m => m.Name == name && m.GetParameters().Length == arguments.Length).Invoke(target, arguments)!;
    private static object Get(object target, string name)
        => target.GetType().GetField(name, Members)?.GetValue(target)
            ?? target.GetType().GetProperty(name, Members)!.GetValue(target)!;
    private static void Set(object target, string name, object value) => target.GetType().GetField(name, Members)!.SetValue(target, value);
    private static void Check(bool value, string reason) { if (!value) throw new InvalidOperationException(reason); }
}

public class DronePreviewGearProxy : DispatchProxy
{
    public ICharacterCareerGearEquipmentService Inner = null!;
    public string Mode = "actual";
    public int Reads;
    public bool FailArmorRead;
    public int ArmorFailures;
    public int ArmorReads;
    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        if (method!.Name == "ReadArmorResistanceDisplay")
        {
            ArmorReads++;
            if (FailArmorRead)
            {
                ArmorFailures++;
                throw new InvalidOperationException("Controlled armor service read failure");
            }
        }
        var result = method!.Invoke(Inner, args);
        if (result is not CharacterCareerGearEquipmentReadResult { Catalog.Autosofts: { } autosofts } read) return result;
        Reads++;
        var catalog = read.Catalog!;
        if (Mode == "wrong-owner") catalog = catalog with { Binding = catalog.Binding with { OwnerId = "other-test-owner" } };
        if (Mode == "wrong-model") autosofts = autosofts with { Drones = autosofts.Drones.Select(d => d with {
            Assigned = d.Assigned.Select(p => p with { Model = "mismatched weapon" }).ToArray() }).ToArray() };
        if (Mode is "missing-source" or "ready-control") autosofts = autosofts with {
            Attacks = autosofts.Attacks!.Select(s => Mode == "missing-source"
                ? s with { PreviewState = SessionDroneAttackPreviewState.Unavailable }
                : s with { Readiness = SessionDroneAttackReadiness.Ready, Blocker = null }).ToArray() };
        return read with { Catalog = catalog with { Autosofts = autosofts } };
    }
}

public class DronePreviewSessionProxy : DispatchProxy
{
    public ISessionClient Inner = null!;
    public int Applies;
    public Task? Pause;
    public TaskCompletionSource? Entered;
    private static async Task<T> HoldAsync<T>(Task<T> actual, Task release) { await release; return await actual; }
    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        Console.WriteLine("SESSION CALL " + method!.Name + " -> " + method.ReturnType);
        if (method.Name == "ApplyLocalCharacterPatchesAsync") Applies++;
        var result = method.Invoke(Inner, args);
        if (Pause is { } release && method.ReturnType.IsGenericType && method.ReturnType.GetGenericTypeDefinition() == typeof(Task<>))
        {
            CheckRead(method.Name);
            Pause = null;
            Entered!.TrySetResult();
            return typeof(DronePreviewSessionProxy).GetMethod(nameof(HoldAsync), BindingFlags.Static | BindingFlags.NonPublic)!
                .MakeGenericMethod(method.ReturnType.GenericTypeArguments).Invoke(null, [result, release]);
        }
        return result;
    }
    private static void CheckRead(string method) { if (method.Contains("Apply") || method.Contains("Sync")) throw new InvalidOperationException("Lifecycle gate reached mutation: " + method); }
}

public class DronePreviewAccountProxy : DispatchProxy
{
    public const string Failure = "Controlled synchronous account snapshot failure";
    public IAndroidAccountLinkService Inner = null!;
    public bool FailSnapshot;
    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        if (FailSnapshot && method!.Name == "get_Snapshot") throw new InvalidOperationException(Failure);
        return method!.Invoke(Inner, args);
    }
}
internal sealed class AsyncAccountOwner(IDisposable value) : IAsyncDisposable
{
    public IDisposable Value => value;
    public ValueTask DisposeAsync() { value.Dispose(); return ValueTask.CompletedTask; }
}
internal sealed class DronePreviewApplication : IDisposable
{
    private readonly Application? _previous = Application.Current;
    public Window Window { get; }
    public DronePreviewApplication()
    {
        var app = new FixtureApp();
        Application.Current = app;
        try { Window = (Window)((Microsoft.Maui.IApplication)app).CreateWindow(null!); }
        catch { Application.Current = _previous; throw; }
    }
    private sealed class FixtureApp : Application
    {
        protected override Window CreateWindow(Microsoft.Maui.IActivationState? state) => new(new ContentPage());
    }
    public void Dispose() => Application.Current = _previous;
}
