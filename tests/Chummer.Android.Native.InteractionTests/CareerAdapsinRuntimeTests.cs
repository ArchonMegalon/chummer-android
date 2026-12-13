using System.Globalization;
using System.Reflection;
using System.Xml.Linq;
using Chummer.Android.Native;
using Chummer.Application.Characters;
using Chummer.Contracts.Characters;
using Chummer.Contracts.Workspaces;
using Chummer.Infrastructure.Workspaces;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;

internal static partial class AfterRunAuthorityHarness
{
    // Managed MAUI controls and the shipping coordinator/store/Core, using only an authored fixture.
    internal static async Task RunCareerAdapsinAsync(string contentRoot)
    {
        string sources = Directory.CreateTempSubdirectory("chummer-adapsin-sources-").FullName;
        string state = Directory.CreateTempSubdirectory("chummer-adapsin-career-").FullName;
        string? evidence = Environment.GetEnvironmentVariable("CHUMMER_ADAPSIN_EVIDENCE_DIRECTORY");
        if (evidence is not null) Directory.CreateDirectory(evidence);
        var priorApplication = Application.Current;
        var priorCulture = CultureInfo.CurrentUICulture;
        try
        {
            // Mirror the owned corpus; extend only this fixture's profile with Chrome Flesh.
            string data = Directory.Exists(Path.Combine(contentRoot, "data"))
                ? Path.Combine(contentRoot, "data") : Path.Combine(contentRoot, "Chummer", "data");
            Require(File.Exists(Path.Combine(data, "settings.xml")), "Pass the owned Core content root.");
            string target = Path.Combine(sources, "data");
            Directory.CreateDirectory(target);
            foreach (string file in Directory.EnumerateFiles(data))
                if (Path.GetFileName(file) != "settings.xml") File.CreateSymbolicLink(Path.Combine(target, Path.GetFileName(file)), file);
            var profiles = XDocument.Load(Path.Combine(data, "settings.xml"));
            profiles.Root!.Element("settings")!.Elements("setting").Single(s => s.Element("id")!.Value == "223a11ff-80e0-428b-89a9-6ef1c243b8b6")
                .Element("books")!.Add(new XElement("book", "CF"));
            profiles.Save(Path.Combine(target, "settings.xml"));
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-GB");
            using var ui = new IssuedPageUiContext();
            await ui.RunAsync(async () =>
            {
                CharacterWorkspaceId workspace = default;
                string retainedXml = "";
                long appliedRevision = 0;
                var owners = new ControlledLinkedOwner();
                await using (var runtime = new NativeRewardRuntime(sources, linkedOwners: owners,
                    retainedStateDirectory: state, retainedRuleSources: true, careerAugmentationPurchases: true))
                {
                    var authority = runtime.Services.GetRequiredService<ICharacterAugmentationPurchaseAuthority>();
                    string empty = """
                        <character><name>Owned Adapsin Career fixture</name><gameedition>SR5</gameedition>
                        <settings>223a11ff-80e0-428b-89a9-6ef1c243b8b6</settings><metatype>Human</metatype><buildmethod>Priority</buildmethod>
                        <createdversion>5.225.0</createdversion><appversion>5.225.0</appversion><created>True</created>
                        <excon>False</excon><karma>30</karma><nuyen>100000</nuyen><magenabled>False</magenabled>
                        <resenabled>False</resenabled><depenabled>False</depenabled>
                        <attributes><attribute><name>ESS</name><metatypemax>6</metatypemax></attribute></attributes>
                        <customdatadirectorynames/><improvements/><cyberwares/><contacts/><expenses/>
                        <vendor-extension version="1">opaque imported fixture data</vendor-extension></character>
                        """;
                    string Install(string xml, CharacterAugmentationKind kind, string name, string grade)
                    {
                        var preparation = authority.PrepareAugmentation(xml, 1, kind);
                        Require(preparation.Exact, string.Join("; ", preparation.Blockers));
                        var entry = preparation.Entries.Single(e => e.Name == name);
                        var selection = Sr5CareerAugmentationSelection.ForSource(entry) with { GradeId = entry.Grades.Single(g => g.Name == grade).Id };
                        var quote = authority.QuoteAugmentation(preparation, selection);
                        Require(quote.Allowed, quote.BlockReason ?? "Fixture quote refused.");
                        var command = new CharacterAugmentationPurchaseCommand(new("local", "owned-adapsin-fixture", Guid.NewGuid()),
                            1, preparation.CharacterDigest, preparation.CatalogDigest, quote.QuoteDigest, preparation.SettingsProfileId,
                            selection, [Guid.NewGuid()], Guid.NewGuid(), new DateTimeOffset(2081, 5, 6, 7, 8, 9, TimeSpan.Zero));
                        var result = authority.MaterializeAugmentation(xml, 1, command);
                        Require(result.Applied, result.BlockReason ?? "Fixture purchase refused.");
                        // This authored fixture represents a native imported runner. Synthetic acquisition
                        // receipts belong to the seed workspace and must not impersonate import authority.
                        var native = XElement.Parse(result.CharacterXml);
                        native.Element("augmentationpurchases")?.Remove();
                        return native.ToString(SaveOptions.DisableFormatting);
                    }
                    var old = XElement.Parse(Install(empty, CharacterAugmentationKind.Cyberware, "Simrig", "Alphaware"));
                    var oldWare = old.Element("cyberwares")!.Elements("cyberware").Single();
                    oldWare.SetElementValue("extraessadditivemultiplier", "-0.1");
                    oldWare.SetElementValue("extraessmultiplicativemultiplier", "0.8");
                    oldWare.SetElementValue("notes", "Keep this imported implant and its previous grade.");
                    string withoutTreatment = old.ToString(SaveOptions.DisableFormatting);
                    string installed = Install(withoutTreatment, CharacterAugmentationKind.Bioware, "Adapsin", "None");
                    var canonical = authority.PrepareAugmentation(installed, 1, CharacterAugmentationKind.Cyberware);
                    Require(canonical.Exact && canonical.CurrentEssence == 5.69m, "Treatment retroactively changed the old implant's .11 Essence.");
                    string oldId = oldWare.Element("guid")!.Value;
                    var treated = XElement.Parse(installed);
                    var treatment = new XElement(treated.Element("cyberwares")!.Elements("cyberware").Single(w => w.Element("name")!.Value == "Adapsin"));
                    var effect = new XElement(treated.Element("improvements")!.Elements().Single());
                    var extension = new XElement(treated.Element("vendor-extension")!);
                    await runtime.Coordinator.InitializeAsync();
                    await QualifyOrdinaryImplantPurchasesAsync(ui, runtime, owners, empty);
                    await runtime.LoadRunnerAsync(installed);
                    workspace = runtime.Id;
                    await runtime.Coordinator.SwitchWorkspaceAsync(runtime.Coordinator.State.OpenWorkspaces.Single(x => x.Id == workspace));
                    var store = new FileWorkspaceStore(state);
                    var before = store.Get(workspace).Value!;
                    if (evidence is not null) File.WriteAllText(Path.Combine(evidence, "imported-runner.xml"), before.Document.Content);
                    await QualifyHistoricalImplantRecoveryAsync(ui, runtime, withoutTreatment, before.Document.Content);
                    var (page, window) = await OpenAdapsinShopAsync(ui, runtime);
                    await ChooseAdapsinSourceAsync(ui, page, "Simrig");
                    var grade = AdapsinControl<Picker>(page, "grade");
                    var names = grade.ItemsSource.Cast<string>().ToList();
                    Require(names.Contains("Alphaware (Adapsin)"), "Normal phone grade picker hid an earned Core grade.");
                    Require(!names.Any(g => g.Contains("Burnout", StringComparison.Ordinal)), "Adapsin alone granted a combined magic grade.");
                    grade.SelectedIndex = names.IndexOf("Alphaware (Adapsin)");
                    Require(!AdapsinControl<Button>(page, "review").IsEnabled, "Editing grade retained an actionable old quote.");
                    await AdapsinClickAsync(ui, page, "quote");
                    Require(AdapsinMetric(page, "Cost") == 4800m && AdapsinMetric(page, "Installed Essence") == 0.14m
                        && AdapsinMetric(page, "Essence before") == 5.69m && AdapsinMetric(page, "Essence after") == 5.55m,
                        "Visible quote did not render Core's single grade multiplier.");
                    await AdapsinClickAsync(ui, page, "review");
                    await AdapsinClickAsync(ui, page, "cancel-review");
                    RequireSameRewardDocument(before, store.Get(workspace).Value!);
                    Require(!Directory.Exists(Path.Combine(state, "career-bioware-purchases"))
                        || !Directory.EnumerateFiles(Path.Combine(state, "career-bioware-purchases"), "*.json").Any(), "Cancelled review left a purchase intent.");
                    await AdapsinClickAsync(ui, page, "review");
                    var confirm = AdapsinControl<Button>(page, "confirm");
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)confirm).SendClicked()));
                    await WaitAdapsinPageAsync(ui, page);
                    var saved = new FileWorkspaceStore(state).Get(workspace).Value!;
                    Require(saved.ContentRevision == before.ContentRevision + 1 && saved.SavedRevision == saved.ContentRevision,
                        "Normal confirmation did not produce exactly one saved revision.");
                    var root = XElement.Parse(saved.Document.Content);
                    var wares = root.Element("cyberwares")!.Elements("cyberware").ToArray();
                    var newWare = wares.Single(w => w.Element("guid")!.Value != oldId && w.Element("name")!.Value == "Simrig");
                    Require(wares.Length == 3 && newWare.Element("grade")!.Value == "Alphaware (Adapsin)"
                        && newWare.Element("cost")!.Value == "4000" && newWare.Element("ess")!.Value == "0.2"
                        && newWare.Element("extraessadditivemultiplier")!.Value == "0"
                        && newWare.Element("extraessmultiplicativemultiplier")!.Value == "1", "Saved grade/base values applied Adapsin twice.");
                    Require(XNode.DeepEquals(oldWare, wares.Single(w => w.Element("guid")!.Value == oldId))
                        && XNode.DeepEquals(treatment, wares.Single(w => w.Element("name")!.Value == "Adapsin"))
                        && XNode.DeepEquals(effect, root.Element("improvements")!.Elements().Single())
                        && XNode.DeepEquals(extension, root.Element("vendor-extension")), "Purchase rewrote imported treatment, implant or extension.");
                    Require(decimal.Parse(root.Element("nuyen")!.Value, CultureInfo.InvariantCulture) == 60400m && root.Element("expenses")!.Elements().Count()
                        == XElement.Parse(before.Document.Content).Element("expenses")!.Elements().Count() + 1,
                        "Purchase did not charge exactly 4800 with one expense.");
                    var reopened = authority.PrepareAugmentation(saved.Document.Content, saved.ContentRevision, CharacterAugmentationKind.Cyberware);
                    Require(reopened.Exact && reopened.CurrentEssence == 5.55m, "Core cold preparation lost the quoted Essence.");
                    await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)confirm).SendClicked()));
                    await WaitAdapsinPageAsync(ui, page);
                    RequireSameRewardDocument(saved, store.Get(workspace).Value!);
                    if (evidence is not null)
                    {
                        File.WriteAllText(Path.Combine(evidence, "saved-runner.xml"), saved.Document.Content);
                        File.WriteAllText(Path.Combine(evidence, "saved-binding.json"), System.Text.Json.JsonSerializer.Serialize(new
                        { Workspace = workspace.Value, saved.ContentRevision, saved.SavedRevision,
                            CoreAssembly = authority.GetType().Assembly.FullName,
                            CoreModule = authority.GetType().Module.ModuleVersionId }));
                    }
                    retainedXml = saved.Document.Content;
                    appliedRevision = saved.ContentRevision;
                    IssuedPageLifecycle(page, "OnDisappearing"); window.Page = null;

                    Console.WriteLine("PASS treated runner: visible Alphaware (Adapsin) quote, cancel, one confirmation, retained old implant/treatment, repeated callback, saved Core Essence 5.55.");
                    // Missing treatment: the same normal shop offers ordinary grades and Core rejects an injected entitlement.
                    await runtime.LoadRunnerAsync(withoutTreatment);
                    await runtime.Coordinator.SwitchWorkspaceAsync(runtime.Coordinator.State.OpenWorkspaces.Single(x => x.Id == runtime.Id));
                    (page, window) = await OpenAdapsinShopAsync(ui, runtime);
                    await ChooseAdapsinSourceAsync(ui, page, "Simrig");
                    grade = AdapsinControl<Picker>(page, "grade"); names = grade.ItemsSource.Cast<string>().ToList();
                    Require(!names.Any(g => g.Contains("Adapsin", StringComparison.Ordinal)), "Missing treatment unlocked Adapsin grades.");
                    grade.SelectedIndex = names.IndexOf("Alphaware");
                    await AdapsinClickAsync(ui, page, "quote");
                    Require(AdapsinMetric(page, "Cost") == 4800m && AdapsinMetric(page, "Installed Essence") == 0.16m
                        && AdapsinMetricText(page, "Essence before") == "Unavailable"
                        && AdapsinMetricText(page, "Essence after") == "Unavailable", "Ordinary grade behavior changed or the UI invented a total Essence quote.");
                    var ordinaryBefore = store.Get(runtime.Id).Value!;
                    await AdapsinClickAsync(ui, page, "review");
                    await AdapsinClickAsync(ui, page, "confirm");
                    var ordinarySaved = new FileWorkspaceStore(state).Get(runtime.Id).Value!;
                    var ordinaryRoot = XElement.Parse(ordinarySaved.Document.Content);
                    var ordinaryWare = ordinaryRoot.Element("cyberwares")!.Elements("cyberware").Single(w => w.Element("guid")!.Value != oldId);
                    var ordinaryEssence = authority.PrepareAugmentation(ordinarySaved.Document.Content, ordinarySaved.ContentRevision, CharacterAugmentationKind.Bioware);
                    Require(ordinarySaved.ContentRevision == ordinaryBefore.ContentRevision + 1
                        && ordinaryWare.Element("grade")!.Value == "Alphaware"
                        && decimal.Parse(ordinaryRoot.Element("nuyen")!.Value, CultureInfo.InvariantCulture) == 90400m
                        && XNode.DeepEquals(oldWare, ordinaryRoot.Element("cyberwares")!.Elements().Single(w => w.Element("guid")!.Value == oldId))
                        && ordinaryEssence.Exact && ordinaryEssence.CurrentEssence == 5.73m,
                        "Ordinary confirmation failed saved price, grade, preservation or independently calculated Essence.");
                    var absent = authority.PrepareAugmentation(withoutTreatment, 1, CharacterAugmentationKind.Cyberware);
                    var absentSource = absent.Entries.Single(e => e.Name == "Simrig");
                    var unearned = Sr5CareerAugmentationSelection.ForSource(absentSource) with
                        { GradeId = canonical.Entries.Single(e => e.Name == "Simrig").Grades.Single(g => g.Name == "Alphaware (Adapsin)").Id };
                    Require(!authority.QuoteAugmentation(absent, unearned).Allowed, "Core accepted an unearned grade.");
                    if (evidence is not null) File.WriteAllText(Path.Combine(evidence, "ordinary-saved-runner.xml"), ordinarySaved.Document.Content);
                    IssuedPageLifecycle(page, "OnDisappearing"); window.Page = null;
                }
                await using (var cold = new NativeRewardRuntime(sources, linkedOwners: new ControlledLinkedOwner(),
                    retainedStateDirectory: state, retainedRuleSources: true, careerAugmentationPurchases: true))
                {
                    cold.Id = workspace;
                    await cold.Coordinator.InitializeAsync();
                    await cold.Coordinator.SwitchWorkspaceAsync(cold.Coordinator.State.OpenWorkspaces.Single(x => x.Id == workspace));
                    var (page, window) = await OpenAdapsinShopAsync(ui, cold);
                    Require(AdapsinControl<Button>(page, "acknowledge").IsEnabled, "Fresh coordinator did not recover the durable receipt.");
                    var saved = new FileWorkspaceStore(state).Get(workspace).Value!;
                    Require(saved.ContentRevision == appliedRevision && saved.Document.Content == retainedXml, "Cold recovery rewrote or charged the runner.");
                    if (evidence is not null) File.WriteAllText(Path.Combine(evidence, "cold-runner.xml"), saved.Document.Content);
                    await AdapsinClickAsync(ui, page, "acknowledge");
                    await ChooseAdapsinSourceAsync(ui, page, "Simrig");
                    Require(AdapsinMetric(page, "Essence before") == 5.55m, "Cold phone quote did not use Core's saved Essence.");
                    IssuedPageLifecycle(page, "OnDisappearing"); window.Page = null;
                }
                Console.WriteLine("PASS Adapsin normal Career shop: imported old implant .11 + treatment .2; Alphaware (Adapsin) 4800 / .14; Essence 5.69 -> 5.55; Nuyen 65200 -> 60400; cancel unchanged; one save/expense; fresh coordinator receipt; absent treatment refused; ordinary Alphaware 4800 / .16.");
            });
        }
        finally
        {
            CultureInfo.CurrentUICulture = priorCulture;
            Application.Current = priorApplication;
            Directory.Delete(state, true); Directory.Delete(sources, true);
        }
    }

    private static async Task QualifyHistoricalImplantRecoveryAsync(
        IssuedPageUiContext ui, NativeRewardRuntime runtime, string earlierXml, string savedXml)
    {
        var workspace = runtime.Id;
        var authority = runtime.Services.GetRequiredService<ICharacterCyberwarePurchaseAuthority>();
        var earlier = authority.Prepare(earlierXml, runtime.Coordinator.State.ContentRevision);
        var selection = Sr5CareerCyberwarePurchaseSelectionModel.ForSource(earlier.Entries.Single(e => e.Name == "Simrig"));
        var quote = authority.Quote(earlier, selection);
        Require(quote.Exact, "Earlier ordinary command fixture is not source-authorized.");
        var command = new CharacterCyberwarePurchaseCommand(earlier.ContentRevision, earlier.CharacterDigest,
            earlier.CatalogDigest, quote.QuoteDigest, selection, new(Guid.NewGuid()), Guid.NewGuid(), DateTimeOffset.UtcNow);
        var checkpoint = new Sr5CareerCyberwarePurchaseCheckpoint(Sr5CareerCyberwarePurchaseSchemas.CheckpointV1,
            workspace, earlier.ContentRevision, earlier.CharacterDigest, earlier.CatalogDigest, selection,
            Sr5CareerCyberwarePurchasePhase.Applying, command, null);
        var admission = runtime.Services.GetRequiredService<CareerCommerceOwnerAdmission>();
        Require(runtime.Coordinator.State.DisplayOwnerContext is not null, "Missing fixture display owner.");
        Require(admission.TryEnter(runtime.Coordinator.State.DisplayOwnerContext!.Value, workspace, out var lease),
            "Historical fixture lease refused.");
        Sr5CareerAugmentationOwner owner;
        using (lease)
        {
            var scope = admission.RequireOwner(workspace);
            owner = new(scope.NormalizedValue, scope.IsLocalSingleUser);
            runtime.Services.GetRequiredService<ISr5CareerCyberwarePurchaseCheckpointStore>().Write(checkpoint);
        }
        var recovery = await runtime.Coordinator.LoadCareerCyberwarePurchaseAsync(CancellationToken.None, () => true);
        Require(recovery.IsRecoveryUnknown && !recovery.IsReady,
            "Expected old recovery to remain readable after Adapsin blocks its catalog.");
        var page = new Sr5CareerCyberwarePurchasePage(runtime.Coordinator);
        var window = new Window(new NavigationPage(page));
        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
        for (int tick = 0; tick < 3000 && !IssuedElements(page).Any(e => e.AutomationId == "career-cyberware-purchase-recovery-unknown"); tick++)
        { await Task.Delay(10); await ui.DrainDispatchedAsyncVoidAsync(); }
        Require(IssuedElements(page).Any(e => e.AutomationId == "career-cyberware-purchase-recovery-unknown")
            && !IssuedElements(page).Any(e => e.AutomationId == "career-cyberware-purchase-confirm"),
            "Unavailable old catalog hid read-only recovery or offered replay.");
        var blocked = await runtime.Coordinator.LoadCareerAugmentationPurchaseAsync(CancellationToken.None, () => true, CharacterAugmentationKind.Cyberware);
        Require(!blocked.CanReview && blocked.Blockers.Count > 0, "Adapsin route bypassed older uncertain command.");
        Require(new FileWorkspaceStore(runtime.StateDirectory).Get(workspace).Value!.Document.Content == savedXml,
            "Historical read-only recovery rewrote the treated runner.");
        IssuedPageLifecycle(page, "OnDisappearing"); window.Page = null;
        runtime.Settings.Remove(Sr5CareerCyberwareRecoveryAdmission.Key(owner, workspace)); // Authored fixture cleanup only.
        Console.WriteLine("PASS older uncertain command: visible read-only recovery despite Adapsin-blocked ordinary catalog; typed purchase blocked; saved runner unchanged.");
    }

    private static async Task QualifyOrdinaryImplantPurchasesAsync(
        IssuedPageUiContext ui, NativeRewardRuntime runtime, ControlledLinkedOwner owners, string xml)
    {
        var authority = runtime.Services.GetRequiredService<ICharacterAugmentationPurchaseAuthority>();
        var ordinaryAuthority = runtime.Services.GetRequiredService<ICharacterCyberwarePurchaseAuthority>();
        var ordinary = ordinaryAuthority.Prepare(xml, 1);
        var typed = authority.PrepareAugmentation(xml, 1, CharacterAugmentationKind.Cyberware);
        Require(ordinary.Exact && typed.Exact && ordinary.Entries.Count > 1, "Ordinary fixture catalog unavailable.");
        int comparisons = 0;
        foreach (var source in ordinary.Entries)
        {
            var mapped = typed.Entries.Single(e => e.SourceId == source.SourceId.Value);
            Require(mapped.Name == source.Name && mapped.Category == source.Category
                && mapped.MinimumRating == source.MinimumRating && mapped.MaximumRating == source.MaximumRating
                && mapped.CostExpression == source.CostExpression && mapped.EssenceExpression == source.EssenceExpression
                && mapped.CapacityExpression == source.CapacityExpression && mapped.AvailabilityExpression == source.AvailabilityExpression
                && mapped.SourceBook == source.SourceBook && mapped.Page == source.Page
                && mapped.ForcedGrade == source.ForcedGrade && mapped.BannedGrades.SequenceEqual(source.BannedGrades)
                && mapped.BlackMarketEligible == source.BlackMarketEligible, "Typed catalog dropped ordinary source configuration: " + source.Name);
            foreach (var grade in source.Grades)
            {
                var mappedGrade = mapped.Grades.Single(g => g.Id == grade.Id.Value);
                Require(mappedGrade.Name == grade.Name && mappedGrade.CostMultiplier == grade.CostMultiplier
                    && mappedGrade.EssenceMultiplier == grade.EssenceMultiplier && mappedGrade.AvailabilityModifier == grade.AvailabilityModifier,
                    "Typed catalog changed an ordinary grade.");
                foreach (int rating in new[] { source.MinimumRating, source.MaximumRating }.Distinct())
                foreach (var options in new[] { (0, false, 0m, false), (10, false, 0m, false),
                    (0, true, 0m, false), (0, false, -10m, false), (0, false, 20m, false), (0, false, 0m, true) })
                {
                    var oldSelection = new CharacterCyberwarePurchaseSelection(source.SourceId, grade.Id, rating,
                        options.Item1, options.Item2, options.Item3, options.Item4);
                    var selection = new CharacterAugmentationPurchaseSelection(CharacterAugmentationKind.Cyberware,
                        source.SourceId.Value, grade.Id.Value, rating, 1, options.Item1, options.Item2, options.Item3, options.Item4);
                    var oldQuote = ordinaryAuthority.Quote(ordinary, oldSelection);
                    var quote = authority.QuoteAugmentation(typed, selection);
                    Require(quote.Allowed == oldQuote.Exact, "Typed route changed ordinary admission: " + source.Name);
                    if (quote.Allowed) Require(quote.ChargedCost == oldQuote.ChargedCost && quote.InstalledEssence == oldQuote.InstalledEssence
                        && quote.NuyenDelta == oldQuote.NuyenDelta && quote.NewEssenceHoleRating == oldQuote.NewEssenceHoleRating
                        && quote.NewEssenceAntiHoleRating == oldQuote.NewEssenceAntiHoleRating, "Core quotes differ: " + source.Name);
                    comparisons++;
                }
            }
        }
        Console.WriteLine($"PASS fixture catalog comparison: {ordinary.Entries.Count} ordinary sources, {comparisons} grade/rating/options quotes; sources: {string.Join(", ", ordinary.Entries.Select(e => e.Name))}.");

        await runtime.LoadRunnerAsync(xml);
        var workspace = runtime.Id;
        await runtime.Coordinator.SwitchWorkspaceAsync(runtime.Coordinator.State.OpenWorkspaces.Single(x => x.Id == workspace));
        var store = new FileWorkspaceStore(runtime.StateDirectory);
        var before = store.Get(workspace).Value!;
        var admission = runtime.Services.GetRequiredService<CareerCommerceOwnerAdmission>();
        var service = runtime.Services.GetRequiredService<Sr5CareerAugmentationPurchaseService>();
        var checkpoints = runtime.Services.GetRequiredService<ISr5CareerCyberwarePurchaseCheckpointStore>();
        var journal = runtime.Services.GetRequiredService<ISr5CareerAugmentationPurchaseJournal>();
        T Admitted<T>(Func<T> action)
        {
            Require(admission.TryEnter(owners.Capture(), workspace, out var lease), "Fixture owner lease refused.");
            using (lease) return action();
        }
        void AdmittedAction(Action action) => Admitted(() => { action(); return true; });
        var owner = new Sr5CareerAugmentationOwner(owners.Current.NormalizedValue, owners.Current.IsLocalSingleUser);

        var hub = new Sr5CareerCommerceHubPage(runtime.Coordinator);
        var navigation = new NavigationPage(hub); var window = new Window(navigation);
        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(hub, "OnAppearing")));
        var normalRoute = IssuedElements(hub).OfType<Button>().Single(b => b.AutomationId == "sr5-career-purchase-cyberware");
        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)normalRoute).SendClicked()));
        Require(navigation.CurrentPage is Sr5CareerCyberwarePurchasePage, "Ordinary source-bound shop was replaced.");
        var ordinaryPage = (Sr5CareerCyberwarePurchasePage)navigation.CurrentPage;
        IssuedPageLifecycle(hub, "OnDisappearing");
        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(ordinaryPage, "OnAppearing")));
        for (int tick = 0; tick < 3000 && !IssuedElements(ordinaryPage).Any(e => e.AutomationId == "career-cyberware-purchase-source-route"); tick++)
        { await Task.Delay(10); await ui.DrainDispatchedAsyncVoidAsync(); }
        Require(IssuedElements(ordinaryPage).Any(e => e.AutomationId == "career-cyberware-purchase-grade-route"),
            "Ordinary source and grade selection disappeared.");
        IssuedPageLifecycle(ordinaryPage, "OnDisappearing"); window.Page = null;

        var originalDraft = await runtime.Coordinator.LoadCareerCyberwarePurchaseAsync(CancellationToken.None, () => true);
        var sourceToBuy = originalDraft.Preparation!.Entries.First(e => e.Name == "Simrig");
        var selected = runtime.Coordinator.UpdateCareerCyberwarePurchaseSelection(originalDraft,
            Sr5CareerCyberwarePurchaseSelectionModel.ForSource(sourceToBuy));
        var oldReview = runtime.Coordinator.ReviewCareerCyberwarePurchase(selected);
        var typedReview = await runtime.Coordinator.LoadCareerAugmentationPurchaseAsync(CancellationToken.None, () => true, CharacterAugmentationKind.Cyberware);
        typedReview = await runtime.Coordinator.ReviewCareerAugmentationPurchaseAsync(typedReview, () => true, CancellationToken.None);

        // A pre-existing v1 command may be uncertain before either new page has opened.
        var historical = oldReview.Checkpoint! with { Phase = Sr5CareerCyberwarePurchasePhase.Applying,
            Command = oldReview.Checkpoint!.Command! with { ExpectedCatalogDigest = new string('a', 64) } };
        AdmittedAction(() => checkpoints.Write(historical));
        bool refused = false;
        try { await runtime.Coordinator.ConfirmCareerAugmentationPurchaseAsync(typedReview, () => true, CancellationToken.None); }
        catch (InvalidOperationException) { refused = true; }
        Require(refused && journal.ReadWorkspace(workspace).Count == 0, "Retained typed confirmation ignored old pending command.");
        foreach (var kind in new[] { CharacterAugmentationKind.Cyberware, CharacterAugmentationKind.Bioware })
        {
            var blocked = await runtime.Coordinator.LoadCareerAugmentationPurchaseAsync(CancellationToken.None, () => true, kind);
            Require(!blocked.CanReview && !blocked.CanConfirm && blocked.Blockers.Count > 0, "Old uncertain command allowed a second route/kind.");
        }
        var recoveredOld = await runtime.Coordinator.LoadCareerCyberwarePurchaseAsync(CancellationToken.None, () => true);
        Require(recoveredOld.IsRecoveryUnknown, "Old read-only recovery was unavailable.");
        Require(store.Get(workspace).Value!.Document.Content == before.Document.Content, "Recovery spent money or changed runner bytes.");

        // An older owner namespace must block even if this session never opened that owner's shop.
        string localKey = Sr5CareerCyberwareRecoveryAdmission.Key(owner, workspace);
        string foreignKey = Sr5CareerCyberwareRecoveryAdmission.Key(new("other-implant-owner", false), workspace);
        string historicalBytes = runtime.Settings.Get(localKey, "");
        runtime.Settings.Set(foreignKey, historicalBytes);
        runtime.Settings.Remove(localKey);
        Require(Admitted(() => service.PurchaseBlocker(workspace, ordinary: false)) is not null
            && Admitted(() => service.PurchaseBlocker(workspace, ordinary: true)) is not null,
            "Foreign old journal allowed another purchase.");
        runtime.Settings.Remove(foreignKey); // Fixture cleanup, never a recovery action.

        var draft = await runtime.Coordinator.LoadCareerAugmentationPurchaseAsync(CancellationToken.None, () => true, CharacterAugmentationKind.Cyberware);
        var review = await runtime.Coordinator.ReviewCareerAugmentationPurchaseAsync(draft, () => true, CancellationToken.None);
        var pending = new Sr5CareerAugmentationPending(review.Command!, owner.IsLocalSingleUser);
        var beforeTypedIntent = await runtime.Coordinator.LoadCareerCyberwarePurchaseAsync(CancellationToken.None, () => true);
        var ordinaryReview = runtime.Coordinator.ReviewCareerCyberwarePurchase(beforeTypedIntent);
        AdmittedAction(() => journal.Create(pending)); // Simulated interrupted confirmation before its workspace write.
        bool ordinaryRefused = false;
        try { await runtime.Coordinator.RunOrdinaryCyberwarePurchaseAsync(ordinaryReview); }
        catch (InvalidOperationException) { ordinaryRefused = true; }
        Require(ordinaryRefused, "Retained ordinary confirmation ignored a typed pending command.");
        bool publicConfirmationRefused = false;
        try { await runtime.Coordinator.ConfirmCareerCyberwarePurchaseAsync(ordinaryReview); }
        catch (InvalidOperationException) { publicConfirmationRefused = true; }
        Require(publicConfirmationRefused, "Public ordinary confirmation bypassed typed pending recovery.");
        var ordinaryDraft = await runtime.Coordinator.LoadCareerCyberwarePurchaseAsync(CancellationToken.None, () => true);
        Require(runtime.Coordinator.CareerCyberwarePurchaseBlocker(ordinaryDraft) is not null, "Typed pending command left ordinary route open.");
        foreach (var kind in new[] { CharacterAugmentationKind.Bioware, CharacterAugmentationKind.Cyberware })
        {
            var recovery = await runtime.Coordinator.LoadCareerAugmentationPurchaseAsync(CancellationToken.None, () => true, kind);
            Require(recovery.Pending?.Command.Binding.OperationId == pending.Command.Binding.OperationId
                && !recovery.CanConfirm && !recovery.CanAcknowledge, "Kind switch lost the pending logical spend.");
        }
        owners.Set(new Chummer.Contracts.Owners.OwnerScope("other-implant-owner"));
        Require(Admitted(() => service.PurchaseBlocker(workspace, ordinary: true)) is not null
            && Admitted(() => service.PurchaseBlocker(workspace, ordinary: false)) is not null, "Owner switch lost typed pending spend.");
        owners.Set(Chummer.Contracts.Owners.OwnerScope.LocalSingleUser);
        var coldJournal = new Sr5CareerAugmentationPurchaseJournal(Path.Combine(runtime.StateDirectory, "career-bioware-purchases"));
        var coldService = new Sr5CareerAugmentationPurchaseService(authority,
            runtime.Services.GetRequiredService<ISr5CareerAugmentationWorkspaceStore>(), coldJournal,
            runtime.Services.GetRequiredService<ISr5CareerAugmentationOwnerContext>());
        Require(Admitted(() => coldService.Load(workspace, CharacterAugmentationKind.Bioware)).Status == Sr5CareerAugmentationPurchaseStatus.Pending,
            "Fresh service lost uncertain command.");
        Require(store.Get(workspace).Value!.Document.Content == before.Document.Content, "Pending recovery mutated the runner.");
        AdmittedAction(() => journal.MarkRejected(pending, "Controlled fixture rejection before any write"));
        Admitted(() => service.Acknowledge(service.Load(workspace), CharacterAugmentationKind.Cyberware));
        await runtime.Shell.InitializeAsync(default);
        await runtime.Presenter.LoadAsync(workspace, default);
        await runtime.Coordinator.SwitchWorkspaceAsync(runtime.Coordinator.State.OpenWorkspaces.Single(x => x.Id == workspace));

        // The original source-bound flow still commits and undoes ordinary purchases through Core.
        foreach (var name in new[] { "Simrig", ordinary.Entries.First(e => e.MaximumRating > 0).Name })
        {
            var loaded = await runtime.Coordinator.LoadCareerCyberwarePurchaseAsync(CancellationToken.None, () => true);
            var source = loaded.Preparation!.Entries.Single(e => e.Name == name);
            var configuration = Sr5CareerCyberwarePurchaseSelectionModel.ForSource(source) with
            { Rating = source.MaximumRating, MarkupPercent = -10m, BlackMarketDiscount = source.BlackMarketEligible };
            var choice = runtime.Coordinator.UpdateCareerCyberwarePurchaseSelection(loaded, configuration);
            var reviewed = runtime.Coordinator.ReviewCareerCyberwarePurchase(choice);
            Require(reviewed.CanConfirm, "Standard source-bound purchase refused: " + name);
            var applied = await runtime.Coordinator.RunOrdinaryCyberwarePurchaseAsync(reviewed);
            Require(applied.HasAppliedReceipt, "Ordinary receipt missing: " + name);
            var saved = store.Get(workspace).Value!;
            var runner = XElement.Parse(saved.Document.Content);
            Require(runner.Element("cyberwares")!.Elements("cyberware").Count() == 1
                && runner.Element("expenses")!.Elements().Count() == 1, "Ordinary confirmation did not save exactly one implant/expense.");
            var purchased = runner.Element("cyberwares")!.Elements("cyberware").Single();
            Require(int.Parse(purchased.Element("rating")!.Value, CultureInfo.InvariantCulture) == configuration.Rating
                && decimal.Parse(runner.Element("nuyen")!.Value, CultureInfo.InvariantCulture) == 100000m + reviewed.Quote!.NuyenDelta,
                "Ordinary saved configuration or Core price changed.");
            bool repeatedRefused = false;
            try { await runtime.Coordinator.RunOrdinaryCyberwarePurchaseAsync(reviewed); }
            catch (InvalidOperationException) { repeatedRefused = true; }
            Require(repeatedRefused && store.Get(workspace).Value!.ContentRevision == saved.ContentRevision, "Ordinary confirmation repeated.");
            var receiptPage = new Sr5CareerCyberwarePurchasePage(runtime.Coordinator);
            var receiptWindow = new Window(receiptPage);
            await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(receiptPage, "OnAppearing")));
            for (int tick = 0; tick < 3000 && !IssuedElements(receiptPage).Any(e => e.AutomationId == "career-cyberware-purchase-undo"); tick++)
            { await Task.Delay(10); await ui.DrainDispatchedAsyncVoidAsync(); }
            Require(IssuedElements(receiptPage).OfType<Button>().Single(b => b.AutomationId == "career-cyberware-purchase-undo").IsEnabled,
                "Verified ordinary receipt lost its visible undo action.");
            IssuedPageLifecycle(receiptPage, "OnDisappearing"); receiptWindow.Page = null;
            var receipt = await runtime.Coordinator.LoadCareerCyberwarePurchaseAsync(CancellationToken.None, () => true);
            var undone = await runtime.Coordinator.UndoCareerCyberwarePurchaseAsync(receipt);
            Require(undone.Notice == Sr5CareerCyberwarePurchaseNotices.UndoApplied, "Ordinary undo was lost.");
            var afterUndo = XElement.Parse(store.Get(workspace).Value!.Document.Content);
            Require(!afterUndo.Element("cyberwares")!.Elements("cyberware").Any()
                && !afterUndo.Element("expenses")!.Elements().Any()
                && decimal.Parse(afterUndo.Element("nuyen")!.Value, CultureInfo.InvariantCulture) == 100000m,
                "Ordinary undo failed to restore funds and remove the proven implant/expense.");
        }
        Console.WriteLine("PASS ordinary purchase/receipt/undo; old and typed pending commands block alternate routes, kinds and owners; retained callbacks refused; fresh service recovery is read-only.");
        await QualifyConcurrentImplantCommitsAsync(runtime, xml);
    }

    private static async Task QualifyConcurrentImplantCommitsAsync(NativeRewardRuntime runtime, string xml)
    {
        var authority = runtime.Services.GetRequiredService<ICharacterAugmentationPurchaseAuthority>();
        var ordinaryAuthority = runtime.Services.GetRequiredService<ICharacterCyberwarePurchaseAuthority>();
        var owner = Chummer.Contracts.Owners.OwnerScope.LocalSingleUser;
        foreach (bool ordinaryCompetitor in new[] { false, true })
        {
            await runtime.LoadRunnerAsync(xml);
            var workspace = runtime.Id;
            var store = new FileWorkspaceStore(runtime.StateDirectory);
            var before = store.Get(workspace).Value!;
            var prepared = authority.PrepareAugmentation(before.Document.Content, before.ContentRevision, CharacterAugmentationKind.Cyberware);
            var selection = Sr5CareerAugmentationSelection.ForSource(prepared.Entries.Single(e => e.Name == "Simrig"));
            var quote = authority.QuoteAugmentation(prepared, selection);
            Require(quote.Allowed, "Concurrent purchase fixture quote refused.");
            CharacterAugmentationPurchaseCommand Command() => new(
                new(owner.NormalizedValue, workspace.Value, Guid.NewGuid()), before.ContentRevision,
                prepared.CharacterDigest, prepared.CatalogDigest, quote.QuoteDigest, prepared.SettingsProfileId,
                selection, [Guid.NewGuid()], Guid.NewGuid(), DateTimeOffset.UtcNow);
            var first = Command(); var second = Command();
            var foreign = first with { Binding = first.Binding with { OwnerId = "other-implant-owner" } };
            Require(store.CommitAugmentationPurchase(owner, workspace, foreign, authority).RejectedBeforeWrite,
                "Common authority admitted a different command owner.");
            bool foreignRefused = false;
            try
            {
                foreignRefused = store.CommitAugmentationPurchase(new("other-implant-owner"), workspace, foreign, authority).RejectedBeforeWrite;
            }
            catch (IOException) { foreignRefused = true; }
            Require(foreignRefused && store.Get(workspace).Value!.Document.Content == before.Document.Content,
                "Another owner committed against this runner's revision.");

            var oldPrepared = ordinaryAuthority.Prepare(before.Document.Content, before.ContentRevision);
            var oldSelection = Sr5CareerCyberwarePurchaseSelectionModel.ForSource(oldPrepared.Entries.Single(e => e.Name == "Simrig"));
            var oldQuote = ordinaryAuthority.Quote(oldPrepared, oldSelection);
            var oldCommand = new CharacterCyberwarePurchaseCommand(before.ContentRevision, oldPrepared.CharacterDigest,
                oldPrepared.CatalogDigest, oldQuote.QuoteDigest, oldSelection, new(Guid.NewGuid()), Guid.NewGuid(), DateTimeOffset.UtcNow);
            var candidate = ordinaryAuthority.Commit(before.Document.Content, before.ContentRevision, oldCommand);
            Require(candidate.Committed, "Concurrent ordinary candidate refused.");
            var replacement = before.Document with { State = before.Document.State with { Payload = candidate.CharacterXml } };
            using var start = new Barrier(2);
            var one = Task.Run(() =>
            {
                Require(start.SignalAndWait(TimeSpan.FromSeconds(15)), "First concurrent writer did not rendezvous.");
                return !new FileWorkspaceStore(runtime.StateDirectory).CommitAugmentationPurchase(owner, workspace, first, authority).RejectedBeforeWrite;
            });
            var two = Task.Run(() =>
            {
                Require(start.SignalAndWait(TimeSpan.FromSeconds(15)), "Second concurrent writer did not rendezvous.");
                var independent = new FileWorkspaceStore(runtime.StateDirectory);
                return ordinaryCompetitor
                    ? independent.ReplaceWorkspaceDocumentAndCheckpoint(workspace, before.ContentRevision, replacement).Success
                    : !independent.CommitAugmentationPurchase(owner, workspace, second, authority).RejectedBeforeWrite;
            });
            var results = await Task.WhenAll(one, two);
            Require(results.Count(applied => applied) == 1, "Two competing authorities committed against the same saved revision.");
            var saved = new FileWorkspaceStore(runtime.StateDirectory).Get(workspace).Value!;
            var runner = XElement.Parse(saved.Document.Content);
            Require(saved.ContentRevision == before.ContentRevision + 1 && saved.SavedRevision == saved.ContentRevision
                && runner.Element("cyberwares")!.Elements("cyberware").Count() == 1
                && runner.Element("expenses")!.Elements().Count() == 1
                && decimal.Parse(runner.Element("nuyen")!.Value, CultureInfo.InvariantCulture)
                    == 100000m + (results[0] || !ordinaryCompetitor ? quote.NuyenDelta : oldQuote.NuyenDelta),
                "Concurrent purchases lost a revision, expense, implant or Core charge.");
            Require(authority.LookupAugmentation(saved.Document.Content, first).AlreadyApplied == results[0],
                "Concurrent receipt lookup disagreed with the winning command.");
            if (!ordinaryCompetitor)
                Require(authority.LookupAugmentation(saved.Document.Content, second).AlreadyApplied == results[1],
                    "Concurrent typed loser gained a receipt.");
        }
        Console.WriteLine("PASS common authority: independent store writers, typed/typed and typed/ordinary, one saved revision and one expense; foreign owners refused.");
    }

    private static async Task<(Sr5CareerAugmentationPurchasePage Page, Window Window)> OpenAdapsinShopAsync(IssuedPageUiContext ui, NativeRewardRuntime runtime)
    {
        var hub = new Sr5CareerCommerceHubPage(runtime.Coordinator);
        var navigation = new NavigationPage(hub); var window = new Window(navigation);
        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(hub, "OnAppearing")));
        Require(IssuedElements(hub).OfType<Button>().Single(b => b.AutomationId == "sr5-career-purchase-cyberware").IsEnabled,
            "Ordinary source-bound cyberware entry was removed.");
        Require(!IssuedElements(hub).Any(e => e.AutomationId == "sr5-career-recover-earlier-cyberware"),
            "New runners must not have an unconditional earlier-purchase row.");
        var route = IssuedElements(hub).OfType<Button>().Single(b => b.AutomationId == "sr5-career-purchase-cyberware-grades");
        Require(route.IsEnabled, "Normal Career cyberware entry is unavailable.");
        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)route).SendClicked()));
        Require(navigation.CurrentPage is Sr5CareerAugmentationPurchasePage, "Typed grade choice did not open Core's augmentation authority.");
        var page = (Sr5CareerAugmentationPurchasePage)navigation.CurrentPage;
        IssuedPageLifecycle(hub, "OnDisappearing");
        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => IssuedPageLifecycle(page, "OnAppearing")));
        await WaitAdapsinPageAsync(ui, page);
        return (page, window);
    }
    private static T AdapsinControl<T>(Page page, string suffix) where T : Element
        => IssuedElements(page).OfType<T>().Single(x => x.AutomationId == "cyberware-purchase-" + suffix);
    private static decimal AdapsinMetric(Page page, string label)
        => decimal.TryParse(AdapsinMetricText(page, label), CultureInfo.InvariantCulture, out var value)
            ? value : throw new InvalidOperationException("Core did not supply the displayed " + label + " metric.");
    private static string AdapsinMetricText(Page page, string label)
    {
        var heading = IssuedElements(page).OfType<Label>().Single(l => l.Text == label);
        return ((Layout)heading.Parent).Children.OfType<Label>().Single(l => !ReferenceEquals(l, heading)).Text;
    }
    private static async Task AdapsinClickAsync(IssuedPageUiContext ui, Sr5CareerAugmentationPurchasePage page, string suffix)
    {
        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => ((IButtonController)AdapsinControl<Button>(page, suffix)).SendClicked()));
        await WaitAdapsinPageAsync(ui, page);
    }
    private static async Task ChooseAdapsinSourceAsync(IssuedPageUiContext ui, Sr5CareerAugmentationPurchasePage page, string name)
    {
        var picker = AdapsinControl<Picker>(page, "source");
        int index = picker.ItemsSource.Cast<string>().ToList().IndexOf(name);
        Require(index >= 0, "Core source missing from phone picker: " + name);
        await JoinIssuedPageAsync(ui.BeginAsyncVoid(() => picker.SelectedIndex = index));
        await WaitAdapsinPageAsync(ui, page);
    }
    private static async Task WaitAdapsinPageAsync(IssuedPageUiContext ui, Sr5CareerAugmentationPurchasePage page)
    {
        var busy = typeof(Sr5CareerAugmentationPurchasePage).GetField("_busy", BindingFlags.Instance | BindingFlags.NonPublic)!;
        for (int i = 0; i < 3000 && (bool)busy.GetValue(page)!; i++)
        { await Task.Delay(10); await ui.DrainDispatchedAsyncVoidAsync(); }
        Require(!(bool)busy.GetValue(page)!, "Timed out loading the real augmentation page.");
    }
}
